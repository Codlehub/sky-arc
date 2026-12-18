// Питомец (порт src/core/pets.js): сопровождает героя в хабе и данже, без HP и столкновений, не заменяет участника пати.
// Способность срабатывает сама; попадания питомца не заряжают ульту героя.
using System;
using System.Collections.Generic;

namespace SkyArc.Core {

public static partial class Pets {
  public static Pet Make(World world, string id) {
    var def = world.D.Sys.Pets[id]; var pw = ProfileService.PetPowerOf(world.Profile, id); var p = world.Player;
    if (def.Ability == "collect") world.PetCollectR = def.Radius;
    return new Pet {
      Kind = "pet", Id = id, Def = def, Power = pw, Cd = def.Cd * pw.Cd, CdT = 1, X = p.X + 24, Y = p.Y + 18, R = 6, H = 34, ReachOnly = true, Steer = true,
      Face = 0, Moving = false, WalkT = 0, Stuck = 0, Flash = 0,
    };
  }

  static void Teleport(World world, Pet pet) {
    var p = world.Player;
    var pt = world.Nav.RandomSpawn(world.Rng, p.X, p.Y, 56, 8, null, 0) ?? new[] { p.X, p.Y };
    pet.X = pt[0]; pet.Y = pt[1]; pet.Stuck = 0;
    world.Emit("fx", new GameEvent { Kind = "poof", X = pet.X, Y = pet.Y - 16, Color = "#c9b6ff" });
  }

  static Enemy TargetOf(World world, Pet pet, double range) {
    var p = world.Player;
    if (p.Target != null && !p.Target.Dead && !U.Truthy(p.Target.SpawnT) && U.Dist(p.X, p.Y, p.Target.X, p.Target.Y) < range) return p.Target;
    Enemy best = null; double bd = range * range;
    foreach (var e in world.Enemies) {
      if (e.Dead || U.Truthy(e.SpawnT) || e.Hidden) continue;
      double d = U.Dist2(p.X, p.Y, e.X, e.Y);
      if (d < bd) { bd = d; best = e; }
    }
    return best;
  }

  public static void Update(World world, double dt) {
    var pet = world.Pet; var p = world.Player;
    if (pet == null) return;
    TrackStatus(pet, p);
    pet.Flash = Math.Max(0, pet.Flash - dt);
    pet.WalkT += dt;
    // держится сбоку-сзади от героя
    double a = U.Or(p.Face, 0) + Math.PI * 0.75, tx = p.X + U.Cos(a) * 34, ty = p.Y + U.Sin(a) * 34;
    double d = U.Dist(pet.X, pet.Y, tx, ty), far = U.Dist(pet.X, pet.Y, p.X, p.Y);
    pet.Moving = d > 14;
    if (far > 300) Teleport(world, pet);
    else if (pet.Moving) {
      double k = Math.Min(1, far / 90), sp = U.Or(p.Speed, 130) * (0.85 + 0.6 * k), x0 = pet.X, y0 = pet.Y;
      world.Nav.Move(pet, (tx - pet.X) / d * sp * dt, (ty - pet.Y) / d * sp * dt);
      if (Math.Abs(tx - pet.X) > 2) pet.Face = tx > pet.X ? 1 : -1;
      // застрял: почти не сдвинулся, хотя должен идти
      pet.Stuck = U.Dist(pet.X, pet.Y, x0, y0) < sp * dt * 0.25 ? pet.Stuck + dt : 0;
      if (pet.Stuck > 0.7) Teleport(world, pet);
    }
    if (world.Kind != "dungeon" || p.Down) return;
    pet.CdT -= dt;
    if (pet.CdT > 0) return;
    if (Cast(world, pet)) { pet.CdT = pet.Cd; pet.Flash = 0.3; }
    else pet.CdT = 0.3;
  }

  static HitOpts PetHit(string el) { return new HitOpts { El = el, NoUlt = true, NoBuff = true, IgnoreFront = true }; }

