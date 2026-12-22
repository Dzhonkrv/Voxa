using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.Wave;

namespace Voxa.Core
{
    /// <summary>Audio en memoria: un arreglo por canal.</summary>
    public sealed class AudioBuf
    {
        public int Rate;
        public float[][] Ch;
        public int Length => Ch.Length == 0 ? 0 : Ch[0].Length;
        public int Channels => Ch.Length;
        public double Duration => Rate > 0 ? (double)Length / Rate : 0;

        public AudioBuf(int rate, int channels, int length)
        {
            Rate = rate;
            Ch = new float[channels][];
            for (int c = 0; c < channels; c++) Ch[c] = new float[length];
        }

        public AudioBuf(int rate, float[][] ch) { Rate = rate; Ch = ch; }

        public AudioBuf Clone() => new AudioBuf(Rate, Ch.Select(a => (float[])a.Clone()).ToArray());

        public AudioBuf Slice(int a, int b)
        {
            a = Math.Clamp(a, 0, Length); b = Math.Clamp(b, a, Length);
            return new AudioBuf(Rate, Ch.Select(x => x[a..b]).ToArray());
        }

        public AudioBuf Remove(int a, int b)
        {
            a = Math.Clamp(a, 0, Length); b = Math.Clamp(b, a, Length);
            return new AudioBuf(Rate, Ch.Select(x => x[..a].Concat(x[b..]).ToArray()).ToArray());
        }

        public float Peak()
        {
            float p = 0;
            foreach (var c in Ch) foreach (var v in c) { var a = Math.Abs(v); if (a > p) p = a; }
            return p;
        }

        /// <summary>Picos para dibujar la onda (máximo absoluto por bloque).</summary>
        public float[] Peaks(int n, int start = 0, int end = -1)
        {
            if (end < 0) end = Length;
            var res = new float[Math.Max(1, n)];
            int len = Math.Max(1, end - start);
            for (int i = 0; i < res.Length; i++)
            {
                int a = start + (int)((long)len * i / res.Length);
                int b = start + (int)((long)len * (i + 1) / res.Length);
                if (b <= a) b = a + 1;
                float m = 0;
                foreach (var c in Ch)
                    for (int k = Math.Max(0, a); k < Math.Min(b, c.Length); k++) { var v = Math.Abs(c[k]); if (v > m) m = v; }
                res[i] = m;
            }
            return res;
        }
    }

    public static class AudioIO
    {
        /// <summary>Lector para formatos que no son WAV (lo pone la app en Windows: MP3 vía Media Foundation).</summary>
        public static Func<string, ISampleProvider> ExtraReader;

        /// <summary>Tope duro para evitar consumir toda la memoria con archivos gigantes o maliciosos.</summary>
        public const long MaxReadBytes = 2L * 1024 * 1024 * 1024;

        public static AudioBuf Read(string path)
        {
            long len;
            try { len = new FileInfo(path).Length; }
            catch (Exception e) { throw new IOException("No se pudo abrir: " + e.Message, e); }
            if (len > MaxReadBytes)
                throw new InvalidDataException($"El archivo es demasiado grande ({len / 1048576} MB). Máximo {MaxReadBytes / 1048576} MB.");
            ISampleProvider sp;
            IDisposable owner;
            if (Path.GetExtension(path).Equals(".wav", StringComparison.OrdinalIgnoreCase))
            {
                var r = new WaveFileReader(path);
                owner = r;
                sp = r.ToSampleProvider();
            }
            else
            {
                if (ExtraReader == null) throw new NotSupportedException("Formato no compatible");
                sp = ExtraReader(path);
                owner = sp as IDisposable;
            }
            try
            {
                int ch = sp.WaveFormat.Channels, rate = sp.WaveFormat.SampleRate;
                var lists = Enumerable.Range(0, ch).Select(_ => new List<float>(rate * 30)).ToArray();
                var tmp = new float[rate * ch];
                int n;
                while ((n = sp.Read(tmp, 0, tmp.Length)) > 0)
                    for (int i = 0; i < n; i++) lists[i % ch].Add(tmp[i]);
                return new AudioBuf(rate, lists.Select(l => l.ToArray()).ToArray());
            }
            finally { owner?.Dispose(); }
        }

