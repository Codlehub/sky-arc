// Стихии арен в бою (порт src/core/env.js): лава жжёт, шипы замедляют, громоотводы бьют молнией, на астральных этажах падают звёзды.
// Удары молний и звёзд — с красным сигналом, только пока закрыта комната (идёт бой) и только героям.
// Здесь же стихийное окружение: трава горит, вода гасит огонь и проводит ток, ловушки и конвейеры.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

// Set<number> из JS: порядок обхода — порядок вставки; удалённый и добавленный снова элемент встаёт в конец.
public sealed partial class OrderedIntSet {
  readonly LinkedList<int> list = new LinkedList<int>();
  readonly Dictionary<int, LinkedListNode<int>> map = new Dictionary<int, LinkedListNode<int>>();
  public int Count { get { return map.Count; } }
  public bool Contains(int v) { return map.ContainsKey(v); }
  public void Add(int v) { if (!map.ContainsKey(v)) map[v] = list.AddLast(v); }
  public void Remove(int v) { LinkedListNode<int> n; if (map.TryGetValue(v, out n)) { list.Remove(n); map.Remove(v); } }
  public void Clear() { list.Clear(); map.Clear(); }
  // [...set]: снимок в порядке вставки
  public int[] ToArray() { var a = new int[map.Count]; list.CopyTo(a, 0); return a; }
}

// Состояние стихий в мире (в JS эти поля дописывает env.js).
public sealed partial class World {
  public List<Trap> Traps = new List<Trap>();
  public OMap<bool> Tips;              // какие подсказки уже показаны; null — ещё ни одной (w.tips)
  // w.surf — поверхность каждого тайла: 1 трава, 2 огонь, 3 пепел, 4 лужа, 5 лужа под током; null — карта не процедурная
  public byte[] Surf;
  public float[] SurfT;                // Float32Array: сколько ещё гореть / быть под током
  public OrderedIntSet SurfOn;         // горящие тайлы и тайлы под током
  public List<int> SurfDirty;          // изменения для гостей кооператива
  public double PuddleN, SurfTick, SurfHeroT, RainT;
  public double EnvT;
  public bool LavaTip, ThornTip;
  public double? StrikeT;              // до удара стихии; null — ещё не заводился (undefined)
}

public static partial class Env {
  public const int S_GRASS = 1, S_FIRE = 2, S_ASH = 3, S_PUDDLE = 4, S_SHOCK = 5;
  const double FIRE_T = 3.2, SHOCK_T = 1.2;
  const int MAX_PUDDLES = 90;

  public static int GroundAt(NavGrid nav, double x, double y) {
    var P = nav.Proc; if (P == null || P.Ground == null) return 0;
    double tx = Math.Floor(x / P.T), ty = Math.Floor(y / P.T);
    return tx < 0 || ty < 0 || tx >= P.Tw || ty >= P.Th ? 0 : P.Ground[(int)ty * P.Tw + (int)tx];
  }

  // Ловушки уровня → объекты мира: координаты, фаза цикла, кто уже задет в этом срабатывании.
  public static void InitTraps(World w) {
    var P = w.Nav.Proc; w.Traps = new List<Trap>();
    if (P == null || P.Traps == null) return;
    foreach (var t in P.Traps) w.Traps.Add(new Trap { X = (t.Tx + 0.5) * P.T, Y = (t.Ty + 0.5) * P.T, State = "down", Kind = t.Kind, Tx = t.Tx, Ty = t.Ty, Dx = t.Dx, Dy = t.Dy, Room = t.Room, Ph = t.Ph });
  }
  static void Tip(World w, string key, string text) {
    if (w.Tips == null) w.Tips = new OMap<bool>();
    if (!w.Tips[key]) { w.Tips[key] = true; w.Emit("msg", new GameEvent { Text = text }); }
  }

