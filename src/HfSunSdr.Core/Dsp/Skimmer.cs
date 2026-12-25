// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Text;

namespace HfSunSdr.Dsp
{
    /// <summary>Un segnale CW trovato dallo skimmer.</summary>
    public sealed class SkimmerChannel
    {
        internal SkimmerChannel(int id, int bin, double tickMs) { Id = id; Bin = bin; Decoder = new CwDecoder(tickMs); }
        public int Id { get; }
        /// <summary>Riga della FFT (0…N-1) su cui si legge il segnale.</summary>
        public int Bin { get; internal set; }
        /// <summary>Scostamento dal centro del flusso IQ, in Hz (negativo sotto il centro).</summary>
        public double OffsetHz { get; internal set; }
        /// <summary>
        /// Frequenza reale in Hz (centro del flusso IQ + scostamento): al centro della riga della FFT quando il segnale
        /// appare, poi quella fine (interpolata tra le righe, a pochi Hz) appena è nota.
        /// </summary>
        public long FrequencyHz { get; internal set; }
        public CwDecoder Decoder { get; }
        internal readonly StringBuilder Buffer = new();
        internal readonly StringBuilder DeepBuffer = new();
        internal ChannelDownconverter? Down;
        internal DeepCwStream? Deep;
        internal int DeepChars;
        internal double FineHz = double.NaN;
        internal readonly StringBuilder DeepWord = new();
        /// <summary>DeepCW appena dato al canale: prima dell'audio nuovo riceve gli ultimi secondi di IQ (l'inizio, col CQ e il nominativo).</summary>
        internal bool NeedsHistory;
        /// <summary>Questo canale è decodificato anche da DeepCW (adesso).</summary>
        public bool HasDeep => Deep != null && Down != null;
        /// <summary>
        /// Stazione in pausa: ha dato testo ma tace da <see cref="Skimmer.PauseAfterSeconds"/>. Resta nell'elenco con il suo
        /// testo, il suo DeepCW passa ad altre stazioni; se trasmette di nuovo sulla stessa frequenza riprende sulla stessa riga.
        /// </summary>
        public bool Paused { get; internal set; }
        /// <summary>
        /// Il canale ha perso DeepCW (il PC non tiene il passo) e il testo va avanti con il decodificatore classico: senza, la
        /// riga restava ferma al testo vecchio. Torna falso appena DeepCW dà di nuovo testo.
        /// </summary>
        internal bool ClassicTail;
        /// <summary>Il flusso DeepCW del canale, se ha già dato testo ed è lui a dare l'ultimo (per rileggere i nominativi nel Core).</summary>
        public DeepCwStream? DeepStream => DeepChars > 0 && !ClassicTail ? Deep : null;
        /// <summary>Caratteri tenuti per ogni segnale (si riportano nella decodifica con il doppio clic).</summary>
        public const int MaxText = 400;
        /// <summary>Ultimi caratteri decodificati (al più <see cref="MaxText"/>): quelli di DeepCW se il canale ce l'ha e ha già dato testo.</summary>
        public string Text
        {
            get
            {
                if (DeepChars > 0) lock (DeepBuffer) return DeepBuffer.ToString();
                lock (Buffer) return Buffer.ToString();
            }
        }
        public double Wpm => Decoder.Wpm;
        public double SnrDb => Decoder.SnrDb;
        public DateTime LastTextUtc { get; internal set; } = DateTime.MinValue;
        public DateTime CreatedUtc { get; } = DateTime.UtcNow;
        internal long LastActiveTick;
        internal long LastTextTick;
        /// <summary>Immagine di un segnale più forte dall'altra parte del centro: non si mostra (vedi <see cref="Skimmer.HideImages"/>).</summary>
        internal bool Image;
        // confronto con la riga speculare: medie mobili di ampiezze, quadrati e prodotto
        internal double CorA, CorB, CorAA, CorBB, CorAB;
        internal int CorTicks;
        internal void ResetImage() { CorA = CorB = CorAA = CorBB = CorAB = 0; CorTicks = 0; }
        /// <summary>Ultima ampiezza data al decodificatore (si ripete mentre l'SDR si sposta).</summary>
        internal double LastAmp;
        internal int Chars;
        internal readonly StringBuilder Word = new();
        /// <summary>Caratteri decodificati da quando il segnale è stato trovato.</summary>
        /// <remarks>
        /// Nella 1.2 contava solo i caratteri del decodificatore classico: un segnale debole letto solo da DeepCW non entrava
        /// nell'elenco. Con il nuovo motore del Core (<see cref="HfSunSdr.Brand.NewEngine"/>) contano anche quelli di DeepCW.
        /// </remarks>
        public int CharCount => HfSunSdr.Brand.NewEngine ? Math.Max(Chars, DeepChars) : Chars;
    }

