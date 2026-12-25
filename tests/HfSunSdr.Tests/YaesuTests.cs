using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HfSunSdr.Rig;
using HfSunSdr.Yaesu;
using Xunit;

namespace HfSunSdr.Tests
{
    public class YaesuTests
    {
        /// <summary>FTDX10 finto: risponde alle domande CAT e ricorda i comandi ricevuti.</summary>
        private sealed class FakeFtdx10 : ICatLink
        {
            public long FA = 14_025_000, FB = 14_027_000;
            public char Mode = '3';
            public int Ks = 25, Kp = 30;
            public bool Tx, Split, Xt, VfoB;
            public volatile bool Mute;
            /// <summary>Il keyer della radio va in trasmissione con KY (e ci resta fino a TX0).</summary>
            public bool KeyerTx;
            /// <summary>Quanti TX0 la radio ignora (il messaggio non era ancora partito).</summary>
            public int IgnoreRx;
            public readonly string[] Memories = { "", "", "", "", "" };
            public readonly List<string> Commands = new();
            public event Action<string>? Received;

            public void Write(string command)
            {
                var sb = new StringBuilder();
                foreach (var c in command.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    lock (Commands) Commands.Add(c);
                    OnCommand?.Invoke(c);
                    string a = c.Length > 2 ? c.Substring(2) : "";
                    switch (c.Substring(0, 2))
                    {
                        case "ID": sb.Append("ID0761;"); break;
                        case "FA": if (a.Length > 0) FA = long.Parse(a, CultureInfo.InvariantCulture); else sb.Append($"FA{FA:D9};"); break;
                        case "FB": if (a.Length > 0) FB = long.Parse(a, CultureInfo.InvariantCulture); else sb.Append($"FB{FB:D9};"); break;
                        case "MD": if (a.Length > 1) Mode = a[1]; else sb.Append($"MD0{Mode};"); break;
                        case "TX": if (a == "0" && IgnoreRx > 0) IgnoreRx--; else if (a.Length > 0) Tx = a != "0"; else sb.Append(Tx ? "TX1;" : "TX0;"); break;
                        case "VS": if (a.Length > 0) VfoB = a != "0"; else sb.Append(VfoB ? "VS1;" : "VS0;"); break;
                        case "ST": if (a.Length > 0) Split = a != "0"; else sb.Append(Split ? "ST1;" : "ST0;"); break;
                        case "XT": if (a.Length > 0) Xt = a != "0"; else sb.Append(Xt ? "XT1;" : "XT0;"); break;
                        case "KS": if (a.Length > 0) Ks = int.Parse(a, CultureInfo.InvariantCulture); else sb.Append($"KS{Ks:D3};"); break;
                        case "KP": if (a.Length > 0) Kp = int.Parse(a, CultureInfo.InvariantCulture); else sb.Append($"KP{Kp:D2};"); break;
                        case "KM":
                            {
                                int m = a[0] - '1';
                                // come il FTDX10: la risposta è il testo allungato con spazi a 50 caratteri
                                if (a.Length == 1) sb.Append($"KM{a}{Memories[m].PadRight(50)};");
                                else Memories[m] = a.Substring(1).TrimEnd('}').TrimEnd();
                                break;
                            }
                        case "KY": if (KeyerTx) Tx = true; break;
                    }
                }
                if (sb.Length > 0 && !Mute)
                {
                    // le risposte arrivano a pezzi, come dalla seriale
                    string r = sb.ToString();
                    int half = r.Length / 2;
                    Received?.Invoke(r.Substring(0, half));
                    Received?.Invoke(r.Substring(half));
                }
            }

            /// <summary>Chiamato appena arriva un comando (prima che la radio risponda alla prossima domanda).</summary>
            public Action<string>? OnCommand;

            public bool Has(string cmd) { lock (Commands) return Commands.Contains(cmd); }
            public void Dispose() { }
        }

        private sealed class FakeKey : IKeyLine
        {
            public readonly Stopwatch Clock = Stopwatch.StartNew();
            public readonly List<(bool down, double ms)> Edges = new();
            /// <summary>Tutto in ordine: «K1»/«K0» tasto, «P1»/«P0» PTT.</summary>
            public readonly List<string> Events = new();
            public bool PttLine;
            public bool HasPtt => PttLine;
            public void SetKey(bool down) { lock (Edges) { Edges.Add((down, Clock.Elapsed.TotalMilliseconds)); Events.Add(down ? "K1" : "K0"); } }
            public void SetPtt(bool on) { lock (Edges) Events.Add(on ? "P1" : "P0"); }
            public void Dispose() { }
        }

        /// <summary>Cavo audio virtuale finto con l'IQ dell'SDR.</summary>
        private sealed class FakeIq : IIqSource
        {
            public event Action<float[], int, int>? Iq;
            public string Name => "CABLE Output (VB-Audio)";
            public int Rate;
            public bool Running, Disposed;
            public void Start() => Running = true;
            public void Stop() => Running = false;
            public void Dispose() => Disposed = true;
            public void Push(int pairs) => Iq?.Invoke(new float[pairs * 2], pairs, Rate);
            public void Push(float[] iq, int pairs) => Iq?.Invoke(iq, pairs, Rate);
        }

        private static YaesuClient Connect(FakeFtdx10 radio, IKeyLine? key = null)
        {
            var c = new YaesuClient(() => radio, key == null ? null : () => key, null, "TEST") { PollMs = 20 };
            c.Start();
            Wait(() => c.Ready && c.Device.Length > 0 && c.CwPitchHz > 0 && c.CwMacrosSpeed > 0);
            return c;
        }

        private static void Wait(Func<bool> cond, int ms = 3000)
        {
            var sw = Stopwatch.StartNew();
            while (!cond())
            {
                if (sw.ElapsedMilliseconds > ms) throw new TimeoutException();
                Thread.Sleep(5);
            }
        }

        // ---------------------------------------------------------------- protocollo

