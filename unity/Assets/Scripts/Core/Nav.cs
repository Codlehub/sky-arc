// Навигационная сетка карты: проходимость, запас до стены (clearance), движение со скольжением,
// поле потока для монстров, безопасные точки спавна/лута (порт src/core/nav.js).
// Мировые координаты = пиксели исходной картинки карты, умноженные на scale.
using System;
using System.Collections.Generic;

namespace SkyArc.Core {

// Комната карты. У процедурных карт (ProcGen) заданы ещё тип, прямоугольник (мировые px), клетка сетки комнат, связи и двери.
public sealed partial class NavRoom {
  public string Id;
  public double X, Y, R, SpawnCells;
  public string Type;
  public double[] Rect;
  public int Gx, Gy;
  public List<string> Links;
  public List<ProcDoor> Doors;
}
public sealed partial class NavDoor { public List<int> Cells; public double X, Y; }

// Пол комнаты: маска клеток, список клеток, двери и расстояние от дверей.
public sealed partial class RoomRegion {
  public byte[] Region;
  public List<int> Cells;
  public List<NavDoor> Doors;
  public short[] DoorDist;
  public int MaxDoorDist;
}

public sealed partial class NavGrid {
  public readonly double Scale;
  public readonly string Map;
  public readonly int W, H;
  public readonly double Cell, PxW, PxH;
  public readonly List<NavRoom> Rooms = new List<NavRoom>();
  public readonly OMap<double[]> Points = new OMap<double[]>();
  public readonly double[] Start;
  public readonly byte[] Walk;
  public readonly float[] Clr;        // как Float32Array в JS: значения округляются до float
  public readonly ProcInfo Proc;      // процедурная карта (ProcGen): тайлы и декор для отрисовки; у нарисованных карт — null
  public readonly List<double[]> HeroSpots = new List<double[]>();
  public readonly List<double[]> Plots = new List<double[]>();   // грядки сада в лобби
  // (x, y, r) -> true, если круг заблокирован барьером комнаты или целым ящиком (nav.extraBlock в JS).
  public Func<double, double, double, bool> ExtraBlockR;
  public byte[] Reach;                // клетки, достижимые героем от старта
  public byte[] LocalReach;
  public byte[] DynD;                 // расстояние (px, до 255) до ближайшего целого ящика или бочки (world.updateDyn); null — предметов нет

  readonly Func<double, double, bool> isReachFn;

  // json — в пикселях картинки карты; мир крупнее в scale раз (персонажи заметно меньше дорог и комнат).
  public NavGrid(NavJson json) {
    double S = Scale = U.Or(json.Scale, 1);
    Map = json.Map;
    W = json.W; H = json.H; Cell = json.Cell * S;
    PxW = U.Or(json.ImgW, json.W * json.Cell) * S;
    PxH = U.Or(json.ImgH, json.H * json.Cell) * S;
    foreach (var r in json.Rooms) Rooms.Add(new NavRoom { Id = r.Id, X = r.X * S, Y = r.Y * S, R = r.R * S, SpawnCells = r.SpawnCells });
    foreach (var kv in json.Points) Points[kv.Key] = new[] { kv.Value[0] * S, kv.Value[1] * S };
    Start = new[] { json.Start[0] * S, json.Start[1] * S };
    Walk = json.Walk;
    if (json.ClrCache == null) json.ClrCache = ComputeClearance(Walk, W, H, Cell);
    Clr = json.ClrCache;
    isReachFn = IsReach;
  }
  // Процедурная карта (ProcGen.Dungeon / ProcGen.Lobby): тот же формат плюс разметка proc, постаменты героев и грядки.
  public NavGrid(ProcMap json) {
    double S = Scale = U.Or(json.Scale, 1);
    Map = json.Map;
    W = json.W; H = json.H; Cell = json.Cell * S;
    PxW = U.Or(json.ImgW, json.W * json.Cell) * S;
    PxH = U.Or(json.ImgH, json.H * json.Cell) * S;
    if (json.Rooms != null) foreach (var r in json.Rooms) Rooms.Add(new NavRoom { Id = r.Id, Type = r.Type, X = r.X * S, Y = r.Y * S, R = r.R * S, Rect = r.Rect, Gx = r.Gx, Gy = r.Gy, Links = r.Links, Doors = r.Doors });
    if (json.Points != null) foreach (var kv in json.Points) Points[kv.Key] = new[] { kv.Value[0] * S, kv.Value[1] * S };
    Start = new[] { json.Start[0] * S, json.Start[1] * S };
    Walk = new byte[W * H];
    Proc = json.Proc;
    if (json.HeroSpots != null) HeroSpots = json.HeroSpots;
    if (json.Plots != null) Plots = json.Plots;
    Array.Copy(json.WalkArr, Walk, Walk.Length);
    Clr = ComputeClearance(Walk, W, H, Cell);
    isReachFn = IsReach;
  }

