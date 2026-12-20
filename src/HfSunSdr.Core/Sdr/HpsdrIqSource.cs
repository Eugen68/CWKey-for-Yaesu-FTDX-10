// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// IQ da un ricevitore HPSDR (protocollo 1, «Metis»): TRX-duo e Red Pitaya con i programmi di Pavel Demin / fventuri.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using HfSunSdr.Rig;

namespace HfSunSdr.Sdr
{
    /// <summary>Un ricevitore HPSDR che ha risposto alla ricerca, con il protocollo con cui ha risposto (1 o 2).</summary>
    public sealed record HpsdrDevice(IPAddress Address, string Mac, int CodeVersion, int BoardId, string Kind, bool Busy, int Protocol = 1)
    {
        /// <summary>«TRX-duo / Red Pitaya 192.168.1.100», «Hermes 192.168.1.20»…</summary>
        public string Name => Protocol == 2 ? $"{Kind} {Address} (P2)" : $"{Kind} {Address}";
    }

    /// <summary>
    /// IQ da un ricevitore HPSDR con il protocollo 1 (openHPSDR «Metis»): il TRX-duo e il Red Pitaya con l'applicazione
    /// «SDR receiver/transceiver compatible with HPSDR» (Pavel Demin, fventuri). Solo ricezione: un ricevitore (RX1, ADC 1)
    /// a 48, 96, 192 o 384 kHz, accordato dal programma come l'SDRplay; il bit MOX non si accende mai.
    /// <para>
    /// Rete: UDP porta 1024. Si cerca il dispositivo (EF FE 02), si mandano le impostazioni nei pacchetti EP2
    /// (EF FE 01 02, due blocchi da 512 byte con C0…C4), si avvia l'IQ (EF FE 04 01) e arrivano i pacchetti EP6
    /// (EF FE 01 06, due blocchi da 512 byte con 63 campioni I/Q a 24 bit). Le impostazioni si ripetono ogni 50 ms.
    /// </para>
    /// <para>
    /// Protocollo 2 (openHPSDR «nuovo», applicazione «SDR receiver compatible with HPSDR Protocol 2» del TRX-duo): ricerca
    /// sulla 1024 (60 byte, byte 4 = 2), pacchetto generale sulla 1024, DDC (attivazione e frequenza di campionamento)
    /// sulla 1025, alta priorità (avvio e frequenza come parola di fase a 122,88 MHz) sulla 1027; l'IQ arriva dalla porta
    /// 1035 in pacchetti da 238 campioni a 24 bit. Il ricevitore smette dopo 1 s senza comandi: si ripetono ogni 50 ms.
    /// Si usa il protocollo con cui il dispositivo risponde alla ricerca.
    /// </para>
    /// </summary>
    public sealed class HpsdrIqSource : ITunableIqSource
    {
        public const int Port = 1024;
        /// <summary>Campioni I/Q in un blocco da 512 byte con un solo ricevitore (8 byte: I 24 bit, Q 24 bit, microfono 16 bit).</summary>
        public const int SamplesPerFrame = 63;
        /// <summary>Senza IQ da tanto tempo si rimanda l'avvio (l'applicazione sul dispositivo può essere stata riavviata).</summary>
        public const int RestartAfterMs = 2000;
        /// <summary>Protocollo 2: porte del dispositivo (comandi generali, DDC, alta priorità, IQ del DDC 0).</summary>
        public const int P2General = 1024, P2Ddc = 1025, P2HighPriority = 1027, P2Iq0 = 1035;
        /// <summary>Protocollo 2: il client dà la frequenza come parola di fase per un orologio di 122,88 MHz.</summary>
        public const double P2Clock = 122_880_000;
        private int _protocol = 1;
        /// <summary>Protocollo voluto: 0 = quello con cui risponde, 1 o 2 (decide anche quale applicazione avviare sul TRX-duo).</summary>
        public int PreferredProtocol { get; init; }
        /// <summary>Protocollo in uso (1 o 2) dopo <see cref="Start"/>.</summary>
        public int Protocol => _protocol;

