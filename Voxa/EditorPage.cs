using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Voxa.Audio;
using Voxa.Core;
using Voxa.Ui;

namespace Voxa
{
    /// <summary>Editor de tomas: recortar, borrar trozos, silenciar, acortar silencios y marcadores, con deshacer.</summary>
    public sealed class EditorPage
    {
        readonly MainWindow h;
        public FrameworkElement Root;
        readonly Player pl = new();
        string path;
        AudioBuf buf;
        List<Marker> marks = new();
        bool dirty;
        readonly List<(AudioBuf b, List<Marker> m)> undo = new(), redo = new();

        FileWave wave;
        TextBlock title, info, selInfo;
        StackPanel markList;
        Button btnPlay, btnUndo, btnRedo, btnSave, btnOver;
        FrameworkElement empty, body;

        public EditorPage(MainWindow host)
        {
            h = host;
            pl.Finished += () => h.Dispatcher.BeginInvoke(() => btnPlay.Content = "▶  Reproducir");
            Build();
            Show(false);
        }

        void Build()
        {
            title = U.T("", 24, null, FontWeights.Light); title.FontFamily = U.DisplayFont; title.TextTrimming = TextTrimming.CharacterEllipsis;
            info = U.Muted_("", 12.5, false);
            btnSave = U.Btn("Guardar copia", SaveCopy, "Primary", "Guarda «_editado» sin tocar el original (Ctrl+S)");
            btnOver = U.Btn("Sobrescribir original", Overwrite);
            var head = U.Row(10, "* a a", U.V(4, title, info), btnOver, btnSave);
            head.Margin = new Thickness(0, 0, 0, 14);

            wave = new FileWave { Editable = true, BarStep = 3, MinHeight = 220 };
            wave.Seek += s => { pl.Seek(s); wave.Pos = s; wave.InvalidateVisual(); };
            wave.SelectionChanged += SelText;
            var hint = U.Muted_("Arrastra sobre la onda para seleccionar. Rueda para moverte y Ctrl + rueda para acercar. Supr borra la selección.", 12);
            hint.Margin = new Thickness(0, 10, 0, 10);

            btnPlay = U.Btn("▶  Reproducir", Play, "Primary", "Espacio. Si hay selección, reproduce solo la selección.");
            btnPlay.MinWidth = 130;
            var t1 = U.Row(8, "a a a a a a *", btnPlay,
                U.Btn("Borrar selección", DeleteSel, null, "Supr"),
                U.Btn("Dejar solo la selección", KeepSel),
                U.Btn("Silenciar selección", SilenceSel),
                U.Btn("Acortar silencios largos", Shorten, null, "Deja en 0,35 s cada pausa de más de 0,8 s"),
                U.Btn("Ver todo", () => wave.ZoomAll()), null);
            btnUndo = U.Btn("Deshacer", Undo, null, "Ctrl+Z");
            btnRedo = U.Btn("Rehacer", Redo, null, "Ctrl+Y");
            selInfo = U.Muted_("", 12.5, false); selInfo.VerticalAlignment = VerticalAlignment.Center;
            var t2 = U.Row(8, "a a a * a", btnUndo, btnRedo, U.Btn("Marcador aquí", AddMarker, null, "M"), null, selInfo);
            t2.Margin = new Thickness(0, 8, 0, 0);

            markList = new StackPanel();
            var mh = U.Muted_("Pulsa M mientras grabas (o Ctrl+Alt+K desde cualquier programa) para marcar errores y momentos clave.", 12);
            mh.Margin = new Thickness(0, 10, 0, 0);
            var side = U.Card(U.Rows("a * a", U.Head("Marcadores"), U.Scroll(markList), mh), 22, new Thickness(18));

            var left = U.Rows("a * a a a", head, wave, hint, t1, t2);
            body = U.Row(24, "* 320", left, side);

            var emptyTxt = U.V(14, U.T("Ninguna toma abierta", 24, null, FontWeights.Light),
                U.Muted_("En Grabadora, elige una grabación y pulsa «Editar». También puedes abrir una toma desde el Informe.", 13),
                U.Btn("Ir a la Grabadora", () => h.Go(0), "Primary"));
            emptyTxt.MaxWidth = 460;
            emptyTxt.HorizontalAlignment = HorizontalAlignment.Center; emptyTxt.VerticalAlignment = VerticalAlignment.Center;
            ((Button)emptyTxt.Children[2]).HorizontalAlignment = HorizontalAlignment.Left;
            empty = emptyTxt;
            var g = new Grid();
            g.Children.Add(body); g.Children.Add(empty);
            Root = g;
        }

