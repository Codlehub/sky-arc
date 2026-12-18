// Слои мира (часть порта src/render/renderer.js): следы на полу, поверхности, ловушки, темнота, тайные комнаты, грядки,
// комнаты и двери, печать арены, зоны атак, добыча на полу.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SkyArc.Core;
using SkyArc.Gfx;
using static SkyArc.Core.I18n;

namespace SkyArc.Render {

public sealed partial class Renderer {
  // Следы на полу: рисунок один раз на маленький холст (по виду и цвету), дальше — одним drawImage.
  static readonly Dictionary<string, Canvas> decalCache = new Dictionary<string, Canvas>();
  static Canvas DecalSprite(string kind, string color, int seed) {
    string key = (kind ?? "undefined") + (color ?? "undefined") + seed;
    Canvas cached;
    if (decalCache.TryGetValue(key, out cached)) return cached;
    Canvas c = GfxHost.CreateCanvas(); c.Height = 32; c.Width = 32;   // c.width = c.height = 32: сначала высота
    Ctx q = c.GetContext();
    Func<double, double> rnd = (i) => { double v = Math.Sin(seed * 91.7 + i * 12.9898) * 43758.5453; return v - Math.Floor(v); };
    if (kind == "scorch") {
      Gradient gr = q.CreateRadialGradient(16, 16, 1, 16, 16, 16); gr.AddColorStop(0, "rgba(20,12,8,0.9)"); gr.AddColorStop(0.6, "rgba(40,24,14,0.55)"); gr.AddColorStop(1, "rgba(40,24,14,0)");
      q.FillStyle = gr; q.FillRect(0, 0, 32, 32);
      q.FillStyle = "rgba(255,140,40,0.35)"; for (int i = 0; i < 6; i++) q.FillRect(6 + rnd(i) * 20, 6 + rnd(i + 9) * 20, 1.5, 1.5);
    } else if (kind == "debris") {
      for (int i = 0; i < 7; i++) { q.FillStyle = i % 3 != 0 ? color : "rgba(255,255,255,0.25)"; q.Save(); q.Translate(6 + rnd(i) * 20, 8 + rnd(i + 5) * 16); q.Rotate(rnd(i + 2) * 6); q.FillRect(-2.5, -1, 5, 2); q.Restore(); }
    } else {   // пятно: капли вокруг большого пятна, края темнее
      string dark = "rgba(0,0,0,0.25)";
      q.FillStyle = color; q.GlobalAlpha = 0.55;
      q.BeginPath(); q.Ellipse(16, 16, 9 + rnd(1) * 3, 7 + rnd(2) * 3, rnd(3) * 3, 0, Math.PI * 2); q.Fill();
      for (int i = 0; i < 6; i++) { double a = rnd(i + 4) * 6.28, d = 9 + rnd(i + 8) * 6; q.BeginPath(); q.Arc(16 + Math.Cos(a) * d, 16 + Math.Sin(a) * d, 1 + rnd(i) * 2, 0, Math.PI * 2); q.Fill(); }
      q.GlobalAlpha = 1; q.GlobalCompositeOperation = "source-atop"; q.FillStyle = dark; q.BeginPath(); q.Ellipse(18, 18, 8, 6, 0, 0, Math.PI * 2); q.Fill();
    }
    decalCache[key] = c;
    return c;
  }
  public void DrawDecals(Ctx g, World w) {
    if (w.Decals.Count == 0) return;
    foreach (Decal d in w.Decals) {
      if (!InView(View, d.X, d.Y)) continue;
      Canvas img = DecalSprite(d.Kind, d.Color, d.Seed); double s = d.R / 12;
      g.Save(); g.Translate(d.X, d.Y); g.Scale(1, 0.62); g.Rotate(d.Rot);
      g.GlobalAlpha = d.Kind == "scorch" ? 0.85 : 0.75;
      g.DrawImage(img, -16 * s, -16 * s, 32 * s, 32 * s);
      g.Restore();
    }
  }

