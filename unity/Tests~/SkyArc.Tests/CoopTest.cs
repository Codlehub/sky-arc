// Кооператив C# (CoopSession, CoopNet, UnityWebSocket, UnityNetHttp):
//  1) хозяин и два гостя C# через очереди в памяти (порт tools/coop_test.js, каждое сообщение — через JSON);
//  2) сообщения хозяина C# против хозяина JS: тот же seed, профили и ввод — те же JSON (coop_peer.js parity);
//  3) кросс-игра через настоящий server/coop_server.js: хозяин JS ↔ гость C#, хозяин C# ↔ гость JS, рекорды (coop_peer.js serve).
// Запуск: dotnet run -c Release -- coop [memory | parity | live]      нужен node
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.UnityRt;

namespace SkyArc.Tests {

public static class CoopTest {
  static GameData D;
  static readonly Checker C = new Checker();
  static int warns;

  public static int Run(string[] args) {
    D = TestUtil.LoadData();
    ProfileService.Init(D); Combat.Init(D);
    var oldWarn = U.Warn;
    U.Warn = (s) => { warns++; if (warns < 6) Console.WriteLine("     warn: " + s.Split('\n')[0]); };
    var only = new HashSet<string>(args);
    try {
      if (only.Count == 0 || only.Contains("memory")) Memory();
      if (only.Count == 0 || only.Contains("parity")) Parity();
      if (only.Count == 0 || only.Contains("live")) Live();
    } catch (Exception e) { C.Check("ИСКЛЮЧЕНИЕ", false, e.ToString()); }
    finally { U.Warn = oldWarn; }
    C.Check("кооператив: сообщения разбираются без предупреждений", warns == 0, "предупреждений " + warns);
    Console.WriteLine(C.Fails == 0 ? "Все проверки кооператива C# пройдены: " + C.Total : "Ошибок кооператива: " + C.Fails + " из " + C.Total);
    return C.Fails == 0 ? 0 : 1;
  }

  // ---------- общее ----------
  sealed class Ui : IGameUI {
    public int Atk, AtkSrc, Death, Sfx, BossStart, Scenes;
    public readonly List<string> Banners = new List<string>();
    public void OnScene(string scene, World w) { Scenes++; }
    public void OnEvents(List<GameEvent> events) {
      foreach (var e in events) {
        if (e.Type == "fx" && e.Kind == "atk") { Atk++; if (e.Src is Hero) AtkSrc++; }
        if (e.Type == "fx" && e.Kind == "death") Death++;
        if (e.Type == "sfx") Sfx++;
        if (e.Type == "bossStart" && e.Boss != null) BossStart++;
      }
    }
    public void OpenPanel(string action, Body obj) { }
    public void ShowReward(GameEvent ev) { }
    public void OnRunEnd(string reason, RunStats stats, LevelDef level, List<string> lost) { }
    public void ShowBlessing(GameEvent ev) { }
    public void Achievement(AchievementDef a) { }
    public void Banner(string text, string sub) { Banners.Add(text); }
    public Enemy Boss { get; set; }
  }
  static ProfileData Prof(string hero, double lvl, string name) {
    var p = ProfileService.Fresh();
    foreach (var l in D.LevelOrder) p.Cleared[l] = new ClearedData { Count = 1, Best = 1 };
    if (!p.OwnedHeroes.Contains(hero)) p.OwnedHeroes.Add(hero);
    p.ActiveHero = hero; p.HeroProg[hero] = new HeroProgress { Level = lvl, Xp = 0 };
    string best = U.StableSort(D.Weapons.Keys.FindAll((id) => D.Weapons[id].Cls == "sword"), (a, b) => U.Cmp(D.Weapons[b].Atk, D.Weapons[a].Atk))[0];
    var wi = ProfileService.AddInstance(p, best); wi.Plus = 5; p.Equip.Weapon = wi.Uid; p.Sets[0].Weapon = wi.Uid;
    p.Settings.DevSeason = "off"; p.Settings.DevMoney = false; p.TutorialDone = true; p.NetName = name;
    return p;
  }
  static Game NewGame(string hero, double lvl, string name, out Ui ui) {
    ui = new Ui();
    var g = new Game(D, new MemoryStorage(), ui) { Profile = Prof(hero, lvl, name) };
    g.StartHub();
    return g;
  }
  sealed class BotState { public World W; public FlowField Flow; public double T; }
  static GameInput BotInput(Game g, BotState st) {
    var w = g.World; var p = w.Player; var dg = w.Dungeon;
    var inp = new GameInput();
    if (dg == null) return inp;
    if (st.W != w) { st.W = w; st.Flow = new FlowField(w.Nav, World.PLAYER_R); st.T = 0; }
    Body tgt = dg.Active != null ? (Body)w.Enemies.Find((e) => !e.Dead && !U.Truthy(e.SpawnT)) : dg.Objective;
    if (tgt != null) {
      double dx, dy; bool has;
      if (dg.Active != null) {
        if ((st.T -= 1.0 / 30) <= 0) { st.T = 0.4; st.Flow.Build(tgt.X, tgt.Y); }
        has = st.Flow.Dir(p.X, p.Y, out dx, out dy);
        if (U.Dist(p.X, p.Y, tgt.X, tgt.Y) < 30 || !has) { double a = U.AngTo(p.X, p.Y, tgt.X, tgt.Y); dx = -U.Sin(a); dy = U.Cos(a); has = true; }
      } else has = dg.ObjectiveDir(out dx, out dy);
      if (has) { inp.MoveX = dx; inp.MoveY = dy; }
    }
    bool near = w.Enemies.Exists((e) => !e.Dead && !U.Truthy(e.SpawnT) && U.Dist(p.X, p.Y, e.X, e.Y) < 200);
    inp.Attack = near; inp.Skill = near; inp.Ult = near;
    return inp;
  }
  static GameInput FollowInput(Game g, string hostKey) {
    var w = g.World; var me = w.Player; var h = w.Heroes.Find((x) => x.NetId == hostKey);
    var inp = new GameInput();
    if (h == null || me == null || h == me) return inp;
    double d = U.Dist(me.X, me.Y, h.X, h.Y);
    inp.Attack = true;
    if (d >= 50) { inp.MoveX = (h.X - me.X) / d; inp.MoveY = (h.Y - me.Y) / d; }
    return inp;
  }
  // что построено из seed (mapSig из coop_peer.js)
  static JObject MapSig(World w) {
    Func<double, double> r = (v) => U.Round(v * 100) / 100;
    var bk = new JArray(); foreach (var b in w.Breakables) bk.Add(new JArray { b.Type, b.Tx, b.Ty });
    var np = new JArray(); foreach (var n in w.Npcs) np.Add(new JArray { n.Id, J.Val(r(n.X)), J.Val(r(n.Y)) });
    var tr = new JArray(); foreach (var t in w.Traps) tr.Add(new JArray { t.Kind, t.Tx, t.Ty });
    var rm = new JArray(); foreach (var q in w.Dungeon.All) rm.Add(new JArray { q.Id, J.Val(q.Waves) });
    return new JObject { ["deco"] = w.Nav.Proc.Deco.Count, ["bk"] = bk, ["npcs"] = np, ["traps"] = tr, ["rooms"] = rm, ["level"] = w.Level.Name, ["mode"] = w.Mode, ["tier"] = J.Val(w.Tier), ["seed"] = w.SeedUsed.HasValue ? new JValue(w.SeedUsed.Value) : JValue.CreateNull() };
  }
  // без волн: у гостя надбавки «+1 волна» за большую пати нет ни в JS, ни здесь (волны считает хозяин)
  static bool SameMap(JObject a, JObject b) {
    a = (JObject)a.DeepClone(); b = (JObject)b.DeepClone();
    foreach (var o in new[] { a, b }) foreach (JArray q in (JArray)o["rooms"]) q.RemoveAt(1);
    return Eq(a, b, "", out _);
  }

