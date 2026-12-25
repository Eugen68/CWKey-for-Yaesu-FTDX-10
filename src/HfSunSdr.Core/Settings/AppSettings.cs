// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// Macro e variabili derivate da IP-TRX-CTRL (Core/AppSettings.cs), Copyright (C) 2026 Costantino Cerrotta IC8TEM
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HfSunSdr.Settings
{
    public sealed class CwMacro
    {
        public string Name { get; set; } = "";
        public string Text { get; set; } = "";
    }

    /// <summary>Impostazioni salvate in settings.json nella cartella dei dati (Windows: %APPDATA%\HF-Sun-SDR).</summary>
    public sealed class AppSettings
    {
        /// <summary>
        /// Radio: «sunsdr» (ExpertSDR3 via TCI), «mb1» (Expert Electronics MB1: TCI più la porta CAT Kenwood sulle COM del retro,
        /// per l'amplificatore; prima era l'edizione SunKeyMB1) «flex» (FlexRadio serie 6000/8000 via API SmartSDR), «icom» (IC-7610 / IC-7760) o «yaesu» (FTDX10 via CAT USB).
        /// </summary>
        public string Radio { get; set; } = "sunsdr";
        public bool IsFlex => string.Equals(Radio, "flex", StringComparison.OrdinalIgnoreCase);
        public bool IsMb1 => string.Equals(Radio, "mb1", StringComparison.OrdinalIgnoreCase);
        /// <summary>Icom IC-7610 / IC-7760: CI-V sulla porta COM del cavo USB (IC-7610 presa USB 1, IC-7760 presa USB B del controller) e IQ dalla presa USB 3.0 (IC-7610 USB 2, IC-7760 USB del deck RF (USB 3.0, driver FTDI D3XX).</summary>
        public bool IsYaesu => string.Equals(Radio, "yaesu", StringComparison.OrdinalIgnoreCase);
        public bool IsIcom => string.Equals(Radio, "icom", StringComparison.OrdinalIgnoreCase);
        /// <summary>Icom: porta COM del CI-V; vuota = la cerca da sola fra le porte presenti.</summary>
        public string IcomPort { get; set; } = "";
        /// <summary>La porta CAT per l'amplificatore lavora solo con la radio MB1 scelta e la porta accesa.</summary>
        public bool CatActive => IsMb1 && CatEnabled;
        /// <summary>Le radio nell'ordine dei menu (prima apertura e ⚙ › Connessione).</summary>
        public static readonly string[] RadioKeys = { "sunsdr", "mb1", "flex", "icom", "yaesu" };
        public static string[] RadioNames => new[] { Lang.T("SunSDR con ExpertSDR3 (TCI)", "SunSDR with ExpertSDR3 (TCI)", "SunSDR con ExpertSDR3 (TCI)", "SunSDR avec ExpertSDR3 (TCI)", "SunSDR с ExpertSDR3 (TCI)", "SunSDR mit ExpertSDR3 (TCI)"), Lang.T("SunSDR MB1 (TCI + CAT per l'amplificatore)", "SunSDR MB1 (TCI + CAT for the amplifier)", "SunSDR MB1 (TCI + CAT para el amplificador)", "SunSDR MB1 (TCI + CAT pour l'amplificateur)", "SunSDR MB1 (TCI + CAT для усилителя)", "SunSDR MB1 (TCI + CAT für die Endstufe)"), "FlexRadio (SmartSDR)", "Icom IC-7610 / IC-7760 (USB)", "Yaesu FTDX10 (CAT USB)" };
        public int RadioIndex => Math.Max(0, Array.IndexOf(RadioKeys, (Radio ?? "").ToLowerInvariant()));

        public string TciHost { get; set; } = "127.0.0.1";
        public int TciPort { get; set; } = 40001;
        public int Receiver { get; set; }

        /// <summary>FlexRadio: indirizzo della radio (vuoto = trovata in rete) e porta dell'API (4992).</summary>
        public string FlexHost { get; set; } = "";
        public int FlexPort { get; set; } = 4992;
        /// <summary>FlexRadio: slice seguita, 0 = quella di trasmissione, 1…8 = A…H.</summary>
        public int FlexSlice { get; set; }
        /// <summary>FlexRadio: canale DAX per l'audio del decodificatore (1…8) e per l'IQ dello skimmer (1…4).</summary>
        public int DaxChannel { get; set; } = 1;

        /// <summary>Yaesu FTDX10: porta CAT (Enhanced COM Port del cavo USB) e velocità (menu «CAT RATE»).</summary>
        public string YaesuCatPort { get; set; } = "";
        /// <summary>Yaesu: CAT da 0 = porta COM diretta, 1 = OmniRig Rig1, 2 = OmniRig Rig2.</summary>
        public int YaesuCatVia { get; set; }
        public int YaesuBaud { get; set; } = 4800;
        /// <summary>Yaesu: porta per manipolare con DTR/RTS (Standard COM Port); vuota = keyer della radio via CAT.</summary>
        public string YaesuKeyPort { get; set; } = "";
        /// <summary>Yaesu: manipolazione su RTS invece che su DTR.</summary>
        public bool YaesuKeyRts { get; set; }
        /// <summary>Yaesu: PTT con la manipolazione DTR/RTS: 0 CAT (TX1), 1 DTR, 2 RTS, 3 nessuno (break-in).</summary>
        public int YaesuPtt { get; set; }
        /// <summary>Yaesu: memoria del keyer della radio (1–5) usata col keyer via CAT; il suo messaggio viene rimesso dopo.</summary>
        public int YaesuKeyerMemory { get; set; } = 1;
        /// <summary>Yaesu: scheda audio della radio (vuoto = la prima «USB Audio CODEC»).</summary>
        public string YaesuAudio { get; set; } = "";
        /// <summary>Yaesu: scheda stereo con l'IQ dell'SDR sul tap RF (vuoto = niente skimmer).</summary>
        public string YaesuIqDevice { get; set; } = "";
        /// <summary>Yaesu: frequenza centrale dell'SDR in Hz (0 = la stessa del VFO A della radio).</summary>
        public long YaesuSdrCenterHz { get; set; }
        /// <summary>Yaesu: correzione della frequenza dell'SDR in Hz.</summary>
        public int YaesuSdrCalHz { get; set; }
        /// <summary>Valore di <see cref="YaesuIqDevice"/> per un ricevitore SDRplay aperto direttamente con la SDRplay API.</summary>
        public const string SdrPlayDevice = "SDRplay";
        public bool IqFromSdrPlay => string.Equals(YaesuIqDevice, SdrPlayDevice, StringComparison.OrdinalIgnoreCase);
        /// <summary>Valore di <see cref="YaesuIqDevice"/> per l'IQ letto da una registrazione WAV (<see cref="YaesuIqWav"/>).</summary>
        public const string WavIqDevice = "IQ WAV";
        public bool IqFromWav => string.Equals(YaesuIqDevice, WavIqDevice, StringComparison.OrdinalIgnoreCase);
        /// <summary>Valore di <see cref="YaesuIqDevice"/> per un ricevitore HPSDR in rete (TRX-duo, Red Pitaya; protocollo 1).</summary>
        public const string HpsdrDevice = "HPSDR";
        public bool IqFromHpsdr => string.Equals(YaesuIqDevice, HpsdrDevice, StringComparison.OrdinalIgnoreCase);
        /// <summary>
        /// Il decodificatore ascolta l'SDR (la frequenza del VFO A presa dal flusso IQ, filtro <see cref="SdrDecodeWidth"/>)
        /// invece della scheda audio della radio. Senza IQ si torna da solo all'audio della radio.
        /// </summary>
        public bool DecodeFromSdr { get; set; }
        /// <summary>Larghezza del filtro del decodificatore dall'SDR (Hz): 500, 250 o 150.</summary>
        public int SdrDecodeWidth { get; set; } = 500;
        /// <summary>HPSDR: indirizzo del ricevitore (vuoto = lo si cerca in rete).</summary>
        public string HpsdrHost { get; set; } = "";
        /// <summary>HPSDR: protocollo (0 = quello con cui risponde, 1 o 2); decide anche quale applicazione avviare sul TRX-duo.</summary>
        public int HpsdrProtocol { get; set; }
        /// <summary>Yaesu: registrazione IQ (WAV stereo) da riprodurre al posto dell'SDR, per provare lo skimmer.</summary>
        public string YaesuIqWav { get; set; } = "";
        /// <summary>SDRplay: stato LNA (0 = guadagno massimo).</summary>
        public int RspLna { get; set; } = 3;
        /// <summary>SDRplay: riduzione di guadagno IF in dB (20…59).</summary>
        public int RspGainReduction { get; set; } = 40;
        public bool RspAgc { get; set; }
        /// <summary>SDRplay: LNA automatico (sale di una tacca se il ricevitore va spesso in sovraccarico, poi torna giù).</summary>
        public bool RspAutoLna { get; set; } = true;
        /// <summary>
        /// SDRplay: LNA e riduzione di guadagno per banda («40m» → [LNA, dB]). <see cref="RspLna"/> e
        /// <see cref="RspGainReduction"/> sono quelli della banda <see cref="RspBand"/>, quella su cui è la radio.
        /// </summary>
        public Dictionary<string, int[]> RspBandGain { get; set; } = new();
        /// <summary>Banda a cui appartengono <see cref="RspLna"/> e <see cref="RspGainReduction"/> (vuota = nessuna ancora).</summary>
        public string RspBand { get; set; } = "";

        /// <summary>
        /// La radio è passata su <paramref name="band"/>: si mettono da parte LNA e guadagno della banda di prima e si
        /// prendono quelli della nuova (se non ci sono ancora, la nuova parte con quelli di adesso). Vero se LNA o
        /// guadagno sono cambiati e vanno mandati al ricevitore.
        /// </summary>
        public bool RspSwitchBand(string band)
        {
            if (string.IsNullOrEmpty(band) || band == RspBand) return false;
            RspRememberBand();
            RspBand = band;
            if (RspBandGain.TryGetValue(band, out var g) && g is { Length: 2 })
            {
                bool changed = g[0] != RspLna || g[1] != RspGainReduction;
                RspLna = g[0]; RspGainReduction = g[1];
                return changed;
            }
            RspBandGain[band] = new[] { RspLna, RspGainReduction };
            return false;
        }

        /// <summary>LNA o guadagno cambiati a mano: si ricordano per la banda di adesso.</summary>
        public void RspRememberBand()
        {
            if (RspBand.Length > 0) RspBandGain[RspBand] = new[] { RspLna, RspGainReduction };
        }
        /// <summary>SDRplay: correzione del quarzo in ppm.</summary>
        public double RspPpm { get; set; }
        /// <summary>SDRplay: notch per AM/FM broadcast.</summary>
        public bool RspNotch { get; set; }

        /// <summary>
        /// DeepCW: secondi di audio dopo una lettera prima di darla per definitiva (0,5…3). Meno = testo prima, qualche
        /// errore in più con stazioni forti vicine. Solo nel file delle impostazioni.
        /// </summary>
        public double DeepCwDelaySeconds { get; set; } = 1.0;

        public double PitchHz { get; set; } = 600;
        public double FilterHz { get; set; } = 100;
        public double Threshold { get; set; } = 0.45;
        public bool AutoTrack { get; set; } = true;
        /// <summary>Decodifica con la rete neurale DeepCW (se no, il decodificatore classico).</summary>
        public bool UseDeep { get; set; } = true;
        /// <summary>Segnali dello skimmer decodificati anche con DeepCW (i più forti).</summary>
        public int SkimmerDeepChannels { get; set; } = 48;
        /// <summary>Pitch preso dalla radio (filtro di ricezione).</summary>
        public bool AutoPitch { get; set; } = true;
        /// <summary>Autocentratura: la radio si sposta perché il segnale decodificato cada sul pitch.</summary>
        public bool AutoCenter { get; set; }
        /// <summary>Secondi visibili nella cascata (rotella del mouse sulla cascata).</summary>
        public double WaterfallSeconds { get; set; } = 10;
        /// <summary>File del database dei nominativi (SCP.DB di SQLite o MASTER.SCP di testo); vuoto = cerca da solo.</summary>
        public string ScpPath { get; set; } = "";
        /// <summary>Usa anche l'elenco pubblico degli utenti LoTW, scaricato da lotw.arrl.org al massimo una volta la settimana.</summary>
        public bool LotwUsers { get; set; } = true;
        /// <summary>0 = velocità di ricezione automatica.</summary>
        public int FixedRxWpm { get; set; }
        public double Intensity { get; set; } = 50;
        /// <summary>Bianco dei segnali forti nella cascata (0 = niente bianco, i picchi restano verdi; 100 = fino al bianco).</summary>
        public double WaterfallWhite { get; set; } = 40;
        /// <summary>Altezza della cascata in punti (si trascina il bordo sotto la cascata).</summary>
        public double WaterfallHeight { get; set; } = 110;
        /// <summary>Ingrandimento dell'interfaccia (1 = 100 %); 0 = automatico secondo lo schermo.</summary>
        public double UiScale { get; set; }
        /// <summary>Frequenza del flusso IQ per lo skimmer: 48000, 96000 o 192000.</summary>
        public int IqRate { get; set; } = 96000;
        public double SkimmerDetectDb { get; set; } = 5;
        /// <summary>Secondi che un segnale resta nella lista dello skimmer dopo che ha smesso (niente tono e niente testo nuovo).</summary>
        public int SkimmerKeepSeconds { get; set; } = 30;
        /// <summary>Versione delle impostazioni salvate (per aggiornare i valori predefiniti cambiati).</summary>
        public int SettingsVersion { get; set; } = 4;
        public bool SkimmerMirror { get; set; }
        /// <summary>SunSDR: trascinando la striscia dello skimmer CWKey sposta il centro del panorama di ExpertSDR3 (DDS). Spenta di serie: la radio comanda.</summary>
        public bool MoveDdsCenter { get; set; }
        /// <summary>Dove si vedono i nominativi decodificati: 0 solo SunKey, 1 solo ExpertSDR3 (SPOT), 2 entrambi.</summary>
        public int SpotsWhere { get; set; } = ShowBoth;
        /// <summary>Dove si vedono l'ultimo e il penultimo 599: 0 solo SunKey, 1 solo ExpertSDR3 (SPOT rosso/arancione), 2 entrambi.</summary>
        public int Where599 { get; set; } = ShowBoth;

        // ---- CAT Kenwood su porta seriale (solo SunKeyMB1: amplificatore sulle COM del retro dell'MB1)
        /// <summary>Porta CAT accesa all'avvio.</summary>
        public bool CatEnabled { get; set; }
        /// <summary>Porta seriale del CAT (COM1…COM4 sul retro dell'MB1).</summary>
        public string CatPort { get; set; } = "COM1";
        public int CatBaud { get; set; } = 4800;
        /// <summary>Identità Kenwood restituita a ID; (019 TS-2000, 020 TS-480, 021 TS-590S, 023 TS-590SG).</summary>
        public string CatId { get; set; } = "019";
        /// <summary>Manda la frequenza da solo a ogni cambio (per chi ascolta senza chiedere), oltre a rispondere alle domande.</summary>
        public bool CatAutoSend { get; set; } = true;
        public const int ShowSunKey = 0, ShowExpert = 1, ShowBoth = 2;
        public static bool InSunKey(int where) => where != ShowExpert;
        public static bool InExpert(int where) => where != ShowSunKey;
        public bool SkimmerOn { get; set; }
        /// <summary>Server Telnet degli spot per i programmi di log (localhost).</summary>
        public bool SpotServerOn { get; set; } = true;
        public int SpotServerPort { get; set; } = 7300;
        /// <summary>La porta degli spot risponde anche agli altri PC della rete (per esempio un aggregatore di spot); di serie solo questo PC.</summary>
        public bool SpotServerLan { get; set; }
        /// <summary>Opacità dello sfondo della finestra (0,15–1): il testo resta pieno, sotto si vede ExpertSDR3.</summary>
        public double BackgroundOpacity { get; set; } = 1.0;
        public bool Topmost { get; set; } = true;
        public double WinX { get; set; } = double.NaN;
        public double WinY { get; set; } = double.NaN;
        public double WinW { get; set; } = 520;
        public double WinH { get; set; } = 380;

        public int TxWpm { get; set; } = 22;
        /// <summary>Ritardo tra PTT e primo segno CW in ms (CW_MACROS_DELAY di ExpertSDR3).</summary>
        public int PttDelayMs { get; set; } = 30;
        /// <summary>Piccolo split per i pileup (XIT): spostamento della trasmissione in Hz e se è acceso.</summary>
        public int XitHz { get; set; } = 20;
        public bool XitOn { get; set; }
        /// <summary>Spot del DX cluster (di solito il server cluster interno di Log4OM) sulla cascata e sulla striscia.</summary>
        public bool ClusterOn { get; set; } = true;
        public string ClusterHost { get; set; } = "127.0.0.1";
        public int ClusterPort { get; set; } = 7373;
        /// <summary>All'avvio controlla su GitHub se c'è una versione nuova.</summary>
        public bool CheckUpdates { get; set; } = true;
        /// <summary>Lingua dell'interfaccia: «it», «en» o vuoto (scelta dell'installer, poi lingua del sistema).</summary>
        public string Language { get; set; } = "";
        /// <summary>Pulisce lo schermo di decodifica quando il VFO cambia frequenza (spostamenti da 300 Hz in su).</summary>
        public bool ClearOnQsy { get; set; } = true;
        /// <summary>Split massimo in trasmissione (±Hz).</summary>
        public const int MaxXitHz = 50;
        /// <summary>Log QSO: manda il QSO via UDP al programma di log.</summary>
        public bool LogUdpOn { get; set; } = true;
        /// <summary>
        /// Formato dell'invio UDP: 0 = protocollo WSJT-X «Logged ADIF» (Log4OM: connessione JT_MESSAGE, come JTDX),
        /// 1 = protocollo WSJT-X «QSO Logged», 2 = ADIF in testo (Log4OM: connessione ADIF_MESSAGE).
        /// </summary>
        public int LogFormat { get; set; }
        public string LogUdpHost { get; set; } = "127.0.0.1";
        public int LogUdpPort { get; set; } = 2237;
        /// <summary>Il nominativo anche nella finestra di Log4OM (Remote control, stesso indirizzo di <see cref="LogUdpHost"/>).</summary>
        public bool Log4OmCallOn { get; set; } = true;
        public int Log4OmCallPort { get; set; } = HfSunSdr.Logging.Log4OmRemote.DefaultPort;
        /// <summary>Log QSO: file .adi a cui si aggiungono i QSO; vuoto = Documenti\SunKey\sunkey.adi.</summary>
        public string LogFile { get; set; } = "";
        // ---- aspetto del testo (⚙ › Aspetto)
        /// <summary>Carattere del testo di decodifica, skimmer, macro e trasmissione; vuoto = monospazio predefinito.</summary>
        public string TextFont { get; set; } = "";
        public double DecodeFontSize { get; set; } = 15;
        public double SkimFontSize { get; set; } = 12;
        public double MacroFontSize { get; set; } = 11;
        /// <summary>Colore del testo decodificato (ARGB).</summary>
        public uint TextColor { get; set; } = 0xFFFFFFFF;
        /// <summary>Colore dello sfondo della finestra (con la trasparenza dello sfondo sopra); di serie nero.</summary>
        public uint BackgroundColor { get; set; } = 0xFF000000;
        /// <summary>Colori degli spot mandati al programma della radio (ARGB): nominativi decodificati, ultimo e penultimo 599.</summary>
        public uint SpotColor { get; set; } = 0xFF22A447;
        public uint Spot599LastColor { get; set; } = 0xFFFF4040;
        public uint Spot599PrevColor { get; set; } = 0xFFFFAA28;
        // ---- nominativi già collegati (dal proprio file .adi, in memoria)
        /// <summary>Colora i nominativi decodificati secondo il log: nuovo, collegato su un'altra banda, doppio su questa banda.</summary>
        public bool WorkedColorsOn { get; set; } = true;
        public uint WorkedNewColor { get; set; } = 0xFF7CFC00;
        public uint WorkedBandColor { get; set; } = 0xFFFFE135;
        public uint WorkedDupeColor { get; set; } = 0xFF8A929A;
        /// <summary>Testo grande: lettere, cascata e contrasto più grandi per chi vede poco o usa un monitor lontano.</summary>
        public bool BigText { get; set; }
        /// <summary>Skimmer: mostra solo chi chiama CQ / solo i nominativi mai collegati.</summary>
        public bool SkimOnlyCq { get; set; }
        /// <summary>Skimmer: mostra solo chi dà un rapporto 599 o 5NN (con «CQ only» acceso insieme: l'uno o l'altro).</summary>
        public bool SkimOnly599 { get; set; }
        public bool SkimOnlyNew { get; set; }
        /// <summary>Skimmer: «Trust» mostra solo le righe con nominativo affidabile o testo leggibile (DecodeQuality). Acceso di serie.</summary>
        public bool SkimTrust { get; set; } = true;
        /// <summary>Skimmer: giornale delle stazioni (Documenti › CWKey › Skimmer, un file per sessione).</summary>
        public bool SkimJournal { get; set; } = true;
        /// <summary>Skimmer: meno segnali con DeepCW quando il PC non tiene il passo, di nuovo di più quando si libera.</summary>
        public bool SkimAutoDeep { get; set; } = true;
        /// <summary>Skimmer: solo i segmenti CW delle bande (IARU regione 1); fuori non si cercano segnali.</summary>
        public bool SkimCwSegments { get; set; }
        /// <summary>Suono della stazione seguita sull'SDR (dal flusso IQ, alla scheda audio del PC).</summary>
        public bool SdrAudioOn { get; set; } = true;
        /// <summary>Uscita audio per quel suono (vuoto: quella di Windows).</summary>
        public string SdrAudioDevice { get; set; } = "";
        /// <summary>Larghezza del filtro del suono dall'SDR (Hz): 250, 500 o 1000.</summary>
        public int SdrAudioWidth { get; set; } = 500;
        /// <summary>Volume del suono dall'SDR (0–200 %).</summary>
        public int SdrAudioVolume { get; set; } = 70;
        /// <summary>AGC del suono dall'SDR (spento: il guadagno resta fermo).</summary>
        public bool SdrAudioAgc { get; set; } = true;
        /// <summary>Velocità dell'AGC del suono dall'SDR: 1 veloce, 2 media, 3 lenta.</summary>
        public int SdrAudioAgcSpeed { get; set; } = 2;
        /// <summary>Secondi in cui l'AGC risale, secondo <see cref="SdrAudioAgcSpeed"/>.</summary>
        public double SdrAudioAgcSeconds => SdrAudioAgcSpeed switch { 1 => 0.25, 3 => 3.0, _ => 1.0 };
        /// <summary>Suono dall'SDR muto (il volume resta quello scelto).</summary>
        public bool SdrAudioMute { get; set; }
        /// <summary>Uscita dell'IQ dell'SDR per un altro programma: nome del cavo audio virtuale (vuoto: spenta).</summary>
        public string IqOutDevice { get; set; } = "";
        /// <summary>Uscita IQ con i canali scambiati (Q a sinistra, I a destra).</summary>
        public bool IqOutSwap { get; set; }
        /// <summary>Centro dell'SDR accordato dal programma: 0 segue il VFO lontano dalla riga del continuo, 1 sempre sul VFO, 2 fisso su <see cref="IqFixedCenterHz"/>.</summary>
        public int IqCenterMode { get; set; }
        /// <summary>Centro fisso dell'SDR in Hz (con <see cref="IqCenterMode"/> 2).</summary>
        public long IqFixedCenterHz { get; set; }
        /// <summary>Riduzione del rumore a rete neurale (HamNoise) sul suono dall'SDR; solo per l'ascolto.</summary>
        public bool SdrAudioNr { get; set; }
        /// <summary>Quanto si sente il suono ripulito da NR (0–100 %, il resto è l'originale).</summary>
        public int SdrAudioNrLevel { get; set; } = 100;
        /// <summary>Modo contest: Invio manda la macro giusta (CQ → scambio → TU e log), il progressivo sale dopo il log.</summary>
        public bool ContestMode { get; set; }
        /// <summary>Funzione 599: frecce 1 e 2 dell'ultimo e penultimo 599, spot 599 e analisi del Pile Up. Tasto «599».</summary>
        public bool Show599 { get; set; } = true;
        /// <summary>Zona CQ e zona ITU della propria stazione, per {CQZ} e {ITUZ}: si riconoscono dal nominativo (cty.dat) e si possono correggere.</summary>
        public string CqZone { get; set; } = "";
        public string ItuZone { get; set; } = "";
        /// <summary>Quante volte è stato acceso il modo contest.</summary>
        public int ContestUses { get; set; }
        /// <summary>Primo avvio (con questa versione o successive): da qui si conta il mese per la finestra del contributo.</summary>
        public DateTime? FirstUseUtc { get; set; }
        /// <summary>Spuntato «Non mostrare più» nella finestra del contributo.</summary>
        public bool SupportHidden { get; set; }
        /// <summary>Avviso di fine sviluppo (1.2) già mostrato una volta.</summary>
        public bool EndNoticeShown { get; set; }
        /// <summary>La finestra del contributo compare all'accensione del contest dopo 5 usi o un mese di utilizzo, finché non si spunta «Non mostrare più».</summary>
        public bool SupportDue(DateTime nowUtc) => !SupportHidden && (ContestUses > 5 || (FirstUseUtc is { } f && nowUtc - f >= TimeSpan.FromDays(30)));
        /// <summary>Numeri tagliati nel progressivo in modo contest: 0 → T, 9 → N.</summary>
        public bool CutNumbers { get; set; } = true;
        /// <summary>La finestra della prima apertura (nominativo e radio) è già stata confermata.</summary>
        public bool FirstRunDone { get; set; }

        /// <summary>Il proprio nominativo; vuoto finché non lo si scrive alla prima apertura.</summary>
        public string MyCall { get; set; } = "";
        public string Call { get; set; } = "";
        public string Rst { get; set; } = "599";
        public int Nr { get; set; } = 1;
        public string Name { get; set; } = "";
        public List<CwMacro> Macros { get; set; } = DefaultMacros();

        public static List<CwMacro> DefaultMacros() => new()
        {
            new() { Name = "CQ", Text = "CQ CQ DE {MYCALL} {MYCALL} K" },
            new() { Name = "{MYCALL}", Text = "{MYCALL}" },
            new() { Name = "599", Text = "599 TU" },
            new() { Name = "73", Text = "TU 73 |SK|" },
            new() { Name = "Risposta", Text = "{CALL} DE {MYCALL} {MYCALL} K" },
            new() { Name = "Rapporto", Text = "{CALL} DE {MYCALL} TNX FER CALL UR RST {RST} {RST} = OP {NAME} = HW? {CALL} DE {MYCALL} K" },
            new() { Name = "AGN?", Text = "AGN?" },
            new() { Name = "QRZ?", Text = "QRZ? DE {MYCALL} K" },
            // secondo banco, Maiusc + F1…F8
            new() { Name = "TEST", Text = "TEST {MYCALL} {MYCALL}" },
            new() { Name = "Scambio", Text = "{CALL} 5NN {NR}" },
            new() { Name = "TU", Text = "TU" },
            new() { Name = "R", Text = "R" },
            new() { Name = "NR?", Text = "NR?" },
            new() { Name = "CALL?", Text = "CL?" },
            new() { Name = "QRL?", Text = "QRL?" },
            new() { Name = "Nome/QTH", Text = "{CALL} DE {MYCALL} = NAME {NAME} = HW? {CALL} DE {MYCALL} KN" },
        };

        /// <summary>Macro del contest: con il tasto Contest acceso prendono il posto di quelle normali (F1 CQ, F2 scambio, F3 TU per Invio).</summary>
        public List<CwMacro> ContestMacros { get; set; } = DefaultContestMacros();

        /// <summary>Le macro in uso adesso: quelle del contest con il tasto Contest acceso, se no quelle normali.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public List<CwMacro> ActiveMacros => ContestMode ? ContestMacros : Macros;

        public static List<CwMacro> DefaultContestMacros() => new()
        {
            new() { Name = "CQ", Text = "CQ TEST {MYCALL} {MYCALL}" },
            new() { Name = "Scambio", Text = "{CALL} 5NN {NR}" },
            new() { Name = "TU", Text = "TU {MYCALL}" },
            new() { Name = "{MYCALL}", Text = "{MYCALL}" },
            new() { Name = "Suo call", Text = "{CALL}" },
            new() { Name = "AGN?", Text = "AGN?" },
            new() { Name = "NR?", Text = "NR?" },
            new() { Name = "CALL?", Text = "CL?" },
            new() { Name = "NR", Text = "{NR} {NR}" },
            new() { Name = "5NN", Text = "5NN {NR}" },
            new() { Name = "QRZ?", Text = "QRZ? {MYCALL}" },
            new() { Name = "R", Text = "R" },
            new() { Name = "", Text = "" },
            new() { Name = "", Text = "" },
            new() { Name = "", Text = "" },
            new() { Name = "", Text = "" },
        };

        /// <summary>Nomi di partenza delle macro nella lingua scelta (quelli cambiati dall'utente restano com'erano).</summary>
        public void LocalizeMacroNames()
        {
            // nome in it, en, es, fr, ru, de
            var names = new[]
            {
                new[] { "Risposta", "Answer", "Respuesta", "Réponse", "Ответ", "Antwort" },
                new[] { "Rapporto", "Report", "Reporte", "Report", "Рапорт", "Rapport" },
                new[] { "Scambio", "Exchange", "Intercambio", "Échange", "Номер", "Austausch" },
                new[] { "Nome/QTH", "Name/QTH", "Nombre/QTH", "Nom/QTH", "Имя/QTH", "Name/QTH" },
                new[] { "Suo call", "His call", "Su indicativo", "Son indicatif", "Его позывной", "Sein Call" },
            };
            foreach (var m in Macros.Concat(ContestMacros))
                foreach (var n in names)
                    if (Array.IndexOf(n, m.Name) >= 0) m.Name = Lang.T(n[0], n[1], n[2], n[3], n[4], n[5]);
        }

        /// <summary>Macro in tutto: F1–F8 e Maiusc + F1–F8.</summary>
        public const int MacroCount = 16;

        /// <summary>Sostituisce {MYCALL}, {CALL}, {RST}, {NR} (tre cifre) e {NAME}.</summary>
        public string Expand(string text)
        {
            return (text ?? "")
                .Replace("{MYCALL}", MyCall, StringComparison.OrdinalIgnoreCase)
                .Replace("{CALL}", Call, StringComparison.OrdinalIgnoreCase)
                .Replace("{RST}", Rst, StringComparison.OrdinalIgnoreCase)
                .Replace("{NR}", SerialText(), StringComparison.OrdinalIgnoreCase)
                .Replace("{NAME}", Name, StringComparison.OrdinalIgnoreCase)
                .Replace("{CQZ}", CqZone, StringComparison.OrdinalIgnoreCase)
                .Replace("{ITUZ}", ItuZone, StringComparison.OrdinalIgnoreCase)
                .ToUpperInvariant();
        }

        // campi delle macro: (segnaposto interno, nome italiano, nome inglese, cambia a ogni QSO)
        // (segnaposto interno, nomi in it, en, es, fr, ru, de, cambia a ogni QSO)
        private static readonly (string token, string[] names, bool perQso)[] MacroFields =
        {
            ("{CALL}", new[] { "«NOMINATIVO»", "«CALL»", "«INDICATIVO»", "«INDICATIF»", "«ПОЗЫВНОЙ»", "«RUFZEICHEN»" }, true),
            ("{NR}", new[] { "«NUMERO»", "«SERIAL»", "«NÚMERO»", "«NUMÉRO»", "«НОМЕР»", "«NUMMER»" }, true),
            ("{MYCALL}", new[] { "«MIO NOMINATIVO»", "«MY CALL»", "«MI INDICATIVO»", "«MON INDICATIF»", "«МОЙ ПОЗЫВНОЙ»", "«MEIN RUFZEICHEN»" }, false),
            ("{NAME}", new[] { "«MIO NOME»", "«MY NAME»", "«MI NOMBRE»", "«MON NOM»", "«МОЁ ИМЯ»", "«MEIN NAME»" }, false),
            ("{RST}", new[] { "«RAPPORTO»", "«REPORT»", "«REPORTE»", "«REPORT»", "«РАПОРТ»", "«RAPPORT»" }, false),
            ("{CQZ}", new[] { "«ZONA CQ»", "«CQ ZONE»", "«ZONA CQ»", "«ZONE CQ»", "«ЗОНА CQ»", "«CQ-ZONE»" }, false),
            ("{ITUZ}", new[] { "«ZONA ITU»", "«ITU ZONE»", "«ZONA ITU»", "«ZONE ITU»", "«ЗОНА ITU»", "«ITU-ZONE»" }, false),
        };
        /// <summary>I due campi che cambiano a ogni QSO, come si vedono nell'editor delle macro (per i tasti «inserisci»).</summary>
        public static string CallField => Lang.T("«NOMINATIVO»", "«CALL»", "«INDICATIVO»", "«INDICATIF»", "«ПОЗЫВНОЙ»", "«RUFZEICHEN»");
        public static string SerialField => Lang.T("«NUMERO»", "«SERIAL»", "«NÚMERO»", "«NUMÉRO»", "«НОМЕР»", "«NUMMER»");

        private string FieldValue(string token) => token switch
        {
            "{MYCALL}" => MyCall, "{NAME}" => Name, "{RST}" => Rst, "{CQZ}" => CqZone, "{ITUZ}" => ItuZone, _ => "",
        };

        /// <summary>
        /// Testo di una macro come lo vede chi la modifica: i propri dati già scritti (nominativo, nome, rapporto, zone) e
        /// solo il nominativo del corrispondente e il numero progressivo come «NOMINATIVO» e «NUMERO».
        /// </summary>
        public string ToFriendly(string text)
        {
            text ??= "";
            foreach (var (token, n, perQso) in MacroFields)
            {
                string v = perQso ? "" : FieldValue(token);
                text = text.Replace(token, v.Length > 0 ? v : Lang.T(n[0], n[1], n[2], n[3], n[4], n[5]), StringComparison.OrdinalIgnoreCase);
            }
            return text;
        }

        /// <summary>Da quello che si è scritto nell'editor al testo salvato: i campi «…» tornano segnaposto e il proprio nominativo resta legato a ⚙.</summary>
        public string FromFriendly(string text)
        {
            text = (text ?? "").ToUpperInvariant();
            // prima i nomi lunghi («MIO NOMINATIVO» prima di «NOMINATIVO»)
            foreach (var (token, name) in MacroFields.SelectMany(f => f.names.Select(n => (f.token, n))).OrderByDescending(x => x.n.Length))
                text = text.Replace(name.ToUpperInvariant(), token, StringComparison.OrdinalIgnoreCase);
            if (MyCall.Length >= 3)
                text = System.Text.RegularExpressions.Regex.Replace(text, $@"(?<![A-Z0-9/]){System.Text.RegularExpressions.Regex.Escape(MyCall)}(?![A-Z0-9/])", "{MYCALL}");
            return text;
        }

        /// <summary>Il progressivo come si trasmette: tre cifre (001…999, poi 1000); in modo contest con i numeri tagliati 0 → T e 9 → N.</summary>
        public string SerialText()
        {
            string n = Math.Max(1, Nr).ToString("D3", System.Globalization.CultureInfo.InvariantCulture);
            return ContestMode && CutNumbers ? n.Replace('0', 'T').Replace('9', 'N') : n;
        }

        public static string Folder
        {
            get
            {
                string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create), Brand.SettingsFolder);
                Directory.CreateDirectory(f);
                return f;
            }
        }

        // WinX e WinY valgono NaN finché la finestra non è stata chiusa una volta: senza i letterali NaN
        // il salvataggio fallirebbe (in silenzio) fino alla prima chiusura
        private static readonly JsonSerializerOptions Json = new()
        {
            WriteIndented = true,
            NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals,
        };

        /// <summary>
        /// Sessione di questa copia di CWKey ("" = quella normale). Ogni sessione ha le sue impostazioni in
        /// «sessions/nome/settings.json», così sullo stesso PC possono girare più CWKey (per esempio più skimmer).
        /// </summary>
        public static string Session { get; set; } = "";

        /// <summary>Nome di sessione ripulito per cartelle e file (lettere, cifre, - e _; al massimo 24 caratteri).</summary>
        public static string SafeSession(string? name)
        {
            var sb = new System.Text.StringBuilder();
            foreach (char c in (name ?? "").Trim()) sb.Append(char.IsLetterOrDigit(c) || c is '-' or '_' ? c : c == ' ' ? '-' : '\0');
            string r = sb.ToString().Replace("\0", "").Trim('-');
            return r.Length > 24 ? r[..24] : r;
        }

        public static string SessionsFolder => Path.Combine(Folder, "sessions");

        /// <summary>Le sessioni già create (nomi delle cartelle).</summary>
        public static string[] Sessions()
        {
            try { return Directory.Exists(SessionsFolder) ? Directory.GetDirectories(SessionsFolder).Select(Path.GetFileName).Where(n => !string.IsNullOrEmpty(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray()! : Array.Empty<string>(); }
            catch { return Array.Empty<string>(); }
        }

        /// <summary>Il file delle impostazioni di questa copia: quello normale o quello della sessione.</summary>
        public static string SettingsFile
        {
            get
            {
                if (Session.Length == 0) return Path.Combine(Folder, "settings.json");
                string d = Path.Combine(SessionsFolder, Session);
                Directory.CreateDirectory(d);
                return Path.Combine(d, "settings.json");
            }
        }

        public static AppSettings Load(string? path = null)
        {
            bool defaultPath = path == null;
            // sessione nuova: parte dalle impostazioni normali (nominativo, macro, colori), con una porta spot sua
            bool newSession = false;
            if (defaultPath && Session.Length > 0 && !File.Exists(SettingsFile))
            {
                newSession = true;
                string main = Path.Combine(Folder, "settings.json");
                if (File.Exists(main)) { try { File.Copy(main, SettingsFile); } catch { } }
            }
            path ??= SettingsFile;
            // chi usava SunKeyMB1 (edizione a parte fino alla 0.6.5): al primo avvio di CWKey si riprendono le sue impostazioni, con la radio MB1
            bool fromMb1 = false;
            if (defaultPath && Brand.InheritSettingsFolder is string inherit && !File.Exists(path))
            {
                string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), inherit, "settings.json");
                if (File.Exists(old)) { try { File.Copy(old, path); } catch { } }
            }
            if (defaultPath && !Brand.IsMB1 && !File.Exists(path))
            {
                string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SunKeyMB1", "settings.json");
                if (File.Exists(old)) { try { File.Copy(old, path); fromMb1 = true; } catch { } }
            }
            AppSettings s = ReadOrBackup(path);
            if (fromMb1) { s.Radio = "mb1"; s.CatEnabled = true; }
            if (newSession) { s.SpotServerPort = FreeSpotPort(); s.WinX = double.NaN; s.WinY = double.NaN; }
            var def = DefaultMacros();
            while (s.Macros.Count < MacroCount) s.Macros.Add(def[s.Macros.Count]);
            if (s.Macros.Count > MacroCount) s.Macros.RemoveRange(MacroCount, s.Macros.Count - MacroCount);
            s.ContestMacros ??= DefaultContestMacros();
            var defC = DefaultContestMacros();
            while (s.ContestMacros.Count < MacroCount) s.ContestMacros.Add(defC[s.ContestMacros.Count]);
            if (s.ContestMacros.Count > MacroCount) s.ContestMacros.RemoveRange(MacroCount, s.ContestMacros.Count - MacroCount);
            if (s.SettingsVersion < 2)
            {
                // 0.2: con DeepCW lo skimmer trova e decodifica segnali più deboli (soglia da 8 a 5 dB)
                if (s.SkimmerDetectDb >= 8) s.SkimmerDetectDb = 5;
                s.SettingsVersion = 2;
            }
            if (s.SettingsVersion < 3)
            {
                // 0.3.0: in ricezione la radio non si tocca più (il decodificatore insegue la stazione da solo)
                s.AutoCenter = false;
                s.SettingsVersion = 3;
            }
            if (s.SettingsVersion < 4)
            {
                // 0.5.1: spot e 599 su SunKey e anche sul panorama di ExpertSDR3
                s.SpotsWhere = ShowBoth;
                s.Where599 = ShowBoth;
                s.SettingsVersion = 4;
            }
            s.FirstUseUtc ??= DateTime.UtcNow;
            s.PitchHz = Math.Clamp(s.PitchHz, 200, 1500);
            s.FilterHz = Math.Clamp(s.FilterHz, 25, 400);
            s.Threshold = Math.Clamp(s.Threshold, 0.25, 0.75);
            s.TxWpm = Math.Clamp(s.TxWpm, 5, 60);
            s.PttDelayMs = Math.Clamp(s.PttDelayMs, 0, 1000);
            s.XitHz = Math.Clamp(s.XitHz, -MaxXitHz, MaxXitHz);
            s.LogFormat = Math.Clamp(s.LogFormat, 0, 2);
            s.SpotsWhere = Math.Clamp(s.SpotsWhere, 0, 2);
            s.Where599 = Math.Clamp(s.Where599, 0, 2);
            s.BackgroundOpacity = Math.Clamp(s.BackgroundOpacity, 0.15, 1);
            s.WaterfallWhite = Math.Clamp(s.WaterfallWhite, 0, 100);
            s.WaterfallHeight = Math.Clamp(s.WaterfallHeight, 60, 600);
            if (s.UiScale != 0) s.UiScale = Math.Clamp(s.UiScale, 0.8, 3);
            if (s.IqRate is not (48000 or 96000 or 192000)) s.IqRate = 96000;
            return s;
        }

        /// <summary>La prima porta spot (da 7301) che nessuna altra sessione usa già.</summary>
        private static int FreeSpotPort()
        {
            var used = new System.Collections.Generic.HashSet<int>();
            foreach (var f in new[] { Path.Combine(Folder, "settings.json") }.Concat(Sessions().Select(n => Path.Combine(SessionsFolder, n, "settings.json"))))
            {
                try { if (File.Exists(f) && JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(f), Json) is { } o) used.Add(o.SpotServerPort); } catch { }
            }
            used.Add(7300);
            int p = 7301;
            while (used.Contains(p)) p++;
            return p;
        }

        public void Save(string? path = null)
        {
            path ??= SettingsFile;
            try
            {
                lock (SaveLock)
                {
                    // prima tutto in un file a parte, fino al disco; poi prende il posto di quello buono, che resta come .bak:
                    // se il PC si spegne a metà le impostazioni di prima ci sono ancora
                    string tmp = path + ".tmp";
                    using (var f = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        JsonSerializer.Serialize(f, this, Json);
                        f.Flush(flushToDisk: true);
                    }
                    if (File.Exists(path)) File.Replace(tmp, path, path + ".bak", ignoreMetadataErrors: true);
                    else File.Move(tmp, path);
                }
            }
            catch { }
        }

        private static readonly object SaveLock = new();

        /// <summary>Cosa è successo leggendo le impostazioni (file rovinato, copia di riserva), o null se tutto bene.</summary>
        public static string? LoadWarning { get; private set; }

        /// <summary>Il file delle impostazioni; se è rovinato si mette da parte (.bad) e si usa la copia di riserva (.bak).</summary>
        private static AppSettings ReadOrBackup(string path)
        {
            LoadWarning = null;
            string bak = path + ".bak";
            string? why = null;
            if (File.Exists(path))
            {
                if (TryRead(path, out why) is { } ok) return ok;
                try { File.Copy(path, path + ".bad", true); File.Delete(path); } catch { }
            }
            else if (!File.Exists(bak)) return new();   // primo avvio
            else why = Lang.T("il file non c'è", "the file is missing");
            if (File.Exists(bak) && TryRead(bak, out _) is { } old)
            {
                LoadWarning = Lang.T($"Impostazioni non leggibili ({why}): uso la copia di riserva", $"Settings not readable ({why}): using the backup copy");
                try { File.Copy(bak, path, true); } catch { }
                return old;
            }
            LoadWarning = Lang.T($"Impostazioni non leggibili ({why}) e nessuna copia di riserva: si riparte da quelle di serie", $"Settings not readable ({why}) and no backup copy: starting from the defaults");
            return new();
        }

        private static AppSettings? TryRead(string path, out string? why)
        {
            why = null;
            for (int i = 0; ; i++)
            {
                try
                {
                    if (JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) is { } s) return s;
                    why = Lang.T("file vuoto", "empty file");
                    return null;
                }
                catch (IOException ex) when (i < 5) { why = ex.Message; System.Threading.Thread.Sleep(100); }   // occupato (antivirus, copia): si riprova
                catch (Exception ex) { why = ex.Message; return null; }
            }
        }
    }
}