        [Fact]
        public void Formati_dei_comandi()
        {
            Assert.Equal("FA014025000;", YaesuCat.SetFreq('A', 14_025_000));
            Assert.Equal("FB007001500;", YaesuCat.SetFreq('b', 7_001_500));
            Assert.Equal("KS025;", YaesuCat.SetKeyerSpeed(25));
            Assert.Equal("KS060;", YaesuCat.SetKeyerSpeed(99));
            Assert.Equal("MD03;", YaesuCat.SetMode("cw"));
            Assert.Equal("MD07;", YaesuCat.SetMode("cw", cwLower: true));
            Assert.Equal("MD0C;", YaesuCat.SetMode("digu"));
            Assert.Equal(600, YaesuCat.PitchFromKp(30));
            Assert.Equal("FTDX10", YaesuCat.Model("0761"));
        }

        [Fact]
        public void Modi_letti()
        {
            Assert.Equal("cw", YaesuCat.ParseMode('3', out bool l)); Assert.False(l);
            Assert.Equal("cw", YaesuCat.ParseMode('7', out l)); Assert.True(l);
            Assert.Equal("usb", YaesuCat.ParseMode('2', out _));
            Assert.Equal("digu", YaesuCat.ParseMode('C', out _));
        }

        [Fact]
        public void Risposte_a_pezzi()
        {
            var b = new StringBuilder();
            Assert.Empty(YaesuCat.Split(b, "FA0140"));
            Assert.Equal(new[] { "FA014025000", "MD03" }, YaesuCat.Split(b, "25000;MD03;TX"));
            Assert.Equal(new[] { "TX0" }, YaesuCat.Split(b, "0;"));
            Assert.Equal(0, b.Length);
        }

        [Fact]
        public void Testo_per_il_keyer_della_radio()
        {
            Assert.Equal("CQ TEST IZ0JNY +", YaesuCat.KeyerText("cq  test\r\nIZ0JNY |AR|"));
            Assert.Equal("5NN TU", YaesuCat.KeyerText("5NN; TU}"));
            var parts = YaesuCat.SplitMessage(string.Join(" ", Enumerable.Repeat("CQ TEST", 10)), 50);
            Assert.All(parts, p => Assert.True(p.Length <= 50));
            Assert.Equal(string.Join(" ", Enumerable.Repeat("CQ TEST", 10)), string.Concat(parts));
        }

        [Fact]
        public void PARIS_dura_50_punti()
        {
            Assert.Equal(50, CwTimeline.Build("PARIS ").Sum(s => s.Units));
            Assert.Equal(1000, CwTimeline.DurationMs("PARIS ", 60), 3);
            var echo = CwTimeline.Build("E |SK|").Where(s => s.Echo != null).Select(s => s.Echo).ToList();
            Assert.Equal(new[] { "E", " ", "SK" }, echo);
        }

        // ---------------------------------------------------------------- client

        [Fact]
        public void Stato_letto_dalla_radio()
        {
            var radio = new FakeFtdx10 { Mode = '7', Kp = 40, Ks = 28 };
            using var c = Connect(radio);
            Assert.Equal("FTDX10", c.Device);
            Assert.Equal(14_025_000, c.FreqA);
            Assert.True(c.IsCw);
            Assert.True(c.IsCwLower);
            Assert.Equal(700, c.CwPitchHz);
            Assert.Equal(28, c.CwMacrosSpeed);
            Assert.True(radio.Has("AI0"));

            // la manopola gira: il programma lo vede al giro successivo
            radio.FA = 7_012_340;
            Wait(() => c.FreqA == 7_012_340);
        }

        [Fact]
        public void Segue_il_VFO_in_primo_piano()
        {
            var radio = new FakeFtdx10 { FA = 10_118_000, FB = 7_030_000 };
            using var c = Connect(radio);
            Assert.Equal(10_118_000, c.FreqA);

            // VFO B in primo piano sulla radio: il programma ascolta il B, l'altro VFO è l'A
            radio.VfoB = true;
            Wait(() => c.FreqA == 7_030_000);
            Assert.True(c.VfoBActive);
            Assert.Equal(10_118_000, c.FreqB);

            // un clic sullo spettro accorda il VFO che si ascolta, non quello nascosto
            c.SetFreqAAsync(7_031_500).Wait();
            Assert.Equal(7_031_500, radio.FB);
            Assert.Equal(10_118_000, radio.FA);
            c.SetFreqBAsync(7_032_500).Wait();
            Assert.Equal(7_032_500, radio.FA);

            radio.VfoB = false;
            Wait(() => !c.VfoBActive);
            Assert.Equal(7_032_500, c.FreqA);
        }

        [Fact]
        public void Comandi_alla_radio()
        {
            var radio = new FakeFtdx10();
            using var c = Connect(radio);
            Assert.True(c.SetFreqAAsync(14_030_500).Result);
            Assert.Equal(14_030_500, radio.FA);
            c.SetFreqBAsync(14_031_000).Wait();
            c.SetSplitAsync(true).Wait();
            Assert.True(radio.Split);
            Assert.Equal(14_031_000, radio.FB);
            c.SetCwMacrosSpeedAsync(32).Wait();
            Assert.Equal(32, radio.Ks);
            c.SetXitAsync(true, -40).Wait();
            Assert.True(radio.Has("RD0040"));
            Assert.True(radio.Xt);
            c.SetModulationAsync("usb").Wait();
            Assert.Equal('2', radio.Mode);
        }

        [Fact]
        public void Radio_muta_si_riapre()
        {
            var radio = new FakeFtdx10();
            var c = new YaesuClient(() => radio, null, null, "TEST") { PollMs = 20, ReplyTimeout = TimeSpan.FromMilliseconds(200) };
            var log = new List<string>();
            c.Log += l => { lock (log) log.Add(l); };
            using (c)
            {
                c.Start();
                Wait(() => c.Ready);
                radio.Mute = true;
                Wait(() => !c.Ready);
                lock (log) Assert.Contains(log, l => l.Contains("CAT RATE"));
            }
        }

