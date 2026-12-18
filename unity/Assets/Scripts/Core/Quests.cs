// Побочные задания хаба (порт src/core/quests.js): ежедневные на 30–90 секунд и разовые, дающие питомцев.
// Объекты заданий стоят только на достижимых клетках и не мешают проходу.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class LessonQuestion { public string Target, Right; public List<string> Options; }

// Объект активного задания: где он лежит (сцена хаба, опорная точка и смещение) и каким будет (поля будущего Prop).
// Необязательные поля (в JS их у объекта нет): Hold, Auto — 0; Bed, N — −1; Wander — null.
public sealed partial class QuestTarget {
  public string Scene, Point, Type, Icon, Label;
  public double Dx, Dy, Hold, Auto;
  public int Bed = -1, N = -1;
  public double? Wander;
}
// Цели задания по сценам: здесь и в другой сцене хаба.
public sealed partial class QuestTargets { public List<QuestTarget> Here = new List<QuestTarget>(), Other = new List<QuestTarget>(); }

public static partial class Quests {
  static string Today() { return U.TodayUtc(); }
  static GameData Data { get { return GameData.Current; } }

  public static void Refresh(ProfileData pr) {
    var q = pr.Quests;
    if (q.Day != Today()) { q.Day = Today(); q.Done = new OMap<bool>(); if (q.Active != null && Data.Sys.Quests[q.Active.Id].Daily) q.Active = null; }
  }
  public static string State(ProfileData pr, string id) {
    var q = pr.Quests; var def = Data.Sys.Quests[id];
    if (q.Active != null && q.Active.Id == id) return "active";
    return (def.Daily ? q.Done[id] : q.Once[id]) ? "done" : "open";
  }
  // Очки активности (как в лобби MOBA; порт activity из quests.js): каждое ежедневное задание — +20 очков на день и на неделю.
  // За день — четыре сундука, за неделю — две большие награды. Сбрасывается вместе с заданиями (день — по UTC, неделя — с
  // понедельника). Состояние — profile.activity: { day, pts, got, week, wpts, wgot }; в C# — ProfileData.Extra["activity"].
  public sealed class ActMilestone { public double At; public QuestReward R; }
  public const double ACT_PER = 20;
  public static readonly List<ActMilestone> ACT_DAY = new List<ActMilestone> {
    new ActMilestone { At = 20, R = new QuestReward { Coins = 40 } }, new ActMilestone { At = 60, R = new QuestReward { Coins = 60, Feed = 1 } },
    new ActMilestone { At = 100, R = new QuestReward { Coins = 80, Potion = 1 } }, new ActMilestone { At = 140, R = new QuestReward { Coins = 120, Token = 1 } } };
  public static readonly List<ActMilestone> ACT_WEEK = new List<ActMilestone> {
    new ActMilestone { At = 300, R = new QuestReward { Coins = 300, Mat = 2 } }, new ActMilestone { At = 600, R = new QuestReward { Coins = 600, Token = 2 } } };
  static double WeekOf(string day) {
    var d = DateTime.ParseExact(day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal);
    double days = (d - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds / 86400000;
    return Math.Floor((days + 3) / 7);
  }
  public static Newtonsoft.Json.Linq.JObject Activity(ProfileData pr) {
    if (pr.Extra == null) pr.Extra = new Newtonsoft.Json.Linq.JObject();
    var a = pr.Extra["activity"] as Newtonsoft.Json.Linq.JObject;
    if (a == null) { a = new Newtonsoft.Json.Linq.JObject { ["day"] = "", ["pts"] = 0, ["got"] = new Newtonsoft.Json.Linq.JArray(), ["week"] = 0, ["wpts"] = 0, ["wgot"] = new Newtonsoft.Json.Linq.JArray() }; pr.Extra["activity"] = a; }
    string day = Today(); double wk = WeekOf(day);
    if ((string)a["day"] != day) { a["day"] = day; a["pts"] = 0; a["got"] = new Newtonsoft.Json.Linq.JArray(); }
    if ((double)a["week"] != wk) { a["week"] = J.Val(wk); a["wpts"] = 0; a["wgot"] = new Newtonsoft.Json.Linq.JArray(); }
    return a;
  }
  // Очки для показа (окно заданий): то же, что Activity, но профиль не меняется — запись появляется при первом начислении.
  public static Newtonsoft.Json.Linq.JObject ActivityView(ProfileData pr) {
    var a = pr.Extra != null ? pr.Extra["activity"] as Newtonsoft.Json.Linq.JObject : null;
    string day = Today(); double wk = WeekOf(day);
    bool sameDay = a != null && (string)a["day"] == day, sameWeek = a != null && (double)a["week"] == wk;
    return new Newtonsoft.Json.Linq.JObject { ["day"] = day, ["pts"] = sameDay ? a["pts"].DeepClone() : 0, ["got"] = sameDay ? a["got"].DeepClone() : new Newtonsoft.Json.Linq.JArray(),
      ["week"] = J.Val(wk), ["wpts"] = sameWeek ? a["wpts"].DeepClone() : 0, ["wgot"] = sameWeek ? a["wgot"].DeepClone() : new Newtonsoft.Json.Linq.JArray() };
  }
  public static bool ActGot(Newtonsoft.Json.Linq.JObject a, bool week, int i) { foreach (var t in (Newtonsoft.Json.Linq.JArray)a[week ? "wgot" : "got"]) if ((int)(double)t == i) return true; return false; }
  // Открыть сундук активности: kind — "day" | "week", i — номер. Ошибка — Err, иначе Text — что выдано.
  public static string ClaimActivity(ProfileData pr, string kind, int i, out string err) {
    var a = Activity(pr); bool week = kind == "week"; var list = week ? ACT_WEEK : kind == "day" ? ACT_DAY : null;
    err = null;
    if (list == null || i < 0 || i >= list.Count) { err = T("Награда не найдена"); return null; }
    if (ActGot(a, week, i)) { err = T("Уже получено"); return null; }
    if ((double)a[week ? "wpts" : "pts"] < list[i].At) { err = T("Нужно очков активности: ") + U.Str(list[i].At); return null; }
    ((Newtonsoft.Json.Linq.JArray)a[week ? "wgot" : "got"]).Add(i);
    return ProfileService.GrantReward(pr, list[i].R);
  }
  // Точка на проходимой клетке рядом с опорной (dx, dy — смещение в пикселях карты).
  static double[] Near(NavGrid nav, string bas, double dx, double dy) {
    double s = nav.Scale; var p = nav.Points[bas];
    double x = p[0] + dx * s, y = p[1] + dy * s;
    return nav.NearestFree(x, y, 14, 60, (px, py) => nav.IsReach(px, py)) ?? nav.NearestFree(p[0], p[1], 14, 80) ?? new[] { p[0], p[1] };
  }
  // prop(pt, type, icon, label, extra): объект задания с полями цели (hold, bed, n, auto, wander).
  static Prop MakeProp(double[] pt, QuestTarget t) {
    var o = new Prop { Type = t.Type, Icon = t.Icon, Label = t.Label, X = pt[0], Y = pt[1], HoldT = 0 };
    if (U.Truthy(t.Hold)) o.Hold = t.Hold;
    if (t.Bed >= 0) o.Bed = t.Bed;
    if (t.N >= 0) o.N = t.N;
    if (U.Truthy(t.Auto)) o.Auto = t.Auto;
    if (t.Wander.HasValue) o.Wander = t.Wander;
    return o;
  }
  static bool Flag(List<bool> l, int i) { return l != null && i < l.Count && l[i]; }
  static List<bool> SetFlag(List<bool> l, int i) {
    l = l ?? new List<bool>();
    while (l.Count <= i) l.Add(false);
    l[i] = true;
    return l;
  }
  static int FlagCount(List<bool> l) { if (l == null) return 0; int n = 0; foreach (var b in l) if (b) n++; return n; }

  public static string Start(Game game, string id) {
    var pr = game.Profile; var world = game.World;
    Refresh(pr);
    if (pr.Quests.Active != null) return T("Сначала закончите текущее задание");
    if (State(pr, id) == "done") return T("Уже выполнено");
    pr.Quests.Active = new QuestActive { Id = id, Step = 0 };
    Build(world, pr);
    game.Save();
    return null;
  }
  public static void Abandon(Game game) {
    var pr = game.Profile; var w = game.World;
    pr.Quests.Active = null;
    if (w != null) { w.Props = w.Props.FindAll((o) => string.IsNullOrEmpty(o.Quest)); w.Player.Carry = false; w.LampT = 0; }
    game.Save();
  }
  public static void Complete(Game game, string id) {
    var pr = game.Profile; var def = game.D.Sys.Quests[id]; var w = game.World;
    if (def.Daily) { pr.Quests.Done[id] = true; var a = Activity(pr); a["pts"] = J.Val((double)a["pts"] + ACT_PER); a["wpts"] = J.Val((double)a["wpts"] + ACT_PER); } else pr.Quests.Once[id] = true;
    pr.Quests.Active = null;
    string txt = ProfileService.GrantReward(pr, def.Reward);
    if (w != null) { w.Props = w.Props.FindAll((o) => string.IsNullOrEmpty(o.Quest)); w.Player.Carry = false; w.LampT = 0; }
    game.Save();
    if (w != null) { w.Emit("banner", new GameEvent { Text = T("Задание выполнено"), Sub = def.Name + ": " + txt }); w.Emit("sfx", new GameEvent { Name = "rare" }); }
    if (!string.IsNullOrEmpty(def.Reward.Pet) && w != null && w.Kind == "hub" && pr.ActivePet == def.Reward.Pet) w.Pet = Pets.Make(w, def.Reward.Pet);
  }

  // Где лежат объекты активного задания: список {scene, point, dx, dy, ...} для обеих сцен хаба.
  // scene: "lobby" — здание (зал, кузница, лавка), "town" — город. Смещения: в городе — пиксели карты, в лобби — мировые px.
  // На старой карте (одна сцена) всё в "town". Задания нарочно водят «туда-сюда» между городом и лобби.
  static QuestTarget S(string scene, string point, double dx, double dy, string type, string icon, string label) {
    return new QuestTarget { Scene = scene, Point = point, Dx = dx, Dy = dy, Type = type, Icon = icon, Label = label };
  }
  public static List<QuestTarget> Spec(QuestActive a, bool twoScenes) {
    string L = twoScenes ? "lobby" : "town";
    var o = new List<QuestTarget>();
    switch (a.Id) {
      case "crates":
        if (a.Carry == true) o.Add(twoScenes ? S(L, "merchant", 0, 92, "dropoff", "🏷", T("Поставить ящик у торговца")) : S(L, "merchant", 34, 30, "dropoff", "🏷", T("Поставить ящик у торговца")));
        else o.Add(S("town", "storage", -34, 34, "crate", "📦", T("Взять ящик (") + U.Str(a.Step + 1) + "/3)"));
        break;
      case "garden":
        if (!a.Can) { var t = S("town", "quest", 40, 40, "well", "💧", T("Набрать воды")); t.Hold = 1; o.Add(t); }
        else {
          double[,] beds = { { -46, 58 }, { 0, 70 }, { 46, 58 } };
          for (int i = 0; i < 3; i++) if (!Flag(a.Beds, i)) { var t = S("town", "crystal", beds[i, 0], beds[i, 1] + 30, "bed", "🌱", T("Полить грядку")); t.Hold = 1.5; t.Bed = i; o.Add(t); }
        }
        break;
      case "letters": {
        string[] scene = { L, "town", L }; string[] who = { "smith", "storage", "merchant" };
        double[] dy = { twoScenes ? 92 : 36, 36, twoScenes ? 92 : 36 };
        for (int i = 0; i < 3; i++) if (!Flag(a.Sent, i)) { var t = S(scene[i], who[i], 0, dy[i], "letter", "✉", T("Отдать письмо")); t.N = i; o.Add(t); }
        break;
      }
      case "catch":
        for (int i = (int)U.Or(a.Step, 0); i < 4; i++) { var t = S("town", "crystal", -90 + 60 * i, 90, "critter", "🐇", T("Зверёк")); t.Auto = 34; t.Wander = 0; o.Add(t); }
        break;
      case "lamps": {
        double[,] lamps = { { -80, 40 }, { 80, 40 }, { -110, 110 }, { 110, 110 } };
        for (int i = 0; i < 4; i++) if (!Flag(a.Lit, i)) { var t = S("town", "crystal", lamps[i, 0], lamps[i, 1], "lamp", "🏮", T("Зажечь фонарь")); t.N = i; o.Add(t); }
        break;
      }
    }
    return o;
  }
  // Цели задания по сценам (для стрелки-подсказки и мини-карты): {here: [...], other: [...]}
  public static QuestTargets Targets(World world, ProfileData pr) {
    var a = pr.Quests.Active;
    if (a == null || world.Kind != "hub") return new QuestTargets();
    bool two = !string.IsNullOrEmpty(world.HubScene) && world.Npcs.Exists((n) => n.Door);
    var list = Spec(a, two);
    return new QuestTargets { Here = list.FindAll((t) => t.Scene == (two ? world.HubScene : "town")), Other = two ? list.FindAll((t) => t.Scene != world.HubScene) : new List<QuestTarget>() };
  }

  // Расставить объекты активного задания в текущей сцене хаба (при входе и при каждом шаге задания).
  public static void Build(World world, ProfileData pr) {
    if (world.Kind != "hub") return;
    world.Props = world.Props.FindAll((o) => string.IsNullOrEmpty(o.Quest));
    var a = pr.Quests.Active; if (a == null) return;
    world.Player.Carry = a.Id == "crates" && a.Carry == true;
    var nav = world.Nav;
    Action<Prop> add = (o) => { o.Quest = a.Id; world.Props.Add(o); };
    foreach (var t in Targets(world, pr).Here) {
      var pt = nav.Scale == 1 && nav.Proc != null ? NearPx(nav, t.Point, t.Dx, t.Dy) : Near(nav, t.Point, t.Dx, t.Dy);
      add(MakeProp(pt, t));
    }
  }
  // То же для процедурного лобби: смещение в мировых px.
  static double[] NearPx(NavGrid nav, string bas, double dx, double dy) {
    var p = nav.Points[bas];
    double x = p[0] + dx, y = p[1] + dy;
    return nav.NearestFree(x, y, 14, 60, (px, py) => nav.IsReach(px, py)) ?? nav.NearestFree(p[0], p[1], 14, 80) ?? new[] { p[0], p[1] };
  }

  public static void OnProp(Game game, World world, Prop o) {
    var pr = game.Profile; var a = pr.Quests.Active;
    if (o.Type == "wounded") {
      if (a != null && a.Id == "q_moon") { a.Step = 1; world.Props = world.Props.FindAll((x) => x != o); world.Emit("msg", new GameEvent { Text = T("Зверёк спасён! Вернитесь к доске заданий.") }); world.Emit("sfx", new GameEvent { Name = "potion" }); game.Save(); }
      return;
    }
    if (a == null || o.Quest != a.Id) return;
    world.Emit("sfx", new GameEvent { Name = "pick" });
    switch (o.Type) {
      case "crate": a.Carry = true; world.Player.Carry = true; break;
      case "dropoff":
        a.Carry = false; world.Player.Carry = false; a.Step++;
        if (a.Step >= 3) { Complete(game, a.Id); return; }
        break;
      case "well": a.Can = true; break;
      case "bed":
        a.Beds = SetFlag(a.Beds, o.Bed);
        if (FlagCount(a.Beds) >= 3) { Complete(game, a.Id); return; }
        break;
      case "letter":
        a.Sent = SetFlag(a.Sent, o.N);
        if (FlagCount(a.Sent) >= 3) { Complete(game, a.Id); return; }
        break;
      case "critter":
        a.Step = U.Or(a.Step, 0) + 1;
        world.Emit("fx", new GameEvent { Kind = "poof", X = o.X, Y = o.Y - 10, Color = "#fff" });
        if (a.Step >= 4) { Complete(game, a.Id); return; }
        break;
      case "lamp":
        a.Lit = SetFlag(a.Lit, o.N);
        if (!U.Truthy(world.LampT)) world.LampT = 40;
        world.Emit("fx", new GameEvent { Kind = "sparkle", X = o.X, Y = o.Y - 12, Color = "#ffd76a" });
        if (FlagCount(a.Lit) >= 4) { Complete(game, a.Id); return; }
        break;
    }
    game.Save();
    Build(world, pr);
  }

  // Движение зверьков и таймер фонарей.
  public static void Update(Game game, World world, double dt) {
    var pr = game.Profile; var a = pr.Quests.Active;
    if (world.Kind != "hub" || a == null) return;
    if (a.Id == "catch") {
      foreach (var o in world.Props) {
        if (o.Type != "critter") continue;
        o.Wander -= dt;
        if (o.Wander <= 0) { o.Wander = 0.8 + U.Random() * 1.4; o.DirAngle = U.Random() * U.TAU; }
        double d = U.Dist(o.X, o.Y, world.Player.X, world.Player.Y), sp = d < 120 ? 62 : 34;
        double a2 = d < 120 ? U.AngTo(world.Player.X, world.Player.Y, o.X, o.Y) : o.DirAngle;
        if (!U.Truthy(o.R)) { o.R = 6; o.ReachOnly = true; }
        world.Nav.Move(o, U.Cos(a2) * sp * dt, U.Sin(a2) * sp * dt);
      }
    }
    if (a.Id == "lamps" && world.LampT > 0) {
      world.LampT -= dt;
      if (world.LampT <= 0) { a.Lit = new List<bool>(); world.LampT = 0; world.Emit("msg", new GameEvent { Text = T("Время вышло — фонари погасли. Попробуйте ещё раз!") }); Build(world, pr); }
    }
  }

  // Прогресс для журнала и подсказки на экране.
  public static string ProgressText(ProfileData pr) {
    var a = pr.Quests.Active; if (a == null) return "";
    switch (a.Id) {
      case "crates": return T("Ящики: ") + U.Str(a.Step) + "/3";
      case "garden": return a.Can ? T("Грядки: ") + FlagCount(a.Beds) + "/3" : T("Наберите воды у колодца");
      case "letters": return T("Письма: ") + FlagCount(a.Sent) + "/3";
      case "catch": return T("Зверьки: ") + U.Str(U.Or(a.Step, 0)) + "/4";
      case "lamps": return T("Фонари: ") + FlagCount(a.Lit) + "/4";
      case "cook": return T("Откройте журнал, чтобы готовить");
      case "lesson": return T("Откройте журнал, чтобы ответить");
      case "q_grove": return T("Корм: ") + U.Str(ProfileService.Count(pr, "pet_food")) + "/3";
      case "q_moon": return U.Truthy(a.Step) ? T("Вернитесь к доске заданий") : T("Найдите зверька на этаже 2");
    }
    return "";
  }
  public static bool CanTurnIn(ProfileData pr) {
    var a = pr.Quests.Active; if (a == null) return false;
    if (a.Id == "q_grove") return ProfileService.Count(pr, "pet_food") >= 3;
    if (a.Id == "q_moon") return a.Step >= 1;
    return false;
  }
  public static string TurnIn(Game game) {
    var pr = game.Profile; var a = pr.Quests.Active;
    if (!CanTurnIn(pr)) return T("Задание ещё не выполнено");
    if (a.Id == "q_grove") ProfileService.Take(pr, "pet_food", 3);
    Complete(game, a.Id);
    return null;
  }

  // Array.prototype.sort движка V8 (node 26) для коротких массивов: до 7 элементов — двоичные вставки с первого элемента,
  // от 8 до 63 — начальная серия (убывающая разворачивается) и двоичные вставки остальных (TimSort при minrun = n).
  // Нужен там, где JS сортирует со случайным сравнением (sort(() => Math.random() - 0.5)): число и порядок вызовов
  // сравнения — те же, что в node, поэтому при одинаковом Math.random результат совпадает (проверено эталоном flow).
  static List<string> V8Sort(List<string> a, Func<string, string, double> cmp) {
    int n = a.Count;
    if (n < 2) return a;
    if (n >= 64) throw new InvalidOperationException("V8Sort: только для коротких списков");
    int run = 1;
    if (n > 7) {
      run = 2;
      bool desc = cmp(a[1], a[0]) < 0;
      string prev = a[1];
      for (int idx = 2; idx < n; idx++) {
        double order = cmp(a[idx], prev);
        if (desc) { if (order >= 0) break; } else { if (order < 0) break; }
        prev = a[idx];
        run++;
      }
      if (desc) a.Reverse(0, run);
    }
    // двоичные вставки остальных элементов
    for (int start = run; start < n; start++) {
      int left = 0, right = start;
      string pivot = a[right];
      while (left < right) {
        int mid = left + ((right - left) >> 1);
        if (cmp(pivot, a[mid]) < 0) right = mid; else left = mid + 1;
      }
      for (int p = start; p > left; p--) a[p] = a[p - 1];
      a[left] = pivot;
    }
    return a;
  }

  // Вопросы «Урока стихий»: какая стихия сильнее против этой.
  public static List<LessonQuestion> LessonQuestions(GameData D, int n) {
    var keys = D.Elements.Keys.FindAll((k) => D.ElementWeakTo[k].Count > 0);
    var o = new List<LessonQuestion>();
    Func<string, string, double> shuffle = (x, y) => U.Random() - 0.5;
    while (o.Count < n && keys.Count > 0) {
      int at = (int)Math.Floor(U.Random() * keys.Count);
      string k = keys[at]; keys.RemoveAt(at);
      string right = D.ElementWeakTo[k][0];
      var wrong = V8Sort(D.Elements.Keys.FindAll((x) => !D.ElementWeakTo[k].Contains(x) && x != k), shuffle);
      if (wrong.Count > 2) wrong.RemoveRange(2, wrong.Count - 2);
      var opts = new List<string> { right };
      opts.AddRange(wrong);
      o.Add(new LessonQuestion { Target = k, Right = right, Options = V8Sort(opts, shuffle) });
    }
    return o;
  }
}

}
