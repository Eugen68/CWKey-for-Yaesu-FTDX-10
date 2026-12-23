using System;
using HfSunSdr.Dsp;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>Il suono di una stazione dall'IQ: sul tono giusto, i vicini fuori dal filtro.</summary>
    public class SdrAudioTests
    {
        /// <summary>IQ con portanti a <paramref name="offsets"/> Hz dal centro (ampiezza 0,1), <paramref name="seconds"/> secondi.</summary>
        private static float[] Carriers(int rate, double seconds, params double[] offsets)
        {
            int n = (int)(rate * seconds);
            var iq = new float[2 * n];
            foreach (double f in offsets)
                for (int i = 0; i < n; i++)
                {
                    double a = 2 * Math.PI * f * i / rate;
                    iq[2 * i] += (float)(0.1 * Math.Cos(a));
                    iq[2 * i + 1] += (float)(0.1 * Math.Sin(a));
                }
            return iq;
        }

        /// <summary>Potenza a una frequenza (Goertzel).</summary>
        private static double Power(float[] x, int from, int n, double hz, int rate)
        {
            double w = 2 * Math.PI * hz / rate, c = 2 * Math.Cos(w), s1 = 0, s2 = 0;
            for (int i = from; i < from + n; i++) { double s = x[i] + c * s1 - s2; s2 = s1; s1 = s; }
            return s1 * s1 + s2 * s2 - c * s1 * s2;
        }

        private static float[] Run(SdrAudio a, float[] iq, int rate)
        {
            for (int p = 0; p < iq.Length / 2; p += 1000)
            {
                int k = Math.Min(1000, iq.Length / 2 - p);
                a.Process(iq.AsSpan(2 * p, 2 * k), k);
            }
            var outp = new float[a.Output.Count];
            a.Output.Read(outp);
            return outp;
        }

        [Theory]
        [InlineData(96000)]
        [InlineData(192000)]
        [InlineData(48000)]
        public void La_stazione_si_sente_sul_tono(int rate)
        {
            var a = new SdrAudio(rate) { PitchHz = 600, WidthHz = 500 };
            a.Tune(7_027_500, 7_025_000, false);
            var o = Run(a, Carriers(rate, 0.25, 2500), rate);
            Assert.True(o.Length > 4000);
            int n = 4800, from = o.Length - n;
            double on = Power(o, from, n, 600, SdrAudio.OutRate), off = Power(o, from, n, 1100, SdrAudio.OutRate);
            Assert.True(on > 1000 * off, $"600 Hz {on:g3}, 1100 Hz {off:g3}");
        }

        [Fact]
        public void Un_vicino_fuori_dal_filtro_non_si_sente()
        {
            const int rate = 96000;
            // la stazione a +2500 e un vicino forte a +3300 (800 Hz sopra): con 500 Hz si sente solo la stazione
            var a = new SdrAudio(rate) { PitchHz = 600, WidthHz = 500 };
            a.Tune(7_027_500, 7_025_000, false);
            var o = Run(a, Carriers(rate, 0.3, 2500, 3300), rate);
            int n = 4800, from = o.Length - n;
            double station = Power(o, from, n, 600, SdrAudio.OutRate), neighbour = Power(o, from, n, 1400, SdrAudio.OutRate);
            Assert.True(station > 10000 * neighbour, $"stazione {station:g3}, vicino {neighbour:g3}");
        }

        [Fact]
        public void Con_150_Hz_un_vicino_a_250_Hz_non_disturba_e_l_audio_va_al_decodificatore()
        {
            const int rate = 192000;
            // filtro del decodificatore a 150 Hz: un vicino forte 250 Hz sopra resta fuori; l'audio arriva al Sink, non alla coda
            var a = new SdrAudio(rate) { PitchHz = 600, WidthHz = 150 };
            a.Tune(14_030_000, 14_000_000, false);
            var got = new System.Collections.Generic.List<float>();
            a.Sink = (x, n) => { for (int i = 0; i < n; i++) got.Add(x[i]); };
            a.Process(Carriers(rate, 0.5, 30000, 30250), (int)(rate * 0.5));
            var o = got.ToArray();
            Assert.Equal(0, a.Output.Count);
            Assert.InRange(o.Length, 23900, 24100);   // 0,5 s a 48 kHz
            int n = 4800, from = o.Length - n;
            double station = Power(o, from, n, 600, SdrAudio.OutRate), neighbour = Power(o, from, n, 850, SdrAudio.OutRate);
            Assert.True(station > 1000 * neighbour, $"stazione {station:g3}, vicino {neighbour:g3}");
        }

        [Fact]
        public void Con_lo_specchio_la_stazione_resta_sul_tono()
        {
            const int rate = 96000;
            // spettro rovesciato: la stazione vera a +2500 sta a −2500 nel flusso
            var a = new SdrAudio(rate) { PitchHz = 600 };
            a.Tune(7_027_500, 7_025_000, true);
            var o = Run(a, Carriers(rate, 0.25, -2560), rate);   // 60 Hz più su in frequenza vera
            int n = 4800, from = o.Length - n;
            Assert.True(Power(o, from, n, 660, SdrAudio.OutRate) > 100 * Power(o, from, n, 540, SdrAudio.OutRate));
        }

        [Fact]
        public void La_coda_non_cresce_oltre_il_limite()
        {
            var r = new AudioRing(48000, 0.3, 0.12);
            r.Write(new float[48000]);
            Assert.Equal(5760, r.Count);          // troppo piena: si salta alla scorta
            Assert.Equal(1, r.Drops);
            var d = new float[20000];
            Assert.Equal(5760, r.Read(d));
            Assert.Equal(1, r.Underruns);         // finita: buco
            Assert.Equal(0, r.Read(d));           // senza scorta non suona
            r.Write(new float[3000]);
            Assert.Equal(0, r.Read(d));           // scorta ancora troppo poca
        }

        [Fact]
        public void In_trasmissione_l_uscita_tace_sfumando()
        {
            var r = new AudioRing(48000, 1, 0.01);
            var ones = new float[20000]; Array.Fill(ones, 1f);
            r.Write(ones);
            var d = new float[1000];
            r.Read(d);
            Assert.Equal(1f, d[999]);
            r.Muted = true;
            r.Read(d);
            Assert.InRange(d[0], 0.98f, 1f);     // niente taglio netto
            Assert.Equal(0f, d[300]);
            Assert.Equal(0f, d[999]);
            Assert.True(r.Count < 20000 - 1900);  // la coda scorre: dopo non si sente il passato
            r.Muted = false;
            r.Read(d);
            Assert.InRange(d[0], 0f, 0.02f);
            Assert.Equal(1f, d[999]);
        }

        [Fact]
        public void Dopo_un_buco_si_riparte_sfumando()
        {
            var r = new AudioRing(48000, 0.5, 0.01);
            var ones = new float[1000]; Array.Fill(ones, 1f);
            r.Write(ones);
            var d = new float[2000];
            r.Read(d);
            Assert.True(d[0] < 0.01f);            // sfuma all'inizio
            Assert.Equal(1f, d[500]);
            Assert.True(d[999] < 0.05f);          // e alla fine del buco
            Assert.Equal(0f, d[1500]);
        }

        [Fact]
        public void Dopo_una_raffica_si_recupera_senza_saltare()
        {
            // 1 s di tono a 600 Hz arriva tutto insieme: niente salti, la coda cala suonando un po' più veloce
            var r = new AudioRing(48000, 1.5, 0.15);
            var tone = new float[48000];
            for (int i = 0; i < tone.Length; i++) tone[i] = (float)Math.Sin(2 * Math.PI * 600 * i / 48000.0);
            r.Write(tone);
            var d = new float[480];
            float maxStep = 0, prev = 0;
            for (int k = 0; k < 60; k++)
            {
                r.Read(d);
                foreach (float v in d) { if (k > 0) maxStep = Math.Max(maxStep, Math.Abs(v - prev)); prev = v; }
            }
            Assert.Equal(0, r.Drops);
            Assert.True(r.Count < 48000 - 60 * 480);   // più veloce del tempo reale
            Assert.True(maxStep < 0.1f, $"salto {maxStep}");   // un 600 Hz cambia al massimo ~0,08 per campione
        }
    }
}
