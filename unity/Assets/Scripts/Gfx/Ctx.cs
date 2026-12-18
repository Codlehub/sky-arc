// Контекст рисования: те же свойства и команды, что у CanvasRenderingContext2D в браузере (в нужном игре объёме).
// Рендер игры — прямой перенос src/render/*.js: g.fillStyle = '#fff' → g.FillStyle = "#fff", g.fillRect(…) → g.FillRect(…).
// Здесь — состояние (стек save/restore, матрица, стили), построение пути и перевод всего в контуры в пикселях поверхности;
// закраску выполняет ISurface.
//
// Журнал вызовов (Ctx.Log) нужен тестам паритета: та же последовательность строк получается в node
// из подставного canvas (unity/Tests~/SkyArc.Tests/fake_canvas.js).
using System;
using System.Collections.Generic;

namespace SkyArc.Gfx {

public sealed class Ctx {
  public static Action<string> Log;
  static int gradIds;
  public static void ResetIds() { gradIds = 0; }
  // число для журнала: три знака после запятой, округление как Math.round в JS
  public static string N(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? Js.Str(v) : Js.Str(Math.Floor(v * 1000 + 0.5) / 1000); }

  public readonly Canvas Canvas;
  readonly ISurface surf;
  readonly string tag;

  sealed class State {
    public Mat2D M = Mat2D.Identity;
    public Paint Fill = "#000000", Stroke = "#000000";
    public double LineWidth = 1, MiterLimit = 10, Alpha = 1, ShadowBlur, ShadowDx, ShadowDy, DashOffset;
    public string Cap = "butt", Join = "miter", Comp = "source-over", Font = "10px sans-serif", Align = "start", Baseline = "alphabetic";
    public string ShadowColor = "rgba(0, 0, 0, 0)", Filter = "none";
    public bool Smooth = true;
    public string SmoothQ = "low";
    public double[] Dash;
    public List<Contour> Clip;
    public State Clone() { return (State)MemberwiseClone(); }
    // копия без нового объекта (Save берёт состояние из пула)
    public void CopyFrom(State o) {
      M = o.M; Fill = o.Fill; Stroke = o.Stroke; LineWidth = o.LineWidth; MiterLimit = o.MiterLimit; Alpha = o.Alpha;
      ShadowBlur = o.ShadowBlur; ShadowDx = o.ShadowDx; ShadowDy = o.ShadowDy; DashOffset = o.DashOffset;
      Cap = o.Cap; Join = o.Join; Comp = o.Comp; Font = o.Font; Align = o.Align; Baseline = o.Baseline;
      ShadowColor = o.ShadowColor; Filter = o.Filter; Smooth = o.Smooth; SmoothQ = o.SmoothQ; Dash = o.Dash; Clip = o.Clip;
    }
  }
  readonly List<State> statePool = new List<State>();   // save()/restore() каждый кадр без мусора
  State s = new State();
  readonly List<State> stack = new List<State>();

  // текущий путь: контуры уже в пикселях поверхности
  readonly List<Contour> path = new List<Contour>();
  readonly List<Contour> pool = new List<Contour>();
  Contour cur;
  bool hasStart;
  double startX, startY;   // точка, с которой начнётся новый контур после closePath (в координатах до преобразования — уже переведена)

  public Ctx(Canvas canvas) { Canvas = canvas; surf = canvas.Surface; tag = canvas.Name + "."; }

  // сброс при смене размера canvas
  public void Reset() {
    s = new State(); stack.Clear();
    ClearPath();
    surf.SetClip(null);
  }

  void L(string line) { Log(tag + line); }

