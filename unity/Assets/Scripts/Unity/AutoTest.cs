// Автопроверка собранной игры: запуск с аргументом «-skyarcAutotest <папка>» проходит сценарий сам
// (заставка → лобби → кристалл → уровень 1.1 ботом → пауза) и сохраняет кадры в PNG, затем закрывает игру.
// Обычный запуск этот код не затрагивает.
using System;
using System.IO;
using UnityEngine;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Ui;

namespace SkyArc.UnityRt {

public sealed class AutoTest {
  readonly SkyArcGame g;
  readonly string dir;
  double t;
  int step;
  string pendingShot; double netT;
  FlowField flow;
  string[] panels; int pi;
  NavGrid flowNav;
  double botT;
  readonly System.Random rnd = new System.Random(7);
  readonly StreamWriter log;

  AutoTest(SkyArcGame game, string outDir) {
    g = game; dir = outDir;
    Directory.CreateDirectory(dir);
    log = new StreamWriter(Path.Combine(dir, "autotest.log"), false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
    Application.logMessageReceived += (msg, stack, type) => { if (type == LogType.Exception || type == LogType.Error) log.WriteLine("[ошибка] " + msg + "\n" + stack); };
    log.WriteLine("старт " + DateTime.Now + ", экран " + UnityEngine.Screen.width + "×" + UnityEngine.Screen.height);
  }

  // для снимков магазина (StoreShots): только бот и сохранение кадра
  public static AutoTest ForShots(SkyArcGame game, string outDir) { return new AutoTest(game, outDir); }
  public void Order(string name) { pendingShot = name; }
  public void BotStep() { Bot(); }
  public static AutoTest FromArgs(SkyArcGame game) {
    var a = Environment.GetCommandLineArgs();
    for (int i = 0; i < a.Length - 1; i++) if (a[i] == "-skyarcAutotest") return new AutoTest(game, a[i + 1]);
    return null;
  }

  void Shot(string name) { pendingShot = name; }
  void Log(string s) { log.WriteLine(t.ToString("0.0") + " с: " + s); }

  // Вызывается перед ходом мира: сценарий по времени.
  public void Tick(double dt) {
    t += dt;
    var game = g.GameRef;
    switch (step) {
      case 0: if (t > 1.0) { Shot("01_title"); step++; } break;
      case 1: if (t > 1.5) { g.PressPlay(); Log("лобби"); step++; } break;
      case 2: if (t > 3.5) { Shot("02_lobby"); step++; } break;
      case 3: if (t > 4.0) { g.OpenCrystalForTest(); Log("кристалл"); step++; } break;
      case 4: if (t > 5.0) { Shot("03_crystal"); step++; } break;
      case 5:
        if (t > 5.5) {
          g.Win.Open = null; g.Win.Modal = false;
          var err = game.StartLevel("1.1");
          if (game.World != null) game.World.AutoChoice = true;   // окно благословения не закрывает бой на снимках
          Log("уровень 1.1: " + (err ?? "вошли"));
          step++;
        }
        break;
      case 6: if (t > 8) { Shot("04_level_start"); step++; } break;
      default:
        if (step >= 7 && step < 20) {
          Bot();
          double at = 8 + (step - 6) * 8;   // кадры боя каждые 8 с
          if (t > at) { Shot("05_fight_" + (step - 6).ToString("00")); step++; }
          var w = game.World;
          if (w == null || w.Kind != "dungeon" || (w.Dungeon != null && w.Dungeon.Finished) || step >= 15) {
            g.BotInput = null;
            if (w != null && w.Dungeon != null) { var pg = w.Dungeon.Progress(); Log("бой окончен: комнат " + pg.Cleared + "/" + pg.Total + ", убито " + w.RunStats.Kills + ", монет " + w.RunStats.Coins); }
            step = 20;
          }
        } else if (step == 20) { g.OpenPauseForTest(); step++; }
        else if (step == 21) { Shot("06_pause"); step++; }
        else if (step == 22) { g.Win.Open = null; g.Win.Modal = false; panels = HubUi.AllPanels; pi = 0; step++; }
        else if (step == 23) {
          // окна хаба и данжа: каждое открыть и снять (окна станций сами входят в данж к своей станции)
          if (pi >= panels.Length) { if (g.Hub.Open != null) g.Hub.Close(); step = 24; break; }
          if (g.Hub.Open != null) g.Hub.Close();
          if (g.Win.Open != null) { g.Win.Open = null; g.Win.Modal = false; }
          bool ok = false;
          try { ok = g.Hub.OpenForTest(panels[pi]); } catch (Exception e) { Log("окно " + panels[pi] + ": исключение " + e.Message); }
          if (ok) { Shot("07_win_" + (pi + 1).ToString("00") + "_" + panels[pi]); } else Log("окно " + panels[pi] + " не открылось");
          pi++;
        }
        else if (step == 24) {
          // сеть: комната кооператива (WebSocket), таблица рекордов (GET), запрос облака (POST) — сервер из net.url
          netT = t; step++;
          g.NetForTest.Create("autotest", () => Log("сеть: комната не создана"));
          g.NetForTest.Top("daily", "autotest", 5, (rows) => Log("сеть: рекорды " + (rows != null ? "ответ, строк " + rows.Count : "нет ответа")));
          new UnityHttp(g).PostJson(g.NetForTest.Base() + "/api/cloud/load", "{\"id\":\"AAAAAAAAAA\",\"secret\":\"BBBBBBBBBBBBBB\",\"since\":0}", (code, text) => Log("сеть: облако ответило кодом " + code));
        }
        else if (step == 25) {
          if (!string.IsNullOrEmpty(g.NetForTest.Room)) { Log("сеть: комната " + g.NetForTest.Room); g.NetForTest.Leave(); step = 30; }
          else if (t - netT > 15) step = 30;
        }
        else if (step == 30) { Log("готово"); log.Close(); Application.Quit(); step++; }
        break;
    }
  }

  void Bot() {
    var w = g.GameRef.World;
    if (w == null || w.Dungeon == null) { g.BotInput = null; return; }
    var p = w.Player;
    if (p.Hp < p.MaxHp * 0.5) p.Hp = p.MaxHp;   // проверка отрисовки, а не выживания
    if (flow == null || flowNav != w.Nav) { flow = new FlowField(w.Nav, World.PLAYER_R); flowNav = w.Nav; }
    Body tgt = null;
    if (w.Dungeon.Active != null) foreach (var e in w.Enemies) { if (!e.Dead && e.SpawnT <= 0) { tgt = e; break; } }
    double dx = 0, dy = 0; bool has = false;
    if (tgt != null) {
      if ((botT -= 1.0 / 60) <= 0) { botT = 0.4; flow.Build(tgt.X, tgt.Y); }
      has = flow.Dir(p.X, p.Y, out dx, out dy);
      if (!has || U.Dist(p.X, p.Y, tgt.X, tgt.Y) < 30) { double a = Math.Atan2(tgt.Y - p.Y, tgt.X - p.X); dx = -Math.Sin(a); dy = Math.Cos(a); has = true; }
    } else has = w.Dungeon.Active == null && w.Dungeon.ObjectiveDir(out dx, out dy);
    g.BotInput = new GameInput { MoveX = has ? dx : 0, MoveY = has ? dy : 0, Attack = true, AttackPress = rnd.NextDouble() < 0.1, Dodge = rnd.NextDouble() < 0.01, Skill = rnd.NextDouble() < 0.02, Ult = true };
  }

  // После кадра: сохранить снимок экрана, если он заказан.
  public void AfterFrame() {
    if (pendingShot == null) return;
    var c = g.Screen;
    var d = c.GetContext().GetImageData(0, 0, c.Width, c.Height);
    var tex = new Texture2D(c.Width, c.Height, TextureFormat.RGBA32, false, true);
    var px = new Color32[c.Width * c.Height];
    for (int y = 0; y < c.Height; y++) for (int x = 0; x < c.Width; x++) {
      int o = (y * c.Width + x) * 4;
      px[(c.Height - 1 - y) * c.Width + x] = new Color32(d.Data[o], d.Data[o + 1], d.Data[o + 2], 255);
    }
    tex.SetPixels32(px); tex.Apply();
    File.WriteAllBytes(Path.Combine(dir, pendingShot + ".png"), tex.EncodeToPNG());
    UnityEngine.Object.Destroy(tex);
    Log("снимок " + pendingShot);
    pendingShot = null;
  }
}

}
