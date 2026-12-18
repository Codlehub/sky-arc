// Поведение обычных и элитных врагов (порт src/core/ai.js). Боссы — в Bosses.cs.
// Каждый тип: подход по полю потока (никогда не упирается в стену), замах, приём из своего набора, окно уязвимости.
// Зоны урона создаются как обычно (по ним уворачиваются союзники), но не рисуются до удара.
// Единственный сигнал атаки — замах на теле врага (Cue): говорит, КОГДА ударит, но не куда и не чем.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class EnemyOpts { public bool Elite, Summoned, NoSpawnAnim; public double HpMul, Scale; public string Name; }
// Homing — скорость доворота вражеского снаряда (рад/с) первые HomeT секунд.
public sealed partial class FanOpts { public double R, Life, Accel, Spin, Slow, Homing, HomeT; public string Color, ProjKind; public bool Ghost; }

// Приём врага — запись библиотеки MOVES. Reach — с какой дистанции приём начинается; Wk — множитель замаха;
// After — через сколько секунд после конца подготовки срабатывает первая зона (0 — в JS поля нет);
// Start — при начале замаха (зоны, срабатывающие в конце; null — нет); Release — в конце замаха,
// возвращает время восстановления (0 — в JS функция ничего не вернула).
public sealed partial class EnemyMove {
  public string Id;
  public Func<Enemy, EnemyAtkDef, double> Reach;
  public double Wk, After;
  public Action<World, Enemy, double, Body> Start;
  public Func<World, Enemy, double, Body, double> Release;
}

public static partial class AI {
  static readonly PaceDef NoPace = new PaceDef();
  static PaceDef Pace(World w) { return w.D.Sys.Pace ?? NoPace; }

  // ---------------- замах ----------------
  // e.WindT — сколько секунд осталось до удара, e.WindD — вся длина замаха. Вид один для всех приёмов: корпус сжимается,
  // за WIND_MIN до удара — светлая вспышка по контуру и тихий звук (рисует анимация; гостям кооператива уходит в снимке).
  // Короче WIND_MIN подготовка удара не бывает; у приёмов стражей замах тянется не дольше WIND_MAX (начинается позже).
  public const double WIND_MIN = 0.35, WIND_MAX = 0.9;
  public static void Cue(World w, Enemy e, double t) {
    if (e.Dead) return;
    e.WindT = e.WindD = Math.Max(0.05, t); e.WindFx = false;
  }
  // Удар отменён (враг погиб на замахе): зона исчезает, не сработав.
  static void DropZone(Hazard z) { if (z != null && z.T > 0) { z.T = 0; z.Active = 0; z.Dmg = 0; z.Fx = null; } }

  // Наборы приёмов по типу поведения (если у вида в enemies.json нет своего списка moves).
  public static readonly OMap<List<string>> DEFAULT_MOVES = BuildDefaultMoves();
  static OMap<List<string>> BuildDefaultMoves() {
    var m = new OMap<List<string>>();
    m["caster"] = new List<string> { "fan", "ring", "homing" };
    m["shooter"] = new List<string> { "aimed", "burst3", "snipe" };
    m["dasher"] = new List<string> { "dash", "dash2", "leap" };
    m["ambusher"] = new List<string> { "dash", "blink", "trap" };
    m["guard"] = new List<string> { "thrust", "bash", "slam" };
    m["tank"] = new List<string> { "sweep", "slam", "rock" };
    return m;
  }

  public static Enemy MakeEnemy(World world, string typeId, double x, double y, EnemyOpts opts = null) {
    opts = opts ?? new EnemyOpts();
    var D = world.D; var def = D.Enemies[typeId]; var sc = D.EnemyScaling; var DF = D.Sys.Difficulty;
    double L = world.Level != null ? world.Level.Lvl : 1;
    bool elite = opts.Elite;
    // пати из N героев: HP обычных врагов × (1 + 0.4·(N−1)); урон не растёт
    int party = world.Heroes != null ? world.Heroes.Count : 1;
    double hpMul = (1 + sc.HpPerLevel * (L - 1)) * (elite ? sc.EliteHp : 1) * U.Or(opts.HpMul, 1) * (1 + 0.4 * (party - 1)) * world.Mod.Hp * (DF != null ? U.Or(DF.Hp, 1) : 1);
    double dmgMul = (1 + sc.DmgPerLevel * (L - 1)) * (elite ? sc.EliteDmg : 1) * world.Mod.Dmg * (DF != null ? U.Or(DF.Dmg, 1) : 1);
    double scale = (elite ? sc.EliteScale : 1) * U.Or(opts.Scale, 1);
    var e = new Enemy {
      Kind = "enemy", Type = typeId, Def = def, Name = !string.IsNullOrEmpty(opts.Name) ? opts.Name : ((elite ? T("Страж: ") : "") + def.Name), Sprite = def.Sprite, Tint = !string.IsNullOrEmpty(def.Tint) ? def.Tint : null,
      X = x, Y = y, R = U.Round(def.R * scale), H = U.Round(def.H * scale), Elite = elite, ReachOnly = true,
      Hp = U.Round(def.Hp * hpMul), MaxHp = U.Round(def.Hp * hpMul), DmgMul = dmgMul, El = def.El,
      Speed = def.Speed * 1.3 * U.Or(Pace(world).Enemy, 1), Face = Math.PI / 2, Dir = "down", WalkT = U.Random() * 3,
      State = "idle", StateT = 0, AtkCd = 0.8 + U.Random() * 1.0, ContactCd = 0,
      VulnTime = 0, ShieldTime = 0, Invuln = 0, Front = U.Or(def.Front, 0), HurtT = 0,
      SpawnT = opts.NoSpawnAnim ? 0 : 0.9, Summoned = opts.Summoned, Alpha = 1,
      Xp = def.Xp * (1 + sc.XpPerLevel * (L - 1)) * (elite ? 3 : 1),
      JumpT = 0, JumpDur = 0,
    };
    foreach (var c in def.Coins) e.Coins.Add(U.Round(c * (1 + sc.CoinsPerLevel * (L - 1)) * (elite ? 2.5 : 1)));
    // пустой список moves в данных — «истина» (как в JS): набор по типу поведения не подставляется
    e.Moves = (def.Moves ?? DEFAULT_MOVES[def.Ai] ?? new List<string> { "dash" }).FindAll((m) => MOVES.Has(m));
    if (e.Moves.Count == 0) e.Moves = new List<string> { "dash" };
    return e;
  }

