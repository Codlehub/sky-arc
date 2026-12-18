// Своя раскладка кнопок боя и джойстика (как src/ui/layout.js): игрок перетаскивает кнопки и меняет их размер.
// settings.layout: { btn: { atk: { x, y, s }, … }, joy: { mode: "float" | "fixed", x, y, s } }; x, y — центр в долях экрана,
// s — размер (1 — как по умолчанию). Пустой btn — раскладка по умолчанию. Формат общий с веб-версией (одно сохранение).
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SkyArc.Gfx;
using static SkyArc.Core.I18n;

namespace SkyArc.Ui {

public sealed partial class Hud {
  public JObject Layout;   // settings.layout (Settings.Extra["layout"]); null — по умолчанию
  const double SMIN = 0.6, SMAX = 1.8;
  // кнопки: ключ раскладки → размер и место по умолчанию (как в ActBox: размер, отступ справа, отступ снизу, ширина)
  static readonly Dictionary<string, double[]> BTN = new Dictionary<string, double[]> {
    { "atk", new double[] { 104, 16, 14, 0 } }, { "dodge", new double[] { 54, 126, 98, 0 } }, { "skill", new double[] { 66, 132, 16, 0 } },
    { "ult", new double[] { 58, 210, 14, 0 } }, { "pot", new double[] { 48, 196, 86, 0 } }, { "swap", new double[] { 62, 26, 132, 84 } },
  };
  static readonly string[] BTN_ORDER = { "atk", "skill", "ult", "swap", "dodge", "pot" };

  JObject LBtn(string id) { var b = Layout != null ? Layout["btn"] as JObject : null; return b != null ? b[id] as JObject : null; }
  bool LCustom { get { var b = Layout != null ? Layout["btn"] as JObject : null; return b != null && b.Count > 0; } }
  JObject LJoy { get { return Layout != null ? Layout["joy"] as JObject : null; } }
  static double N(JToken t, double def) { return t != null && (t.Type == JTokenType.Float || t.Type == JTokenType.Integer) ? (double)t : def; }

  // Кнопка по ключу: своя раскладка — центр и размер из неё, иначе — место по умолчанию у правого нижнего угла.
  Box ActBox(string id) {
    var d = BTN[id];
    var b = LCustom ? LBtn(id) : null;
    if (b == null) return ActBox(d[0], d[1], d[2], d[3]);
    double k = N(b["s"], 1) * BtnScale, h = d[0] * k, w = (d[3] > 0 ? d[3] : d[0]) * k;
    return new Box(N(b["x"], 0.5) * K.Vw - w / 2, N(b["y"], 0.5) * K.Vh - h / 2, w, h);
  }
  // Джойстик: закреплённый — на своём месте; размер — из раскладки.
  bool JoyFixed { get { var j = LJoy; return j != null && (string)j["mode"] == "fixed"; } }
  double JoyS { get { var j = LJoy; return j != null ? N(j["s"], 1) : 1; } }

