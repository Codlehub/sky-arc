// Механизмы боссовых арен (src/core/arena.js) — часть порта src/render/extras.js: плитки пола и объекты на полу.
using System;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

public static partial class RenderExtras {
  // Плитки пола: рисуются до существ, поэтому не перекрывают их.
  public static void DrawArenaFloor(Ctx g, World w, double t, Renderer r) {
    ArenaState a = w.Arena; Enemy b = a.Boss;
    if (a.Water != null && a.Room != null && a.Room.Reg != null) {
      g.Save(); g.ImageSmoothingEnabled = false; g.GlobalAlpha = 0.14 + a.Water.Level * 0.32;
      g.DrawImage(r.RoomCanvas(w.Nav, a.Room, new[] { 60, 150, 240 }), 0, 0, w.Nav.W * w.Nav.Cell, w.Nav.H * w.Nav.Cell);
      g.Restore();
    }
    foreach (ArenaObj o in a.Objects) {
      if (o.Lit > 0 && U.Truthy(o.Safe)) {   // круг света обелиска
        g.Save(); g.GlobalAlpha = 0.28 + Math.Sin(t * 5) * 0.06; g.FillStyle = "#ffe7a0";
        g.BeginPath(); g.Arc(o.X, o.Y, o.Safe, 0, U.TAU); g.Fill();
        g.GlobalAlpha = 0.8; g.StrokeStyle = "#fff3b0"; g.LineWidth = 1.5; g.Stroke(); g.Restore();
      }
      if (!o.Floor) continue;
      g.Save();
      switch (o.Type) {
        case "arc": {   // сектор, защищённый щитом или знаменем
          if (!(b.Front > 0)) break;
          double rr = b.R + 34;
          g.GlobalAlpha = 0.28 + Math.Sin(t * 8) * 0.08; g.FillStyle = "#9ad1ff"; g.StrokeStyle = "#d6efff"; g.LineWidth = 2;
          g.BeginPath(); g.MoveTo(b.X, b.Y); g.Arc(b.X, b.Y, rr, b.Face - 0.9, b.Face + 0.9); g.ClosePath(); g.Fill(); g.GlobalAlpha = 0.9; g.Stroke();
          break;
        }
        case "wet": {   // мокрая клетка; перед разрядом мигает
          bool ch = o.Charged > 0;
          g.GlobalAlpha = ch ? 0.55 + Math.Sin(t * 22) * 0.25 : 0.34;
          g.FillStyle = ch ? "#ffe14a" : "#3f8fe0"; g.StrokeStyle = ch ? "#fff59a" : "#7ec0ff"; g.LineWidth = 2;
          g.BeginPath(); g.Arc(o.X, o.Y, o.R, 0, U.TAU); g.Fill(); g.Stroke();
          g.FillStyle = "#bfe6ff"; g.GlobalAlpha = ch ? 0.9 : 0.4;
          for (int i = 0; i < 3; i++) g.FillRect(o.X - 14 + i * 12, o.Y - 6 + (i % 2) * 8, 6, 2);
          break;
        }
        case "freelane":   // свободная дорожка
          g.Translate(o.X, o.Y); g.Rotate(o.Ang); g.GlobalAlpha = 0.22 + Math.Sin(t * 6) * 0.05; g.FillStyle = "#7dff7a";
          g.FillRect(0, -o.W / 2, o.Len, o.W);
          g.GlobalAlpha = 0.85; g.StrokeStyle = "#b6ffb0"; g.LineWidth = 2; g.StrokeRect(0, -o.W / 2, o.Len, o.W);
          break;
        case "pollen":   // облако и сердцевина
          g.GlobalAlpha = 0.3; g.FillStyle = "#ffd7f2";
          for (int i = 0; i < 6; i++) { double q = i / 6.0 * U.TAU + t * 0.7; g.BeginPath(); g.Arc(o.X + Math.Cos(q) * o.R * 0.55, o.Y + Math.Sin(q) * o.R * 0.55, o.R * 0.45, 0, U.TAU); g.Fill(); }
          g.GlobalAlpha = 0.95; g.FillStyle = "#fff3b0"; g.ShadowColor = "#fff3b0"; g.ShadowBlur = 8;
          g.BeginPath(); g.Arc(o.X, o.Y, 6 + Math.Sin(t * 9) * 2, 0, U.TAU); g.Fill();
          break;
        case "rootmark":   // метка под героем: шипы по кругу
          g.Translate(o.X, o.Y); g.Rotate(t * 2); g.StrokeStyle = "#7dff7a"; g.LineWidth = 2; g.GlobalAlpha = 0.9;
          g.BeginPath(); g.Arc(0, 0, o.R, 0, U.TAU); g.Stroke();
          for (int i = 0; i < 6; i++) { double q = i / 6.0 * U.TAU; g.FillStyle = "#8bd65a"; g.FillRect(Math.Cos(q) * o.R - 2, Math.Sin(q) * o.R - 2, 4, 4); }
          break;
        case "truetrail":   // тень/след настоящего босса
          g.GlobalAlpha = Math.Max(0, Ttl(o) / o.Ttl0) * 0.75; g.FillStyle = "#1a0f2e"; g.StrokeStyle = o.Color; g.LineWidth = 1.5;
          g.BeginPath(); g.Ellipse(o.X, o.Y, o.R * 1.1, o.R * 0.55, 0, 0, U.TAU); g.Fill(); g.Stroke();
          break;
        case "lightspot":
          g.GlobalAlpha = 0.34 + Math.Sin(t * 7) * 0.08; g.FillStyle = "#ffe9a8"; g.BeginPath(); g.Arc(o.X, o.Y, o.R, 0, U.TAU); g.Fill();
          break;
        case "island":   // островок среди лавы
          g.GlobalAlpha = 0.85; g.FillStyle = "#6a5a4a"; g.BeginPath(); g.Arc(o.X, o.Y, o.R, 0, U.TAU); g.Fill();
          g.FillStyle = "#8a7a64"; g.BeginPath(); g.Arc(o.X - 6, o.Y - 5, o.R * 0.68, 0, U.TAU); g.Fill();
          g.StrokeStyle = a.Lava != null ? "#fff0b0" : "#c9b08a"; g.LineWidth = a.Lava != null ? 3 : 1.5; g.BeginPath(); g.Arc(o.X, o.Y, o.R, 0, U.TAU); g.Stroke();
          break;
        case "belt": {   // конвейер со стрелками
          double off = o.On ? (t * o.Speed) % 28 : 0;
          g.Translate(o.X, o.Y); g.Rotate(o.Ang);
          g.FillStyle = o.On ? "rgba(70,58,50,0.6)" : "rgba(50,50,56,0.5)"; g.FillRect(-o.Len / 2, -o.W / 2, o.Len, o.W);
          g.StrokeStyle = "#2a2420"; g.LineWidth = 3; g.StrokeRect(-o.Len / 2, -o.W / 2, o.Len, o.W);
          g.FillStyle = o.On ? "rgba(255,190,90,0.75)" : "rgba(150,150,150,0.4)";
          for (double x = -o.Len / 2 + off; x < o.Len / 2 - 10; x += 28) {
            g.BeginPath(); g.MoveTo(x, -o.W / 2 + 12); g.LineTo(x + 12, 0); g.LineTo(x, o.W / 2 - 12); g.LineTo(x + 6, o.W / 2 - 12); g.LineTo(x + 18, 0); g.LineTo(x + 6, -o.W / 2 + 12); g.ClosePath(); g.Fill();
          }
          break;
        }
        case "sector": {   // сектор: номер печати или свободный
          g.GlobalAlpha = o.Free ? 0.2 : 0.3; g.FillStyle = o.Free ? "#7dff7a" : "#ff9a4a"; g.StrokeStyle = o.Free ? "#b6ffb0" : "#ffd08a"; g.LineWidth = 2;
          g.BeginPath(); g.MoveTo(o.X, o.Y); g.Arc(o.X, o.Y, o.SectorR, o.Ang - o.W / 2, o.Ang + o.W / 2); g.ClosePath(); g.Fill(); g.GlobalAlpha = 0.9; g.Stroke();
          if (U.Truthy(o.Order)) {
            double qr = Math.Min(o.SectorR * 0.45, 130), sx = o.X + Math.Cos(o.Ang) * qr, sy = o.Y + Math.Sin(o.Ang) * qr;
            g.GlobalAlpha = 1; g.FillStyle = "#2a0f06"; g.FillRect(sx - 9, sy - 9, 18, 18); g.StrokeStyle = "#ffd08a"; g.LineWidth = 1.5; g.StrokeRect(sx - 9, sy - 9, 18, 18);
            g.FillStyle = "#ffd76a"; g.Font = "bold 13px sans-serif"; g.TextAlign = "center"; g.TextBaseline = "middle"; g.FillText(Js.Str(o.Order), sx, sy + 1);
          }
          break;
        }
        case "judge": {   // клетка приговора с номером очереди
          g.GlobalAlpha = 0.22 + (1 - Ttl(o) / o.Ttl0) * 0.25; g.FillStyle = "#ff9ad6"; g.StrokeStyle = "#ffd8ee"; g.LineWidth = 1.5;
          g.FillRect(o.X - o.R, o.Y - o.R, o.R * 2, o.R * 2); g.StrokeRect(o.X - o.R, o.Y - o.R, o.R * 2, o.R * 2);
          g.GlobalAlpha = 0.95; g.FillStyle = "#ffffff"; g.Font = "bold 12px sans-serif"; g.TextAlign = "center"; g.TextBaseline = "middle"; g.FillText(Js.Str(o.Order), o.X, o.Y + 1);
          break;
        }
      }
      g.Restore();
    }
  }
  // o.ttl: у объекта без срока в JS undefined (арифметика с ним даёт NaN)
  static double Ttl(ArenaObj o) { return o.Ttl.HasValue ? o.Ttl.Value : double.NaN; }

