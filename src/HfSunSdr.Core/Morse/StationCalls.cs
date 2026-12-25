// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Il nominativo di chi trasmette su ogni segnale dello skimmer.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Concurrent;

namespace HfSunSdr.Morse
{
    /// <summary>
    /// Il nominativo di chi trasmette su un segnale dello skimmer: quello letto (DeepCW / testo) se è chi fa run,
    /// altrimenti quello che dal testo fa run (<see cref="CallRoles"/>). Un DX in split, o una stazione in contest, dà il
    /// nominativo di ogni corrispondente («TU II2ZME/7 UP DL7AOM 5NN»): senza questo la riga cambiava nominativo a ogni
    /// QSO. Il proprio nominativo non vale mai. Una volta sicuro, il nominativo resta finché in fondo al testo non c'è
    /// chiaramente un run nuovo. Si può chiamare da qualunque thread.
    /// </summary>
    public sealed class StationCalls
    {
        private readonly Func<CallDatabase?> _db;
        private readonly Func<string> _own;
        private readonly ConcurrentDictionary<int, (string Call, int Score)> _kept = new();
        private readonly ConcurrentDictionary<string, string?> _norm = new(StringComparer.Ordinal);
        private CallDatabase? _normDb;

        public StationCalls(Func<CallDatabase?> db, Func<string> ownCall) { _db = db; _own = ownCall; }

        /// <summary>Una parola come nominativo: noto, corretto su uno noto vicino, o così com'è se ne ha la forma.</summary>
        public string? Normalize(string w)
        {
            if (!CallReader.LooksLikeCall(w)) return null;
            var db = _db();
            if (db == null) return w;
            if (!ReferenceEquals(db, _normDb) || _norm.Count > 20000) { _norm.Clear(); _normDb = db; }
            return _norm.GetOrAdd(w, x => db.Contains(x) ? x : db.Correct(x) ?? x);
        }

        /// <summary>Il testo recente riparato e come leggere le sue parole, con il voto delle ripetizioni (<see cref="CallRepair"/>).</summary>
        private (string Text, Func<string, string?> Read) Prepare(string text)
        {
            if (text.Length > CallRoles.Tail) text = text[^CallRoles.Tail..];
            var db = _db();
            text = CallRepair.Fix(text, db);
            return (text, CallRepair.Vote(text, db, Normalize));
        }

        /// <summary>I nominativi del testo con il punteggio del loro ruolo (<see cref="CallRoles.Scores"/>).</summary>
        public System.Collections.Generic.Dictionary<string, (int Score, int Last, int Count)> Scores(string text)
        {
            var (t, read) = Prepare(text);
            return CallRoles.Scores(t, read, _own());
        }

