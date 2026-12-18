// Группа 2 «герои и снаряжение»: карточка героя (screens.js panelHero, heroStage, heroChanged), таланты (panelTalents),
// путь развития (panelTree), наставник (ui.js panelHeroes), снаряжение и склад (panelGear), гардероб (panelWardrobe).
// Здесь — подключение окон, общие помощники группы и окна снаряжения, гардероба и наставника;
// карточка героя, таланты и ветки навыков — в HubUi.Group2.Hero.cs.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  // ---------- подключение ----------
  static partial void RegisterGroup2(List<string> l) {
    l.Add("hero"); l.Add("heroes"); l.Add("talents"); l.Add("tree"); l.Add("mentor");
    l.Add("gear"); l.Add("inventory"); l.Add("wardrobe");
  }
  partial void OpenGroup2(string action, Body obj, ref bool ok) {
    var npc = obj as Npc;
    switch (action) {
      // ui.openPanel: 'heroes' → panelHero(), 'hero' → panelHero(obj && obj.heroId)
      case "heroes": G2ShowHero(null); ok = true; break;
      case "hero": G2ShowHero(npc != null ? npc.HeroId : null); ok = true; break;
      // вложенные окна карточки героя и наставник (panelHeroes в JS открывается только из своего же heroChanged)
      case "talents": case "tree": {
        string id = npc != null && !string.IsNullOrEmpty(npc.HeroId) ? npc.HeroId : g2HeroView ?? Pr.ActiveHero;
        g2HeroView = id; Open = action; ok = true; break;
      }
      case "mentor": Open = "mentor"; ok = true; break;
      case "inventory": case "gear": Open = "gear"; ok = true; break;
      case "wardrobe": Open = "wardrobe"; ok = true; break;
    }
  }
  partial void DrawGroup2(ref bool drawn) {
    switch (Open) {
      case "hero": DrawHeroCard(); drawn = true; break;
      case "talents": DrawTalents(); drawn = true; break;
      case "tree": DrawTree(); drawn = true; break;
      case "mentor": DrawMentor(); drawn = true; break;
      case "gear": DrawGear(); drawn = true; break;
      case "wardrobe": DrawWardrobe(); drawn = true; break;
    }
  }
  // У окон группы нет незавершённых действий (onPanelClose); выбранная подсказка карточки сбрасывается,
  // а последний открытый герой (this.heroView), его поворот (this.heroDir) и вкладка наставника (this.heroTab) остаются, как в JS.
  partial void CloseGroup2() { g2Info = "passive"; }

  // ---------- общие помощники группы ----------
  Box g2Win, g2Body;   // рамка и тело окна (как в Panel.Begin) — для кнопок внутри своих блоков
  Box g2Clip;          // видимая область: тело окна или прокручиваемая колонка карточки героя
  string g2Name;
  void G2Begin(string name, bool wide, double height = 0) {
    P.Begin(name, wide, height);
    double w = Math.Min(wide ? 1040 : 520, K.Vw * 0.94);
    double h = height > 0 ? Math.Min(height, K.Vh - 20) : K.Vh - (K.Vh < 450 ? 16 : 60);
    g2Win = new Box(Math.Round(K.Vw / 2 - w / 2), Math.Round(K.Vh / 2 - h / 2), w, h);
    g2Body = new Box(g2Win.X + 16, g2Win.Y + 14, g2Win.W - 32, g2Win.H - 26);
    g2Clip = g2Body;
    g2Name = name;
  }
  bool G2Vis(Box r) { return r.B >= g2Clip.Y - 4 && r.Y <= g2Clip.B + 4; }
  // Кнопка внутри своего блока: не видна — не рисуется; наполовину за краем — не нажимается (как в Panel.Row).
  bool G2Btn(string key, Box r, string label, string kind = "tan", bool disabled = false, double size = 16) {
    double y0 = Math.Max(r.Y, g2Clip.Y), y1 = Math.Min(r.B, g2Clip.B);
    if (y1 - y0 <= 0) return false;
    return K.Button(g2Name + ":" + key, r, label, kind, disabled || y1 - y0 < r.H * 0.6, size);
  }
  // Нажатие по области внутри своего блока (обрезанной по видимой части).
  bool G2Hit(string key, Box r) {
    double y0 = Math.Max(r.Y, g2Clip.Y), y1 = Math.Min(r.B, g2Clip.B);
    return y1 - y0 > 0 && P.HitBox(key, new Box(r.X, y0, r.W, y1 - y0));
  }
  double G2BtnW(string label, double size = 15, double min = 54) { return Math.Max(min, K.Measure(label, K.Hand(size, 600)) + 22); }
  // Перевод фрагмента HTML из JS (ключ перевода — строка с разметкой, символ в символ): только текст между тегами.
  static string G2H(string htmlKey) {
    string s = Regex.Replace(T(htmlKey), "<[^>]*>", "");
    int gt = s.LastIndexOf('>'); if (gt >= 0) s = s.Substring(gt + 1);
    int lt = s.IndexOf('<'); if (lt >= 0) s = s.Substring(0, lt);
    return s;
  }
  // Карточка .hcard/.irow: тёмный контур, заливка, рамка (on — золотая).
  void G2Card(Box r, string border = "#5e432b", string fill = "#2a1d14") {
    K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0); K.Rect(r, fill); K.Border(r, 2, border);
  }
  // Плашка .setcard/.hs-skill: полупрозрачная заливка и рамка внутрь.
  void G2Plate(Box r, string border = "#4d3626") { K.Rect(r, "rgba(31,20,12,0.6)"); K.Border(r, 2, border); }
  // Картинка «contain» по центру прямоугольника (filter — CSS-фильтр, как style="filter:…").
  void G2Img(IImage img, Box r, string filter = null) {
    if (img == null || img.Width <= 0 || img.Height <= 0) return;
    double k = Math.Min(r.W / img.Width, r.H / img.Height), w = img.Width * k, h = img.Height * k;
    K.G.Save(); K.G.ImageSmoothingEnabled = k < 1;   // крупная картинка уменьшается сглаженно, мелкая — пиксель в пиксель
    if (!string.IsNullOrEmpty(filter)) K.G.Filter = filter;
    K.G.DrawImage(img, r.Cx - w / 2, r.Cy - h / 2, w, h);
    K.G.Restore();
  }
  // Картинка «cover» с привязкой к верху (object-fit: cover; object-position: top), обрезана по clip.
  void G2ImgTop(IImage img, Box r, Box clip, string filter = null) {
    if (img == null || img.Width <= 0 || img.Height <= 0) return;
    double k = Math.Max(r.W / img.Width, r.H / img.Height), w = img.Width * k, h = img.Height * k;
    K.G.Save(); K.G.BeginPath(); K.G.Rect(clip.X, clip.Y, clip.W, clip.H); K.G.Clip();
    K.G.ImageSmoothingEnabled = false;
    if (!string.IsNullOrEmpty(filter)) K.G.Filter = filter;
    K.G.DrawImage(img, r.Cx - w / 2, r.Y, w, h);
    K.G.Restore();
  }
  IImage G2Sprite(string sprite) { var f = Assets.Frame(sprite, "down"); return f != null ? f.Img : null; }
  double G2Text(string s, double x, double y, double w, double size, string color, bool draw, string align = "left", double lineK = 1.25) {
    return RichText.Draw(K, s, x, y, w, size, color, align, draw, lineK);
  }
  void G2Tag(string text, double x, double y, string color = "#49d2a2", double size = 15) { K.Label(text, x, y, K.Hand(size, 800), color, "center", "middle"); }
  // Сетка карточек (.hgrid, .stacks): колонки auto-fill по минимальной ширине, высота ряда — по самой высокой карточке.
  void G2Grid(string key, int n, double minW, double gap, Func<int, double, double> measure, Action<int, Box> draw) {
    if (n <= 0) return;
    double W = P.Inner;
    int cols = Math.Max(1, (int)Math.Floor((W + gap) / (minW + gap)));
    double cw = (W - (cols - 1) * gap) / cols;
    int rows = (n + cols - 1) / cols;
    var rh = new double[rows];
    for (int i = 0; i < n; i++) rh[i / cols] = Math.Max(rh[i / cols], measure(i, cw));
    double total = (rows - 1) * gap; foreach (var h in rh) total += h;
    P.Block(key, total, (b) => {
      double y = b.Y;
      for (int r = 0; r < rows; r++) {
        for (int c = 0; c < cols; c++) {
          int i = r * cols + c; if (i >= n) break;
          var box = new Box(b.X + c * (cw + gap), y, cw, rh[r]);
          if (G2Vis(box)) draw(i, box);
        }
        y += rh[r] + gap;
      }
    });
  }
  static double G2Round(double v) { return Math.Floor(v + 0.5); }   // Math.round из JS
  static string G2Roman(double rank) { var R = new[] { "I", "II", "III", "IV" }; int i = (int)rank - 1; return i >= 0 && i < R.Length ? R[i] : "undefined"; }
  static string G2Next(double rank) { var R = new[] { "II", "III", "IV" }; int i = (int)rank - 1; return i >= 0 && i < R.Length ? R[i] : "undefined"; }

  // ---------- снаряжение: два оружия с собой и навык к каждому, броня, склад (ui.js panelGear) ----------
  // diff(a, b): «▲3» / «▼3», равные — пусто.
  static string G2Diff(double a, double b) { return a == b ? "" : (a > b ? "▲" : "▼") + Js.Str(Math.Abs(a - b)); }
  void G2GearRedraw() { Game.Save(); if (W != null) W.RefreshPlayerStats(); Snd("pick"); }
  void DrawGear() {
    var st = PF.HeroStats(Pr, null, false); var hero = D.Heroes[Pr.ActiveHero];
    G2Begin("gear", true);
    P.Head(T("Снаряжение"), hero.Name + T(" · ур. ") + Js.Str(PF.HeroLevel(Pr)) + " · HP " + Js.Str(st.MaxHp) + " · DEF " + Js.Str(st.Def) + T(" · на складе ") + Js.Str(Pr.Items.Count) + "/" + Js.Str(PF.INV_CAP));
    P.Text(T("В забег берутся два оружия — меняются одной кнопкой. Новое оружие подбирается в данже кнопкой атаки."), 15, Kit.Muted);
    // комплекты
    double gap = 9, W2 = P.Inner, cw = K.Vw < 620 ? W2 : (W2 - gap) / 2;
    double h0 = G2SetCard(0, new Box(0, 0, cw, 0), false), h1 = G2SetCard(1, new Box(0, 0, cw, 0), false);
    if (K.Vw < 620) {
      P.Block("set0", h0, (b) => G2SetCard(0, new Box(b.X, b.Y, cw, h0), true));
      P.Block("set1", h1, (b) => G2SetCard(1, new Box(b.X, b.Y, cw, h1), true));
    } else {
      double hh = Math.Max(h0, h1);
      P.Block("sets", hh, (b) => { G2SetCard(0, new Box(b.X, b.Y, cw, hh), true); G2SetCard(1, new Box(b.X + cw + gap, b.Y, cw, hh), true); });
    }
    // склад: сначала оружие, потом по силе (atk || def) по убыванию; сортировка устойчивая, как Array.sort
    P.Section(G2H("<div class=\"cols\"><div class=\"col\"><h3>Склад</h3><div class=\"list\">"));
    var w = PF.WeaponStatsOf(Pr);
    Func<ItemInst, double> power = (it) => { var d = PF.ItemDefOf(it.Id); var wd = d as WeaponDef; var ad = d as ArmorDef; return wd != null && wd.Atk != 0 ? wd.Atk : ad != null ? ad.Def : double.NaN; };
    var sorted = Pr.Items.OrderByDescending((it) => D.Weapons[it.Id] != null ? 1 : 0).ThenByDescending(power).ToList();
    foreach (var it in sorted) {
      var def = PF.ItemDefOf(it.Id); string uid = it.Uid;
      var right = new List<RowWidget>();
      if (D.Weapons[it.Id] != null) {
        string cmp = G2Diff(G2Round(((WeaponDef)def).Atk * (1 + D.Upgrade.AtkPerLevel * it.Plus)), w.Atk);
        if (cmp != "") right.Add(RowWidget.Label(cmp));
        for (int n = 0; n < 2; n++) {
          int slot = n;
          if (Pr.Sets[n].Weapon == uid) right.Add(RowWidget.Label(G2H("<span class=\"activeTag\">Оружие ") + Js.Str(n + 1)));
          else right.Add(RowWidget.Btn("set" + n, G2H("\">Взять ") + Js.Str(n + 1), () => { PF.SetWeapon(Pr, slot, uid); G2GearRedraw(); }));
        }
      } else {
        bool head = PF.IsHelmet(it.Id); var cur = head ? PF.HelmetDefOf(Pr) : PF.ArmorDefOf(Pr);
        if (uid == Pr.Equip.Armor || uid == Pr.Equip.Helmet) right.Add(RowWidget.Label(G2H("<div class=\"activeTag\">Надето</div>")));
        else {
          string cmp = G2Diff(((ArmorDef)def).Def, cur != null ? cur.Def : 0);
          if (cmp != "") right.Add(RowWidget.Label(cmp));
          right.Add(RowWidget.Btn("eq", G2H("\">Надеть</button>"), () => { PF.Wear(Pr, uid); G2GearRedraw(); }));
        }
      }
      ItemRow("gi_" + uid, it.Id, it, right);
    }
    // материалы и зелья
    P.Section(G2H("</div></div><div class=\"col\"><h3>Материалы и зелья</h3><div class=\"stacks\">"));
    var stacks = new List<string>();
    foreach (var kv in Pr.Stacks) if (kv.Value > 0) stacks.Add(kv.Key);
    if (stacks.Count == 0) P.Text(G2H("<div class=\"empty\">Пусто</div>"), 16, Kit.Muted);
    else G2Grid("stk", stacks.Count, 84, 6, (i, cw2) => 8 + 40 + 4 + G2Text(G2StackName(stacks[i]), 0, 0, cw2 - 8, 13, Kit.Muted, false, "center", 1.15) + 8, (i, r) => {
      string id = stacks[i];
      G2Card(r);
      G2Img(UiIcons.Image(id), new Box(r.Cx - 20, r.Y + 8, 40, 40));
      K.Label(Js.Str(PF.Count(Pr, id)), r.R - 8, r.Y + 6, K.Hand(15, 800), "#ffcf4a", "right", "top");
      G2Text(G2StackName(id), r.X + 4, r.Y + 52, r.W - 8, 13, Kit.Muted, true, "center", 1.15);
    });
    P.End();
  }
  static string G2StackName(string id) { var d = PF.ItemDefOf(id); return d != null ? d.Name : id; }
  // Карточка комплекта (setCard): заголовок, оружие, выбор навыка (в JS — <select>; здесь — кнопки вариантов), предупреждение.
  double G2SetCard(int i, Box r, bool draw) {
    var s = Pr.Sets[i]; var inst = !string.IsNullOrEmpty(s.Weapon) ? PF.ItemByUid(Pr, s.Weapon) : null; string cur = PF.RunningSkill(Pr, i);
    string issue = !string.IsNullOrEmpty(s.Skill) ? PF.SkillIssue(Pr, s.Skill, i) : null;
    bool on = Pr.ActiveSet == i;
    double pad = 9, x = r.X + pad, y = r.Y + pad, w = r.W - pad * 2;
    if (draw) G2Plate(r, on ? "#ffcf4a" : "#4d3626");
    // заголовок
    string title = G2H("\"><h4>Оружие ") + Js.Str(i + 1) + (on ? T(" · в руках") : "");
    if (draw) K.Label(title, x, y + 11, K.Hand(18, 700), "#f8dcb6", "left", "middle");
    y += 22 + 6;
    // оружие
    if (inst != null) {
      var wd = D.Weapons[inst.Id];
      string txt = "[b]" + wd.Name + (inst.Plus > 0 ? " +" + Js.Str(inst.Plus) : "") + "[/b]\n[s=15][c=#cdb79b]" + PF.ArchOf(inst).Name + " · " + D.Elements[wd.El].Name + "[/c][/s]";
      double th = G2Text(txt, 0, 0, w - 42, 16, Kit.Text, false);
      double lh = Math.Max(34, th);
      if (draw) {
        K.Rect(new Box(x, y + lh / 2 - 17, 34, 34), "rgba(31,20,12,0.53)");
        G2Img(UiIcons.Image(inst.Id), new Box(x + 1, y + lh / 2 - 16, 32, 32));
        G2Text(txt, x + 42, y + lh / 2 - th / 2, w - 42, 16, Kit.Text, true);
      }
      y += lh + 5;
      // навык
      string lbl = G2H("<div class=\"setline\">Навык: <select data-setskill=\"");
      if (draw) K.Label(lbl, x, y + 13, K.Hand(16, 600), Kit.Text, "left", "middle");
      double bx = x + K.Measure(lbl, K.Hand(16, 600)) + 6, x0 = bx;
      foreach (var sid in PF.SkillChoices(Pr, i)) {
        string bad = PF.SkillIssue(Pr, sid, i), sl = D.Skills[sid].Name + (bad != null ? " — " + bad : "");
        double bw = Math.Min(w - (x0 - x), G2BtnW(sl, 15, 40));
        if (bx > x0 && bx + bw > x + w) { bx = x0; y += 32; }
        if (draw) {
          string skill = sid;
          if (G2Btn("sk" + i + "_" + sid, new Box(bx, y, bw, 26), sl, sid == cur ? "go" : "tan", bad != null || sid == cur, 15)) { PF.SetSkill(Pr, i, skill); G2GearRedraw(); }
        }
        bx += bw + 6;
      }
      y += 26 + 5;
    } else {
      string empty = G2H("<span class=\"small\">Пусто — выберите оружие ниже</span>");
      if (draw) K.Label(empty, x, y + 10, K.Hand(15, 600), Kit.Muted, "left", "middle");
      y += 20 + 5;
    }
    if (issue != null) {
      string warn = issue + T(" — действует запасной: ") + D.Skills[cur].Name;
      double wh = G2Text(warn, 0, 0, w, 15, "#ffc07a", false);
      if (draw) G2Text(warn, x, y, w, 15, "#ffc07a", true);
      y += wh + 5;
    }
    return y - r.Y + pad - 5;
  }

  // ---------- стилист и гардероб: только внешний вид (ui.js panelWardrobe) ----------
  void DrawWardrobe() {
    var S = D.Sys.Skins; var hero = D.Heroes[Pr.ActiveHero]; string cur = Pr.Skins.Hero[Pr.ActiveHero] ?? "";
    var img = G2Sprite(hero.Sprite);
    G2Begin("wardrobe", true);
    P.Head(T("Стилист и гардероб"), hero.Name + T(" · скины меняют только внешний вид · ") + Wallet());
    // первая карточка — обычный вид, затем скины (праздничные — только купленные)
    var ids = new List<string> { "" };
    foreach (var kv in S) {
      if ((!string.IsNullOrEmpty(kv.Value.Season) || kv.Value.Currency == "chest") && !Pr.Skins.Owned.Contains(kv.Key)) continue;   // праздничные — из лавки, особые — из сундуков
      if (!string.IsNullOrEmpty(kv.Value.Hero) && kv.Value.Hero != Pr.ActiveHero) continue;   // переодевание — только своему герою
      ids.Add(kv.Key);
    }
    G2Grid("skins", ids.Count, 150, 8, (i, cw) => 10 + 86 + 4 + 21 + 4 + 30 + 10, (i, r) => {
      string id = ids[i]; var s = id == "" ? null : S[id];
      bool worn = cur == id;
      G2Card(r, worn ? "#ffcf4a" : "#5e432b");
      if (s != null && !string.IsNullOrEmpty(s.Sprite)) G2Img(G2Sprite(s.Sprite), new Box(r.X + 10, r.Y + 10, r.W - 20, 86), null);
      else G2Img(img, new Box(r.X + 10, r.Y + 10, r.W - 20, 86), s != null ? s.Filter : null);
      string name = s == null ? G2H("\"><div class=\"hn\">Обычный</div>") : s.Name;
      K.Label(name, r.Cx, r.Y + 10 + 86 + 4 + 10, K.Hand(17, 800), Kit.Text, "center", "middle");
      double by = r.Y + 10 + 86 + 4 + 21 + 4;
      if (worn) { G2Tag(G2H("<div class=\"activeTag\">Надет</div>"), r.Cx, by + 15); return; }
      bool own = s == null || Pr.Skins.Owned.Contains(id);
      if (own) {
        string lbl = s == null ? G2H("<button class=\"btn sm go\" data-wear=\"\">Надеть</button>") : G2H("\">Надеть</button>");
        double bw = G2BtnW(lbl);
        if (G2Btn("wear_" + id, new Box(r.Cx - bw / 2, by, bw, 30), lbl, "go", false, 15)) {
          Pr.Skins.Hero[Pr.ActiveHero] = id; Game.Save(); if (W != null) W.RefreshPlayerStats(); Snd("pick");
        }
      } else {
        bool z = s.Currency == "zcoin";
        string lbl = Js.Str(s.Price) + (z ? " zC" : " ◉"); double bw = G2BtnW(lbl);
        string sid = id;
        if (G2Btn("sbuy_" + id, new Box(r.Cx - bw / 2, by, bw, 30), lbl, z ? "zc" : "tan", (z ? Pr.Zcoin : Pr.Coins) < s.Price, 15))
          Act(PF.BuySkin(Pr, sid), T("Скин куплен"));
      }
    });
    P.End();
  }

  // ---------- наставник: лавка героев и прокачка навыков (ui.js panelHeroes) ----------
  string g2HeroTab = "heroes";   // this.heroTab
  void DrawMentor() {
    string tab = g2HeroTab;
    G2Begin("mentor", true);
    P.Head(T("Герои"), Wallet());
    P.Tabs("ht", new[] {
      new TabDef("heroes", G2H("\" data-ht=\"heroes\">Герои</button><button class=\"tab")),
      new TabDef("skills", G2H("\" data-ht=\"skills\">Прокачка навыков</button></div>")),
    }, tab, (k) => g2HeroTab = k);
    if (tab == "heroes") G2MentorHeroes(); else G2MentorSkills();
    P.End();
  }
  void G2MentorHeroes() {
    var ids = D.HeroOrder;
    Func<string, string> line = (id) => { var h = D.Heroes[id]; return (Pr.OwnedHeroes.Contains(id) ? T("Уровень ") + Js.Str(PF.HeroLevel(Pr, id)) + " · " : "") + "HP " + Js.Str(h.Hp) + T(" · скор. ") + Js.Str(h.Speed); };
    G2Grid("hc", ids.Count, 150, 8, (i, cw) => {
      var h = D.Heroes[ids[i]];
      return 10 + 86 + 4 + 21 + 4 + G2Text(line(ids[i]), 0, 0, cw - 20, 15, Kit.Muted, false, "center") + 4 + Math.Max(30, G2Text(h.Desc, 0, 0, cw - 20, 15, Kit.Muted, false, "center")) + 4 + 32 + 10;
    }, (i, r) => {
      string id = ids[i]; var h = D.Heroes[id]; bool owned = Pr.OwnedHeroes.Contains(id), active = Pr.ActiveHero == id;
      if (!h.Art) K.G.GlobalAlpha = 0.5;
      G2Card(r, active ? "#ffcf4a" : "#5e432b");
      double y = r.Y + 10;
      if (h.Art) G2Img(G2Sprite(h.Sprite), new Box(r.X + 10, y, r.W - 20, 86));
      else K.Label("?", r.Cx, y + 43, K.Hand(40, 600), "#888899", "center", "middle");
      y += 86 + 4;
      K.Label(h.Name, r.Cx, y + 10, K.Hand(17, 800), Kit.Text, "center", "middle"); y += 21 + 4;
      y += G2Text(line(id), r.X + 10, y, r.W - 20, 15, Kit.Muted, true, "center") + 4;
      y += Math.Max(30, G2Text(h.Desc, r.X + 10, y, r.W - 20, 15, Kit.Muted, true, "center")) + 4;
      double by = r.B - 10 - 32;
      if (!h.Art) {
        var lb = new Box(r.X + 10, by, r.W - 20, 30); K.Rect(lb, "rgba(26,18,40,0.53)");
        K.Label(G2H("<div class=\"lockmsg\">Спрайт в разработке</div>"), lb.Cx, lb.Cy, K.Hand(15, 600), Kit.Muted, "center", "middle");
      } else if (active) G2Tag(G2H("<div class=\"activeTag\">Играете им</div>"), r.Cx, by + 15);
      else if (owned) {
        string lbl = G2H("\">Играть</button>"); double bw = G2BtnW(lbl);
        if (G2Btn("sel_" + id, new Box(r.Cx - bw / 2, by, bw, 30), lbl, "go", false, 15)) {
          Pr.ActiveHero = id; Pr.Party = (Pr.Party ?? new List<string>()).FindAll((x) => x != Pr.ActiveHero); HeroChanged(false);
        }
      } else {
        bool z = h.Currency == "zcoin"; string lbl = Js.Str(h.Price) + (z ? " zC" : " ◉"); double bw = G2BtnW(lbl);
        if (G2Btn("buyh_" + id, new Box(r.Cx - bw / 2, by, bw, 30), lbl, z ? "zc" : "tan", (z ? Pr.Zcoin : Pr.Coins) < h.Price, 15)) {
          string e = PF.BuyHero(Pr, id);
          if (e != null) Say(e); else { Snd("rare"); Say(T("Новый герой: ") + h.Name); Game.Save(); }
        }
      }
      K.G.GlobalAlpha = 1;
    });
  }
  void G2MentorSkills() {
    var hh = D.Heroes[Pr.ActiveHero];
    var ults = new List<string> { hh.Ult };
    if (hh.AltUlt != null) foreach (var u in hh.AltUlt) if (PF.AltOpen(Pr, hh.Id, u)) ults.Add(u);
    var choices = new List<string>();
    foreach (var s in PF.SkillChoices(Pr, 0).Concat(PF.SkillChoices(Pr, 1))) if (!choices.Contains(s)) choices.Add(s);
    choices.AddRange(ults);
    P.Text(G2H("<div class=\"psub\">Жетоны навыка дают боссы, награды и Бездна. Какой навык к какому оружию — выбирается в окне «Снаряжение».</div><div class=\"list\" style=\"margin-top:8px\">"), 16, Kit.Muted);
    int k = 0;
    foreach (var s in choices) {
      var d = D.Skills[s]; bool ult = d.Type == "ult";
      var pw = PF.SkillPower(Pr, s); var cost = PF.SkillUpgradeCost(Pr, s); string roman = G2Roman(pw.Rank);
      var right = new List<RowWidget>();
      string sid = s;
      if (cost != null) {
        bool can = PF.Count(Pr, "skill_token") >= cost.Tokens && Pr.Coins >= cost.Coins && PF.Count(Pr, cost.Mat) >= cost.N;
        string price = T("жетоны ") + Js.Str(PF.Count(Pr, "skill_token")) + "/" + Js.Str(cost.Tokens) + " · " + D.Materials[cost.Mat].Name + " " + Js.Str(PF.Count(Pr, cost.Mat)) + "/" + Js.Str(cost.N) + " · " + Js.Str(cost.Coins) + " ◉";
        right.Add(RowWidget.Label(price));
        if (pw.Rank == 2) {
          right.Add(RowWidget.Btn("a", G2H(">III: радиус +25%</button><button class=\"btn sm\" data-up=\""), () => Act(PF.UpgradeSkill(Pr, sid, "a"), T("Навык улучшен!")), "tan", !can));
          right.Add(RowWidget.Btn("b", G2H(">III: перезарядка −20%</button></div></div>"), () => Act(PF.UpgradeSkill(Pr, sid, "b"), T("Навык улучшен!")), "tan", !can));
        } else right.Add(RowWidget.Btn("up", G2H(">Ранг ") + G2Next(pw.Rank), () => Act(PF.UpgradeSkill(Pr, sid, null), T("Навык улучшен!")), "tan", !can));
      } else right.Add(RowWidget.Label(G2H("<span class=\"cnt\">МАКС</span>")));
      string tags = (ult ? " [c=#ff8ac0]" + G2H(" <span class=\"tagfb\">ульта</span>").Trim() + "[/c]" : "") + (!string.IsNullOrEmpty(d.Boss) ? " [c=#ff8ac0]" + G2H(" <span class=\"tagfb\">навык босса</span>").Trim() + "[/c]" : "");
      // название и ранг — в заголовке строки, метки — первой строкой описания
      P.Row("sk" + (k++) + "_" + s, UiIcons.Image(s), d.Name + "  " + roman, Kit.Text, (tags != "" ? "[b]" + tags.Trim() + "[/b]\n" : "") + d.Desc, right);
    }
  }
}

}
