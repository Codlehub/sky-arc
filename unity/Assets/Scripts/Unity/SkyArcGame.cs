// Игра в Unity: один компонент на сцене. Связывает ядро (SkyArc.Core.Game), рендер (SkyArc.Render.Renderer),
// HUD и окна (SkyArc.Ui), звук, ввод и сохранение. Порт src/main.js и игровой части src/ui/ui.js (onScene, onEvents, frame).
using System;
using System.Collections.Generic;
using UnityEngine;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using SkyArc.Ui;
using Canvas = SkyArc.Gfx.Canvas;
using Renderer = SkyArc.Render.Renderer;
using static SkyArc.Core.I18n;

namespace SkyArc.UnityRt {

public sealed class SkyArcGame : SkyArcView, IGameUI {
  GameData D;
  Game game;
  Renderer renderer;
  UnityAudio audio;
  UnityStorage storage;
  readonly Kit kit = new Kit();
  Hud hud;
  Windows win;
  HubUi hubUi;
  World world;
  bool title = true, mouseAttack;
  static bool resumeLang;   // сцена перезапущена сменой языка из игры: сразу в хаб к настройкам, а не на заставку
  AutoTest auto;
  StoreShots shots;
  internal Game GameRef { get { return game; } }
  internal Windows Win { get { return win; } }
  internal HubUi Hub { get { return hubUi; } }
  internal Hud HudRef { get { return hud; } }
  internal CoopNet NetForTest { get { return net; } }
  internal bool OnTitle { get { return title; } }
  internal void PressPlay() { if (!title) return; title = false; audio.Play("start"); game.StartHub(); }
  internal void OpenCrystalForTest() { OpenCrystal(); }
  internal void OpenPauseForTest() { OpenPause(); }
  internal GameInput BotInput;
  internal string AudioDiag() { return audio.Diag(); }
  Bench bench;   // замер скорости: -skyarcBench <папка>
  double clock;
  string sceneMusic;
  Enemy boss;
  public Enemy Boss { get { return boss; } set { boss = value; } }
  Canvas miniBase, mini, miniFog;
  int miniFogVer; Dungeon miniFogDg;
  double miniT;
  int floorTab = 1; bool floorSet;   // floorSet — этаж выбран игроком (иначе — последний открытый)
  readonly List<string> weeklySel = new List<string>();   // выбранные условия испытания недели
  readonly Dictionary<string, int> chosenTier = new Dictionary<string, int>();
  bool hardened;
  string crystalMode = "story";
  SharedWallet wallet;
  Cloud cloud; Auth auth; Telemetry tm;
  PlayPaymentProvider play;
  CoopNet net;                 // кооператив и рекорды: server/coop_server.js
  UnityNetHttp netHttp;
  readonly List<Action> later = new List<Action>();
  readonly List<double> laterT = new List<double>();

  protected override void Awake() {
    base.Awake();
    auto = AutoTest.FromArgs(this);
    shots = StoreShots.FromArgs(this);
    bench = Bench.FromArgs(this);
    if (bench != null || auto != null) Application.runInBackground = true;   // замер и автопроверка идут и без фокуса окна
    if (shots != null) Application.runInBackground = true;
    storage = new UnityStorage();
    // язык: выбранный в настройках, иначе русский (английский и казахский — в настройках, вкладка «Язык»)
    I18n.Lang = StoreShots.Lang ?? I18n.Detect(storage, "ru");
    D = DataLoader.Load(new UnityDataSource());
    audio = new UnityAudio(gameObject);
    hud = new Hud(kit) { Quiet = shots != null };
    win = new Windows(kit) { Sound = (n) => audio.Play(n), OnClose = OnWindowClosed };
    kit.Sound = (n) => audio.Play(n);
    Assets.Init(D, new UnityDataSource());
    UiIcons.Init(D);
    StartCoroutine(UnityHost.Warm(Assets.PreloadList()));   // картинки — в фоне, пока игрок на заставке
    Assets.OnRelease = UnityHost.Release;
    game = new Game(D, storage, this) { OnSaveFailed = () => { saveNote = true; hud.Toast(T("Не удалось сохранить")); } };
    loadNote = ProfileService.LoadNote;
    hubUi = new HubUi(kit) { Game = game, D = D, Win = win, Toast = (t) => hud.Toast(t), Sound = (n) => audio.Play(n),
      SetVolume = (v) => audio.SetVolume((float)v), SetMusic = (v) => audio.SetMusicVolume((float)v), OnClosed = OnWindowClosed };
    hubUi.LangBusy = () => (game.World != null && game.World.Kind == "dungeon") || (game.Coop != null && game.Coop.Role != null);
    // «Кнопки и джойстик»: правка раскладки поверх игры (settings.layout, общий формат с веб-версией)
    hubUi.OnLayoutEdit = () => {
      var ex = game.Profile.Settings.Extra ?? (game.Profile.Settings.Extra = new Newtonsoft.Json.Linq.JObject());
      var lay = ex["layout"] as Newtonsoft.Json.Linq.JObject; if (lay == null) { lay = new Newtonsoft.Json.Linq.JObject(); ex["layout"] = lay; }
      hud.BeginEdit(lay);
    };
    // Смена языка перезапускает сцену: сначала сохранить. На заставке терять нечего.
    hubUi.OnLanguage = (l) => {
      Action go = () => { I18n.Lang = l; resumeLang = !title; UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex); };
      if (game.Save() || title) { go(); return; }
      hubUi.Close(); ShowSaveFail(null, go, go, T("Продолжить без сохранения"));
    };
    hubUi.OnSettingsBack = () => { if (world != null && world.Kind == "dungeon") OpenPause(); };
    hubUi.CopyText = (t) => GUIUtility.systemCopyBuffer = t;
    hubUi.PasteText = () => GUIUtility.systemCopyBuffer;
    hubUi.LicenseText = (key) => { var ta = Resources.Load<TextAsset>("SkyArc/licenses/" + key); return ta != null ? ta.text : null; };
    hubUi.GuideBannerBusy = () => hud.BannerActive;
    StartOnline();
    StartCoop();
    wallet.OnBalance = (diff, status) => { game.Save(); hud.Toast(status == "short" ? T("Часть zCoin уже потрачена в другом приложении — баланс обновлён") : T("zCoin обновлены с общего счёта: ") + (diff > 0 ? "+" : "") + diff); };
    hubUi.SharedZc = wallet;
    // при запуске: в облаке новее (играли на другом устройстве) — на заставке применяем сразу, позже только сообщаем
    cloud.Pull((r) => {
      if (r == null) { wallet.Sync(true); return; }
      if (title) cloud.Apply(r); else hud.Toast(T("В облаке есть более новое сохранение. Загрузить его можно в настройках."));
    });
    var st = game.Profile.Settings;
    audio.SetVolume((float)st.Sound); audio.SetMusicVolume((float)st.Music);
    RenderEnv.Vw = Vw; RenderEnv.Vh = Vh; RenderEnv.Dpr = Dpr;
    renderer = new Renderer(Screen);
    hubUi.SetPop = (npc, v) => Renderer.SetPop(npc, v);
    Resized += () => { RenderEnv.Vw = Vw; RenderEnv.Vh = Vh; RenderEnv.Dpr = Dpr; if (renderer != null) renderer.Resize(); };
  }

  // ---------- сеть: облако, общий zCoin, вход, аналитика, покупки (main.js) ----------
  // Адрес сервера — systems.json → net.api; пусто — всё это выключено, игра работает на устройстве.
  void StartOnline() {
    var http = new UnityHttp(this); string api = D.Sys.Net.Api; bool android = Application.platform == RuntimePlatform.Android;
    Func<bool> online = () => Application.internetReachability != NetworkReachability.NotReachable;
    cloud = new Cloud(storage, http, api, () => game.Profile) { Online = online };
    wallet = new SharedWallet(storage, http, api, () => game.Profile, () => cloud.Creds());
    // присланное сохранение — в хранилище и перезапуск сцены; SaveBlocked — чтобы прежнее его не затёрло
    cloud.ApplySave = (json) => {
      if (!ProfileService.Put(storage, json)) { saveNote = true; hud.Toast(T("Не удалось сохранить")); return; }   // не записалось — остаёмся на прежнем
      game.SaveBlocked = true; wallet.Adopt(); UnityEngine.SceneManagement.SceneManager.LoadScene(UnityEngine.SceneManagement.SceneManager.GetActiveScene().buildIndex); };
    tm = new Telemetry(storage, http, api, D.Sys.Telemetry.Enabled, D.Sys.Telemetry.OptIn, Application.version, android ? "android" : "unity") { Online = online };
    var os = System.Text.RegularExpressions.Regex.Match(SystemInfo.operatingSystem ?? "", @"Android OS (\d+)|Windows|Mac OS");
    tm.Env = os.Groups[1].Success ? "Android " + os.Groups[1].Value : os.Value;
    Application.logMessageReceived += OnLog;
    var bridge = UnityAndroid.Create();
    auth = new Auth(storage, cloud, wallet, bridge.Google, D.Sys.Net.GoogleClientId) { OnSignOut = () => { game.Profile.Zcoin = 0; wallet.Adopt(); game.Save(); } };
    hubUi.Cloud = cloud; hubUi.Auth = auth; hubUi.Tm = tm;
    game.AfterSave = () => { cloud.Push(false, null); wallet.Sync(false); };
    if (bridge.Billing != null) {
      var verify = D.Sys.Net.VerifyPurchases ? PlayPaymentProvider.ServerVerifier(cloud, api) : null;
      play = new PlayPaymentProvider(bridge.Billing, D.Sys.ZcoinPacks, verify);
      // Google Play отвечает не сразу: незавершённые покупки выдаём, как только список пришёл
      play.OnUpdate = () => { double zc = game.RestorePurchases(); if (zc > 0) hud.Toast(T("Зачислено: +") + Js.Str(zc) + " zC"); };
      bridge.OnPurchasesChanged = () => play.Sync();
      Payments.Use(play);
      play.Init();
    }
  }
  // Кооператив и таблицы рекордов: адрес — systems.json → net.url или свой (окно «Кооператив» → «Сервер»).
  void StartCoop() {
    netHttp = new UnityNetHttp();
    net = new CoopNet(D, () => game.Profile, () => new UnityWebSocket(), netHttp, netHttp);
    CoopNet.Active = net;
    hubUi.Net = net;
    hubUi.TypedChars = UnityTextInput.TypedChars;
    hubUi.TouchKeyboard = UnityTextInput.Open;
    hubUi.OnModes = () => OpenCrystal();
  }
  void TickCoop(double dt) {
    netHttp.Pump(); net.Tick(dt);
    if (game.Coop != null && game.Coop.Role != null) Application.runInBackground = true;   // окно без фокуса: мир хозяина ждут другие игроки
  }
  void OnLog(string msg, string stack, LogType type) { if (type == LogType.Exception && tm != null) tm.Error(msg, stack, "unity"); }
  protected override void OnDestroy() { Application.logMessageReceived -= OnLog; if (net != null) net.Dispose(); base.OnDestroy(); }
  // события аналитики: начало и конец забега, уровни
  bool tmRun;
  void TmScene(string kind, World w) {
    if (kind != "dungeon") { tmRun = false; return; }
    if (w.CoopGuest) return;
    var p = new Newtonsoft.Json.Linq.JObject { ["mode"] = w.Mode, ["level"] = w.Mode == "story" ? w.Level.Id : w.Mode, ["tier"] = w.Tier, ["hero"] = game.Profile.ActiveHero, ["coop"] = w.CoopHost != null };
    if (!tmRun) tm.Event("run_start", (Newtonsoft.Json.Linq.JObject)p.DeepClone());
    tmRun = true;
    tm.Event("level_start", p);
  }

