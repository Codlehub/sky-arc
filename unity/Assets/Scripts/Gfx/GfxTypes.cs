// Общие типы рисования: цвет, матрица, градиент, кисть, шрифт, поверхность (цель рисования) и её фабрика.
// Здесь нет UnityEngine: рендер игры (порт src/render/*.js) рисует через Ctx — тот же набор команд, что у canvas 2D
// в браузере, — а сам вывод делает реализация ISurface (в Unity — текстура RenderTexture, в тестах — пустышка).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SkyArc.Gfx {

// Числа в строки и обратно так же, как в JS (точка — разделитель при любой культуре).
public static class Js {
  static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
  // String(v) в JS: целые — без дробной части, остальные — кратчайшая запись.
  public static string Str(double v) {
    if (double.IsNaN(v)) return "NaN";
    if (double.IsInfinity(v)) return v > 0 ? "Infinity" : "-Infinity";
    if (v == Math.Floor(v) && Math.Abs(v) < 1e15) return ((long)v).ToString(Inv);
    string s = v.ToString("R", Inv);
    if (s.IndexOf('E') < 0) return s;
    // малые и большие числа без экспоненты, как в JS в диапазоне 1e-6…1e21
    if (Math.Abs(v) >= 1e-6 && Math.Abs(v) < 1e21) return v.ToString("0.####################", Inv);
    return s.Replace("E+", "e+").Replace("E-", "e-");
  }
  // v.toFixed(n)
  public static string Fixed(double v, int n) { return v.ToString("F" + n, Inv); }
  public static double Num(string s) { double v; return double.TryParse(s, NumberStyles.Float, Inv, out v) ? v : double.NaN; }
}

public struct Rgba {
  public float R, G, B, A;
  public Rgba(float r, float g, float b, float a) { R = r; G = g; B = b; A = a; }
}

// Цвет из строки CSS: #rgb, #rgba, #rrggbb, #rrggbbaa, rgb(), rgba(), несколько имён.
public static class CssColor {
  static readonly Dictionary<string, Rgba> cache = new Dictionary<string, Rgba>();
  static readonly Dictionary<string, string> names = new Dictionary<string, string> {
    { "black", "#000000" }, { "white", "#ffffff" }, { "red", "#ff0000" }, { "green", "#008000" }, { "blue", "#0000ff" },
    { "yellow", "#ffff00" }, { "gold", "#ffd700" }, { "orange", "#ffa500" }, { "gray", "#808080" }, { "grey", "#808080" },
    { "silver", "#c0c0c0" }, { "purple", "#800080" }, { "cyan", "#00ffff" }, { "magenta", "#ff00ff" }, { "transparent", "#00000000" },
  };
  static int Hex(char c) { return c <= '9' ? c - '0' : (c | 32) - 'a' + 10; }

  public static Rgba Parse(string s) {
    if (string.IsNullOrEmpty(s)) return new Rgba(0, 0, 0, 1);
    Rgba v;
    if (cache.TryGetValue(s, out v)) return v;
    v = ParseRaw(s);
    // запоминаем всё: постоянные rgba(…) в HUD и окнах иначе разбирались бы каждый кадр (Substring/Split — мусор);
    // строки, собранные на лету (rgba с дробью), могут переполнить словарь — тогда он начинается заново
    if (cache.Count >= 8192) cache.Clear();
    cache[s] = v;
    return v;
  }
  static Rgba ParseRaw(string s) {
    s = s.Trim();
    if (s.Length > 0 && s[0] == '#') {
      int n = s.Length - 1;
      if (n == 3 || n == 4) {
        float r = Hex(s[1]) * 17 / 255f, g = Hex(s[2]) * 17 / 255f, b = Hex(s[3]) * 17 / 255f;
        return new Rgba(r, g, b, n == 4 ? Hex(s[4]) * 17 / 255f : 1);
      }
      if (n == 6 || n == 8) {
        float r = (Hex(s[1]) * 16 + Hex(s[2])) / 255f, g = (Hex(s[3]) * 16 + Hex(s[4])) / 255f, b = (Hex(s[5]) * 16 + Hex(s[6])) / 255f;
        return new Rgba(r, g, b, n == 8 ? (Hex(s[7]) * 16 + Hex(s[8])) / 255f : 1);
      }
      return new Rgba(0, 0, 0, 1);
    }
    int p = s.IndexOf('('), q = s.LastIndexOf(')');
    if (p > 0 && q > p && s.StartsWith("rgb", StringComparison.Ordinal)) {
      var parts = s.Substring(p + 1, q - p - 1).Split(new[] { ',', ' ', '/' }, StringSplitOptions.RemoveEmptyEntries);
      if (parts.Length >= 3) {
        float a = 1;
        if (parts.Length >= 4) a = parts[3].EndsWith("%", StringComparison.Ordinal) ? (float)(Js.Num(parts[3].TrimEnd('%')) / 100) : (float)Js.Num(parts[3]);
        if (float.IsNaN(a)) a = 1;
        return new Rgba(Ch(parts[0]), Ch(parts[1]), Ch(parts[2]), Math.Max(0, Math.Min(1, a)));
      }
    }
    string hex;
    if (names.TryGetValue(s.ToLowerInvariant(), out hex)) return ParseRaw(hex);
    return new Rgba(0, 0, 0, 1);
  }
  static float Ch(string t) {
    double v = t.EndsWith("%", StringComparison.Ordinal) ? Js.Num(t.TrimEnd('%')) * 2.55 : Js.Num(t);
    if (double.IsNaN(v)) v = 0;
    return (float)(Math.Max(0, Math.Min(255, v)) / 255);
  }
}

