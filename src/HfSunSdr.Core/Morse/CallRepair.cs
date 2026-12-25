// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Nominativi spezzati, incollati o letti in modi diversi nello stesso testo.
// Le regole vengono da CwTextRepair di CwDecoder (YO9VA), qui solo con una conferma.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;

namespace HfSunSdr.Morse
{
    /// <summary>
    /// Ripara il testo intorno ai nominativi: «F6 BI I» → F6BII, «CQDEF6BII» → CQ DE F6BII, e fa votare le ripetizioni
    /// («F6BII F6BII PF6BII»). In mezzo a tanti segnali deboli quasi ogni pezzo di rumore ha la forma di un nominativo:
    /// unire e dividere vale solo se il risultato si ripete, o è nel database (e, per unire, viene dopo DE / CQ / TEST).
    /// </summary>
    public static class CallRepair
    {
        /// <summary>Parole del CW: non sono mai un pezzo di nominativo.</summary>
        private static readonly HashSet<string> CwWords = new(StringComparer.Ordinal)
        {
            "CQ", "DE", "BK", "AR", "KN", "K", "QTH", "QRZ", "POTA", "QRT", "QRX", "CUAGN", "CALL", "DX", "73", "88",
            "R", "RR", "TU", "UR", "5NN", "599", "559", "579", "589", "ENN", "5NNN", "RST", "ES", "GL", "GM", "GA", "GE",
            "GN", "TNX", "TKS", "FB", "OM", "YL", "OP", "NAME", "RIG", "ANT", "WX", "HR", "PSE", "AGN",
            "QSL", "QSO", "QSB", "QRM", "QRN", "QSY", "QRL", "QRP", "QRO", "FER", "HW", "CPY", "BT", "SK",
            "TEST", "PWR", "NR", "CFM", "SRI", "UP", "DN", "CUL", "BCNU", "DR", "VY", "MNI", "SOTA", "WWFF", "IOTA",
        };
        private static readonly string[] Heads = { "TEST", "5NN", "599", "QRZ", "CQ", "DE", "TU", "UP" };
        private static readonly string[] Tails = { "TEST", "5NN", "599", "QRZ", "CQ", "TU", "UP" };

        private const int MaxPieces = 4, MaxLength = 10;

        private static void Add(Dictionary<string, int> d, string k) => d[k] = d.TryGetValue(k, out int n) ? n + 1 : 1;

        /// <summary>
        /// Quante parole, da <paramref name="i"/>, formano un nominativo spezzato per ogni parola del testo: 1 = la parola resta
        /// com'è. La lista ha un elemento per ogni gruppo.
        /// </summary>
        public static List<int> Join(IReadOnlyList<string> words, CallDatabase? db)
        {
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < words.Count; i++)
            {
                if (CallReader.LooksLikeCall(words[i])) Add(seen, words[i]);
                for (int n = 2; n <= MaxPieces; n++) if (Joined(words, i, n, db) is { } j) Add(seen, j);
            }
            var res = new List<int>(words.Count);
            for (int i = 0; i < words.Count;)
            {
                int take = 1;
                for (int n = MaxPieces; n >= 2 && take == 1; n--)
                    if (Joined(words, i, n, db) is { } j && seen[j] >= 2) take = n;
                // visto una volta sola: nel database, presentato, e senza un altro pezzo dopo (che può ancora arrivare)
                if (take == 1 && db != null && i > 0 && words[i - 1] is "DE" or "CQ" or "TEST")
                    for (int n = MaxPieces; n >= 2 && take == 1; n--)
                        if (i + n < words.Count && (words[i + n].Length > 2 || CwWords.Contains(words[i + n]))
                            && Joined(words, i, n, db) is { } j && db.Contains(j)) take = n;
                res.Add(take);
                i += take;
            }
            return res;
        }

        private static string? Joined(IReadOnlyList<string> words, int i, int n, CallDatabase? db)
        {
            if (i + n > words.Count) return null;
            int len = 0, longest = 0;
            for (int k = i; k < i + n; k++)
            {
                string p = words[k];
                len += p.Length; longest = Math.Max(longest, p.Length);
                if (len > MaxLength || CwWords.Contains(p) || p.StartsWith("5NN", StringComparison.Ordinal)) return null;
                // un pezzo che è già un nominativo noto non si allunga
                if (CallReader.LooksLikeCall(p) && (db == null || db.Contains(p) || k > i)) return null;
            }
            if (len < 4 || longest < 2) return null;
            var sb = new System.Text.StringBuilder(len);
            for (int k = i; k < i + n; k++) sb.Append(words[k]);
            string j = sb.ToString();
            if (!CallReader.LooksLikeCall(j)) return null;
            foreach (char c in j) if ("EISHT5".IndexOf(c) < 0) return j;   // solo punti: rumore
            return null;
        }

