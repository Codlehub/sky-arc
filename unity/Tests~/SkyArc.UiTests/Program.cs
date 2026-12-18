// Автомат для окон: открывает каждое окно в хабе или данже, рисует кадр в пустую поверхность, нажимает подряд все кнопки
// (по нескольку кругов, с прокруткой) и следит, чтобы не было исключений. Печатает сообщения окон и итог.
//   dotnet run -c Release -- [имя_окна …]     без аргументов — все окна
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using SkyArc.Ui;

namespace SkyArc.UiTests {

sealed class FileData : IDataSource {
  readonly string dir;
  public FileData() {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "heroes.json"))) d = d.Parent;
    if (d == null) throw new Exception("Не найдена папка data/ проекта");
    dir = Path.Combine(d.FullName, "data"); Root = d.FullName;
  }
  public readonly string Root;
  public string ReadText(string path) { string p = Path.Combine(dir, path.Replace('/', Path.DirectorySeparatorChar)); return File.Exists(p) ? File.ReadAllText(p, Encoding.UTF8) : null; }
  public IEnumerable<string> ListNavMaps() { foreach (var f in Directory.GetFiles(Path.Combine(dir, "nav"), "*.json")) yield return Path.GetFileNameWithoutExtension(f); }
}
sealed class Mem : IStorage {
  readonly Dictionary<string, string> s = new Dictionary<string, string>();
  public string Get(string k) { string v; return s.TryGetValue(k, out v) ? v : null; }
  public void Set(string k, string v) { s[k] = v; }
}
sealed class StubImage : IImage { public int Width { get; set; } public int Height { get; set; } public string Name { get; set; } }

// UI ядра: окна NPC открываются в HubUi (как в игре).
sealed class GameUi : IGameUI {
  public HubUi Hub; public List<string> Log = new List<string>();
  public void OnScene(string scene, World w) { }
  public void OnEvents(List<GameEvent> events) { }
  public void OpenPanel(string action, Body obj) { if (Hub != null && !Hub.OpenPanel(action, obj)) Log.Add("нет окна: " + action); }
  public void ShowReward(GameEvent ev) { }
  public void OnRunEnd(string reason, RunStats stats, LevelDef level, List<string> lost) { }
  public void ShowBlessing(GameEvent ev) { }
  public void Achievement(AchievementDef a) { }
  public void Banner(string text, string sub) { }
  public Enemy Boss { get; set; }
}

public static class Program {
  static Kit kit; static HubUi hub; static Windows win; static Canvas screen; static Game game;
  static readonly List<string> toasts = new List<string>();
  static int frames, clicks;

  static void Frame(List<Ptr> ptrs) {
    var g = screen.GetContext();
    kit.Ptrs.Clear(); if (ptrs != null) kit.Ptrs.AddRange(ptrs);
    kit.Clickables = new List<KeyValuePair<string, Box>>();
    kit.Begin(g, 1280, 720, 1, 1);
    if (hub.Open != null) hub.Frame(); else if (win.Open != null) win.Frame();
    kit.End();
    frames++;
  }
  static void Click(double x, double y) {
    Frame(new List<Ptr> { new Ptr { Id = 1, X = x, Y = y, Pressed = true, Held = true } });
    Frame(new List<Ptr> { new Ptr { Id = 1, X = x, Y = y, Released = true } });
    clicks++;
  }

