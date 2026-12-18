// Слой рисования на Unity: каждая поверхность (canvas) — RenderTexture, команды SkyArc.Gfx.Ctx превращаются в сетки
// треугольников и рисуются сразу (Graphics.DrawMeshNow), без камер и конвейера рендера — поэтому работает одинаково
// во встроенном конвейере, URP и HDRP. Цвета хранятся как в canvas: без пересчёта гаммы, альфа предумножена.
//
// Простые выпуклые фигуры и картинки копятся в одну сетку и уходят одним вызовом; сложные контуры (вогнутые,
// с перекрытиями, полупрозрачная обводка) закрашиваются через трафарет: веер считает обороты, прямоугольник красит.
// Старший бит трафарета (0x80) — область обрезки clip(), младшие семь — счётчик оборотов.
using System;
using System.Collections.Generic;
using UnityEngine;
using SkyArc.Gfx;
using Gradient = SkyArc.Gfx.Gradient;
using Canvas = SkyArc.Gfx.Canvas;

namespace SkyArc.UnityRt {

// Картинка из ресурсов проекта.
public sealed class UnityImage : IImage {
  public readonly Texture2D Tex;
  public readonly string Src;
  public UnityImage(Texture2D tex, string src) { Tex = tex; Src = src; }
  public int Width { get { return Tex != null ? Tex.width : 0; } }
  public int Height { get { return Tex != null ? Tex.height : 0; } }
  public string Name { get { return Src; } }
}

public sealed class UnitySurface : ISurface {
  // Сглаживание краёв фигур (как у canvas): число выборок на пиксель — 1, 2, 4 или 8.
  // Экран (Main) — со сглаживанием Msaa; служебные холсты (низкий слой, запечённые кадры, затемнение) — без него:
  // там только картинки и пиксельный слой, а сглаживание на телефоне стоит памяти и времени.
  public static int Msaa = 4, OffMsaa = 1;
  public bool Main;
  public static int Created;   // сколько текстур создано (замер скорости)

  int w, h;
  internal RenderTexture Rt;
  bool clipOn;
  public int Width { get { return w; } }
  public int Height { get { return h; } }
  public RenderTexture Texture { get { GfxBatch.FlushIfTarget(this); Ensure(); if (GfxBatch.Bound == this) GfxBatch.Release(); return Rt; } }

  // текстуры поверхностей, которые больше никому не нужны, освобождаются при обходе (Sweep)
  sealed class Slot { public WeakReference<UnitySurface> Owner; public RenderTexture Rt; }
  static readonly List<Slot> slots = new List<Slot>();
  Slot slot;

  internal static void Kill(UnityEngine.Object o) {
    if (o == null) return;
    if (Application.isPlaying) UnityEngine.Object.Destroy(o); else UnityEngine.Object.DestroyImmediate(o);
  }

  public UnitySurface(int width, int height) { w = Math.Max(1, width); h = Math.Max(1, height); }

  public void Resize(int width, int height) {
    width = Math.Max(1, width); height = Math.Max(1, height);
    GfxBatch.FlushIfTarget(this);
    if (Rt != null && (width != w || height != h)) DropRt();
    w = width; h = height;
    clipOn = false;
    if (Rt != null) { GfxBatch.BindTarget(this); GL.Clear(true, true, new Color(0, 0, 0, 0)); }
  }
  // пересоздать текстуру (сменилось сглаживание): содержимое теряется, кадр рисуется заново
  public void Recreate() { GfxBatch.FlushIfTarget(this); DropRt(); }
  void DropRt() {
    if (GfxBatch.Bound == this) GfxBatch.Release();
    if (slot != null) { slots.Remove(slot); slot = null; }
    if (Rt != null) { Rt.Release(); Kill(Rt); Rt = null; }
  }
  // Текстура создаётся при первом рисовании: canvas часто создают и сразу меняют ему размер.
  internal void Ensure() {
    if (Rt != null) return;
    Rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) {
      name = "SkyArcCanvas", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false, antiAliasing = Mathf.Max(1, Main ? Msaa : OffMsaa), hideFlags = HideFlags.HideAndDontSave,
    };
    Rt.Create(); Created++;
    slot = new Slot { Owner = new WeakReference<UnitySurface>(this), Rt = Rt };
    slots.Add(slot);
    GfxBatch.BindTarget(this); GL.Clear(true, true, new Color(0, 0, 0, 0));
  }
  // Освободить текстуры поверхностей, на которые не осталось ссылок. Вызывать изредка из главного потока.
  public static void Sweep() {
    for (int i = slots.Count - 1; i >= 0; i--) {
      UnitySurface s;
      if (slots[i].Owner.TryGetTarget(out s)) continue;
      var rt = slots[i].Rt;
      if (rt != null) { rt.Release(); Kill(rt); }
      slots.RemoveAt(i);
    }
  }
  public static int LiveCount { get { return slots.Count; } }
  public static void ReleaseAll() {
    GfxBatch.Flush(); GfxBatch.Release();
    foreach (var s in slots) if (s.Rt != null) { s.Rt.Release(); Kill(s.Rt); UnitySurface o; if (s.Owner.TryGetTarget(out o)) { o.Rt = null; o.slot = null; } }
    slots.Clear();
  }

