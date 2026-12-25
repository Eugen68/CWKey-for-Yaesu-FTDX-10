// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using HfSunSdr.Tci;

namespace HfSunSdr.Cli
{
    /// <summary>Strumenti a riga di comando: decodifica di file WAV, generatore di CW, radio simulata, prova di qualità.</summary>
    public static class Program
    {
        private const string Help = @"sunkey-cli — strumenti del decodificatore CW di CWKey

  sunkey-cli decode <file.wav> [--pitch 600] [--width 100] [--no-track] [--wpm 0]
      decodifica una registrazione (qualunque frequenza di campionamento, mono o stereo)

  sunkey-cli synth <file.wav> ""TESTO"" [--wpm 20] [--pitch 600] [--snr 10] [--jitter 0] [--rate 8000] [--seed 1]
      genera un file WAV di prova con il CW del testo, con rumore e irregolarità a scelta

  sunkey-cli simulate [--port 40001] [--text ""CQ DE IK0ABC K""] [--wpm 20] [--pitch 620] [--snr 15] [--mode usb]
      radio finta TCI su questo PC, per provare il programma senza la SunSDR

  sunkey-cli bench
      prova di qualità: errore sui caratteri a varie velocità, rumore e manipolazione a mano

  sunkey-cli bench-skimmer [--rate 192000] [--stations 100] [--seconds 20] [--snr 10]
      prova di velocità dello skimmer: stazioni sintetiche su tutta la banda IQ, tempo di calcolo
      rispetto al tempo reale e quante stazioni sono state decodificate

  sunkey-cli rsp-test [--freq 14040000] [--rate 96000] [--seconds 20] [--lna 3] [--gr 40] [--ppm 0]
      prova di un ricevitore SDRplay con la SDRplay API (SDRuno chiuso): valori letti dalla API,
      campioni al secondo, livello, cambio di frequenza e quello che lo skimmer decodifica";

        public static int Main(string[] args)
        {
            if (args.Length == 0) { Console.WriteLine(Help); return 0; }
            var opt = Options(args);
            // ritardo del testo definitivo di DeepCW (per provare quanto si può accorciare)
            if (opt.TryGetValue("guard", out var gs)) DeepCwStream.DefaultGuardSeconds = double.Parse(gs, System.Globalization.CultureInfo.InvariantCulture);
            if (opt.TryGetValue("deepstep", out var ds)) Skimmer.DeepStepSeconds = double.Parse(ds, System.Globalization.CultureInfo.InvariantCulture);
            try
            {
                switch (args[0])
                {
                    case "decode": return Decode(args[1], opt);
                    case "synth": return Synth(args[1], args[2], opt);
                    case "simulate": return Simulate(opt);
                    case "bench": return Bench();
                    case "bench-skimmer": return BenchSkimmer(opt);
                    case "skim-wav": return SkimWav(args[1], opt);
                    case "deepcw": return DeepDecode(args[1], opt);
                    case "bench-core": return BenchCore.Run(opt);
                    case "bench-clean": return BenchCore.Clean(opt);
                    case "bench-load": return BenchCore.Load(opt);
                    case "bench-trust": return BenchCore.Trust(opt);
                    case "bench-hard": return BenchHard(opt);
                    case "probe": return Probe(opt);
                    case "rsp-test": return RspTest(opt);
                    case "passband":
                        {
                            var x = new MorseSynth { Wpm = 24, SnrDb = D(opt, "snr", 8), PitchHz = 640, Seed = 2 }.Generate("CQ CQ DE IK0ABC IK0ABC K CQ CQ DE IK0ABC IK0ABC K");
                            var rx = new CwReceiver(600, 100);
                            for (int i = 0; i + 160 <= x.Length; i += 160) { rx.Process(x[i..(i + 160)], 160, 8000); if (i % 8000 == 0) Console.Write($"{rx.Passband.CenterHz:0}/{rx.Passband.WidthHz:0} "); }
                            Console.WriteLine();
                            return 0;
                        }
                    case "calls":
                        {
                            // sunkey-cli calls "testo" [--scp SCP.DB] [--own YO9VA] [--read CALL]: chi fa run e i ruoli
                            string scp = opt.TryGetValue("scp", out var sp2) ? sp2 : "data/SCP.DB";
                            var db = File.Exists(scp) ? CallDatabase.Load(scp) : null;
                            string own = opt.TryGetValue("own", out var ow) ? ow : "";
                            var sc = new StationCalls(() => db, () => own);
                            foreach (var w in CallRoles.Words(args[1])) if (sc.Normalize(w) is { } nw) Console.WriteLine($"  {w,-12} → {nw}{(db?.Contains(nw) == true ? " (noto)" : "")}");
                            foreach (var kv in CallRoles.Scores(args[1], sc.Normalize, own)) Console.WriteLine($"  {kv.Key,-12} punteggio {kv.Value.Score,4} volte {kv.Value.Count}");
                            Console.WriteLine("Stazione: " + (sc.Pick(1, args[1], opt.TryGetValue("read", out var rd) ? rd : null) ?? "(nessuna)"));
                            return 0;
                        }
                    case "scp":
                        {
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            var db = CallDatabase.Load(args[1]) ?? throw new FileNotFoundException(args[1]);
                            Console.WriteLine($"{db.Count} nominativi in {sw.ElapsedMilliseconds} ms");
                            for (int i = 2; i < args.Length; i++) if (!args[i].StartsWith("--")) Console.WriteLine($"{args[i]} → {db.Correct(args[i]) ?? "(sconosciuto)"} (attività {db.Rate(db.Correct(args[i]) ?? args[i])})");
                            return 0;
                        }
                    default: Console.WriteLine(Help); return 1;
                }
            }
            catch (IndexOutOfRangeException) { Console.WriteLine(Help); return 1; }
            catch (Exception ex) { Console.Error.WriteLine("Errore: " + ex.Message); return 2; }
        }

