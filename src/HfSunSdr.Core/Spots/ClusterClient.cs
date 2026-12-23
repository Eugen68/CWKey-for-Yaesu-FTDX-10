// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace HfSunSdr.Spots
{
    /// <summary>Uno spot del DX cluster.</summary>
    public sealed record ClusterSpot(long FrequencyHz, string Call, string Spotter, string Comment, DateTime Utc);

    /// <summary>
    /// Cliente telnet di un DX cluster: il server cluster interno di Log4OM (che rimanda gli spot che riceve) o
    /// un qualunque cluster DX Spider/AR-Cluster/CC Cluster. Fa il login con il nominativo, legge le righe
    /// «DX de …» e tiene gli spot degli ultimi minuti. Si ricollega da solo se la connessione cade.
    /// </summary>
    public sealed class ClusterClient : IDisposable
    {
        private static readonly Regex Line = new(
            @"^DX de\s+(?<spotter>[A-Z0-9/#\-]+):?\s+(?<freq>\d+(?:\.\d+)?)\s+(?<call>[A-Z0-9/]+)\s+(?<comment>.*?)\s*(?<time>\d{4})Z",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private readonly object _lock = new();
        private readonly Dictionary<string, ClusterSpot> _spots = new(StringComparer.OrdinalIgnoreCase);
        private CancellationTokenSource? _cts;

        public string Host { get; }
        public int Port { get; }
        public string Login { get; }
        /// <summary>Per quanto tempo uno spot resta valido.</summary>
        public TimeSpan MaxAge { get; set; } = TimeSpan.FromMinutes(20);
        public bool Connected { get; private set; }
        public string Status { get; private set; } = "";
        public event Action<ClusterSpot>? SpotReceived;

        public ClusterClient(string host, int port, string login)
        {
            Host = host; Port = port; Login = login;
        }

        /// <summary>Riconosce una riga «DX de …» (frequenza in kHz).</summary>
        public static ClusterSpot? Parse(string line, DateTime? now = null)
        {
            var m = Line.Match(line.Trim());
            if (!m.Success) return null;
            if (!double.TryParse(m.Groups["freq"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double khz)) return null;
            if (khz < 1000 || khz > 1_000_000) return null;
            return new ClusterSpot((long)Math.Round(khz * 1000), m.Groups["call"].Value.ToUpperInvariant(),
                m.Groups["spotter"].Value.ToUpperInvariant(), m.Groups["comment"].Value.Trim(), now ?? DateTime.UtcNow);
        }

        /// <summary>Aggiunge uno spot (l'ultimo per ogni nominativo vince).</summary>
        public void Add(ClusterSpot s)
        {
            lock (_lock) _spots[s.Call] = s;
            try { SpotReceived?.Invoke(s); } catch { }
        }

        /// <summary>Spot ancora validi tra <paramref name="loHz"/> e <paramref name="hiHz"/>.</summary>
        public List<ClusterSpot> Spots(long loHz, long hiHz)
        {
            var limit = DateTime.UtcNow - MaxAge;
            lock (_lock)
            {
                foreach (var k in _spots.Where(p => p.Value.Utc < limit).Select(p => p.Key).ToList()) _spots.Remove(k);
                return _spots.Values.Where(s => s.FrequencyHz >= loHz && s.FrequencyHz <= hiHz).OrderBy(s => s.FrequencyHz).ToList();
            }
        }

        public void Start()
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _ = Task.Run(() => Loop(ct));
        }

        private async Task Loop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var tcp = new TcpClient();
                    Status = $"collegamento a {Host}:{Port}…";
                    using (var t = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        t.CancelAfter(TimeSpan.FromSeconds(8));
                        await tcp.ConnectAsync(Host, Port, t.Token);
                    }
                    KeepAlive(tcp.Client);
                    Connected = true;
                    Status = $"collegato a {Host}:{Port}";
                    using var stream = tcp.GetStream();
                    var buf = new byte[4096];
                    var sb = new StringBuilder();
                    bool loggedIn = false;
                    while (!ct.IsCancellationRequested)
                    {
                        var readTask = stream.ReadAsync(buf, ct).AsTask();
                        // se il cluster non chiede il nominativo entro 3 s, lo si manda lo stesso
                        if (!loggedIn && await Task.WhenAny(readTask, Task.Delay(3000, ct)) != readTask)
                        {
                            await SendLogin(stream, ct); loggedIn = true;
                        }
                        int n = await readTask;
                        if (n <= 0) break;
                        sb.Append(Encoding.Latin1.GetString(buf, 0, n));
                        string text = sb.ToString();
                        if (!loggedIn && Regex.IsMatch(text, @"(login|call|callsign|nominativo)\s*:?\s*$", RegexOptions.IgnoreCase))
                        {
                            await SendLogin(stream, ct); loggedIn = true; sb.Clear(); continue;
                        }
                        int nl;
                        while ((nl = text.IndexOf('\n')) >= 0)
                        {
                            string line = text[..nl].TrimEnd('\r');
                            text = text[(nl + 1)..];
                            if (Parse(line) is { } s) Add(s);
                        }
                        sb.Clear().Append(text);
                    }
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex) { Status = $"{Host}:{Port} non raggiungibile ({ex.Message})"; }
                Connected = false;
                try { await Task.Delay(10000, ct); } catch { break; }
            }
            Connected = false;
        }

        /// <summary>
        /// Un cluster può tacere a lungo, quindi il silenzio non dice niente: è il sistema a controllare ogni tanto che
        /// l'altro capo ci sia ancora. Rete caduta senza chiusura: la lettura finisce in circa un minuto e mezzo e ci si
        /// ricollega, invece di aspettare per sempre.
        /// </summary>
        internal static void KeepAlive(Socket s)
        {
            try
            {
                s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveTime, 60);
                s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveInterval, 10);
                s.SetSocketOption(SocketOptionLevel.Tcp, SocketOptionName.TcpKeepAliveRetryCount, 3);
            }
            catch (Exception) { }   // sistemi vecchi: resta il controllo con i tempi di serie
            try { s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.KeepAlive, true); } catch (Exception) { }
        }

        private async Task SendLogin(NetworkStream s, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(Login)) return;
            byte[] b = Encoding.ASCII.GetBytes(Login.Trim().ToUpperInvariant() + "\r\n");
            await s.WriteAsync(b, ct);
        }

        public void Dispose()
        {
            _cts?.Cancel();
        }
    }
}
