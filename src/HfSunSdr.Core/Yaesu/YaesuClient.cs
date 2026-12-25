// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HfSunSdr.Rig;

namespace HfSunSdr.Yaesu
{
    /// <summary>
    /// Yaesu FTDX10 (e radio con lo stesso CAT: FTDX101D/MP, FT-710) sul cavo USB:
    /// <list type="bullet">
    /// <item>CAT sulla «Enhanced COM Port»: frequenza, modo, split, TX, velocità del keyer e pitch, letti ogni 200 ms;</item>
    /// <item>audio per il decodificatore dal «USB Audio CODEC» della radio (<see cref="IAudioSource"/>);</item>
    /// <item>CW con il keyer della radio (una memoria KM1…KM5 e KY, il cui messaggio viene poi rimesso) oppure con DTR/RTS della «Standard COM Port»,
    /// con il tempo dei segni fatto qui.</item>
    /// </list>
    /// Il FTDX10 non manda IQ al PC: per lo skimmer su tutta la banda serve un SDR sul tap RF, con l'IQ stereo su una
    /// scheda audio (<see cref="IIqSource"/>, di solito un cavo audio virtuale) e la sua frequenza centrale
    /// (fissa, oppure quella del VFO A se il programma dell'SDR resta centrato sulla radio).
    /// </summary>
    public sealed class YaesuClient : IRadio
    {
        private readonly Func<ICatLink> _openCat;
        private readonly Func<IKeyLine>? _openKey;
        private readonly Func<IAudioSource?>? _openAudio;
        private Func<int, IIqSource?>? _openIq;
        private IIqSource? _iq;
        private int _iqRate;
        private volatile bool _iqWanted;
        private readonly string _endpoint;
        private readonly CancellationTokenSource _cts = new();
        private readonly StringBuilder _rxBuf = new();
        private readonly object _rxLock = new();
        private ICatLink? _link;
        private IKeyLine? _key;
        private IAudioSource? _audio;
        private Task? _loop;
        private string _lastError = "";
        private string _hint = "";
        private long _lastReplyTicks;

        /// <summary>Tempo massimo senza risposte prima di riaprire la porta.</summary>
        internal TimeSpan ReplyTimeout { get; set; } = TimeSpan.FromSeconds(3);
        /// <summary>Intervallo tra le letture di frequenza, modo e TX.</summary>
        internal int PollMs { get; set; } = 200;

        /// <param name="catPort">Porta seriale del CAT (Enhanced COM Port).</param>
        /// <param name="baud">Velocità: la stessa del menu «CAT RATE» della radio.</param>
        /// <param name="keyPort">Porta per manipolare con DTR/RTS (Standard COM Port); vuota = keyer della radio via CAT.</param>
        /// <param name="keyRts">Manipolazione su RTS invece che su DTR.</param>
        /// <param name="ptt">PTT con la manipolazione DTR/RTS: CAT, l'altra linea della porta o nessuno (break-in).</param>
        /// <param name="openAudio">Apre la scheda audio della radio (null = niente audio).</param>
        public YaesuClient(string catPort, int baud, string keyPort, bool keyRts, Func<IAudioSource?>? openAudio, PttMode ptt = PttMode.Cat)
            : this(() => new SerialCatLink(catPort, baud),
                   string.IsNullOrWhiteSpace(keyPort) ? null : () => new SerialKeyLine(keyPort.Trim(), keyRts, ptt),
                   openAudio, $"{catPort} {baud.ToString(CultureInfo.InvariantCulture)}")
        { Ptt = ptt; }

        /// <summary>CAT attraverso OmniRig (Rig1 o Rig2), che divide la porta della radio con altri programmi.</summary>
        public static YaesuClient ViaOmniRig(int rigNumber, string keyPort, bool keyRts, Func<IAudioSource?>? openAudio, PttMode ptt = PttMode.Cat) =>
            new(() => OmniRigLink.Open(rigNumber),
                string.IsNullOrWhiteSpace(keyPort) ? null : () => new SerialKeyLine(keyPort.Trim(), keyRts, ptt),
                openAudio, $"OmniRig Rig{rigNumber}") { Ptt = ptt };

        /// <summary>PTT usato con la manipolazione DTR/RTS (con il keyer della radio non serve).</summary>
        public PttMode Ptt { get; init; } = PttMode.Cat;

        private int _keyerMemory = 1;
        /// <summary>
        /// Memoria del keyer della radio (1–5) usata per trasmettere col keyer via CAT. Il suo messaggio viene letto
        /// prima di scriverci e rimesso com'era alla fine della trasmissione.
        /// </summary>
        public int KeyerMemory { get => _keyerMemory; set => _keyerMemory = Math.Clamp(value, 1, 5); }

        internal YaesuClient(Func<ICatLink> openCat, Func<IKeyLine>? openKey, Func<IAudioSource?>? openAudio, string endpoint)
        {
            _openCat = openCat;
            _openKey = openKey;
            _openAudio = openAudio;
            _endpoint = endpoint;
        }

        public string LinkName => "CAT";
        public string Endpoint => _endpoint;

        // ================================================================ eventi

        public event Action<string>? Log;
        public event Action? StateChanged;
        public event Action<float[], int, int>? RxAudio;
        public event Action<float[], int, int, long>? IqData;
        public event Action<string>? CwMonitor;
        public event Action? CwQueueEmpty;

        // ================================================================ stato