  // Поверхности тайлов (SA.Env): трава, огонь, пепел, лужа, лужа под током.
  static double SurfHash(double a, double b) { double s = Math.Sin(a * 127.1 + b * 311.7) * 43758.5453; return s - Math.Floor(s); }
  public void DrawSurfaces(Ctx g, World w) {
    byte[] S = w.Surf; FireTiles = new List<double[]>();
    if (S == null) return;
    ProcInfo P = w.Nav.Proc; double T = P.T; ViewRect v = View; double t = Time; bool rain = w.Weather == "rain" || w.Weather == "storm";
    int x0 = (int)Math.Max(0, Math.Floor(v.X0 / T)), x1 = (int)Math.Min(P.Tw - 1, Math.Floor(v.X1 / T)), y0 = (int)Math.Max(0, Math.Floor(v.Y0 / T)), y1 = (int)Math.Min(P.Th - 1, Math.Floor(v.Y1 / T));
    for (int ty = y0; ty <= y1; ty++) for (int tx = x0; tx <= x1; tx++) {
      int s = S[ty * P.Tw + tx];
      if (s == 0) continue;
      double x = tx * T, y = ty * T, hv = SurfHash(tx, ty);
      if (s == 1) {   // высокая трава: густые пучки стеблей колышутся на ветру
        g.FillStyle = "rgba(52,96,40,0.35)"; g.FillRect(x + 1, y + 6, T - 2, T - 6);
        for (int k = 0; k < 4; k++) {
          double bx = x + 5 + ((hv * 97 + k * 0.27) % 1) * (T - 10), by = y + 12 + ((hv * 53 + k * 0.41) % 1) * (T - 14);
          for (int j = -2; j <= 2; j++) {
            double hgt = 9 + ((hv * 13 + k + j * 3) % 5), sw = Math.Sin(t * 2.2 + bx * 0.12 + j) * 1.8 + j * 1.6;
            g.FillStyle = (j + k) % 3 == 0 ? "#8fd068" : (j + k) % 3 == 1 ? "#5fae48" : "#3f8a34";
            g.BeginPath(); g.MoveTo(bx + j * 2 - 1.6, by + 4); g.LineTo(bx + j * 2 + sw, by - hgt); g.LineTo(bx + j * 2 + 1.6, by + 4); g.Fill();   // треугольник: в пиксельном слое как кривая, а в Unity — без трафарета
          }
        }
      } else if (s == 2) {   // огонь: языки пламени и свечение
        FireTiles.Add(new[] { x + T / 2, y + T / 2 });
        g.FillStyle = "rgba(40,20,10,0.45)"; g.FillRect(x + 2, y + 2, T - 4, T - 4);
        Tiles.Glow(g, x + T / 2, y + T / 2, T * 0.9, "255,140,40", 0.45 + Math.Sin(t * 12 + hv * 9) * 0.1);
        for (int k = 0; k < 3; k++) {
          double fx = x + 6 + k * 10 + hv * 4, fh = 9 + Math.Sin(t * 14 + k * 2 + hv * 7) * 4;
          g.FillStyle = "#ff6a1a"; g.BeginPath(); g.MoveTo(fx - 4, y + T - 6); g.QuadraticCurveTo(fx, y + T - 6 - fh * 1.6, fx + 4, y + T - 6); g.Fill();
          g.FillStyle = "#ffd23f"; g.BeginPath(); g.MoveTo(fx - 2, y + T - 6); g.QuadraticCurveTo(fx, y + T - 6 - fh, fx + 2, y + T - 6); g.Fill();
        }
        if (U.Random() < 0.05) { double px = x + U.Random() * T, pvx = (U.Random() - 0.5) * 10, pvy = -30 - U.Random() * 30; Fx.Add(new FxPart { Kind = "p", X = px, Y = y + T * 0.4, Vx = pvx, Vy = pvy, Color = "#ffb13b", Life = 0.7, T = 0, Size = 1.4, Glow = true }); }
      } else if (s == 3) {   // пепел
        g.FillStyle = "rgba(30,26,24,0.5)"; g.FillRect(x + 3, y + 3, T - 6, T - 6);
        g.FillStyle = "rgba(120,110,100,0.5)"; for (int k = 0; k < 4; k++) g.FillRect(x + 5 + ((hv * 61 + k * 5.1) % 1) * (T - 10), y + 5 + ((hv * 29 + k * 3.3) % 1) * (T - 10), 2, 2);
      } else {   // лужа (под током — светится и трещит)
        bool shock = s == 5;
        g.FillStyle = shock ? "rgba(120,220,255,0.55)" : "rgba(70,140,220,0.42)";
        g.FillRect(x + 2, y + 3, T - 4, T - 6); g.FillRect(x + 4, y + 1, T - 8, T - 2);
        g.FillStyle = "rgba(200,235,255,0.45)"; g.FillRect(x + 6, y + 6, 8, 2);
        if (rain && !shock) {
          double k = (t * 1.3 + hv) % 1;
          g.StrokeStyle = "rgba(220,240,255," + Js.Str(0.6 - k * 0.6) + ")"; g.LineWidth = 1;
          g.BeginPath(); g.Ellipse(x + 8 + hv * 16, y + 10 + hv * 12, 2 + k * 7, 1 + k * 3, 0, 0, U.TAU); g.Stroke();
        }
        if (shock) {
          FireTiles.Add(new[] { x + T / 2, y + T / 2 });
          Tiles.Glow(g, x + T / 2, y + T / 2, T * 0.8, "150,230,255", 0.5);
          g.StrokeStyle = "#e8fbff"; g.LineWidth = 1.2; g.BeginPath();
          double px = x + 2, py = y + T / 2;
          g.MoveTo(px, py);
          for (int k = 1; k <= 5; k++) { px = x + 2 + k * (T - 4) / 5; py = y + T / 2 + (U.Random() - 0.5) * 12; g.LineTo(px, py); }
          g.Stroke();
        }
      }
    }
  }
  // Ловушки: плита шипов (кончики перед выдвижением, шипы вверх), решётка струи (разогрев светится, огонь — частицами).
  static readonly double[][] SPIKES = { new[] { -0.5, -0.5 }, new[] { 0.5, -0.5 }, new[] { -0.5, 0.5 }, new[] { 0.5, 0.5 } };
  public void DrawTraps(Ctx g, World w) {
    if (w.Traps == null || w.Traps.Count == 0) return;
    double T = w.Nav.Proc != null ? w.Nav.Proc.T : 32, h = T * 0.42, dt = U.Or(FrameDt, 1.0 / 60);
    foreach (Trap t in w.Traps) {
      if (!InView(View, t.X, t.Y)) continue;
      if (t.Kind == "spikes") {
        g.FillStyle = "#2a2a33"; g.FillRect(t.X - h, t.Y - h, h * 2, h * 2);
        g.FillStyle = "#4a4a56"; g.FillRect(t.X - h + 1, t.Y - h + 1, h * 2 - 2, h * 2 - 2);
        double up = t.State == "up" ? 1 : t.State == "rise" ? 0.35 : 0;
        foreach (var o in SPIKES) {
          double sx = t.X + o[0] * h, sy = t.Y + o[1] * h + 3;
          g.FillStyle = "#16161c"; g.FillRect(sx - 2.5, sy - 1, 5, 3);
          if (up != 0) {
            double ht = 3 + up * 9;
            g.FillStyle = "#c8ccd8"; g.BeginPath(); g.MoveTo(sx - 3, sy); g.LineTo(sx, sy - ht); g.LineTo(sx + 3, sy); g.ClosePath(); g.Fill();
            g.FillStyle = "#ffffff"; g.FillRect(sx - 0.5, sy - ht + 1, 1, ht * 0.5);
          }
        }
      } else if (t.Kind == "vent") {
        g.FillStyle = "#26262e"; g.FillRect(t.X - h, t.Y - h, h * 2, h * 2);
        g.FillStyle = "#55555f"; for (int i = -1; i <= 1; i++) { if (t.Dx != 0) g.FillRect(t.X - h + 2, t.Y + i * h * 0.6 - 1, h * 2 - 4, 2); else g.FillRect(t.X + i * h * 0.6 - 1, t.Y - h + 2, 2, h * 2 - 4); }
        if (t.State == "warm" || t.State == "fire") Tiles.Glow(g, t.X, t.Y, t.State == "fire" ? 34 : 20 + Math.Sin(Time * 30) * 4, "255,120,40", t.State == "fire" ? 0.8 : 0.5);
        if (t.State == "fire") {
          for (int k = 0; k < 3; k++) Tiles.Glow(g, t.X + t.Dx * T * (0.9 + k * 0.9), t.Y + t.Dy * T * (0.9 + k * 0.9), 26, "255,150,50", 0.45);
          if (Fx.Count < 380) for (int i = 0; i < 4; i++) {
            double s = 160 + U.Random() * 120, sp = (U.Random() - 0.5) * 0.5, a = Math.Atan2(t.Dy, t.Dx) + sp;
            string col = U.Random() < 0.5 ? "#ffd23f" : "#ff6a1a"; double size = 3 + U.Random() * 3;
            Fx.Add(new FxPart { Kind = "p", X = t.X, Y = t.Y - 6, Vx = Math.Cos(a) * s, Vy = Math.Sin(a) * s - 20, Color = col, Life = 0.42, T = 0, Size = size, Glow = true, Drag = 0.97, Grav = -40 });
          }
        } else if (t.State == "warm" && U.Random() < dt * 20) { double px = t.X + (U.Random() - 0.5) * 10; Fx.Add(new FxPart { Kind = "p", X = px, Y = t.Y - 4, Vx = 0, Vy = -30, Color = "rgba(80,80,90,0.6)", Life = 0.6, T = 0, Size = 3, Puff = true, Drag = 0.95, Grav = 0 }); }
      }
    }
  }

