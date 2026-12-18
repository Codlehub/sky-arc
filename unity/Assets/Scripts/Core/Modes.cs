// Режимы кристалла (случайный разлом, Бездна), аффиксы врагов, погода и благословения Бездны (порт src/core/modes.js).
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class RiftInfo {
  public string Mode, BaseId, Weather, Tide;
  public long Seed;
  public LevelDef Level;
  public double Tier, AffixRate;
  public bool RandomEl;
  public List<string> StashRooms;
}
public sealed partial class AbyssBlock { public LevelDef Level; public List<string> Bosses; public string Weather; }

public static partial class Modes {
  // ---------- случайный разлом ----------
  // Только открытые уровни не сильнее героя; текущий этаж выпадает чаще. seed воспроизводит заход.
  public static List<string> RiftCandidates(GameData D, ProfileData pr) {
    double hl = ProfileService.HeroLevel(pr);
    var open = ProfileService.UnlockedLevels(pr);
    var fit = open.FindAll((l) => D.Levels[l].Lvl <= hl + 6);
    return fit.Count > 0 ? fit : new List<string> { open[0] };
  }
  public static RiftInfo MakeRift(GameData D, ProfileData pr, long seed) {
    var rng = new Rng(seed);
    var list = RiftCandidates(D, pr);
    double top = double.NegativeInfinity;
    foreach (var l in list) top = Math.Max(top, D.Levels[l].Floor);
    var weighted = new List<string>();
    foreach (var l in list) for (int i = 0; i < (D.Levels[l].Floor == top ? 3 : 1); i++) weighted.Add(l);
    var bas = D.Levels[rng.Pick(weighted)];
    // комнаты — из всех уровней на этой карте, кроме арены босса
    var pool = new List<string>();
    foreach (var l in D.Levels.ValuesList()) if (l.Map == bas.Map) foreach (var r in l.Rooms) if (!pool.Contains(r)) pool.Add(r);
    pool = pool.FindAll((r) => r != bas.Boss.Room);
    var rooms = new List<string>();
    var left = new List<string>(pool);
    int n = Math.Min(left.Count, rng.Int(2, 4));
    for (int i = 0; i < n; i++) { int at = rng.Int(0, left.Count - 1); rooms.Add(left[at]); left.RemoveAt(at); }
    var level = bas.Clone();
    level.Rooms = rooms;
    level.Waves = rng.Int(2, 3);
    var wk = D.Sys.Weather.Keys; var els = D.Elements.Keys;
    var info = new RiftInfo { Mode = "rift", Seed = seed, Level = level, BaseId = bas.Id, Tier = ProfileService.TierOpen(pr, bas.Id) };
    info.Weather = rng.Pick(wk);
    info.Tide = rng.Pick(els);
    info.RandomEl = true; info.AffixRate = 0.3;
    info.StashRooms = left.GetRange(0, Math.Min(2, left.Count));
    return info;
  }

  // ---------- Бездна ----------
  public static AbyssBlock MakeAbyssBlock(GameData D, ProfileData pr, long seed) {
    var rng = new Rng(seed);
    var open = ProfileService.UnlockedLevels(pr);
    var bas = D.Levels[rng.Pick(open)];
    var same = open.ConvertAll((l) => D.Levels[l]).FindAll((l) => l.Floor == bas.Floor);
    var enemies = new List<string>();
    foreach (var l in same) foreach (var e in l.Enemies) if (!enemies.Contains(e)) enemies.Add(e);
    var level = bas.Clone();
    level.Id = "abyss"; level.Name = T("Бездна кристалла"); level.Enemies = enemies;
    level.Elite = rng.Pick(enemies);
    level.Lvl = same[0].Lvl;
    var bosses = same.ConvertAll((l) => l.Boss.Id);
    return new AbyssBlock { Level = level, Bosses = bosses, Weather = rng.Pick(D.Sys.Weather.Keys) };
  }
  // Три разных благословения: достигшие предела или выбранные 3 раза не предлагаются.
  public static List<BlessingDef> BlessingOptions(GameData D, World w) {
    var A = D.Sys.Abyss;
    var pool = D.Sys.Blessings.FindAll((b) => U.Or(w.BlessCount[b.Id], 0) < A.MaxSame && U.Or(w.Bless[b.K], 0) < b.Cap);
    var o = new List<BlessingDef>();
    var left = new List<BlessingDef>(pool);
    for (int i = 0; i < 3 && left.Count > 0; i++) { int at = w.Rng.Int(0, left.Count - 1); o.Add(left[at]); left.RemoveAt(at); }
    return o;
  }
  public static void ApplyBlessing(World w, BlessingDef b) {
    w.BlessCount[b.Id] = U.Or(w.BlessCount[b.Id], 0) + 1;
    if (b.K == "heal") { foreach (var h in w.Heroes) if (!h.Down) h.Hp = Math.Min(h.MaxHp, h.Hp + U.Round(h.MaxHp * b.V)); return; }
    w.Bless[b.K] = Math.Min(b.Cap, U.Or(w.Bless[b.K], 0) + b.V);
    w.ApplyBless();
  }