        public string Status { get; private set; } = Lang.T("CAT non collegato", "CAT not connected");
        public bool Connected { get; private set; }
        public bool Ready { get; private set; }
        public string Device { get; private set; } = "";
        /// <summary>Frequenza del VFO in primo piano (quello che si ascolta), A o B secondo «VS».</summary>
        public long FreqA => _vfoB ? _fb : _fa;
        /// <summary>Frequenza dell'altro VFO (quello della trasmissione in SPLIT).</summary>
        public long FreqB => _vfoB ? _fa : _fb;
        /// <summary>Il VFO B è in primo piano sulla radio (risposta «VS1»).</summary>
        public bool VfoBActive => _vfoB;
        private long _fa, _fb;
        private bool _vfoB;
        public string Modulation { get; private set; } = "";
        public bool Trx { get; private set; }
        public bool Split { get; private set; }
        public bool Xit { get; private set; }
        public bool IsCw => Modulation == "cw";
        public bool IsCwLower => IsCw && _lower;
        public int CwMacrosSpeed { get; private set; }
        public int CwMacrosDelay { get; private set; } = -1;
        public int CwPitchHz { get; private set; }
        public bool RxFilterKnown => false;
        public int RxFilterLo => 0;
        public int RxFilterHi => 0;
        public float RxDbm => float.NaN;
        /// <summary>CW manipolato da DTR/RTS (vero) o dal keyer della radio (falso).</summary>
        public bool KeyLineActive => _key != null;
        /// <summary>Nome della scheda audio aperta (vuoto se nessuna).</summary>
        public string AudioName => _audio?.Name ?? "";

        private bool _lower;

        // ================================================================ SDR sul tap RF

        /// <summary>Frequenza centrale dell'SDR in Hz; 0 = la stessa del VFO A (programma dell'SDR centrato sulla radio).</summary>
        public long SdrCenterHz { get; set; }
        /// <summary>Correzione in Hz da sommare al centro (errore del quarzo dell'SDR).</summary>
        public int SdrCalHz { get; set; }
        /// <summary>Nome della scheda IQ aperta (vuoto se nessuna).</summary>
        public string IqName => _iq?.Name ?? "";
        /// <summary>L'IQ viene da un ricevitore a campionamento diretto (HPSDR): nessuna componente continua al centro.</summary>
        public bool IqSampledDirectly => _iq is HfSunSdr.Sdr.HpsdrIqSource;

        /// <summary>Come aprire la scheda IQ dell'SDR alla frequenza chiesta (null = nessun SDR).</summary>
        public void UseSdr(Func<int, IIqSource?>? openIq, long centerHz, int calHz)
        {
            _openIq = openIq; SdrCenterHz = Math.Max(0, centerHz); SdrCalHz = calHz;
        }

        /// <summary>
        /// Centro dell'IQ più la correzione (0 se non ancora noto): quello del ricevitore se lo accorda il programma
        /// (SDRplay), altrimenti quello fisso scritto nelle impostazioni o il VFO A.
        /// </summary>
        public long IqCenterHz
        {
            get
            {
                long c = _iq is ITunableIqSource t ? t.CenterHz : SdrCenterHz > 0 ? SdrCenterHz : FreqA;
                return c > 0 ? c + SdrCalHz : 0;
            }
        }

        /// <summary>
        /// Centro per un SDR accordato dal programma: resta fermo finché il VFO A sta nel 80 % centrale della banda
        /// (lo skimmer non perde l'elenco a ogni giro di manopola); quando ne esce, il VFO va a un quarto di banda sotto
        /// il centro, lontano dalla riga del continuo, arrotondato al kHz. Anche se il VFO arriva a meno di
        /// <see cref="DcGuardHz"/> dal centro si riaccorda: lì c'è il residuo del continuo del ricevitore, che con molta
        /// attenuazione (LNA alto) si vede come un picco proprio accanto alla frequenza che si ascolta.
        /// </summary>
        public static long FollowCenter(long current, long vfo, int rate)
        {
            if (vfo <= 0) return current;
            long off = Math.Abs(vfo - current);
            if (current > 0 && off <= rate * 0.4 && off >= DcGuardHz) return current;
            return (long)Math.Round((vfo + rate / 4.0) / 1000.0) * 1000;
        }

        /// <summary>Distanza minima tra il VFO e il centro dell'SDR (la riga del continuo).</summary>
        public const int DcGuardHz = 3000;

        /// <summary>
        /// Centro da dare all'SDR secondo la scelta: 0 come <see cref="FollowCenter"/>, 1 sempre sul VFO A, 2 fisso su
        /// <paramref name="fixedHz"/>. Per 1 e 2 si toglie la correzione <paramref name="calHz"/>: il centro vero dell'IQ
        /// è quello mostrato, come se lo aspetta il programma che lo riceve.
        /// </summary>
        public static long TargetCenter(int mode, long fixedHz, long current, long vfo, int rate, int calHz) =>
            mode == 2 && fixedHz > 0 ? fixedHz - calHz
            : mode == 1 ? (vfo > 0 ? vfo - calHz : current)
            : FollowCenter(current, vfo, rate);

        private volatile int _centerMode;
        private long _fixedCenter;

        /// <summary>Sceglie il centro dell'SDR (vedi <see cref="TargetCenter"/>); vale subito, anche con l'SDR aperto.</summary>
        public void SetCenterMode(int mode, long fixedHz)
        {
            if (mode == _centerMode && fixedHz == Interlocked.Read(ref _fixedCenter)) return;
            Interlocked.Exchange(ref _fixedCenter, fixedHz); _centerMode = mode;
            FollowRadio();
        }

        private long Target(ITunableIqSource t, long current) =>
            TargetCenter(_centerMode, Interlocked.Read(ref _fixedCenter), current, FreqA, t.SampleRate, SdrCalHz);

        /// <summary>Riaccorda l'SDR se serve: il VFO A è uscito dalla sua banda, o il centro scelto è un altro.</summary>
        private void FollowRadio()
        {
            if (_iq is not ITunableIqSource t) return;
            long c = Target(t, t.CenterHz);
            if (c <= 0 || c == t.CenterHz) return;
            try { t.Tune(c); }
            catch (Exception ex) { Write($"SDR: {ex.Message}"); }
        }

        // ================================================================ collegamento

        public void Start() => _loop ??= Task.Run(LoopAsync);

