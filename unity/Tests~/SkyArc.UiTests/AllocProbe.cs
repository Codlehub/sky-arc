// Замер мусора в кадре: бой уровня 1.1 (бот-союзник ведёт героя), сколько байт выделяет каждый кадр ход мира и отрисовка
// по частям (Renderer.Prof). Поверхность пустая (NullSurface) — выделения самого Unity сюда не входят.
//   dotnet run -c Release -- --alloc [кадров]
using System;
using System.Collections.Generic;
using System.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using SkyArc.Ui;

namespace SkyArc.UiTests {

public static class AllocProbe {
  static long Now() { return GC.GetAllocatedBytesForCurrentThread(); }

  public static int Run(int frames) {
    I18n.Lang = "ru";
    var src = new FileData();
    GfxHost.NewSurface = (w, h) => new NullSurface(w, h);
    GfxHost.LoadImage = (s) => new StubImage { Width = 64, Height = 64, Name = s };
    var D = DataLoader.Load(src);
    Assets.Init(D, src); UiIcons.Init(D);
    RenderEnv.Vw = 1280; RenderEnv.Vh = 720; RenderEnv.Dpr = 1;
    var game = new Game(D, new Mem(), new GameUi());
    game.Profile.Settings.DevMoney = false;
    var r = new Renderer(GfxHost.CreateCanvas());
    var parts = new Dictionary<string, long>();
    long mark = 0;
    Renderer.Prof = (name) => { long n = Now(); long v; parts.TryGetValue(name, out v); parts[name] = v + (n - mark); mark = n; };
    game.StartLevel("1.1");
    if (game.World != null) game.World.AutoChoice = true;
    long upd = 0, rend = 0, hudB = 0; int n0 = 0, gc0 = 0;
    var kit = new Kit(); var hud = new Hud(kit) { Touch = true }; var screen = GfxHost.CreateCanvas(1280, 720);
    for (int f = 0; f < frames + 120; f++) {
      var w = game.World;
      if (w == null || w.Kind != "dungeon") { game.StartLevel("1.1"); w = game.World; w.AutoChoice = true; }
      w.Paused = false; w.AutoChoice = true;
      var h = w.Player; GameInput inp;
      if (w.Enemies.Exists((e) => !e.Dead && e.SpawnT == 0)) inp = Companion.Think(w, h, 1.0 / 60);
      else { inp = new GameInput(); double dx, dy; if (w.Dungeon != null && w.Dungeon.ObjectiveDir(out dx, out dy)) { inp.MoveX = dx; inp.MoveY = dy; } }
      if (h.Hp < h.MaxHp * 0.5) h.Hp = h.MaxHp;   // замер боя, а не смерти
      bool count = f >= 120;   // первые 2 с — разогрев (загрузка, запекание)
      if (count && n0 == 0) { parts.Clear(); gc0 = GC.CollectionCount(0); }
      long a = Now();
      game.Update(1.0 / 60, inp);
      long b = Now();
      mark = b;
      r.Render(1.0 / 60);
      long c = Now();
      // HUD боя: состояние как у SkyArcGame.BuildHud (строки, иконки), касание джойстика
      var s = new HudState { Scene = "dungeon", Hp = h.Hp, MaxHp = h.MaxHp, Armor = h.Armor, MaxArmor = h.MaxArmor, Stamina = h.Stamina, Name = h.Def.Name, Coins = game.Profile.Coins,
        Title = "Сакуровые сады", Progress = Js.Str(w.Dungeon.Progress().Cleared) + "/" + Js.Str(w.Dungeon.Progress().Total), Weather = "Дождь", HasSkill = true,
        SkillIcon = UiIcons.Image(h.SkillId), UltIcon = UiIcons.Image(h.UltId ?? h.Def.Ult), WeaponIcon = UiIcons.Image(h.Weapon.Id), SkillSec = h.SkillCd > 0.4 ? Js.Str(Math.Ceiling(h.SkillCd)) : "", Potions = 2 };
      kit.Ptrs.Clear(); kit.Ptrs.Add(new Ptr { Id = 1, X = 200 + (f % 30), Y = 500, Held = true, Pressed = f % 120 == 0 });
      mark = Now();
      Hud.Prof = Renderer.Prof;
      kit.Begin(screen.GetContext(), 1280, 720, 1, 1.15); hud.Frame(s, 1.0 / 60); kit.End();
      long d = Now();
      if (count) { upd += b - a; rend += c - b; hudB += d - c; n0++; }
    }
    Console.WriteLine("кадров " + n0 + ", сборок мусора (.NET) " + (GC.CollectionCount(0) - gc0));
    Console.WriteLine(string.Format("байт на кадр: ход мира {0:0}, отрисовка {1:0}, HUD (с состоянием) {2:0}, всего {3:0} ({4:0.0} КБ/с при 60 к/с)", (double)upd / n0, (double)rend / n0, (double)hudB / n0, (double)(upd + rend + hudB) / n0, (upd + rend + hudB) / (double)n0 * 60 / 1024));
    foreach (var kv in parts.OrderByDescending((x) => x.Value)) Console.WriteLine(string.Format("   {0,-14} {1,8:0} байт/кадр", kv.Key, (double)kv.Value / n0));
    return 0;
  }
}

}