        void Show(bool has) { body.Visibility = has ? Visibility.Visible : Visibility.Collapsed; empty.Visibility = has ? Visibility.Collapsed : Visibility.Visible; }

        public void OnShown() { }
        public void Pause() { if (pl.Playing) { pl.Pause(); btnPlay.Content = "▶  Reproducir"; } }

        public async void Load(string p)
        {
            if (dirty && p != path && !Dialogs.Confirm(h, "Cambios sin guardar", $"«{Path.GetFileNameWithoutExtension(path)}» tiene cambios sin guardar. ¿Descartarlos y abrir otra toma?", "Descartar")) return;
            pl.Stop();
            try
            {
                var b = await Task.Run(() => AudioIO.Read(p));
                path = p; buf = b; marks = Markers.Load(p);
                undo.Clear(); redo.Clear(); dirty = false;
                pl.Load(buf, p);
                wave.SetBuf(buf);
                wave.Marks = marks;
                Show(true);
                Refresh();
            }
            catch (Exception ex) { h.Status("No se pudo abrir la toma: " + ex.Message, true); }
        }

        void Refresh()
        {
            title.Text = Path.GetFileNameWithoutExtension(path) + (dirty ? "  (sin guardar)" : "");
            info.Text = $"{U.Time(buf.Duration)}     {buf.Rate / 1000.0:0.#} kHz     {(buf.Channels == 1 ? "Mono" : "Estéreo")}     {Path.GetExtension(path).TrimStart('.').ToUpperInvariant()}";
            btnUndo.IsEnabled = undo.Count > 0; btnRedo.IsEnabled = redo.Count > 0;
            wave.Marks = marks;
            wave.InvalidateVisual();
            SelText();
            DrawMarks();
        }

        void SelText()
        {
            if (buf == null) return;
            selInfo.Text = wave.HasSel
                ? $"Selección {U.Time(wave.SelA / (double)buf.Rate)} a {U.Time(wave.SelB / (double)buf.Rate)}  ({(wave.SelB - wave.SelA) / (double)buf.Rate:0.0} s)"
                : $"Cursor {U.Time(pl.Pos / (double)buf.Rate)}";
        }

        void DrawMarks()
        {
            markList.Children.Clear();
            if (marks.Count == 0) { markList.Children.Add(U.Muted_("Esta toma no tiene marcadores.", 12.5)); return; }
            foreach (var m in marks.OrderBy(x => x.T).ToList())
            {
                var jump = U.Btn(U.Time(m.T), () => { int s = (int)(m.T * buf.Rate); pl.Seek(s); wave.Pos = s; CenterOn(s); }, null, "Ir a este momento");
                jump.Padding = new Thickness(10, 6, 10, 6);
                var lbl = new TextBox { Text = m.Label, ToolTip = "Nota (opcional)", Padding = new Thickness(8, 6, 8, 6) };
                lbl.TextChanged += (_, _) => { m.Label = lbl.Text; Dirty(); };
                var del = U.Btn("✕", () => { Push(); marks.Remove(m); Dirty(); Refresh(); }, null, "Quitar marcador");
                del.Padding = new Thickness(10, 6, 10, 6);
                var row = U.Row(6, "a * a", jump, lbl, del);
                row.Margin = new Thickness(0, 0, 0, 6);
                markList.Children.Add(row);
            }
        }

        void CenterOn(int s)
        {
            int span = wave.V1 - wave.V0;
            if (s < wave.V0 || s > wave.V1) { wave.V0 = Math.Clamp(s - span / 2, 0, Math.Max(0, buf.Length - span)); wave.V1 = wave.V0 + span; }
            wave.InvalidateVisual();
        }