  // Возвращает true, если способность сработала.
  static bool Cast(World world, Pet pet) {
    var d = pet.Def; double M = pet.Power.Mul; var p = world.Player;
    switch (d.Ability) {
      case "collect":
        return false; // радиус сбора действует постоянно
      case "bolt": {
        var t = TargetOf(world, pet, 300); if (t == null) return false;
        world.Emit("fx", new GameEvent { Kind = "bolt", X1 = pet.X, Y1 = pet.Y - 16, X2 = t.X, Y2 = t.Y - t.H * 0.4 });
        world.HitEnemy(t, d.Pct * M, PetHit(d.El), p);
        return true;
      }
      case "bite": {
        var t = TargetOf(world, pet, 240); if (t == null) return false;
        pet.X = t.X + (pet.X < t.X ? -t.R - 8 : t.R + 8); pet.Y = t.Y;
        world.Emit("fx", new GameEvent { Kind = "spark", X = t.X, Y = t.Y - t.H * 0.4, Color = "#ff7a3c" });
        world.HitEnemy(t, d.Pct * M, PetHit(d.El), p);
        return true;
      }
      case "breath": {
        var t = TargetOf(world, pet, 280); if (t == null) return false;
        world.Emit("fx", new GameEvent { Kind = "nova", X = t.X, Y = t.Y, R = d.Radius, Color = "#ff8a3c" });
        foreach (var e in world.EnemiesIn(t.X, t.Y, d.Radius)) world.HitEnemy(e, d.Pct * M, PetHit(d.El), p);
        return true;
      }
      case "wetheal": {
        var t = TargetOf(world, pet, 280);
        if (t == null && p.Hp >= p.MaxHp) return false;
        if (t != null) { t.Status.Wet = 4; world.Emit("fx", new GameEvent { Kind = "spark", X = t.X, Y = t.Y - t.H * 0.4, Color = "#3fa9ff" }); }
        if (p.Hp < p.MaxHp) Heal(world, p, d.Heal * M);
        return true;
      }
      case "shield":
        if (!world.InCombat()) return false;
        p.ShieldHp = U.Round(p.MaxHp * d.Shield * M); p.ShieldT = d.Dur;
        world.Emit("fx", new GameEvent { Kind = "nova", X = p.X, Y = p.Y - 20, R = 30, Color = "#b9a7ff" });
        return true;
      case "cleanse": {
        // Object.keys(p.status).filter((k) => p.status[k] > 0): ключи — в порядке появления у героя (см. TrackStatus)
        string bad = null;
        foreach (var k in pet.StatusKeys) if (StatusVal(p.Status, k) > 0) { bad = k; break; }
        if (p.Hp >= p.MaxHp * 0.92 && bad == null) return false;
        if (bad != null) SetStatus(p.Status, bad, 0);
        Heal(world, p, d.Heal * M);
        return true;
      }
      case "taunt": {
        var list = world.Enemies.FindAll((e) => !e.Dead && !U.Truthy(e.SpawnT) && !e.IsBoss && U.Dist(e.X, e.Y, p.X, p.Y) < 320);
        if (list.Count == 0) return false;
        var e0 = world.Rng.Pick(list);
        e0.TauntT = d.Dur * M;
        world.Emit("fx", new GameEvent { Kind = "poof", X = e0.X, Y = e0.Y - e0.H, Color = "#c9b6ff" });
        return true;
      }
    }
    return false;
  }

  // Статусы героя (world.js: updateHero, heroStatus, damageHero; env.js; stations.js) — в порядке, в котором JS обычно
  // добавляет ключи в h.status за один кадр. Объект JS помнит порядок появления ключей, а StatusBag — набор полей,
  // поэтому порядок восстанавливается наблюдением: раз в кадр (в начале Update питомца) новые ненулевые статусы
  // дописываются в конец pet.StatusKeys; новый объект статусов (h.status = {}) начинает список заново.
  // Расхождение с JS возможно, только если два новых статуса появились в одном кадре в другом порядке.
  static readonly string[] HERO_STATUS = { "slow", "burn", "poison", "curse", "shock", "shockImm" };
  public static void TrackStatus(Pet pet, Hero p) {
    if (pet.StatusRef != p.Status) { pet.StatusRef = p.Status; pet.StatusKeys.Clear(); }
    foreach (var k in HERO_STATUS) if (!pet.StatusKeys.Contains(k) && StatusVal(p.Status, k) != 0) pet.StatusKeys.Add(k);
  }
  static double StatusVal(StatusBag s, string k) {
    switch (k) {
      case "slow": return s.Slow;
      case "burn": return s.Burn;
      case "poison": return s.Poison;
      case "curse": return s.Curse;
      case "shock": return s.Shock;
      case "shockImm": return s.ShockImm;
    }
    return 0;
  }
  static void SetStatus(StatusBag s, string k, double v) {
    switch (k) {
      case "slow": s.Slow = v; break;
      case "burn": s.Burn = v; break;
      case "poison": s.Poison = v; break;
      case "curse": s.Curse = v; break;
      case "shock": s.Shock = v; break;
      case "shockImm": s.ShockImm = v; break;
    }
  }

  static void Heal(World world, Hero h, double frac) {
    double v = U.Round(h.MaxHp * frac);
    h.Hp = Math.Min(h.MaxHp, h.Hp + v);
    world.Emit("dmg", new GameEvent { X = h.X, Y = h.Y - h.H, VText = "+" + U.Str(v), Color = "#6dff8b" });
    world.Emit("fx", new GameEvent { Kind = "heal", X = h.X, Y = h.Y - 20 });
  }
}

}
