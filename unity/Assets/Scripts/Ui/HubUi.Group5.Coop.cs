// Группа 5 — сетевые режимы кристалла: кооператив (crystalCoop, bindCoop, ensureCoop), испытание дня и недели с таблицами рекордов
// (crystalDaily, crystalWeekly, fillTop из src/ui/ui.js). Открываются вкладками кристалла; «Режимы» возвращает к нему.
// Поля ввода (имя, код комнаты, адрес сервера): на компьютере — клавиатура (TypedChars), на телефоне — системная (TouchKeyboard).
using System;
using System.Collections.Generic;
using System.Text;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

// Системная клавиатура телефона: текст меняется, пока игрок печатает; Done — закрыта.
public interface ITouchText { string Text { get; } bool Done { get; } }

public sealed partial class HubUi {
  public CoopNet Net;                                    // соединение; null — сети нет (автотест)
  public Func<string> TypedChars;                        // символы с клавиатуры за кадр ('\b' — стереть, '\n' — ввод)
  public Func<string, int, bool, ITouchText> TouchKeyboard;   // текст, предел длины, адрес — открыть клавиатуру телефона; null — её нет
  public Action OnModes;                                 // «Режимы»: вернуться к выбору режима кристалла
  public bool Typing { get { return Open != null && g5Focus != null; } }   // клавиши сейчас — текст, а не команды

  string g5Code = "", g5Lvl = "rift";                    // введённый код комнаты, выбранный хозяином уровень
  bool g5Server;                                         // раскрыт раздел «Сервер»
  readonly List<string> g5Weekly = new List<string>();   // выбранные условия недели (this.weeklySel)
  string g5TopKey; bool g5TopWait; List<ScoreRow> g5Top; // таблица рекордов: чья, ждём ответа, строки (null — нет связи)
  string g5Focus, g5Buf = ""; int g5Max; bool g5Upper; Action<string> g5Commit; ITouchText g5Touch;

  static partial void RegisterGroup5(List<string> l) { l.Add("coop"); l.Add("daily"); l.Add("weekly"); }
  partial void OpenGroup5(string action, Body obj, ref bool ok) {
    switch (action) {
      case "coop": ok = true; Open = "coop"; break;
      case "daily": ok = true; Open = "daily"; G5LoadTop("daily", U.Str(Game.DailyInfo().Key)); break;
      case "weekly": ok = true; Open = "weekly"; G5LoadTop("weekly", U.Str(Game.WeekInfo().Key)); break;
    }
  }
  partial void DrawGroup5(ref bool drawn) {
    switch (Open) {
      case "coop": drawn = true; G5Type(); G5DrawCoop(); break;
      case "daily": drawn = true; G5DrawDaily(); break;
      case "weekly": drawn = true; G5DrawWeekly(); break;
    }
  }
  partial void CloseGroup5() { G5Blur(); }
  // «Назад» при открытом поле ввода: отменить ввод, окно остаётся.
  partial void BackGroup5(ref bool handled) { if (g5Focus != null) { g5Focus = null; g5Touch = null; handled = true; } }

  static string G5Time(double t) { int s = (int)Math.Round(t); return (s / 60) + ":" + (s % 60).ToString("00"); }
  static string G5Esc(string s) { return (s ?? "").Replace('[', '(').Replace(']', ')'); }   // чужое имя — не разметка RichText

  // «Режим: …» и кнопка выбора режима — как шапка кристалла
  bool G5Head(string title, string sub) {
    P.Head(title, sub);
    if (!P.Button("modes", T("Режимы"), "tan", false, 32, 15)) return false;
    var f = OnModes; Close(); if (f != null) f();
    return true;
  }
  // Запуск режима: гость комнаты ждёт хозяина.
  void G5Go(Func<string> start) {
    if (Game.Coop != null && Game.Coop.Role == "guest") { Say(T("Вы в комнате кооператива — забег начнёт хозяин")); return; }
    Snd("portal"); Close();
    Say(start());
  }

