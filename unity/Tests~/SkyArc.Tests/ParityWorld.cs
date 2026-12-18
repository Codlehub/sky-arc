// Паритет части «C — мир» с JS: эталон parity_world.json пишет parity_world_gen.js, выполняя настоящие
// src/core/{util,data,nav,procgen,combat,profile,modes,env,world}.js в node. Здесь то же повторяется на C#:
//  1) прямые вызовы Combat (ElementMult, PlayerHit, PlayerTakes, ApplyElement, InShape), вид атаки для всех оружий, константы;
//  2) сцены по кадрам: тот же мир (карта, профиль, зерно), тот же ввод и те же операции; после кадра свёртка состояния
//     (герой, снаряды, зоны, лут, маунты, предметы, поверхности, враги-манекены, профиль, вызовы ГСЧ, события) сравнивается с эталоном.
// Числа сравниваются с допуском 1e-9 (sin/cos/atan2 у V8 и CRT могут расходиться в последнем бите), строки и счётчики — точно.
// Первое расхождение в сцене останавливает сцену (дальше состояние уже разное) и печатается с именем поля.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;

namespace SkyArc.Tests {

public static class ParityWorld {
  const long NOW = 1700000000000;
  const double DT = 1.0 / 60;
  const double TOL = 1e-9;
  static GameData D;
  static int bad, shown, framesRun, scenesOk, digests;
  static long compares;
  static double maxDev;
  const int SHOW = 40;

