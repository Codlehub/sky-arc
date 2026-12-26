// Верхний уровень (порт src/core/game.js): профиль, переходы хаб ↔ данж, обработка событий мира для UI.
using System;
using System.Collections.Generic;
using System.Globalization;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

// Режим Бездны между блоками.
public sealed partial class AbyssState {
  public double Depth, Block, HpFrac;
  public long Seed;
  public OMap<double> Bless, BlessCount;
}

// Параметры запуска данжа: {mode, tier, hardened, seed, mapSeed, weather, tide, randomEl, affixRate, stashRooms, depth, bosses,
// baseLevelId, bless, blessCount, hpFrac, coopGuest}. Ноль, null и false — «не задано» (как undefined в JS).
public sealed partial class EnterOpts {
  public string Mode, Weather, Tide, BaseLevelId;
  public double Tier, AffixRate, Depth, HpFrac;
  public bool Hardened, RandomEl, CoopGuest;
  public long? Seed;
  public long MapSeed;
  public List<string> StashRooms, Bosses;
  public OMap<double> Bless, BlessCount;
  public EnterOpts Clone() { return (EnterOpts)MemberwiseClone(); }
}
public sealed partial class LevelStartOpts { public double Tier; public bool Hardened; public RunCarry Carry; }

// Состояние героя между уровнями одного забега: здоровье, броня, ульта, статистика, благословения, наёмники, маунт.
public sealed partial class MercCarry { public string Id; public double Lvl, Hp; }
public sealed partial class MountCarry { public string Id; public double Hp; }
public sealed partial class RunCarry {
  public double HpFrac, Armor, Ult, Tier;
  public RunStats RunStats;
  public bool Hardened;
  public OMap<double> Bless, BlessCount;
  public List<MercCarry> Mercs;
  public MountCarry Mount;
}

// dx, dy — смещение от опорной точки хаба (для NPC без своей точки на карте), в пикселях карты
// lp — точка процедурного лобби (ProcGen.Lobby), counter — стоит за прилавком (подойти можно лишь к прилавку)
// where — где стоит NPC: "lobby" (здание: зал, кузница, лавка) или "town" (город — там идут задания)
public sealed partial class NpcDef {
  public string Id, Name, Role, Sprite, Point, Action, Tint, Lp, Where;
  public double? Dx, Dy;
  public bool Mark, Counter;
}

// Условие испытания дня и недели. Name и Desc — русские строки-ключи (перевод — в месте показа, как в JS).
public sealed partial class DailyMod { public string Id, Name, Desc; }
public sealed partial class WeeklyMod { public string Id, Name, Desc; public double Pct; }
public sealed partial class DailyInfo { public double Key; public long Seed; public List<DailyMod> Mods; }
public sealed partial class WeekInfo { public double Key; public long Seed; }
// «Только боссы»: список уровней и номер текущего боя.
public sealed partial class RushState { public List<string> List; public int Idx; }
// Испытание недели в мире: ключ недели, суммарная прибавка к награде и выбранные условия.
public sealed partial class WeeklyRun { public double Key, Pct; public List<string> Mods; }
// Кооператив: что запускает хозяин и итог забега для гостя.
public sealed partial class CoopRunSpec { public string Mode, Lid; }
public sealed partial class CoopEndData { public string Reason; public double Coins, Xp; public OMap<double> Items; }

public sealed partial class Game {
  // В JS — массив NPCS, собранный при загрузке скрипта; здесь — метод (язык мог смениться).
  public static List<NpcDef> Npcs() {
    return new List<NpcDef> {
      new NpcDef { Id = "merchant", Name = T("Торговец"), Role = T("Оружие и броня"), Sprite = "npc_merchant", Point = "merchant", Action = "shop", Counter = true, Where = "lobby" },
      new NpcDef { Id = "smith", Name = T("Кузнец"), Role = T("Крафт и улучшение"), Sprite = "npc_smith", Point = "smith", Action = "smith", Counter = true, Where = "lobby" },
      new NpcDef { Id = "quest", Name = T("Наставник"), Role = T("Герои и навыки"), Sprite = "npc_mentor", Point = "quest", Action = "heroes", Where = "lobby" },
      new NpcDef { Id = "storage", Name = T("Хранитель склада"), Role = T("Снаряжение и склад"), Sprite = "npc_keeper", Point = "storage", Action = "gear", Where = "town" },
      new NpcDef { Id = "grocer", Name = T("Лавочница"), Role = T("Зелья и корм"), Sprite = "npc_grocer", Point = "merchant", Dx = -62, Dy = 34, Lp = "grocer", Action = "grocer", Counter = true, Where = "lobby" },
      new NpcDef { Id = "kennel", Name = T("Питомник"), Role = T("Питомцы"), Sprite = "npc_smith", Point = "smith", Dx = 62, Dy = 34, Lp = "kennel", Action = "pets", Tint = "hue-rotate(200deg)", Where = "town" },
      new NpcDef { Id = "stylist", Name = T("Стилист"), Role = T("Гардероб и скины"), Sprite = "npc_mentor", Point = "quest", Dx = -10, Dy = 62, Lp = "stylist", Action = "wardrobe", Tint = "hue-rotate(290deg)", Where = "town" },
      new NpcDef { Id = "board", Name = T("Доска заданий"), Role = T("Задания хаба"), Sprite = "npc_keeper", Point = "storage", Dx = 10, Dy = 62, Lp = "board", Action = "quests", Tint = "hue-rotate(60deg)", Mark = true, Where = "lobby" },
    };
  }
  // Карты: процедурные (компактные комнаты, лобби-зал) или старые нарисованные карты.
  public static readonly bool CLASSIC_MAPS = false;

  public readonly GameData D;
  public readonly IStorage Storage;
  public readonly IGameUI Ui;
  public ProfileData Profile;
  public readonly OMap<NavGrid> NavCache = new OMap<NavGrid>();   // как в JS: заведён, но не используется
  public World World;
  public TourState Tour;       // обучение-демо первого входа (Core/Tour.cs); null — не идёт
  public string Scene;
  public double SaveTimer;
  public ICoop Coop;          // кооператив (CoopSession); в одиночной игре — null
  public bool FestShown;      // объявление о празднике показано
  public double AchT;         // таймер проверки достижений

  // setTimeout из JS: вызовы по времени игры, идут и при паузе мира.
  sealed class Delayed { public double T; public Action Fn; }
  readonly List<Delayed> delayed = new List<Delayed>();

