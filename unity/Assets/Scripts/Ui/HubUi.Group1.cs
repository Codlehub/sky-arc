// Группа 1 — «мастерские хаба»: кузнец (panelSmith), алтарь сундуков (panelChests + rollAnim), магазин zCoin
// (panelZShop, buyZPack, confirmTestPurchase → окно «zpay»), справочник стихий и бестиарий (panelElements, codexBody, elChip).
// Здесь — подключение окон к HubUi, общие помощники группы (кнопка в своём блоке, строка «фишек») и кузнец.
// Сундуки и магазин — HubUi.Group1.Chests.cs, справочник — HubUi.Group1.Codex.cs.
// Все поля и помощники группы начинаются с g1/G1, чтобы не пересечься с другими группами в общем partial-классе.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  // ---------- подключение ----------
  static partial void RegisterGroup1(List<string> l) { l.Add("smith"); l.Add("chests"); l.Add("zshop"); l.Add("zpay"); l.Add("gate"); l.Add("elements"); }

  partial void OpenGroup1(string action, Body obj, ref bool ok) {
    switch (action) {
      case "smith": case "chests": case "elements": Open = action; ok = true; break;
      case "zshop": G1EnsurePayments(); Open = action; ok = true; break;
    }
  }
  partial void DrawGroup1(ref bool drawn) {
    switch (Open) {
      case "smith": DrawSmith(); drawn = true; break;
      case "chests": DrawChests(); drawn = true; break;
      case "zshop": DrawZShop(); drawn = true; break;
      case "zpay": DrawZPay(); drawn = true; break;
      case "gate": DrawGate(); drawn = true; break;
      case "elements": DrawElements(); drawn = true; break;
    }
  }
  // Как onPanelClose в JS: окно оплаты закрыли без ответа — это отмена; лента сундука ещё крутится — показать итог сразу
  // (в JS таймер сообщения срабатывает и после закрытия окна).
  partial void CloseGroup1() {
    if (g1PayCb != null) { var cb = g1PayCb; g1PayCb = null; g1PaySku = null; cb(false); }
    if (g1Roll != null) { if (!g1Roll.Revealed) G1Reveal(g1Roll); g1Roll = null; }
  }
  // Автотест: анимации окон группы идут по кадрам (ленте сундука хватает нескольких кадров); «zpay» открывается покупкой пакета.
  partial void PrepareTestGroup1(string name, ref bool done, ref bool ok) {
    if (name != "smith" && name != "chests" && name != "zshop" && name != "zpay" && name != "gate" && name != "elements") return;
    g1FrameClock = true;
    if (name == "gate") { done = true; G1AdultGate(() => Switch("zshop"), () => Switch("zshop")); ok = Open == "gate"; return; }
    if (name != "zpay") return;
    done = true;
    if (Game.World == null || Game.World.Kind != "hub") Game.StartHub();
    if (!OpenPanel("zshop", null)) { ok = false; return; }
    var packs = D.Sys.ZcoinPacks;
    if (packs.Count == 0 || !Payments.Available()) { ok = false; return; }
    G1BuyZPack(packs[0].Sku);
    ok = Open == "zpay";
  }

  // ---------- часы анимаций группы ----------
  static readonly System.Diagnostics.Stopwatch g1Watch = System.Diagnostics.Stopwatch.StartNew();
  bool g1FrameClock;        // для автотестов: каждый кадр окна — 0.6 с
  double g1FakeT;
  double G1Now() { return g1FrameClock ? g1FakeT : g1Watch.Elapsed.TotalSeconds; }
  void G1Tick() { if (g1FrameClock) g1FakeT += 0.6; }

  // ---------- общие помощники группы ----------
  // Кнопка внутри своего блока (P.Block): нажатие — только в видимой части окна (через P.HitBox), вид — как Kit.Button.
  bool G1Btn(string key, Box r, string label, string kind = "tan", bool disabled = false, double size = 16) {
    bool clicked = !disabled && P.HitBox(key, r);
    bool down = !disabled && P.DownBox(key);
    string top, mid, bot, ink;
    switch (kind) {
      case "go": top = "#ffe08a"; mid = "#f0b02a"; bot = "#c4820e"; ink = "#3a2206"; break;
      case "alt": top = "#7fb0ff"; mid = "#3d74c8"; bot = "#2a5296"; ink = "#ffffff"; break;
      case "danger": top = "#ff8a8a"; mid = "#c8383e"; bot = "#962228"; ink = "#ffffff"; break;
      case "zc": top = "#d0a8ff"; mid = "#8c55d8"; bot = "#6a3cae"; ink = "#ffffff"; break;
      default: top = Kit.Tan2; mid = Kit.Tan; bot = "#8a6440"; ink = "#2a1a0c"; break;
    }
    double dy = down ? 1 : 0;
    K.G.GlobalAlpha = disabled ? 0.45 : 1;
    K.Rect(new Box(r.X - 2, r.Y - 2 + dy, r.W + 4, r.H + 4), Kit.Wd0);
    K.Rect(new Box(r.X, r.Y + dy, r.W, r.H), mid);
    K.Rect(new Box(r.X, r.Y + dy, r.W, Math.Round(r.H * 0.15)), top);
    K.Rect(new Box(r.X, r.Y + dy + r.H - Math.Round(r.H * 0.18), r.W, Math.Round(r.H * 0.18)), bot);
    if (down) K.Rect(new Box(r.X, r.Y + dy, r.W, r.H), "rgba(255,255,255,0.18)");
    K.Label(label, r.Cx, r.Cy + dy, K.Hand(size, 600), ink, "center", "middle");
    K.G.GlobalAlpha = 1;
    if (clicked) Snd("click");
    return clicked;
  }
  double G1BtnW(string label, double size = 16) { return Math.Max(54, K.Measure(label, K.Hand(size, 600)) + 22); }

  // Строка из слов и «фишек» с переносом по ширине: фишка — плашка с фоном (стихия .elc, материал .mat), может нажиматься.
