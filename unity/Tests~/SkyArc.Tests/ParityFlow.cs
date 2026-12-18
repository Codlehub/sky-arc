// Паритет части «E — ход игры» с JS: эталон parity_flow.json пишет parity_flow_gen.js, выполняя настоящие src/core/*.js в node.
// Здесь те же шаги повторяются в C# (Guide, Game.ProcNavOpts / DailyInfo / WeekInfo / StartHub / StartTown, Quests, Stations, Dungeon),
// из результатов строится то же дерево JSON, и оно сравнивается с эталоном поле за полем (сохранение профиля — строка в строку).
// Ящики, ловушки, поверхности и погода — настоящие с обеих сторон (эталон снят после слияния частей).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;

namespace SkyArc.Tests {

public static class ParityFlow {
  static GameData D;
  static Game game;
  static World hubW;            // мир-стенд для функций, которым нужен только w.rng / w.level / w.npcs
  static int checks, bad, shown, tol;
  static readonly OMap<int> perSection = new OMap<int>(), badSection = new OMap<int>();
  static string section;
  const int SHOW = 30;

  // ---------- окружение: Math.random со счётчиком, часы, местное время ----------
  sealed class CountRnd : IRandomSource {
    readonly Rng r; public int Calls;
    public CountRnd(long seed) { r = new Rng(seed); }
    public double Next() { Calls++; return r.Next(); }
  }
  static CountRnd rnd = new CountRnd(1);
  static void Reseed(long seed, long uid = -1) { rnd = new CountRnd(seed); U.RandomSource = rnd; if (uid >= 0) U.ResetUid(uid); }
  static void SetTime(long now, double tz) {
    U.NowMs = () => now;
    U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.AddHours(tz);
  }

