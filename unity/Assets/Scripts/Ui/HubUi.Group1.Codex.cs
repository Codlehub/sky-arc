// Группа 1: справочник (panelElements): «Что сильнее» (круги и таблица стихий), бестиарий, и codexBody — оружие, броня,
// достижения, статистика. elChip — фишка стихии G1El (HubUi.Group1.cs).
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  string g1ElTab = "table";

  void DrawElements() {
    string cur = PF.WeaponStatsOf(Pr).El;
    P.Begin("elements", true);
    P.Head(T("Справочник"));
    P.Tabs("et", new[] { new TabDef("table", T("Что сильнее")), new TabDef("best", T("Бестиарий")), new TabDef("weapons", T("Оружие")), new TabDef("armor", T("Броня")), new TabDef("ach", T("Достижения")), new TabDef("stats", T("Статистика")) },
      g1ElTab, (k) => g1ElTab = k);
    switch (g1ElTab) {
      case "weapons": case "armor": G1CodexItems(g1ElTab == "weapons"); break;
      case "ach": G1CodexAch(); break;
      case "stats": G1CodexStats(); break;
      case "best": G1Bestiary(); break;
      default: G1ElTable(cur); break;
    }
    P.End();
  }

  // ---------- что сильнее ----------
  void G1ElTable(string cur) {
    // круги (.elrings): «Круг высших» и «Природа»
    var ring = new List<G1Tok>();
    var hi = new[] { "fey", "dragon", "angelic", "demonic" };
    foreach (var k in hi) { if (ring.Count > 0) ring.Add(G1T(" → ", Kit.Text, true, 16)); ring.Add(G1El(k)); }
    ring.Add(G1T(" → ", Kit.Text, true, 16)); ring.Add(G1El(hi[0]));
    var nat = new List<G1Tok> { G1El("fire"), G1T(" → ", Kit.Text, true, 16), G1El("nature"), G1T(" → ", Kit.Text, true, 16), G1El("water"), G1T(" → ", Kit.Text, true, 16), G1El("fire") };
    var boxes = new[] { new KeyValuePair<string, List<G1Tok>>(T("Круг высших"), ring), new KeyValuePair<string, List<G1Tok>>(T("Природа"), nat) };
    bool two = P.Inner >= 260 * 2 + 8;
    double bw = two ? (P.Inner - 8) / 2 : P.Inner;
    double bh = 0;
    foreach (var bx in boxes) bh = Math.Max(bh, 8 + 26 + G1Flow(bx.Value, 0, 0, bw - 16, false, 2) + 8);
    Action<Box, KeyValuePair<string, List<G1Tok>>> drawBox = (r, bx) => {
      K.Rect(r, "rgba(31,20,12,0.6)"); K.Border(r, 2, "#4d3626");
      K.Label(bx.Key, r.X + 8, r.Y + 8 + 13, K.Hand(16, 700), Kit.Text, "left", "middle");
      G1Flow(bx.Value, r.X + 8, r.Y + 8 + 26, r.W - 16, true, 2);
    };
    if (two) P.Block("rings", bh, (b) => { drawBox(new Box(b.X, b.Y, bw, bh), boxes[0]); drawBox(new Box(b.X + bw + 8, b.Y, bw, bh), boxes[1]); });
    else { P.Block("ring0", bh, (b) => drawBox(b, boxes[0])); P.Block("ring1", bh, (b) => drawBox(b, boxes[1])); }

    // стихии строками (как журнал заданий)
    P.Gap(2);
    QxElementRows(cur);
  }

  // ---------- бестиарий: две колонки «Боссы» и «Враги» ----------
  sealed class G1Seen { public IImage Icon; public bool Dark; public string Title; public List<G1Tok> Sub; }
  G1Seen G1SeenOf(string id, string sprite, string name, string el) {
    bool k = U.Truthy(Pr.Bestiary[id]);
    SpriteFrame f = null;
    try { f = !string.IsNullOrEmpty(sprite) ? Assets.Frame(sprite, "down") : null; } catch (Exception) { f = null; }
    var sub = new List<G1Tok>();
    if (k) {
      sub.Add(G1El(el)); sub.Add(G1T(T(" · слабость: "), "#c9c0dc"));
      G1Els(sub, D.ElementWeakTo[el]);
    } else sub.Add(G1T(T("Ударьте этого врага, чтобы узнать его слабость"), "#c9c0dc"));
    return new G1Seen { Icon = f != null ? f.Img : null, Dark = !k, Title = k ? name : "???", Sub = sub };
  }
  void G1Bestiary() {
    ShowcaseBest();   // витрина: боссы этажей вокруг ядра
    var bosses = new List<G1Seen>(); var foes = new List<G1Seen>();
    foreach (var id in D.Bosses.Keys) { var d = D.Bosses[id]; bosses.Add(G1SeenOf(id, d.Sprite, d.Name, d.El)); }
    foreach (var id in D.Enemies.Keys) { var d = D.Enemies[id]; foes.Add(G1SeenOf(id, d.Sprite, d.Name, d.El)); }
    bool two = K.Vw > 760;
    if (!two) {
      P.Section(T("Боссы")); for (int i = 0; i < bosses.Count; i++) G1SeenBlock("bb_" + i, bosses[i]);
      P.Section(T("Враги")); for (int i = 0; i < foes.Count; i++) G1SeenBlock("be_" + i, foes[i]);
      return;
    }
    double cw = (P.Inner - 14) / 2;
    P.Block("bh", 24, (b) => {
      K.Label(T("Боссы"), b.X, b.Cy, K.Hand(17, 700), Kit.Tan2, "left", "middle");
      K.Label(T("Враги"), b.X + cw + 14, b.Cy, K.Hand(17, 700), Kit.Tan2, "left", "middle");
    });
    int n = Math.Max(bosses.Count, foes.Count);
    for (int i = 0; i < n; i++) {
      var a = i < bosses.Count ? bosses[i] : null; var e = i < foes.Count ? foes[i] : null;
      double ha = a != null ? G1RowH(cw, a.Sub) : 0, he = e != null ? G1RowH(cw, e.Sub) : 0;
      P.Block("br_" + i, Math.Max(ha, he), (b) => {
        if (a != null) G1Row(new Box(b.X, b.Y, cw, ha), a.Icon, a.Dark, a.Title, null, a.Sub);
        if (e != null) G1Row(new Box(b.X + cw + 14, b.Y, cw, he), e.Icon, e.Dark, e.Title, null, e.Sub);
      });
      P.Gap(-2);
    }
  }
  void G1SeenBlock(string key, G1Seen s) {
    double h = G1RowH(P.Inner, s.Sub);
    P.Block(key, h, (b) => G1Row(b, s.Icon, s.Dark, s.Title, null, s.Sub));
    P.Gap(-2);
  }

  // ---------- codexBody: оружие и броня ----------
  void G1CodexItems(bool weapons) {
    var ids = weapons ? D.Weapons.Keys : D.Armor.Keys;
    int known = 0; foreach (var id in ids) if (PF.CodexHas(Pr, id)) known++;
    P.Text(T("Найдено: ") + "[b]" + known + " / " + ids.Count + "[/b]", 16, Kit.Muted);
    foreach (var id in ids) {
      ItemDef def = weapons ? (ItemDef)D.Weapons[id] : D.Armor[id];
      bool k = PF.CodexHas(Pr, id);
      string rc = def.Rarity != null && D.Rarity[def.Rarity] != null ? D.Rarity[def.Rarity].Color : "#ffffff";
      var sub = new List<G1Tok>();
      if (!k) sub.Add(G1T(T("Ещё не найдено"), "#c9c0dc"));
      else if (weapons) {
        var wd = (WeaponDef)def;
        sub.Add(G1T(D.Classes[wd.Cls].Name + " · ", "#c9c0dc")); sub.Add(G1El(wd.El));
        sub.Add(G1T(" · ATK " + Js.Str(wd.Atk) + T(" · этаж ") + Js.Str(wd.Floor), "#c9c0dc"));
      } else {
        var ad = (ArmorDef)def;
        sub.Add(G1T(T("Защита ") + Js.Str(ad.Def) + (ad.Slot == "head" ? T(" · шлем") : T(" · доспех")) + T(" · этаж ") + Js.Str(U.Or(ad.Floor, 1)), "#c9c0dc"));
      }
      double h = G1RowH(P.Inner, sub);
      string title = k ? def.Name : "???", color = k ? rc : "#9aa4b2";
      var icon = UiIcons.Image(id);
      P.Block("cx_" + id, h, (b) => G1Row(b, icon, false, title, color, sub, k ? 1 : 0.55));
      P.Gap(-2);
    }
  }

  // ---------- достижения ----------
  void G1CodexAch() {
    var list = D.Sys.Achievements ?? new List<AchievementDef>();
    int done = 0; foreach (var a in list) if (Pr.Achieved != null && U.Truthy(Pr.Achieved[a.Id])) done++;
    ShowcaseAch();   // витрина: пять значков вокруг ядра
    P.Text(T("Получено: ") + "[b]" + done + " / " + list.Count + "[/b]", 16, Kit.Muted);
    foreach (var a in list) {
      double v = Math.Min(a.Need, PF.AchieveValue(Pr, a));
      bool ok = Pr.Achieved != null && U.Truthy(Pr.Achieved[a.Id]);
      double k = U.Truthy(a.Need) ? v / a.Need : 0;
      string rw = (U.Truthy(a.Coins) ? Js.Str(a.Coins) + " ◉" : "") + (U.Truthy(a.Zcoin) ? Js.Str(a.Zcoin) + " zC" : "");
      string title = "[b][c=" + (ok ? "#ffd23f" : "#e8e8f0") + "]" + a.Name + "[/c][/b] [s=15][c=" + Kit.Muted + "]· " + rw + "[/c][/s]";
      string small = a.Need > 1 ? Js.Str(v) + " / " + Js.Str(a.Need) : ok ? T("получено") : "";
      double tw = Math.Max(80, P.Inner - 60 - 12);
      double th = RichText.Draw(K, title, 0, 0, tw, 17, Kit.Text, "left", false);
      double dh = RichText.Draw(K, a.Desc ?? "", 0, 0, tw, 15, "#c9c0dc", "left", false, 1.2);
      double h = Math.Max(52, 7 + th + dh + 4 + 6 + (small.Length > 0 ? 20 : 0) + 7);
      P.Block("ach_" + a.Id, h, (b) => {
        K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "#2a1d14"); K.Border(b, 2, "#5e432b");
        var ib = new Box(b.X + 12, b.Cy - 19, 38, 38);
        K.Rect(ib, "rgba(31,20,12,0.53)");
        if (ok) G1Trophy(ib); else G1Lock(ib);
        double x = b.X + 60, y = b.Y + 7;
        RichText.Draw(K, title, x, y, tw, 17, Kit.Text); y += th;
        RichText.Draw(K, a.Desc ?? "", x, y, tw, 15, "#c9c0dc", "left", true, 1.2); y += dh + 4;
        K.Rect(new Box(x, y, tw, 6), "rgba(255,255,255,0.12)");
        K.Rect(new Box(x, y, Math.Round(k * 100) / 100 * tw, 6), ok ? "#ffd23f" : "#5ac8ff"); y += 6;
        if (small.Length > 0) K.Label(small, x, y + 10, K.Hand(15, 500), Kit.Muted, "left", "middle");
      });
      P.Gap(-2);
    }
  }
  // 🏆 и замок (.uic-lock) — пиксельными прямоугольниками.
  void G1Trophy(Box r) {
    double cx = r.Cx, y = r.Y + 6;
    K.Rect(new Box(cx - 9, y, 18, 12), "#ffd23f"); K.Rect(new Box(cx - 13, y + 2, 4, 6), "#ffd23f"); K.Rect(new Box(cx + 9, y + 2, 4, 6), "#ffd23f");
    K.Rect(new Box(cx - 3, y + 12, 6, 6), "#e0a800"); K.Rect(new Box(cx - 8, y + 18, 16, 5), "#c08a00"); K.Rect(new Box(cx - 5, y + 2, 3, 6), "#fff3a0");
  }
  void G1Lock(Box r) {
    double cx = r.Cx, y = r.Y + 7;
    K.Rect(new Box(cx - 6, y, 12, 3), "#9aa4b2"); K.Rect(new Box(cx - 6, y, 3, 10), "#9aa4b2"); K.Rect(new Box(cx + 3, y, 3, 10), "#9aa4b2");
    K.Rect(new Box(cx - 9, y + 10, 18, 14), "#9aa4b2"); K.Rect(new Box(cx - 1.5, y + 14, 3, 6), Kit.Wd0);
  }

  // ---------- статистика (.sumgrid) ----------
  void G1CodexStats() {
    var s = Pr.Stats;
    Func<double, string> fmtT = (t) => Js.Str(Math.Floor(t / 3600)) + T(" ч ") + Js.Str(Math.Floor((t % 3600) / 60)) + T(" мин");
    Func<string, string> st = (key) => Js.Str(U.Or(s[key], 0));
    var cells = new List<string[]> {
      new[] { T("Врагов побеждено"), st("kills") }, new[] { T("Забегов с добычей"), st("runsWon") }, new[] { T("Поражений"), st("deaths") }, new[] { T("Время в игре"), fmtT(U.Or(s["playTime"], 0)) },
      new[] { T("Разбито предметов"), st("props") }, new[] { T("Врагов взорвано"), st("barrelKills") }, new[] { T("Испытаний пройдено"), st("trials") }, new[] { T("Даров статуй"), st("statues") },
      new[] { T("Рекорд Бездны"), Js.Str(Pr.Abyss != null ? U.Or(Pr.Abyss.BestDepth, 0) : 0) },
      new[] { T("Боссов встречено"), Js.Str(PF.AchieveValue(Pr, new AchievementDef { Kind = "bosses" })) + " / " + D.Bosses.Count },
      new[] { T("Оружия найдено"), Js.Str(PF.AchieveValue(Pr, new AchievementDef { Kind = "codexW" })) + " / " + D.Weapons.Count },
      new[] { T("Брони найдено"), Js.Str(PF.AchieveValue(Pr, new AchievementDef { Kind = "codexA" })) + " / " + D.Armor.Count },
    };
    int cols = P.Inner >= 600 ? 4 : 2, rows = (cells.Count + cols - 1) / cols;
    double ch = 64, gap = 6;
    P.Block("sum", rows * (ch + gap) - gap, (b) => {
      double cw = (b.W - (cols - 1) * gap) / cols;
      for (int i = 0; i < cells.Count; i++) {
        var r = new Box(b.X + (i % cols) * (cw + gap), b.Y + (i / cols) * (ch + gap), cw, ch);
        K.Rect(r, "rgba(31,20,12,0.6)"); K.Border(r, 2, "#4d3626");
        K.Label(cells[i][0], r.Cx, r.Y + 20, K.Hand(15, 500), Kit.Muted, "center", "middle");
        K.Label(cells[i][1], r.Cx, r.Y + 44, K.Hand(20, 700), Kit.Text, "center", "middle");
      }
    });
  }
}

}
