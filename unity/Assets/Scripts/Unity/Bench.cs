// Замер скорости собранной игры: запуск с аргументом «-skyarcBench <папка>» проходит лобби, город и уровень 1.1 ботом
// и пишет в bench.log среднее время кадра по частям (мир, интерфейс, ход игры, вывод) и число сборок мусора.
// Обычный запуск этот код не затрагивает.
using System;
using System.Diagnostics;
using System.IO;
using UnityEngine;

namespace SkyArc.UnityRt {

public sealed class Bench {
  // опыт в замере: бой без интерфейса и бой без отрисовки мира — что даст больше всего, если это облегчить
  public static bool SkipHud, SkipWorld;
  readonly SkyArcGame g;
  readonly StreamWriter log;
  readonly AutoTest bot;
  double t; int step;
  string phase;
  // накопители фазы: мс по частям, число кадров
  double render, ui, update, present, frame, maxFrame; int frames, gc0, spikes; long mem0;
  // время по FrameTimingManager (нужно enableFrameTimingStats в сборке): основной поток, поток отрисовки, видеочип; 0 — нет данных
  double tMain, tRender, tGpu; int tN;
  readonly FrameTiming[] ft = new FrameTiming[1];
  readonly Stopwatch sw = new Stopwatch();

  Bench(SkyArcGame game, string dir) {
    g = game;
    Directory.CreateDirectory(dir);
    log = new StreamWriter(Path.Combine(dir, "bench.log"), false, new System.Text.UTF8Encoding(false)) { AutoFlush = true };
    log.WriteLine(string.Format("запуск до замера: {0:0.00} с с начала работы приложения", Time.realtimeSinceStartup));
    log.WriteLine("экран " + Screen.width + "×" + Screen.height + ", холст " + game.Screen.Width + "×" + game.Screen.Height + ", " + SystemInfo.graphicsDeviceName);
    bot = AutoTest.ForShots(game, dir);
    QualitySettings.vSyncCount = 0;
    SkyArc.Render.Renderer.Prof = Part;
  }
  public static Bench FromArgs(SkyArcGame game) {
    var a = Environment.GetCommandLineArgs();
    for (int i = 0; i < a.Length - 1; i++) if (a[i] == "-skyarcBench") return new Bench(game, a[i + 1]);
    return null;
  }

  // части кадра: Mark(0) — начало, дальше после каждой части
  double last;
  public void Begin() { sw.Restart(); last = 0; }
  // части мира (Renderer.Prof)
  readonly System.Collections.Generic.Dictionary<string, double> parts = new System.Collections.Generic.Dictionary<string, double>();
  void Part(string name) {
    double now = sw.Elapsed.TotalMilliseconds, d = now - last; last = now;
    if (phase == null) return;
    double v; parts.TryGetValue(name, out v); parts[name] = v + d; render += d;
  }
  public void Mark(int part) {
    double now = sw.Elapsed.TotalMilliseconds, d = now - last; last = now;
    if (phase == null) return;
    if (part == 1) { render += d; double v; parts.TryGetValue("подписи", out v); parts["подписи"] = v + d; } else if (part == 2) ui += d; else if (part == 3) update += d; else if (part == 4) present += d;
  }

  void Start(string name) { parts.Clear(); bakes0 = SkyArc.Render.Anim.BakeCount; rts0 = UnitySurface.Created; draws0 = GfxBatch.Draws; sten0 = GfxBatch.Stencils; sw0 = GfxBatch.Switches; phase = name; render = ui = update = present = frame = maxFrame = 0; frames = spikes = 0; tMain = tRender = tGpu = 0; tN = 0; gc0 = GC.CollectionCount(0); mem0 = GC.GetTotalMemory(false); }
  void Stop() {
    if (phase == null || frames == 0) return;
    double n = frames;
    log.WriteLine(string.Format("{0,-10} кадров {1,5}  кадр {2,6:0.00} мс ({3,5:0.0} к/с)  мир {4,5:0.00}  интерфейс {5,5:0.00}  ход {6,5:0.00}  вывод {7,5:0.00}  сборок мусора {8}  память +{9:0.0} МБ",
      phase, frames, frame / n, 1000 * n / frame, render / n, ui / n, update / n, present / n, GC.CollectionCount(0) - gc0, (GC.GetTotalMemory(false) - mem0) / 1048576.0));
    var sb = new System.Text.StringBuilder("           мир по частям:");
    foreach (var kv in parts) sb.Append(string.Format("  {0} {1:0.00}", kv.Key, kv.Value / n));
    sb.Append(string.Format("  · запечено кадров {0}, создано текстур {1}, вызовов отрисовки на кадр {2:0}, из них трафарет {3:0}, смен цели на кадр {4:0.0}", SkyArc.Render.Anim.BakeCount - bakes0, UnitySurface.Created - rts0, (GfxBatch.Draws - draws0) / n, (GfxBatch.Stencils - sten0) / n, (GfxBatch.Switches - sw0) / n));
    log.WriteLine(sb.ToString());
    log.WriteLine(string.Format("           самый долгий кадр {0:0} мс, рывков дольше 50 мс: {1}", maxFrame, spikes));
    log.WriteLine("           качество: сглаживание " + UnitySurface.Msaa + ", ступень " + g.QualityStep + ", холст " + g.Screen.Width + "×" + g.Screen.Height);
    log.WriteLine(tN > 0 ? string.Format("           по кадрам Unity ({0}):  основной поток {1:0.00} мс  поток отрисовки {2:0.00} мс  видеочип {3:0.00} мс", tN, tMain / tN, tRender / tN, tGpu / tN) : "           по кадрам Unity: нет данных (enableFrameTimingStats выключено)");
    phase = null;
  }
  int bakes0, rts0, draws0, sten0, sw0;

