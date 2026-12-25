using System;
using System.IO;
using System.Linq;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using Xunit;
using Xunit.Abstractions;

namespace HfSunSdr.Tests
{
    /// <summary>Errori visti su una registrazione vera di un contest: rapporti presi per nominativi, immagini.</summary>
    public class CallContextTests
    {
        private readonly ITestOutputHelper _out;
        public CallContextTests(ITestOutputHelper o) { _out = o; }

        private static CallDatabase Db()
        {
            string p = Path.Combine(Path.GetTempPath(), $"cwk-context-{Guid.NewGuid():N}.scp");
            File.WriteAllLines(p, new[] { "W5NN", "TM5NN", "K5NN", "OK1DOR", "DL1ABC", "TM0HQ" });
            try { return CallDatabase.Load(p)!; } finally { File.Delete(p); }
        }

        [Theory]
        [InlineData("5NN2N", "", "", true)]
        [InlineData("R5NN", "OK1DOR", "28", true)]
        [InlineData("R5NN", "OK1DOR", "5NN", true)]
        [InlineData("K5NN", "UR", "TU", true)]
        [InlineData("W5NN", "DE", "W5NN", false)]
        [InlineData("W5NN", "TU", "TEST", false)]
        [InlineData("W5NN", "CQ", "", false)]
        [InlineData("W5NN", "W5NN", "K", false)]
        [InlineData("5N0ABC", "", "", false)]
        [InlineData("DL1ABC", "", "5NN", false)]
        public void Rapporto_o_nominativo(string w, string prev, string next, bool report) => Assert.Equal(report, CallContext.IsReport(w, prev, next));

        [Theory]
        [InlineData("OK1DOR R5NN 28 TU 5NN2N TU W5NN 28 R5NN 28", null)]
        [InlineData("CQ TEST W5NN W5NN TEST DL1 5NN 28 TU W5NN TEST", "W5NN")]
        [InlineData("UR K5NN 28 TU DL1ABC TEST", "DL1ABC")]
        public void Il_testo_del_contest(string text, string? call)
        {
            var db = Db();
            if (call == null) Assert.DoesNotContain("5NN", Callsign.Find(text, db) ?? "");
            else Assert.Equal(call, Callsign.Find(text, db));
            string? pick = new StationCalls(() => db, () => "YO9VA").Pick(1, text, null);
            if (call == null) Assert.DoesNotContain("5NN", pick ?? ""); else Assert.Equal(call, pick);
        }

        [Fact]
        public void DeepCW_non_legge_W5NN_in_un_rapporto()
        {
            var model = DeepCwModel.TryLoad()!;
            string? Read(string text)
            {
                var x = new MorseSynth { SampleRate = DeepCwModel.SampleRate, Wpm = 26, SnrDb = 20, Jitter = 0.05, Seed = 3, PitchHz = 600 }.Generate(text);
                var st = new DeepCwStream(model, 600, 0.5);
                st.Process(x); st.Process(new float[DeepCwModel.SampleRate * 2]); st.Flush();
                return CallReader.Read(st, Db())?.Call;
            }
            Assert.Equal("W5NN", Read("CQ TEST W5NN W5NN TEST"));
            Assert.Null(Read("R5NN 28 K 5NN 28 TU"));
        }

        /// <summary>
        /// Le stazioni HQ mancano spesso dal database: valgono lette due volte. Una volta sola no: sulla registrazione vera metà
        /// erano pezzi di altre (T6HQ di PA6HQ).
        /// </summary>
        [Fact]
        public void Stazione_HQ_fuori_dal_database()
        {
            Assert.Equal("YL4HQ", Callsign.Find("TU YL4HQ TEST YL4HQ YL4HQ TEST", Db()));
            Assert.Null(Callsign.Find("T6HQ PA6", Db()));
        }

        // ---------------------------------------------------------------- immagini

        private const int Rate = 48000;

