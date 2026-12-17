// HF-Sun-SDR — decodificatore e keyer CW per SunSDR2 DX via TCI
// Copyright (C) 2026 IZ0JNY
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace HfSunSdr.App
{
    /// <summary>
    /// Striscia della banda dello skimmer: spettro del flusso IQ, stazioni trovate e le frecce dei rapporti 599
    /// (rossa = l'ultimo, arancione = il penultimo), che nei pile-up in split mostrano dove ascolta il DX.
    /// Rotella: zoom attorno al mouse. Clic sinistro: VFO A (ascolto). Clic destro: VFO B (trasmissione in split).
    /// </summary>
    public sealed class BandStrip : Control
    {
        private float[]? _row;
        private long _center;
        private int _rate;
        private double _spanHz = 0, _viewCenter;   // 0 = tutta la banda

        public long VfoA { get; set; }
        public long VfoB { get; set; }
        public bool Split { get; set; }
        /// <summary>Si ascolta il VFO B (FTDX10 con VFO B in primo piano): le etichette si scambiano.</summary>
        public bool RxOnB { get; set; }
        public List<(long hz, string call)> Stations { get; } = new();
        /// <summary>Frequenze delle stazioni in pausa (tacca grigia).</summary>
        public HashSet<long> Paused { get; } = new();
        /// <summary>Spot del DX cluster (scritti in azzurro, sotto i segnali decodificati).</summary>
        public List<(long hz, string call)> ClusterSpots { get; } = new();
        /// <summary>Ultimi rapporti 599: [0] l'ultimo, [1] il penultimo.</summary>
        public List<(long hz, string call, DateTime utc)> Reports { get; } = new();
        /// <summary>Dove probabilmente il DX ascolterà dopo (schema dei 599); 0 = nessuna previsione.</summary>
        public long NextHz { get; set; }
        /// <summary>Colore di un nominativo secondo il proprio log; null = colore di sempre.</summary>
        public Func<string, IBrush?>? CallColor { get; set; }
        private static readonly IBrush BgBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(150, 4, 10, 28), 0), new GradientStop(Color.FromArgb(150, 8, 22, 48), 1) },
        };
        private static readonly IBrush FillBrush = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(170, 70, 200, 255), 0), new GradientStop(Color.FromArgb(25, 40, 110, 200), 1) },
        };
        private static readonly IPen GlowPen = new Pen(new SolidColorBrush(Color.FromArgb(60, 120, 220, 255)), 3, lineJoin: PenLineJoin.Round);
        private static readonly IPen LinePen = new Pen(new SolidColorBrush(Color.FromArgb(235, 170, 235, 255)), 1, lineJoin: PenLineJoin.Round);
        private static readonly IBrush PausedBrush = new SolidColorBrush(Color.FromArgb(150, 150, 150, 150));
        private static readonly IPen GridPen = new Pen(new SolidColorBrush(Color.FromArgb(28, 160, 200, 255)), 1);
        public static readonly IBrush NextBrush = new SolidColorBrush(Color.FromRgb(0, 229, 255));
        public event Action<long>? LeftClicked;
        /// <summary>Il mouse è sopra la tacca di una stazione (la sua frequenza) o non più (null).</summary>
        public event Action<long?>? StationHover;
        private long? _hoverHz;
        public event Action<long>? RightClicked;
        /// <summary>Striscia trascinata (solo se <see cref="DragMovesCenter"/>): di quanti Hz spostare il centro.</summary>
        public event Action<long>? CenterDragged;
        /// <summary>Acceso: con il tasto sinistro si trascina la striscia (manina) invece di cliccare.</summary>
        public bool DragMovesCenter
        {
            get => _dragOn;
            set { if (_dragOn == value) return; _dragOn = value; Cursor = new Cursor(value ? StandardCursorType.Hand : StandardCursorType.Cross); }
        }
        private bool _dragOn;
        private double? _dragX;          // dove è iniziato il trascinamento
        private bool _dragging;
        private double _dragOffset;      // Hz: spostamento mostrato finché arriva il nuovo centro
        private DateTime _dragAt;

        public static readonly IBrush LastBrush = new SolidColorBrush(Color.FromRgb(255, 64, 64));
        public static readonly IBrush PrevBrush = new SolidColorBrush(Color.FromRgb(255, 170, 40));

        public BandStrip()
        {
            ClipToBounds = true;
            Cursor = new Cursor(StandardCursorType.Cross);
            _scroll = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
            _scroll.Tick += (_, _) => ScrollTick();
        }

        // ---- scorrimento quando la striscia è ingrandita: mouse sui bordi, o una stazione dell'elenco fuori vista
        private const double EdgePx = 28;
        private readonly Avalonia.Threading.DispatcherTimer _scroll;
        private int _edgeDir;            // -1 bordo sinistro, +1 destro, 0 nessuno
        private long _revealHz;          // stazione da portare in vista (0 = nessuna)
        private Cursor? _edgeCursor;
        /// <summary>La parte di banda visibile è cambiata (zoom o scorrimento).</summary>
        public event Action? ViewChanged;

        private bool Zoomed => _spanHz > 0 && _rate > 0;

        /// <summary>Porta in vista questa frequenza, scorrendo piano (0 = smetti).</summary>
        public void Reveal(long hz)
        {
            if (hz == 0 && !double.IsNaN(_revealFrac)) return;   // il mouse che lascia una riga non ferma lo scorrimento verso il DX Alert
            _revealHz = hz;
            _revealFrac = double.NaN;
            UpdateScroll();
        }

        /// <summary>
        /// Porta questa frequenza a <paramref name="fraction"/> della larghezza dal bordo sinistro (0,25 = un quarto),
        /// scorrendo piano; per il DX Alert.
        /// </summary>
        public void RevealAt(long hz, double fraction)
        {
            _revealHz = hz;
            _revealFrac = Math.Clamp(fraction, 0.05, 0.95);
            UpdateScroll();
        }

        private double _revealFrac = double.NaN;   // NaN = basta che sia in vista

        private void UpdateScroll()
        {
            bool need = Zoomed && (_edgeDir != 0 || _revealHz > 0);
            if (need && !_scroll.IsEnabled) _scroll.Start();
            else if (!need && _scroll.IsEnabled) _scroll.Stop();
        }

        private void SetEdge(int dir)
        {
            if (dir == _edgeDir) return;
            _edgeDir = dir;
            Cursor = dir < 0 ? new Cursor(StandardCursorType.LeftSide) : dir > 0 ? new Cursor(StandardCursorType.RightSide)
                   : new Cursor(_dragOn ? StandardCursorType.Hand : StandardCursorType.Cross);
            UpdateScroll();
        }

        private void ScrollTick()
        {
            if (!Zoomed || Bounds.Width <= 0) { _scroll.Stop(); return; }
            double span = Span, step = span * 0.025;   // circa 80 % della vista al secondo
            int dir = _edgeDir;
            if (dir == 0 && _revealHz > 0 && !double.IsNaN(_revealFrac))
            {
                // verso il punto chiesto: veloce se lontano, piano vicino, ferma a meno di 2 pixel
                double want = _revealHz - (_revealFrac - 0.5) * span;
                double lo0 = _center - _rate * 0.48 + span / 2, hi0 = _center + _rate * 0.48 - span / 2;
                want = Math.Clamp(want, Math.Min(lo0, hi0), Math.Max(lo0, hi0));
                double away = want - _viewCenter;
                if (Math.Abs(away) <= 2 * span / Bounds.Width) { _revealHz = 0; _revealFrac = double.NaN; _scroll.Stop(); return; }
                double mv = Math.Sign(away) * Math.Min(Math.Abs(away), Math.Clamp(Math.Abs(away) * 0.12, span * 0.003, step));
                _viewCenter += mv;
                InvalidateVisual();
                try { ViewChanged?.Invoke(); } catch { }
                return;
            }
            if (dir == 0 && _revealHz > 0)
            {
                double x = X(_revealHz), margin = Math.Min(60, Bounds.Width / 6);
                dir = x < margin ? -1 : x > Bounds.Width - margin ? 1 : 0;
                if (dir == 0) { _revealHz = 0; _scroll.Stop(); return; }
                // velocità adattiva: piena se la stazione è lontana, sempre più piano man mano che si avvicina
                double awayHz = (dir < 0 ? margin - x : x - (Bounds.Width - margin)) / Bounds.Width * span;
                step = Math.Clamp(awayHz * 0.12, span * 0.003, step);
            }
            if (dir == 0) { _scroll.Stop(); return; }
            double lo = _center - _rate * 0.48 + span / 2, hi = _center + _rate * 0.48 - span / 2;
            double v = Math.Clamp(_viewCenter + dir * step, Math.Min(lo, hi), Math.Max(lo, hi));
            if (Math.Abs(v - _viewCenter) < 0.5) { if (_edgeDir == 0) _revealHz = 0; _scroll.Stop(); return; }   // al limite della banda
            _viewCenter = v;
            InvalidateVisual();
            try { ViewChanged?.Invoke(); } catch { }
        }

        public void SetSpectrum(float[] row, long centerHz, int rate)
        {
            if (centerHz != _center || (DateTime.UtcNow - _dragAt).TotalSeconds > 3) { if (!_dragging) _dragOffset = 0; }
            // picchi trattenuti: salgono subito, scendono piano (circa 3 dB al secondo); si ripartono al cambio di centro
            if (_peak == null || _peak.Length != row.Length || centerHz != _center || rate != _rate) _peak = (float[])row.Clone();
            else
            {
                var now = DateTime.UtcNow;
                float fall = (float)Math.Clamp((now - _peakAt).TotalSeconds * PeakFallDbPerSecond, 0, 20);
                _peakAt = now;
                for (int k = 0; k < row.Length; k++) { float p = _peak[k] - fall; _peak[k] = row[k] > p ? row[k] : p; }
            }
            _row = row; _center = centerHz; _rate = rate;
            if (_viewCenter == 0) _viewCenter = centerHz;
        }

        private float[]? _peak;
        private DateTime _peakAt = DateTime.UtcNow;
        /// <summary>Quanto scende al secondo la linea dei picchi (dB).</summary>
        public const double PeakFallDbPerSecond = 3;
        /// <summary>Linea dei picchi trattenuti sopra lo spettro.</summary>
        public bool ShowPeaks { get; set; } = true;
        private static readonly Pen PeakPen = new(new SolidColorBrush(Color.FromArgb(150, 255, 210, 90)), 1);

        private double Span => _spanHz <= 0 || _rate == 0 ? Math.Max(1, _rate * 0.96) : Math.Min(_spanHz, _rate * 0.96);
        private double ViewCenter => (_spanHz <= 0 ? _center : _viewCenter) + _dragOffset;
        private double X(double hz) => (hz - (ViewCenter - Span / 2)) / Span * Bounds.Width;
        /// <summary>Posizione in pixel di una frequenza (NaN se la striscia non ha ancora uno spettro).</summary>
        public double XOf(long hz) => _rate == 0 || Bounds.Width <= 0 ? double.NaN : X(hz);
        private long Hz(double x) => (long)Math.Round(ViewCenter - Span / 2 + x / Bounds.Width * Span);

        public override void Render(DrawingContext ctx)
        {
            double w = Bounds.Width, h = Bounds.Height;
            if (w < 20 || h < 10) return;
            // fondo: sfumatura blu notte verso il basso (solo grafica, pennelli fissi: nessun costo in più)
            ctx.FillRectangle(BgBrush, new Rect(0, 0, w, h));
            // griglia leggera sulle tacche della scala
            {
                double gspan = Span;
                double gstep = gspan > 60000 ? 10000 : gspan > 25000 ? 5000 : gspan > 10000 ? 2000 : gspan > 4000 ? 1000 : 500;
                for (double f = Math.Ceiling((ViewCenter - gspan / 2) / gstep) * gstep; f < ViewCenter + gspan / 2; f += gstep)
                {
                    double gx = Math.Round(X(f)) + 0.5;
                    ctx.DrawLine(GridPen, new Point(gx, 0), new Point(gx, h - 16));
                }
            }
            var tf = new Typeface("Consolas, Menlo, DejaVu Sans Mono, monospace");
            if (_row != null && _rate > 0)
            {
                // spettro: massimo delle righe che cadono in ogni pixel, scala automatica sul rumore
                int n = _row.Length;
                var copy = (float[])_row.Clone();
                Array.Sort(copy);
                float floor = copy[n / 2], top = Math.Max(floor + 25, copy[n - 1]);
                var geo = new StreamGeometry();
                using (var g = geo.Open())
                {
                    g.BeginFigure(new Point(0, h), true);
                    for (int x = 0; x < (int)w; x++)
                    {
                        double f0 = Hz(x) - _center, f1 = Hz(x + 1) - _center;
                        int k0 = (int)((f0 / _rate + 0.5) * n), k1 = Math.Max(k0 + 1, (int)((f1 / _rate + 0.5) * n));
                        float v = float.MinValue;
                        for (int k = Math.Max(0, k0); k < Math.Min(n, k1); k++) v = Math.Max(v, _row[k]);
                        if (v == float.MinValue) v = floor;
                        double y = h - 4 - Math.Clamp((v - floor) / (top - floor), 0, 1) * (h - 18);
                        g.LineTo(new Point(x, y));
                    }
                    g.LineTo(new Point(w, h));
                    g.EndFigure(true);
                }
                // riempimento sfumato (più acceso in alto) e traccia con un leggero alone
                ctx.DrawGeometry(FillBrush, GlowPen, geo);
                ctx.DrawGeometry(null, LinePen, geo);
                // i picchi degli ultimi secondi: una linea sottile che scende piano (le stazioni a tratti restano visibili)
                if (ShowPeaks && _peak is { } pk && pk.Length == n)
                {
                    var pg = new StreamGeometry();
                    using (var g = pg.Open())
                    {
                        for (int x = 0; x < (int)w; x++)
                        {
                            double f0 = Hz(x) - _center, f1 = Hz(x + 1) - _center;
                            int k0 = (int)((f0 / _rate + 0.5) * n), k1 = Math.Max(k0 + 1, (int)((f1 / _rate + 0.5) * n));
                            float v = float.MinValue;
                            for (int k = Math.Max(0, k0); k < Math.Min(n, k1); k++) v = Math.Max(v, pk[k]);
                            if (v == float.MinValue) v = floor;
                            double y = h - 4 - Math.Clamp((v - floor) / (top - floor), 0, 1) * (h - 18);
                            if (x == 0) g.BeginFigure(new Point(x, y), false); else g.LineTo(new Point(x, y));
                        }
                        g.EndFigure(false);
                    }
                    ctx.DrawGeometry(null, PeakPen, pg);
                }
            }
            // stazioni
            var stPen = new Pen(new SolidColorBrush(Color.FromArgb(160, 140, 230, 255)), 1);
            foreach (var (hz, call) in Stations)
            {
                double x = X(hz);
                if (x < 0 || x > w) continue;
                var cb = call.Length > 0 ? CallColor?.Invoke(call) : null;
                if (Paused.Contains(hz)) cb = PausedBrush;
                ctx.DrawLine(cb != null ? new Pen(cb, 2) : stPen, new Point(x, h - (cb != null ? 9 : 6)), new Point(x, h));
            }
            // stazione sotto il mouse: tacca alta e chiara
            if (_hoverHz is long hh && X(hh) is double hx && hx >= 0 && hx <= w)
                ctx.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)), 2), new Point(hx, h - 22), new Point(hx, h));
            // VFO
            void Vfo(long hz, IBrush b, string label)
            {
                if (hz <= 0) return;
                double x = X(hz);
                if (x < 0 || x > w) return;
                ctx.DrawLine(new Pen(b, 1, new DashStyle(new double[] { 2, 2 }, 0)), new Point(x, 0), new Point(x, h));
                ctx.DrawText(new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9, b), new Point(x + 2, h - 12));
            }
            Vfo(VfoA, Brushes.LimeGreen, RxOnB ? "B" : "A");
            if (Split) Vfo(VfoB, Brushes.OrangeRed, RxOnB ? "A TX" : "B TX");
            // frecce dei 599
            for (int i = Math.Min(1, Reports.Count - 1); i >= 0; i--)
            {
                var (hz, call, utc) = Reports[i];
                double x = X(hz);
                if (x < -10 || x > w + 10) continue;
                var b = i == 0 ? LastBrush : PrevBrush;
                double age = (DateTime.UtcNow - utc).TotalSeconds;
                using (ctx.PushOpacity(Math.Clamp(1.2 - age / 180.0, 0.35, 1)))
                {
                    var arrow = new StreamGeometry();
                    using (var g = arrow.Open())
                    {
                        g.BeginFigure(new Point(x, 16), true);
                        g.LineTo(new Point(x - 6, 4));
                        g.LineTo(new Point(x + 6, 4));
                        g.EndFigure(true);
                    }
                    ctx.DrawGeometry(b, null, arrow);
                    ctx.DrawLine(new Pen(b, 1.5), new Point(x, 16), new Point(x, h));
                    string label = $"{(i == 0 ? "1" : "2")} {call}".Trim();
                    var ft = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 10, b);
                    ctx.DrawText(ft, new Point(Math.Min(x + 8, w - ft.Width), 3));
                }
            }
            // previsione: freccia vuota tratteggiata dove il DX ascolterà probabilmente dopo
            if (NextHz > 0 && Reports.Count > 0)
            {
                double x = X(NextHz);
                if (x >= -10 && x <= w + 10)
                {
                    var arrow = new StreamGeometry();
                    using (var g = arrow.Open())
                    {
                        g.BeginFigure(new Point(x, 16), true);
                        g.LineTo(new Point(x - 6, 4));
                        g.LineTo(new Point(x + 6, 4));
                        g.EndFigure(true);
                    }
                    ctx.DrawGeometry(null, new Pen(NextBrush, 1.5), arrow);
                    ctx.DrawLine(new Pen(NextBrush, 1.2, new DashStyle(new double[] { 3, 3 }, 0)), new Point(x, 16), new Point(x, h));
                    var ft = new FormattedText(Lang.T("dopo?", "next?", "¿siguiente?", "suivant ?", "дальше?", "nächster?"), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 10, NextBrush);
                    // sopra una freccia del 599 la scritta scende, così non si sovrappone
                    bool busy = Reports.Take(2).Any(r => Math.Abs(X(r.hz) - x) < 40);
                    ctx.DrawText(ft, new Point(Math.Min(x + 8, w - ft.Width), busy ? 20 : 3));
                }
            }
            // spot del cluster: rombo azzurro e nominativo
            if (ClusterSpots.Count > 0)
            {
                var cb = new SolidColorBrush(Color.FromRgb(90, 210, 255));
                double lastX = double.NegativeInfinity;
                foreach (var (hz, call) in ClusterSpots.OrderBy(c => c.hz))
                {
                    double x = X(hz);
                    if (x < 0 || x > w) continue;
                    ctx.DrawLine(new Pen(cb, 1), new Point(x, 14), new Point(x, 22));
                    if (x - lastX < 46) continue;
                    var ft = new FormattedText(call, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9, cb);
                    ctx.DrawText(ft, new Point(Math.Clamp(x - ft.Width / 2, 0, w - ft.Width), 22));
                    lastX = x;
                }
            }
            // scala
            var mut = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255));
            double span = Span;
            double step = span > 60000 ? 10000 : span > 25000 ? 5000 : span > 10000 ? 2000 : span > 4000 ? 1000 : 500;
            double first = Math.Ceiling((ViewCenter - span / 2) / step) * step;
            for (double f = first; f < ViewCenter + span / 2; f += step)
            {
                var ft = new FormattedText((f / 1000).ToString(step >= 1000 ? "0" : "0.0", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, tf, 9, mut);
                ctx.DrawText(ft, new Point(X(f) - ft.Width / 2, h - ft.Height - 6));
            }
        }

        protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
        {
            base.OnPointerWheelChanged(e);
            if (_rate == 0) return;
            long at = Hz(e.GetPosition(this).X);
            double full = _rate * 0.96;
            double span = Span * (e.Delta.Y > 0 ? 0.7 : 1 / 0.7);
            if (span >= full) { _spanHz = 0; _viewCenter = _center; }
            else
            {
                span = Math.Max(3000, span);
                // il punto sotto il mouse resta fermo
                double frac = e.GetPosition(this).X / Bounds.Width;
                _viewCenter = at - (frac - 0.5) * span;
                _spanHz = span;
            }
            e.Handled = true;
            InvalidateVisual();
            try { ViewChanged?.Invoke(); } catch { }
            UpdateScroll();
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (_rate == 0) return;
            var p = e.GetCurrentPoint(this);
            long hz = (long)Math.Round(Hz(p.Position.X) / 10.0) * 10;
            if (p.Properties.IsRightButtonPressed) RightClicked?.Invoke(hz);
            else if (_dragOn) { _dragX = p.Position.X; _dragging = false; e.Pointer.Capture(this); }
            else LeftClicked?.Invoke(hz);
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            SetHover(null);
            SetEdge(0);
        }

        private void SetHover(long? hz)
        {
            if (hz == _hoverHz) return;
            _hoverHz = hz;
            InvalidateVisual();
            try { StationHover?.Invoke(hz); } catch { }
        }

        /// <summary>La stazione più vicina al mouse, entro 6 pixel.</summary>
        private long? StationAt(double px)
        {
            long? best = null;
            double bd = 6.5;
            foreach (var (hz, _) in Stations)
            {
                double d = Math.Abs(X(hz) - px);
                if (d < bd) { bd = d; best = hz; }
            }
            return best;
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (_dragX == null && _rate != 0)
            {
                double px = e.GetPosition(this).X;
                SetHover(StationAt(px));
                SetEdge(!Zoomed ? 0 : px < EdgePx ? -1 : px > Bounds.Width - EdgePx ? 1 : 0);
            }
            if (_dragX is not double x0 || _rate == 0 || Bounds.Width <= 0) return;
            double dx = e.GetPosition(this).X - x0;
            if (!_dragging && Math.Abs(dx) < 4) return;
            _dragging = true;
            // trascinando verso destra si vedono frequenze più basse: il centro scende
            _dragOffset = -dx / Bounds.Width * Span;
            InvalidateVisual();
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_dragX is not double x0) return;
            _dragX = null;
            e.Pointer.Capture(null);
            if (!_dragging)
            {
                // clic senza trascinare: come sempre, ascolto su quella frequenza
                long hz = (long)Math.Round(Hz(e.GetPosition(this).X) / 10.0) * 10;
                LeftClicked?.Invoke(hz);
                return;
            }
            _dragging = false;
            _dragAt = DateTime.UtcNow;
            long delta = (long)Math.Round(_dragOffset / 100.0) * 100;
            if (delta != 0) CenterDragged?.Invoke(delta);
            else { _dragOffset = 0; InvalidateVisual(); }
        }
    }

    /// <summary>
    /// Riga sotto la striscia della banda: un triangolo verde sotto la stazione su cui c'è il mouse nell'elenco dello
    /// skimmer, alla stessa scala della striscia.
    /// </summary>
    public sealed class StripMarker : Control
    {
        private readonly BandStrip _strip;
        private static readonly IBrush Green = new SolidColorBrush(Color.FromRgb(60, 230, 90));
        public StripMarker(BandStrip strip) { _strip = strip; Height = 14; }

        private long _hz;
        /// <summary>Frequenza della stazione da indicare (0 = nessuna).</summary>
        public long MarkHz { get => _hz; set { if (_hz == value) return; _hz = value; InvalidateVisual(); } }

        public override void Render(DrawingContext ctx)
        {
            if (_hz <= 0) return;
            double x = _strip.XOf(_hz);
            if (double.IsNaN(x) || x < 0 || x > Bounds.Width) return;
            double h = Bounds.Height;
            var geo = new StreamGeometry();
            using (var g = geo.Open())
            {
                g.BeginFigure(new Point(x, 1), true);       // punta in su, verso la tacca della stazione
                g.LineTo(new Point(x + 7, h - 1));
                g.LineTo(new Point(x - 7, h - 1));
                g.EndFigure(true);
            }
            ctx.DrawGeometry(Green, null, geo);
        }
    }
}
