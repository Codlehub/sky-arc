// Строки в стиле журнала заданий (как .qx-row в веб-версии, css/ux.css): плитки-иконки слева, название, описание и строки фишек,
// справа — прогресс и кнопки. Ими нарисованы журнал заданий с очками активности, питомник и «Что сильнее» в справочнике.
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

// Плитка слева в строке: картинка или знак, фон, число в углу; Bolt — молния очков активности; Dark — силуэт.
public sealed class QxTile { public IImage Img; public string Glyph, Fill = "#3a2819", GlyphColor = "#ffffff", Badge; public bool Dark, Bolt, Gold; }

public sealed partial class HubUi {
  const double QxTileS = 52;

  // Высота и рисунок строки; draw = false — только высота.
  double QxRowDraw(Box b, bool draw, string key, IList<QxTile> tiles, string title, string tag, string desc, string small, IList<List<G1Tok>> flows, string prog, IList<RowWidget> btns, bool on, bool dim) {
    double rw = 0;
    if (btns != null) foreach (var w in btns) rw += (w.Button ? G3BtnW(w.Text, 15) : K.Measure(w.Text, K.Hand(15, 700)) + 4) + 6;
    if (!string.IsNullOrEmpty(prog)) rw = Math.Max(rw, K.Measure(prog, K.Hand(15, 700)) + 8);
    double tx = b.X + 10 + (tiles != null ? tiles.Count * (QxTileS + 8) : 0), tw = Math.Max(90, b.R - 12 - rw - 8 - tx);
    double y = b.Y + 9 + 22;
    double dh = string.IsNullOrEmpty(desc) ? 0 : RichText.Draw(K, desc, 0, 0, tw, 14, "#ecc98f", "left", false, 1.25);
    double sh = string.IsNullOrEmpty(small) ? 0 : RichText.Draw(K, small, 0, 0, tw, 12, "#b9a98d", "left", false, 1.25);
    double fh = 0; if (flows != null) foreach (var f in flows) fh += G1Flow(f, 0, 0, tw, false, 1.3) + 2;
    double h = Math.Max(QxTileS + 18, y - b.Y + dh + sh + fh + 9);
    if (!draw) return h;
    var r = new Box(b.X, b.Y, b.W, h);
    K.Rect(new Box(r.X, r.B, r.W, 2), Kit.Wd0);
    var grd = K.G.CreateLinearGradient(0, r.Y, 0, r.B); grd.AddColorStop(0, "#4d3626"); grd.AddColorStop(1, "#3f2c1f");
    K.G.FillStyle = grd; K.G.FillRect(r.X, r.Y, r.W, r.H);
    K.Border(r, 1, on ? Kit.Gold : "rgba(122,86,56,0.6)");
    if (on) K.Border(r.Inset(1), 1, Kit.Gold);
    double x = r.X + 10;
    if (tiles != null) foreach (var t in tiles) { QxTileDraw(new Box(x, r.Cy - QxTileS / 2, QxTileS, QxTileS), t); x += QxTileS + 8; }
    K.Label(title, tx, r.Y + 9 + 11, K.Hand(17, 700), "#fff4d2", "left", "middle");
    if (!string.IsNullOrEmpty(tag)) K.Label(tag, tx + K.Measure(title, K.Hand(17, 700)) + 8, r.Y + 9 + 11, K.Hand(14, 700), Kit.Gold, "left", "middle");
    double yy = y;
    if (dh > 0) { RichText.Draw(K, desc, tx, yy, tw, 14, "#ecc98f", "left", true, 1.25); yy += dh; }
    if (sh > 0) { RichText.Draw(K, small, tx, yy, tw, 12, "#b9a98d", "left", true, 1.25); yy += sh; }
    if (flows != null) foreach (var f in flows) yy += G1Flow(f, tx, yy + 2, tw, true, 1.3) + 2;
    if (!string.IsNullOrEmpty(prog)) K.Label(prog, r.R - 12, r.Y + 18, K.Hand(15, 700), "#fff4d2", "right", "middle");
    if (btns != null) {
      double bx = r.R - 12, by = string.IsNullOrEmpty(prog) ? r.Cy - 16 : r.B - 10 - 32;
      for (int i = btns.Count - 1; i >= 0; i--) {
        var w = btns[i];
        if (w.Button) { double ww = G3BtnW(w.Text, 15); bx -= ww; if (G3Btn(key + ":" + w.Key, new Box(bx, by, ww, 32), w.Text, w.Kind, w.Disabled, 15) && w.OnClick != null) w.OnClick(); }
        else { double ww = K.Measure(w.Text, K.Hand(15, 700)) + 4; bx -= ww; K.Label(w.Text, bx + ww, by + 16, K.Hand(15, 700), w.Kind != null && w.Kind.StartsWith("#") ? w.Kind : Kit.Muted, "right", "middle"); }
        bx -= 6;
      }
    }
    if (dim) K.Rect(r, "rgba(20,12,6,0.28)");
    return h;
  }
  void QxRow(string key, IList<QxTile> tiles, string title, string tag, string desc, string small, IList<List<G1Tok>> flows, string prog, IList<RowWidget> btns, bool on = false, bool dim = false) {
    double h = QxRowDraw(new Box(0, 0, P.Inner, 0), false, key, tiles, title, tag, desc, small, flows, prog, btns, on, dim);
    P.Block(key, h, (b) => QxRowDraw(b, true, key, tiles, title, tag, desc, small, flows, prog, btns, on, dim));
    P.Gap(-2);
  }
  void QxTileDraw(Box t, QxTile q) {
    K.Rect(t, q.Gold ? "#d39a2e" : q.Fill);
    K.Rect(new Box(t.X + 3, t.Y + 3, t.W - 6, t.H * 0.45), q.Gold ? "#f2c25a" : "rgba(255,255,255,0.06)");
    K.Border(t, 2, q.Gold ? "#fff1b8" : "rgba(201,157,104,0.55)");
    if (q.Img != null && q.Img.Width > 0) {
      double k = Math.Min((t.W - 12) / q.Img.Width, (t.H - 12) / q.Img.Height), w = q.Img.Width * k, h = q.Img.Height * k;
      bool sm = K.G.ImageSmoothingEnabled; K.G.ImageSmoothingEnabled = false;
      if (q.Dark) K.G.Filter = "brightness(0)";
      K.G.DrawImage(q.Img, t.Cx - w / 2, t.Cy - h / 2, w, h);
      if (q.Dark) K.G.Filter = "none";
      K.G.ImageSmoothingEnabled = sm;
    } else if (q.Bolt) QxBolt(t.Cx, t.Cy - 2, t.H * 0.6);
    else if (!string.IsNullOrEmpty(q.Glyph)) K.Label(q.Glyph, t.Cx, t.Cy, K.Hand(24, 700), q.GlyphColor, "center", "middle", "#000000");
    if (!string.IsNullOrEmpty(q.Badge)) K.Label(q.Badge, t.R - 4, t.B - 4, K.Pix(9), "#ffffff", "right", "bottom", "#000000", 2);
  }
  // Молния (очки активности): рисунком, без знака шрифта.
  void QxBolt(double cx, double cy, double s) {
    var g = K.G; double u = s / 10;
    g.FillStyle = "#fff8e0"; g.BeginPath();
    g.MoveTo(cx + 1 * u, cy - 5 * u); g.LineTo(cx - 3 * u, cy + 1 * u); g.LineTo(cx, cy + 1 * u); g.LineTo(cx - 1 * u, cy + 5 * u); g.LineTo(cx + 3 * u, cy - 1 * u); g.LineTo(cx, cy - 1 * u); g.ClosePath(); g.Fill();
  }
  // Награда задания плиткой: питомец, зелье, корм, жетон, материал или монеты (как ui.rewardIcon).
  QxTile QxReward(QuestReward r) {
    if (!string.IsNullOrEmpty(r.Pet)) return new QxTile { Img = Assets.LoadImage(PetSrc(D.Sys.Pets[r.Pet].File)) };
    if (U.Truthy(r.Potion)) return new QxTile { Img = UiIcons.IconFor("potion_s"), Badge = Js.Str(r.Potion) };
    if (U.Truthy(r.Feed)) return new QxTile { Img = UiIcons.IconFor("pet_food"), Badge = Js.Str(r.Feed) };
    if (U.Truthy(r.Token)) return new QxTile { Img = UiIcons.IconFor("skill_token"), Badge = Js.Str(r.Token) };
    if (U.Truthy(r.Mat)) { string mat = null; foreach (var k in D.Materials.Keys) { mat = k; break; } return new QxTile { Img = mat != null ? UiIcons.IconFor(mat) : null, Badge = Js.Str(r.Mat) }; }
    return new QxTile { Glyph = "◉", GlyphColor = "#ffcf4a", Badge = U.Truthy(r.Coins) ? Js.Str(r.Coins) : null };
  }