  public void Tick(double dt) {
    Application.targetFrameRate = 1000;   // без ограничения: «-1» на Android значит 30 кадров/с (выше частоты экрана всё равно не будет)
    t += dt;
    if (phase != null) {
      double ms = Time.unscaledDeltaTime * 1000;
      frame += ms; frames++; if (ms > maxFrame) maxFrame = ms; if (ms > 50) spikes++;
      FrameTimingManager.CaptureFrameTimings();
      if (FrameTimingManager.GetLatestTimings(1, ft) > 0 && ft[0].cpuFrameTime > 0) { tMain += ft[0].cpuMainThreadFrameTime; tRender += ft[0].cpuRenderThreadFrameTime; tGpu += ft[0].gpuFrameTime; tN++; }
    }
    var game = g.GameRef;
    switch (step) {
      case 0: if (t > 1.5) { Start("заставка"); step++; } break;
      case 1: if (t > 4) { Stop(); var sw1 = Stopwatch.StartNew(); g.PressPlay(); log.WriteLine(string.Format("вход в лобби: {0:0} мс", sw1.Elapsed.TotalMilliseconds)); step++; } break;
      case 2: if (t > 6) { Start("лобби"); step++; } break;
      case 3:
        if (game.World != null && game.World.Player != null) game.World.Player.X += Math.Sin(t * 0.7) * 2;   // камера ходит по лобби
        if (t > 12) { Stop(); log.WriteLine(g.AudioDiag()); var sw2 = Stopwatch.StartNew(); game.StartTown(); log.WriteLine(string.Format("переход в город: {0:0} мс", sw2.Elapsed.TotalMilliseconds)); step++; }
        break;
      case 4: if (t > 14) { Start("город"); step++; } break;
      case 5:
        if (game.World != null && game.World.Player != null) game.World.Player.X += Math.Sin(t * 0.7) * 2;
        if (t > 20) { Stop(); g.Win.Open = null; g.Win.Modal = false; var sw3 = Stopwatch.StartNew(); game.StartLevel("1.1"); log.WriteLine(string.Format("начало уровня 1.1: {0:0} мс", sw3.Elapsed.TotalMilliseconds)); if (game.World != null) game.World.AutoChoice = true; step++; }
        break;
      case 6: if (g.Win.Open != null) { g.Win.Open = null; g.Win.Modal = false; } if (t > 22) { Start("бой 1.1"); step++; } break;
      case 7:
        // окна (благословения, награды) в замере не ждут: закрываются, мир не на паузе
        if (game.World != null) { game.World.AutoChoice = true; game.World.Paused = false; }
        if (g.Win.Open != null) { g.Win.Open = null; g.Win.Modal = false; }
        bot.BotStep();
        if (t > 32) { Stop(); SkipHud = true; Start("бой без HUD"); step++; }
        break;
      case 8:
        if (game.World != null) { game.World.AutoChoice = true; game.World.Paused = false; }
        if (g.Win.Open != null) { g.Win.Open = null; g.Win.Modal = false; }
        bot.BotStep();
        if (t > 38) { Stop(); SkipHud = false; SkipWorld = true; Start("бой без мира"); step++; }
        break;
      case 9:
        if (game.World != null) { game.World.AutoChoice = true; game.World.Paused = false; }
        if (g.Win.Open != null) { g.Win.Open = null; g.Win.Modal = false; }
        bot.BotStep();
        if (t > 44) { Stop(); SkipWorld = false; g.BotInput = null; log.WriteLine("готово"); log.Close(); Application.Quit(); step++; }
        break;
    }
  }
}

}
