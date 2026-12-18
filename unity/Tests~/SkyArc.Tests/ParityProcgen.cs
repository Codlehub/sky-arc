// Паритет с JS по части «навигация + процедурные карты»: сравнение с эталоном parity_procgen.json,
// который пишет parity_procgen_gen.js, выполняя настоящие src/core/nav.js и procgen.js в node.
// Обе стороны строят одинаковое описание (дерево JSON) каждой карты и каждой проверки NavGrid; деревья сравниваются
// поле за полем: числа — точно, кроме координат после sin/cos (ключи cp, end, spawn, spawns — допуск 1e-6, как в ParityTest).
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;

namespace SkyArc.Tests {

public static class ParityProcgen {
  // ---------- свёртки (те же, что в parity_procgen_gen.js) ----------
  sealed class Hasher {
    public uint H = 0x811c9dc5;
    public Hasher Byte(int b) { H = unchecked((H ^ (uint)(b & 255)) * 0x01000193u); return this; }
    public Hasher I32(int v) { uint u = unchecked((uint)v); return Byte((int)u).Byte((int)(u >> 8)).Byte((int)(u >> 16)).Byte((int)(u >> 24)); }
    public Hasher Str(string s) {
      if (s == null) return Byte(0xfe);
      foreach (char c in s) { Byte(c); Byte(c >> 8); }
      return Byte(0xff);
    }
    public Hasher F64(double v) { ulong u = unchecked((ulong)BitConverter.DoubleToInt64Bits(v)); for (int i = 0; i < 8; i++) Byte((int)(u >> (8 * i))); return this; }
    public string Hex() { return H.ToString("x8"); }
  }
  static string HashBytes(byte[] a) { var h = new Hasher(); foreach (byte b in a) h.Byte(b); return h.Hex(); }
  static string HashI32(IEnumerable<int> a) { var h = new Hasher(); foreach (int v in a) h.I32(v); return h.Hex(); }
  static string HashI16(short[] a) { var h = new Hasher(); foreach (short v in a) h.I32(v); return h.Hex(); }
  static string HashF32(float[] a) { var h = new Hasher(); foreach (float v in a) h.I32(BitConverter.SingleToInt32Bits(v)); return h.Hex(); }
  static int Count(byte[] a) { int n = 0; foreach (byte b in a) if (b != 0) n++; return n; }
  static double Sum(byte[] a) { double s = 0; foreach (byte b in a) s += b; return s; }
  static double Sum(int[] a) { double s = 0; foreach (int b in a) s += b; return s; }
  static double Sum(float[] a) { double s = 0; foreach (float b in a) s += b; return s; }
  static string Bits(IEnumerable<bool> a) { var sb = new System.Text.StringBuilder(); foreach (bool b in a) sb.Append(b ? '1' : '0'); return sb.ToString(); }
  // Свёртка сетки по строкам: 16 бит на строку, одинаковые подряд — «hhhh*n».
  static string RowsDigest(byte[] a, int w, int h) {
    var o = new List<string>(); string prev = null; int run = 0;
    for (int y = 0; y < h; y++) {
      var hs = new Hasher(); for (int x = 0; x < w; x++) hs.Byte(a[y * w + x]);
      string v = ((hs.H ^ (hs.H >> 16)) & 0xffff).ToString("x4");
      if (v == prev) run++; else { if (prev != null) o.Add(run > 1 ? prev + "*" + run : prev); prev = v; run = 1; }
    }
    if (prev != null) o.Add(run > 1 ? prev + "*" + run : prev);
    return string.Join(",", o);
  }
  static List<string> ExpandRows(string s) {
    var o = new List<string>();
    foreach (var tok in s.Split(',')) { var p = tok.Split('*'); int n = p.Length > 1 ? int.Parse(p[1]) : 1; for (int i = 0; i < n; i++) o.Add(p[0]); }
    return o;
  }
  static JObject Grid(byte[] a, int w, int h) { return new JObject { ["n"] = Count(a), ["h"] = HashBytes(a), ["rows"] = RowsDigest(a, w, h) }; }
  // Числа со многими повторами: словарь значений и индексы (null — −1).
  static JObject Pack(IEnumerable<double?> list) {
    var d = new JArray(); var idx = new Dictionary<double, int>(); var i = new JArray();
    foreach (var v in list) {
      if (!v.HasValue) { i.Add(-1); continue; }
      int k;
      if (!idx.TryGetValue(v.Value, out k)) { k = d.Count; idx[v.Value] = k; d.Add(v.Value); }
      i.Add(k);
    }
    return new JObject { ["d"] = d, ["i"] = i };
  }

  // ---------- сборка дерева ----------
  static JToken V(object o) {
    if (o == null) return JValue.CreateNull();
    if (o is JToken) return (JToken)o;
    if (o is double[]) return Nums((double[])o);
    if (o is int[]) return new JArray(((int[])o).Select((x) => (JToken)x));
    if (o is IEnumerable<string>) return new JArray(((IEnumerable<string>)o).Select((x) => V(x)));
    return new JValue(o);
  }
  static JArray A(params object[] v) { var a = new JArray(); foreach (var o in v) a.Add(V(o)); return a; }
  static JArray Nums(IEnumerable<double> v) { var a = new JArray(); foreach (double x in v) a.Add(x); return a; }
  static JToken Pt(double[] p) { return p == null ? JValue.CreateNull() : (JToken)Nums(p); }
  static JToken Pts(List<double[]> l) { if (l == null) return JValue.CreateNull(); var a = new JArray(); foreach (var p in l) a.Add(Pt(p)); return a; }
  static JArray Points(OMap<double[]> pts) { var a = new JArray(); foreach (var kv in pts) a.Add(A(kv.Key, kv.Value[0], kv.Value[1])); return a; }
  static JToken Doors(List<ProcDoor> d) { if (d == null) return JValue.CreateNull(); var a = new JArray(); foreach (var x in d) a.Add(A(x.Side, x.To)); return a; }