    /// <summary>
    /// Skimmer CW: legge il flusso IQ della radio (48, 96 o 192 kHz), lo divide in canali con una FFT
    /// (finestra di Hann, una trasformata ogni 5 ms, righe da circa 47 Hz), trova i segnali CW sopra il rumore
    /// e dà a ognuno un decodificatore leggero alimentato direttamente dall'ampiezza della sua riga.
    /// Costo: una FFT per passo per tutta la banda più pochi calcoli per segnale, quindi centinaia di
    /// stazioni contemporanee su un solo core. Nessuna allocazione nel ciclo dell'audio.
    /// </summary>
    public sealed class Skimmer
    {
        public const double TickMs = 5;
        /// <summary>Banda IQ minima per lo skimmer (Hz di campionamento).</summary>
        public const int MinSampleRate = 24000;
        public int SampleRate { get; }
        public int FftSize { get; }
        public int Hop { get; }
        public double BinHz => (double)SampleRate / FftSize;

        /// <summary>Centro del flusso IQ in Hz (DDS della radio); serve per la frequenza reale dei segnali.</summary>
        public long CenterHz { get; set; }
        /// <summary>Spettro rovesciato (I e Q scambiati dalla radio): le frequenze si leggono a specchio.</summary>
        public bool Mirror { get; set; }
        /// <summary>Soglia di rilevamento: potenza media della riga (0,4 s) sopra il rumore locale, in dB.</summary>
        public double DetectDb { get; set; } = 8;
        /// <summary>Numero massimo di segnali seguiti insieme.</summary>
        public int MaxChannels { get; set; } = 400;
        /// <summary>Un segnale senza tono per questo tempo viene tolto (se non ha mai dato testo).</summary>
        public double DropAfterSeconds { get; set; } = 30;
        /// <summary>Una stazione con testo che tace per questo tempo va in pausa (resta nell'elenco, attenuata).</summary>
        public double PauseAfterSeconds { get; set; } = 15;
        /// <summary>Una stazione in pausa da questo tempo viene tolta.</summary>
        public double PausedDropSeconds { get; set; } = 180;
        /// <summary>Caratteri oltre i quali una stazione si mette in pausa invece di sparire (come le righe dell'elenco).</summary>
        public const int PauseMinChars = 3;
        /// <summary>Secondi di IQ dati a DeepCW quando inizia a decodificare una stazione (0 = nessuno).</summary>
        public double HistorySeconds { get; set; } = 4;
        private float[] _history = Array.Empty<float>();
        private int _histPos, _histFill;
        private float[] _histChunk = Array.Empty<float>();
        /// <summary>Parte della banda ai bordi da ignorare (filtro anti-alias), in frazione della banda.</summary>
        public double EdgeFraction { get; set; } = 0.04;

        /// <summary>
        /// Se c'è, si cercano segnali nuovi solo dove dice di sì (per esempio <see cref="CwSegments.Contains"/>): FT8, SSB e
        /// balise fuori dai segmenti CW non prendono canali né DeepCW.
        /// </summary>
        public Func<long, bool>? Allowed { get; set; }
        /// <summary>
        /// Non cercare segnali al centro esatto dell'IQ (circa ±100 Hz): i ricevitori a conversione diretta (RSPdx, schede audio)
        /// lì hanno una componente continua. Quelli a campionamento diretto (HPSDR, TRX-duo) no: con il centro sul VFO
        /// la stazione sintonizzata sta proprio lì.
        /// </summary>
        public bool SkipCenter { get; set; } = true;
        private bool[]? _allowedMask;
        private (long Center, bool Mirror, Func<long, bool>? Fn) _maskFor;

        /// <summary>Per ogni riga della FFT: si cercano segnali lì (ricalcolato quando cambiano centro, specchio o filtro).</summary>
        private bool[]? AllowedMask()
        {
            var fn = Allowed;
            if (fn == null) return null;
            if (_allowedMask != null && _maskFor == (CenterHz, Mirror, fn)) return _allowedMask;
            int n = FftSize;
            var m = new bool[n];
            for (int k = 0; k < n; k++) m[k] = fn(CenterHz + (long)Math.Round((k < n / 2 ? k : k - n) * BinHz * (Mirror ? -1 : 1)));
            _allowedMask = m; _maskFor = (CenterHz, Mirror, fn);
            return m;
        }

        /// <summary>
        /// Un rapporto «599» o «5NN» appena decodificato su un canale: nei pile-up in split è chi ha appena avuto
        /// il collegamento con la spedizione, quindi lì sta ascoltando il DX (thread dell'audio).
        /// </summary>
        public event Action<SkimmerChannel, string>? Report599;
        /// <summary>Testo decodificato su un canale (thread dell'audio).</summary>
        public event Action<SkimmerChannel, string>? Text;
        /// <summary>
        /// Il testo che si vede del canale (thread dell'audio): quello di DeepCW appena dà testo, altrimenti il decodificatore
        /// classico. Per seguire una stazione dall'SDR nella finestra di decodifica senza muovere la radio.
        /// </summary>
        public event Action<SkimmerChannel, string>? ShownText;
        public event Action<SkimmerChannel>? ChannelAdded;
        public event Action<SkimmerChannel>? ChannelRemoved;
        /// <summary>Riga della potenza mediata (dB) da 0 a N-1 in ordine di frequenza crescente (per la cascata).</summary>
        public event Action<float[]>? SpectrumRow;

