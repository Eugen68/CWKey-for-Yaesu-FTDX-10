// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using HfSunSdr.Dsp;

namespace HfSunSdr.Morse
{
    /// <summary>
    /// Rilettura dei nominativi sulle probabilità di DeepCW (CWK Core).
    /// DeepCW dà, ogni 30 ms, la probabilità di ogni carattere; il testo normale prende ogni volta il più probabile.
    /// Qui, per ogni parola che sembra un nominativo, si provano anche i nominativi noti del database che le
    /// somigliano (un punto o una linea diversi, una E o una T in più o in meno, un pezzo mancante all'inizio
    /// o alla fine) e si calcola quanto ognuno spiega lo stesso tratto di segnale (punteggio CTC).
    /// Strada 1: vince il nominativo che spiega meglio il segnale, con un piccolo vantaggio a quelli noti e attivi.
    /// Strada 2: se la stazione ripete il nominativo, i punteggi di tutte le ripetizioni si sommano, come fa l'orecchio
    /// che «lo sente alla seconda».
    /// </summary>
    public sealed class CallReader
    {
        private const int Blank = DeepCwModel.BlankIndex, Space = 40;
        private static readonly Regex CallShape = new(@"^(?:[A-Z0-9]{1,3}/)?([A-Z]{1,2}|[0-9][A-Z]{1,2}|[A-Z][0-9])[0-9][A-Z]{1,4}(?:/[A-Z0-9]{1,3})?$", RegexOptions.Compiled);
        private static readonly HashSet<string> NotCalls = new() { "5NN", "599", "73", "88", "TU", "CQ", "DE", "QRZ", "TEST", "5NNN", "1ST" };
        private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789/";

        private readonly CallDatabase? _db;
        public CallReader(CallDatabase? db) { _db = db; }

        /// <summary>Vantaggio (in log-probabilità) di un nominativo noto, più un tanto per ogni fattore 10 di attività.</summary>
        public double KnownBonus { get; set; } = 3.0;
        public double RateBonus { get; set; } = 0.5;
        /// <summary>Quanto al massimo il segnale può essere «forzato» per un nominativo noto (log-probabilità per ripetizione).</summary>
        public double MaxCost { get; set; } = 2;
        /// <summary>Distacco minimo dal secondo candidato.</summary>
        public double MinMargin { get; set; } = 1;
        /// <summary>Colonne prese prima e dopo la parola (la E o la T persa all'inizio sta lì).</summary>
        public int Pad { get; set; } = 10;
        /// <summary>Sommare le ripetizioni dello stesso nominativo (strada 2).</summary>
        public bool CombineRepeats { get; set; } = true;
        /// <summary>Ripetizioni guardate: quelle degli ultimi secondi.</summary>
        public double WindowSeconds { get; set; } = 60;

        /// <summary>Una parola letta da DeepCW che potrebbe essere un nominativo, con le colonne che occupa.</summary>
        public sealed class Occurrence
        {
            public string Greedy = "";
            public int From, To;          // colonne [From, To) su cui si calcolano i punteggi
            public int CoreFrom, CoreTo;  // colonne dei caratteri letti (senza il margine)
            public readonly Dictionary<string, double> Scores = new();
        }

        /// <summary>Il risultato: il nominativo scelto, quante volte è stato visto e se è nel database.</summary>
        public readonly record struct Result(string Call, int Seen, bool Known, double Margin);

        public static bool LooksLikeCall(string w) => w.Length >= 3 && w.Length <= 12 && !NotCalls.Contains(w) && CallShape.IsMatch(w);

        /// <summary>
        /// Il nominativo più probabile negli ultimi <see cref="WindowSeconds"/> del flusso; null se nessuno è abbastanza sicuro
        /// (un nominativo sconosciuto serve visto almeno due volte, come oggi).
        /// </summary>
        public Result? Best(DeepCwStream st) => Best(st.Snapshot());

        /// <summary>Una parola è finita quando dopo di lei ci sono almeno queste colonne decise (pausa o altri caratteri).</summary>
        public int CompleteFrames { get; set; } = 25;

        public Result? Best(DecodedSnapshot snap, int minFrame = 0) => Best(snap.Spans, snap.Row, minFrame, snap.RowEnd - CompleteFrames);

        // un lettore per flusso, con il risultato dell'ultima versione: lo skimmer chiede spesso, il testo cambia di rado
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<DeepCwStream, Cached> _perStream = new();
        private sealed class Cached { public CallReader? Reader; public long Version = -1; public int MinFrame; public Result? Result; }

