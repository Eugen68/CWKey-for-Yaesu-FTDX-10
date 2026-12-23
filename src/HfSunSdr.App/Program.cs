// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace HfSunSdr.App
{
    public static class Program
    {
        [STAThread]
        public static void Main(string[] args)
        {
            // un errore all'avvio (per esempio su macOS) finisce nel registro Documenti/CWKey/cwkey-log.txt
            AppDomain.CurrentDomain.UnhandledException += (_, e) => Engine.LogToFile("ERRORE: " + e.ExceptionObject);
            // anche gli errori dei lavori in sottofondo (collegamento, skimmer, aggiornamenti) finiscono nel registro
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (_, e) => { Engine.LogToFile("ERRORE in sottofondo: " + e.Exception); e.SetObserved(); };
            // più copie sullo stesso PC: «--session nome» (o «--sessione nome») apre quella sessione con le sue impostazioni
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] is "--session" or "--sessione" or "-s") Settings.AppSettings.Session = Settings.AppSettings.SafeSession(args[i + 1]);
            Engine.LogToFile("Avvio · " + Engine.SystemLine() + (Settings.AppSettings.Session.Length > 0 ? " · sessione " + Settings.AppSettings.Session : ""));
            try { BuildAvaloniaApp().StartWithClassicDesktopLifetime(args); }
            catch (Exception ex) { Engine.LogToFile("ERRORE all'avvio: " + ex); throw; }
        }

        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
    }

    /// <summary>Quali copie di CWKey sono aperte su questo PC: un mutex con nome per la copia normale e uno per ogni sessione.</summary>
    public static class Instances
    {
        private static readonly System.Collections.Generic.List<System.Threading.Mutex> Held = new();
        private static string Name(string session) => Brand.Name + "-istanza-" + (session.Length == 0 ? "principale" : session.ToLowerInvariant());

        /// <summary>Prende il posto della sessione ("" = normale); false se un'altra copia la sta già usando.</summary>
        public static bool TryTake(string session)
        {
            try
            {
                var m = new System.Threading.Mutex(true, Name(session), out bool created);
                if (!created) { m.Dispose(); return false; }
                Held.Add(m);
                return true;
            }
            catch { return true; }   // se il sistema non ha i mutex con nome si apre e basta
        }

        /// <summary>La sessione è già aperta in un'altra copia?</summary>
        public static bool InUse(string session)
        {
            try
            {
                if (System.Threading.Mutex.TryOpenExisting(Name(session), out var m)) { m.Dispose(); return true; }
            }
            catch { }
            return false;
        }
    }

    public sealed class App : Application
    {
        public override void Initialize()
        {
            // nome nella barra dei menu del Mac (senza: «Avalonia Application»)
            Name = HfSunSdr.Brand.Name;
            Styles.Add(new FluentTheme());
            RequestedThemeVariant = ThemeVariant.Dark;
        }

        private static Settings.AppSettings LoadSettings()
        {
            var s = Settings.AppSettings.Load();
            if (Settings.AppSettings.LoadWarning is { } w) Engine.LogToFile(w);
            return s;
        }

        public override void OnFrameworkInitializationCompleted()
        {
            if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
            {
                // un errore nell'interfaccia si registra e il programma resta aperto
                Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) => { Engine.LogToFile("ERRORE nell'interfaccia: " + e.Exception); e.Handled = true; };
                // la copia normale è già aperta e non è stata scelta una sessione: si chiede quale sessione aprire
                if (Settings.AppSettings.Session.Length == 0 && !Instances.TryTake(""))
                {
                    var s0 = LoadSettings();
                    Lang.Init(s0.Language);
                    var sw = new SessionWindow();
                    d.MainWindow = sw;
                    sw.Chosen += name =>
                    {
                        Settings.AppSettings.Session = name;
                        var s = LoadSettings();
                        Lang.Init(s.Language);
                        s.LocalizeMacroNames();
                        var mw = new MainWindow(s);
                        d.MainWindow = mw;
                        mw.Show();
                        sw.Close();
                    };
                }
                else
                {
                    if (Settings.AppSettings.Session.Length > 0) Instances.TryTake(Settings.AppSettings.Session);
                    var s = LoadSettings();
                    Lang.Init(s.Language);
                    s.LocalizeMacroNames();
                    d.MainWindow = new MainWindow(s);
                }
            }
            base.OnFrameworkInitializationCompleted();
        }
    }
}
