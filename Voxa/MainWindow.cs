using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.Wave;
using Voxa.Audio;
using Voxa.Core;
using Voxa.Ui;
using WF = System.Windows.Forms;
using SD = System.Drawing;

namespace Voxa
{
    public sealed class MainWindow : Window
    {
        public readonly Config Cfg;
        public readonly Recorder Rec = new();
        public readonly Audio.Monitor Mon = new();
        public readonly Player Player = new();
        public Studio Studio;
        public EditorPage Editor;

        // interfaz
        Grid topbar, pageHost;
        readonly List<RadioButton> modeTabs = new();
        readonly List<FrameworkElement> pages = new();
        public int Page { get; private set; }
        bool going;
        TextBlock chip, timerLbl, statusLbl, markCount, monVal, gainVal, monHint, playTime, emptyLbl, lufsLbl, folderLbl;
        LiveWave live; LevelMeter meter; RecordButton recBtn; Button btnPause, btnDiscard, btnMark, btnPlay, btnFx;
        ToggleButton btnMon; Slider monSl, gainSl;
        FileWave pwave; StackPanel libList; ScrollViewer libScroll;
        ComboBox cbDev, cbCh, cbFmt, cbCd;
        Border selRow; string selPath;
        readonly Dictionary<string, (DateTime t, double dur)> durCache = new();

        DispatcherTimer ui, countTimer;
        int countLeft;
        bool exiting, trayTipShown, fullscreen;
        WindowState prevState; WindowStyle prevStyle;

        WF.NotifyIcon tray; SD.Icon iconIdle, iconRec; WF.ToolStripMenuItem miRec, miPause;
        HwndSource hwnd;

