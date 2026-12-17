// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Il giornale dello skimmer: cosa è successo alle stazioni, un file di testo per sessione.
// Dallo skimmer di RttyDecoder (YO9VA).
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace HfSunSdr.Dsp
{
    /// <summary>
    /// Giornale dello skimmer: una riga per ogni cosa che succede a una stazione (TROVATA, NOMINATIVO, PAUSA, RIPRENDE,
    /// USCITA, con l'ultimo testo) e alla ricezione (AVVIO, CENTRO). Serve a ritrovare dopo chi c'era, quando e dove,
    /// e a capire perché una riga è sparita. Ogni riga arriva subito nel file (un programma chiuso di colpo lo lascia intero).
    /// </summary>
    public sealed class SkimmerJournal : IDisposable
    {
        private readonly TextWriter _w;
        private readonly object _lock = new();
        private readonly Func<DateTime> _now;
        private readonly Dictionary<int, State> _st = new();
        private bool _disposed;

        private sealed class State { public long Hz; public string Call = ""; public bool Paused; public double Snr; public int Chars; public string Text = ""; }

        public SkimmerJournal(TextWriter w, Func<DateTime>? utcNow = null) { _w = w; _now = utcNow ?? (() => DateTime.UtcNow); }

        /// <summary>Il file (null se il giornale scrive altrove).</summary>
        public string? Path { get; private init; }

        /// <summary>Righe scritte.</summary>
        public int Lines { get; private set; }

        /// <summary>Caratteri minimi perché una stazione entri nel giornale (come nell'elenco).</summary>
        public int MinChars { get; set; } = 3;

        public static string FileName(DateTime utc) => $"Skimmer_{utc:yyyyMMdd_HHmmss}Z.txt";

        /// <summary>Giornale nuovo in <paramref name="folder"/> (UTF-8, una riga alla volta su disco).</summary>
        public static SkimmerJournal Create(string folder, DateTime utc)
        {
            Directory.CreateDirectory(folder);
            string path = System.IO.Path.Combine(folder, FileName(utc));
            for (int n = 2; File.Exists(path); n++) path = System.IO.Path.Combine(folder, $"Skimmer_{utc:yyyyMMdd_HHmmss}Z_{n}.txt");
            var w = new StreamWriter(new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read), new UTF8Encoding(false)) { AutoFlush = true };
            var j = new SkimmerJournal(w) { Path = path };
            j.Raw($"# CWKey skimmer journal, started {utc:yyyy-MM-dd HH:mm:ss} UTC");
            j.Raw("# UTC time | event | kHz | dB | WPM | callsign | details (for PAUSE and GONE: the last text)");
            j.Raw("# Events: FOUND, CALL, PAUSE, BACK, GONE, START, CENTER");
            return j;
        }

        /// <summary>Una nota della ricezione (AVVIO, CENTRO…).</summary>
        public void Note(string kind, string details) => Write($"{_now():HH:mm:ss}  {kind,-7} {details}");

        /// <summary>
        /// Confronta le stazioni di adesso con quelle viste l'ultima volta e scrive cosa è cambiato.
        /// <paramref name="callOf"/>: il nominativo di una stazione (o null).
        /// </summary>
        public void Observe(IReadOnlyList<SkimmerChannel> chans, Func<SkimmerChannel, string?> callOf)
        {
            var seen = new HashSet<int>();
            foreach (var c in chans)
            {
                if (c.CharCount < MinChars) continue;
                seen.Add(c.Id);
                string call = callOf(c) ?? "";
                string text = c.Text;
                if (!_st.TryGetValue(c.Id, out var s))
                {
                    _st[c.Id] = s = new State { Hz = c.FrequencyHz, Call = call, Paused = c.Paused };
                    Station("FOUND", c.FrequencyHz, c.SnrDb, c.Wpm, call, "");
                }
                else
                {
                    if (call.Length > 0 && call != s.Call) { Station("CALL", c.FrequencyHz, c.SnrDb, c.Wpm, call, s.Call.Length > 0 ? "was " + s.Call : ""); s.Call = call; }
                    if (c.Paused && !s.Paused) Station("PAUSE", c.FrequencyHz, s.Snr, c.Wpm, s.Call, $"{c.CharCount} chars | {OneLine(text, 120)}");
                    if (!c.Paused && s.Paused) Station("BACK", c.FrequencyHz, c.SnrDb, c.Wpm, s.Call, "");
                    s.Paused = c.Paused;
                }
                s.Hz = c.FrequencyHz; s.Chars = c.CharCount; s.Text = text;
                if (!c.Paused) s.Snr = c.SnrDb;
            }
            foreach (var id in new List<int>(_st.Keys))
            {
                if (seen.Contains(id)) continue;
                var s = _st[id];
                _st.Remove(id);
                Station("GONE", s.Hz, s.Snr, double.NaN, s.Call, $"{s.Chars} chars | {OneLine(s.Text, 120)}");
            }
        }

        private void Station(string kind, long hz, double snr, double wpm, string call, string details) =>
            Write(string.Format(CultureInfo.InvariantCulture, "{0:HH:mm:ss}  {1,-7} {2,10:0.00} {3,4} {4,4} {5,-11} {6}",
                _now(), kind, hz / 1000.0, double.IsNaN(snr) ? "" : snr.ToString("0", CultureInfo.InvariantCulture),
                double.IsNaN(wpm) ? "" : wpm.ToString("0", CultureInfo.InvariantCulture), call, details).TrimEnd());

        /// <summary>Il testo su una riga, al più <paramref name="max"/> caratteri dalla fine.</summary>
        public static string OneLine(string text, int max)
        {
            var s = text.Replace('\r', ' ').Replace('\n', ' ');
            while (s.Contains("  ")) s = s.Replace("  ", " ");
            s = s.Trim();
            return s.Length <= max ? s : "…" + s[^max..];
        }

        private void Raw(string line) => Write(line);

        private void Write(string line)
        {
            lock (_lock)
            {
                if (_disposed) return;
                try { _w.WriteLine(line); Lines++; } catch (IOException) { }
            }
        }

        public void Dispose()
        {
            lock (_lock)
            {
                if (_disposed) return;
                _disposed = true;
                try { _w.Dispose(); } catch (IOException) { }
            }
        }
    }
}