  public static string DirFromAngle(double a) {
    double c = U.Cos(a), s = U.Sin(a);
    return Math.Abs(c) > Math.Abs(s) * 1.05 ? (c > 0 ? "right" : "left") : (s > 0 ? "down" : "up");
  }

  static Body Target(World world, Enemy e) { return world.TargetFor(e); }
  // tg.vx || 0, tg.vy || 0: скорость есть только у героя (у питомца и приманки поля нет)
  static double Vx(Body tg) { var h = tg as Hero; return h != null ? U.Or(h.Vx, 0) : 0; }
  static double Vy(Body tg) { var h = tg as Hero; return h != null ? U.Or(h.Vy, 0) : 0; }

  // Шаг к цели: напрямую при видимости и близости, иначе по полю потока.
  public static void Approach(World world, Enemy e, double tx, double ty, double speed, double dt, bool away = false) {
    double d = U.Dist(e.X, e.Y, tx, ty);
    double dx, dy;
    if (away) {
      double a = U.AngTo(tx, ty, e.X, e.Y); dx = U.Cos(a); dy = U.Sin(a);
    } else if (d < 90 && world.Nav.Los(e.X, e.Y, tx, ty)) {
      dx = (tx - e.X) / d; dy = (ty - e.Y) / d;
    } else {
      double fx, fy;
      if ((e.R >= 14 ? world.FlowBig : world.FlowSmall).Dir(e.X, e.Y, out fx, out fy)) { dx = fx; dy = fy; }
      else { dx = (tx - e.X) / U.Or(d, 1); dy = (ty - e.Y) / U.Or(d, 1); }
    }
    // лёгкое расталкивание соседей, чтобы не слипались
    var list = world.Enemies;
    for (int i = 0; i < list.Count; i++) {
      var o = list[i];
      if (o == e || o.Dead) continue;
      double od = U.Dist(e.X, e.Y, o.X, o.Y), min = e.R + o.R + 8;
      if (od < min) {
        double k = 1.6 * (1 - od / min) + 0.4;
        if (od > 0.01) { dx += (e.X - o.X) / od * k; dy += (e.Y - o.Y) / od * k; }
        else { dx += U.Cos(e.WalkT * 7) * k; dy += U.Sin(e.WalkT * 7) * k; }
      }
    }
    double l = U.Or(U.Hypot(dx, dy), 1);
    world.Nav.Move(e, dx / l * speed * dt, dy / l * speed * dt);
    e.WalkT += dt * Math.Sqrt(Math.Max(20, speed) / 60);
    e.Moving = true;
  }
  // Обход цели по кругу на дистанции want: враг не стоит столбом — кружит, меняет направление, держит дистанцию.
  static void Orbit(World world, Enemy e, Body tg, double d, double want, double speed, double dt) {
    e.OrbT = U.Or(e.OrbT, 0) - dt;
    if (e.OrbT <= 0 || !U.Truthy(e.OrbDir)) { e.OrbT = 1.1 + U.Random() * 1.8; e.OrbDir = U.Random() < 0.5 ? -1 : 1; }
    double a = U.AngTo(tg.X, tg.Y, e.X, e.Y), ta = a + e.OrbDir * Math.PI / 2;
    double err = U.Clamp((d - want) / Math.Max(30, want), -1, 1);   // > 0 — далеко, < 0 — близко
    double dx = U.Cos(ta) - U.Cos(a) * err * 1.4, dy = U.Sin(ta) - U.Sin(a) * err * 1.4;
    double l = U.Or(U.Hypot(dx, dy), 1);
    if (!world.Nav.Move(e, dx / l * speed * dt, dy / l * speed * dt)) { e.OrbDir = -e.OrbDir; e.OrbT = 0.8; }
    e.WalkT += dt * Math.Sqrt(Math.Max(20, speed) / 60);
    e.Moving = true;
  }

  public static void FireFan(World world, Enemy e, double a, double n, double spread, double speed, double dmg, FanOpts opts = null) {
    opts = opts ?? new FanOpts();
    for (int i = 0; i < n; i++) {
      double t = n == 1 ? 0 : i / (n - 1) - 0.5;
      double aa = a + U.Deg(spread) * t;
      var pr = new Projectile {
        Owner = "enemy", X = e.X + U.Cos(aa) * (e.R + 4), Y = e.Y - 14 + U.Sin(aa) * (e.R + 4), Vx = U.Cos(aa) * speed, Vy = U.Sin(aa) * speed,
        R = U.Or(opts.R, 6), Life = U.Or(opts.Life, 2.6), Dmg = dmg, Color = !string.IsNullOrEmpty(opts.Color) ? opts.Color : ElColor(world, e.El), ProjKind = !string.IsNullOrEmpty(opts.ProjKind) ? opts.ProjKind : "orb", Ghost = opts.Ghost,
        Accel = U.Or(opts.Accel, 0), Spin = U.Or(opts.Spin, 0), Slow = U.Or(opts.Slow, 0), HomeT = U.Or(opts.HomeT, 0), El = e.El, Homing = U.Or(opts.Homing, 0),
      };
      world.Projectiles.Add(pr);
    }
  }
  static string ElColor(World world, string el) { var d = world.D.Elements[el]; return d != null ? d.Color : "#ff5c5c"; }

