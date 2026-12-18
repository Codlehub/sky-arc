// Первый час игрока (порт src/core/guide.js): что уже открыто в хабе и кристалле и чему учит первый забег.
// Логика без интерфейса (показ — слой UI). Состояние — profile.guide: { seen, steps } (ProfileData.Guide).
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

// Возможность хаба: [id, название, где искать, условие].
public sealed partial class GuideFeature {
  public string Id, Name, Hint;
  public Func<ProfileData, bool> When;
}

// Память шага обучения (в JS — объект s, который ведёт src/ui/guide.js): где стоял герой и какой комплект был в руках.
public sealed partial class GuideStepMem { public double X0, Y0; public int Set0; }

// Шаг обучения: показывается, когда выполнено When, и закрывается действием игрока (Done).
// Text — [для сенсорного экрана, для клавиатуры]; Btn — какую кнопку подсветить (null — никакую).
public sealed partial class GuideStep {
  public string Id, Btn;
  public bool Seq;
  public string[] Text;
  public Func<World, ProfileData, Hero, bool> When;
  public Func<World, ProfileData, Hero, GuideStepMem, bool> Done;
}

public static partial class Guide {
  static bool Cl(ProfileData p, int i) { return p.Cleared != null && p.Cleared[GameData.Current.LevelOrder[i]] != null; }
  // «вернулся из первого забега»: погиб, прошёл уровень или пошёл во второй забег
  static bool Ran(ProfileData p) { return U.Or(p.Stats["runs"], 0) >= 2 || U.Or(p.Stats["deaths"], 0) >= 1 || (p.Cleared != null ? p.Cleared.Count : 0) > 0; }

  // Возможности открываются по мере прогресса: [id, название, где искать, условие].
  // Новичок видит кристалл, торговца, кузнеца и героев на постаментах (их можно купить сразу); остальное появляется с сообщением «Открыто: …».
  // В JS списки строятся один раз при загрузке скрипта (язык уже выбран); здесь — при первом обращении и заново при смене языка.
  static List<GuideFeature> features;
  static List<GuideStep> steps;
  static string builtLang;
  static void Ensure() {
    if (features != null && builtLang == Lang) return;
    builtLang = Lang;
    features = BuildFeatures();
    steps = BuildSteps();
  }
  public static List<GuideFeature> FEATURES { get { Ensure(); return features; } }
  public static List<GuideStep> STEPS { get { Ensure(); return steps; } }

  static GuideFeature F(string id, string name, string hint, Func<ProfileData, bool> when) { return new GuideFeature { Id = id, Name = name, Hint = hint, When = when }; }
  static List<GuideFeature> BuildFeatures() {
    return new List<GuideFeature> {
      F("heroes", T("Наставник и зал героев"), T("новые герои и навыки — в лобби"), Ran),
      F("grocer", T("Лавочница"), T("зелья и корм — в лавке справа"), Ran),
      F("elements", T("Справочник стихий"), T("кнопка вверху экрана"), Ran),
      F("town", T("Город"), T("ворота внизу лобби: склад, питомник, стилист"), (p) => true),   // ворота в город — с первого входа
      F("quests", T("Доска заданий"), T("задания хаба — в лобби"), (p) => Cl(p, 0)),
      F("coop", T("Кооператив"), T("кристалл → «Режимы»"), (p) => Cl(p, 0)),
      F("altar", T("Алтарь сундуков"), T("сундуки с наградами — у кристалла"), (p) => Cl(p, 1)),
      F("luck", T("Автомат удачи"), T("призы за монеты — в лобби"), (p) => Cl(p, 1)),
      F("garden", T("Сад"), T("оранжерея под кузницей"), (p) => true),   // сад и конюшня — с первого входа (комнаты в лобби есть всегда)
      F("stable", T("Конюшня"), T("маунты — под лавкой"), (p) => true),
      F("fest", T("Праздничная лавка"), T("жетоны праздника — в лобби"), (p) => Cl(p, 2)),
      F("rift", T("Случайный разлом"), T("кристалл → «Режимы»"), (p) => Cl(p, 4)),
      F("daily", T("Испытание дня"), T("кристалл → «Режимы»"), (p) => Cl(p, 4)),
      F("weekly", T("Испытание недели"), T("кристалл → «Режимы»"), (p) => Cl(p, 9)),
      F("rush", T("Только боссы"), T("кристалл → «Режимы»"), (p) => Cl(p, 9)),
      F("abyss", T("Бездна"), T("кристалл → «Режимы»"), (p) => Cl(p, 9)),
    };
  }

