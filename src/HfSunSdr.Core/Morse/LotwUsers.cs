// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (c) 2026 Eugen Trifu, YO9VA
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Threading;
using System.Threading.Tasks;

namespace HfSunSdr.Morse
{
    /// <summary>
    /// L'elenco pubblico degli utenti LoTW (ARRL): «NOMINATIVO,2026-10-12,15:05:30», con la data dell'ultimo invio, aggiornato
    /// circa ogni settimana. Lo SCP è fatto soprattutto di stazioni da contest: qui ci sono anche le altre (9K2MU). Serve solo a
    /// riconoscere un nominativo letto proprio così, mai a indovinarne uno: con più di 200 000 nominativi quasi ogni pezzo di
    /// testo ne ha uno vicino.
    /// </summary>
    public static class LotwUsers
    {
        public const string Url = "https://lotw.arrl.org/lotw-user-activity.csv";
        public const string FileName = "lotw-user-activity.csv";
        /// <summary>Ogni quanto si guarda se c'è un file nuovo.</summary>
        public static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
        /// <summary>Chi non invia da tanti anni probabilmente non è più in aria.</summary>
        public const int Years = 10;
        /// <summary>I nominativi più corti (3-4 caratteri) somigliano troppo al rumore: per quelli resta lo SCP, o la ripetizione.</summary>
        public const int MinLength = CallDatabase.ShortCall + 1;
        /// <summary>Meno righe valide di così: non è il file giusto (pagina di errore, file a metà).</summary>
        public const int MinLines = 50_000;
        private const long MaxBytes = 64L << 20;

        /// <summary>I nominativi attivi dopo <paramref name="since"/>; <paramref name="lines"/>: tutte le righe valide lette.</summary>
        public static HashSet<string> Parse(TextReader r, DateTime since, out int lines)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            lines = 0;
            for (string? l; (l = r.ReadLine()) != null;)
            {
                int c = l.IndexOf(',');
                if (c < 3 || l.Length < c + 11) continue;
                if (!DateTime.TryParseExact(l.AsSpan(c + 1, 10), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) continue;
                lines++;
                if (d < since) continue;
                string call = CallDatabase.Base(l[..c].Trim().ToUpperInvariant());
                if (call.Length >= MinLength && CallReader.LooksLikeCall(call)) set.Add(call);
            }
            return set;
        }

        /// <summary>Il file in <paramref name="path"/>, o null se manca o non è l'elenco.</summary>
        public static HashSet<string>? Load(string path)
        {
            if (!File.Exists(path)) return null;
            using var r = new StreamReader(path);
            var set = Parse(r, DateTime.UtcNow.AddYears(-Years), out int lines);
            return lines >= MinLines ? set : null;
        }

        /// <summary>Il file manca o ha più di una settimana.</summary>
        public static bool IsOld(string path) => !File.Exists(path) || DateTime.UtcNow - File.GetLastWriteTimeUtc(path) > MaxAge;

        /// <summary>
        /// Scarica il file se sul server è cambiato. Prima in un file a parte: quello buono si sostituisce solo con uno intero e
        /// valido. Vero se il file è nuovo; falso se era già aggiornato. Un errore è un'eccezione e lascia tutto com'era.
        /// </summary>
        public static async Task<bool> UpdateAsync(HttpClient http, string path, string url = Url, CancellationToken ct = default)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (File.Exists(path)) req.Headers.IfModifiedSince = new DateTimeOffset(File.GetLastWriteTimeUtc(path));
            using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (res.StatusCode == HttpStatusCode.NotModified) { File.SetLastWriteTimeUtc(path, DateTime.UtcNow); return false; }
            res.EnsureSuccessStatusCode();
            if (res.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException("file too large");
            string tmp = path + ".tmp";
            try
            {
                using (var f = File.Create(tmp))
                using (var s = await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
                {
                    var buf = new byte[81920];
                    long total = 0;
                    for (int n; (n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0;)
                    {
                        if ((total += n) > MaxBytes) throw new InvalidDataException("file too large");
                        await f.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                    }
                    if (res.Content.Headers.ContentLength is long want && total != want) throw new InvalidDataException("incomplete file");
                }
                if (Load(tmp) == null) throw new InvalidDataException("not the LoTW user list");
                File.Move(tmp, path, true);
                return true;
            }
            finally { try { File.Delete(tmp); } catch (IOException) { } }
        }
    }
}