  // ---------------------------------------------------------------- таблица рекордов
  void G5LoadTop(string board, string key) {
    string id = board + key;
    g5TopKey = id; g5Top = null; g5TopWait = Net != null;
    if (Net != null) Net.Top(board, key, 10, (l) => { if (g5TopKey == id) { g5Top = l; g5TopWait = false; } });
  }
  void G5DrawTop(bool weekly) {
    P.Gap(4);
    P.Section(T("Таблица рекордов"));
    if (g5TopWait) { P.Text(T("Таблица рекордов: загрузка…"), 14, Kit.Muted); return; }
    if (g5Top == null) { P.Text(T("Таблица рекордов недоступна: нет связи с сервером"), 14, Kit.Muted); return; }
    if (g5Top.Count == 0) { P.Text(T("Пока никого — будьте первым!"), 14, Kit.Muted); return; }
    for (int i = 0; i < g5Top.Count; i++) {
      var r = g5Top[i]; var h = D.Heroes[r.Hero];
      P.Row("top" + i, h != null ? G5Icon(h) : null, (i + 1) + ". " + r.Name, i == 0 ? Kit.Gold : Kit.Text, h != null ? h.Name : "", new[] { RowWidget.Label((weekly ? "+" + Js.Str(r.Pct) + "% · " : "") + G5Time(r.Time)) });
    }
  }
  static IImage G5Icon(HeroDef h) { var f = Assets.Frame(h.Sprite, "down"); return f != null ? f.Img : null; }

  // ---------------------------------------------------------------- испытание дня
  void G5DrawDaily() {
    var di = Game.DailyInfo(); var R = Modes.MakeRift(D, Pr, di.Seed); double best = Pr.Daily[U.Str(di.Key)];
    P.Begin("daily", true);
    if (G5Head(T("Испытание дня"), "[b]" + T("Испытание дня.") + "[/b] " + T("Один уровень и одни условия на весь день. Первая победа за день: +5 zC."))) { P.End(); return; }
    P.Stat("[b]" + R.Level.Name + "[/b]");
    foreach (var m in di.Mods) P.Stat(T(m.Name) + ": " + T(m.Desc));
    P.Text(U.Truthy(best) ? T("Пройдено сегодня, лучшее время: ") + G5Time(best) : T("Сегодня ещё не пройдено"), 15, Kit.Muted);
    bool go = P.Button("go", T("Начать испытание"), "go");
    G5DrawTop(false);
    P.End();
    if (go) G5Go(() => Game.StartDaily());
  }

  // ---------------------------------------------------------------- испытание недели
  void G5DrawWeekly() {
    var wi = Game.WeekInfo(); var R = Modes.MakeRift(D, Pr, wi.Seed);
    var on = Game.WEEKLY_MODS.FindAll((m) => g5Weekly.Contains(m.Id));
    double pct = 0; foreach (var m in on) pct += m.Pct;
    P.Begin("weekly", true);
    if (G5Head(T("Испытание недели"), "[b]" + T("Испытание недели.") + "[/b] " + T("Один уровень на всю неделю, условия выбираете сами: каждое прибавляет к награде. Новый лучший результат недели даёт zCoin."))) { P.End(); return; }
    P.Stat("[b]" + R.Level.Name + "[/b]");
    for (int i = 0; i < Game.WEEKLY_MODS.Count; i += 3) {
      var row = Game.WEEKLY_MODS.GetRange(i, Math.Min(3, Game.WEEKLY_MODS.Count - i));
      var labels = new string[row.Count]; var kinds = new string[row.Count];
      for (int k = 0; k < row.Count; k++) { bool sel = g5Weekly.Contains(row[k].Id); labels[k] = (sel ? "✓ " : "") + T(row[k].Name) + " · +" + Js.Str(row[k].Pct) + "%"; kinds[k] = sel ? "go" : "tan"; }
      int hit = P.Buttons("wm" + i, labels, kinds, null, 34, 15);
      if (hit >= 0) { string id = row[hit].Id; if (!g5Weekly.Remove(id)) g5Weekly.Add(id); Snd("click"); }
    }
    foreach (var m in on) P.Text(T(m.Name) + ": " + T(m.Desc), 14, Kit.Muted);
    string key = U.Str(wi.Key);
    P.Text(T("Прибавка к награде: +") + Js.Str(pct) + "%" + (Pr.Weekly.Has(key) ? T(" · лучший результат недели: +") + Js.Str(Pr.Weekly[key]) + "%" : ""), 15, Kit.Muted);
    bool go = P.Button("go", T("Начать испытание"), "go");
    G5DrawTop(true);
    P.End();
    if (go) G5Go(() => Game.StartWeekly(new List<string>(g5Weekly)));
  }

