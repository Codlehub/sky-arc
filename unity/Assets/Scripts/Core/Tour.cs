// Обучение-демо при первом входе (порт src/core/tour.js): бот сам обходит лобби (у каждого места — подпись, что там
// делают), подходит к кристаллу, начинает первый забег, проводит первый бой — и отдаёт управление игроку.
// Пропустить можно в любой момент. Логика без интерфейса: Tour.Input подменяет ввод героя ботом; показ — SkyArcGame.
// Состояние — Game.Tour (на время показа), «уже показано» — profile.guide.tour (GuideData.Tour).
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed class TourStop { public string Key, Title, Text; public double X, Y, Ax, Ay, Reach; }
public sealed class TourCaption { public string Title, Text, Btn; public int N, Of; }
public sealed class TourState {
  public string Phase = "walk";
  public int I;
  public double T, ActT;
  public List<TourStop> Stops = new List<TourStop>();
  public TourCaption Cap;
  public string Act;
  public FlowField Flow;
  public double[] Goal;
}

public static class Tour {
  const double WALK_MAX = 12, SHOW_T = 2.3, FIGHT_MAX = 50, END_T = 3.2, FAST = 1.6;   // FAST — бот идёт между местами быстрее
  // Места лобби по порядку: [что ищем, название, подпись]. Кристалл — последним: из него бот идёт в забег.
  static string[][] stops;
  static string[][] STOPS {
    get {
      return stops ?? (stops = new[] {
        new[] { "merchant", T("Торговец"), T("Оружие и броня за монеты из забегов") },
        new[] { "smith", T("Кузнец"), T("Улучшает оружие и собирает новое из материалов") },
        new[] { "hero", T("Зал героев"), T("Герои на постаментах: подойдите, чтобы выбрать, кем играть") },
        new[] { "quest", T("Наставник"), T("Новые герои и навыки") },
        new[] { "grocer", T("Лавочница"), T("Зелья лечения и корм для питомцев") },
        new[] { "board", T("Доска заданий"), T("Задания на день и неделю — за них сундуки активности") },
        new[] { "altar", T("Алтарь сундуков"), T("Сундуки с наградами") },
        new[] { "luck", T("Автомат удачи"), T("Призы за монеты") },
        new[] { "stable", T("Конюшня"), T("Маунты: купить, выбрать и прокатиться") },
        new[] { "plot", T("Сад"), T("Грядки: посадите семена, поливайте и собирайте урожай") },
        new[] { "townDoor", T("Ворота в город"), T("Склад, питомник и стилист — в городе") },
        new[] { "crystal", T("Кристалл перемещения"), T("Здесь выбирают режим и начинают забег. Сейчас бот покажет первый бой") },
      });
    }
  }
  static bool Match(string key, Npc n) {
    if (key == "hero") return n.HeroId != null;
    if (key == "plot") return n.Plot == 0;
    return n.Id == key && n.HeroId == null && n.Plot < 0;
  }

  // Показывать ли: новый игрок, ни одного забега, обучение не пройдено и не пропущено.
  public static bool Want(ProfileData p) {
    return Guide.State(p).Tour.GetValueOrDefault() == 0 && !p.TutorialDone && p.Stats["runs"] == 0 && !(p.Settings != null && p.Settings.DevUnlock);
  }

