// Обводка: ломаные превращаются в набор выпуклых многоугольников одной ориентации (отрезки, соединения, концы).
// Вместе они закрашиваются как объединение (правило nonzero), поэтому перекрытия не дают двойного наложения.
using System;
using System.Collections.Generic;

namespace SkyArc.Gfx {

public static class Stroker {
  static readonly List<Contour> pool = new List<Contour>();
  static readonly List<float> pts = new List<float>();
  static readonly List<float> piece = new List<float>();

  public static void Recycle(List<Contour> list) {
    for (int i = 0; i < list.Count; i++) if (pool.Count < 512) pool.Add(list[i]);
    list.Clear();
  }
  static Contour New() {
    Contour c;
    if (pool.Count > 0) { c = pool[pool.Count - 1]; pool.RemoveAt(pool.Count - 1); c.N = 0; } else c = new Contour();
    c.Closed = true;
    return c;
  }
  // все многоугольники — с положительной площадью
  static void Emit(Contour c, List<Contour> output) {
    double a = 0;
    for (int i = 0; i < c.N; i++) { int j = (i + 1) % c.N; a += (double)c.P[i * 2] * c.P[j * 2 + 1] - (double)c.P[j * 2] * c.P[i * 2 + 1]; }
    if (a < 0) {
      for (int i = 0, j = c.N - 1; i < j; i++, j--) {
        float x = c.P[i * 2], y = c.P[i * 2 + 1];
        c.P[i * 2] = c.P[j * 2]; c.P[i * 2 + 1] = c.P[j * 2 + 1];
        c.P[j * 2] = x; c.P[j * 2 + 1] = y;
      }
    }
    if (a != 0) output.Add(c); else pool.Add(c);
  }
  static int CircleSteps(double r) {
    double step = 2 * Math.Acos(Math.Max(-1, 1 - 0.2 / Math.Max(0.5, r)));
    if (!(step > 0.02)) step = 0.02;
    return Math.Max(6, Math.Min(48, (int)Math.Ceiling(Math.PI * 2 / step)));
  }
  static void Circle(double x, double y, double r, List<Contour> output) {
    var c = New();
    int n = CircleSteps(r);
    for (int i = 0; i < n; i++) { double a = Math.PI * 2 * i / n; c.Add(x + r * Math.Cos(a), y + r * Math.Sin(a)); }
    Emit(c, output);
  }
  static void Quad(double ax, double ay, double bx, double by, double cx, double cy, double dx, double dy, List<Contour> output) {
    var c = New();
    c.Add(ax, ay); c.Add(bx, by); c.Add(cx, cy); c.Add(dx, dy);
    Emit(c, output);
  }
  static void Tri(double ax, double ay, double bx, double by, double cx, double cy, List<Contour> output) {
    var c = New();
    c.Add(ax, ay); c.Add(bx, by); c.Add(cx, cy);
    Emit(c, output);
  }

  // contours — в пикселях; width — толщина в пикселях; dash — в единицах до масштаба scale.
  public static void Build(List<Contour> contours, double width, string cap, string join, double miterLimit, double[] dash, double dashOffset, double scale, List<Contour> output) {
    double hw = width / 2;
    for (int ci = 0; ci < contours.Count; ci++) {
      var src = contours[ci];
      // без повторов подряд
      pts.Clear();
      for (int i = 0; i < src.N; i++) {
        float x = src.P[i * 2], y = src.P[i * 2 + 1];
        int m = pts.Count;
        if (m >= 2 && Math.Abs(pts[m - 2] - x) < 1e-4f && Math.Abs(pts[m - 1] - y) < 1e-4f) continue;
        pts.Add(x); pts.Add(y);
      }
      bool closed = src.Closed;
      if (closed && pts.Count >= 4 && Math.Abs(pts[0] - pts[pts.Count - 2]) < 1e-4f && Math.Abs(pts[1] - pts[pts.Count - 1]) < 1e-4f) pts.RemoveRange(pts.Count - 2, 2);
      int n = pts.Count / 2;
      if (n == 0) continue;
      if (n == 1) {
        // точка: видна только с круглым или квадратным концом
        if (cap == "round") Circle(pts[0], pts[1], hw, output);
        else if (cap == "square") Quad(pts[0] - hw, pts[1] - hw, pts[0] + hw, pts[1] - hw, pts[0] + hw, pts[1] + hw, pts[0] - hw, pts[1] + hw, output);
        continue;
      }
      if (dash == null) { Polyline(pts, n, closed, hw, cap, join, miterLimit, output); continue; }
      Dashed(n, closed, hw, cap, join, miterLimit, dash, dashOffset, scale, output);
    }
  }

