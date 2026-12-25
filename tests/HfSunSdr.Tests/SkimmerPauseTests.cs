using System;
using System.Linq;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using Xunit;
using Xunit.Abstractions;

namespace HfSunSdr.Tests
{
    /// <summary>Le idee prese dallo skimmer di RttyDecoder (YO9VA): l'inizio della chiamata e le stazioni in pausa.</summary>
    public class SkimmerPauseTests
    {
        private readonly ITestOutputHelper _out;
        public SkimmerPauseTests(ITestOutputHelper o) { _out = o; }

        private static void Feed(Skimmer sk, float[] iq, double fromS, double toS)
        {
            int rate = sk.SampleRate, a = (int)(fromS * rate), b = Math.Min(iq.Length / 2, (int)(toS * rate));
            for (int i = a; i < b; i += 960) { int n = Math.Min(960, b - i); sk.Process(iq.AsSpan(2 * i, 2 * n), n); }
        }

        [Fact]
        public void Stazione_che_tace_resta_in_pausa_e_riprende_sulla_stessa_riga()
        {
            const int rate = 48000;
            var iq = new float[rate * 60 * 2];
            var syn = new MorseSynth { SampleRate = rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 };
            syn.AddToIq(iq, "CQ DE YO9VA YO9VA K", 2500, 0);
            syn.AddToIq(iq, "TEST YO9VA TEST", 2500, 40_000);
            MorseSynth.AddNoise(iq, rate, 0.1, 15);
            var sk = new Skimmer(rate) { CenterHz = 14_025_000 };

            Feed(sk, iq, 0, 10);
            var ch = Assert.Single(sk.Channels, c => Math.Abs(c.OffsetHz - 2500) < 60);
            Assert.False(ch.Paused);
            Assert.Contains("YO9VA", ch.Text);

            Feed(sk, iq, 10, 32);   // ~25 s di silenzio: in pausa, ma ancora nell'elenco col suo testo
            Assert.True(ch.Paused);
            Assert.Contains(sk.Channels, c => c.Id == ch.Id);
            Assert.Equal(1, sk.PausedCount);
            Assert.Contains("YO9VA", ch.Text);

            Feed(sk, iq, 32, 60);   // torna sulla stessa frequenza: stessa riga
            _out.WriteLine(ch.Text);
            Assert.False(ch.Paused);
            Assert.Contains(sk.Channels, c => c.Id == ch.Id);
            Assert.Contains("TEST", ch.Text);
        }

        [Fact]
        public void Senza_piu_DeepCw_il_testo_va_avanti_e_poi_torna()
        {
            const int rate = 48000;
            var iq = new float[rate * 60 * 2];
            var syn = new MorseSynth { SampleRate = rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 };
            syn.AddToIq(iq, "CQ DE YO9VA YO9VA K", 2500, 0);
            syn.AddToIq(iq, "CQ DE DL1ABC DL1ABC K", 2500, 20_000);
            syn.AddToIq(iq, "CQ DE OK1RR OK1RR K", 2500, 40_000);
            MorseSynth.AddNoise(iq, rate, 0.1, 15);
            var sk = new Skimmer(rate) { CenterHz = 14_025_000, DeepModel = DeepCwModel.TryLoad()!, MaxDeepChannels = 4, PauseAfterSeconds = 60 };
            var shown = new System.Text.StringBuilder();
            sk.ShownText += (c, x) => { if (Math.Abs(c.OffsetHz - 2500) < 60) shown.Append(x); };
            Feed(sk, iq, 0, 18);
            var ch = Assert.Single(sk.Channels, c => Math.Abs(c.OffsetHz - 2500) < 60);
            Assert.NotNull(ch.DeepStream);
            Assert.Contains("YO9VA", ch.Text);

            sk.MaxDeepChannels = 0;       // il PC non tiene il passo
            Feed(sk, iq, 18, 38);
            _out.WriteLine(ch.Text);
            Assert.False(ch.HasDeep);
            Assert.Null(ch.DeepStream);   // il nominativo si legge dal testo, non dal flusso fermo
            Assert.Contains("DL1ABC", ch.Text);

            sk.MaxDeepChannels = 4;
            Feed(sk, iq, 38, 60);
            _out.WriteLine(ch.Text);
            Assert.NotNull(ch.DeepStream);
            Assert.Contains("OK1RR OK1RR", ch.Text);
            Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(ch.Text, "DE OK1RR").Count);   // non letto due volte
            Assert.Contains("DL1ABC", shown.ToString());
        }

        [Fact]
        public void Uno_skimmer_nuovo_non_riusa_i_numeri()
        {
            const int rate = 48000;
            var iq = new float[rate * 8 * 2];
            new MorseSynth { SampleRate = rate, Wpm = 26, Amplitude = 0.1, Seed = 3, LeadInMs = 300 }.AddToIq(iq, "CQ DE YO9VA YO9VA K", 2500, 0);
            MorseSynth.AddNoise(iq, rate, 0.1, 15);
            int[] Ids() { var sk = new Skimmer(rate) { CenterHz = 14_025_000 }; Feed(sk, iq, 0, 8); return sk.Channels.Select(c => c.Id).ToArray(); }
            var first = Ids();
            var second = Ids();
            Assert.NotEmpty(first);
            Assert.NotEmpty(second);
            Assert.Empty(first.Intersect(second));   // il nominativo tenuto per un numero non passa a un'altra stazione
        }

        [Fact]
        public void Stazione_in_pausa_esce_dopo_il_tempo_massimo()
        {
            const int rate = 48000;
            var iq = new float[rate * 40 * 2];
            new MorseSynth { SampleRate = rate, Wpm = 26, Amplitude = 0.1, Seed = 4, LeadInMs = 300 }.AddToIq(iq, "CQ DE YO9VA YO9VA K", -4000, 0);
            MorseSynth.AddNoise(iq, rate, 0.1, 15);
            var sk = new Skimmer(rate) { CenterHz = 7_020_000, PausedDropSeconds = 25 };
            Feed(sk, iq, 0, 40);
            Assert.DoesNotContain(sk.Channels, c => Math.Abs(c.OffsetHz + 4000) < 60);
        }

        [Fact]
        public void DeepCw_riceve_anche_l_inizio_della_chiamata()
        {
            var model = DeepCwModel.TryLoad();
            if (model == null) return;
            const int rate = 48000;
            var iq = new float[rate * 12 * 2];
            new MorseSynth { SampleRate = rate, Wpm = 24, Amplitude = 0.05, Seed = 5, LeadInMs = 200, Jitter = 0.02 }
                .AddToIq(iq, "CQ DE YO9VA K", 3300, 0);
            MorseSynth.AddNoise(iq, rate, 0.05, 12);
            string Run(double history)
            {
                var sk = new Skimmer(rate) { CenterHz = 14_025_000, DeepModel = model, HistorySeconds = history };
                Feed(sk, iq, 0, 12);
                var ch = sk.Channels.OrderBy(c => Math.Abs(c.OffsetHz - 3300)).First();
                return ch.Text.Trim();
            }
            string without = Run(0), with = Run(4);
            _out.WriteLine($"senza: «{without}»   con 4 s: «{with}»");
            Assert.StartsWith("CQ DE YO9VA", with);
        }
    }
}