        private static Dictionary<string, string> Options(string[] args)
        {
            var d = new Dictionary<string, string>();
            for (int i = 1; i < args.Length; i++)
                if (args[i].StartsWith("--"))
                {
                    string k = args[i][2..];
                    d[k] = i + 1 < args.Length && !args[i + 1].StartsWith("--") ? args[++i] : "true";
                }
            return d;
        }

        private static double D(Dictionary<string, string> o, string k, double def) =>
            o.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out double x) ? x : def;

        private static int Decode(string path, Dictionary<string, string> o)
        {
            var (x, rate) = WavFile.ReadMono(path);
            var rx = new CwReceiver(D(o, "pitch", 600), D(o, "width", 100)) { AutoTrack = !o.ContainsKey("no-track") };
            rx.Decoder.FixedWpm = (int)D(o, "wpm", 0);
            rx.Decoder.Text += s => Console.Write(s);
            rx.PitchMoved += f => Console.Error.WriteLine($"[aggancio a {f:0} Hz]");
            int block = Math.Max(1, rate / 50);
            for (int i = 0; i < x.Length; i += block)
            {
                int n = Math.Min(block, x.Length - i);
                rx.Process(x[i..(i + n)], n, rate);
            }
            Console.WriteLine();
            Console.Error.WriteLine($"[{x.Length / (double)rate:0.0} s a {rate} Hz, ultima velocità {rx.Decoder.Wpm:0} WPM, tono {rx.DecodeHz:0} Hz]");
            return 0;
        }

        private static int Synth(string path, string text, Dictionary<string, string> o)
        {
            var s = new MorseSynth
            {
                Wpm = D(o, "wpm", 20), PitchHz = D(o, "pitch", 600), SnrDb = D(o, "snr", double.PositiveInfinity),
                Jitter = D(o, "jitter", 0), SampleRate = (int)D(o, "rate", 8000), Seed = (int)D(o, "seed", 1)
            };
            var x = s.Generate(text);
            WavFile.WriteMono16(path, x, s.SampleRate);
            Console.WriteLine($"Scritto {path}: {x.Length / (double)s.SampleRate:0.0} s");
            return 0;
        }

