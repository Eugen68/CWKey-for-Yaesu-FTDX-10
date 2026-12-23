// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Globalization;
using System.Text;

namespace HfSunSdr.Yaesu
{
    /// <summary>Una radio di OmniRig (Rig1 o Rig2), con i valori e le costanti dell'interfaccia OmniRigX.</summary>
    public interface IOmniRig
    {
        /// <summary>0 non configurata, 1 spenta, 2 porta occupata, 3 non risponde, 4 collegata.</summary>
        int Status { get; }
        string StatusStr { get; }
        string RigType { get; }
        int Freq { get; }
        int FreqA { get; set; }
        int FreqB { get; set; }
        int Mode { get; set; }
        int Split { get; set; }
        int Tx { get; set; }
        int Pitch { get; }
        /// <summary>VFO in ricezione e in trasmissione (PM_VFO…).</summary>
        int Vfo { get; set; }
        /// <summary>Comando CAT grezzo, senza risposta attesa.</summary>
        void SendCustomCommand(string command);
    }

    /// <summary>
    /// CAT attraverso OmniRig (Windows): OmniRig tiene la porta della radio e la divide tra più programmi
    /// (CW Skimmer, SDRuno, il programma di log e CWKey). Per <see cref="YaesuClient"/> sembra una porta CAT:
    /// le domande su frequenza, modo, split e TX si rispondono con le proprietà di OmniRig, gli altri comandi
    /// (velocità del keyer, memoria del keyer, XIT) passano alla radio così come sono.
    /// </summary>
    public sealed class OmniRigLink : ICatLink
    {
        // costanti di OmniRig (OmniRig.tlb, RigParamX)
        // la prima lettera è il VFO di ricezione, la seconda quello di trasmissione
        public const int PM_VFOAA = 0x80, PM_VFOAB = 0x100, PM_VFOBA = 0x200, PM_VFOBB = 0x400, PM_VFOA = 0x800, PM_VFOB = 0x1000;
        public const int PM_SPLITON = 0x00008000, PM_SPLITOFF = 0x00010000;
        public const int PM_RX = 0x00200000, PM_TX = 0x00400000;
        public const int PM_CW_U = 0x00800000, PM_CW_L = 0x01000000, PM_SSB_U = 0x02000000, PM_SSB_L = 0x04000000;
        public const int PM_DIG_U = 0x08000000, PM_DIG_L = 0x10000000, PM_AM = 0x20000000, PM_FM = 0x40000000;
        public const int ST_ONLINE = 4;

        private readonly IOmniRig _rig;
        private readonly object _lock = new();
        private int _ks, _xt = -1;
        public event Action<string>? Received;
        public int RigNumber { get; }

        public OmniRigLink(IOmniRig rig, int rigNumber = 1)
        {
            _rig = rig;
            RigNumber = rigNumber;
        }

        /// <summary>Apre OmniRig (deve essere installato) e prende Rig1 o Rig2.</summary>
        public static OmniRigLink Open(int rigNumber) => new(ComOmniRig.Create(rigNumber), rigNumber);

        public string NoReplyHint
        {
            get
            {
                string st;
                try { st = _rig.StatusStr; } catch (Exception ex) { st = ex.Message; }
                return Lang.T($"OmniRig Rig{RigNumber}: {st} (controlla la configurazione in OmniRig)", $"OmniRig Rig{RigNumber}: {st} (check the OmniRig setup)");
            }
        }

        public void Write(string command)
        {
            var reply = new StringBuilder();
            lock (_lock)
            {
                bool online = _rig.Status == ST_ONLINE;
                foreach (var c in command.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (c.Length < 2) continue;
                    string a = c.Substring(2);
                    switch (c.Substring(0, 2))
                    {
                        case "AI": break;   // OmniRig legge la radio per conto suo
                        case "ID": if (online) reply.Append("ID").Append(IdFor(_rig.RigType)).Append(';'); break;
                        case "FA":
                            if (a.Length > 0) { if (Hz(a) is int fa) _rig.FreqA = fa; }
                            else if (online && (_rig.FreqA > 0 ? _rig.FreqA : _rig.Freq) is int f && f > 0) reply.Append(YaesuCat.SetFreq('A', f));
                            break;
                        case "FB":
                            if (a.Length > 0) { if (Hz(a) is int fb) _rig.FreqB = fb; }
                            else if (online && _rig.FreqB > 0) reply.Append(YaesuCat.SetFreq('B', _rig.FreqB));
                            break;
                        case "MD":
                            if (a.Length > 1) { if (ModeFlag(a[1]) is int m) _rig.Mode = m; }
                            else if (online && ModeChar(_rig.Mode) is char mc) reply.Append("MD0").Append(mc).Append(';');
                            break;
                        case "TX":
                            if (a.Length > 0) _rig.Tx = a == "0" ? PM_RX : PM_TX;
                            else if (online) reply.Append(_rig.Tx == PM_TX ? "TX1;" : "TX0;");
                            break;
                        case "ST":
                            if (a.Length > 0) _rig.Split = a == "0" ? PM_SPLITOFF : PM_SPLITON;
                            else if (online) reply.Append(_rig.Split == PM_SPLITON ? "ST1;" : "ST0;");
                            break;
                        case "VS":
                            // VFO in primo piano; se il file della radio di OmniRig non lo legge, nessuna risposta
                            if (a.Length > 0) _rig.Vfo = a == "0" ? PM_VFOA : PM_VFOB;
                            else if (online && VfoReply(_rig.Vfo) is string vs) reply.Append(vs);
                            break;
                        case "KP":
                            if (a.Length > 0) _rig.SendCustomCommand(c + ";");
                            else if (online && _rig.Pitch is >= 300 and <= 1050 && _rig.Pitch is int p) reply.Append("KP").Append(((p - 300) / 10).ToString("D2", CultureInfo.InvariantCulture)).Append(';');
                            break;
                        case "KS":
                            // OmniRig non legge la velocità del keyer: si ricorda l'ultima mandata
                            if (a.Length > 0) { _rig.SendCustomCommand(c + ";"); int.TryParse(a, NumberStyles.None, CultureInfo.InvariantCulture, out _ks); }
                            else if (online && _ks > 0) reply.Append(YaesuCat.SetKeyerSpeed(_ks));
                            break;
                        case "XT":
                            if (a.Length > 0) { _rig.SendCustomCommand(c + ";"); _xt = a == "0" ? 0 : 1; }
                            else if (online && _xt >= 0) reply.Append("XT").Append(_xt).Append(';');
                            break;
                        default:
                            // KM, KY, RC, RU, RD, BI…: alla radio così come sono
                            _rig.SendCustomCommand(c + ";");
                            break;
                    }
                }
            }
            if (reply.Length > 0) Received?.Invoke(reply.ToString());
        }

