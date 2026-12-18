// Мини-набор интерфейса поверх слоя рисования: деревянные рамки, кнопки, текст с переносом, нажатия.
// Работает «немедленно»: каждый кадр окно рисуется заново, кнопка сразу отвечает, нажата ли она.
// Цвета и размеры — из css/theme.css веб-версии. Координаты — в точках интерфейса (как CSS-пиксели).
using System;
using System.Collections.Generic;
using SkyArc.Gfx;

namespace SkyArc.Ui {

public struct Box {
  public double X, Y, W, H;
  public Box(double x, double y, double w, double h) { X = x; Y = y; W = w; H = h; }
  public bool Has(double px, double py) { return px >= X && py >= Y && px < X + W && py < Y + H; }
  public double R { get { return X + W; } }
  public double B { get { return Y + H; } }
  public double Cx { get { return X + W / 2; } }
  public double Cy { get { return Y + H / 2; } }
  public Box Inset(double d) { return new Box(X + d, Y + d, W - d * 2, H - d * 2); }
}

// Касание или мышь за кадр.
public struct Ptr {
  public int Id;
  public double X, Y;
  public bool Pressed, Held, Released;
}

public sealed class Kit {
  public const string Wd0 = "#1f140c", Wd1 = "#35251a", Wd2 = "#4d3626", Wd3 = "#7a5638", Tan = "#c99d68", Tan2 = "#ecc98f", Text = "#f6ead8", Muted = "#cdb79b", Gold = "#ffd76a";

  public Ctx G;
  public double Vw, Vh, Fs = 1;
  public readonly List<Ptr> Ptrs = new List<Ptr>();
  public double Wheel;            // прокрутка колесом мыши за кадр (в точках, вниз — плюс)
  public double MouseX = -1, MouseY = -1;   // курсор (для колеса над областью)
  // где указатель был нажат (для отличия касания от перетаскивания)
  readonly Dictionary<int, double[]> pressAt = new Dictionary<int, double[]>();
  public bool PressPos(int id, out double x, out double y) { double[] p; if (pressAt.TryGetValue(id, out p)) { x = p[0]; y = p[1]; return true; } x = y = 0; return false; }
  // Перетаскивание (сдвиг больше порога) забирает указатель у кнопки: кнопка не сработает, область прокрутится.
  public void Steal(int ptrId, string key) { capture[ptrId] = key; }
  // какой элемент захватил указатель при нажатии (до отпускания)
  readonly Dictionary<int, string> capture = new Dictionary<int, string>();
  readonly List<int> gone = new List<int>();
  public Action<string> Sound;   // щелчок кнопки

  // Начало кадра интерфейса: указатели этого кадра и масштаб (dpr — пикселей холста на точку).
  public void Begin(Ctx g, double vw, double vh, double dpr, double fs) {
    G = g; Vw = vw; Vh = vh; Fs = fs;
    for (int i = 0; i < Ptrs.Count; i++) if (Ptrs[i].Pressed) pressAt[Ptrs[i].Id] = new[] { Ptrs[i].X, Ptrs[i].Y };
    g.SetTransform(dpr, 0, 0, dpr, 0, 0);
    g.GlobalAlpha = 1; g.GlobalCompositeOperation = "source-over"; g.ImageSmoothingEnabled = true;
  }
  // Конец кадра: забыть указатели, которых больше нет.
  public void End() {
    gone.Clear();
    foreach (var kv in capture) {
      bool alive = false;
      for (int i = 0; i < Ptrs.Count; i++) if (Ptrs[i].Id == kv.Key && !Ptrs[i].Released) { alive = true; break; }
      if (!alive) gone.Add(kv.Key);
    }
    foreach (int id in gone) { capture.Remove(id); pressAt.Remove(id); }
    Wheel = 0;
  }
  public bool Captured(int ptrId) { return capture.ContainsKey(ptrId); }
  public string CaptureOf(int ptrId) { string k; return capture.TryGetValue(ptrId, out k) ? k : null; }

