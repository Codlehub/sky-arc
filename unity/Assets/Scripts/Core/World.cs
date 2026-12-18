// Мир одной сцены (хаб или уровень данжа): пати героев, враги, снаряды, зоны, лут, сундуки, порталы (порт src/core/world.js).
// Никакого рендера и UI: они читают состояние и очередь событий world.Events.
// Heroes[0] — игрок (ввод с устройства), остальные — союзники пати (ввод от Companion;
// в сетевой версии тот же объект ввода будет приходить с сервера).
// Части класса: World.cs (герои, атака, урон, снаряды и зоны, главный цикл), WorldSkills.cs (навыки и ульты),
// WorldMounts.cs (маунты), WorldLoot.cs (добыча, сундуки, взаимодействие), WorldProps.cs (разрушаемые предметы, бомбы, следы),
// Env.cs (поля стихийного окружения).
//
// Важно про циклы: в JS for…of по массиву видит элементы, добавленные во время обхода, а присваивание
// this.x = this.x.filter(...) не мешает обходу старого массива. Поэтому здесь обход — по индексу и по локальной
// ссылке на список, а фильтрация посреди логики создаёт новый список.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class WorldOpts {
  public GameData Data;
  public ProfileData Profile;
  public NavGrid Nav;
  public string Kind;            // "hub" | "dungeon"
  public LevelDef Level;
  public long? Seed;
  public ModDef Mod;
  public double[] Spawn;
  public List<string> Party;
  public bool Coop;              // кооператив: питомцев нет (мир у хозяина и гостей строится одинаково из seed)
}

public sealed partial class World {
  // Радиус «ног» меньше клетки маски (4 px карты × 2.5 = 10 px мира): герой может стоять
  // на любой клетке пола — проходимость определяется только разметкой, а не шириной прохода.
  public const double PLAYER_R = 9;
  public const double STAMINA_MAX = 100, STAMINA_REGEN = 22, DODGE_COST = 25, DODGE_TIME = 0.45, DODGE_SPEED = 300;
  // Флик вместо кувырка: мгновенный перенос на FLICK_DIST px (3 клетки по 32 px — короткий, чтобы не перелетать комнату).
  // FLICK_SHOW — сколько длится вспышка и след (герой в это время не управляется), FLICK_IFRAME — неуязвимость.
  public const double FLICK_DIST = 96, FLICK_SHOW = 0.12, FLICK_IFRAME = 0.2;
  public const double POTION_CD = 15, ULT_MAX = 100, REVIVE_TIME = 4;
  // Броня (серая шкала): поглощает урон раньше здоровья; восстанавливается, если ARMOR_DELAY с не получать ударов.
  public const double ARMOR_DELAY = 3, ARMOR_REGEN = 0.25;   // доля максимума в секунду

  public readonly GameData D;
  public ProfileData Profile;
  public NavGrid Nav;
  public string Kind;
  public LevelDef Level;
  public Rng Rng;
  public double Time;
  public List<GameEvent> Events = new List<GameEvent>();
  public List<Enemy> Enemies = new List<Enemy>();
  public List<Projectile> Projectiles = new List<Projectile>();
  public List<Hazard> Hazards = new List<Hazard>();
  public List<Loot> LootList = new List<Loot>();   // w.loot
  public List<Chest> Chests = new List<Chest>();
  public List<Portal> Portals = new List<Portal>();
  public List<Npc> Npcs = new List<Npc>();
  public List<Decoy> Decoys = new List<Decoy>();
  public List<TimerEntry> Timers = new List<TimerEntry>();
  public List<Prop> Props = new List<Prop>();
  public List<Turret> Turrets = new List<Turret>();
  public List<Mount> Mounts = new List<Mount>();
  public List<Breakable> Breakables = new List<Breakable>();
  public Dictionary<int, Breakable> BkGrid = new Dictionary<int, Breakable>();   // целые предметы по тайлу: ty * tw + tx
  public List<Decal> Decals = new List<Decal>();
  public double HitStop;         // хит-стоп: мир почти замирает на доли секунды
  public List<Bomb> Bombs = new List<Bomb>();
  public ModDef Mod;   // множители ступени сложности и режима
  public OMap<double> Bless = new OMap<double>(), BlessCount = new OMap<double>(), ElBonus = new OMap<double>();
  public double StaminaK = 1;
  // погода: множители скорости, ветер, обзор, ульта, урон врагов (SA.Modes.setWeather)
  public WxState Wx = new WxState();
  public Body InteractTarget;
  public bool Paused;
  public RunStats RunStats = new RunStats();
  public Hero Player;
  public List<Hero> Heroes;
  public Pet Pet;
  public FlowField FlowSmall, FlowBig;
  public double FlowTimer;
  public bool UseLatch;          // кнопка атаки сейчас работает как кнопка действия (routeUse)
  public OMap<bool> Revealed;    // открытые тайные комнаты по id; null — ещё ни одной

  // поля, которые в JS дописываются снаружи
  public string Mode, Weather, Tide, BaseLevelId;
  public double Tier, AffixRate, WeatherT, PetCollectR, LampT;
  public long? SeedUsed;
  public bool Hardened, RandomEl, AutoChoice, AwaitChoice;
  public Dungeon Dungeon;
  public AbyssState Abyss;
  public ArenaState Arena;
  public Action<Enemy> OnEnemyKilled;
  // Испытание недели (HpCap, NoPotions, AllDark, EnemySpeed, AffixCap), праздник (Season), тёмная комната (InDark) и кооператив (CoopHost)
  // ставят game.js и dungeon.js (часть E, Entities.E.cs); здесь их только читают — объявления в _PendingC.cs.

  static readonly GameInput None = new GameInput();
  static readonly GameInput Shocked = new GameInput();
  readonly double[] flowX = new double[8], flowY = new double[8];

  public World(WorldOpts opts) {
    D = opts.Data;
    Profile = opts.Profile;
    Nav = opts.Nav;
    Kind = opts.Kind;
    Level = opts.Level;
    Rng = new Rng(opts.Seed.HasValue && opts.Seed.Value != 0 ? opts.Seed.Value : (U.NowMs() & 0xffffff));
    Mod = opts.Mod ?? new ModDef();
    var sp = opts.Spawn ?? Nav.Start;
    Player = MakeHero(Profile.ActiveHero, sp[0], sp[1], false);
    Heroes = new List<Hero> { Player };
    Nav.ComputeReach(Player.X, Player.Y, PLAYER_R);
    if (opts.Party != null) foreach (var id in opts.Party) {
      var pt = Nav.RandomSpawn(Rng, sp[0], sp[1], 60, PLAYER_R, null, 0) ?? sp;
      Heroes.Add(MakeHero(id, pt[0], pt[1], true));
    }
    // в кооперативе питомцев нет (мир у хозяина и гостей строится одинаково из seed)
    Pet = !opts.Coop && !string.IsNullOrEmpty(Profile.ActivePet) && Profile.Pets[Profile.ActivePet] != null ? Pets.Make(this, Profile.ActivePet) : null;
    FlowSmall = new FlowField(Nav, 8);
    FlowBig = new FlowField(Nav, 15);
    FlowTimer = 0;
  }

  public void Emit(string type, GameEvent data = null) {
    var ev = data ?? new GameEvent();
    ev.Type = type;
    Events.Add(ev);
  }
  public void After(double delay, Action fn, string tag = null) { Timers.Add(new TimerEntry { T = delay, Fn = fn, Tag = tag }); }
  public void CancelTimers(string tag) { Timers = Timers.FindAll((t) => t.Tag != tag); }
  public int PartySize() { return Heroes.Count; }
  public List<Hero> AliveHeroes() { return Heroes.FindAll((h) => !h.Down); }

  // Ближайший живой герой (или приманка лиса) — цель для врагов.
  public Body TargetFor(Enemy e) {
    if (e.TauntT > 0 && Pet != null) return Pet;
    if (Decoys.Count > 0) return Decoys[0];
    Hero best = null; double bd = double.PositiveInfinity;
    for (int i = 0; i < Heroes.Count; i++) {
      var h = Heroes[i];
      if (h.Down) continue;
      double d = U.Dist2(e.X, e.Y, h.X, h.Y) * (h == Player ? 0.85 : 1);
      if (d < bd) { bd = d; best = h; }
    }
    return best ?? Player;
  }

  // (h.tal && h.tal.k) || 0
  static double TalOf(Hero h, string k) { return h.Tal != null ? U.Or(h.Tal[k], 0) : 0; }