#pragma warning disable 0649   // значок и нажатие у фишек сейчас не задаются (были у материалов рецепта), рисование их поддерживает
  sealed class G1Tok {
    public string Text, Color, Bg, Key; public bool Bold; public double Size = 15; public IImage Icon; public Action Tap;
  }
#pragma warning restore 0649
  static G1Tok G1T(string text, string color = null, bool bold = false, double size = 15) { return new G1Tok { Text = text, Color = color, Bold = bold, Size = size }; }
  // elChip: название стихии на её цвете, тёмным жирным.
  G1Tok G1El(string k, double size = 14) { var e = D.Elements[k]; return new G1Tok { Text = e != null ? e.Name : k, Color = "#111111", Bg = e != null ? e.Color : "#888888", Bold = true, Size = size }; }
  // Фишки стихий через разделитель; пустой список — «—».
  void G1Els(List<G1Tok> o, IList<string> ks, string sep = " ", string none = "—") {
    if (ks == null || ks.Count == 0) { o.Add(G1T(none, Kit.Muted)); return; }
    for (int i = 0; i < ks.Count; i++) { if (i > 0) o.Add(G1T(sep, Kit.Text, true)); o.Add(G1El(ks[i])); }
  }
  // Раскладка: draw = false — только высота. Слова текста переносятся по пробелам, фишки — целиком.
  double G1Flow(IList<G1Tok> toks, double x, double y, double w, bool draw, double lineK = 1.45) {
    if (toks == null || toks.Count == 0) return 0;
    var items = new List<G1Tok>(); var ws = new List<double>();
    foreach (var t in toks) {
      if (t.Bg != null) { items.Add(t); ws.Add(G1ChipW(t)); continue; }
      if (string.IsNullOrEmpty(t.Text)) continue;
      int st = 0;
      for (int k = 0; k <= t.Text.Length; k++) {
        if (k == t.Text.Length || t.Text[k] == ' ') {
          string s = t.Text.Substring(st, Math.Min(t.Text.Length, k + 1) - st);
          if (s.Length > 0) { var wt = new G1Tok { Text = s, Color = t.Color, Bold = t.Bold, Size = t.Size }; items.Add(wt); ws.Add(K.Measure(s, K.Hand(t.Size, t.Bold ? 700 : 500))); }
          st = k + 1;
        }
      }
    }
    double total = 0, cy = y; int i0 = 0;
    while (i0 < items.Count) {
      double lw = 0, lh = 0; int i1 = i0;
      while (i1 < items.Count && (i1 == i0 || lw + ws[i1] <= w + 0.5)) { lw += ws[i1]; lh = Math.Max(lh, G1TokH(items[i1], lineK)); i1++; }
      if (draw) {
        double cx = x;
        for (int k = i0; k < i1; k++) { G1DrawTok(items[k], cx, cy, ws[k], lh); cx += ws[k]; }
      }
      cy += lh; total += lh; i0 = i1;
    }
    return total;
  }
  double G1ChipW(G1Tok t) { return K.Measure(t.Text, K.Hand(t.Size, t.Bold ? 800 : 600)) + 12 + (t.Icon != null ? t.Size + 4 : 0); }
  static double G1TokH(G1Tok t, double lineK) { return t.Bg != null ? Math.Max(t.Size * lineK, t.Size + 10) : t.Size * lineK; }
  void G1DrawTok(G1Tok t, double x, double y, double w, double lh) {
    double my = y + lh / 2;
    if (t.Bg == null) { K.Label(t.Text, x, my, K.Hand(t.Size, t.Bold ? 700 : 500), t.Color ?? Kit.Text, "left", "middle"); return; }
    var r = new Box(x, my - (t.Size + 6) / 2, w - 4, t.Size + 6);
    K.Rect(r, t.Bg);
    double tx = r.X + 4;
    if (t.Icon != null && t.Icon.Width > 0) { double s = t.Size, k = s / Math.Max(t.Icon.Width, t.Icon.Height); K.G.DrawImage(t.Icon, tx + (s - t.Icon.Width * k) / 2, my - t.Icon.Height * k / 2, t.Icon.Width * k, t.Icon.Height * k); tx += s + 4; }
    else if (t.Icon != null) tx += t.Size + 4;
    K.Label(t.Text, tx, my, K.Hand(t.Size, t.Bold ? 800 : 600), t.Color ?? "#111111", "left", "middle");
    if (t.Tap != null && P.HitBox(t.Key ?? ("tok_" + t.Text), r)) t.Tap();
  }
  // Абзац из фишек отдельным блоком окна.
  void G1FlowBlock(string key, List<G1Tok> toks, double padL = 0) {
    double w = P.Inner - padL, h = G1Flow(toks, 0, 0, w, false);
    if (h <= 0) return;
    P.Block(key, h, (b) => G1Flow(toks, b.X + padL, b.Y, w, true));
  }

  // Строка как .irow, но описание — строка фишек; alpha — бледная (ещё не найдено), dark — силуэт (filter: brightness(0)).
  double G1RowH(double w, List<G1Tok> sub) { double tw = Math.Max(80, w - 60 - 12); return Math.Max(52, 7 + 22 + (sub != null ? G1Flow(sub, 0, 0, tw, false, 1.35) : 0) + 7); }
  void G1Row(Box b, IImage icon, bool dark, string title, string titleColor, List<G1Tok> sub, double alpha = 1) {
    K.G.GlobalAlpha = alpha;
    // строка в стиле журнала заданий: тёплый градиент, тонкая рамка, плитка под иконкой
    K.Rect(new Box(b.X, b.B, b.W, 2), Kit.Wd0);
    var grd = K.G.CreateLinearGradient(0, b.Y, 0, b.B); grd.AddColorStop(0, "#4d3626"); grd.AddColorStop(1, "#3f2c1f");
    K.G.FillStyle = grd; K.G.FillRect(b.X, b.Y, b.W, b.H); K.Border(b, 1, "rgba(122,86,56,0.6)");
    var ib = new Box(b.X + 10, b.Cy - 21, 42, 42);
    K.Rect(ib, "#3a2819"); K.Border(ib, 2, "rgba(201,157,104,0.55)");
    if (icon != null && icon.Width > 0) {
      double k = 34.0 / Math.Max(icon.Width, icon.Height);
      if (dark) K.G.Filter = "brightness(0)";
      K.G.DrawImage(icon, ib.Cx - icon.Width * k / 2, ib.Cy - icon.Height * k / 2, icon.Width * k, icon.Height * k);
      if (dark) K.G.Filter = "none";
    }
    double tx = b.X + 60, tw = Math.Max(80, b.W - 60 - 12);
    K.Label(title, tx, b.Y + 18, K.Hand(17, 700), titleColor ?? Kit.Text, "left", "middle");
    if (sub != null) G1Flow(sub, tx, b.Y + 29, tw, true, 1.35);
    K.G.GlobalAlpha = 1;
  }

  // Ряд кнопок справа с переносом (как .btnrow под строкой предмета).
  void G1BtnRow(string key, List<string> labels, List<string> kinds, List<Action> acts, double size = 15) {
    double W = P.Inner - 12, h = 32, gap = 8;
    var ws = new List<double>(); foreach (var l in labels) ws.Add(Math.Min(W, G1BtnW(l, size)));
    // строки справа налево
    var rows = new List<List<int>>(); var cur = new List<int>(); double lw = 0;
    for (int i = 0; i < labels.Count; i++) {
      if (cur.Count > 0 && lw + gap + ws[i] > W) { rows.Add(cur); cur = new List<int>(); lw = 0; }
      lw += (cur.Count > 0 ? gap : 0) + ws[i]; cur.Add(i);
    }
    if (cur.Count > 0) rows.Add(cur);
    double H = rows.Count * (h + gap) - gap + 4;
    P.Block(key, H, (b) => {
      double y = b.Y + 2;
      foreach (var row in rows) {
        double rw = 0; foreach (int i in row) rw += ws[i]; rw += gap * (row.Count - 1);
        double x = b.R - 12 - rw;
        foreach (int i in row) {
          if (G1Btn(key + "_" + i, new Box(x, y, ws[i], h), labels[i], kinds[i], false, size)) acts[i]();
          x += ws[i] + gap;
        }
        y += h + gap;
      }
    });
  }
  // Где взять материал (в JS — подсказка title у материала рецепта): враги с этой добычей или «сундуки и боссы», и этаж.
  string G1MatSource(string m) {
    double f = D.Materials[m].Floor;
    var who = new List<string>();
    foreach (var kv in D.Enemies) if (kv.Value.Drops.Exists((d) => d.Id == m)) who.Add(kv.Value.Name);
    return (who.Count > 0 ? string.Join(", ", who.GetRange(0, Math.Min(2, who.Count))) : T("сундуки и боссы")) + T(" (этаж ") + Js.Str(f) + ")";
  }
}

}
