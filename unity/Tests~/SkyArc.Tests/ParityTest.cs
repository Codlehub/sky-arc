// Паритет с JS: сравнение с эталоном parity_expected.json, который пишет parity_gen.js, выполняя настоящие файлы src/core в node.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using P = SkyArc.Core.ProfileService;

namespace SkyArc.Tests {

public sealed class Mulberry : IRandomSource {
  readonly Rng r;
  public long Calls;
  public Mulberry(long seed) { r = new Rng(seed); }
  public double Next() { Calls++; return r.Next(); }
}
public sealed class SeqRandom : IRandomSource {
  readonly double[] v; int i;
  public SeqRandom(params double[] v) { this.v = v; }
  public double Next() { return v[i++]; }
}

public static class ParityTest {
  const long NOW = 1700000000000;
  // Допусков нет: ядро считает sin/cos/atan2/exp/hypot как V8 (JsMath.cs), всё сравнивается точно.
  static GameData D;
  static Checker c;

  static double N(JToken t) { return t.Value<double>(); }
  static bool Same(double a, double b) { return a == b || (double.IsNaN(a) && double.IsNaN(b)); }
  static JObject Strict(string s) { using (var r = new JsonTextReader(new StringReader(s)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double }) return JObject.Load(r); }

  static StatusBag ReadStatus(JObject s) {
    return new StatusBag {
      Burn = J.Num(s, "burn"), BurnStacks = J.Num(s, "burnStacks"), BurnDps = J.Num(s, "burnDps"), Wet = J.Num(s, "wet"), Slow = J.Num(s, "slow"), SlowPct = J.Num(s, "slowPct"),
      Toxin = J.Num(s, "toxin"), ToxinStacks = J.Num(s, "toxinStacks"), ToxinDps = J.Num(s, "toxinDps"), Curse = J.Num(s, "curse"), CurseStacks = J.Num(s, "curseStacks"), Mark = J.Num(s, "mark"), Corrupt = J.Num(s, "corrupt"), CcImmune = J.Num(s, "ccImmune"), Stun = J.Num(s, "stun"),
      Exposed = J.Num(s, "exposed"), Sunder = J.Num(s, "sunder"), SunderStacks = J.Num(s, "sunderStacks"),
    };
  }

  static void CheckRng(JObject exp) {
    bool ok = true; string first = "";
    foreach (var kv in (JObject)exp["rng"]) {
      var r = new Rng(long.Parse(kv.Key));
      foreach (var v in (JArray)kv.Value) { double got = r.Next(); if (got != N(v)) { ok = false; if (first == "") first = kv.Key + ": " + got + " ≠ " + N(v); } }
    }
    c.Check("ГСЧ: первые 20 значений mulberry32 совпадают с util.js (5 зёрен)", ok, first);
    var rd = new Rng(2024); var arr = new List<string> { "a", "b", "c", "d", "e" };
    bool okd = true;
    foreach (JArray row in exp["rngDerived"]) {
      if (rd.Range(-3, 7.5) != N(row[0])) okd = false;
      if (rd.Int(0, 9) != N(row[1])) okd = false;
      if (rd.Pick(arr) != (string)row[2]) okd = false;
      if (rd.Chance(0.3) != (bool)row[3]) okd = false;
    }
    c.Check("ГСЧ: range, int, pick, chance", okd);
  }

