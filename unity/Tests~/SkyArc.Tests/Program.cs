// Запуск: dotnet run -c Release -- <sim [levelId… | --bosses] | modes | arena | walk [map…] | parity | profile | procgen | flow | world | creatures | save | coop [memory|parity|live] | all>
// parity — общий эталон parity_expected.json (parity_gen.js), в том числе прогон кадров целых забегов; TRACE=<часть имени> — только эти прогоны.
// Переменная окружения PARTY=4 — прогон sim с пати из 5 героев (как tools/sim_test.js).
using System;
using System.Linq;
using System.Text;

namespace SkyArc.Tests {

public static class Program {
  // Пати из 5 героев на той же выборке, что в JS.
  static int PartySample() {
    string old = Environment.GetEnvironmentVariable("PARTY");
    Environment.SetEnvironmentVariable("PARTY", "4");
    int r = SimTest.Run(new[] { "1.1", "2.3", "3.4", "4.2", "5.4" });
    Environment.SetEnvironmentVariable("PARTY", old);
    return r;
  }

  public static int Main(string[] args) {
    Console.OutputEncoding = new UTF8Encoding(false);
    string cmd = args.Length > 0 ? args[0] : "all";
    var rest = args.Skip(1).ToArray();
    switch (cmd) {
      case "sim": return SimTest.Run(rest);
      case "modes": return ModesTest.Run();
      case "arena": return ArenaTest.Run();
      case "walk": return WalkTest.Run(rest);
      case "parity": return ParityTest.Run();       // ГСЧ, бой, профиль, карты, перевод, прогон кадров забегов против parity_expected.json
      case "procgen": return ParityProcgen.Run();
      case "coop": return CoopTest.Run(rest);       // кооператив: в памяти, против JS, через настоящий сервер (нужен node)
      case "wallet": return WalletLive.Run(rest);    // общий zCoin против сервера (запускает tools/wallet_test.js)
      case "online": return OnlineLive.Run(rest);    // облако, вход, аналитика, покупки (запускает tools/unity_online_test.js)
      case "profile": return ParityProfile.Run();   // данные и профиль против parity_profile.json (parity_profile_gen.js)
      case "flow": return ParityFlow.Run();         // ход игры (Dungeon, Stations, Game, Quests, Guide) против parity_flow.json
      case "world": return ParityWorld.Run();       // мир (World, Combat, Env) против parity_world.json
      case "save": return SaveTest.Run();         // сохранения и награды (как tools/save_test.js)
      case "creatures": return ParityCreatures.Run(); // враги, боссы, стражи, режимы против parity_creatures.json
      case "all": {
        int fails = 0;
        foreach (var f in new Func<int>[] { SaveTest.Run, ParityTest.Run, ParityProfile.Run, ParityProcgen.Run, ParityFlow.Run, ParityWorld.Run, ParityCreatures.Run, () => WalkTest.Run(new string[0]), ModesTest.Run, ArenaTest.Run, () => SimTest.Run(new string[0]), () => SimTest.Run(new[] { "--bosses" }), PartySample }) fails += f() != 0 ? 1 : 0;
        Console.WriteLine(fails != 0 ? "Наборов с ошибками: " + fails : "Все наборы пройдены");
        return fails != 0 ? 1 : 0;
      }
      default:
        Console.WriteLine("Неизвестная команда: " + cmd);
        return 2;
    }
  }
}

}