  // Список нажимаемых областей кадра (для тестов: автоматические нажатия по всем кнопкам окна).
  public List<KeyValuePair<string, Box>> Clickables;
  // Область забирает нажатия (игра под ней их не получит). Возвращает true в кадр отпускания внутри области.
  public bool Click(string key, Box r) {
    if (Clickables != null) Clickables.Add(new KeyValuePair<string, Box>(key, r));
    bool clicked = false;
    for (int i = 0; i < Ptrs.Count; i++) {
      var p = Ptrs[i];
      if (p.Pressed && r.Has(p.X, p.Y) && !capture.ContainsKey(p.Id)) capture[p.Id] = key;
      string k;
      if (p.Released && capture.TryGetValue(p.Id, out k) && k == key && r.Has(p.X, p.Y)) clicked = true;
    }
    return clicked;
  }
  // Держит ли кто-то элемент нажатым; id указателя — в ptrId.
  public bool Down(string key, out Ptr ptr) {
    for (int i = 0; i < Ptrs.Count; i++) {
      string k;
      if (capture.TryGetValue(Ptrs[i].Id, out k) && k == key && (Ptrs[i].Held || Ptrs[i].Pressed)) { ptr = Ptrs[i]; return true; }
    }
    ptr = default(Ptr);
    return false;
  }
  public bool Down(string key) { Ptr p; return Down(key, out p); }
  // Нажатие началось в этом кадре на этом элементе.
  public bool PressedNow(string key, Box r) {
    if (Clickables != null) Clickables.Add(new KeyValuePair<string, Box>(key, r));
    for (int i = 0; i < Ptrs.Count; i++) {
      var p = Ptrs[i];
      if (!p.Pressed || !r.Has(p.X, p.Y)) continue;
      string k;
      if (!capture.TryGetValue(p.Id, out k)) { capture[p.Id] = key; return true; }
      if (k == key) return true;
    }
    return false;
  }

  // ---------- шрифты ----------
  // Строка шрифта собирается один раз на размер и толщину: HUD и окна просят её десятки раз за кадр, новая строка каждый раз — мусор.
  readonly Dictionary<long, string> fontCache = new Dictionary<long, string>();
  public string Pix(double px) {
    double r = Math.Round(px * Fs * 100); long key = (long)r * 4096; string s;
    if (!fontCache.TryGetValue(key, out s)) fontCache[key] = s = Js.Str(r / 100) + "px \"Press Start 2P\"";
    return s;
  }
  public string Hand(double px, int weight = 600) {   // основной текст — читаемый шрифт (атлас mont)
    double r = Math.Round(px * Fs * 100); long key = (long)r * 4096 + 1 + (weight & 2047) * 2; string s;
    if (!fontCache.TryGetValue(key, out s)) fontCache[key] = s = weight + " " + Js.Str(r / 100) + "px \"Montserrat\"";
    return s;
  }

  // ---------- рисование ----------
  public void Rect(Box r, string color) { G.FillStyle = color; G.FillRect(r.X, r.Y, r.W, r.H); }
  // рамка «внутрь»: полоса толщиной t по краю прямоугольника
  public void Border(Box r, double t, string color) {
    G.FillStyle = color;
    G.FillRect(r.X, r.Y, r.W, t); G.FillRect(r.X, r.B - t, r.W, t);
    G.FillRect(r.X, r.Y + t, t, r.H - t * 2); G.FillRect(r.R - t, r.Y + t, t, r.H - t * 2);
  }
  // Деревянная пиксельная рамка (.pxframe): тёмный контур снаружи, светлая и тёмная полоски внутри.
  public void Frame(Box r, string fill = Wd1) {
    Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Wd0);
    Rect(r, fill);
    Border(r, 2, Tan);
    Border(r.Inset(2), 2, Wd0);
  }
  // Окно: рамка с уголками.
  public void Window(Box r) {
    Frame(r);
    double c = 12;
    foreach (var p in new[] { new[] { r.X - 9, r.Y - 9 }, new[] { r.R - 3, r.Y - 9 }, new[] { r.X - 9, r.B - 3 }, new[] { r.R - 3, r.B - 3 } }) {
      Rect(new Box(p[0] - 2, p[1] - 2, c + 4, c + 4), Wd0);
      Rect(new Box(p[0], p[1], c, c), Tan2);
    }
  }
  // затемнение экрана под окном
  public void Shade(double alpha = 0.7) { G.FillStyle = "rgba(5,3,10," + Js.Str(alpha) + ")"; G.FillRect(0, 0, Vw, Vh); }

