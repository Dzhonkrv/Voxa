using System;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Voxa.Core;

namespace Voxa.Ui
{
    /// <summary>Escenario del teleprompter: dibuja el guion y resalta la palabra que toca.</summary>
    public sealed class PrompterView : FrameworkElement
    {
        public Script Sc { get; private set; }
        public double Px = 44;
        public bool Mirror;
        public int Cur = -1, CurSeg, You = -1, Countdown;
        public bool CurOn;
        public double Prog;
        public string HudL = "", HudR = "";
        public Color HudC = U.Text;
        public event Action<int> SegClicked;

        double scroll, target, lh, asc, fh, margin, contentH;
        struct Item { public double X, Y, W, Mx; public string Mark; public FormattedText Ft, MarkFt; }
        Item[] items = Array.Empty<Item>();
        (double top, double bot)[] segY = Array.Empty<(double, double)>();
        double lastW = -1, lastH = -1, lastPx = -1;
        Script lastSc;

        static readonly SolidColorBrush Done = U.Br(U.C("#3B3F49")), Fut = U.Br(U.C("#6A7080"));

        public PrompterView()
        {
            Focusable = true;
            Cursor = Cursors.Hand;
            ClipToBounds = true;
        }

        public void SetScript(Script sc) { Sc = sc; Cur = -1; CurSeg = 0; lastSc = null; Relayout(); FocusAt(0, -1, true); }

        public void SetPx(double px) { Px = px; Relayout(); FocusAt(CurSeg, Cur, true); }

        Typeface Face(FontWeight w) => new(U.UiFont, FontStyles.Normal, w, FontStretches.Normal);

        FormattedText Ft(string s, double size, Brush b, FontWeight? w = null) =>
            new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face(w ?? FontWeights.Medium), size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

        void Relayout()
        {
            if (Sc == null) return;
            double W = ActualWidth, H = ActualHeight;
            if (W <= 0 || H <= 0) return;
            lastW = W; lastH = H; lastPx = Px; lastSc = Sc;
            var probe = Ft("Ág", Px, Fut);
            fh = probe.Height; asc = probe.Baseline; lh = fh * 1.25;
            double sp = Ft(" ", Px, Fut).WidthIncludingTrailingWhitespace;
            margin = Math.Max(34, W * 0.07);
            double right = W - margin, y = H * 0.30;
            items = new Item[Sc.Words.Count];
            segY = new (double, double)[Sc.Segs.Count];
            for (int si = 0; si < Sc.Segs.Count; si++)
            {
                double top = y, x = margin;
                foreach (var w in Sc.Segs[si].Ws)
                {
                    var ft = Ft(w.Raw, Px, Fut);
                    double ww = ft.WidthIncludingTrailingWhitespace;
                    string mark = w.Pz >= 0.8 ? "‖" : w.Pz > 0 ? "·" : "";
                    FormattedText mft = mark.Length > 0 ? Ft(mark, Px, U.Br(U.Teal)) : null;
                    double mw = mft != null ? sp * 0.4 + mft.WidthIncludingTrailingWhitespace : 0;
                    if (x > margin && x + ww + mw > right) { x = margin; y += lh; }
                    items[w.I] = new Item { X = x, Y = y, W = ww, Mx = x + ww + sp * 0.4, Mark = mark, Ft = ft, MarkFt = mft };
                    x += ww + mw + sp;
                }
                y += lh;
                segY[si] = (top, y);
                y += lh * 0.5;
            }
            contentH = y;
        }

        public void FocusAt(int si, int wi, bool instant = false)
        {
            if (segY.Length == 0) return;
            si = Math.Clamp(si, 0, segY.Length - 1);
            double top = segY[si].top;
            if (wi >= 0 && wi < items.Length) top = Math.Max(top, items[wi].Y - lh);
            target = top - ActualHeight * 0.30;
            if (instant) scroll = target;
            InvalidateVisual();
        }

        public void Step()
        {
            double d = target - scroll;
            scroll = Math.Abs(d) < 0.5 ? target : scroll + d * 0.16;
        }

        protected override void OnRenderSizeChanged(SizeChangedInfo info)
        {
            base.OnRenderSizeChanged(info);
            Relayout();
            FocusAt(CurSeg, Cur, true);
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            Focus();
            double y = e.GetPosition(this).Y + scroll;
            for (int si = 0; si < segY.Length; si++)
                if (y >= segY[si].top - lh * 0.25 && y <= segY[si].bot + lh * 0.25) { SegClicked?.Invoke(si); return; }
        }

        protected override void OnMouseWheel(MouseWheelEventArgs e)
        {
            target = Math.Clamp(target - e.Delta * 0.7, -ActualHeight * 0.3, Math.Max(0, contentH));
            InvalidateVisual();
        }