  // ---------- сохранение не записалось или повреждено (ui.js: saveFailed, panelSaveFail, panelLoadNote) ----------
  bool saveNote; string loadNote = "";
  // back — куда вернуться; leave — продолжить начатое без сохранения, leaveText — подпись; done — повторная попытка удалась (null — back).
  void ShowSaveFail(Action back = null, Action done = null, Action leave = null, string leaveText = null) {
    saveNote = false; Pause(true);
    var labels = new List<string> { T("Повторить") }; var kinds = new List<string> { "go" };
    if (leave != null) { labels.Add(leaveText); kinds.Add("danger"); }
    labels.Add(T("Вернуться в игру")); kinds.Add("tan");
    win.ShowNote(new NoteModel { Title = T("Не удалось сохранить"), Labels = labels.ToArray(), Kinds = kinds.ToArray(),
      Text = T("Прогресс не записан на это устройство. Освободите место и нажмите «Повторить». Если закрыть игру сейчас, пропадёт всё после последнего сохранения."),
      OnPick = (i) => {
        if (i == 0) {
          if (!game.Save()) { audio.Play("hurt"); hud.Toast(T("Не удалось сохранить")); ShowSaveFail(back, done, leave, leaveText); return; }
          audio.Play("coin"); hud.Toast(T("Игра сохранена"));
          double zc = game.RestorePurchases();   // покупки, ждавшие сохранения
          if (zc > 0) hud.Toast(T("Зачислено: +") + Js.Str(zc) + " zC");
          var f = done ?? back; if (f != null) f();
        } else if (i == 1 && leave != null) leave();
        else if (back != null) back();
      } });
  }
  static string LoadNoteTitle(string n) { return n == "restored" ? T("Сохранение восстановлено") : T("Сохранение повреждено"); }
  static string LoadNoteText(string n) {
    return n == "restored" ? T("Последнее сохранение оказалось повреждено, поэтому загружена предыдущая копия. Могли пропасть последние минуты игры.")
      : T("Обе копии сохранения не читаются, поэтому игра начата заново. Повреждённая запись не удалена и осталась на устройстве.");
  }
  // Каждый кадр игры: окна о сохранении ждут, пока закроется другое окно.
  void SaveNotes() {
    if (hubUi.SaveAsk) { hubUi.SaveAsk = false; hubUi.Close(); ShowSaveFail(() => { if (hubUi.OpenPanel("zshop", null)) Pause(true); }); return; }
    if (win.Open != null || hubUi.Open != null || hud.Editing) return;
    if (loadNote != "") {
      string n = loadNote; loadNote = ""; Pause(true);
      win.ShowNote(new NoteModel { Title = LoadNoteTitle(n), Text = LoadNoteText(n), Labels = new[] { T("Понятно") }, Kinds = new[] { "go" }, OnPick = (i) => { } });
    } else if (saveNote) ShowSaveFail();
  }

  // ---------- кадр ----------
  protected override void Update() {
    base.Update();
    float dtf = Mathf.Min(0.05f, Time.unscaledDeltaTime);
    double dt = dtf;
    audio.Update(dtf);
    if (wallet != null) { wallet.Tick(dt); cloud.Tick(dt); tm.Tick(dt); if (play != null) play.Tick(dt); }
    if (net != null) TickCoop(dt);
    hubUi.TickLang();
    for (int i = later.Count - 1; i >= 0; i--) { laterT[i] -= dt; if (laterT[i] <= 0) { var f = later[i]; later.RemoveAt(i); laterT.RemoveAt(i); f(); } }

    Application.targetFrameRate = HubUi.FpsOf(game.Profile);   // частота из настроек: 30–120 (выше, чем умеет экран, не будет)
    UnityInput.Poll(PointScale);
    kit.Ptrs.Clear();
    kit.Wheel = UnityInput.Wheel; kit.MouseX = UnityInput.MouseSeen ? UnityInput.MouseX : -1; kit.MouseY = UnityInput.MouseSeen ? UnityInput.MouseY : -1;
    foreach (var p in UnityInput.Pointers) kit.Ptrs.Add(new Ptr { Id = p.Id, X = p.X, Y = p.Y, Pressed = p.Pressed, Held = p.Held, Released = p.Released });
    hud.Touch = UnityInput.HasTouch;
    RenderEnv.MousePos = UnityInput.MouseSeen ? new MousePoint { X = UnityInput.MouseX, Y = UnityInput.MouseY } : null;
    clock += dt;

    var g = Screen.GetContext();
    // «Назад» на заставке (Android) — выйти из игры, как в веб-версии в приложении
    if (title && UnityInput.Pressed(GameKey.Escape) && Application.platform == RuntimePlatform.Android) { Application.Quit(); return; }
    if (shots != null) shots.Tick(dt);
    if (title && resumeLang) { resumeLang = false; title = false; game.StartHub(); hubUi.SettingsTab("lang"); if (hubUi.OpenPanel("settings", null)) Pause(true); }
    if (title) { if (auto != null) auto.Tick(dt); if (bench != null) bench.Tick(dt); TitleFrame(g, dt); EndFrame(); if (auto != null) auto.AfterFrame(); if (shots != null) shots.AfterFrame(); return; }

    // клавиши интерфейса
    if (UnityInput.Pressed(GameKey.Escape)) { if (!win.Back() && !hubUi.Back()) OpenPause(); }
    if (world != null && win.Open == null && hubUi.Open == null) {
      bool hubScene = world.Kind == "hub";
      if (UnityInput.Pressed(GameKey.KeyK)) OpenMenu("elements");
      if (hubScene && UnityInput.Pressed(GameKey.KeyH)) OpenMenu("hero");
      if (hubScene && UnityInput.Pressed(GameKey.KeyP)) OpenMenu("pets");
      if (hubScene && UnityInput.Pressed(GameKey.KeyL)) OpenMenu("quests");
    }
    if (!hubUi.Typing && UnityInput.Pressed(GameKey.KeyM)) hud.BigMap = !hud.BigMap;
    if (!hubUi.Typing && UnityInput.Pressed(GameKey.KeyT)) { var s = game.Profile.Settings; s.AutoAttack = !s.AutoAttack; hud.Toast(T("Автоатака: ") + (s.AutoAttack ? T("вкл") : T("выкл"))); game.Save(); }

    // мир: окна ставят на паузу, ввод с HUD и клавиатуры
    world = game.World;
    SaveNotes();
    var hs = BuildHud();
    // HUD и окна: сначала решаем, кому достались нажатия (окно сверху важнее), потом рисуем мир и поверх — интерфейс
    var inp = new GameInput();
    if (auto != null) auto.Tick(dt);
    if (bench != null) { bench.Tick(dt); bench.Begin(); }
    if (!Bench.SkipWorld) renderer.Render(dt);   // мир (пол, существа, эффекты) — в экранный холст (замер может его выключить)
    if (bench != null) bench.Mark(1);
    hud.BtnScale = Extra("btnScale", 1);
    if (!hud.Editing) hud.Layout = game.Profile.Settings.Extra != null ? game.Profile.Settings.Extra["layout"] as Newtonsoft.Json.Linq.JObject : null;
    ApplyGfx(ExtraStr("gfx") ?? "auto");
    // эффекты из настроек: свет, погода, тряска; на «Экономии», «Минимуме» и 30 кадрах/с — меньше частиц ударов
    { var pr0 = game.Profile; string gq = ExtraStr("gfx") ?? "auto";
      Tiles.LightOn = HubUi.OnByDefault(pr0, "light"); renderer.WeatherOn = HubUi.OnByDefault(pr0, "weather"); renderer.ShakeOn = HubUi.OnByDefault(pr0, "shake");
      renderer.FxLow = gq == "min" || gq == "low" || HubUi.FpsOf(pr0) <= 30; }
    kit.Begin(g, Vw, Vh, Dpr, Extra("textScale", 1.15));   // по умолчанию — «L»: крупнее для планшетов
    HudInput hi;
    if (hud.Editing) {
      // правка раскладки кнопок поверх игры: мир на паузе, нажатия — только редактору
      if (world != null) world.Paused = true;
      if (hud.EditFrame()) { game.Save(); if (hubUi.OpenPanel("settings", null)) Pause(true); else Pause(false); }
      kit.End(); EndFrame(); if (auto != null) auto.AfterFrame(); if (shots != null) shots.AfterFrame();
      return;
    }
    if (win.Open != null || hubUi.Open != null) {
      var keep = new List<Ptr>(kit.Ptrs); kit.Ptrs.Clear();
      hi = Bench.SkipHud ? new HudInput() : hud.Frame(hs, dt);                  // HUD виден, но нажатия забирает окно
      kit.Ptrs.AddRange(keep);
      // ошибка внутри окна закрывает его: иначе она повторялась бы каждый кадр и игра зависала
      if (hubUi.Open != null) try { hubUi.Frame(); } catch (Exception e) { Debug.LogException(e); hubUi.Close(); }
      if (win.Open != null) win.Frame();
    } else {
      hi = Bench.SkipHud ? new HudInput() : hud.Frame(hs, dt);
      FillInput(inp, hi);
      TourBox();
    }
    if (hi.Pause && win.Open == null && hubUi.Open == null) OpenPause();
    if (hi.Menu != null && win.Open == null && hubUi.Open == null) OpenMenu(hi.Menu);
    kit.End();
    if (bench != null) bench.Mark(2);
    if (BotInput != null && win.Open == null) inp = BotInput;
    // как в веб-версии: игра обновляется каждый кадр, а открытое окно ставит мир на паузу (world.Paused)
    // ошибка в кадре не останавливает игру (main.js: loop)
    if (world != null) try { game.Update(dt, win.Open == null && hubUi.Open == null ? inp : new GameInput()); } catch (Exception e) { Debug.LogException(e); }
    if (bench != null) bench.Mark(3);
    EndFrame();
    if (bench != null) bench.Mark(4);
    if (auto != null) auto.AfterFrame();
    if (shots != null) shots.AfterFrame();
  }