  public void Label(string text, double x, double y, string font, string color, string align = "left", string baseline = "alphabetic", string shadow = null, double sd = 1) {
    if (string.IsNullOrEmpty(text)) return;
    G.Font = font; G.TextAlign = align; G.TextBaseline = baseline;
    if (shadow != null) { G.FillStyle = shadow; G.FillText(text, x + sd, y + sd); }
    G.FillStyle = color; G.FillText(text, x, y);
  }
  public double Measure(string text, string font) { G.Font = font; return G.MeasureText(text).Width; }

  readonly List<string> lines = new List<string>();
  // Разбить текст на строки по ширине (по словам; \n — принудительный перенос).
  public List<string> Wrap(string text, string font, double maxW) {
    lines.Clear();
    if (string.IsNullOrEmpty(text)) return lines;
    G.Font = font;
    foreach (string para in text.Split('\n')) {
      string cur = "";
      foreach (string word in para.Split(' ')) {
        string tryLine = cur.Length == 0 ? word : cur + " " + word;
        if (cur.Length > 0 && G.MeasureText(tryLine).Width > maxW) { lines.Add(cur); cur = word; } else cur = tryLine;
      }
      lines.Add(cur);
    }
    return lines;
  }
  // Текст с переносом; возвращает высоту блока.
  public double Para(string text, double x, double y, double w, string font, double lineH, string color, string align = "left", string shadow = null) {
    var ls = Wrap(text, font, w);
    double tx = align == "center" ? x + w / 2 : align == "right" ? x + w : x;
    for (int i = 0; i < ls.Count; i++) Label(ls[i], tx, y + i * lineH, font, color, align, "top", shadow);
    return ls.Count * lineH;
  }
  public double ParaHeight(string text, double w, string font, double lineH) { return Wrap(text, font, w).Count * lineH; }

  // Кнопка окна (.btn): три горизонтальные полосы — блик, основной цвет, тень. kind: tan, go, alt, danger, cyan, zc.
  public bool Button(string key, Box r, string label, string kind = "tan", bool disabled = false, double size = 18) {
    string top, mid, bot, ink;
    switch (kind) {
      case "go": top = "#ffe08a"; mid = "#f0b02a"; bot = "#c4820e"; ink = "#3a2206"; break;
      case "alt": top = "#7fb0ff"; mid = "#3d74c8"; bot = "#2a5296"; ink = "#ffffff"; break;
      case "danger": top = "#ff8a8a"; mid = "#c8383e"; bot = "#962228"; ink = "#ffffff"; break;
      case "cyan": top = "#a8f4ff"; mid = "#33c3d6"; bot = "#1f8ea0"; ink = "#062a30"; break;
      case "zc": top = "#d0a8ff"; mid = "#8c55d8"; bot = "#6a3cae"; ink = "#ffffff"; break;
      default: top = Tan2; mid = Tan; bot = "#8a6440"; ink = "#2a1a0c"; break;
    }
    bool clicked = !disabled && Click(key, r);
    bool down = !disabled && Down(key);
    double dy = down ? 1 : 0;
    G.GlobalAlpha = disabled ? 0.45 : 1;
    Rect(new Box(r.X - 2, r.Y - 2 + dy, r.W + 4, r.H + 4), Wd0);
    Rect(new Box(r.X, r.Y + dy, r.W, r.H), mid);
    Rect(new Box(r.X, r.Y + dy, r.W, Math.Round(r.H * 0.15)), top);
    Rect(new Box(r.X, r.Y + dy + r.H - Math.Round(r.H * 0.18), r.W, Math.Round(r.H * 0.18)), bot);
    if (down) { G.FillStyle = "rgba(255,255,255,0.18)"; G.FillRect(r.X, r.Y + dy, r.W, r.H); }
    Label(label, r.Cx, r.Cy + dy, Hand(size, 600), ink, "center", "middle");
    G.GlobalAlpha = 1;
    if (clicked && Sound != null) Sound("click");
    return clicked;
  }
}

}