// Аффинная матрица canvas: x' = A·x + C·y + E, y' = B·x + D·y + F.
public struct Mat2D {
  public double A, B, C, D, E, F;
  public static readonly Mat2D Identity = new Mat2D { A = 1, D = 1 };
  public Mat2D(double a, double b, double c, double d, double e, double f) { A = a; B = b; C = c; D = d; E = e; F = f; }
  // this · m: сначала применяется m, потом this (так canvas дописывает преобразования).
  public Mat2D Mul(in Mat2D m) {
    return new Mat2D(A * m.A + C * m.B, B * m.A + D * m.B, A * m.C + C * m.D, B * m.C + D * m.D, A * m.E + C * m.F + E, B * m.E + D * m.F + F);
  }
  public void Apply(double x, double y, out double ox, out double oy) { ox = A * x + C * y + E; oy = B * x + D * y + F; }
  public double Det { get { return A * D - B * C; } }
  public bool Invert(out Mat2D inv) {
    double det = Det;
    if (det == 0 || double.IsNaN(det)) { inv = Identity; return false; }
    double k = 1 / det;
    inv = new Mat2D(D * k, -B * k, -C * k, A * k, (C * F - D * E) * k, (B * E - A * F) * k);
    return true;
  }
  // средний масштаб (для толщины линий и точности дуг)
  public double Scale { get { return Math.Sqrt(Math.Abs(Det)); } }
}

public sealed class Gradient {
  public bool Radial;
  public double X0, Y0, R0, X1, Y1, R1;
  public readonly List<double> Offsets = new List<double>();
  public readonly List<Rgba> Colors = new List<Rgba>();
  public int Id;   // номер в журнале вызовов
  public void AddColorStop(double offset, string color) {
    if (Ctx.Log != null) Ctx.Log("grad" + Id + ".addColorStop(" + Ctx.N(offset) + "," + color + ")");
    // стопы — по возрастанию; равные идут в порядке добавления
    int i = Offsets.Count;
    while (i > 0 && Offsets[i - 1] > offset) i--;
    Offsets.Insert(i, offset);
    Colors.Insert(i, CssColor.Parse(color));
  }
  // цвет в точке t (0…1) — для реализаций, считающих градиент на процессоре
  public Rgba At(double t) {
    int n = Offsets.Count;
    if (n == 0) return new Rgba(0, 0, 0, 0);
    if (t <= Offsets[0]) return Colors[0];
    if (t >= Offsets[n - 1]) return Colors[n - 1];
    for (int i = 1; i < n; i++) {
      if (t > Offsets[i]) continue;
      double span = Offsets[i] - Offsets[i - 1];
      float k = span <= 0 ? 1 : (float)((t - Offsets[i - 1]) / span);
      Rgba a = Colors[i - 1], b = Colors[i];
      // смешение — в предумноженном виде, как в браузере
      float al = a.A + (b.A - a.A) * k;
      if (al <= 0) return new Rgba(0, 0, 0, 0);
      return new Rgba((a.R * a.A + (b.R * b.A - a.R * a.A) * k) / al, (a.G * a.A + (b.G * b.A - a.G * a.A) * k) / al, (a.B * a.A + (b.B * b.A - a.B * a.A) * k) / al, al);
    }
    return Colors[n - 1];
  }
}

