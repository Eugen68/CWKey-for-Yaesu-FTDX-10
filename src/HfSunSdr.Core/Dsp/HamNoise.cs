// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Riduzione del rumore con la rete neurale di HamNoise (e04, licenza MIT) per l'ascolto.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.IO;
using System.Linq;
using Wasmtime;

namespace HfSunSdr.Dsp
{
    /// <summary>
    /// Riduttore di rumore a rete neurale di HamNoise (https://github.com/e04/HamNoise, MIT): il modulo WebAssembly
    /// <c>denoise.wasm</c> (incluso nel programma) gira con Wasmtime, isolato dal resto del PC.
    /// <para>
    /// Lavora a 9600 Hz in pezzi da 96 campioni (10 ms): qui l'audio a 48 kHz si riduce di 5 volte con un FIR, passa nella
    /// rete e si riporta a 48 kHz (ancora un FIR). Il ritardo è quello della rete più un pezzo e i due filtri (qualche
    /// decina di ms). Solo per l'ascolto: il decodificatore riceve sempre il segnale vero.
    /// </para>
    /// Non è sicuro per i thread: si usa da un thread solo (quello dell'IQ).
    /// </summary>
    public sealed class HamNoise : IDisposable
    {
        public const int OutRate = 48000;
        private const int Ratio = 5;
        /// <summary>Modello: 0 = CW, 1 = voce.</summary>
        public const int ModelCw = 0, ModelVoice = 1;

        private static readonly Lazy<(Engine engine, Module module)> Compiled = new(() =>
        {
            var engine = new Engine(new Config().WithSIMD(true));
            using var s = typeof(HamNoise).Assembly.GetManifestResourceStream("HamNoise.denoise.wasm")
                ?? throw new InvalidOperationException("denoise.wasm missing");
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return (engine, Module.FromBytes(engine, "denoise", ms.ToArray()));
        });

        private readonly Store _store;
        private readonly Linker _linker;
        private readonly Memory _memory;
        private readonly Func<int, int> _processHop;
        private readonly Action? _reset;
        private readonly int _inPtr, _outPtr;
        public int Rate { get; }
        public int Hop { get; }
        /// <summary>Ritardo della rete (campioni a 9600 Hz).</summary>
        public int LatencySamples { get; }

        // riduzione 48 → 9,6 kHz
        private readonly float[] _lp;
        private readonly float[] _hist;
        private int _hp, _phase;
        private readonly float[] _hop;
        private int _hopFill;
        // ritorno 9,6 → 48 kHz: interpolazione a fasi del FIR (guadagno 5)
        private readonly float[] _upHist;
        private int _upPos;
        private float[] _fifo = new float[48000];
        private int _fifoRead, _fifoCount;
        private float _mix = 0;   // 0 = originale, 1 = ripulito (dissolvenza all'accensione e allo spegnimento)

        /// <summary>Acceso: si sente il suono ripulito; spento si sente l'originale (con una dissolvenza di 50 ms).</summary>
        public bool Enabled { get; set; } = true;
        /// <summary>Quanto ripulito si sente (0…1): 1 solo la rete, 0,5 metà rete e metà originale (più naturale, un segno debole che la rete taglia resta).</summary>
        public double Strength { get; set; } = 1;
        // l'originale ritardato quanto la rete, per mescolarli senza eco
        private float[] _dryLine = Array.Empty<float>();
        private int _dryPos;

        /// <summary>Carica la rete (la prima volta la compila: un secondo o due).</summary>
        public HamNoise(int model = ModelCw)
        {
            var (engine, module) = Compiled.Value;
            _store = new Store(engine);
            _linker = new Linker(engine);
            var mi = module.Imports.OfType<MemoryImport>().FirstOrDefault();
            if (mi != null)
            {
                _memory = new Memory(_store, Math.Max(mi.Minimum, 256), mi.Maximum);
                _linker.Define(mi.ModuleName, mi.Name, _memory);
            }
            _linker.DefineUnknownImportsAsDefaultValues(_store, module);   // proc_exit, notifica di crescita della memoria
            var inst = _linker.Instantiate(_store, module);
            _memory ??= inst.GetMemory("memory") ?? throw new InvalidOperationException("denoise.wasm: no memory");
            Func<int> F0(string n) => inst.GetFunction<int>(n) ?? throw new InvalidOperationException($"denoise.wasm: {n} missing");
            int st = F0("denoise_web_init")();
            if (st != 0) throw new InvalidOperationException($"denoise.wasm: init {st}");
            var setModel = inst.GetFunction<int, int>("denoise_web_set_model");
            if (setModel != null && setModel(model) != 0) throw new InvalidOperationException("denoise.wasm: model");
            _processHop = inst.GetFunction<int, int>("denoise_web_process_hop") ?? throw new InvalidOperationException("denoise.wasm: process_hop missing");
            _reset = inst.GetAction("denoise_web_reset");
            Rate = F0("denoise_web_sample_rate")();
            Hop = F0("denoise_web_hop_length")();
            _inPtr = F0("denoise_web_input_ptr")();
            _outPtr = F0("denoise_web_output_ptr")();
            var lat = inst.GetFunction<int>("denoise_web_algorithmic_latency_hops");
            LatencySamples = (lat?.Invoke() ?? 0) * Hop;
            if (Rate * Ratio != OutRate) throw new InvalidOperationException($"denoise.wasm: {Rate} Hz");
            // passa basso a 4 kHz per 48 kHz (Blackman, 61 prese): sotto la metà di 9600, il CW sta comunque sotto 1,5 kHz
            _lp = new float[61];
            double sum = 0;
            for (int i = 0; i < _lp.Length; i++)
            {
                double k = i - (_lp.Length - 1) / 2.0, fc = 4000.0 / OutRate;
                double sinc = k == 0 ? 2 * fc : Math.Sin(2 * Math.PI * fc * k) / (Math.PI * k);
                double a = 2 * Math.PI * i / (_lp.Length - 1);
                _lp[i] = (float)(sinc * (0.42 - 0.5 * Math.Cos(a) + 0.08 * Math.Cos(2 * a)));
                sum += _lp[i];
            }
            for (int i = 0; i < _lp.Length; i++) _lp[i] = (float)(_lp[i] / sum);
            _hist = new float[2 * _lp.Length];
            _upHist = new float[2 * ((_lp.Length + Ratio - 1) / Ratio)];
            _hop = new float[Hop];
            // scorta iniziale: un pezzo (10 ms) di silenzio, così la coda di uscita non resta mai a secco
            _fifoCount = Hop * Ratio;
        }

