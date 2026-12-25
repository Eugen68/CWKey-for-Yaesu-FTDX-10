// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Il flusso IQ dell'SDR verso un cavo audio virtuale, per un altro programma (CW Skimmer, HDSDR, SDR Console…).
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace HfSunSdr.Dsp
{
    /// <summary>
    /// Coda stereo (I a sinistra, Q a destra) tra il thread dell'IQ e la scheda audio. A differenza di
    /// <see cref="AudioRing"/> i campioni escono identici: niente recupero di velocità né sfumature, che in un IQ largo
    /// sposterebbero le frequenze. I due orologi (SDR e scheda) non sono uguali: ogni tanto la coda si vuota o si riempie
    /// e si riparte dalla scorta normale, con una sola interruzione.
    /// Se la scheda va più piano dell'IQ (192 → 96 → 48 kHz) si filtra e si dimezza: resta la parte centrale, pulita.
    /// </summary>
    public sealed class IqOut
    {
        private readonly float[] _buf;       // coppie I, Q
        private readonly int _cap, _prefill;
        private int _read, _count;
        private bool _playing;
        private readonly object _lock = new();
        private readonly Halver[] _halvers;
        private float[] _work = Array.Empty<float>();

        public int InRate { get; }
        public int OutRate { get; }
        /// <summary>Canali scambiati: Q a sinistra, I a destra (lo spettro si rovescia).</summary>
        public volatile bool Swap;
        /// <summary>Quante volte la coda si è vuotata o riempita del tutto.</summary>
        public int Underruns { get; private set; }
        public int Overruns { get; private set; }
        public int Count { get { lock (_lock) return _count; } }

        /// <summary>Si può passare da una frequenza all'altra (uguale, o la metà un numero intero di volte).</summary>
        public static bool CanConvert(int inRate, int outRate)
        {
            if (inRate <= 0 || outRate <= 0) return false;
            while (inRate > outRate && inRate % 2 == 0) inRate /= 2;
            return inRate == outRate;
        }

        public IqOut(int inRate, int outRate, double prefillSeconds = 0.2, double maxSeconds = 1)
        {
            if (!CanConvert(inRate, outRate)) throw new ArgumentException($"IQ {inRate} -> {outRate} Hz");
            InRate = inRate; OutRate = outRate;
            int steps = 0;
            for (int r = inRate; r > outRate; r /= 2) steps++;
            _halvers = new Halver[steps];
            for (int i = 0; i < steps; i++) _halvers[i] = new Halver();
            _cap = Math.Max(16, (int)(outRate * maxSeconds));
            _prefill = Math.Clamp((int)(outRate * prefillSeconds), 1, _cap / 2);
            _buf = new float[2 * _cap];
        }

        /// <summary>IQ alternati (I, Q); il blocco del chiamante non si tocca.</summary>
        public void Write(float[] iq, int pairs)
        {
            float[] src = iq;
            if (_halvers.Length > 0)
            {
                if (_work.Length < 2 * pairs) _work = new float[2 * pairs];
                Array.Copy(iq, _work, 2 * pairs);
                foreach (var h in _halvers) pairs = h.Process(_work, pairs);
                src = _work;
            }
            bool swap = Swap;
            lock (_lock)
            {
                for (int p = 0; p < pairs; p++)
                {
                    if (_count >= _cap)
                    {
                        // piena: restano gli ultimi campioni, quanto la scorta normale
                        _read = (_read + _count - _prefill) % _cap; _count = _prefill;
                        Overruns++;
                    }
                    int w = (_read + _count) % _cap;
                    float i = src[2 * p], q = src[2 * p + 1];
                    _buf[2 * w] = swap ? q : i; _buf[2 * w + 1] = swap ? i : q;
                    _count++;
                }
            }
        }

        /// <summary>Riempie <paramref name="frames"/> coppie stereo; quello che manca è silenzio. Restituisce le coppie vere.</summary>
        public int Read(Span<float> dest, int frames)
        {
            lock (_lock)
            {
                if (!_playing)
                {
                    if (_count < _prefill) { dest[..(2 * frames)].Clear(); return 0; }
                    _playing = true;
                }
                int n = Math.Min(frames, _count);
                for (int k = 0; k < n; k++)
                {
                    dest[2 * k] = _buf[2 * _read]; dest[2 * k + 1] = _buf[2 * _read + 1];
                    if (++_read >= _cap) _read = 0;
                }
                _count -= n;
                if (n < frames) { dest[(2 * n)..(2 * frames)].Clear(); _playing = false; Underruns++; }
                return n;
            }
        }

        /// <summary>
        /// Passa basso a mezza banda e un campione su due. Metà delle prese è zero: 95 prese (Blackman), piatto fino a circa
        /// l'88 % della banda che resta, oltre 70 dB fuori dalla zona di transizione.
        /// </summary>
        private sealed class Halver
        {
            private const int Taps = 95, Mid = Taps / 2;
            private static readonly float[] H = Build();
            private readonly float[] _i = new float[2 * Taps], _q = new float[2 * Taps];
            private int _p;
            private bool _odd;

            private static float[] Build()
            {
                var h = new float[Taps];
                double sum = 0;
                for (int n = 0; n < Taps; n++)
                {
                    int k = n - Mid;
                    double sinc = k == 0 ? 0.5 : k % 2 == 0 ? 0 : Math.Sin(Math.PI * k / 2) / (Math.PI * k);
                    double a = 2 * Math.PI * (n + 1) / (Taps + 1);
                    h[n] = (float)(sinc * (0.42 - 0.5 * Math.Cos(a) + 0.08 * Math.Cos(2 * a)));
                    sum += h[n];
                }
                for (int n = 0; n < Taps; n++) h[n] = (float)(h[n] / sum);
                return h;
            }

            /// <summary>Sul posto: restituisce le coppie rimaste.</summary>
            public int Process(float[] d, int pairs)
            {
                int o = 0;
                for (int p = 0; p < pairs; p++)
                {
                    _i[_p] = _i[_p + Taps] = d[2 * p];
                    _q[_p] = _q[_p + Taps] = d[2 * p + 1];
                    if (++_p >= Taps) _p = 0;
                    _odd = !_odd;
                    if (_odd) continue;
                    float a = H[Mid] * _i[_p + Mid], b = H[Mid] * _q[_p + Mid];
                    for (int n = (Mid + 1) % 2; n < Taps; n += 2) { a += H[n] * _i[_p + n]; b += H[n] * _q[_p + n]; }
                    d[2 * o] = a; d[2 * o + 1] = b; o++;
                }
                return o;
            }
        }
    }
}