  // ---------- свойства ----------
  public Paint FillStyle {
    get { return s.Fill; }
    set { if (Log != null) L("fillStyle=" + value); if (value.Grad != null || value.Css != null) s.Fill = value; }
  }
  public Paint StrokeStyle {
    get { return s.Stroke; }
    set { if (Log != null) L("strokeStyle=" + value); if (value.Grad != null || value.Css != null) s.Stroke = value; }
  }
  public double LineWidth {
    get { return s.LineWidth; }
    set { if (Log != null) L("lineWidth=" + N(value)); if (value > 0 && !double.IsInfinity(value)) s.LineWidth = value; }
  }
  public double MiterLimit {
    get { return s.MiterLimit; }
    set { if (Log != null) L("miterLimit=" + N(value)); if (value > 0 && !double.IsInfinity(value)) s.MiterLimit = value; }
  }
  public string LineCap {
    get { return s.Cap; }
    set { if (Log != null) L("lineCap=" + value); if (value == "butt" || value == "round" || value == "square") s.Cap = value; }
  }
  public string LineJoin {
    get { return s.Join; }
    set { if (Log != null) L("lineJoin=" + value); if (value == "miter" || value == "round" || value == "bevel") s.Join = value; }
  }
  public double GlobalAlpha {
    get { return s.Alpha; }
    set { if (Log != null) L("globalAlpha=" + N(value)); if (value >= 0 && value <= 1) s.Alpha = value; }
  }
  public string GlobalCompositeOperation {
    get { return s.Comp; }
    set { if (Log != null) L("globalCompositeOperation=" + value); if (value != null) s.Comp = value; }
  }
  public string Font {
    get { return s.Font; }
    set { if (Log != null) L("font=" + value); if (!string.IsNullOrEmpty(value)) s.Font = value; }
  }
  public string TextAlign {
    get { return s.Align; }
    set { if (Log != null) L("textAlign=" + value); if (value != null) s.Align = value; }
  }
  public string TextBaseline {
    get { return s.Baseline; }
    set { if (Log != null) L("textBaseline=" + value); if (value != null) s.Baseline = value; }
  }
  public double ShadowBlur {
    get { return s.ShadowBlur; }
    set { if (Log != null) L("shadowBlur=" + N(value)); if (value >= 0 && !double.IsInfinity(value)) s.ShadowBlur = value; }
  }
  public string ShadowColor {
    get { return s.ShadowColor; }
    set { if (Log != null) L("shadowColor=" + value); if (value != null) s.ShadowColor = value; }
  }
  public double ShadowOffsetX {
    get { return s.ShadowDx; }
    set { if (Log != null) L("shadowOffsetX=" + N(value)); if (!double.IsNaN(value) && !double.IsInfinity(value)) s.ShadowDx = value; }
  }
  public double ShadowOffsetY {
    get { return s.ShadowDy; }
    set { if (Log != null) L("shadowOffsetY=" + N(value)); if (!double.IsNaN(value) && !double.IsInfinity(value)) s.ShadowDy = value; }
  }
  public string Filter {
    get { return s.Filter; }
    set { if (Log != null) L("filter=" + value); if (value != null) s.Filter = value; }
  }
  public bool ImageSmoothingEnabled {
    get { return s.Smooth; }
    set { if (Log != null) L("imageSmoothingEnabled=" + (value ? "true" : "false")); s.Smooth = value; }
  }
  // imageSmoothingQuality: в журнал и в состояние; на рисование в этом слое не влияет (сглаживание одно)
  public string ImageSmoothingQuality {
    get { return s.SmoothQ; }
    set { if (Log != null) L("imageSmoothingQuality=" + value); if (value == "low" || value == "medium" || value == "high") s.SmoothQ = value; }
  }
  public double LineDashOffset {
    get { return s.DashOffset; }
    set { if (Log != null) L("lineDashOffset=" + N(value)); if (!double.IsNaN(value) && !double.IsInfinity(value)) s.DashOffset = value; }
  }
  public void SetLineDash(double[] segs) {
    if (Log != null) { var t = new string[segs.Length]; for (int i = 0; i < segs.Length; i++) t[i] = N(segs[i]); L("setLineDash([" + string.Join(",", t) + "])"); }
    if (segs.Length == 0) { s.Dash = null; return; }
    foreach (double v in segs) if (!(v >= 0) || double.IsInfinity(v)) return;
    // нечётное число отрезков повторяется дважды
    if (segs.Length % 2 == 1) { var d = new double[segs.Length * 2]; segs.CopyTo(d, 0); segs.CopyTo(d, segs.Length); s.Dash = d; } else s.Dash = (double[])segs.Clone();
  }