        private readonly string _host;
        private readonly int _rateCode;
        private readonly object _sendLock = new();
        private Socket? _sock;
        private IPEndPoint? _dev;
        private Thread? _rx;
        private volatile bool _stop;
        private uint _txSeq;
        private long _center;
        private readonly float[] _buf = new float[2 * 256];

        /// <param name="rate">Frequenza di campionamento voluta (si usa la più vicina tra 48, 96, 192 e 384 kHz).</param>
        /// <param name="host">Indirizzo del dispositivo; vuoto = lo si cerca in rete.</param>
        public HpsdrIqSource(int rate, string host = "")
        {
            _rateCode = RateCode(rate);
            _host = (host ?? "").Trim();
        }

        public event Action<float[], int, int>? Iq;
        public event Action<string>? Log;

        public string Name { get; private set; } = "HPSDR";
        /// <summary>48, 96, 192 o 384 kHz; con il protocollo 2 al più 192 kHz (l'applicazione del TRX-duo non va oltre).</summary>
        public int SampleRate => 48000 << (_protocol == 2 ? Math.Min(_rateCode, 2) : _rateCode);
        public long CenterHz => Interlocked.Read(ref _center);
        /// <summary>Il dispositivo trovato (null prima di <see cref="Start"/>).</summary>
        public HpsdrDevice? Device { get; private set; }
        /// <summary>Pacchetti IQ persi (numeri di sequenza saltati).</summary>
        public long Lost { get; private set; }
        /// <summary>Volte in cui il dispositivo ha segnalato il convertitore saturo.</summary>
        public long Overloads { get; private set; }
        /// <summary>Convertitore saturo nell'ultimo pacchetto.</summary>
        public bool Overloaded { get; private set; }

        // ------------------------------------------------------------------ protocollo (puro, provato nei test)

        /// <summary>48 kHz → 0, 96 → 1, 192 → 2, 384 → 3 (la più vicina, mai oltre 384 kHz).</summary>
        public static int RateCode(int rate) => rate >= 288000 ? 3 : rate >= 144000 ? 2 : rate >= 72000 ? 1 : 0;

        /// <summary>Configurazione (C0 = 0): frequenza di campionamento, un ricevitore, duplex. Mai MOX.</summary>
        public static byte[] ConfigWord(int rateCode) => new byte[] { 0x00, (byte)(rateCode & 3), 0x00, 0x00, 0x04 };

        /// <summary>Frequenza di RX1 in Hz (C0 = 0x04). Mai MOX.</summary>
        public static byte[] Rx1FreqWord(long hz)
        {
            uint f = (uint)Math.Clamp(hz, 0, uint.MaxValue);
            return new byte[] { 0x04, (byte)(f >> 24), (byte)(f >> 16), (byte)(f >> 8), (byte)f };
        }

        /// <summary>Pacchetto EP2 (1032 byte) con due parole di comando; i campioni audio/TX restano a zero.</summary>
        public static byte[] Ep2Packet(uint seq, byte[] cc1, byte[] cc2)
        {
            var p = new byte[1032];
            p[0] = 0xEF; p[1] = 0xFE; p[2] = 0x01; p[3] = 0x02;
            p[4] = (byte)(seq >> 24); p[5] = (byte)(seq >> 16); p[6] = (byte)(seq >> 8); p[7] = (byte)seq;
            for (int f = 0; f < 2; f++)
            {
                int o = 8 + 512 * f;
                p[o] = p[o + 1] = p[o + 2] = 0x7F;
                var cc = f == 0 ? cc1 : cc2;
                for (int k = 0; k < 5; k++) p[o + 3 + k] = cc[k];
                p[o + 3] &= 0xFE;   // MOX sempre spento: questo programma non trasmette mai con l'SDR
            }
            return p;
        }

        /// <summary>Ricerca (EF FE 02 e 60 zeri).</summary>
        public static byte[] DiscoveryPacket()
        {
            var p = new byte[63];
            p[0] = 0xEF; p[1] = 0xFE; p[2] = 0x02;
            return p;
        }

        /// <summary>Avvio (EF FE 04 01: solo IQ) e arresto (EF FE 04 00).</summary>
        public static byte[] StartStopPacket(bool start)
        {
            var p = new byte[64];
            p[0] = 0xEF; p[1] = 0xFE; p[2] = 0x04; p[3] = (byte)(start ? 0x01 : 0x00);
            return p;
        }

