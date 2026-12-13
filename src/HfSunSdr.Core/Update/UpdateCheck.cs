using System.Linq;
// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HfSunSdr.Update
{
    /// <summary>Una versione più nuova pubblicata su GitHub.</summary>
    public sealed record UpdateInfo(Version Version, string Tag, string DownloadUrl, string PageUrl, string FileName);

    /// <summary>
    /// Controllo degli aggiornamenti con l'API delle release di GitHub (repository pubblico, nessun dato inviato
    /// oltre alla richiesta): confronta la versione del programma con l'ultima release e sceglie il file per il sistema.
    /// </summary>
    public static class UpdateCheck
    {
        /// <summary>Le release di questa versione (YO9VA): quelle del CWKey ufficiale la sostituirebbero.</summary>
        public const string Repo = "Eugen68/CWKey-for-Yaesu-FTDX-10";
        /// <summary>Il progetto originale di IZ0JNY (sostenitori, pagina del progetto).</summary>
        public const string UpstreamRepo = "IZ0JNY/CWKey";
        public const string LatestApi = "https://api.github.com/repos/" + Repo + "/releases/latest";
        /// <summary>Elenco delle release: SunKeyMB1 cerca qui la sua più recente (tag «mb1-v…»), che non è la «latest» del repository.</summary>
        public const string ListApi = "https://api.github.com/repos/" + Repo + "/releases?per_page=40";
        public const string ReleasesPage = "https://github.com/" + Repo + (Brand.IsSideEdition ? "/releases" : "/releases/latest");

        /// <summary>Prefissi delle edizioni con release proprie: «mb1-v0.5.6» (SunKeyMB1), «flex-v0.5.6» (SunKey_Flex).</summary>
        public static readonly string[] EditionPrefixes = { "mb1-", "flex-" };

        /// <summary>Edizione di un tag: «mb1-», «flex-» o «» per SunKey.</summary>
        public static string EditionOf(string tag)
        {
            foreach (var p in EditionPrefixes) if (tag.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return p;
            return "";
        }

        /// <summary>Il tag è di questa edizione: «v0.5.6» per SunKey, «mb1-v0.5.6» per SunKeyMB1, «flex-v0.5.6» per SunKey_Flex.</summary>
        public static bool IsOwnTag(string? tag, string prefix = Brand.TagPrefix)
        {
            if (string.IsNullOrWhiteSpace(tag)) return false;
            return string.Equals(EditionOf(tag.Trim()), EditionOf(prefix), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Versione da un tag come «v0.4.0», «v0.3.2-beta» o «flex-v0.5.6»; null se non si legge.</summary>
        public static Version? ParseTag(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag)) return null;
            string s = tag.Trim();
            s = s[EditionOf(s).Length..];
            s = s.TrimStart('v', 'V');
            int dash = s.IndexOfAny(new[] { '-', '+' });
            if (dash >= 0) s = s[..dash];
            return Version.TryParse(s, out var v) ? new Version(v.Major, v.Minor, Math.Max(0, v.Build)) : null;
        }

        /// <summary>Nome del file da scaricare per questo sistema.</summary>
        public static string AssetFor(OSPlatform? os = null, Architecture? arch = null)
        {
            arch ??= RuntimeInformation.OSArchitecture;
            if (os == OSPlatform.Linux || (os == null && OperatingSystem.IsLinux())) return Brand.Name + "-x86_64.AppImage";
            if (os == OSPlatform.OSX || (os == null && OperatingSystem.IsMacOS()))
                return arch == Architecture.Arm64 ? Brand.Name + "-macOS-AppleSilicon.zip" : Brand.Name + "-macOS-Intel.zip";
            return Brand.Name + "-Setup.exe";
        }

        /// <summary>Il file della release è quello per questo sistema: «CWKey-Setup.exe» oppure con la versione nel nome, «CWKey-1.0.1-Setup.exe».</summary>
        public static bool IsAsset(string? name, string asset)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (string.Equals(name, asset, StringComparison.OrdinalIgnoreCase)) return true;
            string head = Brand.Name + "-", tail = asset.StartsWith(head, StringComparison.OrdinalIgnoreCase) ? asset[(head.Length - 1)..] : "-" + asset;
            if (!name.StartsWith(head, StringComparison.OrdinalIgnoreCase) || !name.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) return false;
            string mid = name[head.Length..^tail.Length];
            return mid.Length > 0 && char.IsDigit(mid[0]) && mid.All(c => char.IsDigit(c) || c == '.');
        }

        /// <summary>Legge la risposta di «releases/latest»: null se non è più nuova di <paramref name="current"/>.</summary>
        public static UpdateInfo? Parse(string json, Version current, string asset, string prefix = Brand.TagPrefix)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                // elenco delle release (SunKeyMB1, SunKey_Flex): la più nuova con il tag di questa edizione
                UpdateInfo? best = null;
                foreach (var r in root.EnumerateArray())
                {
                    var u = Release(r, current, asset, prefix);
                    if (u != null && (best == null || u.Version > best.Version)) best = u;
                }
                return best;
            }
            return Release(root, current, asset, prefix);
        }

        private static UpdateInfo? Release(JsonElement root, Version current, string asset, string prefix)
        {
            if (root.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
            string tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (!IsOwnTag(tag, prefix)) return null;
            var v = ParseTag(tag);
            var cur = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
            if (v == null || v <= cur) return null;
            string page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage;
            string url = page, file = "";
            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                foreach (var a in assets.EnumerateArray())
                    if (a.TryGetProperty("name", out var n) && IsAsset(n.GetString(), asset)
                        && a.TryGetProperty("browser_download_url", out var u))
                    { url = u.GetString() ?? page; file = n.GetString() ?? asset; break; }
            return new UpdateInfo(v, tag, url, page, file);
        }

        /// <summary>Chiede a GitHub l'ultima release; null se non c'è niente di nuovo o la rete non risponde.</summary>
        public static async Task<UpdateInfo?> CheckAsync(Version current, CancellationToken ct = default)
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd($"{Brand.Name}/{current.ToString(3)}");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            string json = await http.GetStringAsync(Brand.IsSideEdition ? ListApi : LatestApi, ct);
            return Parse(json, current, AssetFor());
        }
    }
}
