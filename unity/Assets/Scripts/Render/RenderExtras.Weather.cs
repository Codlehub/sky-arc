// Погода поверх сцены и праздник в лобби (экранные координаты) — часть порта src/render/extras.js.
// Частицы и пелена — состояние модуля (в JS — переменные замыкания wxState / seState).
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

public static partial class RenderExtras {
  // Погода: частицы по виду погоды и затемнение обзора в тумане и пепельной буре.
  // Затемнение рисуется один раз в маленький холст и растягивается — градиент каждый кадр дорог на телефоне.
  sealed class WxCfg { public int N; public string Color, Shape, Tint; public double Vx, Vy; }
  static readonly Dictionary<string, WxCfg> WX = new Dictionary<string, WxCfg> {
    { "rain", new WxCfg { N = 70, Color = "rgba(170,210,255,0.6)", Shape = "rain", Vx = -90, Vy = 560 } },
    { "petalstorm", new WxCfg { N = 46, Color = "#ffb7da", Shape = "petal", Vx = 160, Vy = 40 } },
    { "wind", new WxCfg { N = 26, Color = "rgba(235,245,255,0.45)", Shape = "streak", Vx = 520, Vy = 30 } },
    { "ash", new WxCfg { N = 60, Color = "#9b8f88", Shape = "flake", Vx = 60, Vy = 50, Tint = "rgba(70,40,20,0.16)" } },
    { "heat", new WxCfg { N = 24, Color = "#ff9a4a", Shape = "ember", Vx = 8, Vy = -40, Tint = "rgba(255,120,40,0.08)" } },
    { "stars", new WxCfg { N = 0, Tint = "rgba(20,20,60,0.12)" } },
    { "eclipse", new WxCfg { N = 18, Color = "#c9a2ff", Shape = "ember", Vx = 0, Vy = -14, Tint = "rgba(40,0,70,0.22)" } },
    { "fog", new WxCfg { N = 0 } },
  };
  sealed class Part { public double X, Y, S, Ph; public string C; }
  sealed class WxRenderState {
    public World World; public string Id;
    public List<Part> Parts = new List<Part>();
    public readonly Dictionary<string, Canvas> Veil = new Dictionary<string, Canvas>();
    public double T;   // 0 — ещё не задано (в JS undefined: «wxState.t || t»)
  }
  static WxRenderState wxState = new WxRenderState();

  static Canvas Veil(string kind, double vw, double vh, double R) {
    string key = kind + ":" + Js.Str(vw) + "x" + Js.Str(vh) + ":" + Js.Str(R);
    Canvas cached;
    if (wxState.Veil.TryGetValue(key, out cached)) return cached;
    int W = 200, H = (int)Math.Max(50, U.Round(200 * vh / vw)); Canvas c = GfxHost.CreateCanvas(); double k = W / (vw * 2);
    c.Width = W; c.Height = H;
    Ctx g = c.GetContext(); double r0 = R * k * 0.55, r1 = Math.Max(r0 + 4, R * k * 1.25);
    string col = kind == "ash" ? "70,55,45" : "210,220,235";
    Gradient grd = g.CreateRadialGradient(W / 2.0, H / 2.0, r0, W / 2.0, H / 2.0, r1);
    grd.AddColorStop(0, "rgba(" + col + ",0)"); grd.AddColorStop(1, "rgba(" + col + "," + (kind == "ash" ? "0.78" : "0.72") + ")");
    g.FillStyle = grd; g.FillRect(0, 0, W, H);
    wxState.Veil[key] = c;
    return c;
  }