        /// <summary>La risposta alla ricerca (EF FE 02 libero / 03 occupato, MAC, versione, tipo di scheda); null se non lo è.</summary>
        public static HpsdrDevice? ParseDiscovery(ReadOnlySpan<byte> d, IPAddress from)
        {
            if (d.Length < 11 || d[0] != 0xEF || d[1] != 0xFE || (d[2] != 0x02 && d[2] != 0x03)) return null;
            string mac = string.Join(":", new[] { d[3], d[4], d[5], d[6], d[7], d[8] }.Select(b => b.ToString("X2")));
            int board = d[10];
            string kind = board switch { 0 => "Metis", 1 => "Hermes", 2 => "Griffin", 4 => "Angelia", 5 => "Orion", 6 => "Hermes Lite", 10 => "Orion II", _ => $"HPSDR ({board})" };
            // le applicazioni di Pavel Demin per Red Pitaya / TRX-duo si presentano come Hermes con «R_PITAYA» dopo
            if (d.Length >= 19 && Encoding.ASCII.GetString(d.Slice(11, 8)) == "R_PITAYA") kind = "TRX-duo / Red Pitaya";
            return new HpsdrDevice(from, mac, d[9], board, kind, d[2] == 0x03);
        }

        /// <summary>
        /// Un pacchetto EP6 con un ricevitore: 126 coppie I/Q in <paramref name="dest"/> (I, Q alternati, ±1). Q si
        /// inverte: con I + jQ come arrivano le frequenze escono a specchio. Restituisce le coppie scritte (0 se il
        /// pacchetto non è IQ) e, in <paramref name="overload"/>, se il convertitore era saturo.
        /// </summary>
        public static int ParseEp6(ReadOnlySpan<byte> d, Span<float> dest, out uint seq, out bool overload)
        {
            seq = 0; overload = false;
            if (d.Length < 1032 || d[0] != 0xEF || d[1] != 0xFE || d[2] != 0x01 || d[3] != 0x06) return 0;
            seq = (uint)(d[4] << 24 | d[5] << 16 | d[6] << 8 | d[7]);
            const float k = 1f / 8388608f;
            int n = 0;
            for (int f = 0; f < 2; f++)
            {
                var fr = d.Slice(8 + 512 * f, 512);
                if (fr[0] != 0x7F || fr[1] != 0x7F || fr[2] != 0x7F) continue;
                if ((fr[3] & 0xF8) == 0x00 && (fr[4] & 0x01) != 0) overload = true;   // C0 = 0: C1 bit 0 = ADC saturo
                for (int s = 0; s < SamplesPerFrame; s++)
                {
                    int o = 8 + 8 * s;
                    int i = (fr[o] << 24 | fr[o + 1] << 16 | fr[o + 2] << 8) >> 8;
                    int q = (fr[o + 3] << 24 | fr[o + 4] << 16 | fr[o + 5] << 8) >> 8;
                    dest[2 * n] = i * k;
                    dest[2 * n + 1] = -q * k;
                    n++;
                }
            }
            return n;
        }

        // ------------------------------------------------------------------ protocollo 2

        /// <summary>Ricerca del protocollo 2: 60 byte, byte 4 = 2 (non comincia con EF FE).</summary>
        public static byte[] DiscoveryPacket2() { var p = new byte[60]; p[4] = 0x02; return p; }

        /// <summary>Risposta alla ricerca del protocollo 2 (60 byte: byte 4 = 2 libero / 3 occupato, MAC 5–10, scheda 11, versione 13).</summary>
        public static HpsdrDevice? ParseDiscovery2(ReadOnlySpan<byte> d, IPAddress from)
        {
            if (d.Length < 60 || d[0] != 0 || d[1] != 0 || d[2] != 0 || d[3] != 0 || (d[4] != 0x02 && d[4] != 0x03)) return null;
            string mac = string.Join(":", d.Slice(5, 6).ToArray().Select(b => b.ToString("X2")));
            int board = d[11];
            string kind = board switch { 0 => "Atlas", 1 => "Hermes", 2 => "Hermes II", 3 => "Angelia", 4 => "Orion", 5 => "Orion II", 6 => "Hermes Lite", 10 => "Saturn", _ => $"HPSDR ({board})" };
            // il TRX-duo con l'applicazione di fventuri si presenta come Angelia; le schede Red Pitaya hanno il MAC 00:26:32
            if (mac.StartsWith("00:26:32")) kind = "TRX-duo / Red Pitaya";
            return new HpsdrDevice(from, mac, d[13], board, kind, d[4] == 0x03, 2);
        }

