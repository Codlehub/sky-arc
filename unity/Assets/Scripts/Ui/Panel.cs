// Окно хаба или данжа как в веб-версии (#panel .panelBox): деревянная рамка, заголовок «– Название –», подзаголовок,
// крестик, прокручиваемое тело. Содержимое раскладывается сверху вниз вызовами Head / Tabs / Row / Text / Buttons / Cards —
// каждый кадр заново (немедленный режим), поэтому окно всегда показывает текущее состояние профиля.
//
// Цветной текст — разметка RichText: [c=#ffcf4a]…[/c] — цвет, [b]…[/b] — жирный, [s=13]…[/s] — размер, \n — перенос.
using System;
using System.Collections.Generic;
using SkyArc.Gfx;

namespace SkyArc.Ui {

// Плитка предмета в лавке (Panel.Tiles).
public sealed class ShopTile {
  public string Key, Id, Name, Price, Badge, Color;
  public IImage Icon;
  public bool Dim, Mark;
  public object Tag;
}

public sealed class TabDef {
  public string Key, Name;
  public bool Locked;
  public TabDef(string key, string name, bool locked = false) { Key = key; Name = name; Locked = locked; }
}

// Виджет справа в строке предмета: подпись («×3», «эт.2») или кнопка.
public sealed class RowWidget {
  public string Text, Kind = "tan", Key;
  public bool Button, Disabled;
  public Action OnClick;
  public static RowWidget Label(string text) { return new RowWidget { Text = text }; }
  public static RowWidget Btn(string key, string text, Action onClick, string kind = "tan", bool disabled = false) { return new RowWidget { Key = key, Text = text, Button = true, OnClick = onClick, Kind = kind, Disabled = disabled }; }
}

public static class RichText {
  struct Run { public string Text; public string Color; public bool Bold; public double Size; public bool Break; }
  static readonly List<Run> runs = new List<Run>();
  static readonly List<Run> words = new List<Run>();

  static void Parse(string s, string color, double size) {
    runs.Clear();
    var cs = new Stack<string>(); var ss = new Stack<double>(); bool bold = false;
    cs.Push(color); ss.Push(size);
    int i = 0; var cur = new System.Text.StringBuilder();
    Action flush = () => { if (cur.Length > 0) { runs.Add(new Run { Text = cur.ToString(), Color = cs.Peek(), Bold = bold, Size = ss.Peek() }); cur.Clear(); } };
    while (i < s.Length) {
      char ch = s[i];
      if (ch == '\n') { flush(); runs.Add(new Run { Break = true }); i++; continue; }
      if (ch == '[') {
        int j = s.IndexOf(']', i);
        if (j > i) {
          string tag = s.Substring(i + 1, j - i - 1);
          bool known = true;
          if (tag.StartsWith("c=", StringComparison.Ordinal)) { flush(); cs.Push(tag.Substring(2)); }
          else if (tag == "/c") { flush(); if (cs.Count > 1) cs.Pop(); }
          else if (tag == "b") { flush(); bold = true; }
          else if (tag == "/b") { flush(); bold = false; }
          else if (tag.StartsWith("s=", StringComparison.Ordinal)) { flush(); ss.Push(Js.Num(tag.Substring(2))); }
          else if (tag == "/s") { flush(); if (ss.Count > 1) ss.Pop(); }
          else known = false;
          if (known) { i = j + 1; continue; }
        }
      }
      cur.Append(ch); i++;
    }
    flush();
  }
  // Убрать разметку (для измерения коротких надписей).
  public static string Plain(string s) {
    if (string.IsNullOrEmpty(s) || s.IndexOf('[') < 0) return s ?? "";
    Parse(s, "#fff", 10);
    var sb = new System.Text.StringBuilder();
    foreach (var r in runs) sb.Append(r.Break ? "\n" : r.Text);
    return sb.ToString();
  }