  // ---------------------------------------------------------------- кооператив
  CoopSession G5Coop { get { return Game.Coop as CoopSession; } }
  CoopSession G5Ensure() {
    var c = G5Coop;
    if (c != null) return c;
    c = new CoopSession(Game, Net) { Toast = (s) => Say(s) };
    Game.Coop = c;
    Net.OnJoined = c.Joined; Net.OnPlayers = c.SetPlayers; Net.OnMsg = c.OnMessage; Net.OnClosed = c.Closed;
    Net.OnError = (m) => Say(m == "no_room" ? T("Комната не найдена") : m == "full" ? T("Комната заполнена: не больше 4 игроков") : m == "started" ? T("Забег в этой комнате уже начался") : m == "busy" ? T("Сервер занят") : T("Ошибка сервера"));
    return c;
  }
  void G5Fail() { Say(T("Нет связи с сервером: ") + (Net != null ? Net.Base() : "")); Snd("hurt"); }

  void G5DrawCoop() {
    var c = G5Coop; string role = c != null ? c.Role : null;
    PF.NetName(Pr);
    string act = null;
    P.Begin("coop", true);
    if (G5Head(T("Кооператив"), "[b]" + T("Кооператив по сети.") + "[/b] " + T("2–4 игрока в одном забеге: хозяин комнаты выбирает уровень, остальные входят по коду. Найденное оружие и броня — у того, кто подобрал; гости в конце получают монеты, опыт и материалы забега."))) { P.End(); return; }
    G5Field("name", T("Ваше имя: "), Pr.NetName, 16, false, (s) => { var t = G5CleanName(s); if (t.Length > 0) Pr.NetName = t; Game.Save(); });
    if (role == null) {
      bool wait = Net != null && Net.Connecting;
      if (P.Button("create", T("Создать комнату"), "go", wait)) act = "create";
      G5Field("code", "ABCD", g5Code, 4, true, (s) => g5Code = s.Trim().ToUpperInvariant());
      if (P.Button("join", T("Войти по коду"), "tan", wait)) act = "join";
    } else {
      P.Text(T("Комната: ") + "[s=24][b][c=#ffd76a]" + c.Code + "[/c][/b][/s] · " + (role == "host" ? T("вы хозяин — назовите код друзьям") : T("вы гость")), 16, Kit.Text, "center");
      foreach (var p in c.Players) {
        var h = p.Hero != null ? D.Heroes[p.Hero] : null;
        P.Row("p" + p.Pid, h != null ? G5Icon(h) : null, (p.Host ? "👑 " : "") + p.Name + (p.Pid == c.Me ? T(" (вы)") : ""), Kit.Text, h != null ? h.Name + " · " + T("ур. ") + Js.Str(p.Lvl) : T("выбирает героя…"));
      }
      if (role == "host") {
        var tabs = new List<TabDef> { new TabDef("rift", T("Случайный разлом")) };
        foreach (var l in PF.UnlockedLevels(Pr)) tabs.Add(new TabDef(l, l + " · " + D.Levels[l].Name));
        if (!tabs.Exists((t) => t.Key == g5Lvl)) g5Lvl = "rift";
        P.Tabs("lvl", tabs, g5Lvl, (k) => g5Lvl = k, true, true);
        if (P.Button("start", T("Начать забег"), "go", c.InRun)) act = "start";
      } else P.Text(T("Ждём, пока хозяин начнёт забег. Героя и оружие выберите заранее — хозяин видит ваш выбор."), 15, Kit.Muted, "center");
      if (P.Button("leave", T("Выйти из комнаты"), "danger", false, 36, 16)) act = "leave";
    }
    P.Gap(4);
    if (P.Button("server", (g5Server ? "▾ " : "▸ ") + T("Сервер"), "tan", false, 28, 14)) act = "server";
    if (g5Server) {
      G5Field("url", T("Адрес: "), Net != null ? Net.Base() : CoopNet.DEFAULT_URL, 120, false, (s) => { if (Net != null) Net.SetBase(s); Game.Save(); });
      P.Text(T("Сервер запускается командой node server/coop_server.js; с телефона укажите адрес компьютера в той же сети, например http://192.168.1.5:8790."), 13, Kit.Muted);
    }
    P.End();
    if (act != null) { G5Blur(); G5Act(act); }
  }
  void G5Act(string act) {
    switch (act) {
      case "server": g5Server = !g5Server; break;
      case "create":
        if (Net == null) { G5Fail(); return; }
        G5Ensure(); Net.Create(Pr.NetName, G5Fail); break;
      case "join":
        if (!G5CodeOk(g5Code)) { Say(T("Код комнаты — 4 знака")); return; }
        if (Net == null) { G5Fail(); return; }
        G5Ensure(); Net.Join(g5Code, Pr.NetName, G5Fail); break;
      case "start": {
        var c = G5Coop; string v = g5Lvl;
        Snd("portal"); Close();
        Say(c.HostStart(v == "rift" ? new CoopRunSpec { Mode = "rift" } : new CoopRunSpec { Mode = "story", Lid = v }));
        break;
      }
      case "leave": G5Coop.Leave(); break;
    }
  }
  static bool G5CodeOk(string s) {
    if (s == null || s.Length != 4) return false;
    foreach (char ch in s) if (!((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))) return false;
    return true;
  }
  static string G5CleanName(string s) {
    var sb = new StringBuilder();
    foreach (char ch in s ?? "") if ("<>\"&".IndexOf(ch) < 0) sb.Append(ch);
    string t = sb.ToString().Trim();
    return t.Length > 16 ? t.Substring(0, 16) : t;
  }