  // ---------- описание карты ----------
  static readonly string[] DECO_STR = { "type", "room", "event", "secret", "side", "color", "text", "arrow" };
  static readonly string[] DECO_BOOL = { "block", "station", "breakable", "rod", "soft", "flat", "gate", "wall", "first", "last" };
  static readonly string[] DECO_INT = { "tx", "ty", "seed", "w", "h", "plot" };
  static string[] DecoStr(ProcDeco d) { return new[] { d.Type, d.Room, d.Event, d.Secret, d.Side, d.Color, d.Text, d.Arrow }; }
  static bool[] DecoBool(ProcDeco d) { return new[] { d.Block, d.Station, d.Breakable, d.Rod, d.Soft, d.Flat, d.Gate, d.Wall, d.First, d.Last }; }
  static int[] DecoInt(ProcDeco d) { return new[] { d.Tx, d.Ty, d.Seed, d.W, d.H, d.Plot }; }
  static JObject DecoCols(List<ProcDeco> deco) {
    var c = new JObject();
    for (int k = 0; k < DECO_STR.Length; k++) { var h = new Hasher(); foreach (var d in deco) h.Str(DecoStr(d)[k]); c[DECO_STR[k]] = h.Hex(); }
    for (int k = 0; k < DECO_BOOL.Length; k++) { var h = new Hasher(); foreach (var d in deco) h.Byte(DecoBool(d)[k] ? 1 : 0); c[DECO_BOOL[k]] = h.Hex(); }
    for (int k = 0; k < DECO_INT.Length; k++) { var h = new Hasher(); foreach (var d in deco) h.I32(DecoInt(d)[k]); c[DECO_INT[k]] = h.Hex(); }
    return c;
  }
  static JArray DecoRow(ProcDeco d) {
    var a = new JArray();
    foreach (var s in DecoStr(d)) a.Add(V(s));
    foreach (var b in DecoBool(d)) a.Add(b ? 1 : 0);
    foreach (var i in DecoInt(d)) a.Add(i);
    return a;
  }
  static JArray RoomRow(ProcNavRoom r) { return A(r.Id, r.Type, r.X, r.Y, r.R, r.Rect, r.Gx, r.Gy, r.Links, Doors(r.Doors), 0); }
  static JArray RoomRow(NavRoom r) { return A(r.Id, r.Type, r.X, r.Y, r.R, r.Rect, r.Gx, r.Gy, r.Links, Doors(r.Doors), r.SpawnCells); }
  static JObject ThemeRow(ProcTheme t) {
    return new JObject {
      ["floor"] = t.Floor, ["props"] = V(t.Props), ["soft"] = V(t.Soft), ["wall"] = V(t.Wall), ["decals"] = V(t.Decals), ["ground"] = t.Ground, ["strike"] = V(t.Strike), ["gates"] = t.Gates, ["windows"] = V(t.Windows),
      ["planks"] = t.Planks, ["extra"] = V(t.Extra), ["fog"] = t.Fog, ["grass"] = t.Grass, ["lavaMore"] = t.LavaMore,
    };
  }
  static JObject Describe(ProcMap o, bool full) {
    var P = o.Proc;
    var R = new JObject {
      ["map"] = o.Map, ["w"] = o.W, ["h"] = o.H, ["cell"] = o.Cell, ["scale"] = o.Scale, ["imgW"] = o.ImgW, ["imgH"] = o.ImgH, ["start"] = Nums(o.Start),
      ["points"] = Points(o.Points),
      ["rooms"] = new JArray(o.Rooms.Select((r) => (JToken)RoomRow(r))), ["walk"] = Grid(o.WalkArr, o.W, o.H),
      ["plots"] = Pts(o.Plots), ["heroSpots"] = Pts(o.HeroSpots),
      ["tw"] = P.Tw, ["th"] = P.Th, ["T"] = P.T, ["kind"] = P.Kind, ["tiles"] = Grid(P.Tiles, P.Tw, P.Th),
      ["decoN"] = P.Deco.Count, ["deco"] = DecoCols(P.Deco),
      ["edges"] = P.Edges == null ? JValue.CreateNull() : (JToken)new JArray(P.Edges.Select((e) => (JToken)A(e[0], e[1]))),
      ["ground"] = P.Ground == null ? JValue.CreateNull() : (JToken)Grid(P.Ground, P.Tw, P.Th),
      ["grass"] = P.Grass == null ? JValue.CreateNull() : (JToken)Grid(P.Grass, P.Tw, P.Th),
      ["traps"] = P.Traps == null ? JValue.CreateNull() : (JToken)new JArray(P.Traps.Select((t) => (JToken)A(t.Kind, t.Tx, t.Ty, t.Dx, t.Dy, t.Room, t.Ph))),
      ["secrets"] = P.Secrets == null ? JValue.CreateNull() : (JToken)new JArray(P.Secrets.Select((s) => (JToken)A(s.Room, s.Cover))),
      ["dark"] = V(P.DarkRooms),
      ["env"] = P.Env == null ? JValue.CreateNull() : (JToken)new JObject { ["hazard"] = V(P.Env.Hazard), ["rods"] = new JArray(P.Env.Rods.Select((r) => (JToken)A(r.X, r.Y, r.Room))) },
      ["theme"] = P.Theme == null ? JValue.CreateNull() : (JToken)ThemeRow(P.Theme),
    };
    if (full) R["decoFull"] = new JArray(P.Deco.Select((d) => (JToken)DecoRow(d)));
    return R;
  }

