using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Threading;
using Voxa.Core;
using Voxa.Ui;

namespace Voxa
{
    /// <summary>Guion, análisis, teleprompter con grabación de tomas, e informe.</summary>
    public sealed class Studio
    {
        readonly MainWindow h;
        Config Cfg => h.Cfg;
        public FrameworkElement PageScript, PageAnalysis, PagePrompter, PageReport;

        Script sc;
        bool dirty = true;
        public bool Playing { get; private set; }
        int count;
        public bool Busy => Playing || count > 0;
        double t, rate;
        readonly Stopwatch clock = Stopwatch.StartNew();
        double last;
        bool took;
        string lastTake;
        int worst;
        double calT;

        // medición
        Dictionary<int, double> marks = new(), markRec = new();
        Dictionary<int, double[]> segRec = new();
        int markPtr, prevSeg = -1;
        double? lastLag;
        double speech, sil, silStart, nf;
        bool silMarked;

        // controles
        TextBox ed, dur, newName;
        TextBlock cnt, durHint, aTitle, aVerdictTxt, timeLbl, rateLbl, note, rTitle, rSub, rTake;
        Border aVerdict;
        UniformGrid aKpis, rKpis;
        StackPanel aList, aTips, rList, rFix;
        ComboBox cbWho, cbLead;
        Slider slWpm, slFs, slRate;
        TextBlock wpmLbl;
        Button btnCal, btnPlay, btnListen, btnEnh, btnEdit;
        ToggleButton btnMir, btnRecRead, btnVad;
        PrompterView view;
        LevelMeter meter;
        DispatcherTimer timer, cdTimer, deb;

        public Studio(MainWindow host)
        {
            h = host;
            rate = Cfg.Rate;
            Reset();
            PageScript = BuildScript();
            PageAnalysis = BuildAnalysis();
            PagePrompter = BuildPrompter();
            PageReport = BuildReport();
            DrawProfiles();
            Hint();
            timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
            timer.Tick += (_, _) => Tick();
            timer.Start();
            cdTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            cdTimer.Tick += (_, _) => CdTick();
        }

        public bool NeedsMic => PagePrompter != null && PagePrompter.IsVisible && btnVad?.IsChecked == true;

        void Reset()
        {
            t = 0; marks = new(); markRec = new(); segRec = new(); markPtr = 0; prevSeg = -1; lastLag = null;
            speech = sil = silStart = 0; silMarked = true; nf = Dsp.Db2Lin(-60);
        }

        Profile Prof => Cfg.Profiles[Cfg.CurProfile];

