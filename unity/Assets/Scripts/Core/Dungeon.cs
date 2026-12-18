// Логика уровня данжа (порт src/core/dungeon.js): вход в любую комнату → барьер → волны → сундук; порядок свободный.
// Арена босса просыпается, когда зачищено нужное число комнат.
// Монстры спавнятся только на достижимых клетках внутри комнаты и не ближе 80px к герою.
// Режимы: story (выбранный уровень), rift (случайный разлом), abyss (бесконечная Бездна), rush («Только боссы»).
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class Room : Body {
  public string Id;
  public int Idx, Wave;
  public double Waves;
  public bool Boss, Cleared, Active, Elite, Free, Spawning, Early, EarlyDone;
  public RoomRegion Reg;
  public double[] Anchor;
  // процедурная карта: прямоугольник комнаты (мировые px) и её тип — combat | boss | trial; у нарисованных карт — null
  public double[] Rect;
  public string Type;
  public bool Trial;       // комната испытания: начинается только у печати, в зачистку уровня не входит
  public double[] Goal;    // куда ведёт цель «следующая комната» (roomGoal)
  public Room Clone() { return (Room)MemberwiseClone(); }
}

// Комната на мини-карте (dungeon.map): все комнаты процедурной карты, с особыми; посещённые и соседние видны.
public sealed partial class DungeonMapRoom {
  public bool Lit;   // туман над комнатой снят
  public string Id, Type;
  public int Gx, Gy;
  public double[] Rect;
  public List<string> Links;
  public double X, Y;
  public bool Visited;
  // Revealed (тайная комната открыта) ставит world.js revealSecret — поле части C (WorldProps.cs); здесь — в _PendingE.cs
}

public sealed partial class DungeonOpts { public string Mode; public List<string> StashRooms; public double Depth; public List<string> Bosses; }
public sealed partial class DungeonProgress { public double Cleared, Total, Depth; public bool Boss, Ready; }

public sealed partial class Dungeon {
  public readonly World W;
  public readonly string Mode;
  public readonly bool Proc;        // процедурная карта
  public double Depth;
  public List<string> BossIds;
  public List<Room> Rooms;
  public Room BossRoom;
  public List<string> Recent;
  public List<DungeonMapRoom> Map;  // null — нарисованная карта
  public List<Room> Trials;         // null — нарисованная карта
  public List<Room> All;
  public string Finale;             // boss | mini | exit
  public Room Active;
  public Enemy Boss;
  public bool Finished;
  public double MsgCd;
  public FlowField ObjFlow;
  public Body Objective;
  public double ObjTimer;
  public double Need = double.NaN;  // в JS у Бездны undefined: здесь NaN (сравнения с ним ложны, как с undefined)
  public byte[] Seal;               // печать арены: клетки её дверей; null — нарисованная карта
  public DungeonMapRoom Current;    // комната под героем (мини-карта)
  public bool BossOpened;

  public Dungeon(World world, DungeonOpts opts = null) {
    opts = opts ?? new DungeonOpts();
    W = world;
    Mode = string.IsNullOrEmpty(opts.Mode) ? "story" : opts.Mode;
    var L = world.Level; var nav = world.Nav;
    var byId = new OMap<NavRoom>();
    foreach (var r in nav.Rooms) byId[r.Id] = r;
    // при 3–5 героях в пати — дополнительная волна в каждой комнате
    int extra = world.Heroes.Count >= 3 ? 1 : 0;
    Func<string, int, Room> mk = (id, i) => {
      var r = byId[id];
      if (r == null) throw new Exception(T("Комната ") + id + T(" не найдена на карте ") + nav.Map);
      return new Room { Id = id, X = r.X, Y = r.Y, R = r.R, Idx = i, Boss = false, Cleared = false, Active = false, Waves = U.Or(L.Waves, 2) + extra, Wave = 0, Elite = false };
    };
    Proc = nav.Proc != null;
    if (Proc) {
      // процедурная карта: боевые комнаты в любом порядке, арена открывается последней
      var combat = nav.Rooms.FindAll((r) => r.Type == "combat");
      Rooms = new List<Room>();
      for (int i = 0; i < combat.Count; i++) { var rm = mk(combat[i].Id, i); rm.Rect = combat[i].Rect; rm.Type = "combat"; Rooms.Add(rm); }
      var br = nav.Rooms.Find((r) => r.Type == "boss");
      BossRoom = mk(br.Id, 0); BossRoom.Rect = br.Rect; BossRoom.Boss = true; BossRoom.Type = "boss"; BossRoom.Idx = Mode == "abyss" ? -1 : 0;
      if (Mode == "abyss") { Depth = opts.Depth; BossIds = opts.Bosses; Recent = new List<string>(); }
      // все комнаты карты (с особыми) — для мини-карты: посещённые и соседние видны
      Map = nav.Rooms.ConvertAll((r) => new DungeonMapRoom { Id = r.Id, Type = r.Type, Gx = r.Gx, Gy = r.Gy, Rect = r.Rect, Links = r.Links, X = r.X, Y = r.Y, Visited = r.Type == "start" });
      // туман (как в Soul Knight): открытые клетки карты (1 — видна). Сначала — стартовая комната и её коридоры; вошёл в коридор —
      // открывается комната на другом его конце (её видно, пока идёшь). FogAt — когда клетка открылась
      // (рендер проявляет её за FOG_FADE с), FogVer растёт при каждом изменении (рендер перерисовывает туман).
      Fog = new byte[nav.Proc.Tw * nav.Proc.Th]; FogAt = new float[nav.Proc.Tw * nav.Proc.Th]; FogVer = 0; FogEnd = 0;
      Corr = Corridors(nav.Proc, Map); CorrOpen = new HashSet<int>(); CorrRooms = CorridorRooms(nav.Proc, Corr, Map);
      foreach (var r in Map) if (r.Visited) FogRoom(r);
      // комнаты испытаний: начинаются только у печати (startTrial), в зачистку уровня не входят
      Trials = nav.Rooms.FindAll((r) => r.Type == "trial").ConvertAll((r) => { var rm = mk(r.Id, 4); rm.Rect = r.Rect; rm.Type = "trial"; rm.Trial = true; rm.Waves = 3 + extra; rm.Elite = true; return rm; });
    } else if (Mode == "abyss") {
      Depth = opts.Depth;
      BossIds = opts.Bosses;
      Rooms = new List<Room>();
      for (int i = 0; i < nav.Rooms.Count; i++) Rooms.Add(mk(nav.Rooms[i].Id, i));
      var biggest = U.StableSort(new List<Room>(Rooms), (a, b) => U.Cmp(b.R, a.R))[0];
      BossRoom = biggest.Clone(); BossRoom.Boss = true; BossRoom.Idx = -1;
      Recent = new List<string>();
    } else {
      // бой запускается в любой комнате карты; для арены нужно зачистить столько комнат, сколько задано уровнем
      foreach (var id in L.Rooms) if (byId[id] == null) throw new Exception(T("Комната ") + id + T(" не найдена на карте ") + nav.Map);
      Rooms = new List<Room>();
      int ri = 0;
      foreach (var r in nav.Rooms) if (r.Id != L.Boss.Room) Rooms.Add(mk(r.Id, ri++));
      var br = byId[L.Boss.Room];
      if (br == null) throw new Exception(T("Арена ") + L.Boss.Room + T(" не найдена на карте ") + nav.Map);
      BossRoom = new Room { Id = br.Id, X = br.X, Y = br.Y, R = br.R, Boss = true, Cleared = false, Active = false, Waves = U.Or(L.Waves, 2) + extra, Wave = 0, Idx = 0 };
    }
    All = new List<Room>(Rooms) { BossRoom };
    // финал уровня в сюжете: босс только на x.5, мини-босс на x.3, иначе портал дальше (разлом и Бездна — с боссом)
    Finale = Mode == "story" ? (!string.IsNullOrEmpty(L.Finale) ? L.Finale : "boss") : "boss";
    Active = null;
    Boss = null;
    Finished = false;
    MsgCd = 0;
    ObjFlow = new FlowField(nav, World.PLAYER_R);
    Objective = null; ObjTimer = 0;
    // пол каждой комнаты (по стенам карты) и её двери
    foreach (var room in All) room.Reg = room.Rect != null ? nav.RectRegion(room.Rect) : nav.ComputeRoomRegion(room);
    if (Trials != null) foreach (var room in Trials) room.Reg = nav.RectRegion(room.Rect);
    if (Proc) {
      // арена — после комнат пути к ней; 1–2 боковые можно пропустить (карты без BossNeed — все)
      if (Mode != "abyss") Need = Math.Min(Rooms.Count, nav.Proc.BossNeed != 0 ? nav.Proc.BossNeed : Rooms.Count);
      // «Только боссы»: проходная комната пуста, арена открыта сразу
      if (Mode == "rush") { foreach (var r in Rooms) { r.Cleared = true; r.Free = true; } Need = 0; }
      // печать арены: клетки её дверей непроходимы, пока не зачищены все комнаты
      Seal = new byte[nav.W * nav.H];
      foreach (var d in BossRoom.Reg.Doors) foreach (int i in d.Cells) Seal[i] = 1;
      Stations.Setup(world, this, nav);
    } else if (Mode != "abyss") {
      // комната, в которой герой появляется, не запирает его сразу
      foreach (var room in Rooms) if (InsideRoom(room, world.Player)) { room.Cleared = true; room.Free = true; }
      Need = Math.Max(1, Math.Min(L.Rooms.Count, Rooms.FindAll((r) => !r.Free).Count));
    }
    // закрытая комната: всё за её дверями — стена для всех существ и снарядов
    world.InitBreakables();
    Env.InitTraps(world);
    Env.InitSurfaces(world);
    nav.ExtraBlockR = (x, y, r) => {
      if (world.BkGrid.Count != 0 && world.BkAt(x, y, r) != null) return true;   // целые ящики, бочки и вазы
      var a = Active;
      if (a != null) return !nav.InRegion(a.Reg, x, y);
      if (Seal != null && Sealed()) { int cx = nav.Cx(x), cy = nav.Cy(y); return nav.Inside(cx, cy) && Seal[cy * nav.W + cx] == 1; }
      return false;
    };
    world.OnEnemyKilled = (e) => OnKill(e);
    if (opts.StashRooms != null) PlaceStashes(opts.StashRooms, byId);
  }