        /// <summary>Modello DeepCW: se c'è, i segnali più forti vengono decodificati anche con la rete neurale.</summary>
        public DeepCwModel? DeepModel { get; set; }
        /// <summary>Quanti segnali al massimo con DeepCW (ognuno costa circa lo 0,4 % di un core).</summary>
        public int MaxDeepChannels { get; set; } = 48;
        /// <summary>Canali con DeepCW in questo momento.</summary>
        public int DeepChannelCount { get { lock (_lock) { int c = 0; foreach (var ch in _channels) if (ch.HasDeep) c++; return c; } } }
        /// <summary>Stazioni in pausa adesso.</summary>
        public int PausedCount { get { lock (_lock) { int c = 0; foreach (var ch in _channels) if (ch.Paused && !ch.Image) c++; return c; } } }
        private SkimmerChannel[] _deepSnap = Array.Empty<SkimmerChannel>();
        private static readonly System.Threading.Tasks.ParallelOptions DeepParallel = new() { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
        private float[] _iqCopy = Array.Empty<float>();

        private readonly Fft _fft;
        private readonly float[] _win, _re, _im, _pow, _avg, _hold, _floor, _sortBuf, _ring, _row;
        private int _ringPos, _since;
        private long _tick;
        private readonly SkimmerChannel?[] _byBin;
        private readonly List<SkimmerChannel> _channels = new();
        private readonly object _lock = new();
        // numeri mai riusati, nemmeno da uno skimmer nuovo (spento e riacceso, altra larghezza): il nominativo tenuto per
        // un numero non deve finire su un'altra stazione
        private static int _lastId;
        private readonly double _holdDecay, _avgA;

        /// <param name="sampleRate">frequenza del flusso IQ; deve essere multipla di 200 (passo di 5 ms)</param>
        /// <param name="binHz">larghezza desiderata delle righe (la FFT usa la potenza di 2 più vicina)</param>
        public Skimmer(int sampleRate, double binHz = 47)
        {
            SampleRate = sampleRate;
            Hop = Math.Max(1, (int)Math.Round(sampleRate * TickMs / 1000));
            int n = 256;
            while (n * 2 <= sampleRate / binHz * 1.41) n *= 2;
            FftSize = Math.Max(n, 64);
            if (FftSize < Hop) FftSize = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Hop);
            _fft = new Fft(FftSize);
            _win = new float[FftSize];
            double sum = 0;
            for (int i = 0; i < FftSize; i++) { _win[i] = (float)(0.5 - 0.5 * Math.Cos(2 * Math.PI * i / (FftSize - 1))); sum += _win[i]; }
            for (int i = 0; i < FftSize; i++) _win[i] = (float)(_win[i] / sum);   // un tono di ampiezza A dà A
            _re = new float[FftSize]; _im = new float[FftSize];
            _pow = new float[FftSize]; _avg = new float[FftSize]; _hold = new float[FftSize]; _floor = new float[FftSize];
            _row = new float[FftSize];
            _sortBuf = new float[256];
            _ring = new float[FftSize * 2];
            _byBin = new SkimmerChannel?[FftSize];
            _holdDecay = Math.Pow(0.5, TickMs / 1500.0);   // il picco trattenuto si dimezza in 1,5 s
            _avgA = TickMs / 400.0;                         // media della potenza su circa 0,4 s
        }

        /// <summary>Copia dei canali attivi, ordinata per frequenza.</summary>
        public List<SkimmerChannel> Channels
        {
            get
            {
                lock (_lock)
                {
                    var l = _channels.FindAll(c => !c.Image);
                    l.Sort((a, b) => a.OffsetHz.CompareTo(b.OffsetHz));
                    return l;
                }
            }
        }

        public int ChannelCount { get { lock (_lock) { int c = 0; foreach (var ch in _channels) if (!ch.Image) c++; return c; } } }

        /// <summary>
        /// Nasconde le immagini: se I e Q del ricevitore non sono perfettamente uguali, una stazione forte si vede anche
        /// alla stessa distanza dall'altra parte del centro, più debole ma con la stessa manipolazione.
        /// </summary>
        public bool HideImages { get; set; } = true;
        /// <summary>Quanto deve essere più forte (dB) il segnale speculare perché questo possa esserne l'immagine.</summary>
        public const double ImageMinDb = 12;
        private const double ImageCorr = 0.85, ImageCorrBack = 0.5;
        private const int ImageTicks = 600;   // 3 s prima di giudicare
        private const double ImageAvg = 1.0 / 600;

        /// <summary>Aggiorna il confronto fra l'ampiezza del segnale e quella della riga speculare (a ogni passo di 5 ms).</summary>
        private void TrackImage(SkimmerChannel ch, double amp)
        {
            int n = FftSize, j = (n - ch.Bin) % n;
            double b = Math.Sqrt(_pow[j] + Math.Max(_pow[(j - 1 + n) % n], _pow[(j + 1) % n]) * 0.5);
            ch.CorTicks++;
            double g = Math.Max(1.0 / ch.CorTicks, ImageAvg);
            ch.CorA += (amp - ch.CorA) * g; ch.CorB += (b - ch.CorB) * g;
            ch.CorAA += (amp * amp - ch.CorAA) * g; ch.CorBB += (b * b - ch.CorBB) * g;
            ch.CorAB += (amp * b - ch.CorAB) * g;
        }

