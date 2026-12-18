// Дополнительная отрисовка: питомец, маунты, объекты заданий, механизмы арен, турели, метки врагов (стихия, аффикс, щит),
// погода, праздник (порт src/render/extras.js). Механизмы арен — RenderExtras.Arena.cs, погода и праздник — RenderExtras.Weather.cs.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

public static partial class RenderExtras {
  static readonly Dictionary<string, IImage> imgs = new Dictionary<string, IImage>();

  // Сброс состояния модуля (в браузере его сбрасывает перезагрузка страницы): картинки питомцев, иконки маунтов, частицы погоды и праздника.
  public static void ResetCaches() {
    imgs.Clear(); mountIcons.Clear();
    wxState = new WxRenderState(); seState = new SeasonState();
  }

  // Картинка питомца подгружается при первом показе (в JS — new Image(); null — файла нет).
  public static IImage PetImage(string file) {
    IImage im;
    string src = "assets/sprites/pets/" + file + ".webp";
    if (!imgs.TryGetValue(file, out im)) { im = GfxHost.LoadImage(src); imgs[file] = im; }
    return im;
  }

  static readonly string[] FLIES = { "spark", "moth", "owl", "dragon", "droplet" };
  static readonly double[][] RIM4 = { new[] { -1.25, 0.0 }, new[] { 1.25, 0.0 }, new[] { 0.0, -1.25 }, new[] { 0.0, 1.25 } };
  static readonly double[][] RIM4M = { new[] { -1.2, 0.0 }, new[] { 1.2, 0.0 }, new[] { 0.0, -1.2 }, new[] { 0.0, 1.2 } };

  public static void DrawPet(Ctx g, Pet pet, double t, IFxHost r = null) {
    IImage im = PetImage(pet.Def.File);
    if (im == null || im.Width == 0) return;
    bool flies = Array.IndexOf(FLIES, pet.Id) >= 0;
    double H = 42, W = H * im.Width / im.Height;
    double bob = flies ? 18 + Math.Sin(t * 4) * 4 : Math.Abs(Math.Sin(pet.WalkT * 7)) * (pet.Moving ? 4 : 1);
    g.Save();
    g.FillStyle = "rgba(0,0,0,0.3)";
    g.BeginPath(); g.Ellipse(pet.X, pet.Y, W * 0.3, 5, 0, 0, U.TAU); g.Fill();
    g.Translate(pet.X, pet.Y - bob);
    if (pet.Face < 0) g.Scale(-1, 1);
    if (pet.Flash > 0) { g.ShadowColor = "#fff"; g.ShadowBlur = 14; }
    g.ImageSmoothingEnabled = true;
    if (r != null && Anim.DrawPetClip(r, g, pet, t, H, flies)) { g.Restore(); return; }
    Canvas sil = Assets.Silhouette(im);
    foreach (var o in RIM4) g.DrawImage(sil, -W / 2 + o[0], -H + o[1], W, H);
    g.DrawImage(im, -W / 2, -H, W, H);
    g.Restore();
  }

