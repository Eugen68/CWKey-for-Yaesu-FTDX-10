using System;
using System.Diagnostics;
using HfSunSdr.Dsp;
using Xunit;
using Xunit.Abstractions;

namespace HfSunSdr.Tests
{
    public class HamNoiseTests
    {
        private readonly ITestOutputHelper _out;
        public HamNoiseTests(ITestOutputHelper o) { _out = o; }

        private static double Power(float[] x, int from, int n, double hz)
        {
            double re = 0, im = 0;
            for (int i = 0; i < n; i++) { double a = 2 * Math.PI * hz * i / 48000; re += x[from + i] * Math.Cos(a); im -= x[from + i] * Math.Sin(a); }
            return (re * re + im * im) / n / n;
        }

        [Fact]
        public void Il_rumore_cala_e_il_tono_resta()
        {
            using var nr = new HamNoise();
            Assert.Equal(9600, nr.Rate);
            Assert.Equal(96, nr.Hop);
            // 6 s: tono CW a 600 Hz acceso e spento ogni 60 ms (circa 20 WPM), rumore bianco filtrato a 500 Hz attorno
            var rnd = new Random(1);
            int n = 48000 * 6;
            var x = new float[n];
            double lp = 0, lp2 = 0;
            for (int i = 0; i < n; i++)
            {
                bool on = (i / 2880) % 2 == 0;
                double noise = rnd.NextDouble() * 2 - 1;
                x[i] = (float)((on ? 0.2 * Math.Sin(2 * Math.PI * 600 * i / 48000.0) : 0) + 0.15 * noise);
            }
            var y = (float[])x.Clone();
            var sw = Stopwatch.StartNew();
            long half = 0;
            for (int o = 0; o < n; o += 960) { Run(nr, y, o, 960); if (o == n / 2) half = sw.ElapsedMilliseconds; }
            sw.Stop();
            _out.WriteLine($"primi 3 s {half} ms, ultimi 3 s {sw.ElapsedMilliseconds - half} ms");
            _out.WriteLine($"6 s di audio in {sw.ElapsedMilliseconds} ms, ritardo rete {nr.LatencySamples} campioni");
            // nelle pause (tono spento) a regime: il rumore deve calare molto; col tono acceso il 600 Hz deve restare
            int from = 48000 * 4;
            double inNoise = 0, outNoise = 0;
            for (int i = from; i < n; i++) { inNoise += x[i] * x[i]; outNoise += y[i] * y[i]; }
            double tone = Power(y, from, 48000, 600), toneIn = Power(x, from, 48000, 600);
            _out.WriteLine($"energia in {inNoise:g3} out {outNoise:g3}; tono in {toneIn:g3} out {tone:g3}");
            Assert.True(tone > toneIn * 0.1, "il tono è sparito");
            Assert.True(outNoise < inNoise, "il rumore non è calato");
        }

        [Fact]
        public void A_meta_il_tono_non_si_cancella()
        {
            // originale e rete mescolati a metà: se l'originale non fosse ritardato come la rete il tono farebbe eco o si
            // cancellerebbe; allineati il tono resta quello dell'ingresso
            using var nr = new HamNoise { Strength = 0.5 };
            int n = 48000 * 4;
            var x = new float[n];
            for (int i = 0; i < n; i++) x[i] = (i / 2880) % 2 == 0 ? (float)(0.2 * Math.Sin(2 * Math.PI * 600 * i / 48000.0)) : 0;   // CW manipolato (una portante fissa la rete la toglie)
            var y = (float[])x.Clone();
            for (int o = 0; o < n; o += 960) Run(nr, y, o, 960);
            int from = 48000 * 2;
            double toneIn = Power(x, from, 48000, 600), tone = Power(y, from, 48000, 600);
            _out.WriteLine($"tono in {toneIn:g3}, a metà {tone:g3}");
            Assert.InRange(tone / toneIn, 0.5, 1.5);
        }

        private static float[]? Run(HamNoise nr, float[] y, int o, int len)
        {
            var b = new float[len];
            Array.Copy(y, o, b, 0, len);
            nr.Process(b, len);
            Array.Copy(b, 0, y, o, len);
            return null;
        }
    }
}