        public static void WriteWav(string path, AudioBuf b, int bits)
        {
            var fmt = bits == 32 ? WaveFormat.CreateIeeeFloatWaveFormat(b.Rate, b.Channels) : new WaveFormat(b.Rate, bits, b.Channels);
            using var w = new WaveFileWriter(path, fmt);
            var inter = new float[Math.Min(b.Length, 65536) * b.Channels];
            for (int pos = 0; pos < b.Length; pos += 65536)
            {
                int n = Math.Min(65536, b.Length - pos);
                int k = 0;
                for (int i = 0; i < n; i++)
                    for (int c = 0; c < b.Channels; c++) inter[k++] = Math.Clamp(b.Ch[c][pos + i], -1f, 1f);
                w.WriteSamples(inter, 0, k);
            }
        }

        public static int BitsOf(string path)
        {
            try
            {
                using var r = new WaveFileReader(path);
                return r.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat ? 32 : r.WaveFormat.BitsPerSample;
            }
            catch { return 24; }
        }

        public static string FreePath(string path)
        {
            if (!File.Exists(path)) return path;
            var dir = Path.GetDirectoryName(path); var stem = Path.GetFileNameWithoutExtension(path); var ext = Path.GetExtension(path);
            for (int i = 2; ; i++)
            {
                var p = Path.Combine(dir, $"{stem} {i}{ext}");
                if (!File.Exists(p)) return p;
            }
        }
    }

    public class FxOptions
    {
        public int Gain { get; set; } = 0;
        public bool Hp { get; set; } = true;
        public int HpF { get; set; } = 80;
        public bool Dn { get; set; } = false;
        public int DnA { get; set; } = 50;
        public bool Cp { get; set; } = true;
        public int CpA { get; set; } = 40;
        public bool Tr { get; set; } = false;
        public bool Nm { get; set; } = true;
        public int NmDb { get; set; } = -1;
        public bool Yt { get; set; } = false;
        public bool Fd { get; set; } = false;
        public int FdMs { get; set; } = 30;
    }

    public static class Dsp
    {
        public static float Db2Lin(double db) => (float)Math.Pow(10, db / 20);
        public static double Lin2Db(double v) => v > 1e-9 ? 20 * Math.Log10(v) : -180;

        // ── filtros biquad (RBJ)
        public struct Biquad
        {
            public double B0, B1, B2, A1, A2;
            public static Biquad HighPass(double fs, double fc, double q)
            {
                double w = 2 * Math.PI * fc / fs, cs = Math.Cos(w), al = Math.Sin(w) / (2 * q), a0 = 1 + al;
                return new Biquad { B0 = (1 + cs) / 2 / a0, B1 = -(1 + cs) / a0, B2 = (1 + cs) / 2 / a0, A1 = -2 * cs / a0, A2 = (1 - al) / a0 };
            }
            public static Biquad HighShelf(double fs, double fc, double q, double gainDb)
            {
                double A = Math.Pow(10, gainDb / 40), w = 2 * Math.PI * fc / fs, cs = Math.Cos(w), al = Math.Sin(w) / (2 * q), sa = 2 * Math.Sqrt(A) * al;
                double a0 = (A + 1) - (A - 1) * cs + sa;
                return new Biquad
                {
                    B0 = A * ((A + 1) + (A - 1) * cs + sa) / a0,
                    B1 = -2 * A * ((A - 1) + (A + 1) * cs) / a0,
                    B2 = A * ((A + 1) + (A - 1) * cs - sa) / a0,
                    A1 = 2 * ((A - 1) - (A + 1) * cs) / a0,
                    A2 = ((A + 1) - (A - 1) * cs - sa) / a0
                };
            }
            public float[] Run(float[] x)
            {
                var y = new float[x.Length];
                double x1 = 0, x2 = 0, y1 = 0, y2 = 0;
                for (int i = 0; i < x.Length; i++)
                {
                    double v = B0 * x[i] + B1 * x1 + B2 * x2 - A1 * y1 - A2 * y2;
                    x2 = x1; x1 = x[i]; y2 = y1; y1 = v; y[i] = (float)v;
                }
                return y;
            }
        }

        public static AudioBuf Map(AudioBuf b, Func<float[], float[]> f) => new AudioBuf(b.Rate, b.Ch.Select(f).ToArray());

        public static AudioBuf Gain(AudioBuf b, double db)
        {
            float g = Db2Lin(db);
            return Map(b, x => x.Select(v => v * g).ToArray());
        }

        public static AudioBuf HighPass(AudioBuf b, double fc)
        {
            var bq = Biquad.HighPass(b.Rate, fc, 0.7071);
            return Map(b, x => bq.Run(x));
        }

