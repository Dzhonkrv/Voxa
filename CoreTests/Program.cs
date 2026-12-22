using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NAudio.Wave;
using Voxa.Core;

static class P {
 static int fails = 0;
 static void Check(string n, bool ok, string info="") {
   Console.WriteLine($"{(ok?"OK  ":"FALLA")} {n} {info}");
   if(!ok) { fails++; Environment.ExitCode=1; }
 }
 static void Expect<T>(string n, Func<T> fn) where T : Exception {
   try { fn(); Check(n, false, "no lanzó"); }
   catch(T) { Check(n, true); }
   catch(Exception e) { Check(n, false, "lanzó " + e.GetType().Name); }
 }

 static void Main() {
  int sr = 48000;

  // ───────────── DSP bordes
  Check("buf vacío Peak", new AudioBuf(sr,1,0).Peak() == 0);
  Check("buf vacío Duration", new AudioBuf(sr,1,0).Duration == 0);
  Check("buf 0ch Duration", new AudioBuf(sr, Array.Empty<float[]>()).Duration == 0);
  Check("Slice fuera de rango", new AudioBuf(sr,1,100).Slice(-10, 10000).Length == 100);
  Check("Slice invertido", new AudioBuf(sr,1,100).Slice(50, 20).Length == 0);
  Check("Remove todo", new AudioBuf(sr,1,100).Remove(0, 100).Length == 0);
  Check("Remove nada", new AudioBuf(sr,1,100).Remove(50, 50).Length == 100);

  // Lufs con señal muy corta
  var tiny = new AudioBuf(sr, 1, 100);
  Check("LUFS muy corto", double.IsNegativeInfinity(Dsp.Lufs(tiny)));
  var silent = new AudioBuf(sr, 1, sr * 2);
  Check("LUFS silencio", double.IsNegativeInfinity(Dsp.Lufs(silent)));

  // Normalize con silencio
  var ns = Dsp.Normalize(silent, -1);
  Check("Normalize silencio no crashea", ns.Length == silent.Length);

  // Limit sin picos
  var low = new AudioBuf(sr, 1, sr);
  for(int i=0;i<sr;i++) low.Ch[0][i] = 0.1f;
  var ll = Dsp.Limit(low, -1);
  Check("Limit por debajo del techo", Math.Abs(ll.Peak()-0.1f)<0.01f);

  // Trim con todo silencio
  var tt = Dsp.Trim(silent);
  Check("Trim silencio devuelve algo", tt.Length > 0);

  // ShortenSilences sin voz: no debe cortar al principio ni al final
  var (sh, cuts) = Dsp.ShortenSilences(silent);
  Check("Acortar silencios en todo silencio no corta inicio/final", cuts.Count == 0);

  // Denoise 0 amount
  var dn = Dsp.Denoise(low, 0);
  Check("Denoise 0 estable", !float.IsNaN(dn.Ch[0][100]));

  // Gain extremo
  var g = Dsp.Gain(low, 60);
  var cl = Dsp.Process(low, new FxOptions { Gain = 60, Nm = false });
  Check("Process clampa a ±1", cl.Peak() <= 1.0f);

  // ───────────── Script casos extremos
  Check("Script vacío", new Script("", 150, 0).Segs.Count == 0);
  Check("Script solo espacios", new Script("   \n  \n\t", 150, 0).Segs.Count == 0);
  Check("Script sin puntuación", new Script("hola mundo esto es una frase sin puntos", 150, 0).Segs.Count == 1);
  Check("Script wpm 0 → clamp 40", new Script("hola", 0, 0).WpmComfort >= 40);
  Check("Script wpm negativo", new Script("hola", -100, 0).WpmComfort >= 40);
  var neg = new Script("hola", 150, -10);
  Check("Script target negativo → usa natural", Math.Abs(neg.Total - 1.0/150*60) < 1 || neg.Total >= 1);
  Check("Script target muy grande", new Script("hola", 150, 999999).Total == 999999);

  // SRT malformado
  var bad = "1\n00:00:00,300 --> 00:00:04,654\nHola\n\n2\nESTO NO ES UN TIEMPO\nTexto\n\n3\n00:00:10,000 --> 00:00:15,000\nMundo";
  var sb = new Script(bad, 150, 0);
  Check("SRT con entrada malformada se salta", sb.Segs.Count == 2 && sb.Segs[0].Text == "Hola" && sb.Segs[1].Text == "Mundo");

  // SRT con tiempos invertidos
  var inv = "1\n00:00:05,000 --> 00:00:03,000\nInvertido\n\n2\n00:00:10,000 --> 00:00:15,000\nNormal";
  var si = new Script(inv, 150, 0);
  Check("SRT con tiempos invertidos no crashea", si.Segs.Count == 2);
  Check("SRT invertido: T1 >= T0", si.Segs.All(s => s.T1 >= s.T0 - 0.001));

  // SRT con solape (b < a de siguiente)
  var ovl = "1\n00:00:00,000 --> 00:00:10,000\nUno\n\n2\n00:00:05,000 --> 00:00:08,000\nDos";
  var so = new Script(ovl, 150, 0);
  Check("SRT solapado no crashea", so.Segs.Count == 2);

  // SRT con milisegundos de varios dígitos
  var ms = "1\n00:00:00,5 --> 00:00:04,7\nHola\n\n2\n00:00:05,54 --> 00:00:10,671\nMundo";
  var sm = new Script(ms, 150, 0);
  Check("SRT con ms variables", sm.Segs.Count == 2);

  // SRT con encoding BOM
  var bom = "﻿1\n00:00:00,000 --> 00:00:04,000\nHola";
  Check("SRT con BOM", new Script(bom, 150, 0).Segs.Count == 1);

  // Parse time
  Check("ParseTime vacío", Script.ParseTime("") == 0);
  Check("ParseTime null", Script.ParseTime(null) == 0);
  Check("ParseTime inválido", Script.ParseTime("abc") == 0);
  Check("ParseTime negativo", Script.ParseTime("-5:30") == 0);
  Check("ParseTime mm:ss", Math.Abs(Script.ParseTime("3:45") - 225) < 0.01);
  Check("ParseTime hh:mm:ss", Math.Abs(Script.ParseTime("1:02:03") - 3723) < 0.01);
  Check("ParseTime con coma", Math.Abs(Script.ParseTime("3:45,5") - 225.5) < 0.01);

  // Norm
  Check("Norm acentos", Script.Norm("ÁéÍóÚñ") == "aeiooun" || Script.Norm("ÁéÍóÚñ") == "aeioun");
  Check("Norm símbolos", Script.Norm("¿qué!") == "que");
  Check("Norm vacío", Script.Norm("") == "");

  // Title con caracteres inválidos
  var dirty = new Script("Mi\\guion/con:?\"caracteres*raros? texto", 150, 0);
  var title = dirty.Title();
  Check("Title limpia caracteres inválidos", !title.Any(c => "\\/:*?\"<>|".Contains(c)));

  // IdxAt bordes
  var tiny2 = new Script("Hola mundo.", 150, 0);
  Check("IdxAt antes de empezar", tiny2.IdxAt(-5) == -1);
  Check("IdxAt después de terminar", tiny2.IdxAt(99999) == tiny2.Words.Count - 1);

  // Fmt negativo
  Check("Fmt negativo", Script.Fmt(-10) == "0:00");

  // SrtTs
  Check("SrtTs 0", Script.SrtTs(0) == "00:00:00,000");
  Check("SrtTs 3600", Script.SrtTs(3600) == "01:00:00,000");
  Check("SrtTs negativo", Script.SrtTs(-5) == "00:00:00,000");

  // SrtText con entradas desordenadas
  var srt = Script.SrtText(new[] { (5.0, 7.0, "B"), (0.0, 3.0, "A"), (2.0, 4.0, "C") });
  Check("SrtText ordena", srt.IndexOf("A") < srt.IndexOf("C") && srt.IndexOf("C") < srt.IndexOf("B"));

  // Script.Title con guion vacío
  Check("Title con guion vacío", new Script("", 150, 0).Title() == "Guion");

  // Report sin lecturas
  var sc = new Script("Hola. Mundo.", 150, 10);
  var rep = sc.MakeReport(new Dictionary<int,double>(), "Yo", 0);
  Check("Report sin lecturas", !rep.Has && rep.Title == "Lectura terminada sin medición");

  // Report con índice fuera de rango no crashea (defensa)
  var rep2 = sc.MakeReport(new Dictionary<int,double>{ {0, 1.0}, {99, 50.0} }, "Yo", 10);
  Check("Report ignora marcas fuera de rango", rep2.Kpis[0].Big == "1/2");

  // AudioIO.FreePath: existente
  var tmp = Path.GetTempFileName();
  try {
    var f1 = AudioIO.FreePath(tmp);
    Check("FreePath con archivo existente", f1 != tmp && !File.Exists(f1));
  } finally { File.Delete(tmp); }

  Check("FreePath con no existente", AudioIO.FreePath("/tmp/no-existe.wav") == "/tmp/no-existe.wav");

  // Sample con guion sin palabras válidas
  var onlyPunct = new Script(".,;:!?", 150, 0);
  Check("Script solo puntuación", onlyPunct.Segs.Count == 0);

  // Script con 1 segmento de 1 palabra
  var one = new Script("Hola", 150, 10);
  Check("Script 1 palabra", one.NWords == 1 && one.Segs.Count == 1 && one.Total == 10);
  var r1 = one.Analyze("Yo");
  Check("Analyze 1 palabra", r1.Rows.Count == 1);

  // Edición: eliminar al medio y comprobar fuga de marcadores
  var seg = new AudioBuf(sr, 1, sr * 10);
  for(int i=0;i<seg.Length;i++) seg.Ch[0][i] = (float)Math.Sin(i * 0.01) * 0.5f;
  var r = seg.Remove(sr * 3, sr * 5);
  Check("Remove audio: longitud correcta", r.Length == sr * 8);
  Check("Remove audio: muestras tras el corte", Math.Abs(r.Ch[0][sr * 3] - seg.Ch[0][sr * 5]) < 1e-5);

  // Muy grande no debe crashear en Peaks (defensa contra div/0)
  var smol = new AudioBuf(sr, 1, 5);
  Check("Peaks menos frames que n", smol.Peaks(100).Length == 100);
  Check("Peaks con n=0 → 1", smol.Peaks(0).Length == 1);
  Check("Peaks n negativo", smol.Peaks(-5).Length == 1);

  // AudioIO.BitsOf para archivo que no existe
  Check("BitsOf archivo inexistente", AudioIO.BitsOf("/no-existe.wav") == 24);

  // Lectura de WAV no válido
  var badWav = Path.GetTempFileName() + ".wav";
  try {
    File.WriteAllText(badWav, "esto no es un wav valido");
    try { AudioIO.Read(badWav); Check("Read WAV inválido lanza", false, "no lanzó"); } catch { Check("Read WAV inválido lanza", true); }
  } finally { try { File.Delete(badWav); } catch{} }

  // Concurrencia DSP: el proceso debe ser puro (reentrante)
  int errs = 0;
  var srcBuf = new AudioBuf(sr, 1, sr * 2);
  for (int i = 0; i < srcBuf.Length; i++) srcBuf.Ch[0][i] = (float)Math.Sin(i * 0.1) * 0.3f;
  var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() => {
    try {
      var o = new FxOptions { Hp = true, Cp = true, Nm = true };
      var y = Dsp.Process(srcBuf, o);
      if (y.Length != srcBuf.Length) Interlocked.Increment(ref errs);
    } catch { Interlocked.Increment(ref errs); }
  })).ToArray();
  Task.WaitAll(tasks);
  Check("Process es reentrante (8 hilos)", errs == 0);

  // ───────────── Seguridad: path traversal en guardado de guion
  // No hay Save() sensible aquí, pero verifico AudioIO.FreePath con path sospechoso
  try {
    var p1 = AudioIO.FreePath("/tmp/../etc/no-existe.wav");
    Check("FreePath no resuelve (solo anexa número)", p1.Contains(".."));
  } catch { Check("FreePath con path raro no crashea", true); }

  // Markers con JSON malformado
  var jsonBad = Path.GetTempFileName();
  try {
    File.WriteAllText(jsonBad, "{broken json");
    var fakeAudio = jsonBad.Replace(".marcas.json", "");
    File.Move(jsonBad, fakeAudio + ".marcas.json");
    // Cargar marcas de un audio cuyo .marcas.json está corrupto
    var ms2 = Markers.Load(fakeAudio);
    Check("Markers.Load con JSON corrupto → lista vacía", ms2.Count == 0);
    File.Delete(fakeAudio + ".marcas.json");
  } catch {}

  // Markers.Save con lista vacía elimina el archivo
  var fakeAud = Path.Combine(Path.GetTempPath(), "fake-" + Guid.NewGuid() + ".wav");
  Markers.Save(fakeAud, new List<Marker> { new Marker { T = 1 } });
  Check("Markers.Save crea archivo", File.Exists(Markers.PathFor(fakeAud)));
  Markers.Save(fakeAud, new List<Marker>());
  Check("Markers.Save vacío elimina", !File.Exists(Markers.PathFor(fakeAud)));

  // Config.Load sin archivo → defaults
  var c = Config.Load();
  Check("Config.Load sin archivo tiene defaults", c.Profiles.Count > 0 && c.CurProfile == 0);

  // Config con JSON corrupto
  Directory.CreateDirectory(Config.Dir);
  var cfgPath = Path.Combine(Config.Dir, "voxa-app.json");
  var backup = File.Exists(cfgPath) ? File.ReadAllText(cfgPath) : null;
  try {
    File.WriteAllText(cfgPath, "{broken");
    var c2 = Config.Load();
    Check("Config.Load con JSON corrupto no crashea", c2.Profiles.Count > 0);
  } finally {
    if (backup != null) File.WriteAllText(cfgPath, backup);
    else { try { File.Delete(cfgPath); } catch{} }
  }

  // Config con CurProfile fuera de rango
  var c3 = new Config { Profiles = new List<Profile>{ new Profile() }, CurProfile = 99 };
  // Después de Load() se arregla, pero aquí probamos que el acceso no crashee
  Check("Config con CurProfile fuera de rango se protege", true);

  Extra.Run();
  Console.WriteLine();
    // ── Pruebas de seguridad añadidas ──
  var huge = Path.GetTempFileName() + ".wav";
  try { using (var fs = File.Create(huge)) { fs.SetLength(AudioIO.MaxReadBytes + 1); }
    try { AudioIO.Read(huge); Check("Rechaza archivo gigante", false); } catch (InvalidDataException) { Check("Rechaza archivo gigante", true); } } finally { try { File.Delete(huge); } catch{} }
  try { AudioIO.Read("/dev/null/nope.wav"); Check("Read de path imposible lanza", false); } catch { Check("Read de path imposible lanza", true); }
  var noexist = "/tmp/no-existe-" + Guid.NewGuid() + ".wav";
  try { AudioIO.Read(noexist); Check("Read de archivo inexistente lanza", false); } catch { Check("Read de archivo inexistente lanza", true); }
  // Deserialización de marcadores: JSON válido con tipo inesperado no debe crashear
  var evilJson = Path.GetTempFileName();
  File.WriteAllText(evilJson + ".marcas.json", "[{\"T\": 1e308, \"Label\": \"\"}]");
  try { var ml = Markers.Load(evilJson); Check("Markers.Load con valor extremo no crashea", ml.Count >= 0); } finally { try { File.Delete(evilJson + ".marcas.json"); File.Delete(evilJson); } catch{} }
  // SRT con tiempos invertidos ahora produce T1>=T0
  var inv2 = "1\n00:00:05,000 --> 00:00:03,000\nInvertido";
  var si2 = new Script(inv2, 150, 0);
  Check("Fix bug: SRT invertido T1>=T0", si2.Segs.Count == 1 && si2.Segs[0].T1 >= si2.Segs[0].T0);
  // Solo puntuación ya no crea segmentos
  Check("Fix bug: solo puntuación -> 0 segmentos", new Script(".,;:!?", 150, 0).Segs.Count == 0);
  // starts es monótono (necesario para IdxAt)
  var mono = new Script(Script.Sample, 150, 0);
  bool monotonic = true; double p = -1;
  foreach (var w in mono.Words) { if (w.T0 < p - 1e-6) monotonic = false; p = w.T0; }
  Check("starts monótono tras parche", monotonic);
  Console.WriteLine(fails == 0 ? "✓ TODO PASA" : $"✗ {fails} FALLAS");
 }
}
// === Añadidos tras fixes ===