  // ---------- аффиксы ----------
  public static string RollAffix(World w) { return w.Rng.Pick(w.D.Sys.Affixes.Keys); }
  public static void ApplyAffix(World w, Enemy e, string id) {
    e.Affix = id;
    switch (id) {
      case "fire": e.DmgMul *= 1.2; break;
      case "armor": e.Front = U.Truthy(e.Front) ? Math.Min(e.Front, 0.4) : 0.4; break;
      case "fast": e.Speed *= 1.35; break;
      case "shield": e.ShieldHp = e.ShieldMax = U.Round(e.MaxHp * 0.4); break;
      case "summon": e.SummonCd = 5; e.Summons = 0; break;
    }
  }
  public static void UpdateAffix(World w, Enemy e, double dt) {
    if (e.Dead || U.Truthy(e.SpawnT)) return;
    if (e.Affix == "vamp" && e.Hp < e.MaxHp) e.Hp = Math.Min(e.MaxHp, e.Hp + e.MaxHp * 0.015 * dt);
    if (e.Affix == "summon" && e.Summons < 2 && (e.SummonCd -= dt) <= 0) {
      e.SummonCd = 8;
      var room = e.Room; var reg = room != null ? room.Reg : null; var nav = w.Nav;
      Func<double, double, bool> filter = null;
      if (reg != null) filter = (x, y) => reg.DoorDist[nav.Cy(y) * nav.W + nav.Cx(x)] >= 3;
      var pt = nav.RandomSpawn(w.Rng, e.X, e.Y, 70, e.R + 2, w.Player, 60, filter);
      if (pt != null) {
        var m = AI.MakeEnemy(w, e.Type, pt[0], pt[1], new EnemyOpts { Summoned = true, HpMul = 0.5 });
        m.Room = room; w.Enemies.Add(m); e.Summons++;
        w.Emit("fx", new GameEvent { Kind = "portal", X = pt[0], Y = pt[1] });
      }
    }
  }
  public static void OnDeath(World w, Enemy e) {
    if (e.Affix == "blast") {
      w.AddHazard(new Hazard { Owner = "enemy", Color = "red", Shape = Shape.Circle(e.X, e.Y, 58), T = 0.9, Active = 0.2, Dmg = e.Def.Dmg * e.DmgMul * 1.2 });
    } else if (e.Affix == "fire") {
      w.AddHazard(new Hazard { Owner = "enemy", Color = "red", Shape = Shape.Circle(e.X, e.Y, 38), T = 0.8, Active = 2, Persist = true, Tick = 0.6, TickT = 0, Dmg = e.Def.Dmg * e.DmgMul * 0.35 });
    }
  }

