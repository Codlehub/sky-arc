// Окна первого этапа поверх игры: кристалл (выбор этажа и режима), награда босса, благословение, пауза, итог забега, вопрос «да/нет».
// Порт окон src/ui/ui.js (panelCrystal/crystalStory, showReward, showBlessing, panelPause, showDefeat/showVictory, ask) в упрощённой раскладке.
// Окна получают готовые модели (строки, картинки, обработчики) — их собирает игра; сами окна от ядра не зависят.
using System;
using System.Collections.Generic;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;

namespace SkyArc.Ui {

public sealed class FloorTab { public int Id; public string Name; public bool Open; }
public sealed class TrackNode { public string Id, Kind; public bool Done; }   // Kind: boss | mini | ""
// Locked — режим ещё не открыт: вкладка с замком; Sub — подпись над золотой карточкой (прогресс), Art — картинка (Tiles.ObjArt),
// Side — круглая кнопка сбоку ленты (испытания дня и недели)
public sealed class ModeTab { public string Key, Name, Desc, Sub, Art; public bool Locked, Side; }

public sealed class CrystalModel {
  public string Mode = "story";
  public List<ModeTab> Modes = new List<ModeTab>();
  public List<FloorTab> Floors = new List<FloorTab>();
  public int Floor = 1;
  public List<TrackNode> Track = new List<TrackNode>();
  public string BossName = "", BossEl = "", RecLevels = "", Warn = "";
  public int TiersOpen = 1, TiersMax = 1, Tier = 1;
  public bool HardenedOpen, Hardened;
  public string ModeText = "";          // описание выбранного не сюжетного режима
  public string LockText = "", LockTip = "";   // закрытый режим: когда откроется и как открыть сразу (тестовая сборка)
  public bool StartLocked;
  public string StartLabel = "";
  public Action<int> OnFloor;
  public Action<int> OnTier;
  public Action<bool> OnHardened;
  public Action<string> OnMode;
  public Action OnStart;
  public bool Pick;                    // экран выбора режима (лента карточек) вместо окна режима
  public Action<string> OnBrowse;      // лента пролистана: выделен другой режим
  public Action OnPickModes;           // «Режимы» в окне режима — вернуться к ленте
  public List<WeeklyChip> Weekly = new List<WeeklyChip>();   // испытание недели: условия (вкл/выкл)
  public Action<string> OnWeekly;
  public string ModeText2 = "";      // вторая строка сведений режима
}
public sealed class WeeklyChip { public string Id, Label; public bool On; }

public sealed class RewardCard { public string Note, Name, Color = "#ffffff", Desc, Glyph; public IImage Icon; }
public sealed class ChoiceModel {
  public string Title = "", Sub = "";
  public List<RewardCard> Cards = new List<RewardCard>();
  public Action<int> OnPick;
}

public sealed class PauseModel {
  public string Where = "", WhereSub = "", Weapons = "", Armor = "", Blessings = "", Seed = "", Note = "";
  public string LeaveLabel;               // null — кнопки выхода нет (хаб)
  public bool LeaveAsk;                   // перед выходом спросить
  public double Sound = 0.6, Music = 0.5;
  public Action OnLeave, OnSkipGuide, OnSettings, OnExit;   // OnExit — выйти из игры
  public Action<double> OnSound, OnMusic;
}

public sealed class SummaryModel {
  public string Title = "", Text = "", Retry;
  public double Time, Kills, Coins, Xp;
  public Action OnRetry;
}

// Сообщение с кнопками: «Не удалось сохранить», «Сохранение восстановлено».
public sealed class NoteModel {
  public string Title = "", Text = "";
  public string[] Labels, Kinds;      // подписи и вид кнопок
  public Action<int> OnPick;          // номер кнопки; окно к этому времени уже закрыто
}

public sealed class Windows {
  readonly Kit K;
  public string Open;                 // crystal | reward | blessing | pause | defeat | victory | ask | note | null
  public bool Modal;                  // закрыть можно только выбором
  CrystalModel crystal; ChoiceModel choice; PauseModel pause; SummaryModel summary;
  NoteModel note;
  string askText, askYes; Action askOnYes, askOnNo;
  public Action OnClose;              // окно закрыто (игра снимает паузу)
  public Action<string> Sound;

  public Windows(Kit kit) { K = kit; }

  public void ShowCrystal(CrystalModel m) { crystal = m; Open = "crystal"; Modal = false; }
  public void ShowReward(ChoiceModel m) { choice = m; Open = "reward"; Modal = true; }
  public void ShowBlessing(ChoiceModel m) { choice = m; Open = "blessing"; Modal = true; }
  public void ShowPause(PauseModel m) { pause = m; Open = "pause"; Modal = false; }
  public void ShowSummary(SummaryModel m, bool defeat) { summary = m; Open = defeat ? "defeat" : "victory"; Modal = false; }
  public void Ask(string text, string yes, Action onYes, Action onNo) { askText = text; askYes = yes; askOnYes = onYes; askOnNo = onNo; Open = "ask"; Modal = true; }
  public void ShowNote(NoteModel m) { note = m; Open = "note"; Modal = true; }
  public void Close() { Open = null; Modal = false; if (OnClose != null) OnClose(); }
  // «Назад» (Esc, кнопка Android): закрыть, если можно. true — нажатие обработано.
  public bool Back() {
    if (Open == null) return false;
    if (Modal) return true;
    if (Open == "ask") { var no = askOnNo; Close(); if (no != null) no(); return true; }
    Close(); return true;
  }