        /// <summary>I e Q un po' diversi: ogni segnale lascia un'immagine <paramref name="db"/> dB più debole dall'altra parte.</summary>
        private static void AddImage(float[] iq, double db)
        {
            float g = (float)Math.Pow(10, -db / 20);
            for (int i = 0; i < iq.Length; i += 2) { float a = iq[i], b = iq[i + 1]; iq[i] = a + g * a; iq[i + 1] = b - g * b; }
        }

        private static void Feed(Skimmer sk, float[] iq)
        {
            for (int i = 0; i + 960 <= iq.Length / 2; i += 960) sk.Process(iq.AsSpan(2 * i, 1920), 960);
        }

        private static bool At(Skimmer sk, double hz) => sk.Channels.Exists(c => Math.Abs(c.OffsetHz - hz) < 60);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Immagine_dall_altra_parte_del_centro(bool hide)
        {
            var iq = new float[Rate * 15 * 2];
            new MorseSynth { SampleRate = Rate, Wpm = 28, Amplitude = 0.3, Seed = 3, LeadInMs = 100 }.AddToIq(iq, "CQ IR3Z IR3Z TEST CQ IR3Z IR3Z TEST CQ IR3Z IR3Z TEST", 5000);
            AddImage(iq, 25);
            MorseSynth.AddNoise(iq, Rate, 0.017, 12);
            var sk = new Skimmer(Rate) { CenterHz = 7_020_000, HideImages = hide };
            var removed = 0; sk.ChannelRemoved += _ => removed++;
            Feed(sk, iq);
            Assert.True(At(sk, 5000));
            Assert.Equal(!hide, At(sk, -5000));
            if (hide) Assert.Equal(1, removed);   // una volta sola
        }

        [Fact]
        public void Stazione_debole_vera_sulla_frequenza_speculare_resta()
        {
            var iq = new float[Rate * 20 * 2];
            new MorseSynth { SampleRate = Rate, Wpm = 28, Amplitude = 0.3, Seed = 3, LeadInMs = 100 }.AddToIq(iq, "CQ IR3Z IR3Z TEST CQ IR3Z IR3Z TEST CQ IR3Z IR3Z TEST CQ IR3Z IR3Z TEST", 5000);
            new MorseSynth { SampleRate = Rate, Wpm = 23, Amplitude = 0.017, Seed = 4, LeadInMs = 300 }.AddToIq(iq, "CQ DE YO9VA YO9VA K CQ DE YO9VA YO9VA K", -5000);
            MorseSynth.AddNoise(iq, Rate, 0.017, 12);
            var sk = new Skimmer(Rate) { CenterHz = 7_020_000 };
            Feed(sk, iq);
            Assert.Contains(sk.Channels, c => Math.Abs(c.OffsetHz + 5000) < 60 && c.Text.Contains("YO9VA"));
        }

        [Fact]
        public void Stazione_vera_dopo_l_immagine_si_ritrova_da_capo()
        {
            var iq = new float[Rate * 40 * 2];
            new MorseSynth { SampleRate = Rate, Wpm = 28, Amplitude = 0.3, Seed = 3, LeadInMs = 100 }.AddToIq(iq, "CQ IR3Z IR3Z TEST CQ IR3Z IR3Z TEST", 5000);
            AddImage(iq, 25);
            var syn = new MorseSynth { SampleRate = Rate, Wpm = 23, Amplitude = 0.05, Seed = 4 };
            syn.AddToIq(iq, "CQ DE YO9VA YO9VA K CQ DE YO9VA YO9VA K CQ DE YO9VA K", -5000, 14_000);
            MorseSynth.AddNoise(iq, Rate, 0.017, 12);
            var sk = new Skimmer(Rate) { CenterHz = 7_020_000 };
            Feed(sk, iq);
            var ch = Assert.Single(sk.Channels, c => Math.Abs(c.OffsetHz + 5000) < 60);
            _out.WriteLine(ch.Text);
            Assert.Contains("YO9VA", ch.Text);
            Assert.DoesNotContain("IR3Z", ch.Text);
        }
    }
}