  // Тёмная комната: экран гаснет, светло только вокруг героев, факелов, жаровен, выстрелов героя и огня.
  // Темнота рисуется в холст вчетверо меньше экрана и растягивается — на телефоне это дёшево.
  static Canvas holeImg;
  static Canvas Hole() {
    if (holeImg != null) return holeImg;
    holeImg = GfxHost.CreateCanvas(); holeImg.Height = 64; holeImg.Width = 64;   // width = height = 64: сначала высота
    Ctx q = holeImg.GetContext(); Gradient gr = q.CreateRadialGradient(32, 32, 2, 32, 32, 32);
    gr.AddColorStop(0, "rgba(255,255,255,1)"); gr.AddColorStop(0.55, "rgba(255,255,255,0.85)"); gr.AddColorStop(1, "rgba(255,255,255,0)");
    q.FillStyle = gr; q.FillRect(0, 0, 64, 64);
    return holeImg;
  }
  static readonly Dictionary<string, double> LIGHTS = new Dictionary<string, double> {
    { "brazier", 90 }, { "lantern", 70 }, { "stonelantern", 70 }, { "lamppost", 80 }, { "crystal", 60 }, { "candles", 50 }, { "cauldron", 60 }, { "mushtall", 45 },
  };
  public void DrawDarkness(Ctx @out, World w, double camX, double camY, double dt) {
    DarkA = DarkA + ((w.InDark ? 1 : 0) - DarkA) * Math.Min(1, dt * 4);
    if (DarkA < 0.02) return;
    double z = Cam.Zoom; int q = 4, cw = (int)Math.Ceiling(Vw / q), ch = (int)Math.Ceiling(Vh / q);
    Canvas c = DarkCanvas;
    if (c == null || c.Width != cw || c.Height != ch) { c = DarkCanvas = GfxHost.CreateCanvas(); c.Width = cw; c.Height = ch; }
    Ctx g = c.GetContext();
    g.GlobalCompositeOperation = "source-over"; g.GlobalAlpha = 1; g.ClearRect(0, 0, cw, ch);
    g.FillStyle = "rgba(4,4,14," + Js.Str(0.93 * DarkA) + ")"; g.FillRect(0, 0, cw, ch);
    g.GlobalCompositeOperation = "destination-out";
    Canvas img = Hole(); double flick = 1 + Math.Sin(Time * 9) * 0.04;
    Action<double, double, double, double> light = (x, y, R, a) => {
      double sx = ((x - camX) * z + Vw / 2) / q, sy = ((y - camY) * z + Vh / 2) / q, r = R * z / q;
      if (sx < -r || sy < -r || sx > cw + r || sy > ch + r) return;
      g.GlobalAlpha = a; g.DrawImage(img, sx - r, sy - r, r * 2, r * 2);
    };
    foreach (Hero h in w.Heroes) if (!h.Down) light(h.X, h.Y - 20, (h == w.Player ? 150 : 95) * flick, 1);
    foreach (DecorItem d in Decor) { double R; if (d.Torch) R = 75; else if (d.Type == null || !LIGHTS.TryGetValue(d.Type, out R)) R = 0; if (R != 0) light(d.X, d.Y - 24, R * flick, 0.9); }
    foreach (Projectile p in w.Projectiles) if (p.Owner == "player") light(p.X, p.Y, 44, 0.7);
    foreach (Hazard zz in w.Hazards) if (zz.Owner == "player" && zz.Shape != null && U.Truthy(zz.Shape.R)) light(zz.Shape.X, zz.Shape.Y, zz.Shape.R * 1.4, 0.7);
    if (w.Traps != null) foreach (Trap t in w.Traps) if (t.Kind == "vent" && t.State == "fire") light(t.X + t.Dx * 48, t.Y + t.Dy * 48, 90, 0.9);
    if (FireTiles != null) foreach (double[] f in FireTiles) light(f[0], f[1], 56 * flick, 0.75);   // горящая трава и лужи под током светят
    g.GlobalAlpha = 1; g.GlobalCompositeOperation = "source-over";
    @out.Save(); @out.SetTransform(Dpr, 0, 0, Dpr, 0, 0); @out.ImageSmoothingEnabled = true;
    @out.DrawImage(c, 0, 0, Vw, Vh);
    @out.Restore();
  }
  // Точка внутри ещё не раскрытой тайной комнаты или прохода к ней.
  // Туман данжа: неоткрытые клетки — пустота цвета края карты. Маска «клетка = пиксель» растягивается со сглаживанием —
  // край тумана мягкий. Перерисовывается, только когда туман изменился (Dungeon.FogVer).
  Canvas fogCv; Dungeon fogDg; int fogVer; bool fogAnim;
  public void DrawDungeonFog(Ctx g, World w) {
    // открытая часть проявляется за FOG_FADE с (пока идёт проявление — туман перерисовывается каждый кадр, и ещё раз после)
    Dungeon dg = w.Dungeon; ProcInfo Pn = w.Nav.Proc; double now = w.Time; bool anim = now < dg.FogEnd;
    if (fogCv == null || fogDg != dg || fogVer != dg.FogVer || anim || fogAnim) {
      Canvas c = fogCv != null && fogDg == dg ? fogCv : GfxHost.CreateCanvas();
      if (c.Width != Pn.Tw || c.Height != Pn.Th) { c.Width = Pn.Tw; c.Height = Pn.Th; }
      Ctx cg = c.GetContext(); ImageData img = cg.CreateImageData(Pn.Tw, Pn.Th);
      string[] cs = HexRgb((Theme != null ? Theme.Void : null) ?? "#07070f").Split(',');
      byte r = byte.Parse(cs[0]), gg = byte.Parse(cs[1]), b = byte.Parse(cs[2]);
      for (int i = 0; i < dg.Fog.Length; i++) {
        int a = 255;
        if (dg.Fog[i] != 0) { double k = 1 - (now - dg.FogAt[i]) / Dungeon.FOG_FADE; if (k <= 0) continue; a = (int)Math.Floor(255 * Math.Min(1, k)); }
        img.Data[i * 4] = r; img.Data[i * 4 + 1] = gg; img.Data[i * 4 + 2] = b; img.Data[i * 4 + 3] = (byte)a;
      }
      cg.PutImageData(img, 0, 0);
      fogCv = c; fogDg = dg; fogVer = dg.FogVer; fogAnim = anim;
    }
    g.Save(); g.ImageSmoothingEnabled = true;
    g.DrawImage(fogCv, 0, 0, Pn.Tw * Pn.T, Pn.Th * Pn.T);
    g.Restore();
  }
  public bool HiddenAt(World w, double x, double y) {
    ProcInfo P = w.Nav.Proc; if (P == null || P.Secrets == null || P.Secrets.Count == 0) return false;
    foreach (ProcSecret s in P.Secrets) {
      if (w.Revealed != null && w.Revealed[s.Room]) continue;
      double T = P.T; int[] c = s.Cover;
      if (x >= c[0] * T && x < (c[2] + 1) * T && y >= c[1] * T && y < (c[3] + 1) * T) return true;
    }
    return false;
  }
  // Грядка сада: земля с бороздами; росток → куст → бутоны → созревшее растение со светом; закрытая — доска с замком.
  public void DrawPlot(Ctx g, Npc e, World w) {
    PlotStateData s = ProfileService.PlotState(w.Profile, e.Plot, RenderEnv.NowMs()); double x = e.X, y = e.Y - 6, t = Time;
    bool hasSeed = !string.IsNullOrEmpty(s.Seed);
    string bed = s.Locked ? "bed_locked" : hasSeed ? (s.Ripe ? "bed_ripe" : s.K > 0.5 ? "bed_grow" : "bed_sprout") : "bed";
    if (Tiles.DrawObj(g, bed, x, y + 16) != 0) {
      if (s.Locked) { Label(g, Js.Str(s.Price) + " ◉", x, y - 18, "#c9b38a"); return; }
      if (hasSeed) {
        SeedDef def = World.D.Seeds[s.Seed];
        if (s.Ripe) {
          Tiles.Glow(g, x, y - 4, 26 + Math.Sin(t * 4) * 3, "255,230,140", 0.5);
          if (U.Random() < 0.1) { double px = x + (U.Random() - 0.5) * 24; Fx.Add(new FxPart { Kind = "p", X = px, Y = y - 10, Vx = 0, Vy = -20, Color = "#fff3b0", Life = 0.8, T = 0, Size = 1.6, Glow = true }); }
        }
        g.Save();
        for (int i = 0; i < 3; i++) { double q = (t * 0.5 + i / 3.0 + e.Plot * 0.17) % 1; g.GlobalAlpha = 1 - q; g.FillStyle = def.Color; g.FillRect(x - 10 + i * 9, y - q * 14, 2, 2); }   // искры цвета растения
        g.Restore();
        if (s.Watered && !s.Ripe) { g.FillStyle = "rgba(90,170,255,0.35)"; g.FillRect(x - 13, y + 8, 26, 3); }
      }
      PlotLabel(g, s, x, y); return;
    }
    g.Save();
    g.FillStyle = "rgba(0,0,0,0.3)"; g.FillRect(x - 15, y - 9, 32, 21);
    g.FillStyle = s.Locked ? "#5a4632" : "#5a3a22"; g.FillRect(x - 16, y - 10, 32, 20);
    g.FillStyle = s.Locked ? "#7a6248" : "#7a5232"; g.FillRect(x - 16, y - 10, 32, 3);
    if (s.Locked) {
      g.FillStyle = "#8a7258"; for (int i = -12; i <= 12; i += 8) g.FillRect(x + i - 3, y - 7, 6, 16);
      g.Font = "14px \"Segoe UI Emoji\", sans-serif"; g.TextAlign = "center"; g.FillText("🔒", x, y + 5);
      g.Restore(); Label(g, Js.Str(s.Price) + " ◉", x, y - 16, "#c9b38a"); return;
    }
    g.FillStyle = "#3e2614"; for (int i = -11; i <= 11; i += 7) g.FillRect(x + i - 1, y - 6, 2, 14);   // борозды
    if (!string.IsNullOrEmpty(s.Seed)) {
      SeedDef def = World.D.Seeds[s.Seed]; string col = def.Color; double k = s.Ripe ? 1 : s.K, sway = Math.Sin(t * 2 + e.Plot) * 1.2;
      double hgt = 4 + k * 16;
      foreach (double dx in new double[] { -8, 0, 8 }) {
        g.StrokeStyle = "#3c8a2a"; g.LineWidth = 2; g.BeginPath(); g.MoveTo(x + dx, y + 4); g.QuadraticCurveTo(x + dx + sway, y + 4 - hgt * 0.6, x + dx + sway * 1.5, y + 4 - hgt); g.Stroke();
        if (k > 0.33) { g.FillStyle = "#5ab83a"; g.BeginPath(); g.Ellipse(x + dx - 3 + sway, y + 4 - hgt * 0.55, 3.5, 1.8, -0.6, 0, U.TAU); g.Ellipse(x + dx + 3 + sway, y + 4 - hgt * 0.7, 3.5, 1.8, 0.6, 0, U.TAU); g.Fill(); }
        if (k > 0.66) { g.FillStyle = s.Ripe ? col : "#c8e8a0"; g.BeginPath(); g.Arc(x + dx + sway * 1.5, y + 3 - hgt, s.Ripe ? 3.5 : 2.2, 0, U.TAU); g.Fill(); }
      }
      if (s.Ripe) {
        Tiles.Glow(g, x, y - 12, 26 + Math.Sin(t * 4) * 3, "255,230,140", 0.5);
        if (U.Random() < 0.1) { double px = x + (U.Random() - 0.5) * 24; Fx.Add(new FxPart { Kind = "p", X = px, Y = y - 16, Vx = 0, Vy = -20, Color = "#fff3b0", Life = 0.8, T = 0, Size = 1.6, Glow = true }); }
      }
      if (s.Watered && !s.Ripe) { g.FillStyle = "rgba(90,170,255,0.35)"; g.FillRect(x - 16, y + 6, 32, 3); }
    }
    g.Restore();
    PlotLabel(g, s, x, y);
  }
  void PlotLabel(Ctx g, PlotStateData s, double x, double y) {
    double left = U.Or(s.Left, 0), mm = Math.Floor(left / 60000), ss = Math.Floor((left % 60000) / 1000);
    string txt = s.Empty ? T("Пусто") : s.Ripe ? T("Созрело!") : (mm >= 60 ? Js.Str(Math.Floor(mm / 60)) + ":" + Js.Str(mm % 60).PadLeft(2, '0') : Js.Str(mm) + ":" + Js.Str(ss).PadLeft(2, '0'));
    Label(g, txt, x, y - 26, s.Ripe ? "#ffd23f" : s.Empty ? "#9aa4b2" : "#bfe8a0");
  }