  static string FindFile(string name) {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, name))) d = d.Parent;
    if (d == null) throw new Exception("Не найден " + name + " (создайте: node parity_world_gen.js)");
    return Path.Combine(d.FullName, name);
  }
  static JObject Strict(string s) { using (var r = new JsonTextReader(new StringReader(s)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double }) return JObject.Load(r); }
  static void Fail(string where, string what) {
    bad++;
    if (shown++ < SHOW) Console.WriteLine("FAIL " + where + " — " + what);
  }
  static double N(JToken t) { return t == null || t.Type == JTokenType.Null ? double.NaN : (double)t; }
  static string S(JToken t) { return t == null || t.Type == JTokenType.Null ? null : (string)t; }
  static bool B(JToken t) { return t != null && t.Type == JTokenType.Boolean && (bool)t; }
  static bool Close(double a, double b) {
    if (double.IsNaN(a) || double.IsNaN(b)) return double.IsNaN(a) && double.IsNaN(b);
    if (a == b) return true;
    double dev = Math.Abs(a - b), sc = Math.Max(1, Math.Max(Math.Abs(a), Math.Abs(b)));
    if (dev / sc > maxDev && dev / sc <= TOL) maxDev = dev / sc;
    return dev <= TOL * sc;
  }

  // Math.random с подсчётом вызовов (для прямых вызовов — заданная последовательность).
  sealed class SeqCount : IRandomSource {
    readonly double[] v; public int I;
    public SeqCount(params double[] v) { this.v = v; }
    public double Next() { return v[I++]; }
  }
  sealed class ConstCount : IRandomSource {
    readonly double v; public int N;
    public ConstCount(double v) { this.v = v; }
    public double Next() { N++; return v; }
  }

  public static int Run() {
    D = TestUtil.LoadData();
    ProfileService.Init(D); Combat.Init(D);
    var oldNow = U.NowMs; var oldRnd = U.RandomSource; var oldLocal = U.LocalTime;
    U.NowMs = () => NOW;
    U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
    try {
      var exp = Strict(File.ReadAllText(FindFile("parity_world.json")));
      CombatChecks((JObject)exp["combat"]);
      PureChecks((JObject)exp["pure"]);
      var scenes = (JArray)exp["scenes"];
      foreach (JObject sc in scenes) RunScene(sc);
      Console.WriteLine("world: сравнений " + compares + " (свёрток кадров " + digests + "), расхождений " + bad + "; сцен " + scenes.Count + " (без расхождений " + scenesOk + "), кадров " + framesRun
        + "; наибольшее отклонение чисел в пределах допуска " + maxDev.ToString("G3", CultureInfo.InvariantCulture));
    } finally {
      U.NowMs = oldNow; U.RandomSource = oldRnd; U.LocalTime = oldLocal;
    }
    return bad == 0 ? 0 : 1;
  }

  // ======================================================================
  // 1. Combat
  // ======================================================================
  static void Eq(string where, double a, double b) { compares++; if (!Close(a, b)) Fail(where, "C# " + Fmt(a) + " / JS " + Fmt(b)); }
  static void EqS(string where, string a, string b) { compares++; if ((a ?? "") != (b ?? "")) Fail(where, "C# «" + a + "» / JS «" + b + "»"); }
  static string Fmt(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

  static readonly string[] STATUS = { "burn", "burnStacks", "burnDps", "wet", "slow", "slowPct", "toxin", "toxinStacks", "toxinDps", "curse", "curseStacks", "mark", "corrupt", "ccImmune", "stun", "exposed", "sunder", "sunderStacks" };
  static double StatusGet(StatusBag s, string k) {
    switch (k) {
      case "burn": return s.Burn; case "burnStacks": return s.BurnStacks; case "burnDps": return s.BurnDps; case "wet": return s.Wet; case "slow": return s.Slow;
      case "slowPct": return s.SlowPct; case "toxin": return s.Toxin; case "toxinStacks": return s.ToxinStacks; case "toxinDps": return s.ToxinDps; case "curse": return s.Curse;
      case "curseStacks": return s.CurseStacks; case "mark": return s.Mark; case "corrupt": return s.Corrupt; case "ccImmune": return s.CcImmune; case "stun": return s.Stun;
      case "exposed": return s.Exposed; case "sunder": return s.Sunder; case "sunderStacks": return s.SunderStacks; case "poison": return s.Poison; case "shock": return s.Shock; case "shockImm": return s.ShockImm;
    }
    throw new Exception("статус " + k);
  }
  static void StatusSet(StatusBag s, string k, double v) {
    switch (k) {
      case "burn": s.Burn = v; return; case "burnStacks": s.BurnStacks = v; return; case "burnDps": s.BurnDps = v; return; case "wet": s.Wet = v; return; case "slow": s.Slow = v; return;
      case "slowPct": s.SlowPct = v; return; case "toxin": s.Toxin = v; return; case "toxinStacks": s.ToxinStacks = v; return; case "toxinDps": s.ToxinDps = v; return; case "curse": s.Curse = v; return;
      case "curseStacks": s.CurseStacks = v; return; case "mark": s.Mark = v; return; case "corrupt": s.Corrupt = v; return; case "ccImmune": s.CcImmune = v; return; case "stun": s.Stun = v; return;
      case "exposed": s.Exposed = v; return; case "sunder": s.Sunder = v; return; case "sunderStacks": s.SunderStacks = v; return; case "poison": s.Poison = v; return; case "shock": s.Shock = v; return; case "shockImm": s.ShockImm = v; return;
    }
    throw new Exception("статус " + k);
  }
  static OMap<double> NumMap(JToken t) {
    if (t == null || t.Type != JTokenType.Object) return null;
    var m = new OMap<double>();
    foreach (var kv in (JObject)t) m[kv.Key] = N(kv.Value);
    return m;
  }

  static void CombatChecks(JObject c) {
    foreach (JArray r in (JArray)c["elementMult"]) Eq("elementMult " + S(r[0]) + "|" + S(r[1]), Combat.ElementMult(S(r[0]), S(r[1])), N(r[2]));
    int i = 0;
    foreach (JObject h in (JArray)c["hits"]) {
      var pj = (JObject)h["player"]; var tj = (JObject)h["target"]; var wj = (JObject)pj["weapon"];
      var hero = new Hero {
        Weapon = new WeaponStats { El = S(wj["el"]), Atk = N(wj["atk"]), CritBonus = N(wj["critBonus"]) }, DmgMul = N(pj["dmgMul"]), X = N(pj["x"]), Y = N(pj["y"]),
        ElBonus = NumMap(pj["elBonus"]), BuffTime = N(pj["buffTime"]), BuffMult = N(pj["buffMult"]), DecoyBuff = N(pj["decoyBuff"]), CritBonus = N(pj["critBonus"]), Tal = NumMap(pj["tal"]),
      };
      var en = new Enemy { El = S(tj["el"]), X = N(tj["x"]), Y = N(tj["y"]), Face = N(tj["face"]), VulnTime = N(tj["vulnTime"]), ShieldTime = N(tj["shieldTime"]), Front = N(tj["front"]) };
      foreach (var kv in (JObject)tj["status"]) StatusSet(en.Status, kv.Key, N(kv.Value));
      HitOpts opts = null;
      if (h["opts"] != null && h["opts"].Type == JTokenType.Object) { var o = (JObject)h["opts"]; opts = new HitOpts { El = S(o["el"]), NoBuff = B(o["noBuff"]), IgnoreFront = B(o["ignoreFront"]) }; }
      var seq = new SeqCount(N(h["r1"]), N(h["r2"]));
      U.RandomSource = seq;
      var res = Combat.PlayerHit(hero, en, N(h["baseMult"]), opts);
      var e = (JArray)h["res"]; string w = "playerHit #" + i;
      Eq(w + ".dmg", res.Dmg, N(e[0])); Eq(w + ".crit", res.Crit ? 1 : 0, B(e[1]) ? 1 : 0); Eq(w + ".weak", res.Weak ? 1 : 0, B(e[2]) ? 1 : 0); Eq(w + ".resist", res.Resist ? 1 : 0, B(e[3]) ? 1 : 0);
      EqS(w + ".el", res.El, S(e[4])); Eq(w + ".random", seq.I, N(e[5])); Eq(w + ".decoyBuff", hero.DecoyBuff, N(h["decoyAfter"]));
      i++;
    }
    foreach (JArray r in (JArray)c["takes"]) Eq("playerTakes " + r.ToString(Formatting.None), Combat.PlayerTakes(new Hero { DefV = N(r[1]) }, N(r[0])), N(r[2]));
    i = 0;
    foreach (JObject a in (JArray)c["apply"]) {
      var en = new Enemy();
      foreach (var kv in (JObject)a["pre"]) StatusSet(en.Status, kv.Key, N(kv.Value));
      var rs = new ConstCount(N(a["r"])); U.RandomSource = rs;
      Combat.ApplyElement(en, S(a["el"]), 37, B(a["boss"]));
      string w = "applyElement #" + i + " " + S(a["el"]) + (B(a["boss"]) ? " босс" : "");
      Eq(w + " random", rs.N, N(a["n"]));
      var st = (JObject)a["status"];
      foreach (var k in STATUS) Eq(w + "." + k, StatusGet(en.Status, k), st[k] != null ? N(st[k]) : 0);
      foreach (var kv in st) if (Array.IndexOf(STATUS, kv.Key) < 0) Fail(w, "статус " + kv.Key + " не сравнивается");
      i++;
    }
    i = 0;
    foreach (JArray r in (JArray)c["inShape"]) {
      var s = (JObject)r[0];
      string k = S(s["kind"]);
      var sh = new Shape { Kind = k == "circle" ? ShapeKind.Circle : k == "ring" ? ShapeKind.Ring : k == "cone" ? ShapeKind.Cone : k == "arc" ? ShapeKind.Arc : ShapeKind.Line,
        X = N(s["x"]), Y = N(s["y"]), R = N(s["r"]), R1 = N(s["r1"]), R2 = N(s["r2"]), GapA = N(s["gapA"]), GapW = N(s["gapW"]), A = N(s["a"]), W = N(s["w"]), Len = N(s["len"]) };
      Eq("inShape #" + i + " " + k, Combat.InShape(sh, N(r[1]), N(r[2]), N(r[3])) ? 1 : 0, B(r[4]) ? 1 : 0);
      i++;
    }
  }

  static void PureChecks(JObject c) {
    var k = (JArray)c["consts"];
    double[] mine = { World.PLAYER_R, World.ULT_MAX, World.STAMINA_MAX, World.REVIVE_TIME, Env.S_GRASS, Env.S_FIRE, Env.S_ASH, Env.S_PUDDLE, Env.S_SHOCK };
    for (int i = 0; i < mine.Length; i++) Eq("константа #" + i, mine[i], N(k[i]));
    var p = ProfileService.Fresh();
    var w0 = (World)RuntimeHelpers.GetUninitializedObject(typeof(World));
    foreach (JArray r in (JArray)c["attackKind"]) {
      string id = S(r[0]), arch = S(r[1]);
      var st = ProfileService.WeaponStatsOf(p, new ItemInst { Uid = "x", Id = id, Plus = 0, Arch = arch, Extras = new List<ExtraRoll>() });
      var h = new Hero { Weapon = st };
      var want = (JArray)r[2]; int j = 0;
      foreach (bool last in new[] { false, true }) foreach (bool charged in new[] { false, true }) EqS("attackKind " + id + "/" + (arch ?? "-") + " last=" + last + " charged=" + charged, w0.AttackKind(h, last, charged), S(want[j++]));
    }
  }

  // ======================================================================
  // 2. Сцены
  // ======================================================================
  sealed class Scene {
    public World W;
    public Dungeon Fake;
    public uint RngSeed;
    public Mulberry Mul;
    public double[] Home;
  }
  static readonly FieldInfo RngS = typeof(Rng).GetField("s", BindingFlags.NonPublic | BindingFlags.Instance);
  static uint KInv;
  // Сколько раз вызвали w.rng: состояние mulberry растёт на 0x6D2B79F5 за вызов.
  static long RngCalls(Scene S) {
    if (KInv == 0) { uint x = 0x6D2B79F5u; uint inv = x; for (int i = 0; i < 5; i++) inv = unchecked(inv * (2u - x * inv)); KInv = inv; }
    uint s = (uint)RngS.GetValue(S.W.Rng);
    return unchecked((s - S.RngSeed) * KInv);
  }

  static NavGrid NavOf(JObject spec) {
    string t = S(spec["type"]);
    if (t == "classic") return new NavGrid(D.Nav[S(spec["id"])]);
    if (t == "lobby") return new NavGrid(ProcGen.Lobby(new ProcLobbyOpts { Season = S(spec["season"]), Town = spec["town"] == null || spec["town"].Type == JTokenType.Null || (bool)spec["town"] }));
    var sp = new List<string>(); foreach (var x in (JArray)spec["specials"]) sp.Add((string)x);
    return new NavGrid(ProcGen.Dungeon(new ProcDungeonOpts { Seed = (long)N(spec["seed"]), Combat = (int)N(spec["combat"]), Specials = sp, Floor = (int)N(spec["floor"]), Level = S(spec["level"]) }));
  }

  static void RunScene(JObject sc) {
    string name = S(sc["name"]);
    int bad0 = bad;
    var S_ = new Scene();
    try {
      S_.Mul = new Mulberry((long)N(sc["rseed"]));
      var p = ProfileData.FromJObject(Strict(S(sc["profile"])));
      U.ResetUid((long)N(sc["uid"]));
      U.RandomSource = S_.Mul;
      var nav = NavOf((JObject)sc["nav"]);
      double[] spawn = null;
      if (sc["spawn"] != null && sc["spawn"].Type == JTokenType.Array) spawn = new[] { N(sc["spawn"][0]), N(sc["spawn"][1]) };
      string lv = S(sc["level"]);
      long wseed = (long)N(sc["wseed"]);
      var w = new World(new WorldOpts { Data = D, Profile = p, Nav = nav, Kind = S(sc["kind"]), Level = lv != null ? D.Levels[lv] : null, Seed = wseed, Spawn = spawn });
      S_.W = w; S_.RngSeed = unchecked((uint)wseed);
      S_.Fake = (Dungeon)RuntimeHelpers.GetUninitializedObject(typeof(Dungeon));
      bool bench = B(sc["bench"]), env = B(sc["env"]);
      var expD = new List<JToken>(((JArray)sc["init"]));
      if (!Check(name + " (начало)", S_, expD)) return;
      var inp = new GameInput();
      int fi = 0;
      foreach (JObject fr in (JArray)sc["frames"]) {
        double dt = fr["dt"] != null ? N(fr["dt"]) : DT;
        if (fr["i"] != null) inp = Input((JObject)fr["i"]);
        if (fr["o"] != null) {
          var ops = (JArray)fr["o"]; var res = (JArray)fr["r"];
          for (int k = 0; k < ops.Count; k++) {
            var r = Op(S_, (JObject)ops[k]);
            var want = res[k];
            if (want.Type == JTokenType.Null) { if (r != null) { Fail(name + " кадр " + fi + " операция " + S(ops[k]["op"]), "C# вернул результат, JS — нет"); return; } }
            else if (!CompareDigest(name + " кадр " + fi + " результат " + S(ops[k]["op"]), r, new List<JToken>((JArray)want))) return;
          }
        }
        var ii = inp.Clone();
        if (bench) BenchStep(w, dt, ii); else w.Update(dt, ii);
        if (env) { w.Dungeon = S_.Fake; Env.Update(w, dt); w.Dungeon = null; }
        framesRun++;
        if (fr["s"] != null) { fi++; continue; }
        if (fr["d"] != null) expD = new List<JToken>((JArray)fr["d"]);
        else if (fr["c"] != null) { var c = (JArray)fr["c"]; for (int k = 0; k < c.Count; k += 2) expD[(int)N(c[k])] = c[k + 1]; }
        if (!Check(name + " кадр " + fi, S_, expD)) return;
        fi++;
      }
      if (bad == bad0) scenesOk++;
    } catch (Exception e) {
      Fail(name, "исключение: " + TestUtil.FirstLines(e, 6));
    }
  }

  static GameInput Input(JObject o) {
    var g = new GameInput();
    foreach (var kv in o) {
      var v = kv.Value;
      switch (kv.Key) {
        case "moveX": g.MoveX = N(v); break;
        case "moveY": g.MoveY = N(v); break;
        case "attack": g.Attack = B(v); break;
        case "attackPress": g.AttackPress = B(v); break;
        case "dodge": g.Dodge = B(v); break;
        case "skill": g.Skill = B(v); break;
        case "ult": g.Ult = B(v); break;
        case "potion": g.Potion = B(v); break;
        case "interact": g.Interact = B(v); break;
        case "swap": g.Swap = B(v); break;
        case "aimX": g.AimX = N(v); break;
        case "aimY": g.AimY = N(v); break;
        case "clickX": g.ClickX = N(v); break;
        case "clickY": g.ClickY = N(v); break;
        case "aimDir": g.AimDir = new[] { N(v[0]), N(v[1]) }; break;
        default: throw new Exception("ввод " + kv.Key);
      }
    }
    return g;
  }

  // Шаг стенда — тот же цикл, что benchStep в parity_world_gen.js (World.Update без ИИ, погоды, питомца, союзников, поля потока и данжа).
  static readonly GameInput NoInput = new GameInput();
  static void BenchStep(World w, double dt, GameInput inp) {
    if (w.HitStop > 0) { w.HitStop -= dt; dt *= 0.12; }
    w.Time += dt; w.RunStats.Time += dt;
    var tl = w.Timers;
    for (int i = 0; i < tl.Count; i++) { var t = tl[i]; t.T -= dt; if (t.T <= 0 && !t.Done) { t.Done = true; t.Fn(); } }
    w.Timers = w.Timers.FindAll((t) => !t.Done);
    inp = w.RouteUse(inp);
    w.UpdateHero(w.Player, dt, w.Player.Down ? NoInput : inp);
    // союзники (наёмники) стоят на месте: ввод без движения — бьют автоатакой, падают, их поднимают
    foreach (var h in w.Heroes) if (h.IsCompanion) w.UpdateHero(h, dt, new GameInput());
    foreach (var h in w.Heroes) { if (!double.IsNaN(h.Lx) && dt > 0) { h.Vx = (h.X - h.Lx) / dt; h.Vy = (h.Y - h.Ly) / dt; } h.Lx = h.X; h.Ly = h.Y; }
    w.UpdateInteract(inp, dt);
    if (w.Mounts.Count != 0) w.UpdateMounts(dt);
    w.UpdateTurrets(dt);
    foreach (var e in w.Enemies) if (e.TauntT > 0) e.TauntT -= dt;
    var keep = new List<Enemy>();
    foreach (var e in w.Enemies) if (!(e.Dead && (e.DeathT -= dt) <= 0)) keep.Add(e);
    w.Enemies = keep;
    foreach (var d in w.Decoys) d.T -= dt;
    w.Decoys = w.Decoys.FindAll((d) => d.T > 0);
    w.UpdateProjectiles(dt);
    w.UpdateHazards(dt);
    w.UpdateBreakables(dt);
    if (w.Bombs.Count != 0) w.UpdateBombs(dt);
    w.UpdateLoot(dt);
    foreach (var c in w.Chests) if (c.Opened) c.OpenT += dt;
  }

  // ---------- операции (то же, что applyOp в parity_world_gen.js) ----------
  static WeaponRoll Roll(JToken t) {
    if (t == null || t.Type != JTokenType.Object) return null;
    var r = new WeaponRoll { Arch = S(t["arch"]) };
    foreach (JObject x in (JArray)t["extras"]) r.Extras.Add(new ExtraRoll { K = S(x["k"]), V = N(x["v"]) });
    return r;
  }
  static void SetHero(Hero h, string k, JToken v) {
    switch (k) {
      case "hp": h.Hp = N(v); return;
      case "stamina": h.Stamina = N(v); return;
      case "skillId": h.SkillId = S(v); return;
      case "skillCd": h.SkillCd = N(v); return;
      case "ultId": h.UltId = S(v); return;
      case "ult": h.Ult = N(v); return;
      case "ultCd": h.UltCd = N(v); return;
      case "potionCd": h.PotionCd = N(v); return;
      case "iframe": h.Iframe = N(v); return;
      case "face": h.Face = N(v); return;
      case "carry": h.Carry = B(v); return;
      case "down": h.Down = B(v); return;
      case "shieldHp": h.ShieldHp = N(v); return;
      case "shieldT": h.ShieldT = N(v); return;
      case "guardTime": h.GuardTime = N(v); return;
      case "guardMult": h.GuardMult = N(v); return;
    }
    throw new Exception("поле героя " + k);
  }
  static void SetWorld(World w, string k, JToken v) {
    switch (k) {
      case "noPotions": w.NoPotions = B(v); return;
      case "hpCap": w.HpCap = N(v); return;
      case "weather": w.Weather = S(v); return;
      case "inDark": w.InDark = B(v); return;
    }
    throw new Exception("поле мира " + k);
  }
  static void SetWx(World w, string k, double v) {
    switch (k) {
      case "wind": w.Wx.Wind = v; return;
      case "windA": w.Wx.WindA = v; return;
      case "speed": w.Wx.Speed = v; return;
      case "enemyDmg": w.Wx.EnemyDmg = v; return;
      case "ult": w.Wx.Ult = v; return;
      case "windX": w.Wx.WindX = v; return;
      case "windY": w.Wx.WindY = v; return;
      case "vision": w.Wx.Vision = v; return;
    }
    throw new Exception("погода " + k);
  }
  static List<object> Op(Scene S_, JObject o) {
    var w = S_.W; var p = w.Player; var pr = w.Profile;
    string op = S(o["op"]);
    switch (op) {
      case "p": SetHero(p, S(o["k"]), o["v"]); return null;
      case "pst": StatusSet(p.Status, S(o["k"]), N(o["v"])); return null;
      case "w": SetWorld(w, S(o["k"]), o["v"]); return null;
      case "wx": SetWx(w, S(o["k"]), N(o["v"])); return null;
      case "set": {
        string k = S(o["k"]);
        if (pr.Settings.Extra == null) pr.Settings.Extra = new JObject();
        pr.Settings.Extra[k] = o["v"].DeepClone();
        return null;
      }
      case "wel": p.Weapon.El = S(o["v"]); return null;
      case "elb": w.ElBonus[S(o["k"])] = N(o["v"]); return null;
      case "tp": p.X = N(o["x"]); p.Y = N(o["y"]); return null;
      case "weapon": {
        var inst = ProfileService.AddWeaponDrop(pr, S(o["id"]), Roll(o["roll"]), false, true);
        ProfileService.SetWeapon(pr, o["set"] != null ? (int)N(o["set"]) : 0, inst.Uid);
        w.RefreshPlayerStats();
        return null;
      }
      case "item": ProfileService.AddItem(pr, S(o["id"]), N(o["n"])); return null;
      case "refresh": w.RefreshPlayerStats(); return null;
      case "bless": w.Bless[S(o["k"])] = N(o["v"]); w.ApplyBless(); return null;
      case "mount": {
        MountOpts mo = null;
        if (o["o"] != null && o["o"].Type == JTokenType.Object) mo = new MountOpts { Own = B(o["o"]["own"]), Wild = B(o["o"]["wild"]), OwnerPid = S(o["o"]["ownerPid"]) };
        var m = w.SpawnMount(S(o["id"]), N(o["x"]), N(o["y"]), mo);
        return new List<object> { m != null ? 1.0 : 0.0 };
      }
      case "mountUp": w.MountUp(p, w.Mounts[(int)N(o["i"])]); return null;
      case "dismount": w.Dismount(p, B(o["broken"])); return null;
      case "loot": w.DropLoot(N(o["x"]), N(o["y"]), S(o["kind"]), S(o["id"]), o["n"] != null ? N(o["n"]) : 0); return null;
      case "wdrop": w.DropWeapon(N(o["x"]), N(o["y"]), S(o["id"])); return null;
      case "chest": {
        var c = new Chest { X = N(o["x"]), Y = N(o["y"]), Opened = false, OpenT = 0 };
        foreach (JObject it in (JArray)o["c"]) c.Contents.Add(new ChestItem { Kind = S(it["kind"]), Id = S(it["id"]), N = it["n"] != null ? N(it["n"]) : 0 });
        w.Chests.Add(c);
        return null;
      }
      case "npc": w.Npcs.Add(new Npc { Id = S(o["id"]), Name = S(o["id"]), X = N(o["x"]), Y = N(o["y"]), Reach = o["reach"] != null ? N(o["reach"]) : 0, Crystal = B(o["crystal"]), Altar = B(o["altar"]) }); return null;
      case "prop": w.Props.Add(new Prop { X = N(o["x"]), Y = N(o["y"]), HoldT = 0, Hold = o["hold"] != null ? N(o["hold"]) : 0, Auto = o["auto"] != null ? N(o["auto"]) : 0 }); return null;
      case "after": { string text = S(o["text"]); w.After(N(o["t"]), () => w.Emit("msg", new GameEvent { Text = text }), S(o["tag"])); return null; }
      case "cancel": w.CancelTimers(S(o["tag"])); return null;
      case "enemy": Dummy(w, o); return null;
      case "damage": return new List<object> { w.DamageHero(p, N(o["raw"]), Src(o["src"])) ? 1.0 : 0.0 };
      case "hitE": {
        HitOpts ho = null;
        if (o["o"] != null && o["o"].Type == JTokenType.Object) {
          var j = (JObject)o["o"]; ho = new HitOpts();
          foreach (var kv in j) {
            switch (kv.Key) {
              case "big": ho.Big = B(kv.Value); break; case "kb": ho.Kb = N(kv.Value); break; case "stun": ho.Stun = N(kv.Value); break; case "curse": ho.Curse = N(kv.Value); break;
              case "toxin": ho.Toxin = N(kv.Value); break; case "mark": ho.Mark = N(kv.Value); break; case "slow": ho.Slow = N(kv.Value); break; case "el": ho.El = S(kv.Value); break;
              case "wh": ho.Wh = B(kv.Value); break; case "third": ho.Third = B(kv.Value); break;
              default: throw new Exception("опция удара " + kv.Key);
            }
          }
        }
        w.HitEnemy(w.Enemies[(int)N(o["i"])], N(o["mult"]), ho, p);
        return null;
      }
      case "killE": w.KillEnemy(w.Enemies[(int)N(o["i"])]); return null;
      case "trueE": w.TrueDamage(w.Enemies[(int)N(o["i"])], N(o["v"])); return null;
      case "breakables": w.InitBreakables(); return null;
      case "surfaces": Env.InitSurfaces(w); return null;
      case "traps": Env.InitTraps(w); return null;
      case "ignite": Env.Ignite(w, (int)N(o["i"]), B(o["f"])); return null;
      case "soak": Env.Soak(w, (int)N(o["i"]), o["c"] != null ? N(o["c"]) : (double?)null); return null;
      case "electrify": Env.Electrify(w, (int)N(o["i"])); return null;
      case "onEl": Env.OnElement(w, N(o["x"]), N(o["y"]), S(o["el"])); return null;
      case "burnWood": Env.BurnWood(w, w.Breakables[(int)N(o["b"])]); return null;
      case "hitBk": w.HitBreakable(w.Breakables[(int)N(o["b"])], o["k"] != null ? N(o["k"]) : 0, S(o["el"])); return null;
      case "breakIn": w.BreakIn(N(o["x"]), N(o["y"]), N(o["r"])); return null;
      case "room": {
        var a = o["active"]; var c = o["current"];
        S_.Fake.Active = a != null && a.Type == JTokenType.Object ? new Room { Id = S(a["id"]), Rect = Arr(a["rect"]) } : null;
        S_.Fake.Current = c != null && c.Type == JTokenType.Array ? new DungeonMapRoom { Rect = Arr(c) } : null;
        return null;
      }
      case "merc": {
        bool ok = w.AddMerc(S(o["id"]), N(o["lvl"]), o["hp"] != null ? N(o["hp"]) : 0);
        var h = w.Heroes[w.Heroes.Count - 1];
        var d = new List<object> { ok ? 1.0 : 0.0, (double)w.Heroes.Count };
        if (ok) { HeroDigest(d, null, w, h); w.Heroes.RemoveAt(w.Heroes.Count - 1); }
        return d;
      }
      case "endFight": w.EndFight(); return null;
      case "portal": w.Portals.Add(new Portal { X = N(o["x"]), Y = N(o["y"]), Label = "p" }); return null;
      case "take": { string id = S(o["id"]); ProfileService.Take(pr, id, ProfileService.Count(pr, id)); return null; }
      case "heal": p.Down = false; p.Dead = false; p.Hp = p.MaxHp; p.Iframe = 0; p.Status = new StatusBag(); p.Dash = null; return null;
      case "home": p.X = S_.Home[0]; p.Y = S_.Home[1]; p.Face = 0; p.Dash = null; return null;
      case "sethome": S_.Home = new[] { p.X, p.Y }; return null;
      case "mercAdd": return new List<object> { w.AddMerc(S(o["id"]), N(o["lvl"]), o["hp"] != null ? N(o["hp"]) : 0) ? 1.0 : 0.0 };
      case "damageH": return new List<object> { w.DamageHero(w.Heroes[(int)N(o["i"])], N(o["raw"]), Src(o["src"])) ? 1.0 : 0.0 };
      case "damageP": return new List<object> { w.DamagePlayer(N(o["raw"]), Src(o["src"])) ? 1.0 : 0.0 };
      case "onKill": w.OnEnemyKilled = (e) => w.Emit("msg", new GameEvent { Text = "kill " + e.Type }); return null;
      case "eproj":
        w.Projectiles.Add(new Projectile { Owner = "enemy", X = N(o["x"]), Y = N(o["y"]), Vx = N(o["vx"]), Vy = N(o["vy"]), R = o["r"] != null ? N(o["r"]) : 6, Life = o["life"] != null ? N(o["life"]) : 2.6, Dmg = N(o["dmg"]),
          Color = S(o["color"]) ?? "#ff5c5c", ProjKind = S(o["kind"]) ?? "orb", Ghost = B(o["ghost"]), Accel = o["accel"] != null ? N(o["accel"]) : 0, Spin = o["spin"] != null ? N(o["spin"]) : 0,
          Slow = o["slow"] != null ? N(o["slow"]) : 0, Homing = o["homing"] != null ? N(o["homing"]) : 0, HomeT = o["homeT"] != null ? N(o["homeT"]) : 0, El = S(o["el"]) });
        return null;
      case "zone": {
        var sh = (JObject)o["shape"]; string k = S(sh["kind"]);
        var shape = k == "circle" ? Shape.Circle(N(sh["x"]), N(sh["y"]), N(sh["r"])) : k == "line" ? Shape.Line(N(sh["x"]), N(sh["y"]), N(sh["a"]), N(sh["len"]), N(sh["w"])) : Shape.Cone(N(sh["x"]), N(sh["y"]), N(sh["r"]), N(sh["a"]), N(sh["w"]));
        var z = new Hazard { Owner = "enemy", Color = S(o["color"]) ?? "red", Shape = shape, T = N(o["t"]), Active = N(o["active"]), Dmg = N(o["dmg"]), El = S(o["el"]) };
        if (B(o["persist"])) { z.Persist = true; z.Tick = N(o["tick"]); z.TickT = 0; }
        if (o["slow"] != null) z.Slow = N(o["slow"]);
        if (o["fx"] != null) { var fx = (JObject)o["fx"]; z.Fx = new GameEvent { Kind = S(fx["kind"]), R = fx["r"] != null ? N(fx["r"]) : 0, Color = S(fx["color"]) }; }
        w.AddHazard(z);
        return null;
      }
      case "barrier": {
        var r = o["rect"];
        if (r == null || r.Type == JTokenType.Null) w.Nav.ExtraBlockR = null;
        else { var a = Arr(r); w.Nav.ExtraBlockR = (x, y, rr) => x >= a[0] && x <= a[2] && y >= a[1] && y <= a[3]; }
        return null;
      }
      case "probe": {
        var r = new List<object>();
        double x = N(o["x"]), y = N(o["y"]), rr = N(o["r"]);
        r.Add(w.InCombat() ? 1.0 : 0.0); r.Add(w.EnemyInReach(p) ? 1.0 : 0.0); r.Add(w.AttackReach(p)); r.Add(w.AimAngle(p)); r.Add(w.ManualAim() ? 1.0 : 0.0); r.Add((double)w.PartySize()); r.Add((double)w.AliveHeroes().Count);
        var t = w.TargetFor(new Enemy { X = x, Y = y }); r.Add(t == p ? "p" : "o");
        var b = w.BkAt(x, y, rr); r.Add(b != null ? (double)w.Breakables.IndexOf(b) : -1.0);
        r.Add((double)w.EnemiesIn(x, y, rr).Count); r.Add(w.ShieldedBy(w.Enemies.Count > 0 ? w.Enemies[0] : new Enemy()) != null ? 1.0 : 0.0);
        r.Add((double)Env.GroundAt(w.Nav, x, y)); r.Add(w.Surf != null ? (double)Env.TileOf(w, x, y) : -2.0);
        return r;
      }
    }
    throw new Exception("неизвестная операция " + op);
  }
  static IDamageSrc Src(JToken t) {
    if (t == null || t.Type != JTokenType.Object) return null;
    return new DamageSrc { El = S(t["el"]), Persist = B(t["persist"]), Slow = t["slow"] != null ? N(t["slow"]) : 0 };
  }
  static double[] Arr(JToken t) { var a = (JArray)t; var r = new double[a.Count]; for (int i = 0; i < a.Count; i++) r[i] = N(a[i]); return r; }

  // Враг-манекен: те же поля, что dummy() в генераторе (и ai.makeEnemy), без ИИ.
  static void Dummy(World w, JObject o) {
    string type = S(o["type"]);
    var def = D.Enemies[type];
    double hp = N(o["hp"]);
    var e = new Enemy {
      Kind = "enemy", Type = type, Def = def, Name = def.Name, Sprite = def.Sprite, Tint = def.Tint, X = N(o["x"]), Y = N(o["y"]), R = def.R, H = def.H, Elite = B(o["elite"]), ReachOnly = true,
      Hp = hp, MaxHp = hp, DmgMul = 1, El = o["el"] != null ? S(o["el"]) : def.El, Speed = def.Speed, Face = o["face"] != null ? N(o["face"]) : Math.PI / 2, Dir = "down", WalkT = 0, State = "idle", StateT = 0,
      AtkCd = 1, ContactCd = 0, VulnTime = 0, ShieldTime = 0, Invuln = 0, Front = o["front"] != null ? N(o["front"]) : 0, HurtT = 0, SpawnT = 0, Summoned = B(o["summoned"]), Alpha = 1,
    };
    if (B(o["boss"])) e.IsBoss = true;
    if (o["shieldHp"] != null) e.ShieldHp = N(o["shieldHp"]);
    if (o["affix"] != null) e.Affix = S(o["affix"]);
    if (o["decoyOf"] != null) e.DecoyOf = w.Enemies[(int)N(o["decoyOf"])];
    if (B(o["hidden"])) e.Hidden = true;
    w.Enemies.Add(e);
  }

  // ---------- свёртка (то же, что digest в генераторе) ----------
  static object Num(double v) { return double.IsNaN(v) ? "NaN" : double.IsPositiveInfinity(v) ? "Inf" : double.IsNegativeInfinity(v) ? "-Inf" : (object)v; }
  static object Num(bool v) { return v ? 1.0 : 0.0; }
  static string Js(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }   // String(number) из JS для коротких чисел
  static void Add(List<object> d, List<string> lab, string name, object v) { d.Add(v); if (lab != null) lab.Add(name); }

  static void HeroDigest(List<object> d, List<string> L0, World w, Hero h) {
    var st = h.Status;
    var L = L0 != null ? new List<string>() : null;
    try { HeroFields(d, L, w, h, st); } finally { if (L0 != null) foreach (var x in L) L0.Add("hero." + x); }
  }
  static void HeroFields(List<object> d, List<string> L, World w, Hero h, StatusBag st) {
    Add(d, L, "x", Num(h.X)); Add(d, L, "y", Num(h.Y)); Add(d, L, "hp", Num(h.Hp)); Add(d, L, "maxHp", Num(h.MaxHp)); Add(d, L, "armor", Num(h.Armor)); Add(d, L, "maxArmor", Num(h.MaxArmor));
    Add(d, L, "armorT", Num(h.ArmorT)); Add(d, L, "stamina", Num(h.Stamina)); Add(d, L, "ult", Num(h.Ult)); Add(d, L, "ultCd", Num(h.UltCd)); Add(d, L, "skillCd", Num(h.SkillCd));
    Add(d, L, "potionCd", Num(h.PotionCd)); Add(d, L, "iframe", Num(h.Iframe)); Add(d, L, "hurt", Num(h.HurtT)); Add(d, L, "atkTimer", Num(h.AtkTimer)); Add(d, L, "combo", Num(h.Combo));
    Add(d, L, "comboReset", Num(h.ComboReset)); Add(d, L, "swing", Num(h.Swing)); Add(d, L, "swingDur", Num(h.SwingDur)); Add(d, L, "swingDir", Num(h.SwingDir)); Add(d, L, "swingA", Num(h.SwingA));
    Add(d, L, "shot", Num(h.Shot)); Add(d, L, "chargeT", Num(h.ChargeT)); Add(d, L, "swapT", Num(h.SwapT)); Add(d, L, "castT", Num(h.CastT)); Add(d, L, "castKind", h.CastKind ?? "");
    Add(d, L, "face", Num(h.Face)); Add(d, L, "dir", h.Dir ?? ""); Add(d, L, "moving", Num(h.Moving)); Add(d, L, "walkT", Num(h.WalkT));
    Add(d, L, "dash.t", h.Dash != null ? Num(h.Dash.T) : -1.0); Add(d, L, "dash.vx", h.Dash != null ? Num(h.Dash.Vx) : 0.0); Add(d, L, "dash.vy", h.Dash != null ? Num(h.Dash.Vy) : 0.0);
    Add(d, L, "mount", h.Mount != null ? h.Mount.Id ?? "" : "");
    Add(d, L, "guardTime", Num(h.GuardTime)); Add(d, L, "guardMult", Num(h.GuardMult)); Add(d, L, "buffTime", Num(h.BuffTime)); Add(d, L, "buffMult", Num(h.BuffMult));
    Add(d, L, "shieldHp", Num(h.ShieldHp)); Add(d, L, "shieldT", Num(h.ShieldT)); Add(d, L, "hasteT", Num(h.HasteT)); Add(d, L, "rush", Num(h.Rush)); Add(d, L, "decoyBuff", Num(h.DecoyBuff));
    Add(d, L, "dmgMul", Num(h.DmgMul)); Add(d, L, "speed", Num(h.Speed)); Add(d, L, "def", Num(h.DefV)); Add(d, L, "leech", Num(h.Leech)); Add(d, L, "critBonus", Num(h.CritBonus));
    Add(d, L, "weapon", h.Weapon.Id ?? ""); Add(d, L, "skillId", h.SkillId ?? ""); Add(d, L, "ultId", h.UltId ?? "");
    Add(d, L, "atk", h.Atk != null ? h.Atk.Kind ?? "" : ""); Add(d, L, "atkSeq", (double)h.AtkSeq); Add(d, L, "target", h.Target != null ? (double)w.Enemies.IndexOf(h.Target) : -1.0);
    Add(d, L, "down", Num(h.Down)); Add(d, L, "dead", Num(h.Dead));
    Add(d, L, "st.burn", Num(st.Burn)); Add(d, L, "st.poison", Num(st.Poison)); Add(d, L, "st.slow", Num(st.Slow)); Add(d, L, "st.curse", Num(st.Curse)); Add(d, L, "st.shock", Num(st.Shock)); Add(d, L, "st.shockImm", Num(st.ShockImm));
    Add(d, L, "dotT", Num(h.DotT)); Add(d, L, "ivx", Num(h.Ivx)); Add(d, L, "ivy", Num(h.Ivy)); Add(d, L, "aimA", h.AimA.HasValue ? Num(h.AimA.Value) : 0.0);
    Add(d, L, "setCd0", Num(h.SetCd[0])); Add(d, L, "setCd1", Num(h.SetCd[1])); Add(d, L, "potions", Num(h.Potions)); Add(d, L, "carry", Num(h.Carry)); Add(d, L, "vx", Num(h.Vx)); Add(d, L, "vy", Num(h.Vy));
    Add(d, L, "reviveT", Num(h.ReviveT)); Add(d, L, "ultGate", Num(h.UltGate)); Add(d, L, "eludeGate", Num(h.EludeGate)); Add(d, L, "wardGate", Num(h.WardGate)); Add(d, L, "chainGate", Num(h.ChainGate)); Add(d, L, "graceGate", Num(h.GraceGate));
  }

  static string Id(ProfileData p, string uid) { if (string.IsNullOrEmpty(uid)) return ""; var i = ProfileService.ItemByUid(p, uid); return i != null ? i.Id : ""; }

  static List<object> Digest(Scene S_, List<string> L) {
    var w = S_.W; var p = w.Player; var pr = w.Profile;
    var d = new List<object>();
    Add(d, L, "Math.random", (double)S_.Mul.Calls); Add(d, L, "w.rng", (double)RngCalls(S_)); Add(d, L, "time", Num(w.Time)); Add(d, L, "hitStop", Num(w.HitStop)); Add(d, L, "heroes", (double)w.Heroes.Count);
    HeroDigest(d, L, w, p);
    var PJ = w.Projectiles;
    double sx = 0, sy = 0, svx = 0, svy = 0, sl = 0, sm = 0, sp = 0, sr = 0; var ks = new StringBuilder();
    for (int i = 0; i < PJ.Count; i++) {
      var x = PJ[i]; sx += x.X; sy += x.Y; svx += x.Vx; svy += x.Vy; sl += x.Life; sm += x.Mult; sp += x.Pierce; sr += x.R;
      if (i > 0) ks.Append('|');
      ks.Append(x.ProjKind ?? "").Append(':').Append(x.El ?? "").Append(':').Append(U.Truthy(x.Homing) ? 1 : 0).Append(x.Ghost ? 1 : 0).Append(x.Ret != null ? 1 : 0).Append(x.Back ? 1 : 0).Append(x.Burst != null ? 1 : 0)
        .Append(':').Append(x.Color ?? "").Append(':').Append(x.Icon ?? "").Append(':').Append(Js(x.Splash)).Append(':').Append(Js(x.Ric));
    }
    Add(d, L, "proj.n", (double)PJ.Count); Add(d, L, "proj.Σx", sx); Add(d, L, "proj.Σy", sy); Add(d, L, "proj.Σvx", svx); Add(d, L, "proj.Σvy", svy); Add(d, L, "proj.Σlife", sl); Add(d, L, "proj.Σmult", sm);
    Add(d, L, "proj.Σpierce", sp); Add(d, L, "proj.Σr", sr); Add(d, L, "proj.kinds", ks.ToString());
    var HZ = w.Hazards;
    double hx = 0, hy = 0, ht = 0, ha = 0, hg = 0, htt = 0, hm = 0; var hk = new StringBuilder();
    for (int i = 0; i < HZ.Count; i++) {
      var z = HZ[i]; hx += z.Shape.X; hy += z.Shape.Y; ht += z.T; ha += z.Active; hg += z.Age; htt += z.TickT; hm += z.Mult;
      if (i > 0) hk.Append('|');
      hk.Append(z.Owner ?? "").Append(':').Append(ShapeName(z.Shape.Kind)).Append(':').Append(z.Color ?? "").Append(':').Append(z.Persist ? 1 : 0).Append(z.Fired ? 1 : 0).Append(z.Vortex ? 1 : 0)
        .Append(':').Append(Js(z.Slow)).Append(':').Append(Js(z.Dmg));
    }
    Add(d, L, "hz.n", (double)HZ.Count); Add(d, L, "hz.Σx", hx); Add(d, L, "hz.Σy", hy); Add(d, L, "hz.Σt", ht); Add(d, L, "hz.Σactive", ha); Add(d, L, "hz.Σage", hg); Add(d, L, "hz.ΣtickT", htt); Add(d, L, "hz.Σmult", hm);
    Add(d, L, "hz.kinds", hk.ToString());
    Add(d, L, "loot.n", (double)w.LootList.Count);
    for (int i = 0; i < w.LootList.Count; i++) {
      var l = w.LootList[i]; string q = "loot[" + i + "].";
      Add(d, L, q + "kind", l.Kind ?? ""); Add(d, L, q + "id", l.Id ?? ""); Add(d, L, q + "n", Num(l.N)); Add(d, L, q + "x", Num(l.X)); Add(d, L, q + "y", Num(l.Y)); Add(d, L, q + "t", Num(l.T));
      Add(d, L, q + "age", Num(l.Age)); Add(d, L, q + "pop", Num(l.Pop)); Add(d, L, q + "magnet", Num(l.Magnet)); Add(d, L, q + "weapon", Num(l.Weapon)); Add(d, L, q + "uid", l.Uid ?? "");
    }
    double dx = 0, dy = 0, dt_ = 0; foreach (var x in w.Decoys) { dx += x.X; dy += x.Y; dt_ += x.T; }
    Add(d, L, "decoys.n", (double)w.Decoys.Count); Add(d, L, "decoys.Σx", dx); Add(d, L, "decoys.Σy", dy); Add(d, L, "decoys.Σt", dt_);
    double tt = 0, tc = 0, tx = 0; foreach (var x in w.Turrets) { tt += x.T; tc += x.Cd; tx += x.X; }
    Add(d, L, "turrets.n", (double)w.Turrets.Count); Add(d, L, "turrets.Σt", tt); Add(d, L, "turrets.Σcd", tc); Add(d, L, "turrets.Σx", tx);
    Add(d, L, "mounts.n", (double)w.Mounts.Count);
    for (int i = 0; i < w.Mounts.Count; i++) {
      var m = w.Mounts[i]; string q = "mount[" + i + "].";
      Add(d, L, q + "id", m.Id ?? ""); Add(d, L, q + "x", Num(m.X)); Add(d, L, q + "y", Num(m.Y)); Add(d, L, q + "hp", Num(m.Hp)); Add(d, L, q + "rider", m.Rider != null ? 1.0 : 0.0); Add(d, L, q + "cd", Num(m.Cd));
      Add(d, L, q + "trailT", Num(m.TrailT)); Add(d, L, q + "face", Num(m.Face)); Add(d, L, q + "moving", Num(m.Moving)); Add(d, L, q + "flash", Num(m.Flash)); Add(d, L, q + "walkT", Num(m.WalkT));
      Add(d, L, q + "own", Num(m.Own)); Add(d, L, q + "wild", Num(m.Wild));
    }
    int alive = 0; double bh = 0, bf = 0, bht = 0, bb = 0;
    foreach (var b in w.Breakables) { if (!b.Dead) { alive++; bh += b.Hp; } bf += b.Fuse; bht += b.HitT; bb += b.BurnT; }
    double dyn = -1; if (w.Nav.DynD != null) { dyn = 0; foreach (var x in w.Nav.DynD) dyn += x; }
    Add(d, L, "bk.n", (double)w.Breakables.Count); Add(d, L, "bk.alive", (double)alive); Add(d, L, "bk.Σhp", bh); Add(d, L, "bk.Σfuse", bf); Add(d, L, "bk.ΣhitT", bht); Add(d, L, "bk.ΣburnT", bb);
    Add(d, L, "bkGrid", (double)w.BkGrid.Count); Add(d, L, "dynD", dyn);
    double dr = 0, drot = 0, ds = 0, dxx = 0; var dk = new StringBuilder(); foreach (var x in w.Decals) { dr += x.R; drot += x.Rot; ds += x.Seed; dxx += x.X; dk.Append(x.Kind); }
    Add(d, L, "decals.n", (double)w.Decals.Count); Add(d, L, "decals.Σr", dr); Add(d, L, "decals.Σrot", drot); Add(d, L, "decals.Σseed", ds); Add(d, L, "decals.Σx", dxx); Add(d, L, "decals.kinds", dk.ToString());
    if (w.Surf != null) {
      double ss = 0, stt = 0; for (int i = 0; i < w.Surf.Length; i++) { ss += w.Surf[i] * (1 + (i % 7)); stt += w.SurfT[i]; }
      Add(d, L, "surf", 1.0); Add(d, L, "surf.Σ", ss); Add(d, L, "surfT.Σ", stt); Add(d, L, "surfOn", (double)w.SurfOn.Count); Add(d, L, "puddleN", Num(w.PuddleN)); Add(d, L, "surfTick", Num(w.SurfTick));
      Add(d, L, "surfHeroT", Num(w.SurfHeroT)); Add(d, L, "rainT", Num(w.RainT));
    } else Add(d, L, "surf", 0.0);
    Add(d, L, "envT", Num(w.EnvT)); Add(d, L, "strikeT", w.StrikeT.HasValue ? Num(w.StrikeT.Value) : "U");
    Add(d, L, "enemies.n", (double)w.Enemies.Count);
    for (int i = 0; i < w.Enemies.Count; i++) {
      var e = w.Enemies[i]; var s = e.Status; string q = "enemy[" + i + "].";
      Add(d, L, q + "hp", Num(e.Hp)); Add(d, L, q + "x", Num(e.X)); Add(d, L, q + "y", Num(e.Y)); Add(d, L, q + "dead", Num(e.Dead)); Add(d, L, q + "deathT", Num(e.DeathT)); Add(d, L, q + "hurt", Num(e.HurtT));
      foreach (var k in new[] { "slow", "slowPct", "burn", "burnStacks", "burnDps", "curse", "curseStacks", "toxin", "toxinStacks", "toxinDps", "stun", "wet", "mark", "sunder", "sunderStacks", "exposed", "corrupt", "ccImmune" })
        Add(d, L, q + "st." + k, Num(StatusGet(s, k)));
      Add(d, L, q + "vulnTime", Num(e.VulnTime)); Add(d, L, q + "shieldTime", Num(e.ShieldTime)); Add(d, L, q + "shieldHp", Num(e.ShieldHp)); Add(d, L, q + "revealed", Num(e.Revealed));
    }
    var tr = new StringBuilder(); for (int i = 0; i < w.Traps.Count; i++) { if (i > 0) tr.Append(','); tr.Append(w.Traps[i].State); }
    Add(d, L, "traps", tr.ToString());
    int op = 0; double ot = 0; foreach (var c in w.Chests) { if (c.Opened) op++; ot += c.OpenT; }
    Add(d, L, "chests.n", (double)w.Chests.Count); Add(d, L, "chests.opened", (double)op); Add(d, L, "chests.ΣopenT", ot);
    double ph = 0, pa = 0; foreach (var o in w.Props) { ph += o.HoldT; pa += o.Auto; }
    Add(d, L, "timers", (double)w.Timers.Count); Add(d, L, "props.n", (double)w.Props.Count); Add(d, L, "props.ΣholdT", ph); Add(d, L, "props.Σauto", pa);
    var it = w.InteractTarget; string its = "";
    if (it != null) {
      string id = "";
      if (it is Npc) id = ((Npc)it).Id; else if (it is Mount) id = ((Mount)it).Id; else if (it is Loot) { var l = (Loot)it; if (l.Kind == "item" || l.Kind == "coin" || l.Weapon) id = l.Id; }
      its = (it.Kind ?? "") + ":" + (id ?? "");
    }
    Add(d, L, "interactTarget", its);
    Add(d, L, "pr.coins", Num(pr.Coins)); Add(d, L, "pr.potion_s", ProfileService.Count(pr, "potion_s")); Add(d, L, "pr.potion_l", ProfileService.Count(pr, "potion_l")); Add(d, L, "pr.items", (double)pr.Items.Count);
    Add(d, L, "pr.kills", Num(pr.Stats["kills"])); Add(d, L, "pr.rides", Num(pr.Stats["rides"])); Add(d, L, "pr.props", Num(pr.Stats["props"])); Add(d, L, "pr.secrets", Num(pr.Stats["secrets"]));
    Add(d, L, "pr.barrelKills", Num(pr.Stats["barrelKills"])); Add(d, L, "pr.activeSet", (double)pr.ActiveSet); Add(d, L, "pr.set0", Id(pr, pr.Sets[0].Weapon)); Add(d, L, "pr.set1", Id(pr, pr.Sets[1].Weapon));
    Add(d, L, "pr.armor", Id(pr, pr.Equip.Armor)); Add(d, L, "pr.helmet", Id(pr, pr.Equip.Helmet)); Add(d, L, "pr.fest", pr.Fest != null ? Num(pr.Fest.Tokens) : 0.0); Add(d, L, "pr.bestiary", (double)pr.Bestiary.Count);
    var ri = new StringBuilder(); foreach (var kv in w.RunStats.Items) { if (ri.Length > 0) ri.Append(','); ri.Append(kv.Key).Append('=').Append(Js(kv.Value)); }
    Add(d, L, "rs.kills", Num(w.RunStats.Kills)); Add(d, L, "rs.coins", Num(w.RunStats.Coins)); Add(d, L, "rs.time", Num(w.RunStats.Time)); Add(d, L, "rs.props", Num(w.RunStats.Props)); Add(d, L, "rs.fest", Num(w.RunStats.Fest));
    Add(d, L, "rs.items", ri.ToString());
    Add(d, L, "tips", w.Tips != null ? string.Join(",", w.Tips.Keys) : ""); Add(d, L, "revealed", w.Revealed != null ? string.Join(",", w.Revealed.Keys) : "");
    Add(d, L, "useLatch", Num(w.UseLatch)); Add(d, L, "lavaTip", Num(w.LavaTip)); Add(d, L, "thornTip", Num(w.ThornTip));
    Add(d, L, "events.n", (double)w.Events.Count);
    for (int i = 0; i < w.Events.Count; i++) {
      var ev = w.Events[i]; string q = "ev[" + i + ":" + ev.Type + "].";
      Add(d, L, q + "type", ev.Type ?? ""); Add(d, L, q + "kind", ev.Kind ?? ""); Add(d, L, q + "name", ev.Name ?? ""); Add(d, L, q + "text", ev.Text ?? ""); Add(d, L, q + "sub", ev.Sub ?? "");
      Add(d, L, q + "style", ev.Style ?? ""); Add(d, L, q + "v", ev.VText != null ? (object)ev.VText : Num(ev.V)); Add(d, L, q + "color", ev.Color ?? "");
      Add(d, L, q + "x", Num(ev.X)); Add(d, L, q + "y", Num(ev.Y)); Add(d, L, q + "r", Num(ev.R)); Add(d, L, q + "power", Num(ev.Power)); Add(d, L, q + "a", Num(ev.A));
      Add(d, L, q + "big", Num(ev.Big)); Add(d, L, q + "crit", Num(ev.Crit)); Add(d, L, q + "small", Num(ev.Small)); Add(d, L, q + "tag", ev.Tag ?? ""); Add(d, L, q + "el", ev.El ?? ""); Add(d, L, q + "id", ev.Id ?? "");
      Add(d, L, q + "n", Num(ev.N)); Add(d, L, q + "temp", Num(ev.Temp));
    }
    return d;
  }
  static string ShapeName(ShapeKind k) { return k == ShapeKind.Circle ? "circle" : k == ShapeKind.Ring ? "ring" : k == ShapeKind.Cone ? "cone" : k == ShapeKind.Arc ? "arc" : "line"; }

  // Свёртка кадра против эталона; при расхождении свёртка строится ещё раз с подписями полей. События кадра очищаются после сравнения.
  static bool Check(string where, Scene S_, List<JToken> want) {
    var got = Digest(S_, null);
    lastLabels = null;
    bool ok = CompareDigest(where, got, want, () => { var L = new List<string>(); Digest(S_, L); return L; });
    S_.W.Events.Clear();
    return ok;
  }
  static bool CompareDigest(string where, List<object> got, List<JToken> want, Func<List<string>> labels = null) {
    int n = Math.Max(got.Count, want.Count);
    compares += n; digests++;
    for (int i = 0; i < n; i++) {
      object g = i < got.Count ? got[i] : null; JToken e = i < want.Count ? want[i] : null;
      bool ok;
      if (g == null || e == null) ok = false;
      else if (e.Type == JTokenType.String) ok = g is string && (string)g == (string)e;
      else if (e.Type == JTokenType.Integer || e.Type == JTokenType.Float) ok = g is double && Close((double)g, (double)e);
      else ok = false;
      if (!ok) {
        lastLabels = labels != null ? labels() : null;
        Fail(where, "поле #" + i + (lastLabels != null && i < lastLabels.Count ? " (" + lastLabels[i] + ")" : "") + ": C# " + Show(g) + " / JS " + (e == null ? "—" : e.ToString(Formatting.None))
          + (got.Count != want.Count ? " [длина C# " + got.Count + " / JS " + want.Count + "]" : ""));
        return false;
      }
    }
    return true;
  }
  static List<string> lastLabels;
  static string Show(object o) { return o == null ? "—" : o is double ? Fmt((double)o) : "«" + o + "»"; }
}

}