  // ---------- сравнение деревьев ----------
  static readonly HashSet<string> TolKeys = new HashSet<string> { "cp", "end", "spawn", "spawns" };
  const double TOL = 1e-6;
  sealed class Differ {
    public long Total, Bad, Approx;
    public double MaxErr;
    public readonly List<string> First = new List<string>();
    void Fail(string path, string msg) { Bad++; if (First.Count < 8) First.Add(path + ": " + msg); }
    static bool IsNum(JToken t) { return t.Type == JTokenType.Integer || t.Type == JTokenType.Float; }
    static string Show(JToken t) { string s = t == null ? "нет" : t.ToString(Formatting.None); return s.Length > 60 ? s.Substring(0, 60) + "…" : s; }
    public void Diff(string path, JToken got, JToken exp, bool tol) {
      var eo = exp as JObject;
      if (eo != null) {
        var go = got as JObject;
        if (go == null) { Total++; Fail(path, "C# " + Show(got) + ", в JS объект"); return; }
        foreach (var kv in eo) {
          JToken g;
          if (!go.TryGetValue(kv.Key, out g)) { Total++; Fail(path + "." + kv.Key, "поля нет в C#"); continue; }
          Diff(path + "." + kv.Key, g, kv.Value, tol || TolKeys.Contains(kv.Key));
        }
        foreach (var kv in go) if (!eo.ContainsKey(kv.Key)) { Total++; Fail(path + "." + kv.Key, "поля нет в JS"); }
        return;
      }
      var ea = exp as JArray;
      if (ea != null) {
        var ga = got as JArray;
        if (ga == null) { Total++; Fail(path, "C# " + Show(got) + ", в JS массив"); return; }
        if (ga.Count != ea.Count) { Total++; Fail(path, "длина " + ga.Count + " ≠ " + ea.Count); }
        for (int i = 0; i < Math.Min(ga.Count, ea.Count); i++) Diff(path + "[" + i + "]", ga[i], ea[i], tol);
        return;
      }
      Total++;
      bool gNull = got == null || got.Type == JTokenType.Null;
      if (exp.Type == JTokenType.Null) { if (!gNull) Fail(path, "C# " + Show(got) + " ≠ JS null"); return; }
      if (gNull || got is JContainer) { Fail(path, "C# " + Show(got) + " ≠ JS " + Show(exp)); return; }
      if (IsNum(exp)) {
        if (!IsNum(got)) { Fail(path, "C# " + Show(got) + " ≠ JS " + Show(exp)); return; }
        double a = (double)got, b = (double)exp;
        if (a == b) return;
        double err = Math.Abs(a - b);
        if (tol && err <= TOL) { Approx++; MaxErr = Math.Max(MaxErr, err); return; }
        Fail(path, "C# " + a.ToString("R") + " ≠ JS " + b.ToString("R"));
        return;
      }
      if (exp.Type == JTokenType.Boolean) { if (got.Type != JTokenType.Boolean || (bool)got != (bool)exp) Fail(path, "C# " + Show(got) + " ≠ JS " + Show(exp)); return; }
      string gs = got.Type == JTokenType.String ? (string)got : null, es = (string)exp;
      if (gs == es) return;
      if (gs != null && path.EndsWith(".rows")) {
        // сетка: назвать первую строку, где свёртки расходятся
        var gr = ExpandRows(gs); var er = ExpandRows(es);
        int i = 0; while (i < gr.Count && i < er.Count && gr[i] == er[i]) i++;
        Fail(path, "сетка расходится со строки " + i + " (строк " + gr.Count + " / " + er.Count + ")");
        return;
      }
      if (gs != null && gs.Length == es.Length && gs.Length > 20) {
        int i = 0; while (i < gs.Length && gs[i] == es[i]) i++;
        Fail(path, "расхождение с позиции " + i + " из " + gs.Length);
        return;
      }
      Fail(path, "C# " + Show(got) + " ≠ JS " + Show(exp));
    }
  }

  static Checker c;
  static long comparisons, mismatches, approx;
  static double maxErr;
  static void Report(string name, Differ d, string extra) {
    comparisons += d.Total; mismatches += d.Bad; approx += d.Approx; maxErr = Math.Max(maxErr, d.MaxErr);
    string s = extra + (extra != "" ? ", " : "") + "сравнений " + d.Total + ", расхождений " + d.Bad;
    if (d.Approx > 0) s += ", в пределах допуска " + d.Approx + " (до " + d.MaxErr.ToString("E2") + ")";
    if (d.Bad > 0) s += "\n     " + string.Join("\n     ", d.First);
    c.Check(name, d.Bad == 0, s);
  }
  static JObject Guard(Func<JObject> f) {
    try { return f(); } catch (Exception x) { return new JObject { ["ИСКЛЮЧЕНИЕ"] = TestUtil.FirstLines(x, 3) }; }
  }

  static ProcDungeonOpts DungeonOpts(JArray o) {
    return new ProcDungeonOpts {
      Seed = (long)o[0], Combat = (int)o[1], Specials = o[2].Type == JTokenType.Null ? null : o[2].Select((t) => (string)t).ToList(),
      Floor = (int)o[3], Level = o[4].Type == JTokenType.Null ? null : (string)o[4],
    };
  }
  static string OptsName(JArray o) { return "seed=" + o[0] + " combat=" + o[1] + " floor=" + o[3] + " level=" + o[4].ToString(Formatting.None) + " specials=" + o[2].ToString(Formatting.None); }
  static ProcLobbyOpts LobbyOpts(JToken o) {
    if (o.Type == JTokenType.Null) return null;
    var lo = new ProcLobbyOpts { Season = o[0].Type == JTokenType.Null ? null : (string)o[0] };
    if (o[1].Type != JTokenType.Null) lo.Town = (bool)o[1];
    return lo;
  }

