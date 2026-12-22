using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Voxa.Core;

namespace Voxa.Ui
{
    /// <summary>Isotipo de Voxa: barras de onda que dibujan una V y el punto de grabación.</summary>
    public sealed class LogoMark : FrameworkElement
    {
        public LogoMark(double size) { Width = Height = size; }

        public static void Paint(DrawingContext dc, double x, double y, double w)
        {
            var bg = new LinearGradientBrush(U.C("#1F232C"), U.C("#0E1014"), 90);
            dc.DrawRoundedRectangle(bg, new Pen(U.Br(U.Border_), Math.Max(1, w * 0.012)), new Rect(x + w * .01, y + w * .01, w * .98, w * .98), w * .26, w * .26);
            double[] hs = { .56, .42, .28, .14, .28, .42, .56 };
            double bw = w * .075, gap = w * .045, total = hs.Length * bw + (hs.Length - 1) * gap, x0 = x + (w - total) / 2, cy = y + w * .47;
            var g = U.Brand(x0, x0 + total);
            for (int i = 0; i < hs.Length; i++)
            {
                double hh = w * hs[i];
                dc.DrawRoundedRectangle(g, null, new Rect(x0 + i * (bw + gap), cy - hh / 2, bw, hh), bw / 2, bw / 2);
            }
            dc.DrawEllipse(U.Br(U.Teal), null, new Point(x + w / 2, y + w * .80), w * .065, w * .065);
        }

        protected override void OnRender(DrawingContext dc) => Paint(dc, 0, 0, ActualWidth);
    }

    /// <summary>Botón circular de grabar, con pulso animado mientras graba.</summary>
    public sealed class RecordButton : FrameworkElement
    {
        public event Action Click;
        string state = "idle";
        double phase;
        bool hover, animating;

        public RecordButton()
        {
            Width = Height = 112;
            Cursor = Cursors.Hand;
            MouseEnter += (_, _) => { hover = true; InvalidateVisual(); };
            MouseLeave += (_, _) => { hover = false; InvalidateVisual(); };
            MouseLeftButtonUp += (_, _) => Click?.Invoke();
        }

        public string State
        {
            get => state;
            set
            {
                state = value;
                if (state == "rec" && !animating) { CompositionTarget.Rendering += Tick; animating = true; }
                if (state != "rec" && animating) { CompositionTarget.Rendering -= Tick; animating = false; }
                InvalidateVisual();
            }
        }

        void Tick(object s, EventArgs e) { phase += 0.06; InvalidateVisual(); }