  // Оружие на полу: атака (и разница с оружием в руках), стихия, улучшение, особенность и добавки — второй строкой подсказки.
  void FloorWeaponStats(HudState s, Loot l) {
    var pr = game.Profile; var wd = D.Weapons[l.Id];
    var inst = (l.Uid != null ? ProfileService.ItemByUid(pr, l.Uid) : null) ?? new ItemInst { Id = l.Id, Arch = l.Roll != null ? l.Roll.Arch : null, Extras = l.Roll != null ? l.Roll.Extras : new List<ExtraRoll>() };
    var st = ProfileService.WeaponStatsOf(pr, inst); var cur = ProfileService.WeaponStatsOf(pr); var A = ProfileService.ArchOf(inst);
    s.PromptDelta = st.Atk == cur.Atk ? null : (st.Atk > cur.Atk ? "+" : "-") + Js.Str(Math.Abs(st.Atk - cur.Atk));
    string tail = " · " + D.Elements[wd.El].Name + (inst.Plus > 0 ? " · +" + Js.Str(inst.Plus) : "") + " · " + A.Name;
    if (inst.Extras != null) foreach (var e in inst.Extras) { var ed = D.Sys.Extras.Find((x) => x.K == e.K); if (ed != null) tail += " · +" + Js.Str(e.V) + ed.Unit; }
    s.PromptSub = "ATK " + Js.Str(st.Atk); s.PromptTail = tail;
  }
  void FillInput(GameInput inp, HudInput hi) {
    double mx = hi.MoveX, my = hi.MoveY;
    if (!hi.JoyActive) {
      if (UnityInput.Held(GameKey.KeyA) || UnityInput.Held(GameKey.ArrowLeft)) mx -= 1;
      if (UnityInput.Held(GameKey.KeyD) || UnityInput.Held(GameKey.ArrowRight)) mx += 1;
      if (UnityInput.Held(GameKey.KeyW) || UnityInput.Held(GameKey.ArrowUp)) my -= 1;
      if (UnityInput.Held(GameKey.KeyS) || UnityInput.Held(GameKey.ArrowDown)) my += 1;
    }
    inp.MoveX = mx; inp.MoveY = my;
    // мышь: нажатие по миру (не по кнопкам HUD) — атака, пока кнопка держится
    foreach (var p in kit.Ptrs) {
      if (p.Id != -1) continue;
      if (p.Pressed && !kit.Captured(-1)) mouseAttack = true;
      if (p.Released) mouseAttack = false;
    }
    if (kit.Ptrs.TrueForAll((p) => p.Id != -1)) mouseAttack = false;
    inp.Attack = mouseAttack || UnityInput.Held(GameKey.KeyJ) || hi.AttackHeld;
    inp.AttackPress = hi.AttackPress || UnityInput.Pressed(GameKey.KeyJ) || (mouseAttack && kit.Ptrs.Exists((p) => p.Id == -1 && p.Pressed));
    inp.Dodge = hi.Dodge || UnityInput.Pressed(GameKey.Space) || UnityInput.Pressed(GameKey.ShiftLeft) || UnityInput.Pressed(GameKey.ShiftRight);
    inp.Skill = hi.Skill || UnityInput.Pressed(GameKey.KeyQ);
    inp.Ult = hi.Ult || UnityInput.Pressed(GameKey.KeyR);
    inp.Potion = hi.Potion || UnityInput.Pressed(GameKey.KeyF) || UnityInput.Pressed(GameKey.Digit1);
    inp.Swap = hi.Swap || UnityInput.Pressed(GameKey.KeyX) || UnityInput.Pressed(GameKey.Digit2);
    inp.Interact = UnityInput.Pressed(GameKey.KeyE) || UnityInput.Pressed(GameKey.Enter);
    inp.InteractHeld = UnityInput.Held(GameKey.KeyE) || UnityInput.Held(GameKey.Enter);
    if (hi.AimDir != null) inp.AimDir = hi.AimDir;
    if (RenderEnv.MousePos != null && !UnityInput.HasTouch) { var w = renderer.ToWorld(RenderEnv.MousePos.X, RenderEnv.MousePos.Y); inp.AimX = w[0]; inp.AimY = w[1]; }
    if (hi.ClickX.HasValue) { var w = renderer.ToWorld(hi.ClickX.Value, hi.ClickY.Value); inp.ClickX = w[0]; inp.ClickY = w[1]; }
  }

  void After(double t, Action f) { later.Add(f); laterT.Add(t); }

  // ---------- заставка ----------
  string titleNote;
  static double TitleRnd(double s) { s = Math.Sin(s * 127.1) * 43758.5453; return s - Math.Floor(s); }
  // Обложка игры: закат у каменной Арки, кот-самурай, лепестки; меню — справа (в портрете — снизу).
  // Сцена главной страницы (как titleAnim веб-версии): небо Арки в багрово-бирюзовом дыму, кот-самурай в центре,
  // два героя по бокам силуэтами с подсветкой, искры и сетка кодов за «ИГРАТЬ». Тонированные герои и сетка — в своих холстах.
  Canvas[] titleSide; Canvas titleCodes; double titleCodeT = -1;
  readonly string[] titleGrid = new string[14 * 7]; readonly bool[] titleHot = new bool[14 * 7];
  readonly System.Random titleRnd = new System.Random(7);   // своё: ход игры не зависит от заставки
  const string TITLE_SYM = "0123456789ABCDEFGHJKLMNPQRSTUVWXYZ";
  string TitleCell() { return TITLE_SYM[titleRnd.Next(TITLE_SYM.Length)].ToString() + TITLE_SYM[titleRnd.Next(16)]; }
  // герой силуэтом: тёмная заливка по форме кадра и цветной отсвет — один раз
  Canvas TitleTint(string sprite, string c0) {
    var im = PortraitOf(sprite);
    if (im == null || im.Width <= 0) return null;
    var c = GfxHost.CreateCanvas(im.Width + 8, im.Height + 8); var q = c.GetContext();
    q.DrawImage(im, 4, 4); q.GlobalCompositeOperation = "source-atop";
    var gr = q.CreateLinearGradient(0, 0, im.Width, im.Height); gr.AddColorStop(0, c0); gr.AddColorStop(1, "rgba(12,6,16,0.85)");
    q.FillStyle = gr; q.FillRect(0, 0, c.Width, c.Height); q.GlobalCompositeOperation = "source-over";
    return c;
  }
  void TitleSmoke(Ctx g, double x, double y, double r, string c, double a) {
    var gr = g.CreateRadialGradient(x, y, 0, x, y, r); gr.AddColorStop(0, "rgba(" + c + "," + Js.Str(a) + ")"); gr.AddColorStop(1, "rgba(" + c + ",0)");
    g.FillStyle = gr; g.FillRect(x - r, y - r, r * 2, r * 2);
  }
  void TitleScene(Ctx g, double t) {
    double W = Vw, H = Vh; bool tall = H > W;
    g.SetTransform(Dpr, 0, 0, Dpr, 0, 0);
    g.ImageSmoothingEnabled = true;
    g.FillStyle = "#12070f"; g.FillRect(0, 0, W, H);
    var bg = GfxHost.LoadImage("assets/splash/title_bg.webp"); var cat = GfxHost.LoadImage("assets/splash/title_cat.webp");
    if (bg != null && bg.Width > 0) {
      double k = Math.Max(W / bg.Width, H / bg.Height) * 1.06, w = bg.Width * k, h = bg.Height * k;
      g.GlobalAlpha = 0.5; g.DrawImage(bg, (W - w) / 2 + Math.Sin(t * 0.2) * (w - W) * 0.35, (H - h) / 2, w, h); g.GlobalAlpha = 1;
    }
    TitleSmoke(g, W * 0.5, -H * 0.1, W * 0.6, "30,140,150", 0.55);
    TitleSmoke(g, W * (0.18 + Math.Sin(t * 0.13) * 0.03), H * 0.55, W * 0.42, "220,30,60", 0.55);
    TitleSmoke(g, W * (0.82 + Math.Sin(t * 0.11 + 1) * 0.03), H * 0.5, W * 0.42, "200,30,70", 0.5);
    TitleSmoke(g, W * 0.5, H * 1.05, W * 0.55, "240,40,50", 0.45);
    // герои по бокам — два других героя (не тот, кем играют)
    if (titleSide == null) {
      var ids = new List<string>();
      foreach (var id in D.HeroOrder) { var hd = D.Heroes[id]; if (hd != null && hd.Art && id != game.Profile.ActiveHero && PortraitOf(hd.Sprite) != null) ids.Add(id); if (ids.Count == 2) break; }
      titleSide = new Canvas[ids.Count];
      for (int i = 0; i < ids.Count; i++) titleSide[i] = TitleTint(D.Heroes[ids[i]].Sprite, i == 0 ? "rgba(255,60,70,0.55)" : "rgba(40,220,230,0.55)");
    }
    if (!tall) for (int i = 0; i < titleSide.Length; i++) {
      var c = titleSide[i]; if (c == null) continue;
      double h = H * 0.62, w = h * c.Width / c.Height, x = i == 0 ? W * 0.2 : W * 0.8, y = H * 0.94 - h + Math.Sin(t * 0.9 + i * 2) * 3;
      g.GlobalAlpha = 0.85; g.Save();
      if (i == 1) { g.Translate(x * 2, 0); g.Scale(-1, 1); }   // правый смотрит к центру
      g.DrawImage(c, x - w / 2, y, w, h); g.Restore(); g.GlobalAlpha = 1;
    }
    if (cat != null && cat.Width > 0) {
      double ch = tall ? Math.Min(H * 0.5, W * 1.25) : Math.Min(H * 0.68, W * 0.5), cw = ch * cat.Width / cat.Height;
      double cx = W * 0.5, bs = tall ? H * 0.74 : H, br = Math.Sin(t * 1.9);
      g.Save(); g.Translate(cx, bs); g.Scale(1 - 0.004 * br, 1 + 0.008 * br);
      g.DrawImage(cat, -cw / 2, -ch, cw, ch);
      double q = (t % 4.5) / 0.55;   // блик по клинку (от гарды к острию)
      if (q < 1) {
        double x0 = -cw * 0.21, y0 = -ch * 0.688, x1 = cw * 0.49, y1 = -ch * 0.62, bx = x0 + (x1 - x0) * q, by = y0 + (y1 - y0) * q, r = ch * 0.05 * Math.Sin(q * Math.PI);
        g.GlobalCompositeOperation = "lighter"; g.FillStyle = "rgba(255,255,255,0.95)";
        g.BeginPath();
        for (int i = 0; i < 8; i++) { double an = i * Math.PI / 4, rr = i % 2 != 0 ? r * 0.18 : r; double px = bx + Math.Cos(an) * rr * 1.4, py = by + Math.Sin(an) * rr; if (i == 0) g.MoveTo(px, py); else g.LineTo(px, py); }
        g.ClosePath(); g.Fill();
        g.GlobalCompositeOperation = "source-over";
      }
      g.Restore();
    }
    var fog = g.CreateLinearGradient(0, H * 0.62, 0, H); fog.AddColorStop(0, "rgba(120,10,30,0)"); fog.AddColorStop(1, "rgba(70,6,22,0.85)");
    g.FillStyle = fog; g.FillRect(0, H * 0.62, W, H * 0.38);
    // искры
    g.GlobalCompositeOperation = "lighter";
    for (int i = 0; i < 30; i++) {
      double px = TitleRnd(i * 3.1), py = TitleRnd(i * 7.7), s = 0.6 + TitleRnd(i * 5.3), v = 0.03 + TitleRnd(i * 2.9) * 0.05, ph = TitleRnd(i) * 6.28;
      double y = H - ((py + t * v) % 1.1) * H * 1.05, x = px * W + Math.Sin(t * 1.1 + ph) * 18, r = s * Math.Max(1.2, H * 0.0025);
      g.FillStyle = "rgba(255," + (120 + (int)(ph * 40)) + ",60," + Js.Fixed(0.5 + 0.4 * Math.Sin(t * 3 + ph), 2) + ")";
      g.FillRect(x, y, r, r);
    }
    g.GlobalCompositeOperation = "source-over";
    // сетка кодов за «ИГРАТЬ» — меняется ~6 раз в секунду
    const int COLS = 14, ROWS = 7;
    double fs = Math.Max(11, Math.Min(18, H * 0.022)), cwid = fs * 2.3, gw = COLS * cwid, gh = ROWS * fs * 1.35;
    int pw = (int)Math.Ceiling(gw * Dpr), ph2 = (int)Math.Ceiling(gh * Dpr);
    if (titleCodes == null || titleCodes.Width != pw || titleCodes.Height != ph2) { titleCodes = GfxHost.CreateCanvas(pw, ph2); titleCodeT = -1; }
    if (titleCodeT < 0 || t - titleCodeT > 0.16) {
      if (titleCodeT < 0 && titleGrid[0] == null) for (int i = 0; i < titleGrid.Length; i++) { titleGrid[i] = TitleCell(); titleHot[i] = titleRnd.NextDouble() < 0.12; }
      titleCodeT = t;
      for (int i = 0; i < 6; i++) { int k = titleRnd.Next(titleGrid.Length); titleGrid[k] = TitleCell(); titleHot[k] = titleRnd.NextDouble() < 0.18; }
      var cg = titleCodes.GetContext();
      cg.SetTransform(Dpr, 0, 0, Dpr, 0, 0); cg.ClearRect(0, 0, gw, gh);
      cg.Font = "600 " + Js.Fixed(fs, 2) + "px \"Montserrat\""; cg.TextAlign = "center"; cg.TextBaseline = "middle";
      for (int i = 0; i < titleGrid.Length; i++) {
        int col = i % COLS, row = i / COLS; double edge = Math.Abs(col - (COLS - 1) / 2.0) / (COLS / 2.0);
        cg.GlobalAlpha = Math.Max(0.08, 0.6 - edge * 0.55);
        cg.FillStyle = titleHot[i] ? "#ff9a3c" : "#d9c9d6";
        cg.FillText(titleGrid[i], col * cwid + cwid / 2, row * fs * 1.35 + fs * 0.7);
      }
      cg.GlobalAlpha = 1;
    }
    g.DrawImage(titleCodes, (W - gw) / 2, (tall ? H * 0.8 : H * 0.97) - gh, gw, gh);
    var vg = g.CreateRadialGradient(W / 2, H / 2, Math.Min(W, H) * 0.35, W / 2, H / 2, Math.Max(W, H) * 0.75);
    vg.AddColorStop(0, "rgba(0,0,0,0)"); vg.AddColorStop(1, "rgba(0,0,0,0.6)");
    g.FillStyle = vg; g.FillRect(0, 0, W, H);
  }