        /// <summary>
        /// Ogni 100 ms: un segnale molto più debole del suo speculare e manipolato esattamente come lui è la sua immagine.
        /// Se poi lì trasmette una stazione vera la somiglianza sparisce: il canale si toglie e il segnale si ritrova da capo,
        /// senza il testo dell'immagine.
        /// </summary>
        private void JudgeImages()
        {
            for (int i = _channels.Count - 1; i >= 0; i--)
            {
                var ch = _channels[i];
                if (!HideImages) { if (ch.Image) { ch.Image = false; RemoveChannel(ch); } continue; }
                if (ch.Paused && !ch.Image || ch.CorTicks < ImageTicks) continue;
                double va = ch.CorAA - ch.CorA * ch.CorA, vb = ch.CorBB - ch.CorB * ch.CorB;
                if (va <= 0 || vb <= 0) continue;
                double r = (ch.CorAB - ch.CorA * ch.CorB) / Math.Sqrt(va * vb);
                if (!ch.Image)
                {
                    if (r < ImageCorr || 10 * Math.Log10(vb / va) < ImageMinDb) continue;
                    try { ChannelRemoved?.Invoke(ch); } catch { }
                    ch.Image = true;
                    ch.Down = null; ch.NeedsHistory = false;   // DeepCW libero per una stazione vera
                }
                else if (r < ImageCorrBack && _avg[ch.Bin] > _floor[ch.Bin] * 6) RemoveChannel(ch);
            }
        }

        /// <summary>Campioni IQ alternati (I, Q, I, Q…), <paramref name="pairs"/> coppie.</summary>
        public void Process(ReadOnlySpan<float> iq, int pairs)
        {
            int ringPairs = FftSize;
            for (int p = 0; p < pairs; p++)
            {
                _ring[2 * _ringPos] = iq[2 * p];
                _ring[2 * _ringPos + 1] = iq[2 * p + 1];
                _ringPos = (_ringPos + 1) % ringPairs;
                if (++_since >= Hop)
                {
                    _since = 0;
                    Analyze();
                }
            }
            // DeepCW: ogni canale scelto estrae il suo segnale e lo decodifica, in parallelo sui core
            var snap = _deepSnap;
            if (snap.Length > 0)
            {
                if (_iqCopy.Length < 2 * pairs) _iqCopy = new float[2 * pairs];
                iq.Slice(0, 2 * pairs).CopyTo(_iqCopy);
                var buf = _iqCopy;
                bool history = false;
                foreach (var ch in snap) if (ch.NeedsHistory) { history = true; break; }
                if (_histReset) { _histReset = false; _histFill = 0; _histPos = 0; }
                if (history) SnapshotHistory();
                var hist = _histChunk; int histPairs = history ? _histFill : 0;
                // un core resta libero: l'IQ dell'SDR, il suono e la finestra non devono aspettare DeepCW
                System.Threading.Tasks.Parallel.ForEach(snap, DeepParallel, ch => FeedDeep(ch, buf, pairs, hist, histPairs));
            }
            AddHistory(iq, pairs);
        }

        /// <summary>
        /// DeepCW di un canale: se ha appena cominciato riceve prima gli ultimi secondi di IQ (a pezzi, come in diretta),
        /// così il nominativo dato all'inizio non si perde; poi il blocco nuovo.
        /// </summary>
        private void FeedDeep(SkimmerChannel ch, float[] buf, int pairs, float[] hist, int histPairs)
        {
            var down = ch.Down; var deep = ch.Deep;
            if (down == null || deep == null) return;
            if (ch.NeedsHistory)
            {
                ch.NeedsHistory = false;
                const int Piece = 4800;
                for (int p = 0; p < histPairs; p += Piece)
                {
                    int n = Math.Min(Piece, histPairs - p);
                    deep.Process(down.Process(new ReadOnlySpan<float>(hist, 2 * p, 2 * n), n));
                }
            }
            {
                var audio = down.Process(buf, pairs);
                if (!double.IsNaN(ch.FineHz))
                {
                    double t = ChannelDownconverter.AudioHz + (ch.FineHz - down.MixHz);
                    if (Math.Abs(t - deep.TargetHz) > 3) deep.TargetHz = t;
                }
                deep.Process(audio);
            }
        }

        /// <summary>Gli ultimi <see cref="HistorySeconds"/> di IQ, in un anello (thread dell'audio).</summary>
        private void AddHistory(ReadOnlySpan<float> iq, int pairs)
        {
            int cap = (int)(SampleRate * HistorySeconds);
            if (_histReset) { _histReset = false; _histFill = 0; _histPos = 0; }
            if (cap <= 0) return;
            if (_history.Length != 2 * cap) { _history = new float[2 * cap]; _histPos = 0; _histFill = 0; }
            int p = Math.Max(0, pairs - cap);
            while (p < pairs)
            {
                int n = Math.Min(pairs - p, cap - _histPos);
                iq.Slice(2 * p, 2 * n).CopyTo(new Span<float>(_history, 2 * _histPos, 2 * n));
                _histPos = (_histPos + n) % cap; p += n;
                _histFill = Math.Min(cap, _histFill + n);
            }
        }