        // ── reducción de ruido por sustracción espectral
        static void Fft(double[] re, double[] im, bool inv)
        {
            int n = re.Length;
            for (int i = 1, j = 0; i < n; i++)
            {
                int bit = n >> 1;
                for (; (j & bit) != 0; bit >>= 1) j ^= bit;
                j ^= bit;
                if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
            }
            for (int len = 2; len <= n; len <<= 1)
            {
                double ang = 2 * Math.PI / len * (inv ? 1 : -1);
                double wr = Math.Cos(ang), wi = Math.Sin(ang);
                for (int i = 0; i < n; i += len)
                {
                    double cr = 1, ci = 0;
                    for (int k = 0; k < len / 2; k++)
                    {
                        int a = i + k, b = a + len / 2;
                        double tr = re[b] * cr - im[b] * ci, ti = re[b] * ci + im[b] * cr;
                        re[b] = re[a] - tr; im[b] = im[a] - ti; re[a] += tr; im[a] += ti;
                        double nr = cr * wr - ci * wi; ci = cr * wi + ci * wr; cr = nr;
                    }
                }
            }
            if (inv) for (int i = 0; i < n; i++) { re[i] /= n; im[i] /= n; }
        }

        public static AudioBuf Denoise(AudioBuf b, double amount)
        {
            const int N = 1024, H = 256;
            double over = 1 + 3 * amount, floor = Db2Lin(-(6 + 24 * amount));
            var win = Enumerable.Range(0, N).Select(i => 0.5 - 0.5 * Math.Cos(2 * Math.PI * i / N)).ToArray();
            var outCh = new float[b.Channels][];
            for (int c = 0; c < b.Channels; c++)
            {
                var x = b.Ch[c];
                int frames = Math.Max(1, (x.Length + N) / H);
                var re = new double[frames][]; var im = new double[frames][]; var mag = new double[frames][];
                var energy = new double[frames];
                for (int f = 0; f < frames; f++)
                {
                    re[f] = new double[N]; im[f] = new double[N];
                    int s = f * H - N / 2;
                    for (int i = 0; i < N; i++) { int k = s + i; re[f][i] = k >= 0 && k < x.Length ? x[k] * win[i] : 0; }
                    Fft(re[f], im[f], false);
                    mag[f] = new double[N / 2 + 1];
                    for (int i = 0; i <= N / 2; i++) { mag[f][i] = Math.Sqrt(re[f][i] * re[f][i] + im[f][i] * im[f][i]); energy[f] += mag[f][i]; }
                }
                int q = Math.Max(1, frames / 10);
                var quiet = Enumerable.Range(0, frames).OrderBy(f => energy[f]).Take(q).ToArray();
                var noise = new double[N / 2 + 1];
                foreach (var f in quiet) for (int i = 0; i <= N / 2; i++) noise[i] += mag[f][i] / q;
                var mask = new double[frames][];
                for (int f = 0; f < frames; f++)
                {
                    mask[f] = new double[N / 2 + 1];
                    for (int i = 0; i <= N / 2; i++) mask[f][i] = Math.Clamp(1 - over * noise[i] / (mag[f][i] + 1e-10), floor, 1);
                }
                var y = new double[x.Length]; var wsum = new double[x.Length];
                for (int f = 0; f < frames; f++)
                {
                    for (int i = 0; i <= N / 2; i++)
                    {
                        double m = 0; int cnt = 0;
                        for (int df = -1; df <= 1; df++)
                            for (int di = -1; di <= 1; di++)
                            {
                                int ff = f + df, ii = i + di;
                                if (ff < 0 || ff >= frames || ii < 0 || ii > N / 2) continue;
                                m += mask[ff][ii]; cnt++;
                            }
                        m /= cnt;
                        re[f][i] *= m; im[f][i] *= m;
                        if (i > 0 && i < N / 2) { re[f][N - i] = re[f][i]; im[f][N - i] = -im[f][i]; }
                    }
                    Fft(re[f], im[f], true);
                    int s = f * H - N / 2;
                    for (int i = 0; i < N; i++)
                    {
                        int k = s + i;
                        if (k < 0 || k >= x.Length) continue;
                        y[k] += re[f][i] * win[i]; wsum[k] += win[i] * win[i];
                    }
                }
                outCh[c] = new float[x.Length];
                for (int k = 0; k < x.Length; k++) outCh[c][k] = (float)(wsum[k] > 1e-6 ? y[k] / wsum[k] : 0);
            }
            return new AudioBuf(b.Rate, outCh);
        }

        public static AudioBuf Compress(AudioBuf b, double amount)
        {
            double thr = Db2Lin(-20), ratio = 1.5 + 4.5 * amount, a = Math.Exp(-1.0 / (0.02 * b.Rate)), env = 1e-6;
            var r = b.Clone();
            for (int i = 0; i < b.Length; i++)
            {
                double lvl = 0;
                foreach (var c in b.Ch) lvl = Math.Max(lvl, Math.Abs(c[i]));
                env = Math.Max(1e-6, a * env + (1 - a) * lvl);
                double g = env > thr ? thr * Math.Pow(env / thr, 1 / ratio) / env : 1;
                foreach (var c in r.Ch) c[i] = (float)(c[i] * g);
            }
            return r;
        }