  // ---------------- библиотека приёмов ----------------
  // Урон: atk.dmg вида × множитель приёма.
  static double DmgOf(Enemy e, double k = 1) { return e.Def.Atk.Dmg * e.DmgMul * U.Or(k, 1); }
  static double ProjSp(World w, Enemy e, double k = 1) { return U.Or(e.Def.Atk.Speed, 125) * U.Or(Pace(w).EnemyProj, 1) * U.Or(k, 1); }
  static Hazard Zone(World w, Enemy e, Shape shape, double t, double k, GameEvent fx = null) {
    return w.AddHazard(new Hazard { Owner = "enemy", Color = "red", Shape = shape, T = t, Active = 0.15, Dmg = DmgOf(e, k), El = e.El, Fx = fx });
  }
  // Невидимая подсказка для ИИ союзников: куда сейчас ударят (урона не наносит).
  static void Hint(World w, Shape shape, double t) { w.AddHazard(new Hazard { Owner = "enemy", TelegraphOnly = true, Shape = shape, T = t, Active = 0 }); }
  // «!e.status.stun»: после оглушения счётчик остаётся чуть меньше нуля — это «истина», отложенная часть приёма не срабатывает (как в JS).
  static void Later(World w, Enemy e, double t, Action fn) { w.After(t, () => { if (!e.Dead && !U.Truthy(e.Status.Stun)) fn(); }); }
  // Точка рядом с героем на полу текущей комнаты (не в стене и не за закрытой дверью).
  static double[] FloorNear(World w, double x, double y, double r = 0) {
    var nav = w.Nav;
    return nav.NearestFree(x, y, U.Or(r, 8), 30, (px, py) => nav.IsReach(px, py) && !nav.ExtraBlocked(px, py, 0));
  }
  // extra из JS: { dashTrail: true, trailT: 0 } или { dashKnock }
  static void StartDash(World w, Enemy e, double a, double len, double speed, double k, bool dashTrail = false, double dashKnock = 0) {
    e.AtkA = a; e.Face = a; e.DashLen = len; e.DashSpeed = speed * U.Or(Pace(w).Dash, 1); e.DashK = U.Or(k, 1); e.DashHit = false;
    e.State = "dash"; e.StateT = len / e.DashSpeed;
    e.DashTrail = dashTrail; e.DashKnock = dashKnock;
    if (dashTrail) e.TrailT = 0;
    w.Emit("sfx", new GameEvent { Name = "dash" });
  }
  static double DashLenTo(Enemy e, Body tg, double extra = 0) { return Math.Min(U.Or(e.Def.Atk.Range, 160) + 40, U.Dist(e.X, e.Y, tg.X, tg.Y) + U.Or(extra, 50)); }