        /// <summary>Copia in ordine (dal più vecchio) dell'anello, per i canali che cominciano adesso.</summary>
        private void SnapshotHistory()
        {
            int cap = _history.Length / 2;
            if (_histChunk.Length < 2 * _histFill) _histChunk = new float[2 * cap];
            int start = (_histPos - _histFill + cap) % cap;
            int first = Math.Min(_histFill, cap - start);
            Array.Copy(_history, 2 * start, _histChunk, 0, 2 * first);
            if (first < _histFill) Array.Copy(_history, 0, _histChunk, 2 * first, 2 * (_histFill - first));
        }

        /// <summary>L'IQ vecchio è di un'altra parte della banda (centro cambiato).</summary>
        private void ForgetHistory() => _histReset = true;
        private volatile bool _histReset;

        private void Analyze()
        {
            int n = FftSize;
            // finestra sugli ultimi N campioni (dal più vecchio)
            for (int i = 0, j = _ringPos; i < n; i++)
            {
                _re[i] = _ring[2 * j] * _win[i];
                _im[i] = _ring[2 * j + 1] * _win[i];
                if (++j == n) j = 0;
            }
            _fft.Forward(_re, _im);
            float hd = (float)_holdDecay, aa = (float)_avgA;
            bool settling = _settle > 0;
            if (settling) _settle--;
            for (int k = 0; k < n; k++)
            {
                float p = _re[k] * _re[k] + _im[k] * _im[k];
                _pow[k] = p;
                if (settling) continue;   // l'SDR si sta spostando: questo è ancora l'IQ di prima
                _avg[k] += (p - _avg[k]) * aa;
                float h = _hold[k] * hd;
                _hold[k] = p > h ? p : h;
            }
            _tick++;

            lock (_lock)
            {
                // ogni segnale riceve l'ampiezza della sua riga, o della vicina se il tono cade tra due righe
                foreach (var ch in _channels)
                {
                    if (settling) { ch.Decoder.PushEnvelope(ch.LastAmp); continue; }
                    int k = ch.Bin;
                    float m = _pow[k];
                    float l = _pow[(k - 1 + n) % n], r = _pow[(k + 1) % n];
                    float side = l > r ? l : r;
                    double amp = Math.Sqrt(m + side * 0.5f);
                    ch.LastAmp = amp;
                    ch.Decoder.PushEnvelope(amp);
                    if (HideImages) TrackImage(ch, amp);
                    if (ch.Decoder.KeyDown && !ch.Paused) ch.LastActiveTick = _tick;
                }
            }

            // ogni 100 ms: rumore locale, nuovi segnali, segnali spariti
            if (_tick % 20 == 0) Detect();
            if (_tick % 10 == 0 && SpectrumRow != null)
            {
                for (int i = 0; i < n; i++)
                {
                    int k = (i + n / 2) % n;   // da -Fs/2 a +Fs/2
                    _row[i] = (float)(10 * Math.Log10(_avg[k] + 1e-20));
                }
                try { SpectrumRow(_row); } catch { }
            }
        }