  static void Dashed(int n, bool closed, double hw, string cap, string join, double miterLimit, double[] dash, double dashOffset, double scale, List<Contour> output) {
    double total = 0;
    foreach (double d in dash) total += d * scale;
    if (!(total > 1e-6)) { Polyline(pts, n, closed, hw, cap, join, miterLimit, output); return; }
    // положение в узоре с учётом сдвига
    double off = (dashOffset * scale) % total;
    if (off < 0) off += total;
    int di = 0;
    double left = dash[0] * scale;
    while (off >= left) { off -= left; di = (di + 1) % dash.Length; left = dash[di] * scale; }   // off < total — цикл конечен
    left -= off;
    bool on = di % 2 == 0;
    piece.Clear();
    int segs = closed ? n : n - 1;
    if (on) { piece.Add(pts[0]); piece.Add(pts[1]); }
    for (int i = 0; i < segs; i++) {
      int j = (i + 1) % n;
      double ax = pts[i * 2], ay = pts[i * 2 + 1], bx = pts[j * 2], by = pts[j * 2 + 1];
      double len = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)), pos = 0;
      if (len <= 0) continue;
      int guard = 0;
      while (len - pos > left && guard++ < 100000) {
        pos += left;
        double x = ax + (bx - ax) * pos / len, y = ay + (by - ay) * pos / len;
        if (on) { piece.Add((float)x); piece.Add((float)y); Flush(hw, cap, join, miterLimit, output); }
        else { piece.Clear(); piece.Add((float)x); piece.Add((float)y); }
        on = !on;
        di = (di + 1) % dash.Length; left = dash[di] * scale;
        if (left <= 0) left = 1e-6;
      }
      left -= len - pos;
      if (on) { piece.Add((float)bx); piece.Add((float)by); }
    }
    if (on) Flush(hw, cap, join, miterLimit, output);
  }
  static void Flush(double hw, string cap, string join, double miterLimit, List<Contour> output) {
    int n = piece.Count / 2;
    if (n >= 2) Polyline(piece, n, false, hw, cap, join, miterLimit, output);
    piece.Clear();
  }

  static void Polyline(List<float> p, int n, bool closed, double hw, string cap, string join, double miterLimit, List<Contour> output) {
    int segs = closed ? n : n - 1;
    for (int i = 0; i < segs; i++) {
      int j = (i + 1) % n;
      double ax = p[i * 2], ay = p[i * 2 + 1], bx = p[j * 2], by = p[j * 2 + 1];
      double dx = bx - ax, dy = by - ay, len = Math.Sqrt(dx * dx + dy * dy);
      if (len <= 0) continue;
      double nx = -dy / len * hw, ny = dx / len * hw;
      double ex = 0, ey = 0, sx = 0, sy = 0;
      if (!closed && cap == "square") {
        if (i == 0) { sx = -dx / len * hw; sy = -dy / len * hw; }
        if (i == segs - 1) { ex = dx / len * hw; ey = dy / len * hw; }
      }
      Quad(ax + sx + nx, ay + sy + ny, bx + ex + nx, by + ey + ny, bx + ex - nx, by + ey - ny, ax + sx - nx, ay + sy - ny, output);
    }
    // соединения
    int first = closed ? 0 : 1, last = closed ? n - 1 : n - 2;
    for (int i = first; i <= last; i++) {
      int a = (i - 1 + n) % n, b = (i + 1) % n;
      double vx = p[i * 2], vy = p[i * 2 + 1];
      double d1x = vx - p[a * 2], d1y = vy - p[a * 2 + 1], d2x = p[b * 2] - vx, d2y = p[b * 2 + 1] - vy;
      double l1 = Math.Sqrt(d1x * d1x + d1y * d1y), l2 = Math.Sqrt(d2x * d2x + d2y * d2y);
      if (l1 <= 0 || l2 <= 0) continue;
      d1x /= l1; d1y /= l1; d2x /= l2; d2y /= l2;
      double cross = d1x * d2y - d1y * d2x, dot = d1x * d2x + d1y * d2y;
      if (Math.Abs(cross) < 1e-6 && dot > 0) continue;   // прямая
      if (join == "round") { Circle(vx, vy, hw, output); continue; }
      // внешняя сторона поворота
      double side = cross > 0 ? -1 : 1;
      double n1x = -d1y * hw * side, n1y = d1x * hw * side, n2x = -d2y * hw * side, n2y = d2x * hw * side;
      if (join == "miter" && Math.Abs(cross) >= 1e-6) {
        // длина остряка: 1 / sin(половины угла между отрезками)
        double cosHalf = Math.Sqrt(Math.Max(0, (1 + dot) / 2));
        if (cosHalf > 1e-6 && 1 / cosHalf <= miterLimit) {
          double mx = n1x + n2x, my = n1y + n2y, ml = Math.Sqrt(mx * mx + my * my);
          if (ml > 1e-9) {
            double k = hw / cosHalf / ml;
            Quad(vx, vy, vx + n1x, vy + n1y, vx + mx * k, vy + my * k, vx + n2x, vy + n2y, output);
            continue;
          }
        }
      }
      Tri(vx, vy, vx + n1x, vy + n1y, vx + n2x, vy + n2y, output);
    }
    if (!closed && cap == "round") {
      Circle(p[0], p[1], hw, output);
      Circle(p[(n - 1) * 2], p[(n - 1) * 2 + 1], hw, output);
    }
  }
}

}
