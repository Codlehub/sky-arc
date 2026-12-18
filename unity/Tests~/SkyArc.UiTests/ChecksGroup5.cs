// Проверки окон группы 5 (кооператив, испытания дня и недели с рекордами): dotnet run -c Release --no-build -- --checks5
// Сервер комнат — в памяти (тот же протокол, что server/coop_server.js), рекорды — подменённый HTTP. Игроки — две-три игры со своими
// окнами; гость ещё и рисуется настоящим рендером в пустую поверхность (бой, все боссы) — без исключений.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using SkyArc.Ui;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.UiTests {

public static class ChecksGroup5 {
  static GameData D; static Kit kit; static Canvas screen;
  static int oks, fails;
  static void Ok(bool cond, string name, string detail = "") {
    if (cond) oks++; else fails++;
    Console.WriteLine((cond ? "OK   " : "FAIL ") + name + (detail.Length > 0 ? " — " + detail : ""));
  }

  // ---------- сервер комнат в памяти ----------
  sealed class Server {
    public sealed class Room { public string Code; public Sock Host; public List<Sock> Clients = new List<Sock>(); public bool Locked; }
    public readonly Dictionary<string, Room> Rooms = new Dictionary<string, Room>();
    public int Next = 1; public bool Down; public string LastUrl;
    static readonly string[] Codes = { "ABCD", "QWER", "ZXCV", "HJKL" }; int codeI;
    public JArray Players(Room r) { var a = new JArray(); foreach (var c in r.Clients) a.Add(new JObject { ["pid"] = c.Id, ["name"] = c.Name, ["host"] = c == r.Host }); return a; }
    public void Leave(Sock c) {
      var r = c.Room; if (r == null) return;
      c.Room = null; r.Clients.Remove(c);
      if (r.Host == c) { foreach (var o in r.Clients) { o.Room = null; o.Push(new JObject { ["t"] = "closed", ["reason"] = "host_left" }); } Rooms.Remove(r.Code); return; }
      foreach (var o in r.Clients) o.Push(new JObject { ["t"] = "players", ["players"] = Players(r), ["left"] = c.Id });
    }
    public void Recv(Sock c, JObject m) {
      Room r;
      switch ((string)m["t"]) {
        case "create":
          Leave(c); r = new Room { Code = Codes[codeI++ % Codes.Length], Host = c }; r.Clients.Add(c); Rooms[r.Code] = r; c.Room = r; c.Name = (string)m["name"];
          c.Push(new JObject { ["t"] = "joined", ["code"] = r.Code, ["pid"] = c.Id, ["host"] = true, ["players"] = Players(r) }); break;
        case "join":
          if (!Rooms.TryGetValue((string)m["code"], out r)) { c.Push(new JObject { ["t"] = "error", ["msg"] = "no_room" }); return; }
          if (r.Locked) { c.Push(new JObject { ["t"] = "error", ["msg"] = "started" }); return; }
          if (r.Clients.Count >= 4) { c.Push(new JObject { ["t"] = "error", ["msg"] = "full" }); return; }
          c.Room = r; c.Name = (string)m["name"]; r.Clients.Add(c);
          c.Push(new JObject { ["t"] = "joined", ["code"] = r.Code, ["pid"] = c.Id, ["host"] = false, ["players"] = Players(r) });
          foreach (var o in r.Clients) if (o != c) o.Push(new JObject { ["t"] = "players", ["players"] = Players(r), ["joined"] = c.Id });
          break;
        case "lock": if (c.Room != null && c.Room.Host == c) c.Room.Locked = (bool)m["on"]; break;
        case "leave": Leave(c); break;
        case "to": {
          r = c.Room; if (r == null) return;
          var o = new JObject { ["t"] = "msg", ["from"] = c.Id, ["d"] = m["d"] }; string to = (string)m["to"];
          foreach (var x in r.Clients.ToList()) if (to == "host" ? x == r.Host : to == "all" ? x != c : x.Id.ToString() == to) x.Push(o);
          break;
        }
      }
    }
  }
  sealed class Sock : IWebSocket {
    readonly Server s; readonly Queue<Action> q = new Queue<Action>(); bool open;
    public int Id; public string Name; public Server.Room Room;
    public Sock(Server s) { this.s = s; Id = s.Next++; }
    public Action OnOpen { get; set; } public Action OnClose { get; set; } public Action<string> OnText { get; set; }
    public bool IsOpen { get { return open; } }
    public void Connect(string url) { s.LastUrl = url; q.Enqueue(() => { if (s.Down) { OnClose(); return; } open = true; OnOpen(); }); }
    public void Send(string text) { if (open) s.Recv(this, JObject.Parse(text)); }
    public void Push(JObject o) { string t = o.ToString(Newtonsoft.Json.Formatting.None); q.Enqueue(() => OnText(t)); }
    public void Drop() { open = false; s.Leave(this); q.Enqueue(() => OnClose()); }
    public void Close() { open = false; s.Leave(this); }
    public void Pump() { while (q.Count > 0) q.Dequeue()(); }
  }
  sealed class Http : IHttp, IHttpGet {
    public readonly List<string> Urls = new List<string>(), Posts = new List<string>(); public string Top = "{\"top\":[]}"; public int Code = 200; public Action Hold; public bool Wait;
    public void PostJson(string url, string json, Action<int, string> done) { Posts.Add(url + " " + json); done(200, "{}"); }
    public void GetText(string url, Action<int, string> done) { Urls.Add(url); Action a = () => done(Code, Code == 0 ? null : Top); if (Wait) Hold = a; else a(); }
  }

