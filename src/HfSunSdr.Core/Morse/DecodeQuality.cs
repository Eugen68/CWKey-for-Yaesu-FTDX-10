// CWK Core — qualità della decodifica di una riga dello skimmer (pulsante «Trust»)
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HfSunSdr.Dsp;

namespace HfSunSdr.Morse
{
    /// <summary>
    /// Quanto è leggibile il testo di una riga (0–100). Mette insieme due cose:
    /// la sicurezza di DeepCW sui caratteri decisi (probabilità della lettera scelta nel suo punto migliore)
    /// e la parte del testo fatta di parole sensate (parole CW comuni, nominativi, numeri, rapporti).
    /// </summary>
    public static class DecodeQuality
    {
        /// <summary>Sotto questo punteggio la riga non si mostra con «Trust» acceso (se non ha un nominativo affidabile).</summary>
        public static double Threshold { get; set; } = 50;
        /// <summary>Soglia per le righe che hanno già un nominativo affidabile (il nominativo da solo non basta se il resto è rumore).</summary>
        public static double CallThreshold { get; set; } = 25;
        /// <summary>Quanti caratteri recenti si guardano.</summary>
        public const int Window = 60;

        /// <summary>Sicurezza media di DeepCW da cui un testo lungo è buono anche senza parole note (un QSO in tedesco, in italiano…).</summary>
        public static double ClearConfidence { get; set; } = 0.93;
        /// <summary>Lettere minime, nella finestra, per giudicare «chiaro» un testo senza guardare le parole.</summary>
        public const int ClearMinChars = 25;

        /// <summary>
        /// Testo chiaro: DeepCW è sicuro di quasi ogni lettera, ce ne sono abbastanza, in parole vere (non lettere sparse) e non
        /// fatte solo di segni brevi. Le parole note sono poche e quasi tutte inglesi: da sole nascondevano i QSO letti bene.
        /// Il rumore manipolato resta sotto 0,8 di sicurezza.
        /// </summary>
        public static bool IsClear(string? text, DeepCwStream? deep) => deep != null && LooksLikeText(text) && Confidence(deep) >= ClearConfidence;

        /// <summary>La forma di un testo: abbastanza lettere, parole non troppo corte, non quasi solo E I T S H N 5.</summary>
        public static bool LooksLikeText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Length > Window ? text[^Window..] : text;
            int letters = 0, weak = 0, words = 0;
            bool inWord = false;
            foreach (char ch in t)
            {
                if (char.IsWhiteSpace(ch)) { inWord = false; continue; }
                if (!inWord) { words++; inWord = true; }
                letters++;
                if ("EITSHN5*".IndexOf(char.ToUpperInvariant(ch)) >= 0) weak++;
            }
            return letters >= ClearMinChars && letters >= words * 2.5 && weak < letters * 0.7;
        }

        private static readonly HashSet<string> Words = new(StringComparer.OrdinalIgnoreCase)
        {
            "CQ","DE","K","KN","TU","TEST","QRZ","QSL","QRL","QRS","QRQ","QSB","QRM","QRN","QSY","QTH","QRP","QRO","AGN","PSE","TNX","TKS","TX","RX",
            "R","RR","OK","FB","OM","YL","ES","HR","UR","GM","GA","GE","GN","GL","BK","BT","AR","SK","HW","CPY","CFM","NR","NW","SO","DR","WX","RIG","ANT",
            "NAME","OP","RST","5NN","599","579","589","569","559","549","539","73","88","CUL","CU","BCNU","SRI","HPE","AND","THE","IS","MY","YOUR","TO","FER","FOR",
            "HERE","WE","HAVE","OF","OVER","CW","ON","IN","AT","WITH","VY","VERY","GUD","GOOD","GD","DX","UP","DWN","DOWN","QRV","TKU","ALL","PWR","WATTS",
            "ABT","AM","AS","BUT","NOT","NO","YES","HI","LOOP","DIPOLE","YAGI","VERT","BEAM","SUNNY","RAIN","CLOUDY","TEMP","QSO","ZONE","ITU","CWT","NAQP","QTH","RIG","AMP","YAESU","ICOM","KENWOOD","ELECRAFT","FLEX","SUNSDR","WATT"
        };
        private static readonly Regex CallShape = new(@"^(?:[A-Z]{1,2}|[0-9][A-Z]|[A-Z][0-9])[0-9]{1,2}[A-Z]{1,4}(?:/[A-Z0-9]{1,4})?$", RegexOptions.Compiled);
        private static readonly Regex Number = new(@"^(?:\d{1,4}|[1-5][1-9N][9N])$", RegexOptions.Compiled);

