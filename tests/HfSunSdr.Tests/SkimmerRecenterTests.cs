using System;
using System.Linq;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using Xunit;
using Xunit.Abstractions;

namespace HfSunSdr.Tests
{
    /// <summary>Centro dell'IQ che segue il VFO: la stazione al centro si vede e quelle in banda non si perdono.</summary>
    public class SkimmerRecenterTests
    {
        private const int Rate = 48000;
        private readonly ITestOutputHelper _out;
        public SkimmerRecenterTests(ITestOutputHelper o) { _out = o; }

        private static void Feed(Skimmer sk, float[] iq, double fromS, double toS)
        {
            int a = (int)(fromS * Rate), b = Math.Min(iq.Length / 2, (int)(toS * Rate));
            for (int i = a; i < b; i += 480) { int n = Math.Min(480, b - i); sk.Process(iq.AsSpan(2 * i, 2 * n), n); }
        }

        /// <summary>L'IQ come se il centro fosse più in alto di <paramref name="hz"/>.</summary>
        private static float[] Moved(float[] iq, double hz)
        {
            var o = new float[iq.Length];
            for (int i = 0; i < iq.Length / 2; i++)
            {
                double w = -2 * Math.PI * hz * i / Rate, c = Math.Cos(w), s = Math.Sin(w);
                o[2 * i] = (float)(iq[2 * i] * c - iq[2 * i + 1] * s);
                o[2 * i + 1] = (float)(iq[2 * i] * s + iq[2 * i + 1] * c);
            }
            return o;
        }

        [Theory]
        [InlineData(0)]
        [InlineData(12)]
        [InlineData(-40)]
        [InlineData(75)]
        public void La_stazione_al_centro_si_vede_se_il_ricevitore_campiona_diretto(double off)
        {
            var iq = new float[Rate * 14 * 2];
            new MorseSynth { SampleRate = Rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 }.AddToIq(iq, "CQ CQ DE YO9VA YO9VA K", off, 0);
            MorseSynth.AddNoise(iq, Rate, 0.1, 15);
            var sk = new Skimmer(Rate) { CenterHz = 7_003_010, SkipCenter = false };
            Feed(sk, iq, 0, 14);
            var ch = Assert.Single(sk.Channels, c => Math.Abs(c.FrequencyHz - 7_003_010 - off) < 25);
            _out.WriteLine(ch.Text);
            Assert.Contains("YO9VA", ch.Text);

            var zeroIf = new Skimmer(Rate) { CenterHz = 7_003_010 };
            Feed(zeroIf, iq, 0, 14);
            Assert.DoesNotContain(zeroIf.Channels, c => Math.Abs(c.OffsetHz) < 100);
        }

        [Theory]
        [InlineData(3000, false)]
        [InlineData(-5230, false)]
        [InlineData(20, false)]
        [InlineData(3000, true)]
        public void Le_stazioni_restano_quando_il_centro_si_sposta(double move, bool deep)
        {
            var iq = new float[Rate * 40 * 2];
            var syn = new MorseSynth { SampleRate = Rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 };
            syn.AddToIq(iq, "CQ DE YO9VA YO9VA K", 2500, 0);
            syn.AddToIq(iq, "CQ DE DL1ABC DL1ABC K", 2500, 20_000);
            syn.AddToIq(iq, "CQ CQ DE OK1RR OK1RR K", -21_000, 0);
            MorseSynth.AddNoise(iq, Rate, 0.1, 15);
            const long c0 = 7_010_000;
            var sk = new Skimmer(Rate) { CenterHz = c0, SkipCenter = false, PauseAfterSeconds = 60, DeepModel = deep ? DeepCwModel.TryLoad()! : null, MaxDeepChannels = 4 };
            Feed(sk, iq, 0, 15);
            var ch = Assert.Single(sk.Channels, c => Math.Abs(c.FrequencyHz - c0 - 2500) < 25);
            Assert.Contains("YO9VA", ch.Text);

            sk.Recenter(c0 + (long)move);
            var iq2 = Moved(iq, move);
            Feed(sk, iq, 15, 15.05);      // l'SDR manda ancora 50 ms di IQ di prima
            Feed(sk, iq2, 15.05, 40);
            _out.WriteLine(string.Join("\n", sk.Channels.Select(c => $"{c.FrequencyHz} {c.Text}")));
            var same = Assert.Single(sk.Channels, c => Math.Abs(c.FrequencyHz - c0 - 2500) < 25);
            Assert.Equal(ch.Id, same.Id);
            Assert.Contains("YO9VA", same.Text);
            Assert.Contains("DL1ABC", same.Text);
            // OK1RR esce se è finita oltre il bordo; nessuna stazione finta
            Assert.Equal(move > 2500 ? 1 : 2, sk.Channels.Count);
        }

        [Fact]
        public void Molti_passi_piccoli_non_perdono_la_stazione()
        {
            var iq = new float[Rate * 40 * 2];
            var syn = new MorseSynth { SampleRate = Rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 };
            syn.AddToIq(iq, "CQ DE YO9VA YO9VA K", 2500, 0);
            syn.AddToIq(iq, "CQ DE DL1ABC DL1ABC K", 2500, 22_000);
            MorseSynth.AddNoise(iq, Rate, 0.1, 15);
            var sk = new Skimmer(Rate) { CenterHz = 7_010_000, SkipCenter = false, PauseAfterSeconds = 60 };
            Feed(sk, iq, 0, 15);
            int id = Assert.Single(sk.Channels).Id;
            for (int i = 1; i <= 100; i++)   // la manopola: 100 passi da 20 Hz mentre la stazione tace
            {
                sk.Recenter(7_010_000 + 20 * i);
                Feed(sk, Moved(iq, 20 * i), 15 + (i - 1) * 0.05, 15 + i * 0.05);
            }
            Feed(sk, Moved(iq, 2000), 20, 40);
            var ch = Assert.Single(sk.Channels);
            _out.WriteLine($"{ch.FrequencyHz} {ch.Text}");
            Assert.Equal(id, ch.Id);
            Assert.InRange(ch.FrequencyHz, 7_012_480, 7_012_520);
            Assert.Contains("DL1ABC", ch.Text);
        }

        [Fact]
        public void Un_cambio_di_banda_svuota_l_elenco()
        {
            var iq = new float[Rate * 12 * 2];
            new MorseSynth { SampleRate = Rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 }.AddToIq(iq, "CQ DE YO9VA YO9VA K", 2500, 0);
            MorseSynth.AddNoise(iq, Rate, 0.1, 15);
            var sk = new Skimmer(Rate) { CenterHz = 7_010_000 };
            Feed(sk, iq, 0, 12);
            Assert.NotEmpty(sk.Channels);
            sk.Recenter(14_010_000);
            Assert.Empty(sk.Channels);
            Assert.Equal(14_010_000, sk.CenterHz);
        }
    }
}
