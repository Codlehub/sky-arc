// Паритет части «D — существа» с JS: эталон parity_creatures.json пишет parity_creatures_gen.js, выполняя настоящие
// src/core/{ai,bosses,guards,arena,modes,pets}.js в node. Здесь те же случаи повторяются в C# на таком же «минимальном» мире
// (World без конструктора: заданы только нужные поля) и сравниваются поле за полем. Числа — точно, кроме значений после
// sin/cos/atan2: там допуск 1e-9 (отн.), такие совпадения считаются отдельно.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;

namespace SkyArc.Tests {

public static class ParityCreatures {
  static GameData D;
  static Mulberry Mul;
  static int checks, bad, near, shown;
  static double maxDev;
  const int SHOW = 20;

  static string FindFile(string name) {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, name))) d = d.Parent;
    if (d == null) throw new Exception("Не найден " + name + " (создайте: node parity_creatures_gen.js)");
    return Path.Combine(d.FullName, name);
  }
  static void Reseed(long seed) { Mul = new Mulberry(seed); U.RandomSource = Mul; }

  // ---------- сравнение ----------
  static bool IsNull(JToken t) { return t == null || t.Type == JTokenType.Null || t.Type == JTokenType.Undefined; }
  static bool IsNum(JToken t) { return t.Type == JTokenType.Integer || t.Type == JTokenType.Float; }
  static readonly SortedDictionary<string, int> failBy = new SortedDictionary<string, int>();
  static void Fail(string path, string what) {
    bad++; if (shown++ < SHOW) Console.WriteLine("FAIL " + path + " — " + what);
    int k = path.IndexOf('['); string sec = k > 0 ? path.Substring(0, k) : path; int n; failBy.TryGetValue(sec, out n); failBy[sec] = n + 1;
  }
  static string Sh(JToken t) { var s = t == null ? "∅" : t.ToString(Formatting.None); return s.Length > 160 ? s.Substring(0, 160) + "…" : s; }
  static void Cmp(string path, JToken c, JToken js) {
    if (IsNull(c) || IsNull(js)) { checks++; if (!(IsNull(c) && IsNull(js))) Fail(path, "C# " + Sh(c) + " / JS " + Sh(js)); return; }
    if (IsNum(c) || IsNum(js)) {
      checks++;
      if (!(IsNum(c) && IsNum(js))) { Fail(path, "C# " + Sh(c) + " / JS " + Sh(js)); return; }
      double a = (double)c, b = (double)js;
      if (a == b) return;
      double dev = Math.Abs(a - b), lim = 1e-9 * Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
      if (dev <= lim) { near++; maxDev = Math.Max(maxDev, dev / Math.Max(1, Math.Abs(b))); return; }
      Fail(path, "C# " + a.ToString("R") + " / JS " + b.ToString("R"));
      return;
    }
    if (c.Type == JTokenType.Array && js.Type == JTokenType.Array) {
      var x = (JArray)c; var y = (JArray)js;
      if (x.Count != y.Count) { checks++; Fail(path, "длина C# " + x.Count + " / JS " + y.Count + ": C# " + Sh(x) + " / JS " + Sh(y)); return; }
      for (int i = 0; i < x.Count; i++) { int b0 = bad; Cmp(path + "[" + i + "]", x[i], y[i]); if (bad - b0 > 3) return; }
      return;
    }
    if (c.Type == JTokenType.Object && js.Type == JTokenType.Object) {
      var x = (JObject)c; var y = (JObject)js;
      foreach (var p in y.Properties()) { int b0 = bad; Cmp(path + "." + p.Name, x[p.Name], p.Value); if (bad - b0 > 3) return; }
      foreach (var p in x.Properties()) if (y[p.Name] == null) { checks++; Fail(path + "." + p.Name, "лишнее поле в C#"); }
      return;
    }
    checks++;
    if (c.Type == JTokenType.String && js.Type == JTokenType.String) { if ((string)c != (string)js) Fail(path, "C# «" + (string)c + "» / JS «" + (string)js + "»"); return; }
    if (c.Type == JTokenType.Boolean && js.Type == JTokenType.Boolean) { if ((bool)c != (bool)js) Fail(path, "C# " + (bool)c + " / JS " + (bool)js); return; }
    Fail(path, "тип C# " + c.Type + " / JS " + js.Type + ": " + Sh(c) + " / " + Sh(js));
  }

  // ---------- построение JSON ----------
  static JToken Tk(object o) {
    if (o == null) return JValue.CreateNull();
    if (o is JToken t) return t;
    if (o is double d) return double.IsNaN(d) || double.IsInfinity(d) ? JValue.CreateNull() : new JValue(d);
    if (o is int i) return new JValue((double)i);
    if (o is long l) return new JValue((double)l);
    if (o is bool b) return new JValue(b);
    if (o is string s) return new JValue(s);
    if (o is IEnumerable<string> ls) { var a = new JArray(); foreach (var x in ls) a.Add(Tk(x)); return a; }
    if (o is IEnumerable<double> ld) { var a = new JArray(); foreach (var x in ld) a.Add(Tk(x)); return a; }
    throw new Exception("Tk: " + o.GetType());
  }
  static JArray A(params object[] xs) { var a = new JArray(); foreach (var x in xs) a.Add(Tk(x)); return a; }
  static JArray Map<T>(IEnumerable<T> xs, Func<T, object> f) { var a = new JArray(); foreach (var x in xs) a.Add(Tk(f(x))); return a; }
  static string S0(string s) { return string.IsNullOrEmpty(s) ? null : s; }
  static double Num(double? v) { return v ?? 0; }

  static JArray StView(StatusBag s) { return A(s.Burn, s.BurnStacks, s.BurnDps, s.Wet, s.Slow, s.SlowPct, s.Toxin, s.Stun, s.Curse, s.Mark, s.Poison, s.Shock, s.ShockImm); }
  static JArray EnemyView(Enemy e) {
    return A(e.Type, S0(e.Name), S0(e.Sprite), S0(e.Tint), e.X, e.Y, e.R, e.H, e.Hp, e.MaxHp, e.DmgMul, S0(e.El), e.Speed, e.Face, S0(e.Dir), e.WalkT,
      S0(e.State), e.StateT, e.AtkCd, e.ContactCd, e.VulnTime, e.ShieldTime, e.Invuln, e.Front, e.HurtT, e.SpawnT, e.Summoned, e.Alpha,
      e.Xp, Tk(e.Coins), e.Moves != null ? Tk(e.Moves) : null, Tk(e.LastMoves), e.JumpT, e.JumpDur, e.Elite, e.ReachOnly, e.Hidden, e.Moving,
      e.WindT, e.WindD, e.WindFx, e.StrikeT, S0(e.Move), e.OrbT, e.OrbDir, e.DashLen, e.DashSpeed, e.DashK, e.DashHit, e.DashKnock, e.DashKFor,
      e.Chain, e.TrailT, e.DashTrail, e.LeapVx, e.LeapVy, e.AtkA, e.CdMul, e.Enraged, S0(e.Filter), e.SigCd.HasValue ? (object)e.SigCd.Value : null, e.SigBusy, e.DotT,
      S0(e.Affix), e.ShieldHp, e.ShieldMax, e.SummonCd, e.Summons, e.TauntT, e.Dead, StView(e.Status));
  }
  static JArray BossView(Enemy b) {
    return A(EnemyView(b), b.IsBoss, S0(b.BaseEl), b.Tele, b.ProjK, b.Lead, (double)b.Phase, b.Busy, b.IdleT, Tk(b.History), b.SinceSig, b.Revealed,
      b.MoveWhileBusy, b.Dashing, b.FaceLock, b.Strikes != null ? Tk(b.Strikes) : null, b.DecoyOf != null ? 1.0 : 0.0, b.LifeT);
  }
  static string KindName(ShapeKind k) { var s = k.ToString(); return char.ToLowerInvariant(s[0]) + s.Substring(1); }
  static JArray ShapeView(Shape s) { return A(KindName(s.Kind), s.X, s.Y, s.R, s.R1, s.R2, s.A, s.W, s.Len); }
  static JArray HzView(Hazard z) {
    return A(S0(z.Owner), S0(z.Color), ShapeView(z.Shape), z.T, z.T0, z.Active, z.Dmg, z.Persist, z.Tick, z.TickT, z.Slow, S0(z.El),
      z.TelegraphOnly, z.Beam, z.Wave, z.Chase, z.TrailT, z.Fx != null ? A(S0(z.Fx.Kind), z.Fx.R, z.Fx.A, z.Fx.Len, S0(z.Fx.Color)) : null, z.Boss != null, z.OnFire != null, z.Follow != null);
  }
  // Projectile.Homing: в этой копии bool, после слияния с частью C — double; сравнивается только «есть / нет».
  static bool Homing(Projectile p) { return Convert.ToDouble((object)p.Homing) != 0; }
  static JArray PrView(Projectile p) {
    return A(S0(p.Owner), p.X, p.Y, p.Vx, p.Vy, p.R, p.Life, p.Dmg, S0(p.Color), S0(p.ProjKind), p.Ghost, p.Accel, p.Spin, p.Slow, Homing(p), p.HomeT, S0(p.El));
  }
  static JArray EvView(GameEvent ev) {
    object v = null;
    if (ev.Type == "dmg") v = ev.VText != null ? (object)ev.VText : ev.V;
    return A(ev.Type, S0(ev.Kind), S0(ev.Name), S0(ev.Text), ev.Sub, v, ev.Type == "banner" ? (object)ev.Small : null);
  }
  static JArray HeroView(Hero h) { return A(h.X, h.Y, h.Hp, h.ShieldHp, h.ShieldT, StView(h.Status), h.Vx, h.Vy); }
  static JArray PetView(Pet p) { return A(p.Id, p.X, p.Y, p.Face, p.Cd, p.CdT, p.Flash, p.Stuck, p.Moving, p.WalkT, p.Power.Lvl, p.Power.Mul, p.Power.Cd); }
  static JArray PrmView(PatternParams p) {
    p = p ?? new PatternParams();
    return A(A(p.Sig, p.Diag, p.Seq, p.Trail, p.Zigzag, p.Gaps),
      A(p.N, p.Spread, p.Dmg, p.Count, p.Len, p.Windup, p.Arms, p.Dur, p.Spikes, p.Repeat, p.Delay, p.R, p.Stay, p.W, p.Arc, p.Interval, p.Speed, p.Turn, p.Vuln, p.Width),
      S0(p.Around), S0(p.Type));
  }
  static JArray PoolView(List<BossPattern> l) { return Map(l, (x) => A(x.Name, PrmView(x.Prm))); }

  // ---------- мир стенда ----------
  sealed class Ctx {
    public World W;
    public double[] Ph = new double[0], Lx = new double[0], Ly = new double[0];
    public double FlowTimer;
  }
  sealed class FOpt { public bool MoveHero, Pets, Weather, Enemies, BossOnly, Hz; public Enemy WindCue; }
  static readonly FieldInfo DField = typeof(World).GetField("D");
  static Hero MkHero(int i, double x, double y) {
    return new Hero { Kind = "hero", Id = "h" + i, X = x, Y = y, R = 9, H = 40, Face = 0, Down = false, Iframe = 1e9, Speed = 130, Hp = 100, MaxHp = 100, BaseDmg = 1, BaseSpeed = 130, DmgMul = 1 };
  }
  static LevelDef Lv(double lvl, double floor, List<string> enemies = null) { return new LevelDef { Lvl = lvl, Floor = floor, Enemies = enemies ?? new List<string>() }; }
  static Ctx MkWorld(long seed, NavGrid nav = null, string kind = "dungeon", LevelDef level = null, double[] mod = null, List<double[]> heroes = null, ProfileData profile = null) {
    var w = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
    DField.SetValue(w, D);
    w.Profile = profile; w.Nav = nav; w.Kind = kind; w.Level = level; w.Rng = new Rng(seed); w.Time = 0;
    w.Events = new List<GameEvent>(); w.Enemies = new List<Enemy>(); w.Projectiles = new List<Projectile>(); w.Hazards = new List<Hazard>();
    w.Timers = new List<TimerEntry>(); w.Decoys = new List<Decoy>();
    w.Mod = new ModDef { Hp = mod != null ? mod[0] : 1, Dmg = mod != null ? mod[1] : 1, Reward = 1 };
    w.Bless = new OMap<double>(); w.BlessCount = new OMap<double>(); w.ElBonus = new OMap<double>(); w.StaminaK = 1;
    w.Wx = new WxState();
    w.Pet = null; w.Weather = null; w.Tide = null; w.WeatherT = 0;
    var c = new Ctx { W = w };
    w.Heroes = new List<Hero>();
    heroes = heroes ?? new List<double[]>();
    c.Ph = new double[heroes.Count]; c.Lx = new double[heroes.Count]; c.Ly = new double[heroes.Count];
    for (int i = 0; i < heroes.Count; i++) { w.Heroes.Add(MkHero(i, heroes[i][0], heroes[i][1])); c.Ph[i] = i * 1.7; c.Lx[i] = double.NaN; c.Ly[i] = double.NaN; }
    w.Player = w.Heroes.Count > 0 ? w.Heroes[0] : null;
    if (nav != null) { w.FlowSmall = new FlowField(nav, 8); w.FlowBig = new FlowField(nav, 15); }
    return c;
  }
  static List<double[]> Pts(int n, double x = 0, double y = 0) { var l = new List<double[]>(); for (int i = 0; i < n; i++) l.Add(new[] { x, y }); return l; }
  sealed class MapCtx { public NavGrid Nav; public NavRoom Room; }
  static MapCtx MkNav(long seed, int floor, string level, bool barrier) {
    var nav = new NavGrid(ProcGen.Dungeon(new ProcDungeonOpts { Seed = seed, Combat = 3, Floor = floor, Level = level }));
    var room = nav.Rooms.Find((r) => r.Type == "combat") ?? nav.Rooms[0];
    nav.ComputeReach(room.X, room.Y, 9);
    if (barrier) { var R = room.Rect; nav.ExtraBlockR = (x, y, r) => x - r < R[0] || x + r > R[2] || y - r < R[1] || y + r > R[3]; }
    return new MapCtx { Nav = nav, Room = room };
  }
  static void Frame(Ctx c, double dt, FOpt o) {
    var w = c.W;
    w.Time += dt;
    var tl = w.Timers;
    for (int i = 0; i < tl.Count; i++) { var t = tl[i]; t.T -= dt; if (t.T <= 0 && !t.Done) { t.Done = true; t.Fn(); } }
    w.Timers = w.Timers.FindAll((t) => !t.Done);
    if (o.MoveHero) for (int i = 0; i < w.Heroes.Count; i++) { var h = w.Heroes[i]; w.Nav.Move(h, U.Cos(w.Time * 0.7 + c.Ph[i]) * 55 * dt, U.Sin(w.Time * 1.1 + c.Ph[i]) * 55 * dt); }
    for (int i = 0; i < w.Heroes.Count; i++) {
      var h = w.Heroes[i];
      if (!double.IsNaN(c.Lx[i]) && dt > 0) { h.Vx = (h.X - c.Lx[i]) / dt; h.Vy = (h.Y - c.Ly[i]) / dt; }
      c.Lx[i] = h.X; c.Ly[i] = h.Y;
    }
    if (o.Pets && w.Pet != null) Pets.Update(w, dt);
    if (o.Weather) Modes.UpdateWeather(w, dt);
    if (o.WindCue != null) Bosses.WindCue(w, o.WindCue);
    // зоны: упрощённый шаг (возраст, отсчёт сигнала, follow) — одинаковый в обоих стендах; урона по героям нет (iframe)
    if (o.Hz) { var hl = w.Hazards; for (int i = 0; i < hl.Count; i++) { var z = hl[i]; z.Age += dt; if (z.T > 0) z.T -= dt; if (z.Follow != null) z.Follow(z, dt); } }
    c.FlowTimer -= dt;
    if (c.FlowTimer <= 0 && w.Enemies.Count > 0) {
      c.FlowTimer = 0.25;
      var al = w.AliveHeroes(); var xs = new double[al.Count]; var ys = new double[al.Count];
      for (int i = 0; i < al.Count; i++) { xs[i] = al[i].X; ys[i] = al[i].Y; }
      w.FlowSmall.BuildMulti(xs, ys, al.Count, null); w.FlowBig.BuildMulti(xs, ys, al.Count, null);
    }
    if (o.Enemies) {
      var en = w.Enemies;
      for (int i = 0; i < en.Count; i++) {
        var e = en[i];
        if (o.BossOnly && !e.IsBoss) continue;
        if (e.TauntT > 0) e.TauntT -= dt;
        if (!string.IsNullOrEmpty(e.Affix)) Modes.UpdateAffix(w, e, dt);
        AI.Update(w, e, dt);
      }
    }
  }
  static void Tail(JObject o, Ctx c) {
    var w = c.W;
    o["hz"] = Map(w.Hazards, (z) => HzView(z)); o["pr"] = Map(w.Projectiles, (p) => PrView(p)); o["ev"] = Map(w.Events, (e) => EvView(e));
    o["probe"] = w.Rng.Next(); o["calls"] = (double)Mul.Calls;
  }
  static void WithBare(bool bare, Action fn) {
    var df = D.Sys.Difficulty; var pc = D.Sys.Pace;
    if (bare) { D.Sys.Difficulty = null; D.Sys.Pace = null; }
    try { fn(); } finally { D.Sys.Difficulty = df; D.Sys.Pace = pc; }
  }
  // Ошибка C# в одном случае не останавливает проверку остальных.
  static JToken Guard(Func<JToken> f) { try { return f(); } catch (Exception e) { return new JValue("ИСКЛЮЧЕНИЕ " + TestUtil.FirstLines(e, 3)); } }
  static void Case(string path, Func<JToken> f, JToken js) { Cmp(path, Guard(f), js); }

  // ---------- случаи ----------
  sealed class Cfg { public double Lvl; public bool Elite; public int Party; public double[] Mod; public EnemyOpts Opts; public bool Bare, NoLevel; }

  static JToken Consts() {
    var o = new JObject();
    o["wind"] = A(AI.WIND_MIN, AI.WIND_MAX);
    o["defMoves"] = Map(AI.DEFAULT_MOVES, (kv) => A(kv.Key, Tk(kv.Value)));
    o["moves"] = Map(AI.MOVES, (kv) => A(kv.Key, kv.Value.Wk, kv.Value.After, kv.Value.Start != null));
    o["hard"] = A(A("dmg", Bosses.HARD.Dmg), A("dmgFloor", Bosses.HARD.DmgFloor), A("hp", Bosses.HARD.Hp), A("tele", Bosses.HARD.Tele), A("telePhase", Bosses.HARD.TelePhase),
      A("teleMin", Bosses.HARD.TeleMin), A("proj", Bosses.HARD.Proj), A("lead", Bosses.HARD.Lead), A("leadPhase", Bosses.HARD.LeadPhase), A("contactCd", Bosses.HARD.ContactCd), A("enrageAt", Bosses.HARD.EnrageAt));
    o["extra"] = Map(Bosses.EXTRA, (kv) => A(kv.Key, PoolView(kv.Value)));
    o["defExtra"] = PoolView(Bosses.DEFAULT_EXTRA);
    o["kinds"] = Tk(Guards.KINDS);
    o["busy"] = Map(Guards.KINDS, (k) => Guards.Busy(k));
    return o;
  }

  public static int Run() {
    var oldRnd = U.RandomSource;
    D = TestUtil.LoadData();
    ProfileService.Init(D); Combat.Init(D);
    JObject X;
    using (var r = new JsonTextReader(new StreamReader(FindFile("parity_creatures.json"))) { FloatParseHandling = FloatParseHandling.Double, DateParseHandling = DateParseHandling.None }) X = JObject.Load(r);
    checks = bad = near = shown = 0; maxDev = 0; failBy.Clear();
    var ENEMY_IDS = D.Enemies.Keys; var BOSS_IDS = D.Bosses.Keys; var AFFIX = D.Sys.Affixes.Keys; var LEVELS = D.LevelOrder;
    var counts = new List<string>();
    try {
      Case("consts", Consts, X["consts"]);

      // ---- враги ----
      var CFG = new[] {
        new Cfg { Lvl = 1, Party = 1, Mod = new double[] { 1, 1 } },
        new Cfg { Lvl = 7, Elite = true, Party = 1, Mod = new[] { 1.3, 1.2 } },
        new Cfg { Lvl = 18, Party = 3, Mod = new double[] { 1, 1 }, Opts = new EnemyOpts { HpMul = 0.5, Summoned = true } },
        new Cfg { Lvl = 25, Elite = true, Party = 5, Mod = new[] { 2, 1.5 }, Opts = new EnemyOpts { Scale = 1.45, HpMul = 2.4, Name = "Мини-босс: тест", NoSpawnAnim = true } },
        new Cfg { Lvl = 12, Party = 2, Mod = new double[] { 1, 1 }, Bare = true },
        new Cfg { Lvl = 0, Elite = true, Party = 1, Mod = new double[] { 1, 1 }, NoLevel = true },
        new Cfg { Lvl = 3.5, Party = 1, Mod = new[] { 0.8, 0.9 }, Opts = new EnemyOpts { Scale = 0.7 } },
      };
      int mi = 0;
      for (int i = 0; i < ENEMY_IDS.Count; i++) for (int j = 0; j < CFG.Length; j++) {
        int ii = i, jj = j; var cf = CFG[j]; string id = ENEMY_IDS[i];
        Case("make[" + id + "," + j + "]", () => {
          Reseed(100 + ii * 10 + jj);
          var c = MkWorld(7 + ii * 13 + jj, level: cf.NoLevel ? null : Lv(cf.Lvl, 1 + (jj % 5)), mod: cf.Mod, heroes: Pts(cf.Party));
          var w = c.W; var r = new JObject();
          WithBare(cf.Bare, () => {
            var e = AI.MakeEnemy(w, id, 100 + ii, 200 + jj, cf.Opts);
            r["v0"] = EnemyView(e); r["c0"] = (double)Mul.Calls;
            string aff = AFFIX[(ii + jj) % AFFIX.Count], aff2 = jj % 2 != 0 ? Modes.RollAffix(w) : null;
            Modes.ApplyAffix(w, e, aff); if (aff2 != null) Modes.ApplyAffix(w, e, aff2);
            r["aff"] = aff; r["aff2"] = Tk(aff2); r["v1"] = EnemyView(e);
            r["reach"] = Map(e.Moves, (m) => AI.MOVES[m].Reach(e, e.Def.Atk)); r["max"] = AI.MaxReach(e);
          });
          var o = new JObject { ["id"] = id, ["c"] = (double)jj, ["r"] = r, ["calls"] = (double)Mul.Calls, ["probe"] = w.Rng.Next() };
          return o;
        }, X["make"][mi++]);
      }
      counts.Add("враги " + mi);

      // ---- боссы ----
      var BCFG = new[] {
        new Cfg { Lvl = 1, Party = 1, Mod = new double[] { 1, 1 } }, new Cfg { Lvl = 9, Party = 3, Mod = new[] { 1.2, 1.1 } },
        new Cfg { Lvl = 22, Party = 5, Mod = new double[] { 1, 1 }, Bare = true }, new Cfg { Lvl = 0, Party = 1, Mod = new double[] { 1, 1 }, NoLevel = true },
      };
      double[] BFLOOR = { 1, 2, 5, 0 };
      int bi = 0;
      for (int i = 0; i < BOSS_IDS.Count; i++) for (int j = 0; j < BCFG.Length; j++) {
        int ii = i, jj = j; var cf = BCFG[j]; string id = BOSS_IDS[i];
        Case("boss[" + id + "," + j + "]", () => {
          Reseed(500 + ii * 10 + jj);
          var c = MkWorld(3 + ii, level: cf.NoLevel ? null : Lv(cf.Lvl, BFLOOR[jj]), mod: cf.Mod, heroes: Pts(cf.Party));
          Enemy b = null;
          WithBare(cf.Bare, () => { b = Bosses.Make(c.W, id, 300, 400, null); });
          return new JObject { ["id"] = id, ["c"] = (double)jj, ["v"] = BossView(b), ["calls"] = (double)Mul.Calls };
        }, X["boss"][bi++]);
      }
      int pi = 0;
      foreach (var id in BOSS_IDS) {
        var c = MkWorld(1, heroes: Pts(1)); Reseed(1);
        var b = Bosses.Make(c.W, id, 0, 0, null);
        var def = D.Bosses[id]; var els = new List<string> { b.BaseEl, "nope" }; els.AddRange(Bosses.EXTRA.Keys);
        for (int p = 0; p < def.Phases.Count + 1; p++) foreach (var el in els) {
          int pp = p; string ell = el;
          Case("pool[" + id + "," + p + "," + el + "]", () => {
            b.Phase = pp; b.BaseEl = ell;
            JToken r;
            try { r = PoolView(Bosses.Pool(b)); } catch (Exception) { r = "throw"; }
            return new JObject { ["id"] = id, ["p"] = (double)pp, ["el"] = ell, ["r"] = r, ["at"] = pp < def.Phases.Count ? Tk(def.Phases[pp].At) : null, ["pel"] = pp < def.Phases.Count ? Tk(S0(def.Phases[pp].El)) : null };
          }, X["pool"][pi++]);
        }
      }
      counts.Add("боссы " + bi + ", наборы приёмов " + pi);

      // ---- режимы ----
      var M = X["modes"];
      int ri = 0;
      foreach (var jr in (JArray)M["rift"]) {
        int cl = (int)jr["cl"]; double hl = (double)jr["hl"];
        Case("rift[" + cl + "," + hl + "]", () => {
          var p = ProfileService.Fresh();
          for (int i = 0; i < cl; i++) p.Cleared[LEVELS[i]] = new ClearedData { Count = 1, Best = 1 };
          p.HeroProg[p.ActiveHero] = new HeroProgress { Level = hl, Xp = 0 };
          var o = new JObject { ["cl"] = (double)cl, ["hl"] = hl, ["cand"] = Tk(Modes.RiftCandidates(D, p)) };
          var arr = new JArray();
          foreach (var js in (JArray)jr["r"]) {
            long seed = (long)(double)js[0][1];
            var R = Modes.MakeRift(D, p, seed); var Ab = Modes.MakeAbyssBlock(D, p, seed); var A2 = Modes.MakeAbyssBlock(D, p, seed + 3 * 7919);
            arr.Add(A(A(R.Mode, (double)R.Seed, LvView(R.Level), R.BaseId, R.Tier, R.Weather, R.Tide, R.RandomEl, R.AffixRate, Tk(R.StashRooms)), A(LvView(Ab.Level), Tk(Ab.Bosses), Ab.Weather), A(LvView(A2.Level), Tk(A2.Bosses), A2.Weather)));
          }
          o["r"] = arr;
          return o;
        }, jr);
        ri++;
      }
      int si = 0;
      foreach (var jb in (JArray)M["bless"]) {
        long seed = (long)(double)jb["seed"];
        Case("bless[" + seed + "]", () => {
          var c = MkWorld(seed, heroes: Pts(2)); var w = c.W;
          w.Heroes[0].Hp = 30; w.Heroes[1].Hp = 80; w.Heroes[1].MaxHp = 140;
          var steps = new JArray();
          for (int i = 0; i < 30; i++) {
            var opt = Modes.BlessingOptions(D, w);
            if (i == 12) w.Heroes[1].Down = true;
            if (opt.Count > 0) Modes.ApplyBlessing(w, opt[(int)((i * 7 + seed) % opt.Count)]);
            steps.Add(A(Map(opt, (b) => b.Id), Map(w.Bless, (kv) => A(kv.Key, kv.Value)), Map(w.BlessCount, (kv) => A(kv.Key, kv.Value)), Map(w.Heroes, (h) => A(h.Hp, h.DmgMul, h.Speed, h.Leech, h.CritBonus))));
          }
          return new JObject { ["seed"] = (double)seed, ["steps"] = steps, ["probe"] = w.Rng.Next() };
        }, jb);
        si++;
      }
      for (int i = 0; i < AFFIX.Count; i++) {
        int ii = i;
        Case("affix[" + AFFIX[i] + "]", () => {
          var c = MkWorld(11 + ii, level: Lv(4, 2), heroes: Pts(1)); var w = c.W;
          Reseed(40 + ii);
          var e = AI.MakeEnemy(w, ENEMY_IDS[ii * 5 % ENEMY_IDS.Count], 50, 60);
          Modes.ApplyAffix(w, e, AFFIX[ii]); e.SpawnT = 0; e.Hp = e.MaxHp * 0.5;
          Modes.UpdateAffix(w, e, 0.5); Modes.OnDeath(w, e);
          return new JObject { ["id"] = AFFIX[ii], ["v"] = EnemyView(e), ["hz"] = Map(w.Hazards, (z) => HzView(z)) };
        }, M["affix"][i]);
      }
      var WEATHER = D.Sys.Weather.Keys; var ELS = D.Elements.Keys;
      int wi = 0;
      for (int i = 0; i < WEATHER.Count; i++) {
        var tides = new[] { null, ELS[i % ELS.Count], ELS[(i + 3) % ELS.Count] };
        for (int j = 0; j < 3; j++) {
          int ii = i, jj = j; string id = WEATHER[i], tide = tides[j];
          Case("setWeather[" + id + "," + (tide ?? "-") + "]", () => {
            var c = MkWorld(60 + ii * 3 + jj, heroes: Pts(2)); var w = c.W;
            w.Tide = jj == 0 && ii % 2 != 0 ? "fire" : null;
            Modes.SetWeather(w, id, tide);
            return SetwView(w, id, tide);
          }, M["setw"][wi++]);
        }
      }
      Case("setWeather[nope]", () => { var c = MkWorld(5); Modes.SetWeather(c.W, "nope", "water"); return SetwView(c.W, "nope", "water", true); }, M["setw"][wi++]);
      double[] FLOORS = { 1, 2, 3, 4, 5, 0, 6, 2.5 };
      int sw = 0;
      for (int i = 0; i < FLOORS.Length; i++) for (int k = 0; k < 3; k++) {
        int ii = i, kk = k; double floor = FLOORS[i];
        Case("startWeather[" + floor + "," + k + "]", () => {
          var m = MkNav(900 + ii, (int)Math.Max(1, Math.Min(5, U.Round(floor))), null, false);
          var c = MkWorld(70 + ii * 5 + kk, m.Nav, level: Lv(3 + ii, floor), heroes: new List<double[]> { new[] { m.Room.X, m.Room.Y }, new[] { m.Room.X + 20, m.Room.Y } }); var w = c.W;
          Modes.StartWeather(w, floor);
          var seq = new JArray { A(w.Weather, w.WeatherLeft, w.WeatherPool != null ? Tk(new List<string>(w.WeatherPool)) : null) };
          for (int s = 0; s < 400; s++) { Frame(c, 1, new FOpt { Weather = true }); if (s % 37 == 0) seq.Add(A(w.Weather, w.WeatherLeft, w.Wx.WindA, w.StaminaK)); }
          return new JObject { ["floor"] = floor, ["k"] = (double)kk, ["seq"] = seq, ["ev"] = Map(w.Events, (e) => EvView(e)), ["probe"] = w.Rng.Next() };
        }, M["startw"][sw++]);
      }
      string[] WC = { "rain", "storm", "stars", "heat", "clear", "storm", "stars" };
      for (int i = 0; i < WC.Length; i++) {
        int ii = i;
        Case("weatherCombat[" + WC[i] + "," + i + "]", () => {
          var m = MkNav(950 + ii, 3, null, ii % 2 == 1);
          var c = MkWorld(80 + ii, m.Nav, level: ii == 4 ? null : Lv(2 + ii * 3, 3), heroes: new List<double[]> { new[] { m.Room.X, m.Room.Y }, new[] { m.Room.X - 30, m.Room.Y + 10 } }); var w = c.W;
          if (ii >= 5) w.Heroes[1].Down = true;
          Reseed(90 + ii);
          for (int k = 0; k < 3; k++) w.Enemies.Add(AI.MakeEnemy(w, ENEMY_IDS[(ii * 3 + k) % ENEMY_IDS.Count], m.Room.X + 40 * k, m.Room.Y + 30, new EnemyOpts { NoSpawnAnim = true }));
          Modes.SetWeather(w, WC[ii]);
          for (int s = 0; s < 240; s++) { Frame(c, 0.25, new FOpt { Weather = true, MoveHero = true }); if (s == 120) w.Enemies[0].Dead = true; }
          var o = new JObject { ["wid"] = WC[ii], ["i"] = (double)ii, ["en"] = Map(w.Enemies, (e) => EnemyView(e)), ["he"] = Map(w.Heroes, (h) => HeroView(h)), ["t"] = w.WeatherT };
          Tail(o, c);
          return o;
        }, M["combat"][i]);
      }
      counts.Add("разлом/Бездна " + ri + " профилей × " + ((JArray)M["rift"][0]["r"]).Count + " зёрен, благословения " + si + ", аффиксы " + AFFIX.Count + ", погода " + wi + " + " + sw + " + " + WC.Length);

      // ---- враги и стражи в бою ----
      int ci = 0;
      foreach (var js in (JArray)X["sim"]) {
        int i = ci++;
        var types = js["types"].ToObject<List<string>>(); int party = (int)js["opt"]["party"]; string affix = (string)js["opt"]["affix"];
        Case("sim[" + i + ":" + types[0] + "]", () => {
          var m = MkNav(2000 + i * 31, 1 + (i % 5), null, i % 3 == 1);
          string lid = LEVELS[i % LEVELS.Count];
          var hs = party == 2 ? new List<double[]> { new[] { m.Room.X, m.Room.Y }, new[] { m.Room.X + 26, m.Room.Y - 12 } } : new List<double[]> { new[] { m.Room.X, m.Room.Y } };
          var c = MkWorld(5000 + i, m.Nav, level: Lv(1 + (i * 3) % 25, 1 + (i % 5), new List<string>(D.Levels[lid].Enemies)), heroes: hs); var w = c.W;
          Reseed(7000 + i);
          for (int k = 0; k < types.Count; k++) {
            string t = types[k];
            var pt = m.Nav.RandomSpawn(w.Rng, m.Room.X, m.Room.Y, 140, D.Enemies[t].R + 2, w.Player, 50) ?? new[] { m.Room.X + 40, m.Room.Y + 40 };
            var e = AI.MakeEnemy(w, t, pt[0], pt[1], new EnemyOpts { Elite = k == 2 });
            if (affix != null && k == 1) Modes.ApplyAffix(w, e, affix);
            w.Enemies.Add(e);
          }
          var snaps = new JArray();
          var E = w.Enemies;
          for (int f = 0; f < 600; f++) {
            if (f == 100 && E.Count > 2) E[2].Hp = E[2].MaxHp * 0.4;
            if (f == 150 && E.Count > 0) E[0].Status.Stun = 0.6;
            if (f == 250 && E.Count > 1) { E[1].Status.Slow = 2; E[1].Status.SlowPct = 0.5; }
            if (f == 330 && E.Count > 0) { var s = E[0].Status; s.Burn = 3; s.BurnDps = 2; s.BurnStacks = 1; }
            if (f == 420 && E.Count > 1) E[1].Status.Stun = 0.3;
            if (f == 330 && E.Count > 1) { var s = E[1].Status; s.Toxin = 2; s.ToxinDps = 1.5; s.ToxinStacks = 2; }
            if (f == 480 && E.Count > 1) E[1].Dead = true;   // погиб (в том числе на замахе): зона удара исчезает
            Frame(c, 1.0 / 60, new FOpt { MoveHero = true, Enemies = true, Hz = true });
            if (f % 60 == 59) snaps.Add(A(Map(w.Enemies, (e) => EnemyView(e)), Map(w.Heroes, (h) => HeroView(h)), (double)w.Hazards.Count, (double)w.Projectiles.Count, (double)w.Timers.Count, (double)Mul.Calls));
          }
          var o = new JObject { ["types"] = js["types"], ["opt"] = js["opt"], ["snaps"] = snaps };
          Tail(o, c);
          return o;
        }, js);
      }
      counts.Add("бой врагов " + ci + " × 600 кадров");

      // ---- боссы в бою ----
      int bs = 0;
      for (int i = 0; i < BOSS_IDS.Count; i++) foreach (int seed in new[] { 1, 2 }) {
        int ii = i, sd = seed; string id = BOSS_IDS[i];
        Case("bsim[" + id + "," + seed + "]", () => {
          var m = MkNav(3000 + ii * 17 + sd, 1 + (ii % 5), null, sd % 2 == 1);
          string lid = LEVELS[(ii * 3) % LEVELS.Count];
          var c = MkWorld(6000 + ii * 10 + sd, m.Nav, level: Lv(2 + ii, 1 + (ii % 5), new List<string>(D.Levels[lid].Enemies)), heroes: new List<double[]> { new[] { m.Room.X - 50, m.Room.Y + 30 } }); var w = c.W;
          Reseed(8000 + ii * 10 + sd);
          var b = Bosses.Make(w, id, m.Room.X + 40, m.Room.Y - 20, new Room { X = m.Room.X, Y = m.Room.Y, R = m.Room.R });
          w.Enemies.Add(b);
          var def = D.Bosses[id]; var snaps = new JArray();
          for (int f = 0; f < 720; f++) {
            if (f == 200 && def.Phases.Count > 1) b.Hp = b.MaxHp * (def.Phases[1].At - 0.01);
            if (f == 420) b.Hp = b.MaxHp * Math.Min(0.29, def.Phases.Count > 2 ? def.Phases[2].At - 0.01 : 0.29);
            if (f == 300) b.Status.Slow = 1.5;
            Frame(c, 1.0 / 60, new FOpt { MoveHero = true, Enemies = true, BossOnly = true, Hz = true });
            if (f % 60 == 59) snaps.Add(A(BossView(b), (double)w.Enemies.Count, (double)w.Hazards.Count, (double)w.Projectiles.Count, (double)w.Timers.Count, (double)Mul.Calls));
          }
          var o = new JObject { ["id"] = id, ["seed"] = (double)sd, ["snaps"] = snaps, ["en"] = Map(w.Enemies, (e) => e == b ? null : EnemyView(e)) };
          Tail(o, c);
          return o;
        }, X["bsim"][bs++]);
      }
      counts.Add("бой боссов " + bs + " × 720 кадров");

      // ---- каждый приём боссов ----
      int pa = 0;
      for (int i = 0; i < BOSS_IDS.Count; i++) {
        string id = BOSS_IDS[i]; var def = D.Bosses[id];
        for (int p = 0; p < def.Phases.Count; p++) {
          var c0 = MkWorld(1, heroes: Pts(1)); Reseed(1);
          var b0 = Bosses.Make(c0.W, id, 0, 0, null); b0.Phase = p;
          var pool = Bosses.Pool(b0);
          for (int k = 0; k < pool.Count; k++) {
            int ii = i, pp = p, kk = k; var x = pool[k];
            Case("pat[" + id + "," + p + "," + x.Name + "]", () => {
              var m = MkNav(4000 + ii * 7 + pp, 1 + (ii % 5), null, kk % 3 == 2);
              string lid = LEVELS[(ii + kk) % LEVELS.Count];
              var c = MkWorld(9000 + ii * 100 + pp * 10 + kk, m.Nav, level: Lv(3 + ii, 1 + (ii % 5), new List<string>(D.Levels[lid].Enemies)), heroes: new List<double[]> { new[] { m.Room.X - 60, m.Room.Y + 40 } }); var w = c.W;
              Reseed(9500 + ii * 100 + pp * 10 + kk);
              var b = Bosses.Make(w, id, m.Room.X + 30, m.Room.Y - 10, kk % 4 == 3 && x.Name != "decoys" ? null : new Room { X = m.Room.X, Y = m.Room.Y, R = m.Room.R });
              b.Phase = pp; b.Tgt = w.Player; b.SpawnT = 0;
              if (kk % 2 != 0) { b.Tele = 0.65; b.Lead = 0.8; b.ProjK = 1.5; }
              w.Enemies.Add(b);
              Arena.Attach(w, b);
              double d = Bosses.Generic(w, b, x.Name, x.Prm ?? new PatternParams());
              for (int f = 0; f < 300; f++) { if (f == 40 && kk % 5 == 4) b.Dead = true; Frame(c, 1.0 / 60, new FOpt { MoveHero = true, WindCue = b, Hz = true }); }
              var o = new JObject { ["id"] = id, ["p"] = (double)pp, ["k"] = (double)kk, ["name"] = x.Name, ["d"] = d, ["b"] = BossView(b), ["en"] = Map(w.Enemies, (e) => e == b ? null : EnemyView(e)) };
              Tail(o, c);
              return o;
            }, X["pat"][pa++]);
          }
        }
      }
      counts.Add("приёмы боссов " + pa + " × 300 кадров");

      // ---- питомцы ----
      int pe = 0; var PET_IDS = D.Sys.Pets.Keys; double[] PLV = { 1, 3, 5, 9 };
      for (int i = 0; i < PET_IDS.Count; i++) for (int j = 0; j < PLV.Length; j++) {
        int ii = i, jj = j; string id = PET_IDS[i]; double lvl = PLV[j];
        Case("pet[" + id + "," + lvl + "]", () => {
          var pr = ProfileService.Fresh(); pr.Pets[id] = new PetState { Lvl = lvl }; pr.ActivePet = id;
          var m = MkNav(5000 + ii * 5 + jj, 1 + ((ii + jj) % 5), null, jj == 2);
          string ab = D.Sys.Pets[id].Ability;
          string kind = ab == "bolt" || ab == "bite" || ab == "breath" || jj == 3 ? "hub" : "dungeon";
          var c = MkWorld(300 + ii * 10 + jj, m.Nav, kind, Lv(4, 2), profile: pr, heroes: new List<double[]> { new[] { m.Room.X, m.Room.Y } }); var w = c.W;
          Reseed(400 + ii * 10 + jj);
          var h = w.Player; h.Hp = jj == 1 ? 100 : 40; h.Face = 0.3 * jj;
          w.PetCollectR = 0;
          w.Pet = Pets.Make(w, id);
          var made = A(PetView(w.Pet), w.PetCollectR);
          for (int k = 0; k < 2; k++) w.Enemies.Add(AI.MakeEnemy(w, ENEMY_IDS[(ii + k * 9) % ENEMY_IDS.Count], m.Room.X + 60 + 30 * k, m.Room.Y + 20, new EnemyOpts { NoSpawnAnim = true }));
          var snaps = new JArray();
          for (int f = 0; f < 900; f++) {
            if (f == 30) h.Status.Curse = 5;
            if (f == 60) h.Status.Slow = 4;
            if (f == 90) h.Status.Burn = 3;
            if (f == 200) { h.Status.Poison = 4; h.Hp = 30; }
            if (f == 260) { h.Status = new StatusBag(); h.Status.ShockImm = 4; }
            if (f == 300) h.Status.Slow = 2;
            if (f == 450) { var r2 = m.Nav.Rooms[(m.Nav.Rooms.IndexOf(m.Room) + 1) % m.Nav.Rooms.Count]; h.X = r2.X; h.Y = r2.Y; }
            if (f == 600) w.Enemies[0].Dead = true;
            Frame(c, 1.0 / 60, new FOpt { MoveHero = true, Pets = true });
            if (f % 60 == 59) snaps.Add(A(PetView(w.Pet), HeroView(h), Map(w.Enemies, (e) => A(e.TauntT, e.Status.Wet))));
          }
          var o = new JObject { ["id"] = id, ["lvl"] = lvl, ["kind"] = kind, ["made"] = made, ["snaps"] = snaps };
          Tail(o, c);
          return o;
        }, X["pets"][pe++]);
      }
      counts.Add("питомцы " + pe + " × 900 кадров");

      // ---- стражи: расписание замаха ----
      int gi = 0;
      foreach (var jg in (JArray)X["guards"]) {
        var ts = jg["ts"].ToObject<double[]>();
        Case("warn[" + gi + "]", () => {
          var c = MkWorld(1, heroes: Pts(1)); var w = c.W;
          var e = new Enemy { Kind = "enemy" };
          Guards.Warn(w, e, ts);
          var log = new JArray { A(0.0, e.WindT, e.WindD) };
          for (int f = 0; f < 300; f++) { double t0 = e.WindT; Frame(c, 1.0 / 60, new FOpt()); if (e.WindT != t0) log.Add(A((double)f, e.WindT, e.WindD)); }
          return new JObject { ["ts"] = jg["ts"], ["log"] = log };
        }, jg);
        gi++;
      }
      counts.Add("замах стражей " + gi);
    } finally { U.RandomSource = oldRnd; }

    Console.WriteLine("creatures: " + string.Join("; ", counts));
    Console.WriteLine("Сравнений: " + checks + ", расхождений: " + bad + (near > 0 ? ", в пределах допуска 1e-9: " + near + " (наибольшее отн. отклонение " + maxDev.ToString("E2") + ")" : ""));
    if (bad > 0) { var parts = new List<string>(); foreach (var kv in failBy) parts.Add(kv.Key + " " + kv.Value); Console.WriteLine("Расхождения по разделам: " + string.Join(", ", parts)); }
    return bad > 0 ? 1 : 0;
  }

  static JArray LvView(LevelDef L) {
    return A(L.Id, S0(L.Name), L.Map, L.Floor, L.Lvl, Tk(L.Rooms), L.Waves, Tk(L.Enemies), S0(L.Elite), L.Boss != null ? L.Boss.Id : null, L.Boss != null ? S0(L.Boss.Room) : null);
  }
  static JObject SetwView(World w, string id, string tide, bool bare = false) {
    bool same = true; foreach (var h in w.Heroes) if (!ReferenceEquals(h.ElBonus, w.ElBonus)) same = false;
    var x = w.Wx;
    return new JObject {
      ["id"] = id, ["tide"] = Tk(tide), ["t0"] = bare ? null : Tk(w.Tide),
      ["r"] = A(w.Weather, Map(w.ElBonus, (kv) => A(kv.Key, kv.Value)), S0(w.Tide), w.StaminaK, A(x.Speed, x.EnemySpeed, x.Vision, x.Ult, x.EnemyDmg, x.Wind, x.WindA, x.WindX, x.WindY), same, w.WeatherT),
      ["probe"] = w.Rng.Next(),
    };
  }
}

}
