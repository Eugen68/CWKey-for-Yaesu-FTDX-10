// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Il suono di una stazione presa dal flusso IQ dell'SDR, per ascoltarla senza muovere la radio.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace HfSunSdr.Dsp
{
    /// <summary>
    /// Ricevitore CW dentro il flusso IQ: la stazione a <see cref="OffsetHz"/> dal centro viene portata a zero con un fasore,
    /// filtrata e ridotta a circa 12 kHz (FIR), filtrata stretta (<see cref="WidthHz"/>, FIR complesso), regolata in volume
    /// da un AGC e poi spostata sul tono <see cref="PitchHz"/> a 48 kHz (parte reale, la banda è una sola).
    /// L'audio va in <see cref="Output"/>, che la scheda audio legge dall'altro thread.
    /// </summary>
    public sealed class SdrAudio
    {
        public const int OutRate = 48000;
        private const double MidTarget = 12000;

        public int InRate { get; }
        private readonly int _dec;
        private readonly double _mid;

        // primo stadio: fasore e FIR passa basso con decimazione (si calcola solo un campione ogni _dec)
        private double _c = 1, _s;
        private int _renorm;
        private readonly float[] _t1;
        private readonly float[] _h1i, _h1q;
        private int _p1, _n1;

        // secondo stadio: FIR stretto a ~12 kHz
        private float[] _t2 = Array.Empty<float>();
        private float[] _h2i = Array.Empty<float>(), _h2q = Array.Empty<float>();
        private int _p2, _n2seen;
        private int _builtWidth;

        // AGC e uscita a 48 kHz
        private double _peak = 1e-6;
        private bool _primed;
        private double _prevI, _prevQ, _curI, _curQ, _frac;
        private double _phase;
        private float[] _out = new float[4096];

        /// <summary>Distanza della stazione dal centro nel flusso IQ così com'è (Hz; con lo specchio è il contrario della frequenza vera).</summary>
        public double OffsetHz { get; set; }
        /// <summary>Spettro rovesciato (come «Mirror» dello skimmer): il tono sale quando la stazione sale anche così.</summary>
        public bool Mirror { get; set; }

        /// <summary>Punta una frequenza vera, dato il centro dell'IQ e lo specchio.</summary>
        public void Tune(long hz, long centerHz, bool mirror) { Mirror = mirror; OffsetHz = (hz - centerHz) * (mirror ? -1.0 : 1.0); }
        /// <summary>Tono a cui si sente la stazione (Hz).</summary>
        public double PitchHz { get; set; } = 600;
        /// <summary>Larghezza del filtro (Hz): 250, 500 o 1000.</summary>
        public int WidthHz { get; set; } = 500;
        /// <summary>AGC acceso; spento, il guadagno resta quello di quel momento (si regola con il volume).</summary>
        public bool Agc { get; set; } = true;
        /// <summary>Quanto ci mette l'AGC a risalire dopo un segnale forte (secondi): 0,25 veloce, 1 medio, 3 lento.</summary>
        public double AgcDecaySeconds { get; set; } = 1;
        /// <summary>Volume da 0 a 2 (dopo l'AGC; sopra 1 più forte, il picco resta entro ±1).</summary>
        public double Volume { get; set; } = 0.7;
        /// <summary>Dove va l'audio (48 kHz, mono).</summary>
        public AudioRing Output { get; }
        /// <summary>
        /// Se c'è, l'audio (48 kHz, mono) va qui invece che in <see cref="Output"/>, sul thread dell'IQ: per il
        /// decodificatore, che non deve aspettare una scheda audio.
        /// </summary>
        public Action<float[], int>? Sink { get; set; }

        public SdrAudio(int inRate, AudioRing? output = null)
        {
            InRate = inRate;
            Output = output ?? new AudioRing(OutRate, 0.3, catchUp: false);
            _dec = Math.Max(1, (int)Math.Round(inRate / MidTarget));
            _mid = (double)inRate / _dec;
            // passa basso a 3 kHz: tutto quello che resta dopo la decimazione è entro ±6 kHz
            int n = 8 * _dec + 1;
            _t1 = Lowpass(n, 3000 / (double)inRate);
            _h1i = new float[2 * n]; _h1q = new float[2 * n];
        }

        /// <summary>Frequenza intermedia (Hz) dopo la prima decimazione.</summary>
        public double MidRate => _mid;

        /// <summary>FIR passa basso a finestra di Blackman, guadagno 1 in continua; <paramref name="fc"/> in cicli per campione.</summary>
        private static float[] Lowpass(int n, double fc)
        {
            var t = new float[n];
            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double k = i - (n - 1) / 2.0;
                double sinc = k == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * k) / (Math.PI * k);
                double a = 2 * Math.PI * i / (n - 1);
                double win = 0.42 - 0.5 * Math.Cos(a) + 0.08 * Math.Cos(2 * a);
                t[i] = (float)(sinc * win); sum += t[i];
            }
            for (int i = 0; i < n; i++) t[i] = (float)(t[i] / sum);
            return t;
        }

        private void BuildNarrow()
        {
            int w = Math.Clamp(WidthHz, 100, 3000);
            if (w == _builtWidth) return;
            _builtWidth = w;
            // Blackman: transizione ≈ 5,5 · fs / n. Fino a 500 Hz bastano 301 prese (circa 220 Hz a 12 kHz); più stretto
            // il filtro si allunga perché la transizione resti sotto il 60 % della larghezza (150 Hz: circa 730 prese)
            int n = (int)Math.Clamp(5.5 * _mid / (0.6 * w), 301, 1201) | 1;
            _t2 = Lowpass(n, w / 2.0 / _mid);
            _h2i = new float[2 * n]; _h2q = new float[2 * n]; _p2 = 0;
        }

        /// <summary>IQ alternati (I, Q): l'audio prodotto va in <see cref="Output"/>.</summary>
        public void Process(ReadOnlySpan<float> iq, int pairs)
        {
            BuildNarrow();
            double w = -2 * Math.PI * OffsetHz / InRate;
            double wc = Math.Cos(w), ws = Math.Sin(w);
            int n1 = _t1.Length, n2 = _t2.Length;
            int o = 0;
            int need = (int)(pairs / (double)_dec * (OutRate / _mid)) + 16;
            if (_out.Length < need) _out = new float[need * 2];
            double pitchStep = 2 * Math.PI * PitchHz / OutRate;
            double step = _mid / OutRate;
            double vol = Math.Clamp(Volume, 0, 2);
            for (int p = 0; p < pairs; p++)
            {
                double x = iq[2 * p], y = iq[2 * p + 1];
                double re = x * _c - y * _s, im = x * _s + y * _c;
                double nc = _c * wc - _s * ws; _s = _c * ws + _s * wc; _c = nc;
                if (++_renorm >= 4096) { _renorm = 0; double g = 1 / Math.Sqrt(_c * _c + _s * _s); _c *= g; _s *= g; }
                _h1i[_p1] = _h1i[_p1 + n1] = (float)re;
                _h1q[_p1] = _h1q[_p1 + n1] = (float)im;
                if (++_p1 >= n1) _p1 = 0;
                if (++_n1 < _dec) continue;
                _n1 = 0;
                // primo stadio
                double ai = 0, aq = 0;
                for (int k = 0; k < n1; k++) { float t = _t1[k]; ai += t * _h1i[_p1 + k]; aq += t * _h1q[_p1 + k]; }
                // secondo stadio (stretto)
                _h2i[_p2] = _h2i[_p2 + n2] = (float)ai;
                _h2q[_p2] = _h2q[_p2 + n2] = (float)aq;
                if (++_p2 >= n2) _p2 = 0;
                double bi = 0, bq = 0;
                for (int k = 0; k < n2; k++) { float t = _t2[k]; bi += t * _h2i[_p2 + k]; bq += t * _h2q[_p2 + k]; }
                // AGC: sale subito, scende in circa 1 s (le pause tra i caratteri non alzano il rumore)
                double env = Math.Sqrt(bi * bi + bq * bq);
                // all'avvio l'AGC parte dal livello del segnale, non da zero: niente colpo forte all'inizio
                if (!_primed && _n2seen++ >= n2) { _primed = true; _peak = Math.Max(env * 2, 1e-7); }
                if (Agc)
                {
                    if (env > _peak) _peak += (env - _peak) * 0.3;
                    else _peak *= 1 - 1 / (_mid * Math.Clamp(AgcDecaySeconds, 0.05, 10));
                }
                if (_peak < 1e-7) _peak = 1e-7;
                double gain = _primed ? 0.3 / _peak : 0;   // finché il filtro si riempie: silenzio
                _prevI = _curI; _prevQ = _curQ;
                _curI = bi * gain; _curQ = (Mirror ? -bq : bq) * gain;
                // a 48 kHz: interpolazione lineare della banda base (stretta, quindi quasi perfetta) e tono
                while (_frac < 1)
                {
                    double zi = _prevI + (_curI - _prevI) * _frac, zq = _prevQ + (_curQ - _prevQ) * _frac;
                    double v = (zi * Math.Cos(_phase) - zq * Math.Sin(_phase)) * vol;
                    _phase += pitchStep;
                    if (_phase > Math.PI) _phase -= 2 * Math.PI;
                    if (o >= _out.Length) Array.Resize(ref _out, _out.Length * 2);
                    _out[o++] = (float)Math.Clamp(v, -1, 1);
                    _frac += step;
                }
                _frac -= 1;
            }
            if (o <= 0) return;
            if (Sink is { } sink) sink(_out, o);
            else Output.Write(_out.AsSpan(0, o));
        }
    }

    /// <summary>
    /// Coda dell'audio tra chi lo produce (il thread dell'IQ, a scatti: lo skimmer e DeepCW lavorano a blocchi) e chi lo
    /// suona (la scheda audio, regolare). Senza attenzione ogni buco o salto si sente come una pocnitura:
    /// <list type="bullet">
    /// <item>si comincia a suonare solo con <c>prefillSeconds</c> di scorta (anche dopo un buco);</item>
    /// <item>un buco (la coda si vuota) chiude con una breve sfumatura e riparte sfumando;</item>
    /// <item>se la coda supera <c>maxSeconds</c> (la riproduzione di un file corre) si salta avanti alla scorta normale,
    /// con una dissolvenza tra il vecchio e il nuovo invece di un salto.</item>
    /// </list>
    /// </summary>
    public sealed class AudioRing
    {
        private const int Fade = 240;   // 5 ms a 48 kHz
        private readonly float[] _buf;
        private readonly int _max, _prefill;
        private int _read, _count, _fadeIn;
        private bool _playing, _catchUp;
        private double _frac;
        private readonly int _high, _low;
        private readonly bool _canCatchUp;
        private readonly object _lock = new();

        private float _gain = 1;
        /// <summary>Uscita in silenzio (in trasmissione), con una sfumatura di 5 ms; la coda continua a scorrere.</summary>
        public volatile bool Muted;

        public AudioRing(int rate, double maxSeconds, double prefillSeconds = 0.12, bool catchUp = true)
        {
            _canCatchUp = catchUp;
            _buf = new float[rate * 2];
            _max = Math.Max(1, (int)(rate * maxSeconds));
            _prefill = Math.Clamp((int)(rate * prefillSeconds), 0, _max / 2);
            // dopo una raffica la coda si svuota piano suonando il 2 % più veloce (12 Hz su 600, non si sente), non saltando
            _high = Math.Min(_max - 1, _prefill * 2);
            _low = Math.Max(1, _prefill * 4 / 3);
        }

        /// <summary>Campioni in attesa.</summary>
        public int Count { get { lock (_lock) return _count; } }
        /// <summary>Quante volte la coda si è vuotata mentre suonava (buchi).</summary>
        public int Underruns { get; private set; }
        /// <summary>Quante volte si è saltato avanti perché la coda era troppo piena.</summary>
        public int Drops { get; private set; }

        public void Write(ReadOnlySpan<float> s)
        {
            lock (_lock)
            {
                foreach (float v in s)
                {
                    int w = (_read + _count) % _buf.Length;
                    _buf[w] = v;
                    if (_count < _buf.Length) _count++; else _read = (_read + 1) % _buf.Length;
                }
                if (_count > _max)
                {
                    // si salta alla scorta normale; i primi campioni dopo il salto sfumano da quelli che si sarebbero suonati
                    int keep = Math.Max(_prefill, Fade), drop = _count - keep;
                    int from = _read, to = (_read + drop) % _buf.Length;
                    for (int i = 0; i < Fade; i++)
                    {
                        float t = (i + 1) / (float)Fade;
                        int fi = (from + i) % _buf.Length, ti = (to + i) % _buf.Length;
                        _buf[ti] = _buf[fi] * (1 - t) + _buf[ti] * t;
                    }
                    _read = to; _count = keep;
                    Drops++;
                }
            }
        }

        /// <summary>Riempie <paramref name="dest"/>; quello che manca è silenzio. Restituisce i campioni veri.</summary>
        public int Read(Span<float> dest)
        {
            lock (_lock)
            {
                if (!_playing)
                {
                    if (_count < Math.Max(1, _prefill)) { dest.Clear(); return 0; }
                    _playing = true; _fadeIn = Fade;
                }
                if (_canCatchUp && _count > _high) _catchUp = true; else if (_count < _low) _catchUp = false;
                double speed = _catchUp ? 1.02 : 1.0;
                int n = 0;
                while (n < dest.Length && _count > 0)
                {
                    float a = _buf[_read], b = _count > 1 ? _buf[(_read + 1) % _buf.Length] : a;
                    float v = a + (b - a) * (float)_frac;
                    if (_fadeIn > 0) { v *= 1 - _fadeIn / (float)Fade; _fadeIn--; }
                    float target = Muted ? 0 : 1;
                    if (_gain != target) _gain = _gain < target ? Math.Min(target, _gain + 1f / Fade) : Math.Max(target, _gain - 1f / Fade);
                    dest[n++] = v * _gain;
                    _frac += speed;
                    while (_frac >= 1 && _count > 0) { _frac -= 1; _read = (_read + 1) % _buf.Length; _count--; }
                }
                if (n < dest.Length)
                {
                    // buco: gli ultimi campioni sfumano a zero, poi silenzio finché non c'è di nuovo scorta
                    int f = Math.Min(n, 64);
                    for (int i = 0; i < f; i++) dest[n - f + i] *= 1 - (i + 1) / (float)f;
                    dest[n..].Clear();
                    _playing = false;
                    Underruns++;
                }
                return n;
            }
        }

        public void Clear() { lock (_lock) { _read = 0; _count = 0; _playing = false; _catchUp = false; _frac = 0; } }
    }
}