  static void CheckCombat(JObject exp) {
    int bad = 0, total = 0;
    foreach (var kv in (JObject)exp["elementMult"]) {
      var parts = kv.Key.Split('|'); total++;
      if (Combat.ElementMult(parts[0], parts[1]) != N(kv.Value)) bad++;
    }
    c.Check("стихии: таблица множителей", bad == 0, total + " пар, расхождений " + bad);

    bad = 0; total = 0; string first = "";
    foreach (JObject h in exp["hits"]) {
      total++;
      var pl = (JObject)h["player"]; var wp = (JObject)pl["weapon"]; var tg = (JObject)h["target"];
      var bonus = J.NumMap(J.Obj(pl, "elBonus"));
      var hero = new Hero {
        Weapon = new WeaponStats { El = J.Str(wp, "el"), Atk = J.Num(wp, "atk"), CritBonus = J.Num(wp, "critBonus") }, DmgMul = J.Num(pl, "dmgMul"), X = J.Num(pl, "x"), Y = J.Num(pl, "y"),
        ElBonus = bonus, BuffTime = J.Num(pl, "buffTime"), BuffMult = J.Num(pl, "buffMult"), DecoyBuff = J.Num(pl, "decoyBuff"), CritBonus = J.Num(pl, "critBonus"),
      };
      var en = new Enemy { El = J.Str(tg, "el"), X = J.Num(tg, "x"), Y = J.Num(tg, "y"), Face = J.Num(tg, "face"), VulnTime = J.Num(tg, "vulnTime"), ShieldTime = J.Num(tg, "shieldTime"), Front = J.Num(tg, "front"), Status = ReadStatus((JObject)tg["status"]) };
      var o = J.Obj(h, "opts");
      HitOpts opts = o == null ? null : new HitOpts { El = J.Str(o, "el"), NoBuff = J.Bool(o, "noBuff"), IgnoreFront = J.Bool(o, "ignoreFront") };
      U.RandomSource = new SeqRandom(N(h["r1"]), N(h["r2"]));
      var r = Combat.PlayerHit(hero, en, N(h["baseMult"]), opts);
      var res = (JObject)h["res"];
      bool same = r.Dmg == J.Num(res, "dmg") && r.Crit == J.Bool(res, "crit") && r.Weak == J.Bool(res, "weak") && r.Resist == J.Bool(res, "resist") && r.El == J.Str(res, "el") && hero.DecoyBuff == N(h["decoyAfter"]);
      if (!same) { bad++; if (first == "") first = "#" + total + " dmg " + r.Dmg + " ≠ " + J.Num(res, "dmg"); }
    }
    c.Check("урон: playerHit на случайной выборке", bad == 0, total + " ударов, расхождений " + bad + " " + first);

    bad = 0;
    foreach (JArray t in exp["takes"]) if (Combat.PlayerTakes(new Hero { DefV = N(t[1]) }, N(t[0])) != N(t[2])) bad++;
    c.Check("урон по герою: playerTakes", bad == 0);

    bad = 0; total = 0;
    U.RandomSource = new Mulberry(4646);   // applyElement тратит Math.random (свет, пыльца фей) — как reset(4646) в parity_gen.js
    foreach (JObject a in exp["apply"]) {
      total++;
      var en = new Enemy { Status = ReadStatus((JObject)a["pre"]) };
      Combat.ApplyElement(en, (string)a["el"], 37, (bool)a["boss"]);
      var want = ReadStatus((JObject)a["status"]); var s = en.Status;
      bool ok = s.Burn == want.Burn && s.BurnStacks == want.BurnStacks && s.BurnDps == want.BurnDps && s.Wet == want.Wet && s.Slow == want.Slow && s.SlowPct == want.SlowPct && s.Toxin == want.Toxin && s.ToxinStacks == want.ToxinStacks && s.ToxinDps == want.ToxinDps && s.Curse == want.Curse && s.CurseStacks == want.CurseStacks && s.Corrupt == want.Corrupt && s.CcImmune == want.CcImmune && s.Stun == want.Stun && s.Exposed == want.Exposed && s.Sunder == want.Sunder && s.SunderStacks == want.SunderStacks;
      if (!ok) bad++;
    }
    c.Check("стихийные эффекты: applyElement", bad == 0, total + " случаев, расхождений " + bad);

    bad = 0; total = 0;
    foreach (JObject q in exp["inShape"]) {
      total++;
      var o = (JObject)q["s"]; string kind = J.Str(o, "kind");
      var s = new Shape { Kind = kind == "circle" ? ShapeKind.Circle : kind == "ring" ? ShapeKind.Ring : kind == "cone" ? ShapeKind.Cone : kind == "arc" ? ShapeKind.Arc : ShapeKind.Line,
        X = J.Num(o, "x"), Y = J.Num(o, "y"), R = J.Num(o, "r"), R1 = J.Num(o, "r1"), R2 = J.Num(o, "r2"), GapA = J.Num(o, "gapA"), GapW = J.Num(o, "gapW"), A = J.Num(o, "a"), W = J.Num(o, "w"), Len = J.Num(o, "len") };
      if (Combat.InShape(s, N(q["px"]), N(q["py"]), N(q["pr"])) != (bool)q["res"]) bad++;
    }
    c.Check("геометрия зон: inShape", bad == 0, total + " проверок, расхождений " + bad);
  }

