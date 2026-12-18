// Механизмы боссовых арен (порт src/core/arena.js): объекты (обелиски, пилоны, клапаны, колонны…) и связка
// «фирменная опасность → ответ игрока» для каждого из 25 боссов (таблица 3.2 единого документа).
// Правила:
//  • позиции берутся только из пола комнаты (room.reg) — карта может быть любой (Бездна);
//  • объекты не имеют коллизии — не могут перекрыть единственный проход;
//  • сломать — обычной атакой (мишень-заместитель в world.Enemies, её видит автоприцел), включить — E (world.Props);
//  • механизм только ускоряет и облегчает бой: неиспользованный не делает босса неубиваемым, любая защита истекает сама;
//  • время сигналов не зависит от размера пати, случайность — только world.Rng.
// Здесь — общая часть; конкретные механики боссов — в ArenaMechanics.cs.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class ArenaObj : Body {
  public string Type, Color;
  public double T, Flash, Hits, MaxHits, Lit, Cd, Safe, Off, Open, Dry, Charged, Hp, MaxHp, Regrow, Orbit, OrbitR, Cx, Cy, Ang, Len, W, SectorR, Ttl0, Idx, Order;
  public bool Floor, Gone, On, Moving, Active, Free;
  public double? Ttl;
  public Body Follow;
  public Hazard Zone;
  public Enemy Proxy;
  public Prop Prop;
  public Action<ArenaObj> OnBreak, OnUse;
  public Action Arm;
  public ArenaObj() { Kind = "arena"; R = 12; H = 30; }
}

// Одна механика: любое из действий может отсутствовать. Pattern возвращает длительность или null (паттерн не перехвачен).
public sealed partial class ArenaMod {
  public Action<ArenaState> Setup;
  public Action<ArenaState, double> Update;
  public Func<ArenaState, Enemy, string, PatternParams, double?> Pattern;
  public Action<ArenaState> Phase;
}

public sealed partial class ArenaPush { public double Vx, Vy, T; }
public sealed partial class GridCell { public double X, Y; public int I, J; }
public sealed partial class WaterState { public double T, Dur, Level, Tick; }
public sealed partial class LavaState { public double T, TEnd, Hold, Tick; public bool Cooled; public Shape A, B; }
public sealed partial class ChargeState { public double Left, Hits; public bool Cancelled; public List<Hazard> Tels = new List<Hazard>(); }

// Рабочее место: состояние арены одного босса.
public sealed partial class ArenaState {
  public World World;
  public Enemy Boss;
  public Room Room;
  public List<ArenaObj> Objects = new List<ArenaObj>();
  public HashSet<string> Hints = new HashSet<string>();
  public List<ArenaMod> Mods = new List<ArenaMod>();
  public Dictionary<double, List<double[]>> Pts = new Dictionary<double, List<double[]>>();
  public List<ArenaPush> Pushes = new List<ArenaPush>();
  public double Time, GuardT, HpLast, Cx, Cy, R, ReflectT, LastRefl, TrailT;
  public string LastMove;
  // состояние отдельных механик
  public ArenaObj Bud, BannerObj, Reveal, Valve, Engine, Wheel, Belt, Anvil, Island, Vent, Crown;
  public Hazard WheelZone;
  public WaterState Water;
  public LavaState Lava;
  public ChargeState Charge;
  public List<ArenaObj> Obelisks, Wet, Pylons, Covers, Runes, Cols;
  public List<GridCell> Cells;
  public int RuneNext;
}

public sealed partial class RingOpts { public double Clear, Sep; public double? A0; }

