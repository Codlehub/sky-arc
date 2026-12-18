// Проверка HUD без игры: кадр с примерными значениями (бой, босс, подсказка, сообщение, баннер) сохраняется в PNG.
//   Unity.exe -batchmode -projectPath <проект> -executeMethod SkyArc.EditorTools.HudSelfTest.Run -skyarcOut <файл.png> -quit
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using SkyArc.Gfx;
using SkyArc.Ui;
using SkyArc.UnityRt;
using Canvas = SkyArc.Gfx.Canvas;

namespace SkyArc.EditorTools {

public static class HudSelfTest {
  static string Arg(string name) {
    var a = Environment.GetCommandLineArgs();
    for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
    return null;
  }

  [MenuItem("Sky Arc/Проверка HUD")]
  public static void Run() {
    string outPath = Arg("-skyarcOut") ?? Path.Combine(Application.dataPath, "..", "hud_selftest.png");
    try {
      UnityHost.InstallGfx();
      var c = GfxHost.CreateCanvas(1280, 720);
      var g = c.GetContext();
      var bg = g.CreateLinearGradient(0, 0, 0, 720); bg.AddColorStop(0, "#3e5966"); bg.AddColorStop(1, "#2b414c");
      g.FillStyle = bg; g.FillRect(0, 0, 1280, 720);
      var kit = new Kit();
      var hud = new Hud(kit);
      var s = new HudState {
        Scene = "dungeon", Hp = 92, MaxHp = 130, Armor = 34, MaxArmor = 50, Stamina = 63, XpFrac = 0.42, Level = 7, Name = "Ангел",
        Portrait = GfxHost.LoadImage("assets/sprites/hero_angel/down.png"), Coins = 1240, Zcoins = 35, Title = "2.3 · Лунная тропа",
        Sub = "Арена босса открыта", Progress = "3/5", Weather = "Лунный дождь", BossName = "Лунный рыцарь", BossFrac = 0.63,
        BossInfo = "Стихия: Тьма · слабость: Свет", SkillCdFrac = 0.4, SkillSec = "3", HasSkill = true, UltFill = 0.7, Potions = 2,
        PotionCdFrac = 0, ChargeFrac = 0.6, Prompt = "Открыть сундук",
      };
      s.WeaponIcon = GfxHost.LoadImage("assets/icons/art/w_ash_blades.webp");
      hud.Toast("Уровень 7! HP и сила выросли");
      hud.Banner("Лунный рыцарь", "Босс этажа", true);
      hud.Pickup(GfxHost.LoadImage("assets/icons/potion_s.png"), "Малое зелье ×2", "#ffffff", false);
      kit.Begin(g, 1280, 720, 1, 1);
      hud.Frame(s, 0.016);
      // ещё один кадр через секунду: сообщения и баннер успевают проявиться
      kit.Begin(g, 1280, 720, 1, 1);
      g.FillStyle = bg; g.FillRect(0, 0, 1280, 720);
      hud.Frame(s, 1.0);
      kit.End();
      GfxSelfTest.SavePng(c, outPath);
      GfxBatch.EndFrame();
      Debug.Log("HudSelfTest: сохранено " + outPath);
    } catch (Exception e) {
      Debug.LogError("HudSelfTest: " + e);
      if (Application.isBatchMode) EditorApplication.Exit(1);
    }
  }
}

}