  // ---------------------------------------------------------------- поле ввода
  void G5Field(string key, string label, string value, int max, bool upper, Action<string> commit) {
    bool on = g5Focus == key;
    string text = on ? g5Buf : value;
    bool hint = key == "code";   // код: подпись — образец внутри пустого поля
    bool hit = P.Block("fld_" + key, 36, (b) => {
      double lw = hint ? 0 : K.Measure(label, K.Hand(16, 600)) + 8;
      if (!hint) K.Label(label, b.X, b.Cy, K.Hand(16, 600), Kit.Text, "left", "middle");
      var r = new Box(b.X + lw, b.Y, b.W - lw, b.H);
      K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), on ? Kit.Gold : Kit.Wd0); K.Rect(r, "#2a1d14");
      string font = K.Hand(hint ? 20 : 16, 600), shown = text;
      while (shown.Length > 1 && K.Measure(shown, font) > r.W - 24) shown = shown.Substring(1);   // длинный адрес — видно конец
      if (text.Length == 0 && hint && !on) K.Label(label, r.Cx, r.Cy, font, "rgba(205,184,155,0.45)", "center", "middle");
      else K.Label(shown + (on ? "|" : ""), hint ? r.Cx : r.X + 10, r.Cy, font, Kit.Text, hint ? "center" : "left", "middle");
    }, true);
    if (!hit || on) return;
    G5Blur();
    Snd("click");
    g5Focus = key; g5Buf = value ?? ""; g5Max = max; g5Upper = upper; g5Commit = commit;
    g5Touch = TouchKeyboard != null ? TouchKeyboard(g5Buf, max, key == "url") : null;
  }
  // Ввод за кадр в поле с фокусом.
  void G5Type() {
    if (g5Focus == null) return;
    if (g5Touch != null) {
      G5Set(g5Touch.Text);
      if (g5Touch.Done) G5Blur();
      return;
    }
    string s = TypedChars != null ? TypedChars() : null;
    if (string.IsNullOrEmpty(s)) return;
    foreach (char ch in s) {
      if (ch == '\n' || ch == '\r') { G5Blur(); return; }
      if (ch == '\b') { if (g5Buf.Length > 0) g5Buf = g5Buf.Substring(0, g5Buf.Length - 1); }
      else if (ch >= ' ') G5Set(g5Buf + ch);
    }
  }
  void G5Set(string s) {
    s = s ?? "";
    if (g5Upper) s = s.ToUpperInvariant();
    g5Buf = s.Length > g5Max ? s.Substring(0, g5Max) : s;
  }
  // Ввод закончен (другая кнопка, Enter, закрытие окна): значение применяется, как onchange в браузере.
  void G5Blur() {
    if (g5Focus == null) return;
    var f = g5Commit; string v = g5Buf;
    g5Focus = null; g5Touch = null; g5Commit = null;
    if (f != null) f(v);
  }
}

}