  // ---------- NavGrid ----------
  static Body RoomBody(NavRoom r) { return new Body { X = r.X, Y = r.Y, R = r.R }; }
  static JArray RegDigest(RoomRegion g) {
    var doors = new JArray();
    foreach (var d in g.Doors) doors.Add(A(d.Cells.Count, HashI32(d.Cells), d.X, d.Y));
    return A(g.Cells.Count, HashI32(g.Cells), HashBytes(g.Region), doors, HashI16(g.DoorDist), g.MaxDoorDist);
  }
  static JObject Jerks(NavGrid n, Body ent, Rng gen, int N) {
    var ok = new System.Text.StringBuilder(); var cp = new JArray();
    for (int i = 0; i < N; i++) {
      double a = gen.Next() * 6.283, L = gen.Next() * 40;
      ok.Append(n.Move(ent, U.Cos(a) * L, U.Sin(a) * L) ? '1' : '0');
      if (i % 25 == 24) cp.Add(A(ent.X, ent.Y));
    }
    return new JObject { ["ok"] = ok.ToString(), ["cp"] = cp, ["steer"] = A(ent.SteerSide, ent.SteerSteps) };
  }
  // Ходок «с клавиатуры»: идёт по полю потока к цели, направление округляется до 45°.
  static JObject Walker(NavGrid n, Body ent, double tx, double ty, int steps) {
    var flow = new FlowField(n, ent.R); flow.Build(tx, ty);
    var cp = new JArray(); int s = 0;
    for (; s < steps; s++) {
      double dist = U.Dist(ent.X, ent.Y, tx, ty);
      if (dist < 12) break;
      double dx, dy;
      if (!flow.Dir(ent.X, ent.Y, out dx, out dy)) { dx = (tx - ent.X) / dist; dy = (ty - ent.Y) / dist; }
      double a = U.Round(U.Atan2(dy, dx) / (Math.PI / 4)) * (Math.PI / 4);
      double mx = U.Round(U.Cos(a)), my = U.Round(U.Sin(a)), l = U.Hypot(mx, my);
      n.Move(ent, mx / l * 3.2, my / l * 3.2);
      if (s % 40 == 39) cp.Add(A(ent.X, ent.Y));
    }
    return new JObject { ["steps"] = s, ["end"] = A(ent.X, ent.Y), ["cp"] = cp };
  }
  // Целые ящики и бочки — как world.initBreakables / updateDyn / bkAt (src/core/world.js).
  sealed class BkItem { public int Tx, Ty; public bool Dead; }
  sealed class Bk { public readonly List<BkItem> List = new List<BkItem>(); public readonly Dictionary<int, BkItem> Grid = new Dictionary<int, BkItem>(); }
  static Bk BkSetup(NavGrid n) {
    var pr = n.Proc; var bk = new Bk();
    foreach (var d in pr.Deco) { if (!d.Breakable) continue; var b = new BkItem { Tx = d.Tx, Ty = d.Ty }; bk.List.Add(b); bk.Grid[d.Ty * pr.Tw + d.Tx] = b; }
    return bk;
  }
  static void UpdateDyn(NavGrid n, Bk bk) {
    if (bk.List.Count == 0) { n.DynD = null; return; }
    if (n.DynD == null) n.DynD = new byte[n.W * n.H];
    for (int i = 0; i < n.DynD.Length; i++) n.DynD[i] = 255;
    double T = n.Proc.T, hs = T * 0.36, cl = n.Cell, Mg = 40;
    foreach (var b in bk.List) {
      if (b.Dead) continue;
      double bx = (b.Tx + 0.5) * T, by = (b.Ty + 0.5) * T;
      int x0 = (int)Math.Max(0, Math.Floor((bx - hs - Mg) / cl)), x1 = (int)Math.Min(n.W - 1, Math.Floor((bx + hs + Mg) / cl));
      int y0 = (int)Math.Max(0, Math.Floor((by - hs - Mg) / cl)), y1 = (int)Math.Min(n.H - 1, Math.Floor((by + hs + Mg) / cl));
      for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) {
        double dx = Math.Max(Math.Abs((x + 0.5) * cl - bx) - hs, 0), dy = Math.Max(Math.Abs((y + 0.5) * cl - by) - hs, 0);
        int k = y * n.W + x, d = (int)Math.Min(255, U.Round(U.Hypot(dx, dy)));
        if (d < n.DynD[k]) n.DynD[k] = (byte)d;
      }
    }
  }
  static bool BkAt(NavGrid n, Bk bk, double x, double y, double r) {
    if (bk.Grid.Count == 0) return false;
    var pr = n.Proc; double T = pr.T, R = r, hs = T * 0.36;
    for (int ty = (int)Math.Floor((y - R) / T); ty <= (int)Math.Floor((y + R) / T); ty++) for (int tx = (int)Math.Floor((x - R) / T); tx <= (int)Math.Floor((x + R) / T); tx++) {
      BkItem b;
      if (!bk.Grid.TryGetValue(ty * pr.Tw + tx, out b) || b.Dead) continue;
      double dx = Math.Max(Math.Abs(x - (tx + 0.5) * T) - hs, 0), dy = Math.Max(Math.Abs(y - (ty + 0.5) * T) - hs, 0);
      if (dx * dx + dy * dy <= R * R) return true;
    }
    return false;
  }
  static JObject DirsOf(FlowField flow, List<double[]> pts) {
    var flat = new List<double?>(); var dist = new JArray();
    foreach (var p in pts) {
      double dx, dy; bool has = flow.Dir(p[0], p[1], out dx, out dy);
      flat.Add(has ? dx : (double?)null); flat.Add(has ? dy : (double?)null);
      dist.Add(flow.DistAt(p[0], p[1]));
    }
    return new JObject { ["dir"] = Pack(flat), ["dist"] = dist };
  }
  static JArray FlowSum(FlowField f) { return A(Sum(f.Dist), HashI32(f.Dist)); }

