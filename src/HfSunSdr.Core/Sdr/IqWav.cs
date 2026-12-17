// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Registrazione e riproduzione dell'IQ, dallo skimmer RTTY di RttyDecoder (HamSdr).
// Copyright (c) 2026 Eugen Trifu, YO9VA - licenza MIT; in CWKey sotto GPL-3.0-or-later.
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using HfSunSdr.Rig;

namespace HfSunSdr.Sdr
{
    /// <summary>
    /// Inregistreaza IQ intr-un WAV stereo PCM 16 bit (I stanga, Q dreapta), cu un chunk "auxi" (ca HDSDR / SDRuno: ora
    /// si frecventa centrala), deci fisierul se deschide cu frecventa corecta si in acele programe. Scrie pe un fir
    /// propriu: firul receptorului doar copiaza blocul, discul (sau un antivirus) nu-l opreste niciodata. Antetul se
    /// rescrie la cateva secunde, deci si un fisier intrerupt brusc (pana de curent) ramane citibil.
    /// </summary>
    public sealed class IqRecorder : IDisposable
    {
        private readonly BlockingCollection<float[]> _queue = new(boundedCapacity: 2000);
        private readonly Thread _thread;
        private readonly FileStream _file;
        private readonly DateTime _startUtc;
        private long _pairs, _dropped;
        private Exception? _error;

        /// <summary>Cat de des se rescrie antetul (secunde de IQ).</summary>
        public const double HeaderEverySeconds = 2;

        public IqRecorder(string path, int sampleRate, long centerHz)
        {
            if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
            Path = path;
            SampleRate = sampleRate;
            CenterHz = centerHz;
            _startUtc = DateTime.UtcNow;
            _file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, 1 << 20);
            WriteHeader(DateTime.UtcNow);
            _thread = new Thread(Run) { IsBackground = true, Name = "IQ recorder" };
            _thread.Start();
        }

        public string Path { get; }
        public int SampleRate { get; }
        public long CenterHz { get; }

        /// <summary>Perechi IQ scrise.</summary>
        public long Pairs => Interlocked.Read(ref _pairs);

        /// <summary>Secunde de IQ scrise.</summary>
        public double Seconds => Pairs / (double)SampleRate;

        /// <summary>Marimea fisierului (octeti).</summary>
        public long Bytes => HeaderBytes + Pairs * 4;

        /// <summary>Blocuri pierdute pentru ca discul nu a tinut pasul (coada plina).</summary>
        public long Dropped => Interlocked.Read(ref _dropped);

        /// <summary>Eroarea de scriere (disc plin...), dupa care inregistrarea s-a oprit; null daca merge.</summary>
        public Exception? Error => Volatile.Read(ref _error);

        /// <summary>Copiaza blocul (I, Q intercalate) si se intoarce imediat.</summary>
        public void Write(float[] iq, int pairs)
        {
            if (pairs <= 0 || _queue.IsAddingCompleted || Error != null) return;
            var copy = new float[2 * pairs];
            Array.Copy(iq, copy, 2 * pairs);
            try { if (!_queue.TryAdd(copy)) Interlocked.Increment(ref _dropped); }
            catch (InvalidOperationException) { }   // oprit intre timp
        }

        private void Run()
        {
            var bytes = new byte[0];
            long nextHeader = (long)(HeaderEverySeconds * SampleRate);
            try
            {
                foreach (var block in _queue.GetConsumingEnumerable())
                {
                    if (bytes.Length < block.Length * 2) bytes = new byte[block.Length * 2];
                    for (int i = 0; i < block.Length; i++)
                    {
                        float v = block[i] * 32768f;
                        short s = v >= 32767f ? short.MaxValue : v <= -32768f ? short.MinValue : (short)MathF.Round(v);
                        bytes[2 * i] = (byte)s;
                        bytes[2 * i + 1] = (byte)(s >> 8);
                    }
                    _file.Write(bytes, 0, block.Length * 2);
                    long pairs = Interlocked.Add(ref _pairs, block.Length / 2);
                    if (pairs >= nextHeader)
                    {
                        nextHeader = pairs + (long)(HeaderEverySeconds * SampleRate);
                        UpdateHeader(DateTime.UtcNow);
                    }
                }
                UpdateHeader(DateTime.UtcNow);
            }
            catch (Exception e)
            {
                Volatile.Write(ref _error, e);
                _queue.CompleteAdding();
            }
        }