  public Game(GameData data, IStorage storage, IGameUI ui) {
    D = data; Storage = storage; Ui = ui;
    ProfileService.Init(data); Combat.Init(data);
    Profile = ProfileService.Load(storage);
    World = null;
    Scene = "title";
    SaveTimer = 0;
  }

  // каждый заход — свежая копия сетки (барьеры и reach зависят от уровня)
  public NavGrid Nav(string map) { return new NavGrid(D.Nav[map]); }
  public Action AfterSave;      // платформа: отправить в облако (main.js: game.save)
  public bool SaveBlocked;      // пришло сохранение из облака — прежнее его не затирает
  public Action OnSaveFailed;   // сохранение не записалось: интерфейс говорит об этом (ui.saveFailed)
  public bool SaveBad;          // последняя запись не удалась; OnSaveFailed — один раз, пока сохранение снова не заработает
  // true — записано.
  public bool Save() {
    if (SaveBlocked) return false;
    bool ok = ProfileService.Save(Profile, Storage);
    if (ok) { SaveBad = false; if (AfterSave != null) AfterSave(); }
    else if (!SaveBad) { SaveBad = true; if (OnSaveFailed != null) OnSaveFailed(); }
    return ok;
  }

  // NPC на нарисованной карте: опорная точка + смещение (в пикселях карты), на ближайшей достижимой клетке.
  static double[] PlaceOnMap(NavGrid nav, NpcDef n) {
    var bas = nav.Points[n.Point]; double s = nav.Scale;
    return !n.Dx.HasValue ? bas : (nav.NearestFree(bas[0] + n.Dx.Value * s, bas[1] + n.Dy.Value * s, 14, 60, (x, y) => nav.IsReach(x, y)) ?? bas);
  }
  static Npc NpcObj(NpcDef n, double[] pt, double reach = 0) {
    return new Npc { Id = n.Id, Name = n.Name, Role = n.Role, Sprite = n.Sprite, Action = n.Action, X = pt[0], Y = pt[1], Dir = "down", Filter = n.Tint, Mark = n.Mark, Reach = reach };
  }

  // Лобби: зал с героями и кристаллом, кузница, лавка; ворота ведут в город. from == "town" — вход через ворота.
  public void StartHub(string from = null) {
    var fest = ProfileService.FestSync(Profile);   // идёт ли праздник: украшения, лавка и частицы в лобби
    var nav = CLASSIC_MAPS ? Nav("hub") : new NavGrid(ProcGen.Lobby(new ProcLobbyOpts { Season = fest != null ? fest.Id : null, Town = Guide.Open(Profile, "town") }));
    bool lobby = nav.Proc != null;
    var spawn = from == "town" && nav.Points["fromTown"] != null ? nav.Points["fromTown"] : nav.Points["spawn"];
    var w = new World(new WorldOpts { Data = D, Profile = Profile, Nav = nav, Kind = "hub", Spawn = spawn });
    w.HubScene = lobby ? "lobby" : "town";
    w.Season = lobby ? fest : null;
    w.Player.Face = -Math.PI / 2; w.Player.Dir = "up";
    foreach (var n in Npcs()) {
      if (lobby && n.Where != "lobby") continue;
      w.Npcs.Add(NpcObj(n, lobby ? nav.Points[!string.IsNullOrEmpty(n.Lp) ? n.Lp : n.Point] : PlaceOnMap(nav, n), lobby && n.Counter ? 86 : 0));
    }
    var c = nav.Points["crystal"];
    w.Npcs.Add(new Npc { Id = "crystal", Name = T("Кристалл перемещения"), Role = T("Выбор данжа и пати"), Action = "crystal", X = c[0], Y = c[1] + (lobby ? 6 : 26 * nav.Scale), Crystal = true, HasBody = lobby });
    // алтарь платных сундуков (тестовая валюта zCoin) — на проходимой клетке у площади кристалла
    var ap = nav.Points["altar"] ?? new[] { c[0] - 150 * nav.Scale, c[1] + 10 * nav.Scale };
    var asafe = nav.NearestFree(ap[0], ap[1], 18, 60) ?? new[] { c[0], c[1] };
    w.Npcs.Add(new Npc { Id = "altar", Name = T("Алтарь сундуков"), Role = T("Премиальный сундук (zCoin)"), Action = "chests", X = asafe[0], Y = asafe[1], Altar = true });
    if (lobby) {
      // автомат удачи: призы за монеты
      if (nav.Points["luck"] != null) { var lp = nav.Points["luck"]; w.Npcs.Add(new Npc { Id = "luck", Station = "ev_slots", Event = "luck", Action = "luck", Name = T("Автомат удачи"), Role = T("Призы за монеты"), X = lp[0], Y = lp[1] + 14, Reach = 64 }); }
      // праздничная лавка: маунт, скин и припасы за жетоны праздника
      if (fest != null && nav.Points["fest"] != null) {
        var fp = nav.Points["fest"];
        w.Npcs.Add(new Npc { Id = "fest", Station = "fest_" + fest.Id, Action = "fest", Name = T(fest.Def.Name), Role = T("Праздничная лавка: ") + T(fest.Def.TokenName), X = fp[0], Y = fp[1] + 14, Reach = 64 });
        if (!FestShown) { FestShown = true; w.After(1.4, () => w.Emit("banner", new GameEvent { Text = T(fest.Def.Name), Sub = T("Праздник! Жетоны выпадают в данжах — обмен в праздничной лавке") })); }
      }
      // конюшня: купить и выбрать маунта; выбранный стоит во дворе — можно прокатиться
      if (nav.Points["stable"] != null) { var sp = nav.Points["stable"]; w.Npcs.Add(new Npc { Id = "stable", Station = "stablepost", Action = "stable", Name = T("Конюшня"), Role = T("Маунты: купить и выбрать"), X = sp[0], Y = sp[1] + 14, Reach = 60 }); }
      if (nav.Points["mountYard"] != null && !string.IsNullOrEmpty(Profile.Mounts.Active)) w.SpawnMount(Profile.Mounts.Active, nav.Points["mountYard"][0], nav.Points["mountYard"][1]);
      // оранжерея: грядки сада (посадить, полить, собрать урожай)
      if (nav.Plots != null) for (int k = 0; k < nav.Plots.Count; k++) { var pt = nav.Plots[k]; w.Npcs.Add(new Npc { Id = "plot" + k, Plot = k, Action = "garden", Name = T("Грядка"), Role = T("Сад"), X = pt[0], Y = pt[1] + 8, Reach = 46 }); }
      // ворота в город — в конце южного коридора
      var d = nav.Points["townDoor"];
      w.Npcs.Add(new Npc { Id = "townDoor", Door = true, To = "town", Name = T("Ворота в город"), Role = T("Жители и задания"), X = d[0], Y = d[1] + 10, Reach = 64 });
      // все герои стоят на постаментах — подойти и открыть карточку (купить, выбрать, навыки)
      int i = 0;
      foreach (var id in D.HeroOrder) {
        var h = D.Heroes[id];
        if (id == Profile.ActiveHero || !h.Art || i >= nav.HeroSpots.Count) continue;
        var sp = nav.HeroSpots[i++]; bool owned = Profile.OwnedHeroes.Contains(id);
        w.Npcs.Add(new Npc {
          Id = "hero_" + id, HeroId = id, Name = h.Name, Role = owned ? T("Выбрать героя") : T("Купить героя"), Sprite = h.Sprite, Action = "hero",
          X = sp[0], Y = sp[1], Dir = "down", Filter = owned ? null : "brightness(0.12) saturate(0)", Pedestal = true, Locked = !owned, H = 52,
        });
      }
    }
    // таблички-указатели: подойти и «прочитать» — что там и зачем (окно info)
    if (lobby) foreach (var d in nav.Proc.Deco) if (d.Type == "sign" && d.Info != null && SignText(d.Info) != null) {
      double T0 = nav.Proc.T;
      w.Npcs.Add(new Npc { Id = "sign_" + d.Info, Sign = d.Info, Name = d.Text, Role = T("Прочитать табличку"), X = (d.Tx + 0.5) * T0, Y = (d.Ty + 1) * T0 + 8, Reach = 58 });
    }
    // хаб раскрывается по мере прогресса: то, что игроку ещё рано, в лобби не стоит (Guide)
    w.Npcs = w.Npcs.FindAll((n) => Guide.NpcOpen(Profile, n));
    Quests.Refresh(Profile);
    Quests.Build(w, Profile);
    World = w; Scene = "hub";
    Save();
    Ui.OnScene("hub", w);
    // первый вход: бот обходит лобби и показывает первый бой (Tour; можно пропустить)
    if (lobby && Tour == null && Coop == null && SkyArc.Core.Tour.Want(Profile)) SkyArc.Core.Tour.Start(this, w);
  }

