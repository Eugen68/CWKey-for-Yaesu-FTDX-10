// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Quanti segnali con DeepCW, secondo il carico dello skimmer: calmo, senza altalena.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;

namespace HfSunSdr.Dsp
{
    /// <summary>
    /// Regola il numero di segnali con DeepCW ogni 2 s, dal carico dello skimmer (tempo di calcolo / tempo reale).
    /// Un solo picco non taglia (un canale nuovo recupera i suoi 4 s di storia tutto insieme): si taglia del 20 % solo
    /// dopo due misure di fila sopra l'85 %. Si risale di 2 solo dopo tre misure di fila (6 s) sotto il 55 %:
    /// così i canali nuovi, con la loro storia, non fanno ripartire l'altalena.
    /// </summary>
    public sealed class DeepGovernor
    {
        public const int Min = 8;
        public const double High = 0.85, Low = 0.55, Cut = 0.8;
        public const int HighRuns = 2, LowRuns = 3, RaiseStep = 2;

        private int _high, _low;

        /// <summary>Segnali con DeepCW permessi adesso (0 finché non si sa).</summary>
        public int Limit { get; private set; }

        /// <summary>Una misura di carico; restituisce il nuovo limite (al più <paramref name="want"/>, almeno <see cref="Min"/>).</summary>
        public int Step(double load, int want)
        {
            if (want <= Min) { _high = _low = 0; return Limit = want; }
            int lim = Limit <= 0 || Limit > want ? want : Limit;
            if (load > High) { _high++; _low = 0; }
            else if (load < Low) { _low++; _high = 0; }
            else { _high = 0; _low = 0; }
            if (_high >= HighRuns) { lim = Math.Max(Min, (int)(lim * Cut)); _high = 0; }
            else if (_low >= LowRuns && lim < want) { lim = Math.Min(want, lim + RaiseStep); _low = 0; }
            return Limit = lim;
        }

        public void Reset() { _high = _low = 0; Limit = 0; }
    }
}
