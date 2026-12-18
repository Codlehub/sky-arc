// Процедурные карты: компактная сетка комнат, соединённых коридорами, и лобби-зал (порт src/core/procgen.js).
// Карта собирается из тайлов (T мировых px); маска проходимости — те же тайлы, по CPT клеток на тайл.
// Результат — ProcMap: объект в формате data/nav/*.json (его принимает NavGrid) плюс разметка для отрисовки.
//
// Порядок вызовов ГСЧ и обхода массивов — строго как в JS: одинаковый seed даёт ту же карту, что и в браузере.
// Поля, которых в JS у объекта нет (undefined), здесь — значение по умолчанию: false, null, 0 (у ProcDeco.Plot — −1).
using System;
using System.Collections.Generic;

namespace SkyArc.Core {

// opts данжа: {seed, combat, specials:['shop','forge','chest'...], floor, level}. Ноль и null — «не задано» (как undefined в JS).
public sealed partial class ProcDungeonOpts {
  public long Seed;
  public int Combat;
  public List<string> Specials;
  public int Floor;
  public string Level;
}
// opts лобби: {season, town}. Town = false — город ещё закрыт новичку (указателя «Город» нет).
public sealed partial class ProcLobbyOpts {
  public string Season;
  public bool Town = true;
}

public sealed partial class ProcDoor { public string Side, To; }

// Комната графа (layout): клетка сетки комнат, связи; после dungeon() — ещё размеры и границы в тайлах.
public sealed partial class ProcRoom {
  public string Id, Type;
  public int Gx, Gy;
  public List<ProcRoom> Links = new List<ProcRoom>();
  public int W, H, Cx, Cy, X0, X1, Y0, Y1;
  public List<ProcDoor> Doors;
}
public sealed partial class ProcLayout {
  public List<ProcRoom> Rooms;
  public List<ProcRoom[]> Edges;
  public ProcRoom Start;
  public int Need;   // боевых комнат на кратчайшем пути от старта к арене
}

// Предмет или деталь карты (m.deco). Координаты — в тайлах.
public sealed partial class ProcDeco {
  public string Type;
  public int Tx, Ty;
  public bool Block, Station, Breakable, Rod, Soft, Flat, Gate, Wall, First, Last;
  public string Room, Event, Secret, Side, Color, Text, Arrow, Info;   // Info — табличка лобби: ключ пояснения (Game.SignText)
  public int Seed, W, H;
  public int Plot = -1;
  public object Bk;   // world.initBreakables кладёт сюда живой предмет (d.bk)
}
public sealed partial class ProcTrap {
  public string Kind;
  public int Tx, Ty, Dx, Dy;
  public string Room;
  public double Ph;
}
public sealed partial class ProcSecret { public string Room; public int[] Cover; }
public sealed partial class ProcRod { public double X, Y; public string Room; }
public sealed partial class ProcEnv { public string Hazard; public List<ProcRod> Rods; }

// Стихийная тема этажа и уровня. Ground: 0 — нет (в JS null). Windows: null — нет (в JS false), иначе 'banner' | 'window'.
public sealed partial class ProcTheme {
  public int Floor;
  public List<string> Props, Soft, Wall, Decals;
  public int Ground;
  public string Strike;
  public bool Gates;
  public string Windows;
  public bool Planks;
  public List<string> Extra;
  public bool Fog, Grass, LavaMore;
}

// Комната в описании карты (мировые px): то, что NavGrid копирует в nav.rooms.
public sealed partial class ProcNavRoom {
  public string Id, Type;
  public double X, Y, R;
  public double[] Rect;
  public int Gx, Gy;
  public List<string> Links;
  public List<ProcDoor> Doors;
}

// Разметка для отрисовки и стихий (nav.proc). У лобби заданы только Tiles, Tw, Th, T, Deco, Kind — остальное null.
public sealed partial class ProcInfo {
  public byte[] Tiles;
  public int Tw, Th;
  public int T;
  public List<ProcDeco> Deco;
  public string Kind;
  public List<string[]> Edges;
  public int BossNeed;   // столько комнат нужно зачистить до арены (0 — нет: в JS undefined, тогда все)
  public byte[] Ground;
  public List<ProcTrap> Traps;
  public List<ProcSecret> Secrets;
  public List<string> DarkRooms;
  public ProcEnv Env;
  public ProcTheme Theme;
  public byte[] Grass;
  public string ThemeKey;   // своя палитра карты: 'town' — город (иначе — по этажу)
}

// Карта в формате data/nav/*.json. Plots и HeroSpots есть только у лобби (у данжа null, как undefined в JS).
public sealed partial class ProcMap {
  public string Map;
  public int W, H;
  public double Cell, Scale, ImgW, ImgH;
  public double[] Start;
  public List<ProcNavRoom> Rooms;
  public OMap<double[]> Points;
  public byte[] WalkArr;
  public ProcInfo Proc;
  public List<double[]> Plots, HeroSpots;
}

public static partial class ProcGen {
  public const int T = 32;            // тайл, мировых px
  const int CPT = 4;                  // клеток навигации на тайл
  public const int CELL = T / CPT;    // 8 px
  const int G = 23;                   // шаг сетки комнат, тайлов
  const int CW = 3;                   // ширина коридора, тайлов
  const int PAD = 4;                  // пустота вокруг карты, тайлов
  public const int VOID = 0, FLOOR = 1, WALL = 2, BLOCK = 3;
  static readonly int[][] DIRS = { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } };
  // combat — без записи: размер случайный
  static readonly Dictionary<string, int[]> SIZES = new Dictionary<string, int[]> {
    { "start", new[] { 11, 11 } }, { "boss", new[] { 21, 19 } }, { "shop", new[] { 11, 9 } }, { "forge", new[] { 11, 9 } }, { "chest", new[] { 9, 9 } },
    { "statue", new[] { 11, 9 } }, { "merchant", new[] { 11, 9 } }, { "trial", new[] { 13, 11 } }, { "secret", new[] { 9, 9 } }, { "event", new[] { 11, 9 } }, { "camp", new[] { 11, 9 } }, { "stable", new[] { 11, 9 } },
  };

  static List<string> L(params string[] a) { return new List<string>(a); }

  // ---------- граф комнат ----------
  // opts: {seed, combat, specials:['shop','forge','chest'...]}
  // Путь к арене — цепочка боевых комнат от старта; арена босса — тупик за последней комнатой цепочки.
  // 1–2 боевые комнаты (при 4+ боевых — две) стоят в стороне от пути: их можно пропустить и сразу идти к боссу,
  // поэтому по прохождению арена — последняя или предпоследняя комната. Петли не сокращают путь к арене.
  sealed class Graph {
    public readonly Dictionary<long, ProcRoom> At = new Dictionary<long, ProcRoom>();
    public readonly List<ProcRoom> Rooms = new List<ProcRoom>();
    public readonly List<ProcRoom[]> Edges = new List<ProcRoom[]>();

    public static long Key(int x, int y) { return ((long)x << 32) ^ (uint)y; }
    public bool Has(int x, int y) { return At.ContainsKey(Key(x, y)); }
    public ProcRoom Get(int x, int y) { ProcRoom r; return At.TryGetValue(Key(x, y), out r) ? r : null; }
    public int CombatCount() { int n = 0; foreach (var q in Rooms) if (q.Type == "combat") n++; return n; }

    public ProcRoom Add(string type, int gx, int gy, ProcRoom from) {
      var r = new ProcRoom { Id = type == "boss" ? "B" : type.Substring(0, 1) + Rooms.Count, Type = type, Gx = gx, Gy = gy };
      if (type == "combat") r.Id = "c" + CombatCount();
      Rooms.Add(r); At[Key(gx, gy)] = r;
      if (from != null) Link(from, r);
      return r;
    }
    public void Link(ProcRoom a, ProcRoom b) {
      if (a.Links.Contains(b)) return;
      a.Links.Add(b); b.Links.Add(a); Edges.Add(new[] { a, b });
    }
    public List<int[]> FreeAround(ProcRoom r) {
      var o = new List<int[]>();
      foreach (var d in DIRS) { int x = r.Gx + d[0], y = r.Gy + d[1]; if (!Has(x, y)) o.Add(new[] { x, y }); }
      return o;
    }
    public int Neighbors(int[] p) {
      int n = 0;
      foreach (var d in DIRS) if (Has(p[0] + d[0], p[1] + d[1])) n++;
      return n;
    }
  }

