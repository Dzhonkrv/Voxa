using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Voxa.Ui
{
    /// <summary>Paleta y atajos para construir la interfaz en código.</summary>
    public static class U
    {
        public static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);
        public static readonly Color Bg = C("#0A0B0E"), Panel = C("#121419"), Panel2 = C("#1A1D24"), Border_ = C("#2A2E38"),
            Text = C("#EDEAE3"), Muted = C("#7D8290"), Gold = C("#FFC15E"), Orange = C("#FF8A3D"), Ember = C("#FF5A4E"),
            Teal = C("#3FD6C0"), Rec = C("#FF4A4A"), RowHover = C("#15181E");

        static readonly Dictionary<Color, SolidColorBrush> cache = new();
        public static SolidColorBrush Br(Color c)
        {
            if (!cache.TryGetValue(c, out var b)) { b = new SolidColorBrush(c); b.Freeze(); cache[c] = b; }
            return b;
        }
        public static SolidColorBrush Br(Color c, byte alpha) { var b = new SolidColorBrush(Color.FromArgb(alpha, c.R, c.G, c.B)); b.Freeze(); return b; }

        public static LinearGradientBrush Brand(double x0, double x1, bool ember = true)
        {
            var g = new LinearGradientBrush { StartPoint = new Point(x0, 0), EndPoint = new Point(x1, 0), MappingMode = BrushMappingMode.Absolute };
            g.GradientStops.Add(new GradientStop(Gold, 0));
            g.GradientStops.Add(new GradientStop(Orange, ember ? 0.55 : 1));
            if (ember) g.GradientStops.Add(new GradientStop(Ember, 1));
            g.Freeze();
            return g;
        }

        public static readonly FontFamily UiFont = new("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily DisplayFont = new("Segoe UI Variable Display, Segoe UI");

        public static TextBlock T(string text, double size = 13, Color? color = null, FontWeight? weight = null, bool wrap = false)
        {
            var t = new TextBlock { Text = text, FontSize = size, Foreground = Br(color ?? Text) };
            if (weight.HasValue) t.FontWeight = weight.Value;
            if (wrap) t.TextWrapping = TextWrapping.Wrap;
            return t;
        }

        public static TextBlock Muted_(string text, double size = 12.5, bool wrap = true) => T(text, size, Muted, null, wrap);

        public static TextBlock Head(string text) =>
            new() { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Br(Muted), Margin = new Thickness(0, 12, 0, 6) };

        public static Button Btn(string text, Action click = null, string style = null, string tip = null)
        {
            var b = new Button { Content = text };
            if (style != null) b.Style = (Style)Application.Current.FindResource(style);
            if (tip != null) b.ToolTip = tip;
            if (click != null) b.Click += (_, _) => click();
            return b;
        }

        public static ToggleButton Tog(string text, Action<bool> changed = null, Color? on = null, string tip = null)
        {
            var b = new ToggleButton { Content = text, Tag = Br(on ?? Teal) };
            if (tip != null) b.ToolTip = tip;
            if (changed != null) { b.Checked += (_, _) => changed(true); b.Unchecked += (_, _) => changed(false); }
            return b;
        }

        public static RadioButton Tab(string text, string group, Action click)
        {
            var r = new RadioButton { Content = text, GroupName = group, Style = (Style)Application.Current.FindResource("Tab") };
            r.Checked += (_, _) => click();
            return r;
        }

        public static Border Card(UIElement child, double radius = 20, Thickness? pad = null, Color? bg = null) =>
            new() { Child = child, CornerRadius = new CornerRadius(radius), Padding = pad ?? new Thickness(18), Background = Br(bg ?? Panel) };

        public static StackPanel V(double gap, params UIElement[] items)
        {
            var s = new StackPanel();
            foreach (var i in items) { if (i is FrameworkElement f && s.Children.Count > 0 && gap > 0) f.Margin = Add(f.Margin, new Thickness(0, gap, 0, 0)); s.Children.Add(i); }
            return s;
        }

        public static StackPanel H(double gap, params UIElement[] items)
        {
            var s = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var i in items) { if (i is FrameworkElement f && s.Children.Count > 0 && gap > 0) f.Margin = Add(f.Margin, new Thickness(gap, 0, 0, 0)); s.Children.Add(i); }
            return s;
        }

        static Thickness Add(Thickness a, Thickness b) => new(a.Left + b.Left, a.Top + b.Top, a.Right + b.Right, a.Bottom + b.Bottom);

        /// <summary>Rejilla de columnas. Anchos: número = píxeles, "*" o "2*" = proporcional, "a" = automático.</summary>
        public static Grid Row(double gap, string widths, params UIElement[] items)
        {
            var g = new Grid();
            var ws = widths.Split(' ');
            for (int i = 0; i < ws.Length; i++)
            {
                var w = ws[i];
                GridLength gl = w == "a" ? GridLength.Auto : w.EndsWith("*") ? new GridLength(w.Length == 1 ? 1 : double.Parse(w[..^1], System.Globalization.CultureInfo.InvariantCulture), GridUnitType.Star) : new GridLength(double.Parse(w, System.Globalization.CultureInfo.InvariantCulture));
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = gl });
            }
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] == null) continue;
                Grid.SetColumn(items[i], i);
                if (i > 0 && gap > 0 && items[i] is FrameworkElement f) f.Margin = Add(f.Margin, new Thickness(gap, 0, 0, 0));
                g.Children.Add(items[i]);
            }
            return g;
        }

        public static Grid Rows(string heights, params UIElement[] items)
        {
            var g = new Grid();
            foreach (var h in heights.Split(' '))
                g.RowDefinitions.Add(new RowDefinition { Height = h == "a" ? GridLength.Auto : h.EndsWith("*") ? new GridLength(h.Length == 1 ? 1 : double.Parse(h[..^1], System.Globalization.CultureInfo.InvariantCulture), GridUnitType.Star) : new GridLength(double.Parse(h, System.Globalization.CultureInfo.InvariantCulture)) });
            for (int i = 0; i < items.Length; i++) { if (items[i] == null) continue; Grid.SetRow(items[i], i); g.Children.Add(items[i]); }
            return g;
        }

        public static ScrollViewer Scroll(UIElement content) =>
            new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        public static ComboBox Combo(IEnumerable<(string text, object tag)> items, object selected, Action<object> changed)
        {
            var cb = new ComboBox();
            foreach (var (text, tag) in items)
            {
                var it = new ComboBoxItem { Content = text, Tag = tag };
                cb.Items.Add(it);
                if (Equals(tag, selected)) cb.SelectedItem = it;
            }
            if (cb.SelectedIndex < 0 && cb.Items.Count > 0) cb.SelectedIndex = 0;
            cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is ComboBoxItem i) changed?.Invoke(i.Tag); };
            return cb;
        }

        /// <summary>Envuelve un campo de texto con un texto de ayuda que se ve mientras está vacío.</summary>
        public static Grid Hint(TextBox tb, string hint)
        {
            var ph = new TextBlock { Text = hint, Foreground = Br(Muted), FontSize = 13, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(13, 0, 0, 0) };
            void Upd() => ph.Visibility = string.IsNullOrEmpty(tb.Text) ? Visibility.Visible : Visibility.Collapsed;
            tb.TextChanged += (_, _) => Upd();
            Upd();
            var g = new Grid();
            g.Children.Add(tb); g.Children.Add(ph);
            return g;
        }

        public static CheckBox Check(string text, bool value, Action<bool> changed)
        {
            var c = new CheckBox { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = value };
            c.Checked += (_, _) => changed(true);
            c.Unchecked += (_, _) => changed(false);
            return c;
        }

        public static Slider Slide(double min, double max, double val, Action<double> changed, double step = 1)
        {
            var s = new Slider { Minimum = min, Maximum = max, Value = val, SmallChange = step, LargeChange = step, IsSnapToTickEnabled = true, TickFrequency = step, VerticalAlignment = VerticalAlignment.Center };
            s.ValueChanged += (_, e) => changed(e.NewValue);
            return s;
        }

        /// <summary>Fila de lista con fondo redondeado que reacciona al ratón.</summary>
        public static Border ListRow(UIElement content, Action click = null, Action dbl = null)
        {
            var b = new Border { Child = content, CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 6), Background = Br(Panel), Cursor = Cursors.Hand };
            b.MouseEnter += (_, _) => { if (!(b.Tag is true)) b.Background = Br(RowHover); };
            b.MouseLeave += (_, _) => { if (!(b.Tag is true)) b.Background = Br(Panel); };
            b.MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) dbl?.Invoke(); else click?.Invoke(); };
            return b;
        }

        public static void SetRowSelected(Border b, bool on)
        {
            b.Tag = on;
            b.Background = Br(on ? Panel2 : Panel);
        }

        public static string Time(double s, bool tenth = true)
        {
            s = Math.Max(0, s);
            int h = (int)(s / 3600), m = (int)(s % 3600 / 60), sec = (int)(s % 60);
            var t = h > 0 ? $"{h}:{m:00}:{sec:00}" : $"{m:00}:{sec:00}";
            return tenth ? t + "." + (int)(s % 1 * 10) : t;
        }

        public static string Short(double s) { s = Math.Max(0, s); return $"{(int)(s / 60)}:{(int)(s % 60):00}"; }

        public static string Size(long b) =>
            b < 1024 ? $"{b} B" : b < 1048576 ? $"{b / 1024.0:0.0} KB" : b < 1073741824 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1073741824.0:0.0} GB";
    }
}