  // Chamfer 3-4: расстояние (px) от центра клетки до ближайшей непроходимой клетки. Край карты — стена.
  static float[] ComputeClearance(byte[] walk, int w, int h, double cell) {
    const float INF = 1e9f;
    var d = new float[w * h];
    for (int i = 0; i < w * h; i++) d[i] = walk[i] != 0 ? INF : 0;
    Func<int, int, double> get = (x, y) => x < 0 || y < 0 || x >= w || y >= h ? 0 : d[y * w + x];
    for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) {
      int i = y * w + x; if (d[i] == 0) continue;
      d[i] = (float)Math.Min(Math.Min(Math.Min(Math.Min((double)d[i], get(x - 1, y) + 3), get(x, y - 1) + 3), get(x - 1, y - 1) + 4), get(x + 1, y - 1) + 4);
    }
    for (int y = h - 1; y >= 0; y--) for (int x = w - 1; x >= 0; x--) {
      int i = y * w + x; if (d[i] == 0) continue;
      d[i] = (float)Math.Min(Math.Min(Math.Min(Math.Min((double)d[i], get(x + 1, y) + 3), get(x, y + 1) + 3), get(x + 1, y + 1) + 4), get(x - 1, y + 1) + 4);
    }
    for (int i = 0; i < w * h; i++) d[i] = (float)((double)d[i] / 3 * cell);
    return d;
  }

  // NaN и выход за int дают -1: такая клетка вне карты (приведение NaN к int на ARM отличается от x86).
  public int Cx(double x) { double f = Math.Floor(x / Cell); return f >= 0 && f < int.MaxValue ? (int)f : -1; }
  public int Cy(double y) { double f = Math.Floor(y / Cell); return f >= 0 && f < int.MaxValue ? (int)f : -1; }
  public bool Inside(int cx, int cy) { return cx >= 0 && cy >= 0 && cx < W && cy < H; }
  public bool IsWalk(double x, double y) {
    int cx = Cx(x), cy = Cy(y);
    return Inside(cx, cy) && Walk[cy * W + cx] == 1;
  }
  public double ClearAt(double x, double y) {
    int cx = Cx(x), cy = Cy(y);
    return Inside(cx, cy) ? Clr[cy * W + cx] : 0;
  }
  // Может ли круг радиуса r стоять в точке (тот же критерий, что в tools/build_nav.py).
  public bool Free(double x, double y, double r) {
    if (ClearAt(x, y) < r) return false;
    if (ExtraBlocked(x, y, r)) return false;
    return true;
  }
  // nav.extraBlock && nav.extraBlock(x, y, r): барьер задан и закрывает точку.
  public bool ExtraBlocked(double x, double y, double r) {
    if (ExtraBlockR != null && ExtraBlockR(x, y, r)) return true;
    return false;
  }

  // Движение круга на (dx,dy) со скольжением вдоль стен: прямо → по осям → с поворотом до ±80°.
  // Благодаря поворотам герой плавно «обтекает» изгибы дороги и не застревает на углах.
  static readonly double[] ROT = { 0.35, -0.35, 0.7, -0.7, 1.05, -1.05, 1.4, -1.4 };
  public bool Move(Body ent, double dx, double dy) {
    double len = U.Hypot(dx, dy);
    if (len < 1e-6 || double.IsNaN(len)) return false;
    int steps = (int)Math.Max(1, Math.Ceiling(len / (Cell * 0.5)));
    double sx = dx / steps, sy = dy / steps;
    bool moved = false;
    for (int s = 0; s < steps; s++) {
      if (!Step(ent, sx, sy)) break;
      moved = true;
    }
    return moved;
  }
  // Герой (reachOnly) дополнительно ограничен проверенной зоной достижимости: не проскользнёт
  // по диагонали в карман, связанный с остальной картой только углом клетки.
  public bool FreeFor(Body ent, double x, double y) {
    return Free(x, y, ent.R) && (!ent.ReachOnly || IsReach(x, y));
  }
  public bool Step(Body ent, double dx, double dy) {
    double x = ent.X, y = ent.Y;
    if (!FreeFor(ent, x, y)) {        // вытолкнуть, если оказались в стене (например, после барьера)
      var p = NearestFree(x, y, ent.R, 8, ent.ReachOnly ? isReachFn : null);
      if (p != null) { ent.X = p[0]; ent.Y = p[1]; }
      return false;
    }
    // идёт начатый обход: пока впереди нет свободного пути, продолжаем манёвр, а не лезем обратно в выемку
    if (ent.Steer && ent.SteerSteps > 0) {
      ent.SteerSteps--;
      double L0 = U.Hypot(dx, dy);
      if (!ClearAhead(ent, x, y, dx / L0, dy / L0) && SteerMove(ent, dx, dy)) return true;
    }
    if (FreeFor(ent, x + dx, y + dy)) { ent.X += dx; ent.Y += dy; return true; }
    bool ax = Math.Abs(dx) >= Math.Abs(dy);
    double len = U.Hypot(dx, dy);
    for (int t = 0; t < 2; t++) {
      bool useX = (t == 0) == ax;
      double tx = useX ? dx : 0, ty = useX ? 0 : dy;
      if ((U.Truthy(tx) || U.Truthy(ty)) && U.Hypot(tx, ty) > 0.15 * len && FreeFor(ent, x + tx, y + ty)) {
        ent.X += tx; ent.Y += ty; return true;
      }
    }
    double a = U.Atan2(dy, dx), L = len;
    for (int i = 0; i < ROT.Length; i++) {
      double da = ROT[i], k = U.Cos(da);
      double nx = U.Cos(a + da) * L * k, ny = U.Sin(a + da) * L * k;
      if (FreeFor(ent, x + nx, y + ny)) { ent.X += nx; ent.Y += ny; return true; }
    }
    // Автообход: упёрлись в препятствие (колонна, кристалл, угол) — ищем, в какую сторону вбок
    // ближе всего освобождается путь вперёд, и соскальзываем туда. Сторона запоминается, чтобы не дёргаться.
    if (ent.Steer && SteerMove(ent, dx, dy)) { ent.SteerSteps = 40; return true; }
    return false;
  }