  // ---------- состояние и матрица ----------
  public void Save() {
    if (Log != null) L("save()");
    State c;
    if (statePool.Count > 0) { c = statePool[statePool.Count - 1]; statePool.RemoveAt(statePool.Count - 1); c.CopyFrom(s); } else c = s.Clone();
    stack.Add(c);
  }
  public void Restore() {
    if (Log != null) L("restore()");
    if (stack.Count == 0) return;
    var old = s;
    s = stack[stack.Count - 1]; stack.RemoveAt(stack.Count - 1);
    if (!ReferenceEquals(old.Clip, s.Clip)) surf.SetClip(s.Clip);
    old.Clip = null; old.Dash = null;   // не держать ссылки в пуле
    if (statePool.Count < 64) statePool.Add(old);
  }
  public void Translate(double x, double y) { if (Log != null) L("translate(" + N(x) + "," + N(y) + ")"); s.M = s.M.Mul(new Mat2D(1, 0, 0, 1, x, y)); }
  public void Rotate(double a) { if (Log != null) L("rotate(" + N(a) + ")"); double c = Math.Cos(a), sn = Math.Sin(a); s.M = s.M.Mul(new Mat2D(c, sn, -sn, c, 0, 0)); }
  public void Scale(double x, double y) { if (Log != null) L("scale(" + N(x) + "," + N(y) + ")"); s.M = s.M.Mul(new Mat2D(x, 0, 0, y, 0, 0)); }
  public void Transform(double a, double b, double c, double d, double e, double f) {
    if (Log != null) L("transform(" + N(a) + "," + N(b) + "," + N(c) + "," + N(d) + "," + N(e) + "," + N(f) + ")");
    s.M = s.M.Mul(new Mat2D(a, b, c, d, e, f));
  }
  public void SetTransform(double a, double b, double c, double d, double e, double f) {
    if (Log != null) L("setTransform(" + N(a) + "," + N(b) + "," + N(c) + "," + N(d) + "," + N(e) + "," + N(f) + ")");
    s.M = new Mat2D(a, b, c, d, e, f);
  }
  public void ResetTransform() { if (Log != null) L("resetTransform()"); s.M = Mat2D.Identity; }
  public Mat2D CurrentTransform { get { return s.M; } }

  // ---------- путь ----------
  Contour NewContour() {
    Contour c;
    if (pool.Count > 0) { c = pool[pool.Count - 1]; pool.RemoveAt(pool.Count - 1); c.N = 0; c.Closed = false; } else c = new Contour();
    return c;
  }
  void ClearPath() {
    for (int i = 0; i < path.Count; i++) pool.Add(path[i]);
    path.Clear(); cur = null; hasStart = false;
  }
  void StartAt(double dx, double dy) {
    cur = NewContour(); path.Add(cur);
    cur.Add(dx, dy);
    hasStart = false;
  }
  // точка пути в пикселях поверхности; если контура ещё нет — он начинается с неё
  void Pt(double x, double y) {
    double dx, dy; s.M.Apply(x, y, out dx, out dy);
    if (cur == null) {
      if (hasStart) { StartAt(startX, startY); cur.Add(dx, dy); } else StartAt(dx, dy);
    } else cur.Add(dx, dy);
  }

