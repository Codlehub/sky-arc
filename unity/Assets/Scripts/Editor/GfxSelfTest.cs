// Проверка слоя рисования: тестовая картинка теми же командами, что и в браузере (см. tools/gfx_selftest.html),
// сохраняется в PNG — их сравнивают глазами. Запуск из командной строки:
//   Unity.exe -batchmode -projectPath <проект> -executeMethod SkyArc.EditorTools.GfxSelfTest.Run -skyarcOut <файл.png> -quit
using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using SkyArc.Gfx;
using SkyArc.UnityRt;
using Canvas = SkyArc.Gfx.Canvas;

namespace SkyArc.EditorTools {

public static class GfxSelfTest {
  static string Arg(string name) {
    var a = Environment.GetCommandLineArgs();
    for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
    return null;
  }

  [MenuItem("Sky Arc/Проверка слоя рисования")]
  public static void Run() {
    string outPath = Arg("-skyarcOut") ?? Path.Combine(Application.dataPath, "..", "gfx_selftest.png");
    try {
      UnityHost.InstallGfx();
      var c = GfxHost.CreateCanvas(800, 600);
      Draw(c.GetContext());
      SavePng(c, outPath);
      GfxBatch.EndFrame();
      Debug.Log("GfxSelfTest: сохранено " + outPath);
    } catch (Exception e) {
      Debug.LogError("GfxSelfTest: " + e);
      if (Application.isBatchMode) EditorApplication.Exit(1);
    }
  }

  public static void SavePng(Canvas c, string path) {
    var g = c.GetContext();
    var d = g.GetImageData(0, 0, c.Width, c.Height);
    var tex = new Texture2D(c.Width, c.Height, TextureFormat.RGBA32, false, true);
    var px = new Color32[c.Width * c.Height];
    for (int y = 0; y < c.Height; y++) for (int x = 0; x < c.Width; x++) {
      int o = (y * c.Width + x) * 4;
      px[(c.Height - 1 - y) * c.Width + x] = new Color32(d.Data[o], d.Data[o + 1], d.Data[o + 2], d.Data[o + 3]);
    }
    tex.SetPixels32(px); tex.Apply();
    File.WriteAllBytes(path, tex.EncodeToPNG());
    UnityEngine.Object.DestroyImmediate(tex);
  }

