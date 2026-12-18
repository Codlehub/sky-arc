// Общая часть проверок паритета рендера (пара к render_parity_lib.js): журнал вызовов canvas (Ctx.Log),
// заглушки картинок с настоящими размерами из файлов проекта, ГСЧ mulberry32 как Math.random в генераторе,
// свёртка журнала (SHA-1 после нормализации чисел) и поиск первой несовпавшей строки.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.RenderTests {

// data/ проекта (как FileDataSource в SkyArc.Tests).
public sealed class FileData : IDataSource {
  public readonly string DataDir;
  public FileData(string root) { DataDir = Path.Combine(root, "data"); }
  public string ReadText(string path) {
    string p = Path.Combine(DataDir, path.Replace('/', Path.DirectorySeparatorChar));
    return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : null;
  }
  public IEnumerable<string> ListNavMaps() {
    foreach (var f in Directory.GetFiles(Path.Combine(DataDir, "nav"), "*.json")) yield return Path.GetFileNameWithoutExtension(f);
  }
}

// Картинка-заглушка: имя — путь (как __name у подставного Image), размер — из заголовка файла.
public sealed class StubImage : IImage {
  public int Width { get; set; }
  public int Height { get; set; }
  public string Name { get; set; }
}

// Math.random генератора эталона (mulberry32).
public sealed class Mulberry : IRandomSource {
  uint s;
  public Mulberry(uint seed) { s = seed; }
  public double Next() {
    unchecked {
      s += 0x6D2B79F5u;
      uint t = s;
      t = (t ^ (t >> 15)) * (t | 1);
      t ^= t + (t ^ (t >> 7)) * (t | 61);
      return (t ^ (t >> 14)) / 4294967296.0;
    }
  }
}