  static void CheckProfile(JObject exp) {
    bool ok = true;
    var xp = (JArray)exp["xpNeed"];
    for (int l = 1; l <= 35; l++) if (P.XpNeed(l) != N(xp[l - 1])) ok = false;
    c.Check("опыт: xpNeed", ok);
    double[] rv = { 0.5, 1.5, 2.5, -0.5, -1.5, 0.49999999999999994, 1e15 + 1, 2.4999 };
    ok = true;
    var rs = (JArray)exp["round"];
    for (int i = 0; i < rv.Length; i++) if (U.Round(rv[i]) != N(rs[i])) ok = false;
    c.Check("Math.round: половины вверх", ok);

    U.RandomSource = new Mulberry(1);
    var p = P.Fresh();
    int bad = 0;
    foreach (JObject e in exp["weaponStats"]) {
      var inst = new ItemInst { Uid = "x", Id = (string)e["id"], Plus = N(e["plus"]), Arch = J.Str(e, "arch") };
      var ex = J.Arr(e, "extras");
      if (ex != null) { inst.Extras = new List<ExtraRoll>(); foreach (JObject x in ex) inst.Extras.Add(new ExtraRoll { K = J.Str(x, "k"), V = J.Num(x, "v") }); }
      var st = P.WeaponStatsOf(p, inst);
      if (st.Atk != N(e["atk"]) || st.Mode != J.Str(e, "mode") || st.Charged != J.Str(e, "charged") || st.Thrown != (bool)e["thrown"] || st.Arch != J.Str(e, "archName") || st.ArchSkill != J.Str(e, "archSkill") || st.SpeedK != N(e["speedK"]) || st.CritBonus != N(e["critBonus"]) || st.Props.Lifesteal != N(e["lifesteal"])) bad++;
    }
    c.Check("оружие: weaponStats", bad == 0, "расхождений " + bad);
    bad = 0;
    foreach (JObject e in exp["heroStats"]) {
      p.HeroProg[(string)e["id"]] = new HeroProgress { Level = N(e["lvl"]), Xp = 0 };
      var st = P.HeroStats(p, (string)e["id"], (bool)e["comp"]);
      if (st.MaxHp != N(e["maxHp"]) || st.Def != N(e["def"]) || st.DmgMul != N(e["dmgMul"]) || st.Speed != N(e["speed"])) bad++;
    }
    c.Check("герои: heroStats", bad == 0, "расхождений " + bad);
    var g = new Rng(4321); bad = 0;
    foreach (JObject e in exp["rollWeapon"]) {
      var r = P.RollWeapon((string)e["id"], () => g.Next());
      var want = (JObject)e["roll"];
      if (r.Arch != J.Str(want, "arch")) bad++;
      var wx = (JArray)want["extras"];
      if (wx.Count != r.Extras.Count) { bad++; continue; }
      for (int i = 0; i < wx.Count; i++) if (r.Extras[i].K != (string)wx[i]["k"] || r.Extras[i].V != N(wx[i]["v"])) bad++;
    }
    c.Check("находки: rollWeapon", bad == 0, "расхождений " + bad);

    // Сохранения: uid зависит от счётчика, поэтому часы и случайность те же, что в parity_gen.js.
    var freshExp = (string)exp["freshJson"];
    U.RandomSource = new Mulberry(2025);
    var fr = Strict(freshExp);
    long uidStart = Base36(ExtractCounter(J.Str((JObject)((JArray)fr["items"])[0], "uid")));
    U.ResetUid(uidStart);
    var f2 = P.Fresh();
    f2.CreatedAt = J.Num(fr, "createdAt");
    string got = f2.ToJson();
    c.Check("сохранение: fresh() байт в байт как JSON.stringify", got == freshExp, got == freshExp ? "" : Diff(got, freshExp));

    var web = (string)exp["webSave"]; var rt = (string)exp["webSaveRoundtrip"];
    var m = P.Migrate(DataLoader.ParseObj(web));
    string gotRt = m.ToJson();
    c.Check("сохранение: веб-сейв v2 загружается и пишется байт в байт", gotRt == rt, gotRt == rt ? "" : Diff(gotRt, rt));

    var v1 = (string)exp["v1Save"]; var v1m = (string)exp["v1Migrated"];
    var mig = P.Migrate(DataLoader.ParseObj(v1));
    var a = mig.ToJObject(); var b = DataLoader.ParseObj(v1m);
    // equip и uid исходные; порядок ключей у миграции другой, значения должны совпасть
    c.Check("сохранение: миграция v1 → v2 как в JS", JToken.DeepEquals(a, b), JToken.DeepEquals(a, b) ? "" : Diff(a.ToString(Formatting.None), b.ToString(Formatting.None)));
  }
  // В uid "i<счётчик><случайная часть>" случайная часть — base36 числа до 10000; счётчик берём по известной длине выборки.
  static string ExtractCounter(string uid) {
    var s = uid.Substring(1);
    // случайная часть первого uid при Mulberry(2025) известна: вычисляем её тем же генератором
    var m = new Mulberry(2025);
    string tail = U.ToBase36((long)Math.Floor(m.Next() * 1e4));
    return s.Substring(0, s.Length - tail.Length);
  }
  static long Base36(string s) { long v = 0; foreach (char ch in s) v = v * 36 + (ch <= '9' ? ch - '0' : ch - 'a' + 10); return v; }
  static string Diff(string a, string b) {
    int i = 0;
    while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
    int st = Math.Max(0, i - 30);
    return "первое расхождение на " + i + ": C#…" + a.Substring(st, Math.Min(90, a.Length - st)) + " / JS…" + b.Substring(st, Math.Min(90, b.Length - st));
  }

  static bool PtSame(JToken t, double[] p) {
    if (t.Type == JTokenType.Null) return p == null;
    if (p == null) return false;
    return Same(N(t[0]), p[0]) && Same(N(t[1]), p[1]);
  }

