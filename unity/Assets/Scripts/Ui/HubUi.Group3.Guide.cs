// Группа 3: показ обучения и постепенного открытия хаба (порт src/ui/guide.js; логика — Core/Guide.cs).
// Шаг обучения — строка цели вверху экрана и подсветка нужной кнопки; при входе в хаб — «Открыто: …».
// В Unity нет DOM: вместо подсветки кнопки (guideMark) окно отдаёт её id (GuideBtn), вместо классов кнопок верхней строки —
// флаги GuideSceneInfo. HUD (основная сессия) рисует это сам.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using SkyArc.Core;
using static SkyArc.Core.I18n;

namespace SkyArc.Ui {

// Что показать в верхней строке после смены сцены (guideScene): открыта ли кнопка (в JS — класс locked снят).
public sealed class GuideSceneInfo {
  public bool Heroes, Pets, Quests, Elements, Zpill;   // #btnHeroes, #btnPets, #btnQuests, #btnEl, .zpill
  public bool Caps;                                     // body.caps — подписи под кнопками боя
  public List<GuideFeature> Fresh = new List<GuideFeature>();   // только что открытое (уже объявлено сообщениями)
}

public sealed partial class HubUi {
  sealed class GuideCur { public World W; public GuideStep Step; public GuideStepMem S; public string Text; }
  GuideCur gStep;
  string gMark;
  double gWait;
  static readonly Stopwatch gClock = Stopwatch.StartNew();

  // Подсвеченная кнопка шага: atk | dodge | skill | ult | swap | pot | joy (джойстик) или null.
  public string GuideBtn { get { return gMark; } }
  // Текущий шаг (null — нет).
  public GuideStep GuideStepNow { get { return gStep != null ? gStep.Step : null; } }
  // Настройки от HUD: сенсорный экран (текст шага [0]) или клавиатура ([1]); идёт ли баннер (новый шаг ждёт его);
  // часы в мс (performance.now); событие телеметрии (имя, id, число забегов) — SA.Telemetry в JS.
  public bool GuideTouch;
  public Func<bool> GuideBannerBusy;
  public Func<double> GuideClock = () => gClock.Elapsed.TotalMilliseconds;
  public Action<string, string, double> GuideTelemetry;
  public Action<string> GuideMarkChanged;   // смена подсветки (guideMark)

  void GuideMark(string btn) {
    if (gMark == btn) return;
    gMark = btn;
    if (GuideMarkChanged != null) GuideMarkChanged(btn);
  }
  void GuideTel(string ev, string id, ProfileData pr) { if (GuideTelemetry != null) GuideTelemetry(ev, id, U.Or(pr.Stats["runs"], 0)); }

  // Каждый кадр: текст текущего шага обучения или null; btn — какую кнопку подсветить (null — никакую).
  public string GuideTick(World w, ProfileData pr, Hero h) { string b; return GuideTick(w, pr, h, out b); }
  public string GuideTick(World w, ProfileData pr, Hero h, out string btn) {
    // пока ведёт бот (обучение-демо, Core/Tour.cs), шаги обучения не идут; подсвечена кнопка, которой бот сейчас пользуется
    if (Game != null && Tour.Driving(Game)) { gStep = null; var cap = Tour.Caption(Game); btn = cap != null ? cap.Btn : null; GuideMark(btn); return null; }
    var cur = gStep;
    if (w.Kind != "dungeon" || (Game.Coop != null && Game.Coop.Role == "guest")) {
      if (cur != null) { gStep = null; GuideMark(null); }
      btn = null;
      return null;
    }
    double now = GuideClock();
    if (cur != null && cur.W == w && cur.Step.Done(w, pr, h, cur.S)) {
      Guide.Finish(pr, cur.Step.Id);
      GuideTel("guide_step", cur.Step.Id, pr);
      Snd("select");
      gWait = now + 450;   // короткая пауза: игрок видит, что шаг засчитан
      cur = null;
    }
    var want = Guide.NextStep(w, pr, h);
    if (cur != null && (cur.W != w || cur.Step != want)) cur = null;   // другая сцена, срочный шаг или условие пропало
    // новый шаг не показываем поверх баннера с названием уровня
    bool banner = GuideBannerBusy != null && GuideBannerBusy();
    if (cur == null && want != null && now >= gWait && !banner)
      cur = new GuideCur { W = w, Step = want, S = new GuideStepMem { X0 = h.X, Y0 = h.Y, Set0 = (int)pr.ActiveSet }, Text = want.Text[GuideTouch ? 0 : 1] };
    if (cur != gStep) { gStep = cur; GuideMark(cur != null ? cur.Step.Btn : null); }
    // разовые подсказки по событиям — в очередь сообщений
    if (w.Dungeon.Active != null && !Guide.StepDone(pr, "tipFight")) { Guide.Finish(pr, "tipFight"); Say(T("Перед ударом враг замахивается — в этот момент уходите скачком")); }
    if (w.Dungeon.Finished && !Guide.StepDone(pr, "tipPortal")) { Guide.Finish(pr, "tipPortal"); Say(T("Забег идёт до босса этажа. Выйдете раньше — найденное пропадёт")); }
    btn = gMark;
    return cur != null ? cur.Text : null;
  }

  // Событие мира (из OnEvents): разовая подсказка после зачистки комнаты.
  public void GuideEvent(GameEvent ev) {
    var pr = Game.Profile;
    if (ev.Type == "roomClear" && !Guide.StepDone(pr, "tipClear")) {
      Guide.Finish(pr, "tipClear");
      Say(T("Комната зачищена. Сундук открывается кнопкой атаки"));
      Say(T("Синие сферы — энергия, красные — здоровье"));
    }
  }

  // «Пропустить обучение» (кнопка паузы).
  public void GuideSkip() {
    GuideTel("guide_skip", null, Game.Profile);
    Guide.Skip(Game.Profile);
    gStep = null; GuideMark(null);
    Game.Save();
  }

  // Смена сцены: кнопки верхней строки — только открытое; в хабе — объявить новое и отметить его знаком над NPC.
  public GuideSceneInfo GuideScene(string kind, World w) {
    var pr = Game.Profile;
    gStep = null; GuideMark(null);
    var fresh = kind == "hub" ? Guide.Sync(pr) : new List<GuideFeature>();
    var o = new GuideSceneInfo {
      Heroes = Guide.Open(pr, "heroes"),
      Pets = Guide.Open(pr, "town") || pr.Pets.Count > 0,
      Quests = Guide.Open(pr, "quests"),
      Elements = Guide.Open(pr, "elements"),
      Zpill = Guide.Open(pr, "heroes") || pr.Zcoin > 0,
      Caps = Guide.Caps(pr),
      Fresh = fresh,
    };
    if (fresh.Count == 0) return o;
    Snd("rare");
    foreach (var f in fresh) GuideTel("feature_open", f.Id, pr);
    for (int i = 0; i < Math.Min(3, fresh.Count); i++) Say(T("Открыто: ") + fresh[i].Name + " — " + fresh[i].Hint);
    if (fresh.Count > 3) {
      var rest = new List<string>();
      for (int i = 3; i < fresh.Count; i++) rest.Add(fresh[i].Name);
      Say(T("…и ещё: ") + string.Join(", ", rest));
    }
    foreach (var n in w.Npcs) if (string.IsNullOrEmpty(n.HeroId) && n.Plot < 0 && fresh.Exists((f) => f.Id == Guide.NpcFeature(n))) n.Mark = true;
    Game.Save();
    return o;
  }
}

}