        /// <summary>
        /// Il nominativo del flusso <paramref name="st"/> con il database <paramref name="db"/>, ricalcolato solo quando arrivano
        /// caratteri nuovi. <paramref name="minFrame"/>: si ignora quel che viene prima (schermo pulito, cambio di frequenza).
        /// Si può chiamare da qualunque thread.
        /// </summary>
        public static Result? Read(DeepCwStream st, CallDatabase? db, int minFrame = 0)
        {
            var c = _perStream.GetOrCreateValue(st);
            lock (c)
            {
                if (c.Reader == null || c.Reader._db != db) { c.Reader = new CallReader(db); c.Version = -1; }
                long v = st.Version;
                if (v == c.Version && minFrame == c.MinFrame) return c.Result;
                var snap = st.Snapshot();
                c.Result = c.Reader.Best(snap, minFrame);
                c.Version = snap.Version; c.MinFrame = minFrame;
                return c.Result;
            }
        }

        /// <summary>Ultima colonna decisa del flusso (per <see cref="Read"/>: «da qui in poi»).</summary>
        public static int LastFrame(DeepCwStream st) => st.Snapshot().LastFrame;

        // parole già rilette (le colonne decise non cambiano più): non si ricalcolano
        private readonly Dictionary<(int, int, string), Occurrence> _occCache = new();
        // nominativi vicini a un pezzo di testo: uguali per tutti i flussi
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, List<string>> _candCache = new();

        public Result? Best(IReadOnlyList<DecodedSpan> spans, Func<int, float[]?> row, int minFrame = 0, int completeFrame = int.MaxValue)
        {
            var occ = Occurrences(spans, row, minFrame, completeFrame);
            if (occ.Count == 0) return null;
            // posti nel tempo: un posto letto in più modi (parola sola o unita alla vicina) è uno solo
            var sites = new List<Site>();
            foreach (var o in occ)
            {
                var site = sites.Find(x => x.Occ.Exists(y => y.CoreFrom < o.CoreTo && o.CoreFrom < y.CoreTo));
                if (site == null) sites.Add(site = new Site());
                site.Occ.Add(o);
            }
            foreach (var site in sites)
                foreach (var o in site.Occ) foreach (var c in o.Scores.Keys) site.Cands.Add(c);
            // gruppi di posti: con la strada 2 le ripetizioni dello stesso nominativo (un candidato in comune) stanno insieme
            var groups = new List<List<Site>>();
            foreach (var site in sites)
            {
                List<Site>? g = null;
                if (CombineRepeats)
                    foreach (var gg in groups)
                        if (gg.Exists(x => x.Cands.Overlaps(site.Cands))) { g = gg; break; }
                if (g == null) groups.Add(g = new List<Site>());
                g.Add(site);
            }
            var winners = new Dictionary<string, (int sites, double score, bool known, double margin)>();
            foreach (var g in groups)
            {
                var cands = new HashSet<string>();
                foreach (var site in g) cands.UnionWith(site.Cands);
                string? gb = null; double gs = double.NegativeInfinity, second = double.NegativeInfinity;
                foreach (var c in cands)
                {
                    double sc = Prior(c);
                    foreach (var site in g) sc += SiteScore(site, c, row);
                    if (sc > gs) { second = gs; gs = sc; gb = c; } else if (sc > second) second = sc;
                }
                if (gb == null) continue;
                bool known = _db != null && _db.Contains(gb);
                int seen = 0;
                foreach (var site in g) if (site.Occ.Exists(o => o.Greedy == gb)) seen++;
                // letto uguale in due posti: vale anche se un nominativo noto gli somiglia (come oggi)
                bool sure = seen >= 2;
                if (!sure && ((gs - Prior(gb)) / g.Count < -MaxCost || gs - second < MinMargin)) continue;
                var w = winners.TryGetValue(gb, out var prev) ? prev : (sites: 0, score: 0.0, known, margin: 0.0);
                winners[gb] = (w.sites + g.Count, w.score + gs, known, Math.Max(w.margin, gs - second));
                if (!known && seen < 1) winners.Remove(gb);
                // corto e mai letto proprio così: quasi ogni pezzo di rumore è a un punto da un «E2A» noto
                if (known && seen < 1 && gb.Length <= CallDatabase.ShortCall) winners.Remove(gb);
            }
            Result? best = null; double bestRank = double.NegativeInfinity;
            foreach (var kv in winners)
            {
                var (n, sc, known, margin) = kv.Value;
                // uno sconosciuto vale solo se letto in almeno due posti, come oggi
                if (!known && n < 2) continue;
                double rank = n * 100 + sc / n;
                if (rank > bestRank) { bestRank = rank; best = new Result(kv.Key, n, known, margin); }
            }
            return best;
        }

