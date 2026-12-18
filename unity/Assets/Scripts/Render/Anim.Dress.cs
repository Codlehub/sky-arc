// Надетая броня и шлем на герое (часть src/render/anim.js).
// Броня рисуется в самом кадре героя при запекании (BakeDressed), а не картинкой поверх:
//  тело — от плеч до пояса (мантии — почти до колен) перекрашивается в цвет доспеха строго по силуэту героя,
//  складки и контуры рисунка проступают сквозь (мягкий свет серой карты кадра); сверху — швы и ребро лат,
//  чешуя, ремни и шнуровка кожи, ворот и кайма мантии, пояс с пряжкой; наплечники и воротник-накидка
//  выступают за силуэт и получают общий контур кадра.
//  Голова: всё выше линии бровей (волосы, уши) уходит под шлем, сверху — купол по форме головы, обод,
//  наносник и нащёчники, назатыльник; у кабуто — назатыльник-юбка и золотые рога, у рогатого — рога,
//  у капюшона — капюшон с вырезом для лица, у венца, короны и нимба — обруч по голове с камнем.
// Вид и цвет — поля look / tint (crest, gem) в items.json; точки головы и плеч — sprites.json → frames.*.gear.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

// Броня героя для запекания (makeDress): что надето, вид, куда смотрит лицо, точки головы и плеч.
internal sealed class Dress {
  public ArmorDef Armor, Helmet;
  public string ArmorId, HelmetId, View, Key;
  public double Face;
  public double[] P;    // точки от ступней (для кадров клипа): hx, hy, hw, sy, sw
  public double[] Sf;   // доли спрайта: head[0..2], sh[0..1], pivot[1]
  public double[] F;    // точки текущего кадра (доли кадра), null — ещё не заданы
}