  // Свободен ли путь вперёд на ~60 px мира (а не только на один шаг).
  bool ClearAhead(Body ent, double x, double y, double ux, double uy) {
    double inc = Cell * 0.5;
    int n = (int)Math.Ceiling(60 / inc);
    for (int i = 1; i <= n; i++) if (!FreeFor(ent, x + ux * inc * i, y + uy * inc * i)) return false;
    return true;
  }
  int SteerProbe(Body ent, double ox, double oy, int sgn, double ux, double uy, double inc, int maxK) {
    double nx = -uy * sgn, ny = ux * sgn;
    for (int k = 1; k <= maxK; k++) {
      double px = ox + nx * inc * k, py = oy + ny * inc * k;
      if (!FreeFor(ent, px, py)) return -1;              // вбок упёрлись в стену
      if (ClearAhead(ent, px, py, ux, uy)) return k;
    }
    return -1;
  }
  // Автообход препятствия: ищем ближайший сдвиг вбок (при необходимости — после отступа назад, если стоим
  // в выемке «П»), откуда путь вперёд свободен; делаем один шаг этого манёвра. Сторона запоминается.
  bool SteerMove(Body ent, double dx, double dy) {
    double x = ent.X, y = ent.Y, L = U.Hypot(dx, dy);
    double ux = dx / L, uy = dy / L, inc = Cell * 0.5;
    int maxK = (int)Math.Ceiling(320 / inc), maxB = (int)Math.Ceiling(80 / inc);
    bool found = false; int bestCost = 0, bestB = 0, bestSgn = 0;
    for (int b = 0; b <= maxB; b++) {
      double ox = x - ux * inc * b, oy = y - uy * inc * b;
      if (b > 0 && !FreeFor(ent, ox, oy)) break;         // назад тоже стена
      for (int si = 0; si < 2; si++) {
        int sgn = si == 0 ? 1 : -1;
        int k = SteerProbe(ent, ox, oy, sgn, ux, uy, inc, maxK);
        if (k < 0) continue;
        int cost = k + b * 2;
        if (sgn == ent.SteerSide) cost -= 3;             // держимся выбранной стороны
        if (!found || cost < bestCost) { found = true; bestCost = cost; bestB = b; bestSgn = sgn; }
      }
      if (found && bestB <= b) break;
    }
    if (!found) return false;
    ent.SteerSide = bestSgn;
    double sx = bestB > 0 ? -ux * L : -uy * bestSgn * L, sy = bestB > 0 ? -uy * L : ux * bestSgn * L;
    if (FreeFor(ent, x + sx, y + sy)) { ent.X += sx; ent.Y += sy; return true; }
    return false;
  }

  static readonly int[] DX4 = { 1, -1, 0, 0 };
  static readonly int[] DY4 = { 0, 0, 1, -1 };