        private sealed class Site
        {
            public readonly List<Occurrence> Occ = new();
            public readonly HashSet<string> Cands = new();
        }

        private double SiteScore(Site site, string c, Func<int, float[]?> row)
        {
            double m = double.NegativeInfinity;
            foreach (var o in site.Occ) m = Math.Max(m, Score(o, c, row));
            return m;
        }

        private static readonly string[] Tokens = { "TEST", "CQ", "TU", "DE", "5NN", "599", "QRZ", "TNX" };

        /// <summary>
        /// Tratti del testo dove può esserci un nominativo: ogni parola (e ogni coppia di parole vicine, per i nominativi
        /// spezzati in due), senza TEST/CQ/TU attaccati; per ognuno i nominativi noti vicini e quello letto così com'è.
        /// </summary>
        public List<Occurrence> Occurrences(IReadOnlyList<DecodedSpan> spans, Func<int, float[]?> row, int minFrame0 = 0, int completeFrame = int.MaxValue)
        {
            var words = new List<(string w, int i, int j)>();   // caratteri [i, j]
            for (int i = 0; i < spans.Count;)
            {
                if (spans[i].Char == ' ') { i++; continue; }
                int j = i;
                while (j + 1 < spans.Count && spans[j + 1].Char != ' ') j++;
                var sb = new System.Text.StringBuilder();
                for (int k = i; k <= j; k++) sb.Append(spans[k].Char);
                words.Add((sb.ToString(), i, j));
                i = j + 1;
            }
            // «F6 BI I»: un nominativo spezzato in più pezzi è una parola sola
            var groups = CallRepair.Join(words.ConvertAll(x => x.w), _db);
            if (groups.Count < words.Count)
            {
                var joined = new List<(string w, int i, int j)>(groups.Count);
                int at = 0;
                foreach (int n in groups)
                {
                    string w = words[at].w;
                    for (int k = 1; k < n; k++) w += words[at + k].w;
                    joined.Add((w, words[at].i, words[at + n - 1].j));
                    at += n;
                }
                words = joined;
            }
            int last = spans.Count > 0 ? spans[^1].End : 0;
            int minFrame = Math.Max(minFrame0, last - (int)(WindowSeconds * DeepCwStream.FramesPerSecond));
            var res = new List<Occurrence>();
            var used = new HashSet<(int, int, string)>();
            for (int k = 0; k < words.Count; k++)
            {
                if (spans[words[k].i].Start < minFrame) continue;
                // l'ultima parola può essere ancora in arrivo (EA1EY… di EA1EYL): si aspetta la pausa dopo
                if (spans[words[k].j].End > completeFrame) continue;
                // la parola, e la parola unita alla successiva se insieme non sono troppo lunghe
                for (int glue = 0; glue <= 1; glue++)
                {
                    if (glue == 1 && (k + 1 >= words.Count || words[k].w.Length + words[k + 1].w.Length > 9 || words[k + 1].w.Length > 6)) continue;
                    // «K 5NN» non è K5NN: un rapporto non si unisce alla parola davanti
                    if (glue == 1 && (Rst.IsReport(words[k + 1].w) || words[k + 1].w.StartsWith("5NN", StringComparison.Ordinal))) continue;
                    int ci = words[k].i, cj = glue == 1 ? words[k + 1].j : words[k].j;
                    string w = glue == 1 ? words[k].w + words[k + 1].w : words[k].w;
                    // TEST, CQ, TU… attaccati davanti o dietro si tolgono
                    bool again = true;
                    while (again)
                    {
                        again = false;
                        foreach (var t in Tokens)
                        {
                            if (w.Length > t.Length + 2 && w.StartsWith(t, StringComparison.Ordinal)) { w = w[t.Length..]; ci += t.Length; again = true; }
                            if (w.Length > t.Length + 2 && w.EndsWith(t, StringComparison.Ordinal)) { w = w[..^t.Length]; cj -= t.Length; again = true; }
                        }
                    }
                    if (w.Length < 3 || w.Length > 10) continue;
                    // «R5NN 28»: un rapporto, anche se somiglia a W5NN che esiste
                    if (CallContext.IsReport(w, k > 0 ? words[k - 1].w : "", k + 1 + glue < words.Count ? words[k + 1 + glue].w : "")) continue;
                    if (spans[cj].End > completeFrame) continue;   // la parola unita alla vicina non è ancora finita
                    var key = (spans[ci].Start, spans[cj].End, w);
                    if (_occCache.TryGetValue(key, out var cached))
                    {
                        used.Add(key);
                        if (cached.Scores.Count > 0) res.Add(cached);
                        continue;
                    }
                    var o = new Occurrence
                    {
                        Greedy = LooksLikeCall(w) ? w : "",
                        From = Math.Max(Math.Max(0, spans[ci].Start - Pad), PrevEnd(spans, ci)),
                        To = Math.Min(spans[cj].End + 1 + Pad, NextStart(spans, cj)),
                        CoreFrom = spans[ci].Start, CoreTo = spans[cj].End + 1,
                    };
                    if (o.Greedy.Length > 0) o.Scores[w] = double.NaN;
                    // pezzi della parola: la parola intera e quella senza 1 o 2 caratteri ai bordi (rumore attaccato)
                    for (int a = 0; a <= 2; a++)
                        for (int b = 0; b <= 2; b++)
                        {
                            if (w.Length - a - b < 3) continue;
                            foreach (var c in Candidates(w.Substring(a, w.Length - a - b))) o.Scores[c] = double.NaN;
                        }
                    // la parola vicina non è ancora arrivata: il tratto può cambiare, non si conserva
                    if (o.To != int.MaxValue && o.To < spans[^1].Start) { _occCache[key] = o; used.Add(key); }
                    if (o.Scores.Count == 0) continue;
                    res.Add(o);
                }
            }
            if (_occCache.Count > used.Count + 200)
                foreach (var k in new List<(int, int, string)>(_occCache.Keys)) if (!used.Contains(k)) _occCache.Remove(k);
            return res;
        }

