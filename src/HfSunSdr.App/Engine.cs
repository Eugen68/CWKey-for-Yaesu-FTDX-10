// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Linq;
using System.Threading;
using System.Collections.Concurrent;
using System.Collections.Generic;
using HfSunSdr.Dsp;
using HfSunSdr.Settings;
using HfSunSdr.Rig;
using HfSunSdr.Tci;

namespace HfSunSdr.App
{
    /// <summary>
    /// Collega il TCI alla catena di ricezione (decodificatore sul pitch e skimmer sul flusso IQ).
    /// L'audio arriva sul thread del WebSocket; l'interfaccia legge le code a ogni passo del suo timer.
    /// </summary>
    public sealed class Engine : IDisposable
    {
        public AppSettings Settings { get; }
        /// <summary>La radio: TCI (SunKey, SunKeyMB1) o API SmartSDR (SunKey_Flex).</summary>
        public IRadio? Tci { get; private set; }
        public CwReceiver Receiver { get; }
        public Skimmer? Skimmer { get; private set; }

        public readonly ConcurrentQueue<string> RxText = new();
        public readonly ConcurrentQueue<string> TxEcho = new();
        public readonly ConcurrentQueue<string> LogLines = new();
        public readonly ConcurrentQueue<(float[] row, double t)> Rows = new();
        /// <summary>Lettere di DeepCW con il loro istante, per la cascata.</summary>
        public readonly ConcurrentQueue<IReadOnlyList<DeepCwChar>> DeepChars = new();
        public DeepCwModel? Model { get; }
        /// <summary>Testo provvisorio di DeepCW (ultimi 2 s), sostituito a ogni passo.</summary>
        public volatile object? PendingBox;
        public (string text, IReadOnlyList<DeepCwChar> chars)? Pending
        {
            get => PendingBox as (string, IReadOnlyList<DeepCwChar>)?;
            set => PendingBox = value;
        }
        /// <summary>Database dei nominativi (SCP), se trovato.</summary>
        public volatile Morse.CallDatabase? Calls;

        /// <summary>Prefissi DXCC (cty.dat) per controllare i nominativi presi dal testo.</summary>
        public volatile Morse.CtyDat? Cty;