        protected override void OnRender(DrawingContext dc)
        {
            var c = new Point(ActualWidth / 2, ActualHeight / 2);
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
            if (state == "rec")
            {
                double r = 50 + 4 * Math.Sin(phase);
                var g = new RadialGradientBrush();
                g.GradientStops.Add(new GradientStop(Color.FromArgb(90, 255, 74, 74), 0.6));
                g.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 74, 74), 1));
                dc.DrawEllipse(g, null, c, r, r);
            }
            dc.DrawEllipse(null, new Pen(U.Brand(8, 104), 4), c, 44, 44);
            var fill = U.Br(hover ? U.C("#FF6262") : U.Rec);
            if (state == "idle") dc.DrawEllipse(fill, null, c, hover ? 35 : 33, hover ? 35 : 33);
            else dc.DrawRoundedRectangle(fill, null, new Rect(c.X - 15, c.Y - 15, 30, 30), 7, 7);
        }
    }

    /// <summary>Onda en vivo del micrófono.</summary>
    public sealed class LiveWave : FrameworkElement
    {
        readonly float[] ring = new float[600];
        int head;

        public void Push(IEnumerable<float> vals)
        {
            foreach (var v in vals) { ring[head] = v; head = (head + 1) % ring.Length; }
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRoundedRectangle(U.Br(U.Panel), null, new Rect(0, 0, w, h), 16, 16);
            const double step = 5, bw = 3;
            int n = Math.Min(ring.Length, Math.Max(1, (int)((w - 28) / step)));
            double x0 = (w - n * step) / 2, cy = h / 2;
            var g = U.Brand(x0, x0 + n * step);
            for (int i = 0; i < n; i++)
            {
                float v = ring[(head - n + i + ring.Length * 2) % ring.Length];
                double hh = Math.Max(2, Math.Pow(v, 0.6) * (h / 2 - 12));
                dc.DrawRoundedRectangle(g, null, new Rect(x0 + i * step, cy - hh, bw, hh * 2), 1.5, 1.5);
            }
        }
    }

    /// <summary>Medidor de nivel con retención de picos y aviso de saturación.</summary>
    public sealed class LevelMeter : FrameworkElement
    {
        double level, hold, holdT;
        bool clip;

        public LevelMeter() { Height = 40; }

        public void Feed(double peak, bool clipping)
        {
            double db = peak > 1e-5 ? 20 * Math.Log10(peak) : -90;
            double v = Math.Clamp((db + 60) / 60, 0, 1);
            level = Math.Max(v, level * 0.86);
            double now = Environment.TickCount64 / 1000.0;
            if (v >= hold || now - holdT > 1) { hold = v; holdT = now; }
            clip = clipping;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, bwid = Math.Max(10, w - 56);
            var bar = new Rect(0, 4, bwid, 10);
            dc.DrawRoundedRectangle(U.Br(U.Panel), null, bar, 5, 5);
            var g = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(bwid, 0), MappingMode = BrushMappingMode.Absolute };
            g.GradientStops.Add(new GradientStop(U.Teal, 0)); g.GradientStops.Add(new GradientStop(U.Gold, 0.7)); g.GradientStops.Add(new GradientStop(U.Ember, 1));
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, bwid * level, 30)));
            dc.DrawRoundedRectangle(g, null, bar, 5, 5);
            dc.Pop();
            dc.DrawRectangle(U.Br(U.Text), null, new Rect(Math.Max(0, bwid * hold - 1), 3, 2, 12));
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            foreach (var db in new[] { -60, -40, -20, -10, 0 })
            {
                var ft = new FormattedText(db.ToString(), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(U.UiFont, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), 10.5, U.Br(U.Muted), dpi);
                double x = Math.Clamp(bwid * (db + 60) / 60 - ft.Width / 2, 0, bwid - ft.Width);
                dc.DrawText(ft, new Point(x, 19));
            }
            var cr = new Rect(w - 46, 2, 46, 14);
            dc.DrawRoundedRectangle(U.Br(clip ? U.Rec : U.Border_), null, cr, 7, 7);
            var cft = new FormattedText("CLIP", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface(U.UiFont, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), 9.5, U.Br(clip ? Colors.White : U.Muted), dpi);
            dc.DrawText(cft, new Point(cr.X + (cr.Width - cft.Width) / 2, cr.Y + (cr.Height - cft.Height) / 2));
        }
    }

    /// <summary>Onda de un archivo: reproducción, marcadores, selección y zoom.</summary>
    public sealed class FileWave : FrameworkElement
    {
        public AudioBuf Buf { get; private set; }
        public double Pos;                 // muestra actual (cursor)
        public List<Marker> Marks = new();
        public bool Editable;              // permite seleccionar arrastrando y hacer zoom
        public int SelA = -1, SelB = -1;
        public int V0, V1;                 // vista visible (muestras)
        public double BarStep = 5;
        public event Action<int> Seek;
        public event Action SelectionChanged;

        float[] peaks; int pkN = -1, pkV0 = -1, pkV1 = -1; AudioBuf pkBuf;
        int dragFrom = -1;

        public FileWave() { Cursor = Cursors.Hand; ClipToBounds = true; }

        public void SetBuf(AudioBuf b, bool keepView = false)
        {
            Buf = b;
            if (!keepView || b == null || V1 > b.Length || V1 <= V0) { V0 = 0; V1 = b?.Length ?? 0; }
            pkBuf = null;
            SelA = SelB = -1;
            InvalidateVisual();
        }

        public bool HasSel => SelA >= 0 && SelB > SelA;

        int SampleAt(double x)
        {
            if (Buf == null) return 0;
            return (int)Math.Clamp(V0 + (x / Math.Max(1, ActualWidth)) * (V1 - V0), 0, Buf.Length);
        }

        double XOf(double sample) => (sample - V0) / Math.Max(1, V1 - V0) * ActualWidth;

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (Buf == null) return;
            CaptureMouse();
            int s = SampleAt(e.GetPosition(this).X);
            dragFrom = s;
            if (Editable) { SelA = SelB = -1; SelectionChanged?.Invoke(); }
            Seek?.Invoke(s);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragFrom < 0 || e.LeftButton != MouseButtonState.Pressed) return;
            int s = SampleAt(e.GetPosition(this).X);
            if (Editable)
            {
                SelA = Math.Min(dragFrom, s); SelB = Math.Max(dragFrom, s);
                if (SelB - SelA < Buf.Rate / 100) SelA = SelB = -1;
                SelectionChanged?.Invoke();
                InvalidateVisual();
            }
            else Seek?.Invoke(s);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { dragFrom = -1; ReleaseMouseCapture(); }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            if (!Editable || Buf == null) return;
            int span = V1 - V0;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                int at = SampleAt(e.GetPosition(this).X);
                double f = e.Delta > 0 ? 0.75 : 1 / 0.75;
                int ns = (int)Math.Clamp(span * f, Buf.Rate * 0.2, Buf.Length);
                double rel = (at - V0) / (double)Math.Max(1, span);
                V0 = (int)Math.Clamp(at - rel * ns, 0, Buf.Length - ns);
                V1 = V0 + ns;
            }
            else
            {
                int d = (int)(span * 0.15) * (e.Delta > 0 ? -1 : 1);
                V0 = Math.Clamp(V0 + d, 0, Math.Max(0, Buf.Length - span));
                V1 = V0 + span;
            }
            e.Handled = true;
            InvalidateVisual();
        }

        public void ZoomAll() { if (Buf != null) { V0 = 0; V1 = Buf.Length; InvalidateVisual(); } }

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            dc.DrawRoundedRectangle(U.Br(U.Panel), null, new Rect(0, 0, w, h), 16, 16);
            if (Buf == null || Buf.Length == 0)
            {
                dc.DrawLine(new Pen(U.Br(U.Border_), 1), new Point(16, h / 2), new Point(w - 16, h / 2));
                return;
            }
            double step = BarStep, bw = Math.Max(1.5, step * 0.6);
            int n = Math.Max(1, (int)(w / step));
            if (pkBuf != Buf || pkN != n || pkV0 != V0 || pkV1 != V1)
            {
                peaks = Buf.Peaks(n, V0, V1); pkBuf = Buf; pkN = n; pkV0 = V0; pkV1 = V1;
            }
            double cy = h / 2, x0 = (w - n * step) / 2;
            if (HasSel)
            {
                double a = Math.Max(0, XOf(SelA)), b = Math.Min(w, XOf(SelB));
                if (b > a) dc.DrawRectangle(U.Br(U.Gold, 40), null, new Rect(a, 0, b - a, h));
            }
            var grad = U.Brand(x0, x0 + n * step);
            var dim = U.Br(Colors.White, 46);
            double cut = XOf(Pos);
            for (int i = 0; i < n; i++)
            {
                double hh = Math.Max(1.5, Math.Pow(peaks[i], 0.6) * (h / 2 - 10));
                double x = x0 + i * step;
                dc.DrawRoundedRectangle(x <= cut ? grad : dim, null, new Rect(x, cy - hh, bw, hh * 2), bw / 2, bw / 2);
            }
            var tpen = new Pen(U.Br(U.Teal), 1.5);
            foreach (var m in Marks)
            {
                double x = XOf(m.T * Buf.Rate);
                if (x < -2 || x > w + 2) continue;
                dc.DrawLine(tpen, new Point(x, 6), new Point(x, h - 6));
                var flag = new StreamGeometry();
                using (var ctx = flag.Open()) { ctx.BeginFigure(new Point(x, 6), true, true); ctx.LineTo(new Point(x + 9, 10), true, false); ctx.LineTo(new Point(x, 14), true, false); }
                dc.DrawGeometry(U.Br(U.Teal), null, flag);
            }
            if (cut >= 0 && cut <= w) dc.DrawRoundedRectangle(U.Br(U.Text), null, new Rect(cut - 1, 6, 2, h - 12), 1, 1);
        }
    }

    /// <summary>Fila de tarjetas con cifras grandes.</summary>
    public static class Kpis
    {
        public static void Fill(System.Windows.Controls.Primitives.UniformGrid g, IEnumerable<Kpi> items)
        {
            g.Children.Clear();
            var list = items.ToList();
            g.Columns = Math.Max(1, list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                var big = U.T(list[i].Big, 30, null, FontWeights.Light);
                big.FontFamily = U.DisplayFont;
                var card = U.Card(U.V(2, big, U.Muted_(list[i].Small)), 16, new Thickness(16, 12, 16, 12));
                card.Margin = new Thickness(i == 0 ? 0 : 5, 0, i == list.Count - 1 ? 0 : 5, 0);
                g.Children.Add(card);
            }
        }
    }
}
