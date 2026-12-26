// Функциональные проверки окон группы 4 (станции данжа и настройки): dotnet run -c Release --no-build -- --checks4
// Каждая проверка строит один и тот же мир дважды (те же seed уровня, ГСЧ мира, Math.random, часы и счётчик uid):
//   A — нажатие кнопки окна (по ключу из kit.Clickables), как игрок: подойти к станции → Game.Handle(interact) → окно → кнопка;
//   B — те же функции ядра, что вызывает JS-окно (Stations, Dungeon, World, Modes, ProfileService), в том же порядке.
// Снимки профиля (JSON без lastSaveAt) и мира (добыча, станция, герои, благословения, события, состояние ГСЧ) должны совпасть.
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

public static class ChecksGroup4 {
  sealed class SeqRandom : IRandomSource { readonly Rng r; public SeqRandom(long s) { r = new Rng(s); } public double Next() { return r.Next(); } }

  // Мир одной проверки.
  sealed class Ctx {
    public Game G; public HubUi Hub; public Windows Win; public GameUi Ui; public Mem Store;
    public World W { get { return G.World; } }
    public ProfileData Pr { get { return G.Profile; } }
    public Npc St;
    public readonly List<string> Toasts = new List<string>(), Sounds = new List<string>();
    public readonly List<KeyValuePair<Npc, double>> Pops = new List<KeyValuePair<Npc, double>>();
    public readonly List<double> Vol = new List<double>(), Mus = new List<double>();
    public readonly List<string> Langs = new List<string>();
    public string Copied; public int Backs;
  }

  static GameData D; static Kit kit; static Canvas screen;
  static int oks, fails;
  static readonly Dictionary<string, KeyValuePair<string, long>> seeds = new Dictionary<string, KeyValuePair<string, long>>();

  static void Ok(bool cond, string name, string detail = "") {
    if (cond) { oks++; Console.WriteLine("OK   " + name + (detail.Length > 0 ? " — " + detail : "")); }
    else { fails++; Console.WriteLine("FAIL " + name + (detail.Length > 0 ? " — " + detail : "")); }
  }
  static void Same(string name, string a, string b, string detail = "") {
    if (a == b) { Ok(true, name, detail); return; }
    int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
    Func<string, string> cut = (s) => s.Substring(Math.Max(0, i - 60), Math.Min(s.Length - Math.Max(0, i - 60), 200));
    Ok(false, name, "расхождение с ядром у позиции " + i + "\n     окно: " + cut(a) + "\n     ядро: " + cut(b));
  }

  // ---------- окружение ----------
  static void Env(long seed) { U.RandomSource = new SeqRandom(seed); U.ResetUid(5000); U.NowMs = () => 1763400000000L; }

  static Ctx NewCtx(long seed) {
    Env(seed);
    var c = new Ctx { Store = new Mem(), Ui = new GameUi() };
    c.G = new Game(D, c.Store, c.Ui);
    c.Win = new Windows(kit);
    c.Hub = new HubUi(kit) { Game = c.G, D = D, Win = c.Win, Toast = (t) => c.Toasts.Add(t), Sound = (n) => c.Sounds.Add(n),
      SetPop = (n, v) => c.Pops.Add(new KeyValuePair<Npc, double>(n, v)), SetVolume = (v) => c.Vol.Add(v), SetMusic = (v) => c.Mus.Add(v),
      OnLanguage = (l) => c.Langs.Add(l), CopyText = (t) => c.Copied = t, PasteText = () => c.Copied, OnSettingsBack = () => c.Backs++ };
    c.Ui.Hub = c.Hub;
    // свой профиль без тестовых денег: списание монет видно
    var p = c.G.Profile;
    p.Settings.DevMoney = false; p.Settings.DevUnlock = false;
    p.Coins = 1000; p.Zcoin = 50;
    foreach (var l in D.LevelOrder) p.Cleared[l] = new ClearedData { Count = 1, Best = 60 };
    return c;
  }
  // Найти уровень и seed, где procNav ставит станцию deco (и событие ev), войти в данж и встать у станции.
  static Game finder;   // поиск seed — в отдельной игре, чтобы не сдвигать ГСЧ проверяемых миров
  static KeyValuePair<string, long> FindSeed(string deco, string ev) {
    string key = deco + "|" + ev;
    KeyValuePair<string, long> f;
    if (!seeds.TryGetValue(key, out f)) {
      if (finder == null) finder = new Game(D, new Mem(), new GameUi());
      f = new KeyValuePair<string, long>(null, 0);
      for (int li = 0; li < D.LevelOrder.Count && li < 12 && f.Key == null; li++) {
        var L = D.Levels[D.LevelOrder[li]];
        for (long s = 1; s <= 400; s++) {
          var nav = finder.ProcNav(L, new EnterOpts { Mode = "story" }, s);
          if (nav.Proc != null && nav.Proc.Deco.Exists((d) => d.Station && d.Type == deco && (ev == null || d.Event == ev))) { f = new KeyValuePair<string, long>(L.Id, s); break; }
        }
      }
      seeds[key] = f;
    }
    return f;
  }
  static bool EnterAt(Ctx c, string deco, string ev, string action) {
    var f = FindSeed(deco, ev);
    if (f.Key == null) return false;
    c.G.EnterDungeon(D.Levels[f.Key], new EnterOpts { Mode = "story", Seed = f.Value });
    c.St = c.W.Npcs.Find((n) => n.Action == action && n.Station == deco && (ev == null || n.Event == ev));
    if (c.St == null) return false;
    c.W.Player.X = c.St.X; c.W.Player.Y = c.St.Y + 30;
    c.W.Events.Clear();
    return true;
  }

  // ---------- кадры и нажатия ----------
  static void Frame(Ctx c, List<Ptr> ptrs = null) {
    var g = screen.GetContext();
    kit.Ptrs.Clear(); if (ptrs != null) kit.Ptrs.AddRange(ptrs);
    kit.Clickables = new List<KeyValuePair<string, Box>>();
    kit.Begin(g, 1280, 720, 1, 1);
    if (c.Hub.Open != null) c.Hub.Frame(); else if (c.Win.Open != null) c.Win.Frame();
    kit.End();
  }
  static bool Has(Ctx c, string key) { Frame(c); return kit.Clickables.Any((x) => x.Key == key); }
  static bool Press(Ctx c, string key, bool quiet = false) {
    Frame(c);
    var cur = kit.Clickables.FirstOrDefault((x) => x.Key == key);
    if (cur.Key == null) {
      if (quiet) return false; Console.WriteLine("     (нет кнопки " + key + "; есть: " + string.Join(", ", kit.Clickables.Select((x) => x.Key).Where((k) => !k.StartsWith("_")).Take(30)) + ")"); return false; }
    PressAt(c, cur.Value.Cx, cur.Value.Cy);
    return true;
  }
  static void PressAt(Ctx c, double x, double y) {
    Frame(c, new List<Ptr> { new Ptr { Id = 1, X = x, Y = y, Pressed = true, Held = true } });
    Frame(c, new List<Ptr> { new Ptr { Id = 1, X = x, Y = y, Released = true } });
  }
  static void Interact(Ctx c) { c.G.Handle(new GameEvent { Type = "interact", Obj = c.St }); Frame(c); }