        // il tratto non deve prendere i caratteri delle parole vicine
        private static int PrevEnd(IReadOnlyList<DecodedSpan> sp, int i)
        {
            for (int k = i - 1; k >= 0; k--) if (sp[k].Char != ' ') return sp[k].End + 1;
            return 0;
        }

        private static int NextStart(IReadOnlyList<DecodedSpan> sp, int j)
        {
            for (int k = j + 1; k < sp.Count; k++) if (sp[k].Char != ' ') return sp[k].Start;
            return int.MaxValue;
        }

        private double Prior(string c)
        {
            if (_db == null || !_db.Contains(c)) return 0;
            return KnownBonus + RateBonus * Math.Log10(Math.Max(1, _db.Rate(c)));
        }

        private double Score(Occurrence o, string c, Func<int, float[]?> row)
        {
            if (o.Scores.TryGetValue(c, out double v) && !double.IsNaN(v)) return v;
            v = SpotScore(c, o.From, o.To, row);
            o.Scores[c] = v;
            return v;
        }

        /// <summary>Nominativi noti vicini al pezzo letto: lui stesso, un elemento Morse diverso, una E/T in più o in meno, un pezzo in più all'inizio o alla fine.</summary>
        private List<string> Candidates(string b)
        {
            if (_db == null) return new List<string>();
            if (_candCache.TryGetValue(b, out var hit)) return hit;
            var res = CandidatesCore(b);
            if (_candCache.Count > 50000) _candCache.Clear();
            _candCache[b] = res;
            return res;
        }

        private List<string> CandidatesCore(string b)
        {
            var list = new List<string>();
            if (_db == null) return list;
            void Add(string c) { if (c.Length >= 3 && LooksLikeCall(c) && _db.InMain(c) && !list.Contains(c)) list.Add(c); }
            Add(b);
            for (int i = 0; i < b.Length; i++)
            {
                if (b[i] == 'E' || b[i] == 'T') Add(b.Remove(i, 1));
                if (MorseCode.Encode.TryGetValue(b[i], out var code))
                    foreach (char ch in Alphabet)
                        if (ch != b[i] && MorseCode.Encode.TryGetValue(ch, out var c2) && OneElement(code, c2))
                            Add(b[..i] + ch + b[(i + 1)..]);
                Add(b.Insert(i, "E")); Add(b.Insert(i, "T"));
            }
            Add(b + "E"); Add(b + "T");
            if (b.Length >= 4 && LooksLikeCall(b))
                foreach (var p in _db.Partial(b, 6))
                    if (p.Length - b.Length is >= 1 and <= 2 && (p.EndsWith(b, StringComparison.Ordinal) || p.StartsWith(b, StringComparison.Ordinal))) Add(p);
            return list;
        }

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
            for (int i = 0; i < l.Length; i++) if (l.Remove(i, 1) == s) return true;
            return false;
        }