  // ---------------- герои ----------------
  // lvl — уровень наёмника (0 — уровень героя из профиля).
  public Hero MakeHero(string heroId, double x, double y, bool companion, double lvl = 0) {
    var pr = Profile;
    var hero = D.Heroes[heroId];
    var st = ProfileService.HeroStats(pr, heroId, companion, lvl);
    var h = new Hero {
      Kind = "player", Id = heroId, IsCompanion = companion, Def = hero, Sprite = (companion ? null : ProfileService.HeroSkinSprite(pr, heroId)) ?? hero.Sprite, X = x, Y = y, R = PLAYER_R, H = 52, ReachOnly = true, Steer = true,
      Face = Math.PI / 2, Dir = "down", Moving = false, WalkT = 0,
      Hp = st.MaxHp, MaxHp = st.MaxHp, DefV = st.Def, DmgMul = st.DmgMul, Speed = st.Speed, Armor = st.Armor, MaxArmor = st.Armor, ArmorT = 0,
      Stamina = STAMINA_MAX, Iframe = 0, Dash = null,
      AtkTimer = 0, Combo = 0, ComboReset = 0, Target = null, LockTarget = null,
      Swing = 0, SwingDur = 0.24, SwingA = 0, SwingDir = 1, Shot = 0, Rush = 0,
      SkillId = companion ? hero.Special : ProfileService.ActiveSkillId(pr), SkillCd = 0, Ult = companion ? 40 : 0, UltId = ProfileService.UltOf(pr, heroId), UltCd = 0, UltGate = -9, PotionCd = 0,
      SwapT = 0, ChargeT = 0, CastT = 0, CastKind = null, ShieldHp = 0, ShieldT = 0, EludeGate = 0, WardGate = 0, ChainGate = 0, Leech = 0, CritBonus = 0,
      BaseDmg = st.DmgMul, BaseSpeed = st.Speed, Skin = companion ? null : ProfileService.HeroSkinFilter(pr, heroId), ElBonus = ElBonus,
      Potions = companion ? 2 : 0, BuffTime = 0, BuffMult = 1, DecoyBuff = 0, GuardTime = 0, GuardMult = 1, HurtT = 0,
      Down = false, ReviveT = 0,
    };
    h.Weapon = companion ? ProfileService.CompanionWeapon(heroId, Level != null ? Level.Floor : ProfileService.MaxFloorUnlocked(pr)) : ProfileService.WeaponStatsOf(pr);
    if (!companion) h.GearVis = GearVisualOf(pr);
    h.Tal = ProfileService.TalentFx(pr, heroId);   // таланты: крит, серия, слабость, броня, зелья, кувырок, навык, ульта
    return h;
  }
  // Наёмник на забег: союзник-герой под ИИ с уровнем данжа; идёт до конца забега (game.runCarry), опыт не копит.
  public bool AddMerc(string heroId, double lvl, double hpFrac = 0) {
    if (Heroes.Count >= 5 || Heroes.Exists((o) => o.Id == heroId)) return false;
    var p = Player;
    var pt = Nav.RandomSpawn(Rng, p.X, p.Y, 60, PLAYER_R, null, 0) ?? new[] { p.X, p.Y };
    var h = MakeHero(heroId, pt[0], pt[1], true, lvl);
    h.Merc = true; h.MercLvl = lvl;
    if (U.Truthy(hpFrac)) h.Hp = Math.Max(1, U.Round(h.MaxHp * hpFrac));
    Heroes.Add(h);
    Emit("fx", new GameEvent { Kind = "sparkle", X = h.X, Y = h.Y - 30, Color = "#ffd23f" });
    return true;
  }
  public void RefreshPlayerStats() { for (int i = 0; i < Heroes.Count; i++) RefreshHeroStats(Heroes[i]); }
  public void RefreshHeroStats(Hero h) {
    // герой гостя кооператива — со своими статами, талантами и ультой (прислал гость)
    var st = h.NetStats ?? ProfileService.HeroStats(Profile, h.Id, h.IsCompanion, h.MercLvl);
    double ratio = h.Hp / h.MaxHp;
    double cap = U.Truthy(HpCap) && !h.IsCompanion ? HpCap : 1;   // «Хрупкость» испытания недели
    h.MaxHp = U.Round(st.MaxHp * cap); h.Hp = h.Down ? 0 : Math.Max(1, U.Round(h.MaxHp * ratio));
    h.DefV = st.Def; h.BaseDmg = st.DmgMul; h.BaseSpeed = st.Speed;
    h.MaxArmor = st.Armor; h.Armor = Math.Min(h.Armor, st.Armor);   // у героя из MakeHero броня задана всегда (в JS undefined — только у чужих объектов)
    h.Tal = h.NetTal ?? ProfileService.TalentFx(Profile, h.Id);
    h.UltId = !string.IsNullOrEmpty(h.NetUlt) ? h.NetUlt : ProfileService.UltOf(Profile, h.Id);
    if (!h.IsCompanion) {
      h.Weapon = ProfileService.WeaponStatsOf(Profile);
      h.SkillId = ProfileService.ActiveSkillId(Profile);
      h.Skin = ProfileService.HeroSkinFilter(Profile, h.Id);
      h.Sprite = ProfileService.HeroSkinSprite(Profile, h.Id) ?? h.Def.Sprite;
      h.GearVis = GearVisualOf(Profile);
    }
    ApplyBlessTo(h);
  }
  // Благословения Бездны — на всю пати.
  public void ApplyBlessTo(Hero h) {
    var b = Bless;
    h.DmgMul = h.BaseDmg * (1 + U.Or(b["dmg"], 0));
    h.Speed = h.BaseSpeed * (1 + U.Or(b["speed"], 0));
    h.Leech = U.Or(b["leech"], 0); h.CritBonus = U.Or(b["crit"], 0) + TalOf(h, "crit");
  }
  public void ApplyBless() { for (int i = 0; i < Heroes.Count; i++) ApplyBlessTo(Heroes[i]); }

  // Что надето — для отрисовки на герое. Доспех и шлем больше не рисуются (поверх кадров героя смотрелись пририсованными):
  // защита видна только числом DEF и пластинами брони в блоке состояния (как world.js → gearVisual).
  static GearVisual GearVisualOf(ProfileData pr) { return null; }
  static string DirFromAngle(double a) {
    double c = U.Cos(a), s = U.Sin(a);
    return Math.Abs(c) > Math.Abs(s) * 1.05 ? (c > 0 ? "right" : "left") : (s > 0 ? "down" : "up");
  }

  public void UpdateHero(Hero h, double dt, GameInput inp) {
    if (h.Down) { UpdateDowned(h, dt); return; }
    if (h.Status.Shock > 0) inp = Shocked;   // шок от молнии: миг без движения и атак
    h.Iframe = Math.Max(0, h.Iframe - dt);
    h.HurtT = Math.Max(0, h.HurtT - dt);
    if (h.ArmorT > 0) h.ArmorT -= dt;
    else if (h.Armor < h.MaxArmor) h.Armor = Math.Min(h.MaxArmor, h.Armor + h.MaxArmor * ARMOR_REGEN * dt);
    h.SkillCd = Math.Max(0, h.SkillCd - dt);
    h.SetCd[0] = Math.Max(0, h.SetCd[0] - dt); h.SetCd[1] = Math.Max(0, h.SetCd[1] - dt);
    h.UltCd = Math.Max(0, h.UltCd - dt);
    h.CastT = Math.Max(0, h.CastT - dt);
    if (h.ShieldT > 0 && (h.ShieldT -= dt) <= 0) h.ShieldHp = 0;
    if (h.SwapT > 0 && (h.SwapT -= dt) <= 0) FinishSwap(h);
    h.PotionCd = Math.Max(0, h.PotionCd - dt);
    h.BuffTime = Math.Max(0, h.BuffTime - dt);
    h.GuardTime = Math.Max(0, h.GuardTime - dt);
    h.Rush = Math.Max(0, h.Rush - dt);
    if (h.HasteT > 0) h.HasteT -= dt;
    h.Swing = Math.Max(0, h.Swing - dt);
    h.Shot = Math.Max(0, h.Shot - dt);
    if (h.Atk != null && (h.Atk.T += dt) > h.Atk.Dur) h.Atk = null;
    h.AtkTimer -= dt * (h.Rush > 0 ? 1.8 : 1);
    h.ComboReset -= dt; if (h.ComboReset <= 0) h.Combo = 0;
    if (h.Dash == null) h.Stamina = Math.Min(STAMINA_MAX, h.Stamina + STAMINA_REGEN * StaminaK * dt);
    double slow = h.Status.Slow > 0 ? 0.45 : 1;
    if (h.Status.Slow > 0) h.Status.Slow -= dt;
    // горение и яд — урон по тикам (не добивают ниже 1 HP); проклятие — в DamageHero
    var st = h.Status;
    if (st.Burn > 0) st.Burn -= dt;
    if (st.Poison > 0) st.Poison -= dt;
    if (st.Curse > 0) st.Curse -= dt;
    if (st.Shock > 0) st.Shock -= dt;
    if (st.ShockImm > 0) st.ShockImm -= dt;
    if ((st.Burn > 0 || st.Poison > 0) && (h.DotT = h.DotT + dt) >= 0.5) {
      h.DotT = 0;
      double v = Math.Max(1, U.Round(h.MaxHp * ((st.Burn > 0 ? 0.012 : 0) + (st.Poison > 0 ? 0.008 : 0))));
      if (h.Hp > v + 1) { h.Hp -= v; if (!h.IsCompanion) Emit("dmg", new GameEvent { X = h.X, Y = h.Y - h.H, V = v, Color = st.Burn > 0 ? "#ff9a4a" : "#9be22d", Small = true }); }
    }
    // ульта копится сама: в бою быстрее, между комнатами медленнее (systems.json ult)
    if (Kind == "dungeon") { var UL = D.Sys.Ult; h.Ult = Math.Min(ULT_MAX, h.Ult + dt * (InCombat() ? UL.Passive : UL.PassiveIdle) * Wx.Ult); }

    // рывок (кувырок-уклонение или навык)
    if (h.Dash != null) {
      var d = h.Dash;
      d.T -= dt; d.Age = d.Age + dt;
      Nav.Move(h, d.Vx * dt, d.Vy * dt);
      if (d.OnTick != null) d.OnTick(dt);
      if (d.T <= 0) { var end = d.OnEnd; h.Dash = null; if (end != null) end(); }
      h.Moving = true; h.WalkT += dt * 2;
      return;
    }

    double mx = inp.MoveX, my = inp.MoveY;
    double ml = U.Hypot(mx, my);
    if (ml > 1) { mx /= ml; my /= ml; }
    h.Moving = ml > 0.12;
    double dvx = 0, dvy = 0;
    if (h.Moving) {
      // ветер: по ветру быстрее, против — медленнее
      double wind = U.Truthy(Wx.Wind) ? 1 + (mx / Math.Max(1, ml) * U.Cos(Wx.WindA) + my / Math.Max(1, ml) * U.Sin(Wx.WindA)) * Wx.Wind / 550 : 1;
      double haste = h.HasteT > 0 ? h.HasteK : 1;
      double sp = h.Speed * slow * haste * Wx.Speed * wind * (h.Swing > 0 || h.Shot > 0 || h.ChargeT > 0 ? 0.8 : 1) * (h.Carry ? 0.65 : 1) * (h.Mount != null ? h.Mount.Def.Speed : 1);
      dvx = mx * sp; dvy = my * sp;
      h.WalkT += dt * Math.Min(1, ml) * Math.Sqrt(h.Speed / 120);   // каденс шага растёт медленнее скорости
      if (h.Swing <= 0 && h.Shot <= 0) h.Face = U.Atan2(my, mx);
    }
    // лёд: скорость меняется плавно — герой разгоняется, скользит и катится после отпускания
    if (!(h.Mount != null && h.Mount.Def.Hover) && Env.GroundAt(Nav, h.X, h.Y) == ProcGen.G_ICE) {
      double k = 1 - U.Exp(-2.4 * dt);
      h.Ivx = h.Ivx + (dvx - h.Ivx) * k; h.Ivy = h.Ivy + (dvy - h.Ivy) * k;
      if (Math.Abs(h.Ivx) + Math.Abs(h.Ivy) > 2) Nav.Move(h, h.Ivx * dt, h.Ivy * dt);
    } else {
      h.Ivx = dvx; h.Ivy = dvy;
      if (h.Moving) Nav.Move(h, dvx * dt, dvy * dt);
    }

    PickTarget(h, inp);
    // ручной прицел игрока: мышь в мире или направление, в которое тянут кнопку атаки
    h.AimA = null;
    if (!h.IsCompanion || h.Remote) {
      if (inp.AimDir != null) h.AimA = U.Atan2(inp.AimDir[1], inp.AimDir[0]);
      else if (ManualAim() && inp.AimX.HasValue) h.AimA = U.AngTo(h.X, h.Y - 16, inp.AimX.Value, inp.AimY.HasValue ? inp.AimY.Value : double.NaN);
    }
    if (h.AimA.HasValue && (h.Swing > 0 || h.Shot > 0 || h.ChargeT > 0 || !h.Moving)) h.Face = h.AimA.Value;
    else if (h.Target != null && (h.Swing > 0 || h.Shot > 0)) h.Face = U.AngTo(h.X, h.Y, h.Target.X, h.Target.Y);
    h.Dir = DirFromAngle(h.Face);

    if (inp.Dodge && h.Mount != null) { Dismount(h, false); return; }   // верхом скачок — спешиться
    // уклонение — флик: мгновенный перенос по направлению джойстика (без него — куда смотрит герой).
    // Перенос идёт тем же Nav.Move, что и ходьба: сквозь стены и закрытые двери комнат не проходит, вдоль стены скользит.
    double dodgeCost = DODGE_COST * (1 - TalOf(h, "dodge"));   // талант «Ловкость»
    if (inp.Dodge && h.Stamina >= dodgeCost && !h.Carry) {
      h.Stamina -= dodgeCost;
      double a = h.Moving ? U.Atan2(my, mx) : h.Face;
      double dist = FLICK_DIST, x0 = h.X, y0 = h.Y;
      Emit("fx", new GameEvent { Kind = "poof", X = x0, Y = y0 - 18, Color = "#cfe8ff" });
      Nav.Move(h, U.Cos(a) * dist, U.Sin(a) * dist);
      h.Dash = new DashState { Vx = 0, Vy = 0, T = FLICK_SHOW, Dur = FLICK_SHOW, Roll = true, Flick = true, X0 = x0, Y0 = y0, A = a };
      h.Iframe = Math.Max(h.Iframe, FLICK_IFRAME);
      if (h.ChargeT > 0 && !h.IsCompanion) Emit("sfx", new GameEvent { Name = "chargeStop" });
      h.Swing = 0; h.Shot = 0; h.ChargeT = 0; h.Atk = null;
      if (!h.IsCompanion) Emit("sfx", new GameEvent { Name = "dodge" });
      Emit("fx", new GameEvent { Kind = "dust", X = h.X, Y = h.Y });
      return;
    }

    double reach = AttackReach(h);
    bool auto = (h.Remote ? inp.Auto : h.IsCompanion || (Profile.Settings.AutoAttack && !ManualAim())) && h.Target != null && TargetInReach(h, h.Target, reach);
    if (inp.Swap && !h.IsCompanion && Kind == "dungeon") StartSwap(h);
    if (h.SwapT <= 0 && Kind == "dungeon") {
      bool want = inp.Attack || auto;
      if (h.Weapon.Mode == "charge") UpdateCharge(h, dt, want);
      else if (want && h.AtkTimer <= 0) DoAttack(h);
      if (inp.Skill) UseSkill(h);
      if (inp.Ult) UseUlt(h);
    }
    if (inp.Potion) UsePotion(h);
  }