  // Город «Небесная арка» (нарисованная карта): склад, питомник, стилист, площадь с кристаллом — здесь идут задания.
  // Что написано на табличках лобби (ключ — ProcDeco.Info): что там и зачем.
  public static string SignText(string key) {
    switch (key) {
      case "forge": return T("Кузнец создаёт оружие из материалов, улучшает его (+1, +2…), меняет добавки, разбирает ненужное и сливает два оружия одной редкости в одно получше. Материалы падают с врагов на этажах.");
      case "shop": return T("Торговец продаёт оружие и броню открытых этажей и покупает то, что вам не нужно. Рядом лавочница: зелья лечения и корм для питомцев.");
      case "town": return T("Ворота в город «Небесная арка»: хранитель склада, питомник, стилист с гардеробом, кристалл перемещения и собор. Задания хаба часто ведут туда.");
      case "garden": return T("Сад: сажайте семена из данжей в грядки и поливайте — со временем вырастут материалы и плоды. Новые грядки покупаются за монеты.");
      case "stable": return T("Конюшня: маунты быстрее героя и принимают часть ударов на себя. Купите маунта, выберите его — и он будет ждать вас во дворе и у входа в данж.");
      default: return null;
    }
  }
  public void StartTown() {
    var nav = CLASSIC_MAPS ? Nav("hub") : new NavGrid(ProcGen.Town());   // город клетками: проходимость совпадает с рисунком
    var sp = nav.Points["spawn"];
    var w = new World(new WorldOpts { Data = D, Profile = Profile, Nav = nav, Kind = "hub", Spawn = sp });
    w.HubScene = "town";
    w.Player.Face = -Math.PI / 2; w.Player.Dir = "up";
    foreach (var n in Npcs()) if (n.Where == "town") w.Npcs.Add(NpcObj(n, PlaceOnMap(nav, n)));
    var c = nav.Points["crystal"];
    w.Npcs.Add(new Npc { Id = "crystal", Name = T("Кристалл перемещения"), Role = T("Выбор данжа и пати"), Action = "crystal", X = c[0], Y = c[1] + 26 * nav.Scale, Crystal = true, HasBody = nav.Proc != null });   // город клетками: кристалл рисуется сам (на старой карте он часть рисунка)
    // ворота обратно в лобби — у входа в город
    var d = nav.NearestFree(sp[0], sp[1] + 46 * nav.Scale, 12, 40, (x, y) => nav.IsReach(x, y)) ?? sp;
    w.Npcs.Add(new Npc { Id = "lobbyDoor", Door = true, To = "lobby", Name = T("Вход в лобби"), Role = T("Зал героев, кузница, лавка"), X = d[0], Y = d[1], Reach = 64 });
    // собор на севере площади: пока закрыт — «Скоро открытие»
    var cp = nav.Points.Has("church") ? nav.Points["church"] : new[] { 768 * nav.Scale, 282 * nav.Scale };
    var ch = nav.NearestFree(cp[0], cp[1], 12, 40, (x, y) => nav.IsReach(x, y));
    if (ch != null) w.Npcs.Add(new Npc { Id = "church", Soon = true, Name = T("Собор"), Role = T("Скоро открытие"), X = ch[0], Y = ch[1], Reach = 70 });
    Quests.Refresh(Profile);
    Quests.Build(w, Profile);
    World = w; Scene = "hub";
    Save();
    Ui.OnScene("hub", w);
  }
  // Переход через ворота: лобби ↔ город (груз и прогресс задания хранятся в профиле).
  public void GoScene(string to) {
    if (CLASSIC_MAPS) return;
    if (to == "town") StartTown(); else StartHub("town");
    World.Emit("sfx", new GameEvent { Name = "door" });
  }

