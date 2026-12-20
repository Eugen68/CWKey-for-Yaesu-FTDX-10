using System;
using System.Net;
using HfSunSdr.Sdr;
using Xunit;

namespace HfSunSdr.Tests
{
    public class HpsdrTests
    {
        [Theory]
        [InlineData(48000, 0)]
        [InlineData(96000, 1)]
        [InlineData(192000, 2)]
        [InlineData(384000, 3)]
        [InlineData(1_000_000, 3)]
        public void Frequenza_di_campionamento(int rate, int code)
        {
            Assert.Equal(code, HpsdrIqSource.RateCode(rate));
            Assert.Equal(48000 << code, new HpsdrIqSource(rate, "127.0.0.1").SampleRate);
        }

        [Fact]
        public void Pacchetto_EP2_con_frequenza_e_mai_MOX()
        {
            // anche se qualcuno passasse una parola con il bit MOX acceso, nel pacchetto resta spento
            var p = HpsdrIqSource.Ep2Packet(0x01020304, HpsdrIqSource.ConfigWord(2), new byte[] { 0x05, 0, 0, 0, 0 });
            Assert.Equal(1032, p.Length);
            Assert.Equal(new byte[] { 0xEF, 0xFE, 0x01, 0x02, 1, 2, 3, 4 }, p[..8]);
            Assert.Equal(new byte[] { 0x7F, 0x7F, 0x7F, 0x00, 0x02, 0x00, 0x00, 0x04 }, p[8..16]);
            Assert.Equal(0x04, p[520 + 3]);   // 0x05 con MOX tolto
            var f = HpsdrIqSource.Rx1FreqWord(14_030_000);
            Assert.Equal(new byte[] { 0x04, 0x00, 0xD6, 0x14, 0xB0 }, f);   // 14 030 000 = 0x00D614B0
        }

        [Fact]
        public void Risposta_del_TRX_duo()
        {
            // la risposta vera del TRX-duo (fventuri v0.7.0, «SDR receiver compatible with HPSDR»)
            byte[] r = Convert.FromHexString("effe02002632f01b5a1901525f504954415941080000000000000000000000000000000000000000" + new string('0', 40));
            var d = HpsdrIqSource.ParseDiscovery(r, IPAddress.Parse("192.168.1.100"))!;
            Assert.Equal("00:26:32:F0:1B:5A", d.Mac);
            Assert.Equal(25, d.CodeVersion);
            Assert.Equal(1, d.BoardId);
            Assert.False(d.Busy);
            Assert.Equal("TRX-duo / Red Pitaya 192.168.1.100", d.Name);
            Assert.Null(HpsdrIqSource.ParseDiscovery(new byte[] { 0xEF, 0xFE, 0x01, 0, 0, 0, 0, 0, 0, 0, 0 }, IPAddress.Loopback));
        }

        [Fact]
        public void Pacchetto_EP6_con_Q_invertita_e_saturazione()
        {
            var p = new byte[1032];
            p[0] = 0xEF; p[1] = 0xFE; p[2] = 0x01; p[3] = 0x06; p[7] = 9;
            for (int f = 0; f < 2; f++)
            {
                int o = 8 + 512 * f;
                p[o] = p[o + 1] = p[o + 2] = 0x7F;
                p[o + 3] = 0x00; p[o + 4] = (byte)(f == 1 ? 0x01 : 0x00);   // saturo nel secondo blocco
                for (int s = 0; s < 63; s++)
                {
                    int b = o + 8 + 8 * s;
                    // I = +0,5 (0x400000), Q = −0,25 (0xE00000)
                    p[b] = 0x40; p[b + 1] = 0; p[b + 2] = 0;
                    p[b + 3] = 0xE0; p[b + 4] = 0; p[b + 5] = 0;
                }
            }
            var dest = new float[2 * 126];
            int n = HpsdrIqSource.ParseEp6(p, dest, out uint seq, out bool ovl);
            Assert.Equal(126, n);
            Assert.Equal(9u, seq);
            Assert.True(ovl);
            Assert.Equal(0.5f, dest[0], 5);
            Assert.Equal(0.25f, dest[1], 5);      // Q invertita: lo spettro non esce a specchio
            Assert.Equal(0.5f, dest[250], 5);
            Assert.Equal(0, HpsdrIqSource.ParseEp6(new byte[64], dest, out _, out _));
        }
            [Fact]
        public void Protocollo_2_ricerca_del_TRX_duo()
        {
            // risposta vera del TRX-duo con «SDR receiver compatible with HPSDR Protocol 2»
            var hex = "0000000002002632f01b5a03270100000000000008010000";
            var r = new byte[60];
            for (int i = 0; i < hex.Length / 2; i++) r[i] = Convert.ToByte(hex.Substring(2 * i, 2), 16);
            var d = HpsdrIqSource.ParseDiscovery2(r, System.Net.IPAddress.Parse("192.168.1.100"));
            Assert.NotNull(d);
            Assert.Equal(2, d!.Protocol);
            Assert.Equal("00:26:32:F0:1B:5A", d.Mac);
            Assert.Equal("TRX-duo / Red Pitaya", d.Kind);
            Assert.False(d.Busy);
            Assert.Null(HpsdrIqSource.ParseDiscovery(r, System.Net.IPAddress.Loopback));
            Assert.Equal(0x02, HpsdrIqSource.DiscoveryPacket2()[4]);
        }

        [Fact]
        public void Protocollo_2_comandi_senza_PTT()
        {
            var hp = HpsdrIqSource.HighPriority2(true, 14_030_000);
            Assert.Equal(1444, hp.Length);
            Assert.Equal(0x01, hp[4]);   // avvio, PTT spento
            uint pw = (uint)(hp[9] << 24 | hp[10] << 16 | hp[11] << 8 | hp[12]);
            Assert.InRange(pw * HpsdrIqSource.P2Clock / 4294967296.0, 14_029_999.9, 14_030_000.1);
            Assert.Equal(0x00, HpsdrIqSource.HighPriority2(false, 14_030_000)[4]);
            var ddc = HpsdrIqSource.Ddc2(192000);
            Assert.Equal(0x01, ddc[7]);
            Assert.Equal(192, ddc[18] << 8 | ddc[19]);
            Assert.Equal(24, ddc[22]);
        }

        [Fact]
        public void Protocollo_2_IQ_con_Q_invertito()
        {
            var p = new byte[16 + 6 * 238];
            p[3] = 7; p[13] = 24; p[14] = 0; p[15] = 238;
            // primo campione: I = 0,5 (0x400000), Q = 0,25 (0x200000)
            p[16] = 0x40; p[19] = 0x20;
            var dest = new float[2 * 238];
            int n = HpsdrIqSource.ParseIq2(p, dest, out uint seq);
            Assert.Equal(238, n);
            Assert.Equal(7u, seq);
            Assert.Equal(0.5f, dest[0], 5);
            Assert.Equal(-0.25f, dest[1], 5);
        }
    }
}
