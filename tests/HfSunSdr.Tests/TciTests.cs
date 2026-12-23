using System;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HfSunSdr.Dsp;
using HfSunSdr.Settings;
using HfSunSdr.Tci;
using Xunit;
using Xunit.Abstractions;

namespace HfSunSdr.Tests
{
    public class TciTests
    {
        private readonly ITestOutputHelper _out;
        public TciTests(ITestOutputHelper o) { _out = o; }

        [Fact]
        public void Escapes_reserved_characters_as_the_spec_says()
        {
            Assert.Equal("TU~ 5NN* QTH^ ROMA", TciClient.EscapeCw("tu, 5nn; qth: roma"));
            Assert.Equal("CQ |SK| >FAST", TciClient.EscapeCw(" cq |sk| >fast\n"));
        }

        [Fact]
        public void Parses_state_commands()
        {
            var c = new TciClient("127.0.0.1", 40001);
            c.OnText("protocol:ExpertSDR3,2.1;device:SunSDR2DX;vfo:0,0,7025500;vfo:0,1,7030000;vfo:1,0,14000000;modulation:0,CW;trx:0,true;cw_macros_speed:28;rx_sensors:0,-73.5;");
            Assert.Equal("SunSDR2DX", c.Device);
            Assert.Equal(7025500, c.FreqA);
            Assert.Equal(7030000, c.FreqB);
            Assert.Equal("cw", c.Modulation);
            Assert.True(c.IsCw);
            Assert.True(c.Trx);
            Assert.Equal(28, c.CwMacrosSpeed);
            Assert.Equal(-73.5f, c.RxDbm);
            c.OnText("modulation:0,cwl;");
            Assert.True(c.IsCwLower);
        }

        [Fact]
        public void Reads_audio_block_header()
        {
            var c = new TciClient("127.0.0.1", 40001);
            float[]? got = null; int rate = 0;
            c.RxAudio += (x, n, r) => { got = x[..n]; rate = r; };
            var samples = new float[] { 0.1f, -0.2f, 0.3f };
            c.OnBinary(TciClient.BuildAudioBlock(0, 12000, samples, channels: 2), 64 + 3 * 2 * 4);
            Assert.Equal(12000, rate);
            Assert.Equal(samples, got);
        }

        [Fact]
        public void Macro_variables_are_expanded()
        {
            var s = new AppSettings { MyCall = "iz0jny", Call = "ik0abc", Rst = "579", Nr = 7, Name = "Ivan" };
            Assert.Equal("IK0ABC DE IZ0JNY 579 007 IVAN", s.Expand("{CALL} de {MYCALL} {RST} {NR} {name}"));
        }

        [Fact]
        public async Task End_to_end_with_simulated_radio()
        {
            int port = 40500 + Random.Shared.Next(400);
            using var sim = new TciSimulator(port) { Text = "CQ DE IK0ABC IK0ABC K", Wpm = 30, SnrDb = 20, PitchHz = 600 };
            sim.Start();
            using var client = new TciClient("127.0.0.1", port);
            var rx = new CwReceiver(600, 100) { AutoTrack = false };
            var text = new StringBuilder();
            var mon = new StringBuilder();
            bool empty = false;
            rx.Decoder.Text += s => { lock (text) text.Append(s); };
            client.RxAudio += (x, n, r) => rx.Process(x, n, r);
            client.CwMonitor += s => { lock (mon) mon.Append(s); };
            client.CwQueueEmpty += () => empty = true;
            client.Start();

            var until = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < until && !Helpers.Normalize(text.ToString()).Contains("IK0ABC IK0ABC K")) await Task.Delay(100);
            _out.WriteLine(text.ToString());
            Assert.Equal("SunSDR2DX", client.Device);
            Assert.Equal(7_025_000, client.FreqA);
            Assert.Contains("IK0ABC IK0ABC K", Helpers.Normalize(text.ToString()));

            Assert.True(await client.SetCwMacrosSpeedAsync(25));
            Assert.True(await client.SetCwMacrosDelayAsync(30));
            Assert.True(await client.SetXitAsync(true, -40));
            Assert.True(await client.SendCwAsync("TU, 73"));
            until = DateTime.UtcNow.AddSeconds(5);
            while (DateTime.UtcNow < until && !empty) await Task.Delay(50);
            Assert.True(empty);
            Assert.Equal("TU, 73", mon.ToString());
            Assert.Contains("cw_macros:0,TU~ 73", sim.Received);
            Assert.Contains("audio_start:0", sim.Received);
            Assert.Contains("cw_macros_speed:25", sim.Received);
            Assert.Contains("cw_macros_delay:30", sim.Received);
            Assert.Equal(30, client.CwMacrosDelay);
            Assert.Contains("xit_offset:0,-40", sim.Received);
            Assert.Contains("xit_enable:0,true", sim.Received);
            Assert.True(client.Xit);
            Assert.Equal(-40, client.XitHz);
        }
    }
}