  // ---------- снимки ----------
  static string ProfileSnap(ProfileData p) { var o = JObject.Parse(p.ToJson()); o.Remove("lastSaveAt"); return o.ToString(Newtonsoft.Json.Formatting.None); }
  static string R(double v) { return Js.Str(Math.Round(v * 100) / 100); }
  static string WorldSnap(Ctx c) {
    var w = c.W; var sb = new StringBuilder();
    sb.Append("loot:");
    foreach (var l in w.LootList) sb.Append(l.Kind + "/" + l.Id + "/" + R(l.N) + "/" + (l.Roll != null ? l.Roll.Arch : "") + "@" + R(l.X) + "," + R(l.Y) + ";");
    var st = c.St;
    if (st != null) {
      sb.Append(" st:" + st.Used + "/" + st.Held + "/" + st.Slot + "/" + R(st.Heat) + "/" + R(st.Spins));
      if (st.Stock != null) foreach (var s in st.Stock) sb.Append("/" + s.Id + (s.Sold ? "!" : ""));
    }
    sb.Append(" heroes:"); foreach (var h in w.Heroes) sb.Append(h.Id + (h.Merc ? "*" : "") + "=" + R(h.Hp) + "/" + R(h.MaxHp) + "c" + R(h.Status.Curse) + ";");
    sb.Append(" bless:"); foreach (var kv in w.Bless) sb.Append(kv.Key + "=" + R(kv.Value) + ";");
    sb.Append(" count:"); foreach (var kv in w.BlessCount) sb.Append(kv.Key + "=" + R(kv.Value) + ";");
    sb.Append(" ev:"); foreach (var e in w.Events) sb.Append(e.Type + "/" + e.Kind + "/" + e.Sub + "/" + (e.Blessings != null ? string.Join(",", e.Blessings.Select((b) => b.Id)) : "") + ";");
    sb.Append(" active:" + (w.Dungeon.Active != null ? w.Dungeon.Active.Id + "/" + w.Dungeon.Active.Wave : "-"));
    sb.Append(" rng:" + R(w.Rng.Next() * 1e6) + " rnd:" + R(U.Random() * 1e6));
    return sb.ToString();
  }
  static string Snap(Ctx c) { return ProfileSnap(c.Pr) + "\n" + WorldSnap(c); }

  // Одна проверка станции: один и тот же мир, A — окно, B — ядро.
  static void Station(string name, string deco, string ev, string action, Action<Ctx> setup, Action<Ctx> ui, Action<Ctx> core, Action<Ctx> after = null) {
    FindSeed(deco, ev);
    var a = NewCtx(41);
    if (!EnterAt(a, deco, ev, action)) { Ok(false, name, "не найден данж со станцией " + deco + " " + ev); return; }
    if (setup != null) setup(a);
    ui(a);
    string sa = Snap(a);
    var b = NewCtx(41);
    EnterAt(b, deco, ev, action);
    if (setup != null) setup(b);
    core(b);
    string sb = Snap(b);
    Same(name, sa, sb, a.Toasts.Count > 0 ? "«" + string.Join(" | ", a.Toasts) + "»" : "без сообщений");
    if (after != null) after(a);
  }

  // ---------------------------------------------------------------- проверки
  public static int Run() {
    I18n.Lang = "ru";
    var src = new FileData();
    GfxHost.NewSurface = (w, h) => new NullSurface(w, h);
    GfxHost.LoadImage = (s) => new StubImage { Width = 32, Height = 32, Name = s };
    D = DataLoader.Load(src);
    Assets.Init(D, src); UiIcons.Init(D);
    kit = new Kit();
    screen = GfxHost.CreateCanvas(1280, 720);
    var now0 = U.NowMs; var rnd0 = U.RandomSource;
    try {
      SelfCheck();
      Vending(); Forge(); Statue(); Events(); Camp(); Trial(); Settings(); TourFlow(); JoyRelease(); BossHints();
    } catch (Exception e) {
      fails++; Console.WriteLine("FAIL исключение: " + e.GetType().Name + ": " + e.Message + "\n" + e.StackTrace);
    }
    U.NowMs = now0; U.RandomSource = rnd0;
    Console.WriteLine((fails == 0 ? "Все проверки группы 4 прошли" : "Проверок с ошибками: " + fails) + " — OK " + oks + ", FAIL " + fails);
    return fails == 0 ? 0 : 1;
  }

  // ---------- джойстик не «залипает»: палец пропал без «отпущен» — джойстик отпущен ----------
  static void JoyRelease() {
    var hud = new Hud(kit); var s = new HudState();
    Func<List<Ptr>, HudInput> fr = (ptrs) => {
      kit.Ptrs.Clear(); if (ptrs != null) kit.Ptrs.AddRange(ptrs);
      kit.Clickables = new List<KeyValuePair<string, Box>>();
      kit.Begin(screen.GetContext(), 1280, 720, 1, 1); var r = hud.Frame(s, 1.0 / 60); kit.End(); return r;
    };
    fr(new List<Ptr> { new Ptr { Id = 3, X = 200, Y = 500, Pressed = true, Held = true } });
    var a = fr(new List<Ptr> { new Ptr { Id = 3, X = 280, Y = 500, Held = true } });
    Ok(a.JoyActive && a.MoveX > 0.5, "джойстик: палец ведёт вправо — герой идёт вправо", Js.Str(a.MoveX));
    var b = fr(new List<Ptr>());   // «отпущен» потерялся (окно, отмена касания)
    Ok(!b.JoyActive && b.MoveX == 0 && b.MoveY == 0, "джойстик: палец пропал без «отпущен» — джойстик отпущен");
    var c2 = fr(new List<Ptr>());
    Ok(!c2.JoyActive && c2.MoveX == 0, "джойстик: и дальше не ведёт в старую сторону");
    fr(new List<Ptr> { new Ptr { Id = 3, X = 200, Y = 500, Pressed = true, Held = true } });
    var d = fr(new List<Ptr> { new Ptr { Id = 3, X = 200, Y = 420, Held = true } });
    Ok(d.JoyActive && d.MoveY < -0.5, "джойстик: новое касание снова управляет", Js.Str(d.MoveY));
  }