  static bool IsTab(string k) { return k.Contains(":~"); }
  static bool Skip(string k) { return k.StartsWith("_x_") || k == "_shade" || k.StartsWith("_panel") || k.StartsWith("_scroll"); }
  // Обход окна: нажать все кнопки текущего вида, затем каждую ещё не посещённую вкладку и снова всё в ней (до 3 уровней).
  static void Visit(string name, int depth, HashSet<string> seenTabs) {
    if (hub.Open == null && win.Open == null && !hub.OpenForTest(name)) return;
    // страницы: кнопки видимой части, затем прокрутка вниз, пока появляются новые
    var done = new HashSet<string>();
    var tabs = new List<string>();
    for (int page = 0; page < 12; page++) {
      if (hub.Open == null && win.Open == null && !hub.OpenForTest(name)) return;
      Frame(null);
      foreach (var c in kit.Clickables) if (IsTab(c.Key) && !tabs.Contains(c.Key)) tabs.Add(c.Key);
      var buttons = kit.Clickables.Where((c) => !Skip(c.Key) && !IsTab(c.Key) && !done.Contains(c.Key)).Select((c) => c.Key).Distinct().Take(60).ToList();
      if (buttons.Count == 0 && page > 0) break;
      foreach (var key in buttons) {
        done.Add(key);
        if (hub.Open == null && win.Open == null) hub.OpenForTest(name);
        Frame(null);
        var cur = kit.Clickables.FirstOrDefault((x) => x.Key == key);
        if (cur.Key == null) continue;
        Click(cur.Value.Cx, cur.Value.Cy);
        if (win.Open == "ask") { Frame(null); var no = kit.Clickables.FirstOrDefault((x) => x.Key == "ask_no"); if (no.Key != null) Click(no.Value.Cx, no.Value.Cy); }
      }
      kit.Wheel = 500; kit.MouseX = 640; kit.MouseY = 360; Frame(null);
    }
    if (depth >= 3) return;
    foreach (var t in tabs) {
      if (!seenTabs.Add(t)) continue;
      if (hub.Open == null && win.Open == null) hub.OpenForTest(name);
      // вкладки — вверху окна: прокрутить в начало (прокрутка применяется в Panel.End, поэтому два кадра)
      kit.Wheel = -100000; kit.MouseX = 640; kit.MouseY = 360; Frame(null); Frame(null);
      var cur = kit.Clickables.FirstOrDefault((x) => x.Key == t);
      if (cur.Key == null) continue;
      Click(cur.Value.Cx, cur.Value.Cy);
      Visit(name, depth + 1, seenTabs);
    }
  }

  public static int Main(string[] args) {
    if (args.Length > 0 && args[0] == "--checks1") return ChecksGroup1.Run();
    if (args.Length > 0 && args[0] == "--checks2") return ChecksGroup2.Run();
    if (args.Length > 0 && args[0] == "--checks3") return ChecksGroup3.Run();
    if (args.Length > 0 && args[0] == "--checks4") { Console.OutputEncoding = new UTF8Encoding(false); return ChecksGroup4.Run(); }
    if (args.Length > 0 && args[0] == "--checks5") return ChecksGroup5.Run();
    if (args.Length > 0 && args[0] == "--alloc") { Console.OutputEncoding = new UTF8Encoding(false); return AllocProbe.Run(args.Length > 1 ? int.Parse(args[1]) : 1800); }
    Console.OutputEncoding = new UTF8Encoding(false);
    I18n.Lang = "ru";
    var src = new FileData();
    GfxHost.NewSurface = (w, h) => new NullSurface(w, h);
    GfxHost.LoadImage = (s) => new StubImage { Width = 32, Height = 32, Name = s };
    var D = DataLoader.Load(src);
    Assets.Init(D, src); UiIcons.Init(D);
    kit = new Kit();
    screen = GfxHost.CreateCanvas(1280, 720);
    var ui = new GameUi();
    game = new Game(D, new Mem(), ui);
    win = new Windows(kit);
    hub = new HubUi(kit) { Game = game, D = D, Win = win, Toast = (t) => toasts.Add(t), Sound = (n) => { } };
    ui.Hub = hub;
    // все уровни открыты, деньги не кончаются — доступны все кнопки
    game.Profile.Settings.DevMoney = true; game.Profile.Settings.DevUnlock = true;
    foreach (var l in D.LevelOrder) game.Profile.Cleared[l] = new ClearedData { Count = 1, Best = 60 };
    game.StartHub();

    var names = args.Length > 0 ? args : HubUi.AllPanels;
    int fails = 0;
    var rnd = new Random(5);
    foreach (var name in names) {
      int before = clicks; toasts.Clear();
      try {
        // окна станций данжа открываются в данже у станции, остальные — в хабе
        if (!hub.OpenForTest(name)) { Console.WriteLine("ПРОПУСК " + name + " — окно не открылось (нет NPC/станции)"); continue; }
        Visit(name, 0, new HashSet<string>());
        Console.WriteLine("OK   " + name + ": нажатий " + (clicks - before) + ", сообщений " + toasts.Count + (toasts.Count > 0 ? " (" + string.Join(" | ", toasts.Distinct().Take(6)) + ")" : ""));
      } catch (Exception e) {
        fails++;
        Console.WriteLine("FAIL " + name + ": " + e.GetType().Name + ": " + e.Message + "\n" + string.Join("\n", e.StackTrace.Split('\n').Take(6)));
      }
      if (hub.Open != null) hub.Close();
      if (win.Open != null) win.Open = null;
    }
    foreach (var l in ui.Log.Distinct()) Console.WriteLine("  " + l);
    Console.WriteLine((fails == 0 ? "Все окна работают" : "Окон с ошибками: " + fails) + " — окон " + names.Length + ", кадров " + frames + ", нажатий " + clicks);
    return fails == 0 ? 0 : 1;
  }
}

}