  // legacy — барьер комнаты без учёта радиуса (как прежний nav.extraBlock (x, y) у нарисованных карт): в JS это то же поле, функция просто не читает r.
  static JObject NavChecks(NavGrid n, long seed, bool heavy, bool legacy) {
    var R = new JObject(); var gen = new Rng(seed);
    int w = n.W, h = n.H; double cell = n.Cell, sx = n.Start[0], sy = n.Start[1];
    R["base"] = A(n.Map, n.Scale, w, h, cell, n.PxW, n.PxH, sx, sy, n.Proc != null ? n.Proc.Kind : null);
    R["points"] = Points(n.Points);
    R["rooms"] = new JArray(n.Rooms.Select((r) => (JToken)RoomRow(r)));
    R["heroSpots"] = Pts(n.HeroSpots); R["plots"] = Pts(n.Plots);
    R["walk"] = Grid(n.Walk, w, h);
    R["clr"] = A(Sum(n.Clr), HashF32(n.Clr));
    R["pre"] = Bits(new[] { n.IsReach(sx, sy), n.IsReach(-5, -5), n.Free(sx, sy, 9) });   // до computeReach достижимо всё
    R["regs0"] = new JArray(n.Rooms.Select((r) => (JToken)RegDigest(n.ComputeRoomRegion(RoomBody(r)))));   // и пол комнат считается по маске проходимости
    var reach = n.ComputeReach(sx, sy, World.PLAYER_R);
    R["reach"] = A(Count(reach), HashBytes(reach));
    var regs = n.Rooms.Select((r) => r.Rect != null ? n.RectRegion(r.Rect) : n.ComputeRoomRegion(RoomBody(r))).ToList();
    var regsOut = new JArray();
    for (int i = 0; i < n.Rooms.Count; i++) regsOut.Add(new JObject { ["c"] = RegDigest(n.ComputeRoomRegion(RoomBody(n.Rooms[i]))), ["r"] = n.Rooms[i].Rect != null ? (JToken)RegDigest(regs[i]) : JValue.CreateNull() });
    R["regs"] = regsOut;
    // прямоугольники: вся карта (комната без дверей) и выходящие за край карты; «комната» на всю карту
    var rects = new JArray();
    foreach (var rc in new[] { new[] { 0, 0, n.PxW, n.PxH }, new[] { -8 * cell, -8 * cell, 30 * cell, 30 * cell }, new[] { n.PxW - 12 * cell, n.PxH - 12 * cell, n.PxW + 10 * cell, n.PxH + 10 * cell } }) rects.Add(RegDigest(n.RectRegion(rc)));
    R["rects"] = rects;
    R["regAll"] = RegDigest(n.ComputeRoomRegion(new Body { X = n.PxW / 2, Y = n.PxH / 2, R = Math.Max(n.PxW, n.PxH) }));
    var flow = new FlowField(n, 8);
    flow.Build(sx, sy);
    R["flow"] = FlowSum(flow);
    if (!heavy) return R;

    // точки выборки: 100 случайных по карте и 100 на проходимых клетках
    var walkCells = new List<int>(); for (int i = 0; i < w * h; i++) if (n.Walk[i] != 0) walkCells.Add(i);
    var pts = new List<double[]>();
    for (int i = 0; i < 100; i++) { double x = gen.Next() * n.PxW, y = gen.Next() * n.PxH; pts.Add(new[] { x, y }); }
    for (int i = 0; i < 100; i++) { int cc = walkCells[(int)Math.Floor(gen.Next() * walkCells.Count)]; double x = (cc % w + gen.Next()) * cell, y = (cc / w + gen.Next()) * cell; pts.Add(new[] { x, y }); }
    // и 6 за краем карты
    pts.Add(new[] { -10, n.PxH * 0.5 }); pts.Add(new[] { n.PxW + 5, n.PxH * 0.3 }); pts.Add(new[] { n.PxW * 0.4, -3 }); pts.Add(new[] { n.PxW * 0.6, n.PxH + 20 }); pts.Add(new[] { -1.0, -1.0 }); pts.Add(new[] { n.PxW, n.PxH });
    Func<double, double, bool> isReach = (x, y) => n.IsReach(x, y);
    R["isWalk"] = Bits(pts.Select((p) => n.IsWalk(p[0], p[1])));
    R["isReach"] = Bits(pts.Select((p) => n.IsReach(p[0], p[1])));
    R["free9"] = Bits(pts.Select((p) => n.Free(p[0], p[1], 9)));
    R["free15"] = Bits(pts.Select((p) => n.Free(p[0], p[1], 15)));
    R["clearAt"] = Pack(pts.Select((p) => (double?)n.ClearAt(p[0], p[1])));
    R["los"] = Bits(pts.Select((p) => n.Los(p[0], p[1], sx, sy)));
    R["dirs"] = DirsOf(flow, pts);
    // поле потока для крупных монстров, несколько целей
    var flowB = new FlowField(n, 15);
    var txs = new List<double> { sx }; var tys = new List<double> { sy };
    foreach (var r in n.Rooms.Take(3)) { txs.Add(r.X); tys.Add(r.Y); }
    double[] tX = txs.ToArray(), tY = tys.ToArray();
    flowB.BuildMulti(tX, tY, tX.Length);
    R["flowB"] = FlowSum(flowB);
    R["dirsB"] = DirsOf(flowB, pts);
    // поля к разным целям (в том числе у стен: стартовые клетки вокруг цели отсекаются прямой видимостью)
    var flowPts = new JArray();
    for (int i = 0; i < 12; i++) { var p = pts[100 + i * 7]; var f = i % 2 != 0 ? flowB : flow; f.Build(p[0], p[1]); flowPts.Add(FlowSum(f)); }
    R["flowPts"] = flowPts;
    // ближайшие свободные точки
    var near = new JArray();
    for (int i = 0; i < 70; i++) {
      var p = pts[(int)Math.Floor(gen.Next() * pts.Count)]; double r = 4 + gen.Next() * 16, x = p[0], y = p[1];
      near.Add(A(Pt(n.NearestFree(x, y, r, 12)), Pt(n.NearestFree(x, y, r, 30, isReach)), Pt(n.NearestFreeCell(x, y, r, 20, (px, py, cx, cy) => (cx + cy) % 2 == 0)),
        Pt(n.SafeDrop(x, y, r)), Pt(n.SafeDrop(x, y, r, (px, py) => px > x)), n.Free(x, y, r) ? 1 : 0));
    }
    R["near"] = near;
    // случайные точки спавна
    var srng = new Rng(4711 + seed);
    var spawns = new JArray();
    for (int i = 0; i < 40; i++) spawns.Add(Pt(n.RandomSpawn(srng, sx, sy, 120, 12, new Body { X = sx, Y = sy }, 30)));
    for (int ri = 0; ri < Math.Min(4, n.Rooms.Count); ri++) {
      var r = n.Rooms[ri]; var reg = regs[ri];
      for (int i = 0; i < 10; i++) spawns.Add(Pt(n.RandomSpawn(srng, r.X, r.Y, r.R, 14, null, 0, (x, y) => n.InRegion(reg, x, y))));
    }
    R["spawns"] = spawns;
    // подходящей точки нет: после 120 попыток — safeDrop
    var fb1 = n.RandomSpawn(srng, sx, sy, 100, 12, null, 0, (x, y) => false);
    var fb2 = n.RandomSpawn(srng, -500, -500, 30, 12, null, 0);
    R["spawnFb"] = A(Pt(fb1), Pt(fb2));
    // зона внутри закрытой комнаты
    var local = new JArray();
    foreach (var r in n.Rooms.Take(3)) {
      n.SetLocalReach(RoomBody(r), r.X, r.Y, World.PLAYER_R);
      var o = new JObject { ["n"] = n.LocalReach != null ? Count(n.LocalReach) : -1, ["h"] = V(n.LocalReach != null ? HashBytes(n.LocalReach) : null), ["reach"] = Bits(pts.Select((p) => n.IsReach(p[0], p[1]))) };
      o["spawn"] = Pt(n.RandomSpawn(srng, r.X, r.Y, r.R, 10, null, 0));
      o["drop"] = Pt(n.SafeDrop(r.X + r.R, r.Y, 12));
      // герой стоит на краю комнаты и далеко от неё: зона строится от ближайшей подходящей клетки или не строится
      n.SetLocalReach(RoomBody(r), r.X + r.R, r.Y, World.PLAYER_R); o["n2"] = n.LocalReach != null ? Count(n.LocalReach) : -1; o["h2"] = V(n.LocalReach != null ? HashBytes(n.LocalReach) : null);
      n.SetLocalReach(RoomBody(r), sx, sy, World.PLAYER_R); o["n3"] = n.LocalReach != null ? Count(n.LocalReach) : -1; o["h3"] = V(n.LocalReach != null ? HashBytes(n.LocalReach) : null);
      n.SetLocalReach(null);
      local.Add(o);
    }
    R["local"] = local;
    // барьер закрытой комнаты (как nav.extraBlock в SA.Dungeon): всё вне пола комнаты — стена
    if (n.Rooms.Count > 0) {
      int ri = n.Rooms.Count - 1; var r = n.Rooms[ri]; var reg = regs[ri];
      if (legacy) n.ExtraBlockR = (x, y, rr) => !n.InRegion(reg, x, y);
      else n.ExtraBlockR = (x, y, rr) => !n.InRegion(reg, x, y);
      n.LocalReach = reg.Region;
      var B = new JObject { ["free"] = Bits(pts.Select((p) => n.Free(p[0], p[1], 9))), ["reach"] = Bits(pts.Select((p) => n.IsReach(p[0], p[1]))) };
      var bn = new JArray(); for (int i = 100; i < 130; i++) bn.Add(Pt(n.NearestFree(pts[i][0], pts[i][1], 9, 25)));
      B["near"] = bn;
      var fl = new FlowField(n, 8);
      fl.Build(r.X, r.Y, (cx, cy) => reg.Region[cy * w + cx] == 1);
      B["flow"] = FlowSum(fl);
      var bs = new JArray(); for (int i = 0; i < 10; i++) bs.Add(Pt(n.RandomSpawn(srng, r.X, r.Y, r.R, 12, new Body { X = r.X, Y = r.Y }, 40)));
      B["spawns"] = bs;
      var ent = new Body { X = r.X, Y = r.Y, R = 9, ReachOnly = true, Steer = true };
      var s0b = n.NearestFree(ent.X, ent.Y, 9, 30, isReach); if (s0b != null) { ent.X = s0b[0]; ent.Y = s0b[1]; }
      B["moves"] = Jerks(n, ent, gen, 300);
      n.ExtraBlockR = null; n.LocalReach = null;
      R["barrier"] = B;
    }
    // печать арены и целые ящики — только у процедурного данжа
    if (n.Proc != null && n.Proc.Kind == "dungeon") {
      int bi = n.Rooms.FindIndex((r) => r.Type == "boss");
      var seal = new byte[w * h];
      foreach (var d in regs[bi].Doors) foreach (int i in d.Cells) seal[i] = 1;
      n.ExtraBlockR = (x, y, rr) => { int cx = n.Cx(x), cy = n.Cy(y); return n.Inside(cx, cy) && seal[cy * w + cx] == 1; };
      var S = new JObject { ["n"] = Count(seal), ["free"] = Bits(regs[bi].Doors.Select((d) => n.Free(d.X, d.Y, 4))), ["near"] = new JArray(regs[bi].Doors.Select((d) => Pt(n.NearestFree(d.X, d.Y, 9, 12)))) };
      var ent = new Body { X = sx, Y = sy, R = 9, ReachOnly = true, Steer = true };
      S["walk"] = Walker(n, ent, n.Rooms[bi].X, n.Rooms[bi].Y, 1200);
      n.ExtraBlockR = null;
      R["seal"] = S;

      var bk = BkSetup(n);
      UpdateDyn(n, bk);
      n.ExtraBlockR = (x, y, rr) => bk.Grid.Count != 0 && BkAt(n, bk, x, y, rr);
      var K = new JObject { ["n"] = bk.List.Count, ["dyn"] = n.DynD != null ? (JToken)A(Sum(n.DynD), HashBytes(n.DynD)) : JValue.CreateNull() };
      K["free"] = Bits(pts.Select((p) => n.Free(p[0], p[1], 9)));
      FlowField fs8 = new FlowField(n, 8), fs15 = new FlowField(n, 15);
      fs8.BuildMulti(tX, tY, tX.Length); fs15.BuildMulti(tX, tY, tX.Length);
      K["flow8"] = FlowSum(fs8); K["flow15"] = FlowSum(fs15);
      K["dirs8"] = DirsOf(fs8, pts); K["dirs15"] = DirsOf(fs15, pts);
      // цели вплотную к целым предметам: путь может закончиться у предмета, но не идёт сквозь него
      var flowBk = new JArray();
      for (int i = 0; i < Math.Min(10, bk.List.Count); i++) { var f = i % 2 != 0 ? fs15 : fs8; f.Build((bk.List[i].Tx + 0.5) * n.Proc.T + 14, (bk.List[i].Ty + 0.5) * n.Proc.T + 6); flowBk.Add(FlowSum(f)); }
      K["flowBk"] = flowBk;
      var kn = new JArray(); for (int i = 100; i < 140; i++) kn.Add(A(Pt(n.NearestFree(pts[i][0], pts[i][1], 9, 12)), Pt(n.SafeDrop(pts[i][0], pts[i][1], 12))));
      K["near"] = kn;
      var e1 = new Body { X = sx, Y = sy, R = 9, ReachOnly = true, Steer = true };
      K["moves"] = Jerks(n, e1, gen, 600);
      var farRoom = n.Rooms[n.Rooms.Count - 1]; var e2 = new Body { X = sx, Y = sy, R = 9, ReachOnly = true, Steer = true };
      K["walk"] = Walker(n, e2, farRoom.X, farRoom.Y, 1500);
      // часть предметов разбита: поле расстояний пересчитано
      for (int i = 0; i < bk.List.Count; i++) if (i % 3 == 0) { var b = bk.List[i]; b.Dead = true; bk.Grid.Remove(b.Ty * n.Proc.Tw + b.Tx); }
      UpdateDyn(n, bk);
      K["dyn2"] = n.DynD != null ? (JToken)A(Sum(n.DynD), HashBytes(n.DynD)) : JValue.CreateNull();
      fs8.BuildMulti(tX, tY, tX.Length);
      K["flow8b"] = FlowSum(fs8);
      K["dirs8b"] = DirsOf(fs8, pts);
      n.ExtraBlockR = null; n.DynD = null;
      R["bk"] = K;
    }
    // движение: герой с автообходом, крупное существо без него, ходок к дальней цели
    var a = new Body { X = sx, Y = sy, R = 9, ReachOnly = true, Steer = true };
    var s0 = n.NearestFree(a.X, a.Y, 9, 40, isReach); a.X = s0[0]; a.Y = s0[1];
    R["movesA"] = Jerks(n, a, gen, 1500);
    var bb = new Body { X = sx, Y = sy, R = 14, ReachOnly = false, Steer = false };
    var s1 = n.NearestFree(bb.X, bb.Y, 14, 40); if (s1 != null) { bb.X = s1[0]; bb.Y = s1[1]; }
    R["movesB"] = Jerks(n, bb, gen, 500);
    // существо оказалось в стене или за краем карты: шаг выталкивает его на ближайшую свободную клетку; нулевой шаг — не движение
    var push = new JArray();
    var blocked = pts.Where((p) => !n.Free(p[0], p[1], 9)).Take(14).ToList();
    for (int i = 0; i < blocked.Count; i++) {
      var e = new Body { X = blocked[i][0], Y = blocked[i][1], R = 9, ReachOnly = i % 2 == 0, Steer = true }; var cp = new JArray();
      string ok = n.Move(e, 5, 3) ? "1" : "0"; cp.Add(A(e.X, e.Y));
      ok += n.Move(e, 0, 0) ? "1" : "0";
      ok += n.Move(e, 6, -4) ? "1" : "0"; cp.Add(A(e.X, e.Y));
      push.Add(new JObject { ["ok"] = ok, ["cp"] = cp });
    }
    R["push"] = push;
    double[] far = null; double fd = -1;
    foreach (var r in n.Rooms) { double d = U.Dist(r.X, r.Y, sx, sy); if (d > fd) { fd = d; far = new[] { r.X, r.Y }; } }
    foreach (var kv in n.Points) { double d = U.Dist(kv.Value[0], kv.Value[1], sx, sy); if (d > fd) { fd = d; far = kv.Value; } }
    if (far != null) {
      var t = n.NearestFree(far[0], far[1], 9, 12, isReach) ?? far;
      var e = new Body { X = s0[0], Y = s0[1], R = 9, ReachOnly = true, Steer = true };
      R["walk1"] = Walker(n, e, t[0], t[1], 2500);
    }
    // точка глубоко в стене: nearestFree не находит пола, зона досягаемости строится от самой точки
    double[] deep = null;
    for (int cy = 0; cy < h && deep == null; cy += 16) for (int cx = 0; cx < w; cx += 16) {
      double x = cx * cell + cell / 2, y = cy * cell + cell / 2;
      if (n.NearestFree(x, y, World.PLAYER_R, 40) == null) { deep = new[] { x, y }; break; }
    }
    if (deep != null) { var rc = n.ComputeReach(deep[0], deep[1], World.PLAYER_R); R["deep"] = A(deep[0], deep[1], Count(rc), HashBytes(rc)); } else R["deep"] = JValue.CreateNull();
    return R;
  }