  // Общий запуск данжа. o: {mode, tier, hardened, seed, weather, tide, randomEl, affixRate, stashRooms, depth, bosses, baseLevelId}
  // Процедурная карта уровня: 3–5 боевых комнат (по сложности уровня), автомат с оружием, переплавильня,
  // иногда тайник; в Бездне комнат больше. Одинаковый seed — одинаковая карта.
  // ProcNavOpts — что procNav передаёт в ProcGen.Dungeon (вынесено отдельно: это и проверяет эталон).
  public ProcDungeonOpts ProcNavOpts(LevelDef L, EnterOpts o, long seed) {
    var rng = new Rng(seed * 7 + 3);
    int combat = o.Mode == "abyss" ? 6 : o.Mode == "rush" ? 1 : (int)U.Clamp((L.Rooms != null ? L.Rooms.Count : 2) + 1, 3, 5);
    var specials = o.Mode == "rush" ? new List<string>() : new List<string> { "shop", "forge" };
    if (o.Mode != "rush" && ((o.StashRooms != null && o.StashRooms.Count > 0) || rng.Chance(0.4))) specials.Add("chest");
    // статуя богини, странствующий торговец, испытание — не на каждом уровне (в Бездне и «Только боссы» — нет).
    // Статуя и событие (путник, гадалка, алхимик, автомат) — не больше одного на уровень и примерно на каждом третьем.
    if (o.Mode != "abyss" && o.Mode != "rush") {
      double shrine = rng.Next();
      if (shrine < 0.16) specials.Add("statue");
      if (rng.Chance(0.35)) specials.Add("merchant");
      if (rng.Chance(0.45)) specials.Add("trial");
      if (rng.Chance(0.35)) specials.Add("secret");
      if (shrine >= 0.16 && shrine < 0.34) specials.Add("event");
      if (rng.Chance(0.3)) specials.Add("camp");
      if (rng.Chance(0.3)) specials.Add("stable");
    }
    return new ProcDungeonOpts { Seed = seed, Combat = combat, Specials = specials, Floor = (int)L.Floor, Level = !string.IsNullOrEmpty(o.BaseLevelId) ? o.BaseLevelId : L.Id };
  }
  public NavGrid ProcNav(LevelDef L, EnterOpts o, long seed) { return new NavGrid(ProcGen.Dungeon(ProcNavOpts(L, o, seed))); }

  static long RandomSeed(long add) { return (U.NowMs() % 1000000) + add; }

  public World EnterDungeon(LevelDef L, EnterOpts o = null) {
    o = o ?? new EnterOpts();
    // кооператив: у хозяина и гостей одинаковый seed — одна и та же карта, станции, ящики и ловушки
    bool coopHost = Coop != null && Coop.Role == "host" && Coop.InRun, coop = coopHost || o.CoopGuest;
    if (coop && !(o.Seed.HasValue && o.Seed.Value != 0)) o.Seed = RandomSeed(1);
    long seedSet = o.Seed.HasValue ? o.Seed.Value : 0;
    var nav = CLASSIC_MAPS ? Nav(L.Map) : ProcNav(L, o, o.MapSeed != 0 ? o.MapSeed : seedSet != 0 ? seedSet : RandomSeed(1));
    double[] sp;
    if (nav.Proc != null) sp = nav.Start;
    else if (!string.IsNullOrEmpty(L.StartId)) {
      // как в JS: точка карты (уже в координатах мира) умножается на scale ещё раз, комната берётся как есть
      var pnt = nav.Points[L.StartId];
      if (pnt != null) sp = new[] { pnt[0] * nav.Scale, pnt[1] * nav.Scale };
      else {
        var rm = nav.Rooms.Find((r) => r.Id == L.StartId);
        sp = rm != null ? new[] { rm.X, rm.Y } : nav.Start;
      }
    }
    // [x,y] в levels.json — пиксели картинки карты; переводим в мир
    else if (L.StartXY != null) sp = new[] { L.StartXY[0] * nav.Scale, L.StartXY[1] * nav.Scale };
    else sp = nav.Start;
    var safe = nav.NearestFree(sp[0], sp[1], World.PLAYER_R, 40) ?? nav.Start;
    var S = D.Sys;
    double tier = U.Or(o.Tier, 1);
    double Hhp = o.Hardened ? S.Hardened.Hp : 1, Hdmg = o.Hardened ? S.Hardened.Dmg : 1, Hrew = o.Hardened ? S.Hardened.Reward : 1;
    var mod = new ModDef {
      Hp = (1 + S.Tiers.Hp * (tier - 1)) * Hhp, Dmg = (1 + S.Tiers.Dmg * (tier - 1)) * Hdmg, Reward = (1 + S.Tiers.Reward * (tier - 1)) * Hrew,
    };
    var w = new World(new WorldOpts { Data = D, Profile = Profile, Nav = nav, Kind = "dungeon", Level = L, Spawn = safe, Party = coop ? new List<string>() : ProfileService.PartyList(Profile), Seed = o.Seed, Mod = mod, Coop = coop });
    w.Mode = string.IsNullOrEmpty(o.Mode) ? "story" : o.Mode; w.Tier = tier; w.Hardened = o.Hardened; w.SeedUsed = seedSet != 0 ? o.Seed : null; w.BaseLevelId = string.IsNullOrEmpty(o.BaseLevelId) ? null : o.BaseLevelId;
    w.RandomEl = o.RandomEl;
    w.Season = ProfileService.FestSync(Profile);   // во время праздника враги и сундуки дают жетоны
    w.AffixRate = U.Truthy(o.AffixRate) ? o.AffixRate : (o.Hardened ? 0.5 : 0);
    if (!string.IsNullOrEmpty(o.Weather)) Modes.SetWeather(w, o.Weather, o.Tide);
    else if (w.Mode == "story") Modes.StartWeather(w, L.Floor);   // сюжет: погода этажа, меняется по ходу уровня
    if (Profile.Quests.Active != null && Profile.Quests.Active.Id != "q_moon") Profile.Quests.Active = null;
    w.Dungeon = new Dungeon(w, new DungeonOpts { Mode = w.Mode, StashRooms = o.StashRooms, Depth = o.Depth, Bosses = o.Bosses });
    if (o.Bless != null) { w.Bless = o.Bless; w.BlessCount = o.BlessCount; w.ApplyBless(); }
    if (U.Truthy(o.HpFrac)) w.Player.Hp = Math.Max(1, U.Round(w.Player.MaxHp * o.HpFrac));
    string am = Profile.Mounts.Active;   // свой маунт ждёт у входа на каждый уровень
    if (!string.IsNullOrEmpty(am) && D.Sys.Mounts[am] != null && !o.CoopGuest) w.SpawnMount(am, w.Player.X + 34, w.Player.Y + 8, new MountOpts { Own = true });
    if (o.CoopGuest) w.CoopGuest = true;
    else {
      if (Profile.RunBackup == null) ProfileService.StartRun(Profile);
      Profile.Stats.Runs++;
    }
    World = w; Scene = "dungeon";
    Ui.OnScene("dungeon", w);
    if (coopHost) { w.CoopHost = Coop; Coop.OnHostWorld(w, L, o); }
    return w;
  }

