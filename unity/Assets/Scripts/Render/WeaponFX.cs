// Эффекты оружия: след удара для каждого вида атаки (взмах, вихрь, серия кинжалов, удар сверху, укол,
// метание, выстрел, каст, заряженные удары), искры попаданий, ударные волны, аура заряда, шлейфы снарядов.
// Частицы живут в r.fx (IFxHost.Fx); здесь — их создание и отрисовка. Порт src/render/weaponfx.js (SA.WeaponFX).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

public static partial class WeaponFX {
  static double Ease(double k) { return 1 - Math.Pow(1 - k, 3); }
  const int MAXP = 420;   // предел частиц, чтобы большие бои не тормозили
  static GameData D { get { return Assets.Data; } }

  public static string Rgba(string hex, double a) {
    if (string.IsNullOrEmpty(hex) || hex[0] != '#') return "rgba(255,255,255," + Js.Str(a) + ")";
    string h;
    if (hex.Length == 4) { h = ""; for (int i = 1; i < 4; i++) h += new string(hex[i], 2); }
    else h = hex.Length > 7 ? hex.Substring(1, 6) : hex.Substring(1);
    int n = ParseHex(h);
    return "rgba(" + ((n >> 16) & 255) + "," + ((n >> 8) & 255) + "," + (n & 255) + "," + Js.Str(a) + ")";
  }
  // parseInt(s, 16): ведущие шестнадцатеричные цифры; нет ни одной — NaN (в побитовых операциях JS — 0)
  static int ParseHex(string s) {
    long v = 0; int k = 0;
    for (; k < s.Length; k++) {
      char c = s[k]; int d = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
      if (d < 0) break;
      v = v * 16 + d;
    }
    return k == 0 ? 0 : unchecked((int)v);
  }
  // Точка «кисти» героя: от неё идут выстрелы и касты.
  static double HandX(Body s, double a) { return s.X + Math.Cos(a) * 12; }
  static double HandY(Body s, double a) { return s.Y - 18 + Math.Sin(a) * 7; }

  static void Part(IFxHost r, FxPart o) { if (r.Fx.Count < MAXP) { o.Kind = o.Kind ?? "p"; r.Fx.Add(o); } }
  static void Sparks(IFxHost r, double x, double y, double a, double spread, int n, double speed, string color, bool glow, bool line = false) {
    for (int i = 0; i < n; i++) {
      double aa = a + (U.Random() - 0.5) * spread, s = speed * (0.4 + U.Random() * 0.8);
      double life = 0.22 + U.Random() * 0.3, size = 1.2 + U.Random() * 1.6;
      Part(r, new FxPart { X = x, Y = y, Vx = Math.Cos(aa) * s, Vy = Math.Sin(aa) * s, Color = color, Life = life, Size = size, Glow = glow, Line = line, Drag = 0.86, Grav = 60 });
    }
  }