  // Упавший герой: союзник рядом поднимает за 4 с (прерывается уроном по поднимающему).
  public void UpdateDowned(Hero h, double dt) {
    Hero reviver = null;
    foreach (var o in Heroes) if (o != h && !o.Down && U.Dist(o.X, o.Y, h.X, h.Y) < 38) { reviver = o; break; }
    if (reviver != null && reviver.HurtT <= 0) h.ReviveT += dt; else h.ReviveT = Math.Max(0, h.ReviveT - dt * 2);
    if (h.ReviveT >= REVIVE_TIME) ReviveHero(h, 0.4);
  }
  public void ReviveHero(Hero h, double frac) {
    h.Down = false; h.ReviveT = 0; h.Hp = U.Round(h.MaxHp * frac); h.Iframe = 1.5;
    Emit("fx", new GameEvent { Kind = "heal", X = h.X, Y = h.Y - 20 });
    Emit("msg", new GameEvent { Text = (h.IsCompanion ? h.Def.Name : T("Вы")) + T(" снова в бою!") });
    Emit("sfx", new GameEvent { Name = "potion" });
  }
  // После зачистки комнаты все упавшие встают.
  public void EndFight() { for (int i = 0; i < Heroes.Count; i++) if (Heroes[i].Down) ReviveHero(Heroes[i], 0.3); }

  public bool InCombat() {
    for (int i = 0; i < Enemies.Count; i++) { var e = Enemies[i]; if (!e.Dead && e.SpawnT == 0) return true; }
    return false;
  }

  public double AttackReach(Hero h) {
    var w = h.Weapon;
    return w.Cls.Kind == "melee" ? w.Cls.Range + 8 : w.Cls.Range;
  }
  public bool TargetInReach(Hero h, Enemy t, double reach) {
    return U.Dist(h.X, h.Y, t.X, t.Y) <= reach + t.R && (h.Weapon.Cls.Kind == "melee" || Nav.Los(h.X, h.Y, t.X, t.Y));
  }
  public void PickTarget(Hero h, GameInput inp) {
    if (inp.ClickX.HasValue) {
      Enemy pick = null; double pd = 50 * 50;
      for (int i = 0; i < Enemies.Count; i++) {
        var e = Enemies[i];
        if (e.Dead || e.SpawnT != 0 || e.DecoyOf != null) continue;
        double d = U.Dist2(e.X, e.Y - e.H * 0.4, inp.ClickX.Value, inp.ClickY.HasValue ? inp.ClickY.Value : double.NaN);
        if (d < pd) { pd = d; pick = e; }
      }
      h.LockTarget = pick;
    }
    if (h.LockTarget != null && (h.LockTarget.Dead || U.Dist(h.X, h.Y, h.LockTarget.X, h.LockTarget.Y) > 380)) h.LockTarget = null;
    if (h.LockTarget != null) { h.Target = h.LockTarget; return; }
    double acquire = Math.Max(AttackReach(h) + 70, 170);
    if (U.Truthy(Wx.Vision)) acquire = Math.Min(acquire, Wx.Vision);   // туман и пепельная буря: дальних врагов не видно
    if (InDark) acquire = Math.Min(acquire, 170);   // в тёмной комнате цель — только в круге света
    Enemy best = null; double bd = acquire * acquire;
    for (int i = 0; i < Enemies.Count; i++) {
      var e = Enemies[i];
      if (e.Dead || e.SpawnT != 0 || e.Hidden) continue;
      double d = U.Dist2(h.X, h.Y, e.X, e.Y);
      if (d < bd && (d < 70 * 70 || Nav.Los(h.X, h.Y, e.X, e.Y))) { bd = d; best = e; }
    }
    h.Target = best;
  }

  // Вид атаки для анимации, следа оружия и звука: у каждого класса и режима — свой рисунок движения.
  //  slash/spin — меч, flurry/spin — кинжалы, smash/heavy — булава и молот, stab/longstab — копьё,
  //  throw — метание, fan/burst/shoot — лук, cast/flick — посох и жезл; заряженные: wave, ground, overhead, javelin, pierce, orb.
  static readonly Dictionary<string, double> ATK = new Dictionary<string, double> {
    { "slash", 0.24 }, { "spin", 0.36 }, { "flurry", 0.16 }, { "smash", 0.3 }, { "heavy", 0.42 }, { "stab", 0.2 }, { "longstab", 0.28 }, { "thrust", 0.26 }, { "throw", 0.26 },
    { "fan", 0.26 }, { "burst", 0.36 }, { "shoot", 0.26 }, { "cast", 0.3 }, { "flick", 0.2 }, { "wave", 0.32 }, { "ground", 0.46 }, { "overhead", 0.46 }, { "javelin", 0.34 }, { "pierce", 0.3 }, { "orb", 0.36 },
  };
  public string AttackKind(Hero h, bool last, bool charged) {
    var w = h.Weapon; string cls = w.ClsId;
    if (charged) {
      switch (w.Charged) {
        case "wave": return "wave";
        case "ground": return "ground";
        case "slam": return "overhead";
        case "throw": return "javelin";
        case "pierce": return "pierce";
        case "orb": return "orb";
        default: return "heavy";
      }
    }
    if (w.Mode == "fan3") return w.Thrown ? "throw" : "fan";
    if (w.Mode == "burst3") return "burst";
    if (w.Mode == "lunge") return last ? "longstab" : "thrust";
    switch (cls) {
      case "sword": return last ? "spin" : "slash";
      case "dagger": return last ? "spin" : "flurry";
      case "mace": case "hammer": return last ? "heavy" : "smash";
      case "spear": return last ? "longstab" : "stab";
      case "bow": case "crossbow": return "shoot";
      case "staff": return last ? "orb" : "cast";
      case "tome": return "cast";
      case "wand": return "flick";
      case "axe": return last ? "heavy" : "smash";
      case "scythe": return last ? "spin" : "slash";
      case "katana": return last ? "spin" : "slash";
      case "fists": return last ? "smash" : "flurry";
      case "whip": return last ? "longstab" : "stab";
      case "chakram": return "throw";
    }
    return "slash";
  }
  // Запуск анимации атаки: h.Atk читают анимация (поза, клип, след) и рендер эффектов.
  // big, charge, full — объект extra из JS (без него все три — «нет»).
  public void StartAtk(Hero h, string kind, double a, bool big = false, double charge = 0, bool full = false) {
    double dur; if (!ATK.TryGetValue(kind, out dur)) dur = 0.26;
    h.Atk = new AtkState { Kind = kind, T = 0, Dur = dur, A = a, Dir = U.Or(h.SwingDir, 1), El = h.Weapon.El, Big = big, Charge = charge, Full = full };
    h.AtkSeq = h.AtkSeq + 1;
    Emit("fx", new GameEvent { Kind = "atk", Style = kind, Src = h, X = h.X, Y = h.Y, A = a, Dur = dur, Color = D.Elements[h.Weapon.El].Color, Range = AttackReach(h), Dir = h.Atk.Dir, El = h.Weapon.El, Big = big, Charge = charge, Full = full });
    if (!h.IsCompanion) { Emit("sfx", new GameEvent { Name = "atk_" + kind }); Emit("sfx", new GameEvent { Name = "el_" + h.Weapon.El }); }
  }

  // Куда бьёт герой: ручной прицел (мышь / перетаскивание кнопки атаки), иначе выбранная цель, иначе взгляд.
  public double AimAngle(Hero h) {
    if (h.AimA.HasValue) return h.AimA.Value;
    return h.Target != null ? U.AngTo(h.X, h.Y, h.Target.X, h.Target.Y) : h.Face;
  }
  // Ручное прицеливание: включено в настройках (по умолчанию — на ПК с мышью).
  public bool ManualAim() {
    var ex = Profile.Settings.Extra;
    if (ex == null) return false;
    var v = ex["aimMode"];
    return v != null && v.Type == Newtonsoft.Json.Linq.JTokenType.String && (string)v == "manual";
  }