        [Fact]
        public void CW_con_il_keyer_della_radio()
        {
            var radio = new FakeFtdx10 { Ks = 60 };
            using var c = Connect(radio);
            var echo = new StringBuilder();
            var empty = new ManualResetEventSlim();
            c.CwMonitor += ch => { lock (echo) echo.Append(ch); };
            c.CwQueueEmpty += () => empty.Set();
            Assert.True(c.SendCwAsync("tu 5nn |bt|").Result);
            Assert.True(empty.Wait(5000));
            Assert.True(radio.Has("KM1TU 5NN =}"));
            Assert.True(radio.Has("KY6"));
            lock (echo) Assert.Equal("TU 5NN BT", echo.ToString());
        }

        [Fact]
        public void Memoria_del_keyer_rimessa_dopo_la_trasmissione()
        {
            var radio = new FakeFtdx10 { Ks = 60 };
            radio.Memories[2] = "UR 5NN 5NN TU";
            using var c = new YaesuClient(() => radio, null, null, "TEST") { PollMs = 20, KeyerMemory = 3 };
            c.Start();
            Wait(() => c.Ready && c.CwMacrosSpeed > 0);
            var empty = new ManualResetEventSlim();
            c.CwQueueEmpty += () => empty.Set();
            c.SendCwAsync("TEST").Wait();
            Assert.True(empty.Wait(5000));
            Assert.True(radio.Has("KM3"));          // letta prima
            Assert.True(radio.Has("KM3TEST}"));     // usata
            Assert.True(radio.Has("KY8"));
            Assert.False(radio.Has("KM1TEST}"));    // la memoria 1 non si tocca
            Wait(() => radio.Memories[2] == "UR 5NN 5NN TU");
            Assert.True(radio.Has("KM3" + "UR 5NN 5NN TU".PadRight(50)));   // rimessa byte per byte, con gli spazi
            Assert.Equal("", radio.Memories[0]);
        }

        [Fact]
        public void Memoria_del_keyer_rimessa_alla_chiusura()
        {
            var radio = new FakeFtdx10 { Ks = 5 };   // lento: si chiude mentre trasmette
            radio.Memories[0] = "CQ CQ DE YO9VA K";
            var c = new YaesuClient(() => radio, null, null, "TEST") { PollMs = 20 };
            c.Start();
            Wait(() => c.Ready && c.CwMacrosSpeed > 0);
            c.SendCwAsync("PARIS PARIS").Wait();
            Wait(() => radio.Memories[0] == "PARIS PARIS");
            c.Dispose();
            Assert.Equal("CQ CQ DE YO9VA K", radio.Memories[0]);
        }

        [Fact]
        public void CW_lungo_a_pezzi_di_50()
        {
            var radio = new FakeFtdx10 { Ks = 60 };
            using var c = Connect(radio);
            var empty = new ManualResetEventSlim();
            c.CwQueueEmpty += () => empty.Set();
            c.SendCwAsync("CQ CQ CQ DE IZ0JNY IZ0JNY IZ0JNY CQ CQ CQ DE IZ0JNY IZ0JNY K").Wait();
            Assert.True(empty.Wait(20000));
            List<string> km;
            lock (radio.Commands) km = radio.Commands.Where(x => x.StartsWith("KM1") && x.Contains("IZ0JNY")).ToList();
            Assert.Equal(2, km.Count);
            Assert.All(km, k => Assert.True(k.Length - 4 <= 50));
        }

        [Fact]
        public void CW_con_DTR_tempi_giusti()
        {
            var radio = new FakeFtdx10 { Ks = 30 };   // punto di 40 ms
            var key = new FakeKey();
            using var c = Connect(radio, key);
            Assert.True(c.KeyLineActive);
            c.SetCwMacrosDelayAsync(0).Wait();
            var empty = new ManualResetEventSlim();
            c.CwQueueEmpty += () => empty.Set();
            var echo = new StringBuilder();
            c.CwMonitor += ch => { lock (echo) echo.Append(ch); };
            c.SendCwAsync("TE").Wait();
            Assert.True(empty.Wait(5000));
            lock (echo) Assert.Equal("TE", echo.ToString());
            // PTT via CAT prima e dopo
            Assert.True(radio.Has("TX1"));
            Assert.True(radio.Has("TX0"));
            List<(bool down, double ms)> e;
            lock (key.Edges) e = key.Edges.ToList();
            // T: giù 3 punti, su 3; E: giù 1 punto, su 3
            Assert.True(e[0].down); Assert.False(e[1].down); Assert.True(e[2].down); Assert.False(e[3].down);
            // tempi contati dall'inizio (il keyer recupera i ritardi, non li somma): linea 120 ms, pausa 120 ms, punto 40 ms
            Assert.InRange(e[1].ms - e[0].ms, 115, 160);
            Assert.InRange(e[2].ms - e[0].ms, 235, 280);
            Assert.InRange(e[3].ms - e[0].ms, 275, 320);
        }

        [Fact]
        public void Stop_ferma_subito()
        {
            var radio = new FakeFtdx10 { Ks = 10 };
            var key = new FakeKey();
            using var c = Connect(radio, key);
            c.SetCwMacrosDelayAsync(0).Wait();
            c.SendCwAsync("CQ CQ CQ CQ CQ").Wait();
            Thread.Sleep(300);
            c.StopCwAsync().Wait();
            Thread.Sleep(300);
            lock (key.Edges) Assert.False(key.Edges[^1].down);
            Assert.False(radio.Tx);
        }

        [Fact]
        public void Esc_appena_partito_il_keyer_della_radio()
        {
            // la lettura di TX è lenta: il programma non sa ancora che la radio trasmette
            var radio = new FakeFtdx10 { Ks = 10, KeyerTx = true };
            using var c = Connect(radio);
            c.PollMs = 1000;
            Thread.Sleep(100);
            c.SendCwAsync("CQ CQ CQ CQ").Wait();
            Wait(() => radio.Has("KY6"));
            Assert.True(c.Keying);
            Assert.False(c.Trx);
            c.StopCwAsync().Wait();
            Assert.False(radio.Tx);
            Assert.False(c.Keying);
        }