        // ───────────── Guion
        FrameworkElement BuildScript()
        {
            ed = new TextBox { Style = (Style)Application.Current.FindResource("EditorBox"), Text = Cfg.Script, MaxLength = 200000 };
            deb = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            deb.Tick += (_, _) => { deb.Stop(); Cfg.Script = ed.Text; dirty = true; Hint(); h.Save(); };
            ed.TextChanged += (_, _) => { deb.Stop(); deb.Start(); };
            cnt = U.T("", 12.5, U.Muted); cnt.VerticalAlignment = VerticalAlignment.Center;
            var row = U.Row(8, "a a a * a", U.Btn("Abrir guion…", OpenScript, null, "Archivos .txt, .srt o .vtt"), U.Btn("Guardar guion…", SaveScript),
                            U.Btn("Borrar", () => { ed.Clear(); ed.Focus(); }), null, cnt);
            row.Margin = new Thickness(0, 10, 0, 0);
            var left = U.Rows("* a", ed, row);

            var v = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
            v.Children.Add(U.Head("Duración objetivo"));
            dur = new TextBox { Text = Cfg.Dur, ToolTip = "mm:ss. Vacío = automático" };
            dur.TextChanged += (_, _) => { Cfg.Dur = dur.Text; dirty = true; Hint(); h.Save(); };
            v.Children.Add(U.Hint(dur, "mm:ss   (vacío = automático)"));
            durHint = U.Muted_("", 12); durHint.Margin = new Thickness(0, 6, 0, 6);
            v.Children.Add(durHint);
            v.Children.Add(U.Row(8, "* *", U.Btn("Usar tiempos del SRT", UseSrt), U.Btn("Mi ritmo natural", UseNat)));
            v.Children.Add(U.Head("Quién lee"));
            cbWho = new ComboBox();
            cbWho.SelectionChanged += (_, _) => { if (!drawing && cbWho.SelectedIndex >= 0) { Cfg.CurProfile = cbWho.SelectedIndex; DrawProfiles(); } };
            v.Children.Add(cbWho);
            newName = new TextBox { ToolTip = "Nombre de otra persona" };
            newName.KeyDown += (_, e) => { if (e.Key == Key.Enter) AddProfile(); };
            var addRow = U.Row(8, "* a", U.Hint(newName, "Nombre de otra persona"), U.Btn("Agregar lector", AddProfile));
            addRow.Margin = new Thickness(0, 8, 0, 0);
            v.Children.Add(addRow);
            v.Children.Add(U.Head("Ritmo cómodo"));
            wpmLbl = U.T("", 12.5, U.Muted); wpmLbl.Width = 64; wpmLbl.TextAlignment = TextAlignment.Right; wpmLbl.VerticalAlignment = VerticalAlignment.Center;
            slWpm = U.Slide(80, 260, Prof.Wpm, x => { if (drawing) return; Prof.Wpm = (int)x; DrawProfiles(); }, 5);
            v.Children.Add(U.Row(10, "* a", slWpm, wpmLbl));
            v.Children.Add(U.Muted_("¿No lo sabes? Pulsa «Empezar calibración», lee este párrafo en voz alta a tu ritmo normal y pulsa «Terminé».", 12));
            var quote = U.Card(U.T(Script.CalText, 13, null, null, true), 12, new Thickness(12), U.Panel2);
            quote.Margin = new Thickness(0, 8, 0, 8);
            v.Children.Add(quote);
            btnCal = U.Btn("Empezar calibración", Calibrate);
            v.Children.Add(btnCal);
            v.Children.Add(U.Head("Cuenta atrás al empezar"));
            cbLead = U.Combo(new (string, object)[] { ("3 segundos", 3), ("5 segundos", 5), ("Sin cuenta atrás", 0) }, Cfg.Lead, x => { Cfg.Lead = (int)x; h.Save(); });
            v.Children.Add(cbLead);
            var analyze = U.Btn("Analizar guion", () => h.Go(2), "Primary");
            analyze.Margin = new Thickness(0, 12, 0, 0);
            var side = U.Card(U.Rows("* a", U.Scroll(v), analyze), 22, new Thickness(18));
            return U.Row(24, "* 400", left, side);
        }

        void Hint()
        {
            var (srt, list) = Script.Parse(ed.Text);
            int n = Script.CountWords(list);
            cnt.Text = $"{ed.Text.Length:N0} caracteres     {n} palabras     {list.Count} frases" + (srt ? "     formato SRT" : "");
            double tt = Script.ParseTime(dur.Text);
            durHint.Text = tt > 0 ? $"Necesitas {Math.Round(n / tt * 60)} palabras por minuto." : "Si lo dejas vacío se usan los tiempos del SRT o tu ritmo natural.";
        }

        void UseSrt() { var (srt, l) = Script.Parse(ed.Text); if (srt && l.Count > 0) dur.Text = Script.Fmt(l[^1].b); }
        void UseNat() { var (_, l) = Script.Parse(ed.Text); dur.Text = Script.Fmt(Script.CountWords(l) / (double)Prof.Wpm * 60); }

        bool drawing;
        void DrawProfiles()
        {
            drawing = true;
            cbWho.Items.Clear();
            foreach (var p in Cfg.Profiles) cbWho.Items.Add(new ComboBoxItem { Content = $"{p.Name}     {p.Wpm} ppm" });
            cbWho.SelectedIndex = Cfg.CurProfile;
            slWpm.Value = Prof.Wpm;
            wpmLbl.Text = $"{Prof.Wpm} ppm";
            drawing = false;
            dirty = true;
            h.Save();
        }