  // ---------- кооператив ----------
  // Снимки, ввод гостей и сообщения — CoopSession (Coop.cs), соединение — CoopNet.
  // Хозяин: забег начинается обычным путём, герои гостей добавляются в enterDungeon (ICoop.OnHostWorld).
  public string StartCoopRun(CoopRunSpec spec) {
    if (spec.Mode == "rift") return StartRift();
    return StartLevel(spec.Lid, new LevelStartOpts { Tier = 1 });
  }
  // Гость: тот же уровень с тем же seed, но мир не считается — его заполняют снимки хозяина.
  public World EnterCoopGuest(LevelDef L, EnterOpts o) {
    Ui.Boss = null;
    var o2 = o != null ? o.Clone() : new EnterOpts(); o2.CoopGuest = true;
    var w = EnterDungeon(L, o2);
    w.Paused = false;
    return w;
  }
  // Гость: итог забега от хозяина — победа даёт монеты, опыт и материалы, поражение — только опыт.
  public void CoopGuestEnd(CoopEndData d) {
    var pr = Profile; bool win = d.Reason == "win";
    double coins = win ? Math.Max(0, U.Round(U.Or(d.Coins, 0))) : 0, xp = Math.Max(0, U.Round(U.Or(d.Xp, 0)));
    pr.Coins += coins;
    if (U.Truthy(xp)) ProfileService.AddXP(pr, xp, pr.ActiveHero);
    if (win && d.Items != null) foreach (var id in d.Items.KeysCopy()) {
      string k = ProfileService.ItemKind(id);
      if (!string.IsNullOrEmpty(k) && k != "weapon" && k != "armor" && k != "pickup") ProfileService.AddItem(pr, id, Math.Min(99, Math.Max(0, U.Or(d.Items[id], 0))));
    }
    pr.Stats["coopRuns"] = U.Or(pr.Stats["coopRuns"], 0) + 1;
    Save();
    StartHub();
    Ui.Banner(win ? T("Кооп-забег пройден!") : T("Кооп-забег окончен"), (U.Truthy(coins) ? "+" + U.Str(coins) + " ◉ · " : "") + "+" + U.Str(xp) + T(" опыта"));
  }

  // Состояние героя между уровнями одного забега: здоровье, броня, ульта, статистика.
  public RunCarry RunCarry() {
    var w = World; var p = w.Player;
    Profile.Stats.PlayTime += w.RunStats.Time;
    var mercs = w.Heroes.FindAll((h) => h.Merc && !h.Down).ConvertAll((h) => new MercCarry { Id = h.Id, Lvl = h.MercLvl, Hp = h.Hp / h.MaxHp });   // наёмники идут дальше
    var mount = p.Mount != null ? new MountCarry { Id = p.Mount.Id, Hp = p.Mount.Hp } : null;   // и маунт, на котором герой сидит
    return new RunCarry { HpFrac = Math.Max(0.05, p.Hp / p.MaxHp), Armor = p.Armor, Ult = p.Ult, RunStats = w.RunStats, Tier = w.Tier, Hardened = w.Hardened, Bless = w.Bless, BlessCount = w.BlessCount, Mercs = mercs, Mount = mount };
  }
  public void ApplyCarry(World w, RunCarry c) {
    if (c == null) return;
    w.Player.Hp = Math.Max(1, U.Round(w.Player.MaxHp * c.HpFrac));
    w.Player.Armor = Math.Min(w.Player.MaxArmor, c.Armor);
    w.Player.Ult = c.Ult;
    w.RunStats = c.RunStats;
    // благословения действуют до конца забега
    if (c.Bless != null) { w.Bless = c.Bless.Clone(); w.BlessCount = c.BlessCount != null ? c.BlessCount.Clone() : new OMap<double>(); w.ApplyBless(); }
    if (c.Mercs != null) foreach (var m in c.Mercs) w.AddMerc(m.Id, m.Lvl, m.Hp);
    if (c.Mount != null) {
      w.Mounts = w.Mounts.FindAll((m) => !(m.Own && m.Id == c.Mount.Id));   // свой такой же у входа не нужен
      var m2 = w.SpawnMount(c.Mount.Id, w.Player.X, w.Player.Y);
      if (m2 != null) { m2.Hp = c.Mount.Hp; w.MountUp(w.Player, m2); }
    }
  }
  // Следующий уровень забега: без выхода в хаб, найденное остаётся «находкой».
  public void NextLevel(string lid) {
    var c = RunCarry();
    string err = StartLevel(lid, new LevelStartOpts { Tier = Math.Min(U.Or(c.Tier, 1), ProfileService.TierOpen(Profile, lid)), Hardened = c.Hardened, Carry = c });
    if (err != null) LeaveDungeon("win");
  }
  // После босса 5.5 забег продолжается в Бездне.
  public void RunToAbyss() {
    var c = RunCarry();
    StartAbyss(new AbyssState { Depth = 1, Block = 0, Seed = RandomSeed(1), Bless = new OMap<double>(), BlessCount = new OMap<double>(), HpFrac = c.HpFrac });
    ApplyCarry(World, c);
  }

  // Уровень сюжета. opts: {tier, hardened, carry}. Возвращает текст ошибки или null.
  public string StartLevel(string lid, LevelStartOpts opts = null) {
    opts = opts ?? new LevelStartOpts();
    var L = D.Levels[lid];
    if (!ProfileService.IsUnlocked(Profile, lid)) return T("Уровень закрыт");
    double tier = U.Or(opts.Tier, 1);
    if (tier > ProfileService.TierOpen(Profile, lid)) return T("Ступень ещё закрыта");
    var w = EnterDungeon(L, new EnterOpts { Mode = "story", Tier = tier, Hardened = opts.Hardened });
    ApplyCarry(w, opts.Carry);
    w.Emit("banner", new GameEvent { Text = L.Name, Sub = T("Этаж ") + U.Str(L.Floor) + " · " + L.FloorName + T(" · ур. ") + U.Str(L.Lvl) + (tier > 1 ? T(" · ступень ") + U.Str(tier) : "") + (opts.Hardened ? T(" · усиленный") : "") });
    if (L.Id == "1.1" && (!Profile.TutorialDone || !Guide.StepDone(Profile, "pickup"))) Tutorial(w);
    // выбор 1 из 3 благословений: в начале забега (x.1) и после мини-босса (x.4)
    double n = LevelNumber(L.Id);
    if (n == 1 || n == 4) {
      // первый забег: окно выбора не перебивает обучение — ждёт основ управления и конца боя
      bool first = n == 1 && !Guide.BasicsDone(Profile);
      Action offer = null;
      offer = () => {
        if (w.Dungeon == null || World != w) return;
        if (first && !w.Dungeon.Finished && (w.Dungeon.Active != null || !Guide.BasicsDone(Profile))) { w.After(1.5, offer); return; }
        if (w.Dungeon.Active == null) w.Dungeon.OfferBlessing(n == 1 ? T("Начало забега") : T("Середина этажа"));
      };
      w.After(1.6, offer);
    }
    return null;
  }
  // +String(L.id).split('.')[1]: номер уровня на этаже; нет точки или не число — NaN.
  static double LevelNumber(string id) {
    var parts = (id ?? "").Split('.');
    if (parts.Length < 2) return double.NaN;
    string s = parts[1].Trim();
    if (s.Length == 0) return 0;
    double v;
    return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : double.NaN;
  }

