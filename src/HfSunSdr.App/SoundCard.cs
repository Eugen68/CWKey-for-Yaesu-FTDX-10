// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using HfSunSdr.Rig;
using PortAudioSharp;

namespace HfSunSdr.App
{
    /// <summary>
    /// Ingresso da una scheda audio del PC con PortAudio (Windows, Linux, macOS): per il FTDX10 il «USB Audio CODEC»
    /// della radio. Mono (canale sinistro se la scheda è stereo), 48 kHz se la scheda li accetta.
    /// </summary>
    public sealed class SoundCard : IAudioSource, IIqSource
    {
        /// <summary>Nome con cui il FTDX10 (e le altre Yaesu recenti) si presenta al PC.</summary>
        public const string YaesuCodec = "USB Audio CODEC";

        private static readonly object InitLock = new();
        private static bool _init;
        /// <summary>Flussi PortAudio aperti (ingressi e uscite): con flussi aperti l'elenco non si può rileggere.</summary>
        private static int _openStreams;
        internal static void StreamOpened() => Interlocked.Increment(ref _openStreams);
        internal static void StreamClosed() => Interlocked.Decrement(ref _openStreams);

        /// <summary>
        /// Rilegge l'elenco delle schede audio: PortAudio lo legge una volta sola, quindi una scheda USB comparsa dopo
        /// l'avvio (la radio accesa o ricollegata dopo il programma) non si vedrebbe mai. PortAudio va chiuso e riaperto,
        /// cosa che fermerebbe i flussi aperti: si fa solo quando non ce ne sono (per esempio il suono dall'SDR è spento).
        /// </summary>
        public static bool Rescan()
        {
            lock (InitLock)
            {
                if (!_init || Volatile.Read(ref _openStreams) > 0) return false;
                try { PortAudio.Terminate(); } catch { }
                _init = false;
                PortAudio.Initialize();
                _init = true;
                return true;
            }
        }

        private readonly int _device;
        private readonly int _channels;
        private int _rate;
        /// <summary>Stereo come IQ (sinistro I, destro Q) invece che audio mono.</summary>
        private readonly bool _iqMode;
        private PortAudioSharp.Stream? _stream;
        private float[] _mono = new float[4096];
        // il delegato deve restare vivo finché PortAudio lo chiama
        private readonly PortAudioSharp.Stream.Callback _callback;

        public event Action<float[], int, int>? Samples;
        public event Action<float[], int, int>? Iq;
        public string Name { get; }
        public int SampleRate => _rate;

        private SoundCard(int device, string name, int channels, int rate, bool iqMode = false)
        {
            _device = device; Name = name; _channels = channels; _rate = rate; _iqMode = iqMode;
            _callback = OnAudio;
        }

        private static void Init()
        {
            lock (InitLock)
            {
                if (_init) return;
                PortAudio.Initialize();
                _init = true;
            }
        }

        /// <summary>Schede con ingressi: indice e nome.</summary>
        public static List<(int index, string name)> Inputs()
        {
            var list = new List<(int, string)>();
            try
            {
                Init();
                for (int i = 0; i < PortAudio.DeviceCount; i++)
                {
                    var d = PortAudio.GetDeviceInfo(i);
                    if (d.maxInputChannels > 0) list.Add((i, d.name));
                }
            }
            catch { }
            return list;
        }

        /// <summary>Nomi delle schede con ingressi, senza doppioni (per la scelta nelle impostazioni).</summary>
        public static List<string> InputNames()
        {
            var names = new List<string>();
            foreach (var (_, n) in Inputs()) if (!names.Contains(n)) names.Add(n);
            return names;
        }

