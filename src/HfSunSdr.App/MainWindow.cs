// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using HfSunSdr.Morse;
using HfSunSdr.Settings;

namespace HfSunSdr.App
{
    /// <summary>Riga dell'elenco dello skimmer.</summary>
    public sealed class SkimmerRow : INotifyPropertyChanged
    {
        public int Id { get; init; }
        /// <summary>Con quali filtri la riga è entrata nell'elenco (cambiandoli si rivaluta una volta).</summary>
        public int FilterEpoch { get; set; }
        public long FrequencyHz { get; set; }
        private string _freq = "", _call = "", _wpm = "", _text = "", _m1 = "", _m2 = "";
        /// <summary>«▶1» se qui è stato decodificato l'ultimo 599.</summary>
        public string Mark1 { get => _m1; set => Set(ref _m1, value, nameof(Mark1)); }
        /// <summary>«▶2» se qui è stato decodificato il penultimo 599.</summary>
        public string Mark2 { get => _m2; set => Set(ref _m2, value, nameof(Mark2)); }
        public string Freq { get => _freq; set => Set(ref _freq, value, nameof(Freq)); }
        public string Call { get => _call; set => Set(ref _call, value, nameof(Call)); }
        private string _callText = "";
        /// <summary>Il nominativo come si vede: con «?» finché il testo non lo conferma.</summary>
        public string CallText { get => _callText; set => Set(ref _callText, value, nameof(CallText)); }
        public string Wpm { get => _wpm; set => Set(ref _wpm, value, nameof(Wpm)); }
        public string Text { get => _text; set => Set(ref _text, value, nameof(Text)); }
        private string _pfx = "", _cq = "";
        /// <summary>Prefisso del paese (cty.dat), con il nome nel suggerimento.</summary>
        public string Pfx { get => _pfx; set => Set(ref _pfx, value, nameof(Pfx)); }
        /// <summary>«CQ» se la stazione chiama CQ.</summary>
        public string Cq { get => _cq; set => Set(ref _cq, value, nameof(Cq)); }
        private string _country = "";
        public string Country { get => _country; set => Set(ref _country, value, nameof(Country)); }
        private IBrush _freqBrush = Brushes.LightSkyBlue;
        /// <summary>Colore della frequenza: verde se la radio è sulla stazione, giallo se a ±50 Hz.</summary>
        public IBrush FreqBrush { get => _freqBrush; set { if (ReferenceEquals(_freqBrush, value)) return; _freqBrush = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(FreqBrush))); } }
        private IBrush _callBrush = Brushes.Gold;
        /// <summary>Colore del nominativo: secondo il log (nuovo, altra banda, doppio) oppure oro.</summary>
        public IBrush CallBrush { get => _callBrush; set { if (ReferenceEquals(_callBrush, value)) return; _callBrush = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CallBrush))); } }
        /// <summary>Tutto il testo decodificato dallo skimmer per questo segnale (si riporta nella decodifica).</summary>
        public string FullText { get; set; } = "";
        private string _tip = "";
        /// <summary>Suggerimento della riga: nominativo, paese, frequenza, segnale, da quando si sente, e il testo più lungo.</summary>
        public string Tip { get => _tip; set => Set(ref _tip, value, nameof(Tip)); }
        private bool _locked;
        /// <summary>Nominativo bloccato dall'operatore («Block»): sottolineato.</summary>
        public bool Locked { get => _locked; set { if (_locked == value) return; _locked = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Locked))); PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CallDecorations))); } }
        public TextDecorationCollection? CallDecorations => _locked ? TextDecorations.Underline : null;
        /// <summary>È la stazione scritta in «DX Track»: il nominativo lampeggia.</summary>
        public bool IsDx { get; set; }
        public IBrush NormalBrush { get; set; } = Brushes.Gold;
        private IBrush _rowBrush = Brushes.Transparent;
        /// <summary>Fondo della riga: chiaro quando il mouse è sulla sua tacca nella striscia della banda.</summary>
        public IBrush RowBrush { get => _rowBrush; set { if (ReferenceEquals(_rowBrush, value)) return; _rowBrush = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowBrush))); } }
        private double _opacity = 1;
        /// <summary>Riga attenuata quando la stazione è in pausa (tace, ma il suo testo resta).</summary>
        public double RowOpacity { get => _opacity; set { if (_opacity == value) return; _opacity = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RowOpacity))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
        private void Set(ref string f, string v, string n)
        {
            if (f == v) return;
            f = v;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(n));
        }
    }

    /// <summary>
    /// Finestra principale, piccola: stato della radio, cascata e testo decodificato (oppure l'elenco dello
    /// skimmer), tasti F1–F8 delle macro, riga per scrivere e trasmettere.
    /// </summary>
    public sealed class MainWindow : Window
    {
        private readonly AppSettings _s;
        private readonly Engine _engine;
        private readonly HWaterfall _wf = new();
        // suono dall'SDR: filtro, AGC e volume nella barra della decodifica
        private readonly TextBlock _sdrLabel = new() { Text = "SDR", FontSize = 10, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
        private readonly Button _sdrFilter = new() { Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8 };
        /// <summary>Altoparlante: accende e spegne il Monitor (suono dall'SDR) sulla frequenza della radio.</summary>
        private readonly ToggleButton _sdrSpk = new() { Padding = new Thickness(6, 0), Opacity = 0.8 };
        private readonly Avalonia.Controls.Shapes.Path _sdrSpkIcon = new() { Width = 14, Height = 11, StrokeThickness = 1.2, StrokeLineCap = PenLineCap.Round, VerticalAlignment = VerticalAlignment.Center };
        private static readonly Geometry SpkOff = Geometry.Parse("M0.5,3.5 L3,3.5 L6,1 L6,10 L3,7.5 L0.5,7.5 Z");
        private static readonly Geometry SpkOn = Geometry.Parse("M0.5,3.5 L3,3.5 L6,1 L6,10 L3,7.5 L0.5,7.5 Z M8.5,3.5 A3,3 0 0 1 8.5,7.5 M10.5,1.5 A5.5,5.5 0 0 1 10.5,9.5");

        private void SyncSpeaker()
        {
            bool on = _monHz != 0;
            _sdrSpk.IsChecked = on;
            _sdrSpkIcon.Data = on ? SpkOn : SpkOff;
            _sdrSpkIcon.Stroke = on ? Brushes.LightGreen : Brushes.Gray;
        }

        /// <summary>Clic sull'altoparlante: ferma il Monitor, o lo accende sulla stazione seguita o sul VFO A.</summary>
        private void ToggleSpeaker()
        {
            if (_monHz != 0) StopMonitor(Lang.T("fermato", "stopped"));
            else if (!_engine.SkimmerOn) Flash(Lang.T("Per il suono dall'SDR accendi lo skimmer", "Turn on the skimmer for the sound from the SDR"), 5);
            else if (_engine.ListenId != 0 && _listenHz > 0) StartMonitor(_listenHz, _engine.ListenId, _listenCall, fromQsy: false, ofFollow: true);
            else if (_engine.Tci is { Ready: true, FreqA: > 0 } t) StartMonitor(t.FreqA, 0, "", fromQsy: false, ofFollow: false, ofVfo: true);
            else Flash(Lang.T("La radio non è collegata", "The radio is not connected"), 5);
            SyncSpeaker();   // il clic ha già cambiato il tasto: torna allo stato vero
        }

        private readonly ToggleButton _sdrMute = new() { Content = "Mute", Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8 };
        private readonly ToggleButton _sdrAgc = new() { Content = "AGC M", Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8 };
        /// <summary>Riduzione del rumore a rete neurale (HamNoise) sul suono dall'SDR.</summary>
        private readonly ToggleButton _sdrNr = new() { Content = "NR", Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8 };
        /// <summary>Quanto ripulito si sente con NR (0–100 %).</summary>
        private readonly Slider _sdrNrLevel = new() { Minimum = 0, Maximum = 100, Width = 60, MinHeight = 0, Height = 20, Padding = new Thickness(0), Margin = new Thickness(0, -6, 0, -6), VerticalAlignment = VerticalAlignment.Center };
        /// <summary>Decodifica dall'SDR (acceso) o dall'audio della radio (spento).</summary>
        private readonly ToggleButton _decSdr = new() { Content = "DEC SDR", Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8 };
        /// <summary>Filtro del decodificatore dall'SDR: 500 → 250 → 150 Hz.</summary>
        private readonly Button _decWidth = new() { Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8 };

        /// <summary>Tasti del decodificatore dall'SDR: acceso/spento, filtro; grigio se scelto ma l'IQ non arriva (decodifica dalla radio).</summary>
        private void SyncDecSdr()
        {
            _decSdr.IsChecked = _s.DecodeFromSdr;
            _decWidth.Content = $"{_s.SdrDecodeWidth} Hz";
            _decWidth.IsVisible = _s.DecodeFromSdr;
            // il VFO fuori dalla banda dell'SDR (centro fisso): lo dice il tasto, finché dura
            bool outside = _s.DecodeFromSdr && _engine.SkimmerOn && _engine.Tci != null && _engine.VfoOutsideIq;
            _decSdr.Content = outside ? Lang.T("DEC SDR: VFO fuori banda", "DEC SDR: VFO out of band") : "DEC SDR";
            if (outside) _decSdr.Foreground = Brushes.Orange;
            else if (_s.DecodeFromSdr && !_engine.SdrDecoding) _decSdr.Foreground = Brushes.Gray;
            else _decSdr.ClearValue(TemplatedControl.ForegroundProperty);
        }

        /// <summary>«AGC F», «AGC M», «AGC S» o «AGC off».</summary>
        private string AgcLabel() => !_s.SdrAudioAgc ? "AGC off" : _s.SdrAudioAgcSpeed switch { 1 => "AGC F", 3 => "AGC S", _ => "AGC M" };
        private readonly Slider _sdrVol = new() { Minimum = 0, Maximum = 200, Width = 90, MinHeight = 0, Height = 20, Padding = new Thickness(0), Margin = new Thickness(0, -6, 0, -6), VerticalAlignment = VerticalAlignment.Center };
        private bool _sdrSync;

        /// <summary>La barra mostra i valori delle impostazioni (dopo ⚙ o il menu della riga).</summary>
        private void SyncSdrBar()
        {
            _sdrSync = true;
            _sdrFilter.Content = $"{_s.SdrAudioWidth} Hz";
            _sdrAgc.IsChecked = _s.SdrAudioAgc;
            _sdrAgc.Content = AgcLabel();
            _sdrMute.IsChecked = _s.SdrAudioMute;
            _sdrMute.Foreground = _s.SdrAudioMute ? Brushes.OrangeRed : null;
            if (!_s.SdrAudioMute) _sdrMute.ClearValue(TemplatedControl.ForegroundProperty);
            _sdrVol.Value = _s.SdrAudioVolume;
            _sdrNr.IsChecked = _s.SdrAudioNr;
            _sdrNrLevel.Value = _s.SdrAudioNrLevel;
            foreach (var c in new Control[] { _sdrSpk, _sdrMute, _sdrLabel, _sdrFilter, _sdrAgc, _sdrNr, _sdrVol }) c.IsVisible = _s.SdrAudioOn;
            _sdrNrLevel.IsVisible = _s.SdrAudioOn && _s.SdrAudioNr;
            _sdrSync = false;
        }

        private readonly Slider _white = new() { Minimum = 0, Maximum = 100, Width = 70, MinHeight = 0, Height = 20, Padding = new Thickness(0), Margin = new Thickness(0, -6, 0, -6), VerticalAlignment = VerticalAlignment.Center };
        private LayoutTransformControl? _zoomHost;
        private readonly TextBox _tx, _call;
        private readonly SelectableTextBlock _rx;
        private readonly ScrollViewer _rxScroll;
        private readonly Avalonia.Controls.Documents.Run _rxPending = new() { Foreground = new SolidColorBrush(Color.FromRgb(140, 150, 160)) };
        private readonly NumericUpDown _txWpm;
        private readonly TextBlock _status, _rxInfo, _echo;
        /// <summary>Sotto la frequenza, con lo split acceso: frequenza di trasmissione e scarto UP/DOWN in kHz.</summary>
        private readonly TextBlock _txInfo = new() { FontFamily = Mono, FontSize = 11, Foreground = Brushes.IndianRed, IsVisible = false };
        private ToggleButton _split = null!;
        private readonly Border _dot;
        private double _statusFixedW;
        private readonly StackPanel _modeBox = new() { Orientation = Orientation.Horizontal, Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _modeHostDecode = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _modeHostSkim = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        /// <summary>Mette due freccette piccole sopra e sotto il valore di un controllo: ▲ chiama step(+1), ▼ step(−1).</summary>
        private void XitWheel(PointerWheelEventArgs e)
        {
            int step = (e.KeyModifiers & KeyModifiers.Shift) != 0 ? 1 : 10;
            double d = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
            e.Handled = true;
            if (d == 0) return;
            _s.XitHz = Math.Clamp(_s.XitHz + (d > 0 ? step : -step), -AppSettings.MaxXitHz, AppSettings.MaxXitHz);
            ApplyXit();
        }

        /// <param name="wheel">la rotella sopra le freccette fa come sopra la casella (null = un passo per scatto)</param>
        private static Grid WithArrows(Control inner, Action<int> step, HorizontalAlignment ha, Thickness margin, Action<PointerWheelEventArgs>? wheel = null)
        {
            RepeatButton Arrow(string glyph, int dir, VerticalAlignment va)
            {
                var b = new RepeatButton
                {
                    // chevron sottile in stile Windows 11 (⌃ ⌄), disegnato e non un triangolo pieno
                    Content = new Avalonia.Controls.Shapes.Path
                    {
                        Data = Geometry.Parse(dir > 0 ? "M0,3.5 L3.5,0 L7,3.5" : "M0,0 L3.5,3.5 L7,0"),
                        Stroke = new SolidColorBrush(Color.FromArgb(220, 225, 225, 225)), StrokeThickness = 1.2,
                        StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round,
                    },
                    Width = 18, Height = 9, MinHeight = 0, MinWidth = 0, Padding = new Thickness(0), Delay = 400, Interval = 120,
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = new SolidColorBrush(Color.FromArgb(210, 230, 230, 230)),
                    HorizontalAlignment = ha, VerticalAlignment = va, Margin = new Thickness(margin.Left, va == VerticalAlignment.Top ? 1 : 0, margin.Right, va == VerticalAlignment.Bottom ? 1 : 0),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                };
                b.Click += (_, _) => step(dir);
                return b;
            }
            var grid = new Grid { Background = Brushes.Transparent, Children = { inner, Arrow("▲", 1, VerticalAlignment.Top), Arrow("▼", -1, VerticalAlignment.Bottom) } };
            // rotella su tutta la casella (valore e freccette), anche senza cliccarci dentro: un passo per scatto
            grid.AddHandler(PointerWheelChangedEvent, (_, e) =>
            {
                if (wheel != null) { wheel(e); return; }
                double d = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
                if (d != 0) step(d > 0 ? 1 : -1);
                e.Handled = true;
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            return grid;
        }
        private readonly Button _link;
        // sotto Collega/Scollega: LED «Collegato» e il modello della radio trovata
        private readonly Border _led = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) };
        private readonly TextBlock _ledText = new() { FontSize = 9, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _radioName = new() { FontSize = 9, Foreground = Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Center };
        private readonly ListBox _skimList;
        private readonly SolidColorBrush _textBrush = new(Colors.White);
        private readonly ProgressBar _level;
        private readonly ToggleButton _tabDecode, _tabSkim, _tabMacro, _pin;
        private readonly List<string> _sent599 = new();
        private readonly Panel _decodePanel, _skimPanel;
        private readonly MacroEditor _macroPanel;
        private readonly BandStrip _strip = new() { Height = 64 };
        // LNA dell'SDRplay − / +, accanto a OVL: si cambia mentre si ascolta, senza aprire ⚙
        private readonly StackPanel _lnaPanel = new() { Orientation = Orientation.Horizontal, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 2, 0) };
        private readonly ToggleButton _lnaAuto = new() { Content = "A", FontSize = 10, Padding = new Thickness(5, 0), MinHeight = 0, Margin = new Thickness(3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _lnaText = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(3, 0) };
        private readonly TextBlock _ovl = new() { Text = "OVL", IsVisible = false, Foreground = Brushes.White, Background = Brushes.Red, FontWeight = FontWeight.Bold, FontSize = 10, Padding = new Thickness(4, 1), Margin = new Thickness(2, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center };
        private readonly List<(long hz, string call, DateTime utc)> _reports = new();
        // schema dei 599 (spaziatura, direzione, dove ascolterà dopo)
        private readonly HfSunSdr.Spots.Pileup599 _pile = new();
        private readonly TextBlock _info599 = new() { FontSize = 11, Margin = new Thickness(4, 1, 4, 2), TextTrimming = TextTrimming.CharacterEllipsis };
        // nominativi già collegati, dal proprio file .adi (in memoria)
        private readonly HfSunSdr.Logging.WorkedLog _worked = new();
        private readonly SolidColorBrush _newBrush = new(Colors.LawnGreen), _bandBrush = new(Colors.Yellow), _dupeBrush = new(Colors.Gray);
        private readonly ToggleButton _contest, _b599, _onlyCq, _only599, _onlyNew, _onlyCalls, _pileBtn;
        // pile-up: riconosciuto dallo skimmer (si spegne da solo un minuto dopo) oppure acceso/spento a mano col tasto
        private bool? _pileManual;
        private HfSunSdr.Spots.PileupInfo? _pileInfo;
        private DateTime _pileSeen = DateTime.MinValue;
        /// <summary>Riconoscimento automatico del pile-up: spento (Ivan, 0.7). Pile Up si accende solo a mano.</summary>
        private const bool AutoPileup = false;
        private bool PileAuto => AutoPileup && _pileInfo != null && DateTime.UtcNow - _pileSeen < TimeSpan.FromSeconds(60);
        private bool PileActive => _pileManual ?? PileAuto;
        private bool _blinkOn;
        private Button _hunt = null!;
        private static readonly IBrush HuntYellow = new SolidColorBrush(Color.FromRgb(255, 205, 40));
        private static readonly IBrush HuntYellowDim = new SolidColorBrush(Color.FromRgb(110, 90, 20));
        private string _dx = "";
        private bool _huntBlink;
        /// <summary>Mezzi lampeggi del DX Alert ancora da fare (6 = 3 lampeggi), dati quando lo skimmer lo sente.</summary>
        private int _dxBlinksLeft;
        /// <summary>Nominativo del DX Alert nella colonna: lampeggia nei primi 3 s, poi resta colorato fermo.</summary>
        private IBrush DxCallBrush => _dxBlinksLeft > 0 ? (_huntBlink ? DxBlink : Brushes.White) : DxHeard ? DxBlink : Brushes.White;
        private long _dxHz;
        private DateTime _dxSeen;
        private bool DxHeard => _dx.Length > 0 && DateTime.UtcNow - _dxSeen < TimeSpan.FromSeconds(120);
        private List<(ToggleButton b, int rate)> _bwButtons = new();
        private static readonly IBrush DxBlink = new SolidColorBrush(Color.FromRgb(255, 60, 60));
        private static readonly IBrush PileRed = new SolidColorBrush(Color.FromRgb(220, 40, 40));
        private static readonly IBrush PileRedDim = new SolidColorBrush(Color.FromRgb(90, 20, 20));
        private readonly TextBlock _callHint = new() { FontSize = 10, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0) };
        /// <summary>Modo contest: 0 = si aspetta un nominativo, 1 = scambio mandato (il prossimo Invio manda TU e registra).</summary>
        private int _contestStep;
        private readonly Button[] _macroButtons = new Button[8];
        private bool _shiftBank;
        private readonly ObservableCollection<SkimmerRow> _rows = new();
        private readonly Dictionary<int, SkimmerRow> _rowById = new();
        private readonly Dictionary<int, string> _spotted = new();
        private readonly StringBuilder _rxText = new();
        private readonly StringBuilder _echoText = new();
        private readonly ToggleButton _xit;
        private bool _xitSent;
        private int _ticks;
        private int _sentWpm = -1;
        private DateTime _qsoStart = DateTime.UtcNow;
        private DateTime _callSentAt = DateTime.MaxValue, _statusAt = DateTime.MinValue;
        /// <summary>Nominativo mandato alla finestra di Log4OM (Remote control) e quando mandare il prossimo.</summary>
        private DateTime _l4CallAt = DateTime.MaxValue;
        private string _l4CallSent = "";
        private string? _lastStatusCall;
        private long _lastStatusHz;

        private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

        public MainWindow(AppSettings s)
        {
            _s = s;
            ReportText.OwnCall = (s.MyCall ?? "").Trim().ToUpperInvariant();   // il proprio nominativo nei testi: bianco su rosso
            _engine = new Engine(s);
            string bn = $"{HfSunSdr.Brand.Name} {CreditsWindow.AppVersion.ToString(3)}";   // name + version, e.g. "CWKey-YO9VA 1.1.3"
            Title = Lang.T($"{bn} · per Yaesu", $"{bn} · for Yaesu", $"{bn} · para Yaesu", $"{bn} · pour Yaesu", $"{bn} · для Yaesu", $"{bn} · für Yaesu");
            if (AppSettings.Session.Length > 0) Title = $"{bn} · {AppSettings.Session} · " + Title[(bn.Length + 3)..];   // la sessione nel titolo, per distinguere le copie
            Width = s.WinW; Height = s.WinH;
            try { using var ico = typeof(MainWindow).Assembly.GetManifestResourceStream("SunKey.icon.png"); if (ico != null) Icon = new WindowIcon(ico); } catch { }
            MinWidth = 400; MinHeight = 300;
            FontSize = 12;
            Topmost = s.Topmost;
            // sfondo regolabile in trasparenza: si appoggia sopra ExpertSDR3 e sotto si vedono cascata e segnali
            TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent, WindowTransparencyLevel.None };
            Background = Brushes.Transparent;
            Styles.Add(new Avalonia.Styling.Style(x => x.OfType<ListBoxItem>())
            {
                Setters = { new Avalonia.Styling.Setter(PaddingProperty, new Thickness(4, 1)), new Avalonia.Styling.Setter(MinHeightProperty, 0.0) }
            });
            if (!double.IsNaN(s.WinX) && !double.IsNaN(s.WinY) && s.WinX > -10000 && s.WinY > -10000) { WindowStartupLocation = WindowStartupLocation.Manual; Position = new PixelPoint((int)s.WinX, (int)s.WinY); }
            WindowPlaces.Remember(this, "main");   // ogni spostamento o ridimensionamento salvato subito (windows.json)

            // ---- riga di stato
            _dot = new Border { Width = 9, Height = 9, CornerRadius = new CornerRadius(5), Background = Brushes.Gray, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            _status = new TextBlock { Text = Lang.T($"{HfSunSdr.Brand.Link} non collegato", $"{HfSunSdr.Brand.Link} not connected", $"{HfSunSdr.Brand.Link} no conectado", $"{HfSunSdr.Brand.Link} non connecté", $"{HfSunSdr.Brand.Link} не подключён", $"{HfSunSdr.Brand.Link} nicht verbunden"), VerticalAlignment = VerticalAlignment.Center, FontFamily = Mono, TextTrimming = TextTrimming.CharacterEllipsis };
            _rxInfo = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontFamily = Mono, Foreground = Brushes.LightGreen, Margin = new Thickness(6, 0) };
            _link = new Button { Padding = new Thickness(5, 0), FontSize = 10, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            _link.Click += (_, _) =>
            {
                if (_engine.Tci != null) { _engine.Disconnect(); _sent599.Clear(); _spotted.Clear(); }
                else _engine.Connect();
                UpdateLink();
            };
            _tabDecode = Seg(Lang.T("Decodifica", "Decode", "Decodificar", "Décodage", "Декодер", "Dekodieren"), true);
            _tabSkim = Seg("Skimmer", false);
            _tabMacro = Seg("Macro", false);
            _tabDecode.Click += (_, _) => ShowTab(0);
            _tabSkim.Click += (_, _) => ShowTab(1);
            _tabMacro.Click += (_, _) => ShowTab(2);
            _pin = new ToggleButton { Content = "📌", IsChecked = s.Topmost, Padding = new Thickness(5, 1), FontSize = 11 };
            ToolTip.SetTip(_pin, Lang.T("Sempre in primo piano", "Always on top", "Siempre encima", "Toujours au premier plan", "Поверх всех окон", "Immer im Vordergrund"));
            _pin.Click += (_, _) => { Topmost = _s.Topmost = _pin.IsChecked == true; };
            _opacity = new Button { Content = "◐", Padding = new Thickness(6, 1), FontSize = 12 };
            _opacity.Click += (_, _) => StepOpacity(-0.15, wrap: true);
            _opacity.PointerWheelChanged += (_, e) => { StepOpacity(e.Delta.Y > 0 ? 0.05 : -0.05, wrap: false); e.Handled = true; };
            var credits = new Button { Content = "©", Padding = new Thickness(6, 1), FontSize = 12 };
            ToolTip.SetTip(credits, Lang.T("Credits: autori, licenza e controllo degli aggiornamenti", "Credits: authors, license and update check", "Créditos: autores, licencia y búsqueda de actualizaciones", "Crédits : auteurs, licence et recherche de mises à jour", "О программе: авторы, лицензия и проверка обновлений", "Credits: Autoren, Lizenz und Update-Suche"));
            credits.Click += async (_, _) => await new CreditsWindow { Topmost = Topmost }.ShowDialog(this);
            // versione nuova su GitHub: tasto verde che porta al file da scaricare
            _update = new Button { IsVisible = false, Padding = new Thickness(6, 1), FontSize = 11, Background = new SolidColorBrush(Color.FromRgb(40, 110, 60)) };
            _update.Click += (_, _) => { if (_updateInfo != null) CreditsWindow.Open(this, _updateInfo.PageUrl); };
            var gear = new Button { Content = "⚙", Padding = new Thickness(6, 1), FontSize = 12 };
            ToolTip.SetTip(gear, Lang.T("Impostazioni", "Settings", "Configuración", "Paramètres", "Настройки", "Einstellungen"));
            gear.Click += async (_, _) =>
            {
                var old = (_s.Radio, _s.TciHost, _s.TciPort, _s.Receiver, _s.FlexHost, _s.FlexPort, _s.FlexSlice, _s.DaxChannel, _s.IcomPort, (_s.YaesuCatPort, _s.YaesuCatVia, _s.YaesuBaud, _s.YaesuKeyPort, _s.YaesuKeyRts, _s.YaesuPtt, _s.YaesuKeyerMemory, _s.YaesuAudio, _s.YaesuIqDevice, _s.YaesuSdrCenterHz, _s.YaesuSdrCalHz, _s.HpsdrHost, _s.HpsdrProtocol));
                var oldRsp = (_s.RspLna, _s.RspGainReduction, _s.RspAgc, _s.RspPpm, _s.RspNotch);
                var oldCat = (_s.CatActive, _s.CatPort, _s.CatBaud, _s.CatId, _s.CatAutoSend);
                bool oldLotw = _s.LotwUsers;
                string oldScp = _s.ScpPath, oldLang = _s.Language, oldLog = LogFilePath();
                int oldIq = _s.IqRate;
                var sw = new SettingsWindow(_s) { LivePreview = ApplyLook, Topmost = Topmost };
                bool ok = await sw.ShowDialog<bool>(this);
                if (sw.ShowAfter == "firstrun") { await ShowFirstRunAsync(); return; }
                if (ok)
                {
                    ApplySettings();
                    _s.RspRememberBand();   // LNA e guadagno scritti in ⚙ valgono per la banda di adesso
                    _macroPanel.Reload();
                    ApplySpotPlaces();
                    if (old != (_s.Radio, _s.TciHost, _s.TciPort, _s.Receiver, _s.FlexHost, _s.FlexPort, _s.FlexSlice, _s.DaxChannel, _s.IcomPort, (_s.YaesuCatPort, _s.YaesuCatVia, _s.YaesuBaud, _s.YaesuKeyPort, _s.YaesuKeyRts, _s.YaesuPtt, _s.YaesuKeyerMemory, _s.YaesuAudio, _s.YaesuIqDevice, _s.YaesuSdrCenterHz, _s.YaesuSdrCalHz, _s.HpsdrHost, _s.HpsdrProtocol))) { if (_engine.Tci != null) _engine.Connect(); }
                    // guadagno dell'SDRplay: sul ricevitore che lavora, senza scollegare la radio
                    else if (oldRsp != (_s.RspLna, _s.RspGainReduction, _s.RspAgc, _s.RspPpm, _s.RspNotch)) { _engine.AutoLna.Reset(); _engine.ApplyRspOptions(); UpdateLnaLabel(); }
                    // nuova larghezza di banda dello skimmer: subito, senza spegnerlo e riaccenderlo
                    else if (oldIq != _s.IqRate && _engine.SkimmerOn) _engine.SetSkimmer(true);
                    if (_engine.Tci is HfSunSdr.Yaesu.YaesuClient ycc) ycc.SetCenterMode(_s.IqCenterMode, _s.IqFixedCenterHz);
                    _engine.StartSpotServer();
                    if (oldCat != (_s.CatActive, _s.CatPort, _s.CatBaud, _s.CatId, _s.CatAutoSend)) _engine.StartCat();
                    _engine.StartCluster(); _cluster.IsChecked = _s.ClusterOn;
                    if (oldScp != _s.ScpPath || oldLotw != _s.LotwUsers) _engine.LoadCalls();
                    if (oldLog != LogFilePath()) ReloadWorked();
                    UpdateContestLook(); UpdateLabels(); UpdateSkimmer();
                    foreach (var (bb, rr) in _bwButtons) bb.IsChecked = rr == _s.IqRate;
                    if (oldLang != _s.Language) Flash(Lang.T($"Riavvia {HfSunSdr.Brand.Name} per la nuova lingua", $"Restart {HfSunSdr.Brand.Name} for the new language", $"Reinicia {HfSunSdr.Brand.Name} para el nuevo idioma", $"Redémarrez {HfSunSdr.Brand.Name} pour la nouvelle langue", $"Перезапустите {HfSunSdr.Brand.Name} для нового языка", $"{HfSunSdr.Brand.Name} für die neue Sprache neu starten"), 8);
                    _s.Save();
                }
            };
            // piccolo split per i pileup: la trasmissione si sposta di pochi Hz (XIT della radio); clic accende e spegne,
            // rotella ±10 Hz (Maiusc + rotella ±1 Hz), clic destro inverte il segno
            _xit = new ToggleButton { IsChecked = s.XitOn, Padding = new Thickness(5, 1), FontSize = 11, FontFamily = Mono };
            ToolTip.SetTip(_xit, Lang.T("Split di pochi Hz per i pileup (XIT): clic accende/spegne, rotella ±10 Hz, Maiusc + rotella ±1 Hz, clic destro cambia il segno; al massimo ±50 Hz. Vale solo in trasmissione: in ricezione il decodificatore insegue la stazione da solo", "Split of a few Hz for pileups (XIT): click on/off, wheel ±10 Hz, Shift + wheel ±1 Hz, right-click flips the sign; at most ±50 Hz. Transmit only: in receive the decoder follows the station by itself", "Split de pocos Hz para los pileups (XIT): clic activa/desactiva, rueda ±10 Hz, Mayús + rueda ±1 Hz, clic derecho invierte el signo; como máximo ±50 Hz. Solo en transmisión: en recepción el decodificador sigue la estación por sí solo", "Split de quelques Hz pour les pile-ups (XIT) : clic active/désactive, molette ±10 Hz, Maj + molette ±1 Hz, clic droit inverse le signe ; au maximum ±50 Hz. En émission seulement : en réception le décodeur suit la station tout seul", "Расстройка на несколько Гц для пайлапов (XIT): щелчок вкл/выкл, колесо ±10 Гц, Shift + колесо ±1 Гц, правый щелчок меняет знак; не больше ±50 Гц. Только на передачу: на приёме декодер следит за станцией сам", "Split von wenigen Hz für Pile-ups (XIT): Klick an/aus, Mausrad ±10 Hz, Umschalt + Mausrad ±1 Hz, Rechtsklick kehrt das Vorzeichen um; höchstens ±50 Hz. Nur beim Senden: beim Empfang folgt der Decoder der Station selbst"));
            UpdateXitLabel();
            _xit.Click += (_, _) => { _s.XitOn = _xit.IsChecked == true; ApplyXit(); };
            _xit.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(_xit).Properties.IsRightButtonPressed) return;
                _s.XitHz = -_s.XitHz; e.Handled = true; ApplyXit();
            };
            _contest = new ToggleButton { Content = "Contest", IsChecked = s.ContestMode, Padding = new Thickness(6, 1), FontSize = 11 };
            ToolTip.SetTip(_contest, Lang.T("Modo contest. Acceso: Invio nella casella del nominativo manda la macro giusta (vuota → CQ con F1; con il nominativo → lo scambio con Maiusc + F2; ancora Invio → TU con Maiusc + F3 e il QSO si registra da solo). Il progressivo {NR} sale solo dopo il log. Spento: tutto come prima", "Contest mode. On: Enter in the callsign box sends the right macro (empty → CQ with F1; with a callsign → the exchange with Shift + F2; Enter again → TU with Shift + F3 and the QSO is logged by itself). The serial {NR} goes up only after logging. Off: everything as before", "Modo contest. Activado: Intro en la casilla del indicativo envía la macro adecuada (vacía → CQ con F1; con un indicativo → el intercambio con Mayús + F2; Intro otra vez → TU con Mayús + F3 y el QSO se registra solo). El número {NR} sube solo después del registro. Desactivado: todo como antes", "Mode contest. Activé : Entrée dans la case de l'indicatif envoie la bonne macro (vide → CQ avec F1 ; avec un indicatif → l'échange avec Maj + F2 ; Entrée encore → TU avec Maj + F3 et le QSO est enregistré tout seul). Le numéro {NR} n'augmente qu'après l'enregistrement. Désactivé : tout comme avant", "Режим contest. Вкл.: Enter в поле позывного передаёт нужный макрос (пусто → CQ кнопкой F1; с позывным → контрольный номер кнопкой Shift + F2; ещё Enter → TU кнопкой Shift + F3, и связь записывается сама). Номер {NR} растёт только после записи. Выкл.: всё как раньше", "Contest-Modus. An: Enter im Rufzeichenfeld sendet das passende Makro (leer → CQ mit F1; mit Rufzeichen → den Austausch mit Umschalt + F2; nochmals Enter → TU mit Umschalt + F3 und das QSO wird von selbst geloggt). Die Nummer {NR} steigt erst nach dem Loggen. Aus: alles wie bisher"));
            _contest.Click += (_, _) =>
            {
                _s.ContestMode = _contest.IsChecked == true; _contestStep = 0; _dirty = true; UpdateContestLook(); RefreshMacros();
                if (_s.ContestMode) _s.ContestUses++;
            };
            // SPLIT: scritta fissa, il tasto si accende quando lo split della radio è acceso
            _split = new ToggleButton { Content = "SPLIT", Padding = new Thickness(6, 1), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 0) };
            ToolTip.SetTip(_split, Lang.T("Split acceso / spento. Acceso: trasmetti sulla frequenza TX scritta sotto la frequenza (se non c'è, 1 kHz sopra). Si accende anche con il clic destro sullo skimmer",
                "Split on / off. On: you transmit on the TX frequency shown under the frequency (if none, 1 kHz up). It also turns on with a right-click on the skimmer",
                "Split activado / desactivado. Activado: transmites en la frecuencia TX que aparece bajo la frecuencia (si no hay, 1 kHz arriba). También se activa con el clic derecho en el skimmer",
                "Split activé / désactivé. Activé : vous émettez sur la fréquence TX affichée sous la fréquence (sinon 1 kHz au-dessus). Il s'active aussi avec un clic droit sur le skimmer",
                "Split вкл / выкл. Включён: передача на частоте TX, показанной под частотой (если её нет — на 1 кГц выше). Включается также правым щелчком на скиммере",
                "Split an / aus. An: du sendest auf der TX-Frequenz unter der Frequenz (falls keine, 1 kHz höher). Geht auch mit Rechtsklick auf den Skimmer an"));
            _split.Click += (_, _) => ToggleSplit();
            _b599 = new ToggleButton { Content = "599", IsChecked = s.Show599, Padding = new Thickness(6, 1), FontSize = 11 };
            ToolTip.SetTip(_b599, Lang.T("Funzione 599: acceso, CWKey segna con le frecce rossa (1, ultimo) e arancione (2, penultimo) dove ha sentito gli ultimi rapporti 599 o 5NN, e li usa per il Pile Up. Spento: niente frecce, niente spot 599 e niente analisi dei 599", "599 function: on, CWKey marks with the red (1, last) and orange (2, previous) arrows where it heard the last 599 or 5NN reports, and uses them for Pile Up. Off: no arrows, no 599 spots and no 599 analysis", "Función 599: activada, CWKey marca con las flechas roja (1, último) y naranja (2, penúltimo) dónde ha oído los últimos reportes 599 o 5NN, y los usa para Pile Up. Desactivada: sin flechas, sin spots 599 y sin análisis 599", "Fonction 599 : activée, CWKey marque avec les flèches rouge (1, dernier) et orange (2, avant-dernier) où il a entendu les derniers reports 599 ou 5NN, et les utilise pour Pile Up. Désactivée : pas de flèches, pas de spots 599 et pas d'analyse des 599", "Функция 599: включена — CWKey отмечает красной (1, последний) и оранжевой (2, предпоследний) стрелками, где он слышал последние рапорты 599 или 5NN, и использует их для Pile Up. Выключена: без стрелок, без спотов 599 и без анализа 599", "599-Funktion: an, markiert CWKey mit dem roten (1, letztes) und orangen (2, vorletztes) Pfeil, wo es die letzten 599- oder 5NN-Rapporte gehört hat, und nutzt sie für Pile Up. Aus: keine Pfeile, keine 599-Spots und keine 599-Auswertung"));
            _b599.Click += (_, _) =>
            {
                _s.Show599 = _b599.IsChecked == true; _dirty = true;
                if (!_s.Show599) { _reports.Clear(); Show599(); }
            };
            _pileBtn = new ToggleButton { Content = "Pile Up", Padding = new Thickness(6, 1), FontSize = 11 };
            ToolTip.SetTip(_pileBtn, Lang.T("Pile Up: clic per accenderlo o spegnerlo. Acceso, sotto la striscia dello skimmer vedi dove sono passati il penultimo e l'ultimo (i 599), se si sale o si scende, di quanto, e la frequenza probabile del prossimo", "Pile Up: click to turn it on or off. On, below the skimmer strip you see where the previous and the last station got through (the 599s), whether it moves up or down, by how much, and the likely next frequency", "Pile Up: clic para activarlo o desactivarlo. Activado, bajo la franja del skimmer ves dónde pasaron la penúltima y la última estación (los 599), si sube o baja, cuánto, y la próxima frecuencia probable", "Pile Up : clic pour l'activer ou le désactiver. Activé, sous la bande du skimmer vous voyez où sont passées l'avant-dernière et la dernière station (les 599), s'il monte ou descend, de combien, et la prochaine fréquence probable", "Pile Up: щелчок включает или выключает. Когда включено, под полосой скиммера видно, где прошли предпоследняя и последняя станции (599), вверх или вниз он идёт, на сколько, и вероятную следующую частоту", "Pile Up: Klick schaltet ein oder aus. Eingeschaltet siehst du unter dem Skimmer-Streifen, wo die vorletzte und die letzte Station durchkamen (die 599), ob er nach oben oder unten wandert, um wie viel, und die wahrscheinlich nächste Frequenz"));
            // Pile Up acceso: rosso fisso (non blu)
            foreach (var k in new[] { "ToggleButtonBackgroundChecked", "ToggleButtonBackgroundCheckedPointerOver", "ToggleButtonBackgroundCheckedPressed" })
                _pileBtn.Resources[k] = PileRed;
            _pileBtn.Click += (_, _) =>
            {
                _pileManual = _pileBtn.IsChecked == true;
                // un pile-up nuovo: i 599 sentiti prima in giro per la banda non c'entrano
                if (PileActive) { _reports.Clear(); _pile.Clear(); Show599(); _strip.InvalidateVisual(); }
                UpdatePileLook(); Update599Info(); PileSplit(PileActive);
            };
            // DX Alert: quando lo skimmer decodifica il DX il tasto e il nominativo lampeggiano 3 volte, poi restano accesi fermi
            new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) =>
            {
                if (!DxHeard) _dxBlinksLeft = 0;
                if (_dxBlinksLeft > 0) { _huntBlink = !_huntBlink; _dxBlinksLeft--; }
                else _huntBlink = false;
                UpdateHuntLook();
                // solo il nominativo nella colonna lampeggia; il testo decodificato resta fermo
                foreach (var row in _rows) if (row.IsDx) row.CallBrush = DxCallBrush;
            }).Start();
            
            var top = new DockPanel { Margin = new Thickness(6, 4, 6, 2) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3 };
            // Hunt DX: il nominativo da cercare; giallo quando è impostato, lampeggia da quando lo skimmer lo decodifica
            _hunt = new Button { Content = "DX Alert", Padding = new Thickness(6, 1), FontSize = 11 };
            ToolTip.SetTip(_hunt, Lang.T("DX Alert: clic e scrivi il nominativo del DX che cerchi. Il tasto diventa giallo; quando lo skimmer lo decodifica, in qualunque punto del panorama, il tasto e il suo nominativo nella colonna lampeggiano. Con Pile Up acceso la riga sotto la striscia segue lui", "DX Alert: click and type the callsign of the DX you are looking for. The button turns yellow; when the skimmer decodes it anywhere in the panorama, the button and its callsign in the column blink. With Pile Up on, the line below the strip follows it", "DX Alert: haz clic y escribe el indicativo del DX que buscas. El botón se pone amarillo; cuando el skimmer lo decodifica en cualquier punto del panorama, el botón y su indicativo en la columna parpadean. Con Pile Up activado, la línea bajo la franja lo sigue", "DX Alert : cliquez et tapez l'indicatif du DX que vous cherchez. Le bouton devient jaune ; quand le skimmer le décode n'importe où dans le panorama, le bouton et son indicatif dans la colonne clignotent. Avec Pile Up activé, la ligne sous la bande le suit", "DX Alert: щёлкните и введите позывной нужного DX. Кнопка станет жёлтой; когда скиммер декодирует его в любом месте панорамы, кнопка и его позывной в колонке мигают. При включённом Pile Up строка под полосой следит за ним", "DX Alert: klicken und das Rufzeichen des gesuchten DX eingeben. Die Taste wird gelb; wenn der Skimmer es irgendwo im Panorama dekodiert, blinken die Taste und sein Rufzeichen in der Spalte. Mit Pile Up an folgt ihm die Zeile unter dem Streifen"));
            _hunt.Click += async (_, _) =>
            {
                var hw = new HuntWindow(_dx) { Topmost = Topmost };
                if (!await hw.ShowDialog<bool>(this)) return;
                _dx = hw.Call; _dxSeen = default; _dxHz = 0;
                UpdateHuntLook(); Update599Info(); UpdateSkimmer();
            };
            right.Children.AddRange(new Control[] { _update, _tabDecode, _tabSkim, _tabMacro, _opacity, _pin, credits, gear });
            DockPanel.SetDock(right, Dock.Right);
            top.Children.Add(right);
            var left = new DockPanel { ClipToBounds = true };
            DockPanel.SetDock(_link, Dock.Left);
            DockPanel.SetDock(_dot, Dock.Left);
            // la frequenza ha la precedenza: velocità e S/N si accorciano se manca spazio
            DockPanel.SetDock(_status, Dock.Left);
            // XIT con le freccette sopra e sotto il valore: ▲ +10 Hz, ▼ −10 Hz (come la rotella); la targhetta non si sposta
            _xit.Padding = new Thickness(5, 7);
            var xitBox = WithArrows(_xit, st =>
            {
                _s.XitHz = Math.Clamp(_s.XitHz + st * 10, -AppSettings.MaxXitHz, AppSettings.MaxXitHz);
                ApplyXit();
            }, HorizontalAlignment.Right, new Thickness(0, 0, 4, 0), XitWheel);
            DockPanel.SetDock(xitBox, Dock.Left);
            xitBox.Margin = new Thickness(6, 0, 0, 0);
            xitBox.VerticalAlignment = VerticalAlignment.Center;
            _rxInfo.TextTrimming = TextTrimming.CharacterEllipsis;
            // in alto a sinistra: frequenza e modo, poi lo split di trasmissione, poi velocità e S/N
            var ledRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 1, 0, 0), Children = { _led, _ledText } };
            var linkBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0), Children = { _link, ledRow, _radioName } };
            _link.Margin = new Thickness(0);
            SetLed(false, "");
            // frequenza e modo, sotto (solo con lo split) la frequenza di trasmissione e lo scarto
            var freqBox = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _status, _txInfo } };
            _status.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(freqBox, Dock.Left);
            DockPanel.SetDock(_split, Dock.Left);
            left.Children.AddRange(new Control[] { linkBox, _dot, freqBox, xitBox, _split, _rxInfo });
            top.Children.Add(left);

            // ---- decodifica
            // testo: definitivo in bianco, provvisorio (ultimi 2 s di DeepCW) in grigio subito dopo
            _rx = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Mono, FontSize = 15, Padding = new Thickness(6, 4), Foreground = Brushes.White };
            _rx.Inlines!.Add(_rxPending);
            _rx.Tapped += (_, _) => PickScpCall();
            // clic destro: Copia (se c'è testo scelto) e «Cerca X su QRZ.com» per la parola sotto il mouse
            _rx.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (!e.GetCurrentPoint(_rx).Properties.IsRightButtonPressed) return;
                _rxRightWord = WordAt(e.GetPosition(_rx));
            }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            var rxMenu = new ContextMenu();
            rxMenu.Opening += (_, e) =>
            {
                var items = new List<Control>();
                string sel = _rx.SelectedText ?? "";
                var copy = new MenuItem { Header = Lang.T("Copia", "Copy"), InputGesture = new Avalonia.Input.KeyGesture(Avalonia.Input.Key.C, Avalonia.Input.KeyModifiers.Control), IsEnabled = sel.Length > 0 };
                copy.Click += (_, _) => _rx.Copy();
                items.Add(copy);
                string w = _rxRightWord;
                if (w.Length >= 3 && w.Any(char.IsAsciiDigit) && w.Any(char.IsAsciiLetter))
                {
                    var look = new MenuItem { Header = Lang.T($"Cerca {w} su QRZ.com", $"Lookup {w} on QRZ.com") };
                    look.Click += (_, _) => LookupQrz(w);
                    items.Add(look);
                }
                rxMenu.ItemsSource = items;
            };
            _rx.ContextFlyout = null;
            _rx.ContextMenu = rxMenu;
            // doppio clic su una parola: se cty.dat la riconosce come nominativo va nella casella in basso (e a Log4OM)
            _rx.DoubleTapped += (_, _) => PickCall();
            ToolTip.SetTip(_rx, Lang.T("Doppio clic su un nominativo: se è valido (prefisso in cty.dat) va nella casella del nominativo e in Log4OM", "Double-click a callsign: if valid (prefix in cty.dat) it goes to the callsign box and to Log4OM", "Doble clic en un indicativo: si es válido (prefijo en cty.dat) va a la casilla del indicativo y a Log4OM", "Double-clic sur un indicatif : s'il est valide (préfixe dans cty.dat) il va dans la case de l'indicatif et dans Log4OM", "Двойной щелчок по позывному: если он верный (префикс есть в cty.dat), он идёт в поле позывного и в Log4OM", "Doppelklick auf ein Rufzeichen: wenn gültig (Präfix in cty.dat), kommt es ins Rufzeichenfeld und zu Log4OM"));
            _rxScroll = new ScrollViewer { Content = _rx, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            _level = new ProgressBar { Height = 3, MinHeight = 3, Minimum = 0, Maximum = 1, Margin = new Thickness(0, 1, 0, 0) };
            _wf.PitchHz = s.PitchHz;
            _wf.Intensity = s.Intensity;
            _wf.Seconds = s.WaterfallSeconds;
            _wf.White = s.WaterfallWhite;
            _white.Value = s.WaterfallWhite;
            _wf.ViewChanged += () => { _s.WaterfallSeconds = _wf.Seconds; _s.Intensity = _wf.Intensity; _s.WaterfallWhite = _wf.White; _white.Value = _wf.White; _dirty = true; };
            _white.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty || Math.Abs(_white.Value - _wf.White) < 0.5) return;
                _wf.White = Math.Round(_white.Value); _s.WaterfallWhite = _wf.White; _dirty = true; _wf.InvalidateVisual();
            };
            ToolTip.SetTip(_white, Lang.T("Bianco dei segnali forti nella cascata: a sinistra i picchi restano verdi e non abbagliano, a destra arrivano al bianco (anche Maiusc + rotella sulla cascata)", "White of strong signals in the waterfall: to the left peaks stay green and do not dazzle, to the right they reach white (also Shift + wheel on the waterfall)", "Blanco de las señales fuertes en la cascada: hacia la izquierda los picos se quedan verdes y no deslumbran, hacia la derecha llegan al blanco (también Mayús + rueda sobre la cascada)", "Blanc des signaux forts dans la cascade : vers la gauche les pics restent verts et n'éblouissent pas, vers la droite ils atteignent le blanc (aussi Maj + molette sur la cascade)", "Белый у сильных сигналов на водопаде: влево пики остаются зелёными и не слепят, вправо доходят до белого (также Shift + колесо на водопаде)", "Weiß starker Signale im Wasserfall: nach links bleiben Spitzen grün und blenden nicht, nach rechts werden sie weiß (auch Umschalt + Mausrad auf dem Wasserfall)"));
            _wf.FrequencyClicked += async hz =>
            {
                var t = _engine.Tci;
                if (t != null && t.Ready && t.IsCw && !t.Trx)
                {
                    // un clic su una traccia: la radio si sposta e il segnale cade sul pitch
                    double off = hz - _engine.Receiver.PitchHz;
                    _engine.Receiver.SetPitch(_engine.Receiver.PitchHz);
                    SelfQsy(); await t.SetFreqAAsync(t.FreqA + (long)Math.Round(t.IsCwLower ? -off : off));
                    _afcHold = DateTime.UtcNow.AddSeconds(2);
                    return;
                }
                // senza radio: si decodifica quel segnale (il pitch non si tocca più per 20 s)
                _s.PitchHz = Math.Clamp(hz, 200, 1500);
                _engine.Receiver.SetPitch(_s.PitchHz);
                _wf.PitchHz = _s.PitchHz;
                _manualPitchUntil = DateTime.UtcNow.AddSeconds(20);
            };
            ToolTip.SetTip(_wf, Lang.T("Clic su una traccia: la radio va su quel segnale e lo mette sul pitch. Rotella: velocità della cascata; Ctrl + rotella: intensità; Maiusc + rotella: bianco dei segnali forti. Il bordo sotto la cascata si trascina per allargarla. Le lettere compaiono sotto i segni che le hanno prodotte (grigie finché non sono sicure)", "Click a trace: the radio goes to that signal and puts it on the pitch. Wheel: waterfall speed; Ctrl + wheel: intensity; Shift + wheel: white of strong signals. Drag the edge below the waterfall to enlarge it. Letters appear under the marks that produced them (grey until they are certain)", "Clic en una traza: la radio va a esa señal y la pone en el tono. Rueda: velocidad de la cascada; Ctrl + rueda: intensidad; Mayús + rueda: blanco de las señales fuertes. Arrastra el borde bajo la cascada para agrandarla. Las letras aparecen bajo las marcas que las produjeron (grises hasta que son seguras)", "Clic sur une trace : la radio va sur ce signal et le met sur la tonalité. Molette : vitesse de la cascade ; Ctrl + molette : intensité ; Maj + molette : blanc des signaux forts. Tirez le bord sous la cascade pour l'agrandir. Les lettres apparaissent sous les traits qui les ont produites (grises tant qu'elles ne sont pas sûres)", "Щелчок по следу: трансивер переходит на этот сигнал и ставит его на тон. Колесо: скорость водопада; Ctrl + колесо: яркость; Shift + колесо: белый у сильных сигналов. Потяните край под водопадом, чтобы увеличить его. Буквы появляются под знаками, из которых они получены (серые, пока не уверены)", "Klick auf eine Spur: das Funkgerät geht auf dieses Signal und legt es auf die Tonhöhe. Mausrad: Wasserfall-Geschwindigkeit; Strg + Mausrad: Helligkeit; Umschalt + Mausrad: Weiß starker Signale. Den Rand unter dem Wasserfall ziehen, um ihn zu vergrößern. Buchstaben erscheinen unter den Zeichen, aus denen sie entstanden (grau, solange sie unsicher sind)"));
            var clear = new Button { Content = Lang.T("✕ Pulisci", "✕ Clear", "✕ Borrar", "✕ Effacer", "✕ Очистить", "✕ Löschen"), Padding = new Thickness(6, 0), FontSize = 10, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 2, 0) };
            ToolTip.SetTip(clear, Lang.T("Pulisce lo schermo di decodifica: testo e lettere sotto la cascata (Ctrl + Canc)", "Clears the decode screen: text and letters under the waterfall (Ctrl + Del)", "Borra la pantalla de decodificación: texto y letras bajo la cascada (Ctrl + Supr)", "Efface l'écran de décodage : texte et lettres sous la cascade (Ctrl + Suppr)", "Очищает экран декодера: текст и буквы под водопадом (Ctrl + Del)", "Löscht die Dekodieranzeige: Text und Buchstaben unter dem Wasserfall (Strg + Entf)"));
            clear.Click += (_, _) => ClearDecode();
            _afc = new ToggleButton { Content = "AFC", IsChecked = s.AutoCenter, Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8 };
            ToolTip.SetTip(_afc, Lang.T("Autocentratura: la radio segue il segnale decodificato e lo tiene sul pitch", "Auto-centering: the radio follows the decoded signal and keeps it on the pitch", "Centrado automático: la radio sigue la señal decodificada y la mantiene en el tono", "Centrage automatique : la radio suit le signal décodé et le garde sur la tonalité", "Автоподстройка: трансивер следит за декодируемым сигналом и держит его на тоне", "Automatisch zentrieren: das Funkgerät folgt dem dekodierten Signal und hält es auf der Tonhöhe"));
            _afc.Click += (_, _) => { _s.AutoCenter = _afc.IsChecked == true; _dirty = true; };
            _cluster = new ToggleButton { Content = "Cluster", IsChecked = s.ClusterOn, Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8, Foreground = ClusterTextBrush };
            ToolTip.SetTip(_cluster, Lang.T("Cluster sì / no: nominativi del DX cluster (via Log4OM) sulla cascata in azzurro ◆, accanto a quelli decodificati in verde. Indirizzo e porta in ⚙", "Cluster on / off: DX cluster callsigns (via Log4OM) on the waterfall in light blue ◆, next to the decoded ones in green. Address and port in ⚙", "Cluster activado / desactivado: indicativos del DX cluster (vía Log4OM) en la cascada en azul claro ◆, junto a los decodificados en verde. Dirección y puerto en ⚙", "Cluster activé / désactivé : indicatifs du DX cluster (via Log4OM) sur la cascade en bleu clair ◆, à côté des décodés en vert. Adresse et port dans ⚙", "Кластер вкл/выкл: позывные DX-кластера (через Log4OM) на водопаде голубым ◆ рядом с декодированными зелёными. Адрес и порт в ⚙", "Cluster an / aus: Rufzeichen aus dem DX-Cluster (über Log4OM) auf dem Wasserfall in Hellblau ◆, neben den dekodierten in Grün. Adresse und Port in ⚙"));
            _cluster.Click += (_, _) => { _s.ClusterOn = _cluster.IsChecked == true; _dirty = true; _engine.StartCluster(); UpdateLabels(); };
            var rec = new Button { Content = "● Rec", Padding = new Thickness(6, 0), FontSize = 10, Opacity = 0.8, Foreground = Brushes.IndianRed };
            ToolTip.SetTip(rec, Lang.T($"Salva l'ultimo minuto di audio in un file WAV (Documenti › {HfSunSdr.Brand.Name}): mandalo se qualcosa non decodifica bene", $"Saves the last minute of audio to a WAV file (Documents › {HfSunSdr.Brand.Name}): send it if something does not decode well", $"Guarda el último minuto de audio en un archivo WAV (Documentos › {HfSunSdr.Brand.Name}): envíalo si algo no se decodifica bien", $"Enregistre la dernière minute d'audio dans un fichier WAV (Documents › {HfSunSdr.Brand.Name}) : envoyez-le si quelque chose se décode mal", $"Сохраняет последнюю минуту звука в WAV-файл (Документы › {HfSunSdr.Brand.Name}): пришлите его, если что-то плохо декодируется", $"Speichert die letzte Minute Audio in eine WAV-Datei (Dokumente › {HfSunSdr.Brand.Name}): schick sie, wenn etwas schlecht dekodiert wird"));
            rec.Click += (_, _) => SaveRecording();
            var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 2, 0) };
            clear.Margin = new Thickness(0);
            var whiteLabel = new TextBlock { Text = "☀", FontSize = 11, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(_sdrFilter, Lang.T("Filtro del suono dall'SDR (stazione seguita con clic destro su una riga dello skimmer): clic per 250 / 500 / 1000 Hz", "Filter of the sound from the SDR (station followed with right-click on a skimmer row): click for 250 / 500 / 1000 Hz"));
            ToolTip.SetTip(_sdrAgc, Lang.T("AGC del suono dall'SDR, un clic per volta: F veloce (0,25 s) → M medio (1 s) → S lento (3 s) → off (il guadagno resta fermo) → F. Veloce per i segnali che sbattono (QSB, QRN), lento per un ascolto più pieno",
                "AGC of the sound from the SDR, one click at a time: F fast (0.25 s) → M medium (1 s) → S slow (3 s) → off (the gain stays where it is) → F. Fast for fluttering signals (QSB, QRN), slow for a fuller sound"));
            ToolTip.SetTip(_sdrVol, Lang.T("Volume del suono dall'SDR", "Volume of the sound from the SDR"));
            _sdrFilter.Click += (_, _) => { _s.SdrAudioWidth = _s.SdrAudioWidth switch { 250 => 500, 500 => 1000, _ => 250 }; _dirty = true; SyncSdrBar(); };
            _sdrAgc.Click += (_, _) =>
            {
                // F → M → S → off → F
                if (!_s.SdrAudioAgc) { _s.SdrAudioAgc = true; _s.SdrAudioAgcSpeed = 1; }
                else if (_s.SdrAudioAgcSpeed >= 3) _s.SdrAudioAgc = false;
                else _s.SdrAudioAgcSpeed = Math.Max(1, _s.SdrAudioAgcSpeed) + 1;
                _dirty = true; SyncSdrBar();
            };
            _sdrSpk.Content = _sdrSpkIcon;
            SyncSpeaker();
            ToolTip.SetTip(_sdrSpk, Lang.T("Monitor (suono dall'SDR): acceso, si sente dal PC la frequenza del VFO A presa dal flusso IQ, e il suono segue la manopola; se segui una stazione dello skimmer si sente quella. Lo stesso del Monitor nel menu di una riga dello skimmer",
                "Monitor (sound from the SDR): on, the VFO A frequency is heard from the PC, taken from the IQ stream, and the sound follows the dial; if you follow a skimmer station you hear that one. The same as Monitor in the menu of a skimmer row"));
            _sdrSpk.Click += (_, _) => ToggleSpeaker();
            ToolTip.SetTip(_sdrMute, Lang.T("Suono dall'SDR muto / acceso (il volume resta quello scelto)", "Sound from the SDR muted / on (the volume stays as set)"));
            _sdrMute.Click += (_, _) => { _s.SdrAudioMute = _sdrMute.IsChecked == true; _dirty = true; SyncSdrBar(); };
            ToolTip.SetTip(_sdrNr, Lang.T("NR: riduzione del rumore a rete neurale (HamNoise, modello CW) sul suono dall'SDR. Solo per l'ascolto: il decodificatore riceve sempre il segnale vero. Usa circa mezzo core del processore e aggiunge circa 60 ms di ritardo. Il cursore accanto dice quanto",
                "NR: neural-network noise reduction (HamNoise, CW model) on the sound from the SDR. Listening only: the decoder always gets the real signal. Uses about half a processor core and adds about 60 ms of delay. The slider next to it sets how much"));
            _sdrNr.Click += (_, _) => { _s.SdrAudioNr = _sdrNr.IsChecked == true; _dirty = true; SyncSdrBar(); };
            ToolTip.SetTip(_sdrNrLevel, Lang.T("Quanto NR: 100 % solo il suono ripulito, 50 % metà ripulito e metà originale (più naturale, un segno debole non sparisce), 0 % l'originale",
                "How much NR: 100 % only the cleaned sound, 50 % half cleaned and half original (more natural, a weak sign does not vanish), 0 % the original"));
            _sdrNrLevel.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty && !_sdrSync) { _s.SdrAudioNrLevel = (int)Math.Round(_sdrNrLevel.Value); _dirty = true; } };
            _sdrVol.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty && !_sdrSync) { _s.SdrAudioVolume = (int)Math.Round(_sdrVol.Value); _dirty = true; } };
            SyncSdrBar();
            ToolTip.SetTip(_decSdr, Lang.T("Decodifica dall'SDR: acceso, il decodificatore ascolta la frequenza del VFO A presa dal flusso IQ dello skimmer (filtro qui accanto) invece della scheda audio della radio. Se l'IQ non arriva il tasto diventa grigio e si decodifica dalla radio",
                "Decode from the SDR: on, the decoder listens to the VFO A frequency taken from the skimmer IQ stream (filter next to it) instead of the radio sound card. If no IQ arrives the button turns grey and decoding comes from the radio"));
            ToolTip.SetTip(_decWidth, Lang.T("Filtro del decodificatore dall'SDR: clic per 500 / 250 / 150 Hz", "Filter of the decoder from the SDR: click for 500 / 250 / 150 Hz"));
            _decSdr.Click += (_, _) =>
            {
                _s.DecodeFromSdr = _decSdr.IsChecked == true; _dirty = true;
                _engine.SdrAudioPitch = _engine.RadioPitch(out _) ?? _s.PitchHz;
                SyncDecSdr();
                Log(_s.DecodeFromSdr ? Lang.T($"Decodifica dall'SDR (VFO A, filtro {_s.SdrDecodeWidth} Hz)", $"Decoding from the SDR (VFO A, {_s.SdrDecodeWidth} Hz filter)") : Lang.T("Decodifica dall'audio della radio", "Decoding from the radio audio"));
            };
            _decWidth.Click += (_, _) => { _s.SdrDecodeWidth = _s.SdrDecodeWidth switch { 500 => 250, 250 => 150, _ => 500 }; _dirty = true; SyncDecSdr(); };
            SyncDecSdr();
            var sdrGap = new Border { Width = 8 };
            var decGap = new Border { Width = 8 };
            tools.Children.AddRange(new Control[] { _sdrSpk, _sdrMute, _sdrVol, _sdrLabel, _sdrFilter, _sdrAgc, _sdrNr, _sdrNrLevel, sdrGap, _decSdr, _decWidth, decGap, whiteLabel, _white, _cluster, _afc, rec, clear });
            // DX Alert, Pile Up e Contest stanno nella riga sotto la barra (a sinistra), sia in Decodifica sia in Skimmer
            foreach (var mb in new TemplatedControl[] { _hunt, _pileBtn, _contest, _b599 }) mb.FontSize = 10;
            _modeBox.Children.AddRange(new Control[] { _hunt, _pileBtn, _contest, _b599 });
            _modeHostDecode.Children.Add(_modeBox);
            // cascata | bordo da trascinare | livello | testo
            var dp = new Grid { RowDefinitions = new RowDefinitions($"{s.WaterfallHeight.ToString(CultureInfo.InvariantCulture)},5,Auto,*") };
            var split = new GridSplitter { ResizeDirection = GridResizeDirection.Rows, Background = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), MinHeight = 5 };
            ToolTip.SetTip(split, Lang.T("Trascina per allargare o stringere la cascata", "Drag to enlarge or shrink the waterfall", "Arrastra para agrandar o reducir la cascada", "Tirez pour agrandir ou réduire la cascade", "Потяните, чтобы увеличить или уменьшить водопад", "Ziehen, um den Wasserfall zu vergrößern oder zu verkleinern"));
            Grid.SetRow(_wf, 0); Grid.SetRow(split, 1); Grid.SetRow(_level, 2);
            dp.Children.Add(_wf);
            dp.Children.Add(split);
            dp.Children.Add(_level);
            dp.RowDefinitions[0].MinHeight = 60;
            dp.RowDefinitions[3].MinHeight = 40;
            split.DragCompleted += (_, _) => { _s.WaterfallHeight = Math.Round(dp.RowDefinitions[0].ActualHeight); _dirty = true; };
            // pulsanti su un rigo loro, sopra il testo: non lo coprono più
            var rxGrid = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
            Grid.SetRow(tools, 0); Grid.SetRow(_rxScroll, 1);
            _modeHostDecode.Margin = new Thickness(2, 2, 0, 1);
            Grid.SetRow(_modeHostDecode, 0);
            rxGrid.Children.Add(_modeHostDecode);
            tools.Margin = new Thickness(0, 2, 2, 1);
            rxGrid.Children.Add(tools);
            rxGrid.Children.Add(_rxScroll);
            Grid.SetRow(rxGrid, 3);
            dp.Children.Add(rxGrid);
            _decodePanel = dp;

            // ---- skimmer
            var list = _skimList = new ListBox { ItemsSource = _rows, FontFamily = Mono, FontSize = 12, Background = Brushes.Transparent };
            list.ItemTemplate = new FuncDataTemplate<SkimmerRow>((r, _) =>
            {
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("20,70,76,40,26,24,*") };
                g.Children.Add(Cell("Mark1", 0, BandStrip.LastBrush));
                g.Children.Add(Cell("Mark2", 0, BandStrip.PrevBrush));
                var freq = Cell("Freq", 1, Brushes.LightSkyBlue);
                freq.Bind(TextBlock.ForegroundProperty, new Binding("FreqBrush"));
                g.Children.Add(freq);
                var call = Cell("CallText", 2, Brushes.Gold);
                call.FontWeight = FontWeight.Bold;
                call.Bind(TextBlock.ForegroundProperty, new Binding("CallBrush"));
                call.Bind(TextBlock.TextDecorationsProperty, new Binding("CallDecorations"));
                g.Children.Add(call);
                var pfx = Cell("Pfx", 3, Brushes.LightGray);
                pfx.Bind(ToolTip.TipProperty, new Binding("Country"));
                g.Children.Add(pfx);
                var cq = Cell("Cq", 4, Brushes.Black);
                cq.Background = new SolidColorBrush(Color.FromRgb(0, 200, 230));
                cq.FontWeight = FontWeight.Bold;
                cq.HorizontalAlignment = HorizontalAlignment.Left;
                cq.Bind(IsVisibleProperty, new Binding("Cq") { Converter = Avalonia.Data.Converters.StringConverters.IsNotNullOrEmpty });
                g.Children.Add(cq);
                g.Children.Add(Cell("Wpm", 5, Brushes.Gray));
                // testo con i rapporti (599, 5NN, 579…) in grassetto giallo
                var text = new ReportText { Foreground = _textBrush, TextTrimming = TextTrimming.CharacterEllipsis, [!ReportText.SourceProperty] = new Binding("Text") };
                Grid.SetColumn(text, 6);
                text.Bind(ToolTip.TipProperty, new Binding("Tip"));
                g.Children.Add(text);
                // clic destro: cerca il nominativo su QRZ.com; «Block»: il nominativo della riga lo sceglie l'operatore
                var menu = new ContextMenu();
                menu.Opening += (_, e) =>
                {
                    if (g.DataContext is not SkimmerRow row) { e.Cancel = true; return; }
                    string c = row.Call;
                    var items = new List<Control>();
                    if (c.Length > 0)
                    {
                        var lookup = new MenuItem { Header = Lang.T($"Cerca {c} su QRZ.com", $"Lookup {c} on QRZ.com", $"Buscar {c} en QRZ.com", $"Chercher {c} sur QRZ.com", $"Найти {c} на QRZ.com", $"{c} auf QRZ.com suchen") };
                        lookup.Click += (_, _) => LookupQrz(c);
                        items.Add(lookup);
                    }
                    long hz = row.FrequencyHz;
                    {
                        // ascolto dall'SDR: il testo del canale nella finestra di decodifica, la radio resta dov'è
                        bool on = _engine.ListenId == row.Id;
                        bool heard = Monitoring(row);
                        var monitor = new MenuItem { Header = heard ? Lang.T("Ferma il monitor (suono dall'SDR)", "Stop monitor (sound from the SDR)") : Lang.T($"Monitor {(c.Length > 0 ? c : Qrg(hz))} (suono dall'SDR)", $"Monitor {(c.Length > 0 ? c : Qrg(hz))} (sound from the SDR)"), IsEnabled = _s.SdrAudioOn };
                        ToolTip.SetTip(monitor, Lang.T("Si sente la stazione dal PC, presa dal flusso IQ dell'SDR; la radio e la decodifica restano dove sono. Un altro Monitor passa il suono all'altra stazione",
                            "The station is heard from the PC, taken from the SDR IQ stream; the radio and the decoding stay where they are. Another Monitor moves the sound to that station"));
                        monitor.Click += (_, _) => { if (heard) StopMonitor(Lang.T("fermato", "stopped")); else StartMonitor(row.FrequencyHz, row.Id, row.Call, fromQsy: false, ofFollow: false); };
                        var listen = new MenuItem { Header = on ? Lang.T("Smetti di seguire sull'SDR (torna alla radio)", "Stop following on the SDR (back to the radio)") : Lang.T($"Segui {(c.Length > 0 ? c : Qrg(hz))} sull'SDR (la radio resta qui)", $"Follow {(c.Length > 0 ? c : Qrg(hz))} on the SDR (the radio stays here)") };
                        ToolTip.SetTip(listen, Lang.T("Il testo che lo skimmer decodifica su quel segnale va nella finestra di decodifica, senza muovere la radio. Torna alla radio: lo stesso menu, Esc, oppure una QSY",
                            "The text the skimmer decodes on that signal goes to the decode window, without moving the radio. Back to the radio: the same menu, Esc, or a QSY"));
                        listen.Click += (_, _) => { if (on) StopListen(Lang.T("fermato", "stopped")); else StartListen(row); };
                        if (items.Count > 0) items.Add(new Separator());
                        items.Add(monitor);
                        items.Add(listen);
                        // mentre si sente: filtro, volume e AGC del suono dall'SDR, senza aprire ⚙
                        if (heard && _engine.SdrAudioDevice != null)
                        {
                            var filt = new List<MenuItem>();
                            foreach (int fw in new[] { 250, 500, 1000 })
                            {
                                var mi = new MenuItem { Header = (_s.SdrAudioWidth == fw ? "✓ " : "    ") + fw + " Hz" };
                                mi.Click += (_, _) => { _s.SdrAudioWidth = fw; _s.Save(); SyncSdrBar(); };
                                filt.Add(mi);
                            }
                            items.Add(new MenuItem { Header = Lang.T($"Filtro SDR: {_s.SdrAudioWidth} Hz", $"SDR filter: {_s.SdrAudioWidth} Hz"), ItemsSource = filt });
                            var vols = new List<MenuItem>();
                            foreach (int v in new[] { 20, 40, 70, 100, 130, 160, 200 })
                            {
                                var mi = new MenuItem { Header = (_s.SdrAudioVolume == v ? "✓ " : "    ") + v + " %" };
                                mi.Click += (_, _) => { _s.SdrAudioVolume = v; _s.Save(); SyncSdrBar(); };
                                vols.Add(mi);
                            }
                            items.Add(new MenuItem { Header = Lang.T($"Volume SDR: {_s.SdrAudioVolume} %", $"SDR volume: {_s.SdrAudioVolume} %"), ItemsSource = vols });
                            var agcs = new List<MenuItem>();
                            foreach (var (sp, name) in new[] { (1, Lang.T("Veloce (0,25 s)", "Fast (0.25 s)")), (2, Lang.T("Medio (1 s)", "Medium (1 s)")), (3, Lang.T("Lento (3 s)", "Slow (3 s)")), (0, Lang.T("Spento", "Off")) })
                            {
                                bool cur = sp == 0 ? !_s.SdrAudioAgc : _s.SdrAudioAgc && _s.SdrAudioAgcSpeed == sp;
                                var mi = new MenuItem { Header = (cur ? "✓ " : "    ") + name };
                                mi.Click += (_, _) => { if (sp == 0) _s.SdrAudioAgc = false; else { _s.SdrAudioAgc = true; _s.SdrAudioAgcSpeed = sp; } _s.Save(); SyncSdrBar(); };
                                agcs.Add(mi);
                            }
                            items.Add(new MenuItem { Header = Lang.T($"AGC SDR: {AgcLabel()[4..]}", $"SDR AGC: {AgcLabel()[4..]}"), ItemsSource = agcs });
                        }
                    }
                    if (_engine.LockedCall(hz) is { } locked)
                    {
                        var un = new MenuItem { Header = Lang.T($"Sblocca {locked}", $"Unblock {locked}") };
                        un.Click += (_, _) => { _engine.UnlockCall(hz); UpdateSkimmer(); };
                        if (items.Count > 0) items.Add(new Separator());
                        items.Add(un);
                    }
                    else
                    {
                        // il nominativo della riga e gli altri del suo testo (prima chi fa run): quello scelto resta
                        var cands = new List<string>();
                        if (c.Length > 0) cands.Add(c);
                        foreach (var x in _engine.CandidateCalls(row.FullText)) if (!cands.Contains(x) && cands.Count < 6) cands.Add(x);
                        if (cands.Count > 0 && items.Count > 0) items.Add(new Separator());
                        foreach (var x in cands)
                        {
                            var bl = new MenuItem { Header = $"Block {x}" };
                            ToolTip.SetTip(bl, Lang.T($"Su questa frequenza resta {x}, qualunque nominativo arrivi nel testo (anche per gli spot). «Sblocca» nello stesso menu",
                                $"This frequency keeps {x}, whatever callsigns come in the text (spots included). «Unblock» in the same menu"));
                            bl.Click += (_, _) => { _engine.LockCall(hz, x); UpdateSkimmer(); };
                            items.Add(bl);
                        }
                    }
                    if (items.Count == 0) { e.Cancel = true; return; }
                    menu.ItemsSource = items;
                };
                g.ContextMenu = menu;
                g.Background = Brushes.Transparent;   // il clic destro arriva anche negli spazi vuoti della riga
                g.Bind(Panel.BackgroundProperty, new Binding("RowBrush"));   // chiaro col mouse sulla tacca nella striscia
                g.Bind(Visual.OpacityProperty, new Binding("RowOpacity"));    // stazione in pausa: attenuata
                // mouse sulla riga: triangolo verde sotto la sua stazione nella striscia della banda
                // e se la striscia è ingrandita e la stazione è fuori vista, la striscia scorre fino a lei
                g.PointerEntered += (_, _) => { if (g.DataContext is SkimmerRow row) { if (_stripMark != null) _stripMark.MarkHz = row.FrequencyHz; if (!PileActive) _strip.Reveal(row.FrequencyHz); } };   // nel pile-up la vista resta ferma sul DX
                g.PointerExited += (_, _) => { if (_stripMark != null) _stripMark.MarkHz = 0; _strip.Reveal(0); };
                return g;
            });
            list.DoubleTapped += (_, _) => { if (list.SelectedItem is SkimmerRow r) OpenFromSkimmer(r); };
            ToolTip.SetTip(list, Lang.T("Doppio clic: la radio va sul segnale e si passa alla decodifica, con il testo che lo skimmer aveva già decodificato", "Double-click: the radio goes to the signal and switches to Decode, with the text the skimmer had already decoded", "Doble clic: la radio va a la señal y pasa a Decodificar, con el texto que el skimmer ya había decodificado", "Double-clic : la radio va sur le signal et passe en Décodage, avec le texte que le skimmer avait déjà décodé", "Двойной щелчок: трансивер переходит на сигнал и включает Декодер с текстом, который скиммер уже декодировал", "Doppelklick: das Funkgerät geht auf das Signal und wechselt zu Dekodieren, mit dem Text, den der Skimmer schon dekodiert hatte"));
            var skimInfo = new TextBlock { Name = "skimInfo", FontSize = 10, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0) };
            var skBar = new DockPanel { Margin = new Thickness(0, 0, 0, 2) };
            _skimOn = new ToggleButton { Content = "Skimmer ON", IsChecked = true, FontSize = 10, Padding = new Thickness(6, 1) };
            ToolTip.SetTip(_skimOn, Lang.T("Lo skimmer continua a lavorare anche quando passi alla decodifica o alle macro (spot verdi e 599 compresi). Spegnilo qui se non ti serve", "The skimmer keeps working when you switch to Decode or Macros (green spots and 599s included). Turn it off here when you don't need it", "El skimmer sigue funcionando cuando pasas a Decodificar o Macros (spots verdes y 599 incluidos). Apágalo aquí cuando no lo necesites", "Le skimmer continue de fonctionner quand vous passez en Décodage ou Macro (spots verts et 599 compris). Éteignez-le ici quand vous n'en avez pas besoin", "Скиммер продолжает работать, когда вы переходите в Декодер или Макросы (включая зелёные споты и 599). Выключите его здесь, когда он не нужен", "Der Skimmer läuft weiter, wenn du zu Dekodieren oder Makros wechselst (grüne Spots und 599 inklusive). Hier ausschalten, wenn du ihn nicht brauchst"));
            _skimOn.Click += (_, _) => SetSkimmerOn(_skimOn.IsChecked == true);
            var openJournal = new MenuItem { Header = Lang.T("Apri la cartella del giornale dello skimmer", "Open the skimmer journal folder") };
            openJournal.Click += (_, _) =>
            {
                try { System.IO.Directory.CreateDirectory(JournalFolder); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(JournalFolder) { UseShellExecute = true }); }
                catch (Exception ex) { Log(ex.Message); }
            };
            _skimOn.ContextMenu = new ContextMenu { ItemsSource = new[] { openJournal } };
            DockPanel.SetDock(_skimOn, Dock.Right);
            skBar.Children.Add(_skimOn);
            // ● REC: l'IQ che entra nello skimmer in un WAV (Documenti › CWKey › IQ), da riprodurre poi come sorgente
            _iqRec = new ToggleButton { Content = "● REC", FontSize = 10, Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 0) };
            ToolTip.SetTip(_iqRec, _recTip = Lang.T("Registra l'IQ dello skimmer in un WAV stereo 16 bit (Documenti › CWKey › IQ; 96 kHz ≈ 23 MB al minuto), con centro e ora nell'intestazione come HDSDR e SDRuno. Si riproduce scegliendo in ⚙ › Radio «Registrazione IQ (file WAV)». Clic destro: apri la cartella",
                "Records the skimmer IQ to a 16-bit stereo WAV (Documents › CWKey › IQ; 96 kHz ≈ 23 MB per minute), with centre and time in the header as HDSDR and SDRuno do. Play it back by choosing «IQ recording (WAV file)» in ⚙ › Radio. Right-click: open the folder"));
            _iqRec.Click += (_, _) =>
            {
                // riproducendo un file IQ il tasto è pausa / riprendi
                if (_engine.WavPlayback is { } wav) { wav.Paused = !wav.Paused; UpdateRecButton(); return; }
                if (_iqRec.IsChecked == true)
                {
                    if (_engine.StartIqRecording() is { } err) { _iqRec.IsChecked = false; Log(Lang.T("REC IQ non avviato: ", "IQ REC not started: ") + err); }
                }
                else _engine.StopIqRecording();
                UpdateRecButton();
            };
            var openIq = new MenuItem { Header = Lang.T("Apri la cartella delle registrazioni IQ", "Open the IQ recordings folder") };
            openIq.Click += (_, _) =>
            {
                try { System.IO.Directory.CreateDirectory(Engine.IqFolder); System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Engine.IqFolder) { UseShellExecute = true }); }
                catch (Exception ex) { Log(ex.Message); }
            };
            _iqRec.ContextMenu = new ContextMenu { ItemsSource = new[] { openIq } };
            DockPanel.SetDock(_iqRec, Dock.Right);
            skBar.Children.Add(_iqRec);
            // ✕ Clear: l'elenco riparte da zero (le stazioni ancora in aria ritornano da sole)
            var skClear = new Button { Content = "✕ Clear", FontSize = 10, Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 0), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(skClear, Lang.T("Svuota l'elenco dello skimmer: le stazioni che trasmettono ancora ritornano da sole", "Empties the skimmer list: the stations still transmitting come back by themselves"));
            skClear.Click += (_, _) => { _engine.Skimmer?.Clear(); UpdateSkimmer(); Log(Lang.T("Skimmer: elenco svuotato", "Skimmer: list cleared")); };
            DockPanel.SetDock(skClear, Dock.Right);
            skBar.Children.Add(skClear);
            _onlyNew = new ToggleButton { Content = "New only", IsChecked = s.SkimOnlyNew, FontSize = 10, Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 0) };
            ToolTip.SetTip(_onlyNew, Lang.T("Mostra solo i nominativi mai collegati e quelli collegati su un'altra banda (niente doppi), secondo il tuo log", "Shows only callsigns never worked and those worked on another band (no dupes), from your log", "Muestra solo los indicativos nunca trabajados y los trabajados en otra banda (sin duplicados), según tu log", "N'affiche que les indicatifs jamais contactés et ceux contactés sur une autre bande (sans doublons), d'après votre log", "Показывает только ещё не сработанные позывные и сработанные на другом диапазоне (без повторов), по вашему журналу", "Zeigt nur nie gearbeitete Rufzeichen und auf anderem Band gearbeitete (keine Dupes), laut deinem Log"));
            _onlyNew.Click += (_, _) => { _s.SkimOnlyNew = _onlyNew.IsChecked == true; _dirty = true; _skimFilterEpoch++; UpdateSkimmer(); };
            _onlyCq = new ToggleButton { Content = "CQ only", IsChecked = s.SkimOnlyCq, FontSize = 10, Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 0) };
            ToolTip.SetTip(_onlyCq, Lang.T("Mostra solo le stazioni che chiamano CQ (o TEST)", "Shows only stations calling CQ (or TEST)", "Muestra solo las estaciones que llaman CQ (o TEST)", "N'affiche que les stations qui appellent CQ (ou TEST)", "Показывает только станции, дающие CQ (или TEST)", "Zeigt nur Stationen, die CQ (oder TEST) rufen"));
            _onlyCq.Click += (_, _) => { _s.SkimOnlyCq = _onlyCq.IsChecked == true; _dirty = true; _skimFilterEpoch++; UpdateSkimmer(); };
            _only599 = new ToggleButton { Content = "599 only", IsChecked = s.SkimOnly599, FontSize = 10, Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 0) };
            ToolTip.SetTip(_only599, Lang.T("Mostra solo le stazioni che danno un rapporto RST: 599, 5NN, 579, 57N, 559, 449… (insieme a «CQ only»: chi chiama CQ o dà il rapporto)", "Shows only stations giving an RST report: 599, 5NN, 579, 57N, 559, 449… (together with \"CQ only\": those calling CQ or giving the report)", "Muestra solo las estaciones que dan un reporte RST: 599, 5NN, 579, 57N, 559, 449… (junto con «CQ only»: las que llaman CQ o dan el reporte)", "N'affiche que les stations qui donnent un report RST : 599, 5NN, 579, 57N, 559, 449… (avec « CQ only » : celles qui appellent CQ ou donnent le report)", "Показывает только станции, дающие рапорт RST: 599, 5NN, 579, 57N, 559, 449… (вместе с «CQ only»: дающие CQ или рапорт)", "Zeigt nur Stationen, die einen RST-Rapport geben: 599, 5NN, 579, 57N, 559, 449… (zusammen mit „CQ only“: CQ-Rufer oder Rapport)"));
            _only599.Click += (_, _) => { _s.SkimOnly599 = _only599.IsChecked == true; _dirty = true; _skimFilterEpoch++; UpdateSkimmer(); };
            _onlyCalls = new ToggleButton { Content = "Trust", IsChecked = s.SkimTrust, FontSize = 10, Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 0) };
            ToolTip.SetTip(_onlyCalls, _trustTip = Lang.T("Trust: mostra solo le righe decodificate bene (nominativo affidabile, oppure testo leggibile secondo la sicurezza di DeepCW e le parole sensate). Spento: si vedono tutte", "Trust: shows only well decoded rows (trusted callsign, or readable text by DeepCW confidence and sensible words). Off: all rows are shown", "Trust: muestra solo las filas bien decodificadas (indicativo fiable, o texto legible según la seguridad de DeepCW y las palabras con sentido). Apagado: se ven todas", "Trust : n'affiche que les lignes bien décodées (indicatif fiable, ou texte lisible selon la confiance de DeepCW et les mots sensés). Éteint : toutes les lignes s'affichent", "Trust: показывает только хорошо декодированные строки (надёжный позывной или читаемый текст по уверенности DeepCW и осмысленным словам). Выкл.: видны все", "Trust: zeigt nur gut dekodierte Zeilen (verlässliches Rufzeichen oder lesbarer Text nach DeepCW-Sicherheit und sinnvollen Wörtern). Aus: alle Zeilen sichtbar"));
            _onlyCalls.Click += (_, _) => { _s.SkimTrust = _onlyCalls.IsChecked == true; _dirty = true; _skimFilterEpoch++; UpdateSkimmer(); };
            DockPanel.SetDock(_onlyCalls, Dock.Right);
            DockPanel.SetDock(_onlyNew, Dock.Right);
            DockPanel.SetDock(_onlyCq, Dock.Right);
            DockPanel.SetDock(_only599, Dock.Right);
            skBar.Children.Add(_onlyCalls);
            skBar.Children.Add(_onlyNew);
            skBar.Children.Add(_onlyCq);
            skBar.Children.Add(_only599);
            // larghezza di banda dello skimmer: un clic e riparte con la nuova larghezza
            var bwButtons = new List<(ToggleButton b, int rate)>();
            foreach (int rate in new[] { 48000, 96000, 192000 })
            {
                var b = new ToggleButton { Content = $"{rate / 1000} kHz", IsChecked = _s.IqRate == rate, FontSize = 10, Padding = new Thickness(6, 1), Margin = new Thickness(0, 0, 3, 0) };
                ToolTip.SetTip(b, Lang.T("Larghezza di banda dello skimmer", "Skimmer bandwidth", "Ancho de banda del skimmer", "Largeur de bande du skimmer", "Полоса скиммера", "Skimmer-Bandbreite"));
                int r = rate;
                b.Click += (_, _) =>
                {
                    _s.IqRate = r; _dirty = true;
                    foreach (var (bb, rr) in bwButtons) bb.IsChecked = rr == r;
                    if (_engine.SkimmerOn) _engine.SetSkimmer(true);
                };
                bwButtons.Add((b, rate));
                DockPanel.SetDock(b, Dock.Left);
                skBar.Children.Add(b);
            }
            _bwButtons = bwButtons;
            // «OVL» rosso accanto alle larghezze: l'SDRplay è in sovraccarico (o lo era fino a 3 s fa)
            DockPanel.SetDock(_ovl, Dock.Left);
            ToolTip.SetTip(_ovl, Lang.T("SDRplay in sovraccarico: aumenta la riduzione di guadagno o l'LNA in ⚙", "SDRplay overload: increase the gain reduction or LNA state in ⚙"));
            skBar.Children.Add(_ovl);
            {
                Button Step(string text, int d)
                {
                    var b = new Button { Content = text, FontSize = 11, Padding = new Thickness(6, 0), MinHeight = 0, VerticalAlignment = VerticalAlignment.Center };
                    b.Click += (_, _) => StepLna(d);
                    return b;
                }
                _lnaPanel.Children.Add(Step("−", -1));
                _lnaPanel.Children.Add(_lnaText);
                _lnaPanel.Children.Add(Step("+", +1));
                _lnaAuto.IsChecked = _s.RspAutoLna;
                _lnaAuto.Click += (_, _) =>
                {
                    _s.RspAutoLna = _lnaAuto.IsChecked == true; _dirty = true;
                    bool hadAuto = _engine.AutoLna.Extra > 0;
                    _engine.AutoLna.Reset();
                    if (hadAuto) _engine.ApplyRspOptions();   // spento: si torna subito al valore scelto a mano
                    UpdateLnaLabel();
                };
                ToolTip.SetTip(_lnaAuto, Lang.T("LNA automatico: se l'SDRplay va spesso in sovraccarico (3 volte in un minuto, o per più di 2 s) l'LNA sale di una tacca; dopo 5 minuti senza sovraccarichi torna giù, mai sotto il valore scelto con − / +.",
                                                "Auto LNA: if the SDRplay overloads often (3 times in a minute, or for more than 2 s) the LNA goes up one step; after 5 minutes without overload it comes back down, never below the value set with − / +."));
                _lnaPanel.Children.Add(_lnaAuto);
                ToolTip.SetTip(_lnaPanel, Lang.T("LNA dell'SDRplay: + attenua di più (contro il sovraccarico), − rende più sensibile. Cambia subito, senza scollegare la radio.",
                                                 "SDRplay LNA state: + attenuates more (against overload), − makes it more sensitive. Applies at once, without disconnecting the radio."));
                DockPanel.SetDock(_lnaPanel, Dock.Left);
                skBar.Children.Add(_lnaPanel);
            }
            DockPanel.SetDock(_modeHostSkim, Dock.Left);
            _modeHostSkim.Margin = new Thickness(6, 0, 0, 0);
            skBar.Children.Add(_modeHostSkim);
            skBar.Children.Add(skimInfo);
            var sp = new DockPanel { IsVisible = false };
            DockPanel.SetDock(skBar, Dock.Top);
            DockPanel.SetDock(_strip, Dock.Top);
            DockPanel.SetDock(_info599, Dock.Top);
            sp.Children.Add(skBar);
            sp.Children.Add(_strip);
            // sotto la striscia: triangolo verde sotto la stazione su cui c'è il mouse nell'elenco (fa anche da spazio)
            _stripMark = new StripMarker(_strip) { Margin = new Thickness(0, 2, 0, 4) };
            DockPanel.SetDock(_stripMark, Dock.Top);
            sp.Children.Add(_stripMark);
            sp.Children.Add(_info599);
            _info599.IsVisible = false;
            ToolTip.SetTip(_info599, Lang.T("Ultimi due 599 del DX: frequenze, distanza tra loro e direzione. Con tre o più 599 riconosce lo schema (fisso, sale, scende, avanti e indietro) e indica con la freccia azzurra vuota dove probabilmente ascolterà dopo. Clic: la trasmissione (VFO B, split) va lì", "The DX's last two 599s: frequencies, spacing and direction. With three or more 599s it recognises the pattern (fixed, going up, going down, back and forth) and shows with the empty cyan arrow where it will probably listen next. Click: transmit (VFO B, split) goes there", "Los dos últimos 599 del DX: frecuencias, separación y dirección. Con tres o más 599 reconoce el patrón (fijo, subiendo, bajando, adelante y atrás) y muestra con la flecha cian vacía dónde escuchará probablemente después. Clic: la transmisión (VFO B, split) va allí", "Les deux derniers 599 du DX : fréquences, écart et direction. Avec trois 599 ou plus il reconnaît le schéma (fixe, en montée, en descente, aller-retour) et montre avec la flèche cyan vide où il écoutera probablement ensuite. Clic : l'émission (VFO B, split) y va", "Два последних 599 у DX: частоты, разнос и направление. При трёх и более 599 распознаёт схему (на месте, вверх, вниз, туда-обратно) и пустой голубой стрелкой показывает, где он, вероятно, будет слушать дальше. Щелчок: передача (VFO B, split) идёт туда", "Die letzten zwei 599 des DX: Frequenzen, Abstand und Richtung. Ab drei 599 erkennt es das Muster (fest, aufwärts, abwärts, hin und her) und zeigt mit dem leeren cyanfarbenen Pfeil, wo er wahrscheinlich als Nächstes hört. Klick: Senden (VFO B, Split) geht dorthin"));
            _info599.PointerPressed += async (_, _) =>
            {
                long next = _strip.NextHz;
                if (next <= 0 || _engine.Tci == null) return;
                if (_s.XitOn) { _s.XitOn = false; _xitSplit = false; _xit.IsChecked = false; _dirty = true; }
                await _engine.Tci.SetFreqBAsync(next);
                if (!_engine.Tci.Split) await _engine.Tci.SetSplitAsync(true);
            };
            ToolTip.SetTip(_strip, Lang.T("Frecce: rossa = ultimo 599, arancione = penultimo. Clic: ascolto (VFO A). Clic destro: trasmissione in split (VFO B). Rotella: zoom", "Arrows: red = last 599, orange = the one before. Click: listen (VFO A). Right-click: transmit in split (VFO B). Wheel: zoom", "Flechas: roja = último 599, naranja = el anterior. Clic: escucha (VFO A). Clic derecho: transmisión en split (VFO B). Rueda: zoom", "Flèches : rouge = dernier 599, orange = le précédent. Clic : écoute (VFO A). Clic droit : émission en split (VFO B). Molette : zoom", "Стрелки: красная = последний 599, оранжевая = предыдущий. Щелчок: приём (VFO A). Правый щелчок: передача в split (VFO B). Колесо: масштаб", "Pfeile: rot = letztes 599, orange = das davor. Klick: Hören (VFO A). Rechtsklick: Senden im Split (VFO B). Mausrad: Zoom"));
            _strip.DragMovesCenter = _s.MoveDdsCenter && !_s.IsFlex && !_s.IsIcom;
            _strip.CenterDragged += async delta =>
            {
                if (_engine.Tci is HfSunSdr.Tci.TciClient tci && tci.DdsHz > 0)
                {
                    long to = tci.DdsHz + delta;
                    Engine.LogToFile($"Centro di ExpertSDR3 spostato da CWKey: {tci.DdsHz} → {to} Hz");
                    await tci.SetDdsAsync(to);
                }
            };
            _strip.LeftClicked += async hz => { if (_engine.Tci != null) await _engine.Tci.SetFreqAAsync(hz); };
            _stripTip = ToolTip.GetTip(_strip);
            _strip.StationHover += OnStripHover;
            _strip.ViewChanged += () => _stripMark?.InvalidateVisual();
            _strip.RightClicked += async hz =>
            {
                if (_engine.Tci == null) return;
                // uno split scelto a mano sulla striscia prende il posto dell'XIT
                if (_s.XitOn) { _s.XitOn = false; _xitSplit = false; _xit.IsChecked = false; _dirty = true; }
                await _engine.Tci.SetFreqBAsync(hz);
                if (!_engine.Tci.Split) await _engine.Tci.SetSplitAsync(true);
            };
            sp.Children.Add(list);
            _skimPanel = sp;
            _skimInfo = skimInfo;

            // ---- trasmissione
            var macros = new UniformGrid { Columns = 4, Rows = 2, Margin = new Thickness(0, 3, 0, 0) };
            for (int i = 0; i < 8; i++)
            {
                int idx = i;
                var b = new Button { Padding = new Thickness(4, 1), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(1), HorizontalContentAlignment = HorizontalAlignment.Left };
                b.Click += (_, _) => SendMacro(_shiftBank ? idx + 8 : idx);
                b.AddHandler(PointerPressedEvent, (_, e) => SetShiftBank((e.KeyModifiers & KeyModifiers.Shift) != 0), Avalonia.Interactivity.RoutingStrategies.Tunnel);
                _macroButtons[i] = b;
                macros.Children.Add(b);
            }
            _tx = new TextBox { Watermark = Lang.T("Testo da trasmettere (Invio)", "Text to send (Enter)", "Texto a enviar (Intro)", "Texte à envoyer (Entrée)", "Текст для передачи (Enter)", "Zu sendender Text (Enter)"), FontFamily = Mono, Padding = new Thickness(4, 0), MinHeight = 34, VerticalContentAlignment = VerticalAlignment.Center };
            _tx.KeyDown += (_, e) => { if (e.Key == Key.Enter) { SendText(_tx.Text ?? ""); _tx.Text = ""; e.Handled = true; } };
            _txWpm = new NumericUpDown { Minimum = 5, Maximum = 60, Value = s.TxWpm, Increment = 1, FormatString = "0", Width = 40, MinWidth = 40, MinHeight = 24, Padding = new Thickness(4, 0), ShowButtonSpinner = false, FontFamily = Mono, HorizontalContentAlignment = HorizontalAlignment.Center };
            ToolTip.SetTip(_txWpm, Lang.T("Velocità di trasmissione in WPM (rotella o frecce su e giù)", "Transmit speed in WPM (wheel or up/down arrows)", "Velocidad de transmisión en WPM (rueda o flechas arriba/abajo)", "Vitesse d'émission en WPM (molette ou flèches haut/bas)", "Скорость передачи в WPM (колесо или стрелки вверх/вниз)", "Sendetempo in WPM (Mausrad oder Pfeile auf/ab)"));
            _txWpm.ValueChanged += (_, _) => _s.TxWpm = (int)(_txWpm.Value ?? 22);
            s.Call = "";   // all'avvio il campo è vuoto: il nominativo dell'ultimo QSO non resta lì
            _call = new TextBox { Watermark = Lang.T("Nominativo", "Callsign", "Indicativo", "Indicatif", "Позывной", "Rufzeichen"), Text = "", Width = 132, FontFamily = Mono, FontSize = 15, FontWeight = FontWeight.SemiBold, Padding = new Thickness(4, 0), MinHeight = 34, Height = 34,
                VerticalContentAlignment = VerticalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center };
            // «✕» a destra nel campo: lo svuota con un clic (si vede solo se c'è scritto qualcosa)
            var clearCall = new Button { Content = "✕", IsVisible = false, Focusable = false, FontSize = 11, Padding = new Thickness(4, 0), MinHeight = 0, Height = 22, Margin = new Thickness(0, 0, 2, 0), VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Foreground = Brushes.Gray, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            ToolTip.SetTip(clearCall, Lang.T("Svuota il nominativo", "Clear the callsign", "Borrar el indicativo", "Effacer l'indicatif", "Очистить позывной", "Rufzeichen löschen"));
            clearCall.Click += (_, _) => { _call.Text = ""; _call.Focus(); };
            _call.InnerRightContent = clearCall;
            _call.TextChanged += (_, _) =>
            {
                string c = (_call.Text ?? "").Trim().ToUpperInvariant();
                clearCall.IsVisible = c.Length > 0;
                // un nominativo nuovo (non la correzione di quello scritto) fa partire l'ora d'inizio del QSO
                bool fresh = c.Length > 0 && (_s.Call.Length == 0 || (!c.StartsWith(_s.Call, StringComparison.Ordinal) && !_s.Call.StartsWith(c, StringComparison.Ordinal)));
                if (fresh) _qsoStart = DateTime.UtcNow;
                _s.Call = c;
                _callSentAt = DateTime.UtcNow.AddMilliseconds(400);   // a Log4OM appena si smette di scrivere
                _l4CallAt = _callSentAt;
                UpdateCallHint();
            };
            _call.KeyDown += (_, e) => { if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && _s.ContestMode) { ContestEnter(); e.Handled = true; } };
            var log = new Button { Content = "Log QSO", Padding = new Thickness(8, 1), Background = new SolidColorBrush(Color.FromRgb(40, 100, 60)) };
            ToolTip.SetTip(log, Lang.T("Registra il QSO: lo manda in ADIF a Log4OM (UDP) e lo aggiunge al file .adi (Ctrl + Invio)", "Logs the QSO: sends it as ADIF to Log4OM (UDP) and appends it to the .adi file (Ctrl + Enter)", "Registra el QSO: lo envía como ADIF a Log4OM (UDP) y lo añade al archivo .adi (Ctrl + Intro)", "Enregistre le QSO : l'envoie en ADIF à Log4OM (UDP) et l'ajoute au fichier .adi (Ctrl + Entrée)", "Записывает связь: отправляет её в ADIF в Log4OM (UDP) и дописывает в файл .adi (Ctrl + Enter)", "Loggt das QSO: sendet es als ADIF an Log4OM (UDP) und hängt es an die .adi-Datei an (Strg + Enter)"));
            log.Click += (_, _) => LogQso();
            var stop = new Button { Content = "Stop", Padding = new Thickness(8, 1), Background = new SolidColorBrush(Color.FromRgb(150, 40, 40)) };
            ToolTip.SetTip(stop, Lang.T("Ferma la trasmissione (Esc)", "Stops transmitting (Esc)", "Detiene la transmisión (Esc)", "Arrête l'émission (Échap)", "Останавливает передачу (Esc)", "Stoppt das Senden (Esc)"));
            stop.Click += (_, _) => StopTx();
            var txRow = new DockPanel { Margin = new Thickness(0, 3, 0, 0) };
            var txRight = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 3, Margin = new Thickness(3, 0, 0, 0) };
            var wpmLabel = new TextBlock { Text = "WPM", FontSize = 10, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center };
            // freccette sopra e sotto il numero, dentro la casella WPM: ▲ +1, ▼ −1 (tenendo premuto continua); la rotella c'era già
            _txWpm.MinHeight = 34; _txWpm.Height = 34; _txWpm.VerticalAlignment = VerticalAlignment.Center; _txWpm.VerticalContentAlignment = VerticalAlignment.Center;
            var wpmBox = WithArrows(_txWpm, st => _txWpm.Value = Math.Clamp((_txWpm.Value ?? 22) + st, _txWpm.Minimum, _txWpm.Maximum),
                HorizontalAlignment.Center, new Thickness(0));
            txRight.Children.AddRange(new Control[] { _callHint, _call, wpmBox, wpmLabel, log, stop });
            DockPanel.SetDock(txRight, Dock.Right);
            txRow.Children.Add(txRight);
            txRow.Children.Add(_tx);
            _echo = new TextBlock { FontFamily = Mono, FontSize = 11, Foreground = Brushes.Orange, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(2, 2, 0, 0), Text = " " };

            var bottom = new StackPanel { Margin = new Thickness(6, 0, 6, 6) };
            // la riga arancione con lo storico di ciò che è stato trasmesso: clic destro la cancella
            _echo.Background = Brushes.Transparent;
            ToolTip.SetTip(_echo, Lang.T("Testo trasmesso. Clic destro: cancella lo storico", "Transmitted text. Right-click: clears the history", "Texto transmitido. Clic derecho: borra el historial", "Texte émis. Clic droit : efface l'historique", "Переданный текст. Правый щелчок: очищает историю", "Gesendeter Text. Rechtsklick: löscht den Verlauf"));
            _echo.PointerPressed += (_, e) =>
            {
                if (!e.GetCurrentPoint(_echo).Properties.IsRightButtonPressed) return;
                _echoText.Clear(); _echo.Text = " "; e.Handled = true;
            };
            bottom.Children.AddRange(new Control[] { macros, txRow, _echo });

            var editor = new MacroEditor(_s) { IsVisible = false };
            editor.Changed += () => { RefreshMacros(); _dirty = true; };
            editor.Done += ok => { if (ok) _s.Save(); ShowTab(_tabBeforeMacro); };
            _macroPanel = editor;
            var center = new Grid { Margin = new Thickness(6, 0) };
            center.Children.Add(_decodePanel);
            center.Children.Add(_skimPanel);
            center.Children.Add(_macroPanel);

            var root = new DockPanel { Background = _rootBrush };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(top);
            root.Children.Add(bottom);
            root.Children.Add(center);
            // ingrandimento di tutta l'interfaccia (Ctrl + «+» / «−» / «0»), per gli schermi grandi ad alta risoluzione
            _zoomHost = new LayoutTransformControl { Child = root };
            Content = _zoomHost;
            Opened += (_, _) => ApplyZoom();
            // prima apertura: nominativo e radio, così nessuno trasmette col nominativo di un altro
            Opened += async (_, _) =>
            {
#if PROVA
                await ShowFirstRunAsync();
#else
                if (!(_s.FirstRunDone && _s.MyCall.Length > 0)) await ShowFirstRunAsync();
#endif
            };

            _opacityValue = s.BackgroundOpacity;
            ApplyOpacity();
            ApplyLook();
            RefreshMacros();
            KeyDown += OnKey;
            AddHandler(KeyDownEvent, OnKeyTunnel, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            AddHandler(KeyUpEvent, (_, e) => { if (e.Key is Key.LeftShift or Key.RightShift) SetShiftBank(false); }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            Deactivated += (_, _) => SetShiftBank(false);

            var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Background, (_, _) => Tick());
            timer.Start();
            _engine.Connect();
            UpdateLink();
            _engine.StartSpotServer();
            _engine.StartCat();
            _engine.StartCluster();
            _engine.LoadCalls();
            _engine.LoadCty();
            _wf.CallColor = WorkedBrush;
            _strip.CallColor = WorkedBrush;
            ReloadWorked();
            UpdateContestLook();
            // aggiornamenti: all'avvio e poi ogni 2 ore finché SunKey è aperto
            DispatcherTimer.RunOnce(() => { if (_s.CheckUpdates) CheckForUpdate(); }, TimeSpan.FromSeconds(4));
            new DispatcherTimer(TimeSpan.FromHours(2), DispatcherPriority.Background, (_, _) => { if (_s.CheckUpdates) CheckForUpdate(); }).Start();
            if (_s.SkimmerOn) ShowTab(1);
            if (AppSettings.LoadWarning is { } lw) Flash(lw, 20);
            Closing += (_, _) =>
            {
                if (WindowState == WindowState.Normal && Position.X > -10000) { _s.WinX = Position.X; _s.WinY = Position.Y; _s.WinW = Width; _s.WinH = Height; }   // ridotta a icona: -32000
                _s.Save();
                _journal?.Dispose();
                _engine.Dispose();
            };
        }

        private readonly TextBlock _skimInfo;
        private ToggleButton? _skimOn;
        private ToggleButton? _iqRec;
        private TimeSpan _cpuAt;
        private long _cpuStamp;
        private double _cpuPercent = double.NaN;

        /// <summary>Procesore usato da CWKey (tutti i core), misurato ogni 2 s.</summary>
        private void MeasureCpu()
        {
            try
            {
                long now = System.Diagnostics.Stopwatch.GetTimestamp();
                if (_cpuStamp != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_cpuStamp, now).TotalSeconds < 2) return;
                var cpu = System.Diagnostics.Process.GetCurrentProcess().TotalProcessorTime;
                if (_cpuStamp != 0)
                {
                    double wall = System.Diagnostics.Stopwatch.GetElapsedTime(_cpuStamp, now).TotalSeconds;
                    _cpuPercent = 100 * (cpu - _cpuAt).TotalSeconds / wall / Environment.ProcessorCount;
                }
                _cpuAt = cpu; _cpuStamp = now;
            }
            catch (Exception) { _cpuPercent = double.NaN; }
        }

        /// <summary>« · CPU 12 % · skimmer 35 %» (e i DeepCW ridotti se il PC non ce la fa); arancione sopra l'80 %.</summary>
        private string CpuText()
        {
            double load = _engine.SkimmerLoad;
            bool warn = load > 0.8 || _engine.DeepLimited;
            if (warn) _skimInfo.Foreground = Brushes.Orange; else _skimInfo.Foreground = Brushes.Gray;
            ToolTip.SetTip(_skimInfo, Lang.T($"CPU: tutto CWKey, sui {Environment.ProcessorCount} core del PC. Skimmer: il tempo di calcolo rispetto al tempo reale (sopra il 100 % resta indietro)",
                $"CPU: all of CWKey, over the {Environment.ProcessorCount} cores of the PC. Skimmer: computing time against real time (above 100 % it falls behind)"));
            string s = double.IsNaN(_cpuPercent) ? "" : $" · CPU {_cpuPercent:0} %";
            if (load > 0) s += $" · skimmer {load * 100:0} %";
            if (_engine.DeepLimited) s += Lang.T($" · DeepCW ridotto a {_engine.DeepLimit}", $" · DeepCW cut to {_engine.DeepLimit}");
            return s;
        }

        private HfSunSdr.Dsp.SkimmerJournal? _journal;
        private long _journalCenter;
        private HashSet<int> _journalIds = new();
        private readonly HfSunSdr.Dsp.SkimmerRowGate _rowGate = new();
        private string _trustTip = "", _trustTipNow = "";
        private long _trustTipTicks;

        /// <summary>Nel suggerimento di «Trust»: i segnali nascosti adesso (i più forti per primi) e perché.</summary>
        private void ShowHidden(List<(HfSunSdr.Dsp.SkimmerChannel C, string Why, string Text)> hidden)
        {
            if (Environment.TickCount64 - _trustTipTicks < 1500) return;
            _trustTipTicks = Environment.TickCount64;
            string tip = _trustTip;
            if (hidden.Count > 0)
            {
                hidden.Sort((a, b) => b.C.SnrDb.CompareTo(a.C.SnrDb));
                tip += "\n\n" + Lang.T($"Nascosti adesso: {hidden.Count}", $"Hidden now: {hidden.Count}");
                foreach (var (c, why, text) in hidden.Take(15))
                {
                    string reason = why == "noise" ? Lang.T("rumore", "noise") : why == HfSunSdr.Dsp.SkimmerRowGate.Wait ? Lang.T("sta entrando", "coming in") : Lang.T("testo incerto", "unsure text");
                    tip += $"\n{Qrg(c.FrequencyHz)}  {c.SnrDb:0} dB  {reason}: {HfSunSdr.Dsp.SkimmerJournal.OneLine(text, 45)}";
                }
            }
            if (tip == _trustTipNow) return;
            _trustTipNow = tip;
            ToolTip.SetTip(_onlyCalls, tip);
        }
        private static string JournalFolder => System.IO.Path.Combine(Engine.LogFolder, "Skimmer");

        /// <summary>Il giornale delle stazioni: si apre alla prima stazione, scrive i cambi (stazioni, centro).</summary>
        private void UpdateJournal(HfSunSdr.Dsp.Skimmer sk, IReadOnlyList<HfSunSdr.Dsp.SkimmerChannel> chans)
        {
            if (!_s.SkimJournal) { _journal?.Dispose(); _journal = null; return; }
            try
            {
                if (_journal == null)
                {
                    if (chans.Count == 0) return;
                    _journal = HfSunSdr.Dsp.SkimmerJournal.Create(JournalFolder, DateTime.UtcNow);
                    _journal.Note("START", $"{sk.SampleRate / 1000} kHz, centre {sk.CenterHz / 1000.0:0.000} kHz, radio {_s.Radio}, {(_engine.WavPlayback is { } w ? "IQ file " + w.Name : _engine.Tci is HfSunSdr.Yaesu.YaesuClient yc ? yc.IqName : "")}");
                    _journalCenter = sk.CenterHz;
                }
                if (sk.CenterHz != _journalCenter) { _journal.Note("CENTER", $"{sk.CenterHz / 1000.0:0.000} kHz"); _journalCenter = sk.CenterHz; }
                _journal.Observe(chans, c => _engine.CallOf(c, c.Text.Trim()));
            }
            catch (Exception ex) { Log(Lang.T("Giornale dello skimmer: ", "Skimmer journal: ") + ex.Message); _s.SkimJournal = false; _journal?.Dispose(); _journal = null; }
        }
        /// <summary>Cresce quando cambia un filtro dell'elenco: le righe già mostrate si rivalutano una volta.</summary>
        private int _skimFilterEpoch;
        private string _recTip = "";
        private bool _recTipWav;

        /// <summary>Il tasto ● REC: durata e dimensione mentre registra (e spento se la registrazione si è fermata da sola).</summary>
        private void UpdateRecButton()
        {
            if (_iqRec == null) return;
            if (_engine.WavPlayback is { } wav)
            {
                if (_engine.IqRecording) _engine.StopIqRecording();
                static string T(double s) => $"{(int)s / 60}:{(int)s % 60:00}";
                if (_iqRec.IsChecked != wav.Paused) _iqRec.IsChecked = wav.Paused;
                _iqRec.Content = (wav.Paused ? "▶ " : "⏸ ") + $"{T(wav.PositionSeconds)} / {T(wav.DurationSeconds)}";
                _iqRec.ClearValue(TemplatedControl.ForegroundProperty);
                ToolTip.SetTip(_iqRec, Lang.T($"Riproduzione di {wav.Name}: clic per mettere in pausa o riprendere", $"Playing {wav.Name}: click to pause or resume"));
                _recTipWav = true;
                return;
            }
            if (_recTipWav) { _recTipWav = false; ToolTip.SetTip(_iqRec, _recTip); }
            bool on = _engine.IqRecording;
            if (_iqRec.IsChecked != on) _iqRec.IsChecked = on;
            var r = _engine.IqRecorder;
            _iqRec.Content = !on ? "● REC" : r == null ? "■ REC…" : $"■ {(int)r.Seconds / 60}:{(int)r.Seconds % 60:00} · {r.Bytes / 1_000_000} MB";
            if (on) _iqRec.Foreground = Brushes.OrangeRed;
            else _iqRec.ClearValue(TemplatedControl.ForegroundProperty);   // null = testo invisibile: si torna al colore del tema
        }
        private readonly Button _opacity;
        private double _opacityValue;

        // clic: 100 → 85 → 70 → … → 25 % e di nuovo 100 %; rotella del mouse: passi del 5 %
        private void StepOpacity(double delta, bool wrap)
        {
            double v = Math.Round(_opacityValue + delta, 2);
            if (v < 0.15) v = wrap ? 1 : 0.15;
            _opacityValue = Math.Clamp(v, 0.15, 1);
            ApplyOpacity();
        }
        private readonly SolidColorBrush _rootBrush = new(Color.FromRgb(10, 14, 20));

        private void ApplyOpacity()
        {
            _s.BackgroundOpacity = _opacityValue;
            var bc = Color.FromUInt32(_s.BackgroundColor | 0xFF000000u);
            _rootBrush.Color = Color.FromArgb((byte)Math.Round(255 * _opacityValue), bc.R, bc.G, bc.B);
            _wf.BitmapOpacity = Math.Max(0.35, _opacityValue);
            ToolTip.SetTip(_opacity, Lang.T($"Sfondo opaco al {_opacityValue * 100:0} % (clic o rotella per la trasparenza)", $"Background {_opacityValue * 100:0} % opaque (click or wheel for transparency)", $"Fondo {_opacityValue * 100:0} % opaco (clic o rueda para la transparencia)", $"Fond opaque à {_opacityValue * 100:0} % (clic ou molette pour la transparence)", $"Фон {_opacityValue * 100:0} % непрозрачный (щелчок или колесо — прозрачность)", $"Hintergrund {_opacityValue * 100:0} % deckend (Klick oder Mausrad für Transparenz)"));
        }

        private static ToggleButton Seg(string text, bool on) => new() { Content = text, IsChecked = on, Padding = new Thickness(7, 1), FontSize = 11 };

        private static TextBlock Cell(string path, int col, IBrush brush)
        {
            var t = new TextBlock { Foreground = brush, TextTrimming = TextTrimming.CharacterEllipsis, [!TextBlock.TextProperty] = new Binding(path) };
            Grid.SetColumn(t, col);
            return t;
        }

        /// <summary>
        /// Doppio clic su un segnale dello skimmer: la radio va lì, si passa alla decodifica e nel testo compare
        /// prima quello che lo skimmer aveva già decodificato su quella frequenza.
        /// </summary>
        /// <summary>Segue un canale dello skimmer nella finestra di decodifica: il testo dall'SDR, la radio non si muove.</summary>
        private void StartListen(SkimmerRow r)
        {
            if (_engine.ListenId != 0) StopListen(null);
            if (_s.ClearOnQsy) ClearDecode();
            CopyFromSkimmer(r.FrequencyHz, r.Call, r.FullText);
            _rxText.Append(Lang.T($"[SDR {Qrg(r.FrequencyHz)}: il testo seguente viene dallo skimmer, la radio resta su {Qrg(_engine.Tci?.FreqA ?? 0)}]", $"[SDR {Qrg(r.FrequencyHz)}: the text below comes from the skimmer, the radio stays on {Qrg(_engine.Tci?.FreqA ?? 0)}]")).Append('\n');
            _engine.ListenEnded = false;
            _engine.ListenId = r.Id;
            _listenHz = r.FrequencyHz;
            // già in Monitor sulla stessa stazione: il suono resta com'è (nessuna ripartenza) e resta acceso anche uscendo da Follow
            if (!Monitoring(r)) StartMonitor(r.FrequencyHz, r.Id, r.Call, fromQsy: false, ofFollow: true);
            _listenCall = r.Call;
            _listenRadioHz = _engine.Tci?.FreqA ?? 0;
            if (!string.IsNullOrEmpty(r.Call)) _call!.Text = r.Call;
            ShowTab(0);
            RenderRx();
            _rxScroll.ScrollToEnd();
            UpdateListenLabel();
            Log(Lang.T($"Segue {Qrg(r.FrequencyHz)} {r.Call} sull'SDR", $"Following {Qrg(r.FrequencyHz)} {r.Call} on the SDR"));
        }

        /// <summary>Torna alla decodifica della radio (con una riga nella finestra se <paramref name="why"/> c'è).</summary>
        private void StopListen(string? why)
        {
            if (_engine.ListenId == 0 && !_engine.ListenEnded) return;
            _engine.ListenId = 0;
            if (_monOfFollow) StopMonitor(null);   // si esce da Follow: anche il suono si ferma
            _engine.ListenEnded = false;
            if (why != null)
            {
                if (_rxText.Length > 0 && _rxText[^1] != '\n') _rxText.Append('\n');
                _rxText.Append(Lang.T($"[SDR {Qrg(_listenHz)}: {why}, di nuovo la radio]", $"[SDR {Qrg(_listenHz)}: {why}, back to the radio]")).Append('\n');
                RenderRx();
            }
            _listenHz = 0;
            UpdateListenLabel();
        }

        private long _listenHz, _listenRadioHz;
        // Monitor: il suono di una stazione dall'SDR (con Follow, dopo una QSY dallo skimmer o dal menu)
        private long _monHz, _monRadioHz;
        private string _monCall = "";
        private bool _monFromQsy, _monOfFollow;
        private bool _monOfVfo;   // acceso con l'altoparlante: segue il VFO A, non una stazione
        private int _lastGaps, _lastDrops, _lastSkipped;

        /// <summary>Si sente dall'SDR la stazione a <paramref name="hz"/> (al posto di quella di prima).</summary>
        private void StartMonitor(long hz, int id, string call, bool fromQsy, bool ofFollow, bool ofVfo = false)
        {
            if (!_s.SdrAudioOn) return;
            if (_monOfVfo && _monHz != 0 && fromQsy) return;   // già sul VFO A: dopo la QSY il suono ci va da sé
            _engine.ListenHz = hz;
            _engine.SdrAudioPitch = _engine.RadioPitch(out _) ?? _s.PitchHz;
            _engine.MonitorLost = false;
            _engine.MonitorId = id;
            if (_engine.StartSdrAudio() is { } err)
            {
                _engine.MonitorId = 0; _engine.ListenHz = 0; _monHz = 0; _monOfVfo = false;
                SyncSpeaker();
                Log(Lang.T("Suono dall'SDR: ", "Sound from the SDR: ") + err);
                return;
            }
            _monHz = hz; _monCall = call ?? ""; _monFromQsy = fromQsy; _monOfFollow = ofFollow; _monOfVfo = ofVfo;
            SyncSpeaker();
            _monRadioHz = fromQsy ? hz : _engine.Tci?.FreqA ?? 0;
            Log(Lang.T($"Monitor {Qrg(hz)} {_monCall}: suono dall'SDR su «{_engine.SdrAudioDevice}»", $"Monitor {Qrg(hz)} {_monCall}: sound from the SDR on \"{_engine.SdrAudioDevice}\""));
        }

        /// <summary>Spegne il suono dall'SDR.</summary>
        private void StopMonitor(string? why)
        {
            if (_monHz == 0 && _engine.SdrAudioDevice == null) return;
            long was = _monHz;
            _engine.MonitorId = 0;
            _engine.ListenHz = 0;
            _engine.StopSdrAudio();
            _monHz = 0; _monOfFollow = false; _monFromQsy = false; _monOfVfo = false;
            SyncSpeaker();
            if (why != null) Log(Lang.T($"Monitor {Qrg(was)} fermato: {why}", $"Monitor {Qrg(was)} stopped: {why}"));
        }

        /// <summary>La riga è quella che si sente dall'SDR.</summary>
        private bool Monitoring(SkimmerRow r) => _monHz != 0 && (_engine.MonitorId == r.Id || Math.Abs(_monHz - r.FrequencyHz) <= 60);
        private string? _baseTitle;
        private string _listenCall = "";

        /// <summary>Il titolo della finestra di decodifica dice da dove viene il testo.</summary>
        private void UpdateListenLabel()
        {
            _baseTitle ??= Title ?? "";
            Title = _engine.ListenId != 0 ? $"{_baseTitle} — SDR {Qrg(_listenHz)} {_listenCall}".TrimEnd() : _baseTitle;
        }

        internal async void OpenFromSkimmer(SkimmerRow r)
        {
            if (r.FrequencyHz <= 0) return;
            StopListen(null);
            StartMonitor(r.FrequencyHz, r.Id, r.Call, fromQsy: true, ofFollow: false);   // la stazione si sente anche dall'SDR
            // uno incerto («E2A?») non va nella casella: da lì finirebbe nelle macro trasmesse
            if (!string.IsNullOrEmpty(r.Call) && r.CallText == r.Call)
            {
                _call!.Text = r.Call;
                // il nominativo anche negli appunti, pronto da incollare (log, QRZ, cluster)
                try { if (Clipboard is { } cb) await cb.SetTextAsync(r.Call); } catch { }
            }
            // nella decodifica: prima il testo che lo skimmer aveva già decodificato su quella frequenza,
            // poi continua la decodifica dal vivo (lo skimmer resta acceso dietro, l'elenco non si perde)
            // con il cambio di frequenza lo schermo si pulisce (se l'opzione è accesa) e riparte dal testo dello skimmer
            if (_s.ClearOnQsy && Math.Abs((_engine.Tci?.FreqA ?? 0) - r.FrequencyHz) >= QsyMinHz) ClearDecode();
            // un altro doppio clic sulla stessa stazione: il suo testo è già sullo schermo, e quello dal vivo viene dopo
            bool already = _copiedHead.Length > 0 && Math.Abs(_copiedHz - r.FrequencyHz) <= 60 && Math.Abs((_engine.Tci?.FreqA ?? 0) - r.FrequencyHz) < QsyMinHz
                && _rxText.ToString().Contains(_copiedHead, StringComparison.Ordinal);
            if (!already) CopyFromSkimmer(r.FrequencyHz, r.CallText, r.FullText);
            ShowTab(0);
            _rxScroll.ScrollToEnd();
            if (_engine.Tci != null)
            {
                _afcHold = DateTime.UtcNow.AddSeconds(2);
                SelfQsy();
                await _engine.Tci.SetFreqAAsync(r.FrequencyHz);
            }
            }

        /// <summary>Aggiunge allo schermo di decodifica il testo che lo skimmer aveva già decodificato su quella frequenza.</summary>
        private long _copiedHz;
        private string _copiedHead = "";

        private void CopyFromSkimmer(long hz, string? call, string text)
        {
            string head = Lang.T($"[{Qrg(hz)}{(string.IsNullOrEmpty(call) ? "" : " " + call)} dallo skimmer]", $"[{Qrg(hz)}{(string.IsNullOrEmpty(call) ? "" : " " + call)} from the skimmer]", $"[{Qrg(hz)}{(string.IsNullOrEmpty(call) ? "" : " " + call)} desde el skimmer]", $"[{Qrg(hz)}{(string.IsNullOrEmpty(call) ? "" : " " + call)} depuis le skimmer]", $"[{Qrg(hz)}{(string.IsNullOrEmpty(call) ? "" : " " + call)} из скиммера]", $"[{Qrg(hz)}{(string.IsNullOrEmpty(call) ? "" : " " + call)} vom Skimmer]");
            if (_rxText.Length > 0 && _rxText[^1] != '\n') _rxText.Append('\n');
            _rxText.Append(head).Append(' ').Append(text.Trim()).Append('\n');
            _copiedHz = hz; _copiedHead = $"[{Qrg(hz)}";   // solo la frequenza: il nominativo può cambiare fra un doppio clic e l'altro
            _rxPending.Text = "";
            RenderRx();
            _wf.ClearChars();
            _rxScroll.ScrollToEnd();
        }

        private int _tabBeforeMacro;

        private void ShowTab(int tab)
        {
            if (tab == 2 && !_macroPanel.IsVisible) { _tabBeforeMacro = _skimPanel.IsVisible ? 1 : 0; _macroPanel.BeginEdit(); }
            _tabDecode.IsChecked = tab == 0;
            _tabSkim.IsChecked = tab == 1;
            _tabMacro.IsChecked = tab == 2;
            _decodePanel.IsVisible = tab == 0;
            _skimPanel.IsVisible = tab == 1;
            _macroPanel.IsVisible = tab == 2;
            // i tasti DX Alert / Pile Up / Contest seguono la scheda (decodifica o skimmer)
            var host = tab == 1 ? _modeHostSkim : tab == 0 ? _modeHostDecode : null;
            if (host != null && _modeBox.Parent != host)
            {
                (_modeBox.Parent as Panel)?.Children.Remove(_modeBox);
                host.Children.Add(_modeBox);
            }
            // lo skimmer si accende aprendo la sua scheda e poi resta acceso anche nella decodifica e nelle macro:
            // l'elenco, gli spot verdi e i 599 continuano ad arrivare. Si spegne solo con il suo tasto.
            if (tab == 1 && !_engine.SkimmerOn) SetSkimmerOn(true);
            // di nuovo nello Skimmer: si esce da Follow (il testo torna dalla radio, il suono acceso da Follow si spegne)
            if (tab == 1 && _engine.ListenId != 0) StopListen(Lang.T("di nuovo lo skimmer", "back to the skimmer"));
        }

        private void SetSkimmerOn(bool on)
        {
            _s.SkimmerOn = on;
            _dirty = true;
            if (_engine.SkimmerOn != on) _engine.SetSkimmer(on);
            if (_skimOn != null) _skimOn.IsChecked = on;
            _tabSkim.Content = "Skimmer";
        }

        private bool _dirty;

        private void ApplySettings()
        {
            SyncSdrBar();
            _strip.DragMovesCenter = _s.MoveDdsCenter && !_s.IsFlex && !_s.IsIcom;
            var rx = _engine.Receiver;
            rx.AutoTrack = _s.AutoTrack;
            rx.UseDeep = _s.UseDeep;
            rx.SetWidth(_s.FilterHz);
            rx.SetPitch(_s.PitchHz);
            rx.Decoder.ThresholdFactor = _s.Threshold;
            rx.Decoder.FixedWpm = _s.FixedRxWpm;
            _wf.PitchHz = _s.PitchHz;
            _wf.Intensity = _s.Intensity;
            _wf.White = _s.WaterfallWhite; _white.Value = _s.WaterfallWhite;
            _wf.InvalidateVisual();
            ApplyZoom();
            _afc.IsChecked = _s.AutoCenter;
            if (_engine.Skimmer is { } sk) { sk.DetectDb = _s.SkimmerDetectDb; sk.DropAfterSeconds = Math.Clamp(_s.SkimmerKeepSeconds, 10, 300); sk.Mirror = _s.SkimmerMirror; sk.MaxDeepChannels = _engine.DeepLimited ? Math.Min(_engine.DeepLimit, _s.SkimmerDeepChannels) : _s.SkimmerDeepChannels; sk.DeepModel = _s.UseDeep ? _engine.Model : null; sk.Allowed = _s.SkimCwSegments ? HfSunSdr.Dsp.CwSegments.Contains : null; }
            ApplyLook();
            RefreshMacros();
        }

        /// <summary>Tasto Collega / Scollega: testo e suggerimento secondo lo stato.</summary>
        private void UpdateLink()
        {
            bool on = _engine.Tci != null;
            _link.Content = on ? Lang.T("Scollega", "Disconnect", "Desconectar", "Déconnecter", "Отключить", "Trennen") : Lang.T("Collega", "Connect", "Conectar", "Connecter", "Подключить", "Verbinden");
            ToolTip.SetTip(_link, on
                ? Lang.T($"Chiude il collegamento con {HfSunSdr.Brand.RadioApp} senza chiudere {HfSunSdr.Brand.Name}", $"Closes the link to {HfSunSdr.Brand.RadioApp} without closing {HfSunSdr.Brand.Name}", $"Cierra el enlace con {HfSunSdr.Brand.RadioApp} sin cerrar {HfSunSdr.Brand.Name}", $"Ferme la liaison avec {HfSunSdr.Brand.RadioApp} sans fermer {HfSunSdr.Brand.Name}", $"Закрывает связь с {HfSunSdr.Brand.RadioApp}, не закрывая {HfSunSdr.Brand.Name}", $"Schließt die Verbindung zu {HfSunSdr.Brand.RadioApp}, ohne {HfSunSdr.Brand.Name} zu schließen")
                : Lang.T($"Si collega a {HfSunSdr.Brand.RadioApp} con le impostazioni di ⚙", $"Connects to {HfSunSdr.Brand.RadioApp} with the settings in ⚙", $"Se conecta a {HfSunSdr.Brand.RadioApp} con la configuración de ⚙", $"Se connecte à {HfSunSdr.Brand.RadioApp} avec les paramètres de ⚙", $"Подключается к {HfSunSdr.Brand.RadioApp} с настройками из ⚙", $"Verbindet mit {HfSunSdr.Brand.RadioApp} mit den Einstellungen aus ⚙"));
            _link.Foreground = on ? Brushes.LightGray : Brushes.LightGreen;
        }

        /// <summary>Carattere, dimensioni e colore del testo scelti in ⚙ › Aspetto.</summary>
        private void ApplyLook()
        {
            FontFamily f = Mono;
            if (!string.IsNullOrWhiteSpace(_s.TextFont)) { try { f = new FontFamily(_s.TextFont + ", " + Mono.Name); } catch { } }
            _rx.FontFamily = f;
            bool big = _s.BigText;
            _rx.FontSize = Math.Clamp(big ? Math.Max(_s.DecodeFontSize, 22) : _s.DecodeFontSize, 8, 48);
            _rx.FontWeight = big ? FontWeight.SemiBold : FontWeight.Normal;
            _wf.TextScale = big ? 1.5 : 1;
            if (_decodePanel is Grid dpg && dpg.RowDefinitions.Count > 0)
                dpg.RowDefinitions[0].Height = new GridLength(big ? Math.Max(_s.WaterfallHeight, 180) : _s.WaterfallHeight);
            _info599.FontSize = big ? 15 : 11;
            _newBrush.Color = Color.FromUInt32(_s.WorkedNewColor | 0xFF000000u);
            _bandBrush.Color = Color.FromUInt32(_s.WorkedBandColor | 0xFF000000u);
            _dupeBrush.Color = Color.FromUInt32(_s.WorkedDupeColor | 0xFF000000u);
            _wf.InvalidateVisual();
            _textBrush.Color = Color.FromUInt32(_s.TextColor | 0xFF000000u);
            if (_opacity != null) ApplyOpacity();   // colore dello sfondo scelto in ⚙ Visualizzazione
            _rx.Foreground = _textBrush;
            _skimList.FontFamily = f;
            _skimList.FontSize = Math.Clamp(big ? Math.Max(_s.SkimFontSize, 16) : _s.SkimFontSize, 8, 36);
            _tx.FontFamily = f;
            foreach (var b in _macroButtons)
            {
                if (b == null) continue;
                b.FontSize = Math.Clamp(_s.MacroFontSize, 8, 28);
                // i tasti restano col carattere dell'interfaccia finché non se ne sceglie uno
                if (string.IsNullOrWhiteSpace(_s.TextFont)) b.ClearValue(Button.FontFamilyProperty); else b.FontFamily = f;
            }
        }

        private void RefreshMacros()
        {
            // tenendo premuto Maiusc i tasti mostrano il secondo banco (Maiusc + F1…F8)
            for (int i = 0; i < 8; i++)
            {
                var m = _s.ActiveMacros[_shiftBank ? i + 8 : i];
                var other = _s.ActiveMacros[_shiftBank ? i : i + 8];
                string Label(CwMacro x) => _s.ToFriendly(x.Name);
                _macroButtons[i].Content = $"{(_shiftBank ? "⇧" : "")}F{i + 1} {Label(m)}";
                _macroButtons[i].Foreground = _shiftBank ? Brushes.LightSkyBlue : Brushes.White;
                ToolTip.SetTip(_macroButtons[i], (string.IsNullOrWhiteSpace(m.Text) ? Lang.T("(vuota)", "(empty)", "(vacía)", "(vide)", "(пусто)", "(leer)") : _s.ToFriendly(m.Text)) +
                    $"\n{(_shiftBank ? "" : "⇧")}F{i + 1} {Label(other)}: {(string.IsNullOrWhiteSpace(other.Text) ? Lang.T("(vuota)", "(empty)", "(vacía)", "(vide)", "(пусто)", "(leer)") : _s.ToFriendly(other.Text))}");
            }
        }

        private void SetShiftBank(bool on)
        {
            if (_shiftBank == on) return;
            _shiftBank = on;
            RefreshMacros();
        }

        // F1–F8 ed Esc funzionano anche con il cursore nella casella di testo
        private void OnKeyTunnel(object? sender, KeyEventArgs e)
        {
            if (e.Key is Key.LeftShift or Key.RightShift) SetShiftBank(true);
            if (e.Key >= Key.F1 && e.Key <= Key.F8) { SendMacro(e.Key - Key.F1 + ((e.KeyModifiers & KeyModifiers.Shift) != 0 ? 8 : 0)); e.Handled = true; }
            else if (e.Key == Key.Escape) { StopTx(); StopListen(Lang.T("Esc", "Esc")); e.Handled = true; }
            else if ((e.KeyModifiers & KeyModifiers.Control) != 0 && e.Key == Key.Enter) { LogQso(); e.Handled = true; }
            else if ((e.KeyModifiers & KeyModifiers.Control) != 0 && e.Key == Key.Delete) { ClearDecode(); e.Handled = true; }
            else if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && e.Key is Key.OemPlus or Key.Add) { StepZoom(1); e.Handled = true; }
            else if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && e.Key is Key.OemMinus or Key.Subtract) { StepZoom(-1); e.Handled = true; }
            else if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0 && e.Key is Key.D0 or Key.NumPad0) { StepZoom(0); e.Handled = true; }
        }

        private void OnKey(object? sender, KeyEventArgs e) { }

        /// <summary>Ingrandimento effettivo: quello scelto, o in automatico secondo la larghezza dello schermo.</summary>
        private double Zoom
        {
            get
            {
                if (_s.UiScale > 0) return _s.UiScale;
                // automatico: Windows scala già con i DPI; se lo schermo resta molto largo in punti logici
                // (4K al 100 %, 1440p al 100 % su un monitor grande) si ingrandisce un po'
                var sc = Screens.ScreenFromWindow(this) ?? Screens.Primary;
                if (sc == null) return 1;
                double logical = sc.Bounds.Width / sc.Scaling;
                return logical >= 3400 ? 1.75 : logical >= 2500 ? 1.4 : logical >= 1900 ? 1.15 : 1;
            }
        }

        internal void ApplyZoom()
        {
            if (_zoomHost == null) return;
            double z = Zoom;
            _zoomHost.LayoutTransform = Math.Abs(z - 1) < 0.01 ? null : new ScaleTransform(z, z);
        }

        private void StepZoom(int dir)
        {
            double z = dir == 0 ? 1 : Math.Clamp(Math.Round((Zoom + dir * 0.1) * 10) / 10, 0.8, 3);
            _s.UiScale = z; _dirty = true;
            ApplyZoom();
            _flash = $"Zoom {z * 100:0} %"; _flashUntil = DateTime.UtcNow.AddSeconds(3); _status.Text = _flash;
        }

        private void SendMacro(int i)
        {
            var m = _s.ActiveMacros[i];
            if (string.IsNullOrWhiteSpace(m.Text)) return;
            if (_s.MyCall.Length == 0 && m.Text.Contains("{MYCALL}", StringComparison.OrdinalIgnoreCase))
            {
                Flash(Lang.T("Scrivi prima il tuo nominativo in ⚙ › Operatore", "First enter your callsign in ⚙ › Operator", "Primero introduce tu indicativo en ⚙ › Operador", "Saisissez d'abord votre indicatif dans ⚙ › Opérateur", "Сначала введите свой позывной в ⚙ › Оператор", "Gib zuerst dein Rufzeichen in ⚙ › Operator ein"), 6, error: true);
                return;
            }
            if ((_s.CqZone.Length == 0 || _s.ItuZone.Length == 0) && _engine.Cty?.Lookup(_s.MyCall) is { } me) { _s.CqZone = me.CqZone.ToString("D2", CultureInfo.InvariantCulture); _s.ItuZone = me.ItuZone.ToString("D2", CultureInfo.InvariantCulture); }
            SendText(_s.Expand(m.Text));
            // in modo contest il progressivo sale solo quando il QSO si registra
            if (!_s.ContestMode && m.Text.Contains("{NR}", StringComparison.OrdinalIgnoreCase)) _s.Nr++;
        }

        private async void SendText(string text)
        {
            var t = _engine.Tci;
            text = text.Trim();
            if (t == null || text.Length == 0) return;
            if (!t.Ready) { Log(Lang.T("Radio non collegata: niente trasmissione", "Radio not connected: nothing sent", "Radio no conectada: no se ha enviado nada", "Radio non connectée : rien n'a été envoyé", "Трансивер не подключён: ничего не передано", "Funkgerät nicht verbunden: nichts gesendet")); return; }
            if (_sentWpm != _s.TxWpm || t.CwMacrosSpeed != _s.TxWpm)
            {
                await t.SetCwMacrosSpeedAsync(_s.TxWpm);
                _sentWpm = _s.TxWpm;
            }
            // ritardo tra PTT e CW (relè dell'amplificatore), mandato quando cambia o se la radio ne ha un altro
            if (t.CwMacrosDelay != _s.PttDelayMs) await t.SetCwMacrosDelayAsync(_s.PttDelayMs);
            // «>» e «<» come in N1MM: ±2 WPM da quel punto; il testo va a pezzi, ognuno quando il precedente è finito
            var parts = HfSunSdr.Morse.CwSpeed.Split(text, _s.TxWpm);
            if (parts.Count <= 1 || parts.TrueForAll(p => p.wpm == _s.TxWpm))
            {
                // dopo il testo c'è uno spazio: le macro di fila non si attaccano
                await t.SendCwAsync(string.Concat(parts.ConvertAll(p => p.text)).Trim() + " ");
                _engine.TxQueueEmpty = false;
                return;
            }
            _txSeq?.Cancel();
            var cts = _txSeq = new System.Threading.CancellationTokenSource();
            try
            {
                for (int i = 0; i < parts.Count && !cts.IsCancellationRequested; i++)
                {
                    var (seg, wpm) = parts[i];
                    if (t.CwMacrosSpeed != wpm) await t.SetCwMacrosSpeedAsync(wpm);
                    var done = new System.Threading.Tasks.TaskCompletionSource();
                    void Empty() => done.TrySetResult();
                    t.CwQueueEmpty += Empty;
                    try
                    {
                        await t.SendCwAsync(i == parts.Count - 1 ? seg.TrimEnd() + " " : seg);
                        _engine.TxQueueEmpty = false;
                        // al massimo il tempo del pezzo a quella velocità (50 punti per parola di 5 lettere) più un margine
                        double ms = seg.Length * 1200.0 / Math.Max(5, wpm) * 10 + 1500;
                        await System.Threading.Tasks.Task.WhenAny(done.Task, System.Threading.Tasks.Task.Delay((int)ms, cts.Token));
                    }
                    finally { t.CwQueueEmpty -= Empty; }
                }
            }
            catch (OperationCanceledException) { }
            finally
            {
                if (_sentWpm != t.CwMacrosSpeed) await t.SetCwMacrosSpeedAsync(_s.TxWpm);
                if (ReferenceEquals(_txSeq, cts)) _txSeq = null;
            }
        }
        private System.Threading.CancellationTokenSource? _txSeq;
        private void StopTx() { _txSeq?.Cancel(); _ = _engine.Tci?.StopCwAsync(); }

        /// <summary>Log QSO: finestra con i dati, poi ADIF a Log4OM via UDP e in coda al file .adi.</summary>
        private async void LogQso() => await LogQsoAsync(false);

        /// <summary>Registra il QSO; <paramref name="quiet"/> (modo contest) senza la finestra di conferma.</summary>
        private async System.Threading.Tasks.Task LogQsoAsync(bool quiet)
        {
            var t = _engine.Tci;
            long rx = t?.FreqA ?? 0;
            var q = new HfSunSdr.Logging.Qso
            {
                Call = _s.Call, StartUtc = _qsoStart, EndUtc = DateTime.UtcNow, FrequencyHz = rx,
                TxFrequencyHz = t != null && t.Split ? t.FreqB : 0, RstSent = _s.Rst, RstRcvd = "599", StationCall = _s.MyCall,
            };
            if (q.StartUtc > q.EndUtc || (q.EndUtc - q.StartUtc).TotalHours > 6) q.StartUtc = q.EndUtc;
            if (quiet && q.Call.Length == 0) { Flash(Lang.T("Scrivi prima il nominativo", "Type the callsign first", "Escribe primero el indicativo", "Tapez d'abord l'indicatif", "Сначала введите позывной", "Zuerst das Rufzeichen eingeben"), 4); return; }
            if (_s.ContestMode) q.SerialSent = _s.Nr.ToString("D3", CultureInfo.InvariantCulture);
            if (!quiet && !await new QsoWindow(q) { Topmost = Topmost }.ShowDialog<bool>(this)) return;
            string rec = HfSunSdr.Logging.Adif.Record(q);
            string file = string.IsNullOrWhiteSpace(_s.LogFile)
                ? DefaultLogFile()
                : _s.LogFile;
            var parts = new List<string>();
            try { HfSunSdr.Logging.Adif.AppendToFile(rec, file); parts.Add("file"); }
            catch (Exception ex) { Log("File ADIF: " + ex.Message); }
            // subito nei colori dei nominativi (anche se il file non si è potuto scrivere)
            _worked.Add(q.Call, HfSunSdr.Logging.Adif.Band(q.TxFrequencyHz > 0 ? q.TxFrequencyHz : q.FrequencyHz));
            if (_s.ContestMode) { _s.Nr++; _dirty = true; UpdateContestLook(); }
            _contestStep = 0;
            if (_s.LogUdpOn)
            {
                try
                {
                    // come JTDX (protocollo WSJT-X, connessione JT_MESSAGE di Log4OM) oppure ADIF in testo (ADIF_MESSAGE)
                    if (_s.LogFormat == 2) await HfSunSdr.Logging.Adif.SendUdpAsync(rec, _s.LogUdpHost, _s.LogUdpPort);
                    else await HfSunSdr.Logging.WsjtxUdp.SendAsync(q, _s.LogUdpHost, _s.LogUdpPort, qsoLoggedMessage: _s.LogFormat == 1);
                    parts.Add($"Log4OM (UDP {_s.LogUdpPort})");
                }
                catch (Exception ex) { Log(Lang.T("Invio UDP: ", "UDP send: ", "Envío UDP: ", "Envoi UDP : ", "Передача по UDP: ", "UDP-Versand: ") + ex.Message); }
            }
            _flash = parts.Count > 0 ? Lang.T($"QSO con {q.Call} registrato: {string.Join(" e ", parts)}", $"QSO with {q.Call} logged: {string.Join(" and ", parts)}", $"QSO con {q.Call} registrado: {string.Join(" y ", parts)}", $"QSO avec {q.Call} enregistré : {string.Join(" et ", parts)}", $"Связь с {q.Call} записана: {string.Join(" и ", parts)}", $"QSO mit {q.Call} geloggt: {string.Join(" und ", parts)}") : Lang.T($"QSO con {q.Call} NON registrato", $"QSO with {q.Call} NOT logged", $"QSO con {q.Call} NO registrado", $"QSO avec {q.Call} NON enregistré", $"Связь с {q.Call} НЕ записана", $"QSO mit {q.Call} NICHT geloggt");
            _flashUntil = DateTime.UtcNow.AddSeconds(6); _status.Text = _flash;
            Log($"QSO {q.Call} {Qrg(q.FrequencyHz)} → {string.Join(", ", parts)}");
            _call!.Text = "";
        }

        private static readonly IBrush ScpBrush = new SolidColorBrush(Color.FromRgb(255, 165, 40));
        private string _rxShown = "";
        private readonly List<(int start, int end, string call, bool known)> _scpHits = new();
        /// <summary>Un nominativo che non è nel database ma è scritto uguale almeno due volte nel testo (9K2MU).</summary>
        private static readonly IBrush RepeatBrush = new SolidColorBrush(Color.FromRgb(120, 220, 120));
        private readonly HashSet<string> _rxRepeated = new(StringComparer.Ordinal);

        /// <summary>
        /// Riscrive il testo decodificato: le parole che sono nominativi del database (MASTER.SCP, MASTER.DTA o
        /// SCP.DB) vanno in arancione; un clic su una di queste la copia nella casella del nominativo.
        /// </summary>
        private void RenderRx()
        {
            string raw = _rxText.ToString();
            var shown = new StringBuilder(raw.Length);
            _scpHits.Clear();
            HfSunSdr.Morse.CallRepair.Repeated(RxOnly(raw), _rxRepeated);
            var inl = _rx.Inlines!;
            inl.Clear();
            // i tratti trasmessi (tra TxStart e TxEnd) in rosso, il resto con i nominativi del database in arancione
            int i0 = 0;
            while (i0 < raw.Length)
            {
                if (raw[i0] == TxStart)
                {
                    int e = raw.IndexOf(TxEnd, i0 + 1);
                    if (e < 0) e = raw.Length;
                    string seg = raw[(i0 + 1)..e];
                    if (seg.Length > 0) { inl.Add(new Avalonia.Controls.Documents.Run(seg) { Foreground = TxBrush }); shown.Append(seg); }
                    i0 = e + 1;
                    continue;
                }
                int next = raw.IndexOf(TxStart, i0);
                if (next < 0) next = raw.Length;
                RenderRxPart(raw[i0..next].Replace(TxEnd.ToString(), ""), shown, inl);
                i0 = next;
            }
            _rxShown = shown.ToString();
            inl.Add(_rxPending);
        }

        /// <summary>Un tratto ricevuto: i nominativi del database in arancione (posizioni in <paramref name="shown"/>).</summary>
        private void RenderRxPart(string text, StringBuilder shown, Avalonia.Controls.Documents.InlineCollection inl)
        {
            int at = shown.Length;
            shown.Append(text);
            var db = _engine.Calls;
            ReportText.OwnCall = (_s.MyCall ?? "").Trim().ToUpperInvariant();
            int last = 0;
            if (db != null || ReportText.OwnCall.Length >= 3)
            {
                static bool In(char c) => char.IsAsciiLetterOrDigit(c) || c == '/';
                int i = 0;
                while (i < text.Length)
                {
                    if (!In(text[i])) { i++; continue; }
                    int s = i;
                    while (i < text.Length && In(text[i])) i++;
                    string w = text[s..i].Trim('/');
                    // il proprio nominativo: bianco su rosso (qualcuno ci chiama)
                    if (ReportText.IsOwn(w))
                    {
                        if (s > last) inl.Add(new Avalonia.Controls.Documents.Run(text[last..s]));
                        inl.Add(new Avalonia.Controls.Documents.Run(text[s..i]) { Foreground = Brushes.White, Background = ReportText.OwnBack, FontWeight = FontWeight.Bold });
                        last = i;
                        continue;
                    }
                    if (db == null || w.Length < 3 || !w.Any(char.IsAsciiDigit) || !w.Any(char.IsAsciiLetter)) continue;
                    bool known = db.Contains(w);
                    if (!known && !_rxRepeated.Contains(w)) continue;
                    if (s > last) inl.Add(new Avalonia.Controls.Documents.Run(text[last..s]));
                    inl.Add(new Avalonia.Controls.Documents.Run(text[s..i]) { Foreground = known ? ScpBrush : RepeatBrush, FontWeight = FontWeight.Bold });
                    _scpHits.Add((at + s, at + i, w, known));
                    last = i;
                }
            }
            if (last < text.Length) inl.Add(new Avalonia.Controls.Documents.Run(text[last..]));
        }

        // il testo trasmesso nella finestra di decodifica: segnato con due caratteri di controllo che non si vedono
        private const char TxStart = '\u0001', TxEnd = '\u0002';
        private static readonly IBrush TxBrush = new SolidColorBrush(Color.FromRgb(255, 80, 80));
        private bool _txOpen;
        private DateTime _txLastEcho;
        private readonly StringBuilder _rxHeld = new();
        /// <summary>Dopo tanto senza caratteri trasmessi, il tratto TX si chiude (e arriva il testo ricevuto nel frattempo).</summary>
        private static readonly TimeSpan TxCloseAfter = TimeSpan.FromSeconds(1.5);

        /// <summary>Il testo ricevuto senza i tratti trasmessi (per cercare il nominativo della stazione).</summary>
        private static string RxOnly(string s)
        {
            if (s.IndexOf(TxStart) < 0 && s.IndexOf(TxEnd) < 0) return s;
            var b = new StringBuilder(s.Length);
            bool tx = false;
            foreach (char c in s)
            {
                if (c == TxStart) tx = true;
                else if (c == TxEnd) tx = false;
                else if (!tx) b.Append(c);
            }
            return b.ToString();
        }

        /// <summary>Clic su un nominativo arancione (del database): si copia solo quello nella casella del nominativo.</summary>
        private void PickScpCall()
        {
            if (_rx.SelectionEnd != _rx.SelectionStart || _scpHits.Count == 0) return;
            int at = _rx.SelectionStart;
            foreach (var h in _scpHits)
                if (at >= h.start && at <= h.end)
                {
                    _call!.Text = h.call;
                    if (!h.known) { Flash(Lang.T($"✓ {h.call} (ripetuto nel testo, non è nel database)", $"✓ {h.call} (repeated in the text, not in the database)"), 5); return; }
                    Flash(Lang.T($"✓ {h.call} (dal database nominativi)", $"✓ {h.call} (from the callsign database)", $"✓ {h.call} (de la base de datos de indicativos)", $"✓ {h.call} (de la base d'indicatifs)", $"✓ {h.call} (из базы позывных)", $"✓ {h.call} (aus der Rufzeichen-Datenbank)"), 4);
                    return;
                }
        }

        /// <summary>La parola sotto il doppio clic, controllata con cty.dat: valida → casella del nominativo, altrimenti avviso.</summary>
        private void PickCall()
        {
            string text = _rxShown + (_rxPending.Text ?? "");
            int a = Math.Min(_rx.SelectionStart, _rx.SelectionEnd), b = Math.Max(_rx.SelectionStart, _rx.SelectionEnd);
            if (text.Length == 0 || a < 0 || a > text.Length) return;
            static bool In(char c) => char.IsAsciiLetterOrDigit(c) || c == '/';
            int i = Math.Min(a, text.Length - 1);
            if (!In(text[i]) && i > 0 && In(text[i - 1])) i--;
            if (!In(text[i])) return;
            int s = i, e = Math.Max(i, Math.Min(b, text.Length) - 1);
            while (s > 0 && In(text[s - 1])) s--;
            while (e + 1 < text.Length && In(text[e + 1])) e++;
            string word = text[s..(e + 1)].Trim('/');
            var cty = _engine.Cty;
            if (cty == null) { Flash(Lang.T("cty.dat non ancora caricato", "cty.dat not loaded yet", "cty.dat aún no cargado", "cty.dat pas encore chargé", "cty.dat ещё не загружен", "cty.dat noch nicht geladen"), 3); return; }
            var r = cty.Check(word);
            if (r.Valid)
            {
                _call!.Text = r.Call;
                Flash($"✓ {r.Call} · {r.Entity!.Name} ({r.Entity.Continent}, CQ {r.Entity.CqZone})", 5);
                Log(Lang.T($"Nominativo dal testo: {r.Call} ({r.Entity.Name})", $"Callsign from the text: {r.Call} ({r.Entity.Name})", $"Indicativo del texto: {r.Call} ({r.Entity.Name})", $"Indicatif du texte : {r.Call} ({r.Entity.Name})", $"Позывной из текста: {r.Call} ({r.Entity.Name})", $"Rufzeichen aus dem Text: {r.Call} ({r.Entity.Name})"));
            }
            else
            {
                Flash($"✗ {r.Call}: {r.Reason}", 5, error: true);
                Log(Lang.T($"«{r.Call}» non è un nominativo valido: {r.Reason}", $"\"{r.Call}\" is not a valid callsign: {r.Reason}", $"«{r.Call}» no es un indicativo válido: {r.Reason}", $"«{r.Call}» n'est pas un indicatif valide : {r.Reason}", $"«{r.Call}» — неверный позывной: {r.Reason}", $"«{r.Call}» ist kein gültiges Rufzeichen: {r.Reason}"));
            }
            _rx.ClearSelection();
        }

        private void Flash(string text, double seconds, bool error = false)
        {
            _flash = text; _flashUntil = DateTime.UtcNow.AddSeconds(seconds); _status.Text = text;
            if (error) _status.Foreground = Brushes.OrangeRed; else _status.ClearValue(TextBlock.ForegroundProperty);
            _flashError = error;
        }

        /// <summary>Documenti › CWKey › cwkey.adi; il log delle versioni con i vecchi nomi (SunKey, HF-Sun-CW) continua dov'era.</summary>
        private static string DefaultLogFile()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            string now = System.IO.Path.Combine(docs, HfSunSdr.Brand.DocsFolder, HfSunSdr.Brand.AdiFile), old = System.IO.Path.Combine(docs, "HF-Sun-CW", "hfsun-cw.adi");
            if (System.IO.File.Exists(now)) return now;
            string sunkey = System.IO.Path.Combine(docs, HfSunSdr.Brand.OldAdiPath);
            if (HfSunSdr.Brand.IsSideEdition) return System.IO.File.Exists(sunkey) ? sunkey : now;
            if (System.IO.File.Exists(sunkey)) return sunkey;
            return System.IO.File.Exists(old) ? old : now;
        }

        // pulizia dello schermo quando si cambia frequenza (non per i piccoli ritocchi e non per i nostri spostamenti)
        private long _qsyBase, _qsyPending;
        private DateTime _qsyAt, _selfQsyUntil;
        private const long QsyMinHz = 300;
        private void SelfQsy() => _selfQsyUntil = DateTime.UtcNow.AddSeconds(2);

        private void WatchQsy()
        {
            var t = _engine.Tci;
            long f = t?.Ready == true ? t.FreqA : 0;
            if (f <= 0) return;
            var now = DateTime.UtcNow;
            if (_qsyBase == 0 || now < _selfQsyUntil) { _qsyBase = f; _qsyPending = 0; return; }
            if (Math.Abs(f - _qsyBase) < QsyMinHz) { _qsyPending = 0; return; }
            // si aspetta che la manopola si fermi (0,8 s sulla stessa frequenza)
            if (f != _qsyPending) { _qsyPending = f; _qsyAt = now.AddMilliseconds(800); return; }
            if (now < _qsyAt) return;
            if (_s.ClearOnQsy)
            {
                if (_rxText.Length > 0) ClearDecode();
                // un segnale che lo skimmer stava già seguendo: si riparte dal suo testo
                var ch = _engine.SkimmerOn ? _engine.Skimmer?.Channels.Where(c => Math.Abs(c.FrequencyHz - f) <= 60 && c.CharCount >= 3)
                    .OrderBy(c => Math.Abs(c.FrequencyHz - f)).FirstOrDefault() : null;
                if (ch != null)
                {
                    string text = ch.Text.Trim();
                    var (cc, sure) = _engine.CallInfo(ch, text);
                    CopyFromSkimmer(ch.FrequencyHz, cc != null && !sure ? cc + "?" : cc, text);
                }
                Log(Lang.T($"Nuova frequenza {Qrg(f)}: schermo pulito", $"New frequency {Qrg(f)}: screen cleared", $"Nueva frecuencia {Qrg(f)}: pantalla borrada", $"Nouvelle fréquence {Qrg(f)} : écran effacé", $"Новая частота {Qrg(f)}: экран очищен", $"Neue Frequenz {Qrg(f)}: Anzeige gelöscht") + (ch != null ? Lang.T(", testo dallo skimmer", ", text from the skimmer", ", texto desde el skimmer", ", texte depuis le skimmer", ", текст из скиммера", ", Text vom Skimmer") : ""));
            }
            _qsyBase = f; _qsyPending = 0;
        }

        /// <summary>Riga TX sotto la frequenza e tasto SPLIT acceso/spento, come la radio.</summary>
        private void UpdateTxInfo(HfSunSdr.Rig.IRadio t)
        {
            bool on = t.Ready && t.Split && t.FreqB > 0 && t.FreqA > 0;
            _split.IsChecked = on;
            _split.IsEnabled = t.Ready;
            _txInfo.IsVisible = on;
            if (!on) return;
            long d = t.FreqB - t.FreqA;
            string off = (Math.Abs(d) / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
            _txInfo.Text = $"TX {Qrg(t.FreqB)} · {(d >= 0 ? "UP" : "DOWN")} {off}";
        }

        /// <summary>
        /// Tasto SPLIT. Spento → acceso: il VFO B resta dov'è se è già entro 20 kHz dal VFO A (per esempio messo
        /// con il clic destro sullo skimmer), altrimenti va 1 kHz sopra. Acceso → spento: split spento (e XIT spento).
        /// </summary>
        private async void ToggleSplit()
        {
            var t = _engine.Tci;
            if (t == null || !t.Ready || t.FreqA <= 0) { _split.IsChecked = false; return; }
            if (t.Split)
            {
                if (_s.XitOn) { _s.XitOn = false; _xit.IsChecked = false; _dirty = true; }
                _xitSplit = false;
                await t.SetSplitAsync(false);
                Log(Lang.T("Split spento", "Split off", "Split desactivado", "Split désactivé", "Split выключен", "Split aus"));
            }
            else
            {
                long d = t.FreqB - t.FreqA;
                if (t.FreqB <= 0 || d == 0 || Math.Abs(d) > 20_000) await t.SetFreqBAsync(t.FreqA + 1000);
                await t.SetSplitAsync(true);
                Log(Lang.T("Split acceso", "Split on", "Split activado", "Split activé", "Split включён", "Split an"));
            }
            _split.IsChecked = t.Split;
        }

        private void UpdateXitLabel() => _xit.Content = $"XIT {_s.XitHz:+0;-0;0}";

        /// <summary>
        /// Manda lo spostamento di trasmissione alla radio. L'XIT di ExpertSDR3 via TCI non agisce su tutte le versioni,
        /// quindi si usa lo split vero: VFO B = VFO A ± pochi Hz e SPLIT acceso; il VFO B segue il VFO A (WatchXit).
        /// </summary>
        private async void ApplyXit(bool quiet = false)
        {
            UpdateXitLabel();
            _dirty = true;
            var t = _engine.Tci;
            if (t == null || !t.Ready || t.FreqA <= 0) return;
            if (t.Xit) await t.SetXitAsync(false, 0);   // niente XIT della radio insieme allo split
            if (_s.XitOn)
            {
                _xitBase = t.FreqA;
                await t.SetFreqBAsync(t.FreqA + _s.XitHz);
                if (!t.Split || !_xitSplit) await t.SetSplitAsync(true);
                _xitSplit = true;
            }
            else if (_xitSplit)
            {
                // Flex e Yaesu con Pile Up acceso: il VFO B aperto dal Pile Up resta (torna 1 kHz sopra)
                if (_pileSplit && PileActive && t is HfSunSdr.Flex.FlexClient or HfSunSdr.Yaesu.YaesuClient) await t.SetFreqBAsync(t.FreqA + 1000);
                else await t.SetSplitAsync(false);
                _xitSplit = false;
            }
            _xitSent = true;
            _xitAt = DateTime.UtcNow;
            // niente scritta lunga al posto della frequenza: lo stato lo dice il tasto XIT stesso (acceso/spento), che così non si sposta
        }
        /// <summary>
        /// Flex e Yaesu: Pile Up acceso apre lo split con il VFO B 1 kHz sopra, come il tasto SPLIT (Flex: slice di
        /// trasmissione in SmartSDR; Yaesu: prima VFO A → B, così il B è anche in CW, poi B + 1 kHz e SPLIT).
        /// Spento, chiude lo split aperto qui (non quello dell'XIT né uno già acceso a mano). Le altre radio restano come prima.
        /// </summary>
        private async void PileSplit(bool on)
        {
            var t = _engine.Tci;
            if (t is not (HfSunSdr.Flex.FlexClient or HfSunSdr.Yaesu.YaesuClient) || !t.Ready || t.FreqA <= 0) return;
            if (on)
            {
                if (t.Split) return;   // già in split (a mano o XIT): non si tocca
                if (t is HfSunSdr.Yaesu.YaesuClient y) await y.CopyAToBAsync();
                await t.SetFreqBAsync(t.FreqA + 1000);
                _pileSplit = await t.SetSplitAsync(true);
                if (_pileSplit) Log(Lang.T($"Pile Up: split acceso, trasmetti su {Qrg(t.FreqA + 1000)} (VFO B, 1 kHz sopra)", $"Pile Up: split on, you transmit on {Qrg(t.FreqA + 1000)} (VFO B, 1 kHz up)"));
            }
            else if (_pileSplit)
            {
                _pileSplit = false;
                if (!_s.XitOn && t.Split) { await t.SetSplitAsync(false); Log(Lang.T("Pile Up: split spento", "Pile Up: split off")); }
            }
            _split.IsChecked = t.Split;
        }
        private bool _pileSplit;
        private long _xitBase;
        private bool _xitSplit;
        private DateTime _xitAt;

        /// <summary>Con l'XIT acceso il VFO B segue il VFO A; se lo split si spegne dalla radio, si spegne anche l'XIT.</summary>
        private void WatchXit(HfSunSdr.Rig.IRadio t)
        {
            if (!t.Ready) { _xitSent = false; return; }
            if (!_s.XitOn) return;
            if (!_xitSent) { ApplyXit(quiet: true); return; }
            if (t.FreqA > 0 && t.FreqA != _xitBase) { ApplyXit(quiet: true); return; }
            if (_xitSplit && !t.Split && (DateTime.UtcNow - _xitAt).TotalSeconds > 2)
            {
                _s.XitOn = false; _xitSplit = false; _xit.IsChecked = false; _dirty = true;
                Flash(Lang.T("Split spento dalla radio: XIT spento", "Split turned off on the radio: XIT off", "Split desactivado en la radio: XIT desactivado", "Split désactivé sur la radio : XIT désactivé", "Split выключен на трансивере: XIT выключен", "Split am Funkgerät ausgeschaltet: XIT aus"), 3);
            }
        }

        /// <summary>
        /// Stato a Log4OM come fa JTDX (messaggio Status sulla stessa porta del Log QSO): il nominativo scritto
        /// qui compare nella casella di Log4OM. Si manda quando cambia il nominativo o la frequenza, e ogni 15 s.
        /// </summary>
        private async void SendLogStatus()
        {
            var now = DateTime.UtcNow;
            // il nominativo nella finestra di Log4OM (Remote control): appena si smette di scrivere, e a ogni QSY dallo skimmer
            if (_s.Log4OmCallOn && now >= _l4CallAt && _s.Call != _l4CallSent)
            {
                _l4CallAt = DateTime.MaxValue;
                _l4CallSent = _s.Call;
                try { await HfSunSdr.Logging.Log4OmRemote.SendCallsignAsync(_s.LogUdpHost, _s.Log4OmCallPort, _s.Call); }
                catch (Exception ex) { Log(Lang.T("Nominativo a Log4OM: ", "Callsign to Log4OM: ") + ex.Message); }
            }
            if (!_s.LogUdpOn || _s.LogFormat == 2) return;
            long hz = _engine.Tci?.Ready == true ? _engine.Tci.FreqA : 0;
            bool callDue = now >= _callSentAt;
            bool changed = _lastStatusCall != _s.Call && callDue || Math.Abs(hz - _lastStatusHz) >= 100;
            if (!changed && now - _statusAt < TimeSpan.FromSeconds(15)) return;
            if (_lastStatusCall != _s.Call && !callDue) return;   // si sta ancora scrivendo
            _callSentAt = DateTime.MaxValue;
            _lastStatusCall = _s.Call; _lastStatusHz = hz; _statusAt = now;
            try { await HfSunSdr.Logging.WsjtxUdp.SendStatusAsync(_s.LogUdpHost, _s.LogUdpPort, hz, _s.Call, _s.MyCall, _engine.Tci?.Trx == true); }
            catch (Exception ex) { Log(Lang.T("Stato a Log4OM: ", "Status to Log4OM: ", "Estado a Log4OM: ", "État vers Log4OM : ", "Состояние в Log4OM: ", "Status an Log4OM: ") + ex.Message); }
        }

        private void ClearDecode()
        {
            _rxText.Clear(); _rxHeld.Clear(); _txOpen = false; _rxPending.Text = ""; RenderRx(); _wf.ClearChars();
            if (_engine.Receiver.Deep is { } d) _engine.MainFromFrame = HfSunSdr.Morse.CallReader.LastFrame(d) + 1;
        }

        private void Log(string l) => _engine.LogLines.Enqueue($"{DateTime.Now:HH:mm:ss} {l}");

        private void Tick()
        {
            _ticks++;
            if (_ticks % 5 == 0)
            {
                _ovl.IsVisible = RspOverload.Show; FollowRspBand(); _engine.TickAutoLna(); UpdateLnaLabel();
                // decodifica dall'SDR: il tono del pitch della radio e il tasto grigio se l'IQ non arriva
                if (_s.DecodeFromSdr && _monHz == 0) _engine.SdrAudioPitch = _engine.RadioPitch(out _) ?? _s.PitchHz;
                SyncDecSdr();
                if (_sdrNr.IsChecked == true && !_s.SdrAudioNr) SyncSdrBar();   // NR spento da un errore
            }
            bool any = false;
            while (_engine.Rows.TryDequeue(out var row)) { _wf.Add(row.row, row.t); any = true; }
            while (_engine.DeepChars.TryDequeue(out var chars)) _wf.AddChars(chars);
            _wf.DecodeHz = _engine.Receiver.DecodeHz;
            if (_ticks % 25 == 0) AutoPitch();
            if (_ticks % 10 == 0) AutoCenter();
            if (_ticks % 5 == 0) SendLogStatus();
            if (_ticks % 5 == 1) WatchQsy();
            if (_ticks % 25 == 3) UpdateLabels();
            if (any && _decodePanel.IsVisible) _wf.InvalidateVisual();

            if (_engine.ListenEnded) StopListen(Lang.T("la stazione non c'è più", "the station is gone"));
            // la stazione seguita: lo skimmer ne affina la frequenza, il suono la segue; il tono è quello della radio
            if (_monHz != 0 && _monOfVfo)
            {
                if (_engine.Tci?.FreqA is long vfo && vfo > 0) _engine.ListenHz = _monHz = vfo;
                if (_ticks % 5 == 2) _engine.SdrAudioPitch = _engine.RadioPitch(out _) ?? _s.PitchHz;
            }
            else if (_monHz != 0 && _ticks % 5 == 2 && _engine.Skimmer is { } lsk)
            {
                HfSunSdr.Dsp.SkimmerChannel? mc = null;
                var chs = lsk.Channels;
                foreach (var lc in chs) if (lc.Id == _engine.MonitorId && !_engine.MonitorLost) { mc = lc; break; }
                if (mc == null)
                {
                    // il canale non c'è più (pausa lunga, centro cambiato): si riaggancia quello sulla stessa frequenza
                    foreach (var lc in chs) if (Math.Abs(lc.FrequencyHz - _monHz) <= 60 && (mc == null || Math.Abs(lc.FrequencyHz - _monHz) < Math.Abs(mc.FrequencyHz - _monHz))) mc = lc;
                    if (mc != null) { _engine.MonitorId = mc.Id; _engine.MonitorLost = false; }
                }
                if (mc != null) { _monHz = mc.FrequencyHz; _engine.ListenHz = mc.FrequencyHz; }
                _engine.SdrAudioPitch = _engine.RadioPitch(out _) ?? _s.PitchHz;
            }
            // ogni 10 s, se il suono dall'SDR ha avuto buchi o salti, lo dice (con il carico dello skimmer)
            if (_monHz != 0 && _ticks % 100 == 7)
            {
                var (gaps, drops) = _engine.SdrAudioStats;
                int skipped = _engine.SkimmerSkipped;
                if (gaps != _lastGaps || drops != _lastDrops || skipped != _lastSkipped)
                {
                    string m = Lang.T($"Suono dall'SDR: {gaps - _lastGaps} buchi, {drops - _lastDrops} salti negli ultimi 10 s (skimmer {_engine.SkimmerLoad * 100:0} %, {skipped - _lastSkipped} blocchi saltati dallo skimmer)",
                        $"Sound from the SDR: {gaps - _lastGaps} gaps, {drops - _lastDrops} skips in the last 10 s (skimmer {_engine.SkimmerLoad * 100:0} %, {skipped - _lastSkipped} blocks skipped by the skimmer)");
                    Log(m); Engine.LogToFile(m);
                    _lastGaps = gaps; _lastDrops = drops; _lastSkipped = skipped;
                }
            }
            // dopo una QSY dallo skimmer il suono è della stazione della radio: girata la manopola, si spegne
            if (_monHz != 0 && _monFromQsy && DateTime.UtcNow > _selfQsyUntil && _engine.Tci?.FreqA is long mfa && mfa > 0 && Math.Abs(mfa - _monRadioHz) >= QsyMinHz)
                StopMonitor(Lang.T("QSY della radio", "radio QSY"));
            // la radio ha cambiato frequenza (manopola, QSY): la decodifica torna alla radio
            if (_engine.ListenId != 0 && _engine.Tci?.FreqA is long fa && fa > 0 && _listenRadioHz > 0 && Math.Abs(fa - _listenRadioHz) >= QsyMinHz)
                StopListen(Lang.T("QSY della radio", "radio QSY"));
            bool txt = false;
            // mentre si trasmette il testo ricevuto aspetta: la riga [TX …] resta intera
            while (_engine.RxText.TryDequeue(out var t)) { if (_txOpen) _rxHeld.Append(t); else _rxText.Append(t); txt = !_txOpen || txt; }
            var now = DateTime.UtcNow;
            bool echoNew = false;
            var echoChars = new StringBuilder();
            while (_engine.TxEcho.TryDequeue(out var c)) { echoChars.Append(c); echoNew = true; }
            if (echoNew)
            {
                if (!_txOpen)
                {
                    if (_rxText.Length > 0 && _rxText[^1] != '\n') _rxText.Append('\n');
                    _rxText.Append(TxStart).Append($"[TX - {DateTime.Now:HH:mm:ss}] - ");
                    _txOpen = true;
                }
                _rxText.Append(echoChars);
                _txLastEcho = now;
                txt = true;
            }
            else if (_txOpen && now - _txLastEcho > TxCloseAfter)
            {
                while (_rxText.Length > 0 && _rxText[^1] == ' ') _rxText.Length--;
                _rxText.Append(TxEnd).Append('\n');
                _txOpen = false;
                _rxText.Append(_rxHeld.ToString().TrimStart());
                _rxHeld.Clear();
                txt = true;
            }
            if (txt)
            {
                if (_rxText.Length > 6000) _rxText.Remove(0, _rxText.Length - 5000);
                RenderRx();
            }
            var pend = _engine.Pending;
            if (pend is { } pv && !ReferenceEquals(pv.chars, _lastPendingChars))
            {
                _lastPendingChars = pv.chars;
                _rxPending.Text = pv.text;
                _wf.SetPending(pv.chars);
                txt = true;
            }
            if (!_engine.DeepActive && _rxPending.Text?.Length > 0) _rxPending.Text = "";
            if (txt) _rxScroll.ScrollToEnd();
            bool echo = echoNew;
            if (echoNew) _echoText.Append(echoChars);
            if (echo)
            {
                if (_echoText.Length > 200) _echoText.Remove(0, _echoText.Length - 200);
                _echo.Text = "TX › " + _echoText;
            }
            _level.Value = _engine.Receiver.Decoder.Level;

            if (_dirty && _ticks % 50 == 0) { _dirty = false; _s.Save(); }
            while (_engine.Reports.TryDequeue(out var rep)) On599(rep.hz, rep.call);
            if (_ticks % 6 == 0) UpdateStatus();
            if (_ticks % 6 == 0 && (_skimPanel.IsVisible || _engine.SkimmerOn)) UpdateSkimmer();
        }

        private string? _lastLog;
        private DateTime _manualPitchUntil, _afcHold;
        private object? _lastPendingChars;
        private string _flash = "";
        private DateTime _flashUntil;
        private bool _flashError;
        private readonly ToggleButton _afc;

        /// <summary>LNA − / +: nuovo stato salvato e applicato subito al ricevitore che lavora.</summary>
        private void StepLna(int d)
        {
            var rsp = _engine.Rsp;
            if (rsp == null) return;
            int eff = _engine.EffectiveLna;
            int v = Math.Clamp(eff + d, 0, rsp.MaxLna);
            if (v == eff) return;
            // scelta a mano: diventa il valore della banda e l'automatico riparte da lì
            _s.RspLna = v; _engine.AutoLna.Reset(); _s.RspRememberBand(); _dirty = true;
            _engine.ApplyRspOptions();
            UpdateLnaLabel();
        }

        /// <summary>
        /// La radio ha cambiato banda: l'SDRplay prende LNA e guadagno memorizzati per quella banda (ogni banda ha
        /// rumore e segnali diversi).
        /// </summary>
        private void FollowRspBand()
        {
            if (_engine.Rsp == null || _engine.Tci is not { Ready: true } t) return;
            string band = HfSunSdr.Logging.Adif.Band(t.FreqA);
            if (band.Length == 0 || band == _s.RspBand) return;
            string from = _s.RspBand;
            bool changed = _s.RspSwitchBand(band);
            bool hadAuto = _engine.AutoLna.Extra > 0;
            _engine.AutoLna.Reset();   // l'automatico riparte dal valore della nuova banda
            _dirty = true;
            if (!changed && !hadAuto) return;
            _engine.ApplyRspOptions();
            if (from.Length > 0)
                Log(Lang.T($"SDRplay: banda {band}, LNA e guadagno di questa banda", $"SDRplay: {band} band, LNA and gain of this band"));
        }

        /// <summary>«LNA 2 −12 dB» accanto a OVL, visibile solo con un SDRplay che lavora.</summary>
        private void UpdateLnaLabel()
        {
            var rsp = _engine.Rsp;
            _lnaPanel.IsVisible = rsp != null;
            if (rsp == null) return;
            int lna = _engine.EffectiveLna, db = rsp.LnaDb(lna);
            int extra = lna - _s.RspLna;
            string t = (db >= 0 ? $"LNA {lna}  −{db} dB" : $"LNA {lna}") + (extra > 0 ? $"  (A+{extra})" : "");
            if (_lnaAuto.IsChecked != _s.RspAutoLna) _lnaAuto.IsChecked = _s.RspAutoLna;
            if (_lnaText.Text != t) _lnaText.Text = t;
        }
        private readonly ToggleButton _cluster;
        private readonly Button _update;
        private HfSunSdr.Update.UpdateInfo? _updateInfo;

        /// <summary>Controllo degli aggiornamenti su GitHub (in silenzio se la rete non risponde).</summary>
        private async void CheckForUpdate()
        {
            try
            {
                var u = await HfSunSdr.Update.UpdateCheck.CheckAsync(CreditsWindow.AppVersion);
                if (u == null) return;
                bool fresh = _updateInfo == null || _updateInfo.Version != u.Version;   // si avvisa una volta sola per versione
                _updateInfo = u;
                _update.Content = $"⬆ {u.Version.ToString(3)}";
                ToolTip.SetTip(_update, Lang.T($"È uscito {HfSunSdr.Brand.Name} {u.Version.ToString(3)}: clic per aprire la pagina della release e scegliere il file", $"{HfSunSdr.Brand.Name} {u.Version.ToString(3)} is out: click to open the release page and pick the file", $"Ha salido {HfSunSdr.Brand.Name} {u.Version.ToString(3)}: haz clic para abrir la página de la versión y elegir el archivo", $"{HfSunSdr.Brand.Name} {u.Version.ToString(3)} est sorti : cliquez pour ouvrir la page de la version et choisir le fichier", $"Вышел {HfSunSdr.Brand.Name} {u.Version.ToString(3)}: щёлкните, чтобы открыть страницу версии и выбрать файл", $"{HfSunSdr.Brand.Name} {u.Version.ToString(3)} ist erschienen: klicken, um die Versionsseite zu öffnen und die Datei zu wählen"));
                _update.IsVisible = true;
                if (!fresh) return;
                Flash(Lang.T($"Nuova versione {HfSunSdr.Brand.Name} {u.Version.ToString(3)}: clic su ⬆ in alto", $"New version {HfSunSdr.Brand.Name} {u.Version.ToString(3)}: click ⬆ at the top", $"Nueva versión {HfSunSdr.Brand.Name} {u.Version.ToString(3)}: haz clic en ⬆ arriba", $"Nouvelle version {HfSunSdr.Brand.Name} {u.Version.ToString(3)} : cliquez sur ⬆ en haut", $"Новая версия {HfSunSdr.Brand.Name} {u.Version.ToString(3)}: нажмите ⬆ вверху", $"Neue Version {HfSunSdr.Brand.Name} {u.Version.ToString(3)}: oben auf ⬆ klicken"), 8);
                Log(Lang.T($"Aggiornamento disponibile: {u.Tag} → {u.DownloadUrl}", $"Update available: {u.Tag} → {u.DownloadUrl}", $"Actualización disponible: {u.Tag} → {u.DownloadUrl}", $"Mise à jour disponible : {u.Tag} → {u.DownloadUrl}", $"Доступно обновление: {u.Tag} → {u.DownloadUrl}", $"Update verfügbar: {u.Tag} → {u.DownloadUrl}"));
            }
            catch (Exception ex) { Log(Lang.T("Controllo aggiornamenti non riuscito: ", "Update check failed: ", "Búsqueda de actualizaciones fallida: ", "Recherche de mise à jour échouée : ", "Ошибка проверки обновлений: ", "Update-Suche fehlgeschlagen: ") + ex.Message); }
        }
        private static readonly IBrush ClusterTextBrush = new SolidColorBrush(Color.FromRgb(90, 210, 255));
        private double _afcLast = double.NaN;
        private int _afcSame;

        /// <summary>
        /// Autocentratura: se il segnale decodificato sta fuori dal pitch di più di 8 Hz, in modo stabile per
        /// 0,8 s, la radio si sposta di quanto serve (VFO A); in CWL lo spostamento è al contrario.
        /// </summary>
        private async void AutoCenter()
        {
            var t = _engine.Tci;
            var rx = _engine.Receiver;
            if (!_s.AutoCenter || t == null || !t.Ready || !t.IsCw || t.Trx || DateTime.UtcNow < _afcHold) { _afcSame = 0; return; }
            double off = rx.DecodeHz - rx.PitchHz;
            if (Math.Abs(off) < 8 || rx.Decoder.SnrDb < 8) { _afcSame = 0; _afcLast = double.NaN; return; }
            _afcSame = !double.IsNaN(_afcLast) && Math.Abs(off - _afcLast) < 6 ? _afcSame + 1 : 0;
            _afcLast = off;
            if (_afcSame < 2) return;
            _afcSame = 0; _afcLast = double.NaN;
            _afcHold = DateTime.UtcNow.AddSeconds(1.5);
            rx.SetPitch(rx.PitchHz);   // il decodificatore torna sul pitch: il segnale ci arriva con la radio
            SelfQsy(); await t.SetFreqAAsync(t.FreqA + (long)Math.Round(t.IsCwLower ? -off : off));
        }

        private void SaveRecording()
        {
            try
            {
                var a = _engine.Receiver.LastAudio(60);
                if (a.Length < 8000) { Log(Lang.T("Niente da registrare: manca l'audio della radio", "Nothing to record: no audio from the radio", "Nada que grabar: no llega audio de la radio", "Rien à enregistrer : pas d'audio de la radio", "Нечего записывать: нет звука от трансивера", "Nichts aufzunehmen: kein Audio vom Funkgerät")); return; }
                string dir = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), HfSunSdr.Brand.DocsFolder);
                System.IO.Directory.CreateDirectory(dir);
                long qrg = _engine.Tci?.FreqA ?? 0;
                string path = System.IO.Path.Combine(dir, $"rx-{DateTime.Now:yyyyMMdd-HHmmss}-{qrg / 1000.0:0.00}kHz-pitch{_engine.Receiver.PitchHz:0}.wav".Replace(',', '.'));
                HfSunSdr.Dsp.WavFile.WriteMono16(path, a, HfSunSdr.Dsp.CwReceiver.Rate);
                Log(Lang.T($"Registrato: {path}", $"Recorded: {path}", $"Grabado: {path}", $"Enregistré : {path}", $"Записано: {path}", $"Aufgenommen: {path}"));
                _flash = Lang.T($"Salvato in Documenti › {HfSunSdr.Brand.Name}: ", $"Saved in Documents › {HfSunSdr.Brand.Name}: ", $"Guardado en Documentos › {HfSunSdr.Brand.Name}: ", $"Enregistré dans Documents › {HfSunSdr.Brand.Name} : ", $"Сохранено в Документы › {HfSunSdr.Brand.Name}: ", $"Gespeichert in Dokumente › {HfSunSdr.Brand.Name}: ") + System.IO.Path.GetFileName(path);
                _flashUntil = DateTime.UtcNow.AddSeconds(8);
                _status.Text = _flash;
            }
            catch (Exception ex) { Log(Lang.T("Registrazione non riuscita: ", "Recording failed: ", "Grabación fallida: ", "Enregistrement échoué : ", "Ошибка записи: ", "Aufnahme fehlgeschlagen: ") + ex.Message); }
        }

        /// <summary>Pitch preso dalla radio: si segue se cambia di almeno 8 Hz.</summary>
        private void AutoPitch()
        {
            if (!_s.AutoPitch || DateTime.UtcNow < _manualPitchUntil) return;
            var p = _engine.RadioPitch(out string src);
            if (p is not double hz || Math.Abs(hz - _engine.Receiver.PitchHz) < 8) return;
            _s.PitchHz = hz;
            _engine.Receiver.SetPitch(hz);
            _wf.PitchHz = hz;
            Log($"Pitch {hz:0} Hz ({src})");
            _dirty = true;
        }

        /// <summary>
        /// 599 sul panorama di ExpertSDR3: «599-NOMINATIVO» rosso per l'ultimo e arancione per il penultimo. I vecchi si
        /// tolgono; con l'opzione spenta si tolgono tutti.
        /// </summary>
        private void Send599Spots()
        {
            var t = _engine.Tci;
            if (t == null || !t.Ready) return;
            foreach (var old in _sent599) _ = t.SpotDeleteAsync(old);
            _sent599.Clear();
            if (!AppSettings.InExpert(_s.Where599)) return;
            for (int i = 0; i < _reports.Count; i++)
            {
                string label = "599-" + (string.IsNullOrEmpty(_reports[i].call) ? (i + 1).ToString(CultureInfo.InvariantCulture) : _reports[i].call);
                _ = t.SpotAsync(label, _reports[i].hz, i == 0 ? _s.Spot599LastColor : _s.Spot599PrevColor, i == 0 ? Lang.T("ultimo 599", "last 599", "último 599", "dernier 599", "последний 599", "letztes 599") : Lang.T("penultimo 599", "previous 599", "penúltimo 599", "avant-dernier 599", "предпоследний 599", "vorletztes 599"));
                _sent599.Add(label);
            }
        }

        /// <summary>Frecce del 599 nella striscia (se si vedono su SunKey) e spot su ExpertSDR3 (se scelto).</summary>
        private void Show599()
        {
            _strip.Reports.Clear();
            if (AppSettings.InSunKey(_s.Where599)) _strip.Reports.AddRange(_reports);
            Update599Info();
            _strip.InvalidateVisual();
            Send599Spots();
        }

        /// <summary>Dopo le impostazioni: toglie da ExpertSDR3 gli spot che non ci devono più stare e rimette il resto.</summary>
        private void ApplySpotPlaces()
        {
            if (!AppSettings.InExpert(_s.SpotsWhere) && _engine.Tci is { Ready: true } t)
                foreach (var call in _spotted.Values.Distinct()) _ = t.SpotDeleteAsync(call);
            _spotted.Clear();
            Show599();
            UpdateLabels();
        }

        /// <summary>Nuovo 599: diventa l'ultimo; il precedente diventa il penultimo (se su un'altra frequenza).</summary>
        private void On599(long hz, string call)
        {
            if (!_s.Show599) return;   // tasto 599 spento
            // in un pile-up riconosciuto contano solo i 599 dalla parte dove il DX ascolta (non quelli del DX stesso o dall'altra parte)
            if (PileAuto && _pileInfo is { } pi && (pi.Up ? hz <= pi.DxHz + HfSunSdr.Spots.PileupDetector.NearHz : hz >= pi.DxHz - HfSunSdr.Spots.PileupDetector.NearHz)) return;
            // con il DX Track sentito, il 599 del DX stesso non conta: contano quelli di chi passa
            if (DxHeard && Math.Abs(hz - _dxHz) <= HfSunSdr.Spots.PileupDetector.NearHz) return;
            // Pile Up acceso: contano solo i 599 di chi chiama UP, da 0,3 a 10 kHz sopra il DX (DX Alert sentito, altrimenti
            // il VFO A, dove ascolti il DX); quelli di altri QSO in giro per la banda non dicono dove ascolta lui
            if (_pileManual == true && PileDxHz() is long dx && dx > 0 && (hz <= dx + HfSunSdr.Spots.PileupDetector.NearHz || hz > dx + PileWindowHz)) return;
            _pile.Add(hz, DateTime.UtcNow);
            if (_reports.Count > 0 && Math.Abs(_reports[0].hz - hz) < 80) _reports[0] = (hz, call, DateTime.UtcNow);
            else
            {
                _reports.Insert(0, (hz, call, DateTime.UtcNow));
                if (_reports.Count > 2) _reports.RemoveAt(2);
            }
            Show599();
            _strip.InvalidateVisual();
        }

        /// <summary>Fin dove sopra il DX si cercano i 599 di chi chiama in un pile-up (solo UP).</summary>
        private const long PileWindowHz = 10_000;

        /// <summary>Frequenza del DX nel pile-up: quella del DX Alert se lo skimmer lo sente, altrimenti il VFO A della radio.</summary>
        private long? PileDxHz()
        {
            if (DxHeard) return _dxHz;
            var t = _engine.Tci;
            return t != null && t.Ready && t.FreqA > 0 ? t.FreqA : null;
        }

        /// <summary>LED «Collegato» sotto Collega/Scollega: acceso verde con la radio pronta, spento altrimenti; sotto, il modello.</summary>
        private void SetLed(bool on, string model)
        {
            _led.Background = on ? Brushes.LimeGreen : new SolidColorBrush(Color.FromRgb(60, 60, 60));
            _led.BoxShadow = on ? new BoxShadows(new BoxShadow { Blur = 5, Color = Color.FromArgb(200, 50, 255, 50) }) : default;
            _ledText.Text = Lang.T("Collegato", "Connected", "Conectado", "Connecté", "Подключено", "Verbunden");
            _ledText.Foreground = on ? Brushes.LimeGreen : Brushes.DimGray;
            _radioName.Text = model;
            _radioName.IsVisible = model.Length > 0;
        }

        /// <summary>Modello della radio: dal TCI (SunSDR2DX → «SunSDR2 DX»), MB1, dal Flex (FLEX-8600) o dall'indirizzo CI-V (IC-7610 / IC-7760).</summary>
        private string RadioModel(Rig.IRadio t)
        {
            string d = (t.Device ?? "").Trim();
            if (_s.IsMb1 || d.Contains("MB1", StringComparison.OrdinalIgnoreCase)) return "SunSDR MB1";
            if (_s.IsFlex && d.Length == 0) return "FlexRadio";     // modello non ancora arrivato dalla radio
            if (d.Contains('/')) return _s.IsIcom ? "Icom" : d;      // modello Icom non ancora riconosciuto
            foreach (var suf in new[] { "DX", "PRO", "QRP" })
                if (d.StartsWith("SunSDR", StringComparison.OrdinalIgnoreCase) && d.EndsWith(suf, StringComparison.OrdinalIgnoreCase) && d.Length > suf.Length && d[d.Length - suf.Length - 1] != ' ')
                    return d[..^suf.Length] + " " + d[^suf.Length..];
            return d;
        }

        private void UpdateStatus()
        {
            var t = _engine.Tci;
            while (_engine.LogLines.TryDequeue(out var l)) _lastLog = l;
            if (t == null)
            {
                if (DateTime.UtcNow < _flashUntil) _status.Text = _flash;
                else _status.Text = Lang.T("Radio scollegata (tasto Collega)", "Radio disconnected (Connect button)", "Radio desconectada (botón Conectar)", "Radio déconnectée (bouton Connecter)", "Трансивер отключён (кнопка Подключить)", "Funkgerät getrennt (Taste Verbinden)");
                _dot.Background = Brushes.Gray;
                ToolTip.SetTip(_dot, Lang.T("Scollegato", "Disconnected", "Desconectado", "Déconnecté", "Отключено", "Getrennt"));
                SetLed(false, "");
                _cwChecked = false;
                return;
            }
            var d = _engine.Receiver.Decoder;
            WatchXit(t);
            ForceCwOnConnect(t);
            if (_flashError && DateTime.UtcNow >= _flashUntil) { _flashError = false; _status.ClearValue(TextBlock.ForegroundProperty); }
            if (DateTime.UtcNow < _flashUntil) _status.Text = _flash;
            else if (t.Ready)
            {
                _notReadySince = DateTime.MaxValue;
                string mode = t.Modulation.ToUpperInvariant();
                // FTDX10: quale VFO si ascolta (A o B in primo piano)
                string vfo = t is HfSunSdr.Yaesu.YaesuClient yv ? (yv.VfoBActive ? "VFO B " : "VFO A ") : "";
                _status.Text = $"{vfo}{Qrg(t.FreqA)} {mode}{(t.Split ? " SPLIT" : "")}{(t.Trx ? " TX" : "")}";
                ToolTip.SetTip(_status, $"{t.Device} via {t.LinkName} {t.Endpoint}" + (t.Split ? Lang.T($" · TX su {Qrg(t.FreqB)}", $" · TX on {Qrg(t.FreqB)}", $" · TX en {Qrg(t.FreqB)}", $" · TX sur {Qrg(t.FreqB)}", $" · TX на {Qrg(t.FreqB)}", $" · TX auf {Qrg(t.FreqB)}") : ""));
                _dot.Background = t.Trx ? Brushes.Red : t.IsCw ? Brushes.LimeGreen : Brushes.Orange;
                ToolTip.SetTip(_dot, t.IsCw ? Lang.T("Collegato, modo CW", "Connected, CW mode", "Conectado, modo CW", "Connecté, mode CW", "Подключено, режим CW", "Verbunden, Betriebsart CW") : Lang.T("Collegato: per decodificare metti la radio in CW", "Connected: put the radio in CW to decode", "Conectado: pon la radio en CW para decodificar", "Connecté : mettez la radio en CW pour décoder", "Подключено: переведите трансивер в CW для декодирования", "Verbunden: Funkgerät zum Dekodieren auf CW stellen"));
                SetLed(true, RadioModel(t));
                UpdateTxInfo(t);
            }
            else
            {
                if (_notReadySince == DateTime.MaxValue) _notReadySince = DateTime.UtcNow;
                // dopo qualche secondo senza radio: cosa controllare, in parole semplici
                string? hint = (DateTime.UtcNow - _notReadySince).TotalSeconds > 6 ? ConnectionHint(t.Connected) : null;
                _status.Text = hint ?? (t.Connected ? Lang.T($"{t.LinkName} collegato, attendo la radio", $"{t.LinkName} connected, waiting for the radio", $"{t.LinkName} conectado, esperando la radio", $"{t.LinkName} connecté, en attente de la radio", $"{t.LinkName} подключён, ожидание трансивера", $"{t.LinkName} verbunden, warte auf das Funkgerät") : Lang.T($"{t.LinkName} {t.Endpoint} non raggiungibile", $"{t.LinkName} {t.Endpoint} not reachable", $"{t.LinkName} {t.Endpoint} no accesible", $"{t.LinkName} {t.Endpoint} injoignable", $"{t.LinkName} {t.Endpoint} недоступен", $"{t.LinkName} {t.Endpoint} nicht erreichbar"));
                ToolTip.SetTip(_status, hint != null ? ConnectionHelp(t.Connected) : null);
                _dot.Background = t.Connected ? Brushes.Orange : Brushes.Gray;
                ToolTip.SetTip(_dot, _lastLog ?? t.Status);
                SetLed(false, "");
                UpdateTxInfo(t);
            }
            // con la radio pronta la scritta frequenza/modo ha larghezza fissa (posto per "28025.00 CW SPLIT"):
            // così la targhetta XIT resta sempre nello stesso punto, anche quando compare SPLIT o TX
            if (t.Ready)
            {
                if (_statusFixedW <= 0)
                {
                    var probe = new TextBlock { FontFamily = _status.FontFamily, FontSize = _status.FontSize, Text = "28025.00 CW SPLIT" };
                    probe.Measure(Size.Infinity);
                    _statusFixedW = Math.Ceiling(probe.DesiredSize.Width) ;
                }
                _status.Width = _statusFixedW;
            }
            else _status.Width = double.NaN;
            // con un segnale: velocità, rapporto linea/punto misurato e S/N (il pitch passa nel suggerimento)
            string ratio = d.DashRatio.ToString("0.0", CultureInfo.InvariantCulture).Replace('.', ',');
            _rxInfo.Text = d.SnrDb > 6 ? $"{d.Wpm:0} WPM {ratio}:1 {d.SnrDb:0} dB" : $"{_engine.Receiver.PitchHz:0} Hz";
            ToolTip.SetTip(_rxInfo, (_engine.DeepActive ? Lang.T("Decodifica DeepCW", "DeepCW decoding", "Decodificación DeepCW", "Décodage DeepCW", "Декодирование DeepCW", "DeepCW-Dekodierung") : Lang.T("Decodifica classica", "Classic decoding", "Decodificación clásica", "Décodage classique", "Классическое декодирование", "Klassische Dekodierung")) + Lang.T($" · pitch {_engine.Receiver.PitchHz:0} Hz, segnale a {_engine.Receiver.DecodeHz:0} Hz · linea/punto {ratio}:1 (si adatta da 2:1 a 4:1), peso {d.Weight * 100:+0;-0;0} %", $" · pitch {_engine.Receiver.PitchHz:0} Hz, signal at {_engine.Receiver.DecodeHz:0} Hz · dash/dot {ratio}:1 (adapts from 2:1 to 4:1), weight {d.Weight * 100:+0;-0;0} %", $" · tono {_engine.Receiver.PitchHz:0} Hz, señal a {_engine.Receiver.DecodeHz:0} Hz · raya/punto {ratio}:1 (se adapta de 2:1 a 4:1), peso {d.Weight * 100:+0;-0;0} %", $" · tonalité {_engine.Receiver.PitchHz:0} Hz, signal à {_engine.Receiver.DecodeHz:0} Hz · trait/point {ratio}:1 (s'adapte de 2:1 à 4:1), poids {d.Weight * 100:+0;-0;0} %", $" · тон {_engine.Receiver.PitchHz:0} Гц, сигнал на {_engine.Receiver.DecodeHz:0} Гц · тире/точка {ratio}:1 (подстраивается от 2:1 до 4:1), вес {d.Weight * 100:+0;-0;0} %", $" · Tonhöhe {_engine.Receiver.PitchHz:0} Hz, Signal bei {_engine.Receiver.DecodeHz:0} Hz · Strich/Punkt {ratio}:1 (passt sich von 2:1 bis 4:1 an), Gewichtung {d.Weight * 100:+0;-0;0} %"));
        }

        /// <summary>
        /// Nominativi sulla cascata: quelli del cluster (se acceso) e quelli decodificati (skimmer e decodificatore
        /// principale), alla loro frequenza audio = pitch ± (frequenza − VFO A).
        /// </summary>
        private void UpdateLabels()
        {
            _wf.Labels.Clear();
            var tci = _engine.Tci;
            long dial = tci?.FreqA ?? 0;
            if (dial > 0)
            {
                double pitch = _engine.Receiver.PitchHz;
                int sign = tci!.IsCwLower ? -1 : 1;
                double Audio(long hz) => pitch + sign * (hz - dial);
                long span = (long)(HWaterfall.MaxHz - HWaterfall.MinHz);
                if (_s.ClusterOn && _engine.Cluster is { } cl)
                    foreach (var sp in cl.Spots(dial - span, dial + span))
                    {
                        double a = Audio(sp.FrequencyHz);
                        if (a >= HWaterfall.MinHz && a <= HWaterfall.MaxHz) _wf.Labels.Add((a, sp.Call, true));
                    }
                bool show = AppSettings.InSunKey(_s.SpotsWhere);
                if (_engine.Skimmer is { } sk)
                    foreach (var c in sk.Channels)
                    {
                        double a = Audio(c.FrequencyHz);
                        if (a < HWaterfall.MinHz || a > HWaterfall.MaxHz) continue;
                        if (show && _engine.CallOf(c, c.Text) is { } call) _wf.Labels.Add((a, call, false));
                    }
            }
            // il decodificatore principale: l'ultimo nominativo nel testo recente, sul segnale che sta seguendo
            int n = Math.Min(_rxText.Length, 160);
            if (n > 0 && AppSettings.InSunKey(_s.SpotsWhere) && _engine.MainCall(RxOnly(_rxText.ToString(_rxText.Length - n, n))) is { } mine
                && !_wf.Labels.Any(l => !l.cluster && l.call == mine))
                _wf.Labels.Add((_engine.Receiver.DecodeHz, mine, false));
            if (_decodePanel.IsVisible) _wf.InvalidateVisual();
        }

        private void UpdateSkimmer()
        {
            var sk = _engine.Skimmer;
            if (sk == null) { _skimInfo.Text = _engine.Tci?.Ready == true ? Lang.T("attendo il flusso IQ…", "waiting for the IQ stream…", "esperando el flujo IQ…", "en attente du flux IQ…", "ожидание потока IQ…", "warte auf den IQ-Stream…") : Lang.T("radio non collegata", "radio not connected", "radio no conectada", "radio non connectée", "трансивер не подключён", "Funkgerät nicht verbunden"); return; }
            var chans = sk.Channels;
            var seen = new HashSet<int>();
            var real = new HashSet<int>();   // stazioni vere (non rumore, «Trust»): quelle del giornale
            var cty = _engine.Cty;
            string band = CurrentBand();
            var stationCalls = new Dictionary<int, string>();
            var hidden = new List<(HfSunSdr.Dsp.SkimmerChannel C, string Why, string Text)>();
            foreach (var c in chans)
            {
                if (c.CharCount < 3) continue;   // niente righe per i segnali che non hanno ancora dato testo
                string text0 = c.Text;
                string text = text0.Trim();
                var (call0, sure) = _engine.CallInfo(c, text);
                if (call0 != null) stationCalls[c.Id] = call0;
                // righe di solo rumore («I EI EEE EE IE») e «Trust»: si decide all'ingresso. Una riga già mostrata resta
                // finché il segnale c'è (in pausa diventa grigia): il punteggio guarda gli ultimi caratteri e, con la
                // parola che sta arrivando a metà, la riga spariva e tornava mentre la stazione trasmetteva
                bool shown = _rowById.TryGetValue(c.Id, out var had) && had.FilterEpoch == _skimFilterEpoch;
                if (_rowGate.HideReason(c, text, call0, sure, _engine.Calls, _s.SkimTrust, shown || _journalIds.Contains(c.Id), Environment.TickCount64) is { } why)
                {
                    if (why == "noise") stationCalls.Remove(c.Id);
                    hidden.Add((c, why, text));
                    continue;
                }
                real.Add(c.Id);
                // «CQ only» e «599 only» (con tutti e due accesi basta l'uno o l'altro): anche questi solo all'ingresso,
                // la stazione che ha chiamato CQ resta mentre fa il QSO
                if (!shown && (_s.SkimOnlyCq || _s.SkimOnly599) && !((_s.SkimOnlyCq && IsCq(text0)) || (_s.SkimOnly599 && Is599Text(text0)))) continue;
                // «solo nuovi»: i doppi su questa banda spariscono (anche dopo, appena la stazione è nel log)
                if (_s.SkimOnlyNew && (call0 == null || _worked.Status(call0, band) == HfSunSdr.Logging.WorkedStatus.Dupe)) continue;
                seen.Add(c.Id);
                if (_rowById.TryGetValue(c.Id, out var again)) again.FilterEpoch = _skimFilterEpoch;
                if (!_rowById.TryGetValue(c.Id, out var r))
                {
                    r = new SkimmerRow { Id = c.Id, FilterEpoch = _skimFilterEpoch };
                    _rowById[c.Id] = r;
                    int pos = 0;
                    while (pos < _rows.Count && _rows[pos].FrequencyHz < c.FrequencyHz) pos++;
                    _rows.Insert(pos, r);
                }
                r.FrequencyHz = c.FrequencyHz;
                r.Freq = Qrg(c.FrequencyHz);
                r.FreqBrush = OnStationBrush(c.FrequencyHz);
                string? call = call0;
                r.Call = call ?? "";
                r.IsDx = _dx.Length > 0 && (call == _dx || System.Text.RegularExpressions.Regex.IsMatch(text.Length > 80 ? text[^80..] : text, $@"(?<![A-Z0-9/]){System.Text.RegularExpressions.Regex.Escape(_dx)}(?![A-Z0-9/])"));
                if (r.IsDx)
                {
                    sure |= call != _dx;   // non era il nominativo scelto: è scritto così nel testo
                    call = _dx; r.Call = _dx;
                    // DX Alert sentito (la prima volta o su un'altra frequenza): la striscia scorre finché il DX è a un quarto
                    // da sinistra (a destra resta posto per chi chiama UP)
                    if (_dxHz == 0 || !DxHeard || Math.Abs(c.FrequencyHz - _dxHz) > HfSunSdr.Spots.PileupDetector.NearHz)
                    {
                        _strip.RevealAt(c.FrequencyHz, 0.25);
                        _dxBlinksLeft = 6;
                    }
                    _dxHz = c.FrequencyHz; _dxSeen = DateTime.UtcNow;
                }
                r.CallText = call == null ? "" : sure ? call : call + "?";
                r.Locked = _engine.LockedCall(c.FrequencyHz) != null;
                r.NormalBrush = (call != null ? WorkedBrush(call) : null) ?? Brushes.Gold;
                r.CallBrush = r.IsDx ? DxCallBrush : r.NormalBrush;
                var ent = call != null ? cty?.Lookup(call) : null;
                r.Pfx = ent?.Prefix ?? "";
                r.Country = ent != null ? $"{ent.Name} · {ent.Continent} · CQ {ent.CqZone}" : "";
                r.Cq = IsCq(text) ? "CQ" : "";
                r.Wpm = c.Wpm.ToString("0", CultureInfo.InvariantCulture);
                r.Text = text.Length > 60 ? text[^60..] : text;
                r.FullText = text;
                r.RowOpacity = c.Paused ? 0.45 : 1;
                {
                    var since = DateTime.UtcNow - c.CreatedUtc;
                    string head = (call ?? "?") + (call != null && !sure ? Lang.T(" (incerto: il testo non lo conferma ancora, niente spot)", " (unsure: not confirmed by the text yet, no spot)") : "") + (r.Country.Length > 0 ? " · " + r.Country : "") + "\n"
                        + $"{Qrg(c.FrequencyHz)} kHz · {c.SnrDb:0} dB · {c.Wpm:0} WPM" + (c.HasDeep || c.DeepStream != null ? " · DeepCW" : "")
                        + Lang.T($" · si sente dalle {c.CreatedUtc:HH:mm} UTC ({(int)since.TotalMinutes} min)", $" · heard since {c.CreatedUtc:HH:mm} UTC ({(int)since.TotalMinutes} min)")
                        + (c.Paused ? Lang.T($" · in pausa da {(int)(DateTime.UtcNow - c.LastTextUtc).TotalSeconds} s", $" · paused for {(int)(DateTime.UtcNow - c.LastTextUtc).TotalSeconds} s") : "")
                        + (r.Locked ? " · Block" : "");
                    string body = HfSunSdr.Dsp.SkimmerJournal.OneLine(text, 240);
                    r.Tip = head + "\n\n" + body + "\n\n" + Lang.T("Doppio clic: la radio va qui. Clic destro: QRZ.com, Block", "Double-click: the radio goes here. Right-click: QRZ.com, Block");
                }
                if (c.Paused) continue;   // in pausa: niente spot (la stazione tace)
                if (!sure) continue;      // nominativo non confermato dal testo: niente spot
                if (call != null) _engine.SpotServer?.Spot(c.FrequencyHz, call, c.SnrDb, c.Wpm, text.Contains("CQ"));
                if (call != null && AppSettings.InExpert(_s.SpotsWhere) && _engine.Tci?.Ready == true && (!_spotted.TryGetValue(c.Id, out var sc) || sc != call))
                {
                    // il nominativo si completa man mano (IK0A → IK0ABC): lo spot parziale si toglie
                    if (sc != null && !_spotted.Where(kv => kv.Key != c.Id).Any(kv => kv.Value == sc)) _ = _engine.Tci.SpotDeleteAsync(sc);
                    _spotted[c.Id] = call;
                    _ = _engine.Tci.SpotAsync(call, c.FrequencyHz, _s.SpotColor, $"{c.Wpm:0}WPM");
                }
            }
            _journalIds = real;
            _rowGate.Keep(new HashSet<int>(chans.Select(c => c.Id)));
            ShowHidden(hidden);
            UpdateJournal(sk, chans.Where(c => real.Contains(c.Id)).ToList());
            for (int i = _rows.Count - 1; i >= 0; i--)
                if (!seen.Contains(_rows[i].Id)) { _rowById.Remove(_rows[i].Id); _spotted.Remove(_rows[i].Id); _rows.RemoveAt(i); }
            // frecce 599 nell'elenco e striscia della banda
            bool arrows = AppSettings.InSunKey(_s.Where599);
            foreach (var r in _rows)
            {
                r.Mark1 = arrows && _reports.Count > 0 && Math.Abs(_reports[0].hz - r.FrequencyHz) < 80 ? "▶" : "";
                r.Mark2 = arrows && r.Mark1 == "" && _reports.Count > 1 && Math.Abs(_reports[1].hz - r.FrequencyHz) < 80 ? "▶" : "";
            }
            _strip.Stations.Clear();
            _strip.Paused.Clear();
            foreach (var c in chans)
            {
                _strip.Stations.Add((c.FrequencyHz, stationCalls.TryGetValue(c.Id, out var sc2) ? sc2 : ""));
                if (c.Paused) _strip.Paused.Add(c.FrequencyHz);
            }
            // pile-up riconosciuto dai segnali dello skimmer
            var pile = !AutoPileup ? null : HfSunSdr.Spots.PileupDetector.Detect(chans.Select(c => (c.FrequencyHz, c.Text, stationCalls.TryGetValue(c.Id, out var pc) ? pc : (string?)null)).ToList());
            bool wasActive = PileActive;
            if (pile != null) { _pileInfo = pile; _pileSeen = DateTime.UtcNow; }
            UpdatePileLook();
            if (pile != null || wasActive != PileActive) Update599Info();
            _strip.ClusterSpots.Clear();
            if (_s.ClusterOn && _engine.Cluster is { } cl)
                foreach (var sp in cl.Spots(sk.CenterHz - sk.SampleRate / 2, sk.CenterHz + sk.SampleRate / 2)) _strip.ClusterSpots.Add((sp.FrequencyHz, sp.Call));
            if (_engine.LastSkimmerRow is { } row) _strip.SetSpectrum(row, sk.CenterHz, sk.SampleRate);
            if (_engine.Tci is { } tci) { _strip.VfoA = tci.FreqA; _strip.VfoB = tci.FreqB; _strip.Split = tci.Split; _strip.RxOnB = tci is HfSunSdr.Yaesu.YaesuClient yv && yv.VfoBActive; }
            _strip.InvalidateVisual();
            _stripMark?.InvalidateVisual();
            UpdateRecButton();
            int logs = _engine.SpotServer?.ClientCount ?? 0;
            int deepN = sk.DeepChannelCount;
            MeasureCpu();
            _skimInfo.Text = Lang.T($"{_rows.Count} stazioni · {sk.SampleRate / 1000} kHz · {chans.Count} segnali", $"{_rows.Count} stations · {sk.SampleRate / 1000} kHz · {chans.Count} signals", $"{_rows.Count} estaciones · {sk.SampleRate / 1000} kHz · {chans.Count} señales", $"{_rows.Count} stations · {sk.SampleRate / 1000} kHz · {chans.Count} signaux", $"{_rows.Count} станций · {sk.SampleRate / 1000} кГц · {chans.Count} сигналов", $"{_rows.Count} Stationen · {sk.SampleRate / 1000} kHz · {chans.Count} Signale") + (deepN > 0 ? $" ({deepN} DeepCW)" : "") + (sk.PausedCount is int pz && pz > 0 ? Lang.T($" · {pz} in pausa", $" · {pz} paused", $" · {pz} en pausa", $" · {pz} en pause", $" · на паузе: {pz}", $" · {pz} pausiert") : "") + (_s.SkimTrust && hidden.Count > 0 ? Lang.T($" · Trust: {hidden.Count} nascosti", $" · Trust: {hidden.Count} hidden") : "") + CpuText() + (logs > 0 ? Lang.T($" · {logs} log collegati", $" · {logs} loggers connected", $" · {logs} programas de log conectados", $" · {logs} logiciels de log connectés", $" · подключено журналов: {logs}", $" · {logs} Logprogramme verbunden") : "");
        }

        /// <summary>Il file .adi dei QSO: quello scelto in ⚙ oppure Documenti › CWKey › cwkey.adi.</summary>
        private string LogFilePath() => string.IsNullOrWhiteSpace(_s.LogFile) ? DefaultLogFile() : _s.LogFile;

        /// <summary>Rilegge (in sottofondo) il proprio file .adi per i colori dei nominativi già collegati.</summary>
        private void ReloadWorked()
        {
            string path = LogFilePath();
            System.Threading.Tasks.Task.Run(() =>
            {
                int n = _worked.Load(path);
                Engine.LogToFile($"Log per i colori: {path} ({n} QSO, {_worked.Count} nominativi)");
                Dispatcher.UIThread.Post(() => { UpdateLabels(); UpdateSkimmer(); UpdateCallHint(); });
            });
        }

        private DateTime _notReadySince = DateTime.MaxValue;
        private bool _cwChecked;

        /// <summary>
        /// Solo al collegamento: appena la radio dice in che modo è, se non è in CW (USB, LSB…) CWKey la mette in CW.
        /// Dopo non la tocca più: se l'operatore passa a mano in USB, resta in USB. Si riarma a ogni nuovo collegamento.
        /// </summary>
        private void ForceCwOnConnect(HfSunSdr.Rig.IRadio t)
        {
            if (!t.Ready) { _cwChecked = false; return; }
            if (_cwChecked || string.IsNullOrEmpty(t.Modulation)) return;
            _cwChecked = true;
            if (t.IsCw || t.Trx) return;
            string old = t.Modulation.ToUpperInvariant();
            _ = t.SetModulationAsync("cw");
            Flash(Lang.T("Radio messa in CW", "Radio switched to CW", "Radio puesta en CW", "Radio passée en CW", "Трансивер переведён в CW", "Funkgerät auf CW umgeschaltet"), 3);
            Log(Lang.T($"La radio era in {old}: messa in CW", $"The radio was in {old}: switched to CW", $"La radio estaba en {old}: puesta en CW", $"La radio était en {old} : passée en CW", $"Трансивер был в {old}: переведён в CW", $"Das Funkgerät war in {old}: auf CW umgeschaltet"));
        }

        /// <summary>Riga di stato quando la radio non risponde: la cosa da controllare.</summary>
        private string ConnectionHint(bool connected)
        {
            if (_s.IsYaesu)
                return (_s.YaesuCatVia is 1 or 2) ? Lang.T($"OmniRig non trova la radio (passa sopra per l'aiuto)", $"OmniRig does not find the radio (hover for help)", $"OmniRig no encuentra la radio (pasa el ratón para ayuda)", $"OmniRig ne trouve pas la radio (survolez pour l'aide)", $"OmniRig не находит трансивер (наведите для подсказки)", $"OmniRig findet das Funkgerät nicht (Maus darüber für Hilfe)")
                    : connected ? Lang.T($"La radio non risponde al CAT: è accesa? (passa sopra per l'aiuto)", $"The radio does not answer on CAT: is it on? (hover for help)", $"La radio no responde por CAT: ¿está encendida? (pasa el ratón para ayuda)", $"La radio ne répond pas au CAT : est-elle allumée ? (survolez pour l'aide)", $"Трансивер не отвечает по CAT: он включён? (наведите для подсказки)", $"Das Funkgerät antwortet nicht über CAT: ist es an? (Maus darüber für Hilfe)")
                    : Lang.T($"Porta CAT {_s.YaesuCatPort} non aperta (passa sopra per l'aiuto)", $"CAT port {_s.YaesuCatPort} not open (hover for help)", $"Puerto CAT {_s.YaesuCatPort} no abierto (pasa el ratón para ayuda)", $"Port CAT {_s.YaesuCatPort} non ouvert (survolez pour l'aide)", $"Порт CAT {_s.YaesuCatPort} не открыт (наведите для подсказки)", $"CAT-Port {_s.YaesuCatPort} nicht offen (Maus darüber für Hilfe)");
            if (_s.IsIcom)
                return Lang.T("Icom non trovato: cavo USB sulla presa [USB 1] (IC-7610) o [USB B] (IC-7760)? (passa sopra per l'aiuto)", "Icom not found: USB cable on the [USB 1] (IC-7610) or [USB B] (IC-7760) socket? (hover for help)", "Icom no encontrada: ¿cable USB en la toma [USB 1] (IC-7610) o [USB B] (IC-7760)? (pasa el ratón para ayuda)", "Icom introuvable : câble USB sur la prise [USB 1] (IC-7610) ou [USB B] (IC-7760) ? (survolez pour l'aide)", "Icom не найден: USB-кабель в разъёме [USB 1] (IC-7610) или [USB B] (IC-7760)? (наведите для подсказки)", "Icom nicht gefunden: USB-Kabel an Buchse [USB 1] (IC-7610) oder [USB B] (IC-7760)? (Maus darüber für Hilfe)");
            if (_s.IsFlex)
                return connected
                    ? Lang.T("Flex collegato: apri SmartSDR o Maestro (passa sopra per l'aiuto)", "Flex connected: open SmartSDR or Maestro (hover for help)", "Flex conectada: abre SmartSDR o Maestro (pasa el ratón para ayuda)", "Flex connectée : ouvrez SmartSDR ou Maestro (survolez pour l'aide)", "Flex подключён: откройте SmartSDR или Maestro (наведите для подсказки)", "Flex verbunden: SmartSDR oder Maestro öffnen (Maus darüber für Hilfe)")
                    : Lang.T("FlexRadio non trovato: è acceso e in rete? (passa sopra per l'aiuto)", "FlexRadio not found: is it on and on the network? (hover for help)", "FlexRadio no encontrada: ¿está encendida y en la red? (pasa el ratón para ayuda)", "FlexRadio introuvable : est-elle allumée et sur le réseau ? (survolez pour l'aide)", "FlexRadio не найден: он включён и в сети? (наведите для подсказки)", "FlexRadio nicht gefunden: ist es an und im Netzwerk? (Maus darüber für Hilfe)");
            return connected
                ? Lang.T("TCI collegato: premi Start in ExpertSDR3 (passa sopra per l'aiuto)", "TCI connected: press Start in ExpertSDR3 (hover for help)", "TCI conectado: pulsa Start en ExpertSDR3 (pasa el ratón para ayuda)", "TCI connecté : appuyez sur Start dans ExpertSDR3 (survolez pour l'aide)", "TCI подключён: нажмите Start в ExpertSDR3 (наведите для подсказки)", "TCI verbunden: in ExpertSDR3 Start drücken (Maus darüber für Hilfe)")
                : Lang.T($"ExpertSDR3 non risponde: è aperto, con il TCI acceso? (passa sopra per l'aiuto)", $"ExpertSDR3 does not answer: is it open, with TCI on? (hover for help)", $"ExpertSDR3 no responde: ¿está abierto, con TCI activado? (pasa el ratón para ayuda)", $"ExpertSDR3 ne répond pas : est-il ouvert, avec TCI activé ? (survolez pour l'aide)", $"ExpertSDR3 не отвечает: он открыт и TCI включён? (наведите для подсказки)", $"ExpertSDR3 antwortet nicht: ist es offen und TCI eingeschaltet? (Maus darüber für Hilfe)");
        }

        private object? _stripTip;
        private StripMarker? _stripMark;
        private SkimmerRow? _hoverRow;
        private static readonly IBrush HoverRowBrush = new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));

        /// <summary>
        /// Mouse sulla tacca di una stazione nella striscia della banda: suggerimento con frequenza, nominativo e ultimo
        /// testo, e la sua riga nell'elenco dello skimmer si schiarisce (e si porta in vista).
        /// </summary>
        private void OnStripHover(long? hz)
        {
            if (_hoverRow != null) { _hoverRow.RowBrush = Brushes.Transparent; _hoverRow = null; }
            SkimmerRow? row = null;
            if (hz is long f)
            {
                long bd = 120;
                foreach (var r in _rows)
                {
                    long d = Math.Abs(r.FrequencyHz - f);
                    if (d < bd) { bd = d; row = r; }
                }
            }
            if (row == null)
            {
                ToolTip.SetTip(_strip, _stripTip);
                ToolTip.SetIsOpen(_strip, false);
                return;
            }
            _hoverRow = row;
            row.RowBrush = HoverRowBrush;
            _skimList?.ScrollIntoView(row);
            string text = (row.Text ?? "").Trim();
            if (text.Length > 70) text = "…" + text[^70..];
            string head = row.Call.Length > 0 ? $"{row.Freq}  {row.Call}" : row.Freq;
            if (row.Country.Length > 0) head += $"  ({row.Country})";
            if (row.RowOpacity < 1) head += Lang.T("  · in pausa", "  · paused", "  · en pausa", "  · en pause", "  · пауза", "  · pausiert");
            ToolTip.SetTip(_strip, text.Length > 0 ? head + "\n" + text : head);
            ToolTip.SetIsOpen(_strip, true);
        }

        /// <summary>Apre la pagina del nominativo su QRZ.com nel browser.</summary>
        private string _rxRightWord = "";

        /// <summary>La parola della decodifica sotto il punto (lettere, cifre e «/»), maiuscola; vuota se non c'è.</summary>
        private string WordAt(Point p)
        {
            try
            {
                var hit = _rx.TextLayout.HitTestPoint(new Point(p.X - _rx.Padding.Left, p.Y - _rx.Padding.Top));
                string t = _rxShown;
                int i = Math.Clamp(hit.TextPosition, 0, Math.Max(0, t.Length - 1));
                if (t.Length == 0) return "";
                static bool W(char c) => char.IsAsciiLetterOrDigit(c) || c == '/';
                if (!W(t[i]) && i > 0 && W(t[i - 1])) i--;
                if (!W(t[i])) return "";
                int a = i, b = i;
                while (a > 0 && W(t[a - 1])) a--;
                while (b + 1 < t.Length && W(t[b + 1])) b++;
                return t[a..(b + 1)].Trim('/').ToUpperInvariant();
            }
            catch (Exception) { return ""; }
        }

        private void LookupQrz(string call)
        {
            call = (call ?? "").Trim().ToUpperInvariant();
            if (call.Length == 0) return;
            var url = "https://www.qrz.com/db/" + Uri.EscapeDataString(call);
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Log($"QRZ.com: {ex.Message}"); }
        }

        /// <summary>Spiegazione passo per passo nel suggerimento della riga di stato.</summary>
        private string ConnectionHelp(bool connected)
        {
            if (_s.IsYaesu)
                return (_s.YaesuCatVia is 1 or 2) ? Lang.T($"1. Accendi la radio e controlla il cavo USB.\n2. Nelle impostazioni di OmniRig, Rig{_s.YaesuCatVia}: tipo di radio FTDX10, la porta COM «Enhanced» della radio e la stessa velocità del menu CAT RATE.\n3. Nessun altro programma deve tenere aperta quella porta: gli altri programmi passino da OmniRig.\n4. {HfSunSdr.Brand.Name} riprova da solo ogni pochi secondi.", $"1. Switch the radio on and check the USB cable.\n2. In the OmniRig settings, Rig{_s.YaesuCatVia}: rig type FTDX10, the radio's \"Enhanced\" COM port and the same speed as the CAT RATE menu.\n3. No other program may hold that port: let the other programs go through OmniRig.\n4. {HfSunSdr.Brand.Name} retries by itself every few seconds.", $"1. Enciende la radio y revisa el cable USB.\n2. En los ajustes de OmniRig, Rig{_s.YaesuCatVia}: tipo de radio FTDX10, el puerto COM «Enhanced» de la radio y la misma velocidad del menú CAT RATE.\n3. Ningún otro programa debe tener abierto ese puerto: que los demás pasen por OmniRig.\n4. {HfSunSdr.Brand.Name} reintenta solo cada pocos segundos.", $"1. Allumez la radio et vérifiez le câble USB.\n2. Dans les réglages d'OmniRig, Rig{_s.YaesuCatVia} : type de radio FTDX10, le port COM « Enhanced » de la radio et la même vitesse que le menu CAT RATE.\n3. Aucun autre programme ne doit occuper ce port : les autres doivent passer par OmniRig.\n4. {HfSunSdr.Brand.Name} réessaie tout seul toutes les quelques secondes.", $"1. Включите трансивер и проверьте USB-кабель.\n2. В настройках OmniRig, Rig{_s.YaesuCatVia}: тип FTDX10, COM-порт «Enhanced» трансивера и та же скорость, что в меню CAT RATE.\n3. Этот порт не должна занимать другая программа: остальные программы должны работать через OmniRig.\n4. {HfSunSdr.Brand.Name} сам повторяет попытку каждые несколько секунд.", $"1. Funkgerät einschalten und USB-Kabel prüfen.\n2. In den OmniRig-Einstellungen, Rig{_s.YaesuCatVia}: Gerätetyp FTDX10, der „Enhanced\"-COM-Port des Funkgeräts und dieselbe Geschwindigkeit wie im Menü CAT RATE.\n3. Kein anderes Programm darf diesen Port belegen: die anderen sollen über OmniRig gehen.\n4. {HfSunSdr.Brand.Name} versucht es alle paar Sekunden von selbst erneut.")
                    : Lang.T($"1. Accendi la radio e controlla il cavo USB.\n2. In ⚙ › Radio la porta CAT deve essere la «Enhanced COM Port» della radio (adesso {_s.YaesuCatPort}) e la velocità la stessa del menu CAT RATE (adesso {_s.YaesuBaud}).\n3. La porta può essere aperta da un solo programma: chiudi gli altri, oppure usate tutti OmniRig.\n4. {HfSunSdr.Brand.Name} riprova da solo ogni pochi secondi.", $"1. Switch the radio on and check the USB cable.\n2. In ⚙ › Radio the CAT port must be the radio's \"Enhanced COM Port\" (now {_s.YaesuCatPort}) and the speed the same as the CAT RATE menu (now {_s.YaesuBaud}).\n3. Only one program can open the port: close the others, or use OmniRig in all of them.\n4. {HfSunSdr.Brand.Name} retries by itself every few seconds.", $"1. Enciende la radio y revisa el cable USB.\n2. En ⚙ › Radio el puerto CAT debe ser el «Enhanced COM Port» de la radio (ahora {_s.YaesuCatPort}) y la velocidad la misma del menú CAT RATE (ahora {_s.YaesuBaud}).\n3. Solo un programa puede abrir el puerto: cierra los demás, o usa OmniRig en todos.\n4. {HfSunSdr.Brand.Name} reintenta solo cada pocos segundos.", $"1. Allumez la radio et vérifiez le câble USB.\n2. Dans ⚙ › Radio le port CAT doit être le « Enhanced COM Port » de la radio (actuellement {_s.YaesuCatPort}) et la vitesse celle du menu CAT RATE (actuellement {_s.YaesuBaud}).\n3. Un seul programme peut ouvrir le port : fermez les autres, ou utilisez OmniRig partout.\n4. {HfSunSdr.Brand.Name} réessaie tout seul toutes les quelques secondes.", $"1. Включите трансивер и проверьте USB-кабель.\n2. В ⚙ › Радио порт CAT должен быть «Enhanced COM Port» трансивера (сейчас {_s.YaesuCatPort}), а скорость — как в меню CAT RATE (сейчас {_s.YaesuBaud}).\n3. Порт может открыть только одна программа: закройте остальные или используйте везде OmniRig.\n4. {HfSunSdr.Brand.Name} сам повторяет попытку каждые несколько секунд.", $"1. Funkgerät einschalten und USB-Kabel prüfen.\n2. In ⚙ › Radio muss der CAT-Port der „Enhanced COM Port\" des Funkgeräts sein (jetzt {_s.YaesuCatPort}) und die Geschwindigkeit wie im Menü CAT RATE (jetzt {_s.YaesuBaud}).\n3. Nur ein Programm kann den Port öffnen: die anderen schließen oder überall OmniRig verwenden.\n4. {HfSunSdr.Brand.Name} versucht es alle paar Sekunden von selbst erneut.");
            if (_s.IsIcom)
                return Lang.T($"1. Accendi la radio e collega il cavo USB alla presa [USB 1] sul retro dell'IC-7610, o alla presa [USB B] sul retro del controller dell'IC-7760 (driver «USB Driver» di Icom installato).\n2. {HfSunSdr.Brand.Name} prova da solo le porte COM; se vuoi, sceglila in ⚙ › Connessione.\n3. Per skimmer e decodificatore collega anche il cavo USB 3.0 alla presa [USB 2] dell'IC-7610, o alla presa [USB] del deck RF dell'IC-7760, e installa il «USB I/Q Package» di Icom per la tua radio. Chiudi HDSDR se è aperto.\n4. Per le macro CW metti il break-in (BK-IN) su SEMI o FULL.", $"1. Switch on the radio and connect the USB cable to the [USB 1] socket on the back of the IC-7610, or to the [USB B] socket on the back of the IC-7760 controller (Icom \"USB Driver\" installed).\n2. {HfSunSdr.Brand.Name} tries the COM ports by itself; if you like, choose it in ⚙ › Connection.\n3. For the skimmer and the decoder also connect the USB 3.0 cable to the [USB 2] socket of the IC-7610, or to the [USB] socket of the IC-7760 RF deck, and install the Icom \"USB I/Q Package\" for your radio. Close HDSDR if it is open.\n4. For CW macros set break-in (BK-IN) to SEMI or FULL.", $"1. Enciende la radio y conecta el cable USB a la toma [USB 1] de la parte trasera del IC-7610, o a la toma [USB B] de la parte trasera del controlador del IC-7760 (controlador «USB Driver» de Icom instalado).\n2. {HfSunSdr.Brand.Name} prueba los puertos COM por sí solo; si quieres, elígelo en ⚙ › Conexión.\n3. Para el skimmer y el decodificador conecta también el cable USB 3.0 a la toma [USB 2] del IC-7610, o a la toma [USB] del módulo RF del IC-7760, e instala el «USB I/Q Package» de Icom para tu radio. Cierra HDSDR si está abierto.\n4. Para las macros CW pon el break-in (BK-IN) en SEMI o FULL.", $"1. Allumez la radio et branchez le câble USB sur la prise [USB 1] à l'arrière de l'IC-7610, ou sur la prise [USB B] à l'arrière du contrôleur de l'IC-7760 (pilote Icom «USB Driver» installé).\n2. {HfSunSdr.Brand.Name} essaie les ports COM tout seul ; si vous voulez, choisissez-le dans ⚙ › Connexion.\n3. Pour le skimmer et le décodeur branchez aussi le câble USB 3.0 sur la prise [USB 2] de l'IC-7610, ou sur la prise [USB] du module RF de l'IC-7760, et installez le «USB I/Q Package» d'Icom pour votre radio. Fermez HDSDR s'il est ouvert.\n4. Pour les macros CW mettez le break-in (BK-IN) sur SEMI ou FULL.", $"1. Включите трансивер и подключите USB-кабель к разъёму [USB 1] на задней панели IC-7610 или к разъёму [USB B] на задней панели контроллера IC-7760 (драйвер Icom «USB Driver» установлен).\n2. {HfSunSdr.Brand.Name} сам перебирает COM-порты; при желании выберите порт в ⚙ › Подключение.\n3. Для скиммера и декодера подключите также кабель USB 3.0 к разъёму [USB 2] IC-7610 или к разъёму [USB] RF-блока IC-7760 и установите «USB I/Q Package» от Icom для вашего трансивера. Закройте HDSDR, если он открыт.\n4. Для CW-макросов установите break-in (BK-IN) в SEMI или FULL.", $"1. Funkgerät einschalten und das USB-Kabel an die Buchse [USB 1] auf der Rückseite des IC-7610 oder an die Buchse [USB B] auf der Rückseite des IC-7760-Controllers anschließen (Icom-Treiber «USB Driver» installiert).\n2. {HfSunSdr.Brand.Name} probiert die COM-Ports selbst; wenn du willst, wähle ihn in ⚙ › Verbindung.\n3. Für Skimmer und Decoder auch das USB-3.0-Kabel an die Buchse [USB 2] des IC-7610 oder an die Buchse [USB] des HF-Teils des IC-7760 anschließen und das Icom «USB I/Q Package» für dein Funkgerät installieren. HDSDR schließen, falls offen.\n4. Für CW-Makros Break-in (BK-IN) auf SEMI oder FULL stellen.");
            if (_s.IsFlex)
                return connected
                    ? Lang.T($"{HfSunSdr.Brand.Name} è collegato alla radio ma aspetta una postazione SmartSDR o Maestro a cui agganciarsi.\n1. Apri SmartSDR (o accendi Maestro) e collegalo alla radio.\n2. Controlla che ci sia una slice in CW.\n3. Se audio o skimmer non arrivano: su Windows aggiungi {HfSunSdr.Brand.Name} alle app consentite dal firewall, sia per le reti private sia per quelle pubbliche.", $"{HfSunSdr.Brand.Name} is connected to the radio but is waiting for a SmartSDR or Maestro station to bind to.\n1. Open SmartSDR (or switch on Maestro) and connect it to the radio.\n2. Check there is a slice in CW.\n3. If audio or the skimmer do not arrive: on Windows add {HfSunSdr.Brand.Name} to the apps allowed through the firewall, for both private and public networks.", $"{HfSunSdr.Brand.Name} está conectado a la radio pero espera una estación SmartSDR o Maestro a la que enlazarse.\n1. Abre SmartSDR (o enciende Maestro) y conéctalo a la radio.\n2. Comprueba que hay una slice en CW.\n3. Si no llegan el audio o el skimmer: en Windows añade {HfSunSdr.Brand.Name} a las aplicaciones permitidas en el cortafuegos, para redes privadas y públicas.", $"{HfSunSdr.Brand.Name} est connecté à la radio mais attend une station SmartSDR ou Maestro à laquelle se lier.\n1. Ouvrez SmartSDR (ou allumez Maestro) et connectez-le à la radio.\n2. Vérifiez qu'il y a une slice en CW.\n3. Si l'audio ou le skimmer n'arrivent pas : sous Windows ajoutez {HfSunSdr.Brand.Name} aux applications autorisées par le pare-feu, pour les réseaux privés et publics.", $"{HfSunSdr.Brand.Name} подключён к трансиверу, но ждёт станцию SmartSDR или Maestro для привязки.\n1. Откройте SmartSDR (или включите Maestro) и подключите его к трансиверу.\n2. Проверьте, что есть slice в CW.\n3. Если нет звука или скиммера: в Windows добавьте {HfSunSdr.Brand.Name} в разрешённые приложения брандмауэра для частных и общественных сетей.", $"{HfSunSdr.Brand.Name} ist mit dem Funkgerät verbunden, wartet aber auf eine SmartSDR- oder Maestro-Station zum Binden.\n1. SmartSDR öffnen (oder Maestro einschalten) und mit dem Funkgerät verbinden.\n2. Prüfen, dass es einen Slice in CW gibt.\n3. Wenn Audio oder Skimmer nicht ankommen: unter Windows {HfSunSdr.Brand.Name} zu den in der Firewall zugelassenen Apps hinzufügen, für private und öffentliche Netzwerke.")
                    : Lang.T($"1. Controlla che il FlexRadio sia acceso e collegato alla stessa rete del PC.\n2. In ⚙ › Radio lascia vuoto l'indirizzo per cercarlo da solo, oppure scrivi l'IP che vedi in SmartSDR.\n3. Su Windows aggiungi {HfSunSdr.Brand.Name} alle app consentite dal firewall (reti private e pubbliche).\n4. Poi premi Collega.", $"1. Check the FlexRadio is on and on the same network as the PC.\n2. In ⚙ › Radio leave the address empty to find it automatically, or type the IP shown in SmartSDR.\n3. On Windows add {HfSunSdr.Brand.Name} to the apps allowed through the firewall (private and public networks).\n4. Then press Connect.", $"1. Comprueba que la FlexRadio está encendida y en la misma red que el PC.\n2. En ⚙ › Radio deja la dirección vacía para encontrarla automáticamente, o escribe la IP que muestra SmartSDR.\n3. En Windows añade {HfSunSdr.Brand.Name} a las aplicaciones permitidas en el cortafuegos (redes privadas y públicas).\n4. Después pulsa Conectar.", $"1. Vérifiez que la FlexRadio est allumée et sur le même réseau que le PC.\n2. Dans ⚙ › Radio laissez l'adresse vide pour la trouver automatiquement, ou tapez l'IP affichée dans SmartSDR.\n3. Sous Windows ajoutez {HfSunSdr.Brand.Name} aux applications autorisées par le pare-feu (réseaux privés et publics).\n4. Puis appuyez sur Connecter.", $"1. Проверьте, что FlexRadio включён и в той же сети, что и ПК.\n2. В ⚙ › Трансивер оставьте адрес пустым для автопоиска или введите IP, показанный в SmartSDR.\n3. В Windows добавьте {HfSunSdr.Brand.Name} в разрешённые приложения брандмауэра (частные и общественные сети).\n4. Затем нажмите Подключить.", $"1. Prüfen, dass das FlexRadio eingeschaltet und im selben Netzwerk wie der PC ist.\n2. In ⚙ › Funkgerät die Adresse leer lassen, damit es automatisch gefunden wird, oder die in SmartSDR angezeigte IP eintippen.\n3. Unter Windows {HfSunSdr.Brand.Name} zu den in der Firewall zugelassenen Apps hinzufügen (private und öffentliche Netzwerke).\n4. Dann Verbinden drücken.");
            return connected
                ? Lang.T("Il TCI risponde ma la radio non è partita.\n1. In ExpertSDR3 premi il tasto Start (in alto a sinistra) per accendere la radio.\n2. Aspetta che compaia la cascata: CWKey si aggancia da solo.", "TCI answers but the radio has not started.\n1. In ExpertSDR3 press the Start button (top left) to switch the radio on.\n2. Wait for the waterfall to appear: CWKey connects by itself.", "TCI responde pero la radio no ha arrancado.\n1. En ExpertSDR3 pulsa el botón Start (arriba a la izquierda) para encender la radio.\n2. Espera a que aparezca la cascada: CWKey se conecta por sí solo.", "TCI répond mais la radio n'a pas démarré.\n1. Dans ExpertSDR3 appuyez sur le bouton Start (en haut à gauche) pour allumer la radio.\n2. Attendez que la cascade apparaisse : CWKey se connecte tout seul.", "TCI отвечает, но трансивер не запущен.\n1. В ExpertSDR3 нажмите кнопку Start (вверху слева), чтобы включить трансивер.\n2. Дождитесь появления водопада: CWKey подключится сам.", "TCI antwortet, aber das Funkgerät ist nicht gestartet.\n1. In ExpertSDR3 die Taste Start (oben links) drücken, um das Funkgerät einzuschalten.\n2. Warten, bis der Wasserfall erscheint: CWKey verbindet sich selbst.")
                : Lang.T($"1. Apri ExpertSDR3.\n2. In ExpertSDR3 vai in Opzioni › TCI e metti la spunta su «Enable».\n3. La porta lì deve essere la stessa di ⚙ › Radio in {HfSunSdr.Brand.Name} (adesso {_s.TciPort}); l'indirizzo è 127.0.0.1 se ExpertSDR3 è su questo PC.\n4. Poi premi Collega.", $"1. Open ExpertSDR3.\n2. In ExpertSDR3 go to Options › TCI and tick \"Enable\".\n3. The port there must be the same as in ⚙ › Radio in {HfSunSdr.Brand.Name} (now {_s.TciPort}); the address is 127.0.0.1 if ExpertSDR3 is on this PC.\n4. Then press Connect.", $"1. Abre ExpertSDR3.\n2. En ExpertSDR3 ve a Opciones › TCI y marca «Enable».\n3. El puerto allí debe ser el mismo que en ⚙ › Radio de {HfSunSdr.Brand.Name} (ahora {_s.TciPort}); la dirección es 127.0.0.1 si ExpertSDR3 está en este PC.\n4. Después pulsa Conectar.", $"1. Ouvrez ExpertSDR3.\n2. Dans ExpertSDR3 allez dans Options › TCI et cochez «Enable».\n3. Le port doit être le même que dans ⚙ › Radio de {HfSunSdr.Brand.Name} (actuellement {_s.TciPort}) ; l'adresse est 127.0.0.1 si ExpertSDR3 est sur ce PC.\n4. Puis appuyez sur Connecter.", $"1. Откройте ExpertSDR3.\n2. В ExpertSDR3 откройте Options › TCI и отметьте «Enable».\n3. Порт там должен совпадать с портом в ⚙ › Трансивер в {HfSunSdr.Brand.Name} (сейчас {_s.TciPort}); адрес 127.0.0.1, если ExpertSDR3 на этом ПК.\n4. Затем нажмите Подключить.", $"1. ExpertSDR3 öffnen.\n2. In ExpertSDR3 unter Options › TCI «Enable» anhaken.\n3. Der Port dort muss derselbe sein wie in ⚙ › Funkgerät in {HfSunSdr.Brand.Name} (jetzt {_s.TciPort}); die Adresse ist 127.0.0.1, wenn ExpertSDR3 auf diesem PC läuft.\n4. Dann Verbinden drücken.");
        }

        /// <summary>Banda su cui si sta ascoltando (dal VFO A).</summary>
        private string CurrentBand() => HfSunSdr.Logging.Adif.Band(_engine.Tci?.FreqA ?? 0);

        /// <summary>Colore di un nominativo secondo il log: nuovo, collegato su un'altra banda, doppio; null con i colori spenti.</summary>
        private IBrush? WorkedBrush(string call)
        {
            if (!_s.WorkedColorsOn || string.IsNullOrEmpty(call)) return null;
            return _worked.Status(call, CurrentBand()) switch
            {
                HfSunSdr.Logging.WorkedStatus.Dupe => _dupeBrush,
                HfSunSdr.Logging.WorkedStatus.OtherBand => _bandBrush,
                _ => _newBrush,
            };
        }

        /// <summary>Accanto alla casella del nominativo: doppio / altra banda e i nominativi noti che contengono quello scritto.</summary>
        private void UpdateCallHint()
        {
            string c = (_call.Text ?? "").Trim().ToUpperInvariant();
            if (c.Length == 0) { _callHint.Text = ""; _call.ClearValue(TextBox.ForegroundProperty); return; }
            var st = _worked.Status(c, CurrentBand());
            string label = st switch
            {
                HfSunSdr.Logging.WorkedStatus.Dupe => Lang.T("DOPPIO", "DUPE", "DUPLICADO", "DOUBLON", "ПОВТОР", "DUPE"),
                HfSunSdr.Logging.WorkedStatus.OtherBand => Lang.T("altra banda", "other band", "otra banda", "autre bande", "другой диапазон", "anderes Band"),
                _ => "",
            };
            if (_s.WorkedColorsOn && st != HfSunSdr.Logging.WorkedStatus.New) _call.Foreground = st == HfSunSdr.Logging.WorkedStatus.Dupe ? _dupeBrush : _bandBrush;
            else _call.ClearValue(TextBox.ForegroundProperty);
            var db = _engine.Calls;
            var part = db != null && (_s.ContestMode || c.Length >= 3) ? db.Partial(c, 3) : new List<string>();
            part.Remove(c);
            _callHint.Text = string.Join("  ", new[] { label }.Concat(part).Where(x => x.Length > 0));
            _callHint.Foreground = st == HfSunSdr.Logging.WorkedStatus.Dupe ? Brushes.OrangeRed : Brushes.Gray;
        }

        /// <summary>Tasto Pile Up: acceso (da solo o a mano) e colore arancione quando l'ha riconosciuto lo skimmer.</summary>
        /// <summary>Hunt DX: grigio senza nominativo, giallo con il nominativo, lampeggia da quando lo skimmer lo decodifica.</summary>
        private void UpdateHuntLook()
        {
            if (_dx.Length == 0) { _hunt.ClearValue(Button.BackgroundProperty); _hunt.ClearValue(Button.ForegroundProperty); _hunt.Content = "DX Alert"; return; }
            _hunt.Content = "DX Alert " + _dx;
            _hunt.Foreground = Brushes.Black;
            _hunt.Background = DxHeard && _huntBlink ? HuntYellowDim : HuntYellow;
        }

        private void UpdatePileLook()
        {
            _pileBtn.IsChecked = PileActive;
            // il tasto resta «Pile Up»: acceso o spento lo dice solo il colore, come gli altri tasti
            _pileBtn.Content = "Pile Up";
        }

        /// <summary>Tasto Contest: colore e casella del nominativo.</summary>
        private void UpdateContestLook()
        {
            bool on = _s.ContestMode;
            _contest.IsChecked = on;
            _contest.Foreground = on ? Brushes.Gold : Brushes.LightGray;
            _contest.Content = "Contest";
            _call.Watermark = Lang.T("Nominativo", "Callsign", "Indicativo", "Indicatif", "Позывной", "Rufzeichen");
            UpdateCallHint();
        }

        /// <summary>
        /// Invio nella casella del nominativo in modo contest (come l'ESM di N1MM): vuota → CQ (F1); con un nominativo →
        /// scambio (Maiusc + F2); di nuovo → TU (Maiusc + F3), il QSO si registra e il progressivo sale.
        /// </summary>
        private async void ContestEnter()
        {
            string c = (_call.Text ?? "").Trim();
            if (c.Length == 0) { _contestStep = 0; SendMacro(0); return; }
            // macro del contest: F2 scambio, F3 TU
            if (_contestStep == 0) { SendMacro(1); _contestStep = 1; return; }
            SendMacro(2);
            await LogQsoAsync(true);
            UpdateContestLook();
        }

        /// <summary>Riga dei 599 sotto la striscia: ultimi due, spaziatura, direzione e schema riconosciuto.</summary>
        private void Update599Info()
        {
            // l'analisi dei 599 si vede con il tasto Pile Up acceso (da solo o a mano)
            var pi = PileAuto ? _pileInfo : null;
            bool show = PileActive && AppSettings.InSunKey(_s.Where599);
            _info599.IsVisible = show;
            _strip.NextHz = 0;
            if (!show) return;
            var inl = new Avalonia.Controls.Documents.InlineCollection();
            void Add(string t, IBrush b, bool bold = false) => inl.Add(new Avalonia.Controls.Documents.Run(t) { Foreground = b, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal });
            // una riga sola, poche cose: chi, dove, da che parte ascolta, chi è passato, ultimo 599, prossimo
            char dec = Lang.T(",", ".", ".", ",", ",", ",")[0];
            if (pi != null)
            {
                Add("PILE UP  ", Brushes.Orange, true);
                Add($"{(pi.DxCall.Length > 0 ? pi.DxCall + " " : "DX ")}{Qrg(pi.DxHz)}  ", Brushes.Gold, true);
                Add(pi.Up ? Lang.T("↑ SU", "↑ UP", "↑ ARRIBA", "↑ MONTE", "↑ ВВЕРХ", "↑ AUFWÄRTS") : Lang.T("↓ GIÙ", "↓ DOWN", "↓ ABAJO", "↓ DESCEND", "↓ ВНИЗ", "↓ ABWÄRTS"), Brushes.LightGreen, true);
                if (_reports.Count > 0) Add("   ·   ", Brushes.Gray);
            }
            else
            {
                Add("PILE UP  ", Brushes.Orange, true);
                if (DxHeard) Add($"{_dx} {Qrg(_dxHz)}   ·   ", Brushes.Gold, true);
                else if (_dx.Length > 0) Add(_dx + Lang.T(" non ancora sentito   ·   ", " not heard yet   ·   ", " aún no oído   ·   ", " pas encore entendu   ·   ", " ещё не слышно   ·   ", " noch nicht gehört   ·   "), Brushes.Gold, true);
            }
            if (_reports.Count == 0)
                Add(Lang.T("in ascolto: ancora nessun 599 decodificato", "listening: no 599 decoded yet", "escuchando: aún ningún 599 decodificado", "écoute : aucun 599 décodé pour l'instant", "слушаю: ещё ни одного 599", "höre: noch kein 599 dekodiert"), Brushes.LightGray);
            if (_reports.Count > 0)
            {
                if (_reports.Count > 1)
                {
                    Add(Lang.T("penultimo ", "previous ", "penúltimo ", "avant-dernier ", "предпоследний ", "vorletztes "), Brushes.Gray);
                    Add(Qrg(_reports[1].hz), BandStrip.PrevBrush, true);
                    Add("   ·   ", Brushes.Gray);
                }
                Add(Lang.T("ultimo ", "last ", "último ", "dernier ", "последний ", "letztes "), Brushes.Gray);
                Add(Qrg(_reports[0].hz), BandStrip.LastBrush, true);
                if (_reports.Count > 1)
                {
                    long d = _reports[0].hz - _reports[1].hz;
                    string delta = (Math.Abs(d) / 1000.0).ToString("0.00", CultureInfo.InvariantCulture).Replace('.', dec);
                    if (Math.Abs(d) < HfSunSdr.Spots.Pileup599.SameHz) Add(Lang.T("   ·   = fermo", "   ·   = same", "   ·   = igual", "   ·   = identique", "   ·   = на месте", "   ·   = gleich"), Brushes.LightGray, true);
                    else
                    {
                        Add("   ·   " + (d > 0 ? Lang.T("↑ SU", "↑ UP", "↑ ARRIBA", "↑ MONTE", "↑ ВВЕРХ", "↑ AUFWÄRTS") : Lang.T("↓ GIÙ", "↓ DOWN", "↓ ABAJO", "↓ DESCEND", "↓ ВНИЗ", "↓ ABWÄRTS")), d > 0 ? Brushes.LightGreen : Brushes.Orange, true);
                        Add($" {(d > 0 ? "+" : "−")}{delta} kHz", Brushes.White, true);
                    }
                }
                var (pat, _, next) = _pile.Analyze();
                if (pat == HfSunSdr.Spots.PileupPattern.Fixed) Add(Lang.T("   ·   sempre lì", "   ·   same spot", "   ·   mismo punto", "   ·   même point", "   ·   то же место", "   ·   gleiche Stelle"), Brushes.LightGray);
                else if (next > 0)
                {
                    Add(Lang.T("   ·   prossimo ≈ ", "   ·   next ≈ ", "   ·   próximo ≈ ", "   ·   suivant ≈ ", "   ·   следующий ≈ ", "   ·   nächste ≈ "), BandStrip.NextBrush);
                    Add(Qrg(next), BandStrip.NextBrush, true);
                    _strip.NextHz = next;
                }
            }
            _info599.Inlines = inl;
        }

        private async System.Threading.Tasks.Task ShowFirstRunAsync()
        {
            var oldRadio = (_s.Radio, _s.TciHost, _s.TciPort, _s.FlexHost, _s.IcomPort);
            var fw = new FirstRunWindow(_s) { Topmost = Topmost };
            fw.Opened += (_, _) => fw.Activate();   // in primo piano e attiva, anche con 📌 acceso
            await fw.ShowDialog(this);
            _s.Save();
            RefreshMacros();
            _macroPanel.Reload();
            if (oldRadio != (_s.Radio, _s.TciHost, _s.TciPort, _s.FlexHost, _s.IcomPort)) { _engine.Connect(); UpdateLink(); }
            _engine.StartCat();
        }

        /// <summary>La stazione chiama CQ (o TEST, nei contest) negli ultimi caratteri decodificati.</summary>
        private static bool IsCq(string text)
        {
            string t = text.Length > 40 ? text[^40..] : text;
            return t.Contains("CQ", StringComparison.Ordinal) || t.Contains("TEST", StringComparison.Ordinal);
        }

        /// <summary>La stazione dà un rapporto RST (599, 5NN, 579, 57N, 449…) negli ultimi caratteri decodificati.</summary>
        private static bool Is599Text(string text)
        {
            string t = text.Length > 40 ? text[^40..] : text;
            return HfSunSdr.Morse.Rst.HasReport(t);
        }

        /// <summary>Radio sulla stazione: verde fino a 15 Hz di scarto, giallo fino a 50 Hz, altrimenti il colore solito.</summary>
        private IBrush OnStationBrush(long hz)
        {
            var t = _engine.Tci;
            if (t == null || !t.Ready || t.FreqA <= 0 || hz <= 0) return Brushes.LightSkyBlue;
            long d = Math.Abs(hz - t.FreqA);
            return d <= OnStationHz ? Brushes.LimeGreen : d <= NearStationHz ? Brushes.Yellow : Brushes.LightSkyBlue;
        }
        private const int OnStationHz = 15, NearStationHz = 50;

        private static string Qrg(long hz) => hz <= 0 ? "—" : (hz / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
    }
}
