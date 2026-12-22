using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NAudio.CoreAudioApi;
using NAudio.MediaFoundation;
using NAudio.Wave;
using Voxa.Core;

namespace Voxa.Audio
{
    public record DeviceInfo(string Id, string Name);

    public static class Devices
    {
        public static List<DeviceInfo> Inputs()
        {
            try
            {
                using var en = new MMDeviceEnumerator();
                return en.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active).Select(d => new DeviceInfo(d.ID, d.FriendlyName)).ToList();
            }
            catch { return new(); }
        }

        public static MMDevice Get(string id)
        {
            var en = new MMDeviceEnumerator();
            if (!string.IsNullOrEmpty(id)) { try { return en.GetDevice(id); } catch { } }
            return en.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Console);
        }

        public static string NameOf(string id)
        {
            try { return Get(id).FriendlyName; } catch { return "Micrófono predeterminado"; }
        }
    }

    public static class Formats
    {
        public static readonly string[] All = { "WAV 16 bits", "WAV 24 bits", "WAV 32 bits (flotante)", "MP3 192 kbps", "MP3 320 kbps" };
        public static bool IsMp3(string f) => f.StartsWith("MP3");
        public static int Bits(string f) => f.Contains("16") ? 16 : f.Contains("32") ? 32 : 24;
        public static int Kbps(string f) => f.Contains("320") ? 320 : 192;
    }

    public static class Mp3
    {
        static bool started;
        public static void Startup() { if (!started) { try { MediaFoundationApi.Startup(); started = true; } catch { } } }

        /// <summary>Codifica un WAV a MP3 con el codificador de Windows.</summary>
        public static void FromWav(string wav, string mp3, int kbps)
        {
            Startup();
            using var r = new WaveFileReader(wav);
            MediaFoundationEncoder.EncodeToMp3(r, mp3, kbps * 1000);
        }

        public static void Write(string mp3, AudioBuf b, int kbps = 192)
        {
            var tmp = Path.Combine(Path.GetTempPath(), "voxa-" + Guid.NewGuid().ToString("N") + ".wav");
            try { AudioIO.WriteWav(tmp, b, 16); FromWav(tmp, mp3, kbps); }
            finally { try { File.Delete(tmp); } catch { } }
        }

        public static int KbpsOf(string path)
        {
            try { using var r = new MediaFoundationReader(path); return Math.Max(128, r.WaveFormat.AverageBytesPerSecond * 8 / 1000); }
            catch { return 192; }
        }
    }

    /// <summary>Escucharse en vivo con poca latencia.</summary>
    public sealed class Monitor
    {
        WasapiOut wo;
        BufferedWaveProvider bwp;
        public float Vol = 1;
        public bool Active => wo != null;

        public void Start(int rate)
        {
            Stop();
            bwp = new BufferedWaveProvider(WaveFormat.CreateIeeeFloatWaveFormat(rate, 2))
            { DiscardOnBufferOverflow = true, BufferDuration = TimeSpan.FromMilliseconds(400), ReadFully = true };
            wo = new WasapiOut(AudioClientShareMode.Shared, true, 30);
            wo.Init(bwp);
            wo.Play();
        }

        public void Stop()
        {
            var w = wo; wo = null;
            try { w?.Stop(); w?.Dispose(); } catch { }
            bwp = null;
        }

        public void Feed(float[] s, int frames, int ch)
        {
            var b = bwp;
            if (b == null) return;
            var bytes = new byte[frames * 2 * 4];
            for (int i = 0; i < frames; i++)
            {
                float l = s[i * ch] * Vol, r = ch > 1 ? s[i * ch + 1] * Vol : l;
                BitConverter.TryWriteBytes(new Span<byte>(bytes, i * 8, 4), l);
                BitConverter.TryWriteBytes(new Span<byte>(bytes, i * 8 + 4, 4), r);
            }
            if (b.BufferedDuration.TotalMilliseconds > 150) b.ClearBuffer();
            b.AddSamples(bytes, 0, bytes.Length);
        }
    }

    /// <summary>Captura del micrófono, medidores y escritura del archivo.</summary>
    public sealed class Recorder
    {
        WasapiCapture cap;
        WaveFormat devFmt;
        WaveFileWriter writer;
        readonly object lk = new();
        string tempWav, finalPath, format;

        public int Rate = 48000, Channels = 1;
        public float Gain = 1;
        public volatile float PeakLvl, Rms;
        public double LastClip = -10;
        public readonly ConcurrentQueue<float> Peaks = new();
        public Monitor Mon;
        public bool Writing, Paused;
        public long Frames;
        public string PathOut, Error;
        readonly List<Marker> marks = new();
        readonly object marksLk = new();
        /// <summary>Copia defensiva: segura para iterar aunque la grabación siga añadiendo.</summary>
        public List<Marker> Marks { get { lock (marksLk) return new List<Marker>(marks); } }
        public int MarksCount { get { lock (marksLk) return marks.Count; } }

        public bool Open => cap != null;
        public double Seconds => Rate > 0 ? (double)Frames / Rate : 0;

        public void OpenStream(string deviceId, int channels)
        {
            Close();
            var dev = Devices.Get(deviceId);
            var c = new WasapiCapture(dev, true, 20);
            devFmt = c.WaveFormat;
            Rate = devFmt.SampleRate;
            Channels = channels;
            c.DataAvailable += OnData;
            c.RecordingStopped += (_, e) => { if (e.Exception != null) Error = e.Exception.Message; };
            c.StartRecording();
            cap = c;
        }

        public void Close()
        {
            var c = cap; cap = null;
            if (c != null) { try { c.StopRecording(); c.Dispose(); } catch { } }
            PeakLvl = Rms = 0;
        }

        float Sample(byte[] buf, int off)
        {
            int bits = devFmt.BitsPerSample;
            bool isFloat = devFmt.Encoding == WaveFormatEncoding.IeeeFloat || (devFmt.Encoding == WaveFormatEncoding.Extensible && bits == 32);
            if (isFloat) return BitConverter.ToSingle(buf, off);
            if (bits == 16) return BitConverter.ToInt16(buf, off) / 32768f;
            if (bits == 24) return ((buf[off] | buf[off + 1] << 8 | (sbyte)buf[off + 2] << 16)) / 8388608f;
            if (bits == 32) return BitConverter.ToInt32(buf, off) / 2147483648f;
            return 0;
        }

        void OnData(object s, WaveInEventArgs e)
        {
            int bps = devFmt.BitsPerSample / 8, dch = devFmt.Channels, frames = e.BytesRecorded / (bps * dch);
            if (frames <= 0) return;
            int ch = Channels;
            var outS = new float[frames * ch];
            float pk = 0; double ss = 0; float g = Gain;
            for (int i = 0; i < frames; i++)
            {
                int o = i * bps * dch;
                float a = Sample(e.Buffer, o), b = dch > 1 ? Sample(e.Buffer, o + bps) : a;
                if (ch == 1) { float m = (dch > 1 ? (a + b) * 0.5f : a) * g; outS[i] = m; pk = Math.Max(pk, Math.Abs(m)); ss += m * m; }
                else
                {
                    a *= g; b *= g; outS[i * 2] = a; outS[i * 2 + 1] = b;
                    pk = Math.Max(pk, Math.Max(Math.Abs(a), Math.Abs(b))); ss += (a * a + b * b) * 0.5;
                }
            }
            PeakLvl = pk;
            Rms = (float)Math.Sqrt(ss / frames);
            Peaks.Enqueue(pk);
            while (Peaks.Count > 4000) Peaks.TryDequeue(out _);
            if (pk >= 0.999f) LastClip = Environment.TickCount64 / 1000.0;
            // Recorta antes de enviar, tanto al monitor como al disco, para evitar distorsión con ganancia alta
            for (int i = 0; i < outS.Length; i++) outS[i] = Math.Clamp(outS[i], -1f, 1f);
            try { Mon?.Feed(outS, frames, ch); } catch { }
            lock (lk)
            {
                if (!Writing || Paused || writer == null) return;
                try { writer.WriteSamples(outS, 0, outS.Length); Frames += frames; }
                catch (Exception ex) { Error = ex.Message; }
            }
        }

        public void Begin(string path, string fmt)
        {
            format = fmt;
            finalPath = path;
            lock (marksLk) marks.Clear();
            Error = null;
            WaveFileWriter w;
            if (Formats.IsMp3(fmt))
            {
                tempWav = Path.Combine(Path.GetDirectoryName(path), "." + Path.GetFileNameWithoutExtension(path) + ".grabando.wav");
                w = new WaveFileWriter(tempWav, new WaveFormat(Rate, 16, Channels));
            }
            else
            {
                tempWav = null;
                int bits = Formats.Bits(fmt);
                w = new WaveFileWriter(path, bits == 32 ? WaveFormat.CreateIeeeFloatWaveFormat(Rate, Channels) : new WaveFormat(Rate, bits, Channels));
            }
            lock (lk) { writer = w; Frames = 0; Paused = false; Writing = true; }
            PathOut = path;
        }

        public void AddMark(string label = "")
        {
            if (!Writing) return;
            lock (marksLk) marks.Add(new Marker { T = Seconds, Label = label });
        }

        /// <summary>Cierra el archivo. Si es MP3, lo codifica (llamar fuera del hilo de la interfaz).</summary>
        public string Finish()
        {
            lock (lk) { Writing = false; Paused = false; writer?.Dispose(); writer = null; }
            if (tempWav != null)
            {
                try { Mp3.FromWav(tempWav, finalPath, Formats.Kbps(format)); }
                catch (Exception ex)
                {
                    // Sin codificador MP3: se conserva el WAV
                    Error = "No se pudo crear el MP3 (" + ex.Message + "). Se guardó en WAV.";
                    finalPath = Path.ChangeExtension(finalPath, ".wav");
                    finalPath = AudioIO.FreePath(finalPath);
                    File.Move(tempWav, finalPath);
                }
                try { if (File.Exists(tempWav)) File.Delete(tempWav); } catch { }
            }
            Markers.Save(finalPath, Marks);
            return finalPath;
        }
    }

    /// <summary>Reproduce audio en memoria (permite reproducir ediciones sin guardar).</summary>
    public sealed class Player
    {
        sealed class Prov : ISampleProvider
        {
            public AudioBuf B; public volatile int Pos; public int End;
            public WaveFormat WaveFormat { get; init; }
            public int Read(float[] buf, int offset, int count)
            {
                int ch = Math.Min(2, B.Channels), frames = Math.Min(count / ch, End - Pos);
                if (frames <= 0) return 0;
                int k = offset, p = Pos;
                for (int i = 0; i < frames; i++)
                    for (int c = 0; c < ch; c++) buf[k++] = B.Ch[c][p + i];
                Pos = p + frames;
                return frames * ch;
            }
        }

        WaveOutEvent wo;
        Prov prov;
        public AudioBuf Buf { get; private set; }
        public string Path;
        int cursor;
        public event Action Finished;

        public bool Playing => wo != null && wo.PlaybackState == PlaybackState.Playing;
        public int Pos => prov != null && wo != null ? prov.Pos : cursor;
        public double Duration => Buf?.Duration ?? 0;

        public void Load(AudioBuf b, string path = null) { Stop(); Buf = b; Path = path; cursor = 0; }

        public void Unload() { Stop(); Buf = null; Path = null; cursor = 0; }

        public void Play(int from = -1, int to = -1)
        {
            if (Buf == null || Buf.Length == 0) return;
            Halt();
            int start = from >= 0 ? from : cursor;
            if (start >= Buf.Length - 1) start = 0;
            prov = new Prov { B = Buf, Pos = start, End = to > start ? Math.Min(to, Buf.Length) : Buf.Length, WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(Buf.Rate, Math.Min(2, Buf.Channels)) };
            var w = new WaveOutEvent { DesiredLatency = 120 };
            w.Init(new NAudio.Wave.SampleProviders.SampleToWaveProvider16(prov));
            w.PlaybackStopped += (_, _) =>
            {
                if (w != wo) return;
                cursor = prov.Pos >= prov.End ? (prov.End >= Buf.Length ? 0 : prov.End) : prov.Pos;
                bool ended = prov.Pos >= prov.End;
                Halt();
                if (ended) Finished?.Invoke();
            };
            wo = w;
            w.Play();
        }

        void Halt()
        {
            var w = wo; wo = null;
            if (w != null) { try { w.Stop(); } catch { } w.Dispose(); }
        }

        public void Pause() { if (wo != null) { cursor = prov.Pos; Halt(); } }

        public void Stop() { Halt(); cursor = 0; }

        public void Seek(int sample)
        {
            if (Buf == null) return;
            sample = Math.Clamp(sample, 0, Math.Max(0, Buf.Length - 1));
            cursor = sample;
            if (prov != null && wo != null) prov.Pos = sample;
        }
    }
}