        /// <summary>
        /// Apre la scheda che contiene <paramref name="wanted"/> nel nome (vuoto: la prima «USB Audio CODEC»).
        /// Null se non c'è.
        /// </summary>
        public static SoundCard? Open(string wanted)
        {
            Init();
            string key = string.IsNullOrWhiteSpace(wanted) ? YaesuCodec : wanted.Trim();
            int found = Find(key);
            // non c'è: forse è comparsa dopo l'avvio (radio accesa dopo il programma); si rilegge l'elenco e si riprova
            if (found < 0 && Rescan()) found = Find(key);
            if (found < 0) return null;
            var info = PortAudio.GetDeviceInfo(found);
            int ch = Math.Clamp(info.maxInputChannels, 1, 2);
            var sc = new SoundCard(found, info.name, ch, 48000);
            try { sc.OpenStream(48000, info.defaultLowInputLatency); }
            catch
            {
                // la scheda non accetta 48 kHz: la sua frequenza (il ricevitore si adatta)
                sc = new SoundCard(found, info.name, ch, (int)info.defaultSampleRate);
                sc.OpenStream(info.defaultSampleRate, info.defaultLowInputLatency);
            }
            return sc;
        }

        /// <summary>Indice della scheda: prima il nome uguale, poi quello che lo contiene (-1 se non c'è).</summary>
        private static int Find(string key)
        {
            var inputs = Inputs();
            foreach (var (i, n) in inputs) if (string.Equals(n, key, StringComparison.OrdinalIgnoreCase)) return i;
            foreach (var (i, n) in inputs) if (n.Contains(key, StringComparison.OrdinalIgnoreCase)) return i;
            // Windows può chiamare la scheda «USB AUDIO  CODEC» (due spazi): si confronta senza gli spazi in più
            string k = Squeeze(key);
            foreach (var (i, n) in inputs) if (Squeeze(n).Contains(k, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private static string Squeeze(string s) => string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        /// <summary>
        /// Apre una scheda stereo come IQ alla frequenza chiesta (48, 96 o 192 kHz); se la scheda non la accetta
        /// prova le più basse. Null se la scheda non c'è o è vuoto il nome.
        /// </summary>
        public static SoundCard? OpenIq(string wanted, int rate)
        {
            if (string.IsNullOrWhiteSpace(wanted)) return null;
            Init();
            int found = Find(wanted.Trim());
            if (found < 0) return null;
            var info = PortAudio.GetDeviceInfo(found);
            if (info.maxInputChannels < 2) throw new InvalidOperationException(Lang.T($"«{info.name}» non è stereo: per l'IQ servono due canali", $"\"{info.name}\" is not stereo: IQ needs two channels"));
            Exception? last = null;
            foreach (int r in new[] { rate, 192000, 96000, 48000 })
            {
                if (r > rate) continue;
                var sc = new SoundCard(found, info.name, 2, r, iqMode: true);
                try { sc.OpenStream(r, info.defaultHighInputLatency); return sc; }
                catch (Exception ex) { last = ex; sc.Dispose(); }
            }
            throw last ?? new InvalidOperationException(info.name);
        }

        private void OpenStream(double rate, double latency)
        {
            var p = new StreamParameters
            {
                device = _device,
                channelCount = _channels,
                sampleFormat = SampleFormat.Float32,
                suggestedLatency = latency,
                hostApiSpecificStreamInfo = IntPtr.Zero,
            };
            _stream = new PortAudioSharp.Stream(p, null, rate, 0, StreamFlags.ClipOff, _callback, IntPtr.Zero);
            StreamOpened();
        }

        private StreamCallbackResult OnAudio(IntPtr input, IntPtr output, uint frames, ref StreamCallbackTimeInfo time, StreamCallbackFlags flags, IntPtr user)
        {
            try
            {
                int n = (int)frames;
                if (input == IntPtr.Zero || n <= 0) return StreamCallbackResult.Continue;
                if (_mono.Length < n * _channels) _mono = new float[n * _channels * 2];
                Marshal.Copy(input, _mono, 0, n * _channels);
                if (_iqMode) { Iq?.Invoke(_mono, n, _rate); return StreamCallbackResult.Continue; }
                if (_channels > 1)
                    for (int i = 0; i < n; i++) _mono[i] = _mono[i * _channels];   // canale sinistro
                Samples?.Invoke(_mono, n, _rate);
            }
            catch { }
            return StreamCallbackResult.Continue;
        }

        public void Start() => _stream?.Start();

        public void Stop()
        {
            try { _stream?.Stop(); } catch { }
        }

        public void Dispose()
        {
            Stop();
            if (_stream != null) StreamClosed();
            try { _stream?.Dispose(); } catch { }
            _stream = null;
        }
    }
}
