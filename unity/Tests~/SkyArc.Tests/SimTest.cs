// Порт tools/sim_test.js. Headless-проверка ядра: прогоняет каждый уровень (комнаты + босс) с ботом-игроком.
// Ловит исключения в паттернах боссов/ИИ и проверяет, что монстры, лут и сундуки стоят на достижимых клетках.
// Запуск: dotnet run -c Release -- sim [levelId … | --bosses]; PARTY=4 — прогон с пати из 5 героев.
using System;
using System.Collections.Generic;
using System.Linq;
using SkyArc.Core;

namespace SkyArc.Tests {

public static class SimTest {
  public static int Run(string[] args) {
    int PARTY = int.Parse(Environment.GetEnvironmentVariable("PARTY") ?? "0");
    var D = TestUtil.LoadData();
    var storage = new MemoryStorage();
    var ui = new StubUi();
    var game = new Game(D, storage, ui);

    var only = new List<string>(args);
    int fails = 0;
    // --bosses: каждый босс на арене уровня 1.1 (проверка всех паттернов, пока не у всех уровней есть карты)
    if (only.Count > 0 && only[0] == "--bosses") {
      var bas = D.Levels["1.1"];
      only = new List<string>();
      foreach (var bid in D.Bosses.Keys) {
        string id = "B:" + bid;
        var L0 = bas.Clone();
        L0.Id = id; L0.Name = D.Bosses[bid].Name; L0.Boss = bas.Boss.Clone(); L0.Boss.Id = bid; L0.Lvl = 5; L0.Finale = "boss";
        D.Levels[id] = L0;
        D.LevelOrder.Add(id); only.Add(id);
      }
    }
    foreach (var lid in D.LevelOrder.ToArray()) {
      if (only.Count > 0 && !only.Contains(lid)) continue;
      var L = D.Levels[lid];
      game.Profile = ProfileService.Fresh();
      game.Profile.HeroProg["hunter"] = new HeroProgress { Level = L.Lvl, Xp = 0 };
      foreach (var l in D.LevelOrder) { if (l == lid) break; game.Profile.Cleared[l] = new ClearedData { Count = 1, Best = 1 }; }
      // оружие и броня уровня этажа (обычный крафт/магазин, без реликвий), +2 улучшения
      Func<Func<WeaponDef, bool>, string> bestWeapon = (f) => U.StableSort(D.Weapons.Keys.FindAll((id) => f(D.Weapons[id])), (a, b) => U.Cmp(D.Weapons[b].Atk, D.Weapons[a].Atk)).FirstOrDefault();
      string wid = bestWeapon((w0) => w0.Floor == L.Floor && !w0.Relic && w0.Cls == "sword") ?? bestWeapon((w0) => w0.Floor == L.Floor && !w0.Relic);
      string aid = U.StableSort(D.Armor.Keys.FindAll((id) => D.Armor[id].Floor == L.Floor), (a, b) => U.Cmp(D.Armor[b].Def, D.Armor[a].Def))[0];
      var wi = ProfileService.AddInstance(game.Profile, wid); wi.Plus = 2; game.Profile.Equip.Weapon = wi.Uid; game.Profile.Sets[0].Weapon = wi.Uid;
      game.Profile.Equip.Armor = ProfileService.AddInstance(game.Profile, aid).Uid;
      if (PARTY != 0) {
        game.Profile.OwnedHeroes = D.HeroOrder.FindAll((id) => D.Heroes[id].Art);
        game.Profile.Party = game.Profile.OwnedHeroes.FindAll((id) => id != "hunter").Take(PARTY).ToList();
        foreach (var id in game.Profile.OwnedHeroes) game.Profile.HeroProg[id] = new HeroProgress { Level = L.Lvl, Xp = 0 };   // у каждого героя свой уровень
      }
      string err = game.StartLevel(lid);
      if (err != null) { Console.WriteLine(lid + " ERR " + err); fails++; continue; }
      var w = game.World; var nav = w.Nav; var dg = w.Dungeon;
      var problems = new List<string>();
      double t = 0, botT = 0;
      bool bossSeen = false, rewardSeen = false;
      const double dt = 1.0 / 30;
      var botFlow = new FlowField(nav, World.PLAYER_R);
      try {
        // бот: идёт к цели по полю потока, бьёт, уворачивается; бессмертен для проверки длинных боёв
        while (t < 900 && !dg.Finished) {   // бот не оптимален: на 5.5 ему бывает нужно больше 10 минут
          var p = w.Player;
          p.Hp = p.MaxHp;
          double mx = 0, my = 0;
          Body tgt = dg.Active != null ? (Body)w.Enemies.Find((e) => !e.Dead && !U.Truthy(e.SpawnT)) : dg.Objective;
          if (tgt != null) {
            bool has; double dx = 0, dy = 0;
            if (dg.Active != null) {
              if ((botT -= dt) <= 0) { botT = 0.4; botFlow.Build(tgt.X, tgt.Y); }
              has = botFlow.Dir(p.X, p.Y, out dx, out dy);
              double dd = U.Dist(p.X, p.Y, tgt.X, tgt.Y);
              if (dd < 90 && dd >= 30 && nav.Los(p.X, p.Y, tgt.X, tgt.Y)) {
                double a = U.AngTo(p.X, p.Y, tgt.X, tgt.Y);
                var probe = new Body { X = p.X, Y = p.Y, R = p.R, ReachOnly = true };
                if (nav.Move(probe, U.Cos(a) * 3, U.Sin(a) * 3) && U.Dist(probe.X, probe.Y, tgt.X, tgt.Y) < dd - 1) { dx = U.Cos(a); dy = U.Sin(a); has = true; }
              }
              if (dd < 30 || !has) { double a = U.AngTo(p.X, p.Y, tgt.X, tgt.Y); dx = -U.Sin(a); dy = U.Cos(a); has = true; }
            }
            else has = dg.ObjectiveDir(out dx, out dy);
            if (has) { mx = dx; my = dy; }
          }
          var inp = new GameInput { MoveX = mx, MoveY = my, Attack = true, Dodge = U.Random() < 0.01, Skill = U.Random() < 0.02, Ult = true };
          w.Update(dt, inp);
          foreach (var ev in w.Events) if (ev.Type == "reward") rewardSeen = true;
          w.Events.Clear();
          foreach (var e in w.Enemies) {
            if (e.IsBoss || e.Mini) bossSeen = true;
            if (e.Dead || e.DecoyOf != null) continue;
            if (!nav.IsWalk(e.X, e.Y)) problems.Add("враг " + e.Type + " в стене " + TestUtil.Fmt(e.X) + "," + TestUtil.Fmt(e.Y));
            else if (!nav.IsReach(e.X, e.Y)) problems.Add("враг " + e.Type + " вне зоны досягаемости героя " + TestUtil.Fmt(e.X) + "," + TestUtil.Fmt(e.Y));
          }
          // лут внутри закрытой комнаты — в её зоне досягаемости; лут снаружи (из прошлых комнат) — в общей
          Func<double, double, bool> globalReach = (x, y) => { int cx = nav.Cx(x), cy = nav.Cy(y); return nav.Inside(cx, cy) && nav.Reach[cy * nav.W + cx] == 1; };
          foreach (var l in w.LootList) {
            if (l.T < l.Pop) continue;
            bool inRoom = dg.Active != null && nav.InRegion(dg.Active.Reg, l.Tx, l.Ty);
            if (inRoom ? !nav.IsReach(l.Tx, l.Ty) : !globalReach(l.Tx, l.Ty)) problems.Add("лут в недоступном месте " + TestUtil.Fmt(l.Tx) + "," + TestUtil.Fmt(l.Ty));
          }
          if (!nav.IsWalk(p.X, p.Y)) problems.Add("герой в стене");
          else if (!nav.IsReach(p.X, p.Y)) problems.Add("герой вне проверенной зоны " + TestUtil.Fmt(p.X) + "," + TestUtil.Fmt(p.Y));
          t += dt;
        }
        foreach (var c in w.Chests) if (!nav.IsReach(c.X, c.Y)) problems.Add("сундук недоступен");
        foreach (var pt in w.Portals) if (!nav.IsReach(pt.X, pt.Y)) problems.Add("портал недоступен");
      } catch (Exception e) {
        problems.Add("ИСКЛЮЧЕНИЕ: " + TestUtil.FirstLines(e, 3));
      }
      if (!dg.Finished) {
        problems.Add("комнаты: " + string.Join(" ", dg.All.Select((r) => r.Id + (r.Cleared ? "✓" : r.Active ? "*" : "·") + (r.Wave != 0 ? "w" + r.Wave : ""))) +
          " | игрок " + TestUtil.Fmt(w.Player.X) + "," + TestUtil.Fmt(w.Player.Y) + " | враги: " + string.Join("; ", w.Enemies.FindAll((e) => !e.Dead).Select((e) => e.Type + "@" + TestUtil.Fmt(e.X) + "," + TestUtil.Fmt(e.Y) + " " + e.State + " hp" + e.Hp)));
      }
      // финал уровня: босс (x.5), мини-босс (x.3) или портал дальше без босса; разлом и тест боссов — всегда с боссом
      string fin = dg.Finale; bool needBoss = fin != "exit";
      if (w.Portals.Count == 0) problems.Add("нет портала после уровня");
      if (fin == "boss" && dg.Mode == "story" && !w.Portals.Exists((q) => q.Home)) problems.Add("нет выхода в хаб после босса этажа");
      if (fin != "boss" && w.Portals.Exists((q) => q.Home)) problems.Add("выход в хаб до босса этажа");
      bool ok = dg.Finished && bossSeen == needBoss && problems.Count == 0;
      if (!ok) fails++;
      var uniq = problems.Distinct().Take(5).ToList();
      string what = fin == "exit" ? "без босса" + (bossSeen ? " — НО БОСС БЫЛ" : "") : (fin == "mini" ? "мини-босс " : "босс ") + (bossSeen ? "был" : "НЕ появился");
      Console.WriteLine((ok ? "OK   " : "FAIL ") + lid + " " + L.Name + " — " + TestUtil.Fmt(t) + " с, " + what + (dg.Finished ? ", пройден" : ", не пройден") + (rewardSeen ? "" : "") + (uniq.Count > 0 ? "\n     " + string.Join("\n     ", uniq) : ""));
    }
    Console.WriteLine(fails != 0 ? "Проблем: " + fails : "Все уровни пройдены ботом без ошибок");
    return fails != 0 ? 1 : 0;
  }
}

}