        /// <summary>
        /// Quanto <paramref name="text"/> spiega il segnale del tratto [from, to) (il resto del tratto deve essere pausa): 0 se DeepCW l'ha letto
        /// proprio così, negativo quanto più il segnale va «forzato» (log-probabilità rispetto alla lettura migliore,
        /// percorso migliore del CTC).
        /// </summary>
        public static double SpotScore(string text, int from, int to, Func<int, float[]?> row)
        {
            var lab = new List<int>();
            foreach (char ch in text)
            {
                int k = DeepCwModel.Chars.IndexOf(ch);
                if (k < 0) return double.NegativeInfinity;
                lab.Add(k);
            }
            int S = 2 * lab.Count + 1;
            var a = new double[S];
            var b = new double[S];
            Array.Fill(a, double.NegativeInfinity);
            bool first = true;
            for (int t = from; t < to; t++)
            {
                var r = row(t);
                if (r == null) continue;
                double mx = double.NegativeInfinity;
                for (int c = 0; c < r.Length; c++) mx = Math.Max(mx, r[c]);
                double blank = Math.Max(r[Blank], r[Space]) - mx;
                for (int s = 0; s < S; s++)
                {
                    double v = a[s];
                    if (s > 0) v = Math.Max(v, a[s - 1]);
                    bool isBlank = (s & 1) == 0;
                    if (!isBlank && s > 1 && lab[s / 2] != lab[s / 2 - 1]) v = Math.Max(v, a[s - 2]);
                    if (first && s <= 1) v = 0;   // il tratto comincia con una pausa o con il primo carattere
                    b[s] = v + (isBlank ? blank : r[lab[s / 2]] - mx);
                }
                (a, b) = (b, a);
                first = false;
            }
            return first ? double.NegativeInfinity : Math.Max(a[S - 1], a[S - 2]);
        }

        /// <summary>
        /// Log-probabilità che il tratto di colonne [from, to) contenga esattamente il testo <paramref name="text"/>
        /// (algoritmo «forward» del CTC; lo spazio vale come vuoto, perché ai bordi della parola ci sono pause).
        /// </summary>
        public static double CtcLogLikelihood(string text, int from, int to, Func<int, float[]?> row)
        {
            var lab = new List<int>();
            foreach (char ch in text)
            {
                int k = DeepCwModel.Chars.IndexOf(ch);
                if (k < 0) return double.NegativeInfinity;
                lab.Add(k);
            }
            int L = lab.Count, S = 2 * L + 1;
            var a = new double[S];
            var b = new double[S];
            Array.Fill(a, double.NegativeInfinity);
            bool first = true;
            for (int t = from; t < to; t++)
            {
                var r = row(t);
                if (r == null) continue;
                double blank = LogAdd(r[Blank], r[Space]);
                if (first)
                {
                    a[0] = blank;
                    if (S > 1) a[1] = r[lab[0]];
                    first = false;
                    continue;
                }
                for (int s = 0; s < S; s++)
                {
                    double v = a[s];
                    if (s > 0) v = LogAdd(v, a[s - 1]);
                    bool isBlank = (s & 1) == 0;
                    if (!isBlank && s > 1 && lab[s / 2] != lab[s / 2 - 1]) v = LogAdd(v, a[s - 2]);
                    b[s] = v + (isBlank ? blank : r[lab[s / 2]]);
                }
                (a, b) = (b, a);
            }
            if (first) return double.NegativeInfinity;
            return LogAdd(a[S - 1], S > 1 ? a[S - 2] : double.NegativeInfinity);
        }

        private static double LogAdd(double x, double y)
        {
            if (double.IsNegativeInfinity(x)) return y;
            if (double.IsNegativeInfinity(y)) return x;
            return x > y ? x + Math.Log(1 + Math.Exp(y - x)) : y + Math.Log(1 + Math.Exp(x - y));
        }
    }
}