        private static int? Hz(string digits) =>
            long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out long v) && v > 0 && v <= int.MaxValue ? (int)v : null;

        private static string? VfoReply(int vfo) => vfo switch
        {
            PM_VFOA or PM_VFOAA or PM_VFOAB => "VS0;", PM_VFOB or PM_VFOBA or PM_VFOBB => "VS1;", _ => null,
        };

        /// <summary>Codice MD0x di Yaesu → modo di OmniRig.</summary>
        public static int? ModeFlag(char c) => char.ToUpperInvariant(c) switch
        {
            '1' => PM_SSB_L, '2' => PM_SSB_U, '3' => PM_CW_U, '7' => PM_CW_L, '4' or 'B' => PM_FM, '5' or 'D' => PM_AM,
            '8' or '6' => PM_DIG_L, 'C' or '9' => PM_DIG_U, _ => null,
        };

        /// <summary>Modo di OmniRig → codice MD0x di Yaesu.</summary>
        public static char? ModeChar(int mode) => mode switch
        {
            PM_SSB_L => '1', PM_SSB_U => '2', PM_CW_U => '3', PM_CW_L => '7', PM_FM => '4', PM_AM => '5',
            PM_DIG_L => '8', PM_DIG_U => 'C', _ => null,
        };

        /// <summary>Risposta a ID; dal tipo di radio scelto in OmniRig.</summary>
        public static string IdFor(string rigType)
        {
            string t = (rigType ?? "").ToUpperInvariant().Replace(" ", "").Replace("-", "");
            if (t.Contains("FTDX101MP")) return "0682";
            if (t.Contains("FTDX101")) return "0681";
            if (t.Contains("FT710")) return "0800";
            return "0761";
        }

        public void Dispose() { }
    }

    /// <summary>OmniRig vero, con il server COM «OmniRig.OmniRigX» (solo Windows, legato a tempo di esecuzione).</summary>
    internal sealed class ComOmniRig : IOmniRig
    {
        private readonly dynamic _rig;
        // l'oggetto OmniRig resta vivo finché si usa la radio
        private readonly object _engine;

        private ComOmniRig(object engine, dynamic rig) { _engine = engine; _rig = rig; }

        public static ComOmniRig Create(int rigNumber)
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException(Lang.T("OmniRig esiste solo su Windows", "OmniRig is Windows only"));
            var type = Type.GetTypeFromProgID("OmniRig.OmniRigX")
                ?? throw new InvalidOperationException(Lang.T("OmniRig non è installato", "OmniRig is not installed"));
            dynamic engine = Activator.CreateInstance(type)!;
            dynamic rig = rigNumber == 2 ? engine.Rig2 : engine.Rig1;
            return new ComOmniRig((object)engine, rig);
        }

        public int Status => (int)_rig.Status;
        public string StatusStr => (string)_rig.StatusStr;
        public string RigType => (string)_rig.RigType;
        public int Freq => (int)_rig.Freq;
        public int FreqA { get => (int)_rig.FreqA; set => _rig.FreqA = value; }
        public int FreqB { get => (int)_rig.FreqB; set => _rig.FreqB = value; }
        public int Mode { get => (int)_rig.Mode; set => _rig.Mode = value; }
        public int Split { get => (int)_rig.Split; set => _rig.Split = value; }
        public int Tx { get => (int)_rig.Tx; set => _rig.Tx = value; }
        public int Pitch => (int)_rig.Pitch;
        public int Vfo { get => (int)_rig.Vfo; set => _rig.Vfo = value; }
        public void SendCustomCommand(string command) => _rig.SendCustomCommand(command, 0, "");
    }
}