  // Автоатака героя: рисунок (серия ударов) — от героя, форма/дальность/стихия — от оружия.
  // charge: 0..1 — заряд удержания (только у оружия с режимом "charge").
  public void DoAttack(Hero h, double? charge = null) {
    var w = h.Weapon; var A = h.Def.Auto;
    int idx = h.Combo % A.Hits.Count;
    bool last = idx == A.Hits.Count - 1;
    double mult = A.Hits[idx] * (last && h.Tal != null && U.Truthy(h.Tal["combo"]) ? 1 + h.Tal["combo"] : 1);   // талант «Завершающий удар»
    h.Combo++; h.ComboReset = 1.6;
    h.AtkTimer = A.Interval * w.Cls.SpeedMul * U.Or(w.SpeedK, 1);
    double a = AimAngle(h);
    h.Face = a; h.SwingA = a;
    bool third = h.Combo % 3 == 0, melee = w.Cls.Kind == "melee";
    bool charged = charge.HasValue && charge.Value >= 0.35;
    Action swing = () => { h.SwingDur = Math.Min(0.32, h.AtkTimer * 0.6); h.Swing = h.SwingDur; h.SwingDir = idx % 2 != 0 ? -1 : 1; };
    h.SwingDir = idx % 2 != 0 ? -1 : 1;
    StartAtk(h, AttackKind(h, last, charged), a, last, charged ? charge.Value : 0, charged && charge.Value >= 0.99);
    if (charged) {
      ChargedAttack(h, a, mult, charge.Value, swing);
      if (last) AutoFinisher(h, a, mult);
      return;
    }
    switch (w.Mode) {
      case "fan3": {
        if (melee) swing(); else h.Shot = 0.28;
        double range = w.Thrown ? 170 : 0;
        string kind = w.Thrown ? "dagger" : null;
        for (int i = -1; i <= 1; i++) HeroShot(h, a + i * 0.26, mult * 0.5, new ShotOpts { Wh = true, Range = range, ShotKind = kind });
        break;
      }
      case "burst3":
        h.Shot = 0.28;
        for (int i = 0; i < 3; i++) After(i * 0.11, () => {
          if (h.Down) return;
          double aa = h.Target != null && !h.Target.Dead ? U.AngTo(h.X, h.Y, h.Target.X, h.Target.Y) : a;
          HeroShot(h, aa, mult * 0.42, new ShotOpts { Wh = true });
        });
        break;
      case "lunge": {
        swing();
        double len = w.Cls.Range + 24;
        var shape = Shape.Line(h.X, h.Y, a, len, 30);
        Emit("fx", new GameEvent { Kind = "trail", X = h.X, Y = h.Y, A = a, Len = len, Color = D.Elements[w.El].Color });
        var list = Enemies;
        for (int i = 0; i < list.Count; i++) {
          var e = list[i];
          if (!e.Dead && e.SpawnT == 0 && Combat.InShape(shape, e.X, e.Y, e.R)) HitEnemy(e, mult, new HitOpts { Big = last, Wh = true, Third = third }, h);
        }
        Nav.Move(h, U.Cos(a) * 14, U.Sin(a) * 14);
        break;
      }
      default:
        if (melee) { swing(); MeleeArc(h, a, w.Cls.Range + 8, U.Deg(w.Cls.Arc), mult, new HitOpts { Big = last, Wh = true, Third = third }); }
        else if (w.ClsId == "staff") StaffVolley(h, a, mult, last);
        else { h.Shot = 0.28; HeroShot(h, a, mult, new ShotOpts { Pierce = last && A.Last == "pierce" ? 2 : 0, Wh = true }); }
        break;
    }
    // благословение «Россыпь»: дополнительные снаряды у дальних атак
    if (!melee && U.Truthy(Bless["proj"])) for (int i = 1; i <= Bless["proj"]; i++) HeroShot(h, a + (i % 2 != 0 ? 1 : -1) * 0.34 * Math.Ceiling(i / 2.0), mult * 0.4, new ShotOpts { Wh = true });
    if (melee && last && U.Truthy(w.Props.Explode)) {
      Emit("fx", new GameEvent { Kind = "nova", X = h.X + U.Cos(a) * 30, Y = h.Y + U.Sin(a) * 30, R = 56, Color = D.Elements[w.El].Color });
      foreach (var e in EnemiesIn(h.X + U.Cos(a) * 30, h.Y + U.Sin(a) * 30, 56)) HitEnemy(e, mult * w.Props.Explode, new HitOpts { IgnoreFront = true }, h);
    }
    if (last) AutoFinisher(h, a, mult);
  }

  // Удержание атаки копит заряд; отпускание или полный заряд — удар.
  public void UpdateCharge(Hero h, double dt, bool want) {
    if (h.AtkTimer > 0) { h.ChargeT = 0; return; }
    double T_ = D.Sys.ChargeTime;
    if (want) {
      if (h.ChargeT == 0 && !h.IsCompanion) Emit("sfx", new GameEvent { Name = "chargeStart" });
      h.ChargeT += dt;
      if (h.ChargeT >= T_) { h.ChargeT = 0; if (!h.IsCompanion) Emit("sfx", new GameEvent { Name = "chargeFull" }); DoAttack(h, 1); }
    } else if (h.ChargeT > 0) {
      double f = h.ChargeT / T_;
      h.ChargeT = 0;
      if (!h.IsCompanion) Emit("sfx", new GameEvent { Name = "chargeStop" });
      DoAttack(h, f);
    }
  }
  public void ChargedAttack(Hero h, double a, double mult, double f, Action swing) {
    var w = h.Weapon;
    double K = 0.6 + 1.6 * f;
    bool full = f >= 0.99;
    string col = D.Elements[w.El].Color;
    switch (w.Charged) {
      case "wave": swing(); HeroShot(h, a, mult * K, new ShotOpts { Pierce = 99, R = 16, Speed = 300, Range = 240, ShotKind = "crescent", Color = col, Ghost = true, Splash = 0, Wh = true }); break;
      case "ground":
        swing(); Emit("fx", new GameEvent { Kind = "quake", X = h.X, Y = h.Y, R = 84, Color = col }); Emit("shake", new GameEvent { Power = 3 + (full ? 3 : 0) });
        foreach (var e in EnemiesIn(h.X, h.Y, 84)) HitEnemy(e, mult * K, new HitOpts { IgnoreFront = true, Stun = full ? 0.5 : 0, Wh = true }, h);
        break;
      case "throw": h.Shot = 0.3; HeroShot(h, a, mult * K, new ShotOpts { Pierce = 3, R = 7, Speed = 420, Range = 280, ShotKind = "javelin", Color = col, Splash = 0, Wh = true, Icon = w.Id }); break;
      case "slam":
        swing(); Emit("shake", new GameEvent { Power = full ? 6 : 3 });
        Emit("fx", new GameEvent { Kind = "quake", X = h.X + U.Cos(a) * 34, Y = h.Y + U.Sin(a) * 34, R = full ? 70 : 50, Color = col });
        MeleeArc(h, a, w.Cls.Range + 14, U.Deg(170), mult * (full ? 3 : K), new HitOpts { Big = true, Stun = full ? 0.8 : 0, Wh = true });
        break;
      case "pierce": h.Shot = 0.3; HeroShot(h, a, mult * K, new ShotOpts { Pierce = 3, R = 7, Speed = 520, Range = w.Cls.Range * 1.2, ShotKind = "arrow2", Splash = 0, Wh = true }); break;
      case "orb": h.Shot = 0.3; HeroShot(h, a, mult * K, new ShotOpts { R = 11, Splash = 0, Speed = 270, ShotKind = "sorb", Color = col, Wh = true, Homing = 1, Turn = 1.6, Burst = new BurstDef { R = 64 + 26 * f, Shards = full ? 10 : 7, K = 0.8 } }); break;
      default: swing(); break;
    }
  }

  // Смена комплекта занимает 1 с и не прерывается попаданием; перезарядка неактивного комплекта идёт дальше.
  public void StartSwap(Hero h) {
    if (h.SwapT > 0) return;
    var pr = Profile; int other = 1 - pr.ActiveSet;
    if (string.IsNullOrEmpty(pr.Sets[other].Weapon)) { Emit("msg", new GameEvent { Text = T("Второе оружие ещё не подобрано — возьмите его в данже") }); return; }
    h.SwapT = D.Sys.SwapTime; h.ChargeT = 0;
    Emit("sfx", new GameEvent { Name = "pick" });
  }
  public void FinishSwap(Hero h) {
    var pr = Profile; int old = pr.ActiveSet, next = 1 - old;
    h.SetCd[old] = h.SkillCd;
    if (!ProfileService.SetActiveSet(pr, next)) return;
    h.SkillCd = h.SetCd[next];
    h.Weapon = ProfileService.WeaponStatsOf(pr);
    string sid = pr.Sets[next].Skill, issue = !string.IsNullOrEmpty(sid) ? ProfileService.SkillIssue(pr, sid, next) : null;
    h.SkillId = ProfileService.ActiveSkillId(pr);
    Emit("msg", new GameEvent { Text = T("Оружие: ") + h.Weapon.Def.Name + (!string.IsNullOrEmpty(issue) ? " · " + issue + T(", навык заменён запасным") : "") });
    Emit("fx", new GameEvent { Kind = "sparkle", X = h.X, Y = h.Y - 20, Color = D.Elements[h.Weapon.El].Color });
  }

  // Особый эффект последнего удара серии — свой у каждого героя.
  public void AutoFinisher(Hero h, double a, double mult) {
    var A = h.Def.Auto;
    var ce = D.Elements[!string.IsNullOrEmpty(A.El) ? A.El : h.Weapon.El];
    string col = ce != null ? ce.Color : "#fff";
    switch (A.Last) {
      case "split3":
        for (int i = -1; i <= 1; i++) HeroShot(h, a + i * 0.3, mult * 0.6, new ShotOpts { Range = Math.Max(h.Weapon.Cls.Range, 170), Color = "#ff8ad8", ShotKind = "foxfire", Speed = 300 });
        break;
      case "shockwave": {
        Emit("fx", new GameEvent { Kind = "nova", X = h.X, Y = h.Y, R = 70, Color = col });
        var list = Enemies;
        for (int i = 0; i < list.Count; i++) {
          var e = list[i];
          if (!e.Dead && e.SpawnT == 0 && U.Dist(h.X, h.Y, e.X, e.Y) < 70 + e.R) HitEnemy(e, mult * 0.5, new HitOpts { IgnoreFront = true }, h);
        }
        break;
      }
      case "lunge":
        DashTo(h, a, 46, 420, false);
        break;
      case "slowBolt": case "curseBolt": case "toxinBolt":
        HeroShot(h, a, mult * 0.5, new ShotOpts { Color = col, ShotKind = "orb", Speed = 260, Range = 200, El = A.El, Slow = A.Last == "slowBolt" ? 1.5 : 0 });
        break;
      case "shieldBash":
        h.GuardTime = 1.2; h.GuardMult = 0.6;
        break;
      case "wave":
        HeroShot(h, a, mult * 0.7, new ShotOpts { Color = "#3fa9ff", ShotKind = "crescent", Speed = 240, Range = 200, R = 14, Pierce = 9, Ghost = true, El = "water" });
        break;
    }
  }