  // ---------- закраска контуров ----------
  static Color Premul(in Rgba c, float alpha) { float a = c.A * alpha; return new Color(c.R * a, c.G * a, c.B * a, a); }

  public void Fill(List<Contour> contours, bool convex, bool overlap, in DrawState st) {
    if (st.Alpha <= 0 && st.Blend != Blend.Clear) return;
    bool opaqueOver = st.Blend == Blend.SourceOver && st.Grad == null && st.Alpha >= 1 && st.Color.A >= 1;
    bool direct = convex && (!overlap || opaqueOver) && st.Blend != Blend.SoftLight;
    if ((st.ShadowBlur > 0 || st.ShadowDx != 0 || st.ShadowDy != 0) && st.ShadowColor.A > 0) Glow(contours, st);
    if (direct) {
      GfxBatch.Set(this, GfxBatch.White, st.Blend, st.Grad, null, true, true, clipOn, 0);
      Color col = st.Grad != null ? new Color(1, 1, 1, st.Alpha) : Premul(st.Color, st.Alpha);
      for (int i = 0; i < contours.Count; i++) GfxBatch.Fan(contours[i], col, st.Grad != null, st.GradInv);
      return;
    }
    // трафарет: обороты, затем покрывающий прямоугольник
    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
    for (int i = 0; i < contours.Count; i++) {
      var c = contours[i];
      for (int k = 0; k < c.N; k++) {
        float x = c.P[k * 2], y = c.P[k * 2 + 1];
        if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y;
      }
    }
    if (!(x1 > x0) || !(y1 > y0)) return;
    x0 = Mathf.Max(0, x0 - 1); y0 = Mathf.Max(0, y0 - 1); x1 = Mathf.Min(w, x1 + 1); y1 = Mathf.Min(h, y1 + 1);
    if (x1 <= x0 || y1 <= y0) return;
    GfxBatch.Wind(this, contours); GfxBatch.Stencils++;
    GfxBatch.Set(this, GfxBatch.White, st.Blend, st.Grad, null, true, true, clipOn, 1);
    Color cc = st.Grad != null ? new Color(1, 1, 1, st.Alpha) : Premul(st.Color, st.Alpha);
    GfxBatch.Rect(x0, y0, x1, y1, cc, st.Grad != null, st.GradInv);
    GfxBatch.Flush();
  }

  // Свечение (shadowBlur): вокруг каждого контура — полоса, гаснущая наружу; со сдвигом — ещё и сама фигура цветом тени.
  void Glow(List<Contour> contours, in DrawState st) {
    float blur = Mathf.Min(st.ShadowBlur, 64);
    Blend b = st.Blend == Blend.Lighter ? Blend.Lighter : Blend.SourceOver;
    if (st.Blend != Blend.SourceOver && st.Blend != Blend.Lighter) return;
    GfxBatch.Set(this, GfxBatch.White, b, null, null, true, true, clipOn, 0);
    bool offset = st.ShadowDx != 0 || st.ShadowDy != 0;
    for (int i = 0; i < contours.Count; i++) {
      var c = contours[i];
      if (c.N < 3) continue;
      if (offset) GfxBatch.Fan(c, Premul(st.ShadowColor, st.Alpha), false, Mat2D.Identity, st.ShadowDx, st.ShadowDy);
      if (blur >= 0.5f) GfxBatch.Feather(c, blur, Premul(st.ShadowColor, st.Alpha * 0.5f), Premul(st.ShadowColor, st.Alpha * 0.16f), st.ShadowDx, st.ShadowDy);
    }
  }