        [Fact]
        public void Esc_ripetuto_se_la_radio_resta_in_TX()
        {
            var radio = new FakeFtdx10 { Ks = 10, KeyerTx = true, IgnoreRx = 1 };
            using var c = Connect(radio);
            c.SendCwAsync("CQ CQ CQ CQ").Wait();
            Wait(() => radio.Tx);
            c.StopCwAsync().Wait();
            Wait(() => !radio.Tx);
        }

        [Fact]
        public void Dopo_la_nostra_trasmissione_il_PTT_a_mano_non_si_tocca()
        {
            var radio = new FakeFtdx10 { Ks = 60 };
            using var c = Connect(radio);
            var empty = new ManualResetEventSlim();
            c.CwQueueEmpty += () => empty.Set();
            c.SendCwAsync("E").Wait();
            Assert.True(empty.Wait(5000));
            radio.Tx = true;   // l'operatore trasmette col suo tasto
            Wait(() => c.Trx);
            Thread.Sleep(200);
            Assert.True(radio.Tx);
        }

        [Fact]
        public void Esc_nell_istante_del_PTT()
        {
            // Esc da un altro thread proprio mentre parte TX1: il PTT non deve restare premuto
            for (int i = 0; i < 10; i++)
            {
                var radio = new FakeFtdx10 { Ks = 10 };
                using var c = Connect(radio, new FakeKey());
                c.SetCwMacrosDelayAsync(0).Wait();
                System.Threading.Tasks.Task? esc = null;
                radio.OnCommand = x =>
                {
                    if (x != "TX1" || esc != null) return;
                    esc = System.Threading.Tasks.Task.Run(() => c.StopCwAsync());
                    Thread.Sleep(30);
                };
                c.SendCwAsync("CQ CQ CQ").Wait();
                Wait(() => esc != null);
                esc!.Wait(3000);
                Thread.Sleep(60);
                Assert.False(radio.Tx);
                Assert.False(c.Keying);
            }
        }

        [Fact]
        public void CAT_caduto_in_trasmissione_poi_ricezione()
        {
            var radio = new FakeFtdx10 { Ks = 5 };
            using var c = new YaesuClient(() => radio, () => new FakeKey(), null, "TEST") { PollMs = 20, ReplyTimeout = TimeSpan.FromMilliseconds(200) };
            c.Start();
            Wait(() => c.Ready && c.CwMacrosSpeed > 0);
            c.SetCwMacrosDelayAsync(0).Wait();
            c.SendCwAsync("CQ CQ CQ").Wait();
            Wait(() => radio.Tx);
            radio.IgnoreRx = 1;       // il TX0 mandato alla caduta si perde
            radio.Mute = true;
            Wait(() => !c.Connected);
            Assert.True(radio.Tx);
            radio.Mute = false;
            Wait(() => !radio.Tx, 6000);
        }

        [Fact]
        public void Trasmissione_con_durata_massima()
        {
            var radio = new FakeFtdx10 { Ks = 5 };
            using var c = Connect(radio, new FakeKey());
            c.MaxTx = TimeSpan.FromMilliseconds(300);
            c.SetCwMacrosDelayAsync(0).Wait();
            c.SendCwAsync("CQ CQ CQ CQ CQ").Wait();
            Wait(() => radio.Tx);
            Wait(() => !radio.Tx);
            Assert.False(c.Keying);
        }

        // ---------------------------------------------------------------- SDR sul tap RF

        [Fact]
        public void IQ_dell_SDR_con_centro_fisso()
        {
            var radio = new FakeFtdx10();
            using var c = Connect(radio);
            var iq = new FakeIq();
            c.UseSdr(rate => { iq.Rate = rate; return iq; }, 14_040_000, -150);
            var got = new List<(int pairs, int rate, long center)>();
            c.IqData += (_, n, r, ctr) => { lock (got) got.Add((n, r, ctr)); };
            c.StartIqAsync(96000).Wait();
            Assert.True(iq.Running);
            Assert.Equal(96000, iq.Rate);
            iq.Push(512);
            lock (got) Assert.Equal((512, 96000, 14_039_850L), got.Single());
            c.StopIqAsync().Wait();
            Assert.True(iq.Disposed);
        }

        /// <summary>SDR lento ad aprirsi (ricerca in rete, servizio fermo): lo apre il test quando vuole.</summary>
        private sealed class SlowIq : IIqSource
        {
            public readonly ManualResetEventSlim Go = new(), Opening = new();
            public volatile bool Running, Disposed;
            public event Action<float[], int, int>? Iq { add { } remove { } }
            public string Name => "SLOW";
            public void Start() { Opening.Set(); Go.Wait(10_000); Running = true; }
            public void Stop() => Running = false;
            public void Dispose() => Disposed = true;
        }

        [Fact]
        public void SDR_lento_non_blocca_chi_chiama()
        {
            using var c = Connect(new FakeFtdx10());
            var iq = new SlowIq();
            c.UseSdr(_ => iq, 14_040_000, 0);
            var sw = Stopwatch.StartNew();
            var start = c.StartIqAsync(96000);
            Assert.True(iq.Opening.Wait(3000));
            var stop = c.StopIqAsync();      // ripensamento mentre si apre
            Assert.True(sw.ElapsedMilliseconds < 2000);
            Assert.False(start.IsCompleted);
            iq.Go.Set();
            Assert.True(Task.WaitAll(new Task[] { start, stop }, 3000));
            Assert.True(iq.Disposed);        // non resta aperto
            Assert.Equal("", c.IqName);
        }

