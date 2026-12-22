using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using System.Windows.Input;
using Voxa.Ui;

namespace Voxa
{
    /// <summary>Diálogos oscuros con el estilo de Voxa.</summary>
    public static class Dialogs
    {
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        /// <summary>Barra de título oscura (Windows 10 20H1+ y Windows 11) del color del fondo.</summary>
        public static void DarkTitle(Window w)
        {
            try
            {
                var h = new WindowInteropHelper(w).Handle;
                int on = 1;
                if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4);
                var c = ((System.Windows.Media.SolidColorBrush)w.Background).Color;
                int bgr = c.R | c.G << 8 | c.B << 16;
                DwmSetWindowAttribute(h, 35, ref bgr, 4);
            }
            catch { }
        }

        static Window Make(Window owner, string title, UIElement body, out StackPanel buttons)
        {
            var w = new Window
            {
                Title = title, Owner = owner, WindowStartupLocation = WindowStartupLocation.CenterOwner, SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize, WindowStyle = WindowStyle.SingleBorderWindow, Background = U.Br(U.Panel), ShowInTaskbar = false,
                FontFamily = U.UiFont, FontSize = 13, Foreground = U.Br(U.Text)
            };
            w.SourceInitialized += (_, _) => DarkTitle(w);
            buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
            var head = U.T(title, 17, null, FontWeights.SemiBold);
            var stack = new StackPanel { Margin = new Thickness(24, 20, 24, 20), Width = 400 };
            stack.Children.Add(head);
            body.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 10, 0, 0));
            stack.Children.Add(body);
            stack.Children.Add(buttons);
            w.Content = stack;
            w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.DialogResult = false; };
            return w;
        }

        public static string Ask(Window owner, string title, string prompt, string initial)
        {
            var tb = new TextBox { Text = initial, Margin = new Thickness(0, 8, 0, 0) };
            var body = U.V(0, U.Muted_(prompt, 13), tb);
            var w = Make(owner, title, body, out var buttons);
            var cancel = U.Btn("Cancelar", () => w.DialogResult = false);
            var ok = U.Btn("Aceptar", () => w.DialogResult = true, "Primary");
            ok.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(cancel); buttons.Children.Add(ok);
            tb.KeyDown += (_, e) => { if (e.Key == Key.Enter) w.DialogResult = true; };
            w.Loaded += (_, _) => { tb.Focus(); tb.SelectAll(); };
            return w.ShowDialog() == true ? tb.Text : null;
        }

        public static bool Confirm(Window owner, string title, string message, string yes)
        {
            var w = Make(owner, title, U.T(message, 13.5, null, null, true), out var buttons);
            var cancel = U.Btn("Cancelar", () => w.DialogResult = false);
            var ok = U.Btn(yes, () => w.DialogResult = true, "Primary");
            ok.Margin = new Thickness(8, 0, 0, 0);
            buttons.Children.Add(cancel); buttons.Children.Add(ok);
            return w.ShowDialog() == true;
        }
    }
}