  // ---------- стихийные частицы ----------
  // У каждой стихии свой вид: огонь — языки пламени, вода — брызги, природа — листья, молния — разряды, свет — искры,
  // тьма — дым, фейская — лепестки, демоническая — адское пламя, ангельская — перья, драконья — угли, проклятие — руны,
  // токсин — пузыри. Частицы идут за кончиком оружия при взмахе, за снарядами, вспыхивают при попадании и слегка
  // струятся от оружия в руке. Общий предел частиц — MAXP (в режиме экономии батареи частиц вдвое меньше).
  static ElFx El(string[] cols, string shape, double grav, double s0, double s1, double l0, double l1, double speed, double spin = 0) {
    return new ElFx { Cols = cols, Shape = shape, Grav = grav, Size = new[] { s0, s1 }, Life = new[] { l0, l1 }, Speed = speed, Spin = spin };
  }
  public static readonly OMap<ElFx> EL = MakeEL();
  static OMap<ElFx> MakeEL() {
    var m = new OMap<ElFx>();
    m["fire"] = El(new[] { "#ffe14a", "#ffa42b", "#ff5a1a", "#b8200a" }, "flame", -110, 4.5, 9, 0.3, 0.55, 45);
    m["water"] = El(new[] { "#bfe6ff", "#5cb8ff", "#1f7ad0" }, "drop", 420, 2.4, 4, 0.35, 0.6, 120);
    m["nature"] = El(new[] { "#9be25a", "#59c13a", "#2f8a2a" }, "leaf", 45, 3.6, 5.6, 0.6, 1, 65, 7);
    m["lightning"] = El(new[] { "#fff59a", "#ffe14a", "#4ab8ff" }, "arc", 0, 7, 12, 0.1, 0.2, 30);
    m["light"] = El(new[] { "#ffe9a0", "#ffd23f", "#e8a820" }, "star", -15, 3, 5.5, 0.35, 0.7, 40);
    m["dark"] = El(new[] { "#8a5cff", "#4a2f7a", "#21163a" }, "smoke", -25, 5, 10, 0.45, 0.8, 25);
    m["fey"] = El(new[] { "#ffb0e6", "#ff8ad8", "#e05ab8" }, "petal", 35, 3, 5, 0.55, 0.9, 70, 9);
    m["demonic"] = El(new[] { "#ff6a8a", "#d1243a", "#7a0a30", "#2a0018" }, "flame", -95, 4.5, 8.5, 0.3, 0.55, 45);
    m["angelic"] = El(new[] { "#fffaf0", "#fff0c0", "#ffd76a" }, "feather", 22, 4, 6.5, 0.7, 1.1, 50, 4);
    m["dragon"] = El(new[] { "#ffd23f", "#ff9d3b", "#c8401a" }, "ember", -70, 2.4, 4.2, 0.4, 0.8, 85);
    m["curse"] = El(new[] { "#d8a0ff", "#b05cff", "#5a1a8a" }, "rune", -35, 3.6, 5.5, 0.5, 0.85, 30, 3);
    m["toxin"] = El(new[] { "#c8ff6a", "#9be22d", "#4a8a10" }, "bubble", -45, 2.6, 4.6, 0.5, 0.85, 35);
    return m;
  }
  static double emitK = 1;   // множитель числа частиц (экономия батареи — 0.5)
  public static void SetEmitScale(double k) { emitK = k; }
  static double Rnd(double a, double b) { return a + U.Random() * (b - a); }
  // n частиц стихии el в точке (x, y): разлёт в направлении a (null — во все стороны; spread — разброс угла), o.vx/vy — скорость носителя.
  public static void EmitEl(IFxHost r, string el, double x, double y, double n, double? a, double spread, EmitOpts o) {
    ElFx E = EL[el]; if (E == null) return;
    o = o ?? new EmitOpts();
    double cnt = n * emitK; cnt = Math.Floor(cnt) + (U.Random() < cnt % 1 ? 1 : 0);
    for (int i = 0; i < cnt && r.Fx.Count < MAXP; i++) {
      double aa = a == null ? U.Random() * U.TAU : a.Value + (U.Random() - 0.5) * U.Or(spread, 1), sp = E.Speed * U.Or(o.Speed, 1) * (0.4 + U.Random() * 0.8);
      double life = Rnd(E.Life[0], E.Life[1]) * U.Or(o.Life, 1), size = Rnd(E.Size[0], E.Size[1]) * U.Or(o.Size, 1);
      double px = x + (U.Random() - 0.5) * U.Or(o.Jit, 4), py = y + (U.Random() - 0.5) * U.Or(o.Jit, 4);
      double vx = Math.Cos(aa) * sp + o.Vx, vy = Math.Sin(aa) * sp + o.Vy;
      double rot = U.Random() * U.TAU, vr = (U.Random() - 0.5) * E.Spin, seed = U.Random() * 1000;
      r.Fx.Add(new FxPart { Kind = "ep", E = E, T = 0, Life = life, Size = size, X = px, Y = py, Vx = vx, Vy = vy, Rot = rot, Vr = vr, Seed = seed });
    }
  }
  // Цвет по возрасту частицы: от первого цвета палитры к последнему.
  static string ElCol(ElFx E, double k) { string[] c = E.Cols; int i = (int)Math.Min(c.Length - 1, Math.Floor(k * c.Length)); return c[i]; }
  public static void DrawEP(Ctx g, FxPart f, double dt) {
    ElFx E = f.E; double k = f.T / f.Life;
    f.Vx *= 0.94; f.Vy = f.Vy * 0.94 + E.Grav * dt;
    f.X += f.Vx * dt; f.Y += f.Vy * dt; f.Rot += f.Vr * dt;
    double a = Math.Max(0, 1 - k); string col = ElCol(E, k);
    g.GlobalCompositeOperation = E.Add ? "lighter" : "source-over";
    g.StrokeStyle = col; g.FillStyle = col;   // в JS «g.fillStyle = g.strokeStyle = col» — сначала strokeStyle
    double s = f.Size;
    switch (E.Shape) {
      case "flame": {
        // язык пламени: капля, вытянутая вверх, с яркой сердцевиной
        double S = s * (1 - k * 0.55); g.GlobalAlpha = Math.Min(1, a * 1.2);
        g.BeginPath(); g.MoveTo(f.X, f.Y - S * 1.5); g.QuadraticCurveTo(f.X + S * 0.9, f.Y, f.X, f.Y + S * 0.6); g.QuadraticCurveTo(f.X - S * 0.9, f.Y, f.X, f.Y - S * 1.5); g.Fill();
        if (k < 0.6) { g.GlobalCompositeOperation = "lighter"; g.GlobalAlpha = a * 0.7; g.FillStyle = "#fff3c4"; g.BeginPath(); g.Arc(f.X, f.Y + S * 0.1, S * 0.35, 0, U.TAU); g.Fill(); }
        break;
      }
      case "drop": g.GlobalAlpha = a; g.BeginPath(); g.Ellipse(f.X, f.Y, s * 0.6, s, Math.Atan2(f.Vy, f.Vx) + Math.PI / 2, 0, U.TAU); g.Fill(); break;
      case "leaf": case "petal":
        g.GlobalAlpha = Math.Min(1, a * 1.4); g.BeginPath(); g.Ellipse(f.X, f.Y, s, s * 0.45, f.Rot, 0, U.TAU); g.Fill();
        if (E.Shape == "leaf") { g.GlobalAlpha = a * 0.6; g.StrokeStyle = "#1e5a1a"; g.LineWidth = 0.6; g.BeginPath(); g.MoveTo(f.X - Math.Cos(f.Rot) * s, f.Y - Math.Sin(f.Rot) * s); g.LineTo(f.X + Math.Cos(f.Rot) * s, f.Y + Math.Sin(f.Rot) * s); g.Stroke(); }
        break;
      case "arc": {
        // ломаная искра-разряд, каждый кадр новая
        g.GlobalAlpha = a; g.LineWidth = 1.4; g.BeginPath(); g.MoveTo(f.X, f.Y);
        double px = f.X, py = f.Y, dir = f.Rot;
        for (int i = 0; i < 3; i++) { px += Math.Cos(dir + (U.Random() - 0.5) * 1.6) * s * 0.5; py += Math.Sin(dir + (U.Random() - 0.5) * 1.6) * s * 0.5; g.LineTo(px, py); }
        g.Stroke(); g.FillStyle = "#ffffff"; g.FillRect(f.X - 1, f.Y - 1, 2, 2); break;
      }
      case "star": { double S = s * (0.6 + 0.4 * Math.Sin(f.Seed + f.T * 20)); g.GlobalAlpha = a; g.FillRect(f.X - S, f.Y - 0.6, S * 2, 1.2); g.FillRect(f.X - 0.6, f.Y - S, 1.2, S * 2); g.FillStyle = "#ffffff"; g.FillRect(f.X - 1, f.Y - 1, 2, 2); break; }
      case "smoke": g.GlobalAlpha = a * 0.45; g.BeginPath(); g.Arc(f.X, f.Y, s * (0.6 + k * 0.9), 0, U.TAU); g.Fill(); break;
      case "feather": {
        g.GlobalAlpha = a; g.BeginPath(); g.Ellipse(f.X, f.Y, s, s * 0.32, f.Rot, 0, U.TAU); g.Fill();
        g.GlobalAlpha = a * 0.7; g.StrokeStyle = "#d8c070"; g.LineWidth = 0.6; g.BeginPath(); g.MoveTo(f.X - Math.Cos(f.Rot) * s * 1.2, f.Y - Math.Sin(f.Rot) * s * 1.2); g.LineTo(f.X + Math.Cos(f.Rot) * s * 0.8, f.Y + Math.Sin(f.Rot) * s * 0.8); g.Stroke(); break;
      }
      case "ember": g.GlobalAlpha = a; g.FillRect(f.X - s / 2, f.Y - s / 2, s, s); g.GlobalCompositeOperation = "lighter"; g.GlobalAlpha = a * 0.35; g.FillRect(f.X - s, f.Y - s, s * 2, s * 2); break;
      case "rune": {
        double S = s; g.GlobalAlpha = a; g.LineWidth = 1; g.BeginPath(); g.MoveTo(f.X + Math.Cos(f.Rot) * S, f.Y + Math.Sin(f.Rot) * S);
        for (int i = 1; i <= 3; i++) { double aa = f.Rot + i * U.TAU / 3; g.LineTo(f.X + Math.Cos(aa) * S, f.Y + Math.Sin(aa) * S); }
        g.Stroke(); g.FillRect(f.X - 0.8, f.Y - 0.8, 1.6, 1.6); break;
      }
      case "bubble": { double S = s * (1 + k * 0.4); g.GlobalAlpha = a; g.LineWidth = 1; g.BeginPath(); g.Arc(f.X, f.Y, S, 0, U.TAU); g.Stroke(); g.GlobalAlpha = a * 0.25; g.Fill(); g.GlobalAlpha = a; g.FillStyle = "#ffffff"; g.FillRect(f.X - S * 0.5, f.Y - S * 0.5, 1.2, 1.2); break; }
    }
    g.GlobalAlpha = 1; g.GlobalCompositeOperation = "source-over";
  }
  static double Dt(IFxHost r) { return U.Or(r.FrameDt, 1.0 / 60); }
  // Кончик оружия при взмахе: частицы по касательной к дуге (количество — по времени кадра).
  static void TipEmit(IFxHost r, FxPart f, double px, double py, double? ang, double rate) {
    if (string.IsNullOrEmpty(f.El) || EL[f.El] == null) return;
    double dt = Dt(r);
    EmitEl(r, f.El, px, py, rate * 1.6 * dt, ang, 1.2, new EmitOpts { Jit = 7 });
  }
  // Снаряд героя оставляет стихийный след.
  public static void ProjEmit(IFxHost r, Projectile p) {
    if (string.IsNullOrEmpty(p.El) || EL[p.El] == null) return;
    double dt = Dt(r), back = Math.Atan2(-p.Vy, -p.Vx);
    EmitEl(r, p.El, p.X, p.Y, 34 * dt, back, 0.9, new EmitOpts { Jit = 3, Size = 0.8, Life = 0.8 });
  }
  // Оружие в руке слегка «дышит» стихией.
  public static void AuraEmit(IFxHost r, string el, double x, double y) {
    if (EL[el] == null || U.Random() > Dt(r) * 7) return;
    EmitEl(r, el, x, y, 1, -Math.PI / 2, 1.2, new EmitOpts { Jit = 5, Size = 0.75, Speed = 0.5 });
  }