  // Пол комнаты как полупрозрачная заливка (кэш-холст на сетке маски); в JS кэш лежит в самой комнате (r['_cv' + rgb]).
  static readonly ConditionalWeakTable<Room, Dictionary<string, Canvas>> roomCanvases = new ConditionalWeakTable<Room, Dictionary<string, Canvas>>();
  public Canvas RoomCanvas(NavGrid nav, Room r, int[] rgb) {
    string key = "_cv" + rgb[0] + "," + rgb[1] + "," + rgb[2];
    Dictionary<string, Canvas> cache = roomCanvases.GetOrCreateValue(r);
    Canvas c;
    if (cache.TryGetValue(key, out c)) return c;
    c = GfxHost.CreateCanvas(); c.Width = nav.W; c.Height = nav.H;
    Ctx g = c.GetContext(); ImageData img = g.CreateImageData(nav.W, nav.H);
    foreach (int i in r.Reg.Cells) { img.Data[i * 4] = (byte)rgb[0]; img.Data[i * 4 + 1] = (byte)rgb[1]; img.Data[i * 4 + 2] = (byte)rgb[2]; img.Data[i * 4 + 3] = 255; }
    g.PutImageData(img, 0, 0);
    cache[key] = c;
    return c;
  }
  // Двери комнаты: ворота-решётка на проёме — цельная створка вдоль двери со столбами по краям (коллизия — по клеткам двери).
  public void DrawDoors(Ctx g, NavGrid nav, Room r, double t, bool boss, bool @sealed = false) {
    double cs = nav.Cell; string glow = boss ? "#ff5a5a" : "#7fdcff";
    foreach (NavDoor d in r.Reg.Doors) {
      double x0 = double.PositiveInfinity, x1 = double.NegativeInfinity, y0 = double.PositiveInfinity, y1 = double.NegativeInfinity;
      foreach (int i in d.Cells) {
        double x = (i % nav.W) * cs, y = (i / nav.W) * cs;
        x0 = Math.Min(x0, x); x1 = Math.Max(x1, x + cs); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y + cs);
      }
      bool horiz = (x1 - x0) >= (y1 - y0);
      g.Save();
      if (horiz) {
        // проём «поперёк экрана»: решётка стоит, высота 34 px
        double yb = (y0 + y1) / 2 + cs / 2, H = 34;
        g.FillStyle = "rgba(0,0,0,0.35)"; g.FillRect(x0 - 4, yb - 2, x1 - x0 + 8, 6);
        g.FillStyle = "rgba(40,44,54,0.92)"; g.FillRect(x0, yb - H, x1 - x0, H);
        g.FillStyle = "#9aa2b5";
        for (double x = x0 + 3; x < x1 - 1; x += 7) g.FillRect(x, yb - H, 2.5, H);         // прутья
        g.FillRect(x0, yb - H, x1 - x0, 3); g.FillRect(x0, yb - H * 0.45, x1 - x0, 2);   // перекладины
        g.FillStyle = "#c9a441";
        for (double x = x0 + 3; x < x1 - 1; x += 7) g.FillRect(x - 0.5, yb - H - 3, 3.5, 3); // наконечники
        g.FillStyle = "#5b6070"; g.FillRect(x0 - 6, yb - H - 6, 7, H + 8); g.FillRect(x1 - 1, yb - H - 6, 7, H + 8); // столбы
        g.GlobalAlpha = 0.45 + Math.Sin(t * 5) * 0.2; g.ShadowColor = glow; g.ShadowBlur = 14;
        g.StrokeStyle = glow; g.LineWidth = 2; g.StrokeRect(x0, yb - H, x1 - x0, H);
      } else {
        // проём «вдоль экрана»: решётка видна сбоку — узкая стенка с прутьями
        double xm = (x0 + x1) / 2, Wd = 12, H = 30;
        g.FillStyle = "rgba(0,0,0,0.35)"; g.FillRect(xm - Wd / 2 - 2, y0, Wd + 4, y1 - y0 + 4);
        g.FillStyle = "rgba(40,44,54,0.92)"; g.FillRect(xm - Wd / 2, y0 - H + cs, Wd, y1 - y0 + H - cs);
        g.FillStyle = "#9aa2b5";
        for (double y = y0 - H + cs + 3; y < y1; y += 6) g.FillRect(xm - Wd / 2, y, Wd, 2);  // перекладины
        g.FillRect(xm - 1.5, y0 - H + cs, 3, y1 - y0 + H - cs);
        g.FillStyle = "#5b6070"; g.FillRect(xm - Wd / 2 - 2, y0 - H + cs - 8, Wd + 4, 8); g.FillRect(xm - Wd / 2 - 2, y1 - 2, Wd + 4, 6); // столбы
        g.GlobalAlpha = 0.45 + Math.Sin(t * 5) * 0.2; g.ShadowColor = glow; g.ShadowBlur = 14;
        g.StrokeStyle = glow; g.LineWidth = 2; g.StrokeRect(xm - Wd / 2, y0 - H + cs, Wd, y1 - y0 + H - cs);
      }
      g.Restore();
      if (@sealed) DrawSeal(g, (x0 + x1) / 2, horiz ? (y0 + y1) / 2 - 14 : (y0 + y1) / 2 - 8, t);
    }
  }
  // Печать арены босса: висячий замок с красной руной.
  public void DrawSeal(Ctx g, double x, double y, double t) {
    g.Save(); g.Translate(x, y + Math.Sin(t * 3) * 1.5);
    g.GlobalCompositeOperation = "lighter";
    Gradient grd = g.CreateRadialGradient(0, 0, 2, 0, 0, 26);
    grd.AddColorStop(0, "rgba(255,60,60," + Js.Str(0.5 + Math.Sin(t * 4) * 0.15) + ")"); grd.AddColorStop(1, "rgba(255,60,60,0)");
    g.FillStyle = grd; g.BeginPath(); g.Arc(0, 0, 26, 0, U.TAU); g.Fill();
    g.GlobalCompositeOperation = "source-over";
    g.StrokeStyle = "#c9c9d6"; g.LineWidth = 3; g.BeginPath(); g.Arc(0, -6, 6, Math.PI, 0); g.Stroke();
    g.FillStyle = "#c9a441"; g.FillRect(-9, -6, 18, 14); g.FillStyle = "#8a6a1a"; g.FillRect(-9, 6, 18, 2);
    g.FillStyle = "#ff3b3b"; g.FillRect(-2, -3, 4, 4); g.FillRect(-1, 1, 2, 4);
    g.Restore();
  }
  // Комнаты: активная — подсветка всего пола и закрытые двери.
  public void DrawRooms(Ctx g, World w) {
    if (w.Dungeon == null) return;
    double t = Time; NavGrid nav = w.Nav;
    foreach (Room r in w.Dungeon.All) {
      if (r.Cleared && !r.Active) continue;
      g.Save();
      g.ImageSmoothingEnabled = false;
      if (r.Active) {
        g.GlobalAlpha = 0.1 + Math.Sin(t * 3) * 0.03;
        g.DrawImage(RoomCanvas(nav, r, r.Boss ? new[] { 255, 80, 80 } : new[] { 120, 220, 255 }), 0, 0, nav.W * nav.Cell, nav.H * nav.Cell);
        g.GlobalAlpha = 1;
        DrawDoors(g, nav, r, t, r.Boss);
      }
      g.Restore();
    }
    // арена запечатана, пока не зачищены комнаты
    Dungeon dg = w.Dungeon;
    if (dg.Seal != null && dg.Sealed() && !dg.BossRoom.Active) DrawDoors(g, nav, dg.BossRoom, t, true, true);
  }

