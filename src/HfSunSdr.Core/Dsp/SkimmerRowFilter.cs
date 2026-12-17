// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Quali segnali dello skimmer diventano righe dell'elenco.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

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
        /// </summary>
        public static string? HideReason(SkimmerChannel c, string text, string? call, CallDatabase? db, bool trust, bool shown)
        {
            if (c.CharCount < 3) return "chars";
            if (shown) return null;
            string tail = text.Length > 60 ? text[^60..] : text;
            if (call != null) tail = tail.Replace(call, " ");
            if (NoiseText.IsNoise(tail, call != null)) return "noise";
            if (trust && DecodeQuality.Score(text, c.DeepStream, db) < (call != null ? DecodeQuality.CallThreshold : DecodeQuality.Threshold)) return "trust";
            return null;
        }
    }
}