  // ---------- правка раскладки поверх игры ----------
  public bool Editing;
  string edSel = "atk", edDrag; int edPtr = int.MinValue; double edSx, edSy, edX, edY;
  // Начать правку: раскладка по умолчанию переводится в доли экрана, чтобы дальше двигать.
  public void BeginEdit(JObject layout) {
    Layout = layout;
    if (!(Layout["btn"] is JObject)) Layout["btn"] = new JObject();
    if (!(Layout["joy"] is JObject)) Layout["joy"] = new JObject { ["mode"] = "float", ["x"] = 0.15, ["y"] = 0.7, ["s"] = 1 };
    var btn = (JObject)Layout["btn"];
    bool custom = btn.Count > 0;
    foreach (var id in BTN_ORDER) {
      if (btn[id] is JObject) continue;
      var d = BTN[id]; var r = ActBox(d[0], d[1], d[2], d[3]);
      btn[id] = new JObject { ["x"] = r.Cx / K.Vw, ["y"] = r.Cy / K.Vh, ["s"] = 1 };
    }
    if (!custom) foreach (var id in BTN_ORDER) ((JObject)btn[id])["s"] = 1;
    Editing = true; edSel = "atk"; edDrag = null; edPtr = int.MinValue;
  }
  // Кадр правки: полупрозрачное затемнение, кнопки на своих местах, рамка у выбранной, сверху — панель.
  // Возвращает true, когда нажали «Готово».
  public bool EditFrame() {
    var g = K.G;
    K.Shade(0.45);
    var joy = (JObject)Layout["joy"]; var btn = (JObject)Layout["btn"];
    Func<string, JObject> P = (id) => id == "joy" ? joy : (JObject)btn[id];
    // джойстик
    double js = 60 * N(joy["s"], 1), jx = N(joy["x"], 0.15) * K.Vw, jy = N(joy["y"], 0.7) * K.Vh;
    g.FillStyle = "rgba(255,255,255,0.1)"; g.BeginPath(); g.Arc(jx, jy, js, 0, Math.PI * 2); g.Fill();
    g.StrokeStyle = edSel == "joy" ? "#ffd23f" : "rgba(255,255,255,0.5)"; g.LineWidth = edSel == "joy" ? 4 : 2; g.Stroke();
    K.Label((string)joy["mode"] == "fixed" ? T("джойстик") : T("джойстик: где коснулись"), jx, jy, K.Hand(14, 600), "#ffffff", "center", "middle", "#000000");
    var joyBox = new Box(jx - js, jy - js, js * 2, js * 2);
    // кнопки
    var names = new Dictionary<string, string> { { "atk", T("Атака") }, { "skill", T("Навык") }, { "ult", T("Ульта") }, { "swap", T("Смена") }, { "dodge", T("Скачок") }, { "pot", T("Зелье") } };
    var boxes = new Dictionary<string, Box>();
    foreach (var id in BTN_ORDER) {
      var b = ActBox(id); boxes[id] = b;
      if (id == "swap") K.Frame(b, "rgba(31,20,12,0.7)"); else Round(b, null, null, false);
      K.Label(names[id], b.Cx, b.Cy, K.Hand(13, 700), "#ffffff", "center", "middle", "#000000");
      if (id == edSel) { g.StrokeStyle = "#ffd23f"; g.LineWidth = 3; g.StrokeRect(b.X - 4, b.Y - 4, b.W + 8, b.H + 8); }
    }
    // панель сверху
    double bw = Math.Min(K.Vw - 20, 760), bx = K.Vw / 2 - bw / 2, by = 8;
    var bar = new Box(bx, by, bw, 46);
    K.Frame(bar, "rgba(31,20,12,0.95)");
    double x = bar.X + 10, h = 32, y = bar.Cy - h / 2;
    K.Label(T("Перетащите кнопки и джойстик"), x, bar.Cy, K.Hand(14, 700), Kit.Tan2, "left", "middle");
    x += Math.Min(220, K.Measure(T("Перетащите кнопки и джойстик"), K.Hand(14, 700)) + 12);
    bool done = false;
    var p = P(edSel); double s = N(p["s"], 1);
    if (K.Button("le:minus", new Box(x, y, 34, h), "−", "tan", s <= SMIN + 1e-9, 18)) p["s"] = Math.Max(SMIN, Math.Round((s - 0.1) * 10) / 10);
    x += 38;
    K.Label(Js.Str(Math.Round(N(p["s"], 1) * 100)) + "%", x + 28, bar.Cy, K.Pix(10), "#ffffff", "center", "middle");
    x += 58;
    if (K.Button("le:plus", new Box(x, y, 34, h), "+", "tan", s >= SMAX - 1e-9, 18)) p["s"] = Math.Min(SMAX, Math.Round((s + 0.1) * 10) / 10);
    x += 42;
    string jm = (string)joy["mode"] == "fixed" ? T("Джойстик: закреплён") : T("Джойстик: плавающий");
    double jw = K.Measure(jm, K.Hand(14, 600)) + 20;
    if (K.Button("le:joy", new Box(x, y, jw, h), jm, "tan", false, 14)) { joy["mode"] = (string)joy["mode"] == "fixed" ? "float" : "fixed"; edSel = "joy"; }
    x += jw + 6;
    double rw = K.Measure(T("Сбросить"), K.Hand(14, 600)) + 20;
    if (K.Button("le:reset", new Box(x, y, rw, h), T("Сбросить"), "tan", false, 14)) {
      Layout["btn"] = new JObject(); Layout["joy"] = new JObject { ["mode"] = "float", ["x"] = 0.15, ["y"] = 0.7, ["s"] = 1 };
      BeginEdit(Layout); return false;
    }
    x += rw + 6;
    if (K.Button("le:done", new Box(Math.Min(x, bar.R - 96), y, 86, h), T("Готово"), "go", false, 15)) done = true;
    // перетаскивание: нажатие по кнопке или джойстику — выбрать и тянуть
    foreach (var ptr in K.Ptrs) {
      if (ptr.Pressed && edPtr == int.MinValue && !bar.Has(ptr.X, ptr.Y)) {
        string hit = null;
        foreach (var id in BTN_ORDER) if (boxes[id].Has(ptr.X, ptr.Y)) hit = id;
        if (hit == null && joyBox.Has(ptr.X, ptr.Y)) hit = "joy";
        if (hit != null) { edSel = hit; edDrag = hit; edPtr = ptr.Id; edSx = ptr.X; edSy = ptr.Y; edX = N(P(hit)["x"], 0.5); edY = N(P(hit)["y"], 0.5); K.PressedNow("le:drag", new Box(ptr.X - 1, ptr.Y - 1, 2, 2)); }
      }
      if (ptr.Id == edPtr && edDrag != null) {
        var q = P(edDrag);
        q["x"] = Math.Min(0.97, Math.Max(0.03, edX + (ptr.X - edSx) / K.Vw));
        q["y"] = Math.Min(0.97, Math.Max(0.05, edY + (ptr.Y - edSy) / K.Vh));
        if (ptr.Released) { edPtr = int.MinValue; edDrag = null; }
      }
    }
    if (done) Editing = false;
    return done;
  }
}

}
