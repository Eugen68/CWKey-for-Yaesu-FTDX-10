// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Parole che hanno la forma di un nominativo ma sono un rapporto.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Text.RegularExpressions;

namespace HfSunSdr.Morse
{
    /// <summary>Quello che dal solo aspetto della parola non si capisce: i rapporti che sembrano nominativi.</summary>
    public static class CallContext
    {
        private static readonly Regex GluedReport = new(@"^5NN[0-9]", RegexOptions.Compiled);

        /// <summary>
        /// La parola è un rapporto, non un nominativo. «5NN2N» lo è sempre. «R5NN», «K5NN», «EM5NN» possono anche essere
        /// nominativi veri (W5NN è nel database): lo sono solo se la stazione si presenta, cioè dopo DE / CQ / TEST o
        /// ripetuti o seguiti da TEST, e non se dopo viene il progressivo o un altro rapporto.
        /// </summary>
        public static bool IsReport(string word, string prev, string next)
        {
            if (GluedReport.IsMatch(word)) return true;
            if (!word.EndsWith("5NN", StringComparison.Ordinal)) return false;
            if (next.Length > 0 && next != word && (char.IsAsciiDigit(next[0]) || Rst.IsReport(next))) return true;
            bool presents = prev is "DE" or "CQ" or "TEST" || prev == word || next == word || next is "TEST" or "CQ";
            return !presents;
        }
    }
}