        /// <summary>Riparte da zero (cambio di stazione): la rete dimentica il rumore che ha imparato.</summary>
        public void Reset() { _reset?.Invoke(); }

        /// <summary>
        /// Ripulisce <paramref name="n"/> campioni a 48 kHz sul posto. L'uscita è in ritardo (rete + filtri); con
        /// <see cref="Enabled"/> spento si sente l'originale ritardato allo stesso modo, così il passaggio non salta.
        /// </summary>
        public void Process(float[] x, int n)
        {
            int nl = _lp.Length;
            for (int i = 0; i < n; i++)
            {
                _hist[_hp] = _hist[_hp + nl] = x[i];
                if (++_hp >= nl) _hp = 0;
                if (++_phase < Ratio) continue;
                _phase = 0;
                double acc = 0;
                for (int k = 0; k < nl; k++) acc += _lp[k] * _hist[_hp + k];
                _hop[_hopFill++] = (float)acc;
                if (_hopFill == Hop) { _hopFill = 0; RunHop(); }
            }
            for (int i = 0; i < n; i++)
            {
                if (_fifoCount > 0) { x[i] = _fifo[_fifoRead]; _fifoRead = (_fifoRead + 1) % _fifo.Length; _fifoCount--; }
                else x[i] = 0;
            }
        }

        private readonly float[] _dry = new float[512], _wet = new float[512];

        private void RunHop()
        {
            var inSpan = _memory.GetSpan<float>(_inPtr, Hop);
            _hop.AsSpan().CopyTo(inSpan);
            if (_dryLine.Length != LatencySamples) { _dryLine = new float[LatencySamples]; _dryPos = 0; }
            for (int i = 0; i < Hop; i++)
            {
                if (_dryLine.Length == 0) { _dry[i] = _hop[i]; continue; }
                _dry[i] = _dryLine[_dryPos];
                _dryLine[_dryPos] = _hop[i];
                if (++_dryPos >= _dryLine.Length) _dryPos = 0;
            }
            int produced = _processHop(1);
            var outSpan = _memory.GetSpan<float>(_outPtr, Hop);
            for (int i = 0; i < Hop; i++) _wet[i] = produced > 0 ? outSpan[i] : 0;
            // l'originale è ritardato come la rete (LatencySamples): si mescolano senza eco; i cambi scorrono in 50 ms
            float target = Enabled ? (float)Math.Clamp(Strength, 0, 1) : 0, step = 1f / (Rate * 0.05f);
            for (int i = 0; i < Hop; i++)
            {
                _mix = _mix < target ? Math.Min(target, _mix + step) : Math.Max(target, _mix - step);
                float v = _dry[i] + (_wet[i] - _dry[i]) * _mix;
                Up(v);
            }
        }

        /// <summary>Un campione a 9,6 kHz → cinque a 48 kHz (zeri inseriti e lo stesso passa basso, guadagno 5).</summary>
        private void Up(float v)
        {
            int nl = _lp.Length, nu = _upHist.Length / 2;
            _upHist[_upPos] = _upHist[_upPos + nu] = v;
            if (++_upPos >= nu) _upPos = 0;
            if (_fifoCount + Ratio > _fifo.Length) { _fifoRead = (_fifoRead + Ratio) % _fifo.Length; _fifoCount -= Ratio; }
            for (int p = 0; p < Ratio; p++)
            {
                // y[m·5 + p] = 5 · Σ_j h[p + 5j] · x[m − j]
                double acc = 0;
                for (int j = 0; j < nu; j++)
                {
                    int t = p + Ratio * j;
                    if (t >= nl) break;
                    acc += _lp[t] * _upHist[_upPos + nu - 1 - j];
                }
                int w = (_fifoRead + _fifoCount) % _fifo.Length;
                _fifo[w] = (float)(acc * Ratio);
                _fifoCount++;
            }
        }

        public void Dispose()
        {
            _store.Dispose();
            _linker.Dispose();
        }
    }
}