  // Посох: обычный удар — два самонаводящихся заряда подряд (второй целится заново), последний в серии —
  // стихийная сфера: взрывается по площади, разлетается осколками и даёт эффект стихии (BurstOrb),
  // даже если не попала во врага (в конце полёта или о стену).
  public void StaffVolley(Hero h, double a, double mult, bool last) {
    h.Shot = 0.28;
    if (last) { HeroShot(h, a, mult * 1.2, new ShotOpts { ShotKind = "sorb", R = 9, Speed = 290, Homing = 1, Turn = 2.2, Splash = 0, Burst = new BurstDef { R = 62, Shards = 6, K = 0.7 }, Wh = true }); return; }
    for (int n = 0; n < 2; n++) {
      int i = n;
      After(i * 0.1, () => {
        if (h.Down) return;
        var t = h.Target != null && !h.Target.Dead ? h.Target : null;
        double aa = t != null ? U.AngTo(h.X, h.Y - 16, t.X, t.Y - t.H * 0.4) : a;
        HeroShot(h, aa + (i != 0 ? 0.07 : -0.07), mult * 0.62, new ShotOpts { ShotKind = "mbolt", R = 6, Speed = 340, Homing = 1, Turn = 3.2, Wh = true });
      });
    }
  }
  // Взрыв стихийной сферы в точке (x, y) — на уровне ног; skip — враг, уже получивший прямое попадание.
  public void BurstOrb(Projectile pr, double x, double y, Enemy skip = null) {
    var B = pr.Burst; var h = pr.Src; string el = pr.El, col = pr.Color; double R = B.R;
    pr.Burst = null;
    Emit("fx", new GameEvent { Kind = "nova", X = x, Y = y, R = R, Color = col });
    Emit("fx", new GameEvent { Kind = "hit", X = x, Y = y - 10, A = 0, Color = col, Big = true, El = el });
    Emit("sfx", new GameEvent { Name = "burst" });
    Emit("shake", new GameEvent { Power = 2 });
    var near = EnemiesIn(x, y, R);
    foreach (var e in near) if (e != skip) HitEnemy(e, pr.Mult * B.K, new HitOpts { El = el, NoUlt = true }, h);
    BreakIn(x, y, R * 0.8);
    // осколки во все стороны
    for (int i = 0; i < B.Shards; i++) {
      double a = (i + 0.5) / B.Shards * U.TAU + pr.A, sp = 300;
      var hs = new HashSet<object>(); if (skip != null) hs.Add(skip);
      Projectiles.Add(new Projectile { Owner = "player", Src = h, X = x, Y = y - 16, Vx = U.Cos(a) * sp, Vy = U.Sin(a) * sp, R = 4, Life = 0.36, Mult = pr.Mult * 0.3, Pierce = 0,
        HitSet = hs, El = el, Color = col, ProjKind = "shard", Splash = 0, Homing = 0, Ghost = true, Slow = 0, Curse = 0, A = a, Wh = false, Ric = 0, Born = Time });
    }
    // эффект стихии
    switch (el) {
      case "fire": case "dragon": case "demonic":   // горящая земля
        AddHazard(new Hazard { Owner = "player", Src = h, Shape = Shape.Circle(x, y, R * 0.7), T = 0, Active = 2.5, Persist = true, Tick = 0.5, TickT = 0.25, Mult = pr.Mult * 0.15, Color = "fire" });
        break;
      case "lightning": {   // цепная молния по трём ближайшим
        double px = x, py = y - 12; int n = 3;
        var list = U.StableSort(Enemies.FindAll((o) => !o.Dead && o.SpawnT == 0 && U.Dist(o.X, o.Y, x, y) < 170), (m, q) => U.Cmp(U.Dist2(m.X, m.Y, x, y), U.Dist2(q.X, q.Y, x, y)));
        foreach (var o in list) {
          if (n-- <= 0) break;
          Emit("fx", new GameEvent { Kind = "bolt", X1 = px, Y1 = py, X2 = o.X, Y2 = o.Y - o.H * 0.4 });
          HitEnemy(o, pr.Mult * 0.45, new HitOpts { El = "lightning", NoUlt = true }, h);
          px = o.X; py = o.Y - o.H * 0.4;
        }
        break;
      }
      case "water":   // волна замедляет всех в круге
        foreach (var e in near) if (!e.IsBoss && !e.Dead) { e.Status.Slow = 1.6; e.Status.SlowPct = 0.5; }
        break;
      case "nature": case "toxin":   // цепкие заросли: замедляют и жалят
        AddHazard(new Hazard { Owner = "player", Src = h, Shape = Shape.Circle(x, y, R * 0.8), T = 0, Active = 2.5, Persist = true, Tick = 0.5, TickT = 0.25, Slow = 1, Mult = pr.Mult * 0.08, Color = "green" });
        break;
      case "dark": case "curse":   // воронка: стягивает врагов к центру и проклинает
        foreach (var e in EnemiesIn(x, y, R * 1.5)) {
          if (!e.IsBoss) { double d = U.Dist(e.X, e.Y, x, y), a = U.AngTo(e.X, e.Y, x, y); Nav.Move(e, U.Cos(a) * Math.Min(28, d), U.Sin(a) * Math.Min(28, d)); }
          e.Status.Curse = 6; e.Status.CurseStacks = Math.Min(3, e.Status.CurseStacks + 1);
        }
        Emit("fx", new GameEvent { Kind = "nova", X = x, Y = y, R = R * 1.5, Color = col, Small = true });
        break;
      case "light": case "angelic": case "fey":   // ослепляющая вспышка и немного лечения
        foreach (var e in near) if (!e.IsBoss && !e.Dead) e.Status.Stun = Math.Max(e.Status.Stun, 0.45);
        if (h != null && !h.Down) { h.Hp = Math.Min(h.MaxHp, h.Hp + h.MaxHp * 0.03); Emit("fx", new GameEvent { Kind = "heal", X = h.X, Y = h.Y - 20 }); }
        break;
    }
  }

  public int MeleeArc(Hero h, double a, double range, double width, double mult, HitOpts opts) {
    var shape = Shape.Cone(h.X, h.Y - 4, range, a, width);
    if (!(h.Atk != null && h.Atk.T == 0)) Emit("fx", new GameEvent { Kind = "slash", X = h.X, Y = h.Y - 16, A = a, R = range, W = width, Color = D.Elements[h.Weapon.El].Color, Big = opts != null && opts.Big, Dir = h.SwingDir });
    int hit = 0;
    var list = Enemies;
    for (int i = 0; i < list.Count; i++) {
      var e = list[i];
      if (e.Dead || e.SpawnT != 0) continue;
      if (Combat.InShape(shape, e.X, e.Y, e.R)) { HitEnemy(e, mult, opts, h); hit++; }
    }
    var bl = Breakables;
    for (int i = 0; i < bl.Count; i++) { var b = bl[i]; if (!b.Dead && Combat.InShape(shape, b.X, b.Y, 10)) HitBreakable(b, opts != null && opts.Big ? 2 : 1, h.Weapon != null ? h.Weapon.El : null); }
    return hit;
  }

  public void HeroShot(Hero h, double a, double mult, ShotOpts o = null) {
    o = o ?? new ShotOpts();
    var w = h.Weapon;
    double speed = U.Truthy(o.Speed) ? o.Speed : U.Truthy(w.Cls.ProjSpeed) ? w.Cls.ProjSpeed : 320;
    bool noKind = string.IsNullOrEmpty(o.ShotKind);
    var pr = new Projectile {
      Owner = "player", Src = h, X = h.X + U.Cos(a) * 12, Y = h.Y - 16 + U.Sin(a) * 12, Vx = U.Cos(a) * speed, Vy = U.Sin(a) * speed,
      R = U.Or(o.R, 5), Life = U.Or(o.Range, w.Cls.Range) / speed, Mult = mult, Pierce = U.Or(o.Pierce, 0), HitSet = new HashSet<object>(),
      El = !string.IsNullOrEmpty(o.El) ? o.El : w.El, Color = !string.IsNullOrEmpty(o.Color) ? o.Color : D.Elements[w.El].Color, ProjKind = !noKind ? o.ShotKind : w.ClsId,
      Splash = o.Splash.HasValue ? o.Splash.Value : U.Or(w.Cls.Splash, 0),
      Homing = U.Truthy(o.Homing) ? o.Homing : (w.Props != null && U.Truthy(w.Props.Homing)) ? w.Props.Homing : 0, Ghost = o.Ghost, Slow = U.Or(o.Slow, 0), Curse = U.Or(o.Curse, 0), A = a,
      Wh = o.Wh, Ric = o.Wh && w.Props != null ? U.Or(w.Props.Ricochet, 0) : 0, Icon = !string.IsNullOrEmpty(o.Icon) ? o.Icon : (o.ShotKind == "dagger" ? w.Id : null), Born = Time,
      Turn = U.Or(o.Turn, 0), Burst = o.Burst,
    };
    Projectiles.Add(pr);
    // чакрам летит и возвращается к герою, разрезая всех на пути; гримуар — самонаводящиеся заряды
    if (w.Cls.Returns && noKind) { pr.Ret = new ReturnState { T = pr.Life * 0.5, H = h }; pr.Life *= 2.2; pr.Pierce = 99; pr.Icon = w.Id; pr.ProjKind = "chakram"; }
    if (w.Cls.Homing && noKind && !U.Truthy(pr.Homing)) pr.Homing = 1;
  }

