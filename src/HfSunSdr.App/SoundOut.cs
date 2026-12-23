// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Uscita audio del PC (PortAudio) per il suono della stazione seguita sull'SDR.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using HfSunSdr.Dsp;
using PortAudioSharp;

namespace HfSunSdr.App
{
    /// <summary>Suona una <see cref="AudioRing"/> (mono, 48 kHz) su una scheda audio del PC.</summary>
    public sealed class SoundOut : IDisposable
    {
        private readonly AudioRing _ring;
        private PortAudioSharp.Stream? _stream;
        private float[] _buf = new float[4096];
        private readonly int _channels;
        // il delegato deve restare vivo finché PortAudio lo chiama
        private readonly PortAudioSharp.Stream.Callback _callback;

        public string Name { get; }

        private SoundOut(AudioRing ring, string name, int channels)
        {
            _ring = ring; Name = name; _channels = channels;
            _callback = OnAudio;
        }

        /// <summary>Schede con uscite: indice e nome.</summary>
        public static List<(int index, string name)> Outputs()
        {
            var list = new List<(int, string)>();
            lock (SoundCard.InitLock)
            try
            {
                SoundCard.Inputs();   // inizializza PortAudio una volta sola
                for (int i = 0; i < PortAudio.DeviceCount; i++)
                {
                    var d = PortAudio.GetDeviceInfo(i);
                    if (d.maxOutputChannels > 0) list.Add((i, d.name));
                }
            }
            catch { }
            return list;
        }

        /// <summary>Nomi delle uscite, senza doppioni (per la scelta nelle impostazioni).</summary>
        public static List<string> OutputNames()
        {
            var names = new List<string>();
            foreach (var (_, n) in Outputs()) if (!names.Contains(n)) names.Add(n);
            return names;
        }

        /// <summary>Apre l'uscita che contiene <paramref name="wanted"/> nel nome (vuoto: quella di Windows) e comincia a suonare.</summary>
        public static SoundOut Open(string wanted, AudioRing ring) { lock (SoundCard.InitLock) return OpenLocked(wanted, ring); }

        private static SoundOut OpenLocked(string wanted, AudioRing ring)
        {
            var outs = Outputs();
            int dev = -1;
            if (!string.IsNullOrWhiteSpace(wanted))
            {
                foreach (var (i, n) in outs) if (string.Equals(n, wanted.Trim(), StringComparison.OrdinalIgnoreCase)) { dev = i; break; }
                if (dev < 0) foreach (var (i, n) in outs) if (n.Contains(wanted.Trim(), StringComparison.OrdinalIgnoreCase)) { dev = i; break; }
            }
            if (dev < 0) dev = PortAudio.DefaultOutputDevice;
            if (dev < 0) throw new InvalidOperationException(Lang.T("nessuna uscita audio", "no audio output"));
            var info = PortAudio.GetDeviceInfo(dev);
            int ch = Math.Clamp(info.maxOutputChannels, 1, 2);
            var so = new SoundOut(ring, info.name, ch);
            var p = new StreamParameters
            {
                device = dev,
                channelCount = ch,
                sampleFormat = SampleFormat.Float32,
                suggestedLatency = info.defaultHighOutputLatency,   // più margine: niente buchi se Windows tarda
                hostApiSpecificStreamInfo = IntPtr.Zero,
            };
            so._stream = new PortAudioSharp.Stream(null, p, SdrAudio.OutRate, 0, StreamFlags.ClipOff, so._callback, IntPtr.Zero);
            SoundCard.StreamOpened();
            so._stream.Start();
            return so;
        }

        private StreamCallbackResult OnAudio(IntPtr input, IntPtr output, uint frames, ref StreamCallbackTimeInfo time, StreamCallbackFlags flags, IntPtr user)
        {
            try
            {
                int n = (int)frames;
                if (output == IntPtr.Zero || n <= 0) return StreamCallbackResult.Continue;
                if (_buf.Length < n * _channels) _buf = new float[n * _channels * 2];
                _ring.Read(_buf.AsSpan(0, n));
                if (_channels == 2)
                    for (int i = n - 1; i >= 0; i--) { _buf[2 * i] = _buf[i]; _buf[2 * i + 1] = _buf[i]; }   // stesso suono a destra e a sinistra
                Marshal.Copy(_buf, 0, output, n * _channels);
            }
            catch { }
            return StreamCallbackResult.Continue;
        }

        public void Dispose()
        {
            try { _stream?.Stop(); } catch { }
            var s = _stream; _stream = null;
            if (s == null) return;
            try { s.Dispose(); } catch { }
            SoundCard.StreamClosed();
        }
    }
}
