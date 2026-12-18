// Окружение тестов: данные из папки data/ проекта, хранилище в памяти, заглушка UI.
using System;
using System.Collections.Generic;
using System.IO;
using SkyArc.Core;

namespace SkyArc.Tests {

// Ищет корень проекта вверх от папки сборки: нет абсолютных путей.
public sealed class FileDataSource : IDataSource {
  public readonly string DataDir;
  public FileDataSource() {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, "data", "heroes.json"))) d = d.Parent;
    if (d == null) throw new Exception("Не найдена папка data/ проекта");
    DataDir = Path.Combine(d.FullName, "data");
  }
  public string ReadText(string path) {
    string p = Path.Combine(DataDir, path.Replace('/', Path.DirectorySeparatorChar));
    return File.Exists(p) ? File.ReadAllText(p, System.Text.Encoding.UTF8) : null;
  }
  public IEnumerable<string> ListNavMaps() {
    foreach (var f in Directory.GetFiles(Path.Combine(DataDir, "nav"), "*.json")) yield return Path.GetFileNameWithoutExtension(f);
  }
}

public sealed class MemoryStorage : IStorage {
  public readonly Dictionary<string, string> Store = new Dictionary<string, string>();
  public string Get(string key) { string v; return Store.TryGetValue(key, out v) && !string.IsNullOrEmpty(v) ? v : null; }
  public void Set(string key, string value) { Store[key] = value; }
}

public sealed class StubUi : IGameUI {
  public readonly List<GameEvent> Events = new List<GameEvent>();
  public void OnScene(string scene, World w) { }
  public void OnEvents(List<GameEvent> events) { Events.AddRange(events); }
  public void OpenPanel(string action, Body obj) { }
  public void ShowReward(GameEvent ev) { }
  public void OnRunEnd(string reason, RunStats stats, LevelDef level, List<string> lost) { }
  public void ShowBlessing(GameEvent ev) { }
  public readonly List<AchievementDef> Achievements = new List<AchievementDef>();
  public void Achievement(AchievementDef a) { Achievements.Add(a); }
  public void Banner(string text, string sub) { }
  public Enemy Boss { get; set; }
}

public static class TestUtil {
  public static GameData LoadData() {
    I18n.Lang = "ru";
    return DataLoader.Load(new FileDataSource());
  }
  public static string FirstLines(Exception e, int n) {
    var lines = e.ToString().Split('\n');
    return string.Join(" | ", lines, 0, Math.Min(n, lines.Length)).Replace("\r", "");
  }
  public static string Fmt(double v) { return Math.Round(v).ToString(System.Globalization.CultureInfo.InvariantCulture); }
}

public sealed class Checker {
  public int Fails;
  public int Total;
  public void Check(string name, bool ok, string extra = null) {
    Total++;
    Console.WriteLine((ok ? "OK   " : "FAIL ") + name + (!string.IsNullOrEmpty(extra) ? " — " + extra : ""));
    if (!ok) Fails++;
  }
}

}