  // Начать обход лобби: места, которые есть в этом лобби и уже открыты.
  public static TourState Start(Game game, World w) {
    var p = game.Profile;
    var all = new List<TourStop>();
    foreach (var st in STOPS) {
      Npc best = null; double bd = double.PositiveInfinity;
      foreach (var n in w.Npcs) {
        if (!Match(st[0], n) || !Guide.NpcOpen(p, n)) continue;
        double d = U.Dist(n.X, n.Y, w.Player.X, w.Player.Y);
        if (d < bd) { bd = d; best = n; }
      }
      if (best == null) continue;
      // NPC часто стоит за прилавком или на клумбе — идём к ближайшей проходимой точке перед ним
      var ap = w.Nav.NearestFree(best.X, best.Y + 30, World.PLAYER_R, 140, (x, y) => w.Nav.IsReach(x, y)) ?? new[] { best.X, best.Y };
      all.Add(new TourStop { Key = st[0], Title = st[1], Text = st[2], X = best.X, Y = best.Y, Ax = ap[0], Ay = ap[1], Reach = (best.Reach != 0 ? best.Reach : 50) + 14 });
    }
    // порядок — от ближайшего места к ближайшему (меньше ходьбы), кристалл — последним
    var tr = new TourState();
    var last = all.FindAll((s) => s.Key == "crystal");
    var rest = all.FindAll((s) => s.Key != "crystal");
    double cx = w.Player.X, cy = w.Player.Y;
    while (rest.Count > 0) {
      int bi = 0;
      for (int i = 1; i < rest.Count; i++) if (U.Dist(rest[i].X, rest[i].Y, cx, cy) < U.Dist(rest[bi].X, rest[bi].Y, cx, cy)) bi = i;
      var s = rest[bi]; rest.RemoveAt(bi); tr.Stops.Add(s); cx = s.X; cy = s.Y;
    }
    tr.Stops.AddRange(last);
    game.Tour = tr;
    return tr;
  }

  // Закончить: показано (или пропущено) — больше не начинается. Управление сразу у игрока.
  public static void Finish(Game game, bool skipped) {
    if (game.Tour == null) return;
    Guide.State(game.Profile).Tour = 1;
    game.Tour = null;
    game.Save();
  }

  // Путь к точке по полю потока (обходит стены); true — дошли.
  static bool WalkTo(TourState T, World w, double x, double y, double stop, GameInput inp) {
    var h = w.Player; double d = U.Dist(h.X, h.Y, x, y);
    if (d <= stop) return true;
    if (T.Flow == null) T.Flow = new FlowField(w.Nav, World.PLAYER_R);
    if (T.Goal == null || T.Goal[0] != x || T.Goal[1] != y) { T.Flow.Build(x, y); T.Goal = new[] { x, y }; }
    double dx, dy;
    if (d < 90 && w.Nav.Los(h.X, h.Y, x, y)) { dx = (x - h.X) / d; dy = (y - h.Y) / d; }
    else if (!T.Flow.Dir(h.X, h.Y, out dx, out dy)) { dx = (x - h.X) / d; dy = (y - h.Y) / d; }
    inp.MoveX = dx; inp.MoveY = dy;
    return false;
  }
  // Не дошёл за WALK_MAX секунд (застрял у мебели) — переносится к месту.
  static void Hop(World w, double x, double y) {
    var h = w.Player;
    var pt = w.Nav.NearestFree(x, y, h.R, 80, (a, b) => w.Nav.IsReach(a, b)) ?? w.Nav.NearestFree(x, y, h.R, 120);
    if (pt == null) return;
    h.X = pt[0]; h.Y = pt[1];
    w.Emit("fx", new GameEvent { Kind = "poof", X = h.X, Y = h.Y - 20, Color = "#9fe3ff" });
  }