  public void DrawHazards(Ctx g, World w) {
    foreach (Hazard h in w.Hazards) {
      Shape s = h.Shape;
      bool pending = h.T > 0;
      // сигналы атак врагов и боссов не показываются: видно только сам удар и следы на земле
      if (pending && h.Owner == "enemy") continue;
      double prog = pending && U.Truthy(h.T0) ? 1 - h.T / h.T0 : 1;
      int[] col = h.Color == "purple" ? new[] { 170, 90, 255 } : h.Color == "pink" ? new[] { 255, 140, 210 } : h.Color == "green" ? new[] { 120, 220, 70 } : h.Color == "fire" ? new[] { 255, 130, 40 } : h.Color == "blue" ? new[] { 80, 170, 255 } : new[] { 255, 60, 60 };
      Func<double, string> rgba = (a) => "rgba(" + col[0] + "," + col[1] + "," + col[2] + "," + Js.Str(a) + ")";
      g.Save();
      if (h.Vortex && !pending) {   // воронка: круг и три закрученных рукава
        g.FillStyle = rgba(0.22); g.BeginPath(); g.Arc(s.X, s.Y, s.R, 0, U.TAU); g.Fill();
        g.StrokeStyle = rgba(0.8); g.LineWidth = 2.5; g.LineCap = "round";
        for (int k = 0; k < 3; k++) {
          g.BeginPath();
          for (int i = 0; i <= 18; i++) { double f = i / 18.0, an = -Time * 4 + k * U.TAU / 3 + f * 3.2, rr = s.R * (1 - f * 0.9); double px = s.X + Math.Cos(an) * rr, py = s.Y + Math.Sin(an) * rr * 0.6; if (i != 0) g.LineTo(px, py); else g.MoveTo(px, py); }
          g.Stroke();
        }
        g.Restore(); continue;
      }
      if (h.Beam && !pending) {
        g.Translate(s.X, s.Y); g.Rotate(s.A);
        g.FillStyle = rgba(0.25); g.FillRect(0, -s.W / 2 - 4, s.Len, s.W + 8);
        Gradient grd = g.CreateLinearGradient(0, -s.W / 2, 0, s.W / 2);
        grd.AddColorStop(0, "rgba(255,255,255,0)"); grd.AddColorStop(0.5, "rgba(255,240,255,0.95)"); grd.AddColorStop(1, "rgba(255,255,255,0)");
        g.FillStyle = grd; g.FillRect(0, -s.W / 2, s.Len, s.W);
        g.Restore(); continue;
      }
      if (h.Wave && !pending) {
        g.StrokeStyle = rgba(0.85); g.LineWidth = s.R2 - s.R1; g.ShadowColor = rgba(1); g.ShadowBlur = 10;
        g.BeginPath(); g.Arc(s.X, s.Y, (s.R1 + s.R2) / 2, 0, U.TAU); g.Stroke();
        g.Restore(); continue;
      }
      if (!pending && !h.Persist) {
        // вспышка в момент удара (форма зоны), 0.15 с
        if (h.Owner == "enemy" && U.Truthy(h.Dmg) && h.Active > 0) {
          double k = Math.Max(0, h.Active / 0.15);
          g.GlobalAlpha = Math.Min(1, k) * 0.55; g.FillStyle = "#fff1e0";
          PathShape(g, s, 1); g.Fill();
        }
        g.Restore(); continue;
      }
      double fillA = h.Persist && !pending ? 0.28 + Math.Sin(Time * 8) * 0.06 : 0.12;
      g.FillStyle = rgba(fillA); g.StrokeStyle = rgba(0.85); g.LineWidth = 1.5;
      PathShape(g, s, 1); g.Fill(); g.Stroke();
      if (pending) { g.FillStyle = rgba(0.3); PathShape(g, s, prog); g.Fill(); }
      g.Restore();
    }
  }
  // Контур фигуры; k<1 — «заполнение» сигнала (растущая внутренняя часть).
  public void PathShape(Ctx g, Shape s, double k) {
    g.BeginPath();
    switch (s.Kind) {
      case ShapeKind.Circle: g.Arc(s.X, s.Y, Math.Max(0.1, s.R * k), 0, U.TAU); break;
      case ShapeKind.Ring: {
        double r2 = s.R1 + (s.R2 - s.R1) * k;
        if (U.Truthy(s.GapW)) { g.Arc(s.X, s.Y, r2, s.GapA + s.GapW / 2, s.GapA - s.GapW / 2 + U.TAU); g.Arc(s.X, s.Y, s.R1, s.GapA - s.GapW / 2 + U.TAU, s.GapA + s.GapW / 2, true); }
        else { g.Arc(s.X, s.Y, r2, 0, U.TAU); g.Arc(s.X, s.Y, s.R1, 0, U.TAU, true); }
        break;
      }
      case ShapeKind.Cone: case ShapeKind.Arc:
        g.MoveTo(s.X, s.Y); g.Arc(s.X, s.Y, s.R * k, s.A - s.W / 2, s.A + s.W / 2); g.ClosePath(); break;
      case ShapeKind.Line: {
        double ca = Math.Cos(s.A), sa = Math.Sin(s.A), hw = s.W / 2, L = s.Len * k;
        g.MoveTo(s.X - sa * hw, s.Y + ca * hw); g.LineTo(s.X + ca * L - sa * hw, s.Y + sa * L + ca * hw);
        g.LineTo(s.X + ca * L + sa * hw, s.Y + sa * L - ca * hw); g.LineTo(s.X + sa * hw, s.Y - ca * hw); g.ClosePath();
        break;
      }
    }
  }