  // ---------------- маунты ----------------
  // Звери — спрайты врагов в профиль с седлом; механизмы и праздничные — рисуются кодом.
  // layer "back" — всё, что за всадником; "front" — то, что перед ним (седло, борт повозки).
  static double MountBob(Mount m, double t) {
    return m.Def.Hover ? 3 + Math.Sin(t * 3 + m.X * 0.01) * 2.5 : m.Moving ? Math.Abs(Math.Sin(m.WalkT * 7)) * 2.2 : 0;
  }
  // Сдвиг седла относительно ног маунта и обрезка ног всадника.
  public sealed class Seat { public double Dx, Dy; public bool Cut; }
  static readonly double[] PIVOT0 = { 0.5, 0.94 };
  public static Seat MountSeat(Mount m, double t) {
    MountDef d = m.Def; double f = m.Face < 0 ? -1 : 1, bob = MountBob(m, t);
    if (d.Art == "sprite") {
      SpriteFrame fr = Assets.Frame(d.Sprite, f < 0 ? "left" : "right");
      double[] piv = (fr != null ? fr.Pivot : null) ?? PIVOT0;
      double W = fr != null ? d.H * fr.W / fr.H : d.H;
      return new Seat { Dx = (d.Saddle[0] - 0.5) * W * f, Dy = -(piv[1] - d.Saddle[1]) * d.H - bob, Cut = true };
    }
    return new Seat { Dx = 0, Dy = -U.Or(d.Seat, 12) - bob, Cut = false };
  }
  // Нарисованные механизмы и праздничные маунты (assets/objects/mount_<art>.webp): сдвиг низа картинки и доля, которая закрывает всадника спереди.
  static readonly Dictionary<string, double[]> MOUNT_ART = new Dictionary<string, double[]> { { "disc", new[] { -8.0, 0 } }, { "pumpkin", new[] { 4, 0.46 } }, { "sled", new[] { 4, 0.42 } }, { "cloud", new[] { -4, 0.45 } }, { "carpet", new[] { -4.0, 0 } } };
  public static double MountTop(Mount m) { MountDef d = m.Def; return d.Art == "sprite" ? d.H : U.Or(d.Seat, 12) + 14; }

  static readonly double[][] CLOUD_BACK = { new double[] { -12, -18, 8 }, new double[] { -3, -21, 9 }, new double[] { 8, -19, 8 }, new double[] { 14, -16, 6 } };
  static readonly double[][] CLOUD_FRONT = { new double[] { -14, -12, 7 }, new double[] { -4, -11, 8 }, new double[] { 7, -12, 8 }, new double[] { 16, -12, 6 } };

