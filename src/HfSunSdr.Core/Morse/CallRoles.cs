// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Chi trasmette su una frequenza: la stazione che fa run (o il DX in split) e non chi la chiama.
// Dalla logica dei nominativi dello skimmer di RttyDecoder (YO9VA), adattata al CW.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;

namespace HfSunSdr.Morse
{
    /// <summary>
    /// Il testo di una frequenza contiene anche i nominativi dei corrispondenti: un DX in split dà
    /// «TU II2ZME/7 UP IT9KHI 5NN TU II2ZME/7 UP DL7AOM 5NN…», e ogni QSO porta un nominativo nuovo. Qui ogni
    /// nominativo prende un punteggio dal suo ruolo:
    /// <list type="bullet">
    /// <item>vicino a CQ / TEST / QRZ / UP («CQ DE X X», «TU X UP», «X TEST», «TU X QRZ?»): è chi fa run;</item>
    /// <item>dopo DE senza CQ intorno, o ripetuto da solo: anche un corrispondente chiama così, conta poco;</item>
    /// <item>seguito da un rapporto (5NN, 599) o da TU («DL7AOM 5NN», «X TU 5NN»): è il corrispondente;</item>
    /// <item>il proprio nominativo non è mai la stazione.</item>
    /// </list>
    /// </summary>
    public static class CallRoles
    {
        /// <summary>Punteggio da cui il nominativo di chi fa run è sicuro.</summary>
        public const int Sure = 25;

        /// <summary>Peso di un'apparizione con CQ / UP vicino (o con punteggio negativo) e di una senza.</summary>
        private const int CqWeight = 5, PlainWeight = 2;

        /// <summary>Quanto testo si guarda (dalla fine): qualche QSO.</summary>
        public const int Tail = 400;

        /// <summary>Quanto dalla fine si cerca un run nuovo sulla stessa frequenza.</summary>
        public const int HandoverTail = 120;

        public readonly record struct Pick(string Call, int Score, bool Known);

        private static readonly char[] Separators = { ' ', '\r', '\n', '\t' };

        /// <summary>Le parole del testo; un rapporto attaccato al nominativo («DL7AOM5NN») si stacca.</summary>
        public static List<string> Words(string text)
        {
            var list = new List<string>();
            foreach (var raw in text.ToUpperInvariant().Split(Separators, StringSplitOptions.RemoveEmptyEntries))
            {
                string w = raw.Trim('.', ',', '=');
                if (w.Length == 0) continue;
                // «CQSOTADE», «TUQRZDE», «CQDE»: parole incollate che finiscono con DE prima del nominativo
                if (w.Length > 3 && w.EndsWith("DE", StringComparison.Ordinal) && GluedRunHead(w[..^2]) is { } head)
                {
                    list.AddRange(head);
                    list.Add("DE");
                    continue;
                }
                foreach (var r in GluedReports)
                    if (w.Length > r.Length + 2 && w.EndsWith(r, StringComparison.Ordinal) && CallReader.LooksLikeCall(w[..^r.Length]))
                    {
                        list.Add(w[..^r.Length]);
                        w = r;
                        break;
                    }
                list.Add(w);
            }
            return list;
        }
        private static readonly string[] GluedReports = { "5NN", "599", "5NNN" };

        /// <summary>«CQSOTA» → CQ SOTA, «TUQRZ» → TU QRZ: solo parole di chi fa run incollate, altrimenti null.</summary>
        private static List<string>? GluedRunHead(string s)
        {
            var parts = new List<string>();
            string[] known = { "CQ", "TEST", "QRZ", "TU", "SOTA", "POTA", "WWFF", "IOTA", "DX" };
            while (s.Length > 0)
            {
                string? hit = null;
                foreach (var k in known) if (s.StartsWith(k, StringComparison.Ordinal) && (hit == null || k.Length > hit.Length)) hit = k;
                if (hit == null) return null;
                parts.Add(hit);
                s = s[hit.Length..];
            }
            return parts.Count > 0 && parts[0] is "CQ" or "TU" or "QRZ" or "TEST" ? parts : null;
        }

