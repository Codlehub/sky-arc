// Уникальные стражи уровней (порт src/core/guards.js): помимо обычной атаки у каждого есть фирменный приём и окно уязвимости после него.
// Зоны приёма до удара не рисуются; перед каждым ударом страж делает замах (Warn → AI.Cue).
using System;
using System.Collections.Generic;

namespace SkyArc.Core {

public static partial class Guards {
  public static readonly string[] KINDS = { "ring", "cross", "shock", "charge3", "zones", "beam", "cloud", "blink", "shieldup", "summon" };

  static string Col(World w, Enemy e) { var d = w.D.Elements[e.El]; return d != null ? d.Color : "#ff5c5c"; }
  static double DmgOf(Enemy e, double k) { return e.Def.Dmg * e.DmgMul * k; }

  static Hazard Zone(World w, Enemy e, Shape shape, double t, double k, Action<Hazard> extra = null) {
    var z = new Hazard { Owner = "enemy", Color = "red", Shape = shape, T = t, Active = 0.2, Dmg = DmgOf(e, k) };
    if (extra != null) extra(z);
    return w.AddHazard(z);
  }
  static void Shoot(World w, Enemy e, double a, double speed, double k) {
    speed *= U.Or(w.D.Sys.Pace.EnemyProj, 1);   // в JS «w.D.sys.pace.enemyProj» без проверки раздела
    w.Projectiles.Add(new Projectile {
      Owner = "enemy", X = e.X + U.Cos(a) * (e.R + 4), Y = e.Y - 14 + U.Sin(a) * (e.R + 4), Vx = U.Cos(a) * speed, Vy = U.Sin(a) * speed,
      R = 6, Life = 2.4, Dmg = DmgOf(e, k), Color = Col(w, e), ProjKind = "orb", Ghost = false, Accel = 0, Spin = 0, Slow = 0,
    });
  }
  static void Later(World w, Enemy e, double t, Action fn) { w.After(t, () => { if (!e.Dead) fn(); }); }
  // Замах перед каждым ударом приёма (AI.Cue — тот же, что у обычных атак): ts — моменты ударов от начала приёма, с.
  // Удар ближе WIND_MIN к предыдущему своего замаха не получает: серию предупреждает первый.
  public static void Warn(World w, Enemy e, double[] ts) {
    double prev = 0;
    foreach (double t in ts) {
      double d = Math.Min(t - prev, AI.WIND_MAX), at = t - d;
      if (d < AI.WIND_MIN - 0.01) continue;
      if (at < 0.02) AI.Cue(w, e, d); else Later(w, e, at, () => AI.Cue(w, e, d));
      prev = t;
    }
  }

  // Сколько секунд страж занят приёмом (потом — окно уязвимости).
  public static double Busy(string kind) {
    switch (kind) {
      case "ring": return 1.5;
      case "cross": return 1.3;
      case "shock": return 1.7;
      case "charge3": return 3;
      case "zones": return 2;
      case "beam": return 3.2;
      case "cloud": return 1.2;
      case "blink": return 1.4;
      case "shieldup": return 2.6;
      case "summon": return 1.2;
    }
    // в JS CAST[kind] === undefined → TypeError на «c.busy»
    throw new InvalidOperationException("Неизвестный приём стража: " + kind);
  }