public static partial class Arena {
  public static ArenaState Attach(World world, Enemy b) {
    var a = new ArenaState { World = world, Boss = b, Room = b.ArenaRoom, Time = 0, GuardT = 0, HpLast = b.Hp, Cx = b.X, Cy = b.Y, R = 220 };
    b.Mech = a;
    world.Arena = a;
    if (a.Room == null || a.Room.Reg == null) return a;
    var pts = Points(a, 12);
    if (pts.Count > 0) {
      double sx = 0, sy = 0, sd = 0;
      foreach (var p in pts) { sx += p[0]; sy += p[1]; }
      a.Cx = sx / pts.Count; a.Cy = sy / pts.Count;
      foreach (var p in pts) sd += U.Dist(p[0], p[1], a.Cx, a.Cy);
      a.R = Math.Max(120, sd / pts.Count * 1.5);   // для круга средний радиус = 2/3 R
    }
    // при гибели босса объекты исчезают раньше общей зачистки врагов
    var prev = world.OnEnemyKilled;
    world.OnEnemyKilled = (e) => { if (e == b) Clear(a); if (prev != null) prev(e); };
    a.Mods = Recipe(b.Type);
    var mods = a.Mods;
    for (int i = 0; i < mods.Count; i++) if (mods[i].Setup != null) mods[i].Setup(a);
    return a;
  }

  public static void Clear(ArenaState a) {
    foreach (var o in a.Objects) { DropTarget(a, o); DropUse(a, o); }
    a.Objects = new List<ArenaObj>(); a.Mods = new List<ArenaMod>(); a.Pushes = new List<ArenaPush>(); a.Water = null; a.Lava = null;
    a.World.Arena = null;
  }

  // Точки пола комнаты с запасом до стен, не в дверях.
  static List<double[]> Points(ArenaState a, double clear) {
    List<double[]> o;
    if (a.Pts.TryGetValue(clear, out o)) return o;
    var nav = a.World.Nav; var reg = a.Room.Reg;
    o = new List<double[]>();
    foreach (int i in reg.Cells) {
      if (nav.Clr[i] < clear || reg.DoorDist[i] < 4) continue;
      o.Add(new[] { (i % nav.W + 0.5) * nav.Cell, (i / nav.W + 0.5) * nav.Cell });
    }
    a.Pts[clear] = o;
    return o;
  }
  // Ближайшая к (x,y) свободная точка пола этой комнаты.
  static double[] Snap(ArenaState a, double x, double y, double clear = 0) {
    var nav = a.World.Nav; var reg = a.Room.Reg;
    return nav.SafeDrop(x, y, U.Or(clear, 12), (px, py) => nav.InRegion(reg, px, py)) ?? new[] { a.Cx, a.Cy };
  }
  // n точек по кольцу вокруг центра комнаты (frac — доля радиуса): разнесены и не наезжают на другие объекты.
  static List<double[]> Ring(ArenaState a, int n, double frac, RingOpts opt = null) {
    opt = opt ?? new RingOpts();
    var pts = Points(a, U.Or(opt.Clear, 14));
    double sep = U.Or(opt.Sep, 80);
    var o = new List<double[]>();
    double a0 = opt.A0.HasValue ? opt.A0.Value : a.World.Rng.Next() * U.TAU;
    Func<double[], double, bool> far = (p, s) => o.TrueForAll((q) => U.Dist(p[0], p[1], q[0], q[1]) >= s) && a.Objects.TrueForAll((x) => x.Floor || U.Dist(p[0], p[1], x.X, x.Y) >= s * 0.6);
    Func<List<double[]>, double, double, double[]> nearest = (list, tx, ty) => { double[] best = null; double bd = double.PositiveInfinity; foreach (var p in list) { double d = U.Dist2(p[0], p[1], tx, ty); if (d < bd) { bd = d; best = p; } } return best; };
    for (int k = 0; k < n; k++) {
      double ang = a0 + (double)k / n * U.TAU, tx = a.Cx + U.Cos(ang) * a.R * frac, ty = a.Cy + U.Sin(ang) * a.R * frac;
      var p = nearest(pts.FindAll((q) => far(q, sep)), tx, ty) ?? nearest(pts.FindAll((q) => far(q, sep / 2)), tx, ty) ?? Snap(a, tx, ty);
      if (p != null) o.Add(p);
    }
    return o;
  }
  // Регулярная сетка клеток по полу комнаты.
  static List<GridCell> Grid(ArenaState a, double step, double clear) {
    var nav = a.World.Nav; var reg = a.Room.Reg; double R = a.R * 1.35;
    var o = new List<GridCell>();
    int i = 0;
    for (double y = a.Cy - R + step / 2; y < a.Cy + R; y += step, i++) {
      int j = 0;
      for (double x = a.Cx - R + step / 2; x < a.Cx + R; x += step, j++) if (nav.InRegion(reg, x, y) && nav.ClearAt(x, y) >= clear) o.Add(new GridCell { X = x, Y = y, I = i, J = j });
    }
    return o;
  }
  static List<T> Shuffled<T>(Rng rng, List<T> arr) {
    var o = new List<T>(arr);
    for (int i = o.Count - 1; i > 0; i--) { int j = rng.Int(0, i); T t = o[i]; o[i] = o[j]; o[j] = t; }
    return o;
  }