  // Ближайшая свободная точка (BFS по клеткам) в пределах maxCells клеток; опционально — фильтр. null — не нашли.
  public double[] NearestFree(double x, double y, double r, int maxCells, Func<double, double, bool> filter = null) {
    return NearestFreeCore(x, y, r, maxCells, filter, null);
  }
  // То же, но фильтр видит и клетку: (px, py, cx, cy). Отдельное имя — чтобы вызов с filter = null не был двусмысленным.
  public double[] NearestFreeCell(double x, double y, double r, int maxCells, Func<double, double, int, int, bool> filter) {
    return NearestFreeCore(x, y, r, maxCells, null, filter);
  }
  double[] NearestFreeCore(double x, double y, double r, int maxCells, Func<double, double, bool> filter, Func<double, double, int, int, bool> filterCell) {
    if (double.IsNaN(x) || double.IsNaN(y)) return null;
    int w = W;
    double cell = Cell;
    int sx = (int)U.Clamp(Cx(x), 0, w - 1), sy = (int)U.Clamp(Cy(y), 0, H - 1);
    var seen = new HashSet<int> { sy * w + sx };
    var q = new List<int> { sy * w + sx };
    for (int d = 0; d <= maxCells && q.Count > 0; d++) {
      bool have = false; double bx = 0, by = 0, bd = double.PositiveInfinity;
      for (int qi = 0; qi < q.Count; qi++) {
        int cx = q[qi] % w, cy = q[qi] / w;
        double px = cx * cell + cell / 2, py = cy * cell + cell / 2;
        if (Free(px, py, r) && (filter == null || filter(px, py)) && (filterCell == null || filterCell(px, py, cx, cy))) {
          double dd = U.Dist2(px, py, x, y);
          if (dd < bd) { bd = dd; bx = px; by = py; have = true; }
        }
      }
      if (have) return new[] { bx, by };
      var nq = new List<int>();
      for (int qi = 0; qi < q.Count; qi++) {
        int cx = q[qi] % w, cy = q[qi] / w;
        for (int o = 0; o < 4; o++) {
          int nx = cx + DX4[o], ny = cy + DY4[o];
          if (!Inside(nx, ny)) continue;
          int k = ny * w + nx;
          if (seen.Add(k)) nq.Add(k);
        }
      }
      q = nq;
    }
    return null;
  }

  // Клетки, куда герой реально может дойти от точки входа (с учётом ширины проходов).
  public byte[] ComputeReach(double x, double y, double r) {
    int w = W, h = H;
    var reach = new byte[w * h];
    var s = NearestFree(x, y, r, 40) ?? new[] { x, y };
    int sx = Cx(s[0]), sy = Cy(s[1]);
    var q = new Stack<int>();
    q.Push(sy * w + sx); reach[sy * w + sx] = 1;
    while (q.Count > 0) {
      int i = q.Pop(), cx = i % w, cy = i / w;
      for (int o = 0; o < 4; o++) {
        int nx = cx + DX4[o], ny = cy + DY4[o];
        if (!Inside(nx, ny)) continue;
        int k = ny * w + nx;
        if (reach[k] == 0 && Clr[k] >= r) { reach[k] = 1; q.Push(k); }
      }
    }
    Reach = reach;
    return reach;
  }
  public bool IsReach(double x, double y) {
    if (Reach == null) return true;
    int cx = Cx(x), cy = Cy(y);
    if (!Inside(cx, cy)) return false;
    int i = cy * W + cx;
    return Reach[i] == 1 && (LocalReach == null || LocalReach[i] == 1);
  }