  public static readonly OMap<EnemyMove> MOVES = BuildMoves();
  static OMap<EnemyMove> BuildMoves() {
    var M = new OMap<EnemyMove>();
    Action<EnemyMove> add = (m) => { M[m.Id] = m; };
    // ---- снаряды ----
    add(new EnemyMove { Id = "fan", Reach = (e, A) => U.Or(A.Range, 160), Wk = 1,
      Start = (w, e, a, tg) => { var A = e.Def.Atk; Hint(w, Shape.Cone(e.X, e.Y, U.Or(A.Range, 160) * 0.8, a, U.Deg(U.Or(A.Spread, 60) + 10)), e.StateT); },
      Release = (w, e, a, tg) => { var A = e.Def.Atk; FireFan(w, e, a, U.Or(A.N, 5), U.Or(A.Spread, 60), ProjSp(w, e), DmgOf(e), new FanOpts { ProjKind = "petal" }); return 1.1; } });
    add(new EnemyMove { Id = "aimed", Reach = (e, A) => U.Or(A.Range, 170), Wk = 1,
      Release = (w, e, a, tg) => { var A = e.Def.Atk; FireFan(w, e, U.AngTo(e.X, e.Y, tg.X, tg.Y), U.Or(A.N, 3), U.Or(A.Spread, 28), ProjSp(w, e), DmgOf(e)); e.VulnTime = 0.9; return 0.9; } });
    add(new EnemyMove { Id = "ring", Reach = (e, A) => Math.Min(U.Or(A.Range, 160), 150), Wk = 1.1,
      Release = (w, e, a, tg) => { double off = w.Rng.Next() * U.TAU; for (int i = 0; i < 10; i++) FireFan(w, e, off + i / 10.0 * U.TAU, 1, 0, ProjSp(w, e, 0.8), DmgOf(e, 0.8), new FanOpts { R = 6, Life = 2.4 }); return 1.1; } });
    add(new EnemyMove { Id = "spiral", Reach = (e, A) => U.Or(A.Range, 160), Wk = 0.9,
      Release = (w, e, a, tg) => {
        for (int v0 = 0; v0 < 3; v0++) { int v = v0; Later(w, e, v * 0.16, () => { for (int i = 0; i < 4; i++) FireFan(w, e, a + v * 0.42 + i / 4.0 * U.TAU, 1, 0, ProjSp(w, e, 0.9), DmgOf(e, 0.7), new FanOpts { ProjKind = "petal", R = 6 }); }); }
        return 1.3;
      } });
    add(new EnemyMove { Id = "homing", Reach = (e, A) => U.Or(A.Range, 160) + 20, Wk = 1.1,
      Release = (w, e, a, tg) => { foreach (double s in new[] { -0.5, 0.5 }) FireFan(w, e, a + s, 1, 0, ProjSp(w, e, 0.65), DmgOf(e, 1.1), new FanOpts { R = 7, Life = 3.4, Homing = 2.2, HomeT = 2.2, ProjKind = "wisp" }); return 1.2; } });
    add(new EnemyMove { Id = "burst3", Reach = (e, A) => U.Or(A.Range, 170), Wk = 0.8,
      Release = (w, e, a, tg0) => {
        for (int i = 0; i < 3; i++) Later(w, e, i * 0.16, () => { var tg = Target(w, e); FireFan(w, e, U.AngTo(e.X, e.Y, tg.X, tg.Y), 1, 0, ProjSp(w, e, 1.15), DmgOf(e, 0.75)); });
        e.VulnTime = 1.0; return 1.1;
      } });
    add(new EnemyMove { Id = "snipe", Reach = (e, A) => U.Or(A.Range, 170) + 40, Wk = 1.35,
      Release = (w, e, a, tg) => { double lead = 0.25; FireFan(w, e, U.AngTo(e.X, e.Y, tg.X + Vx(tg) * lead, tg.Y + Vy(tg) * lead), 1, 0, ProjSp(w, e, 2), DmgOf(e, 1.5), new FanOpts { R = 8, ProjKind = "arrow2" }); e.VulnTime = 1.1; return 1.0; } });
    add(new EnemyMove { Id = "rock", Reach = (e, A) => 210, Wk = 1.1,
      Release = (w, e, a, tg) => { FireFan(w, e, U.AngTo(e.X, e.Y, tg.X, tg.Y), 1, 0, 150 * U.Or(Pace(w).EnemyProj, 1), DmgOf(e, 1.3), new FanOpts { R = 11, ProjKind = "rock", Color = "#9a7b5a", Life = 2 }); return 1.1; } });
    // ---- удары по земле (места удара не подсвечиваются) ----
    // After — через сколько секунд после конца подготовки срабатывает первая зона: замах тянется до неё (см. StartAttack)
    add(new EnemyMove { Id = "mortar", Reach = (e, A) => 220, Wk = 1, After = 0.75,
      Release = (w, e, a, tg) => {
        int n = e.Elite ? 3 : 2;
        for (int i = 0; i < n; i++) {
          double px = tg.X + Vx(tg) * 0.5 + (w.Rng.Next() - 0.5) * 70;
          double py = tg.Y + Vy(tg) * 0.5 + (w.Rng.Next() - 0.5) * 60;
          var pt = FloorNear(w, px, py);
          if (pt == null) continue;
          double fly = 0.75 + i * 0.12;
          w.Emit("fx", new GameEvent { Kind = "lob", X1 = e.X, Y1 = e.Y - e.H * 0.6, X2 = pt[0], Y2 = pt[1], T = fly, Color = ElColor(w, e.El) });
          Zone(w, e, Shape.Circle(pt[0], pt[1], 40), fly, 1.1, new GameEvent { Kind = "quake", R = 40, Color = ElColor(w, e.El) });
        }
        return 1.1;
      } });
    add(new EnemyMove { Id = "spikes", Reach = (e, A) => 190, Wk = 0.9, After = 0.5,
      Release = (w, e, a, tg) => {
        for (int i = 0; i < 3; i++) {
          double[] pt;
          if (i == 0) pt = new[] { tg.X, tg.Y };
          else {
            double px = tg.X + (w.Rng.Next() - 0.5) * 110;
            double py = tg.Y + (w.Rng.Next() - 0.5) * 90;
            pt = FloorNear(w, px, py);
          }
          if (pt != null) Zone(w, e, Shape.Circle(pt[0], pt[1], 26), 0.5 + i * 0.18, 0.9, new GameEvent { Kind = "quake", R = 26, Color = ElColor(w, e.El) });
        }
        return 1.0;
      } });
    add(new EnemyMove { Id = "trap", Reach = (e, A) => 190, Wk = 0.8,
      Release = (w, e, a, tg) => {
        var pt = FloorNear(w, tg.X, tg.Y);
        if (pt != null) w.AddHazard(new Hazard { Owner = "enemy", Shape = Shape.Circle(pt[0], pt[1], 26), T = 0.35, Active = 5, Persist = true, Tick = 0.3, TickT = 0, Slow = U.Or(e.Def.Atk.Trap, 1.4), Dmg = 0, Color = "purple" });
        return 0.8;
      } });
    add(new EnemyMove { Id = "cloud", Reach = (e, A) => 190, Wk = 1,
      Release = (w, e, a, tg) => {
        var pt = FloorNear(w, tg.X, tg.Y);
        if (pt != null) w.AddHazard(new Hazard { Owner = "enemy", Shape = Shape.Circle(pt[0], pt[1], 44), T = 0.45, Active = 4, Persist = true, Tick = 0.5, TickT = 0, Dmg = DmgOf(e, 0.28), Color = "green" });
        return 1.0;
      } });
    // ---- ближний бой ----
    add(new EnemyMove { Id = "thrust", Reach = (e, A) => U.Or(A.Range, 72), Wk = 1,
      Start = (w, e, a, tg) => { var A = e.Def.Atk; double len = U.Or(A.Len, 80); e.WindZone = Zone(w, e, Shape.Line(e.X, e.Y, a, len, U.Or(A.W, 26)), e.StateT, 1, new GameEvent { Kind = "thrust", A = a, Len = len }); },
      Release = (w, e, a, tg) => 1.0 });
    add(new EnemyMove { Id = "sweep", Reach = (e, A) => U.Or(A.Range, 64), Wk = 1,
      Start = (w, e, a, tg) => { var A = e.Def.Atk; double r = U.Or(A.Range, 64) + 10; e.WindZone = Zone(w, e, Shape.Cone(e.X, e.Y, r, a, U.Deg(U.Or(A.Arc, 150))), e.StateT, 1, new GameEvent { Kind = "slashBig", A = a, R = r }); },
      Release = (w, e, a, tg) => 1.0 });
    add(new EnemyMove { Id = "slam", Reach = (e, A) => 80, Wk = 1.1,
      Start = (w, e, a, tg) => { e.WindZone = Zone(w, e, Shape.Circle(e.X, e.Y, 78), e.StateT, 1.1, new GameEvent { Kind = "quake", R = 78, Color = ElColor(w, e.El) }); },
      Release = (w, e, a, tg) => { w.Emit("shake", new GameEvent { Power = 2 }); return 1.1; } });
    // ---- рывки и прыжки ----
    add(new EnemyMove { Id = "dash", Reach = (e, A) => U.Or(A.Range, 160), Wk = 1,
      Start = (w, e, a, tg) => { e.DashLen = DashLenTo(e, tg); Hint(w, Shape.Line(e.X, e.Y, a, e.DashLen, e.R * 2 + 8), e.StateT); },
      Release = (w, e, a, tg) => { StartDash(w, e, a, e.DashLen, U.Or(e.Def.Atk.DashSpeed, 320), 1); return 0; } });
    add(new EnemyMove { Id = "dash2", Reach = (e, A) => U.Or(A.Range, 160), Wk = 0.9,
      Start = (w, e, a, tg) => { e.DashLen = DashLenTo(e, tg); Hint(w, Shape.Line(e.X, e.Y, a, e.DashLen, e.R * 2 + 8), e.StateT); },
      Release = (w, e, a, tg) => { e.Chain = 1; StartDash(w, e, a, e.DashLen, U.Or(e.Def.Atk.DashSpeed, 320), 0.85); return 0; } });
    add(new EnemyMove { Id = "firedash", Reach = (e, A) => U.Or(A.Range, 170), Wk = 1,
      Start = (w, e, a, tg) => { e.DashLen = DashLenTo(e, tg, 70); Hint(w, Shape.Line(e.X, e.Y, a, e.DashLen, e.R * 2 + 8), e.StateT); },
      Release = (w, e, a, tg) => { StartDash(w, e, a, e.DashLen, U.Or(e.Def.Atk.DashSpeed, 320), 1, true); return 0; } });
    add(new EnemyMove { Id = "bash", Reach = (e, A) => 110, Wk = 0.7,
      Release = (w, e, a, tg) => { StartDash(w, e, U.AngTo(e.X, e.Y, tg.X, tg.Y), Math.Min(90, U.Dist(e.X, e.Y, tg.X, tg.Y) + 20), 380, 1.1, false, 46); return 0; } });
    add(new EnemyMove { Id = "charge", Reach = (e, A) => 240, Wk = 1.3,
      Start = (w, e, a, tg) => { Hint(w, Shape.Line(e.X, e.Y, a, 260, e.R * 2 + 10), e.StateT); },
      Release = (w, e, a, tg) => { StartDash(w, e, a, 260, Math.Max(320, U.Or(e.Def.Atk.DashSpeed, 0)), 1.4, false, 30); return 0; } });
    add(new EnemyMove { Id = "leap", Reach = (e, A) => 200, Wk = 0.8,
      Release = (w, e, a, tg) => {
        var pt = FloorNear(w, tg.X + Vx(tg) * 0.3, tg.Y + Vy(tg) * 0.3, e.R) ?? new[] { tg.X, tg.Y };
        double dur = 0.55;
        e.State = "leap"; e.StateT = dur; e.JumpT = dur; e.JumpDur = dur;
        e.LeapVx = (pt[0] - e.X) / dur; e.LeapVy = (pt[1] - e.Y) / dur; e.Face = U.AngTo(e.X, e.Y, pt[0], pt[1]);
        Hint(w, Shape.Circle(pt[0], pt[1], 56), dur);
        w.Emit("sfx", new GameEvent { Name = "dash" });
        return 0;
      } });
    // скачок за спину и удар: один замах на всё — скачок в его середине, вспышка и удар уже на новом месте
    add(new EnemyMove { Id = "blink", Reach = (e, A) => 220, Wk = 0.8, After = WIND_MIN,
      Release = (w, e, a, tg) => {
        double ba = U.AngTo(e.X, e.Y, tg.X, tg.Y);
        var pt = FloorNear(w, tg.X + U.Cos(ba) * 44, tg.Y + U.Sin(ba) * 44, e.R);
        if (pt != null) {
          w.Emit("fx", new GameEvent { Kind = "poof", X = e.X, Y = e.Y - e.H * 0.5, Color = ElColor(w, e.El) });
          e.X = pt[0]; e.Y = pt[1];
          w.Emit("fx", new GameEvent { Kind = "poof", X = e.X, Y = e.Y - e.H * 0.5, Color = ElColor(w, e.El) });
        }
        double sa = U.AngTo(e.X, e.Y, tg.X, tg.Y);
        e.Face = sa;
        // удар через After после скачка (было 0,32 с — поднято до минимума замаха); погиб до удара — удара нет
        e.WindZone = Zone(w, e, Shape.Cone(e.X, e.Y, 58, sa, U.Deg(140)), WIND_MIN, 1.1, new GameEvent { Kind = "slashBig", A = sa, R = 58 });
        return 1.0;
      } });
    return M;
  }