  public static void DrawWeather(Ctx g, World world, double vw, double vh, double t, double zoom, double[] at) {
    string id = world.Weather;
    if (string.IsNullOrEmpty(id) || world.Kind != "dungeon") return;
    WeatherDef S = world.D.Sys.Weather[id] ?? new WeatherDef();
    WxCfg cfg = null;
    if (S.Fx != null) WX.TryGetValue(S.Fx, out cfg);
    if (wxState.World != world || wxState.Id != id) { wxState.World = world; wxState.Id = id; wxState.Parts = new List<Part>(); }
    double dt = Math.Min(0.05, Math.Max(0, t - (U.Truthy(wxState.T) ? wxState.T : t))); wxState.T = t;
    if (cfg != null && cfg.Tint != null) { g.FillStyle = cfg.Tint; g.FillRect(0, 0, vw, vh); }
    if (cfg != null && cfg.N > 0) {
      List<Part> P = wxState.Parts; WxState wx = world.Wx ?? new WxState();
      double cw = Math.Cos(wx.WindA), dir = U.Truthy(wx.Wind) ? (cw > 0 ? 1 : cw < 0 ? -1 : 1) : 1;   // Math.sign(…) || 1
      while (P.Count < cfg.N) { double px = U.Random() * vw, py = U.Random() * vh, ps = 0.6 + U.Random() * 0.8, pph = U.Random() * 10; P.Add(new Part { X = px, Y = py, S = ps, Ph = pph }); }
      g.Save();
      foreach (Part a in P) {
        a.Ph += dt;
        a.X += (cfg.Vx * dir + Math.Sin(a.Ph * 2) * 20) * dt * a.S; a.Y += cfg.Vy * dt * a.S;
        if (a.Y > vh + 20) { a.Y = -20; a.X = U.Random() * vw; } else if (a.Y < -20) { a.Y = vh + 20; a.X = U.Random() * vw; }
        if (a.X > vw + 30) a.X = -30; else if (a.X < -30) a.X = vw + 30;
        g.StrokeStyle = cfg.Color; g.FillStyle = cfg.Color;   // g.fillStyle = g.strokeStyle = …: сначала strokeStyle
        if (cfg.Shape == "rain") { g.GlobalAlpha = 1; g.LineWidth = 1; g.BeginPath(); g.MoveTo(a.X, a.Y); g.LineTo(a.X + cfg.Vx * dir * 0.03, a.Y + 16); g.Stroke(); }
        else if (cfg.Shape == "streak") { g.GlobalAlpha = 0.5 + Math.Sin(a.Ph * 3) * 0.3; g.LineWidth = 1.2; g.BeginPath(); g.MoveTo(a.X, a.Y); g.LineTo(a.X - 40 * dir * a.S, a.Y - 2); g.Stroke(); }
        else if (cfg.Shape == "petal") { g.GlobalAlpha = 0.85; g.Save(); g.Translate(a.X, a.Y); g.Rotate(a.Ph * 3); g.BeginPath(); g.Ellipse(0, 0, 4 * a.S, 2 * a.S, 0, 0, U.TAU); g.Fill(); g.Restore(); }
        else if (cfg.Shape == "flake") { g.GlobalAlpha = 0.7; g.FillRect(a.X, a.Y, 2.5 * a.S, 2.5 * a.S); }
        else { g.GlobalAlpha = 0.4 + Math.Sin(a.Ph * 4) * 0.35; g.BeginPath(); g.Arc(a.X, a.Y, 1.8 * a.S, 0, U.TAU); g.Fill(); }
      }
      g.Restore();
    }
    // туман и пепельная буря: видно только вокруг героя
    double R = world.Wx != null ? world.Wx.Vision : 0;
    if (U.Truthy(R)) {
      // холст пелены вдвое больше экрана, центр — на герое
      Canvas c = Veil(S.Fx == "ash" ? "ash" : "fog", vw, vh, U.Round(R * (U.Truthy(zoom) ? zoom : 1)));
      double cx = at != null ? at[0] : vw / 2, cy = at != null ? at[1] : vh / 2;
      g.DrawImage(c, cx - vw, cy - vh, vw * 2, vh * 2);
    }
  }