        private async Task LoopAsync()
        {
            var ct = _cts.Token;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    Status = Lang.T($"CAT {_endpoint}: apro la porta", $"CAT {_endpoint}: opening the port");
                    Changed();
                    var link = _openCat();
                    _hint = link.NoReplyHint;
                    link.Received += OnData;
                    _link = link;
                    Connected = true;
                    _memUnreadable = false;
                    Interlocked.Exchange(ref _lastReplyTicks, Environment.TickCount64);
                    // niente informazioni automatiche: si legge tutto a domanda, così l'ordine è certo
                    // il collegamento è caduto mentre trasmettevamo: prima di tutto la radio torna in ricezione
                    if (_rxUnconfirmed) { ForceRx(10_000); Send("TX0;"); }
                    Send("AI0;ID;VS;FA;FB;MD0;TX;ST;KS;KP;XT;");
                    OpenKeyLine();
                    OpenAudio();
                    if (_iqWanted) _ = Task.Run(OpenIq);   // a parte: avviare il servizio dell'SDR può durare secondi, il CAT non aspetta
                    int n = 0;
                    while (!ct.IsCancellationRequested)
                    {
                        await Task.Delay(PollMs, ct);
                        CheckMaxTx();
                        if (Environment.TickCount64 - Interlocked.Read(ref _lastReplyTicks) > ReplyTimeout.TotalMilliseconds)
                        {
                            try { _hint = link.NoReplyHint; } catch { }
                            throw new IOException(Lang.T($"la radio non risponde ({_hint})", $"the radio does not answer ({_hint})"));
                        }
                        // frequenza, modo e TX a ogni giro; il resto ogni secondo
                        Send(++n % 5 == 0 ? "VS;FA;FB;MD0;TX;ST;KS;KP;XT;" : "VS;FA;FB;MD0;TX;");
                        if (n % 25 == 0 && Device.Length == 0) Send("ID;");
                        if (n % 25 == 0 && Interlocked.CompareExchange(ref _iqChecking, 1, 0) == 0)
                            _ = Task.Run(() => { try { CheckAudio(); CheckIq(); } catch (Exception ex) { Report("Audio/IQ", ex); } finally { Interlocked.Exchange(ref _iqChecking, 0); } });
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    string msg = ex.InnerException?.Message ?? ex.Message;
                    Status = Lang.T($"CAT {_endpoint} non raggiungibile: {msg}", $"CAT {_endpoint} not reachable: {msg}");
                    if (msg != _lastError) { _lastError = msg; Write(Status); }
                }
                catch { }
                Cleanup();
                try { await Task.Delay(3000, ct); } catch { break; }
            }
        }

        private string _keyError = "";

        private void OpenKeyLine()
        {
            if (_openKey == null) return;
            try
            {
                _key = _openKey();
                _keyError = "";
                Write(Lang.T("CW manipolato con DTR/RTS (sulla radio: PC KEYING)", "CW keyed with DTR/RTS (on the radio: PC KEYING)"));
            }
            catch (Exception ex)
            {
                _key = null;
                // con la radio spenta si riprova ogni pochi secondi: lo stesso errore si scrive una volta sola
                string m = Lang.T($"Porta di manipolazione non aperta ({ex.Message}): uso il keyer della radio", $"Keying port not opened ({ex.Message}): using the radio keyer");
                if (m != _keyError) { _keyError = m; Write(m); }
            }
        }

        private readonly object _audioLock = new();
        private string _audioError = "";
        private long _lastAudioTicks;
        private volatile bool _audioStalled;
        /// <summary>Senza campioni dalla scheda audio per questo tempo, la si riapre.</summary>
        internal TimeSpan AudioTimeout { get; set; } = TimeSpan.FromSeconds(10);

        private void OpenAudio()
        {
            if (_openAudio == null) return;
            lock (_audioLock)
            {
                if (_audio != null || !Connected) return;
                IAudioSource? a = null;
                try
                {
                    a = _openAudio();
                    if (a == null) { AudioError(Lang.T("Nessuna scheda audio della radio trovata: niente decodifica (riprovo ogni 5 s)", "No radio sound card found: no decoding (retrying every 5 s)")); return; }
                    a.Samples += OnAudio;
                    a.Start();
                    Interlocked.Exchange(ref _lastAudioTicks, Environment.TickCount64);
                    _audio = a;
                    _audioError = "";
                    // riaperta perché muta: lo si dice quando il suono torna davvero
                    if (!_audioStalled) Write(Lang.T($"Audio da «{a.Name}»", $"Audio from \"{a.Name}\""));
                }
                catch (Exception ex)
                {
                    if (a != null) DropAudio(a);
                    AudioError(Lang.T($"Scheda audio non aperta: {ex.Message} (riprovo ogni 5 s)", $"Sound card not opened: {ex.Message} (retrying every 5 s)"));
                }
            }
        }

        /// <summary>Lo stesso errore a ogni nuovo tentativo si scrive una volta sola.</summary>
        private void AudioError(string m)
        {
            if (m == _audioError) return;
            _audioError = m;
            Write(m);
        }

        private void DropAudio(IAudioSource a)
        {
            a.Samples -= OnAudio;
            try { a.Stop(); a.Dispose(); } catch { }
        }

        private void CloseAudio()
        {
            lock (_audioLock)
            {
                var a = _audio; _audio = null;
                if (a != null) DropAudio(a);
            }
        }

        /// <summary>
        /// Ogni 5 s, con la radio collegata: la scheda audio che manca (USB della radio comparsa dopo) si cerca di nuovo;
        /// se è aperta ma non manda più campioni (USB staccata e riattaccata) la si chiude e si riapre.
        /// </summary>
        private void CheckAudio()
        {
            if (_openAudio == null || !Connected) return;
            if (_audio != null)
            {
                if (Environment.TickCount64 - Interlocked.Read(ref _lastAudioTicks) <= AudioTimeout.TotalMilliseconds) return;
                if (!_audioStalled)
                {
                    _audioStalled = true;
                    Write(Lang.T("La scheda audio della radio non manda più suono: la riapro", "The radio sound card stopped sending sound: reopening it"));
                }
                CloseAudio();
            }
            OpenAudio();
        }

