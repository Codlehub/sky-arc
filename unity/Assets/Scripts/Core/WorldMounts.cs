// Маунты (часть World, порт раздела «маунты» из src/core/world.js).
// Звери и механизмы (systems.json → mounts): верхом быстрее, удары принимает маунт, у каждого — своё умение.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class World {
  public Mount SpawnMount(string id, double x, double y, MountOpts opts = null) {
    var def = D.Sys.Mounts[id];
    if (def == null) return null;
    var pt = Nav.SafeDrop(x, y, 10) ?? Nav.NearestFree(x, y, PLAYER_R, 40) ?? new[] { x, y };
    var m = new Mount { Id = id, Def = def, X = pt[0], Y = pt[1], Hp = def.Hp, MaxHp = def.Hp, Face = 1, WalkT = 0, Moving = false, Rider = null, Cd = 0, TrailT = 0, Flash = 0 };
    if (opts != null) { m.Own = opts.Own; m.Wild = opts.Wild; m.OwnerPid = opts.OwnerPid; }
    Mounts.Add(m);
    return m;
  }
  public void MountUp(Hero h, Mount m) {
    if (h.Mount != null || m.Rider != null || h.Down || h.Carry) return;
    m.Rider = h; h.Mount = m;
    var pt = Nav.NearestFree(m.X, m.Y, PLAYER_R, 20);
    if (pt != null) { h.X = pt[0]; h.Y = pt[1]; }
    Emit("fx", new GameEvent { Kind = "dust", X = h.X, Y = h.Y });
    Emit("sfx", new GameEvent { Name = "equip" });
    if (!h.IsCompanion && !U.Truthy(Profile.Stats["rides"])) Emit("msg", new GameEvent { Text = T("Верхом! Удары принимает маунт, скачок — спешиться") });
    if (!h.IsCompanion) Profile.Stats["rides"] = U.Or(Profile.Stats["rides"], 0) + 1;
  }
  // Спешиться: маунт остаётся на месте; сломанный (прочность 0) убегает до конца уровня.
  public void Dismount(Hero h, bool broken) {
    var m = h.Mount;
    if (m == null) return;
    h.Mount = null; m.Rider = null; m.Moving = false;
    if (broken) {
      m.Gone = true; Mounts = Mounts.FindAll((o) => o != m);
      Emit("fx", new GameEvent { Kind = "poof", X = m.X, Y = m.Y - 16, Color = "#d9a066" });
      Emit("msg", new GameEvent { Text = m.Def.Name + T(" ранен и убегает") });
      h.Iframe = Math.Max(h.Iframe, 0.8);
      return;
    }
    DashTo(h, h.Face + Math.PI / 2, 34, 260, true);
    Emit("fx", new GameEvent { Kind = "dust", X = m.X, Y = m.Y });
  }
  public void UpdateMounts(double dt) {
    var list = Mounts;   // Dismount(…, true) заменяет список — обход идёт по прежнему, как for…of в JS
    for (int i = 0; i < list.Count; i++) {
      var m = list[i];
      m.Flash = Math.Max(0, m.Flash - dt);
      var h = m.Rider;
      if (h == null) continue;
      if (h.Down) { Dismount(h, false); continue; }
      m.X = h.X; m.Y = h.Y; m.WalkT = h.WalkT; m.Moving = h.Moving || h.Dash != null;
      if (Math.Abs(U.Cos(h.Face)) > 0.2) m.Face = U.Cos(h.Face) >= 0 ? 1 : -1;
      if (Kind == "dungeon") MountAbility(m, h, dt);
    }
  }
  Enemy NearestToMount(Mount m, double R) {
    Enemy best = null; double bd = R * R;
    for (int i = 0; i < Enemies.Count; i++) { var e = Enemies[i]; if (!e.Dead && e.SpawnT == 0 && e.DecoyOf == null) { double d = U.Dist2(e.X, e.Y, m.X, m.Y); if (d < bd) { bd = d; best = e; } } }
    return best;
  }
  public void MountAbility(Mount m, Hero h, double dt) {
    var def = m.Def; string A = def.Ability;
    if (A == "ram" || A == "shell") {   // таран на бегу; панцирь расталкивает и стоя
      if (A == "ram" && !m.Moving) return;
      var list = Enemies;
      for (int i = 0; i < list.Count; i++) {
        var e = list[i];
        double until;
        if (e.Dead || e.SpawnT != 0 || e.DecoyOf != null || U.Dist(e.X, e.Y, m.X, m.Y) > e.R + 18 || (m.Hit.TryGetValue(e, out until) ? until : 0) > Time) continue;
        m.Hit[e] = Time + 0.7;
        HitEnemy(e, def.Mult, new HitOpts { Kb = A == "ram" ? 28 : 18, NoUlt = true }, h);
      }
    } else if (A == "bite" || A == "zap") {
      if ((m.Cd -= dt) > 0) return;
      var e = NearestToMount(m, A == "bite" ? 64 : U.Or(def.Range, 200));
      if (e == null) { m.Cd = 0.2; return; }
      m.Cd = U.Or(def.Cd, 1);
      if (A == "zap") Emit("fx", new GameEvent { Kind = "bolt", X1 = m.X, Y1 = m.Y - 30, X2 = e.X, Y2 = e.Y - e.H * 0.4 });
      else Emit("fx", new GameEvent { Kind = "slash", X = e.X, Y = e.Y - 12, A = U.AngTo(m.X, m.Y, e.X, e.Y), R = 18, W = 1.4, Color = "#ffffff" });
      HitEnemy(e, def.Mult, new HitOpts { El = A == "zap" ? (!string.IsNullOrEmpty(def.El) ? def.El : "lightning") : null, NoUlt = true }, h);
    } else if (A == "fireTrail" || A == "frostTrail") {   // след на бегу: горит или замораживает
      if (!m.Moving || (m.TrailT -= dt) > 0) return;
      m.TrailT = 0.22;
      bool fire = A == "fireTrail";
      Hazards.Add(new Hazard { Owner = "player", Src = h, Shape = Shape.Circle(m.X, m.Y, 16), T = 0, Active = fire ? 1.6 : 2.2, Persist = true, Tick = 0.4, TickT = 0, Mult = def.Mult, Slow = fire ? 0 : 1.5, Color = fire ? "fire" : "blue", Age = 0, HitOpts = new HitOpts { El = fire ? "fire" : "water", NoUlt = true } });
    } else if (A == "petalAura") {   // лепестки вокруг замедляют врагов
      if ((m.Cd -= dt) > 0) return;
      m.Cd = 0.5;
      foreach (var e in EnemiesIn(m.X, m.Y, 80)) if (!e.IsBoss) { e.Status.Slow = 0.7; e.Status.SlowPct = 0.35; }
      Emit("fx", new GameEvent { Kind = "sparkle", X = m.X, Y = m.Y - 14, Color = "#ffb7da" });
    }
  }
}

}