  // Кадр окон: рисует открытое окно поверх всего и забирает все нажатия.
  public void Frame() {
    if (Open == null) return;
    K.Shade(0.7);
    // всё вокруг окна — тоже окно: нажатие мимо закрывает его (кроме модальных)
    var full = new Box(0, 0, K.Vw, K.Vh);
    switch (Open) {
      case "crystal": ModePick(); break;
      case "reward": case "blessing": Choice(); break;
      case "pause": Pause(); break;
      case "defeat": case "victory": Summary(); break;
      case "ask": AskBox(); break;
      case "note": NoteBox(); break;
    }
    // нажатия, не попавшие в кнопки: по окну — ничего, мимо окна — закрыть (кроме модальных)
    if (Open != null) K.Click("_panel", lastPanel);
    if (K.Click("_shade", full) && !Modal && Open != null) { if (Sound != null) Sound("click"); Close(); }
  }

  Box lastPanel;
  Box Panel(double w, double h) {
    w = Math.Min(w, K.Vw - 24); h = Math.Min(h, K.Vh - 20);
    var b = new Box(Math.Round(K.Vw / 2 - w / 2), Math.Round(K.Vh / 2 - h / 2), w, h);
    K.Window(b);
    lastPanel = b;
    return b;
  }
  void Heading(Box b, string title, double y) { K.Label("– " + title + " –", b.Cx, y, K.Pix(K.Vh < 420 ? 14 : 18), Kit.Tan2, "center", "top", Kit.Wd0, 2); }
  bool CloseX(Box b) {
    var x = new Box(b.R - 40, b.Y + 10, 28, 28);
    bool c = K.Click("_x", x);
    K.Label("✕", x.Cx, x.Cy, K.Hand(20, 700), K.Down("_x") ? "#ffffff" : Kit.Tan2, "center", "middle");
    if (c) { if (Sound != null) Sound("click"); Close(); }
    return c;
  }