  // ---------- создание ----------
  static readonly Dictionary<string, double> EXTRA = new Dictionary<string, double> {
    { "slash", 0.14 }, { "spin", 0.16 }, { "flurry", 0.1 }, { "smash", 0.16 }, { "heavy", 0.2 }, { "stab", 0.1 }, { "longstab", 0.16 }, { "thrust", 0.12 },
    { "wave", 0.18 }, { "ground", 0.12 }, { "overhead", 0.2 }, { "pierce", 0.2 },
  };
  static void Add(IFxHost r, FxPart o) { if (r.Fx.Count < MAXP + 60) r.Fx.Add(o); }
  public static void Spawn(IFxHost r, GameEvent e) {
    switch (e.Kind) {
      case "atk": {
        double extra; if (e.Style == null || !EXTRA.TryGetValue(e.Style, out extra)) extra = 0.12;
        Add(r, new FxPart { Kind = "atk", Style = e.Style, Src = e.Src, A = e.A, Dur = e.Dur, Life = e.Dur + extra, Color = e.Color, Range = e.Range, Dir = U.Or(e.Dir, 1), Big = e.Big, Full = e.Full, Charge = e.Charge, Done = new HashSet<string>(), El = e.El });
        double hx = HandX(e.Src, e.A), hy = HandY(e.Src, e.A);
        // стихийная вспышка у руки в начале удара (заряженный — сильнее)
        if (!string.IsNullOrEmpty(e.El)) EmitEl(r, e.El, hx, hy, e.Full ? 16 : e.Big ? 9 : 5, e.A, 1.4, new EmitOpts { Jit = 6, Speed = e.Full ? 1.6 : 1 });
        // моментальные частицы в начале атаки
        if (e.Style == "shoot" || e.Style == "pierce") Sparks(r, hx, hy, e.A, 0.5, e.Style == "pierce" ? 14 : 5, e.Style == "pierce" ? 220 : 120, e.Color, true, true);
        if (e.Style == "cast" || e.Style == "flick" || e.Style == "orb") Sparks(r, hx, hy, e.A, 1.4, e.Style == "orb" ? 16 : 7, 90, e.Color, true);
        if (e.Style == "fan") for (int i = -1; i <= 1; i++) Sparks(r, hx, hy, e.A + i * 0.26, 0.2, 3, 160, e.Color, true, true);
        if (e.Style == "wave") Sparks(r, hx, hy, e.A, 0.9, 12, 200, "#ffffff", true, true);
        if (e.Style == "throw" || e.Style == "javelin") Sparks(r, hx, hy, e.A, 0.6, 5, 140, "#e8dcc0", false, true);
        break;
      }
      case "hit": {
        string col = e.Crit ? "#ffd23f" : e.Color;
        if (!string.IsNullOrEmpty(e.El)) EmitEl(r, e.El, e.X, e.Y, e.Crit ? 12 : e.Big ? 9 : 6, e.A, 1.8, new EmitOpts { Jit = 8, Speed = 1.4 });
        Sparks(r, e.X, e.Y, e.A, 1.3, e.Crit ? 12 : e.Big ? 9 : 6, e.Crit ? 230 : 170, col, true, true);
        Sparks(r, e.X, e.Y, e.A + Math.PI, 2, 3, 60, "#ffffff", true);
        Add(r, new FxPart { Kind = "flash", X = e.X, Y = e.Y, A = e.A, Life = e.Crit ? 0.16 : 0.1, Size = e.Crit ? 14 : e.Big ? 11 : 8, Color = col });
        if (e.Crit) Add(r, new FxPart { Kind = "ring", X = e.X, Y = e.Y, R = 22, Life = 0.22, Color = "#ffd23f", W = 2 });
        break;
      }
      case "quake": {
        Add(r, new FxPart { Kind = "ring", X = e.X, Y = e.Y, R = e.R, Life = 0.38, Color = e.Color, W = 4, Flat = true });
        Add(r, new FxPart { Kind = "ring", X = e.X, Y = e.Y, R = e.R * 0.65, Life = 0.28, Color = "#ffffff", W = 2, Flat = true });
        { double seed = U.Random() * 100; Add(r, new FxPart { Kind = "crack", X = e.X, Y = e.Y, R = e.R * 0.7, Life = 0.9, Seed = seed }); }
        for (int i = 0; i < 16; i++) {
          double a = U.Random() * U.TAU, s = 60 + U.Random() * 110;
          double vy = Math.Sin(a) * s * 0.5 - 90 - U.Random() * 60;
          string color = U.Random() < 0.5 ? "#8a7a66" : "#c9b49a";
          double life = 0.5 + U.Random() * 0.3, size = 2 + U.Random() * 2.5;
          Part(r, new FxPart { X = e.X + Math.Cos(a) * 8, Y = e.Y + Math.Sin(a) * 4, Vx = Math.Cos(a) * s, Vy = vy, Color = color, Life = life, Size = size, Grav = 420, Drag = 0.97, Rock = true });
        }
        for (int i = 0; i < 10; i++) {
          double a = U.Random() * U.TAU;
          double size = 5 + U.Random() * 4;
          Part(r, new FxPart { X = e.X + Math.Cos(a) * e.R * 0.5, Y = e.Y + Math.Sin(a) * e.R * 0.25, Vx = Math.Cos(a) * 30, Vy = -10, Color = "rgba(230,220,200,0.7)", Life = 0.6, Size = size, Puff = true, Drag = 0.9 });
        }
        break;
      }
      case "starfall": {
        // звезда падает с неба: светящийся след сверху вниз и вспышка
        Add(r, new FxPart { Kind = "streak", X = e.X, Y = e.Y, Life = 0.22, Color = "#fff3b0" });
        Sparks(r, e.X, e.Y, -Math.PI / 2, 2.6, 14, 160, "#d9b8ff", true, true);
        Add(r, new FxPart { Kind = "flash", X = e.X, Y = e.Y, A = 0, Life = 0.2, Size = 18, Color = "#fff3b0" });
        break;
      }
      case "shards":
        for (int i = 0; i < 12; i++) {
          double a = U.Random() * U.TAU, s = 80 + U.Random() * 90;
          double rot = U.Random() * 6;
          Part(r, new FxPart { X = e.X, Y = e.Y, Vx = Math.Cos(a) * s, Vy = Math.Sin(a) * s - 40, Color = i % 3 != 0 ? e.Color : "#ffffff", Life = 0.5, Size = 2.5, Grav = 260, Drag = 0.95, Shard = true, Rot = rot });
        }
        Add(r, new FxPart { Kind = "ring", X = e.X, Y = e.Y, R = 26, Life = 0.25, Color = "#dfe6ee", W = 2 });
        break;
    }
  }