        void AddProfile()
        {
            var n = newName.Text.Trim();
            if (n.Length == 0) return;
            Cfg.Profiles.Add(new Profile { Name = n, Wpm = 150 });
            Cfg.CurProfile = Cfg.Profiles.Count - 1;
            newName.Clear();
            DrawProfiles();
        }

        void Calibrate()
        {
            if (calT == 0)
            {
                calT = clock.Elapsed.TotalSeconds;
                btnCal.Content = "Terminé de leer";
                btnCal.Style = (Style)Application.Current.FindResource("Primary");
                return;
            }
            double s = clock.Elapsed.TotalSeconds - calT;
            calT = 0;
            btnCal.Content = "Empezar calibración";
            btnCal.Style = (Style)Application.Current.FindResource(typeof(Button));
            if (s > 3)
            {
                int w = (int)(Math.Round(Script.CalText.Split(' ').Length / s * 60 / 5) * 5);
                Prof.Wpm = Math.Clamp(w, 80, 260);
                DrawProfiles();
            }
        }

        void OpenScript()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Guiones (*.txt;*.srt;*.vtt;*.md)|*.txt;*.srt;*.vtt;*.md|Todos los archivos (*.*)|*.*" };
            if (Directory.Exists(Cfg.Folder)) d.InitialDirectory = Cfg.Folder;
            if (d.ShowDialog(h) != true) return;
            try
            {
                var txt = File.ReadAllText(d.FileName);
                ed.Text = txt.Length > 200000 ? txt[..200000] : txt;
                var ext = Path.GetExtension(d.FileName).ToLowerInvariant();
                if (ext == ".srt" || ext == ".vtt") dur.Text = "";
            }
            catch (Exception ex) { h.Status("No se pudo abrir el guion: " + ex.Message, true); }
        }

        void SaveScript()
        {
            var dir = Path.Combine(Cfg.Folder, "Guiones");
            try { Directory.CreateDirectory(dir); } catch { }
            var tmp = new Script(ed.Text, 150, 0);
            var d = new Microsoft.Win32.SaveFileDialog { InitialDirectory = dir, FileName = tmp.Title() + (tmp.Srt ? ".srt" : ".txt"), Filter = "Texto (*.txt)|*.txt|Subtítulos (*.srt)|*.srt" };
            if (d.ShowDialog(h) == true) { try { File.WriteAllText(d.FileName, ed.Text); } catch (Exception ex) { h.Status(ex.Message, true); } }
        }

        // ───────────── Análisis
        FrameworkElement BuildAnalysis()
        {
            aTitle = U.T("", 26, null, FontWeights.Light, true); aTitle.FontFamily = U.DisplayFont;
            aKpis = new UniformGrid { Rows = 1, Margin = new Thickness(0, 14, 0, 14) };
            aVerdictTxt = U.T("", 14, null, null, true);
            aVerdict = new Border { Child = aVerdictTxt, CornerRadius = new CornerRadius(10), Padding = new Thickness(16, 14, 16, 14), BorderThickness = new Thickness(4, 0, 0, 0), Margin = new Thickness(0, 0, 0, 14) };
            aList = new StackPanel();
            var leftHint = U.Muted_("La barra compara la velocidad que pide cada frase con tu ritmo cómodo; en rojo, las que van más rápido de lo que acostumbras. Doble clic en una frase para practicarla.", 12.5);
            leftHint.Margin = new Thickness(0, 0, 0, 10);
            var left = U.Rows("a *", leftHint, U.Scroll(aList));
            aTips = new StackPanel();
            var legend = U.Muted_("En el teleprompter verás · como pausa corta, ‖ como pausa larga, y las palabras subrayadas llevan énfasis.", 12);
            legend.Margin = new Thickness(0, 10, 0, 10);
            var side = U.Card(U.Rows("a * a a", U.Head("Indicaciones de lectura"), U.Scroll(aTips), legend, U.Btn("Ir al teleprompter", () => h.Go(3), "Primary")), 22, new Thickness(18));
            return U.Rows("a a a *", aTitle, aKpis, aVerdict, U.Row(24, "* 360", left, side));
        }