  // Комната данжа: её пол — связная область проходимых клеток вокруг центра, ограниченная
  // стенами карты (и окружностью r×1.25 там, где стен нет). «Двери» — клетки сразу за краем области
  // на проходах наружу; при закрытой комнате они непроходимы. doorDist — расстояние (в клетках) от дверей.
  public RoomRegion ComputeRoomRegion(Body room) {
    int w = W, h = H, n = w * h;
    double cell = Cell, R = room.R * 1.8;
    Func<int, int, bool> inC = (cx, cy) => U.Dist(cx * cell + cell / 2, cy * cell + cell / 2, room.X, room.Y) <= R;
    Func<int, bool> okReach = (k) => Reach != null ? Reach[k] == 1 : Walk[k] == 1;
    var s = NearestFree(room.X, room.Y, 1, 30, (px, py) => okReach(Cy(py) * w + Cx(px))) ?? new[] { room.X, room.Y };
    int s0 = Cy(s[1]) * w + Cx(s[0]);
    // 1) порог ширины: «комната» — где запас до стены большой, проход — где он мал
    double c0 = 0;
    int rr = (int)Math.Ceiling(room.R * 0.5 / cell), scx = s0 % w, scy = s0 / w;
    for (int oy = -rr; oy <= rr; oy++) for (int ox = -rr; ox <= rr; ox++) {
      int nx = scx + ox, ny = scy + oy;
      if (nx >= 0 && ny >= 0 && nx < w && ny < h && okReach(ny * w + nx)) c0 = Math.Max(c0, Clr[ny * w + nx]);
    }
    double T = U.Clamp(c0 * 0.72, 2.5 * cell, 6 * cell);
    // 2) ядро: заливка по широким клеткам
    var core = new byte[n];
    int start = s0;
    if (Clr[start] < T) { // центр в узком месте — стартуем из самой широкой клетки рядом
      int best = -1;
      for (int oy = -rr; oy <= rr; oy++) for (int ox = -rr; ox <= rr; ox++) {
        int k = (scy + oy) * w + scx + ox;
        if (scx + ox >= 0 && scy + oy >= 0 && scx + ox < w && scy + oy < h && okReach(k) && (best < 0 || Clr[k] > Clr[best])) best = k;
      }
      if (best >= 0) start = best;
    }
    var st = new Stack<int>();
    st.Push(start); core[start] = 1;
    while (st.Count > 0) {
      int i = st.Pop(), cx = i % w, cy = i / w;
      for (int o = 0; o < 4; o++) {
        int nx = cx + DX4[o], ny = cy + DY4[o];
        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        int k = ny * w + nx;
        if (core[k] != 0 || !okReach(k) || Clr[k] < T || !inC(nx, ny)) continue;
        core[k] = 1; st.Push(k);
      }
    }
    // 3) расширение ядра до стен: + ceil(T/cell)+1 клеток по проходимому полу (двери встают в начале прохода)
    var region = new byte[n];
    int grow = (int)Math.Ceiling(T / cell) + 1;
    var front = new List<int>();
    for (int i = 0; i < n; i++) if (core[i] != 0) { region[i] = 1; front.Add(i); }
    for (int step = 0; step < grow; step++) {
      var nf = new List<int>();
      foreach (int i in front) {
        int cx = i % w, cy = i / w;
        for (int o = 0; o < 4; o++) {
          int nx = cx + DX4[o], ny = cy + DY4[o];
          if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
          int k = ny * w + nx;
          if (region[k] != 0 || !okReach(k) || !inC(nx, ny)) continue;
          region[k] = 1; nf.Add(k);
        }
      }
      front = nf;
    }
    // 4) закутки: участки пола снаружи зоны, которые никуда дальше не ведут (замкнуты внутри круга),
    //    присоединяются к комнате — тогда двери остаются только на настоящих выходах
    var seenO = new byte[n];
    for (int i0 = 0; i0 < n; i0++) {
      if (region[i0] != 0 || seenO[i0] != 0 || !okReach(i0) || !inC(i0 % w, i0 / w)) continue;
      var comp = new List<int>();
      var st2 = new Stack<int>();
      st2.Push(i0); seenO[i0] = 1;
      bool touchesRoom = false, leaks = false;
      while (st2.Count > 0) {
        int i = st2.Pop(), cx = i % w, cy = i / w; comp.Add(i);
        for (int o = 0; o < 4; o++) {
          int nx = cx + DX4[o], ny = cy + DY4[o];
          if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
          int k = ny * w + nx;
          if (!okReach(k)) continue;
          if (region[k] != 0) { touchesRoom = true; continue; }
          if (!inC(nx, ny)) { leaks = true; continue; }
          if (seenO[k] == 0) { seenO[k] = 1; st2.Push(k); }
        }
      }
      if (touchesRoom && !leaks) foreach (int i in comp) region[i] = 1;
    }
    var cells = new List<int>();
    for (int i = 0; i < n; i++) if (region[i] != 0) cells.Add(i);
    // клетки дверей: проходимые соседи области, лежащие снаружи
    var outer = new HashSet<int>();
    var outerOrder = new List<int>();
    foreach (int i in cells) {
      int cx = i % w, cy = i / w;
      for (int o = 0; o < 4; o++) {
        int nx = cx + DX4[o], ny = cy + DY4[o];
        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        int k = ny * w + nx;
        if (region[k] == 0 && okReach(k) && outer.Add(k)) outerOrder.Add(k);
      }
    }
    // группируем в отдельные двери (связные отрезки)
    var doors = new List<NavDoor>();
    var seen = new HashSet<int>();
    foreach (int k in outerOrder) {
      if (seen.Contains(k)) continue;
      var seg = new List<int>();
      var stk = new Stack<int>();
      stk.Push(k); seen.Add(k);
      while (stk.Count > 0) {
        int i = stk.Pop(); seg.Add(i);
        int cx = i % w, cy = i / w;
        for (int oy = -1; oy <= 1; oy++) for (int ox = -1; ox <= 1; ox++) {
          int nn = (cy + oy) * w + cx + ox;
          if (outer.Contains(nn) && seen.Add(nn)) stk.Push(nn);
        }
      }
      double sumx = 0, sumy = 0;
      foreach (int i in seg) { sumx += i % w; sumy += i / w; }
      doors.Add(new NavDoor { Cells = seg, X = (sumx / seg.Count) * cell + cell / 2, Y = (sumy / seg.Count) * cell + cell / 2 });
    }
    // расстояние от дверей внутри комнаты (для безопасного закрытия и спавна не у входа)
    var doorDist = new short[n];
    for (int i = 0; i < n; i++) doorDist[i] = -1;
    var qd = new List<int>();
    foreach (var d in doors) foreach (int i in d.Cells) {
      int cx = i % w, cy = i / w;
      for (int o = 0; o < 4; o++) {
        int k = (cy + DY4[o]) * w + cx + DX4[o];
        if (k >= 0 && k < n && region[k] != 0 && doorDist[k] < 0) { doorDist[k] = 1; qd.Add(k); }
      }
    }
    int maxD = 1;
    while (qd.Count > 0) {
      var nq = new List<int>();
      foreach (int i in qd) {
        int cx = i % w, cy = i / w;
        for (int o = 0; o < 4; o++) {
          int k = (cy + DY4[o]) * w + cx + DX4[o];
          if (k >= 0 && k < n && region[k] != 0 && doorDist[k] < 0) { doorDist[k] = (short)(doorDist[i] + 1); maxD = Math.Max(maxD, doorDist[k]); nq.Add(k); }
        }
      }
      qd = nq;
    }
    foreach (int i in cells) if (doorDist[i] < 0) doorDist[i] = 99;   // комната без дверей (тупик)
    return new RoomRegion { Region = region, Cells = cells, Doors = doors, DoorDist = doorDist, MaxDoorDist = maxD };
  }
  // Комната-прямоугольник процедурной карты: пол — все проходимые клетки прямоугольника, двери — клетки
  // коридоров сразу за его краем. Формат тот же, что у ComputeRoomRegion.
  public RoomRegion RectRegion(double[] rect) {
    int w = W, h = H, n = w * h;
    double cell = Cell;
    int x0 = U.RoundI(rect[0] / cell), y0 = U.RoundI(rect[1] / cell), x1 = U.RoundI(rect[2] / cell) - 1, y1 = U.RoundI(rect[3] / cell) - 1;
    var region = new byte[n];
    var cells = new List<int>();
    for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) {
      int k = y * w + x;
      if (k >= 0 && k < n && Walk[k] != 0) { region[k] = 1; cells.Add(k); }
    }
    var outer = new List<int>();
    var seen = new byte[n];
    foreach (int i in cells) {
      int cx = i % w, cy = i / w;
      for (int o = 0; o < 4; o++) {
        int nx = cx + DX4[o], ny = cy + DY4[o];
        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        int k = ny * w + nx;
        if (region[k] == 0 && Walk[k] != 0 && seen[k] == 0) { seen[k] = 1; outer.Add(k); }
      }
    }
    // двери: связные отрезки клеток снаружи
    var doors = new List<NavDoor>();
    var used = new byte[n];
    foreach (int k in outer) {
      if (used[k] != 0) continue;
      var seg = new List<int>();
      var st = new Stack<int>();
      st.Push(k); used[k] = 1;
      while (st.Count > 0) {
        int i = st.Pop(); seg.Add(i);
        int cx = i % w, cy = i / w;
        for (int oy = -1; oy <= 1; oy++) for (int ox = -1; ox <= 1; ox++) {
          int nn = (cy + oy) * w + cx + ox;
          if (nn >= 0 && nn < n && seen[nn] != 0 && used[nn] == 0) { used[nn] = 1; st.Push(nn); }
        }
      }
      double sumx = 0, sumy = 0;
      foreach (int i in seg) { sumx += i % w; sumy += i / w; }
      doors.Add(new NavDoor { Cells = seg, X = (sumx / seg.Count) * cell + cell / 2, Y = (sumy / seg.Count) * cell + cell / 2 });
    }
    var doorDist = new short[n];
    for (int i = 0; i < n; i++) doorDist[i] = -1;
    var q = new List<int>();
    int maxD = 1;
    foreach (var d in doors) foreach (int i in d.Cells) {
      int cx = i % w, cy = i / w;
      for (int o = 0; o < 4; o++) {
        int k = (cy + DY4[o]) * w + cx + DX4[o];
        if (k >= 0 && k < n && region[k] != 0 && doorDist[k] < 0) { doorDist[k] = 1; q.Add(k); }
      }
    }
    while (q.Count > 0) {
      var nq = new List<int>();
      foreach (int i in q) {
        int cx = i % w, cy = i / w;
        for (int o = 0; o < 4; o++) {
          int k = (cy + DY4[o]) * w + cx + DX4[o];
          if (k >= 0 && k < n && region[k] != 0 && doorDist[k] < 0) { doorDist[k] = (short)(doorDist[i] + 1); maxD = Math.Max(maxD, doorDist[k]); nq.Add(k); }
        }
      }
      q = nq;
    }
    foreach (int i in cells) if (doorDist[i] < 0) doorDist[i] = 99;
    return new RoomRegion { Region = region, Cells = cells, Doors = doors, DoorDist = doorDist, MaxDoorDist = maxD };
  }
  public bool InRegion(RoomRegion reg, double x, double y) {
    int cx = Cx(x), cy = Cy(y);
    return Inside(cx, cy) && reg.Region[cy * W + cx] == 1;
  }

  // Зона досягаемости внутри закрытой комнаты: связная с героем часть круга (без обхода снаружи барьера).
  // Пока она задана, спавн, лут и передвижение монстров ограничены ею.
  public void SetLocalReach(Body room, double fromX = 0, double fromY = 0, double r = 0) {
    if (room == null) { LocalReach = null; return; }
    int w = W;
    double cell = Cell, R = room.R - r;
    var lr = new byte[w * H];
    Func<int, int, bool> ok = (cx, cy) => Inside(cx, cy) && Reach[cy * w + cx] == 1 && U.Dist(cx * cell + cell / 2, cy * cell + cell / 2, room.X, room.Y) <= R;
    int sx = Cx(fromX), sy = Cy(fromY);
    if (!ok(sx, sy)) {
      var p = NearestFreeCell(fromX, fromY, r, 20, (px, py, qx, qy) => ok(qx, qy));
      if (p == null) { LocalReach = null; return; }
      sx = Cx(p[0]); sy = Cy(p[1]);
    }
    var q = new Stack<int>();
    q.Push(sy * w + sx); lr[sy * w + sx] = 1;
    while (q.Count > 0) {
      int i = q.Pop(), cx = i % w, cy = i / w;
      for (int o = 0; o < 4; o++) {
        int nx = cx + DX4[o], ny = cy + DY4[o];
        if (ok(nx, ny) && lr[ny * w + nx] == 0) { lr[ny * w + nx] = 1; q.Push(ny * w + nx); }
      }
    }
    LocalReach = lr;
  }

  // Безопасная точка для лута/сундука: достижима героем, есть запас, не за барьером.
  public double[] SafeDrop(double x, double y, double minClear, Func<double, double, bool> extraFilter = null) {
    Func<double, double, bool> f = (px, py) => IsReach(px, py) && (extraFilter == null || extraFilter(px, py));
    if (Free(x, y, minClear) && f(x, y)) return new[] { x, y };
    return NearestFree(x, y, minClear, 60, f);
  }

  // Случайная точка спавна внутри круга (cx,cy,R): достижима, запас >= minClear, не ближе avoidR к avoid.
  public double[] RandomSpawn(Rng rng, double cx, double cy, double R, double minClear, Body avoid, double avoidR, Func<double, double, bool> filter = null) {
    for (int i = 0; i < 120; i++) {
      double a = rng.Next() * U.TAU, d = Math.Sqrt(rng.Next()) * R;
      double x = cx + U.Cos(a) * d, y = cy + U.Sin(a) * d;
      if (!Free(x, y, minClear) || !IsReach(x, y)) continue;
      if (filter != null && !filter(x, y)) continue;
      if (avoid != null && U.Dist2(x, y, avoid.X, avoid.Y) < avoidR * avoidR) continue;
      return new[] { x, y };
    }
    return SafeDrop(cx, cy, minClear);
  }

  // Прямая видимость по маске проходимости (для автоприцела).
  public bool Los(double ax, double ay, double bx, double by) {
    double d = U.Dist(ax, ay, bx, by);
    int n = (int)Math.Ceiling(d / (Cell * 0.75));
    for (int i = 1; i < n; i++) {
      double t = (double)i / n;
      if (!IsWalk(ax + (bx - ax) * t, ay + (by - ay) * t)) return false;
    }
    return true;
  }
}