        [Fact]
        public void Scollegare_non_aspetta_un_SDR_che_si_sta_aprendo()
        {
            var c = Connect(new FakeFtdx10());
            var iq = new SlowIq();
            c.UseSdr(_ => iq, 14_040_000, 0);
            var start = c.StartIqAsync(96000);
            Assert.True(iq.Opening.Wait(3000));
            var sw = Stopwatch.StartNew();
            c.Dispose();
            Assert.True(sw.ElapsedMilliseconds < 3000, $"{sw.ElapsedMilliseconds} ms");
            iq.Go.Set();
            Assert.True(start.Wait(3000));
            Assert.True(iq.Disposed);
        }

        [Fact]
        public void Acceso_spento_acceso_resta_acceso()
        {
            using var c = Connect(new FakeFtdx10());
            var all = new List<FakeIq>();
            c.UseSdr(r => { var q = new FakeIq { Rate = r }; lock (all) all.Add(q); return q; }, 14_040_000, 0);
            for (int i = 0; i < 20; i++)
            {
                Task.WaitAll(c.StartIqAsync(96000), c.StopIqAsync(), c.StartIqAsync(i % 2 == 0 ? 192000 : 48000));
                Assert.NotEqual("", c.IqName);
                lock (all) { var on = Assert.Single(all, q => q.Running && !q.Disposed); Assert.Equal(i % 2 == 0 ? 192000 : 48000, on.Rate); }
            }
        }

        [Fact]
        public void Porta_di_manipolazione_mancante_scritta_una_volta_sola()
        {
            int tries = 0;
            var log = new List<string>();
            // la radio non risponde mai: il collegamento cade e si riprova
            using var c = new YaesuClient(() => new MuteCat(), () => { Interlocked.Increment(ref tries); throw new System.IO.FileNotFoundException("COM5"); }, null, "TEST")
            { PollMs = 10, ReplyTimeout = TimeSpan.FromMilliseconds(50) };
            c.Log += l => { lock (log) log.Add(l); };
            c.Start();
            Wait(() => Volatile.Read(ref tries) >= 2, 8000);
            Thread.Sleep(100);
            lock (log) Assert.Single(log, l => l.Contains("COM5"));
        }

        private sealed class MuteCat : ICatLink
        {
            public event Action<string>? Received { add { } remove { } }
            public string NoReplyHint => "";
            public void Write(string s) { }
            public void Dispose() { }
        }

        private sealed class FakeAudio : IAudioSource
        {
            public event Action<float[], int, int>? Samples;
            public string Name => "USB AUDIO  CODEC";
            public volatile bool Running, Disposed;
            public void Start() => Running = true;
            public void Stop() => Running = false;
            public void Dispose() => Disposed = true;
            public void Push() => Samples?.Invoke(new float[64], 64, 48000);
        }

        [Fact]
        public void Scheda_audio_comparsa_dopo_si_trova_da_sola()
        {
            FakeAudio? card = null;
            int tries = 0;
            var log = new List<string>();
            using var c = new YaesuClient(() => new FakeFtdx10(), null, () => { Interlocked.Increment(ref tries); return card; }, "TEST") { PollMs = 10 };
            c.Log += l => { lock (log) log.Add(l); };
            c.Start();
            Wait(() => Volatile.Read(ref tries) >= 3);
            lock (log) Assert.Single(log, l => l.Contains("scheda audio") || l.Contains("sound card"));   // detto una volta sola
            card = new FakeAudio();
            Wait(() => c.AudioName.Length > 0);
            Assert.True(card.Running);
        }

        [Fact]
        public void Scheda_audio_muta_si_riapre()
        {
            var all = new List<FakeAudio>();
            using var c = new YaesuClient(() => new FakeFtdx10(), null, () => { var a = new FakeAudio(); lock (all) all.Add(a); return a; }, "TEST")
            { PollMs = 10, AudioTimeout = TimeSpan.FromMilliseconds(600) };
            int got = 0;
            c.RxAudio += (_, _, _) => Interlocked.Increment(ref got);
            c.Start();
            Wait(() => c.AudioName.Length > 0);
            FakeAudio first; lock (all) first = all[0];
            // finché manda suono resta aperta
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 1300) { first.Push(); Thread.Sleep(10); }
            Assert.False(first.Disposed);
            // USB staccata: niente più campioni
            Wait(() => { lock (all) return all.Count >= 2 && all[1].Running; });
            Assert.True(first.Disposed);
            int before = got;
            lock (all) all[^1].Push();
            Assert.Equal(before + 1, got);
        }

        [Fact]
        public void IQ_centro_uguale_al_VFO_A()
        {
            var radio = new FakeFtdx10();
            using var c = Connect(radio);
            var iq = new FakeIq();
            c.UseSdr(rate => { iq.Rate = rate; return iq; }, 0, 0);
            long center = 0;
            c.IqData += (_, _, _, ctr) => center = ctr;
            c.StartIqAsync(48000).Wait();
            iq.Push(64);
            Assert.Equal(14_025_000, center);
            radio.FA = 14_031_000;
            Wait(() => c.FreqA == 14_031_000);
            iq.Push(64);
            Assert.Equal(14_031_000, center);
        }

        [Fact]
        public void IQ_avvisa_se_la_radio_esce_dalla_banda_dell_SDR()
        {
            var radio = new FakeFtdx10 { FA = 7_020_000 };
            var c = new YaesuClient(() => radio, null, null, "TEST") { PollMs = 20 };
            var log = new List<string>();
            c.Log += l => { lock (log) log.Add(l); };
            var iq = new FakeIq();
            c.UseSdr(rate => { iq.Rate = rate; return iq; }, 14_040_000, 0);
            using (c)
            {
                c.StartIqAsync(96000).Wait();   // prima del collegamento: si apre appena la radio risponde
                c.Start();
                Wait(() => c.Ready && iq.Running);
                iq.Push(64);
                iq.Push(64);
                lock (log) Assert.Single(log, l => l.Contains("VFO A"));
            }
        }