        /// <summary>Il nominativo del segnale <paramref name="id"/> dal suo testo e da quello letto (<paramref name="read"/>), o null.</summary>
        public string? Pick(int id, string text, string? read)
        {
            string own = (_own() ?? "").Trim().ToUpperInvariant();
            var db = _db();
            Func<string, bool> known = x => db?.Contains(x) == true;
            if (read != null && own.Length > 0 && read.Equals(own, StringComparison.OrdinalIgnoreCase)) read = null;
            _kept.TryGetValue(id, out var kept);
            var (fixedText, reading) = Prepare(text);
            var scores = CallRoles.Scores(fixedText, reading, own);
            // tenuto per sbaglio (letto «DL2M» mentre arrivava DL2MDZ, completato in DL2MN): nel testo non c'è mai
            if (kept.Call != null && Misread(fixedText, kept.Call, scores, known)) kept = default;
            // le letture storpiate del nominativo già sicuro contano per lui, non come una stazione nuova
            if (kept.Call != null && kept.Score >= CallRoles.Sure) CallRoles.FoldInto(scores, kept.Call);
            if (read != null && kept.Call != null && read != kept.Call && read.Length >= 5 && CallRoles.Distance(read, kept.Call, 2) <= 2) read = kept.Call;
            CallRoles.Pick? best = null;
            {
                int bestLast = -1;
                foreach (var (c, v) in scores)
                    if (v.Score > 0 && (best is not { } bb || v.Score > bb.Score || v.Score == bb.Score && v.Last > bestLast))
                    { best = new CallRoles.Pick(c, v.Score, known(c)); bestLast = v.Last; }
            }
            // quello che nel testo si ripete (o è noto) e fa più run: una lettura sola con più punteggio non lo deve coprire
            string? inText = null; (int Score, int Last, int Count) it = default;
            foreach (var (c, v) in scores)
                if (v.Score > 0 && (v.Count >= 2 || known(c)) && (inText == null || v.Score > it.Score || v.Score == it.Score && v.Last > it.Last)) { inText = c; it = v; }
            int readCount = read != null && scores.TryGetValue(read, out var rc) ? rc.Count : 0;
            string? pick;
            int pickScore;
            int readScore = read != null && scores.TryGetValue(read, out var rs) ? rs.Score : 0;
            bool readSeen = read != null && scores.ContainsKey(read);
            if (best is { } b && b.Score >= CallRoles.Sure && (read == null || b.Call == read || !readSeen || readScore <= 0 || readScore < b.Score / 2))
            { pick = b.Call; pickScore = b.Score; }          // chi fa run, anche se il lettore ha scelto un corrispondente
            else if (inText != null && it.Count >= 2 && it.Count > readCount && it.Score > readScore)
            { pick = inText; pickScore = it.Score; }         // scritto più volte del nominativo del lettore (che conosce solo il database)
            else if (read != null && (!readSeen || readScore > 0))
            { pick = read; pickScore = readScore; }
            else if (inText != null)
            { pick = inText; pickScore = it.Score; }
            else { pick = null; pickScore = 0; }
            // il nominativo sicuro resta: lo cambia un run nuovo alla fine del testo, o uno con più punteggio
            if (kept.Call != null && kept.Score >= CallRoles.Sure)
            {
                bool stillThere = scores.TryGetValue(kept.Call, out var ks) && ks.Score > 0;
                // il run vecchio ha tanto punteggio da tutto il testo: il cambio si vede solo in fondo
                if (CallRoles.Handover(fixedText, kept.Call, reading, known, own) is { } h) { pick = h.Call; pickScore = Math.Max(h.Score, CallRoles.Sure); kept = default; }
                else if (pick != kept.Call && stillThere && pickScore <= ks.Score) { pick = kept.Call; pickScore = ks.Score; }
                else if (pick != kept.Call && !stillThere && pick == null) { pick = kept.Call; pickScore = kept.Score; }
            }
            if (_kept.Count > 2000) _kept.Clear();
            if (pick != null) _kept[id] = (pick, pick == kept.Call ? Math.Max(pickScore, kept.Score) : pickScore);
            return pick;
        }

        private readonly ConcurrentDictionary<int, string> _confirmed = new();

        /// <summary>
        /// Il nominativo <paramref name="call"/> del segnale <paramref name="id"/> è scritto davvero nel testo: due volte uguale,
        /// o una volta dopo CQ / DE / TEST se è noto (e la parola è finita). Altrimenti è una correzione o una lettura sola:
        /// si mostra con «?» e non va negli spot. Una volta confermato resta (il testo vecchio scorre via).
        /// </summary>
        public bool IsConfirmed(int id, string text, string call)
        {
            if (_confirmed.TryGetValue(id, out var was) && was == call) return true;
            if (!Confirms(text, call, _db())) return false;
            if (_confirmed.Count > 2000) _confirmed.Clear();
            _confirmed[id] = call;
            return true;
        }

        /// <summary>La regola di <see cref="IsConfirmed"/> sul solo testo.</summary>
        public static bool Confirms(string text, string call, CallDatabase? db)
        {
            if (text.Length > CallRoles.Tail) text = text[^CallRoles.Tail..];
            var words = CallRoles.Words(CallRepair.Fix(text, db));
            int n = 0;
            for (int i = 0; i < words.Count; i++)
            {
                if (words[i] != call) continue;
                if (++n >= 2) return true;
                if (i > 0 && i < words.Count - 1 && (words[i - 1] is "DE" or "CQ" or "TEST" or "DX") && db?.Contains(call) == true) return true;
            }
            return false;
        }

        /// <summary>
        /// Il nominativo tenuto non è mai nel testo così com'è, mentre uno che gli somiglia è scritto uguale più volte (due se
        /// è noto, tre se no): era una lettura sbagliata, non sono storpiature sue.
        /// </summary>
        private static bool Misread(string text, string kept, System.Collections.Generic.Dictionary<string, (int Score, int Last, int Count)> scores, Func<string, bool> known)
        {
            var seen = new System.Collections.Generic.Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var w in CallRoles.Words(text))
            {
                if (w == kept) return false;
                if (CallReader.LooksLikeCall(w)) seen[w] = seen.TryGetValue(w, out int n) ? n + 1 : 1;
            }
            foreach (var (w, n) in seen)
                if (n >= (known(w) ? 2 : 3) && scores.TryGetValue(w, out var s) && s.Score > 0 && CallRoles.Distance(w, kept, 2) <= 2) return true;
            return false;
        }

        /// <summary>Dimentica il segnale (uscito dall'elenco).</summary>
        public void Forget(int id) { _kept.TryRemove(id, out _); _confirmed.TryRemove(id, out _); }
    }
}