  // ---------- погода ----------
  static readonly WeatherDef NoWeather = new WeatherDef();
  // w.Wx — действующие множители погоды: скорость героев и врагов, ветер (px/с² для снарядов), обзор, ульта, урон врагов.
  // tide == null — в JS undefined: прилив остаётся прежним (w.tide || null).
  public static void SetWeather(World w, string id, string tide = null) {
    w.Weather = id;
    var S = w.D.Sys.Weather[id] ?? NoWeather;
    var b = new OMap<double>();
    if (!string.IsNullOrEmpty(S.El)) b[S.El] = 1.15;
    if (!string.IsNullOrEmpty(tide)) b[tide] = U.Or(b[tide], 1) * 1.1;
    w.ElBonus = b; w.Tide = tide == null ? (string.IsNullOrEmpty(w.Tide) ? null : w.Tide) : tide;
    foreach (var h in w.Heroes) h.ElBonus = b;
    w.StaminaK = U.Or(S.Stamina, 1);
    // ветер дует в одну из сторон (чаще поперёк экрана); по нему герой бежит быстрее, против — медленнее
    double wa = U.Truthy(S.Wind) ? (w.Rng.Chance(0.7) ? (w.Rng.Chance(0.5) ? 0 : Math.PI) : (w.Rng.Chance(0.5) ? Math.PI / 2 : -Math.PI / 2)) : 0;
    w.Wx = new WxState {
      Speed = U.Or(S.Speed, 1), EnemySpeed = U.Or(S.EnemySpeed, 1), Vision = U.Or(S.Vision, 0), Ult = U.Or(S.Ult, 1), EnemyDmg = U.Or(S.EnemyDmg, 1),
      Wind = U.Or(S.Wind, 0), WindA = wa, WindX = U.Cos(wa) * U.Or(S.Wind, 0), WindY = U.Sin(wa) * U.Or(S.Wind, 0),
    };
    w.WeatherT = 0;
  }
  // Погода сюжетного уровня: из набора этажа; через 60–90 с сменяется другой.
  public static void StartWeather(World w, double floor) {
    var pool = w.D.Sys.WeatherByFloor[U.Str(floor)] ?? new List<string> { "clear" };
    SetWeather(w, w.Rng.Pick(pool));
    w.WeatherPool = pool;
    w.WeatherLeft = NextChange(w);
  }
  static double NextChange(World w) { var R = w.D.Sys.WeatherChange; return R[0] + w.Rng.Next() * (R[1] - R[0]); }
  public static void UpdateWeather(World w, double dt) {
    if (string.IsNullOrEmpty(w.Weather) || w.Kind != "dungeon") return;
    // смена погоды по ходу уровня
    if (w.WeatherPool != null && w.WeatherPool.Count > 1 && (w.WeatherLeft -= dt) <= 0) {
      var next = w.Rng.Pick(w.WeatherPool.FindAll((x) => x != w.Weather));
      SetWeather(w, next);
      w.WeatherLeft = NextChange(w);
      var S = w.D.Sys.Weather[next];
      w.Emit("weather", new GameEvent { Id = next });
      w.Emit("msg", new GameEvent { Text = S.Icon + " " + S.Name + ": " + S.Desc });
    }
    if (!w.InCombat()) return;
    w.WeatherT -= dt;
    if (w.WeatherT > 0) return;
    double lvlK = 1 + 0.13 * ((w.Level != null ? w.Level.Lvl : 1) - 1);
    if (w.Weather == "rain" || w.Weather == "storm") {
      w.WeatherT = 1;
      foreach (var e in w.Enemies) if (!e.Dead) e.Status.Wet = 3;
      // гроза: молния в случайное место рядом с героем — бьёт и героев, и врагов
      if (w.Weather == "storm" && w.Rng.Chance(0.3)) {
        var h = w.Rng.Pick(w.AliveHeroes()); if (h == null) return;
        double px = h.X + (w.Rng.Next() - 0.5) * 220, py = h.Y + (w.Rng.Next() - 0.5) * 220;
        var pt = w.Nav.SafeDrop(px, py, 4);
        if (pt != null) w.AddHazard(new Hazard { Owner = "env", Color = "red", Shape = Shape.Circle(pt[0], pt[1], 40), T = 0.8, Active = 0.2, Dmg = 14 * lvlK, Fx = new GameEvent { Kind = "quake", R = 40, Color = "#fff59a" },
          OnFire = (z) => {
            double x = z.Shape.X, y = z.Shape.Y;
            w.Emit("fx", new GameEvent { Kind = "bolt", X1 = x + 10, Y1 = y - 260, X2 = x, Y2 = y }); w.Emit("sfx", new GameEvent { Name = "thunder" }); w.Emit("shake", new GameEvent { Power = 2 });
            foreach (var e in w.EnemiesIn(x, y, 40)) w.HitEnemy(e, 0.8, new HitOpts { El = "lightning", NoUlt = true, IgnoreFront = true }, w.Player);
          } });
      }
    } else if (w.Weather == "stars") {
      w.WeatherT = 4.5 + w.Rng.Next() * 2.5;
      var h = w.Rng.Pick(w.AliveHeroes());
      if (h == null) return;
      double px = h.X + (w.Rng.Next() - 0.5) * 120, py = h.Y + (w.Rng.Next() - 0.5) * 120;
      var pt = w.Nav.SafeDrop(px, py, 4);
      if (pt != null) w.AddHazard(new Hazard { Owner = "env", Color = "purple", Shape = Shape.Circle(pt[0], pt[1], 46), T = 1.3, Active = 0.2, Dmg = 18 * lvlK, Fx = new GameEvent { Kind = "starfall" } });
    } else w.WeatherT = 2;
  }
}

}
