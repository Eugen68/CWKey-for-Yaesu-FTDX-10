// HF-Sun-SDR — banco di prova del motore di decodifica di CWK Core
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;

namespace HfSunSdr.Cli
{
    /// <summary>
    /// Nominativi veri (dal database SCP) e qualcuno sconosciuto, mandati in CW con rumore a vari livelli;
    /// per ogni metodo si conta: nominativo giusto, sbagliato, nessuno.
    /// sunkey-cli bench-core [--scp data/SCP.DB] [--n 60] [--snr -8,-6,-4,-2,0] [--unknown 0.2] [--seed 1]
    /// </summary>
    internal static class BenchCore
    {
        private static double D(Dictionary<string, string> o, string k, double def) =>
            o.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : def;

        private static CallReader Reader(Dictionary<string, string> o, CallDatabase db, bool rep) => new(db)
        {
            CombineRepeats = rep, KnownBonus = D(o, "kb", 3), RateBonus = D(o, "rb", 0.5), MaxCost = D(o, "maxcost", 2), MinMargin = D(o, "margin", 1),
        };

        /// <summary>
        /// Strada 3: segnali con disturbi (QRN, stazione forte vicina con i click) con e senza la pulizia.
        /// sunkey-cli bench-clean [--n 6]
        /// </summary>
        public static int Clean(Dictionary<string, string> o)
        {
            using var model = DeepCwModel.TryLoad() ?? throw new System.IO.FileNotFoundException("model_narrow.onnx");
            const string msg = "CQ TEST IZ0JNY IZ0JNY TEST EA1EYL 5NN 14 TU DL1ABC";
            const string other = "TEST OK1RR OK1RR TEST OK1RR 5NN 15 TU QRZ TEST OK1RR TEST OK1RR OK1RR";
            const int R = DeepCwModel.SampleRate;
            int n = (int)D(o, "n", 6);
            DeepCwStream.BlankerThreshold = D(o, "thr", 4); DeepCwStream.MaxBlankFrames = (int)D(o, "maxf", 4); DeepCwStream.BlankerQuantile = D(o, "q", 0.4);
            float[] Sig(int seed, double snr) => new MorseSynth { SampleRate = R, Wpm = 26, SnrDb = snr, Jitter = 0.06, Seed = seed, PitchHz = 600 }.Generate(msg);
            float[] Near(int seed, double off, double rise, double db) => new MorseSynth { SampleRate = R, Wpm = 32, Amplitude = 0.5 * Math.Pow(10, db / 20), RiseMs = rise, Seed = seed + 50, PitchHz = 600 + off, LeadInMs = 300 }.Generate(other + " " + other);
            float[] Qrn(float[] x, int seed, double perSec, double db)
            {
                var y = (float[])x.Clone();
                var rnd = new Random(seed + 99);
                double amp = 0.5 * Math.Pow(10, db / 20);
                for (int i = 0; i < y.Length; i++)
                    if (rnd.NextDouble() < perSec / R)
                    {
                        double a = amp * (0.3 + rnd.NextDouble()), tau = R * (0.001 + 0.004 * rnd.NextDouble());
                        for (int k = 0; k < tau * 5 && i + k < y.Length; k++) y[i + k] += (float)(a * Math.Exp(-k / tau) * (rnd.NextDouble() * 2 - 1));
                    }
                return y;
            }
            float[] Mix(float[] a, float[] b) { var r = (float[])a.Clone(); for (int i = 0; i < r.Length && i < b.Length; i++) r[i] += b[i]; return r; }
            var scen = new List<(string name, Func<int, float[]> make)>
            {
                ("solo rumore, SNR 0 dB", s => Sig(s, 0)),
                ("solo rumore, SNR -3 dB", s => Sig(s, -3)),
                ("QRN 5 colpi/s +30 dB, SNR 6 dB", s => Qrn(Sig(s, 6), s, 5, 30)),
                ("QRN 10 colpi/s +30 dB, SNR 3 dB", s => Qrn(Sig(s, 3), s, 10, 30)),
                ("QRN 20 colpi/s +25 dB, SNR 6 dB", s => Qrn(Sig(s, 6), s, 20, 25)),
                ("vicina +30 dB a 250 Hz, click, SNR 6", s => Mix(Sig(s, 6), Near(s, 250, 0.3, 30))),
                ("vicina +30 dB a 150 Hz, click, SNR 6", s => Mix(Sig(s, 6), Near(s, 150, 0.3, 30))),
                ("vicina +30 dB a 150 Hz, morbida, SNR 6", s => Mix(Sig(s, 6), Near(s, 150, 5, 30))),
                ("vicina +20 dB a 100 Hz, click, SNR 6", s => Mix(Sig(s, 6), Near(s, 100, 0.3, 20))),
            };
            Console.WriteLine($"errore sui caratteri (CER), {n} prove per riga        senza    con pulizia");
            foreach (var (name, make) in scen)
            {
                var e = new double[2];
                Parallel.For(0, n * 2, k =>
                {
                    int seed = k / 2 + 1; bool bl = (k & 1) == 1;
                    var x = make(seed);
                    var st = new DeepCwStream(model, 600, 0.5) { Blanker = bl };
                    var sb = new System.Text.StringBuilder();
                    st.Text += t => sb.Append(t);
                    st.Process(x); st.Flush();
                    double c = Cer(msg, string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries)));
                    lock (e) e[bl ? 1 : 0] += Math.Min(1, c);
                    if (o.ContainsKey("v") && seed == 1) Console.WriteLine($"   {(bl ? "con" : "senza")}: {sb}");
                });
                Console.WriteLine($"{name,-44} {e[0] / n * 100,6:0.0} %  {e[1] / n * 100,6:0.0} %");
            }
            return 0;
        }

        /// <summary>
        /// Taratura del pulsante «Trust»: punteggio di qualità della riga contro l'errore vero sui caratteri.
        /// sunkey-cli bench-trust [--n 8]
        /// </summary>
        public static int Trust(Dictionary<string, string> o)
        {
            using var model = DeepCwModel.TryLoad() ?? throw new System.IO.FileNotFoundException("model_narrow.onnx");
            const int R = DeepCwModel.SampleRate;
            int n = (int)D(o, "n", 8);
            var db = o.TryGetValue("scp", out var scp) ? CallDatabase.Load(scp) : null;
            if (o.TryGetValue("lines", out var lines))
            {
                foreach (var l in System.IO.File.ReadAllLines(lines))
                    if (l.Trim().Length > 0) Console.WriteLine($"{DecodeQuality.Score(l, null, db),5:0}  {l}");
                return 0;
            }
            string[] msgs = { "CQ CQ DE IZ0JNY IZ0JNY K", "TU 5NN 14 TEST EA1EYL", "R TNX FER QSO NAME IVAN QTH ROMA HW CPY BK", "UR RST 579 579 ANT DIPOLE PWR 100 W ES WX SUNNY 73 TU", "TEST DL1ABC DL1ABC TEST" };
            Console.WriteLine("SNR      CER     testo   DeepCW  punteggio  mostrate(>=" + DecodeQuality.Threshold + ")");
            foreach (double snr in new[] { 6.0, 0, -3, -6, -9, -12, -40 })
            {
                double cer = 0, ws = 0, cf = 0, sc = 0; int shown = 0, nw = 0, nc = 0;
                object lk = new();
                Parallel.For(0, n, k =>
                {
                    string msg = msgs[k % msgs.Length] + " " + msgs[(k + 2) % msgs.Length];
                    var x = new MorseSynth { SampleRate = R, Wpm = 22 + k % 8, SnrDb = snr, Jitter = 0.06, Seed = k + 1, PitchHz = 600 }.Generate(msg);
                    var st = new DeepCwStream(model, 600, 0.5);
                    var sb = new System.Text.StringBuilder();
                    st.Text += t => sb.Append(t);
                    st.Process(x); st.Flush();
                    string txt = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
                    double w = DecodeQuality.WordScore(txt, db), c = DecodeQuality.Confidence(st.Snapshot()), s = DecodeQuality.Score(txt, st, db);
                    lock (lk)
                    {
                        cer += Math.Min(1, Cer(msg, txt)); sc += s; if (s >= DecodeQuality.Threshold) shown++;
                        if (!double.IsNaN(w)) { ws += w; nw++; }
                        if (!double.IsNaN(c)) { cf += c; nc++; }
                    }
                    if (o.ContainsKey("v")) Console.WriteLine($"   {snr,4} {s,5:0} {txt}");
                });
                Console.WriteLine($"{(snr < -30 ? "rumore" : snr + " dB"),-7} {cer / n * 100,5:0} %  {(nw > 0 ? ws / nw * 100 : 0),5:0}   {(nc > 0 ? cf / nc * 100 : 0),5:0}   {sc / n,6:0}     {shown}/{n}");
            }
            return 0;
        }

        private static double Cer(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
            for (int j = 0; j <= b.Length; j++) d[0, j] = j;
            for (int i = 1; i <= a.Length; i++)
                for (int j = 1; j <= b.Length; j++)
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            return (double)d[a.Length, b.Length] / a.Length;
        }

        /// <summary>
        /// Carico del nuovo motore nello skimmer: stazioni simulate, ogni 0,5 s si rileggono i nominativi di tutti i canali
        /// come fa la finestra. sunkey-cli bench-load [--stations 100] [--rate 96000] [--seconds 30] [--snr 3]
        /// </summary>
        public static int Load(Dictionary<string, string> o)
        {
            string scp = o.TryGetValue("scp", out var sp) ? sp : "data/SCP.DB";
            var db = CallDatabase.Load(scp)!;
            int rate = (int)D(o, "rate", 96000), count = (int)D(o, "stations", 100);
            double seconds = D(o, "seconds", 30), snr = D(o, "snr", 3);
            var calls = db.All.Where(kv => kv.Value > 20 && !kv.Key.Contains('/')).Select(kv => kv.Key).Take(5000).ToList();
            var rnd = new Random(5);
            var iq = new float[(int)(rate * seconds) * 2];
            double span = rate * 0.9, step = span / count;
            var truth = new List<(double off, string call)>();
            for (int i = 0; i < count; i++)
            {
                double off = -span / 2 + step * (i + 0.5) + rnd.Next(-20, 20);
                if (Math.Abs(off) < 150) off += 300;
                string call = calls[rnd.Next(calls.Count)];
                truth.Add((off, call));
                new MorseSynth { SampleRate = rate, Wpm = 18 + rnd.Next(18), Amplitude = 0.02, Seed = i + 1, Jitter = 0.03 }
                    .AddToIq(iq, $"CQ TEST {call} {call} TEST CQ TEST {call} {call} TEST CQ TEST {call} {call} TEST", off, rnd.Next(3000));
            }
            MorseSynth.AddNoise(iq, rate, 0.02, snr);
            DeepCwStream.DefaultBlanker = true;
            var sk = new Skimmer(rate) { DeepModel = DeepCwModel.TryLoad(), MaxDeepChannels = (int)D(o, "deep", 48) };
            int block = rate / 2;
            var swRead = new System.Diagnostics.Stopwatch(); var swAll = System.Diagnostics.Stopwatch.StartNew();
            double worst = 0; int reads = 0;
            for (int i = 0; i < iq.Length / 2; i += block)
            {
                int n = Math.Min(block, iq.Length / 2 - i);
                for (int k = 0; k < n; k += rate / 50) sk.Process(iq.AsSpan(2 * (i + k), 2 * Math.Min(rate / 50, n - k)), Math.Min(rate / 50, n - k));
                var t0 = swRead.Elapsed.TotalMilliseconds;
                swRead.Start();
                foreach (var c in sk.Channels) { if (c.DeepStream is { } d) { CallReader.Read(d, db); reads++; } else Callsign.Find(c.Text, db); }
                swRead.Stop();
                worst = Math.Max(worst, swRead.Elapsed.TotalMilliseconds - t0);
            }
            int okOld = 0, okNew = 0, badOld = 0, badNew = 0;
            foreach (var c in sk.Channels)
            {
                var tr = truth.OrderBy(t => Math.Abs(t.off - c.OffsetHz)).First();
                if (Math.Abs(tr.off - c.OffsetHz) > 60) continue;
                string? a = Callsign.Find(c.Text.Trim(), db), b = c.DeepStream is { } d ? CallReader.Read(d, db)?.Call : a;
                if (a == tr.call) okOld++; else if (a != null) badOld++;
                if (b == tr.call) okNew++; else if (b != null) badNew++;
                if (a != b && o.ContainsKey("v"))
                {
                    Console.WriteLine($"  {tr.call}: oggi {a ?? "-"} · Core {b ?? "-"} | {c.Text.Trim()}");
                    if (c.DeepStream is { } ds)
                    {
                        var snap = ds.Snapshot();
                        Console.WriteLine($"    spans {snap.Spans.Count} rowEnd {snap.RowEnd} last {snap.LastFrame}: {string.Concat(snap.Spans.Select(x => x.Char))}");
                        foreach (var oc in new CallReader(db).Occurrences(snap.Spans, snap.Row, 0, snap.RowEnd - 25))
                            Console.WriteLine($"    [{oc.From}-{oc.To}] «{oc.Greedy}» " + string.Join(" ", oc.Scores.Keys.Select(k => $"{k}={CallReader.SpotScore(k, oc.From, oc.To, snap.Row):0.0}")));
                        Console.WriteLine($"    fresh: {new CallReader(db).Best(snap)}");
                    }
                }
            }
            Console.WriteLine($"{count} stazioni, {seconds} s, canali {sk.ChannelCount} (DeepCW {sk.DeepChannelCount})");
            Console.WriteLine($"rilettura nominativi: {swRead.Elapsed.TotalMilliseconds:0} ms in tutto ({swRead.Elapsed.TotalMilliseconds / (seconds * 10):0.0} % di un core), giro peggiore {worst:0} ms, {reads} letture");
            Console.WriteLine($"nominativi alla fine: oggi {okOld} giusti / {badOld} sbagliati · Core {okNew} giusti / {badNew} sbagliati");
            return 0;
        }

        public sealed record Trial(string Call, bool Known, string Template, double Snr, int Seed, double Wpm);

        public static int Run(Dictionary<string, string> o)
        {
            string scp = o.TryGetValue("scp", out var sp) ? sp : "data/SCP.DB";
            var db = CallDatabase.Load(scp) ?? throw new System.IO.FileNotFoundException(scp);
            using var model = DeepCwModel.TryLoad() ?? throw new System.IO.FileNotFoundException("model_narrow.onnx");
            int n = (int)D(o, "n", 60);
            var snrs = (o.TryGetValue("snr", out var ss) ? ss : "-8,-6,-4,-2,0").Split(',').Select(x => double.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            double unk = D(o, "unknown", 0.2);
            var rnd = new Random((int)D(o, "seed", 1));
            // nominativi attivi (pesati come capita in banda: i più attivi più spesso)
            var all = db.All.Where(kv => kv.Value >= 5 && kv.Key.Length >= 4 && kv.Key.Length <= 7 && !kv.Key.Contains('/')).ToList();
            string Pick()
            {
                for (; ; ) { var kv = all[rnd.Next(all.Count)]; if (rnd.NextDouble() < Math.Min(1, kv.Value / 200.0) + 0.2) return kv.Key; }
            }
            string Unknown()
            {
                for (; ; )
                {
                    string c = Pick();
                    var ch = c.ToCharArray();
                    ch[^1] = (char)('A' + rnd.Next(26));
                    string u = new string(ch);
                    if (!db.Contains(u)) return u;
                }
            }
            if (o.TryGetValue("debug", out var dbg))
            {
                var x = new MorseSynth { SampleRate = DeepCwModel.SampleRate, Wpm = 26, SnrDb = D(o, "dsnr", 0), Jitter = 0.06, Seed = 7, PitchHz = 600 }.Generate(o.ContainsKey("long") ? $"CQ TEST {dbg} {dbg} TEST CQ TEST {dbg} {dbg} TEST CQ TEST {dbg} {dbg} TEST" : $"CQ TEST {dbg} {dbg} TEST");
                var st = new DeepCwStream(model, 600, 0.5);
                var sb = new System.Text.StringBuilder(); st.Text += s => sb.Append(s);
                st.Process(x); st.Flush();
                Console.WriteLine(sb);
                var rd = new CallReader(db);
                foreach (var oc in rd.Occurrences(st.Committed, st.LogProbRow))
                {
                    Console.Write($"[{oc.From}-{oc.To}] «{oc.Greedy}»:");
                    foreach (var c in oc.Scores.Keys.ToList()) Console.Write($" {c}={CallReader.SpotScore(c, oc.From, oc.To, st.LogProbRow):0.0}{(db.Contains(c) ? "*" : "")}");
                    Console.WriteLine();
                }
                Console.WriteLine($"→ {rd.Best(st)}");
                return 0;
            }
            var templates = new[] { "CQ TEST {0} {0} TEST", "TU {0} TEST" };
            var trials = new List<Trial>();
            foreach (var t in templates)
                foreach (double snr in snrs)
                    for (int i = 0; i < n; i++)
                    {
                        bool known = rnd.NextDouble() >= unk;
                        trials.Add(new Trial(known ? Pick() : Unknown(), known, t, snr, rnd.Next(1, 1 << 30), 20 + rnd.Next(15)));
                    }
            var methods = new List<(string name, Func<DeepCwStream, string, string?> read)>
            {
                ("oggi (1.2)", (st, text) => Callsign.Find(text, db)),
                ("1: rilettura", (st, text) => Reader(o, db, false).Best(st)?.Call),
                ("1+2: + ripetizioni", (st, text) => Reader(o, db, true).Best(st)?.Call),
            };
            var res = new (int ok, int bad, int none)[methods.Count, trials.Count];
            var texts = new string[trials.Count];
            var stream = new (int ok, int bad, int none)[2, trials.Count];
            Parallel.For(0, trials.Count, new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount }, i =>
            {
                var tr = trials[i];
                var x = new MorseSynth { SampleRate = DeepCwModel.SampleRate, Wpm = tr.Wpm, SnrDb = tr.Snr, Jitter = 0.06, Seed = tr.Seed, PitchHz = 600 }
                    .Generate(string.Format(CultureInfo.InvariantCulture, tr.Template, tr.Call));
                var st = new DeepCwStream(model, 600, 0.5);
                var sb = new System.Text.StringBuilder();
                st.Text += s => sb.Append(s);
                // come nel programma: si chiede il nominativo mentre il testo arriva; conta come sbagliato
                // anche un nominativo sbagliato mostrato per un momento (sarebbe già partito come spot)
                var seenOld = new HashSet<string>(); var seenNew = new HashSet<string>();
                for (int k = 0; k < x.Length; k += 1600)
                {
                    st.Process(x.AsSpan(k, Math.Min(1600, x.Length - k)));
                    if (Callsign.Find(sb.ToString().Trim(), db) is { } a) seenOld.Add(a);
                    if (CallReader.Read(st, db)?.Call is { } b) seenNew.Add(b);
                }
                st.Process(new float[DeepCwModel.SampleRate * 2]);   // 2 s di silenzio dopo
                st.Flush();
                string text = sb.ToString().Trim();
                texts[i] = text;
                if (Callsign.Find(text, db) is { } a2) seenOld.Add(a2);
                if (CallReader.Read(st, db)?.Call is { } b2) seenNew.Add(b2);
                for (int m = 0; m < methods.Count; m++)
                {
                    string? got = methods[m].read(st, text);
                    res[m, i] = got == null ? (0, 0, 1) : got == tr.Call ? (1, 0, 0) : (0, 1, 0);
                }
                stream[0, i] = (seenOld.Contains(tr.Call) ? 1 : 0, seenOld.Count(c => c != tr.Call) > 0 ? 1 : 0, 0);
                stream[1, i] = (seenNew.Contains(tr.Call) ? 1 : 0, seenNew.Count(c => c != tr.Call) > 0 ? 1 : 0, 0);
            });
            foreach (var t in templates)
            {
                Console.WriteLine($"\n«{t}»   giusti / sbagliati su {n} per livello (SNR in 500 Hz)");
                Console.Write($"{"metodo",-22}");
                foreach (double snr in snrs) Console.Write($"{snr,10:0} dB");
                Console.WriteLine("      totale");
                for (int m = 0; m < methods.Count; m++)
                {
                    Console.Write($"{methods[m].name,-22}");
                    int to = 0, tb = 0;
                    foreach (double snr in snrs)
                    {
                        int ok = 0, bad = 0;
                        for (int i = 0; i < trials.Count; i++)
                            if (trials[i].Template == t && trials[i].Snr == snr) { ok += res[m, i].ok; bad += res[m, i].bad; }
                        to += ok; tb += bad;
                        Console.Write($"{ok,7} /{bad,3}");
                    }
                    Console.WriteLine($"   {to,5} /{tb,3}");
                }
            }
            Console.WriteLine("\nIn diretta (nominativo chiesto ogni 0,5 s mentre arriva il testo; «sbagliato» = mostrato almeno una volta)");
            for (int m = 0; m < 2; m++)
            {
                int ok = 0, bad = 0;
                for (int i = 0; i < trials.Count; i++) { ok += stream[m, i].ok; bad += stream[m, i].bad; }
                Console.WriteLine($"{(m == 0 ? "oggi (1.2)" : "Core 1+2"),-22} giusti {ok}  con almeno un nominativo sbagliato {bad}  (su {trials.Count})");
            }
            if (o.ContainsKey("v"))
                for (int i = 0; i < trials.Count; i++)
                {
                    var tr = trials[i];
                    string marks = string.Concat(Enumerable.Range(0, methods.Count).Select(m => res[m, i].ok == 1 ? "+" : res[m, i].bad == 1 ? "x" : "."));
                    Console.WriteLine($"{tr.Snr,4} {marks} {tr.Call,-8} {(tr.Known ? "" : "(nuovo)"),-8} | {texts[i]}");
                }
            return 0;
        }
    }
}