  public static ProcLayout Layout(ProcDungeonOpts opts) {
    var rng = new Rng(opts.Seed != 0 ? opts.Seed : 1);
    int nComb = Math.Max(1, opts.Combat != 0 ? opts.Combat : 4);
    var specials = opts.Specials ?? new List<string>();
    var g = new Graph();
    var rooms = g.Rooms;
    // свободная клетка рядом с r: по возможности такая, что касается только r (комнаты не слипаются)
    Func<ProcRoom, int[]> spotNear = (r0) => {
      var all = g.FreeAround(r0); var lone = all.FindAll((s0) => g.Neighbors(s0) == 1);
      return all.Count != 0 ? rng.Pick(lone.Count != 0 ? lone : all) : null;
    };
    var start = g.Add("start", 0, 0, null);
    int skip = nComb >= 4 ? 2 : nComb >= 2 ? 1 : 0;
    // путь: цепочка боевых комнат
    var chain = new List<ProcRoom>();
    var cur = start;
    for (int i = 0; i < nComb - skip; i++) {
      var s = spotNear(cur);
      if (s == null) break;
      cur = g.Add("combat", s[0], s[1], cur); chain.Add(cur);
    }
    // арена — тупик за последней комнатой пути (ставится раньше особых комнат, чтобы ей хватило места)
    var last = chain.Count != 0 ? chain[chain.Count - 1] : start; var bs = spotNear(last);
    if (bs != null) g.Add("boss", bs[0], bs[1], last);
    // пропускаемые боевые комнаты — отводки от старта и комнат пути (кроме последней)
    int guard = 0;
    while (g.CombatCount() < nComb && guard++ < 500) {
      var pool = new List<ProcRoom> { start };
      pool.AddRange(chain.GetRange(0, Math.Min(chain.Count, Math.Max(1, chain.Count - 1))));
      pool = pool.FindAll((r0) => g.FreeAround(r0).Count != 0);
      if (pool.Count == 0) break;
      var r = rng.Pick(pool); var s = spotNear(r);
      g.Add("combat", s[0], s[1], r);
    }
    // особые комнаты (автомат, переплавильня, тайник) — на боковых ветках боевых комнат
    foreach (var type in specials) {
      var pool = rooms.FindAll((r0) => (r0.Type == "combat" || r0.Type == "start") && g.FreeAround(r0).Count != 0);
      if (pool.Count == 0) break;
      var comb = pool.FindAll((q) => q.Type == "combat");
      var r = rng.Pick(comb.Count != 0 ? comb : pool);
      var s = rng.Pick(g.FreeAround(r));
      g.Add(type, s[0], s[1], r);
    }
    // пара петель между соседними боевыми комнатами — путь не всегда линейный, но к арене не короче
    int need = PathNeed(start);
    foreach (var r in rooms) {
      if (r.Type != "combat") continue;
      foreach (var d in DIRS) {
        var o = g.Get(r.Gx + d[0], r.Gy + d[1]);
        if (o == null || o.Type != "combat" || r.Links.Contains(o) || !rng.Chance(0.3)) continue;
        g.Link(r, o);
        if (PathNeed(start) < need) { r.Links.RemoveAt(r.Links.Count - 1); o.Links.RemoveAt(o.Links.Count - 1); g.Edges.RemoveAt(g.Edges.Count - 1); }
      }
    }
    return new ProcLayout { Rooms = rooms, Edges = g.Edges, Start = start, Need = need };
  }
  // Сколько боевых комнат минимум проходит путь от старта до арены (в каждой закрываются двери).
  // Очередь по возрастанию: комнат мало, простая сортировка достаточна.
  static int PathNeed(ProcRoom start) {
    var d = new Dictionary<ProcRoom, int> { { start, 0 } };
    var q = new List<ProcRoom> { start };
    while (q.Count > 0) {
      U.StableSort(q, (a, b) => d[a] - d[b]);
      var r = q[0]; q.RemoveAt(0);
      if (r.Type == "boss") return d[r];
      foreach (var o in r.Links) {
        if (o.Type != "combat" && o.Type != "boss") continue;
        int v = d[r] + (o.Type == "combat" ? 1 : 0);
        int had;
        if (!d.TryGetValue(o, out had) || v < had) { d[o] = v; if (!q.Contains(o)) q.Add(o); }
      }
    }
    return 0;
  }