        public void EnsureBuilt() { if (dirty || sc == null) Build(); }

        void Build()
        {
            if (Busy) Pause();
            _ = CloseTake();
            Cfg.Script = ed.Text; h.Save();
            sc = new Script(Cfg.Script, Prof.Wpm, Script.ParseTime(Cfg.Dur));
            dirty = false;
            Reset();
            btnPlay.Content = "▶  Empezar";
            view.SetScript(sc);
            aList.Children.Clear(); aTips.Children.Clear();
            if (sc.Segs.Count == 0)
            {
                aTitle.Text = "Aún no hay guion";
                Kpis.Fill(aKpis, Array.Empty<Kpi>());
                aVerdictTxt.Text = "Escribe o pega tu guion en la pestaña Guion.";
                Verdict(aVerdict, U.Gold);
                return;
            }
            var a = sc.Analyze(Prof.Name);
            aTitle.Text = a.Title;
            Kpis.Fill(aKpis, a.Kpis);
            aVerdictTxt.Text = a.Verdict;
            Verdict(aVerdict, a.Bad ? U.Ember : U.Teal);
            for (int i = 0; i < a.Rows.Count; i++)
            {
                var r = a.Rows[i]; int si = i;
                var time = U.T(Script.Fmt(r.T0), 12, U.Muted); time.Margin = new Thickness(0, 2, 0, 0);
                var txt = U.V(4, U.T(r.Text, 14, null, null, true), U.T(r.Meta, 12, r.Fast ? U.Ember : U.Muted));
                var bar = new Grid { Height = 8, VerticalAlignment = VerticalAlignment.Center };
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.04, r.Frac), GridUnitType.Star) });
                bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Math.Max(0.0001, 1 - r.Frac), GridUnitType.Star) });
                var bg = new Border { Background = U.Br(U.Border_), CornerRadius = new CornerRadius(4) }; Grid.SetColumnSpan(bg, 2);
                var fill = new Border { Background = r.Fast ? U.Br(U.Ember) : (System.Windows.Media.Brush)Application.Current.FindResource("GoldGrad"), CornerRadius = new CornerRadius(4) };
                bar.Children.Add(bg); bar.Children.Add(fill);
                aList.Children.Add(U.ListRow(U.Row(14, "48 * 140", time, txt, bar), null, () => Practice(si)));
            }
            foreach (var tip in a.Tips) { var tb = U.T(tip, 13, null, null, true); tb.Margin = new Thickness(0, 0, 0, 12); aTips.Children.Add(tb); }
            Refresh();
        }

        static void Verdict(Border b, System.Windows.Media.Color c)
        {
            b.Background = U.Br(c, 30);
            b.BorderBrush = U.Br(c);
        }

        // ───────────── Teleprompter
        FrameworkElement BuildPrompter()
        {
            view = new PrompterView { Px = Cfg.FontSize, Mirror = Cfg.Mirror };
            view.SegClicked += SeekSeg;
            btnPlay = U.Btn("▶  Empezar", PlayToggle, "Primary", "Espacio");
            btnPlay.MinWidth = 130;
            timeLbl = U.T("0:00 / 0:00", 18, null, FontWeights.Light); timeLbl.VerticalAlignment = VerticalAlignment.Center;
            var r1 = U.Row(8, "a a a a a a * a", btnPlay,
                U.Btn("Repetir frase", () => SeekSeg(view.CurSeg), null, "R"),
                U.Btn("Anterior", () => SeekSeg(view.CurSeg - 1), null, "Flecha izquierda"),
                U.Btn("Siguiente", () => SeekSeg(view.CurSeg + 1), null, "Flecha derecha"),
                U.Btn("Desde el inicio", Restart, null, "Si estabas grabando, guarda la toma y empieza otra"),
                U.Btn("Terminar y corregir", Finish), null, timeLbl);
            r1.Margin = new Thickness(0, 12, 0, 0);

            slFs = U.Slide(24, 110, Cfg.FontSize, v => { view.SetPx(v); Cfg.FontSize = (int)v; h.Save(); });
            slFs.Width = 100;
            slRate = U.Slide(70, 130, Math.Round(rate * 100), v => { rate = v / 100; rateLbl.Text = $"{rate:0.00}×"; Cfg.Rate = rate; h.Save(); }, 5);
            slRate.Width = 100;
            rateLbl = U.T($"{rate:0.00}×", 12.5, U.Muted); rateLbl.Width = 44; rateLbl.VerticalAlignment = VerticalAlignment.Center;
            btnMir = U.Tog("Espejo", on => { view.Mirror = on; view.InvalidateVisual(); Cfg.Mirror = on; h.Save(); }, U.Teal, "Invierte el texto para teleprompters con cristal");
            btnMir.IsChecked = Cfg.Mirror;
            btnRecRead = U.Tog("Grabar mientras leo", on => { Cfg.RecRead = on; h.Save(); }, U.Rec, "Cada lectura se guarda como una toma, con sus subtítulos .srt");
            btnRecRead.IsChecked = Cfg.RecRead;
            btnVad = U.Tog("Detectar mis pausas", on => { Cfg.Vad = on; h.Save(); if (on) h.EnsureStream(); }, U.Teal, "Escucha el micrófono y marca el final de cada frase cuando haces una pausa");
            btnVad.IsChecked = Cfg.Vad;
            var full = U.Btn("Pantalla completa", h.ToggleFullscreen, null, "F11");
            meter = new LevelMeter { MaxWidth = 260, MinWidth = 120, VerticalAlignment = VerticalAlignment.Center };
            var lt = U.T("Tamaño", 12.5, U.Muted); lt.VerticalAlignment = VerticalAlignment.Center;
            var lv = U.T("Velocidad", 12.5, U.Muted); lv.VerticalAlignment = VerticalAlignment.Center;
            var r2 = U.Row(10, "a a a a a a a a a *", lt, slFs, lv, slRate, rateLbl, btnMir, btnRecRead, btnVad, full, meter);
            r2.Margin = new Thickness(0, 10, 0, 0);
            note = U.Muted_("Espacio pausa o sigue    R repite la frase    ← → cambia de frase    Enter marca que terminaste la frase    M marcador    Clic en una frase para saltar a ella    F11 pantalla completa", 12);
            note.Margin = new Thickness(0, 10, 0, 0);
            return U.Rows("* a a a", view, r1, r2, note);
        }

        public void Note(string text, bool err)
        {
            if (note == null || !PagePrompter.IsVisible) return;
            if (err) { note.Text = text; note.Foreground = U.Br(U.Orange); }
        }

        public void SetFullscreen(bool on) => note.Visibility = on ? Visibility.Collapsed : Visibility.Visible;

        public void OnShown() { view.Focus(); last = clock.Elapsed.TotalSeconds; if (btnVad.IsChecked == true) h.EnsureStream(); Refresh(); }

        public bool HandleKey(Key k, ModifierKeys m)
        {
            if (m != ModifierKeys.None) return false;
            switch (k)
            {
                case Key.Space: PlayToggle(); return true;
                case Key.R: SeekSeg(view.CurSeg); return true;
                case Key.Left: SeekSeg(view.CurSeg - 1); return true;
                case Key.Right: SeekSeg(view.CurSeg + 1); return true;
                case Key.Enter: Tap(); return true;
                case Key.M: h.AddMarker(); return true;
            }
            return false;
        }

        public void PlayToggle()
        {
            EnsureBuilt();
            if (count > 0) CancelCount();
            else if (Playing) Pause();
            else if (sc.Words.Count > 0) Start(t <= 0.01);
        }

        void Start(bool countdown)
        {
            int lead = countdown ? Cfg.Lead : 0;
            if (lead > 0)
            {
                count = lead; view.Countdown = lead;
                cdTimer.Start();
                btnPlay.Content = "Cancelar";
                view.InvalidateVisual();
            }
            else Go();
        }

        void CdTick()
        {
            count--; view.Countdown = count;
            if (count <= 0) { cdTimer.Stop(); Go(); }
            view.InvalidateVisual();
        }

        void CancelCount()
        {
            cdTimer.Stop(); count = 0; view.Countdown = 0;
            btnPlay.Content = t > 0 ? "▶  Seguir" : "▶  Empezar";
            view.InvalidateVisual();
        }

        void Go()
        {
            count = 0; view.Countdown = 0;
            var r = h.Rec;
            if (btnRecRead.IsChecked == true)
            {
                if (took && r.Writing) h.SetPaused(false);
                else if (!r.Writing && h.StartRecording("Toma " + sc.Title())) took = true;
            }
            if (btnVad.IsChecked == true) h.EnsureStream();
            Playing = true;
            last = clock.Elapsed.TotalSeconds;
            silMarked = true;
            btnPlay.Content = "❚❚  Pausa";
            view.Focus();
        }

        public void Pause()
        {
            if (count > 0) CancelCount();
            Playing = false;
            if (took && h.Rec.Writing) h.SetPaused(true);
            if (btnPlay != null) btnPlay.Content = t > 0 ? "▶  Seguir" : "▶  Empezar";
        }

        void SeekSeg(int si)
        {
            EnsureBuilt();
            if (sc.Segs.Count == 0) return;
            si = Math.Clamp(si, 0, sc.Segs.Count - 1);
            t = Math.Max(0, sc.Segs[si].T0 - 0.6);
            markPtr = si;
            foreach (var k in marks.Keys.Where(k => k >= si).ToList()) { marks.Remove(k); markRec.Remove(k); }
            prevSeg = -1; speech = 0; lastLag = null;
            view.CurSeg = -1;
            if (!Playing && count == 0) Start(false);
            Refresh();
        }

        async void Restart()
        {
            Pause();
            var take = await CloseTake();
            Reset();
            btnPlay.Content = "▶  Empezar";
            view.FocusAt(0, -1, true);
            Refresh();
            if (take != null) h.Status("Toma guardada: " + Path.GetFileName(take.Value.path));
        }

        void Tap() { if (Playing) Mark(NextMark(), t, RecTime()); }

        int NextMark()
        {
            int k = markPtr;
            if (k < view.CurSeg - 2) k = view.CurSeg - 1;
            return k;
        }

        double? RecTime() => took && h.Rec.Writing ? h.Rec.Seconds : null;

        void Mark(int k, double tm, double? rt)
        {
            if (sc == null || k >= sc.Segs.Count || k < 0) return;
            marks[k] = tm;
            if (rt.HasValue) markRec[k] = rt.Value;
            markPtr = k + 1;
            lastLag = tm - sc.Segs[k].T1;
        }

        void Vad(double dt)
        {
            var r = h.Rec;
            if (btnVad.IsChecked != true || !r.Open) return;
            double rms = r.Rms;
            nf = Math.Max(1e-5, rms < nf ? rms : nf * (1 + 0.3 * dt));
            if (rms > Math.Max(nf * 3.2, Dsp.Db2Lin(-48))) { speech += dt * rate; sil = 0; silMarked = false; return; }
            if (sil == 0) silStart = t;
            sil += dt;
            if (!silMarked && sil >= 0.35)
            {
                silMarked = true;
                int k = NextMark();
                if (k < sc.Segs.Count && speech >= Math.Max(0.6, 0.5 * (sc.Segs[k].T1 - sc.Segs[k].T0)))
                {
                    var rt = RecTime();
                    Mark(k, silStart, rt.HasValue ? rt.Value - sil : null);
                    speech = 0;
                }
            }
        }

        void RecMap()
        {
            var rt = RecTime();
            if (!rt.HasValue || h.Rec.Paused) return;
            int i = sc.IdxAt(t);
            if (i < 0) return;
            int si = sc.Words[i].Si;
            if (si != prevSeg) { segRec[si] = new[] { rt.Value, rt.Value }; prevSeg = si; }
            else segRec[si][1] = rt.Value;
        }

        string SrtFor(string path)
        {
            var entries = segRec.Select(kv =>
            {
                double a = kv.Value[0], b = kv.Value[1];
                double end = markRec.TryGetValue(kv.Key, out var m) && m > a ? m : b;
                return (a, end, sc.Segs[kv.Key].Text);
            }).ToList();
            if (path == null || entries.Count == 0) return null;
            var srt = Path.ChangeExtension(path, ".srt");
            try { File.WriteAllText(srt, Script.SrtText(entries)); return srt; } catch { return null; }
        }

        async Task<(string path, string srt)?> CloseTake()
        {
            if (!(took && h.Rec.Writing)) { took = false; return null; }
            took = false;
            var path = await h.StopRecording();
            if (path == null) return null;
            lastTake = path;
            return (path, SrtFor(path));
        }

        public void CloseTakeSync()
        {
            if (!(took && h.Rec.Writing)) return;
            took = false;
            var path = h.Rec.Finish();
            SrtFor(path);
        }

        async void Finish()
        {
            EnsureBuilt();
            if (sc.Segs.Count == 0) return;
            double read = t;
            Pause();
            var rep = sc.MakeReport(marks, Prof.Name, read);
            var take = await CloseTake();
            ShowReport(rep, take);
            Reset();
            btnPlay.Content = "▶  Empezar";
            view.FocusAt(0, -1, true);
            h.Go(4);
        }

        void Practice(int si) { h.Go(3); SeekSeg(si); }

        void Tick()
        {
            bool vis = PagePrompter.IsVisible;
            if (!vis && !Playing) return;
            double now = clock.Elapsed.TotalSeconds, dt = Math.Min(0.1, now - last);
            last = now;
            if (Playing && sc != null)
            {
                t += dt * rate;
                RecMap();
                Vad(dt);
                if (t >= sc.Total + 0.5) { t = sc.Total; Finish(); return; }
            }
            if (vis)
            {
                var r = h.Rec;
                meter.Feed(r.Open ? r.PeakLvl : 0, Environment.TickCount64 / 1000.0 - r.LastClip < 1.5);
                Refresh();
            }
        }

        void Refresh()
        {
            if (sc == null || sc.Words.Count == 0) { view.InvalidateVisual(); return; }
            int i = sc.IdxAt(t);
            int si = i >= 0 ? sc.Words[i].Si : 0;
            view.CurOn = i >= 0 && t < sc.Words[i].T1 + 0.25;
            if (si != view.CurSeg || i != view.Cur) { view.Cur = i; view.CurSeg = si; view.FocusAt(si, i); }
            bool measuring = btnVad.IsChecked == true || marks.Count > 0;
            int nm = NextMark();
            view.You = Playing && measuring && nm < sc.Segs.Count ? nm : -1;
            view.Prog = t / sc.Total;
            var r = h.Rec;
            bool recOn = took && r.Writing;
            view.HudL = "Lee " + Prof.Name + (recOn && !r.Paused ? "     ● grabando" : recOn ? "     grabación en pausa" : "");
            if (count > 0) { view.HudR = "Prepárate"; view.HudC = U.Gold; }
            else if (!Playing) { view.HudR = t > 0 ? "En pausa" : "Listo"; view.HudC = U.Muted; }
            else if (measuring)
            {
                double behind = nm < sc.Segs.Count ? t - sc.Segs[nm].T1 : 0;
                if (behind > 1) { view.HudR = $"Vas {behind:0.0} s tarde"; view.HudC = U.Ember; }
                else if (lastLag > 1) { view.HudR = $"Última frase {lastLag:0.0} s tarde"; view.HudC = U.Ember; }
                else if (lastLag < -1) { view.HudR = $"Vas {-lastLag:0.0} s adelantado"; view.HudC = U.Gold; }
                else { view.HudR = "A tiempo"; view.HudC = U.Teal; }
            }
            else { view.HudR = "Sigue la palabra resaltada"; view.HudC = U.Text; }
            timeLbl.Text = $"{Script.Fmt(t)} / {Script.Fmt(sc.Total)}";
            view.Step();
            view.InvalidateVisual();
        }

        // ───────────── Informe
        FrameworkElement BuildReport()
        {
            rTitle = U.T("Aún no has leído", 26, null, FontWeights.Light, true); rTitle.FontFamily = U.DisplayFont;
            rSub = U.Muted_("Lee el guion en el teleprompter y pulsa «Terminar y corregir». Activa «Detectar mis pausas» o marca cada frase con Enter para medir tus tiempos reales.", 13);
            rSub.Margin = new Thickness(0, 6, 0, 0);
            rKpis = new UniformGrid { Rows = 1, Margin = new Thickness(0, 14, 0, 14) };
            rList = new StackPanel();
            var lh = U.Muted_("Diferencia de cada frase con el tiempo previsto. Doble clic para practicarla.", 12.5);
            lh.Margin = new Thickness(0, 0, 0, 10);
            var left = U.Rows("a *", lh, U.Scroll(rList));
            rFix = new StackPanel();
            rTake = U.Muted_("", 12.5); rTake.Margin = new Thickness(0, 10, 0, 10);
            btnListen = U.Btn("Escuchar la toma", () => { if (lastTake != null && File.Exists(lastTake)) h.SelectAndPlay(lastTake); });
            btnEdit = U.Btn("Editar", () => { if (lastTake != null && File.Exists(lastTake)) h.OpenEditor(lastTake); });
            btnEnh = U.Btn("Mejorar", () => { if (lastTake != null && File.Exists(lastTake)) { h.Go(0); h.EnhanceFile(lastTake); } });
            btnListen.IsEnabled = btnEdit.IsEnabled = btnEnh.IsEnabled = false;
            var takeRow = U.Row(6, "* a a", btnListen, btnEdit, btnEnh);
            var worstB = U.Btn("Practicar la frase más atrasada", () => Practice(worst)); worstB.Margin = new Thickness(0, 8, 0, 8);
            var side = U.Card(U.Rows("a * a a a a", U.Head("Correcciones"), U.Scroll(rFix), rTake, takeRow, worstB, U.Btn("Volver a intentarlo", () => h.Go(3), "Primary")), 22, new Thickness(18));
            return U.Rows("a a a *", rTitle, rSub, rKpis, U.Row(24, "* 380", left, side));
        }

        void ShowReport(Report rep, (string path, string srt)? take)
        {
            rTitle.Text = rep.Title;
            rSub.Text = rep.Sub;
            Kpis.Fill(rKpis, rep.Kpis);
            rList.Children.Clear();
            foreach (var r in rep.Rows)
            {
                var col = r.D == null ? U.Muted : r.D > 1 ? U.Ember : r.D < -1 ? U.Gold : U.Teal;
                var d = U.T(r.D == null ? "—" : $"{(r.D >= 0 ? "+" : "")}{r.D:0.0} s", 16, col, FontWeights.SemiBold);
                d.VerticalAlignment = VerticalAlignment.Center; d.TextAlignment = TextAlignment.Right; d.Width = 80;
                int si = r.Si;
                rList.Children.Add(U.ListRow(U.Row(12, "* a", U.T(r.Text, 14, null, null, true), d), null, () => Practice(si)));
            }
            rFix.Children.Clear();
            foreach (var f in rep.Fixes) { var tb = U.T(f, 13, null, null, true); tb.Margin = new Thickness(0, 0, 0, 12); rFix.Children.Add(tb); }
            worst = rep.Worst;
            if (take != null)
                rTake.Text = "Toma guardada: " + Path.GetFileName(take.Value.path) + (take.Value.srt != null ? "\nSubtítulos: " + Path.GetFileName(take.Value.srt) : "");
            else rTake.Text = btnRecRead.IsChecked == true ? "" : "Esta lectura no se grabó. Activa «Grabar mientras leo» para guardar cada toma.";
            btnListen.IsEnabled = btnEdit.IsEnabled = btnEnh.IsEnabled = take != null;
        }
    }
}
