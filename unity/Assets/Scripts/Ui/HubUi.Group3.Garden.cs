// Группа 3: сад (порт panelGarden из src/ui/ui.js): шесть грядок; выбранная — посадить семя, полить, собрать урожай
// или открыть за монеты. Время — U.NowMs (Date.now в JS; в тестах подменяется).
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  internal int gardenSel;
  static double G3Now() { return U.NowMs(); }
  static string GardenFmt(double ms) {
    double m = Math.Ceiling(ms / 60000);
    return m >= 60 ? Js.Str(Math.Floor(m / 60)) + T(" ч ") + Js.Str(m % 60) + T(" мин") : Js.Str(m) + T(" мин");
  }
  void DrawGarden() {
    double now = G3Now(); int sel = gardenSel;
    var G = PF.GardenOf(Pr);
    P.Begin("garden");
    P.Head(T("Сад"), Wallet() + T(" · растения растут, даже когда игра закрыта"));
    // .plots: три колонки; выбор грядки — как вкладка (ключ «~plot»: автотест окон обходит каждую грядку отдельно)
    int n = G.Plots.Count;
    var st = new PlotStateData[n];
    for (int i = 0; i < n; i++) st[i] = PF.PlotState(Pr, i, now);
    int hit = P.Cards("~plot", n, 3, 66, (i, r) => {
      var s = st[i]; string name = s.Seed != null ? D.Seeds[s.Seed].Name : "";
      string t = s.Locked ? "🔒 " + Js.Str(s.Price) + " ◉" : s.Empty ? T("Пусто") : s.Ripe ? "✨ " + T("Созрело!") : Js.Str(Math.Round(s.K * 100)) + "% · " + GardenFmt(s.Left);
      if (i == sel) K.Border(r, 2, "#ffd23f");
      K.Label(T("Грядка ") + (i + 1), r.X + 8, r.Y + 14, K.Hand(15, 700), "#e8dcc0", "left", "middle");
      K.Label(name, r.X + 8, r.Y + 33, K.Hand(14, 500), "#bfe8a0", "left", "middle");
      K.Label(t, r.X + 8, r.Y + 52, K.Hand(14, 500), "#ffe7a8", "left", "middle");
    });
    if (hit >= 0) { Snd("click"); gardenSel = sel = hit; }
    var cur = PF.PlotState(Pr, sel, now);
    if (cur.Locked) {
      P.Text(T("Грядка закрыта. Откройте её — растите больше сразу."), 17, null, "center");
      if (P.Button("unlock", T("Открыть за ") + Js.Str(cur.Price) + " ◉", "go", Pr.Coins < cur.Price || sel != G.Open)) {
        string e = PF.UnlockPlot(Pr);
        if (e != null) Say(e); else { Snd("buy"); Game.Save(); }
      }
    } else if (cur.Empty) {
      var own = D.Seeds.Keys.FindAll((id) => PF.Count(Pr, id) > 0);
      if (own.Count > 0) foreach (var id in own) {
        string sid = id;
        ItemRow("gs_" + id, id, null, new[] { RowWidget.Label("×" + Js.Str(PF.Count(Pr, id))), RowWidget.Btn("plant", T("Посадить"), () => {
          string e = PF.Plant(Pr, sel, sid, G3Now());
          if (e != null) { Say(e); return; }
          Snd("pick"); Say(T("Посажено")); Game.Save();
        }, "go") });
      }
      else P.Text(T("Нет семян. Семена падают в подземельях (сундуки комнат, стражи, тайники, испытания), простые продаёт лавочница."), 17, null, "center");
    } else if (cur.Ripe) {
      P.Text(D.Seeds[cur.Seed].Name + " — " + T("урожай готов!"), 17, null, "center");
      if (P.Button("harvest", T("Собрать урожай"), "go")) GardenHarvest(sel);
    } else {
      var sd = D.Seeds[cur.Seed];
      P.Text(sd.Name + ": " + Js.Str(Math.Round(cur.K * 100)) + "% · " + T("осталось ") + GardenFmt(cur.Left) + "\n[s=14][c=" + Kit.Muted + "]" + sd.Desc + "[/c][/s]", 17, null, "center");
      if (P.Button("water", cur.Watered ? T("Полито") : T("Полить (растёт на треть быстрее)"), "tan", cur.Watered)) {
        string e = PF.Water(Pr, sel, G3Now());
        if (e != null) Say(e); else { Snd("orb"); Say(T("Полито — растёт быстрее")); Game.Save(); }
      }
    }
    P.End();
  }
  void GardenHarvest(int sel) {
    var r = PF.Harvest(Pr, sel, G3Now());
    if (r.Err != null) { Say(r.Err); return; }
    Snd("rare");
    var parts = new List<string>();
    foreach (var o in r.Out) {
      if (o.IsCoins) { parts.Add("+" + Js.Str(o.Coins) + " ◉"); continue; }
      var def = PF.ItemDefOf(o.Id);
      parts.Add((def != null ? def.Name : o.Id) + (o.N > 1 ? " ×" + Js.Str(o.N) : ""));
    }
    Say(T("Урожай: ") + string.Join(", ", parts));
    if (W != null) W.Emit("fx", new GameEvent { Kind = "sparkle", X = W.Player.X, Y = W.Player.Y - 30, Color = "#ffe07a" });
    Game.Save();
  }
}

}