  public void HitEnemy(Enemy e, double mult, HitOpts opts, Hero h = null) {
    h = h ?? Player;
    if (e.Dead || e.SpawnT != 0 || e.Invuln > 0) return;
    // стена щитов: рядом с живым щитоносцем враги получают на 30% меньше
    if (!e.IsBoss && ShieldedBy(e) != null) mult *= 0.7;
    var r = Combat.PlayerHit(h, e, mult, opts);
    if (e.DecoyOf != null) { KillEnemy(e); return; }
    // стихийный щит быстрее ломается подходящей стихией; пока он цел, здоровье не тратится
    double dealt = r.Dmg;
    if (e.ShieldHp > 0) {
      double sd = r.Weak ? dealt * 2 : dealt;
      e.ShieldHp -= sd; dealt = 0;
      if (e.ShieldHp <= 0) { e.ShieldHp = 0; Emit("fx", new GameEvent { Kind = "poof", X = e.X, Y = e.Y - e.H * 0.5, Color = "#6fd3ff" }); Emit("msg", new GameEvent { Text = T("Щит разбит!") }); }
    }
    e.Hp -= dealt;
    e.HurtT = 0.12;
    bool big = opts != null && opts.Big, noUlt = opts != null && opts.NoUlt;
    // отбрасывание: сильнее у последнего удара серии, заряженных ударов и критов
    if (!e.IsBoss) { double a = U.AngTo(h.X, h.Y, e.X, e.Y), kb = opts != null && U.Truthy(opts.Kb) ? opts.Kb : (big ? 13 : r.Crit ? 9 : 6); Nav.Move(e, U.Cos(a) * kb, U.Sin(a) * kb); }
    // хит-стоп: на миг всё замирает — удар чувствуется
    if (!h.IsCompanion && (r.Crit || big)) HitStop = Math.Max(HitStop, big ? 0.05 : 0.03);
    Combat.ApplyElement(e, r.El, r.Dmg, e.IsBoss);
    if (Surf != null && !(opts != null && opts.NoEnv)) Env.OnElement(this, e.X, e.Y, r.El);   // огонь по траве, вода гасит, молния по луже
    // многоударные приёмы заряжают ульту ограниченно; питомец не заряжает её совсем
    var UL = D.Sys.Ult;
    if (!noUlt && Time - h.UltGate >= UL.Gate) {
      h.UltGate = Time;
      h.Ult = Math.Min(ULT_MAX, h.Ult + (e.IsBoss ? UL.HitBoss : UL.Hit) * Wx.Ult * (1 + TalOf(h, "ult")));
      h.UltCd = Math.Max(0, h.UltCd - UL.HitCut);
    }
    if (!h.IsCompanion && !U.Truthy(Profile.Bestiary[e.Type])) Profile.Bestiary[e.Type] = 1;
    if (opts != null && opts.Wh) WeaponProc(e, h, r, opts);
    if (U.Truthy(h.Leech) && r.Dmg > 0 && !noUlt) h.Hp = Math.Min(h.MaxHp, h.Hp + r.Dmg * h.Leech);
    // свои эффекты стихий у героя: демоническая лечит, ангельская даёт щит, молния перескакивает на соседа
    if (!noUlt) {
      if (r.El == "demonic" && r.Dmg > 0) h.Hp = Math.Min(h.MaxHp, h.Hp + r.Dmg * 0.03);
      else if (r.El == "angelic" && Time >= h.GraceGate) { h.GraceGate = Time + 2.5; h.ShieldHp = Math.Min(h.MaxHp * 0.12, h.ShieldHp + h.MaxHp * 0.04); h.ShieldT = Math.Max(h.ShieldT, 4); }
      else if (r.El == "lightning" && U.Random() < 0.12) {
        Enemy o = null; double od = 130 * 130;
        for (int i = 0; i < Enemies.Count; i++) { var q = Enemies[i]; if (q != e && !q.Dead && q.SpawnT == 0) { double d2 = U.Dist2(q.X, q.Y, e.X, e.Y); if (d2 < od) { od = d2; o = q; } } }
        if (o != null) { Emit("fx", new GameEvent { Kind = "bolt", X1 = e.X, Y1 = e.Y - e.H * 0.4, X2 = o.X, Y2 = o.Y - o.H * 0.4 }); HitEnemy(o, 0.3, new HitOpts { El = "lightning", NoUlt = true }, h); }
      }
    }
    if (e.Affix == "mirror" && !noUlt) DamageHero(h, Math.Min(r.Dmg * 0.1, e.MaxHp * 0.03));
    string color = h.IsCompanion ? "#cfe3ff" : r.Crit ? "#ffd23f" : r.Weak ? "#7dff7a" : r.Resist ? "#9aa4b2" : "#ffffff";
    var rel = D.Elements[r.El];
    Emit("fx", new GameEvent { Kind = "hit", X = e.X, Y = e.Y - e.H * 0.45, A = U.AngTo(h.X, h.Y, e.X, e.Y), Color = rel != null ? rel.Color : "#fff", Crit = r.Crit, Big = big, El = r.El });
    Emit("dmg", new GameEvent { X = e.X, Y = e.Y - e.H, V = r.Dmg, Color = color, Crit = r.Crit, Small = h.IsCompanion, Tag = !h.IsCompanion && r.Weak ? T("Слабость!") : !h.IsCompanion && r.Resist ? T("Стойкость") : null });
    if (!h.IsCompanion) Emit("sfx", new GameEvent { Name = r.Crit ? "crit" : "hit" });
    if (e.IsBoss && r.Weak) e.Revealed = true;
    if (opts != null && U.Truthy(opts.Mark)) e.Status.Mark = opts.Mark;
    if (opts != null && U.Truthy(opts.Slow)) { e.Status.Slow = e.IsBoss ? 0 : opts.Slow; e.Status.SlowPct = 0.5; }
    if (opts != null && U.Truthy(opts.Stun) && !e.IsBoss) e.Status.Stun = opts.Stun;
    if (opts != null && U.Truthy(opts.Curse)) { e.Status.Curse = 6; e.Status.CurseStacks = Math.Min(3, e.Status.CurseStacks + opts.Curse); }
    if (opts != null && U.Truthy(opts.Toxin)) { e.Status.Toxin = 6; e.Status.ToxinStacks = Math.Min(3, e.Status.ToxinStacks + opts.Toxin); e.Status.ToxinDps = Math.Max(e.Status.ToxinDps, r.Dmg * 0.15); }
    if (e.Hp <= 0) KillEnemy(e);
  }

  // Свойства оружия при попадании. Ни одно не даёт постоянной неуязвимости или бесконечного контроля.
  public void WeaponProc(Enemy e, Hero h, HitResult r, HitOpts opts) {
    var pr = h.Weapon.Props; if (pr == null) return;
    if (U.Truthy(pr.Stun3) && opts.Third && !e.IsBoss) e.Status.Stun = pr.Stun3;
    if (U.Truthy(pr.Lifesteal)) h.Hp = Math.Min(h.MaxHp, h.Hp + r.Dmg * pr.Lifesteal);
    if (U.Truthy(pr.Elude) && Time >= h.EludeGate) { h.Iframe = Math.Max(h.Iframe, pr.Elude); h.EludeGate = Time + 0.8; }
    if (U.Truthy(pr.Bleed) || U.Truthy(pr.Poison)) { e.Status.Toxin = 6; e.Status.ToxinStacks = Math.Min(3, e.Status.ToxinStacks + 1); e.Status.ToxinDps = Math.Max(e.Status.ToxinDps, r.Dmg * 0.1); }
    if (U.Truthy(pr.Mark)) e.Status.Mark = pr.Mark;
    if (U.Truthy(pr.Knock) && !e.IsBoss) { double a = U.AngTo(h.X, h.Y, e.X, e.Y); Nav.Move(e, U.Cos(a) * pr.Knock, U.Sin(a) * pr.Knock); }
    if (U.Truthy(pr.Ward) && Time >= h.WardGate) { h.GuardTime = Math.Max(h.GuardTime, 1); h.GuardMult = pr.Ward; h.WardGate = Time + 3; }
    if (U.Truthy(pr.Chain) && Time >= h.ChainGate) {
      h.ChainGate = Time + 0.5;
      double px = e.X, py = e.Y - e.H * 0.4, n = pr.Chain;
      var list = U.StableSort(Enemies.FindAll((o) => o != e && !o.Dead && o.SpawnT == 0 && U.Dist(o.X, o.Y, e.X, e.Y) < 160),
        (m, q) => U.Cmp(U.Dist2(m.X, m.Y, e.X, e.Y), U.Dist2(q.X, q.Y, e.X, e.Y)));
      foreach (var o in list) {
        if (n-- <= 0) break;
        Emit("fx", new GameEvent { Kind = "bolt", X1 = px, Y1 = py, X2 = o.X, Y2 = o.Y - o.H * 0.4 });
        HitEnemy(o, 0.35, new HitOpts { El = "lightning", NoUlt = true }, h);
        px = o.X; py = o.Y - o.H * 0.4;
      }
    }
  }

  public void KillEnemy(Enemy e) {
    if (e.Dead) return;
    e.Dead = true; e.DeathT = 0.5;
    if (e.DecoyOf != null) { Emit("fx", new GameEvent { Kind = "poof", X = e.X, Y = e.Y - 20, Color = "#c9b6ff" }); return; }
    var el = D.Elements[e.El];
    string ec = el != null ? el.Color : "#fff";
    Emit("fx", new GameEvent { Kind = "death", X = e.X, Y = e.Y - e.H * 0.4, Color = ec, Src = e });   // src — рендер разбивает врага на куски
    AddDecal(e.X, e.Y + 2, "splat", ec, U.Or(e.R, 12) * (e.IsBoss ? 2.2 : 1.3));
    if (e.Elite || e.IsBoss) HitStop = Math.Max(HitStop, e.IsBoss ? 0.18 : 0.07);
    Emit("sfx", new GameEvent { Name = e.IsBoss ? "bossdie" : "die" });
    if (!string.IsNullOrEmpty(e.Affix)) Modes.OnDeath(this, e);
    var tr = e.Def != null ? e.Def.Traits : null;
    if (tr != null && tr.Contains("bomber")) { Bombs.Add(new Bomb { X = e.X, Y = e.Y, T = 0.9, Dmg = e.Def.Atk.Dmg * e.DmgMul * 1.6 }); Emit("sfx", new GameEvent { Name = "fuse" }); }   // подрывник роняет зажжённую бомбу
    if (tr != null && tr.Contains("pack")) {   // стая в ярости
      var list = Enemies;
      for (int i = 0; i < list.Count; i++) { var o = list[i]; if (o != e && !o.Dead && o.Def != null && o.Def.Traits != null && o.Def.Traits.Contains("pack") && U.Dist(o.X, o.Y, e.X, e.Y) < 320) AI.Enrage(this, o); }
    }
    if (e.Summoned) return;
    RunStats.Kills++;
    Profile.Stats.Kills++;
    if (OnEnemyKilled != null) OnEnemyKilled(e);
  }

  public void UsePotion(Hero h) {
    if (h.PotionCd > 0 || h.Hp >= h.MaxHp) return;
    if (NoPotions && !h.IsCompanion) { Emit("msg", new GameEvent { Text = T("Испытание: зелья запрещены") }); return; }
    double heal;
    if (h.IsCompanion) {
      if (h.Potions <= 0) return;
      h.Potions--; heal = U.Round(h.MaxHp * 0.35);
    } else {
      var pr = Profile;
      string id = ProfileService.Count(pr, "potion_s") > 0 ? "potion_s" : ProfileService.Count(pr, "potion_l") > 0 ? "potion_l" : null;
      if (id == null) { Emit("msg", new GameEvent { Text = T("Нет зелий") }); return; }
      ProfileService.Take(pr, id, 1);
      heal = U.Round(h.MaxHp * D.Consumables[id].Heal * (1 + TalOf(h, "potion")));   // талант «Травник»
      Emit("sfx", new GameEvent { Name = "potion" });
    }
    h.Hp = Math.Min(h.MaxHp, h.Hp + heal);
    h.PotionCd = POTION_CD;
    Emit("dmg", new GameEvent { X = h.X, Y = h.Y - h.H, VText = "+" + U.Str(heal), Color = "#6dff8b" });
    Emit("fx", new GameEvent { Kind = "heal", X = h.X, Y = h.Y - 20 });
  }

