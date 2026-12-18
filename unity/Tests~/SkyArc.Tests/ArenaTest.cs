// Порт tools/arena_test.js. Проверка механизмов боссовых арен: расстановка на любой карте, поломка объектов, кнопка E,
// укрытия, вода/лава, щиты по таймеру и 25 боссов «без механизмов» — бой не должен зависать.
using System;
using System.Collections.Generic;
using System.Linq;
using SkyArc.Core;

namespace SkyArc.Tests {

public static class ArenaTest {
  static GameData D;
  static Game game;
  static StubUi ui;
  static Checker c;
  static GameInput None() { return new GameInput(); }

  static ProfileData FreshProfile() {
    var p = ProfileService.Fresh();
    foreach (var l in D.LevelOrder) p.Cleared[l] = new ClearedData { Count = 1, Best = 1 };
    p.HeroProg["hunter"] = new HeroProgress { Level = 30, Xp = 0 };
    return p;
  }
  static void Step(World w, double sec, GameInput inp = null) { int n = (int)Math.Ceiling(sec * 60); for (int i = 0; i < n; i++) game.Update(1.0 / 60, inp ?? None()); }

  sealed class Arn { public World W; public Dungeon Dg; public Enemy B; public ArenaState A; public Room RoomR; public Hero P; }

  static NavRoomDef Biggest(NavJson nav0) { return U.StableSort(new List<NavRoomDef>(nav0.Rooms), (x, y) => U.Cmp(y.R, x.R))[0]; }

  // Бой один на один на арене карты map (по умолчанию уровень 1.1): герой уже внутри, босс появился, атаки по вызову теста.
  static Arn Arena_(string bossId, string map = null) {
    game.Profile = FreshProfile();
    var bas = D.Levels["1.1"]; var nav0 = D.Nav[map ?? bas.Map]; var big = Biggest(nav0);
    var L = bas.Clone();
    L.Id = "T:" + bossId; L.Map = map ?? bas.Map; L.Rooms = nav0.Rooms.Where((r) => r.Id != big.Id).Take(1).Select((r) => r.Id).ToList();
    L.Boss = bas.Boss.Clone(); L.Boss.Id = bossId; L.Boss.Room = big.Id; L.Lvl = 5;
    if (nav0.Rooms.Count > 0) { L.StartId = nav0.Rooms[0].Id; L.StartXY = null; }
    var w = game.EnterDungeon(L, new EnterOpts { Mode = "story", Seed = 4242 });
    var dg = w.Dungeon; var room = dg.BossRoom;
    foreach (var r in dg.Rooms) r.Cleared = true;
    dg.Need = 0;
    var at = dg.RoomAnchor(room);
    w.Player.X = at[0]; w.Player.Y = at[1];
    for (int i = 0; i < 300 && !(dg.Boss != null && dg.Boss.SpawnT <= 0 && dg.Boss.Mech != null); i++) game.Update(1.0 / 60, None());
    var b = dg.Boss;
    if (b == null) throw new Exception("босс не появился: " + bossId + " на " + (map ?? bas.Map));
    b.Speed = 0; b.IdleT = 1e9; b.Busy = 0;   // в тестах босс атакует только по вызову
    b.Mech.World.Player.Hp = b.Mech.World.Player.MaxHp = 1e6;
    b.Mech.World.Player.Armor = b.Mech.World.Player.MaxArmor = 0;   // броня поглощала бы удар — тест меряет потерю HP (как tools/arena_test.js)
    ui.Events.Clear();
    return new Arn { W = w, Dg = dg, B = b, A = b.Mech, RoomR = room, P = w.Player };
  }
  static void Hit(World w, ArenaObj o, int n = 1) { for (int i = 0; i < n; i++) { if (o.Proxy != null) w.HitEnemy(o.Proxy, 1, null, w.Player); Step(w, 1.0 / 60); } }
  static void Press(World w, ArenaObj o, double sec) { w.Player.X = o.X; w.Player.Y = o.Y + 8; Step(w, sec, new GameInput { InteractHeld = true, Interact = true }); }
  static List<ArenaObj> Objs(ArenaState a, string type) { return a.Objects.FindAll((o) => o.Type == type && !o.Gone); }
  static double Pat(World w, Enemy b, string name, PatternParams prm) { return Arena.Pattern(w, b, name, prm) ?? double.NaN; }