        private sealed class Cache { public long Version = -1; public double Conf = double.NaN; }
        private static readonly ConditionalWeakTable<DeepCwStream, Cache> _cache = new();

        /// <summary>
        /// Punteggio 0–100 della riga. Conta il più basso fra «parole sensate» e «sicurezza di DeepCW»:
        /// basta che uno dei due sia scarso e la riga è scarsa (qualche 5NN o CQ in mezzo al rumore non basta più).
        /// <paramref name="deep"/> può mancare (decodificatore classico): conta allora solo il testo.
        /// <paramref name="known"/>: database dei nominativi; se c'è, una parola con la forma di un nominativo conta solo se è nel database.
        /// </summary>
        public static double Score(string? text, DeepCwStream? deep, CallDatabase? known = null)
        {
            double words = WordScore(text, known);
            if (double.IsNaN(words)) return 0;
            double conf = deep == null ? double.NaN : Confidence(deep);
            if (double.IsNaN(conf)) return words * 100;
            return 100 * Math.Min(words, conf);
        }

        /// <summary>Riga abbastanza buona da mostrare con «Trust».</summary>
        public static bool Acceptable(string? text, DeepCwStream? deep, CallDatabase? known = null) => Score(text, deep, known) >= Threshold;

        /// <summary>
        /// Parte (0–1) dei caratteri recenti che sta in parole sensate; NaN se c'è troppo poco testo.
        /// Le parole con «*» (carattere non riconosciuto) e le lettere sparse da sole contano come rumore.
        /// </summary>
        public static double WordScore(string? text, CallDatabase? known = null)
        {
            if (string.IsNullOrWhiteSpace(text)) return double.NaN;
            string t = text.Length > Window ? text[^Window..] : text;
            var ws = t.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            // la prima parola può essere tagliata a metà dalla finestra: non conta
            int from = text.Length > Window && ws.Length > 1 ? 1 : 0;
            int good = 0, all = 0;
            for (int i = from; i < ws.Length; i++)
            {
                string w = ws[i].ToUpperInvariant().TrimEnd('…');
                bool kr = w == "K" || w == "R";
                all += kr ? 1 : Math.Max(2, w.Length);   // anche una lettera sola pesa: le lettere sparse sono rumore
                if (w.Length < 2 && !kr) continue;
                if (w.Contains('*') || w.Contains("<HH>")) continue;
                if (Words.Contains(w) || Number.IsMatch(w)) good += w.Length;
                else
                {
                    string c = w.StartsWith("DE") && w.Length > 4 ? w[2..] : w;
                    // nominativo nel database: buono; con la forma giusta ma sconosciuto: mezzo punto
                    if (CallShape.IsMatch(c)) good += known == null || known.Contains(c) ? w.Length : w.Length / 2;
                }
            }
            return all < 6 ? double.NaN : (double)good / all;
        }

        /// <summary>Sicurezza media di DeepCW (0–1) sugli ultimi caratteri decisi; NaN se ancora niente.</summary>
        public static double Confidence(DeepCwStream st)
        {
            var c = _cache.GetOrCreateValue(st);
            if (c.Version == st.Version) return c.Conf;
            var snap = st.Snapshot();
            c.Conf = Confidence(snap);
            c.Version = snap.Version;
            return c.Conf;
        }

        public static double Confidence(DecodedSnapshot snap)
        {
            double sum = 0; int n = 0;
            var spans = snap.Spans;
            for (int i = spans.Count - 1; i >= 0 && n < 40; i--)
            {
                var s = spans[i];
                if (s.Char == ' ') continue;
                double best = 0;
                for (int f = s.Start; f <= s.End; f++)
                {
                    var row = snap.Row(f);
                    if (row == null) continue;
                    for (int k = 0; k < row.Length - 2; k++) best = Math.Max(best, Math.Exp(row[k]));   // le ultime due classi sono lo spazio e il «vuoto» del CTC
                }
                if (best <= 0) continue;
                sum += best; n++;
            }
            return n < 4 ? double.NaN : sum / n;
        }
    }
}