        void Dirty() { if (!dirty) { dirty = true; title.Text = Path.GetFileNameWithoutExtension(path) + "  (sin guardar)"; } }

        void Push()
        {
            undo.Add((buf, marks.Select(m => new Marker { T = m.T, Label = m.Label }).ToList()));
            if (undo.Count > 30) undo.RemoveAt(0);
            redo.Clear();
        }

        void Apply(AudioBuf nb, List<Marker> nm)
        {
            pl.Stop(); btnPlay.Content = "▶  Reproducir";
            buf = nb; marks = nm;
            pl.Load(buf, path);
            wave.SetBuf(buf, keepView: true);
            Dirty();
            Refresh();
        }

        void Undo() { if (undo.Count == 0) return; redo.Add((buf, marks)); var (b, m) = undo[^1]; undo.RemoveAt(undo.Count - 1); Apply(b, m); }
        void Redo() { if (redo.Count == 0) return; undo.Add((buf, marks)); var (b, m) = redo[^1]; redo.RemoveAt(redo.Count - 1); Apply(b, m); }

        bool NeedSel()
        {
            if (wave.HasSel) return true;
            h.Status("Primero arrastra sobre la onda para seleccionar un trozo", true);
            selInfo.Text = "Primero selecciona un trozo arrastrando sobre la onda.";
            return false;
        }

        static void SoftenSeam(AudioBuf b, int at)
        {
            int f = Math.Min(b.Rate / 200, 240);
            foreach (var c in b.Ch)
                for (int k = -f; k < f; k++) { int i = at + k; if (i >= 0 && i < c.Length) c[i] *= (float)(0.5 + 0.5 * Math.Abs((double)k / f)); }
        }

        void DeleteSel()
        {
            if (buf == null || !NeedSel()) return;
            int a = wave.SelA, b = wave.SelB;
            double cut = (b - a) / (double)buf.Rate, ta = a / (double)buf.Rate, tb = b / (double)buf.Rate;
            Push();
            var nb = buf.Remove(a, b);
            SoftenSeam(nb, a);
            var nm = marks.Where(m => m.T < ta || m.T >= tb).Select(m => new Marker { T = m.T >= tb ? m.T - cut : m.T, Label = m.Label }).ToList();
            Apply(nb, nm);
            pl.Seek(a); wave.Pos = a;
            h.Status($"Borrados {cut:0.0} s");
        }

        void KeepSel()
        {
            if (buf == null || !NeedSel()) return;
            int a = wave.SelA, b = wave.SelB;
            double ta = a / (double)buf.Rate, tb = b / (double)buf.Rate;
            Push();
            var nm = marks.Where(m => m.T >= ta && m.T < tb).Select(m => new Marker { T = m.T - ta, Label = m.Label }).ToList();
            var nb = Dsp.Fade(buf.Slice(a, b), 5);
            Apply(nb, nm);
            wave.ZoomAll();
        }

        void SilenceSel()
        {
            if (buf == null || !NeedSel()) return;
            int a = wave.SelA, b = wave.SelB, f = Math.Min(buf.Rate / 200, (b - a) / 2);
            Push();
            var nb = buf.Clone();
            foreach (var c in nb.Ch)
                for (int i = a; i < b; i++)
                {
                    double g = i - a < f ? 1 - (i - a) / (double)f : b - i <= f ? 1 - (b - i) / (double)f : 0;
                    c[i] *= (float)g;
                }
            Apply(nb, marks.Select(m => new Marker { T = m.T, Label = m.Label }).ToList());
            wave.SelA = a; wave.SelB = b;
            SelText();
        }

        async void Shorten()
        {
            if (buf == null) return;
            h.Status("Buscando silencios largos…");
            var src = buf;
            var (nb, cuts) = await Task.Run(() => Dsp.ShortenSilences(src));
            if (cuts.Count == 0) { h.Status("No hay silencios de más de 0,8 s"); selInfo.Text = "No hay silencios de más de 0,8 s."; return; }
            Push();
            var nm = marks.Select(m =>
            {
                double s = m.T * src.Rate, removed = 0;
                foreach (var (pos, len) in cuts)
                {
                    if (s >= pos + len) removed += len;
                    else if (s > pos) removed += s - pos;
                }
                return new Marker { T = (s - removed) / src.Rate, Label = m.Label };
            }).ToList();
            double saved = cuts.Sum(c => c.removed) / (double)src.Rate;
            Apply(nb, nm);
            wave.ZoomAll();
            h.Status($"Acortados {cuts.Count} silencios: {saved:0.0} s menos");
            selInfo.Text = $"Acortados {cuts.Count} silencios: {saved:0.0} s menos.";
        }