  // Игрок: своя игра, окна, соединение.
  sealed class Pl : IGameUI {
    public Game G; public HubUi Hub; public Windows Win; public CoopNet Net; public Sock S; public Http H = new Http(); public Renderer R;
    public readonly List<string> Toasts = new List<string>(), Banners = new List<string>(); public string Typed = ""; public int Modes;
    public CoopSession Co { get { return G.Coop as CoopSession; } }
    public string Last { get { return Toasts.Count > 0 ? Toasts[Toasts.Count - 1] : ""; } }
    public void OnScene(string scene, World w) { if (Hub != null && Hub.Open != null) Hub.Close(); if (R != null) R.SetWorld(w); }
    public void OnEvents(List<GameEvent> events) { if (R != null) foreach (var e in events) R.OnEvent(e); }
    public void OpenPanel(string action, Body obj) { }
    public void ShowReward(GameEvent ev) { }
    public void OnRunEnd(string reason, RunStats stats, LevelDef level, List<string> lost) { }
    public void ShowBlessing(GameEvent ev) { }
    public void Achievement(AchievementDef a) { }
    public void Banner(string text, string sub) { Banners.Add(text); }
    public Enemy Boss { get; set; }
  }
  static Pl NewPl(Server s, string hero) {
    var p = new Pl();
    p.G = new Game(D, new Mem(), p);
    var pr = p.G.Profile;
    pr.Settings.DevMoney = false; pr.Settings.DevSeason = "off"; pr.TutorialDone = true;
    if (!pr.OwnedHeroes.Contains(hero)) pr.OwnedHeroes.Add(hero);
    pr.ActiveHero = hero; pr.HeroProg[hero] = new HeroProgress { Level = 20, Xp = 0 };
    foreach (var l in D.LevelOrder) pr.Cleared[l] = new ClearedData { Count = 1, Best = 60 };
    p.Win = new Windows(kit);
    p.Net = new CoopNet(D, () => p.G.Profile, () => p.S = new Sock(s), p.H, p.H);
    p.Hub = new HubUi(kit) { Game = p.G, D = D, Win = p.Win, Toast = (t) => p.Toasts.Add(t), Sound = (n) => { }, Net = p.Net, TypedChars = () => { var t = p.Typed; p.Typed = ""; return t; }, OnModes = () => p.Modes++ };
    p.G.StartHub();
    return p;
  }

