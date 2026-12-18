// Растровый шрифт: атлас глифов (белые буквы с прозрачностью) и таблица размеров, снятые из браузера —
// текст в Unity выглядит так же, как в веб-версии, и не зависит от шрифтов устройства.
// Ресурсы: Resources/SkyArc/Fonts/<имя>.json (таблица) и <имя>_atlas.png.
using System;
using System.Collections.Generic;
using UnityEngine;
using SkyArc.Gfx;

namespace SkyArc.UnityRt {

public sealed class BitmapFont {
  [Serializable] class GlyphRec { public int c; public float x, y, w, h, ox, oy, adv; public int col; }
  [Serializable] class FontRec { public float px, ascent, descent; public GlyphRec[] glyphs; }

  struct Glyph { public float X, Y, W, H, Ox, Oy, Adv; public bool Color; }

  public Texture2D Tex;
  public double BasePx = 48, Ascent = 40, Descent = 10;
  readonly Dictionary<int, Glyph> glyphs = new Dictionary<int, Glyph>();
  float fallbackAdv = 24;

  static readonly Dictionary<string, BitmapFont> fonts = new Dictionary<string, BitmapFont>();
  static readonly Dictionary<string, BitmapFont> byFamily = new Dictionary<string, BitmapFont>();

  // Семейство CSS → атлас: пиксельный шрифт игры или обычный без засечек.
  public static BitmapFont For(FontSpec f) {
    BitmapFont bf;
    if (byFamily.TryGetValue(f.Family, out bf)) return bf;
    string name = f.Family.IndexOf("Montserrat", StringComparison.OrdinalIgnoreCase) >= 0 ? "mont" : f.Family.IndexOf("Pixelify", StringComparison.OrdinalIgnoreCase) >= 0 ? "pixel" : f.Family.IndexOf("Press Start", StringComparison.OrdinalIgnoreCase) >= 0 ? "press" : "sans";
    bf = Load(name);
    if (bf.Tex == null && name == "mont") bf = Load("sans");
    if (bf.Tex == null && name != "pixel") bf = Load("pixel");
    byFamily[f.Family] = bf;
    return bf;
  }
  public static BitmapFont Load(string name) {
    BitmapFont bf;
    if (fonts.TryGetValue(name, out bf)) return bf;
    bf = new BitmapFont();
    fonts[name] = bf;
    var table = Resources.Load<TextAsset>("SkyArc/Fonts/" + name);
    var tex = Resources.Load<Texture2D>("SkyArc/Fonts/" + name + "_atlas");
    if (table == null || tex == null) return bf;
    var rec = JsonUtility.FromJson<FontRec>(table.text);
    if (rec == null || rec.glyphs == null) return bf;
    bf.Tex = tex; bf.BasePx = rec.px; bf.Ascent = rec.ascent; bf.Descent = rec.descent;
    foreach (var g in rec.glyphs) bf.glyphs[g.c] = new Glyph { X = g.x, Y = g.y, W = g.w, H = g.h, Ox = g.ox, Oy = g.oy, Adv = g.adv, Color = g.col != 0 };
    Glyph q;
    bf.fallbackAdv = bf.glyphs.TryGetValue('?', out q) ? q.Adv : rec.px * 0.5f;
    return bf;
  }

  static int Next(string s, ref int i) {
    char c = s[i++];
    if (char.IsHighSurrogate(c) && i < s.Length && char.IsLowSurrogate(s[i])) return char.ConvertToUtf32(c, s[i++]);
    return c;
  }
  bool Find(int cp, out Glyph g) {
    if (glyphs.TryGetValue(cp, out g)) return true;
    if (cp == 0xFE0F || cp == 0x200D) { g = default(Glyph); return false; }   // служебные знаки эмодзи
    if (cp == 0xA0 && glyphs.TryGetValue(' ', out g)) return true;
    if (glyphs.TryGetValue('?', out g)) return true;
    g = new Glyph { Adv = fallbackAdv };
    return true;
  }

  public double Measure(string text, double px) {
    if (string.IsNullOrEmpty(text)) return 0;
    double w = 0;
    for (int i = 0; i < text.Length;) { Glyph g; if (Find(Next(text, ref i), out g)) w += g.Adv; }
    return w * px / BasePx;
  }

  readonly float[] q = new float[8];
  // (x, top) — левый верхний угол строки в координатах текста, k — масштаб от размера атласа, m — матрица в пиксели слоя.
  public void Draw(string text, double x, double top, double k, in Mat2D m, Color col, bool colorGlyphs) {
    if (Tex == null) return;
    float tw = Tex.width, th = Tex.height;
    for (int i = 0; i < text.Length;) {
      Glyph g;
      if (!Find(Next(text, ref i), out g)) continue;
      if (g.W > 0 && g.H > 0 && (colorGlyphs || !g.Color)) {
        double gx = x + g.Ox * k, gy = top + g.Oy * k, gw = g.W * k, gh = g.H * k, px, py;
        m.Apply(gx, gy, out px, out py); q[0] = (float)px; q[1] = (float)py;
        m.Apply(gx + gw, gy, out px, out py); q[2] = (float)px; q[3] = (float)py;
        m.Apply(gx + gw, gy + gh, out px, out py); q[4] = (float)px; q[5] = (float)py;
        m.Apply(gx, gy + gh, out px, out py); q[6] = (float)px; q[7] = (float)py;
        // цветные глифы (эмодзи) не перекрашиваются: только прозрачность
        Color c = g.Color ? new Color(col.a, col.a, col.a, col.a) : col;
        GfxBatch.Quad(q, g.X / tw, 1 - g.Y / th, (g.X + g.W) / tw, 1 - (g.Y + g.H) / th, c);
      }
      x += g.Adv * k;
    }
  }
}

}