  // Урон герою (raw — до брони). Учитывает неуязвимость кувырка, защиту, щиты.
  // src — источник (снаряд, зона, враг, {el, persist}): его замедление и стихия переходят на героя.
  public bool DamageHero(Hero h, double raw, IDamageSrc src = null) {
    if (h == null || h.Down || h.Iframe > 0 || Kind != "dungeon") return false;
    double dmg = Combat.PlayerTakes(h, raw * Wx.EnemyDmg);
    if (h.Status.Curse > 0) dmg = U.Round(dmg * 1.15);   // проклятие от врага: входящий урон +15%
    if (h.GuardTime > 0) dmg = Math.Max(1, U.Round(dmg * h.GuardMult));
    if (U.Truthy(Bless["guard"])) dmg = Math.Max(1, U.Round(dmg * (1 - Bless["guard"])));
    if (h.Mount != null) {   // верхом удар принимает маунт (панцирный краб — вполсилы)
      var m = h.Mount; double v = Math.Max(1, U.Round(dmg * (m.Def.Ability == "shell" ? 0.5 : 1)));
      m.Hp -= v; m.Flash = 0.15; h.Iframe = 0.35; h.HurtT = 0.12;
      Emit("dmg", new GameEvent { X = h.X, Y = h.Y - h.H - 8, V = v, Color = "#e0a868", Small = true });
      if (!h.IsCompanion) { Emit("sfx", new GameEvent { Name = "armor" }); Emit("shake", new GameEvent { Power = 1.5 }); }
      if (m.Hp <= 0) Dismount(h, true);
      return true;
    }
    if (h.ShieldHp > 0) { double ab = Math.Min(h.ShieldHp, dmg); h.ShieldHp -= ab; dmg -= ab; }
    // броня принимает удар первой
    double absorbed = 0;
    if (h.Armor > 0 && dmg > 0) { absorbed = Math.Min(h.Armor, dmg); h.Armor -= absorbed; dmg -= absorbed; }
    h.ArmorT = Math.Max(0.6, ARMOR_DELAY - TalOf(h, "armorDelay"));   // талант «Второе дыхание»
    h.Hp -= dmg;
    h.HurtT = 0.25;
    h.Iframe = 0.35;
    h.Ult = Math.Min(ULT_MAX, h.Ult + D.Sys.Ult.Hurt * Wx.Ult);
    if (dmg > 0) Emit("dmg", new GameEvent { X = h.X, Y = h.Y - h.H, V = dmg, Color = h.IsCompanion ? "#ff9a9a" : "#ff5c5c", Small = h.IsCompanion });
    else if (absorbed > 0) Emit("dmg", new GameEvent { X = h.X, Y = h.Y - h.H, V = U.Round(absorbed), Color = "#c9d1dc", Small = true });
    if (!h.IsCompanion) {
      Emit("sfx", new GameEvent { Name = dmg > 0 ? "hurt" : "armor" });
      if (absorbed > 0 && h.Armor <= 0) { Emit("sfx", new GameEvent { Name = "armorBreak" }); Emit("fx", new GameEvent { Kind = "shards", X = h.X, Y = h.Y - 24, Color = "#c9d1dc" }); }
      Emit("shake", new GameEvent { Power = dmg > 0 ? 3 : 1.5 });
      Emit("heroHit", new GameEvent { Armor = absorbed > 0, Hp = dmg > 0 });
    }
    string sel = src != null ? src.SrcEl : null;
    if (src != null && U.Truthy(src.SrcSlow)) h.Status.Slow = src.SrcSlow;
    if (!string.IsNullOrEmpty(sel) && (dmg > 0 || absorbed > 0)) HeroStatus(h, sel, src.SrcPersist ? 0.2 : 0.3);
    if (sel == "lightning" && Surf != null && !src.SrcPersist) Env.OnElement(this, h.X, h.Y, "lightning");   // молния по герою в луже — ток по воде
    if (h.Hp <= 0) HeroDown(h);
    return true;
  }
  public bool DamagePlayer(double raw, IDamageSrc src = null) { return DamageHero(Player, raw, src); }

  // Стихийные статусы от врагов: огонь, демоны и драконы жгут, токсин отравляет, вода и природа замедляют,
  // молния на миг оглушает (не чаще раза в 4 с), тьма и проклятие ослабляют защиту (+15% урона).
  public void HeroStatus(Hero h, string el, double chance) {
    if (h.Mount != null || U.Random() > chance) return;   // верхом статусы ловит маунт
    var st = h.Status;
    switch (el) {
      case "fire": case "demonic": case "dragon": st.Burn = 3; break;
      case "toxin": st.Poison = 4; break;
      case "water": case "nature": st.Slow = Math.Max(st.Slow, 1.2); break;
      case "lightning": if (!(st.ShockImm > 0)) { st.Shock = 0.25; st.ShockImm = 4; Emit("fx", new GameEvent { Kind = "spark", X = h.X, Y = h.Y - 24, Color = "#ffe24a" }); } break;
      case "dark": case "curse": st.Curse = 4; break;
    }
  }

  public void HeroDown(Hero h) {
    h.Hp = 0; h.Dash = null; h.Swing = 0; h.Shot = 0; h.ChargeT = 0; h.Carry = false;
    Emit("fx", new GameEvent { Kind = "death", X = h.X, Y = h.Y - 20, Color = "#ff5c5c" });
    bool others = Heroes.Exists((o) => o != h && !o.Down);
    // подниматься можно сколько угодно раз, пока на ногах хотя бы один участник
    if (others) {
      h.Down = true; h.ReviveT = 0;
      Emit("msg", new GameEvent { Text = (h.IsCompanion ? h.Def.Name + T(" упал(а)") : T("Вы упали")) + T(" — союзник поднимет за 4 с") });
      return;
    }
    // упали все
    h.Down = true;
    Player.Dead = true;
    Emit("playerDead", new GameEvent());
  }

  // ---------------- снаряды и зоны ----------------
  public void UpdateProjectiles(double dt) {
    var list = Projectiles;
    for (int pi = 0; pi < list.Count; pi++) {
      var pr = list[pi];
      if (pr.Dead) continue;
      pr.Life -= dt;
      if (pr.Life <= 0) { if (pr.Burst != null) BurstOrb(pr, pr.X, pr.Y + 16); pr.Dead = true; continue; }
      if (U.Truthy(pr.Homing) && pr.Owner == "player") {
        Enemy best = null; double bd = 280 * 280;
        for (int i = 0; i < Enemies.Count; i++) { var e = Enemies[i]; if (!e.Dead && e.SpawnT == 0 && !pr.HitSet.Contains(e)) { double d = U.Dist2(pr.X, pr.Y, e.X, e.Y); if (d < bd) { bd = d; best = e; } } }
        if (best != null) {
          double sp = U.Hypot(pr.Vx, pr.Vy), a = U.Atan2(pr.Vy, pr.Vx), ta = U.AngTo(pr.X, pr.Y, best.X, best.Y - best.H * 0.4);
          double turn = U.Or(pr.Turn, 5) * dt, na = a + U.Clamp(U.AngDiff(a, ta), -turn, turn);
          pr.Vx = U.Cos(na) * sp; pr.Vy = U.Sin(na) * sp;
        }
      }
      // самонаводящиеся снаряды врагов: доворачивают к ближайшему герою первые homeT секунд
      if (U.Truthy(pr.Homing) && pr.Owner == "enemy" && (pr.HomeT -= dt) > 0) {
        Hero best = null; double bd = double.PositiveInfinity;
        for (int i = 0; i < Heroes.Count; i++) { var h = Heroes[i]; if (!h.Down) { double d = U.Dist2(pr.X, pr.Y, h.X, h.Y); if (d < bd) { bd = d; best = h; } } }
        if (best != null) {
          double sp = U.Hypot(pr.Vx, pr.Vy), a = U.Atan2(pr.Vy, pr.Vx), ta = U.AngTo(pr.X, pr.Y, best.X, best.Y - 16);
          double na = a + U.Clamp(U.AngDiff(a, ta), -pr.Homing * dt, pr.Homing * dt);
          pr.Vx = U.Cos(na) * sp; pr.Vy = U.Sin(na) * sp;
        }
      }
      if (pr.Ret != null && (pr.Ret.T -= dt) <= 0) {
        // возврат чакрама: к герою; поймал — снаряд исчезает, задетые на обратном пути получают урон снова
        var h = pr.Ret.H; double sp = Math.Max(260, U.Hypot(pr.Vx, pr.Vy)), a = U.AngTo(pr.X, pr.Y, h.X, h.Y - 16);
        if (!pr.Back) { pr.Back = true; pr.HitSet.Clear(); pr.Ghost = true; }
        pr.Vx = U.Cos(a) * sp; pr.Vy = U.Sin(a) * sp;
        if (U.Dist(pr.X, pr.Y, h.X, h.Y - 16) < 16) { pr.Dead = true; continue; }
      }
      if (U.Truthy(pr.Accel)) { pr.Vx *= 1 + pr.Accel * dt; pr.Vy *= 1 + pr.Accel * dt; }
      if (U.Truthy(pr.Spin)) { double a = U.Atan2(pr.Vy, pr.Vx) + pr.Spin * dt, sp = U.Hypot(pr.Vx, pr.Vy); pr.Vx = U.Cos(a) * sp; pr.Vy = U.Sin(a) * sp; }
      if (U.Truthy(Wx.Wind) && !pr.Ghost) { pr.Vx += Wx.WindX * 0.5 * dt; pr.Vy += Wx.WindY * 0.5 * dt; }   // ветер сносит снаряды
      pr.X += pr.Vx * dt; pr.Y += pr.Vy * dt;
      double fy = pr.Y + 16;
      // ящики, бочки и вазы ловят снаряды (и героя, и врагов) и ломаются от них
      var bk = BkAt(pr.X, fy, 2);
      if (bk != null && !(pr.HitSet ?? (pr.HitSet = new HashSet<object>())).Contains(bk)) {
        pr.HitSet.Add(bk); HitBreakable(bk, 1, pr.El);
        if (!pr.Ghost) { if (pr.Burst != null) BurstOrb(pr, pr.X, fy); pr.Dead = true; continue; }
      }
      if (!pr.Ghost && (!Nav.IsWalk(pr.X, fy) || Nav.ExtraBlocked(pr.X, fy, 0))) {
        if (pr.Burst != null) BurstOrb(pr, pr.X, fy);
        pr.Dead = true; Emit("fx", new GameEvent { Kind = "spark", X = pr.X, Y = pr.Y, Color = pr.Color }); continue;
      }
      if (pr.Owner == "player") {
        var en = Enemies;
        for (int ei = 0; ei < en.Count; ei++) {
          var e = en[ei];
          if (e.Dead || e.SpawnT != 0 || pr.HitSet.Contains(e)) continue;
          if (U.Dist2(pr.X, fy, e.X, e.Y - 4) < (pr.R + e.R + 4) * (pr.R + e.R + 4)) {
            pr.HitSet.Add(e);
            HitEnemy(e, pr.Mult, new HitOpts { El = pr.El, Slow = pr.Slow, Curse = pr.Curse, Wh = pr.Wh }, pr.Src);
            if (pr.Burst != null) BurstOrb(pr, pr.X, fy, e);
            if (pr.Ric > 0) {
              Enemy nxt = null; double nd = 200 * 200;
              for (int i = 0; i < Enemies.Count; i++) { var o = Enemies[i]; if (!o.Dead && o.SpawnT == 0 && !pr.HitSet.Contains(o)) { double q = U.Dist2(pr.X, pr.Y, o.X, o.Y); if (q < nd) { nd = q; nxt = o; } } }
              if (nxt != null) {
                double sp = U.Hypot(pr.Vx, pr.Vy), na = U.AngTo(pr.X, pr.Y, nxt.X, nxt.Y - nxt.H * 0.4);
                pr.Vx = U.Cos(na) * sp; pr.Vy = U.Sin(na) * sp; pr.Ric--; pr.Life = Math.Max(pr.Life, 0.7); pr.Pierce++;
              }
            }
            if (U.Truthy(pr.Splash)) {
              Emit("fx", new GameEvent { Kind = "nova", X = pr.X, Y = fy, R = pr.Splash, Color = pr.Color, Small = true });
              for (int i = 0; i < Enemies.Count; i++) { var o = Enemies[i]; if (o != e && !o.Dead && o.SpawnT == 0 && U.Dist(pr.X, fy, o.X, o.Y) < pr.Splash + o.R) HitEnemy(o, pr.Mult * 0.5, new HitOpts { El = pr.El }, pr.Src); }
            }
            if (pr.Pierce-- <= 0) { pr.Dead = true; break; }
          }
        }
      } else {
        // хитбокс вражеского снаряда меньше рисунка — касание краем не считается попаданием
        for (int i = 0; i < Heroes.Count; i++) {
          var h = Heroes[i];
          if (h.Down) continue;
          double hr = pr.R * 0.6 + h.R * 0.5;
          if (U.Dist2(pr.X, fy, h.X, h.Y - 4) < hr * hr) { if (DamageHero(h, pr.Dmg, pr)) { pr.Dead = true; break; } }
        }
        for (int i = 0; i < Decoys.Count; i++) { var d = Decoys[i]; if (U.Dist2(pr.X, fy, d.X, d.Y) < 260) pr.Dead = true; }
      }
    }
    Projectiles = Projectiles.FindAll((x) => !x.Dead);
  }