  // Нарисовать (draw = false — только измерить); возвращает высоту. Перенос по словам в пределах maxW.
  public static double Draw(Kit K, string s, double x, double y, double maxW, double size, string color, string align = "left", bool draw = true, double lineK = 1.25) {
    if (string.IsNullOrEmpty(s)) return 0;
    Parse(s, color, size);
    // слова с пробелами после них
    words.Clear();
    foreach (var r in runs) {
      if (r.Break) { words.Add(r); continue; }
      int st = 0;
      for (int k = 0; k <= r.Text.Length; k++) {
        if (k == r.Text.Length || r.Text[k] == ' ') {
          string w = r.Text.Substring(st, Math.Min(r.Text.Length, k + 1) - st);
          if (w.Length > 0) words.Add(new Run { Text = w, Color = r.Color, Bold = r.Bold, Size = r.Size });
          st = k + 1;
        }
      }
    }
    var line = new List<Run>(); var lineW = new List<double>();
    double cy = y, lw = 0, lh = size * lineK, total = 0;
    Action<bool> emit = (last) => {
      if (draw && line.Count > 0) {
        double sx = align == "center" ? x + (maxW - lw) / 2 : align == "right" ? x + maxW - lw : x;
        for (int k = 0; k < line.Count; k++) {
          var r = line[k];
          K.Label(r.Text, sx, cy + lh / 2, K.Hand(r.Size, r.Bold ? 700 : 500), r.Color, "left", "middle");
          sx += lineW[k];
        }
      }
      cy += lh; total += lh; line.Clear(); lineW.Clear(); lw = 0; lh = size * lineK;
    };
    foreach (var w in words) {
      if (w.Break) { emit(false); continue; }
      double ww = K.Measure(w.Text, K.Hand(w.Size, w.Bold ? 700 : 500));
      if (lw + ww > maxW + 0.5 && line.Count > 0) {
        // хвостовой пробел предыдущего слова не нужен
        emit(false);
      }
      line.Add(w); lineW.Add(ww); lw += ww;
      lh = Math.Max(lh, w.Size * lineK);
    }
    if (line.Count > 0) emit(true);
    return total;
  }
}

public sealed class Panel {
  readonly Kit K;
  public Action<string> Sound;
  public Action OnClose;
  Box win, body;
  double y;           // курсор раскладки (от верха тела, без прокрутки)
  readonly Dictionary<string, double> scrollOf = new Dictionary<string, double>();
  string name;
  double scroll, contentH;
  bool open;
  public bool IsOpen { get { return open; } }
  public double Inner { get { return body.W; } }
  public double BodyH { get { return body.H; } }

  public Panel(Kit kit) { K = kit; }

  public void ResetScroll(string panelName) { scrollOf.Remove(panelName); }

  // Начало окна: wide — широкое (как .panelBox.wide). Возвращает false, если окно закрыли крестиком.
  public void Begin(string panelName, bool wide = false, double height = 0) {
    name = panelName; open = true;
    double w = Math.Min(wide ? 1040 : 520, K.Vw * 0.94);
    double h = height > 0 ? Math.Min(height, K.Vh - 20) : K.Vh - (K.Vh < 450 ? 16 : 60);
    win = new Box(Math.Round(K.Vw / 2 - w / 2), Math.Round(K.Vh / 2 - h / 2), w, h);
    K.Window(win);
    body = new Box(win.X + 16, win.Y + 14, win.W - 32, win.H - 26);
    if (!scrollOf.TryGetValue(name, out scroll)) scroll = 0;
    y = 0;
    K.G.Save();
    K.G.BeginPath(); K.G.Rect(body.X - 4, body.Y - 2, body.W + 8, body.H + 4); K.G.Clip();
  }

  // Нижняя полоса окна вне прокрутки (закреплённый подвал): вызвать сразу после Begin/Head, нарисовать полосу по
  // возвращённому прямоугольнику и затем ClipBody — дальше блоки идут над ней и прокручиваются.
  public Box Footer(double h) {
    var f = new Box(body.X, body.B - h, body.W, h);
    body = new Box(body.X, body.Y, body.W, Math.Max(40, body.H - h - 8));
    K.G.Restore(); K.G.Save();   // подвал рисуется без обрезки по телу окна
    return f;
  }
  public void ClipBody() { K.G.BeginPath(); K.G.Rect(body.X - 4, body.Y - 2, body.W + 8, body.H + 4); K.G.Clip(); }

  // Конец окна: прокрутка по колесу и перетаскиванию, полоса прокрутки.
  public void End() {
    K.G.Restore();
    contentH = y;
    double max = Math.Max(0, contentH - body.H);
    // колесо над окном
    if (K.Wheel != 0 && body.Has(K.MouseX, K.MouseY)) scroll += K.Wheel;
    // перетаскивание: указатель, нажатый внутри тела и сдвинутый больше чем на 8 точек
    foreach (var p in K.Ptrs) {
      double px, py;
      if (!K.PressPos(p.Id, out px, out py) || !body.Has(px, py)) continue;
      string cap = K.CaptureOf(p.Id);
      string mine = "_scroll_" + name;
      if (cap != mine && (p.Held || p.Pressed) && Math.Abs(p.Y - py) > 8) { K.Steal(p.Id, mine); last[p.Id] = p.Y; continue; }
      double ly;
      if (cap == mine && last.TryGetValue(p.Id, out ly)) { scroll -= p.Y - ly; last[p.Id] = p.Y; }
      if (p.Released) last.Remove(p.Id);
    }
    scroll = Math.Max(0, Math.Min(max, scroll));
    scrollOf[name] = scroll;
    if (max > 0) {
      double th = Math.Max(30, body.H * body.H / contentH), ty = body.Y + (body.H - th) * scroll / max;
      K.Rect(new Box(body.R + 4, body.Y, 4, body.H), "rgba(0,0,0,0.35)");
      K.Rect(new Box(body.R + 4, ty, 4, th), Kit.Tan);
    }
    // нажатия по окну не уходят в игру и не закрывают его
    K.Click("_panel_" + name, win);
    open = false;
  }
  readonly Dictionary<int, double> last = new Dictionary<int, double>();