        public static (int a, int b) LoudRange(AudioBuf b, double thrDb = -45, double pad = 0.15)
        {
            int hop = Math.Max(1, b.Rate / 100), n = b.Length / hop;
            double thr = Db2Lin(thrDb);
            int first = -1, last = -1;
            for (int f = 0; f < n; f++)
            {
                double s = 0;
                foreach (var c in b.Ch) for (int i = f * hop; i < (f + 1) * hop; i++) s += c[i] * c[i];
                if (Math.Sqrt(s / (hop * b.Channels)) > thr) { if (first < 0) first = f; last = f; }
            }
            if (first < 0) return (0, b.Length);
            int p = (int)(pad * b.Rate);
            return (Math.Max(0, first * hop - p), Math.Min(b.Length, (last + 1) * hop + p));
        }

        public static AudioBuf Trim(AudioBuf b) { var (a, e) = LoudRange(b); return b.Slice(a, e); }

        /// <summary>Acorta los silencios largos (más de minSil s) dejándolos en keep s.</summary>
        public static (AudioBuf buf, List<(int pos, int removed)> cuts) ShortenSilences(AudioBuf b, double minSil = 0.8, double keep = 0.35, double thrDb = -42)
        {
            int hop = Math.Max(1, b.Rate / 100), n = b.Length / hop;
            double thr = Db2Lin(thrDb);
            var quiet = new bool[n];
            for (int f = 0; f < n; f++)
            {
                double s = 0;
                foreach (var c in b.Ch) for (int i = f * hop; i < (f + 1) * hop; i++) s += c[i] * c[i];
                quiet[f] = Math.Sqrt(s / (hop * b.Channels)) < thr;
            }
            var cuts = new List<(int, int)>();
            int minF = (int)(minSil * 100), keepF = (int)(keep * 100);
            for (int f = 0; f < n;)
            {
                if (!quiet[f]) { f++; continue; }
                int g = f; while (g < n && quiet[g]) g++;
                if (g - f >= minF && f > 0 && g < n)
                {
                    int a = (f + keepF / 2) * hop, e = (g - keepF / 2) * hop;
                    if (e > a) cuts.Add((a, e - a));
                }
                f = g;
            }
            if (cuts.Count == 0) return (b, cuts);
            var outCh = b.Ch.Select(_ => new List<float>(b.Length)).ToArray();
            int pos = 0;
            foreach (var (a, len) in cuts)
            {
                for (int c = 0; c < b.Channels; c++) outCh[c].AddRange(new ArraySegment<float>(b.Ch[c], pos, a - pos));
                pos = a + len;
            }
            for (int c = 0; c < b.Channels; c++) outCh[c].AddRange(new ArraySegment<float>(b.Ch[c], pos, b.Length - pos));
            var res = new AudioBuf(b.Rate, outCh.Select(l => l.ToArray()).ToArray());
            // suaviza cada empalme con un fundido corto
            int fz = Math.Min(b.Rate / 200, 240);
            int shift = 0;
            foreach (var (a, len) in cuts)
            {
                int j = a - shift;
                for (int c = 0; c < res.Channels; c++)
                    for (int k = -fz; k < fz; k++)
                    {
                        int i = j + k; if (i < 0 || i >= res.Length) continue;
                        res.Ch[c][i] *= (float)(0.5 + 0.5 * Math.Abs((double)k / fz));
                    }
                shift += len;
            }
            return (res, cuts);
        }

        public static AudioBuf Normalize(AudioBuf b, double peakDb)
        {
            float p = b.Peak();
            return p < 1e-6 ? b : Gain(b, peakDb - Lin2Db(p));
        }

        public static AudioBuf Fade(AudioBuf b, double ms)
        {
            int n = Math.Min((int)(b.Rate * ms / 1000), b.Length / 2);
            if (n < 2) return b;
            var r = b.Clone();
            foreach (var c in r.Ch)
                for (int i = 0; i < n; i++) { float g = (float)i / n; c[i] *= g; c[c.Length - 1 - i] *= g; }
            return r;
        }

