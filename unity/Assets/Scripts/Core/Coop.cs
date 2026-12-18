// Кооператив по сети (порт src/core/coop.js): 2–4 игрока в одном забеге. Мир считает хозяин комнаты (обычный World, в нём герои гостей),
// гости присылают ввод и рисуют снимки мира хозяина (12 раз в секунду) с плавным движением между ними;
// своего героя гость двигает сразу (предсказание) и мягко подтягивает к положению у хозяина.
// Сообщения — те же JSON, что в веб-версии: игрок Unity и игрок браузера могут быть в одной комнате.
// Карту, станции, ящики и ловушки гость строит сам из того же seed — по сети идёт только то, что меняется.
using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

// Транспорт: CoopNet или очереди в тестах. to — "host" | "all" | номер игрока строкой.
public interface ICoopTransport {
  void Send(string to, JObject d);
  void Lock(bool on);
  void Leave();
}

public sealed partial class CoopPlayer {
  public int Pid;
  public string Name, Hero;
  public bool Host;
  public double Lvl;
}

// Поля сети у существ и предметов. Nid — номер объекта у хозяина (0 — ещё нет); NetTx, NetTy — куда плавно идёт объект у гостя.
public sealed partial class Hero {
  public string NetId;          // h.pid: номер игрока ("2") или "n5" у наёмника; null — нет
  public string NetName;
  public int RemotePid;         // h.remote — номер игрока-гостя (Remote — признак)
  public int Nid;
  public double NetTx, NetTy;
  public bool NetFresh;
  public Dictionary<string, double> NetSeen;   // последние увиденные счётчики нажатий гостя
}
public sealed partial class Enemy { public int Nid; public double NetTx, NetTy; public bool NetFresh; }
public sealed partial class Projectile { public int Nid; }
public sealed partial class Hazard { public int Nid; }
public sealed partial class Loot { public int Nid; }
public sealed partial class Mount { public int Nid; public double? NetTx, NetTy; }
public sealed partial class World { public double NetTime; }

public sealed partial class CoopSession : ICoop {
  public const double SNAP_DT = 1.0 / 12, INPUT_DT = 1.0 / 20;
  const int MAX_SFX = 6;

  readonly Game game;
  readonly ICoopTransport tr;
  string role;
  bool inRun;
  public int Me;                                 // номер игрока в комнате; 0 — нет
  public string Code;
  public List<CoopPlayer> Players = new List<CoopPlayer>();
  public readonly Dictionary<int, JObject> Loadouts = new Dictionary<int, JObject>();   // хозяин: pid → снаряжение гостя
  public readonly Dictionary<int, JObject> Inputs = new Dictionary<int, JObject>();     // хозяин: pid → последний ввод
  readonly Dictionary<int, double> lastHp = new Dictionary<int, double>();
  double snapT, inT, helloT;
  int seq, nid = 1;
  List<JObject> evBuf = new List<JObject>();
  readonly Dictionary<string, string> sent = new Dictionary<string, string>();
  readonly Queue<JObject> snapQ = new Queue<JObject>();
  readonly Dictionary<string, int> cnt = new Dictionary<string, int> { { "dodge", 0 }, { "skill", 0 }, { "ult", 0 }, { "potion", 0 }, { "interact", 0 } };
  int? seqSeen;
  string hostLang;
  public Action OnChange;                        // интерфейс перерисовывает окно комнаты
  public Action<string> Toast;
  public int Errors;                             // сколько сообщений не разобралось (тесты)

  public CoopSession(Game game, ICoopTransport transport) { this.game = game; tr = transport; }

  public string Role { get { return role; } }
  public bool InRun { get { return inRun; } }
  public int Seq { get { return seq; } }
  void Changed() { if (OnChange != null) OnChange(); }
  void Say(string s) { if (Toast != null) Toast(s); }