        private static bool IsRunWord(string w) => w is "CQ" or "TEST" or "QRZ" or "UP" or "QRZ?" or "SOTA" or "POTA" or "WWFF" or "IOTA";
        /// <summary>Prima di «DE» (posto <paramref name="de"/>) c'è un CQ, con in mezzo solo parole di chiamata («CQ DX DX NA/CA DE»).</summary>
        private static bool CqBefore(List<string> words, int de)
        {
            for (int k = de - 1; k >= 0 && k >= de - 7; k--)
            {
                if (words[k] == "CQ") return true;
                if (!(words[k] is "DX" or "NA" or "SA" or "EU" or "AS" or "AF" or "OC" or "JA" or "USA" or "CALL" or "PSE") && words[k].IndexOf('/') < 0) return false;
                if (CallReader.LooksLikeCall(words[k])) return false;
            }
            return false;
        }
        /// <summary>Parole dopo le quali chi fa run aspetta: il nominativo che segue è di chi chiama (QRZ? ED5T), non di chi fa run.</summary>
        private static bool IsInvite(string w) => w is "QRZ" or "QRZ?" or "UP";
        /// <summary>Parole che chi fa run manda subito dopo il nominativo del corrispondente (ED5T ?, ED5T GM 5NN, ED5T R).</summary>
        private static bool IsAnswer(string w) => w is "?" or "GM" or "GA" or "GE" or "R" or "RR" or "AGN";
        private static bool IsReport(string w) => w is "5NN" or "5NNN" or "ENN" or "5NNTU" || Rst.IsReport(w);
        private static bool Skip(string w) => w.Length < 3 || IsRunWord(w) || IsReport(w) || w is "DE" or "TU" or "TNX" or "AGN" or "PSE";

        /// <summary>
        /// Punteggi di ruolo dei nominativi del testo (positivo: chi fa run, ≤ 0: corrispondente). <paramref name="normalize"/>
        /// porta una parola al nominativo (o null se non lo è): per esempio con il database dei nominativi.
        /// </summary>
        public static Dictionary<string, (int Score, int Last, int Count)> Scores(string text, Func<string, string?> normalize, string? ownCall = null)
        {
            if (text.Length > Tail) text = text[^Tail..];
            var words = Words(text);
            var scores = new Dictionary<string, (int Score, int Last, int Count)>(StringComparer.Ordinal);
            string own = (ownCall ?? "").Trim().ToUpperInvariant();
            for (int i = 0; i < words.Count; i++)
            {
                string w = words[i];
                if (Skip(w)) continue;
                if (CallContext.IsReport(w, i > 0 ? words[i - 1] : "", i + 1 < words.Count ? words[i + 1] : "")) continue;
                string? call;
                try { call = normalize(w); }
                catch (Exception) { continue; }
                if (call == null || (own.Length > 0 && (call == own || Array.IndexOf(call.Split('/'), own) >= 0))) continue;
                string prev = i > 0 ? words[i - 1] : "", next = i + 1 < words.Count ? words[i + 1] : "";
                // vicino a una parola di run; QRZ/UP prima del nominativo non contano (QRZ? ED5T: risponde chi chiama)
                bool cq = false;
                for (int k = Math.Max(0, i - 2); k <= Math.Min(words.Count - 1, i + 2) && !cq; k++)
                    cq = IsRunWord(words[k]) && !(k < i && IsInvite(words[k]) && !(k == i - 2 && words[i - 1] == "DE"));
                // «CQ CQ DX DX NA/CA DE X X»: fra CQ e DE ci sono altre parole
                if (!cq && (prev == "DE" && CqBefore(words, i - 1) || i >= 2 && words[i - 2] == "DE" && CqBefore(words, i - 2))) cq = true;
                int score = 1;
                if (prev == "DE") score += cq ? 4 : 1;
                // «CQ DE X X»: anche la ripetizione (letta magari diversa, «CQ DE IIEOZME/6 I2ZTME/7 UP») è chi chiama
                else if (i >= 3 && words[i - 2] == "DE" && words[i - 3] is "CQ" or "TEST") score += 4;
                if (IsRunWord(prev) && !IsInvite(prev)) score += 3;
                if (IsRunWord(next)) score += 3;                       // TU X UP, X TEST, TU X QRZ?
                if (prev == "TU" && (IsRunWord(next) || next == "?")) score += 2;
                if ((prev == w || next == w) && cq) score += 2;
                if (IsReport(next) || next == "TU" && prev != "DE" || IsAnswer(next)) score -= 3;   // DL7AOM 5NN, X TU 5NN, ED5T ?, ED5T GM: il corrispondente
                score *= cq || score <= 0 ? CqWeight : PlainWeight;
                scores[call] = scores.TryGetValue(call, out var o) ? (o.Score + score, i, o.Count + 1) : (score, i, 1);
            }
            return scores;
        }