  // ---------------- объекты, мишени, кнопки ----------------
  static ArenaObj Add(ArenaState a, ArenaObj o) {
    a.Objects.Add(o);
    return o;
  }
  // Объект, который бьют обычной атакой: мишень-заместитель в списке врагов (автоприцел, ближний и дальний бой, союзники).
  static void TargetOf(ArenaState a, ArenaObj o, double hits, Action<ArenaObj> onBreak) {
    DropTarget(a, o);
    o.Hits = o.MaxHits = hits; o.OnBreak = onBreak;
    var st = new StatusBag { Stun = 1e6 };
    o.Proxy = new Enemy {
      Kind = "arenaTarget", ArenaObj = o, Type = a.Boss.Type, Name = T("Механизм"), Def = new EnemyDef(), X = o.X, Y = o.Y, R = o.R, H = o.H, Hp = 1e9, MaxHp = 1e9, Hp0 = 1e9, El = null,
      Status = st, VulnTime = 0, ShieldTime = 0, Invuln = 0, Front = 0, Face = 0, HurtT = 0, ContactCd = 0, AtkCd = 1e6, SpawnT = 0, Alpha = 1, Speed = 0, Dir = "down", WalkT = 0, ReachOnly = true,
    };
    a.World.Enemies.Add(o.Proxy);
  }
  static void DropTarget(ArenaState a, ArenaObj o) {
    if (o.Proxy != null) { o.Proxy.Dead = true; o.Proxy.DeathT = 0; o.Proxy = null; }
  }
  // Объект с кнопкой E (удержание hold секунд): запись в world.Props, готовый индикатор — из UpdateInteract.
  static void UseOf(ArenaState a, ArenaObj o, string label, double hold, Action<ArenaObj> fn) {
    DropUse(a, o);
    o.OnUse = fn;
    o.Prop = new Prop { ArenaObj = o, Owner = a, Type = "arena", Label = label, X = o.X, Y = o.Y, Hold = hold, HoldT = 0 };
    a.World.Props.Add(o.Prop);
  }
  static void DropUse(ArenaState a, ArenaObj o) {
    if (o.Prop != null) { var pr = o.Prop; a.World.Props = a.World.Props.FindAll((p) => p != pr); o.Prop = null; }
  }
  static void Remove(ArenaState a, ArenaObj o) { DropTarget(a, o); DropUse(a, o); o.Gone = true; }
  static void Hint(ArenaState a, string key, string text) {
    if (!a.Hints.Add(key)) return;
    a.World.Emit("msg", new GameEvent { Text = text });
  }