  // ---------- бой с боссом: верх экрана — только ему, подсказки — слева внизу, не больше трёх сразу ----------
  static void BossHints() {
    foreach (var scr in new[] { new[] { 960, 540, 1 }, new[] { 1280, 800, 1 }, new[] { 1280, 720, 0 } }) {
      int W = scr[0], H = scr[1]; string at = W + "×" + H + (scr[2] == 1 ? " касание" : "") + ": ";
      var hud = new Hud(kit) { Touch = scr[2] == 1 };
      var s = new HudState { Scene = "dungeon", Hp = 80, MaxHp = 100, Title = "ЗАГОЛОВОК", BossFight = true, BossName = "БОСС", BossInfo = "Стихия: Тьма", BossFrac = 0.5 };
      var text = new List<string>(); var tx = new List<double>(); var ty = new List<double>();
      Action<double> fr = (dt) => {
        text.Clear(); tx.Clear(); ty.Clear(); kit.Ptrs.Clear();
        kit.Begin(screen.GetContext(), W, H, 1, 1.15);
        SkyArc.Gfx.Ctx.Log = (l) => {
          int a = l.IndexOf("fillText("); if (a < 0) return;
          string q = l.Substring(a + 9).TrimEnd(')'); int c2 = q.LastIndexOf(','), c1 = q.LastIndexOf(',', c2 - 1);
          text.Add(q.Substring(0, c1)); tx.Add(Js.Num(q.Substring(c1 + 1, c2 - c1 - 1))); ty.Add(Js.Num(q.Substring(c2 + 1)));
        };
        try { hud.Frame(s, dt); } finally { SkyArc.Gfx.Ctx.Log = null; }
        kit.End();
      };
      Func<string, int> idx = (t) => text.FindIndex((x) => x.Contains(t));
      Func<int> shown = () => text.Count((x) => x.Contains("совет-"));
      hud.Toast("совет-до боя"); s.BossFight = false; fr(0.1); fr(0.1);
      Ok(idx("ЗАГОЛОВОК") >= 0 && idx("совет-до") >= 0 && ty[idx("совет-до")] < 130, at + "до боя заголовок и сообщение сверху");
      s.BossFight = true; fr(0.1);
      Ok(idx("ЗАГОЛОВОК") < 0 && idx("БОСС") >= 0, at + "в бою сверху босс, без названия уровня");
      Ok(idx("совет-до") >= 0 && tx[idx("совет-до")] < W * 0.4 && ty[idx("совет-до")] > 200, at + "сообщение, показанное до боя, ушло вниз влево");
      for (int i = 1; i <= 4; i++) hud.Toast("совет-" + i);
      hud.Toast("совет-фаза", true);
      int max = 0, phaseAt = -1, twoAt = -1; bool left = true;
      for (int f = 0; f < 900; f++) {
        fr(1 / 60.0); max = Math.Max(max, shown());
        for (int i = 0; i < text.Count; i++) if (text[i].Contains("совет-") && (tx[i] > W * 0.4 || ty[i] < 90 || ty[i] > H * 0.72)) left = false;
        if (phaseAt < 0 && idx("совет-фаза") >= 0) phaseAt = f;
        if (twoAt < 0 && idx("совет-2") >= 0) twoAt = f;
      }
      Ok(max == 3, at + "в бою не больше трёх подсказок сразу", Js.Str(max));
      Ok(left, at + "подсказки боя — слева, над джойстиком и ниже босса");
      Ok(phaseAt == 0 && twoAt > 0, at + "смена фазы — вне очереди");
      Ok(shown() == 0, at + "все подсказки показаны и погасли");
      s.Sub = "совет-цель"; for (int i = 5; i <= 8; i++) hud.Toast("совет-" + i);
      max = 0; for (int f = 0; f < 60; f++) { fr(1 / 60.0); max = Math.Max(max, shown()); }
      Ok(max == 3 && tx[idx("совет-цель")] < W * 0.4, at + "строка цели — одна из трёх подсказок", Js.Str(max));
      s.BossFight = false; s.BossName = null; s.Sub = ""; for (int f = 0; f < 30; f++) fr(1 / 60.0);
      Ok(shown() == 1 && ty[idx("совет-")] < 130 && idx("ЗАГОЛОВОК") >= 0, at + "после боя — снова одно сообщение сверху", Js.Str(shown()));
    }
  }

  // ---------- обучение-демо первого входа (Core/Tour.cs, как tools/tour_test.js) ----------
  static void TourFlow() {
    var c = NewCtx(77);
    var p = ProfileService.Fresh(); p.Settings.DevMoney = false; p.Settings.DevUnlock = false;
    c.G.Profile = p; c.G.Tour = null;
    c.G.StartHub();
    var tr = c.G.Tour;
    Ok(tr != null && tr.Phase == "walk", "обучение-демо: новичку обход начинается при входе в лобби");
    var keys = tr != null ? tr.Stops.ConvertAll((s) => s.Key) : new List<string>();
    Ok(keys.Contains("merchant") && keys.Contains("smith") && keys.Contains("hero") && keys.Count > 0 && keys[keys.Count - 1] == "crystal" && !keys.Contains("grocer"), "обучение-демо: места обхода, кристалл последним", string.Join(",", keys));
    var h = c.G.World.Player; double x0 = h.X, y0 = h.Y;
    Func<double, Func<bool>, double> run = (sec, cond) => { double t = 0; while (t < sec) { c.G.Update(1.0 / 30, new GameInput()); t += 1.0 / 30; if (cond != null && cond()) return t; } return -1; };
    run(1.5, null);
    Ok(U.Dist(h.X, h.Y, x0, y0) > 40, "обучение-демо: бот сам ведёт героя");
    string btn; Ok(c.Hub.GuideTick(c.G.World, p, c.G.World.Player, out btn) == null, "обучение-демо: шаги обучения не показываются, пока ведёт бот");
    double tIn = run(150, () => c.G.World.Kind == "dungeon");
    Ok(tIn >= 0 && c.G.World.Level != null && c.G.World.Level.Id == D.LevelOrder[0], "обучение-демо: бот обошёл лобби и начал уровень 1.1", Js.Str(Math.Round(tIn)) + " с");
    double tEnd = run(70, () => c.G.Tour == null || c.G.Tour.Phase == "end");
    Ok(tEnd >= 0 && !Tour.Driving(c.G), "обучение-демо: бот провёл первый бой и отдал управление", Js.Str(Math.Round(tEnd)) + " с");
    run(5, null);
    Ok(c.G.Tour == null && p.Guide.Tour == 1, "обучение-демо: закончилось и отмечено");
    Ok(!Guide.StepDone(p, "move") && !Guide.StepDone(p, "attack"), "обучение-демо: шаги первого забега ботом не засчитаны");
    Ok(ProfileData.FromJObject(JObject.Parse(p.ToJson())).Guide.Tour == 1, "обучение-демо: отметка сохраняется в профиле");
    // пропуск и повтор
    var c2 = NewCtx(78);
    var p2 = ProfileService.Fresh(); p2.Settings.DevMoney = false; p2.Settings.DevUnlock = false;
    c2.G.Profile = p2; c2.G.Tour = null; c2.G.StartHub();
    for (int i = 0; i < 60; i++) c2.G.Update(1.0 / 30, new GameInput());
    Tour.Finish(c2.G, true);
    var h2 = c2.G.World.Player; double x2 = h2.X, y2 = h2.Y;
    for (int i = 0; i < 30; i++) c2.G.Update(1.0 / 30, new GameInput());
    Ok(c2.G.Tour == null && p2.Guide.Tour == 1 && U.Dist(h2.X, h2.Y, x2, y2) < 1, "обучение-демо: пропуск — бот сразу перестаёт вести");
    c2.G.StartHub();
    Ok(c2.G.Tour == null, "обучение-демо: второй раз не начинается");
  }