        private void Detect()
        {
            int n = FftSize;
            // rumore: mediana della potenza media a blocchi di 64 righe (il fondo cambia lungo la banda)
            const int B = 64;
            for (int s = 0; s < n; s += B)
            {
                int len = Math.Min(B, n - s);
                Array.Copy(_avg, s, _sortBuf, 0, len);
                Array.Sort(_sortBuf, 0, len);
                float med = _sortBuf[len / 2];
                for (int k = s; k < s + len; k++) _floor[k] = med;
            }
            float thr = (float)Math.Pow(10, DetectDb / 10);
            int edge = (int)(n * EdgeFraction / 2);
            var allowed = AllowedMask();
            lock (_lock)
            {
                // nuovi segnali: massimo locale (±2 righe) del picco trattenuto, sopra la soglia
                for (int i = edge; i < n - edge; i++)
                {
                    int k = (i + n / 2) % n;          // in ordine di frequenza, senza i bordi della banda
                    if (SkipCenter && (k <= 2 || k >= n - 2)) continue; // componente continua
                    if (allowed != null && !allowed[k]) continue;   // fuori dai segmenti CW
                    float h = _avg[k];
                    if (h < _floor[k] * thr) continue;
                    if (h < _avg[(k - 1 + n) % n] || h < _avg[(k + 1) % n] || h < _avg[(k - 2 + n) % n] || h < _avg[(k + 2) % n]) continue;
                    if (Near(k) is { } near)
                    {
                        // una stazione in pausa riprende se il segnale torna sulla sua riga (o su quella accanto);
                        // un segnale nuovo poco più in là prende il suo posto (la riga vecchia esce)
                        if (!near.Paused) continue;
                        int dist = Math.Abs(((k - near.Bin) % n + n + n / 2) % n - n / 2);
                        if (dist <= 1)
                        {
                            if (dist == 1 && _byBin[k] == null) { _byBin[near.Bin] = null; _byBin[k] = near; Place(near, k); near.FineHz = double.NaN; }
                            near.Paused = false; near.LastActiveTick = _tick;
                            continue;
                        }
                        RemoveChannel(near);
                        if (Near(k) != null) continue;
                    }
                    if (_channels.Count >= MaxChannels) break;
                    var ch = new SkimmerChannel(System.Threading.Interlocked.Increment(ref _lastId), k, TickMs) { LastActiveTick = _tick };
                    Place(ch, k);
                    _channels.Add(ch);
                    _byBin[k] = ch;
                    var c = ch;
                    ch.Decoder.Text += t => OnText(c, t);
                    try { ChannelAdded?.Invoke(ch); } catch { }
                }
                // segnali che si sono spostati di una riga: si ricentrano sul massimo
                foreach (var ch in _channels)
                {
                    if (ch.Paused) continue;   // in pausa la riga ha solo rumore: si resta dove era la stazione
                    int k = ch.Bin, best = k;
                    for (int d = -1; d <= 1; d += 2)
                    {
                        int j = (k + d + n) % n;
                        if (_avg[j] > _avg[best] * 1.6f && _byBin[j] == null) best = j;
                    }
                    if (best != k && Near(best, ch) == null) { _byBin[k] = null; _byBin[best] = ch; Place(ch, best); }
                }
                JudgeImages();
                // due canali sullo stesso segnale (a una o due righe): resta quello che ha decodificato di più
                for (int i = _channels.Count - 1; i >= 0; i--)
                {
                    var ch = _channels[i];
                    var other = Near(ch.Bin, ch);
                    if (other == null) continue;
                    var loser = other.CharCount > ch.CharCount || (other.CharCount == ch.CharCount && _avg[other.Bin] >= _avg[ch.Bin]) ? ch : other;
                    RemoveChannel(loser);
                    i = Math.Min(i, _channels.Count);
                }
                // frequenza fine (interpolazione parabolica sulla potenza media) e canali per DeepCW
                foreach (var ch in _channels)
                {
                    if (ch.Paused) continue;
                    int k = ch.Bin;
                    // mentre la stazione tace la riga ha solo rumore: la frequenza resta quella misurata sul segnale
                    if (!double.IsNaN(ch.FineHz) && _avg[k] < _floor[k] * 2) continue;
                    double y0 = Math.Log(_avg[(k - 1 + n) % n] + 1e-30), y1 = Math.Log(_avg[k] + 1e-30), y2 = Math.Log(_avg[(k + 1) % n] + 1e-30);
                    double den = y0 - 2 * y1 + y2;
                    double off = Math.Abs(den) < 1e-12 ? 0 : Math.Clamp(0.5 * (y0 - y2) / den, -0.5, 0.5);
                    double f = ((k < n / 2 ? k : k - n) + off) * BinHz;
                    ch.FineHz = double.IsNaN(ch.FineHz) || Math.Abs(f - ch.FineHz) > 30 ? f : ch.FineHz + (f - ch.FineHz) * 0.3;
                    ch.FrequencyHz = CenterHz + (long)Math.Round(ch.FineHz * (Mirror ? -1 : 1));
                    if (ch.Down != null && Math.Abs(ch.FineHz - ch.Down.MixHz) > 250) { ch.Down = null; ch.Deep = null; }
                }
                if (DeepModel != null) AssignDeep();
                else if (_deepSnap.Length > 0)
                {
                    foreach (var ch in _channels) { ch.Deep = null; ch.Down = null; ch.DeepChars = 0; ch.ClassicTail = false; ch.NeedsHistory = false; }
                    _deepSnap = Array.Empty<SkimmerChannel>();
                }
                // segnali spariti
                // segnali spariti: chi ha dato testo va prima in pausa (resta nell'elenco), poi esce; gli altri escono
                long drop = (long)(DropAfterSeconds * 1000 / TickMs);
                long pause = (long)(PauseAfterSeconds * 1000 / TickMs), pausedDrop = (long)(PausedDropSeconds * 1000 / TickMs);
                for (int i = _channels.Count - 1; i >= 0; i--)
                {
                    var ch = _channels[i];
                    long quiet = Math.Min(_tick - ch.LastActiveTick, _tick - ch.LastTextTick);
                    bool hasText = ch.CharCount >= PauseMinChars;
                    if (hasText && !ch.Paused && quiet > pause)
                    {
                        ch.Paused = true;
                        ch.Down = null;   // DeepCW libero per un'altra stazione; il flusso resta per il testo e i nominativi
                        ch.NeedsHistory = false;
                    }
                    if (hasText ? quiet > pausedDrop : quiet > drop) RemoveChannel(ch);
                }
            }
        }

        /// <summary>Ogni quanto DeepCW gira su ogni canale dello skimmer (s): più spesso = testo prima, più calcolo.</summary>
        public static double DeepStepSeconds { get; set; } = 0.5;