  // ---------- тайлы ----------
  sealed class Grid {
    public int Tw, Th;
    public byte[] T;
    public List<ProcDeco> Deco = new List<ProcDeco>();
    public List<ProcSecret> Secrets;
    public byte[] Ground;
    public List<ProcTrap> Traps;
  }
  static Grid MakeGrid(int tw, int th) { return new Grid { Tw = tw, Th = th, T = new byte[tw * th] }; }
  static int Tget(Grid m, int x, int y) { return x < 0 || y < 0 || x >= m.Tw || y >= m.Th ? VOID : m.T[y * m.Tw + x]; }
  static void Tset(Grid m, int x, int y, int v) { if (x >= 0 && y >= 0 && x < m.Tw && y < m.Th) m.T[y * m.Tw + x] = (byte)v; }
  static void Fill(Grid m, int x0, int y0, int x1, int y1, int v) { for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) Tset(m, x, y, v); }
  static bool IsF(Grid m, int x, int y) { int v = Tget(m, x, y); return v == FLOOR || v == BLOCK; }
  // Стены: всё пустое вокруг пола (8 соседей) + второй ряд над «лицевой» стеной — у стен видна толщина.
  static void BuildWalls(Grid m) {
    for (int y = 0; y < m.Th; y++) for (int x = 0; x < m.Tw; x++) {
      if (Tget(m, x, y) != VOID) continue;
      bool near = false;
      for (int oy = -1; oy <= 1 && !near; oy++) for (int ox = -1; ox <= 1; ox++) if (IsF(m, x + ox, y + oy)) { near = true; break; }
      if (!near && IsF(m, x, y + 2) && !IsF(m, x, y + 1)) near = true;
      if (near) Tset(m, x, y, WALL);
    }
  }

  static ProcDeco Station(string type, int tx, int ty, string room) { return new ProcDeco { Type = type, Tx = tx, Ty = ty, Block = true, Station = true, Room = room }; }

  // ---------- данж ----------
  // opts: {seed, combat, specials, floor}
  public static ProcMap Dungeon(ProcDungeonOpts opts) {
    long seed = opts.Seed != 0 ? opts.Seed : 1;
    int floor = opts.Floor != 0 ? opts.Floor : 1;
    var rng = new Rng(seed * 31 + 7);
    var Lt = Layout(opts);
    var rooms = Lt.Rooms;
    var pickW = new List<int> { 13, 15, 17 };
    var pickH = new List<int> { 11, 13, 15 };
    // размеры комнат
    foreach (var r in rooms) {
      int[] s; SIZES.TryGetValue(r.Type, out s);
      r.W = s != null ? s[0] : rng.Pick(pickW);
      r.H = s != null ? s[1] : rng.Pick(pickH);
    }
    int gx0 = int.MaxValue, gy0 = int.MaxValue, gx1 = int.MinValue, gy1 = int.MinValue;
    foreach (var r in rooms) { gx0 = Math.Min(gx0, r.Gx); gy0 = Math.Min(gy0, r.Gy); gx1 = Math.Max(gx1, r.Gx); gy1 = Math.Max(gy1, r.Gy); }
    const int half = 11;   // половина самой большой комнаты (арена 21×19)
    int tw = (gx1 - gx0) * G + half * 2 + 1 + PAD * 2, th = (gy1 - gy0) * G + half * 2 + 1 + PAD * 2 + 1;
    var m = MakeGrid(tw, th);
    foreach (var r in rooms) {
      r.Cx = PAD + half + (r.Gx - gx0) * G; r.Cy = PAD + half + 1 + (r.Gy - gy0) * G;
      r.X0 = r.Cx - (r.W - 1) / 2; r.X1 = r.Cx + (r.W - 1) / 2; r.Y0 = r.Cy - (r.H - 1) / 2; r.Y1 = r.Cy + (r.H - 1) / 2;
      Fill(m, r.X0, r.Y0, r.X1, r.Y1, FLOOR);
    }
    // коридоры по прямой между центрами соседних клеток
    const int k = (CW - 1) / 2;
    foreach (var e in Lt.Edges) {
      ProcRoom a = e[0], b = e[1];
      if (a.Gy == b.Gy) { var l = a.Gx < b.Gx ? a : b; var rr = l == a ? b : a; Fill(m, l.X1 + 1, a.Cy - k, rr.X0 - 1, a.Cy + k, FLOOR); }
      else { var t = a.Gy < b.Gy ? a : b; var bb = t == a ? b : a; Fill(m, a.Cx - k, t.Y1 + 1, a.Cx + k, bb.Y0 - 1, FLOOR); }
    }
    // двери: полоса коридора сразу за краем комнаты
    foreach (var r in rooms) {
      r.Doors = new List<ProcDoor>();
      foreach (var o in r.Links) {
        string side = o.Gx > r.Gx ? "e" : o.Gx < r.Gx ? "w" : o.Gy > r.Gy ? "s" : "n";
        r.Doors.Add(new ProcDoor { Side = side, To = o.Id });
      }
    }
    // укрытия в боевых комнатах: колонны/ящики узором, не у стен, не в центре
    foreach (var r in rooms) if (r.Type == "combat") PlaceCover(m, r, rng);
    // станции особых комнат стоят у верхней части комнаты и непроходимы
    var events = L("traveler", "fortune", "alchemist", "slots");
    foreach (var r in rooms) {
      if (r.Type == "shop") { Tset(m, r.Cx, r.Cy - 2, BLOCK); m.Deco.Add(Station("vending", r.Cx, r.Cy - 2, r.Id)); }
      if (r.Type == "forge") { Fill(m, r.Cx - 1, r.Cy - 2, r.Cx + 1, r.Cy - 2, BLOCK); m.Deco.Add(Station("forge", r.Cx, r.Cy - 2, r.Id)); }
      if (r.Type == "start") m.Deco.Add(new ProcDeco { Type = "portalpad", Tx = r.Cx, Ty = r.Cy });
      // статуя богини (благословение за монеты), лавка странствующего торговца, печать испытания
      if (r.Type == "statue") { Tset(m, r.Cx, r.Cy - 2, BLOCK); m.Deco.Add(Station("godstatue", r.Cx, r.Cy - 2, r.Id)); }
      if (r.Type == "merchant") { Fill(m, r.Cx - 1, r.Cy - 2, r.Cx + 1, r.Cy - 2, BLOCK); m.Deco.Add(Station("stall", r.Cx, r.Cy - 2, r.Id)); }
      if (r.Type == "trial") { Tset(m, r.Cx, r.Cy - 3, BLOCK); m.Deco.Add(Station("seal", r.Cx, r.Cy - 3, r.Id)); }
      if (r.Type == "camp") { Fill(m, r.Cx - 1, r.Cy - 2, r.Cx + 1, r.Cy - 2, BLOCK); m.Deco.Add(Station("ev_camp", r.Cx, r.Cy - 2, r.Id)); }   // лагерь наёмников
      if (r.Type == "stable") { Fill(m, r.Cx - 1, r.Cy - 2, r.Cx + 1, r.Cy - 2, BLOCK); m.Deco.Add(Station("stablepen", r.Cx, r.Cy - 2, r.Id)); }   // загон с маунтом
      // событие: раненый путник, гадалка, алхимик или игровой автомат
      if (r.Type == "event") { string ev = rng.Pick(events); Tset(m, r.Cx, r.Cy - 2, BLOCK); var d = Station("ev_" + ev, r.Cx, r.Cy - 2, r.Id); d.Event = ev; m.Deco.Add(d); }
    }
    // тайная комната: проход к ней закрыт стеной с трещинами (ломается, как ящик), за ней — темнота до пролома
    m.Secrets = new List<ProcSecret>();
    foreach (var s in rooms) {
      if (s.Type != "secret") continue;
      var e = Lt.Edges.Find((ed) => ed[0] == s || ed[1] == s); if (e == null) continue;
      var p = e[0] == s ? e[1] : e[0];
      var walls = new List<int[]>(); var sides = new List<string>();
      int[] cover;
      if (s.Gx > p.Gx) { for (int y = p.Cy - k; y <= p.Cy + k; y++) { walls.Add(new[] { p.X1 + 1, y }); sides.Add("e"); } cover = new[] { p.X1 + 2, p.Cy - k - 2, s.X1 + 1, s.Y1 + 1 }; cover[1] = Math.Min(cover[1], s.Y0 - 2); }
      else if (s.Gx < p.Gx) { for (int y = p.Cy - k; y <= p.Cy + k; y++) { walls.Add(new[] { p.X0 - 1, y }); sides.Add("w"); } cover = new[] { s.X0 - 1, Math.Min(p.Cy - k - 2, s.Y0 - 2), p.X0 - 2, Math.Max(p.Cy + k + 1, s.Y1 + 1) }; }
      else if (s.Gy > p.Gy) { for (int x = p.Cx - k; x <= p.Cx + k; x++) { walls.Add(new[] { x, p.Y1 + 1 }); sides.Add("s"); } cover = new[] { Math.Min(p.Cx - k - 1, s.X0 - 1), p.Y1 + 2, Math.Max(p.Cx + k + 1, s.X1 + 1), s.Y1 + 1 }; }
      else { for (int x = p.Cx - k; x <= p.Cx + k; x++) { walls.Add(new[] { x, p.Y0 - 1 }); sides.Add("n"); } cover = new[] { Math.Min(p.Cx - k - 1, s.X0 - 1), s.Y0 - 2, Math.Max(p.Cx + k + 1, s.X1 + 1), p.Y0 - 3 }; }
      if (s.Gx > p.Gx) cover[3] = Math.Max(p.Cy + k + 1, s.Y1 + 1);
      for (int i = 0; i < walls.Count; i++) {
        int x = walls[i][0], y = walls[i][1];
        Tset(m, x, y, BLOCK); m.Deco.Add(new ProcDeco { Type = "crackwall", Tx = x, Ty = y, Breakable = true, Secret = s.Id, Side = sides[i], Room = p.Id });
      }
      m.Secrets.Add(new ProcSecret { Room = s.Id, Cover = cover });
    }
    // стихийные элементы этажа и уровня: лава, шипы, вода, громоотводы, сакуры, кристаллы…
    m.Ground = new byte[m.Tw * m.Th];
    var theme = ThemeOf(floor, opts.Level ?? "");
    ThemeRooms(m, rooms, Lt.Edges, rng, theme);
    BuildWalls(m);
    // декор: факелы на лицевых стенах комнат, растения и бочки по углам
    Decorate(m, rooms, rng, theme);
    PlaceTraps(m, rooms, rng, floor);
    EnsurePassable(m, rooms);
    foreach (var d in m.Deco) if (d.Breakable) Tset(m, d.Tx, d.Ty, FLOOR);   // проход закрывают сами предметы, пока целы
    var outp = ToNav(m, "proc_d" + seed, rooms, rooms.Find((r) => r.Type == "start"));
    outp.Proc.Kind = "dungeon";
    outp.Proc.Edges = Lt.Edges.ConvertAll((e) => new[] { e[0].Id, e[1].Id });
    outp.Proc.BossNeed = Lt.Need;   // столько комнат нужно зачистить до арены (остальные можно пропустить)
    outp.Proc.Ground = m.Ground;
    outp.Proc.Traps = m.Traps;
    outp.Proc.Secrets = m.Secrets;
    // тёмные комнаты: светло только у героев, факелов и выстрелов (чаще — в лунных руинах и на звёздном этаже)
    double dark = floor == 1 ? 0.12 : floor == 2 ? 0.35 : floor == 3 ? 0.2 : floor == 4 ? 0.15 : floor == 5 ? 0.25 : 0.15;
    outp.Proc.DarkRooms = new List<string>();
    foreach (var r in rooms) if (r.Type == "combat" && rng.Chance(dark)) outp.Proc.DarkRooms.Add(r.Id);
    var rods = new List<ProcRod>();
    foreach (var d in m.Deco) if (d.Rod) rods.Add(new ProcRod { X = (d.Tx + 0.5) * T, Y = (d.Ty + 0.5) * T, Room = d.Room });
    outp.Proc.Env = new ProcEnv { Hazard = theme.Strike, Rods = rods };
    outp.Proc.Theme = theme;
    outp.Proc.Grass = GrassPatches(m, rooms, theme, seed);
    return outp;
  }
  // Высокая трава в боевых комнатах (свой генератор: остальная карта от неё не меняется).
  static byte[] GrassPatches(Grid m, List<ProcRoom> rooms, ProcTheme t, long seed) {
    var g = new byte[m.Tw * m.Th];
    if (!t.Grass) return g;
    var rng = new Rng(seed * 131 + 17);
    foreach (var r in rooms) {
      if (r.Type != "combat") continue;
      for (int k = rng.Int(2, 4); k > 0; k--) {
        int sx = rng.Int(r.X0 + 1, r.X1 - 3), sy = rng.Int(r.Y0 + 1, r.Y1 - 2), w = rng.Int(2, 4), h = rng.Int(2, 3);
        for (int y = sy; y < sy + h; y++) for (int x = sx; x < sx + w; x++) {
          if (x > r.X1 - 1 || y > r.Y1 - 1 || Tget(m, x, y) != FLOOR || m.Ground[y * m.Tw + x] != 0 || rng.Chance(0.15)) continue;
          g[y * m.Tw + x] = 1;
        }
      }
    }
    return g;
  }

  // ---------- стихии арен ----------
  // Поверхности (ground): 1 — лава (жжёт), 2 — шипы (замедляют), 3 — вода, 4 — доски моста.
  public const int G_LAVA = 1, G_THORN = 2, G_WATER = 3, G_PLANK = 4, G_ICE = 5, G_POISON = 6, G_CONV = 7;   // конвейер: 7 →, 8 ←, 9 ↓, 10 ↑
  // Этаж задаёт основу, слова в названии уровня — особые детали.
  // Названия уровней на русском — ключи стихийных деталей (не зависят от языка интерфейса).
  static readonly Dictionary<string, string> LEVEL_NAMES = new Dictionary<string, string> {
    { "1.1", "Сакуровые сады" }, { "1.2", "Шипастая роща" }, { "1.3", "Родник сакуры" }, { "1.4", "Корневой лабиринт" }, { "1.5", "Цветущие врата" },
    { "2.1", "Серебряная тропа" }, { "2.2", "Тенекорневая чаща" }, { "2.3", "Туманная низина" }, { "2.4", "Лунные руины" }, { "2.5", "Зал затмения" },
    { "3.1", "Дождевой берег" }, { "3.2", "Висячие мосты" }, { "3.3", "Затопленная машина" }, { "3.4", "Башни молний" }, { "3.5", "Сердце бури" },
    { "4.1", "Пепельные ворота" }, { "4.2", "Кузнечные залы" }, { "4.3", "Зал печатей" }, { "4.4", "Лавовый канал" }, { "4.5", "Чёрный трон" },
    { "5.1", "Сады парящих звёзд" }, { "5.2", "Зеркальный перевал" }, { "5.3", "Драконьи скалы" }, { "5.4", "Сломанный собор" }, { "5.5", "Зал астральной короны" },
  };
  public static ProcTheme ThemeOf(int floor, string levelId) {
    string name; if (levelId == null || !LEVEL_NAMES.TryGetValue(levelId, out name)) name = "";
    string n = name.ToLowerInvariant();
    Func<string, bool> has = (w) => n.IndexOf(w, StringComparison.Ordinal) >= 0;
    // props — крупные предметы (непроходимы), soft — мелкие стоячие (проходимы), decals — наземные детали, wall — на стенах
    var t = new ProcTheme { Floor = floor, Gates = false, Windows = null, Planks = false, Extra = new List<string>(), Fog = false, Grass = floor <= 2 };
    switch (floor) {
      case 1:
        t.Props = L("sakura", "lantern", "stonelantern", "rock", "sakura", "shrine"); t.Soft = L("bush", "bamboo", "bush", "bamboo", "sapling");
        t.Decals = L("petals", "grass", "flowers", "pebbles", "petals", "pond"); t.Wall = L("vines", "scroll"); t.Ground = 0; t.Strike = null; break;
      case 2:
        t.Props = L("moontree", "ruin", "grave", "brokenpillar", "lamppost", "owlstatue"); t.Soft = L("mushtall", "reeds", "bush", "rootsbig");
        t.Decals = L("mushroom", "moss", "leaves", "crack", "grass"); t.Wall = L("vines", "moonsign"); t.Ground = 0; t.Strike = null; break;
      case 3:
        t.Props = L("rod", "rod", "barrel", "anchor", "rock", "crate", "cannon"); t.Soft = L("reeds", "ropecoil", "net");
        t.Decals = L("puddle", "pebbles", "debris", "crack", "puddle"); t.Wall = L("lifebuoy"); t.Ground = G_WATER; t.Strike = "storm"; break;
      case 4:
        t.Props = L("brazier", "brazier", "weaponrack", "skullpile", "brokenpillar", "cauldron"); t.Soft = L("candles", "bonepile");
        t.Decals = L("ember", "bones", "crack", "debris"); t.Wall = L("chainwall", "warbanner"); t.Ground = G_LAVA; t.Strike = null; break;
      case 5:
        t.Props = L("crystal", "starstone", "statue", "brokenpillar", "orrery"); t.Soft = L("shardlet", "shardlet", "candles", "floatrock");
        t.Decals = L("rune", "sparkle", "tiles", "sparkle", "nebula"); t.Wall = L("wallrune"); t.Ground = 0; t.Strike = "starfall"; break;
      default:
        t.Props = L("pillar"); t.Soft = L(); t.Decals = L(); t.Wall = L(); t.Ground = 0; t.Strike = null; break;
    }
    if (has("сад") || has("рощ") || has("лес")) t.Grass = true;   // высокая трава: горит, огонь бежит по ней
    if (has("шип")) { t.Ground = G_THORN; t.Decals.Add("thorns"); }
    if (has("родник") || has("дождев") || has("затоплен")) { t.Ground = G_WATER; t.Decals.Add("lily"); }
    if (has("корн")) t.Decals.Add("roots");
    if (has("врата") || has("ворота")) t.Gates = true;
    if (has("серебр")) t.Props.Add("moontree");
    if (has("туман")) t.Fog = true;
    if (has("руин")) { t.Props.Add("ruin"); t.Props.Add("ruin"); }
    if (has("затмен")) t.Extra.Add("eclipse");
    if (has("мост")) t.Planks = true;
    if (has("машин")) t.Decals.Add("gear");
    if (has("башни") || has("бури")) { t.Props.Add("rod"); t.Props.Add("rod"); }
    if (has("пеплов") || has("пепел")) t.Decals.Add("ash");
    if (has("кузнеч")) { t.Props.Add("anvil"); t.Props.Add("anvil"); }
    if (has("печат")) t.Decals.Add("seal");
    if (has("лав")) t.LavaMore = true;
    if (has("трон")) t.Windows = "banner";
    if (has("звёзд") || has("звезд")) { t.Props.Add("starstone"); t.Props.Add("starstone"); }
    if (has("зеркал")) { t.Props.Add("mirror"); t.Props.Add("mirror"); }
    if (has("дракон")) t.Props.Add("skull");
    if (has("собор")) t.Windows = "window";
    if (has("корон")) t.Extra.Add("crown");
    return t;
  }

  // Свободная клетка комнаты: не у центральных «крестовых» проходов к дверям, не на препятствиях.
  static List<int[]> RoomSpots(Grid m, ProcRoom r, int margin) {
    var o = new List<int[]>();
    for (int y = r.Y0 + margin; y <= r.Y1 - margin; y++) for (int x = r.X0 + margin; x <= r.X1 - margin; x++) {
      if (Math.Abs(x - r.Cx) <= 2 || Math.Abs(y - r.Cy) <= 2) continue;
      if (Tget(m, x, y) != FLOOR || m.Ground[y * m.Tw + x] != 0) continue;
      o.Add(new[] { x, y });
    }
    return o;
  }
  static void ThemeRooms(Grid m, List<ProcRoom> rooms, List<ProcRoom[]> edges, Rng rng, ProcTheme t) {
    foreach (var r in rooms) {
      bool combat = r.Type == "combat";
      // поверхности — только в боевых комнатах (в арене свои механизмы)
      if (combat && t.Ground != 0) {
        int patches = t.Ground == G_LAVA ? (t.LavaMore ? 4 : 2) : 3;
        for (int k = 0; k < patches; k++) {
          var spots = RoomSpots(m, r, 1);
          if (spots.Count == 0) break;
          var sp = rng.Pick(spots);
          int sx = sp[0], sy = sp[1], w = rng.Int(2, 3), h = rng.Int(1, 2);
          for (int y = sy; y < sy + h; y++) for (int x = sx; x < sx + w; x++) {
            if (x > r.X1 - 1 || y > r.Y1 - 1 || Math.Abs(x - r.Cx) <= 2 || Math.Abs(y - r.Cy) <= 2 || Tget(m, x, y) != FLOOR) continue;
            m.Ground[y * m.Tw + x] = (byte)t.Ground;
          }
        }
      }
      // крупные стихийные предметы (непроходимы)
      int nProps = r.Type == "boss" ? 4 : combat ? rng.Int(4, 6) : r.Type == "start" ? 3 : 2;
      if (r.Type == "boss") {
        // арена: по углам, вдали от центра и механизмов
        int hw = (r.W - 1) / 2 - 2, hh = (r.H - 1) / 2 - 2;
        int[][] corners = { new[] { -hw, -hh }, new[] { hw, -hh }, new[] { -hw, hh }, new[] { hw, hh } };
        foreach (var c in corners) {
          int x = r.Cx + c[0], y = r.Cy + c[1];
          string type = rng.Pick(t.Props);
          if (Tget(m, x, y) != FLOOR) continue;
          Tset(m, x, y, BLOCK); m.Deco.Add(new ProcDeco { Type = type, Tx = x, Ty = y, Block = true, Rod = type == "rod", Room = r.Id });
        }
      } else {
        for (int k = 0; k < nProps; k++) {
          var spots = RoomSpots(m, r, combat ? 1 : 0).FindAll((p) => !m.Deco.Exists((d) => d.Block && Math.Abs(d.Tx - p[0]) + Math.Abs(d.Ty - p[1]) < 3));
          if (spots.Count == 0) break;
          var sp = rng.Pick(spots);
          int x = sp[0], y = sp[1];
          string type = rng.Pick(t.Props);
          Tset(m, x, y, BLOCK); m.Deco.Add(new ProcDeco { Type = type, Tx = x, Ty = y, Block = true, Rod = type == "rod", Room = r.Id });
        }
      }
      // особые предметы уровня: алтарь затмения, корона — в стартовой комнате
      if (r.Type == "start") foreach (var type in t.Extra) {
        var spots = RoomSpots(m, r, 1);
        if (spots.Count == 0) break;
        var sp = rng.Pick(spots);
        Tset(m, sp[0], sp[1], BLOCK); m.Deco.Add(new ProcDeco { Type = type, Tx = sp[0], Ty = sp[1], Block = true, Room = r.Id });
      }
      // мелкие стоячие детали (проходимы): кусты, бамбук, свечи, кристаллики — не в проходах к дверям
      int nSoft = t.Soft.Count == 0 ? 0 : combat ? rng.Int(7, 11) : r.Type == "boss" ? 6 : r.Type == "start" ? 5 : 3;
      for (int k = 0; k < nSoft; k++) {
        var spots = RoomSpots(m, r, 0).FindAll((p) => !m.Deco.Exists((d) => d.Tx == p[0] && d.Ty == p[1]));
        if (spots.Count == 0) break;
        var sp = rng.Pick(spots);
        m.Deco.Add(new ProcDeco { Type = rng.Pick(t.Soft), Tx = sp[0], Ty = sp[1], Soft = true, Room = r.Id });
      }
      // мелкие наземные детали (проходимы): лепестки, трава, цветы, грибы, руны, лужи, трещины…
      int nDec = r.Type == "boss" ? 40 : combat ? 46 : 20;
      for (int k = 0; k < nDec && t.Decals.Count != 0; k++) {
        int x = rng.Int(r.X0, r.X1), y = rng.Int(r.Y0, r.Y1);
        if (Tget(m, x, y) != FLOOR || m.Ground[y * m.Tw + x] != 0) continue;
        string type = rng.Pick(t.Decals);
        m.Deco.Add(new ProcDeco { Type = type, Tx = x, Ty = y, Flat = true, Seed = rng.Int(0, 999) });
      }
    }
    // коридоры: наземные детали и редкие мелкие предметы (проходимы), чтобы переходы не были пустыми
    const int kc = (CW - 1) / 2;
    foreach (var e in edges) {
      ProcRoom a = e[0], b = e[1];
      var cells = new List<int[]>();
      if (a.Gy == b.Gy) { var l = a.Gx < b.Gx ? a : b; var rr = l == a ? b : a; for (int x = l.X1 + 1; x < rr.X0; x++) for (int y = a.Cy - kc; y <= a.Cy + kc; y++) cells.Add(new[] { x, y }); }
      else { var tp = a.Gy < b.Gy ? a : b; var bb = tp == a ? b : a; for (int y = tp.Y1 + 1; y < bb.Y0; y++) for (int x = a.Cx - kc; x <= a.Cx + kc; x++) cells.Add(new[] { x, y }); }
      foreach (var c in cells) {
        int x = c[0], y = c[1];
        if (Tget(m, x, y) != FLOOR || m.Ground[y * m.Tw + x] != 0) continue;
        double r0 = rng.Next();
        if (r0 < 0.35 && t.Decals.Count != 0) {
          string type = rng.Pick(t.Decals.FindAll((d) => d != "pond")) ?? t.Decals[0];
          m.Deco.Add(new ProcDeco { Type = type, Tx = x, Ty = y, Flat = true, Seed = rng.Int(0, 999) });
        } else if (r0 < 0.42 && t.Soft.Count != 0) m.Deco.Add(new ProcDeco { Type = rng.Pick(t.Soft), Tx = x, Ty = y, Soft = true });
      }
    }
    // висячие мосты: коридоры выложены досками
    if (t.Planks) foreach (var e in edges) {
      ProcRoom a = e[0], b = e[1];
      if (a.Gy == b.Gy) { var l = a.Gx < b.Gx ? a : b; var rr = l == a ? b : a; for (int x = l.X1 + 1; x < rr.X0; x++) for (int y = a.Cy - kc; y <= a.Cy + kc; y++) m.Ground[y * m.Tw + x] = G_PLANK; }
      else { var tp = a.Gy < b.Gy ? a : b; var bb = tp == a ? b : a; for (int y = tp.Y1 + 1; y < bb.Y0; y++) for (int x = a.Cx - kc; x <= a.Cx + kc; x++) m.Ground[y * m.Tw + x] = G_PLANK; }
    }
    // врата: тории над входами сверху и снизу комнат
    if (t.Gates) foreach (var r in rooms) if (r.Doors != null) foreach (var d in r.Doors) {
      if (d.Side == "n") m.Deco.Add(new ProcDeco { Type = "torii", Tx = r.Cx, Ty = r.Y0, Gate = true });
      if (d.Side == "s") m.Deco.Add(new ProcDeco { Type = "torii", Tx = r.Cx, Ty = r.Y1 + 1, Gate = true });
    }
  }

  // Разрушаемые предметы: пока строится карта, клетка занята (BLOCK), чтобы другие предметы её обходили;
  // перед построением навигации клетка снова становится полом — проход закрывает сам предмет (world.bkAt).
  static bool IsBreakable(string type) { return type == "crate" || type == "barrel" || type == "pot" || type == "vase" || type == "xbarrel"; }

  static void PlaceCover(Grid m, ProcRoom r, Rng rng) {
    int hw = (r.W - 1) / 2, hh = (r.H - 1) / 2;
    if (hw < 6 || hh < 5) return;
    int ax = hw - 3, ay = hh - 3, bx = Math.Max(2, hw / 2), by = Math.Max(2, hh / 2);
    var patterns = new List<int[][]> {
      new int[0][],
      new[] { new[] { -ax, -ay }, new[] { ax, -ay }, new[] { -ax, ay }, new[] { ax, ay } },
      new[] { new[] { -bx, -by }, new[] { bx, -by }, new[] { -bx, by }, new[] { bx, by } },
      new[] { new[] { -ax, 0 }, new[] { ax, 0 }, new[] { 0, -ay }, new[] { 0, ay } },
      new[] { new[] { -bx, -by }, new[] { -bx - 1, -by }, new[] { bx, by }, new[] { bx + 1, by } },
      new[] { new[] { -ax, -by }, new[] { -ax, by }, new[] { ax, -by }, new[] { ax, by }, new[] { 0, -ay }, new[] { 0, ay } },
    };
    var pat = rng.Pick(patterns);
    string kind = rng.Pick(L("pillar", "crate", "pillar", "pot"));
    foreach (var d in pat) {
      int dx = d[0], dy = d[1], x = r.Cx + dx, y = r.Cy + dy;
      if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1) continue;
      Tset(m, x, y, BLOCK);
      // ящики и горшки ломаются (world.breakables); колонны — нет
      m.Deco.Add(IsBreakable(kind) ? new ProcDeco { Type = kind, Tx = x, Ty = y, Breakable = true, Room = r.Id } : new ProcDeco { Type = kind, Tx = x, Ty = y, Block = true });
    }
  }

  static readonly int[][] AROUND = { new[] { 1, 0 }, new[] { 0, 1 }, new[] { -1, 0 }, new[] { 0, -1 } };
  static void ScatterBreakables(Grid m, ProcRoom r, Rng rng) {
    var used = new HashSet<long>();
    foreach (var d in m.Deco) used.Add(Graph.Key(d.Tx, d.Ty));
    Func<int, int, bool> ok = (x, y) => {
      if (Tget(m, x, y) != FLOOR || used.Contains(Graph.Key(x, y))) return false;
      if (Math.Abs(x - r.Cx) <= 2 && Math.Abs(y - r.Cy) <= 2) return false;           // середина свободна
      if (Math.Abs(x - r.Cx) <= 2 && (y <= r.Y0 + 1 || y >= r.Y1 - 1)) return false;   // проходы к дверям сверху и снизу
      if (Math.Abs(y - r.Cy) <= 2 && (x <= r.X0 + 1 || x >= r.X1 - 1)) return false;   // и слева, справа
      return true;
    };
    Action<int, int, string> put = (x, y, type) => { Tset(m, x, y, BLOCK); m.Deco.Add(new ProcDeco { Type = type, Tx = x, Ty = y, Breakable = true, Room = r.Id }); used.Add(Graph.Key(x, y)); };
    // ящики, бочки и вазы — у стен, часто кучками по два-три
    int n = r.Type == "start" ? rng.Int(1, 2) : rng.Int(3, 6);
    var kinds = L("crate", "crate", "pot", "vase", "barrel", "vase");
    for (int i = 0, tries = 0; i < n && tries < 80; tries++) {
      int x = rng.Int(r.X0, r.X1), y = rng.Int(r.Y0, r.Y1);
      if (rng.Chance(0.75)) { if (rng.Chance(0.5)) x = rng.Chance(0.5) ? r.X0 + rng.Int(0, 1) : r.X1 - rng.Int(0, 1); else y = rng.Chance(0.5) ? r.Y0 + rng.Int(0, 1) : r.Y1 - rng.Int(0, 1); }
      if (!ok(x, y)) continue;
      string t = rng.Pick(kinds);
      put(x, y, t); i++;
      foreach (var d in AROUND) if (i < n + 2 && rng.Chance(0.3) && ok(x + d[0], y + d[1])) { string t2 = rng.Pick(kinds); put(x + d[0], y + d[1], t2); i++; }
    }
    // взрывные бочки — в боевых комнатах, ближе к центру, чтобы ими можно было подорвать врагов
    if (r.Type == "combat" && rng.Chance(0.7)) {
      int k = rng.Int(1, 2);
      for (int i = 0, tries = 0; i < k && tries < 60; tries++) {
        int x = rng.Int(r.X0 + 2, r.X1 - 2), y = rng.Int(r.Y0 + 2, r.Y1 - 2);
        if (ok(x, y)) { put(x, y, "xbarrel"); i++; }
      }
    }
  }

  // Проходимость: из центра каждой комнаты достижимы все её двери, даже пока ящики и бочки целы
  // (кучки предметов не должны замыкать проход); иначе убирается предмет, ближайший к закрытой двери.
  static void EnsurePassable(Grid m, List<ProcRoom> rooms) {
    foreach (var r in rooms) {
      if (r.Doors == null || r.Doors.Count == 0) continue;
      var entries = r.Doors.ConvertAll((d) => d.Side == "n" ? new[] { r.Cx, r.Y0 } : d.Side == "s" ? new[] { r.Cx, r.Y1 } : d.Side == "w" ? new[] { r.X0, r.Cy } : new[] { r.X1, r.Cy });
      for (int guard = 0; guard < 16; guard++) {
        var seen = new HashSet<long> { Graph.Key(r.Cx, r.Cy) };
        var q = new Stack<int[]>();
        q.Push(new[] { r.Cx, r.Cy });
        while (q.Count > 0) {
          var c = q.Pop();
          foreach (var d in DIRS) {
            int nx = c[0] + d[0], ny = c[1] + d[1];
            long key = Graph.Key(nx, ny);
            if (seen.Contains(key) || nx < r.X0 || nx > r.X1 || ny < r.Y0 || ny > r.Y1 || Tget(m, nx, ny) != FLOOR) continue;
            seen.Add(key); q.Push(new[] { nx, ny });
          }
        }
        var shut = entries.Find((p) => !seen.Contains(Graph.Key(p[0], p[1])));
        if (shut == null) break;
        ProcDeco best = null; int bd = 1000000000;
        foreach (var d in m.Deco) if (d.Breakable && d.Secret == null && d.Tx >= r.X0 && d.Tx <= r.X1 && d.Ty >= r.Y0 && d.Ty <= r.Y1) { int dd = Math.Abs(d.Tx - shut[0]) + Math.Abs(d.Ty - shut[1]); if (dd < bd) { bd = dd; best = d; } }
        if (best == null) break;
        Tset(m, best.Tx, best.Ty, FLOOR); m.Deco.RemoveAt(m.Deco.IndexOf(best));
      }
    }
  }

  // Ловушки боевых комнат по этажам: выдвижные шипы и огненные струи (m.traps), яд, лёд и конвейеры (m.ground).
  static List<string> TrapKinds(int floor) {
    switch (floor) {
      case 2: return L("spikes", "ice");
      case 3: return L("conveyor", "spikes");
      case 4: return L("vent", "conveyor");
      case 5: return L("vent", "ice", "spikes");
      default: return L("spikes", "poison");
    }
  }
  static void PlaceTraps(Grid m, List<ProcRoom> rooms, Rng rng, int floor) {
    m.Traps = new List<ProcTrap>();
    var kinds = TrapKinds(floor);
    var sidesList = L("w", "e", "n", "s");
    foreach (var r in rooms) {
      if (r.Type != "combat" || !rng.Chance(0.75)) continue;
      Func<int, int, bool> lane = (x, y) => (Math.Abs(x - r.Cx) <= 1 && (y <= r.Y0 + 1 || y >= r.Y1 - 1)) || (Math.Abs(y - r.Cy) <= 1 && (x <= r.X0 + 1 || x >= r.X1 - 1));
      Func<int, int, bool> ok = (x, y) => Tget(m, x, y) == FLOOR && m.Ground[y * m.Tw + x] == 0 && !lane(x, y) && !(Math.Abs(x - r.Cx) <= 1 && Math.Abs(y - r.Cy) <= 1) && !m.Traps.Exists((t) => t.Tx == x && t.Ty == y);
      Func<int, int, bool> inner = (x, y) => x > r.X0 && x < r.X1 && y > r.Y0 && y < r.Y1 && ok(x, y);
      for (int gI = rng.Int(1, 2); gI > 0; gI--) {
        string kind = rng.Pick(kinds);
        for (int tries = 0; tries < 24; tries++) {
          int x0 = rng.Int(r.X0 + 1, r.X1 - 1), y0 = rng.Int(r.Y0 + 1, r.Y1 - 1);
          bool horiz = rng.Chance(0.5);
          if (kind == "spikes") {
            var sc = new List<int[]>();
            for (int i = 0, n = rng.Int(3, 5); i < n; i++) sc.Add(horiz ? new[] { x0 + i, y0 } : new[] { x0, y0 + i });
            if (!sc.TrueForAll((c) => inner(c[0], c[1]))) continue;
            for (int i = 0; i < sc.Count; i++) m.Traps.Add(new ProcTrap { Kind = "spikes", Tx = sc[i][0], Ty = sc[i][1], Room = r.Id, Ph = i * 0.18 });
            break;
          }
          if (kind == "vent") {   // струя бьёт от стены внутрь комнаты
            string side = rng.Pick(sidesList);
            int x = side == "w" ? r.X0 : side == "e" ? r.X1 : rng.Int(r.X0 + 2, r.X1 - 2), y = side == "n" ? r.Y0 : side == "s" ? r.Y1 : rng.Int(r.Y0 + 2, r.Y1 - 2);
            if (!ok(x, y)) continue;
            int ddx = side == "w" ? 1 : side == "e" ? -1 : 0, ddy = side == "n" ? 1 : side == "s" ? -1 : 0;
            m.Traps.Add(new ProcTrap { Kind = "vent", Tx = x, Ty = y, Dx = ddx, Dy = ddy, Room = r.Id, Ph = rng.Next() * 3 });
            break;
          }
          // поверхности: яд и лёд — пятна, конвейер — полоса
          int w = kind == "conveyor" ? (horiz ? rng.Int(4, 6) : 1) : rng.Int(2, kind == "ice" ? 4 : 3);
          int h = kind == "conveyor" ? (horiz ? 1 : rng.Int(4, 6)) : rng.Int(2, 3);
          var cells = new List<int[]>();
          for (int y = y0; y < y0 + h; y++) for (int x = x0; x < x0 + w; x++) cells.Add(new[] { x, y });
          if (!cells.TrueForAll((c) => inner(c[0], c[1]))) continue;
          int v = kind == "ice" ? G_ICE : kind == "poison" ? G_POISON : G_CONV + (horiz ? (rng.Chance(0.5) ? 0 : 1) : (rng.Chance(0.5) ? 2 : 3));
          foreach (var c in cells) m.Ground[c[1] * m.Tw + c[0]] = (byte)v;
          break;
        }
      }
    }
  }

  static void Decorate(Grid m, List<ProcRoom> rooms, Rng rng, ProcTheme theme) {
    Func<int, int, int, bool> has = (x, y, v) => Tget(m, x, y) == v;
    var cornerKinds = L("barrel", "plant", "plant", "crate");
    foreach (var r in rooms) {
      // факелы — на верхней (лицевой) стене, симметрично
      int ty = r.Y0 - 1;
      var xs = r.W >= 13 ? new List<int> { r.X0 + 2, r.X1 - 2 } : new List<int> { r.X0 + 1, r.X1 - 1 };
      if (r.Type == "boss") { xs.Add(r.Cx - 5); xs.Add(r.Cx + 5); }
      foreach (int x in xs) if (has(x, ty, WALL) && has(x, ty + 1, FLOOR)) m.Deco.Add(new ProcDeco { Type = "torch", Tx = x, Ty = ty, Wall = true });
      // витражи собора / знамёна тронного зала — между факелами
      if (theme != null && theme.Windows != null) foreach (int x in new[] { r.Cx - 4, r.Cx + 4 }) if (has(x, ty, WALL) && has(x, ty + 1, FLOOR)) m.Deco.Add(new ProcDeco { Type = theme.Windows, Tx = x, Ty = ty, Wall = true });
      // лианы, цепи — на свободных местах верхней стены
      if (theme != null && theme.Wall != null && theme.Wall.Count != 0) {
        var used = new HashSet<int>();
        foreach (var d in m.Deco) if (d.Wall && d.Ty == ty) used.Add(d.Tx);
        for (int x = r.X0 + 1; x <= r.X1 - 1; x++) {
          if (used.Contains(x) || used.Contains(x - 1) || used.Contains(x + 1) || !rng.Chance(0.42)) continue;
          if (has(x, ty, WALL) && has(x, ty + 1, FLOOR)) { m.Deco.Add(new ProcDeco { Type = rng.Pick(theme.Wall), Tx = x, Ty = ty, Wall = true }); used.Add(x); }
        }
      }
      // мелочи у стен (не на пути и не в дверях)
      if (r.Type == "combat" || r.Type == "start") {
        int[][] corners = { new[] { r.X0, r.Y0 }, new[] { r.X1, r.Y0 }, new[] { r.X0, r.Y1 }, new[] { r.X1, r.Y1 } };
        foreach (var c in corners) if (rng.Chance(0.55) && has(c[0], c[1], FLOOR)) {
          int x = c[0], y = c[1];
          Tset(m, x, y, BLOCK);
          string type = rng.Pick(cornerKinds);
          m.Deco.Add(IsBreakable(type) ? new ProcDeco { Type = type, Tx = x, Ty = y, Breakable = true, Room = r.Id } : new ProcDeco { Type = type, Tx = x, Ty = y, Block = true });
        }
        ScatterBreakables(m, r, rng);
      }
    }
  }

  // Тайлы → маска навигации и описание для NavGrid.
  static ProcMap ToNav(Grid m, string name, List<ProcRoom> rooms, ProcRoom startRoom) {
    int w = m.Tw * CPT, h = m.Th * CPT;
    var walk = new byte[w * h];
    for (int ty = 0; ty < m.Th; ty++) for (int tx = 0; tx < m.Tw; tx++) {
      if (m.T[ty * m.Tw + tx] != FLOOR) continue;
      for (int cy = 0; cy < CPT; cy++) for (int cx = 0; cx < CPT; cx++) walk[(ty * CPT + cy) * w + tx * CPT + cx] = 1;
    }
    var navRooms = rooms.ConvertAll((r) => new ProcNavRoom {
      Id = r.Id, Type = r.Type, X = (r.Cx + 0.5) * T, Y = (r.Cy + 0.5) * T, R = (Math.Min(r.W, r.H) / 2.0 - 0.5) * T,
      Rect = new double[] { r.X0 * T, r.Y0 * T, (r.X1 + 1) * T, (r.Y1 + 1) * T }, Gx = r.Gx, Gy = r.Gy, Links = r.Links.ConvertAll((o) => o.Id), Doors = r.Doors ?? new List<ProcDoor>(),
    });
    var st = startRoom != null ? new[] { (startRoom.Cx + 0.5) * T, (startRoom.Cy + 1.5) * T } : new[] { w * CELL / 2.0, h * CELL / 2.0 };
    return new ProcMap {
      Map = name, W = w, H = h, Cell = CELL, Scale = 1, ImgW = m.Tw * T, ImgH = m.Th * T, Start = st, Rooms = navRooms, Points = new OMap<double[]>(), WalkArr = walk,
      Proc = new ProcInfo { Tiles = m.T, Tw = m.Tw, Th = m.Th, T = T, Deco = m.Deco },
    };
  }

  // ---------- город ----------
  // Город «Небесная арка» клетками (как лобби): трава, мощёные улицы, площадь с фонтаном и кристаллом, собор на севере,
  // дома с дворами, пруд. Проходимость — по клеткам: дома, деревья, фонари и вода непроходимы, всё остальное — свободно.
  // Точки (мировые px): spawn — у южных ворот, crystal, church (двери собора), storage, smith (питомник), quest (стилист).
  public static ProcMap Town() {
    const int W = 50, H = 38, X0 = PAD, Y0 = PAD;
    var m = MakeGrid(W + PAD * 2, H + PAD * 2);
    m.Ground = new byte[m.Tw * m.Th];
    Fill(m, X0, Y0, X0 + W - 1, Y0 + H - 1, FLOOR);
    Action<int, int, int> gset = (rx, ry, v) => { int x = X0 + rx, y = Y0 + ry; if (x >= 0 && y >= 0 && x < m.Tw && y < m.Th) m.Ground[y * m.Tw + x] = (byte)v; };
    Action<int, int, int, int, int> gfill = (x0, y0, x1, y1, v) => { for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) gset(x, y, v); };
    Func<int, int, bool> free = (rx, ry) => Tget(m, X0 + rx, Y0 + ry) == FLOOR;
    Func<int, int, string, ProcDeco> block = (rx, ry, type) => { Tset(m, X0 + rx, Y0 + ry, BLOCK); var d = new ProcDeco { Type = type, Tx = X0 + rx, Ty = Y0 + ry, Block = true }; m.Deco.Add(d); return d; };
    Func<int, int, string, ProcDeco> deco = (rx, ry, type) => { var d = new ProcDeco { Type = type, Tx = X0 + rx, Ty = Y0 + ry }; m.Deco.Add(d); return d; };
    // постройка: прямоугольник клеток непроходим, рисунок — у середины нижнего ряда
    Func<int, int, int, int, string, ProcDeco> building = (cx, by, w, h, type) => {
      Fill(m, X0 + cx - (w - 1) / 2, Y0 + by - h + 1, X0 + cx + (w - 1) / 2, Y0 + by, BLOCK);
      var d = new ProcDeco { Type = type, Tx = X0 + cx, Ty = Y0 + by, Block = true }; m.Deco.Add(d); return d;
    };
    // улицы
    gfill(23, 8, 25, H - 1, 11);          // главная улица: от собора к южным воротам
    gfill(2, 19, W - 3, 20, 11);          // поперечная улица
    gfill(2, 9, W - 3, 10, 12);           // верхняя дорога вдоль домов
    gfill(2, 29, W - 3, 30, 12);          // нижняя дорога
    gfill(17, 14, 31, 24, 11);            // площадь
    foreach (var p in new[] { XY(6, 8), XY(40, 42) }) gfill(p[0], 15, p[1], 18, 12);   // дворы склада и питомника — к улице
    // клумбы по углам площади
    foreach (var p in new[] { XY(17, 14), XY(30, 14), XY(17, 23), XY(30, 23) }) gfill(p[0], p[1], p[0] + 1, p[1] + 1, 13);
    // собор, фонтан
    building(24, 7, 9, 4, "church");
    building(24, 18, 3, 2, "fountain");
    // дома: верхний ряд, склад и питомник, нижние кварталы
    foreach (var h in new object[][] {
      new object[] { 7, 7, "red" }, new object[] { 15, 7, "blue" }, new object[] { 33, 7, "green" }, new object[] { 41, 7, "red" },
      new object[] { 7, 14, "blue" }, new object[] { 41, 14, "green" }, new object[] { 9, 27, "red" }, new object[] { 17, 34, "green" },
      new object[] { 39, 27, "blue" }, new object[] { 32, 34, "bakery" } }) {
      if ((string)h[2] == "bakery") building((int)h[0], (int)h[1], 5, 2, "bakery");   // пекарня у южных ворот
      else building((int)h[0], (int)h[1], 5, 2, "house").Color = (string)h[2];
    }
    // склад: ящики и бочки во дворе; питомник: сено, корыто, овечки
    block(4, 16, "cratestack"); block(4, 17, "barrel"); block(10, 16, "sacks");
    block(44, 16, "hay"); block(45, 18, "trough"); deco(38, 17, "sheep"); deco(46, 17, "sleepcat");
    // пруд на юго-востоке
    for (int y = 32; y <= 35; y++) for (int x = 43; x <= 48; x++) if ((x - 45.5) * (x - 45.5) / 9 + (y - 33.5) * (y - 33.5) / 4 <= 1.05) { Tset(m, X0 + x, Y0 + y, BLOCK); gset(x, y, 3); }
    deco(42, 34, "reeds"); deco(47, 31, "reeds"); deco(42, 32, "flowerpots");
    block(12, 31, "well");
    // фонари вдоль главной улицы и у площади
    foreach (int y in new[] { 11, 26, 32 }) { block(22, y, "lamppost"); block(26, y, "lamppost"); }
    foreach (var p in new[] { XY(16, 14), XY(32, 14), XY(16, 24), XY(32, 24) }) block(p[0], p[1], "stonelantern");
    // скамейки у фонтана
    deco(20, 16, "bench"); deco(28, 16, "bench");
    // деревья и кусты по краям и между домами
    var trees = new[] { XY(1, 1), XY(1, 5), XY(1, 12), XY(1, 23), XY(1, 27), XY(1, 34), XY(48, 1), XY(48, 5), XY(48, 12), XY(48, 23), XY(48, 27), XY(3, 36), XY(11, 1), XY(19, 1), XY(29, 1), XY(37, 1), XY(12, 12), XY(20, 12), XY(28, 12), XY(36, 12),
      XY(13, 23), XY(35, 23), XY(5, 32), XY(24, 1), XY(44, 25), XY(27, 36), XY(21, 36), XY(45, 36) };
    for (int i = 0; i < trees.Length; i++) { int x = trees[i][0], y = trees[i][1]; if (free(x, y) && m.Ground[(Y0 + y) * m.Tw + X0 + x] == 0) block(x, y, i % 3 == 0 ? "moontree" : "sakura"); }
    var bushes = new[] { XY(3, 3), XY(10, 3), XY(18, 3), XY(30, 3), XY(38, 3), XY(46, 3), XY(3, 21), XY(46, 21), XY(14, 16), XY(34, 16), XY(21, 27), XY(27, 27), XY(3, 28), XY(46, 29), XY(15, 37), XY(35, 37) };
    foreach (var p in bushes) if (free(p[0], p[1])) deco(p[0], p[1], "bush");
    deco(35, 31, "flowerpots"); deco(14, 25, "beehive"); deco(30, 31, "wheelbarrow"); deco(6, 23, "scarecrow");
    // заполнение (нарисованный набор города): ларьки на площади, статуи у собора, фонари вдоль дорог, двор с бельём и огородом,
    // повозка у дороги, скворечники, розовые арки. {x, y, предмет, ширина в клетках} — все непроходимы, улицы и площадь свободны
    foreach (var f in new object[][] { new object[] { 20, 23, "mstall", 3 }, new object[] { 28, 23, "fruitstall", 3 }, new object[] { 31, 22, "applecrates", 1 }, new object[] { 21, 15, "flowercart", 1 }, new object[] { 19, 8, "catstatue", 1 }, new object[] { 29, 8, "catstatue", 1 }, new object[] { 29, 11, "townboard", 1 }, new object[] { 11, 8, "mailbox", 1 }, new object[] { 22, 28, "signpost", 1 }, new object[] { 12, 11, "streetlamp", 1 }, new object[] { 36, 11, "streetlamp", 1 }, new object[] { 12, 28, "streetlamp", 1 }, new object[] { 36, 28, "streetlamp", 1 }, new object[] { 5, 8, "flowerbarrel", 1 }, new object[] { 43, 8, "flowerbarrel", 1 }, new object[] { 9, 24, "laundry", 3 }, new object[] { 5, 25, "pumpkins", 1 }, new object[] { 43, 22, "vegbed", 1 }, new object[] { 33, 31, "wagon", 1 }, new object[] { 45, 11, "stump", 1 }, new object[] { 47, 15, "logpile", 1 }, new object[] { 18, 12, "birdhouse", 1 }, new object[] { 30, 12, "birdhouse", 1 }, new object[] { 36, 25, "rosearch", 1 }, new object[] { 12, 21, "rosearch", 1 } }) {
      int x = (int)f[0], y = (int)f[1], w = (int)f[3];
      if (!free(x, y)) continue;
      for (int i = -((w - 1) >> 1); i <= (w - 1) >> 1; i++) Tset(m, X0 + x + i, Y0 + y, BLOCK);
      m.Deco.Add(new ProcDeco { Type = (string)f[2], Tx = X0 + x, Ty = Y0 + y, Block = true });
    }
    var outp = ToNav(m, "proc_town", new List<ProcRoom>(), null);
    Func<int, int, double[]> P = (rx, ry) => new[] { (X0 + rx + 0.5) * T, (Y0 + ry + 0.5) * T };
    var pts = new OMap<double[]>();
    pts["spawn"] = P(24, 33); pts["crystal"] = P(24, 22); pts["church"] = P(24, 8); pts["storage"] = P(7, 17); pts["smith"] = P(38, 16); pts["quest"] = P(12, 24);
    outp.Points = pts;
    outp.Proc.Kind = "town";
    outp.Proc.ThemeKey = "town";
    outp.Proc.Ground = m.Ground;
    return outp;
  }

  // ---------- лобби ----------
  // Здание лобби из трёх комнат: зал (кристалл данжа, герои на постаментах, наставник, доска заданий, алтарь),
  // слева — кузница, справа — лавка, снизу — коридор с воротами в город.
  // Координаты точек — в мировых px (scale = 1).
  sealed class Placer {
    readonly Grid m; readonly int x0, y0;
    public Placer(Grid m, int x0, int y0) { this.m = m; this.x0 = x0; this.y0 = y0; }
    // точка в мировых px
    public double[] At(int tx, int ty) { return new[] { (x0 + tx + 0.5) * T, (y0 + ty + 0.5) * T }; }
    // непроходимый предмет
    public ProcDeco Block(int tx, int ty, string type) {
      Tset(m, x0 + tx, y0 + ty, BLOCK);
      var d = new ProcDeco { Type = type, Tx = x0 + tx, Ty = y0 + ty, Block = true };
      m.Deco.Add(d);
      return d;
    }
    // деталь без препятствия
    public ProcDeco Deco(int tx, int ty, string type) {
      var d = new ProcDeco { Type = type, Tx = x0 + tx, Ty = y0 + ty };
      m.Deco.Add(d);
      return d;
    }
    public void Rug(int tx, int ty, int w, int h, string color) { var d = Deco(tx, ty, "rug"); d.W = w; d.H = h; d.Color = color; }
    public void Torch(int tx) { Deco(tx, -1, "torch").Wall = true; }
    public void Sign(int tx, int ty, string text, string arrow, string info = null) { var d = Deco(tx, ty, "sign"); d.Text = text; d.Arrow = arrow; d.Info = info; }
  }
  static int[] XY(int x, int y) { return new[] { x, y }; }
  // Обжитое лобби: {x, y, предмет, вид} — вид ≥ 1 непроходимый (столько клеток в ширину, по центру), 0 — проходимый, -1 — на стене.
  static void Furnish(Grid m, int X0, int Y0, object[][] list) {
    foreach (var e in list) {
      int x = (int)e[0], y = (int)e[1], k = (int)e[3]; string type = (string)e[2];
      if (k == 0) m.Deco.Add(new ProcDeco { Type = type, Tx = X0 + x, Ty = Y0 + y, Soft = true });
      else if (k < 0) m.Deco.Add(new ProcDeco { Type = type, Tx = X0 + x, Ty = Y0 + y, Wall = true });
      else { for (int i = -(k - 1) / 2; i <= (k - 1) / 2; i++) Tset(m, X0 + x + i, Y0 + y, BLOCK); m.Deco.Add(new ProcDeco { Type = type, Tx = X0 + x, Ty = Y0 + y, Block = true }); }
    }
  }

  public static ProcMap Lobby(ProcLobbyOpts opts = null) {
    string season = opts != null ? opts.Season : null;
    if (season == "") season = null;
    const int HW = 31, HH = 21, SW = 15, SH = 13, CORR = 4;
    const int XS = PAD, XH = XS + SW + CORR, XR = XH + HW + CORR, YH = PAD + 1, YS = YH + (HH - SH) / 2;
    const int GW = 15, GH = 10, XG = XS, YG = YS + SH + CORR;   // оранжерея (сад) — под кузницей, конюшня — под лавкой
    var m = MakeGrid(XR + SW + PAD, Math.Max(YH + HH + CORR + 2, YG + GH + 1) + PAD);
    Fill(m, XH, YH, XH + HW - 1, YH + HH - 1, FLOOR);                 // зал
    Fill(m, XS, YS, XS + SW - 1, YS + SH - 1, FLOOR);                 // кузница
    Fill(m, XR, YS, XR + SW - 1, YS + SH - 1, FLOOR);                 // лавка
    const int cy = YH + (HH - 1) / 2, cx = XH + (HW - 1) / 2;
    Fill(m, XS + SW, cy - 1, XH - 1, cy + 1, FLOOR);                  // коридор в кузницу
    Fill(m, XH + HW, cy - 1, XR - 1, cy + 1, FLOOR);                  // коридор в лавку
    Fill(m, cx - 1, YH + HH, cx + 1, YH + HH + CORR - 1, FLOOR);      // коридор к воротам города
    Fill(m, XG, YG, XG + GW - 1, YG + GH - 1, FLOOR);                 // оранжерея
    Fill(m, XS + (SW - 1) / 2 - 1, YS + SH, XS + (SW - 1) / 2 + 1, YG - 1, FLOOR);   // проход из кузницы в оранжерею
    Fill(m, XR, YG, XR + GW - 1, YG + GH - 1, FLOOR);                 // конюшня
    Fill(m, XR + (SW - 1) / 2 - 1, YS + SH, XR + (SW - 1) / 2 + 1, YG - 1, FLOOR);   // проход из лавки в конюшню
    Placer H = new Placer(m, XH, YH), S = new Placer(m, XS, YS), R = new Placer(m, XR, YS);
    // --- зал ---
    H.Rug(13, 5, 5, 16, "red");
    for (int x = 12; x <= 18; x++) for (int y = 1; y <= 4; y++) H.Deco(x, y, "dais");
    H.Block(15, 3, "crystalbase");
    foreach (int x in new[] { 1, 2, 28, 29 }) H.Block(x, 0, "shelf");
    H.Block(5, 0, "fireplace").W = 3; H.Block(6, 0, "fireplace_part"); H.Block(7, 0, "fireplace_part");
    H.Block(23, 0, "fireplace").W = 3; H.Block(24, 0, "fireplace_part"); H.Block(25, 0, "fireplace_part");
    foreach (var p in new[] { XY(0, 20), XY(30, 20), XY(0, 4), XY(30, 4), XY(10, 0), XY(20, 0) }) H.Block(p[0], p[1], "plant");
    foreach (int x in new[] { 3, 9, 12, 18, 21, 27 }) H.Torch(x);
    H.Deco(15, -1, "banner").Wall = true;
    var heroSpots = new List<double[]>();
    foreach (var p in new[] { XY(3, 8), XY(7, 8), XY(3, 12), XY(7, 12), XY(5, 16), XY(27, 8), XY(23, 8), XY(27, 12), XY(23, 12), XY(25, 16) }) { H.Deco(p[0], p[1], "pedestal"); heroSpots.Add(H.At(p[0], p[1])); }
    H.Block(19, 12, "luckmachine").Station = true;   // автомат удачи (призы за монеты)
    if (season != null) {   // праздник: лавка напротив автомата удачи и украшения зала
      H.Block(11, 12, "fest_" + season).Station = true;
      string[] D4 = season == "autumn" ? new[] { "fest_pumpkin", "fest_lanternpost" } : season == "winter" ? new[] { "fest_snowman", "fest_tree" }
        : season == "spring" ? new[] { "fest_flowers", "fest_sakura" } : season == "summer" ? new[] { "fest_sunflower", "fest_flag" } : null;
      if (D4 == null) throw new InvalidOperationException("ProcGen.Lobby: неизвестный праздник " + season);   // в JS — TypeError на D4[0]
      foreach (var p in new[] { XY(1, 8), XY(29, 8), XY(1, 14), XY(29, 14) }) H.Block(p[0], p[1], D4[0]);
      foreach (var p in new[] { XY(10, 4), XY(20, 4) }) H.Block(p[0], p[1], D4[1]);
    }
    H.Rug(10, 16, 3, 3, "blue"); H.Rug(18, 16, 3, 3, "blue");
    // таблички над проходами
    H.Sign(-1, (HH - 1) / 2 - 2, I18n.T("Кузница"), "◀", "forge");
    H.Sign(HW, (HH - 1) / 2 - 2, I18n.T("Лавка"), "▶", "shop");
    if (opts == null || opts.Town) H.Sign((HW - 1) / 2 + 3, HH - 1, I18n.T("Город"), "▼", "town");   // пока город закрыт новичку — указателя нет
    // --- кузница: прилавок-наковальня, горн, стойки с оружием ---
    for (int x = 3; x <= 11; x++) { var d = S.Block(x, 4, "counter"); d.First = x == 3; d.Last = x == 11; }
    S.Block(1, 0, "forgedeco"); S.Block(2, 0, "forgedeco_part"); S.Block(3, 0, "forgedeco_part");
    S.Block(12, 0, "rack"); S.Block(13, 0, "rack");
    foreach (var p in new[] { XY(2, 9), XY(12, 9) }) S.Block(p[0], p[1], "anvil");
    foreach (var p in new[] { XY(0, 12), XY(14, 12) }) S.Block(p[0], p[1], "brazier");
    foreach (int x in new[] { 5, 9 }) S.Torch(x);
    S.Rug(5, 7, 5, 4, "red");
    // --- лавка: два прилавка, полки, бочки ---
    for (int x = 0; x <= 5; x++) { var d = R.Block(x, 4, "counter"); d.First = x == 0; d.Last = x == 5; }
    for (int x = 9; x <= 14; x++) { var d = R.Block(x, 4, "counter"); d.First = x == 9; d.Last = x == 14; }
    foreach (int x in new[] { 1, 2, 4, 10, 12, 13 }) R.Block(x, 0, "shelf");
    foreach (var p in new[] { XY(0, 12), XY(14, 12), XY(14, 8) }) R.Block(p[0], p[1], "barrel");
    R.Block(0, 8, "crate");
    foreach (int x in new[] { 7 }) R.Deco(x, -1, "banner").Wall = true;
    foreach (int x in new[] { 3, 11 }) R.Torch(x);
    R.Rug(5, 7, 5, 4, "blue");
    // --- оранжерея: шесть грядок, растения по углам, фонари ---
    var Gd = new Placer(m, XG, YG);
    var plots = new List<double[]>();
    var beds = new[] { XY(3, 3), XY(7, 3), XY(11, 3), XY(3, 7), XY(7, 7), XY(11, 7) };
    for (int i = 0; i < beds.Length; i++) { var d = Gd.Block(beds[i][0], beds[i][1], "gardenbed"); d.Station = true; d.Plot = i; plots.Add(Gd.At(beds[i][0], beds[i][1])); }
    foreach (var p in new[] { XY(0, 0), XY(14, 0), XY(0, 9), XY(14, 9) }) Gd.Block(p[0], p[1], "plant");
    foreach (int x in new[] { 4, 10 }) Gd.Torch(x);
    Gd.Rug(5, 4, 5, 2, "blue");
    S.Sign((SW - 1) / 2 + 2, SH - 1, I18n.T("Сад"), "▼", "garden");
    // --- конюшня: конюх у коновязи, сено, поилка, загородки; выбранный маунт стоит во дворе ---
    var St = new Placer(m, XR, YG);
    St.Block(3, 1, "stablepost").Station = true;
    foreach (var p in new[] { XY(0, 0), XY(1, 0), XY(13, 0), XY(14, 0), XY(0, 9), XY(14, 9) }) St.Block(p[0], p[1], "hay");
    St.Block(11, 1, "trough");
    foreach (int x in new[] { 0, 1, 2, 3, 11, 12, 13, 14 }) { var d = St.Block(x, 6, "fence"); d.First = x == 0 || x == 11; d.Last = x == 3 || x == 14; }
    foreach (int x in new[] { 4, 10 }) St.Torch(x);
    St.Rug(5, 3, 5, 5, "red");
    R.Sign((SW - 1) / 2 + 2, SH - 1, I18n.T("Конюшня"), "▼", "stable");
    // --- обжитое лобби: мебель, автоматы, растения, зверьки (нарисованные предметы assets/decor/lobby) ---
    // {x, y, предмет, вид}: вид ≥ 1 — непроходимый, столько клеток в ширину (по центру); 0 — проходимый; -1 — на стене (y = -1)
    Furnish(m, XH, YH, new object[][] { new object[] { 3, 0, "clock", 1 }, new object[] { 4, 0, "bookcase", 1 }, new object[] { 8, 0, "piano", 1 }, new object[] { 22, 0, "arcade", 1 }, new object[] { 26, 0, "jukebox", 1 }, new object[] { 27, 0, "drinkvend", 1 }, new object[] { 3, 3, "sofa", 3 }, new object[] { 3, 5, "teatable", 0 }, new object[] { 6, 4, "armchair", 1 }, new object[] { 1, 2, "floorlamp", 1 }, new object[] { 8, 4, "globe", 1 }, new object[] { 27, 3, "aquarium", 3 }, new object[] { 23, 2, "fridge", 1 }, new object[] { 22, 4, "cooler", 1 }, new object[] { 29, 2, "telescope", 1 }, new object[] { 21, 7, "dummy", 1 }, new object[] { 2, 19, "cafetable", 1 }, new object[] { 1, 17, "monstera", 1 }, new object[] { 7, 19, "catbed", 0 }, new object[] { 5, 19, "maptable", 1 }, new object[] { 28, 19, "trophycase", 1 }, new object[] { 22, 19, "shipmodel", 1 }, new object[] { 25, 19, "radio", 1 }, new object[] { 29, 17, "armchair", 1 }, new object[] { 9, 7, "slime", 0 }, new object[] { 24, 6, "robot", 0 }, new object[] { 4, -1, "skywindow", -1 }, new object[] { 10, -1, "painting", -1 }, new object[] { 13, -1, "wallclock", -1 }, new object[] { 17, -1, "poster", -1 }, new object[] { 20, -1, "worldmap", -1 }, new object[] { 26, -1, "skywindow", -1 } });
    Furnish(m, XS, YS, new object[][] { new object[] { 0, 6, "grindstone", 1 }, new object[] { 0, 9, "quench", 1 }, new object[] { 14, 10, "armorstand", 1 }, new object[] { 4, 0, "bellows", 1 }, new object[] { 10, 0, "coalpile", 1 }, new object[] { 3, 12, "cratestack", 1 }, new object[] { 11, 12, "swordbarrel", 1 }, new object[] { 7, -1, "toolrack", -1 }, new object[] { 12, -1, "swordshield", -1 } });
    Furnish(m, XR, YS, new object[][] { new object[] { 7, 0, "potionshelf", 1 }, new object[] { 0, 10, "sacks", 1 }, new object[] { 14, 10, "goldchest", 1 }, new object[] { 3, 12, "cart", 1 }, new object[] { 11, 12, "cratestack", 1 }, new object[] { 5, -1, "wallshelf", -1 }, new object[] { 9, -1, "dragonhead", -1 } });
    Furnish(m, XG, YG, new object[][] { new object[] { 0, 4, "beehive", 1 }, new object[] { 14, 5, "wheelbarrow", 1 }, new object[] { 5, 9, "bench", 1 }, new object[] { 9, 9, "flowerpots", 1 }, new object[] { 1, 5, "wateringcan", 0 }, new object[] { 12, 9, "sleepcat", 0 }, new object[] { 13, 2, "scarecrow", 1 }, new object[] { 2, -1, "herbs", -1 } });
    Furnish(m, XR, YG, new object[][] { new object[] { 2, 0, "saddlerack", 1 }, new object[] { 12, 0, "saddlerack", 1 }, new object[] { 12, 2, "bucket", 0 }, new object[] { 2, 8, "sheep", 0 }, new object[] { 12, 8, "sheep", 0 }, new object[] { 2, -1, "horseshoes", -1 }, new object[] { 12, -1, "horseshoes", -1 } });
    BuildWalls(m);
    var outp = ToNav(m, "proc_lobby", new List<ProcRoom>(), null);
    outp.Start = H.At(15, 18);
    var pts = new OMap<double[]>();
    pts["spawn"] = H.At(15, 18); pts["crystal"] = H.At(15, 3); pts["altar"] = H.At(11, 17); pts["quest"] = H.At(11, 9); pts["board"] = H.At(19, 17);
    pts["smith"] = S.At(7, 2); pts["merchant"] = R.At(3, 2); pts["grocer"] = R.At(11, 2);
    pts["townDoor"] = H.At(15, HH + CORR - 1); pts["fromTown"] = H.At(15, HH + 1); pts["luck"] = H.At(19, 12); pts["stable"] = St.At(3, 1); pts["mountYard"] = St.At(7, 4);
    if (season != null) pts["fest"] = H.At(11, 12);
    outp.Points = pts;
    outp.Plots = plots;   // грядки сада (точки — отдельно: NavGrid хранит в points только пары координат)
    outp.HeroSpots = heroSpots;
    outp.Proc.Kind = "lobby";
    return outp;
  }
}

}