  public static GuideData State(ProfileData p) {
    if (p.Guide != null) return p.Guide;
    // старое сохранение, где обучение уже пройдено: шаги не повторяем
    bool old = p.TutorialDone && U.Or(p.Stats["runs"], 0) > 1;
    p.Guide = new GuideData { Seen = null, Steps = new OMap<double>() };
    if (old) foreach (var s in STEPS) p.Guide.Steps[s.Id] = 1;
    return p.Guide;
  }
  static bool Dev(ProfileData p) { return p.Settings != null && p.Settings.DevUnlock; }
  public static bool Open(ProfileData p, string id) { return id == "base" || Dev(p) || FEATURES.Exists((f) => f.Id == id && f.When(p)); }
  // Уровень, после которого открывается режим кристалла, — для подсказки на закрытой вкладке (те же условия, что в FEATURES).
  public static string ModeNeed(string id) {
    int i = id == "coop" ? 0 : id == "rift" || id == "daily" ? 4 : id == "weekly" || id == "rush" || id == "abyss" ? 9 : -1;
    var order = GameData.Current.LevelOrder;
    return i < 0 || i >= order.Count ? null : order[i];
  }
  public static List<GuideFeature> OpenList(ProfileData p) { return FEATURES.FindAll((f) => Open(p, f.Id)); }

  // Что открылось с прошлого раза. Первый вызов (и старое сохранение) только запоминает открытое — без объявлений.
  public static List<GuideFeature> Sync(ProfileData p) {
    var g = State(p); var now = OpenList(p).ConvertAll((f) => f.Id);
    if (g.Seen == null) { g.Seen = now; return new List<GuideFeature>(); }
    var fresh = now.FindAll((id) => !g.Seen.Contains(id));
    var seen = new List<string>(g.Seen); seen.AddRange(fresh);
    g.Seen = seen;
    return fresh.ConvertAll((id) => FEATURES.Find((f) => f.Id == id));
  }

  // К какой возможности относится объект хаба.
  static string NpcKey(string id) {
    switch (id) {
      case "grocer": return "grocer";
      case "board": return "quests";
      case "townDoor": return "town";
      case "altar": return "altar";
      case "luck": return "luck";
      case "fest": return "fest";
      case "stable": return "stable";
    }
    return null;
  }
  public static string NpcFeature(Npc n) {
    if (!string.IsNullOrEmpty(n.HeroId)) return "base";   // герои на постаментах — с первого входа
    if (n.Id == "quest") return "heroes";
    if (n.Plot >= 0) return "garden";
    return NpcKey(n.Id) ?? "base";
  }
  public static bool NpcOpen(ProfileData p, Npc n) { return Open(p, NpcFeature(n)); }