  // Тот же рисунок — в tools/gfx_selftest.html (функция draw).
  public static void Draw(Ctx g) {
    g.FillStyle = "#223044"; g.FillRect(0, 0, 800, 600);
    // 1. прямоугольники и прозрачность
    g.FillStyle = "#ff6a4a"; g.FillRect(20, 20, 80, 60);
    g.GlobalAlpha = 0.5; g.FillStyle = "#4ad2ff"; g.FillRect(60, 40, 80, 60); g.GlobalAlpha = 1;
    g.StrokeStyle = "#ffe14a"; g.LineWidth = 3; g.StrokeRect(160.5, 20.5, 70, 60);
    g.FillStyle = "rgba(255,255,255,0.35)"; g.FillRect(250, 20, 60, 60);
    // 2. круги, эллипсы, дуги
    g.FillStyle = "#7dff7a"; g.BeginPath(); g.Arc(60, 150, 30, 0, Math.PI * 2); g.Fill();
    g.StrokeStyle = "#ffffff"; g.LineWidth = 4; g.BeginPath(); g.Arc(140, 150, 28, 0.4, Math.PI * 1.5); g.Stroke();
    g.FillStyle = "#c9b6ff"; g.BeginPath(); g.Ellipse(230, 150, 40, 18, 0.5, 0, Math.PI * 2); g.Fill();
    g.StrokeStyle = "#1a1228"; g.LineWidth = 2; g.BeginPath(); g.Ellipse(230, 150, 40, 18, 0.5, 0, Math.PI * 2); g.Stroke();
    g.FillStyle = "#ffcf4a"; g.BeginPath(); g.MoveTo(300, 150); g.Arc(300, 150, 30, -0.6, 0.9); g.ClosePath(); g.Fill();
    // 3. звезда (вогнутый контур) с обводкой
    g.BeginPath();
    for (int i = 0; i < 10; i++) { double a = -Math.PI / 2 + i * Math.PI / 5, r = i % 2 == 0 ? 36 : 15; if (i == 0) g.MoveTo(60 + Math.Cos(a) * r, 250 + Math.Sin(a) * r); else g.LineTo(60 + Math.Cos(a) * r, 250 + Math.Sin(a) * r); }
    g.ClosePath(); g.FillStyle = "#ffd23f"; g.Fill(); g.LineJoin = "round"; g.LineWidth = 3; g.StrokeStyle = "#7a4e10"; g.Stroke(); g.LineJoin = "miter";
    // 4. ломаная: острые углы, круглые концы, пунктир, кривая
    g.StrokeStyle = "#ff9ccc"; g.LineWidth = 8; g.BeginPath(); g.MoveTo(120, 220); g.LineTo(160, 280); g.LineTo(200, 220); g.LineTo(240, 280); g.Stroke();
    g.LineCap = "round"; g.StrokeStyle = "#9fd8ff"; g.LineWidth = 6; g.BeginPath(); g.MoveTo(260, 225); g.QuadraticCurveTo(300, 300, 340, 225); g.Stroke(); g.LineCap = "butt";
    g.SetLineDash(new double[] { 10, 6 }); g.StrokeStyle = "#ffffff"; g.LineWidth = 2; g.BeginPath(); g.MoveTo(120, 300); g.LineTo(340, 300); g.Stroke(); g.SetLineDash(new double[0]);
    // полупрозрачная ломаная с самопересечением: перекрытия не должны темнеть
    g.GlobalAlpha = 0.5; g.StrokeStyle = "#ffffff"; g.LineWidth = 10; g.LineJoin = "round"; g.BeginPath(); g.MoveTo(20, 330); g.LineTo(100, 380); g.LineTo(100, 330); g.LineTo(20, 380); g.Stroke(); g.GlobalAlpha = 1; g.LineJoin = "miter";
    // 5. градиенты
    var lg = g.CreateLinearGradient(380, 20, 520, 80); lg.AddColorStop(0, "#ff4a4a"); lg.AddColorStop(0.5, "#ffe14a"); lg.AddColorStop(1, "#4a7dff");
    g.FillStyle = lg; g.FillRect(380, 20, 140, 60);
    var rg = g.CreateRadialGradient(600, 60, 4, 600, 60, 44); rg.AddColorStop(0, "rgba(255,255,255,1)"); rg.AddColorStop(0.4, "rgba(255,200,80,0.8)"); rg.AddColorStop(1, "rgba(255,120,0,0)");
    g.FillStyle = rg; g.FillRect(550, 10, 100, 100);
    var rg2 = g.CreateRadialGradient(720, 60, 10, 720, 60, 40); rg2.AddColorStop(0, "#ffffff"); rg2.AddColorStop(1, "#203060");
    g.FillStyle = rg2; g.BeginPath(); g.Arc(720, 60, 40, 0, Math.PI * 2); g.Fill();
    // 6. сложение света
    g.GlobalCompositeOperation = "lighter";
    g.FillStyle = "rgba(255,0,0,0.7)"; g.BeginPath(); g.Arc(410, 160, 30, 0, Math.PI * 2); g.Fill();
    g.FillStyle = "rgba(0,255,0,0.7)"; g.BeginPath(); g.Arc(440, 160, 30, 0, Math.PI * 2); g.Fill();
    g.FillStyle = "rgba(0,0,255,0.7)"; g.BeginPath(); g.Arc(425, 185, 30, 0, Math.PI * 2); g.Fill();
    g.GlobalCompositeOperation = "source-over";
    // 7. отдельный холст: дырка (destination-out), перекраска (source-atop), копия на основной
    var oc = GfxHost.CreateCanvas(100, 100); var q = oc.GetContext();
    q.FillStyle = "#6a8cff"; q.FillRect(0, 0, 100, 100);
    q.GlobalCompositeOperation = "destination-out"; q.BeginPath(); q.Arc(50, 50, 28, 0, Math.PI * 2); q.Fill();
    q.GlobalCompositeOperation = "source-atop"; q.FillStyle = "rgba(255,80,80,0.8)"; q.FillRect(0, 50, 100, 50);
    q.GlobalCompositeOperation = "source-over";
    g.DrawImage(oc, 500, 130);
    g.Save(); g.Translate(680, 180); g.Rotate(0.4); g.GlobalAlpha = 0.8; g.DrawImage(oc, -40, -40, 80, 80); g.Restore();
    // 8. обрезка кругом
    g.Save(); g.BeginPath(); g.Arc(430, 290, 45, 0, Math.PI * 2); g.Clip();
    for (int i = 0; i < 12; i++) { g.FillStyle = i % 2 == 0 ? "#ffe14a" : "#ff6a4a"; g.FillRect(380 + i * 9, 240, 9, 100); }
    g.Restore();
    g.FillStyle = "#7dff7a"; g.FillRect(480, 280, 20, 20);   // после restore обрезки нет
    // 9. soft-light на отдельном холсте
    var sc = GfxHost.CreateCanvas(120, 60); var sq = sc.GetContext();
    var sl = sq.CreateLinearGradient(0, 0, 120, 0); sl.AddColorStop(0, "#202020"); sl.AddColorStop(1, "#e0e0e0"); sq.FillStyle = sl; sq.FillRect(0, 0, 120, 60);
    sq.GlobalCompositeOperation = "soft-light"; sq.FillStyle = "rgba(255,110,50,0.6)"; sq.FillRect(0, 20, 120, 40); sq.GlobalCompositeOperation = "source-over";
    g.DrawImage(sc, 540, 250);
    // 10. текст
    g.Font = "600 22px \"Pixelify Sans\", sans-serif"; g.TextAlign = "center"; g.TextBaseline = "alphabetic";
    g.LineWidth = 4; g.StrokeStyle = "#000000"; g.StrokeText("Небесная арка 123", 200, 440); g.FillStyle = "#ffe9a8"; g.FillText("Небесная арка 123", 200, 440);
    g.Font = "bold 14px sans-serif"; g.TextAlign = "left"; g.TextBaseline = "middle"; g.FillStyle = "#ffffff"; g.FillText("Sky Arc: ◆ ⇄ ! Қазақша", 20, 480);
    g.StrokeStyle = "#ff4a4a"; g.LineWidth = 1; g.BeginPath(); g.MoveTo(20, 480); g.LineTo(380, 480); g.MoveTo(200, 400); g.LineTo(200, 450); g.Stroke();
    g.Font = "12px \"Pixelify Sans\""; g.TextAlign = "right"; g.TextBaseline = "top"; g.FillStyle = "#9fd8ff"; g.FillText("+120 ◉", 380, 500);
    // 11. картинка: целиком, часть, отражение, поворот, без сглаживания, с цветовым фильтром
    var img = GfxHost.LoadImage("assets/sprites/hero_cat/down.png");
    if (img != null) {
      g.DrawImage(img, 420, 380, 80, 80 * (double)img.Height / img.Width);
      g.ImageSmoothingEnabled = false; g.DrawImage(img, 0, 0, img.Width / 2.0, img.Height / 2.0, 520, 380, 80, 80); g.ImageSmoothingEnabled = true;
      g.Save(); g.Translate(660, 430); g.Scale(-1, 1); g.Rotate(0.3); g.DrawImage(img, -30, -40, 60, 60 * (double)img.Height / img.Width); g.Restore();
      var tc = GfxHost.CreateCanvas(img.Width, img.Height); var tq = tc.GetContext();
      tq.Filter = "hue-rotate(120deg)"; tq.DrawImage(img, 0, 0); tq.Filter = "none";
      g.DrawImage(tc, 720, 380, 60, 60 * (double)img.Height / img.Width);
      // силуэт: source-in
      var sc2 = GfxHost.CreateCanvas(img.Width, img.Height); var s2 = sc2.GetContext();
      s2.DrawImage(img, 0, 0); s2.GlobalCompositeOperation = "source-in"; s2.FillStyle = "#1a1228"; s2.FillRect(0, 0, img.Width, img.Height);
      g.DrawImage(sc2, 720, 480, 60, 60 * (double)img.Height / img.Width);
    }
    // 12. свечение
    g.Save(); g.ShadowColor = "#7dd2ff"; g.ShadowBlur = 12; g.FillStyle = "#ffffff"; g.BeginPath(); g.Arc(460, 540, 14, 0, Math.PI * 2); g.Fill(); g.Restore();
    // 13. чтение пикселей: цвет из точки рисуем квадратом
    var d = g.GetImageData(40, 40, 1, 1);
    g.FillStyle = "rgba(" + d.Data[0] + "," + d.Data[1] + "," + d.Data[2] + ",1)"; g.FillRect(560, 520, 30, 30);
    g.StrokeStyle = "#ffffff"; g.LineWidth = 1; g.StrokeRect(559.5, 519.5, 31, 31);
  }
}

}