        void Pill(DrawingContext dc, string text, Color color, bool right)
        {
            var ft = Ft(text, 13, U.Br(color), FontWeights.SemiBold);
            double w = ft.Width + 26, x = right ? ActualWidth - 16 - w : 16;
            dc.DrawRoundedRectangle(U.Br(U.Bg, 210), null, new Rect(x, 16, w, 30), 15, 15);
            dc.DrawText(ft, new Point(x + 13, 16 + (30 - ft.Height) / 2));
        }

        protected override void OnRender(DrawingContext dc)
        {
            double W = ActualWidth, H = ActualHeight;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, W, H), 20, 20));
            dc.DrawRectangle(U.Br(U.Panel), null, new Rect(0, 0, W, H));
            if (Sc == null || Sc.Words.Count == 0)
            {
                var ft = Ft("Escribe o pega tu guion en la pestaña Guion.", 16, U.Br(U.Muted));
                dc.DrawText(ft, new Point((W - ft.Width) / 2, (H - ft.Height) / 2));
                dc.Pop();
                return;
            }
            if (Sc != lastSc || W != lastW || H != lastH || Px != lastPx) Relayout();
            if (Mirror) dc.PushTransform(new MatrixTransform(-1, 0, 0, 1, W, 0));
            dc.PushTransform(new TranslateTransform(0, -scroll));
            double top = scroll - lh, bot = scroll + H, off = (lh - fh) / 2;
            var text = U.Br(U.Text); var gold = U.Br(U.Gold); var bg = U.Br(U.Bg);
            for (int si = 0; si < segY.Length; si++)
            {
                var (a, b) = segY[si];
                if (b < top) continue;
                if (a > bot) break;
                Brush baseB = si == CurSeg ? text : si < CurSeg ? Done : Fut;
                if (si == You) dc.DrawRoundedRectangle(U.Br(U.Teal), null, new Rect(margin - 20, a + off, 4, Math.Max(4, b - a - 2 * off)), 2, 2);
                foreach (var w in Sc.Segs[si].Ws)
                {
                    var it = items[w.I];
                    if (it.Y + lh < top || it.Y > bot) continue;
                    double ty = it.Y + off;
                    Brush col;
                    if (w.I == Cur && CurOn)
                    {
                        var rr = new Rect(it.X - Px * 0.12, ty - Px * 0.02, it.W + Px * 0.24, fh + Px * 0.04);
                        var g = new LinearGradientBrush(U.Gold, U.Orange, 0);
                        dc.DrawRoundedRectangle(g, null, rr, Px * 0.18, Px * 0.18);
                        col = bg;
                    }
                    else if (si == CurSeg && w.I < Cur) col = gold;
                    else col = baseB;
                    it.Ft.SetForegroundBrush(col);
                    dc.DrawText(it.Ft, new Point(it.X, ty));
                    if (w.Emph)
                    {
                        double uy = ty + asc + Px * 0.13;
                        dc.DrawLine(new Pen(col, Math.Max(2, Px * 0.05)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, new Point(it.X, uy), new Point(it.X + it.W, uy));
                    }
                    if (it.MarkFt != null)
                    {
                        it.MarkFt.SetForegroundBrush(si == CurSeg ? U.Br(U.Teal) : U.Br(U.Teal, 110));
                        dc.DrawText(it.MarkFt, new Point(it.Mx, ty));
                    }
                }
            }
            dc.Pop();
            if (Mirror) dc.Pop();
            if (Cur >= 0 && Cur < items.Length)
            {
                double cy = items[Cur].Y - scroll + lh / 2;
                foreach (var x in new[] { 8.0, W - 12 }) dc.DrawRoundedRectangle(gold, null, new Rect(x, cy - lh * 0.3, 4, lh * 0.6), 2, 2);
            }
            dc.DrawRectangle(U.Br(U.Panel2), null, new Rect(0, 0, W, 4));
            dc.DrawRectangle(U.Brand(0, W), null, new Rect(0, 0, W * Math.Clamp(Prog, 0, 1), 4));
            if (HudL.Length > 0) Pill(dc, HudL, U.Text, false);
            if (HudR.Length > 0) Pill(dc, HudR, HudC, true);
            if (Countdown > 0)
            {
                dc.DrawRectangle(U.Br(U.Bg, 215), null, new Rect(0, 0, W, H));
                var ft = Ft(Countdown.ToString(), 150, gold, FontWeights.Light);
                dc.DrawText(ft, new Point((W - ft.Width) / 2, (H - ft.Height) / 2));
            }
            dc.Pop();
        }
    }
}