  // ---------- сравнение JSON ----------
  static bool IsNum(JToken t) { return t.Type == JTokenType.Integer || t.Type == JTokenType.Float; }
  static bool Empty(JToken t) { return t == null || t.Type == JTokenType.Null || (t.Type == JTokenType.Boolean && !(bool)t); }
  static bool Eq(JToken a, JToken b, string path, out string where) {
    where = null;
    if (a is JObject && b is JObject) {
      var keys = new HashSet<string>(((JObject)a).Properties().Select((p) => p.Name)); keys.UnionWith(((JObject)b).Properties().Select((p) => p.Name));
      foreach (var k in keys) {
        JToken x = a[k], y = b[k];
        if (x == null || y == null) { where = path + "." + k + ": " + (x == null ? "нет ключа" : x.ToString(Formatting.None)) + " ≠ " + (y == null ? "нет ключа" : y.ToString(Formatting.None)); return false; }
        if (!Eq(x, y, path + "." + k, out where)) return false;
      }
      return true;
    }
    if (a is JArray && b is JArray) {
      JArray x = (JArray)a, y = (JArray)b;
      if (x.Count != y.Count) { where = path + ": длина " + x.Count + " ≠ " + y.Count; return false; }
      for (int i = 0; i < x.Count; i++) if (!Eq(x[i], y[i], path + "[" + i + "]", out where)) return false;
      return true;
    }
    if (a != null && b != null && IsNum(a) && IsNum(b)) { if ((double)a == (double)b) return true; }
    else if (a != null && b != null && a.Type == b.Type && JToken.DeepEquals(a, b)) return true;
    where = path + ": " + (a == null ? "—" : a.ToString(Formatting.None)) + " ≠ " + (b == null ? "—" : b.ToString(Formatting.None));
    return false;
  }
  // события: у JS есть ключи со значением false и null, у C# они не пишутся
  static JToken Norm(JToken t) {
    var o = t as JObject;
    if (o == null) return t;
    var r = new JObject();
    foreach (var p in o.Properties()) if (!Empty(p.Value) && !(IsNum(p.Value) && (double)p.Value == 0)) r[p.Name] = p.Value.DeepClone();
    return r;
  }

  // ---------- 1. в памяти ----------
  sealed class Wire {
    public readonly Dictionary<int, Queue<KeyValuePair<int, string>>> Q = new Dictionary<int, Queue<KeyValuePair<int, string>>>();
    public readonly Dictionary<string, long> Bytes = new Dictionary<string, long>(), Counts = new Dictionary<string, long>();
    public List<int> Pids = new List<int>();
    public int WindSfx;
    public bool Locked;
  }
  sealed class WireTr : ICoopTransport {
    readonly Wire w; readonly int pid;
    public WireTr(Wire w, int pid) { this.w = w; this.pid = pid; w.Q[pid] = new Queue<KeyValuePair<int, string>>(); }
    public void Send(string to, JObject d) {
      string json = d.ToString(Formatting.None), k = (string)d["k"];
      long v; w.Bytes.TryGetValue(k, out v); w.Bytes[k] = v + Encoding.UTF8.GetByteCount(json); w.Counts.TryGetValue(k, out v); w.Counts[k] = v + 1;
      if (k == "s") foreach (var e in (JArray)d["ev"]) if ((string)e["type"] == "sfx" && (string)e["name"] == "e_wind") w.WindSfx++;
      foreach (int t in to == "all" ? w.Pids.Where((p) => p != pid).ToList() : new List<int> { to == "host" ? 1 : int.Parse(to) }) if (w.Q.ContainsKey(t)) w.Q[t].Enqueue(new KeyValuePair<int, string>(pid, json));
    }
    public void Lock(bool on) { w.Locked = on; }
    public void Leave() { }
  }
  static void Deliver(Wire w, int pid, CoopSession c) { var q = w.Q[pid]; while (q.Count > 0) { var m = q.Dequeue(); c.OnMessage(m.Key, DataLoader.ParseObj(m.Value)); } }

