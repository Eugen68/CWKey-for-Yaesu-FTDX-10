using System;
using HfSunSdr.Dsp;
using Xunit;

namespace HfSunSdr.Tests
{
    public class IqOutTests
    {
        private static float[] Tone(double hz, int rate, int pairs)
        {
            var x = new float[2 * pairs];
            for (int i = 0; i < pairs; i++) { double a = 2 * Math.PI * hz * i / rate; x[2 * i] = (float)Math.Cos(a); x[2 * i + 1] = (float)Math.Sin(a); }
            return x;
        }

        private static double Level(float[] x, int from, int pairs, double hz, int rate)
        {
            double re = 0, im = 0;
            for (int i = from; i < pairs; i++)
            {
                double a = -2 * Math.PI * hz * i / rate, c = Math.Cos(a), s = Math.Sin(a);
                re += x[2 * i] * c - x[2 * i + 1] * s; im += x[2 * i] * s + x[2 * i + 1] * c;
            }
            return Math.Sqrt(re * re + im * im) / (pairs - from);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void I_campioni_escono_identici_o_scambiati(bool swap)
        {
            var q = new IqOut(48000, 48000, 0.01, 1) { Swap = swap };
            var x = Tone(5000, 48000, 1000);
            var keep = (float[])x.Clone();
            q.Write(x, 1000);
            var y = new float[2000];
            Assert.Equal(1000, q.Read(y, 1000));
            for (int i = 0; i < 1000; i++) { Assert.Equal(x[2 * i + (swap ? 1 : 0)], y[2 * i]); Assert.Equal(x[2 * i + (swap ? 0 : 1)], y[2 * i + 1]); }
            Assert.Equal(keep, x);   // il blocco lo usano anche skimmer e decodificatore
        }

        [Fact]
        public void Un_cavo_piu_lento_riceve_la_parte_centrale_senza_immagini()
        {
            foreach (double hz in new[] { 10000.0, -20000.0 })
            {
                var q = new IqOut(192000, 48000, 0.01, 1);
                q.Write(Tone(hz, 192000, 38400), 38400);
                var y = new float[2 * 9600];
                Assert.Equal(9600, q.Read(y, 9600));
                Assert.InRange(Level(y, 200, 9600, hz, 48000), 0.97, 1.03);
            }
            // fuori dalla banda che resta: non deve ricomparire ripiegato
            var z = new IqOut(192000, 48000, 0.01, 1);
            z.Write(Tone(38000, 192000, 38400), 38400);
            var w = new float[2 * 9600];
            z.Read(w, 9600);
            Assert.True(Level(w, 200, 9600, 38000 - 48000, 48000) < 0.001);
        }

        [Fact]
        public void Vuota_o_piena_riparte_dalla_scorta()
        {
            var q = new IqOut(48000, 48000, 0.1, 0.5);
            var y = new float[2 * 4800];
            q.Write(new float[2 * 1000], 1000);
            Assert.Equal(0, q.Read(y, 480));          // sotto la scorta: silenzio
            q.Write(new float[2 * 4000], 4000);
            Assert.Equal(4800, q.Read(y, 4800));
            Assert.Equal(200, q.Read(y, 4800));
            Assert.Equal(1, q.Underruns);
            q.Write(new float[2 * 30000], 30000);
            Assert.Equal(1, q.Overruns);
            Assert.InRange(q.Count, 4800, 24000);
        }

        [Theory]
        [InlineData(192000, 48000, true)]
        [InlineData(96000, 96000, true)]
        [InlineData(192000, 44100, false)]
        [InlineData(48000, 96000, false)]
        public void Quali_frequenze_si_convertono(int a, int b, bool ok) => Assert.Equal(ok, IqOut.CanConvert(a, b));
    }
}