  // Выбор приёма: только доступные с текущей дистанции; один и тот же не чаще двух раз подряд.
  public static string PickMove(World w, Enemy e, double d) {
    var A = e.Def.Atk;
    var list = e.Moves.FindAll((m) => d <= MOVES[m].Reach(e, A));
    if (list.Count == 0) return null;
    var lm = e.LastMoves;
    if (lm.Count >= 2 && lm[0] == lm[1] && list.Count > 1) list = list.FindAll((m) => m != lm[0]);
    return w.Rng.Pick(list);
  }
  public static double MaxReach(Enemy e) {
    double r = double.NegativeInfinity;
    foreach (var m in e.Moves) r = Math.Max(r, MOVES[m].Reach(e, e.Def.Atk));
    return r;
  }

  public static void Update(World world, Enemy e, double dt) {
    if (e.Dead) { if (e.WindZone != null) { DropZone(e.WindZone); e.WindZone = null; } return; }   // погиб на замахе — удара не будет
    if (e.SpawnT > 0) { e.SpawnT -= dt; if (e.SpawnT <= 0) e.SpawnT = 0; return; }
    var s = e.Status;
    if (s.Burn > 0) s.Burn -= dt;
    if (s.Wet > 0) s.Wet -= dt;
    if (s.Slow > 0) s.Slow -= dt;
    if (s.Toxin > 0) s.Toxin -= dt;
    if (s.Curse > 0) s.Curse -= dt;
    if (s.Mark > 0) s.Mark -= dt;
    if (s.Corrupt > 0) s.Corrupt -= dt;
    if (s.CcImmune > 0) s.CcImmune -= dt;
    if (s.Stun > 0) s.Stun -= dt;
    if (s.Exposed > 0) s.Exposed -= dt;
    if (s.Sunder > 0) s.Sunder -= dt;
    if (e.Def.Traits != null && e.Def.Traits.Contains("enrage") && e.Hp < e.MaxHp * 0.5) Enrage(world, e);   // кабан: ранен — в ярости
    if ((s.Burn > 0 || s.Toxin > 0) && (e.DotT = U.Or(e.DotT, 0) + dt) >= 1) {
      e.DotT = 0;
      double dot = U.Round((s.Burn > 0 ? s.BurnDps * s.BurnStacks : 0) + (s.Toxin > 0 ? s.ToxinDps * s.ToxinStacks : 0));
      if (dot > 0) { e.Hp -= dot; world.Emit("dmg", new GameEvent { X = e.X, Y = e.Y - e.H, V = dot, Color = s.Burn > 0 ? "#ff9a4a" : "#9be22d", Small = true }); if (e.Hp <= 0) { world.KillEnemy(e); return; } }
    }
    e.HurtT = Math.Max(0, e.HurtT - dt);
    e.VulnTime = Math.Max(0, e.VulnTime - dt);
    e.ShieldTime = Math.Max(0, e.ShieldTime - dt);
    e.Invuln = Math.Max(0, e.Invuln - dt);
    e.ContactCd = Math.Max(0, e.ContactCd - dt);
    e.AtkCd -= dt;
    e.StrikeT = Math.Max(0, U.Or(e.StrikeT, 0) - dt);   // выпад в момент удара (анимация)
    // замах: в состоянии "windup" идёт вместе с подготовкой (ниже), иначе — по своим часам (страж, босс, отложенный удар)
    if (e.WindT > 0) {
      if (e.State != "windup" && (e.WindT -= dt) <= 0) { e.WindT = 0; e.StrikeT = 0.22; e.AtkA = e.Face; }   // удар по своим часам — выпад по взгляду
      if (!e.WindFx && e.WindT > 0 && e.WindT <= WIND_MIN + 0.02) { e.WindFx = true; world.Emit("sfx", new GameEvent { Name = "e_wind" }); }
    }
    e.Moving = false;

    if (e.IsBoss) { Bosses.Update(world, e, dt); return; }
    if (e.DecoyOf != null) { DecoyUpdate(world, e, dt); return; }
    if (s.Stun > 0 && e.State != "leap") {
      // оглушён на замахе: подготовка стоит, и зона его удара ждёт вместе с ним (замах и удар не расходятся)
      if (e.State == "windup" && e.WindZone != null && e.WindZone.T > 0) e.WindZone.T += dt;
      return;
    }
    if (e.Def.Sig != null && e.State == "idle" && Guards.Update(world, e, dt)) return;

    var tg = Target(world, e);
    e.Tgt = tg;
    double d = U.Dist(e.X, e.Y, tg.X, tg.Y);
    double speed = e.Speed * (s.Slow > 0 ? 1 - U.Or(s.SlowPct, 0.3) : 1) * world.Wx.EnemySpeed;
    var A = e.Def.Atk;
    double toT = U.AngTo(e.X, e.Y, tg.X, tg.Y);
    bool air = e.State == "dash" || e.State == "leap";

    // контактный урон любому герою пати
    if (e.ContactCd <= 0 && !air) {
      foreach (var h in world.Heroes) if (!h.Down && U.Dist(e.X, e.Y, h.X, h.Y) < e.R + h.R) { if (world.DamageHero(h, e.Def.Dmg * e.DmgMul, e)) { e.ContactCd = 1.0; break; } }
    }

    // расталкивание, чтобы враги не стояли друг в друге
    if (!air) {
      double px = 0, py = 0;
      var list = world.Enemies;
      for (int i = 0; i < list.Count; i++) {
        var o = list[i];
        if (o == e || o.Dead || o.IsBoss) continue;
        double od = U.Dist(e.X, e.Y, o.X, o.Y), min = e.R + o.R + 6;
        if (od < min) { double k = (1 - od / min); if (od > 0.01) { px += (e.X - o.X) / od * k; py += (e.Y - o.Y) / od * k; } else { px += U.Cos(e.WalkT * 9) * k; py += U.Sin(e.WalkT * 9) * k; } }
      }
      if (U.Truthy(px) || U.Truthy(py)) world.Nav.Move(e, px * 40 * dt, py * 40 * dt);
    }

    e.StateT -= dt;
    switch (e.State) {
      case "idle": {
        string ai = e.Def.Ai; bool ranged = ai == "caster" || ai == "shooter", heavy = ai == "guard" || ai == "tank";
        double want = ai == "shooter" ? A.Range * 0.7 : ai == "caster" ? A.Range * 0.75 : 0;
        if (ranged && d < want * 0.6) Approach(world, e, tg.X, tg.Y, speed, dt, true);
        else if (d > Math.Max(want, U.Or(A.Range, 60) * (heavy ? 0.85 : 0.9)) || !world.Nav.Los(e.X, e.Y, tg.X, tg.Y)) Approach(world, e, tg.X, tg.Y, speed * (e.Hidden ? 1.2 : 1), dt);
        // на своей дистанции не стоит: маги и стрелки кружат вокруг героя, бойцы обходят его, выбирая момент
        else if (ranged) Orbit(world, e, tg, d, want, speed * 0.75, dt);
        else if (e.AtkCd > 0.3) Orbit(world, e, tg, d, Math.Max(36, U.Or(A.Range, 60) * 0.8), speed * (heavy ? 0.35 : 0.6), dt);
        if (ai == "guard" || ai == "tank") e.Face = TurnTo(e.Face, toT, 2.2 * dt);
        else e.Face = toT;
        if (ai == "ambusher") { e.Hidden = e.AtkCd > 0.3; e.Alpha = e.Hidden ? 0.35 : 1; }
        if (e.AtkCd <= 0 && d < MaxReach(e) && (world.Nav.Los(e.X, e.Y, tg.X, tg.Y) || d < 50)) {
          string m = PickMove(world, e, d);
          if (m != null) StartAttack(world, e, toT, m);
        }
        break;
      }
      case "windup":
        if (e.Def.Ai == "guard" || e.Def.Ai == "tank") e.Face = TurnTo(e.Face, toT, 0.6 * dt);
        e.WindT = Math.Max(0, e.StateT) + U.Or(MOVES[e.Move].After, 0);
        if (e.StateT <= 0) ReleaseAttack(world, e);
        break;
      case "dash": {
        bool moved = world.Nav.Move(e, U.Cos(e.AtkA) * e.DashSpeed * dt, U.Sin(e.AtkA) * e.DashSpeed * dt);
        if (!e.DashHit) foreach (var h in world.Heroes) if (!h.Down && U.Dist(e.X, e.Y, h.X, h.Y) < e.R + h.R + 6) {
          if (world.DamageHero(h, DmgOf(e, e.DashK), e)) {
            e.DashHit = true;
            if (U.Truthy(e.DashKnock)) world.Nav.Move(h, U.Cos(e.AtkA) * e.DashKnock, U.Sin(e.AtkA) * e.DashKnock);
            break;
          }
        }
        // огненный след: горящие пятна на пути
        if (e.DashTrail && (e.TrailT -= dt) <= 0) {
          e.TrailT = 0.07;
          world.AddHazard(new Hazard { Owner = "enemy", Shape = Shape.Circle(e.X, e.Y, 16), T = 0.05, Active = 2.4, Persist = true, Tick = 0.5, TickT = 0.2, Dmg = DmgOf(e, 0.3), Color = "red" });
        }
        if (e.StateT <= 0 || !moved) {
          if (e.Def.Ai == "ambusher" && U.Truthy(A.Trap) && !U.Truthy(e.Chain)) {
            world.AddHazard(new Hazard { Owner = "enemy", Shape = Shape.Circle(e.X, e.Y, 20), T = 0.6, Active = 4, Persist = true, Tick = 0.3, TickT = 0, Slow = A.Trap, Dmg = 0, Color = "purple" });
          }
          // вторая часть двойного рывка: короткий замах (было 0,28 с — поднято до минимума) и снова к цели
          if (e.Chain > 0) { e.Chain--; e.State = "windup"; e.StateT = WIND_MIN; Cue(world, e, e.StateT); e.AtkA = toT; e.Face = toT; e.Move = "dash"; e.DashLen = DashLenTo(e, tg); e.DashKFor = 0.85; break; }
          e.State = "recover"; e.StateT = 0.8; e.VulnTime = e.DashHit ? 0 : 1.0;
          if (!e.DashHit) world.Emit("dmg", new GameEvent { X = e.X, Y = e.Y - e.H, VText = T("Промах!"), Color = "#9ad1ff", Small = true });
        }
        break;
      }
      case "leap": {
        world.Nav.Move(e, e.LeapVx * dt, e.LeapVy * dt);
        e.JumpT -= dt;
        if (e.JumpT <= 0) {
          e.JumpT = 0; e.JumpDur = 0;
          Zone(world, e, Shape.Circle(e.X, e.Y, 56), 0.01, 1.2, new GameEvent { Kind = "quake", R = 56, Color = ElColor(world, e.El) });
          world.Emit("shake", new GameEvent { Power = 2 });
          e.State = "recover"; e.StateT = 0.9; e.VulnTime = 0.8;
        }
        break;
      }
      case "recover":
        // после удара — отходит назад (ближний бой) или уходит в сторону (дальний), а не стоит на месте
        if (e.StateT > 0.1 && e.StrikeT <= 0) {
          if (e.Def.Ai == "caster" || e.Def.Ai == "shooter") Orbit(world, e, tg, d, A.Range * 0.75, speed * 0.55, dt);
          else if (d < U.Or(A.Range, 60) * 1.4) Approach(world, e, tg.X, tg.Y, speed * 0.45, dt, true);
        }
        if (e.StateT <= 0) { e.State = "idle"; e.AtkCd = U.Or(A.Cd, 2.2) * U.Or(Pace(world).EnemyCd, 1) * (0.8 + U.Random() * 0.4) * U.Or(e.CdMul, 1); }
        break;
    }
    e.Dir = DirFromAngle(e.Face);
  }