  // ---------- аура заряда (каждый кадр, пока герой копит удар) ----------
  public static void ChargeAura(IFxHost r, Ctx g, Hero h, double T) {
    double f = Math.Min(1, h.ChargeT / T);
    ElementDef ed = h.Weapon.El != null ? D.Elements[h.Weapon.El] : null;
    string col = ed != null && !string.IsNullOrEmpty(ed.Color) ? ed.Color : "#fff";
    bool full = f > 0.92; double t = r.Time;
    g.Save();
    g.GlobalCompositeOperation = "lighter";
    // кольцо на земле сжимается к герою
    double R = 34 - f * 16;
    g.StrokeStyle = full ? "rgba(255,255,255," + Js.Str(0.6 + Math.Sin(t * 40) * 0.3) + ")" : Rgba(col, 0.35 + f * 0.5);
    g.LineWidth = 1.5 + f * 2;
    g.BeginPath(); g.Ellipse(h.X, h.Y, R, R * 0.45, 0, 0, U.TAU); g.Stroke();
    // свечение вокруг корпуса
    Gradient grd = g.CreateRadialGradient(h.X, h.Y - 22, 2, h.X, h.Y - 22, 26 + f * 14);
    grd.AddColorStop(0, Rgba(full ? "#ffffff" : col, 0.15 + f * 0.35)); grd.AddColorStop(1, Rgba(col, 0));
    g.FillStyle = grd; g.BeginPath(); g.Arc(h.X, h.Y - 22, 26 + f * 14, 0, U.TAU); g.Fill();
    g.Restore();
    // частицы стягиваются к руке
    if (U.Random() < 0.5 + f) {
      double a = U.Random() * U.TAU, d = 34 + U.Random() * 16, hx = h.X, hy = h.Y - 20;
      Part(r, new FxPart { X = hx + Math.Cos(a) * d, Y = hy + Math.Sin(a) * d * 0.7, Tx = hx, Ty = hy, Color = full ? "#ffffff" : col, Life = 0.32, Size = 1.5 + f * 1.5, Glow = true, Home = true });
    }
  }