  public static int Run() {
    D = TestUtil.LoadData();
    var storage = new MemoryStorage();
    ui = new StubUi();
    game = new Game(D, storage, ui);
    c = new Checker();

    // 1. Расстановка: все карты, все комнаты-арены, все боссы — только проходимые клетки своей комнаты, не вплотную друг к другу.
    {
      var STAND = new HashSet<string> { "lantern", "mirror", "obelisk", "valve", "engine", "pylon", "cover", "anvil", "rune", "vent", "column" };
      int bad = 0, count = 0, maps = 0, tooClose = 0; string sample = "";
      foreach (var map in D.Nav.Keys) {
        var nav0 = D.Nav[map]; if (nav0.Rooms.Count == 0) continue;
        maps++;
        game.Profile = FreshProfile();
        var big = Biggest(nav0); var rest = nav0.Rooms.Where((r) => r.Id != big.Id).Select((r) => r.Id).ToList();
        var L = D.Levels["1.1"].Clone();
        L.Id = "P:" + map; L.Map = map; L.Rooms = rest.Take(1).ToList(); L.Boss = new LevelBossDef { Id = "garden_elder", Room = big.Id };
        L.StartId = rest.Count > 0 ? rest[0] : big.Id; L.StartXY = null;
        var w = game.EnterDungeon(L, new EnterOpts { Mode = "story", Seed = 1 }); var nav = w.Nav;
        foreach (var room in w.Dungeon.All) {
          foreach (var bid in D.Bosses.Keys) {
            w.Enemies = new List<Enemy>(); w.Props = new List<Prop>(); w.Events.Clear(); w.Arena = null;
            var pt = nav.SafeDrop(room.X, room.Y, D.Bosses[bid].R + 2) ?? new[] { room.X, room.Y };
            var b = Bosses.Make(w, bid, pt[0], pt[1], room);
            Arena.Attach(w, b);
            var stand = b.Mech.Objects.FindAll((o) => STAND.Contains(o.Type));
            count += stand.Count;
            foreach (var o in stand) {
              if (!nav.InRegion(room.Reg, o.X, o.Y) || nav.ClearAt(o.X, o.Y) < World.PLAYER_R || !nav.IsReach(o.X, o.Y)) { bad++; if (sample == "") sample = bid + "/" + o.Type + " на " + map + ":" + room.Id; }
            }
            for (int i = 0; i < stand.Count; i++) for (int j = i + 1; j < stand.Count; j++) if (U.Dist(stand[i].X, stand[i].Y, stand[j].X, stand[j].Y) < 36) { tooClose++; if (sample == "") sample = "близко: " + bid + " на " + map + ":" + room.Id; }
            foreach (var o in b.Mech.Objects) if (double.IsNaN(o.X) || double.IsNaN(o.Y)) { bad++; if (sample == "") sample = "NaN " + bid; }
            Arena.Clear(b.Mech);
          }
        }
      }
      c.Check("расстановка на всех картах", bad == 0 && tooClose == 0, maps + " карт, объектов " + count + ", вне пола " + bad + ", слишком близко " + tooClose + (sample != "" ? " · " + sample : ""));
    }

    // 2. Страж тумана: фонарь снимает иллюзии (та же логика у зеркала)
    {
      var t = Arena_("fog_warden"); var w = t.W; var b = t.B; var a = t.A; var lamp = Objs(a, "lantern")[0];
      c.Check("фонарь: стоит и ждёт E", lamp != null && lamp.Prop != null);
      b.Busy = Arena.Pattern(w, b, "decoys", new PatternParams { Sig = true, N = 2 }) ?? Bosses.Generic(w, b, "decoys", new PatternParams { N = 2 });
      Step(w, 0.2);
      Func<int> fakes = () => w.Enemies.FindAll((e) => e.DecoyOf == b && !e.Dead).Count;
      c.Check("фонарь: иллюзии появились", fakes() == 2);
      Press(w, lamp, 0.8);
      c.Check("фонарь: E убирает иллюзии", fakes() == 0 && lamp.Lit > 0, "осталось " + fakes());
      c.Check("фонарь: босс открыт", b.VulnTime > 0);
      Step(w, 14);
      c.Check("фонарь снова доступен", lamp.Prop != null);
    }

    // 3. Обелиски: свет защищает от луча, снаружи луч бьёт
    {
      var t = Arena_("eclipse_queen"); var w = t.W; var b = t.B; var a = t.A; var p = t.P; var O = Objs(a, "obelisk");
      c.Check("обелиски: три штуки", O.Count == 3);
      Press(w, O[0], 0.7);
      c.Check("обелиск включается", O[0].Lit > 0);
      // луч всегда направлен на героя, герой стоит в свете
      p.X = O[0].X; p.Y = O[0].Y;
      b.Tgt = p;
      double hp0 = p.Hp;
      b.Busy = Pat(w, b, "beam", new PatternParams { Arms = 1, Dur = 2, Windup = 0.3, Turn = 1 });
      Step(w, 2.6);
      c.Check("обелиск: в свете луч не ранит", p.Hp == hp0, "потеря " + (hp0 - p.Hp));
      O[0].Lit = 0.01; Step(w, 0.1);
      double hp1 = p.Hp;
      b.Tgt = p; b.Busy = Pat(w, b, "beam", new PatternParams { Arms = 1, Dur = 2, Windup = 0.3, Turn = 1 });
      Step(w, 2.6);
      c.Check("обелиск: без света луч ранит", p.Hp < hp1, "потеря " + (hp1 - p.Hp));
    }

    // 4. Стеклянный гром: пилоны отключаются по одному, всё отключено — щит снят; щит истекает сам
    {
      var t = Arena_("glass_thunder"); var w = t.W; var b = t.B; var a = t.A; var P = Objs(a, "pylon");
      c.Check("пилоны: четыре, бьются обычной атакой", P.Count == 4 && P.TrueForAll((o) => o.Proxy != null && w.Enemies.Contains(o.Proxy)));
      b.Busy = Pat(w, b, "cross", new PatternParams { Sig = true, Diag = true, Spikes = 6 });
      c.Check("сеть молний выставлена", w.Hazards.FindAll((h) => h.Boss == b && h.Shape.Kind == ShapeKind.Line).Count == 6);
      Hit(w, P[0], 3); Hit(w, P[1], 3); Hit(w, P[2], 3);
      c.Check("пилон выключен после 3 ударов", !P[0].On && P[0].Proxy == null);
      Hit(w, P[3], 3);
      c.Check("все пилоны: щит снят, окно открыто", b.ShieldTime == 0 && b.VulnTime > 0);
      Step(w, 17);
      c.Check("пилоны включаются снова", P.TrueForAll((o) => o.On && o.Proxy != null));
      double dur = Pat(w, b, "cross", new PatternParams { Sig = true, Diag = true, Spikes = 6 });
      b.Busy = dur; Step(w, dur + 0.5);
      c.Check("щит сети истекает сам", b.ShieldTime == 0);
    }

    // 5. Насосный исполин: вода, клапан, двигатель; без клапана вода уходит сама
    {
      var t = Arena_("pump_giant"); var w = t.W; var b = t.B; var a = t.A;
      var V = Objs(a, "valve")[0]; var E = Objs(a, "engine")[0];
      b.Busy = Pat(w, b, "lanes", new PatternParams { Sig = true, Count = 4 });
      c.Check("вода поднимается, колесо и клапан", a.Water != null && a.Wheel != null && V.Prop != null);
      Step(w, 5);
      c.Check("уровень воды вырос", a.Water.Level > 0.9);
      Press(w, V, 0.95);
      c.Check("клапан сливает воду", a.Water == null && E.Open > 0 && E.Proxy != null);
      Hit(w, E, 5);
      c.Check("двигатель разбит: окно", E.Proxy == null && b.VulnTime > 0);
      double hpB = b.Hp;
      b.Busy = Pat(w, b, "lanes", new PatternParams { Sig = true, Count = 4 });
      Step(w, 10.2);
      c.Check("без клапана вода уходит сама", a.Water == null && V.Prop == null && a.Wheel == null, "hp " + hpB + " → " + TestUtil.Fmt(b.Hp));
    }

    // 6. Адмирал: укрытие держит два удара и ломается
    {
      var t = Arena_("storm_admiral"); var w = t.W; var b = t.B; var a = t.A; var p = t.P; var C = Objs(a, "cover");
      c.Check("укрытия поставлены", C.Count >= 3);
      var co = C[0]; double ang = U.AngTo(b.X, b.Y, co.X, co.Y);
      // герой строго за укрытием
      Action place = () => { p.X = co.X + Math.Cos(ang) * 30; p.Y = co.Y + Math.Sin(ang) * 30; };
      place();
      foreach (int k in new[] { 1, 2 }) {
        double hp00 = p.Hp;
        b.Tgt = p;
        b.Busy = Pat(w, b, "chase", new PatternParams { Sig = true, Count = 2, Dur = 0.8 });
        for (int i = 0; i < 60; i++) { place(); Step(w, 1.0 / 60); }
        c.Check("укрытие держит удар " + k, p.Hp == hp00 && co.Hp == 2 - k, "hp укрытия " + co.Hp);
      }
      double hp2 = p.Hp;
      b.Tgt = p; b.Busy = Pat(w, b, "chase", new PatternParams { Sig = true, Count = 2, Dur = 0.8 });
      for (int i = 0; i < 60; i++) { place(); Step(w, 1.0 / 60); }
      c.Check("сломанное укрытие не спасает", p.Hp < hp2);
      Step(w, 17);
      c.Check("укрытие восстанавливается", co.Hp == 2);
    }

    // 7. Кузнец: конвейер двигает, наковальня останавливает
    {
      var t = Arena_("chain_smith"); var w = t.W; var a = t.A; var p = t.P; var A = Objs(a, "anvil")[0]; var belt = Objs(a, "belt")[0];
      p.X = belt.X; p.Y = belt.Y;
      double x0 = p.X, y0 = p.Y;
      Step(w, 0.5);
      c.Check("конвейер уносит героя", U.Dist(p.X, p.Y, x0, y0) > 10, TestUtil.Fmt(U.Dist(p.X, p.Y, x0, y0)) + " px");
      Hit(w, A, 4);
      c.Check("наковальня отключена, лента стоит", !A.On && !belt.On && A.Proxy == null);
      p.X = belt.X; p.Y = belt.Y; Step(w, 0.5);
      c.Check("на стоящей ленте герой не едет", U.Dist(p.X, p.Y, belt.X, belt.Y) < 2);
      Step(w, 15);
      c.Check("наковальня заработала снова", A.On && belt.On && A.Proxy != null);
    }

    // 8. Хозяин печатей: активная руна разбивается, проклятие снимается
    {
      var t = Arena_("seal_master"); var w = t.W; var b = t.B; var a = t.A;
      double dur = Pat(w, b, "cross", new PatternParams { Sig = true, Spikes = 6 });
      b.Busy = dur;
      Step(w, 0.2);
      var r = a.Objects.Find((o) => o.Type == "rune" && o.Active); var z = r != null ? r.Zone : null;
      c.Check("руна активна и бьётся", r != null && r.Proxy != null && z != null);
      Hit(w, r, 3);
      c.Check("руна разбита, сектор снят", r != null && !r.On && z.Dead && r.Proxy == null);
    }

    // 9. Лавовая матка: островок спасает, вентиль отгоняет лаву, сама лава уходит
    {
      var t = Arena_("lava_mother"); var w = t.W; var b = t.B; var a = t.A; var p = t.P; var I = Objs(a, "island")[0]; var V = Objs(a, "vent")[0];
      b.Busy = Pat(w, b, "lanes", new PatternParams { Sig = true, Count = 5 });
      c.Check("лава и вентиль", a.Lava != null && V.Prop != null);
      p.X = I.X; p.Y = I.Y;
      double hp0 = p.Hp;
      Step(w, 5.8);
      c.Check("островок: лава не бьёт", p.Hp == hp0, "потеря " + (hp0 - p.Hp));
      var L = a.Lava;
      Press(w, V, 0.9);
      c.Check("вентиль остужает канал", L.Cooled);
      Step(w, 3);
      c.Check("лава уходит сама", a.Lava == null);
      b.Busy = Pat(w, b, "lanes", new PatternParams { Sig = true, Count = 5 });
      p.X = I.X + 200; p.Y = I.Y;
      var away = w.Nav.SafeDrop(I.X + 150, I.Y, 12) ?? new[] { I.X + 150, I.Y };
      p.X = away[0]; p.Y = away[1];
      double h1 = p.Hp;
      for (int i = 0; i < 60 * 7; i++) { p.X = away[0]; p.Y = away[1]; Step(w, 1.0 / 60); }
      c.Check("вне островка лава ранит", p.Hp < h1, "потеря " + TestUtil.Fmt(h1 - p.Hp));
    }

    // 10. Регент: один сектор свободен, порядок есть
    {
      var t = Arena_("ash_regent"); var w = t.W; var b = t.B; var a = t.A;
      double dur = Pat(w, b, "cells", new PatternParams { Sig = true, Count = 4, Seq = true, R = 80 });
      b.Busy = dur;
      Step(w, 0.1);
      var free = a.Objects.FindAll((o) => o.Type == "sector" && o.Free);
      Step(w, 4 * 0.55);
      var marked = a.Objects.FindAll((o) => o.Type == "sector" && U.Truthy(o.Order));
      c.Check("печати: номера и свободный сектор", free.Count == 1 && marked.Count == 4 && marked.TrueForAll((o) => Math.Abs(U.AngDiff(o.Ang, free[0].Ang)) > 0.5), string.Join(",", marked.Select((o) => o.Order)));
    }

    // 11. Виверн: колонна режет луч и разрушается; заряд сбивается ударами
    {
      var t = Arena_("ancient_wyvern"); var w = t.W; var b = t.B; var a = t.A; var p = t.P; var C = Objs(a, "column");
      c.Check("колонны поставлены", C.Count >= 3);
      var co = C[0]; double ang = U.AngTo(b.X, b.Y, co.X, co.Y), dist = U.Dist(b.X, b.Y, co.X, co.Y);
      Action place = () => { p.X = co.X + Math.Cos(ang) * 22; p.Y = co.Y + Math.Sin(ang) * 22; b.Face = ang; };
      place();
      b.Tgt = p;
      b.Busy = Pat(w, b, "beam", new PatternParams { Sig = true, Arms = 1, Dur = 1, Turn = 1, Windup = 0.2 });
      double hp0 = p.Hp;
      double minLen = 999;
      for (int i = 0; i < 80; i++) { place(); Step(w, 1.0 / 60); var bm = w.Hazards.Find((h) => h.Boss == b && h.Beam); if (bm != null) minLen = Math.Min(minLen, bm.Shape.Len); }
      c.Check("колонна: луч упирается и не ранит за ней", p.Hp == hp0 && minLen < dist + 1, "длина " + TestUtil.Fmt(minLen) + ", до колонны " + TestUtil.Fmt(dist));
      // вторая попытка выбивает колонну
      co.Hp = 0.2; b.Tgt = p; b.Busy = Pat(w, b, "beam", new PatternParams { Sig = true, Arms = 1, Dur = 1.2, Turn = 1, Windup = 0.2 });
      for (int i = 0; i < 90; i++) { place(); Step(w, 1.0 / 60); }
      c.Check("колонна разрушается лучом", co.Hp <= 0);
      // срыв заряда
      b.Tgt = p; b.Busy = Pat(w, b, "beam", new PatternParams { Sig = true, Arms = 1, Dur = 1, Turn = 1, Windup = 1.2 });
      for (int i = 0; i < 3; i++) { w.HitEnemy(b, 1, null, p); Step(w, 0.1); }
      Step(w, 1.5);
      c.Check("заряд срывается тремя ударами", a.Charge.Cancelled && !w.Hazards.Exists((h) => h.Boss == b && h.Beam));
    }

    // 12. Судья: щит с ядром, ядро разбивается, щит истекает сам
    {
      var t = Arena_("rift_judge"); var w = t.W; var b = t.B; var a = t.A;
      double dur = Pat(w, b, "cells", new PatternParams { Sig = true, Count = 6, R = 50, Seq = true });
      b.Busy = dur;
      Step(w, dur + 2 + 0.1);
      var core = Objs(a, "core").FirstOrDefault();
      c.Check("судья: щит после приговора, есть ядро", b.ShieldTime > 0 && core != null && core.Proxy != null);
      Hit(w, core, 4);
      c.Check("ядро разбито — щит снят", b.ShieldTime == 0 && b.VulnTime > 0);
      b.Busy = Pat(w, b, "cells", new PatternParams { Sig = true, Count = 6, R = 50, Seq = true });
      Step(w, dur + 2 + 0.1);
      core = Objs(a, "core").FirstOrDefault();
      c.Check("новый щит", b.ShieldTime > 0 && core != null);
      Step(w, 6);
      c.Check("щит истекает сам, ядро исчезает", b.ShieldTime == 0 && Objs(a, "core").Count == 0);
    }

    // 13. Бутон, щит со стороны, мокрые клетки, знамя
    {
      var t = Arena_("garden_elder");
      t.B.Busy = Pat(t.W, t.B, "spiral", new PatternParams { Sig = true, Arms = 5, Dur = 3, Dmg = 14 });
      Step(t.W, 0.9 + 3 * 0.6 + 0.05);
      var bud = Objs(t.A, "bud").FirstOrDefault();
      c.Check("бутон остановился и бьётся", bud != null && !bud.Moving && bud.Proxy != null);
      double hpB = t.B.Hp;
      Hit(t.W, bud, 3);
      c.Check("удар по бутону открывает босса", t.B.VulnTime > 0 && t.B.Hp < hpB && Objs(t.A, "bud").Count == 0);

      t = Arena_("moonstone_knight");
      t.B.Busy = Pat(t.W, t.B, "shield", new PatternParams { Dur = 1 });
      Step(t.W, 0.2);
      c.Check("щит рыцаря: фронт и фиксация лица", t.B.Front > 0 && t.B.FaceLock);
      Step(t.W, 1.2);
      c.Check("щит рыцаря истекает", !U.Truthy(t.B.Front) && !t.B.FaceLock);

      t = Arena_("shell_crab");
      var wet = Objs(t.A, "wet");
      c.Check("мокрые клетки разложены шахматкой", wet.Count >= 4);
      t.B.Busy = Pat(t.W, t.B, "cells", new PatternParams { Sig = true, Count = 9, R = 44, Around = "arena" });
      var tb = t.B;
      c.Check("разряд только по мокрым клеткам", t.W.Hazards.FindAll((h) => h.Boss == tb && h.Shape.Kind == ShapeKind.Circle).TrueForAll((h) => wet.Exists((o) => o.X == h.Shape.X && o.Y == h.Shape.Y)));
      c.Check("клетки заряжены, панцирь закрыт", wet.Exists((o) => o.Charged > 0) && t.B.Front > 0);

      t = Arena_("wood_captain");
      t.B.Busy = Pat(t.W, t.B, "lines", new PatternParams { Sig = true, Count = 3, Interval = 0.55, Len = 300, Dmg = 18 });
      c.Check("знамя защищает фронт", t.B.Front > 0);
      var banner = Objs(t.A, "banner").FirstOrDefault();
      c.Check("знамя стоит у босса", banner != null);
      Step(t.W, t.B.Busy + 2.5);
      c.Check("защита знамени снимается", !U.Truthy(t.B.Front) && !t.B.FaceLock);
    }

    // 14. Владыка короны: четыре фазы — свои объекты и смена при падении HP
    {
      var t = Arena_("astral_lord"); var w = t.W; var b = t.B; var a = t.A;
      var crown = Objs(a, "crown").FirstOrDefault();
      c.Check("корона есть", crown != null);
      Func<string, bool> hasAnswer = (type) => a.Objects.Exists((o) => o.Type == type && !o.Gone);
      c.Check("фаза 1: зеркало", hasAnswer("mirror"));
      b.Hp = b.MaxHp * 0.7; Step(w, 0.05);
      c.Check("фаза 2: колонны, зеркала нет", b.Phase == 1 && hasAnswer("column") && !hasAnswer("mirror"));
      b.Hp = b.MaxHp * 0.45; b.Invuln = 0; Step(w, 0.05);
      c.Check("фаза 3 ангельская", b.Phase == 2 && !hasAnswer("column"));
      b.ShieldTime = 0;
      double d = Pat(w, b, "shield", new PatternParams { Dur = 3 });
      c.Check("щит с ядром ангельской фазы", d > 0 && b.ShieldTime > 0 && hasAnswer("core"));
      Step(w, 5.5);
      c.Check("ангельский щит истекает", b.ShieldTime == 0 && !hasAnswer("core"));
      b.Hp = b.MaxHp * 0.2; b.Invuln = 0; Step(w, 0.05);
      c.Check("фаза 4 демоническая", b.Phase == 3);
      double dd = Pat(w, b, "chase", new PatternParams { Sig = true, Count = 2, Dur = 1 });
      var r = Objs(a, "rune").FirstOrDefault();
      c.Check("демон: руна-ответ", r != null && r.Proxy != null && U.Truthy(dd));
      Hit(w, r, 3);
      c.Check("демон: руна снимает метки", !w.Hazards.Exists((h) => h.Boss == b && h.Chase));
      c.Check("корона пережила все фазы", a.Objects.Contains(crown));
    }

    // 15. Объекты не мешают смерти босса: всё исчезает, портал появляется
    {
      var t = Arena_("glass_thunder"); var w = t.W; var dg = t.Dg; var b = t.B;
      c.Check("до смерти: мишени в списке врагов", w.Enemies.Exists((e) => e.Kind == "arenaTarget"));
      b.Hp = 1; w.HitEnemy(b, 5, null, w.Player); Step(w, 1.0 / 60);
      c.Check("смерть босса: мишени и кнопки убраны", w.Arena == null && !w.Enemies.Exists((e) => e.Kind == "arenaTarget" && !e.Dead) && !w.Props.Exists((o) => o.ArenaObj != null));
      c.Check("бой завершён", dg.Finished && w.Portals.Count > 0);
    }

    // 16. Пати и размер: время сигнала не зависит от числа героев
    {
      Func<int, double> sig = (party) => {
        var p = FreshProfile();
        p.OwnedHeroes = D.HeroOrder.FindAll((id) => D.Heroes[id].Art); p.Party = p.OwnedHeroes.FindAll((id) => id != "hunter").Take(party).ToList();
        foreach (var id in p.OwnedHeroes) p.HeroProg[id] = new HeroProgress { Level = 30, Xp = 0 };
        game.Profile = p;
        var bas = D.Levels["1.1"]; var L = bas.Clone(); L.Id = "T:sig"; L.Boss = bas.Boss.Clone(); L.Boss.Id = "eclipse_queen"; L.Lvl = 5;
        var w = game.EnterDungeon(L, new EnterOpts { Mode = "story", Seed = 7 }); var dg = w.Dungeon;
        foreach (var r in dg.Rooms) r.Cleared = true;
        dg.Need = 0;
        var at = dg.RoomAnchor(dg.BossRoom); w.Player.X = at[0]; w.Player.Y = at[1];
        for (int i = 0; i < 300 && !(dg.Boss != null && dg.Boss.SpawnT <= 0 && dg.Boss.Mech != null); i++) game.Update(1.0 / 60, None());
        var b = dg.Boss;
        return Pat(w, b, "beam", new PatternParams { Arms = 1, Dur = 3, Windup = 1.3 });
      };
      double a1 = sig(0), a4 = sig(3);
      c.Check("сигнал одинаков для соло и пати", a1 == a4, a1 + " / " + a4);
    }

    // 17. Без механизмов: каждому боссу 40 с — бой не встаёт, защита не держится вечно
    {
      string worst = ""; int bad = 0;
      foreach (var bid in D.Bosses.Keys) {
        var t = Arena_(bid); var w = t.W; var b = t.B;
        b.IdleT = 0; b.Speed = D.Bosses[bid].Speed * 1.3;
        double shield = 0, maxShield = 0;
        for (int i = 0; i < 40 * 30; i++) {
          w.Player.Hp = 1e6;
          game.Update(1.0 / 30, None());
          shield = (b.ShieldTime > 0 || b.Invuln > 0) ? shield + 1.0 / 30 : 0;
          maxShield = Math.Max(maxShield, shield);
          if (b.Dead) break;
        }
        if (maxShield > 12) { bad++; worst = bid + " щит " + maxShield.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " с"; }
      }
      c.Check("никакая защита не держится вечно", bad == 0, worst != "" ? worst : "макс. непрерывная защита в пределах 12 с");
    }

    Console.WriteLine(c.Fails != 0 ? "Ошибок: " + c.Fails : "Все проверки механизмов пройдены");
    return c.Fails != 0 ? 1 : 0;
  }
}

}