  // ---------- проверка проверки: заведомо другое действие ядра должно дать расхождение ----------
  static void Differs(string name, string deco, string ev, string action, Action<Ctx> setup, Action<Ctx> ui, Action<Ctx> core) {
    FindSeed(deco, ev);
    var a = NewCtx(41); EnterAt(a, deco, ev, action); if (setup != null) setup(a); ui(a); string sa = Snap(a);
    var b = NewCtx(41); EnterAt(b, deco, ev, action); if (setup != null) setup(b); core(b); string sb = Snap(b);
    Ok(sa != sb, "проверка проверки: " + name + " — расхождение замечено");
  }
  static void SelfCheck() {
    Console.WriteLine("— проверка самой проверки");
    Differs("окно купило слот 1, ядро — слот 2", "vending", null, "vending", null,
      (c) => { Interact(c); Press(c, "vending:slot_0"); }, (c) => { Stations.Buy(c.Pr, c.St, 1, c.W); });
    Differs("гадалка с другим ГСЧ мира", "ev_fortune", "fortune", "event", (c) => c.W.Rng = new Rng(SeedFor((r) => r < 0.3)),
      (c) => { Interact(c); Press(c, "event:evGo_0"); }, (c) => { c.W.Rng = new Rng(SeedFor((r) => r >= 0.9)); Stations.EventAct(c.W, c.St, "go"); });
    Differs("статуя без счётчика statues", "godstatue", null, "statue", null,
      (c) => { Interact(c); Press(c, "statue:pray_0"); }, (c) => { c.W.Dungeon.OfferBlessing(T("Дар статуи")); c.Pr.Coins -= c.St.Price; c.St.Used = true; });
  }

  // ---------- автомат и торговец ----------
  static void Vending() {
    Console.WriteLine("— оружейный автомат и торговец (Stations.Buy)");
    // оружие: выпадает на пол, окно закрывается, станция «подпрыгивает»
    Station("автомат: купить оружие (слот 1)", "vending", null, "vending", null,
      (c) => { Interact(c); Ok(c.Hub.Open == "vending", "автомат: окно открылось у станции через Game.Handle(interact)"); Press(c, "vending:slot_0");
        Ok(c.Hub.Open == null && c.Pops.Count == 1 && c.Pops[0].Key == c.St && c.Pops[0].Value == 1 && c.Sounds.Contains("vend"), "автомат: после покупки оружия окно закрыто, SetPop(станция, 1), звук vend"); },
      (c) => { Ok(Stations.Buy(c.Pr, c.St, 0, c.W) == null, "ядро: Buy без ошибки"); c.W.Emit("fx", new GameEvent { Kind = "sparkle", X = c.St.X, Y = c.St.Y - 20, Color = "#ffd23f" }); c.G.Save(); });
    // зелье: в инвентарь, окно остаётся
    Station("автомат: купить зелья (слот 4)", "vending", null, "vending", null,
      (c) => { Interact(c); Press(c, "vending:slot_3"); Ok(c.Hub.Open == "vending", "автомат: после покупки зелья окно открыто"); },
      (c) => { Stations.Buy(c.Pr, c.St, 3, c.W); c.W.Emit("fx", new GameEvent { Kind = "sparkle", X = c.St.X, Y = c.St.Y - 20, Color = "#ffd23f" }); c.G.Save(); });
    // нет монет: слот неактивен, ничего не меняется
    Station("автомат: без монет слот не нажимается", "vending", null, "vending", (c) => c.Pr.Coins = 0,
      (c) => { Interact(c); Ok(!Press(c, "vending:slot_0", true), "автомат: слот без монет неактивен"); },
      (c) => { });
    // проданный слот повторно не продаётся
    Station("автомат: проданный слот не продаётся второй раз", "vending", null, "vending", null,
      (c) => { Interact(c); Press(c, "vending:slot_3"); Ok(!Press(c, "vending:slot_3", true), "автомат: проданный слот неактивен"); },
      (c) => { Stations.Buy(c.Pr, c.St, 3, c.W); c.W.Emit("fx", new GameEvent { Kind = "sparkle", X = c.St.X, Y = c.St.Y - 20, Color = "#ffd23f" }); c.G.Save(); });
    // торговец: броня и предмет забега падают на пол
    Station("торговец: купить броню", "stall", null, "vending", null,
      (c) => { Interact(c); Press(c, "vending:slot_0"); Ok(c.Hub.Open == null, "торговец: после покупки брони окно закрыто"); },
      (c) => { Stations.Buy(c.Pr, c.St, 0, c.W); c.W.Emit("fx", new GameEvent { Kind = "sparkle", X = c.St.X, Y = c.St.Y - 20, Color = "#ffd23f" }); c.G.Save(); });
    Station("торговец: купить семя (в инвентарь, окно открыто)", "stall", null, "vending", null,
      (c) => { Interact(c); Press(c, "vending:slot_" + (c.St.Stock.Count - 1)); Ok(c.Hub.Open == "vending", "торговец: после покупки семени окно открыто"); },
      (c) => { Stations.Buy(c.Pr, c.St, c.St.Stock.Count - 1, c.W); c.W.Emit("fx", new GameEvent { Kind = "sparkle", X = c.St.X, Y = c.St.Y - 20, Color = "#ffd23f" }); c.G.Save(); });
  }

