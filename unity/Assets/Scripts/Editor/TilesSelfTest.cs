// Проверка отрисовки карт в Unity: лобби и уровень этажа 2 (как в браузере), со стоячим декором, сохраняются в PNG.
//   Unity.exe -batchmode -projectPath <проект> -executeMethod SkyArc.EditorTools.TilesSelfTest.Run -skyarcOut <папка> -quit
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using SkyArc.UnityRt;
using Canvas = SkyArc.Gfx.Canvas;

namespace SkyArc.EditorTools {

public static class TilesSelfTest {
  static string Arg(string name) {
    var a = Environment.GetCommandLineArgs();
    for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
    return null;
  }

  [MenuItem("Sky Arc/Проверка отрисовки карт")]
  public static void Run() {
    string dir = Arg("-skyarcOut") ?? Path.Combine(Application.dataPath, "..");
    try {
      UnityHost.InstallGfx();
      var src = new UnityDataSource();
      var D = DataLoader.Load(src);
      ProfileService.Init(D);
      Assets.Init(D, src);
      UiIcons.Init(D);
      Save(new NavGrid(ProcGen.Lobby(new ProcLobbyOpts { Season = null, Town = true })), Tiles.LOBBY, Path.Combine(dir, "tiles_lobby.png"));
      Save(new NavGrid(ProcGen.Dungeon(new ProcDungeonOpts { Seed = 5, Combat = 4, Specials = new List<string> { "shop", "forge", "statue" }, Floor = 2, Level = "2.3" })), 2, Path.Combine(dir, "tiles_f2.png"));
      // иконки: процедурные и из файлов
      var ic = GfxHost.CreateCanvas(640, 80); var g = ic.GetContext();
      g.FillStyle = "#223044"; g.FillRect(0, 0, 640, 80);
      int x = 8;
      foreach (var id in new[] { "potion_s", "pet_food", "skill_token", "w_novice_sword", "a_leather", "pollen", "seed_moonflower", "i_rage" }) {
        var img = UiIcons.Image(id);
        if (img != null) g.DrawImage(img, x, 8, 64, 64);
        x += 78;
      }
      GfxSelfTest.SavePng(ic, Path.Combine(dir, "tiles_icons.png"));
      GfxBatch.EndFrame();
      Debug.Log("TilesSelfTest: сохранено в " + dir);
    } catch (Exception e) {
      Debug.LogError("TilesSelfTest: " + e);
      if (Application.isBatchMode) EditorApplication.Exit(1);
    }
  }

  static void Save(NavGrid nav, int key, string path) {
    var map = Tiles.Build(nav, key);
    var decor = Tiles.Decor(nav, key);
    var c = GfxHost.CreateCanvas(map.Width, map.Height);
    var g = c.GetContext();
    g.ImageSmoothingEnabled = false;
    g.DrawImage(map, 0, 0);
    // декор стоит в мировых координатах: карта в мире крупнее холста в nav.Scale раз (16 px холста = 32 мировых)
    double k = map.Width / nav.PxW;
    g.Scale(k, k);
    decor.Sort((a, b) => a.Y.CompareTo(b.Y));
    foreach (var d in decor) Tiles.DrawDecor(g, d, 0.5);
    GfxSelfTest.SavePng(c, path);
  }
}

}