        /// <summary>Sonoridad integrada (ITU-R BS.1770-4) en LUFS.</summary>
        public static double Lufs(AudioBuf b)
        {
            if (b.Length < b.Rate * 0.4) return double.NegativeInfinity;
            // coeficientes K como en libebur128 (válidos para cualquier frecuencia de muestreo)
            double f0 = 1681.974450955533, G = 3.999843853973347, Q = 0.7071752369554196;
            double K = Math.Tan(Math.PI * f0 / b.Rate), Vh = Math.Pow(10, G / 20), Vb = Math.Pow(Vh, 0.4996667741545416);
            double a0 = 1 + K / Q + K * K;
            var pre = new Biquad { B0 = (Vh + Vb * K / Q + K * K) / a0, B1 = 2 * (K * K - Vh) / a0, B2 = (Vh - Vb * K / Q + K * K) / a0,
                                   A1 = 2 * (K * K - 1) / a0, A2 = (1 - K / Q + K * K) / a0 };
            f0 = 38.13547087602444; Q = 0.5003270373238773; K = Math.Tan(Math.PI * f0 / b.Rate); a0 = 1 + K / Q + K * K;
            var rlb = new Biquad { B0 = 1, B1 = -2, B2 = 1, A1 = 2 * (K * K - 1) / a0, A2 = (1 - K / Q + K * K) / a0 };
            var k = b.Ch.Take(5).Select(x => rlb.Run(pre.Run(x))).ToArray();
            int blk = (int)(0.4 * b.Rate), step = (int)(0.1 * b.Rate);
            var z = new List<double>();
            for (int s = 0; s + blk <= b.Length; s += step)
            {
                double sum = 0;
                foreach (var c in k) { double m = 0; for (int i = s; i < s + blk; i++) m += (double)c[i] * c[i]; sum += m / blk; }
                z.Add(sum);
            }
            static double L(double v) => -0.691 + 10 * Math.Log10(Math.Max(v, 1e-20));
            var abs = z.Where(v => L(v) > -70).ToList();
            if (abs.Count == 0) return double.NegativeInfinity;
            double rel = L(abs.Average()) - 10;
            var gated = abs.Where(v => L(v) > rel).ToList();
            return gated.Count == 0 ? double.NegativeInfinity : L(gated.Average());
        }

        /// <summary>Limitador con anticipación: nada pasa de ceilDb.</summary>
        public static AudioBuf Limit(AudioBuf b, double ceilDb = -1)
        {
            double ceil = Db2Lin(ceilDb);
            int la = Math.Max(1, b.Rate / 200), n = b.Length;
            var need = new double[n];
            for (int i = 0; i < n; i++)
            {
                double m = 0; foreach (var c in b.Ch) m = Math.Max(m, Math.Abs(c[i]));
                need[i] = m > ceil ? ceil / m : 1;
            }
            var minAhead = new double[n];
            var dq = new LinkedList<int>();
            for (int i = n - 1; i >= 0; i--)
            {
                while (dq.Count > 0 && need[dq.Last.Value] >= need[i]) dq.RemoveLast();
                dq.AddLast(i);
                while (dq.First.Value > i + la) dq.RemoveFirst();
                minAhead[i] = need[dq.First.Value];
            }
            double rel = Math.Exp(-1.0 / (0.08 * b.Rate)), att = Math.Exp(-1.0 / la), g = 1;
            var r = b.Clone();
            for (int i = 0; i < n; i++)
            {
                double t = minAhead[i];
                g = t < g ? att * g + (1 - att) * t : rel * g + (1 - rel) * t;
                g = Math.Min(g, t <= need[i] ? need[i] : g);
                foreach (var c in r.Ch) c[i] = (float)Math.Clamp(c[i] * g, -ceil, ceil);
            }
            return r;
        }

        /// <summary>Ajusta al volumen estándar de YouTube y plataformas (−14 LUFS, pico máx −1 dB).</summary>
        public static AudioBuf ToLufs(AudioBuf b, double target = -14)
        {
            double l = Lufs(b);
            if (double.IsInfinity(l)) return b;
            return Limit(Gain(b, target - l), -1);
        }

        public static AudioBuf Process(AudioBuf x, FxOptions o)
        {
            if (o.Gain != 0) x = Gain(x, o.Gain);
            if (o.Hp) x = HighPass(x, o.HpF);
            if (o.Dn) x = Denoise(x, o.DnA / 100.0);
            if (o.Cp) x = Compress(x, o.CpA / 100.0);
            if (o.Tr) x = Trim(x);
            if (o.Yt) x = ToLufs(x);
            else if (o.Nm) x = Normalize(x, o.NmDb);
            if (o.Fd) x = Fade(x, o.FdMs);
            return Map(x, c => c.Select(v => Math.Clamp(v, -1f, 1f)).ToArray());
        }
    }
}