        /// <summary>«CQDEF6BII», «TESTUT5ECZ», «F6BIIF6BII»: le parti, o null se la parola non è incollata.</summary>
        private static List<string>? Split(string w)
        {
            if (w.Length < 6 || CallReader.LooksLikeCall(w)) return null;
            var head = new List<string>();
            var tail = new List<string>();
            for (bool again = true; again;)
            {
                again = false;
                if (CallReader.LooksLikeCall(w)) break;
                foreach (var t in Heads)
                    if (w.Length > t.Length + 2 && w.StartsWith(t, StringComparison.Ordinal)) { head.Add(t); w = w[t.Length..]; again = true; break; }
                if (again) continue;
                foreach (var t in Tails)
                    if (w.Length > t.Length + 2 && w.EndsWith(t, StringComparison.Ordinal)) { tail.Insert(0, t); w = w[..^t.Length]; again = true; break; }
            }
            int half = w.Length / 2;
            if (w.Length % 2 == 0 && half >= 4 && string.CompareOrdinal(w, 0, w, half, half) == 0) { head.Add(w[..half]); w = w[half..]; }
            if (head.Count + tail.Count == 0 || !CallReader.LooksLikeCall(w)) return null;
            head.Add(w);
            head.AddRange(tail);
            return head;
        }

        /// <summary>Il testo con i nominativi spezzati uniti e quelli incollati divisi (solo con una conferma).</summary>
        public static string Fix(string text, CallDatabase? db)
        {
            var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var parts = new List<string>?[words.Length];
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            bool changed = false;
            for (int i = 0; i < words.Length; i++)
            {
                parts[i] = Split(words[i]);
                if (parts[i] is { } p) { foreach (var x in p) if (CallReader.LooksLikeCall(x)) Add(seen, x); }
                else if (CallReader.LooksLikeCall(words[i])) Add(seen, words[i]);
            }
            var list = new List<string>(words.Length + 8);
            for (int i = 0; i < words.Length; i++)
            {
                string? call = parts[i]?.Find(CallReader.LooksLikeCall);
                if (call != null && (seen[call] >= 2 || db?.Contains(call) == true)) { list.AddRange(parts[i]!); changed = true; }
                else list.Add(words[i]);
            }
            var groups = Join(list, db);
            if (!changed && groups.Count == list.Count) return text;
            var sb = new System.Text.StringBuilder(text.Length + 16);
            int at = 0;
            foreach (int n in groups)
            {
                if (at > 0) sb.Append(' ');
                for (int k = 0; k < n; k++) sb.Append(list[at++]);
            }
            if (text.EndsWith(' ')) sb.Append(' ');   // l'ultima parola è finita
            return sb.ToString();
        }

        /// <summary>I nominativi scritti uguali almeno due volte in <paramref name="text"/>, in <paramref name="into"/>.</summary>
        public static void Repeated(string text, HashSet<string> into)
        {
            into.Clear();
            var once = new HashSet<string>(StringComparer.Ordinal);
            foreach (var w in CallRoles.Words(text)) if (CallReader.LooksLikeCall(w) && !once.Add(w)) into.Add(w);
        }

        /// <summary>
        /// Il voto fra le ripetizioni di <paramref name="text"/>. Un nominativo sconosciuto letto uguale due volte è giusto così,
        /// anche se nel database ce n'è uno simile, a meno che quello simile non sia anche lui nel testo almeno altrettante
        /// volte. Uno letto una volta sola diventa quello ripetuto che gli somiglia. Uno nel database non cambia mai.
        /// Null: decide <paramref name="otherwise"/>.
        /// </summary>
        public static Func<string, string?> Vote(string text, CallDatabase? db, Func<string, string?> otherwise)
        {
            if (db == null) return otherwise;
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var w in CallRoles.Words(text)) if (CallReader.LooksLikeCall(w)) Add(seen, w);
            var memo = new Dictionary<string, string?>(StringComparer.Ordinal);
            return w =>
            {
                if (memo.TryGetValue(w, out var hit)) return hit;
                return memo[w] = Voted(w) ?? otherwise(w);
            };

            string? Voted(string w)
            {
                if (!CallReader.LooksLikeCall(w) || db.Contains(w)) return null;
                int own = seen.TryGetValue(w, out int o) ? o : 0;
                string? best = null; int bestN = 0; bool tie = false;
                foreach (var (x, n) in seen)
                {
                    if (x == w || n < 2 || x.Length < 4 || w.Length < 4) continue;
                    if (own >= 2 && (n < own || !db.Contains(x))) continue;
                    if (n < bestN || CallRoles.Distance(x, w, 1) > 1) continue;
                    tie = n == bestN; best = x; bestN = n;
                }
                if (best != null && !tie) return best;
                return own >= 2 ? w : null;
            }
        }
    }
}