// fillStyle / strokeStyle: строка цвета или градиент.
public struct Paint {
  public string Css;
  public Gradient Grad;
  public static implicit operator Paint(string css) { return new Paint { Css = css }; }
  public static implicit operator Paint(Gradient g) { return new Paint { Grad = g }; }
  public override string ToString() { return Grad != null ? "grad" + Grad.Id : Css; }
}

public enum Blend { SourceOver, Lighter, DestinationOut, DestinationIn, SourceIn, SourceAtop, SoftLight, Clear, Copy }

// Цветовой фильтр CSS (hue-rotate, brightness, saturate, grayscale, contrast…) — матрица 4×5 по строкам: r, g, b, a.
public sealed class ColorFilter {
  public readonly float[] M = { 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0 };
  static readonly Dictionary<string, ColorFilter> cache = new Dictionary<string, ColorFilter>();

  public static ColorFilter Parse(string css) {
    if (string.IsNullOrEmpty(css) || css == "none") return null;
    ColorFilter f;
    if (cache.TryGetValue(css, out f)) return f;
    f = new ColorFilter();
    int i = 0;
    while (i < css.Length) {
      int p = css.IndexOf('(', i);
      if (p < 0) break;
      int q = css.IndexOf(')', p);
      if (q < 0) break;
      string name = css.Substring(i, p - i).Trim(), arg = css.Substring(p + 1, q - p - 1).Trim();
      f.Append(name, arg);
      i = q + 1;
    }
    cache[css] = f;
    return f;
  }
  static double Amount(string a) {
    if (a.EndsWith("%", StringComparison.Ordinal)) return Js.Num(a.TrimEnd('%')) / 100;
    return a.Length == 0 ? 1 : Js.Num(a);
  }
  void Append(string name, string arg) {
    double[] m = null;
    double v;
    switch (name) {
      case "brightness": v = Amount(arg); m = new double[] { v, 0, 0, 0, 0, 0, v, 0, 0, 0, 0, 0, v, 0, 0, 0, 0, 0, 1, 0 }; break;
      case "contrast": { v = Amount(arg); double o = 0.5 - 0.5 * v; m = new double[] { v, 0, 0, 0, o, 0, v, 0, 0, o, 0, 0, v, 0, o, 0, 0, 0, 1, 0 }; break; }
      case "opacity": v = Amount(arg); m = new double[] { 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, v, 0 }; break;
      case "invert": { v = Amount(arg); double k = 1 - 2 * v; m = new double[] { k, 0, 0, 0, v, 0, k, 0, 0, v, 0, 0, k, 0, v, 0, 0, 0, 1, 0 }; break; }
      case "saturate": v = Amount(arg); m = Sat(v); break;
      case "grayscale": v = 1 - Math.Min(1, Amount(arg)); m = Sat(v); break;
      case "sepia": {
        v = 1 - Math.Min(1, Amount(arg));
        m = new double[] {
          0.393 + 0.607 * v, 0.769 - 0.769 * v, 0.189 - 0.189 * v, 0, 0,
          0.349 - 0.349 * v, 0.686 + 0.314 * v, 0.168 - 0.168 * v, 0, 0,
          0.272 - 0.272 * v, 0.534 - 0.534 * v, 0.131 + 0.869 * v, 0, 0,
          0, 0, 0, 1, 0 };
        break;
      }
      // не CSS: сплошной цвет с прозрачностью картинки (силуэт для контура, Anim.Direct)
      case "sa-solid": { var c = CssColor.Parse(arg); m = new double[] { 0, 0, 0, 0, c.R, 0, 0, 0, 0, c.G, 0, 0, 0, 0, c.B, 0, 0, 0, 1, 0 }; break; }
      case "hue-rotate": {
        double deg = arg.EndsWith("deg", StringComparison.Ordinal) ? Js.Num(arg.Substring(0, arg.Length - 3)) : arg.EndsWith("rad", StringComparison.Ordinal) ? Js.Num(arg.Substring(0, arg.Length - 3)) * 180 / Math.PI : arg.EndsWith("turn", StringComparison.Ordinal) ? Js.Num(arg.Substring(0, arg.Length - 4)) * 360 : Js.Num(arg);
        double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a);
        m = new double[] {
          0.213 + c * 0.787 - s * 0.213, 0.715 - c * 0.715 - s * 0.715, 0.072 - c * 0.072 + s * 0.928, 0, 0,
          0.213 - c * 0.213 + s * 0.143, 0.715 + c * 0.285 + s * 0.140, 0.072 - c * 0.072 - s * 0.283, 0, 0,
          0.213 - c * 0.213 - s * 0.787, 0.715 - c * 0.715 + s * 0.715, 0.072 + c * 0.928 + s * 0.072, 0, 0,
          0, 0, 0, 1, 0 };
        break;
      }
    }
    if (m == null) return;   // blur, drop-shadow и прочее — без изменения цвета
    // новая матрица применяется после уже набранных: M = m · M
    var r = new float[20];
    for (int row = 0; row < 4; row++) {
      for (int col = 0; col < 5; col++) {
        double sum = col == 4 ? m[row * 5 + 4] : 0;
        for (int k = 0; k < 4; k++) sum += m[row * 5 + k] * M[k * 5 + col];
        r[row * 5 + col] = (float)sum;
      }
    }
    Array.Copy(r, M, 20);
  }
  static double[] Sat(double v) {
    return new double[] {
      0.213 + 0.787 * v, 0.715 - 0.715 * v, 0.072 - 0.072 * v, 0, 0,
      0.213 - 0.213 * v, 0.715 + 0.285 * v, 0.072 - 0.072 * v, 0, 0,
      0.213 - 0.213 * v, 0.715 - 0.715 * v, 0.072 + 0.928 * v, 0, 0,
      0, 0, 0, 1, 0 };
  }
}