  static void CheckNav(JObject exp) {
    foreach (var kv in (JObject)exp["nav"]) {
      string map = kv.Key; var e = (JObject)kv.Value;
      var n = new NavGrid(D.Nav[map]);
      double clr = 0; foreach (var v in n.Clr) clr += v;
      c.Check("карта " + map + ": clearance", clr == N(e["clrSum"]), clr + " / " + N(e["clrSum"]));
      var reach = n.ComputeReach(n.Start[0], n.Start[1], World.PLAYER_R);
      int rn = reach.Sum((b) => (int)b);
      c.Check("карта " + map + ": зона досягаемости", rn == N(e["reachN"]), rn + " клеток");
      var flow = new FlowField(n, 8);
      flow.Build(n.Start[0], n.Start[1]);
      long fs = 0; foreach (var v in flow.Dist) fs += v;
      c.Check("карта " + map + ": поле потока", fs == (long)N(e["flowSum"]), "сумма " + fs);
      int bad = 0;
      foreach (JArray d in e["dirs"]) {
        double dx, dy; bool has = flow.Dir(N(d[0]), N(d[1]), out dx, out dy);
        if (d[2].Type == JTokenType.Null ? has : (!has || dx != N(d[2][0]) || dy != N(d[2][1]))) bad++;
        if (flow.DistAt(N(d[0]), N(d[1])) != N(d[3])) bad++;
      }
      c.Check("карта " + map + ": dir и distAt", bad == 0, "расхождений " + bad);
      bad = 0; string first = "";
      var regs = (JArray)e["regs"];
      for (int i = 0; i < regs.Count; i++) {
        var q = (JObject)regs[i];
        var room = new Room { Id = n.Rooms[i].Id, X = n.Rooms[i].X, Y = n.Rooms[i].Y, R = n.Rooms[i].R };
        var g = n.ComputeRoomRegion(room);
        long dd = 0; foreach (int ci in g.Cells) dd += g.DoorDist[ci];
        bool ok = g.Cells.Count == N(q["cells"]) && g.Doors.Count == N(q["doors"]) && g.MaxDoorDist == N(q["maxD"]) && dd == (long)N(q["dd"]);
        var dxs = (JArray)q["dx"]; var dys = (JArray)q["dy"];
        for (int di = 0; ok && di < g.Doors.Count; di++) if (g.Doors[di].X != N(dxs[di]) || g.Doors[di].Y != N(dys[di])) ok = false;
        if (!ok) { bad++; if (first == "") first = room.Id + ": клеток " + g.Cells.Count + " / " + N(q["cells"]); }
      }
      c.Check("карта " + map + ": регионы комнат и двери", bad == 0, regs.Count + " комнат " + first);
      bad = 0;
      foreach (JArray q in e["near"]) {
        double x = N(q[0]), y = N(q[1]), r = N(q[2]);
        if (!PtSame(q[3], n.NearestFree(x, y, r, 12))) bad++;
        if (!PtSame(q[4], n.SafeDrop(x, y, r))) bad++;
        if (n.Free(x, y, r) != (bool)q[5]) bad++;
        if (n.Los(x, y, n.Start[0], n.Start[1]) != (bool)q[6]) bad++;
      }
      c.Check("карта " + map + ": nearestFree, safeDrop, free, los", bad == 0, "расхождений " + bad);
      var rng = new Rng(4711); bad = 0;
      var avoid = new Body { X = n.Start[0], Y = n.Start[1] };
      foreach (var q in (JArray)e["spawns"]) if (!PtSame(q, n.RandomSpawn(rng, n.Start[0], n.Start[1], 120, 12, avoid, 30))) bad++;
      c.Check("карта " + map + ": randomSpawn", bad == 0, "расхождений " + bad);
      var gen = new Rng(99);
      for (int i = 0; i < 200; i++) { gen.Next(); gen.Next(); }
      for (int i = 0; i < 100; i++) { gen.Next(); gen.Next(); gen.Next(); }
      var ent = new Body { X = n.Start[0], Y = n.Start[1], R = 9, ReachOnly = true, Steer = true };
      var s0 = n.NearestFree(ent.X, ent.Y, 9, 40, (x, y) => n.IsReach(x, y)); ent.X = s0[0]; ent.Y = s0[1];
      bad = 0; double maxErr = 0;
      foreach (JArray q in e["moves"]) {
        double a = gen.Next() * 6.283, L = gen.Next() * 40;
        bool ok = n.Move(ent, U.Cos(a) * L, U.Sin(a) * L);
        maxErr = Math.Max(maxErr, Math.Max(Math.Abs(ent.X - N(q[0])), Math.Abs(ent.Y - N(q[1]))));
        if (ok != (bool)q[2]) bad++;
      }
      c.Check("карта " + map + ": движение со скольжением и автообходом (2000 рывков)", bad == 0 && maxErr < 1e-6, "ошибка " + maxErr.ToString("E2") + ", расхождений " + bad);
    }
  }