        /// <summary>DeepCW ai segnali più forti che non ce l'hanno, fino a MaxDeepChannels (chi ce l'ha lo tiene).</summary>
        private void AssignDeep()
        {
            int have = 0;
            foreach (var ch in _channels) if (ch.HasDeep) have++;
            if (have > MaxDeepChannels)
            {
                // il limite è sceso (PC che non tiene il passo): DeepCW resta ai segnali più forti, il flusso (testo) resta al canale
                var withDeep = new List<SkimmerChannel>();
                foreach (var ch in _channels) if (ch.HasDeep) withDeep.Add(ch);
                withDeep.Sort((a, b) => _avg[a.Bin].CompareTo(_avg[b.Bin]));
                for (int i = 0; i < withDeep.Count && have > MaxDeepChannels; i++) { withDeep[i].Down = null; withDeep[i].NeedsHistory = false; have--; }
            }
            if (have < MaxDeepChannels)
            {
                var cand = new List<SkimmerChannel>();
                foreach (var ch in _channels)
                    if (!ch.HasDeep && !ch.Paused && !ch.Image && !double.IsNaN(ch.FineHz)) cand.Add(ch);
                cand.Sort((a, b) => _avg[b.Bin].CompareTo(_avg[a.Bin]));
                foreach (var ch in cand)
                {
                    if (have >= MaxDeepChannels) break;
                    ch.Down = new ChannelDownconverter(SampleRate, ch.FineHz);
                    if (ch.Deep == null)
                    {
                        var d = new DeepCwStream(DeepModel!, ChannelDownconverter.AudioHz, DeepStepSeconds);
                        var c = ch;
                        d.Text += t => OnDeepText(c, t);
                        ch.Deep = d;
                    }
                    // non dove il testo classico è già andato avanti: gli ultimi secondi si leggerebbero due volte
                    ch.NeedsHistory = HistorySeconds > 0 && !ch.ClassicTail;   // anche alla ripresa dopo una pausa: l'inizio della chiamata
                    have++;
                }
            }
            var snap = new List<SkimmerChannel>();
            foreach (var ch in _channels) if (ch.HasDeep) snap.Add(ch);
            _deepSnap = snap.ToArray();
        }

        private void OnDeepText(SkimmerChannel ch, string t)
        {
            if (ch.Image) return;
            lock (ch.DeepBuffer)
            {
                if (ch.ClassicTail && t.Trim().Length > 0) { ch.ClassicTail = false; t = " " + t; }
                ch.DeepBuffer.Append(t);
                if (ch.DeepBuffer.Length > SkimmerChannel.MaxText) ch.DeepBuffer.Remove(0, ch.DeepBuffer.Length - SkimmerChannel.MaxText);
            }
            foreach (char c in t)
            {
                if (c != ' ') { ch.DeepChars++; ch.LastTextTick = _tick; ch.LastTextUtc = DateTime.UtcNow; }
                if (c == ' ')
                {
                    string w = ch.DeepWord.ToString();
                    ch.DeepWord.Clear();
                    if (Is599(w)) { try { Report599?.Invoke(ch, w); } catch { } }
                }
                else if (ch.DeepWord.Length < 12) ch.DeepWord.Append(c);
            }
            try { Text?.Invoke(ch, t); } catch { }
            try { ShownText?.Invoke(ch, t); } catch { }
        }

        private void RemoveChannel(SkimmerChannel ch)
        {
            _channels.Remove(ch);
            if (_byBin[ch.Bin] == ch) _byBin[ch.Bin] = null;
            if (ch.Image) return;   // per chi guarda era già uscito
            try { ChannelRemoved?.Invoke(ch); } catch { }
        }

        private SkimmerChannel? Near(int k, SkimmerChannel? except = null)
        {
            int n = FftSize;
            for (int d = -2; d <= 2; d++)
            {
                var c = _byBin[(k + d + n) % n];
                if (c != null && c != except) return c;
            }
            return null;
        }

        private void Place(SkimmerChannel ch, int k)
        {
            int n = FftSize;
            if (ch.Bin != k) ch.ResetImage();
            ch.Bin = k;
            ch.OffsetHz = (k < n / 2 ? k : k - n) * BinHz * (Mirror ? -1 : 1);
            ch.FrequencyHz = CenterHz + (long)Math.Round(ch.OffsetHz);
        }

        /// <summary>Aggiorna la frequenza reale di tutti i segnali quando cambia il centro.</summary>
        public void SetCenter(long hz)
        {
            bool moved = hz != CenterHz;
            if (moved) ForgetHistory();
            CenterHz = hz;
            lock (_lock) foreach (var ch in _channels) { if (moved) ch.ResetImage(); Place(ch, ch.Bin); }
        }

        private int _settle;
        private double _shiftRest;
        /// <summary>Dopo uno spostamento del centro l'SDR manda ancora per un po' l'IQ di prima: per questo tempo non si misura.</summary>
        public const double SettleMs = 100;