// Разобранная строка font: «600 12px "Pixelify Sans", sans-serif».
public sealed class FontSpec {
  public double Px = 10;
  public int Weight = 400;
  public bool Italic;
  public string Family = "sans-serif";   // первое семейство из списка
  public string Css;
  static readonly Dictionary<string, FontSpec> cache = new Dictionary<string, FontSpec>();

  public static FontSpec Parse(string css) {
    FontSpec f;
    if (cache.TryGetValue(css, out f)) return f;
    f = new FontSpec { Css = css };
    int i = 0, n = css.Length;
    while (i < n) {
      while (i < n && css[i] == ' ') i++;
      int st = i;
      while (i < n && css[i] != ' ') i++;
      string tok = css.Substring(st, i - st);
      if (tok.Length == 0) break;
      int px = tok.IndexOf("px", StringComparison.Ordinal);
      if (px > 0 && (char.IsDigit(tok[0]) || tok[0] == '.')) {
        f.Px = Js.Num(tok.Substring(0, px));
        string fam = css.Substring(i).Trim();
        int comma = fam.IndexOf(',');
        if (comma >= 0) fam = fam.Substring(0, comma);
        fam = fam.Trim().Trim('"', '\'');
        if (fam.Length > 0) f.Family = fam;
        break;
      }
      if (tok == "bold") f.Weight = 700;
      else if (tok == "italic") f.Italic = true;
      else if (tok == "normal") { }
      else { double w = Js.Num(tok); if (!double.IsNaN(w)) f.Weight = (int)w; }
    }
    if (cache.Count < 2048) cache[css] = f;
    return f;
  }
}

// Замкнутый или открытый контур в пикселях поверхности: x0, y0, x1, y1…
public sealed class Contour {
  public float[] P = new float[32];
  public int N;          // число точек
  public bool Closed;
  public void Add(double x, double y) {
    if (N * 2 + 2 > P.Length) Array.Resize(ref P, P.Length * 2);
    P[N * 2] = (float)x; P[N * 2 + 1] = (float)y; N++;
  }
  public double LastX { get { return P[N * 2 - 2]; } }
  public double LastY { get { return P[N * 2 - 1]; } }
}

// Чем и как закрашивать.
public struct DrawState {
  public Rgba Color;        // цвет кисти (если нет градиента)
  public Gradient Grad;
  public Mat2D GradInv;     // из пикселей поверхности в координаты градиента
  public float Alpha;
  public Blend Blend;
  public bool Smooth;       // сглаживание картинок (imageSmoothingEnabled)
  public ColorFilter Filter;
  public float ShadowBlur;  // в пикселях поверхности; 0 — без свечения
  public Rgba ShadowColor;
  public float ShadowDx, ShadowDy;
}

// Картинка-источник: загруженный спрайт или другой canvas.
public interface IImage {
  int Width { get; }
  int Height { get; }
  string Name { get; }   // для журнала вызовов
}

