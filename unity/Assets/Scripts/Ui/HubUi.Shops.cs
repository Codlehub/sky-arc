// Лавки хаба одним макетом (src/ui/shops.js): торговец, лавочница, кузнец. Слева — категории, в середине — плитки
// предметов с ценой, справа — выбранный предмет: характеристики (▲▼ — сравнение с надетым), «дерево» сборки
// (результат сверху, под ним материалы и монеты) и кнопка действия; снизу — что сейчас надето.
// Ключи нажатий: плитки — t_<…> (у слияния — fs_<uid>:sel), действия — buy_0 / sell_0, cr_<рецепт>:craft, up_<uid>:up,
// mdb_<uid>_<i> (смена свойства i, последняя — разборка), fuseGo_0; категории — ~mcat_<ключ>.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  string shopCat = "rec", shopCls = "all", shopSel, grocerCat = "all", grocerSel, smithSel;
  string g1SmithTab = "craft";
  List<string> g1FuseSel = new List<string>();

  // ---------- общий макет ----------
  bool MShopBegin(string name, string title, TabDef[] cats, string cat, Action<string> pick) {
    return P.BeginSide(name, title, Js.Str(Pr.Coins) + " ◉ · " + Js.Str(Pr.Zcoin) + " zC", "mcat", cats, cat, pick, EquipStrip, 330);
  }
  // Нижняя полоса: оружие 1 и 2 (в руках — подсвечено), броня, шлем.
  void EquipStrip(Box fb) {
    double r = fb.H * 0.36, x = fb.X + 20;
    string lf = K.Hand(16, 600);
    K.Label(T("Снаряжение"), x, fb.Cy, lf, "#d9c39a", "left", "middle");
    x += K.Measure(T("Снаряжение"), lf) + 16 + r;
    var slots = new[] { new[] { Pr.Sets[0].Weapon, T("Оружие 1"), Pr.ActiveSet == 0 ? "1" : "" }, new[] { Pr.Sets[1].Weapon, T("Оружие 2"), Pr.ActiveSet == 1 ? "1" : "" }, new[] { Pr.Equip.Armor, T("Броня"), "" }, new[] { Pr.Equip.Helmet, T("Шлем"), "" } };
    foreach (var s in slots) {
      var inst = string.IsNullOrEmpty(s[0]) ? null : PF.ItemByUid(Pr, s[0]);
      Circle(x, fb.Cy, r, s[2] == "1" ? "#f0b02a" : inst != null ? RarityColor(inst.Id) : "#5e432b", inst != null ? UiIcons.Image(inst.Id) : null);
      if (inst == null) K.Label(s[1], x, fb.Cy, K.Hand(10, 600), "#6d5a42", "center", "middle");
      else if (inst.Plus > 0) K.Label("+" + Js.Str(inst.Plus), x + r, fb.Cy - r + 4, K.Hand(12, 700), "#ffe08a", "right", "middle", "#000000", 1);
      x += r * 2 + 14;
    }
  }
  void Circle(double cx, double cy, double r, string ring, IImage icon) {
    K.G.FillStyle = Kit.Wd0; K.G.BeginPath(); K.G.Arc(cx, cy, r + 5, 0, Math.PI * 2); K.G.Fill();
    K.G.FillStyle = ring; K.G.BeginPath(); K.G.Arc(cx, cy, r + 3, 0, Math.PI * 2); K.G.Fill();
    K.G.FillStyle = "#0f0905"; K.G.BeginPath(); K.G.Arc(cx, cy, r, 0, Math.PI * 2); K.G.Fill();
    if (icon != null && icon.Width > 0) { double k = r * 1.5 / Math.Max(icon.Width, icon.Height); K.G.DrawImage(icon, cx - icon.Width * k / 2, cy - icon.Height * k / 2, icon.Width * k, icon.Height * k); }
  }
  ShopTile Tile(string key, string id, ItemInst inst, string price, string badge = null, bool dim = false, bool mark = false) {
    var def = PF.ItemDefOf(id);
    return new ShopTile { Key = key, Id = id, Name = def != null ? def.Name : id, Icon = UiIcons.Image(id), Color = RarityColor(id), Price = price, Badge = badge, Dim = dim, Mark = mark, Tag = inst };
  }
  static string Delta(double a, double b) { return a == b ? "" : a > b ? " [c=#7dff8a]▲" + Js.Str(a - b) + "[/c]" : " [c=#ff8a7a]▼" + Js.Str(b - a) + "[/c]"; }
  // Карточка предмета: значок, название, вид, характеристики со сравнением, описание. Возвращает низ нарисованного.
  double MDetail(Box p, string id, ItemInst inst) {
    var def = PF.ItemDefOf(id); string kind = PF.ItemKind(id);
    double y = p.Y;
    var ib = new Box(p.X, y, 64, 64);
    K.Rect(new Box(ib.X - 2, ib.Y - 2, ib.W + 4, ib.H + 4), Kit.Wd0); K.Rect(ib, "#0f0905"); K.Border(ib, 2, "#5e432b");
    var ic = UiIcons.Image(id);
    if (ic != null && ic.Width > 0) { double k = 54.0 / Math.Max(ic.Width, ic.Height); K.G.DrawImage(ic, ib.Cx - ic.Width * k / 2, ib.Cy - ic.Height * k / 2, ic.Width * k, ic.Height * k); }
    string sub = "", stats = "";
    if (kind == "weapon") {
      var wd = D.Weapons[id]; var cls = D.Classes[wd.Cls]; var el = D.Elements[wd.El];
      var shown = inst ?? new ItemInst { Id = id };
      var st = PF.WeaponStatsOf(Pr, shown); var cur = PF.WeaponStatsOf(Pr); var A = PF.ArchOf(shown);
      sub = cls.Name + " · " + el.Name + (wd.Floor > 0 ? T(" · этаж ") + Js.Str(wd.Floor) : "");
      stats = "ATK [b]" + Js.Str(st.Atk) + "[/b]" + Delta(st.Atk, cur.Atk) + "\n" + T("Дальность") + " [b]" + Js.Str(cls.Range) + "[/b]" + (shown.Plus > 0 ? "\n" + T("Улучшение") + " [b][c=#8dff9e]+" + Js.Str(shown.Plus) + "[/c][/b]" : "") +
        "\n[c=#ffd9a8]" + A.Name + ":[/c] " + A.Desc + ExtrasText(inst);
      var strong = new List<string>(); foreach (var k in el.Strong) strong.Add(D.Elements[k].Name);
      if (strong.Count > 0) stats += "\n[c=#8dff9e]" + T("сильно: ") + string.Join(", ", strong) + "[/c]";
    } else if (kind == "armor") {
      bool head = PF.IsHelmet(id); var cur = head ? PF.HelmetDefOf(Pr) : PF.ArmorDefOf(Pr); double cd = cur != null ? cur.Def : 0;
      sub = (head ? T("Шлем") : T("Броня")) + (def.Floor > 0 ? T(" · этаж ") + Js.Str(def.Floor) : "");
      stats = "DEF [b]" + Js.Str(D.Armor[id].Def) + "[/b]" + Delta(D.Armor[id].Def, cd);
    } else if (kind == "consumable") { sub = T("Расходник"); stats = def.Desc; }
    else if (id == "pet_food") { sub = T("Корм"); stats = T("Развивает питомцев в питомнике"); }
    else if (kind == "material") { sub = T("Материал этажа ") + (def.Floor > 0 ? Js.Str(def.Floor) : "—"); stats = "[c=#b5a487]" + T("Где взять: ") + G1MatSource(id) + "[/c]"; }
    var nl = K.Wrap(def != null ? def.Name : id, K.Hand(18, 700), p.W - 76);
    for (int i = 0; i < Math.Min(2, nl.Count); i++) K.Label(nl[i], ib.R + 10, y + 12 + i * 20, K.Hand(18, 700), RarityColor(id), "left", "middle");
    RichText.Draw(K, sub, ib.R + 10, y + 14 + Math.Min(2, nl.Count) * 20, p.W - 76, 13, "#c9b89a");
    y += 76;
    y += RichText.Draw(K, stats, p.X, y, p.W, 15, "#e8dcc4") + 8;
    return y;
  }
  // «Дерево» сборки: результат сверху, линии к материалам (есть/нужно) и монетам.
  double MTree(Box p, double y, string topId, string topBadge, List<KeyValuePair<string, double>> parts, double coins) {
    int n = parts.Count + (coins > 0 ? 1 : 0);
    double h = 150; var b = new Box(p.X, y, p.W, h);
    K.Rect(b, "rgba(15,9,5,0.6)"); K.Border(b, 2, "#3b2a1c");
    K.Label(T("Синтез"), b.X + 8, b.Y + 12, K.Hand(13, 600), "#c9b89a", "left", "middle");
    double tx = b.Cx, ty = b.Y + 34;
    Circle(tx, ty, 20, "#f0b02a", UiIcons.Image(topId));
    if (!string.IsNullOrEmpty(topBadge)) K.Label(topBadge, tx + 24, ty - 14, K.Hand(14, 700), "#7dff8a", "left", "middle");
    double py = b.Y + 96, step = b.W / Math.Max(1, n);
    K.Rect(new Box(tx - 1, ty + 23, 2, 12), "#8a6440");
    if (n > 1) K.Rect(new Box(b.X + step / 2, ty + 35, step * (n - 1), 2), "#8a6440");
    for (int i = 0; i < n; i++) {
      double cx = b.X + step * (i + 0.5);
      K.Rect(new Box(cx - 1, ty + 35, 2, py - 20 - ty - 35), "#8a6440");
      if (i < parts.Count) {
        string m = parts[i].Key; double need = parts[i].Value, have = PF.Count(Pr, m); bool ok = have >= need;
        Circle(cx, py, 16, ok ? "#3aa860" : "#8a4a3a", UiIcons.Image(m));
        K.Label(Js.Str(have) + "/" + Js.Str(need), cx, py + 26, K.Hand(13, 700), ok ? "#7dff8a" : "#ff8a7a", "center", "middle");
        var mn = D.Materials[m] != null ? D.Materials[m].Name : m;
        K.Label(K.Wrap(mn, K.Hand(11, 500), step - 4)[0], cx, py + 40, K.Hand(11, 500), "#b5a487", "center", "middle");
      } else {
        bool ok = Pr.Coins >= coins;
        Circle(cx, py, 16, ok ? "#3aa860" : "#8a4a3a", null);
        K.Label("◉", cx, py, K.Hand(18, 700), "#ffd23f", "center", "middle");
        K.Label(Js.Str(coins), cx, py + 26, K.Hand(13, 700), ok ? "#7dff8a" : "#ff8a7a", "center", "middle");
      }
    }
    return y + h + 8;
  }
  // Кнопка действия внизу карточки: цена слева, кнопка справа.
  bool MAct(Box p, string key, string label, string price, string kind = "go", bool disabled = false) {
    var r = new Box(p.X, p.B - 44, p.W, 44);
    double pw = 0;
    if (!string.IsNullOrEmpty(price)) { pw = K.Measure(price, K.Pix(12)) + 14; K.Label(price, r.X, r.Cy, K.Pix(12), "#ffd23f", "left", "middle"); }
    return P.PaneButton(key, new Box(r.X + pw, r.Y, r.W - pw, r.H), label, kind, disabled, 18);
  }
  static string Pick(List<ShopTile> tiles, string cur) { foreach (var t in tiles) if (t.Key == cur) return cur; return tiles.Count > 0 ? tiles[0].Key : null; }
  static ShopTile Find(List<ShopTile> tiles, string key) { foreach (var t in tiles) if (t.Key == key) return t; return null; }

  // ---------- торговец ----------
  void DrawShop() {
    string cat = shopCat;
    MShopBegin("shop", T("Торговец"), new[] { new TabDef("rec", T("Лучше надетого")), new TabDef("weapon", T("Оружие")), new TabDef("armor", T("Броня")), new TabDef("helmet", T("Шлемы")), new TabDef("sell", T("Продать")) }, cat, (k) => shopCat = k);
    var tiles = new List<ShopTile>();
    if (cat == "sell") {
      foreach (var it in Pr.Items) {
        if (PF.Equipped(Pr, it.Uid) || it.Temp) continue;
        var def = PF.ItemDefOf(it.Id); if (def == null || def.Relic) continue;
        tiles.Add(Tile("t_si_" + it.Uid, it.Id, it, "+" + Js.Str(PF.SellPrice(it.Id, it.Plus)) + " ◉", it.Plus > 0 ? "+" + Js.Str(it.Plus) : null));
      }
      foreach (var kv in Pr.Stacks) {
        if (kv.Value <= 0 || D.Materials[kv.Key] == null || kv.Key == "skill_token") continue;
        tiles.Add(Tile("t_ss_" + kv.Key, kv.Key, null, "+" + Js.Str(PF.SellPrice(kv.Key)) + " ◉", "×" + Js.Str(kv.Value)));
      }
    } else {
      var w = PF.WeaponStatsOf(Pr); var arm = PF.ArmorDefOf(Pr); var helm = PF.HelmetDefOf(Pr);
      var cl = new List<TabDef> { new TabDef("all", T("Все классы")) };
      foreach (var kv in D.Classes) cl.Add(new TabDef(kv.Key, kv.Value.Name));
      if (cat == "weapon") P.Tabs("sc", cl, shopCls, (k) => shopCls = k, true, true);
      foreach (var s in PF.ShopList(Pr)) {
        string k = PF.ItemKind(s.Id); bool head = PF.IsHelmet(s.Id); var def = PF.ItemDefOf(s.Id);
        bool better = k == "weapon" ? D.Weapons[s.Id].Cls == w.ClsId && D.Weapons[s.Id].Atk > w.Atk : k == "armor" && D.Armor[s.Id].Def > (head ? (helm != null ? helm.Def : 0) : (arm != null ? arm.Def : 0));
        if (cat == "rec" && !better) continue;
        if (cat == "weapon" && (k != "weapon" || (shopCls != "all" && D.Weapons[s.Id].Cls != shopCls))) continue;
        if (cat == "armor" && (k != "armor" || head)) continue;
        if (cat == "helmet" && !head) continue;
        var t = Tile("t_b_" + s.Id, s.Id, null, Js.Str(s.Price) + " ◉", def.Floor > 0 ? T("эт.") + Js.Str(def.Floor) : null, Pr.Coins < s.Price);
        t.Tag = s; tiles.Add(t);
      }
    }
    if (tiles.Count == 0) P.Text(cat == "rec" ? T("Лучше надетого в лавке ничего нет — загляните в другие разделы") : cat == "sell" ? T("Нечего продать") : T("Пока пусто"), 16, Kit.Muted);
    shopSel = Pick(tiles, shopSel);
    string hit = P.Tiles(tiles, shopSel);
    if (hit != null) shopSel = hit;
    var sel = Find(tiles, shopSel);
    P.InPane((p) => {
      if (sel == null) return;
      if (cat == "sell") {
        var inst = sel.Tag as ItemInst;
        MDetail(p, sel.Id, inst);
        if (MAct(p, "sell_0", T("Продать"), sel.Price, "alt")) {
          if (inst != null) Act(PF.SellInstance(Pr, inst.Uid), T("Продано")); else Act(PF.SellStack(Pr, sel.Id, 1), T("Продано"));
        }
      } else {
        var e = (ShopEntry)sel.Tag; bool poor = Pr.Coins < e.Price;
        MDetail(p, sel.Id, null);
        if (MAct(p, "buy_0", poor ? T("Не хватает монет") : T("Купить"), sel.Price, "go", poor)) ActEquip(() => PF.Buy(Pr, e.Id, e.Price), T("Куплено"));
      }
    });
    P.End();
  }

  // ---------- лавочница ----------
  void DrawGrocer() {
    MShopBegin("grocer", T("Лавочница"), new[] { new TabDef("all", T("Всё")), new TabDef("potion", T("Зелья")), new TabDef("food", T("Корм")) }, grocerCat, (k) => grocerCat = k);
    var tiles = new List<ShopTile>();
    foreach (var s in PF.ConsumableList()) {
      if (grocerCat != "all" && (grocerCat == "food") != (s.Id == "pet_food")) continue;
      var t = Tile("t_g_" + s.Id, s.Id, null, Js.Str(s.Price) + " ◉", "×" + Js.Str(PF.Count(Pr, s.Id)), Pr.Coins < s.Price);
      t.Tag = s; tiles.Add(t);
    }
    grocerSel = Pick(tiles, grocerSel);
    string hit = P.Tiles(tiles, grocerSel);
    if (hit != null) grocerSel = hit;
    var sel = Find(tiles, grocerSel);
    P.InPane((p) => {
      if (sel == null) return;
      var e = (ShopEntry)sel.Tag; bool poor = Pr.Coins < e.Price;
      double y = MDetail(p, sel.Id, null);
      K.Label(T("Есть: ") + Js.Str(PF.Count(Pr, sel.Id)), p.X, y + 8, K.Hand(14, 500), "#b5a487", "left", "middle");
      if (MAct(p, "buy_0", poor ? T("Не хватает монет") : T("Купить"), sel.Price, "go", poor)) Act(PF.Buy(Pr, e.Id, e.Price), T("Куплено"));
    });
    P.End();
  }

  // ---------- кузнец ----------
  void DrawSmith() {
    string tab = g1SmithTab;
    MShopBegin("smith", T("Кузнец"), new[] { new TabDef("craft", T("Создать")), new TabDef("up", T("Улучшить")), new TabDef("mod", T("Свойства и разборка")), new TabDef("fuse", T("Слияние")) }, tab, (k) => g1SmithTab = k);
    var tiles = new List<ShopTile>();
    var weapons = Pr.Items.FindAll((i) => D.Weapons[i.Id] != null && !i.Temp);
    if (tab == "craft") {
      for (int i = 0; i < D.Recipes.Count; i++) {
        var r = D.Recipes[i];
        if (!PF.RecipeAvailable(Pr, r)) continue;
        var t = Tile("t_cr_" + i, r.Out, null, Js.Str(r.Coins) + " ◉", null, !PF.CanCraft(Pr, r)); t.Tag = i; tiles.Add(t);
      }
    } else if (tab == "up" || tab == "mod") {
      foreach (var it in weapons) tiles.Add(Tile((tab == "up" ? "t_up_" : "t_md_") + it.Uid, it.Id, it, tab == "up" && it.Plus >= D.Upgrade.Max ? T("МАКС") : null, it.Plus > 0 ? "+" + Js.Str(it.Plus) : null));
    } else {
      g1FuseSel = g1FuseSel.FindAll((u) => PF.ItemByUid(Pr, u) != null);
      P.Text(T("Выберите два оружия одной редкости — получится одно оружие редкостью выше (этаж — старший из двух)."), 15, Kit.Muted);
      foreach (var it in Stations.Meltable(Pr).FindAll((i) => !i.Temp)) tiles.Add(Tile("fs_" + it.Uid + ":sel", it.Id, it, null, it.Plus > 0 ? "+" + Js.Str(it.Plus) : null, false, g1FuseSel.Contains(it.Uid)));
    }
    if (tiles.Count == 0) P.Text(T("Пока пусто"), 16, Kit.Muted);
    if (tab != "fuse") smithSel = Pick(tiles, smithSel);
    string hit = P.Tiles(tiles, tab == "fuse" ? null : smithSel);
    if (hit != null && tab != "fuse") smithSel = hit;
    else if (hit != null) {
      string uid = hit.Substring(3, hit.Length - 7);
      if (g1FuseSel.Contains(uid)) g1FuseSel.Remove(uid); else { if (g1FuseSel.Count >= 2) g1FuseSel.RemoveAt(0); g1FuseSel.Add(uid); }
    }
    var sel = tab == "fuse" ? null : Find(tiles, smithSel);
    P.InPane((p) => {
      if (tab == "craft" && sel != null) {
        int i = (int)sel.Tag; var r = D.Recipes[i];
        double y = MDetail(p, r.Out, null);
        var parts = new List<KeyValuePair<string, double>>(); foreach (var m in r.Mat.Keys) parts.Add(new KeyValuePair<string, double>(m, r.Mat[m]));
        MTree(p, y, r.Out, null, parts, r.Coins);
        if (MAct(p, "cr_" + i + ":craft", T("Создать"), Js.Str(r.Coins) + " ◉", "go", !PF.CanCraft(Pr, r))) ActEquip(() => PF.Craft(Pr, r), T("Создано!"));
      } else if (tab == "up" && sel != null) {
        var it = (ItemInst)sel.Tag;
        double y = MDetail(p, it.Id, it);
        if (it.Plus >= D.Upgrade.Max) { K.Label(T("Улучшено до предела"), p.X, y + 8, K.Hand(15, 600), "#ffd23f", "left", "middle"); return; }
        var c = PF.UpgradeCost(it);
        var next = new ItemInst { Uid = it.Uid, Id = it.Id, Arch = it.Arch, Plus = it.Plus + 1, Extras = it.Extras };
        double a0 = PF.WeaponStatsOf(Pr, it).Atk, a1 = PF.WeaponStatsOf(Pr, next).Atk;
        y += RichText.Draw(K, T("После улучшения") + ": ATK " + Js.Str(a0) + " → [b]" + Js.Str(a1) + "[/b]" + Delta(a1, a0), p.X, y, p.W, 15, "#e8dcc4") + 6;
        MTree(p, y, it.Id, "+" + Js.Str(it.Plus + 1), new List<KeyValuePair<string, double>> { new KeyValuePair<string, double>(c.Mat, c.N) }, c.Coins);
        if (MAct(p, "up_" + it.Uid + ":up", T("Улучшить +1"), Js.Str(c.Coins) + " ◉")) Act(PF.Upgrade(Pr, it.Uid), T("Улучшено!"));
      } else if (tab == "mod" && sel != null) {
        var it = (ItemInst)sel.Tag; string uid = it.Uid;
        double y = MDetail(p, it.Id, it);
        var ex = it.Extras ?? new List<ExtraRoll>();
        int bi = 0;
        for (int i = 0; i < ex.Count; i++) {
          int idx = i; var d = D.Sys.Extras.Find((x) => x.K == ex[idx].K);
          if (P.PaneButton("mdb_" + uid + "_" + bi++, new Box(p.X, y, p.W, 36), T("Сменить ") + (d != null ? d.Name : ex[idx].K) + " · " + Js.Str(PF.RerollCost(it)) + " ◉", "alt", false, 15)) Act(PF.Reroll(Pr, uid, idx), T("Свойство изменено"));
          y += 44;
        }
        if (ex.Count == 0) { K.Label(T("У этого оружия нет добавок"), p.X, y + 8, K.Hand(13, 500), "#b5a487", "left", "middle"); y += 26; }
        bool can = !PF.Equipped(Pr, uid) && !D.Weapons[it.Id].Relic;
        if (can) { var g = PF.DismantleGain(it); if (P.PaneButton("mdb_" + uid + "_" + bi, new Box(p.X, y, p.W, 36), T("Разобрать: ") + D.Materials[g.Mat].Name + " ×" + Js.Str(g.N), "danger", false, 15)) Act(PF.Dismantle(Pr, uid), T("Разобрано")); }
        else K.Label(T("Оружие в руках не разбирается"), p.X, y + 8, K.Hand(13, 500), "#b5a487", "left", "middle");
      } else if (tab == "fuse") {
        var info = g1FuseSel.Count == 2 ? Stations.FuseInfo(Pr, g1FuseSel) : null;
        double cy = p.Y + 50;
        for (int i = 0; i < 2; i++) {
          var it = i < g1FuseSel.Count ? PF.ItemByUid(Pr, g1FuseSel[i]) : null;
          Circle(p.Cx + (i == 0 ? -60 : 60), cy, 32, it != null ? RarityColor(it.Id) : "#5e432b", it != null ? UiIcons.Image(it.Id) : null);
          if (it == null) K.Label("?", p.Cx + (i == 0 ? -60 : 60), cy, K.Hand(24, 700), "#6d5a42", "center", "middle");
        }
        K.Label("+", p.Cx, cy, K.Hand(28, 700), "#ffd23f", "center", "middle");
        string txt = info == null ? T("Выберите два оружия слева") : info.Err != null ? "[b][c=#ff8a8a]" + info.Err + "[/c][/b]" : T("Получится: ") + "[b][c=" + D.Rarity[info.Rarity].Color + "]" + D.Rarity[info.Rarity].Name + "[/c][/b]" + T(" оружие этажа ") + Js.Str(info.Floor);
        RichText.Draw(K, txt, p.X, cy + 50, p.W, 15, "#e8dcc4", "center");
        if (MAct(p, "fuseGo_0", T("Слить"), null, "go", !(info != null && info.Err == null))) {
          var r = Stations.Fuse(Pr, g1FuseSel);
          if (r.Err != null) Say(r.Err);
          else { g1FuseSel = new List<string>(); Snd("rare"); Game.Save(); Say(T("Слияние: ") + D.Weapons[r.Id].Name); }
        }
      }
    });
    P.End();
  }
}

}