        private static int Simulate(Dictionary<string, string> o)
        {
            int port = (int)D(o, "port", 40001);
            using var sim = new TciSimulator(port)
            {
                Text = o.TryGetValue("text", out var t) ? t : "CQ CQ DE IK0ABC IK0ABC K",
                Wpm = D(o, "wpm", 20), PitchHz = D(o, "pitch", 620), SnrDb = D(o, "snr", 15),
                Modulation = o.TryGetValue("mode", out var md) ? md.ToLowerInvariant() : "cw"
            };
            sim.CommandReceived += c => Console.WriteLine("← " + c);
            sim.Start();
            Console.WriteLine($"Radio simulata TCI su ws://127.0.0.1:{port} (Ctrl+C per uscire)");
            var done = new ManualResetEventSlim();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; done.Set(); };
            done.Wait();
            return 0;
        }

        private static int Bench()
        {
            const string msg = "CQ CQ DE IZ0JNY IZ0JNY PSE K = UR RST 599 5NN QTH ROMA = 73 TU";
            Console.WriteLine("WPM   SNR(dB) jitter  errore");
            foreach (double wpm in new[] { 8.0, 15, 25, 35, 45, 55 })
                foreach (double snr in new[] { 99.0, 10, 6, 3 })
                    foreach (double jit in new[] { 0.0, 0.10 })
                    {
                        double err = 0;
                        for (int seed = 1; seed <= 3; seed++)
                        {
                            var x = new MorseSynth { Wpm = wpm, SnrDb = snr >= 99 ? double.PositiveInfinity : snr, Jitter = jit, Seed = seed, PitchHz = 600 }.Generate("VVV " + msg);
                            var rx = new CwReceiver(600, 100) { AutoTrack = true, AutoWidth = true };
                            var sb = new StringBuilder();
                            rx.Decoder.Text += s => sb.Append(s);
                            for (int i = 0; i < x.Length; i += 160) { int n = Math.Min(160, x.Length - i); rx.Process(x[i..(i + n)], n, 8000); }
                            string got = string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
                            int k = got.IndexOf("CQ", StringComparison.Ordinal);
                            err += Cer(msg, k >= 0 ? got[k..] : got);
                        }
                        Console.WriteLine($"{wpm,3}   {(snr >= 99 ? "∞" : snr.ToString(CultureInfo.InvariantCulture)),5}   {jit,5:0.00}   {err / 3 * 100,5:0.0} %");
                    }
            return 0;
        }

        /// <summary>
        /// Una registrazione IQ (● REC dello skimmer, HDSDR, SDRuno) passata allo skimmer più in fretta che si può, come in diretta:
        /// alla fine le stazioni con nominativo, velocità e testo. sunkey-cli skim-wav file.wav [--center 14025000] [--deep 48] [--scp data/SCP.DB]
        /// </summary>
        private static int SkimWav(string path, Dictionary<string, string> o)
        {
            long center = (long)D(o, "center", HfSunSdr.Sdr.WavIqReader.CenterOf(path) ?? 0);
            using var r = HfSunSdr.Sdr.WavIqReader.Open(path);
            if (r.SampleRate < Skimmer.MinSampleRate) { Console.WriteLine($"IQ a {r.SampleRate} Hz: troppo stretto per lo skimmer (almeno {Skimmer.MinSampleRate / 1000} kHz)"); return 1; }
            var model = D(o, "deep", 48) > 0 ? DeepCwModel.TryLoad() : null;
            var sk = new Skimmer(r.SampleRate) { CenterHz = center, DeepModel = model, MaxDeepChannels = (int)D(o, "deep", 48) };
            string scp = o.TryGetValue("scp", out var sp) ? sp : "data/SCP.DB";
            var db = File.Exists(scp) ? CallDatabase.Load(scp) : null;
            Console.WriteLine($"{Path.GetFileName(path)}: {r.Pairs / (double)r.SampleRate:0} s a {r.SampleRate / 1000} kHz, centro {center / 1000.0:0.000} kHz, DeepCW {(model != null ? sk.MaxDeepChannels : 0)}");
            var buf = new float[2 * 960];
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int n;
            // --trace: ogni mezzo secondo, come la finestra decide le righe (filtri senza memoria), e i cambi
            bool trace = o.ContainsKey("trace");
            if (trace)
            {
                sk.ChannelAdded += c => Console.WriteLine($"  + #{c.Id} {c.FrequencyHz / 1000.0:0.00}");
                sk.ChannelRemoved += c => Console.WriteLine($"  - #{c.Id} {c.FrequencyHz / 1000.0:0.00} ({c.CharCount} car.)");
            }
            var last = new Dictionary<int, string>();
            long pairs = 0, nextTrace = r.SampleRate / 2;
            while ((n = r.Read(buf, 960)) > 0)
            {
                sk.Process(buf, n);
                pairs += n;
                if (!trace || pairs < nextTrace) continue;
                nextTrace += r.SampleRate / 2;
                foreach (var c in sk.Channels)
                {
                    string text = c.Text.Trim();
                    string? call = (c.DeepStream is { } d ? CallReader.Read(d, db)?.Call : null) ?? Callsign.Find(text, db);
                    string state = (SkimmerRowFilter.HideReason(c, text, call, db, trust: true, shown: false, confirmed: call != null && StationCalls.Confirms(text, call, db)) ?? "SHOWN") + (c.Paused ? " paused" : "");
                    if (last.TryGetValue(c.Id, out var was) && was == state) continue;
                    last[c.Id] = state;
                    if (c.CharCount < 3 && was == null) continue;
                    Console.WriteLine($"{pairs / (double)r.SampleRate,6:0.0}s #{c.Id} {c.FrequencyHz / 1000.0:0.00} {call,-9} {state,-14} q={DecodeQuality.Score(text, c.DeepStream, db):0} …{(text.Length > 50 ? text[^50..] : text)}");
                }
            }
            Console.WriteLine($"Calcolo: {sw.Elapsed.TotalSeconds:0.0} s per {r.Pairs / (double)r.SampleRate:0} s di IQ");
            foreach (var c in sk.Channels.Where(c => c.CharCount >= 3))
            {
                string text = c.Text.Trim();
                string call = (c.DeepStream is { } d ? CallReader.Read(d, db)?.Call : null) ?? Callsign.Find(text, db) ?? "";
                if (text.Length > 70) text = text[^70..];
                Console.WriteLine($"{c.FrequencyHz / 1000.0,10:0.00} {call,-10} {c.Wpm,3:0} WPM {(c.Paused ? "pausa" : "     ")} {text}");
            }
            return 0;
        }

        private static int BenchSkimmer(Dictionary<string, string> o)
        {
            int rate = (int)D(o, "rate", 192000), count = (int)D(o, "stations", 100);
            double seconds = D(o, "seconds", 20), snr = D(o, "snr", 10);
            var rnd = new Random(5);
            var iq = new float[(int)(rate * seconds) * 2];
            var calls = new List<(double off, string call)>();
            double span = rate * 0.9, step = span / count;
            Console.Write($"Genero {count} stazioni a {rate / 1000} kHz per {seconds} s… ");
            for (int i = 0; i < count; i++)
            {
                double off = -span / 2 + step * (i + 0.5) + rnd.Next(-20, 20);
                if (Math.Abs(off) < 150) off += 300;
                string call = $"{(char)('A' + rnd.Next(26))}{(char)('A' + rnd.Next(26))}{rnd.Next(10)}{(char)('A' + rnd.Next(26))}{(char)('A' + rnd.Next(26))}{(char)('A' + rnd.Next(26))}";
                calls.Add((off, call));
                new MorseSynth { SampleRate = rate, Wpm = 14 + rnd.Next(30), Amplitude = 0.02, Seed = i + 1, Jitter = 0.03 }
                    .AddToIq(iq, $"VVV CQ DE {call} {call} CQ DE {call} {call} K", off, rnd.Next(1500));
            }
            MorseSynth.AddNoise(iq, rate, 0.02, snr);
            Console.WriteLine("fatto.");
            var sk = new Skimmer(rate) { DetectDb = D(o, "detect", 8) };
            if (o.ContainsKey("deep")) { sk.DeepModel = DeepCwModel.TryLoad(); sk.MaxDeepChannels = (int)D(o, "deep", 48); }
            int block = rate / 50;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var cpu0 = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
            for (int i = 0; i < iq.Length / 2; i += block)
            {
                int n = Math.Min(block, iq.Length / 2 - i);
                sk.Process(iq.AsSpan(2 * i, 2 * n), n);
            }
            sw.Stop();
            var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime - cpu0;
            var chans = sk.Channels;
            int ok = 0;
            foreach (var (off, call) in calls)
                if (chans.Exists(c => Math.Abs(c.OffsetHz - off) < 60 && c.Text.Contains(call))) ok++;
            Console.WriteLine($"FFT {sk.FftSize} punti, righe {sk.BinHz:0.0} Hz, una ogni {Skimmer.TickMs} ms");
            Console.WriteLine($"Calcolo: {sw.Elapsed.TotalSeconds:0.00} s per {seconds} s di segnale = {seconds / sw.Elapsed.TotalSeconds:0.0} volte il tempo reale (CPU {cpu.TotalSeconds:0.00} s, {cpu.TotalSeconds / seconds * 100:0.0} % di un core)");
            Console.WriteLine($"Canali aperti: {chans.Count} ({sk.DeepChannelCount} con DeepCW); stazioni decodificate con il nominativo giusto: {ok} su {count}");
            if (o.ContainsKey("v")) foreach (var c in chans) Console.WriteLine($"{c.OffsetHz,8:0} {(c.HasDeep ? "D" : " ")} {c.Text}");
            return 0;
        }

        private static int DeepDecode(string path, Dictionary<string, string> o)
        {
            var (x, rate) = WavFile.ReadMono(path);
            using var model = DeepCwModel.TryLoad(!o.ContainsKey("wide")) ?? throw new FileNotFoundException("models/model_narrow.onnx");
            var rs = new StreamResampler(rate, DeepCwModel.SampleRate);
            var y = rs.Process(x, x.Length);
            var st = new DeepCwStream(model, D(o, "pitch", 600));
            st.Text += Console.Write;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            st.Process(y); st.Flush();
            Console.WriteLine();
            Console.Error.WriteLine($"{x.Length / (double)rate:0.0} s di audio in {sw.Elapsed.TotalSeconds:0.00} s");
            return 0;
        }

        /// <summary>Segnali difficili come in radio: rumore, stazione forte vicina con i click, AGC, QSB.</summary>
        private static int BenchHard(Dictionary<string, string> o)
        {
            const string msg = "CQ CQ DE IZ0JNY IZ0JNY PSE K UR RST 599 5NN QTH ROMA 73 TU";
            const string other = "TEST DL1ABC DL1ABC TEST DL1ABC 5NN 001 TU QRZ TEST DL1ABC DL1ABC";
            using var deep = DeepCwModel.TryLoad(!o.ContainsKey("wide")) ?? throw new FileNotFoundException("models/model_narrow.onnx");
            var scen = new List<(string name, Func<int, float[]> make)>();
            double wpm = D(o, "wpm", 25);
            foreach (double snr in new[] { 10.0, 3, 0, -3, -6 })
                scen.Add(($"rumore SNR {snr} dB", seed => new MorseSynth { Wpm = wpm, SnrDb = snr, Jitter = 0.08, Seed = seed, PitchHz = 600 }.Generate("VVV " + msg)));
            foreach (double off in new[] { 250.0, 150, 100 })
                scen.Add(($"stazione +30 dB a {off} Hz, click", seed => Mix(
                    new MorseSynth { Wpm = wpm, SnrDb = 6, Jitter = 0.08, Seed = seed, PitchHz = 600 }.Generate("VVV " + msg),
                    new MorseSynth { Wpm = 32, Amplitude = 0.5 * 31.6, RiseMs = 0.3, Seed = seed + 50, PitchHz = 600 + off, LeadInMs = 300 }.Generate(other + " " + other), 1)));
            scen.Add(("stazione +30 dB a 150 Hz, manipolazione morbida", seed => Mix(
                    new MorseSynth { Wpm = wpm, SnrDb = 6, Jitter = 0.08, Seed = seed, PitchHz = 600 }.Generate("VVV " + msg),
                    new MorseSynth { Wpm = 32, Amplitude = 0.5 * 31.6, RiseMs = 5, Seed = seed + 50, PitchHz = 750, LeadInMs = 300 }.Generate(other + " " + other), 1)));
            scen.Add(("AGC tirato dalla stazione vicina (+30 dB a 200 Hz)", seed => Agc(Mix(
                    new MorseSynth { Wpm = wpm, SnrDb = 10, Jitter = 0.08, Seed = seed, PitchHz = 600 }.Generate("VVV " + msg),
                    new MorseSynth { Wpm = 32, Amplitude = 0.5 * 31.6, RiseMs = 3, Seed = seed + 50, PitchHz = 800, LeadInMs = 300 }.Generate(other + " " + other), 1))));
            foreach (double err in new[] { 6.0, 12, 20 })
                scen.Add(($"pitch sbagliato di {err} Hz, SNR 3 dB", seed => new MorseSynth { Wpm = wpm, SnrDb = 3, Jitter = 0.08, Seed = seed, PitchHz = 600 + err }.Generate("VVV " + msg)));
            scen.Add(("QSB 20 dB, 0,3 Hz, SNR 6 dB", seed => Qsb(new MorseSynth { Wpm = wpm, SnrDb = 6, Jitter = 0.08, Seed = seed, PitchHz = 600 }.Generate("VVV " + msg), 20, 0.3)));
            scen.Add(("forte 40 dB SNR, manipolazione dura", seed => new MorseSynth { Wpm = wpm, SnrDb = 40, RiseMs = 0.3, Jitter = 0.08, Seed = seed, PitchHz = 600 }.Generate("VVV " + msg)));
            Console.WriteLine($"{wpm} WPM, 3 prove per riga, errore sui caratteri (CER)");
            Console.WriteLine($"{"scenario",-52} classico   DeepCW");
            double deepMs = 0, deepSec = 0;
            foreach (var (name, make) in scen)
            {
                double e1 = 0, e2 = 0;
                for (int seed = 1; seed <= 3; seed++)
                {
                    var x = make(seed);
                    var rx = new CwReceiver(600, 100, deep) { AutoTrack = true, AutoWidth = true };
                    var sb = new StringBuilder();
                    var sb2 = new StringBuilder();
                    rx.Decoder.Text += s => sb.Append(s);
                    rx.Deep!.Text += s => sb2.Append(s);
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    for (int i = 0; i < x.Length; i += 160) { int n = Math.Min(160, x.Length - i); rx.Process(x[i..(i + n)], n, 8000); }
                    rx.Deep.Flush();
                    deepMs += sw.Elapsed.TotalMilliseconds; deepSec += x.Length / 8000.0;
                    e1 += Score(msg, sb.ToString());
                    e2 += Score(msg, sb2.ToString());
                    if (o.ContainsKey("v")) Console.WriteLine($"   C: {sb}\n   D: {sb2}");
                }
                Console.WriteLine($"{name,-52} {e1 / 3 * 100,6:0.0} %  {e2 / 3 * 100,6:0.0} %");
            }
            Console.WriteLine($"classico + DeepCW: {deepMs / 1000:0.0} s di calcolo per {deepSec:0} s di audio ({deepMs / 10 / deepSec:0.0} % di un core)");
            return 0;
        }

        private static int RspTest(Dictionary<string, string> o)
        {
            long freq = (long)D(o, "freq", 14_040_000);
            int rate = (int)D(o, "rate", 96000);
            double seconds = D(o, "seconds", 20);
            var opt = new HfSunSdr.Sdr.RspOptions { Lna = (int)D(o, "lna", 3), GainReductionDb = (int)D(o, "gr", 40), Ppm = D(o, "ppm", 0) };
            using var rsp = new HfSunSdr.Sdr.RspIqSource(rate, freq, opt);
            rsp.Log += l => Console.WriteLine("  " + l);
            Console.WriteLine(rsp.Describe());
            if (!rsp.LayoutLooksRight(out var why)) { Console.WriteLine($"STRUTTURE NON ATTESE: {why}"); return 3; }
            Console.WriteLine("Strutture della API: valori plausibili");

            var sk = new Skimmer(rsp.SampleRate) { CenterHz = freq };
            long got = 0; double power = 0; int clipped = 0;
            var gate = new object();
            rsp.Iq += (x, n, r) =>
            {
                lock (gate)
                {
                    got += n;
                    float peak = 0;
                    for (int i = 0; i < 2 * n; i++) { power += x[i] * x[i]; peak = Math.Max(peak, Math.Abs(x[i])); }
                    if (peak > 0.99f) clipped++;
                    sk.Process(x.AsSpan(0, 2 * n), n);
                }
            };
            var sw = System.Diagnostics.Stopwatch.StartNew();
            rsp.Start();
            // a metà prova si sposta di 1 kHz: la frequenza deve cambiare senza fermare il flusso
            bool moved = false;
            while (sw.Elapsed.TotalSeconds < seconds)
            {
                Thread.Sleep(1000);
                lock (gate)
                {
                    double el = sw.Elapsed.TotalSeconds;
                    Console.WriteLine($"{el,5:0} s  {got / el,8:0} campioni/s (attesi {rsp.SampleRate})  livello {10 * Math.Log10(power / Math.Max(1, 2 * got) + 1e-20),6:0.0} dBFS  blocchi saturi {clipped}  canali {sk.ChannelCount}");
                }
                if (!moved && sw.Elapsed.TotalSeconds > seconds / 2)
                {
                    moved = true;
                    rsp.Tune(freq + 1000);
                    lock (gate) { sk.Clear(); sk.SetCenter(freq + 1000); }
                    Console.WriteLine($"  Tune {freq + 1000} Hz");
                }
            }
            rsp.Stop();
            lock (gate)
            {
                Console.WriteLine($"Campioni: {got} in {sw.Elapsed.TotalSeconds:0.0} s = {got / sw.Elapsed.TotalSeconds:0}/s");
                foreach (var c in System.Linq.Enumerable.Take(System.Linq.Enumerable.OrderByDescending(System.Linq.Enumerable.Where(sk.Channels, c => c.CharCount > 2), c => c.CharCount), 30))
                    Console.WriteLine($"{c.FrequencyHz / 1000.0,10:0.00} kHz {c.Wpm,4:0} WPM  {c.Text}");
            }
            return got > 0 ? 0 : 4;
        }

        private static int Probe(Dictionary<string, string> o)
        {
            using var deep = DeepCwModel.TryLoad()!;
            double rise = D(o, "rise", 5), off = D(o, "off", 150);
            var x = new MorseSynth { Wpm = 32, Amplitude = 0.5 * 31.6, RiseMs = rise, Seed = 3, PitchHz = 600 + off, LeadInMs = 300 }.Generate("TEST DL1ABC DL1ABC 5NN");
            var t = new MorseSynth { Wpm = 25, SnrDb = 6, Seed = 3, PitchHz = 600 }.Generate("VVV CQ CQ DE IZ0JNY");
            var y = o.ContainsKey("direct") ? new MorseSynth { SampleRate = 3200, Wpm = 32, Amplitude = 0.5 * 31.6, RiseMs = rise, Seed = 3, PitchHz = 600 + off, LeadInMs = 300 }.Generate("TEST DL1ABC DL1ABC 5NN") : new StreamResampler(8000, 3200).Process(x, x.Length);
            var y2 = new StreamResampler(8000, 3200).Process(t, t.Length);
            foreach (var (name, a) in new[] { ("vicino", y), ("bersaglio", y2) })
            {
                var st = new DeepCwStream(deep, 600);
                // magnitudine grezza: niente normalizzazione
                var sp = st.RawCenter(a);
                Array.Sort(sp);
                Console.WriteLine($"{name}: mediana {20 * Math.Log10(sp[sp.Length / 2] + 1e-12):0.0} dB  p90 {20 * Math.Log10(sp[(int)(sp.Length * 0.9)] + 1e-12):0.0}  max {20 * Math.Log10(sp[^1] + 1e-12):0.0}");
            }
            return 0;
        }

        private static double Score(string msg, string got)
        {
            got = string.Join(' ', got.Split(' ', StringSplitOptions.RemoveEmptyEntries));
            int k = got.IndexOf("CQ", StringComparison.Ordinal);
            return Math.Min(1, Cer(msg, k >= 0 ? got[k..] : got));
        }

        private static float[] Mix(float[] a, float[] b, double gb)
        {
            var r = (float[])a.Clone();
            for (int i = 0; i < r.Length && i < b.Length; i++) r[i] += (float)(gb * b[i]);
            return r;
        }

        /// <summary>AGC della radio: attacco 2 ms, rilascio 300 ms, sull'audio dopo il filtro di 500 Hz.</summary>
        private static float[] Agc(float[] x)
        {
            var y = new float[x.Length];
            double env = 1e-3, att = 1 - Math.Exp(-1 / (0.002 * 8000)), rel = 1 - Math.Exp(-1 / (0.3 * 8000));
            for (int i = 0; i < x.Length; i++)
            {
                double a = Math.Abs(x[i]);
                env += (a > env ? att : rel) * (a - env);
                y[i] = (float)(x[i] * 0.3 / Math.Max(env, 0.01));
            }
            return y;
        }

        private static float[] Qsb(float[] x, double depthDb, double hz)
        {
            var y = new float[x.Length];
            for (int i = 0; i < x.Length; i++)
            {
                double db = -depthDb * (0.5 + 0.5 * Math.Sin(2 * Math.PI * hz * i / 8000.0));
                y[i] = (float)(x[i] * Math.Pow(10, db / 20));
            }
            return y;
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
    }
}
