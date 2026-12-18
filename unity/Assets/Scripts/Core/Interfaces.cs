// Точки соединения ядра с платформой: хранилище, UI, источник JSON-данных, кооператив.
using System.Collections.Generic;

namespace SkyArc.Core {

// Хранилище строк по ключу (PlayerPrefs/файл в Unity). Нет значения — null.
public interface IStorage {
  string Get(string key);
  void Set(string key, string value);
}

// Источник текста data/*.json. В Unity — содержимое TextAsset; пути без хард-кода абсолютных каталогов.
// path — относительный, например "heroes.json", "nav/hub.json", "i18n/en.json". Нет файла — null.
public interface IDataSource {
  string ReadText(string path);
  // Имена файлов карт без расширения (содержимое data/nav). Порядок не важен: загрузчик сортирует их сам.
  IEnumerable<string> ListNavMaps();
}

// То, что ядро (game.js) вызывает у интерфейса: те же методы, что заглушка UI в tools/sim_test.js и tools/modes_test.js.
public interface IGameUI {
  void OnScene(string scene, World w);
  void OnEvents(List<GameEvent> events);
  void OpenPanel(string action, Body obj);
  void ShowReward(GameEvent ev);
  void OnRunEnd(string reason, RunStats stats, LevelDef level, List<string> lost);
  void ShowBlessing(GameEvent ev);
  // ui.achievement(a): получено достижение (награда уже выдана). В JS метод необязательный — пустая реализация допустима.
  void Achievement(AchievementDef a);
  // ui.banner(text, sub): крупная надпись поверх сцены (итог кооп-забега). В JS метод необязательный.
  void Banner(string text, string sub);
  // ui.boss: босс, чья полоса здоровья показана; ядро только сбрасывает его (гость кооператива входит в данж).
  Enemy Boss { get; set; }
}

// Кооператив (SA.Coop, src/core/coop.js): что от него нужно ядру (game.coop, world.coopHost). Реализация — CoopSession (Coop.cs);
// в одиночной игре Game.Coop == null.
// remoteInput(h) (ввод героя гостя у хозяина) — из ICoopRemote части C (World.cs): world.js берёт его у world.coopHost.
public interface ICoop : ICoopRemote {
  string Role { get; }      // "host" | "guest"
  bool InRun { get; }
  void OnHostWorld(World w, LevelDef level, EnterOpts o);
  void Leave();
  void HostEnd(string reason, World w);
  List<GameEvent> GuestTick(World w, double dt, GameInput input);
  void IdleTick(double dt);
  void HostTick(World w, double dt);
}

}
