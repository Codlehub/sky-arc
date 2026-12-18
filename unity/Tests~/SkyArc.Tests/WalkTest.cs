// Порт tools/walk_test.js. Тест проходимости «как человек с клавиатурой»: на каждой карте герой идёт от входа к каждой комнате и точке
// (NPC, сундук, выход), нажимая только 8 направлений WASD (направление пути округляется до 45°).
// Если 3 с нет прогресса — фиксируем место застревания.
using System;
using System.Collections.Generic;
using SkyArc.Core;

namespace SkyArc.Tests {

public static class WalkTest {
  sealed class Target { public string Id; public double X, Y, Tol; }

  public static int Run(string[] onlyArgs) {
    var D = TestUtil.LoadData();
    ProfileService.Init(D); Combat.Init(D);
    var only = new List<string>(onlyArgs);
    int fails = 0;
    foreach (var map in D.Nav.Keys) {
      if (only.Count > 0 && !only.Contains(map)) continue;
      var nav = new NavGrid(D.Nav[map]);
      var w = new World(new WorldOpts { Data = D, Profile = ProfileService.Fresh(), Nav = nav, Kind = "hub", Spawn = nav.Start });
      var p = w.Player; var flow = new FlowField(nav, World.PLAYER_R);
      var targets = new List<Target>();
      foreach (var r in nav.Rooms) targets.Add(new Target { Id = "комната " + r.Id, X = r.X, Y = r.Y, Tol = Math.Min(r.R * 0.5, 60) });
      foreach (var kv in nav.Points) targets.Add(new Target { Id = "точка " + kv.Key, X = kv.Value[0], Y = kv.Value[1], Tol = 40 });
      var stuck = new List<string>();
      foreach (var t in targets) {
        // цель — ближайшая клетка пола (точка NPC может стоять на краю клумбы/пьедестала, взаимодействие — в радиусе)
        var snapT = nav.NearestFree(t.X, t.Y, p.R, 12, (x, y) => nav.IsReach(x, y));
        if (snapT != null) { t.Tol += U.Dist(snapT[0], snapT[1], t.X, t.Y); t.X = snapT[0]; t.Y = snapT[1]; }
        p.X = nav.Start[0]; p.Y = nav.Start[1];
        var s0 = nav.NearestFree(p.X, p.Y, p.R, 40, (x, y) => nav.IsReach(x, y)); p.X = s0[0]; p.Y = s0[1];
        flow.Build(t.X, t.Y);
        double time = 0, lastProg = 0, best = double.PositiveInfinity;
        bool ok = false;
        while (time < 90) {
          double d = U.Dist(p.X, p.Y, t.X, t.Y);
          if (d < t.Tol) { ok = true; break; }
          double fd = flow.DistAt(p.X, p.Y);
          if (fd >= 0 && fd < best - 0.5) { best = fd; lastProg = time; }
          if (time - lastProg > 3) break;
          double dx, dy;
          if (!flow.Dir(p.X, p.Y, out dx, out dy)) { dx = (t.X - p.X) / d; dy = (t.Y - p.Y) / d; }
          // клавиатура: только 8 направлений
          double a = U.Round(Math.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
          w.UpdateHero(p, 1.0 / 60, new GameInput { MoveX = U.Round(Math.Cos(a)), MoveY = U.Round(Math.Sin(a)) });
          time += 1.0 / 60;
        }
        if (!ok) stuck.Add(t.Id + " — застрял у (" + TestUtil.Fmt(p.X / nav.Scale) + "," + TestUtil.Fmt(p.Y / nav.Scale) + ") px карты");
      }
      if (stuck.Count > 0) fails++;
      Console.WriteLine((stuck.Count > 0 ? "FAIL " : "OK   ") + map + ": целей " + targets.Count + (stuck.Count > 0 ? "\n     " + string.Join("\n     ", stuck) : ""));
    }
    Console.WriteLine(fails != 0 ? "Карт с проблемами: " + fails : "Все цели на всех картах достижимы клавиатурой");
    return fails != 0 ? 1 : 0;
  }
}

}