  // ---------------- кадр: E, попадания по мишеням, таймеры ----------------
  public static void Update(World world, Enemy b, double dt) {
    var a = b.Mech;
    a.Time += dt;
    var evs = world.Events;
    for (int i = 0; i < evs.Count; i++) {
      var ev = evs[i];
      if (ev.Type != "propDone") continue;
      var pr = ev.Obj as Prop;
      if (pr == null || pr.ArenaObj == null || pr.Owner != a || ev.Handled) continue;
      ev.Handled = true;
      var o = pr.ArenaObj;
      if (o.OnUse != null) { o.OnUse(o); world.Emit("sfx", new GameEvent { Name = "pick" }); }
    }
    bool gone = false;
    var objs = a.Objects;
    for (int i = 0; i < objs.Count; i++) {
      var o = objs[i];
      o.T += dt; o.Flash = Math.Max(0, o.Flash - dt);
      if (o.Ttl.HasValue && (o.Ttl -= dt) <= 0) Remove(a, o);
      if (o.Gone) { gone = true; continue; }
      if (o.Follow != null) { o.X = o.Follow.X; o.Y = o.Follow.Y; }
      if (o.Zone != null) { o.X = o.Zone.Shape.X; o.Y = o.Zone.Shape.Y; }
      if (o.Proxy != null) {
        var q = o.Proxy;
        q.X = o.X; q.Y = o.Y; q.Status = new StatusBag { Stun = 1e6 };   // мишень не ходит и не копит эффекты
        if (q.Hp < q.Hp0) {
          q.Hp0 = q.Hp; o.Flash = 0.15; o.Hits--;
          world.Emit("fx", new GameEvent { Kind = "spark", X = o.X, Y = o.Y - o.H * 0.5, Color = "#ffe9a8" });
          if (o.Hits <= 0) { var fn = o.OnBreak; DropTarget(a, o); if (fn != null) fn(o); }
        }
      }
    }
    if (gone) a.Objects = a.Objects.FindAll((o) => !o.Gone);
    if (a.GuardT > 0 && (a.GuardT -= dt) <= 0) ReleaseGuard(a);
    var mods = a.Mods;
    for (int i = 0; i < mods.Count; i++) if (mods[i].Update != null) mods[i].Update(a, dt);
    if (a.Pushes.Count > 0) {
      foreach (var f in a.Pushes) {
        f.T -= dt;
        foreach (var h in world.AliveHeroes()) if (h.Dash == null) world.Nav.Move(h, f.Vx * dt, f.Vy * dt);
      }
      a.Pushes = a.Pushes.FindAll((f) => f.T > 0);
    }
    a.HpLast = b.Hp;
  }

  public static double? Pattern(World world, Enemy b, string name, PatternParams prm) {
    var a = b.Mech;
    var mods = a.Mods;
    for (int i = 0; i < mods.Count; i++) {
      if (mods[i].Pattern == null) continue;
      double? d = mods[i].Pattern(a, b, name, prm);
      if (d.HasValue) return d;
    }
    return null;
  }

  public static void OnPhase(World world, Enemy b) {
    var a = b.Mech;
    ReleaseGuard(a);
    a.Pushes = new List<ArenaPush>();
    var mods = a.Mods;
    for (int i = 0; i < mods.Count; i++) if (mods[i].Phase != null) mods[i].Phase(a);
  }