  // Праздник в лобби: падающие листья, снег, лепестки или светлячки (экранные координаты).
  sealed class SeasonCfg { public int N; public string[] Colors; public double Vx, Vy; public string Shape; }
  static readonly Dictionary<string, SeasonCfg> SEASON_FX = new Dictionary<string, SeasonCfg> {
    { "leaves", new SeasonCfg { N = 34, Colors = new[] { "#e8822a", "#c8481a", "#ffb13b" }, Vx = 30, Vy = 34, Shape = "leaf" } },
    { "snow", new SeasonCfg { N = 70, Colors = new[] { "#ffffff", "#e8f4ff" }, Vx = 8, Vy = 40, Shape = "snow" } },
    { "petals", new SeasonCfg { N = 44, Colors = new[] { "#ffb7da", "#ffd6ea" }, Vx = 50, Vy = 28, Shape = "petal" } },
    { "fireflies", new SeasonCfg { N = 26, Colors = new[] { "#e8ff7a", "#fff3a0" }, Vx = 0, Vy = -4, Shape = "glow" } },
  };
  sealed class SeasonState { public string Key; public List<Part> Parts = new List<Part>(); public double T; }
  static SeasonState seState = new SeasonState();
  public static void DrawSeason(Ctx g, World world, double vw, double vh, double t) {
    SeasonInfo S = world.Season;
    if (S == null || world.Kind != "hub") return;
    SeasonCfg cfg;
    if (S.Def.Fx == null || !SEASON_FX.TryGetValue(S.Def.Fx, out cfg)) return;
    string key = S.Key + ":" + Js.Str(vw) + "x" + Js.Str(vh);
    if (seState.Key != key) seState = new SeasonState { Key = key, T = t };
    double dt = Math.Min(0.05, Math.Max(0, t - seState.T)); List<Part> P = seState.Parts;
    seState.T = t;
    while (P.Count < cfg.N) { double px = U.Random() * vw, py = U.Random() * vh, ps = 0.6 + U.Random() * 0.8, pph = U.Random() * 10; P.Add(new Part { X = px, Y = py, S = ps, Ph = pph, C = cfg.Colors[P.Count % cfg.Colors.Length] }); }
    g.Save();
    foreach (Part a in P) {
      a.Ph += dt;
      a.X += (cfg.Vx + Math.Sin(a.Ph * 1.7) * 18) * dt * a.S; a.Y += (cfg.Vy + (cfg.Shape == "glow" ? Math.Cos(a.Ph * 1.3) * 14 : 0)) * dt * a.S;
      if (a.Y > vh + 20) { a.Y = -20; a.X = U.Random() * vw; } else if (a.Y < -20) { a.Y = vh + 20; a.X = U.Random() * vw; }
      if (a.X > vw + 30) a.X = -30; else if (a.X < -30) a.X = vw + 30;
      g.FillStyle = a.C;
      if (cfg.Shape == "leaf" || cfg.Shape == "petal") {
        g.GlobalAlpha = 0.85; g.Save(); g.Translate(a.X, a.Y); g.Rotate(a.Ph * (cfg.Shape == "leaf" ? 2 : 3));
        g.BeginPath(); g.Ellipse(0, 0, (cfg.Shape == "leaf" ? 4.5 : 4) * a.S, 2.1 * a.S, 0, 0, U.TAU); g.Fill(); g.Restore();
      } else if (cfg.Shape == "snow") { g.GlobalAlpha = 0.85; g.BeginPath(); g.Arc(a.X, a.Y, 1.8 * a.S, 0, U.TAU); g.Fill(); }
      else { g.GlobalAlpha = 0.35 + Math.Sin(a.Ph * 3) * 0.3; g.BeginPath(); g.Arc(a.X, a.Y, 1.7 * a.S, 0, U.TAU); g.Fill(); g.GlobalAlpha *= 0.4; g.BeginPath(); g.Arc(a.X, a.Y, 4.5 * a.S, 0, U.TAU); g.Fill(); }
    }
    g.Restore();
  }
}

}