public static partial class Anim {
  static readonly Dictionary<string, string> LOOK_BY_ICON = new Dictionary<string, string> {
    { "e_plate", "plate" }, { "e_shield", "plate" }, { "e_scale", "scale" }, { "e_leather", "leather" }, { "e_robe", "cape" }, { "e_cloak", "cape" }, { "e_mantle", "cape" },
  };
  static readonly Dictionary<string, string> RARE_TRIM = new Dictionary<string, string> { { "rare", "#4aa8ff" }, { "epic", "#c77dff" } };
  static readonly Dictionary<string, string[]> palCache = new Dictionary<string, string[]>();
  static int ParseHexAll(string s) {
    long v = 0; int k = 0;
    for (; k < s.Length; k++) {
      char c = s[k]; int d = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
      if (d < 0) break;
      v = v * 16 + d;
    }
    return unchecked((int)v);
  }
  static string Mix(string hex, double to, double k) {
    int n = ParseHexAll(hex.Substring(1)), r = n >> 16, g = (n >> 8) & 255, b = n & 255;
    return "rgb(" + Js.Str(U.Round(r + (to - r) * k)) + "," + Js.Str(U.Round(g + (to - g) * k)) + "," + Js.Str(U.Round(b + (to - b) * k)) + ")";
  }
  // [основной, тень, блик]
  static string[] Palette(string tint) {
    string[] p;
    if (!palCache.TryGetValue(tint, out p)) palCache[tint] = p = new[] { tint, Mix(tint, 0, 0.5), Mix(tint, 255, 0.5) };
    return p;
  }
  sealed class GearPts { public double Hx, Hy, Hw, Sy, Sw; }
  static readonly double[] PV0 = { 0.5, 0.94 };
  static GearPts GearPoints(SpriteFrame fr, double H, double bob) {
    GearDef gp = fr != null ? fr.Gear : null; if (gp == null) return null;
    double[] pv = fr.Pivot ?? PV0; double Ws = H * fr.W / fr.H;
    return new GearPts { Hx = (gp.Head[0] - pv[0]) * Ws, Hy = (gp.Head[1] - pv[1]) * H + bob, Hw = gp.Head[2] * H, Sy = (gp.Sh[0] - pv[1]) * H + bob, Sw = gp.Sh[1] * H };
  }
  static readonly Regex STARRY = new Regex("star|astral|comet", RegexOptions.CultureInvariant);
  static bool Starry(string id) { return STARRY.IsMatch(id ?? ""); }
  static string LookOf(ArmorDef a) {
    if (!string.IsNullOrEmpty(a.Look)) return a.Look;
    string v; return a.Icon != null && LOOK_BY_ICON.TryGetValue(a.Icon, out v) ? v : "plate";
  }
  // Броня героя для запекания: что надето, вид (спереди/сзади/сбоку), куда смотрит лицо в системе кадра.
  static Dress MakeDress(Subj e, SpriteFrame fr, double H, bool flipX, bool clip) {
    GearVisual gv = e.GearVis;
    if (gv == null || (string.IsNullOrEmpty(gv.Armor) && string.IsNullOrEmpty(gv.Helmet)) || fr.Gear == null) return null;
    double sg = flipX ? -1 : 1; GearDef gp = fr.Gear, gc = clip ? fr.GearClip : null;
    // gearClip — точки головы и плеч в кадрах клипа (доли высоты от ступней), если поза клипа другая
    GearPts p = gc != null ? new GearPts { Hx = gc.Head[0] * H, Hy = gc.Head[1] * H, Hw = gc.Head[2] * H, Sy = gc.Sh[0] * H, Sw = gc.Sh[1] * H } : GearPoints(fr, H, 0);
    string dir = !string.IsNullOrEmpty(e.Dir) ? e.Dir : "down"; double ds = dir == "left" ? -1 : dir == "right" ? 1 : 0;
    return new Dress {
      Armor = !string.IsNullOrEmpty(gv.Armor) ? D.Armor[gv.Armor] : null, Helmet = !string.IsNullOrEmpty(gv.Helmet) ? D.Armor[gv.Helmet] : null, ArmorId = gv.Armor, HelmetId = gv.Helmet,
      View = dir == "up" ? "back" : dir == "down" ? "front" : "side", Face = ds * sg,
      P = new[] { p.Hx * sg, p.Hy, p.Hw, p.Sy, p.Sw },
      Sf = new[] { gp.Head[0], gp.Head[1], gp.Head[2], gp.Sh[0], gp.Sh[1], (fr.Pivot ?? PV0)[1] },
      Key = (gv.Armor ?? "") + "/" + (gv.Helmet ?? "") + "/" + dir + (flipX ? "f" : ""), F = null,
    };
  }
  sealed class Pts { public double HX, HY, HR, SY, FY, SW; }
  static void DressFrame(Canvas c, int W, int H, int o, Dress d, int px, int pt) {
    double[] f = d.F; double u = H / 100.0, X0 = o + px, Y0 = o + pt;   // u — 1% высоты кадра; (X0, Y0) — угол кадра на холсте
    var P = new Pts { HX = X0 + f[0] * W, HY = Y0 + f[1] * H, HR = f[2] * H / 2, SY = Y0 + f[3] * H, FY = Y0 + f[5] * H };
    P.SW = Math.Max(f[4] * H, 7 * u);
    if (d.Armor != null) DressBody(c, d.Armor, d, P, u);
    if (d.Helmet != null) DressHead(c, d.Helmet, d, P, u);
  }
  // Перекрасить часть силуэта (path — область) в цвет tint, сохранив рисунок: сверху светлее, снизу темнее.
  static void TintArea(Canvas c, Action<Ctx> path, string tint, double y0, double y1, bool sheen) {
    int w = c.Width, h = c.Height; Ctx g = c.GetContext();
    Canvas L = Mk(w, h); Ctx lg = L.GetContext();
    lg.FillStyle = "#fff"; path(lg); lg.Fill();
    lg.GlobalCompositeOperation = "destination-in"; lg.DrawImage(c, 0, 0);
    Canvas T = Mk(w, h); Ctx tg = T.GetContext();
    tg.Filter = "grayscale(1) contrast(1.5) brightness(1.12)"; tg.DrawImage(c, 0, 0); tg.Filter = "none";
    tg.GlobalCompositeOperation = "destination-in"; tg.DrawImage(L, 0, 0);
    lg.GlobalCompositeOperation = "source-in";
    Gradient gr = lg.CreateLinearGradient(0, y0, 0, y1);
    gr.AddColorStop(0, Mix(tint, 255, sheen ? 0.4 : 0.15)); gr.AddColorStop(0.35, tint); gr.AddColorStop(1, Mix(tint, 0, 0.35));
    lg.FillStyle = gr; lg.FillRect(0, 0, w, h);
    g.DrawImage(L, 0, 0);
    g.Save(); g.GlobalCompositeOperation = "soft-light"; g.GlobalAlpha = 0.9; g.DrawImage(T, 0, 0); g.Restore();
  }
  static void MetalFill(Ctx g, double x0, double y0, double x1, double y1, string[] m) {
    Gradient gr = g.CreateLinearGradient(x0, y0, x1, y1);
    gr.AddColorStop(0, m[2]); gr.AddColorStop(0.45, m[0]); gr.AddColorStop(1, m[1]);
    g.FillStyle = gr; g.Fill();
  }
  static readonly double[] HALF = { -0.5, 0.5 };
  static void Pauldron(Ctx g, double x, double y, double R, string[] m, double u, string look, string trim) {
    g.BeginPath(); g.Ellipse(x, y, R, R * 0.78, 0, 0, U.TAU); MetalFill(g, x - R, y - R, x + R * 0.6, y + R, m);
    g.StrokeStyle = m[1]; g.LineWidth = 0.7 * u;
    if (look == "scale") { for (int j = 0; j < 2; j++) for (int i = -1; i <= 1; i++) { g.BeginPath(); g.Arc(x + i * R * 0.5 + j * R * 0.25, y - R * 0.2 + j * R * 0.42, R * 0.28, 0.2, Math.PI - 0.2); g.Stroke(); } }
    else { g.BeginPath(); g.Ellipse(x, y + R * 0.1, R * 0.7, R * 0.5, 0, 0.2, Math.PI - 0.2); g.Stroke(); }
    if (look == "plate") { g.FillStyle = m[2]; foreach (double sx in HALF) g.FillRect(x + sx * R - 0.5 * u, y - R * 0.45, u, u); }
    if (trim != null) { g.StrokeStyle = trim; g.LineWidth = 0.8 * u; g.BeginPath(); g.Ellipse(x, y, R, R * 0.78, 0, 0, U.TAU); g.Stroke(); }
  }
  // Тело по строкам кадра: непрерывный отрезок силуэта вокруг x0 (руки, крылья и хвосты, отделённые щелью, не входят).
  static List<double[]> RowSpans(Canvas c, double x0, double y0, double y1) {
    int w = c.Width; double ya = Math.Max(0, Math.Floor(y0)), yb = Math.Min(c.Height - 1, Math.Ceiling(y1));
    var outL = new List<double[]>();
    if (yb <= ya) return outL;
    int iya = (int)ya, iyb = (int)yb;
    byte[] data = c.GetContext().GetImageData(0, iya, w, iyb - iya + 1).Data;
    for (int y = iya; y <= iyb; y++) {
      int row = (y - iya) * w * 4;
      Func<int, bool> op = (x) => x >= 0 && x < w && data[row + x * 4 + 3] > 100;
      int xx = (int)U.Round(x0);
      if (!op(xx)) { int f = -1; for (int dx = 1; dx < 8 && f < 0; dx++) { if (op(xx - dx)) f = xx - dx; else if (op(xx + dx)) f = xx + dx; } if (f < 0) continue; xx = f; }
      int l = xx, r = xx;
      while (op(l - 1)) l--;
      while (op(r + 1)) r++;
      outL.Add(new double[] { y, l, r + 1 });
    }
    return outL;
  }
  // Область доспеха: по силуэту тела, но не шире cap(k) от центра (k — доля высоты области 0…1); ext — выступ за силуэт.
  sealed class Span {
    public List<double[]> Rows;
    public void Path(Ctx q) {
      q.BeginPath(); q.MoveTo(Rows[0][1], Rows[0][0]);
      foreach (double[] r in Rows) { q.LineTo(r[1], r[0]); q.LineTo(r[1], r[0] + 1); }
      for (int i = Rows.Count - 1; i >= 0; i--) { q.LineTo(Rows[i][2], Rows[i][0] + 1); q.LineTo(Rows[i][2], Rows[i][0]); }
      q.ClosePath();
    }
    public double[] At(double y) { double[] best = Rows[0]; foreach (double[] r in Rows) if (Math.Abs(r[0] - y) < Math.Abs(best[0] - y)) best = r; return best; }
  }
  static Span SpanPath(List<double[]> spans, double BX, double y0, double y1, Func<double, double> cap, double ext) {
    var rows = new List<double[]>();
    foreach (double[] s in spans) {
      if (s[0] < y0 || s[0] > y1) continue;
      double cw = cap((s[0] - y0) / Math.Max(1, y1 - y0)), a = Math.Max(s[1] - ext, BX - cw), b = Math.Min(s[2] + ext, BX + cw);
      if (b - a >= 1) rows.Add(new[] { s[0], a, b });
    }
    if (rows.Count < 3) return null;
    return new Span { Rows = rows };
  }
  // Нагрудник сужается к поясу и скругляется внизу.
  static Func<double, double> ChestCap(double tw) { return (k) => tw * (k < 0.72 ? 1 - 0.12 * k : 0.914 * Math.Sqrt(Math.Max(0.05, 1 - Math.Pow((k - 0.72) / 0.28, 2) * 0.8))); }
  static readonly double[] PLATE_SEAMS = { 0.36, 0.64 }, FOLDS3 = { -0.5, 0, 0.5 }, CAPE_FOLDS = { -0.45, 0, 0.45 };
  static void DressBody(Canvas c, ArmorDef a, Dress d, Pts P, double u) {
    Ctx g = c.GetContext(); string tint = !string.IsNullOrEmpty(a.Tint) ? a.Tint : "#9aa4b4"; string[] m = Palette(tint); string look = LookOf(a), view = d.View; double face = d.Face;
    bool cloak = look == "cape" && a.Icon == "e_cloak", robe = look == "cape" && !cloak;
    double BX = view == "side" ? P.HX - face * P.HR * 0.35 : P.HX;
    double top = P.SY - 2 * u, legs = Math.Max(10 * u, P.FY - P.SY);
    double waist = P.SY + legs * (look == "leather" ? 0.42 : 0.46);
    double tw = P.SW * (view == "side" ? 1.05 : 1.35) + 2 * u;   // предел ширины: крылья и хвосты не закрываются
    string trim; if (a.Rarity == null || !RARE_TRIM.TryGetValue(a.Rarity, out trim)) trim = null;
    List<double[]> spans = RowSpans(c, BX, top - 4 * u, P.FY);
    Span chest = SpanPath(spans, BX, top, waist, ChestCap(tw), 0);
    if (chest == null) return;
    if (!cloak) {
      TintArea(c, chest.Path, tint, top, waist, look == "plate");
      g.Save(); chest.Path(g); g.Clip();
      double x0 = BX - tw - 2 * u, wd = tw * 2 + 4 * u, hgt = waist - top;
      if (look == "plate") {
        foreach (double k in PLATE_SEAMS) { double y = top + hgt * k; g.FillStyle = m[1]; g.FillRect(x0, y, wd, 0.9 * u); g.FillStyle = m[2]; g.FillRect(x0, y + 0.9 * u, wd, 0.6 * u); }
        if (view != "side") { g.FillStyle = m[2]; g.FillRect(BX - 0.45 * u, top + 3 * u, 0.9 * u, hgt - 5 * u); g.FillStyle = m[1]; g.FillRect(BX + 0.45 * u, top + 3 * u, 0.5 * u, hgt - 5 * u); }
        g.GlobalAlpha = 0.22; g.FillStyle = "#fff";
        g.BeginPath(); g.MoveTo(BX - tw * 0.75, top); g.LineTo(BX - tw * 0.35, top); g.LineTo(BX - tw * 0.55, waist); g.LineTo(BX - tw * 0.95, waist); g.ClosePath(); g.Fill();
        g.GlobalAlpha = 1;
      } else if (look == "scale") {
        g.StrokeStyle = m[1]; g.LineWidth = 0.7 * u;
        int r = 0;
        for (double y = top + 2 * u; y < waist; y += 2.6 * u, r++) for (double x = x0 + (r % 2) * 1.6 * u; x < x0 + wd; x += 3.2 * u) { g.BeginPath(); g.Arc(x, y, 1.6 * u, 0.15, Math.PI - 0.15); g.Stroke(); }
      } else if (look == "leather") {
        if (view != "side") {   // ремень через грудь со стежками
          g.StrokeStyle = m[1]; g.LineWidth = 2.4 * u; g.BeginPath(); g.MoveTo(BX - tw, top + u); g.LineTo(BX + tw * 0.9, waist - 2 * u); g.Stroke();
          g.StrokeStyle = m[2]; g.LineWidth = 0.5 * u; g.SetLineDash(new[] { u, u }); g.Stroke(); g.SetLineDash(new double[0]);
        }
        if (view == "front") { g.StrokeStyle = m[1]; g.LineWidth = 0.6 * u; for (double y = top + 4 * u; y < waist - 3 * u; y += 2.4 * u) { g.BeginPath(); g.MoveTo(BX - 1.2 * u, y); g.LineTo(BX + 1.2 * u, y + 1.2 * u); g.Stroke(); } }
      } else if (robe && view == "front") {   // запах мантии: ворот и кайма по полам
        g.FillStyle = m[1]; g.BeginPath(); g.MoveTo(BX - 2.6 * u, top); g.LineTo(BX + 2.6 * u, top); g.LineTo(BX + 0.5 * u, top + 8 * u); g.LineTo(BX + 0.5 * u, waist); g.LineTo(BX - 0.5 * u, waist); g.LineTo(BX - 0.5 * u, top + 8 * u); g.ClosePath(); g.Fill();
        g.FillStyle = m[2]; g.FillRect(BX + 0.5 * u, top + 8 * u, 0.9 * u, hgt); g.FillRect(BX - 1.4 * u, top + 8 * u, 0.9 * u, hgt);
      }
      if (robe && Starry(d.ArmorId)) { g.FillStyle = "#fff3b0"; for (int i = 0; i < 6; i++) g.FillRect(BX + Math.Sin(i * 2.3) * tw * 0.7, top + hgt * ((i * 0.37 + 0.1) % 1), 1.2 * u, 1.2 * u); }
      if (look != "cape") {   // пояс с пряжкой
        g.FillStyle = m[1]; g.FillRect(x0, waist - 2.6 * u, wd, 2.6 * u);
        if (view == "front") { g.FillStyle = "#e8c860"; g.FillRect(BX - 1.3 * u, waist - 2.9 * u, 2.6 * u, 3.2 * u); g.FillStyle = m[1]; g.FillRect(BX - 0.5 * u, waist - 2 * u, u, 1.3 * u); }
        if (trim != null) { g.FillStyle = trim; g.FillRect(x0, waist - 2.6 * u, wd, 0.5 * u); }
      }
      // кромка нагрудника — тёмный край по его форме
      g.StrokeStyle = m[1]; g.LineWidth = 1.5 * u; chest.Path(g); g.Stroke();
      g.Restore();
    }
    // мантия: подол ниже пояса — поверх ног, расширяется книзу
    if (robe) {
      double[] w0 = chest.At(waist); double half = Math.Max(2 * u, (w0[2] - w0[1]) / 2), cx = (w0[1] + w0[2]) / 2;
      double hb = P.SY + legs * 0.82, wb = half * (view == "side" ? 1.25 : 1.5) + 2 * u, y0 = waist - u, sw0 = Math.Sin(tNow * 2.1) * 0.8 * u;
      g.BeginPath(); g.MoveTo(cx - half, y0); g.LineTo(cx + half, y0);
      g.QuadraticCurveTo(cx + wb, (y0 + hb) / 2, cx + wb + sw0, hb);
      g.QuadraticCurveTo(cx, hb + 2 * u, cx - wb + sw0, hb);
      g.QuadraticCurveTo(cx - wb, (y0 + hb) / 2, cx - half, y0); g.ClosePath();
      Gradient gr = g.CreateLinearGradient(cx - wb, 0, cx + wb, 0);
      gr.AddColorStop(0, m[1]); gr.AddColorStop(0.3, tint); gr.AddColorStop(0.65, Mix(tint, 255, 0.12)); gr.AddColorStop(1, m[1]);
      g.FillStyle = gr; g.Fill();
      g.Save(); g.Clip();
      g.StrokeStyle = m[1]; g.LineWidth = 0.8 * u;
      foreach (double k in FOLDS3) { g.BeginPath(); g.MoveTo(cx + k * half, y0 + u); g.LineTo(cx + k * wb, hb); g.Stroke(); }
      if (view == "front") { g.FillStyle = m[2]; g.FillRect(cx - 0.6 * u, y0, 1.2 * u, hb - y0); }
      g.FillStyle = m[2]; g.FillRect(cx - wb - u, hb - 1.8 * u, wb * 2 + 2 * u, 1.8 * u);
      if (trim != null) { g.FillStyle = trim; g.FillRect(cx - wb - u, hb - 2.3 * u, wb * 2 + 2 * u, 0.5 * u); }
      if (Starry(d.ArmorId)) { g.FillStyle = "#fff3b0"; for (int i = 0; i < 7; i++) g.FillRect(cx + Math.Sin(i * 2.3) * wb * 0.75, y0 + (hb - y0) * ((i * 0.37 + 0.1) % 1), 1.2 * u, 1.2 * u); }
      g.Restore();
    }
    if (look == "cape" && view == "back") {   // плащ на спине
      double cb = P.FY - 5 * u; double[] w1 = chest.At(top + 2 * u); double cw0 = (w1[2] - w1[1]) / 2 + u, cx = (w1[1] + w1[2]) / 2, cw = cw0 * 1.5, sw0 = Math.Sin(tNow * 2.1) * u;
      g.BeginPath(); g.MoveTo(cx - cw0, top); g.LineTo(cx + cw0, top);
      g.QuadraticCurveTo(cx + cw, (top + cb) / 2, cx + cw + sw0, cb);
      g.QuadraticCurveTo(cx, cb + 2.5 * u, cx - cw + sw0, cb);
      g.QuadraticCurveTo(cx - cw, (top + cb) / 2, cx - cw0, top); g.ClosePath();
      Gradient gr = g.CreateLinearGradient(cx - cw, 0, cx + cw, 0);
      gr.AddColorStop(0, m[1]); gr.AddColorStop(0.35, tint); gr.AddColorStop(0.6, Mix(tint, 255, 0.15)); gr.AddColorStop(1, m[1]);
      g.FillStyle = gr; g.Fill();
      g.Save(); g.Clip();
      g.StrokeStyle = m[1]; g.LineWidth = 0.8 * u;
      foreach (double k in CAPE_FOLDS) { g.BeginPath(); g.MoveTo(cx + k * cw0, top + 4 * u); g.LineTo(cx + k * cw, cb); g.Stroke(); }
      g.FillStyle = m[2]; g.FillRect(cx - cw - u, cb - 1.6 * u, cw * 2 + 2 * u, 1.6 * u);
      if (Starry(d.ArmorId)) { g.FillStyle = "#fff3b0"; for (int i = 0; i < 9; i++) g.FillRect(cx + Math.Sin(i * 2.3) * cw * 0.7, top + (cb - top) * ((i * 0.37 + 0.1) % 1), 1.2 * u, 1.2 * u); }
      g.Restore();
    }
    if (look == "cape" && a.Icon != "e_robe") {
      // накидка на плечах: повторяет плечи, чуть выступает за силуэт, низ скруглён
      Span mant = SpanPath(spans, BX, P.SY - 3 * u, P.SY + 5.5 * u, (k) => (tw + 2 * u) * (k < 0.55 ? 1 : Math.Sqrt(Math.Max(0.1, 1 - Math.Pow((k - 0.55) / 0.45, 2) * 0.7))), 1.5 * u);
      if (mant != null) {
        mant.Path(g); MetalFill(g, BX - tw, P.SY - 3 * u, BX + tw, P.SY + 6 * u, m);
        g.Save(); mant.Path(g); g.Clip();
        g.StrokeStyle = m[1]; g.LineWidth = 0.7 * u;
        foreach (double k in FOLDS3) { g.BeginPath(); g.MoveTo(BX + k * tw, P.SY - 2 * u); g.LineTo(BX + k * tw * 1.1, P.SY + 6 * u); g.Stroke(); }
        g.StrokeStyle = trim ?? m[2]; g.LineWidth = 1.6 * u; mant.Path(g); g.Stroke();
        g.Restore();
        if (view == "front") { g.FillStyle = "#e8c860"; g.BeginPath(); g.Arc(BX, P.SY + 3.5 * u, 1.4 * u, 0, U.TAU); g.Fill(); }
      }
    } else if (look != "cape") {
      // наплечники — на настоящих плечах (края тела на высоте плеч)
      double R = (look == "leather" ? 3.4 : 4.4) * u, y = P.SY + 1.2 * u; double[] sh = chest.At(y);
      if (view == "side") Pauldron(g, (sh[1] + sh[2]) / 2 + face * 0.4 * u, y, R * 1.05, m, u, look, trim);
      else { Pauldron(g, sh[1] + R * 0.45, y, R, m, u, look, trim); Pauldron(g, sh[2] - R * 0.45, y, R, m, u, look, trim); }
    }
  }
  static readonly double[] SIDES2 = { -1, 1 }, KABUTO_K2 = { 0.2, 0.38 }, HOOD_FOLDS = { -0.6, 0.6 };
  static readonly double[][] BOLT = { new[] { 0.1, -0.85 }, new[] { -0.25, -1.4 }, new[] { 0.02, -1.36 }, new[] { -0.12, -1.85 }, new[] { 0.32, -1.25 }, new[] { 0.06, -1.29 }, new[] { 0.28, -0.85 } };
  static void DressHead(Canvas c, ArmorDef hm, Dress d, Pts P, double u) {
    Ctx g = c.GetContext(); string tint = !string.IsNullOrEmpty(hm.Tint) ? hm.Tint : "#9aa4b4"; string[] m = Palette(tint); string L = !string.IsNullOrEmpty(hm.Look) ? hm.Look : "helm", view = d.View; double face = d.Face;
    double HX = P.HX, HY = P.HY, R = P.HR;
    // линия бровей: шлем закрывает голову до неё (со спины — ниже, почти до шеи)
    double BY = HY - R * (view == "back" ? -0.3 : 0.12);
    Action<double> capTop = (low) => {   // всё выше линии шлема (волосы, уши) — в цвет шлема по силуэту
      TintArea(c, (q) => { q.BeginPath(); q.Rect(HX - R * 1.45, HY - R * 3.2, R * 2.9, low - (HY - R * 3.2)); }, tint, HY - R * 1.5, low, true);
    };
    if (L == "helm" || L == "kabuto" || L == "horned" || L == "cap") {
      bool cap = L == "cap"; double k = cap ? 0.96 : 1.08, low = cap ? BY - R * 0.12 : BY, ry = R * (cap ? 0.9 : 1.08);
      capTop(low);
      // купол
      g.BeginPath(); g.Ellipse(HX, low, R * k, ry, 0, Math.PI, U.TAU); g.ClosePath(); MetalFill(g, HX - R, low - ry, HX + R * 0.6, low, m);
      if (!cap && view != "side") { g.FillStyle = m[2]; g.FillRect(HX - 0.5 * u, low - ry * 0.95, u, ry * 0.95); }   // гребень-ребро
      // обод
      g.FillStyle = m[1]; g.FillRect(HX - R * k, low - 1.5 * u, R * k * 2, 1.7 * u);
      g.FillStyle = m[2]; g.FillRect(HX - R * k, low - 1.5 * u, R * k * 2, 0.5 * u);
      if (cap) {
        if (view == "side") { g.FillStyle = m[1]; double x0 = face > 0 ? HX + R * 0.5 : HX - R * 1.4; g.FillRect(x0, low - 0.6 * u, R * 0.9, 1.8 * u); }   // козырёк
        g.FillStyle = m[2]; g.BeginPath(); g.Arc(HX, low - ry * 0.95, 1.2 * u, 0, U.TAU); g.Fill();
      }
      if (L == "helm" || L == "horned") {
        if (view == "front") {
          g.BeginPath(); g.Rect(HX - 0.8 * u, low, 1.6 * u, R * 0.55); MetalFill(g, HX - u, low, HX + u, low + R * 0.55, m);   // наносник
          g.Save(); g.GlobalCompositeOperation = "source-atop";   // нащёчники по форме щёк
          foreach (double sx in SIDES2) { g.BeginPath(); g.Rect(sx < 0 ? HX - R * 1.3 : HX + R * 0.62, low, R * 0.68, R * 0.78); MetalFill(g, HX - R, low, HX + R, low + R, m); }
          g.Restore();
        } else if (view == "side") {
          g.BeginPath(); g.Rect(HX + face * R * 0.88 - 0.8 * u, low, 1.6 * u, R * 0.5); MetalFill(g, HX, low, HX + u, low + R * 0.5, m);
          g.Save(); g.GlobalCompositeOperation = "source-atop";
          g.BeginPath(); g.Rect(face > 0 ? HX - R * 1.4 : HX + R * 0.3, low, R * 1.1, R * 0.75); MetalFill(g, HX - R, low, HX + R, low + R, m);
          g.Restore();
        } else {   // назатыльник
          g.BeginPath(); g.Rect(HX - R * 1.02, low, R * 2.04, R * 0.5); MetalFill(g, HX - R, low, HX + R, low + R * 0.5, m);
          g.FillStyle = m[1]; g.FillRect(HX - R * 1.02, low + R * 0.25, R * 2.04, 0.6 * u);
        }
      }
      if (L == "kabuto") {   // назатыльник-юбка и боковые отвороты
        Action<double, double, double, double> flap = (x0, x1, x2, x3) => {
          g.BeginPath(); g.MoveTo(x0, low); g.LineTo(x1, low); g.LineTo(x2, low + R * 0.55); g.LineTo(x3, low + R * 0.55); g.ClosePath(); MetalFill(g, x0, low, x2, low + R * 0.55, m);
          g.FillStyle = m[1]; foreach (double k2 in KABUTO_K2) g.FillRect(Math.Min(x0, x3), low + R * k2, Math.Abs(x2 - x3) + Math.Abs(x1 - x0), 0.6 * u);
        };
        if (view == "back") flap(HX - R * 1.1, HX + R * 1.1, HX + R * 1.55, HX - R * 1.55);
        else if (view == "side") { if (face > 0) flap(HX - R * 1.05, HX - R * 0.2, HX - R * 0.3, HX - R * 1.55); else flap(HX + R * 0.2, HX + R * 1.05, HX + R * 1.55, HX + R * 0.3); }
        else { flap(HX - R * 1.1, HX - R * 0.7, HX - R * 0.85, HX - R * 1.6); flap(HX + R * 0.7, HX + R * 1.1, HX + R * 1.6, HX + R * 0.85); }
        // золотые рога-кувагата
        g.StrokeStyle = "#f2c84a"; g.LineWidth = 1.7 * u; g.LineCap = "round";
        double[] sides = view == "side" ? new[] { face } : SIDES2;
        foreach (double sx in sides) { g.BeginPath(); g.MoveTo(HX + (view == "side" ? face * R * 0.6 : 0), low - R * 0.35); g.QuadraticCurveTo(HX + sx * R * 1.05, low - R * 0.6, HX + sx * R * 0.95, low - R * 1.75); g.Stroke(); }
        g.LineCap = "butt";
        if (view != "back") { g.FillStyle = "#f2c84a"; g.BeginPath(); g.Arc(HX + (view == "side" ? face * R * 0.6 : 0), low - R * 0.35, 1.5 * u, 0, U.TAU); g.Fill(); }
      }
      if (L == "horned") {   // рога
        double[] sides = view == "side" ? new[] { -face } : SIDES2;
        foreach (double sx in sides) {
          double bx = HX + sx * R * (view == "side" ? 0.2 : 0.7), by = low - R * 0.5;
          g.BeginPath(); g.MoveTo(bx - sx * R * 0.12, by + R * 0.12); g.QuadraticCurveTo(bx + sx * R * 1.15, by + R * 0.05, bx + sx * R * 0.95, by - R * 1.15);
          g.QuadraticCurveTo(bx + sx * R * 0.6, by - R * 0.15, bx + sx * R * 0.05, by - R * 0.2); g.ClosePath();
          Gradient gr = g.CreateLinearGradient(bx, by, bx + sx * R, by - R * 1.1); gr.AddColorStop(0, "#f0e6cc"); gr.AddColorStop(0.7, "#cdbb92"); gr.AddColorStop(1, "#4a3a2a");
          g.FillStyle = gr; g.Fill();
        }
      }
      if (hm.Crest == "wings") {
        double[] sides = view == "side" ? new[] { -face } : SIDES2;
        foreach (double sx in sides) for (int i = 0; i < 3; i++) {
          g.FillStyle = i == 1 ? "#ffffff" : m[2];
          g.BeginPath(); g.Ellipse(HX + sx * R * (0.95 + i * 0.18), low - R * (0.55 + i * 0.22), R * 0.42, R * 0.13, sx * (-0.5 - i * 0.35), 0, U.TAU); g.Fill();
        }
      } else if (hm.Crest == "flame") {
        double y0 = low - ry * 0.85;
        g.BeginPath(); g.MoveTo(HX - R * 0.4, y0 + R * 0.15); g.QuadraticCurveTo(HX - R * 0.45, y0 - R * 0.6, HX - R * 0.05, y0 - R * 0.95);
        g.QuadraticCurveTo(HX + R * 0.05, y0 - R * 0.45, HX + R * 0.2, y0 - R * 0.6); g.QuadraticCurveTo(HX + R * 0.5, y0 - R * 0.2, HX + R * 0.4, y0 + R * 0.15); g.ClosePath();
        g.FillStyle = "#ff8a2a"; g.Fill();
        g.BeginPath(); g.Ellipse(HX, y0 - R * 0.15, R * 0.16, R * 0.3, 0, 0, U.TAU); g.FillStyle = "#ffe07a"; g.Fill();
      } else if (hm.Crest == "bolt") {
        g.BeginPath();
        for (int i = 0; i < BOLT.Length; i++) { if (i != 0) g.LineTo(HX + BOLT[i][0] * R, low + BOLT[i][1] * R); else g.MoveTo(HX + BOLT[i][0] * R, low + BOLT[i][1] * R); }
        g.ClosePath();
        g.FillStyle = "#ffe24a"; g.Fill();
      }
    } else if (L == "hood") {
      Canvas Hc = Mk(c.Width, c.Height); Ctx q = Hc.GetContext();
      q.BeginPath(); q.Ellipse(HX, HY - R * 0.12, R * 1.3, R * 1.32, 0, 0, U.TAU);
      q.MoveTo(HX - R * 1.2, HY); q.LineTo(HX + R * 1.2, HY); q.LineTo(HX + P.SW * 1.25 + u, P.SY + 2 * u); q.LineTo(HX - P.SW * 1.25 - u, P.SY + 2 * u); q.ClosePath();
      MetalFill(q, HX - R, HY - R * 1.4, HX + R * 0.8, P.SY, new[] { tint, m[1], Mix(tint, 255, 0.3) });
      if (view == "back" || view == "side") {   // кончик капюшона
        double px = view == "side" ? HX - face * R * 0.9 : HX;
        q.BeginPath(); q.MoveTo(px - R * 0.35, HY - R * 1.1); q.QuadraticCurveTo(px - face * R * 0.6, HY - R * 1.75, px + R * 0.3 - face * R * 0.5, HY - R * 1.6); q.LineTo(px + R * 0.35, HY - R * 1.1); q.ClosePath(); q.FillStyle = tint; q.Fill();
      }
      if (view != "back") {   // вырез для лица и тень по его краю
        double fx = view == "side" ? HX + face * R * 0.55 : HX, rx = R * (view == "side" ? 0.55 : 0.72), fy = HY + R * 0.15;
        q.GlobalCompositeOperation = "destination-out"; q.BeginPath(); q.Ellipse(fx, fy, rx, R * 0.75, 0, 0, U.TAU); q.Fill();
        q.GlobalCompositeOperation = "source-atop"; q.StrokeStyle = m[1]; q.LineWidth = 1.6 * u; q.BeginPath(); q.Ellipse(fx, fy, rx + 0.6 * u, R * 0.75 + 0.6 * u, 0, 0, U.TAU); q.Stroke();
        q.GlobalCompositeOperation = "source-over";
      }
      q.Save(); q.GlobalCompositeOperation = "source-atop"; q.StrokeStyle = m[1]; q.LineWidth = 0.7 * u;   // складки
      foreach (double k in HOOD_FOLDS) { q.BeginPath(); q.MoveTo(HX + k * R, HY + R * 0.3); q.LineTo(HX + k * (P.SW + u), P.SY + u); q.Stroke(); }
      if (Starry(d.HelmetId)) { q.FillStyle = "#fff3b0"; for (int i = 0; i < 6; i++) q.FillRect(HX + Math.Sin(i * 2.1) * R * 1.05, HY - R * 1.1 + ((i * 0.41) % 1) * R * 1.6, 1.2 * u, 1.2 * u); }
      q.Restore();
      g.DrawImage(Hc, 0, 0);
    } else {   // венец, корона, нимб: обруч по голове
      double y = HY - R * (L == "crown" ? 0.55 : 0.35);
      g.Save(); g.GlobalCompositeOperation = "source-atop";
      g.FillStyle = m[1]; g.FillRect(HX - R * 1.5, y - 1.3 * u, R * 3, 2.6 * u);
      g.FillStyle = m[0]; g.FillRect(HX - R * 1.5, y - 1.3 * u, R * 3, 1.8 * u);
      g.FillStyle = m[2]; g.FillRect(HX - R * 1.5, y - 1.3 * u, R * 3, 0.6 * u);
      g.Restore();
      if (L == "crown") {
        int n = view == "side" ? 3 : 5;
        for (int i = 0; i < n; i++) {
          double x = HX + (i - (n - 1) / 2.0) * R * (view == "side" ? 0.5 : 0.42), hgt = R * (i == (n - 1) / 2.0 ? 0.62 : 0.45);
          g.BeginPath(); g.MoveTo(x - R * 0.2, y - 1.2 * u); g.LineTo(x, y - 1.2 * u - hgt); g.LineTo(x + R * 0.2, y - 1.2 * u); g.ClosePath();
          MetalFill(g, x - R * 0.2, y - hgt, x + R * 0.2, y, m);
          g.FillStyle = !string.IsNullOrEmpty(hm.Gem) ? hm.Gem : "#ff4a6a"; g.BeginPath(); g.Arc(x, y - 1.2 * u - hgt, 0.9 * u, 0, U.TAU); g.Fill();
        }
      }
      if (view != "back") {   // камень во лбу
        double gx = view == "side" ? HX + face * R * 0.8 : HX, s2 = 1.8 * u;
        g.BeginPath(); g.MoveTo(gx, y - s2); g.LineTo(gx + s2 * 0.75, y); g.LineTo(gx, y + s2); g.LineTo(gx - s2 * 0.75, y); g.ClosePath();
        g.FillStyle = !string.IsNullOrEmpty(hm.Gem) ? hm.Gem : "#5ad8ff"; g.Fill(); g.FillStyle = "#fff"; g.FillRect(gx - 0.5 * u, y - 0.9 * u, 0.7 * u, 0.7 * u);
      }
      if (L == "halo") {
        g.LineWidth = 1.8 * u; g.StrokeStyle = "#fff1a8";
        g.BeginPath(); g.Ellipse(HX, HY - R * 1.45, R * 0.85, R * 0.26, 0, 0, U.TAU); g.Stroke();
        g.LineWidth = 0.8 * u; g.StrokeStyle = m[0]; g.Stroke();
      }
    }
  }
  // Накидка за спиной (вид спереди и сбоку) у плащей и звёздных мантий: колышется отдельно от кадра.
  static void DrawCape(Ctx g, string id, string[] m, GearPts p, double H, string dir, double t) {
    bool side = dir == "left" || dir == "right"; double back = dir == "left" ? 1 : dir == "right" ? -1 : 0;
    double top = p.Sy - 2, bot = -H * 0.14;
    // в профиль плащ висит за спиной, между головой и центром тела (у сутулых героев голова далеко впереди)
    double cx = side ? p.Hx * 0.5 + back * p.Sw * 0.9 : p.Hx, w0 = side ? p.Sw * 0.9 : p.Sw * 1.05, w1 = side ? p.Sw * 1.25 : p.Sw * 1.6;
    double sway = Math.Sin(t * 2.1 + p.Hx) * 1.2;   // край плаща чуть колышется
    Action<double> shape = (o) => {
      g.BeginPath(); g.MoveTo(cx - w0 - o, top); g.LineTo(cx + w0 + o, top);
      g.QuadraticCurveTo(cx + w1 * 0.9 + o, (top + bot) / 2, cx + w1 + o + sway, bot + o);
      for (int i = 1; i <= 4; i++) { double x = cx + w1 + sway - (2 * w1) * i / 4; g.QuadraticCurveTo(x + w1 / 4, bot + o + (i % 2 != 0 ? 2 : -1), x - o * (i == 4 ? 1 : 0), bot + o); }
      g.QuadraticCurveTo(cx - w1 * 0.9 - o, (top + bot) / 2, cx - w0 - o, top); g.ClosePath();
    };
    g.FillStyle = "#1a1228"; shape(1); g.Fill();
    Gradient gr = g.CreateLinearGradient(cx - w1, 0, cx + w1, 0);
    gr.AddColorStop(0, m[1]); gr.AddColorStop(0.3, m[0]); gr.AddColorStop(0.7, m[0]); gr.AddColorStop(1, m[1]);
    g.FillStyle = gr; shape(0); g.Fill();
    g.StrokeStyle = m[1]; g.LineWidth = 0.9;
    for (int i = -1; i <= 1; i += 2) { g.BeginPath(); g.MoveTo(cx + i * w0 * 0.45, top + 3); g.LineTo(cx + i * w1 * 0.5 + sway * 0.5, bot - 1); g.Stroke(); }
    if (Starry(id)) { g.FillStyle = "#fff3b0"; for (int i = 0; i < 7; i++) g.FillRect(cx + Math.Sin(i * 2.3) * w1 * 0.7 - 0.7, top + (bot - top) * ((i * 0.37 + 0.1) % 1) - 0.7, 1.4, 1.4); }
  }
  // Поверх кадра — только накидка за спиной (phase 'back'); всё остальное надето в самом кадре.
  static void DrawGear(Ctx g, Subj e, SpriteFrame fr, double H, double bob, string phase) {
    GearVisual gv = e.GearVis; if (phase != "back" || gv == null || string.IsNullOrEmpty(gv.Armor)) return;
    string dir = !string.IsNullOrEmpty(e.Dir) ? e.Dir : "down"; ArmorDef ad = D.Armor[gv.Armor];
    if (ad == null || dir == "up" || LookOf(ad) != "cape" || ad.Icon == "e_robe") return;
    GearPts p = GearPoints(fr, H, bob); if (p == null) return;
    DrawCape(g, gv.Armor, Palette(!string.IsNullOrEmpty(ad.Tint) ? ad.Tint : "#3a5a9a"), p, H, dir, tNow);
  }
}

}