  // Тайники разлома: сундуки в комнатах вне маршрута.
  public void PlaceStashes(List<string> ids, OMap<NavRoom> byId) {
    var w = W; var L = w.Level;
    foreach (var id in ids) {
      var r = byId[id]; if (r == null) continue;
      var pt = w.Nav.SafeDrop(r.X, r.Y, 12); if (pt == null) continue;
      var contents = new List<ChestItem> { new ChestItem { Kind = "coin", N = U.Round(30 * (1 + 0.3 * (L.Lvl - 1))) } };
      contents.Add(new ChestItem { Kind = "item", Id = FloorMat(), N = 2 });
      if (w.Rng.Chance(0.25)) contents.Add(new ChestItem { Kind = "weapon", Id = RandomWeapon(w, L.Floor, false), N = 1 });
      w.Chests.Add(new Chest { Stash = true, X = pt[0], Y = pt[1], Opened = false, OpenT = 0, Contents = contents });
    }
  }
  public string FloorMat() {
    var w = W;
    var mats = w.D.Materials.Keys.FindAll((m) => w.D.Materials[m].Floor == w.Level.Floor && !m.Contains("heart") && !m.Contains("core"));
    return w.Rng.Pick(mats);
  }

  // Арена запечатана: сюжет/разлом — пока не зачищены все боевые комнаты; Бездна — пока глубина не кратна боссу.
  public bool Sealed() {
    if (BossRoom.Cleared || Finished) return false;
    if (Mode == "abyss") return Depth % W.D.Sys.Abyss.BossEvery != 0;
    return !BossReady();
  }

