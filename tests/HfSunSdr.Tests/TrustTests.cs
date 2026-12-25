using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>«Trust»: QSO letti bene senza nominativo, nominativi confermati, ingresso nell'elenco.</summary>
    public class TrustTests
    {
        private static readonly CallDatabase Db = Load("RV1AT", "E77C", "F4MVK", "DL1ABC", "PA3AIN", "HA3MU", "DL1AB");
        private static CallDatabase Load(params string[] calls)
        {
            string p = Path.Combine(Path.GetTempPath(), $"cwk-trust-{Guid.NewGuid():N}.txt");
            File.WriteAllLines(p, calls);
            try { return CallDatabase.Load(p)!; } finally { File.Delete(p); }
        }
        private static SkimmerChannel Channel(int chars, int id = 1) => new(id, 10, 5) { Chars = chars };

        [Theory]
        [InlineData("CQ CQ DE DL1ABC DL1ABC K", "DL1ABC", true)]
        [InlineData("CQ DE DL1ABC K", "DL1ABC", true)]            // noto, dopo DE, parola finita
        [InlineData("CQ DE DL1AB", "DL1AB", false)]               // può ancora arrivare la C
        [InlineData("CQ DE XX9XYZ K", "XX9XYZ", false)]           // sconosciuto, una volta sola
        [InlineData("CQ DE XX9XYZ XX9XYZ K", "XX9XYZ", true)]
        [InlineData("E78CB E78CB H8CB E78CB E78CB 599", "E77C", false)]
        [InlineData("CQ CQ DE F4MVO F4MVO K", "F4MVK", false)]
        [InlineData("TU HA3MU", "HA3MU", false)]
        [InlineData("TESTRV1ATRV1AT DL3KWF", "RV1AT", true)]
        public void Il_nominativo_vale_se_e_scritto_nel_testo(string text, string call, bool ok) => Assert.Equal(ok, StationCalls.Confirms(text, call, Db));

        // 7017.02, 25 dicembre 2026: 9K2MU non è nel database; vincevano E2A (da «E2U») e TA7HOZ, il corrispondente
        private const string Kuwait1 = "OMU 9K2MU K U CT 9K2MEE T E *2MU K EAZ HOZ Q EV ZDXDXDE9 E2U TA7HOZ QRVTA7? T7?";
        private const string Kuwait2 = "N CQ CQ CQ DX DX NA/CA DE 9B2MU 9K2MU K R65N CQ TX DX NA/C SE 9K2MU 9K2MH 9K2MU B TA7HOZ QRVT7HOZGMG";

        [Theory]
        [InlineData(null)]
        [InlineData("TA7HOZ")]
        [InlineData("E2A")]
        public void Una_stazione_fuori_database_vince_se_e_ripetuta(string? read)
        {
            var db = Load("E2A", "TA7HOZ", "DL1ABC");
            var sc = new StationCalls(() => db, () => "YO9VA");
            Assert.Equal("9K2MU", sc.Pick(1, Kuwait1 + " " + Kuwait2, read));
            Assert.Equal("9K2MU", new StationCalls(() => db, () => "YO9VA").Pick(1, Kuwait2, read));
            Assert.True(sc.IsConfirmed(1, Kuwait2, "9K2MU"));
        }

        [Fact]
        public void I_nominativi_corti_non_si_inventano()
        {
            var db = Load("E2A", "E77C", "TM4S", "SP2MHS");
            Assert.Null(db.Correct("E2U"));
            Assert.Null(db.Correct("TN4S"));
            Assert.Equal("E2A", db.Correct("E2A"));
            var model = DeepCwModel.TryLoad()!;
            const int R = DeepCwModel.SampleRate;
            var st = new DeepCwStream(model, 600, 0.5);
            st.Process(new MorseSynth { SampleRate = R, Wpm = 22, SnrDb = 15, Seed = 4, PitchHz = 600 }.Generate("CQ TEST TN4S TEST TU 5NN TU"));
            st.Flush();
            Assert.NotEqual("TM4S", CallReader.Read(st, db)?.Call);
            var st2 = new DeepCwStream(model, 600, 0.5);
            st2.Process(new MorseSynth { SampleRate = R, Wpm = 22, SnrDb = 15, Seed = 4, PitchHz = 600 }.Generate("CQ TEST TM4S TEST TU 5NN TU"));
            st2.Flush();
            Assert.Equal("TM4S", CallReader.Read(st2, db)?.Call);   // letto proprio così: vale
        }

        [Fact]
        public void Ripetuti_nel_testo()
        {
            var r = new HashSet<string>();
            CallRepair.Repeated(Kuwait2, r);
            Assert.Equal(new[] { "9K2MU" }, r);
        }

        [Fact]
        public void Confermato_resta_ma_solo_quel_nominativo()
        {
            var sc = new StationCalls(() => Db, () => "YO9VA");
            Assert.True(sc.IsConfirmed(1, "CQ DE DL1ABC DL1ABC K", "DL1ABC"));
            Assert.True(sc.IsConfirmed(1, "R TNX FER CALL", "DL1ABC"));      // il testo vecchio è scorso via
            Assert.False(sc.IsConfirmed(1, "R TNX FER CALL", "PA3AIN"));
            Assert.False(sc.IsConfirmed(2, "R TNX FER CALL", "DL1ABC"));
        }

        [Fact]
        public void Nominativo_noto_confermato_entra_anche_con_testo_incollato()
        {
            const string t = "EI S TATRV1AT TESTRVEE TTRV1AT RV1AT T ERV1ATRV1 OFG5NN1N TURV1 EI RV1AT";
            Assert.Equal("trust", SkimmerRowFilter.HideReason(Channel(60), "XQ7 JOB9 KQZW PLMV RV1AT YQKJ VBQX", null, Db, true, false));
            Assert.Null(SkimmerRowFilter.HideReason(Channel(60), t, "RV1AT", Db, true, false, confirmed: true));
        }

        [Theory]
        [InlineData("GUTEN TAG LIEBER KARL WETTER HIER REGEN 5 GRAD RIG IST K3", true)]
        [InlineData("QUI TEMPO BELLO ANTENNA FILARE LUNGA 40 METRI", true)]
        [InlineData("GUTEN TAG", false)]                                  // troppo poco
        [InlineData("D D D D D D DN TE D D D D S D D E D D D D D DTE D D D D D", false)]
        [InlineData("SSSSS SSSSSSSSSS SHIEH 5SSSS EEISH TSSSES SSSSS", false)]
        public void Forma_di_un_testo(string t, bool ok) => Assert.Equal(ok, DecodeQuality.LooksLikeText(t));

        [Fact]
        public void Un_QSO_in_tedesco_letto_bene_si_mostra_e_il_rumore_manipolato_no()
        {
            var model = DeepCwModel.TryLoad()!;
            const int R = DeepCwModel.SampleRate;
            var st = new DeepCwStream(model, 600, 0.5);
            var sb = new System.Text.StringBuilder();
            st.Text += t => sb.Append(t);
            st.Process(new MorseSynth { SampleRate = R, Wpm = 24, SnrDb = 10, Jitter = 0.05, Seed = 4, PitchHz = 600 }.Generate("WETTER HIER REGEN FUENF GRAD UND DIE ANTENNE IST EIN LANGER DRAHT"));
            st.Flush();
            Assert.True(DecodeQuality.IsClear(sb.ToString(), st), $"{DecodeQuality.Confidence(st):0.00} {sb}");
            Assert.True(DecodeQuality.Score(sb.ToString(), st, Db) < DecodeQuality.Threshold);   // prima restava nascosto

            // tasto a caso
            var rnd = new Random(5); var x = new float[R * 30]; bool on = false; int left = 0; double g = 0;
            for (int i = 0; i < x.Length; i++)
            {
                if (left-- <= 0) { on = !on; left = (int)(R * (0.015 + 0.25 * Math.Pow(rnd.NextDouble(), 2))); }
                g += ((on ? 1 : 0) - g) * 0.05;
                x[i] = (float)(0.3 * g * Math.Sin(2 * Math.PI * 600 * i / R) + 0.02 * (rnd.NextDouble() - 0.5));
            }
            var st2 = new DeepCwStream(model, 600, 0.5); var sb2 = new System.Text.StringBuilder(); st2.Text += t => sb2.Append(t);
            st2.Process(x); st2.Flush();
            Assert.False(DecodeQuality.IsClear(sb2.ToString(), st2), $"{DecodeQuality.Confidence(st2):0.00} {sb2}");
        }

        [Fact]
        public void Un_colpo_di_fortuna_non_basta_ma_il_confermato_entra_subito()
        {
            var g = new SkimmerRowGate();
            var c = Channel(40);
            const string good = "TU 5NN 28 TEST CQ 5NN", bad = "XQ7 JOB9 KQZW PLMV YQKJ VBQX";
            string? At(string text, long ms, string? call = null, bool sure = false, bool trust = true) => g.HideReason(c, text, call, sure, Db, trust, false, ms);
            Assert.Equal(SkimmerRowGate.Wait, At(good, 0));
            Assert.Equal("trust", At(bad, 240));                           // subito dopo non era più buona
            Assert.Equal(SkimmerRowGate.Wait, At(good, 480));
            Assert.Equal(SkimmerRowGate.Wait, At(good, 720));
            Assert.Null(At(good, 960));
            c = Channel(40, id: 2);
            Assert.Null(At("CQ DE DL1ABC DL1ABC K", 0, "DL1ABC", true));
            c = Channel(40, id: 3);
            Assert.Null(At(good, 0, trust: false));                        // Trust spento: niente attesa
            g.Keep(new HashSet<int>());
            c = Channel(40, id: 1);
            Assert.Equal(SkimmerRowGate.Wait, At(good, 5000));             // dimenticato: ricomincia
        }
    }
}
