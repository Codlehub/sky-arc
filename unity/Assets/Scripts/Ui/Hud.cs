// HUD боя и хаба поверх мира: медальон героя, броня, здоровье, энергия, монеты, мини-карта, цель, босс,
// кнопки действий, подсказка, заряд, сообщения, баннер, находки, джойстик. Порт разметки index.html и стилей css/theme.css;
// данные приходят готовыми в HudState (их собирает игра из мира и профиля, как ui.frame в src/ui/ui.js).
using System;
using System.Collections.Generic;
using SkyArc.Gfx;
using static SkyArc.Core.I18n;

namespace SkyArc.Ui {

public sealed class PartyMember { public string Name; public double Frac; public bool Down; public IImage Portrait; }

public sealed class HudState {
  public string Scene = "hub";   // hub | dungeon
  public double Hp, MaxHp = 1, Armor, MaxArmor, Stamina, StaminaMax = 100, XpFrac;
  public int Level = 1;
  public string Name = "";
  public IImage Portrait;
  public double Coins, Zcoins, Shards;
  public bool ShowShards;
  public string Title = "", Sub = "", Progress = "", Weather = "";
  public bool SubGuide, SubDown;        // строка обучения; «Вы упали»
  public bool BossFight;                // бой с боссом: верх экрана — только ему, сообщения и Sub — слева внизу
  public string BossName, BossInfo;     // BossName == null — полосы босса нет
  public double BossFrac;
  public IImage SkillIcon, UltIcon, WeaponIcon, NextWeaponIcon, UseIcon;
  public string SkillGlyph = "✦", UltGlyph = "✪";
  public double SkillCdFrac, UltCdFrac, UltFill, PotionCdFrac, SwapCdFrac;
  public string SkillSec = "", UltSec = "";
  public bool HasSkill, SkillReady, UltReady, DodgeDim, SwapDim;
  public int Potions;
  public double ChargeFrac = -1;        // < 0 — шкалы заряда нет
  public bool ChargeFull;
  public string Prompt;                 // null — подсказки нет
  public string PromptSub, PromptDelta, PromptTail;   // вторая строка (оружие на полу): «ATK n», разница с оружием в руках (+3 / −2) цветом, остальное
  public double HoldFrac;
  public readonly List<PartyMember> Party = new List<PartyMember>();
  public IImage Minimap;                // готовая картинка мини-карты
  // кнопки меню, открытые игроку (хаб раскрывается по мере прогресса — SA.Guide), и подсвеченная кнопка обучения
  public bool MenuHeroes = true, MenuPets = true, MenuQuests = true, MenuElements = true, Zpill = true;
  public string GuideBtn;               // atk | dodge | skill | ult | swap | pot | joy
}

public sealed class HudInput {
  public double MoveX, MoveY;
  public bool AttackHeld, AttackPress, Skill, Ult, Potion, Dodge, Swap, Pause, Interact;
  public string Menu;              // нажата кнопка меню: hero | pets | quests | elements | zshop
  public double[] AimDir;               // направление перетаскивания кнопки атаки
  public double? ClickX, ClickY;        // касание по миру (в точках экрана)
  public bool JoyActive;
}

public sealed partial class Hud {
  readonly Kit K;
  public bool Touch;           // сенсорный экран: подписи клавиш скрыты
  public bool BigMap;
  public double JoyScale = 1;
  public double BtnScale = 1;   // размер кнопок боя (settings.btnScale, Настройки → Интерфейс): от правого нижнего угла

  // плавные «следы урона» (CSS-переход в веб-версии: 0,6 с с задержкой 0,35 с)
  double hpGhost = 1, arGhost = 1, hpShown = 1, arShown = 1, hpDelay, arDelay, plateShake;
  double time;

  // очередь сообщений и баннер
  readonly List<string> msgQ = new List<string>();
  string msgNow; double msgT, msgFade; bool msgOut;
  string bannerText, bannerSub; bool bannerBoss; double bannerT;
  // подсказки боя с боссом: слева внизу, над джойстиком, до трёх сразу (вместе со строкой цели)
  sealed class Hint { public string Text, Font; public double T, Fade, W, H, Lh, MaxW; public bool Out; public List<string> Lines; }
  readonly List<Hint> low = new List<Hint>();
  Hint goal;
  double vitR, vitB, coinsL, miniL, bossB;   // границы шкал героя, монет, мини-карты и полосы босса в этом кадре
  bool Phone { get { return Touch && K.Vh < 600; } }   // телефон: по высоте всегда 540 точек (SkyArcView.Fit), планшет — больше
  sealed class Pick { public IImage Icon; public string Text, Color; public bool Temp; public double T; }
  readonly List<Pick> picks = new List<Pick>();

  // джойстик
  int joyId = int.MinValue; double joyOx, joyOy, joyX, joyY;

  public Hud(Kit kit) { K = kit; }

  public void ArmorHit() { plateShake = 0.25; }
  public bool BannerActive { get { return bannerT > 0; } }

  public bool Quiet;      // снимки магазина: без всплывающих сообщений
  public void Toast(string text, bool first = false) {   // first — вне очереди (фаза босса)
    if (string.IsNullOrEmpty(text) || Quiet) return;
    if (msgNow == text || msgQ.Contains(text) || low.Exists((h) => h.Text == text)) return;
    if (first) msgQ.Insert(0, text); else msgQ.Add(text);
    if (msgQ.Count > 5) msgQ.RemoveRange(first ? 5 : 0, msgQ.Count - 5);
  }
  public void Banner(string text, string sub, bool boss) { bannerText = text; bannerSub = sub; bannerBoss = boss; bannerT = 2.3; }
  public void HideBanner() { bannerT = 0; bannerText = null; }
  public void Pickup(IImage icon, string text, string color, bool temp) {
    picks.Add(new Pick { Icon = icon, Text = text, Color = color ?? "#ffffff", Temp = temp, T = 2.6 });
    while (picks.Count > 5) picks.RemoveAt(0);
  }

  // Кадр HUD: рисует и возвращает нажатия. Указатели — в K.Ptrs (точки экрана).
  public static Action<string> Prof;   // замер по частям HUD (проверки); обычно null
  static void P(string part) { if (Prof != null) Prof(part); }
  public HudInput Frame(HudState s, double dt) {
    time += dt;
    var g = K.G;
    var inp = new HudInput();
    Ease(s, dt);
    Vitals(s); P("шкалы");
    Party(s); P("пати");
    TopRight(s, inp); P("справа вверху");
    TopCenter(s); P("по центру");
    Actions(s, inp); P("кнопки боя");
    PromptAndCharge(s); P("подсказка");
    Pickups(s, dt);
    Hints(s, dt);
    if (!s.BossFight) Messages(dt);
    BannerDraw(dt); P("сообщения");
    Joystick(inp); P("джойстик");
    g.GlobalAlpha = 1;
    return inp;
  }

  void Ease(HudState s, double dt) {
    double hp = s.MaxHp > 0 ? Math.Max(0, s.Hp) / s.MaxHp : 0, ar = s.MaxArmor > 0 ? s.Armor / s.MaxArmor : 0;
    hpShown += (hp - hpShown) * Math.Min(1, dt / 0.12 * 2.2); arShown += (ar - arShown) * Math.Min(1, dt / 0.12 * 2.2);
    if (hp < hpGhost) { hpDelay += dt; if (hpDelay > 0.35) hpGhost += (hp - hpGhost) * Math.Min(1, dt / 0.6 * 3); } else { hpGhost = hp; hpDelay = 0; }
    if (ar < arGhost) { arDelay += dt; if (arDelay > 0.35) arGhost += (ar - arGhost) * Math.Min(1, dt / 0.6 * 3); } else { arGhost = ar; arDelay = 0; }
    if (plateShake > 0) plateShake -= dt;
  }