  // Первый забег. Обучение идёт по действиям игрока (Guide, показ — слой UI), а не по таймеру;
  // у входа лежит второе оружие другого класса — на нём учат подбирать и менять.
  public void Tutorial(World w) {
    Profile.TutorialDone = true;
    if (Guide.StepDone(Profile, "pickup")) return;
    var W = D.Weapons; var p = w.Player; string own = W[p.Weapon.Id].Cls;
    Func<string, string> pick = (cls) => W.Keys.Find((k) => W[k].Floor == 1 && W[k].Rarity == "common" && (cls != null ? W[k].Cls == cls : W[k].Cls != own));
    string id = own != "bow" ? pick("bow") : null;
    if (string.IsNullOrEmpty(id)) id = pick(null);
    if (!string.IsNullOrEmpty(id)) w.DropWeapon(p.X + 64, p.Y + 10, id);
  }

  // Разлом как параметры запуска: Object.assign({}, R, {baseLevelId: R.baseId, level: undefined}).
  static EnterOpts RiftOpts(RiftInfo R) {
    return new EnterOpts { Mode = R.Mode, Seed = R.Seed, Tier = R.Tier, Weather = R.Weather, Tide = R.Tide, RandomEl = R.RandomEl, AffixRate = R.AffixRate, StashRooms = R.StashRooms, BaseLevelId = R.BaseId };
  }
  public string StartRift(long seed = 0) {
    long s = seed != 0 ? seed : RandomSeed(1);
    var R = Modes.MakeRift(D, Profile, s);
    var w = EnterDungeon(R.Level, RiftOpts(R));
    var We = D.Sys.Weather[R.Weather];
    w.Emit("banner", new GameEvent { Text = T("Случайный разлом"), Sub = R.Level.Name + " · " + We.Name + T(" · прилив: ") + D.Elements[R.Tide].Name });
    w.After(2.6, () => w.Emit("msg", new GameEvent { Text = We.Desc }));
    return null;
  }

  // Испытание дня: разлом с номером дня и двумя условиями дня — весь день у игрока одинаковые уровень и условия.
  public static readonly List<DailyMod> DAILY_MODS = new List<DailyMod> {
    new DailyMod { Id = "elite", Name = "Элитный день", Desc = "у большинства врагов особые свойства" },
    new DailyMod { Id = "tough", Name = "Крепкие враги", Desc = "здоровье врагов ×1,4, награда ×1,3" },
    new DailyMod { Id = "fury", Name = "Ярость", Desc = "урон врагов ×1,3, награда ×1,2" },
    new DailyMod { Id = "gold", Name = "Золотой день", Desc = "награда ×2" },
    new DailyMod { Id = "storm", Name = "Буря стихий", Desc = "стихии врагов перемешаны" },
  };
  public DailyInfo DailyInfo() {
    var d = U.LocalTime(U.NowMs()); double key = d.Year * 10000 + d.Month * 100 + d.Day;
    var rng = new Rng((long)key * 13 + 5); var pool = new List<DailyMod>(DAILY_MODS); var mods = new List<DailyMod>();
    for (int i = 0; i < 2; i++) { int at = rng.Int(0, pool.Count - 1); mods.Add(pool[at]); pool.RemoveAt(at); }
    return new DailyInfo { Key = key, Seed = ((long)key % 1000000) + 7, Mods = mods };
  }
  // Испытание недели: уровень на всю неделю, условия выбирает игрок — каждое повышает награду.
  public static readonly List<WeeklyMod> WEEKLY_MODS = new List<WeeklyMod> {
    new WeeklyMod { Id = "hp", Name = "Крепкие враги", Desc = "здоровье врагов ×1,5", Pct = 30 },
    new WeeklyMod { Id = "dmg", Name = "Свирепые враги", Desc = "урон врагов ×1,4", Pct = 30 },
    new WeeklyMod { Id = "elite", Name = "Элитный отряд", Desc = "особые свойства у 80% врагов", Pct = 25 },
    new WeeklyMod { Id = "dark", Name = "Вечная ночь", Desc = "все боевые комнаты тёмные", Pct = 20 },
    new WeeklyMod { Id = "nopot", Name = "Без зелий", Desc = "зелья пить нельзя", Pct = 35 },
    new WeeklyMod { Id = "glass", Name = "Хрупкость", Desc = "здоровье героя −30%", Pct = 30 },
    new WeeklyMod { Id = "speed", Name = "Спешка", Desc = "враги быстрее на 25%", Pct = 20 },
  };
  public WeekInfo WeekInfo() {
    var d = U.LocalTime(U.NowMs()); var t = new DateTime(d.Year, d.Month, d.Day, 0, 0, 0, DateTimeKind.Utc);
    int dow = (int)t.DayOfWeek; if (dow == 0) dow = 7;
    t = t.AddDays(4 - dow);   // неделя по ISO: четверг этой недели
    var y0 = new DateTime(t.Year, 1, 1, 0, 0, 0, DateTimeKind.Utc); double wk = Math.Ceiling(((t - y0).TotalMilliseconds / 86400000 + 1) / 7);
    double key = t.Year * 100 + wk;
    return new WeekInfo { Key = key, Seed = ((long)key % 1000000) * 3 + 11 };
  }
  public string StartWeekly(List<string> ids = null) {
    var wi = WeekInfo(); var R = Modes.MakeRift(D, Profile, wi.Seed);
    var mods = WEEKLY_MODS.FindAll((m) => ids != null && ids.Contains(m.Id)); double pct = 0;
    foreach (var m in mods) pct += m.Pct;
    var w = EnterDungeon(R.Level, RiftOpts(R));
    w.Weekly = new WeeklyRun { Key = wi.Key, Pct = pct, Mods = mods.ConvertAll((m) => m.Id) };
    w.Mod.Reward *= 1 + pct / 100;
    foreach (var m in mods) {
      if (m.Id == "hp") w.Mod.Hp *= 1.5;
      if (m.Id == "dmg") w.Mod.Dmg *= 1.4;
      if (m.Id == "elite") { w.AffixRate = 1; w.AffixCap = 0.8; }
      if (m.Id == "dark") w.AllDark = true;
      if (m.Id == "nopot") w.NoPotions = true;
      if (m.Id == "glass") { w.HpCap = 0.7; w.RefreshPlayerStats(); }
      if (m.Id == "speed") w.EnemySpeed = 1.25;
    }
    w.Emit("banner", new GameEvent { Text = T("Испытание недели"), Sub = R.Level.Name + (mods.Count > 0 ? " · +" + U.Str(pct) + T("% к награде") : "") });
    return null;
  }
  public string StartDaily() {
    var di = DailyInfo(); var R = Modes.MakeRift(D, Profile, di.Seed);
    var w = EnterDungeon(R.Level, RiftOpts(R));
    w.Daily = di.Key;
    foreach (var m in di.Mods) {
      if (m.Id == "elite") { w.AffixRate = 0.8; w.AffixCap = 0.8; }
      if (m.Id == "tough") { w.Mod.Hp *= 1.4; w.Mod.Reward *= 1.3; }
      if (m.Id == "fury") { w.Mod.Dmg *= 1.3; w.Mod.Reward *= 1.2; }
      if (m.Id == "gold") w.Mod.Reward *= 2;
      if (m.Id == "storm") w.RandomEl = true;
    }
    w.Emit("banner", new GameEvent { Text = T("Испытание дня"), Sub = R.Level.Name + " · " + string.Join(" · ", di.Mods.ConvertAll((m) => T(m.Name))) });
    return null;
  }
  // «Только боссы»: до пяти боссов открытых уровней подряд, между боями — лечение; в конце — zCoin и редкое оружие.
  public string StartBossRush(RushState st = null) {
    if (st == null) {
      var pool = new List<string>(ProfileService.UnlockedLevels(Profile)); var rng = new Rng(RandomSeed(3)); var list = new List<string>();
      while (list.Count < 5 && pool.Count > 0) { int at = rng.Int(0, pool.Count - 1); list.Add(pool[at]); pool.RemoveAt(at); }
      U.StableSort(list, (a, b) => U.Cmp(D.Levels[a].Lvl, D.Levels[b].Lvl));
      st = new RushState { List = list, Idx = 0 };
    }
    var L = D.Levels[st.List[st.Idx]].Clone(); L.Finale = "boss";
    var w = EnterDungeon(L, new EnterOpts { Mode = "rush", Seed = RandomSeed(11) });
    w.Rush = st;
    w.Emit("banner", new GameEvent { Text = T("Только боссы"), Sub = T("Бой ") + (st.Idx + 1) + " / " + st.List.Count + " · " + D.Bosses[L.Boss.Id].Name });
    return null;
  }
  public void NextRush() {
    var c = RunCarry(); var st = World.Rush;
    StartBossRush(new RushState { List = st.List, Idx = st.Idx + 1 });
    c.HpFrac = Math.Min(1, c.HpFrac + 0.4);
    ApplyCarry(World, c);
  }