  // ---------- картинки ----------
  public void Image(IImage src, double sx, double sy, double sw, double sh, float[] quad, in DrawState st) {
    if (st.Alpha <= 0) return;
    Texture tex; bool premul; int iw = src.Width, ih = src.Height;
    var cv = src as Canvas;
    if (cv != null) {
      var us = cv.Surface as UnitySurface;
      if (us == null) return;
      GfxBatch.FlushIfTarget(us);
      us.Ensure();
      if (us == this) { GfxBatch.Flush(); tex = GfxBatch.CopyOf(us); }
      else { if (GfxBatch.Bound == us) GfxBatch.Release(); tex = us.Rt; }
      premul = true;
    } else {
      var ui = src as UnityImage;
      if (ui == null || ui.Tex == null) return;
      tex = ui.Tex; premul = false;
    }
    GfxBatch.Set(this, tex, st.Blend, null, st.Filter, st.Smooth, premul, clipOn, 0);
    float u0 = (float)(sx / iw), u1 = (float)((sx + sw) / iw), v0 = 1 - (float)(sy / ih), v1 = 1 - (float)((sy + sh) / ih);
    if (st.Smooth && (sw < iw || sh < ih)) {
      // участок атласа: полпикселя внутрь, чтобы не подмешивались соседние кадры
      float du = 0.5f / iw, dv = 0.5f / ih;
      if (sw > 1) { u0 += du; u1 -= du; }
      if (sh > 1) { v0 -= dv; v1 += dv; }
    }
    float a = st.Alpha;
    GfxBatch.Quad(quad, u0, v0, u1, v1, new Color(a, a, a, a));
  }

  // ---------- текст ----------
  public double MeasureText(FontSpec font, string text) { return BitmapFont.For(font).Measure(text, font.Px); }

  public void Text(FontSpec font, string text, double x, double y, string align, string baseline, in Mat2D m, double strokeWidth, in DrawState st) {
    if (st.Alpha <= 0) return;
    var bf = BitmapFont.For(font);
    if (bf.Tex == null) return;
    double width = bf.Measure(text, font.Px);
    if (align == "center") x -= width / 2; else if (align == "right" || align == "end") x -= width;
    double k = font.Px / bf.BasePx;
    // top — верх строки глифов в координатах текста
    double top;
    switch (baseline) {
      case "top": case "hanging": top = y; break;
      case "middle": top = y - (bf.Ascent + bf.Descent) * k / 2; break;
      case "bottom": case "ideographic": top = y - (bf.Ascent + bf.Descent) * k; break;
      default: top = y - bf.Ascent * k; break;   // alphabetic
    }
    Color col = st.Grad != null ? new Color(st.Alpha, st.Alpha, st.Alpha, st.Alpha) : Premul(st.Color, st.Alpha);
    bool glow = st.ShadowBlur > 0 && st.ShadowColor.A > 0 && (st.Blend == Blend.SourceOver || st.Blend == Blend.Lighter);
    GfxBatch.Set(this, bf.Tex, st.Blend, null, null, true, false, clipOn, 0);
    if (glow) {
      // свечение текста — бледные копии со сдвигом по кругу
      double r = Math.Min(st.ShadowBlur, 24) * 0.5 / Math.Max(0.01, m.Scale);
      Color gc = Premul(st.ShadowColor, st.Alpha * 0.22f);
      for (int i = 0; i < 8; i++) { double a = Math.PI * 2 * i / 8; bf.Draw(text, x + Math.Cos(a) * r, top + Math.Sin(a) * r, k, m, gc, false); }
    }
    if (strokeWidth > 0) {
      // обводка — копии глифов со сдвигом по кругу
      double r = strokeWidth / 2;
      int steps = r * m.Scale > 2.5 ? 12 : 8;
      for (int i = 0; i < steps; i++) {
        double a = Math.PI * 2 * i / steps;
        bf.Draw(text, x + Math.Cos(a) * r, top + Math.Sin(a) * r, k, m, col, false);
      }
    } else bf.Draw(text, x, top, k, m, col, true);
  }