        public void AddMarker()
        {
            if (buf == null) return;
            Push();
            marks.Add(new Marker { T = pl.Pos / (double)buf.Rate });
            Dirty();
            Refresh();
        }

        void Play()
        {
            if (buf == null) return;
            if (pl.Playing) { pl.Pause(); btnPlay.Content = "▶  Reproducir"; return; }
            if (wave.HasSel) pl.Play(wave.SelA, wave.SelB);
            else pl.Play();
            btnPlay.Content = "❚❚  Pausar";
        }

        public void Tick()
        {
            if (buf == null) return;
            if (pl.Playing)
            {
                wave.Pos = pl.Pos;
                int span = wave.V1 - wave.V0;
                if (span < buf.Length && wave.Pos > wave.V1) { wave.V0 = Math.Min((int)wave.Pos, buf.Length - span); wave.V1 = wave.V0 + span; }
                wave.InvalidateVisual();
                if (!wave.HasSel) SelText();
            }
        }

        async Task<bool> Write(string dest)
        {
            var b = buf; var src = path; var m = marks.Select(x => new Marker { T = x.T, Label = x.Label }).ToList();
            try
            {
                h.Status("Guardando…");
                await Task.Run(() =>
                {
                    var tmp = Path.Combine(Path.GetDirectoryName(dest), "." + Guid.NewGuid().ToString("N") + Path.GetExtension(dest));
                    MainWindow.WriteLike(src, tmp, b);
                    File.Copy(tmp, dest, true);
                    File.Delete(tmp);
                    Markers.Save(dest, m);
                });
                return true;
            }
            catch (Exception ex) { h.Status("No se pudo guardar: " + ex.Message, true); return false; }
        }

        async void SaveCopy()
        {
            if (buf == null) return;
            var dest = AudioIO.FreePath(Path.Combine(Path.GetDirectoryName(path), Path.GetFileNameWithoutExtension(path).Replace("_editado", "") + "_editado" + Path.GetExtension(path)));
            if (!await Write(dest)) return;
            path = dest; dirty = false;
            Refresh();
            h.RefreshLibrary(dest, keepPlayer: false);
            h.Status("Guardado: " + Path.GetFileName(dest));
            selInfo.Text = "Guardado como " + Path.GetFileName(dest);
        }

        async void Overwrite()
        {
            if (buf == null) return;
            if (!Dialogs.Confirm(h, "Sobrescribir original", $"Se reemplazará «{Path.GetFileName(path)}» con la versión editada. No se puede deshacer.", "Sobrescribir")) return;
            if (!await Write(path)) return;
            dirty = false;
            Refresh();
            h.RefreshLibrary(path);
            h.Status("Guardado: " + Path.GetFileName(path));
            selInfo.Text = "Original sobrescrito.";
        }

        public bool HandleKey(Key k, ModifierKeys m)
        {
            if (buf == null) return false;
            if (m == ModifierKeys.Control && k == Key.Z) { Undo(); return true; }
            if ((m == ModifierKeys.Control && k == Key.Y) || (m == (ModifierKeys.Control | ModifierKeys.Shift) && k == Key.Z)) { Redo(); return true; }
            if (m == ModifierKeys.Control && k == Key.S) { SaveCopy(); return true; }
            if (m != ModifierKeys.None) return false;
            switch (k)
            {
                case Key.Space: Play(); return true;
                case Key.Delete: case Key.Back: DeleteSel(); return true;
                case Key.M: AddMarker(); return true;
                case Key.Home: pl.Seek(0); wave.Pos = 0; wave.InvalidateVisual(); return true;
                case Key.Escape: wave.SelA = wave.SelB = -1; wave.InvalidateVisual(); SelText(); return true;
            }
            return false;
        }
    }
}