        /// <summary>Pacchetto generale (60 byte, byte 4 = 0): apre la sessione; panoramica larga spenta.</summary>
        public static byte[] General2() => new byte[60];

        /// <summary>DDC (1444 byte per la 1025): solo il DDC 0, dall'ADC 0, alla frequenza data, 24 bit.</summary>
        public static byte[] Ddc2(int rate)
        {
            var p = new byte[1444];
            p[4] = 2;                                    // convertitori nella scheda
            p[7] = 0x01;                                 // DDC attivi: solo il DDC 0
            int khz = rate / 1000;
            p[17] = 0; p[18] = (byte)(khz >> 8); p[19] = (byte)khz; p[22] = 24;
            return p;
        }

        /// <summary>Alta priorità (1444 byte per la 1027): avvio (byte 4 bit 0) e frequenza del DDC 0 come parola di fase. Mai PTT.</summary>
        public static byte[] HighPriority2(bool run, long hz)
        {
            var p = new byte[1444];
            p[4] = (byte)(run ? 0x01 : 0x00);            // bit 1 (PTT) sempre spento
            uint pw = (uint)Math.Clamp(Math.Round(Math.Max(0, hz) * 4294967296.0 / P2Clock), 0, uint.MaxValue);
            p[9] = (byte)(pw >> 24); p[10] = (byte)(pw >> 16); p[11] = (byte)(pw >> 8); p[12] = (byte)pw;
            return p;
        }

        /// <summary>
        /// IQ del protocollo 2 (dalla porta 1035): numero di sequenza, 8 byte di tempo, bit per campione, campioni, poi
        /// I e Q a 24 bit. Come nel protocollo 1 lo spettro arriva rovesciato: Q si inverte.
        /// </summary>
        public static int ParseIq2(ReadOnlySpan<byte> d, Span<float> dest, out uint seq)
        {
            seq = 0;
            if (d.Length < 16) return 0;
            seq = (uint)(d[0] << 24 | d[1] << 16 | d[2] << 8 | d[3]);
            int bits = d[12] << 8 | d[13], n = d[14] << 8 | d[15];
            if (bits != 24 || n <= 0 || d.Length < 16 + 6 * n || dest.Length < 2 * n) return 0;
            const float k = 1f / 8388608f;
            for (int s = 0; s < n; s++)
            {
                int o = 16 + 6 * s;
                int i = (d[o] << 24 | d[o + 1] << 16 | d[o + 2] << 8) >> 8;
                int q = (d[o + 3] << 24 | d[o + 4] << 16 | d[o + 5] << 8) >> 8;
                dest[2 * s] = i * k;
                dest[2 * s + 1] = -q * k;
            }
            return n;
        }

        // ------------------------------------------------------------------ rete

