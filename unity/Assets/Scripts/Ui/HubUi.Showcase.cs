// Витрина (как «карьерные достижения» в лобби MOBA; веб — ui.showcase / achShowcase / bestShowcase / petShowcase):
// светящееся ядро с процентом, пять значков на лучах по кругу, справа — сводка. Стоит над списками достижений,
// бестиария и питомника.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  sealed class ScBadge { public IImage Img; public string Name; public bool On; }
  // Строка правой колонки: текст или полоска прогресса (Bar ≥ 0) с подписью справа (Right).
  sealed class ScLine { public string Text, Color = "#cfe0ff", Right; public double Size = 13, Bar = -1; public bool Bold; public IImage Img; }
  static readonly double[][] SC_POS = { new[] { 0.5, 0.15 }, new[] { 0.84, 0.42 }, new[] { 0.71, 0.80 }, new[] { 0.29, 0.80 }, new[] { 0.16, 0.42 } };   // вершины пятиугольника

  void Showcase(string key, string coreLabel, string coreValue, List<ScBadge> badges, List<ScLine> side) {
    bool narrow = P.Inner < 700;
    double sh = narrow ? 290 : 350, sideW = narrow ? 0 : 230;
    P.Block(key, sh, (b) => {
      ScStage(new Box(b.X, b.Y, b.W - (narrow ? 0 : sideW + 12), b.H), coreLabel, coreValue, badges);
      if (!narrow) ScSide(new Box(b.R - sideW, b.Y, sideW, b.H), side);
    });
    if (narrow) { double h = ScSideH(side) + 24; P.Block(key + "_side", h, (b) => ScSide(b, side)); }
  }
  void ScStage(Box s, string coreLabel, string coreValue, List<ScBadge> badges) {
    var g = K.G; double cx = s.Cx, cy = s.Y + s.H * 0.52;
    var bg = g.CreateRadialGradient(cx, cy, 0, cx, cy, Math.Max(s.W, s.H) * 0.62);
    bg.AddColorStop(0, "#3a78e6"); bg.AddColorStop(0.22, "#1d4fb0"); bg.AddColorStop(0.48, "#11307a"); bg.AddColorStop(0.72, "#0a1a4a"); bg.AddColorStop(1, "#070f30");
    g.FillStyle = bg; g.FillRect(s.X, s.Y, s.W, s.H);
    K.Border(s, 2, "rgba(232,198,106,0.6)");
    // искры фона
    g.FillStyle = "rgba(255,255,255,0.18)";
    for (int i = 0; i < 40; i++) g.FillRect(s.X + Tiles.Hash(i, 7, 3) * s.W, s.Y + Tiles.Hash(i, 9, 5) * s.H, 2, 2);
    bool small = s.H < 320;
    double ringR = small ? 110 : 150, coreR = small ? 48 : 62, br = small ? 29 : 40;
    g.StrokeStyle = "rgba(111,160,255,0.35)"; g.LineWidth = 2; g.BeginPath(); g.Arc(cx, cy, ringR, 0, Math.PI * 2); g.Stroke();
    // лучи к значкам: широкий полупрозрачный и тонкий яркий
    var pts = new List<double[]>();
    foreach (var p in SC_POS) pts.Add(new[] { s.X + p[0] * s.W, s.Y + p[1] * s.H });
    foreach (var w in new[] { new object[] { 8.0, "rgba(111,208,255,0.25)" }, new object[] { 3.0, "#9fe3ff" } }) {
      g.StrokeStyle = (string)w[1]; g.LineWidth = (double)w[0];
      foreach (var p in pts) { g.BeginPath(); g.MoveTo(cx, cy); g.LineTo(p[0], p[1]); g.Stroke(); }
    }
    // ядро
    var cg = g.CreateRadialGradient(cx, cy - coreR * 0.2, 2, cx, cy, coreR);
    cg.AddColorStop(0, "#8fd4ff"); cg.AddColorStop(0.4, "#3b86e6"); cg.AddColorStop(0.7, "#1a4fb0"); cg.AddColorStop(1, "#0f2f78");
    g.FillStyle = "rgba(111,208,255,0.3)"; g.BeginPath(); g.Arc(cx, cy, coreR + 10, 0, Math.PI * 2); g.Fill();
    g.FillStyle = cg; g.BeginPath(); g.Arc(cx, cy, coreR, 0, Math.PI * 2); g.Fill();
    g.StrokeStyle = "#9fe3ff"; g.LineWidth = 3; g.Stroke();
    double cfs = small ? 11 : 13; while (cfs > 8 && K.Measure(coreLabel, K.Hand(cfs, 700)) > coreR * 1.7) cfs--;   // длинная подпись (казахский) — мельче
    K.Label(coreLabel, cx, cy - coreR * 0.25, K.Hand(cfs, 700), "#dff3ff", "center", "middle");
    K.Label(coreValue, cx, cy + coreR * 0.2, K.Hand(small ? 20 : 26, 700), "#ffffff", "center", "middle", "#0a1a48", 2);
    // значки
    for (int i = 0; i < Math.Min(5, badges.Count); i++) {
      var bd = badges[i]; double x = pts[i][0], y = pts[i][1];
      var fg = g.CreateRadialGradient(x - br * 0.3, y - br * 0.3, 2, x, y, br);
      if (bd.On) { fg.AddColorStop(0, "#ffe9a8"); fg.AddColorStop(0.55, "#e0a83a"); fg.AddColorStop(1, "#7c520e"); }
      else { fg.AddColorStop(0, "#75809e"); fg.AddColorStop(0.6, "#3a4360"); fg.AddColorStop(1, "#1c2238"); }
      if (bd.On) { g.FillStyle = "rgba(255,215,106,0.35)"; g.BeginPath(); g.Arc(x, y, br + 8, 0, Math.PI * 2); g.Fill(); }
      g.FillStyle = fg; g.BeginPath(); g.Arc(x, y, br, 0, Math.PI * 2); g.Fill();
      g.StrokeStyle = bd.On ? "#fff1b8" : "#8a96b8"; g.LineWidth = 3; g.Stroke();
      if (bd.Img != null && bd.Img.Width > 0) {
        double m = br * 1.5, k = Math.Min(m / bd.Img.Width, m / bd.Img.Height), iw = bd.Img.Width * k, ih = bd.Img.Height * k;
        g.Save(); if (!bd.On) { g.Filter = "brightness(0)"; g.GlobalAlpha = 0.55; }
        bool sm = g.ImageSmoothingEnabled; g.ImageSmoothingEnabled = false;
        g.DrawImage(bd.Img, x - iw / 2, y - ih / 2, iw, ih);
        g.ImageSmoothingEnabled = sm; g.Restore();
      }
      var lines = K.Wrap(bd.Name ?? "", K.Hand(small ? 11 : 13, 700), small ? 104 : 140);
      for (int l = 0; l < Math.Min(2, lines.Count); l++) K.Label(lines[l], x, y + br + 6 + l * (small ? 13 : 15), K.Hand(small ? 11 : 13, 700), bd.On ? "#eaf4ff" : "#a6b2d0", "center", "top", "#0a1a48", 2);
    }
  }
  double ScSideH(List<ScLine> side) { double h = 0; foreach (var l in side) h += l.Img != null ? 64 : l.Bar >= 0 ? 26 : l.Size + 9; return h; }
  void ScSide(Box s, List<ScLine> side) {
    var g = K.G; var bg = g.CreateLinearGradient(0, s.Y, 0, s.B); bg.AddColorStop(0, "#13306f"); bg.AddColorStop(1, "#0b1f4c");
    g.FillStyle = bg; g.FillRect(s.X, s.Y, s.W, s.H); K.Border(s, 2, "rgba(232,198,106,0.6)");
    double y = s.Y + 12;
    foreach (var l in side) {
      if (l.Img != null) {
        double k = Math.Min(56.0 / l.Img.Width, 56.0 / l.Img.Height), w = l.Img.Width * k, h = l.Img.Height * k;
        bool sm = g.ImageSmoothingEnabled; g.ImageSmoothingEnabled = false; g.DrawImage(l.Img, s.Cx - w / 2, y + (56 - h) / 2, w, h); g.ImageSmoothingEnabled = sm;
        y += 64; continue;
      }
      if (l.Bar >= 0) {
        K.Label(l.Text, s.X + 12, y + 6, K.Hand(12, 600), "#dfe9ff", "left", "middle");
        if (l.Right != null) K.Label(l.Right, s.R - 12, y + 6, K.Hand(12, 700), "#ffe39a", "right", "middle");
        var bar = new Box(s.X + 12, y + 14, s.W - 24, 6);
        K.Rect(bar, "#0a1436"); K.Rect(new Box(bar.X, bar.Y, bar.W * Math.Min(1, l.Bar), bar.H), "#8fe0ff");
        y += 26; continue;
      }
      K.Label(l.Text, s.Cx, y + (l.Size + 4) / 2, K.Hand(l.Size, l.Bold ? 700 : 500), l.Color, "center", "middle");
      y += l.Size + 9;
    }
  }

  // ---------- что в витринах ----------
  static readonly Dictionary<string, string> ACH_ART = new Dictionary<string, string> { { "bosses", "seal" }, { "cleared", "crystal" }, { "abyss", "portal_gold" }, { "codexW", "forge" }, { "codexA", "stall" }, { "plus", "vending" }, { "heroes", "godstatue" } };
  static readonly Dictionary<string, string> ACH_STAT_ART = new Dictionary<string, string> { { "props", "chest_2" }, { "barrelKills", "chest_4" }, { "statues", "godstatue" }, { "trials", "seal" }, { "runsWon", "gate" }, { "daily", "chest_3" }, { "bossRush", "portal" }, { "harvests", "bed_ripe" }, { "mercs", "ev_camp" }, { "luck", "ev_slots" }, { "weekly", "chest_5" }, { "festTokens", "fest_winter" } };
  // Значок достижения — предмет мира по виду (победы над врагами — по ступени), как achArt в ui.js.
  static string AchArt(AchievementDef a) {
    string o;
    if (a.Kind == "stat" && a.Key == "kills") return a.Need < 10 ? "chest_1" : a.Need < 500 ? "chest_rare" : a.Need < 2000 ? "chest_5" : "altar";
    if (a.Kind == "stat") return ACH_STAT_ART.TryGetValue(a.Key ?? "", out o) ? o : "chest_1";
    return ACH_ART.TryGetValue(a.Kind ?? "", out o) ? o : "chest_1";
  }
  IImage ObjImg(string id) { var o = Tiles.ObjArt(id); return o != null ? o.Img : null; }
  bool AchGot(AchievementDef a) { return Pr.Achieved != null && U.Truthy(Pr.Achieved[a.Id]); }

  void ShowcaseAch() {
    var list = D.Sys.Achievements ?? new List<AchievementDef>();
    Func<AchievementDef, double> val = (a) => a.Zcoin * 100 + a.Coins, prog = (a) => a.Need > 0 ? Math.Min(1, PF.AchieveValue(Pr, a) / a.Need) : 0;
    var done = list.FindAll((a) => AchGot(a)); var open = list.FindAll((a) => !AchGot(a));
    StableSort(done, (a, b) => val(b).CompareTo(val(a))); StableSort(open, (a, b) => prog(b).CompareTo(prog(a)));
    var badges = new List<ScBadge>();
    foreach (var a in done) if (badges.Count < 5) badges.Add(new ScBadge { Img = ObjImg(AchArt(a)), Name = a.Name, On = true });
    foreach (var a in open) if (badges.Count < 5) badges.Add(new ScBadge { Img = ObjImg(AchArt(a)), Name = a.Name, On = false });
    double coins = 0, zc = 0; foreach (var a in done) { coins += a.Coins; zc += a.Zcoin; }
    var side = new List<ScLine> {
      new ScLine { Text = T("Обзор достижений"), Color = "#ffe39a", Size = 15, Bold = true }, new ScLine { Img = ObjImg("chest_5") },
      new ScLine { Text = T("Ур. ") + done.Count, Color = "#fff4d2", Size = 22, Bold = true }, new ScLine { Text = done.Count + " / " + list.Count },
      new ScLine { Text = T("Награды: ") + Js.Str(coins) + " ◉" + (zc > 0 ? " · " + Js.Str(zc) + " zC" : "") } };
    if (open.Count > 0) side.Add(new ScLine { Text = T("Близко к выполнению"), Color = "#ffe39a", Size = 13, Bold = true });
    for (int i = 0; i < Math.Min(2, open.Count); i++) side.Add(new ScLine { Text = open[i].Name, Bar = prog(open[i]), Right = Js.Str(Math.Min(open[i].Need, PF.AchieveValue(Pr, open[i]))) + " / " + Js.Str(open[i].Need) });
    Showcase("sc_ach", T("ВЫПОЛНЕНО"), Js.Str(Math.Round(done.Count * 100.0 / Math.Max(1, list.Count))) + "%", badges, side);
  }
  void ShowcaseBest() {
    var badges = new List<ScBadge>();
    foreach (var f in D.Floors) {
      var id = f.Levels[f.Levels.Count - 1].Boss.Id; var d = D.Bosses[id]; bool k = U.Truthy(Pr.Bestiary[id]);
      SpriteFrame fr = null; try { fr = Assets.Frame(d.Sprite, "down"); } catch (Exception) { fr = null; }
      badges.Add(new ScBadge { Img = fr != null ? fr.Img : null, Name = k ? d.Name : "???", On = k });
    }
    int nb = 0, ne = 0; foreach (var id in D.Bosses.Keys) if (U.Truthy(Pr.Bestiary[id])) nb++; foreach (var id in D.Enemies.Keys) if (U.Truthy(Pr.Bestiary[id])) ne++;
    int total = D.Bosses.Count + D.Enemies.Count;
    var side = new List<ScLine> {
      new ScLine { Text = T("Бестиарий"), Color = "#ffe39a", Size = 15, Bold = true }, new ScLine { Img = badges.Count > 0 && badges[0].On ? badges[0].Img : ObjImg("seal") },
      new ScLine { Text = (nb + ne) + " / " + total, Color = "#fff4d2", Size = 22, Bold = true },
      new ScLine { Text = T("Боссы: ") + nb + " / " + D.Bosses.Count }, new ScLine { Text = T("Враги: ") + ne + " / " + D.Enemies.Count },
      new ScLine { Text = T("Ударьте врага — откроется его слабость"), Color = "#a9bbe0", Size = 12 } };
    Showcase("sc_best", T("ИЗУЧЕНО"), Js.Str(Math.Round((nb + ne) * 100.0 / Math.Max(1, total))) + "%", badges, side);
  }
  void ShowcasePets() {
    var S = D.Sys.Pets; var ids = S.KeysCopy();
    Func<string, double> lvl = (id) => PF.PetLevel(Pr, id);
    StableSort(ids, (a, b) => { int ac = a == Pr.ActivePet ? 1 : 0, bc = b == Pr.ActivePet ? 1 : 0; return bc != ac ? bc - ac : lvl(b).CompareTo(lvl(a)); });
    var badges = new List<ScBadge>(); int owned = 0;
    foreach (var id in ids) { if (lvl(id) > 0) owned++; if (badges.Count < 5) badges.Add(new ScBadge { Img = Assets.LoadImage(PetSrc(S[id].File)), Name = S[id].Name + (lvl(id) > 0 ? " " + new string('★', (int)lvl(id)) : ""), On = lvl(id) > 0 }); }
    var side = new List<ScLine> { new ScLine { Text = T("С вами"), Color = "#ffe39a", Size = 15, Bold = true } };
    if (!string.IsNullOrEmpty(Pr.ActivePet) && S[Pr.ActivePet] != null) {
      var a = S[Pr.ActivePet];
      side.Add(new ScLine { Img = Assets.LoadImage(PetSrc(a.File)) });
      side.Add(new ScLine { Text = a.Name, Color = "#fff4d2", Size = 18, Bold = true });
      side.Add(new ScLine { Text = new string('★', (int)lvl(Pr.ActivePet)) + new string('☆', Math.Max(0, (int)(D.Sys.PetLevel.Max - lvl(Pr.ActivePet)))), Color = Kit.Gold });
    } else side.Add(new ScLine { Text = T("Питомец не выбран") });
    side.Add(new ScLine { Text = T("Корм: ") + Js.Str(PF.Count(Pr, "pet_food")) });
    Showcase("sc_pets", T("ПРИРУЧЕНО"), owned + " / " + ids.Count, badges, side);
  }
  // Устойчивая сортировка (как Array.prototype.sort в V8): List.Sort в .NET неустойчив.
  static void StableSort<TT>(List<TT> l, Comparison<TT> cmp) {
    var tmp = new List<KeyValuePair<int, TT>>();
    for (int i = 0; i < l.Count; i++) tmp.Add(new KeyValuePair<int, TT>(i, l[i]));
    tmp.Sort((a, b) => { int c = cmp(a.Value, b.Value); return c != 0 ? c : a.Key.CompareTo(b.Key); });
    for (int i = 0; i < l.Count; i++) l[i] = tmp[i].Value;
  }
}

}