  // ---------- отрисовка ----------
  // Серповидная полоса взмаха: от угла a0 до a1, внешний радиус R, толщина th (сужается к концам).
  static void Crescent(Ctx g, double x, double y, double R, double th, double a0, double a1, string color, double alpha, bool flat = false) {
    const int n = 18; double sy = flat ? 0.55 : 0.8;
    g.BeginPath();
    for (int i = 0; i <= n; i++) { double k = (double)i / n, a = a0 + (a1 - a0) * k; g.LineTo(x + Math.Cos(a) * R, y + Math.Sin(a) * R * sy); }
    for (int i = n; i >= 0; i--) { double k = (double)i / n, a = a0 + (a1 - a0) * k, w = th * Math.Pow(Math.Sin(Math.PI * Math.Min(1, k * 1.05)), 0.7); g.LineTo(x + Math.Cos(a) * (R - w), y + Math.Sin(a) * (R - w) * sy); }
    g.ClosePath();
    g.FillStyle = Rgba(color, alpha); g.Fill();
    g.GlobalCompositeOperation = "lighter";
    g.BeginPath();
    for (int i = (int)Math.Floor(n * 0.15); i <= n; i++) { double k = (double)i / n, a = a0 + (a1 - a0) * k; g.LineTo(x + Math.Cos(a) * (R - 1), y + Math.Sin(a) * (R - 1) * sy); }
    g.StrokeStyle = "rgba(255,255,255," + Js.Str(alpha) + ")"; g.LineWidth = 1.6; g.Stroke();
    g.GlobalCompositeOperation = "source-over";
  }
  static void Lance(Ctx g, double x, double y, double a, double len, double w, string color, double alpha) {
    g.Save(); g.Translate(x, y); g.Rotate(a);
    g.FillStyle = Rgba(color, alpha * 0.6);
    g.BeginPath(); g.MoveTo(0, -w); g.LineTo(len, 0); g.LineTo(0, w); g.ClosePath(); g.Fill();
    g.FillStyle = "rgba(255,255,255," + Js.Str(alpha) + ")";
    g.BeginPath(); g.MoveTo(len * 0.25, -w * 0.35); g.LineTo(len, 0); g.LineTo(len * 0.25, w * 0.35); g.ClosePath(); g.Fill();
    g.Restore();
  }