  // ---------- переплавильня ----------
  static void TwoWeapons(Ctx c, string first = null) {
    var p = c.Pr; int a = p.ActiveSet, o = 1 - a;
    if (first != null) { var i = PF.AddInstance(p, first); p.Sets[a].Weapon = i.Uid; }
    p.Sets[o].Weapon = PF.AddInstance(p, "w_novice_sword").Uid;
    c.W.RefreshPlayerStats();
  }
  static void CoreLoad(Ctx c) { Ok(Stations.Load(c.Pr, c.St) == null, "ядро: Load без ошибки"); c.W.RefreshPlayerStats(); }
  static void CoreDone(Ctx c) { c.St.Heat = 1; c.W.Emit("shake", new GameEvent { Power = 2 }); c.W.RefreshPlayerStats(); c.G.Save(); }
  static void Forge() {
    Console.WriteLine("— переплавильня (Stations.Load / Melt / Upgrade / Unload)");
    string epic = D.Weapons.Keys.Find((k) => D.Weapons[k].Rarity == "epic" && !D.Weapons[k].Relic);
    string before = null;
    Station("печь: открыть и закрыть крестиком — оружие возвращается в руки", "forge", null, "forge", (c) => TwoWeapons(c),
      (c) => { string sets = c.Pr.Sets[0].Weapon + "|" + c.Pr.Sets[1].Weapon + "|" + c.Pr.ActiveSet; before = sets;
        Interact(c); Ok(c.Hub.Open == "forge" && !string.IsNullOrEmpty(c.St.Held), "печь: окно открыто, оружие лежит в печи");
        Press(c, "_x_forge");
        Ok(c.Hub.Open == null && string.IsNullOrEmpty(c.St.Held) && (c.Pr.Sets[0].Weapon + "|" + c.Pr.Sets[1].Weapon).Split('|').Contains(before.Split('|')[c.St.Slot]), "печь: после закрытия печь пуста, оружие снова в комплекте"); },
      (c) => { CoreLoad(c); Stations.Unload(c.Pr, c.St); c.W.RefreshPlayerStats(); });
    Station("печь: открыть и закрыть другим окном (Back) — тоже откат", "forge", null, "forge", (c) => TwoWeapons(c),
      (c) => { Interact(c); c.Hub.Back(); Frame(c); },
      (c) => { CoreLoad(c); Stations.Unload(c.Pr, c.St); c.W.RefreshPlayerStats(); });
    Station("печь: «На фрагменты»", "forge", null, "forge", (c) => TwoWeapons(c),
      (c) => { Interact(c); Press(c, "forge:fch_0"); Ok(c.Hub.Open == null && c.Sounds.Contains("melt"), "печь: после плавки окно закрыто, звук melt"); },
      (c) => { CoreLoad(c); var r = Stations.Melt(c.Pr, c.St); Ok(r.Err == null, "ядро: Melt без ошибки"); CoreDone(c); });
    Station("печь: «Оружие получше» (редкость выше, ГСЧ мира)", "forge", null, "forge", (c) => TwoWeapons(c),
      (c) => { Interact(c); Press(c, "forge:fch_1"); Ok(c.Hub.Open == null && c.Sounds.Contains("forge"), "печь: после ковки окно закрыто, звук forge"); },
      (c) => { CoreLoad(c); var r = Stations.Upgrade(c.Pr, c.St, c.W.Rng); Ok(r.Err == null, "ядро: Upgrade без ошибки"); CoreDone(c); });
    Station("печь: высшее оружие → то же +1", "forge", null, "forge", (c) => TwoWeapons(c, epic),
      (c) => { Interact(c); Press(c, "forge:fch_1"); },
      (c) => { CoreLoad(c); Stations.Upgrade(c.Pr, c.St, c.W.Rng); CoreDone(c); });
    Station("печь: одно оружие — окно не открывается, сообщение ядра", "forge", null, "forge", null,
      (c) => { Interact(c); Frame(c); Ok(c.Hub.Open == null && c.Toasts.Count == 1 && c.Toasts[0] == T("Нельзя расплавить последнее оружие — сначала подберите второе"), "печь: «" + string.Join("|", c.Toasts) + "»"); },
      (c) => { Stations.Load(c.Pr, c.St); });
    Station("печь: вторая плавка на уровне — «Печь остывает»", "forge", null, "forge", (c) => TwoWeapons(c),
      (c) => { Interact(c); Press(c, "forge:fch_0"); TwoWeapons(c); Interact(c); Frame(c); Ok(c.Hub.Open == null && c.Toasts.Last() == T("Печь остывает — одна плавка на уровень"), "печь: «" + c.Toasts.Last() + "»"); },
      (c) => { CoreLoad(c); Stations.Melt(c.Pr, c.St); CoreDone(c); TwoWeapons(c); Stations.Load(c.Pr, c.St); });
  }

  // ---------- статуя ----------
  // Выбор благословения — окно этапа 1 (Windows.ShowBlessing): связка строит ChoiceModel из события «blessing».
  static void PickBlessing(Ctx c, bool viaWindow) {
    var ev = c.W.Events.LastOrDefault((e) => e.Type == "blessing");
    if (ev == null) return;
    if (!viaWindow) { Modes.ApplyBlessing(c.W, ev.Blessings[0]); c.W.AwaitChoice = false; return; }
    var m = new ChoiceModel { Title = "благословение", Sub = ev.Sub };
    foreach (var b in ev.Blessings) m.Cards.Add(new RewardCard { Name = b.Name, Desc = b.Desc, Glyph = b.Icon });
    m.OnPick = (i) => { Modes.ApplyBlessing(c.W, ev.Blessings[i]); c.W.AwaitChoice = false; };
    c.Win.ShowBlessing(m);
    Press(c, "card_0");
  }
  static void Statue() {
    Console.WriteLine("— статуя богини (Dungeon.OfferBlessing → Modes.ApplyBlessing)");
    Station("статуя: пожертвовать монеты и взять первое благословение", "godstatue", null, "statue", null,
      (c) => { Interact(c); Ok(c.Hub.Open == "statue", "статуя: окно открыто"); Press(c, "statue:pray_0");
        Ok(c.Hub.Open == null && c.W.Events.Exists((e) => e.Type == "blessing" && e.Sub == T("Дар статуи")), "статуя: окно закрыто, событие «blessing» с подписью «Дар статуи»");
        PickBlessing(c, true); Ok(c.Win.Open == null && c.W.Bless.Count + c.W.BlessCount.Count > 0, "статуя: благословение применено к миру окном этапа 1"); },
      (c) => { var w = c.W; Ok(w.Dungeon.OfferBlessing(T("Дар статуи")), "ядро: OfferBlessing"); c.Pr.Coins -= c.St.Price; c.St.Used = true; c.Pr.Stats["statues"] = U.Or(c.Pr.Stats["statues"], 0) + 1;
        w.Emit("fx", new GameEvent { Kind = "sparkle", X = c.St.X, Y = c.St.Y - 40, Color = "#ffe07a" }); PickBlessing(c, false); });
    Station("статуя: без монет кнопка неактивна", "godstatue", null, "statue", (c) => c.Pr.Coins = 5,
      (c) => { Interact(c); Ok(!Press(c, "statue:pray_0", true) && c.Hub.Open == "statue", "статуя: «Пожертвовать» неактивна, окно не закрылось"); },
      (c) => { });
    Station("статуя: второй раз — «Статуя уже даровала благословение»", "godstatue", null, "statue", (c) => c.St.Used = true,
      (c) => { Interact(c); Frame(c); Ok(c.Hub.Open == null && c.Toasts.SequenceEqual(new[] { T("Статуя уже даровала благословение") }), "статуя: «" + string.Join("|", c.Toasts) + "»"); },
      (c) => { });
  }