  // ---------- медальон и шкалы ----------
  void Vitals(HudState s) {
    var g = K.G;
    double mx = 10, my = 17, ms = 58;
    double cx = mx + ms / 2, cy = my + ms / 2;
    // лента со шкалами (выходит из-под медальона, правый край скошен)
    int plates = s.MaxArmor > 0 ? Math.Max(3, Math.Min(10, (int)Math.Round(s.MaxArmor / 10))) : 0;
    double rx = mx + ms - 16, rw = 24 + 3 + 158 + 34 + 24, rows = plates > 0 ? 3 : 2;
    double rh = Math.Max(52, 12 + 8 * (plates > 0 ? 1 : 0) + 15 + 17 + 4 * (rows - 1));
    double ry = cy - rh / 2;
    vitR = rx + rw; vitB = Math.Max(ry + rh, my + ms) + 5;
    g.Save();
    g.FillStyle = "rgba(0,0,0,0.44)";   // тень ленты (drop-shadow 0 3px)
    g.BeginPath(); g.MoveTo(rx, ry + 3); g.LineTo(rx + rw, ry + 3); g.LineTo(rx + rw - 14, ry + rh + 3); g.LineTo(rx, ry + rh + 3); g.ClosePath(); g.Fill();
    var rib = g.CreateLinearGradient(rx, 0, rx + rw, 0); rib.AddColorStop(0, "rgba(31,20,12,0.95)"); rib.AddColorStop(0.7, "rgba(31,20,12,0.95)"); rib.AddColorStop(1, "rgba(31,20,12,0.7)");
    g.FillStyle = rib;
    g.BeginPath(); g.MoveTo(rx, ry); g.LineTo(rx + rw, ry); g.LineTo(rx + rw - 14, ry + rh); g.LineTo(rx, ry + rh); g.ClosePath(); g.Fill();
    g.Restore();
    double x0 = rx + 24, y = ry + (rh - (plates > 0 ? 8 + 4 : 0) - 15 - 4 - 15) / 2;
    // броня — пластины
    if (plates > 0) {
      double shake = plateShake > 0 ? Math.Sin(time * 90) * 2 : 0;
      SkewBar(x0 + 3 + shake, y, 112, 8, "#4a3f3a", arGhost, arShown, ArBands, ArStops, plates);
      K.Label(Js.Str(Math.Floor(s.Armor)), x0 + 3 + 112 + 10, y + 4, K.Pix(10), "#dfe4ec", "left", "middle", "#000000");
      y += 8 + 4;
    }
    // здоровье
    bool low = s.Hp > 0 && s.Hp < s.MaxHp * 0.3;
    double pulse = low ? 0.75 + 0.25 * Math.Sin(time * Math.PI * 4) : 1;
    g.GlobalAlpha = 1;
    SkewBar(x0 + 3, y, 158, 15, "#3d1a18", hpGhost, hpShown * 1, HpBands, HpStops, 0, low ? pulse : 1);
    K.Label(Js.Str(Math.Max(0, Math.Ceiling(s.Hp))) + "/" + Js.Str(s.MaxHp), x0 + 3 + 158 - 9, y + 8, K.Pix(10), "#ffffff", "right", "middle", "#000000");
    y += 15 + 4;
    // энергия — четыре кристалла
    double per = s.StaminaMax / 4, px = x0 + 6 + 6;
    for (int i = 0; i < 4; i++) {
      double f = Math.Max(0, Math.Min(1, (s.Stamina - i * per) / per));
      Pip(px + i * (9 * 1.414 + 8 - 4), y + 7.5, f);
    }
    K.Label(Js.Str(Math.Floor(s.Stamina)), px + 4 * (9 * 1.414 + 4) + 4, y + 8, K.Pix(10), "#9fd0ff", "left", "middle", "#000000");
    // медальон: кольцо опыта, портрет, уровень
    g.FillStyle = Kit.Wd0; g.BeginPath(); g.Arc(cx, cy, ms / 2 + 2, 0, Math.PI * 2); g.Fill();
    g.FillStyle = "#3a2a1c"; g.BeginPath(); g.Arc(cx, cy, ms / 2, 0, Math.PI * 2); g.Fill();
    if (s.XpFrac > 0) {
      g.FillStyle = "#c79bff"; g.BeginPath(); g.MoveTo(cx, cy);
      g.Arc(cx, cy, ms / 2, -Math.PI / 2, -Math.PI / 2 + Math.PI * 2 * Math.Min(1, s.XpFrac)); g.ClosePath(); g.Fill();
    }
    double pr = ms / 2 - 4;
    var bg = g.CreateRadialGradient(cx, cy - pr * 0.4, 0, cx, cy - pr * 0.4, pr * 1.5);
    bg.AddColorStop(0, "#7a5638"); bg.AddColorStop(1, "#2a1c12");
    g.FillStyle = bg; g.BeginPath(); g.Arc(cx, cy, pr, 0, Math.PI * 2); g.Fill();
    if (s.Portrait != null && s.Portrait.Width > 0) {
      g.Save(); g.BeginPath(); g.Arc(cx, cy, pr, 0, Math.PI * 2); g.Clip();
      // как object-fit: cover в рамке шириной 2r и высотой 3r, прижато к верху
      double bw = pr * 2, bh = pr * 3, k = Math.Max(bw / s.Portrait.Width, bh / s.Portrait.Height);
      double iw = s.Portrait.Width * k, ih = s.Portrait.Height * k;
      g.DrawImage(s.Portrait, cx - iw / 2, cy - pr, iw, ih);
      g.Restore();
    }
    g.StrokeStyle = Kit.Wd0; g.LineWidth = 2; g.BeginPath(); g.Arc(cx, cy, pr - 1, 0, Math.PI * 2); g.Stroke();
    string lv = s.Level.ToString();
    double bw2 = Math.Max(22, K.Measure(lv, K.Pix(11)) + 8), bx = mx + ms + 5 - bw2, by = my + ms + 3 - 19;
    RoundRect(bx - 2, by - 2, bw2 + 4, 23, 11, Kit.Wd0); RoundRect(bx, by, bw2, 19, 10, "#6a48a8");
    g.FillStyle = "rgba(255,255,255,0.19)"; g.FillRect(bx + 4, by, bw2 - 8, 2);
    K.Label(lv, bx + bw2 / 2, by + 10, K.Pix(11), "#ffffff", "center", "middle");
    // имя героя — табличка над лентой (на узком экране скрыта)
    if (K.Vw >= 700 && !string.IsNullOrEmpty(s.Name)) {
      string f = K.Hand(12, 700);
      double nw = K.Measure(s.Name, f) + 17, nx = mx + 60, ny = my - 10;
      g.FillStyle = Kit.Wd0; g.FillRect(nx, ny, nw, 16);
      K.Label(s.Name, nx + 8, ny + 8, f, Kit.Tan2, "left", "middle");
    }
  }

  void RoundRect(double x, double y, double w, double h, double r, string color) {
    var g = K.G;
    r = Math.Min(r, Math.Min(w, h) / 2);
    g.FillStyle = color; g.BeginPath();
    g.MoveTo(x + r, y); g.LineTo(x + w - r, y); g.Arc(x + w - r, y + r, r, -Math.PI / 2, 0); g.LineTo(x + w, y + h - r); g.Arc(x + w - r, y + h - r, r, 0, Math.PI / 2);
    g.LineTo(x + r, y + h); g.Arc(x + r, y + h - r, r, Math.PI / 2, Math.PI); g.LineTo(x, y + r); g.Arc(x + r, y + r, r, Math.PI, Math.PI * 1.5); g.ClosePath(); g.Fill();
  }