  static readonly Dictionary<string, double> SWING_W = new Dictionary<string, double> { { "slash", 2.1 }, { "smash", 2.3 }, { "heavy", 3.1 }, { "overhead", 3.0 }, { "wave", 2.4 } };
  static readonly Dictionary<string, double> SWING_TH = new Dictionary<string, double> { { "slash", 12 }, { "smash", 16 }, { "heavy", 20 }, { "overhead", 22 }, { "wave", 18 } };
  static void DrawAtk(IFxHost r, Ctx g, FxPart f) {
    Body s = f.Src; double k = Math.Min(1, f.T / f.Dur), outK = f.T > f.Dur ? 1 - (f.T - f.Dur) / (f.Life - f.Dur) : 1;
    double x = s.X, y = s.Y - 16, R = Math.Max(30, U.Or(f.Range, 50)), a = f.A, d = f.Dir; string col = f.Color;
    double hx = HandX(s, a), hy = HandY(s, a);
    g.Save();
    g.GlobalCompositeOperation = "source-over";
    switch (f.Style) {
      case "slash": case "smash": case "heavy": case "overhead": case "wave": {
        // широта и наклон взмаха по виду атаки
        double W = SWING_W[f.Style];
        double start = f.Style == "overhead" || f.Style == "heavy" ? a - d * W * 0.75 : a - d * W / 2;
        double cur = start + d * W * Ease(k);
        double th = SWING_TH[f.Style] * (f.Big ? 1.2 : 1);
        Crescent(g, x, y, R * (f.Style == "wave" ? 1.05 : 0.95), th, start, cur, col, 0.55 * outK, f.Style == "overhead" || f.Style == "heavy");
        if (k < 1) { double sy = f.Style == "overhead" || f.Style == "heavy" ? 0.55 : 0.8; TipEmit(r, f, x + Math.Cos(cur) * R * 0.9, y + Math.Sin(cur) * R * 0.9 * sy, cur + d * Math.PI / 2, f.Style == "slash" ? 110 : 150); }
        if (f.Style == "wave") Crescent(g, x, y, R * 0.8, th * 0.6, start + d * 0.2, cur, "#ffffff", 0.35 * outK);
        // удар о землю в конце тяжёлого взмаха
        if ((f.Style == "heavy" || f.Style == "overhead" || f.Style == "smash") && k >= 0.85 && !f.Done.Contains("hit")) {
          f.Done.Add("hit");
          double ix = s.X + Math.Cos(a) * R * 0.7, iy = s.Y + Math.Sin(a) * R * 0.4;
          r.Fx.Add(new FxPart { Kind = "ring", X = ix, Y = iy, R = f.Style == "smash" ? 26 : 44, Life = 0.3, Color = col, W = 3, Flat = true, T = 0 });
          for (int i = 0; i < (f.Style == "smash" ? 5 : 10); i++) {
            double aa = U.Random() * U.TAU;
            double vy = -60 - U.Random() * 70, size = 2 + U.Random() * 2;
            Part(r, new FxPart { X = ix, Y = iy, Vx = Math.Cos(aa) * 70, Vy = vy, Color = "#c9b49a", Life = 0.45, Size = size, Grav = 380, Rock = true });
          }
          r.CamShake = Math.Max(r.CamShake, f.Style == "smash" ? 1.5 : 4);
        }
        break;
      }
      case "spin": {
        // полный оборот вокруг героя
        double cur = a + d * U.TAU * Ease(k);
        Crescent(g, x, y + 4, R * 0.9, 13, cur - d * Math.Min(U.TAU * 0.92, U.TAU * Ease(k)), cur, col, 0.5 * outK, true);
        if (k < 1) TipEmit(r, f, x + Math.Cos(cur) * R * 0.85, y + 4 + Math.Sin(cur) * R * 0.85 * 0.55, cur + d * Math.PI / 2, 160);
        g.StrokeStyle = "rgba(255,255,255," + Js.Str(0.25 * outK) + ")"; g.LineWidth = 1;
        for (int i = 0; i < 3; i++) { g.BeginPath(); g.Ellipse(x, y + 4, R * (0.55 + i * 0.12), R * (0.3 + i * 0.07), 0, cur + i, cur + i + 1.4); g.Stroke(); }
        break;
      }
      case "flurry": {
        // две быстрые накрест
        for (int i = 0; i < 2; i++) {
          double kk = U.Clamp((k - i * 0.35) / 0.65, 0, 1); if (kk <= 0) continue;
          double aa = a + (i != 0 ? -0.55 : 0.55), L = R * 0.95, cx = x + Math.Cos(a) * R * 0.45, cy = y + Math.Sin(a) * R * 0.3;
          double p0x = cx - Math.Cos(aa + Math.PI / 2) * L * 0.5, p0y = cy - Math.Sin(aa + Math.PI / 2) * L * 0.5;
          g.StrokeStyle = Rgba(col, 0.8 * outK); g.LineWidth = 3.5; g.LineCap = "round";
          g.BeginPath(); g.MoveTo(p0x, p0y); g.LineTo(p0x + Math.Cos(aa + Math.PI / 2) * L * Ease(kk), p0y + Math.Sin(aa + Math.PI / 2) * L * Ease(kk)); g.Stroke();
          g.StrokeStyle = "rgba(255,255,255," + Js.Str(0.9 * outK) + ")"; g.LineWidth = 1.2; g.Stroke();
          if (kk < 1) TipEmit(r, f, p0x + Math.Cos(aa + Math.PI / 2) * L * Ease(kk), p0y + Math.Sin(aa + Math.PI / 2) * L * Ease(kk), aa + Math.PI / 2, 90);
        }
        break;
      }
      case "stab": case "thrust": case "longstab": {
        double reach = (f.Style == "longstab" ? 1.25 : 1) * R, ext = k < 0.45 ? Ease(k / 0.45) : 1 - (k - 0.45) / 0.55 * 0.4;
        Lance(g, s.X + Math.Cos(a) * 6, y + Math.Sin(a) * 4, a, reach * ext, f.Style == "longstab" ? 7 : 5, col, 0.9 * outK);
        if (k < 0.6) TipEmit(r, f, s.X + Math.Cos(a) * (6 + reach * ext), y + Math.Sin(a) * (4 + reach * ext), a, 120);
        // линии скорости
        g.StrokeStyle = "rgba(255,255,255," + Js.Str(0.4 * outK) + ")"; g.LineWidth = 1;
        for (int i = -1; i <= 1; i += 2) { double ox = -Math.Sin(a) * i * 9, oy = Math.Cos(a) * i * 6; g.BeginPath(); g.MoveTo(s.X + ox, y + oy); g.LineTo(s.X + ox + Math.Cos(a) * reach * ext * 0.7, y + oy + Math.Sin(a) * reach * ext * 0.7); g.Stroke(); }
        if (f.Style == "longstab" && k > 0.3 && !f.Done.Contains("tip")) { f.Done.Add("tip"); r.Fx.Add(new FxPart { Kind = "flash", X = s.X + Math.Cos(a) * reach, Y = y + Math.Sin(a) * reach * 0.8, A = a, Life = 0.12, Size = 12, Color = col, T = 0 }); }
        break;
      }
      case "throw": case "javelin": {
        // короткий замах кистью вперёд
        Crescent(g, x, y, 22, 8, a - d * 1.6, a - d * 1.6 + d * 1.8 * Ease(k), "#e8dcc0", 0.45 * outK);
        break;
      }
      case "shoot": case "pierce": case "fan": case "burst": {
        // вспышка тетивы/ствола; у очереди — три вспышки
        int shots = f.Style == "burst" ? 3 : 1;
        for (int i = 0; i < shots; i++) {
          double kk = (f.T - i * 0.11) / 0.12; if (kk < 0 || kk > 1) continue;
          g.FillStyle = Rgba(i == 0 && f.Style == "pierce" ? "#ffffff" : col, 0.8 * (1 - kk));
          g.BeginPath(); g.Arc(hx + Math.Cos(a) * 6, hy + Math.Sin(a) * 6, 4 + (1 - kk) * 5, 0, U.TAU); g.Fill();
          if (!f.Done.Contains("s" + i) && f.Style == "burst") { f.Done.Add("s" + i); Sparks(r, hx, hy, a, 0.4, 4, 150, col, true, true); }
        }
        if (f.Style == "pierce") { g.StrokeStyle = "rgba(255,255,255," + Js.Str(0.7 * outK * (1 - k)) + ")"; g.LineWidth = 3; g.BeginPath(); g.MoveTo(hx, hy); g.LineTo(hx + Math.Cos(a) * R * 1.3, hy + Math.Sin(a) * R * 1.3); g.Stroke(); }
        break;
      }
      case "cast": case "orb": case "flick": {
        // магический круг у руки
        double Rc = f.Style == "flick" ? 7 : f.Style == "orb" ? 16 : 11, rot = r.Time * 6;
        g.StrokeStyle = Rgba(col, 0.85 * outK); g.LineWidth = 1.5;
        g.BeginPath(); g.Ellipse(hx, hy, Rc * (0.6 + k * 0.6), Rc * (0.6 + k * 0.6) * 0.6, 0, 0, U.TAU); g.Stroke();
        for (int i = 0; i < 6; i++) { double aa = rot + i * U.TAU / 6; g.FillStyle = Rgba(col, outK); g.FillRect(hx + Math.Cos(aa) * Rc - 1, hy + Math.Sin(aa) * Rc * 0.6 - 1, 2, 2); }
        g.FillStyle = "rgba(255,255,255," + Js.Str(0.7 * (1 - k)) + ")"; g.BeginPath(); g.Arc(hx, hy, 3 + (1 - k) * 4, 0, U.TAU); g.Fill();
        if (k < 1) TipEmit(r, f, hx, hy, null, 60);
        break;
      }
      case "ground": {
        // вертикальный удар в землю
        double ext = Ease(k);
        g.FillStyle = Rgba(col, 0.6 * outK); g.FillRect(s.X - 4, s.Y - 60 + 44 * ext, 8, 20);
        if (k > 0.8 && !f.Done.Contains("burst")) { f.Done.Add("burst"); EmitEl(r, f.El, s.X, s.Y - 4, 22, -Math.PI / 2, 3, new EmitOpts { Jit = 30, Speed = 1.6 }); }
        break;
      }
    }
    g.Restore();
  }