  // ---------- разбор чужого JSON: не то значение — 0, null, false ----------
  static double N(JToken t) {
    if (t == null) return 0;
    if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) { double v = (double)t; return double.IsNaN(v) || double.IsInfinity(v) ? 0 : v; }
    if (t.Type == JTokenType.Boolean) return (bool)t ? 1 : 0;
    double p;
    return t.Type == JTokenType.String && double.TryParse((string)t, NumberStyles.Float, CultureInfo.InvariantCulture, out p) && !double.IsNaN(p) && !double.IsInfinity(p) ? p : 0;
  }
  static string S(JToken t) { return t != null && t.Type == JTokenType.String ? (string)t : null; }
  static string SNe(JToken t) { var s = S(t); return string.IsNullOrEmpty(s) ? null : s; }
  static bool B(JToken t) {   // истинность по правилам JS
    if (t == null) return false;
    switch (t.Type) {
      case JTokenType.Null: case JTokenType.Undefined: return false;
      case JTokenType.Boolean: return (bool)t;
      case JTokenType.Integer: case JTokenType.Float: return N(t) != 0;
      case JTokenType.String: return ((string)t).Length > 0;
      default: return true;
    }
  }
  static JToken At(JToken a, int i) { var arr = a as JArray; return arr != null && i >= 0 && i < arr.Count ? arr[i] : null; }
  static JArray Arr(JToken t) { return t as JArray ?? new JArray(); }
  static int I(JToken t) { double v = N(t); return v > int.MaxValue || v < int.MinValue ? 0 : (int)v; }
  static bool Has(JObject o, string k) { var t = o[k]; return t != null; }
  // номер героя в снимке: число — игрок, строка "n5" — наёмник
  static string Key(JToken t) { return t == null || t.Type == JTokenType.Null ? null : t.Type == JTokenType.String ? (string)t : U.Str(N(t)); }
  static JToken KeyJ(string id) { int v; return int.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out v) ? new JValue(v) : new JValue(id); }

  static double Rd1(double v) { return U.Round(v * 10) / 10; }
  static double Rd2(double v) { return U.Round(v * 100) / 100; }
  static JValue R1(double v) { return J.Val(Rd1(v)); }
  static JValue R2(double v) { return J.Val(Rd2(v)); }
  static string Or(string s) { return s ?? ""; }
  static int Bit(bool b) { return b ? 1 : 0; }
  static void PutN(JObject o, string k, double v) { if (v != 0 && !double.IsNaN(v) && !double.IsInfinity(v)) o[k] = R2(v); }
  static void PutS(JObject o, string k, string v) { if (!string.IsNullOrEmpty(v)) o[k] = v; }
  static void PutB(JObject o, string k, bool v) { if (v) o[k] = 1; }
  static void PutT(JObject o, string k, bool v) { if (v) o[k] = true; }

  // ---------- комната ----------
  public void Joined(string code, int pid, bool isHost, List<CoopPlayer> players) {
    Code = code; Me = pid; role = isHost ? "host" : "guest";
    SetPlayers(players);
    if (!isHost) tr.Send("host", Loadout());
    Changed();
  }
  public void SetPlayers(List<CoopPlayer> list, int? left = null) {
    var old = new Dictionary<int, CoopPlayer>();
    foreach (var p in Players) old[p.Pid] = p;
    Players = new List<CoopPlayer>();
    if (list != null) foreach (var p in list) {
      CoopPlayer o; old.TryGetValue(p.Pid, out o);
      Players.Add(new CoopPlayer { Pid = p.Pid, Name = p.Name, Host = p.Host, Hero = p.Hero ?? (o != null ? o.Hero : null), Lvl = p.Hero != null ? p.Lvl : o != null ? o.Lvl : 0 });
    }
    if (role == "host") {
      foreach (int pid in new List<int>(Loadouts.Keys)) if (!Players.Exists((p) => p.Pid == pid)) Loadouts.Remove(pid);
      if (left.HasValue) DropRemote(left.Value);
      Lobby();
    }
    Changed();
  }
  // хозяин рассылает, кто каким героем идёт
  public void Lobby() {
    foreach (var p in Players) { JObject L; if (Loadouts.TryGetValue(p.Pid, out L)) { p.Hero = S(L["hero"]); p.Lvl = N(L["lvl"]); } }
    var me = Players.Find((p) => p.Pid == Me); var pr = game.Profile;
    if (me != null) { me.Hero = pr.ActiveHero; me.Lvl = ProfileService.HeroLevel(pr, pr.ActiveHero); }
    var a = new JArray();
    foreach (var p in Players) {
      var o = new JObject { ["pid"] = p.Pid };
      if (p.Hero != null) { o["hero"] = p.Hero; o["lvl"] = J.Val(p.Lvl); }
      a.Add(o);
    }
    tr.Send("all", new JObject { ["k"] = "lobby", ["players"] = a });
  }
  // снаряжение гостя: герой, уровень, статы, оружие, навык, ульта, вид, маунт
  public JObject Loadout() {
    var pr = game.Profile; string id = pr.ActiveHero; var st = ProfileService.HeroStats(pr, id, false);
    ItemInst inst = ProfileService.ItemByUid(pr, pr.Equip.Weapon), arm = ProfileService.ItemByUid(pr, pr.Equip.Armor), helm = ProfileService.ItemByUid(pr, pr.Equip.Helmet);
    var tal = new JObject();
    foreach (var kv in ProfileService.TalentFx(pr, id)) tal[kv.Key] = J.Val(kv.Value);
    JToken weapon = JValue.CreateNull();
    if (inst != null) {
      var w = new JObject { ["id"] = inst.Id, ["plus"] = J.Val(inst.Plus) };
      if (inst.Arch != null) w["arch"] = inst.Arch;
      var ex = new JArray();
      if (inst.Extras != null) foreach (var e in inst.Extras) ex.Add(new JObject { ["k"] = e.K, ["v"] = J.Val(e.V) });
      w["extras"] = ex;
      weapon = w;
    }
    return new JObject {
      ["k"] = "hello", ["hero"] = id, ["lvl"] = J.Val(ProfileService.HeroLevel(pr, id)),
      ["stats"] = new JObject { ["maxHp"] = J.Val(st.MaxHp), ["def"] = J.Val(st.Def), ["dmgMul"] = J.Val(st.DmgMul), ["speed"] = J.Val(st.Speed), ["armor"] = J.Val(st.Armor) }, ["tal"] = tal,
      ["weapon"] = weapon,
      ["skill"] = J.ValOrNull(ProfileService.ActiveSkillId(pr)), ["ult"] = J.ValOrNull(ProfileService.UltOf(pr, id)), ["skin"] = J.ValOrNull(ProfileService.HeroSkinFilter(pr, id)), ["look"] = J.ValOrNull(ProfileService.HeroSkinSprite(pr, id)),
      ["gear"] = new JObject { ["armor"] = J.ValOrNull(arm != null ? arm.Id : null), ["helmet"] = J.ValOrNull(helm != null ? helm.Id : null) }, ["mount"] = J.ValOrNull(pr.Mounts != null ? pr.Mounts.Active : null),
    };
  }
  public void IdleTick(double dt) {
    if ((helloT -= dt) > 0) return;
    helloT = 3;
    tr.Send("host", Loadout());
  }
  public void Leave() {
    if (role == "guest" && inRun) tr.Send("host", new JObject { ["k"] = "bye" });
    tr.Leave();
    role = null; Code = null; inRun = false; Players = new List<CoopPlayer>(); Loadouts.Clear();
    Changed();
  }
  // комната закрылась (хозяин вышел или пропала связь)
  public void Closed(string reason) {
    var g = game; bool wasRun = role == "guest" && g.World != null && g.World.CoopGuest;
    // связь пропала у хозяина посреди забега: герои гостей уходят, забег продолжается одиночным
    if (role == "host" && g.World != null && g.World.CoopHost == this) {
      foreach (var h in new List<Hero>(g.World.Heroes)) if (h.Remote) DropRemote(h.RemotePid);
      g.World.CoopHost = null;
    }
    role = null; Code = null; inRun = false; Players = new List<CoopPlayer>();
    if (wasRun) { g.StartHub(); Say(T("Хозяин комнаты вышел — забег окончен")); }
    else Say(reason == "host_left" ? T("Хозяин закрыл комнату") : T("Связь с комнатой потеряна"));
    Changed();
  }

  // ---------- сообщения ----------
  public void OnMessage(int from, JObject d) {
    string k = d != null ? S(d["k"]) : null;
    if (k == null) return;
    if (role == "host") {
      if (k == "hello") { Loadouts[from] = d; Lobby(); Changed(); }
      else if (k == "in") Inputs[from] = d;
      else if (k == "bye") DropRemote(from);
      return;
    }
    if (role != "guest") return;
    switch (k) {
      case "lobby":
        foreach (var t in Arr(d["players"])) {
          var p = t as JObject; if (p == null) continue;
          int pid = I(p["pid"]);
          var q = Players.Find((x) => x.Pid == pid);
          if (q != null) { q.Hero = S(p["hero"]); q.Lvl = N(p["lvl"]); }
        }
        Changed(); break;
      case "start": GuestStart(d); break;
      case "s": if (game.World != null && game.World.CoopGuest) snapQ.Enqueue(d); break;
      case "end": inRun = false; game.CoopGuestEnd(ParseEnd(d)); Changed(); break;
    }
  }
  // Уровень от хозяина не собрался (другая версия игры) — гость выходит из комнаты, игра продолжается.
  void GuestStart(JObject d) {
    inRun = true; snapQ.Clear(); hostLang = S(d["lang"]);
    seqSeen = null;   // у другого хозяина нумерация снимков своя
    try {
      game.EnterCoopGuest(ParseLevel(d["L"] as JObject, game.D), ParseOpts(d["o"] as JObject));
    } catch (Exception e) {
      Errors++; U.Warn("кооп: уровень хозяина не собрался: " + e);
      Leave(); game.StartHub(); Say(T("Связь с комнатой потеряна"));
    }
  }
  static CoopEndData ParseEnd(JObject d) {
    var e = new CoopEndData { Reason = S(d["reason"]), Coins = N(d["coins"]), Xp = N(d["xp"]), Items = new OMap<double>() };
    var it = d["items"] as JObject;
    if (it != null) foreach (var p in it.Properties()) e.Items[p.Name] = N(p.Value);
    return e;
  }

  // ---------- уровень и параметры забега: те же ключи, что в levels.json и game.enterDungeon ----------
  static JArray Strs(List<string> l) { var a = new JArray(); if (l != null) foreach (var s in l) a.Add(s); return a; }
  static List<string> StrList(JToken t) { var l = new List<string>(); foreach (var x in Arr(t)) { var s = S(x); if (s != null) l.Add(s); } return l; }
  public static JObject LevelJ(LevelDef L) {
    var o = new JObject { ["id"] = L.Id, ["name"] = J.ValOrNull(L.Name) };
    if (L.Finale != null) o["finale"] = L.Finale;
    o["map"] = J.ValOrNull(L.Map);
    if (L.StartXY != null) { var a = new JArray(); foreach (double v in L.StartXY) a.Add(J.Val(v)); o["start"] = a; }
    else if (L.StartId != null) o["start"] = L.StartId;
    o["rooms"] = Strs(L.Rooms);
    if (L.Boss != null) {
      var b = new JObject { ["room"] = J.ValOrNull(L.Boss.Room), ["id"] = J.ValOrNull(L.Boss.Id) };
      if (L.Boss.Relic != null) b["relic"] = L.Boss.Relic;
      if (L.Boss.Skill != null) b["skill"] = L.Boss.Skill;
      if (L.Boss.Drop != null) b["drop"] = L.Boss.Drop;
      o["boss"] = b;
    }
    o["enemies"] = Strs(L.Enemies); o["elite"] = J.ValOrNull(L.Elite);
    o["lvl"] = J.Val(L.Lvl); o["waves"] = J.Val(L.Waves); o["perWave"] = J.Val(L.PerWave);
    o["floor"] = J.Val(L.Floor); o["floorName"] = J.ValOrNull(L.FloorName); o["tint"] = J.ValOrNull(L.Tint); o["fx"] = J.ValOrNull(L.Fx);
    return o;
  }
  public static LevelDef ParseLevel(JObject o, GameData D) {
    if (o == null) throw new Exception("нет уровня");
    var b = o["boss"] as JObject ?? new JObject();
    var l = new LevelDef {
      Id = S(o["id"]), Name = S(o["name"]), Map = S(o["map"]), Elite = S(o["elite"]), Finale = S(o["finale"]),
      Rooms = StrList(o["rooms"]), Enemies = StrList(o["enemies"]),
      Boss = new LevelBossDef { Room = S(b["room"]), Id = S(b["id"]), Relic = S(b["relic"]), Skill = S(b["skill"]), Drop = S(b["drop"]) },
      Lvl = N(o["lvl"]), Waves = N(o["waves"]), PerWave = N(o["perWave"]), Floor = N(o["floor"]), FloorName = S(o["floorName"]), Tint = S(o["tint"]), Fx = S(o["fx"]),
    };
    var st = o["start"];
    if (st != null && st.Type == JTokenType.String) l.StartId = (string)st;
    else if (st is JArray && ((JArray)st).Count >= 2) l.StartXY = new[] { N(At(st, 0)), N(At(st, 1)) };
    return l;
  }
  static JObject OptsJ(EnterOpts o) {
    var r = new JObject { ["mode"] = string.IsNullOrEmpty(o.Mode) ? "story" : o.Mode, ["tier"] = J.Val(U.Or(o.Tier, 1)) };
    if (o.Hardened) r["hardened"] = true;
    if (o.Seed.HasValue) r["seed"] = o.Seed.Value;
    if (o.MapSeed != 0) r["mapSeed"] = o.MapSeed;
    if (o.Weather != null) r["weather"] = o.Weather;
    if (o.Tide != null) r["tide"] = o.Tide;
    if (o.RandomEl) r["randomEl"] = true;
    if (U.Truthy(o.AffixRate)) r["affixRate"] = J.Val(o.AffixRate);
    if (o.StashRooms != null) r["stashRooms"] = Strs(o.StashRooms);
    if (!string.IsNullOrEmpty(o.BaseLevelId)) { r["baseId"] = o.BaseLevelId; r["baseLevelId"] = o.BaseLevelId; }
    if (U.Truthy(o.Depth)) r["depth"] = J.Val(o.Depth);
    if (o.Bosses != null) r["bosses"] = Strs(o.Bosses);
    if (U.Truthy(o.HpFrac)) r["hpFrac"] = J.Val(o.HpFrac);
    return r;
  }
  static EnterOpts ParseOpts(JObject o) {
    if (o == null) return new EnterOpts();
    double seed = N(o["seed"]), ms = N(o["mapSeed"]);
    return new EnterOpts {
      Mode = S(o["mode"]), Tier = N(o["tier"]), Hardened = B(o["hardened"]), Seed = seed != 0 ? (long?)(long)seed : null, MapSeed = (long)ms, Weather = S(o["weather"]), Tide = S(o["tide"]),
      RandomEl = B(o["randomEl"]), AffixRate = N(o["affixRate"]), StashRooms = o["stashRooms"] is JArray ? StrList(o["stashRooms"]) : null, BaseLevelId = S(o["baseLevelId"]),
      Depth = N(o["depth"]), Bosses = o["bosses"] is JArray ? StrList(o["bosses"]) : null,
    };
  }

  // ---------- хозяин ----------
  // Забег начинается у хозяина обычным путём (game.EnterDungeon); затем в мир добавляются герои гостей.
  public string HostStart(CoopRunSpec spec) {
    if (role != "host") return T("Вы не хозяин комнаты");
    inRun = true; lastHp.Clear();
    tr.Lock(true);
    string err = game.StartCoopRun(spec);
    if (err != null) { inRun = false; tr.Lock(false); }
    return err;
  }
  public void OnHostWorld(World w, LevelDef level, EnterOpts o) {
    seq++;
    snapT = 0; evBuf = new List<JObject>(); sent.Clear(); nid = 1;
    w.Player.NetId = U.Str(Me); w.Player.NetName = game.Profile.NetName;
    var guests = Players.FindAll((p) => p.Pid != Me && Loadouts.ContainsKey(p.Pid));
    for (int i = 0; i < guests.Count; i++) {
      var p = guests[i];
      double a = (i + 1) * U.TAU / (guests.Count + 1);
      var pt = w.Nav.NearestFree(w.Player.X + U.Cos(a) * 44, w.Player.Y + U.Sin(a) * 44, World.PLAYER_R, 30) ?? new[] { w.Player.X, w.Player.Y };
      var h = AddRemote(w, p.Pid, Loadouts[p.Pid], pt[0], pt[1]);
      double frac;
      if (lastHp.TryGetValue(p.Pid, out frac)) h.Hp = Math.Max(1, U.Round(h.MaxHp * frac));
    }
    // пати из 3–4 героев: в комнатах на волну больше (как у пати с союзниками)
    var dg = w.Dungeon;
    if (dg != null && w.Heroes.Count >= 3) foreach (var r in RoomsOf(dg)) if (!r.Boss) r.Waves++;
    tr.Send("all", new JObject { ["k"] = "start", ["seq"] = seq, ["L"] = LevelJ(level), ["o"] = OptsJ(o ?? new EnterOpts()), ["lang"] = Lang });
  }
  static List<Room> RoomsOf(Dungeon dg) { var l = new List<Room>(dg.All); if (dg.Trials != null) l.AddRange(dg.Trials); return l; }
  public Hero AddRemote(World w, int pid, JObject L, double x, double y) {
    var D = w.D;
    string hid = S(L["hero"]) != null && D.Heroes[S(L["hero"])] != null ? S(L["hero"]) : "hunter";
    double lvl = U.Clamp(U.Round(U.Or(N(L["lvl"]), 1)), 1, 35);
    var h = w.MakeHero(hid, x, y, true, lvl);
    h.Remote = true; h.RemotePid = pid; h.NetId = U.Str(pid);
    var pl = Players.Find((p) => p.Pid == pid);
    h.NetName = pl != null && !string.IsNullOrEmpty(pl.Name) ? pl.Name : h.Def.Name;
    var st = L["stats"] as JObject ?? new JObject();
    if (N(st["maxHp"]) > 0) h.NetStats = new HeroStatsData {
      MaxHp = U.Clamp(U.Round(N(st["maxHp"])), 1, 9999), Def = U.Clamp(N(st["def"]), 0, 500), DmgMul = U.Clamp(U.Or(N(st["dmgMul"]), 1), 0.1, 20), Speed = U.Clamp(U.Or(N(st["speed"]), 150), 60, 400), Armor = U.Clamp(U.Round(N(st["armor"])), 0, 999) };
    var tal = L["tal"] as JObject;
    if (tal != null) { h.NetTal = new OMap<double>(); foreach (var kv in tal.Properties()) if (kv.Value.Type == JTokenType.Integer || kv.Value.Type == JTokenType.Float) h.NetTal[kv.Name] = U.Clamp(N(kv.Value), 0, 2); }
    string ult = S(L["ult"]), skill = S(L["skill"]);
    h.NetUlt = ult != null && D.Skills[ult] != null && D.Skills[ult].Type == "ult" ? ult : null;
    w.RefreshHeroStats(h);
    h.Hp = h.MaxHp; h.Armor = h.MaxArmor;
    var wj = L["weapon"] as JObject;
    if (wj != null && S(wj["id"]) != null && D.Weapons[S(wj["id"])] != null) {
      var inst = new ItemInst { Id = S(wj["id"]), Plus = U.Clamp(N(wj["plus"]), 0, D.Upgrade.Max), Arch = S(wj["arch"]), Extras = new List<ExtraRoll>() };
      foreach (var t in Arr(wj["extras"])) { var e = t as JObject; if (e != null && inst.Extras.Count < 4 && S(e["k"]) != null) inst.Extras.Add(new ExtraRoll { K = S(e["k"]), V = N(e["v"]) }); }
      try { h.Weapon = ProfileService.WeaponStatsOf(w.Profile, inst); }
      catch (Exception) { /* чужое оружие не разобралось — остаётся стартовое героя */ }
    }
    h.SkillId = skill != null && D.Skills[skill] != null && D.Skills[skill].Type == "special" ? skill : h.Def.Special;
    string skin = S(L["skin"]), look = S(L["look"]);
    h.Skin = skin != null ? (skin.Length > 80 ? skin.Substring(0, 80) : skin) : null;
    // переодевание гостя: только спрайт скина этого героя из данных игры
    if (!string.IsNullOrEmpty(look)) foreach (var s in D.Sys.Skins.ValuesList()) if (s.Sprite == look && (string.IsNullOrEmpty(s.Hero) || s.Hero == h.Id)) { h.Sprite = look; break; }
    h.GearVis = null;   // доспех и шлем на героях не рисуются
    w.Heroes.Add(h);
    string mount = S(L["mount"]);
    if (!string.IsNullOrEmpty(mount) && D.Sys.Mounts[mount] != null) w.SpawnMount(mount, x + 30, y + 8, new MountOpts { Own = true, OwnerPid = U.Str(pid) });
    return h;
  }
  public void DropRemote(int pid) {
    Inputs.Remove(pid);
    var w = game.World;
    if (w == null || w.Heroes == null) return;
    var h = w.Heroes.Find((x) => x.Remote && x.RemotePid == pid);
    if (h == null) return;
    if (h.Mount != null) w.Dismount(h, false);
    w.Heroes = w.Heroes.FindAll((x) => x != h);
    w.Emit("msg", new GameEvent { Text = (!string.IsNullOrEmpty(h.NetName) ? h.NetName : h.Def.Name) + T(" покинул забег") });
  }
  int NidOf(Hero o) { if (o.Nid == 0) o.Nid = nid++; return o.Nid; }
  int NidOf(Enemy o) { if (o.Nid == 0) o.Nid = nid++; return o.Nid; }
  int NidOf(Projectile o) { if (o.Nid == 0) o.Nid = nid++; return o.Nid; }
  int NidOf(Hazard o) { if (o.Nid == 0) o.Nid = nid++; return o.Nid; }
  int NidOf(Loot o) { if (o.Nid == 0) o.Nid = nid++; return o.Nid; }
  int NidOf(Mount o) { if (o.Nid == 0) o.Nid = nid++; return o.Nid; }
  string HeroKey(Hero h) { return h.NetId ?? "n" + NidOf(h).ToString(CultureInfo.InvariantCulture); }

  // события кадра — в очередь для гостей
  public void HostEvents(List<GameEvent> evs) {
    for (int i = 0; i < evs.Count; i++) {
      var ev = evs[i];
      if (ev.Type == "bossStart") { if (ev.Boss != null) evBuf.Add(new JObject { ["type"] = "bossStart", ["boss"] = NidOf(ev.Boss) }); continue; }
      var o = EventJ(ev);
      if (o == null) continue;
      // взмах оружия следует за героем, разлёт врага рисуется из его картинки: вместо ссылок — номера
      if (ev.Src is Hero) o["srcH"] = KeyJ(HeroKey((Hero)ev.Src));
      else if (ev.Src is Enemy && ev.Src.Kind == "enemy") o["srcE"] = NidOf((Enemy)ev.Src);
      evBuf.Add(o);
    }
  }
  // Событие хозяина → JSON с теми же ключами, что у объекта события в JS; null — гостям не показывается.
  static JObject EventJ(GameEvent e) {
    var o = new JObject { ["type"] = e.Type };
    switch (e.Type) {
      case "sfx": o["name"] = J.ValOrNull(e.Name); return o;
      case "msg": o["text"] = J.ValOrNull(e.Text); return o;
      case "shake": o["power"] = R2(e.Power); return o;
      case "banner": o["text"] = J.ValOrNull(e.Text); if (e.Sub != null) o["sub"] = e.Sub; PutT(o, "small", e.Small); PutT(o, "boss", e.BossFlag); return o;
      case "dmg":
        o["x"] = R2(e.X); o["y"] = R2(e.Y);
        if (e.VText != null) o["v"] = e.VText; else o["v"] = R2(e.V);
        PutS(o, "color", e.Color); PutT(o, "crit", e.Crit); PutT(o, "small", e.Small); PutS(o, "tag", e.Tag);
        return o;
      case "fx": break;
      default: return null;
    }
    o["kind"] = J.ValOrNull(e.Kind);
    PutS(o, "color", e.Color); PutS(o, "style", e.Style); PutS(o, "el", e.El);
    if (e.Kind == "bolt" || e.Kind == "lob") {
      o["x1"] = R2(e.X1); o["y1"] = R2(e.Y1); o["x2"] = R2(e.X2); o["y2"] = R2(e.Y2);
      PutN(o, "x", e.X); PutN(o, "y", e.Y);
    } else { o["x"] = R2(e.X); o["y"] = R2(e.Y); }
    // угол 0 — тоже угол: у видов, где он есть, пишется всегда
    if (e.A != 0 || e.Kind == "atk" || e.Kind == "hit" || e.Kind == "slash" || e.Kind == "slashBig" || e.Kind == "thrust" || e.Kind == "trail") o["a"] = R2(e.A);
    PutN(o, "r", e.R); PutN(o, "w", e.W); PutN(o, "len", e.Len); PutN(o, "t", e.T); PutN(o, "n", e.N); PutN(o, "dir", e.Dir);
    PutN(o, "dur", e.Dur); PutN(o, "range", e.Range); PutN(o, "charge", e.Charge);
    PutT(o, "big", e.Big); PutT(o, "small", e.Small); PutT(o, "crit", e.Crit); PutT(o, "full", e.Full);
    return o;
  }
  public void HostTick(World w, double dt) {
    if (role != "host" || !inRun) return;
    HostEvents(w.Events);
    foreach (var h in w.Heroes) if (h.Remote) lastHp[h.RemotePid] = h.Hp / h.MaxHp;
    if ((snapT -= dt) > 0) return;
    snapT = Math.Max(snapT + SNAP_DT, SNAP_DT * 0.5);   // в среднем ровно 12 в секунду при любой частоте кадров
    var s = Snapshot(w);
    int sfx = 0;
    var ev = new JArray();
    foreach (var e in evBuf) if (S(e["type"]) != "sfx" || ++sfx <= MAX_SFX) ev.Add(e);
    s["ev"] = ev;
    evBuf = new List<JObject>();
    tr.Send("all", s);
  }
  // Снимок мира: быстрые части — всегда, медленные (сундуки, порталы, ящики, двери, ловушки) — только при изменении.
  public JObject Snapshot(World w) {
    var s = new JObject { ["k"] = "s", ["seq"] = seq, ["tm"] = R2(w.Time) };
    var a = new JArray(); foreach (var h in w.Heroes) a.Add(HeroSnap(h)); s["h"] = a;
    a = new JArray(); foreach (var e in w.Enemies) a.Add(EnemySnap(e)); s["e"] = a;
    a = new JArray();
    foreach (var p in w.Projectiles) a.Add(new JArray { NidOf(p), R1(p.X), R1(p.Y), R1(p.Vx), R1(p.Vy), R1(p.R), Or(p.ProjKind), Or(p.Color), Bit(p.Owner == "player"), Or(p.El), Or(p.Icon), Bit(p.Ghost) });
    s["p"] = a;
    a = new JArray();
    foreach (var z in w.Hazards) {
      if (z.T > 0 && z.Owner == "enemy") continue;
      a.Add(new JObject { ["n"] = NidOf(z), ["s"] = ShapeJ(z.Shape), ["c"] = Or(z.Color), ["t"] = R2(U.Or(z.T, 0)), ["t0"] = R2(U.Or(z.T0, 0)), ["ac"] = R2(U.Or(z.Active, 0)), ["ps"] = Bit(z.Persist), ["ow"] = Bit(z.Owner == "player"),
        ["bm"] = z.Beam ? (!string.IsNullOrEmpty(z.BeamColor) ? new JValue(z.BeamColor) : new JValue(true)) : new JValue(0), ["wv"] = Bit(z.Wave), ["vx"] = Bit(z.Vortex), ["ag"] = R2(U.Or(z.Age, 0)) });
    }
    s["z"] = a;
    a = new JArray();
    foreach (var l in w.LootList) a.Add(new JArray { NidOf(l), Or(l.Kind), Or(l.Id), J.Val(l.N), R1(l.X), R1(l.Y), R1(l.X0), R1(l.Y0), R1(l.Tx), R1(l.Ty), R2(l.T), R2(l.Pop), Bit(l.Weapon) });
    s["l"] = a;
    a = new JArray(); foreach (var d in w.Decoys) a.Add(new JArray { R1(d.X), R1(d.Y), R2(d.T), Or(d.Sprite), Or(d.Dir) }); s["d"] = a;
    a = new JArray(); foreach (var t in w.Turrets) a.Add(new JArray { R1(t.X), R1(t.Y), R2(t.T), Or(t.El) }); s["tu"] = a;
    a = new JArray(); foreach (var b in w.Bombs) a.Add(new JArray { R1(b.X), R1(b.Y), R2(b.T) }); s["b"] = a;
    a = new JArray();
    foreach (var m in w.Mounts) if (m.Rider == null) a.Add(new JArray { NidOf(m), m.Id, R1(m.X), R1(m.Y), m.Face < 0 ? -1 : 1, J.Val(U.Round(m.Hp)), J.Val(m.MaxHp), Bit(m.Own) });
    s["m"] = a;
    var dg = w.Dungeon;
    var slow = new JObject();
    a = new JArray(); foreach (var c in w.Chests) a.Add(new JArray { R1(c.X), R1(c.Y), Bit(c.Opened), R2(U.Or(c.OpenT, 0)), Bit(c.Rare), Bit(c.Secret), Bit(c.Stash) }); slow["c"] = a;
    a = new JArray(); foreach (var o in w.Portals) a.Add(PortalJ(o)); slow["o"] = a;
    a = new JArray(); for (int i = 0; i < w.Breakables.Count; i++) if (w.Breakables[i].Dead) a.Add(i); slow["bk"] = a;
    a = new JArray(); for (int i = 0; i < w.Breakables.Count; i++) if (w.Breakables[i].Fuse > 0) a.Add(i); slow["bf"] = a;
    a = new JArray(); if (dg != null) foreach (var r in RoomsOf(dg)) a.Add((r.Active ? 1 : 0) | (r.Cleared ? 2 : 0)); slow["rm"] = a;
    slow["fin"] = dg != null && dg.Finished ? 1 : 0;
    a = new JArray(); if (w.Traps != null) foreach (var t in w.Traps) a.Add(Or(t.State)); slow["tr"] = a;
    a = new JArray(); foreach (var n in w.Npcs) a.Add(Bit(n.Used)); slow["np"] = a;
    a = new JArray(); if (w.Revealed != null) foreach (var k in w.Revealed.Keys) a.Add(k); slow["rv"] = a;
    slow["wx"] = new JArray { Or(w.Weather), Or(w.Tide) };
    if (w.Arena != null) {
      a = new JArray(); foreach (var o in w.Arena.Objects) a.Add(ArenaJ(o));
      slow["ar"] = new JObject { ["o"] = a, ["b"] = w.Arena.Boss != null ? NidOf(w.Arena.Boss) : 0, ["wl"] = w.Arena.Water != null ? R2(w.Arena.Water.Level) : new JValue(-1) };
    } else slow["ar"] = JValue.CreateNull();
    foreach (var p in slow.Properties()) {
      string j = p.Value.ToString(Formatting.None), was;
      if (sent.TryGetValue(p.Name, out was) && was == j) continue;
      sent[p.Name] = j; s[p.Name] = p.Value.DeepClone();
    }
    if (dg != null) s["ab"] = dg.Active != null ? RoomsOf(dg).IndexOf(dg.Active) : -1;
    if (w.SurfDirty != null && w.SurfDirty.Count > 0) {   // поверхности (огонь, пепел, лужи, ток): только изменившиеся тайлы
      a = new JArray();
      var seen = new HashSet<int>();
      foreach (int i in w.SurfDirty) if (seen.Add(i)) { a.Add(i); a.Add((int)w.Surf[i]); }
      s["sf"] = a;
      w.SurfDirty.Clear();
    }
    return s;
  }
  static readonly string[] ShapeNames = { "circle", "ring", "cone", "arc", "line" };
  static JObject ShapeJ(Shape q) {
    var o = new JObject { ["kind"] = ShapeNames[(int)q.Kind], ["x"] = R2(q.X), ["y"] = R2(q.Y) };
    switch (q.Kind) {
      case ShapeKind.Circle: o["r"] = R2(q.R); break;
      case ShapeKind.Ring: o["r1"] = R2(q.R1); o["r2"] = R2(q.R2); if (q.GapW != 0) { o["gapA"] = R2(q.GapA); o["gapW"] = R2(q.GapW); } break;
      case ShapeKind.Line: o["a"] = R2(q.A); o["len"] = R2(q.Len); o["w"] = R2(q.W); break;
      default: o["r"] = R2(q.R); o["a"] = R2(q.A); o["w"] = R2(q.W); break;
    }
    return o;
  }
  static Shape ParseShape(JObject o) {
    if (o == null) return new Shape();
    int k = Array.IndexOf(ShapeNames, S(o["kind"]));
    return new Shape { Kind = (ShapeKind)Math.Max(0, k), X = N(o["x"]), Y = N(o["y"]), R = N(o["r"]), R1 = N(o["r1"]), R2 = N(o["r2"]), GapA = N(o["gapA"]), GapW = N(o["gapW"]), A = N(o["a"]), W = N(o["w"]), Len = N(o["len"]) };
  }
  static JObject PortalJ(Portal p) {
    var o = new JObject { ["kind"] = "portal", ["x"] = R2(p.X), ["y"] = R2(p.Y) };
    if (p.Label != null) o["label"] = p.Label;
    if (p.Color != null) o["color"] = p.Color;
    if (!string.IsNullOrEmpty(p.Next)) o["next"] = p.Next; else PutT(o, "next", p.NextTrue);
    PutT(o, "home", p.Home); PutT(o, "run", p.Run); PutT(o, "abyss", p.Abyss); PutT(o, "rush", p.Rush); PutT(o, "deeper", p.Deeper);
    return o;
  }
  static Portal ParsePortal(JObject o) {
    var nx = o["next"];
    return new Portal { X = N(o["x"]), Y = N(o["y"]), Label = S(o["label"]), Color = S(o["color"]), Next = S(nx), NextTrue = nx != null && nx.Type == JTokenType.Boolean && (bool)nx,
      Home = B(o["home"]), Run = B(o["run"]), Abyss = B(o["abyss"]), Rush = B(o["rush"]), Deeper = B(o["deeper"]) };
  }
  // Объект механизма арены: в JS — простые поля объекта, вложенные зона, мишень и кнопка — одним уровнем.
  static JObject ArenaJ(ArenaObj q) {
    var o = new JObject { ["kind"] = "arena", ["type"] = J.ValOrNull(q.Type), ["x"] = R2(q.X), ["y"] = R2(q.Y), ["r"] = R2(q.R), ["h"] = R2(q.H), ["t"] = R2(q.T), ["flash"] = R2(q.Flash) };
    PutS(o, "color", q.Color);
    PutN(o, "hits", q.Hits); PutN(o, "maxHits", q.MaxHits); PutN(o, "lit", q.Lit); PutN(o, "cd", q.Cd); PutN(o, "safe", q.Safe); PutN(o, "off", q.Off); PutN(o, "open", q.Open);
    PutN(o, "dry", q.Dry); PutN(o, "charged", q.Charged); PutN(o, "hp", q.Hp); PutN(o, "maxHp", q.MaxHp); PutN(o, "regrow", q.Regrow); PutN(o, "orbit", q.Orbit); PutN(o, "orbitR", q.OrbitR);
    PutN(o, "cx", q.Cx); PutN(o, "cy", q.Cy); PutN(o, "ang", q.Ang); PutN(o, "len", q.Len); PutN(o, "w", q.W); PutN(o, "R", q.SectorR); PutN(o, "ttl0", q.Ttl0); PutN(o, "idx", q.Idx); PutN(o, "order", q.Order);
    PutN(o, "speed", q.Speed);
    if (q.Ttl.HasValue) o["ttl"] = R2(q.Ttl.Value);
    PutT(o, "floor", q.Floor); PutT(o, "gone", q.Gone); PutT(o, "on", q.On); PutT(o, "moving", q.Moving); PutT(o, "active", q.Active); PutT(o, "free", q.Free);
    if (q.Zone != null) o["zone"] = new JObject { ["t"] = R2(q.Zone.T), ["active"] = R2(q.Zone.Active) };
    if (q.Proxy != null) o["proxy"] = new JObject { ["kind"] = "arenaTarget", ["type"] = J.ValOrNull(q.Proxy.Type), ["name"] = J.ValOrNull(q.Proxy.Name), ["x"] = R2(q.Proxy.X), ["y"] = R2(q.Proxy.Y), ["r"] = R2(q.Proxy.R), ["h"] = R2(q.Proxy.H) };
    if (q.Prop != null) o["prop"] = new JObject { ["kind"] = "prop", ["type"] = J.ValOrNull(q.Prop.Type), ["label"] = J.ValOrNull(q.Prop.Label), ["x"] = R2(q.Prop.X), ["y"] = R2(q.Prop.Y), ["hold"] = R2(q.Prop.Hold), ["holdT"] = R2(q.Prop.HoldT) };
    return o;
  }
  static ArenaObj ParseArena(JObject o) {
    var q = new ArenaObj { Type = S(o["type"]), X = N(o["x"]), Y = N(o["y"]), R = N(o["r"]), H = N(o["h"]), T = N(o["t"]), Flash = N(o["flash"]), Color = S(o["color"]),
      Hits = N(o["hits"]), MaxHits = N(o["maxHits"]), Lit = N(o["lit"]), Cd = N(o["cd"]), Safe = N(o["safe"]), Off = N(o["off"]), Open = N(o["open"]), Dry = N(o["dry"]), Charged = N(o["charged"]),
      Hp = N(o["hp"]), MaxHp = N(o["maxHp"]), Regrow = N(o["regrow"]), Orbit = N(o["orbit"]), OrbitR = N(o["orbitR"]), Cx = N(o["cx"]), Cy = N(o["cy"]), Ang = N(o["ang"]), Len = N(o["len"]), W = N(o["w"]),
      SectorR = N(o["R"]), Ttl0 = N(o["ttl0"]), Idx = N(o["idx"]), Order = N(o["order"]),
      Floor = B(o["floor"]), Gone = B(o["gone"]), On = B(o["on"]), Moving = B(o["moving"]), Active = B(o["active"]), Free = B(o["free"]) };
    if (Has(o, "ttl")) q.Ttl = N(o["ttl"]);
    if (o["proxy"] is JObject) q.Proxy = new Enemy { Kind = "arenaTarget" };   // рисуются деления запаса прочности
    if (o["prop"] is JObject) q.Prop = new Prop { Type = "arena" };
    return q;
  }
  static JObject StatusJ(StatusBag s) {
    var o = new JObject();
    if (s == null) return o;
    PutN(o, "burn", s.Burn); PutN(o, "poison", s.Poison); PutN(o, "slow", s.Slow); PutN(o, "shock", s.Shock); PutN(o, "curse", s.Curse); PutN(o, "stun", s.Stun); PutN(o, "toxin", s.Toxin); PutN(o, "mark", s.Mark); PutN(o, "wet", s.Wet);
    return o;
  }
  static StatusBag ParseStatus(JToken t) {
    var o = t as JObject; var s = new StatusBag();
    if (o == null) return s;
    s.Burn = N(o["burn"]); s.Poison = N(o["poison"]); s.Slow = N(o["slow"]); s.Shock = N(o["shock"]); s.Curse = N(o["curse"]); s.Stun = N(o["stun"]); s.Toxin = N(o["toxin"]); s.Mark = N(o["mark"]); s.Wet = N(o["wet"]);
    return s;
  }
  public JObject HeroSnap(Hero h) {
    var o = new JObject { ["pid"] = KeyJ(HeroKey(h)), ["id"] = h.Id };
    PutN(o, "x", h.X); PutN(o, "y", h.Y); PutN(o, "face", h.Face); PutN(o, "hp", h.Hp); PutN(o, "maxHp", h.MaxHp); PutN(o, "armor", h.Armor); PutN(o, "maxArmor", h.MaxArmor); PutN(o, "stamina", h.Stamina);
    PutN(o, "speed", h.Speed); PutN(o, "reviveT", h.ReviveT); PutN(o, "swing", h.Swing); PutN(o, "swingA", h.SwingA); PutN(o, "swingDur", h.SwingDur); PutN(o, "swingDir", h.SwingDir); PutN(o, "shot", h.Shot);
    PutN(o, "chargeT", h.ChargeT); PutN(o, "castT", h.CastT); PutN(o, "hurt", h.HurtT); PutN(o, "iframe", h.Iframe); PutN(o, "buffTime", h.BuffTime); PutN(o, "guardTime", h.GuardTime); PutN(o, "shieldHp", h.ShieldHp);
    PutN(o, "skillCd", h.SkillCd); PutN(o, "ult", h.Ult); PutN(o, "ultCd", h.UltCd); PutN(o, "potionCd", h.PotionCd); PutN(o, "rush", h.Rush); PutN(o, "swapT", h.SwapT);
    PutS(o, "dir", h.Dir); PutS(o, "castKind", h.CastKind); PutS(o, "skillId", h.SkillId); PutS(o, "ultId", h.UltId);
    PutB(o, "moving", h.Moving); PutB(o, "down", h.Down); PutB(o, "carry", h.Carry);
    PutS(o, "nm", h.NetName); PutS(o, "sk", h.Skin);
    if (!string.IsNullOrEmpty(h.Sprite) && h.Def != null && h.Sprite != h.Def.Sprite) o["sp"] = h.Sprite;
    if (h.IsCompanion && !h.Remote) o["ai"] = 1;
    if (h.Atk != null) o["atk"] = new JObject { ["kind"] = J.ValOrNull(h.Atk.Kind), ["t"] = R2(h.Atk.T), ["dur"] = R2(h.Atk.Dur), ["a"] = R2(U.Or(h.Atk.A, 0)), ["dir"] = J.Val(U.Or(h.Atk.Dir, 1)), ["el"] = J.ValOrNull(h.Atk.El) };
    if (h.Dash != null) {
      var d = new JObject { ["t"] = R2(h.Dash.T), ["dur"] = R2(h.Dash.Dur), ["roll"] = Bit(h.Dash.Roll), ["leap"] = Bit(h.Dash.Leap), ["a"] = R2(U.Or(h.Dash.A, 0)) };
      if (h.Dash.Flick) { d["fl"] = 1; d["x0"] = R2(h.Dash.X0); d["y0"] = R2(h.Dash.Y0); }   // флик: откуда перенесло — для следа у гостя
      o["dash"] = d;
    }
    var st = StatusJ(h.Status); if (st.Count > 0) o["st"] = st;
    if (h.Mount != null) o["mt"] = new JArray { h.Mount.Id, J.Val(U.Round(h.Mount.Hp)), J.Val(h.Mount.MaxHp), h.Mount.Face < 0 ? -1 : 1 };
    if (h.Weapon != null) o["w"] = new JArray { h.Weapon.Id, J.ValOrNull(h.Weapon.El), h.Weapon.Plus };
    if (h.GearVis != null) o["gv"] = new JArray { Or(h.GearVis.Armor), Or(h.GearVis.Helmet) };
    return o;
  }
  public JObject EnemySnap(Enemy e) {
    var o = new JObject { ["n"] = NidOf(e) };
    PutN(o, "x", e.X); PutN(o, "y", e.Y); PutN(o, "face", e.Face); PutN(o, "hp", e.Hp); PutN(o, "maxHp", e.MaxHp); PutN(o, "deathT", e.DeathT); PutN(o, "spawnT", e.SpawnT); PutN(o, "shieldTime", e.ShieldTime);
    PutN(o, "shieldHp", e.ShieldHp); PutN(o, "shieldMax", e.ShieldMax); PutN(o, "vulnTime", e.VulnTime); PutN(o, "jumpT", e.JumpT); PutN(o, "jumpDur", e.JumpDur); PutN(o, "windT", e.WindT); PutN(o, "windD", e.WindD);
    PutN(o, "strikeT", e.StrikeT); PutN(o, "tauntT", e.TauntT); PutN(o, "hurt", e.HurtT); PutN(o, "atkA", e.AtkA); PutN(o, "sinceSig", e.SinceSig); PutN(o, "busy", e.Busy); PutN(o, "alpha", e.Alpha);
    PutS(o, "dir", e.Dir); PutS(o, "state", e.State); PutS(o, "affix", e.Affix); PutS(o, "el", e.El);
    PutB(o, "dead", e.Dead); PutB(o, "moving", e.Moving); PutB(o, "hidden", e.Hidden); PutB(o, "shattered", e.Shattered); PutB(o, "dashing", e.Dashing); PutB(o, "revealed", e.Revealed);
    o["i"] = new JArray { Or(e.Type), Or(e.Sprite), R1(e.R), R1(e.H), Or(e.Name), Or(e.Tint), Bit(e.Elite), Bit(e.IsBoss), Bit(e.Mini), Bit(e.DecoyOf != null) };   // вид, размер, имя
    var st = StatusJ(e.Status); if (st.Count > 0) o["st"] = st;
    return o;
  }
  // Конец забега у хозяина: гостям — итог (монеты, опыт, материалы); победа — всё, поражение — только опыт.
  public void HostEnd(string reason, World w) {
    if (role != "host" || !inRun) return;
    inRun = false;
    var items = new JObject();
    foreach (var kv in w.RunStats.Items) { string k = ProfileService.ItemKind(kv.Key); if (k != "weapon" && k != "armor") items[kv.Key] = J.Val(kv.Value); }
    tr.Send("all", new JObject { ["k"] = "end", ["reason"] = reason, ["coins"] = J.Val(w.RunStats.Coins), ["xp"] = J.Val(U.Round(w.RunStats.Xp)), ["kills"] = J.Val(w.RunStats.Kills), ["items"] = items, ["time"] = J.Val(U.Round(w.RunStats.Time)) });
    tr.Lock(false);
    Changed();
  }
  // Ввод гостя для героя у хозяина: разовые нажатия — счётчиками (не теряются и не повторяются между кадрами).
  public GameInput RemoteInput(Hero h) {
    JObject r;
    if (!Inputs.TryGetValue(h.RemotePid, out r)) return new GameInput();
    if (h.NetSeen == null) h.NetSeen = new Dictionary<string, double>();
    var ad = r["ad"] as JArray; var au = r["au"];
    var o = new GameInput { MoveX = U.Clamp(N(r["mx"]), -1, 1), MoveY = U.Clamp(N(r["my"]), -1, 1), Attack = B(r["at"]), Auto = au == null || !(au.Type == JTokenType.Integer || au.Type == JTokenType.Float) || N(au) != 0,
      AimDir = ad != null && ad.Count >= 2 ? new[] { N(ad[0]), N(ad[1]) } : null };
    o.Dodge = Pressed(h, r, "dodge"); o.Skill = Pressed(h, r, "skill"); o.Ult = Pressed(h, r, "ult"); o.Potion = Pressed(h, r, "potion"); o.Interact = Pressed(h, r, "interact");
    return o;
  }
  static bool Pressed(Hero h, JObject r, string k) {
    double n = N(r[k]), was;
    if (!h.NetSeen.TryGetValue(k, out was)) { h.NetSeen[k] = n; return false; }
    if (n == was) return false;
    h.NetSeen[k] = n;
    return true;
  }

  // ---------- гость ----------
  public List<GameEvent> GuestTick(World w, double dt, GameInput inp) {
    var evs = new List<GameEvent>();
    if (role != "guest") return evs;
    // ввод → хозяину (20 раз в секунду, нажатия — счётчиками)
    if (inp.Dodge) cnt["dodge"]++;
    if (inp.Skill) cnt["skill"]++;
    if (inp.Ult) cnt["ult"]++;
    if (inp.Potion) cnt["potion"]++;
    if (inp.AttackPress && NearMount(w)) cnt["interact"]++;
    if ((inT -= dt) <= 0) {
      inT = Math.Max(inT + INPUT_DT, INPUT_DT * 0.5);
      var d = new JObject { ["k"] = "in", ["mx"] = R2(inp.MoveX), ["my"] = R2(inp.MoveY), ["at"] = Bit(inp.Attack), ["au"] = Bit(game.Profile.Settings.AutoAttack) };
      if (inp.AimDir != null) d["ad"] = new JArray { R2(inp.AimDir[0]), R2(inp.AimDir[1]) }; else d["ad"] = JValue.CreateNull();
      foreach (var kv in cnt) d[kv.Key] = kv.Value;
      tr.Send("host", d);
    }
    while (snapQ.Count > 0) {
      var s = snapQ.Dequeue();
      if (Has(s, "seq") && seqSeen.HasValue && I(s["seq"]) < seqSeen.Value) continue;
      seqSeen = I(s["seq"]);
      try {
        ApplySnap(w, s);
        foreach (var t in Arr(s["ev"])) { var e = LocalEvent(w, t as JObject); if (e != null) evs.Add(e); }
      } catch (Exception ex) { if (Errors++ < 5) U.Warn("кооп: снимок не разобрался: " + ex); }
    }
    Smooth(w, dt, inp);
    GuestRoom(w);
    evs.AddRange(w.Events);   // свои мелочи (пыль от разбитых ящиков)
    w.Events.Clear();
    return evs;
  }
  bool NearMount(World w) {
    var p = w.Player;
    return p.Mount == null && w.Mounts.Exists((m) => m.Rider == null && U.Dist(m.X, m.Y, p.X, p.Y) < 46);
  }
  GameEvent LocalEvent(World w, JObject ev) {
    if (ev == null) return null;
    string type = S(ev["type"]);
    if (type == "bossStart") { int n = I(ev["boss"]); var b = w.Enemies.Find((x) => x.Nid == n); return b != null ? new GameEvent { Type = type, Boss = b } : null; }
    if (type == "msg" && hostLang != Lang) return null;
    if (type != "fx" && type != "dmg" && type != "sfx" && type != "banner" && type != "shake" && type != "msg") return null;
    var e = new GameEvent {
      Type = type, Kind = S(ev["kind"]), Color = S(ev["color"]), Name = S(ev["name"]), Text = S(ev["text"]), Sub = S(ev["sub"]), Tag = S(ev["tag"]), Style = S(ev["style"]), El = SNe(ev["el"]),
      X = N(ev["x"]), Y = N(ev["y"]), X1 = N(ev["x1"]), Y1 = N(ev["y1"]), X2 = N(ev["x2"]), Y2 = N(ev["y2"]), R = N(ev["r"]), W = N(ev["w"]), A = N(ev["a"]), Len = N(ev["len"]), T = N(ev["t"]), N = N(ev["n"]), Dir = N(ev["dir"]),
      Dur = N(ev["dur"]), Range = N(ev["range"]), Charge = N(ev["charge"]), Power = N(ev["power"]),
      Big = B(ev["big"]), Small = B(ev["small"]), Crit = B(ev["crit"]), Full = B(ev["full"]), BossFlag = B(ev["boss"]),
    };
    var v = ev["v"];
    if (v != null && v.Type == JTokenType.String) e.VText = (string)v; else e.V = N(v);
    if (Has(ev, "srcH")) { string id = Key(ev["srcH"]); e.Src = w.Heroes.Find((h) => h.NetId == id); if (e.Src == null) return null; }
    if (Has(ev, "srcE")) { int n = I(ev["srcE"]); e.Src = w.Enemies.Find((x) => x.Nid == n); }
    if (type == "fx" && e.Kind == "atk" && e.Src == null) return null;   // взмах без героя рисовать не у кого
    if (type == "shake" && e.Power > 4) e.Power = 4;
    return e;
  }
  // Снимок хозяина → объекты мира гостя (те же поля, что у настоящих; рисуются обычным рендером).
  void ApplySnap(World w, JObject s) {
    var D = w.D;
    w.NetTime = N(s["tm"]);
    if (w.Time == 0 || Math.Abs(w.Time - w.NetTime) > 0.5) w.Time = w.NetTime;
    // герои
    var hs = new Dictionary<string, Hero>();
    foreach (var h in w.Heroes) if (h.NetId != null) hs[h.NetId] = h;
    string my = U.Str(Me);
    var heroes = new List<Hero>();
    foreach (var t in Arr(s["h"])) {
      var d = t as JObject; if (d == null) continue;
      string id = S(d["id"]), key = Key(d["pid"]);
      Hero h;
      if (key == null || !hs.TryGetValue(key, out h) || h.Id != id) {
        h = w.MakeHero(id != null && D.Heroes[id] != null ? id : "hunter", N(d["x"]), N(d["y"]), key != my);
        h.NetId = key; h.NetFresh = true;
      }
      ApplyHero(w, h, d, key == my);
      heroes.Add(h);
    }
    w.Heroes = heroes;
    var me = heroes.Find((h) => h.NetId == my);
    if (me != null) w.Player = me;
    // враги
    var es = new Dictionary<int, Enemy>();
    foreach (var e in w.Enemies) es[e.Nid] = e;
    var enemies = new List<Enemy>();
    foreach (var t in Arr(s["e"])) {
      var d = t as JObject; if (d == null) continue;
      Enemy e;
      if (!es.TryGetValue(I(d["n"]), out e)) e = MakeEnemy(D, d);
      ApplyEnemy(e, d);
      enemies.Add(e);
    }
    w.Enemies = enemies;
    // снаряды: рисунок следа сохраняется у того же снаряда
    var ps = new Dictionary<int, Projectile>();
    foreach (var p in w.Projectiles) ps[p.Nid] = p;
    var projs = new List<Projectile>();
    foreach (var a in Arr(s["p"])) {
      Projectile p; int n = I(At(a, 0));
      if (!ps.TryGetValue(n, out p)) p = new Projectile { Nid = n, Born = w.Time, HitSet = new HashSet<object>() };
      p.X = N(At(a, 1)); p.Y = N(At(a, 2)); p.Vx = N(At(a, 3)); p.Vy = N(At(a, 4)); p.R = N(At(a, 5)); p.ProjKind = S(At(a, 6)); p.Color = S(At(a, 7)); p.Owner = B(At(a, 8)) ? "player" : "enemy"; p.El = SNe(At(a, 9)); p.Icon = SNe(At(a, 10)); p.Ghost = B(At(a, 11));
      projs.Add(p);
    }
    w.Projectiles = projs;
    var zs = new Dictionary<int, Hazard>();
    foreach (var z in w.Hazards) zs[z.Nid] = z;
    var haz = new List<Hazard>();
    foreach (var t in Arr(s["z"])) {
      var d = t as JObject; if (d == null) continue;
      Hazard z; int n = I(d["n"]);
      if (!zs.TryGetValue(n, out z)) z = new Hazard { Nid = n };
      z.Shape = ParseShape(d["s"] as JObject); z.Color = SNe(d["c"]); z.T = N(d["t"]); z.T0 = N(d["t0"]); z.Active = N(d["ac"]); z.Persist = B(d["ps"]); z.Owner = B(d["ow"]) ? "player" : "enemy";
      z.Beam = B(d["bm"]); z.BeamColor = SNe(d["bm"]); z.Wave = B(d["wv"]); z.Vortex = B(d["vx"]); z.Age = N(d["ag"]);
      haz.Add(z);
    }
    w.Hazards = haz;
    var ls = new Dictionary<int, Loot>();
    foreach (var l in w.LootList) ls[l.Nid] = l;
    var loot = new List<Loot>();
    foreach (var a in Arr(s["l"])) {
      Loot l; int n = I(At(a, 0));
      if (!ls.TryGetValue(n, out l)) l = new Loot { Nid = n, Age = 0 };
      l.Kind = S(At(a, 1)); l.Id = SNe(At(a, 2)); l.N = N(At(a, 3)); l.X = N(At(a, 4)); l.Y = N(At(a, 5)); l.X0 = N(At(a, 6)); l.Y0 = N(At(a, 7)); l.Tx = N(At(a, 8)); l.Ty = N(At(a, 9)); l.T = N(At(a, 10)); l.Pop = N(At(a, 11)); l.Weapon = B(At(a, 12));
      loot.Add(l);
    }
    w.LootList = loot;
    w.Decoys = new List<Decoy>();
    foreach (var a in Arr(s["d"])) w.Decoys.Add(new Decoy { X = N(At(a, 0)), Y = N(At(a, 1)), T = N(At(a, 2)), Sprite = S(At(a, 3)), Dir = S(At(a, 4)) });
    w.Turrets = new List<Turret>();
    foreach (var a in Arr(s["tu"])) w.Turrets.Add(new Turret { X = N(At(a, 0)), Y = N(At(a, 1)), T = N(At(a, 2)), El = S(At(a, 3)) });
    w.Bombs = new List<Bomb>();
    foreach (var a in Arr(s["b"])) w.Bombs.Add(new Bomb { X = N(At(a, 0)), Y = N(At(a, 1)), T = N(At(a, 2)) });
    // свободные маунты (с всадником — у героя)
    var ms = new Dictionary<int, Mount>();
    foreach (var m in w.Mounts) if (m.Rider == null) ms[m.Nid] = m;
    var mounts = new List<Mount>();
    foreach (var a in Arr(s["m"])) {
      Mount m; int n = I(At(a, 0)); string mid = S(At(a, 1));
      if (mid == null || D.Sys.Mounts[mid] == null) continue;
      if (!ms.TryGetValue(n, out m) || m.Id != mid) m = new Mount { Nid = n, Id = mid, Def = D.Sys.Mounts[mid], X = N(At(a, 2)), Y = N(At(a, 3)) };
      m.NetTx = N(At(a, 2)); m.NetTy = N(At(a, 3)); m.Face = N(At(a, 4)); m.Hp = N(At(a, 5)); m.MaxHp = N(At(a, 6)); m.Own = B(At(a, 7));
      mounts.Add(m);
    }
    foreach (var h in w.Heroes) if (h.Mount != null) mounts.Add(h.Mount);
    w.Mounts = mounts;
    ApplySlow(w, s);
  }
  Enemy MakeEnemy(GameData D, JObject d) {
    var i = d["i"]; string type = S(At(i, 0)) ?? "";
    var def = D.Enemies[type]; var bdef = def == null ? D.Bosses[type] : null;
    string sprite = SNe(At(i, 1));
    var e = new Enemy {
      // без картинки у хозяина — мишень механизма арены: её рисует объект арены, а не враг
      Kind = sprite == null ? "arenaTarget" : "enemy", Nid = I(d["n"]), Type = type, Def = def ?? (bdef == null ? new EnemyDef() : null), BossDef = bdef,
      Sprite = sprite ?? (def != null ? def.Sprite : bdef != null ? bdef.Sprite : null), R = U.Or(N(At(i, 2)), U.Or(def != null ? def.R : bdef != null ? bdef.R : 0, 12)), H = U.Or(N(At(i, 3)), U.Or(def != null ? def.H : bdef != null ? bdef.H : 0, 40)),
      Name = SNe(At(i, 4)) ?? (def != null ? def.Name : bdef != null ? bdef.Name : ""), Tint = SNe(At(i, 5)), Elite = B(At(i, 6)), IsBoss = B(At(i, 7)), Mini = B(At(i, 8)),
      WalkT = U.Random() * 3, Alpha = 1, X = N(d["x"]), Y = N(d["y"]), NetFresh = true,
    };
    if (B(At(i, 9))) e.DecoyOf = e;   // иллюзия босса: важен сам признак
    return e;
  }
  static void ApplyEnemy(Enemy e, JObject d) {
    e.Face = N(d["face"]); e.Hp = N(d["hp"]); e.MaxHp = N(d["maxHp"]); e.DeathT = N(d["deathT"]); e.SpawnT = N(d["spawnT"]); e.ShieldTime = N(d["shieldTime"]); e.ShieldHp = N(d["shieldHp"]); e.ShieldMax = N(d["shieldMax"]);
    e.VulnTime = N(d["vulnTime"]); e.JumpT = N(d["jumpT"]); e.JumpDur = N(d["jumpDur"]); e.WindT = N(d["windT"]); e.WindD = N(d["windD"]); e.StrikeT = N(d["strikeT"]); e.TauntT = N(d["tauntT"]); e.HurtT = N(d["hurt"]);
    e.AtkA = N(d["atkA"]); e.SinceSig = N(d["sinceSig"]); e.Busy = N(d["busy"]); e.Alpha = N(d["alpha"]);
    e.Dir = S(d["dir"]); e.State = S(d["state"]); e.Affix = S(d["affix"]); e.El = S(d["el"]);
    e.Dead = B(d["dead"]); e.Moving = B(d["moving"]); e.Hidden = B(d["hidden"]); e.Shattered = B(d["shattered"]); e.Dashing = B(d["dashing"]); e.Revealed = B(d["revealed"]);
    if (e.Alpha == 0) e.Alpha = U.Or(N(d["alpha"]), 1);
    e.NetTx = N(d["x"]); e.NetTy = N(d["y"]);
    if (e.NetFresh) { e.X = e.NetTx; e.Y = e.NetTy; e.NetFresh = false; }
    e.Status = ParseStatus(d["st"]);
  }
  void ApplySlow(World w, JObject s) {
    JArray a;
    if ((a = s["c"] as JArray) != null) {
      w.Chests = new List<Chest>();
      foreach (var t in a) w.Chests.Add(new Chest { X = N(At(t, 0)), Y = N(At(t, 1)), Opened = B(At(t, 2)), OpenT = N(At(t, 3)), Rare = B(At(t, 4)), Secret = B(At(t, 5)), Stash = B(At(t, 6)) });
    }
    if ((a = s["o"] as JArray) != null) {
      w.Portals = new List<Portal>();
      foreach (var t in a) if (t is JObject) w.Portals.Add(ParsePortal((JObject)t));
    }
    if ((a = s["bk"] as JArray) != null) {
      bool dirty = false;
      foreach (var t in a) {
        int i = I(t);
        if (i < 0 || i >= w.Breakables.Count) continue;
        var b = w.Breakables[i];
        if (b.Dead) continue;
        b.Dead = true; w.BkGrid.Remove(b.Ty * w.Nav.Proc.Tw + b.Tx); dirty = true; w.Emit("fx", new GameEvent { Kind = "dust", X = b.X, Y = b.Y });
      }
      if (dirty) w.UpdateDyn();
    }
    if ((a = s["bf"] as JArray) != null) {
      var f = new HashSet<int>(); foreach (var t in a) f.Add(I(t));
      for (int i = 0; i < w.Breakables.Count; i++) w.Breakables[i].Fuse = f.Contains(i) ? 1 : 0;
    }
    var dg = w.Dungeon;
    if (dg != null) {
      var rooms = RoomsOf(dg);
      if ((a = s["rm"] as JArray) != null) for (int i = 0; i < rooms.Count; i++) { int v = I(At(a, i)); rooms[i].Active = (v & 1) != 0; rooms[i].Cleared = (v & 2) != 0; }
      if (Has(s, "ab")) { int ab = I(s["ab"]); dg.Active = ab >= 0 && ab < rooms.Count ? rooms[ab] : null; }
      if (Has(s, "fin")) dg.Finished = B(s["fin"]);
    }
    if ((a = s["tr"] as JArray) != null && w.Traps != null) for (int i = 0; i < w.Traps.Count; i++) { var st = SNe(At(a, i)); if (st != null) w.Traps[i].State = st; }
    if ((a = s["np"] as JArray) != null) for (int i = 0; i < w.Npcs.Count; i++) w.Npcs[i].Used = B(At(a, i));
    if ((a = s["sf"] as JArray) != null && w.Surf != null) for (int k = 0; k + 1 < a.Count; k += 2) { int i = I(a[k]); if (i >= 0 && i < w.Surf.Length) w.Surf[i] = (byte)I(a[k + 1]); }
    if ((a = s["rv"] as JArray) != null) {
      if (w.Revealed == null) w.Revealed = new OMap<bool>();
      foreach (var t in a) {
        string id = S(t);
        if (id == null || w.Revealed[id]) continue;
        w.Revealed[id] = true;
        var m = dg != null && dg.Map != null ? dg.Map.Find((r) => r.Id == id) : null;
        if (m != null) m.Revealed = true;
      }
    }
    if ((a = s["wx"] as JArray) != null) { string wx = SNe(At(a, 0)); if (wx != null && wx != w.Weather && w.D.Sys.Weather[wx] != null) Modes.SetWeather(w, wx, SNe(At(a, 1))); }
    var ar = s["ar"];
    if (ar != null) {
      var o = ar as JObject;
      if (o == null) w.Arena = null;
      else {
        int bn = I(o["b"]);
        var boss = w.Enemies.Find((e) => e.Nid == bn);
        var st = new ArenaState { World = w, Boss = boss, Room = dg != null ? dg.BossRoom : null, Water = N(o["wl"]) >= 0 ? new WaterState { Level = N(o["wl"]) } : null };
        foreach (var t in Arr(o["o"])) if (t is JObject) st.Objects.Add(ParseArena((JObject)t));
        w.Arena = boss != null ? st : null;   // рисунок механизмов читает босса
      }
    }
  }
  void ApplyHero(World w, Hero h, JObject d, bool mine) {
    var D = w.D;
    h.Face = N(d["face"]); h.Hp = N(d["hp"]); h.MaxHp = N(d["maxHp"]); h.Armor = N(d["armor"]); h.MaxArmor = N(d["maxArmor"]); h.Stamina = N(d["stamina"]); h.Speed = N(d["speed"]); h.ReviveT = N(d["reviveT"]);
    h.Swing = N(d["swing"]); h.SwingA = N(d["swingA"]); h.SwingDur = N(d["swingDur"]); h.SwingDir = N(d["swingDir"]); h.Shot = N(d["shot"]); h.ChargeT = N(d["chargeT"]); h.CastT = N(d["castT"]); h.HurtT = N(d["hurt"]);
    h.Iframe = N(d["iframe"]); h.BuffTime = N(d["buffTime"]); h.GuardTime = N(d["guardTime"]); h.ShieldHp = N(d["shieldHp"]); h.SkillCd = N(d["skillCd"]); h.Ult = N(d["ult"]); h.UltCd = N(d["ultCd"]); h.PotionCd = N(d["potionCd"]);
    h.Rush = N(d["rush"]); h.SwapT = N(d["swapT"]);
    h.Dir = S(d["dir"]); h.CastKind = S(d["castKind"]); h.SkillId = S(d["skillId"]); h.UltId = S(d["ultId"]);
    h.Moving = B(d["moving"]); h.Down = B(d["down"]); h.Carry = B(d["carry"]);
    h.NetTx = N(d["x"]); h.NetTy = N(d["y"]);
    if (h.NetFresh) { h.X = h.NetTx; h.Y = h.NetTy; h.NetFresh = false; }
    h.IsCompanion = !mine;
    h.NetName = SNe(d["nm"]);
    h.Skin = SNe(d["sk"]);
    string sp = SNe(d["sp"]);
    h.Sprite = sp != null && D.Sprites[sp] != null ? sp : (h.Def != null ? h.Def.Sprite : h.Sprite);
    var at = d["atk"] as JObject;
    h.Atk = at != null ? new AtkState { Kind = S(at["kind"]), T = N(at["t"]), Dur = N(at["dur"]), A = N(at["a"]), Dir = N(at["dir"]), El = S(at["el"]) } : null;
    var ds = d["dash"] as JObject;
    h.Dash = ds != null ? new DashState { T = N(ds["t"]), Dur = N(ds["dur"]), Roll = B(ds["roll"]), Leap = B(ds["leap"]), A = N(ds["a"]), Flick = B(ds["fl"]), X0 = N(ds["x0"]), Y0 = N(ds["y0"]) } : null;
    h.Status = ParseStatus(d["st"]);
    string wid = S(At(d["w"], 0));
    if (wid != null && (h.Weapon == null || h.Weapon.Id != wid) && D.Weapons[wid] != null) {
      var def = D.Weapons[wid];
      h.Weapon = new WeaponStats { Id = wid, Def = def, Cls = D.Classes[def.Cls], ClsId = def.Cls, El = SNe(At(d["w"], 1)) ?? def.El, Atk = def.Atk, Plus = I(At(d["w"], 2)), Mode = "series", SpeedK = 1, CritBonus = 0 };
    }
    var gv = d["gv"] as JArray;
    h.GearVis = gv != null ? new GearVisual { Armor = SNe(At(gv, 0)), Helmet = SNe(At(gv, 1)) } : null;
    string mt = S(At(d["mt"], 0));
    if (mt != null && D.Sys.Mounts[mt] != null) {
      if (h.Mount == null || h.Mount.Id != mt) h.Mount = new Mount { Id = mt, Def = D.Sys.Mounts[mt], Rider = h };
      h.Mount.Hp = N(At(d["mt"], 1)); h.Mount.MaxHp = N(At(d["mt"], 2)); h.Mount.Face = N(At(d["mt"], 3)); h.Mount.X = h.X; h.Mount.Y = h.Y;
    } else h.Mount = null;
  }
  // Между снимками: плавное движение к положению у хозяина, свой герой — сразу по вводу.
  void Smooth(World w, double dt, GameInput inp) {
    double k = 1 - U.Exp(-14 * dt); var me = w.Player;
    w.Time += dt;
    double mx = U.Or(inp.MoveX, 0), my = U.Or(inp.MoveY, 0), ml = U.Hypot(mx, my);
    if (ml > 1) { mx /= ml; my /= ml; }
    for (int i = 0; i < w.Heroes.Count; i++) {
      var h = w.Heroes[i];
      if (h.NetId == null) continue;   // первый снимок ещё не пришёл: положения у хозяина нет (в JS — NaN)
      double ox = h.X, oy = h.Y;
      if (h == me && !h.Down && h.Dash == null) {
        if (ml > 0.12) {
          double sp = U.Or(h.Speed, 160) * (h.Mount != null ? h.Mount.Def.Speed : 1) * (h.Swing > 0 || h.Shot > 0 ? 0.8 : 1) * (h.Status.Slow > 0 ? 0.45 : 1);
          w.Nav.Move(h, mx * sp * dt, my * sp * dt);
          if (h.Swing <= 0 && h.Shot <= 0) { h.Face = U.Atan2(my, mx); h.Dir = DirOf(h.Face); }
        }
        double err = U.Dist(h.X, h.Y, h.NetTx, h.NetTy);
        if (err > 90) { h.X = h.NetTx; h.Y = h.NetTy; }
        else { double c = 1 - U.Exp(-(ml > 0.12 ? 4 : 9) * dt); h.X += (h.NetTx - h.X) * c; h.Y += (h.NetTy - h.Y) * c; }
      } else if (h.Dash != null && h.Dash.Flick) { h.X = h.NetTx; h.Y = h.NetTy; }   // флик — перенос сразу, без плавного догона
      else { h.X += (h.NetTx - h.X) * k; h.Y += (h.NetTy - h.Y) * k; }
      if (h == me) h.Moving = ml > 0.12 || U.Hypot(h.X - ox, h.Y - oy) > 0.3;
      if (h.Moving) h.WalkT += dt * Math.Sqrt(U.Or(h.Speed, 160) / 120);
      h.Swing = Dec(h.Swing, dt); h.Shot = Dec(h.Shot, dt); h.CastT = Dec(h.CastT, dt); h.HurtT = Dec(h.HurtT, dt); h.Iframe = Dec(h.Iframe, dt); h.SwapT = Dec(h.SwapT, dt);
      if (h.Atk != null && (h.Atk.T += dt) > h.Atk.Dur) h.Atk = null;
      if (h.Dash != null && (h.Dash.T -= dt) <= 0) h.Dash = null;
      if (h.Mount != null) { h.Mount.X = h.X; h.Mount.Y = h.Y; h.Mount.WalkT = h.WalkT; h.Mount.Moving = h.Moving; }
    }
    foreach (var e in w.Enemies) {
      e.X += (e.NetTx - e.X) * k; e.Y += (e.NetTy - e.Y) * k;
      if (e.Moving) e.WalkT += dt;
      if (e.Dead) e.DeathT = Dec(e.DeathT, dt);
      e.SpawnT = Dec(e.SpawnT, dt);
      e.HurtT = Dec(e.HurtT, dt);
      // замах (WindT — до удара) и выпад идут и между снимками; оглушённый на замахе ждёт, как у хозяина
      if (!(e.State == "windup" && e.Status.Stun > 0)) e.WindT = Dec(e.WindT, dt);
      e.StrikeT = Dec(e.StrikeT, dt);
    }
    foreach (var p in w.Projectiles) { p.X += p.Vx * dt; p.Y += p.Vy * dt; }
    foreach (var z in w.Hazards) { z.Age += dt; z.T = Dec(z.T, dt); }
    foreach (var l in w.LootList) { if (l.T < l.Pop) l.T = Math.Min(l.Pop, l.T + dt); l.Age += dt; }
    foreach (var m in w.Mounts) if (m.Rider == null && m.NetTx.HasValue) { m.X += (m.NetTx.Value - m.X) * k; m.Y += (m.NetTy.Value - m.Y) * k; }
    foreach (var c in w.Chests) if (c.Opened) c.OpenT += dt;
  }
  static double Dec(double v, double dt) { return v > 0 ? Math.Max(0, v - dt) : v; }
  static string DirOf(double a) { double c = U.Cos(a), s = U.Sin(a); return Math.Abs(c) > Math.Abs(s) * 1.05 ? (c > 0 ? "right" : "left") : (s > 0 ? "down" : "up"); }
  // мини-карта и темнота по своему герою (часть dungeon.Update, без логики уровня)
  static void GuestRoom(World w) {
    var dg = w.Dungeon; var p = w.Player;
    if (dg == null || dg.Map == null) return;
    var cur = dg.Map.Find((r) => p.X >= r.Rect[0] && p.X < r.Rect[2] && p.Y >= r.Rect[1] && p.Y < r.Rect[3]);
    dg.Current = cur;
    if (cur != null) cur.Visited = true;
    w.InDark = cur != null && ((w.Nav.Proc.DarkRooms != null && w.Nav.Proc.DarkRooms.Contains(cur.Id)) || (w.AllDark && cur.Type == "combat"));
  }
}

}