        /// <summary>
        /// Lettere diverse fra due nominativi (distanza di Levenshtein), fermandosi oltre <paramref name="max"/>: due letture
        /// dello stesso nominativo con un carattere sbagliato o perso («I2ZTME/7» per «II2ZME/7») stanno entro 2.
        /// </summary>
        public static int Distance(string a, string b, int max = 3)
        {
            if (Math.Abs(a.Length - b.Length) > max) return max + 1;
            var prev = new int[b.Length + 1];
            var cur = new int[b.Length + 1];
            for (int j = 0; j <= b.Length; j++) prev[j] = j;
            for (int i = 1; i <= a.Length; i++)
            {
                cur[0] = i;
                int rowMin = cur[0];
                for (int j = 1; j <= b.Length; j++)
                {
                    cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1), prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                    rowMin = Math.Min(rowMin, cur[j]);
                }
                if (rowMin > max) return max + 1;
                (prev, cur) = (cur, prev);
            }
            return prev[b.Length];
        }

        /// <summary>Le letture sbagliate di <paramref name="call"/> (entro 2 caratteri, stessa lunghezza circa) si sommano a lui.</summary>
        public static void FoldInto(Dictionary<string, (int Score, int Last, int Count)> scores, string call)
        {
            if (call.Length < 5) return;
            var (s, last, n) = scores.TryGetValue(call, out var v) ? v : (0, -1, 0);
            bool any = false;
            foreach (var key in new List<string>(scores.Keys))
            {
                if (key == call || key.Length < 5 || Distance(key, call, 2) > 2) continue;
                var o = scores[key];
                if (o.Score <= 0) continue;   // un corrispondente simile resta corrispondente
                s += o.Score; last = Math.Max(last, o.Last); n += o.Count;
                scores.Remove(key);
                any = true;
            }
            if (any) scores[call] = (s, last, n);
        }

        /// <summary>Il nominativo di chi fa run (o del DX), o null.</summary>
        public static Pick? Best(string text, Func<string, string?> normalize, Func<string, bool>? known = null, string? ownCall = null)
        {
            Pick? best = null;
            int bestLast = -1;
            foreach (var (call, v) in Scores(text, normalize, ownCall))
            {
                if (v.Score <= 0) continue;
                if (best is not { } b || v.Score > b.Score || v.Score == b.Score && v.Last > bestLast)
                {
                    best = new Pick(call, v.Score, known?.Invoke(call) == true);
                    bestLast = v.Last;
                }
            }
            return best;
        }

        /// <summary>Punteggio di ruolo di <paramref name="call"/> nel testo (0 se non c'è).</summary>
        public static int ScoreOf(string text, string call, Func<string, string?> normalize, string? ownCall = null) =>
            Scores(text, normalize, ownCall).TryGetValue(call, out var v) ? v.Score : 0;

        /// <summary>
        /// Alla fine del testo c'è un run nuovo: un nominativo dato come run due volte (o noto) che non è
        /// <paramref name="current"/>, e <paramref name="current"/> non compare più così dopo di lui. Null: nessun cambio.
        /// </summary>
        public static Pick? Handover(string text, string current, Func<string, string?> normalize, Func<string, bool>? known = null, string? ownCall = null)
        {
            if (text.Length > HandoverTail) text = text[^HandoverTail..];
            var s = Scores(text, normalize, ownCall);
            string? newest = null; int at = -1;
            foreach (var (call, v) in s)
                if (v.Score >= Sure && (v.Count >= 2 || known?.Invoke(call) == true) && v.Last > at
                    && (call.Length < 5 || Distance(call, current, 2) > 2)) { newest = call; at = v.Last; }   // una lettura storpiata non è un run nuovo
            if (newest == null || newest == current) return null;
            if (s.TryGetValue(current, out var cur) && cur.Score > 0 && cur.Last > at) return null;
            return new Pick(newest, s[newest].Score, known?.Invoke(newest) == true);
        }
    }
}
