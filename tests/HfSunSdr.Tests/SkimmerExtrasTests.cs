using System;
using System.IO;
using System.Linq;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>Giornale delle stazioni e segmenti CW dello skimmer.</summary>
    public class SkimmerExtrasTests
    {
        private static void Feed(Skimmer sk, float[] iq, double fromS, double toS)
        {
            int rate = sk.SampleRate, a = (int)(fromS * rate), b = Math.Min(iq.Length / 2, (int)(toS * rate));
            for (int i = a; i < b; i += 960) { int n = Math.Min(960, b - i); sk.Process(iq.AsSpan(2 * i, 2 * n), n); }
        }

        [Fact]
        public void Giornale_scrive_trovata_nominativo_pausa_e_uscita()
        {
            const int rate = 48000;
            var iq = new float[rate * 45 * 2];
            var syn = new MorseSynth { SampleRate = rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 };
            syn.AddToIq(iq, "CQ DE YO9VA YO9VA K", 2500, 0);
            MorseSynth.AddNoise(iq, rate, 0.1, 15);
            var sk = new Skimmer(rate) { CenterHz = 14_025_000, PausedDropSeconds = 22 };
            var w = new StringWriter();
            var j = new SkimmerJournal(w, () => new DateTime(2026, 12, 17, 10, 0, 0, DateTimeKind.Utc));
            for (double t = 0; t < 45; t += 1)
            {
                Feed(sk, iq, t, t + 1);
                j.Observe(sk.Channels, c => Callsign.Find(c.Text));
            }
            string log = w.ToString();
            Assert.Contains("FOUND", log);
            Assert.Contains("YO9VA", log);
            Assert.Contains("PAUSE", log);
            Assert.Contains("GONE", log);
            Assert.Contains("14027.50", log);
        }

        [Fact]
        public void Il_testo_visto_del_canale_si_puo_seguire()
        {
            const int rate = 48000;
            var iq = new float[rate * 10 * 2];
            var syn = new MorseSynth { SampleRate = rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 };
            syn.AddToIq(iq, "CQ DE YO9VA YO9VA K", 2500, 0);
            MorseSynth.AddNoise(iq, rate, 0.1, 15);
            var sk = new Skimmer(rate) { CenterHz = 14_025_000 };
            var got = new System.Text.StringBuilder();
            sk.ShownText += (ch, t) => { if (Math.Abs(ch.FrequencyHz - 14_027_500) < 100) got.Append(t); };
            Feed(sk, iq, 0, 10);
            Assert.Contains("YO9VA", got.ToString());
        }

        [Fact]
        public void Segmenti_CW()
        {
            Assert.True(CwSegments.Contains(7_025_000));
            Assert.False(CwSegments.Contains(7_074_000));   // FT8
            Assert.True(CwSegments.Contains(14_000_000));
            Assert.False(CwSegments.Contains(14_074_000));
        }

        [Fact]
        public void Fuori_dai_segmenti_CW_non_si_cercano_segnali()
        {
            const int rate = 48000;
            var iq = new float[rate * 8 * 2];
            var syn = new MorseSynth { SampleRate = rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 };
            // centro 7040 kHz: una stazione a 7035 (CW) e una a 7055 (fuori)
            syn.AddToIq(iq, "CQ DE YO9VA YO9VA K", -5000, 0);
            syn.AddToIq(iq, "CQ DE DL1ABC DL1ABC K", 15000, 0);
            MorseSynth.AddNoise(iq, rate, 0.1, 15);
            var sk = new Skimmer(rate) { CenterHz = 7_040_000, Allowed = CwSegments.Contains };
            Feed(sk, iq, 0, 8);
            Assert.Contains(sk.Channels, c => Math.Abs(c.FrequencyHz - 7_035_000) < 100);
            Assert.DoesNotContain(sk.Channels, c => Math.Abs(c.FrequencyHz - 7_055_000) < 100);
        }
    }
}