  static void Run(string kind, World w, Enemy e) {
    switch (kind) {
      case "ring":
        Warn(w, e, new[] { 0.7, 1.2 });
        for (int v0 = 0; v0 < 2; v0++) {
          int v = v0;
          Later(w, e, 0.7 + v * 0.5, () => { for (int i = 0; i < 12; i++) Shoot(w, e, (i + v * 0.5) / 12 * U.TAU, 130, 0.8); });
        }
        break;
      case "cross": {
        var t = w.TargetFor(e); double a = U.AngTo(e.X, e.Y, t.X, t.Y);
        Warn(w, e, new[] { 0.9 });
        for (int i = 0; i < 4; i++) Zone(w, e, Shape.Line(e.X, e.Y, a + i * Math.PI / 2, 280, 36), 0.9, 1.3);
        break;
      }
      case "shock":
        Warn(w, e, new[] { 0.8, 1.15, 1.5 });
        for (int i = 0; i < 3; i++) Zone(w, e, Shape.Ring(e.X, e.Y, 34 + i * 58, 74 + i * 58), 0.8 + i * 0.35, 1.2);
        break;
      case "charge3":
        for (int i = 0; i < 3; i++) Later(w, e, i * 0.9, () => {
          var t = w.TargetFor(e); double a = U.AngTo(e.X, e.Y, t.X, t.Y), len = 180;
          e.Face = a;
          Warn(w, e, new[] { 0.55 });
          Zone(w, e, Shape.Line(e.X, e.Y, a, len, 36), 0.55, 1.1);
          Later(w, e, 0.55, () => w.Nav.Move(e, U.Cos(a) * len, U.Sin(a) * len));
        });
        break;
      case "zones":
        Warn(w, e, new[] { 1.0, 1.8 });
        for (int v = 0; v < 2; v++) Later(w, e, v * 0.8, () => {
          var alive = w.AliveHeroes();
          for (int i = 0; i < alive.Count && i < 3; i++) {
            var h = alive[i];
            double dx = (w.Rng.Next() - 0.5) * 50, dy = (w.Rng.Next() - 0.5) * 50;
            var pt = w.Nav.SafeDrop(h.X + dx, h.Y + dy, 4) ?? new[] { h.X, h.Y };
            Zone(w, e, Shape.Circle(pt[0], pt[1], 48), 1, 1.2);
          }
        });
        break;
      case "beam": {
        var t = w.TargetFor(e); int dir = w.Rng.Chance(0.5) ? 1 : -1;
        Warn(w, e, new[] { 0.9 });
        w.AddHazard(new Hazard {
          Owner = "enemy", Color = "red", Shape = Shape.Line(e.X, e.Y, U.AngTo(e.X, e.Y, t.X, t.Y) - dir * 0.6, 270, 24), T = 0.9, Active = 2.2, Persist = true, Tick = 0.3, TickT = 0, Dmg = DmgOf(e, 0.6), Beam = true,
          Follow = (q, dt) => { if (e.Dead) { q.Active = 0; return; } if (q.T <= 0) q.Shape.A += dir * 1.15 * dt; q.Shape.X = e.X; q.Shape.Y = e.Y; },
        });
        break;
      }
      case "cloud": {
        Warn(w, e, new[] { 0.7 });
        var alive = w.AliveHeroes();
        for (int i = 0; i < alive.Count && i < 2; i++) {
          var h = alive[i];
          Zone(w, e, Shape.Circle(h.X, h.Y, 64), 0.7, 0.3, (z) => { z.Active = 3.5; z.Persist = true; z.Tick = 0.5; z.TickT = 0; z.Slow = 1.2; z.Color = "purple"; });
        }
        break;
      }
      case "blink": {
        var t = w.TargetFor(e); double back = U.Or(t.Face, 0) + Math.PI;
        var pt = w.Nav.SafeDrop(t.X + U.Cos(back) * 54, t.Y + U.Sin(back) * 54, e.R);
        w.Emit("fx", new GameEvent { Kind = "poof", X = e.X, Y = e.Y - 20, Color = Col(w, e) });
        if (pt != null) { e.X = pt[0]; e.Y = pt[1]; }
        double a = U.AngTo(e.X, e.Y, t.X, t.Y);
        e.Face = a;
        w.Emit("fx", new GameEvent { Kind = "poof", X = e.X, Y = e.Y - 20, Color = Col(w, e) });
        Warn(w, e, new[] { 0.65 });
        Zone(w, e, Shape.Cone(e.X, e.Y, 90, a, U.Deg(110)), 0.65, 1.4);
        break;
      }
      case "shieldup": {
        e.ShieldTime = 2.6;
        Warn(w, e, new[] { 0.7, 1.6 });
        var t = w.TargetFor(e); double a = U.AngTo(e.X, e.Y, t.X, t.Y);
        for (int v0 = 0; v0 < 2; v0++) Later(w, e, 0.7 + v0 * 0.9, () => { for (int i = -2; i <= 2; i++) Shoot(w, e, a + i * 0.28, 150, 0.8); });
        break;
      }
      case "summon": {
        int alive = w.Enemies.FindAll((o) => !o.Dead && o.SummonedBy == e).Count;
        for (int i = alive; i < Math.Min(alive + 2, 3); i++) {
          string type = w.Rng.Pick(w.Level.Enemies);
          double dx = (w.Rng.Next() - 0.5) * 120, dy = (w.Rng.Next() - 0.5) * 120;
          var pt = w.Nav.SafeDrop(e.X + dx, e.Y + dy, 12);
          if (pt == null) continue;
          var m = AI.MakeEnemy(w, type, pt[0], pt[1], new EnemyOpts { Summoned = true, HpMul = 0.4 });
          m.Room = e.Room; m.SummonedBy = e;
          w.Enemies.Add(m);
          w.Emit("fx", new GameEvent { Kind = "portal", X = pt[0], Y = pt[1] });
        }
        break;
      }
    }
  }

  // true — страж занят приёмом, обычное поведение в этот кадр не выполняется.
  public static bool Update(World w, Enemy e, double dt) {
    if (e.SigBusy > 0) {
      e.SigBusy -= dt;
      if (e.SigBusy <= 0) e.VulnTime = Math.Max(e.VulnTime, 1.5);   // окно для ответа
      return true;
    }
    if (!e.SigCd.HasValue) e.SigCd = 2.5;
    e.SigCd -= dt;
    if (e.SigCd.Value > 0 || e.State != "idle") return false;
    var t = w.TargetFor(e);
    if (U.Dist(e.X, e.Y, t.X, t.Y) > 340) return false;
    string kind = e.Def.Sig.Kind;
    double busy = Busy(kind);
    e.SigCd = U.Or(e.Def.Sig.Cd, 7);
    e.SigBusy = busy;
    e.Moving = false;
    Run(kind, w, e);
    return true;
  }
}

}