        [Fact]
        public void Senza_SDR_niente_IQ()
        {
            var radio = new FakeFtdx10();
            using var c = Connect(radio);
            var log = new List<string>();
            c.Log += l => { lock (log) log.Add(l); };
            c.StartIqAsync(96000).Wait();
            lock (log) Assert.Contains(log, l => l.Contains("IQ"));
        }

        [Fact]
        public void Skimmer_dal_tap_RF_frequenza_giusta()
        {
            // stazione CW 1,2 kHz sopra il centro dell'SDR (14 040 kHz), con correzione di +50 Hz
            const int rate = 48000;
            var buf = new float[rate * 14 * 2];
            new HfSunSdr.Morse.MorseSynth { SampleRate = rate, Wpm = 24, Amplitude = 0.1, Seed = 3, LeadInMs = 300 }
                .AddToIq(buf, "VVV CQ DE YO3ABC YO3ABC K CQ DE YO3ABC K", 1200, 500);
            HfSunSdr.Morse.MorseSynth.AddNoise(buf, rate, 0.1, 10);

            var radio = new FakeFtdx10();
            using var c = Connect(radio);
            var iq = new FakeIq();
            c.UseSdr(r => { iq.Rate = r; return iq; }, 14_040_000, 50);
            HfSunSdr.Dsp.Skimmer? sk = null;
            c.IqData += (x, n, r, center) =>
            {
                sk ??= new HfSunSdr.Dsp.Skimmer(r) { CenterHz = center };
                sk.Process(x.AsSpan(0, 2 * n), n);
            };
            c.StartIqAsync(rate).Wait();
            var block = new float[960 * 2];
            for (int i = 0; i + 960 <= buf.Length / 2; i += 960)
            {
                Array.Copy(buf, 2 * i, block, 0, block.Length);
                iq.Push(block, 960);
            }
            Assert.NotNull(sk);
            var best = sk!.Channels.Where(ch => ch.Text.Contains("YO3ABC")).OrderBy(ch => Math.Abs(ch.FrequencyHz - 14_041_250)).FirstOrDefault();
            Assert.NotNull(best);
            Assert.InRange(best!.FrequencyHz, 14_041_250 - 60, 14_041_250 + 60);
        }

        // ---------------------------------------------------------------- OmniRig

        private sealed class FakeOmniRig : IOmniRig
        {
            public int Status { get; set; } = OmniRigLink.ST_ONLINE;
            public string StatusStr => Status == OmniRigLink.ST_ONLINE ? "On-line" : "Port is not available";
            public string RigType { get; set; } = "FTDX-10";
            public int Freq => FreqA;
            public int FreqA { get; set; } = 7_012_000;
            public int FreqB { get; set; } = 7_013_000;
            public int Mode { get; set; } = OmniRigLink.PM_CW_U;
            public int Split { get; set; } = OmniRigLink.PM_SPLITOFF;
            public int Tx { get; set; } = OmniRigLink.PM_RX;
            public int Pitch { get; set; } = 650;
            public int Vfo { get; set; }
            public readonly List<string> Custom = new();
            public void SendCustomCommand(string command) { lock (Custom) Custom.Add(command); }
        }

        [Fact]
        public void OmniRig_risponde_come_la_radio()
        {
            var rig = new FakeOmniRig();
            var link = new OmniRigLink(rig, 1);
            var got = new StringBuilder();
            link.Received += r => got.Append(r);
            link.Write("AI0;ID;FA;FB;MD0;TX;ST;KP;KS;");
            Assert.Equal("ID0761;FA007012000;FB007013000;MD03;TX0;ST0;KP35;", got.ToString());
            Assert.Empty(rig.Custom);   // AI0 non va alla radio: OmniRig la legge per conto suo

            link.Write("FA014025000;MD07;ST1;TX1;KS028;KM1CQ TEST};KY6;");
            Assert.Equal(14_025_000, rig.FreqA);
            Assert.Equal(OmniRigLink.PM_CW_L, rig.Mode);
            Assert.Equal(OmniRigLink.PM_SPLITON, rig.Split);
            Assert.Equal(OmniRigLink.PM_TX, rig.Tx);
            Assert.Equal(new[] { "KS028;", "KM1CQ TEST};", "KY6;" }, rig.Custom);
            got.Clear();
            link.Write("KS;");
            Assert.Equal("KS028;", got.ToString());
        }

        [Fact]
        public void FTDX10_attraverso_OmniRig()
        {
            var rig = new FakeOmniRig { Mode = OmniRigLink.PM_CW_L };
            using var c = new YaesuClient(() => new OmniRigLink(rig, 2), null, null, "OmniRig Rig2") { PollMs = 20 };
            c.Start();
            Wait(() => c.Ready && c.Device == "FTDX10" && c.CwPitchHz == 650);
            Assert.True(c.IsCwLower);
            Assert.Equal(7_012_000, c.FreqA);
            rig.FreqA = 7_021_500;   // CW Skimmer o SDRuno cambiano frequenza attraverso OmniRig
            Wait(() => c.FreqA == 7_021_500);
            c.SetFreqAAsync(7_030_000).Wait();
            Assert.Equal(7_030_000, rig.FreqA);

            var empty = new ManualResetEventSlim();
            c.CwQueueEmpty += () => empty.Set();
            c.SetCwMacrosSpeedAsync(60).Wait();
            c.SendCwAsync("TU").Wait();
            Assert.True(empty.Wait(5000));
            lock (rig.Custom) Assert.Contains("KM1TU};", rig.Custom);
        }

        [Fact]
        public void OmniRig_VFO_in_primo_piano()
        {
            var rig = new FakeOmniRig();
            using var c = new YaesuClient(() => new OmniRigLink(rig), null, null, "OmniRig Rig1") { PollMs = 20 };
            c.Start();
            Wait(() => c.Ready);
            Assert.False(c.VfoBActive);
            foreach (int b in new[] { OmniRigLink.PM_VFOB, OmniRigLink.PM_VFOBA, OmniRigLink.PM_VFOBB })
            {
                rig.Vfo = b;
                Wait(() => c.VfoBActive && c.FreqA == 7_013_000);
                rig.Vfo = OmniRigLink.PM_VFOAB;
                Wait(() => !c.VfoBActive);
            }
            lock (rig.Custom) Assert.DoesNotContain("VS;", rig.Custom);   // la domanda non va grezza alla radio
        }