  // ---------- обучение по шагам ----------
  // Шаг показывается, когда выполнено when, и закрывается действием игрока (done). s — память шага (x0, y0, set0).
  // seq — основы по порядку в начале первого забега (следующий ждёт предыдущего); остальные — по событию
  // в любом забеге, по одному разу, и никого не задерживают (оружие на полу можно и не брать).
  // text — [для сенсорного экрана, для клавиатуры]; btn — какую кнопку подсветить.
  static double Potions(ProfileData p) { return ProfileService.Count(p, "potion_s") + ProfileService.Count(p, "potion_l"); }
  static bool HasWeapon(ProfileData p, int slot) { return !string.IsNullOrEmpty(p.Sets[slot].Weapon); }
  static List<GuideStep> BuildSteps() {
    return new List<GuideStep> {
      new GuideStep { Id = "potion", Btn = "pot", Text = new[] { T("Мало здоровья — выпейте зелье"), T("Мало здоровья — выпейте зелье: F") },
        When = (w, p, h) => h.Hp > 0 && h.Hp < h.MaxHp * 0.45 && Potions(p) > 0 && h.PotionCd <= 0, Done = (w, p, h, s) => h.PotionCd > 0 || h.Hp >= h.MaxHp * 0.7 },
      new GuideStep { Id = "ult", Btn = "ult", Text = new[] { T("Ульта готова — нажмите её кнопку"), T("Ульта готова — нажмите R") },
        When = (w, p, h) => w.Dungeon.Active != null && h.Ult >= World.ULT_MAX && h.UltCd <= 0, Done = (w, p, h, s) => h.Ult < World.ULT_MAX },
      new GuideStep { Id = "move", Seq = true, Btn = "joy", Text = new[] { T("Проведите пальцем по левой половине экрана — герой пойдёт"), T("Двигайтесь: WASD или стрелки") },
        When = (w, p, h) => true, Done = (w, p, h, s) => U.Dist(h.X, h.Y, s.X0, s.Y0) > 90 },
      new GuideStep { Id = "attack", Seq = true, Btn = "atk", Text = new[] { T("Большая кнопка — атака. Попробуйте ударить"), T("Атака — левая кнопка мыши или J") },
        When = (w, p, h) => true, Done = (w, p, h, s) => h.Swing > 0 || h.Shot > 0 || h.ChargeT > 0.05 },
      new GuideStep { Id = "dodge", Seq = true, Btn = "dodge", Text = new[] { T("Кнопка » — скачок по направлению джойстика: в этот миг вас не ранят"), T("Пробел — скачок по направлению движения: в этот миг вас не ранят") },
        When = (w, p, h) => true, Done = (w, p, h, s) => h.Dash != null && h.Dash.Roll },
      new GuideStep { Id = "skill", Seq = true, Btn = "skill", Text = new[] { T("Синяя кнопка — навык оружия"), T("Q — навык оружия") },
        When = (w, p, h) => true, Done = (w, p, h, s) => h.SkillCd > 0 },
      new GuideStep { Id = "pickup", Btn = "atk", Text = new[] { T("Оружие на полу: подойдите и нажмите кнопку атаки"), T("Оружие на полу: подойдите и нажмите J или E") },
        When = (w, p, h) => w.Dungeon.Active == null && w.LootList.Exists((l) => l.Weapon && !l.Taken && U.Dist(l.X, l.Y, h.X, h.Y) < 320), Done = (w, p, h, s) => HasWeapon(p, 0) && HasWeapon(p, 1) },
      new GuideStep { Id = "swap", Btn = "swap", Text = new[] { T("Кнопка с оружием — смена. У каждого оружия свой навык"), T("X — сменить оружие. У каждого оружия свой навык") },
        When = (w, p, h) => w.Dungeon.Active == null && HasWeapon(p, 0) && HasWeapon(p, 1), Done = (w, p, h, s) => p.ActiveSet != s.Set0 },
      new GuideStep { Id = "room", Seq = true, Text = new[] { T("Идите в комнату. Двери закроются — победите всех врагов"), T("Идите в комнату. Двери закроются — победите всех врагов") },
        When = (w, p, h) => w.Dungeon.Active == null, Done = (w, p, h, s) => w.Dungeon.Active != null },
    };
  }
  public static bool StepDone(ProfileData p, string id) { return U.Truthy(State(p).Steps[id]); }
  public static bool BasicsDone(ProfileData p) { return STEPS.TrueForAll((s) => !s.Seq || StepDone(p, s.Id)); }

  // Текущий шаг: срочные (зелье, ульта) важнее основ; основы идут по порядку — следующий ждёт предыдущего.
  public static GuideStep NextStep(World w, ProfileData p, Hero h) {
    if (w.Dungeon == null || h.Dead || h.Down) return null;
    var g = State(p);
    foreach (var s in STEPS) {
      if (U.Truthy(g.Steps[s.Id])) continue;
      if (s.When(w, p, h)) return s;
      if (s.Seq) return null;
    }
    return null;
  }
  public static void Finish(ProfileData p, string id) { State(p).Steps[id] = 1; }
  public static void Skip(ProfileData p) { var g = State(p); foreach (var s in STEPS) g.Steps[s.Id] = 1; p.TutorialDone = true; }
  public static bool Active(ProfileData p) { return !BasicsDone(p); }

  // Истинность значения JSON по правилам JS (настройки интерфейса лежат в Settings.Extra как есть).
  static bool JsTruthy(JToken t) {
    if (t == null) return false;
    switch (t.Type) {
      case JTokenType.Null: case JTokenType.Undefined: return false;
      case JTokenType.Boolean: return (bool)t;
      case JTokenType.Integer: case JTokenType.Float: return U.Truthy((double)t);
      case JTokenType.String: return ((string)t).Length > 0;
    }
    return true;
  }
  // Подписи под кнопками боя: первые три забега (или как выбрано в настройках).
  public static bool Caps(ProfileData p) {
    var prop = p.Settings.Extra != null ? p.Settings.Extra.Property("caps") : null;
    return prop == null ? U.Or(p.Stats["runs"], 0) <= 3 : JsTruthy(prop.Value);
  }
}

}
