using System;
using System.IO;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>Nominativi spezzati, incollati e il voto delle ripetizioni (regole di CwTextRepair, CwDecoder YO9VA).</summary>
    public class CallRepairTests
    {
        // F6BIA, EM5HTX e OH4MS sono i vicini noti che si prendevano il posto della stazione vera
        private static CallDatabase Db()
        {
            string p = Path.Combine(Path.GetTempPath(), $"cwk-repair-{Guid.NewGuid():N}.txt");
            File.WriteAllLines(p, new[] { "F6BIA", "UT5ECZ", "LZ7HQ", "OH4MDY", "OH4MS", "EM5HQ", "EM5HTX", "DL1ABC", "K9NU", "OL9HQ" });
            try { return CallDatabase.Load(p)!; } finally { File.Delete(p); }
        }

        private static string? Pick(string text, string? read = null) => new StationCalls(() => Db(), () => "YO9VA").Pick(1, text, read);

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Un_nominativo_completato_male_mentre_arriva_si_corregge(bool known)
        {
            string p = Path.Combine(Path.GetTempPath(), $"cwk-repair-{Guid.NewGuid():N}.txt");
            File.WriteAllLines(p, known ? new[] { "DL2MN", "DL2MDZ" } : new[] { "DL2MN" });
            CallDatabase db;
            try { db = CallDatabase.Load(p)!; } finally { File.Delete(p); }
            var sc = new StationCalls(() => db, () => "YO9VA");
            const string all = "CQ CQ DE DL2MDZ DL2MDZ CQ CQ DE DL2MDZ DL2MDZ BK";
            // come nello skimmer: il testo cresce una lettera alla volta, il lettore all'inizio ha detto DL2MN
            string? last = null;
            for (int n = 1; n <= all.Length; n++) last = sc.Pick(7, all[..n].Trim(), n is >= 13 and < 20 ? "DL2MN" : null);
            Assert.Equal("DL2MDZ", last);
        }

        [Fact]
        public void Una_storpiatura_non_scaccia_il_nominativo_giusto()
        {
            var sc = new StationCalls(() => Db(), () => "YO9VA");
            Assert.Equal("DL1ABC", sc.Pick(3, "CQ CQ DE DL1ABC DL1ABC K", null));
            Assert.Equal("DL1ABC", sc.Pick(3, "CQ CQ DE DL1ABC DL1ABC K CQ CQ DE DL1ABD DL1ABD DL1ABD K", null));
        }

        [Fact]
        public void Il_database_di_prova_corregge_davvero() => Assert.Equal("F6BIA", Db().Correct("F6BII"));

        [Theory]
        [InlineData("CQ DE F6BII F6BII K")]
        [InlineData("CQ DE F6BII F6BII PF6BII K")]
        [InlineData("CQ DE F6 BI I F6 BI I K")]
        [InlineData("CQDEF6BII F6BII K")]
        [InlineData("CQ DE F6BIIF6BII K")]
        [InlineData("CQ DE F6BI I F6BI I K")]
        public void Ripetuto_uguale_non_diventa_il_vicino_noto(string text)
        {
            Assert.Equal("F6BII", Pick(text));
            Assert.Equal("F6BII", Callsign.Find(text, Db()));
        }

        [Fact]
        public void Il_vicino_noto_vince_se_e_nel_testo_altrettante_volte()
        {
            Assert.Equal("F6BIA", Pick("CQ DE F6BII F6BIA K CQ DE F6BIA F6BII K"));
            Assert.Equal("F6BIA", Pick("CQ DE F6BII K"));   // letto una volta sola: si corregge come prima
        }

        [Theory]
        // confermati: ripetuti, o nel database dopo CQ / DE / TEST
        [InlineData("CQ DE LZ7 HQ TEST", "CQ DE LZ7HQ TEST")]
        [InlineData("CQTESTUT5ECZ UT5ECZTEST", "CQ TEST UT5ECZ UT5ECZ TEST")]
        [InlineData("UPK9NU 5NN", "UP K9NU 5NN")]
        [InlineData("DE YO9 VA YO9VA K", "DE YO9VA YO9VA K")]
        // non confermati: restano come sono
        [InlineData("CQ DE F6 BI I K", "CQ DE F6 BI I K")]
        [InlineData("TU LZ7 HQ 5NN", "TU LZ7 HQ 5NN")]
        [InlineData("CQ DE LZ7 HQ", "CQ DE LZ7 HQ")]        // può ancora arrivare un pezzo
        [InlineData("CQ DE LZ7 HQ A", "CQ DE LZ7 HQ A")]
        [InlineData("R 5NN TU R 5NN TU", "R 5NN TU R 5NN TU")]
        [InlineData("E 5 E E 5 E S5 IE S5 IE", "E 5 E E 5 E S5 IE S5 IE")]
        [InlineData("TUX9XX 5NN", "TUX9XX 5NN")]
        // testo vero: qui CwTextRepair da solo perdeva la stazione
        [InlineData("EM5HQ CQ EM5HQ TEST", "EM5HQ CQ EM5HQ TEST")]
        [InlineData("OH4MDY OH4MDY K RK3DZH?", "OH4MDY OH4MDY K RK3DZH?")]
        [InlineData("DL1ABC E DL1ABC E", "DL1ABC E DL1ABC E")]
        public void Testo_riparato(string raw, string fixedText)
        {
            Assert.Equal(fixedText, CallRepair.Fix(raw, Db()));
            Assert.Equal(fixedText + " ", CallRepair.Fix(raw + " ", Db()));
        }

        [Fact]
        public void DeepCW_legge_il_nominativo_spezzato()
        {
            var x = new MorseSynth { SampleRate = DeepCwModel.SampleRate, Wpm = 24, SnrDb = 20, Jitter = 0.03, Seed = 3, PitchHz = 600 }.Generate("CQ DE F6 BI I F6 BI I K");
            var st = new DeepCwStream(DeepCwModel.TryLoad()!, 600, 0.5);
            st.Process(x); st.Process(new float[DeepCwModel.SampleRate * 2]); st.Flush();
            Assert.Equal("F6BII", CallReader.Read(st, Db())?.Call);
        }
    }
}
