// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace HfSunSdr.Spots
{
    /// <summary>
    /// Piccolo server Telnet in stile DX cluster: i programmi di log (N1MM+, Log4OM, DXLab…) si collegano a
    /// localhost:7300 e ricevono le stazioni trovate dallo skimmer come righe «DX de …», come da un cluster o
    /// dal Reverse Beacon Network. Lo stesso nominativo sulla stessa frequenza non si ripete per 10 minuti.
    /// </summary>
    public sealed class SpotServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly List<Client> _clients = new();
        private readonly Dictionary<string, DateTime> _recent = new();

        /// <summary>Un programma collegato: gli spot vanno in una coda sua, chi chiama <see cref="Spot"/> non aspetta mai la rete.</summary>
        private sealed record Client(TcpClient Tcp, System.Threading.Channels.Channel<byte[]> Queue);
        /// <summary>Spot in attesa per un programma che non legge; oltre, lo si scollega.</summary>
        private const int MaxQueued = 200;
        /// <summary>Quanto può durare un invio prima di scollegare il programma.</summary>
        internal TimeSpan WriteTimeout { get; set; } = TimeSpan.FromSeconds(10);

        public string Spotter { get; set; }
        public int Port { get; }
        public TimeSpan Repeat { get; set; } = TimeSpan.FromMinutes(10);
        public int ClientCount { get { lock (_clients) return _clients.Count; } }

        public SpotServer(int port, string spotter, bool lan = false)
        {
            Port = port;
            Spotter = string.IsNullOrWhiteSpace(spotter) ? "SKIMMER" : spotter.Trim().ToUpperInvariant();
            // lan: anche dagli altri PC della rete (su Windows il firewall chiede il permesso la prima volta)
            _listener = new TcpListener(lan ? IPAddress.Any : IPAddress.Loopback, port);
        }

        public void Start()
        {
            _listener.Start();
            _ = Task.Run(AcceptAsync);
        }

        private async Task AcceptAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient c;
                try { c = await _listener.AcceptTcpClientAsync(_cts.Token); } catch { break; }
                _ = Task.Run(() => ServeAsync(c));
            }
        }

        private async Task ServeAsync(TcpClient c)
        {
            using (c)
            {
                // buffer del sistema limitato (Linux altrimenti lo allarga fino a megabyte): chi non legge si nota presto
                c.SendBufferSize = 64 * 1024;
                var s = c.GetStream();
                var me = new Client(c, System.Threading.Channels.Channel.CreateBounded<byte[]>(MaxQueued));
                try
                {
                    await Write(s, "HF-Sun-SDR CW skimmer\r\nPlease enter your call: ");
                    var buf = new byte[256];
                    // qualunque nominativo va bene; poi il programma riceve solo spot
                    await s.ReadAsync(buf, _cts.Token);
                    await Write(s, $"\r\nHello, {Spotter}-# CW skimmer here.\r\n{Spotter}-#>\r\n");
                    lock (_clients) { if (_cts.IsCancellationRequested) return; _clients.Add(me); }
                    _ = Task.Run(() => SendLoopAsync(me, s));
                    while (!_cts.IsCancellationRequested && await s.ReadAsync(buf, _cts.Token) > 0) { }
                }
                catch { }
                lock (_clients) _clients.Remove(me);
                me.Queue.Writer.TryComplete();
            }
        }

        private async Task SendLoopAsync(Client me, NetworkStream s)
        {
            try
            {
                await foreach (var line in me.Queue.Reader.ReadAllAsync(_cts.Token))
                {
                    using var t = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                    t.CancelAfter(WriteTimeout);
                    await s.WriteAsync(line, t.Token);
                }
            }
            catch { }
            me.Tcp.Dispose();   // non legge più o è caduto: finisce anche la lettura e il programma esce dall'elenco
        }

        private static Task Write(NetworkStream s, string text) => s.WriteAsync(Encoding.ASCII.GetBytes(text)).AsTask();

        /// <summary>Riga di spot nel formato dei cluster (colonne fisse): «DX de IZ0JNY-#:  7025.0  IK0ABC  CW 24 dB 24 WPM CQ  1852Z».</summary>
        public static string Format(string spotter, long hz, string call, double snrDb, double wpm, bool cq, DateTime utc)
        {
            string de = (spotter + "-#:").PadRight(10);
            string f = (hz / 1000.0).ToString("0.0", CultureInfo.InvariantCulture).PadLeft(8);
            string comment = $"CW {snrDb,3:0} dB {wpm,2:0} WPM {(cq ? "CQ" : "  ")}";
            return $"DX de {de}{f}  {call,-12} {comment,-30} {utc:HHmm}Z";
        }

        /// <summary>Manda uno spot a tutti i programmi collegati (se non è un doppione recente). Restituisce true se è partito.</summary>
        public bool Spot(long hz, string call, double snrDb, double wpm, bool cq)
        {
            string key = $"{call}@{hz / 500}";
            var now = DateTime.UtcNow;
            lock (_recent)
            {
                if (_recent.TryGetValue(key, out var t) && now - t < Repeat) return false;
                _recent[key] = now;
                if (_recent.Count > 2000)
                {
                    var old = new List<string>();
                    foreach (var kv in _recent) if (now - kv.Value > Repeat) old.Add(kv.Key);
                    foreach (var k in old) _recent.Remove(k);
                }
            }
            byte[] line = Encoding.ASCII.GetBytes(Format(Spotter, hz, call, snrDb, wpm, cq, now) + "\r\n");
            lock (_clients)
                foreach (var c in _clients)
                    if (!c.Queue.Writer.TryWrite(line)) { try { c.Tcp.Dispose(); } catch { } }
            return true;
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            lock (_clients) foreach (var c in _clients) try { c.Tcp.Dispose(); } catch { }
        }
    }
}
