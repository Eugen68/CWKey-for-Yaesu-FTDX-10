// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Il nominativo nella finestra di Log4OM (Remote Control interface v1.1).
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Net.Sockets;
using System.Security;
using System.Text;
using System.Threading.Tasks;

namespace HfSunSdr.Logging
{
    /// <summary>
    /// «Remote control» di Log4OM 2: messaggi XML via UDP (porta 2241 di serie). Con <c>SetCallsign</c> il nominativo
    /// compare nella finestra di inserimento di Log4OM (con nome, QTH e «già collegato»), come quando lo si scrive lì;
    /// <c>ClearUI</c> la svuota. Log4OM ignora entrambi se il nominativo l'ha scritto l'operatore a mano.
    /// </summary>
    public static class Log4OmRemote
    {
        public const int DefaultPort = 2241;

        /// <summary>Il messaggio XML: <c>SetCallsign</c> col nominativo, o <c>ClearUI</c> se è vuoto.</summary>
        public static string Message(string call)
        {
            call = call.Trim().ToUpperInvariant();
            string id = Guid.NewGuid().ToString().ToUpperInvariant();
            return call.Length == 0
                ? $"<RemoteControlRequest><MessageId>{id}</MessageId><RemoteControlMessage>ClearUI</RemoteControlMessage></RemoteControlRequest>"
                : $"<RemoteControlRequest><MessageId>{id}</MessageId><RemoteControlMessage>SetCallsign</RemoteControlMessage><Callsign>{SecurityElement.Escape(call)}</Callsign></RemoteControlRequest>";
        }

        /// <summary>Manda il nominativo (o lo svuota) a Log4OM. La risposta non serve: non si aspetta.</summary>
        public static async Task SendCallsignAsync(string host, int port, string call)
        {
            using var udp = new UdpClient();
            byte[] b = Encoding.UTF8.GetBytes(Message(call));
            await udp.SendAsync(b, b.Length, host, port);
        }
    }
}
