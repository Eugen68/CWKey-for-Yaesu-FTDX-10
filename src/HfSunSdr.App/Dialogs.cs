// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// Scheda delle macro ispirata a IP-TRX-CTRL (UI/KeyerWindows.cs), Copyright (C) 2026 Costantino Cerrotta IC8TEM
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using HfSunSdr.Settings;

namespace HfSunSdr.App
{
    /// <summary>
    /// Scheda MACRO: i messaggi dei tasti F1–F8 e Maiusc + F1–F8 (nome sul tasto e testo) e i dati che le macro usano
    /// ({MYCALL}, {NAME}, {RST}). Si salva da sola mentre si scrive.
    /// </summary>
    public sealed class MacroEditor : UserControl
    {
        public event Action? Changed;
        /// <summary>Salva o Annulla: si torna alla schermata di prima.</summary>
        public event Action<bool>? Done;
        private readonly AppSettings _s;
        private (string name, string text)[] _saved = Array.Empty<(string, string)>();

        /// <summary>Ricorda le macro com'erano all'apertura, per Annulla.</summary>
        public void BeginEdit()
        {
            _saved = new (string, string)[AppSettings.MacroCount];
            for (int i = 0; i < AppSettings.MacroCount; i++) _saved[i] = (_s.Macros[i].Name, _s.Macros[i].Text);
        }
        private readonly TextBox[] _names = new TextBox[AppSettings.MacroCount], _texts = new TextBox[AppSettings.MacroCount];
        private bool _loading;

        /// <summary>Riscrive i testi (dopo un cambio in ⚙ del nominativo, del nome o delle zone).</summary>
        public void Reload()
        {
            _loading = true;
            for (int i = 0; i < AppSettings.MacroCount; i++)
            {
                _names[i].Text = _s.ToFriendly(_s.Macros[i].Name);
                _texts[i].Text = _s.ToFriendly(_s.Macros[i].Text);
            }
            _loading = false;
        }

