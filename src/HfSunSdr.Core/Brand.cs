// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

namespace HfSunSdr
{
    /// <summary>
    /// Nome dell'edizione: CWKey (normale, prima si chiamava SunKey) o SunKeyMB1 (per il PC interno dell'Expert Electronics MB1),
    /// scelto alla compilazione con «-p:Edition=MB1». Tutto ciò che porta il nome del programma passa da qui.
    /// </summary>
    public static class Brand
    {
#if MB1
        /// <summary>Dalla 0.7 si chiama CWKeyMB1 (prima SunKeyMB1); impostazioni e installazione restano dov'erano.</summary>
        public const string Name = "CWKeyMB1";
        public const bool IsMB1 = true;
        /// <summary>Le release di SunKeyMB1 hanno tag «mb1-v0.5.6», così non si mescolano a quelle di SunKey.</summary>
        public const string TagPrefix = "mb1-v";
        /// <summary>Impostazioni in %APPDATA%: cartella propria, SunKey e SunKeyMB1 possono stare sullo stesso PC.</summary>
        public const string SettingsFolder = "SunKeyMB1";
        public const string AdiFile = "cwkeymb1.adi";
        /// <summary>Il log delle versioni con il vecchio nome: se c'è si continua a usare quello.</summary>
        public const string OldAdiPath = "SunKeyMB1/sunkeymb1.adi";
#else
        /// <summary>
        /// Versione di YO9VA (CWKey di IZ0JNY con Yaesu FTDX10 e SDRplay RSP): nome, impostazioni, aggiornamenti e
        /// installazione propri, così può stare sullo stesso PC del CWKey ufficiale senza che l'uno tocchi l'altro.
        /// </summary>
        public const string Name = "CWKey-YO9VA";
        public const bool IsMB1 = false;
        public const string TagPrefix = "v";
        /// <summary>Impostazioni proprie: il CWKey ufficiale (cartella HF-Sun-SDR) toglierebbe quelle del FTDX10 e dell'RSP.</summary>
        public const string SettingsFolder = "CWKey-YO9VA";
        /// <summary>Nome del programma per i log (ADIF PROGRAMID, UDP WSJT-X): resta «CWKey», così Log4OM non va riconfigurato.</summary>
        public const string ProgramId = "CWKey";
        /// <summary>Al primo avvio si riprendono le impostazioni del CWKey ufficiale, se ci sono.</summary>
        public const string? InheritSettingsFolder = "HF-Sun-SDR";
        public const string AdiFile = "cwkey.adi";
        public const string OldAdiPath = "SunKey/sunkey.adi";
#endif
#if MB1
        public const string ProgramId = Name;
        public const string? InheritSettingsFolder = null;
        public const string DocsFolder = Name;
#else
        /// <summary>Cartella in Documenti (registrazioni, log ADIF, MASTER.SCP scaricato): la stessa del CWKey ufficiale, log in comune.</summary>
        public const string DocsFolder = "CWKey";
#endif
        /// <summary>Edizione con release proprie (tag con prefisso), che non sono la «latest» del repository.</summary>
        public const bool IsSideEdition = IsMB1;

        /// <summary>La radio scelta nelle impostazioni è un FlexRadio (API SmartSDR) invece di un SunSDR (TCI).</summary>
        public static volatile bool Flex;
        /// <summary>La radio scelta è un Icom IC-7610 / IC-7760 (CI-V e IQ via USB).</summary>
        public static volatile bool Icom;
        /// <summary>La radio scelta è una Yaesu FTDX10 (CAT sul cavo USB).</summary>
        public static volatile bool Yaesu;
        /// <summary>Il programma della radio su cui vanno gli spot: ExpertSDR3 o SmartSDR (con Icom e FTDX10 la radio stessa).</summary>
        public static string RadioApp => Yaesu ? "FTDX10" : Flex ? "SmartSDR" : Icom ? "Icom" : "ExpertSDR3";
        /// <summary>Il collegamento con la radio: TCI, l'API di SmartSDR, CI-V o il CAT.</summary>
        public static string Link => Yaesu ? "CAT" : Flex ? "SmartSDR" : Icom ? "CI-V" : "TCI";

        /// <summary>
        /// Nuovo motore di decodifica del Core (da CWK PRO 1.4 di IZ0JNY/JI0VIF): nominativi riletti con il database,
        /// ripetizioni sommate, pulizia del QRN, segnali letti solo da DeepCW nell'elenco dello skimmer.
        /// OLD_ENGINE solo per le prove di confronto.
        /// </summary>
#if OLD_ENGINE
        public const bool NewEngine = false;
#else
        public const bool NewEngine = true;
#endif
    }
}