  static double TurnTo(double a, double b, double maxStep) { return a + U.Clamp(U.AngDiff(a, b), -maxStep, maxStep); }

  static void StartAttack(World world, Enemy e, double a, string m) {
    var A = e.Def.Atk; var M = MOVES[m];
    e.State = "windup"; e.StateT = Math.Max(WIND_MIN, U.Or(A.Windup, 0.7) * U.Or(M.Wk, 1)); e.AtkA = a; e.Hidden = false; e.Alpha = 1;
    e.Move = m; e.WindZone = null;
    // замах — до настоящего удара: у мортиры, шипов и скачка удар позже конца подготовки (M.After)
    Cue(world, e, e.StateT + U.Or(M.After, 0));
    e.LastMoves.Insert(0, m); if (e.LastMoves.Count > 2) e.LastMoves.RemoveRange(2, e.LastMoves.Count - 2);
    if (M.Start != null) M.Start(world, e, a, e.Tgt ?? world.Player);
  }

  // Звук приёма врага (тише, чем у героя): выстрелы, заклинания, броски, удары, рывки.
  static readonly Dictionary<string, string> MOVE_SFX = new Dictionary<string, string> {
    { "fan", "e_shot" }, { "aimed", "e_shot" }, { "ring", "e_shot" }, { "spiral", "e_shot" }, { "burst3", "e_shot" }, { "snipe", "e_snipe" }, { "homing", "e_cast" },
    { "rock", "e_throw" }, { "mortar", "e_throw" }, { "spikes", "e_cast" }, { "trap", "e_cast" }, { "cloud", "e_cast" },
    { "thrust", "e_swing" }, { "sweep", "e_swing" }, { "bash", "e_swing" }, { "dash", "e_dash" }, { "dash2", "e_dash" }, { "firedash", "e_dash" }, { "charge", "e_dash" }, { "leap", "e_dash" }, { "blink", "e_blink" },
  };
  static void ReleaseAttack(World world, Enemy e) {
    Body tg = e.Tgt ?? world.Player; double a = e.AtkA;
    var M = MOVES[e.Move];
    if (!U.Truthy(M.After)) e.WindT = 0;   // отложенный удар: замах идёт дальше по своим часам и кончается выпадом в момент удара
    e.WindZone = null;
    // вторая часть двойного рывка
    if (e.Move == "dash" && U.Truthy(e.DashKFor)) { double k = e.DashKFor; e.DashKFor = 0; StartDash(world, e, a, e.DashLen, U.Or(e.Def.Atk.DashSpeed, 320), k); return; }
    e.StrikeT = U.Truthy(M.After) ? 0 : 0.22;
    string sfx;
    if (MOVE_SFX.TryGetValue(e.Move, out sfx)) world.Emit("sfx", new GameEvent { Name = sfx });
    double rec = M.Release(world, e, a, tg);
    if (e.State == "windup") {
      e.State = "recover"; e.StateT = U.Or(rec, 1) * U.Or(Pace(world).EnemyCd, 1);
      if (e.Move == "thrust" || e.Move == "sweep" || e.Move == "slam") world.Emit("sfx", new GameEvent { Name = "heavy" });
    }
    e.AtkCd = U.Or(e.Def.Atk.Cd, 2.2) * U.Or(Pace(world).EnemyCd, 1) * U.Or(e.CdMul, 1);
  }
  // Ярость: быстрее ходит и чаще бьёт, краснеет (кабан на половине здоровья, волки — когда гибнет вожак стаи).
  public static void Enrage(World world, Enemy e) {
    if (e.Enraged || e.Dead) return;
    e.Enraged = true; e.Speed *= 1.35; e.CdMul = 0.7; e.Filter = "saturate(1.8) brightness(1.08) hue-rotate(-12deg)";
    world.Emit("fx", new GameEvent { Kind = "poof", X = e.X, Y = e.Y - e.H * 0.6, Color = "#ff4a3a" });
    world.Emit("sfx", new GameEvent { Name = "e_roar" });
  }

  // Иллюзии босса: двигаются, при ударе исчезают.
  static void DecoyUpdate(World world, Enemy e, double dt) {
    e.LifeT -= dt;
    if (e.LifeT <= 0) { world.KillEnemy(e); return; }
    var p = world.Player;
    e.Face = U.AngTo(e.X, e.Y, p.X, p.Y); e.Dir = DirFromAngle(e.Face);
    if (U.Dist(e.X, e.Y, p.X, p.Y) > 90) Approach(world, e, p.X, p.Y, e.Speed * 0.6, dt);
  }
}

}