  // Ввод героя на этот кадр (вместо игрока). null — бот не ведёт.
  public static GameInput Input(Game game, double dt) {
    var T = game.Tour; var w = game.World;
    if (T == null || w == null) return null;
    var inp = new GameInput();
    if (w.Paused) return inp;
    T.T += dt; if (T.ActT > 0) T.ActT -= dt;
    if (w.Kind == "hub" && (T.Phase == "walk" || T.Phase == "show")) {
      var s = T.I < T.Stops.Count ? T.Stops[T.I] : null;
      if (s == null) { T.Phase = "enter"; T.T = 0; return inp; }
      T.Cap = new TourCaption { Title = s.Title, Text = s.Text, N = T.I + 1, Of = T.Stops.Count };
      if (T.Phase == "walk") {
        bool near = U.Dist(w.Player.X, w.Player.Y, s.X, s.Y) <= s.Reach;
        if (near || WalkTo(T, w, s.Ax, s.Ay, 18, inp) || T.T > WALK_MAX) {
          if (!near && T.T > WALK_MAX) Hop(w, s.Ax, s.Ay);
          T.Phase = "show"; T.T = 0;
        }
      } else {
        var h = w.Player;
        h.Face = Math.Atan2(s.Y - h.Y, s.X - h.X);
        if (T.T >= SHOW_T) {
          if (s.Key == "crystal") { T.Phase = "enter"; T.T = 0; }
          else { T.I++; T.Phase = "walk"; T.T = 0; T.Goal = null; }
        }
      }
      return inp;
    }
    if (T.Phase == "enter") {
      // бот «выбирает» сюжет в кристалле — первый уровень
      if (w.Kind == "hub") {
        T.Cap = new TourCaption { Title = T_("Первый забег"), Text = T_("Кристалл → «Сюжет» → уровень 1.1") };
        if (T.T < 1.2) return inp;
        T.Phase = "fight"; T.T = 0; T.Flow = null; T.Goal = null;
        var err = game.StartLevel(GameData.Current.LevelOrder[0], new LevelStartOpts { Tier = 1 });
        if (err != null) Finish(game, false);
        return new GameInput();
      }
      T.Phase = "fight"; T.T = 0;
    }
    if (T.Phase == "fight") {
      if (w.Kind != "dungeon" || w.Dungeon == null) { Finish(game, false); return null; }
      var h = w.Player; var dg = w.Dungeon;
      bool cleared = dg.Rooms.Exists((r) => r.Cleared && !r.Free);
      // первая комната зачищена, мало здоровья или бой затянулся — дальше сам игрок
      if ((cleared && dg.Active == null) || h.Hp < h.MaxHp * 0.4 || h.Dead || h.Down || T.T > FIGHT_MAX) { T.Phase = "end"; T.T = 0; return inp; }
      bool foe = w.Enemies.Exists((e) => !e.Dead && e.SpawnT == 0 && !e.Hidden);
      if (foe) {
        inp = Companion.Think(w, h, dt);
        inp.Potion = false;
        // подпись — по тому, что бот сейчас делает
        if (inp.Dodge) { T.Act = "dodge"; T.ActT = 1.6; }
        else if (inp.Skill) { T.Act = "skill"; T.ActT = 1.6; }
        else if (inp.Ult) { T.Act = "ult"; T.ActT = 1.6; }
        else if (inp.Attack && T.ActT <= 0) { T.Act = "atk"; T.ActT = 0.6; }
      } else {
        // к ближайшей незачищенной комнате — там закроются двери и начнётся бой
        Room best = null; double bd = double.PositiveInfinity;
        foreach (var r in dg.Rooms) if (!r.Cleared) { double d = U.Dist(r.X, r.Y, h.X, h.Y); if (d < bd) { bd = d; best = r; } }
        if (best != null) WalkTo(T, w, best.X, best.Y, 30, inp);
        if (T.ActT <= 0) T.Act = null;
      }
      bool act = T.Act != null && T.ActT > 0;
      T.Cap = new TourCaption {
        Title = T_("Бот показывает бой"),
        Text = act ? ActText(T.Act) : foe ? T_("Двери закрылись: победите всех врагов в комнате") : T_("Идём в комнату — там враги"),
        Btn = act ? T.Act : null,
      };
      return inp;
    }
    if (T.Phase == "end") {
      T.Cap = new TourCaption { Title = T_("Ваша очередь!"), Text = T_("Дальше играете вы. Подсказки будут вверху экрана") };
      if (T.T >= END_T) Finish(game, false);
      return null;   // управление уже у игрока
    }
    return inp;
  }
  static string T_(string s) { return T(s); }
  static string ActText(string a) {
    switch (a) {
      case "atk": return T("Атака: бот бьёт ближайшего врага");
      case "dodge": return T("Скачок: в этот миг удары не ранят — так уходят от замаха");
      case "skill": return T("Навык оружия: сильный приём, потом перезарядка");
      default: return T("Ульта: копится в бою, бьёт по всем вокруг");
    }
  }

  // Подпись для экрана или null.
  public static TourCaption Caption(Game game) { return game.Tour != null ? game.Tour.Cap : null; }
  // Идёт ли показ, где ведёт бот (на последней подписи «Ваша очередь» управление уже у игрока).
  public static bool Driving(Game game) { return game.Tour != null && game.Tour.Phase != "end"; }
  // Множитель времени кадра: бот идёт по лобби между местами быстрее (у мест и в бою — обычная скорость).
  public static double Speed(Game game) {
    var w = game.World;
    return game.Tour != null && game.Tour.Phase == "walk" && w != null && w.Kind == "hub" && !w.Paused ? FAST : 1;
  }
}

}