  // ---------- журнал заданий: строки и очки активности (panelQuests) ----------
  static string UntilReset() { double left = 86400000 - (U.NowMs() % 86400000); return Js.Str(Math.Floor(left / 3600000)) + T(" ч ") + Js.Str(Math.Floor(left % 3600000 / 60000)) + T(" мин"); }
  static readonly string[] QX_DAY_CHEST = { "chest_1", "chest_2", "chest_3", "chest_rare" }, QX_WEEK_CHEST = { "chest_4", "chest_5" };
  void DrawQuests() {
    var S = D.Sys.Quests;
    Quests.Refresh(Pr);
    var act = Quests.ActivityView(Pr);
    P.Begin("quests", true);
    P.Head(T("Задания"), T("Задания обновятся через: ") + "[b]" + UntilReset() + "[/b]");
    // очки активности — закреплены внизу окна, список прокручивается над ними
    var foot = P.Footer(K.Vh < 450 ? 92 : 108);
    QxActivity(foot, act);
    P.ClipBody();
    var ids = S.KeysCopy();
    foreach (var id in ids) if (S[id].Daily) QuestRow(id);
    if (Open != "quests") { P.End(); return; }   // задание взято — окно закрыто или открыта мини-игра
    P.Section(T("Друзья-питомцы"));
    foreach (var id in ids) if (!S[id].Daily) QuestRow(id);
    P.End();
  }
  void QuestRow(string id) {
    if (Open != "quests") return;
    var d = D.Sys.Quests[id]; string st = Quests.State(Pr, id);
    var right = new List<RowWidget>();
    if (st == "done") right.Add(new RowWidget { Text = T("✓ Готово"), Kind = "#9fe39f" });
    else if (st == "active") {
      if (id == "cook") right.Add(RowWidget.Btn("cook", T("Готовить"), () => CookStart(), "go"));
      else if (id == "lesson") right.Add(RowWidget.Btn("lesson", T("Отвечать"), () => LessonStart(), "go"));
      else if (Quests.CanTurnIn(Pr)) right.Add(RowWidget.Btn("turn", T("Сдать"), () => { string e = Quests.TurnIn(Game); if (e != null) Say(e); Close(); }, "go"));
      right.Add(RowWidget.Btn("drop", T("Бросить"), () => Quests.Abandon(Game), "alt"));
    } else right.Add(RowWidget.Btn("take", T("Вперёд"), () => {
      string e = Quests.Start(Game, id);
      if (e != null) { Say(e); return; }
      Snd("pick");
      if (id == "cook") CookStart(); else if (id == "lesson") LessonStart(); else Close();
    }, "go", Pr.Quests.Active != null));
    var tiles = new List<QxTile> { QxReward(d.Reward) };
    if (d.Daily) tiles.Add(new QxTile { Bolt = true, Gold = true, Badge = Js.Str(Quests.ACT_PER) });
    string prog = st == "done" ? "1/1" : st == "active" ? Quests.ProgressText(Pr) : "0/1";
    QxRow("q_" + id, tiles, d.Name, null, d.Desc, T("Награда: ") + QuestRewardText(d.Reward), null, prog, right, st == "active", st == "done");
  }
  // Полоса очков активности: щит с очками дня, четыре сундука на полосе; справа — очки недели и две большие награды.
  void QxActivity(Box f, JObject a) {
    K.Rect(f, "#1f140c"); K.Border(f, 2, "#7a5638");
    bool small = f.H < 100;
    double ww = Math.Min(270, f.W * 0.34), dx0 = f.X + 76, dx1 = f.R - ww - 14;
    double pts = (double)a["pts"], wpts = (double)a["wpts"], max = Quests.ACT_DAY[Quests.ACT_DAY.Count - 1].At;
    QxShield(new Box(f.X + 12, f.Y + 12, 52, f.H - 24), Js.Str(pts), false);
    K.Label(T("Сегодняшние очки активности"), dx0, f.Y + 14, K.Hand(small ? 12 : 14, 600), Kit.Tan2, "left", "middle");
    double cw = Math.Min(64, (dx1 - dx0) / 4 - 8), ch = small ? 40 : 48, cy = f.Y + 24;
    for (int i = 0; i < Quests.ACT_DAY.Count; i++) {
      double cx = dx0 + (dx1 - dx0) * (i + 0.5) / Quests.ACT_DAY.Count;
      QxChest("act_day_" + i, new Box(cx - cw / 2, cy, cw, ch), QX_DAY_CHEST[i], Quests.ACT_DAY[i].At, pts, Quests.ActGot(a, false, i), "day", i);
    }
    var track = new Box(dx0 + 8, cy + ch + 8, dx1 - dx0 - 16, 8);
    K.Rect(track, "#1a1209"); K.Border(track, 1, "#7a5638");
    K.Rect(new Box(track.X, track.Y, track.W * Math.Min(1, pts / max), track.H), "#f2c25a");
    foreach (var m in Quests.ACT_DAY) K.Rect(new Box(track.X + track.W * m.At / max - 2, track.Y - 3, 4, 14), "#7a5638");
    // неделя
    double wx = f.R - ww - 4;
    K.Rect(new Box(wx - 6, f.Y + 10, 1, f.H - 20), "rgba(122,86,56,0.6)");
    QxShield(new Box(wx + 4, f.Y + 12, 52, f.H - 24), Js.Str(wpts), true);
    K.Label(T("Недельные очки активности"), wx + 64, f.Y + 14, K.Hand(small ? 12 : 14, 600), Kit.Tan2, "left", "middle");
    double wcw = Math.Min(80, (ww - 70) / 2 - 8);
    for (int i = 0; i < Quests.ACT_WEEK.Count; i++)
      QxChest("act_week_" + i, new Box(wx + 64 + i * (wcw + 10), cy, wcw, ch + 14), QX_WEEK_CHEST[i], Quests.ACT_WEEK[i].At, wpts, Quests.ActGot(a, true, i), "week", i);
  }
  void QxShield(Box b, string text, bool gold) {
    var g = K.G; var grd = g.CreateLinearGradient(0, b.Y, 0, b.B);
    grd.AddColorStop(0, gold ? "#f2c25a" : "#5f86d6"); grd.AddColorStop(1, gold ? "#a8761c" : "#2f4f9e");
    g.FillStyle = grd; g.BeginPath(); g.MoveTo(b.X, b.Y); g.LineTo(b.R, b.Y); g.LineTo(b.R, b.Y + b.H * 0.72); g.LineTo(b.Cx, b.B); g.LineTo(b.X, b.Y + b.H * 0.72); g.ClosePath(); g.Fill();
    K.Label(text, b.Cx, b.Y + b.H * 0.4, K.Hand(20, 700), "#ffffff", "center", "middle", "#000000", 2);
  }
  // Сундук активности: открыт — галочка, хватает очков — золотая рамка, нажатие открывает.
  void QxChest(string key, Box r, string art, double at, double pts, bool got, string kind, int i) {
    bool ready = !got && pts >= at;
    K.Rect(r, "#3f2c1f"); K.Border(r, ready ? 2 : 1, ready ? Kit.Gold : "#7a5638");
    var o = Tiles.ObjArt(art + (got ? "o" : ""));
    double lh = 14;
    if (o != null && o.Img != null) {
      double k = Math.Min((r.W - 8) / o.W, (r.H - lh - 6) / o.H), w = o.W * k, h = o.H * k;
      K.G.Save(); if (!ready) K.G.GlobalAlpha = got ? 0.6 : 0.75;
      bool sm = K.G.ImageSmoothingEnabled; K.G.ImageSmoothingEnabled = true;
      K.G.DrawImage(o.Img, r.Cx - w / 2, r.Y + 3 + (r.H - lh - 6 - h) / 2, w, h);
      K.G.ImageSmoothingEnabled = sm; K.G.Restore();
    }
    if (got) K.Label("✓", r.R - 4, r.Y + 3, K.Hand(14, 700), "#9fe39f", "right", "top");
    K.Label(Js.Str(at), r.Cx, r.B - 3, K.Hand(12, 700), Kit.Muted, "center", "bottom");
    if (P.HitBox(key, r)) {
      string err; string txt = Quests.ClaimActivity(Pr, kind, i, out err);
      if (err != null) { Say(err); return; }
      Snd("rare"); Game.Save(); Say(T("Получено: ") + txt);
    }
  }