  // ---------- обрезка ----------
  public void SetClip(List<Contour> contours) {
    GfxBatch.FlushIfTarget(this);
    clipOn = contours != null && contours.Count > 0;
    if (!clipOn) return;
    GfxBatch.ClipMask(this, contours);
  }

  // ---------- пиксели ----------
  public byte[] ReadPixels(int x, int y, int rw, int rh) {
    rw = Math.Max(0, rw); rh = Math.Max(0, rh);
    var data = new byte[rw * rh * 4];
    if (rw == 0 || rh == 0) return data;
    GfxBatch.FlushIfTarget(this);
    Ensure();
    GfxBatch.Release();
    int x0 = Math.Max(0, x), y0 = Math.Max(0, y), x1 = Math.Min(w, x + rw), y1 = Math.Min(h, y + rh);
    if (x1 <= x0 || y1 <= y0) return data;
    RenderTexture.active = Rt;
    var tex = new Texture2D(x1 - x0, y1 - y0, TextureFormat.RGBA32, false, true);
    // ReadPixels отсчитывает строки от низа текстуры на всех платформах
    tex.ReadPixels(new Rect(x0, h - y1, x1 - x0, y1 - y0), 0, 0, false);
    RenderTexture.active = null;
    var px = tex.GetPixels32();
    Kill(tex);
    int tw = x1 - x0, th = y1 - y0;
    for (int row = 0; row < th; row++) {
      int srcRow = th - 1 - row;   // в Texture2D первая строка — нижняя
      for (int col = 0; col < tw; col++) {
        Color32 c = px[srcRow * tw + col];
        int o = ((y0 - y + row) * rw + (x0 - x + col)) * 4;
        if (c.a == 0) continue;
        // обратно из предумноженного вида
        data[o] = (byte)Math.Min(255, (c.r * 255 + c.a / 2) / c.a); data[o + 1] = (byte)Math.Min(255, (c.g * 255 + c.a / 2) / c.a); data[o + 2] = (byte)Math.Min(255, (c.b * 255 + c.a / 2) / c.a); data[o + 3] = c.a;
      }
    }
    return data;
  }

  public void WritePixels(byte[] rgba, int x, int y, int pw, int ph) {
    if (pw <= 0 || ph <= 0) return;
    var tex = new Texture2D(pw, ph, TextureFormat.RGBA32, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
    var px = new Color32[pw * ph];
    for (int row = 0; row < ph; row++) {
      for (int col = 0; col < pw; col++) {
        int o = (row * pw + col) * 4;
        px[(ph - 1 - row) * pw + col] = new Color32(rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]);
      }
    }
    tex.SetPixels32(px); tex.Apply(false, false);
    GfxBatch.Set(this, tex, Blend.Copy, null, null, false, false, false, 0);
    var q = new float[] { x, y, x + pw, y, x + pw, y + ph, x, y + ph };
    GfxBatch.Quad(q, 0, 1, 1, 0, new Color(1, 1, 1, 1));
    GfxBatch.Flush();
    Kill(tex);
  }
}

// Общая сетка и материал: копит треугольники, пока не сменится цель, текстура или режим.
public static class GfxBatch {
  static readonly List<Vector3> verts = new List<Vector3>(4096);
  static readonly List<Color> cols = new List<Color>(4096);
  static readonly List<Vector2> uvs = new List<Vector2>(4096);
  static readonly List<int> tris = new List<int>(8192);
  // Сетки по кругу: каждый вызов отрисовки в кадре — своя сетка. С одной общей сеткой мобильный драйвер (Mali, Adreno)
  // ждёт, пока видеочип дорисует прошлый вызов, прежде чем её перезаписать, — и так ~150 раз за кадр.
  const int MESHES = 256;
  static readonly Mesh[] meshes = new Mesh[MESHES];
  static int meshNext;
  static Mesh NextMesh() {
    if (meshNext >= MESHES) meshNext = 0;
    var m = meshes[meshNext];
    if (m == null) { m = meshes[meshNext] = new Mesh { hideFlags = HideFlags.HideAndDontSave }; m.MarkDynamic(); }
    meshNext++;
    return m;
  }
  static Material mat, windMat;
  static Texture2D white;
  static RenderTexture copyRt;