  public string StartAbyss(AbyssState st = null) {
    st = st ?? new AbyssState { Depth = 1, Block = 0, Seed = RandomSeed(1), Bless = new OMap<double>(), BlessCount = new OMap<double>(), HpFrac = 1 };
    var B = Modes.MakeAbyssBlock(D, Profile, st.Seed + (long)st.Block * 7919);
    var w = EnterDungeon(B.Level, new EnterOpts { Mode = "abyss", Depth = st.Depth, Bosses = B.Bosses, Weather = B.Weather, AffixRate = 0.2, Seed = st.Seed, MapSeed = st.Seed + (long)st.Block * 7919, Bless = st.Bless, BlessCount = st.BlessCount, HpFrac = st.HpFrac });
    w.Abyss = st;
    w.Emit("banner", new GameEvent { Text = T("Бездна кристалла"), Sub = T("Глубина ") + U.Str(st.Depth) + " · " + D.Sys.Weather[B.Weather].Name });
    return null;
  }
  public void AbyssDeeper() {
    var w = World; var d = w.Dungeon; var st = w.Abyss;
    StartAbyss(new AbyssState { Depth = d.Depth, Block = st.Block + 1, Seed = st.Seed, Bless = w.Bless, BlessCount = w.BlessCount, HpFrac = w.Player.Hp / w.Player.MaxHp });
  }

  // Запись рекорда Бездны при любом завершении.
  public void RecordAbyss(World w) {
    var a = Profile.Abyss; double d = w.Dungeon.Depth - 1;
    a.Runs++;
    if (d > a.BestDepth || (d == a.BestDepth && (!U.Truthy(a.BestTime) || w.RunStats.Time < a.BestTime))) { a.BestDepth = d; a.BestTime = w.RunStats.Time; }
  }

  // reason: "win" — успешный выход; "dead" / "leave" — правила поражения. nextId — сразу на следующий уровень.
  public void LeaveDungeon(string reason, string nextId = null) {
    var w = World;
    if (w != null && w.CoopGuest) { if (Coop != null) Coop.Leave(); StartHub(); return; }   // гость вышел сам — без награды
    if (w != null && w.Kind == "dungeon" && Coop != null && Coop.Role == "host" && Coop.InRun) Coop.HostEnd(reason, w);
    if (w != null && w.Kind == "dungeon") {
      Profile.Stats.PlayTime += w.RunStats.Time;
      if (w.Mode == "abyss") RecordAbyss(w);
      bool ok = reason == "win";
      if (ok) Profile.Stats["runsWon"] = U.Or(Profile.Stats["runsWon"], 0) + 1;
      var lost = ok ? new List<string>() : ProfileService.TempWeapons(Profile).ConvertAll((i) => i.Id);
      ProfileService.EndRun(Profile, ok);
      Ui.OnRunEnd(reason, w.RunStats, w.Level, lost);
    }
    Save();
    if (!string.IsNullOrEmpty(nextId) && ProfileService.IsUnlocked(Profile, nextId)) { string err = StartLevel(nextId); if (err == null) return; }
    StartHub();
  }