  static void Memory() {
    Console.WriteLine("— хозяин и гости C# в памяти");
    U.RandomSource = new SystemRandomSource();
    Ui hu, gu, g2u;
    Game host = NewGame("hunter", 30, "Хозяин", out hu), guest = NewGame("fox", 20, "Лиса", out gu), g2 = NewGame("golem", 12, "Голем", out g2u);
    var wire = new Wire { Pids = new List<int> { 1, 2, 3 } };
    var hc = new CoopSession(host, new WireTr(wire, 1)); var gc = new CoopSession(guest, new WireTr(wire, 2)); var g2c = new CoopSession(g2, new WireTr(wire, 3));
    host.Coop = hc; guest.Coop = gc; g2.Coop = g2c;
    Func<List<CoopPlayer>> players = () => new List<CoopPlayer> { new CoopPlayer { Pid = 1, Name = "Хозяин", Host = true }, new CoopPlayer { Pid = 2, Name = "Лиса" }, new CoopPlayer { Pid = 3, Name = "Голем" } };
    hc.Joined("TEST", 1, true, players()); gc.Joined("TEST", 2, false, players()); g2c.Joined("TEST", 3, false, players());
    Deliver(wire, 1, hc); Deliver(wire, 2, gc); Deliver(wire, 3, g2c);
    C.Check("хозяин получил снаряжение гостей", (string)hc.Loadouts[2]["hero"] == "fox" && (string)hc.Loadouts[3]["hero"] == "golem" && (double)hc.Loadouts[2]["stats"]["maxHp"] > 0);
    C.Check("гости видят, кто каким героем идёт", gc.Players.Find((p) => p.Pid == 1).Hero == "hunter" && gc.Players.Find((p) => p.Pid == 3).Hero == "golem");
    C.Check("хозяин начинает забег", hc.HostStart(new CoopRunSpec { Mode = "story", Lid = "1.1" }) == null && host.Scene == "dungeon" && wire.Locked);
    var hw = host.World; var fox = hw.Heroes.Find((h) => h.RemotePid == 2);
    C.Check("в мире хозяина герои гостей со своими статами, оружием и ультой", hw.Heroes.Count == 3 && fox != null && fox.Id == "fox" && fox.MaxHp == (double)gc.Loadout()["stats"]["maxHp"] && fox.Weapon.Id == (string)gc.Loadout()["weapon"]["id"] && fox.UltId == ProfileService.UltOf(guest.Profile, "fox"));
    Deliver(wire, 2, gc); Deliver(wire, 3, g2c);
    C.Check("гость строит тот же уровень из seed", guest.World.CoopGuest && guest.Scene == "dungeon" && SameMap(MapSig(hw), MapSig(guest.World)) && SameMap(MapSig(hw), MapSig(g2.World)));
    C.Check("у гостя нет своей логики уровня — только снимки", guest.World.Enemies.Count == 0 && guest.World.Dungeon.Active == null);

    var bst = new BotState(); double fx0 = fox.X, fy0 = fox.Y, maxErr = 0, windDiff = 0;
    int samples = 0, far = 0, sawEnemies = 0, sawProj = 0, errs = 0, diffBig = 0, diffN = 0, sawWind = 0, windPairs = 0, windOff = 0, pendLeak = 0;
    for (int f = 0; f < 1200; f++) {
      try {
        foreach (var h in host.World.Heroes) h.Hp = h.MaxHp;
        host.Update(1.0 / 30, BotInput(host, bst));
        Deliver(wire, 2, gc); Deliver(wire, 3, g2c);
        guest.Update(1.0 / 30, FollowInput(guest, "1")); g2.Update(1.0 / 30, FollowInput(g2, "1"));
        Deliver(wire, 1, hc);
      } catch (Exception e) { if (errs++ < 3) Console.WriteLine("     " + TestUtil.FirstLines(e, 4)); }
      var gw = guest.World;
      foreach (var ge in gw.Enemies) {
        if (!(ge.WindT > 0) || ge.Dead) continue;
        sawWind++;
        var he = host.World.Enemies.Find((x) => x.Nid == ge.Nid);
        if (he != null && he.WindT > 0) { windPairs++; double dw = Math.Abs(he.WindT - ge.WindT); windDiff = Math.Max(windDiff, dw); if (dw > 0.15) windOff++; }
      }
      if (gw.Hazards.Exists((z) => z.T > 0 && z.Owner == "enemy")) pendLeak++;
      if (f > 60 && f % 15 == 0) {
        var mine = gw.Player; var real = host.World.Heroes.Find((h) => h.RemotePid == 2);
        double d = U.Dist(mine.X, mine.Y, real.X, real.Y); samples++; if (d > 60) far++; maxErr = Math.Max(maxErr, d);
        if (gw.Enemies.Exists((e) => !e.Dead)) sawEnemies++;
        if (gw.Projectiles.Count > 0) sawProj++;
        diffN++; if (Math.Abs(gw.Enemies.Count((e) => !e.Dead) - host.World.Enemies.Count((e) => !e.Dead)) > 2) diffBig++;
      }
    }
    C.Check("кадры хозяина и гостей без ошибок", errs == 0 && hc.Errors + gc.Errors + g2c.Errors == 0);
    var foxNow = host.World.Heroes.Find((h) => h.RemotePid == 2);
    C.Check("ввод гостя двигает его героя у хозяина", foxNow != null && U.Dist(foxNow.X, foxNow.Y, fx0, fy0) > 100);
    C.Check("свой герой у гостя совпадает с героем у хозяина", far / (double)Math.Max(1, samples) < 0.1, "дальше 60 px — " + far + " из " + samples + ", макс. " + TestUtil.Fmt(maxErr));
    C.Check("гость видит врагов и снаряды", sawEnemies > 5 && sawProj > 0, "враги " + sawEnemies + ", снаряды " + sawProj);
    C.Check("враги у гостя и хозяина совпадают", diffBig / (double)Math.Max(1, diffN) < 0.15, diffBig + " из " + diffN);
    C.Check("замах: то же время до удара, что у хозяина", sawWind > 20 && windPairs > 10 && windOff / (double)windPairs < 0.1, "кадров " + sawWind + ", расхождений " + windOff + " из " + windPairs + ", макс. " + windDiff.ToString("F2", CultureInfo.InvariantCulture));
    C.Check("замах: зоны до удара гостю не уходят, звук замаха — уходит", pendLeak == 0 && wire.WindSfx > 0, "звуков " + wire.WindSfx);
    var hwNow = host.World;
    int gi = Array.FindIndex(hwNow.Surf, (v) => v == Env.S_GRASS);
    if (gi >= 0) Env.Ignite(hwNow, gi);
    int wi2 = Env.TileOf(hwNow, hwNow.Player.X, hwNow.Player.Y); Env.Soak(hwNow, wi2, 1);
    for (int f = 0; f < 6; f++) { host.Update(1.0 / 30, new GameInput()); Deliver(wire, 2, gc); guest.Update(1.0 / 30, new GameInput()); Deliver(wire, 1, hc); }
    C.Check("окружение у гостя: огонь и лужи хозяина видны", (gi < 0 || guest.World.Surf[gi] == hwNow.Surf[gi]) && guest.World.Surf[wi2] == hwNow.Surf[wi2]);
    C.Check("эффекты хозяина у гостя: взмахи привязаны к героям, разлёт врагов", gu.Atk > 20 && gu.AtkSrc == gu.Atk && gu.Death > 0, "взмахов " + gu.Atk + ", гибелей " + gu.Death);
    C.Check("снимков 12 в секунду, средний размер до 12 КБ", wire.Counts["s"] >= 450 && wire.Bytes["s"] / wire.Counts["s"] < 12000, wire.Counts["s"] + " снимков, " + wire.Bytes["s"] / wire.Counts["s"] + " байт");
    C.Check("ввод гостя — 20 раз в секунду, маленький", wire.Counts["in"] >= 2 * 750 && wire.Bytes["in"] / wire.Counts["in"] < 220, wire.Counts["in"] + " сообщений, " + wire.Bytes["in"] / wire.Counts["in"] + " байт");
    C.Check("у гостя камера на своём герое, рядом игроки с именами", guest.World.Player.NetId == "2" && !guest.World.Player.IsCompanion && guest.World.Heroes.Exists((h) => h.NetId == "1" && h.NetName == "Хозяин"));
    double c0 = guest.Profile.Coins; string xp0 = U.Str(guest.Profile.HeroProg["fox"].Level) + "/" + U.Str(guest.Profile.HeroProg["fox"].Xp);
    host.World.RunStats.Coins += 100; host.World.RunStats.Xp += 500;
    host.LeaveDungeon("win");
    Deliver(wire, 2, gc); Deliver(wire, 3, g2c);
    C.Check("конец забега: гость в хабе с наградой и опытом", guest.Scene == "hub" && guest.Profile.Coins > c0 && xp0 != U.Str(guest.Profile.HeroProg["fox"].Level) + "/" + U.Str(guest.Profile.HeroProg["fox"].Xp) && gu.Banners.Count > 0);
    C.Check("комната снова открыта", !hc.InRun && hc.Role == "host" && !wire.Locked);
    // снаряжение в лобби обновляется раз в 3 с
    guest.Profile.ActiveHero = "hunter";
    for (int f = 0; f < 120; f++) guest.Update(1.0 / 30, new GameInput());
    Deliver(wire, 1, hc);
    C.Check("гость сменил героя в лобби — хозяин узнал", (string)hc.Loadouts[2]["hero"] == "hunter");
    guest.Profile.ActiveHero = "fox";
    for (int f = 0; f < 120; f++) guest.Update(1.0 / 30, new GameInput());
    Deliver(wire, 1, hc);
    hc.HostStart(new CoopRunSpec { Mode = "story", Lid = "1.2" });
    Deliver(wire, 2, gc); Deliver(wire, 3, g2c);
    for (int f = 0; f < 60; f++) { host.Update(1.0 / 30, BotInput(host, bst)); Deliver(wire, 2, gc); Deliver(wire, 3, g2c); guest.Update(1.0 / 30, new GameInput()); g2.Update(1.0 / 30, new GameInput()); Deliver(wire, 1, hc); }
    g2.LeaveDungeon("leave");
    Deliver(wire, 1, hc);
    C.Check("гость ушёл — его герой исчез у хозяина, гость в хабе", !host.World.Heroes.Exists((h) => h.RemotePid == 3) && g2.Scene == "hub" && host.World.Heroes.Exists((h) => h.RemotePid == 2));
    // следующий уровень забега: гость переходит вместе с хозяином
    host.NextLevel("1.3"); Deliver(wire, 2, gc);
    C.Check("следующий уровень: гость переходит за хозяином", guest.World.CoopGuest && guest.World.Level.Id == "1.3" && SameMap(MapSig(host.World), MapSig(guest.World)));
    host.LeaveDungeon("dead"); Deliver(wire, 2, gc);
    C.Check("поражение — гость в хабе", guest.Scene == "hub");
    wire.Pids = new List<int> { 1, 2 };
    hc.HostStart(new CoopRunSpec { Mode = "rift" }); Deliver(wire, 2, gc);
    C.Check("разлом: у гостя тот же уровень и карта", guest.World.CoopGuest && guest.World.Level.Name == host.World.Level.Name && SameMap(MapSig(host.World), MapSig(guest.World)));
    // связь пропала у гостя
    string toast = null; gc.Toast = (s) => toast = s;
    gc.Closed("disconnect");
    C.Check("связь пропала: гость в хабе с сообщением", guest.Scene == "hub" && gc.Role == null && toast != null);
    // новый хозяин: нумерация снимков с единицы не мешает
    var host2 = NewGame("hunter", 10, "Второй", out _); var h2c = new CoopSession(host2, new WireTr(wire, 1)); host2.Coop = h2c;
    h2c.Joined("NEW1", 1, true, players().Take(2).ToList()); gc.Joined("NEW1", 2, false, players().Take(2).ToList());
    Deliver(wire, 1, h2c); h2c.HostStart(new CoopRunSpec { Mode = "story", Lid = "1.1" }); Deliver(wire, 2, gc);
    for (int f = 0; f < 30; f++) { host2.Update(1.0 / 30, new GameInput()); Deliver(wire, 2, gc); guest.Update(1.0 / 30, new GameInput()); Deliver(wire, 1, h2c); }
    C.Check("гость в комнате другого хозяина видит его снимки", guest.World.Heroes.Count == 2 && guest.World.Heroes.Exists((h) => h.NetName == "Второй"));
    h2c.Closed("disconnect");
    C.Check("связь пропала у хозяина: герои гостей уходят, забег идёт дальше", host2.Scene == "dungeon" && host2.World.Heroes.Count == 1 && host2.World.CoopHost == null && h2c.Role == null);
    for (int f = 0; f < 30; f++) host2.Update(1.0 / 30, new GameInput());
    // чужой мусор не роняет игру
    var junk = NewGame("hunter", 10, "Мусор", out _); var jc = new CoopSession(junk, new WireTr(wire, 2)); junk.Coop = jc;
    jc.Joined("JUNK", 2, false, players().Take(2).ToList());
    jc.OnMessage(1, JObject.Parse("{\"k\":\"lobby\",\"players\":[1,null,{\"pid\":\"x\"}]}"));
    jc.OnMessage(1, (JObject)hwStart(wire, hc, host));
    foreach (var s in new[] { "{\"k\":\"s\"}", "{\"k\":\"s\",\"seq\":1,\"tm\":\"x\",\"h\":[null,5,{}],\"e\":[{\"n\":\"a\",\"i\":7}],\"p\":[[]],\"z\":[{\"n\":1}],\"l\":[0],\"ar\":{\"o\":[3]},\"bk\":[-5,99999],\"sf\":[1],\"wx\":[\"нет\"],\"ev\":[{\"type\":\"fx\",\"kind\":\"atk\"},7]}", "{\"k\":\"end\",\"items\":5}" }) {
      jc.OnMessage(1, JObject.Parse(s)); junk.Update(1.0 / 30, new GameInput { MoveX = 1 });
    }
    C.Check("испорченные сообщения не роняют гостя", junk.Scene == "hub");
    U.RandomSource = new SystemRandomSource();
  }
  // сообщение «start» хозяина для проверки мусора
  static JObject hwStart(Wire wire, CoopSession hc, Game host) {
    foreach (int k in wire.Q.Keys.ToList()) wire.Q[k].Clear();
    hc.HostStart(new CoopRunSpec { Mode = "story", Lid = "1.1" });
    foreach (var m in wire.Q[2]) if (m.Value.StartsWith("{\"k\":\"start\"")) return DataLoader.ParseObj(m.Value);
    throw new Exception("нет start");
  }