  // Главная страница входа — как в веб-версии (screens.js, ux.css #title.arc2): меню и языки сверху, название по центру,
  // большое «ИГРАТЬ» внизу, слева — «Новая игра» или «Об игре», справа — прогресс и «Выйти из игры».
  // «Об игре», «Настройки», «Управление» и вопрос «Новая игра» — окном поверх заставки; пока оно открыто, кнопки под ним не нажимаются.
  const string TITLE_VERSION = "v3.6";   // VERSION в screens.js
  static readonly string[][] TitleLangs = { new[] { "ru", "RU" }, new[] { "en", "EN" }, new[] { "kk", "KZ" } };
  string titlePage;
  static double Clamp(double lo, double v, double hi) { return Math.Max(lo, Math.Min(hi, v)); }
  // Текст с межбуквенным расстоянием sp (letter-spacing); align: left, center, right. Возвращает ширину.
  double TitleSpaced(string text, double x, double y, string font, double sp, string color, string align, string shadow = null, double sd = 1) {
    double w = TitleWidth(text, font, sp);
    double cx = align == "center" ? x - w / 2 : align == "right" ? x - w : x;
    if (shadow != null) TitleGlyphs(text, cx + sd, y + sd, font, sp, shadow);
    TitleGlyphs(text, cx, y, font, sp, color);
    return w;
  }
  double TitleWidth(string text, string font, double sp) {
    double w = 0; foreach (char c in text) w += kit.Measure(c.ToString(), font) + sp;
    return Math.Max(0, w - sp);
  }
  void TitleGlyphs(string text, double x, double y, string font, double sp, string color) {
    foreach (char c in text) { string s = c.ToString(); kit.Label(s, x, y, font, color, "left", "middle"); x += kit.Measure(s, font) + sp; }
  }
  // Логотип SKY ARC с пиксельной обводкой и розовой тенью (.tl-sky, .tl-arc); x — левый край, возвращает ширину.
  double TitleLogo(double x, double y, double px, double sp, bool draw) {
    string f = kit.Pix(px / kit.Fs);
    double sky = TitleWidth("SKY", f, sp), arc = TitleWidth("ARC", f, sp), gap = px * 0.55;
    if (!draw) return sky + gap + arc;
    double e = px * 0.06;
    for (int i = 0; i < 2; i++) {
      string s = i == 0 ? "SKY" : "ARC"; double lx = i == 0 ? x : x + sky + gap;
      TitleGlyphs(s, lx + px * 0.1, y + px * 0.2, f, sp, "#3b1f4a");
      TitleGlyphs(s, lx + px * 0.1, y + px * 0.14, f, sp, "#c05a6a");
      TitleGlyphs(s, lx + e, y, f, sp, "#3b1f4a"); TitleGlyphs(s, lx - e, y, f, sp, "#3b1f4a");
      TitleGlyphs(s, lx, y + e, f, sp, "#3b1f4a"); TitleGlyphs(s, lx, y - e, f, sp, "#3b1f4a");
      TitleGlyphs(s, lx, y, f, sp, i == 0 ? "#fff3d6" : "#7fd6ff");
    }
    return sky + gap + arc;
  }
  bool TitleNav(string key, string label, double x, double y, double size, bool on, out double w) {
    string f = kit.Hand(size, 800); double sp = size * kit.Fs * 0.08;
    w = TitleWidth(label, f, sp);
    TitleSpaced(label, x, y, f, sp, on ? "#ff9a6b" : "#e9dde6", "left", "#000000", 1);
    if (on) kit.Rect(new Box(x + w * 0.1, y + 13, w * 0.8, 2), "#ff6b4a");
    return kit.Click(key, new Box(x - 4, y - 15, w + 8, 30));
  }
  bool TitleSide(string key, Box b, string label, bool gold, double size = 17) {
    bool hit = titlePage == null && kit.Click(key, b);
    kit.Rect(b, "rgba(10,6,14,0.62)"); kit.Border(b, 2, gold ? "#f2b84b" : "rgba(255,255,255,0.55)");
    kit.Label(label, b.Cx, b.Cy, kit.Hand(size, 700), "#f3eaf0", "center", "middle", "#000000", 1);
    return hit;
  }
  void TitleStart() {
    var st = game.Profile.Settings;
    title = false; titlePage = null;
    audio.SetVolume((float)st.Sound); audio.SetMusicVolume((float)st.Music); audio.Play("start");
    game.StartHub();
  }
  void TitleFrame(Ctx g, double dt) {
    double t = clock; bool tall = Vh > Vw, low = !tall && Vh <= 460;   // low — низкий экран (@media max-height: 460px)
    TitleScene(g, t);
    if (loadNote != "" && titlePage == null) { titlePage = loadNote; loadNote = ""; }
    kit.Begin(g, Vw, Vh, Dpr, Extra("textScale", 1.15));
    var pr = game.Profile; var hero = D.Heroes[pr.ActiveHero] ?? D.Heroes["hunter"];
    bool has = pr.LastSaveAt > 0 && (pr.Stats.Runs > 0 || ProfileService.HeroLevel(pr) > 1 || pr.Coins > 0 || pr.OwnedHeroes.Count > 1);
    // меню сверху
    double pad = Clamp(14, Vw * 0.024, 34), top = low ? 21 : 27, w;
    var shade = g.CreateLinearGradient(0, 0, 0, top * 2); shade.AddColorStop(0, "rgba(8,4,10,0.75)"); shade.AddColorStop(1, "rgba(8,4,10,0)");
    g.FillStyle = shade; g.FillRect(0, 0, Vw, top * 2);
    double nx = pad, gap = Clamp(6, Vw * 0.014, 22), ns = low ? 11 : 13;
    if (!tall) nx += TitleLogo(nx, top, Clamp(13, Vw * 0.016, 18), 0, true) + Clamp(10, Vw * 0.02, 28);
    if (TitleNav("t_home", T("ГЛАВНАЯ"), nx, top, ns, titlePage == null, out w)) titlePage = null; nx += w + gap;
    if (TitleNav("t_about", T("ОБ ИГРЕ"), nx, top, ns, titlePage == "about", out w)) titlePage = "about"; nx += w + gap;
    if (TitleNav("t_opt", T("НАСТРОЙКИ"), nx, top, ns, titlePage == "opt", out w)) titlePage = "opt"; nx += w + gap;
    if (TitleNav("t_help", T("УПРАВЛЕНИЕ"), nx, top, ns, titlePage == "help", out w)) titlePage = "help";
    // языки справа; на узком экране — строкой ниже
    double fx = Vw - pad - 38 * 3 - 12, fy = tall ? top * 2 + 2 : top - 15;
    for (int i = 0; i < TitleLangs.Length; i++) {
      var fb = new Box(fx + i * 44, fy, 38, 30); bool on = I18n.Lang == TitleLangs[i][0];
      kit.Rect(fb, on ? "rgba(255,107,74,0.28)" : "rgba(255,255,255,0.08)"); kit.Border(fb, 1, on ? "#ff8a6b" : "rgba(255,255,255,0.25)");
      kit.Label(TitleLangs[i][1], fb.Cx, fb.Cy, kit.Hand(12, 800), "#ffffff", "center", "middle");
      if (kit.Click("t_lang_" + TitleLangs[i][0], fb) && !on) { kit.End(); hubUi.PickLang(TitleLangs[i][0]); return; }
    }
    // название по центру
    double fs = kit.Fs, cy = tall ? Vh * 0.12 : low ? Vh * 0.13 : Math.Max(Vh * 0.095, top * 2);
    if (!low) {
      string line = has ? T("ЭТАЖ ") + Js.Str(ProfileService.MaxFloorUnlocked(pr)) + " · " + hero.Name.ToUpperInvariant() + " · " + T("УР. ") + Js.Str(ProfileService.HeroLevel(pr)) : T("НОВОЕ ПРИКЛЮЧЕНИЕ · 5 ЭТАЖЕЙ · 25 БОССОВ");
      TitleSpaced(line, Vw / 2, cy + 9 * fs, kit.Hand(14, 700), tall ? 0 : 14 * fs * 0.14, "#c8b9c6", "center", "#000000", 1);
      cy += 18 * fs;
    }
    double ls = low ? Clamp(24, Vh * 0.09, 44) : Clamp(30, Vw * 0.052, 70), lsp = ls * 0.06;
    cy += ls * 0.12;
    TitleLogo(Vw / 2 - TitleLogo(0, 0, ls, lsp, false) / 2, cy + ls / 2, ls, lsp, true);
    double ss = low ? 10 : 15;
    TitleSpaced(T("ХРОНИКИ ПАРЯЩЕЙ АРКИ"), Vw / 2, cy + ls + ss * fs * 1.15, kit.Hand(ss, 800), tall ? ss * 0.1 : ss * fs * (low ? 0.22 : 0.32), "#ffd9c9", "center", "#000000", 1);
    // первый запуск с сервером: войти через Google или играть гостем
    if (auth.Available && !auth.Chosen) {
      double gx = Vw / 2 - 160;
      if (kit.Button("google", new Box(gx, Vh * 0.68, 320, 50), T("Войти через Google"), "go", auth.Busy || titlePage != null, 20)) auth.SignIn((ok, text, applied) => titleNote = ok ? "" : text);
      if (TitleSide("guest", new Box(gx, Vh * 0.68 + 62, 320, 44), T("Играть как гость"), false)) auth.Guest();
      if (!string.IsNullOrEmpty(titleNote)) kit.Label(titleNote, Vw / 2, Vh * 0.68 + 124, kit.Hand(15, 600), "#ffd0a0", "center", "middle", "#3b1f4a", 3);
      TitlePageDraw();
      kit.End();
      return;
    }
    // слева — «Новая игра» (есть прогресс) или «Об игре», справа — прогресс и выход
    double size = low ? 14 : 17, bw = tall ? Math.Min(300, Vw * 0.42) : Clamp(150, Vw * 0.17, 270), bh = Math.Round(size * fs * 2.1 + 6);
    double side = Clamp(14, Vw * 0.04, 80), by = Vh * 0.93 - bh, lx = tall ? Vw / 2 - bw - 6 : side, rx = tall ? Vw / 2 + 6 : Vw - side - bw;
    if (has) { if (TitleSide("t_new", new Box(lx, by, bw, bh), T("Новая игра"), false, size)) titlePage = "new"; }
    else if (TitleSide("t_about2", new Box(lx, by, bw, bh), T("Об игре"), false, size)) titlePage = "about";
    if (!tall) {
      double vs = low ? 19 : 22, vy = by - (low ? 2 : 6) - vs * fs * 0.6, x = rx + bw;
      if (pr.Zcoin > 0) { string z = "zC " + Js.Str(pr.Zcoin), zf = kit.Hand(vs * 0.6, 800); kit.Label(z, x, vy, zf, "#c79bff", "right", "middle", "#000000", 1); x -= kit.Measure(z, zf) + 8; }
      string cs = Js.Str(pr.Coins), cf = kit.Hand(vs, 800);
      kit.Label(cs, x, vy, cf, "#ffffff", "right", "middle", "#000000", 1); x -= kit.Measure(cs, cf) + 8;
      kit.Label("◉", x, vy, cf, "#ffb648", "right", "middle", "#000000", 1);
      if (!low) kit.Label(T("Ваш прогресс"), rx + bw, vy - vs * fs * 0.6 - 13 * fs, kit.Hand(15, 600), "#e9dde6", "right", "middle", "#000000", 1);
    }
    if (TitleSide("exit", new Box(rx, by, bw, bh), T("Выйти из игры"), true, size)) { ExitGame(); return; }
    if (auth.Available && auth.Google) kit.Label(T("Аккаунт Google: ") + auth.Who, Vw / 2, Vh - 10, kit.Hand(12, 600), "#d9cbd6", "center", "middle", "#000000", 1);
    kit.Label(TITLE_VERSION, Vw * 0.985, Vh * 0.98 - 6, kit.Hand(11, 700), "#8d7f8a", "right", "middle");
    // большое «ИГРАТЬ» внизу по центру: свечение и мягкая тень
    string pl = has ? T("ИГРАТЬ") : T("НАЧАТЬ"), pfont;
    double pf = Clamp(36, Math.Min(Vw * 0.06, Vh * 0.13), 86), psp = pf * 0.06;
    pfont = kit.Hand(pf / fs, 900);
    double pw = TitleWidth(pl, pfont, psp), py = (tall ? Vh * 0.78 : Vh * 0.95) - 4 - pf / 2;
    bool play = titlePage == null && kit.Click("play", new Box(Vw / 2 - pw / 2 - 26, py - pf / 2 - 4, pw + 52, pf + 8));
    for (int i = 0; i < 8; i++) { double a = i * Math.PI / 4; for (int r = 1; r <= 2; r++) TitleGlyphs(pl, Vw / 2 - pw / 2 + Math.Cos(a) * pf * 0.05 * r, py + Math.Sin(a) * pf * 0.05 * r, pfont, psp, "rgba(255,90,60,0.07)"); }
    TitleGlyphs(pl, Vw / 2 - pw / 2, py + 4, pfont, psp, "rgba(0,0,0,0.45)");
    g.GlobalAlpha = 0.93 + 0.07 * Math.Cos(t * 2 * Math.PI / 2.4);
    TitleGlyphs(pl, Vw / 2 - pw / 2, py, pfont, psp, "#ffffff");
    g.GlobalAlpha = 1;
    if (play) TitleStart();
    else TitlePageDraw();
    kit.End();
  }
  // ползунок громкости в окне «Настройки»; возвращает новое значение
  double TitleSlider(string key, string label, Box b, double v) {
    kit.Label(label, b.X, b.Cy, kit.Hand(16, 600), "#f3e6ff", "left", "middle");
    var tr = new Box(b.X + 130, b.Cy - 4, b.W - 130 - 56, 8);
    kit.Rect(new Box(tr.X - 2, tr.Y - 2, tr.W + 4, tr.H + 4), Kit.Wd0); kit.Rect(tr, Kit.Wd2);
    kit.Rect(new Box(tr.X, tr.Y, tr.W * v, tr.H), Kit.Tan); kit.Rect(new Box(tr.X + tr.W * v - 5, tr.Y - 6, 10, 20), Kit.Tan2);
    kit.Label(Js.Str(Math.Round(v * 100)) + "%", b.R, b.Cy, kit.Hand(14, 700), "#f3e6ff", "right", "middle");
    kit.Click(key, new Box(tr.X - 10, b.Y, tr.W + 20, b.H));
    Ptr p;
    return kit.Down(key, out p) ? Math.Round(Clamp(0, (p.X - tr.X) / tr.W, 1) * 20) / 20 : v;   // шаг 0.05, как в веб-версии
  }
  // окно «Об игре» / «Настройки» / «Управление» / «Новая игра» поверх заставки
  void TitlePageDraw() {
    if (titlePage == null) return;
    bool note = titlePage == "restored" || titlePage == "lost", fail = titlePage == "savefail";
    bool opt = titlePage == "opt", ask = titlePage == "new", about = titlePage == "about";
    double w = Math.Min(620, Vw - 40), h = Math.Min(opt ? 250 : ask ? 190 : note || fail ? 230 : 330, Vh - 90);
    var b = new Box(Math.Round(Vw / 2 - w / 2), Math.Round(Vh / 2 - h / 2 + 20), w, h);
    kit.Window(b);
    kit.Label(note ? LoadNoteTitle(titlePage) : fail ? T("Не удалось сохранить") : opt ? T("Настройки") : ask ? T("Новая игра") : about ? T("Об игре") : T("Управление"), b.Cx, b.Y + 26, kit.Hand(20, 800), "#fff3d6", "center", "middle", "#1a0f24", 2);
    if (opt) {
      var st = game.Profile.Settings;
      double snd = TitleSlider("t_vol", T("Звуки"), new Box(b.X + 24, b.Y + 52, w - 48, 32), st.Sound);
      if (snd != st.Sound) { st.Sound = snd; audio.SetVolume((float)snd); audio.Play("click"); game.Save(); }
      double mus = TitleSlider("t_mus", T("Музыка"), new Box(b.X + 24, b.Y + 90, w - 48, 32), st.Music);
      if (mus != st.Music) { st.Music = mus; audio.SetMusicVolume((float)mus); game.Save(); }
      string[] names = { "Русский", "English", "Қазақша" }; double lw = (w - 48 - 20) / 3;
      for (int i = 0; i < 3; i++)
        if (kit.Button("t_optlang" + i, new Box(b.X + 24 + i * (lw + 10), b.Y + 134, lw, 38), names[i], I18n.Lang == TitleLangs[i][0] ? "go" : "tan", false, 16) && I18n.Lang != TitleLangs[i][0]) { hubUi.PickLang(TitleLangs[i][0]); return; }
    } else if (ask) {
      kit.Para(T("Начать заново? Текущий прогресс будет удалён."), b.X + 22, b.Y + 62, w - 44, kit.Hand(16, 600), 21 * kit.Fs, "#f3e6ff", "center");
      if (kit.Button("t_newyes", new Box(b.Cx - 190, b.B - 54, 180, 40), T("Новая игра"), "danger", false, 17)) { game.Profile = ProfileService.Reset(storage); TitleStart(); return; }
      if (kit.Button("t_close", new Box(b.Cx + 10, b.B - 54, 180, 40), T("Отмена"), "tan", false, 17)) titlePage = null;
      return;
    } else if (fail) {
      kit.Para(T("Прогресс не записан на это устройство. Освободите место и нажмите «Повторить». Если закрыть игру сейчас, пропадёт всё после последнего сохранения."), b.X + 22, b.Y + 56, w - 44, kit.Hand(15, 500), 20 * kit.Fs, "#f3e6ff", "center");
      double fw = (w - 44 - 20) / 3;
      if (kit.Button("t_sfretry", new Box(b.X + 22, b.B - 54, fw, 40), T("Повторить"), "go", false, 15)) ExitGame();
      else if (kit.Button("t_sfleave", new Box(b.X + 32 + fw, b.B - 54, fw, 40), T("Выйти без сохранения"), "danger", false, 15)) QuitApp();
      else if (kit.Button("t_close", new Box(b.X + 42 + fw * 2, b.B - 54, fw, 40), T("Отмена"), "tan", false, 15)) titlePage = null;
      return;
    } else if (note) {
      kit.Para(LoadNoteText(titlePage), b.X + 22, b.Y + 60, w - 44, kit.Hand(16, 500), 21 * kit.Fs, "#f3e6ff", "center");
    } else {
      string text = about
        ? T("Sky Arc — приключение в небесных землях: из лобби через кристалл — в забег по этажу. Каждый уровень — новая карта с комнатами, ловушками и сундуками; на x.3 — мини-босс, на x.5 — босс этажа.") + "\n\n" + T("5 этажей · 25 уровней · 25 боссов · 10 героев · питомцы и маунты · 7 режимов кристалла · кооператив до 5 игроков.")
        : T("Джойстик слева — движение. Большая кнопка — атака (удержание — заряд), рядом с NPC — действие. » — скачок, синяя — навык, ульта копится в бою. Смена оружия и зелье — кнопки справа.") + "\n\n" + T("Клавиатура: WASD — движение · J — атака · Пробел — скачок · Q — навык · R — ульта · X — смена оружия · F — зелье · E — действие.");
      kit.Para(text, b.X + 22, b.Y + 56, w - 44, kit.Hand(15, 500), 20 * kit.Fs, "#f3e6ff", "left");
    }
    if (kit.Button("t_close", new Box(b.Cx - 80, b.B - 54, 160, 40), T("Закрыть"), "tan", false, 17)) titlePage = null;
  }