  // ---------- события ----------
  // Сиды ГСЧ мира, дающие каждый исход: первое число EventAct (rng.Chance / rng.Next) попадает в нужный промежуток.
  static long SeedFor(Func<double, bool> want) { for (long s = 1; s < 100000; s++) if (want(new Rng(s).Next())) return s; return 1; }
  static void EventCase(string name, string ev, string btn, string act, double lo, double hi, Action<Ctx> extra = null, bool stays = false) {
    long rs = SeedFor((r) => r >= lo && r < hi);
    Station("событие " + ev + ": " + name, "ev_" + ev, ev, "event",
      (c) => { c.W.Rng = new Rng(rs); if (c.Pr.Stacks["potion_l"] <= 0) c.Pr.Stacks["potion_l"] = 1; if (extra != null) extra(c); },
      (c) => { Interact(c); Ok(c.Hub.Open == "event", "событие " + ev + ": окно открыто"); Press(c, "event:" + btn + "_0");
        if (stays) Ok(c.Hub.Open == "event", "событие " + ev + ": окно автомата осталось открытым"); },
      (c) => { var r = Stations.EventAct(c.W, c.St, act); if (!string.IsNullOrEmpty(r.Bless)) c.W.Dungeon.OfferBlessing(r.Bless); });
  }
  static void Events() {
    Console.WriteLine("— события (Stations.EventAct, seed ГСЧ мира на каждый исход)");
    EventCase("малое зелье → оружие путника", "traveler", "evSmall", "small", 0, 0.5);
    EventCase("малое зелье → благословение", "traveler", "evSmall", "small", 0.5, 1);
    EventCase("большое зелье → высшее оружие", "traveler", "evBig", "big", 0, 0.5);
    EventCase("большое зелье → благословение", "traveler", "evBig", "big", 0.5, 1);
    EventCase("«Тебя ждёт сила» (благословение)", "fortune", "evGo", "go", 0, 0.3);
    EventCase("«Золото вернётся вдвойне»", "fortune", "evGo", "go", 0.3, 0.55);
    EventCase("«Удача у твоих ног»", "fortune", "evGo", "go", 0.55, 0.75);
    EventCase("«Звёзды на твоей стороне»", "fortune", "evGo", "go", 0.75, 0.9);
    EventCase("«Дурной знак» (проклятие)", "fortune", "evGo", "go", 0.9, 1);
    EventCase("эликсир силы (−20% здоровья, благословение)", "alchemist", "evGo", "go", 0, 1);
    EventCase("купить большое зелье", "alchemist", "evBuy", "buy", 0, 1);
    EventCase("пусто", "slots", "evGo", "go", 0, 0.45, null, true);
    EventCase("монеты ×2", "slots", "evGo", "go", 0.45, 0.7, null, true);
    EventCase("сферы", "slots", "evGo", "go", 0.7, 0.85, null, true);
    EventCase("предмет забега", "slots", "evGo", "go", 0.85, 0.95, null, true);
    EventCase("джекпот", "slots", "evGo", "go", 0.95, 1, null, true);
    // игровой автомат: две попытки подряд, вторая дороже
    Station("событие slots: две попытки подряд (цена растёт)", "ev_slots", "slots", "event", (c) => c.W.Rng = new Rng(7),
      (c) => { Interact(c); Press(c, "event:evGo_0"); Press(c, "event:evGo_0"); },
      (c) => { Stations.EventAct(c.W, c.St, "go"); Stations.EventAct(c.W, c.St, "go"); });
    // алхимик при малом здоровье: эликсир недоступен
    Station("событие alchemist: мало здоровья — эликсир не нажимается", "ev_alchemist", "alchemist", "event", (c) => c.W.Player.Hp = Math.Floor(c.W.Player.MaxHp * 0.2),
      (c) => { Interact(c); Ok(!Press(c, "event:evGo_0", true) && c.Hub.Open == "event", "алхимик: эликсир неактивен, окно не закрылось"); },
      (c) => { });
    // гадалка уже сказала своё: кнопки нет
    Station("событие fortune: после гадания кнопки нет", "ev_fortune", "fortune", "event", (c) => c.St.Used = true,
      (c) => { Interact(c); Ok(!Has(c, "event:evGo_0") && Has(c, "event:leave_0"), "гадалка: только «Уйти»"); Press(c, "event:leave_0"); Ok(c.Hub.Open == null, "гадалка: «Уйти» закрывает окно"); },
      (c) => { });
  }

  // ---------- лагерь ----------
  static void Camp() {
    Console.WriteLine("— лагерь наёмников (World.AddMerc)");
    Station("лагерь: нанять первого героя", "ev_camp", null, "camp", null,
      (c) => { Interact(c); Ok(c.Hub.Open == "camp", "лагерь: окно открыто"); Press(c, "camp:h_" + c.St.Offers[0] + ":hire");
        Ok(c.Hub.Open == "camp" && c.W.Heroes.Exists((h) => h.Id == c.St.Offers[0] && h.Merc), "лагерь: герой в отряде, окно открыто"); Ok(!Has(c, "camp:h_" + c.St.Offers[0] + ":hire"), "лагерь: у нанятого — «в отряде» вместо цены"); },
      (c) => { Ok(c.W.AddMerc(c.St.Offers[0], c.St.Lvl), "ядро: AddMerc"); c.Pr.Coins -= c.St.Price; c.Pr.Stats["mercs"] = U.Or(c.Pr.Stats["mercs"], 0) + 1; });
    Station("лагерь: нанять обоих", "ev_camp", null, "camp", null,
      (c) => { Interact(c); Press(c, "camp:h_" + c.St.Offers[0] + ":hire"); if (c.St.Offers.Count > 1) Press(c, "camp:h_" + c.St.Offers[1] + ":hire"); },
      (c) => { foreach (var id in c.St.Offers) { c.W.AddMerc(id, c.St.Lvl); c.Pr.Coins -= c.St.Price; c.Pr.Stats["mercs"] = U.Or(c.Pr.Stats["mercs"], 0) + 1; } });
    Station("лагерь: отряд полон — найм недоступен", "ev_camp", null, "camp",
      (c) => { foreach (var id in D.HeroOrder) { if (c.W.Heroes.Count >= 5) break; if (!c.St.Offers.Contains(id)) c.W.AddMerc(id, 1); } },
      (c) => { Interact(c); Ok(!Press(c, "camp:h_" + c.St.Offers[0] + ":hire", true), "лагерь: при пяти героях найм неактивен"); },
      (c) => { });
  }

  // ---------- печать испытания ----------
  static void Trial() {
    Console.WriteLine("— печать испытания (Dungeon.StartTrial)");
    Station("печать: «Сломать печать» — бой начинается", "seal", null, "trial", null,
      (c) => { Interact(c); Ok(c.Hub.Open == "trial", "печать: окно вопроса открыто"); Press(c, "trial:ask_0"); Ok(c.Hub.Open == null && c.St.Used && c.W.Dungeon.Active != null, "печать: окно закрыто, комната испытания активна"); },
      (c) => { Ok(c.W.Dungeon.StartTrial(c.St), "ядро: StartTrial"); });
    Station("печать: «Отмена» — ничего не меняется", "seal", null, "trial", null,
      (c) => { Interact(c); Press(c, "trial:ask_1"); Ok(c.Hub.Open == null && !c.St.Used, "печать: закрыто без боя"); },
      (c) => { });
    Station("печать: уже сломана — сообщение", "seal", null, "trial", (c) => c.St.Used = true,
      (c) => { Interact(c); Frame(c); Ok(c.Hub.Open == null && c.Toasts.SequenceEqual(new[] { T("Печать уже сломана") }), "печать: «" + string.Join("|", c.Toasts) + "»"); },
      (c) => { });
  }

