using HfSunSdr.Logging;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>I messaggi del Remote control di Log4OM (Remote Control interface v1.1).</summary>
    public class Log4OmRemoteTests
    {
        [Fact]
        public void SetCallsign_e_ClearUI()
        {
            string set = Log4OmRemote.Message(" ii2zme/7 ");
            Assert.StartsWith("<RemoteControlRequest><MessageId>", set);
            Assert.Contains("<RemoteControlMessage>SetCallsign</RemoteControlMessage><Callsign>II2ZME/7</Callsign>", set);
            Assert.EndsWith("</RemoteControlRequest>", set);
            Assert.Contains("<RemoteControlMessage>ClearUI</RemoteControlMessage>", Log4OmRemote.Message(""));
            Assert.DoesNotContain("<Callsign>", Log4OmRemote.Message(""));
        }
    }
}