  // ---------- 7. Прогон кадров: целые забеги на процедурных картах (parity_gen.js, раздел 7) ----------
  // Тот же бот, те же случайные числа, тот же ход игры: уровни подряд через порталы, награда босса и благословения выбираются сразу,
  // режимы (разлом, день, неделя, «Только боссы», Бездна, усиленный), лобби с заданиями; каждый босс на своей арене.
  // В контрольной точке сравниваются точно: кадр, число вызовов Math.random, состояние мирового ГСЧ, сцена, герой (x, y, hp, броня, ульта),
  // живые враги и суммы их x / y / hp, число лута, зон, снарядов, порталов, сундуков, маунтов, героев, монеты, zCoin, осколки,
  // прогресс данжа (зачищено, пройден, глубина), объекты и NPC; в конце — сохранение профиля строка в строку.
  const long TNOW = 1795003200000;   // Date.UTC(2026, 10, 18, 12) — как в parity_gen.js
  static readonly System.Reflection.FieldInfo RngS = typeof(Rng).GetField("s", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

  sealed class TraceUi : IGameUI {
    public Game G; public int Reward, Bless, Rewards, Blesses, Ach;
    public readonly Dictionary<string, int> Ev = new Dictionary<string, int>();
    public readonly List<string> Scenes = new List<string>(), Panels = new List<string>(), RunEnd = new List<string>();
    public void OnScene(string scene, World w) { Scenes.Add(scene); }
    public void OnEvents(List<GameEvent> events) { foreach (var e in events) { int n; Ev.TryGetValue(e.Type, out n); Ev[e.Type] = n + 1; } }
    public void OpenPanel(string action, Body obj) { Panels.Add(action); }
    public void OnRunEnd(string reason, RunStats stats, LevelDef level, List<string> lost) { RunEnd.Add(reason); }
    public void Achievement(AchievementDef a) { Ach++; }
    public void Banner(string text, string sub) { }
    public Enemy Boss { get; set; }
    // награда босса: вариант по очереди (0, 1, 2, …)
    public void ShowReward(GameEvent ev) { Rewards++; var o = ev.Options[Reward++ % ev.Options.Count]; G.ClaimReward(ev, o); if (G.World != null) G.World.RefreshPlayerStats(); }
    public void ShowBlessing(GameEvent ev) { Blesses++; var w = G.World; Modes.ApplyBlessing(w, ev.Blessings[Bless++ % ev.Blessings.Count]); w.AwaitChoice = false; }
  }
  sealed class TraceCfg {
    public int Every, Max, Worlds; public bool Ride; public string[] Quests = new string[0]; public Action<Game> Setup;
  }
  sealed class BotState {
    public World W, Seen; public int Worlds; public FlowField Flow; public double T, Kt, Fin; public object Key; public int Visit; public List<string> Quests;
  }
  static WeaponDef Wd(string id) { return D.Weapons[id]; }
  // Профиль «дошёл до уровня lid» (как profFor в parity_gen.js).
  static ProfileData ProfFor(string lid, int lvl = 0, bool all = false, bool tutorial = false, int party = 0, string pet = null, string mount = null, int tier = 0) {
    var p = P.Fresh(); var L = D.Levels[lid];
    p.HeroProg["hunter"] = new HeroProgress { Level = lvl != 0 ? lvl : L.Lvl, Xp = 0 };
    foreach (var l in D.LevelOrder) { if (l == lid && !all) break; p.Cleared[l] = new ClearedData { Count = 1, Best = 1 }; }
    if (!tutorial) p.TutorialDone = true;
    Func<Func<WeaponDef, bool>, string> ws = (f) => U.StableSort(D.Weapons.Keys.FindAll((id) => f(Wd(id))), (a, b) => U.Cmp(Wd(b).Atk, Wd(a).Atk)).FirstOrDefault();
    string wid = ws((d) => d.Floor == L.Floor && !d.Relic && d.Cls == "sword") ?? ws((d) => d.Floor == L.Floor && !d.Relic);
    string aid = U.StableSort(D.Armor.Keys.FindAll((id) => D.Armor[id].Floor == L.Floor), (a, b) => U.Cmp(D.Armor[b].Def, D.Armor[a].Def))[0];
    var wi = P.AddInstance(p, wid); wi.Plus = 2; p.Equip.Weapon = wi.Uid; p.Sets[0].Weapon = wi.Uid;
    p.Equip.Armor = P.AddInstance(p, aid).Uid;
    if (party != 0) {
      p.OwnedHeroes = D.HeroOrder.FindAll((id) => D.Heroes[id].Art);
      p.Party = p.OwnedHeroes.FindAll((id) => id != "hunter").Take(party).ToList();
      foreach (var id in p.OwnedHeroes) p.HeroProg[id] = new HeroProgress { Level = L.Lvl, Xp = 0 };
    }
    if (pet != null) { p.Pets[pet] = new PetState { Lvl = 3 }; p.ActivePet = pet; }
    if (mount != null) { p.Mounts.Owned = new List<string> { mount }; p.Mounts.Active = mount; }
    if (tier != 0) p.Tiers[lid] = tier;
    p.Coins = 500;
    return p;
  }

  static GameInput Bot(Game game, BotState B, double dt, TraceCfg cfg) {
    var w = game.World; var p = w.Player; var nav = w.Nav; var dg = w.Dungeon;
    if (B.W != w) { B.W = w; B.Flow = new FlowField(nav, World.PLAYER_R); B.T = 0; B.Key = null; B.Kt = 0; B.Visit = 0; B.Fin = 0; }
    // путь к точке по своему полю потока; поле строится заново при смене цели и раз в 0,4 с
    Func<double, double, object, double[]> toward = (x, y, key) => {
      if (!ReferenceEquals(key, B.Key)) { B.Key = key; B.Kt = 0; B.T = 0.4; B.Flow.Build(x, y); }
      else if ((B.T -= dt) <= 0) { B.T = 0.4; B.Flow.Build(x, y); }
      B.Kt += dt;
      double fx, fy;
      if (B.Flow.Dir(p.X, p.Y, out fx, out fy)) return new[] { fx, fy };
      double a = U.AngTo(p.X, p.Y, x, y);
      return new[] { U.Cos(a), U.Sin(a) };
    };
    double[] d = null; bool interact = false, held = false;
    bool hub = w.Kind == "hub";
    if (!hub) {
      if (dg.Active != null) {
        var tgt = w.Enemies.Find((e) => !e.Dead && !U.Truthy(e.SpawnT));
        if (tgt != null) {
          d = toward(tgt.X, tgt.Y, tgt);
          double dd = U.Dist(p.X, p.Y, tgt.X, tgt.Y);
          if (dd < 90 && dd >= 30 && nav.Los(p.X, p.Y, tgt.X, tgt.Y)) {
            double a = U.AngTo(p.X, p.Y, tgt.X, tgt.Y); var probe = new Body { X = p.X, Y = p.Y, R = p.R, ReachOnly = true };
            if (nav.Move(probe, U.Cos(a) * 3, U.Sin(a) * 3) && U.Dist(probe.X, probe.Y, tgt.X, tgt.Y) < dd - 1) d = new[] { U.Cos(a), U.Sin(a) };
          }
          if (dd < 30) { double a = U.AngTo(p.X, p.Y, tgt.X, tgt.Y); d = new[] { -U.Sin(a), U.Cos(a) }; }
        }
      } else if (dg.Finished && w.Portals.Count > 0) {
        var pt = w.Portals.Find((q) => q.Run || q.Deeper || q.Rush) ?? w.Portals[0];
        double dd = U.Dist(p.X, p.Y, pt.X, pt.Y);
        B.Fin += dt;   // у портала ждёт окно награды босса (оно открывается через 1,6 с после победы)
        if (dd < 24 || (ReferenceEquals(B.Key, pt) && B.Kt > 6 && dd < 44)) interact = B.Fin > 2.5;
        else d = toward(pt.X, pt.Y, pt);
      } else {
        double ox, oy;
        if (dg.ObjectiveDir(out ox, out oy)) d = new[] { ox, oy };
      }
    } else {
      var pr = game.Profile;
      Body tgt = null; int use = 0; double bd = 1e9;
      foreach (var o in w.Props) if (o.Quest != null) { double q = U.Dist(p.X, p.Y, o.X, o.Y); if (q < bd) { bd = q; tgt = o; } }
      if (tgt != null) { var o = (Prop)tgt; use = U.Truthy(o.Hold) ? 2 : U.Truthy(o.Auto) ? 0 : 1; }
      else if (pr.Quests.Active != null && Quests.Targets(w, pr).Other.Count > 0) { tgt = w.Npcs.Find((n) => n.Door); use = 1; }
      else if (cfg.Ride && p.Mount == null && w.Mounts.Exists((m) => m.Rider == null)) { tgt = w.Mounts.Find((m) => m.Rider == null); use = 1; }
      else if (w.Npcs.Count > 0) {
        tgt = w.Npcs[B.Visit % w.Npcs.Count];
        if (U.Dist(p.X, p.Y, tgt.X, tgt.Y) < 50 || (ReferenceEquals(B.Key, tgt) && B.Kt > 6)) { B.Visit++; tgt = w.Npcs[B.Visit % w.Npcs.Count]; }
      }
      if (tgt != null) {
        double dd = U.Dist(p.X, p.Y, tgt.X, tgt.Y);
        if (use != 0 && (dd < 24 || (ReferenceEquals(B.Key, tgt) && B.Kt > 6 && dd < 44))) { if (use == 2) held = true; else interact = true; }
        else d = toward(tgt.X, tgt.Y, tgt);
      }
    }
    var inp = new GameInput { MoveX = d != null ? d[0] : 0, MoveY = d != null ? d[1] : 0, Attack = !hub };
    inp.Dodge = U.Random() < 0.01;
    inp.Skill = !hub && U.Random() < 0.02;
    inp.Ult = !hub; inp.Interact = interact; inp.InteractHeld = held;
    return inp;
  }

  static JArray Row(Game game, Mulberry mul, int f) {
    var w = game.World; var p = w.Player; var dg = w.Dungeon;
    double sx = 0, sy = 0, shp = 0; int alive = 0;
    foreach (var e in w.Enemies) { sx += e.X; sy += e.Y; shp += e.Hp; if (!e.Dead) alive++; }
    string tag = w.Kind == "dungeon" ? (w.Mode + ":" + w.Level.Id) : ("hub:" + (w.HubScene ?? ""));
    return new JArray(f, mul.Calls, (double)(uint)RngS.GetValue(w.Rng), tag, p.X, p.Y, p.Hp, p.Armor, p.Ult, alive, sx, sy, shp, w.LootList.Count, w.Hazards.Count, w.Projectiles.Count,
      w.Portals.Count, w.Chests.Count, w.Mounts.Count, w.Heroes.Count, game.Profile.Coins, game.Profile.Zcoin, game.Profile.Shards,
      dg != null ? dg.ClearedCount() : -1, dg != null ? (dg.Finished ? 1 : 0) : -1, dg != null ? Or0(dg.Depth) : -1, w.Props.Count, w.Npcs.Count);
  }
  static double Or0(double v) { return U.Truthy(v) ? v : 0; }
  static readonly string[] RowNames = { "кадр", "Math.random", "ГСЧ мира", "сцена", "x", "y", "hp", "броня", "ульта", "живых", "Σx", "Σy", "Σhp", "лут", "зон", "снарядов",
    "порталов", "сундуков", "маунтов", "героев", "монеты", "zCoin", "осколки", "зачищено", "пройден", "глубина", "объектов", "NPC" };
  static bool TokEq(JToken a, JToken b) {
    if (a.Type == JTokenType.String || b.Type == JTokenType.String) return (string)a == (string)b;
    return (double)a == (double)b;
  }

  static void Trace(JObject all, string name, TraceCfg cfg) {
    var e = (JObject)all[name];
    if (e == null) { c.Check("прогон кадров " + name, false, "нет в эталоне"); return; }
    string only = Environment.GetEnvironmentVariable("TRACE");
    if (!string.IsNullOrEmpty(only) && !name.Contains(only)) return;
    var mul = new Mulberry(4242);
    U.RandomSource = mul; U.ResetUid(5000); U.NowMs = () => TNOW;
    U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
    var ui = new TraceUi();
    var game = new Game(D, new MemoryStorage(), ui); ui.G = game;
    var rows = (JArray)e["rows"];
    int ri = 0, rowsSame = 0, f = 0; string firstBad = "", err = "";
    try {
      cfg.Setup(game);
      const double dt = 1.0 / 30;
      var B = new BotState { Quests = new List<string>(cfg.Quests) };
      for (; f < cfg.Max && B.Worlds <= cfg.Worlds; f++) {
        var w = game.World;
        if (w.Kind == "hub" && game.Profile.Quests.Active == null && B.Quests.Count > 0) { Quests.Start(game, B.Quests[0]); B.Quests.RemoveAt(0); }
        if (!w.Player.Down && w.Player.Hp < w.Player.MaxHp * 0.4) w.Player.Hp = w.Player.MaxHp;   // бот почти бессмертен
        var inp = Bot(game, B, dt, cfg);
        game.Update(dt, inp);
        w = game.World;
        if (w != B.Seen) { B.Seen = w; B.Worlds++; }
        if (f % cfg.Every == 0 || B.Worlds > cfg.Worlds || f == cfg.Max - 1) {
          var got = Row(game, mul, f);
          if (ri >= rows.Count) { firstBad = "лишняя контрольная точка, кадр " + f; break; }
          var want = (JArray)rows[ri++];
          var diff = new List<string>();
          for (int i = 0; i < want.Count; i++) if (!TokEq(want[i], got[i])) diff.Add(RowNames[i] + " C# " + got[i].ToString(Formatting.None) + " / JS " + want[i].ToString(Formatting.None));
          if (diff.Count > 0) { firstBad = "кадр " + f + ": " + string.Join("; ", diff); break; }
          rowsSame++;
        }
      }
    } catch (Exception x) { err = " ИСКЛЮЧЕНИЕ на кадре " + f + ": " + TestUtil.FirstLines(x, 4); }
    bool okSave = true; string saveMsg = ""; int evCount = 0;
    if (err == "" && firstBad == "") {
      string js = (string)e["save"], got = game.Profile.ToJson();
      if (got != js) { okSave = false; saveMsg = " сохранение: " + Diff(got, js); }
      if (f != (int)e["frames"]) { okSave = false; saveMsg += " кадров C# " + f + " / JS " + (int)e["frames"]; }
      // события мира по видам и вызовы интерфейса
      var keys = new List<string>(ui.Ev.Keys); keys.Sort(string.CompareOrdinal);
      var evs = new JArray(); foreach (var k in keys) evs.Add(new JArray(k, ui.Ev[k]));
      if (!JToken.DeepEquals(evs, e["events"])) { okSave = false; saveMsg += " события: C# " + evs.ToString(Formatting.None) + " / JS " + e["events"].ToString(Formatting.None); }
      var uiv = new JArray(string.Join(",", ui.Scenes), string.Join(",", ui.Panels), string.Join(",", ui.RunEnd), ui.Rewards, ui.Blesses, ui.Ach);
      if (!JToken.DeepEquals(uiv, e["ui"])) { okSave = false; saveMsg += " интерфейс: C# " + uiv.ToString(Formatting.None) + " / JS " + e["ui"].ToString(Formatting.None); }
      evCount = 0; foreach (var k in keys) evCount += ui.Ev[k];
    }
    c.Check("прогон кадров " + name, err == "" && firstBad == "" && ri == rows.Count && okSave, rowsSame + "/" + rows.Count + " контрольных точек, кадров " + f + ", событий " + evCount + ", наград " + ui.Rewards + ", благословений " + ui.Blesses + " " + firstBad + err + saveMsg);
    traceFrames += f; tracePoints += rowsSame;
  }
  static long traceFrames, tracePoints;
  static Action<Game> Start(string lid, LevelStartOpts so, Func<ProfileData> prof) { return (game) => { game.Profile = prof(); game.StartLevel(lid, so); }; }
  static void CheckTrace(JObject exp) {
    var all = (JObject)exp["trace"];
    Trace(all, "story 1.1 → 1.2 (обучение)", new TraceCfg { Every = 15, Max = 15000, Worlds = 2, Setup = Start("1.1", null, () => ProfFor("1.1", tutorial: true)) });
    Trace(all, "story 1.4 → 1.5 → 2.1 (босс этажа)", new TraceCfg { Every = 15, Max = 27000, Worlds = 3, Setup = Start("1.4", null, () => ProfFor("1.4")) });
    Trace(all, "story 2.3 party (мини-босс, спутники, питомец, маунт)", new TraceCfg { Every = 15, Max = 16000, Worlds = 2, Setup = Start("2.3", null, () => ProfFor("2.3", party: 2, pet: "spark", mount: "wolf")) });
    Trace(all, "story 3.5 → 4.1", new TraceCfg { Every = 15, Max = 21000, Worlds = 2, Setup = Start("3.5", null, () => ProfFor("3.5")) });
    Trace(all, "story 4.3 hardened tier 2", new TraceCfg { Every = 15, Max = 15000, Worlds = 2, Setup = Start("4.3", new LevelStartOpts { Tier = 2, Hardened = true }, () => ProfFor("4.3", tier: 2, all: true)) });
    Trace(all, "story 5.5 → Бездна", new TraceCfg { Every = 15, Max = 24000, Worlds = 2, Setup = Start("5.5", null, () => ProfFor("5.5", mount: "carpet")) });
    Trace(all, "rift", new TraceCfg { Every = 15, Max = 12000, Worlds = 1, Setup = (game) => { game.Profile = ProfFor("3.1", all: true, lvl: 25); game.StartRift(3333); } });
    Trace(all, "daily", new TraceCfg { Every = 15, Max = 12000, Worlds = 1, Setup = (game) => { game.Profile = ProfFor("2.4", all: true, lvl: 22); game.StartDaily(); } });
    Trace(all, "weekly (все условия)", new TraceCfg { Every = 15, Max = 12000, Worlds = 1, Setup = (game) => { game.Profile = ProfFor("4.2", all: true, lvl: 30); game.StartWeekly(Game.WEEKLY_MODS.ConvertAll((m) => m.Id)); } });
    Trace(all, "boss rush ×3", new TraceCfg { Every = 15, Max = 15000, Worlds = 3, Setup = (game) => { game.Profile = ProfFor("5.5", all: true); game.StartBossRush(new RushState { List = new List<string> { "1.5", "3.3", "5.2" }, Idx = 0 }); } });
    Trace(all, "abyss (благословения, глубже)", new TraceCfg { Every = 15, Max = 20000, Worlds = 2, Setup = (game) => { game.Profile = ProfFor("5.5", all: true, pet: "ember"); game.StartAbyss(new AbyssState { Depth = 1, Block = 0, Seed = 777, Bless = new OMap<double>(), BlessCount = new OMap<double>(), HpFrac = 1 }); } });
    Trace(all, "lobby (задания, ворота, маунт)", new TraceCfg { Every = 15, Max = 9000, Worlds = 99, Ride = true, Quests = new[] { "letters", "catch", "lamps", "crates" }, Setup = (game) => { game.Profile = ProfFor("3.1", mount: "boar", pet: "owl"); game.StartHub(); } });
    // каждый босс на своей арене (режим «Только боссы»: одна боевая комната и арена уровня)
    foreach (var lid in D.LevelOrder) {
      string l = lid;
      Trace(all, "arena " + l + " " + D.Levels[l].Boss.Id, new TraceCfg { Every = 30, Max = 3600, Worlds = 1, Setup = (game) => { game.Profile = ProfFor(l, all: true); game.StartBossRush(new RushState { List = new List<string> { l }, Idx = 0 }); } });
    }
  }

  // Перевод данных при загрузке — те же строки, что выдаёт SA.loadData в браузере.
  static void CheckLang(JObject exp) {
    var src = new FileDataSource();
    foreach (var kv in (JObject)exp["lang"]) {
      string lang = kv.Key; var e = (JObject)kv.Value;
      I18n.Lang = lang;
      var E = DataLoader.Load(src);
      int bad = 0, total = 0;
      Action<string, string> eq = (a, b) => { total++; if (a != b) bad++; };
      var heroes = (JArray)e["heroes"];
      for (int i = 0; i < heroes.Count; i++) { var h = E.Heroes[E.HeroOrder[i]]; eq(h.Name, (string)heroes[i][0]); eq(h.Desc, (string)heroes[i][1]); }
      foreach (JArray r in e["skills"]) { eq(E.Skills[(string)r[0]].Name, (string)r[1]); eq(E.Skills[(string)r[0]].Desc, r[2].Type == JTokenType.Null ? null : (string)r[2]); }
      foreach (JArray r in e["weapons"]) eq(E.Weapons[(string)r[0]].Name, (string)r[1]);
      foreach (JArray r in e["armor"]) eq(E.Armor[(string)r[0]].Name, (string)r[1]);
      foreach (JArray r in e["materials"]) eq(E.Materials[(string)r[0]].Name, (string)r[1]);
      foreach (JArray r in e["elements"]) eq(E.Elements[(string)r[0]].Name, (string)r[1]);
      foreach (JArray r in e["enemies"]) eq(E.Enemies[(string)r[0]].Name, (string)r[1]);
      foreach (JArray r in e["bosses"]) eq(E.Bosses[(string)r[0]].Name, (string)r[1]);
      foreach (JArray r in e["levels"]) { eq(E.Levels[(string)r[0]].Name, (string)r[1]); eq(E.Levels[(string)r[0]].FloorName, (string)r[2]); }
      foreach (JArray r in e["weather"]) { eq(E.Sys.Weather[(string)r[0]].Name, (string)r[1]); eq(E.Sys.Weather[(string)r[0]].Desc, (string)r[2]); }
      foreach (JArray r in e["quests"]) { eq(E.Sys.Quests[(string)r[0]].Name, (string)r[1]); eq(E.Sys.Quests[(string)r[0]].Desc, (string)r[2]); }
      foreach (JArray r in e["sample"]) eq(I18n.T((string)r[0]), (string)r[1]);
      c.Check("перевод " + lang + ": данные и T()", bad == 0, total + " строк, расхождений " + bad);
    }
    I18n.Lang = "ru";
    GameData.Current = D;
  }

  public static int Run() {
    string file = Path.Combine(AppContext.BaseDirectory, "parity_expected.json");
    var exp = Strict(File.ReadAllText(file));
    U.NowMs = () => NOW;
    U.ResetUid(NOW % 100000);
    D = TestUtil.LoadData();
    ProfileService.Init(D); Combat.Init(D);
    c = new Checker();
    CheckRng(exp);
    CheckCombat(exp);
    CheckProfile(exp);
    CheckNav(exp);
    CheckLang(exp);
    CheckTrace(exp);
    Console.WriteLine("прогон кадров: всего кадров " + traceFrames + ", контрольных точек " + tracePoints);
    U.RandomSource = new SystemRandomSource();
    U.NowMs = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
    U.ResetUid(-1);
    Console.WriteLine(c.Fails != 0 ? "Ошибок паритета: " + c.Fails : "Паритет с JS подтверждён (" + c.Total + " проверок)");
    return c.Fails != 0 ? 1 : 0;
  }
}

}
