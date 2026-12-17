using HfSunSdr.Dsp;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>Una riga dell'elenco dello skimmer già mostrata non sparisce mentre la stazione trasmette.</summary>
    public class SkimmerRowFilterTests
    {
        private static SkimmerChannel Channel(int chars) => new(1, 10, 5) { Chars = chars };

        [Fact]
        public void Parola_a_meta_non_fa_sparire_una_riga_gia_mostrata()
        {
            var c = Channel(30);
            // l'ultima parola sta arrivando: «Trust» la conta come rumore e la riga nuova non entrerebbe
            const string text = "IQCZ ON6FT ON6";
            Assert.Equal("trust", SkimmerRowFilter.HideReason(c, text, null, null, trust: true, shown: false));
            Assert.Null(SkimmerRowFilter.HideReason(c, text, null, null, trust: true, shown: true));
        }

        [Fact]
        public void Riga_nuova_di_solo_rumore_non_entra()
        {
            Assert.Equal("noise", SkimmerRowFilter.HideReason(Channel(5), "E I EE T", null, null, trust: false, shown: false));
            Assert.Equal("chars", SkimmerRowFilter.HideReason(Channel(2), "EE", null, null, trust: false, shown: true));
        }

        [Fact]
        public void Riga_buona_entra()
        {
            Assert.Null(SkimmerRowFilter.HideReason(Channel(40), "CQ CQ DE YO4BEX YO4BEX K", "YO4BEX", null, trust: true, shown: false));
        }
    }
}