        /// <summary>
        /// Cerca i ricevitori HPSDR: all'indirizzo dato, oppure in broadcast su ogni scheda di rete (anche un cavo
        /// diretto PC ↔ TRX-duo, che non è la rete «principale» del PC).
        /// </summary>
        public static List<HpsdrDevice> Discover(string host = "", int timeoutMs = 800)
        {
            var found = new List<HpsdrDevice>();
            var targets = new List<(IPAddress local, IPEndPoint to)>();
            if (host.Length > 0)
            {
                var a = IPAddress.TryParse(host, out var ip) ? ip : Dns.GetHostAddresses(host)[0];
                targets.Add((IPAddress.Any, new IPEndPoint(a, Port)));
            }
            else
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork || ua.IPv4Mask == null) continue;
                        byte[] ip = ua.Address.GetAddressBytes(), m = ua.IPv4Mask.GetAddressBytes();
                        if (ip[0] == 169 && ip[1] == 254 && ni.NetworkInterfaceType != NetworkInterfaceType.Ethernet) continue;
                        var bc = new byte[4];
                        for (int i = 0; i < 4; i++) bc[i] = (byte)(ip[i] | ~m[i]);
                        targets.Add((ua.Address, new IPEndPoint(new IPAddress(bc), Port)));
                    }
                }
            }
            var socks = new List<Socket>();
            try
            {
                foreach (var (local, to) in targets)
                {
                    try
                    {
                        var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { EnableBroadcast = true };
                        s.Bind(new IPEndPoint(local, 0));
                        s.SendTo(DiscoveryPacket(), to);
                        s.SendTo(DiscoveryPacket2(), to);   // la stessa porta 1024: risponde chi parla il protocollo 2
                        socks.Add(s);
                    }
                    catch (SocketException) { }
                }
                var until = Environment.TickCount64 + timeoutMs;
                var buf = new byte[2048];
                while (socks.Count > 0 && Environment.TickCount64 < until)
                {
                    var ready = new List<Socket>(socks);
                    Socket.Select(ready, null, null, (int)Math.Max(1000, (until - Environment.TickCount64) * 1000));
                    foreach (var s in ready)
                    {
                        EndPoint ep = new IPEndPoint(IPAddress.Any, 0);
                        int n;
                        try { n = s.ReceiveFrom(buf, ref ep); } catch (SocketException) { continue; }
                        var from = ((IPEndPoint)ep).Address;
                        if ((ParseDiscovery(buf.AsSpan(0, n), from) ?? ParseDiscovery2(buf.AsSpan(0, n), from)) is { } d && !found.Exists(x => x.Address.Equals(d.Address)))
                            found.Add(d);
                    }
                }
            }
            finally { foreach (var s in socks) s.Dispose(); }
            return found;
        }

        /// <summary>Applicazione del TRX-duo (red-pitaya-notes, scheda 125 MHz) che parla HPSDR protocollo 1, solo ricezione.</summary>
        public const string TrxDuoApp = "sdr_receiver_hpsdr_125M";
        /// <summary>La stessa per il protocollo 2 (8 DDC, 48/96/192 kHz).</summary>
        public const string TrxDuoApp2 = "sdr_receiver_hpsdr2_125M";
        private static readonly Dictionary<string, long> AppTried = new();

        /// <summary>
        /// Il TRX-duo risponde in HPSDR solo se gira l'applicazione giusta, che si sceglie dalla sua pagina web: ogni voce
        /// del menu è un indirizzo (http://indirizzo/sdr_receiver_hpsdr_125M/) e aprirlo la avvia. Se all'indirizzo
        /// scelto non risponde nessuno, la si avvia così e si aspetta che risponda (al più 15 s). Al più una volta al minuto
        /// per indirizzo, perché ogni tentativo di riconnessione non la riavvii di nuovo.
        /// </summary>
        private List<HpsdrDevice> StartTrxDuoApp()
        {
            var none = new List<HpsdrDevice>();
            if (_host.Length == 0) return none;
            long now = Environment.TickCount64;
            lock (AppTried)
            {
                if (AppTried.TryGetValue(_host, out long last) && now - last < 60000) return none;
                AppTried[_host] = now;
            }
            try
            {
                using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                using var r = http.GetAsync($"http://{_host}/{(PreferredProtocol == 2 ? TrxDuoApp2 : TrxDuoApp)}/").GetAwaiter().GetResult();
                if (!r.IsSuccessStatusCode) { Say(Lang.T($"{_host}: la pagina dell'applicazione HPSDR risponde {(int)r.StatusCode}", $"{_host}: the HPSDR application page answers {(int)r.StatusCode}")); return none; }
            }
            catch (Exception ex)
            {
                Say(Lang.T($"{_host}: la pagina web non risponde ({ex.Message})", $"{_host}: the web page does not answer ({ex.Message})"));
                return none;
            }
            string app = PreferredProtocol == 2 ? "SDR receiver compatible with HPSDR Protocol 2" : "SDR receiver compatible with HPSDR";
            Say(Lang.T($"{_host}: avviata l'applicazione «{app}» del TRX-duo", $"{_host}: started the TRX-duo \"{app}\" application"));
            for (int i = 0; i < 15; i++)
            {
                Thread.Sleep(1000);
                var l = Discover(_host);
                if (l.Count > 0) return l;
            }
            return none;
        }

        public void Start()
        {
            if (_sock != null) return;
            var all = Discover(_host);
            var list = all;
            // un protocollo scelto e il TRX-duo risponde con l'altro: si avvia l'applicazione giusta. Ma dopo
            // un'applicazione del protocollo 2 il firmware del TRX-duo non carica più nessun'altra applicazione fino al
            // riavvio (il trasferimento DMA si bloccherebbe): dal 2 all'1 non si passa, si resta sul 2 e lo si dice
            if (PreferredProtocol is 1 or 2) list = all.FindAll(d => d.Protocol == PreferredProtocol);
            bool p2Running = all.Exists(d => d.Protocol == 2);
            if (list.Count == 0 && !(PreferredProtocol == 1 && p2Running)) list = StartTrxDuoApp();
            if (PreferredProtocol is 1 or 2 && list.Count > 0) list = list.FindAll(d => d.Protocol == PreferredProtocol);
            if (list.Count == 0 && all.Count > 0)
            {
                list = all;
                if (PreferredProtocol == 1 && p2Running)
                    Say(Lang.T("Il TRX-duo ha l'applicazione del protocollo 2: per tornare al protocollo 1 va spento e riacceso (il suo firmware non cambia applicazione dopo il protocollo 2). Intanto si usa il protocollo 2",
                        "The TRX-duo runs the protocol 2 application: to go back to protocol 1 it must be switched off and on (its firmware does not change application after protocol 2). Meanwhile protocol 2 is used"));
            }
            var dev = list.Find(d => !d.Busy) ?? (list.Count > 0 ? list[0] : null);
            if (dev == null)
                throw new InvalidOperationException(_host.Length > 0
                    ? Lang.T($"nessun ricevitore HPSDR risponde a {_host}: sul TRX-duo avvia l'applicazione «SDR receiver compatible with HPSDR»", $"no HPSDR receiver answers at {_host}: on the TRX-duo start the \"SDR receiver compatible with HPSDR\" application")
                    : Lang.T("nessun ricevitore HPSDR trovato in rete: sul TRX-duo avvia l'applicazione «SDR receiver compatible with HPSDR», oppure scrivi il suo indirizzo in ⚙ › Connessione e CWKey la avvia da solo",
                        "no HPSDR receiver found on the network: on the TRX-duo start the \"SDR receiver compatible with HPSDR\" application, or write its address in ⚙ › Connection and CWKey starts it by itself"));
            if (dev.Busy) Say(Lang.T($"{dev.Name} risulta occupato da un altro programma: provo lo stesso", $"{dev.Name} is busy with another program: trying anyway"));
            Device = dev;
            Name = dev.Name;
            _protocol = dev.Protocol;
            _dev = new IPEndPoint(dev.Address, Port);
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp) { ReceiveBufferSize = 4 << 20, ReceiveTimeout = 100 };
            s.Bind(new IPEndPoint(IPAddress.Any, 0));
            _sock = s;
            _stop = false;
            SendSettings();
            SendSettings();
            if (_protocol == 1) Send(StartStopPacket(true));
            _rx = new Thread(Receive) { IsBackground = true, Name = "HPSDR IQ", Priority = ThreadPriority.AboveNormal };
            _rx.Start();
            Say(Lang.T($"HPSDR: {dev.Name}, MAC {dev.Mac}, versione {dev.CodeVersion}, protocollo {_protocol}, IQ a {SampleRate / 1000} kHz", $"HPSDR: {dev.Name}, MAC {dev.Mac}, version {dev.CodeVersion}, protocol {_protocol}, IQ at {SampleRate / 1000} kHz"));
            if (_protocol == 2 && _rateCode > 2) Say(Lang.T("HPSDR protocollo 2: al più 192 kHz", "HPSDR protocol 2: 192 kHz at most"));
        }

        public void Tune(long hz)
        {
            if (hz <= 0) return;
            Interlocked.Exchange(ref _center, hz);
            if (_sock != null) SendSettings();
        }

        private long _p2Slow;

        private void SendSettings()
        {
            if (_protocol == 1) { Send(Ep2Packet(_txSeq++, ConfigWord(_rateCode), Rx1FreqWord(CenterHz))); return; }
            // protocollo 2: la frequenza e l'avvio a ogni giro; il resto (sessione, DDC) ogni mezzo secondo. Un pacchetto
            // vuoto verso la porta 1035 apre il firewall di Windows all'IQ che arriva da lì (risponde a chi gli ha scritto)
            long now = Environment.TickCount64;
            if (now - _p2Slow >= 500)
            {
                _p2Slow = now;
                Send(General2(), P2General);
                Send(Ddc2(SampleRate), P2Ddc);
                Send(new byte[4], P2Iq0);
            }
            Send(HighPriority2(true, CenterHz), P2HighPriority);
        }

        private void Send(byte[] p, int port = 0)
        {
            lock (_sendLock)
            {
                var s = _sock; var to = _dev;
                if (s == null || to == null) return;
                try { s.SendTo(p, port == 0 ? to : new IPEndPoint(to.Address, port)); } catch (Exception) { }
            }
        }

        private void Receive()
        {
            var buf = new byte[2048];
            long lastSettings = Environment.TickCount64, lastIq = Environment.TickCount64, lastLostSay = 0, lostSaid = 0, lastOvlSay = 0, ovlSaid = 0;
            uint? last = null;
            while (!_stop)
            {
                var s = _sock;
                if (s == null) break;
                int n = 0;
                EndPoint from = new IPEndPoint(IPAddress.Any, 0);
                try { n = s.ReceiveFrom(buf, ref from); }
                catch (SocketException ex) when (ex.SocketErrorCode == SocketError.TimedOut) { }
                catch (Exception) { if (_stop) break; }
                long now = Environment.TickCount64;
                // le impostazioni (centro, frequenza di campionamento) ogni 50 ms: un riavvio del dispositivo le riprende
                if (now - lastSettings >= 50) { lastSettings = now; SendSettings(); }
                if (now - lastIq > RestartAfterMs)
                {
                    lastIq = now; last = null;
                    if (_protocol == 1) Send(StartStopPacket(true)); else { _p2Slow = 0; SendSettings(); }
                }
                if (n <= 0) continue;
                int pairs; uint seq; bool ovl = false;
                if (_protocol == 1) pairs = ParseEp6(buf.AsSpan(0, n), _buf, out seq, out ovl);
                else if (from is IPEndPoint fe && fe.Port == P2Iq0) pairs = ParseIq2(buf.AsSpan(0, n), _buf, out seq);
                else continue;   // stato (1025) e altro: non servono
                if (pairs == 0) continue;
                lastIq = now;
                if (last is uint l && seq != l + 1) Lost += Math.Max(1, (long)(seq - l - 1));
                last = seq;
                Overloaded = ovl;
                if (ovl) Overloads++;
                if (Lost != lostSaid && now - lastLostSay > 10_000)
                {
                    Say(Lang.T($"HPSDR: {Lost - lostSaid} pacchetti IQ persi (rete o PC lento)", $"HPSDR: {Lost - lostSaid} IQ packets lost (network or slow PC)"));
                    lostSaid = Lost; lastLostSay = now;
                }
                if (Overloads != ovlSaid && now - lastOvlSay > 10_000)
                {
                    Say(Lang.T($"HPSDR: convertitore saturo ({Overloads - ovlSaid} volte): segnale troppo forte, metti un attenuatore", $"HPSDR: converter overload ({Overloads - ovlSaid} times): signal too strong, add an attenuator"));
                    ovlSaid = Overloads; lastOvlSay = now;
                }
                try { Iq?.Invoke(_buf, pairs, SampleRate); } catch (Exception) { }
            }
        }

        public void Stop()
        {
            if (_sock == null) return;
            if (_protocol == 1) Send(StartStopPacket(false)); else Send(HighPriority2(false, CenterHz), P2HighPriority);
            _stop = true;
            _rx?.Join(1000);
            _rx = null;
            lock (_sendLock) { _sock?.Dispose(); _sock = null; }
        }

        public void Dispose() => Stop();

        private void Say(string m) { try { Log?.Invoke(m); } catch { } }
    }
}