  // ---------- питомник строками (panelPets) ----------
  void DrawPets() {
    var S = D.Sys.Pets;
    P.Begin("pets", true);
    P.Head(T("Питомник"), Wallet() + T(" · корм: ") + "[b]" + Js.Str(PF.Count(Pr, "pet_food")) + "[/b]");
    ShowcasePets();   // витрина: пять питомцев вокруг ядра
    foreach (var id in S.KeysCopy()) PetRow(id);
    if (!string.IsNullOrEmpty(Pr.ActivePet) && P.Button("petOff", T("Оставить питомца дома"), "alt")) { Pr.ActivePet = null; PetRespawn(); Game.Save(); }
    P.End();
  }
  void PetRow(string id) {
    var d = D.Sys.Pets[id]; double lvl = PF.PetLevel(Pr, id); bool active = Pr.ActivePet == id;
    var btns = new List<RowWidget>();
    if (U.Truthy(lvl)) {
      if (active) btns.Add(new RowWidget { Text = T("С вами"), Kind = "#49d2a2" });
      else btns.Add(RowWidget.Btn("pick", T("Взять"), () => { Pr.ActivePet = id; PetRespawn(); Game.Save(); Snd("pick"); }, "go"));
      var c = PF.PetUpgradeCost(Pr, id);
      if (c != null) {
        string lb = T("Ур. ") + Js.Str(lvl + 1) + T(": корм ") + Js.Str(c.Feed) + " · " + Js.Str(c.Coins) + " ◉";
        btns.Add(RowWidget.Btn("up", lb, () => { Act(PF.UpgradePet(Pr, id), T("Питомец вырос!")); if (Pr.ActivePet == id) PetRespawn(); }, "tan", PF.Count(Pr, "pet_food") < c.Feed || Pr.Coins < c.Coins));
      } else btns.Add(new RowWidget { Text = T("МАКС") });
    } else if (d.Source == "quest") btns.Add(new RowWidget { Text = T("Задание: ") + D.Sys.Quests[d.Quest].Name });
    else {
      bool z = d.Currency == "zcoin";
      btns.Add(RowWidget.Btn("buy", Js.Str(d.Price) + (z ? " zC" : " ◉"), () => {
        string had = Pr.ActivePet;
        Act(PF.BuyPet(Pr, id), T("Новый питомец: ") + d.Name);
        if (string.IsNullOrEmpty(had) && !string.IsNullOrEmpty(Pr.ActivePet)) PetRespawn();
      }, z ? "zc" : "tan", (z ? Pr.Zcoin : Pr.Coins) < d.Price));
    }
    string stars = U.Truthy(lvl) ? new string('★', (int)lvl) + new string('☆', Math.Max(0, (int)(D.Sys.PetLevel.Max - lvl))) : null;
    string prog = U.Truthy(lvl) ? T("ур. ") + Js.Str(lvl) + " / " + Js.Str(D.Sys.PetLevel.Max) : T("не приручён");
    QxRow("pet_" + id, new List<QxTile> { new QxTile { Img = Assets.LoadImage(PetSrc(d.File)), Badge = active ? "✓" : null } }, d.Name, stars, d.Desc, null, null, prog, btns, active, !U.Truthy(lvl));
  }

  // ---------- «Что сильнее»: строка стихии (плитка цвета стихии, эффект, против кого сильна и слаба) ----------
  void QxElementRows(string cur) {
    foreach (var k in D.Elements.Keys) {
      var e = D.Elements[k];
      var strong = new List<G1Tok> { G1T("×1.25 ", "#8dff9e", true, 14) }; G1Els(strong, e.Strong);
      var weak = new List<G1Tok> { G1T("×0.8 ", "#ff8a8a", true, 14) }; G1Els(weak, e.Resisted);
      string name = e.Name ?? k;
      QxRow("el_" + k, new List<QxTile> { new QxTile { Glyph = name.Substring(0, 1), Fill = e.Color ?? "#888888" } }, name, k == cur ? T("ваше оружие") : null,
        D.ElementEffects[e.Effect] ?? "", null, new List<List<G1Tok>> { strong, weak }, null, null, k == cur);
    }
  }
}

}