        private void OnAudio(float[] x, int n, int rate)
        {
            Interlocked.Exchange(ref _lastAudioTicks, Environment.TickCount64);
            if (_audioStalled)
            {
                _audioStalled = false;
                Write(Lang.T("Il suono della radio è tornato", "The radio sound is back"));
            }
            try { RxAudio?.Invoke(x, n, rate); } catch (Exception ex) { Report(Lang.T("Decodificatore", "Decoder"), ex); }
        }

        private void Cleanup()
        {
            StopKeying();
            bool wasReady = Ready;
            Connected = false; Ready = false; Trx = false;
            var l = _link; _link = null;
            if (l != null) { l.Received -= OnData; try { l.Dispose(); } catch { } }
            var k = _key; _key = null;
            try { k?.Dispose(); } catch { }
            CloseAudio();
            CloseIqNoWait();
            lock (_rxLock) _rxBuf.Clear();
            if (wasReady) Status = Lang.T("CAT non collegato", "CAT not connected");
            Changed();
        }

        private void Send(string commands)
        {
            var l = _link;
            if (l == null) return;
            try { l.Write(commands); }
            catch (Exception ex) { Write(Lang.T($"CAT: scrittura non riuscita ({ex.Message})", $"CAT: write failed ({ex.Message})")); }
        }

        // ================================================================ risposte

        private void OnData(string s)
        {
            System.Collections.Generic.List<string> replies;
            lock (_rxLock) replies = YaesuCat.Split(_rxBuf, s);
            if (replies.Count == 0) return;
            Interlocked.Exchange(ref _lastReplyTicks, Environment.TickCount64);
            bool changed = false;
            foreach (var r in replies) changed |= OnReply(r);
            if (changed) Changed();
        }

        private bool _unknownNoted;