  // Возвращает true, если частица/эффект нарисован здесь.
  public static bool Draw(IFxHost r, Ctx g, FxPart f, double dt) {
    double k = f.T / f.Life;
    switch (f.Kind) {
      case "atk": if (f.Src != null) DrawAtk(r, g, f); return true;
      case "p": {
        if (f.Home) { f.X += (f.Tx - f.X) * Math.Min(1, dt * 9); f.Y += (f.Ty - f.Y) * Math.Min(1, dt * 9); }
        else {
          double dr = U.Or(f.Drag, 0.92);
          f.X += f.Vx * dt; f.Y += f.Vy * dt; f.Vx *= dr; f.Vy = f.Vy * dr + (!double.IsNaN(f.Grav) ? f.Grav : 30) * dt;
        }
        g.GlobalAlpha = Math.Max(0, 1 - k);
        if (f.Glow) g.GlobalCompositeOperation = "lighter";
        g.FillStyle = f.Color;
        if (f.Line) { g.StrokeStyle = f.Color; g.LineWidth = f.Size; g.BeginPath(); g.MoveTo(f.X, f.Y); g.LineTo(f.X - f.Vx * 0.03, f.Y - f.Vy * 0.03); g.Stroke(); }
        else if (f.Puff) { g.BeginPath(); g.Arc(f.X, f.Y, f.Size * (1 + k), 0, U.TAU); g.Fill(); }
        else if (f.Shard) { g.Translate(f.X, f.Y); g.Rotate(f.Rot + k * 8); g.FillRect(-f.Size, -f.Size * 0.4, f.Size * 2, f.Size * 0.8); }
        else g.FillRect(f.X - f.Size / 2, f.Y - f.Size / 2, f.Size, f.Size);
        return true;
      }
      case "flash": {
        g.GlobalCompositeOperation = "lighter"; g.GlobalAlpha = 1 - k;
        g.Translate(f.X, f.Y); g.Rotate(f.A + Math.PI / 4);
        double S = f.Size * (1 - k * 0.4);
        g.FillStyle = f.Color; g.FillRect(-S, -1.5, S * 2, 3); g.FillRect(-1.5, -S, 3, S * 2);
        g.FillStyle = "#ffffff"; g.FillRect(-S * 0.5, -0.8, S, 1.6); g.FillRect(-0.8, -S * 0.5, 1.6, S);
        return true;
      }
      case "ring": {
        g.GlobalCompositeOperation = "lighter"; g.GlobalAlpha = (1 - k) * 0.9;
        g.StrokeStyle = f.Color; g.LineWidth = f.W * (1 - k * 0.5);
        double R = f.R * (0.3 + Ease(k) * 0.7);
        g.BeginPath(); g.Ellipse(f.X, f.Y, R, R * (f.Flat ? 0.45 : 0.75), 0, 0, U.TAU); g.Stroke();
        return true;
      }
      case "streak": {
        g.GlobalCompositeOperation = "lighter"; g.GlobalAlpha = 1 - k;
        Gradient grd = g.CreateLinearGradient(f.X, f.Y - 220, f.X, f.Y);
        grd.AddColorStop(0, "rgba(255,243,176,0)"); grd.AddColorStop(1, f.Color);
        g.StrokeStyle = grd; g.LineWidth = 5 * (1 - k * 0.5); g.BeginPath(); g.MoveTo(f.X + 40, f.Y - 220); g.LineTo(f.X, f.Y); g.Stroke();
        return true;
      }
      case "crack": {
        g.GlobalAlpha = Math.Min(1, (1 - k) * 2) * 0.55; g.StrokeStyle = "#1a1210"; g.LineWidth = 2;
        double sd = f.Seed;
        Func<double> rnd = () => { sd = (sd * 9301 + 49297) % 233280; return sd / 233280; };
        for (int i = 0; i < 6; i++) {
          double a = i * U.TAU / 6 + rnd() * 0.6, px = f.X, py = f.Y;
          g.BeginPath(); g.MoveTo(px, py);
          for (int j = 0; j < 3; j++) { a += (rnd() - 0.5) * 0.8; double L = f.R / 3 * (0.6 + rnd() * 0.6); px += Math.Cos(a) * L; py += Math.Sin(a) * L * 0.5; g.LineTo(px, py); }
          g.Stroke();
        }
        return true;
      }
    }
    return false;
  }