  // ---------- 2. против JS ----------
  sealed class ConstRandom : IRandomSource { public double Next() { return 0.5; } }
  sealed class LogTr : ICoopTransport {
    public readonly List<JObject> Out = new List<JObject>();
    public int F;
    public void Send(string to, JObject d) { Out.Add(new JObject { ["f"] = F, ["to"] = to, ["d"] = DataLoader.ParseObj(d.ToString(Formatting.None)) }); }
    public void Lock(bool on) { Out.Add(new JObject { ["f"] = F, ["lock"] = on }); }
    public void Leave() { }
  }
  static string PeerScript() {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, "coop_peer.js"))) d = d.Parent;
    if (d == null) throw new Exception("Не найден coop_peer.js");
    return Path.Combine(d.FullName, "coop_peer.js");
  }
  static void Parity() {
    Console.WriteLine("— сообщения хозяина C# против JS");
    string file = Path.Combine(Path.GetTempPath(), "skyarc_coop_ref_" + Guid.NewGuid().ToString("N") + ".json");
    using (var p = Process.Start(new ProcessStartInfo("node", "\"" + PeerScript() + "\" parity \"" + file + "\"") { UseShellExecute = false })) { p.WaitForExit(); if (p.ExitCode != 0) throw new Exception("coop_peer.js parity: код " + p.ExitCode); }
    JObject rf; try { rf = DataLoader.ParseObj(File.ReadAllText(file)); } finally { File.Delete(file); }
    var oldNow = U.NowMs; var oldRnd = U.RandomSource; var oldLocal = U.LocalTime;
    long now = (long)rf["now"]; double dt = (double)rf["dt"];
    U.NowMs = () => now; U.RandomSource = new ConstRandom(); U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
    try { foreach (JObject run in (JArray)rf["runs"]) ParityRun(run, dt); }
    finally { U.NowMs = oldNow; U.RandomSource = oldRnd; U.LocalTime = oldLocal; }
  }
  static void ParityRun(JObject run, double dt) {
    string name = (string)run["name"]; string where;
    U.ResetUid(1000);
    var host = new Game(D, new MemoryStorage(), new Ui());
    host.Profile = ProfileService.Migrate(DataLoader.ParseObj((string)run["profiles"][0]));
    host.StartHub();
    // снаряжение гостя: то же сообщение, что у JS
    int hellos = 0;
    for (int i = 1; i < 3; i++) {
      var g = new Game(D, new MemoryStorage(), new Ui()) { Profile = ProfileService.Migrate(DataLoader.ParseObj((string)run["profiles"][i])) };
      var c = new CoopSession(g, new LogTr());
      if (Eq(DataLoader.ParseObj(c.Loadout().ToString(Formatting.None)), run["hellos"][i - 1], "hello", out where)) hellos++;
      else Console.WriteLine("     " + where);
    }
    C.Check(name + ": снаряжение гостя (hello) — как у JS", hellos == 2);
    var tr = new LogTr();
    var hc = new CoopSession(host, tr); host.Coop = hc;
    hc.Joined("TEST", 1, true, new List<CoopPlayer> { new CoopPlayer { Pid = 1, Name = "Хозяин", Host = true }, new CoopPlayer { Pid = 2, Name = "Лиса" }, new CoopPlayer { Pid = 3, Name = "Голем" } });
    hc.OnMessage(2, (JObject)run["hellos"][0]); hc.OnMessage(3, (JObject)run["hellos"][1]);
    string err = hc.HostStart(new CoopRunSpec { Mode = (string)run["spec"]["mode"], Lid = (string)run["spec"]["lid"] });
    C.Check(name + ": мир хозяина — как у JS", err == (string)run["err"] && Eq(MapSig(host.World), run["sig"], "sig", out where));
    if ((bool)run["boss"]) {
      var dg = host.World.Dungeon;
      foreach (var r in dg.Rooms) r.Cleared = true;
      foreach (var h in host.World.Heroes) { h.X = dg.BossRoom.X; h.Y = dg.BossRoom.Y + 40; }
    }
    foreach (JObject fr in (JArray)run["frames"]) {
      foreach (var h in host.World.Heroes) h.Hp = h.MaxHp;
      foreach (JArray m in (JArray)fr["ins"]) hc.OnMessage((int)m[0], (JObject)m[1]);
      var a = (JArray)fr["inp"];
      tr.F++;
      host.Update(dt, new GameInput { MoveX = (double)a[0], MoveY = (double)a[1], Attack = (int)a[2] != 0, Skill = (int)a[3] != 0, Ult = (int)a[4] != 0 });
    }
    hc.SetPlayers(new List<CoopPlayer> { new CoopPlayer { Pid = 1, Name = "Хозяин", Host = true }, new CoopPlayer { Pid = 3, Name = "Голем" } }, 2);
    double kills = host.World.RunStats.Kills;
    host.LeaveDungeon("win");
    var exp = (JArray)run["out"];
    int same = 0, snaps = 0, evs = 0, evBad = 0; string bad = null, badEv = null;
    for (int i = 0; i < Math.Min(exp.Count, tr.Out.Count); i++) {
      JObject e = (JObject)exp[i].DeepClone(), o = (JObject)tr.Out[i].DeepClone();
      e.Remove("f"); o.Remove("f");
      var ed = e["d"] as JObject; var od = o["d"] as JObject;
      if (ed != null && od != null && (string)ed["k"] == "s") {
        snaps++;
        JArray ea = (JArray)ed["ev"], oa = (JArray)od["ev"]; ed.Remove("ev"); od.Remove("ev");
        for (int q = 0; q < Math.Max(ea.Count, oa.Count); q++) {
          evs++; string w2 = null;
          if (q >= ea.Count || q >= oa.Count || !Eq(Norm(oa[q]), Norm(ea[q]), "ev", out w2)) { evBad++; if (badEv == null) badEv = "снимок " + snaps + " событие " + q + ": " + w2 + " | C#: " + (q < oa.Count ? oa[q].ToString(Formatting.None) : "—") + " | JS: " + (q < ea.Count ? ea[q].ToString(Formatting.None) : "—"); }
        }
      }
      if (ed != null && od != null) { SkipNested(ed); SkipNested(od); }
      if (Eq(o, e, "", out where)) same++; else if (bad == null) bad = "сообщение " + i + " (кадр " + exp[i]["f"] + ") " + (ed != null ? (string)ed["k"] : "lock") + where;
    }
    C.Check(name + ": все сообщения хозяина те же, что у JS", exp.Count == tr.Out.Count && same == exp.Count, same + " из " + exp.Count + " (снимков " + snaps + "), у C# " + tr.Out.Count + (bad != null ? " | " + bad : ""));
    C.Check(name + ": события снимков те же", evBad == 0, "событий " + evs + (evBad > 0 ? ", расхождений " + evBad + " | " + badEv : ""));
    C.Check(name + ": убито столько же", kills == (double)run["kills"], U.Str(kills));
    // гость C# разбирает снимки хозяина JS
    var gg = new Game(D, new MemoryStorage(), new Ui()) { Profile = ProfileService.Migrate(DataLoader.ParseObj((string)run["profiles"][1])) };
    gg.StartHub();
    var gc = new CoopSession(gg, new LogTr()); gg.Coop = gc;
    gc.Joined("TEST", 2, false, new List<CoopPlayer> { new CoopPlayer { Pid = 1, Name = "Хозяин", Host = true }, new CoopPlayer { Pid = 2, Name = "Лиса" } });
    int bossSeen = 0, arenas = 0; bool mapOk = false;
    foreach (JObject m in exp) {
      var d = m["d"] as JObject; if (d == null || (string)d["k"] == "end") continue;
      gc.OnMessage(1, d);
      if ((string)d["k"] == "start") mapOk = gg.World.CoopGuest && SameMap(MapSig(gg.World), (JObject)run["sig"]);
      if ((string)d["k"] == "s") { gg.Update(1.0 / 12, new GameInput { MoveX = 0.5 }); if (gg.World.Enemies.Exists((e) => e.IsBoss)) bossSeen++; if (gg.World.Arena != null && gg.World.Arena.Objects.Count > 0) arenas++; }
    }
    C.Check(name + ": гость C# разобрал все снимки JS", gc.Errors == 0 && mapOk && gg.World.CoopGuest && (!(bool)run["boss"] || bossSeen > 100), "с боссом " + bossSeen + ", с механизмами арены " + arenas);
  }
  // вложенные объекты механизмов (мишень, кнопка, зона): гостю важно только их наличие, у C# меньше полей
  static void SkipNested(JObject d) {
    var ar = d["ar"] as JObject; if (ar == null) return;
    foreach (var t in (JArray)ar["o"]) foreach (var k in new[] { "proxy", "prop", "zone", "follow" }) { var o = t as JObject; if (o != null && o[k] != null) o[k] = true; }
    foreach (var t in (JArray)ar["o"]) { var o = (JObject)t; foreach (var p in o.Properties().ToList()) if (Empty(p.Value) || (IsNum(p.Value) && (double)p.Value == 0)) p.Remove(); }
  }

  // ---------- 3. через сервер ----------
  sealed class Peer : IDisposable {
    readonly Process p; readonly Queue<string> lines = new Queue<string>(); int id;
    public readonly int Port;
    public Peer() {
      p = Process.Start(new ProcessStartInfo("node", "\"" + PeerScript() + "\" serve") { UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, StandardOutputEncoding = new UTF8Encoding(false), StandardInputEncoding = new UTF8Encoding(false) });
      p.OutputDataReceived += (s, e) => { if (e.Data != null) lock (lines) lines.Enqueue(e.Data); };
      p.BeginOutputReadLine();
      var r = Wait((o) => o["ready"] != null, () => { }, 20000);
      Port = (int)r["port"];
    }
    JObject Wait(Func<JObject, bool> test, Action idle, int ms) {
      var sw = Stopwatch.StartNew();
      while (sw.ElapsedMilliseconds < ms) {
        string s = null;
        lock (lines) if (lines.Count > 0) s = lines.Dequeue();
        if (s != null) { JObject o; try { o = DataLoader.ParseObj(s); } catch (Exception) { continue; } if (test(o)) return o; continue; }
        idle();
        if (p.HasExited) throw new Exception("напарник завершился");
      }
      throw new Exception("напарник не ответил");
    }
    // команда; пока нет ответа, крутится idle (кадры игры C#)
    public JToken Call(JObject cmd, Action idle = null, int ms = 60000) {
      int my = ++id; cmd["id"] = my;
      p.StandardInput.WriteLine(cmd.ToString(Formatting.None)); p.StandardInput.Flush();
      var r = Wait((o) => o["id"] != null && (int)o["id"] == my, idle ?? (() => Thread.Sleep(2)), ms);
      if (r["err"] != null && r["ok"] == null) throw new Exception((string)r["err"]);
      return r["ok"];
    }
    public JToken Call(string cmd, Action idle = null) { return Call(new JObject { ["cmd"] = cmd }, idle); }
    public void Dispose() { try { p.StandardInput.Close(); if (!p.WaitForExit(3000)) p.Kill(); } catch (Exception) { } p.Dispose(); }
  }
  sealed class Client {
    public Game G; public Ui Ui; public CoopNet Net; public CoopSession Co; public UnityNetHttp Http = new UnityNetHttp();
    public readonly List<string> Errors = new List<string>(), Toasts = new List<string>();
    public int Fails, BossFrames; public Exception Ex;
    public Func<Client, GameInput> Bot; public bool Immortal; readonly Stopwatch sw = Stopwatch.StartNew(); long last;
    public Client(int port, string hero, double lvl, string name) {
      G = NewGame(hero, lvl, name, out Ui);
      Net = new CoopNet(D, () => G.Profile, () => new UnityWebSocket(), Http, Http);
      Net.SetBase("http://127.0.0.1:" + port + "/");
      Co = new CoopSession(G, Net) { Toast = (s) => Toasts.Add(s) };
      G.Coop = Co;
      Net.OnJoined = Co.Joined; Net.OnPlayers = Co.SetPlayers; Net.OnMsg = Co.OnMessage; Net.OnClosed = Co.Closed; Net.OnError = (m) => Errors.Add(m);
    }
    // кадр игры: 30 кадров игрового времени на ~7 мс настоящего
    public void Step(bool sleep = true) {
      try {
        Net.Tick(1.0 / 30); Http.Pump();
        if (sw.ElapsedMilliseconds - last < 7) { if (sleep) Thread.Sleep(1); return; }
        last = sw.ElapsedMilliseconds;
        if (Immortal && !G.World.CoopGuest) foreach (var h in G.World.Heroes) h.Hp = h.MaxHp;
        G.Update(1.0 / 30, Bot != null ? Bot(this) : new GameInput());
        if (G.World.Enemies.Exists((e) => e.IsBoss && e.BossDef != null)) BossFrames++;
      } catch (Exception e) { Fails++; if (Ex == null) Ex = e; }
    }
    public bool Until(Func<bool> f, int ms = 6000) { var t = Stopwatch.StartNew(); while (!f()) { if (t.ElapsedMilliseconds > ms) return false; Step(); } return true; }
    public void Run(int ms) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) Step(); }
  }
  static JObject Cmd(string cmd, params object[] kv) { var o = new JObject { ["cmd"] = cmd }; for (int i = 0; i + 1 < kv.Length; i += 2) o[(string)kv[i]] = JToken.FromObject(kv[i + 1]); return o; }
  static JObject Story(string lid) { return Cmd("start", "spec", new JObject { ["mode"] = "story", ["lid"] = lid }); }

  // Сверка мира хозяина и гостя после паузы: герои, враги, добыча, сундуки, комнаты.
  static void Converged(string title, JObject js, World w, bool csGuest) {
    var heroes = (JArray)js["heroes"]; double worst = 0, hpWorst = 0; int found = 0;
    foreach (JObject h in heroes) {
      var mine = w.Heroes.Find((x) => x.NetId == (string)h["pid"]);
      if (mine == null || mine.Id != (string)h["id"]) continue;
      found++;
      worst = Math.Max(worst, U.Dist(mine.X, mine.Y, (double)h["x"], (double)h["y"]));
      hpWorst = Math.Max(hpWorst, Math.Abs(Math.Round(mine.Hp) - (double)h["hp"]));
    }
    C.Check(title + ": герои те же и на тех же местах", found == heroes.Count && found == w.Heroes.Count && worst < 12, "героев " + found + ", расхождение " + worst.ToString("F1", CultureInfo.InvariantCulture) + " px");
    C.Check(title + ": здоровье героев совпадает", hpWorst <= 1, "макс. разница " + hpWorst);
    var en = (JArray)js["enemies"]; int ok = 0; double eWorst = 0;
    foreach (JObject e in en) {
      var mine = w.Enemies.Find((x) => x.Nid == (int)e["n"] && !x.Dead);
      if (mine != null && mine.Type == (string)e["type"] && Math.Abs(mine.Hp - (double)e["hp"]) < 0.5) { ok++; eWorst = Math.Max(eWorst, U.Dist(mine.X, mine.Y, (double)e["x"], (double)e["y"])); }
    }
    C.Check(title + ": враги те же, здоровье то же", ok == en.Count && w.Enemies.Count((e) => !e.Dead) == en.Count, ok + " из " + en.Count + ", расхождение мест до " + TestUtil.Fmt(eWorst) + " px");
    C.Check(title + ": добыча, порталы, ящики и комнаты совпадают", (int)js["loot"] == w.LootList.Count && (int)js["portals"] == w.Portals.Count && (int)js["broken"] == w.Breakables.Count((b) => b.Dead)
      && ((JArray)js["chests"]).Count == w.Chests.Count && string.Join(",", ((JArray)js["rooms"]).Select((t) => (int)t)) == string.Join(",", w.Dungeon.All.Select((r) => (r.Active ? 1 : 0) | (r.Cleared ? 2 : 0))),
      "добыча " + js["loot"] + "/" + w.LootList.Count + ", разбито " + js["broken"] + "/" + w.Breakables.Count((b) => b.Dead) + ", сундуки " + ((JArray)js["chests"]).Count + "/" + w.Chests.Count);
  }

  static void Live() {
    Console.WriteLine("— через сервер: хозяин JS ↔ гость C#");
    U.RandomSource = new SystemRandomSource();
    using (var peer = new Peer()) {
      var cl = new Client(peer.Port, "fox", 20, "Юнити");
      // ---------- хозяин JS, гость C# ----------
      var room = peer.Call("create");
      bool bad = false;
      cl.Net.Join("ZZZZ", "Юнити", () => bad = true);
      cl.Until(() => cl.Errors.Count > 0);
      C.Check("несуществующая комната — ошибка сервера", !bad && cl.Errors.Contains("no_room"));
      cl.Net.Join(((string)room["code"]).ToLowerInvariant(), "Юнити", () => bad = true);
      C.Check("C# входит в комнату браузера", cl.Until(() => cl.Co.Role == "guest") && cl.Co.Code == (string)room["code"] && cl.Co.Players.Count == 2 && cl.Co.Players.Exists((p) => p.Host && p.Name == "Браузер"));
      C.Check("C# видит героя хозяина в лобби", cl.Until(() => cl.Co.Players.Exists((p) => p.Host && p.Hero == "golem")));
      // снаряжение доходит до хозяина чуть позже списка игроков
      var st0 = (JObject)peer.Call("state", () => cl.Step());
      for (int q = 0; q < 40 && !((JArray)st0["players"]).Any((p) => (string)p["hero"] == "fox"); q++) { cl.Run(20); st0 = (JObject)peer.Call("state", () => cl.Step()); }
      C.Check("JS видит героя гостя C#", ((JArray)st0["players"]).Any((p) => (string)p["name"] == "Юнити" && (string)p["hero"] == "fox"));
      var started = peer.Call(Story("1.1"), () => cl.Step());
      C.Check("гость C# вошёл в уровень хозяина JS: та же карта", cl.Until(() => cl.G.World.CoopGuest) && SameMap(MapSig(cl.G.World), (JObject)started["sig"]));
      // движение гостя
      string hostKey = U.Str((int)room["pid"]), me = U.Str(cl.Co.Me);
      var s0 = (JObject)peer.Call(Cmd("run", "frames", 20, "mode", "idle", "immortal", true), () => cl.Step());
      var h0 = (JObject)((JArray)s0["heroes"]).First((h) => (string)h["pid"] == me);
      C.Check("у хозяина JS герой гостя C#: оружие, ульта и имя", (string)h0["id"] == "fox" && (string)h0["weapon"] == ProfileService.ItemByUid(cl.G.Profile, cl.G.Profile.Equip.Weapon).Id && (string)h0["name"] == "Юнити" && (string)h0["ult"] == ProfileService.UltOf(cl.G.Profile, "fox"));
      double moved = 0;
      foreach (var dir in new[] { new[] { 1.0, 0 }, new[] { 0, 1.0 }, new[] { -1.0, 0 }, new[] { 0, -1.0 } }) {
        cl.Bot = (c) => new GameInput { MoveX = dir[0], MoveY = dir[1] };
        var s1 = (JObject)peer.Call(Cmd("run", "frames", 30, "mode", "idle", "immortal", true), () => cl.Step());
        var h1 = (JObject)((JArray)s1["heroes"]).First((h) => (string)h["pid"] == me);
        moved = Math.Max(moved, U.Dist((double)h0["x"], (double)h0["y"], (double)h1["x"], (double)h1["y"])); h0 = h1;
      }
      C.Check("ввод гостя C# двигает его героя у хозяина JS", moved > 40, TestUtil.Fmt(moved) + " px");
      // бой
      cl.Bot = (c) => FollowInput(c.G, hostKey);
      var s2 = (JObject)peer.Call(Cmd("run", "frames", 600, "mode", "bot", "immortal", true, "ms", 4), () => cl.Step());
      // до живых врагов: сверка мира в бою
      for (int q = 0; q < 15 && ((JArray)s2["enemies"]).Count < 2; q++) s2 = (JObject)peer.Call(Cmd("run", "frames", 45, "mode", "bot", "immortal", true, "ms", 4), () => cl.Step());
      C.Check("бой у хозяина JS: враги погибают, гость C# видит взмахи и гибель", (double)s2["kills"] > 0 && cl.Ui.Atk > 10 && cl.Ui.AtkSrc == cl.Ui.Atk && cl.Ui.Death > 0, "убито " + s2["kills"] + ", взмахов " + cl.Ui.Atk + ", гибелей " + cl.Ui.Death);
      cl.Bot = null;
      var s3 = (JObject)peer.Call(Cmd("run", "frames", 30, "mode", "idle", "immortal", true), () => cl.Step());
      cl.Run(150);
      Converged("хозяин JS → гость C#", s3, cl.G.World, true);
      // итог
      peer.Call(Cmd("reward", "coins", 100, "xp", 500, "item", "potion_s", "n", 2), () => cl.Step());
      double c0 = cl.G.Profile.Coins, x0 = cl.G.Profile.HeroProg["fox"].Xp + cl.G.Profile.HeroProg["fox"].Level * 1e6, p0 = ProfileService.Count(cl.G.Profile, "potion_s");
      peer.Call(Cmd("end", "reason", "win"), () => cl.Step());
      C.Check("победа хозяина JS: гость C# в хабе с монетами, опытом и предметами", cl.Until(() => cl.G.Scene == "hub") && cl.G.Profile.Coins >= c0 + 100 && cl.G.Profile.HeroProg["fox"].Xp + cl.G.Profile.HeroProg["fox"].Level * 1e6 > x0 && ProfileService.Count(cl.G.Profile, "potion_s") >= p0 + 2);
      // второй забег: босс и разлом
      peer.Call(Story("1.5"), () => cl.Step());
      cl.Until(() => cl.G.World.CoopGuest);
      peer.Call("boss", () => cl.Step());
      cl.Bot = (c) => FollowInput(c.G, hostKey);
      var s4 = (JObject)peer.Call(Cmd("run", "frames", 400, "mode", "bot", "immortal", true, "ms", 4), () => cl.Step());
      C.Check("босс хозяина JS виден гостю C#", cl.Ui.BossStart > 0 && cl.BossFrames > 20, "bossStart " + cl.Ui.BossStart + ", кадров с боссом " + cl.BossFrames);
      cl.G.LeaveDungeon("leave");
      C.Check("гость C# вышел посреди забега — в хабе, роль снята", cl.G.Scene == "hub" && cl.Co.Role == null);
      cl.Run(100);
      var s5 = (JObject)peer.Call(Cmd("run", "frames", 10, "mode", "idle"), () => cl.Step());
      C.Check("у хозяина JS герой ушедшего гостя исчез", ((JArray)s5["heroes"]).Count == 1);
      peer.Call(Cmd("end", "reason", "leave"), () => cl.Step());
      cl.Net.Join((string)room["code"], "Юнити", () => bad = true);
      C.Check("гость C# вернулся в комнату", cl.Until(() => cl.Co.Role == "guest"));
      cl.Run(150);
      var rift = peer.Call(Cmd("start", "spec", new JObject { ["mode"] = "rift" }), () => cl.Step());
      C.Check("разлом хозяина JS: у гостя C# та же карта", cl.Until(() => cl.G.World.CoopGuest) && SameMap(MapSig(cl.G.World), (JObject)rift["sig"]) && cl.G.World.Mode == "rift");
      peer.Call(Cmd("run", "frames", 60, "mode", "bot", "immortal", true), () => cl.Step());
      peer.Call("leave", () => cl.Step());
      C.Check("хозяин JS закрыл комнату: гость C# в хабе с сообщением", cl.Until(() => cl.G.Scene == "hub" && cl.Co.Role == null) && cl.Toasts.Count > 0, string.Join(" | ", cl.Toasts));
      var stats = (JObject)peer.Call("stats", () => cl.Step());
      C.Check("JS без ошибок, C# без исключений", (int)stats["errs"] == 0 && cl.Fails == 0 && cl.Co.Errors == 0, (string)stats["lastErr"] + (cl.Ex != null ? " " + TestUtil.FirstLines(cl.Ex, 4) : ""));

      // ---------- хозяин C#, гости JS и C# ----------
      Console.WriteLine("— через сервер: хозяин C# ↔ гость JS и второй гость C#");
      peer.Call(Cmd("end", "reason", "leave"), () => cl.Step());
      var g2 = new Client(peer.Port, "hunter", 15, "Второй");
      cl.Net.Create("Юнити", () => bad = true);
      C.Check("C# создаёт комнату", cl.Until(() => cl.Co.Role == "host") && cl.Co.Code != null && cl.Co.Code.Length == 4, cl.Co.Code);
      Action both = () => { cl.Step(false); g2.Step(); };
      var j = peer.Call(Cmd("join", "code", cl.Co.Code), both);
      string jsPid = U.Str((int)j["pid"]);
      g2.Net.Join(cl.Co.Code, "Второй", () => bad = true);
      { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 4000 && !(cl.Co.Loadouts.Count == 2 && g2.Co.Role == "guest" && g2.Co.Players.Exists((p) => p.Hero == "fox"))) both(); }
      C.Check("гость JS и гость C# в комнате хозяина C#", (string)j["role"] == "guest" && cl.Co.Players.Count == 3 && cl.Co.Loadouts.Count == 2 && cl.Co.Players.Exists((p) => p.Hero == "golem"));
      var st6 = (JObject)peer.Call("state", both);
      for (int q = 0; q < 40 && !((JArray)st6["players"]).Any((p) => (string)p["hero"] == "fox"); q++) { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 20) both(); st6 = (JObject)peer.Call("state", both); }
      C.Check("гость JS видит героя хозяина C#", ((JArray)st6["players"]).Any((p) => (string)p["name"] == "Юнити" && (string)p["hero"] == "fox"));
      C.Check("хозяин C# начинает забег", cl.Co.HostStart(new CoopRunSpec { Mode = "story", Lid = "1.1" }) == null && cl.G.World.Heroes.Count == 3);
      var wr = peer.Call("waitRun", both);
      C.Check("гость JS вошёл в уровень хозяина C#: та же карта", SameMap(MapSig(cl.G.World), (JObject)wr["sig"]));
      cl.Immortal = true;
      var jsHero = cl.G.World.Heroes.Find((h) => h.NetId == jsPid);
      C.Check("у хозяина C# герой гостя JS: уровень, оружие, имя", jsHero != null && jsHero.Id == "golem" && jsHero.NetName == "Браузер" && jsHero.Weapon.Id == (string)cl.Co.Loadouts[int.Parse(jsPid)]["weapon"]["id"] && jsHero.MaxHp == (double)cl.Co.Loadouts[int.Parse(jsPid)]["stats"]["maxHp"]);
      double mv = 0;
      foreach (var dir in new[] { new[] { 1, 0 }, new[] { 0, 1 }, new[] { -1, 0 }, new[] { 0, -1 } }) {
        double bx = jsHero.X, by = jsHero.Y;
        peer.Call(Cmd("run", "frames", 30, "mode", "move", "mx", dir[0], "my", dir[1]), both);
        mv = Math.Max(mv, U.Dist(bx, by, jsHero.X, jsHero.Y));
      }
      C.Check("ввод гостя JS двигает его героя у хозяина C#", mv > 40, TestUtil.Fmt(mv) + " px");
      var bst = new BotState();
      cl.Bot = (c) => BotInput(c.G, bst); g2.Bot = (c) => FollowInput(c.G, U.Str(cl.Co.Me));
      peer.Call(Cmd("run", "frames", 700, "mode", "follow", "host", U.Str(cl.Co.Me)), both);
      var stats2 = (JObject)peer.Call("stats", both);
      C.Check("бой у хозяина C#: враги погибают, гость JS видит взмахи и гибель", cl.G.World.RunStats.Kills > 0 && (int)stats2["atk"] > 10 && (int)stats2["death"] > 0 && (int)stats2["atkSrc"] == (int)stats2["atk"], "убито " + U.Str(cl.G.World.RunStats.Kills) + ", взмахов " + stats2["atk"] + ", гибелей " + stats2["death"]);
      for (int q = 0; q < 15 && cl.G.World.Enemies.Count((e) => !e.Dead) < 2; q++) peer.Call(Cmd("run", "frames", 40, "mode", "follow", "host", U.Str(cl.Co.Me)), both);
      cl.Bot = null; g2.Bot = null;
      var s7 = (JObject)peer.Call(Cmd("run", "frames", 25, "mode", "idle"), both);
      Converged("хозяин C# → гость JS", s7, cl.G.World, false);
      { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 150) both(); }
      C.Check("хозяин C# → гость C#: враги те же", g2.G.World.Enemies.Count((e) => !e.Dead) == cl.G.World.Enemies.Count((e) => !e.Dead) && g2.G.World.Heroes.Count == 3);
      double jc0 = (double)s7["coins"];
      cl.G.World.RunStats.Coins += 120; cl.G.World.RunStats.Xp += 300;
      cl.G.LeaveDungeon("win");
      peer.Call("waitHub", both);
      var s8 = (JObject)peer.Call("state", both);
      C.Check("победа хозяина C#: гость JS в хабе с наградой", (string)s8["scene"] == "hub" && (double)s8["coins"] >= jc0 + 120 && (string)s8["xp"] != (string)s7["xp"]);
      C.Check("победа хозяина C#: гость C# в хабе", g2.Until(() => g2.G.Scene == "hub"));
      cl.Co.HostStart(new CoopRunSpec { Mode = "story", Lid = "4.5" });
      peer.Call("waitRun", both);
      foreach (var r in cl.G.World.Dungeon.Rooms) r.Cleared = true;
      foreach (var h in cl.G.World.Heroes) { h.X = cl.G.World.Dungeon.BossRoom.X; h.Y = cl.G.World.Dungeon.BossRoom.Y + 40; }
      cl.Bot = (c) => BotInput(c.G, bst);
      var s9 = (JObject)peer.Call(Cmd("run", "frames", 400, "mode", "follow", "host", U.Str(cl.Co.Me)), both);
      var stats3 = (JObject)peer.Call("stats", both);
      C.Check("босс хозяина C# виден гостю JS", (int)stats3["boss"] > 0 && ((JArray)s9["enemies"]).Count > 0, "арена " + (s9["arena"].Type == JTokenType.Null ? "—" : s9["arena"].ToString(Formatting.None)));
      cl.Bot = null;
      cl.G.LeaveDungeon("dead");
      peer.Call("waitHub", both);
      cl.Co.HostStart(new CoopRunSpec { Mode = "rift" });
      var wr2 = peer.Call("waitRun", both);
      C.Check("разлом хозяина C#: у гостя JS та же карта", SameMap(MapSig(cl.G.World), (JObject)wr2["sig"]));
      // гость JS уходит посреди забега
      peer.Call(Cmd("end", "reason", "leave"), both);
      { var t = Stopwatch.StartNew(); while (t.ElapsedMilliseconds < 2000 && cl.G.World.Heroes.Exists((h) => h.NetId == jsPid)) both(); }
      C.Check("гость JS ушёл — его герой исчез у хозяина C#", !cl.G.World.Heroes.Exists((h) => h.NetId == jsPid) && cl.G.World.Heroes.Count == 2);
      // связь хозяина оборвалась
      cl.Net.Dispose();
      C.Check("хозяин C# отключился: гость C# в хабе с сообщением", g2.Until(() => g2.G.Scene == "hub" && g2.Co.Role == null) && g2.Toasts.Count > 0, string.Join(" | ", g2.Toasts));
      var stats4 = (JObject)peer.Call("stats", () => g2.Step());
      C.Check("JS без ошибок, C# без исключений (хозяин C#)", (int)stats4["errs"] == 0 && cl.Fails == 0 && g2.Fails == 0 && cl.Co.Errors + g2.Co.Errors == 0, (string)stats4["lastErr"] + (cl.Ex != null ? " " + TestUtil.FirstLines(cl.Ex, 4) : "") + (g2.Ex != null ? " " + TestUtil.FirstLines(g2.Ex, 4) : ""));

      // ---------- рекорды ----------
      Console.WriteLine("— рекорды и связь");
      g2.Net.Submit("daily", "20261124", new ScoreRow { Name = "Юнити", Hero = "fox", Time = 240 });
      g2.Run(200);
      peer.Call(Cmd("submit", "board", "daily", "key", "20261124", "row", new JObject { ["name"] = "Браузер", ["hero"] = "golem", ["time"] = 300 }), () => g2.Step());
      List<ScoreRow> top = null; bool got = false;
      g2.Net.Top("daily", "20261124", 10, (l) => { top = l; got = true; });
      g2.Until(() => got);
      var jt = (JArray)((JObject)peer.Call(Cmd("top", "board", "daily", "key", "20261124"), () => g2.Step()))["top"];
      C.Check("рекорды дня: общая таблица C# и JS", top != null && top.Count == 2 && top[0].Name == "Юнити" && top[0].Time == 240 && top[1].Hero == "golem" && jt.Count == 2 && (string)jt[0]["name"] == "Юнити");
      // отправка из забега (Dungeon): испытание недели
      CoopNet.Active = g2.Net;
      g2.G.StartWeekly(new List<string> { "hp", "dark" });
      g2.G.World.RunStats.Time = 100; double wkKey = g2.G.World.Weekly.Key, wkPct = g2.G.World.Weekly.Pct;
      BossDown(g2.G);
      CoopNet.Active = null;
      g2.Run(300); got = false; top = null;
      g2.Net.Top("weekly", U.Str(wkKey), 10, (l) => { top = l; got = true; });
      g2.Until(() => got);
      C.Check("рекорд недели уходит при победе над боссом испытания", top != null && top.Count == 1 && top[0].Name == "Второй" && top[0].Pct == wkPct, top == null ? "нет ответа" : top.Count + " строк");
      g2.Net.SetBase("http://127.0.0.1:1"); got = false; top = new List<ScoreRow>();
      g2.Net.Top("daily", "1", 10, (l) => { top = l; got = true; });
      g2.Until(() => got, 8000);
      C.Check("нет сервера: таблица — null", got && top == null);
      bool failed = false;
      g2.Net.Dispose(); g2.Net.Create("x", () => failed = true);
      C.Check("нет сервера: создание комнаты — ошибка", g2.Until(() => failed, 9000));
      failed = false; int w0 = warns; g2.Net.SetBase("мусор"); g2.Net.Create("x", () => failed = true);
      C.Check("неверный адрес: создание комнаты — ошибка без исключения", g2.Until(() => failed, 2000) && warns == w0 + 1);
      warns = w0;
      var def = new CoopNet(D, () => new ProfileData(), () => null, null, null);
      C.Check("адрес сервера: настройка игрока, иначе systems.json → net.url", def.Base() == (D.Sys.Net.Url ?? CoopNet.DEFAULT_URL).TrimEnd('/') && def.WsUrl() == def.Base().Replace("http", "ws") + "/ws");
    }
  }
  // Убить босса испытания сразу (проверка отправки рекорда).
  static void BossDown(Game g) {
    var w = g.World; var dg = w.Dungeon;
    foreach (var r in dg.Rooms) r.Cleared = true;
    w.Player.X = dg.BossRoom.X; w.Player.Y = dg.BossRoom.Y + 40;
    for (int f = 0; f < 300 && !dg.Finished; f++) {
      w.Player.Hp = w.Player.MaxHp;
      g.Update(1.0 / 30, new GameInput());
      var b = w.Enemies.Find((e) => e.IsBoss && !e.Dead && e.SpawnT <= 0);
      if (b != null && f > 60) { b.Hp = 0; w.KillEnemy(b); }
    }
  }
}

}
