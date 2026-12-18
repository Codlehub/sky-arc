// Снаряды, частицы и вспышки, числа урона, стрелка к цели, туман, атмосфера этажа, ручной прицел, значок цели у края экрана
// (часть порта src/render/renderer.js).
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using static SkyArc.Core.I18n;

namespace SkyArc.Render {

public sealed partial class Renderer {
  public void DrawProjectiles(Ctx g, World w) {
    g.Save();
    foreach (Projectile p in w.Projectiles) {
      double a = Math.Atan2(p.Vy, p.Vx);
      WeaponFX.Trail(g, p);
      if (p.Owner == "player" && p.ProjKind != "shard") WeaponFX.ProjEmit(this, p);   // у осколков сферы — только след
      if (!string.IsNullOrEmpty(p.Icon) && WeaponFX.Thrown(g, p, Time)) continue;
      g.Save(); g.Translate(p.X, p.Y);
      g.FillStyle = "rgba(0,0,0,0.2)"; g.BeginPath(); g.Ellipse(0, 14, p.R, p.R * 0.4, 0, 0, U.TAU); g.Fill();
      // ореол — полупрозрачный круг вместо shadowBlur (снарядов на экране десятки)
      g.GlobalAlpha = 0.28; g.FillStyle = p.Color; g.BeginPath(); g.Arc(0, 0, p.R * 1.9, 0, U.TAU); g.Fill(); g.GlobalAlpha = 1;
      string k = p.ProjKind;
      if (k == "bow" || k == "arrow2") {
        g.Rotate(a); g.StrokeStyle = "#e8d8b0"; g.LineWidth = 1.6; g.BeginPath(); g.MoveTo(-8, 0); g.LineTo(6, 0); g.Stroke();
        g.FillStyle = p.Color; g.BeginPath(); g.MoveTo(8, 0); g.LineTo(3, -2.5); g.LineTo(3, 2.5); g.Fill();
      } else if (k == "petal") {
        g.Rotate(a + Time * 6); g.FillStyle = p.Color; g.BeginPath(); g.Ellipse(0, 0, p.R, p.R * 0.55, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "rgba(255,255,255,0.7)"; g.BeginPath(); g.Ellipse(0, 0, p.R * 0.4, p.R * 0.2, 0, 0, U.TAU); g.Fill();
      } else if (k == "crescent") {
        g.Rotate(a); g.StrokeStyle = p.Color; g.LineWidth = 5; g.BeginPath(); g.Arc(-6, 0, p.R, -1.2, 1.2); g.Stroke();
        g.StrokeStyle = "#fff"; g.LineWidth = 2; g.Stroke();
      } else if (k == "rock") {
        g.Rotate(Time * 5); g.FillStyle = "#7a6048"; g.BeginPath(); g.MoveTo(-p.R, -2); g.LineTo(-3, -p.R); g.LineTo(p.R - 2, -4); g.LineTo(p.R, 4); g.LineTo(0, p.R); g.LineTo(-p.R + 2, 5); g.ClosePath(); g.Fill();
        g.FillStyle = "#a88b6a"; g.FillRect(-3, -4, 4, 3);
      } else if (k == "wisp") {
        double q = 1 + Math.Sin(Time * 14) * 0.15;
        g.FillStyle = p.Color; g.GlobalAlpha = 0.45; g.BeginPath(); g.Arc(-Math.Cos(a) * 5, -Math.Sin(a) * 5, p.R * 0.8, 0, U.TAU); g.Fill();
        g.GlobalAlpha = 1; g.BeginPath(); g.Arc(0, 0, p.R * q, 0, U.TAU); g.Fill();
        g.FillStyle = "#fff"; g.BeginPath(); g.Arc(0, 0, p.R * 0.4, 0, U.TAU); g.Fill();
      } else if (k == "mbolt") {
        // заряд посоха: хвост, ядро и две искры по кругу
        g.FillStyle = p.Color; g.GlobalAlpha = 0.5;
        g.BeginPath(); g.Ellipse(-Math.Cos(a) * 6, -Math.Sin(a) * 6, p.R * 1.2, p.R * 0.7, a, 0, U.TAU); g.Fill();
        g.GlobalAlpha = 1; g.BeginPath(); g.Arc(0, 0, p.R, 0, U.TAU); g.Fill();
        g.FillStyle = "#fff"; g.BeginPath(); g.Arc(0, 0, p.R * 0.5, 0, U.TAU); g.Fill();
        double s = Time * 14 + U.Or(p.Born, 0) * 7;
        for (int i = 0; i < 2; i++) { double q = s + i * Math.PI; g.FillRect(Math.Cos(q) * p.R * 1.6 - 1, Math.Sin(q) * p.R - 1, 2, 2); }
      } else if (k == "sorb") {
        // стихийная сфера: пульсирующее ядро и вращающееся кольцо с тремя огоньками
        double q = 1 + Math.Sin(Time * 16) * 0.12;
        g.FillStyle = p.Color; g.BeginPath(); g.Arc(0, 0, p.R * q, 0, U.TAU); g.Fill();
        g.FillStyle = "rgba(255,255,255,0.85)"; g.BeginPath(); g.Arc(-p.R * 0.25, -p.R * 0.25, p.R * 0.45, 0, U.TAU); g.Fill();
        g.Rotate(Time * 5); g.StrokeStyle = p.Color; g.LineWidth = 1.5;
        g.BeginPath(); g.Ellipse(0, 0, p.R * 1.7, p.R * 0.8, 0, 0, U.TAU); g.Stroke();
        g.FillStyle = "#fff";
        for (int i = 0; i < 3; i++) { double b = i * U.TAU / 3; g.FillRect(Math.Cos(b) * p.R * 1.7 - 1.2, Math.Sin(b) * p.R * 0.8 - 1.2, 2.4, 2.4); }
      } else if (k == "shard") {
        g.Rotate(a); g.FillStyle = p.Color;
        g.BeginPath(); g.MoveTo(6, 0); g.LineTo(0, -2.2); g.LineTo(-5, 0); g.LineTo(0, 2.2); g.ClosePath(); g.Fill();
        g.FillStyle = "#fff"; g.FillRect(-1, -0.6, 4, 1.2);
      } else if (k == "sword" || k == "dagger" || k == "spear" || k == "mace" || k == "hammer") {
        g.Rotate(a); g.FillStyle = p.Color; g.BeginPath(); g.Ellipse(0, 0, 9, 3, 0, 0, U.TAU); g.Fill();
      } else {
        g.FillStyle = p.Color; g.BeginPath(); g.Arc(0, 0, p.R, 0, U.TAU); g.Fill();
        g.FillStyle = "rgba(255,255,255,0.8)"; g.BeginPath(); g.Arc(0, 0, p.R * 0.45, 0, U.TAU); g.Fill();
      }
      g.Restore();
    }
    g.Restore();
  }

  public void DrawFx(Ctx g, double dt) {
    WeaponFX.SetEmitScale(FxLow || (World != null && U.Truthy(SettingNum(World.Profile, "saver"))) ? 0.5 : 1);
    // for…of по массиву видит частицы, добавленные во время обхода (эффекты WeaponFX порождают новые)
    List<FxPart> list = Fx;
    for (int i = 0; i < list.Count; i++) {
      FxPart f = list[i];
      f.T += dt;
      if (f.Kind == "ep") { WeaponFX.DrawEP(g, f, dt); continue; }   // стихийные частицы — без save/restore
      double k = f.T / f.Life;
      g.Save();
      if (WeaponFX.Draw(this, g, f, dt)) { g.Restore(); continue; }
      switch (f.Kind) {
        case "p":   // в JS сюда не доходит: частицы 'p' рисует WeaponFX.draw
          f.X += f.Vx * dt; f.Y += f.Vy * dt; f.Vx *= 0.92; f.Vy = f.Vy * 0.92 + 30 * dt;
          g.GlobalAlpha = 1 - k; g.FillStyle = f.Color; g.FillRect(f.X - f.Size / 2, f.Y - f.Size / 2, f.Size, f.Size);
          break;
        case "frag": {   // кусок разбитого врага
          if (f.Y < f.Floor) {
            f.Vy += 520 * dt; f.X += f.Vx * dt; f.Y += f.Vy * dt; f.Rot += f.Vr * dt;
            if (f.Y >= f.Floor) { f.Y = f.Floor; f.Vx *= 0.3; f.Vy = 0; }
          } else { f.X += f.Vx * dt; f.Vx *= 0.85; }
          g.GlobalAlpha = Math.Min(1, (1 - k) * 2.5);
          g.Translate(f.X, f.Y); g.Rotate(f.Rot);
          g.ImageSmoothingEnabled = true;
          g.DrawImage(f.Img, f.Sx, f.Sy, f.Sw, f.Sh, -f.W / 2, -f.H / 2, f.W, f.H);
          break;
        }
        case "slash": {
          g.GlobalAlpha = 1 - k; g.StrokeStyle = f.Color; g.LineWidth = f.Big ? 5 : 3.5; g.ShadowColor = f.Color; g.ShadowBlur = 10;
          double sweep = f.W * (0.4 + k * 0.6);
          g.BeginPath(); g.Arc(f.X, f.Y, f.R * (0.75 + k * 0.25), f.A - sweep / 2, f.A + sweep / 2); g.Stroke();
          g.StrokeStyle = "#fff"; g.LineWidth = 1.2; g.Stroke();
          break;
        }
        case "thrust":
          g.GlobalAlpha = 1 - k; g.Translate(f.X, f.Y); g.Rotate(f.A);
          g.FillStyle = "rgba(255,200,180,0.8)"; g.FillRect(0, -2, f.Len * Math.Min(1, k * 3), 4);
          break;
        case "nova":
          g.GlobalAlpha = (1 - k) * 0.9; g.StrokeStyle = f.Color; g.LineWidth = 3; g.ShadowColor = f.Color; g.ShadowBlur = 12;
          g.BeginPath(); g.Ellipse(f.X, f.Y, f.R * (0.3 + k * 0.7), f.R * (0.3 + k * 0.7) * 0.7, 0, 0, U.TAU); g.Stroke();
          break;
        case "portal": {
          g.Translate(f.X, f.Y); g.Scale(1, 0.45);
          g.GlobalAlpha = Math.Sin(k * Math.PI);
          string sc = f.Big ? "#ff6a6a" : "#b47dff";
          g.StrokeStyle = sc; g.LineWidth = 2.5; g.ShadowColor = sc; g.ShadowBlur = 10;   // shadowColor = strokeStyle
          double R = f.Big ? 40 : 18;
          g.BeginPath(); g.Arc(0, 0, R, Time * 6, Time * 6 + 4.6); g.Stroke();
          g.BeginPath(); g.Arc(0, 0, R * 0.6, -Time * 8, -Time * 8 + 4); g.Stroke();
          break;
        }
        case "bolt": {
          g.GlobalAlpha = 1 - k; g.StrokeStyle = "#fff59a"; g.LineWidth = 2; g.ShadowColor = "#ffe14a"; g.ShadowBlur = 10;
          g.BeginPath(); g.MoveTo(f.X1, f.Y1);
          for (int j = 1; j < 6; j++) { double tt = j / 6.0; double bx = U.Lerp(f.X1, f.X2, tt) + (U.Random() - 0.5) * 10; double by = U.Lerp(f.Y1, f.Y2, tt) + (U.Random() - 0.5) * 10; g.LineTo(bx, by); }
          g.LineTo(f.X2, f.Y2); g.Stroke();
          break;
        }
        case "trail":
          g.GlobalAlpha = (1 - k) * 0.6; g.Translate(f.X, f.Y - 14); g.Rotate(f.A);
          g.FillStyle = f.Color; g.FillRect(0, -6, f.Len, 12);
          break;
        case "charge":
          g.GlobalAlpha = 0.8; g.StrokeStyle = f.Color; g.LineWidth = 2; g.ShadowColor = f.Color; g.ShadowBlur = 8;
          g.BeginPath(); g.Arc(f.X, f.Y, 14 * (1 - k) + 3, 0, U.TAU); g.Stroke();
          break;
        case "lob": {
          // снаряд по дуге (миномёт врага): место падения не подсвечивается
          double x = U.Lerp(f.X1, f.X2, k), y = U.Lerp(f.Y1, f.Y2, k) - Math.Sin(k * Math.PI) * 70;
          g.FillStyle = "rgba(0,0,0,0.25)"; g.BeginPath(); g.Ellipse(U.Lerp(f.X1, f.X2, k), U.Lerp(f.Y1 + 20, f.Y2, k), 5, 2, 0, 0, U.TAU); g.Fill();
          g.FillStyle = f.Color; g.BeginPath(); g.Arc(x, y, 6, 0, U.TAU); g.Fill();
          g.FillStyle = "#fff"; g.BeginPath(); g.Arc(x - 1.5, y - 1.5, 2.2, 0, U.TAU); g.Fill();
          break;
        }
      }
      g.Restore();
    }
    Fx = Fx.FindAll((f) => f.T < f.Life);
  }

  public void DrawNums(Ctx g, double dt) {
    g.Save(); g.TextAlign = "center";
    foreach (DmgNum n in Nums) {
      n.T += dt;
      double k = n.T / 0.9;
      double y = n.Y - k * 22;
      g.GlobalAlpha = k < 0.7 ? 1 : 1 - (k - 0.7) / 0.3;
      double size = FontPx(n.Crit ? 22 : n.Small ? 13 : n.VText != null ? 15 : 17);
      g.Font = "800 " + Js.Fixed(size, 2) + "px \"Segoe UI\", sans-serif";
      g.LineWidth = size * 0.28; g.LineJoin = "round"; g.StrokeStyle = "rgba(0,0,0,0.85)";
      // урон по герою после брони бывает дробным — на экране целое число (Math.round в JS)
      string v = n.VText ?? Js.Str(Math.Floor(n.V + 0.5));
      g.StrokeText(v, n.X, y); g.FillStyle = n.Color; g.FillText(v, n.X, y);
      if (!string.IsNullOrEmpty(n.Tag)) { double ts = FontPx(12); g.Font = "700 " + Js.Fixed(ts, 2) + "px sans-serif"; g.LineWidth = ts * 0.28; g.StrokeText(n.Tag, n.X, y - size); g.FillText(n.Tag, n.X, y - size); }
    }
    g.Restore();
    Nums.RemoveAll((n) => n.T >= 0.9);   // без нового списка каждый кадр
  }

  // Стрелка-подсказка к следующей комнате (по полю потока — указывает реальный путь по дороге). В JS render её не вызывает.
  public void DrawGuide(Ctx g, World w) {
    if (w.Dungeon == null) return;
    double dx, dy;
    if (!w.Dungeon.ObjectiveDir(out dx, out dy)) return;
    Hero p = w.Player; double a = Math.Atan2(dy, dx);
    double R = 26 + Math.Sin(Time * 5) * 2;
    g.Save(); g.Translate(p.X + Math.Cos(a) * R, p.Y - 6 + Math.Sin(a) * R * 0.75); g.Rotate(a);
    string col = w.Dungeon.Finished ? "#9fe3ff" : w.Dungeon.Rooms.TrueForAll((r) => r.Cleared) ? "#ff6a6a" : "#ffe27a";
    g.GlobalAlpha = 0.85; g.FillStyle = col;
    g.ShadowColor = col; g.ShadowBlur = 6;
    g.BeginPath(); g.MoveTo(7, 0); g.LineTo(-4, -5); g.LineTo(-2, 0); g.LineTo(-4, 5); g.ClosePath(); g.Fill();
    g.Restore();
  }

  // Туманная низина: медленные полосы тумана поверх сцены.
  public void DrawFog(Ctx g) {
    double W = Vw, H = Vh, t = Time;
    g.Save();
    for (int i = 0; i < 4; i++) {
      double y = H * (0.2 + i * 0.22) + Math.Sin(t * 0.3 + i) * 20, x = ((t * (12 + i * 5) + i * 300) % (W + 600)) - 300;
      Gradient grd = g.CreateRadialGradient(x, y, 10, x, y, 260);
      grd.AddColorStop(0, "rgba(200,215,235,0.22)"); grd.AddColorStop(1, "rgba(200,215,235,0)");
      g.FillStyle = grd; g.FillRect(x - 300, y - 260, 600, 520);
    }
    g.Restore();
  }

  // Атмосфера этажей: лепестки, светлячки, дождь, пепел, звёзды.
  sealed class AtmoCfg { public int N; public string Color, Shape; public double Vy, Vx, Size; }
  static readonly Dictionary<string, AtmoCfg> ATMO = new Dictionary<string, AtmoCfg> {
    { "hub", new AtmoCfg { N = 18, Color = "#ffd1ec", Vy = 18, Vx = 10, Size = 3, Shape = "petal" } },
    { "petals", new AtmoCfg { N = 30, Color = "#ffb7da", Vy = 24, Vx = 14, Size = 3.5, Shape = "petal" } },
    { "fireflies", new AtmoCfg { N = 26, Color = "#d9f7ff", Vy = -4, Vx = 0, Size = 2.2, Shape = "glow" } },
    { "rain", new AtmoCfg { N = 90, Color = "rgba(170,210,255,0.55)", Vy = 520, Vx = -80, Size = 1, Shape = "rain" } },
    { "embers", new AtmoCfg { N = 40, Color = "#ff8a3b", Vy = -30, Vx = 6, Size = 2.2, Shape = "glow" } },
    { "stars", new AtmoCfg { N = 34, Color = "#fff3b0", Vy = 6, Vx = 0, Size = 2, Shape = "star" } },
    { "motes", new AtmoCfg { N = 22, Color = "#ffd9a0", Vy = -7, Vx = 3, Size = 1.6, Shape = "glow" } },
  };
  public void DrawAtmosphere(Ctx g, double dt) {
    string kind = FxKind; double W = Vw, H = Vh;
    AtmoCfg cfg;
    if (kind == null || !ATMO.TryGetValue(kind, out cfg)) return;
    while (Atmo.Count < cfg.N) { double ax = U.Random() * W, ay = U.Random() * H, aph = U.Random() * 10, asz = 0.6 + U.Random() * 0.8; Atmo.Add(new AtmoPart { X = ax, Y = ay, Ph = aph, S = asz }); }
    g.Save();
    foreach (AtmoPart a in Atmo) {
      a.Ph += dt;
      a.X += (cfg.Vx + Math.Sin(a.Ph) * 10) * dt * a.S; a.Y += cfg.Vy * dt * a.S;
      if (a.Y > H + 10) { a.Y = -10; a.X = U.Random() * W; } if (a.Y < -10) { a.Y = H + 10; a.X = U.Random() * W; }
      if (a.X > W + 10) a.X = -10; if (a.X < -10) a.X = W + 10;
      if (cfg.Shape == "rain") { g.StrokeStyle = cfg.Color; g.LineWidth = 1; g.BeginPath(); g.MoveTo(a.X, a.Y); g.LineTo(a.X + cfg.Vx * 0.03, a.Y + 14); g.Stroke(); continue; }
      g.GlobalAlpha = cfg.Shape == "glow" || cfg.Shape == "star" ? 0.4 + Math.Sin(a.Ph * 3) * 0.35 : 0.75;
      g.FillStyle = cfg.Color;
      if (cfg.Shape == "petal") { g.Save(); g.Translate(a.X, a.Y); g.Rotate(a.Ph); g.BeginPath(); g.Ellipse(0, 0, cfg.Size * a.S, cfg.Size * 0.5 * a.S, 0, 0, U.TAU); g.Fill(); g.Restore(); }
      else {
        // свечение — полупрозрачный круг побольше вместо shadowBlur (дёшево на телефоне)
        double r0 = cfg.Size * a.S, al = g.GlobalAlpha;
        g.GlobalAlpha = al * 0.18; g.BeginPath(); g.Arc(a.X, a.Y, r0 * 1.9, 0, U.TAU); g.Fill();
        g.GlobalAlpha = al; g.BeginPath(); g.Arc(a.X, a.Y, r0, 0, U.TAU); g.Fill();
      }
    }
    g.Restore();
    if (kind == "rain") { g.FillStyle = "rgba(20,40,80,0.18)"; g.FillRect(0, 0, W, H); }
    if (kind == "embers") { g.FillStyle = "rgba(80,20,0,0.12)"; g.FillRect(0, 0, W, H); }
  }

  // Ручной прицел: пунктир от героя по направлению удара и перекрестие на месте курсора.
  public void DrawAim(Ctx @out, World w) {
    Hero p = w.Player;
    if (w.Kind != "dungeon" || p.Down || !p.AimA.HasValue) return;
    double a = p.AimA.Value, x0 = p.X + Math.Cos(a) * 16, y0 = p.Y - 16 + Math.Sin(a) * 16, L = Math.Max(60, Math.Min(220, w.AttackReach(p) + 20));
    @out.Save();
    @out.SetLineDash(new double[] { 5, 5 }); @out.LineDashOffset = -Time * 30;
    @out.StrokeStyle = "rgba(255,255,255,0.45)"; @out.LineWidth = 1.2;
    @out.BeginPath(); @out.MoveTo(x0, y0); @out.LineTo(x0 + Math.Cos(a) * L, y0 + Math.Sin(a) * L); @out.Stroke();
    @out.Restore();
    MousePoint m = RenderEnv.MousePos;
    if (m == null || !w.ManualAim()) return;
    double dpr = Dpr;
    @out.Save(); @out.SetTransform(dpr, 0, 0, dpr, 0, 0); @out.Translate(U.Round(m.X), U.Round(m.Y));
    double R = 9 + (p.Swing > 0 || p.Shot > 0 ? 3 : 0);
    @out.StrokeStyle = "#000"; @out.LineWidth = 4;
    for (int pass = 0; pass <= 1; pass++) {
      if (pass != 0) { @out.StrokeStyle = p.ChargeT > 0 ? "#ffd23f" : "#ffffff"; @out.LineWidth = 2; }
      @out.BeginPath(); @out.Arc(0, 0, R, 0, U.TAU); @out.Stroke();
      @out.BeginPath(); @out.MoveTo(-R - 6, 0); @out.LineTo(-R + 3, 0); @out.MoveTo(R - 3, 0); @out.LineTo(R + 6, 0); @out.MoveTo(0, -R - 6); @out.LineTo(0, -R + 3); @out.MoveTo(0, R - 3); @out.LineTo(0, R + 6); @out.Stroke();
    }
    @out.FillStyle = "#ff5c5c"; @out.FillRect(-1.5, -1.5, 3, 3);
    @out.Restore();
  }

  // Цель задания за краем экрана: значок у края с подписью и расстоянием.
  public void DrawGoalEdge(Ctx @out, double camX, double camY) {
    QuestGoal q = QuestGoal; if (q == null) return;
    RenderCam c = Cam; double dpr = Dpr;
    double sx = (q.X - camX) * c.Zoom + Vw / 2, sy = (q.Y - camY) * c.Zoom + Vh / 2;
    double m = 56;
    if (sx > m && sx < Vw - m && sy > m && sy < Vh - m) return;
    double cx = Vw / 2, cy = Vh / 2, a = Math.Atan2(sy - cy, sx - cx);
    double ca = Math.Cos(a), sa = Math.Sin(a);
    double k = Math.Min(Math.Abs((Vw / 2 - m) / (U.Truthy(ca) ? ca : 1e-6)), Math.Abs((Vh / 2 - m) / (U.Truthy(sa) ? sa : 1e-6)));
    sx = cx + Math.Cos(a) * k; sy = cy + Math.Sin(a) * k;
    @out.Save(); @out.SetTransform(dpr, 0, 0, dpr, 0, 0);
    @out.Translate(sx, sy);
    @out.FillStyle = "rgba(20,12,6,0.85)"; @out.BeginPath(); @out.Arc(0, 0, 18, 0, U.TAU); @out.Fill();
    @out.StrokeStyle = "#ffd23f"; @out.LineWidth = 2; @out.Stroke();
    @out.Save(); @out.Rotate(a); @out.FillStyle = "#ffd23f";
    @out.BeginPath(); @out.MoveTo(13, 0); @out.LineTo(3, -7); @out.LineTo(3, 7); @out.ClosePath(); @out.Fill(); @out.Restore();
    @out.Font = "600 12px \"Montserrat\", sans-serif"; @out.TextAlign = "center"; @out.LineWidth = 3; @out.StrokeStyle = "#000";
    string txt = q.Label + " · " + Js.Str(U.Round(q.D / 32)) + T(" м");
    double ty = sy > Vh / 2 ? -26 : 34;
    @out.StrokeText(txt, 0, ty); @out.FillStyle = "#ffe7a8"; @out.FillText(txt, 0, ty);
    @out.Restore();
  }
}

}
