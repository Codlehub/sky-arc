// Запуск: dotnet run -c Release -- <tiles [номер сценария] | anim [N] | renderer [N] | all>
//   tiles — тайлы, иконки и картинки (Render/Tiles*.cs, UiIcons.cs, Assets.cs) против parity_render_tiles.json
//   renderer [N] — главный рендер и дополнения (Render/Renderer*.cs, RenderExtras*.cs): целые кадры игры против parity_render_main.json
using System;
using System.Text;

namespace SkyArc.RenderTests {

public static class Program {
  public static int Main(string[] args) {
    Console.OutputEncoding = new UTF8Encoding(false);
    string cmd = args.Length > 0 ? args[0] : "all";
    string arg = args.Length > 1 ? args[1] : null;
    switch (cmd) {
      case "tiles": return ParityRenderTiles.Run(arg);
      case "anim": return ParityRenderAnim.Run(arg);       // анимация существ и эффекты оружия (Anim*.cs, WeaponFX*.cs) против parity_render_anim.json
      case "renderer": return ParityRenderMain.Run(arg);   // главный рендер и дополнения (Renderer*.cs, RenderExtras*.cs) против parity_render_main.json
      case "all": {
        int fails = 0;
        foreach (var f in new Func<int>[] { () => ParityRenderTiles.Run(), () => ParityRenderAnim.Run(), () => ParityRenderMain.Run() }) fails += f() != 0 ? 1 : 0;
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