  // ---------- стихийное окружение ----------
  // Огонь бежит по траве и оставляет пепел, поджигает ящики и бочки; вода гасит огонь, огонь сушит лужу паром;
  // молния по воде (лужа или вода пола) бьёт током всех, кто в ней стоит; ливень заливает пол лужами, зной сушит.
  public static void InitSurfaces(World w) {
    var P = w.Nav.Proc;
    w.Surf = P != null && P.Grass != null ? (byte[])P.Grass.Clone() : P != null && P.Tw != 0 ? new byte[P.Tw * P.Th] : null;
    if (w.Surf == null) return;
    w.SurfT = new float[w.Surf.Length];
    w.SurfOn = new OrderedIntSet();    // горящие тайлы и тайлы под током
    w.SurfDirty = new List<int>();     // изменения для гостей кооператива
    w.PuddleN = 0; w.SurfTick = 0; w.SurfHeroT = 0; w.RainT = 0;
  }
  public static int TileOf(World w, double x, double y) {
    var P = w.Nav.Proc;
    double tx = Math.Floor(x / P.T), ty = Math.Floor(y / P.T);
    return tx < 0 || ty < 0 || tx >= P.Tw || ty >= P.Th ? -1 : (int)ty * P.Tw + (int)tx;
  }
  static void CenterOf(World w, int i, out double x, out double y) {
    var P = w.Nav.Proc;
    x = (i % P.Tw + 0.5) * P.T; y = (Math.Floor((double)i / P.Tw) + 0.5) * P.T;
  }
  // налитые лужи (не вода пола)
  static bool Pool(World w, int i, int v) { return (v == S_PUDDLE || v == S_SHOCK) && w.Nav.Proc.Ground[i] != ProcGen.G_WATER; }
  static void SetSurf(World w, int i, int s, double t = 0) {
    if (Pool(w, i, w.Surf[i]) != Pool(w, i, s)) w.PuddleN += Pool(w, i, s) ? 1 : -1;
    w.Surf[i] = (byte)s; w.SurfT[i] = (float)t;
    if (s == S_FIRE || s == S_SHOCK) w.SurfOn.Add(i); else w.SurfOn.Remove(i);
    if (w.CoopHost != null) w.SurfDirty.Add(i);
  }
  // За краем массива в JS читается undefined: такой тайл — не вода.
  static bool IsWater(World w, int i) { return i >= 0 && i < w.Surf.Length && (w.Surf[i] == S_PUDDLE || w.Surf[i] == S_SHOCK || w.Nav.Proc.Ground[i] == ProcGen.G_WATER); }
  static bool Rainy(World w) { return w.Weather == "rain" || w.Weather == "storm"; }
  // огонь: трава загорается, лужа испаряется
  public static void Ignite(World w, int i, bool force = false) {
    if (i < 0 || i >= w.Surf.Length) return;
    int s = w.Surf[i];
    if (s == S_GRASS || (force && (s == 0 || s == S_ASH) && !IsWater(w, i))) {
      SetSurf(w, i, S_FIRE, (Rainy(w) ? 0.55 : 1) * (force && s != S_GRASS ? 1.6 : FIRE_T));
      double x, y; CenterOf(w, i, out x, out y);
      if (U.Dist(x, y, w.Player.X, w.Player.Y) < 260) Tip(w, "grassfire", T("Трава горит — огонь бежит по ней!"));
    } else if (s == S_PUDDLE) { SetSurf(w, i, 0); Steam(w, i); }
  }
  // вода: огонь гаснет, на пустом полу — лужа. chance: null — наверняка (ГСЧ всё равно расходуется, как в JS).
  public static void Soak(World w, int i, double? chance = null) {
    if (i < 0 || i >= w.Surf.Length) return;
    int s = w.Surf[i];
    if (s == S_FIRE) { SetSurf(w, i, S_ASH); Steam(w, i); }
    else if ((s == 0 || s == S_ASH) && w.PuddleN < MAX_PUDDLES && w.Nav.Proc.Ground[i] == 0 && FloorTile(w, i) && w.Rng.Chance(chance.HasValue ? chance.Value : 1)) SetSurf(w, i, S_PUDDLE);
  }
  static bool FloorTile(World w, int i) { double x, y; CenterOf(w, i, out x, out y); return w.Nav.IsWalk(x, y); }
  static void Steam(World w, int i) {
    double x, y; CenterOf(w, i, out x, out y);
    w.Emit("fx", new GameEvent { Kind = "poof", X = x, Y = y - 6, Color = "#e8f4ff" });
    w.Emit("sfx", new GameEvent { Name = "steam" });
  }
  // молния по воде: ток по всей связанной воде (до 48 тайлов)
  public static void Electrify(World w, int i) {
    if (!IsWater(w, i) || w.Surf[i] == S_SHOCK) return;
    var P = w.Nav.Proc; int tw = P.Tw;
    var seen = new HashSet<int> { i };
    var order = new List<int> { i };   // порядок вставки в seen — в нём тайлы встают под ток
    int head = 0;
    while (head < order.Count && seen.Count < 48) {
      int k = order[head++];
      for (int d = 0; d < 4; d++) {
        int n = d == 0 ? k - 1 : d == 1 ? k + 1 : d == 2 ? k - tw : k + tw;
        if (n < 0 || n >= w.Surf.Length || seen.Contains(n) || Math.Abs((n % tw) - (k % tw)) > 1 || !IsWater(w, n)) continue;
        seen.Add(n); order.Add(n);
      }
    }
    foreach (int k in order) SetSurf(w, k, S_SHOCK, SHOCK_T);
    double x, y; CenterOf(w, i, out x, out y);
    w.Emit("fx", new GameEvent { Kind = "spark", X = x, Y = y - 4, Color = "#9fe8ff" });
    w.Emit("sfx", new GameEvent { Name = "zap" });
    if (U.Dist(x, y, w.Player.X, w.Player.Y) < 300) Tip(w, "shock", T("Молния по воде — ток бьёт всех, кто стоит в луже!"));
  }
  // Удар стихией по точке (попадание по врагу, по герою, разряд грозы).
  public static void OnElement(World w, double x, double y, string el) {
    if (w.Surf == null || string.IsNullOrEmpty(el)) return;
    int i = TileOf(w, x, y);
    if (i < 0) return;
    if (el == "fire" || el == "dragon" || el == "demonic") { if (w.Surf[i] == S_GRASS && w.Rng.Chance(0.5)) Ignite(w, i); }
    else if (el == "water") Soak(w, i, 0.35);
    else if (el == "lightning") Electrify(w, i);
  }
  // Огонь у дерева: ящик загорается и через 1,2 с ломается, взрывная бочка взрывается.
  public static void BurnWood(World w, Breakable b) {
    if (b.Dead || b.BurnT > 0) return;
    if (b.Mat == "wood") { b.BurnT = 1.2; Ignite(w, b.Ty * w.Nav.Proc.Tw + b.Tx, true); }
    else if (b.Type == "xbarrel") w.HitBreakable(b, 1);
  }
  static void UpdateSurfaces(World w, double dt, double floor, double lvl) {
    if (w.Surf == null) return;
    var P = w.Nav.Proc; int tw = P.Tw;
    double spread = (Rainy(w) ? 0.8 : w.Weather == "heat" ? 3.4 : 2.4) * dt;
    foreach (int i in w.SurfOn.ToArray()) {
      // (w.surfT[i] -= dt): в массив ложится float, а сравнивается несокращённая разность
      double left = w.SurfT[i] - dt; w.SurfT[i] = (float)left;
      if (left <= 0) { SetSurf(w, i, w.Surf[i] == S_FIRE ? S_ASH : P.Ground[i] == ProcGen.G_WATER ? 0 : S_PUDDLE); continue; }
      if (w.Surf[i] != S_FIRE) continue;
      // огонь бежит по траве; дерево рядом загорается
      if (w.Rng.Next() < spread) {
        int r = w.Rng.Int(0, 3), n = r == 0 ? i - 1 : r == 1 ? i + 1 : r == 2 ? i - tw : i + tw;
        if (n >= 0 && n < w.Surf.Length && Math.Abs((n % tw) - (i % tw)) <= 1 && w.Surf[n] == S_GRASS) Ignite(w, n);
      }
      if (w.BkGrid.Count != 0) for (int d = 0; d < 5; d++) {
        int n = d == 0 ? i : d == 1 ? i - 1 : d == 2 ? i + 1 : d == 3 ? i - tw : i + tw;
        Breakable b; if (w.BkGrid.TryGetValue(n, out b) && b != null) BurnWood(w, b);
      }
    }
    var bl = w.Breakables;
    for (int bi = 0; bi < bl.Count; bi++) { var b = bl[bi]; if (b.BurnT > 0 && !b.Dead && (b.BurnT -= dt) <= 0) { w.HitBreakable(b, 99); Ignite(w, b.Ty * tw + b.Tx); } }
    if ((w.SurfTick -= dt) > 0) return;
    w.SurfTick = 0.25;
    // враги: огонь поджигает, ток бьёт и оглушает, вода делает мокрыми (молния сильнее, горение гаснет)
    var en = w.Enemies;
    for (int ei = 0; ei < en.Count; ei++) {
      var e = en[ei];
      if (e.Dead || U.Truthy(e.SpawnT)) continue;
      int i = TileOf(w, e.X, e.Y); if (i < 0) continue;
      int s = w.Surf[i]; var st = e.Status;
      if (s == S_FIRE) { st.Burn = 3; st.BurnStacks = Math.Min(3, st.BurnStacks + 1); st.BurnDps = Math.Max(st.BurnDps, e.MaxHp * (e.IsBoss ? 0.006 : 0.025)); st.Wet = 0; }
      else if (s == S_SHOCK) { w.TrueDamage(e, e.MaxHp * (e.IsBoss ? 0.006 : 0.035)); if (!e.IsBoss) st.Stun = Math.Max(st.Stun, 0.3); w.Emit("fx", new GameEvent { Kind = "spark", X = e.X, Y = e.Y - 10, Color = "#9fe8ff" }); }
      else if (IsWater(w, i)) { st.Wet = Math.Max(st.Wet, 1.2); st.Burn = 0; }
      if (s == S_GRASS && st.Burn > 0 && w.Rng.Chance(0.12)) Ignite(w, i);   // горящий враг поджигает траву под собой
    }
    // огненные и водяные пятна (удары, взрывы, следы маунтов, приёмы врагов) — на тайлы под собой
    var hz = w.Hazards;
    for (int zi = 0; zi < hz.Count; zi++) {
      var z = hz[zi];
      if (z.T > 0 || z.Shape == null || z.Shape.Kind != ShapeKind.Circle) continue;
      bool fire = z.Color == "fire" || z.El == "fire", water = z.Color == "blue" || z.El == "water";
      if (!fire && !water) continue;
      double R = z.Shape.R * 0.75, TT = P.T;
      for (double ty = Math.Floor((z.Shape.Y - R) / TT); ty <= Math.Floor((z.Shape.Y + R) / TT); ty++) for (double tx = Math.Floor((z.Shape.X - R) / TT); tx <= Math.Floor((z.Shape.X + R) / TT); tx++) {
        if (tx < 0 || ty < 0 || tx >= tw || ty >= P.Th || U.Dist((tx + 0.5) * TT, (ty + 0.5) * TT, z.Shape.X, z.Shape.Y) > R + TT * 0.5) continue;
        int i = (int)ty * tw + (int)tx;
        if (fire) Ignite(w, i); else Soak(w, i, 0.15);
      }
    }
    // герои: огонь и ток ранят (как лава — не чаще раза в 0,5 с), горящий герой поджигает траву
    if ((w.SurfHeroT -= 0.25) <= 0) {
      w.SurfHeroT = 0.5;
      var hs = w.Heroes;
      for (int hi = 0; hi < hs.Count; hi++) {
        var h = hs[hi];
        if (h.Down || h.Dash != null || (h.Mount != null && h.Mount.Def.Hover)) continue;
        int i = TileOf(w, h.X, h.Y); if (i < 0) continue;
        int s = w.Surf[i]; double k = 1 + 0.08 * (lvl - 1);
        if (s == S_FIRE) w.DamageHero(h, (2 + floor * 2) * k, new DamageSrc { El = "fire", Persist = true });
        else if (s == S_SHOCK) w.DamageHero(h, (3 + floor * 2) * k, new DamageSrc { El = "lightning", Persist = true });
        else if (s == S_GRASS && h.Status.Burn > 0 && w.Rng.Chance(0.25)) Ignite(w, i);
      }
    }
    // ливень: в комнате героя растут лужи; зной сушит лужи
    double[] rect = RoomRect(w);
    if (Rainy(w) && rect != null && (w.RainT -= 0.25) <= 0) {
      w.RainT = w.Weather == "storm" ? 0.6 : 0.9;
      double TT = P.T; var r = rect;
      for (int a = 0; a < 6; a++) {
        int tx = w.Rng.Int((int)Math.Floor(r[0] / TT) + 1, (int)Math.Floor(r[2] / TT) - 2), ty = w.Rng.Int((int)Math.Floor(r[1] / TT) + 1, (int)Math.Floor(r[3] / TT) - 2), i = ty * tw + tx;
        if (i < 0 || i >= w.Surf.Length) continue;
        bool near = SurfIs(w, i - 1, S_PUDDLE) || SurfIs(w, i + 1, S_PUDDLE) || SurfIs(w, i - tw, S_PUDDLE) || SurfIs(w, i + tw, S_PUDDLE);
        if (!near && w.Rng.Chance(0.6)) continue;   // лужи растут от уже налитых
        Soak(w, i, 1);
        if (U.Dist((tx + 0.5) * TT, (ty + 0.5) * TT, w.Player.X, w.Player.Y) < 300) Tip(w, "puddles", T("Ливень заливает пол лужами — молния бьёт по воде"));
        break;
      }
    } else if (w.Weather == "heat" && w.PuddleN > 0 && w.Rng.Chance(0.08)) {
      for (int a = 0; a < 40; a++) { int i = w.Rng.Int(0, w.Surf.Length - 1); if (w.Surf[i] == S_PUDDLE) { SetSurf(w, i, 0); Steam(w, i); break; } }
    }
  }
  static bool SurfIs(World w, int n, int s) { return n >= 0 && n < w.Surf.Length && w.Surf[n] == s; }
  // room = w.dungeon && (w.dungeon.active || w.dungeon.current); room && room.rect
  static double[] RoomRect(World w) {
    var dg = w.Dungeon;
    if (dg == null) return null;
    if (dg.Active != null) return dg.Active.Rect;
    return dg.Current != null ? dg.Current.Rect : null;
  }