  public void BeginPath() { if (Log != null) L("beginPath()"); ClearPath(); }
  public void ClosePath() {
    if (Log != null) L("closePath()");
    if (cur == null || cur.N == 0) return;
    cur.Closed = true;
    startX = cur.P[0]; startY = cur.P[1]; hasStart = true;
    cur = null;
  }
  public void MoveTo(double x, double y) {
    if (Log != null) L("moveTo(" + N(x) + "," + N(y) + ")");
    if (double.IsNaN(x) || double.IsNaN(y)) return;
    double dx, dy; s.M.Apply(x, y, out dx, out dy);
    StartAt(dx, dy);
  }
  public void LineTo(double x, double y) {
    if (Log != null) L("lineTo(" + N(x) + "," + N(y) + ")");
    if (double.IsNaN(x) || double.IsNaN(y)) return;
    Pt(x, y);
  }
  public void Rect(double x, double y, double w, double h) {
    if (Log != null) L("rect(" + N(x) + "," + N(y) + "," + N(w) + "," + N(h) + ")");
    if (double.IsNaN(x + y + w + h)) return;
    double dx, dy; s.M.Apply(x, y, out dx, out dy);
    StartAt(dx, dy);
    Pt(x + w, y); Pt(x + w, y + h); Pt(x, y + h);
    cur.Closed = true;
    startX = dx; startY = dy; hasStart = true; cur = null;
  }
  // сколько отрезков нужно дуге радиуса r, чтобы на экране она выглядела гладкой
  int ArcSteps(double r, double sweep) {
    double rd = Math.Max(0.5, r * s.M.Scale);
    double step = 2 * Math.Acos(Math.Max(-1, 1 - 0.2 / rd));
    if (!(step > 0.02)) step = 0.02;
    if (step > Math.PI / 4) step = Math.PI / 4;
    return Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / step));
  }
  static double Sweep(double a0, double a1, bool ccw) {
    const double TAU = Math.PI * 2;
    if (!ccw) {
      if (a1 - a0 >= TAU) return TAU;
      double d = (a1 - a0) % TAU;
      return d < 0 ? d + TAU : d;
    }
    if (a0 - a1 >= TAU) return -TAU;
    double e = (a0 - a1) % TAU;
    return -(e < 0 ? e + TAU : e);
  }
  public void Arc(double x, double y, double r, double a0, double a1, bool ccw = false) {
    if (Log != null) L("arc(" + N(x) + "," + N(y) + "," + N(r) + "," + N(a0) + "," + N(a1) + "," + (ccw ? "true" : "false") + ")");
    EllipseCore(x, y, r, r, 0, a0, a1, ccw);
  }
  public void Ellipse(double x, double y, double rx, double ry, double rot, double a0, double a1, bool ccw = false) {
    if (Log != null) L("ellipse(" + N(x) + "," + N(y) + "," + N(rx) + "," + N(ry) + "," + N(rot) + "," + N(a0) + "," + N(a1) + "," + (ccw ? "true" : "false") + ")");
    EllipseCore(x, y, rx, ry, rot, a0, a1, ccw);
  }
  void EllipseCore(double x, double y, double rx, double ry, double rot, double a0, double a1, bool ccw) {
    if (double.IsNaN(x + y + rx + ry + rot + a0 + a1) || rx < 0 || ry < 0) return;
    double sweep = Sweep(a0, a1, ccw), cr = Math.Cos(rot), sr = Math.Sin(rot);
    int n = ArcSteps(Math.Max(rx, ry), sweep);
    for (int i = 0; i <= n; i++) {
      double a = a0 + sweep * i / n, px = rx * Math.Cos(a), py = ry * Math.Sin(a);
      Pt(x + px * cr - py * sr, y + px * sr + py * cr);
    }
  }
  void CurPoint(double fx, double fy, out double ux, out double uy) {
    // текущая точка пути в координатах до преобразования; пути нет — ею становится (fx, fy)
    if (cur == null || cur.N == 0) {
      if (hasStart && cur == null) { StartAt(startX, startY); }
      else { Pt(fx, fy); ux = fx; uy = fy; return; }
    }
    Mat2D inv;
    if (!s.M.Invert(out inv)) { ux = fx; uy = fy; return; }
    inv.Apply(cur.LastX, cur.LastY, out ux, out uy);
  }
  public void QuadraticCurveTo(double cx, double cy, double x, double y) {
    if (Log != null) L("quadraticCurveTo(" + N(cx) + "," + N(cy) + "," + N(x) + "," + N(y) + ")");
    if (double.IsNaN(cx + cy + x + y)) return;
    double x0, y0; CurPoint(cx, cy, out x0, out y0);
    double len = (Math.Abs(cx - x0) + Math.Abs(cy - y0) + Math.Abs(x - cx) + Math.Abs(y - cy)) * s.M.Scale;
    int n = Math.Max(2, Math.Min(40, (int)Math.Ceiling(Math.Sqrt(len) * 0.9)));
    for (int i = 1; i <= n; i++) {
      double t = (double)i / n, u = 1 - t;
      Pt(u * u * x0 + 2 * u * t * cx + t * t * x, u * u * y0 + 2 * u * t * cy + t * t * y);
    }
  }
  public void BezierCurveTo(double c1x, double c1y, double c2x, double c2y, double x, double y) {
    if (Log != null) L("bezierCurveTo(" + N(c1x) + "," + N(c1y) + "," + N(c2x) + "," + N(c2y) + "," + N(x) + "," + N(y) + ")");
    if (double.IsNaN(c1x + c1y + c2x + c2y + x + y)) return;
    double x0, y0; CurPoint(c1x, c1y, out x0, out y0);
    double len = (Math.Abs(c1x - x0) + Math.Abs(c1y - y0) + Math.Abs(c2x - c1x) + Math.Abs(c2y - c1y) + Math.Abs(x - c2x) + Math.Abs(y - c2y)) * s.M.Scale;
    int n = Math.Max(3, Math.Min(60, (int)Math.Ceiling(Math.Sqrt(len) * 0.9)));
    for (int i = 1; i <= n; i++) {
      double t = (double)i / n, u = 1 - t;
      Pt(u * u * u * x0 + 3 * u * u * t * c1x + 3 * u * t * t * c2x + t * t * t * x, u * u * u * y0 + 3 * u * u * t * c1y + 3 * u * t * t * c2y + t * t * t * y);
    }
  }

  // ---------- закраска ----------
  static Blend BlendOf(string comp) {
    switch (comp) {
      case "lighter": return Blend.Lighter;
      case "destination-out": return Blend.DestinationOut;
      case "destination-in": return Blend.DestinationIn;
      case "source-in": return Blend.SourceIn;
      case "source-atop": return Blend.SourceAtop;
      case "soft-light": return Blend.SoftLight;
      case "copy": return Blend.Copy;
      default: return Blend.SourceOver;
    }
  }
  DrawState MakeState(in Paint p) {
    var st = new DrawState { Alpha = (float)s.Alpha, Blend = BlendOf(s.Comp), Smooth = s.Smooth, Filter = ColorFilter.Parse(s.Filter) };
    if (p.Grad != null) {
      st.Grad = p.Grad;
      Mat2D inv; s.M.Invert(out inv); st.GradInv = inv;
      st.Color = new Rgba(1, 1, 1, 1);
    } else st.Color = CssColor.Parse(p.Css);
    if (s.ShadowBlur > 0 || s.ShadowDx != 0 || s.ShadowDy != 0) {
      var sc = CssColor.Parse(s.ShadowColor);
      if (sc.A > 0) { st.ShadowColor = sc; st.ShadowBlur = (float)s.ShadowBlur; st.ShadowDx = (float)s.ShadowDx; st.ShadowDy = (float)s.ShadowDy; }
    }
    return st;
  }
  // Выпуклый ли контур: повороты в одну сторону и один оборот.
  static bool IsConvex(Contour c) {
    int n = c.N;
    if (n < 3) return false;
    if (n == 3) return true;
    float[] p = c.P;
    int sign = 0, xFlips = 0, yFlips = 0, sx = 0, sy = 0;
    for (int i = 0; i < n; i++) {
      int j = (i + 1) % n, k = (i + 2) % n;
      float ax = p[j * 2] - p[i * 2], ay = p[j * 2 + 1] - p[i * 2 + 1], bx = p[k * 2] - p[j * 2], by = p[k * 2 + 1] - p[j * 2 + 1];
      float cr = ax * by - ay * bx;
      if (cr > 1e-6f) { if (sign < 0) return false; sign = 1; } else if (cr < -1e-6f) { if (sign > 0) return false; sign = -1; }
      int nx = ax > 1e-6f ? 1 : ax < -1e-6f ? -1 : 0, ny = ay > 1e-6f ? 1 : ay < -1e-6f ? -1 : 0;
      if (nx != 0) { if (sx != 0 && nx != sx) xFlips++; sx = nx; }
      if (ny != 0) { if (sy != 0 && ny != sy) yFlips++; sy = ny; }
    }
    return xFlips <= 2 && yFlips <= 2;
  }
  readonly List<Contour> fillList = new List<Contour>();
  public void Fill() {
    if (Log != null) L("fill()");
    fillList.Clear();
    bool convex = true;
    for (int i = 0; i < path.Count; i++) {
      if (path[i].N < 3) continue;
      fillList.Add(path[i]);
      if (convex && !IsConvex(path[i])) convex = false;
    }
    if (fillList.Count == 0) return;
    surf.Fill(fillList, convex, fillList.Count > 1, MakeState(s.Fill));
  }
  readonly List<Contour> strokeOut = new List<Contour>();
  public void Stroke() {
    if (Log != null) L("stroke()");
    StrokePath(path);
  }
  void StrokePath(List<Contour> src) {
    double w = s.LineWidth * s.M.Scale;
    if (!(w > 0) || src.Count == 0) return;
    Stroker.Recycle(strokeOut);
    double k = s.M.Scale;
    Stroker.Build(src, w, s.Cap, s.Join, s.MiterLimit, s.Dash, s.DashOffset, k, strokeOut);
    if (strokeOut.Count == 0) return;
    // куски обводки выпуклые; перекрываться могут, только если их несколько (одна черта — сразу, без трафарета)
    surf.Fill(strokeOut, true, strokeOut.Count > 1, MakeState(s.Stroke));
  }
  public void Clip() {
    if (Log != null) L("clip()");
    var list = new List<Contour>();
    foreach (var c in path) {
      if (c.N < 3) continue;
      var d = new Contour { P = new float[c.N * 2], N = c.N, Closed = true };
      Array.Copy(c.P, d.P, c.N * 2);
      list.Add(d);
    }
    // вложенная обрезка: новая заменяет прежнюю (пересечение областей в игре не используется)
    s.Clip = list;
    surf.SetClip(list);
  }

  readonly List<Contour> quadList = new List<Contour> { new Contour() };
  List<Contour> Quad(double x, double y, double w, double h) {
    var c = quadList[0]; c.N = 0; c.Closed = true;
    double dx, dy;
    s.M.Apply(x, y, out dx, out dy); c.Add(dx, dy);
    s.M.Apply(x + w, y, out dx, out dy); c.Add(dx, dy);
    s.M.Apply(x + w, y + h, out dx, out dy); c.Add(dx, dy);
    s.M.Apply(x, y + h, out dx, out dy); c.Add(dx, dy);
    return quadList;
  }
  public void FillRect(double x, double y, double w, double h) {
    if (Log != null) L("fillRect(" + N(x) + "," + N(y) + "," + N(w) + "," + N(h) + ")");
    if (double.IsNaN(x + y + w + h) || w == 0 || h == 0) return;
    surf.Fill(Quad(x, y, w, h), true, false, MakeState(s.Fill));
  }
  public void ClearRect(double x, double y, double w, double h) {
    if (Log != null) L("clearRect(" + N(x) + "," + N(y) + "," + N(w) + "," + N(h) + ")");
    if (double.IsNaN(x + y + w + h) || w == 0 || h == 0) return;
    var st = new DrawState { Alpha = 1, Blend = Blend.Clear, Color = new Rgba(0, 0, 0, 0) };
    surf.Fill(Quad(x, y, w, h), true, false, st);
  }
  readonly List<Contour> rectPath = new List<Contour> { new Contour() };
  public void StrokeRect(double x, double y, double w, double h) {
    if (Log != null) L("strokeRect(" + N(x) + "," + N(y) + "," + N(w) + "," + N(h) + ")");
    if (double.IsNaN(x + y + w + h)) return;
    var c = rectPath[0]; c.N = 0; c.Closed = true;
    double dx, dy;
    s.M.Apply(x, y, out dx, out dy); c.Add(dx, dy);
    s.M.Apply(x + w, y, out dx, out dy); c.Add(dx, dy);
    s.M.Apply(x + w, y + h, out dx, out dy); c.Add(dx, dy);
    s.M.Apply(x, y + h, out dx, out dy); c.Add(dx, dy);
    StrokePath(rectPath);
  }

  // ---------- картинки ----------
  readonly float[] quad = new float[8];
  public void DrawImage(IImage img, double dx, double dy) {
    if (Log != null) L("drawImage(" + (img == null ? "null" : img.Name) + "," + N(dx) + "," + N(dy) + ")");
    if (img == null) return;
    Blit(img, 0, 0, img.Width, img.Height, dx, dy, img.Width, img.Height);
  }
  public void DrawImage(IImage img, double dx, double dy, double dw, double dh) {
    if (Log != null) L("drawImage(" + (img == null ? "null" : img.Name) + "," + N(dx) + "," + N(dy) + "," + N(dw) + "," + N(dh) + ")");
    if (img == null) return;
    Blit(img, 0, 0, img.Width, img.Height, dx, dy, dw, dh);
  }
  public void DrawImage(IImage img, double sx, double sy, double sw, double sh, double dx, double dy, double dw, double dh) {
    if (Log != null) L("drawImage(" + (img == null ? "null" : img.Name) + "," + N(sx) + "," + N(sy) + "," + N(sw) + "," + N(sh) + "," + N(dx) + "," + N(dy) + "," + N(dw) + "," + N(dh) + ")");
    if (img == null) return;
    Blit(img, sx, sy, sw, sh, dx, dy, dw, dh);
  }
  void Blit(IImage img, double sx, double sy, double sw, double sh, double dx, double dy, double dw, double dh) {
    int iw = img.Width, ih = img.Height;
    if (iw <= 0 || ih <= 0 || double.IsNaN(sx + sy + sw + sh + dx + dy + dw + dh) || sw == 0 || sh == 0 || dw == 0 || dh == 0) return;
    // участок источника за краем картинки отбрасывается, место назначения сужается пропорционально
    if (sw < 0) { sx += sw; sw = -sw; dx += dw; dw = -dw; }
    if (sh < 0) { sy += sh; sh = -sh; dy += dh; dh = -dh; }
    double kx = dw / sw, ky = dh / sh;
    if (sx < 0) { dx -= sx * kx; dw += sx * kx; sw += sx; sx = 0; }
    if (sy < 0) { dy -= sy * ky; dh += sy * ky; sh += sy; sy = 0; }
    if (sx + sw > iw) { double cut = sx + sw - iw; sw -= cut; dw -= cut * kx; }
    if (sy + sh > ih) { double cut = sy + sh - ih; sh -= cut; dh -= cut * ky; }
    if (sw <= 0 || sh <= 0) return;
    double px, py;
    s.M.Apply(dx, dy, out px, out py); quad[0] = (float)px; quad[1] = (float)py;
    s.M.Apply(dx + dw, dy, out px, out py); quad[2] = (float)px; quad[3] = (float)py;
    s.M.Apply(dx + dw, dy + dh, out px, out py); quad[4] = (float)px; quad[5] = (float)py;
    s.M.Apply(dx, dy + dh, out px, out py); quad[6] = (float)px; quad[7] = (float)py;
    Paint none = "#ffffff";
    surf.Image(img, sx, sy, sw, sh, quad, MakeState(none));
  }

  // ---------- текст ----------
  public void FillText(string text, double x, double y) {
    if (Log != null) L("fillText(" + text + "," + N(x) + "," + N(y) + ")");
    if (string.IsNullOrEmpty(text) || double.IsNaN(x + y)) return;
    surf.Text(FontSpec.Parse(s.Font), text, x, y, s.Align, s.Baseline, s.M, 0, MakeState(s.Fill));
  }
  public void StrokeText(string text, double x, double y) {
    if (Log != null) L("strokeText(" + text + "," + N(x) + "," + N(y) + ")");
    if (string.IsNullOrEmpty(text) || double.IsNaN(x + y)) return;
    surf.Text(FontSpec.Parse(s.Font), text, x, y, s.Align, s.Baseline, s.M, s.LineWidth, MakeState(s.Stroke));
  }
  public TextMetrics MeasureText(string text) {
    return new TextMetrics { Width = string.IsNullOrEmpty(text) ? 0 : surf.MeasureText(FontSpec.Parse(s.Font), text) };
  }

  // ---------- градиенты ----------
  public Gradient CreateLinearGradient(double x0, double y0, double x1, double y1) {
    var g = new Gradient { X0 = x0, Y0 = y0, X1 = x1, Y1 = y1, Id = ++gradIds };
    if (Log != null) L("createLinearGradient(" + N(x0) + "," + N(y0) + "," + N(x1) + "," + N(y1) + ")=grad" + g.Id);
    return g;
  }
  public Gradient CreateRadialGradient(double x0, double y0, double r0, double x1, double y1, double r1) {
    var g = new Gradient { Radial = true, X0 = x0, Y0 = y0, R0 = r0, X1 = x1, Y1 = y1, R1 = r1, Id = ++gradIds };
    if (Log != null) L("createRadialGradient(" + N(x0) + "," + N(y0) + "," + N(r0) + "," + N(x1) + "," + N(y1) + "," + N(r1) + ")=grad" + g.Id);
    return g;
  }

  // ---------- пиксели ----------
  public ImageData CreateImageData(int w, int h) {
    if (Log != null) L("createImageData(" + w + "," + h + ")");
    return new ImageData(w, h);
  }
  public ImageData GetImageData(int x, int y, int w, int h) {
    if (Log != null) L("getImageData(" + x + "," + y + "," + w + "," + h + ")");
    return new ImageData(w, h, surf.ReadPixels(x, y, w, h));
  }
  public void PutImageData(ImageData d, int x, int y) {
    if (Log != null) L("putImageData(" + d.Width + "x" + d.Height + "," + x + "," + y + ")");
    surf.WritePixels(d.Data, x, y, d.Width, d.Height);
  }
}

}
