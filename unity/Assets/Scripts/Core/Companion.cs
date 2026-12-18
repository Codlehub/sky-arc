// ИИ союзника пати (порт src/core/companion.js). Выдаёт тот же объект ввода, что и игрок —
// в сетевой версии вместо него придёт ввод другого игрока.
using System;

namespace SkyArc.Core {

public static partial class Companion {
  public static GameInput Think(World world, Hero h, double dt) {
    var inp = new GameInput();
    var p = world.Player;
    if (h.Flow == null) { h.Flow = new FlowField(world.Nav, World.PLAYER_R); h.FlowT = 0; h.Slot = world.Heroes.IndexOf(h); }
    h.FlowT -= dt;

    // 1) опасность: стоим в будущей зоне удара — выходим (и кувыркаемся, если близко к срабатыванию)
    var hz = world.Hazards;
    for (int i = 0; i < hz.Count; i++) {
      var z = hz[i];
      if (z.Owner == "player" || !(z.T > 0 || z.Persist)) continue;
      if (!Combat.InShape(z.Shape, h.X, h.Y, h.R + 6)) continue;
      double a;
      if (z.Shape.Kind == ShapeKind.Line) {
        double n = z.Shape.A + Math.PI / 2, side = U.Or(U.Sign(-(h.X - z.Shape.X) * U.Sin(z.Shape.A) + (h.Y - z.Shape.Y) * U.Cos(z.Shape.A)), 1);
        a = n + (side < 0 ? Math.PI : 0);
      }
      else a = U.AngTo(z.Shape.X, z.Shape.Y, h.X, h.Y);
      inp.MoveX = U.Cos(a); inp.MoveY = U.Sin(a);
      if (z.T > 0 && z.T < 0.35 && h.Stamina > 40) inp.Dodge = true;
      return inp;
    }

    // 2) поднять упавшего союзника (если рядом нет врагов)
    var downed = world.Heroes.Find((o) => o != h && o.Down && o.ReviveT > -1);
    if (downed != null && !world.Enemies.Exists((e) => !e.Dead && e.SpawnT == 0 && U.Dist(e.X, e.Y, downed.X, downed.Y) < 70)) {
      GoTo(world, h, downed.X, downed.Y, inp, 20);
      return inp;
    }

    // 3) бой
    if (h.Hp < h.MaxHp * 0.35) inp.Potion = true;
    var t = NearestEnemy(world, h);
    if (t != null) {
      bool melee = h.Weapon.Cls.Kind == "melee";
      double reach = world.AttackReach(h);
      double want = melee ? reach * 0.7 : reach * 0.65;
      double d = U.Dist(h.X, h.Y, t.X, t.Y);
      h.LockTarget = t;
      if (d > want + t.R || (!melee && !world.Nav.Los(h.X, h.Y, t.X, t.Y))) GoTo(world, h, t.X, t.Y, inp, want);
      else if (!melee && d < want * 0.5) { double a = U.AngTo(t.X, t.Y, h.X, h.Y); inp.MoveX = U.Cos(a); inp.MoveY = U.Sin(a); }
      else { // обход по кругу, чтобы не стоять столбом
        double a = U.AngTo(t.X, t.Y, h.X, h.Y) + (h.Slot % 2 != 0 ? 1 : -1) * 1.2;
        inp.MoveX = U.Cos(a) * 0.35; inp.MoveY = U.Sin(a) * 0.35;
      }
      inp.Attack = world.TargetInReach(h, t, reach);
      if (inp.Attack && h.SkillCd <= 0 && U.Random() < dt * 0.8) inp.Skill = true;
      if (h.Ult >= World.ULT_MAX && h.UltCd <= 0 && (t.IsBoss || world.Enemies.FindAll((e) => !e.Dead).Count >= 3)) inp.Ult = true;
      return inp;
    }

    // 4) следовать за игроком своим местом в строю
    double ang = ((double)h.Slot / Math.Max(1, world.Heroes.Count - 1)) * Math.PI + Math.PI * 0.5 + U.Or(p.Face, 0);
    double fx = p.X + U.Cos(ang) * 46, fy = p.Y + U.Sin(ang) * 46;
    if (U.Dist(h.X, h.Y, p.X, p.Y) > 380) { // отстал слишком далеко — догоняет рядом с игроком
      var pt = world.Nav.RandomSpawn(world.Rng, p.X, p.Y, 60, h.R, null, 0);
      if (pt != null) { h.X = pt[0]; h.Y = pt[1]; world.Emit("fx", new GameEvent { Kind = "poof", X = h.X, Y = h.Y - 20, Color = "#9fe3ff" }); }
    } else if (U.Dist(h.X, h.Y, fx, fy) > 24) GoTo(world, h, fx, fy, inp, 10);
    return inp;
  }

  static Enemy NearestEnemy(World world, Hero h) {
    Enemy best = null; double bd = 520 * 520;
    var en = world.Enemies;
    for (int i = 0; i < en.Count; i++) {
      var e = en[i];
      if (e.Dead || e.SpawnT != 0 || e.Hidden) continue;
      double d = U.Dist2(h.X, h.Y, e.X, e.Y);
      if (d < bd) { bd = d; best = e; }
    }
    return best;
  }

  // Путь по полю потока (обходит стены), вблизи — напрямую.
  static void GoTo(World world, Hero h, double x, double y, GameInput inp, double stopAt) {
    double d = U.Dist(h.X, h.Y, x, y);
    if (d <= stopAt) return;
    double dx, dy;
    if (d < 90 && world.Nav.Los(h.X, h.Y, x, y)) { dx = (x - h.X) / d; dy = (y - h.Y) / d; }
    else {
      if (h.FlowT <= 0 || h.FlowGoal == null || U.Dist(h.FlowGoal[0], h.FlowGoal[1], x, y) > 40) {
        h.Flow.Build(x, y); h.FlowGoal = new[] { x, y }; h.FlowT = 0.4;
      }
      if (!h.Flow.Dir(h.X, h.Y, out dx, out dy)) { dx = (x - h.X) / d; dy = (y - h.Y) / d; }
    }
    inp.MoveX = dx; inp.MoveY = dy;
  }
}

}
