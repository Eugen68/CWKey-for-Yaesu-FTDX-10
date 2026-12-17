using HfSunSdr.Dsp;
using Xunit;

namespace HfSunSdr.Tests
{
    public class DeepGovernorTests
    {
        [Fact]
        public void Un_picco_solo_non_taglia()
        {
            var g = new DeepGovernor();
            Assert.Equal(48, g.Step(0.6, 48));
            Assert.Equal(48, g.Step(3.6, 48));   // un canale nuovo recupera la sua storia
            Assert.Equal(48, g.Step(0.6, 48));
        }

        [Fact]
        public void Due_misure_alte_tagliano_del_venti_per_cento()
        {
            var g = new DeepGovernor();
            g.Step(0.9, 48);
            Assert.Equal(38, g.Step(1.2, 48));
            g.Step(0.9, 48);
            Assert.Equal(30, g.Step(0.9, 48));
        }

        [Fact]
        public void Si_risale_piano_solo_dopo_sei_secondi_calmi()
        {
            var g = new DeepGovernor();
            g.Step(1, 48); g.Step(1, 48);           // 38
            Assert.Equal(38, g.Step(0.3, 48));
            Assert.Equal(38, g.Step(0.3, 48));
            Assert.Equal(40, g.Step(0.3, 48));      // terza misura calma: +2
            Assert.Equal(40, g.Step(0.7, 48));      // a metà: fermo
        }

        [Fact]
        public void Non_scende_sotto_il_minimo()
        {
            var g = new DeepGovernor();
            for (int i = 0; i < 40; i++) g.Step(2, 48);
            Assert.Equal(DeepGovernor.Min, g.Limit);
        }
    }
}