  // Обучение-демо (Core/Tour.cs): плашка внизу экрана — что за место, «ведёт бот», кнопка «Пропустить обучение».
  void TourBox() {
    var cap = Tour.Caption(game);
    if (cap == null) return;
    bool drive = Tour.Driving(game);
    double bw = Math.Max(260, Math.Min(500, Vw - 640)), iw = bw - 28, fs = kit.Fs;   // между джойстиком и кнопками боя
    string tag = T("Обучение") + (cap.N > 0 ? " · " + cap.N + "/" + cap.Of : "") + (drive ? " · " + T("ведёт бот") : "");
    string tf = kit.Hand(15, 500); double lh = 19 * fs;
    double th = kit.ParaHeight(cap.Text, iw, tf, lh);
    double bh = 12 + 16 * fs + 26 * fs + th + (drive ? 46 : 8);
    var b = new Box(Math.Round(Vw / 2 - 60 - bw / 2), Math.Round(Vh - bh - 16), bw, bh);
    kit.Rect(b, "rgba(32,19,46,0.94)"); kit.Border(b, 2, "#f5c66b");
    double y = b.Y + 10;
    kit.Label(tag.ToUpperInvariant(), b.Cx, y, kit.Hand(12, 700), "#f5c66b", "center", "top"); y += 16 * fs;
    kit.Label(cap.Title, b.Cx, y, kit.Hand(20, 800), "#fff3d6", "center", "top", "#1a0f24", 2); y += 26 * fs;
    kit.Para(cap.Text, b.X + 14, y, iw, tf, lh, "#f3e6ff", "center"); y += th + 6;
    if (drive && kit.Button("tourskip", new Box(b.Cx - 110, y, 220, 34), T("Пропустить обучение"), "tan", false, 15)) {
      Tour.Finish(game, true);
      hud.Toast(T("Обучение пропущено — подсказки будут вверху экрана"));
    }
  }