  public byte[] Fog;   // null — без тумана (нарисованная карта)
  public float[] FogAt;   // когда клетка открылась (w.time; в JS Float32Array)
  public int FogVer;
  public double FogEnd;   // до какого времени идёт проявление
  public const double FOG_FADE = 0.45;   // за сколько секунд проявляется открытая часть карты
  short[] Corr; HashSet<int> CorrOpen; List<List<DungeonMapRoom>> CorrRooms;
  // Какие комнаты соединяет каждый коридор: комнаты, чья рамка (со стенами) касается клеток коридора.
  static List<List<DungeonMapRoom>> CorridorRooms(ProcInfo P, short[] id, List<DungeonMapRoom> rooms) {
    int T = P.T, n = 0;
    foreach (var c in id) if (c + 1 > n) n = c + 1;
    var outp = new List<List<DungeonMapRoom>>();
    for (int c = 0; c < n; c++) outp.Add(new List<DungeonMapRoom>());
    foreach (var r in rooms) {
      int x0 = Math.Max(0, (int)Math.Floor(r.Rect[0] / T) - 1), y0 = Math.Max(0, (int)Math.Floor(r.Rect[1] / T) - 1);
      int x1 = Math.Min(P.Tw - 1, (int)Math.Ceiling(r.Rect[2] / T)), y1 = Math.Min(P.Th - 1, (int)Math.Ceiling(r.Rect[3] / T));
      for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) {
        int c = id[y * P.Tw + x];
        if (c >= 0 && !outp[c].Contains(r)) outp[c].Add(r);
      }
    }
    return outp;
  }
  bool fogDirty;
  // Коридоры процедурной карты: связные куски проходимого пола вне комнат. Номер куска на клетку (−1 — не коридор).
  static short[] Corridors(ProcInfo P, List<DungeonMapRoom> rooms) {
    int T = P.T, n = P.Tw * P.Th; var inRoom = new bool[n]; var id = new short[n];
    for (int i = 0; i < n; i++) id[i] = -1;
    foreach (var r in rooms) {
      int x0 = Math.Max(0, (int)Math.Floor(r.Rect[0] / T)), y0 = Math.Max(0, (int)Math.Floor(r.Rect[1] / T));
      int x1 = Math.Min(P.Tw - 1, (int)Math.Ceiling(r.Rect[2] / T) - 1), y1 = Math.Min(P.Th - 1, (int)Math.Ceiling(r.Rect[3] / T) - 1);
      for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) inRoom[y * P.Tw + x] = true;
    }
    Func<int, bool> open = (i) => (P.Tiles[i] == ProcGen.FLOOR || P.Tiles[i] == ProcGen.BLOCK) && !inRoom[i];
    short k = 0; var st = new Stack<int>();
    for (int s = 0; s < n; s++) {
      if (id[s] >= 0 || !open(s)) continue;
      st.Push(s); id[s] = k;
      while (st.Count > 0) {
        int i = st.Pop(), x = i % P.Tw, y = i / P.Tw;
        if (x > 0 && id[i - 1] < 0 && open(i - 1)) { id[i - 1] = k; st.Push(i - 1); }
        if (x < P.Tw - 1 && id[i + 1] < 0 && open(i + 1)) { id[i + 1] = k; st.Push(i + 1); }
        if (y > 0 && id[i - P.Tw] < 0 && open(i - P.Tw)) { id[i - P.Tw] = k; st.Push(i - P.Tw); }
        if (y < P.Th - 1 && id[i + P.Tw] < 0 && open(i + P.Tw)) { id[i + P.Tw] = k; st.Push(i + P.Tw); }
      }
      k++;
    }
    return id;
  }
  // Открыть клетку тумана (запоминается время — рендер её проявляет).
  void FogOpen(int i) { if (Fog[i] == 0) { Fog[i] = 1; FogAt[i] = (float)W.Time; fogDirty = true; } }
  // Открыть коридор целиком: его пол и стены вокруг (две клетки сверху — верх стены).
  void FogCorr(int c) {
    var P = W.Nav.Proc;
    for (int i = 0; i < Corr.Length; i++) {
      if (Corr[i] != c) continue;
      int x = i % P.Tw, y = i / P.Tw;
      for (int yy = Math.Max(0, y - 2); yy <= Math.Min(P.Th - 1, y + 1); yy++) for (int xx = Math.Max(0, x - 1); xx <= Math.Min(P.Tw - 1, x + 1); xx++) FogOpen(yy * P.Tw + xx);
    }
  }
  // Открыть комнату целиком (со стенами вокруг).
  public void FogRoom(DungeonMapRoom r) {
    var P = W.Nav.Proc; int T = P.T;
    int x0 = Math.Max(0, (int)Math.Floor(r.Rect[0] / T) - 1), y0 = Math.Max(0, (int)Math.Floor(r.Rect[1] / T) - 2);
    int x1 = Math.Min(P.Tw - 1, (int)Math.Ceiling(r.Rect[2] / T)), y1 = Math.Min(P.Th - 1, (int)Math.Ceiling(r.Rect[3] / T));
    for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) FogOpen(y * P.Tw + x);
    r.Lit = true;
    for (int c = 0; c < CorrRooms.Count; c++) if (CorrRooms[c].Contains(r) && !CorrOpen.Contains(c)) { CorrOpen.Add(c); FogCorr(c); }
  }
  // Видна ли точка (туман открыт). Без тумана — всё видно.
  public bool Seen(double x, double y) {
    if (Fog == null) return true;
    var P = W.Nav.Proc; int tx = (int)Math.Floor(x / P.T), ty = (int)Math.Floor(y / P.T);
    return tx < 0 || ty < 0 || tx >= P.Tw || ty >= P.Th || Fog[ty * P.Tw + tx] == 1;
  }
  public void Update(double dt) {
    var w = W; var p = w.Player;
    MsgCd -= dt;
    if (Fog != null) {
      // герой вошёл в коридор — открыт весь коридор; шагнул в комнату — вся комната
      var P = w.Nav.Proc; int T = P.T;
      foreach (var h in w.Heroes) {
        if (h.Dead) continue;
        int tx = (int)Math.Floor(h.X / T), ty = (int)Math.Floor(h.Y / T);
        if (tx < 0 || ty < 0 || tx >= P.Tw || ty >= P.Th) continue;
        int c = Corr[ty * P.Tw + tx];
        if (c >= 0) {
          if (!CorrOpen.Contains(c)) { CorrOpen.Add(c); FogCorr(c); }
          foreach (var r in CorrRooms[c]) if (!r.Lit) FogRoom(r);   // из коридора видна комната на другом конце
        }
        foreach (var r in Map) if (!r.Lit && h.X >= r.Rect[0] && h.X < r.Rect[2] && h.Y >= r.Rect[1] && h.Y < r.Rect[3]) FogRoom(r);
      }
      if (fogDirty) { fogDirty = false; FogVer++; FogEnd = w.Time + FOG_FADE; }
    }
    if (Map != null) {
      // мини-карта: отмечаем комнату под героем; у запечатанной арены — подсказка
      var cur = Map.Find((r) => p.X >= r.Rect[0] && p.X < r.Rect[2] && p.Y >= r.Rect[1] && p.Y < r.Rect[3]);
      Current = cur;
      // тёмная комната: рендер гасит свет, автоприцел видит только ближних врагов
      bool dark = cur != null && ((w.Nav.Proc.DarkRooms != null && w.Nav.Proc.DarkRooms.Contains(cur.Id)) || (w.AllDark && cur.Type == "combat"));
      if (dark && !w.InDark && !(w.Tips != null && w.Tips["dark"])) {
        if (w.Tips == null) w.Tips = new OMap<bool>();
        w.Tips["dark"] = true;
        w.Emit("msg", new GameEvent { Text = T("Тёмная комната — враги видны только рядом") });
      }
      w.InDark = dark;
      if (cur != null && !cur.Visited) { cur.Visited = true; FogRoom(cur); FogVer++; }
      if (Seal != null && Sealed() && MsgCd <= 0) {
        if (BossRoom.Reg.Doors.Exists((d) => U.Dist(d.X, d.Y, p.X, p.Y) < 70)) {
          MsgCd = 4;
          var pg = Progress();
          w.Emit("msg", new GameEvent { Text = Mode == "abyss" ? T("Арена откроется на глубине, кратной ") + U.Str(w.D.Sys.Abyss.BossEvery) : T("Арена запечатана: зачистите все комнаты (") + U.Str(pg.Cleared) + "/" + U.Str(pg.Total) + ")" });
          w.Emit("sfx", new GameEvent { Name = "lock" });
        }
      }
    }
    // порядок свободный: двери закрываются в любой незачищенной комнате, когда герой прошёл внутрь
    if (Active == null && !Finished && !w.AwaitChoice) {
      var r = RoomAt(p);
      if (r != null) Enter(r);
    }
    if (Active != null && (!Active.Boss || Active.Early)) {
      var room = Active;
      int alive = 0;
      for (int i = 0; i < w.Enemies.Count; i++) if (!w.Enemies[i].Dead) alive++;
      if (alive == 0 && !room.Spawning) {
        if (room.Wave < room.Waves) SpawnWave(room);
        else ClearRoom(room);
      }
    }
    UpdateObjective(dt);
  }

  public bool InsideRoom(Room room, Body e) {
    var nav = W.Nav; int cx = nav.Cx(e.X), cy = nav.Cy(e.Y);
    if (!nav.Inside(cx, cy)) return false;
    int i = cy * nav.W + cx; var reg = room.Reg;
    return reg.Region[i] == 1 && reg.DoorDist[i] >= Math.Min(3, Math.Ceiling(reg.MaxDoorDist / 2.0));
  }

  // Сколько комнат зачищено в этом заходе (стартовая не считается; ранний бой на арене считается).
  public int ClearedCount() { return Rooms.FindAll((r) => r.Cleared && !r.Free).Count + (BossRoom.EarlyDone ? 1 : 0); }
  public bool BossReady() { return ClearedCount() >= Need; }

  // Незачищенная комната, в которой стоит герой; арена до готовности — обычная комната с волнами.
  public Room RoomAt(Body p) {
    if (Mode == "abyss") return AbyssRoomAt(p);
    foreach (var r in Rooms) {
      if (r.Cleared || !InsideRoom(r, p)) continue;
      r.Idx = ClearedCount(); r.Wave = 0;
      r.Elite = ClearedCount() == Need - 1;
      return r;
    }
    var B = BossRoom;
    if (B.Cleared || !InsideRoom(B, p)) return null;
    if (BossReady()) { B.Early = false; return B; }
    if (B.EarlyDone || Proc) return null;
    B.Early = true; B.Idx = ClearedCount(); B.Wave = 0;
    return B;
  }

  // Бездна: глубина начинается в любой из недавно не посещённых комнат; каждая десятая — босс на арене.
  public Room AbyssRoomAt(Body p) {
    var A = W.D.Sys.Abyss; bool boss = Depth % A.BossEvery == 0;
    Room r = null;
    if (boss) { if (InsideRoom(BossRoom, p)) r = BossRoom; }
    else r = Rooms.Find((x) => !Recent.Contains(x.Id) && x.Id != BossRoom.Id && InsideRoom(x, p));
    if (r == null) return null;
    PrepareAbyss(r, boss);
    return r;
  }
  public void PrepareAbyss(Room r, bool boss) {
    var w = W; var A = w.D.Sys.Abyss;
    r.Cleared = false;
    if (!boss) {
      r.Wave = 0; r.Waves = w.Rng.Int(2, 3); r.Elite = Depth % A.EliteEvery == 0; r.Idx = (int)Depth - 1;
      Recent.Add(r.Id);
      if (Recent.Count > Math.Max(1, Rooms.Count - 2)) Recent.RemoveAt(0);
    }
    w.Mod.Hp = 1 + A.Hp * Depth; w.Mod.Dmg = 1 + A.Dmg * Depth;
  }

  // Ближайшая цель (мини-карта и боты; на экране стрелки нет).
  public Room NextRoom() {
    var p = W.Player;
    Func<List<Room>, Room> near = (list) => { U.StableSort(list, (a, b) => U.Cmp(U.Dist2(a.X, a.Y, p.X, p.Y), U.Dist2(b.X, b.Y, p.X, p.Y))); return list.Count > 0 ? list[0] : null; };
    if (Mode == "abyss") {
      if (Depth % W.D.Sys.Abyss.BossEvery == 0) return BossRoom;
      return near(Rooms.FindAll((r) => !Recent.Contains(r.Id) && r.Id != BossRoom.Id)) ?? Rooms[0];
    }
    if (BossRoom.Cleared) return null;
    if (BossReady()) return BossRoom;
    return near(Rooms.FindAll((r) => !r.Cleared));
  }

  public void Enter(Room room) {
    var w = W;
    Active = room;
    room.Active = true;
    // двери закрыты: передвижение, спавн и лут — только по полу этой комнаты
    w.Nav.LocalReach = room.Reg.Region;
    // союзники, оставшиеся за дверями, переносятся к игроку
    foreach (var h in w.Heroes) {
      if (h == w.Player || w.Nav.InRegion(room.Reg, h.X, h.Y)) continue;
      var pt = w.Nav.RandomSpawn(w.Rng, w.Player.X, w.Player.Y, 70, h.R, null, 0);
      if (pt != null) { h.X = pt[0]; h.Y = pt[1]; h.Dash = null; w.Emit("fx", new GameEvent { Kind = "poof", X = h.X, Y = h.Y - 20, Color = "#9fe3ff" }); }
    }
    w.Emit("sfx", new GameEvent { Name = "lock" });
    w.Emit("roomLock", new GameEvent { Room = room });
    if (room.Boss && !room.Early && Finale == "mini") { SpawnMini(room); return; }
    if (room.Boss && !room.Early) {
      var L = w.Level;
      string bossId = Mode == "abyss" ? w.Rng.Pick(BossIds) : L.Boss.Id;
      var def = w.D.Bosses[bossId];
      w.Emit("banner", new GameEvent { Text = def.Name, Sub = Mode == "abyss" ? T("Глубина ") + U.Str(Depth) : L.Name + " · " + L.Id, BossFlag = true });
      room.Spawning = true;
      w.After(1.0, () => {
        var pt = w.Nav.SafeDrop(room.X, room.Y, def.R + 2) ?? new[] { room.X, room.Y };
        var b = Bosses.Make(w, bossId, pt[0], pt[1], room);
        w.Enemies.Add(b);
        Boss = b;
        room.Spawning = false;
        w.Emit("fx", new GameEvent { Kind = "portal", X = b.X, Y = b.Y, Big = true });
        w.Emit("bossStart", new GameEvent { Boss = b });
      });
    } else {
      w.Emit("msg", new GameEvent { Text = Mode == "abyss" ? T("Глубина ") + U.Str(Depth) + (room.Elite ? T(": элитная комната!") : "") : T("Двери закрыты: отразите волны!") });
      SpawnWave(room);
    }
  }

  // Мини-босс: усиленный страж уровня (крупнее, крепче, со своим приёмом) и двое помощников.
  public void SpawnMini(Room room) {
    var w = W; var L = w.Level; var def = w.D.Enemies[L.Elite];
    w.Emit("banner", new GameEvent { Text = T("Мини-босс: ") + def.Name, Sub = L.Name + " · " + L.Id, BossFlag = true });
    room.Spawning = true;
    w.After(1.0, () => {
      var pt = w.Nav.SafeDrop(room.X, room.Y, Math.Ceiling(def.R * 2) + 2) ?? new[] { room.X, room.Y };
      var e = AI.MakeEnemy(w, L.Elite, pt[0], pt[1], new EnemyOpts { Elite = true, HpMul = 2.4, Scale = 1.45, Name = T("Мини-босс: ") + def.Name });
      e.Mini = true; e.Room = room; e.DmgMul *= 1.15;
      w.Enemies.Add(e);
      Boss = e;
      for (int i = 0; i < 2; i++) {
        var q = w.Nav.RandomSpawn(w.Rng, room.X, room.Y, room.R, 14, w.Player, 90, (x, y) => room.Reg.DoorDist[w.Nav.Cy(y) * w.Nav.W + w.Nav.Cx(x)] >= 3);
        if (q != null) { var m = AI.MakeEnemy(w, w.Rng.Pick(L.Enemies), q[0], q[1]); m.Room = room; w.Enemies.Add(m); }
      }
      room.Spawning = false;
      w.Emit("fx", new GameEvent { Kind = "portal", X = e.X, Y = e.Y, Big = true });
      w.Emit("bossStart", new GameEvent { Boss = e });
    });
  }

  struct WaveEntry { public string Id; public bool Elite; }

  public void SpawnWave(Room room) {
    var w = W; var L = w.Level;
    room.Wave++;
    room.Spawning = true;
    // больше врагов в каждой следующей комнате; в последней — элитный страж
    double n = U.Or(L.PerWave, 3) + Math.Min(2, room.Idx) + (room.Wave - 1) + (w.D.Sys.Difficulty != null ? U.Or(w.D.Sys.Difficulty.ExtraPerWave, 0) : 0);
    if (Mode == "abyss") n = U.Or(L.PerWave, 3) + Math.Floor(Depth / w.D.Sys.Abyss.PerWaveEvery);
    var pool = L.Enemies;
    var types = new List<WaveEntry>();
    for (int i = 0; i < n; i++) types.Add(new WaveEntry { Id = w.Rng.Pick(pool) });
    if (room.Elite && room.Wave == room.Waves && !string.IsNullOrEmpty(L.Elite)) types.Add(new WaveEntry { Id = L.Elite, Elite = true });
    if (room.Trial && room.Wave == room.Waves && !string.IsNullOrEmpty(L.Elite)) types.Add(new WaveEntry { Id = L.Elite, Elite = true });   // в испытании стражей двое
    // стая: к каждому волку — ещё один (не больше двух лишних на волну)
    int pack = 0;
    foreach (var t in types.ToArray()) {
      var d = !t.Elite ? w.D.Enemies[t.Id] : null;
      if (d != null && d.Traits != null && d.Traits.Contains("pack") && pack < 2) { types.Add(t); pack++; }
    }
    double affixLeft = Math.Ceiling(n * U.Or(w.AffixCap, 0.5));
    double aRate = room.Trial ? Math.Max(0.5, U.Or(w.AffixRate, 0)) : w.AffixRate;
    w.After(0.4, () => {
      foreach (var t in types) {
        string typeId = t.Id; var def = w.D.Enemies[typeId];
        double scale = t.Elite ? w.D.EnemyScaling.EliteScale : 1;
        // по всему полу комнаты, но не в дверных проёмах
        var reg = room.Reg; var nav = w.Nav;
        var pt = nav.RandomSpawn(w.Rng, room.X, room.Y, room.R * 1.25, Math.Ceiling(def.R * scale) + 3, w.Player, 80,
          (x, y) => reg.DoorDist[nav.Cy(y) * nav.W + nav.Cx(x)] >= 3);
        if (pt == null) continue;
        var e = AI.MakeEnemy(w, typeId, pt[0], pt[1], new EnemyOpts { Elite = t.Elite });
        e.Room = room;
        if (U.Truthy(w.EnemySpeed)) e.Speed *= w.EnemySpeed;   // испытание недели «Спешка»
        // разлом перераспределяет стихии обычных врагов (значок, урон и эффект следуют за новой стихией)
        if (w.RandomEl) e.El = w.Rng.Pick(w.D.Elements.Keys);
        if (U.Truthy(aRate) && affixLeft > 0 && w.Rng.Chance(aRate)) { Modes.ApplyAffix(w, e, Modes.RollAffix(w)); affixLeft--; }
        // сюжет: страж уровня со 2-го этажа (или на ступени выше 1) получает особое свойство
        else if (t.Elite && w.Mode == "story" && string.IsNullOrEmpty(e.Affix) && (L.Floor >= 2 || w.Tier > 1)) Modes.ApplyAffix(w, e, Modes.RollAffix(w));
        w.Enemies.Add(e);
        w.Emit("fx", new GameEvent { Kind = "portal", X = pt[0], Y = pt[1] });
      }
      room.Spawning = false;
      if (room.Wave > 1) w.Emit("msg", new GameEvent { Text = T("Волна ") + room.Wave + "/" + U.Str(room.Waves) });
    });
  }

  public void ClearRoom(Room room) {
    var w = W; var p = w.Player;
    if (room.Early) { room.Early = false; room.EarlyDone = true; } else room.Cleared = true;
    room.Active = false;
    Active = null;
    w.Nav.SetLocalReach(null);
    w.EndFight();
    w.Emit("sfx", new GameEvent { Name = "unlock" });
    w.Emit("roomClear", new GameEvent { Room = room });
    // сундук в центре комнаты (на проходимой клетке)
    var pt = w.Nav.SafeDrop(room.X, room.Y, 12) ?? new[] { p.X, p.Y };
    var chest = new Chest { X = pt[0], Y = pt[1], Opened = false, OpenT = 0, Rare = room.Trial };
    chest.Contents = room.Trial ? TrialChest() : RoomChest(room);
    w.Chests.Add(chest);
    if (room.Trial) {
      w.Profile.Stats["trials"] = U.Or(w.Profile.Stats["trials"], 0) + 1;
      w.Emit("banner", new GameEvent { Text = T("Испытание пройдено!"), Sub = T("Редкий сундук открыт для вас") });
      w.Emit("sfx", new GameEvent { Name = "rare" });
      return;
    }
    if (Mode == "abyss") {
      double shards = 1 + Math.Floor(Depth / 5);
      w.Profile.Shards += shards; w.RunStats.Shards = U.Or(w.RunStats.Shards, 0) + shards;
      Depth++;
      OfferBlessing();
      return;
    }
    // задание «Лунный спутник»: раненый зверёк появляется в первой зачищенной комнате этажа 2
    var q = w.Profile.Quests.Active;
    if (q != null && q.Id == "q_moon" && !U.Truthy(q.Step) && w.Level.Floor == 2 && !w.Props.Exists((o) => o.Type == "wounded")) {
      var sp = w.Nav.SafeDrop(room.X + 40, room.Y + 30, 12) ?? pt;
      w.Props.Add(new Prop { Type = "wounded", Icon = "🦊", Label = T("Помочь раненому зверьку"), X = sp[0], Y = sp[1], Hold = 1.5, HoldT = 0 });
      w.Emit("msg", new GameEvent { Text = T("Рядом раненый зверёк!") });
    }
    // все комнаты зачищены: уровень без босса — открывается портал дальше; иначе арена (перед боссом — лечение до 70% HP)
    if (BossReady() && !BossOpened) {
      BossOpened = true;
      if (Finale == "exit") { OpenExit(); return; }
      foreach (var h in w.Heroes) if (h.Hp < h.MaxHp * 0.7) { h.Hp = U.Round(h.MaxHp * 0.7); w.Emit("fx", new GameEvent { Kind = "heal", X = h.X, Y = h.Y - 20 }); }
      w.Emit("msg", new GameEvent { Text = Finale == "mini" ? T("Печать арены снята! Впереди страж уровня.") : T("Печать арены снята! Босс ждёт.") });
      w.Emit("sfx", new GameEvent { Name = "unseal" });
    } else w.Emit("msg", new GameEvent { Text = T("Комната очищена!") });
  }

  // Уровень без босса пройден: в дальней комнате — сундук и портал на следующий уровень забега.
  public void OpenExit() {
    var w = W; var L = w.Level; var room = BossRoom;
    room.Cleared = true; Finished = true;
    ProfileService.MarkCleared(w.Profile, L.Id, w.RunStats.Time);
    if (U.Truthy(w.Tier)) ProfileService.RaiseTier(w.Profile, !string.IsNullOrEmpty(w.BaseLevelId) ? w.BaseLevelId : L.Id, w.Tier);   // ступень растёт и на уровнях без босса
    string nextId = NextLevelId(L.Id);
    var pc = w.Nav.SafeDrop(room.X - 40, room.Y, 12) ?? new[] { room.X, room.Y };
    var exitRoom = room.Clone(); exitRoom.Idx = 4;
    var chest = new Chest { X = pc[0], Y = pc[1], Opened = false, OpenT = 0 };
    chest.Contents = RoomChest(exitRoom);
    w.Chests.Add(chest);
    RunPortals(room, nextId);
    w.Emit("msg", new GameEvent { Text = T("Путь открыт: портал дальше — в дальней комнате") });
    w.Emit("sfx", new GameEvent { Name = "unseal" });
  }
  // order[order.indexOf(id) + 1]: следующий уровень по порядку; у последнего — null (в JS undefined).
  string NextLevelId(string id) {
    var order = W.D.LevelOrder; int at = order.IndexOf(id) + 1;
    return at < order.Count ? order[at] : null;
  }
  // Порталы после уровня. Правило забега: выйти в хаб с добычей можно только после босса этажа.
  public void RunPortals(Room room, string nextId) {
    var w = W; bool story = Mode == "story", floorEnd = Finale == "boss";
    var list = new List<Portal>();
    if (!story) list.Add(new Portal { Label = T("Вернуться в хаб") });
    else if (!floorEnd) list.Add(new Portal { Label = T("Дальше: ") + nextId + " " + w.D.Levels[nextId].Name, Next = nextId, Run = true, Color = "#ffd23f" });
    else {
      list.Add(new Portal { Label = T("В хаб с добычей"), Home = true });
      if (!string.IsNullOrEmpty(nextId)) list.Add(new Portal { Label = T("Дальше: этаж ") + U.Str(w.D.Levels[nextId].Floor) + " · " + w.D.Levels[nextId].Name, Next = nextId, Run = true, Color = "#ffd23f" });
      else list.Add(new Portal { Label = T("В Бездну: бесконечный спуск"), Abyss = true, Run = true, Color = "#b48cff" });
    }
    double[] prev = null;
    for (int i = 0; i < list.Count; i++) {
      var o = list[i];
      double dx = list.Count > 1 ? (i != 0 ? 50 : -50) : 0;
      var pv = prev;
      var pt = w.Nav.SafeDrop(room.X + dx, room.Y + 30, 16, pv != null ? (Func<double, double, bool>)((x, y) => U.Dist(x, y, pv[0], pv[1]) > 60) : null) ?? new[] { w.Player.X + dx, w.Player.Y };
      prev = pt;
      o.X = pt[0]; o.Y = pt[1];
      w.Portals.Add(o);
    }
  }

  // Выбор 1 из 3 благословений (sub — подпись: «Начало забега», «Дар статуи»); false — брать уже нечего.
  public bool OfferBlessing(string sub = null) {
    var w = W; var options = Modes.BlessingOptions(w.D, w);
    if (options.Count == 0) return false;
    if (w.AutoChoice) { Modes.ApplyBlessing(w, options[0]); return true; }
    if (Mode == "abyss") w.AwaitChoice = true;   // Бездна ждёт выбора перед следующей глубиной
    w.Emit("blessing", new GameEvent { Blessings = options, Depth = Depth, Sub = string.IsNullOrEmpty(sub) ? null : sub });
    return true;
  }
  // Испытание: печать сломана — двери закрываются, три волны (в последней — двое стражей), награда — редкий сундук.
  public bool StartTrial(Npc st) {
    var room = Trials != null ? Trials.Find((r) => r.Id == st.Room) : null;
    if (room == null || room.Cleared || Active != null) return false;
    st.Used = true;
    room.Wave = 0; room.Idx = 4;
    W.Emit("banner", new GameEvent { Text = T("Испытание"), Sub = T("Три волны, в последней — двое стражей") });
    Enter(room);
    return true;
  }
  public string ArmorFor(double floor) { return RandomArmor(W, floor); }
  public List<ChestItem> TrialChest() {
    var w = W; var L = w.Level; var rng = w.Rng;
    var o = new List<ChestItem> { new ChestItem { Kind = "coin", N = U.Round(60 * (1 + 0.3 * (L.Lvl - 1)) * w.Mod.Reward) } };
    o.Add(new ChestItem { Kind = "item", Id = FloorMat(), N = 3 });
    o.Add(new ChestItem { Kind = "item", Id = "skill_token", N = 1 });
    o.Add(new ChestItem { Kind = "item", Id = ProfileService.RndSeed(() => rng.Next()), N = 2 });
    string rar = rng.Chance(0.3) ? "epic" : "rare";
    o.Add(new ChestItem { Kind = "weapon", Id = Stations.PickWeapon(rng, L.Floor, rar), N = 1 });
    if (rng.Chance(0.6)) o.Add(new ChestItem { Kind = "item", Id = RandomArmor(w, L.Floor), N = 1 });
    return o;
  }

  public List<ChestItem> RoomChest(Room room) {
    var w = W; var L = w.Level; var rng = w.Rng;
    var o = new List<ChestItem> { new ChestItem { Kind = "coin", N = U.Round((12 + Math.Min(4, room.Idx) * 6) * (1 + 0.3 * (L.Lvl - 1)) * w.Mod.Reward) } };
    if (rng.Chance(0.45)) o.Add(new ChestItem { Kind = "item", Id = "potion_s", N = 1 });
    if (rng.Chance(0.2)) o.Add(new ChestItem { Kind = "item", Id = ProfileService.RndSeed(() => rng.Next()), N = 1 });   // семя для сада
    if (w.Season != null) o.Add(new ChestItem { Kind = "fest", N = rng.Int(1, 3) });
    string mat = FloorMat();
    o.Add(new ChestItem { Kind = "item", Id = mat, N = rng.Int(1, 2) });
    if (rng.Chance(0.3)) o.Add(new ChestItem { Kind = "item", Id = "pet_food", N = 1 });
    if (rng.Chance(0.3)) o.Add(new ChestItem { Kind = "item", Id = rng.Pick(w.D.Pickups.Keys), N = 1 });   // предмет забега
    if (rng.Chance(0.06)) o.Add(new ChestItem { Kind = "weapon", Id = RandomWeapon(w, L.Floor, false), N = 1 });
    if (rng.Chance(0.12)) o.Add(new ChestItem { Kind = "item", Id = RandomArmor(w, L.Floor), N = 1 });   // броня или шлем этажа
    return o;
  }

  public void OnKill(Enemy e) {
    var w = W; var L = w.Level; var rng = w.Rng;
    if (e.IsBoss || e.Mini) { BossDefeated(e); return; }
    // золото и опыт гарантированы, материалы — по шансу; оружие дают только сундуки, стражи и боссы
    double coins = U.Round(rng.Int((int)e.Coins[0], (int)e.Coins[1]) * w.Mod.Reward);
    int parts = (int)Math.Min(4, Math.Max(1, U.Round(coins / 10)));
    for (int i = 0; i < parts; i++) w.DropLoot(e.X, e.Y, "coin", null, Math.Ceiling(coins / parts));
    // сферы энергии и здоровья (элиты — наверняка)
    if (rng.Chance(e.Elite ? 1 : 0.32)) w.DropLoot(e.X, e.Y, "orb_e", null, 1);
    if (e.Elite) w.DropLoot(e.X, e.Y, "orb_e", null, 1);
    if (rng.Chance(e.Elite ? 0.5 : 0.045)) w.DropLoot(e.X, e.Y, "orb_h", null, 1);
    foreach (var d in e.Def.Drops) if (rng.Chance(d.Chance * (e.Elite ? 1.5 : 1))) w.DropLoot(e.X, e.Y, "item", d.Id, 1);
    if (e.Elite && rng.Chance(0.15)) w.DropWeapon(e.X, e.Y, RandomWeapon(w, L.Floor, false));
    if (rng.Chance(e.Elite ? 0.5 : 0.04)) w.DropLoot(e.X, e.Y, "item", rng.Pick(w.D.Pickups.Keys), 1);
    if (e.Elite && rng.Chance(0.25)) w.DropLoot(e.X, e.Y, "item", RandomArmor(w, L.Floor), 1);
    if (e.Elite && rng.Chance(0.15)) w.DropLoot(e.X, e.Y, "item", ProfileService.RndSeed(() => rng.Next()), 1);
    if (w.Season != null && rng.Chance(e.Elite ? 0.7 : 0.1)) w.DropLoot(e.X, e.Y, "fest", null, e.Elite ? 3 : 1);   // жетоны праздника
    GiveXP(e.Xp);
  }

  // Опыт получают все участники: у каждого героя свой уровень.
  public void GiveXP(double xp) {
    var w = W;
    w.RunStats.Xp += U.Round(xp);
    foreach (var h in w.Heroes) {
      if (h.Merc || h.Remote) continue;   // наёмник опыт не копит; гость кооператива получит опыт у себя в конце забега
      int ups = ProfileService.AddXP(w.Profile, xp, h.Id);
      if (ups <= 0) continue;
      w.RefreshHeroStats(h);
      if (h == w.Player) {
        h.Hp = h.MaxHp;
        w.Emit("levelUp", new GameEvent { LevelUp = ProfileService.HeroLevel(w.Profile) });
        w.Emit("sfx", new GameEvent { Name = "levelup" });
      }
    }
  }

  public void BossDefeated(Enemy b) {
    var w = W; var L = w.Level; var room = BossRoom; var pr = w.Profile;
    room.Cleared = true; room.Active = false; Active = null; Finished = true;
    w.Nav.SetLocalReach(null);
    w.CancelTimers(b.Tag);   // у мини-босса tag нет: как и в JS, снимаются все таймеры без метки
    w.EndFight();
    w.Hazards = w.Hazards.FindAll((h) => h.Owner == "player");
    w.Projectiles = w.Projectiles.FindAll((x) => x.Owner == "player");
    var en = w.Enemies;
    for (int i = 0; i < en.Count; i++) if (!en[i].Dead) w.KillEnemy(en[i]);
    if (Mode == "abyss") { AbyssBossReward(b); return; }
    if (Mode == "rush") { RushReward(b); return; }
    bool story = Mode == "story";
    bool floorBoss = b.BossDef != null && b.BossDef.FloorBoss;   // у мини-босса описание — обычного врага, floorBoss нет
    // испытание недели: первая победа за неделю — 3 zC, каждый новый лучший результат — +1 zC за 10% прибавки сверх прежнего
    // таблицы рекордов недели и дня
    if (w.Weekly != null && CoopNet.Active != null) CoopNet.Active.Submit("weekly", U.Str(w.Weekly.Key), new ScoreRow { Name = ProfileService.NetName(pr), Hero = pr.ActiveHero, Time = U.Round(w.RunStats.Time), Pct = w.Weekly.Pct });
    if (U.Truthy(w.Daily) && CoopNet.Active != null) CoopNet.Active.Submit("daily", U.Str(w.Daily), new ScoreRow { Name = ProfileService.NetName(pr), Hero = pr.ActiveHero, Time = U.Round(w.RunStats.Time) });
    if (w.Weekly != null) {
      var wk = w.Weekly; string key = U.Str(wk.Key);
      bool has = pr.Weekly.Has(key); double best = pr.Weekly[key];
      pr.Stats["weekly"] = U.Or(pr.Stats["weekly"], 0) + 1;
      if (!has || wk.Pct > best) {
        double zc = (!has ? 3 : 0) + U.Round((wk.Pct - U.Or(best, 0)) / 10);
        pr.Weekly[key] = wk.Pct; pr.Zcoin += zc;
        if (zc > 0) w.After(2.4, () => w.Emit("msg", new GameEvent { Text = T("Испытание недели пройдено! +") + U.Str(zc) + " zC" }));
      }
    }
    // испытание дня: лучшее время за день, первая победа за день — +5 zC
    if (U.Truthy(w.Daily)) {
      string key = U.Str(w.Daily);
      bool firstToday = !U.Truthy(pr.Daily[key]);
      if (firstToday || w.RunStats.Time < pr.Daily[key]) pr.Daily[key] = U.Round(w.RunStats.Time);
      if (firstToday) { pr.Stats["daily"] = U.Or(pr.Stats["daily"], 0) + 1; pr.Zcoin += 5; w.After(2.4, () => w.Emit("msg", new GameEvent { Text = T("Испытание дня пройдено! +5 zC") })); }
    }
    bool first = story ? ProfileService.MarkCleared(pr, L.Id, w.RunStats.Time) : false;
    if (U.Truthy(w.Tier)) ProfileService.RaiseTier(pr, !string.IsNullOrEmpty(w.BaseLevelId) ? w.BaseLevelId : L.Id, w.Tier);
    if (!story) pr.RiftWins = U.Or(pr.RiftWins, 0) + 1;
    // добыча закрепляется только при выходе в хаб (game.leaveDungeon), не здесь: впереди может быть следующий уровень забега
    w.Emit("shake", new GameEvent { Power = 10 });
    w.Emit("banner", new GameEvent { Text = T("Победа!"), Sub = b.Name + T(" повержен") + (first ? T(" · первая победа") : "") });
    double cMul = (1 + 0.3 * (L.Lvl - 1)) * w.Mod.Reward * (b.Mini ? 0.6 : 1);
    double coins = U.Round((first ? 60 : 25) * cMul * (floorBoss ? 2 : 1));
    for (int i = 0; i < 6; i++) w.DropLoot(b.X, b.Y, "coin", null, Math.Ceiling(coins / 6));
    var mats = w.D.Materials.Keys.FindAll((m) => w.D.Materials[m].Floor == L.Floor);
    for (int i = 0; i < (first ? 3 : 2); i++) w.DropLoot(b.X, b.Y, "item", w.Rng.Pick(mats), 1);
    if (w.Season != null) for (int i = 0; i < (b.Mini ? 2 : 4); i++) w.DropLoot(b.X, b.Y, "fest", null, 2);
    if (!string.IsNullOrEmpty(L.Boss.Drop) && (first || w.Rng.Chance(0.3))) {
      if (w.D.Weapons[L.Boss.Drop] != null) w.DropWeapon(b.X, b.Y, L.Boss.Drop); else w.DropLoot(b.X, b.Y, "item", L.Boss.Drop, 1);
    }
    // повторная победа над главным боссом: 3% редкое, 0.3% высшее
    if (!first && floorBoss) {
      var R = w.D.Sys.RepeatBossDrop; double r = w.Rng.Next();
      string rar = r < R.Epic ? "epic" : r < R.Epic + R.Rare ? "rare" : null;
      if (rar != null) w.DropWeapon(b.X, b.Y, RandomWeaponOf(w, L.Floor, rar));
    }
    // Мини-дракончик — редкая находка у боссов этажа 5
    if (L.Floor == 5 && pr.Pets["dragon"] == null && w.Rng.Chance(0.02)) { ProfileService.GrantPet(pr, "dragon"); w.Emit("banner", new GameEvent { Text = T("Новый питомец!"), Sub = T("Мини-дракончик") }); }
    w.DropLoot(b.X, b.Y, "item", "skill_token", first ? 2 : 1);   // жетоны для прокачки навыков
    GiveXP((first ? 300 : 110) * (1 + 0.35 * (L.Lvl - 1)) * (floorBoss ? 2 : 1) * w.Mod.Reward);
    // порталы: после мини-босса — дальше по забегу; после босса этажа — в хаб с добычей или дальше
    string nextId = story ? NextLevelId(L.Id) : null;
    RunPortals(room, nextId);
    w.After(1.6, () => w.Emit("reward", new GameEvent { Level = L, First = first, Options = RewardOptions(first) }));
  }

  // «Только боссы»: награда за бой, лечение и портал к следующему боссу; после последнего — zCoin, редкое оружие, выход.
  public void RushReward(Enemy b) {
    var w = W; var room = BossRoom; var pr = w.Profile; var st = w.Rush; var L = w.Level;
    w.Emit("shake", new GameEvent { Power = 10 });
    double coins = U.Round(40 * (1 + 0.3 * (L.Lvl - 1)));
    for (int i = 0; i < 5; i++) w.DropLoot(b.X, b.Y, "coin", null, Math.Ceiling(coins / 5));
    w.DropLoot(b.X, b.Y, "orb_h", null, 1); w.DropLoot(b.X, b.Y, "orb_h", null, 1); w.DropLoot(b.X, b.Y, "orb_e", null, 1);
    GiveXP(150 * (1 + 0.35 * (L.Lvl - 1)));
    bool last = st == null || st.Idx >= st.List.Count - 1;
    var pt = w.Nav.SafeDrop(room.X, room.Y + 30, 16) ?? new[] { w.Player.X, w.Player.Y };
    if (!last) {
      w.Emit("banner", new GameEvent { Text = T("Босс повержен!"), Sub = T("Впереди бой ") + (st.Idx + 2) + " / " + st.List.Count });
      // в JS у этого портала next: true (Next здесь — строка id уровня, поэтому признак — NextTrue; handle проверяет Rush раньше Next)
      w.Portals.Add(new Portal { X = pt[0], Y = pt[1], Rush = true, NextTrue = true, Label = T("Следующий босс") });
    } else {
      pr.Stats["bossRush"] = U.Or(pr.Stats["bossRush"], 0) + 1;
      pr.Zcoin += 10;
      w.DropWeapon(b.X, b.Y, Stations.PickWeapon(w.Rng, L.Floor, "rare"));
      w.Emit("banner", new GameEvent { Text = T("Все боссы повержены!"), Sub = "+10 zC" });
      w.Portals.Add(new Portal { X = pt[0], Y = pt[1], Label = T("В хаб с добычей") });
    }
  }

  // Босс Бездны: осколки и безопасный портал — выйти с добычей или идти глубже.
  public void AbyssBossReward(Enemy b) {
    var w = W; var room = BossRoom; var pr = w.Profile;
    pr.Shards += 5; w.RunStats.Shards = U.Or(w.RunStats.Shards, 0) + 5;
    w.Emit("shake", new GameEvent { Power = 10 });
    w.Emit("banner", new GameEvent { Text = T("Глубина ") + U.Str(Depth) + T(" пройдена"), Sub = b.Name + T(" повержен") });
    var L = w.Level;
    for (int i = 0; i < 6; i++) w.DropLoot(b.X, b.Y, "coin", null, Math.Ceiling((20 + Depth * 2) * (1 + 0.3 * (L.Lvl - 1)) / 6));
    w.DropLoot(b.X, b.Y, "item", "skill_token", 1);
    if (w.Rng.Chance(0.4)) w.DropWeapon(b.X, b.Y, RandomWeapon(w, L.Floor, true));
    GiveXP(110 * (1 + 0.35 * (L.Lvl - 1)));
    Depth++;
    var pt = w.Nav.SafeDrop(room.X - 50, room.Y + 30, 16) ?? new[] { w.Player.X, w.Player.Y };
    var pn = w.Nav.SafeDrop(room.X + 50, room.Y + 30, 16, (x, y) => U.Dist(x, y, pt[0], pt[1]) > 60) ?? new[] { pt[0] + 60, pt[1] };
    w.Portals.Add(new Portal { X = pt[0], Y = pt[1], Label = T("Выйти с добычей") });
    w.Portals.Add(new Portal { X = pn[0], Y = pn[1], Label = T("Идти глубже"), Deeper = true, Color = "#b48cff" });
  }

  // Награда выбора: 3 предложения (оружие, навык, улучшение/ресурсы). Первая победа — гарантированно сильное оружие.
  public List<RewardOption> RewardOptions(bool first) {
    var w = W; var L = w.Level; var pr = w.Profile; var rng = w.Rng;
    var opts = new List<RewardOption>();
    string relic = !string.IsNullOrEmpty(L.Boss.Relic) && !pr.FirstRewards[L.Id] ? L.Boss.Relic : null;
    Func<string, string, RewardOption> weapon = (id, note) => new RewardOption { Kind = "item", Id = id, Note = note, Roll = ProfileService.RollWeapon(id, () => rng.Next()) };
    if (first && relic != null) opts.Add(weapon(relic, T("Реликвия этажа")));
    else opts.Add(weapon(RandomWeapon(w, L.Floor, first), first ? T("Оружие ступени") : T("Оружие")));
    string skill = !string.IsNullOrEmpty(L.Boss.Skill) && !pr.OwnedSkills.Contains(L.Boss.Skill) ? L.Boss.Skill : null;
    if (skill != null && (first || rng.Chance(0.05))) opts.Add(new RewardOption { Kind = "skill", Id = skill, Note = T("Навык босса") });
    else {
      var generic = new List<string> { "slash_wave", "shadow_step", "holy_burst", "pierce_arrow" }.FindAll((s) => !pr.OwnedSkills.Contains(s));
      if (generic.Count > 0) opts.Add(new RewardOption { Kind = "skill", Id = rng.Pick(generic), Note = T("Новый навык") });
      else opts.Add(new RewardOption { Kind = "item", Id = "potion_l", N = 3, Note = T("Запас зелий") });
    }
    opts.Add(new RewardOption { Kind = "item", Id = "skill_token", N = 1, Coins = U.Round(80 * (1 + 0.3 * (L.Lvl - 1))), Note = T("Жетон навыка + монеты") });
    return opts;
  }

  static string RandomWeapon(World w, double floor, bool better) {
    var ids = w.D.Weapons.Keys.FindAll((id) => {
      var d = w.D.Weapons[id];
      return d.Floor == floor && !d.Relic && (!better || d.Rarity != "common");
    });
    return w.Rng.Pick(ids.Count > 0 ? ids : w.D.Weapons.Keys.FindAll((id) => w.D.Weapons[id].Floor == floor));
  }
  // Броня или шлем этажа (без самых редких — их дают сундуки алтаря и кузнец).
  static string RandomArmor(World w, double floor) {
    var ids = w.D.Armor.Keys.FindAll((id) => w.D.Armor[id].Floor == floor && w.D.Armor[id].Rarity != "epic");
    return w.Rng.Pick(ids.Count > 0 ? ids : w.D.Armor.Keys);
  }
  static string RandomWeaponOf(World w, double floor, string rarity) {
    var ids = w.D.Weapons.Keys.FindAll((id) => w.D.Weapons[id].Floor == floor && w.D.Weapons[id].Rarity == rarity);
    return ids.Count > 0 ? w.Rng.Pick(ids) : RandomWeapon(w, floor, true);
  }

  // Цель для стрелки-подсказки: ближайшая неочищенная комната → арена → портал.
  public void UpdateObjective(double dt) {
    var w = W;
    ObjTimer -= dt;
    if (ObjTimer > 0) return;
    ObjTimer = 0.5;
    Body obj = null;
    if (Active != null) obj = null;
    else if (Finished) obj = w.Portals.Count > 0 ? w.Portals[0] : null;
    else if (!w.AwaitChoice) obj = NextRoom();
    if (obj != Objective) {
      Objective = obj;
      if (obj != null) {
        var room = obj as Room;
        var at = room != null ? RoomGoal(room) : new[] { obj.X, obj.Y };
        ObjFlow.Build(at[0], at[1]);
      }
    }
  }
  // Самая глубокая клетка пола комнаты: центр круга из разметки иногда лежит вне пола.
  public double[] RoomAnchor(Room room) {
    if (room.Anchor != null) return room.Anchor;
    var reg = room.Reg; var nav = W.Nav;
    int bi = reg.Cells[0], best = -1;
    foreach (int i in reg.Cells) if (reg.DoorDist[i] < 99 && reg.DoorDist[i] > best) { best = reg.DoorDist[i]; bi = i; }
    room.Anchor = new[] { (bi % nav.W + 0.5) * nav.Cell, (bi / nav.W + 0.5) * nav.Cell };
    return room.Anchor;
  }
  // Куда ведёт цель «следующая комната»: ближайшая к центру клетка, где герой уже «внутри» (глубина от дверей),
  // с запасом от стен и не зажатая ящиками и бочками (самая глубокая клетка — часто угол, а углы заставлены).
  public double[] RoomGoal(Room room) {
    if (room.Goal != null) return room.Goal;
    var reg = room.Reg; var nav = W.Nav; double need = Math.Min(3, Math.Ceiling(reg.MaxDoorDist / 2.0));
    int bi = -1; double bd = double.PositiveInfinity;
    foreach (int i in reg.Cells) {
      int dd = reg.DoorDist[i];
      if (dd >= 99 || dd < need || nav.Clr[i] < 16 || (nav.DynD != null && nav.DynD[i] < 24)) continue;
      double d2 = U.Dist2((i % nav.W + 0.5) * nav.Cell, (i / nav.W + 0.5) * nav.Cell, room.X, room.Y);
      if (d2 < bd) { bd = d2; bi = i; }
    }
    room.Goal = bi < 0 ? RoomAnchor(room) : new[] { (bi % nav.W + 0.5) * nav.Cell, (bi / nav.W + 0.5) * nav.Cell };
    return room.Goal;
  }
  public bool ObjectiveDir(out double dx, out double dy) {
    dx = 0; dy = 0;
    var p = W.Player;
    if (Objective == null) return false;
    // в комнату стрелка ведёт, пока двери не закроются; к порталу — вплотную
    var room = Objective as Room;
    if (room != null ? InsideRoom(room, p) : U.Dist(p.X, p.Y, Objective.X, Objective.Y) < 18) return false;
    return ObjFlow.Dir(p.X, p.Y, out dx, out dy);
  }

  public DungeonProgress Progress() {
    return new DungeonProgress { Cleared = Mode == "abyss" ? 0 : Math.Min(ClearedCount(), Need), Total = Need, Boss = BossRoom.Cleared, Depth = Depth, Ready = Mode != "abyss" && BossReady() };
  }
}

}