  // ---------- кадры и нажатия ----------
  static readonly List<string> texts = new List<string>();
  static void Frame(Pl p, List<Ptr> ptrs = null) {
    p.Net.Tick(1.0 / 60);
    kit.Ptrs.Clear(); if (ptrs != null) kit.Ptrs.AddRange(ptrs);
    kit.Clickables = new List<KeyValuePair<string, Box>>();
    texts.Clear(); Ctx.Log = (l) => { int i = l.IndexOf("fillText("); if (i >= 0) texts.Add(l.Substring(i + 9)); };
    kit.Begin(screen.GetContext(), 1280, 720, 1, 1);
    if (p.Hub.Open != null) p.Hub.Frame(); else if (p.Win.Open != null) p.Win.Frame();
    kit.End();
    Ctx.Log = null;
  }
  static bool Has(Pl p, string key) { Frame(p); return kit.Clickables.Any((x) => x.Key == key); }
  static bool Shows(Pl p, string text) { Frame(p); return texts.Any((t) => t.Contains(text)); }
  static bool Press(Pl p, string key) {
    Frame(p);
    var cur = kit.Clickables.FirstOrDefault((x) => x.Key == key);
    if (cur.Key == null) { Console.WriteLine("     (нет кнопки " + key + "; есть: " + string.Join(", ", kit.Clickables.Select((x) => x.Key).Where((k) => !k.StartsWith("_")).Take(30)) + ")"); return false; }
    double x0 = cur.Value.Cx, y0 = cur.Value.Cy;
    Frame(p, new List<Ptr> { new Ptr { Id = 1, X = x0, Y = y0, Pressed = true, Held = true } });
    Frame(p, new List<Ptr> { new Ptr { Id = 1, X = x0, Y = y0, Released = true } });
    return true;
  }
  static void Type(Pl p, string s) { p.Typed = s; Frame(p); }

  public static int Run() {
    Console.OutputEncoding = new UTF8Encoding(false);
    I18n.Lang = "ru";
    var src = new FileData();
    GfxHost.NewSurface = (w, h) => new NullSurface(w, h);
    GfxHost.LoadImage = (s) => new StubImage { Width = 32, Height = 32, Name = s };
    D = DataLoader.Load(src);
    Assets.Init(D, src); UiIcons.Init(D);
    kit = new Kit(); screen = GfxHost.CreateCanvas(1280, 720);
    try { Rooms(); Scores(); Draw(); }
    catch (Exception e) { fails++; Console.WriteLine("FAIL исключение: " + e); }
    Console.WriteLine((fails == 0 ? "Проверки группы 5 пройдены: " : "Ошибок: " + fails + " из ") + (oks + fails));
    return fails == 0 ? 0 : 1;
  }

