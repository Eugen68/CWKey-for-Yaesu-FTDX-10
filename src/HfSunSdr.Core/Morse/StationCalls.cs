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

        /// <summary>Il nominativo del segnale <paramref name="id"/> dal suo testo e da quello letto (<paramref name="read"/>), o null.</summary>
        public string? Pick(int id, string text, string? read)
        {
            string own = (_own() ?? "").Trim().ToUpperInvariant();
            var db = _db();
            Func<string, bool> known = x => db?.Contains(x) == true;
            if (read != null && own.Length > 0 && read.Equals(own, StringComparison.OrdinalIgnoreCase)) read = null;
            _kept.TryGetValue(id, out var kept);
            var scores = CallRoles.Scores(text, Normalize, own);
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
            string? pick;
            int pickScore;
            int readScore = read != null && scores.TryGetValue(read, out var rs) ? rs.Score : 0;
            bool readSeen = read != null && scores.ContainsKey(read);
            if (best is { } b && b.Score >= CallRoles.Sure && (read == null || b.Call == read || !readSeen || readScore <= 0 || readScore < b.Score / 2))
            { pick = b.Call; pickScore = b.Score; }          // chi fa run, anche se il lettore ha scelto un corrispondente
            else if (read != null && (!readSeen || readScore > 0))
            { pick = read; pickScore = readScore; }
            else if (best is { } b2 && (b2.Known || scores[b2.Call].Count >= 2))
            { pick = b2.Call; pickScore = b2.Score; }
            else { pick = null; pickScore = 0; }
            // il nominativo sicuro resta: lo cambia un run nuovo alla fine del testo, o uno con più punteggio
            if (kept.Call != null && kept.Score >= CallRoles.Sure)
            {
                bool stillThere = scores.TryGetValue(kept.Call, out var ks) && ks.Score > 0;
                // il run vecchio ha tanto punteggio da tutto il testo: il cambio si vede solo in fondo
                if (CallRoles.Handover(text, kept.Call, Normalize, known, own) is { } h) { pick = h.Call; pickScore = Math.Max(h.Score, CallRoles.Sure); kept = default; }
                else if (pick != kept.Call && stillThere && pickScore <= ks.Score) { pick = kept.Call; pickScore = ks.Score; }
                else if (pick != kept.Call && !stillThere && pick == null) { pick = kept.Call; pickScore = kept.Score; }
            }
            if (_kept.Count > 2000) _kept.Clear();
            if (pick != null) _kept[id] = (pick, pick == kept.Call ? Math.Max(pickScore, kept.Score) : pickScore);
            return pick;
        }

        /// <summary>Dimentica il segnale (uscito dall'elenco).</summary>
        public void Forget(int id) => _kept.TryRemove(id, out _);
    }
}