        /// <summary>
        /// Il centro dell'SDR si è spostato (per esempio segue il VFO): le stazioni ancora dentro la banda restano, con il
        /// loro testo e DeepCW, e si leggono sulla riga nuova; escono solo quelle rimaste fuori. Stesso thread di
        /// <see cref="Process"/>.
        /// </summary>
        public void Recenter(long hz)
        {
            if (hz == CenterHz) return;
            int n = FftSize;
            double d = (CenterHz - hz) * (Mirror ? -1.0 : 1.0);   // di quanto si spostano i segnali nell'IQ
            if (Math.Abs(d) > SampleRate * 0.9) { Clear(); SetCenter(hz); _shiftRest = 0; return; }
            // righe intere, il resto si porta avanti: tanti passi piccoli non devono sommare un errore
            _shiftRest += d;
            int s = (int)Math.Round(_shiftRest / BinHz);
            _shiftRest -= s * BinHz;
            int Signed(int k) => k < n / 2 ? k : k - n;
            lock (_lock)
            {
                ForgetHistory();
                // ciò che non si sposta con i segnali non deve lasciare un picco finto: componente continua e immagini
                if (SkipCenter) Flatten(0);
                foreach (var ch in _channels) if (ch.Image) Flatten(ch.Bin);
                if (s != 0)
                {
                    ShiftRow(_avg, s); ShiftRow(_hold, s); ShiftRow(_floor, s);
                }
                CenterHz = hz;
                Array.Clear(_byBin);
                int lim = (int)(n / 2 * (1 - EdgeFraction));
                var old = _channels.ToArray();
                // prima le stazioni, poi le immagini (che si spostano dall'altra parte)
                foreach (var ch in old)
                {
                    if (ch.Image) continue;
                    int b = Signed(ch.Bin) + s;
                    if (Math.Abs(b) >= lim || (SkipCenter && Math.Abs(b) <= 2)) { RemoveChannel(ch); continue; }
                    long f = ch.FrequencyHz;
                    Place(ch, (b + n) % n);
                    ch.FrequencyHz = f;   // la stazione non si è mossa
                    ch.ResetImage();
                    if (!double.IsNaN(ch.FineHz)) ch.FineHz += d;
                    if (ch.Down != null) ch.Down = new ChannelDownconverter(SampleRate, ch.Down.MixHz + d);
                    _byBin[ch.Bin] = ch;
                }
                foreach (var ch in old)
                {
                    if (!ch.Image) continue;
                    int b = Signed(ch.Bin) - s;
                    if (Math.Abs(b) >= lim || Near((b + n) % n) != null) { _channels.Remove(ch); continue; }
                    Place(ch, (b + n) % n);
                    ch.ResetImage();
                    ch.FineHz = double.NaN;
                    _byBin[ch.Bin] = ch;
                }
                var snap = new List<SkimmerChannel>();
                foreach (var ch in _channels) if (ch.HasDeep) snap.Add(ch);
                _deepSnap = snap.ToArray();
                if (Math.Abs(d) > BinHz) _settle = (int)(SettleMs / TickMs);
            }

            void Flatten(int k)
            {
                for (int i = -2; i <= 2; i++) { int j = (k + i + n) % n; _avg[j] = _hold[j] = _floor[j]; }
            }
        }

        /// <summary>Sposta una riga dello spettro di <paramref name="s"/> posti; dove entra banda nuova mette il rumore, senza segnali.</summary>
        private void ShiftRow(float[] a, int s)
        {
            int n = FftSize;
            var t = new float[n];
            for (int k = 0; k < n; k++)
            {
                int from = (k < n / 2 ? k : k - n) - s;
                bool inside = from >= -n / 2 && from < n / 2;
                int j = ((from % n) + n) % n;
                t[k] = inside ? a[j] : _floor[j];
            }
            Array.Copy(t, a, n);
        }

        /// <summary>Toglie tutti i segnali (cambio di banda).</summary>
        public void Clear()
        {
            lock (_lock)
            {
                foreach (var ch in _channels) if (!ch.Image) try { ChannelRemoved?.Invoke(ch); } catch { }
                _channels.Clear();
                _deepSnap = Array.Empty<SkimmerChannel>();
                Array.Clear(_byBin);
                ForgetHistory();
                Array.Clear(_hold);
                Array.Clear(_avg);
            }
        }

        /// <summary>599, 5NN e le forme abbreviate usate nei pile-up (5NNN, 59N, 5N9, ENN con la E di un 5 mal letto no).</summary>
        public static bool Is599(string w) => w is "599" or "5NN" or "5NNN" or "59N" or "5N9" or "5995" or "TU599" or "TU5NN";

        private void OnText(SkimmerChannel ch, string t)
        {
            if (ch.Image) { if (t != " ") ch.LastTextTick = _tick; return; }
            lock (ch.Buffer)
            {
                ch.Buffer.Append(t);
                if (ch.Buffer.Length > SkimmerChannel.MaxText) ch.Buffer.Remove(0, ch.Buffer.Length - SkimmerChannel.MaxText);
            }
            if (t != " ") { ch.Chars++; ch.LastTextTick = _tick; ch.LastTextUtc = DateTime.UtcNow; }
            // parola finita: è un rapporto 599?
            if (t == " ")
            {
                string w = ch.Word.ToString();
                ch.Word.Clear();
                if (Is599(w) && !ch.HasDeep) { try { Report599?.Invoke(ch, w); } catch { } }
            }
            else if (ch.Word.Length < 12) ch.Word.Append(t);
            try { Text?.Invoke(ch, t); } catch { }
            string shown = t;
            if (ch.DeepChars > 0)
            {
                if (ch.HasDeep || !ch.ClassicTail && t == " ") return;
                if (!ch.ClassicTail) { ch.ClassicTail = true; shown = " " + t; }
                lock (ch.DeepBuffer)
                {
                    ch.DeepBuffer.Append(shown);
                    if (ch.DeepBuffer.Length > SkimmerChannel.MaxText) ch.DeepBuffer.Remove(0, ch.DeepBuffer.Length - SkimmerChannel.MaxText);
                }
            }
            try { ShownText?.Invoke(ch, shown); } catch { }
        }
    }
}
