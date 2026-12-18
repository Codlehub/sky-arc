// Группа 2: карточка героя (screens.js panelHero), сцена с героем (heroStage), смена героя (heroChanged),
// таланты (panelTalents) и путь развития навыков (panelTree).
using System;
using System.Collections.Generic;
using System.Diagnostics;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  string g2HeroView;            // this.heroView — последний открытый герой
  string g2HeroDir = "down";    // this.heroDir — поворот героя на сцене
  string g2Info = "passive";    // какая плашка под характеристиками выбрана (data-info)
  double g2StageT0;             // начало анимации сцены (t0 в heroStage)
  static readonly Stopwatch g2Clock = Stopwatch.StartNew();

  static Dictionary<string, string> G2Finisher() {
    return new Dictionary<string, string> {
      { "pierce", T("Последний удар серии пробивает врагов насквозь.") },
      { "split3", T("Третья атака раскалывается на три лисьих огня.") },
      { "shieldBash", T("Третий удар даёт короткую защиту: −40% урона на 1.2 с.") },
      { "wave", T("Третий удар выпускает пробивающую водную волну.") },
      { "lunge", T("Последний удар серии — рывок вперёд сквозь врагов.") },
      { "shockwave", T("Второй тяжёлый удар бьёт ударной волной вокруг.") },
      { "slowBolt", T("Третий удар — змеиный заряд, замедляющий цель.") },
      { "curseBolt", T("Третий удар — заряд проклятия (+урон по цели).") },
      { "toxinBolt", T("Третий удар — ядовитый плевок, яд копится до 3 стаков.") },
    };
  }
  List<string> G2HeroList() { var l = new List<string>(); foreach (var id in D.HeroOrder) if (D.Heroes[id].Art) l.Add(id); return l; }

  // panelHero(heroId): открыть (или перерисовать) карточку героя.
  void G2ShowHero(string heroId) {
    string id = !string.IsNullOrEmpty(heroId) ? heroId : !string.IsNullOrEmpty(g2HeroView) ? g2HeroView : Pr.ActiveHero;
    g2HeroView = id; g2Info = "passive"; g2StageT0 = g2Clock.Elapsed.TotalSeconds;
    if (Open != "hero") { if (Open == null) Open = "hero"; else Switch("hero"); }
  }

  // heroChanged(reopen): стартовое оружие нового героя — в руки, если сейчас в руках стартовое другого; навыки комплектов сбрасываются;
  // лобби пересобирается (герой встаёт с постамента, прежний — на постамент), игрок остаётся на месте.
  void HeroChanged(bool reopen) {
    var pr = Pr;
    var h = D.Heroes[pr.ActiveHero]; var w = pr.Items.Find((i) => i.Id == h.StartWeapon); var cur = PF.ItemByUid(pr, pr.Equip.Weapon);
    if (w != null && cur != null && D.HeroOrder.Exists((id) => D.Heroes[id].StartWeapon == cur.Id)) PF.SetWeapon(pr, pr.ActiveSet, w.Uid);
    foreach (var s in pr.Sets) s.Skill = null;
    Game.Save();
    double px = W.Player.X, py = W.Player.Y;
    Game.StartHub();
    W.Player.X = px; W.Player.Y = py;
    W.Emit("fx", new GameEvent { Kind = "sparkle", X = px, Y = py - 26, Color = "#3fd6e0" });
    Say(T("Вы играете за: ") + h.Name);
    // ui.onScene закрывает окно (closePanel(true)); reopen — снова открыть карточку
    Close();
    if (reopen) OpenPanel("hero", null);
  }

  // ---------- карточка героя ----------
  void DrawHeroCard() {
    var list = G2HeroList();
    string id = g2HeroView ?? Pr.ActiveHero;
    var h = D.Heroes[id];
    bool owned = Pr.OwnedHeroes.Contains(id);
    G2Begin("hero", true, 640);
    double W0 = P.Inner, gap = 10;
    double lw = Math.Max(190, W0 * 0.28), rw = Math.Max(190, W0 * 0.30), cw = W0 - lw - rw - gap * 2;
    double topH = 44, botH = 62;
    // средний ряд занимает всё, что осталось от окна; колонки .hs-panel прокручиваются сами (overflow: auto)
    double midH = Math.Max(300, g2Body.H - topH - botH - gap * 2 - 8);
    double leftH = G2HeroLeft(id, new Box(0, 0, lw, 0), false), rightH = G2HeroRight(id, new Box(0, 0, rw, 0), false);
    double total = topH + gap + midH + gap + botH;
    P.Block("card", total, (b) => {
      var top = new Box(b.X, b.Y, b.W, topH);
      var mid = new Box(b.X, top.B + gap, b.W, midH);
      var bot = new Box(b.X, mid.B + gap, b.W, botH);
      var stage = new Box(mid.X + lw + gap, mid.Y, cw, midH);
      G2HeroTop(h, top);
      // порядок вызовов: правая колонка, сцена, нижняя полоса, левая колонка (кнопки перехода в другие окна — последними)
      G2Column("r", new Box(mid.R - rw, mid.Y, rw, midH), rightH, (r) => G2HeroRight(id, r, true), stage);
      G2HeroStage(h, stage);
      G2HeroBottom(list, id, bot);
      G2Column("l", new Box(mid.X, mid.Y, lw, midH), leftH, (r) => G2HeroLeft(id, r, true), null);
    });
    P.End();
  }
  // Колонка .hs-panel со своей прокруткой: колесо над колонкой (у правой — и над сценой, где колесу больше нечего делать)
  // и перетаскивание внутри неё. Содержимое обрезается по колонке; кнопки за её краем не нажимаются.
  readonly Dictionary<string, double> g2Scroll = new Dictionary<string, double>();
  readonly Dictionary<string, double> g2DragY = new Dictionary<string, double>();
  void G2Column(string key, Box view, double contentH, Action<Box> draw, Box? alsoWheel) {
    K.Rect(new Box(view.X - 2, view.Y - 2, view.W + 4, view.H + 4), Kit.Wd0); K.Rect(view, "#2a1d14"); K.Border(view, 2, "#5e432b");
    double s; g2Scroll.TryGetValue(key, out s);
    double max = Math.Max(0, contentH - view.H);
    if (K.Wheel != 0 && (view.Has(K.MouseX, K.MouseY) || (alsoWheel.HasValue && alsoWheel.Value.Has(K.MouseX, K.MouseY)))) s += K.Wheel;
    foreach (var p in K.Ptrs) {
      double px, py; string dk = key + p.Id;
      if (!K.PressPos(p.Id, out px, out py) || !view.Has(px, py)) continue;
      double ly;
      if ((p.Held || p.Pressed) && Math.Abs(p.Y - py) > 8 && g2DragY.TryGetValue(dk, out ly)) s -= p.Y - ly;
      g2DragY[dk] = p.Y;
      if (p.Released) g2DragY.Remove(dk);
    }
    s = Math.Max(0, Math.Min(max, s));
    g2Scroll[key] = s;
    // видимая часть колонки внутри окна
    var clip = new Box(view.X, Math.Max(view.Y, g2Body.Y), view.W, Math.Max(0, Math.Min(view.B, g2Body.B) - Math.Max(view.Y, g2Body.Y)));
    if (clip.H <= 0) return;
    var keep = g2Clip;
    g2Clip = clip;
    K.G.Save(); K.G.BeginPath(); K.G.Rect(view.X, clip.Y, view.W, clip.H); K.G.Clip();
    draw(new Box(view.X, view.Y - s, view.W, Math.Max(view.H, contentH)));
    K.G.Restore();
    g2Clip = keep;
    if (max > 0) {
      double th = Math.Max(24, view.H * view.H / contentH), ty = view.Y + (view.H - th) * s / max;
      K.Rect(new Box(view.R - 6, view.Y + 2, 4, view.H - 4), "rgba(0,0,0,0.35)");
      K.Rect(new Box(view.R - 6, Math.Min(view.B - 2 - th, Math.Max(view.Y + 2, ty)), 4, th), Kit.Tan);
    }
  }
  // Верхняя полоса: «◀» (закрыть), имя · прозвище, кошелёк.
  void G2HeroTop(HeroDef h, Box r) {
    if (!G2Vis(r)) return;
    var back = new Box(r.X + 2, r.Y + 2, 54, 40);
    K.Rect(new Box(back.X - 2, back.Y - 2, back.W + 4, back.H + 4), Kit.Wd0); K.Rect(back, Kit.Tan); K.Rect(new Box(back.X, back.B - 4, back.W, 4), "#8a6440");
    K.Label("◀", back.Cx, back.Cy, K.Pix(17), Kit.Wd0, "center", "middle");
    if (K.Click("_x_hero", back)) { Snd("click"); Close(); return; }
    // кошелёк
    string f = K.Pix(14), g = "◉ " + Js.Str(Pr.Coins), z = "zC " + Js.Str(Pr.Zcoin);
    double zw = K.Measure(z, f) + 20, gw = K.Measure(g, f) + 20, x = r.R - 2 - zw;
    foreach (var c in new[] { new { Tx = z, W = zw, C = "#d9b4ff" }, new { Tx = g, W = gw, C = "#ffd23f" } }) {
      if (c.Tx == g) x -= gw + 8;
      var cb = new Box(x, r.Cy - 14, c.W, 28);
      K.Rect(new Box(cb.X - 2, cb.Y - 2, cb.W + 4, cb.H + 4), "rgba(0,0,0,0.5)"); K.Rect(cb, "rgba(0,0,0,0.67)");
      K.Label(c.Tx, cb.Cx, cb.Cy, f, c.C, "center", "middle");
    }
    double l = back.R + 10, rr = x - 10;
    string title = h.Name.ToUpperInvariant() + (!string.IsNullOrEmpty(h.Nick) ? " · " + h.Nick : "");
    double fs = Math.Max(13, Math.Min(18, K.Vw * 0.02));
    while (fs > 9 && K.Measure(title, K.Pix(fs)) > rr - l) fs -= 1;
    K.Label(title, (l + rr) / 2, r.Cy, K.Pix(fs), "#ffffff", "center", "middle", "#000000", 3);
  }
  // Левая колонка: портрет, звёзды, шкалы, плашки «пассивка / оружие / стихия», подсказка, путь развития и таланты.
  double G2HeroLeft(string id, Box r, bool draw) {
    var h = D.Heroes[id]; bool owned = Pr.OwnedHeroes.Contains(id);
    double lvl = owned ? PF.HeroLevel(Pr, id) : 1; var st = PF.HeroStats(Pr, id, false);
    var all = new List<HeroStatsData>(); foreach (var k in G2HeroList()) all.Add(PF.HeroStats(Pr, k, false));
    Func<Func<HeroStatsData, double>, double> mx = (fn) => { double m = double.NegativeInfinity; foreach (var s in all) m = Math.Max(m, fn(s)); return m; };
    int stars = (int)Math.Min(7, Math.Ceiling(lvl / 5));
    string fin; G2Finisher().TryGetValue(h.Auto.Last ?? "", out fin); fin = fin ?? "";
    string el = !string.IsNullOrEmpty(h.Auto.El) ? h.Auto.El : D.Weapons[h.StartWeapon].El; var elDef = D.Elements[el];
    double pad = 10, x = r.X + pad, y = r.Y + pad, w = r.W - pad * 2;
    // голова: портрет, имя, звёзды и уровень
    if (draw) {
      var pb = new Box(x + 2, y + 2, 34, 34);
      K.Rect(new Box(pb.X - 2, pb.Y - 2, 38, 38), Kit.Tan); K.Rect(pb, Kit.Wd2);
      G2ImgTop(G2Sprite(h.Sprite), pb, pb);
      K.Label(h.Name, pb.R + 10, y + 10, K.Hand(17, 700), Kit.Text, "left", "middle");
      string sline = "[c=#ffd23f]" + new string('★', stars) + "[/c][c=#5e432b]" + new string('★', 7 - stars) + "[/c] [s=15][c=#cdb79b]" + T("ур. ") + Js.Str(lvl) + "[/c][/s]";
      G2Text(sline, pb.R + 10, y + 20, w - 46, 16, "#ffd23f", true, "left", 1.1);
    }
    y += 38 + 8;
    // шкалы относительно лучших героев
    var rows = new[] {
      new { Ic = "❤", N = T("Здоровье"), V = st.MaxHp, M = mx((s) => s.MaxHp), C = "#e5383b", Tx = Js.Str(st.MaxHp) },
      new { Ic = "🛡", N = T("Броня"), V = st.Armor, M = mx((s) => s.Armor), C = "#a2a8b3", Tx = Js.Str(st.Armor) },
      new { Ic = "◆", N = T("Энергия"), V = 100.0, M = 100.0, C = "#3c8de8", Tx = "100" },
      new { Ic = "⚔", N = T("Атака"), V = st.DmgMul, M = mx((s) => s.DmgMul), C = "#ff9a3b", Tx = "×" + Js.Fixed(st.DmgMul, 2) },
      new { Ic = "»", N = T("Скорость"), V = st.Speed, M = mx((s) => s.Speed), C = "#5fd36a", Tx = Js.Str(st.Speed) },
    };
    foreach (var s in rows) {
      if (draw) {
        double cy = y + 11;
        K.Label(s.Ic, x + 10, cy, K.Hand(16, 600), Kit.Text, "center", "middle");
        K.Label(s.N, x + 26, cy, K.Hand(16, 600), Kit.Text, "left", "middle");
        var bar = new Box(x + 26 + 74 + 6, cy - 6, Math.Max(10, w - 26 - 74 - 6 - 6 - 46), 12);
        K.Rect(new Box(bar.X - 2, bar.Y - 2, bar.W + 4, bar.H + 4), "#000000"); K.Rect(bar, "#120b07");
        double pct = s.M > 0 ? Math.Round(100 * s.V / s.M) : 0;
        K.Rect(new Box(bar.X, bar.Y, bar.W * Math.Max(0, Math.Min(100, pct)) / 100, bar.H), s.C);
        K.Label(s.Tx, x + w, cy, K.Pix(11), Kit.Text, "right", "middle");
      }
      y += 22 + 5;
    }
    // плашки: пассивка, оружие, стихия
    y += 7;
    double bw = (w - 16) / 3, sq = Math.Min(62, bw);
    var boxes = new[] { new { K = "passive", N = T("Пассивка") }, new { K = "weapon", N = T("Оружие") }, new { K = "element", N = T("Стихия") } };
    for (int i = 0; i < 3; i++) {
      var bx = new Box(x + i * (bw + 8), y, bw, sq + 4 + 18);
      if (!draw) continue;
      var sb = new Box(bx.Cx - sq / 2, y, sq, sq);
      K.Rect(new Box(sb.X - 2, sb.Y - 2, sb.W + 4, sb.H + 4), Kit.Wd0); K.Rect(sb, "#3a2a1e"); K.Border(sb, 2, g2Info == boxes[i].K ? "#ffd23f" : Kit.Wd3);
      if (boxes[i].K == "passive") K.Label("✦", sb.Cx, sb.Cy, K.Hand(26, 600), Kit.Text, "center", "middle");
      else if (boxes[i].K == "weapon") G2Img(UiIcons.Image(h.StartWeapon), sb.Inset((sq - Math.Min(46, sq - 8)) / 2));
      else K.Label("●", sb.Cx, sb.Cy, K.Hand(26, 600), elDef.Color, "center", "middle");
      K.Label(boxes[i].N, bx.Cx, sb.B + 4 + 9, K.Hand(14, 600), Kit.Muted, "center", "middle");
      if (G2Hit("info_" + boxes[i].K, bx)) { Snd("click"); g2Info = boxes[i].K; }
    }
    y += sq + 4 + 18;
    // подсказка
    y += 10;
    var wd = D.Weapons[h.StartWeapon];
    string info;
    if (g2Info == "weapon") info = "[b][c=#ecc98f]" + wd.Name + "[/c][/b] · " + D.Classes[wd.Cls].Name + " · ATK " + Js.Str(wd.Atk) + "\n" + T("Стартовое оружие героя. Два оружия на забег выбираются в окне «Снаряжение» (кристалл или Хранитель склада).");
    else if (g2Info == "element") {
      var sn = new List<string>(); foreach (var k in elDef.Strong) sn.Add(D.Elements[k].Name);
      info = "[b][c=#ecc98f]" + elDef.Name + "[/c][/b]: " + T("сильна против ") + (sn.Count > 0 ? string.Join(", ", sn) : "—") + ". " + (D.ElementEffects[elDef.Effect ?? ""] ?? "");
    } else info = "[b][c=#ecc98f]" + T("Пассивный навык") + ":[/c][/b] " + fin;
    double ih = Math.Max(60, G2Text(info, 0, 0, w - 16, 16, "#e8dccb", false, "left", 1.45) + 16);
    if (draw) { K.Rect(new Box(x, y, w, ih), "rgba(31,20,12,0.6)"); G2Text(info, x + 8, y + 8, w - 16, 16, "#e8dccb", true, "left", 1.45); }
    y += ih;
    // путь развития и таланты (переход в другие окна)
    y += 12;
    string treeL = "★ " + T("Путь развития (ветки навыков)");
    string talL = "✦ " + T("Таланты") + (owned ? " · " + T("очков: ") + Js.Str(PF.TalentPoints(Pr, id).Free) : "");
    if (draw && G2Btn("tree", new Box(x, y, w, 40), treeL, "tan", false, 16)) { Snd("click"); Switch("tree"); }
    y += 40 + 12;
    if (draw && G2Btn("tal", new Box(x, y, w, 40), talL, "tan", false, 16)) { Snd("click"); Switch("talents"); }
    y += 40 + pad;
    return y - r.Y;
  }
  // Правая колонка: навык, доп. навыки, альтернативы, ульты (врождённая и альтернативные — выбирается одна), серия атак.
  double G2HeroRight(string id, Box r, bool draw) {
    var h = D.Heroes[id]; bool owned = Pr.OwnedHeroes.Contains(id), active = Pr.ActiveHero == id;
    double pad = 10, x = r.X + pad, y = r.Y + pad, w = r.W - pad * 2;
    string curUlt = PF.UltOf(Pr, id);
    Action<string, string, bool, bool> sk = (sid, tag, use, isUlt) => {
      var s = D.Skills[sid]; if (s == null) return;
      var pw = PF.SkillPower(Pr, sid); double cd = s.Type == "ult" ? D.Sys.Ult.Cd : s.Cd;
      bool lk = s.Lvl != 0 && !PF.AltOpen(Pr, id, sid);
      string rank = lk ? "🔒 " + T("с ур. ") + Js.Str(s.Lvl) : G2Roman(pw.Rank);
      string text = "[b][s=17][c=#ffffff]" + s.Name + "[/c][/s][/b] [s=12][c=" + (s.Type == "ult" ? "#ffd23f" : "#3fd6e0") + "]" + tag + "[/c][/s] [b][c=#ffcf4a]" + rank + "[/c][/b]" +
        "\n[s=15][c=#cdb79b]" + s.Desc + "[/c][/s]" +
        (cd != 0 ? "\n[s=14][c=#8fd0ff]" + T("Перезарядка: ") + Js.Str(G2Round(cd * pw.Cd)) + T(" с") + (s.Stamina != 0 ? " · " + T("энергия ") + Js.Str(s.Stamina) : "") + "[/c][/s]" : "");
      // ульта: кнопка выбора или «✓ выбрана»
      string btn = null; bool chosen = false;
      if (isUlt) { bool open = s.Lvl == 0 || PF.AltOpen(Pr, id, sid); if (owned && open) { if (sid == curUlt) chosen = true; else btn = T("Выбрать ульту"); } }
      if (chosen) text += "\n[b][s=14][c=#8dff9e]" + T("✓ выбрана") + "[/c][/s][/b]";
      double tw = w - 16 - 42 - 8, th = G2Text(text, 0, 0, tw, 16, Kit.Text, false, "left", 1.3);
      double ch = 8 + Math.Max(42, th + (btn != null ? 4 + 30 : 0)) + 8;
      if (draw) {
        var cb = new Box(x, y, w, ch);
        if (G2Vis(cb)) {
          if (lk) K.G.GlobalAlpha = 0.55;
          G2Plate(cb, use ? "#3fd6e0" : "#4d3626");
          var ib = new Box(x + 8, y + 8, 42, 42); K.Rect(ib, "rgba(31,20,12,0.53)"); G2Img(UiIcons.Image(sid), ib.Inset(2));
          G2Text(text, x + 8 + 42 + 8, y + 8, tw, 16, Kit.Text, true, "left", 1.3);
          if (btn != null) {
            double bw2 = G2BtnW(btn); string u = sid;
            if (G2Btn("ult_" + sid, new Box(x + 8 + 42 + 8, y + 8 + th + 4, bw2, 30), btn, "go", false, 15)) G2PickUlt(id, u);
          }
          K.G.GlobalAlpha = 1;
        }
      }
      y += ch + 8;
    };
    sk(h.Special, T("НАВЫК"), active, false);
    if (h.Extra != null) foreach (var s in h.Extra) sk(s, T("ДОП."), false, false);
    if (h.Alt != null) foreach (var s in h.Alt) sk(s, T("НАВЫК"), false, false);
    var ults = new List<string> { h.Ult }; if (h.AltUlt != null) ults.AddRange(h.AltUlt);
    foreach (var u in ults) sk(u, T("УЛЬТА"), u == curUlt, true);
    y -= 10;
    string note = T("Навыки героя выбираются для каждого оружия в окне «Снаряжение».");
    double nh = G2Text(note, 0, 0, w, 15, Kit.Muted, false);
    if (draw) G2Text(note, x, y, w, 15, Kit.Muted, true);
    y += nh + 8;
    // серия атак
    var hits = new List<string>(); foreach (var v in h.Auto.Hits) hits.Add(Js.Str(G2Round(v * 100)) + "%");
    string series = "[b][s=17][c=#ffffff]" + T("Серия атак") + "[/c][/s][/b]\n[s=15][c=#cdb79b]" + string.Join(" / ", hits) + T(", интервал ") + Js.Str(h.Auto.Interval) + T(" с. ") + h.Desc + "[/c][/s]";
    double stw = w - 16 - 42 - 8, sh = G2Text(series, 0, 0, stw, 16, Kit.Text, false, "left", 1.3), sch = 8 + Math.Max(42, sh) + 8;
    if (draw) {
      var cb = new Box(x, y, w, sch);
      if (G2Vis(cb)) { G2Plate(cb); K.Label("⚔", x + 8 + 21, y + 8 + 21, K.Hand(22, 600), Kit.Text, "center", "middle"); G2Text(series, x + 58, y + 8, stw, 16, Kit.Text, true, "left", 1.3); }
    }
    y += sch + pad;
    return y - r.Y;
  }
  void G2PickUlt(string id, string u) {
    string e = PF.SetUlt(Pr, id, u);
    if (e != null) { Say(e); return; }
    Snd("pick"); Game.Save();
    if (W != null) W.RefreshPlayerStats();
    Say(T("Ульта: ") + D.Skills[u].Name); G2ShowHero(id);
  }
  // Сцена (heroStage): прожектор, постамент, вихрь шарфа, герой крупно (кадр спрайта по направлению, лёгкое покачивание);
  // нажатие поворачивает героя (вниз → вправо → вверх → влево). Подсказка и кнопка покупки/выбора — поверх.
  void G2HeroStage(HeroDef h, Box r) {
    if (!G2Vis(r)) return;
    var g = K.G; bool locked = !Pr.OwnedHeroes.Contains(h.Id);
    double t = g2Clock.Elapsed.TotalSeconds - g2StageT0, W0 = r.W, H = r.H, cx = r.X + W0 / 2, bas = r.Y + H * 0.72;
    g.Save(); g.BeginPath(); g.Rect(r.X, r.Y, r.W, r.H); g.Clip();
    var beam = g.CreateLinearGradient(0, r.Y, 0, bas);
    beam.AddColorStop(0, "rgba(255,220,160,0)"); beam.AddColorStop(1, "rgba(255,220,160,0.22)");
    g.FillStyle = beam; g.BeginPath(); g.MoveTo(cx - 30, r.Y); g.LineTo(cx + 30, r.Y); g.LineTo(cx + W0 * 0.28, bas); g.LineTo(cx - W0 * 0.28, bas); g.ClosePath(); g.Fill();
    // постамент
    g.FillStyle = "#2c2838"; g.BeginPath(); g.Ellipse(cx, bas + 10, W0 * 0.24, 22, 0, 0, Math.PI * 2); g.Fill();
    g.FillStyle = "#4a4458"; g.BeginPath(); g.Ellipse(cx, bas, W0 * 0.24, 20, 0, 0, Math.PI * 2); g.Fill();
    g.FillStyle = "#7a7290"; g.BeginPath(); g.Ellipse(cx, bas - 3, W0 * 0.22, 15, 0, 0, Math.PI * 2); g.Fill();
    // красный шарф-вихрь за героем
    g.Save(); g.GlobalAlpha = 0.55;
    var sc = new[] { "#a81b22", "#d42a2f", "#7a1218" };
    for (int i = 0; i < 3; i++) {
      g.StrokeStyle = sc[i]; g.LineWidth = 10 - i * 2;
      g.BeginPath(); g.Ellipse(cx, bas - H * 0.28, W0 * (0.2 + i * 0.05), H * (0.1 + i * 0.03), Math.Sin(t * 0.4 + i) * 0.3, t * (0.5 + i * 0.2), t * (0.5 + i * 0.2) + 2.4); g.Stroke();
    }
    g.Restore();
    var fr = Assets.Frame(h.Sprite, g2HeroDir);
    if (fr != null && fr.H > 0) {
      double HH = Math.Min(H * 0.6, 300), WW = HH * fr.W / fr.H, bob = Math.Sin(t * 2.2) * 3, br = 1 + Math.Sin(t * 2.4) * 0.01;
      var pv = fr.Pivot ?? new[] { 0.5, 1.0 };
      g.Save(); g.Translate(cx, bas - 4 + bob);
      if (fr.Flip) g.Scale(-1, 1);
      g.Scale(1, br);
      g.ImageSmoothingEnabled = false;
      if (locked) g.Filter = "brightness(0.08)";
      g.DrawImage(fr.Img, -WW * pv[0], -HH * pv[1], WW, HH);
      g.Restore();
      if (locked) K.Label("?", cx, bas - HH * 0.45, K.Pix(28), "#ffffff", "center", "alphabetic");
    }
    g.Restore();
    // подсказка (на узком экране её нет)
    if (K.Vh >= 450) {
      string tip = T("Нажмите на героя, чтобы повернуть его");
      double tw = Math.Min(200, W0 - 16) - 16, th = G2Text(tip, 0, 0, tw, 15, "#cfc4b4", false, "left", 1.25);
      double tww = 0; foreach (var ln in K.Wrap(tip, K.Hand(15, 500), tw)) tww = Math.Max(tww, K.Measure(ln, K.Hand(15, 500)));
      var tb = new Box(r.R - 8 - tww - 16, r.Y + 8, tww + 16, th + 12);
      K.Rect(tb, "rgba(0,0,0,0.53)"); G2Text(tip, tb.X + 8, tb.Y + 6, tww + 1, 15, "#cfc4b4", true, "left", 1.25);
    }
    // кнопка: купить / выбрать / в игре
    bool owned = !locked, active = Pr.ActiveHero == h.Id;
    double bw = Math.Min(W0 - 20, 210), bh = 46, by = r.B - 6 - bh;
    var bb = new Box(cx - bw / 2, by, bw, bh);
    if (!owned) {
      bool z = h.Currency == "zcoin"; double money = z ? Pr.Zcoin : Pr.Coins;
      K.Label(Js.Str(h.Price) + (z ? " zC" : " ◉"), cx, by - 6 - 9, K.Pix(15), z ? "#d9b4ff" : "#ffd23f", "center", "middle", "#000000", 2);
      if (G2Btn("buy", bb, T("КУПИТЬ"), z ? "zc" : "go", money < h.Price, 17)) G2BuyHero(h.Id);
    } else if (!active) {
      if (G2Btn("pick", bb, T("ВЫБРАТЬ"), "cyan", false, 17)) G2PickHero(h.Id);
    } else G2Btn("ingame", bb, T("В ИГРЕ ✓"), "cyan", true, 17);
    // нажатие по сцене — повернуть героя
    if (P.HitBox("stage", r)) { var dirs = new[] { "down", "right", "up", "left" }; g2HeroDir = dirs[(Array.IndexOf(dirs, g2HeroDir) + 1) % 4]; Snd("click"); }
  }
  void G2BuyHero(string id) {
    var h = D.Heroes[id];
    string e = PF.BuyHero(Pr, id);
    if (e != null) { Say(e); Snd("hurt"); return; }
    Snd("buy"); Say(T("Новый герой: ") + h.Name);
    Game.Save();
    // на постаменте лобби герой «оживает»
    var n = W != null ? W.Npcs.Find((o) => o.HeroId == id) : null;
    if (n != null) { n.Locked = false; n.Filter = null; n.Role = T("Выбрать героя"); W.Emit("fx", new GameEvent { Kind = "sparkle", X = n.X, Y = n.Y - 30, Color = "#ffd23f" }); }
    G2ShowHero(id);
  }
  void G2PickHero(string id) {
    Pr.ActiveHero = id; Pr.Party = (Pr.Party ?? new List<string>()).FindAll((x) => x != id);
    Snd("select"); HeroChanged(false);
  }
  // Нижняя полоса: стрелки, ростер героев, «СТАРТ ▶».
  void G2HeroBottom(List<string> list, string id, Box r) {
    if (!G2Vis(r)) return;
    bool owned = Pr.OwnedHeroes.Contains(id), active = Pr.ActiveHero == id;
    int i = list.IndexOf(id), n = list.Count;
    Action<string> go = (k) => { Snd("click"); g2HeroDir = "down"; G2ShowHero(k); };
    double sw = 150, sx = r.R - sw;
    var prev = new Box(r.X, r.Cy - 28, 44, 56); var next = new Box(sx - 10 - 44, r.Cy - 28, 44, 56);
    // ростер по центру между стрелками
    double av = 54, ag = 8, rl = prev.R + 10, rr = next.X - 10, need = n * av + (n - 1) * ag;
    if (need > rr - rl) { av = Math.Max(30, (rr - rl - (n - 1) * ag) / Math.Max(1, n)); need = n * av + (n - 1) * ag; }
    double ax = (rl + rr) / 2 - need / 2;
    for (int k = 0; k < n; k++) {
      string hid = list[k]; bool on = hid == id, lock_ = !Pr.OwnedHeroes.Contains(hid), cur = hid == Pr.ActiveHero;
      var b = new Box(ax + k * (av + ag), r.Cy - av / 2 - (on ? 4 : 0), av, av);
      K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "#3a2a1e");
      if (lock_) K.G.GlobalAlpha = 0.7;
      G2ImgTop(G2Sprite(D.Heroes[hid].Sprite), new Box(b.X, b.Y, b.W, b.H * 1.35), b, lock_ ? "brightness(0)" : null);
      K.G.GlobalAlpha = 1;
      K.Border(b, on ? 3 : 2, on ? "#ffd23f" : "#5e432b");
      if (cur) K.Label("★", b.R - 2, b.Y + 1, K.Hand(15, 700), "#3fd6e0", "right", "top", "#000000", 1);
      if (P.HitBox("av_" + hid, b)) go(hid);
    }
    K.Label("◀", prev.Cx, prev.Cy, K.Pix(26), "#ffffff", "center", "middle", "#000000", 3);
    K.Label("▶", next.Cx, next.Cy, K.Pix(26), "#ffffff", "center", "middle", "#000000", 3);
    if (n > 0 && P.HitBox("prev", prev)) go(list[((i - 1) % n + n) % n]);
    if (n > 0 && P.HitBox("next", next)) go(list[(i + 1) % n]);
    if (G2Btn("start", new Box(sx, r.Cy - 28, sw, 56), T("СТАРТ ▶"), "tan", !owned, 17)) {
      if (!owned) return;
      if (!active) G2PickHero(id); else { Snd("click"); Close(); }
    }
  }

  // ---------- таланты героя (panelTalents) ----------
  // «◀» на месте крестика: назад к карточке героя (рисуется последним — после всех кнопок окна).
  void G2BackButton(string id) {
    var x = new Box(g2Win.R - 46, g2Win.Y + 10, 34, 34);
    K.Rect(new Box(x.X - 2, x.Y - 2, 38, 38), Kit.Wd0); K.Rect(x, Kit.Tan); K.Rect(new Box(x.X, x.B - 3, 34, 3), "#8a6440");
    K.Label("◀", x.Cx, x.Cy, K.Hand(17, 700), Kit.Wd0, "center", "middle");
    if (K.Click(g2Name + ":back", x)) { Snd("click"); G2ShowHero(id); }
  }
  void DrawTalents() {
    string heroId = g2HeroView ?? Pr.ActiveHero;
    var h = D.Heroes[heroId]; bool owned = Pr.OwnedHeroes.Contains(heroId);
    var pts = PF.TalentPoints(Pr, heroId); var t = Pr.Talents != null ? Pr.Talents[heroId] : null; double lvl = PF.HeroLevel(Pr, heroId);
    G2Begin("talents", true);
    P.Head(T("Таланты") + " · " + h.Name, T("Свободных очков: ") + "[b]" + Js.Str(pts.Free) + "[/b] / " + Js.Str(pts.Total) + T(" · очко за каждый уровень героя"), false);
    if (!owned) P.Text(T("Купите героя, чтобы изучать таланты"), 16, Kit.Muted, "center");
    // три колонки веток
    var branches = D.Sys.TalentBranches.Keys;
    var cols = new List<List<TalentDef>>();
    foreach (var b in branches) cols.Add(D.Sys.Talents != null ? D.Sys.Talents.FindAll((x) => x.Branch == b) : new List<TalentDef>());
    int nc = K.Vw < 640 ? 1 : Math.Max(1, branches.Count);
    double gap = 8, cw = (P.Inner - (nc - 1) * gap) / nc;
    Func<TalentDef, string> textOf = (x) => {
      double r = t != null ? U.Or(t[x.Id], 0) : 0; bool lock_ = lvl < x.Lvl;
      return "[b][s=14][c=#ffffff]" + x.Name + "[/c][/s][/b] [s=11][c=#ffd23f]" + new string('●', (int)r) + "[/c][c=#5a4a3a]" + new string('●', (int)Math.Max(0, x.Max - r)) + "[/c][/s]\n[s=12][c=#d8c8b0]" + x.Desc + (lock_ ? " · " + T("с ур. ") + Js.Str(x.Lvl) : "") + "[/c][/s]";
    };
    Func<TalentDef, double> cardH = (x) => Math.Max(40, G2Text(textOf(x), 0, 0, cw - 48, 14, Kit.Text, false, "left", 1.25) + 12);
    Func<int, double> colH = (c) => { double hh = 24; foreach (var x in cols[c]) hh += cardH(x) + 6; return hh; };
    Action<int, double, double> drawCol = (c, x0, y0) => {
      K.Label(D.Sys.TalentBranches[branches[c]], x0, y0 + 10, K.Hand(16, 700), "#ffd23f", "left", "middle");
      double y = y0 + 24;
      foreach (var x in cols[c]) {
        double ch = cardH(x), r = t != null ? U.Or(t[x.Id], 0) : 0; bool lock_ = lvl < x.Lvl, can = owned && !lock_ && r < x.Max && pts.Free > 0;
        var cb = new Box(x0, y, cw, ch);
        if (G2Vis(cb)) {
          if (lock_) K.G.GlobalAlpha = 0.5;
          G2Plate(cb, r > 0 ? "#c98b23" : "#4d3626");
          G2Text(textOf(x), x0 + 8, y + 6, cw - 48, 14, Kit.Text, true, "left", 1.25);
          string tid = x.Id;
          if (G2Btn("tal_" + x.Id, new Box(cb.R - 6 - 30, cb.Cy - 15, 30, 30), "+", "go", !can, 17)) G2LearnTalent(heroId, tid);
          K.G.GlobalAlpha = 1;
        }
        y += ch + 6;
      }
    };
    if (nc == 1) for (int c = 0; c < cols.Count; c++) { int cc = c; P.Block("tc" + c, colH(c), (b) => drawCol(cc, b.X, b.Y)); }
    else {
      double hh = 0; for (int c = 0; c < cols.Count; c++) hh = Math.Max(hh, colH(c));
      P.Block("tg", hh, (b) => { for (int c = 0; c < cols.Count; c++) drawCol(c, b.X + c * (cw + gap), b.Y); });
    }
    // сброс
    string rl = T("Сбросить за ") + Js.Str(PF.TALENT_RESET) + " ◉";
    if (P.Button("reset", rl, "tan", !U.Truthy(pts.Spent))) {
      Ask(T("Сбросить все таланты героя? Очки вернутся."), rl, () => {
        string e = PF.ResetTalents(Pr, heroId); if (e != null) { Say(e); return; }
        Snd("coin"); Game.Save(); if (W != null) W.RefreshPlayerStats();
      });
    }
    G2BackButton(heroId);
    P.End();
  }
  void G2LearnTalent(string heroId, string tid) {
    string e = PF.LearnTalent(Pr, heroId, tid);
    if (e != null) { Say(e); Snd("hurt"); return; }
    Snd("levelup"); Game.Save();
    if (W != null) W.RefreshPlayerStats();
  }

  // ---------- путь развития: дерево навыка (panelTree) ----------
  // Корень (сам навык) внизу, ранги I и II вверх, на ранге III — развилка A / B, сверху — IV. Изученное светится голубым,
  // доступное — золотой рамкой. Слева — навыки героя, справа — выбранный узел, цена и кнопки (up_<навык>, up_<навык>_a / _b).
  string g2TreeSkill, g2TreeNode;
  static readonly object[][] TreeNodes = { new object[] { "I", 300.0, 330.0 }, new object[] { "II", 300.0, 230.0 }, new object[] { "IIIA", 190.0, 135.0 }, new object[] { "IIIB", 410.0, 135.0 }, new object[] { "IV", 300.0, 45.0 } };
  static readonly string[][] TreeLinks = { new[] { "root", "I" }, new[] { "I", "II" }, new[] { "II", "IIIA" }, new[] { "II", "IIIB" }, new[] { "IIIA", "IV" }, new[] { "IIIB", "IV" } };
  string[] TreeNodeInfo(string k) {
    switch (k) {
      case "I": return new[] { T("Ранг I"), T("Основа") };
      case "II": return new[] { T("Ранг II"), T("+10% силы") };
      case "IIIA": return new[] { T("Ранг III-A"), T("Радиус +25%") };
      case "IIIB": return new[] { T("Ранг III-B"), T("Перезарядка −20%") };
      default: return new[] { T("Ранг IV"), T("+15% и усиление") };
    }
  }
  static string TreeState(string k, double r, string branch) {
    if (k == "IIIA" || k == "IIIB") { string b = k == "IIIA" ? "a" : "b"; return r >= 3 ? (branch == b ? "got" : "off") : r == 2 ? "next" : "off"; }
    double rank = k == "I" ? 1 : k == "II" ? 2 : 4;
    return r >= rank ? "got" : r + 1 == rank ? "next" : "off";
  }
  void DrawTree() {
    string heroId = g2HeroView ?? Pr.ActiveHero;
    var h = D.Heroes[heroId]; bool owned = Pr.OwnedHeroes.Contains(heroId);
    var ids = new List<string> { h.Special };
    if (h.Extra != null) ids.AddRange(h.Extra);
    if (h.Alt != null) foreach (var s in h.Alt) if (PF.AltOpen(Pr, heroId, s)) ids.Add(s);
    ids.Add(h.Ult);
    if (h.AltUlt != null) foreach (var s in h.AltUlt) if (PF.AltOpen(Pr, heroId, s)) ids.Add(s);
    if (heroId == Pr.ActiveHero) foreach (var s in new List<string>(Pr.OwnedSkills)) if (!ids.Contains(s) && D.Skills[s] != null) ids.Add(s);
    ids = ids.FindAll((s) => D.Skills[s] != null);
    string sid = ids.Contains(g2TreeSkill) ? g2TreeSkill : ids[0]; var sk = D.Skills[sid];
    double tok = PF.Count(Pr, "skill_token");
    var pw = PF.SkillPower(Pr, sid); double r = pw.Rank; var cost = PF.SkillUpgradeCost(Pr, sid);
    string nextKey = r >= 4 ? "IV" : r == 2 ? "IIIA" : r == 0 ? "I" : r == 1 ? "II" : "IV";
    string sel = g2TreeSkill == sid && g2TreeNode != null ? g2TreeNode : nextKey;
    var tabs = new List<TabDef>(); foreach (var k in ids) tabs.Add(new TabDef(k, D.Skills[k].Name));
    bool back = P.BeginSide("tree", T("Путь развития") + " · " + h.Name, T("Жетоны навыка: ") + Js.Str(tok), "sk", tabs, sid, (k) => { g2TreeSkill = k; g2TreeNode = null; },
      (fb) => RichText.Draw(K, T("Жетоны навыка дают боссы, награды и Бездна. На ранге III выберите ветку."), fb.X + 16, fb.Cy - 9, fb.W - 32, 14, "#b5a487", "center"), 330);
    // дерево: виртуальное поле 600×520, вписанное в тело окна
    P.Block("tree_" + sid, P.BodyH - 8, (b) => {
      var gr = K.G.CreateRadialGradient(b.Cx, b.Y + b.H * 0.6, 10, b.Cx, b.Y + b.H * 0.6, Math.Max(b.W, b.H) * 0.7);
      gr.AddColorStop(0, "#12304a"); gr.AddColorStop(0.6, "#081424"); gr.AddColorStop(1, "#050b16");
      K.G.FillStyle = gr; K.G.FillRect(b.X, b.Y, b.W, b.H);
      K.G.FillStyle = "rgba(63,184,255,0.05)";
      for (double gx = b.X; gx < b.R; gx += 28) K.G.FillRect(gx, b.Y, 1, b.H);
      for (double gy = b.Y; gy < b.B; gy += 28) K.G.FillRect(b.X, gy, b.W, 1);
      double k0 = Math.Min(b.W / 600, b.H / 520), ox = b.Cx - 300 * k0, oy = b.Y + (b.H - 520 * k0) / 2;
      Func<string, double[]> pos = (key) => {
        if (key == "root") return new[] { ox + 300 * k0, oy + 450 * k0 };
        foreach (var n in TreeNodes) if ((string)n[0] == key) return new[] { ox + (double)n[1] * k0, oy + (double)n[2] * k0 };
        return new[] { 0.0, 0.0 };
      };
      Func<string, bool> lit = (key) => key == "root" || TreeState(key, r, pw.Branch) == "got";
      foreach (var l in TreeLinks) {
        var a = pos(l[0]); var c = pos(l[1]);
        bool on = lit(l[0]) && lit(l[1]), next = !on && lit(l[0]) && TreeState(l[1], r, pw.Branch) == "next";
        K.G.StrokeStyle = on ? "#6ff3ff" : next ? "rgba(255,210,63,0.55)" : "#22324a"; K.G.LineWidth = on ? 5 * k0 : 4 * k0; K.G.LineCap = "round";
        if (on) { K.G.ShadowColor = "#6ff3ff"; K.G.ShadowBlur = 8; }
        K.G.BeginPath(); K.G.MoveTo(a[0], a[1]); K.G.LineTo(c[0], c[1]); K.G.Stroke();
        K.G.ShadowBlur = 0;
      }
      double nr = 39 * k0, pulse = 0.5 + 0.5 * Math.Sin(g2Clock.Elapsed.TotalSeconds * 4.5);
      foreach (var n in TreeNodes) {
        string key = (string)n[0], st = TreeState(key, r, pw.Branch); var p = pos(key); var info = TreeNodeInfo(key);
        string ring = st == "got" ? "#6ff3ff" : st == "next" ? "#ffd23f" : "#2b3d55";
        if (st != "off") { K.G.FillStyle = st == "got" ? "rgba(111,243,255,0.25)" : "rgba(255,210,63," + Js.Str(Math.Round((0.15 + 0.2 * pulse) * 100) / 100) + ")"; K.G.BeginPath(); K.G.Arc(p[0], p[1], nr + 9 * k0, 0, Math.PI * 2); K.G.Fill(); }
        if (key == sel) { K.G.FillStyle = "#ffffff"; K.G.BeginPath(); K.G.Arc(p[0], p[1], nr + 7 * k0, 0, Math.PI * 2); K.G.Fill(); K.G.FillStyle = "#081424"; K.G.BeginPath(); K.G.Arc(p[0], p[1], nr + 4 * k0, 0, Math.PI * 2); K.G.Fill(); }
        K.G.FillStyle = ring; K.G.BeginPath(); K.G.Arc(p[0], p[1], nr, 0, Math.PI * 2); K.G.Fill();
        K.G.FillStyle = st == "got" ? "#0d3b52" : "#0b1626"; K.G.BeginPath(); K.G.Arc(p[0], p[1], nr - 3, 0, Math.PI * 2); K.G.Fill();
        K.Label(key == "IIIA" ? "III-A" : key == "IIIB" ? "III-B" : key, p[0], p[1], K.Pix(Math.Max(8, 11 * k0)), st == "got" ? "#eaffff" : st == "next" ? "#ffe9a8" : "#6d82a0", "center", "middle");
        string sf = K.Hand(Math.Max(11, 13 * k0), 600); double sw = K.Measure(info[1], sf) + 10;
        K.Rect(new Box(p[0] - sw / 2, p[1] + nr + 4, sw, 18), "rgba(5,11,22,0.85)");
        K.Label(info[1], p[0], p[1] + nr + 13, sf, st == "got" ? "#bff6ff" : "#8fa6c4", "center", "middle");
        if (P.HitBox("n_" + sid + "_" + key, new Box(p[0] - nr, p[1] - nr, nr * 2, nr * 2))) { Snd("click"); g2TreeSkill = sid; g2TreeNode = key; }
      }
      var rp = pos("root"); double rr = 50 * k0;
      K.G.FillStyle = "rgba(111,243,255,0.25)"; K.G.BeginPath(); K.G.Arc(rp[0], rp[1], rr + 10 * k0, 0, Math.PI * 2); K.G.Fill();
      K.G.FillStyle = "#6ff3ff"; K.G.BeginPath(); K.G.Arc(rp[0], rp[1], rr, 0, Math.PI * 2); K.G.Fill();
      K.G.FillStyle = "#0b2236"; K.G.BeginPath(); K.G.Arc(rp[0], rp[1], rr - 4, 0, Math.PI * 2); K.G.Fill();
      G2Img(UiIcons.Image(sid), new Box(rp[0] - rr * 0.62, rp[1] - rr * 0.62, rr * 1.24, rr * 1.24));
      K.Label(sk.Name, rp[0], rp[1] + rr + 14, K.Hand(Math.Max(13, 16 * k0), 700), "#eaffff", "center", "middle", "#000000", 2);
    });
    // справа: навык, выбранный узел, цена и кнопки
    P.InPane((p) => {
      var ib = new Box(p.X, p.Y, 56, 56); K.Rect(ib, "#0f0905"); K.Border(ib, 2, "#5e432b"); G2Img(UiIcons.Image(sid), ib.Inset(4));
      K.Label(sk.Name, ib.R + 10, p.Y + 16, K.Hand(18, 700), "#ffffff", "left", "middle");
      K.Label((sk.Type == "ult" ? T("ульта") : T("навык")) + " · " + T("ранг ") + (r >= 1 && r <= 4 ? new[] { "I", "II", "III", "IV" }[(int)r - 1] : "I") + (pw.Branch != null ? "-" + pw.Branch.ToUpperInvariant() : ""), ib.R + 10, p.Y + 40, K.Hand(14, 500), "#c9b89a", "left", "middle");
      double y = p.Y + 66;
      y += RichText.Draw(K, sk.Desc ?? "", p.X, y, p.W, 13, "#b5a487") + 8;
      var ni = TreeNodeInfo(sel); string nst = TreeState(sel, r, pw.Branch);
      var nb = new Box(p.X, y, p.W, 66);
      K.Rect(nb, "#0b1626"); K.Border(nb, 2, nst == "got" ? "#6ff3ff" : nst == "next" ? "#ffd23f" : "#2b3d55");
      K.Label(ni[0], nb.X + 10, nb.Y + 14, K.Hand(17, 700), "#eaffff", "left", "middle");
      K.Label(ni[1], nb.X + 10, nb.Y + 34, K.Hand(15, 600), "#bff6ff", "left", "middle");
      K.Label(nst == "got" ? T("Изучено") : nst == "next" ? T("Можно изучить") : T("Сначала предыдущий ранг"), nb.X + 10, nb.Y + 53, K.Hand(13, 500), "#8fa6c4", "left", "middle");
      y = nb.B + 12;
      if (!owned) { RichText.Draw(K, T("Купите героя, чтобы прокачивать его навыки"), p.X, y, p.W, 15, "#e8dcc4"); return; }
      if (cost == null) { K.Label(T("Максимальный ранг"), p.X, y + 8, K.Hand(16, 700), "#8dff9e", "left", "middle"); return; }
      bool can = tok >= cost.Tokens && Pr.Coins >= cost.Coins && PF.Count(Pr, cost.Mat) >= cost.N;
      K.Label(T("Следующий ранг: ") + new[] { "II", "III", "IV" }[Math.Max(0, Math.Min(2, (int)r - 1))], p.X, y + 8, K.Hand(13, 600), "#c9b89a", "left", "middle"); y += 22;
      Action<string, double, double> row = (name, have, need) => {
        var rb = new Box(p.X, y, p.W, 26); K.Rect(rb, "rgba(42,29,20,0.6)");
        K.Label(name, rb.X + 8, rb.Cy, K.Hand(14, 500), "#c9b89a", "left", "middle");
        K.Label(Js.Str(have) + " / " + Js.Str(need), rb.R - 8, rb.Cy, K.Hand(14, 700), have >= need ? "#7dff8a" : "#ff8a7a", "right", "middle");
        y += 30;
      };
      row(T("Жетоны навыка"), tok, cost.Tokens); row(D.Materials[cost.Mat].Name, PF.Count(Pr, cost.Mat), cost.N); row(T("Монеты"), Pr.Coins, cost.Coins);
      var ab = new Box(p.X, p.B - 44, p.W, 44);
      if (r == 2) {
        double hw = (ab.W - 10) / 2;
        if (P.PaneButton("up_" + sid + "_a", new Box(ab.X, ab.Y, hw, ab.H), "III-A", "go", !can)) G2UpgradeSkill(sid, "a");
        if (P.PaneButton("up_" + sid + "_b", new Box(ab.X + hw + 10, ab.Y, hw, ab.H), "III-B", "go", !can)) G2UpgradeSkill(sid, "b");
      } else if (P.PaneButton("up_" + sid, ab, T("Изучить ранг ") + new[] { "II", "III", "IV" }[Math.Max(0, Math.Min(2, (int)r - 1))], "go", !can)) G2UpgradeSkill(sid, null);
    });
    P.End();
    if (back) { Snd("click"); G2ShowHero(heroId); }
  }
  void G2UpgradeSkill(string sid, string branch) {
    string e = PF.UpgradeSkill(Pr, sid, branch);
    if (e != null) { Say(e); Snd("hurt"); return; }
    Snd("levelup"); Say(T("Навык улучшен!")); Game.Save();
    g2TreeNode = null;   // дерево: выбор — на следующий узел
    if (W != null) W.RefreshPlayerStats();
  }
}

}
