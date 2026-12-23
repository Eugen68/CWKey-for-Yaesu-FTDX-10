using System.IO;
using HfSunSdr.Settings;
using Xunit;

namespace HfSunSdr.Tests
{
    public class SettingsTests
    {
        [Fact]
        public void Vecchie_impostazioni_con_8_macro_ricevono_il_secondo_banco()
        {
            string path = Path.Combine(Path.GetTempPath(), $"hfsun-{System.Guid.NewGuid():N}.json");
            var old = new AppSettings();
            old.Macros.RemoveRange(8, old.Macros.Count - 8);
            old.Macros[0].Text = "CQ TEST";
            old.Save(path);
            var s = AppSettings.Load(path);
            File.Delete(path);
            Assert.Equal(AppSettings.MacroCount, s.Macros.Count);
            Assert.Equal("CQ TEST", s.Macros[0].Text);       // le macro dell'utente restano
            Assert.Equal("TEST", s.Macros[8].Name);           // Maiusc + F1
        }

        [Fact]
        public void File_rovinato_si_usa_la_copia_di_riserva()
        {
            string dir = Path.Combine(Path.GetTempPath(), $"hfsun-{System.Guid.NewGuid():N}");
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "settings.json");
                new AppSettings { MyCall = "YO9AAA" }.Save(path);
                new AppSettings { MyCall = "YO9BBB" }.Save(path);
                Assert.Equal("YO9BBB", AppSettings.Load(path).MyCall);
                Assert.Null(AppSettings.LoadWarning);
                Assert.False(File.Exists(path + ".tmp"));

                string all = File.ReadAllText(path);
                File.WriteAllText(path, all[..(all.Length / 2)]);   // PC spento a metà della scrittura
                var s = AppSettings.Load(path);
                Assert.Equal("YO9AAA", s.MyCall);
                Assert.NotNull(AppSettings.LoadWarning);
                Assert.True(File.Exists(path + ".bad"));
                s.Save(path);                                       // la copia di riserva resta buona
                Assert.Equal("YO9AAA", AppSettings.Load(path + ".bak").MyCall);

                // rovinato e senza copia: si riparte da quelle di serie, ma il file resta da parte
                File.Delete(path + ".bak");
                File.WriteAllText(path, "");
                Assert.Equal("", AppSettings.Load(path).MyCall);
                Assert.NotNull(AppSettings.LoadWarning);
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
