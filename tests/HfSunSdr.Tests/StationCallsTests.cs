using HfSunSdr.Morse;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>Nello skimmer il nominativo di una frequenza è chi fa run (o il DX in split), non chi lo chiama.</summary>
    public class StationCallsTests
    {
        private static StationCalls New(string own = "YO9VA") => new(() => null, () => own);

        // testo vero di un DX in split, decodificato da CWKey (con nominativi dei corrispondenti e rapporti attaccati)
        private const string Split =
            "IV3VZR5NN NNKNA TU WZME/7 UP IT9 IT9KHI 5NN TU II2ZME/7 UP IK7TVE5NN TU II2ZME/7 UP ILM EA5ILM5NN TU II2ZME/7 UP " +
            "0T IQ0OS 5NN G 1OS HT I9 K TU II2ZME/7 UP DL7AOM5NN DL7AOM 5NN DL7AOM 5NN";

        [Fact]
        public void DX_in_split_resta_il_DX_anche_se_il_lettore_sceglie_un_corrispondente()
        {
            var sc = New();
            Assert.Equal("II2ZME/7", sc.Pick(1, Split, "DL7AOM"));
            Assert.Equal("II2ZME/7", sc.Pick(1, Split, null));
        }

        [Fact]
        public void Nuovi_corrispondenti_non_cambiano_il_DX()
        {
            var sc = New();
            Assert.Equal("II2ZME/7", sc.Pick(1, Split, "II2ZME/7"));
            // arrivano altri corrispondenti, ripetuti più volte: il DX resta
            string more = Split + " OK8AV5NN OK8AV 5NN OK8AV 5NN EB5RR 5NN EB5RR 5NN";
            Assert.Equal("II2ZME/7", sc.Pick(1, more, "OK8AV"));
        }

        [Fact]
        public void CQ_del_DX_letto_storpiato_resta_il_DX()
        {
            var sc = New();
            Assert.Equal("II2ZME/7", sc.Pick(7, Split, null));
            string more = Split + " 3K CQ DE IIEOZME/6 I2ZTME/7 UP TU I2ZTME/7 UP CQ DE II2ZME/6 I2ZTME/7 UP";
            Assert.Equal("II2ZME/7", sc.Pick(7, more, "I2ZTME/7"));
            // da solo, «CQ DE X Y UP» basta a dire chi chiama
            Assert.Equal("I2ZTME/7", New().Pick(8, "3K CQ DE IIEOZME/6 I2ZTME/7 UP", null));
        }

        [Fact]
        public void Chi_chiama_CQ()
        {
            Assert.Equal("YO4BEX", New().Pick(2, "4BEX YO4BET JO4BEX CQ CQ YO4BEX YO4BEX K", "YO4BEX"));
            Assert.Equal("SQ5KM", New().Pick(3, "CQ TEST DE SQ5KM SQ5KM TEST", null));
        }

        [Fact]
        public void Il_proprio_nominativo_non_e_mai_la_stazione()
        {
            var sc = New("YO9VA");
            Assert.NotEqual("YO9VA", sc.Pick(4, "YO9VA 5NN TU YO9VA DE DL1ABC 5NN TU", "YO9VA"));
            Assert.Equal("DL1ABC", sc.Pick(5, "CQ DE DL1ABC DL1ABC K YO9VA 5NN TU YO9VA YO9VA", "YO9VA"));
        }

        [Fact]
        public void Un_run_nuovo_sulla_stessa_frequenza_prende_il_posto()
        {
            var sc = New();
            string old = "CQ TEST DE SQ5KM SQ5KM TEST SP1AB 5NN TU SQ5KM TEST DL2XY 5NN TU SQ5KM TEST ";
            Assert.Equal("SQ5KM", sc.Pick(6, old, "SQ5KM"));
            string now = old + "CQ TEST DE OK1RR OK1RR TEST CQ TEST DE OK1RR OK1RR TEST";
            Assert.Equal("OK1RR", sc.Pick(6, now, "SQ5KM"));
        }
    }
}