  // ---------- настройки ----------
  static JObject Settings(ProfileData p) { return (JObject)JObject.Parse(p.ToJson())["settings"]; }
  static void Settings() {
    Console.WriteLine("— настройки (Profile.Settings / Settings.Extra, сохранение)");
    var c = NewCtx(9);
    c.G.StartHub();
    c.Pr.Settings.DevMoney = true; PF.ApplyDev(c.Pr);
    var exp = ProfileData.FromJObject(JObject.Parse(c.Pr.ToJson()));   // ожидаемое: те же изменения вручную
    Func<string, bool> check = (name) => {
      bool same = JToken.DeepEquals(Settings(c.Pr), Settings(exp));
      var stored = c.Store.Get(PF.KEY);
      bool saved = stored != null && JToken.DeepEquals(JObject.Parse(stored)["settings"], Settings(c.Pr));
      Ok(same && saved, "настройки: " + name, (same ? "" : "settings: " + Settings(c.Pr).ToString(Newtonsoft.Json.Formatting.None) + " ≠ " + Settings(exp).ToString(Newtonsoft.Json.Formatting.None)) + (saved ? "записано в сохранение" : " НЕ записано в сохранение"));
      return same;
    };
    Ok(c.Hub.OpenPanel("settings", null) && c.Hub.Open == "settings", "настройки: OpenPanel(\"settings\") открывает окно");
    // звук: ползунки 0.25 и 0.75 (шаг 0.05)
    Press(c, "settings:~stab_sound");
    Frame(c); var vol = kit.Clickables.First((x) => x.Key == "settings:vol").Value;
    PressAt(c, vol.X + 10 + (vol.W - 20) * 0.25, vol.Cy);
    exp.Settings.Sound = 0.25; check("ползунок «Звуки» → 0.25");
    Ok(c.Vol.Count > 0 && c.Vol.Last() == 0.25, "настройки: SetVolume(0.25)", "вызовов " + c.Vol.Count);
    Frame(c); var mus = kit.Clickables.First((x) => x.Key == "settings:mus").Value;
    PressAt(c, mus.X + 10 + (mus.W - 20) * 0.75, mus.Cy);
    exp.Settings.Music = 0.75; check("ползунок «Музыка» → 0.75");
    Ok(c.Mus.Count > 0 && c.Mus.Last() == 0.75, "настройки: SetMusic(0.75)");
    // управление
    Press(c, "settings:~stab_ctrl");
    Press(c, "settings:aim_1"); SetEx(exp, "aimMode", "manual"); check("карточка «Ручной прицел» → aimMode manual");
    Ok(!Press(c, "settings:optAuto", true), "настройки: при ручном прицеле «Автоатака» неактивна"); check("при ручном прицеле автоатака не переключается");
    Press(c, "settings:aim_0"); SetEx(exp, "aimMode", "auto"); check("карточка «Автоприцел» → aimMode auto");
    Press(c, "settings:optAuto"); exp.Settings.AutoAttack = false; check("автоатака выключена");
    bool caps = Guide.Caps(c.Pr);
    Press(c, "settings:optCaps"); SetEx(exp, "caps", !caps); check("подписи под кнопками → caps " + !caps);
    Ok(Guide.Caps(c.Pr) == !caps, "настройки: Guide.Caps видит новое значение");
    // интерфейс
    Press(c, "settings:~stab_ui");
    Press(c, "settings:fs_3"); SetEx(exp, "textScale", 1.3); check("размер текста XL → textScale 1.3");   // L (1.15) — уже по умолчанию
    Press(c, "settings:bs_3"); SetEx(exp, "btnScale", 1.3); check("размер кнопок XL → btnScale 1.3");
    Press(c, "settings:optDmg"); exp.Settings.ShowDamage = false; check("числа урона выключены");
    // основное: графика и кадры
    Press(c, "settings:~stab_main");
    Press(c, "settings:gfx_2"); SetEx(exp, "gfx", "low"); check("графика «Экономия» → gfx low");
    Press(c, "settings:fps_0"); SetEx(exp, "fps", 30); SetEx(exp, "saver", true); check("30 кадров/с → fps 30, saver true");
    Press(c, "settings:fps_4"); SetEx(exp, "fps", 120); SetEx(exp, "saver", false); check("120 кадров/с → fps 120");
    Press(c, "settings:optLight"); SetEx(exp, "light", false); check("свет и свечение выключены");
    Press(c, "settings:gfx_3"); SetEx(exp, "gfx", "min"); SetEx(exp, "weather", false); SetEx(exp, "fps", 30); SetEx(exp, "saver", true); check("«Минимум»: без погоды, 30 кадров/с");
    // язык: выбор записан в хранилище, данные перезагружает связка
    Press(c, "settings:~stab_lang");
    Press(c, "settings:lang_1");
    Ok(c.Store.Get(I18n.StorageKey) == "en" && c.Langs.SequenceEqual(new[] { "en" }) && I18n.Lang == "ru", "язык: English записан (skyarc2d_lang = en), OnLanguage(en)");
    Press(c, "settings:lang_1"); Ok(c.Langs.Count == 1, "язык: повторный выбор того же языка ничего не делает");
    // в забеге или кооперативе смена языка ждёт: перезапуск сцены оборвал бы игру
    bool busy = true; c.Hub.LangBusy = () => busy;
    Press(c, "settings:lang_2");
    Ok(c.Langs.Count == 1 && c.Store.Get(I18n.StorageKey) == "kk" && c.Toasts.Last() == T("Язык сменится, когда вы вернётесь в хаб и выйдете из кооператива"), "язык в забеге/кооперативе: записан, сцена не перезапускается, сообщение");
    c.Hub.TickLang(); Ok(c.Langs.Count == 1, "язык: пока игра идёт, не применяется");
    busy = false; c.Hub.TickLang(); Ok(c.Langs.Count == 2 && c.Langs.Last() == "kk", "язык: применяется сам после выхода из забега и кооператива");
    c.Hub.LangBusy = null;
    // данные: тестовые деньги, уровни
    Press(c, "settings:~stab_data");
    Press(c, "settings:optMoney"); exp.Settings.DevMoney = false; check("бесконечные деньги выключены");
    Ok(c.Pr.Coins == 0 && c.Pr.Zcoin == 0 && c.Toasts.Last() == T("Бесконечные деньги выключены"), "setDevMoney(false): кошелёк 0, сообщение «" + c.Toasts.Last() + "»");
    Press(c, "settings:optMoney"); exp.Settings.DevMoney = true; check("бесконечные деньги включены");
    Ok(c.Pr.Coins == 9999999 && c.Pr.Zcoin == 9999999, "setDevMoney(true): кошелёк 9999999");
    Press(c, "settings:optUnlock"); exp.Settings.DevUnlock = true; check("все уровни открыты");
    Ok(!Has(c, "settings:optTm") && !Has(c, "settings:optCoopName"), "облако, статистика, имя в кооперативе — неактивны (позже)");
    // экспорт / импорт текстом
    Press(c, "settings:saveio_0");
    Ok(c.Copied == c.Pr.ToJson(), "экспорт: в CopyText — сохранение целиком (" + (c.Copied ?? "").Length + " символов)");
    string exported = c.Copied; double coins = c.Pr.Coins;
    c.Pr.Settings.DevMoney = false; c.Pr.Coins = 777;
    Press(c, "settings:saveio_1"); Ok(c.Win.Open == "ask", "импорт: спрашивает подтверждение");
    Press(c, "ask_yes");
    var want = PF.ApplyDev(PF.Migrate(DataLoader.ParseObj(exported)));
    Same("импорт: профиль = Migrate(экспорт)", ProfileSnap(c.Pr), ProfileSnap(want), "монеты " + Js.Str(c.Pr.Coins) + ", окно закрыто: " + (c.Hub.Open == null) + ", сцена " + c.G.Scene);
    // лицензии и «Назад»
    c.Hub.LicenseText = (k) => k == "OFL-PixelifySans" ? "Copyright 2021 [test]\n\nSIL OPEN FONT LICENSE" : null;
    c.Hub.OpenPanel("settings", null);
    Ok(Has(c, "settings:licBtn_0") && Has(c, "settings:saveio_0"), "настройки открываются на последней вкладке (Аккаунт), лицензии — внизу");
    Press(c, "settings:licBtn_0"); Ok(c.Hub.Open == "licenses" && Has(c, "licenses:lic_OFL-PixelifySans:txt") && !Has(c, "licenses:lic_MPL-2.0:txt"), "лицензии: строки только с текстом");
    Press(c, "licenses:lic_OFL-PixelifySans:txt"); Press(c, "licenses:backBtn_0");
    Ok(c.Hub.Open == "settings" && Has(c, "settings:licBtn_0"), "лицензии: «Назад» → настройки, вкладка «Данные»");
    Press(c, "settings:backBtn_0"); Ok(c.Hub.Open == null && c.Backs == 1, "«Назад» закрывает настройки и зовёт OnSettingsBack (окно паузы)");
    // сброс прогресса с подтверждением
    c.Hub.OpenPanel("settings", null);
    Press(c, "settings:resetBtn_0"); Ok(c.Win.Open == "ask", "сброс: спрашивает подтверждение");
    Press(c, "ask_no"); Ok(c.Hub.Open == "settings" && c.Pr.Cleared.Count > 0, "сброс: «Отмена» — окно вернулось, прогресс цел");
    Press(c, "settings:resetBtn_0"); Press(c, "ask_yes");
    Ok(c.Hub.Open == null && c.Pr.Cleared.Count == 0 && c.Pr.Items.Count == 2 && c.G.Scene != "dungeon", "сброс: «Сбросить прогресс» — новый профиль (Profile.Reset), хаб");
    Online(c);
  }
  // Вкладка «Данные» с подключённым сервером: сервер подменён, ответы — сразу.
  sealed class FakeNet : IHttp {
    public readonly List<string> Calls = new List<string>(); public JObject Last;
    public void PostJson(string url, string json, Action<int, string> done) {
      string p = url.Substring(url.IndexOf("/api/")); Calls.Add(p); Last = JObject.Parse(json);
      done(200, p == "/api/cloud/save" ? "{\"status\":\"saved\"}" : p == "/api/cloud/load" ? "{\"status\":\"same\"}" : p == "/api/cloud/delete" ? "{\"status\":\"deleted\"}" : p == "/api/link/code" ? "{\"uid\":\"123456789\",\"code\":\"4711\"}" : p == "/api/auth/google" ? "{\"id\":\"AAAAAAAAAA\",\"secret\":\"BBBBBBBBBBBBBB\",\"email\":\"a@b.c\"}" : "{\"status\":\"ok\",\"balance\":5}");
    }
  }
  sealed class FakeG : IGoogleSignIn { public int Outs; public void SignIn(string id, Action<string, string> done) { done("token", null); } public void SignOut() { Outs++; } }
  static bool Scroll(Ctx c, string key) {
    kit.MouseX = 640; kit.MouseY = 360; kit.Wheel = -100000; Frame(c);
    for (int i = 0; i < 40; i++) { if (Has(c, key)) return Press(c, key); kit.MouseX = 640; kit.MouseY = 360; kit.Wheel = 200; Frame(c); }
    return false;
  }
  static void Online(Ctx c) {
    var net = new FakeNet(); var g = new FakeG(); bool topup = D.Sys.Net.Topup; D.Sys.Net.Topup = true;
    c.Hub.Cloud = new Cloud(c.Store, net, "https://x", () => c.G.Profile) { Gap = 0 };
    c.Hub.SharedZc = new SharedWallet(c.Store, net, "https://x", () => c.G.Profile, () => c.Hub.Cloud.Creds());
    c.Hub.Auth = new Auth(c.Store, c.Hub.Cloud, c.Hub.SharedZc, g, "client") { OnSignOut = () => { c.G.Profile.Zcoin = 0; } };
    c.Hub.Tm = new Telemetry(c.Store, net, "https://x", true, true, "1", "unity");
    c.G.Profile.Settings.DevMoney = false; c.G.Save();
    c.Hub.OpenPanel("settings", null); Press(c, "settings:~stab_data");
    Ok(!Scroll(c, "settings:cloudCopy_0"), "данные: кода восстановления ещё нет");
    Scroll(c, "settings:cloud_0"); Ok(net.Calls.Contains("/api/cloud/save") && c.Toasts.Last() == T("Сохранено в облаке"), "данные: «Сохранить сейчас»");
    Scroll(c, "settings:cloudCopy_0"); Ok(c.Copied == c.Hub.Cloud.RecoveryCode && c.Copied.Length == 29, "данные: код восстановления скопирован");
    Scroll(c, "settings:cloud_1"); Ok(c.Toasts.Last() == T("В облаке нет сохранения новее этого"), "данные: «Загрузить из облака» — новее нет");
    Scroll(c, "settings:linkCode_0"); Ok(net.Calls.Contains("/api/link/code"), "данные: UID и код");
    Scroll(c, "settings:optTm"); Ok(c.Hub.Tm.On, "данные: статистика включается игроком");
    Scroll(c, "settings:gIn_0"); Ok(c.Hub.Auth.Google && c.Hub.Auth.Who == "a@b.c" && c.Toasts.Last() == T("Вы вошли через Google"), "данные: вход через Google");
    Scroll(c, "settings:gOut_0"); Ok(c.Win.Open == "ask", "данные: выход спрашивает"); Press(c, "ask_yes");
    Ok(!c.Hub.Auth.Google && g.Outs == 1, "данные: выход из аккаунта");
    c.Hub.OpenPanel("settings", null); Scroll(c, "settings:cloud_0");
    c.G.Profile.Coins = 555;
    Scroll(c, "settings:accDel_0"); Ok(c.Win.Open == "ask", "данные: удаление спрашивает"); Press(c, "ask_no"); Ok(c.G.Profile.Coins == 555, "данные: отмена удаления — всё цело");
    Scroll(c, "settings:accDel_0"); Press(c, "ask_yes");
    Ok(net.Calls.Contains("/api/cloud/delete") && c.G.Profile.Coins != 555 && c.Hub.Open == null && c.Toasts.Last() == T("Аккаунт удалён"), "данные: аккаунт удалён, прогресс начат заново");
    D.Sys.Net.Topup = topup;
  }
  static void SetEx(ProfileData p, string k, JToken v) { if (p.Settings.Extra == null) p.Settings.Extra = new JObject(); p.Settings.Extra[k] = v; }
}

}
