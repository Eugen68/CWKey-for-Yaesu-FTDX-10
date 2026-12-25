// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Uscita dell'IQ dell'SDR su una scheda audio stereo, di solito un cavo audio virtuale (VB-Cable, VAC).
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using HfSunSdr.Dsp;
using PortAudioSharp;

namespace HfSunSdr.App
{
    /// <summary>
    /// Manda l'IQ su un cavo audio. Su Windows si usa WASAPI, che non converte di nascosto: con MME un cavo impostato a
    /// 48 kHz taglierebbe la banda senza dirlo.
    /// </summary>
    public sealed class IqSoundOut : IDisposable
    {
        private const int PaWasapi = 13;
        [DllImport("portaudio", CallingConvention = CallingConvention.Cdecl)]
        private static extern int Pa_HostApiTypeIdToHostApiIndex(int type);

        private readonly IqOut _iq;
        private PortAudioSharp.Stream? _stream;
        private float[] _buf = new float[8192];
        // il delegato deve restare vivo finché PortAudio lo chiama
        private readonly PortAudioSharp.Stream.Callback _callback;

        public string Name { get; }
        public int InRate => _iq.InRate;
        public int OutRate => _iq.OutRate;
        /// <summary>Interruzioni: coda vuotata e coda piena.</summary>
        public (int Under, int Over) Stats => (_iq.Underruns, _iq.Overruns);

        private IqSoundOut(IqOut iq, string name) { _iq = iq; Name = name; _callback = OnAudio; }

        public void Write(float[] iq, int pairs, bool swap) { _iq.Swap = swap; _iq.Write(iq, pairs); }

        /// <summary>Indice di WASAPI (-1 se non c'è: Linux, macOS).</summary>
        private static int Wasapi()
        {
            if (!OperatingSystem.IsWindows()) return -1;
            try { return Pa_HostApiTypeIdToHostApiIndex(PaWasapi); } catch { return -1; }
        }

        private static readonly string[] CableWords = { "cable", "virtual", "vb-audio", "voicemeeter", "blackhole", "loopback", "vac" };
        private static bool IsCable(string name) => CableWords.Any(w => name.Contains(w, StringComparison.OrdinalIgnoreCase));

        /// <summary>Le uscite stereo per la scelta nelle impostazioni: prima i cavi virtuali.</summary>
        public static List<string> Names()
        {
            var names = new List<string>();
            lock (SoundCard.InitLock)
            {
                var outs = SoundOut.Outputs();
                int api = Wasapi();
                foreach (var (i, n) in outs)
                {
                    var d = PortAudio.GetDeviceInfo(i);
                    if ((api < 0 || d.hostApi == api) && d.maxOutputChannels >= 2 && !names.Contains(n)) names.Add(n);
                }
            }
            return names.OrderBy(n => IsCable(n) ? 0 : 1).ThenBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <summary>
        /// Apre il cavo scelto per un IQ a <paramref name="rate"/>. Nell'ordine: alla stessa frequenza; se il cavo è
        /// impostato più basso, alla sua, con la banda ridotta qui; se no lo converte Windows (cavo più veloce dell'IQ).
        /// Null se il cavo non c'è: mai un'altra uscita al suo posto, l'IQ negli altoparlanti è solo rumore.
        /// </summary>
        public static IqSoundOut? Open(string wanted, int rate)
        {
            lock (SoundCard.InitLock)
            {
                var outs = SoundOut.Outputs();
                int api = Wasapi();
                int main = -1;
                var others = new List<int>();
                foreach (var (i, n) in outs)
                {
                    if (PortAudio.GetDeviceInfo(i).maxOutputChannels < 2) continue;
                    bool same = string.Equals(n, wanted, StringComparison.OrdinalIgnoreCase);
                    if (same && main < 0 && (api < 0 || PortAudio.GetDeviceInfo(i).hostApi == api)) main = i;
                    // MME taglia i nomi a 31 caratteri
                    else if (same || (n.Length >= 31 && wanted.StartsWith(n, StringComparison.OrdinalIgnoreCase))) others.Add(i);
                }
                Exception? last = null;
                if (main >= 0)
                {
                    try { return OpenOn(main, wanted, rate, rate); } catch (Exception ex) { last = ex; }
                    int own = (int)PortAudio.GetDeviceInfo(main).defaultSampleRate;
                    if (own < rate && IqOut.CanConvert(rate, own))
                        try { return OpenOn(main, wanted, rate, own); } catch (Exception ex) { last = ex; }
                }
                foreach (int i in others)
                    try { return OpenOn(i, wanted, rate, rate); } catch (Exception ex) { last = ex; }
                if (last != null) throw last;
                return null;
            }
        }

        private static IqSoundOut OpenOn(int dev, string name, int inRate, int outRate)
        {
            var info = PortAudio.GetDeviceInfo(dev);
            var so = new IqSoundOut(new IqOut(inRate, outRate), name);
            var p = new StreamParameters
            {
                device = dev,
                channelCount = 2,
                sampleFormat = SampleFormat.Float32,
                suggestedLatency = Math.Max(0.05, info.defaultHighOutputLatency),
                hostApiSpecificStreamInfo = IntPtr.Zero,
            };
            so._stream = new PortAudioSharp.Stream(null, p, outRate, 0, StreamFlags.ClipOff, so._callback, IntPtr.Zero);
            SoundCard.StreamOpened();
            try { so._stream.Start(); }
            catch { so.Dispose(); throw; }
            return so;
        }

        private StreamCallbackResult OnAudio(IntPtr input, IntPtr output, uint frames, ref StreamCallbackTimeInfo time, StreamCallbackFlags flags, IntPtr user)
        {
            try
            {
                int n = (int)frames;
                if (output == IntPtr.Zero || n <= 0) return StreamCallbackResult.Continue;
                if (_buf.Length < 2 * n) _buf = new float[4 * n];
                _iq.Read(_buf, n);
                Marshal.Copy(_buf, 0, output, 2 * n);
            }
            catch { }
            return StreamCallbackResult.Continue;
        }

        public void Dispose()
        {
            var s = _stream; _stream = null;
            if (s == null) return;
            try { s.Stop(); } catch { }
            try { s.Dispose(); } catch { }
            SoundCard.StreamClosed();
        }
    }
}