  // Прямоугольник очередного блока в координатах экрана (с учётом прокрутки).
  Box Next(double h, double gap = 8) { var b = new Box(body.X, body.Y + y - scroll, body.W, h); y += h + gap; return b; }
  bool Visible(Box b) { return b.B >= body.Y - 4 && b.Y <= body.B + 4; }
  // Нажатие засчитывается только внутри видимой части тела.
  bool Hit(string key, Box b) {
    var vis = Clip(b);
    return vis.W > 0 && vis.H > 0 && K.Click(name + ":" + key, vis);
  }
  Box Clip(Box b) {
    double y0 = Math.Max(b.Y, body.Y), y1 = Math.Min(b.B, body.B);
    return new Box(b.X, y0, b.W, Math.Max(0, y1 - y0));
  }
  void Snd(string n) { if (Sound != null) Sound(n); }

  // ---------- окно с вкладками слева (как .p-settings в веб-версии) ----------
  // Верхняя полоса: «назад» (ключ backBtn_0) и заголовок, справа — info; слева — вкладки (ключи «~<key>_<вкладка>»);
  // снизу — полоса foot (рисует вызывающий в переданном прямоугольнике, ключи — FootButton). Дальше тело справа, как обычно.
  // Возвращает true, если нажали «назад».
  public Box Pane;   // правая панель окна с вкладками (paneW > 0): карточка выбранного предмета
  public bool BeginSide(string panelName, string title, string info, string tabsKey, IList<TabDef> tabs, string on, Action<string> pick, Action<Box> foot, double paneW = 0) {
    name = panelName; open = true;
    double w = Math.Min(1120, K.Vw * 0.96), h = Math.Min(680, K.Vh * 0.94);
    win = new Box(Math.Round(K.Vw / 2 - w / 2), Math.Round(K.Vh / 2 - h / 2), w, h);
    K.Window(win);
    var inner = win.Inset(4);
    bool small = K.Vh < 460 || K.Vw < 760;
    double topH = small ? 42 : 54, footH = small ? 44 : 54, navW = small ? 132 : 180;
    // верхняя полоса
    var top = new Box(inner.X, inner.Y, inner.W, topH);
    K.Rect(top, "#241810"); K.Rect(new Box(top.X, top.B - 2, top.W, 2), "#5e432b");
    var bb = new Box(top.X + 12, top.Cy - 17, 54, 34);
    bool back = K.Button(name + ":backBtn_0", bb, "←", "go", false, 20);
    K.Label(title, bb.R + 16, top.Cy, K.Pix(small ? 13 : 17), Kit.Tan2, "left", "middle", Kit.Wd0, 2);
    if (!string.IsNullOrEmpty(info)) K.Label(info, top.R - 14, top.Cy, K.Hand(14, 500), "#c9b89a", "right", "middle");
    // нижняя полоса
    var fb = new Box(inner.X, inner.B - footH, inner.W, footH);
    K.Rect(fb, "#241810"); K.Rect(new Box(fb.X, fb.Y, fb.W, 2), "#5e432b");
    // вкладки слева: активная — золотая плашка со стрелкой в сторону содержимого
    var nav = new Box(inner.X, top.B, navW, fb.Y - top.B);
    K.Rect(nav, "#1a110a"); K.Rect(new Box(nav.R - 2, nav.Y, 2, nav.H), "#3b2a1c");
    double ty = nav.Y + 10, th = small ? 34 : 42;
    string tf = K.Hand(small ? 15 : 18, 600);
    foreach (var t in tabs) {
      var r = new Box(nav.X + (small ? 6 : 10), ty, nav.W - (small ? 6 : 10), th);
      if (t.Key == on) {
        double a = 14;
        K.G.FillStyle = "#f0b02a"; K.G.BeginPath(); K.G.MoveTo(r.X, r.Y); K.G.LineTo(r.R - a, r.Y); K.G.LineTo(r.R, r.Cy); K.G.LineTo(r.R - a, r.B); K.G.LineTo(r.X, r.B); K.G.ClosePath(); K.G.Fill();
        K.Rect(new Box(r.X, r.Y, r.W - a, Math.Round(th * 0.15)), "#ffe08a"); K.Rect(new Box(r.X, r.B - Math.Round(th * 0.18), r.W - a, Math.Round(th * 0.18)), "#c4820e");
      } else if (K.Down(name + ":~" + tabsKey + "_" + t.Key)) K.Rect(r, "#2a1d14");
      // длинное название: мельче шрифт, а если и так не влезает — в две строки
      string ink = t.Key == on ? "#3a2206" : "#d9c39a"; double room = r.W - 24 - (t.Key == on ? 10 : 0);
      string f2 = tf; for (double fs2 = small ? 15 : 18; fs2 > 12 && K.Measure(t.Name, f2) > room; fs2 -= 1) f2 = K.Hand(fs2 - 1, 600);
      if (K.Measure(t.Name, f2) <= room) K.Label(t.Name, r.X + 12, r.Cy, f2, ink, "left", "middle");
      else { var ls = K.Wrap(t.Name, f2, room); K.Label(ls[0], r.X + 12, r.Cy - 8, f2, ink, "left", "middle"); if (ls.Count > 1) K.Label(ls[1], r.X + 12, r.Cy + 8, f2, ink, "left", "middle"); }
      if (K.Click(name + ":~" + tabsKey + "_" + t.Key, r) && t.Key != on) { Snd("click"); if (pick != null) pick(t.Key); }
      ty += th + 4;
    }
    if (foot != null) foot(fb);
    double pw = paneW > 0 ? Math.Min(paneW, inner.W * 0.36) : 0;
    Pane = new Box(inner.R - pw, top.B, pw, fb.Y - top.B);
    if (pw > 0) { K.Rect(Pane, "#1a110a"); K.Rect(new Box(Pane.X, Pane.Y, 2, Pane.H), "#3b2a1c"); }
    body = new Box(nav.R + (small ? 10 : 20), top.B + 6, inner.R - pw - nav.R - (small ? 22 : 40), fb.Y - top.B - 12);
    if (!scrollOf.TryGetValue(name, out scroll)) scroll = 0;
    y = 0;
    K.G.Save();
    K.G.BeginPath(); K.G.Rect(body.X - 4, body.Y - 2, body.W + 8, body.H + 4); K.G.Clip();
    return back;
  }
  // Нарисовать правую панель (вне прокрутки тела); кнопки в ней — PaneButton.
  public void InPane(Action<Box> draw) {
    if (Pane.W <= 0) return;
    K.G.Restore();
    draw(Pane.Inset(10));
    K.G.Save(); K.G.BeginPath(); K.G.Rect(body.X - 4, body.Y - 2, body.W + 8, body.H + 4); K.G.Clip();
  }
  public bool PaneButton(string key, Box r, string label, string kind = "go", bool disabled = false, double size = 17) { return K.Button(name + ":" + key, r, label, kind, disabled, size); }
  // Сетка плиток предметов (значок в круге цвета редкости, название, цена, метка); возвращает ключ нажатой или null.
  public string Tiles(IList<ShopTile> tiles, string sel) {
    bool small = K.Vh < 460 || K.Vw < 760;
    double tw = small ? 88 : 108, th = small ? 104 : 126, gap = 10;
    int cols = Math.Max(1, (int)((body.W + gap) / (tw + gap)));
    tw = (body.W - (cols - 1) * gap) / cols;
    int rows = (tiles.Count + cols - 1) / cols;
    if (rows == 0) return null;
    var b = Next(rows * (th + gap) - gap, 10);
    string hit = null;
    for (int i = 0; i < tiles.Count; i++) {
      var t = tiles[i];
      var r = new Box(b.X + (i % cols) * (tw + gap), b.Y + (i / cols) * (th + gap), tw, th);
      if (!Visible(r)) continue;
      bool on = t.Key == sel;
      K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0); K.Rect(r, K.Down(name + ":" + t.Key) ? "#3a2a1c" : "#24180f");
      K.Border(r, on || t.Mark ? 3 : 2, on ? "#f0b02a" : t.Mark ? "#7dff8a" : "#4d3626");
      double cr = small ? 22 : 28, cx = r.Cx, cy = r.Y + 10 + cr;
      K.G.GlobalAlpha = t.Dim ? 0.5 : 1;
      K.G.FillStyle = t.Color ?? "#5e432b"; K.G.BeginPath(); K.G.Arc(cx, cy, cr + 3, 0, Math.PI * 2); K.G.Fill();
      K.G.FillStyle = "#0f0905"; K.G.BeginPath(); K.G.Arc(cx, cy, cr, 0, Math.PI * 2); K.G.Fill();
      if (t.Icon != null && t.Icon.Width > 0) { double k = cr * 1.5 / Math.Max(t.Icon.Width, t.Icon.Height); K.G.DrawImage(t.Icon, cx - t.Icon.Width * k / 2, cy - t.Icon.Height * k / 2, t.Icon.Width * k, t.Icon.Height * k); }
      K.G.GlobalAlpha = 1;
      if (!string.IsNullOrEmpty(t.Badge)) K.Label(t.Badge, r.R - 6, r.Y + 10, K.Hand(12, 700), "#ffe08a", "right", "middle", "#000000", 1);
      if (t.Mark) K.Label("✓", r.X + 8, r.Y + 11, K.Hand(15, 700), "#7dff8a", "left", "middle");
      var lines = K.Wrap(t.Name ?? "", K.Hand(small ? 12 : 13, 600), r.W - 8);
      for (int l = 0; l < Math.Min(2, lines.Count); l++) K.Label(lines[l], r.Cx, cy + cr + 12 + l * 14, K.Hand(small ? 12 : 13, 600), "#f3e6cf", "center", "middle");
      if (!string.IsNullOrEmpty(t.Price)) K.Label(t.Price, r.Cx, r.B - 11, K.Pix(small ? 9 : 10), t.Dim ? "#9c8a6c" : "#ffd23f", "center", "middle");
      if (Hit(t.Key, r)) hit = t.Key;
    }
    if (hit != null) Snd("click");
    return hit;
  }
  // Кнопка нижней полосы окна с вкладками (ключ <окно>:<key>_0, как у Button).
  public bool FootButton(string key, Box r, string label, string kind = "tan") { return K.Button(name + ":" + key + "_0", r, label, kind, false, K.Vh < 460 ? 14 : 16); }