  // Скошенная шкала (skewX −20°): фон, след урона, заливка полосами, разделители пластин, тёмный контур.
  static readonly string[] ArBands = { "#f3f6fa", "#a7aebb", "#6f7684" }, HpBands = { "#ff9d84", "#e8383b", "#a01a26" };
  static readonly double[] ArStops = { 0.35, 0.72 }, HpStops = { 0.26, 0.74 };
  void SkewBar(double x, double y, double w, double h, string back, double ghost, double val, string[] bands, double[] stops, int plates, double alpha = 1) {
    var g = K.G;
    g.Save();
    g.Translate(x + w / 2, y + h / 2); g.Transform(1, 0, -0.364, 1, 0, 0); g.Translate(-w / 2, -h / 2);
    g.FillStyle = Kit.Wd0; g.FillRect(-2, -2, w + 4, h + 4);
    g.FillStyle = back; g.FillRect(0, 0, w, h);
    double gw = w * Math.Max(0, Math.Min(1, ghost)), vw = w * Math.Max(0, Math.Min(1, val));
    if (gw > vw) { g.GlobalAlpha = 0.85; g.FillStyle = "#fff4c8"; g.FillRect(0, 0, gw, h); g.GlobalAlpha = 1; }
    if (vw > 0) {
      g.GlobalAlpha = alpha;
      g.FillStyle = bands[0]; g.FillRect(0, 0, vw, h * stops[0]);
      g.FillStyle = bands[1]; g.FillRect(0, h * stops[0], vw, h * (stops[1] - stops[0]));
      g.FillStyle = bands[2]; g.FillRect(0, h * stops[1], vw, h * (1 - stops[1]));
      g.GlobalAlpha = 1;
    }
    if (plates > 1) { g.FillStyle = Kit.Wd0; for (int i = 1; i < plates; i++) g.FillRect(w * i / plates - 1, 0, 2, h); }
    g.Restore();
  }

  void Pip(double cx, double cy, double f) {
    var g = K.G;
    double r = 9 / 1.414 + 0.0;   // ромб из квадрата 9×9, повёрнутого на 45°
    r = 6.4;
    g.FillStyle = Kit.Wd0; g.BeginPath(); g.MoveTo(cx, cy - r - 2.8); g.LineTo(cx + r + 2.8, cy); g.LineTo(cx, cy + r + 2.8); g.LineTo(cx - r - 2.8, cy); g.ClosePath(); g.Fill();
    g.FillStyle = "#18243a"; g.BeginPath(); g.MoveTo(cx, cy - r); g.LineTo(cx + r, cy); g.LineTo(cx, cy + r); g.LineTo(cx - r, cy); g.ClosePath(); g.Fill();
    if (f <= 0) return;
    g.Save();
    g.BeginPath(); g.MoveTo(cx, cy - r); g.LineTo(cx + r, cy); g.LineTo(cx, cy + r); g.LineTo(cx - r, cy); g.ClosePath(); g.Clip();
    if (f >= 0.999) {
      var gr = g.CreateLinearGradient(cx + r, cy + r, cx - r, cy - r); gr.AddColorStop(0, "#2f7fe0"); gr.AddColorStop(1, "#a8dcff");
      g.FillStyle = gr; g.FillRect(cx - r, cy - r, r * 2, r * 2);
    } else { g.FillStyle = "#58b4ff"; g.FillRect(cx - r, cy + r - 2 * r * f, r * 2, 2 * r * f); }
    g.Restore();
    if (f >= 0.999) {
      g.Save(); g.ShadowColor = "rgba(88,180,255,0.8)"; g.ShadowBlur = 7; g.StrokeStyle = "rgba(255,255,255,0.44)"; g.LineWidth = 1;
      g.BeginPath(); g.MoveTo(cx, cy - r + 0.5); g.LineTo(cx + r - 0.5, cy); g.LineTo(cx, cy + r - 0.5); g.LineTo(cx - r + 0.5, cy); g.ClosePath(); g.Stroke(); g.Restore();
    }
  }

  void Party(HudState s) {
    double y = 17 + 58 + 14;
    if (s.BossFight && Phone) { PartyRow(s, y); return; }
    foreach (var m in s.Party) {
      var g = K.G;
      double x = 10, w = 150, h = 30;
      g.GlobalAlpha = m.Down ? 0.55 : 1;
      K.Rect(new Box(x - 2, y - 2, w + 4, h + 4), Kit.Wd0); K.Rect(new Box(x, y, w, h), "rgba(31,20,12,0.85)");
      if (m.Portrait != null && m.Portrait.Width > 0) { double k = 26.0 / Math.Max(m.Portrait.Width, m.Portrait.Height); g.DrawImage(m.Portrait, x + 2 + (26 - m.Portrait.Width * k) / 2, y + 2, m.Portrait.Width * k, m.Portrait.Height * k); }
      K.Label(m.Name + (m.Down ? T(" — упал") : ""), x + 32, y + 9, K.Hand(12, 700), Kit.Tan2, "left", "middle");
      K.Rect(new Box(x + 32, y + 18, w - 38, 6), "#3d1a18"); K.Rect(new Box(x + 32, y + 18, (w - 38) * Math.Max(0, Math.Min(1, m.Frac)), 6), "#e8383b");
      g.GlobalAlpha = 1;
      y += h + 8;
    }
    if (s.Party.Count > 0) vitB = y - 6;
  }
  // Бой с боссом на телефоне: отряд — в один ряд (портрет и здоровье), чтобы под ним поместились подсказки.
  void PartyRow(HudState s, double y) {
    double x = 10, w = 38, h = 38;
    foreach (var m in s.Party) {
      var g = K.G;
      g.GlobalAlpha = m.Down ? 0.55 : 1;
      K.Rect(new Box(x - 2, y - 2, w + 4, h + 4), Kit.Wd0); K.Rect(new Box(x, y, w, h), "rgba(31,20,12,0.85)");
      if (m.Portrait != null && m.Portrait.Width > 0) { double k = 26.0 / Math.Max(m.Portrait.Width, m.Portrait.Height); g.DrawImage(m.Portrait, x + (w - m.Portrait.Width * k) / 2, y + 2, m.Portrait.Width * k, m.Portrait.Height * k); }
      K.Rect(new Box(x + 3, y + 30, w - 6, 5), "#3d1a18"); K.Rect(new Box(x + 3, y + 30, (w - 6) * Math.Max(0, Math.Min(1, m.Frac)), 5), "#e8383b");
      g.GlobalAlpha = 1;
      x += w + 8;
    }
    if (s.Party.Count > 0) vitB = y + h + 2;
  }

