using System;
using System.IO;
using HfSunSdr.Dsp;
using HfSunSdr.Morse;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>CWK Core: rilettura dei nominativi sulle probabilità di DeepCW.</summary>
    public class CallReaderTests
    {
        private static readonly Lazy<DeepCwModel> Model = new(() => DeepCwModel.TryLoad() ?? throw new Exception("modello mancante"));

        private static CallDatabase Db()
        {
            string p = Path.Combine(Path.GetTempPath(), "cwk-callreader-test.scp");
            File.WriteAllLines(p, new[] { "EA1EYL", "EA1EY", "IZ0JNY", "DL1ABC", "OK1RR" });
            return CallDatabase.Load(p)!;
        }

        private static DeepCwStream Decode(string text, double snr = 20)
        {
            var x = new MorseSynth { SampleRate = DeepCwModel.SampleRate, Wpm = 26, SnrDb = snr, Jitter = 0.05, Seed = 3, PitchHz = 600 }.Generate(text);
            var st = new DeepCwStream(Model.Value, 600, 0.5);
            st.Process(x); st.Process(new float[DeepCwModel.SampleRate * 2]); st.Flush();
            return st;
        }

        [Fact]
        public void NominativoNotoLettoPulito() => Assert.Equal("EA1EYL", CallReader.Read(Decode("CQ TEST EA1EYL TEST"), Db())?.Call);

        [Fact]
        public void SconosciutoVistoDueVolteVale() => Assert.Equal("IK0XYZ", CallReader.Read(Decode("CQ TEST IK0XYZ IK0XYZ TEST"), Db())?.Call);

        [Fact]
        public void SconosciutoVistoUnaVoltaNo() => Assert.Null(CallReader.Read(Decode("TU IK0XYZ TEST"), Db())?.Call);

        [Fact]
        public void SoloIlTestoDopoLoSchermoPulito()
        {
            var st = Decode("CQ TEST DL1ABC TEST");
            Assert.Equal("DL1ABC", CallReader.Read(st, Db())?.Call);
            Assert.Null(CallReader.Read(st, Db(), CallReader.LastFrame(st) + 1)?.Call);
        }

        [Fact]
        public void PuliziaNonCambiaIlSegnalePulito()
        {
            var x = new MorseSynth { SampleRate = DeepCwModel.SampleRate, Wpm = 26, SnrDb = 10, Seed = 5, PitchHz = 600 }.Generate("CQ TEST OK1RR OK1RR TEST");
            string Run(bool bl)
            {
                var st = new DeepCwStream(Model.Value, 600, 0.5) { Blanker = bl };
                var sb = new System.Text.StringBuilder(); st.Text += t => sb.Append(t);
                st.Process(x); st.Flush();
                return sb.ToString().Trim();
            }
            Assert.Equal(Run(false), Run(true));
        }
    }
}