  // ---------- комната ----------
  static void Rooms() {
    var s = new Server(); Pl a = NewPl(s, "hunter"), b = NewPl(s, "fox"), c = NewPl(s, "golem");
    Ok(a.Hub.OpenPanel("coop", null) && a.Hub.Open == "coop", "окно кооператива открывается");
    Ok(Has(a, "coop:create_0") && Has(a, "coop:join_0") && Has(a, "coop:fld_code") && a.G.Profile.NetName.StartsWith("Игрок "), "без комнаты: имя по умолчанию, создать, код, войти", a.G.Profile.NetName);
    // имя
    Press(a, "coop:fld_name"); Ok(a.Hub.Typing, "поле имени получает ввод");
    Type(a, new string('\b', 20)); Type(a, "Ан<я>\n");
    Ok(!a.Hub.Typing && a.G.Profile.NetName == "Аня", "имя: ввод, запрещённые знаки убраны, Enter применяет", a.G.Profile.NetName);
    Press(a, "coop:fld_name"); Type(a, new string('\b', 20)); Press(a, "coop:server_0");
    Ok(a.G.Profile.NetName == "Аня", "имя: пустое не сохраняется");
    Press(a, "coop:fld_name"); Type(a, "ЙЙЙ"); Ok(a.Hub.Back() && a.Hub.Open == "coop" && !a.Hub.Typing && a.G.Profile.NetName == "Аня", "«Назад» при вводе отменяет ввод, окно остаётся");
    // адрес сервера
    string defHost = new Uri(D.Sys.Net.Url ?? CoopNet.DEFAULT_URL).Host;   // адрес по умолчанию — из systems.json (сейчас туннель на ноутбуке)
    Ok(Has(a, "coop:fld_url") && Shows(a, defHost), "раздел «Сервер» раскрыт, адрес по умолчанию", defHost);
    Press(a, "coop:fld_url"); Type(a, new string('\b', 60)); Type(a, "http://192.168.1.5:8790/\n");
    Ok((string)a.G.Profile.Settings.Extra["netUrl"] == "http://192.168.1.5:8790/" && a.Net.Base() == "http://192.168.1.5:8790" && a.Net.WsUrl() == "ws://192.168.1.5:8790/ws", "адрес сервера сохраняется в settings.netUrl");
    Ok(ProfileData.FromJObject(JObject.Parse(a.G.Profile.ToJson())).Settings.Extra["netUrl"] != null, "адрес сервера переживает сохранение");
    Press(a, "coop:fld_url"); Type(a, new string('\b', 60)); Press(a, "coop:server_0"); Ok(a.Net.Base() == (D.Sys.Net.Url ?? CoopNet.DEFAULT_URL), "пустой адрес — из systems.json");
    // нет сервера
    s.Down = true; Press(a, "coop:create_0"); Frame(a);
    Ok(a.Last.StartsWith(T("Нет связи с сервером: ")), "нет сервера — сообщение", a.Last); s.Down = false;
    // комната
    Press(a, "coop:create_0"); Frame(a); Frame(a);
    Ok(a.Co != null && a.Co.Role == "host" && Shows(a, "ABCD") && Has(a, "coop:start_0") && Has(a, "coop:leave_0") && Has(a, "coop:~lvl_1.1") && Has(a, "coop:~lvl_rift"), "хозяин: код комнаты, выбор уровня, «Начать забег»");
    Ok(Shows(a, "👑 Аня (вы)"), "хозяин в списке игроков");
    // вход по коду
    b.Hub.OpenPanel("coop", null);
    Press(b, "coop:fld_code"); Type(b, "ab"); Press(b, "coop:join_0");
    Ok(b.Last == T("Код комнаты — 4 знака"), "короткий код — сообщение");
    Press(b, "coop:fld_code"); Type(b, "\b\bzzzz9"); Press(b, "coop:join_0"); Frame(b); Frame(b);
    Ok(b.Last == T("Комната не найдена"), "неверный код — сообщение", b.Last);
    Press(b, "coop:fld_code"); Type(b, "\b\b\b\babcd"); Press(b, "coop:join_0"); Frame(b); Frame(b); Frame(a); Frame(b);
    Ok(b.Co.Role == "guest" && b.Co.Code == "ABCD" && Has(b, "coop:leave_0") && !Has(b, "coop:start_0"), "гость вошёл по коду (регистр не важен): ждёт хозяина");
    Ok(Shows(a, D.Heroes["fox"].Name.Split(' ')[0]) && Shows(b, D.Heroes["hunter"].Name.Split(' ')[0]), "игроки видят героев друг друга");
    // гость не запускает свои забеги
    b.Hub.OpenPanel("daily", null); Press(b, "daily:go_0");
    Ok(b.Last == T("Вы в комнате кооператива — забег начнёт хозяин") && b.G.Scene == "hub", "гость комнаты не запускает испытание дня");
    b.Hub.OpenPanel("coop", null);
    // забег
    Press(a, "coop:~lvl_1.2"); Press(a, "coop:start_0"); Frame(b); Frame(b);
    Ok(a.G.Scene == "dungeon" && a.G.World.Level.Id == "1.2" && a.Hub.Open == null && a.G.World.Heroes.Count == 2 && !a.G.World.Paused, "хозяин начал выбранный уровень: окно закрыто, герой гостя в мире");
    Ok(b.G.World.CoopGuest && b.Hub.Open == null && b.G.World.Level.Id == "1.2", "гость вошёл в забег, его окно закрыто");
    c.Hub.OpenPanel("coop", null); Press(c, "coop:fld_code"); Type(c, "ABCD"); Press(c, "coop:join_0"); Frame(c); Frame(c);
    Ok(c.Last == T("Забег в этой комнате уже начался"), "вход во время забега закрыт", c.Last);
    for (int f = 0; f < 60; f++) { a.Net.Tick(0.02); b.Net.Tick(0.02); a.G.Update(1.0 / 30, new GameInput()); b.G.Update(1.0 / 30, new GameInput { MoveX = 1 }); }
    Ok(b.G.World.Heroes.Exists((h) => h.NetName == "Аня") && b.Co.Errors == 0, "гость видит хозяина с именем");
    a.G.LeaveDungeon("win"); Frame(b); Frame(b);
    Ok(b.G.Scene == "hub" && b.Banners.Contains(T("Кооп-забег пройден!")), "итог забега у гостя");
    c.Toasts.Clear(); Press(c, "coop:join_0"); Frame(c); Frame(c);
    Ok(c.Co.Role == "guest" && a.Co.Role == "host", "после забега комната снова открыта");
    // выход
    b.Hub.OpenPanel("coop", null); Press(b, "coop:leave_0"); Frame(a);
    Ok(b.Co.Role == null && Has(b, "coop:create_0") && a.Co.Players.Count == 2, "гость вышел из комнаты");
    a.Hub.OpenPanel("coop", null); Press(a, "coop:leave_0"); Frame(c); Frame(c);
    Ok(a.Co.Role == null && c.Co.Role == null && c.Last == T("Хозяин закрыл комнату"), "хозяин закрыл комнату — сообщение гостю", c.Last);
    // обрыв связи
    Press(a, "coop:create_0"); Frame(a); Frame(a); a.S.Drop(); Frame(a);
    Ok(a.Co.Role == null && a.Last == T("Связь с комнатой потеряна"), "обрыв связи — сообщение", a.Last);
    Press(a, "coop:modes_0"); Ok(a.Hub.Open == null && a.Modes == 1, "«Режимы» возвращает к кристаллу");
    // клавиатура телефона
    var tk = new Touch(); b.Hub.TouchKeyboard = (t, max, url) => { tk.T = t; return tk; };
    b.Hub.OpenPanel("coop", null); Press(b, "coop:fld_name"); tk.T = "Телефон"; Frame(b); tk.D = true; Frame(b);
    Ok(b.G.Profile.NetName == "Телефон" && !b.Hub.Typing, "клавиатура телефона: имя применяется при закрытии");
  }
  sealed class Touch : ITouchText { public string T = ""; public bool D; public string Text { get { return T; } } public bool Done { get { return D; } } }

