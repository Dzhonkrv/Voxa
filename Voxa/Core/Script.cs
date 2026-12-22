using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Voxa.Core
{
    public sealed class Word
    {
        public string Raw; public double W, Pz, T0, T1; public bool Emph; public int Si, I;
    }

    public sealed class Seg
    {
        public string Text; public double A, B, T0, T1, Wpm; public List<Word> Ws = new(); public int N => Ws.Count;
    }

    public record Kpi(string Big, string Small);
    public record ARow(double T0, string Text, string Meta, double Frac, bool Fast);
    public record Analysis(string Title, string Verdict, bool Bad, List<Kpi> Kpis, List<ARow> Rows, List<string> Tips);
    public record RRow(int Si, string Text, double? D);
    public record Report(string Title, string Sub, List<Kpi> Kpis, List<RRow> Rows, List<string> Fixes, int Worst, bool Has);

    /// <summary>Guion: frases, tiempo de cada palabra, análisis e informe.</summary>
    public sealed class Script
    {
        static readonly Regex SrtRe = new(@"(\d{1,2}):(\d{2}):(\d{2})[,.](\d{1,3})\s*-->\s*(\d{1,2}):(\d{2}):(\d{2})[,.](\d{1,3})");
        static readonly Regex SentRe = new(@"(?:[^.!?:;…]|[:.](?=\d))+(?:(?:[.!?;…]|:(?!\d))+[""»”)']*|$)");
        static readonly HashSet<string> Stop = new("de la el en y a los las un una que por con para del al se es lo su sus tu te mi o como mas pero si no ya le me muy".Split(' '));

        public const string Sample = @"1
00:00:00,300 --> 00:00:04,654
¿Cuánto tiempo pierdes cada semana pensando qué publicar en Instagram?

2
00:00:05,554 --> 00:00:12,671
Hoy te voy a mostrar cómo dejar listo un mes completo de publicaciones en una sola hora, usando herramientas gratis.

3
00:00:13,571 --> 00:00:16,464
Al final del video vas a tener tres cosas:

4
00:00:16,464 --> 00:00:22,938
un calendario de treinta días, los textos de cada publicación y los diseños listos para subir.

5
00:00:22,938 --> 00:00:23,627
Empecemos.

6
00:00:24,527 --> 00:00:26,092
Bienvenido a Atajo IA.

7
00:00:26,092 --> 00:00:33,135
Aquí cada video resuelve una tarea real de tu negocio con inteligencia artificial, sin tecnicismos.

8
00:00:33,135 --> 00:00:38,044
Si tienes un negocio o trabajas por tu cuenta, este canal es para ti.";

        public const string CalText = "Hoy quiero contarte algo que me cambió la forma de trabajar. Durante años perdí horas cada semana pensando qué hacer primero, hasta que aprendí a organizar mi día con un plan sencillo. No necesitas herramientas caras ni conocimientos técnicos, solo un poco de orden y constancia.";

        public bool Srt; public int WpmComfort; public double Natural, SrtTotal, Total; public int NWords;
        public List<Seg> Segs = new(); public List<Word> Words = new(); double[] starts = Array.Empty<double>();

        public static string Norm(string w)
        {
            var d = w.ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder();
            foreach (var c in d)
                if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark && ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))) sb.Append(c);
            return sb.ToString();
        }

        public static string Fmt(double s) { s = Math.Max(0, s); return $"{(int)(s / 60)}:{(int)(s % 60):00}"; }

        public static double ParseTime(string v)
        {
            v = (v ?? "").Trim().Replace(',', '.');
            if (v.Length == 0) return 0;
            double t = 0;
            foreach (var p in v.Split(':'))
            {
                if (!double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)) return 0;
                t = t * 60 + x;
            }
            return Math.Max(0, t);
        }

        static double Ts(GroupCollection g, int o) =>
            int.Parse(g[o].Value) * 3600 + int.Parse(g[o + 1].Value) * 60 + int.Parse(g[o + 2].Value) + int.Parse(g[o + 3].Value.PadRight(3, '0')) / 1000.0;

        public static (bool srt, List<(string text, double a, double b)> list) Parse(string txt)
        {
            txt = Regex.Replace((txt ?? "").Replace("\r", ""), @"^﻿?WEBVTT[^\n]*\n", "");
            var list = new List<(string, double, double)>();
            if (SrtRe.IsMatch(txt))
            {
                foreach (var blk in Regex.Split(txt, @"\n\s*\n"))
                {
                    var ls = blk.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
                    int i = ls.FindIndex(l => SrtRe.IsMatch(l));
                    if (i < 0) continue;
                    var g = SrtRe.Match(ls[i]).Groups;
                    var text = Regex.Replace(string.Join(" ", ls.Skip(i + 1)), "<[^>]+>", "").Trim();
                    if (text.Length == 0) continue;
                    double a0 = Ts(g, 1), b0 = Ts(g, 5);
                    // Si el SRT trae tiempos invertidos, los intercambiamos
                    if (b0 < a0) (a0, b0) = (b0, a0);
                    list.Add((text, a0, b0));
                }
                return (true, list);
            }
            foreach (var raw in txt.Split('\n'))
            {
                var line = Regex.Replace(raw, @"\s+", " ").Trim();
                if (line.Length == 0) continue;
                foreach (Match m in SentRe.Matches(line))
                    if (m.Value.Trim().Length > 0) list.Add((m.Value.Trim(), 0, 0));
            }
            return (false, list);
        }

        public static int CountWords(IEnumerable<(string text, double a, double b)> l) =>
            l.Sum(x => x.text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);

        public Script(string txt, int wpm, double target)
        {
            var (srt, list) = Parse(txt);
            Srt = srt; WpmComfort = Math.Max(40, wpm);
            foreach (var (text, a, b) in list)
            {
                var s = new Seg { Text = text, A = a, B = b };
                foreach (var raw in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var n = Norm(raw);
                    double pz = 0;
                    if (Regex.IsMatch(raw, @"[.!?…][""»”)']*$")) pz = 0.8;
                    else if (Regex.IsMatch(raw, "[;:]$")) pz = 0.55;
                    else if (raw.EndsWith(",")) pz = 0.35;
                    bool emph = Regex.IsMatch(raw, @"\d") || (n.Length > 7 && !Stop.Contains(n)) ||
                                (Regex.IsMatch(raw, @"^[¿¡""«(]?[A-ZÁÉÍÓÚÑ]") && s.Ws.Count > 0);
                    s.Ws.Add(new Word { Raw = raw, W = 0.6 + n.Length / 7.0, Pz = pz, Emph = emph });
                }
                // Descarta segmentos que son solo puntuación (ninguna palabra con letras o dígitos)
                if (s.Ws.Count > 0 && s.Ws.Any(w => Norm(w.Raw).Length > 0)) Segs.Add(s);
            }
            NWords = Segs.Sum(s => s.N);
            Natural = NWords / (double)WpmComfort * 60;
            SrtTotal = Srt && Segs.Count > 0 ? Segs[^1].B : 0;
            Total = target > 0 ? target : (Srt ? SrtTotal : Natural);
            if (Total <= 0) Total = 1;
            if (Srt)
            {
                double k = SrtTotal > 0 ? Total / SrtTotal : 1;
                foreach (var s in Segs) { s.T0 = s.A * k; s.T1 = s.B * k; Place(s, s.T0, s.T1); }
            }
            else
            {
                double W = Segs.Sum(s => s.Ws.Sum(w => w.W + w.Pz)); if (W <= 0) W = 1;
                double u = Total / W, t = 0;
                foreach (var s in Segs)
                {
                    double d = s.Ws.Sum(w => w.W + w.Pz) * u;
                    s.T0 = t; s.T1 = t + d; Place(s, t, t + d - s.Ws[^1].Pz * u); t += d;
                }
            }
            for (int si = 0; si < Segs.Count; si++)
            {
                var s = Segs[si];
                s.Wpm = s.N / Math.Max(0.3, s.T1 - s.T0) * 60;
                foreach (var w in s.Ws) { w.Si = si; w.I = Words.Count; Words.Add(w); }
            }
            starts = Words.Select(w => w.T0).ToArray();
        }

        static void Place(Seg s, double a, double b)
        {
            double W = s.Ws.Sum(w => w.W + w.Pz) - s.Ws[^1].Pz, u = (b - a) / Math.Max(W, 0.01), t = a;
            for (int k = 0; k < s.Ws.Count; k++)
            {
                var w = s.Ws[k]; w.T0 = t; t += w.W * u; w.T1 = t;
                if (k < s.Ws.Count - 1) t += w.Pz * u;
            }
        }

        public int IdxAt(double t)
        {
            int lo = 0, hi = starts.Length - 1, r = -1;
            while (lo <= hi) { int m = (lo + hi) >> 1; if (starts[m] <= t) { r = m; lo = m + 1; } else hi = m - 1; }
            return r;
        }

        public string Title()
        {
            if (Segs.Count == 0) return "Guion";
            var w = string.Join(" ", Segs[0].Text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(6));
            w = Regex.Replace(w, @"[\\/:*?""<>|¿¡.,;!]", "").Trim();
            return w.Length == 0 ? "Guion" : (w.Length > 48 ? w[..48] : w);
        }

        static string Pl(int k, string one, string many) => k == 1 ? one : many;

        public Analysis Analyze(string name)
        {
            double wpm = WpmComfort, need = NWords / Total * 60, ratio = need / wpm;
            bool bad = ratio > 1.12;
            string title, verdict;
            if (bad)
            {
                title = $"Necesitas leer un {Math.Round((ratio - 1) * 100)} % más rápido de lo normal para {name}";
                verdict = $"A tu ritmo terminarías en {Fmt(Natural)}, {Fmt(Natural - Total)} tarde. Recorta texto, sube la duración o practica las frases en rojo.";
            }
            else if (ratio < 0.88)
            {
                title = "Tienes tiempo de sobra: puedes leer más pausado";
                verdict = $"A tu ritmo terminarías en {Fmt(Natural)}. Aprovecha las pausas marcadas y no aceleres.";
            }
            else
            {
                title = $"El guion encaja con el ritmo de {name}";
                verdict = $"Diferencia de {Math.Abs(Math.Round(Natural - Total))} s entre tu ritmo y el objetivo. Sigue la palabra resaltada y respira en las pausas.";
            }
            var kpis = new List<Kpi> { new(NWords.ToString(), "palabras"), new(Fmt(Total), "duración objetivo"),
                new(Math.Round(need).ToString(), "palabras por minuto necesarias"), new(WpmComfort.ToString(), $"ritmo cómodo de {name}"),
                new(Fmt(Natural), "te tomaría a tu ritmo") };
            double mx = Segs.Select(s => s.Wpm).Append(wpm * 1.4).Max();
            var rows = Segs.Select(s =>
            {
                bool fast = s.Wpm > wpm * 1.15;
                string lab = s.N <= 3 ? "frase corta: dila con energía" : fast ? "rápido: no te detengas en las comas" :
                             s.Wpm < wpm * 0.8 ? "pausado: deja respirar las ideas" : "ritmo normal";
                return new ARow(s.T0, s.Text, $"{Math.Round(s.Wpm)} ppm    {(s.T1 - s.T0).ToString("0.0", CultureInfo.InvariantCulture)} s    {lab}", Math.Min(1, s.Wpm / mx), fast);
            }).ToList();
            var tips = new List<string>();
            int nf = Segs.Count(s => s.Wpm > wpm * 1.15 && s.N > 3), nl = Segs.Count(s => s.N > 22);
            if (bad) tips.Add($"Velocidad media requerida: {Math.Round(need)} ppm. Practica primero a 0,85× con el control de velocidad y sube poco a poco.");
            if (nf > 0) tips.Add($"{nf} {Pl(nf, "frase va", "frases van")} más rápido que tu ritmo. {Pl(nf, "Léela", "Léelas")} sin detenerte en las comas y respira antes de empezar.");
            if (nl > 0) tips.Add($"{nl} {Pl(nl, "frase", "frases")} con más de 22 palabras. Toma aire en el punto anterior para no quedarte sin aliento.");
            int gaps = Srt ? Segs.Where((s, i) => i > 0 && s.T0 - Segs[i - 1].T1 > 0.6).Count() : 0;
            if (gaps > 0) tips.Add($"El guion tiene {gaps} pausas entre frases: úsalas para respirar, no para adelantarte.");
            tips.Add("Las preguntas suben al final; los puntos bajan el tono y cierran la idea.");
            tips.Add("Enfatiza las palabras subrayadas: números, nombres y palabras clave.");
            tips.Add("Mira una o dos palabras por delante de la resaltada; así no lees tarde.");
            return new Analysis(title, verdict, bad, kpis, rows, tips);
        }

        public Report MakeReport(Dictionary<int, double> marks, string name, double readTime)
        {
            var rows = new List<RRow>(); var diffs = new List<(double d, int si)>();
            for (int si = 0; si < Segs.Count; si++)
            {
                double? d = marks.TryGetValue(si, out var m) ? m - Segs[si].T1 : null;
                rows.Add(new RRow(si, Segs[si].Text, d));
                if (d.HasValue) diffs.Add((d.Value, si));
            }
            bool has = diffs.Count > 0;
            double avg = has ? diffs.Average(x => x.d) : 0;
            int worst = has ? diffs.OrderByDescending(x => x.d).First().si : 0;
            var late = rows.Where(r => r.D > 1).ToList(); var early = rows.Where(r => r.D < -1).ToList();
            string F1(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
            string title = !has ? "Lectura terminada sin medición" : avg > 0.8 ? $"Vas tarde: {F1(avg)} s de atraso medio" :
                           avg < -0.8 ? $"Vas adelantado: {F1(-avg)} s de media" : "Buen ritmo: leíste a tiempo";
            string sub = has ? $"Lector: {name}. Leíste {Fmt(readTime)} de {Fmt(Total)}." :
                "Para medir tu ritmo activa «Detectar mis pausas» o pulsa Enter al terminar cada frase.";
            var kpis = new List<Kpi> { new($"{diffs.Count}/{Segs.Count}", "frases medidas"), new(late.Count.ToString(), "frases tarde, más de 1 s"),
                new(early.Count.ToString(), "frases adelantadas"), new(has ? (avg >= 0 ? "+" : "") + F1(avg) + " s" : "—", "diferencia media") };
            var fx = new List<string>();
            if (late.Count > 0)
            {
                fx.Add($"Llegas tarde a {late.Count} {Pl(late.Count, "frase", "frases")}. Practica la más atrasada hasta que tu voz y la palabra resaltada coincidan.");
                if (late.Count(r => Segs[r.Si].N > 15) >= late.Count / 2.0)
                    fx.Add("El atraso aparece sobre todo en frases largas: respira antes de empezarlas y no te detengas en las comas.");
            }
            if (early.Count > 0) fx.Add($"Te adelantas en {early.Count} {Pl(early.Count, "frase", "frases")}: respeta las pausas ‖ y deja terminar la idea.");
            if (has && avg > 1.5) fx.Add("Tu ritmo real está por debajo de lo que pide el guion. Practica a 0,9× o sube la duración objetivo.");
            if (fx.Count == 0) fx.Add(has ? "Lectura limpia. Prueba subir la velocidad o léelo mirando menos la pantalla."
                                          : "Sin medición no hay correcciones de tiempo. Repite con «Detectar mis pausas» o marcando con Enter.");
            return new Report(title, sub, kpis, rows, fx, worst, has);
        }

        public static string SrtTs(double s)
        {
            long ms = (long)Math.Round(Math.Max(0, s) * 1000);
            return $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00},{ms % 1000:000}";
        }

        public static string SrtText(IEnumerable<(double a, double b, string text)> entries)
        {
            var sb = new StringBuilder(); double prev = 0; int n = 1;
            foreach (var (a0, b0, text) in entries.OrderBy(e => e.a))
            {
                double a = Math.Max(a0, prev), b = Math.Max(b0, a + 0.4); prev = b;
                sb.Append($"{n++}\n{SrtTs(a)} --> {SrtTs(b)}\n{text}\n\n");
            }
            return sb.ToString();
        }
    }
}