        public MacroEditor(AppSettings s)
        {
            _s = s;
            var mono = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
            TextBox Box(string? text)
            {
                return new TextBox { Text = text, FontFamily = mono, Padding = new Thickness(4, 1), MinHeight = 22, FontSize = 12, Margin = new Thickness(0, 1, 4, 1) };
            }
            TextBox? last = null;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,96,*") };
            for (int i = 0; i < AppSettings.MacroCount; i++)
            {
                int idx = i;
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var l = new TextBlock { Text = i < 8 ? $"F{i + 1}" : $"⇧F{i - 7}", VerticalAlignment = VerticalAlignment.Center, FontSize = 11, Margin = new Thickness(0, i == 8 ? 8 : 0, 4, 0), Foreground = i < 8 ? Brushes.White : Brushes.LightSkyBlue };
                var n = _names[i] = Box(s.ToFriendly(s.Macros[i].Name));
                var t = _texts[i] = Box(s.ToFriendly(s.Macros[i].Text));
                n.TextChanged += (_, _) => { if (_loading) return; s.Macros[idx].Name = s.FromFriendly(n.Text ?? "").Trim(); Changed?.Invoke(); };
                t.TextChanged += (_, _) => { if (_loading) return; s.Macros[idx].Text = s.FromFriendly(t.Text ?? ""); Changed?.Invoke(); };
                t.GotFocus += (_, _) => last = t;
                Grid.SetRow(l, i); Grid.SetRow(n, i); Grid.SetRow(t, i);
                Grid.SetColumn(n, 1); Grid.SetColumn(t, 2);
                g.Children.Add(l); g.Children.Add(n); g.Children.Add(t);
            }
            // i due campi che cambiano a ogni QSO si aggiungono con un tasto, dove c'è il cursore
            var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Margin = new Thickness(0, 2, 0, 4) };
            bar.Children.Add(new TextBlock { Text = Lang.T("Aggiungi nel messaggio:", "Add to the message:", "Añadir al mensaje:", "Ajouter au message :", "Добавить в сообщение:", "Zur Nachricht hinzufügen:"), FontSize = 11, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center });
            foreach (var (label, field) in new[] { (Lang.T("nominativo del corrispondente", "the other station's call", "indicativo del corresponsal", "indicatif du correspondant", "позывной корреспондента", "Rufzeichen der Gegenstation"), AppSettings.CallField), (Lang.T("numero progressivo", "serial number", "número de serie", "numéro de série", "порядковый номер", "Seriennummer"), AppSettings.SerialField) })
            {
                var b = new Button { Content = "+ " + label, FontSize = 11, Padding = new Thickness(6, 1) };
                b.Click += (_, _) =>
                {
                    var box = last ?? _texts[0];
                    int at = Math.Clamp(box.CaretIndex, 0, (box.Text ?? "").Length);
                    string txt = box.Text ?? "";
                    string ins = (at > 0 && txt[at - 1] != ' ' ? " " : "") + field + " ";
                    box.Text = txt.Insert(at, ins);
                    box.CaretIndex = at + ins.Length;
                    box.Focus();
                };
                bar.Children.Add(b);
            }
            var help = new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, FontSize = 10, Foreground = Brushes.Gray, Margin = new Thickness(0, 4, 0, 0),
                Text = Lang.T($"Scrivi i messaggi come li trasmetti: il tuo nominativo, il nome e le zone sono già quelli di ⚙. Solo {AppSettings.CallField} (la casella in basso) e {AppSettings.SerialField} (001, 002…, con il tasto Contest) cambiano a ogni QSO. ", $"Write the messages as you send them: your call, name and zones are already those in ⚙. Only {AppSettings.CallField} (the box at the bottom) and {AppSettings.SerialField} (001, 002…, with the Contest button) change every QSO. ", $"Escribe los mensajes tal como los transmites: tu indicativo, nombre y zonas ya son los de ⚙. Solo {AppSettings.CallField} (la casilla de abajo) y {AppSettings.SerialField} (001, 002…, con el botón Contest) cambian en cada QSO. ", $"Écrivez les messages comme vous les transmettez : votre indicatif, nom et zones sont déjà ceux de ⚙. Seuls {AppSettings.CallField} (la case en bas) et {AppSettings.SerialField} (001, 002…, avec le bouton Contest) changent à chaque QSO. ", $"Пишите сообщения так, как передаёте их: ваш позывной, имя и зоны уже взяты из ⚙. Только {AppSettings.CallField} (поле внизу) и {AppSettings.SerialField} (001, 002…, с кнопкой Contest) меняются в каждой связи. ", $"Schreibe die Nachrichten so, wie du sie sendest: dein Rufzeichen, Name und Zonen kommen schon aus ⚙. Nur {AppSettings.CallField} (das Feld unten) und {AppSettings.SerialField} (001, 002…, mit der Contest-Taste) ändern sich bei jedem QSO. ") +
                       Lang.T("⇧F1–⇧F8: secondo banco, con Maiusc + F1…F8 o Maiusc + clic sul tasto. ", "⇧F1–⇧F8: second bank, with Shift + F1…F8 or Shift + click on the key. ", "⇧F1–⇧F8: segundo banco, con Mayús + F1…F8 o Mayús + clic en la tecla. ", "⇧F1–⇧F8 : deuxième banque, avec Maj + F1…F8 ou Maj + clic sur la touche. ", "⇧F1–⇧F8: второй банк, Shift + F1…F8 или Shift + щелчок по кнопке. ", "⇧F1–⇧F8: zweite Bank, mit Umschalt + F1…F8 oder Umschalt + Klick auf die Taste. ") +
                       Lang.T("|SK| |KN| |AR| |BT| abbreviazioni unite; > alza e < abbassa la velocità di 2 WPM da quel punto (5NN >TU<).", "|SK| |KN| |AR| |BT| joined prosigns; > raises and < lowers the speed by 2 WPM from that point (5NN >TU<).", "|SK| |KN| |AR| |BT| prosignos unidos; > sube y < baja la velocidad 2 WPM desde ese punto (5NN >TU<).", "|SK| |KN| |AR| |BT| procédures liées ; > augmente et < diminue la vitesse de 2 WPM à partir de ce point (5NN >TU<).", "|SK| |KN| |AR| |BT| слитные служебные знаки; > повышает и < понижает скорость на 2 WPM с этого места (5NN >TU<).", "|SK| |KN| |AR| |BT| zusammengezogene Betriebszeichen; > erhöht und < senkt das Tempo ab dieser Stelle um 2 WPM (5NN >TU<).")
            };
            var save = new Button { Content = Lang.T("Salva", "Save", "Guardar", "Enregistrer", "Сохранить", "Speichern"), Padding = new Thickness(14, 4), FontSize = 13 };
            var cancel = new Button { Content = Lang.T("Annulla", "Cancel", "Cancelar", "Annuler", "Отмена", "Abbrechen"), Padding = new Thickness(14, 4), FontSize = 13 };
            save.Click += (_, _) => Done?.Invoke(true);
            cancel.Click += (_, _) =>
            {
                if (_saved.Length == AppSettings.MacroCount)
                    for (int i = 0; i < AppSettings.MacroCount; i++) { _s.Macros[i].Name = _saved[i].name; _s.Macros[i].Text = _saved[i].text; }
                Reload();
                Changed?.Invoke();
                Done?.Invoke(false);
            };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 6, 0, 6) };
            buttons.Children.Add(save); buttons.Children.Add(cancel);
            var root = new StackPanel();
            root.Children.AddRange(new Control[] { bar, g, help });
            var dock = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            dock.Children.Add(buttons);
            dock.Children.Add(new ScrollViewer { Content = root });
            Content = dock;
        }
    }

    /// <summary>Log QSO: dati del collegamento da mandare al programma di log (Log4OM) in ADIF.</summary>
    /// <summary>Autori, licenza e componenti di terzi.</summary>
    public sealed class CreditsWindow : Window
    {
        public static Version AppVersion => typeof(CreditsWindow).Assembly.GetName().Version ?? new Version(0, 0, 0);

        /// <summary>Apre un indirizzo nel browser del sistema.</summary>
        public static void Open(Visual from, string url)
        {
            try { _ = TopLevel.GetTopLevel(from)?.Launcher.LaunchUriAsync(new Uri(url)); } catch { }
        }

        public CreditsWindow()
        {
            Title = "Credits";
            Width = 460; SizeToContent = SizeToContent.Height;
            FontSize = 12;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowPlaces.Remember(this, "credits");   // posizione e dimensioni di prima
            string ver = AppVersion.ToString(3);
            var p = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
            TextBlock T(string s, double size = 12, FontWeight w = FontWeight.Normal, IBrush? fg = null) =>
                new() { Text = s, FontSize = size, FontWeight = w, TextWrapping = TextWrapping.Wrap, Foreground = fg ?? Brushes.White };
            var grey = new SolidColorBrush(Color.FromRgb(170, 180, 190));
            const string Fork = "https://github.com/Eugen68/CWKey-for-Yaesu-FTDX-10";
            // intestazione: questa versione (YO9VA), poi chi ha fatto CWKey
            var head = new StackPanel { Spacing = 2 };
            head.Children.Add(new TextBlock { Text = HfSunSdr.Brand.Name + " " + ver, FontSize = 26, FontWeight = FontWeight.Bold });
            head.Children.Add(new TextBlock { Text = Lang.T("di YO9VA Eugen, basato su CWKey di IZ0JNY", "by YO9VA Eugen, based on CWKey by IZ0JNY"), FontSize = 16, FontWeight = FontWeight.SemiBold });
            var site = new Button { Content = "github.com/Eugen68/CWKey-for-Yaesu-FTDX-10", Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.LightSkyBlue, FontSize = 13, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            site.Click += (_, _) => Open(this, Fork);
            head.Children.Add(site);
            p.Children.Add(head);
            p.Children.Add(T(Lang.T("Decodificatore, skimmer e keyer CW per lo Yaesu FTDX10 (CAT USB o OmniRig, keyer della radio o DTR/RTS), con un SDRplay RSP sull'uscita RF della radio per lo skimmer. Restano anche le radio di CWKey: SunSDR (TCI), FlexRadio e Icom IC-7610 / IC-7760.",
                "CW decoder, skimmer and keyer for the Yaesu FTDX10 (USB CAT or OmniRig, radio keyer or DTR/RTS), with an SDRplay RSP on the radio's RF tap for the skimmer. The CWKey radios are still there: SunSDR (TCI), FlexRadio and Icom IC-7610 / IC-7760.")));
            p.Children.Add(T(Lang.T("Versione YO9VA (Eugen Trifu): Yaesu FTDX10, SDRplay RSP diretto, registrazione e riproduzione IQ, stazione di run nei pile-up e Block, giornale delle stazioni, segui una stazione sull'SDR, nominativo a Log4OM.",
                "YO9VA version (Eugen Trifu): Yaesu FTDX10, direct SDRplay RSP, IQ recording and playback, run station in pile-ups and Block, station journal, follow a station on the SDR, callsign to Log4OM."), 12, FontWeight.SemiBold));
            p.Children.Add(T(Lang.T("CWKey è sviluppato da Ivan IZ0JNY, con IC8TEM (Costantino Cerrotta) come co-sviluppatore: collegamento TCI, decodificatore, cascata e macro vengono dal suo IP-TRX-CTRL. Il motore di decodifica migliorato viene da CWK PRO 1.4 di IZ0JNY e Yasu JI0VIF.",
                "CWKey is developed by Ivan IZ0JNY, with IC8TEM (Costantino Cerrotta) as co-developer: TCI link, decoder, waterfall and macros come from his IP-TRX-CTRL. The enhanced decoding engine comes from CWK PRO 1.4 by IZ0JNY and Yasu JI0VIF."), 12));
            var orig = new Button { Content = "www.iz0jny.it/cwkey", Padding = new Thickness(0), Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.LightSkyBlue, FontSize = 12, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            orig.Click += (_, _) => Open(this, "https://www.iz0jny.it/cwkey/");
            p.Children.Add(orig);
            p.Children.Add(T(Lang.T("Software libero sotto licenza GNU General Public License 3.0 o successiva (GPL 3.0). Senza alcuna garanzia.\nCodice sorgente: " + Fork + " (questa versione) e https://github.com/IZ0JNY/CWKey (originale)",
                "Free software under the GNU General Public License 3.0 or later (GPL 3.0). No warranty.\nSource code: " + Fork + " (this version) and https://github.com/IZ0JNY/CWKey (original)")));
            p.Children.Add(T(Lang.T("Componenti di terzi", "Third-party components", "Componentes de terceros", "Composants tiers", "Сторонние компоненты", "Komponenten von Dritten"), 13, FontWeight.Bold));
            p.Children.Add(T("• IP-TRX-CTRL — IC8TEM: github.com/ic8tem/IP-TRX-CTRL\n" +
                             Lang.T("• DeepCW, rete neurale per il CW — e04, licenza MIT: github.com/e04/web-deep-cw-decoder e github.com/e04/deepcw-engine (modello model_narrow.onnx)\n", "• DeepCW, neural network for CW — e04, MIT license: github.com/e04/web-deep-cw-decoder and github.com/e04/deepcw-engine (model model_narrow.onnx)\n", "• DeepCW, red neuronal para CW — e04, licencia MIT: github.com/e04/web-deep-cw-decoder y github.com/e04/deepcw-engine (modelo model_narrow.onnx)\n", "• DeepCW, réseau neuronal pour la CW — e04, licence MIT : github.com/e04/web-deep-cw-decoder et github.com/e04/deepcw-engine (modèle model_narrow.onnx)\n", "• DeepCW, нейросеть для CW — e04, лицензия MIT: github.com/e04/web-deep-cw-decoder и github.com/e04/deepcw-engine (модель model_narrow.onnx)\n", "• DeepCW, neuronales Netz für CW — e04, MIT-Lizenz: github.com/e04/web-deep-cw-decoder und github.com/e04/deepcw-engine (Modell model_narrow.onnx)\n") +
                             Lang.T("• cty.dat (prefissi DXCC) — AD1C, country-files.com\n", "• cty.dat (DXCC prefixes) — AD1C, country-files.com\n", "• cty.dat (prefijos DXCC) — AD1C, country-files.com\n", "• cty.dat (préfixes DXCC) — AD1C, country-files.com\n", "• cty.dat (префиксы DXCC) — AD1C, country-files.com\n", "• cty.dat (DXCC-Präfixe) — AD1C, country-files.com\n") +
                             Lang.T("• SDRplay API — SDRplay Ltd (si installa a parte, dal sito SDRplay)\n", "• SDRplay API — SDRplay Ltd (installed separately, from the SDRplay site)\n") +
                             Lang.T("• OmniRig — Alex Shovkoplyas VE3NEA (facoltativo)\n", "• OmniRig — Alex Shovkoplyas VE3NEA (optional)\n") +
                             Lang.T("• Specifica TCI — Expert Electronics, MIT\n", "• TCI specification — Expert Electronics, MIT\n", "• Especificación TCI — Expert Electronics, MIT\n", "• Spécification TCI — Expert Electronics, MIT\n", "• Спецификация TCI — Expert Electronics, MIT\n", "• TCI-Spezifikation — Expert Electronics, MIT\n") +
                             Lang.T("• Avalonia UI, .NET, ONNX Runtime, Microsoft.Data.Sqlite — MIT; SQLite — pubblico dominio", "• Avalonia UI, .NET, ONNX Runtime, Microsoft.Data.Sqlite — MIT; SQLite — public domain", "• Avalonia UI, .NET, ONNX Runtime, Microsoft.Data.Sqlite — MIT; SQLite — dominio público", "• Avalonia UI, .NET, ONNX Runtime, Microsoft.Data.Sqlite — MIT ; SQLite — domaine public", "• Avalonia UI, .NET, ONNX Runtime, Microsoft.Data.Sqlite — MIT; SQLite — общественное достояние", "• Avalonia UI, .NET, ONNX Runtime, Microsoft.Data.Sqlite — MIT; SQLite — gemeinfrei"), 11, FontWeight.Normal, grey));
            var result = T("", 11, FontWeight.Normal, grey);
            var check = new Button { Content = Lang.T("Controlla aggiornamenti", "Check for updates", "Buscar actualizaciones", "Rechercher des mises à jour", "Проверить обновления", "Nach Updates suchen") };
            var get = new Button { Content = Lang.T("Vai alla release", "Go to the release", "Ir a la versión", "Aller à la version", "Перейти к версии", "Zur Version"), IsVisible = false, Background = new SolidColorBrush(Color.FromRgb(40, 110, 60)) };
            var page = new Button { Content = Lang.T("Pagina del progetto", "Project page", "Página del proyecto", "Page du projet", "Страница проекта", "Projektseite") };
            page.Click += (_, _) => Open(this, Fork);
            string? url = null;
            get.Click += (_, _) => { if (url != null) Open(this, url); };
            check.Click += async (_, _) =>
            {
                result.Text = Lang.T("Controllo su GitHub…", "Checking GitHub…", "Consultando GitHub…", "Consultation de GitHub…", "Проверка GitHub…", "Frage GitHub ab…"); check.IsEnabled = false;
                try
                {
                    var u = await HfSunSdr.Update.UpdateCheck.CheckAsync(AppVersion);
                    if (u == null) result.Text = Lang.T($"Hai già l'ultima versione ({ver}).", $"You already have the latest version ({ver}).", $"Ya tienes la última versión ({ver}).", $"Vous avez déjà la dernière version ({ver}).", $"У вас уже последняя версия ({ver}).", $"Du hast schon die neueste Version ({ver}).");
                    else { url = u.PageUrl; get.IsVisible = true; result.Text = Lang.T($"È uscita la versione {u.Version.ToString(3)}", $"Version {u.Version.ToString(3)} is out", $"Ha salido la versión {u.Version.ToString(3)}", $"La version {u.Version.ToString(3)} est sortie", $"Вышла версия {u.Version.ToString(3)}", $"Version {u.Version.ToString(3)} ist erschienen"); }
                }
                catch (Exception ex) { result.Text = Lang.T("GitHub non risponde: ", "GitHub is not answering: ", "GitHub no responde: ", "GitHub ne répond pas : ", "GitHub не отвечает: ", "GitHub antwortet nicht: ") + ex.Message; }
                check.IsEnabled = true;
            };
            var ok = new Button { Content = Lang.T("Chiudi", "Close", "Cerrar", "Fermer", "Закрыть", "Schließen"), IsDefault = true, IsCancel = true };
            ok.Click += (_, _) => Close();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 8, 0, 0) };
            row.Children.AddRange(new Control[] { check, get, page, ok });
            p.Children.Add(row);
            p.Children.Add(result);
            Content = p;
        }
    }

    public sealed class QsoWindow : Window
    {
        public QsoWindow(HfSunSdr.Logging.Qso q)
        {
            Title = "Log QSO";
            Width = 340; SizeToContent = SizeToContent.Height;
            FontSize = 12;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowPlaces.Remember(this, "qso");   // posizione e dimensioni di prima
            var mono = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), Margin = new Thickness(12) };
            int row = 0;
            TextBox Add(string label, string value)
            {
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 8, 3) };
                var t = new TextBox { Text = value, FontFamily = mono, Margin = new Thickness(0, 2) };
                Grid.SetRow(l, row); Grid.SetRow(t, row); Grid.SetColumn(t, 1);
                g.Children.Add(l); g.Children.Add(t);
                row++;
                return t;
            }
            var call = Add(Lang.T("Nominativo", "Callsign", "Indicativo", "Indicatif", "Позывной", "Rufzeichen"), q.Call);
            var sent = Add(Lang.T("RST dato", "RST sent", "RST enviado", "RST envoyé", "RST передан", "RST gesendet"), q.RstSent);
            var rcvd = Add(Lang.T("RST ricevuto", "RST received", "RST recibido", "RST reçu", "RST принят", "RST empfangen"), q.RstRcvd);
            var name = Add(Lang.T("Nome", "Name", "Nombre", "Nom", "Имя", "Name"), q.Name);
            var comment = Add(Lang.T("Note", "Notes", "Notas", "Notes", "Заметки", "Notizen"), q.Comment);
            string qrg = (q.FrequencyHz / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
            string split = q.TxFrequencyHz > 0 && q.TxFrequencyHz != q.FrequencyHz ? $" (TX {(q.TxFrequencyHz / 1000.0).ToString("0.00", CultureInfo.InvariantCulture)})" : "";
            var info = new TextBlock
            {
                Text = Lang.T($"{qrg} kHz{split} {HfSunSdr.Logging.Adif.Band(q.TxFrequencyHz > 0 ? q.TxFrequencyHz : q.FrequencyHz)} {q.Mode} · inizio {q.StartUtc:HH:mm} UTC, fine {q.EndUtc:HH:mm} UTC", $"{qrg} kHz{split} {HfSunSdr.Logging.Adif.Band(q.TxFrequencyHz > 0 ? q.TxFrequencyHz : q.FrequencyHz)} {q.Mode} · start {q.StartUtc:HH:mm} UTC, end {q.EndUtc:HH:mm} UTC", $"{qrg} kHz{split} {HfSunSdr.Logging.Adif.Band(q.TxFrequencyHz > 0 ? q.TxFrequencyHz : q.FrequencyHz)} {q.Mode} · inicio {q.StartUtc:HH:mm} UTC, fin {q.EndUtc:HH:mm} UTC", $"{qrg} kHz{split} {HfSunSdr.Logging.Adif.Band(q.TxFrequencyHz > 0 ? q.TxFrequencyHz : q.FrequencyHz)} {q.Mode} · début {q.StartUtc:HH:mm} UTC, fin {q.EndUtc:HH:mm} UTC", $"{qrg} кГц{split} {HfSunSdr.Logging.Adif.Band(q.TxFrequencyHz > 0 ? q.TxFrequencyHz : q.FrequencyHz)} {q.Mode} · начало {q.StartUtc:HH:mm} UTC, конец {q.EndUtc:HH:mm} UTC", $"{qrg} kHz{split} {HfSunSdr.Logging.Adif.Band(q.TxFrequencyHz > 0 ? q.TxFrequencyHz : q.FrequencyHz)} {q.Mode} · Beginn {q.StartUtc:HH:mm} UTC, Ende {q.EndUtc:HH:mm} UTC"),
                Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 0, 12, 8)
            };
            var ok = new Button { Content = "Log", IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = Lang.T("Annulla", "Cancel", "Cancelar", "Annuler", "Отмена", "Abbrechen"), IsCancel = true };
            ok.Click += (_, _) =>
            {
                q.Call = (call.Text ?? "").Trim().ToUpperInvariant();
                q.RstSent = (sent.Text ?? "").Trim().ToUpperInvariant();
                q.RstRcvd = (rcvd.Text ?? "").Trim().ToUpperInvariant();
                q.Name = (name.Text ?? "").Trim();
                q.Comment = (comment.Text ?? "").Trim();
                if (q.Call.Length == 0) { call.Focus(); return; }
                Close(true);
            };
            cancel.Click += (_, _) => Close(false);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0, 12, 12) };
            buttons.Children.AddRange(new Control[] { ok, cancel });
            var root = new StackPanel();
            root.Children.AddRange(new Control[] { g, info, buttons });
            Content = root;
            Opened += (_, _) => { (call.Text?.Length > 0 ? rcvd : call).Focus(); };
        }
    }

    /// <summary>Impostazioni: collegamento TCI, decodificatore, skimmer, dati dell'operatore.</summary>
    /// <summary>
    /// Prima apertura: il proprio nominativo, il nome e la radio, con le parole più semplici possibili. Si può cambiare
    /// tutto dopo in ⚙.
    /// </summary>
    public sealed class FirstRunWindow : Window
    {
        private static HfSunSdr.Morse.CtyDat? _cty;
        /// <summary>Zone CQ e ITU del nominativo (cty.dat interno); null se il prefisso non si riconosce.</summary>
        public static (string cq, string itu, string country)? Zones(string call)
        {
            try
            {
                _cty ??= HfSunSdr.Morse.CtyDat.Load();
                var e = call.Trim().Length >= 3 ? _cty.Lookup(call.Trim().ToUpperInvariant()) : null;
                return e == null ? null : (e.CqZone.ToString("D2", CultureInfo.InvariantCulture), e.ItuZone.ToString("D2", CultureInfo.InvariantCulture), e.Name);
            }
            catch { return null; }
        }

        public FirstRunWindow(AppSettings s)
        {
            Title = Lang.T($"Benvenuto in {HfSunSdr.Brand.Name}", $"Welcome to {HfSunSdr.Brand.Name}", $"Bienvenido a {HfSunSdr.Brand.Name}", $"Bienvenue dans {HfSunSdr.Brand.Name}", $"Добро пожаловать в {HfSunSdr.Brand.Name}", $"Willkommen bei {HfSunSdr.Brand.Name}");
            Width = 500; SizeToContent = SizeToContent.Height;
            FontSize = 15;
            CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowPlaces.Remember(this, "firstrun");   // posizione e dimensioni di prima
            var p = new StackPanel { Margin = new Thickness(16), Spacing = 6 };
            p.Children.Add(new TextBlock { Text = Lang.T("Prima di cominciare, due cose:", "Before you start, two things:", "Antes de empezar, dos cosas:", "Avant de commencer, deux choses :", "Перед началом — две вещи:", "Bevor es losgeht, zwei Dinge:"), FontWeight = FontWeight.SemiBold });
            p.Children.Add(new TextBlock { Text = Lang.T("1. Il tuo nominativo (va nelle macro e nel log)", "1. Your callsign (used in the macros and the log)", "1. Tu indicativo (se usa en las macros y en el log)", "1. Votre indicatif (utilisé dans les macros et le log)", "1. Ваш позывной (для макросов и журнала)", "1. Dein Rufzeichen (für die Makros und das Log)") });
            var call = new TextBox { Text = s.MyCall, Watermark = Lang.T("per esempio IK0ABC", "for example IK0ABC", "por ejemplo EA4ABC", "par exemple F4ABC", "например UA3ABC", "zum Beispiel DL1ABC"), FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
            p.Children.Add(call);
            var zones = new TextBlock { Foreground = Brushes.Gray, FontSize = 14 };
            void ShowZones()
            {
                var z = Zones(call.Text ?? "");
                zones.Text = z is { } v ? Lang.T($"{v.country} · zona CQ {v.cq} · zona ITU {v.itu} (riconosciute dal nominativo)", $"{v.country} · CQ zone {v.cq} · ITU zone {v.itu} (from the callsign)", $"{v.country} · zona CQ {v.cq} · zona ITU {v.itu} (según el indicativo)", $"{v.country} · zone CQ {v.cq} · zone ITU {v.itu} (d'après l'indicatif)", $"{v.country} · зона CQ {v.cq} · зона ITU {v.itu} (по позывному)", $"{v.country} · CQ-Zone {v.cq} · ITU-Zone {v.itu} (aus dem Rufzeichen)") : "";
            }
            call.TextChanged += (_, _) => ShowZones();
            ShowZones();
            p.Children.Add(zones);
            p.Children.Add(new TextBlock { Text = Lang.T("2. La tua radio", "2. Your radio", "2. Tu radio", "2. Votre radio", "2. Ваш трансивер", "2. Dein Funkgerät") });
            var radio = new ComboBox { ItemsSource = AppSettings.RadioNames, SelectedIndex = s.RadioIndex, MinWidth = 300 };
            p.Children.Add(radio);
            var help = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, FontSize = 14 };
            p.Children.Add(help);
            var portRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            portRow.Children.Add(new TextBlock { Text = Lang.T("Porta TCI", "TCI port", "Puerto TCI", "Port TCI", "Порт TCI", "TCI-Port"), VerticalAlignment = VerticalAlignment.Center });
            var port = new NumericUpDown { Value = s.TciPort, Minimum = 1, Maximum = 65535, Increment = 1, FormatString = "0", Width = 130 };
            portRow.Children.Add(port);
            p.Children.Add(portRow);
            void Help()
            {
                bool flex = radio.SelectedIndex == 2, mb1 = radio.SelectedIndex == 1, icom = radio.SelectedIndex == 3;
                portRow.IsVisible = !flex && !icom;
                help.Text = icom
                    ? Lang.T($"Collega il cavo USB alla presa [USB 1] dell'IC-7610 (sull'IC-7760: presa [USB B] del controller): {HfSunSdr.Brand.Name} trova da solo la porta e prende tutto dalla radio. Per lo skimmer collega anche il cavo USB 3.0 alla presa [USB 2] (IC-7760: presa [USB] del deck RF) e installa il driver Icom «USB I/Q Package» della tua radio.", $"Connect the USB cable to the IC-7610 [USB 1] socket (on the IC-7760: the controller [USB B] socket): {HfSunSdr.Brand.Name} finds the port by itself and takes everything from the radio. For the skimmer also connect the USB 3.0 cable to the [USB 2] socket (IC-7760: the RF deck [USB] socket) and install the Icom \"USB I/Q Package\" driver for your radio.", $"Conecta el cable USB a la toma [USB 1] del IC-7610 (en el IC-7760: la toma [USB B] del controlador): {HfSunSdr.Brand.Name} encuentra el puerto por sí solo y lo toma todo de la radio. Para el skimmer conecta también el cable USB 3.0 a la toma [USB 2] (IC-7760: la toma [USB] del módulo RF) e instala el controlador Icom «USB I/Q Package» de tu radio.", $"Branchez le câble USB sur la prise [USB 1] de l'IC-7610 (sur l'IC-7760 : la prise [USB B] du contrôleur) : {HfSunSdr.Brand.Name} trouve le port tout seul et prend tout de la radio. Pour le skimmer branchez aussi le câble USB 3.0 sur la prise [USB 2] (IC-7760 : la prise [USB] du module RF) et installez le pilote Icom «USB I/Q Package» de votre radio.", $"Подключите USB-кабель к разъёму [USB 1] IC-7610 (на IC-7760 — к разъёму [USB B] контроллера): {HfSunSdr.Brand.Name} сам найдёт порт и всё возьмёт у трансивера. Для скиммера подключите также кабель USB 3.0 к разъёму [USB 2] (IC-7760 — к разъёму [USB] RF-блока) и установите драйвер Icom «USB I/Q Package» для вашего трансивера.", $"Verbinde das USB-Kabel mit der Buchse [USB 1] des IC-7610 (beim IC-7760: Buchse [USB B] des Controllers): {HfSunSdr.Brand.Name} findet den Port selbst und holt alles vom Funkgerät. Für den Skimmer verbinde auch das USB-3.0-Kabel mit der Buchse [USB 2] (IC-7760: Buchse [USB] des HF-Teils) und installiere den Icom-Treiber «USB I/Q Package» für dein Funkgerät.")
                    : mb1
                    ? Lang.T($"Come per la SunSDR: in ExpertSDR3 vai in Opzioni › TCI e metti la spunta su «Enable» (porta di solito 40001). In più {HfSunSdr.Brand.Name} manda la frequenza all'amplificatore (per esempio SPE Expert) come una radio Kenwood, sulla COM1 a 4800 baud: porta e velocità si cambiano in ⚙ › Connessione.", $"As for the SunSDR: in ExpertSDR3 go to Options › TCI and tick \"Enable\" (port usually 40001). In addition {HfSunSdr.Brand.Name} sends the frequency to the amplifier (for example SPE Expert) like a Kenwood radio, on COM1 at 4800 baud: port and speed can be changed in ⚙ › Connection.", $"Como con la SunSDR: en ExpertSDR3 ve a Opciones › TCI y marca «Enable» (puerto normalmente 40001). Además {HfSunSdr.Brand.Name} envía la frecuencia al amplificador (por ejemplo SPE Expert) como una radio Kenwood, por COM1 a 4800 baudios: puerto y velocidad se cambian en ⚙ › Conexión.", $"Comme pour la SunSDR : dans ExpertSDR3 allez dans Options › TCI et cochez «Enable» (port habituel 40001). En plus {HfSunSdr.Brand.Name} envoie la fréquence à l'amplificateur (par exemple SPE Expert) comme une radio Kenwood, sur COM1 à 4800 bauds : port et vitesse se changent dans ⚙ › Connexion.", $"Как для SunSDR: в ExpertSDR3 откройте Options › TCI и отметьте «Enable» (порт обычно 40001). Кроме того, {HfSunSdr.Brand.Name} передаёт частоту усилителю (например SPE Expert) как трансивер Kenwood, по COM1 на 4800 бод: порт и скорость меняются в ⚙ › Подключение.", $"Wie bei der SunSDR: in ExpertSDR3 unter Options › TCI «Enable» anhaken (Port meist 40001). Zusätzlich sendet {HfSunSdr.Brand.Name} die Frequenz wie ein Kenwood-Funkgerät an die Endstufe (zum Beispiel SPE Expert), über COM1 mit 4800 Baud: Port und Geschwindigkeit lassen sich in ⚙ › Verbindung ändern.")
                    : flex
                    ? Lang.T($"Accendi il Flex e apri SmartSDR: {HfSunSdr.Brand.Name} trova la radio da solo in rete. Su Windows, se te lo chiede, consenti {HfSunSdr.Brand.Name} nel firewall per le reti private e pubbliche.", $"Switch on the Flex and open SmartSDR: {HfSunSdr.Brand.Name} finds the radio on the network by itself. On Windows, if asked, allow {HfSunSdr.Brand.Name} through the firewall for private and public networks.", $"Enciende la Flex y abre SmartSDR: {HfSunSdr.Brand.Name} encuentra la radio en la red por sí solo. En Windows, si se te pide, permite {HfSunSdr.Brand.Name} en el cortafuegos para redes privadas y públicas.", $"Allumez la Flex et ouvrez SmartSDR : {HfSunSdr.Brand.Name} trouve la radio sur le réseau tout seul. Sous Windows, si on vous le demande, autorisez {HfSunSdr.Brand.Name} dans le pare-feu pour les réseaux privés et publics.", $"Включите Flex и откройте SmartSDR: {HfSunSdr.Brand.Name} сам найдёт трансивер в сети. В Windows, если спросят, разрешите {HfSunSdr.Brand.Name} в брандмауэре для частных и общественных сетей.", $"Schalte den Flex ein und öffne SmartSDR: {HfSunSdr.Brand.Name} findet das Funkgerät im Netzwerk selbst. Unter Windows erlaube {HfSunSdr.Brand.Name}, falls gefragt, in der Firewall für private und öffentliche Netzwerke.")
                    : Lang.T("In ExpertSDR3 vai in Opzioni › TCI e metti la spunta su «Enable». La porta di solito è 40001: deve essere la stessa qui sotto.", "In ExpertSDR3 go to Options › TCI and tick \"Enable\". The port is usually 40001: it must be the same as below.", "En ExpertSDR3 ve a Opciones › TCI y marca «Enable». El puerto normalmente es 40001: debe ser el mismo que aquí abajo.", "Dans ExpertSDR3 allez dans Options › TCI et cochez «Enable». Le port est d'habitude 40001 : il doit être le même que ci-dessous.", "В ExpertSDR3 откройте Options › TCI и отметьте «Enable». Порт обычно 40001: он должен совпадать с указанным ниже.", "In ExpertSDR3 unter Options › TCI «Enable» anhaken. Der Port ist meist 40001: er muss derselbe sein wie unten.");
            }
            radio.SelectionChanged += (_, _) => Help();
            Help();
            var err = new TextBlock { Foreground = Brushes.OrangeRed, IsVisible = false, Text = Lang.T("Scrivi il tuo nominativo", "Enter your callsign", "Introduce tu indicativo", "Saisissez votre indicatif", "Введите свой позывной", "Gib dein Rufzeichen ein") };
            p.Children.Add(err);
            var ok = new Button { Content = Lang.T("Comincia", "Start", "Empezar", "Commencer", "Начать", "Los geht's"), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(14, 4), Margin = new Thickness(0, 6, 0, 0) };
            ok.Click += (_, _) =>
            {
                string c = (call.Text ?? "").Trim().ToUpperInvariant();
                if (c.Length < 3) { err.IsVisible = true; call.Focus(); return; }
                s.MyCall = c;
                if (Zones(c) is { } z) { s.CqZone = z.cq; s.ItuZone = z.itu; }
                s.Radio = AppSettings.RadioKeys[Math.Max(0, radio.SelectedIndex)];
                if (s.IsMb1) s.CatEnabled = true;
                s.TciPort = (int)(port.Value ?? 40001);
                s.FirstRunDone = true;
                Close(true);
            };
            p.Children.Add(ok);
            p.Children.Add(new TextBlock { Text = Lang.T("Tutto si può cambiare dopo con il tasto ⚙.", "You can change everything later with the ⚙ button.", "Puedes cambiarlo todo más tarde con el botón ⚙.", "Vous pourrez tout changer plus tard avec le bouton ⚙.", "Всё можно изменить позже кнопкой ⚙.", "Alles lässt sich später mit der Taste ⚙ ändern."), Foreground = Brushes.Gray, FontSize = 13 });
            Content = p;
            Opened += (_, _) => call.Focus();
        }
    }

    /// <summary>Hunt DX: il nominativo del DX da cercare (vuoto = nessuno).</summary>
    public sealed class HuntWindow : Window
    {
        public string Call { get; private set; } = "";

        public HuntWindow(string current)
        {
            Title = "DX Alert";
            Width = 340; SizeToContent = SizeToContent.Height;
            CanResize = false;
            FontSize = 14;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            WindowPlaces.Remember(this, "hunt");   // posizione e dimensioni di prima
            var p = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
            p.Children.Add(new TextBlock { Text = Lang.T("Nominativo del DX da cercare", "Callsign of the DX to hunt", "Indicativo del DX a cazar", "Indicatif du DX à chasser", "Позывной DX для охоты", "Rufzeichen des gesuchten DX"), FontWeight = FontWeight.SemiBold });
            var box = new TextBox { Text = current, FontFamily = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace"), FontSize = 16 };
            p.Children.Add(box);
            p.Children.Add(new TextBlock { Text = Lang.T("Quando lo skimmer lo decodifica, in qualunque punto del panorama, il tasto DX Alert lampeggia. Vuoto: nessun DX.", "When the skimmer decodes it anywhere in the panorama, the DX Alert button blinks. Empty: no DX.", "Cuando el skimmer lo decodifica en cualquier punto del panorama, el botón DX Alert parpadea. Vacío: ningún DX.", "Quand le skimmer le décode n'importe où dans le panorama, le bouton DX Alert clignote. Vide : aucun DX.", "Когда скиммер декодирует его в любом месте панорамы, кнопка DX Alert мигает. Пусто: без DX.", "Wenn der Skimmer es irgendwo im Panorama dekodiert, blinkt die Taste DX Alert. Leer: kein DX."), Foreground = Brushes.Gray, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            var ok = new Button { Content = "OK", IsDefault = true, Padding = new Thickness(14, 4) };
            var cancel = new Button { Content = Lang.T("Annulla", "Cancel", "Cancelar", "Annuler", "Отмена", "Abbrechen"), IsCancel = true, Padding = new Thickness(14, 4) };
            ok.Click += (_, _) => { Call = (box.Text ?? "").Trim().ToUpperInvariant(); Close(true); };
            cancel.Click += (_, _) => Close(false);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
            row.Children.Add(ok); row.Children.Add(cancel);
            p.Children.Add(row);
            Content = p;
            Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        }
    }

    /// <summary>
    /// CWKey è già aperto su questo PC: si sceglie (o si crea) una sessione per aprirne un'altra copia,
    /// con le sue impostazioni, la sua porta spot e il suo registro.
    /// </summary>
    public sealed class SessionWindow : Window
    {
        public event Action<string>? Chosen;

        public SessionWindow()
        {
            Title = Lang.T("CWKey è già aperto", "CWKey is already open", "CWKey ya está abierto", "CWKey est déjà ouvert", "CWKey уже открыт", "CWKey ist schon geöffnet");
            Width = 460; SizeToContent = SizeToContent.Height;
            CanResize = false;
            FontSize = 13;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            WindowPlaces.Remember(this, "session");   // posizione e dimensioni di prima
            Topmost = true;   // la copia già aperta di solito è «sempre in primo piano»: questa finestra deve stare sopra
            var p = new StackPanel { Margin = new Thickness(18), Spacing = 10 };
            p.Children.Add(new TextBlock { Text = Lang.T("Aprire un'altra copia di CWKey?", "Open another copy of CWKey?", "¿Abrir otra copia de CWKey?", "Ouvrir une autre copie de CWKey ?", "Открыть ещё одну копию CWKey?", "Eine weitere Kopie von CWKey öffnen?"), FontSize = 16, FontWeight = FontWeight.Bold });
            p.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Text = Lang.T("CWKey è già aperto su questo PC. Per aprirne un'altra copia (per esempio un secondo skimmer su un'altra radio o un altro ricevitore) scegli una sessione: ogni sessione ha le sue impostazioni, la sua porta spot e il suo registro.",
                    "CWKey is already open on this PC. To open another copy (for example a second skimmer on another radio or receiver) choose a session: each session has its own settings, spot port and log.",
                    "CWKey ya está abierto en este PC. Para abrir otra copia (por ejemplo un segundo skimmer en otra radio u otro receptor) elige una sesión: cada sesión tiene sus propios ajustes, su puerto de spots y su registro.",
                    "CWKey est déjà ouvert sur ce PC. Pour en ouvrir une autre copie (par exemple un second skimmer sur une autre radio ou un autre récepteur), choisissez une session : chaque session a ses propres réglages, son port de spots et son journal.",
                    "CWKey уже открыт на этом ПК. Чтобы открыть ещё одну копию (например, второй скиммер на другом трансивере или приёмнике), выберите сеанс: у каждого сеанса свои настройки, свой порт спотов и свой журнал.",
                    "CWKey ist auf diesem PC schon geöffnet. Um eine weitere Kopie zu öffnen (zum Beispiel einen zweiten Skimmer an einem anderen Funkgerät oder Empfänger), wähle eine Sitzung: jede Sitzung hat ihre eigenen Einstellungen, ihren Spot-Port und ihr Protokoll."),
            });
            var names = Settings.AppSettings.Sessions();
            var list = new ListBox { MaxHeight = 160 };
            foreach (var n in names)
            {
                bool busy = Instances.InUse(n);
                list.Items.Add(new ListBoxItem { Content = busy ? n + Lang.T("  (già aperta)", "  (already open)", "  (ya abierta)", "  (déjà ouverte)", "  (уже открыт)", "  (schon geöffnet)") : n, Tag = n, IsEnabled = !busy });
            }
            if (names.Length > 0)
            {
                p.Children.Add(new TextBlock { Text = Lang.T("Sessioni", "Sessions", "Sesiones", "Sessions", "Сеансы", "Sitzungen"), FontWeight = FontWeight.SemiBold });
                p.Children.Add(list);
            }
            var newRow = new DockPanel();
            var lbl = new TextBlock { Text = Lang.T("Nuova sessione:", "New session:", "Nueva sesión:", "Nouvelle session :", "Новый сеанс:", "Neue Sitzung:"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(lbl, Dock.Left);
            int k = 2; while (System.Linq.Enumerable.Contains(names, $"Skimmer{k}", StringComparer.OrdinalIgnoreCase)) k++;
            var name = new TextBox { Text = names.Length == 0 ? "Skimmer2" : "", Watermark = $"Skimmer{k}", MaxLength = 24 };
            newRow.Children.Add(lbl);
            newRow.Children.Add(name);
            p.Children.Add(newRow);
            p.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Gray, FontSize = 12,
                Text = Lang.T("Una sessione nuova parte dalle impostazioni di adesso (nominativo, macro, colori) con la porta spot successiva libera (7301, 7302…). Poi in ⚙ scegli la radio, il ricevitore o la slice.",
                    "A new session starts from the current settings (callsign, macros, colours) with the next free spot port (7301, 7302…). Then choose the radio, receiver or slice in ⚙.",
                    "Una sesión nueva parte de los ajustes actuales (indicativo, macros, colores) con el siguiente puerto de spots libre (7301, 7302…). Luego elige en ⚙ la radio, el receptor o la slice.",
                    "Une nouvelle session part des réglages actuels (indicatif, macros, couleurs) avec le port de spots libre suivant (7301, 7302…). Choisissez ensuite dans ⚙ la radio, le récepteur ou la slice.",
                    "Новый сеанс начинается с текущих настроек (позывной, макросы, цвета) и следующего свободного порта спотов (7301, 7302…). Затем выберите в ⚙ трансивер, приёмник или slice.",
                    "Eine neue Sitzung beginnt mit den jetzigen Einstellungen (Rufzeichen, Makros, Farben) und dem nächsten freien Spot-Port (7301, 7302…). Dann in ⚙ Funkgerät, Empfänger oder Slice wählen.") });
            var err = new TextBlock { Foreground = Brushes.OrangeRed, IsVisible = false, TextWrapping = TextWrapping.Wrap };
            p.Children.Add(err);
            var open = new Button { Content = Lang.T("Apri", "Open", "Abrir", "Ouvrir", "Открыть", "Öffnen"), IsDefault = true, Padding = new Thickness(18, 4) };
            var cancel = new Button { Content = Lang.T("Annulla", "Cancel", "Cancelar", "Annuler", "Отмена", "Abbrechen"), IsCancel = true, Padding = new Thickness(14, 4), Margin = new Thickness(0, 0, 8, 0) };
            list.SelectionChanged += (_, _) => { if (list.SelectedItem != null) name.Text = ""; };
            name.TextChanged += (_, _) => { if (!string.IsNullOrWhiteSpace(name.Text)) list.SelectedItem = null; };
            open.Click += (_, _) =>
            {
                string pick = list.SelectedItem is ListBoxItem li && li.Tag is string t ? t : Settings.AppSettings.SafeSession(string.IsNullOrWhiteSpace(name.Text) ? name.Watermark : name.Text);
                if (pick.Length == 0) return;
                if (!Instances.TryTake(pick))
                {
                    err.Text = Lang.T($"La sessione «{pick}» è già aperta: scegline un'altra.", $"Session \"{pick}\" is already open: choose another one.", $"La sesión «{pick}» ya está abierta: elige otra.", $"La session «{pick}» est déjà ouverte : choisissez-en une autre.", $"Сеанс «{pick}» уже открыт: выберите другой.", $"Die Sitzung «{pick}» ist schon geöffnet: wähle eine andere.");
                    err.IsVisible = true;
                    return;
                }
                Chosen?.Invoke(pick);
            };
            cancel.Click += (_, _) => Close();
            var bottom = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            bottom.Children.Add(cancel);
            bottom.Children.Add(open);
            p.Children.Add(bottom);
            Content = p;
        }
    }

    public sealed class SettingsWindow : Window
    {
        /// <summary>Colori proposti in ⚙ (testo e spot).</summary>
        private static readonly (string name, uint argb)[] BackPalette =
        {
            (Lang.T("Nero", "Black", "Negro", "Noir", "Чёрный", "Schwarz"), 0xFF000000), (Lang.T("Grigio antracite", "Charcoal", "Carbón", "Anthracite", "Угольный", "Anthrazit"), 0xFF0A0E14), (Lang.T("Grigio scuro", "Dark grey", "Gris oscuro", "Gris foncé", "Тёмно-серый", "Dunkelgrau"), 0xFF1E2126),
            (Lang.T("Grigio ardesia", "Slate grey", "Gris pizarra", "Gris ardoise", "Сине-серый", "Schiefergrau"), 0xFF2B3138), (Lang.T("Grigio medio", "Medium grey", "Gris medio", "Gris moyen", "Серый средний", "Mittelgrau"), 0xFF3A3F46),
            (Lang.T("Blu notte", "Midnight blue", "Azul medianoche", "Bleu nuit", "Полуночно-синий", "Mitternachtsblau"), 0xFF0A1428), (Lang.T("Blu scuro", "Dark blue", "Azul oscuro", "Bleu foncé", "Тёмно-синий", "Dunkelblau"), 0xFF0E2244), (Lang.T("Blu marino", "Navy blue", "Azul marino", "Bleu marine", "Морской синий", "Marineblau"), 0xFF14305A),
            (Lang.T("Petrolio", "Teal", "Verde azulado", "Bleu sarcelle", "Сине-зелёный", "Petrol"), 0xFF0A2A30), (Lang.T("Verde scuro", "Dark green", "Verde oscuro", "Vert foncé", "Тёмно-зелёный", "Dunkelgrün"), 0xFF0A1E14), (Lang.T("Verde bosco", "Forest green", "Verde bosque", "Vert forêt", "Лесной зелёный", "Waldgrün"), 0xFF143820),
            (Lang.T("Viola scuro", "Dark purple", "Morado oscuro", "Violet foncé", "Тёмно-фиолетовый", "Dunkelviolett"), 0xFF1E1030), (Lang.T("Bordeaux scuro", "Dark burgundy", "Burdeos oscuro", "Bordeaux foncé", "Тёмно-бордовый", "Dunkles Bordeaux"), 0xFF22090E), (Lang.T("Marrone scuro", "Dark brown", "Marrón oscuro", "Brun foncé", "Тёмно-коричневый", "Dunkelbraun"), 0xFF2A1A0E),
        };
        private static readonly (string name, uint argb)[] Palette =
        {
            (Lang.T("Bianco", "White", "Blanco", "Blanc", "Белый", "Weiß"), 0xFFFFFFFF), (Lang.T("Grigio chiaro", "Light grey", "Gris claro", "Gris clair", "Светло-серый", "Hellgrau"), 0xFFC8C8C8), (Lang.T("Grigio", "Grey", "Gris", "Gris", "Серый", "Grau"), 0xFF8A929A),
            (Lang.T("Verde", "Green", "Verde", "Vert", "Зелёный", "Grün"), 0xFF22A447), (Lang.T("Verde chiaro", "Light green", "Verde claro", "Vert clair", "Светло-зелёный", "Hellgrün"), 0xFF7CFC00),
            (Lang.T("Giallo", "Yellow", "Amarillo", "Jaune", "Жёлтый", "Gelb"), 0xFFFFE135), (Lang.T("Oro", "Gold", "Oro", "Or", "Золотой", "Gold"), 0xFFFFD700),
            (Lang.T("Arancione", "Orange", "Naranja", "Orange", "Оранжевый", "Orange"), 0xFFFFAA28), (Lang.T("Rosso", "Red", "Rojo", "Rouge", "Красный", "Rot"), 0xFFFF4040),
            (Lang.T("Rosa", "Pink", "Rosa", "Rose", "Розовый", "Rosa"), 0xFFFF77C8), (Lang.T("Viola", "Purple", "Morado", "Violet", "Фиолетовый", "Violett"), 0xFFB070FF),
            (Lang.T("Blu", "Blue", "Azul", "Bleu", "Синий", "Blau"), 0xFF3C8CFF), (Lang.T("Azzurro", "Light blue", "Azul claro", "Bleu clair", "Голубой", "Hellblau"), 0xFF87CEFA),
            (Lang.T("Ciano", "Cyan", "Cian", "Cyan", "Бирюзовый", "Cyan"), 0xFF00E5FF), (Lang.T("Ambra", "Amber", "Ámbar", "Ambre", "Янтарный", "Bernstein"), 0xFFFFBF00),
        };

        /// <summary>Chiamata quando si sceglie un colore: la finestra principale lo mostra subito (Annulla torna indietro).</summary>
        public Action? LivePreview { get; set; }

        /// <summary>Finestra da aprire dopo la chiusura ("firstrun", "support" o vuoto).</summary>
        public string ShowAfter { get; private set; } = "";

        /// <summary>Le dimensioni sono quelle salvate l'ultima volta: la finestra non cresce più da sola.</summary>
        private readonly bool _placed;

        public SettingsWindow(AppSettings s)
        {
            Title = Lang.T("Impostazioni", "Settings", "Configuración", "Paramètres", "Настройки", "Einstellungen");
            Width = 900; Height = 620;
            FontSize = 14;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _placed = WindowPlaces.Remember(this, "settings");   // posizione e dimensioni di prima
            // schede: ogni gruppo di impostazioni ha la sua (Stazione, Connessione, Visualizzazione, Decodifica, Skimmer e spot, Log e aggiornamenti)
            var tabs = new TabControl { Margin = new Thickness(6, 4, 6, 0) };
            var grids = new Dictionary<string, (Grid grid, int row)>();
            foreach (var (key, title) in new[]
            {
                ("station", Lang.T("Stazione", "Station", "Estación", "Station", "Станция", "Station")), ("radio", Lang.T("Connessione", "Connection", "Conexión", "Connexion", "Подключение", "Verbindung")), ("look", Lang.T("Visualizzazione", "Display", "Visualización", "Affichage", "Вид", "Anzeige")),
                ("decode", Lang.T("Decodifica", "Decoding", "Decodificación", "Décodage", "Декодирование", "Dekodierung")), ("skim", Lang.T("Skimmer e spot", "Skimmer & spots", "Skimmer y spots", "Skimmer et spots", "Скиммер и споты", "Skimmer und Spots")), ("contest", "Contest"), ("log", Lang.T("Log e aggiornamenti", "Log & updates", "Log y actualizaciones", "Log et mises à jour", "Журнал и обновления", "Log und Updates")),
            })
            {
                var gr = new Grid { ColumnDefinitions = new ColumnDefinitions("220,*"), Margin = new Thickness(8, 8, 12, 8) };
                grids[key] = (gr, 0);
                tabs.Items.Add(new TabItem { Header = new TextBlock { Text = title, FontSize = 14 }, Content = new ScrollViewer { Content = gr, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled } });
            }
            var g = grids["station"].grid;
            int row = 0;
            string curTab = "station";
            // da qui in poi Add e Head scrivono nella scheda scelta
            void Tab(string key)
            {
                grids[curTab] = (g, row);
                curTab = key;
                (g, row) = grids[key];
            }
            var labels = new System.Collections.Generic.Dictionary<Control, TextBlock>();
            T Add<T>(string label, T c) where T : Control
            {
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var l = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 3, 8, 3) };
                Grid.SetRow(l, row); Grid.SetRow(c, row); Grid.SetColumn(c, 1);
                c.Margin = new Thickness(0, 2);
                g.Children.Add(l); g.Children.Add(c);
                labels[c] = l;
                row++;
                return c;
            }
            TextBlock Head(string text)
            {
                g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var h = new TextBlock { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, row == 0 ? 0 : 10, 0, 2), Foreground = Brushes.LightSkyBlue };
                Grid.SetRow(h, row); Grid.SetColumnSpan(h, 2);
                g.Children.Add(h);
                row++;
                return h;
            }
            // righe che si vedono solo per un tipo di radio (con la loro etichetta)
            void SetRowVisible(Control c, bool v)
            {
                c.IsVisible = v;
                if (labels.TryGetValue(c, out var l)) l.IsVisible = v;
            }
            NumericUpDown Num(double v, double min, double max, double inc, string fmt = "0") =>
                new() { Value = (decimal)v, Minimum = (decimal)min, Maximum = (decimal)max, Increment = (decimal)inc, FormatString = fmt };

            Head("Lingua / Language / Idioma");
            var lang = Add("Lingua / Language / Idioma", new ComboBox { ItemsSource = new[] { "Automatica / Automatic / Automático", "Italiano", "English", "Español", "Français", "Русский", "Deutsch" }, SelectedIndex = s.Language switch { "it" => 1, "en" => 2, "es" => 3, "fr" => 4, "ru" => 5, "de" => 6, _ => 0 } });
            ToolTip.SetTip(lang, Lang.T($"La nuova lingua vale dal prossimo avvio di {HfSunSdr.Brand.Name}", $"The new language applies from the next start of {HfSunSdr.Brand.Name}", $"El nuevo idioma se aplica desde el próximo inicio de {HfSunSdr.Brand.Name}", $"La nouvelle langue s'applique au prochain démarrage de {HfSunSdr.Brand.Name}", $"Новый язык будет применён при следующем запуске {HfSunSdr.Brand.Name}", $"Die neue Sprache gilt ab dem nächsten Start von {HfSunSdr.Brand.Name}"));

            Tab("radio");
            Head(Lang.T("Radio", "Radio", "Radio", "Radio", "Трансивер", "Funkgerät"));
            var radio = Add(Lang.T("Tipo di radio", "Radio type", "Tipo de radio", "Type de radio", "Тип трансивера", "Funkgerätetyp"), new ComboBox { ItemsSource = AppSettings.RadioNames, SelectedIndex = s.RadioIndex });
            ToolTip.SetTip(radio, Lang.T("SunSDR2 DX/PRO/QRP con ExpertSDR3 (collegamento TCI); MB1: come la SunSDR più la porta CAT Kenwood per l'amplificatore; oppure FLEX-6400/6500/6600/6700, FLEX-8400/8600 e Aurora con SmartSDR v3 o v4 (API in rete)", "SunSDR2 DX/PRO/QRP with ExpertSDR3 (TCI link); MB1: like the SunSDR plus the Kenwood CAT port for the amplifier; or FLEX-6400/6500/6600/6700, FLEX-8400/8600 and Aurora with SmartSDR v3 or v4 (network API)", "SunSDR2 DX/PRO/QRP con ExpertSDR3 (enlace TCI); MB1: como la SunSDR más el puerto CAT Kenwood para el amplificador; o FLEX-6400/6500/6600/6700, FLEX-8400/8600 y Aurora con SmartSDR v3 o v4 (API de red)", "SunSDR2 DX/PRO/QRP avec ExpertSDR3 (liaison TCI) ; MB1 : comme la SunSDR plus le port CAT Kenwood pour l'amplificateur ; ou FLEX-6400/6500/6600/6700, FLEX-8400/8600 et Aurora avec SmartSDR v3 ou v4 (API réseau)", "SunSDR2 DX/PRO/QRP с ExpertSDR3 (связь TCI); MB1: как SunSDR плюс CAT-порт Kenwood для усилителя; или FLEX-6400/6500/6600/6700, FLEX-8400/8600 и Aurora со SmartSDR v3 или v4 (сетевой API)", "SunSDR2 DX/PRO/QRP mit ExpertSDR3 (TCI-Verbindung); MB1: wie die SunSDR plus Kenwood-CAT-Port für die Endstufe; oder FLEX-6400/6500/6600/6700, FLEX-8400/8600 und Aurora mit SmartSDR v3 oder v4 (Netzwerk-API)"));

            var tciHead = Head(Lang.T("Collegamento TCI (ExpertSDR3 › Opzioni › TCI)", "TCI connection (ExpertSDR3 › Options › TCI)", "Conexión TCI (ExpertSDR3 › Opciones › TCI)", "Connexion TCI (ExpertSDR3 › Options › TCI)", "Подключение TCI (ExpertSDR3 › Options › TCI)", "TCI-Verbindung (ExpertSDR3 › Options › TCI)"));
            var host = Add(Lang.T("Indirizzo", "Address", "Dirección", "Adresse", "Адрес", "Adresse"), new TextBox { Text = s.TciHost });
            var port = Add(Lang.T("Porta", "Port", "Puerto", "Port", "Порт", "Port"), Num(s.TciPort, 1, 65535, 1));
            var rx = Add(Lang.T("Ricevitore (TRX)", "Receiver (TRX)", "Receptor (TRX)", "Récepteur (TRX)", "Приёмник (TRX)", "Empfänger (TRX)"), Num(s.Receiver + 1, 1, 4, 1));   // come ExpertSDR: TRX 1 e 2 (in TCI sono 0 e 1)

            var flexHead = Head(Lang.T("Collegamento SmartSDR (FlexRadio)", "SmartSDR connection (FlexRadio)", "Conexión SmartSDR (FlexRadio)", "Connexion SmartSDR (FlexRadio)", "Подключение SmartSDR (FlexRadio)", "SmartSDR-Verbindung (FlexRadio)"));
            var flexHost = Add(Lang.T("Indirizzo della radio", "Radio address", "Dirección de la radio", "Adresse de la radio", "Адрес трансивера", "Adresse des Funkgeräts"), new TextBox { Text = s.FlexHost, Watermark = Lang.T("vuoto = la trovo in rete", "empty = find it on the network", "vacío = buscarla en la red", "vide = la chercher sur le réseau", "пусто = найти в сети", "leer = im Netzwerk suchen") });
            ToolTip.SetTip(flexHost, Lang.T($"Indirizzo IP del FlexRadio (lo vedi in SmartSDR nella finestra di scelta della radio). Vuoto: {HfSunSdr.Brand.Name} cerca la radio sulla rete locale", $"IP address of the FlexRadio (shown in SmartSDR's radio chooser). Empty: {HfSunSdr.Brand.Name} looks for the radio on the local network", $"Dirección IP de la FlexRadio (se ve en el selector de radio de SmartSDR). Vacío: {HfSunSdr.Brand.Name} busca la radio en la red local", $"Adresse IP de la FlexRadio (visible dans le sélecteur de radio de SmartSDR). Vide : {HfSunSdr.Brand.Name} cherche la radio sur le réseau local", $"IP-адрес FlexRadio (виден в окне выбора радио SmartSDR). Пусто: {HfSunSdr.Brand.Name} ищет трансивер в локальной сети", $"IP-Adresse des FlexRadio (in der Funkgeräteauswahl von SmartSDR zu sehen). Leer: {HfSunSdr.Brand.Name} sucht das Funkgerät im lokalen Netzwerk"));
            var flexPort = Add(Lang.T("Porta", "Port", "Puerto", "Port", "Порт", "Port"), Num(s.FlexPort, 1, 65535, 1));
            var sliceNames = new[] { Lang.T("Automatica (slice TX)", "Automatic (TX slice)", "Automática (slice TX)", "Automatique (slice TX)", "Автоматически (slice TX)", "Automatisch (TX-Slice)"), "A", "B", "C", "D", "E", "F", "G", "H" };
            var slice = Add("Slice", new ComboBox { ItemsSource = sliceNames, SelectedIndex = Math.Clamp(s.FlexSlice, 0, 8) });
            ToolTip.SetTip(slice, Lang.T($"La slice che {HfSunSdr.Brand.Name} ascolta e accorda. Automatica: quella con la trasmissione (TX) in SmartSDR", $"The slice {HfSunSdr.Brand.Name} listens to and tunes. Automatic: the one with transmit (TX) in SmartSDR", $"La slice que {HfSunSdr.Brand.Name} escucha y sintoniza. Automática: la que tiene la transmisión (TX) en SmartSDR", $"La slice que {HfSunSdr.Brand.Name} écoute et accorde. Automatique : celle qui a l'émission (TX) dans SmartSDR", $"Slice, который {HfSunSdr.Brand.Name} слушает и перестраивает. Автоматически: тот, что с передачей (TX) в SmartSDR", $"Der Slice, den {HfSunSdr.Brand.Name} hört und abstimmt. Automatisch: der mit Senden (TX) in SmartSDR"));
            var dax = Add(Lang.T("Canale DAX", "DAX channel", "Canal DAX", "Canal DAX", "Канал DAX", "DAX-Kanal"), Num(Math.Clamp(s.DaxChannel, 1, 8), 1, 8, 1));
            ToolTip.SetTip(dax, Lang.T("Canale DAX per l'audio del decodificatore, se la slice non ne ha già uno (l'audio arriva in rete, non serve il programma DAX). Lo skimmer usa il DAX IQ con lo stesso numero (1–4)", "DAX channel for the decoder audio, if the slice has none yet (the audio comes over the network, the DAX program is not needed). The skimmer uses DAX IQ with the same number (1–4)", "Canal DAX para el audio del decodificador, si la slice aún no tiene uno (el audio llega por la red, no hace falta el programa DAX). El skimmer usa DAX IQ con el mismo número (1–4)", "Canal DAX pour l'audio du décodeur, si la slice n'en a pas encore (l'audio arrive par le réseau, le programme DAX n'est pas nécessaire). Le skimmer utilise DAX IQ avec le même numéro (1–4)", "Канал DAX для звука декодера, если у slice его ещё нет (звук идёт по сети, программа DAX не нужна). Скиммер использует DAX IQ с тем же номером (1–4)", "DAX-Kanal für das Decoder-Audio, falls der Slice noch keinen hat (das Audio kommt übers Netzwerk, das DAX-Programm ist nicht nötig). Der Skimmer nutzt DAX IQ mit derselben Nummer (1–4)"));

            // Icom IC-7610: tutto dalla radio, si sceglie solo la porta USB (Automatica = la trova da sola)
            var icomHead = Head(Lang.T("Collegamento Icom IC-7610 / IC-7760 (USB)", "Icom IC-7610 / IC-7760 connection (USB)", "Conexión Icom IC-7610 / IC-7760 (USB)", "Connexion Icom IC-7610 / IC-7760 (USB)", "Подключение Icom IC-7610 / IC-7760 (USB)", "Icom IC-7610 / IC-7760 Verbindung (USB)"));
            var icomPorts = new System.Collections.Generic.List<string> { Lang.T("Automatica (la trovo io)", "Automatic (I find it)", "Automático (lo busco yo)", "Automatique (je le trouve)", "Автоматически (найду сам)", "Automatisch (ich suche ihn)") };
            foreach (var pn in CatSerial.Ports()) if (!System.Linq.Enumerable.Contains(icomPorts, pn, StringComparer.OrdinalIgnoreCase)) icomPorts.Add(pn);
            if (!string.IsNullOrWhiteSpace(s.IcomPort) && !System.Linq.Enumerable.Contains(icomPorts, s.IcomPort, StringComparer.OrdinalIgnoreCase)) icomPorts.Add(s.IcomPort);
            var icomPort = Add(Lang.T("Porta USB", "USB port", "Puerto USB", "Port USB", "USB-порт", "USB-Port"), new ComboBox { ItemsSource = icomPorts, SelectedIndex = string.IsNullOrWhiteSpace(s.IcomPort) ? 0 : Math.Max(0, icomPorts.FindIndex(x => string.Equals(x, s.IcomPort, StringComparison.OrdinalIgnoreCase))) });
            ToolTip.SetTip(icomPort, Lang.T("La porta COM del cavo USB della radio. Automatica: CWKey prova le porte e usa quella dove risponde la radio (indirizzo e velocità li prende dalla radio)", "The COM port of the radio's USB cable. Automatic: CWKey tries the ports and uses the one where the radio answers (address and speed are taken from the radio)", "El puerto COM del cable USB de la radio. Automático: CWKey prueba los puertos y usa aquel en el que responde la radio (dirección y velocidad se toman de la radio)", "Le port COM du câble USB de la radio. Automatique : CWKey essaie les ports et utilise celui où la radio répond (adresse et vitesse sont prises de la radio)", "COM-порт USB-кабеля трансивера. Автоматически: CWKey перебирает порты и использует тот, где отвечает трансивер (адрес и скорость берутся у трансивера)", "Der COM-Port des USB-Kabels des Funkgeräts. Automatisch: CWKey probiert die Ports und nimmt den, an dem das Funkgerät antwortet (Adresse und Geschwindigkeit kommen vom Funkgerät)"));
            var icomNote = new TextBlock
            {
                Text = Lang.T("Cavo USB normale sulla presa [USB 1] (IC-7760: [USB B] del controller): frequenza, modo e macro CW.\nPer lo skimmer: cavo USB 3.0 sulla presa [USB 2] (IC-7760: [USB] del deck RF) e driver Icom «USB I/Q Package».",
                              "Normal USB cable on the [USB 1] socket (IC-7760: controller [USB B]): frequency, mode and CW macros.\nFor the skimmer: USB 3.0 cable on the [USB 2] socket (IC-7760: RF deck [USB]) and the Icom \"USB I/Q Package\" driver.", "Cable USB normal en la toma [USB 1] (IC-7760: [USB B] del controlador): frecuencia, modo y macros CW.\nPara el skimmer: cable USB 3.0 en la toma [USB 2] (IC-7760: [USB] del módulo RF) y controlador Icom «USB I/Q Package».", "Câble USB normal sur la prise [USB 1] (IC-7760 : [USB B] du contrôleur) : fréquence, mode et macros CW.\nPour le skimmer : câble USB 3.0 sur la prise [USB 2] (IC-7760 : [USB] du module RF) et pilote Icom «USB I/Q Package».", "Обычный USB-кабель в разъём [USB 1] (IC-7760: [USB B] контроллера): частота, вид излучения и CW-макросы.\nДля скиммера: кабель USB 3.0 в разъём [USB 2] (IC-7760: [USB] RF-блока) и драйвер Icom «USB I/Q Package».", "Normales USB-Kabel an Buchse [USB 1] (IC-7760: [USB B] des Controllers): Frequenz, Betriebsart und CW-Makros.\nFür den Skimmer: USB-3.0-Kabel an Buchse [USB 2] (IC-7760: [USB] des HF-Teils) und Icom-Treiber «USB I/Q Package»."),
                Foreground = Brushes.Gray, FontSize = 12, TextWrapping = TextWrapping.Wrap,
            };
            Add("", icomNote);

            var yHead = Head(Lang.T("Collegamento Yaesu FTDX10 (cavo USB)", "Yaesu FTDX10 connection (USB cable)"));
            var yVia = Add(Lang.T("CAT", "CAT"), new ComboBox { ItemsSource = new[] { Lang.T("Porta COM diretta", "Direct COM port"), "OmniRig Rig1", "OmniRig Rig2" }, SelectedIndex = Math.Clamp(s.YaesuCatVia, 0, 2) });
            ToolTip.SetTip(yVia, Lang.T("Porta COM diretta: solo CWKey usa il CAT. OmniRig (Windows): OmniRig tiene la porta della radio e la divide con CW Skimmer, SDRuno, il log… In OmniRig scegli la radio FTDX10, la porta Enhanced e la velocità; qui solo Rig1 o Rig2",
                "Direct COM port: only CWKey uses the CAT. OmniRig (Windows): OmniRig holds the radio port and shares it with CW Skimmer, SDRuno, the logger… Set the FTDX10, the Enhanced port and the speed in OmniRig; here only Rig1 or Rig2"));
            // porte con il loro nome (Windows: «Silicon Labs Dual CP2105 … Enhanced/Standard COM Port»)
            var portInfo = HfSunSdr.Yaesu.ComPorts.List();
            if (!string.IsNullOrWhiteSpace(s.YaesuCatPort) && !portInfo.Exists(p => p.Port.Equals(s.YaesuCatPort, StringComparison.OrdinalIgnoreCase)))
                portInfo.Add(new HfSunSdr.Yaesu.ComPortInfo(s.YaesuCatPort, Lang.T("non presente", "not present")));
            if (!string.IsNullOrWhiteSpace(s.YaesuKeyPort) && !portInfo.Exists(p => p.Port.Equals(s.YaesuKeyPort, StringComparison.OrdinalIgnoreCase)))
                portInfo.Add(new HfSunSdr.Yaesu.ComPortInfo(s.YaesuKeyPort, Lang.T("non presente", "not present")));
            int PortIndex(string port) => portInfo.FindIndex(p => p.Port.Equals(port, StringComparison.OrdinalIgnoreCase));
            // nessuna porta scelta: la Enhanced del FTDX10, se c'è
            int catIndex = string.IsNullOrWhiteSpace(s.YaesuCatPort) ? portInfo.FindIndex(p => p.IsEnhanced) : PortIndex(s.YaesuCatPort);
            var yCat = Add(Lang.T("Porta CAT", "CAT port"), new ComboBox { ItemsSource = portInfo, SelectedIndex = catIndex });
            ToolTip.SetTip(yCat, Lang.T("La «Enhanced COM Port» del FTDX10 (Windows: Gestione dispositivi › Porte, «Silicon Labs Dual CP2105 … Enhanced COM Port»)", "The FTDX10 \"Enhanced COM Port\" (Windows: Device Manager › Ports, \"Silicon Labs Dual CP2105 … Enhanced COM Port\")"));
            int[] yBauds = { 4800, 9600, 19200, 38400 };
            var yBaud = Add(Lang.T("Velocità (baud)", "Speed (baud)"), new ComboBox { ItemsSource = yBauds, SelectedIndex = Math.Max(0, Array.IndexOf(yBauds, s.YaesuBaud)) });
            ToolTip.SetTip(yBaud, Lang.T("La stessa del menu della radio OPERATION SETTING › GENERAL › CAT RATE", "The same as the radio menu OPERATION SETTING › GENERAL › CAT RATE"));
            var keyPorts = new System.Collections.Generic.List<object> { Lang.T("Keyer della radio (CAT)", "Radio keyer (CAT)") };
            keyPorts.AddRange(portInfo);
            var yKey = Add(Lang.T("Trasmissione CW", "CW transmit"), new ComboBox { ItemsSource = keyPorts, SelectedIndex = string.IsNullOrWhiteSpace(s.YaesuKeyPort) ? 0 : PortIndex(s.YaesuKeyPort) + 1 });
            ToolTip.SetTip(yKey, Lang.T("Keyer della radio: il testo va nella memoria del keyer del FTDX10 via CAT (a pezzi di 50 caratteri; il break-in della radio va acceso). " +
                "Oppure una porta COM, di solito la «Standard COM Port»: il programma manipola KEY e PTT su DTR o RTS come scegli qui sotto",
                "Radio keyer: the text goes into the FTDX10 keyer memory via CAT (in 50-character pieces; turn on the radio break-in). " +
                "Or a COM port, usually the \"Standard COM Port\": the program drives KEY and PTT on DTR or RTS as chosen below"));
            var yMem = Add(Lang.T("Memoria del keyer", "Keyer memory"), new ComboBox { ItemsSource = new[] { "1", "2", "3", "4", "5" }, SelectedIndex = Math.Clamp(s.YaesuKeyerMemory, 1, 5) - 1 });
            ToolTip.SetTip(yMem, Lang.T("Con il keyer della radio: la memoria (MEM 1–5) dove va il testo. Il messaggio che c'era viene letto prima e rimesso quando la radio torna in ricezione; meglio comunque sceglierne una che non usi",
                "With the radio keyer: the memory (MEM 1–5) the text goes into. Its message is read first and put back when the radio returns to receive; better still pick one you do not use"));
            var yLine = Add(Lang.T("KEY (manipolazione)", "KEY (keying)"), new ComboBox { ItemsSource = new[] { "DTR", "RTS" }, SelectedIndex = s.YaesuKeyRts ? 1 : 0 });
            ToolTip.SetTip(yLine, Lang.T("La linea che manipola il CW; sulla radio lo stesso nel menu di KEYING della porta USB", "The line that keys the CW; on the radio the same in the USB port KEYING menu"));
            var yPtt = Add("PTT", new ComboBox { ItemsSource = new[] { Lang.T("CAT (TX1)", "CAT (TX1)"), "DTR", "RTS", Lang.T("Nessuno (break-in della radio)", "None (radio break-in)") }, SelectedIndex = Math.Clamp(s.YaesuPtt, 0, 3) });
            ToolTip.SetTip(yPtt, Lang.T("Come passa in trasmissione prima del primo segno (poi aspetta il «Ritardo PTT → CW»): comando CAT, l'altra linea della stessa porta (sulla radio il PTT della porta USB sulla stessa linea) o nessuno se basta il break-in. KEY e PTT non possono stare sulla stessa linea",
                "How it switches to transmit before the first element (then waits the \"PTT → CW delay\"): CAT command, the other line of the same port (on the radio the USB port PTT on the same line) or none if break-in is enough. KEY and PTT cannot share a line"));
            // KEY e PTT su linee diverse: se coincidono il PTT va sull'altra
            void FixPtt(bool keyChanged)
            {
                int key = yLine.SelectedIndex + 1;   // 1 DTR, 2 RTS come PttMode
                if (yPtt.SelectedIndex != key) return;
                if (keyChanged) yPtt.SelectedIndex = key == 1 ? 2 : 1;
                else yLine.SelectedIndex = key == 1 ? 1 : 0;
            }
            yLine.SelectionChanged += (_, _) => FixPtt(true);
            yPtt.SelectionChanged += (_, _) => FixPtt(false);
            FixPtt(true);
            var audioNames = SoundCard.InputNames();
            audioNames.Insert(0, Lang.T($"Automatica («{SoundCard.YaesuCodec}»)", $"Automatic (\"{SoundCard.YaesuCodec}\")"));
            if (!string.IsNullOrWhiteSpace(s.YaesuAudio) && !audioNames.Contains(s.YaesuAudio)) audioNames.Add(s.YaesuAudio);
            var yAudio = Add(Lang.T("Audio della radio", "Radio audio"), new ComboBox { ItemsSource = audioNames, SelectedIndex = string.IsNullOrWhiteSpace(s.YaesuAudio) ? 0 : audioNames.IndexOf(s.YaesuAudio) });
            ToolTip.SetTip(yAudio, Lang.T("La scheda audio USB del FTDX10 per il decodificatore. Il ricevitore va in CW con il filtro stretto", "The FTDX10 USB sound card for the decoder. The receiver should be in CW with a narrow filter"));

            var iqNames = SoundCard.InputNames();
            iqNames.Insert(0, Lang.T("Nessuno (niente skimmer)", "None (no skimmer)"));
            iqNames.Insert(1, Lang.T("SDRplay RSP diretto (SDRplay API)", "SDRplay RSP direct (SDRplay API)"));
            iqNames.Insert(2, Lang.T("Registrazione IQ (file WAV)", "IQ recording (WAV file)"));
            iqNames.Insert(3, Lang.T("TRX-duo / Red Pitaya in rete (HPSDR)", "TRX-duo / Red Pitaya on the network (HPSDR)"));
            if (!string.IsNullOrWhiteSpace(s.YaesuIqDevice) && !s.IqFromWav && !s.IqFromHpsdr && !iqNames.Contains(s.YaesuIqDevice)) iqNames.Add(s.YaesuIqDevice);
            var yIq = Add(Lang.T("IQ dell'SDR (tap RF)", "SDR IQ (RF tap)"), new ComboBox { ItemsSource = iqNames, SelectedIndex = string.IsNullOrWhiteSpace(s.YaesuIqDevice) ? 0 : s.IqFromSdrPlay ? 1 : s.IqFromWav ? 2 : s.IqFromHpsdr ? 3 : iqNames.IndexOf(s.YaesuIqDevice) });
            var yWavPath = new TextBox { Text = s.YaesuIqWav, MinWidth = 260 };
            var yWavPick = new Button { Content = "…", Padding = new Thickness(8, 2), Margin = new Thickness(4, 0, 0, 0) };
            var yWav = Add(Lang.T("File IQ (WAV)", "IQ file (WAV)"), new DockPanel());
            DockPanel.SetDock(yWavPick, Dock.Right);
            yWav.Children.Add(yWavPick); yWav.Children.Add(yWavPath);
            ToolTip.SetTip(yWav, Lang.T("Una registrazione IQ stereo (● REC dello skimmer, HDSDR, SDRuno, SDR Console): lo skimmer la legge al posto dell'SDR, in tempo reale, e riparte da capo quando finisce. Il centro si prende dal file; se manca, quello scritto qui sotto. Serve la radio collegata",
                "A stereo IQ recording (the skimmer's ● REC, HDSDR, SDRuno, SDR Console): the skimmer reads it instead of the SDR, in real time, and starts again when it ends. The centre comes from the file; if missing, the one below. The radio must be connected"));
            yWavPick.Click += async (_, _) =>
            {
                // si apre nella cartella del file scelto, altrimenti dove salva ● REC (Documenti › CWKey › IQ)
                string cur = (yWavPath.Text ?? "").Trim().Trim('"');
                string? dir = null;
                try { dir = cur.Length > 0 ? System.IO.Path.GetDirectoryName(cur) : null; } catch { }
                if (dir == null || !System.IO.Directory.Exists(dir))
                {
                    dir = Engine.IqFolder;
                    try { System.IO.Directory.CreateDirectory(dir); } catch { }
                }
                var start = await StorageProvider.TryGetFolderFromPathAsync(new Uri(System.IO.Path.GetFullPath(dir)));
                var files = await StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
                {
                    Title = Lang.T("Registrazione IQ", "IQ recording"),
                    SuggestedStartLocation = start,
                    FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("WAV") { Patterns = new[] { "*.wav" } } },
                });
                if (files.Count > 0 && Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is { } p) yWavPath.Text = p;
            };
            ToolTip.SetTip(yIq, Lang.T("Per lo skimmer: la scheda (di solito un cavo audio virtuale, VAC o VB-Cable) dove il programma dell'SDR sul tap RF manda l'IQ stereo, come per CW Skimmer. Sinistro = I, destro = Q; se le frequenze escono a specchio accendi «Spettro rovesciato» nelle impostazioni dello skimmer. La larghezza (48/96/192 kHz) è quella dello skimmer",
                "For the skimmer: the sound card (usually a virtual audio cable, VAC or VB-Cable) where the program of the SDR on the RF tap sends stereo IQ, as for CW Skimmer. Left = I, right = Q; if frequencies come out mirrored turn on \"Inverted spectrum\" in the skimmer settings. The width (48/96/192 kHz) is the skimmer one"));
            var yHpsdrHost = new TextBox { Text = s.HpsdrHost, MinWidth = 160, Watermark = Lang.T("vuoto = cerca in rete", "empty = search the network") };
            var yHpsdrFind = new Button { Content = Lang.T("Cerca", "Search"), Padding = new Thickness(8, 2), Margin = new Thickness(6, 0, 0, 0) };
            var yHpsdrFound = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            var yHpsdrProto = new ComboBox { Margin = new Thickness(6, 0, 0, 0), ItemsSource = new[] { Lang.T("Protocollo: auto", "Protocol: auto"), Lang.T("Protocollo 1", "Protocol 1"), Lang.T("Protocollo 2", "Protocol 2") }, SelectedIndex = Math.Clamp(s.HpsdrProtocol, 0, 2) };
            ToolTip.SetTip(yHpsdrProto, Lang.T("Auto: quello con cui il TRX-duo risponde. 1 o 2: CWKey avvia sul TRX-duo l'applicazione per quel protocollo (1: «SDR receiver compatible with HPSDR», 2: «… HPSDR Protocol 2 (8 DDC)»). Attenzione: dopo il protocollo 2 il TRX-duo torna al protocollo 1 solo spento e riacceso",
                "Auto: whichever the TRX-duo answers with. 1 or 2: CWKey starts the TRX-duo application for that protocol (1: \"SDR receiver compatible with HPSDR\", 2: \"… HPSDR Protocol 2 (8 DDC)\"). Note: after protocol 2 the TRX-duo goes back to protocol 1 only after switching it off and on"));
            var yHpsdrPanel = new StackPanel { Orientation = Orientation.Horizontal };
            yHpsdrPanel.Children.Add(yHpsdrHost); yHpsdrPanel.Children.Add(yHpsdrProto); yHpsdrPanel.Children.Add(yHpsdrFind); yHpsdrPanel.Children.Add(yHpsdrFound);
            var yHpsdr = Add(Lang.T("HPSDR: indirizzo", "HPSDR: address"), yHpsdrPanel);
            ToolTip.SetTip(yHpsdr, Lang.T("Il TRX-duo (o Red Pitaya) con l'applicazione «SDR receiver compatible with HPSDR» avviata dalla sua pagina web. Vuoto = CWKey lo cerca su tutte le schede di rete, anche su un cavo diretto. Solo ricezione: l'SDR non trasmette mai",
                "The TRX-duo (or Red Pitaya) with the \"SDR receiver compatible with HPSDR\" application started from its web page. Empty = CWKey searches every network card, a direct cable too. Receive only: the SDR never transmits"));
            yHpsdrFind.Click += async (_, _) =>
            {
                yHpsdrFound.Text = Lang.T("cerco…", "searching…");
                string h = (yHpsdrHost.Text ?? "").Trim();
                try
                {
                    var list = await System.Threading.Tasks.Task.Run(() => HfSunSdr.Sdr.HpsdrIqSource.Discover(h, 1000));
                    yHpsdrFound.Text = list.Count == 0 ? Lang.T("nessuno trovato", "none found")
                        : string.Join(", ", list.Select(d => d.Name + (d.Busy ? Lang.T(" (occupato)", " (busy)") : "")));
                    if (list.Count > 0 && h.Length == 0) yHpsdrHost.Text = list[0].Address.ToString();
                }
                catch (Exception ex) { yHpsdrFound.Text = ex.Message; }
            };
            var yCenter = Add(Lang.T("Centro dell'SDR (kHz)", "SDR centre (kHz)"), Num(s.YaesuSdrCenterHz / 1000.0, 0, 60000, 1, "0.000"));
            ToolTip.SetTip(yCenter, Lang.T("La frequenza centrale (LO) impostata nel programma dell'SDR, per esempio 14040. 0 = la stessa del VFO A del FTDX10, se il programma dell'SDR resta centrato sulla radio",
                "The centre frequency (LO) set in the SDR program, for example 14040. 0 = the same as the FTDX10 VFO A, if the SDR program stays centred on the radio"));
            var yCal = Add(Lang.T("Correzione SDR (Hz)", "SDR correction (Hz)"), Num(s.YaesuSdrCalHz, -20000, 20000, 1));
            ToolTip.SetTip(yCal, Lang.T("Se una stazione nota appare spostata nello skimmer, scrivi qui la differenza (frequenza vera − frequenza mostrata)", "If a known station appears shifted in the skimmer, enter the difference here (true frequency − shown frequency)"));

            var rspLna = Add(s.RspBand.Length > 0 ? Lang.T($"SDRplay: LNA ({s.RspBand})", $"SDRplay: LNA ({s.RspBand})") : Lang.T("SDRplay: LNA", "SDRplay: LNA"), Num(s.RspLna, 0, 9, 1));
            ToolTip.SetTip(rspLna, Lang.T("Stato LNA: 0 = guadagno massimo; sull'RSP1A in HF da 0 a 6. Con l'antenna in comune con la radio di solito 2–4", "LNA state: 0 = maximum gain; on the RSP1A in HF 0 to 6. With the antenna shared with the radio usually 2–4"));
            var rspGr = Add(s.RspBand.Length > 0 ? Lang.T($"SDRplay: riduzione guadagno ({s.RspBand}, dB)", $"SDRplay: gain reduction ({s.RspBand}, dB)") : Lang.T("SDRplay: riduzione guadagno (dB)", "SDRplay: gain reduction (dB)"), Num(s.RspGainReduction, 20, 59, 1));
            // sovraccarico dell'SDRplay in diretta: si regola la riduzione di guadagno guardando questa riga
            var rspOvl = Add(Lang.T("SDRplay: sovraccarico", "SDRplay: overload"), new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeight.SemiBold });
            void ShowOvl() { var (t, c) = RspOverload.Status(); rspOvl.Text = t; rspOvl.Foreground = c; }
            ShowOvl();
            var ovlTimer = new Avalonia.Threading.DispatcherTimer(TimeSpan.FromMilliseconds(300), Avalonia.Threading.DispatcherPriority.Background, (_, _) => ShowOvl());
            Closed += (_, _) => ovlTimer.Stop();
            var rspAgc = Add(Lang.T("SDRplay: AGC", "SDRplay: AGC"), new CheckBox { IsChecked = s.RspAgc, Content = Lang.T("guadagno automatico (se no fisso, meglio per lo skimmer)", "automatic gain (otherwise fixed, better for the skimmer)") });
            var rspPpm = Add(Lang.T("SDRplay: correzione (ppm)", "SDRplay: correction (ppm)"), Num(s.RspPpm, -100, 100, 0.1, "0.0"));
            ToolTip.SetTip(rspPpm, Lang.T("Errore del quarzo dell'RSP: se una stazione nota appare spostata di Δ Hz a F MHz, ppm = Δ / F", "RSP crystal error: if a known station appears Δ Hz off at F MHz, ppm = Δ / F"));
            var rspNotch = Add(Lang.T("SDRplay: notch broadcast", "SDRplay: broadcast notch"), new CheckBox { IsChecked = s.RspNotch, Content = Lang.T("filtri AM/FM/DAB dell'RSP1A", "RSP1A AM/FM/DAB filters") });
            var rspRows = new Control[] { rspLna, rspGr, rspOvl, rspAgc, rspPpm, rspNotch };

            var tciRows = new Control[] { tciHead, host, port, rx };
            var flexRows = new Control[] { flexHead, flexHost, flexPort, slice, dax };
            var icomRows = new Control[] { icomHead, icomPort, icomNote };
            var yaesuRows = new Control[] { yHead, yVia, yCat, yBaud, yKey, yMem, yLine, yPtt, yAudio, yIq, yCenter, yCal };
            void ShowRadio()
            {
                bool flex = radio.SelectedIndex == 2, icom = radio.SelectedIndex == 3, yaesu = radio.SelectedIndex == 4;
                foreach (var c in tciRows) SetRowVisible(c, !flex && !icom && !yaesu);
                foreach (var c in flexRows) SetRowVisible(c, flex);
                foreach (var c in icomRows) SetRowVisible(c, icom);
                foreach (var c in yaesuRows) SetRowVisible(c, yaesu);
                SetRowVisible(yMem, yaesu && yKey.SelectedIndex == 0);
                SetRowVisible(yLine, yaesu && yKey.SelectedIndex > 0);
                SetRowVisible(yPtt, yaesu && yKey.SelectedIndex > 0);
                SetRowVisible(yCat, yaesu && yVia.SelectedIndex == 0);
                SetRowVisible(yBaud, yaesu && yVia.SelectedIndex == 0);
                // SDRplay diretto: il centro lo decide il programma (segue la radio); con un cavo audio si scrive
                SetRowVisible(yCenter, yaesu && (yIq.SelectedIndex == 2 || yIq.SelectedIndex > 3));
                SetRowVisible(yCal, yaesu && yIq.SelectedIndex > 1);
                SetRowVisible(yHpsdr, yaesu && yIq.SelectedIndex == 3);
                foreach (var c in rspRows) SetRowVisible(c, yaesu && yIq.SelectedIndex == 1);
                SetRowVisible(yWav, yaesu && yIq.SelectedIndex == 2);
            }
            yIq.SelectionChanged += (_, _) => ShowRadio();
            yVia.SelectionChanged += (_, _) => ShowRadio();
            yKey.SelectionChanged += (_, _) => ShowRadio();
            radio.SelectionChanged += (_, _) => ShowRadio();
            ShowRadio();

            var catHead = Head(Lang.T("CAT Kenwood su porta COM (amplificatore, solo MB1)", "Kenwood CAT on COM port (amplifier, MB1 only)", "CAT Kenwood en puerto COM (amplificador, solo MB1)", "CAT Kenwood sur port COM (amplificateur, MB1 seulement)", "CAT Kenwood на COM-порту (усилитель, только MB1)", "Kenwood-CAT am COM-Port (Endstufe, nur MB1)"));
            var catOn = Add(Lang.T("Porta CAT", "CAT port", "Puerto CAT", "Port CAT", "CAT-порт", "CAT-Port"), new CheckBox { IsChecked = s.CatEnabled, Content = Lang.T("accesa (emula una radio Kenwood)", "on (emulates a Kenwood radio)", "activado (emula una radio Kenwood)", "activé (émule une radio Kenwood)", "включено (эмулирует трансивер Kenwood)", "an (emuliert ein Kenwood-Funkgerät)") });
            ToolTip.SetTip(catOn, Lang.T("Per amplificatori come SPE Expert 1K / 1.5K: sull'ampli scegli CAT KENWOOD e la stessa velocità. La frequenza arriva da ExpertSDR3 via TCI", "For amplifiers such as SPE Expert 1K / 1.5K: on the amp choose CAT KENWOOD and the same speed. The frequency comes from ExpertSDR3 via TCI", "Para amplificadores como SPE Expert 1K / 1.5K: en el amplificador elige CAT KENWOOD y la misma velocidad. La frecuencia llega de ExpertSDR3 por TCI", "Pour les amplificateurs comme SPE Expert 1K / 1.5K : sur l'ampli choisissez CAT KENWOOD et la même vitesse. La fréquence vient d'ExpertSDR3 par TCI", "Для усилителей типа SPE Expert 1K / 1.5K: на усилителе выберите CAT KENWOOD и ту же скорость. Частота приходит из ExpertSDR3 по TCI", "Für Endstufen wie SPE Expert 1K / 1.5K: an der PA CAT KENWOOD und dieselbe Geschwindigkeit wählen. Die Frequenz kommt über TCI aus ExpertSDR3"));
            var ports = new System.Collections.Generic.List<string> { "COM1", "COM2", "COM3", "COM4" };
            foreach (var pn in CatSerial.Ports()) if (!System.Linq.Enumerable.Contains(ports, pn, StringComparer.OrdinalIgnoreCase)) ports.Add(pn);
            if (!string.IsNullOrWhiteSpace(s.CatPort) && !System.Linq.Enumerable.Contains(ports, s.CatPort, StringComparer.OrdinalIgnoreCase)) ports.Add(s.CatPort);
            var catPort = Add(Lang.T("Porta COM", "COM port", "Puerto COM", "Port COM", "COM-порт", "COM-Port"), new ComboBox { ItemsSource = ports, SelectedIndex = Math.Max(0, ports.FindIndex(x => string.Equals(x, s.CatPort, StringComparison.OrdinalIgnoreCase))) });
            int[] bauds = { 1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200 };
            var catBaud = Add(Lang.T("Velocità (baud)", "Speed (baud)", "Velocidad (baudios)", "Vitesse (bauds)", "Скорость (бод)", "Geschwindigkeit (Baud)"), new ComboBox { ItemsSource = bauds, SelectedIndex = Math.Max(0, Array.IndexOf(bauds, s.CatBaud)) });
            if (catBaud.SelectedIndex == 0 && s.CatBaud != 1200) catBaud.SelectedIndex = 2;
            ToolTip.SetTip(catBaud, Lang.T("8 bit, nessuna parità, 1 bit di stop, senza controllo di flusso", "8 bits, no parity, 1 stop bit, no flow control", "8 bits, sin paridad, 1 bit de parada, sin control de flujo", "8 bits, sans parité, 1 bit d'arrêt, sans contrôle de flux", "8 бит, без чётности, 1 стоп-бит, без управления потоком", "8 Bit, keine Parität, 1 Stoppbit, keine Flusskontrolle"));
            string[] ids = { "TS-2000 (ID019)", "TS-480 (ID020)", "TS-590S (ID021)", "TS-590SG (ID023)" };
            string[] idVals = { "019", "020", "021", "023" };
            var catId = Add(Lang.T("Radio emulata", "Emulated radio", "Radio emulada", "Radio émulée", "Эмулируемый трансивер", "Emuliertes Funkgerät"), new ComboBox { ItemsSource = ids, SelectedIndex = Math.Max(0, Array.IndexOf(idVals, s.CatId)) });
            var catAuto = Add(Lang.T("Invio automatico", "Automatic send", "Envío automático", "Envoi automatique", "Автоматическая передача", "Automatisch senden"), new CheckBox { IsChecked = s.CatAutoSend, Content = Lang.T("manda la frequenza di continuo", "send the frequency continuously", "enviar la frecuencia continuamente", "envoyer la fréquence en continu", "передавать частоту постоянно", "Frequenz ständig senden") });
            ToolTip.SetTip(catAuto, Lang.T("Oltre a rispondere quando l'ampli chiede (FA; IF;), manda IF; da solo di continuo, ogni mezzo secondo e subito quando cambi frequenza, modo o banda: serve agli apparati che ascoltano senza chiedere", "Besides answering when the amp asks (FA; IF;), sends IF; by itself continuously, every half second and at once when you change frequency, mode or band: needed by devices that listen without asking", "Además de responder cuando el amplificador pregunta (FA; IF;), envía IF; por sí mismo continuamente, cada medio segundo y enseguida cuando cambias frecuencia, modo o banda: lo necesitan los aparatos que escuchan sin preguntar", "En plus de répondre quand l'ampli le demande (FA; IF;), envoie IF; de lui-même en continu, toutes les demi-secondes et aussitôt quand vous changez de fréquence, de mode ou de bande : nécessaire pour les appareils qui écoutent sans demander", "Кроме ответа на запросы усилителя (FA; IF;), сам постоянно передаёт IF; каждые полсекунды и сразу при смене частоты, вида излучения или диапазона: нужно устройствам, которые слушают без запросов", "Außer auf Anfragen der PA zu antworten (FA; IF;), sendet es IF; ständig von selbst, jede halbe Sekunde und sofort, wenn du Frequenz, Betriebsart oder Band wechselst: nötig für Geräte, die nur zuhören, ohne zu fragen"));
            var catRows = new Control[] { catHead, catOn, catPort, catBaud, catId, catAuto };
            void ShowCat() { foreach (var c in catRows) SetRowVisible(c, radio.SelectedIndex == 1); }
            radio.SelectionChanged += (_, _) => { ShowCat(); if (radio.SelectedIndex == 1 && !s.IsMb1) catOn.IsChecked = true; };
            ShowCat();


            Tab("station");
            Head(Lang.T("Operatore", "Operator", "Operador", "Opérateur", "Оператор", "Operator"));
            var my = Add(Lang.T("Il mio nominativo", "My callsign", "Mi indicativo", "Mon indicatif", "Мой позывной", "Mein Rufzeichen"), new TextBox { Text = s.MyCall });
            var zoneRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var cqz = new TextBox { Text = s.CqZone, Width = 44 };
            var ituz = new TextBox { Text = s.ItuZone, Width = 44 };
            zoneRow.Children.Add(new TextBlock { Text = "CQ", VerticalAlignment = VerticalAlignment.Center });
            zoneRow.Children.Add(cqz);
            zoneRow.Children.Add(new TextBlock { Text = "ITU", VerticalAlignment = VerticalAlignment.Center });
            zoneRow.Children.Add(ituz);
            Add(Lang.T("Le mie zone", "My zones", "Mis zonas", "Mes zones", "Мои зоны", "Meine Zonen"), zoneRow);
            ToolTip.SetTip(zoneRow, Lang.T("Si riconoscono da sole dal nominativo; correggile solo se sei in una zona diversa da quella del prefisso", "Detected automatically from the callsign; change them only if you are in a different zone from your prefix", "Se detectan automáticamente a partir del indicativo; cámbialas solo si estás en una zona distinta de la de tu prefijo", "Détectées automatiquement d'après l'indicatif ; changez-les seulement si vous êtes dans une zone différente de celle de votre préfixe", "Определяются автоматически по позывному; меняйте их, только если вы в другой зоне, чем ваш префикс", "Werden automatisch aus dem Rufzeichen ermittelt; nur ändern, wenn du in einer anderen Zone bist als dein Präfix"));
            if (s.CqZone.Length == 0 && FirstRunWindow.Zones(s.MyCall) is { } z0) { cqz.Text = z0.cq; ituz.Text = z0.itu; }
            my.TextChanged += (_, _) => { if (FirstRunWindow.Zones(my.Text ?? "") is { } z) { cqz.Text = z.cq; ituz.Text = z.itu; } };
            var name = Add(Lang.T("Il mio nome", "My name", "Mi nombre", "Mon nom", "Моё имя", "Mein Name"), new TextBox { Text = s.Name });
            var rst = Add(Lang.T("Rapporto", "Report", "Reporte", "Report", "Рапорт", "Rapport"), new TextBox { Text = s.Rst });
            Tab("contest");
            Head("Contest");
            var nr = Add(Lang.T("Numero progressivo", "Serial number", "Número de serie", "Numéro de série", "Порядковый номер", "Seriennummer"), Num(s.Nr, 1, 99999, 1));
            ToolTip.SetTip(nr, Lang.T("Numero progressivo del contest, mandato con tre cifre: 001, 002… (dopo 999 diventa 1000). Sale di uno a ogni QSO registrato in modo contest", "Contest serial number, sent with three digits: 001, 002… (after 999 it becomes 1000). Goes up by one for every QSO logged in contest mode", "Número de serie del concurso, enviado con tres cifras: 001, 002… (después de 999 pasa a 1000). Sube en uno con cada QSO registrado en modo contest", "Numéro de série du concours, envoyé sur trois chiffres : 001, 002… (après 999 il passe à 1000). Augmente de un à chaque QSO enregistré en mode contest", "Порядковый номер в соревновании, передаётся тремя цифрами: 001, 002… (после 999 становится 1000). Увеличивается на один с каждой связью, записанной в режиме contest", "Contest-Seriennummer, dreistellig gesendet: 001, 002… (nach 999 kommt 1000). Steigt mit jedem im Contest-Modus geloggten QSO um eins"));
            var nrReset = new Button { Content = Lang.T("Riporta a 001", "Reset to 001", "Volver a 001", "Remettre à 001", "Сбросить на 001", "Auf 001 zurücksetzen"), Padding = new Thickness(8, 2) };
            nrReset.Click += (_, _) => nr.Value = 1;
            Add(Lang.T("Nuovo contest", "New contest", "Nuevo concurso", "Nouveau concours", "Новое соревнование", "Neuer Contest"), nrReset);
            var cut = Add(Lang.T("Numeri tagliati", "Cut numbers", "Números cortos", "Chiffres abrégés", "Сокращённые цифры", "Kurze Ziffern"), new CheckBox { IsChecked = s.CutNumbers, Content = Lang.T("nel progressivo 0 → T e 9 → N (007 → TT7)", "in the serial 0 → T and 9 → N (007 → TT7)", "en el número 0 → T y 9 → N (007 → TT7)", "dans le numéro 0 → T et 9 → N (007 → TT7)", "в номере 0 → T и 9 → N (007 → TT7)", "in der Nummer 0 → T und 9 → N (007 → TT7)") });
            ToolTip.SetTip(cut, Lang.T("Vale solo per {NR} con il tasto Contest acceso; il rapporto 599 diventa comunque 5NN solo se lo scrivi così nella macro", "Only for {NR} with the Contest button on; the 599 report becomes 5NN only if you write it that way in the macro", "Solo para {NR} con el botón Contest activado; el reporte 599 se convierte en 5NN solo si lo escribes así en la macro", "Seulement pour {NR} avec le bouton Contest activé ; le report 599 devient 5NN seulement si vous l'écrivez ainsi dans la macro", "Только для {NR} при включённой кнопке Contest; рапорт 599 становится 5NN, только если так написать в макросе", "Nur für {NR} bei eingeschalteter Contest-Taste; der Rapport 599 wird nur zu 5NN, wenn du ihn so ins Makro schreibst"));
            // macro del contest: con il tasto Contest acceso prendono il posto di F1–F8 e ⇧F1–⇧F8
            Head(Lang.T("Macro del contest (al posto di quelle normali con il tasto Contest acceso)", "Contest macros (replace the normal ones with the Contest button on)", "Macros de concurso (sustituyen a las normales con el botón Contest activado)", "Macros de concours (remplacent les normales avec le bouton Contest activé)", "Контестовые макросы (заменяют обычные при включённой кнопке Contest)", "Contest-Makros (ersetzen die normalen bei eingeschalteter Contest-Taste)"));
            var cNames = new TextBox[AppSettings.MacroCount];
            var cTexts = new TextBox[AppSettings.MacroCount];
            TextBox? cLast = null;
            var cMono = new FontFamily("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");
            var insRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            foreach (var (label, field) in new[] { (Lang.T("nominativo del corrispondente", "the other station's call", "indicativo del corresponsal", "indicatif du correspondant", "позывной корреспондента", "Rufzeichen der Gegenstation"), AppSettings.CallField), (Lang.T("numero progressivo", "serial number", "número de serie", "numéro de série", "порядковый номер", "Seriennummer"), AppSettings.SerialField) })
            {
                var b = new Button { Content = "+ " + label, Padding = new Thickness(6, 1), FontSize = 12 };
                b.Click += (_, _) =>
                {
                    var box = cLast ?? cTexts[0];
                    int at = Math.Clamp(box.CaretIndex, 0, (box.Text ?? "").Length);
                    string txt = box.Text ?? "";
                    string ins = (at > 0 && txt[at - 1] != ' ' ? " " : "") + field + " ";
                    box.Text = txt.Insert(at, ins);
                    box.CaretIndex = at + ins.Length;
                    box.Focus();
                };
                insRow.Children.Add(b);
            }
            Add(Lang.T("Aggiungi nel messaggio", "Add to the message", "Añadir al mensaje", "Ajouter au message", "Добавить в сообщение", "Zur Nachricht hinzufügen"), insRow);
            // due colonne: F1–F8 a sinistra, ⇧F1–⇧F8 a destra, così la scheda non scorre
            var mg = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,84,*,14,Auto,84,*"), Margin = new Thickness(0, 4, 0, 0) };
            for (int r = 0; r < 8; r++) mg.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int i = 0; i < AppSettings.MacroCount; i++)
            {
                var m = s.ContestMacros[i];
                int col = i < 8 ? 0 : 4, r = i % 8;
                var key = new TextBlock { Text = i < 8 ? $"F{i + 1}" : $"⇧F{i - 7}", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Foreground = i < 8 ? Brushes.White : Brushes.LightSkyBlue };
                var n = cNames[i] = new TextBox { Text = s.ToFriendly(m.Name), FontFamily = cMono, FontSize = 13, Padding = new Thickness(4, 1), MinHeight = 24, Margin = new Thickness(0, 2, 4, 2) };
                var t = cTexts[i] = new TextBox { Text = s.ToFriendly(m.Text), FontFamily = cMono, FontSize = 13, Padding = new Thickness(4, 1), MinHeight = 24, Margin = new Thickness(0, 2) };
                t.GotFocus += (_, _) => cLast = t;
                Grid.SetRow(key, r); Grid.SetRow(n, r); Grid.SetRow(t, r);
                Grid.SetColumn(key, col); Grid.SetColumn(n, col + 1); Grid.SetColumn(t, col + 2);
                mg.Children.Add(key); mg.Children.Add(n); mg.Children.Add(t);
            }
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(mg, row); Grid.SetColumnSpan(mg, 2);
            g.Children.Add(mg);
            row++;
            g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var enterNote = new TextBlock { Text = Lang.T("Invio con il Contest acceso: F1 CQ, poi F2 scambio, poi F3 TU e registra il QSO.", "Enter with Contest on: F1 CQ, then F2 exchange, then F3 TU and log the QSO.", "Intro con Contest activado: F1 CQ, después F2 intercambio, después F3 TU y registra el QSO.", "Entrée avec Contest activé : F1 CQ, puis F2 échange, puis F3 TU et enregistre le QSO.", "Enter при включённом Contest: F1 CQ, затем F2 контрольный номер, затем F3 TU и связь записывается.", "Enter bei eingeschaltetem Contest: F1 CQ, dann F2 Austausch, dann F3 TU und das QSO wird geloggt."), Foreground = Brushes.Gray, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap };
            Grid.SetRow(enterNote, row); Grid.SetColumnSpan(enterNote, 2);
            g.Children.Add(enterNote);
            row++;
            Tab("radio");
            Head("SDR IQ OUT");
            var iqOutNames = new List<string> { Lang.T("(spenta)", "(off)") };
            iqOutNames.AddRange(IqSoundOut.Names());
            if (s.IqOutDevice.Length > 0 && !iqOutNames.Contains(s.IqOutDevice)) iqOutNames.Add(s.IqOutDevice);
            var iqOutDev = Add(Lang.T("Cavo audio virtuale", "Virtual audio cable"), new ComboBox { ItemsSource = iqOutNames, SelectedIndex = s.IqOutDevice.Length == 0 ? 0 : iqOutNames.IndexOf(s.IqOutDevice) });
            ToolTip.SetTip(iqOutDev, Lang.T("L'IQ dell'SDR esce stereo (sinistro I, destro Q) su questo cavo, per un altro programma: CW Skimmer, HDSDR, SDR Console. Scegli il lato «Input» del cavo; nell'altro programma scegli «Output» dello stesso cavo. In Windows imposta tutti e due i lati alla larghezza di banda dello skimmer (per esempio 24 bit, 192000 Hz): se il cavo è più basso esce solo la parte centrale. Funziona con lo skimmer acceso",
                "The SDR IQ goes out in stereo (left I, right Q) on this cable, for another program: CW Skimmer, HDSDR, SDR Console. Choose the \"Input\" side of the cable; in the other program choose \"Output\" of the same cable. In Windows set both sides to the skimmer bandwidth (for example 24 bit, 192000 Hz): if the cable is lower only the central part goes out. Works while the skimmer is on"));
            var iqOutSwap = Add(Lang.T("Canali IQ", "IQ channels"), new CheckBox { IsChecked = s.IqOutSwap, Content = Lang.T("invertiti (Q a sinistra, I a destra)", "swapped (Q left, I right)") });
            ToolTip.SetTip(iqOutSwap, Lang.T("Se nell'altro programma le frequenze sono a specchio. Vale solo per questa uscita: lo skimmer di CWKey non cambia", "If frequencies are mirrored in the other program. Only for this output: the CWKey skimmer does not change"));
            // centro dell'IQ: solo per i ricevitori che accorda il programma (SDRplay diretto, TRX-duo / HPSDR)
            var iqOnVfo = new CheckBox { IsChecked = s.IqCenterMode == 1, Content = Lang.T("proprio sul VFO (centro IQ = frequenza mostrata dalla radio)", "exactly on the VFO (IQ centre = frequency shown by the radio)") };
            var iqFixed = new CheckBox { IsChecked = s.IqCenterMode == 2, Content = Lang.T("fisso, a", "fixed, at") };
            var iqFixedKhz = new NumericUpDown { Value = s.IqFixedCenterHz > 0 ? s.IqFixedCenterHz / 1000m : null, Minimum = 0, Maximum = 60000, Increment = 1, FormatString = "0.000", Width = 150, Margin = new Thickness(6, 0) };
            var iqFixedRow = new StackPanel { Orientation = Orientation.Horizontal };
            iqFixedRow.Children.Add(iqFixed); iqFixedRow.Children.Add(iqFixedKhz);
            iqFixedRow.Children.Add(new TextBlock { Text = "kHz", VerticalAlignment = VerticalAlignment.Center });
            var iqCenterBox = new StackPanel { Spacing = 2 };
            iqCenterBox.Children.Add(iqOnVfo); iqCenterBox.Children.Add(iqFixedRow);
            iqCenterBox.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.Gray, MaxWidth = 480, HorizontalAlignment = HorizontalAlignment.Left,
                Text = Lang.T("Nessuna spunta: l'SDR segue il VFO lontano dalla riga del continuo e si sposta solo quando il VFO esce dalla banda. «Sul VFO»: il centro è sempre la frequenza mostrata; a ogni cambio di frequenza l'SDR si sposta e lo skimmer tiene le stazioni ancora in banda. «Fisso»: l'SDR resta sulla frequenza scritta (LO fisso per CW Skimmer / HDSDR); DEC SDR lavora finché il VFO è entro ±45 % della larghezza dell'IQ, poi si torna all'audio della radio e il tasto lo dice. Con un RSP attenzione alla riga del continuo proprio al centro.",
                    "No tick: the SDR follows the VFO away from the DC line and moves only when the VFO leaves the band. \"On the VFO\": the centre is always the frequency shown; at every frequency change the SDR moves too and the skimmer keeps the stations still in the band. \"Fixed\": the SDR stays on the frequency written (fixed LO for CW Skimmer / HDSDR); DEC SDR works while the VFO is within ±45 % of the IQ width, then the radio audio is used and the button says so. With an RSP mind the DC line right at the centre."),
            });
            iqOnVfo.IsCheckedChanged += (_, _) => { if (iqOnVfo.IsChecked == true) iqFixed.IsChecked = false; };
            iqFixed.IsCheckedChanged += (_, _) => { if (iqFixed.IsChecked == true) iqOnVfo.IsChecked = false; };
            var iqCenter = Add(Lang.T("Centro IQ", "IQ centre"), iqCenterBox);
            labels[iqCenter].VerticalAlignment = VerticalAlignment.Top;
            void ShowCenter() => SetRowVisible(iqCenter, radio.SelectedIndex == 4 && yIq.SelectedIndex is (1 or 3));
            radio.SelectionChanged += (_, _) => ShowCenter();
            yIq.SelectionChanged += (_, _) => ShowCenter();
            ShowCenter();
            Head(Lang.T("Trasmissione CW", "CW transmit", "Transmisión CW", "Émission CW", "Передача CW", "CW-Senden"));
            var ptt = Add(Lang.T("Ritardo PTT → CW (ms)", "PTT → CW delay (ms)", "Retardo PTT → CW (ms)", "Délai PTT → CW (ms)", "Задержка PTT → CW (мс)", "Verzögerung PTT → CW (ms)"), Num(s.PttDelayMs, 0, 1000, 5));

            Tab("log");
            Head("Log QSO (Log4OM)");
            var logUdp = Add(Lang.T("Invio UDP", "UDP send", "Envío UDP", "Envoi UDP", "Передача по UDP", "UDP-Versand"), new CheckBox { IsChecked = s.LogUdpOn, Content = Lang.T("manda il QSO al programma di log", "send the QSO to the logging program", "enviar el QSO al programa de log", "envoyer le QSO au logiciel de log", "отправлять связь в аппаратный журнал", "QSO an das Logprogramm senden") });
            var logFmt = Add(Lang.T("Formato", "Format", "Formato", "Format", "Формат", "Format"), new ComboBox { ItemsSource = new[] { Lang.T("come WSJT-X/JTDX (Logged ADIF)", "like WSJT-X/JTDX (Logged ADIF)", "como WSJT-X/JTDX (Logged ADIF)", "comme WSJT-X/JTDX (Logged ADIF)", "как WSJT-X/JTDX (Logged ADIF)", "wie WSJT-X/JTDX (Logged ADIF)"), Lang.T("come WSJT-X (QSO Logged)", "like WSJT-X (QSO Logged)", "como WSJT-X (QSO Logged)", "comme WSJT-X (QSO Logged)", "как WSJT-X (QSO Logged)", "wie WSJT-X (QSO Logged)"), Lang.T("ADIF in testo", "plain ADIF text", "texto ADIF simple", "texte ADIF simple", "простой текст ADIF", "reiner ADIF-Text") }, SelectedIndex = s.LogFormat });
            ToolTip.SetTip(logFmt, Lang.T("Come WSJT-X/JTDX: va bene la connessione UDP in ingresso di Log4OM che già usi per JTDX (tipo JT_MESSAGE, di solito porta 2237). ", "Like WSJT-X/JTDX: works with the Log4OM inbound UDP connection you already use for JTDX (type JT_MESSAGE, usually port 2237). ", "Como WSJT-X/JTDX: funciona con la conexión UDP de entrada de Log4OM que ya usas para JTDX (tipo JT_MESSAGE, normalmente puerto 2237). ", "Comme WSJT-X/JTDX : fonctionne avec la connexion UDP entrante de Log4OM que vous utilisez déjà pour JTDX (type JT_MESSAGE, port habituel 2237). ", "Как WSJT-X/JTDX: работает с входящим UDP-подключением Log4OM, которое вы уже используете для JTDX (тип JT_MESSAGE, обычно порт 2237). ", "Wie WSJT-X/JTDX: funktioniert mit der eingehenden UDP-Verbindung von Log4OM, die du schon für JTDX nutzt (Typ JT_MESSAGE, meist Port 2237). ") +
                Lang.T("ADIF in testo: serve una connessione di tipo ADIF_MESSAGE (per esempio sulla porta 2333)", "Plain ADIF text: needs a connection of type ADIF_MESSAGE (for example on port 2333)", "Texto ADIF simple: necesita una conexión de tipo ADIF_MESSAGE (por ejemplo en el puerto 2333)", "Texte ADIF simple : nécessite une connexion de type ADIF_MESSAGE (par exemple sur le port 2333)", "Простой текст ADIF: нужно подключение типа ADIF_MESSAGE (например, на порту 2333)", "Reiner ADIF-Text: braucht eine Verbindung vom Typ ADIF_MESSAGE (zum Beispiel auf Port 2333)"));
            var logHost = Add(Lang.T("Indirizzo", "Address", "Dirección", "Adresse", "Адрес", "Adresse"), new TextBox { Text = s.LogUdpHost });
            var logPort = Add(Lang.T("Porta UDP", "UDP port", "Puerto UDP", "Port UDP", "UDP-порт", "UDP-Port"), Num(s.LogUdpPort, 1, 65535, 1));
            var l4Call = Add(Lang.T("Nominativo in Log4OM", "Callsign in Log4OM"), new CheckBox { IsChecked = s.Log4OmCallOn, Content = Lang.T("al QSY e quando lo scrivi, compare nella finestra di Log4OM", "on QSY and as you type it, it appears in the Log4OM entry window") });
            ToolTip.SetTip(l4Call, Lang.T("Usa il «Remote control» di Log4OM (UDP, porta 2241 di serie): in Log4OM dev'essere attivo, sulla stessa porta. Se il nominativo in Log4OM l'hai scritto tu a mano, Log4OM non lo cambia",
                "Uses the Log4OM «Remote control» (UDP, port 2241 by default): it must be enabled in Log4OM, on the same port. If you typed the callsign in Log4OM by hand, Log4OM keeps it"));
            var l4Port = Add(Lang.T("Porta Remote control", "Remote control port"), Num(s.Log4OmCallPort, 1, 65535, 1));
            var logFile = Add(Lang.T("File ADIF", "ADIF file", "Archivo ADIF", "Fichier ADIF", "Файл ADIF", "ADIF-Datei"), new TextBox { Text = s.LogFile, Watermark = Lang.T($"Documenti › {HfSunSdr.Brand.Name} › {HfSunSdr.Brand.AdiFile}", $"Documents › {HfSunSdr.Brand.Name} › {HfSunSdr.Brand.AdiFile}", $"Documentos › {HfSunSdr.Brand.Name} › {HfSunSdr.Brand.AdiFile}", $"Documents › {HfSunSdr.Brand.Name} › {HfSunSdr.Brand.AdiFile}", $"Документы › {HfSunSdr.Brand.Name} › {HfSunSdr.Brand.AdiFile}", $"Dokumente › {HfSunSdr.Brand.Name} › {HfSunSdr.Brand.AdiFile}") });
            ToolTip.SetTip(logFile, Lang.T("Ogni QSO si aggiunge anche a questo file: si importa in qualunque log se l'invio UDP non è arrivato", "Every QSO is also appended to this file: any logger can import it if the UDP send did not arrive", "Cada QSO se añade también a este archivo: cualquier programa de log puede importarlo si el envío UDP no ha llegado", "Chaque QSO est aussi ajouté à ce fichier : n'importe quel logiciel de log peut l'importer si l'envoi UDP n'est pas arrivé", "Каждая связь также дописывается в этот файл: любая программа-журнал может его импортировать, если UDP не дошёл", "Jedes QSO wird auch an diese Datei angehängt: jedes Logprogramm kann sie importieren, falls der UDP-Versand nicht angekommen ist"));
            ToolTip.SetTip(ptt, Lang.T("Attesa tra il passaggio in trasmissione e il primo segno CW, per dare tempo ai relè di amplificatore e antenna (" + (s.IsYaesu ? "FTDX10: vale con DTR/RTS; con il keyer della radio conta il break-in della radio" : s.IsFlex ? "su un Flex si regola in SmartSDR: Settings › Radio Setup › TX › TX Delay" : "CW_MACROS_DELAY di ExpertSDR3") + ")", "Wait between switching to transmit and the first CW element, to give amplifier and antenna relays time (" + (s.IsYaesu ? "FTDX10: applies with DTR/RTS; with the radio keyer the radio break-in counts" : s.IsFlex ? "on a Flex it is set in SmartSDR: Settings › Radio Setup › TX › TX Delay" : "ExpertSDR3 CW_MACROS_DELAY") + ")", "Espera entre el paso a transmisión y el primer signo CW, para dar tiempo a los relés del amplificador y de la antena (" + (s.IsYaesu ? "FTDX10: applies with DTR/RTS; with the radio keyer the radio break-in counts" : s.IsFlex ? "en una Flex se ajusta en SmartSDR: Settings › Radio Setup › TX › TX Delay" : "CW_MACROS_DELAY de ExpertSDR3") + ")", "Attente entre le passage en émission et le premier signe CW, pour laisser le temps aux relais de l'amplificateur et de l'antenne (" + (s.IsYaesu ? "FTDX10: applies with DTR/RTS; with the radio keyer the radio break-in counts" : s.IsFlex ? "sur une Flex il se règle dans SmartSDR : Settings › Radio Setup › TX › TX Delay" : "CW_MACROS_DELAY d'ExpertSDR3") + ")", "Пауза между переходом на передачу и первым знаком CW, чтобы успели сработать реле усилителя и антенны (" + (s.IsYaesu ? "FTDX10: applies with DTR/RTS; with the radio keyer the radio break-in counts" : s.IsFlex ? "на Flex настраивается в SmartSDR: Settings › Radio Setup › TX › TX Delay" : "CW_MACROS_DELAY в ExpertSDR3") + ")", "Wartezeit zwischen dem Umschalten auf Senden und dem ersten CW-Zeichen, damit die Relais von Endstufe und Antenne Zeit haben (" + (s.IsYaesu ? "FTDX10: applies with DTR/RTS; with the radio keyer the radio break-in counts" : s.IsFlex ? "beim Flex wird das in SmartSDR eingestellt: Settings › Radio Setup › TX › TX Delay" : "CW_MACROS_DELAY von ExpertSDR3") + ")"));

            Tab("decode");
            Head(Lang.T("Decodificatore", "Decoder", "Decodificador", "Décodeur", "Декодер", "Decoder"));
            var deep = Add(Lang.T("Motore", "Engine", "Motor", "Moteur", "Движок", "Engine"), new CheckBox { IsChecked = s.UseDeep, Content = Lang.T("DeepCW, rete neurale (se no: classico)", "DeepCW neural network (otherwise: classic)", "Red neuronal DeepCW (si no: clásico)", "Réseau neuronal DeepCW (sinon : classique)", "Нейросеть DeepCW (иначе: классический)", "Neuronales Netz DeepCW (sonst: klassisch)") });
            ToolTip.SetTip(deep, Lang.T("DeepCW sbaglia molto meno con rumore, QSB e stazioni vicine; il testo arriva con circa 2 secondi di ritardo", "DeepCW makes far fewer errors with noise, QSB and nearby stations; the text arrives about 2 seconds late", "DeepCW comete muchos menos errores con ruido, QSB y estaciones cercanas; el texto llega unos 2 segundos más tarde", "DeepCW fait beaucoup moins d'erreurs avec le bruit, le QSB et les stations proches ; le texte arrive environ 2 secondes plus tard", "DeepCW делает гораздо меньше ошибок при шумах, QSB и близких станциях; текст появляется примерно на 2 секунды позже", "DeepCW macht bei Rauschen, QSB und nahen Stationen viel weniger Fehler; der Text kommt etwa 2 Sekunden später"));
            var autoPitch = Add(Lang.T("Pitch dalla radio", "Pitch from the radio", "Tono desde la radio", "Tonalité de la radio", "Тон от трансивера", "Tonhöhe vom Funkgerät"), new CheckBox { IsChecked = s.AutoPitch, Content = s.IsYaesu ? Lang.T("dal pitch CW del FTDX10 (KP)", "from the FTDX10 CW pitch (KP)") : s.IsFlex ? Lang.T("dal pitch CW di SmartSDR", "from the SmartSDR CW pitch", "del tono CW de SmartSDR", "depuis la tonalité CW de SmartSDR", "по тону CW в SmartSDR", "aus der CW-Tonhöhe von SmartSDR") : Lang.T("dal filtro di ricezione di ExpertSDR3", "from the ExpertSDR3 receive filter", "del filtro de recepción de ExpertSDR3", "depuis le filtre de réception d'ExpertSDR3", "по фильтру приёма ExpertSDR3", "aus dem Empfangsfilter von ExpertSDR3") });
            var pitch = Add("Pitch CW (Hz)", Num(s.PitchHz, 200, 1500, 10));
            var track = Add(Lang.T("Aggancio automatico", "Automatic lock", "Enganche automático", "Accrochage automatique", "Автозахват", "Automatisch einrasten"), new CheckBox { IsChecked = s.AutoTrack, Content = Lang.T("segue il segnale vicino al pitch", "follows the signal near the pitch", "sigue la señal cerca del tono", "suit le signal proche de la tonalité", "следит за сигналом возле тона", "folgt dem Signal nahe der Tonhöhe") });
            var thr = Add(Lang.T("Soglia (classico, 0,25–0,75)", "Threshold (classic, 0.25–0.75)", "Umbral (clásico, 0,25–0,75)", "Seuil (classique, 0,25–0,75)", "Порог (классический, 0,25–0,75)", "Schwelle (klassisch, 0,25–0,75)"), Num(s.Threshold, 0.25, 0.75, 0.05, "0.00"));
            var afc = Add(Lang.T("Autocentratura (AFC)", "Auto-centering (AFC)", "Centrado automático (AFC)", "Centrage automatique (AFC)", "Автоподстройка (AFC)", "Automatisch zentrieren (AFC)"), new CheckBox { IsChecked = s.AutoCenter, Content = Lang.T("sposta il VFO per tenere il segnale sul pitch (spenta: il decodificatore insegue da solo)", "moves the VFO to keep the signal on the pitch (off: the decoder follows by itself)", "mueve el VFO para mantener la señal en el tono (desactivado: el decodificador la sigue por sí solo)", "déplace le VFO pour garder le signal sur la tonalité (désactivé : le décodeur suit tout seul)", "сдвигает VFO, чтобы держать сигнал на тоне (выкл.: декодер следит сам)", "verschiebt den VFO, um das Signal auf der Tonhöhe zu halten (aus: der Decoder folgt selbst)") });
            var wpm = Add(Lang.T("Velocità RX fissa (classico)", "Fixed RX speed (classic)", "Velocidad RX fija (clásico)", "Vitesse RX fixe (classique)", "Фиксированная скорость RX (классический)", "Feste RX-Geschwindigkeit (klassisch)"), Num(s.FixedRxWpm, 0, 60, 1));
            ToolTip.SetTip(wpm, Lang.T("Solo per il decodificatore classico; 0 = automatica. DeepCW trova la velocità da solo", "Classic decoder only; 0 = automatic. DeepCW finds the speed by itself", "Solo decodificador clásico; 0 = automático. DeepCW encuentra la velocidad por sí solo", "Décodeur classique seulement ; 0 = automatique. DeepCW trouve la vitesse tout seul", "Только классический декодер; 0 = автоматически. DeepCW сам определяет скорость", "Nur klassischer Decoder; 0 = automatisch. DeepCW findet das Tempo selbst"));
            Tab("look");
            Head(Lang.T("Cascata e zoom", "Waterfall and zoom", "Cascada y zoom", "Cascade et zoom", "Водопад и масштаб", "Wasserfall und Zoom"));
            var inten = Add(Lang.T("Intensità cascata", "Waterfall intensity", "Intensidad de la cascada", "Intensité de la cascade", "Яркость водопада", "Helligkeit des Wasserfalls"), new Slider { Minimum = 0, Maximum = 100, Value = s.Intensity });
            ToolTip.SetTip(inten, Lang.T("Anche con Ctrl + rotella sulla cascata; la rotella da sola cambia la velocità", "Also with Ctrl + wheel on the waterfall; the wheel alone changes the speed", "También con Ctrl + rueda sobre la cascada; la rueda sola cambia la velocidad", "Aussi avec Ctrl + molette sur la cascade ; la molette seule change la vitesse", "Также Ctrl + колесо на водопаде; само колесо меняет скорость", "Auch mit Strg + Mausrad auf dem Wasserfall; das Mausrad allein ändert die Geschwindigkeit"));
            var white = Add(Lang.T("Bianco dei segnali forti", "White of strong signals", "Blanco de las señales fuertes", "Blanc des signaux forts", "Белый у сильных сигналов", "Weiß starker Signale"), new Slider { Minimum = 0, Maximum = 100, Value = s.WaterfallWhite });
            ToolTip.SetTip(white, Lang.T("A sinistra i segnali fortissimi restano verdi e non abbagliano; anche con Maiusc + rotella sulla cascata", "To the left very strong signals stay green and do not dazzle; also with Shift + wheel on the waterfall", "Hacia la izquierda las señales muy fuertes se quedan verdes y no deslumbran; también con Mayús + rueda sobre la cascada", "Vers la gauche les signaux très forts restent verts et n'éblouissent pas ; aussi avec Maj + molette sur la cascade", "Влево — очень сильные сигналы остаются зелёными и не слепят; также Shift + колесо на водопаде", "Nach links bleiben sehr starke Signale grün und blenden nicht; auch mit Umschalt + Mausrad auf dem Wasserfall"));
            var zoom = Add(Lang.T("Zoom interfaccia", "Interface zoom", "Zoom de la interfaz", "Zoom de l'interface", "Масштаб интерфейса", "Zoom der Oberfläche"), new ComboBox { ItemsSource = new[] { Lang.T("Automatico", "Automatic", "Automático", "Automatique", "Автоматически", "Automatisch"), "100 %", "125 %", "150 %", "175 %", "200 %", "250 %" }, SelectedIndex = s.UiScale switch { <= 0 => 0, < 1.13 => 1, < 1.38 => 2, < 1.63 => 3, < 1.88 => 4, < 2.25 => 5, _ => 6 } });
            ToolTip.SetTip(zoom, Lang.T("Per gli schermi grandi ad alta risoluzione; anche con Ctrl + «+», Ctrl + «−» e Ctrl + 0", "For large high-resolution screens; also with Ctrl + \"+\", Ctrl + \"−\" and Ctrl + 0", "Para pantallas grandes de alta resolución; también con Ctrl + «+», Ctrl + «−» y Ctrl + 0", "Pour les grands écrans haute résolution ; aussi avec Ctrl + «+», Ctrl + «−» et Ctrl + 0", "Для больших экранов высокого разрешения; также Ctrl + «+», Ctrl + «−» и Ctrl + 0", "Für große, hochauflösende Bildschirme; auch mit Strg + «+», Strg + «−» und Strg + 0"));

            // colori a scelta: un quadratino del colore e il nome; un colore fuori elenco resta come «attuale»
            ComboBox ColorBox(uint current, (string name, uint argb)[]? palette = null)
            {
                var list = new List<(string name, uint argb)>(palette ?? Palette);
                int idx = list.FindIndex(x => (x.argb | 0xFF000000u) == (current | 0xFF000000u));
                if (idx < 0) { list.Add((Lang.T("attuale", "current", "actual", "actuel", "текущий", "aktuell"), current)); idx = list.Count - 1; }
                var items = new List<Control>();
                foreach (var (name, argb) in list)
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Tag = argb };
                    row.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromUInt32(argb | 0xFF000000u)), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) });
                    row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
                    items.Add(row);
                }
                return new ComboBox { ItemsSource = items, SelectedIndex = idx, MinWidth = 170 };
            }
            static uint ColorOf(ComboBox c, uint fallback) => c.SelectedItem is Control { Tag: uint v } ? v : fallback;

            Head(Lang.T("Aspetto del testo", "Text appearance", "Aspecto del texto", "Aspect du texte", "Вид текста", "Textdarstellung"));
            var fonts = new List<string> { Lang.T("Predefinito (monospazio)", "Default (monospace)", "Predeterminada (monoespaciada)", "Par défaut (à chasse fixe)", "По умолчанию (моноширинный)", "Standard (Festbreite)") };
            try { foreach (var ff in Avalonia.Media.FontManager.Current.SystemFonts) fonts.Add(ff.Name); } catch { }
            fonts = fonts.Take(1).Concat(fonts.Skip(1).Distinct().OrderBy(x => x, StringComparer.OrdinalIgnoreCase)).ToList();
            int fi = string.IsNullOrWhiteSpace(s.TextFont) ? 0 : fonts.FindIndex(x => string.Equals(x, s.TextFont, StringComparison.OrdinalIgnoreCase));
            if (fi < 0) { fonts.Add(s.TextFont); fi = fonts.Count - 1; }
            var font = Add(Lang.T("Carattere", "Font", "Fuente", "Police", "Шрифт", "Schriftart"), new ComboBox { ItemsSource = fonts, SelectedIndex = fi, MaxDropDownHeight = 400 });
            ToolTip.SetTip(font, Lang.T("Per il testo decodificato, l'elenco dello skimmer, i tasti delle macro e la casella di trasmissione. Un carattere monospazio tiene allineate le colonne", "For the decoded text, the skimmer list, the macro buttons and the transmit box. A monospaced font keeps the columns aligned", "Para el texto decodificado, la lista del skimmer, los botones de las macros y la casilla de transmisión. Una fuente monoespaciada mantiene las columnas alineadas", "Pour le texte décodé, la liste du skimmer, les boutons des macros et la case d'émission. Une police à chasse fixe garde les colonnes alignées", "Для декодированного текста, списка скиммера, кнопок макросов и поля передачи. Моноширинный шрифт держит колонки ровными", "Für den dekodierten Text, die Skimmer-Liste, die Makrotasten und das Sendefeld. Eine Festbreitenschrift hält die Spalten bündig"));
            var decSize = Add(Lang.T("Dimensione decodifica", "Decode size", "Tamaño decodificación", "Taille décodage", "Размер декодера", "Größe Dekodierung"), Num(s.DecodeFontSize, 8, 48, 1));
            var skimSize = Add(Lang.T("Dimensione skimmer", "Skimmer size", "Tamaño skimmer", "Taille skimmer", "Размер скиммера", "Größe Skimmer"), Num(s.SkimFontSize, 8, 36, 1));
            var macroSize = Add(Lang.T("Dimensione tasti macro", "Macro button size", "Tamaño botones macro", "Taille boutons macro", "Размер кнопок макросов", "Größe Makrotasten"), Num(s.MacroFontSize, 8, 28, 1));
            var textColor = Add(Lang.T("Colore del testo", "Text colour", "Color del texto", "Couleur du texte", "Цвет текста", "Textfarbe"), ColorBox(s.TextColor));
            ToolTip.SetTip(textColor, Lang.T("Testo decodificato e testo dell'elenco dello skimmer", "Decoded text and the text in the skimmer list", "Texto decodificado y texto de la lista del skimmer", "Texte décodé et texte de la liste du skimmer", "Декодированный текст и текст в списке скиммера", "Dekodierter Text und Text in der Skimmer-Liste"));
            var bgColor = Add(Lang.T("Colore dello sfondo", "Background colour", "Color de fondo", "Couleur de fond", "Цвет фона", "Hintergrundfarbe"), ColorBox(s.BackgroundColor, BackPalette));
            ToolTip.SetTip(bgColor, Lang.T("Sfondo della finestra quando è opaca (di serie nero). Con il tasto ◐ lo sfondo diventa trasparente", "Window background when it is opaque (black by default). With the ◐ button the background becomes transparent", "Fondo de la ventana cuando es opaca (negro por defecto). Con el botón ◐ el fondo se vuelve transparente", "Fond de la fenêtre quand elle est opaque (noir par défaut). Avec le bouton ◐ le fond devient transparent", "Фон окна, когда оно непрозрачное (по умолчанию чёрный). Кнопкой ◐ фон становится прозрачным", "Fensterhintergrund, wenn es deckend ist (standardmäßig schwarz). Mit der Taste ◐ wird der Hintergrund durchsichtig"));
            var bigText = Add(Lang.T("Testo grande", "Large text", "Texto grande", "Grand texte", "Крупный текст", "Großer Text"), new CheckBox { IsChecked = s.BigText, Content = Lang.T("testo, lettere e nominativi più grandi", "larger text, letters and callsigns", "texto, letras e indicativos más grandes", "texte, lettres et indicatifs plus grands", "крупнее текст, буквы и позывные", "größerer Text, Buchstaben und Rufzeichen") });
            ToolTip.SetTip(bigText, Lang.T("Una sola scelta per chi vede poco o tiene il monitor lontano: lettere sotto la cascata e nominativi più grandi (in grassetto), cascata più alta, testo decodificato almeno a 22 punti e skimmer almeno a 16. Toglila per tornare alle dimensioni scelte sopra", "One switch for those who see poorly or sit far from the monitor: larger letters under the waterfall and larger callsigns (bold), taller waterfall, decoded text at least 22 points and skimmer at least 16. Untick it to go back to the sizes chosen above", "Un solo interruptor para quien ve poco o está lejos del monitor: letras más grandes bajo la cascada e indicativos más grandes (en negrita), cascada más alta, texto decodificado de al menos 22 puntos y skimmer de al menos 16. Desmárcalo para volver a los tamaños elegidos arriba", "Un seul interrupteur pour ceux qui voient mal ou sont loin de l'écran : lettres plus grandes sous la cascade et indicatifs plus grands (en gras), cascade plus haute, texte décodé d'au moins 22 points et skimmer d'au moins 16. Décochez pour revenir aux tailles choisies ci-dessus", "Один переключатель для тех, кто плохо видит или сидит далеко от монитора: крупнее буквы под водопадом и позывные (жирные), выше водопад, декодированный текст не меньше 22 пунктов и скиммер не меньше 16. Снимите отметку, чтобы вернуть размеры, выбранные выше", "Ein Schalter für alle, die schlecht sehen oder weit vom Bildschirm sitzen: größere Buchstaben unter dem Wasserfall und größere Rufzeichen (fett), höherer Wasserfall, dekodierter Text mindestens 22 Punkt und Skimmer mindestens 16. Abhaken, um zu den oben gewählten Größen zurückzukehren"));

            Head(Lang.T("Nominativi già collegati", "Callsigns already worked", "Indicativos ya trabajados", "Indicatifs déjà contactés", "Уже сработанные позывные", "Schon gearbeitete Rufzeichen"));
            var workedOn = Add(Lang.T("Colori dal mio log", "Colours from my log", "Colores según mi log", "Couleurs selon mon log", "Цвета по моему журналу", "Farben aus meinem Log"), new CheckBox { IsChecked = s.WorkedColorsOn, Content = Lang.T($"usa {HfSunSdr.Brand.AdiFile}", $"use {HfSunSdr.Brand.AdiFile}", $"usar {HfSunSdr.Brand.AdiFile}", $"utiliser {HfSunSdr.Brand.AdiFile}", $"использовать {HfSunSdr.Brand.AdiFile}", $"{HfSunSdr.Brand.AdiFile} verwenden") });
            ToolTip.SetTip(workedOn, Lang.T($"{HfSunSdr.Brand.Name} legge una volta sola, all'avvio, il suo file dei QSO ({HfSunSdr.Brand.AdiFile}, quello di Log QSO) e lo tiene in memoria; ogni QSO registrato si aggiunge subito. Non legge i log di altri programmi e non rallenta la decodifica", $"{HfSunSdr.Brand.Name} reads its own QSO file ({HfSunSdr.Brand.AdiFile}, the Log QSO one) once at startup and keeps it in memory; every QSO you log is added at once. It does not read other programs' logs and does not slow down decoding", $"{HfSunSdr.Brand.Name} lee su propio archivo de QSO ({HfSunSdr.Brand.AdiFile}, el de Log QSO) una vez al arrancar y lo mantiene en memoria; cada QSO que registras se añade enseguida. No lee los logs de otros programas y no ralentiza la decodificación", $"{HfSunSdr.Brand.Name} lit son propre fichier de QSO ({HfSunSdr.Brand.AdiFile}, celui de Log QSO) une fois au démarrage et le garde en mémoire ; chaque QSO enregistré y est ajouté tout de suite. Il ne lit pas les logs des autres programmes et ne ralentit pas le décodage", $"{HfSunSdr.Brand.Name} читает свой файл связей ({HfSunSdr.Brand.AdiFile}, от Log QSO) один раз при запуске и держит его в памяти; каждая записанная связь добавляется сразу. Журналы других программ он не читает и декодирование не замедляет", $"{HfSunSdr.Brand.Name} liest seine eigene QSO-Datei ({HfSunSdr.Brand.AdiFile}, die von Log QSO) einmal beim Start und behält sie im Speicher; jedes geloggte QSO kommt sofort dazu. Logs anderer Programme liest es nicht, und die Dekodierung wird nicht langsamer"));
            var newColor = Add(Lang.T("Mai collegato", "Never worked", "Nunca trabajado", "Jamais contacté", "Ещё не сработан", "Nie gearbeitet"), ColorBox(s.WorkedNewColor));
            var bandColor = Add(Lang.T("Collegato su altra banda", "Worked on another band", "Trabajado en otra banda", "Contacté sur une autre bande", "Сработан на другом диапазоне", "Auf anderem Band gearbeitet"), ColorBox(s.WorkedBandColor));
            var dupeColor = Add(Lang.T("Doppio (questa banda)", "Dupe (this band)", "Duplicado (esta banda)", "Doublon (cette bande)", "Повтор (этот диапазон)", "Dupe (dieses Band)"), ColorBox(s.WorkedDupeColor));
            // i colori si vedono subito sulla finestra principale; Annulla (o la chiusura senza Salva) rimette quelli di prima
            var origColors = (s.TextColor, s.BackgroundColor, s.WorkedNewColor, s.WorkedBandColor, s.WorkedDupeColor);
            void Live()
            {
                s.TextColor = ColorOf(textColor, s.TextColor);
                s.BackgroundColor = ColorOf(bgColor, s.BackgroundColor);
                s.WorkedNewColor = ColorOf(newColor, s.WorkedNewColor);
                s.WorkedBandColor = ColorOf(bandColor, s.WorkedBandColor);
                s.WorkedDupeColor = ColorOf(dupeColor, s.WorkedDupeColor);
                LivePreview?.Invoke();
            }
            foreach (var cb in new[] { textColor, bgColor, newColor, bandColor, dupeColor }) cb.SelectionChanged += (_, _) => Live();
            bool saved = false;
            Closed += (_, _) =>
            {
                if (saved) return;
                (s.TextColor, s.BackgroundColor, s.WorkedNewColor, s.WorkedBandColor, s.WorkedDupeColor) = origColors;
                LivePreview?.Invoke();
            };

            Tab("skim");
            Head(Lang.T("Skimmer (flusso IQ)", "Skimmer (IQ stream)", "Skimmer (flujo IQ)", "Skimmer (flux IQ)", "Скиммер (поток IQ)", "Skimmer (IQ-Stream)"));
            var iq = Add(Lang.T("Larghezza di banda", "Bandwidth", "Ancho de banda", "Largeur de bande", "Полоса", "Bandbreite"), new ComboBox { ItemsSource = new[] { "48 kHz", "96 kHz", "192 kHz" }, SelectedIndex = s.IqRate switch { 48000 => 0, 192000 => 2, _ => 1 } });
            var det = Add(Lang.T("Soglia di rilevamento (dB)", "Detection threshold (dB)", "Umbral de detección (dB)", "Seuil de détection (dB)", "Порог обнаружения (дБ)", "Erkennungsschwelle (dB)"), Num(s.SkimmerDetectDb, 4, 20, 1));
            var keep = Add(Lang.T("Resta nella lista (s)", "Stays in the list (s)", "Permanece en la lista (s)", "Reste dans la liste (s)", "Остаётся в списке (с)", "Bleibt in der Liste (s)"), Num(s.SkimmerKeepSeconds, 10, 300, 5));
            ToolTip.SetTip(keep, Lang.T("Per quanti secondi un segnale resta nella lista dello skimmer dopo che ha smesso di trasmettere (da 10 s a 5 minuti; di serie 30 s)", "How many seconds a signal stays in the skimmer list after it stops transmitting (10 s to 5 minutes; default 30 s)", "Cuántos segundos permanece una señal en la lista del skimmer después de dejar de transmitir (de 10 s a 5 minutos; por defecto 30 s)", "Combien de secondes un signal reste dans la liste du skimmer après avoir cessé d'émettre (de 10 s à 5 minutes ; par défaut 30 s)", "Сколько секунд сигнал остаётся в списке скиммера после окончания передачи (от 10 с до 5 минут; по умолчанию 30 с)", "Wie viele Sekunden ein Signal in der Skimmer-Liste bleibt, nachdem es aufgehört hat zu senden (10 s bis 5 Minuten; Standard 30 s)"));
            var deepN = Add(Lang.T("Segnali con DeepCW", "Signals with DeepCW", "Señales con DeepCW", "Signaux avec DeepCW", "Сигналы через DeepCW", "Signale mit DeepCW"), Num(s.SkimmerDeepChannels, 0, 200, 4));
            ToolTip.SetTip(deepN, Lang.T("I segnali più forti dello skimmer decodificati con la rete neurale; ognuno costa circa lo 0,6 % di un core (i calcoli si dividono sui core del PC)", "The strongest skimmer signals decoded with the neural network; each costs about 0.6 % of one core (the work is spread over the PC cores)", "Las señales más fuertes del skimmer decodificadas con la red neuronal; cada una cuesta alrededor del 0,6 % de un núcleo (el trabajo se reparte entre los núcleos del PC)", "Les signaux les plus forts du skimmer décodés avec le réseau neuronal ; chacun coûte environ 0,6 % d'un cœur (le travail est réparti sur les cœurs du PC)", "Самые сильные сигналы скиммера декодируются нейросетью; каждый стоит около 0,6 % одного ядра (работа распределяется по ядрам ПК)", "Die stärksten Skimmer-Signale werden mit dem neuronalen Netz dekodiert; jedes kostet etwa 0,6 % eines Kerns (die Arbeit wird auf die Kerne des PCs verteilt)"));
            var autoDeep = Add(Lang.T("DeepCW automatico", "Automatic DeepCW"), new CheckBox { IsChecked = s.SkimAutoDeep, Content = Lang.T("meno segnali con DeepCW se il PC non tiene il passo", "fewer DeepCW signals when the PC cannot keep up") });
            ToolTip.SetTip(autoDeep, Lang.T("Se lo skimmer resta indietro rispetto al tempo reale, i segnali con DeepCW calano (fino a 8); quando il PC si libera tornano al numero scelto qui sopra. Il carico si vede nella barra dello skimmer",
                "If the skimmer falls behind real time, the DeepCW signals go down (to 8 at least); when the PC is free again they go back to the number chosen above. The load shows in the skimmer bar"));
            var cwSeg = Add(Lang.T("Solo segmenti CW", "CW segments only"), new CheckBox { IsChecked = s.SkimCwSegments, Content = Lang.T("cerca segnali solo nelle parti CW delle bande (IARU regione 1)", "looks for signals only in the CW parts of the bands (IARU Region 1)") });
            ToolTip.SetTip(cwSeg, Lang.T("160 m 1810–1838, 80 m 3500–3570, 60 m 5351,5–5354, 40 m 7000–7040, 30 m 10100–10130, 20 m 14000–14070, 17 m 18068–18095, 15 m 21000–21070, 12 m 24890–24915, 10 m 28000–28070, 6 m 50000–50100 kHz. FT8, SSB e balise non occupano lo skimmer. Nei contest CW si va spesso oltre: allora spegnila",
                "160 m 1810–1838, 80 m 3500–3570, 60 m 5351.5–5354, 40 m 7000–7040, 30 m 10100–10130, 20 m 14000–14070, 17 m 18068–18095, 15 m 21000–21070, 12 m 24890–24915, 10 m 28000–28070, 6 m 50000–50100 kHz. FT8, SSB and beacons do not load the skimmer. CW contests often go beyond: then turn it off"));
            var sdrSound = Add(Lang.T("Suono dall'SDR", "Sound from the SDR"), new CheckBox { IsChecked = s.SdrAudioOn, Content = Lang.T("si sente la stazione seguita sull'SDR (clic destro su una riga)", "the station followed on the SDR is heard (right-click a row)") });
            ToolTip.SetTip(sdrSound, Lang.T("Con «Segui sull'SDR» la stazione si sente anche dal PC, presa dal flusso IQ: la radio resta dov'è e continua a suonare dal suo altoparlante. Il tono è il pitch CW della radio",
                "With «Follow on the SDR» the station is also heard from the PC, taken from the IQ stream: the radio stays where it is and keeps playing from its own speaker. The tone is the radio CW pitch"));
            var outNames = new List<string> { Lang.T("(quella di Windows)", "(Windows default)") };
            outNames.AddRange(SoundOut.OutputNames());
            int outSel = Math.Max(0, outNames.IndexOf(s.SdrAudioDevice));
            var sdrOut = Add(Lang.T("Uscita audio", "Audio output"), new ComboBox { ItemsSource = outNames, SelectedIndex = outSel, MaxWidth = 320 });
            var sdrWidth = Add(Lang.T("Filtro (Hz)", "Filter (Hz)"), new ComboBox { ItemsSource = new[] { "250", "500", "1000" }, SelectedIndex = s.SdrAudioWidth switch { 250 => 0, 1000 => 2, _ => 1 } });
            var sdrVol = Add(Lang.T("Volume (%)", "Volume (%)"), Num(s.SdrAudioVolume, 0, 200, 5));
            var journal = Add(Lang.T("Giornale delle stazioni", "Station journal"), new CheckBox { IsChecked = s.SkimJournal, Content = Lang.T("un file per sessione in Documenti › CWKey › Skimmer", "one file per session in Documents › CWKey › Skimmer") });
            ToolTip.SetTip(journal, Lang.T("Una riga per ogni stazione trovata, nominativo, pausa, ripresa e uscita (con l'ultimo testo), con l'ora UTC: per ritrovare dopo chi c'era e dove. Clic destro su «Skimmer ON»: apri la cartella",
                "One line for every station found, callsign, pause, return and exit (with the last text), with UTC time: to find later who was there and where. Right-click «Skimmer ON»: open the folder"));
            var mir = Add(Lang.T("Spettro rovesciato", "Inverted spectrum", "Espectro invertido", "Spectre inversé", "Инвертированный спектр", "Invertiertes Spektrum"), new CheckBox { IsChecked = s.SkimmerMirror, Content = Lang.T("scambia I e Q", "swap I and Q", "intercambiar I y Q", "inverser I et Q", "поменять местами I и Q", "I und Q tauschen") });
            var moveDds = new CheckBox { IsChecked = s.MoveDdsCenter, Content = new StackPanel { Children = { new TextBlock { Text = Lang.T("Permetti a CWKey di spostare il centro del panorama", "Allow CWKey to move the panorama centre", "Permitir que CWKey mueva el centro del panorama", "Autoriser CWKey à déplacer le centre du panorama", "Разрешить CWKey сдвигать центр панорамы", "CWKey darf die Panoramamitte verschieben") }, new TextBlock { Text = Lang.T("Trascina la striscia con il mouse. Il VFO non cambia.", "Drag the strip with the mouse. The VFO does not change.", "Arrastra la franja con el ratón. El VFO no cambia.", "Faites glisser la bande avec la souris. Le VFO ne change pas.", "Перетащите полосу мышью. VFO не меняется.", "Streifen mit der Maus ziehen. Der VFO ändert sich nicht."), Foreground = Brushes.Gray, FontSize = 11 } } } };
            ToolTip.SetTip(moveDds, Lang.T("Solo SunSDR / ExpertSDR3. Spuntata: sulla striscia dello skimmer compare la manina; trascinando, CWKey chiede a ExpertSDR3 di spostare il centro del panorama (e dello skimmer). Un clic senza trascinare sposta ancora l'ascolto. Spenta: CWKey non tocca il panorama", "SunSDR / ExpertSDR3 only. Ticked: a hand appears on the skimmer strip; dragging, CWKey asks ExpertSDR3 to move the panorama (and skimmer) centre. A click without dragging still moves the listening frequency. Off: CWKey does not touch the panorama", "Solo SunSDR / ExpertSDR3. Marcada: en la franja del skimmer aparece la mano; al arrastrar, CWKey pide a ExpertSDR3 que mueva el centro del panorama. Un clic sin arrastrar sigue moviendo la escucha. Desmarcada: CWKey no toca el panorama", "SunSDR / ExpertSDR3 uniquement. Cochée : une main apparaît sur la bande du skimmer ; en glissant, CWKey demande à ExpertSDR3 de déplacer le centre du panorama. Un clic sans glisser déplace toujours l'écoute. Décochée : CWKey ne touche pas au panorama", "Только SunSDR / ExpertSDR3. Включено: на полосе скиммера появляется рука; при перетаскивании CWKey просит ExpertSDR3 сдвинуть центр панорамы. Щелчок без перетаскивания по-прежнему меняет частоту приёма. Выключено: CWKey не трогает панораму", "Nur SunSDR / ExpertSDR3. Aktiv: auf dem Skimmer-Streifen erscheint eine Hand; beim Ziehen bittet CWKey ExpertSDR3, die Panoramamitte zu verschieben. Ein Klick ohne Ziehen stellt weiter die Empfangsfrequenz ein. Aus: CWKey ändert das Panorama nicht"));
            if (!s.IsFlex && !s.IsIcom) Add(Lang.T("Centro di ExpertSDR3", "ExpertSDR3 centre", "Centro de ExpertSDR3", "Centre d'ExpertSDR3", "Центр ExpertSDR3", "ExpertSDR3-Mitte"), moveDds);
            string[] where = { Lang.T($"solo su {HfSunSdr.Brand.Name}", $"on {HfSunSdr.Brand.Name} only", $"solo en {HfSunSdr.Brand.Name}", $"sur {HfSunSdr.Brand.Name} seulement", $"только в {HfSunSdr.Brand.Name}", $"nur in {HfSunSdr.Brand.Name}"), Lang.T($"solo su {HfSunSdr.Brand.RadioApp}", $"on {HfSunSdr.Brand.RadioApp} only", $"solo en {HfSunSdr.Brand.RadioApp}", $"sur {HfSunSdr.Brand.RadioApp} seulement", $"только в {HfSunSdr.Brand.RadioApp}", $"nur in {HfSunSdr.Brand.RadioApp}"), Lang.T($"su {HfSunSdr.Brand.Name} ed {HfSunSdr.Brand.RadioApp}", $"on {HfSunSdr.Brand.Name} and {HfSunSdr.Brand.RadioApp}", $"en {HfSunSdr.Brand.Name} y {HfSunSdr.Brand.RadioApp}", $"sur {HfSunSdr.Brand.Name} et {HfSunSdr.Brand.RadioApp}", $"в {HfSunSdr.Brand.Name} и в {HfSunSdr.Brand.RadioApp}", $"in {HfSunSdr.Brand.Name} und {HfSunSdr.Brand.RadioApp}") };
            var spotsWhere = Add(Lang.T("Nominativi decodificati", "Decoded callsigns", "Indicativos decodificados", "Indicatifs décodés", "Декодированные позывные", "Dekodierte Rufzeichen"), new ComboBox { ItemsSource = where, SelectedIndex = s.SpotsWhere });
            ToolTip.SetTip(spotsWhere, Lang.T($"{HfSunSdr.Brand.Name}: in verde sulla cascata. {HfSunSdr.Brand.RadioApp}: spot verdi sul panorama della radio (via {HfSunSdr.Brand.Link})", $"{HfSunSdr.Brand.Name}: in green on the waterfall. {HfSunSdr.Brand.RadioApp}: green spots on the radio panorama (via {HfSunSdr.Brand.Link})", $"{HfSunSdr.Brand.Name}: en verde sobre la cascada. {HfSunSdr.Brand.RadioApp}: spots verdes en el panorama de la radio (vía {HfSunSdr.Brand.Link})", $"{HfSunSdr.Brand.Name} : en vert sur la cascade. {HfSunSdr.Brand.RadioApp} : spots verts sur le panorama de la radio (via {HfSunSdr.Brand.Link})", $"{HfSunSdr.Brand.Name}: зелёным на водопаде. {HfSunSdr.Brand.RadioApp}: зелёные споты на панораме трансивера (через {HfSunSdr.Brand.Link})", $"{HfSunSdr.Brand.Name}: grün auf dem Wasserfall. {HfSunSdr.Brand.RadioApp}: grüne Spots im Panorama des Funkgeräts (über {HfSunSdr.Brand.Link})"));
            var where599 = Add(Lang.T("Ultimo e penultimo 599", "Last and previous 599", "Último y penúltimo 599", "Dernier et avant-dernier 599", "Последний и предпоследний 599", "Letztes und vorletztes 599"), new ComboBox { ItemsSource = where, SelectedIndex = s.Where599 });
            ToolTip.SetTip(where599, Lang.T($"{HfSunSdr.Brand.Name}: frecce rossa e arancione nello skimmer. {HfSunSdr.Brand.RadioApp}: spot «599-NOMINATIVO» rosso e arancione sul panorama", $"{HfSunSdr.Brand.Name}: red and orange arrows in the skimmer. {HfSunSdr.Brand.RadioApp}: red and orange \"599-CALL\" spots on the panorama", $"{HfSunSdr.Brand.Name}: flechas roja y naranja en el skimmer. {HfSunSdr.Brand.RadioApp}: spots «599-INDICATIVO» rojo y naranja en el panorama", $"{HfSunSdr.Brand.Name} : flèches rouge et orange dans le skimmer. {HfSunSdr.Brand.RadioApp} : spots «599-INDICATIF» rouge et orange sur le panorama", $"{HfSunSdr.Brand.Name}: красная и оранжевая стрелки в скиммере. {HfSunSdr.Brand.RadioApp}: красный и оранжевый споты «599-ПОЗЫВНОЙ» на панораме", $"{HfSunSdr.Brand.Name}: roter und oranger Pfeil im Skimmer. {HfSunSdr.Brand.RadioApp}: rote und orange Spots «599-RUFZEICHEN» im Panorama"));
            var spotColor = Add(Lang.T($"Colore spot su {HfSunSdr.Brand.RadioApp}", $"Spot colour on {HfSunSdr.Brand.RadioApp}", $"Color de los spots en {HfSunSdr.Brand.RadioApp}", $"Couleur des spots sur {HfSunSdr.Brand.RadioApp}", $"Цвет спотов в {HfSunSdr.Brand.RadioApp}", $"Spotfarbe in {HfSunSdr.Brand.RadioApp}"), ColorBox(s.SpotColor));
            ToolTip.SetTip(spotColor, Lang.T($"Colore dei nominativi decodificati sul panorama di {HfSunSdr.Brand.RadioApp}. Carattere e dimensione li decide {HfSunSdr.Brand.RadioApp}", $"Colour of the decoded callsigns on the {HfSunSdr.Brand.RadioApp} panorama. Font and size are set by {HfSunSdr.Brand.RadioApp}", $"Color de los indicativos decodificados en el panorama de {HfSunSdr.Brand.RadioApp}. Fuente y tamaño los decide {HfSunSdr.Brand.RadioApp}", $"Couleur des indicatifs décodés sur le panorama de {HfSunSdr.Brand.RadioApp}. Police et taille sont décidées par {HfSunSdr.Brand.RadioApp}", $"Цвет декодированных позывных на панораме {HfSunSdr.Brand.RadioApp}. Шрифт и размер задаёт {HfSunSdr.Brand.RadioApp}", $"Farbe der dekodierten Rufzeichen im Panorama von {HfSunSdr.Brand.RadioApp}. Schriftart und Größe bestimmt {HfSunSdr.Brand.RadioApp}"));
            var last599Color = Add(Lang.T("Colore ultimo 599", "Last 599 colour", "Color último 599", "Couleur dernier 599", "Цвет последнего 599", "Farbe letztes 599"), ColorBox(s.Spot599LastColor));
            var prev599Color = Add(Lang.T("Colore penultimo 599", "Previous 599 colour", "Color penúltimo 599", "Couleur avant-dernier 599", "Цвет предпоследнего 599", "Farbe vorletztes 599"), ColorBox(s.Spot599PrevColor));
            var spotOn = Add(Lang.T("Spot ai programmi di log", "Spots to logging programs", "Spots a los programas de log", "Spots vers les logiciels de log", "Споты для программ-журналов", "Spots an Logprogramme"), new CheckBox { IsChecked = s.SpotServerOn, Content = Lang.T("server Telnet su localhost", "Telnet server on localhost", "Servidor telnet en localhost", "Serveur telnet sur localhost", "Telnet-сервер на localhost", "Telnet-Server auf localhost") });
            var spotPort = Add(Lang.T("Porta Telnet", "Telnet port", "Puerto telnet", "Port telnet", "Порт telnet", "Telnet-Port"), Num(s.SpotServerPort, 1, 65535, 1));
            var spotLan = Add(Lang.T("Dalla rete", "From the network", "Desde la red", "Depuis le réseau", "Из сети", "Aus dem Netzwerk"), new CheckBox { IsChecked = s.SpotServerLan, Content = Lang.T("anche gli altri PC possono collegarsi", "other PCs can connect too", "también otros PC pueden conectarse", "les autres PC peuvent aussi se connecter", "другие ПК тоже могут подключаться", "auch andere PCs können sich verbinden") });
            ToolTip.SetTip(spotLan, Lang.T("Spento: la porta degli spot risponde solo ai programmi su questo PC. Acceso: anche agli altri PC della rete (per esempio un aggregatore di spot su un altro computer). Su Windows, la prima volta, consenti CWKey nel firewall.",
                "Off: the spot port answers only programs on this PC. On: also the other PCs on the network (for example a spot aggregator on another computer). On Windows, the first time, allow CWKey through the firewall.",
                "Desactivado: el puerto de spots responde solo a los programas de este PC. Activado: también a los otros PC de la red (por ejemplo un agregador de spots en otro ordenador). En Windows, la primera vez, permite CWKey en el cortafuegos.",
                "Désactivé : le port de spots ne répond qu'aux logiciels de ce PC. Activé : aussi aux autres PC du réseau (par exemple un agrégateur de spots sur un autre ordinateur). Sous Windows, la première fois, autorisez CWKey dans le pare-feu.",
                "Выключено: порт спотов отвечает только программам на этом ПК. Включено: также другим ПК в сети (например, агрегатору спотов на другом компьютере). В Windows в первый раз разрешите CWKey в брандмауэре.",
                "Aus: der Spot-Port antwortet nur Programmen auf diesem PC. An: auch den anderen PCs im Netzwerk (zum Beispiel einem Spot-Aggregator auf einem anderen Computer). Unter Windows beim ersten Mal CWKey in der Firewall erlauben."));
            Head(Lang.T("DX cluster (nominativi sulla cascata)", "DX cluster (callsigns on the waterfall)", "DX cluster (indicativos en la cascada)", "DX cluster (indicatifs sur la cascade)", "DX-кластер (позывные на водопаде)", "DX-Cluster (Rufzeichen auf dem Wasserfall)"));
            var clOn = Add("Cluster", new CheckBox { IsChecked = s.ClusterOn, Content = Lang.T("mostra gli spot del cluster", "show the cluster spots", "mostrar los spots del cluster", "afficher les spots du cluster", "показывать споты кластера", "Cluster-Spots anzeigen") });
            var clHost = Add(Lang.T("Indirizzo", "Address", "Dirección", "Adresse", "Адрес", "Adresse"), new TextBox { Text = s.ClusterHost, Watermark = Lang.T("127.0.0.1 = Log4OM su questo PC", "127.0.0.1 = Log4OM on this PC", "127.0.0.1 = Log4OM en este PC", "127.0.0.1 = Log4OM sur ce PC", "127.0.0.1 = Log4OM на этом ПК", "127.0.0.1 = Log4OM auf diesem PC") });
            var clPort = Add(Lang.T("Porta Telnet", "Telnet port", "Puerto telnet", "Port telnet", "Порт telnet", "Telnet-Port"), Num(s.ClusterPort, 1, 65535, 1));
            ToolTip.SetTip(clHost, Lang.T("In Log4OM: Impostazioni › Cluster › attiva il «Cluster server» interno (rimanda gli spot che Log4OM riceve) e scrivi qui la sua porta. Va bene anche un DX cluster qualunque (host e porta telnet): il login è il tuo nominativo", "In Log4OM: Settings › Cluster › enable the internal \"Cluster server\" (it forwards the spots Log4OM receives) and enter its port here. Any DX cluster works too (telnet host and port): the login is your callsign", "En Log4OM: Ajustes › Cluster › activa el «Cluster server» interno (reenvía los spots que recibe Log4OM) y escribe aquí su puerto. También vale cualquier DX cluster (host y puerto telnet): el login es tu indicativo", "Dans Log4OM : Settings › Cluster › activez le «Cluster server» interne (il renvoie les spots que Log4OM reçoit) et saisissez ici son port. N'importe quel DX cluster convient aussi (hôte et port telnet) : l'identifiant est votre indicatif", "В Log4OM: Settings › Cluster › включите встроенный «Cluster server» (он пересылает споты, которые получает Log4OM) и укажите здесь его порт. Подойдёт и любой DX-кластер (хост и порт telnet): логин — ваш позывной", "In Log4OM: Settings › Cluster › den internen «Cluster server» aktivieren (er gibt die Spots weiter, die Log4OM empfängt) und hier seinen Port eintragen. Jeder DX-Cluster geht auch (Telnet-Host und -Port): der Login ist dein Rufzeichen"));
            Tab("decode");
            Head(Lang.T("Altro", "Other", "Otros", "Autres", "Прочее", "Sonstiges"));
            var qsyClear = Add(Lang.T("Cambio di frequenza", "Frequency change", "Cambio de frecuencia", "Changement de fréquence", "Смена частоты", "Frequenzwechsel"), new CheckBox { IsChecked = s.ClearOnQsy, Content = Lang.T("pulisci lo schermo di decodifica", "clear the decode screen", "borrar la pantalla de decodificación", "effacer l'écran de décodage", "очищать экран декодера", "Dekodieranzeige löschen") });
            ToolTip.SetTip(qsyClear, Lang.T("Quando giri la manopola o cambi banda (spostamenti da 300 Hz in su, a manopola ferma) il testo decodificato si cancella. Non vale per i clic sulla cascata e per il doppio clic nello skimmer", "When you turn the knob or change band (moves of 300 Hz or more, once the knob stops) the decoded text is cleared. Clicks on the waterfall and skimmer double-clicks do not count", "Cuando giras el mando o cambias de banda (movimientos de 300 Hz o más, una vez parado el mando) el texto decodificado se borra. Los clics en la cascada y los dobles clics en el skimmer no cuentan", "Quand vous tournez le bouton ou changez de bande (déplacements de 300 Hz ou plus, une fois le bouton arrêté) le texte décodé est effacé. Les clics sur la cascade et les doubles clics du skimmer ne comptent pas", "Когда вы крутите ручку или меняете диапазон (сдвиг на 300 Гц и больше, после остановки ручки), декодированный текст стирается. Щелчки по водопаду и двойные щелчки в скиммере не считаются", "Wenn du am Knopf drehst oder das Band wechselst (Sprünge ab 300 Hz, sobald der Knopf steht), wird der dekodierte Text gelöscht. Klicks auf den Wasserfall und Doppelklicks im Skimmer zählen nicht"));
            Tab("log");
            Head(Lang.T("Aggiornamenti e registro", "Updates and log file", "Actualizaciones y archivo de log", "Mises à jour et fichier journal", "Обновления и файл журнала", "Updates und Protokolldatei"));
            var upd = Add(Lang.T("Aggiornamenti", "Updates", "Actualizaciones", "Mises à jour", "Обновления", "Updates"), new CheckBox { IsChecked = s.CheckUpdates, Content = Lang.T("controlla su GitHub all'avvio e ogni 2 ore", "check GitHub at startup and every 2 hours", "consultar GitHub al arrancar y cada 2 horas", "consulter GitHub au démarrage et toutes les 2 heures", "проверять GitHub при запуске и каждые 2 часа", "beim Start und alle 2 Stunden auf GitHub nachsehen") });
            var logBtn = new Button { Content = Lang.T("Apri la cartella del registro", "Open the log folder", "Abrir la carpeta del log", "Ouvrir le dossier du journal", "Открыть папку журнала", "Protokollordner öffnen"), Padding = new Thickness(8, 2) };
            ToolTip.SetTip(logBtn, Lang.T($"Se qualcosa non va, manda allo sviluppatore il file {System.IO.Path.GetFileName(Engine.LogPath)} che trovi in questa cartella ({Engine.LogFolder})", $"If something goes wrong, send the developer the file {System.IO.Path.GetFileName(Engine.LogPath)} found in this folder ({Engine.LogFolder})", $"Si algo va mal, envía al desarrollador el archivo {System.IO.Path.GetFileName(Engine.LogPath)} que está en esta carpeta ({Engine.LogFolder})", $"En cas de problème, envoyez au développeur le fichier {System.IO.Path.GetFileName(Engine.LogPath)} qui se trouve dans ce dossier ({Engine.LogFolder})", $"Если что-то пошло не так, отправьте разработчику файл {System.IO.Path.GetFileName(Engine.LogPath)} из этой папки ({Engine.LogFolder})", $"Wenn etwas schiefgeht, schicke dem Entwickler die Datei {System.IO.Path.GetFileName(Engine.LogPath)} aus diesem Ordner ({Engine.LogFolder})"));
            logBtn.Click += (_, _) =>
            {
                try
                {
                    System.IO.Directory.CreateDirectory(Engine.LogFolder);
                    _ = Avalonia.Platform.Storage.LauncherExtensions.LaunchDirectoryInfoAsync(Launcher, new System.IO.DirectoryInfo(Engine.LogFolder));
                }
                catch { }
            };
            var copyBtn = new Button { Content = Lang.T("Copia rapporto", "Copy report", "Copiar informe", "Copier le rapport", "Копировать отчёт", "Bericht kopieren"), Padding = new Thickness(8, 2), Margin = new Thickness(6, 0, 0, 0) };
            ToolTip.SetTip(copyBtn, Lang.T("Copia negli appunti versione, sistema, radio e ultime righe del registro: incollale in un messaggio o in una e-mail allo sviluppatore (Ctrl + V)", "Copies version, system, radio and the last log lines to the clipboard: paste them into a message or e-mail to the developer (Ctrl + V)", "Copia versión, sistema, radio y las últimas líneas del log al portapapeles: pégalos en un mensaje o correo al desarrollador (Ctrl + V)", "Copie la version, le système, la radio et les dernières lignes du journal dans le presse-papiers : collez-les dans un message ou un e-mail au développeur (Ctrl + V)", "Копирует версию, систему, трансивер и последние строки журнала в буфер обмена: вставьте их в сообщение или письмо разработчику (Ctrl + V)", "Kopiert Version, System, Funkgerät und die letzten Protokollzeilen in die Zwischenablage: in eine Nachricht oder E-Mail an den Entwickler einfügen (Strg + V)"));
            copyBtn.Click += async (_, _) =>
            {
                try
                {
                    if (Clipboard != null) await Clipboard.SetTextAsync(Engine.Report(s));
                    copyBtn.Content = Lang.T("Copiato ✓", "Copied ✓", "Copiado ✓", "Copié ✓", "Скопировано ✓", "Kopiert ✓");
                }
                catch { copyBtn.Content = Lang.T("Non riuscito", "Failed", "Error", "Échec", "Ошибка", "Fehlgeschlagen"); }
            };
            var logRow = new StackPanel { Orientation = Orientation.Horizontal };
            logRow.Children.Add(logBtn); logRow.Children.Add(copyBtn);
            Add(Lang.T("Registro per lo sviluppatore", "Log for the developer", "Log para el desarrollador", "Journal pour le développeur", "Журнал для разработчика", "Protokoll für den Entwickler"), logRow);
            // per rivedere le finestre che compaiono da sole una volta sola (prima apertura, contributo)
            var firstBtn = new Button { Content = Lang.T("Configurazione iniziale…", "First-run setup…", "Configuración inicial…", "Configuration initiale…", "Первоначальная настройка…", "Ersteinrichtung…"), Padding = new Thickness(8, 2) };
            firstBtn.Click += (_, _) => { ShowAfter = "firstrun"; Close(false); };
            var againRow = new StackPanel { Orientation = Orientation.Horizontal };
            againRow.Children.Add(firstBtn);
            Add(Lang.T("Rivedi le finestre", "Show again", "Mostrar de nuevo", "Afficher de nouveau", "Показать снова", "Wieder anzeigen"), againRow);
            Tab("decode");
            var scp = Add(Lang.T("Database nominativi", "Callsign database", "Base de datos de indicativos", "Base d'indicatifs", "База позывных", "Rufzeichen-Datenbank"), new TextBox { Text = s.ScpPath, Watermark = Lang.T("SCP.DB o MASTER.SCP (vuoto: accanto al programma)", "SCP.DB or MASTER.SCP (empty: next to the program)", "SCP.DB o MASTER.SCP (vacío: junto al programa)", "SCP.DB ou MASTER.SCP (vide : à côté du programme)", "SCP.DB или MASTER.SCP (пусто: рядом с программой)", "SCP.DB oder MASTER.SCP (leer: neben dem Programm)") });
            ToolTip.SetTip(scp, Lang.T("Percorso del file SCP.DB (SQLite) o MASTER.SCP: lo skimmer preferisce i nominativi noti e corregge quelli quasi giusti", "Path of the SCP.DB (SQLite) or MASTER.SCP file: the skimmer prefers known callsigns and fixes nearly-right ones", "Ruta del archivo SCP.DB (SQLite) o MASTER.SCP: el skimmer prefiere los indicativos conocidos y corrige los casi correctos", "Chemin du fichier SCP.DB (SQLite) ou MASTER.SCP : le skimmer préfère les indicatifs connus et corrige ceux presque justes", "Путь к файлу SCP.DB (SQLite) или MASTER.SCP: скиммер предпочитает известные позывные и исправляет почти верные", "Pfad der Datei SCP.DB (SQLite) oder MASTER.SCP: der Skimmer bevorzugt bekannte Rufzeichen und korrigiert fast richtige"));
            var lotw = Add("LoTW", new CheckBox { IsChecked = s.LotwUsers, Content = Lang.T("riconosci anche i nominativi degli utenti LoTW", "also recognise the callsigns of LoTW users") });
            ToolTip.SetTip(lotw, Lang.T("L'elenco pubblico di lotw.arrl.org (circa 6 MB, controllato al massimo una volta la settimana): il database è fatto soprattutto di stazioni da contest, qui ci sono anche le altre. Serve solo a riconoscere un nominativo letto proprio così, non a correggerlo",
                "The public list of lotw.arrl.org (about 6 MB, checked at most once a week): the database mostly holds contest stations, this one has the others too. It is only used to recognise a callsign read exactly as it is, not to correct one"));

            var ok = new Button { Content = Lang.T("Salva", "Save", "Guardar", "Enregistrer", "Сохранить", "Speichern"), IsDefault = true, Margin = new Thickness(0, 0, 6, 0) };
            var cancel = new Button { Content = Lang.T("Annulla", "Cancel", "Cancelar", "Annuler", "Отмена", "Abbrechen"), IsCancel = true };
            ok.Click += (_, _) =>
            {
                s.Radio = AppSettings.RadioKeys[Math.Max(0, radio.SelectedIndex)];
                s.YaesuCatPort = yCat.SelectedItem is HfSunSdr.Yaesu.ComPortInfo cp ? cp.Port : s.YaesuCatPort;
                s.YaesuCatVia = Math.Max(0, yVia.SelectedIndex);
                s.YaesuBaud = yBaud.SelectedItem is int yb ? yb : 4800;
                s.YaesuKeyPort = yKey.SelectedItem is HfSunSdr.Yaesu.ComPortInfo kp ? kp.Port : "";
                s.YaesuKeyRts = yLine.SelectedIndex == 1;
                s.YaesuPtt = Math.Max(0, yPtt.SelectedIndex);
                s.YaesuKeyerMemory = Math.Max(0, yMem.SelectedIndex) + 1;
                s.YaesuAudio = yAudio.SelectedIndex > 0 ? yAudio.SelectedItem as string ?? "" : "";
                s.YaesuIqDevice = yIq.SelectedIndex switch { 0 => "", 1 => HfSunSdr.Settings.AppSettings.SdrPlayDevice, 2 => HfSunSdr.Settings.AppSettings.WavIqDevice, 3 => HfSunSdr.Settings.AppSettings.HpsdrDevice, _ => yIq.SelectedItem as string ?? "" };
                s.HpsdrHost = (yHpsdrHost.Text ?? "").Trim();
                s.HpsdrProtocol = Math.Max(0, yHpsdrProto.SelectedIndex);
                s.YaesuIqWav = (yWavPath.Text ?? "").Trim().Trim('"');
                s.RspLna = (int)(rspLna.Value ?? 3);
                s.RspGainReduction = (int)(rspGr.Value ?? 40);
                s.RspAgc = rspAgc.IsChecked == true;
                s.RspPpm = (double)(rspPpm.Value ?? 0);
                s.RspNotch = rspNotch.IsChecked == true;
                s.YaesuSdrCenterHz = (long)Math.Round((double)(yCenter.Value ?? 0) * 1000);
                s.YaesuSdrCalHz = (int)(yCal.Value ?? 0);
                s.TciHost = (host.Text ?? "127.0.0.1").Trim();
                s.TciPort = (int)(port.Value ?? 40001);
                s.Receiver = Math.Clamp((int)(rx.Value ?? 1) - 1, 0, 3);
                s.FlexHost = (flexHost.Text ?? "").Trim();
                s.FlexPort = (int)(flexPort.Value ?? 4992);
                s.FlexSlice = Math.Max(0, slice.SelectedIndex);
                s.DaxChannel = (int)(dax.Value ?? 1);
                s.IcomPort = icomPort.SelectedIndex <= 0 ? "" : icomPort.SelectedItem as string ?? "";
                s.CatEnabled = catOn.IsChecked == true;
                s.CatPort = catPort.SelectedItem as string ?? "COM1";
                s.CatBaud = catBaud.SelectedItem is int b ? b : 4800;
                s.CatId = idVals[Math.Max(0, catId.SelectedIndex)];
                s.CatAutoSend = catAuto.IsChecked == true;
                s.MyCall = (my.Text ?? "").Trim().ToUpperInvariant();
                if (s.MyCall.Length > 0) s.FirstRunDone = true;
                s.CqZone = (cqz.Text ?? "").Trim();
                s.ItuZone = (ituz.Text ?? "").Trim();
                s.Name = (name.Text ?? "").Trim().ToUpperInvariant();
                s.Rst = (rst.Text ?? "599").Trim().ToUpperInvariant();
                s.Nr = (int)(nr.Value ?? 1);
                s.PttDelayMs = (int)(ptt.Value ?? 30);
                s.LogUdpOn = logUdp.IsChecked == true;
                s.LogFormat = Math.Max(0, logFmt.SelectedIndex);
                s.LogUdpHost = string.IsNullOrWhiteSpace(logHost.Text) ? "127.0.0.1" : logHost.Text.Trim();
                s.LogUdpPort = (int)(logPort.Value ?? 2237);
                s.Log4OmCallOn = l4Call.IsChecked == true;
                s.Log4OmCallPort = (int)(l4Port.Value ?? HfSunSdr.Logging.Log4OmRemote.DefaultPort);
                s.LogFile = (logFile.Text ?? "").Trim().Trim('"');
                s.PitchHz = (double)(pitch.Value ?? 600);
                s.UseDeep = deep.IsChecked == true;
                s.AutoPitch = autoPitch.IsChecked == true;
                s.LotwUsers = lotw.IsChecked == true;
                s.ScpPath = (scp.Text ?? "").Trim().Trim('"');
                s.AutoTrack = track.IsChecked == true;
                s.AutoCenter = afc.IsChecked == true;
                s.Threshold = (double)(thr.Value ?? 0.45m);
                s.FixedRxWpm = (int)(wpm.Value ?? 0);
                s.Intensity = inten.Value;
                s.WaterfallWhite = Math.Round(white.Value);
                s.UiScale = zoom.SelectedIndex switch { 0 => 0, 1 => 1, 2 => 1.25, 3 => 1.5, 4 => 1.75, 5 => 2, _ => 2.5 };
                s.IqRate = iq.SelectedIndex switch { 0 => 48000, 2 => 192000, _ => 96000 };
                s.SkimmerDetectDb = (double)(det.Value ?? 8);
                s.SkimmerKeepSeconds = (int)(keep.Value ?? 30);
                s.SkimmerMirror = mir.IsChecked == true;
                s.MoveDdsCenter = moveDds.IsChecked == true;
                s.SkimmerDeepChannels = (int)(deepN.Value ?? 48);
                s.SkimAutoDeep = autoDeep.IsChecked == true;
                s.SkimCwSegments = cwSeg.IsChecked == true;
                s.SkimJournal = journal.IsChecked == true;
                s.IqOutDevice = iqOutDev.SelectedIndex > 0 ? iqOutDev.SelectedItem as string ?? "" : "";
                s.IqOutSwap = iqOutSwap.IsChecked == true;
                s.IqFixedCenterHz = (long)Math.Round((iqFixedKhz.Value ?? 0) * 1000);
                s.IqCenterMode = iqOnVfo.IsChecked == true ? 1 : iqFixed.IsChecked == true && s.IqFixedCenterHz > 0 ? 2 : 0;
                s.SdrAudioOn = sdrSound.IsChecked == true;
                s.SdrAudioDevice = sdrOut.SelectedIndex > 0 ? sdrOut.SelectedItem as string ?? "" : "";
                s.SdrAudioWidth = sdrWidth.SelectedIndex switch { 0 => 250, 2 => 1000, _ => 500 };
                s.SdrAudioVolume = (int)(sdrVol.Value ?? 70);
                s.SpotsWhere = Math.Max(0, spotsWhere.SelectedIndex);
                s.Where599 = Math.Max(0, where599.SelectedIndex);
                s.SpotServerOn = spotOn.IsChecked == true;
                s.SpotServerPort = (int)(spotPort.Value ?? 7300);
                s.SpotServerLan = spotLan.IsChecked == true;
                s.ClusterOn = clOn.IsChecked == true;
                s.CheckUpdates = upd.IsChecked == true;
                s.ClearOnQsy = qsyClear.IsChecked == true;
                s.Language = lang.SelectedIndex switch { 1 => "it", 2 => "en", 3 => "es", 4 => "fr", 5 => "ru", 6 => "de", _ => "" };
                s.ClusterHost = string.IsNullOrWhiteSpace(clHost.Text) ? "127.0.0.1" : clHost.Text.Trim();
                s.ClusterPort = (int)(clPort.Value ?? 7373);
                s.TextFont = font.SelectedIndex <= 0 ? "" : font.SelectedItem as string ?? "";
                s.DecodeFontSize = (double)(decSize.Value ?? 15);
                s.SkimFontSize = (double)(skimSize.Value ?? 12);
                s.MacroFontSize = (double)(macroSize.Value ?? 11);
                s.TextColor = ColorOf(textColor, s.TextColor);
                s.BackgroundColor = ColorOf(bgColor, s.BackgroundColor);
                s.SpotColor = ColorOf(spotColor, s.SpotColor);
                s.Spot599LastColor = ColorOf(last599Color, s.Spot599LastColor);
                s.Spot599PrevColor = ColorOf(prev599Color, s.Spot599PrevColor);
                s.BigText = bigText.IsChecked == true;
                s.WorkedColorsOn = workedOn.IsChecked == true;
                s.WorkedNewColor = ColorOf(newColor, s.WorkedNewColor);
                s.WorkedBandColor = ColorOf(bandColor, s.WorkedBandColor);
                s.WorkedDupeColor = ColorOf(dupeColor, s.WorkedDupeColor);
                s.CutNumbers = cut.IsChecked == true;
                for (int i = 0; i < AppSettings.MacroCount; i++)
                {
                    s.ContestMacros[i].Name = s.FromFriendly(cNames[i].Text ?? "").Trim();
                    s.ContestMacros[i].Text = s.FromFriendly(cTexts[i].Text ?? "");
                }
                saved = true;
                Close(true);
            };
            cancel.Click += (_, _) => Close(false);
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 0, 12, 12) };
            buttons.Children.Add(ok); buttons.Children.Add(cancel);
            buttons.Margin = new Thickness(12, 8, 12, 12);
            var root = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Bottom);
            root.Children.Add(buttons);
            root.Children.Add(tabs);
            Content = root;
            // altezza fissa, presa dalla scheda più lunga (Connessione con le righe dell'MB1): nessuna scheda scorre
            Opened += (_, _) =>
            {
                int selTab = tabs.SelectedIndex, selRadio = radio.SelectedIndex;
                bool catWas = catOn.IsChecked == true;
                radio.SelectedIndex = 1;
                double need = 0;
                for (int i = 0; i < tabs.ItemCount; i++)
                {
                    tabs.SelectedIndex = i;
                    tabs.UpdateLayout();
                    if (tabs.Items[i] is TabItem { Content: ScrollViewer sv }) need = Math.Max(need, sv.Extent.Height - sv.Viewport.Height);
                }
                radio.SelectedIndex = selRadio; catOn.IsChecked = catWas;
                tabs.SelectedIndex = selTab;
                if (need > 0 && !_placed)
                {
                    double max = (Screens.ScreenFromWindow(this) ?? Screens.Primary) is { } sc ? sc.WorkingArea.Height / sc.Scaling - 40 : 1000;
                    Height = Math.Min(max, Height + need + 8);
                }
            };
        }
    }
}