  // ---------- выбор режима (как в лобби MOBA; веб — ui.crystalModes) ----------
  // Слева — описание выбранного режима, справа — наклонная лента карточек (в центре — крупная золотая, это выбранный), сбоку —
  // круглые кнопки испытаний дня и недели. Лента листается колесом, свайпом или нажатием на соседнюю карточку; нажатие на
  // центральную (или «Выбрать») открывает режим.
  const double MxSkew = 0.1228;   // наклон ленты: tan 7°
  static IImage mxBg;
  double mxWheel, mxY0; int mxPid = int.MinValue;
  // Параллелограмм ленты: верх сдвинут вправо, низ — влево (как skewX(-7deg) вокруг середины экрана).
  void MxPara(double x, double y, double w, double h, object fill) {
    var g = K.G; double cy = K.Vh / 2, a = -MxSkew * (y - cy), b = -MxSkew * (y + h - cy);
    g.BeginPath(); g.MoveTo(x + a, y); g.LineTo(x + w + a, y); g.LineTo(x + w + b, y + h); g.LineTo(x + b, y + h); g.ClosePath();
    if (fill is Gradient) g.FillStyle = (Gradient)fill; else g.FillStyle = (string)fill;
    g.Fill();
  }
  void MxArt(string art, double cx, double top, double maxW, double maxH) {
    var o = Tiles.ObjArt(art);
    if (o == null || o.Img == null) return;
    double s = Math.Min(maxW / o.W, maxH / o.H), w = o.W * s, h = o.H * s;
    bool sm = K.G.ImageSmoothingEnabled; K.G.ImageSmoothingEnabled = true;
    K.G.DrawImage(o.Img, cx - w / 2, top + (maxH - h) / 2, w, h);
    K.G.ImageSmoothingEnabled = sm;
  }
  void ModePick() {
    var m = crystal; var g = K.G; double W = K.Vw, H = K.Vh, cy = H / 2;
    lastPanel = new Box(0, 0, W, H);
    bool small = H < 460;
    var band = m.Modes.FindAll((x) => !x.Side); var side = m.Modes.FindAll((x) => x.Side);
    int i = Math.Max(0, band.FindIndex((x) => x.Key == m.Mode));
    Func<int, ModeTab> at = (d) => band[((i + d) % band.Count + band.Count) % band.Count];
    var cur = at(0);
    Action<int> step = (d) => { if (Sound != null) Sound("click"); if (m.OnBrowse != null) m.OnBrowse(at(d).Key); };
    Action<string> pick = (k) => { if (Sound != null) Sound("click"); if (m.OnMode != null) m.OnMode(k); };
    // фон: синий градиент, слева — картинка заставки, к ленте она растворяется
    var bgr = g.CreateLinearGradient(0, 0, W, H); bgr.AddColorStop(0, "#0b1642"); bgr.AddColorStop(0.48, "#1a3a92"); bgr.AddColorStop(1, "#2a2070");
    g.FillStyle = bgr; g.FillRect(0, 0, W, H);
    if (mxBg == null) mxBg = GfxHost.LoadImage("assets/splash/title_bg.webp");
    if (mxBg != null && mxBg.Width > 0 && mxBg.Height > 0) {
      double s = Math.Max(W * 0.7 / mxBg.Width, H / mxBg.Height);
      g.Save(); g.GlobalAlpha = 0.42; g.DrawImage(mxBg, 0, (H - mxBg.Height * s) / 2, mxBg.Width * s, mxBg.Height * s); g.Restore();
      var fade = g.CreateLinearGradient(W * 0.25, 0, W * 0.68, 0); fade.AddColorStop(0, "rgba(22,48,128,0)"); fade.AddColorStop(1, "rgba(22,48,128,1)");
      g.FillStyle = fade; g.FillRect(W * 0.25, 0, W * 0.75, H);
    }
    double sideW = Math.Min(112, W * 0.13), bandW = Math.Min(400, W * (W < 700 ? 0.48 : 0.4)), bandR = W - sideW - 8, bandL = bandR - bandW;
    var bandBox = new Box(bandL - MxSkew * cy, 0, bandW + MxSkew * H, H);
    // колесо и свайп по ленте листают её (свайп — до нажатий: отпущенный после свайпа палец не нажимает карточку)
    if (K.Wheel != 0 && bandBox.Has(K.MouseX, K.MouseY)) {
      mxWheel += K.Wheel;
      if (Math.Abs(mxWheel) >= 60) { int d = mxWheel > 0 ? 1 : -1; mxWheel = 0; step(d); return; }
    }
    foreach (var p in K.Ptrs) {
      if (p.Pressed && bandBox.Has(p.X, p.Y)) { mxPid = p.Id; mxY0 = p.Y; }
      if (p.Released && p.Id == mxPid) { mxPid = int.MinValue; double dy = p.Y - mxY0; if (Math.Abs(dy) > 30) { step(dy < 0 ? 1 : -1); return; } }
    }
    // лента: тёмная полоса с золотыми краями
    MxPara(bandL - 4, -4, bandW + 8, H + 8, "#0b163f");
    MxPara(bandL, -4, bandW, H + 8, "#e8c66a");
    MxPara(bandL + 3, -4, bandW - 6, H + 8, "#10285f");
    double pad = 8, gap = 8, unit = (H - pad * 2 - gap * 2) / 3.7, yy = pad;
    for (int d = -1; d <= 1; d++) {
      var md = at(d); bool c = d == 0;
      double h = c ? unit * 1.7 : unit, x0 = bandL + 16, w = bandW - 32, mid = yy + h / 2, cx = x0 + w / 2 - MxSkew * (mid - cy);
      var fill = g.CreateLinearGradient(0, yy, 0, yy + h);
      if (c) { fill.AddColorStop(0, "#ffe39a"); fill.AddColorStop(0.4, "#f2c25a"); fill.AddColorStop(0.75, "#d39a2e"); fill.AddColorStop(1, "#b07a1c"); }
      else { fill.AddColorStop(0, "#2f6ad0"); fill.AddColorStop(0.55, "#1d4aa6"); fill.AddColorStop(1, "#163a86"); }
      if (c) MxPara(x0 - 2, yy - 2, w + 4, h + 4, "#fff1b8");
      MxPara(x0, yy, w, h, fill);
      MxPara(x0, yy, w, 2, c ? "#fff8dc" : "#8fb6ff");
      double nameH = c ? (small ? 28 : 40) : (small ? 22 : 32), subH = c ? (small ? 18 : 22) : 0;
      if (c) {
        var strip = g.CreateLinearGradient(0, yy + h - nameH, 0, yy + h); strip.AddColorStop(0, "#a8761c"); strip.AddColorStop(1, "#7c520e");
        MxPara(x0, yy + h - nameH, w, nameH, strip);
        K.Label(md.Sub ?? "", cx + MxSkew * (mid - (yy + 4)), yy + 5, K.Hand(small ? 12 : 15, 700), "#4a2a06", "center", "top");
      }
      MxArt(md.Art, cx, yy + subH + 4, w * (c ? 0.62 : 0.7), h - nameH - subH - 8);
      K.Label(md.Name, cx - MxSkew * (yy + h - nameH / 2 - mid), yy + h - nameH / 2, K.Hand(c ? (small ? 20 : 28) : (small ? 16 : 24), 700), c ? "#fff8e6" : "#f4ecd6", "center", "middle", c ? "#4a2a06" : "#0a1a48", 2);
      var hit = new Box(x0 - MxSkew * (yy + h - cy), yy, w + MxSkew * h, h);
      if (K.Click("mx_card" + (d + 1), hit)) { if (c) pick(md.Key); else step(d); return; }
      yy += h + gap;
    }
    // испытания дня и недели — круглые кнопки сбоку
    double r = small ? 23 : 30, sx = W - sideW / 2 - 4;
    for (int j = 0; j < side.Count; j++) {
      var md = side[j]; double sy = cy + (j - (side.Count - 1) / 2.0) * (small ? 86 : 110) - 14;
      g.FillStyle = "#8fb6ff"; g.BeginPath(); g.Arc(sx, sy, r + 2, 0, Math.PI * 2); g.Fill();
      var rg = g.CreateRadialGradient(sx - r * 0.3, sy - r * 0.3, 2, sx, sy, r); rg.AddColorStop(0, "#3f68c4"); rg.AddColorStop(1, "#16285e");
      g.FillStyle = rg; g.BeginPath(); g.Arc(sx, sy, r, 0, Math.PI * 2); g.Fill();
      MxArt(md.Art, sx, sy - r * 0.7, r * 1.4, r * 1.4);
      var lines = K.Wrap(md.Name, K.Hand(small ? 11 : 14, 600), sideW - 6);
      for (int l = 0; l < lines.Count; l++) K.Label(lines[l], sx, sy + r + 6 + l * (small ? 13 : 16), K.Hand(small ? 11 : 14, 600), "#cfe0ff", "center", "top", "#000000");
      if (K.Click("mx_side_" + md.Key, new Box(sx - sideW / 2, sy - r - 4, sideW, r * 2 + 8 + lines.Count * 16))) { pick(md.Key); return; }
    }
    // слева: назад, заголовок; внизу — выбранный режим, описание, его настройки и старт
    if (K.Button("mx_back", new Box(16, 12, 60, 40), "←", "tan", false, 24)) { if (Sound != null) Sound("click"); Close(); return; }
    K.Label(T("Кристалл перемещения"), 92, 32, K.Hand(small ? 15 : 18, 600), "#dfe9ff", "left", "middle", "#000000");
    var sel = m.Modes.Find((x) => x.Key == m.Mode) ?? cur;
    double lw = Math.Max(160, Math.Min(470, bandL - MxSkew * cy - 44)), bh = small ? 38 : 46, by = H - 16 - bh;
    string df = K.Hand(small ? 13 : 16, 500); double lh = small ? 16 : 21;
    bool showDesc = W >= 640 && !small;
    double oh = MxOpts(false, 22, 0, lw, small);   // сначала высота настроек, потом рисунок
    double dh = showDesc ? K.ParaHeight(sel.Desc ?? "", lw, df, lh) : 0;
    double oy = by - 10 - oh, descY = oy - (oh > 0 ? 8 : 0) - dh, ny = descY - 6 - (small ? 26 : 40);
    K.Label(sel.Name, 22, ny, K.Hand(small ? 22 : 32, 700), "#fff4d2", "left", "top", "#000000", 3);
    if (showDesc) K.Para(sel.Desc ?? "", 22, descY, lw, df, lh, "#dfe9ff", "left", "#000000");
    if (oh > 0) { K.Rect(new Box(22, oy, lw, oh), "rgba(11,22,63,0.8)"); K.Border(new Box(22, oy, lw, oh), 1, "rgba(143,182,255,0.35)"); MxOpts(true, 22, oy, lw, small); }
    if (K.Button("mx_go", new Box(22, by, Math.Min(340, lw), bh), m.StartLabel + " »", "go", false, small ? 15 : 18)) { if (m.OnStart != null) m.OnStart(); }
  }
  // Настройки выбранного режима: этаж, ступень, усиленная версия (сюжет); условия (испытание недели); строки сведений.
  // draw = false — только посчитать высоту (кнопки не рисуются и не нажимаются). Вернёт высоту блока (0 — настроек нет).
  double MxOpts(bool draw, double x, double y, double w, bool small) {
    var m = crystal; double ch = small ? 24 : 28, gap = 6, pad = 8, yy = y + pad, fs = small ? 12 : 14;
    string tf = K.Hand(small ? 12 : 14, 500); double tl = small ? 15 : 18;
    bool any = false;
    Func<string, double, double> lbl = (s, xx) => { if (draw) K.Label(s, xx, yy + ch / 2, K.Hand(fs, 600), "#cfe0ff", "left", "middle"); return K.Measure(s, K.Hand(fs, 600)) + 10; };
    if (m.Mode == "story" && m.Floors.Count > 0) {
      any = true;
      double xx = x + pad; xx += Math.Max(70, lbl(T("Этаж"), xx));
      foreach (var f in m.Floors) {
        var r = new Box(xx, yy, ch + 6, ch);
        if (draw && K.Button("mx_floor_" + f.Id, r, Js.Str(f.Id), f.Id == m.Floor ? "go" : "tan", !f.Open, fs) && m.OnFloor != null) { m.OnFloor(f.Id); return 0; }
        xx += r.W + 4;
      }
      var cf = m.Floors.Find((f) => f.Id == m.Floor);
      if (draw && cf != null) K.Label(cf.Name, xx + 6, yy + ch / 2, K.Hand(fs, 700), "#fff4d2", "left", "middle");
      yy += ch + gap;
      if (m.TiersOpen > 1) {
        xx = x + pad; xx += Math.Max(70, lbl(T("Ступень"), xx));
        for (int t = 1; t <= m.TiersMax; t++) {
          var r = new Box(xx, yy, ch + 6, ch);
          if (draw && K.Button("mx_tier_" + t, r, Js.Str(t), t == m.Tier ? "go" : "tan", t > m.TiersOpen, fs) && m.OnTier != null) { m.OnTier(t); return 0; }
          xx += r.W + 4;
        }
        yy += ch + gap;
      }
      if (m.HardenedOpen) {
        string hl = (m.Hardened ? "✓ " : "") + T("Усиленная версия");
        var r = new Box(x + pad, yy, K.Measure(hl, K.Hand(fs, 600)) + 22, ch);
        if (draw && K.Button("mx_hard", r, hl, m.Hardened ? "go" : "tan", false, fs) && m.OnHardened != null) { m.OnHardened(!m.Hardened); return 0; }
        yy += ch + gap;
      }
      string info = T("Босс этажа: ") + m.BossName + " · " + T("рек. уровень ") + m.RecLevels + (m.Warn.Length > 0 ? " (" + m.Warn + ")" : "");
      if (draw) K.Para(info, x + pad, yy, w - pad * 2, tf, tl, "#cfe0ff"); yy += K.ParaHeight(info, w - pad * 2, tf, tl);
    }
    if (m.Mode == "weekly" && m.Weekly.Count > 0) {
      any = true;
      if (m.ModeText.Length > 0) { if (draw) K.Para(m.ModeText, x + pad, yy, w - pad * 2, tf, tl, "#cfe0ff"); yy += K.ParaHeight(m.ModeText, w - pad * 2, tf, tl) + 4; }
      double xx = x + pad;
      foreach (var c in m.Weekly) {
        double cw = K.Measure(c.Label, K.Hand(fs, 600)) + 18;
        if (xx + cw > x + w - pad && xx > x + pad) { xx = x + pad; yy += ch + 4; }
        if (draw && K.Button("mx_wm_" + c.Id, new Box(xx, yy, cw, ch), c.Label, c.On ? "go" : "tan", false, fs) && m.OnWeekly != null) { m.OnWeekly(c.Id); return 0; }
        xx += cw + 4;
      }
      yy += ch + gap;
      if (m.ModeText2.Length > 0) { if (draw) K.Para(m.ModeText2, x + pad, yy, w - pad * 2, tf, tl, "#cfe0ff"); yy += K.ParaHeight(m.ModeText2, w - pad * 2, tf, tl); }
    } else if (m.Mode != "story" && (m.ModeText.Length > 0 || m.ModeText2.Length > 0)) {
      any = true;
      foreach (var s in new[] { m.ModeText, m.ModeText2 }) if (s.Length > 0) { if (draw) K.Para(s, x + pad, yy, w - pad * 2, tf, tl, "#cfe0ff"); yy += K.ParaHeight(s, w - pad * 2, tf, tl); }
    }
    if (!any) return 0;
    return yy - y + pad;
  }