  // Шипы: 2 с внизу, 0,3 с показываются кончики, 0,9 с выдвинуты. Струя: 2,6 с тихо, 0,35 с разогрев, 0,65 с огонь.
  static readonly double[] SPIKE = { 2.0, 2.3, 3.2 }, VENT = { 2.6, 2.95, 3.6 };
  static void UpdateTraps(World w, double dt, double floor, double lvl) {
    double TT = w.Nav.Proc.T; var p = w.Player;
    var ents = new List<Body>();
    foreach (var h in w.Heroes) if (!h.Down) ents.Add(h);
    foreach (var e in w.Enemies) if (!e.Dead && !U.Truthy(e.SpawnT)) ents.Add(e);
    var traps = w.Traps;
    for (int ti = 0; ti < traps.Count; ti++) {
      var t = traps[ti];
      bool near = U.Dist(p.X, p.Y, t.X, t.Y) < 150;
      if (t.Kind == "spikes") {
        double ph = (w.Time + t.Ph) % SPIKE[2];
        string st = ph < SPIKE[0] ? "down" : ph < SPIKE[1] ? "rise" : "up";
        if (st != t.State) { t.State = st; if (st == "up") { t.Hit.Clear(); if (near) w.Emit("sfx", new GameEvent { Name = "spike" }); } }
        if (st != "up") continue;
        if (near) Tip(w, "spikes", T("Шипы выдвигаются по очереди — ловите ритм"));
        foreach (var e in ents) {
          if (t.Hit.Contains(e) || Math.Abs(e.X - t.X) > TT * 0.45 + e.R * 0.5 || Math.Abs(e.Y - t.Y) > TT * 0.45 + e.R * 0.3) continue;
          t.Hit.Add(e);
          if (e.Kind == "player") { var h = (Hero)e; if (h.Dash == null && !(h.Mount != null && h.Mount.Def.Hover)) w.DamageHero(h, (4 + floor * 3) * (1 + 0.08 * (lvl - 1)), null); }
          else { var en = (Enemy)e; w.TrueDamage(en, en.MaxHp * (en.IsBoss ? 0.01 : 0.08)); }
        }
      } else if (t.Kind == "vent") {
        double ph = (w.Time + t.Ph) % VENT[2];
        string st = ph < VENT[0] ? "down" : ph < VENT[1] ? "warm" : "fire";
        if (st != t.State) { t.State = st; if (st == "fire") { t.Hit.Clear(); if (near) w.Emit("sfx", new GameEvent { Name = "flame" }); } }
        if (st != "fire") continue;
        if (near) Tip(w, "vent", T("Огненные струи бьют от стен — пережидайте"));
        var shape = Shape.Line(t.X - t.Dx * TT * 0.4, t.Y - t.Dy * TT * 0.4, U.Atan2(t.Dy, t.Dx), TT * 3.6, TT * 0.8);
        if (w.Surf != null) for (int k = 0; k < 4; k++) Ignite(w, TileOf(w, t.X + t.Dx * TT * k, t.Y + t.Dy * TT * k));
        foreach (var e in ents) {
          if (t.Hit.Contains(e) || !Combat.InShape(shape, e.X, e.Y - 6, e.R * 0.5)) continue;
          t.Hit.Add(e);
          if (e.Kind == "player") { var h = (Hero)e; if (h.Dash == null) w.DamageHero(h, (5 + floor * 3) * (1 + 0.08 * (lvl - 1)), new DamageSrc { El = "fire" }); }
          else {
            var en = (Enemy)e;
            w.TrueDamage(en, en.MaxHp * (en.IsBoss ? 0.015 : 0.1));
            if (!en.Dead) { en.Status.Burn = 3; en.Status.BurnStacks = Math.Min(3, en.Status.BurnStacks + 1); en.Status.BurnDps = Math.Max(en.Status.BurnDps, en.MaxHp * 0.02); }
          }
        }
      }
    }
  }
  // Конвейеры сносят героев и врагов (кроме боссов) по ходу ленты.
  static readonly int[][] CONV = { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } };
  static void Conveyors(World w, double dt) {
    var all = new List<Body>(w.Heroes.Count + w.Enemies.Count);
    foreach (var h in w.Heroes) all.Add(h);
    foreach (var e in w.Enemies) all.Add(e);
    foreach (var e in all) {
      var hero = e as Hero; var en = e as Enemy;
      if (e.Down || e.Dead || (en != null && en.IsBoss) || (hero != null && (hero.Dash != null || (hero.Mount != null && hero.Mount.Def.Hover)))) continue;
      int g = GroundAt(w.Nav, e.X, e.Y);
      if (g < ProcGen.G_CONV || g > ProcGen.G_CONV + 3) continue;
      var d = CONV[g - ProcGen.G_CONV];
      w.Nav.Move(e, d[0] * 62 * dt, d[1] * 62 * dt);
      if (e == w.Player) Tip(w, "conv", T("Конвейер сносит в сторону"));
    }
  }

  public static void Update(World w, double dt) {
    var P = w.Nav.Proc;
    if (P == null || P.Kind != "dungeon" || w.Dungeon == null) return;
    double floor = w.Level != null ? w.Level.Floor : 1, lvl = w.Level != null ? w.Level.Lvl : 1;
    if (w.Traps != null && w.Traps.Count != 0) UpdateTraps(w, dt, floor, lvl);
    Conveyors(w, dt);
    UpdateSurfaces(w, dt, floor, lvl);
    // поверхности под ногами героев
    w.EnvT = w.EnvT - dt;
    if (w.EnvT <= 0) {
      w.EnvT = 0.4;
      var hs = w.Heroes;
      for (int hi = 0; hi < hs.Count; hi++) {
        var h = hs[hi];
        if (h.Down || h.Dash != null || (h.Mount != null && h.Mount.Def.Hover)) continue;   // парящий маунт не касается пола
        int g = GroundAt(w.Nav, h.X, h.Y);
        if (g == ProcGen.G_LAVA) {
          w.DamageHero(h, (3 + floor * 2) * (1 + 0.08 * (lvl - 1)), null);
          w.Emit("fx", new GameEvent { Kind = "spark", X = h.X, Y = h.Y - 4, Color = "#ff8a3b" });
          if (!h.IsCompanion && !w.LavaTip) { w.LavaTip = true; w.Emit("msg", new GameEvent { Text = T("Лава обжигает — обходите её!") }); }
        } else if (g == ProcGen.G_THORN) {
          h.Status.Slow = 0.5;
          if (!h.IsCompanion && !w.ThornTip) { w.ThornTip = true; w.Emit("msg", new GameEvent { Text = T("Шипы замедляют шаг") }); }
        } else if (g == ProcGen.G_POISON) {
          w.HeroStatus(h, "toxin", 0.6);
          if (!h.IsCompanion) Tip(w, "poison", T("Ядовитая лужа отравляет"));
        } else if (g == ProcGen.G_ICE && !h.IsCompanion) Tip(w, "ice", T("Лёд — скользко!"));
      }
      // лава, яд и шипы действуют и на врагов: их можно заманить
      var en = w.Enemies;
      for (int ei = 0; ei < en.Count; ei++) {
        var e = en[ei];
        if (e.Dead || U.Truthy(e.SpawnT) || e.IsBoss) continue;
        int g = GroundAt(w.Nav, e.X, e.Y);
        if (g == ProcGen.G_LAVA) { w.TrueDamage(e, e.MaxHp * 0.05); w.Emit("fx", new GameEvent { Kind = "spark", X = e.X, Y = e.Y - 4, Color = "#ff8a3b" }); }
        else if (g == ProcGen.G_POISON) { var s = e.Status; s.Toxin = 3; s.ToxinStacks = Math.Min(3, s.ToxinStacks + 1); s.ToxinDps = Math.Max(s.ToxinDps, e.MaxHp * 0.015); }
        else if (g == ProcGen.G_THORN) { e.Status.Slow = 0.6; e.Status.SlowPct = 0.3; }
      }
    }
    // удары стихии во время боя
    var env = P.Env; var room = w.Dungeon.Active;
    if (env == null || string.IsNullOrEmpty(env.Hazard) || room == null) { w.StrikeT = 2.5; return; }
    w.StrikeT = (w.StrikeT.HasValue ? w.StrikeT.Value : 2.5) - dt;
    if (w.StrikeT > 0) return;
    bool storm = env.Hazard == "storm";
    var rods = storm ? env.Rods.FindAll((r) => r.Room == room.Id) : new List<ProcRod>();
    if (storm && rods.Count == 0) { w.StrikeT = 2; return; }
    w.StrikeT = (storm ? 3.6 : 4.2) - Math.Min(1.2, rods.Count * 0.3) + w.Rng.Next() * 1.4;
    var heroes = w.AliveHeroes(); if (heroes.Count == 0) return;
    var hh = w.Rng.Pick(heroes);
    double x = hh.X + hh.Vx * 0.5 + (w.Rng.Next() - 0.5) * 40, y = hh.Y + hh.Vy * 0.5 + (w.Rng.Next() - 0.5) * 30;
    double rr = storm ? 34 : 40, dmg = (6 + floor * 3) * (1 + 0.1 * (lvl - 1)), wind = 1.0;
    w.AddHazard(new Hazard {
      Owner = "env", Shape = Shape.Circle(x, y, rr), T = wind, Active = 0.2, Dmg = dmg, Color = storm ? "red" : "purple",
      OnFire = (z) => {
        if (storm) {
          OnElement(w, x, y, "lightning");   // разряд в воду — ток по всей луже
          var rod = w.Rng.Pick(rods);
          w.Emit("fx", new GameEvent { Kind = "bolt", X1 = rod.X, Y1 = rod.Y - 40, X2 = x, Y2 = y });
          w.Emit("sfx", new GameEvent { Name = "thunder" });
        } else {
          w.Emit("fx", new GameEvent { Kind = "starfall", X = x, Y = y });
          w.Emit("sfx", new GameEvent { Name = "starfall" });
        }
        w.Emit("fx", new GameEvent { Kind = "quake", X = x, Y = y, R = rr, Color = storm ? "#fff59a" : "#d9b8ff" });
        w.Emit("shake", new GameEvent { Power = 2 });
      },
    });
  }
}

}