  // ---------- рекорды ----------
  static void Scores() {
    var s = new Server(); var a = NewPl(s, "hunter");
    a.H.Wait = true; a.Hub.OpenPanel("daily", null);
    Ok(Shows(a, T("Таблица рекордов: загрузка…").Split(' ')[0]) && a.H.Urls.Count == 1 && a.H.Urls[0].EndsWith("/api/top?board=daily&key=" + U.Str(a.G.DailyInfo().Key) + "&n=10"), "испытание дня: таблица запрошена", a.H.Urls[0]);
    a.H.Top = "{\"top\":[{\"name\":\"Боря[b]\",\"hero\":\"golem\",\"time\":65,\"pct\":0},{\"name\":\"Вика\",\"hero\":\"нет\",\"time\":130}]}"; a.H.Hold();
    Ok(Shows(a, "1. Боря[b]") && Shows(a, "1:05") && Shows(a, "2:10"), "испытание дня: строки таблицы");
    for (int i = 0; i < 5; i++) Frame(a);
    Ok(a.H.Urls.Count == 1, "таблица запрашивается один раз на открытие");
    a.H.Wait = false; a.H.Code = 0; a.Hub.OpenPanel("daily", null); Ok(Shows(a, "недоступна"), "нет связи — сообщение в окне");
    a.H.Code = 200; a.H.Top = "{\"top\":[]}"; a.Hub.OpenPanel("weekly", null);
    Ok(Shows(a, "Пока") && a.H.Urls.Last().Contains("board=weekly&key=" + U.Str(a.G.WeekInfo().Key)), "испытание недели: пустая таблица");
    a.H.Top = "{\"top\":[{\"name\":\"Гена\",\"hero\":\"fox\",\"time\":99,\"pct\":55}]}"; a.Hub.OpenPanel("weekly", null);
    Ok(Shows(a, "+55% · 1:39"), "испытание недели: прибавка и время");
    Press(a, "weekly:wm0_0"); Press(a, "weekly:wm3_0"); Press(a, "weekly:wm0_1"); Press(a, "weekly:wm0_1");
    double pct = Game.WEEKLY_MODS[0].Pct + Game.WEEKLY_MODS[3].Pct;
    Ok(Shows(a, "+" + U.Str(pct) + "%"), "условия выбираются и снимаются");
    Press(a, "weekly:go_0");
    Ok(a.G.Scene == "dungeon" && a.G.World.Weekly != null && a.G.World.Weekly.Pct == pct && a.G.World.AllDark && a.Hub.Open == null, "испытание недели начинается с выбранными условиями");
    a.G.LeaveDungeon("leave");
    a.Hub.OpenPanel("daily", null); Press(a, "daily:go_0");
    Ok(a.G.Scene == "dungeon" && a.G.World.Daily == a.G.DailyInfo().Key, "испытание дня начинается");
    // отправка рекорда при победе
    CoopNet.Active = a.Net;
    var w = a.G.World; foreach (var r in w.Dungeon.Rooms) r.Cleared = true;
    w.Player.X = w.Dungeon.BossRoom.X; w.Player.Y = w.Dungeon.BossRoom.Y + 40;
    for (int f = 0; f < 400 && !w.Dungeon.Finished; f++) { w.Player.Hp = w.Player.MaxHp; a.G.Update(1.0 / 30, new GameInput()); var b = w.Enemies.Find((e) => e.IsBoss && !e.Dead && e.SpawnT <= 0); if (b != null && f > 60) { b.Hp = 0; w.KillEnemy(b); } }
    CoopNet.Active = null;
    Ok(a.H.Posts.Count == 1 && a.H.Posts[0].Contains("/api/score") && a.H.Posts[0].Contains("\"board\":\"daily\"") && a.H.Posts[0].Contains("\"hero\":\"hunter\""), "победа в испытании дня отправляет рекорд", a.H.Posts.Count > 0 ? a.H.Posts[0] : "нет");
    a.Hub.Net = null; a.G.StartHub(); a.Hub.OpenPanel("daily", null); Ok(Shows(a, "недоступна"), "без сети окно работает");
  }