        [Fact]
        public void OmniRig_senza_radio_dice_perche()
        {
            var rig = new FakeOmniRig { Status = 2 };
            var c = new YaesuClient(() => new OmniRigLink(rig, 1), null, null, "OmniRig Rig1") { PollMs = 20, ReplyTimeout = TimeSpan.FromMilliseconds(200) };
            var log = new List<string>();
            c.Log += l => { lock (log) log.Add(l); };
            using (c)
            {
                c.Start();
                Wait(() => { lock (log) return log.Any(l => l.Contains("Port is not available")); });
                Assert.False(c.Ready);
            }
        }

        // ---------------------------------------------------------------- KEY e PTT su DTR/RTS

        private static List<string> SendWithKey(FakeFtdx10 radio, FakeKey key, PttMode ptt, string text)
        {
            using var c = new YaesuClient(() => radio, () => key, null, "TEST") { PollMs = 20, Ptt = ptt };
            c.Start();
            Wait(() => c.Ready && c.CwMacrosSpeed > 0);
            c.SetCwMacrosDelayAsync(20).Wait();
            var empty = new ManualResetEventSlim();
            c.CwQueueEmpty += () => empty.Set();
            c.SendCwAsync(text).Wait();
            Assert.True(empty.Wait(5000));
            lock (key.Edges) return key.Events.ToList();
        }

        [Fact]
        public void PTT_sull_altra_linea()
        {
            var radio = new FakeFtdx10 { Ks = 60 };
            var key = new FakeKey { PttLine = true };
            var ev = SendWithKey(radio, key, PttMode.Rts, "E");
            // PTT prima del primo segno, tolto dopo l'ultimo
            Assert.Equal("P1", ev.First());
            Assert.Equal("K1", ev[1]);
            Assert.Equal("P0", ev.Last());
            Assert.Equal("K0", ev[^2]);
            Assert.False(radio.Has("TX1"));   // niente PTT via CAT
        }

        [Fact]
        public void PTT_nessuno_solo_break_in()
        {
            var radio = new FakeFtdx10 { Ks = 60 };
            var key = new FakeKey();
            var ev = SendWithKey(radio, key, PttMode.None, "E");
            Assert.DoesNotContain("P1", ev);
            Assert.False(radio.Has("TX1"));
            Assert.Contains("K1", ev);
        }

        [Fact]
        public void PTT_via_CAT()
        {
            var radio = new FakeFtdx10 { Ks = 60 };
            var key = new FakeKey();
            SendWithKey(radio, key, PttMode.Cat, "E");
            Assert.True(radio.Has("TX1"));
            Assert.True(radio.Has("TX0"));
        }

        [Fact]
        public void KEY_e_PTT_non_sulla_stessa_linea()
        {
            Assert.Throws<ArgumentException>(() => new SerialKeyLine("COM99", useRts: true, ptt: PttMode.Rts));
            Assert.Throws<ArgumentException>(() => new SerialKeyLine("COM99", useRts: false, ptt: PttMode.Dtr));
        }

        // ---------------------------------------------------------------- nomi delle porte

        [Fact]
        public void Nomi_delle_porte_del_CP2105()
        {
            Assert.Equal("Silicon Labs CP2105 Dual USB to UART Bridge Controller Enhanced COM Port",
                ComPorts.Describe("usb-Silicon_Labs_CP2105_Dual_USB_to_UART_Bridge_Controller_01A2B3C4-if00-port0"));
            Assert.Equal("Silicon Labs CP2105 Dual USB to UART Bridge Controller Standard COM Port",
                ComPorts.Describe("usb-Silicon_Labs_CP2105_Dual_USB_to_UART_Bridge_Controller_01A2B3C4-if01-port0"));
            Assert.Equal("FTDI FT232R USB UART (if00)", ComPorts.Describe("usb-FTDI_FT232R_USB_UART_A50285BI-if00-port0"));
            var p = new ComPortInfo("COM6", "Silicon Labs Dual CP2105 USB to UART Bridge: Standard COM Port");
            Assert.True(p.IsStandard);
            Assert.False(p.IsEnhanced);
            Assert.Equal("COM6 – Silicon Labs Dual CP2105 USB to UART Bridge: Standard COM Port", p.ToString());
            Assert.Equal("COM7", new ComPortInfo("COM7", "").ToString());
        }

