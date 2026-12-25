using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HfSunSdr.Morse;
using Xunit;

namespace HfSunSdr.Tests
{
    /// <summary>L'elenco degli utenti LoTW accanto allo SCP.</summary>
    public class LotwUsersTests
    {
        private sealed class Fake : HttpMessageHandler
        {
            public Func<HttpRequestMessage, HttpResponseMessage> Answer = _ => new(HttpStatusCode.OK);
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct) => Task.FromResult(Answer(r));
        }

        private static CallDatabase Db(params string[] calls)
        {
            string p = Path.GetTempFileName();
            File.WriteAllLines(p, calls);
            try { return CallDatabase.Load(p)!; } finally { File.Delete(p); }
        }

        private static string Csv(int lines)
        {
            var sb = new StringBuilder("9K2MU,2026-10-12,15:05:30\n");
            for (int i = 1; i < lines; i++) sb.Append((char)('A' + i % 26)).Append((char)('A' + i / 26 % 26)).Append(i / 676 % 10).Append((char)('A' + i / 6760 % 26)).Append("XQ,2026-01-01,00:00:00\n");
            return sb.ToString();
        }

        [Fact]
        public void Si_leggono_i_nominativi_attivi_e_non_troppo_corti()
        {
            var set = LotwUsers.Parse(new StringReader("9K2MU,2026-10-12,15:05:30\r\nE2A,2026-01-01,00:00:00\nDL1OLD,2009-01-01,00:00:00\nEA8/DL1ABC,2025-01-01,00:00:00\n<html>,x\n\nSM5XYZ\n"), new DateTime(2016, 1, 1), out int n);
            Assert.Equal(4, n);
            Assert.Equal(new[] { "9K2MU", "DL1ABC" }, set.OrderBy(x => x, StringComparer.Ordinal));
        }

        [Fact]
        public void Si_riconosce_ma_non_si_indovina()
        {
            var db = Db("SM5ABC", "DL1ABC").WithOthers(new HashSet<string> { "9K2MU", "DL1ABD" });
            Assert.True(db.Contains("9K2MU"));
            Assert.True(db.Contains("9K2MU/P"));
            Assert.False(db.InMain("9K2MU"));
            Assert.Null(db.Correct("9K2MA"));                     // un punto di differenza: resta com'è
            Assert.Equal("DL1ABD", db.Correct("DL1ABD"));         // esiste: non diventa DL1ABC
            Assert.Equal("9K2MU", new StationCalls(() => db, () => "YO9VA").Pick(1, "CQ DX DE 9K2MU K", null));
            Assert.True(StationCalls.Confirms("CQ DX DE 9K2MU K", "9K2MU", db));
            Assert.False(db.WithOthers(null).Contains("9K2MU"));
        }

        [Fact]
        public async Task Lo_scaricamento_non_rovina_il_file_buono()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"cwk-lotw-{Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, LotwUsers.FileName);
            var fake = new Fake();
            using var http = new HttpClient(fake);
            try
            {
                Assert.True(LotwUsers.IsOld(file));
                string good = Csv(LotwUsers.MinLines + 10);
                fake.Answer = r => { Assert.Null(r.Headers.IfModifiedSince); return new(HttpStatusCode.OK) { Content = new StringContent(good) }; };
                Assert.True(await LotwUsers.UpdateAsync(http, file));
                Assert.Contains("9K2MU", LotwUsers.Load(file)!);
                Assert.False(LotwUsers.IsOld(file));

                // una settimana dopo: pagina di errore con stato 200, errore del server, file uguale
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-8));
                Assert.True(LotwUsers.IsOld(file));
                fake.Answer = r => { Assert.NotNull(r.Headers.IfModifiedSince); return new(HttpStatusCode.OK) { Content = new StringContent("<html>maintenance</html>") }; };
                await Assert.ThrowsAsync<InvalidDataException>(() => LotwUsers.UpdateAsync(http, file));
                fake.Answer = _ => new(HttpStatusCode.ServiceUnavailable);
                await Assert.ThrowsAsync<HttpRequestException>(() => LotwUsers.UpdateAsync(http, file));
                Assert.Equal(good, File.ReadAllText(file));
                Assert.True(LotwUsers.IsOld(file));               // si riprova
                fake.Answer = _ => new(HttpStatusCode.NotModified);
                Assert.False(await LotwUsers.UpdateAsync(http, file));
                Assert.False(LotwUsers.IsOld(file));
                Assert.Single(Directory.GetFiles(dir));           // niente file a metà
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