        /// <summary>Una risposta della radio, senza «;». Vero se è cambiato lo stato.</summary>
        internal bool OnReply(string r)
        {
            if (r == "?")
            {
                if (!_unknownNoted) { _unknownNoted = true; Write(Lang.T("CAT: la radio non conosce un comando («?;»)", "CAT: the radio did not understand a command (\"?;\")")); }
                return false;
            }
            if (r.Length < 3) return false;
            string cmd = r.Substring(0, 2), p = r.Substring(2);
            switch (cmd)
            {
                case "ID":
                    {
                        string d = YaesuCat.Model(p);
                        if (d == Device) return false;
                        Device = d;
                        Write(Lang.T($"Radio: {d}", $"Radio: {d}"));
                        return true;
                    }
                case "FA":
                    if (!long.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out long fa)) return false;
                    bool firstReady = !Ready;
                    Ready = Connected;
                    if (firstReady && Ready)
                    {
                        _lastError = "";
                        Status = Lang.T($"CAT {_endpoint}: collegato", $"CAT {_endpoint}: connected");
                        Write(Status);
                    }
                    if (fa == _fa && !firstReady) return false;
                    _fa = fa;
                    FollowRadio();
                    return true;
                case "FB":
                    if (!long.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out long fb) || fb == _fb) return false;
                    _fb = fb;
                    FollowRadio();
                    return true;
                case "VS":
                    {
                        // VFO in primo piano: il programma (e l'SDR) segue quello che si ascolta
                        bool b = p[0] == '1';
                        if (b == _vfoB) return false;
                        _vfoB = b;
                        FollowRadio();
                        return true;
                    }
                case "MD":
                    {
                        if (p.Length < 2) return false;
                        string m = YaesuCat.ParseMode(p[1], out bool lower);
                        if (m == Modulation && lower == _lower) return false;
                        Modulation = m; _lower = lower; return true;
                    }
                case "TX":
                    {
                        bool tx = p[0] != '0';
                        OnTxState(tx);
                        if (tx == Trx) return false;
                        Trx = tx; return true;
                    }
                case "ST":
                    {
                        bool sp = p[0] != '0';
                        if (sp == Split) return false;
                        Split = sp; return true;
                    }
                case "XT":
                    {
                        bool x = p[0] != '0';
                        if (x == Xit) return false;
                        Xit = x; return true;
                    }
                case "KS":
                    if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out int ks) || ks == CwMacrosSpeed) return false;
                    CwMacrosSpeed = ks; return true;
                case "KP":
                    {
                        if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out int kp)) return false;
                        int hz = YaesuCat.PitchFromKp(kp);
                        if (hz == CwPitchHz) return false;
                        CwPitchHz = hz; return true;
                    }
                case "KM":
                    // messaggio della memoria del keyer, letto prima di scriverci sopra
                    if (p[0] - '0' == KeyerMemory && _memRead is { } ev && !ev.IsSet)
                    {
                        // così com'è (spazi fino a 50 caratteri o «}» finale): rimesso uguale, byte per byte
                        _memSaved = p.Substring(1);
                        ev.Set();
                    }
                    return false;
            }
            return false;
        }

        // ================================================================ comandi

        public Task<bool> SetFreqAAsync(long hz)
        {
            if (!Connected || hz <= 0) return Task.FromResult(false);
            if (_vfoB) _fb = hz; else _fa = hz;
            Send(YaesuCat.SetFreq(_vfoB ? 'B' : 'A', hz));
            FollowRadio();
            return Task.FromResult(true);
        }

        public Task<bool> SetFreqBAsync(long hz)
        {
            if (!Connected || hz <= 0) return Task.FromResult(false);
            if (_vfoB) _fa = hz; else _fb = hz;
            Send(YaesuCat.SetFreq(_vfoB ? 'A' : 'B', hz));
            return Task.FromResult(true);
        }

        /// <summary>VFO B = VFO A (frequenza e modo, comando «AB;»): il VFO B di trasmissione resta in CW come l'A.</summary>
        public Task<bool> CopyAToBAsync()
        {
            if (!Connected || _vfoB) return Task.FromResult(false);
            _fb = _fa;
            Send("AB;");
            return Task.FromResult(true);
        }

        public Task<bool> SetSplitAsync(bool on)
        {
            if (!Connected) return Task.FromResult(false);
            Split = on;
            Send(on ? "ST1;" : "ST0;");
            return Task.FromResult(true);
        }

        /// <summary>XIT con il clarifier di trasmissione (±9 999 Hz).</summary>
        public Task<bool> SetXitAsync(bool on, int hz)
        {
            if (!Connected) return Task.FromResult(false);
            Xit = on;
            if (!on) { Send("XT0;"); return Task.FromResult(true); }
            int h = Math.Clamp(hz, -9999, 9999);
            Send("RC;" + (h >= 0 ? $"RU{h.ToString("D4", CultureInfo.InvariantCulture)};" : $"RD{(-h).ToString("D4", CultureInfo.InvariantCulture)};") + "XT1;");
            return Task.FromResult(true);
        }

        public Task<bool> SetModulationAsync(string mode)
        {
            if (!Connected || string.IsNullOrWhiteSpace(mode)) return Task.FromResult(false);
            Send(YaesuCat.SetMode(mode, IsCwLower));
            return Task.FromResult(true);
        }

        public Task<bool> SetTrxAsync(bool tx)
        {
            if (!Connected) return Task.FromResult(false);
            Send(tx ? "TX1;" : "TX0;");
            return Task.FromResult(true);
        }

        /// <summary>Velocità del keyer della radio (KS), usata anche dal keyer DTR/RTS.</summary>
        public Task<bool> SetCwMacrosSpeedAsync(int wpm)
        {
            if (!Connected) return Task.FromResult(false);
            CwMacrosSpeed = Math.Clamp(wpm, 4, 60);
            Send(YaesuCat.SetKeyerSpeed(CwMacrosSpeed));
            return Task.FromResult(true);
        }

        private bool _delayNoted;
        /// <summary>
        /// Con DTR/RTS il programma passa in TX via CAT e aspetta questo tempo prima del primo segno. Con il keyer
        /// della radio il ritardo è quello del break-in della radio, che il programma non cambia.
        /// </summary>
        public Task<bool> SetCwMacrosDelayAsync(int ms)
        {
            CwMacrosDelay = Math.Clamp(ms, 0, 1000);
            if (_key == null && !_delayNoted && Connected)
            {
                _delayNoted = true;
                Write(Lang.T("CAT: con il keyer della radio il ritardo PTT → CW è quello del break-in del FTDX10 (menu della radio)", "CAT: with the radio keyer the PTT → CW delay is the FTDX10 break-in delay (radio menu)"));
            }
            return Task.FromResult(true);
        }

        public Task<bool> SpotAsync(string call, long hz, uint argb = 0xFF22A447, string text = "") => Task.FromResult(false);
        public Task<bool> SpotDeleteAsync(string call) => Task.FromResult(false);

        private bool _iqNoted;
        public Task StartIqAsync(int rate)
        {
            if (_openIq == null)
            {
                if (!_iqNoted) { _iqNoted = true; Write(Lang.T("Il FTDX10 non manda IQ al PC: per lo skimmer scegli in ⚙ la scheda IQ dell'SDR sul tap RF", "The FTDX10 sends no IQ to the PC: for the skimmer choose the IQ sound card of the SDR on the RF tap in ⚙")); }
                return Task.CompletedTask;
            }
            _iqRate = rate;
            _iqWanted = true;
            return Task.Run(ApplyIq);   // aprire l'SDR può durare secondi: la finestra non aspetta
        }

        /// <summary>
        /// Porta l'SDR allo stato voluto adesso (aperto alla frequenza chiesta, o chiuso). Guarda sempre l'ultima
        /// richiesta, quindi con più clic di seguito non conta l'ordine in cui partono i lavori.
        /// </summary>
        private void ApplyIq()
        {
            lock (_iqOpenLock)
            {
                if (!_iqWanted) { CloseIqLocked(); return; }
                if (_iq != null && _iqOpenRate == _iqRate) return;
                CloseIqLocked();
                OpenIqLocked();
            }
        }

        private volatile bool _iqSuspended;

        /// <summary>
        /// Il PC va in sospensione: si chiude l'SDR adesso (la sospensione con l'IQ in corso fa cadere il servizio
        /// della SDRplay API). Lo skimmer resta voluto: dopo <see cref="ResumeIq"/> si riapre da solo.
        /// </summary>
        public void SuspendIq()
        {
            _iqSuspended = true;
            CloseIq();
        }

        /// <summary>Il PC si è risvegliato: l'SDR si riapre al prossimo controllo (entro 5 s).</summary>
        public void ResumeIq()
        {
            _iqSuspended = false;
            Interlocked.Exchange(ref _lastIqTicks, Environment.TickCount64);
        }

        public Task<bool> StopIqAsync()
        {
            _iqWanted = false;
            return Task.Run(() => { ApplyIq(); return true; });
        }

        private void OpenIq()
        {
            lock (_iqOpenLock) OpenIqLocked();
        }

        private void OpenIqLocked()
        {
            if (IqNotNow || _openIq == null || _iq != null) return;
            IIqSource? q = null;
            try
            {
                int rate = _iqRate;
                q = _openIq(rate > 0 ? rate : 96000);
                if (q == null) { Write(Lang.T("Scheda IQ dell'SDR non trovata", "SDR IQ sound card not found")); return; }
                q.Iq += OnIqSamples;
                if (q is ITunableIqSource tq)
                {
                    if (Target(tq, 0) is > 0 and long c0) tq.Tune(c0);
                    q.Start();
                    if (IqNotNow) { DropIq(q); return; }
                    _iqOpenRate = rate;
                    Interlocked.Exchange(ref _lastIqTicks, Environment.TickCount64);
                    _iqError = "";
                    _iq = q;
                    // la risposta a FA; può arrivare mentre il ricevitore si avvia (_iq ancora null): si riaccorda ora
                    FollowRadio();
                    Write(_centerMode == 2 && Interlocked.Read(ref _fixedCenter) > 0
                        ? Lang.T($"IQ da {q.Name}, centro fisso {IqCenterHz / 1000.0:0.000} kHz", $"IQ from {q.Name}, fixed centre {IqCenterHz / 1000.0:0.000} kHz")
                        : Lang.T($"IQ da {q.Name}, accordato da {Brand.Name} sulla frequenza della radio", $"IQ from {q.Name}, tuned by {Brand.Name} to follow the radio"));
                    return;
                }
                q.Start();
                if (IqNotNow) { DropIq(q); return; }
                _iqOpenRate = rate;
                _iq = q;
                Write(Lang.T($"IQ dell'SDR da «{q.Name}», centro {(SdrCenterHz > 0 ? (SdrCenterHz / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) + " kHz" : "= VFO A")}",
                             $"SDR IQ from \"{q.Name}\", centre {(SdrCenterHz > 0 ? (SdrCenterHz / 1000.0).ToString("0.000", CultureInfo.InvariantCulture) + " kHz" : "= VFO A")}"));
            }
            catch (Exception ex)
            {
                if (q != null && _iq != q) DropIq(q);   // aperto a metà: non resta occupato
                // lo stesso errore a ogni nuovo tentativo (ogni 5 s) si scrive una volta sola
                string m = Lang.T($"Scheda IQ non aperta: {ex.Message} (riprovo ogni 5 s)", $"IQ sound card not opened: {ex.Message} (retrying every 5 s)");
                if (m != _iqError) { _iqError = m; Write(m); }
                return;
            }
            if (_iqError.Length > 0) _iqError = "";
            Interlocked.Exchange(ref _lastIqTicks, Environment.TickCount64);
        }

        /// <summary>L'SDR adesso non serve: skimmer spento, radio scollegata o PC in sospensione (può cambiare mentre si apre).</summary>
        private bool IqNotNow => !_iqWanted || !Connected || _iqSuspended;

        private void DropIq(IIqSource q)
        {
            q.Iq -= OnIqSamples;
            try { q.Stop(); q.Dispose(); } catch { }
        }

        private int _iqOpenRate;
        private string _iqError = "";
        private int _iqChecking;
        private readonly object _iqOpenLock = new();
        private long _lastIqTicks;

        /// <summary>
        /// Ogni 5 s, con la radio collegata: se l'IQ serve ma non è aperto si riprova (per esempio il servizio della
        /// SDRplay API era fermo); se è aperto ma da 10 s non arriva niente (servizio caduto) lo si chiude e si riapre.
        /// </summary>
        private void CheckIq()
        {
            if (!_iqWanted || _openIq == null || _iqSuspended) return;
            if (_iq == null) { OpenIq(); return; }
            if (Environment.TickCount64 - Interlocked.Read(ref _lastIqTicks) > 10_000)
            {
                Write(Lang.T("IQ fermo da 10 s: riapro il ricevitore", "No IQ for 10 s: reopening the receiver"));
                CloseIq();
                OpenIq();
            }
        }

        private void CloseIq()
        {
            lock (_iqOpenLock) CloseIqLocked();
        }

        private void CloseIqLocked()
        {
            var q = _iq; _iq = null;
            if (q == null) return;
            DropIq(q);
        }

        /// <summary>
        /// Chiusura del collegamento: se l'SDR si sta ancora aprendo (la ricerca in rete può durare molti secondi) non si
        /// aspetta: chi lo apre vede che non serve più e lo chiude da sé.
        /// </summary>
        private void CloseIqNoWait()
        {
            if (!Monitor.TryEnter(_iqOpenLock, 300)) return;
            try { CloseIqLocked(); } finally { Monitor.Exit(_iqOpenLock); }
        }

        private bool _outsideNoted;

        private void OnIqSamples(float[] iq, int pairs, int rate)
        {
            Interlocked.Exchange(ref _lastIqTicks, Environment.TickCount64);
            long center = IqCenterHz;
            if (center <= 0) return;
            // il VFO A fuori dalla banda dell'SDR (cambio di banda sulla radio ma non sull'SDR): lo si dice una volta
            bool outside = _iq is not ITunableIqSource && SdrCenterHz > 0 && FreqA > 0 && Math.Abs(FreqA - center) > rate / 2;
            if (outside && !_outsideNoted)
                Write(Lang.T($"Il VFO A è fuori dalla banda dell'SDR (centro {center / 1000.0:0.000} kHz ± {rate / 2000} kHz): cambia il centro in ⚙",
                             $"VFO A is outside the SDR band (centre {center / 1000.0:0.000} kHz ± {rate / 2000} kHz): change the centre in ⚙"));
            _outsideNoted = outside;
            try { IqData?.Invoke(iq, pairs, rate, center); } catch (Exception ex) { Report("Skimmer", ex); }
        }

        // ================================================================ CW

        private readonly BlockingCollection<(string text, int gen)> _txQueue = new();
        private Thread? _txThread;
        private int _txGen;
        private volatile bool _pttByUs;

        // Trasmissione comandata da noi: PTT, avvio del keyer della radio e arresto passano da questo lucchetto insieme al
        // numero di generazione, così un Esc non cade mai tra il controllo e il comando.
        private readonly object _txLock = new();
        private volatile bool _radioKeying;   // il keyer della radio sta mandando un nostro messaggio
        private long _txSince;                // da quando trasmettiamo noi (ms), 0 = no
        private volatile bool _rxUnconfirmed; // abbiamo messo la radio in TX e non ha ancora detto di essere tornata in RX
        private long _forceRxUntil;           // fino a qui un «TX» letto dalla radio si annulla con TX0
        private int _forceRxLeft;

        /// <summary>Il programma sta trasmettendo (la radio lo conferma solo alla lettura dopo).</summary>
        public bool Keying => _pttByUs || _radioKeying;

        /// <summary>Durata massima di una trasmissione del programma: oltre, si torna in ricezione.</summary>
        internal TimeSpan MaxTx { get; set; } = TimeSpan.FromMinutes(5);

        /// <summary>Per un po' la radio deve stare in ricezione: se risponde ancora «TX», TX0 si ripete (poche volte).</summary>
        private void ForceRx(int ms)
        {
            Volatile.Write(ref _forceRxLeft, 3);
            Interlocked.Exchange(ref _forceRxUntil, Environment.TickCount64 + ms);
        }

        /// <summary>Comincia una nostra trasmissione (con <see cref="_txLock"/> preso).</summary>
        private void TxStarted()
        {
            Interlocked.Exchange(ref _forceRxUntil, 0);
            _rxUnconfirmed = true;
            if (_txSince == 0) _txSince = Environment.TickCount64;
        }

        /// <summary>La radio ha detto se trasmette: conferma della ricezione, o TX0 da ripetere dopo un arresto.</summary>
        private void OnTxState(bool tx)
        {
            if (Keying) return;
            if (!tx)
            {
                _rxUnconfirmed = false;
                // ancora 0,4 s di guardia: il messaggio del keyer potrebbe partire subito dopo questa risposta
                long soon = Environment.TickCount64 + 400;
                if (Interlocked.Read(ref _forceRxUntil) > soon) Interlocked.Exchange(ref _forceRxUntil, soon);
                return;
            }
            if (Environment.TickCount64 >= Interlocked.Read(ref _forceRxUntil)) return;
            lock (_txLock)
            {
                if (Keying || Environment.TickCount64 >= Interlocked.Read(ref _forceRxUntil) || _forceRxLeft <= 0) return;
                _forceRxLeft--;
                Send("TX0;");
            }
        }

        private void CheckMaxTx()
        {
            lock (_txLock)
            {
                if (!Keying || _txSince == 0 || Environment.TickCount64 - _txSince <= MaxTx.TotalMilliseconds) return;
                StopKeying();
            }
            Write(Lang.T($"Trasmissione fermata: più di {MaxTx.TotalMinutes:0.#} minuti di seguito", $"Transmission stopped: more than {MaxTx.TotalMinutes:0.#} minutes in a row"));
        }

        public Task<bool> SendCwAsync(string text)
        {
            if (!Connected) return Task.FromResult(false);
            string t = _key != null ? (text ?? "").ToUpperInvariant().Replace('\r', ' ').Replace('\n', ' ') : YaesuCat.KeyerText(text);
            if (t.Trim().Length == 0) return Task.FromResult(false);
            EnsureTxThread();
            int gen = Volatile.Read(ref _txGen);
            if (_key != null) _txQueue.Add((t, gen));
            else foreach (var part in YaesuCat.SplitMessage(t)) _txQueue.Add((part, gen));
            return Task.FromResult(true);
        }

        public Task<bool> StopCwAsync()
        {
            StopKeying();
            return Task.FromResult(true);
        }

        private void StopKeying()
        {
            lock (_txLock)
            {
                Interlocked.Increment(ref _txGen);
                while (_txQueue.TryTake(out _)) { }
                try { _key?.SetKey(false); } catch (Exception ex) { Report(Lang.T("Manipolazione: tasto non rilasciato", "Keying: key not released"), ex); }
                bool radio = _radioKeying || (_key == null && Trx);
                _radioKeying = false;
                _txSince = 0;
                if (_pttByUs) { _pttByUs = false; PttOff(); ForceRx(1500); }
                // ferma anche il messaggio del keyer della radio, senza aspettare che la radio dica di essere in TX
                else if (radio) { Send("TX0;"); ForceRx(1500); }
            }
        }

        private void EnsureTxThread()
        {
            if (_txThread != null) return;
            lock (_txQueue)
            {
                if (_txThread != null) return;
                _txThread = new Thread(TxLoop) { IsBackground = true, Name = "CW keyer", Priority = ThreadPriority.Highest };
                _txThread.Start();
            }
        }

        [DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);

        private void TxLoop()
        {
            // su Windows Sleep(1) dura davvero 1 ms solo con il timer di sistema a 1 ms
            if (OperatingSystem.IsWindows()) { try { timeBeginPeriod(1); } catch { } }
            var ct = _cts.Token;
            try
            {
                while (!ct.IsCancellationRequested)
                {
                    var (text, gen) = _txQueue.Take(ct);
                    if (gen != Volatile.Read(ref _txGen)) continue;
                    if (_key != null) KeyText(text, gen);
                    else PlayOnRadio(text, gen);
                    if (_txQueue.Count == 0)
                    {
                        if (_pttByUs && gen == Volatile.Read(ref _txGen))
                        {
                            // coda finita: un attimo di coda prima di tornare in ricezione
                            Thread.Sleep(50);
                            lock (_txLock)
                                if (_pttByUs && _txQueue.Count == 0) { _pttByUs = false; _txSince = 0; PttOff(); }
                        }
                        if (_txQueue.Count == 0) { try { CwQueueEmpty?.Invoke(); } catch { } }
                        if (_txQueue.Count == 0 && _memDirty != 0) RestoreMemoryWhenIdle(ct);
                    }
                }
            }
            catch (OperationCanceledException) { }
            catch (ObjectDisposedException) { }
        }

        private void PttOn()
        {
            if (_key is { HasPtt: true } k) { try { k.SetPtt(true); } catch (Exception ex) { Write($"PTT: {ex.Message}"); } }
            else Send("TX1;");
        }

        private void PttOff()
        {
            if (_key is { HasPtt: true } k) { try { k.SetPtt(false); } catch (Exception ex) { Report(Lang.T("PTT non rilasciato", "PTT not released"), ex); } }
            else Send("TX0;");
        }

        /// <summary>Manipola DTR/RTS con il tempo dei segni fatto qui (PTT via CAT o sull'altra linea, e ritardo prima del primo segno).</summary>
        private void KeyText(string text, int gen)
        {
            var key = _key;
            if (key == null) return;
            if (!_pttByUs && Ptt != PttMode.None)
            {
                lock (_txLock)
                {
                    if (gen != Volatile.Read(ref _txGen)) return;   // Esc arrivato intanto
                    TxStarted();
                    _pttByUs = true;
                    PttOn();
                }
                if (CwMacrosDelay > 0) Thread.Sleep(CwMacrosDelay);
            }
            double unit = CwTimeline.UnitMs(CwMacrosSpeed > 0 ? CwMacrosSpeed : 25);
            var sw = Stopwatch.StartNew();
            double at = 0;
            try
            {
                foreach (var step in CwTimeline.Build(text))
                {
                    lock (_txLock)
                    {
                        if (gen != Volatile.Read(ref _txGen)) break;
                        key.SetKey(step.Down);
                    }
                    at += step.Units * unit;
                    WaitUntil(sw, at);
                    if (step.Echo != null) { try { CwMonitor?.Invoke(step.Echo); } catch { } }   // anche lo spazio: l'eco ha le parole separate
                }
            }
            catch (Exception ex) { Write(Lang.T($"Manipolazione interrotta: {ex.Message}", $"Keying stopped: {ex.Message}")); }
            finally { try { key.SetKey(false); } catch (Exception ex) { Report(Lang.T("Manipolazione: tasto non rilasciato", "Keying: key not released"), ex); } }
        }

        /// <summary>
        /// Keyer della radio: il testo va nella memoria scelta (KMn…}) e parte con KY6…KYA. La radio non dice quale carattere
        /// sta trasmettendo: l'eco segue il tempo calcolato alla velocità del keyer.
        /// </summary>
        private void PlayOnRadio(string text, int gen)
        {
            SaveMemory();
            int m = KeyerMemory;
            lock (_txLock)
            {
                if (gen != Volatile.Read(ref _txGen)) return;   // Esc mentre si leggeva la memoria
                TxStarted();
                _radioKeying = true;
                Send($"KM{m}{text.TrimEnd()}}};KY{YaesuCat.TextMemoryPlay(m)};");
            }
            double unit = CwTimeline.UnitMs(CwMacrosSpeed > 0 ? CwMacrosSpeed : 25);
            var sw = Stopwatch.StartNew();
            double at = 0;
            foreach (var step in CwTimeline.Build(text))
            {
                if (gen != Volatile.Read(ref _txGen)) return;
                at += step.Units * unit;
                if (step.Echo == null) continue;
                WaitUntil(sw, at);
                try { CwMonitor?.Invoke(step.Echo); } catch { }   // anche lo spazio: l'eco ha le parole separate
            }
            WaitUntil(sw, at);
            lock (_txLock)
                if (gen == Volatile.Read(ref _txGen)) { _radioKeying = false; _txSince = 0; }
        }

        // ================================================================ memoria del keyer della radio

        private volatile ManualResetEventSlim? _memRead;
        private string _memSaved = "";
        private int _memDirty;            // 1 = nella memoria c'è il nostro testo e _memSaved va rimesso
        private volatile bool _memUnreadable;

        /// <summary>Prima di scrivere nella memoria del keyer ne legge il messaggio (una volta per trasmissione).</summary>
        private void SaveMemory()
        {
            if (_memDirty != 0 || _memUnreadable) return;
            int m = KeyerMemory;
            using var ev = new ManualResetEventSlim();
            _memRead = ev;
            Send($"KM{m};");
            bool ok = ev.Wait(800);
            _memRead = null;
            if (ok)
            {
                Volatile.Write(ref _memDirty, 1);
                return;
            }
            _memUnreadable = true;   // fino al prossimo collegamento non si riprova
            Write(Lang.T($"CAT: la memoria {m} del keyer non si legge: il suo messaggio non sarà rimesso dopo la trasmissione",
                         $"CAT: keyer memory {m} cannot be read: its message will not be put back after transmitting"));
        }

        /// <summary>A trasmissione finita (la radio è tornata in ricezione) rimette nella memoria il messaggio di prima.</summary>
        private void RestoreMemoryWhenIdle(CancellationToken ct)
        {
            var sw = Stopwatch.StartNew();
            Thread.Sleep(2 * PollMs);   // lascia arrivare un TX aggiornato
            while (Trx && Connected && sw.ElapsedMilliseconds < 15000 && _txQueue.Count == 0 && !ct.IsCancellationRequested)
                Thread.Sleep(50);
            if (_txQueue.Count == 0 && !ct.IsCancellationRequested) RestoreMemory();
        }

        private void RestoreMemory()
        {
            if (_link == null || Interlocked.Exchange(ref _memDirty, 0) == 0) return;
            string t = _memSaved;
            if (t.Length < 50 && !t.EndsWith('}')) t = t.PadRight(50);
            Send($"KM{KeyerMemory}{t};");
        }

        private static void WaitUntil(Stopwatch sw, double ms)
        {
            while (true)
            {
                double rem = ms - sw.Elapsed.TotalMilliseconds;
                if (rem <= 0) return;
                if (rem > 2.5) Thread.Sleep(1);
                else Thread.SpinWait(100);
            }
        }

        // ================================================================ fine

        private void Write(string s) { try { Log?.Invoke(s); } catch { } }

        private readonly ConcurrentDictionary<string, byte> _reported = new();
        /// <summary>
        /// Un errore che prima si perdeva in silenzio (decodificatore, skimmer, rilascio di tasto e PTT): si scrive nel
        /// registro la prima volta, con il punto del codice, così si può capire; le volte dopo no, per non riempirlo.
        /// </summary>
        private void Report(string where, Exception ex)
        {
            string key = $"{where}|{ex.GetType().Name}|{ex.Message}";
            if (!_reported.TryAdd(key, 0)) return;
            string[] st = ex.StackTrace?.Split('\n', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
            string at = st.Length > 0 ? st[0].Trim() : "";
            Write(Lang.T($"{where}: errore {ex.GetType().Name}: {ex.Message} {at} (scritto una volta sola)",
                         $"{where}: error {ex.GetType().Name}: {ex.Message} {at} (shown once)"));
        }
        private void Changed() { try { StateChanged?.Invoke(); } catch { } }

        public void Dispose()
        {
            if (_cts.IsCancellationRequested) return;
            StopKeying();
            RestoreMemory();
            _cts.Cancel();
            Cleanup();
            try { _loop?.Wait(1000); } catch { }
            _txQueue.CompleteAdding();
        }
    }
}
