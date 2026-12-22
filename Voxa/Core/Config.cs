using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Voxa.Core
{
    public class Profile { public string Name { get; set; } = "Yo"; public int Wpm { get; set; } = 150; }

    public class Config
    {
        public string Device { get; set; }
        public int Channels { get; set; } = 1;
        public string Format { get; set; } = "WAV 24 bits";
        public string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Grabaciones Voxa");
        public int Countdown { get; set; } = 0;
        public bool Preview { get; set; } = true;
        public bool AutoEnhance { get; set; } = false;
        public int InGain { get; set; } = 0;
        public int MonVol { get; set; } = 70;
        public FxOptions Fx { get; set; } = new();
        public bool TrayOnClose { get; set; } = true;
        public bool GlobalHotkeys { get; set; } = true;
        public List<Profile> Profiles { get; set; } = new() { new Profile() };
        public int CurProfile { get; set; } = 0;
        public string Script { get; set; } = Core.Script.Sample;
        public string Dur { get; set; } = "";
        public int Lead { get; set; } = 3;
        public int FontSize { get; set; } = 44;
        public double Rate { get; set; } = 1.0;
        public bool Mirror { get; set; } = false;
        public bool RecRead { get; set; } = true;
        public bool Vad { get; set; } = true;

        public static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".voxa");
        static string FilePath => Path.Combine(Dir, "voxa-app.json");
        static readonly JsonSerializerOptions Opt = new() { WriteIndented = true };

        public static Config Load()
        {
            Config c;
            try { c = JsonSerializer.Deserialize<Config>(File.ReadAllText(FilePath)) ?? new Config(); }
            catch { c = new Config(); }
            if (c.Profiles == null || c.Profiles.Count == 0) c.Profiles = new() { new Profile() };
            if (c.CurProfile < 0 || c.CurProfile >= c.Profiles.Count) c.CurProfile = 0;
            c.Fx ??= new FxOptions();
            return c;
        }

        public void Save()
        {
            try { Directory.CreateDirectory(Dir); File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Opt)); } catch { }
        }
    }

    public class Marker { public double T { get; set; } public string Label { get; set; } = ""; }

    /// <summary>Marcadores guardados junto al audio: «archivo.wav.marcas.json».</summary>
    public static class Markers
    {
        public static string PathFor(string audio) => audio + ".marcas.json";

        public static List<Marker> Load(string audio)
        {
            try { return JsonSerializer.Deserialize<List<Marker>>(File.ReadAllText(PathFor(audio))) ?? new(); }
            catch { return new(); }
        }

        public static void Save(string audio, List<Marker> m)
        {
            try
            {
                if (m == null || m.Count == 0) { if (File.Exists(PathFor(audio))) File.Delete(PathFor(audio)); return; }
                File.WriteAllText(PathFor(audio), JsonSerializer.Serialize(m.OrderBy(x => x.T).ToList()));
            }
            catch { }
        }

        /// <summary>Mueve los archivos que acompañan al audio (marcas y subtítulos) cuando se renombra o borra.</summary>
        public static IEnumerable<string> Companions(string audio)
        {
            yield return PathFor(audio);
            yield return Path.ChangeExtension(audio, ".srt");
        }
    }
}