  // ---------------- общие приёмы ----------------
  static double Dmg(ArenaState a, PatternParams prm, double k = 1) { return Bosses.DmgOf(a.Boss, prm, k); }
  static Hazard Zone(ArenaState a, Hazard z) { return Bosses.Hz(a.World, a.Boss, z); }
  // Читаемое окно после сильной атаки, когда в данных она не помечена как фирменная.
  static void Opening(ArenaState a, double dur, double len) {
    var b = a.Boss;
    a.World.After(dur, () => {
      if (b.Dead) return;
      b.VulnTime = Math.Max(b.VulnTime, len); b.Busy = Math.Max(b.Busy, len);
      a.World.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H - 10, VText = T("Уязвим!"), Color = "#7dff7a" });
    }, b.Tag);
  }
  // Защита с фронта на время (b.Front — множитель урона спереди); снимается сама.
  static void Guard(ArenaState a, double k, double len, bool lockNow = false) {
    var b = a.Boss;
    b.Front = k; a.GuardT = len;
    if (lockNow) b.FaceLock = true;
  }
  static void ReleaseGuard(ArenaState a) {
    var b = a.Boss;
    b.Front = 0; b.FaceLock = false; a.GuardT = 0; a.ReflectT = 0;
  }
  // Награда за механизм: окно, оглушение, доля HP (не зависит от оружия — важно для стартового героя).
  static void Payoff(ArenaState a, double vuln = 0, double stun = 0, double hp = 0) {
    var b = a.Boss; var w = a.World;
    if (b.Dead) return;
    if (U.Truthy(vuln)) b.VulnTime = Math.Max(b.VulnTime, vuln);
    if (U.Truthy(stun)) b.Busy = Math.Max(b.Busy, stun);
    if (U.Truthy(hp) && !(b.Invuln > 0)) {
      double d = U.Round(b.MaxHp * hp);
      b.Hp -= d;
      w.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H, V = d, Color = "#ffd23f", Crit = true });
      if (b.Hp <= 0) { w.KillEnemy(b); return; }
    }
    w.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H - 10, VText = T("Уязвим!"), Color = "#7dff7a" });
    w.Emit("shake", new GameEvent { Power = 4 });
  }
  static void KillDecoys(ArenaState a) {
    var en = a.World.Enemies;
    for (int i = 0; i < en.Count; i++) if (en[i].DecoyOf == a.Boss && !en[i].Dead) a.World.KillEnemy(en[i]);
  }

  sealed class SweepOpts {
    public Action<Hazard> OnCharge;
    public Func<bool> Cancel;
    public bool Light;
    public Func<Shape, double, double> Block;
    public Func<Hero, bool> Safe;
  }

  // Вращающийся луч с защитой: Safe(h) — герой укрыт, Block(s,dt) — длина луча (преграда на пути), Cancel() — заряд сорван.
  static double Sweep(ArenaState a, PatternParams prm, SweepOpts opt) {
    var w = a.World; var b = a.Boss; Body p = b.Tgt ?? w.Player;
    double arms = U.Or(prm.Arms, 1), dur = U.Or(prm.Dur, 3), wind = U.Or(prm.Windup, 1.0);
    double turn = U.Deg(U.Or(prm.Turn, 40)) * (w.Rng.Chance(0.5) ? 1 : -1), LEN = 380, WID = 26, d = Dmg(a, prm, 0.55), a0 = U.AngTo(b.X, b.Y, p.X, p.Y);
    for (int k = 0; k < arms; k++) {
      double off = a0 + k / arms * U.TAU;
      var tel = Zone(a, new Hazard { TelegraphOnly = true, Shape = Shape.Line(b.X, b.Y, off, LEN, WID), T = wind, Active = 0 });
      if (opt.OnCharge != null) opt.OnCharge(tel);
      w.After(wind, () => {
        if (b.Dead || (opt.Cancel != null && opt.Cancel())) return;
        var s = Shape.Line(b.X, b.Y, off, LEN, WID);
        double tickT = 0;
        var spot = opt.Light ? Add(a, new ArenaObj { Type = "lightspot", X = b.X, Y = b.Y, Floor = true, R = 42, Ttl = dur }) : null;
        Zone(a, new Hazard {
          Shape = s, T = 0, Active = dur, Persist = true, Tick = 9, TickT = 9, Dmg = 0, Beam = true,
          Follow = (z, dt) => {
            if (b.Dead) { z.Dead = true; return; }
            s.A += turn * dt; s.X = b.X; s.Y = b.Y;
            s.Len = opt.Block != null ? opt.Block(s, dt) : LEN;
            if (spot != null) { double q = s.A - U.Sign(turn) * 0.9, r = Math.Min(120, a.R * 0.5); spot.X = b.X + U.Cos(q) * r; spot.Y = b.Y + U.Sin(q) * r; }
            if ((tickT -= dt) > 0) return;
            tickT = 0.3;
            foreach (var h in w.AliveHeroes()) if (Combat.InShape(s, h.X, h.Y, h.R * 0.6) && !(opt.Safe != null && opt.Safe(h))) w.DamageHero(h, d, z);
          },
        });
      }, b.Tag);
    }
    return wind + dur + 0.3;
  }

  // Преграда на отрезке босс → цель (укрытие адмирала).
  static ArenaObj CoverOn(ArenaState a, List<ArenaObj> list, double x1, double y1, double x2, double y2) {
    ArenaObj best = null; double bd = double.PositiveInfinity;
    double L = U.Or(U.Dist(x1, y1, x2, y2), 1), ux = (x2 - x1) / L, uy = (y2 - y1) / L;
    foreach (var c in list) {
      if (c.Hp <= 0) continue;
      double along = (c.X - x1) * ux + (c.Y - y1) * uy, across = Math.Abs(-(c.X - x1) * uy + (c.Y - y1) * ux);
      if (along < 0 || along > L + 8 || across > c.R + 10) continue;
      if (along < bd) { bd = along; best = c; }
    }
    return best;
  }
}

}