  // ---------- справа сверху ----------
  void TopRight(HudState s, HudInput inp) {
    var g = K.G;
    double right = K.Vw - 10, y = 8;
    // пауза
    var pb = new Box(right - 34, y, 34, 34);
    bool pd = K.Down("pause");
    K.Rect(new Box(pb.X - 2, pb.Y - 2 + (pd ? 1 : 0), 38, 38), Kit.Wd0); K.Rect(new Box(pb.X, pb.Y + (pd ? 1 : 0), 34, 34), Kit.Tan);
    K.Rect(new Box(pb.X, pb.B - 3 + (pd ? 1 : 0), 34, 3), "#8a6440"); K.Rect(new Box(pb.X, pb.Y + (pd ? 1 : 0), 34, 2), Kit.Tan2);
    K.Rect(new Box(pb.Cx - 7, pb.Cy - 8 + (pd ? 1 : 0), 6, 16), Kit.Wd1); K.Rect(new Box(pb.Cx + 1, pb.Cy - 8 + (pd ? 1 : 0), 6, 16), Kit.Wd1);
    if (K.Click("pause", pb)) inp.Pause = true;
    double x = pb.X - 8;
    // осколки (Бездна)
    if (s.ShowShards) {
      string t = "◆ " + Js.Str(s.Shards); double w = K.Measure(t, K.Pix(13));
      K.Label(t, x - w, y + 17, K.Pix(13), "#c9b6ff", "left", "middle", "#000000");
      x -= w + 10;
    }
    // zCoin
    string zt = "zC " + Js.Str(s.Zcoins); double zw = K.Measure(zt, K.Pix(12)) + 18 + 22;
    var zb = new Box(x - zw, y + 2, zw, 30);
    K.Rect(new Box(zb.X - 2, zb.Y - 2, zb.W + 4, 34), "rgba(0,0,0,0.53)"); K.Rect(zb, "rgba(0,0,0,0.67)");
    K.Label(zt, zb.X + 9, zb.Cy, K.Pix(12), "#d9b8ff", "left", "middle");
    x = zb.X - 8;
    // монеты
    string ct = Js.Str(s.Coins); double cw = K.Measure(ct, K.Pix(16)) + 4 + 22 + 7 + 12;
    var cb = new Box(x - cw, y + 2, cw, 30);
    K.Rect(new Box(cb.X - 2, cb.Y - 2, cb.W + 4, 34), "rgba(0,0,0,0.53)"); K.Rect(cb, "rgba(0,0,0,0.67)");
    coinsL = cb.X - 2;
    Coin(cb.X + 4 + 11, cb.Cy, 10);
    K.Label(ct, cb.X + 4 + 22 + 7, cb.Cy, K.Pix(16), "#ffffff", "left", "middle");
    // мини-карта
    double mw = BigMap ? Math.Min(560, K.Vw * 0.7) : 176, mh = BigMap ? Math.Min(380, K.Vh * 0.6) : 120;
    var mb = new Box(right - mw, y + 34 + 6, mw, mh);
    miniL = mb.X - 2;
    K.Rect(new Box(mb.X - 2, mb.Y - 2, mw + 4, mh + 4), "rgba(0,0,0,0.53)");
    K.Rect(mb, BigMap ? "rgba(5,4,10,0.9)" : "rgba(5,4,10,0.6)");
    if (s.Minimap != null) { g.ImageSmoothingEnabled = false; g.DrawImage(s.Minimap, mb.X, mb.Y, mw, mh); g.ImageSmoothingEnabled = true; }
    if (K.Click("minimap", mb)) BigMap = !BigMap;
    // кнопки меню под мини-картой: в хабе — герои, питомцы, задания; стихии — всегда
    {
      var all = s.Scene == "hub" ? new[] { "hero", "pets", "quests", "elements" } : new[] { "elements" };
      var keys = new List<string>();
      foreach (var k in all) if ((k == "hero" && s.MenuHeroes) || (k == "pets" && s.MenuPets) || (k == "quests" && s.MenuQuests) || (k == "elements" && s.MenuElements)) keys.Add(k);
      var glyph = new Dictionary<string, string> { { "hero", "☆" }, { "pets", "❤" }, { "quests", "✉" }, { "elements", "❉" } };
      var hk = new Dictionary<string, string> { { "hero", "H" }, { "pets", "P" }, { "quests", "L" }, { "elements", "K" } };
      double bx = right - keys.Count * 44 + 6, by = mb.B + 28;
      foreach (var k in keys) {
        var b = new Box(bx, by, 38, 38);
        bool d = K.Down("menu_" + k);
        K.Rect(new Box(b.X - 2, b.Y - 2 + (d ? 1 : 0), 42, 42), Kit.Wd0); K.Rect(new Box(b.X, b.Y + (d ? 1 : 0), 38, 38), Kit.Wd2); K.Border(new Box(b.X, b.Y + (d ? 1 : 0), 38, 38), 2, Kit.Wd3);
        K.Label(glyph[k], b.Cx, b.Cy + (d ? 1 : 0), K.Hand(19, 600), Kit.Tan2, "center", "middle");
        if (!Touch) K.Label(hk[k], b.R - 3, b.B - 2, K.Pix(9), Kit.Tan2, "right", "bottom");
        if (K.Click("menu_" + k, b)) inp.Menu = k;
        bx += 44;
      }
      // «+» у zCoin — магазин zCoin
      var zplus = new Box(zb.R - 26, zb.Y + 4, 22, 22);
      K.Rect(zplus, Kit.Tan); K.Label("+", zplus.Cx, zplus.Cy, K.Hand(16, 700), Kit.Wd0, "center", "middle");
      if (s.Zpill && K.Click("zshop", zplus)) inp.Menu = "zshop";
    }
    double ty = mb.B + 3;
    if (!string.IsNullOrEmpty(s.Progress)) { K.Label(s.Progress, right - 2, ty, K.Pix(15), "#ffffff", "right", "top", "#000000", 2); ty += 20; }
    if (!string.IsNullOrEmpty(s.Weather) && s.Scene == "dungeon") K.Label(s.Weather, right - 2, ty, K.Hand(13, 600), "#cfe6ff", "right", "top", "#000000");
  }

  void Coin(double cx, double cy, double r) {
    var g = K.G;
    g.FillStyle = "#7a4e10"; g.BeginPath(); g.Arc(cx, cy, r, 0, Math.PI * 2); g.Fill();
    g.FillStyle = "#ffcf4a"; g.BeginPath(); g.Arc(cx, cy, r - 2, 0, Math.PI * 2); g.Fill();
    g.FillStyle = "#fff1a8"; g.BeginPath(); g.Arc(cx - 2, cy - 2, r * 0.35, 0, Math.PI * 2); g.Fill();
    g.StrokeStyle = "#b07a18"; g.LineWidth = 1.5; g.BeginPath(); g.Arc(cx, cy, r * 0.55, 0, Math.PI * 2); g.Stroke();
  }

  // ---------- сверху по центру ----------
  void TopCenter(HudState s) {
    bossB = 0;
    if (s.BossFight) { BossTop(s); return; }
    double cx = K.Vw / 2, y = 6;
    if (!string.IsNullOrEmpty(s.Title)) { K.Label(s.Title, cx, y, K.Pix(15), "#ffffff", "center", "top", "#000000", 2); y += 22; }
    if (!string.IsNullOrEmpty(s.Sub)) {
      string f = K.Hand(16, 500);
      double maxW = Math.Min(560, K.Vw - 520 > 260 ? K.Vw - 520 : K.Vw * 0.5);
      var lines = K.Wrap(s.Sub, f, maxW);
      if (s.SubGuide) {
        double w = 0; foreach (var l in lines) w = Math.Max(w, K.Measure(l, f));
        var b = new Box(cx - w / 2 - 12, y - 2, w + 24, lines.Count * 20 + 8);
        K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "rgba(31,20,12,0.92)"); K.Border(b, 2, Kit.Gold);
        y += 2;
      }
      foreach (var l in new List<string>(lines)) { K.Label(l, cx, y, f, "#f3e6d2", "center", "top", "#000000"); y += 20; }
      y += 4;
    }
    if (s.BossName != null) {
      double w = Math.Min(420, K.Vw * 0.42);
      K.Label(s.BossName, cx, y + 2, K.Pix(14), "#ffb3b3", "center", "top", "#000000", 2);
      var bb = new Box(cx - w / 2, y + 26, w, 16);
      K.Rect(new Box(bb.X - 6, bb.Y - 6, bb.W + 12, bb.H + 12), Kit.Wd0); K.Rect(new Box(bb.X - 4, bb.Y - 4, bb.W + 8, bb.H + 8), Kit.Tan);
      K.Rect(new Box(bb.X - 2, bb.Y - 2, bb.W + 4, bb.H + 4), Kit.Wd0); K.Rect(bb, "#2a0d10");
      double fw = w * Math.Max(0, Math.Min(1, s.BossFrac));
      K.Rect(new Box(bb.X, bb.Y, fw, 16 * 0.3), "#ff7070"); K.Rect(new Box(bb.X, bb.Y + 16 * 0.3, fw, 16 * 0.48), "#e0303a"); K.Rect(new Box(bb.X, bb.Y + 16 * 0.78, fw, 16 * 0.22), "#a01822");
      if (!string.IsNullOrEmpty(s.BossInfo)) K.Para(s.BossInfo, cx - w / 2 - 40, bb.B + 10, w + 80, K.Hand(15, 500), 18, "#f3e6d2", "center", "#000000");
    }
  }