public static class RenderParity {
  public static readonly string Root = FindRoot();
  public static readonly string Here = FindHere();
  static string FindRoot() {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "heroes.json"))) d = d.Parent;
    if (d == null) throw new Exception("Не найдена папка data/ проекта");
    return d.FullName;
  }
  // папка с эталонами (там, где лежит render_parity_lib.js)
  static string FindHere() {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, "render_parity_lib.js"))) d = d.Parent;
    if (d == null) throw new Exception("Не найдена папка SkyArc.RenderTests (render_parity_lib.js)");
    return d.FullName;
  }

  // ---------- картинки ----------
  static readonly Dictionary<string, int[]> sizes = new Dictionary<string, int[]>();
  // размер из заголовка PNG / WebP (как imageSize в fake_canvas.js); null — файла нет или формат не тот
  public static int[] ImageSize(string file) {
    int[] r;
    if (sizes.TryGetValue(file, out r)) return r;
    r = null;
    byte[] b = new byte[64];
    if (File.Exists(file)) {
      using (var f = File.OpenRead(file)) { int got = 0, k; while (got < 64 && (k = f.Read(b, got, 64 - got)) > 0) got += k; }
      uint Be(int o) { return (uint)(b[o] << 24 | b[o + 1] << 16 | b[o + 2] << 8 | b[o + 3]); }
      int Le(int o, int n) { int v = 0; for (int i = n - 1; i >= 0; i--) v = v << 8 | b[o + i]; return v; }
      string Ascii(int o) { return Encoding.ASCII.GetString(b, o, 4); }
      if (Be(0) == 0x89504e47) r = new[] { (int)Be(16), (int)Be(20) };
      else if (Ascii(0) == "RIFF" && Ascii(8) == "WEBP") {
        string kind = Ascii(12);
        if (kind == "VP8X") r = new[] { 1 + Le(24, 3), 1 + Le(27, 3) };
        else if (kind == "VP8L") { uint v = (uint)Le(21, 4); r = new[] { 1 + (int)(v & 0x3fff), 1 + (int)((v >> 14) & 0x3fff) }; }
        else if (kind == "VP8 ") r = new[] { Le(26, 2) & 0x3fff, Le(28, 2) & 0x3fff };
      }
    }
    sizes[file] = r;
    return r;
  }
  public static IImage LoadStub(string src) {
    int[] s = ImageSize(Path.Combine(Root, src.Split('?')[0]));
    return s == null ? null : new StubImage { Name = src, Width = s[0], Height = s[1] };
  }
  // картинок нет (сценарии noImages): любая загрузка — ошибка
  public static IImage LoadNone(string src) { return null; }

  // ---------- числа и строки как в JS ----------
  public static string S(double v) { return Js.Str(v == 0 ? 0 : v); }
  public static string S(string v) { return v ?? "null"; }
  public static string B(bool v) { return v ? "true" : "false"; }
  public static string Arr(double[] a) {
    if (a == null) return "null";
    var t = new string[a.Length];
    for (int i = 0; i < a.Length; i++) t[i] = S(a[i]);
    return "[" + string.Join(",", t) + "]";
  }
  public static string ImgName(IImage o) { return o == null ? "null" : o.Name + " " + o.Width + "x" + o.Height; }

  // ---------- свёртка ----------
  static readonly Regex NUM = new Regex(@"(?<![#A-Za-z0-9_.])-?[0-9]+(?:\.[0-9]+)?e[-+]?[0-9]+|(?<![#A-Za-z0-9_.])-?[0-9]+\.[0-9]{7,}", RegexOptions.Compiled | RegexOptions.CultureInvariant);
  public static string Norm(string line) {
    if (line.Length > 0 && line[0] == '#') return line;
    return NUM.Replace(line, (m) => { double r = Math.Floor(Js.Num(m.Value) * 1e6 + 0.5) / 1e6; return Js.Str(r == 0 ? 0 : r); });
  }
  public static string Sha1(List<string> lines, bool norm) {
    using (var h = SHA1.Create()) {
      var enc = new UTF8Encoding(false);
      foreach (var l in lines) { byte[] b = enc.GetBytes((norm ? Norm(l) : l) + "\n"); h.TransformBlock(b, 0, b.Length, null, 0); }
      h.TransformFinalBlock(new byte[0], 0, 0);
      var sb = new StringBuilder();
      foreach (byte x in h.Hash) sb.Append(x.ToString("x2"));
      return sb.ToString();
    }
  }

  public static JObject LoadJson(string file) {
    string p = Path.Combine(Here, file);
    if (!File.Exists(p)) throw new Exception("Не найден " + file + " (его пишет node parity_render_<часть>_gen.js)");
    using (var r = new JsonTextReader(new StringReader(File.ReadAllText(p, Encoding.UTF8))) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double })
      return JObject.Load(r);
  }

  // Полный журнал сценария из JS: генератор по --dump i пишет parity_render_<часть>.dump.<i>.log. Уже лежащий файл
  // (запущен руками) читается как есть и остаётся; созданный здесь — удаляется после чтения, чтобы не устареть.
  static List<string> Dump(string part, int i) {
    string file = Path.Combine(Here, "parity_render_" + part + ".dump." + i + ".log");
    bool mine = !File.Exists(file);
    if (mine) {
      try {
        var psi = new ProcessStartInfo("node", "\"" + Path.Combine(Here, "parity_render_" + part + "_gen.js") + "\" --dump " + i) { WorkingDirectory = Here, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(); }
      } catch (Exception) { }
    }
    if (!File.Exists(file)) return null;
    var lines = new List<string>(File.ReadAllText(file, Encoding.UTF8).Split('\n'));
    if (lines.Count > 0 && lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
    if (mine) File.Delete(file);
    return lines;
  }

  // Прогон всех сценариев эталона: reset(sc) — перед сценарием (кэши, ГСЧ, заглушки), op(sc, data) — сам сценарий.
  public static int Run(string part, Action<JObject> reset, Action<JObject, Action<string>> op, string only = null) {
    JObject E = LoadJson("parity_render_" + part + ".json");
    var scs = (JArray)E["scenarios"];
    int fails = 0, n = 0; long total = 0;
    var t0 = DateTime.Now;
    var lines = new List<string>();
    for (int i = 0; i < scs.Count; i++) {
      var sc = (JObject)scs[i];
      if (only != null && only != i.ToString()) continue;
      n++;
      string name = (string)sc["name"];
      lines.Clear();
      string err = null;
      try {
        reset(sc);
        Canvas.ResetIds();
        Ctx.Log = (s) => lines.Add(s);
        op(sc, (s) => lines.Add("# " + s));
      } catch (Exception e) {
        err = e.GetType().Name + ": " + e.Message + " | " + e.StackTrace.Split('\n')[0].Trim();
      } finally { Ctx.Log = null; }
      total += lines.Count;
      int expN = (int)sc["lines"];
      bool ok = err == null && lines.Count == expN && Sha1(lines, true) == (string)sc["hash"];
      if (ok) continue;
      fails++;
      Console.WriteLine("FAIL #" + i + " «" + name + "»: строк " + lines.Count + " (JS " + expN + ")" + (err != null ? ", исключение " + err : ""));
      // первая несовпавшая строка: сначала в сохранённом начале журнала, потом в полном журнале JS
      var head = (JArray)sc["head"];
      int at = -1; string js = null, cs = null;
      for (int k = 0; k < head.Count; k++) {
        string a = (string)head[k], b = k < lines.Count ? lines[k] : "<нет строки>";
        if (Norm(a) != Norm(b)) { at = k; js = a; cs = b; break; }
      }
      if (at < 0) {
        var full = Dump(part, i);
        if (full == null) Console.WriteLine("    первые " + head.Count + " строк совпали; полный журнал JS не получен (node parity_render_" + part + "_gen.js --dump " + i + ")");
        else for (int k = 0; k < Math.Max(full.Count, lines.Count); k++) {
          string a = k < full.Count ? full[k] : "<нет строки>", b = k < lines.Count ? lines[k] : "<нет строки>";
          if (Norm(a) != Norm(b)) { at = k; js = a; cs = b; break; }
        }
      }
      if (at >= 0) Console.WriteLine("    строка " + (at + 1) + ":\n      JS: " + js + "\n      C#: " + cs);
    }
    Console.WriteLine("render " + part + ": сценариев " + n + ", строк журнала " + total + ", расхождений " + fails + ", " + (DateTime.Now - t0).TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " с");
    return fails == 0 ? 0 : 1;
  }
}

}
