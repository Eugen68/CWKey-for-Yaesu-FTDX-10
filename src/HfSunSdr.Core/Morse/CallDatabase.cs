// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Microsoft.Data.Sqlite;

namespace HfSunSdr.Morse
{
    /// <summary>
    /// Database dei nominativi attivi (Super Check Partial): SCP.DB di SQLite (tabella «callsigns» con
    /// «annual_rate»), MASTER.SCP di testo (un nominativo per riga) o MASTER.DTA binario (di CT/N1MM). Lo skimmer preferisce i nominativi noti e
    /// corregge quelli sbagliati di un solo carattere, come fa CW Skimmer.
    /// </summary>
    public sealed class CallDatabase
    {
        private readonly Dictionary<string, int> _rate;
        /// <summary>Altri nominativi che esistono (LoTW): valgono per quelli letti proprio così, mai per correggere o indovinare.</summary>
        private readonly HashSet<string>? _others;
        public int Count => _rate.Count;
        public int OtherCount => _others?.Count ?? 0;
        public string Path { get; }

        private CallDatabase(string path) { Path = path; _rate = new(StringComparer.Ordinal); }
        private CallDatabase(CallDatabase main, HashSet<string>? others) { Path = main.Path; _rate = main._rate; _others = others; }

        /// <summary>Lo stesso database con in più i nominativi di <paramref name="others"/> (un oggetto nuovo: chi tiene risultati se ne accorge).</summary>
        public CallDatabase WithOthers(HashSet<string>? others) => new(this, others);

        /// <summary>Il nominativo esiste (SCP o LoTW).</summary>
        public bool Contains(string call) { string b = Base(call); return _rate.ContainsKey(b) || _others?.Contains(b) == true; }
        /// <summary>Il nominativo è nello SCP: solo questi si propongono al posto di una lettura diversa.</summary>
        public bool InMain(string call) => _rate.ContainsKey(Base(call));
        /// <summary>Tutti i nominativi con la loro attività (per i banchi di prova).</summary>
        public IEnumerable<KeyValuePair<string, int>> All => _rate;
        public int Rate(string call) => _rate.TryGetValue(Base(call), out int r) ? r : 0;

        /// <summary>
        /// Nominativi noti che contengono il pezzo scritto (come il «Check partial» dei programmi da contest), i più attivi
        /// prima; al massimo <paramref name="max"/>. Servono almeno 2 caratteri.
        /// </summary>
        public List<string> Partial(string part, int max = 4)
        {
            part = (part ?? "").Trim().ToUpperInvariant();
            var res = new List<(string call, int rate, bool starts)>();
            if (part.Length < 2) return new List<string>();
            foreach (var kv in _rate)
            {
                int k = kv.Key.IndexOf(part, StringComparison.Ordinal);
                if (k >= 0) res.Add((kv.Key, kv.Value, k == 0));
            }
            res.Sort((a, b) => a.starts != b.starts ? (a.starts ? -1 : 1) : b.rate != a.rate ? b.rate.CompareTo(a.rate) : string.CompareOrdinal(a.call, b.call));
            var outList = new List<string>();
            foreach (var r in res) { if (outList.Count >= max) break; outList.Add(r.call); }
            return outList;
        }

        /// <summary>Il nominativo senza /P, /M, /QRP o prefisso portatile (EA8/DL1ABC → DL1ABC).</summary>
        public static string Base(string call)
        {
            var parts = call.Split('/');
            if (parts.Length == 1) return call;
            string best = parts[0];
            foreach (var p in parts) if (p.Length > best.Length) best = p;
            return best;
        }