  // Бой с боссом: сверху только его имя, здоровье и слабость — между шкалами героя и монетами; на телефоне мельче.
  void BossTop(HudState s) {
    if (s.BossName == null) return;
    bool ph = Phone;
    string fn = K.Pix(ph ? 12 : 14), fi = K.Hand(ph ? 13 : 15, 500);
    double cx = K.Vw / 2, y = 6, nameH = ph ? 22 : 26, h = ph ? 11 : 16, lh = Math.Max(ph ? 16 : 18, Math.Ceiling((ph ? 13 : 15) * K.Fs * 1.2));
    double left = cx - vitR, room = 2 * (Math.Min(left, coinsL - cx) - 14);   // свободная ширина в ряду монет
    if (room < Math.Max(240, K.Measure(s.BossName, fn))) { y = 46; room = 2 * (Math.Min(left, miniL - cx) - 14); }   // тесно (много монет) — под ними
    double w = Math.Max(120, Math.Min(room, Math.Min(420, K.Vw * 0.42)));
    K.Label(s.BossName, cx, y + 2, fn, "#ffb3b3", "center", "top", "#000000", 2);
    var bb = new Box(cx - w / 2, y + nameH, w, h);
    K.Rect(new Box(bb.X - 6, bb.Y - 6, bb.W + 12, bb.H + 12), Kit.Wd0); K.Rect(new Box(bb.X - 4, bb.Y - 4, bb.W + 8, bb.H + 8), Kit.Tan);
    K.Rect(new Box(bb.X - 2, bb.Y - 2, bb.W + 4, bb.H + 4), Kit.Wd0); K.Rect(bb, "#2a0d10");
    double fw = w * Math.Max(0, Math.Min(1, s.BossFrac));
    K.Rect(new Box(bb.X, bb.Y, fw, h * 0.3), "#ff7070"); K.Rect(new Box(bb.X, bb.Y + h * 0.3, fw, h * 0.48), "#e0303a"); K.Rect(new Box(bb.X, bb.Y + h * 0.78, fw, h * 0.22), "#a01822");
    bossB = bb.B + 6;
    if (string.IsNullOrEmpty(s.BossInfo)) return;
    double iw = Math.Max(120, Math.Min(w + 80, 2 * (Math.Min(left, miniL - cx) - 8)));
    bossB = bb.B + 9 + K.Para(s.BossInfo, cx - iw / 2, bb.B + 9, iw, fi, lh, "#f3e6d2", "center", "#000000");
  }

  // ---------- кнопки действий ----------
  Box ActBox(double size, double right, double bottom, double w = 0) {
    double k = BtnScale; size *= k; right *= k; bottom *= k; w *= k;
    double ox = K.Vw - 12 - 330, oy = K.Vh - 12 - 250;
    double bw = w > 0 ? w : size;
    return new Box(ox + 330 - right - bw, oy + 250 - bottom - size, bw, size);
  }

  void Actions(HudState s, HudInput inp) {
    bool dungeon = s.Scene == "dungeon";
    // атака: удержание, перетаскивание — прицел
    var ab = ActBox("atk");
    bool usingIt = s.Prompt != null;
    if (K.PressedNow("atk", ab)) inp.AttackPress = true;
    Ptr ap;
    bool atkDown = K.Down("atk", out ap);
    inp.AttackHeld = atkDown;
    double dragX = 0, dragY = 0;
    if (atkDown && ap.Id >= 0) {
      dragX = ap.X - ab.Cx; dragY = ap.Y - ab.Cy;
      double l = Math.Sqrt(dragX * dragX + dragY * dragY);
      if (l > 14) inp.AimDir = new[] { dragX / l, dragY / l };
      if (l > 34) { dragX = dragX / l * 34; dragY = dragY / l * 34; }
    }
    Round(ab, usingIt ? "#ffcf6a" : null, usingIt ? "#ffe7a8" : atkDown ? "#ffd23f" : null, atkDown);
    if (s.GuideBtn == "atk") GuideRing(ab, true);
    if (usingIt) {
      if (s.UseIcon != null) Icon(s.UseIcon, ab.Cx, ab.Cy, ab.W * 0.62); else K.Label("⚔", ab.Cx, ab.Cy, K.Hand(40, 700), "#ffffff", "center", "middle");
    } else Crosshair(ab.Cx + dragX, ab.Cy + dragY);
    if (s.HoldFrac > 0) { K.G.Save(); ClipCircle(ab); K.Rect(new Box(ab.X, ab.B - ab.H * s.HoldFrac, ab.W, ab.H * s.HoldFrac), "rgba(255,231,168,0.4)"); K.G.Restore(); }
    // кувырок
    var db = ActBox("dodge");
    if (K.PressedNow("dodge", db)) inp.Dodge = true;
    K.G.GlobalAlpha = s.DodgeDim ? 0.5 : 1;
    Round(db, null, null, K.Down("dodge"));
    K.Label("»", db.Cx, db.Cy, K.Pix(20), "#ffffff", "center", "middle");
    Key(db, "␣");
    if (s.GuideBtn == "dodge") GuideRing(db, true);
    K.G.GlobalAlpha = 1;
    if (!dungeon) return;   // в хабе — только атака (действие) и кувырок
    // навык
    var sb = ActBox("skill");
    if (K.PressedNow("skill", sb)) inp.Skill = true;
    Round(sb, "#4aa3ff", s.SkillReady ? "#8ccfff" : "rgba(140,207,255,0.6)", K.Down("skill"));
    if (s.SkillIcon != null) Icon(s.SkillIcon, sb.Cx, sb.Cy, sb.W * 0.7); else K.Label(s.SkillGlyph, sb.Cx, sb.Cy, K.Hand(24, 700), "#ffffff", "center", "middle");
    Cooldown(sb, s.SkillCdFrac, s.SkillSec);
    Key(sb, "Q");
    if (s.GuideBtn == "skill") GuideRing(sb, true);
    // ульта
    var ub = ActBox("ult");
    if (K.PressedNow("ult", ub)) inp.Ult = true;
    if (s.UltReady) { K.G.Save(); K.G.ShadowColor = "#ffd23f"; K.G.ShadowBlur = 12 + 6 * Math.Sin(time * 6); K.G.FillStyle = "rgba(255,210,63,0.35)"; K.G.BeginPath(); K.G.Arc(ub.Cx, ub.Cy, ub.W / 2 + 3, 0, Math.PI * 2); K.G.Fill(); K.G.Restore(); }
    Round(ub, "#ffcf4a", s.UltReady ? "#ffd23f" : "rgba(255,215,106,0.53)", K.Down("ult"));
    if (s.UltIcon != null) Icon(s.UltIcon, ub.Cx, ub.Cy, ub.W * 0.7); else K.Label(s.UltGlyph, ub.Cx, ub.Cy, K.Hand(24, 700), "#ffffff", "center", "middle");
    Cooldown(ub, s.UltCdFrac, s.UltSec);
    var bar = new Box(ub.X + ub.W * 0.18, ub.B - ub.H * 0.12 - 4, ub.W * 0.64, 4);
    K.Rect(bar, "rgba(0,0,0,0.6)"); K.Rect(new Box(bar.X, bar.Y, bar.W * Math.Max(0, Math.Min(1, s.UltFill)), 4), "#ffd23f");
    Key(ub, "R");
    if (s.GuideBtn == "ult") GuideRing(ub, true);
    // зелье
    var pb = ActBox("pot");
    if (K.PressedNow("potion", pb)) inp.Potion = true;
    Round(pb, "#ff6a8a", null, K.Down("potion"));
    Flask(pb.Cx, pb.Cy, 11);
    Cooldown(pb, s.PotionCdFrac, "");
    K.Label(s.Potions.ToString(), pb.R - pb.W * 0.16, pb.B - pb.H * 0.1, K.Pix(12), "#ffffff", "right", "bottom", "#000000");
    Key(pb, "F");
    if (s.GuideBtn == "pot") GuideRing(pb, true);
    // смена оружия
    var wb = ActBox("swap");
    if (K.PressedNow("swap", wb)) inp.Swap = true;
    K.G.GlobalAlpha = s.SwapDim ? 0.5 : 1;
    bool wd = K.Down("swap");
    var wbb = wd ? new Box(wb.X + 1, wb.Y + 1, wb.W - 2, wb.H - 2) : wb;
    K.Frame(wbb, "rgba(31,20,12,0.7)");
    if (s.WeaponIcon != null) Icon(s.WeaponIcon, wb.Cx, wb.Cy, 48);
    var nb = new Box(wb.X + 3, wb.Y + 3, 22, 22);
    K.Rect(nb, "rgba(0,0,0,0.53)");
    if (s.NextWeaponIcon != null) Icon(s.NextWeaponIcon, nb.Cx, nb.Cy, 20); else K.Label("⇄", nb.Cx, nb.Cy, K.Hand(15, 700), "#ffffff", "center", "middle");
    if (s.SwapCdFrac > 0) K.Rect(new Box(wb.X, wb.B - wb.H * s.SwapCdFrac, wb.W, wb.H * s.SwapCdFrac), "rgba(0,0,0,0.67)");
    if (!Touch) K.Label("X", wb.R - 6, wb.Y + 4, K.Pix(11), "#ffffff", "right", "top", "#000000");
    if (s.GuideBtn == "swap") GuideRing(wb, false);
    K.G.GlobalAlpha = 1;
  }