namespace HfSunSdr.Tests
{
    public class TciIqTests
    {
        [Fact]
        public async System.Threading.Tasks.Task Skimmer_over_tci_iq_stream()
        {
            int port = 41000 + System.Random.Shared.Next(400);
            using var sim = new HfSunSdr.Tci.TciSimulator(port) { SnrDb = 12 };
            sim.Start();
            using var client = new HfSunSdr.Tci.TciClient("127.0.0.1", port) { AudioWanted = false, IqWanted = 48000 };
            HfSunSdr.Dsp.Skimmer? sk = null;
            client.IqData += (iq, pairs, rate, center) =>
            {
                sk ??= new HfSunSdr.Dsp.Skimmer(rate);
                if (sk.CenterHz != center) sk.SetCenter(center);
                sk.Process(iq, pairs);
            };
            client.Start();
            var until = System.DateTime.UtcNow.AddSeconds(14);
            while (System.DateTime.UtcNow < until && !(sk?.Channels.Exists(c => c.Text.Contains("DL1XYZ")) ?? false)) await System.Threading.Tasks.Task.Delay(200);
            Assert.NotNull(sk);
            var ch = sk!.Channels.Find(c => c.Text.Contains("DL1XYZ"));
            Assert.NotNull(ch);
            Assert.InRange(ch!.FrequencyHz, 7_025_000 - 6200 - 50, 7_025_000 - 6200 + 50);
            Assert.Contains("iq_start:0", sim.Received);
        }
    }
}

namespace HfSunSdr.Tests
{
    public class SpotServerTests
    {
        [Fact]
        public void Formats_cluster_line()
        {
            string l = HfSunSdr.Spots.SpotServer.Format("IZ0JNY", 7025040, "IK0ABC", 24, 22, true, new System.DateTime(2026, 11, 27, 18, 52, 0));
            Assert.StartsWith("DX de IZ0JNY-#:   7025.0  IK0ABC ", l);
            Assert.Contains(" CW  24 dB 22 WPM CQ", l);
            Assert.EndsWith(" 1852Z", l);
            Assert.Equal(75, l.Length);
        }

        [Fact]
        public async System.Threading.Tasks.Task Logger_receives_spot_once()
        {
            int port = 47300 + System.Random.Shared.Next(500);
            using var srv = new HfSunSdr.Spots.SpotServer(port, "IZ0JNY");
            srv.Start();
            using var c = new System.Net.Sockets.TcpClient();
            await c.ConnectAsync("127.0.0.1", port);
            var s = c.GetStream();
            var buf = new byte[4096];
            await s.ReadAsync(buf);
            await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes("IZ0JNY\r\n"));
            await System.Threading.Tasks.Task.Delay(300);
            await s.ReadAsync(buf);
            Assert.True(srv.Spot(7025000, "IK0ABC", 20, 25, true));
            Assert.False(srv.Spot(7025100, "IK0ABC", 20, 25, true));   // doppione
            int n = await s.ReadAsync(buf);
            string got = System.Text.Encoding.ASCII.GetString(buf, 0, n);
            Assert.StartsWith("DX de IZ0JNY-#:", got);
            Assert.Contains("IK0ABC", got);
        }

        [Fact]
        public async System.Threading.Tasks.Task Logger_che_non_legge_non_blocca()
        {
            int port = 47800 + System.Random.Shared.Next(500);
            using var srv = new HfSunSdr.Spots.SpotServer(port, "IZ0JNY") { WriteTimeout = System.TimeSpan.FromMilliseconds(500) };
            srv.Start();
            using var c = new System.Net.Sockets.TcpClient { ReceiveBufferSize = 4096 };
            await c.ConnectAsync("127.0.0.1", port);
            await c.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes("A\r\n"));
            for (int i = 0; i < 100 && srv.ClientCount == 0; i++) await System.Threading.Tasks.Task.Delay(20);
            Assert.Equal(1, srv.ClientCount);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < 8000; i++) srv.Spot(7_000_000 + i * 500L, "IK0ABC", 20, 25, true);
            Assert.True(sw.Elapsed.TotalSeconds < 5, $"{sw.Elapsed.TotalSeconds:0.0} s");
            for (int i = 0; i < 200 && srv.ClientCount > 0; i++) await System.Threading.Tasks.Task.Delay(20);
            Assert.Equal(0, srv.ClientCount);   // scollegato
        }
    }
}
