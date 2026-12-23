using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HfSunSdr.Spots;
using Xunit;

namespace HfSunSdr.Tests
{
    public class ClusterTests
    {
        [Theory]
        [InlineData("DX de IK0XYZ:     7025.0  IK0ABC       CQ 599                      0930Z", 7_025_000, "IK0ABC", "IK0XYZ")]
        [InlineData("DX de DL1ABC-#:  14025.10  K1ABC/P      CW 22 dB 28 WPM CQ         1201Z JO40", 14_025_100, "K1ABC/P", "DL1ABC-#")]
        [InlineData("dx de ea3x:  3512.5 OH2BH tnx 2359Z", 3_512_500, "OH2BH", "EA3X")]
        public void Riconosce_le_righe_DX_de(string line, long hz, string call, string spotter)
        {
            var s = ClusterClient.Parse(line);
            Assert.NotNull(s);
            Assert.Equal(hz, s!.FrequencyHz);
            Assert.Equal(call, s.Call);
            Assert.Equal(spotter, s.Spotter);
        }

        [Theory]
        [InlineData("IZ0JNY de IK0XYZ-2 28-Nov-2026 0930Z dxspider >")]
        [InlineData("WWV de W0MU <18>:   SFI=150, A=5, K=1")]
        [InlineData("")]
        public void Ignora_il_resto(string line) => Assert.Null(ClusterClient.Parse(line));

        [Fact]
        public void Tiene_gli_spot_recenti_nella_banda()
        {
            var c = new ClusterClient("x", 1, "IZ0JNY");
            c.Add(new ClusterSpot(7_025_000, "IK0ABC", "A", "", DateTime.UtcNow));
            c.Add(new ClusterSpot(7_026_000, "IK0OLD", "A", "", DateTime.UtcNow.AddHours(-1)));
            c.Add(new ClusterSpot(14_025_000, "K1ABC", "A", "", DateTime.UtcNow));
            c.Add(new ClusterSpot(7_025_200, "IK0ABC", "B", "", DateTime.UtcNow));   // lo stesso nominativo: vince l'ultimo
            var l = c.Spots(7_000_000, 7_100_000);
            Assert.Single(l);
            Assert.Equal(7_025_200, l[0].FrequencyHz);
        }

        [Fact]
        public void Connessione_controllata_dal_sistema()
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            ClusterClient.KeepAlive(s);
            Assert.NotEqual(0, (int)s.GetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive)!);
            Assert.Equal(60, (int)s.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime)!);
            Assert.Equal(10, (int)s.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval)!);
            Assert.Equal(3, (int)s.GetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount)!);
        }

        [Fact]
        public async Task Login_e_spot_da_un_server_telnet()
        {
            var srv = new TcpListener(IPAddress.Loopback, 0);
            srv.Start();
            int port = ((IPEndPoint)srv.LocalEndpoint).Port;
            string? login = null;
            var server = Task.Run(async () =>
            {
                using var cli = await srv.AcceptTcpClientAsync();
                var st = cli.GetStream();
                await st.WriteAsync(Encoding.ASCII.GetBytes("Welcome to the cluster\r\nPlease enter your call: "));
                var buf = new byte[64];
                int n = await st.ReadAsync(buf);
                login = Encoding.ASCII.GetString(buf, 0, n).Trim();
                await st.WriteAsync(Encoding.ASCII.GetBytes("DX de IK0XYZ:     7025.0  IK0ABC       CQ          0930Z\r\nDX de IK0XYZ:  7031"));
                await Task.Delay(200);
                await st.WriteAsync(Encoding.ASCII.GetBytes(".5  OH2BH   up 1     0931Z\r\n"));
                await Task.Delay(1500);
            });
            using var c = new ClusterClient("127.0.0.1", port, "iz0jny");
            int got = 0;
            c.SpotReceived += _ => Interlocked.Increment(ref got);
            c.Start();
            for (int i = 0; i < 50 && got < 2; i++) await Task.Delay(100);
            Assert.Equal("IZ0JNY", login);
            Assert.Equal(2, got);
            var l = c.Spots(7_000_000, 7_100_000);
            Assert.Equal(new[] { "IK0ABC", "OH2BH" }, l.ConvertAll(s => s.Call));
            Assert.Equal(7_031_500, l[1].FrequencyHz);
            srv.Stop();
        }
    }
}
