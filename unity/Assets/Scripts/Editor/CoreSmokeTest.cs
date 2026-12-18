// Проверка ядра внутри Unity: данные из Resources, лобби, вход в уровень 1.1 и бой ботом (без рендера и окон).
//   Unity.exe -batchmode -projectPath <проект> -executeMethod SkyArc.EditorTools.CoreSmokeTest.Run -quit
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using SkyArc.Core;

namespace SkyArc.EditorTools {

public static class CoreSmokeTest {
  sealed class MemStorage : IStorage {
    readonly Dictionary<string, string> s = new Dictionary<string, string>();
    public string Get(string k) { string v; return s.TryGetValue(k, out v) ? v : null; }
    public void Set(string k, string v) { s[k] = v; }
  }
  sealed class Ui : IGameUI {
    public int Events, Rewards, Scenes;
    public List<string> Log = new List<string>();
    public Game G;
    public void OnScene(string scene, World w) { Scenes++; Log.Add("сцена " + scene); }
    public void OnEvents(List<GameEvent> events) { Events += events.Count; }
    public void OpenPanel(string action, Body obj) { Log.Add("окно " + action); }
    public void ShowReward(GameEvent ev) { Rewards++; G.ClaimReward(ev, ev.Options[0]); }
    public void ShowDefeat(RunStats stats, LevelDef level, string mode) { }
    public void OnRunEnd(string reason, RunStats stats, LevelDef level, List<string> lost) { Log.Add("конец забега: " + reason); }
    public void ShowBlessing(GameEvent ev) { Modes.ApplyBlessing(G.World, ev.Blessings[0]); G.World.AwaitChoice = false; }
    public void Achievement(AchievementDef a) { }
    public void Banner(string text, string sub) { }
    public Enemy Boss { get; set; }
  }

  [MenuItem("Sky Arc/Проверка ядра")]
  public static void Run() {
    try {
      var t0 = DateTime.Now;
      var D = DataLoader.Load(new SkyArc.UnityRt.UnityDataSource());
      Debug.Log("CoreSmokeTest: данные загружены за " + (DateTime.Now - t0).TotalMilliseconds.ToString("0") + " мс: героев " + D.Heroes.Count + ", уровней " + D.LevelOrder.Count + ", карт " + D.Nav.Count + ", оружия " + D.Weapons.Count);
      var ui = new Ui();
      var game = new Game(D, new MemStorage(), ui);
      ui.G = game;
      game.StartHub();
      var w = game.World;
      Debug.Log("CoreSmokeTest: лобби — NPC " + w.Npcs.Count + ", герой " + w.Player.Def.Name);
      for (int i = 0; i < 60; i++) game.Update(1.0 / 30, new GameInput { MoveX = 0.3, MoveY = -1 });
      string err = game.StartLevel("1.1");
      if (err != null) throw new Exception("StartLevel: " + err);
      w = game.World;
      var rnd = new System.Random(7);
      int frames = 0, maxEnemies = 0;
      var flow = new FlowField(w.Nav, World.PLAYER_R);
      double botT = 0;
      for (; frames < 30 * 240 && game.World == w && !w.Dungeon.Finished; frames++) {
        var p = w.Player; p.Hp = p.MaxHp;
        double mx = 0, my = 0;
        Body tgt = null;
        if (w.Dungeon.Active != null) foreach (var e in w.Enemies) { if (!e.Dead && e.SpawnT <= 0) { tgt = e; break; } }
        double dx = 0, dy = 0; bool has = false;
        if (tgt != null) {
          if ((botT -= 1.0 / 30) <= 0) { botT = 0.4; flow.Build(tgt.X, tgt.Y); }
          has = flow.Dir(p.X, p.Y, out dx, out dy);
          if (!has || U.Dist(p.X, p.Y, tgt.X, tgt.Y) < 30) { double a = Math.Atan2(tgt.Y - p.Y, tgt.X - p.X); dx = -Math.Sin(a); dy = Math.Cos(a); has = true; }
        } else has = w.Dungeon.Active == null && w.Dungeon.ObjectiveDir(out dx, out dy);
        if (has) { mx = dx; my = dy; }
        var inp = new GameInput { MoveX = mx, MoveY = my, Attack = true, AttackPress = rnd.NextDouble() < 0.2, Dodge = rnd.NextDouble() < 0.01, Skill = rnd.NextDouble() < 0.02, Ult = true };
        game.Update(1.0 / 30, inp);
        int alive = 0; foreach (var e in w.Enemies) if (!e.Dead) alive++;
        maxEnemies = Math.Max(maxEnemies, alive);
      }
      var pg = w.Dungeon.Progress();
      Debug.Log("CoreSmokeTest: уровень 1.1 — кадров " + frames + " (" + (frames / 30) + " с игры), комнат " + pg.Cleared + "/" + pg.Total + ", пройден " + w.Dungeon.Finished +
        ", убито " + w.RunStats.Kills + ", монет за забег " + w.RunStats.Coins + ", врагов одновременно до " + maxEnemies + ", событий " + ui.Events + ", наград " + ui.Rewards + ", время " + (DateTime.Now - t0).TotalSeconds.ToString("0.0") + " с");
      foreach (var l in ui.Log) Debug.Log("CoreSmokeTest: " + l);
      if (w.RunStats.Kills <= 0) throw new Exception("бот никого не убил — ядро в Unity ведёт себя не так, как в тестах");
    } catch (Exception e) {
      Debug.LogError("CoreSmokeTest: " + e);
      if (Application.isBatchMode) EditorApplication.Exit(1);
    }
  }
}

}