  // Шлейф снаряда (позиции хранятся на самом снаряде — в JS p._tr; здесь в таблице рядом).
  static ConditionalWeakTable<Projectile, List<double>> trails = new ConditionalWeakTable<Projectile, List<double>>();
  public static void Trail(Ctx g, Projectile p) {
    List<double> tr = trails.GetValue(p, (_) => new List<double>());
    tr.Add(p.X); tr.Add(p.Y);
    if (tr.Count > 16) tr.RemoveRange(0, 2);
    if (tr.Count < 4) return;
    g.Save(); g.GlobalCompositeOperation = "lighter";
    int n = tr.Count / 2; double w = p.ProjKind == "bow" || p.ProjKind == "arrow2" ? 1.4 : Math.Max(2, p.R * 0.9);
    for (int i = 1; i < n; i++) {
      g.StrokeStyle = Rgba(p.Color, ((double)i / n) * 0.55); g.LineWidth = w * ((double)i / n);
      g.BeginPath(); g.MoveTo(tr[(i - 1) * 2], tr[(i - 1) * 2 + 1]); g.LineTo(tr[i * 2], tr[i * 2 + 1]); g.Stroke();
    }
    g.Restore();
  }
  // Метаемое оружие летит, вращаясь (кинжалы) или остриём вперёд (копьё).
  public static bool Thrown(Ctx g, Projectile p, double t) {
    IImage img = !string.IsNullOrEmpty(p.Icon) ? UiIcons.IconFor(p.Icon) : null;
    if (img == null) return false;
    double a = Math.Atan2(p.Vy, p.Vx), S = p.ProjKind == "javelin" ? 30 : 18;
    g.Save(); g.Translate(p.X, p.Y);
    g.Rotate(p.ProjKind == "javelin" ? a + Math.PI / 4 : (t - U.Or(p.Born, 0)) * 22);
    g.ImageSmoothingEnabled = true;
    g.DrawImage(img, -S / 2, -S / 2, S, S);
    g.Restore();
    return true;
  }

  // Сброс состояния модуля (тесты; в JS — перезагрузка страницы).
  public static void ResetAll() {
    emitK = 1;
    trails = new ConditionalWeakTable<Projectile, List<double>>();
  }
}

}
