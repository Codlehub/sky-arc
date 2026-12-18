// Снимки для страницы магазина: «-skyarcShots <папка> [-skyarcLang en]» — игра сама заходит в нужные места и сохраняет кадры.
// Профиль временный, сохранение игрока не трогается. Обычный запуск этот код не затрагивает.
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using SkyArc.Core;

namespace SkyArc.UnityRt {

public sealed class StoreShots {
  public static string Lang;                    // язык снимков; null — обычный выбор
  readonly SkyArcGame g; readonly string dir; readonly AutoTest shot;
  readonly StreamWriter log;
  double t, wait; int step;
  readonly List<Action> steps = new List<Action>();

  // размер экрана считается раньше сцены
  [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
  static void Early() { if (Array.IndexOf(Environment.GetCommandLineArgs(), "-skyarcShots") >= 0) SkyArcView.ForceScale = 2; }
  public static StoreShots FromArgs(SkyArcGame game) {
    var a = Environment.GetCommandLineArgs(); string d = null;
    for (int i = 0; i < a.Length - 1; i++) { if (a[i] == "-skyarcShots") d = a[i + 1]; if (a[i] == "-skyarcLang") Lang = a[i + 1]; }
    if (d == null) { Lang = null; return null; }
    UnityInput.HasTouch = true;
    return new StoreShots(game, d);
  }
  StoreShots(SkyArcGame game, string outDir) {
    g = game; dir = outDir; Directory.CreateDirectory(dir);
    shot = AutoTest.ForShots(game, dir);
    log = new StreamWriter(Path.Combine(dir, "shots.log"), false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
    Add(0.5, Profile);
    Add(2.5, () => Shot("0_title"));
    Add(0.4, () => g.PressPlay());
    Add(8.0, () => Shot("2_lobby"));
    Fight("1.4", "1_fight_sakura", "hunter"); Fight("2.2", "2_fight_moon", "hunter"); Fight("4.2", "5_fight_ash", "golem"); Boss("2.5", "3_boss_moon", "fox"); Fight("3.2", "4_fight_storm", "witch"); Boss("4.5", "5_boss_ash", "griffin"); Boss("5.5", "6_boss_star", "hunter"); Fight("5.2", "7_fight_star", "medusa");
    Add(0.3, () => Hub());
    Add(0.5, () => g.GameRef.GoScene("town")); Add(1, () => { var w = g.GameRef.World; w.Player.X = 1913; w.Player.Y = 1420; }); Add(4, () => Shot("12_town"));
    Panel("hero", "8_hero"); Panel("chests", "9_chests"); Panel("wardrobe", "10_wardrobe"); Panel("pets", "11_pets");
    Add(1, () => { log.WriteLine("готово"); log.Close(); Application.Quit(); });
  }
  void Add(double pause, Action a) { steps.Add(() => { wait = pause; }); steps.Add(a); }
  void Shot(string name) { shot.Order(name); log.WriteLine(t.ToString("0.0") + " " + name); }

  void Profile() {
    var game = g.GameRef; game.SaveBlocked = true;
    var p = ProfileService.Fresh();
    foreach (var l in game.D.LevelOrder) p.Cleared[l] = new ClearedData { Count = 1, Best = 100 };
    foreach (var id in game.D.HeroOrder) { if (!p.OwnedHeroes.Contains(id)) p.OwnedHeroes.Add(id); p.HeroProg[id] = new HeroProgress { Level = 24, Xp = 0 }; }
    foreach (var id in new[] { "aurora", "phoenix" }) p.Skins.Owned.Add(id);
    foreach (var kv in game.D.Sys.Skins) if (!string.IsNullOrEmpty(kv.Value.Sprite)) { p.Skins.Owned.Add(kv.Key); if (kv.Value.Hero == "fox" || kv.Value.Hero == "griffin" || kv.Value.Hero == "witch") p.Skins.Hero[kv.Value.Hero] = kv.Key; }
    foreach (var id in game.D.Sys.Pets.Keys) ProfileService.GrantPet(p, id);
    p.ActivePet = "dragon"; p.Coins = 18450; p.Zcoin = 640; p.Stats.Runs = 30;
    game.Profile = p;
  }
  void Hub() { g.BotInput = null; g.GameRef.Profile.RunBackup = null; g.GameRef.StartHub(); }
  void Enter(string level, string hero) {
    var game = g.GameRef; var p = game.Profile;
    g.BotInput = null; p.RunBackup = null;
    if (game.D.Heroes[hero] != null) {
      p.ActiveHero = hero;
      var d = game.D.Weapons[game.D.Heroes[hero].StartWeapon]; string best = game.D.Heroes[hero].StartWeapon;
      foreach (var id in game.D.Weapons.Keys) { var w = game.D.Weapons[id]; if (w.Cls == d.Cls && w.Floor <= game.D.Levels[level].Floor && w.Atk > game.D.Weapons[best].Atk) best = id; }
      var inst = ProfileService.AddInstance(p, best); ProfileService.SetWeapon(p, 0, inst.Uid); p.ActiveSet = 0;
    }
    string err = game.StartLevel(level);
    log.WriteLine(level + " " + hero + ": " + (err ?? "вошли"));
  }
  void Go(Room r) {
    var w = g.GameRef.World; if (w == null || w.Dungeon == null) return;
    var q = w.Nav.SafeDrop(r.X, r.Y + 40, 12);
    foreach (var h in w.Heroes) { h.X = q[0]; h.Y = q[1]; }
  }
  void Fight(string level, string name, string hero) {
    Add(0.3, () => Enter(level, hero));
    Add(1.2, () => { var w = g.GameRef.World; if (w != null && w.Dungeon != null) Go(w.Dungeon.Rooms.Find((r) => !r.Free && !r.Cleared) ?? w.Dungeon.Rooms[0]); });
    for (int i = 0; i < 4; i++) { string n = name + "_" + i; Add(i == 0 ? 3.0 : 1.6, () => Shot(n)); }
    Add(0.4, Hub);
  }
  void Boss(string level, string name, string hero) {
    Add(0.3, () => Enter(level, hero));
    Add(1.2, () => {
      var w = g.GameRef.World; if (w == null || w.Dungeon == null) return;
      foreach (var r in w.Dungeon.Rooms) r.Cleared = true;
      Go(w.Dungeon.BossRoom);
    });
    for (int i = 0; i < 7; i++) {
      string n = name + "_" + i; int k = i;
      // герой — в стороне от босса, чтобы в кадре были видны оба
      Add(i == 0 ? 3.6 : 1.5, () => {
        var w = g.GameRef.World; if (w == null) return;
        var b = w.Enemies.Find((e) => e.IsBoss && !e.Dead); if (b == null) return;
        var q = w.Nav.SafeDrop(b.X + (k % 2 == 0 ? -105 : 105), b.Y + 80, 12); w.Player.X = q[0]; w.Player.Y = q[1];
      });
      Add(0.12, () => Shot(n));
    }
    Add(0.4, Hub);
  }
  void Panel(string panel, string name) {
    Add(0.5, () => { if (g.Hub.Open != null) g.Hub.Close(); g.GameRef.Profile.ActiveHero = "hunter"; g.Hub.OpenPanel(panel, null); });
    Add(1.0, () => Shot(name));
  }

  public void Tick(double dt) {
    UnityInput.HasTouch = true;
    t += dt;
    var w = g.GameRef.World;
    if (w != null && w.Kind == "dungeon") shot.BotStep();
    if (wait > 0) { wait -= dt; return; }
    if (step >= steps.Count) return;
    try { steps[step++](); } catch (Exception e) { log.WriteLine("исключение: " + e); }
  }
  public void AfterFrame() { shot.AfterFrame(); }
}

}