  // Прямоугольник с контуром — основа пиксельных механизмов.
  static void Box(Ctx g, double x, double y, double w, double h, string fill, string line = null) {
    g.FillStyle = fill; g.FillRect(x, y, w, h);
    if (!string.IsNullOrEmpty(line)) { g.StrokeStyle = line; g.LineWidth = 1; g.StrokeRect(x, y, w, h); }
  }
  static void Shadow(Ctx g, double rx, double ry) { g.FillStyle = "rgba(0,0,0,0.32)"; g.BeginPath(); g.Ellipse(0, 0, rx, ry, 0, 0, U.TAU); g.Fill(); }

  static readonly string[] CROWN = { "#d9b6ff", "#ff9a4a", "#fff3b0", "#ff5a7a" };

  // Объекты, стоящие на полу: глубина сортируется вместе с существами.
  public static void DrawArenaObj(Ctx g, ArenaObj o, double t, World w, Renderer r = null) {
    g.Save();
    g.Translate(o.X, o.Y);
    double bob = Math.Sin(t * 4) * 1.5; bool hot = o.Flash > 0;
    switch (o.Type) {
      case "bud":
        Shadow(g, 12, 5);
        Box(g, -3, -14, 6, 14, "#5a8a3a");
        g.FillStyle = hot ? "#fff" : o.Moving ? "#ff9ad6" : "#ff5fb2"; g.ShadowColor = "#ff8ad8"; g.ShadowBlur = o.Moving ? 2 : 10;
        g.BeginPath(); g.Arc(0, -22 + bob, 10, 0, U.TAU); g.Fill();
        Box(g, -6, -28 + bob, 12, 3, "#ffd1ec");
        break;
      case "banner": {
        double s = Math.Sin(t * 3) * 3;
        Box(g, -2, -56, 3, 56, "#6a4a2a");
        g.FillStyle = "#3f8a3a"; g.BeginPath(); g.MoveTo(1, -54); g.LineTo(26 + s, -50); g.LineTo(20 + s, -40); g.LineTo(26 + s, -30); g.LineTo(1, -30); g.ClosePath(); g.Fill();
        Box(g, 7, -46, 7, 7, "#ffd23f");
        break;
      }
      case "lantern": {
        bool on = o.Lit > 0;
        Shadow(g, 9, 4); Box(g, -2, -40, 4, 40, "#4a4438");
        if (on) { g.ShadowColor = "#ffe08a"; g.ShadowBlur = 16; }
        Box(g, -8, -52, 16, 14, on ? "#ffe08a" : o.Cd > 0 ? "#5a4e3a" : "#a08a4a", "#2a2418");
        break;
      }
      case "mirror": {
        bool on = o.Lit > 0;
        Shadow(g, 12, 5); Box(g, -12, -48, 24, 44, "#5a4478", "#2a1a3e");
        if (on) { g.ShadowColor = "#d9b6ff"; g.ShadowBlur = 16; }
        Box(g, -8, -44, 16, 36, on ? "#f4e6ff" : o.Cd > 0 ? "#6a5a84" : "#b9a6e0");
        Box(g, -5, -40, 3, 12, "rgba(255,255,255,0.7)");
        break;
      }
      case "obelisk": {
        bool on = o.Lit > 0;
        Shadow(g, 13, 5); Box(g, -9, -48, 18, 48, on ? "#c9b98a" : "#3a3550", "#1a1830"); Box(g, -5, -58, 10, 12, on ? "#fff3b0" : "#4a4468");
        if (on) { g.ShadowColor = "#fff3b0"; g.ShadowBlur = 14; Box(g, -3, -40, 6, 26, "#fff9d8"); } else Box(g, -3, -40, 6, 26, "#5e5880");
        break;
      }
      case "valve": {
        Shadow(g, 13, 5); Box(g, -3, -16, 6, 16, "#5a6a7a");
        string sc = o.Prop != null ? "#ffd76a" : "#9aa4b2";
        g.Translate(0, -20); g.Rotate(o.Prop != null ? t * 0.8 : 0); g.StrokeStyle = sc; g.LineWidth = 3;
        g.BeginPath(); g.Arc(0, 0, 10, 0, U.TAU); g.Stroke();
        Box(g, -11, -1.5, 22, 3, sc); Box(g, -1.5, -11, 3, 22, sc);   // в JS — g.strokeStyle (то же значение)
        break;
      }
      case "wheel": {
        Shadow(g, 26, 8);
        g.Translate(0, -24); g.Rotate(t * 3); g.StrokeStyle = "#a07a4a"; g.LineWidth = 5;
        g.BeginPath(); g.Arc(0, 0, 22, 0, U.TAU); g.Stroke();
        for (int i = 0; i < 4; i++) { g.Rotate(Math.PI / 4); Box(g, -22, -2, 44, 4, "#7a5a30"); }
        break;
      }
      case "engine": {
        bool on = o.Open > 0;
        Shadow(g, 20, 7); Box(g, -16, -34, 32, 34, on ? "#7a5a4a" : "#4a4a58", "#1e1e28");
        Box(g, -11, -29, 22, 12, on ? "#ff7a4a" : "#23242e");
        if (on) { g.ShadowColor = "#ff7a4a"; g.ShadowBlur = 12; Box(g, -7, -26, 14, 6, hot ? "#fff" : "#ffd08a"); }
        Box(g, -14, -12, 28, 6, "#6a6a78");
        break;
      }
      case "pylon": {
        Shadow(g, 11, 4); Box(g, -6, -38, 12, 38, o.On ? "#8ac0e0" : "#4a5660", "#1e2a38");
        if (o.On) { g.ShadowColor = "#bfe6ff"; g.ShadowBlur = 10; Box(g, -4, -48 + bob, 8, 8, hot ? "#fff" : "#ffffff"); Box(g, -2, -32, 4, 26, "#e8f6ff"); }
        else Box(g, -4, -46, 8, 6, "#3a424a");
        break;
      }
      case "cover":
        if (o.Hp <= 0) { Box(g, -14, -6, 10, 6, "#5a6a7a"); Box(g, 2, -5, 12, 5, "#4a5a68"); break; }
        Shadow(g, 16, 6); Box(g, -14, -26, 28, 26, hot ? "#fff" : "#7a8ca0", "#2a3a48"); Box(g, -14, -26, 28, 5, "#a8bccb");
        if (o.Hp < o.MaxHp) { g.StrokeStyle = "#2a3a48"; g.LineWidth = 1.5; g.BeginPath(); g.MoveTo(-8, -20); g.LineTo(0, -12); g.LineTo(-4, -4); g.MoveTo(6, -18); g.LineTo(2, -10); g.Stroke(); }
        break;
      case "anvil":
        Shadow(g, 14, 5);
        Box(g, -5, -10, 10, 10, "#3a3a44"); Box(g, -14, -18, 28, 8, o.On ? "#55555f" : "#3a3a44");
        Box(g, -14, -18, 28, 2, o.On ? "#ffb45a" : "#55555f");
        if (o.On) { g.ShadowColor = "#ff8a3b"; g.ShadowBlur = 6; Box(g, -3, -26 + bob, 6, 6, hot ? "#fff" : "#ff8a3b"); }
        break;
      case "hammer": {
        double k = 1 - Math.Max(0, Ttl(o) / o.Ttl0);
        double y = -220 * (1 - k);
        g.FillStyle = "rgba(255,200,120," + Js.Str(0.25 + k * 0.5) + ")"; g.StrokeStyle = "#ffd08a"; g.LineWidth = 1.5;
        g.BeginPath(); g.Ellipse(0, 0, o.R, o.R * 0.55, 0, 0, U.TAU); g.Fill(); g.Stroke();
        Box(g, -3, y - 36, 6, 36, "#6a5a4a"); Box(g, -13, y - 44, 26, 14, "#7a7a88", "#2a2a34");
        break;
      }
      case "rune": {
        bool on = o.On, act = o.Active;   // в JS on !== false: у рун поле задано всегда
        Shadow(g, 12, 5); Box(g, -9, -24, 18, 24, on ? "#5a3a78" : "#333", "#1a0f2e");
        if (act) { g.ShadowColor = "#ff7ae0"; g.ShadowBlur = 16; }
        g.FillStyle = act ? (hot ? "#fff" : "#ff9ae8") : on ? "#a07ad0" : "#555";
        g.FillRect(-1.5, -22, 3, 20); g.FillRect(-7, -16, 14, 3); g.FillRect(-7, -9, 14, 3);
        if (act) { g.StrokeStyle = "rgba(255,154,232,0.8)"; g.LineWidth = 2; g.BeginPath(); g.Ellipse(0, 0, 18 + Math.Sin(t * 8) * 2, 9, 0, 0, U.TAU); g.Stroke(); }
        break;
      }
      case "vent":
        Shadow(g, 14, 5); Box(g, -12, -16, 24, 16, "#5a7080", "#22303a");
        Box(g, -8, -13, 16, 3, o.Prop != null ? "#9fe3ff" : "#35505a"); Box(g, -8, -8, 16, 3, o.Prop != null ? "#9fe3ff" : "#35505a");
        if (o.Prop != null) { g.FillStyle = "rgba(180,235,255,0.55)"; g.FillRect(-2, -28 + bob, 4, 12); }
        break;
      case "column":
        if (o.Hp <= 0) { Box(g, -13, -8, 11, 8, "#7a6a54"); Box(g, 1, -6, 12, 6, "#6a5a48"); Box(g, -5, -14, 8, 6, "#8a7a64"); break; }
        Shadow(g, 16, 6); Box(g, -12, -58, 24, 58, hot ? "#fff" : "#9a8a70", "#3a3020"); Box(g, -15, -62, 30, 6, "#b8a88c"); Box(g, -15, -4, 30, 4, "#7a6a54");
        if (o.Hp < o.MaxHp * 0.6) { g.StrokeStyle = "#3a3020"; g.LineWidth = 1.5; g.BeginPath(); g.MoveTo(-6, -48); g.LineTo(2, -36); g.LineTo(-4, -22); g.Stroke(); }
        break;
      case "core":
        Shadow(g, 11, 4); g.ShadowColor = "#bfe6ff"; g.ShadowBlur = 12;
        Box(g, -9, -30 + bob, 18, 18, hot ? "#fff" : "#9ad1ff", "#2a4a68"); Box(g, -3, -26 + bob, 6, 10, "#e8f6ff");
        break;
      case "crown": {
        string C = CROWN[Math.Min(w.Arena.Boss.Phase, 3)];
        double y = -w.Arena.Boss.H - 14 + bob;
        g.ShadowColor = C; g.ShadowBlur = 10;
        Box(g, -14, y, 28, 8, C);
        for (int i = 0; i < 3; i++) Box(g, -14 + i * 11, y - 9, 6, 10, C);
        Box(g, -3, y + 2, 6, 4, "#ffffff");
        break;
      }
    }
    // запас прочности мишени: деления над объектом
    if (o.Proxy != null && o.MaxHits > 1) {
      double W = o.MaxHits * 7, y0 = -o.H - 10;
      for (int i = 0; i < o.MaxHits; i++) { g.FillStyle = i < o.Hits ? "#ffe14a" : "rgba(0,0,0,0.5)"; g.FillRect(-W / 2 + i * 7, y0, 5, 3); }
    }
    g.Restore();
  }
}

}