  // ---------- рисунок мира гостя ----------
  static void Draw() {
    var s = new Server(); Pl a = NewPl(s, "hunter"), b = NewPl(s, "fox");
    b.R = new Renderer(GfxHost.CreateCanvas(1280, 720)); b.R.SetWorld(b.G.World);
    a.Hub.OpenPanel("coop", null); b.Hub.OpenPanel("coop", null);
    Press(a, "coop:create_0"); Frame(a); Frame(a);
    Press(b, "coop:fld_code"); Type(b, a.Co.Code); Press(b, "coop:join_0"); Frame(b); Frame(b); Frame(a); Frame(b);
    b.Hub.Close(); a.Hub.Close();
    int bosses = 0, arenas = 0, frames = 0, bad = 0, lvls = 0; string first = null;
    var runs = new List<CoopRunSpec> { new CoopRunSpec { Mode = "story", Lid = "1.1" }, new CoopRunSpec { Mode = "rift" } };
    foreach (var id in D.LevelOrder) if (D.Levels[id].Finale != "exit") runs.Add(new CoopRunSpec { Mode = "story", Lid = id });
    foreach (var run in runs) {
      lvls++;
      if (a.Co.HostStart(run) != null) { bad++; continue; }
      b.Net.Tick(0.02);
      var w = a.G.World; w.AutoChoice = true;
      bool boss = run.Lid != null && run.Lid != "1.1";
      if (boss) { foreach (var r in w.Dungeon.Rooms) r.Cleared = true; foreach (var h in w.Heroes) { h.X = w.Dungeon.BossRoom.X; h.Y = w.Dungeon.BossRoom.Y + 40; } }
      bool sawBoss = false;
      for (int f = 0; f < 300; f++) {
        try {
          foreach (var h in w.Heroes) h.Hp = f % 90 < 60 ? h.MaxHp : Math.Max(1, h.Hp);
          // взрывы, огонь и добыча — рисуются и у гостя
          if (f == 30) { for (int q = 0; q < 3; q++) w.DropLoot(w.Player.X, w.Player.Y, q == 0 ? "coin" : q == 1 ? "orb_h" : "item", q == 2 ? "potion_s" : null, 1); w.DropWeapon(w.Player.X, w.Player.Y, D.Weapons.Keys[3]); if (w.Breakables.Count > 0) w.BreakProp(w.Breakables[0]); Env.Soak(w, Env.TileOf(w, w.Player.X, w.Player.Y), 1); }
          foreach (var e in w.Enemies) if (e.IsBoss && !e.Dead && f == 150) e.Hp = e.MaxHp * 0.3;   // следующая фаза босса
          a.Net.Tick(0.02); a.G.Update(1.0 / 30, new GameInput { Attack = true, Skill = f % 40 == 0, Ult = f % 70 == 0, MoveX = U.Cos(f * 0.1), MoveY = U.Sin(f * 0.1) });
          b.Net.Tick(0.02); b.G.Update(1.0 / 30, new GameInput { Attack = true, Dodge = f % 50 == 0, Skill = f % 60 == 0, MoveX = U.Sin(f * 0.1) });
          if (f % 3 == 0) { b.R.Render(1.0 / 10); frames++; }
          if (b.G.World.Enemies.Exists((e) => e.IsBoss || e.Mini)) sawBoss = true;
          if (b.G.World.Arena != null && b.G.World.Arena.Objects.Count > 0) arenas++;
        } catch (Exception e) { bad++; if (first == null) first = (run.Lid ?? run.Mode) + " кадр " + f + ": " + string.Join(" | ", e.ToString().Split('\n').Take(4)); }
      }
      if (boss && sawBoss) bosses++;
      a.G.LeaveDungeon("leave"); b.Net.Tick(0.02);
    }
    Ok(bad == 0 && b.Co.Errors == 0, "мир гостя рисуется без ошибок: сюжет, разлом, все боссы и мини-боссы", "забегов " + lvls + ", кадров рисунка " + frames + (bad > 0 ? ", исключений " + bad + " — " + first : ""));
    Ok(bosses >= 9, "боссы видны гостю", bosses + ", кадров с механизмами арены " + arenas);
    Ok(b.G.Scene == "hub" && a.Co.Role == "host" && b.Co.Role == "guest", "после всех забегов комната цела");
  }
}

}