  // Выход из игры: прерванный забег — как «Покинуть забег», сохранение и закрытие приложения.
  void ExitGame() {
    var w = game.World;
    if (w != null && w.Kind == "dungeon" && !CanLeaveWin()) game.LeaveDungeon("leave");
    if (game.Save()) { QuitApp(); return; }
    if (title) titlePage = "savefail";
    else ShowSaveFail(null, QuitApp, QuitApp, T("Выйти без сохранения"));
  }
  void QuitApp() {
#if UNITY_ANDROID && !UNITY_EDITOR
    // Android (GameActivity): после Application.Quit процесс остаётся, и повторный запуск зависал на чёрном экране.
    // Закрываем задачу и завершаем процесс — следующий запуск холодный. Сохранение уже записано (файл пишется синхронно).
    try {
      using (var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
      using (var act = up.GetStatic<AndroidJavaObject>("currentActivity")) act.Call("finishAndRemoveTask");
      using (var proc = new AndroidJavaClass("android.os.Process")) proc.CallStatic("killProcess", proc.CallStatic<int>("myPid"));
    } catch (Exception) { Application.Quit(); }
#else
    Application.Quit();
#endif
#if UNITY_EDITOR
    UnityEditor.EditorApplication.isPlaying = false;
#endif
  }

  // ---------- IGameUI ----------
  public void OnScene(string kind, World w) {
    world = w;
    if (tm != null) TmScene(kind, w);
    renderer.SetWorld(w);
    boss = null;
    BuildMinimap(w);
    sceneMusic = kind == "hub" ? "hub" : w.Mode == "abyss" ? "abyss" : "f" + Js.Str(w.Level.Floor);
    audio.Music(sceneMusic);
    win.Open = null; win.Modal = false;
    if (hubUi.Open != null) hubUi.Close();
    guideInfo = hubUi.GuideScene(kind, w);
  }
  GuideSceneInfo guideInfo;
  // Настройки интерфейса веб-версии лежат в Settings.Extra (textScale, saver, aimMode…).
  double Extra(string key, double def) { var ex = game.Profile.Settings.Extra; var t = ex != null ? ex[key] : null; return t != null && (t.Type == Newtonsoft.Json.Linq.JTokenType.Float || t.Type == Newtonsoft.Json.Linq.JTokenType.Integer) ? (double)t : def; }
  string ExtraStr(string key) { var ex = game.Profile.Settings.Extra; var t = ex != null ? ex[key] : null; return t != null && t.Type == Newtonsoft.Json.Linq.JTokenType.String ? (string)t : null; }
  bool ExtraBool(string key) { var ex = game.Profile.Settings.Extra; var t = ex != null ? ex[key] : null; return t != null && t.Type == Newtonsoft.Json.Linq.JTokenType.Boolean && (bool)t; }

  public void OnEvents(List<GameEvent> events) {
    foreach (var ev in events) {
      renderer.OnEvent(ev);
      switch (ev.Type) {
        case "sfx": audio.Play(ev.Name); break;
        case "msg": hud.Toast(ev.Text); break;
        case "banner": if (ev.Small) hud.Toast("✪ " + ev.Text + (string.IsNullOrEmpty(ev.Sub) ? "" : " — " + ev.Sub)); else hud.Banner(ev.Text, ev.Sub, ev.BossFlag); break;
        case "pickup": Pickup(ev); break;
        case "levelUp": hud.Toast(T("Уровень ") + Js.Str(ev.LevelUp) + "! " + T("HP и сила выросли")); break;
        case "bossStart": audio.Music(world != null && world.Level != null && world.Mode != "abyss" ? "f" + Js.Str(world.Level.Floor) + "b" : "boss"); boss = ev.Boss; break;
        case "heroHit": if (ev.Armor) hud.ArmorHit(); break;
        case "roomClear": hubUi.GuideEvent(ev); break;
      }
    }
  }

  void Pickup(GameEvent ev) {
    string kind = ProfileService.ItemKind(ev.Id);
    var def = ProfileService.ItemDefOf(ev.Id);
    string col = (kind == "weapon" || kind == "armor") && def != null && def.Rarity != null ? D.Rarity[def.Rarity].Color : "#ffffff";
    hud.Pickup(UiIcons.Image(ev.Id), ev.Name + (ev.N > 1 ? " ×" + Js.Str(ev.N) : ""), col, ev.Temp);
    if (kind == "weapon") hud.Toast(ev.Temp ? T("Находка: ") + ev.Name + T(" — станет вашей после победы") : T("Новое оружие: ") + ev.Name);
  }

  public void OpenPanel(string action, Body obj) {
    audio.Play("click");
    switch (action) {
      case "crystal": OpenCrystal(); break;
      case "pause": OpenPause(); break;
      default:
        if (hubUi.OpenPanel(action, obj)) Pause(true);
        else hud.Toast(T("Это окно появится в следующем обновлении Unity-версии"));
        break;
    }
  }

  public void ShowReward(GameEvent ev) {
    var m = new ChoiceModel { Title = ev.First ? T("первая победа") : T("награда"), Sub = T("Выберите одну награду") };
    foreach (var o in ev.Options) {
      var c = new RewardCard { Note = o.Note, Icon = UiIcons.Image(o.Id) };
      if (o.Kind == "skill") { var s = D.Skills[o.Id]; c.Name = s.Name; c.Desc = s.Desc; }
      else {
        var def = ProfileService.ItemDefOf(o.Id); string kind = ProfileService.ItemKind(o.Id);
        c.Name = def.Name + (o.N > 1 ? " ×" + Js.Str(o.N) : ""); c.Color = def.Rarity != null ? D.Rarity[def.Rarity].Color : "#ffffff";
        if (kind == "weapon") { var wd = D.Weapons[o.Id]; c.Desc = D.Classes[wd.Cls].Name + " · " + D.Elements[wd.El].Name + " · ATK " + Js.Str(wd.Atk); }
        else if (kind == "armor") c.Desc = "DEF " + Js.Str(D.Armor[o.Id].Def);
        if (o.Coins > 0) c.Desc = (c.Desc ?? "") + " + " + Js.Str(o.Coins) + " ◉";
      }
      m.Cards.Add(c);
    }
    m.OnPick = (i) => {
      var o = ev.Options[i];
      game.ClaimReward(ev, o);
      audio.Play("rare");
      hud.Toast(T("Получено: ") + (o.Kind == "skill" ? D.Skills[o.Id].Name : ProfileService.ItemDefOf(o.Id).Name) + (D.Weapons[o.Id] != null ? T(" — лежит рядом, возьмите кнопкой атаки") : ""));
      if (world != null) world.RefreshPlayerStats();
    };
    Pause(true);
    win.ShowReward(m);
  }

  public void ShowBlessing(GameEvent ev) {
    var w = world;
    var m = new ChoiceModel { Title = T("благословение"), Sub = !string.IsNullOrEmpty(ev.Sub) ? ev.Sub + T(" · действует до конца забега") : T("Следующая глубина: ") + Js.Str(ev.Depth) };
    foreach (var b in ev.Blessings) {
      double taken = w.BlessCount[b.Id];
      m.Cards.Add(new RewardCard { Glyph = b.Icon, Name = b.Name, Desc = b.Desc + (taken > 0 ? T(" · взято ") + Js.Str(taken) : "") });
    }
    m.OnPick = (i) => { Modes.ApplyBlessing(w, ev.Blessings[i]); w.AwaitChoice = false; audio.Play("rare"); };
    Pause(true);
    win.ShowBlessing(m);
  }

  public void ShowDefeat(RunStats stats, LevelDef level, string mode) { }
  public void Banner(string text, string sub) { hud.Banner(text, sub, false); }
  public void Achievement(AchievementDef a) { audio.Play("rare"); hud.Toast("🏆 " + T("Достижение: ") + a.Name); }

  public void OnRunEnd(string reason, RunStats stats, LevelDef L, List<string> lost) {
    if (tm != null && world != null) tm.Event("run_end", new Newtonsoft.Json.Linq.JObject { ["reason"] = reason, ["mode"] = world.Mode, ["level"] = world.Mode == "story" ? L.Id : world.Mode, ["tier"] = world.Tier, ["time"] = Math.Round(stats.Time), ["kills"] = stats.Kills });
    if (reason == "dead") {
      string mode = world != null ? world.Mode : "story";
      After(0.35, () => {
        var names = new List<string>();
        foreach (var id in lost ?? new List<string>()) { var d = ProfileService.ItemDefOf(id); names.Add(d != null ? d.Name : id); }
        string first = mode == "story" && L != null ? D.Floors.Find((f) => f.Id == L.Floor).Levels[0].Id : null;
        var m = new SummaryModel { Title = T("поражение"), Time = stats.Time, Kills = stats.Kills, Coins = stats.Coins, Xp = stats.Xp,
          Text = T("Забег окончен: найденное в нём пропало (монеты, материалы, зелья") + (names.Count > 0 ? ", " + string.Join(", ", names) : "") + T("). Опыт героя сохранён."),
          Retry = first != null ? T("Новый забег: этаж ") + Js.Str(L.Floor) : null };
        m.OnRetry = () => { var err = game.StartLevel(first, null); if (err != null) hud.Toast(err); };
        win.ShowSummary(m, true);
      });
      return;
    }
    if (reason == "win" && stats != null && stats.Kills > 0) {
      After(0.35, () => win.ShowSummary(new SummaryModel { Title = T("победа"), Time = stats.Time, Kills = stats.Kills, Coins = stats.Coins, Xp = stats.Xp,
        Text = T("Найденное теперь ваше: оружие и броня — на складе.") }, false));
      return;
    }
    After(0.3, () => hud.Toast(reason == "win" ? T("Выход с добычей. ") + "+" + Js.Str(stats.Coins) + " ◉, +" + Js.Str(Math.Round(stats.Xp)) + T(" опыта")
      : T("Вы покинули забег: найденное пропало.") + (lost != null && lost.Count > 0 ? T(" Оружие: ") + lost.Count : "")));
  }

  // ---------- окна ----------
  void Pause(bool on) { if (world != null) world.Paused = on; }
  // Кнопки меню HUD и клавиши H/P/L/K: окна героев, питомцев, заданий, стихий, магазин zCoin.
  void OpenMenu(string name) {
    audio.Play("click");
    if (hubUi.OpenPanel(name, null)) Pause(true); else hud.Toast(T("Это окно появится в следующем обновлении Unity-версии"));
  }
  void OnWindowClosed() { Pause(false); }

  void OpenPause() {
    if (world == null) return;
    var pr = game.Profile; bool inD = world.Kind == "dungeon";
    var m = new PauseModel { Sound = pr.Settings.Sound, Music = pr.Settings.Music };
    m.OnSettings = () => { if (hubUi.OpenPanel("settings", null)) Pause(true); else { hud.Toast(T("Это окно появится в следующем обновлении Unity-версии")); Pause(false); } };
    m.OnExit = ExitGame;
    m.OnSound = (v) => { pr.Settings.Sound = v; audio.SetVolume((float)v); };
    m.OnMusic = (v) => { pr.Settings.Music = v; audio.SetMusicVolume((float)v); };
    string W(string uid, string empty) { var inst = string.IsNullOrEmpty(uid) ? null : ProfileService.ItemByUid(pr, uid); return inst != null ? ProfileService.ItemDefOf(inst.Id).Name + (inst.Plus > 0 ? " +" + Js.Str(inst.Plus) : "") : empty; }
    m.Weapons = W(pr.Sets[0].Weapon, T("пусто")) + ", " + W(pr.Sets[1].Weapon, T("второе — найдите в данже"));
    m.Armor = W(pr.Equip.Armor, T("без брони")) + ", " + W(pr.Equip.Helmet, T("без шлема"));
    if (inD) {
      var pg = world.Dungeon.Progress();
      m.Where = world.Mode == "abyss" ? T("Бездна · глубина ") + Js.Str(pg.Depth) : LevelTitle() + T(" · комнаты ") + Js.Str(pg.Cleared) + "/" + Js.Str(pg.Total);
      if (world.Weather != null) { var wx = D.Sys.Weather[world.Weather]; m.WhereSub = wx.Name + ": " + wx.Desc; }
      var bl = new List<string>();
      foreach (var b in D.Sys.Blessings) { double n = world.BlessCount[b.Id]; if (n > 0) bl.Add(b.Name + (n > 1 ? " ×" + Js.Str(n) : "")); }
      m.Blessings = string.Join(", ", bl);
      if (world.SeedUsed.HasValue) m.Seed = T("Номер генерации: ") + world.SeedUsed.Value;
      bool won = CanLeaveWin();
      m.LeaveLabel = won ? T("В хаб с добычей") : T("Покинуть забег");
      m.LeaveAsk = !won;
      m.OnLeave = () => { game.Save(); game.LeaveDungeon(won ? "win" : "leave", null); };
      if (Guide.Active(pr)) m.OnSkipGuide = () => { hubUi.GuideSkip(); hud.Toast(T("Обучение пропущено")); };
      if (!won) m.Note = T("Выйти с добычей можно только после босса этажа. Если покинуть забег сейчас, всё найденное пропадёт: оружие, монеты, материалы и зелья. Опыт героя останется.");
    }
    Pause(true);
    win.ShowPause(m);
  }
  bool CanLeaveWin() { var dg = world != null ? world.Dungeon : null; return dg != null && dg.Finished && (dg.Mode != "story" || dg.Finale == "boss"); }

  static readonly Dictionary<string, string> MODE_ART = new Dictionary<string, string> { { "story", "crystal" }, { "coop", "gate" }, { "rift", "portal" }, { "rush", "seal" }, { "abyss", "portal_gold" }, { "daily", "chest_rare" }, { "weekly", "godstatue" } };
  // Подпись над золотой карточкой: прогресс игрока в этом режиме (как ui.modeSub).
  string ModeSub(string k, ProfileData pr) {
    if (k == "story") return T("Этаж ") + Js.Str(ProfileService.MaxFloorUnlocked(pr)) + " · " + D.LevelOrder.FindAll((l) => ProfileService.IsCleared(pr, l)).Count + " / " + D.LevelOrder.Count;
    if (k == "coop") return T("2–4 игрока");
    if (k == "rift") return T("Побед: ") + Js.Str(pr.RiftWins);
    if (k == "rush") return T("До пяти боссов");
    if (k == "abyss") return T("Рекорд: глубина ") + Js.Str(pr.Abyss.BestDepth);
    return "";
  }
  // Кристалл — один экран выбора режима (Windows.ModePick): слева — режим, его настройки и старт, справа — лента карточек.
  // Отдельное окно — только у кооператива (комната, HubUi.Group5).
  void OpenCrystal() {
    var pr = game.Profile;
    var m = new CrystalModel { Mode = crystalMode, Pick = true };
    m.Modes.Add(new ModeTab { Key = "story", Name = T("Сюжет"), Desc = T("Забег по этажу: с первого уровня до босса") });
    foreach (var md in new[] { new[] { "coop", "Кооператив", "2–4 игрока в одном забеге по сети" }, new[] { "rift", "Случайный разлом", "Случайный уровень: комнаты, погода и стихии перемешаны" }, new[] { "daily", "Испытание дня", "Один уровень на весь день, за первую победу +5 zC" },
        new[] { "weekly", "Испытание недели", "Условия выбираете сами: чем труднее, тем больше награда" }, new[] { "rush", "Только боссы", "До пяти боссов подряд" }, new[] { "abyss", "Бездна", "Бесконечный спуск с выбором благословений" } })
      m.Modes.Add(new ModeTab { Key = md[0], Name = T(md[1]), Desc = T(md[2]) });   // все 7 режимов открыты сразу
    if (!m.Modes.Exists((x) => x.Key == crystalMode)) m.Mode = crystalMode = "story";
    foreach (var md in m.Modes) { md.Art = MODE_ART[md.Key]; md.Side = md.Key == "daily" || md.Key == "weekly"; md.Sub = ModeSub(md.Key, pr); }
    m.OnMode = (k) => { crystalMode = k; OpenCrystal(); };
    m.OnBrowse = (k) => { crystalMode = k; OpenCrystal(); };
    if (m.Mode == "story") {
      int maxF = (int)ProfileService.MaxFloorUnlocked(pr);
      floorTab = Math.Max(1, Math.Min(floorSet ? floorTab : maxF, maxF));   // пока этаж не выбран — последний открытый
      foreach (var f in D.Floors) { if (f.Id > maxF + 1) continue; m.Floors.Add(new FloorTab { Id = (int)f.Id, Name = f.Name, Open = f.Id <= maxF }); }
      m.Floor = floorTab;
      var fl = D.Floors.Find((f) => f.Id == floorTab);
      var first = fl.Levels[0]; var last = fl.Levels[fl.Levels.Count - 1]; var fboss = D.Bosses[last.Boss.Id];
      double hl = ProfileService.HeroLevel(pr);
      m.BossName = fboss.Name; m.RecLevels = Js.Str(first.Lvl) + "–" + Js.Str(last.Lvl);
      if (hl < first.Lvl) m.Warn = T("у героя ") + Js.Str(hl);
      m.TiersOpen = (int)ProfileService.TierOpen(pr, first.Id); m.TiersMax = (int)D.Sys.Tiers.Max;
      int cur; if (!chosenTier.TryGetValue(first.Id, out cur)) cur = 1; m.Tier = Math.Min(cur, m.TiersOpen);
      m.HardenedOpen = ProfileService.HardenedOpen(pr); m.Hardened = hardened;
      m.StartLabel = T("Начать забег") + " · " + T("этаж ") + floorTab;
      m.OnFloor = (f) => { if (f > ProfileService.MaxFloorUnlocked(pr)) { hud.Toast(T("Этаж закрыт")); return; } floorTab = f; floorSet = true; OpenCrystal(); };
      m.OnTier = (t) => { chosenTier[first.Id] = t; OpenCrystal(); };
      m.OnHardened = (v) => { hardened = v; OpenCrystal(); };
      m.OnStart = () => Go(() => game.StartLevel(first.Id, new LevelStartOpts { Tier = m.Tier, Hardened = hardened }));
    } else if (m.Mode == "weekly") {
      var wi = game.WeekInfo(); var R = Modes.MakeRift(D, pr, wi.Seed); string key = U.Str(wi.Key);
      double pct = 0;
      foreach (var wm in Game.WEEKLY_MODS) { bool on = weeklySel.Contains(wm.Id); if (on) pct += wm.Pct; m.Weekly.Add(new WeeklyChip { Id = wm.Id, Label = (on ? "✓ " : "") + T(wm.Name) + " +" + Js.Str(wm.Pct) + "%", On = on }); }
      m.ModeText = T("Уровень недели: ") + R.Level.Name;
      m.ModeText2 = T("Прибавка к награде: +") + Js.Str(pct) + "%" + (pr.Weekly.Has(key) ? T(" · лучший результат недели: +") + Js.Str(pr.Weekly[key]) + "%" : "");
      m.OnWeekly = (id) => { if (!weeklySel.Remove(id)) weeklySel.Add(id); OpenCrystal(); };
      m.StartLabel = T("Начать испытание");
      m.OnStart = () => Go(() => game.StartWeekly(new List<string>(weeklySel)));
    } else if (m.Mode == "daily") {
      var di = game.DailyInfo(); var R = Modes.MakeRift(D, pr, di.Seed); double best = pr.Daily[U.Str(di.Key)];
      m.ModeText = T("Уровень дня: ") + R.Level.Name + " · " + string.Join(", ", di.Mods.ConvertAll((x) => T(x.Name)));
      m.ModeText2 = best > 0 ? T("Пройдено сегодня, лучшее время: ") + G5TimeText(best) : T("Сегодня ещё не пройдено");
      m.StartLabel = T("Начать испытание");
      m.OnStart = () => Go(() => game.StartDaily());
    } else if (m.Mode == "coop") {
      m.StartLabel = T("Комната кооператива");
      m.OnStart = () => { audio.Play("click"); win.Open = null; win.Modal = false; if (hubUi.OpenPanel("coop", null)) Pause(true); };   // комната: создать, войти по коду
    } else {
      if (m.Mode == "abyss") m.ModeText = T("Рекорд: глубина ") + Js.Str(pr.Abyss.BestDepth) + " · " + T("Осколки: ") + Js.Str(pr.Shards) + " ◆";
      if (m.Mode == "rush") m.ModeText = T("Пройдено раз: ") + Js.Str(U.Or(pr.Stats["bossRush"], 0));
      m.StartLabel = m.Mode == "rift" ? T("Открыть разлом") : m.Mode == "abyss" ? T("Спуститься") : T("Начать");
      m.OnStart = () => Go(() => m.Mode == "rift" ? game.StartRift() : m.Mode == "rush" ? game.StartBossRush(null) : game.StartAbyss(null));
    }
    Pause(true);
    win.ShowCrystal(m);
  }
  static string G5TimeText(double s) { return Js.Str(Math.Floor(s / 60)) + ":" + ((int)Math.Floor(s % 60)).ToString("00"); }   // как fmtTime в ui.js
  // Подсказка на закрытой вкладке режима: после какого босса он откроется.
  string ModeLockText(string key) {
    var id = Guide.ModeNeed(key);
    LevelDef L = id != null ? D.Levels[id] : null;
    if (L == null) return T("Пока закрыто: откроется по ходу игры.");
    string boss = L.Boss != null && D.Bosses[L.Boss.Id] != null ? D.Bosses[L.Boss.Id].Name : "";
    return T("Пока закрыто. Откроется после победы над боссом этажа ") + Js.Str(L.Floor) + (boss.Length > 0 ? " — " + boss : "") + " (" + T("уровень ") + L.Id + ").";
  }
  void Go(Func<string> start) {
    if (game.Coop != null && game.Coop.Role == "guest") { hud.Toast(T("Вы в комнате кооператива — забег начнёт хозяин")); return; }
    audio.Play("portal");
    win.Open = null; win.Modal = false;
    var err = start();
    if (err != null) hud.Toast(err);
  }

  string LevelTitle() {
    var L = world.Level;
    return world.Mode == "abyss" ? T("Бездна кристалла") : (world.Mode == "rift" ? T("Разлом · ") : L.Id + " · ") + L.Name + (world.Tier > 1 ? T(" · ступень ") + Js.Str(world.Tier) : "") + (world.Hardened ? T(" · усиленный") : "");
  }

  // ---------- HUD: данные кадра (как ui.frame) ----------
  HudState BuildHud() {
    var s = new HudState();
    var w = world;
    if (w == null) return s;
    var p = w.Player; var pr = game.Profile; var S = D.Sys;
    s.Scene = w.Kind;
    s.Hp = p.Hp; s.MaxHp = p.MaxHp; s.Armor = p.Armor; s.MaxArmor = p.MaxArmor; s.Stamina = p.Stamina; s.StaminaMax = World.STAMINA_MAX;
    double lv = ProfileService.HeroLevel(pr);
    s.Level = (int)lv; s.XpFrac = ProfileService.HeroXp(pr) / ProfileService.XpNeed(lv);
    s.Name = p.Def.Name; s.Portrait = PortraitOf(p.Sprite);
    s.Coins = pr.Coins; s.Zcoins = pr.Zcoin; s.Shards = pr.Shards; s.ShowShards = pr.Shards > 0 || w.Mode == "abyss";
    s.Title = w.Kind == "hub" ? (w.HubScene == "town" ? T("Город «Небесная арка»") : T("Лобби «Небесная арка»")) : LevelTitle();
    if (w.Dungeon != null) {
      var pg = w.Dungeon.Progress();
      if (w.Mode == "abyss") { s.Progress = T("Глубина ") + Js.Str(pg.Depth); s.Sub = w.Dungeon.Finished ? T("Портал: выйти с добычей или идти глубже") : ""; }
      else { s.Progress = Js.Str(pg.Cleared) + "/" + Js.Str(pg.Total); s.Sub = pg.Boss ? T("Уровень пройден — войдите в портал") : pg.Ready ? T("Арена босса открыта") : ""; }
      if (w.Weather != null) s.Weather = S.Weather[w.Weather].Name + (w.Tide != null ? T(" · прилив: ") + D.Elements[w.Tide].Name : "");
    } else if (pr.Stats.Runs == 0) s.Sub = UnityInput.HasTouch ? T("Подойдите к кристаллу и нажмите кнопку атаки") : T("Подойдите к кристаллу и нажмите J или E");
    if (p.Down && !p.Dead) s.Sub = T("Вы упали — союзник поднимет вас за 4 с");
    hubUi.GuideTouch = UnityInput.HasTouch; hubUi.TouchDevice = UnityInput.HasTouch;
    string gbtn; string gs = hubUi.GuideTick(w, pr, p, out gbtn);
    if (gs != null && !(p.Down && !p.Dead)) { s.Sub = gs; s.SubGuide = true; }
    s.GuideBtn = gbtn;
    if (guideInfo != null) { s.MenuHeroes = guideInfo.Heroes; s.MenuPets = guideInfo.Pets; s.MenuQuests = guideInfo.Quests; s.MenuElements = guideInfo.Elements; s.Zpill = guideInfo.Zpill; }
    // союзники
    foreach (var h in w.Heroes) if (h.IsCompanion) s.Party.Add(new PartyMember { Name = h.Def.Name, Frac = Math.Max(0, h.Hp) / h.MaxHp, Down = h.Down, Portrait = PortraitOf(h.Sprite) });
    // навык, ульта, зелье, кувырок, смена оружия, заряд
    var sk = D.Skills[p.SkillId];
    s.HasSkill = sk != null; s.SkillIcon = UiIcons.Image(p.SkillId); s.SkillCdFrac = sk != null ? p.SkillCd / sk.Cd : 0; s.SkillSec = p.SkillCd > 0.4 ? Js.Str(Math.Ceiling(p.SkillCd)) : ""; s.SkillReady = sk != null && p.SkillCd <= 0;
    string uid = p.UltId ?? p.Def.Ult;
    s.UltIcon = UiIcons.Image(uid); s.UltCdFrac = p.UltCd / S.Ult.Cd; s.UltFill = p.Ult / World.ULT_MAX; s.UltSec = p.UltCd > 0 ? Js.Str(Math.Ceiling(p.UltCd)) : ""; s.UltReady = p.Ult >= World.ULT_MAX && p.UltCd <= 0;
    s.PotionCdFrac = p.PotionCd / 15; s.Potions = (int)(ProfileService.Count(pr, "potion_s") + ProfileService.Count(pr, "potion_l"));
    s.DodgeDim = p.Stamina < 25;
    var other = pr.Sets[1 - (int)pr.ActiveSet];
    var oinst = string.IsNullOrEmpty(other.Weapon) ? null : ProfileService.ItemByUid(pr, other.Weapon);
    s.NextWeaponIcon = oinst != null ? UiIcons.Image(oinst.Id) : null; s.SwapDim = oinst == null; s.SwapCdFrac = p.SwapT / S.SwapTime;
    s.WeaponIcon = UiIcons.Image(p.Weapon.Id);
    double CT = S.ChargeTime;
    s.ChargeFrac = p.ChargeT > 0.05 ? Math.Min(1, p.ChargeT / CT) : -1; s.ChargeFull = p.ChargeT >= CT * 0.98;
    // подсказка действия
    var it = w.InteractTarget;
    if (it != null && !w.EnemyInReach(p)) {
      if (it is Loot && ((Loot)it).Weapon) { var wd = D.Weapons[((Loot)it).Id]; s.Prompt = T("Взять: ") + wd.Name + " · " + D.Classes[wd.Cls].Name; s.UseIcon = UiIcons.Image(wd.Id); FloorWeaponStats(s, (Loot)it); }
      else if (it is Npc) { var n = (Npc)it; s.Prompt = n.Name + " — " + n.Role; }
      else if (it is Chest) s.Prompt = T("Открыть сундук");
      else if (it is Portal) s.Prompt = ((Portal)it).Label ?? T("Портал");
      else if (it is Prop) { var pp = (Prop)it; s.Prompt = (pp.Label ?? "") + (pp.Hold > 0 ? T(" (удерживайте)") : ""); s.HoldFrac = pp.Hold > 0 ? pp.HoldT / pp.Hold : 0; }
      else s.Prompt = T("Действие");
    }
    // босс
    if (boss != null) {
      s.BossName = boss.Name; s.BossFrac = Math.Max(0, boss.Hp / boss.MaxHp);
      string info = T("Стихия: ") + D.Elements[boss.El].Name;
      if (pr.Bestiary[boss.Type] > 0) {
        var weak = new List<string>(); foreach (var k in D.ElementWeakTo[boss.El]) weak.Add(D.Elements[k].Name);
        if (weak.Count > 0) info += T(" · слабость: ") + string.Join(", ", weak);
      } else info += T(" · слабость откроется после первого удара");
      if (boss.VulnTime > 0) info += T(" · УЯЗВИМ");
      if (boss.ShieldTime > 0) info += T(" · ЩИТ");
      s.BossInfo = info;
      if (boss.Dead) { boss = null; audio.Music(sceneMusic); }
    }
    // мини-карта — 8 раз в секунду
    miniT -= Time.unscaledDeltaTime;
    if (miniT <= 0) { miniT = renderer.FxLow ? 0.25 : 0.125; DrawMinimap(); }   // на «Экономии» и «Минимуме» — 4 раза в секунду
    s.Minimap = mini;
    return s;
  }

  static IImage PortraitOf(string sprite) { var f = Assets.Frame(sprite, "down"); return f != null ? f.Img : null; }

  // ---------- мини-карта ----------
  void BuildMinimap(World w) {
    var nav = w.Nav;
    miniBase = GfxHost.CreateCanvas(nav.W, nav.H);
    var g = miniBase.GetContext();
    var img = g.CreateImageData(nav.W, nav.H);
    for (int i = 0; i < nav.W * nav.H; i++) {
      bool on = nav.Walk[i] != 0;
      img.Data[i * 4] = (byte)(on ? 200 : 20); img.Data[i * 4 + 1] = (byte)(on ? 215 : 24); img.Data[i * 4 + 2] = (byte)(on ? 235 : 40); img.Data[i * 4 + 3] = (byte)(on ? 230 : 140);
    }
    g.PutImageData(img, 0, 0);
    if (mini == null) mini = GfxHost.CreateCanvas(220, 150);
  }
  void DrawMinimap() {
    var w = world; if (w == null || miniBase == null) return;
    var g = mini.GetContext(); int W = mini.Width, H = mini.Height; var nav = w.Nav;
    g.ClearRect(0, 0, W, H);
    g.ImageSmoothingEnabled = false;
    g.DrawImage(miniBase, 0, 0, W, H);
    double sx = W / nav.PxW, sy = H / nav.PxH;
    // туман данжа: неоткрытое закрыто, на карте — только то, что герой уже видел
    var dg = w.Dungeon; bool fog = dg != null && dg.Fog != null;
    if (fog) {
      var P = nav.Proc;
      if (miniFog == null || miniFogVer != dg.FogVer || miniFogDg != dg) {
        if (miniFog == null || miniFog.Width != P.Tw || miniFog.Height != P.Th) miniFog = GfxHost.CreateCanvas(P.Tw, P.Th);
        var fg = miniFog.GetContext(); var fi = fg.CreateImageData(P.Tw, P.Th);
        for (int i = 0; i < dg.Fog.Length; i++) if (dg.Fog[i] == 0) { fi.Data[i * 4] = 10; fi.Data[i * 4 + 1] = 8; fi.Data[i * 4 + 2] = 20; fi.Data[i * 4 + 3] = 255; }
        fg.PutImageData(fi, 0, 0);
        miniFogVer = dg.FogVer; miniFogDg = dg;
      }
      g.ImageSmoothingEnabled = true; g.DrawImage(miniFog, 0, 0, W, H); g.ImageSmoothingEnabled = false;
    }
    Func<double, double, bool> seen = (x, y) => !fog || dg.Seen(x, y);
    if (w.Dungeon != null) foreach (var r in w.Dungeon.All) {
      if (!seen(r.X, r.Y)) continue;
      g.StrokeStyle = r.Cleared ? "rgba(90,220,120,0.9)" : r.Boss ? "#ff5050" : "#ffd23f";
      g.LineWidth = r.Active ? 2.5 : 1.5;
      g.BeginPath(); g.Ellipse(r.X * sx, r.Y * sy, r.R * sx * 0.7, r.R * sy * 0.7, 0, 0, Math.PI * 2); g.Stroke();
    }
    foreach (var pt in w.Portals) { if (!seen(pt.X, pt.Y)) continue; g.FillStyle = "#5ad1ff"; g.FillRect(pt.X * sx - 3, pt.Y * sy - 3, 6, 6); }
    foreach (var n in w.Npcs) {
      if (!seen(n.X, n.Y)) continue;
      if (fog && !string.IsNullOrEmpty(n.Station)) {   // станция данжа (печь, автомат, статуя…) — жёлтый «!»
        g.Font = "bold 14px sans-serif"; g.TextAlign = "center"; g.TextBaseline = "middle"; g.LineWidth = 3; g.StrokeStyle = "#1a1228"; g.FillStyle = "#ffcf4a";
        g.StrokeText("!", n.X * sx, n.Y * sy); g.FillText("!", n.X * sx, n.Y * sy); continue;
      }
      g.FillStyle = n.Crystal ? "#5ad1ff" : "#ffe27a"; g.FillRect(n.X * sx - 2, n.Y * sy - 2, 4, 4);
    }
    foreach (var o in w.Props) { if (!seen(o.X, o.Y)) continue; g.FillStyle = "#ff9d3c"; g.FillRect(o.X * sx - 2, o.Y * sy - 2, 4, 4); }
    foreach (var c in w.Chests) if (!c.Opened && seen(c.X, c.Y)) { g.FillStyle = "#ffb13b"; g.FillRect(c.X * sx - 2, c.Y * sy - 2, 4, 4); }
    foreach (var e in w.Enemies) if (!e.Dead && seen(e.X, e.Y)) { g.FillStyle = e.IsBoss ? "#ff2020" : "#ff6b6b"; g.BeginPath(); g.Arc(e.X * sx, e.Y * sy, e.IsBoss ? 3.5 : 2, 0, Math.PI * 2); g.Fill(); }
    g.FillStyle = "#fff"; g.StrokeStyle = "#000";
    g.BeginPath(); g.Arc(w.Player.X * sx, w.Player.Y * sy, 3.5, 0, Math.PI * 2); g.Fill(); g.Stroke();
  }

  // свернули приложение: сохранить, звук на паузу, бой — на паузу
  void OnApplicationPause(bool paused) {
    if (game == null || shots != null) return;
    if (paused) { game.Save(); if (wallet != null) { cloud.Push(true, null); wallet.Sync(true); tm.Hide(); } audio.Suspend(); if (world != null && world.Kind == "dungeon" && win.Open == null) OpenPause(); }
    else { audio.Resume(); if (tm != null) tm.Show(); if (play != null) play.Sync(); }
  }
  void OnApplicationQuit() { if (game != null) game.Save(); }
}

}