// Поле потока (BFS, 8 соседей) от цели по клеткам с запасом >= minClear. Монстры спускаются по нему.
public sealed partial class FlowField {
  readonly NavGrid nav;
  readonly double minClear;
  public readonly int[] Dist;
  readonly int[] queue;
  readonly double[] oneX = new double[1], oneY = new double[1];

  public FlowField(NavGrid nav, double minClear) {
    this.nav = nav; this.minClear = minClear;
    Dist = new int[nav.W * nav.H];
    queue = new int[nav.W * nav.H];
  }
  public void Build(double tx, double ty, Func<int, int, bool> limitFn = null) {
    oneX[0] = tx; oneY[0] = ty;
    BuildMulti(oneX, oneY, 1, limitFn);
  }
  // Несколько целей сразу (вся пати): каждая клетка хранит расстояние до ближайшей цели.
  public void BuildMulti(double[] xs, double[] ys, int count, Func<int, int, bool> limitFn = null) {
    int w = nav.W, h = nav.H;
    int[] D = Dist, Q = queue;
    Array.Fill(D, -1);
    float[] clr = nav.Clr;
    byte[] dynD = nav.DynD;
    int head = 0, tail = 0;
    for (int ti = 0; ti < count; ti++) {
      double tx = xs[ti], ty = ys[ti];
      int cx = (int)U.Clamp(nav.Cx(tx), 0, w - 1), cy = (int)U.Clamp(nav.Cy(ty), 0, h - 1);
      int s = cy * w + cx; if (D[s] == -1) { D[s] = 0; Q[tail++] = s; }
      // старт со всех подходящих клеток вокруг цели: крупный монстр подойдёт вплотную,
      // даже если сама цель стоит в узком месте, куда он не помещается
      int R = (int)Math.Ceiling((minClear + 10) / nav.Cell);
      for (int oy = -R; oy <= R; oy++) for (int ox = -R; ox <= R; ox++) {
        int nx = cx + ox, ny = cy + oy;
        if (nx < 0 || ny < 0 || nx >= w || ny >= h || ox * ox + oy * oy > R * R) continue;
        int k = ny * w + nx;
        if (D[k] != -1 || clr[k] < minClear || (limitFn != null && !limitFn(nx, ny))) continue;
        if (!nav.Los(nx * nav.Cell + nav.Cell / 2, ny * nav.Cell + nav.Cell / 2, tx, ty)) continue;
        D[k] = 0; Q[tail++] = k;
      }
    }
    while (head < tail) {
      int i = Q[head++], x = i % w, y = i / w, nd = D[i] + 1;
      for (int oy = -1; oy <= 1; oy++) for (int ox = -1; ox <= 1; ox++) {
        if (ox == 0 && oy == 0) continue;
        int nx = x + ox, ny = y + oy;
        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        int k = ny * w + nx;
        if (D[k] != -1 || clr[k] < minClear) continue;
        // целые ящики и бочки (world.updateDyn): путь обходит их, но может закончиться у предмета, если цель рядом с ним
        if (dynD != null && dynD[k] < minClear && !(dynD[i] < minClear)) continue;
        if (ox != 0 && oy != 0 && (clr[y * w + nx] < minClear || clr[ny * w + x] < minClear)) continue;
        if (limitFn != null && !limitFn(nx, ny)) continue;
        D[k] = nd; Q[tail++] = k;
      }
    }
  }
  // Направление спуска из точки (x,y). false — направления нет (в JS null).
  public bool Dir(double x, double y, out double dx, out double dy) {
    dx = 0; dy = 0;
    int w = nav.W, h = nav.H;
    int[] D = Dist;
    int cx = nav.Cx(x), cy = nav.Cy(y);
    if (!nav.Inside(cx, cy)) return false;
    int cur = D[cy * w + cx];
    int best = cur < 0 ? 1000000000 : cur, bx = 0, by = 0;
    for (int oy = -1; oy <= 1; oy++) for (int ox = -1; ox <= 1; ox++) {
      if (ox == 0 && oy == 0) continue;
      int nx = cx + ox, ny = cy + oy;
      if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
      int v = D[ny * w + nx];
      if (v >= 0 && v < best) { best = v; bx = ox; by = oy; }
    }
    if (bx == 0 && by == 0 && cur < 0) {
      // зажат у ящика или бочки (клетки рядом закрыты для путей): выйти к ближайшей клетке с путём в радиусе 3
      double bd = 1e9;
      for (int oy = -3; oy <= 3; oy++) for (int ox = -3; ox <= 3; ox++) {
        int nx = cx + ox, ny = cy + oy;
        if ((ox == 0 && oy == 0) || nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        int v = D[ny * w + nx];
        if (v < 0) continue;
        double sc = v + U.Hypot(ox, oy) * 2;
        if (sc < bd) { bd = sc; bx = ox; by = oy; }
      }
    }
    if (bx == 0 && by == 0) return false;
    double l = U.Hypot(bx, by);
    dx = bx / l; dy = by / l;
    return true;
  }
  public int DistAt(double x, double y) {
    int cx = nav.Cx(x), cy = nav.Cy(y);
    return nav.Inside(cx, cy) ? Dist[cy * nav.W + cx] : -1;
  }
}

}
