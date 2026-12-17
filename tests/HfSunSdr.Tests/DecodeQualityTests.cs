using HfSunSdr.Morse;
using Xunit;

namespace HfSunSdr.Tests
{
    public class DecodeQualityTests
    {
        [Fact]
        public void ReadableTextScoresHigh()
        {
            Assert.True(DecodeQuality.Score("CQ CQ DE IZ0JNY IZ0JNY K", null) >= DecodeQuality.Threshold);
            Assert.True(DecodeQuality.Score("R TNX FER QSO NAME IVAN QTH ROMA HW CPY BK", null) >= DecodeQuality.Threshold);
        }

        [Fact]
        public void GarbageScoresLow()
        {
            Assert.True(DecodeQuality.Score("/YGQT Q", null) < DecodeQuality.Threshold);
            Assert.True(DecodeQuality.Score("**6WO T", null) < DecodeQuality.Threshold);
            Assert.True(DecodeQuality.Score("EKB5 EIY59 K M6M TKE ET TM6", null) < DecodeQuality.Threshold);
            // righe vere dalla radio di Ivan (20 m, 10/12/2026) che la prima versione lasciava passare
            Assert.True(DecodeQuality.Score("KTN TV URST5NN5NN 5ND PE TERPE TER NR N NERHE NEU", null) < DecodeQuality.Threshold);
            Assert.True(DecodeQuality.Score("N RIG YAE SU FT 2 OOOD ES AMP BT PWR 8 0 0W", null) < DecodeQuality.Threshold);
            Assert.True(DecodeQuality.Score("69B SLTUAGN DECLAN R5S N 55N 7IM CFMTNX7344 EK34D", null) < DecodeQuality.Threshold);
            Assert.True(DecodeQuality.Score("I E* A*IT D5SE *SG 5SE **E*6*A*IET S E DSTIE *T6I", null) < DecodeQuality.CallThreshold);
        }
    }
}