        // ------------------------------------------------------------------
        // Antetul: RIFF, fmt (PCM 16 bit stereo), auxi, data
        // ------------------------------------------------------------------

        /// <summary>"auxi" ca la SpectraVue / HDSDR: doua SYSTEMTIME, apoi frecventa centrala si rata (DWORD).</summary>
        internal const int AuxiBytes = 68;
        internal const int HeaderBytes = 12 + 24 + 8 + AuxiBytes + 8;

        private void WriteHeader(DateTime stopUtc)
        {
            var h = new byte[HeaderBytes];
            using (var w = new BinaryWriter(new MemoryStream(h)))
            {
                long data = Pairs * 4;
                w.Write(Encoding.ASCII.GetBytes("RIFF"));
                w.Write((uint)Math.Min(uint.MaxValue, HeaderBytes - 8 + data));
                w.Write(Encoding.ASCII.GetBytes("WAVE"));
                w.Write(Encoding.ASCII.GetBytes("fmt "));
                w.Write(16);
                w.Write((ushort)1); w.Write((ushort)2);   // PCM, stereo
                w.Write(SampleRate); w.Write(SampleRate * 4);
                w.Write((ushort)4); w.Write((ushort)16);
                w.Write(Encoding.ASCII.GetBytes("auxi"));
                w.Write(AuxiBytes);
                WriteSystemTime(w, _startUtc);
                WriteSystemTime(w, stopUtc);
                w.Write((uint)Math.Clamp(CenterHz, 0, uint.MaxValue));   // CenterFreq
                w.Write((uint)SampleRate);                              // ADFrequency
                w.Write(0u);                                            // IFFrequency
                w.Write((uint)SampleRate);                              // Bandwidth
                w.Write(0u);                                            // IQOffset
                for (int i = 0; i < 4; i++) w.Write(0u);                // Unused
                w.Write(Encoding.ASCII.GetBytes("data"));
                w.Write((uint)Math.Min(uint.MaxValue, data));
            }
            _file.Position = 0;
            _file.Write(h, 0, h.Length);
        }

        private void UpdateHeader(DateTime stopUtc)
        {
            long end = _file.Position;
            WriteHeader(stopUtc);
            _file.Position = Math.Max(end, HeaderBytes);
            _file.Flush(flushToDisk: false);
        }

        private static void WriteSystemTime(BinaryWriter w, DateTime t)
        {
            w.Write((ushort)t.Year); w.Write((ushort)t.Month); w.Write((ushort)t.DayOfWeek); w.Write((ushort)t.Day);
            w.Write((ushort)t.Hour); w.Write((ushort)t.Minute); w.Write((ushort)t.Second); w.Write((ushort)t.Millisecond);
        }

        /// <summary>Numele fisierului: IQ_20261214_101500Z_14080000Hz_96k.wav (ora UTC, centrul, rata).</summary>
        public static string FileName(DateTime utc, long centerHz, int sampleRate) =>
            string.Create(CultureInfo.InvariantCulture, $"IQ_{utc:yyyyMMdd_HHmmss}Z_{centerHz}Hz_{sampleRate / 1000}k.wav");

