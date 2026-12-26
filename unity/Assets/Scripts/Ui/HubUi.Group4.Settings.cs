// Группа 4 — настройки (panelSettings, settingsData/bindSettingsData, langButtons/bindLang, setDevMoney из src/ui/ui.js) и лицензии (panelLicenses).
// Вкладки как в веб-версии: Основное · Управление · Интерфейс · Звук · Язык · Аккаунт. Значения пишутся в Profile.Settings (известные ядру поля)
// и в Profile.Settings.Extra (настройки интерфейса: aimMode, caps, textScale, saver — ключи как в JS-сохранении).
// Платформенное (громкость, язык, буфер обмена, тексты лицензий, правка кнопок HUD) — через поля-делегаты, их подключает связка.
using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  public Action<string> OnLanguage;           // выбран язык (уже записан в хранилище, I18n.StorageKey): связка ставит I18n.Lang и перезагружает данные
  public Func<bool> LangBusy;                 // в забеге или в комнате кооператива: смена языка (перезапуск сцены) ждёт выхода
  public Action OnSettingsBack;               // «Назад» из настроек (в JS — окно паузы); null — просто закрыть
  public Action OnLayoutEdit;                 // «Кнопки и джойстик: расположение и размер» (SA.Layout.edit); null — кнопка неактивна
  public Action<double> OnTextScale;          // «Размер текста» изменён (значение уже в Settings.Extra.textScale)
  public Action<string> CopyText;             // экспорт сохранения: положить текст в буфер обмена / поделиться
  public Func<string> PasteText;              // импорт сохранения: текст из буфера обмена
  public Func<string, string> LicenseText;    // текст лицензии по ключу (OFL-PixelifySans, OFL-PressStart2P, MIT-Capacitor, MPL-2.0, Apache-2.0, THIRD-PARTY) или null
  public bool TouchDevice;                    // сенсорный экран: другие подписи прицела, без подсказки клавиш

  string g4SetTab = "main";                   // this.setTab — вкладка сохраняется между открытиями
  string g4LicOpen;                           // открытый текст лицензии
  string g4LangPicked;                        // выбранный язык (до перезагрузки данных связкой)
  static string g4SaveBuffer;                 // последний экспорт: импорт без буфера обмена берёт его

  static readonly string[][] G4Langs = { new[] { "ru", "Русский" }, new[] { "en", "English" }, new[] { "kk", "Қазақша" } };   // SA.LANGS

  // HTML-строка перевода из JS (ключ — фрагмент разметки) → чистый текст: теги убраны, <br> — перенос.
  static string G4Html(string s) {
    var sb = new StringBuilder();
    int i = 0;
    while (i < s.Length && (s[i] == '>' || s[i] == ' ')) i++;   // хвост тега из предыдущего фрагмента
    for (; i < s.Length; i++) {
      if (s[i] == '<') {
        int j = s.IndexOf('>', i);
        string tag = j > i ? s.Substring(i + 1, j - i - 1) : "";
        if (tag.StartsWith("br", StringComparison.Ordinal)) sb.Append('\n');
        if (j < 0) break;
        i = j; continue;
      }
      sb.Append(s[i]);
    }
    return sb.ToString().Trim();
  }

  JObject G4Ex() { if (Pr.Settings.Extra == null) Pr.Settings.Extra = new JObject(); return Pr.Settings.Extra; }
  JToken G4ExGet(string k) { return Pr.Settings.Extra != null ? Pr.Settings.Extra[k] : null; }
  // истинность значения по правилам JS
  bool G4ExTrue(string k) {
    var t = G4ExGet(k);
    if (t == null) return false;
    switch (t.Type) {
      case JTokenType.Boolean: return (bool)t;
      case JTokenType.Integer: case JTokenType.Float: { double v = (double)t; return v != 0 && !double.IsNaN(v); }
      case JTokenType.String: return ((string)t).Length > 0;
      case JTokenType.Null: case JTokenType.Undefined: return false;
      default: return true;
    }
  }
  double G4TextScale() { var t = G4ExGet("textScale"); double v = t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) ? (double)t : 0; return v != 0 && !double.IsNaN(v) ? v : 1.15; }

  // Переключатель с неактивным состоянием (у Panel.Toggle его нет): галочка + подпись; true — нажат.
  bool G4Toggle(string key, string label, bool value, bool disabled = false) {
    double h = Math.Max(26, RichText.Draw(K, label, 0, 0, P.Inner - 30, 16, Kit.Text, "left", false));
    bool hit = P.Block(key, h, (b) => {
      K.G.GlobalAlpha = disabled ? 0.45 : 1;
      K.Rect(new Box(b.X, b.Y + 3, 20, 20), Kit.Wd0); K.Rect(new Box(b.X + 2, b.Y + 5, 16, 16), value ? Kit.Gold : Kit.Wd2);
      if (value) K.Label("✓", b.X + 10, b.Y + 13, K.Hand(15, 700), Kit.Wd0, "center", "middle");
      RichText.Draw(K, label, b.X + 28, b.Y + 2, b.W - 30, 16, Kit.Text);
      K.G.GlobalAlpha = 1;
    }, !disabled);
    if (hit) Snd("click");
    return hit;
  }
  // Ползунок с шагом 0.05 (как input range step=0.05).
  double G4Slider(string key, string label, double v) {
    double nv = P.Slider(key, label, v);
    return nv == v ? v : Math.Round(nv * 20) / 20;
  }

  // setDevMoney: при выключении кошелёк сбрасывается к 0, чтобы не путать с заработанным.
  void G4SetDevMoney(bool on) {
    var pr = Pr;
    pr.Settings.DevMoney = on;
    if (on) { pr.Coins = 9999999; pr.Zcoin = 9999999; } else { pr.Coins = 0; pr.Zcoin = 0; }
    Game.Save();
    Say(on ? T("Бесконечные деньги включены") : T("Бесконечные деньги выключены"));
  }

  // Вопрос «да/нет», после которого окно закрывается само (сброс, импорт): в отличие от Ask окно не возвращается после «да».
  void G4Ask(string text, string yes, Action onYes) {
    string back = Open; var obj = Obj;
    Open = null;
    Win.Ask(text, yes, () => { Open = back; Obj = obj; onYes(); }, () => { Open = back; Obj = obj; });
  }

  // ---------------------------------------------------------------- настройки
  // Окно во весь экран (как в веб-версии): вкладки слева, разделы по центру, переключатели «Выкл. | Вкл.»,
  // карточки-пресеты (графика, прицел), снизу — язык, лицензии и сброс.
  static readonly string[] G4Tabs = { "main", "ctrl", "ui", "sound", "lang", "data" };
  // Частота кадров из настроек (старые сохранения — по «экономии батареи»); переключатель, включённый по умолчанию.
  public static bool WeakDevice;   // слабое устройство (≤ 2 ГБ памяти или ≤ 4 ядер; ставит SkyArcView): без своей настройки — 30 кадров/с
  public static int FpsOf(ProfileData pr) { var ex = pr.Settings.Extra; var t = ex != null ? ex["fps"] : null; if (t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float)) return (int)(double)t; t = ex != null ? ex["saver"] : null; return (t != null && t.Type == JTokenType.Boolean && (bool)t) || WeakDevice ? 30 : 60; }
  public static bool OnByDefault(ProfileData pr, string key) { var ex = pr.Settings.Extra; var t = ex != null ? ex[key] : null; return t == null || t.Type != JTokenType.Boolean || (bool)t; }
  void G4DrawSettings() {
    var s = Pr.Settings; bool rel = D.Sys.BuildRelease, touch = TouchDevice;
    string tab = Array.IndexOf(G4Tabs, g4SetTab) >= 0 ? g4SetTab : "main";
    P.OffText = T("Выкл."); P.OnText = T("Вкл.");
    bool reset = false, lic = false, langBtn = false;
    string langName = G4Langs[0][1]; foreach (var l in G4Langs) if (l[0] == (g4LangPicked ?? I18n.Lang)) langName = l[1];
    bool back = P.BeginSide("settings", T("НАСТРОЙКИ"), T("Время: ") + DateTime.Now.ToString("HH:mm"), "stab",
      new[] { new TabDef("main", T("Основное")), new TabDef("ctrl", T("Управление")), new TabDef("ui", T("Интерфейс")), new TabDef("sound", T("Звук")), new TabDef("lang", T("Язык")), new TabDef("data", T("Аккаунт")) },
      tab, (k) => g4SetTab = k, (fb) => {
        double bw = Math.Min(190, (fb.W - 120) / 3), x = fb.Cx - (bw * 3 + 24) / 2 + 30;
        K.Label(T("Язык"), x - 12, fb.Cy, K.Hand(17, 600), "#d9c39a", "right", "middle");
        langBtn = P.FootButton("langBtn", new Box(x, fb.Cy - 16, bw, 32), langName, "alt");
        lic = P.FootButton("licBtn", new Box(x + bw + 12, fb.Cy - 16, bw, 32), T("Лицензии"));
        reset = P.FootButton("resetBtn", new Box(x + bw * 2 + 24, fb.Cy - 16, bw, 32), T("Сбросить прогресс"), "danger");
      });
    if (tab == "main") {
      string gfx = G4ExGet("gfx") != null && G4ExGet("gfx").Type == JTokenType.String ? (string)G4ExGet("gfx") : "auto";
      P.Sec(T("Качество графики"));
      string[] keys = { "auto", "high", "low", "min" };
      int gi = P.Presets("gfx", new[] {
        new[] { "◉", T("Авто"), T("Качество подстраивается под скорость устройства") },
        new[] { "✦", T("Высокое"), T("Полное разрешение. Для мощных устройств") },
        new[] { "❄", T("Экономия"), T("Мельче картинка, выше скорость, меньше нагрев") },
        new[] { "▽", T("Минимум"), T("Для слабых телефонов: меньше разрешение, без света и погоды") } }, Array.IndexOf(keys, gfx));
      if (gi >= 0) {
        G4Ex()["gfx"] = keys[gi];
        // «Минимум» сразу выключает свет и погоду и ставит 30 кадров/с; «Высокое» включает эффекты обратно
        if (keys[gi] == "min") { G4Ex()["light"] = false; G4Ex()["weather"] = false; if (FpsOf(Pr) > 30) { G4Ex()["fps"] = 30; G4Ex()["saver"] = true; } }
        else if (keys[gi] == "high") { G4Ex()["light"] = true; G4Ex()["weather"] = true; }
        Game.Save();
      }
      P.Sec(T("Частота кадров"));
      int[] fpsOpts = { 30, 45, 60, 90, 120 };
      int fi = P.Choice("fps", T("Кадров в секунду"), new[] { "30", "45", "60", "90", "120" }, Array.IndexOf(fpsOpts, FpsOf(Pr)));
      if (fi >= 0) { G4Ex()["fps"] = fpsOpts[fi]; G4Ex()["saver"] = fpsOpts[fi] <= 30; Game.Save(); }
      P.Hint(T("Выше частота — плавнее, но сильнее греется и тратит батарею. Больше, чем умеет экран, не будет."));
      bool sf = G4ExTrue("showFps");
      if (P.Switch("optFpsShow", T("Показывать FPS"), sf) != sf) { G4Ex()["showFps"] = !sf; Game.Save(); }
      P.Sec(T("Эффекты"));
      foreach (var e in new[] { new[] { "light", "optLight", "Свет и свечение", "Огни, факелы, сияние предметов и порталов" }, new[] { "weather", "optWeather", "Погода и частицы", "Дождь, снег, лепестки, светлячки" }, new[] { "shake", "optShake", "Тряска экрана", null } }) {
        bool v = OnByDefault(Pr, e[0]);
        if (P.Switch(e[1], T(e[2]), v, false, e[3] != null ? T(e[3]) : null) != v) { G4Ex()[e[0]] = !v; Game.Save(); }
      }
    } else if (tab == "ctrl") {
      bool manual = G4ExGet("aimMode") != null && G4ExGet("aimMode").Type == JTokenType.String && (string)G4ExGet("aimMode") == "manual";
      P.Sec(T("Способ прицеливания"));
      int ai = P.Presets("aim", new[] {
        new[] { "◎", T("Автоприцел"), T("Удар сам находит ближайшего врага") },
        new[] { "➶", T("Ручной прицел"), touch ? T("Тяните кнопку атаки в сторону удара") : T("Бьёт туда, куда смотрит мышь") } }, manual ? 1 : 0);
      if (ai >= 0) { G4Ex()["aimMode"] = ai == 1 ? "manual" : "auto"; Game.Save(); }
      P.Sec(T("Бой"));
      bool auto = P.Switch("optAuto", T("Автоатака"), s.AutoAttack, manual, T("Автоатака бьёт ближайшего врага сама и работает при автоприцеле."));
      if (auto != s.AutoAttack) { s.AutoAttack = auto; Game.Save(); }
      bool caps = Guide.Caps(Pr);
      if (P.Switch("optCaps", T("Подписи под кнопками боя"), caps) != caps) { G4Ex()["caps"] = !caps; Game.Save(); }
      P.Sec(T("Кнопки и джойстик"));
      if (P.Button("layoutBtn", T("Расположение и размер каждой кнопки"), "tan", OnLayoutEdit == null, 40, 16)) { var f = OnLayoutEdit; Close(); P.End(); f(); return; }
      if (!touch) P.Text(G4Html(T("<div class=\"help\">WASD — движение · ЛКМ/J — атака (удержание — заряд), рядом с NPC и предметами — действие · Пробел — скачок · Q — навык · R — ульта · X — сменить оружие · F — зелье · E — действие<br>H — герои · P — питомцы · L — задания · K — стихии · M — карта</div>")), 14, Kit.Muted);
    } else if (tab == "ui") {
      P.Sec(T("Размеры"));
      double[] fs = { 0.9, 1, 1.15, 1.3 }, bs = { 0.85, 1, 1.15, 1.3 }; string[] fn = { "S", "M", "L", "XL" };
      int hit = P.Choice("fs", T("Размер текста"), fn, Array.IndexOf(fs, G4TextScale()));
      if (hit >= 0) { G4Ex()["textScale"] = fs[hit]; if (OnTextScale != null) OnTextScale(fs[hit]); Game.Save(); }
      var bt = G4ExGet("btnScale"); double bv = bt != null && (bt.Type == JTokenType.Integer || bt.Type == JTokenType.Float) ? (double)bt : 1;
      int bh = P.Choice("bs", T("Размер кнопок боя"), fn, Array.IndexOf(bs, bv));
      if (bh >= 0) { G4Ex()["btnScale"] = bs[bh]; Game.Save(); }
      P.Hint(T("Кнопки растут от правого нижнего угла. Каждую можно передвинуть: «Управление» → «Кнопки и джойстик»."));
      if (P.Button("layoutBtn2", T("Настроить кнопки") + " — " + T("Свои места и размер каждой кнопки и джойстика"), "go", OnLayoutEdit == null, 40, 15)) { var f = OnLayoutEdit; Close(); P.End(); f(); return; }
      P.Sec(T("Бой на экране"));
      bool dmg = P.Switch("optDmg", T("Числа урона"), s.ShowDamage);
      if (dmg != s.ShowDamage) { s.ShowDamage = dmg; Game.Save(); }
    } else if (tab == "sound") {
      P.Sec(T("Громкость"));
      double v = G4Slider("vol", T("Звуки"), s.Sound);
      if (v != s.Sound) { s.Sound = v; if (SetVolume != null) SetVolume(v); Game.Save(); }
      double m = G4Slider("mus", T("Музыка"), s.Music);
      if (m != s.Music) { s.Music = m; if (SetMusic != null) SetMusic(m); Game.Save(); }
    } else if (tab == "lang") {
      P.Sec(T("Язык игры"));
      string cur = g4LangPicked ?? I18n.Lang;
      var names = new string[G4Langs.Length]; var kinds = new string[G4Langs.Length];
      for (int i = 0; i < G4Langs.Length; i++) { names[i] = G4Langs[i][1]; kinds[i] = G4Langs[i][0] == cur ? "go" : "tan"; }
      int hit = P.Buttons("lang", names, kinds, null, 40, 17);
      if (hit >= 0) G4PickLang(G4Langs[hit][0]);
    } else {
      G4Data();
      // сохранение текстом: перенос вручную
      P.Sec(T("Сохранение текстом"));
      P.Text(T("Скопируйте сохранение, чтобы перенести его вручную, или вставьте скопированное ранее."), 14, Kit.Muted);
      int io = P.Buttons("saveio", new[] { T("Копировать сохранение"), T("Вставить сохранение") }, null, null, 36, 15);
      if (io == 0) G4Export();
      else if (io == 1) G4Import();
      if (!rel) {
        P.Section(G4Html(T("<details class=\"dev\"><summary>Режим тестирования</summary><label><input type=\"checkbox\" id=\"optMoney\"")));
        if (G4Toggle("optMoney", G4Html(T("> Бесконечные деньги</label><label><input type=\"checkbox\" id=\"optUnlock\"")), s.DevMoney)) G4SetDevMoney(!s.DevMoney);
        if (G4Toggle("optUnlock", G4Html(T("> Все уровни открыты</label></details>")), s.DevUnlock)) { s.DevUnlock = !s.DevUnlock; Game.Save(); }
      }
    }
    P.End();
    if (langBtn) g4SetTab = "lang";
    if (lic) { g4LicOpen = null; Switch("licenses"); return; }
    if (reset) { G4Ask(T("Удалить сохранение и начать заново?"), T("Сбросить прогресс"), () => { Game.Profile = PF.Reset(Game.Storage); Close(); Game.StartHub(); }); return; }
    if (back && Open == "settings") { var f = OnSettingsBack; Close(); if (f != null) f(); }
  }

  // Данные: аккаунт, облако, код восстановления, UID, статистика, удаление (settingsData и bindSettingsData).
  string g4Link = "—"; bool g4Wait;
  static string G4When(double t) { return t <= 0 ? "" : DateTimeOffset.FromUnixTimeMilliseconds((long)t).ToLocalTime().ToString("dd.MM HH:mm", System.Globalization.CultureInfo.InvariantCulture); }
  void G4Note(string t) { P.Text(t, 14, Kit.Muted); }
  void G4Data() {
    var C = Cloud; var A = Auth;
    if (A != null && A.Available) {
      if (A.Google) {
        P.Section(T("Аккаунт Google"));
        G4Note(A.Who); G4Note(T("Прогресс и zCoin сохраняются в аккаунте: войдите с ним на другом устройстве — всё подтянется."));
        if (P.Button("gOut", T("Выйти"), "tan", g4Wait, 36, 15))
          G4Ask(T("Выйти из аккаунта Google? Игра продолжится гостем, а прогресс и zCoin аккаунта останутся в облаке — войти снова можно в любой момент."), T("Выйти"), () => {
            g4Wait = true; A.SignOut((ok, t) => { g4Wait = false; Say(ok ? T("Вы вышли из аккаунта") : t); });
          });
      } else {
        P.Section(T("Вы играете как гость"));
        G4Note(T("Войдите через Google, чтобы прогресс и zCoin не потерялись при смене телефона. Прогресс гостя перейдёт в аккаунт."));
        if (P.Button("gIn", T("Войти через Google"), "go", A.Busy, 40, 16)) A.SignIn((ok, t, applied) => Say(t));
      }
    }
    P.Section(T("Облачное сохранение"));
    if (C == null || !C.Enabled) G4Note(T("Появится, когда к игре будет подключён сервер. Сейчас прогресс хранится только на этом устройстве."));
    else {
      G4Note(C.Text + (C.LastSyncAt > 0 ? " · " + G4When(C.LastSyncAt) : ""));
      int cb = P.Buttons("cloud", new[] { T("Сохранить сейчас"), T("Загрузить из облака") }, null, new[] { g4Wait, g4Wait }, 36, 15);
      if (cb == 0) { g4Wait = true; Game.Save(); C.Push(true, (ok) => { g4Wait = false; Say(ok ? T("Сохранено в облаке") : C.Text); }); }
      else if (cb == 1) {
        g4Wait = true;
        C.Pull((r) => {
          g4Wait = false;
          if (r == null) { Say(T("В облаке нет сохранения новее этого")); return; }
          G4Ask(T("Загрузить сохранение из облака? Прогресс на этом устройстве заменится."), T("Загрузить"), () => C.Apply(r));
        });
      }
      P.Section(T("Код восстановления"));
      G4Note(T("Запишите его: с ним прогресс можно перенести на другой телефон или вернуть после переустановки. Код — единственный ключ к сохранению, никому его не показывайте."));
      string code = C.RecoveryCode;
      if (code == "") G4Note(T("Код появится после первого сохранения в облаке."));
      else { P.Text("[b]" + code + "[/b]", 16, Kit.Text, "center"); if (P.Button("cloudCopy", T("Копировать"), "tan", false, 34, 15)) { if (CopyText != null) CopyText(code); Say(T("Код скопирован")); } }
      P.Section(T("Общий zCoin"));
      G4Note(T("zCoin общие для всех приложений игры, где введён этот код: купили в одном — пополнились и в других."));
      if (D.Sys.Net.Topup) {
        P.Section(T("UID игрока"));
        G4Note(T("UID и одноразовый код связывают игру с сайтом игры. Код действует 10 минут, никому его не сообщайте."));
        P.Text("[b]" + g4Link + "[/b]", 16, Kit.Text, "center");
        if (P.Button("linkCode", T("Получить код"), "tan", g4Wait, 34, 15)) {
          g4Wait = true;
          C.LinkCode((st, uid, one) => { g4Wait = false; if (st == 200) g4Link = uid + " · " + T("код ") + one; else Say(st == 429 ? T("Слишком много запросов. Подождите минуту.") : T("Нет связи с сервером")); });
        }
      }
      P.Section(T("Перенести прогресс сюда"));
      if (P.Button("cloudRestore", T("Вставить код из буфера"), "tan", g4Wait, 36, 15)) {
        string paste = PasteText != null ? PasteText() : "";
        if (SharedWallet.ParseCode(paste) == null) { Say(T("Неверный код восстановления: проверьте, все ли знаки введены")); Snd("hurt"); }
        else G4Ask(T("Перенести прогресс по коду? Сохранение на этом устройстве заменится."), T("Перенести"), () => { g4Wait = true; C.Restore(paste, (ok, t) => { g4Wait = false; if (!ok) Say(t); }); });
      }
    }
    if (Tm != null && Tm.Available) {
      if (G4Toggle("optTm", T("Отправлять анонимную статистику и отчёты о сбоях"), Tm.On)) Tm.SetEnabled(!Tm.On);
      G4Note(T("Без имени и личных данных: какие уровни проходят, где погибают и какие ошибки случаются. Помогает чинить игру."));
    }
    if (C != null && C.Enabled) {
      P.Section(T("Удаление аккаунта"));
      G4Note(T("Сотрёт прогресс, zCoin и все данные игры на сервере и на этом устройстве. Вернуть их будет нельзя."));
      if (P.Button("accDel", T("Удалить аккаунт"), "danger", g4Wait, 36, 16))
        G4Ask(T("Удалить аккаунт, весь прогресс и купленные zCoin навсегда?"), T("Удалить аккаунт"), () => {
          g4Wait = true;
          Auth.Remove((ok, t) => {
            g4Wait = false;
            if (!ok) { Say(t); return; }
            Game.Profile = PF.Reset(Game.Storage);
            if (SharedZc != null) SharedZc.Adopt();
            Close(); Game.StartHub(); Say(T("Аккаунт удалён"));
          });
        });
    }
  }

  // bindLang: тот же язык — ничего; иначе сохранить игру и выбор языка, остальное (перезагрузка данных) — у связки.
  void G4PickLang(string l) {
    if (l == (g4LangPicked ?? I18n.Lang)) return;
    Game.Save();
    try { Game.Storage.Set(I18n.StorageKey, l); } catch (Exception) { /* как приватный режим браузера */ }
    g4LangPicked = l;
    // перезапуск сцены оборвал бы забег и связь с кооперативом — тогда язык сменится сам, когда игрок вернётся в хаб (TickLang)
    if (LangBusy != null && LangBusy()) {
      g4LangWait = l == I18n.Lang ? null : l;
      Snd("click");
      if (g4LangWait != null) Say(T("Язык сменится, когда вы вернётесь в хаб и выйдете из кооператива"));
      return;
    }
    if (OnLanguage != null) OnLanguage(l);
  }
  public void PickLang(string l) { G4PickLang(l); }   // выбор языка с заставки
  string g4LangWait;
  public void SettingsTab(string t) { g4SetTab = t; }   // открыть настройки на вкладке (после перезапуска сменой языка)
  // Каждый кадр: отложенная смена языка, как только забег и кооператив позади.
  public void TickLang() {
    if (g4LangWait == null || (LangBusy != null && LangBusy()) || OnLanguage == null) return;
    string l = g4LangWait; g4LangWait = null;
    Game.Save();
    OnLanguage(l);
  }

  void G4Export() {
    string json = Pr.ToJson();
    g4SaveBuffer = json;
    if (CopyText != null) CopyText(json);
    Say(T("Сохранение скопировано"));
  }
  void G4Import() {
    string text = PasteText != null ? PasteText() : g4SaveBuffer;
    if (string.IsNullOrEmpty(text) || text.Trim().Length == 0) { Say(T("Нет скопированного сохранения")); Snd("hurt"); return; }
    ProfileData p;
    try {
      p = PF.Migrate(DataLoader.ParseObj(text.Trim()));
    } catch (Exception) { Say(T("Не удалось прочитать сохранение")); Snd("hurt"); return; }
    G4Ask(T("Загрузить сохранение из текста? Прогресс на этом устройстве заменится."), T("Загрузить"), () => {
      // как ProfileService.Load: закрыли во время забега — правила поражения
      if (p.RunBackup != null) PF.EndRun(p, false);
      PF.ApplyDev(p);
      Game.Profile = p; bool ok = Game.Save();
      Close(); Game.StartHub();
      Say(ok ? T("Сохранение загружено") : T("Не удалось сохранить"));
    });
  }

  // ---------------------------------------------------------------- лицензии
  // Тексты — из бандла (assets/fonts/OFL-*.txt, assets/licenses/*.txt), на английском, как в оригинале.
  static readonly string[][] G4LicRows = {
    new[] { "Montserrat", "шрифт текста", "SIL Open Font License 1.1 · © 2011 The Montserrat Project Authors", "OFL-Montserrat" },
    new[] { "Pixelify Sans", "пиксельный шрифт", "SIL Open Font License 1.1 · © 2021 The Pixelify Sans Project Authors", "OFL-PixelifySans" },
    new[] { "Press Start 2P", "шрифт заголовков и чисел", "SIL Open Font License 1.1 · © 2012 The Press Start 2P Project Authors", "OFL-PressStart2P" },
    new[] { "Capacitor", "оболочка приложения для Android", "MIT License · © 2017-present Drifty Co.", "MIT-Capacitor" },
    new[] { "Capacitor Native Purchases", "покупки в Google Play", "Mozilla Public License 2.0 · github.com/Cap-go/capacitor-native-purchases", "MPL-2.0" },
    new[] { "AndroidX, Kotlin, Apache Cordova", "системные библиотеки Android", "Apache License 2.0", "Apache-2.0" },
    new[] { "Все сторонние компоненты", "полный список", "", "THIRD-PARTY" },
  };
  // разбитый на абзацы текст и их высоты (считаются раз на ширину окна: рисуются только видимые абзацы)
  string g4LicKey; double g4LicW; readonly List<string> g4LicParas = new List<string>(); readonly List<double> g4LicH = new List<double>();

  string G4Lic(string key) { if (LicenseText == null) return null; try { return LicenseText(key); } catch (Exception) { return null; } }

  void G4DrawLicenses() {
    P.Begin("licenses", true);
    P.Head(T("Лицензии"), T("В игре используются свободные шрифты и библиотеки — спасибо их авторам. Тексты лицензий приведены на английском, как в оригинале."));
    int n = 0;
    foreach (var r in G4LicRows) {
      string key = r[3];
      if (G4Lic(key) == null) continue;
      n++;
      string name = r[0] == "Все сторонние компоненты" ? T(r[0]) : r[0];
      string desc = "[c=#cdb79b]· " + T(r[1]) + "[/c]" + (r[2].Length > 0 ? "\n" + r[2] : "");
      P.Row("lic_" + key, null, name, Kit.Text, desc, new[] { RowWidget.Btn("txt", T("Текст"), () => { Snd("click"); g4LicOpen = g4LicOpen == key ? null : key; }, g4LicOpen == key ? "go" : "tan") }, null, "§");
    }
    if (n == 0) P.Text(T("Тексты лицензий не найдены"), 15, Kit.Muted, "center");
    string text = g4LicOpen != null ? G4Lic(g4LicOpen) : null;
    if (text != null) {
      double w = P.Inner - 16;
      if (g4LicKey != g4LicOpen || g4LicW != w) {
        g4LicKey = g4LicOpen; g4LicW = w; g4LicParas.Clear(); g4LicH.Clear();
        foreach (var para in text.Replace("\r", "").Replace("\t", "    ").Split('\n')) {
          string t = para.Length == 0 ? " " : para.Replace("[", "(").Replace("]", ")");   // [..] — разметка RichText
          g4LicParas.Add(t); g4LicH.Add(Math.Max(14, RichText.Draw(K, t, 0, 0, w, 13, "#d8cfc0", "left", false, 1.15)));
        }
      }
      P.Block("lictop", 6, (b) => K.Rect(new Box(b.X, b.Y + 2, b.W, 2), "#5e432b"));
      for (int i = 0; i < g4LicParas.Count; i++) {
        string t = g4LicParas[i];
        P.Block("lp" + i, g4LicH[i] - 8, (b) => RichText.Draw(K, t, b.X + 8, b.Y, w, 13, "#d8cfc0", "left", true, 1.15));
      }
    }
    P.Gap(6);
    bool back = P.Button("backBtn", T("Назад"));
    P.End();
    if (back && Open == "licenses") { g4SetTab = "data"; Switch("settings"); }
  }

  // Автотест: тексты лицензий из папок проекта (в игре их подключает связка через LicenseText).
  static Func<string, string> G4TestLicenses() {
    return (key) => {
      try {
        var d = new System.IO.DirectoryInfo(AppContext.BaseDirectory);
        while (d != null && !System.IO.Directory.Exists(System.IO.Path.Combine(d.FullName, "assets", "licenses"))) d = d.Parent;
        if (d == null) return null;
        foreach (var sub in new[] { "fonts", "licenses" }) {
          string p = System.IO.Path.Combine(d.FullName, "assets", sub, key + ".txt");
          if (System.IO.File.Exists(p)) return System.IO.File.ReadAllText(p, Encoding.UTF8);
        }
      } catch (Exception) { }
      return null;
    };
  }
}

}