  // ---------- кристалл ----------
  void Crystal() {
    var m = crystal;
    bool small = K.Vh < 430;
    double w = Math.Min(760, K.Vw * 0.94), h = small ? K.Vh - 20 : 430;
    var b = Panel(w, h);
    double x = b.X + 22, y = b.Y + 16, iw = b.W - 44;
    var curMode = m.Modes.Find((md) => md.Key == m.Mode);
    Heading(b, curMode != null ? curMode.Name : T("Кристалл перемещения"), y);
    CloseX(b);
    // «Режимы» — назад к ленте выбора режима
    if (m.Modes.Count > 1 && K.Button("modes", new Box(b.X + 14, b.Y + 10, small ? 118 : 140, small ? 26 : 30), "← " + T("Режимы"), "tan", false, small ? 13 : 15)) { if (Sound != null) Sound("click"); if (m.OnPickModes != null) m.OnPickModes(); return; }
    y += small ? 34 : 42;
    if (m.Mode == "story") {
      // этажи
      double tw = Math.Min(150, (iw - (m.Floors.Count - 1) * 6) / Math.Max(1, m.Floors.Count));
      for (int i = 0; i < m.Floors.Count; i++) {
        var f = m.Floors[i];
        var r = new Box(x + i * (tw + 6), y, tw, 30);
        bool on = f.Id == m.Floor;
        K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0);
        K.Rect(r, on ? Kit.Tan : Kit.Wd2);
        string label = (f.Open ? "" : "🔒 ") + f.Id + ". " + f.Name;
        string font = K.Hand(14, 600);
        while (label.Length > 4 && K.Measure(label, font) > r.W - 10) label = label.Substring(0, label.Length - 2) + "…";
        K.Label(label, r.Cx, r.Cy, font, on ? Kit.Wd0 : f.Open ? Kit.Text : Kit.Muted, "center", "middle");
        if (K.Click("floor_" + f.Id, r)) { if (Sound != null) Sound("click"); if (m.OnFloor != null) m.OnFloor(f.Id); }
      }
      y += small ? 40 : 46;
      // путь забега: уровни этажа значками
      int n = m.Track.Count;
      double nodeW = 74, gap = n > 1 ? Math.Min(40, (iw - n * nodeW) / (n - 1)) : 0, tx = b.Cx - (n * nodeW + (n - 1) * gap) / 2;
      for (int i = 0; i < n; i++) {
        var t = m.Track[i];
        var r = new Box(tx + i * (nodeW + gap), y, nodeW, 40);
        if (i > 0) K.Rect(new Box(r.X - gap, r.Cy - 1, gap, 3), Kit.Wd3);
        string fill = t.Kind == "boss" ? "#5a1f2a" : t.Kind == "mini" ? "#4d3626" : Kit.Wd2;
        K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), t.Done ? "#58c06a" : Kit.Wd0); K.Rect(r, fill);
        K.Label(t.Id, r.Cx, r.Y + 5, K.Pix(11), "#ffffff", "center", "top");
        string k = t.Kind == "boss" ? T("босс") : t.Kind == "mini" ? T("мини-босс") : "";
        if (k.Length > 0) K.Label(k, r.Cx, r.B - 5, K.Hand(12, 600), t.Kind == "boss" ? "#ff9a9a" : Kit.Tan2, "center", "bottom");
      }
      y += small ? 50 : 58;
      K.Label(T("Босс этажа: ") + m.BossName + (m.BossEl.Length > 0 ? " (" + m.BossEl + ")" : "") + T(" · рек. уровень ") + m.RecLevels, b.Cx, y, K.Hand(16, 500), Kit.Text, "center", "top");
      y += 22;
      if (!string.IsNullOrEmpty(m.Warn)) { K.Label(m.Warn, b.Cx, y, K.Hand(15, 600), "#ff9a7a", "center", "top"); y += 20; }
      y += 6;
      // ступень и усиленная версия
      if (m.TiersOpen > 1) {
        K.Label(T("Ступень:"), x, y + 14, K.Hand(15, 500), Kit.Muted, "left", "middle");
        for (int t = 1; t <= m.TiersMax; t++) {
          var r = new Box(x + 80 + (t - 1) * 40, y, 34, 28);
          if (K.Button("tier_" + t, r, t.ToString(), t == m.Tier ? "go" : "tan", t > m.TiersOpen, 15) && m.OnTier != null) m.OnTier(t);
        }
        y += 38;
      }
      if (m.HardenedOpen) {
        var r = new Box(x, y, iw, 26);
        K.Rect(new Box(r.X, r.Y + 3, 20, 20), Kit.Wd0); K.Rect(new Box(r.X + 2, r.Y + 5, 16, 16), m.Hardened ? Kit.Gold : Kit.Wd2);
        if (m.Hardened) K.Label("✓", r.X + 10, r.Y + 13, K.Hand(15, 700), Kit.Wd0, "center", "middle");
        K.Label(T("Усиленная версия — новые опасности и аффиксы, больше наград"), r.X + 28, r.Cy, K.Hand(15, 500), Kit.Text, "left", "middle");
        if (K.Click("hardened", r)) { if (Sound != null) Sound("click"); if (m.OnHardened != null) m.OnHardened(!m.Hardened); }
        y += 32;
      }
    } else {
      y += K.Para(m.ModeText, x, y, iw, K.Hand(16, 500), 21, Kit.Text, "center") + 12;
      if (m.LockText.Length > 0) y += K.Para(m.LockText, x, y, iw, K.Hand(16, 600), 21, "#ffb27a", "center") + 8;
      if (m.LockTip.Length > 0) y += K.Para(m.LockTip, x, y, iw, K.Hand(14, 500), 19, Kit.Muted, "center") + 8;
    }
    var go = new Box(x, Math.Max(y, b.B - 16 - 46), iw, 46);
    if (K.Button("start", go, m.StartLabel, "go", m.StartLocked, 20) && m.OnStart != null) m.OnStart();
  }

  // ---------- награда / благословение ----------
  void Choice() {
    var m = choice;
    int n = m.Cards.Count;
    bool small = K.Vh < 430;
    double cw = Math.Min(220, (K.Vw - 80) / Math.Max(1, n) - 12), ch = small ? 220 : 270;
    double w = n * cw + (n - 1) * 12 + 44, h = ch + (small ? 84 : 100);
    var b = Panel(w, h);
    Heading(b, m.Title, b.Y + 14);
    double y = b.Y + (small ? 40 : 46);
    if (!string.IsNullOrEmpty(m.Sub)) { K.Label(m.Sub, b.Cx, y, K.Hand(16, 500), Kit.Muted, "center", "top"); y += 26; }
    ch = Math.Min(ch, b.B - 14 - y);
    for (int i = 0; i < n; i++) {
      var c = m.Cards[i];
      var r = new Box(b.X + 22 + i * (cw + 12), y, cw, ch);
      bool down = K.Down("card_" + i);
      K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0);
      K.Rect(r, down ? Kit.Wd3 : Kit.Wd2); K.Border(r, 2, Kit.Tan);
      double cy = r.Y + 10;
      if (!string.IsNullOrEmpty(c.Note)) { K.Label(c.Note, r.Cx, cy, K.Hand(13, 600), Kit.Gold, "center", "top"); cy += 20; }
      if (c.Icon != null && c.Icon.Width > 0) {
        double k = 52.0 / Math.Max(c.Icon.Width, c.Icon.Height);
        K.G.DrawImage(c.Icon, r.Cx - c.Icon.Width * k / 2, cy, c.Icon.Width * k, c.Icon.Height * k); cy += 58;
      } else if (!string.IsNullOrEmpty(c.Glyph)) { K.Label(c.Glyph, r.Cx, cy, K.Hand(40, 600), "#ffffff", "center", "top"); cy += 52; }
      cy += K.Para(c.Name, r.X + 8, cy, r.W - 16, K.Hand(17, 700), 20, c.Color, "center") + 4;
      K.Para(c.Desc, r.X + 8, cy, r.W - 16, K.Hand(14, 500), 17, Kit.Muted, "center");
      if (K.Click("card_" + i, r)) {
        var pick = m.OnPick;
        Open = null; Modal = false;
        if (pick != null) pick(i);
        if (Open == null && OnClose != null) OnClose();
        return;
      }
    }
  }

  // ---------- пауза ----------
  void Pause() {
    var m = pause;
    bool small = K.Vh < 430;
    var b = Panel(560, small ? K.Vh - 20 : Math.Min(520, K.Vh - 20));
    Heading(b, T("пауза"), b.Y + 14);
    double x = b.X + 24, iw = b.W - 48, y = b.Y + (small ? 40 : 50);
    if (!string.IsNullOrEmpty(m.Where)) { K.Label(m.Where, b.Cx, y, K.Hand(17, 700), Kit.Tan2, "center", "top"); y += 22; }
    if (!string.IsNullOrEmpty(m.WhereSub)) y += K.Para(m.WhereSub, x, y, iw, K.Hand(14, 500), 17, Kit.Muted, "center") + 4;
    if (!string.IsNullOrEmpty(m.Weapons)) { K.Label(T("Оружие: ") + m.Weapons, x, y, K.Hand(15, 500), Kit.Text, "left", "top"); y += 20; }
    if (!string.IsNullOrEmpty(m.Armor)) { K.Label(T("Защита: ") + m.Armor, x, y, K.Hand(15, 500), Kit.Text, "left", "top"); y += 20; }
    if (!string.IsNullOrEmpty(m.Blessings)) y += K.Para(T("Благословения: ") + m.Blessings, x, y, iw, K.Hand(14, 500), 17, Kit.Muted) + 2;
    if (!string.IsNullOrEmpty(m.Seed)) { K.Label(m.Seed, b.Cx, y, K.Hand(13, 500), Kit.Muted, "center", "top"); y += 18; }
    y += 6;
    // громкость
    y = Slider("snd", T("Звуки"), m.Sound, x, y, iw, (v) => { m.Sound = v; if (m.OnSound != null) m.OnSound(v); });
    y = Slider("mus", T("Музыка"), m.Music, x, y, iw, (v) => { m.Music = v; if (m.OnMusic != null) m.OnMusic(v); });
    y += 6;
    double bh = small ? 38 : 44;
    if (K.Button("resume", new Box(x, y, iw, bh), T("Продолжить"), "go", false, 19)) { Close(); return; }
    y += bh + 8;
    if (m.OnSettings != null) {
      if (K.Button("settings", new Box(x, y, iw, bh), T("Настройки"), "tan", false, 19)) { var f = m.OnSettings; Open = null; Modal = false; f(); return; }
      y += bh + 8;
    }
    if (m.LeaveLabel != null) {
      if (K.Button("leave", new Box(x, y, iw, bh), m.LeaveLabel, "tan", false, 19)) {
        if (m.LeaveAsk) {
          var pm = m;
          Ask(T("Покинуть забег? Всё найденное в нём пропадёт."), T("Покинуть забег"), () => { if (pm.OnLeave != null) pm.OnLeave(); }, () => ShowPause(pm));
        } else { Open = null; Modal = false; if (m.OnLeave != null) m.OnLeave(); }
        return;
      }
      y += bh + 8;
    }
    if (m.OnSkipGuide != null) { if (K.Button("skipguide", new Box(x, y, iw, 32), T("Пропустить обучение"), "tan", false, 15)) { var f = m.OnSkipGuide; Close(); f(); return; } y += 40; }
    if (m.OnExit != null && K.Button("exit", new Box(x, y, iw, 32), T("Выйти из игры"), "alt", false, 15)) {
      var pm = m;
      Ask(T("Выйти из игры? Прогресс сохранится.") + (pm.LeaveAsk ? " " + T("Забег прервётся — найденное в нём пропадёт.") : ""), T("Выйти из игры"), () => { if (pm.OnExit != null) pm.OnExit(); }, () => ShowPause(pm));
      return;
    }
    if (m.OnExit != null) y += 40;
    if (!string.IsNullOrEmpty(m.Note)) K.Para(m.Note, x, Math.Min(y + 40, b.B - 60), iw, K.Hand(13, 500), 16, Kit.Muted, "center");
  }

  double Slider(string key, string label, double v, double x, double y, double w, Action<double> set) {
    K.Label(label, x, y + 12, K.Hand(15, 600), Kit.Text, "left", "middle");
    var track = new Box(x + 90, y + 8, w - 90 - 50, 8);
    var hit = new Box(track.X - 10, y, track.W + 20, 26);
    K.Rect(new Box(track.X - 2, track.Y - 2, track.W + 4, track.H + 4), Kit.Wd0); K.Rect(track, Kit.Wd2);
    K.Rect(new Box(track.X, track.Y, track.W * v, track.H), Kit.Tan);
    K.Rect(new Box(track.X + track.W * v - 5, track.Y - 6, 10, 20), Kit.Tan2);
    K.Label(Js.Str(Math.Round(v * 100)) + "%", x + w, y + 12, K.Pix(10), Kit.Muted, "right", "middle");
    K.Click(key, hit);
    Ptr p;
    if (K.Down(key, out p)) set(Math.Max(0, Math.Min(1, (p.X - track.X) / track.W)));
    return y + 30;
  }

  // ---------- итог забега ----------
  void Summary() {
    var m = summary;
    var b = Panel(520, 330);
    Heading(b, m.Title, b.Y + 14);
    double x = b.X + 24, iw = b.W - 48, y = b.Y + 54;
    string[] k = { T("Время"), T("Убито"), T("Монеты"), T("Опыт") };
    string[] v = { ((int)(m.Time / 60)) + ":" + ((int)(m.Time % 60)).ToString("00"), Js.Str(m.Kills), Js.Str(m.Coins), Js.Str(Math.Round(m.Xp)) };
    double cw = (iw - 18) / 4;
    for (int i = 0; i < 4; i++) {
      var r = new Box(x + i * (cw + 6), y, cw, 54);
      K.Rect(r, Kit.Wd2);
      K.Label(k[i], r.Cx, r.Y + 8, K.Hand(13, 600), Kit.Muted, "center", "top");
      K.Label(v[i], r.Cx, r.B - 8, K.Pix(14), "#ffffff", "center", "bottom");
    }
    y += 66;
    y += K.Para(m.Text, x, y, iw, K.Hand(15, 500), 19, Kit.Text, "center") + 10;
    double by = b.B - 16 - 44;
    if (m.Retry != null) {
      if (K.Button("retry", new Box(x, by - 52, iw, 44), m.Retry, "go", false, 19)) { var f = m.OnRetry; Open = null; Modal = false; if (f != null) f(); return; }
    }
    if (K.Button("tohub", new Box(x, by, iw, 44), T("В хабе"), "tan", false, 19)) Close();
  }

  // ---------- сообщение с кнопками ----------
  void NoteBox() {
    var m = note; int n = m.Labels.Length;
    double w = Math.Min(560, K.Vw - 40), iw = w - 48, lh = 22;
    double th = K.ParaHeight(m.Text, iw, K.Hand(17, 500), lh);
    var b = Panel(w, 74 + th + 16 + n * 50 + 14);
    double x = b.X + 24, y = b.Y + 74 + th + 16;
    K.Label(m.Title, b.Cx, b.Y + 36, K.Hand(22, 800), Kit.Text, "center", "middle");
    K.Para(m.Text, x, b.Y + 66, iw, K.Hand(17, 500), lh, Kit.Text, "center");
    for (int i = 0; i < n; i++, y += 50)
      if (K.Button("note_" + i, new Box(x, y, iw, 42), m.Labels[i], m.Kinds[i], false, 17)) {
        if (Sound != null) Sound("click");
        Open = null; Modal = false;
        m.OnPick(i);
        if (Open == null && OnClose != null) OnClose();
        return;
      }
  }

  // ---------- вопрос ----------
  void AskBox() {
    var b = Panel(460, 200);
    double x = b.X + 24, iw = b.W - 48;
    K.Para(askText, x, b.Y + 30, iw, K.Hand(17, 500), 22, Kit.Text, "center");
    double bw = (iw - 10) / 2;
    if (K.Button("ask_yes", new Box(x, b.B - 62, bw, 44), askYes, "danger", false, 17)) { var f = askOnYes; Open = null; Modal = false; if (f != null) f(); if (Open == null && OnClose != null) OnClose(); return; }
    if (K.Button("ask_no", new Box(x + bw + 10, b.B - 62, bw, 44), T("Отмена"), "tan", false, 17)) { var f = askOnNo; Open = null; Modal = false; if (f != null) f(); if (Open == null && OnClose != null) OnClose(); }
  }
}

}