  // Заголовок раздела по центру, с линиями по сторонам.
  public void Sec(string title) {
    var b = Next(30, 6);
    if (!Visible(b)) return;
    string f = K.Hand(18, 700);
    double tw = K.Measure(title, f);
    K.Label(title, b.Cx, b.Cy, f, Kit.Tan2, "center", "middle");
    double l = Math.Max(0, b.W / 2 - tw / 2 - 14);
    if (l > 10) { K.Rect(new Box(b.X + l * 0.25, b.Cy - 1, l * 0.75, 2), "#5e432b"); K.Rect(new Box(b.R - l, b.Cy - 1, l * 0.75, 2), "#5e432b"); }
  }
  // Пояснение мелким шрифтом под строкой.
  public void Hint(string text) {
    if (string.IsNullOrEmpty(text)) return;
    double h = RichText.Draw(K, text, 0, 0, body.W - 24, 14, "#b5a487", "left", false);
    var b = Next(h, 6);
    if (Visible(b)) RichText.Draw(K, text, b.X + 12, b.Y, b.W - 24, 14, "#b5a487");
  }
  // Плашка строки настройки: подпись слева, справа — элементы (их рисует вызывающий в прямоугольнике right).
  Box RowBox(string label, double rightW, bool dim, out Box right) {
    var b = Next(44, 6);
    right = new Box(b.R - 10 - rightW, b.Cy - 16, rightW, 32);
    if (!Visible(b)) return b;
    K.G.GlobalAlpha = dim ? 0.45 : 1;
    K.Rect(b, "rgba(31,20,12,0.6)"); K.Border(b, 2, "#3b2a1c");
    RichText.Draw(K, label, b.X + 12, b.Cy - 10, b.W - rightW - 34, 17, "#f3e6cf");
    K.G.GlobalAlpha = 1;
    return b;
  }
  void Seg(Box r, string[] opts, int cur, bool dim) {
    K.G.GlobalAlpha = dim ? 0.45 : 1;
    K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0);
    double w = r.W / opts.Length;
    for (int i = 0; i < opts.Length; i++) {
      var c = new Box(r.X + i * w, r.Y, w - (i < opts.Length - 1 ? 2 : 0), r.H);
      if (i == cur) { K.Rect(c, "#f0b02a"); K.Rect(new Box(c.X, c.Y, c.W, Math.Round(c.H * 0.15)), "#ffe08a"); K.Rect(new Box(c.X, c.B - Math.Round(c.H * 0.18), c.W, Math.Round(c.H * 0.18)), "#c4820e"); }
      else K.Rect(c, "#2a1d14");
      K.Label(opts[i], c.Cx, c.Cy, K.Hand(16, 600), i == cur ? "#3a2206" : "#9c8a6c", "center", "middle");
    }
    K.G.GlobalAlpha = 1;
  }
  // Строка «подпись — Выкл. | Вкл.»: нажатие по переключателю меняет значение (возвращает новое); неактивная не нажимается.
  public bool Switch(string key, string label, bool value, bool disabled = false, string hint = null) {
    Box right;
    var b = RowBox(label, 170, disabled, out right);
    if (Visible(b)) Seg(right, new[] { OffText, OnText }, value ? 1 : 0, disabled);
    bool hit = !disabled && Visible(b) && Hit(key, right);
    Hint(hint);
    if (hit) { Snd("click"); return !value; }
    return value;
  }
  public string OffText = "Выкл.", OnText = "Вкл.";
  // Строка с выбором одного из значений; возвращает номер нажатого или −1 (ключи key_0, key_1…).
  public int Choice(string key, string label, string[] opts, int cur) {
    Box right;
    double cw = opts.Length * 62;
    var b = RowBox(label, cw, false, out right);
    if (!Visible(b)) return -1;
    Seg(right, opts, cur, false);
    double w = right.W / opts.Length;
    for (int i = 0; i < opts.Length; i++) if (Hit(key + "_" + i, new Box(right.X + i * w, right.Y, w, right.H)) && i != cur) { Snd("click"); return i; }
    return -1;
  }
  // Карточки-пресеты в ряд: значок, название, пояснение; выбранная подсвечена. Возвращает номер нажатой или −1 (key_0…).
  public int Presets(string key, string[][] cards, int cur) {
    int n = cards.Length, hit = -1;
    bool small = K.Vh < 460 || K.Vw < 760;
    double h = small ? 74 : 112;
    var b = Next(h, 10);
    double cw = (b.W - (n - 1) * 12) / n;
    for (int i = 0; i < n; i++) {
      var r = new Box(b.X + i * (cw + 12), b.Y, cw, h);
      if (!Visible(r)) continue;
      bool sel = i == cur;
      K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0); K.Rect(r, "#2a1d14"); K.Border(r, sel ? 3 : 2, sel ? "#f0b02a" : "#5e432b");
      K.Label(cards[i][0], r.Cx, r.Y + (small ? 18 : 24), K.Hand(small ? 22 : 28, 600), sel ? "#ffd23f" : "#d9c39a", "center", "middle");
      K.Label(cards[i][1], r.Cx, r.Y + (small ? 44 : 54), K.Hand(18, 700), "#f3e6cf", "center", "middle");
      if (!small && cards[i].Length > 2) RichText.Draw(K, cards[i][2], r.X + 8, r.Y + 68, r.W - 16, 13, "#b5a487", "center");
      if (Hit(key + "_" + i, r)) hit = i;
    }
    if (hit >= 0) Snd("click");
    return hit;
  }
  // ---------- блоки ----------
  // Заголовок «– title –», подзаголовок (разметка), крестик закрытия.
  public bool Head(string title, string sub = null, bool close = true) {
    bool closed = false;
    var b = Next(30, 2);
    K.Label("– " + title + " –", b.Cx, b.Y + 4, K.Pix(K.Vh < 420 ? 14 : 17), Kit.Tan2, "center", "top", Kit.Wd0, 2);
    if (close) {
      var x = new Box(win.R - 46, win.Y + 10, 34, 34);
      K.Rect(new Box(x.X - 2, x.Y - 2, 38, 38), Kit.Wd0); K.Rect(x, Kit.Tan); K.Rect(new Box(x.X, x.B - 3, 34, 3), "#8a6440");
      K.Label("✕", x.Cx, x.Cy, K.Hand(17, 700), Kit.Wd0, "center", "middle");
      if (K.Click("_x_" + name, x)) { Snd("click"); closed = true; if (OnClose != null) OnClose(); }
    }
    if (!string.IsNullOrEmpty(sub)) {
      double h = RichText.Draw(K, sub, 0, 0, body.W - 60, 16, Kit.Muted, "center", false);
      var sb = Next(h, 6);
      if (Visible(sb)) RichText.Draw(K, sub, sb.X + 30, sb.Y, body.W - 60, 16, Kit.Muted, "center");
    } else y += 6;
    return closed;
  }

  // Ряд вкладок (переносится по ширине). small — мелкие; sub — подвкладки (темнее).
  public void Tabs(string key, IList<TabDef> tabs, string on, Action<string> pick, bool small = false, bool sub = false) {
    double fs = small ? 15 : 17, padX = small ? 9 : 13, h = small ? 26 : 32, gap = 6;
    string font = K.Hand(fs, 600);
    // раскладка по строкам
    double x = 0, rows = 1;
    var xs = new double[tabs.Count]; var rs = new int[tabs.Count]; var ws = new double[tabs.Count];
    for (int i = 0; i < tabs.Count; i++) {
      ws[i] = K.Measure(tabs[i].Name, font) + padX * 2;
      if (x > 0 && x + ws[i] > body.W) { x = 0; rows++; }
      xs[i] = x; rs[i] = (int)rows - 1; x += ws[i] + gap;
    }
    var b = Next(rows * (h + gap) - gap, 10);
    for (int i = 0; i < tabs.Count; i++) {
      var t = tabs[i];
      var r = new Box(b.X + xs[i], b.Y + rs[i] * (h + gap), ws[i], h);
      if (!Visible(r)) continue;
      bool isOn = t.Key == on;
      K.G.GlobalAlpha = t.Locked ? 0.45 : 1;
      K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0);
      if (isOn && !sub) { K.Rect(r, "#f0b02a"); K.Rect(new Box(r.X, r.Y, r.W, r.H * 0.15), "#ffe08a"); K.Rect(new Box(r.X, r.B - r.H * 0.18, r.W, r.H * 0.18), "#c4820e"); }
      else { K.Rect(r, isOn ? "#c4820e" : sub ? "#2a1c12" : Kit.Wd2); K.Rect(new Box(r.X, r.B - 3, r.W, 3), "#2a1c12"); }
      K.Label(t.Name, r.Cx, r.Cy, font, isOn ? "#3a2206" : Kit.Tan2, "center", "middle");
      K.G.GlobalAlpha = 1;
      if (Hit("~" + key + "_" + t.Key, r)) { Snd("click"); if (pick != null) pick(t.Key); }   // «~» — вкладка (автотест обходит их отдельно)
    }
  }

  // Строка предмета (.irow): иконка, название (цвет редкости), метка, строки описания (разметка), справа — подписи и кнопки.
  public void Row(string key, IImage icon, string title, string titleColor, string desc, IList<RowWidget> right = null, string tag = null, string glyph = null) {
    // ширина правой части
    double rw = 0;
    var widths = new List<double>();
    if (right != null) foreach (var w in right) {
      double ww = w.Button ? Math.Max(54, K.Measure(w.Text, K.Hand(16, 600)) + 22) : K.Measure(w.Text, K.Hand(16, 700)) + 4;
      widths.Add(ww); rw += ww + 8;
    }
    double tx = 12 + 38 + 10, tw = Math.Max(80, body.W - tx - 12 - rw);
    double dh = string.IsNullOrEmpty(desc) ? 0 : RichText.Draw(K, desc, 0, 0, tw, 15, "#c9c0dc", "left", false, 1.2);
    double h = Math.Max(52, 7 + 22 + dh + 7);
    var b = Next(h, 6);
    if (!Visible(b)) return;
    K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "#2a1d14"); K.Border(b, 2, "#5e432b");
    var ib = new Box(b.X + 12, b.Cy - 19, 38, 38);
    K.Rect(ib, "rgba(31,20,12,0.53)");
    if (icon != null && icon.Width > 0) { double k = 34.0 / Math.Max(icon.Width, icon.Height); K.G.DrawImage(icon, ib.Cx - icon.Width * k / 2, ib.Cy - icon.Height * k / 2, icon.Width * k, icon.Height * k); }
    else if (!string.IsNullOrEmpty(glyph)) K.Label(glyph, ib.Cx, ib.Cy, K.Hand(24, 600), "#ffffff", "center", "middle");
    double ty = b.Y + 7;
    string tf = K.Hand(17, 700);
    K.Label(title, b.X + tx, ty + 11, tf, titleColor ?? Kit.Text, "left", "middle");
    if (!string.IsNullOrEmpty(tag)) K.Label(tag, b.X + tx + K.Measure(title, tf) + 8, ty + 11, K.Hand(14, 700), Kit.Gold, "left", "middle");
    if (dh > 0) RichText.Draw(K, desc, b.X + tx, ty + 22, tw, 15, "#c9c0dc", "left", true, 1.2);
    // правая часть
    if (right != null) {
      double x = b.R - 12;
      for (int i = right.Count - 1; i >= 0; i--) {
        var w = right[i]; double ww = widths[i]; x -= ww;
        if (w.Button) {
          var bb = new Box(x, b.Cy - 16, ww, 32);
          var vis = Clip(bb);
          // кнопка, наполовину уехавшая за край окна, не нажимается
          bool clicked = K.Button(name + ":" + key + ":" + (w.Key ?? i.ToString()), bb, w.Text, w.Kind, w.Disabled || vis.H < bb.H * 0.6, 16);
          if (clicked && w.OnClick != null) w.OnClick();
        } else K.Label(w.Text, x + ww, b.Cy, K.Hand(16, 700), Kit.Muted, "right", "middle");
        x -= 8;
      }
    }
  }

  // Абзац (разметка).
  public void Text(string text, double size = 16, string color = null, string align = "left") {
    if (string.IsNullOrEmpty(text)) return;
    double h = RichText.Draw(K, text, 0, 0, body.W, size, color ?? Kit.Text, align, false);
    var b = Next(h, 6);
    if (Visible(b)) RichText.Draw(K, text, b.X, b.Y, b.W, size, color ?? Kit.Text, align);
  }
  // Подзаголовок раздела.
  public void Section(string title) {
    var b = Next(24, 4);
    if (Visible(b)) K.Label(title, b.X, b.Cy, K.Hand(17, 700), Kit.Tan2, "left", "middle");
  }
  public void Gap(double h) { y += h; }

  // Ряд кнопок одинаковой ширины; возвращает индекс нажатой или −1.
  public int Buttons(string key, string[] labels, string[] kinds = null, bool[] disabled = null, double h = 40, double size = 17) {
    int n = labels.Length, hit = -1;
    var b = Next(h, 8);
    if (!Visible(b)) return -1;
    double bw = (b.W - (n - 1) * 8) / n;
    for (int i = 0; i < n; i++) {
      var r = new Box(b.X + i * (bw + 8), b.Y, bw, h);
      bool dis = disabled != null && disabled[i];
      if (Clip(r).H < 10) continue;
      if (K.Button(name + ":" + key + "_" + i, r, labels[i], kinds != null ? kinds[i] : "tan", dis, size)) hit = i;
    }
    return hit;
  }
  public bool Button(string key, string label, string kind = "tan", bool disabled = false, double h = 44, double size = 18) {
    return Buttons(key, new[] { label }, new[] { kind }, new[] { disabled }, h, size) == 0;
  }

  // Сетка карточек (.rcard): draw рисует содержимое карточки в её прямоугольнике; возвращает индекс нажатой или −1.
  public int Cards(string key, int count, int cols, double cardH, Action<int, Box> draw, Func<int, bool> enabled = null) {
    int hit = -1;
    cols = Math.Max(1, cols);
    int rows = (count + cols - 1) / cols;
    var b = Next(rows * (cardH + 10) - 10, 10);
    double cw = (b.W - (cols - 1) * 10) / cols;
    for (int i = 0; i < count; i++) {
      var r = new Box(b.X + (i % cols) * (cw + 10), b.Y + (i / cols) * (cardH + 10), cw, cardH);
      if (!Visible(r)) continue;
      bool en = enabled == null || enabled(i);
      bool down = K.Down(name + ":" + key + "_" + i);
      K.G.GlobalAlpha = en ? 1 : 0.55;
      K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0); K.Rect(r, down ? "#3a2a1c" : "#2a1d14"); K.Border(r, 2, down ? Kit.Gold : "#5e432b");
      draw(i, r);
      K.G.GlobalAlpha = 1;
      if (en && Hit(key + "_" + i, r)) hit = i;
    }
    return hit;
  }

  // Переключатель «галочка + подпись».
  public bool Toggle(string key, string label, bool value) {
    double h = Math.Max(26, RichText.Draw(K, label, 0, 0, body.W - 30, 16, Kit.Text, "left", false));
    var b = Next(h, 6);
    if (!Visible(b)) return value;
    K.Rect(new Box(b.X, b.Y + 3, 20, 20), Kit.Wd0); K.Rect(new Box(b.X + 2, b.Y + 5, 16, 16), value ? Kit.Gold : Kit.Wd2);
    if (value) K.Label("✓", b.X + 10, b.Y + 13, K.Hand(15, 700), Kit.Wd0, "center", "middle");
    RichText.Draw(K, label, b.X + 28, b.Y + 2, b.W - 30, 16, Kit.Text);
    if (Hit(key, b)) { Snd("click"); return !value; }
    return value;
  }

  // Ползунок 0…1 с подписью и процентами.
  public double Slider(string key, string label, double v) {
    var b = Next(28, 6);
    if (!Visible(b)) return v;
    K.Label(label, b.X, b.Cy, K.Hand(16, 600), Kit.Text, "left", "middle");
    var track = new Box(b.X + 150, b.Cy - 4, b.W - 150 - 56, 8);
    K.Rect(new Box(track.X - 2, track.Y - 2, track.W + 4, track.H + 4), Kit.Wd0); K.Rect(track, Kit.Wd2);
    K.Rect(new Box(track.X, track.Y, track.W * v, track.H), Kit.Tan);
    K.Rect(new Box(track.X + track.W * v - 5, track.Y - 6, 10, 20), Kit.Tan2);
    K.Label(Js.Str(Math.Round(v * 100)) + "%", b.R, b.Cy, K.Pix(10), Kit.Muted, "right", "middle");
    var hit = new Box(track.X - 10, b.Y, track.W + 20, b.H);
    Hit(key, hit);
    Ptr p;
    if (K.Down(name + ":" + key, out p)) v = Math.Max(0, Math.Min(1, (p.X - track.X) / track.W));
    return v;
  }

  // Строка «ключ: значение» в плашке (как .statbox).
  public void Stat(string text, double size = 16) {
    double h = RichText.Draw(K, text, 0, 0, body.W - 20, size, Kit.Text, "left", false) + 12;
    var b = Next(h, 6);
    if (!Visible(b)) return;
    K.Rect(b, "rgba(31,20,12,0.6)"); K.Border(b, 2, "#4d3626");
    RichText.Draw(K, text, b.X + 10, b.Y + 6, b.W - 20, size, Kit.Text);
  }

  // Произвольный блок фиксированной высоты: draw получает прямоугольник (уже с прокруткой); click — по всему блоку.
  public bool Block(string key, double h, Action<Box> draw, bool clickable = false) {
    var b = Next(h, 8);
    if (!Visible(b)) return false;
    draw(b);
    return clickable && Hit(key, b);
  }
  // Нажатие по прямоугольнику внутри блока (координаты экрана).
  public bool HitBox(string key, Box r) { return Hit(key, r); }
  public bool DownBox(string key) { return K.Down(name + ":" + key); }
}

}