  // Кольцо обучения вокруг кнопки (guideMark в веб-версии).
  void GuideRing(Box b, bool round) {
    var g = K.G; double t = 0.5 + 0.5 * Math.Sin(time * 6);
    g.Save(); g.StrokeStyle = "rgba(255,210,63," + Js.Str(Math.Round((0.55 + 0.45 * t) * 100) / 100) + ")"; g.LineWidth = 3 + 2 * t;
    if (round) { g.BeginPath(); g.Arc(b.Cx, b.Cy, b.W / 2 + 5 + 3 * t, 0, Math.PI * 2); g.Stroke(); }
    else g.StrokeRect(b.X - 5 - 2 * t, b.Y - 5 - 2 * t, b.W + 10 + 4 * t, b.H + 10 + 4 * t);
    g.Restore();
  }

  void ClipCircle(Box b) { K.G.BeginPath(); K.G.Arc(b.Cx, b.Cy, b.W / 2, 0, Math.PI * 2); K.G.Clip(); }

  // Круглая кнопка: полупрозрачный стеклянный круг с белым ободком (или цветной — у навыка и ульты).
  void Round(Box b, string tint, string ring, bool down) {
    var g = K.G;
    double cx = b.Cx, cy = b.Cy, r = b.W / 2 * (down ? 0.94 : 1);
    var bg = g.CreateRadialGradient(cx, cy - r * 0.24, 0, cx, cy - r * 0.24, r * 1.4);
    if (tint == null) { bg.AddColorStop(0, "rgba(255,255,255,0.19)"); bg.AddColorStop(0.7, "rgba(255,255,255,0.07)"); bg.AddColorStop(1, "rgba(255,255,255,0.07)"); }
    else { var c = CssColor.Parse(tint); string rgb = Js.Str(Math.Round(c.R * 255)) + "," + Js.Str(Math.Round(c.G * 255)) + "," + Js.Str(Math.Round(c.B * 255)); bg.AddColorStop(0, "rgba(" + rgb + ",0.53)"); bg.AddColorStop(0.7, "rgba(" + rgb + ",0.33)"); bg.AddColorStop(1, "rgba(" + rgb + ",0.33)"); }
    g.FillStyle = bg; g.BeginPath(); g.Arc(cx, cy, r, 0, Math.PI * 2); g.Fill();
    if (down) { g.FillStyle = "rgba(255,255,255,0.15)"; g.BeginPath(); g.Arc(cx, cy, r, 0, Math.PI * 2); g.Fill(); }
    g.StrokeStyle = "rgba(0,0,0,0.2)"; g.LineWidth = 2; g.BeginPath(); g.Arc(cx, cy, r - 1, 0, Math.PI * 2); g.Stroke();
    g.StrokeStyle = ring ?? "rgba(255,255,255,0.33)"; g.LineWidth = 3; g.BeginPath(); g.Arc(cx, cy, r + 1.5, 0, Math.PI * 2); g.Stroke();
  }
  void Cooldown(Box b, double frac, string sec) {
    frac = Math.Max(0, Math.Min(1, frac));
    if (frac > 0) { K.G.Save(); ClipCircle(b); K.Rect(new Box(b.X, b.B - b.H * frac, b.W, b.H * frac), "rgba(0,0,0,0.67)"); K.G.Restore(); }
    if (!string.IsNullOrEmpty(sec)) K.Label(sec, b.Cx, b.Cy, K.Pix(16), "#ffffff", "center", "middle", "#000000");
  }
  void Key(Box b, string key) { if (!Touch) K.Label(key, b.R - b.W * 0.14, b.Y + b.H * 0.12, K.Pix(11), "#ffffff", "right", "top", "#000000"); }
  void Icon(IImage img, double cx, double cy, double size) {
    if (img == null || img.Width <= 0) return;
    double k = size / Math.Max(img.Width, img.Height);
    K.G.DrawImage(img, cx - img.Width * k / 2, cy - img.Height * k / 2, img.Width * k, img.Height * k);
  }
  void Crosshair(double cx, double cy) {
    var g = K.G;
    g.FillStyle = "rgba(255,255,255,0.85)";
    g.FillRect(cx - 2, cy - 26, 4, 16); g.FillRect(cx - 2, cy + 10, 4, 16); g.FillRect(cx - 26, cy - 2, 16, 4); g.FillRect(cx + 10, cy - 2, 16, 4);
    g.FillRect(cx - 2, cy - 2, 4, 4);
  }
  void Flask(double cx, double cy, double r) {
    var g = K.G;
    g.FillStyle = "#1a1228"; g.BeginPath(); g.Arc(cx, cy + 3, r + 2, 0, Math.PI * 2); g.Fill(); g.FillRect(cx - 5, cy - r - 5, 10, 9);
    g.FillStyle = "#ff4a6a"; g.BeginPath(); g.Arc(cx, cy + 3, r, 0, Math.PI * 2); g.Fill();
    g.FillStyle = "#d9c7b0"; g.FillRect(cx - 3.5, cy - r - 3, 7, 7);
    g.FillStyle = "rgba(255,255,255,0.6)"; g.BeginPath(); g.Arc(cx - 4, cy, 2.5, 0, Math.PI * 2); g.Fill();
  }