        public MainWindow()
        {
            Cfg = Config.Load();
            Rec.Mon = Mon;
            Player.Finished += () => Dispatcher.BeginInvoke(() => PlayUi(false));
            AudioIO.ExtraReader = p => new AudioFileReader(p);
            Title = "Voxa";
            Width = 1260; Height = 810; MinWidth = 1080; MinHeight = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Background = U.Br(U.Bg);
            FontFamily = U.UiFont;
            Foreground = U.Br(U.Text);
            FontSize = 13;
            try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/logo.png")); } catch { }
            Build();
            LoadDevices();
            OpenStream();
            RefreshLibrary();
            ui = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(33) };
            ui.Tick += (_, _) => Tick();
            ui.Start();
            countTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            countTimer.Tick += (_, _) => CountTick();
            PreviewKeyDown += OnKey;
            Closing += OnClosing;
            SourceInitialized += (_, _) => { Dialogs.DarkTitle(this); hwnd = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle); hwnd.AddHook(WndProc); RegisterHotkeys(); };
            SetupTray();
            Go(0);
        }

        public void Save() => Cfg.Save();

        // ───────────── construcción
        void Build()
        {
            var root = new Grid { Margin = new Thickness(26, 18, 26, 22) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Content = root;

            var tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            string[] names = { "Grabadora", "Guion", "Análisis", "Teleprompter", "Informe", "Editor" };
            for (int i = 0; i < names.Length; i++)
            {
                int k = i;
                var t = U.Tab(names[i], "mode", () => Go(k));
                t.Margin = new Thickness(0, 0, 4, 0);
                modeTabs.Add(t); tabs.Children.Add(t);
            }
            var logoTxt = U.T("voxa", 22, null, FontWeights.Bold);
            logoTxt.FontFamily = U.DisplayFont;
            logoTxt.VerticalAlignment = VerticalAlignment.Center;
            chip = U.T("", 12.5, U.Muted);
            var chipB = new Border { Child = chip, Background = U.Br(U.Panel), CornerRadius = new CornerRadius(12), Padding = new Thickness(12, 6, 12, 6), VerticalAlignment = VerticalAlignment.Center };
            topbar = U.Row(0, "a 12 a 30 a * a", new LogoMark(38), null, logoTxt, null, tabs, null, chipB);
            topbar.Margin = new Thickness(0, 0, 0, 16);
            root.Children.Add(topbar);

            pageHost = new Grid();
            Grid.SetRow(pageHost, 1);
            root.Children.Add(pageHost);

            AddPage(BuildRecorderPage());
            Studio = new Studio(this);
            AddPage(Studio.PageScript); AddPage(Studio.PageAnalysis); AddPage(Studio.PagePrompter); AddPage(Studio.PageReport);
            Editor = new EditorPage(this);
            AddPage(Editor.Root);
        }

        void AddPage(FrameworkElement p) { p.Visibility = Visibility.Collapsed; pages.Add(p); pageHost.Children.Add(p); }

        FrameworkElement BuildRecorderPage()
        {
            timerLbl = U.T("00:00.0", 66, null, FontWeights.Light);
            timerLbl.FontFamily = U.DisplayFont;
            timerLbl.HorizontalAlignment = HorizontalAlignment.Center;
            statusLbl = U.T("Listo para grabar", 14, U.Muted);
            statusLbl.HorizontalAlignment = HorizontalAlignment.Center;
            statusLbl.Margin = new Thickness(0, 0, 0, 14);
            live = new LiveWave { Height = 170 };
            meter = new LevelMeter { Margin = new Thickness(0, 12, 0, 0) };

            btnPause = U.Btn("❚❚", TogglePause, "Round", "Pausar o reanudar (Ctrl+P)");
            btnPause.IsEnabled = false;
            recBtn = new RecordButton { ToolTip = "Grabar o detener (Ctrl+R)" };
            recBtn.Click += ToggleRecord;
            btnDiscard = U.Btn("✕", Discard, "Round", "Descartar esta grabación");
            btnDiscard.IsEnabled = false;
            var ctr = U.H(26, btnPause, recBtn, btnDiscard);
            ctr.HorizontalAlignment = HorizontalAlignment.Center;
            btnPause.VerticalAlignment = btnDiscard.VerticalAlignment = VerticalAlignment.Center;
            ctr.Margin = new Thickness(0, 10, 0, 6);

            btnMark = U.Btn("Añadir marcador   M", AddMarker, null, "Marca un momento (un error, una frase buena) para encontrarlo después. Ctrl+Alt+K desde cualquier programa.");
            btnMark.IsEnabled = false;
            markCount = U.T("", 12.5, U.Teal);
            markCount.VerticalAlignment = VerticalAlignment.Center;
            var markRow = U.H(12, btnMark, markCount);
            markRow.HorizontalAlignment = HorizontalAlignment.Center;
            markRow.Margin = new Thickness(0, 0, 0, 14);

            btnMon = U.Tog("Escucharme", on => ToggleMonitor(on), U.Teal, "Oye tu voz en tiempo real para probar el micrófono. Usa auriculares.");
            monSl = U.Slide(0, 100, Cfg.MonVol, v => MonVol((int)v));
            monVal = U.T("", 12.5, U.Muted); monVal.Width = 44; monVal.TextAlignment = TextAlignment.Right; monVal.VerticalAlignment = VerticalAlignment.Center;
            var monRow = U.Row(12, "a * a", btnMon, monSl, monVal);
            monHint = U.Muted_("Usa auriculares: con altavoces se produce eco.");
            monHint.Visibility = Visibility.Collapsed;
            monHint.Margin = new Thickness(0, 6, 0, 0);
            gainSl = U.Slide(-12, 24, Cfg.InGain, v => GainChanged((int)v));
            gainVal = U.T("", 12.5, U.Muted); gainVal.Width = 44; gainVal.TextAlignment = TextAlignment.Right; gainVal.VerticalAlignment = VerticalAlignment.Center;
            var gl = U.T("Ganancia de entrada", 12.5, U.Muted); gl.VerticalAlignment = VerticalAlignment.Center;
            var gainRow = U.Row(12, "a * a", gl, gainSl, gainVal);
            gainRow.Margin = new Thickness(0, 10, 0, 0);
            MonVol(Cfg.MonVol); GainChanged(Cfg.InGain);

            var left = U.Rows("* a a a a a a a a a *", null, timerLbl, statusLbl, live, meter, ctr, markRow, monRow, monHint, gainRow, null);

            // panel lateral
            var libPage = BuildLibrary();
            var fxPage = BuildFx();
            var setPage = BuildSettings();
            var sidePages = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            sidePages.Children.Add(libPage); sidePages.Children.Add(fxPage); sidePages.Children.Add(setPage);
            void Side(int i) { libPage.Visibility = i == 0 ? Visibility.Visible : Visibility.Collapsed; fxPage.Visibility = i == 1 ? Visibility.Visible : Visibility.Collapsed; setPage.Visibility = i == 2 ? Visibility.Visible : Visibility.Collapsed; }
            var st = new UniformGrid { Columns = 3 };
            var t0 = U.Tab("Grabaciones", "side", () => Side(0)); var t1 = U.Tab("Mejorar", "side", () => Side(1)); var t2 = U.Tab("Ajustes", "side", () => Side(2));
            st.Children.Add(t0); st.Children.Add(t1); st.Children.Add(t2);
            t0.IsChecked = true; Side(0);
            var side = U.Card(U.Rows("a *", st, sidePages), 22, new Thickness(16));
            return U.Row(24, "* 410", left, side);
        }

        FrameworkElement BuildLibrary()
        {
            libList = new StackPanel();
            libScroll = U.Scroll(libList);
            emptyLbl = U.Muted_("Aún no hay grabaciones.\nPulsa el botón rojo para empezar.", 13);
            emptyLbl.TextAlignment = TextAlignment.Center;
            emptyLbl.HorizontalAlignment = HorizontalAlignment.Center; emptyLbl.VerticalAlignment = VerticalAlignment.Center;
            var listArea = new Grid(); listArea.Children.Add(libScroll); listArea.Children.Add(emptyLbl);
            pwave = new FileWave { Height = 84, Margin = new Thickness(0, 10, 0, 10), BarStep = 4 };
            pwave.Seek += s => Player.Seek(s);
            btnPlay = U.Btn("▶  Reproducir", () => TogglePlay(), "Primary", "Espacio");
            playTime = U.T("0:00 / 0:00", 12.5, U.Muted); playTime.VerticalAlignment = VerticalAlignment.Center;
            var playRow = U.Row(10, "a * a", btnPlay, null, playTime);
            var b1 = new UniformGrid { Columns = 3, Margin = new Thickness(0, 10, 0, 0) };
            foreach (var (t, a, tip) in new (string, Action, string)[] {
                ("Editar", () => { if (selPath != null) OpenEditor(selPath); }, "Recortar, borrar trozos y marcadores"),
                ("Exportar MP3", ExportMp3, "Crea una copia en MP3 lista para subir"),
                ("Carpeta", OpenFolder, "Abrir la carpeta de grabaciones") })
            { var b = U.Btn(t, a, null, tip); b.Margin = new Thickness(2); b1.Children.Add(b); }
            var b2 = new UniformGrid { Columns = 2 };
            foreach (var (t, a) in new (string, Action)[] { ("Renombrar", Rename), ("Eliminar", Delete) })
            { var b = U.Btn(t, a); b.Margin = new Thickness(2); b2.Children.Add(b); }
            return U.Rows("* a a a a", listArea, pwave, playRow, b1, b2);
        }

        // filas de efectos
        (CheckBox chk, Slider sl) FxRow(StackPanel host, string title, double lo, double hi, double val, Func<double, string> fmt, bool? on)
        {
            var lbl = U.T("", 12.5, U.Muted); lbl.HorizontalAlignment = HorizontalAlignment.Right;
            CheckBox chk = null;
            UIElement head;
            if (on.HasValue) { chk = U.Check(title, on.Value, _ => { }); head = chk; }
            else head = U.T(title, 13);
            Slider sl = null;
            if (fmt != null)
            {
                sl = U.Slide(lo, hi, val, v => { lbl.Text = fmt(v); });
                lbl.Text = fmt(val);
                if (chk != null) { sl.IsEnabled = on.Value; chk.Checked += (_, _) => sl.IsEnabled = true; chk.Unchecked += (_, _) => sl.IsEnabled = false; }
            }
            var g = U.Row(8, "* a", head, lbl);
            host.Children.Add(new StackPanel { Margin = new Thickness(0, 6, 0, 6), Children = { g } });
            if (sl != null) ((StackPanel)host.Children[^1]).Children.Add(new Border { Child = sl, Margin = new Thickness(0, 4, 0, 0) });
            return (chk, sl);
        }

        FrameworkElement BuildFx()
        {
            var fx = Cfg.Fx;
            var v = new StackPanel { Margin = new Thickness(2, 0, 10, 0) };
            var (_, sGain) = FxRow(v, "Volumen", -12, 24, fx.Gain, x => $"{x:+0;-0;0} dB", null);
            var (cHp, sHp) = FxRow(v, "Quitar graves y rumor", 40, 200, fx.HpF, x => $"{x:0} Hz", fx.Hp);
            var (cDn, sDn) = FxRow(v, "Reducir ruido de fondo", 10, 100, fx.DnA, x => $"{x:0} %", fx.Dn);
            var (cCp, sCp) = FxRow(v, "Igualar volumen (compresor)", 0, 100, fx.CpA, x => $"{x:0} %", fx.Cp);
            var (cTr, _) = FxRow(v, "Recortar silencios al inicio y al final", 0, 0, 0, null, fx.Tr);
            var (cYt, _) = FxRow(v, "Volumen para YouTube (−14 LUFS)", 0, 0, 0, null, fx.Yt);
            var (cNm, sNm) = FxRow(v, "Normalizar volumen máximo", -12, 0, fx.NmDb, x => $"{x:0} dB", fx.Nm);
            var (cFd, sFd) = FxRow(v, "Fundido de entrada y salida", 5, 500, fx.FdMs, x => $"{x:0} ms", fx.Fd);
            v.Children.Add(U.Muted_("«Volumen para YouTube» ajusta la sonoridad al estándar de YouTube, Spotify y TikTok (−14 LUFS) y evita que el pico pase de −1 dB. Si está activo, sustituye a «Normalizar».", 12));
            void SyncYt() { cNm.IsEnabled = cYt.IsChecked != true; sNm.IsEnabled = cYt.IsChecked != true && cNm.IsChecked == true; }
            SyncYt();
            void Upd()
            {
                Cfg.Fx = new FxOptions
                {
                    Gain = (int)sGain.Value, Hp = cHp.IsChecked == true, HpF = (int)sHp.Value, Dn = cDn.IsChecked == true, DnA = (int)sDn.Value,
                    Cp = cCp.IsChecked == true, CpA = (int)sCp.Value, Tr = cTr.IsChecked == true, Yt = cYt.IsChecked == true,
                    Nm = cNm.IsChecked == true, NmDb = (int)sNm.Value, Fd = cFd.IsChecked == true, FdMs = (int)sFd.Value
                };
                SyncYt();
                Save();
            }
            foreach (var c in new[] { cHp, cDn, cCp, cTr, cYt, cNm, cFd }) { c.Checked += (_, _) => Upd(); c.Unchecked += (_, _) => Upd(); }
            foreach (var s in new[] { sGain, sHp, sDn, sCp, sNm, sFd }) s.ValueChanged += (_, _) => Upd();

            lufsLbl = U.Muted_("Mide el volumen de la grabación seleccionada.", 12.5);
            var measure = U.Btn("Medir volumen", MeasureLufs);
            var lufsRow = U.Row(10, "* a", lufsLbl, measure);
            lufsLbl.VerticalAlignment = VerticalAlignment.Center;
            var hint = U.Muted_("Se crea una copia nueva «_mejorado». Tu grabación original no cambia.", 12);
            btnFx = U.Btn("Mejorar la grabación seleccionada", () => { if (selPath != null) EnhanceFile(selPath); else Status("Elige una grabación en la lista", true); }, "Primary");
            var foot = U.V(10, lufsRow, hint, btnFx);
            foot.Margin = new Thickness(0, 10, 0, 0);
            return U.Rows("* a", U.Scroll(v), foot);
        }

        FrameworkElement BuildSettings()
        {
            var v = new StackPanel { Margin = new Thickness(2, 0, 10, 0) };
            v.Children.Add(U.Head("Micrófono"));
            cbDev = new ComboBox();
            cbDev.SelectionChanged += (_, _) => { if (cbDev.SelectedItem is ComboBoxItem i && !loadingDevices) { Cfg.Device = i.Tag as string; Save(); OpenStream(); } };
            var rf = U.Btn("↻", () => { LoadDevices(); OpenStream(); }, null, "Buscar micrófonos");
            rf.Width = 44;
            v.Children.Add(U.Row(8, "* a", cbDev, rf));
            v.Children.Add(U.Head("Canales"));
            cbCh = U.Combo(new (string, object)[] { ("Mono", 1), ("Estéreo", 2) }, Cfg.Channels, t => { Cfg.Channels = (int)t; Save(); OpenStream(); });
            v.Children.Add(cbCh);
            v.Children.Add(U.Head("Formato de grabación"));
            cbFmt = U.Combo(Formats.All.Select(f => (f, (object)f)), Formats.All.Contains(Cfg.Format) ? Cfg.Format : "WAV 24 bits", t => { Cfg.Format = (string)t; Save(); });
            v.Children.Add(cbFmt);
            v.Children.Add(U.Head("Carpeta de grabaciones"));
            folderLbl = U.Muted_(Cfg.Folder, 12);
            folderLbl.VerticalAlignment = VerticalAlignment.Center;
            v.Children.Add(U.Row(8, "* a", folderLbl, U.Btn("Cambiar", PickFolder)));
            v.Children.Add(U.Head("Al empezar a grabar"));
            cbCd = U.Combo(new (string, object)[] { ("Empezar al instante", 0), ("Cuenta atrás de 3 s", 3), ("Cuenta atrás de 5 s", 5) }, Cfg.Countdown, t => { Cfg.Countdown = (int)t; Save(); });
            v.Children.Add(cbCd);
            v.Children.Add(U.Head("Comportamiento"));
            var c1 = U.Check("Mostrar el nivel del micrófono antes de grabar", Cfg.Preview, b => { Cfg.Preview = b; Save(); OpenStream(); });
            var c2 = U.Check("Mejorar automáticamente al terminar", Cfg.AutoEnhance, b => { Cfg.AutoEnhance = b; Save(); });
            var c3 = U.Check("Al cerrar la ventana, seguir abierto junto al reloj", Cfg.TrayOnClose, b => { Cfg.TrayOnClose = b; Save(); });
            var c4 = U.Check("Atajos globales: funcionan desde cualquier programa", Cfg.GlobalHotkeys, b => { Cfg.GlobalHotkeys = b; Save(); RegisterHotkeys(); });
            v.Children.Add(U.V(10, c1, c2, c3, c4));
            v.Children.Add(U.Head("Atajos"));
            v.Children.Add(U.Muted_("Desde cualquier programa:\nCtrl+Alt+R grabar o detener\nCtrl+Alt+P pausar\nCtrl+Alt+K añadir marcador\n\nDentro de Voxa:\nCtrl+R grabar   Ctrl+P pausar   M marcador   Espacio reproducir   F11 pantalla completa", 12));
            return U.Scroll(v);
        }

        // ───────────── navegación
        public void Go(int i)
        {
            if (going) return;
            going = true;
            try
            {
                if (i != 3 && Studio.Busy) Studio.Pause();
                if (i != 3 && fullscreen) ToggleFullscreen();
                if (i != 5 && Page == 5) Editor.Pause();
                if (i == 2 || i == 3) Studio.EnsureBuilt();
                for (int k = 0; k < pages.Count; k++) pages[k].Visibility = k == i ? Visibility.Visible : Visibility.Collapsed;
                modeTabs[i].IsChecked = true;
                Page = i;
                if (i == 3) Studio.OnShown();
                if (i == 5) Editor.OnShown();
            }
            finally { going = false; }
        }

        public void ToggleFullscreen()
        {
            if (fullscreen)
            {
                fullscreen = false;
                WindowStyle = prevStyle; WindowState = WindowState.Normal; WindowState = prevState;
                topbar.Visibility = Visibility.Visible;
                Studio.SetFullscreen(false);
            }
            else
            {
                if (Page != 3) Go(3);
                fullscreen = true;
                prevState = WindowState; prevStyle = WindowStyle;
                WindowStyle = WindowStyle.None; WindowState = WindowState.Normal; WindowState = WindowState.Maximized;
                topbar.Visibility = Visibility.Collapsed;
                Studio.SetFullscreen(true);
            }
        }

        void OnKey(object s, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            if (mods == ModifierKeys.Control && key == Key.R) { ToggleRecord(); e.Handled = true; return; }
            if (mods == ModifierKeys.Control && key == Key.P) { TogglePause(); e.Handled = true; return; }
            if (key == Key.F11) { ToggleFullscreen(); e.Handled = true; return; }
            if (key == Key.Escape && fullscreen) { ToggleFullscreen(); e.Handled = true; return; }
            var fe = Keyboard.FocusedElement;
            if (fe is TextBox || fe is ComboBox || fe is ComboBoxItem) return;
            if (Page == 0)
            {
                if (key == Key.Space && mods == ModifierKeys.None) { TogglePlay(); e.Handled = true; }
                else if (key == Key.M && mods == ModifierKeys.None) { AddMarker(); e.Handled = true; }
            }
            else if (Page == 3) e.Handled = Studio.HandleKey(key, mods);
            else if (Page == 5) e.Handled = Editor.HandleKey(key, mods);
        }

        // ───────────── estado y medidores
        public void Status(string text, bool err = false)
        {
            statusLbl.Text = text;
            statusLbl.Foreground = U.Br(err ? U.Orange : U.Muted);
            Studio?.Note(text, err);
        }

        void Chip()
        {
            string name = Cfg.Device == null ? "Micrófono predeterminado" : Devices.NameOf(Cfg.Device);
            if (name.Length > 34) name = name[..34] + "…";
            chip.Text = $"{name}   {Rec.Rate / 1000.0:0.#} kHz   {(Cfg.Channels == 1 ? "Mono" : "Estéreo")}";
        }

        bool loadingDevices;
        void LoadDevices()
        {
            loadingDevices = true;
            cbDev.Items.Clear();
            cbDev.Items.Add(new ComboBoxItem { Content = "Predeterminado del sistema", Tag = null });
            foreach (var d in Devices.Inputs()) cbDev.Items.Add(new ComboBoxItem { Content = d.Name, Tag = d.Id });
            cbDev.SelectedItem = cbDev.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == Cfg.Device) ?? cbDev.Items[0];
            loadingDevices = false;
        }

        public void OpenStream()
        {
            if (Rec.Writing) return;
            bool wasMon = Mon.Active;
            if (!Cfg.Preview && !wasMon && !Studio.NeedsMic) { Rec.Close(); Chip(); return; }
            try
            {
                Rec.OpenStream(Cfg.Device, Cfg.Channels);
                if (wasMon) Mon.Start(Rec.Rate);
                if (!Rec.Writing) Status("Listo para grabar");
            }
            catch (Exception ex)
            {
                StopMonitor();
                Rec.Close();
                Status("No se pudo abrir el micrófono: " + ex.Message, true);
            }
            Chip();
        }

        public bool EnsureStream()
        {
            if (Rec.Open) return true;
            try { Rec.OpenStream(Cfg.Device, Cfg.Channels); Chip(); return true; }
            catch (Exception ex) { Status("No se pudo abrir el micrófono: " + ex.Message, true); return false; }
        }

        void Tick()
        {
            var vals = new List<float>();
            while (Rec.Peaks.TryDequeue(out var v)) vals.Add(v);
            if (!Rec.Open) vals.Add(0);
            if (Page == 0)
            {
                if (vals.Count > 0) live.Push(vals);
                meter.Feed(Rec.Open ? Rec.PeakLvl : 0, Environment.TickCount64 / 1000.0 - Rec.LastClip < 1.5);
            }
            if (Rec.Writing)
            {
                timerLbl.Text = U.Time(Rec.Seconds);
                int mc = Rec.MarksCount;
                markCount.Text = mc == 0 ? "" : mc == 1 ? "1 marcador" : $"{mc} marcadores";
            }
            if (Player.Buf != null && Page == 0)
            {
                pwave.Pos = Player.Pos;
                pwave.InvalidateVisual();
                playTime.Text = $"{U.Short(Player.Pos / (double)Player.Buf.Rate)} / {U.Short(Player.Duration)}";
            }
            if (Page == 5) Editor.Tick();
        }

        // ───────────── escucha y ganancia
        void MonVol(int v)
        {
            Mon.Vol = (float)(Math.Pow(v / 100.0, 2) * 2);
            monVal.Text = $"{v} %";
            Cfg.MonVol = v; Save();
        }

        void GainChanged(int v)
        {
            gainVal.Text = $"{v:+0;-0;0} dB";
            Rec.Gain = Dsp.Db2Lin(v);
            Cfg.InGain = v; Save();
        }

        void ToggleMonitor(bool on)
        {
            if (on)
            {
                try
                {
                    if (!EnsureStream()) { btnMon.IsChecked = false; return; }
                    Mon.Start(Rec.Rate);
                    monHint.Visibility = Visibility.Visible;
                    Status("Te estás escuchando en vivo");
                }
                catch (Exception ex) { btnMon.IsChecked = false; Status("No se pudo activar la escucha: " + ex.Message, true); }
            }
            else StopMonitor();
        }

        void StopMonitor()
        {
            Mon.Stop();
            if (btnMon.IsChecked == true) btnMon.IsChecked = false;
            monHint.Visibility = Visibility.Collapsed;
            if (!Rec.Writing && !Cfg.Preview && !Studio.NeedsMic) Rec.Close();
        }

        // ───────────── grabación
        public void ToggleRecord()
        {
            if (countLeft > 0) { countTimer.Stop(); countLeft = 0; Status("Cuenta atrás cancelada"); return; }
            if (Rec.Writing) { _ = StopRecording(); return; }
            if (Cfg.Countdown > 0)
            {
                Player.Stop(); PlayUi(false);
                countLeft = Cfg.Countdown;
                Status($"Empieza en {countLeft}…");
                countTimer.Start();
            }
            else StartRecording();
        }

        void CountTick()
        {
            countLeft--;
            if (countLeft <= 0) { countTimer.Stop(); countLeft = 0; StartRecording(); }
            else Status($"Empieza en {countLeft}…");
        }

        public bool StartRecording(string prefix = null)
        {
            Player.Pause(); PlayUi(false);
            try
            {
                if (!Rec.Open) Rec.OpenStream(Cfg.Device, Cfg.Channels);
                Directory.CreateDirectory(Cfg.Folder);
                string stamp = DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss");
                string clean = new string((prefix ?? "").Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim(' ', '.');
                if (clean.Length > 60) clean = clean[..60];
                string name = clean.Length > 0 ? $"{clean} {stamp}" : $"Grabación {stamp}";
                string fmt = Formats.All.Contains(Cfg.Format) ? Cfg.Format : "WAV 24 bits";
                string path = AudioIO.FreePath(Path.Combine(Cfg.Folder, name + (Formats.IsMp3(fmt) ? ".mp3" : ".wav")));
                Rec.Begin(path, fmt);
            }
            catch (Exception ex) { Status("No se pudo empezar a grabar: " + ex.Message, true); return false; }
            recBtn.State = "rec";
            btnPause.IsEnabled = btnDiscard.IsEnabled = btnMark.IsEnabled = true;
            markCount.Text = "";
            Status("Grabando…");
            TrayState();
            if (!IsVisible) tray.ShowBalloonTip(1500, "Voxa", "Grabando. Ctrl+Alt+R para detener.", WF.ToolTipIcon.None);
            Chip();
            return true;
        }

        public void TogglePause()
        {
            if (!Rec.Writing) return;
            Rec.Paused = !Rec.Paused;
            btnPause.Content = Rec.Paused ? "▶" : "❚❚";
            recBtn.State = Rec.Paused ? "paused" : "rec";
            Status(Rec.Paused ? "En pausa" : "Grabando…");
            TrayState();
        }

        public void SetPaused(bool on) { if (Rec.Writing && Rec.Paused != on) TogglePause(); }

        void EndUi()
        {
            recBtn.State = "idle";
            btnPause.Content = "❚❚";
            btnPause.IsEnabled = btnDiscard.IsEnabled = btnMark.IsEnabled = false;
            timerLbl.Text = "00:00.0";
            if (!Cfg.Preview && !Mon.Active && !Studio.NeedsMic) Rec.Close();
            TrayState();
        }

        public async Task<string> StopRecording()
        {
            if (!Rec.Writing) return null;
            int marks = Rec.Marks.Count;
            Status(Formats.IsMp3(Cfg.Format) ? "Guardando MP3…" : "Guardando…");
            string path;
            try { path = await Task.Run(Rec.Finish); }
            catch (Exception ex) { EndUi(); Status("No se pudo guardar: " + ex.Message, true); return null; }
            EndUi();
            if (Rec.Error != null) Status(Rec.Error, true);
            else Status($"Guardado: {Path.GetFileName(path)}" + (marks > 0 ? $"  ({marks} {(marks == 1 ? "marcador" : "marcadores")})" : ""));
            if (!IsVisible) tray.ShowBalloonTip(1500, "Voxa", "Grabación guardada: " + Path.GetFileName(path), WF.ToolTipIcon.None);
            RefreshLibrary(path);
            if (Cfg.AutoEnhance) EnhanceFile(path);
            return path;
        }

        async void Discard()
        {
            if (!Rec.Writing) return;
            var path = await Task.Run(Rec.Finish);
            EndUi();
            foreach (var p in Markers.Companions(path).Append(path)) { try { File.Delete(p); } catch { } }
            Status("Grabación descartada");
        }

        public void AddMarker()
        {
            if (Rec.Writing)
            {
                Rec.AddMark();
                Status($"Marcador en {U.Short(Rec.Seconds)}");
                if (!IsVisible) tray.ShowBalloonTip(800, "Voxa", $"Marcador en {U.Short(Rec.Seconds)}", WF.ToolTipIcon.None);
                return;
            }
            if (Page == 0 && Player.Buf != null && selPath != null)
            {
                var m = Markers.Load(selPath);
                m.Add(new Marker { T = Player.Pos / (double)Player.Buf.Rate });
                Markers.Save(selPath, m);
                pwave.Marks = m; pwave.InvalidateVisual();
                Status($"Marcador añadido en {U.Short(Player.Pos / (double)Player.Buf.Rate)}");
                RefreshLibrary(selPath, keepPlayer: true);
            }
        }

        // ───────────── biblioteca
        static readonly string[] Exts = { ".wav", ".mp3" };

        double DurationOf(string f)
        {
            var t = File.GetLastWriteTimeUtc(f);
            if (durCache.TryGetValue(f, out var c) && c.t == t) return c.dur;
            double d = 0;
            try
            {
                if (f.EndsWith(".wav", StringComparison.OrdinalIgnoreCase)) { using var r = new WaveFileReader(f); d = r.TotalTime.TotalSeconds; }
                else { using var r = new MediaFoundationReader(f); d = r.TotalTime.TotalSeconds; }
            }
            catch { d = -1; }
            durCache[f] = (t, d);
            return d;
        }

        public void RefreshLibrary(string select = null, bool keepPlayer = false)
        {
            select ??= selPath;
            libList.Children.Clear();
            List<FileInfo> files = new();
            try
            {
                if (Directory.Exists(Cfg.Folder))
                    files = new DirectoryInfo(Cfg.Folder).GetFiles().Where(f => Exts.Contains(f.Extension.ToLowerInvariant()) && !f.Name.StartsWith("."))
                        .OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            }
            catch { }
            Border toSelect = null;
            foreach (var f in files)
            {
                double dur = DurationOf(f.FullName);
                int nm = Markers.Load(f.FullName).Count;
                var meta = $"{(dur < 0 ? "—" : U.Short(dur))}     {f.Extension.TrimStart('.').ToUpperInvariant()}     {U.Size(f.Length)}" + (nm > 0 ? $"     {nm} {(nm == 1 ? "marcador" : "marcadores")}" : "");
                var name = U.T(Path.GetFileNameWithoutExtension(f.Name), 13.5, null, FontWeights.SemiBold);
                name.TextTrimming = TextTrimming.CharacterEllipsis;
                Border row = null;
                string path = f.FullName;
                row = U.ListRow(U.V(3, name, U.Muted_(meta, 12, false)), () => Select(row, path), () => { Select(row, path); TogglePlay(true); });
                libList.Children.Add(row);
                if (string.Equals(path, select, StringComparison.OrdinalIgnoreCase)) toSelect = row;
            }
            emptyLbl.Visibility = files.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (files.Count == 0) { selPath = null; selRow = null; Player.Unload(); pwave.SetBuf(null); pwave.Marks = new(); return; }
            toSelect ??= (Border)libList.Children[0];
            string selP = files[libList.Children.IndexOf(toSelect)].FullName;
            if (keepPlayer && string.Equals(selP, selPath, StringComparison.OrdinalIgnoreCase)) { MarkRow(toSelect); return; }
            Select(toSelect, selP);
        }

        void MarkRow(Border row)
        {
            if (selRow != null) { U.SetRowSelected(selRow, false); selRow.BorderThickness = new Thickness(0); }
            selRow = row;
            U.SetRowSelected(row, true);
            row.BorderThickness = new Thickness(3, 0, 0, 0);
            row.BorderBrush = (Brush)FindResource("GoldGrad");
        }

        async void Select(Border row, string path)
        {
            MarkRow(row);
            if (string.Equals(path, selPath, StringComparison.OrdinalIgnoreCase) && Player.Buf != null) return;
            selPath = path;
            Player.Stop(); PlayUi(false);
            lufsLbl.Text = "Mide el volumen de la grabación seleccionada.";
            try
            {
                var buf = await Task.Run(() => AudioIO.Read(path));
                if (selPath != path) return;
                Player.Load(buf, path);
                pwave.SetBuf(buf);
                pwave.Marks = Markers.Load(path);
                playTime.Text = $"0:00 / {U.Short(buf.Duration)}";
            }
            catch (Exception ex) { Player.Unload(); pwave.SetBuf(null); Status("No se pudo abrir el archivo: " + ex.Message, true); }
        }

        public void TogglePlay(bool restart = false)
        {
            if (Rec.Writing || Player.Buf == null) return;
            if (Player.Playing && !restart) { Player.Pause(); PlayUi(false); return; }
            try { Player.Play(restart ? 0 : -1); PlayUi(true); }
            catch (Exception ex) { Status("No se pudo reproducir: " + ex.Message, true); }
        }

        void PlayUi(bool on) { if (btnPlay != null) btnPlay.Content = on ? "❚❚  Pausar" : "▶  Reproducir"; }

        public void SelectAndPlay(string path)
        {
            Go(0);
            RefreshLibrary(path);
            Dispatcher.BeginInvoke(async () => { for (int i = 0; i < 40 && Player.Path != path; i++) await Task.Delay(50); TogglePlay(true); });
        }

        void MovePath(string from, string to)
        {
            File.Move(from, to);
            foreach (var (a, b) in Markers.Companions(from).Zip(Markers.Companions(to)))
                if (File.Exists(a)) { try { File.Move(a, b); } catch { } }
        }

        void Rename()
        {
            if (selPath == null) return;
            var stem = Path.GetFileNameWithoutExtension(selPath);
            var nn = Dialogs.Ask(this, "Renombrar", "Nuevo nombre:", stem);
            if (nn == null) return;
            nn = new string(nn.Where(c => !Path.GetInvalidFileNameChars().Contains(c)).ToArray()).Trim();
            if (nn.Length == 0 || nn == stem) return;
            var dest = Path.Combine(Path.GetDirectoryName(selPath), nn + Path.GetExtension(selPath));
            if (File.Exists(dest)) { Status("Ya existe un archivo con ese nombre", true); return; }
            try { Player.Stop(); MovePath(selPath, dest); selPath = null; RefreshLibrary(dest); }
            catch (Exception ex) { Status("No se pudo renombrar: " + ex.Message, true); }
        }

        void Delete()
        {
            if (selPath == null) return;
            if (!Dialogs.Confirm(this, "Eliminar grabación", $"¿Eliminar «{Path.GetFileNameWithoutExtension(selPath)}»? No se puede deshacer.", "Eliminar")) return;
            Player.Unload();
            try { foreach (var p in Markers.Companions(selPath).Append(selPath)) if (File.Exists(p)) File.Delete(p); }
            catch (Exception ex) { Status("No se pudo eliminar: " + ex.Message, true); }
            selPath = null;
            RefreshLibrary();
        }

        public void OpenFolder()
        {
            try { Directory.CreateDirectory(Cfg.Folder); System.Diagnostics.Process.Start("explorer.exe", Cfg.Folder); } catch { }
        }

        void PickFolder()
        {
            var d = new Microsoft.Win32.OpenFolderDialog { Title = "Carpeta de grabaciones", InitialDirectory = Directory.Exists(Cfg.Folder) ? Cfg.Folder : null };
            if (d.ShowDialog(this) == true)
            {
                Cfg.Folder = d.FolderName; folderLbl.Text = d.FolderName; Save();
                selPath = null; RefreshLibrary();
            }
        }

        public void OpenEditor(string path) { Go(5); Editor.Load(path); }

        // ───────────── mejorar, volumen, MP3
        public static void WriteLike(string src, string dest, AudioBuf b)
        {
            if (dest.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) Mp3.Write(dest, b, Mp3.KbpsOf(src));
            else AudioIO.WriteWav(dest, b, File.Exists(src) && src.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ? AudioIO.BitsOf(src) : 24);
        }

        public async void EnhanceFile(string path)
        {
            btnFx.IsEnabled = false; btnFx.Content = "Mejorando…";
            Status("Mejorando audio…");
            var opts = Cfg.Fx;
            try
            {
                var (outPath, lufs) = await Task.Run(() =>
                {
                    var b = AudioIO.Read(path);
                    var y = Dsp.Process(b, opts);
                    var dest = AudioIO.FreePath(Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path) + "_mejorado" + Path.GetExtension(path)));
                    WriteLike(path, dest, y);
                    if (!opts.Tr) Markers.Save(dest, Markers.Load(path));
                    return (dest, Dsp.Lufs(y));
                });
                Status($"Listo: {Path.GetFileName(outPath)}" + (double.IsInfinity(lufs) ? "" : $"  ({lufs:0.0} LUFS)"));
                RefreshLibrary(outPath);
            }
            catch (Exception ex) { Status("No se pudo mejorar: " + ex.Message, true); }
            finally { btnFx.IsEnabled = true; btnFx.Content = "Mejorar la grabación seleccionada"; }
        }

        async void MeasureLufs()
        {
            var b = Player.Buf;
            if (b == null) { lufsLbl.Text = "Elige una grabación primero."; return; }
            lufsLbl.Text = "Midiendo…";
            double l = await Task.Run(() => Dsp.Lufs(b));
            double pk = Dsp.Lin2Db(b.Peak());
            lufsLbl.Text = double.IsInfinity(l) ? "Demasiado corta o en silencio." :
                $"{l:0.0} LUFS, pico {pk:0.0} dB. " + (Math.Abs(l + 14) <= 1 ? "Listo para YouTube." : l < -14 ? $"Le faltan {-14 - l:0.0} dB para YouTube." : $"Sobran {l + 14:0.0} dB para YouTube.");
        }

        async void ExportMp3()
        {
            if (selPath == null) { Status("Elige una grabación en la lista", true); return; }
            if (selPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) { Status("Esta grabación ya es MP3"); return; }
            Status("Creando MP3…");
            var src = selPath;
            try
            {
                var dest = await Task.Run(() =>
                {
                    var d = AudioIO.FreePath(Path.ChangeExtension(src, ".mp3"));
                    Mp3.Write(d, AudioIO.Read(src), 192);
                    Markers.Save(d, Markers.Load(src));
                    return d;
                });
                Status("MP3 creado: " + Path.GetFileName(dest));
                RefreshLibrary(dest);
            }
            catch (Exception ex) { Status("No se pudo crear el MP3: " + ex.Message, true); }
        }

        // ───────────── bandeja y atajos globales
        void SetupTray()
        {
            try { iconIdle = SD.Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { iconIdle = SD.SystemIcons.Application; }
            try
            {
                using var bmp = new SD.Bitmap(32, 32);
                using (var g = SD.Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SD.Drawing2D.SmoothingMode.AntiAlias;
                    g.DrawIcon(iconIdle, new SD.Rectangle(0, 0, 32, 32));
                    g.FillEllipse(new SD.SolidBrush(SD.Color.FromArgb(10, 11, 14)), 17, 17, 15, 15);
                    g.FillEllipse(new SD.SolidBrush(SD.Color.FromArgb(255, 74, 74)), 19, 19, 11, 11);
                }
                iconRec = SD.Icon.FromHandle(bmp.GetHicon());
            }
            catch { iconRec = iconIdle; }
            var menu = new WF.ContextMenuStrip { ShowImageMargin = false };
            menu.Items.Add("Abrir Voxa", null, (_, _) => ShowFromTray());
            miRec = new WF.ToolStripMenuItem("Grabar   Ctrl+Alt+R", null, (_, _) => Dispatcher.Invoke(ToggleRecord));
            miPause = new WF.ToolStripMenuItem("Pausar   Ctrl+Alt+P", null, (_, _) => Dispatcher.Invoke(TogglePause)) { Enabled = false };
            menu.Items.Add(miRec);
            menu.Items.Add(miPause);
            menu.Items.Add("Añadir marcador   Ctrl+Alt+K", null, (_, _) => Dispatcher.Invoke(AddMarker));
            menu.Items.Add(new WF.ToolStripSeparator());
            menu.Items.Add("Salir", null, (_, _) => Dispatcher.Invoke(ExitApp));
            tray = new WF.NotifyIcon { Icon = iconIdle, Text = "Voxa", Visible = true, ContextMenuStrip = menu };
            tray.DoubleClick += (_, _) => ShowFromTray();
        }

        void TrayState()
        {
            if (tray == null) return;
            tray.Icon = Rec.Writing ? iconRec : iconIdle;
            tray.Text = Rec.Writing ? (Rec.Paused ? "Voxa: en pausa" : "Voxa: grabando") : "Voxa";
            miRec.Text = Rec.Writing ? "Detener   Ctrl+Alt+R" : "Grabar   Ctrl+Alt+R";
            miPause.Enabled = Rec.Writing;
            miPause.Text = Rec.Paused ? "Reanudar   Ctrl+Alt+P" : "Pausar   Ctrl+Alt+P";
        }

        public void ShowFromTray()
        {
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate();
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        const uint MOD_ALT = 1, MOD_CONTROL = 2, MOD_NOREPEAT = 0x4000;

        void RegisterHotkeys()
        {
            if (hwnd == null) return;
            var h = hwnd.Handle;
            for (int i = 1; i <= 3; i++) UnregisterHotKey(h, i);
            if (!Cfg.GlobalHotkeys) return;
            var failed = new List<string>();
            foreach (var (id, vk, name) in new[] { (1, 0x52u, "Ctrl+Alt+R"), (2, 0x50u, "Ctrl+Alt+P"), (3, 0x4Bu, "Ctrl+Alt+K") })
                if (!RegisterHotKey(h, id, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, vk)) failed.Add(name);
            if (failed.Count > 0) Status("Otro programa ya usa " + string.Join(", ", failed) + "; ese atajo global no estará disponible.", true);
        }

        IntPtr WndProc(IntPtr h, int msg, IntPtr w, IntPtr l, ref bool handled)
        {
            if (msg == 0x0312)
            {
                switch (w.ToInt32())
                {
                    case 1: ToggleRecord(); break;
                    case 2: TogglePause(); break;
                    case 3: AddMarker(); break;
                }
                handled = true;
            }
            return IntPtr.Zero;
        }

        void OnClosing(object s, System.ComponentModel.CancelEventArgs e)
        {
            if (!exiting && Cfg.TrayOnClose)
            {
                e.Cancel = true;
                if (fullscreen) ToggleFullscreen();
                Hide();
                if (!trayTipShown)
                {
                    tray.ShowBalloonTip(3000, "Voxa sigue abierto", "Está junto al reloj. Ctrl+Alt+R graba desde cualquier programa. Para cerrarlo del todo: clic derecho en el icono y Salir.", WF.ToolTipIcon.None);
                    trayTipShown = true;
                }
                return;
            }
            Cleanup();
        }

        public void ExitApp()
        {
            exiting = true;
            Close();
        }

        void Cleanup()
        {
            try { Studio.Pause(); Studio.CloseTakeSync(); } catch { }
            try { if (Rec.Writing) Rec.Finish(); } catch { }
            Mon.Stop(); Rec.Close(); Player.Stop();
            try { if (hwnd != null) for (int i = 1; i <= 3; i++) UnregisterHotKey(hwnd.Handle, i); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            Save();
            Application.Current.Shutdown();
        }
    }
}