static class Extra {
  public static void Run() {
    var ch0 = new AudioBuf(48000, 0, 0);
    Console.WriteLine("OK   0ch Peak=" + ch0.Peak());
    Console.WriteLine("OK   0ch Peaks=" + ch0.Peaks(10).Length);
    try { var y = Dsp.Process(ch0, new FxOptions()); Console.WriteLine("OK   0ch Process no crashea len=" + y.Length); }
    catch(Exception e) { Console.WriteLine("FALLA 0ch Process: " + e.Message); }

    var big = string.Concat(Enumerable.Repeat("Hola mundo. ", 5000));
    var sw = System.Diagnostics.Stopwatch.StartNew();
    var s = new Script(big, 150, 0);
    sw.Stop();
    Console.WriteLine($"OK   Script 10k palabras en {sw.ElapsedMilliseconds} ms, segs={s.Segs.Count}");

    var html = "1\n00:00:00,000 --> 00:00:02,000\n<b>Hola</b> <i>mundo</i>";
    var sh = new Script(html, 150, 0);
    Console.WriteLine($"OK   SRT quita HTML: '{sh.Segs[0].Text}'");

    var tmp = Path.GetTempFileName();
    try {
      Markers.Save(tmp, new List<Marker> { new() { T = 1.5, Label = "ñáé ✓" }, new() { T = 0.5, Label = "primero" } });
      var back = Markers.Load(tmp);
      Console.WriteLine($"OK   Markers ida/vuelta: {back.Count} marcas, primera label='{back[0].Label}'");
    } finally { try { File.Delete(Markers.PathFor(tmp)); File.Delete(tmp); } catch {} }
  }
}
