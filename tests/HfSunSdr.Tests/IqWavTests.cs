using System;
using System.IO;
using System.Linq;
using System.Threading;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using HfSunSdr.Sdr;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>Registrazione e riproduzione dell'IQ (dallo skimmer di RttyDecoder).</summary>
    public class IqWavTests
    {
        private static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "cwkey-iq-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        [Fact]
        public void Registrazione_si_rilegge_con_centro_e_campioni()
        {
            string dir = TempDir();
            try
            {
                const int rate = 48000;
                var iq = new float[2 * rate];
                for (int i = 0; i < rate; i++) { iq[2 * i] = (float)(0.5 * Math.Cos(i * 0.01)); iq[2 * i + 1] = (float)(-0.25 * Math.Sin(i * 0.01)); }
                string name = IqRecorder.FileName(new DateTime(2026, 12, 14, 10, 15, 0, DateTimeKind.Utc), 14_025_000, rate);
                Assert.Equal("IQ_20261214_101500Z_14025000Hz_48k.wav", name);
                string path = Path.Combine(dir, name);
                using (var rec = new IqRecorder(path, rate, 14_025_000))
                    for (int i = 0; i < rate; i += 960) { var block = new float[2 * 960]; Array.Copy(iq, 2 * i, block, 0, 2 * 960); rec.Write(block, 960); }
                Assert.Equal(14_025_000, WavIqReader.CenterOf(path));
                using var r = WavIqReader.Open(path);
                Assert.Equal(rate, r.SampleRate);
                Assert.Equal(rate, r.Pairs);
                var back = new float[2 * rate];
                Assert.Equal(rate, r.Read(back, rate));
                for (int i = 0; i < 2 * rate; i++) Assert.InRange(back[i] - iq[i], -1.0 / 32768, 1.0 / 32768);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Centro_dal_nome_del_file_HDSDR()
        {
            string dir = TempDir();
            try
            {
                string path = Path.Combine(dir, "HDSDR_20261214_101500Z_7025kHz_RF.wav");
                WavIqReader.Write(path, new float[200], 100, 48000);
                Assert.Equal(7_025_000, WavIqReader.CenterOf(path));
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void La_riproduzione_riparte_da_capo()
        {
            string dir = TempDir();
            try
            {
                string path = Path.Combine(dir, "IQ_x_14025000Hz_48k.wav");
                WavIqReader.Write(path, new float[2 * 4800], 4800, 48000);   // 0,1 s
                var src = new WavIqSource(path, 14_025_000, realTime: false) { Loop = true };
                long got = 0;
                using var enough = new ManualResetEventSlim();
                src.Iq += (_, n, _) => { if (Interlocked.Add(ref got, n) > 5 * 4800) enough.Set(); };
                src.Start();
                Assert.True(enough.Wait(5000));
                src.Stop();
                Assert.Equal(14_025_000, src.CenterHz);
                src.Tune(7_000_000);   // il centro è quello della registrazione
                Assert.Equal(14_025_000, src.CenterHz);
            }
            finally { Directory.Delete(dir, true); }
        }

        [Fact]
        public void Lo_skimmer_decodifica_una_registrazione()
        {
            string dir = TempDir();
            try
            {
                const int rate = 48000;
                var iq = new float[rate * 14 * 2];
                new MorseSynth { SampleRate = rate, Wpm = 26, Amplitude = 0.1, Seed = 7, LeadInMs = 300 }.AddToIq(iq, "CQ DE YO9VA YO9VA K", -6200, 0);
                new MorseSynth { SampleRate = rate, Wpm = 30, Amplitude = 0.1, Seed = 8, LeadInMs = 300 }.AddToIq(iq, "TEST DL1XYZ DL1XYZ", 3700, 500);
                MorseSynth.AddNoise(iq, rate, 0.1, 15);
                string path = Path.Combine(dir, IqRecorder.FileName(DateTime.UtcNow, 7_025_000, rate));
                using (var rec = new IqRecorder(path, rate, 7_025_000))
                    for (int i = 0; i < iq.Length / 2; i += 960) { var b = new float[2 * 960]; Array.Copy(iq, 2 * i, b, 0, 2 * 960); rec.Write(b, 960); }

                using var r = WavIqReader.Open(path);
                var sk = new Skimmer(r.SampleRate) { CenterHz = WavIqReader.CenterOf(path)!.Value };
                var buf = new float[2 * 960];
                int n;
                while ((n = r.Read(buf, 960)) > 0) sk.Process(buf, n);
                Assert.Contains(sk.Channels, c => Math.Abs(c.FrequencyHz - 7_018_800) < 60 && c.Text.Contains("YO9VA"));
                Assert.Contains(sk.Channels, c => Math.Abs(c.FrequencyHz - 7_028_700) < 60 && c.Text.Contains("DL1XYZ"));
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