  // состояние текущей пачки
  static UnitySurface target;
  static Texture tex;
  static Blend blend;
  static Gradient grad;
  static ColorFilter filter;
  static bool smooth, premul, clip;
  static int stencil;   // 0 — обычная закраска, 1 — покрытие после счёта оборотов

  // поверхность, в которую сейчас направлен вывод (пока она не сменилась, текстуру цели не переключаем)
  internal static UnitySurface Bound;
  public static int DrawCalls;   // счётчик для отладки

  static readonly Vector4[] gradColors = new Vector4[8];
  static readonly float[] gradOffsets = new float[8];

  public static Texture2D White {
    get {
      if (white == null) {
        white = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
        white.SetPixel(0, 0, Color.white); white.Apply();
      }
      return white;
    }
  }
  static void Init() {
    if (mat != null) return;
    var sh = Shader.Find("SkyArc/Canvas"); if (sh == null) sh = Resources.Load<Shader>("SkyArc/Shaders/Canvas");
    var ws = Shader.Find("SkyArc/CanvasWind"); if (ws == null) ws = Resources.Load<Shader>("SkyArc/Shaders/CanvasWind");
    mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
    windMat = new Material(ws) { hideFlags = HideFlags.HideAndDontSave };
  }

  internal static void BindTarget(UnitySurface s) {
    if (Bound == s) return;
    if (Bound != null) GL.PopMatrix();
    Bound = null;
    s.Ensure();          // новая текстура привязывается и очищается внутри (повторный вход сюда же)
    if (Bound == s) return;
    Graphics.SetRenderTarget(s.Rt); Switches++;
    GL.PushMatrix();
    GL.LoadPixelMatrix(0, s.Width, s.Height, 0);
    Bound = s;
  }
  // Отвязать цель: перед чтением её текстуры, копированием и в конце кадра.
  public static void Release() {
    if (Bound != null) { GL.PopMatrix(); Bound = null; }
    RenderTexture.active = null;
  }
  // Конец кадра: дорисовать накопленное и вернуть Unity его цель рисования.
  public static void EndFrame() { Flush(); Release(); }

  public static void Set(UnitySurface s, Texture t, Blend b, Gradient g, ColorFilter f, bool sm, bool pm, bool cl, int st) {
    if (target != s || tex != t || blend != b || grad != g || filter != f || smooth != sm || premul != pm || clip != cl || stencil != st || verts.Count > 60000) Flush();
    target = s; tex = t; blend = b; grad = g; filter = f; smooth = sm; premul = pm; clip = cl; stencil = st;
  }
  public static void FlushIfTarget(UnitySurface s) { if (target == s) Flush(); }

  static void Vert(float x, float y, float u, float v, Color c) { verts.Add(new Vector3(x, y, 0)); uvs.Add(new Vector2(u, v)); cols.Add(c); }
  static void GradUv(float x, float y, in Mat2D inv, out float u, out float v) { double gx, gy; inv.Apply(x, y, out gx, out gy); u = (float)gx; v = (float)gy; }

