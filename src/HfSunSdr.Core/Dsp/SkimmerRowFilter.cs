// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Quali segnali dello skimmer diventano righe dell'elenco.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using HfSunSdr.Morse;

namespace HfSunSdr.Dsp
{
    /// <summary>
    /// I filtri di qualità dell'elenco dello skimmer (testo minimo, solo rumore, «Trust»), uguali per la finestra e per
    /// sunkey-cli. Il punteggio di «Trust» guarda gli ultimi caratteri e oscilla mentre la stazione trasmette: una riga
    /// già mostrata quindi resta (finché il segnale c'è, anche in pausa), altrimenti sparirebbe e tornerebbe a ogni parola.
    /// </summary>
    public static class SkimmerRowFilter
    {
        /// <summary>
        /// Perché il segnale non si mostra (null: si mostra). <paramref name="shown"/>: la riga c'era già; allora contano
        /// solo i caratteri minimi (i filtri di qualità decidono una volta sola, all'ingresso).
        /// <paramref name="confirmed"/>: il nominativo è confermato dal testo (<see cref="StationCalls.IsConfirmed"/>).
        /// </summary>
        public static string? HideReason(SkimmerChannel c, string text, string? call, CallDatabase? db, bool trust, bool shown, bool confirmed = false)
        {
            if (c.CharCount < 3) return "chars";
            if (shown) return null;
            string tail = text.Length > 60 ? text[^60..] : text;
            if (call != null) tail = tail.Replace(call, " ");
            if (NoiseText.IsNoise(tail, call != null)) return "noise";
            if (!trust) return null;
            // un nominativo noto e confermato basta: il resto può essere di chi lo chiama, o lettere incollate
            if (call != null && confirmed && db?.Contains(call) == true) return null;
            // i nominativi incollati («TESTRV1ATRV1AT») contano divisi
            string fixedText = CallRepair.Fix(text.Length > 160 ? text[^160..] : text, db);
            if (DecodeQuality.Score(fixedText, c.DeepStream, db) >= (call != null ? DecodeQuality.CallThreshold : DecodeQuality.Threshold)) return null;
            return DecodeQuality.IsClear(text, c.DeepStream) ? null : "trust";
        }
    }

    /// <summary>
    /// L'ingresso delle righe nell'elenco: come <see cref="SkimmerRowFilter"/>, ma con «Trust» una riga entra solo se resta
    /// buona per un momento (il rumore ogni tanto «indovina» una parola, e la riga restava poi per minuti). Un nominativo
    /// confermato non aspetta. Un segnale il cui testo non è cambiato non si ricalcola.
    /// </summary>
    public sealed class SkimmerRowGate
    {
        /// <summary>Per quanto la riga deve restare buona prima di entrare (ms).</summary>
        public const int HoldMs = 450;
        /// <summary>«Buona, ma da troppo poco»: il motivo di una riga che sta per entrare.</summary>
        public const string Wait = "wait";

        private sealed class State { public string Text = ""; public string? Call, Why; public bool Confirmed, Trust; public CallDatabase? Db; public long GoodSince = -1; }
        private readonly Dictionary<int, State> _st = new();

        /// <summary>Perché il segnale non si mostra (null: si mostra). <paramref name="nowMs"/>: un orologio in millisecondi.</summary>
        public string? HideReason(SkimmerChannel c, string text, string? call, bool confirmed, CallDatabase? db, bool trust, bool shown, long nowMs)
        {
            if (c.CharCount < 3) return "chars";
            if (shown) return null;
            if (!_st.TryGetValue(c.Id, out var s)) _st[c.Id] = s = new State { Text = "\0" };
            if (s.Text != text || s.Call != call || s.Confirmed != confirmed || s.Trust != trust || !ReferenceEquals(s.Db, db))
            {
                s.Why = SkimmerRowFilter.HideReason(c, text, call, db, trust, false, confirmed);
                s.Text = text; s.Call = call; s.Confirmed = confirmed; s.Trust = trust; s.Db = db;
            }
            if (s.Why != null) { s.GoodSince = -1; return s.Why; }
            if (!trust || call != null && confirmed) return null;
            if (s.GoodSince < 0) s.GoodSince = nowMs;
            return nowMs - s.GoodSince >= HoldMs ? null : Wait;
        }

        /// <summary>Dimentica i segnali che non ci sono più.</summary>
        public void Keep(HashSet<int> ids)
        {
            foreach (var id in new List<int>(_st.Keys)) if (!ids.Contains(id)) _st.Remove(id);
        }
    }
}