  static string ItemColor(ItemDef def) {
    var m = def as MaterialDef; if (m != null) return m.Color;
    var sd = def as SeedDef; if (sd != null) return sd.Color;
    return null;
  }
  public void DrawLoot(Ctx g, World w) {
    foreach (Loot l in w.LootList) {
      double x = l.X, y = l.Y, hop = 0;
      if (l.T < l.Pop) { double k = l.T / l.Pop; x = U.Lerp(l.X0, l.Tx, k); y = U.Lerp(l.Y0, l.Ty, k); hop = Math.Sin(k * Math.PI) * 16; }
      else hop = Math.Sin(Time * 4 + l.Age) * 1.5 + 2;
      g.FillStyle = "rgba(0,0,0,0.3)";
      g.BeginPath(); g.Ellipse(x, y + 1, 4, 2, 0, 0, U.TAU); g.Fill();
      if (l.Kind == "orb_e" || l.Kind == "orb_h") {   // сферы энергии и здоровья: светятся и пульсируют
        bool e = l.Kind == "orb_e"; double yy = y - hop - 5, q = 1 + Math.Sin(Time * 8 + l.Age * 3) * 0.12;
        Tiles.Glow(g, x, yy, 12, e ? "90,200,255" : "255,90,110", 0.55);
        g.FillStyle = e ? "#5ac8ff" : "#ff5a6e"; g.BeginPath(); g.Arc(x, yy, (e ? 3.2 : 3.8) * q, 0, U.TAU); g.Fill();
        g.FillStyle = "#ffffff"; g.FillRect(x - 1.4, yy - 1.8, 1.6, 1.6);
        if (!e) { g.FillStyle = "#ffffff"; g.FillRect(x - 0.6, yy - 2, 1.2, 4); g.FillRect(x - 2, yy - 0.6, 4, 1.2); }
      } else if (l.Kind == "fest") {   // жетон праздника: фонарик, снежинка, цветок или солнышко
        SeasonInfo S = World.Season; string fx = S != null ? S.Def.Fx : "leaves"; double yy = y - hop - 6;
        Tiles.Glow(g, x, yy, 13, S != null ? HexRgb(S.Def.Color) : "255,177,59", 0.55);
        if (fx == "leaves") { g.FillStyle = "#e04a2a"; g.FillRect(x - 3, yy - 4, 6, 7); g.FillStyle = "#ffd07a"; g.FillRect(x - 1, yy - 2, 2, 3); g.FillStyle = "#3a2414"; g.FillRect(x - 2, yy - 5, 4, 1); g.FillRect(x - 2, yy + 3, 4, 1); }
        else if (fx == "snow") { g.StrokeStyle = "#ffffff"; g.LineWidth = 1.3; g.BeginPath(); for (int k = 0; k < 3; k++) { double a = k * Math.PI / 3 + Time; g.MoveTo(x - Math.Cos(a) * 4.5, yy - Math.Sin(a) * 4.5); g.LineTo(x + Math.Cos(a) * 4.5, yy + Math.Sin(a) * 4.5); } g.Stroke(); }
        else if (fx == "petals") { g.FillStyle = "#ff9ccb"; for (int k = 0; k < 5; k++) { double a = k * U.TAU / 5 + Time * 0.8; g.BeginPath(); g.Arc(x + Math.Cos(a) * 2.6, yy + Math.Sin(a) * 2.6, 2, 0, U.TAU); g.Fill(); } g.FillStyle = "#ffe07a"; g.FillRect(x - 1, yy - 1, 2, 2); }
        else { g.FillStyle = "#ffd23f"; g.BeginPath(); g.Arc(x, yy, 3, 0, U.TAU); g.Fill(); g.StrokeStyle = "#ffb13b"; g.LineWidth = 1; g.BeginPath(); for (int k = 0; k < 4; k++) { double a = k * Math.PI / 4 + Time; g.MoveTo(x + Math.Cos(a) * 4, yy + Math.Sin(a) * 4); g.LineTo(x + Math.Cos(a) * 6, yy + Math.Sin(a) * 6); g.MoveTo(x - Math.Cos(a) * 4, yy - Math.Sin(a) * 4); g.LineTo(x - Math.Cos(a) * 6, yy - Math.Sin(a) * 6); } g.Stroke(); }
      } else if (l.Kind == "coin") {
        if (Tiles.DrawObj(g, "coin", x, y - hop + 2) == 0) {
          g.FillStyle = "#ffd23f"; g.StrokeStyle = "#a8740d"; g.LineWidth = 1;
          g.BeginPath(); g.Arc(x, y - hop - 3, 3.2, 0, U.TAU); g.Fill(); g.Stroke();
        }
      } else {
        string kind = ProfileService.ItemKind(l.Id);
        ItemDef def = ProfileService.ItemDefOf(l.Id);
        string col = kind == "weapon" || kind == "armor" ? World.D.Rarity[def.Rarity].Color : (def != null ? ItemColor(def) : null) ?? "#ff7aa8";
        g.Save();
        Tiles.Glow(g, x, y - hop - 8, kind == "weapon" ? 20 : 12, col == "#c9d1d9" ? "220,225,235" : HexRgb(col), 0.45);
        IImage ic = UiIcons.IconFor(l.Id);
        double sz = kind == "weapon" ? 24 : kind == "pickup" ? 18 : 14;   // оружие на полу — крупно: его берут кнопкой атаки
        if (ic != null) { g.ImageSmoothingEnabled = true; g.DrawImage(ic, x - sz / 2, y - hop - sz, sz, sz); }
        else { g.FillStyle = col; g.BeginPath(); g.Arc(x, y - hop - 4, 4, 0, U.TAU); g.Fill(); }
        if (kind == "weapon") { g.StrokeStyle = col; g.GlobalAlpha = 0.5 + Math.Sin(Time * 5) * 0.3; g.BeginPath(); g.MoveTo(x, y - hop - 30); g.LineTo(x, y - hop - 16); g.Stroke(); }
        g.Restore();
      }
    }
  }
}

}