  // Зона: t — время до срабатывания (телеграф), active — сколько живёт после, persist — урон тиками.
  public Hazard AddHazard(Hazard h) {
    h.T0 = h.T; h.Age = 0;
    Hazards.Add(h);
    return h;
  }
  public void UpdateHazards(double dt) {
    var list = Hazards;
    for (int zi = 0; zi < list.Count; zi++) {
      var z = list[zi];
      z.Age += dt;
      if (z.Follow != null) z.Follow(z, dt);
      if (z.T > 0) {
        z.T -= dt;
        if (z.T <= 0) {
          z.Fired = true;
          if (z.OnFire != null) z.OnFire(z);
          if (!z.Persist && z.Owner != "player" && U.Truthy(z.Dmg)) for (int i = 0; i < Heroes.Count; i++) { var h = Heroes[i]; if (!h.Down && Combat.InShape(z.Shape, h.X, h.Y, h.R * 0.6)) DamageHero(h, z.Dmg, z); }
          if (z.Fx != null) { var fx = z.Fx.Copy(); fx.X = z.Shape.X; fx.Y = z.Shape.Y; Emit("fx", fx); }
        }
        continue;
      }
      z.Active -= dt;
      if (z.Persist) {
        z.TickT -= dt;
        if (z.TickT <= 0) {
          z.TickT = U.Or(z.Tick, 0.5);
          if (z.Owner == "player") {
            for (int i = 0; i < Enemies.Count; i++) {
              var e = Enemies[i];
              if (!e.Dead && e.SpawnT == 0 && Combat.InShape(z.Shape, e.X, e.Y, e.R)) {
                if (U.Truthy(z.Slow) && !e.IsBoss) { e.Status.Slow = z.Slow; e.Status.SlowPct = 0.5; }
                if (U.Truthy(z.Mult)) {
                  var ho = z.HitOpts != null ? z.HitOpts.Clone() : new HitOpts();   // Object.assign({ noBuff: true }, z.hitOpts)
                  ho.NoBuff = true;
                  HitEnemy(e, z.Mult, ho, z.Src);
                }
              }
            }
          } else {
            for (int i = 0; i < Heroes.Count; i++) {
              var h = Heroes[i];
              if (!h.Down && Combat.InShape(z.Shape, h.X, h.Y, h.R * 0.6)) {
                if (U.Truthy(z.Dmg)) DamageHero(h, z.Dmg, z);
                if (U.Truthy(z.Slow)) h.Status.Slow = z.Slow;
              }
            }
          }
        }
      }
      if (z.Active <= 0) z.Dead = true;
    }
    Hazards = Hazards.FindAll((z) => !z.Dead);
  }

  // Турель (навык посоха): сама стреляет в ближайшего врага.
  public void UpdateTurrets(double dt) {
    for (int ti = 0; ti < Turrets.Count; ti++) {
      var t = Turrets[ti];
      t.T -= dt; t.Cd -= dt;
      if (t.Cd > 0) continue;
      Enemy best = null; double bd = t.Range * t.Range;
      for (int i = 0; i < Enemies.Count; i++) { var e = Enemies[i]; if (!e.Dead && e.SpawnT == 0) { double d = U.Dist2(t.X, t.Y, e.X, e.Y); if (d < bd) { bd = d; best = e; } } }
      if (best == null) continue;
      t.Cd = 0.8;
      double a = U.AngTo(t.X, t.Y, best.X, best.Y), speed = 320;
      Projectiles.Add(new Projectile { Owner = "player", Src = t.Src, X = t.X, Y = t.Y - 18, Vx = U.Cos(a) * speed, Vy = U.Sin(a) * speed, R = 6, Life = t.Range / speed, Mult = t.Mult, Pierce = 0, HitSet = new HashSet<object>(), El = t.El, Color = D.Elements[t.El].Color, ProjKind = "orb", Splash = 0, Homing = 0, Ghost = false, Slow = 0, Curse = 0, A = a, Wh = false, Ric = 0 });
    }
    Turrets = Turrets.FindAll((t) => t.T > 0);
  }

  // ---------------- главный цикл ----------------
  public void Update(double dt, GameInput inp) {
    if (Paused && CoopHost == null) return;   // в кооперативе мир идёт и при открытом окне: его ждут другие игроки
    if (HitStop > 0) { HitStop -= dt; dt *= 0.12; }   // хит-стоп: мир почти замирает на доли секунды
    Time += dt;
    RunStats.Time += dt;
    var tl = Timers;
    for (int i = 0; i < tl.Count; i++) { var t = tl[i]; t.T -= dt; if (t.T <= 0 && !t.Done) { t.Done = true; t.Fn(); } }
    Timers = Timers.FindAll((t) => !t.Done);

    inp = RouteUse(inp);
    UpdateHero(Player, dt, Player.Down ? None : inp);
    for (int i = 0; i < Heroes.Count; i++) {
      var h = Heroes[i];
      if (!h.IsCompanion) continue;
      // герой гостя кооператива — ввод по сети, остальные союзники — ИИ
      var ri = h.Remote && CoopHost != null ? (CoopHost as ICoopRemote)?.RemoteInput(h) : null;
      UpdateHero(h, dt, h.Down ? None : ri ?? Companion.Think(this, h, dt));
      if (ri != null && ri.Interact && !h.Down && h.Mount == null) { var m = Mounts.Find((q) => q.Rider == null && U.Dist(q.X, q.Y, h.X, h.Y) < 46); if (m != null) MountUp(h, m); }
    }
    // скорость героев — по ней боссы целятся с упреждением
    for (int i = 0; i < Heroes.Count; i++) { var h = Heroes[i]; if (!double.IsNaN(h.Lx) && dt > 0) { h.Vx = (h.X - h.Lx) / dt; h.Vy = (h.Y - h.Ly) / dt; } h.Lx = h.X; h.Ly = h.Y; }
    UpdateInteract(inp, dt);
    if (Mounts.Count != 0) UpdateMounts(dt);
    if (Pet != null) Pets.Update(this, dt);
    Modes.UpdateWeather(this, dt);
    UpdateTurrets(dt);

    // поле потока к ближайшему герою (или приманке) для монстров
    FlowTimer -= dt;
    if (FlowTimer <= 0 && Enemies.Count > 0) {
      FlowTimer = 0.25;
      int n = 0;
      if (Decoys.Count > 0) { flowX[0] = Decoys[0].X; flowY[0] = Decoys[0].Y; n = 1; }
      else for (int i = 0; i < Heroes.Count; i++) if (!Heroes[i].Down && n < flowX.Length) { flowX[n] = Heroes[i].X; flowY[n] = Heroes[i].Y; n++; }
      // при закрытой комнате путь ищется только внутри барьера — иначе монстр упрётся в него
      var room = Dungeon != null ? Dungeon.Active : null;
      Func<int, int, bool> lim = null;
      if (room != null) { var region = room.Reg.Region; int nw = Nav.W; lim = (cx, cy) => region[cy * nw + cx] == 1; }
      FlowSmall.BuildMulti(flowX, flowY, n, lim);
      FlowBig.BuildMulti(flowX, flowY, n, lim);
    }
    var en = Enemies;
    for (int i = 0; i < en.Count; i++) {
      var e = en[i];
      if (e.TauntT > 0) e.TauntT -= dt;
      if (!string.IsNullOrEmpty(e.Affix)) Modes.UpdateAffix(this, e, dt);
      AI.Update(this, e, dt);
    }
    var keep = new List<Enemy>(Enemies.Count);
    for (int i = 0; i < Enemies.Count; i++) { var e = Enemies[i]; if (!(e.Dead && (e.DeathT -= dt) <= 0)) keep.Add(e); }
    Enemies = keep;
    for (int i = 0; i < Decoys.Count; i++) Decoys[i].T -= dt;
    Decoys = Decoys.FindAll((d) => d.T > 0);

    UpdateProjectiles(dt);
    UpdateHazards(dt);
    UpdateBreakables(dt);
    if (Bombs.Count != 0) UpdateBombs(dt);
    Env.Update(this, dt);
    UpdateLoot(dt);
    for (int i = 0; i < Chests.Count; i++) if (Chests[i].Opened) Chests[i].OpenT += dt;
    if (Dungeon != null) Dungeon.Update(dt);
  }
}

// Кооператив: хозяин отдаёт ввод героя гостя (coop.js: remoteInput(h)). World.CoopHost (тип ICoop из Interfaces.cs части E)
// в одиночной игре null.
public interface ICoopRemote {
  GameInput RemoteInput(Hero h);
}

public sealed partial class ShotOpts {
  public double Speed, R, Range, Pierce, Slow, Curse;
  public double? Splash;          // null — как у класса оружия
  public string ShotKind, Color, El, Icon;   // ShotKind — o.kind
  public bool Ghost, Wh;
  public double Homing;           // 0 — нет; true и 1 в JS → 1
  public double Turn;             // скорость доворота, рад/с (0 — 5)
  public BurstDef Burst;          // взрыв стихийной сферы
}

}