        /// <summary>Opreste: scrie tot ce e in coada si inchide fisierul.</summary>
        public void Dispose()
        {
            _queue.CompleteAdding();
            _thread.Join(10_000);
            try { _file.Dispose(); } catch (IOException) { }
        }
    }

    /// <summary>
    /// IQ dintr-un fisier WAV stereo (I pe stanga, Q pe dreapta), PCM 16 bit sau float 32: inregistrari HDSDR, SDR
    /// Console, SDRuno, inregistrarile skimmer-ului (<see cref="IqRecorder"/>) sau fisiere de test. Centrul RF il da cine
    /// deschide fisierul (<see cref="WavIqReader.CenterOf"/> il gaseste in chunk-ul "auxi" sau in nume). Citeste pe un fir propriu, in timp real sau cat de repede poate.
    /// </summary>
    public sealed class WavIqSource : ITunableIqSource
    {
        private readonly string _path;
        private readonly bool _realTime;
        private Thread? _thread;
        private volatile bool _stop;
        private volatile bool _paused;
        private long _position;

        /// <summary>Alla fine del file si riparte da capo (CWKey: lo skimmer resta acceso).</summary>
        public bool Loop { get; init; }

        /// <summary>In pausa: non manda IQ finché non riparte (dal punto dov'era).</summary>
        public bool Paused { get => _paused; set => _paused = value; }

        /// <summary>Durata del file (secondi).</summary>
        public double DurationSeconds { get; }

        /// <summary>Punto del file a cui è arrivata la riproduzione (secondi).</summary>
        public double PositionSeconds => Interlocked.Read(ref _position) / (double)SampleRate;

        /// <summary>Blocurile trimise: 20 ms.</summary>
        public const double BlockSeconds = 0.02;

        public WavIqSource(string path, long centerHz, bool realTime = true)
        {
            _path = path;
            _realTime = realTime;
            CenterHz = centerHz;
            using var r = WavIqReader.Open(path);
            SampleRate = r.SampleRate;
            DurationSeconds = r.Pairs / (double)Math.Max(1, r.SampleRate);
            Name = Path.GetFileName(path);
        }

        public string Name { get; }
        public int SampleRate { get; }
        public long CenterHz { get; }

        public event Action<float[], int, int>? Iq;
        public event Action<string>? Log;

        /// <summary>Il centro è quello della registrazione: non si sposta.</summary>
        public void Tune(long hz) { }

        /// <summary>Fisierul s-a terminat (pe firul sursei).</summary>
        public event Action? Finished;

        public void Start()
        {
            if (_thread != null) return;
            _stop = false;
            _thread = new Thread(Run) { IsBackground = true, Name = "WAV IQ" };
            _thread.Start();
        }

        public void Stop()
        {
            _stop = true;
            var t = _thread;
            if (t != null && t != Thread.CurrentThread) t.Join(2000);
            _thread = null;
        }

        private void Run()
        {
            try
            {
                int block = Math.Max(1, (int)(SampleRate * BlockSeconds));
                var buf = new float[2 * block];
                var clock = Stopwatch.StartNew();
                long sent = 0, paced = 0;
                do
                {
                    using var r = WavIqReader.Open(_path);
                    Interlocked.Exchange(ref _position, 0);
                    int n;
                    while (!_stop)
                    {
                        if (_paused)
                        {
                            Thread.Sleep(50);
                            clock.Restart(); paced = 0;   // alla ripresa il tempo reale riparte da qui
                            continue;
                        }
                        if ((n = r.Read(buf, block)) <= 0) break;
                        Iq?.Invoke(buf, n, SampleRate);
                        sent += n; paced += n;
                        Interlocked.Add(ref _position, n);
                        if (_realTime)
                        {
                            double ahead = (double)paced / SampleRate - clock.Elapsed.TotalSeconds;
                            if (ahead > 0) Thread.Sleep(TimeSpan.FromSeconds(ahead));
                        }
                    }
                    if (Loop && !_stop) try { Log?.Invoke("WAV IQ: " + Lang.T("fine del file, riparto da capo", "end of file, starting again")); } catch { }
                }
                while (Loop && !_stop && sent > 0);
            }
            catch (Exception e) { try { Log?.Invoke("WAV IQ: " + e.Message); } catch { } }
            if (!_stop) try { Finished?.Invoke(); } catch { }
        }

        public void Dispose() => Stop();
    }

    /// <summary>Citeste un WAV IQ stereo (PCM 16 bit sau float 32) in perechi I, Q float.</summary>
    public sealed class WavIqReader : IDisposable
    {
        private readonly BinaryReader _r;
        private long _left;   // octeti de date ramasi
        private readonly bool _float;

        public int SampleRate { get; }
        /// <summary>Numarul de perechi IQ din fisier.</summary>
        public long Pairs { get; }

        /// <summary>Frecventa centrala din chunk-ul "auxi" (HDSDR, SDRuno, inregistrarile skimmer-ului), sau null.</summary>
        public long? CenterHz { get; }

        private WavIqReader(BinaryReader r, int rate, bool isFloat, long dataBytes, long? centerHz)
        {
            _r = r; SampleRate = rate; _float = isFloat; _left = dataBytes; CenterHz = centerHz;
            Pairs = dataBytes / (isFloat ? 8 : 4);
        }

        /// <summary>
        /// Frecventa centrala a unei inregistrari: din chunk-ul "auxi", altfel din nume ("_14080000Hz", HDSDR "_14080kHz"),
        /// sau null (atunci o da utilizatorul).
        /// </summary>
        public static long? CenterOf(string path)
        {
            try
            {
                using var r = Open(path);
                if (r.CenterHz is > 0) return r.CenterHz;
            }
            catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { }
            // in Hz almeno 5 cifre, in kHz anche 3 o 4 (HDSDR sui 160, 80 e 40 m: «_1838kHz», «_7025kHz»)
            var m = System.Text.RegularExpressions.Regex.Match(System.IO.Path.GetFileNameWithoutExtension(path), @"_(?:(\d{5,10})Hz|(\d{3,7})kHz)(?:_|$)",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            if (m.Groups[1].Success) return long.TryParse(m.Groups[1].Value, out long hz) ? hz : null;
            return long.TryParse(m.Groups[2].Value, out long khz) ? khz * 1000 : null;
        }

        public static WavIqReader Open(string path)
        {
            var r = new BinaryReader(File.OpenRead(path));
            try
            {
                if (new string(r.ReadChars(4)) != "RIFF") throw new InvalidDataException("Nu e un fisier WAV (RIFF).");
                r.ReadUInt32();
                if (new string(r.ReadChars(4)) != "WAVE") throw new InvalidDataException("Nu e un fisier WAV (WAVE).");
                int channels = 0, rate = 0, bits = 0, format = 0;
                long? center = null;
                while (r.BaseStream.Position + 8 <= r.BaseStream.Length)
                {
                    string id = new(r.ReadChars(4));
                    long size = r.ReadUInt32();
                    long next = r.BaseStream.Position + size + (size & 1);
                    if (id == "fmt ")
                    {
                        format = r.ReadUInt16();
                        channels = r.ReadUInt16();
                        rate = r.ReadInt32();
                        r.ReadInt32(); r.ReadUInt16();
                        bits = r.ReadUInt16();
                        // WAVE_FORMAT_EXTENSIBLE: formatul adevarat e in primii doi octeti ai GUID-ului
                        if (format == 0xFFFE && size >= 26) { r.ReadUInt16(); r.ReadUInt32(); format = r.ReadUInt16(); }
                    }
                    else if (id == "auxi" && size >= 36)
                    {
                        r.ReadBytes(32);   // ora de start si de stop (SYSTEMTIME)
                        uint hz = r.ReadUInt32();
                        if (hz > 0) center = hz;
                    }
                    else if (id == "data")
                    {
                        if (channels != 2) throw new InvalidDataException($"IQ inseamna stereo (I si Q); fisierul are {channels} canale.");
                        bool isFloat = format == 3 && bits == 32;
                        if (!isFloat && !(format == 1 && bits == 16))
                            throw new InvalidDataException($"Format WAV nesuportat pentru IQ ({format}, {bits} biti): doar PCM 16 bit sau float 32.");
                        return new WavIqReader(r, rate, isFloat, Math.Min(size, r.BaseStream.Length - r.BaseStream.Position), center);
                    }
                    r.BaseStream.Position = next;
                }
                throw new InvalidDataException("Fisierul WAV nu are date.");
            }
            catch
            {
                r.Dispose();
                throw;
            }
        }

        /// <summary>Citeste cel mult <paramref name="maxPairs"/> perechi in <paramref name="iq"/> (I, Q intercalate); intoarce cate.</summary>
        public int Read(float[] iq, int maxPairs)
        {
            int bytesPerPair = _float ? 8 : 4;
            int n = (int)Math.Min(maxPairs, _left / bytesPerPair);
            for (int i = 0; i < n; i++)
            {
                if (_float) { iq[2 * i] = _r.ReadSingle(); iq[2 * i + 1] = _r.ReadSingle(); }
                else { iq[2 * i] = _r.ReadInt16() / 32768f; iq[2 * i + 1] = _r.ReadInt16() / 32768f; }
            }
            _left -= (long)n * bytesPerPair;
            return n;
        }

        /// <summary>Scrie un WAV IQ stereo float 32 (pentru teste si inregistrari).</summary>
        public static void Write(string path, float[] iq, int pairs, int rate)
        {
            using var w = new BinaryWriter(File.Create(path));
            int data = pairs * 8;
            w.Write("RIFF".ToCharArray()); w.Write(36 + data); w.Write("WAVE".ToCharArray());
            w.Write("fmt ".ToCharArray()); w.Write(16); w.Write((ushort)3); w.Write((ushort)2);
            w.Write(rate); w.Write(rate * 8); w.Write((ushort)8); w.Write((ushort)32);
            w.Write("data".ToCharArray()); w.Write(data);
            for (int i = 0; i < 2 * pairs; i++) w.Write(iq[i]);
        }

        public void Dispose() => _r.Dispose();
    }
}
