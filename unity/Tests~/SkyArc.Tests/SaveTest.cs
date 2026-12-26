// Сохранения и награды — те же проверки, что в tools/save_test.js: зависание из-за ошибки в окне, отказ хранилища,
// две копии сохранения, разовые награды, полный склад. Запуск: dotnet run -c Release -- save
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Tests {

public static class SaveTest {
  // Mode: "" — обычное, "throw" — запись с ошибкой, "silent" — запись молча не проходит, "noread" — чтение с ошибкой
  sealed class Store : IStorage {
    public Dictionary<string, string> S = new Dictionary<string, string>(); public string Mode = "";
    public string Get(string k) { if (Mode == "noread") throw new Exception("read"); string v; return S.TryGetValue(k, out v) && v != "" ? v : null; }
    public void Set(string k, string v) { if (Mode == "throw") throw new Exception("quota"); if (Mode != "silent") S[k] = v; }
    public string Raw(string k) { string v; return S.TryGetValue(k, out v) ? v : ""; }
    public double Coins(string k) { return (double)JObject.Parse(S[k])["coins"]; }
  }
  sealed class PanelUi : IGameUI {
    public int Opens, Seen;
    public void OnScene(string s, World w) { }
    public void OnEvents(List<GameEvent> e) { Seen += e.Count((x) => x.Type == "interact"); }
    public void OpenPanel(string a, Body o) { Opens++; throw new Exception("panel"); }
    public void ShowReward(GameEvent e) { }
    public void OnRunEnd(string r, RunStats s, LevelDef l, List<string> x) { }
    public void ShowBlessing(GameEvent e) { }
    public void Achievement(AchievementDef a) { }
    public void Banner(string t, string s) { }
    public Enemy Boss { get; set; }
  }
  sealed class Pay : IPaymentProvider {
    public int Fin; public PurchaseResult Order = new PurchaseResult { Status = "ok", OrderId = "X1", Sku = "zcoin_100" };
    public bool Test { get { return true; } }
    public List<ProductInfo> Products() { return new List<ProductInfo>(); }
    public void Purchase(string s, Action<PurchaseResult> d) { d(new PurchaseResult { Status = "ok", OrderId = "X1", Sku = s }); }
    public List<PurchaseResult> Pending() { return Fin > 0 ? new List<PurchaseResult>() : new List<PurchaseResult> { Order }; }
    public void Finish(string o) { Fin++; }
  }
  static int fails;
  static void Check(string name, bool ok, object extra = null) { Console.WriteLine((ok ? "OK   " : "FAIL ") + name + (extra != null ? " — " + extra : "")); if (!ok) fails++; }
  static Game Make(IStorage s, IGameUI ui = null) { var g = new Game(DataLoader.Load(new FileDataSource()), s, ui ?? new StubUi()); g.Profile.Settings.DevMoney = false; return g; }
  static void Fill(ProfileData p, int n) { while (p.Items.Count < n) PF.AddInstance(p, "w_novice_sword"); }

  public static int Run() {
    fails = 0; var warn = U.Warn; U.Warn = (m) => { };
    try { Loop(); foreach (var m in new[] { "throw", "silent" }) Refuse(m); Copies(); Rewards(); Full(); } finally { U.Warn = warn; }
    Console.WriteLine(fails != 0 ? "Ошибок: " + fails : "Все проверки сохранений и наград пройдены");
    return fails != 0 ? 1 : 0;
  }

  static void Loop() {
    var ui = new PanelUi(); var g = Make(new Store(), ui); g.StartHub(); int thrown = 0;
    g.World.Emit("interact", new GameEvent { Obj = new Npc { Kind = "npc", Id = "t", Action = "stable", Name = "t" } });
    g.World.Emit("interact", new GameEvent { Obj = new Npc { Kind = "npc", Id = "t", Action = "fest", Name = "t" } });
    for (int i = 0; i < 60; i++) try { g.Update(0.016, new GameInput()); } catch (Exception) { thrown++; }
    Check("ошибка в окне: одна, игра идёт дальше", thrown == 1 && g.World.Events.Count == 0, "ошибок " + thrown);
    Check("ошибка в событии не мешает следующему", ui.Opens == 2 && ui.Seen == 2, "открытий " + ui.Opens);
  }

  static void Refuse(string mode) {
    var st = new Store(); var g = Make(st); int failed = 0; g.OnSaveFailed = () => failed++; g.Profile.Coins = 5;
    Check(mode + ": обычное сохранение удалось", g.Save() && failed == 0);
    string disk = st.S[PF.KEY]; var pay = new Pay(); Payments.Use(pay);
    st.Mode = mode; g.Profile.Coins = 6; double z = g.Profile.Zcoin;
    bool r1 = g.Save(), r2 = g.Save();
    Check(mode + ": отказ виден, сообщение одно", !r1 && !r2 && failed == 1, "сообщений " + failed);
    Check(mode + ": покупка не засчитана", g.DeliverOrder(pay.Order) == null && pay.Fin == 0 && g.Profile.Zcoin == z && g.Profile.Purchases.Count == 0);
    PurchaseResult bought = null; g.BuyPack("zcoin_100", (r) => bought = r);
    Check(mode + ": магазину сказано, что не сохранилось", bought != null && bought.Status == "pending" && bought.Reason == "save" && g.Profile.Zcoin == z);
    Check(mode + ": на диске прежнее сохранение", st.S[PF.KEY] == disk);
    st.Mode = "";
    double got = g.RestorePurchases(); var saved = JObject.Parse(st.S[PF.KEY]);
    Check(mode + ": хранилище заработало — покупка выдана один раз", got > 0 && pay.Fin == 1 && (double)saved["zcoin"] == z + got && ((JArray)saved["purchases"]).Count == 1 && g.RestorePurchases() == 0, "+" + got);
    st.Mode = mode; g.Profile.Coins = 7; g.Save(); Check(mode + ": новый отказ — новое сообщение", failed == 2);
  }

  static void Copies() {
    var st = new Store(); var g = Make(st); var p = g.Profile;
    p.Coins = 100; g.Save(); p.Coins = 200; g.Save();
    Check("хранятся две последние копии", st.Coins(PF.KEY) == 200 && st.Coins(PF.PREV) == 100);
    var good = new Dictionary<string, string>(st.S);
    Action back = () => { st.S = new Dictionary<string, string>(good); }; Action<string> cut = (k) => { st.S[k] = st.S[k].Substring(0, st.S[k].Length - 50); };
    var q = PF.Load(st); Check("целое сохранение: без сообщений", q.Coins == 200 && PF.LoadNote == "");
    foreach (var bad in new[] { "cut", "null", "[]", "5" }) {
      back(); if (bad == "cut") cut(PF.KEY); else st.S[PF.KEY] = bad;
      string was = st.S[PF.KEY]; q = PF.Load(st);
      Check("испорчена текущая (" + bad + "): взята предыдущая", q.Coins == 100 && PF.LoadNote == "restored" && st.Raw(PF.BAD) == was);
      PF.Save(q, st); Check("  и после записи обе копии целые", st.Coins(PF.KEY) == 100 && st.Coins(PF.PREV) == 100);
    }
    back(); st.S[PF.KEY] = ""; q = PF.Load(st);
    Check("текущей нет: взята предыдущая", q.Coins == 100 && PF.LoadNote == "restored");
    back(); cut(PF.KEY); cut(PF.PREV); string was2 = st.S[PF.KEY]; q = PF.Load(st);
    Check("испорчены обе: новая игра, запись отложена", q.Coins != 100 && PF.LoadNote == "lost" && st.Raw(PF.BAD) == was2);
    PF.Save(q, st); PF.Load(st); Check("  отложенная запись не затёрта", st.Raw(PF.BAD) == was2 && PF.LoadNote == "");
    back(); PF.Reset(st); PF.Load(st);
    Check("«Новая игра» не возвращает старое", st.Raw(PF.KEY) == "" && st.Raw(PF.PREV) == "" && st.Raw(PF.BAD) == "" && PF.LoadNote == "");
    back(); st.S.Remove(PF.PREV); Check("сохранение прежних версий (одна копия)", PF.Load(st).Coins == 200 && PF.LoadNote == "");
    back(); st.Mode = "noread"; q = PF.Load(st); st.Mode = "";
    Check("чтение не удалось: это не новая игра", PF.LoadNote == "lost" && st.S[PF.KEY] == good[PF.KEY]);
    PF.Save(q, st); Check("  целое сохранение осталось предыдущей копией", st.Coins(PF.PREV) == 200);
  }

  static void Rewards() {
    foreach (var how in new[] { "defeat", "close", "success" }) {
      var st = new Store(); var g = Make(st); var p = g.Profile; p.Coins = 100;
      g.StartLevel("1.1"); p.Coins += 40;   // монеты забега
      foreach (var a in g.D.Sys.Achievements) if (a.Kind == "stat") p.Stats[a.Key] = 1e6;
      double sum = PF.CheckAchievements(p).Sum((a) => U.Or(a.Coins, 0)); var q = p;
      if (how == "close") { g.Save(); q = PF.Load(st); } else PF.EndRun(p, how == "success");
      Check("достижения, " + how + ": награда осталась", sum > 0 && q.Coins == 100 + sum + (how == "success" ? 40 : 0), q.Coins);
      Check("  второй раз не выдаётся", PF.CheckAchievements(q).Count == 0);
    }
    foreach (bool first in new[] { true, false }) {
      var g = Make(new Store()); var p = g.Profile; p.Coins = 100; g.StartLevel("1.1"); double n = PF.Count(p, "skill_token");
      g.ClaimReward(new GameEvent { First = first, Level = g.D.Levels["1.1"], Obj = new Npc() }, new RewardOption { Kind = "item", Id = "skill_token", N = 2, Coins = 50 }); PF.EndRun(p, false);
      Check("награда босса, поражение, первая победа " + first, p.Coins == (first ? 150 : 100) && PF.Count(p, "skill_token") == n + (first ? 2 : 0), p.Coins + " / " + PF.Count(p, "skill_token"));
    }
  }

  static void Full() {
    var D = DataLoader.Load(new FileDataSource()); PF.Init(D); bool all = true;
    foreach (int n in new[] { 39, 40 }) foreach (var id in D.HeroOrder) {
      if (id == "hunter") continue;
      var p = PF.Fresh(); p.Settings.DevMoney = false; p.Coins = p.Zcoin = 1e6; Fill(p, n); string err = PF.BuyHero(p, id);
      if (err != null || !p.OwnedHeroes.Contains(id) || !p.Items.Exists((i) => i.Id == D.Heroes[id].StartWeapon)) { all = false; Check("герой " + id + " при " + n + " предметах с оружием", false, err); }
    }
    Check("каждый купленный герой — с оружием, и при полном складе", all);
    int kept = 0, lost = 0;
    for (int k = 0; k < 500; k++) foreach (int n in new[] { 39, 40 }) {
      var p = PF.Fresh(); Fill(p, n); PF.GardenOf(p).Plots[0] = new PlotData { Seed = "seed_mystic", At = 1 }; var r = PF.Harvest(p, 0, U.NowMs());
      if (n == 40) { if (r.Err != null && PF.GardenOf(p).Plots[0].Seed == "seed_mystic") kept++; } else if (r.Err != null || r.Out.Count == 0) lost++;
    }
    Check("грядка: склад полон — урожай на месте", kept == 500, kept); Check("грядка: место есть — урожай получен", lost == 0);
    { var p = PF.Fresh(); Fill(p, 40); PF.GardenOf(p).Plots[0] = new PlotData { Seed = "seed_sunberry", At = 1 }; var r = PF.Harvest(p, 0, U.NowMs()); Check("обычный урожай при полном складе собирается", r.Err == null && r.Out.Count > 0); }
    { var p = PF.Fresh(); p.Settings.DevMoney = false; p.Coins = 1000; Fill(p, 40); var r = Stations.LuckSpin(p);
      Check("автомат удачи: склад полон — монеты не списаны", r.Err != null && p.Coins == 1000);
      p.Items.RemoveAt(p.Items.Count - 1); Check("автомат удачи: место есть — крутится", Stations.LuckSpin(p).Err == null && p.Coins < 1000); }
    foreach (int n in new[] { 40, 41, 42, 45 }) { var p = PF.Fresh(); Fill(p, n); var x = Stations.Fuse(p, Stations.Meltable(p).Take(2).Select((i) => i.Uid).ToList()); Check("слияние при " + n + " предметах", x.Err == null && x.Inst != null && p.Items.Count == n - 1); }
  }
}

}