  // ---------- подсказка и заряд ----------
  void PromptAndCharge(HudState s) {
    if (s.Prompt != null) {
      string f = K.Hand(17, 500), fs = K.Hand(14, 500);
      bool sub = !string.IsNullOrEmpty(s.PromptSub);
      double dw = sub && !string.IsNullOrEmpty(s.PromptDelta) ? K.Measure(" " + s.PromptDelta, fs) : 0, s1 = sub ? K.Measure(s.PromptSub, fs) : 0;
      double tw = Math.Max(K.Measure(s.Prompt, f), sub ? s1 + dw + K.Measure(s.PromptTail ?? "", fs) : 0) + 34, w = Math.Min(tw + 28, K.Vw - 40), h = sub ? 58 : 38;
      var b = new Box(K.Vw / 2 - w / 2, K.Vh - 22 - h, w, h);
      K.Frame(b, "rgba(31,20,12,0.9)");
      double ly = sub ? b.Y + 19 : b.Cy;
      var badge = new Box(b.X + 12, ly - 10, 26, 20);
      K.Rect(badge, Kit.Tan); K.Label("⚔", badge.Cx, badge.Cy, K.Pix(11), Kit.Wd0, "center", "middle");
      K.Label(s.Prompt, badge.R + 8, ly, f, Kit.Text, "left", "middle");
      if (sub) {
        K.Label(s.PromptSub, badge.R + 8, b.Y + 41, fs, "#f3e6cf", "left", "middle");
        if (dw > 0) K.Label(" " + s.PromptDelta, badge.R + 8 + s1, b.Y + 41, fs, s.PromptDelta[0] == '+' ? "#7dff8a" : "#ff8a7a", "left", "middle");
        if (!string.IsNullOrEmpty(s.PromptTail)) K.Label(s.PromptTail, badge.R + 8 + s1 + dw, b.Y + 41, fs, "#f3e6cf", "left", "middle");
      }
    }
    if (s.ChargeFrac >= 0) {
      var b = new Box(K.Vw / 2 - 35, K.Vh * 0.58, 70, 7);
      K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), "#000000"); K.Rect(b, "rgba(0,0,0,0.6)");
      double w = b.W * Math.Min(1, s.ChargeFrac);
      if (s.ChargeFull) { K.G.GlobalAlpha = 0.6 + 0.4 * Math.Sin(time * 30); K.Rect(new Box(b.X, b.Y, w, b.H), "#ffffff"); K.G.GlobalAlpha = 1; }
      else { var gr = K.G.CreateLinearGradient(b.X, 0, b.R, 0); gr.AddColorStop(0, "#ffd23f"); gr.AddColorStop(1, "#ff8a3b"); K.G.FillStyle = gr; K.G.FillRect(b.X, b.Y, w, b.H); }
    }
  }

  // ---------- находки, сообщения, баннер ----------
  void Pickups(HudState s, double dt) {
    double y = K.Vh - 90;
    for (int i = picks.Count - 1; i >= 0; i--) {
      var p = picks[i];
      p.T -= dt;
      if (p.T <= 0) { picks.RemoveAt(i); continue; }
    }
    int max = !s.BossFight ? 5 : Phone ? 2 : 3;   // в бою с боссом добыча не доходит до подсказок
    for (int i = picks.Count - 1; i >= 0 && i >= picks.Count - max; i--) {
      var p = picks[i];
      double a = p.T < 0.4 ? p.T / 0.4 : Math.Min(1, (2.6 - p.T) / 0.25);
      string f = K.Hand(16, 600), text = p.Text + (p.Temp ? T("  находка") : "");
      double w = 4 + 24 + 6 + K.Measure(text, f) + 10, h = 30;
      y -= h + 4;
      K.G.GlobalAlpha = Math.Max(0, Math.Min(1, a));
      var b = new Box(10, y, w, h);
      K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "rgba(31,20,12,0.85)");
      if (p.Icon != null) Icon(p.Icon, b.X + 4 + 12, b.Cy, 24);
      K.Label(p.Text, b.X + 34, b.Cy, f, p.Color, "left", "middle");
      if (p.Temp) K.Label(T("находка"), b.X + 34 + K.Measure(p.Text + "  ", f), b.Cy, K.Hand(13, 600), "#ffd76a", "left", "middle");
      K.G.GlobalAlpha = 1;
    }
  }

  // Подсказки боя с боссом. Место держит и гаснущая подсказка — больше трёх не бывает. Если стопка дошла бы до полосы босса
  // или рамок отряда, следующая ждёт. Бой кончился — подсказки гаснут, сообщения снова сверху.
  const double HGAP = 8;
  void Hints(HudState s, double dt) {
    bool fight = s.BossFight;
    if (!fight && low.Count == 0) { goal = null; return; }
    double maxW = Math.Min(340, K.Vw * (Phone ? 0.36 : 0.3)), x = 12, bottom = Touch ? K.Vh * 0.7 - 72 : K.Vh - 204, top = Math.Max(vitB, bossB) + 6;
    if (Touch && JoyFixed) {   // закреплённый джойстик стоит выше обычного — подсказки над ним, если там есть место
      double r = 60 * JoyScale * JoyS, jt = N(LJoy["y"], 0.7) * K.Vh - r - 12;
      if (N(LJoy["x"], 0.15) * K.Vw - r < x + maxW && jt < bottom && jt - top > 70) bottom = jt;
    }
    if (fight && msgNow != null) {   // показанное сверху до боя уходит вниз
      if (!msgOut) low.Add(new Hint { Text = msgNow, T = msgT, Fade = msgFade });
      msgNow = null;
    }
    for (int i = low.Count - 1; i >= 0; i--) {
      var h = low[i];
      h.T -= dt; h.Fade += dt;
      if (!h.Out && (h.T <= 0 || !fight)) { h.Out = true; h.Fade = 0; }
      if (h.Out && h.Fade > 0.35) low.RemoveAt(i);
    }
    if (!fight || string.IsNullOrEmpty(s.Sub)) goal = null;
    else { if (goal == null || goal.Text != s.Sub) goal = new Hint { Text = s.Sub }; Fit(goal, maxW, s.SubDown ? 700 : 500); }
    int max = goal != null ? 2 : 3;
    while (low.Count > max) low.RemoveAt(0);
    double sum = goal != null ? goal.H + HGAP : 0;
    foreach (var h in low) { Fit(h, maxW, 500); sum += h.H + HGAP; }
    if (sum - HGAP > bottom - top && low.Count + (goal != null ? 1 : 0) > 1) { var h = low[0]; if (!h.Out) { h.Out = true; h.Fade = 0; } }   // место сжалось (отряд, слабость в две строки)
    while (fight && msgQ.Count > 0 && low.Count < max) {
      var h = new Hint { Text = msgQ[0] }; Fit(h, maxW, 500);
      if (sum > 0 && sum + h.H > bottom - top) break;
      msgQ.RemoveAt(0);
      h.T = Math.Min(5.2, 1.5 + h.Text.Length * 0.04) * (msgQ.Count > 1 ? 0.7 : 1);
      low.Add(h); sum += h.H + HGAP;
    }
    double y = bottom - (sum - HGAP);
    if (goal != null) {
      HintBox(goal, x, y, 1, s.SubDown ? "rgba(106,20,32,0.95)" : "rgba(31,20,12,0.92)", s.SubDown ? "#ff7a7a" : s.SubGuide ? Kit.Gold : Kit.Wd3, s.SubDown ? "#ffffff" : Kit.Text);
      y += goal.H + HGAP;
    }
    foreach (var h in low) {
      HintBox(h, x, y, h.Out ? 1 - h.Fade / 0.35 : Math.Min(1, h.Fade / 0.2), "rgba(31,20,12,0.9)", Kit.Wd3, Kit.Text);
      y += h.H + HGAP;
    }
  }
  // Строки подсказки и её размер — один раз, пока не сменились ширина или размер текста.
  void Fit(Hint h, double maxW, int weight) {
    string f = K.Hand(14, weight);
    if (h.Lines != null && h.Font == f && h.MaxW == maxW) return;
    h.Font = f; h.MaxW = maxW; h.Lh = Math.Ceiling(14 * K.Fs * 1.2);
    h.Lines = new List<string>(K.Wrap(h.Text, f, maxW - 20));
    h.W = 0; foreach (var l in h.Lines) h.W = Math.Max(h.W, K.Measure(l, f));
    h.W += 20; h.H = h.Lines.Count * h.Lh + 10;
  }
  void HintBox(Hint h, double x, double y, double a, string fill, string edge, string color) {
    var b = new Box(x, y, h.W, h.H);
    K.G.GlobalAlpha = Math.Max(0, Math.Min(1, a));
    K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, fill); K.Border(b, 2, edge);
    for (int i = 0; i < h.Lines.Count; i++) K.Label(h.Lines[i], b.X + 10, b.Y + 5 + i * h.Lh, h.Font, color, "left", "top");
    K.G.GlobalAlpha = 1;
  }

  void Messages(double dt) {
    if (msgNow == null && msgQ.Count > 0 && bannerT <= 0) {
      msgNow = msgQ[0]; msgQ.RemoveAt(0);
      msgT = Math.Min(5.2, 1.5 + msgNow.Length * 0.04) * (msgQ.Count > 1 ? 0.7 : 1);
      msgOut = false; msgFade = 0;
    }
    if (msgNow == null) return;
    msgT -= dt; msgFade += dt;
    if (msgT <= 0 && !msgOut) { msgOut = true; msgFade = 0; }
    if (msgOut && msgFade > 0.35) { msgNow = null; return; }
    double a = msgOut ? 1 - msgFade / 0.35 : Math.Min(1, msgFade / 0.2);
    string f = K.Hand(16, 500);
    double maxW = Math.Min(560, K.Vw * 0.8) - 28;
    var lines = new List<string>(K.Wrap(msgNow, f, maxW));
    double w = 0; foreach (var l in lines) w = Math.Max(w, K.Measure(l, f));
    double h = lines.Count * 20 + 12, y = K.Vw < 700 ? 112 : 64;
    var b = new Box(K.Vw / 2 - (w + 28) / 2, y - (msgOut ? msgFade * 20 : 0), w + 28, h);
    K.G.GlobalAlpha = Math.Max(0, a);
    K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "rgba(31,20,12,0.9)"); K.Border(b, 2, Kit.Wd3);
    for (int i = 0; i < lines.Count; i++) K.Label(lines[i], b.Cx, b.Y + 6 + i * 20, f, Kit.Text, "center", "top");
    K.G.GlobalAlpha = 1;
  }

  void BannerDraw(double dt) {
    if (bannerT <= 0 || bannerText == null) return;
    bannerT -= dt;
    double t = 2.3 - bannerT, a = t < 0.35 ? t / 0.35 : bannerT < 0.35 ? bannerT / 0.35 : 1, sc = 0.9 + 0.1 * Math.Min(1, a);
    var g = K.G;
    g.Save();
    g.GlobalAlpha = Math.Max(0, Math.Min(1, a));
    double cx = K.Vw / 2, y = K.Vh * 0.24;
    g.Translate(cx, y); g.Scale(sc, sc); g.Translate(-cx, -y);
    double size = Math.Max(18, Math.Min(34, K.Vw * 0.036));
    if (K.Vh < 520) size = Math.Max(16, Math.Min(26, K.Vw * 0.03));
    string f = Js.Str(Math.Round(size)) + "px \"Press Start 2P\"";
    g.Save(); g.ShadowColor = bannerBoss ? "#ff3b3b" : "rgba(0,0,0,0.53)"; g.ShadowBlur = bannerBoss ? 30 : 24;
    K.Label(bannerText, cx, y, f, bannerBoss ? "#ff9a9a" : "#ffffff", "center", "top", "#000000", 3);
    g.Restore();
    if (!string.IsNullOrEmpty(bannerSub)) K.Label(bannerSub, cx, y + size + 14, K.Hand(18, 600), "#f3e6d2", "center", "top", "#000000");
    g.Restore();
  }

  // ---------- джойстик ----------
  void Joystick(HudInput inp) {
    var g = K.G;
    double js = JoyScale * JoyS, R = 50 * js;
    // закреплённый джойстик (своя раскладка) — центр на своём месте, касание рядом с ним; плавающий — где коснулись слева
    var lj = LJoy; bool fixedJ = JoyFixed; double fx = fixedJ ? N(lj["x"], 0.15) * K.Vw : 0, fy = fixedJ ? N(lj["y"], 0.7) * K.Vh : 0;
    bool held = false;
    for (int i = 0; i < K.Ptrs.Count; i++) {
      var p = K.Ptrs[i];
      if (p.Id < 0) continue;   // мышь джойстиком не управляет
      bool zone = fixedJ ? (p.X - fx) * (p.X - fx) + (p.Y - fy) * (p.Y - fy) < R * R * 3.2 : p.X < K.Vw * 0.5;
      if (p.Pressed && joyId == int.MinValue && zone && !K.Captured(p.Id)) { joyId = p.Id; joyOx = fixedJ ? fx : p.X; joyOy = fixedJ ? fy : p.Y; joyX = p.X; joyY = p.Y; K.PressedNow("joy", new Box(p.X - 1, p.Y - 1, 2, 2)); }
      if (p.Id == joyId) {
        joyX = p.X; joyY = p.Y; held = true;
        if (p.Released) joyId = int.MinValue;
      }
    }
    // палец пропал без «отпущен» (отпустили, пока было открыто окно; Android отменил касание; приложение свернули) —
    // джойстик отпускается, иначе герой так и шёл бы в последнюю сторону
    if (joyId != int.MinValue && !held) joyId = int.MinValue;
    // касание правой половины мира, не попавшее в кнопки, — выбор цели
    for (int i = 0; i < K.Ptrs.Count; i++) {
      var p = K.Ptrs[i];
      if (p.Pressed && p.Id != joyId && !K.Captured(p.Id)) { inp.ClickX = p.X; inp.ClickY = p.Y; }
    }
    if (joyId == int.MinValue) {
      if (fixedJ) { g.FillStyle = "rgba(255,255,255,0.06)"; g.BeginPath(); g.Arc(fx, fy, 60 * js, 0, Math.PI * 2); g.Fill(); g.StrokeStyle = "rgba(255,255,255,0.18)"; g.LineWidth = 2; g.Stroke(); }
      return;
    }
    inp.JoyActive = true;
    double dx = joyX - joyOx, dy = joyY - joyOy, l = Math.Sqrt(dx * dx + dy * dy);
    if (l > 8 * js) { double k = Math.Min(1, l / R); inp.MoveX = dx / l * k; inp.MoveY = dy / l * k; }
    if (l > R) { dx = dx / l * R; dy = dy / l * R; }
    g.FillStyle = "rgba(255,255,255,0.08)"; g.BeginPath(); g.Arc(joyOx, joyOy, 60 * js, 0, Math.PI * 2); g.Fill();
    g.StrokeStyle = "rgba(255,255,255,0.2)"; g.LineWidth = 2; g.Stroke();
    g.FillStyle = "rgba(255,255,255,0.33)"; g.BeginPath(); g.Arc(joyOx + dx, joyOy + dy, 25 * js, 0, Math.PI * 2); g.Fill();
  }
}

}