        [Fact]
        public void Porte_lette_da_by_id()
        {
            if (OperatingSystem.IsWindows()) return;
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "byid-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                System.IO.File.CreateSymbolicLink(System.IO.Path.Combine(dir, "usb-Silicon_Labs_CP2105_Dual_USB_to_UART_Bridge_Controller_01A2B3C4-if01-port0"), "../../ttyUSB1");
                var names = new Dictionary<string, string>();
                ComPorts.FromById(names, dir);
                var full = System.IO.Path.GetFullPath(System.IO.Path.Combine(dir, "../../ttyUSB1"));
                Assert.Contains("Standard COM Port", names[full]);
            }
            finally { System.IO.Directory.Delete(dir, true); }
        }

        // ---------------------------------------------------------------- SDRplay accordato dal programma

        private sealed class FakeRsp : ITunableIqSource
        {
            public event Action<float[], int, int>? Iq;
            public string Name => "SDRplay RSP1A TEST";
            public long CenterHz { get; private set; }
            public int SampleRate { get; init; } = 96000;
            public readonly List<long> Tuned = new();
            public bool Running;
            public void Tune(long hz) { lock (Tuned) Tuned.Add(hz); CenterHz = hz; }
            public void Start() => Running = true;
            public void Stop() => Running = false;
            public void Dispose() { }
            public void Push() => Iq?.Invoke(new float[128], 64, SampleRate);
        }

        [Fact]
        public void Centro_segue_la_radio_solo_quando_serve()
        {
            // dentro l'80 % centrale non si muove
            Assert.Equal(14_064_000, YaesuClient.FollowCenter(14_064_000, 14_030_000, 96000));
            // fuori: VFO un quarto di banda sotto il centro, al kHz
            Assert.Equal(14_049_000, YaesuClient.FollowCenter(14_064_000, 14_025_000, 96000));
            Assert.Equal(7_036_000, YaesuClient.FollowCenter(0, 7_012_000, 96000));
            Assert.Equal(7_060_000, YaesuClient.FollowCenter(0, 7_012_000, 192000));
            Assert.Equal(0, YaesuClient.FollowCenter(0, 0, 96000));
            // il VFO arriva sul centro (riga del continuo): l'SDR si sposta, il VFO torna a un quarto di banda sotto
            Assert.Equal(7_049_000, YaesuClient.FollowCenter(7_024_000, 7_024_700, 96000));
            Assert.Equal(7_046_000, YaesuClient.FollowCenter(7_024_000, 7_022_000, 96000));
            Assert.Equal(7_024_000, YaesuClient.FollowCenter(7_024_000, 7_020_900, 96000));
        }

        [Fact]
        public void Centro_scelto_sul_VFO_o_fisso()
        {
            Assert.Equal(YaesuClient.FollowCenter(0, 7_012_000, 96000), YaesuClient.TargetCenter(0, 7_020_000, 0, 7_012_000, 96000, 0));
            Assert.Equal(7_012_345, YaesuClient.TargetCenter(1, 0, 7_060_000, 7_012_345, 96000, 0));
            Assert.Equal(7_060_000, YaesuClient.TargetCenter(1, 0, 7_060_000, 0, 96000, 0));   // VFO non ancora letto
            Assert.Equal(7_020_000 - 50, YaesuClient.TargetCenter(2, 7_020_000, 0, 14_012_000, 96000, 50));
        }

        [Fact]
        public void Il_centro_cambia_con_l_SDR_aperto()
        {
            var radio = new FakeFtdx10 { FA = 7_012_000 };
            using var c = Connect(radio);
            var rsp = new FakeRsp();
            c.UseSdr(_ => rsp, 0, 50);
            c.SetCenterMode(2, 7_020_000);
            c.StartIqAsync(96000).Wait();
            Assert.Equal(7_020_000 - 50, rsp.CenterHz);
            Assert.Equal(7_020_000, c.IqCenterHz);      // con la correzione il centro vero è quello scritto
            c.SetCenterMode(1, 0);
            Assert.Equal(7_012_000, c.IqCenterHz);
            c.SetCenterMode(0, 0);                      // il VFO è sulla riga del continuo: se ne allontana
            Assert.True(Math.Abs(c.IqCenterHz - 7_012_000) > YaesuClient.DcGuardHz);
        }

        [Fact]
        public void SDRplay_accordato_sulla_frequenza_della_radio()
        {
            var radio = new FakeFtdx10 { FA = 7_012_000 };
            using var c = Connect(radio);
            var rsp = new FakeRsp();
            c.UseSdr(_ => rsp, 0, 0);
            long center = 0;
            c.IqData += (_, _, _, ctr) => center = ctr;
            c.StartIqAsync(96000).Wait();
            Assert.True(rsp.Running);
            Assert.Equal(7_036_000, rsp.CenterHz);
            rsp.Push();
            Assert.Equal(7_036_000, center);

            // manopola nella banda: l'SDR resta dov'è (lo skimmer non perde l'elenco)
            radio.FA = 7_030_000;
            Wait(() => c.FreqA == 7_030_000);
            Assert.Equal(7_036_000, rsp.CenterHz);

            // cambio di banda sulla radio: l'SDR la segue da solo
            radio.FA = 14_025_000;
            Wait(() => rsp.CenterHz == 14_049_000);
            rsp.Push();
            Assert.Equal(14_049_000, center);
            lock (rsp.Tuned) Assert.Equal(2, rsp.Tuned.Count);
        }

        [Fact]
        public void Errore_dello_skimmer_scritto_una_volta_sola()
        {
            var radio = new FakeFtdx10 { FA = 7_012_000 };
            using var c = Connect(radio);
            var rsp = new FakeRsp();
            c.UseSdr(_ => rsp, 0, 0);
            var log = new List<string>();
            c.Log += l => { lock (log) log.Add(l); };
            c.IqData += (_, _, _, _) => throw new InvalidOperationException("prova");
            c.StartIqAsync(96000).Wait();
            rsp.Push(); rsp.Push(); rsp.Push();
            lock (log) Assert.Single(log, l => l.Contains("Skimmer") && l.Contains("prova"));
        }

        [Fact]
        public void Mezza_banda_lascia_passare_e_taglia()
        {
            static double OutDb(double fHz)
            {
                const int rate = 96000, n = 9600;
                var x = new float[2 * n];
                for (int i = 0; i < n; i++) { double ph = 2 * Math.PI * fHz * i / rate; x[2 * i] = (float)Math.Cos(ph); x[2 * i + 1] = (float)Math.Sin(ph); }
                var d = new HfSunSdr.Sdr.HalfbandDecimator();
                int m = d.Process(x, n);
                Assert.Equal(n / 2, m);
                double p = 0; int k = 0;
                for (int i = m / 2; i < m; i++, k++) p += x[2 * i] * x[2 * i] + x[2 * i + 1] * x[2 * i + 1];
                return 10 * Math.Log10(p / k);
            }
            Assert.InRange(OutDb(5000), -0.5, 0.5);      // in banda (±24 kHz a 48 kHz)
            Assert.InRange(OutDb(-15000), -0.5, 0.5);
            Assert.True(OutDb(38000) < -40);             // fuori: si ripiegherebbe a -10 kHz
            Assert.True(OutDb(-40000) < -40);
        }
    }
}