  static ProcMap SynthMap(JObject j) {
    int w = (int)j["w"], h = (int)j["h"];
    var m = new ProcMap { Map = (string)j["map"], W = w, H = h, Cell = (double)j["cell"], Scale = J.Num(j, "scale"), ImgW = J.Num(j, "imgW"), ImgH = J.Num(j, "imgH"), Start = J.NumArr(j["start"]), WalkArr = new byte[w * h] };
    var rows = (JArray)j["walk"];
    for (int y = 0; y < h; y++) { string row = (string)rows[y]; for (int x = 0; x < w; x++) m.WalkArr[y * w + x] = (byte)(row[x] == '1' ? 1 : 0); }
    var rooms = J.Arr(j, "rooms");
    if (rooms != null) { m.Rooms = new List<ProcNavRoom>(); foreach (JArray r in rooms) m.Rooms.Add(new ProcNavRoom { Id = (string)r[0], X = (double)r[1], Y = (double)r[2], R = (double)r[3] }); }
    var pts = J.Arr(j, "points");
    if (pts != null) { m.Points = new OMap<double[]>(); foreach (JArray p in pts) m.Points[(string)p[0]] = new[] { (double)p[1], (double)p[2] }; }
    return m;
  }

  static JObject LoadExpected() {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, "parity_procgen.json"))) d = d.Parent;
    if (d == null) throw new Exception("Не найден parity_procgen.json (его пишет node parity_procgen_gen.js)");
    using (var r = new JsonTextReader(new StringReader(File.ReadAllText(Path.Combine(d.FullName, "parity_procgen.json")))) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double }) return JObject.Load(r);
  }

  public static int Run() {
    var exp = LoadExpected();
    var D = TestUtil.LoadData();
    c = new Checker();
    comparisons = 0; mismatches = 0; approx = 0; maxErr = 0;

    c.Check("PLAYER_R как в world.js", World.PLAYER_R == (double)exp["playerR"]);
    {
      var d = new Differ();
      d.Diff("consts", new JObject { ["T"] = ProcGen.T, ["CELL"] = ProcGen.CELL, ["VOID"] = ProcGen.VOID, ["FLOOR"] = ProcGen.FLOOR, ["WALL"] = ProcGen.WALL, ["BLOCK"] = ProcGen.BLOCK,
        ["G_LAVA"] = ProcGen.G_LAVA, ["G_THORN"] = ProcGen.G_THORN, ["G_WATER"] = ProcGen.G_WATER, ["G_PLANK"] = ProcGen.G_PLANK, ["G_ICE"] = ProcGen.G_ICE, ["G_POISON"] = ProcGen.G_POISON, ["G_CONV"] = ProcGen.G_CONV }, exp["consts"], false);
      Report("ProcGen: константы", d, "");
    }
    {
      var d = new Differ(); var list = (JArray)exp["themes"];
      foreach (JObject e in list) {
        int floor = (int)e["floor"]; string level = (string)e["level"];
        d.Diff("themeOf(" + floor + ", '" + level + "')", Guard(() => ThemeRow(ProcGen.ThemeOf(floor, level))), e["t"], false);
      }
      Report("ProcGen.themeOf: темы этажей и уровней", d, "тем " + list.Count);
    }
    {
      var d = new Differ(); var list = (JArray)exp["layouts"];
      foreach (JObject e in list) {
        var o = new ProcDungeonOpts { Seed = (long)e["seed"], Combat = (int)e["combat"], Specials = e["specials"].Select((t) => (string)t).ToList() };
        var got = Guard(() => {
          var L = ProcGen.Layout(o);
          return new JObject {
            ["start"] = L.Start.Id,
            ["rooms"] = new JArray(L.Rooms.Select((r) => (JToken)A(r.Id, r.Type, r.Gx, r.Gy, r.Links.Select((x) => x.Id).ToList()))),
            ["edges"] = new JArray(L.Edges.Select((ed) => (JToken)A(ed[0].Id, ed[1].Id))),
          };
        });
        var want = new JObject { ["start"] = e["start"], ["rooms"] = e["rooms"], ["edges"] = e["edges"] };
        d.Diff("layout seed=" + o.Seed + " combat=" + o.Combat, got, want, false);
      }
      Report("ProcGen.layout: граф комнат", d, "графов " + list.Count);
    }
    {
      var d = new Differ(); var list = (JArray)exp["dungeons"]; int badMaps = 0;
      for (int i = 0; i < list.Count; i++) {
        var o = (JArray)list[i]["o"]; var want = (JObject)list[i]["r"];
        long before = d.Bad;
        d.Diff("данж #" + i + " [" + OptsName(o) + "]", Guard(() => Describe(ProcGen.Dungeon(DungeonOpts(o)), want["decoFull"] != null)), want, false);
        if (d.Bad != before) badMaps++;
      }
      Report("ProcGen.dungeon: полная структура карт", d, "карт " + list.Count + ", с расхождениями " + badMaps);
    }
    {
      var d = new Differ(); var list = (JArray)exp["lobbies"];
      for (int i = 0; i < list.Count; i++) {
        var o = list[i]["o"]; var want = (JObject)list[i]["r"];
        d.Diff("лобби #" + i + " " + o.ToString(Formatting.None), Guard(() => Describe(ProcGen.Lobby(LobbyOpts(o)), want["decoFull"] != null)), want, false);
      }
      Report("ProcGen.lobby: полная структура (праздники " + string.Join(", ", exp["seasons"].Select((t) => (string)t)) + " и без, город открыт/закрыт)", d, "карт " + list.Count);
    }
    {
      var d = new Differ();
      d.Diff("город", Guard(() => Describe(ProcGen.Town(), true)), (JObject)exp["town"], false);
      Report("ProcGen.town: полная структура города (улицы, дома, собор, точки)", d, "");
    }
    {
      var d = new Differ();
      d.Diff("город", Guard(() => Describe(ProcGen.Town(), true)), (JObject)exp["town"], false);
      Report("ProcGen.town: полная структура города (улицы, дома, собор, предметы, точки)", d, "");
    }
    var nav = (JObject)exp["nav"];
    {
      var d = new Differ();
      d.Diff("nav", Guard(() => NavChecks(new NavGrid(ProcGen.Town()), 2500, true, false)), nav["town"], false);
      Report("NavGrid на городе", d, "");
    }
    {
      var d = new Differ();
      d.Diff("nav", Guard(() => NavChecks(new NavGrid(ProcGen.Town()), 2500, true, false)), nav["town"], false);
      Report("NavGrid на городе", d, "");
    }
    {
      var list = (JArray)nav["proc"];
      for (int i = 0; i < list.Count; i++) {
        var o = (JArray)list[i]["o"]; var d = new Differ(); int idx = i;
        d.Diff("nav", Guard(() => NavChecks(new NavGrid(ProcGen.Dungeon(DungeonOpts(o))), 1000 + idx, true, false)), list[i]["r"], false);
        Report("NavGrid на процедурном данже " + OptsName(o), d, "");
      }
    }
    {
      var list = (JArray)nav["lobby"];
      for (int i = 0; i < list.Count; i++) {
        var o = list[i]["o"]; var d = new Differ(); int idx = i;
        d.Diff("nav", Guard(() => NavChecks(new NavGrid(ProcGen.Lobby(LobbyOpts(o))), 2000 + idx, true, false)), list[i]["r"], false);
        Report("NavGrid на лобби " + o.ToString(Formatting.None), d, "");
      }
    }
    {
      var classic = (JObject)nav["classic"]; int i = 0;
      var light = new Differ(); int lightMaps = 0;
      foreach (var kv in classic) {
        string map = kv.Key; var want = (JObject)kv.Value; int idx = i++;
        bool heavy = want["movesA"] != null;
        var d = heavy ? new Differ() : light;
        d.Diff("карта " + map, Guard(() => {
          if (!D.Nav.Has(map)) throw new Exception("нет карты " + map + " в data/nav");
          return NavChecks(new NavGrid(D.Nav[map]), 3000 + idx, heavy, true);
        }), want, false);
        if (heavy) Report("NavGrid на нарисованной карте " + map + " (полный набор)", d, ""); else lightMaps++;
      }
      Report("NavGrid на остальных нарисованных картах (сетка, clearance, reach, регионы комнат, поле потока)", light, "карт " + lightMaps);
      c.Check("нарисованные карты: набор совпадает с data/nav", classic.Count == D.Nav.Count, classic.Count + " / " + D.Nav.Count);
    }
    {
      // искусственные карты: пол до края сетки, описание без scale, imgW, rooms и points
      var list = (JArray)nav["synth"];
      for (int i = 0; i < list.Count; i++) {
        var j = (JObject)list[i]["j"]; var d = new Differ(); int idx = i;
        d.Diff("nav", Guard(() => NavChecks(new NavGrid(SynthMap(j)), 4000 + idx, true, false)), list[i]["r"], false);
        Report("NavGrid на искусственной карте " + (string)j["map"], d, "");
      }
    }
    Console.WriteLine("Сравнений: " + comparisons + ", расхождений: " + mismatches + (approx > 0 ? ", в пределах допуска 1e-6: " + approx + " (наибольшее " + maxErr.ToString("E2") + ")" : ""));
    Console.WriteLine(c.Fails != 0 ? "Ошибок паритета (процедурные карты и навигация): " + c.Fails : "Паритет процедурных карт и навигации с JS подтверждён (" + c.Total + " проверок)");
    return c.Fails != 0 ? 1 : 0;
  }
}

}