  // Кадр. dt — секунды (в браузере не больше 0.05).
  public void Update(double dt, GameInput input) {
    // отложенные вызовы (setTimeout в JS) идут и при паузе мира
    for (int i = 0; i < delayed.Count; i++) { var q = delayed[i]; q.T -= dt; if (q.T <= 0) { delayed.RemoveAt(i--); q.Fn(); } }
    var w = World;
    if (w == null) return;
    // тестовый режим «бесконечные деньги»: кошелёк всегда полон
    ProfileService.ApplyDev(Profile);
    // гость кооператива: мир не считается, а собирается из снимков хозяина
    if (Coop != null && w.CoopGuest) { Ui.OnEvents(Coop.GuestTick(w, dt, input)); return; }
    if (Coop != null && Coop.Role == "guest" && !Coop.InRun) Coop.IdleTick(dt);
    if (Tour != null) { double k = SkyArc.Core.Tour.Speed(this); var bot = SkyArc.Core.Tour.Input(this, dt); if (bot != null) input = bot; dt *= k; }   // обучение-демо: героем ведёт бот
    w.Update(dt, input);
    if (Coop != null && Coop.Role == "host" && Coop.InRun && w.Kind == "dungeon") Coop.HostTick(w, dt);
    if (!w.Paused) Quests.Update(this, w, dt);
    // достижения: раз в 3 с — награда сразу, сообщение в интерфейсе
    if ((AchT = AchT - dt) <= 0) {
      AchT = 3;
      foreach (var a in ProfileService.CheckAchievements(Profile)) Ui.Achievement(a);
    }
    // Ошибка в одном событии не мешает остальным, а очередь очищается всегда: иначе то же событие
    // повторялось бы каждый кадр и игра зависала. Саму ошибку отдаём наверх (SkyArcGame её записывает, игра идёт дальше).
    Exception fail = null;
    for (int i = 0; i < w.Events.Count; i++) { try { Handle(w.Events[i]); } catch (Exception e) { fail = fail ?? e; } }
    try { Ui.OnEvents(w.Events); } finally { w.Events.Clear(); }
    if (fail != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(fail).Throw();
    SaveTimer -= dt;
    if (SaveTimer <= 0) { SaveTimer = 30; Save(); }
  }

  public void Handle(GameEvent ev) {
    var w = World;
    switch (ev.Type) {
      case "interact": {
        var o = ev.Obj;
        if (o.Kind == "portal") {
          var pt = (Portal)o;
          Save();
          if (pt.Deeper) AbyssDeeper();
          else if (pt.Rush) NextRush();
          else if (pt.Run && !string.IsNullOrEmpty(pt.Next)) NextLevel(pt.Next);
          else if (pt.Run && pt.Abyss) RunToAbyss();
          else LeaveDungeon("win");
        } else if (o.Kind == "npc" && ((Npc)o).Door) { Save(); GoScene(((Npc)o).To); }
        else if (o.Kind == "npc" && ((Npc)o).Sign != null) Ui.OpenPanel("info", o);
        else if (o.Kind == "npc" && ((Npc)o).Soon) Ui.Banner(((Npc)o).Name, T("Скоро открытие — следите за обновлениями"));
        else if (o.Kind == "npc") Ui.OpenPanel(((Npc)o).Action, o);
        break;
      }
      case "propDone": Quests.OnProp(this, w, (Prop)ev.Obj); break;
      case "playerDead":
        Profile.Stats.Deaths++;
        Save();
        // поражение: короткая пауза на падение героя — и сразу в хаб; итог забега показывается уже там
        delayed.Add(new Delayed { T = 1.4, Fn = () => { if (World == w && Scene == "dungeon") LeaveDungeon("dead"); } });
        break;
      case "reward":
        Save();
        Ui.ShowReward(ev);
        break;
      case "blessing": Ui.ShowBlessing(ev); break;
      case "levelUp":
        Save();
        break;
    }
  }

  // Покупка zCoin: сначала выдача и сохранение, только потом заказ закрывается у магазина.
  // Не сохранилось — начисление снимается, заказ остаётся открытым (его выдаст RestorePurchases), результат null.
  public double? DeliverOrder(PurchaseResult order) {
    double zc = ProfileService.ApplyPurchase(Profile, order);
    if (!Save()) { if (zc > 0) ProfileService.UndoPurchase(Profile, order.OrderId); return null; }
    Payments.Finish(order.OrderId);
    return zc;
  }
  public void BuyPack(string sku, Action<PurchaseResult> done) {
    Payments.Purchase(sku, (r) => {
      if (r.Status == "ok") {
        var zc = DeliverOrder(r);
        if (zc == null) { r.Status = "pending"; r.Reason = "save"; } else r.Zc = zc.Value;
      }
      done(r);
    });
  }
  // Покупки, оплаченные, но не выданные (например, игра закрылась в момент оплаты). Возвращает начисленные zCoin.
  public double RestorePurchases() {
    double zc = 0;
    foreach (var o in Payments.Pending()) zc += DeliverOrder(o) ?? 0;
    return zc;
  }

  // Применить выбранную награду босса.
  public void ClaimReward(GameEvent ev, RewardOption opt) {
    var pr = Profile; var L = ev.Level;
    if (opt.Kind == "item") {
      // оружие из награды в данже падает рядом с героем — берётся кнопкой атаки (находка до выхода с добычей)
      var w = World;
      if (D.Weapons[opt.Id] != null && w != null && w.Kind == "dungeon") w.DropLoot(w.Player.X, w.Player.Y, "item", opt.Id, 1, opt.Roll);
      else if (D.Weapons[opt.Id] != null) ProfileService.AddWeaponDrop(pr, opt.Id, opt.Roll, pr.RunBackup != null, true);
      else if (ev.First && ProfileService.ItemKind(opt.Id) != "armor") ProfileService.AddKeptStack(pr, opt.Id, U.Or(opt.N, 1));   // награда первой победы — разовая, не сгорает
      else ProfileService.AddItem(pr, opt.Id, U.Or(opt.N, 1));
    }
    if (opt.Kind == "skill" && !pr.OwnedSkills.Contains(opt.Id)) pr.OwnedSkills.Add(opt.Id);
    if (U.Truthy(opt.Coins)) { if (ev.First) ProfileService.AddKeptCoins(pr, opt.Coins); else pr.Coins += opt.Coins; }
    if (ev.First) pr.FirstRewards[L.Id] = true;
    Save();
  }
}

}