        public void LoadCty() => System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var c = Morse.CtyDat.Load();
                Cty = c;
                LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} cty.dat: {c.EntityCount} paesi, {c.Version} ({c.Source})", $"{DateTime.Now:HH:mm:ss} cty.dat: {c.EntityCount} entities, {c.Version} ({c.Source})", $"{DateTime.Now:HH:mm:ss} cty.dat: {c.EntityCount} entidades, {c.Version} ({c.Source})", $"{DateTime.Now:HH:mm:ss} cty.dat : {c.EntityCount} entités, {c.Version} ({c.Source})", $"{DateTime.Now:HH:mm:ss} cty.dat: {c.EntityCount} территорий, {c.Version} ({c.Source})", $"{DateTime.Now:HH:mm:ss} cty.dat: {c.EntityCount} Gebiete, {c.Version} ({c.Source})"));
            }
            catch (Exception ex) { LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} cty.dat non letto: {ex.Message}", $"{DateTime.Now:HH:mm:ss} cty.dat not read: {ex.Message}", $"{DateTime.Now:HH:mm:ss} cty.dat no leído: {ex.Message}", $"{DateTime.Now:HH:mm:ss} cty.dat non lu : {ex.Message}", $"{DateTime.Now:HH:mm:ss} cty.dat не прочитан: {ex.Message}", $"{DateTime.Now:HH:mm:ss} cty.dat nicht gelesen: {ex.Message}")); }
        });

        private readonly object _callsLock = new();
        private System.Threading.Timer? _lotwTimer;
        private DateTime _lotwRead;   // la data del file già letto
        private HashSet<string>? _lotw;

        /// <summary>
        /// Aggiunge al database i nominativi di LoTW (con <see cref="_callsLock"/> preso): il file che c'è si usa subito, poi se ha
        /// più di una settimana se ne chiede uno nuovo; se la rete manca resta quello vecchio e si riprova dopo 6 ore.
        /// </summary>
        private void ApplyLotw(bool download)
        {
            var db = Calls;
            if (db == null) return;
            if (!Settings.LotwUsers) { if (db.OtherCount > 0) Calls = db.WithOthers(null); return; }
            string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), HfSunSdr.Brand.DocsFolder);
            string file = System.IO.Path.Combine(dir, Morse.LotwUsers.FileName);
            void Use()
            {
                var t = System.IO.File.Exists(file) ? System.IO.File.GetLastWriteTimeUtc(file) : default;
                if (_lotw == null || t != _lotwRead) { _lotw = Morse.LotwUsers.Load(file); _lotwRead = t; }
                if (_lotw != null && Calls is { } d) Calls = d.WithOthers(_lotw);
            }
            try
            {
                Use();
                if (!download || !Morse.LotwUsers.IsOld(file)) return;
                System.IO.Directory.CreateDirectory(dir);
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(120) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd(HfSunSdr.Brand.Name + "/" + (typeof(Engine).Assembly.GetName().Version?.ToString(3) ?? "0"));
                if (Morse.LotwUsers.UpdateAsync(http, file).GetAwaiter().GetResult()) { _lotw = null; Use(); }
                LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} Elenco LoTW aggiornato: {_lotw?.Count ?? 0} nominativi", $"{DateTime.Now:HH:mm:ss} LoTW list up to date: {_lotw?.Count ?? 0} callsigns"));
            }
            catch (Exception ex)
            {
                LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} Elenco LoTW non scaricato: {ex.Message} (riprovo fra 6 ore)", $"{DateTime.Now:HH:mm:ss} LoTW list not downloaded: {ex.Message} (retrying in 6 hours)"));
            }
            finally
            {
                _lotwTimer ??= new System.Threading.Timer(_ => { lock (_callsLock) ApplyLotw(download: true); }, null, TimeSpan.FromHours(6), TimeSpan.FromHours(6));
            }
        }

        public void LoadCalls()
        {
            string path = Settings.ScpPath;
            System.Threading.Tasks.Task.Run(() =>
            {
                lock (_callsLock)
                try
                {
                    var db = Morse.CallDatabase.Find(path);
                    if (db == null && string.IsNullOrWhiteSpace(path)) db = DownloadScp();
                    Calls = db;
                    ApplyLotw(download: true);
                    LogLines.Enqueue(db != null
                        ? Lang.T($"{DateTime.Now:HH:mm:ss} Database nominativi: {db.Count} da {System.IO.Path.GetFileName(db.Path)}{(Calls is { OtherCount: > 0 } o1 ? $" + {o1.OtherCount} da LoTW" : "")}", $"{DateTime.Now:HH:mm:ss} Callsign database: {db.Count} from {System.IO.Path.GetFileName(db.Path)}{(Calls is { OtherCount: > 0 } o2 ? $" + {o2.OtherCount} from LoTW" : "")}", $"{DateTime.Now:HH:mm:ss} Base de datos de indicativos: {db.Count} de {System.IO.Path.GetFileName(db.Path)}", $"{DateTime.Now:HH:mm:ss} Base d'indicatifs : {db.Count} depuis {System.IO.Path.GetFileName(db.Path)}", $"{DateTime.Now:HH:mm:ss} База позывных: {db.Count} из {System.IO.Path.GetFileName(db.Path)}", $"{DateTime.Now:HH:mm:ss} Rufzeichen-Datenbank: {db.Count} aus {System.IO.Path.GetFileName(db.Path)}")
                        : Lang.T($"{DateTime.Now:HH:mm:ss} Nessun database nominativi (SCP.DB o MASTER.SCP)", $"{DateTime.Now:HH:mm:ss} No callsign database (SCP.DB or MASTER.SCP)", $"{DateTime.Now:HH:mm:ss} Sin base de datos de indicativos (SCP.DB o MASTER.SCP)", $"{DateTime.Now:HH:mm:ss} Pas de base d'indicatifs (SCP.DB ou MASTER.SCP)", $"{DateTime.Now:HH:mm:ss} Нет базы позывных (SCP.DB или MASTER.SCP)", $"{DateTime.Now:HH:mm:ss} Keine Rufzeichen-Datenbank (SCP.DB oder MASTER.SCP)"));
                }
                catch (Exception ex) { LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} Database nominativi non letto: {ex.Message}", $"{DateTime.Now:HH:mm:ss} Callsign database not read: {ex.Message}", $"{DateTime.Now:HH:mm:ss} Base de datos de indicativos no leída: {ex.Message}", $"{DateTime.Now:HH:mm:ss} Base d'indicatifs non lue : {ex.Message}", $"{DateTime.Now:HH:mm:ss} База позывных не прочитана: {ex.Message}", $"{DateTime.Now:HH:mm:ss} Rufzeichen-Datenbank nicht gelesen: {ex.Message}")); }
            });
        }
        /// <summary>
        /// Nessun database nominativi: si scarica MASTER.SCP da supercheckpartial.com (gratuito, aggiornato ogni
        /// settimana) in Documenti/SunKey, dove SunKey lo trova anche le volte successive.
        /// </summary>
        private Morse.CallDatabase? DownloadScp()
        {
            try
            {
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), HfSunSdr.Brand.DocsFolder);
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, "MASTER.SCP");
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                http.DefaultRequestHeaders.UserAgent.ParseAdd(HfSunSdr.Brand.Name + "/" + (typeof(Engine).Assembly.GetName().Version?.ToString(3) ?? "0"));
                byte[] data = http.GetByteArrayAsync("https://www.supercheckpartial.com/MASTER.SCP").GetAwaiter().GetResult();
                if (data.Length < 10000) return null;
                System.IO.File.WriteAllBytes(file + ".tmp", data);
                System.IO.File.Move(file + ".tmp", file, true);
                LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} Scaricato MASTER.SCP in {dir}", $"{DateTime.Now:HH:mm:ss} Downloaded MASTER.SCP to {dir}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP descargado en {dir}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP téléchargé dans {dir}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP загружен в {dir}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP heruntergeladen nach {dir}"));
                return Morse.CallDatabase.Load(file);
            }
            catch (Exception ex)
            {
                LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} MASTER.SCP non scaricato: {ex.Message}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP not downloaded: {ex.Message}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP no descargado: {ex.Message}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP non téléchargé : {ex.Message}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP не загружен: {ex.Message}", $"{DateTime.Now:HH:mm:ss} MASTER.SCP nicht heruntergeladen: {ex.Message}"));
                return null;
            }
        }

        public string? ModelError { get; }
        /// <summary>Il testo viene da DeepCW (modello caricato e acceso).</summary>
        public bool DeepActive => Receiver.Deep != null && Receiver.UseDeep;

        /// <summary>
        /// Il nominativo di un segnale dello skimmer. Nuovo motore: riletto dal Core sulle probabilità di DeepCW con il database
        /// (strade 1 e 2); altrimenti, e per i segnali senza DeepCW, dal testo.
        /// </summary>
        public string? CallOf(SkimmerChannel c, string text) => CallInfo(c, text).Call;

        // ultimo risultato per segnale: elenco, giornale, cascata e spot chiedono lo stesso nominativo più volte al secondo
        private sealed record CallMemo(string Text, string? Read, Morse.CallDatabase? Db, string Own, string? Call, bool Confirmed);
        private readonly ConcurrentDictionary<int, CallMemo> _callMemo = new();

        /// <summary>
        /// Il nominativo di un segnale dello skimmer e se il testo lo conferma (<see cref="Morse.StationCalls.IsConfirmed"/>):
        /// uno non confermato si mostra con «?» e non va negli spot. Si ricalcola solo quando il testo cambia.
        /// </summary>
        public (string? Call, bool Confirmed) CallInfo(SkimmerChannel c, string text)
        {
            if (LockedCall(c.FrequencyHz, follow: true) is { } locked) return (locked, true);   // «Block»: l'ha scelto l'operatore
            text = text.Trim();
            var db = Calls;
            string own = Settings.MyCall ?? "";
            // DeepCW ha la sua memoria (per versione del flusso): può cambiare lettura anche a testo uguale
            string? read = HfSunSdr.Brand.NewEngine && c.DeepStream is { } d ? Morse.CallReader.Read(d, db)?.Call : null;
            if (_callMemo.TryGetValue(c.Id, out var m) && m.Text == text && m.Read == read && ReferenceEquals(m.Db, db) && m.Own == own) return (m.Call, m.Confirmed);
            bool deep = HfSunSdr.Brand.NewEngine && c.DeepStream != null;
            string? call = StationCall(c.Id, text, deep ? read : Morse.Callsign.Find(text, db));
            bool sure = call != null && _stationCalls.IsConfirmed(c.Id, text, call);
            if (_callMemo.Count > 2000) _callMemo.Clear();
            _callMemo[c.Id] = new CallMemo(text, read, db, own, call, sure);
            return (call, sure);
        }

        /// <summary>Chi trasmette su ogni segnale dello skimmer (chi fa run, non i corrispondenti).</summary>
        private readonly Morse.StationCalls _stationCalls;

        /// <summary>Nominativi bloccati dall'operatore (menu della riga dello skimmer), per frequenza.</summary>
        private readonly List<(long Hz, string Call)> _locks = new();
        /// <summary>Un nominativo bloccato vale per il segnale entro tanti Hz (lo segue se si sposta un poco).</summary>
        public const int LockHz = 60;

        /// <summary>Il nominativo bloccato vicino a <paramref name="hz"/>, o null; <paramref name="follow"/>: il blocco si sposta con il segnale.</summary>
        public string? LockedCall(long hz, bool follow = false)
        {
            lock (_locks)
            {
                int best = -1; long bd = LockHz + 1;
                for (int i = 0; i < _locks.Count; i++) { long d = Math.Abs(_locks[i].Hz - hz); if (d < bd) { bd = d; best = i; } }
                if (best < 0) return null;
                if (follow) _locks[best] = (hz, _locks[best].Call);
                return _locks[best].Call;
            }
        }

        /// <summary>Blocca <paramref name="call"/> sul segnale a <paramref name="hz"/> (sostituisce un blocco vicino).</summary>
        public void LockCall(long hz, string call)
        {
            lock (_locks) { _locks.RemoveAll(l => Math.Abs(l.Hz - hz) <= LockHz); _locks.Add((hz, call.Trim().ToUpperInvariant())); }
        }

        public void UnlockCall(long hz)
        {
            lock (_locks) _locks.RemoveAll(l => Math.Abs(l.Hz - hz) <= LockHz);
        }

        /// <summary>I nominativi nel testo di un segnale, prima chi fa run (per il menu «Block»).</summary>
        public List<string> CandidateCalls(string text) =>
            _stationCalls.Scores(text).OrderByDescending(kv => kv.Value.Score).ThenByDescending(kv => kv.Value.Count).Select(kv => kv.Key).ToList();

        /// <summary>Il nominativo di chi trasmette sul segnale <paramref name="id"/>: vedi <see cref="Morse.StationCalls"/>.</summary>
        public string? StationCall(int id, string text, string? read) => _stationCalls.Pick(id, text, read);

        /// <summary>Colonna di DeepCW da cui legge il nominativo della finestra di decodifica (si sposta quando lo schermo si pulisce).</summary>
        public int MainFromFrame;

        /// <summary>Il nominativo nella finestra di decodifica: nuovo motore dal Core, altrimenti dal testo recente.</summary>
        public string? MainCall(string recentText)
        {
            if (HfSunSdr.Brand.NewEngine && DeepActive) return Morse.CallReader.Read(Receiver.Deep!, Calls, MainFromFrame)?.Call;
            return Morse.Callsign.Find(recentText, Calls);
        }
        public bool SkimmerOn { get; private set; }
        /// <summary>Rapporti 599 decodificati dallo skimmer: frequenza e nominativo del canale.</summary>
        public readonly ConcurrentQueue<(long hz, string call)> Reports = new();
        /// <summary>Ultima riga dello spettro dello skimmer (dB, da -Fs/2 a +Fs/2).</summary>
        public volatile float[]? LastSkimmerRow;
        public Spots.SpotServer? SpotServer { get; private set; }
        public Spots.ClusterClient? Cluster { get; private set; }

        /// <summary>Collegamento al DX cluster (server cluster di Log4OM o un altro), se acceso.</summary>
        public void StartCluster()
        {
            Cluster?.Dispose();
            Cluster = null;
            if (!Settings.ClusterOn || string.IsNullOrWhiteSpace(Settings.ClusterHost)) return;
            var c = new Spots.ClusterClient(Settings.ClusterHost.Trim(), Settings.ClusterPort, Settings.MyCall);
            c.Start();
            Cluster = c;
        }

        public void StartSpotServer()
        {
            SpotServer?.Dispose();
            SpotServer = null;
            if (!Settings.SpotServerOn) return;
            try
            {
                var srv = new Spots.SpotServer(Settings.SpotServerPort, Settings.MyCall, Settings.SpotServerLan);
                srv.Start();
                SpotServer = srv;
                if (Settings.SpotServerLan) LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} Porta spot {Settings.SpotServerPort} aperta anche agli altri PC della rete", $"{DateTime.Now:HH:mm:ss} Spot port {Settings.SpotServerPort} also open to the other PCs on the network", $"{DateTime.Now:HH:mm:ss} Puerto de spots {Settings.SpotServerPort} abierto también a los otros PC de la red", $"{DateTime.Now:HH:mm:ss} Port de spots {Settings.SpotServerPort} ouvert aussi aux autres PC du réseau", $"{DateTime.Now:HH:mm:ss} Порт спотов {Settings.SpotServerPort} открыт и для других ПК в сети", $"{DateTime.Now:HH:mm:ss} Spot-Port {Settings.SpotServerPort} auch für die anderen PCs im Netzwerk offen"));
                LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} Spot per i programmi di log su telnet://localhost:{Settings.SpotServerPort}", $"{DateTime.Now:HH:mm:ss} Spots for logging programs on telnet://localhost:{Settings.SpotServerPort}", $"{DateTime.Now:HH:mm:ss} Spots para los programas de log en telnet://localhost:{Settings.SpotServerPort}", $"{DateTime.Now:HH:mm:ss} Spots pour les logiciels de log sur telnet://localhost:{Settings.SpotServerPort}", $"{DateTime.Now:HH:mm:ss} Споты для программ-журналов на telnet://localhost:{Settings.SpotServerPort}", $"{DateTime.Now:HH:mm:ss} Spots für Logprogramme auf telnet://localhost:{Settings.SpotServerPort}"));
            }
            catch (Exception ex) { LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} Server degli spot non avviato: {ex.Message}", $"{DateTime.Now:HH:mm:ss} Spot server not started: {ex.Message}", $"{DateTime.Now:HH:mm:ss} Servidor de spots no iniciado: {ex.Message}", $"{DateTime.Now:HH:mm:ss} Serveur de spots non démarré : {ex.Message}", $"{DateTime.Now:HH:mm:ss} Сервер спотов не запущен: {ex.Message}", $"{DateTime.Now:HH:mm:ss} Spot-Server nicht gestartet: {ex.Message}")); }
        }
        public volatile bool TxQueueEmpty = true;

        public Engine(AppSettings s)
        {
            Settings = s;
            _stationCalls = new Morse.StationCalls(() => Calls, () => Settings.MyCall);
            // sospensione del PC: l'SDRplay si chiude prima (se no il servizio della API cade) e si riapre al risveglio
            if (!PowerEvents.Start() && OperatingSystem.IsWindows() && !_powerNoted)
            {
                // senza questi avvisi l'SDRplay non si chiude prima della sospensione (e il suo servizio può cadere)
                _powerNoted = true;
                string m = Lang.T("Avvisi di sospensione di Windows non disponibili: l'SDR non si chiuderà prima della sospensione",
                                  "Windows sleep notifications not available: the SDR will not be closed before sleep");
                LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
            }
            PowerEvents.Suspending += OnSuspending;
            PowerEvents.Resumed += OnResumed;
            DeepCwStream.DefaultGuardSeconds = Math.Clamp(s.DeepCwDelaySeconds, 0.5, 3);
            DeepCwStream.DefaultBlanker = HfSunSdr.Brand.NewEngine;
            HfSunSdr.Brand.Flex = s.IsFlex;
            HfSunSdr.Brand.Icom = s.IsIcom;
            HfSunSdr.Brand.Yaesu = s.IsYaesu;
            try { Model = DeepCwModel.TryLoad(); if (Model == null) ModelError = Lang.T("modello DeepCW non trovato", "DeepCW model not found", "Modelo DeepCW no encontrado", "Modèle DeepCW introuvable", "Модель DeepCW не найдена", "DeepCW-Modell nicht gefunden"); }
            catch (Exception ex) { ModelError = ex.Message; }
            Receiver = new CwReceiver(s.PitchHz, s.FilterHz, Model) { AutoTrack = s.AutoTrack, UseDeep = s.UseDeep };
            Receiver.Decoder.ThresholdFactor = s.Threshold;
            Receiver.Decoder.FixedWpm = s.FixedRxWpm;
            Receiver.Decoder.Text += t => { if (!DeepActive && ListenId == 0) RxText.Enqueue(t); };
            if (Receiver.Deep is { } deep)
            {
                deep.Text += t => { if (DeepActive && ListenId == 0) RxText.Enqueue(t); };
                deep.CharsDecoded += l => { if (ListenId == 0) DeepChars.Enqueue(l); };
                deep.PendingChanged += (t, l) => { if (DeepActive && ListenId == 0) Pending = (t, l); };
            }
            Receiver.SpectrumRow += (r, t) => { if (Rows.Count < 128) Rows.Enqueue(((float[])r.Clone(), t)); };
            if (ModelError != null) LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} DeepCW non disponibile ({ModelError}): uso il decodificatore classico", $"{DateTime.Now:HH:mm:ss} DeepCW not available ({ModelError}): using the classic decoder", $"{DateTime.Now:HH:mm:ss} DeepCW no disponible ({ModelError}): uso el decodificador clásico", $"{DateTime.Now:HH:mm:ss} DeepCW non disponible ({ModelError}) : j'utilise le décodeur classique", $"{DateTime.Now:HH:mm:ss} DeepCW недоступен ({ModelError}): использую классический декодер", $"{DateTime.Now:HH:mm:ss} DeepCW nicht verfügbar ({ModelError}): nutze den klassischen Decoder"));
        }

        /// <summary>
        /// Registro del collegamento con la radio in Documenti › CWKey › cwkey-log.txt (si riparte da capo oltre 1 MB):
        /// è il file da mandare quando qualcosa non va.
        /// </summary>
        public static string LogFolder => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), HfSunSdr.Brand.DocsFolder);
        /// <summary>
        /// Un registro per ogni avvio, col nominativo, la radio e data e ora nel nome (per esempio
        /// cwkey-log_IZ0JNY_Icom_2026-12-04_1422.txt), così chi lo riceve capisce di chi è. Si tengono gli ultimi 10.
        /// </summary>
        public static string LogPath => _logPath ??= NewLogPath();
        private static string? _logPath;

        private static string NewLogPath()
        {
            string call = "", radio = "";
            try
            {
                string f = System.IO.Path.Combine(HfSunSdr.Settings.AppSettings.Folder, "settings.json");
                if (System.IO.File.Exists(f))
                {
                    using var doc = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(f));
                    if (doc.RootElement.TryGetProperty("MyCall", out var c) && c.ValueKind == System.Text.Json.JsonValueKind.String) call = c.GetString() ?? "";
                    if (doc.RootElement.TryGetProperty("Radio", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.String) radio = r.GetString() ?? "";
                }
            }
            catch { }
            return System.IO.Path.Combine(LogFolder, LogFileName(call, radio, DateTime.Now));
        }

        /// <summary>Nome del registro: cwkey-log_NOMINATIVO_RADIO_AAAA-MM-GG_HHMM.txt</summary>
        public static string LogFileName(string call, string radio, DateTime when)
        {
            string c = new string((call ?? "").Trim().ToUpperInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-').ToArray()).Trim('-');
            if (c.Length == 0) c = "NOCALL";
            string r = (radio ?? "").Trim().ToLowerInvariant() switch { "mb1" => "MB1", "flex" => "Flex", "icom" => "Icom", "yaesu" => "FTDX10", _ => "SunSDR" };
            if (HfSunSdr.Settings.AppSettings.Session.Length > 0) r += "_" + HfSunSdr.Settings.AppSettings.Session;   // più copie di CWKey: un registro per sessione
            return $"{HfSunSdr.Brand.Name.ToLowerInvariant()}-log_{c}_{r}_{when:yyyy-MM-dd_HHmm}.txt";
        }

        /// <summary>Tiene solo gli ultimi registri (per data di modifica).</summary>
        private static void PruneLogs(string dir, string current)
        {
            try
            {
                var old = new System.IO.DirectoryInfo(dir).GetFiles(HfSunSdr.Brand.Name.ToLowerInvariant() + "-log_*.txt")
                    .Where(x => !string.Equals(x.FullName, current, StringComparison.OrdinalIgnoreCase))
                    .OrderByDescending(x => x.LastWriteTimeUtc).Skip(9);
                foreach (var x in old) { try { x.Delete(); } catch { } }
            }
            catch { }
        }
        private static bool _pruned;

        public static void LogToFile(string line)
        {
            try
            {
                string dir = LogFolder;
                System.IO.Directory.CreateDirectory(dir);
                string f = LogPath;
                lock (LogLock)
                {
                    if (!_pruned) { _pruned = true; PruneLogs(dir, f); }
                    if (System.IO.File.Exists(f) && new System.IO.FileInfo(f).Length > 1_000_000) System.IO.File.Delete(f);
                    string text = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}";
                    // il file appena creato può essere tenuto un attimo dall'antivirus o dall'indicizzatore: si riprova
                    // qualche volta invece di perdere la riga senza dirlo
                    for (int attempt = 0; ; attempt++)
                    {
                        try { System.IO.File.AppendAllText(f, text); break; }
                        catch (System.IO.IOException) when (attempt < 10) { System.Threading.Thread.Sleep(30); }
                    }
                }
            }
            catch { }
        }
        private static readonly object LogLock = new();

        /// <summary>Versione, sistema e radio scelta: la prima riga del registro e del rapporto.</summary>
        public static string SystemLine(Settings.AppSettings? s = null)
        {
            string ver = typeof(Engine).Assembly.GetName().Version?.ToString(3) ?? "?";
            string radio = s == null ? "" : s.IsYaesu ? $" · Yaesu FTDX10 CAT {(s.YaesuCatVia is 1 or 2 ? $"OmniRig Rig{s.YaesuCatVia}" : $"{s.YaesuCatPort} {s.YaesuBaud}")}{(s.IqFromSdrPlay ? " · SDRplay" : s.IqFromHpsdr ? $" · HPSDR {(string.IsNullOrWhiteSpace(s.HpsdrHost) ? "auto" : s.HpsdrHost)}" : "")}" : s.IsIcom ? $" · Icom USB {(string.IsNullOrWhiteSpace(s.IcomPort) ? "auto" : s.IcomPort)}" : s.IsFlex ? $" · Flex {(string.IsNullOrWhiteSpace(s.FlexHost) ? "auto" : s.FlexHost)}" : $" · SunSDR TCI {s.TciHost}:{s.TciPort}";
            return $"{HfSunSdr.Brand.Name} {ver} · {System.Runtime.InteropServices.RuntimeInformation.OSDescription} · {System.Runtime.InteropServices.RuntimeInformation.OSArchitecture} · .NET {Environment.Version}{radio}";
        }

        /// <summary>Rapporto da incollare in un messaggio allo sviluppatore: versione, sistema e ultime righe del registro.</summary>
        public static string Report(Settings.AppSettings s, int lines = 80)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(SystemLine(s));
            sb.AppendLine($"{DateTime.Now:yyyy-MM-dd HH:mm:ss} · {Lang.T("registro", "log", "log", "journal", "журнал", "Protokoll")}: {LogPath}");
            sb.AppendLine("----");
            try
            {
                if (System.IO.File.Exists(LogPath))
                {
                    string[] all;
                    lock (LogLock) all = System.IO.File.ReadAllLines(LogPath);
                    foreach (var l in all.Skip(Math.Max(0, all.Length - lines))) sb.AppendLine(l);
                }
            }
            catch (Exception ex) { sb.AppendLine(ex.Message); }
            return sb.ToString();
        }

        /// <summary>Chiude il collegamento con la radio senza chiudere il programma (tasto Scollega).</summary>
        public void Disconnect()
        {
            var t = Tci;
            Tci = null;
            Skimmer = null;
            t?.Dispose();
            StopIqOut();
            LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} Radio scollegata", $"{DateTime.Now:HH:mm:ss} Radio disconnected", $"{DateTime.Now:HH:mm:ss} Radio desconectada", $"{DateTime.Now:HH:mm:ss} Radio déconnectée", $"{DateTime.Now:HH:mm:ss} Трансивер отключён", $"{DateTime.Now:HH:mm:ss} Funkgerät getrennt"));
        }

        public void Connect()
        {
            Tci?.Dispose();
            HfSunSdr.Brand.Flex = Settings.IsFlex;
            HfSunSdr.Brand.Icom = Settings.IsIcom;
            HfSunSdr.Brand.Yaesu = Settings.IsYaesu;
            string audioName = Settings.YaesuAudio;
            SoundCard.OutputPauser = WithOutputPaused;
            IRadio t = Settings.IsYaesu
                ? (Settings.YaesuCatVia is 1 or 2
                    ? HfSunSdr.Yaesu.YaesuClient.ViaOmniRig(Settings.YaesuCatVia, Settings.YaesuKeyPort, Settings.YaesuKeyRts, () => SoundCard.Open(audioName), (HfSunSdr.Yaesu.PttMode)Math.Clamp(Settings.YaesuPtt, 0, 3))
                    : new HfSunSdr.Yaesu.YaesuClient(Settings.YaesuCatPort, Settings.YaesuBaud, Settings.YaesuKeyPort, Settings.YaesuKeyRts, () => SoundCard.Open(audioName), (HfSunSdr.Yaesu.PttMode)Math.Clamp(Settings.YaesuPtt, 0, 3)))
                : Settings.IsIcom
                ? new IcomClient(Settings.IcomPort) { IqWanted = SkimmerOn ? Settings.IqRate : 0 }
                : Settings.IsFlex
                ? new HfSunSdr.Flex.FlexClient(Settings.FlexHost, Settings.FlexPort, Settings.FlexSlice, Settings.DaxChannel) { IqWanted = SkimmerOn ? Settings.IqRate : 0 }
                : new TciClient(Settings.TciHost, Settings.TciPort, Settings.Receiver) { AudioWanted = true, IqWanted = SkimmerOn ? Settings.IqRate : 0 };
            if (t is HfSunSdr.Yaesu.YaesuClient yc)
            {
                yc.KeyerMemory = Settings.YaesuKeyerMemory;
                yc.SetCenterMode(Settings.IqCenterMode, Settings.IqFixedCenterHz);
                string iqName = Settings.YaesuIqDevice;
                if (Settings.IqFromSdrPlay)
                {
                    yc.UseSdr(rate =>
                    {
                        // le impostazioni di adesso (possono essere cambiate dopo il collegamento)
                        var rsp = new HfSunSdr.Sdr.RspIqSource(rate, 14_040_000, RspOptionsNow());
                        _rsp = rsp;
                        rsp.Log += l => { LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {l}"); LogToFile(l); };
                        if (rsp.StartedService)
                        {
                            string m = Lang.T("SDRplay API Service era fermo: avviato da CWKey", "SDRplay API Service was stopped: started by CWKey");
                            LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
                        }
                        // i parametri veri si scrivono dopo l'avvio (prima ci sono ancora quelli di serie della API)
                        rsp.Started += (summary, detail) => { LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {summary}"); LogToFile(summary); LogToFile(detail); };
                        return rsp;
                    }, 0, 0);
                }
                else if (Settings.IqFromHpsdr)
                {
                    string host = Settings.HpsdrHost;
                    // TRX-duo / Red Pitaya in rete: accordato dal programma come l'SDRplay; la correzione in Hz vale qui
                    yc.UseSdr(rate =>
                    {
                        var h = new HfSunSdr.Sdr.HpsdrIqSource(rate, host) { PreferredProtocol = Settings.HpsdrProtocol };
                        h.Log += l => { LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {l}"); LogToFile(l); };
                        _hpsdr = h;
                        return h;
                    }, 0, Settings.YaesuSdrCalHz);
                }
                else if (Settings.IqFromWav)
                {
                    string wav = Settings.YaesuIqWav;
                    long fallback = Settings.YaesuSdrCenterHz;
                    yc.UseSdr(_ =>
                    {
                        if (!System.IO.File.Exists(wav)) throw new System.IO.FileNotFoundException(Lang.T($"registrazione IQ non trovata: {wav}", $"IQ recording not found: {wav}"));
                        long c = HfSunSdr.Sdr.WavIqReader.CenterOf(wav) ?? fallback;
                        if (c <= 0) throw new InvalidOperationException(Lang.T("la registrazione IQ non dice il centro: scrivilo in ⚙ › Radio", "the IQ recording has no centre: enter it in ⚙ › Radio"));
                        var src = new HfSunSdr.Sdr.WavIqSource(wav, c) { Loop = true };
                        if (src.SampleRate < Skimmer.MinSampleRate) throw new InvalidOperationException(Lang.T($"la registrazione IQ è a {src.SampleRate} Hz: per lo skimmer serve almeno {Skimmer.MinSampleRate / 1000} kHz", $"the IQ recording is at {src.SampleRate} Hz: the skimmer needs at least {Skimmer.MinSampleRate / 1000} kHz"));
                        src.Log += l => { LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {l}"); LogToFile(l); };
                        _wav = src;
                        return src;
                    }, 0, 0);
                }
                else if (!string.IsNullOrWhiteSpace(iqName)) yc.UseSdr(rate => SoundCard.OpenIq(iqName, rate), Settings.YaesuSdrCenterHz, Settings.YaesuSdrCalHz);
                if (SkimmerOn) _ = yc.StartIqAsync(Settings.IqRate);
            }
            t.Log += l => { LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {l}"); LogToFile(l); };
            if (t is HfSunSdr.Flex.FlexClient fc) fc.Trace += LogToFile;
            if (t is IcomClient ic) ic.Trace += LogToFile;
            // l'audio della radio va al decodificatore solo se non lo sta ascoltando l'SDR (DecodeFromSdr con IQ che arriva)
            t.RxAudio += (x, n, r) => { if (!SdrDecoding) lock (_rxLock) { Receiver.ExternalSpectrum = false; Receiver.Process(x, n, r); } };
            t.IqData += OnIq;
            t.CwMonitor += c => TxEcho.Enqueue(c);
            t.CwQueueEmpty += () => TxQueueEmpty = true;
            Tci = t;
            t.Start();
        }

        private volatile HfSunSdr.Sdr.HpsdrIqSource? _hpsdr;
        /// <summary>Il ricevitore HPSDR (TRX-duo) che manda l'IQ adesso (null se nessuno).</summary>
        public HfSunSdr.Sdr.HpsdrIqSource? Hpsdr
        {
            get { var h = _hpsdr; return h != null && Tci is HfSunSdr.Yaesu.YaesuClient yc && yc.IqName == h.Name ? h : null; }
        }

        private volatile HfSunSdr.Sdr.WavIqSource? _wav;
        /// <summary>La registrazione IQ che si sta riproducendo al posto dell'SDR (null se nessuna).</summary>
        public HfSunSdr.Sdr.WavIqSource? WavPlayback
        {
            get { var w = _wav; return w != null && Tci is HfSunSdr.Yaesu.YaesuClient yc && yc.IqName == w.Name ? w : null; }
        }

        private volatile HfSunSdr.Sdr.RspIqSource? _rsp;
        /// <summary>Il ricevitore SDRplay che manda l'IQ adesso (null se nessuno).</summary>
        public HfSunSdr.Sdr.RspIqSource? Rsp
        {
            get { var r = _rsp; return r != null && HfSunSdr.Sdr.RspIqSource.AnyRunning && Tci is HfSunSdr.Yaesu.YaesuClient yc && yc.IqName == r.Name ? r : null; }
        }

        /// <summary>LNA automatico: tacche aggiunte a quella scelta a mano quando il ricevitore va in sovraccarico.</summary>
        public HfSunSdr.Sdr.AutoLna AutoLna { get; } = new();

        /// <summary>LNA che il ricevitore usa adesso: quello scelto a mano per la banda più le tacche automatiche.</summary>
        public int EffectiveLna => Math.Clamp(Settings.RspLna + (Settings.RspAutoLna ? AutoLna.Extra : 0), 0, 9);

        /// <summary>
        /// Ogni 200 ms dall'interfaccia: l'LNA automatico guarda i sovraccarichi e, se serve, cambia l'LNA del
        /// ricevitore che lavora.
        /// </summary>
        public void TickAutoLna()
        {
            var rsp = Rsp;
            if (rsp == null || !Settings.RspAutoLna) return;
            int before = EffectiveLna;
            if (!AutoLna.Update(DateTime.UtcNow, HfSunSdr.Sdr.RspIqSource.OverloadCount, HfSunSdr.Sdr.RspIqSource.Overloaded, Settings.RspLna, rsp.MaxLna)) return;
            int after = EffectiveLna;
            if (after == before) return;
            string m = after > before
                ? Lang.T($"SDRplay: sovraccarico frequente, LNA automatico {before} → {after}", $"SDRplay: frequent overload, auto LNA {before} → {after}")
                : Lang.T($"SDRplay: nessun sovraccarico da 5 min, LNA automatico {before} → {after}", $"SDRplay: no overload for 5 min, auto LNA {before} → {after}");
            LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
            ApplyRspOptions();
        }

        private HfSunSdr.Sdr.RspOptions RspOptionsNow() => new()
        {
            Lna = EffectiveLna, GainReductionDb = Settings.RspGainReduction, Agc = Settings.RspAgc, Ppm = Settings.RspPpm, BroadcastNotch = Settings.RspNotch,
        };

        /// <summary>
        /// LNA, guadagno, AGC, ppm o notch dell'SDRplay cambiati: si applicano al ricevitore aperto senza scollegare
        /// la radio. Se nessun ricevitore è aperto valgono alla prossima apertura.
        /// </summary>
        public void ApplyRspOptions()
        {
            var rsp = _rsp;
            if (rsp == null || Tci is not HfSunSdr.Yaesu.YaesuClient yc || yc.IqName != rsp.Name) return;
            try
            {
                string summary = rsp.ApplyOptions(RspOptionsNow());
                if (summary.Length == 0) return;
                LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {summary}"); LogToFile(summary);
            }
            catch (Exception ex)
            {
                string m = ex.Message;
                LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
            }
        }

        // ================================================================ registrazione dell'IQ (● REC dello skimmer)

        private volatile bool _recWanted;
        private HfSunSdr.Sdr.IqRecorder? _rec;
        private long _recCheckTicks;
        /// <summary>Cartella delle registrazioni IQ: Documenti › CWKey › IQ.</summary>
        public static string IqFolder => System.IO.Path.Combine(LogFolder, "IQ");
        /// <summary>Spazio libero minimo per cominciare (1 GB) e sotto il quale ci si ferma (0,5 GB).</summary>
        private const long RecStartBytes = 1L << 30, RecStopBytes = 1L << 29;
        /// <summary>Si sta registrando (o si aspetta il primo IQ per cominciare).</summary>
        public bool IqRecording => _recWanted;
        /// <summary>La registrazione in corso (file, durata, dimensione), se il primo IQ è arrivato.</summary>
        public HfSunSdr.Sdr.IqRecorder? IqRecorder => Volatile.Read(ref _rec);

        private static long FreeBytes(string dir)
        {
            try { return new System.IO.DriveInfo(System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(dir))!).AvailableFreeSpace; }
            catch { return long.MaxValue; }
        }

        /// <summary>Comincia a registrare l'IQ che entra nello skimmer; null se va bene, altrimenti il motivo.</summary>
        public string? StartIqRecording()
        {
            try { System.IO.Directory.CreateDirectory(IqFolder); }
            catch (Exception ex) { return ex.Message; }
            long free = FreeBytes(IqFolder);
            if (free < RecStartBytes) return Lang.T($"meno di 1 GB libero sul disco ({free / 1e9:0.0} GB)", $"less than 1 GB free on the disk ({free / 1e9:0.0} GB)");
            _recWanted = true;
            return null;
        }

        /// <summary>Ferma la registrazione e chiude il file (in sottofondo).</summary>
        public void StopIqRecording(string? why = null)
        {
            _recWanted = false;
            var r = Interlocked.Exchange(ref _rec, null);
            if (r == null) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { r.Dispose(); } catch { }
                string m = Lang.T($"IQ registrato: {r.Path} ({r.Seconds:0} s, {r.Bytes / 1e6:0} MB)", $"IQ recorded: {r.Path} ({r.Seconds:0} s, {r.Bytes / 1e6:0} MB)")
                    + (r.Dropped > 0 ? Lang.T($", {r.Dropped} blocchi persi (disco lento)", $", {r.Dropped} blocks lost (slow disk)") : "")
                    + (why != null ? $" · {why}" : "");
                LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
            });
        }

        /// <summary>Scrive il blocco nella registrazione; un file nuovo quando cambia il centro (thread dell'IQ).</summary>
        private void RecordIq(float[] iq, int pairs, int rate, long center)
        {
            var r = Volatile.Read(ref _rec);
            if (r != null && r.Error is { } err) { StopIqRecording(err.Message); return; }
            if (r == null || r.CenterHz != center || r.SampleRate != rate)
            {
                HfSunSdr.Sdr.IqRecorder n;
                try { n = new HfSunSdr.Sdr.IqRecorder(System.IO.Path.Combine(IqFolder, HfSunSdr.Sdr.IqRecorder.FileName(DateTime.UtcNow, center, rate)), rate, center); }
                catch (Exception ex) { StopIqRecording(ex.Message); return; }
                if (Interlocked.CompareExchange(ref _rec, n, r) != r) { n.Dispose(); return; }
                string m = Lang.T($"Registro l'IQ in {n.Path}", $"Recording IQ to {n.Path}");
                LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
                if (r != null) System.Threading.Tasks.Task.Run(() => { try { r.Dispose(); } catch { } });
                r = n;
            }
            r.Write(iq, pairs);
            if (Environment.TickCount64 - _recCheckTicks > 5000)
            {
                _recCheckTicks = Environment.TickCount64;
                if (FreeBytes(IqFolder) < RecStopBytes) StopIqRecording(Lang.T("meno di 0,5 GB libero sul disco", "less than 0.5 GB free on the disk"));
            }
        }

        /// <summary>
        /// In trasmissione (e nei 300 ms dopo) l'SDR sul tap sente il proprio segnale: decodificatore e altoparlante tacciono.
        /// La radio dice «TX» solo alla lettura successiva, quindi conta anche quello che il programma sta trasmettendo.
        /// Una registrazione riprodotta non c'entra con la trasmissione.
        /// </summary>
        private bool TxMuted()
        {
            var t = Tci;
            if (t == null || WavPlayback != null) return false;
            long now = Environment.TickCount64;
            if (t.Trx || t is HfSunSdr.Yaesu.YaesuClient { Keying: true }) _decTxUntil = now + 300;
            return now < _decTxUntil;
        }

        private void OnIq(float[] iq, int pairs, int rate, long center)
        {
            _decMuted = TxMuted();
            _audioRing.Muted = _decMuted;
            FeedIqOut(iq, pairs, rate);
            if (_recWanted && WavPlayback == null) RecordIq(iq, pairs, rate, center);   // una riproduzione non si registra di nuovo
            // il suono qui, sul thread dell'IQ: non aspetta mai lo skimmer
            VfoOutsideIq = Tci is { Ready: true, FreqA: > 0 } vt && Math.Abs(vt.FreqA - center) > rate * 0.45;
            if (_sdrAudio is { } au && ListenHz > 0 && Math.Abs(ListenHz - center) < rate * 0.49)
            {
                if (au.InRate != rate) _sdrAudio = au = new SdrAudio(rate, _audioRing) { PitchHz = au.PitchHz };
                au.Tune(ListenHz, center, Settings.SkimmerMirror);
                au.WidthHz = Settings.SdrAudioWidth;
                // con NR il volume si applica dopo la rete (che vuole il livello dell'AGC), sul thread di NR
                // la rete si carica alla prima accensione: finché non è pronta si sente il suono senza NR
                bool nr = Settings.SdrAudioNr && NrReady();
                au.Volume = nr ? 1 : Settings.SdrAudioMute ? 0 : Math.Clamp(Settings.SdrAudioVolume, 0, 200) / 100.0;
                au.Sink = nr ? NrFeed : null;
                au.Agc = Settings.SdrAudioAgc;
                au.AgcDecaySeconds = Settings.SdrAudioAgcSeconds;
                au.PitchHz = SdrAudioPitch;
                au.Process(iq, pairs);
            }
            DecodeIq(iq, pairs, rate, center);
            if (!SkimmerOn) { _skFill = 0; return; }
            // l'RSP dà blocchi di poche decine di campioni; ogni blocco passa per tutti i canali DeepCW (in parallelo),
            // quindi si raccolgono in pezzi di ~20 ms, come fa lo skimmer RTTY (RttyDecoder): il costo fisso cala di 30 volte
            int chunk = Math.Max(64, rate / 50);
            if (_skFill > 0 && (center != _skFillCenter || rate != _skFillRate)) FlushSkimmer();
            if (_skPending.Length != 2 * chunk) { _skPending = new float[2 * chunk]; _skFill = 0; }
            _skFillCenter = center; _skFillRate = rate;
            int at = 0;
            while (at < pairs)
            {
                int n = Math.Min(pairs - at, chunk - _skFill);
                Array.Copy(iq, 2 * at, _skPending, 2 * _skFill, 2 * n);
                _skFill += n; at += n;
                if (_skFill == chunk) FlushSkimmer();
            }
        }

        // ---- uscita IQ su un cavo audio virtuale (⚙ › Connessione › SDR IQ OUT)
        private volatile IqSoundOut? _iqOut;
        private string _iqOutName = "", _iqOutError = "";
        private int _iqOutBusy;
        private long _iqOutRetry;

        /// <summary>
        /// Sul thread dell'IQ: scrive nella coda del cavo e basta. Aprire e chiudere la scheda può durare, quindi si fa a
        /// parte, quando la scelta in ⚙ o la frequenza dell'IQ è cambiata; se non riesce si riprova ogni 10 s.
        /// </summary>
        private void FeedIqOut(float[] iq, int pairs, int rate)
        {
            string want = Settings.IqOutDevice;
            var o = _iqOut;
            if (o == null ? want.Length == 0 : o.InRate == rate && _iqOutName == want) { o?.Write(iq, pairs, Settings.IqOutSwap); return; }
            if (o == null && want == _iqOutName && Environment.TickCount64 < Interlocked.Read(ref _iqOutRetry)) return;
            if (Interlocked.Exchange(ref _iqOutBusy, 1) != 0) return;
            System.Threading.Tasks.Task.Run(() =>
            {
                try { OpenIqOut(want, rate); } finally { Volatile.Write(ref _iqOutBusy, 0); }
            });
        }

        private void OpenIqOut(string want, int rate)
        {
            lock (_soundOutLock)
            {
                bool was = _iqOut != null;
                CloseIqOut();
                if (_iqOutName != want) _iqOutError = "";
                _iqOutName = want;
                Interlocked.Exchange(ref _iqOutRetry, Environment.TickCount64 + 10_000);
                if (want.Length == 0) { if (was) Note(Lang.T("Uscita IQ chiusa", "IQ output closed")); return; }
                if (_skStop || Tci == null) return;
                string err;
                try
                {
                    var o = IqSoundOut.Open(want, rate);
                    if (o != null)
                    {
                        _iqOut = o; _iqOutError = "";
                        Note(o.OutRate == rate
                            ? Lang.T($"Uscita IQ su «{o.Name}» a {rate / 1000} kHz", $"IQ output on \"{o.Name}\" at {rate / 1000} kHz")
                            : Lang.T($"Uscita IQ su «{o.Name}» a {o.OutRate / 1000} kHz: il cavo in Windows è impostato più basso dell'IQ ({rate / 1000} kHz), esce solo la parte centrale", $"IQ output on \"{o.Name}\" at {o.OutRate / 1000} kHz: the cable is set lower in Windows than the IQ ({rate / 1000} kHz), only the central part goes out"));
                        return;
                    }
                    err = Lang.T("cavo non trovato", "cable not found");
                }
                catch (Exception ex) { err = ex.Message; }
                if (err != _iqOutError) { _iqOutError = err; Note(Lang.T($"Uscita IQ su «{want}» non aperta: {err} (riprovo ogni 10 s)", $"IQ output on \"{want}\" not opened: {err} (retrying every 10 s)")); }
            }
        }

        /// <summary>Con <see cref="_soundOutLock"/> preso.</summary>
        private void CloseIqOut() { var o = _iqOut; _iqOut = null; o?.Dispose(); }

        /// <summary>L'IQ non arriva più (skimmer spento, radio scollegata): il cavo torna libero.</summary>
        private void StopIqOut() { lock (_soundOutLock) { CloseIqOut(); Interlocked.Exchange(ref _iqOutRetry, 0); } }

        private float[] _skPending = Array.Empty<float>();
        private int _skFill, _skFillRate;
        private long _skFillCenter;

        private void FlushSkimmer()
        {
            int n = _skFill;
            _skFill = 0;
            if (n > 0) EnqueueSkimmer(_skPending, n, _skFillRate, _skFillCenter);
        }

        // lo skimmer lavora su un thread suo: se resta indietro (DeepCW, PC carico) salta dei blocchi, ma il suono e l'SDR no
        private readonly ConcurrentQueue<(float[] Iq, int Pairs, int Rate, long Center)> _skQueue = new();
        private readonly AutoResetEvent _skWake = new(false);
        private Thread? _skThread;
        private long _skQueuedPairs;
        private volatile bool _skStop;
        private bool _skErrorLogged;
        /// <summary>Blocchi di IQ che lo skimmer ha saltato perché era più di 2 s indietro.</summary>
        public int SkimmerSkipped;

        private void EnqueueSkimmer(float[] iq, int pairs, int rate, long center)
        {
            if (Interlocked.Read(ref _skQueuedPairs) > rate * 2L) { Interlocked.Increment(ref SkimmerSkipped); return; }
            var copy = System.Buffers.ArrayPool<float>.Shared.Rent(2 * pairs);
            Array.Copy(iq, copy, 2 * pairs);
            Interlocked.Add(ref _skQueuedPairs, pairs);
            _skQueue.Enqueue((copy, pairs, rate, center));
            if (_skThread == null)
                lock (_skQueue)
                    if (_skThread == null)
                    {
                        _skThread = new Thread(SkimmerLoop) { IsBackground = true, Name = "Skimmer", Priority = ThreadPriority.BelowNormal };
                        _skThread.Start();
                    }
            _skWake.Set();
        }

        private void SkimmerLoop()
        {
            while (!_skStop)
            {
                _skWake.WaitOne(200);
                while (!_skStop && _skQueue.TryDequeue(out var b))
                {
                    try { SkimmerStep(b.Iq, b.Pairs, b.Rate, b.Center); }
                    catch (Exception ex)
                    {
                        if (!_skErrorLogged) { _skErrorLogged = true; LogToFile("Skimmer: " + ex); }
                    }
                    finally
                    {
                        Interlocked.Add(ref _skQueuedPairs, -b.Pairs);
                        System.Buffers.ArrayPool<float>.Shared.Return(b.Iq);
                    }
                }
            }
        }

        private void SkimmerStep(float[] iq, int pairs, int rate, long center)
        {
            if (!SkimmerOn) return;
            var sk = Skimmer;
            if (sk == null || sk.SampleRate != rate)
            {
                sk = new Skimmer(rate) { CenterHz = center, DetectDb = Settings.SkimmerDetectDb, DropAfterSeconds = Math.Clamp(Settings.SkimmerKeepSeconds, 10, 300), Mirror = Settings.SkimmerMirror, DeepModel = Settings.UseDeep ? Model : null, MaxDeepChannels = Settings.SkimmerDeepChannels };
                // IC-7610: l'IQ ridotto da 1,92 MHz cala negli ultimi kHz dei bordi; lì non si cercano segnali
                if (Tci is IcomClient) sk.EdgeFraction = 0.10;
                sk.Allowed = Settings.SkimCwSegments ? CwSegments.Contains : null;
                sk.SpectrumRow += r => LastSkimmerRow = (float[])r.Clone();
                sk.ShownText += (ch, t) => { if (ch.Id == ListenId) RxText.Enqueue(t); };
                sk.ChannelRemoved += ch => { if (ch.Id == ListenId) { ListenId = 0; ListenEnded = true; } if (ch.Id == MonitorId) MonitorLost = true; };
                sk.Report599 += (ch, _) => Reports.Enqueue((ch.FrequencyHz, (HfSunSdr.Brand.NewEngine ? CallOf(ch, ch.Text) : Morse.Callsign.Find(ch.Text)) ?? ""));
                Skimmer = sk;
            }
            sk.SkipCenter = !(Tci is Yaesu.YaesuClient { IqSampledDirectly: true });
            if (sk.CenterHz != center) sk.Recenter(center);
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            sk.Process(iq, pairs);
            _skBusy += System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds;
            _skAudio += pairs / (double)rate;
            if (_skAudio >= 2) { SkimmerLoad = _skBusy / _skAudio; _skBusy = _skAudio = 0; AdaptDeep(sk); }
        }

        // ---- decodificatore dall'SDR: la frequenza del VFO A presa dal flusso IQ, al posto della scheda audio della radio
        private readonly object _rxLock = new();
        private SdrAudio? _decAudio;
        private long _decLastTicks;
        private long _decTxUntil;
        private float[] _decZeros = Array.Empty<float>();

        /// <summary>Il decodificatore ascolta l'SDR adesso (scelto e con IQ arrivato nell'ultimo secondo).</summary>
        public bool SdrDecoding => Settings.DecodeFromSdr && Environment.TickCount64 - Interlocked.Read(ref _decLastTicks) < 1000;

        /// <summary>
        /// Il VFO A è fuori dalla banda dell'IQ (oltre il 45 % della larghezza dal centro), per esempio con il centro fisso:
        /// il decodificatore dall'SDR tace e torna l'audio della radio.
        /// </summary>
        public volatile bool VfoOutsideIq;

        private void DecodeIq(float[] iq, int pairs, int rate, long center)
        {
            var t = Tci;
            if (!Settings.DecodeFromSdr || t == null || !t.Ready || t.FreqA <= 0 || VfoOutsideIq) { _decAudio = null; _decWide = null; return; }
            var d = _decAudio;
            if (d == null || d.InRate != rate)
            {
                // AGC lento (2 s, come l'AGC lento della radio): nelle pause tra le parole il rumore non sale fino al
                // livello del segnale (cascata verde e decodificatore che vede segni nel rumore)
                d = new SdrAudio(rate) { Agc = true, AgcDecaySeconds = 2, Volume = 1 };
                d.Sink = FeedDecoder;
                _decAudio = d;
            }
            d.Tune(t.FreqA, center, Settings.SkimmerMirror);
            d.WidthHz = Math.Clamp(Settings.SdrDecodeWidth, 100, 1000);
            d.PitchHz = SdrAudioPitch;
            // per la cascata un secondo ricevitore largo 2,4 kHz come il filtro SSB/CW largo della radio: audio da 300 a
            // 2700 Hz, la stazione sul pitch (centro a 1500 Hz); il filtro stretto resta solo per il decodificatore
            var wd = _decWide;
            if (wd == null || wd.InRate != rate)
            {
                wd = new SdrAudio(rate) { Agc = true, AgcDecaySeconds = 2, Volume = 1, WidthHz = 2400, PitchHz = 1500 };
                wd.Sink = FeedSpectrum;
                _decWide = wd;
            }
            wd.Tune(t.FreqA + (long)Math.Round(1500 - d.PitchHz), center, Settings.SkimmerMirror);
            // in trasmissione (vedi TxMuted) si manda silenzio: il tempo del decodificatore va avanti
            Interlocked.Exchange(ref _decLastTicks, Environment.TickCount64);
            d.Process(iq, pairs);
            wd.Process(iq, pairs);
        }

        private SdrAudio? _decWide;
        private float _wideGain = 1;
        private float[] _wideBuf = Array.Empty<float>();

        private void FeedSpectrum(float[] x, int n)
        {
            if (_wideBuf.Length < n) _wideBuf = new float[n * 2];
            float target = _decMuted ? 0 : 1, step = 1f / 240, g = _wideGain;
            for (int i = 0; i < n; i++)
            {
                if (g < target) g = Math.Min(target, g + step); else if (g > target) g = Math.Max(target, g - step);
                _wideBuf[i] = x[i] * g;
            }
            _wideGain = g;
            lock (_rxLock) { Receiver.ExternalSpectrum = true; Receiver.ProcessSpectrum(_wideBuf, n, SdrAudio.OutRate); }
        }

        private bool _decMuted;

        private float _decGain = 1;

        private void FeedDecoder(float[] x, int n)
        {
            // silenzio in trasmissione con una sfumatura di 5 ms: un taglio netto sarebbe un colpo su tutta la cascata
            if (_decZeros.Length < n) _decZeros = new float[n * 2];
            float target = _decMuted ? 0 : 1, step = 1f / 240, g = _decGain;
            for (int i = 0; i < n; i++)
            {
                if (g < target) g = Math.Min(target, g + step); else if (g > target) g = Math.Max(target, g - step);
                _decZeros[i] = x[i] * g;
            }
            _decGain = g;
            lock (_rxLock) Receiver.Process(_decZeros, n, SdrAudio.OutRate);
        }

        // ---- NR: HamNoise sul suono dall'SDR, su un thread suo (costa circa mezzo core; il thread dell'IQ non aspetta)
        private readonly System.Collections.Concurrent.ConcurrentQueue<float[]> _nrQueue = new();
        private readonly SemaphoreSlim _nrSignal = new(0);
        private Thread? _nrThread;
        private int _nrQueued;
        private long _nrDropSaid;

        private volatile HfSunSdr.Dsp.HamNoise? _nrNet;

        /// <summary>La rete è pronta; se no parte il suo thread (o lo si sveglia per riprovare) e la carica.</summary>
        private bool NrReady()
        {
            if (_nrNet != null) return true;
            if (_nrThread == null)
            {
                _nrThread = new Thread(NrLoop) { IsBackground = true, Name = "HamNoise NR", Priority = ThreadPriority.AboveNormal };
                _nrThread.Start();
            }
            else if (_nrSignal.CurrentCount == 0) _nrSignal.Release();
            return false;
        }

        private void NrFeed(float[] x, int n)
        {
            // più di mezzo secondo in coda: la rete non tiene il passo, si butta (meglio un buco che un ritardo che cresce)
            if (Volatile.Read(ref _nrQueued) > SdrAudio.OutRate / 2)
            {
                long now = Environment.TickCount64;
                if (now - _nrDropSaid > 10_000) { _nrDropSaid = now; Note(Lang.T("NR: il PC non tiene il passo, il suono salta (spegni NR o abbassa DeepCW)", "NR: the PC cannot keep up, the sound skips (turn NR off or lower DeepCW)")); }
                return;
            }
            var b = new float[n];
            Array.Copy(x, b, n);
            Interlocked.Add(ref _nrQueued, n);
            _nrQueue.Enqueue(b);
            _nrSignal.Release();
        }

        private void NrLoop()
        {
            while (true)
            {
                if (_nrNet == null && Settings.SdrAudioNr)
                {
                    try { _nrNet = new HfSunSdr.Dsp.HamNoise(); Note(Lang.T("NR: rete HamNoise pronta", "NR: HamNoise network ready")); }
                    catch (Exception ex) { Settings.SdrAudioNr = false; Note(Lang.T($"NR non disponibile: {ex.Message}", $"NR not available: {ex.Message}")); }
                }
                _nrSignal.Wait();
                if (!_nrQueue.TryDequeue(out var b)) continue;
                Interlocked.Add(ref _nrQueued, -b.Length);
                if (_nrNet is { } hn)
                {
                    // un errore della rete spegne NR, non il programma: il suono continua senza; riacceso NR si ricarica
                    try { hn.Strength = Math.Clamp(Settings.SdrAudioNrLevel, 0, 100) / 100.0; hn.Process(b, b.Length); }
                    catch (Exception ex)
                    {
                        Settings.SdrAudioNr = false;
                        _nrNet = null;
                        try { hn.Dispose(); } catch { }
                        Note(Lang.T($"NR spento per un errore: {ex.Message}", $"NR turned off after an error: {ex.Message}"));
                    }
                }
                float vol = Settings.SdrAudioMute ? 0 : (float)(Math.Clamp(Settings.SdrAudioVolume, 0, 200) / 100.0);
                for (int i = 0; i < b.Length; i++) b[i] = Math.Clamp(b[i] * vol, -1f, 1f);
                _audioRing.Write(b);
            }
        }

        private void Note(string l) { LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {l}"); LogToFile(l); }

        private SdrAudio? _sdrAudio;
        // scorta di 0,15 s (l'IQ arriva a blocchi); dopo una raffica si recupera piano, si salta solo oltre 1,5 s
        private readonly AudioRing _audioRing = new(SdrAudio.OutRate, 1.5, 0.15);
        /// <summary>Buchi e salti del suono dall'SDR da quando è partito il programma (per capire le pocniture).</summary>
        public (int Gaps, int Drops) SdrAudioStats => (_audioRing.Underruns, _audioRing.Drops);
        private SoundOut? _soundOut;
        private string? _soundOutWanted;
        private volatile int _monitorId;
        /// <summary>Canale dello skimmer che si sente dall'SDR (0: nessuno, o perso e da ritrovare sulla frequenza).</summary>
        public int MonitorId { get => _monitorId; set => _monitorId = value; }
        /// <summary>Il canale che si sente è uscito dallo skimmer: il suono resta sulla frequenza, la finestra cerca il canale nuovo.</summary>
        public volatile bool MonitorLost;
        /// <summary>Frequenza della stazione seguita sull'SDR (la finestra la aggiorna mentre lo skimmer la affina).</summary>
        public long ListenHz { get; set; }
        /// <summary>Tono del suono dall'SDR (il pitch CW della radio, se si sa).</summary>
        public double SdrAudioPitch { get; set; } = 600;
        /// <summary>Il suono dall'SDR sta suonando (nome dell'uscita) o null.</summary>
        public string? SdrAudioDevice => _soundOut?.Name;

        /// <summary>Comincia a suonare la stazione seguita; restituisce un errore da mostrare o null.</summary>
        public string? StartSdrAudio() { lock (_soundOutLock) return StartSdrAudioLocked(); }

        private readonly object _soundOutLock = new();

        /// <summary>
        /// Chiude per un attimo l'uscita (se suona), esegue <paramref name="work"/> e la riapre: PortAudio può rileggere
        /// l'elenco delle schede solo senza flussi aperti.
        /// </summary>
        private void WithOutputPaused(Action work)
        {
            lock (_soundOutLock)
            {
                bool playing = _soundOut != null;
                var so = _soundOut; _soundOut = null;
                so?.Dispose();
                CloseIqOut();   // anche il cavo dell'IQ; lo riapre il prossimo blocco di IQ
                Interlocked.Exchange(ref _iqOutRetry, 0);
                try { work(); }
                finally
                {
                    if (playing)
                        try { _soundOut = SoundOut.Open(_soundOutWanted ?? "", _audioRing); }
                        catch (Exception ex) { Note(Lang.T($"Suono dall'SDR non riaperto: {ex.Message}", $"SDR sound not reopened: {ex.Message}")); }
                }
            }
        }

        private string? StartSdrAudioLocked()
        {
            if (!Settings.SdrAudioOn) { StopSdrAudio(); return null; }
            // già acceso sulla stessa uscita: si cambia solo stazione (filtri e AGC da capo, niente da riaprire)
            if (_soundOut != null && _soundOutWanted == Settings.SdrAudioDevice)
            {
                _audioRing.Clear();
                _sdrAudio = new SdrAudio(Skimmer?.SampleRate ?? 96000, _audioRing);
                return null;
            }
            StopSdrAudio();
            try
            {
                _audioRing.Clear();
                _sdrAudio = new SdrAudio(Skimmer?.SampleRate ?? 96000, _audioRing);
                _soundOut = SoundOut.Open(Settings.SdrAudioDevice, _audioRing);
                _soundOutWanted = Settings.SdrAudioDevice;
                return null;
            }
            catch (Exception ex) { _sdrAudio = null; _soundOut = null; return ex.Message; }
        }

        public void StopSdrAudio()
        {
            lock (_soundOutLock)
            {
                _sdrAudio = null;
                var so = _soundOut; _soundOut = null;
                so?.Dispose();
                _audioRing.Clear();
            }
        }

        private volatile int _listenId;
        /// <summary>Canale dello skimmer seguito nella finestra di decodifica (0: la decodifica viene dalla radio).</summary>
        public int ListenId { get => _listenId; set { _listenId = value; if (value != 0) Pending = null; } }
        /// <summary>Il canale seguito è uscito dallo skimmer (la finestra lo segnala e torna alla radio).</summary>
        public volatile bool ListenEnded;

        private double _skBusy, _skAudio;
        /// <summary>Carico dello skimmer: tempo di calcolo diviso tempo reale dell'IQ (1 = non tiene più il passo).</summary>
        public double SkimmerLoad { get; private set; }
        /// <summary>Segnali con DeepCW permessi adesso (meno di quelli scelti se il PC non ce la fa); 0 finché non si è misurato.</summary>
        public int DeepLimit { get; private set; }
        /// <summary>Il numero di DeepCW si è dovuto abbassare.</summary>
        public bool DeepLimited => Settings.SkimAutoDeep && DeepLimit > 0 && DeepLimit < Settings.SkimmerDeepChannels;

        private readonly DeepGovernor _deepGov = new();

        /// <summary>Ogni 2 s di IQ: il numero di segnali con DeepCW secondo il carico (vedi <see cref="DeepGovernor"/>).</summary>
        private void AdaptDeep(Skimmer sk)
        {
            int want = Settings.SkimmerDeepChannels;
            if (!Settings.SkimAutoDeep) { _deepGov.Reset(); DeepLimit = want; sk.MaxDeepChannels = want; return; }
            int was = DeepLimit <= 0 || DeepLimit > want ? want : DeepLimit;
            int lim = _deepGov.Step(SkimmerLoad, want);
            DeepLimit = lim;
            sk.MaxDeepChannels = lim;
            if (lim < was)
            {
                string m = Lang.T($"Skimmer: il PC non tiene il passo ({SkimmerLoad * 100:0} % del tempo reale), DeepCW su {lim} segnali", $"Skimmer: the PC cannot keep up ({SkimmerLoad * 100:0} % of real time), DeepCW on {lim} signals");
                LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
            }
        }

        /// <summary>
        /// Pitch CW della radio. Il TCI non ha un comando per il pitch: si usa il filtro di ricezione
        /// (RX_FILTER_BAND) se è espresso in Hz audio, altrimenti il centro del filtro visto nell'audio.
        /// </summary>
        public double? RadioPitch(out string source)
        {
            source = "";
            var t = Tci;
            if (t != null && t.Ready && t.IsCw && t.CwPitchHz is >= 200 and <= 1500)
            {
                // SmartSDR dice il pitch CW (transmit pitch=)
                source = Lang.T($"pitch CW di {t.LinkName}", $"{t.LinkName} CW pitch", $"tono CW de {t.LinkName}", $"tonalité CW de {t.LinkName}", $"тон CW {t.LinkName}", $"CW-Tonhöhe von {t.LinkName}");
                return t.CwPitchHz;
            }
            if (t != null && t.Ready && t.RxFilterKnown && t.IsCw && t is TciClient)
            {
                int lo = t.RxFilterLo, hi = t.RxFilterHi;
                if ((lo > 0 && hi > 0) || (lo < 0 && hi < 0))
                {
                    double c = Math.Abs((lo + hi) / 2.0);
                    if (c >= 200 && c <= 1500) { source = Lang.T($"filtro di {HfSunSdr.Brand.RadioApp}", $"{HfSunSdr.Brand.RadioApp} filter", $"filtro de {HfSunSdr.Brand.RadioApp}", $"filtre de {HfSunSdr.Brand.RadioApp}", $"фильтр {HfSunSdr.Brand.RadioApp}", $"Filter von {HfSunSdr.Brand.RadioApp}"); return Math.Round(c); }
                }
            }
            double p = Receiver.Passband.CenterHz;
            if (!double.IsNaN(p) && p >= 200 && p <= 1500) { source = Lang.T("centro del filtro nell'audio", "filter centre in the audio", "centro del filtro en el audio", "centre du filtre dans l'audio", "центр фильтра в звуке", "Filtermitte im Audio"); return p; }
            return null;
        }

        public async void SetSkimmer(bool on)
        {
            SkimmerOn = on;
            if (Tci == null) return;
            if (on) await Tci.StartIqAsync(Settings.IqRate);
            else { await Tci.StopIqAsync(); if (!SkimmerOn) { Skimmer = null; StopIqOut(); } }   // riacceso nel frattempo: resta
        }

        /// <summary>Radio MB1: porta CAT Kenwood aperta (null se spenta o non aperta).</summary>
        public CatSerial? Cat { get; private set; }
        public string CatError { get; private set; } = "";

        /// <summary>Apre (o riapre con le nuove impostazioni) la porta CAT Kenwood.</summary>
        public void StartCat()
        {
            Cat?.Dispose();
            Cat = null;
            CatError = "";
            if (!Settings.CatActive) return;
            try
            {
                var c = new CatSerial(new Cat.TciCatRig(() => Tci), Settings.CatPort, Settings.CatBaud, Settings.CatId, Settings.CatAutoSend);
                c.Log += l => LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {l}");
                Cat = c;
                LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} CAT Kenwood su {c.PortName} a {c.Baud} baud", $"{DateTime.Now:HH:mm:ss} Kenwood CAT on {c.PortName} at {c.Baud} baud", $"{DateTime.Now:HH:mm:ss} CAT Kenwood en {c.PortName} a {c.Baud} baudios", $"{DateTime.Now:HH:mm:ss} CAT Kenwood sur {c.PortName} à {c.Baud} bauds", $"{DateTime.Now:HH:mm:ss} CAT Kenwood на {c.PortName}, {c.Baud} бод", $"{DateTime.Now:HH:mm:ss} Kenwood-CAT auf {c.PortName} mit {c.Baud} Baud"));
            }
            catch (Exception ex)
            {
                CatError = ex.Message;
                LogLines.Enqueue(Lang.T($"{DateTime.Now:HH:mm:ss} CAT: non riesco ad aprire {Settings.CatPort} ({ex.Message})", $"{DateTime.Now:HH:mm:ss} CAT: cannot open {Settings.CatPort} ({ex.Message})", $"{DateTime.Now:HH:mm:ss} CAT: no puedo abrir {Settings.CatPort} ({ex.Message})", $"{DateTime.Now:HH:mm:ss} CAT : impossible d'ouvrir {Settings.CatPort} ({ex.Message})", $"{DateTime.Now:HH:mm:ss} CAT: не удаётся открыть {Settings.CatPort} ({ex.Message})", $"{DateTime.Now:HH:mm:ss} CAT: kann {Settings.CatPort} nicht öffnen ({ex.Message})"));
            }
        }

        private bool _sdrSuspended;
        private static bool _powerNoted;

        private void OnSuspending()
        {
            if (Tci is not HfSunSdr.Yaesu.YaesuClient yc || yc.IqName.Length == 0) return;
            yc.SuspendIq();
            _sdrSuspended = true;
            string m = Lang.T("PC in sospensione: SDR chiuso", "PC going to sleep: SDR closed");
            LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
        }

        private void OnResumed()
        {
            if (!_sdrSuspended || Tci is not HfSunSdr.Yaesu.YaesuClient yc) return;
            _sdrSuspended = false;
            yc.ResumeIq();
            string m = Lang.T("PC risvegliato: riapro l'SDR", "PC woke up: reopening the SDR");
            LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {m}"); LogToFile(m);
        }

        public void Dispose()
        {
            PowerEvents.Suspending -= OnSuspending;
            PowerEvents.Resumed -= OnResumed;
            _lotwTimer?.Dispose();
            StopSdrAudio();
            _skStop = true; _skWake.Set();
            // la registrazione IQ si chiude subito, con l'intestazione giusta, prima che il programma esca
            _recWanted = false;
            try { Interlocked.Exchange(ref _rec, null)?.Dispose(); } catch { }
            Tci?.Dispose(); SpotServer?.Dispose(); Cluster?.Dispose();
            StopIqOut();
            Cat?.Dispose();
        }
    }
}