        public static CallDatabase? Load(string path)
        {
            if (!File.Exists(path)) return null;
            var db = new CallDatabase(path);
            var head = new byte[16];
            using (var f = File.OpenRead(path)) f.Read(head, 0, 16);
            if (Encoding.ASCII.GetString(head).StartsWith("SQLite format 3", StringComparison.Ordinal))
            {
                using var con = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Mode = SqliteOpenMode.ReadOnly }.ToString());
                con.Open();
                using var cmd = con.CreateCommand();
                cmd.CommandText = "SELECT callsign, annual_rate FROM callsigns";
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    string c = r.GetString(0).Trim().ToUpperInvariant();
                    if (c.Length >= 3) db._rate[c] = Math.Max(1, r.GetInt32(1));
                }
            }
            else if (path.EndsWith(".DTA", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var c in ReadDta(File.ReadAllBytes(path))) db._rate[c] = 100;
            }
            else
            {
                foreach (var line in File.ReadLines(path))
                {
                    string c = line.Trim().ToUpperInvariant();
                    if (c.Length < 3 || c.StartsWith('#')) continue;
                    db._rate[c] = 100;   // il file di testo non dice quanto è attivo
                }
            }
            return db.Count > 0 ? db : null;
        }

        /// <summary>
        /// MASTER.DTA: dopo un indice binario ci sono i nominativi in ASCII separati da zeri. Si prendono i tratti
        /// di lettere, cifre e «/» che hanno la forma di un nominativo (almeno una lettera e una cifra).
        /// </summary>
        public static IEnumerable<string> ReadDta(byte[] data)
        {
            var sb = new StringBuilder();
            for (int i = 0; i <= data.Length; i++)
            {
                char ch = i < data.Length ? (char)data[i] : '\0';
                if (ch is >= 'A' and <= 'Z' or >= '0' and <= '9' or '/') { sb.Append(ch); continue; }
                if (sb.Length >= 3 && sb.Length <= 12)
                {
                    string c = sb.ToString();
                    bool letter = false, digit = false;
                    foreach (char x in c) { if (char.IsAsciiLetter(x)) letter = true; else if (char.IsAsciiDigit(x)) digit = true; }
                    if (letter && digit) yield return c;
                }
                sb.Clear();
            }
        }

        /// <summary>Cerca il file: percorso dato, poi SCP.DB / MASTER.SCP / MASTER.DTA accanto al programma o nella cartella delle impostazioni.</summary>
        public static CallDatabase? Find(string? path)
        {
            var list = new List<string>();
            if (!string.IsNullOrWhiteSpace(path)) list.Add(path);
            string app = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Brand.SettingsFolder);
            string docs = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), HfSunSdr.Brand.DocsFolder);
            foreach (var dir in new[] { AppContext.BaseDirectory, app, docs })
                foreach (var name in new[] { "SCP.DB", "scp.db", "MASTER.SCP", "master.scp", "MASTER.DTA", "master.dta" })
                    list.Add(System.IO.Path.Combine(dir, name));
            foreach (var p in list)
            {
                try { var db = Load(p); if (db != null) return db; } catch { }
            }
            // nessun file: si usa lo SCP.DB che viene con SunKey, copiato nella cartella delle impostazioni
            try
            {
                using var res = typeof(CallDatabase).Assembly.GetManifestResourceStream("Scp.SCP.DB");
                if (res == null) return null;
                Directory.CreateDirectory(app);
                string target = System.IO.Path.Combine(app, "SCP.DB");
                using (var f = File.Create(target + ".tmp")) res.CopyTo(f);
                File.Move(target + ".tmp", target, true);
                return Load(target);
            }
            catch { return null; }
        }

        private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";

        /// <summary>
        /// Fino a questa lunghezza un nominativo vale solo se letto proprio così: quelli corti sono quasi tutti di contest, attivi
        /// e vicini a qualunque pezzo di testo («E2U» → E2A, «E78CB» → E77C), quindi niente correzioni verso di loro.
        /// </summary>
        public const int ShortCall = 4;

        /// <summary>Attività minima del nominativo proposto come correzione.</summary>
        public int MinRateForCorrection { get; set; } = 50;

        /// <summary>
        /// Il nominativo giusto per <paramref name="call"/>: se è noto resta com'è; se no, il nominativo noto che
        /// differisce per un errore tipico del CW (un punto o una linea in più, in meno o scambiati in un carattere,
        /// oppure una E o una T in più o in meno), se ce n'è uno solo chiaramente più attivo degli altri.
        /// </summary>
        public string? Correct(string call)
        {
            if (Contains(call)) return call;
            string b = Base(call);
            string? best = null; int bestR = 0, second = 0;
            void Try(string c)
            {
                if (c == b || c == best || c.Length <= ShortCall || !_rate.TryGetValue(c, out int r)) return;
                if (r > bestR) { second = bestR; bestR = r; best = c; }
                else if (r > second) second = r;
            }
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i] == 'E' || b[i] == 'T') Try(b.Remove(i, 1));
                if (MorseCode.Encode.TryGetValue(b[i], out var code))
                    foreach (char ch in Alphabet)
                        if (ch != b[i] && MorseCode.Encode.TryGetValue(ch, out var c2) && OneElement(code, c2))
                            Try(b[..i] + ch + b[(i + 1)..]);
                Try(b.Insert(i, "E")); Try(b.Insert(i, "T"));
            }
            Try(b + "E"); Try(b + "T");
            if (best == null || bestR < MinRateForCorrection || (second > 0 && bestR < 3 * second)) return null;
            return call == b ? best : call.Replace(b, best);
        }

        /// <summary>Due codici Morse che differiscono per un solo elemento (scambiato, in più o in meno).</summary>
        private static bool OneElement(string a, string b)
        {
            if (a.Length == b.Length)
            {
                int d = 0;
                for (int i = 0; i < a.Length; i++) if (a[i] != b[i]) d++;
                return d == 1;
            }
            if (Math.Abs(a.Length - b.Length) != 1) return false;
            string s = a.Length < b.Length ? a : b, l = a.Length < b.Length ? b : a;
            for (int i = 0; i < l.Length; i++)
                if (l.Remove(i, 1) == s) return true;
            return false;
        }
    }
}