// Цель рисования. Координаты — пиксели поверхности, начало слева сверху.
public interface ISurface {
  int Width { get; }
  int Height { get; }
  void Resize(int w, int h);   // новый размер, содержимое очищается
  // Заливка контуров по правилу nonzero. convex — каждый контур выпуклый; overlap — контуры могут перекрываться (обводка).
  void Fill(List<Contour> contours, bool convex, bool overlap, in DrawState st);
  // Картинка: участок источника (sx, sy, sw, sh) в четырёхугольник p0 (лево-верх), p1 (право-верх), p2 (право-низ), p3 (лево-низ).
  void Image(IImage src, double sx, double sy, double sw, double sh, float[] quad, in DrawState st);
  double MeasureText(FontSpec font, string text);
  // Текст: точка привязки (x, y) в координатах до преобразования m; strokeWidth > 0 — обводка вместо заливки.
  void Text(FontSpec font, string text, double x, double y, string align, string baseline, in Mat2D m, double strokeWidth, in DrawState st);
  void SetClip(List<Contour> contours);   // null — снять обрезку
  byte[] ReadPixels(int x, int y, int w, int h);          // RGBA без предумножения, строки сверху вниз
  void WritePixels(byte[] rgba, int x, int y, int w, int h);
}

// Поверхность без вывода: для тестов и журнала вызовов.
public sealed class NullSurface : ISurface {
  public int Width { get; private set; }
  public int Height { get; private set; }
  public NullSurface(int w, int h) { Width = w; Height = h; }
  public void Resize(int w, int h) { Width = w; Height = h; }
  public void Fill(List<Contour> contours, bool convex, bool overlap, in DrawState st) { }
  public void Image(IImage src, double sx, double sy, double sw, double sh, float[] quad, in DrawState st) { }
  // в тестах ширина текста условная, одинаковая с подставным canvas в node
  public double MeasureText(FontSpec font, string text) { return text.Length * font.Px * 0.5; }
  public void Text(FontSpec font, string text, double x, double y, string align, string baseline, in Mat2D m, double strokeWidth, in DrawState st) { }
  public void SetClip(List<Contour> contours) { }
  public byte[] ReadPixels(int x, int y, int w, int h) { return new byte[Math.Max(0, w) * Math.Max(0, h) * 4]; }
  public void WritePixels(byte[] rgba, int x, int y, int w, int h) { }
}

public sealed class ImageData {
  public int Width, Height;
  public byte[] Data;
  public ImageData(int w, int h) { Width = w; Height = h; Data = new byte[w * h * 4]; }
  public ImageData(int w, int h, byte[] data) { Width = w; Height = h; Data = data; }
}

public struct TextMetrics { public double Width; }

// Аналог элемента <canvas>: размер + контекст рисования.
public sealed class Canvas : IImage {
  static int nextId;
  public readonly ISurface Surface;
  public readonly int Id;
  Ctx ctx;
  public Canvas(ISurface surface) { Surface = surface; Id = ++nextId; }
  public static void ResetIds() { nextId = 0; Ctx.ResetIds(); }
  public string Name { get { return "canvas" + Id; } }
  public int Width {
    get { return Surface.Width; }
    set { if (Ctx.Log != null) Ctx.Log(Name + ".width=" + value); Surface.Resize(value, Surface.Height); if (ctx != null) ctx.Reset(); }
  }
  public int Height {
    get { return Surface.Height; }
    set { if (Ctx.Log != null) Ctx.Log(Name + ".height=" + value); Surface.Resize(Surface.Width, value); if (ctx != null) ctx.Reset(); }
  }
  public Ctx GetContext() { return ctx ?? (ctx = new Ctx(this)); }
}

// Откуда берутся поверхности и картинки: задаёт платформа (Unity) или тест.
public static class GfxHost {
  public static Func<int, int, ISurface> NewSurface = (w, h) => new NullSurface(w, h);
  public static Func<string, IImage> LoadImage = (src) => null;
  // document.createElement('canvas'): в браузере новый canvas имеет размер 300×150
  public static Canvas CreateCanvas() {
    var c = new Canvas(NewSurface(300, 150));
    if (Ctx.Log != null) Ctx.Log("new " + c.Name);
    return c;
  }
  // то же, что createElement('canvas'), затем c.width = w; c.height = h (в журнале — те же три строки)
  public static Canvas CreateCanvas(int w, int h) {
    var c = new Canvas(NewSurface(w, h));
    if (Ctx.Log != null) { Ctx.Log("new " + c.Name); Ctx.Log(c.Name + ".width=" + w); Ctx.Log(c.Name + ".height=" + h); }
    return c;
  }
}

}
