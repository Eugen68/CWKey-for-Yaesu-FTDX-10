// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// I segmenti CW delle bande (IARU regione 1), per lo skimmer.
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

namespace HfSunSdr.Dsp
{
    /// <summary>Le parti delle bande riservate al CW nel band plan IARU regione 1 (Hz). Fuori lo skimmer non cerca segnali, se richiesto.</summary>
    public static class CwSegments
    {
        public static readonly (long From, long To)[] Region1 =
        {
            (1_810_000, 1_838_000), (3_500_000, 3_570_000), (5_351_500, 5_354_000), (7_000_000, 7_040_000),
            (10_100_000, 10_130_000), (14_000_000, 14_070_000), (18_068_000, 18_095_000), (21_000_000, 21_070_000),
            (24_890_000, 24_915_000), (28_000_000, 28_070_000), (50_000_000, 50_100_000),
        };

        /// <summary>La frequenza sta in un segmento CW.</summary>
        public static bool Contains(long hz)
        {
            foreach (var (a, b) in Region1) if (hz >= a && hz <= b) return true;
            return false;
        }
    }
}