  static JObject Strict(string s) { using (var r = new JsonTextReader(new StringReader(s)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double }) return JObject.Load(r); }
  static string FindFile(string name) {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, name))) d = d.Parent;
    if (d == null) throw new Exception("Не найден " + name + " (создайте: node parity_flow_gen.js)");
    return Path.Combine(d.FullName, name);
  }

  // ---------- сравнение ----------
  static bool IsNull(JToken t) {
    if (t == null || t.Type == JTokenType.Null || t.Type == JTokenType.Undefined) return true;
    var v = t as JValue;
    if (v != null && v.Value == null) return true;
    if (v != null && v.Value is double && double.IsNaN((double)v.Value)) return true;   // JSON.stringify пишет NaN как null
    return false;
  }
  static bool IsNum(JToken t) { return t.Type == JTokenType.Integer || t.Type == JTokenType.Float; }
  static string Short(string s, int n = 200) { return s == null ? "null" : s.Length <= n ? s : s.Substring(0, n) + "…"; }
  static void Fail(string where, string what) {
    bad++;
    badSection[section] = badSection[section] + 1;
    if (shown++ < SHOW) Console.WriteLine("FAIL " + where + " — " + what);
  }
  static void Cmp(string path, JToken js, JToken cs) {
    if (IsNull(js) || IsNull(cs)) {
      checks++; perSection[section] = perSection[section] + 1;
      if (!(IsNull(js) && IsNull(cs))) Fail(path, "JS " + Short(js == null ? "—" : js.ToString(Formatting.None)) + " / C# " + Short(cs == null ? "—" : cs.ToString(Formatting.None)));
      return;
    }
    if (js.Type == JTokenType.Array || js.Type == JTokenType.Object) {
      if (cs.Type != js.Type) { checks++; perSection[section] = perSection[section] + 1; Fail(path, "вид: JS " + js.Type + " / C# " + cs.Type + " " + Short(cs.ToString(Formatting.None))); return; }
      if (js.Type == JTokenType.Array) {
        var a = (JArray)js; var b = (JArray)cs;
        if (a.Count != b.Count) { checks++; perSection[section] = perSection[section] + 1; Fail(path, "длина: JS " + a.Count + " / C# " + b.Count + "; JS " + Short(a.ToString(Formatting.None)) + " / C# " + Short(b.ToString(Formatting.None))); return; }
        for (int i = 0; i < a.Count; i++) Cmp(path + "[" + i + "]", a[i], b[i]);
        return;
      }
      var x = (JObject)js; var y = (JObject)cs;
      foreach (var pr in x.Properties()) {
        if (y.Property(pr.Name) == null) { checks++; perSection[section] = perSection[section] + 1; Fail(path + "." + pr.Name, "в C# нет поля"); continue; }
        Cmp(path + "." + pr.Name, pr.Value, y[pr.Name]);
      }
      foreach (var pr in y.Properties()) if (x.Property(pr.Name) == null) { checks++; perSection[section] = perSection[section] + 1; Fail(path + "." + pr.Name, "лишнее поле в C#"); }
      return;
    }
    checks++; perSection[section] = perSection[section] + 1;
    if (IsNum(js) || IsNum(cs)) {
      if (!(IsNum(js) && IsNum(cs))) { Fail(path, "JS " + js + " / C# " + cs); return; }
      double a = (double)js, b = (double)cs;
      if (a == b) return;
      if (Math.Abs(a - b) <= 1e-9 * Math.Max(1, Math.Abs(a))) { tol++; return; }
      Fail(path, "JS " + a.ToString("R", CultureInfo.InvariantCulture) + " / C# " + b.ToString("R", CultureInfo.InvariantCulture));
      return;
    }
    if (js.Type != cs.Type) { Fail(path, "вид: JS " + js.Type + " " + js + " / C# " + cs.Type + " " + cs); return; }
    if (js.Type == JTokenType.String) { if ((string)js != (string)cs) Fail(path, "JS «" + Short((string)js) + "» / C# «" + Short((string)cs) + "»"); return; }
    if (js.Type == JTokenType.Boolean) { if ((bool)js != (bool)cs) Fail(path, "JS " + js + " / C# " + cs); return; }
    if (!JToken.DeepEquals(js, cs)) Fail(path, "JS " + js + " / C# " + cs);
  }
  // Сохранение профиля: строка JSON целиком.
  static void CmpP(string path, string js, ProfileData p) {
    checks++; perSection[section] = perSection[section] + 1;
    string got = p.ToJson();
    if (got == js) return;
    int i = 0;
    while (i < got.Length && i < js.Length && got[i] == js[i]) i++;
    int st = Math.Max(0, i - 60);
    Fail(path, "сохранение расходится с " + i + ": JS…" + js.Substring(st, Math.Min(160, js.Length - st)) + " / C#…" + got.Substring(st, Math.Min(160, got.Length - st)));
  }

  // ---------- построение значений ----------
  static JToken Js(string s) { return s == null ? (JToken)JValue.CreateNull() : new JValue(s); }
  static JToken Num(double v) { return double.IsNaN(v) ? (JToken)JValue.CreateNull() : new JValue(v); }
  static double Or0(double v) { return U.Truthy(v) ? v : 0; }
  static string NE(string s) { return string.IsNullOrEmpty(s) ? null : s; }
  static JArray Arr<T>(IEnumerable<T> list, Func<T, JToken> f) { var a = new JArray(); if (list != null) foreach (var x in list) a.Add(f(x)); return a; }
  static JToken StrArr(IEnumerable<string> list) { if (list == null) return JValue.CreateNull(); return Arr(list, (s) => Js(s)); }
  static JToken Pt(double[] p) { return p == null ? (JToken)JValue.CreateNull() : new JArray(Num(p[0]), Num(p[1])); }
  static JToken NumArr(double[] p) { if (p == null) return JValue.CreateNull(); var a = new JArray(); foreach (var v in p) a.Add(Num(v)); return a; }

  static JToken RollV(WeaponRoll r) {
    if (r == null) return JValue.CreateNull();
    return new JObject { ["arch"] = Js(NE(r.Arch)), ["extras"] = Arr(r.Extras, (e) => new JArray(Js(e.K), Num(e.V))) };
  }
  static WeaponRoll RollOf(JToken t) {
    if (IsNull(t)) return null;
    var r = new WeaponRoll { Arch = IsNull(t["arch"]) ? null : (string)t["arch"] };
    foreach (var e in (JArray)t["extras"]) r.Extras.Add(new ExtraRoll { K = (string)e[0], V = (double)e[1] });
    return r;
  }
  static JToken StockV(StockItem it) {
    return new JObject { ["kind"] = it.Kind, ["id"] = it.Id, ["roll"] = RollV(it.Roll), ["n"] = Or0(it.N), ["price"] = Num(it.Price), ["sold"] = it.Sold };
  }
  static JToken NpcV(Npc n) {
    return new JObject {
      ["id"] = n.Id, ["name"] = Js(n.Name), ["role"] = Js(n.Role), ["sprite"] = Js(NE(n.Sprite)), ["action"] = Js(NE(n.Action)), ["x"] = Num(n.X), ["y"] = Num(n.Y), ["dir"] = Js(NE(n.Dir)), ["filter"] = Js(NE(n.Filter)),
      ["mark"] = n.Mark, ["reach"] = Or0(n.Reach), ["crystal"] = n.Crystal, ["body"] = n.HasBody, ["altar"] = n.Altar, ["station"] = Js(NE(n.Station)), ["event"] = Js(NE(n.Event)),
      ["door"] = n.Door, ["to"] = Js(NE(n.To)), ["plot"] = n.Plot, ["heroId"] = Js(NE(n.HeroId)), ["pedestal"] = n.Pedestal, ["locked"] = n.Locked, ["h"] = Or0(n.H),
      ["stock"] = n.Stock != null ? (JToken)Arr(n.Stock, StockV) : JValue.CreateNull(), ["title"] = Js(NE(n.Title)), ["sub"] = Js(NE(n.Sub)), ["heat"] = Or0(n.Heat), ["held"] = Js(NE(n.Held)), ["slot"] = n.Slot,
      ["price"] = Or0(n.Price), ["used"] = n.Used, ["spins"] = Or0(n.Spins), ["offers"] = StrArr(n.Offers), ["lvl"] = Or0(n.Lvl), ["room"] = Js(NE(n.Room)),
    };
  }
  static JToken ChestV(Chest c) {
    return new JObject { ["x"] = Num(c.X), ["y"] = Num(c.Y), ["stash"] = c.Stash, ["rare"] = c.Rare, ["secret"] = c.Secret, ["opened"] = c.Opened,
      ["contents"] = Arr(c.Contents, (i) => new JArray(Js(i.Kind), Js(NE(i.Id)), Or0(i.N))) };
  }
  static JToken LootV(Loot l) { return new JObject { ["kind"] = l.Kind, ["id"] = Js(NE(l.Id)), ["n"] = Num(l.N), ["x"] = Num(l.X), ["y"] = Num(l.Y), ["roll"] = RollV(l.Roll) }; }
  static JToken PortalV(Portal o) {
    return new JObject { ["x"] = Num(o.X), ["y"] = Num(o.Y), ["label"] = Js(o.Label), ["next"] = Js(NE(o.Next)), ["nextTrue"] = o.NextTrue, ["home"] = o.Home, ["run"] = o.Run, ["abyss"] = o.Abyss,
      ["rush"] = o.Rush, ["deeper"] = o.Deeper, ["color"] = Js(NE(o.Color)) };
  }
  // В JS bed есть только у грядки, n — у письма и фонаря.
  static JToken PropV(Prop o) {
    return new JObject { ["type"] = o.Type, ["icon"] = Js(NE(o.Icon)), ["label"] = Js(NE(o.Label)), ["x"] = Num(o.X), ["y"] = Num(o.Y), ["hold"] = Or0(o.Hold), ["holdT"] = Or0(o.HoldT),
      ["bed"] = o.Type == "bed" ? o.Bed : -1, ["n"] = o.Type == "letter" || o.Type == "lamp" ? o.N : -1, ["auto"] = Or0(o.Auto), ["wander"] = o.Wander.HasValue ? Num(o.Wander.Value) : JValue.CreateNull(),
      ["quest"] = Js(NE(o.Quest)) };
  }
  static JToken OptV(RewardOption o) {
    return new JObject { ["kind"] = o.Kind, ["id"] = o.Id, ["note"] = Js(NE(o.Note)), ["n"] = Or0(o.N), ["coins"] = Or0(o.Coins), ["roll"] = RollV(o.Roll) };
  }
  static JToken EvV(GameEvent e) {
    JToken level = JValue.CreateNull(), options = JValue.CreateNull();
    if (e.Type == "levelUp") level = Num(e.LevelUp);
    else if (e.Type == "reward") level = e.Level.Id;
    if (e.Type == "blessing") options = Arr(e.Blessings, (b) => Js(b.Id));
    else if (e.Type == "reward") options = Arr(e.Options, OptV);
    return new JObject {
      ["type"] = e.Type, ["text"] = Js(e.Text), ["sub"] = Js(NE(e.Sub)), ["name"] = Js(NE(e.Name)), ["kind"] = Js(NE(e.Kind)), ["x"] = Or0(e.X), ["y"] = Or0(e.Y), ["color"] = Js(NE(e.Color)), ["big"] = e.Big,
      ["bossFlag"] = e.Type == "banner" && e.BossFlag, ["room"] = Js(e.Room != null ? e.Room.Id : null), ["power"] = Or0(e.Power), ["first"] = e.First,
      ["depth"] = e.Type == "blessing" ? Or0(e.Depth) : 0, ["level"] = level, ["options"] = options,
    };
  }
  static JArray TakeEvents(World w) { var a = Arr(w.Events, EvV); w.Events.Clear(); return a; }

  static ProfileData Prof(JToken s) { return ProfileData.FromJObject(Strict((string)s)); }
  static List<string> StrList(JToken t) { if (IsNull(t)) return null; var l = new List<string>(); foreach (var x in (JArray)t) l.Add((string)x); return l; }

  // =====================================================================================================
  public static int Run() {
    D = TestUtil.LoadData();
    var oldNow = U.NowMs; var oldRnd = U.RandomSource; var oldLocal = U.LocalTime;
    var root = JObject.Parse(File.ReadAllText(FindFile("parity_flow.json")), new JsonLoadSettings());
    root = Strict(root.ToString(Formatting.None));
    long now0 = (long)(double)root["now0"];
    try {
      SetTime(now0, 0); Reseed(1, 1000);
      game = new Game(D, new MemoryStorage(), new StubUi());
      hubW = new World(new WorldOpts { Data = D, Profile = ProfileService.Fresh(), Nav = new NavGrid(ProcGen.Lobby(null)), Kind = "hub" });
      var S = (JObject)root["sections"];
      Section("guide", () => RunGuide((JArray)S["guide"]));
      Section("procnav", () => RunProcNav((JArray)S["procnav"]));
      Section("dates", () => RunDates((JArray)S["dates"]));
      Section("hub", () => RunHub((JArray)S["hub"]));
      Section("quests", () => RunQuests((JArray)S["quests"], now0));
      Section("stations", () => RunStations((JArray)S["stations"]));
      Section("dungeon", () => RunDungeon((JArray)S["dungeon"], now0));
      Section("game", () => RunGame((JArray)S["game"], now0));
    } finally { U.NowMs = oldNow; U.RandomSource = oldRnd; U.LocalTime = oldLocal; }
    foreach (var k in perSection.KeysCopy()) Console.WriteLine("  " + k + ": сравнений " + perSection[k] + ", расхождений " + badSection[k]);
    Console.WriteLine((bad == 0 ? "OK   " : "FAIL ") + "паритет хода игры: сравнений " + checks + ", расхождений " + bad + (tol > 0 ? ", в пределах 1e-9: " + tol : ""));
    return bad == 0 ? 0 : 1;
  }
  static void Section(string name, Action a) {
    section = name; perSection[name] = 0; badSection[name] = 0;
    try { a(); } catch (Exception e) { Fail(name, "исключение: " + TestUtil.FirstLines(e, 6)); }
  }

  // ---------- guide ----------
  static readonly List<Npc> GuideNpcs = new List<Npc> {
    new Npc { Id = "grocer" }, new Npc { Id = "board" }, new Npc { Id = "townDoor" }, new Npc { Id = "altar" }, new Npc { Id = "luck" }, new Npc { Id = "fest" }, new Npc { Id = "stable" }, new Npc { Id = "quest" },
    new Npc { Id = "hero_fox", HeroId = "fox" }, new Npc { Id = "plot0", Plot = 0 }, new Npc { Id = "plot4", Plot = 4 }, new Npc { Id = "merchant" }, new Npc { Id = "crystal" }, new Npc { Id = "lobbyDoor" }, new Npc { Id = "kennel" },
  };
  static void SetPath(JObject o, JArray keys, JToken v) {
    JObject x = o;
    for (int i = 0; i < keys.Count - 1; i++) {
      string k = (string)keys[i];
      if (x[k] == null || x[k].Type != JTokenType.Object) x[k] = new JObject();
      x = (JObject)x[k];
    }
    string last = (string)keys[keys.Count - 1];
    if (v is JObject && ((JObject)v)["$del"] != null) x.Remove(last); else x[last] = v.DeepClone();
  }
  static void RunGuide(JArray cases) {
    var ids = new List<string>();
    foreach (var f in Guide.FEATURES) ids.Add(f.Id);
    ids.Add("base"); ids.Add("nope");
    foreach (JObject c in cases) {
      string name = (string)c["name"];
      if (name == "meta") {
        Cmp("guide.meta.features", c["features"], Arr(Guide.FEATURES, (f) => new JArray(f.Id, f.Name, f.Hint)));
        Cmp("guide.meta.steps", c["steps"], Arr(Guide.STEPS, (s) => new JArray(s.Id, Js(s.Btn), s.Seq, s.Text[0], s.Text[1])));
        continue;
      }
      var p = Prof(c["p0"]);
      int k = 0;
      foreach (JObject st in (JArray)c["steps"]) {
        string where = "guide «" + name + "» шаг " + k++, op = (string)st["op"];
        if (op == "patch") {
          var o = p.ToJObject();
          foreach (JArray pair in (JArray)st["pairs"]) SetPath(o, (JArray)pair[0], pair[1]);
          p = ProfileData.FromJObject(Strict(o.ToString(Formatting.None)));
        } else if (op == "probe") {
          var r = (JObject)st["r"];
          var open = Arr(ids, (id) => new JValue(Guide.Open(p, id)));
          var list = Arr(Guide.OpenList(p), (f) => Js(f.Id));
          var sync = Arr(Guide.Sync(p), (f) => Js(f.Id));
          var npc = Arr(GuideNpcs, (n) => new JArray(Guide.NpcFeature(n), Guide.NpcOpen(p, n)));
          var steps = Arr(Guide.STEPS, (s) => new JValue(Guide.StepDone(p, s.Id)));
          var got = new JObject { ["open"] = open, ["list"] = list, ["sync"] = sync, ["npc"] = npc, ["steps"] = steps, ["basics"] = Guide.BasicsDone(p), ["active"] = Guide.Active(p), ["caps"] = Guide.Caps(p) };
          foreach (var key in new[] { "open", "list", "sync", "npc", "steps", "basics", "active", "caps" }) Cmp(where + "." + key, r[key], got[key]);
          CmpP(where + ".p", (string)r["p"], p);
        } else if (op == "finish") { Guide.Finish(p, (string)st["id"]); CmpP(where + " finish", (string)st["p"], p); }
        else if (op == "skip") { Guide.Skip(p); CmpP(where + " skip", (string)st["p"], p); }
      }
    }
  }

  // ---------- procnav ----------
  static LevelDef LevelFor(JObject c) {
    string lid = (string)c["lid"];
    LevelDef L = D.Levels[lid] != null ? D.Levels[lid].Clone() : new LevelDef { Id = lid };
    L.Floor = (double)c["floor"];
    if (IsNull(c["rooms"])) L.Rooms = null;
    else { int n = (int)(double)c["rooms"]; L.Rooms = new List<string>(); for (int i = 0; i < n; i++) L.Rooms.Add("r" + i); }
    return L;
  }
  static void RunProcNav(JArray cases) {
    int k = 0;
    foreach (JObject c in cases) {
      var L = LevelFor(c);
      var o = new EnterOpts { Mode = (string)c["mode"], StashRooms = StrList(c["stash"]), BaseLevelId = IsNull(c["base"]) ? null : (string)c["base"] };
      var r = game.ProcNavOpts(L, o, (long)(double)c["seed"]);
      var got = new JObject { ["seed"] = r.Seed, ["combat"] = r.Combat, ["specials"] = StrArr(r.Specials), ["floor"] = r.Floor, ["level"] = r.Level };
      Cmp("procnav #" + k++ + " [" + c["lid"] + " " + c["mode"] + " seed=" + c["seed"] + "]", c["out"], got);
    }
  }

  // ---------- dates ----------
  static void RunDates(JArray cases) {
    int k = 0;
    foreach (JObject c in cases) {
      if (c["meta"] != null) {
        Cmp("dates.meta.daily", c["dmods"][0], Arr(Game.DAILY_MODS, (m) => Js(m.Id)));
        Cmp("dates.meta.weekly", c["wmods"], Arr(Game.WEEKLY_MODS, (m) => new JArray(m.Id, m.Name, m.Desc, m.Pct)));
        continue;
      }
      long now = (long)(double)c["now"]; double tz = (double)c["tz"];
      SetTime(now, tz);
      var di = game.DailyInfo(); var wi = game.WeekInfo();
      var got = new JObject { ["daily"] = new JObject { ["key"] = di.Key, ["seed"] = di.Seed, ["mods"] = Arr(di.Mods, (m) => Js(m.Id)) }, ["week"] = new JObject { ["key"] = wi.Key, ["seed"] = wi.Seed } };
      Cmp("dates #" + k++ + " [" + DateTimeOffset.FromUnixTimeMilliseconds(now).ToString("u") + " tz=" + tz + "]", new JObject { ["daily"] = c["daily"], ["week"] = c["week"] }, got);
    }
  }

  // ---------- hub ----------
  static JObject HubView(World w) {
    return new JObject {
      ["kind"] = w.Kind, ["hubScene"] = Js(NE(w.HubScene)), ["season"] = Js(w.Season != null ? w.Season.Id : null), ["player"] = new JArray(w.Player.X, w.Player.Y), ["face"] = w.Player.Face, ["dir"] = Js(w.Player.Dir),
      ["npcs"] = Arr(w.Npcs, NpcV), ["props"] = Arr(w.Props, PropV), ["timers"] = w.Timers.Count, ["carry"] = w.Player.Carry,
    };
  }
  static void RunHub(JArray cases) {
    foreach (JObject c in cases) {
      SetTime((long)(double)c["now"], (double)c["tz"]);
      var p = Prof(c["p0"]);
      game.Profile = p; game.FestShown = false;
      string how = (string)c["how"];
      if (how == "town") game.StartTown(); else game.StartHub(how == "fromTown" ? "town" : null);
      var w = game.World;
      var got = HubView(w); got["scene"] = game.Scene; got["events"] = TakeEvents(w);
      var want = (JObject)c["out"]; string pj = (string)want["p"];
      var want2 = (JObject)want.DeepClone(); want2.Remove("p");
      Cmp("hub «" + c["name"] + "»", want2, got);
      CmpP("hub «" + c["name"] + "».p", pj, p);
    }
  }

  // ---------- quests ----------
  static JToken TargetV(QuestTarget t) {
    return new JObject { ["scene"] = t.Scene, ["point"] = t.Point, ["dx"] = t.Dx, ["dy"] = t.Dy, ["type"] = t.Type, ["icon"] = t.Icon, ["label"] = t.Label, ["hold"] = Or0(t.Hold), ["bed"] = t.Bed, ["n"] = t.N,
      ["auto"] = Or0(t.Auto), ["wander"] = t.Wander.HasValue ? Num(t.Wander.Value) : JValue.CreateNull() };
  }
  static JToken ActiveJ(ProfileData p) { var q = (JObject)p.ToJObject()["quests"]; return q["active"] ?? JValue.CreateNull(); }
  static void RunQuests(JArray parts, long now0) {
    foreach (JObject part in parts) {
      string kind = (string)part["part"];
      if (kind == "state") {
        var ids = StrList(part["ids"]); int k = 0;
        foreach (JObject c in (JArray)part["cases"]) {
          string where = "quests.state #" + k++;
          SetTime((long)(double)c["now"], 0);
          var p = Prof(c["p0"]);
          var before = Arr(ids, (id) => Js(Quests.State(p, id)));
          Quests.Refresh(p);
          var after = Arr(ids, (id) => Js(Quests.State(p, id)));
          Cmp(where + ".before", c["before"], before); Cmp(where + ".after", c["after"], after); CmpP(where + ".p", (string)c["p"], p);
        }
        SetTime(now0, 0);
      } else if (kind == "targets") {
        int k = 0;
        foreach (JObject c in (JArray)part["cases"]) {
          string where = "quests.targets #" + k++ + " " + Short(c["a"].ToString(Formatting.None), 60);
          var p = Prof(c["p0"]);
          var oldKind = hubW.Kind; var oldScene = hubW.HubScene; var oldNpcs = hubW.Npcs;
          var rows = new JArray();
          foreach (JObject row in (JArray)c["rows"]) {
            hubW.Kind = (string)row["kind"]; hubW.HubScene = IsNull(row["hubScene"]) ? null : (string)row["hubScene"];
            hubW.Npcs = (bool)row["door"] ? new List<Npc> { new Npc { Id = "x" }, new Npc { Id = "townDoor", Door = true } } : new List<Npc> { new Npc { Id = "x" } };
            var t = Quests.Targets(hubW, p);
            rows.Add(new JObject { ["kind"] = row["kind"], ["hubScene"] = row["hubScene"], ["door"] = row["door"], ["here"] = Arr(t.Here, TargetV), ["other"] = Arr(t.Other, TargetV) });
          }
          hubW.Kind = oldKind; hubW.HubScene = oldScene; hubW.Npcs = oldNpcs;
          Cmp(where + ".rows", c["rows"], rows);
          Cmp(where + ".text", c["text"], Quests.ProgressText(p));
          Cmp(where + ".turn", c["turn"], Quests.CanTurnIn(p));
        }
      } else if (kind == "play") {
        int k = 0;
        foreach (JObject c in (JArray)part["cases"]) RunPlay("quests.play #" + k++ + " " + c["qid"], c);
      } else if (kind == "lesson") {
        foreach (JObject c in (JArray)part["cases"]) {
          int n = (int)(double)c["n"]; long seed = (long)(double)c["seed"];
          Reseed(seed);
          var qs = Quests.LessonQuestions(D, n);
          string where = "quests.lesson n=" + n + " seed=" + seed;
          Cmp(where, c["qs"], Arr(qs, (q) => new JArray(q.Target, q.Right, StrArr(q.Options))));
          Cmp(where + ".calls", c["calls"], rnd.Calls);
        }
      }
    }
  }
  static void RunPlay(string where, JObject c) {
    string qid = (string)c["qid"]; long seed = (long)(double)c["seed"];
    var want = (JArray)c["steps"];
    var got = new JArray();
    if (qid == "once") {
      Reseed(77, 4000);
      var p = Prof(c["p0"]); game.Profile = p; game.StartHub(); TakeEvents(game.World);
      Action<string, JObject> snap = (what, extra) => {
        var w = game.World;
        var o = new JObject { ["what"] = what, ["props"] = Arr(w.Props, PropV), ["text"] = Quests.ProgressText(p), ["turn"] = Quests.CanTurnIn(p), ["active"] = ActiveJ(p), ["events"] = TakeEvents(w), ["p"] = p.ToJson() };
        if (extra != null) foreach (var pr in extra.Properties()) o[pr.Name] = pr.Value;
        got.Add(o);
      };
      snap("start grove", new JObject { ["err"] = Js(Quests.Start(game, "q_grove")) });
      snap("turn early", new JObject { ["err"] = Js(Quests.TurnIn(game)) });
      ProfileService.AddItem(p, "pet_food", 4);
      snap("food", null);
      snap("turn", new JObject { ["err"] = Js(Quests.TurnIn(game)) });
      snap("grove again", new JObject { ["err"] = Js(Quests.Start(game, "q_grove")) });
      snap("start moon", new JObject { ["err"] = Js(Quests.Start(game, "q_moon")) });
      var w0 = game.World;
      var wounded = new Prop { Type = "wounded", Icon = "🦊", Label = "x", X = w0.Player.X, Y = w0.Player.Y, Hold = 1.5, HoldT = 0 };
      w0.Props.Add(wounded);
      Quests.OnProp(game, w0, wounded); snap("wounded", null);
      Quests.OnProp(game, w0, new Prop { Type = "crate", Quest = "q_moon", X = 0, Y = 0 }); snap("alien prop", null);
      snap("turn moon", new JObject { ["err"] = Js(Quests.TurnIn(game)) });
      CmpSteps(where, want, got);
      CmpP(where + ".p", (string)c["p"], p);
      return;
    }
    Reseed(seed, 3000 + seed);
    var pr = Prof(c["p0"]); game.Profile = pr; game.FestShown = false;
    game.StartHub();
    Action<string, JObject> sn = (what, extra) => {
      var w = game.World;
      var o = new JObject { ["what"] = what, ["scene"] = Js(NE(w.HubScene)), ["props"] = Arr(w.Props, PropV), ["text"] = Quests.ProgressText(pr), ["turn"] = Quests.CanTurnIn(pr), ["active"] = ActiveJ(pr),
        ["carry"] = w.Player.Carry, ["lampT"] = Or0(w.LampT), ["events"] = TakeEvents(w), ["calls"] = rnd.Calls };
      if (extra != null) foreach (var x in extra.Properties()) o[x.Name] = x.Value;
      got.Add(o);
    };
    // какие ветки сценария включены — по шагам эталона (again / abandonAt)
    bool again = false; int abandonAt = -1;
    foreach (JObject s in want) { if ((string)s["what"] == "again") again = true; if ((string)s["what"] == "abandon") abandonAt = 2; }
    TakeEvents(game.World);
    string err = Quests.Start(game, qid);
    sn("start", new JObject { ["err"] = Js(err) });
    if (again) sn("again", new JObject { ["err"] = Js(Quests.Start(game, qid)) });
    int guard = 0; bool lampsTried = false, critTried = false, aband = false;
    while (pr.Quests.Active != null && guard++ < 60) {
      var cw = game.World;
      if (qid == "catch" && !critTried && cw.Props.Exists((x) => x.Type == "critter")) {
        critTried = true;
        var pos = new JArray();
        for (int i = 0; i < 8; i++) {
          var c0 = cw.Props.Find((x) => x.Type == "critter");
          if (i == 3) { cw.Player.X = c0.X + 40; cw.Player.Y = c0.Y; }
          Quests.Update(game, cw, 0.25 + i * 0.1);
          pos.Add(Arr(cw.Props.FindAll((x) => x.Type == "critter"), (x) => new JArray(Num(x.X), Num(x.Y), x.Wander.HasValue ? Num(x.Wander.Value) : JValue.CreateNull(), Or0(x.DirAngle), Or0(x.R))));
        }
        sn("critters", new JObject { ["pos"] = pos });
      }
      var o = cw.Props.Find((x) => !string.IsNullOrEmpty(x.Quest));
      if (o == null) {
        var tg = Quests.Targets(cw, pr);
        if (tg.Other.Count > 0) { game.GoScene(tg.Other[0].Scene); sn("go", null); continue; }
        sn("none", null); break;
      }
      if (abandonAt >= 0 && guard == abandonAt && !aband) { aband = true; Quests.Abandon(game); sn("abandon", null); break; }
      cw.Player.X = o.X; cw.Player.Y = o.Y;
      Quests.OnProp(game, cw, o);
      sn("prop " + o.Type, null);
      if (qid == "lamps" && !lampsTried && pr.Quests.Active != null && cw.LampT > 0) {
        lampsTried = true;
        cw.LampT = 0.05; Quests.Update(game, cw, 0.1);
        sn("lamps timeout", null);
      }
    }
    if (again) sn("done again", new JObject { ["err"] = Js(Quests.Start(game, qid)) });
    CmpSteps(where, want, got);
    CmpP(where + ".p", (string)c["p"], pr);
  }
  static void CmpSteps(string where, JArray want, JArray got) {
    int n = Math.Min(want.Count, got.Count);
    for (int i = 0; i < n; i++) {
      var a = (JObject)want[i]; var b = (JObject)got[i];
      string w = where + " шаг " + i + " (" + a["what"] + ")";
      foreach (var pr in a.Properties()) {
        if (pr.Name == "p") { checks++; perSection[section] = perSection[section] + 1; if ((string)pr.Value != (string)b["p"]) Fail(w + ".p", "сохранение расходится"); continue; }
        if (pr.Name == "active") { Cmp(w + ".active", IsNull(pr.Value) || (string)pr.Value == "null" ? JValue.CreateNull() : (JToken)Strict("{\"a\":" + (string)pr.Value + "}")["a"], b["active"]); continue; }
        Cmp(w + "." + pr.Name, pr.Value, b[pr.Name]);
      }
    }
    checks++; perSection[section] = perSection[section] + 1;
    if (want.Count != got.Count) Fail(where, "число шагов: JS " + want.Count + " / C# " + got.Count);
  }

  // ---------- stations ----------
  static Dungeon FakeDungeon(World w) {
    var dg = (Dungeon)RuntimeHelpers.GetUninitializedObject(typeof(Dungeon));
    typeof(Dungeon).GetField("W").SetValue(dg, w);
    return dg;
  }
  static JToken UgV(UpgradeInfo u) {
    return new JObject { ["err"] = Js(u.Err), ["same"] = u.Same, ["plus"] = Or0(u.Plus), ["floor"] = Or0(u.Floor), ["rarity"] = Js(NE(u.Rarity)), ["temp"] = u.Temp };
  }
  static void RunStations(JArray parts) {
    foreach (JObject part in parts) {
      string kind = (string)part["part"];
      var cases = (JArray)part["cases"];
      int k = 0;
      foreach (JObject c in cases) {
        string where = "stations." + kind + " #" + k++;
        switch (kind) {
          case "pick": {
            var rng = new Rng((long)(double)c["seed"]);
            string id = Stations.PickWeapon(rng, (double)c["floor"], (string)c["rar"]);
            Cmp(where + " [" + c["floor"] + " " + c["rar"] + "]", new JArray(c["id"], c["next"]), new JArray(Js(id), rng.Next()));
            break;
          }
          case "vending": {
            hubW.Rng = new Rng((long)(double)c["seed"]);
            var st = Stations.VendingStock(hubW, (double)c["floor"]);
            Cmp(where + ".stock", c["stock"], Arr(st, StockV)); Cmp(where + ".next", c["next"], hubW.Rng.Next());
            break;
          }
          case "setup": RunSetup(where, c); break;
          case "buy": {
            var p = Prof(c["p0"]);
            var st = new Npc { Stock = new List<StockItem>() };
            foreach (JObject it in (JArray)c["stock"]) st.Stock.Add(new StockItem { Kind = (string)it["kind"], Id = (string)it["id"], Roll = RollOf(it["roll"]), N = (double)it["n"], Price = (double)it["price"], Sold = (bool)it["sold"] });
            Reseed((long)(double)c["seed"], (long)(double)c["uid"]);
            int j = 0;
            foreach (JObject r in (JArray)c["res"]) {
              int idx = (int)(double)r["idx"];
              string res = Stations.Buy(p, st, idx, null);
              Cmp(where + " покупка " + j + " idx=" + idx, new JArray(r["r"], r["sold"], r["coins"]), new JArray(Js(res), Arr(st.Stock, (x) => new JValue(x.Sold)), p.Coins));
              CmpP(where + " покупка " + j++ + ".p", (string)r["p"], p);
            }
            break;
          }
          case "forge": RunForge(where, c, k - 1); break;
          case "luck": {
            var p = Prof(c["p0"]);
            Reseed((long)(double)c["rseed"], (long)(double)c["uid"]);
            var rr = new Rng((long)(double)c["seed"]); bool math = (bool)c["mathRandom"];
            int j = 0;
            foreach (JObject r in (JArray)c["res"]) {
              var x = Stations.LuckSpin(p, math ? null : (Func<double>)rr.Next);
              var got = new JObject { ["err"] = Js(x.Err), ["out"] = x.Out != null ? (JToken)Arr(x.Out, (o) => new JArray(o.Id, o.N)) : JValue.CreateNull(), ["sym"] = x.Sym != null ? (JToken)StrArr(x.Sym) : JValue.CreateNull(),
                ["tier"] = Js(x.Tier), ["calls"] = rnd.Calls };
              var w2 = (JObject)r.DeepClone(); w2.Remove("p");
              Cmp(where + " попытка " + j, w2, got);
              CmpP(where + " попытка " + j++ + ".p", (string)r["p"], p);
            }
            Cmp(where + ".next", c["next"], rr.Next());
            if (k == 1) Cmp("stations.luck.price", part["price"], Stations.LUCK_PRICE);
            break;
          }
          case "event": RunEvent(where, c); break;
        }
      }
    }
  }
  static void RunSetup(string where, JObject c) {
    string lid = (string)c["lid"]; var L = D.Levels[lid];
    var nav = new NavGrid(ProcGen.Dungeon(new ProcDungeonOpts { Seed = (long)(double)c["seed"], Combat = (int)(double)c["combat"], Specials = StrList(c["specials"]), Floor = (int)L.Floor, Level = lid }));
    var oldL = hubW.Level; var oldH = hubW.Heroes;
    hubW.Level = L; hubW.Npcs = new List<Npc>(); hubW.Chests = new List<Chest>(); hubW.Rng = new Rng((long)(double)c["rseed"]);
    hubW.Heroes = new List<Hero>(); foreach (var id in StrList(c["heroes"])) hubW.Heroes.Add(new Hero { Id = id });
    try {
      Stations.Setup(hubW, FakeDungeon(hubW), nav);
      Cmp(where + " [" + lid + " seed=" + c["seed"] + "].npcs", c["npcs"], Arr(hubW.Npcs, NpcV));
      Cmp(where + ".chests", c["chests"], Arr(hubW.Chests, ChestV));
      Cmp(where + ".next", c["next"], hubW.Rng.Next());
    } finally { hubW.Level = oldL; hubW.Heroes = oldH; hubW.Npcs = new List<Npc>(); hubW.Chests = new List<Chest>(); }
  }
  static void RunForge(string where, JObject c, int ci) {
    var p = Prof(c["p0"]);
    Reseed((long)(double)c["seed0"], (long)(double)c["uid0"]);
    var st = new Npc();
    var want = (JArray)c["res"]; int j = 0;
    Action<string, JToken> rec = (op, r) => {
      if (j >= want.Count) { Fail(where, "лишний шаг " + op); return; }
      var w = (JObject)want[j]; string at = where + " шаг " + j++ + " " + op;
      Cmp(at + ".op", w["op"], op);
      Cmp(at + ".r", w["r"], r ?? JValue.CreateNull());
      Cmp(at + ".st", w["st"], new JArray(Js(NE(st.Held)), st.Slot, st.Used));
      CmpP(at + ".p", (string)w["p"], p);
      Cmp(at + ".calls", w["calls"], rnd.Calls);
    };
    rec("meltable", Arr(Stations.Meltable(p), (i) => Js(i.Uid)));
    rec("gain", Arr(p.Items.FindAll((i) => D.Weapons[i.Id] != null), (i) => { var g = Stations.MeltGain(i); return new JArray(Js(g.Mat), g.N, g.Coins); }));
    rec("load", Js(Stations.Load(p, st)));
    rec("load2", Js(Stations.Load(p, st)));
    rec("info", UgV(Stations.UpgradeInfo(p, st)));
    if (ci % 3 == 0) { Stations.Unload(p, st); rec("unload", null); rec("load3", Js(Stations.Load(p, st))); }
    if (ci % 2 == 0) { var m = Stations.Melt(p, st); rec("melt", m.Err != null ? new JObject { ["err"] = m.Err } : new JObject { ["gain"] = new JArray(Js(m.Gain.Mat), m.Gain.N, m.Gain.Coins) }); }
    else { var u = Stations.Upgrade(p, st, ci % 4 == 1 ? new Rng(ci) : null); rec("upgrade", u.Err != null ? new JObject { ["err"] = u.Err } : new JObject { ["id"] = u.Id, ["uid"] = u.Inst.Uid }); }
    rec("load after", Js(Stations.Load(p, st)));
    var ws = p.Items.FindAll((i) => D.Weapons[i.Id] != null).ConvertAll((i) => i.Uid);
    Func<int, string> at_ = (i) => i >= 0 && i < ws.Count ? ws[i] : null;
    var pairs = new List<string[]> { new[] { at_(0), at_(1) }, new[] { at_(2), at_(4) }, new[] { at_(1), at_(2) }, new[] { at_(3), at_(4) }, new[] { at_(0) }, new[] { "nope", at_(1) }, new[] { at_(ws.Count - 1), at_(ws.Count - 2) } };
    foreach (var pair in pairs) {
      var l = new List<string>(); foreach (var x in pair) if (x != null) l.Add(x);
      rec("fuseInfo", UgV(Stations.FuseInfo(p, l)));
      var f = Stations.Fuse(p, l, ci % 2 != 0 ? new Rng(ci + 5) : null);
      rec("fuse", f.Err != null ? new JObject { ["err"] = f.Err } : new JObject { ["id"] = f.Id, ["uid"] = Js(f.Inst != null ? f.Inst.Uid : null) });
    }
    if (j != want.Count) Fail(where, "число шагов: JS " + want.Count + " / C# " + j);
  }
  static void RunEvent(string where, JObject c) {
    string lid = (string)c["lid"]; var L = D.Levels[lid];
    var nav = game.ProcNav(L, new EnterOpts { Mode = "story" }, (long)(double)c["nseed"]);
    var p = Prof(c["p0"]);
    Reseed((long)(double)c["rseed"], (long)(double)c["uid"]);
    var w = new World(new WorldOpts { Data = D, Profile = p, Nav = nav, Kind = "dungeon", Level = L, Spawn = nav.Start, Party = new List<string>(), Seed = (long)(double)c["wseed0"] });
    w.Rng = new Rng((long)(double)c["wseed"]);
    string ev = (string)c["ev"];
    var st = new Npc { Id = "event", Event = ev, X = (double)c["st"]["x"], Y = (double)c["st"]["y"], Price = (double)c["st"]["price"], Used = false, Spins = 0 };
    int lootAt = 0, k = 0;
    double[] hp = { 700, 200, 260, 1000 };
    foreach (JObject r in (JArray)c["res"]) {
      string act = (string)r["act"];
      w.Player.MaxHp = 1000; w.Player.Hp = hp[k % 4]; w.Player.Status.Curse = 0;
      if (ev == "fortune" && k == 1) st.Used = false;
      var x = Stations.EventAct(w, st, act);
      var got = new JObject { ["act"] = act, ["text"] = x.Text, ["bless"] = Js(x.Bless), ["reels"] = x.Reels != null ? (JToken)StrArr(x.Reels) : JValue.CreateNull(), ["next"] = Or0(x.Next), ["coins"] = p.Coins,
        ["pots"] = new JArray(Or0(p.Stacks["potion_s"]), Or0(p.Stacks["potion_l"])), ["used"] = st.Used, ["spins"] = st.Spins, ["hp"] = w.Player.Hp, ["curse"] = Or0(w.Player.Status.Curse),
        ["loot"] = Arr(w.LootList.GetRange(lootAt, w.LootList.Count - lootAt), LootV), ["events"] = TakeEvents(w) };
      lootAt = w.LootList.Count;
      Cmp(where + " [" + ev + "] шаг " + k++, r, got);
    }
  }

  // ---------- dungeon ----------
  static JToken RoomV(Room r) {
    return new JObject {
      ["id"] = r.Id, ["x"] = Num(r.X), ["y"] = Num(r.Y), ["r"] = Num(r.R), ["idx"] = r.Idx, ["waves"] = r.Waves, ["wave"] = r.Wave, ["elite"] = r.Elite, ["boss"] = r.Boss, ["cleared"] = r.Cleared, ["active"] = r.Active,
      ["free"] = r.Free, ["early"] = r.Early, ["earlyDone"] = r.EarlyDone, ["type"] = Js(NE(r.Type)), ["trial"] = r.Trial, ["rect"] = NumArr(r.Rect), ["spawning"] = r.Spawning,
      ["reg"] = r.Reg != null ? (JToken)new JArray(r.Reg.Cells.Count, r.Reg.MaxDoorDist, Arr(r.Reg.Doors, (d) => new JArray(Num(d.X), Num(d.Y), d.Cells.Count))) : JValue.CreateNull(),
    };
  }
  static JToken RsV(Room r) { return new JArray(r.Id, r.Idx, r.Waves, r.Wave, r.Elite, r.Cleared, r.Active, r.Free, r.Early, r.EarlyDone, r.Spawning); }
  static JToken MapV(DungeonMapRoom m) { return new JArray(m.Id, m.Type, m.Gx, m.Gy, NumArr(m.Rect), StrArr(m.Links), Num(m.X), Num(m.Y), m.Visited); }
  static long SealSum(Dungeon dg) { if (dg.Seal == null) return -1; long s = 0; for (int i = 0; i < dg.Seal.Length; i++) if (dg.Seal[i] != 0) s += i; return s; }
  static JToken DgV(Dungeon dg) {
    return new JObject {
      ["mode"] = dg.Mode, ["proc"] = dg.Proc, ["finale"] = dg.Finale, ["need"] = Num(dg.Need), ["depth"] = dg.Depth, ["bossIds"] = StrArr(dg.BossIds), ["recent"] = StrArr(dg.Recent),
      ["rooms"] = Arr(dg.Rooms, RoomV), ["boss"] = RoomV(dg.BossRoom), ["trials"] = dg.Trials != null ? (JToken)Arr(dg.Trials, RoomV) : JValue.CreateNull(), ["all"] = Arr(dg.All, (r) => Js(r.Id)),
      ["map"] = dg.Map != null ? (JToken)Arr(dg.Map, MapV) : JValue.CreateNull(), ["seal"] = SealSum(dg), ["finished"] = dg.Finished, ["active"] = Js(dg.Active != null ? dg.Active.Id : null), ["bossOpened"] = dg.BossOpened,
      ["current"] = Js(dg.Current != null ? dg.Current.Id : null),
    };
  }
  static JToken DgS(Dungeon dg) {
    return new JObject {
      ["rooms"] = Arr(dg.Rooms, RsV), ["boss"] = RsV(dg.BossRoom), ["trials"] = dg.Trials != null ? (JToken)Arr(dg.Trials, RsV) : JValue.CreateNull(),
      ["visited"] = dg.Map != null ? (JToken)Arr(dg.Map, (m) => new JValue(m.Visited)) : JValue.CreateNull(), ["depth"] = dg.Depth, ["recent"] = StrArr(dg.Recent), ["finished"] = dg.Finished,
      ["active"] = Js(dg.Active != null ? dg.Active.Id : null), ["bossOpened"] = dg.BossOpened, ["current"] = Js(dg.Current != null ? dg.Current.Id : null),
    };
  }
  static JToken ProgV(Dungeon dg) { var g = dg.Progress(); return new JArray(Num(g.Cleared), Num(g.Total), g.Boss, g.Depth, g.Ready); }

  static void RunDungeon(JArray cases, long now0) {
    foreach (JObject c in cases) {
      try { RunDgCase(c, now0); }
      catch (Exception e) { Fail("dungeon «" + c["name"] + "»", "исключение: " + TestUtil.FirstLines(e, 6)); }
    }
  }
  static void RunDgCase(JObject c, long now0) {
    string name = (string)c["name"], mode = (string)c["mode"], where = "dungeon «" + name + "»";
    long rseed = (long)(double)c["rseed"];
    SetTime(now0, 0);
    Reseed(rseed, 20000 + rseed);
    var p = Prof(c["p0"]);
    LevelDef L;
    string lid = IsNull(c["lid"]) ? null : (string)c["lid"];
    if (mode == "abyss") L = Modes.MakeAbyssBlock(D, p, (long)(double)c["block"]).Level;
    else if (mode == "rift") { L = D.Levels[lid].Clone(); L.Rooms = D.Levels[lid].Rooms.GetRange(0, 2); L.Waves = 3; }
    else if (mode == "rush") { L = D.Levels[lid].Clone(); L.Finale = "boss"; }
    else L = D.Levels[lid];
    Cmp(where + ".L", c["L"], new JObject { ["id"] = L.Id, ["floor"] = L.Floor, ["lvl"] = L.Lvl, ["finale"] = Js(NE(L.Finale)) });
    var stash = StrList(c["stash"]);
    string bas = IsNull(c["base"]) ? null : (string)c["base"];
    var nav = game.ProcNav(L, new EnterOpts { Mode = mode, StashRooms = stash, BaseLevelId = bas }, (long)(double)c["mseed"]);
    double tier = IsNull(c["tier"]) ? 1 : U.Or((double)c["tier"], 1), rewardMul = IsNull(c["rewardMul"]) ? 1 : U.Or((double)c["rewardMul"], 1);
    var mod = new ModDef { Hp = 1 + D.Sys.Tiers.Hp * (tier - 1), Dmg = 1 + D.Sys.Tiers.Dmg * (tier - 1), Reward = (1 + D.Sys.Tiers.Reward * (tier - 1)) * rewardMul };
    var party = StrList(c["party"]) ?? new List<string>();
    var w = new World(new WorldOpts { Data = D, Profile = p, Nav = nav, Kind = "dungeon", Level = L, Spawn = nav.Start, Party = party, Seed = rseed, Mod = mod });
    w.Mode = mode; w.Tier = tier; w.BaseLevelId = bas; w.AffixRate = IsNull(c["affix"]) ? 0 : (double)c["affix"];
    if (!IsNull(c["season"])) { string sid = (string)c["season"]; w.Season = new SeasonInfo { Id = sid, Key = sid + "-2026", Def = D.Sys.Seasons[sid] }; }
    if (!IsNull(c["weekly"])) w.Weekly = new WeeklyRun { Key = (double)c["weekly"][0], Pct = (double)c["weekly"][1], Mods = new List<string>() };
    if (!IsNull(c["daily"])) w.Daily = (double)c["daily"];
    if (!IsNull(c["allDark"]) && (bool)c["allDark"]) w.AllDark = true;
    if (!IsNull(c["rush"])) w.Rush = new RushState { List = StrList(c["rush"][0]), Idx = (int)(double)c["rush"][1] };
    w.Rng = new Rng(rseed);
    w.Events.Clear();
    double depth = IsNull(c["depth"]) ? 0 : (double)c["depth"];
    var dg = new Dungeon(w, new DungeonOpts { Mode = mode, StashRooms = stash, Depth = depth, Bosses = mode == "abyss" ? Modes.MakeAbyssBlock(D, p, (long)(double)c["block"]).Bosses : null });
    w.Dungeon = dg;

    var want = (JArray)c["snaps"];
    int si = 0, lootAt = 0, chestAt = 0;
    string lastP = null;
    Action<string, JObject> snap = (what, extra) => {
      bool full = what == "init" || what == "end";
      var o = new JObject {
        ["what"] = what, ["dg"] = full ? DgV(dg) : DgS(dg), ["prog"] = ProgV(dg), ["sealed"] = dg.Sealed(), ["ready"] = dg.BossReady(), ["cleared"] = dg.ClearedCount(), ["events"] = TakeEvents(w),
        ["loot"] = Arr(w.LootList.GetRange(lootAt, w.LootList.Count - lootAt), LootV), ["chests"] = Arr(w.Chests.GetRange(chestAt, w.Chests.Count - chestAt), ChestV), ["portals"] = Arr(w.Portals, PortalV),
        ["props"] = Arr(w.Props, PropV), ["await"] = w.AwaitChoice, ["mod"] = new JArray(w.Mod.Hp, w.Mod.Dmg, w.Mod.Reward), ["inDark"] = w.InDark, ["tips"] = w.Tips != null && w.Tips["dark"],
        ["xp"] = w.RunStats.Xp, ["shards"] = Or0(w.RunStats.Shards),
      };
      if (extra != null) foreach (var x in extra.Properties()) o[x.Name] = x.Value;
      lootAt = w.LootList.Count; chestAt = w.Chests.Count;
      if (si >= want.Count) { Fail(where, "лишний снимок «" + what + "»"); si++; return; }
      var a = (JObject)want[si]; string at = where + " снимок " + si++ + " (" + a["what"] + ")";
      foreach (var pr in a.Properties()) {
        if (pr.Name == "p") {
          string pj = (string)pr.Value; if (pj != "=") lastP = pj;
          CmpP(at + ".p", lastP, p);
          continue;
        }
        if (o[pr.Name] == null) { checks++; perSection[section] = perSection[section] + 1; Fail(at + "." + pr.Name, "в C# нет поля"); continue; }
        Cmp(at + "." + pr.Name, pr.Value, o[pr.Name]);
      }
    };
    snap("init", new JObject { ["npcs"] = Arr(w.Npcs, NpcV) });
    var pl = w.Player;
    Func<JObject> objV = () => {
      dg.ObjTimer = 0; dg.UpdateObjective(1);
      var ob = dg.Objective; double dx, dy; bool has = dg.ObjectiveDir(out dx, out dy);
      string os = ob == null ? null : ob is Room ? "room:" + ((Room)ob).Id : "portal:" + ((Portal)ob).Label;
      return new JObject { ["obj"] = Js(os), ["dir"] = has ? (JToken)new JArray(dx, dy) : JValue.CreateNull() };
    };
    Func<JToken> nextRoom = () => { var r = dg.NextRoom(); return Js(r != null ? r.Id : null); };
    { var e = objV(); e["nextRoom"] = nextRoom(); snap("start", e); }
    if (dg.Seal != null && dg.BossRoom.Reg.Doors.Count > 0) {
      var d0 = dg.BossRoom.Reg.Doors[0]; pl.X = d0.X; pl.Y = d0.Y;
      dg.Update(0.05); dg.Update(0.05);
      snap("seal door", new JObject { ["current"] = Js(dg.Current != null ? dg.Current.Id : null) });
    }
    var order = new List<Room>(dg.Rooms);
    if (!IsNull(c["reverse"]) && (bool)c["reverse"]) order.Reverse();
    bool kills = !IsNull(c["kills"]) && (bool)c["kills"];
    int k = 0;
    foreach (var room in order) {
      if (mode == "abyss" && k >= 3) break;
      if (room.Cleared) continue;
      var goal = dg.RoomGoal(room); var anchor = dg.RoomAnchor(room);
      pl.X = goal[0]; pl.Y = goal[1];
      bool inside = dg.InsideRoom(room, pl);
      var r = dg.RoomAt(pl);
      snap("roomAt " + room.Id, new JObject { ["goal"] = Pt(goal), ["anchor"] = Pt(anchor), ["inside"] = inside, ["got"] = Js(r != null ? r.Id : null), ["nextRoom"] = nextRoom() });
      if (r == null) continue;
      dg.Enter(r);
      int timers = w.Timers.Count; w.Timers.Clear();
      snap("enter " + r.Id, new JObject { ["timers"] = timers, ["local"] = w.Nav.LocalReach != null });
      if (k == 1 && kills) {
        var spec = new List<(string, bool)> { (L.Enemies[0], false), (!string.IsNullOrEmpty(L.Elite) ? L.Elite : L.Enemies[0], true), (L.Enemies[L.Enemies.Count - 1], false) };
        foreach (var (tid, elite) in spec) {
          var def = D.Enemies[tid];
          dg.OnKill(new Enemy { X = pl.X + 10, Y = pl.Y, Coins = new List<double>(def.Coins), Def = def, Elite = elite, Xp = def.Xp, IsBoss = false });
        }
        snap("kills", null);
      }
      dg.ClearRoom(r);
      snap("clear " + r.Id, objV());
      w.AwaitChoice = false;
      dg.Update(0.05);
      snap("update " + r.Id, new JObject { ["current"] = Js(dg.Current != null ? dg.Current.Id : null) });
      k++;
    }
    foreach (var st in w.Npcs.FindAll((n) => n.Station == "seal")) {
      bool ok = dg.StartTrial(st);
      int timers = w.Timers.Count; w.Timers.Clear();
      snap("trial " + st.Room, new JObject { ["ok"] = ok, ["timers"] = timers });
      if (ok) {
        var tr = dg.Trials.Find((t) => t.Id == st.Room); dg.ClearRoom(tr); snap("trial clear", null);
        snap("trial again", new JObject { ["ok"] = dg.StartTrial(st) });
      }
    }
    if (!dg.Finished) {
      var B = dg.BossRoom; var goal = dg.RoomGoal(B);
      pl.X = goal[0]; pl.Y = goal[1];
      var r = dg.RoomAt(pl);
      if (r != null) dg.Enter(r);
      int timers = w.Timers.Count; w.Timers.Clear();
      snap("boss enter", new JObject { ["got"] = Js(r != null ? r.Id : null), ["timers"] = timers });
      if (r != null) {
        Enemy b;
        if (dg.Finale == "mini" && mode == "story") { var def = D.Enemies[L.Elite]; b = new Enemy { X = B.X, Y = B.Y, Name = "Мини-босс: " + def.Name, Def = def, Mini = true }; }
        else { string bid = mode == "abyss" ? dg.BossIds[0] : L.Boss.Id; var def = D.Bosses[bid]; b = new Enemy { X = B.X, Y = B.Y, Name = def.Name, BossDef = def, IsBoss = true, Tag = "bossT" }; }
        dg.BossDefeated(b);
        snap("boss down", objV());
        var ts = w.Timers; w.Timers = new List<TimerEntry>();
        foreach (var t in ts) t.Fn();
        snap("timers", new JObject { ["n"] = ts.Count });
      }
    }
    { var e = objV(); e["nextRoom"] = nextRoom(); snap("end", e); }
    checks++; perSection[section] = perSection[section] + 1;
    if (si != want.Count) Fail(where, "число снимков: JS " + want.Count + " / C# " + si);
  }

  // ---------- game: связка game.js ----------
  static double JNum(JToken t, double d = 0) { return IsNull(t) || !IsNum(t) ? d : (double)t; }
  static bool JBool(JToken t) { return t != null && t.Type == JTokenType.Boolean && (bool)t; }
  static JToken GV() {
    var w = game.World;
    if (w == null) return new JObject { ["scene"] = game.Scene, ["world"] = JValue.CreateNull() };
    var dg = w.Dungeon;
    JToken dgv = JValue.CreateNull();
    if (dg != null) dgv = new JObject { ["mode"] = dg.Mode, ["finale"] = dg.Finale, ["need"] = Num(dg.Need), ["depth"] = Or0(dg.Depth), ["rooms"] = Arr(dg.Rooms, (r) => new JArray(r.Id, r.Waves, r.Cleared, r.Free)), ["boss"] = new JArray(dg.BossRoom.Id, dg.BossRoom.Idx) };
    var L = w.Level;
    return new JObject {
      ["scene"] = game.Scene, ["kind"] = w.Kind, ["hubScene"] = Js(NE(w.HubScene)), ["mode"] = Js(NE(w.Mode)), ["tier"] = Or0(w.Tier), ["hardened"] = w.Hardened, ["seed"] = w.SeedUsed.HasValue ? w.SeedUsed.Value : 0, ["base"] = Js(NE(w.BaseLevelId)),
      ["randomEl"] = w.RandomEl, ["affixRate"] = Or0(w.AffixRate), ["affixCap"] = Or0(w.AffixCap), ["enemySpeed"] = Or0(w.EnemySpeed), ["hpCap"] = Or0(w.HpCap), ["noPotions"] = w.NoPotions, ["allDark"] = w.AllDark,
      ["weekly"] = w.Weekly != null ? (JToken)new JArray(w.Weekly.Key, w.Weekly.Pct, StrArr(w.Weekly.Mods)) : JValue.CreateNull(), ["daily"] = Or0(w.Daily),
      ["rush"] = w.Rush != null ? (JToken)new JArray(StrArr(w.Rush.List), w.Rush.Idx) : JValue.CreateNull(),
      ["abyss"] = w.Abyss != null ? (JToken)new JArray(w.Abyss.Depth, w.Abyss.Block, w.Abyss.Seed) : JValue.CreateNull(), ["mod"] = new JArray(w.Mod.Hp, w.Mod.Dmg, w.Mod.Reward), ["season"] = Js(w.Season != null ? w.Season.Id : null),
      ["weather"] = Js(NE(w.Weather)), ["tide"] = Js(NE(w.Tide)), ["level"] = L != null ? (JToken)new JArray(L.Id, Js(NE(L.Finale)), L.Rooms != null ? L.Rooms.Count : -1, Or0(L.Waves)) : JValue.CreateNull(),
      ["player"] = new JArray(w.Player.X, w.Player.Y), ["coopGuest"] = w.CoopGuest, ["paused"] = w.Paused,
      ["bless"] = Arr(w.Bless, (kv) => new JArray(kv.Key, kv.Value)), ["blessCount"] = Arr(w.BlessCount, (kv) => new JArray(kv.Key, kv.Value)), ["dg"] = dgv,
      ["npcs"] = Arr(w.Npcs, NpcV), ["chests"] = Arr(w.Chests, ChestV), ["loot"] = Arr(w.LootList, LootV), ["portals"] = Arr(w.Portals, PortalV), ["props"] = Arr(w.Props, PropV), ["timers"] = w.Timers.Count, ["events"] = TakeEvents(w),
    };
  }
  static void RunGame(JArray cases, long now0) {
    foreach (JObject c in cases) {
      string name = (string)c["name"];
      SetTime(now0, 0); Reseed(41, 30000);
      int k = 0;
      foreach (JObject st in (JArray)c["ops"]) {
        string op = (string)st["op"]; var a = (JArray)st["args"]; string where = "game «" + name + "» шаг " + k++ + " " + op;
        JToken r = JValue.CreateNull();
        try {
          switch (op) {
            case "prof": Reseed(41, 30000); game.Profile = Prof(a[0]); game.FestShown = false; game.World = null; game.Scene = "title"; continue;
            case "time": SetTime((long)(double)a[0], (double)a[1]); continue;
            case "hub": game.StartHub(); break;
            case "level": {
              LevelStartOpts o = null;
              if (!IsNull(a[1])) o = new LevelStartOpts { Tier = JNum(a[1]["tier"]), Hardened = JBool(a[1]["hardened"]) };
              r = Js(game.StartLevel((string)a[0], o)); break;
            }
            case "next": game.NextLevel((string)a[0]); break;
            case "rift": r = Js(game.StartRift((long)(double)a[0])); break;
            case "daily": r = Js(game.StartDaily()); break;
            case "weekly": r = Js(game.StartWeekly(StrList(a[0]))); break;
            case "rush": r = Js(game.StartBossRush()); break;
            case "nextRush": game.NextRush(); break;
            case "abyss": r = Js(game.StartAbyss()); break;
            case "deeper": game.AbyssDeeper(); break;
            case "toAbyss": game.RunToAbyss(); break;
            case "leave": game.LeaveDungeon((string)a[0], IsNull(a[1]) ? null : (string)a[1]); break;
            case "timers": { var w = game.World; var ts = w.Timers; w.Timers = new List<TimerEntry>(); foreach (var t in ts) t.Fn(); r = ts.Count; break; }
            case "portal": {
              var o = (JObject)a[0];
              var pt = new Portal { X = 0, Y = 0, Label = o["label"] != null ? (string)o["label"] : null, Home = JBool(o["home"]), Run = JBool(o["run"]), Abyss = JBool(o["abyss"]), Rush = JBool(o["rush"]), Deeper = JBool(o["deeper"]) };
              if (o["next"] != null) { if (o["next"].Type == JTokenType.String) pt.Next = (string)o["next"]; else if (JBool(o["next"])) pt.NextTrue = true; }
              game.Handle(new GameEvent { Type = "interact", Obj = pt }); break;
            }
            case "door": game.Handle(new GameEvent { Type = "interact", Obj = new Npc { Id = "townDoor", Door = true, To = (string)a[0], X = 0, Y = 0 } }); break;
            case "dead": game.Handle(new GameEvent { Type = "playerDead" }); break;
            case "claim": {
              var o = (JObject)a[2];
              var opt = new RewardOption { Kind = (string)o["kind"], Id = (string)o["id"], Note = o["note"] != null ? (string)o["note"] : null, N = JNum(o["n"]), Coins = JNum(o["coins"]), Roll = o["roll"] != null ? RollOf(o["roll"]) : null };
              game.ClaimReward(new GameEvent { Type = "reward", Level = D.Levels[(string)a[1]], First = (bool)a[0] }, opt); break;
            }
            case "goScene": game.GoScene((string)a[0]); break;
            case "coopEnd": {
              var o = (JObject)a[0]; OMap<double> items = null;
              if (o["items"] != null) { items = new OMap<double>(); foreach (var pr in ((JObject)o["items"]).Properties()) items[pr.Name] = JNum(pr.Value); }
              game.CoopGuestEnd(new CoopEndData { Reason = (string)o["reason"], Coins = JNum(o["coins"]), Xp = JNum(o["xp"]), Items = items }); break;
            }
            case "coopRun": { var o = (JObject)a[0]; r = Js(game.StartCoopRun(new CoopRunSpec { Mode = (string)o["mode"], Lid = o["lid"] != null ? (string)o["lid"] : null })); break; }
            case "coopGuest": game.EnterCoopGuest(D.Levels[(string)a[0]], new EnterOpts { Mode = "story", Seed = (long)(double)a[1] }); break;
            case "carry": {
              var cr = game.RunCarry();
              r = new JObject { ["tier"] = cr.Tier, ["hardened"] = cr.Hardened, ["mercs"] = cr.Mercs.Count, ["mount"] = Js(cr.Mount != null ? cr.Mount.Id : null), ["bless"] = Arr(cr.Bless, (kv) => new JArray(kv.Key, kv.Value)) };
              break;
            }
            default: Fail(where, "неизвестная операция"); continue;
          }
        } catch (Exception e) { Fail(where, "исключение: " + TestUtil.FirstLines(e, 5)); return; }
        Cmp(where + ".r", st["r"], r);
        var want = (JObject)st["s"].DeepClone(); string pj = (string)want["p"]; want.Remove("p");
        Cmp(where + ".s", want, GV());
        CmpP(where + ".p", pj, game.Profile);
      }
    }
  }
}

}