  public static void DrawMount(Ctx g, Mount m, double t, string layer) {
    MountDef d = m.Def; double f = m.Face < 0 ? -1 : 1, bob = MountBob(m, t), x = m.X, y = m.Y;
    g.Save();
    if (layer == "back") {   // тень (у парящих — меньше и бледнее)
      g.FillStyle = d.Hover ? "rgba(0,0,0,0.2)" : "rgba(0,0,0,0.35)";
      g.BeginPath(); g.Ellipse(x, y, d.Hover ? 14 : 18, d.Hover ? 4 : 5.5, 0, 0, U.TAU); g.Fill();
    }
    if (m.Flash > 0) g.Filter = "brightness(1.9)";
    if (d.Art == "sprite") {
      SpriteFrame fr = Assets.Frame(d.Sprite, f < 0 ? "left" : "right");
      if (fr == null) { g.Restore(); return; }
      double H = d.H, W = H * fr.W / fr.H, sq = m.Moving ? 1 + Math.Sin(m.WalkT * 14) * 0.03 : 1;
      double[] piv = fr.Pivot ?? PIVOT0;
      if (layer == "back") {
        g.Translate(x, y - bob); g.Scale(1 / sq, sq);
        Canvas sil = Assets.Silhouette(fr.Img);
        foreach (var o in RIM4M) g.DrawImage(sil, -W * piv[0] + o[0], -H * piv[1] + o[1], W, H);
        g.DrawImage(fr.Img, -W * piv[0], -H * piv[1], W, H);
      } else {   // седло с попоной — поверх ног всадника
        Seat s = MountSeat(m, t);
        g.Translate(x + s.Dx, y + s.Dy + 2); g.Scale(f, 1);
        g.FillStyle = "#b8302a"; g.FillRect(-9, -1, 18, 6); g.FillStyle = "#e8c040"; g.FillRect(-9, 4, 18, 1);
        g.FillStyle = "#6a3a1a"; g.BeginPath(); g.Ellipse(0, -1, 8, 3.2, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "#8a5a32"; g.FillRect(-7, -3, 14, 2); g.FillStyle = "#4a2a14"; g.FillRect(4, -5, 3, 3);
        g.FillStyle = "#c8c8d0"; g.FillRect(-1, 6, 3, 2);
      }
      g.Restore(); return;
    }
    g.Translate(x, y); g.Scale(f, 1);
    double yy = -bob;
    double[] mp; Tiles.ObjRef ma = MOUNT_ART.TryGetValue(d.Art ?? "", out mp) ? Tiles.ObjArt("mount_" + d.Art) : null;
    if (ma != null) {
      double by = yy + mp[0], fr = mp[1], iw = ma.Img.Width, ih = ma.Img.Height;
      g.ImageSmoothingEnabled = true;
      if (layer == "back") {
        if (d.Hover) Tiles.Glow(g, 0, by - 2, 26, d.Art == "cloud" ? "255,190,225" : "120,210,255", 0.3 + Math.Sin(t * 3) * 0.08);
        if (d.Art == "carpet") g.Rotate(Math.Sin(t * 3.2) * 0.04);
        g.DrawImage(ma.Img, -ma.W / 2, by - ma.H, ma.W, ma.H);
      } else if (fr != 0) g.DrawImage(ma.Img, 0, ih * (1 - fr), iw, ih * fr, -ma.W / 2, by - ma.H * fr, ma.W, ma.H * fr);
      g.Restore(); return;
    }
    switch (d.Art) {
      case "disc":   // облачный диск: металлический обод, светящееся кольцо рун, свет снизу
        if (layer != "back") break;
        g.GlobalCompositeOperation = "lighter";
        g.FillStyle = "rgba(110,200,255,0.25)"; g.BeginPath(); g.Ellipse(0, yy - 6, 16, 6, 0, 0, U.TAU); g.Fill();
        g.GlobalCompositeOperation = "source-over";
        g.FillStyle = "#4a5a78"; g.BeginPath(); g.Ellipse(0, yy - 12, 17, 6, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "#c9d6e8"; g.BeginPath(); g.Ellipse(0, yy - 14, 17, 5.5, 0, 0, U.TAU); g.Fill();
        g.StrokeStyle = "#7fd6ff"; g.LineWidth = 1.5; g.BeginPath(); g.Ellipse(0, yy - 14, 12, 3.6, 0, 0, U.TAU); g.Stroke();
        for (int i = 0; i < 6; i++) { double a = t * 2 + i * U.TAU / 6; g.FillStyle = "#e8fbff"; g.FillRect(Math.Cos(a) * 12 - 1, yy - 14 + Math.Sin(a) * 3.6 - 1, 2, 2); }
        g.FillStyle = "#7fd6ff"; g.FillRect(-14, yy - 10, 3, 2); g.FillRect(11, yy - 10, 3, 2);
        break;
      case "pumpkin":   // тыквенная повозка: колёса, тыква с вырезанным верхом и светящимся лицом
        if (layer == "back") {
          g.FillStyle = "#3a2414"; g.BeginPath(); g.Arc(-12, -6, 6, 0, U.TAU); g.Fill();
          g.FillStyle = "#c8681a"; g.BeginPath(); g.Ellipse(0, yy - 14, 19, 12, 0, 0, U.TAU); g.Fill();
          g.FillStyle = "#7a3a0a"; g.BeginPath(); g.Ellipse(0, yy - 22, 14, 4, 0, 0, U.TAU); g.Fill();
          g.StrokeStyle = "#3a7a2a"; g.LineWidth = 2; g.BeginPath(); g.MoveTo(-13, yy - 22); g.QuadraticCurveTo(-20, yy - 30, -14, yy - 32); g.Stroke();
        } else {
          g.FillStyle = "#e8822a"; g.BeginPath(); g.Ellipse(0, yy - 11, 19, 9, 0, 0, Math.PI); g.LineTo(-19, yy - 11); g.Fill();
          g.FillStyle = "#ff9a3a"; g.FillRect(-19, yy - 13, 38, 3);
          foreach (double ox in new double[] { -10, 0, 10 }) { g.FillStyle = "rgba(122,58,10,0.6)"; g.FillRect(ox - 0.5, yy - 12, 1, 9); }
          double fl = 0.7 + Math.Sin(t * 9) * 0.3;
          g.FillStyle = "rgba(255,220,90," + Js.Str(fl) + ")";
          g.BeginPath(); g.MoveTo(8, yy - 9); g.LineTo(12, yy - 9); g.LineTo(10, yy - 12); g.Fill();
          g.BeginPath(); g.MoveTo(14, yy - 9); g.LineTo(18, yy - 9); g.LineTo(16, yy - 12); g.Fill();
          g.FillRect(9, yy - 6, 9, 2);
          g.FillStyle = "#4a2a14"; g.BeginPath(); g.Arc(10, -6, 6, 0, U.TAU); g.Fill();
          g.StrokeStyle = "#8a5a32"; g.LineWidth = 1.2; double sp = U.Or(m.WalkT, 0) * 6;
          for (int i = 0; i < 4; i++) { double a = sp + i * Math.PI / 4; g.BeginPath(); g.MoveTo(10 - Math.Cos(a) * 5, -6 - Math.Sin(a) * 5); g.LineTo(10 + Math.Cos(a) * 5, -6 + Math.Sin(a) * 5); g.Stroke(); }
          Tiles.Glow(g, 26, yy - 22, 14, "255,190,80", 0.5);
          g.StrokeStyle = "#3a2414"; g.LineWidth = 1.5; g.BeginPath(); g.MoveTo(17, yy - 14); g.LineTo(24, yy - 24); g.Stroke();
          g.FillStyle = "#ffb13b"; g.FillRect(23, yy - 24, 5, 6); g.FillStyle = "#ffe9a8"; g.FillRect(24, yy - 22, 3, 3);
        }
        break;
      case "sled":   // сани: полозья с завитком, деревянный короб, красное покрывало
        if (layer == "back") {
          g.StrokeStyle = "#c9d6e8"; g.LineWidth = 2; g.BeginPath(); g.MoveTo(-20, -2); g.LineTo(16, -2); g.QuadraticCurveTo(24, -2, 22, -10); g.Stroke();
          g.FillStyle = "#8a5a32"; g.FillRect(-18, yy - 16, 30, 4);
          g.FillStyle = "#6a4424"; g.FillRect(-20, yy - 22, 4, 12);
        } else {
          g.FillStyle = "#a8784a"; g.FillRect(-18, yy - 12, 32, 9); g.FillStyle = "#c8984a"; g.FillRect(-18, yy - 12, 32, 2);
          g.FillStyle = "#c0302a"; g.FillRect(-14, yy - 10, 22, 6); g.FillStyle = "#ffffff"; for (int i = -12; i < 8; i += 5) g.FillRect(i, yy - 8, 2, 2);
          g.StrokeStyle = "#6a4424"; g.LineWidth = 2; g.BeginPath(); g.MoveTo(-14, -3); g.LineTo(-14, yy - 4); g.MoveTo(8, -3); g.LineTo(8, yy - 4); g.Stroke();
          g.FillStyle = "#ffd23f"; g.BeginPath(); g.Arc(18, yy - 14, 2.2, 0, U.TAU); g.Fill();
        }
        break;
      case "cloud":   // облако сакуры: розовые клубы, лепестки
        if (layer == "back") {
          g.FillStyle = "#f2b8d6";
          foreach (var c in CLOUD_BACK) { g.BeginPath(); g.Arc(c[0], c[1] + yy, c[2], 0, U.TAU); g.Fill(); }
          g.FillStyle = "#ffd6ea"; g.BeginPath(); g.Arc(-4, yy - 24, 5, 0, U.TAU); g.Fill();
        } else {
          g.FillStyle = "#ffc8e2";
          foreach (var c in CLOUD_FRONT) { g.BeginPath(); g.Arc(c[0], c[1] + yy, c[2], 0, U.TAU); g.Fill(); }
          g.FillStyle = "#ff8ac0";
          for (int i = 0; i < 4; i++) { double k = (t * 0.6 + i * 0.25) % 1; g.FillRect(-14 + i * 9, yy - 6 + k * 10, 2, 2); }
        }
        break;
      case "carpet":   // ковёр-самолёт: узор и кисти, волна
        if (layer != "back") break;
        for (int i = 0; i < 8; i++) {
          double x0 = -20 + i * 5, wv = Math.Sin(t * 6 + i * 0.8) * 1.6;
          g.FillStyle = i % 2 != 0 ? "#b8302a" : "#c84a2a"; g.FillRect(x0, yy - 12 + wv, 5, 7);
          g.FillStyle = "#e8c040"; g.FillRect(x0, yy - 12 + wv, 5, 1); g.FillRect(x0, yy - 6 + wv, 5, 1);
          if (i % 2 != 0) { g.FillStyle = "#3a2a6a"; g.FillRect(x0 + 2, yy - 10 + wv, 1, 3); }
        }
        g.FillStyle = "#e8c040"; foreach (double ox in new double[] { -21, 20 }) for (int k = 0; k < 3; k++) g.FillRect(ox, yy - 11 + k * 2 + Math.Sin(t * 6) * 1.6, 2, 1);
        break;
    }
    g.Restore();
  }

  // Иконка маунта для окон. В JS — canvas → dataURL (кэш); здесь — сам холст (в Unity нет DOM), null вместо ''.
  static readonly Dictionary<string, Canvas> mountIcons = new Dictionary<string, Canvas>();
  public static Canvas MountIcon(string id) {
    Canvas cached;
    if (mountIcons.TryGetValue(id, out cached)) return cached;
    MountDef d = GameData.Current.Sys.Mounts[id];
    Canvas c = GfxHost.CreateCanvas(); c.Height = 64; c.Width = 64;   // c.width = c.height = 64: сначала высота
    Ctx g = c.GetContext();
    var m = new Mount { Def = d, X = 32, Y = 56, Face = 1, WalkT = 0, Moving = false, Flash = 0 };
    if (d.Art == "sprite") {
      SpriteFrame fr = Assets.Frame(d.Sprite, "right"); if (fr == null) return null;
      double k = 58 / Math.Max(d.H * fr.W / fr.H, d.H); g.Translate(32, 60); g.Scale(k, k); m.X = 0; m.Y = 0;
    } else { g.Translate(32, 50); g.Scale(1.4, 1.4); m.X = 0; m.Y = 0; }
    DrawMount(g, m, 0, "back"); DrawMount(g, m, 0, "front");
    mountIcons[id] = c;
    return c;
  }
  // Имя как в JS (mountIconURL); возвращает холст вместо data URL.
  public static Canvas MountIconURL(string id) { return MountIcon(id); }

  public static void DrawProp(Ctx g, Prop o, double t) {
    double pulse = 1 + Math.Sin(t * 4) * 0.08;
    g.Save();
    g.Translate(o.X, o.Y);
    g.StrokeStyle = "rgba(255,207,74,0.85)"; g.LineWidth = 2;
    g.BeginPath(); g.Ellipse(0, 0, 20 * pulse, 10 * pulse, 0, 0, U.TAU); g.Stroke();
    if (U.Truthy(o.Hold) && o.HoldT > 0) {
      g.StrokeStyle = "#8dff9e"; g.LineWidth = 4;
      g.BeginPath(); g.Ellipse(0, 0, 24, 13, 0, -Math.PI / 2, -Math.PI / 2 + U.TAU * (o.HoldT / o.Hold)); g.Stroke();
    }
    if (!string.IsNullOrEmpty(o.Icon)) {   // кнопка механизма арены рисует только кольцо: сам объект — в DrawArenaObj
      g.Font = "24px \"Segoe UI Emoji\", \"Noto Color Emoji\", sans-serif";
      g.TextAlign = "center"; g.TextBaseline = "alphabetic";
      g.FillText(o.Icon, 0, -8 + Math.Sin(t * 3) * 2);
    }
    g.Restore();
  }

  public static void DrawTurret(Ctx g, Turret q, double t, GameData D) {
    string col = D.Elements[q.El].Color;
    g.Save();
    g.Translate(q.X, q.Y);
    g.FillStyle = "rgba(0,0,0,0.3)"; g.BeginPath(); g.Ellipse(0, 0, 12, 5, 0, 0, U.TAU); g.Fill();
    g.FillStyle = "#4a3768"; g.FillRect(-6, -18, 12, 18);
    g.FillStyle = col; g.ShadowColor = col; g.ShadowBlur = 12;
    g.BeginPath(); g.Arc(0, -24 + Math.Sin(t * 5) * 2, 7, 0, U.TAU); g.Fill();
    g.Restore();
  }

  // Метки врага: кольцо по эффективности текущего оружия, значок стихии, аффикс, щит.
  public static void DrawEnemyMarks(Ctx g, Enemy e, World world, double t) {
    if (e.Dead || U.Truthy(e.SpawnT) || e.Hidden) return;
    GameData D = world.D; ElementDef el = D.Elements[e.El]; string pw = world.Player.Weapon.El;
    if (el != null) {
      bool known = !e.IsBoss || U.Truthy(world.Profile.Bestiary[e.Type]);
      string eff = !known ? null : D.ElementWeakTo[e.El].Contains(pw) ? "#7dff7a" : D.ElementResists[e.El].Contains(pw) ? "#9aa4b2" : null;
      if (eff != null) {
        g.StrokeStyle = eff; g.LineWidth = 2; g.GlobalAlpha = 0.85;
        g.BeginPath(); g.Ellipse(e.X, e.Y, e.R + 7, (e.R + 7) * 0.5, 0, 0, U.TAU); g.Stroke();
        g.GlobalAlpha = 1;
      }
      double bx = e.X - (e.R + 9), by = e.Y - e.H - 2;
      g.FillStyle = el.Color; g.StrokeStyle = "#1a1228"; g.LineWidth = 1.5;
      g.BeginPath(); g.Arc(bx, by, 6, 0, U.TAU); g.Fill(); g.Stroke();
      g.FillStyle = "#1a1228"; g.Font = "bold 8px sans-serif"; g.TextAlign = "center"; g.TextBaseline = "middle";
      g.FillText(string.IsNullOrEmpty(el.Name) ? "undefined" : el.Name.Substring(0, 1), bx, by + 0.5);
    }
    if (!string.IsNullOrEmpty(e.Affix)) {
      AffixDef A = D.Sys.Affixes[e.Affix];
      g.Font = "13px \"Segoe UI Emoji\", \"Noto Color Emoji\", sans-serif"; g.TextAlign = "center"; g.TextBaseline = "middle";
      g.FillText(A.Icon, e.X + e.R + 9, e.Y - e.H - 2);
      g.StrokeStyle = A.Color; g.LineWidth = 1.5; g.GlobalAlpha = 0.5 + Math.Sin(t * 5) * 0.2;
      g.BeginPath(); g.Ellipse(e.X, e.Y, e.R + 12, (e.R + 12) * 0.5, 0, 0, U.TAU); g.Stroke();
      g.GlobalAlpha = 1;
    }
    if (e.ShieldHp > 0) {
      double w = Math.Max(26, e.R * 2.4), x = e.X - w / 2, y = e.Y - e.H - 12;
      g.FillStyle = "#0009"; g.FillRect(x, y, w, 3);
      g.FillStyle = "#6fd3ff"; g.FillRect(x, y, w * e.ShieldHp / e.ShieldMax, 3);
    }
    if (e.TauntT > 0) { g.Font = "13px sans-serif"; g.TextAlign = "center"; g.FillStyle = "#c9b6ff"; g.FillText("!", e.X, e.Y - e.H - 16); }
  }

  // Над героем: щит питомца и несомый ящик; восклицательный знак над доской заданий.
  public static void DrawHeroMarks(Ctx g, Hero h, double t) {
    if (h.ShieldHp > 0) {
      g.StrokeStyle = "rgba(185,167,255,0.9)"; g.LineWidth = 2;
      g.BeginPath(); g.Ellipse(h.X, h.Y - 24, 20, 30, 0, 0, U.TAU); g.Stroke();
    }
    if (h.Carry) { g.Font = "20px \"Segoe UI Emoji\", sans-serif"; g.TextAlign = "center"; g.TextBaseline = "alphabetic"; g.FillText("📦", h.X, h.Y - h.H - 6); }
    if (h.SwapT > 0) { g.Font = "16px sans-serif"; g.TextAlign = "center"; g.FillStyle = "#ffcf4a"; g.FillText("⇄", h.X, h.Y - h.H - 6 + Math.Sin(t * 10)); }
    // статусы от врагов: горение, яд, замедление, шок, проклятие — значки над головой
    StatusBag st = h.Status ?? new StatusBag();
    var icons = new List<string>();
    if (st.Burn > 0) icons.Add("🔥"); if (st.Poison > 0) icons.Add("☠"); if (st.Slow > 0) icons.Add("🐌");
    if (st.Shock > 0) icons.Add("⚡"); if (st.Curse > 0) icons.Add("🌀");
    if (icons.Count > 0) {
      g.Font = "11px \"Segoe UI Emoji\", sans-serif"; g.TextAlign = "center"; g.TextBaseline = "alphabetic";
      for (int i = 0; i < icons.Count; i++) g.FillText(icons[i], h.X + (i - (icons.Count - 1) / 2.0) * 12, h.Y - h.H - 12 + Math.Sin(t * 6 + i) * 1.5);
    }
  }
  public static void DrawNpcMark(Ctx g, Npc n, double t, bool active) {
    if (!n.Mark) return;
    DrawBang(g, n.X, n.Y - 66, t, active ? "#9aa4b2" : "#ffcf4a");
  }
  // Жёлтый «!» над тем, к чему стоит подойти (задание, нетронутая станция данжа); y — низ знака.
  public static void DrawBang(Ctx g, double x, double y, double t, string color = null) {
    g.Font = "bold 22px sans-serif"; g.TextAlign = "center"; g.TextBaseline = "alphabetic";
    g.FillStyle = color ?? "#ffcf4a"; g.StrokeStyle = "#1a1228"; g.LineWidth = 3;
    double yy = y + Math.Sin(t * 3) * 3;
    g.StrokeText("!", x, yy); g.FillText("!", x, yy);
  }

  // Тайник разлома: заметен с питомцем «Лунный лис».
  public static void DrawStashHint(Ctx g, Chest c, double t) {
    g.StrokeStyle = "rgba(201,182,255," + Js.Str(0.5 + Math.Sin(t * 5) * 0.4) + ")"; g.LineWidth = 3;
    g.BeginPath(); g.Ellipse(c.X, c.Y, 26, 13, 0, 0, U.TAU); g.Stroke();
  }

  // Щит у врагов рядом с кобольдом-щитоносцем.
  public static void DrawShieldMark(Ctx g, Enemy e, double t) {
    g.Save(); g.GlobalAlpha = 0.35 + Math.Sin(t * 4 + e.X) * 0.1; g.StrokeStyle = "#7ac8ff"; g.LineWidth = 2;
    g.BeginPath(); g.Ellipse(e.X, e.Y - e.H * 0.45, e.R * 1.6, e.H * 0.6, 0, 0, U.TAU); g.Stroke(); g.Restore();
  }
}

}