  public static void Fan(Contour c, Color col, bool useGrad, in Mat2D inv, float ox = 0, float oy = 0) {
    if (c.N < 3) return;
    int b = verts.Count;
    for (int k = 0; k < c.N; k++) {
      float x = c.P[k * 2], y = c.P[k * 2 + 1], u = 0.5f, v = 0.5f;
      if (useGrad) GradUv(x, y, inv, out u, out v);
      Vert(x + ox, y + oy, u, v, col);
    }
    for (int k = 1; k < c.N - 1; k++) { tris.Add(b); tris.Add(b + k); tris.Add(b + k + 1); }
  }
  // Полоса вокруг контура шириной d: у края фигуры цвет inner, посередине mid, снаружи прозрачно.
  public static void Feather(Contour c, float d, Color inner, Color mid, float ox, float oy) {
    int n = c.N;
    double area = 0;
    for (int i = 0; i < n; i++) { int j = (i + 1) % n; area += (double)c.P[i * 2] * c.P[j * 2 + 1] - (double)c.P[j * 2] * c.P[i * 2 + 1]; }
    if (area == 0) return;
    float sg = area > 0 ? 1 : -1;
    int b = verts.Count;
    for (int i = 0; i < n; i++) {
      int a = (i - 1 + n) % n, j = (i + 1) % n;
      float px = c.P[i * 2], py = c.P[i * 2 + 1];
      float e1x = px - c.P[a * 2], e1y = py - c.P[a * 2 + 1], e2x = c.P[j * 2] - px, e2y = c.P[j * 2 + 1] - py;
      float l1 = Mathf.Sqrt(e1x * e1x + e1y * e1y), l2 = Mathf.Sqrt(e2x * e2x + e2y * e2y);
      float n1x = 0, n1y = 0, n2x = 0, n2y = 0;
      if (l1 > 1e-6f) { n1x = e1y / l1 * sg; n1y = -e1x / l1 * sg; }
      if (l2 > 1e-6f) { n2x = e2y / l2 * sg; n2y = -e2x / l2 * sg; }
      if (l1 <= 1e-6f) { n1x = n2x; n1y = n2y; }
      if (l2 <= 1e-6f) { n2x = n1x; n2y = n1y; }
      float mx = n1x + n2x, my = n1y + n2y, ml = Mathf.Sqrt(mx * mx + my * my);
      if (ml < 1e-4f) { mx = n1x; my = n1y; ml = 1; }
      mx /= ml; my /= ml;
      // на остром углу нормаль длиннее, но не более чем вдвое
      float cosHalf = Mathf.Max(0.5f, mx * n1x + my * n1y);
      float k = d / cosHalf;
      Vert(px + ox, py + oy, 0.5f, 0.5f, inner);
      Vert(px + ox + mx * k * 0.45f, py + oy + my * k * 0.45f, 0.5f, 0.5f, mid);
      Vert(px + ox + mx * k, py + oy + my * k, 0.5f, 0.5f, Color.clear);
    }
    for (int i = 0; i < n; i++) {
      int j = (i + 1) % n, p = b + i * 3, q = b + j * 3;
      tris.Add(p); tris.Add(q); tris.Add(q + 1); tris.Add(p); tris.Add(q + 1); tris.Add(p + 1);
      tris.Add(p + 1); tris.Add(q + 1); tris.Add(q + 2); tris.Add(p + 1); tris.Add(q + 2); tris.Add(p + 2);
    }
  }
  public static void Rect(float x0, float y0, float x1, float y1, Color col, bool useGrad, in Mat2D inv) {
    int b = verts.Count;
    float u = 0.5f, v = 0.5f;
    if (useGrad) GradUv(x0, y0, inv, out u, out v); Vert(x0, y0, u, v, col);
    if (useGrad) GradUv(x1, y0, inv, out u, out v); Vert(x1, y0, u, v, col);
    if (useGrad) GradUv(x1, y1, inv, out u, out v); Vert(x1, y1, u, v, col);
    if (useGrad) GradUv(x0, y1, inv, out u, out v); Vert(x0, y1, u, v, col);
    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2); tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
  }
  // quad: лево-верх, право-верх, право-низ, лево-низ; (u0, v0) — лево-верх картинки
  public static void Quad(float[] q, float u0, float v0, float u1, float v1, Color col) {
    int b = verts.Count;
    Vert(q[0], q[1], u0, v0, col); Vert(q[2], q[3], u1, v0, col); Vert(q[4], q[5], u1, v1, col); Vert(q[6], q[7], u0, v1, col);
    tris.Add(b); tris.Add(b + 1); tris.Add(b + 2); tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
  }

  static void BlendFactors(Blend b, out float src, out float dst) {
    // UnityEngine.Rendering.BlendMode: Zero 0, One 1, SrcAlpha 5, DstAlpha 7, OneMinusSrcAlpha 10
    switch (b) {
      case Blend.Lighter: src = 1; dst = 1; break;
      case Blend.DestinationOut: src = 0; dst = 10; break;
      case Blend.DestinationIn: src = 0; dst = 5; break;
      case Blend.SourceIn: src = 7; dst = 0; break;
      case Blend.SourceAtop: src = 7; dst = 10; break;
      case Blend.Clear: src = 0; dst = 0; break;
      case Blend.Copy: case Blend.SoftLight: src = 1; dst = 0; break;
      default: src = 1; dst = 10; break;
    }
  }

  // Копия слоя (для рисования слоя в самого себя и для soft-light).
  internal static Texture CopyOf(UnitySurface s) {
    Release();
    if (copyRt == null || copyRt.width != s.Width || copyRt.height != s.Height) {
      if (copyRt != null) { copyRt.Release(); UnitySurface.Kill(copyRt); }
      copyRt = new RenderTexture(s.Width, s.Height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
      copyRt.Create();
    }
    Graphics.Blit(s.Rt, copyRt);
    RenderTexture.active = null;
    return copyRt;
  }

  static void Clear() { verts.Clear(); cols.Clear(); uvs.Clear(); tris.Clear(); }

  public static int Draws, Stencils, Switches;   // вызовы отрисовки, заливки через трафарет, смены цели (замер скорости)
  public static void Flush() {
    if (tris.Count == 0 || target == null) { Clear(); return; }
    Init(); Draws++;
    var s = target;
    s.Ensure();
    float src, dst; BlendFactors(blend, out src, out dst);
    mat.SetFloat("_SrcBlend", src); mat.SetFloat("_DstBlend", dst);
    mat.SetFloat("_ColorMask", 15);
    if (stencil == 1) {
      // покрытие: красить там, где счётчик оборотов не ноль (и внутри обрезки), счётчик обнулить
      mat.SetFloat("_StencilRef", clip ? 0x80 : 0); mat.SetFloat("_StencilRead", clip ? 0xFF : 0x7F); mat.SetFloat("_StencilComp", 2);
      mat.SetFloat("_StencilPass", 1); mat.SetFloat("_StencilFail", 1); mat.SetFloat("_StencilWrite", 0x7F);
    } else if (clip) {
      mat.SetFloat("_StencilRef", 0x80); mat.SetFloat("_StencilRead", 0x80); mat.SetFloat("_StencilComp", 3);
      mat.SetFloat("_StencilPass", 0); mat.SetFloat("_StencilFail", 0); mat.SetFloat("_StencilWrite", 0);
    } else {
      mat.SetFloat("_StencilRef", 0); mat.SetFloat("_StencilRead", 255); mat.SetFloat("_StencilComp", 8);
      mat.SetFloat("_StencilPass", 0); mat.SetFloat("_StencilFail", 0); mat.SetFloat("_StencilWrite", 0);
    }
    var t = tex != null ? tex : White;
    if (t != white) t.filterMode = smooth ? FilterMode.Bilinear : FilterMode.Point;
    mat.SetTexture("_MainTex", t);
    mat.SetFloat("_Premul", premul ? 1 : 0);
    if (grad != null) {
      int n = Math.Min(8, grad.Offsets.Count);
      for (int i = 0; i < 8; i++) {
        if (n == 0) { gradColors[i] = Vector4.zero; gradOffsets[i] = 0; continue; }
        int k = Math.Min(i, n - 1);
        Rgba c = grad.Colors[k];
        gradColors[i] = new Vector4(c.R * c.A, c.G * c.A, c.B * c.A, c.A);
        gradOffsets[i] = (float)grad.Offsets[k];
      }
      mat.SetVectorArray("_GradColors", gradColors); mat.SetFloatArray("_GradOffsets", gradOffsets); mat.SetFloat("_GradCount", n);
      if (grad.Radial) {
        double dr = grad.R1 - grad.R0;
        mat.SetFloat("_Mode", 2);
        mat.SetVector("_GradA", new Vector4((float)grad.X1, (float)grad.Y1, (float)grad.R0, dr != 0 ? (float)(1 / dr) : 1e6f));
      } else {
        double dx = grad.X1 - grad.X0, dy = grad.Y1 - grad.Y0, l2 = dx * dx + dy * dy;
        mat.SetFloat("_Mode", 1);
        mat.SetVector("_GradA", new Vector4((float)grad.X0, (float)grad.Y0, l2 > 0 ? (float)(dx / l2) : 0, l2 > 0 ? (float)(dy / l2) : 0));
      }
    } else mat.SetFloat("_Mode", 0);
    if (filter != null) {
      var M = filter.M;
      var fm = new Matrix4x4();
      for (int r = 0; r < 4; r++) for (int c = 0; c < 4; c++) fm[r, c] = M[r * 5 + c];
      mat.SetMatrix("_FilterM", fm); mat.SetVector("_FilterO", new Vector4(M[4], M[9], M[14], M[19])); mat.SetFloat("_UseFilter", 1);
    } else mat.SetFloat("_UseFilter", 0);
    if (blend == Blend.SoftLight) { mat.SetTexture("_BackTex", CopyOf(s)); mat.SetFloat("_SoftLight", 1); } else mat.SetFloat("_SoftLight", 0);
    DrawNow(s, mat);
  }

  static void DrawNow(UnitySurface s, Material m) {
    var mesh = NextMesh();
    mesh.Clear();
    mesh.SetVertices(verts);
    if (cols.Count == verts.Count) mesh.SetColors(cols);
    if (uvs.Count == verts.Count) mesh.SetUVs(0, uvs);
    mesh.SetTriangles(tris, 0, false);
    BindTarget(s);
    m.SetPass(0);
    Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
    DrawCalls++;
    Clear();
  }

  // Счёт оборотов контуров в трафарете (первый проход сложной закраски).
  public static void Wind(UnitySurface s, List<Contour> contours) {
    Flush();
    Init();
    for (int i = 0; i < contours.Count; i++) {
      var c = contours[i];
      if (c.N < 3) continue;
      int b = verts.Count;
      for (int k = 0; k < c.N; k++) verts.Add(new Vector3(c.P[k * 2], c.P[k * 2 + 1], 0));
      for (int k = 1; k < c.N - 1; k++) { tris.Add(b); tris.Add(b + k); tris.Add(b + k + 1); }
    }
    if (tris.Count > 0) DrawNow(s, windMat); else Clear();
    target = null;
  }

  // Область обрезки: старший бит трафарета = внутри контуров.
  public static void ClipMask(UnitySurface s, List<Contour> contours) {
    Flush();
    Init();
    // 1) снять старый бит обрезки со всего слоя
    FullQuad(s);
    mat.SetFloat("_ColorMask", 0); mat.SetFloat("_SrcBlend", 0); mat.SetFloat("_DstBlend", 1);
    mat.SetFloat("_StencilRef", 0); mat.SetFloat("_StencilRead", 255); mat.SetFloat("_StencilComp", 8);
    mat.SetFloat("_StencilPass", 1); mat.SetFloat("_StencilFail", 0); mat.SetFloat("_StencilWrite", 0x80);
    mat.SetFloat("_Mode", 0); mat.SetFloat("_UseFilter", 0); mat.SetFloat("_SoftLight", 0); mat.SetTexture("_MainTex", White);
    DrawNow(s, mat);
    // 2) обороты контуров
    Wind(s, contours);
    // 3) где счётчик не ноль — поставить бит обрезки и обнулить счётчик
    FullQuad(s);
    mat.SetFloat("_StencilRef", 0x80); mat.SetFloat("_StencilRead", 0x7F); mat.SetFloat("_StencilComp", 2);
    mat.SetFloat("_StencilPass", 2); mat.SetFloat("_StencilFail", 0); mat.SetFloat("_StencilWrite", 0xFF);
    DrawNow(s, mat);
    target = null;
  }
  static void FullQuad(UnitySurface s) {
    Clear();
    Vert(0, 0, 0, 0, Color.clear); Vert(s.Width, 0, 0, 0, Color.clear); Vert(s.Width, s.Height, 0, 0, Color.clear); Vert(0, s.Height, 0, 0, Color.clear);
    tris.Add(0); tris.Add(1); tris.Add(2); tris.Add(0); tris.Add(2); tris.Add(3);
  }
}

}
