// Явные классы вместо динамических объектов JS: существа, снаряды, зоны, лут, объекты мира, события, ввод.
// Поля, которых у объекта JS нет (undefined), здесь — значение по умолчанию: 0, false, null; там, где JS различает
// «нет значения» и 0 (h.aimA, h._lx, o.wander), стоит double? или NaN — это отмечено у поля.
using System;
using System.Collections.Generic;

namespace SkyArc.Core {

// Всё, что стоит в мире и может двигаться по сетке или быть целью. В JS — объекты с общими полями x, y, r…
public partial class Body {
  public string Kind;
  public double X, Y, R, H, Face;
  public double Speed = double.NaN;   // у приманки и питомца поля speed нет (в JS undefined даёт NaN)
  public bool ReachOnly, Steer;
  public int SteerSteps, SteerSide;
  public bool Down, Dead;
}

// Источник урона по герою — третий аргумент world.damageHero (src): снаряд, зона, враг или просто {el, persist}.
// Читаются только src.slow, src.el и src.persist.
public interface IDamageSrc {
  double SrcSlow { get; }
  string SrcEl { get; }
  bool SrcPersist { get; }
}
// Литерал JS вида { el: 'fire', persist: true }.
public sealed partial class DamageSrc : IDamageSrc {
  public double Slow;
  public string El;
  public bool Persist;
  public double SrcSlow { get { return Slow; } }
  public string SrcEl { get { return El; } }
  public bool SrcPersist { get { return Persist; } }
}

// Статусы существа. Отсутствующий ключ JS и 0 ведут себя одинаково.
public sealed partial class StatusBag {
  public double Burn, BurnStacks, BurnDps, Wet, Slow, SlowPct, Toxin, ToxinStacks, ToxinDps, Curse, CurseStacks, Mark, Corrupt, CcImmune, Stun;
  public double Poison, Shock, ShockImm;         // герой: яд, шок от молнии и защита от повторного шока
  public double Exposed, Sunder, SunderStacks;   // враг: ослепление босса светом, раскол брони драконьей стихией
}

public sealed partial class DashState {
  public double Vx, Vy, T, Dur, A, Age;
  public bool Roll, Leap;
  public bool Flick; public double X0, Y0;   // флик: мгновенный перенос, X0/Y0 — откуда (для следа)
  public Action OnEnd;
  public Action<double> OnTick;
}

// Анимация атаки героя (h.atk): её читают анимация (поза, клип, след) и рендер эффектов.
public sealed partial class AtkState {
  public string Kind, El;
  public double T, Dur, A, Dir, Charge;
  public bool Big, Full;
}

// Что надето — для отрисовки на герое: id брони и шлема (h.gearVis).
public sealed partial class GearVisual { public string Armor, Helmet; }

public sealed partial class WeaponStats {
  public string Id, ClsId, El, Mode, Charged, Arch, ArchSkill;
  public WeaponDef Def;
  public ClassDef Cls;
  public double Atk, SpeedK, CritBonus;
  public int Plus;
  public bool Thrown;
  public WeaponProps Props = new WeaponProps();
}

public sealed partial class Hero : Body {
  public string Id, Sprite, Dir, SkillId, CastKind, Skin;
  public bool IsCompanion, Moving, Carry;   // IsCompanion — h.companion
  public HeroDef Def;                       // h.hero
  public double WalkT, Hp, MaxHp, DefV, DmgMul, Stamina, Iframe;   // DefV — h.def
  public double Armor, MaxArmor, ArmorT;    // броня (серая шкала) и пауза до её восстановления
  public DashState Dash;
  public double AtkTimer, ComboReset;
  public int Combo;
  public Enemy Target, LockTarget;
  public double Swing, SwingDur, SwingA, SwingDir, Shot, Rush;
  public double SkillCd, Ult, UltCd, UltGate, PotionCd;
  public string UltId;                      // выбранная ульта (особая или своя); null — h.hero.ult
  public double[] SetCd = new double[2];
  public double SwapT, ChargeT, CastT, ShieldHp, ShieldT, EludeGate, WardGate, ChainGate, Leech, CritBonus;
  public double BaseDmg, BaseSpeed;
  public OMap<double> ElBonus;
  public double Potions, BuffTime, BuffMult, DecoyBuff, GuardTime, GuardMult, HurtT, ReviveT;   // HurtT — h.hurt
  public StatusBag Status = new StatusBag();
  public WeaponStats Weapon;
  public GearVisual GearVis;                // только у игрока
  public OMap<double> Tal;                  // таланты: crit, combo, weak, armorDelay, potion, dodge, cdr, ult…
  public bool Merc;                         // наёмник на забег
  public double MercLvl;
  public double HasteT, HasteK;             // предмет забега «ускорение»
  public AtkState Atk;
  public int AtkSeq;
  public double DotT;                       // тики горения и яда
  public double Ivx, Ivy;                   // скорость на льду
  public double? AimA;                      // ручной прицел; null — нет
  public Mount Mount;
  public double GraceGate;                  // ангельская стихия: щит не чаще раза в 2,5 с
  public double Vx, Vy;                     // скорость за кадр — по ней боссы целятся с упреждением
  public double Lx = double.NaN, Ly = double.NaN;   // h._lx, h._ly: прошлое положение; NaN — ещё нет (undefined)
  // кооператив: герой гостя и то, что он прислал
  public bool Remote;
  public HeroStatsData NetStats;
  public OMap<double> NetTal;
  public string NetUlt;
  // состояние ИИ союзника
  public FlowField Flow;
  public double FlowT;
  public int Slot;
  public double[] FlowGoal;
}

public sealed partial class Enemy : Body, IDamageSrc {
  public string Type, Name, Sprite, Tint, El, BaseEl, Dir, State, Affix, Tag;
  public EnemyDef Def;          // обычный враг
  public BossDef BossDef;       // босс и его иллюзии
  public bool Elite, IsBoss, Summoned, Moving, Hidden, DashHit, Revealed, Dashing, MoveWhileBusy, FaceLock;
  public double Hp, MaxHp, DmgMul, WalkT, StateT, AtkCd, ContactCd, VulnTime, ShieldTime, Invuln, Front, HurtT, SpawnT, Alpha = 1, Xp;
  public double DeathT, DotT, AtkA, DashLen, TauntT, LifeT, SigBusy, ShieldHp, ShieldMax, SummonCd, Hp0;
  public double? SigCd;
  public double Summons;
  public List<double> Coins = new List<double>();
  public StatusBag Status = new StatusBag();
  public Body Tgt;
  public Room Room;
  public Enemy SummonedBy, DecoyOf;
  public ArenaObj ArenaObj;
  // босс
  public int Phase;
  public double Busy, IdleT, SinceSig;
  public List<string> History = new List<string>();
  public Room ArenaRoom;
  public ArenaState Mech;
  // рендер: враг разбит на куски (renderer.shatter ставит e.shattered); ядро поле не читает
  public bool Shattered;
  // враг как источник урона (ai.js: damageHero(h, dmg, e)): у врага есть только e.el
  double IDamageSrc.SrcSlow { get { return 0; } }
  string IDamageSrc.SrcEl { get { return El; } }
  bool IDamageSrc.SrcPersist { get { return false; } }
}

public sealed partial class Pet : Body {
  public string Id;
  public PetDef Def;
  public PetPower Power;
  public double Cd, CdT, WalkT, Stuck, Flash;
  public bool Moving;
}

public sealed partial class Decoy : Body {
  public double T;
  public string Sprite, Dir;
}

// Маунт (systems.json → mounts): верхом быстрее, удары принимает маунт, у каждого — своё умение. Face: 1 — вправо, −1 — влево.
public sealed partial class MountOpts { public bool Own, Wild; public string OwnerPid; }
public sealed partial class Mount : Body {
  public string Id;
  public MountDef Def;
  public double Hp, MaxHp, WalkT, Cd, TrailT, Flash;
  public bool Moving, Gone;
  public Hero Rider;
  public Dictionary<Enemy, double> Hit = new Dictionary<Enemy, double>();   // таран: кого и до какого времени не бить повторно
  public bool Own, Wild;          // свой маунт у входа / дикий в стойле
  public string OwnerPid;         // кооператив
  public Mount() { Kind = "mount"; }
}

// Взрыв стихийной сферы (pr.burst): радиус, число осколков, доля урона.
public sealed partial class BurstDef { public double R, K; public int Shards; }
// Возврат чакрама (pr.ret): через сколько секунд повернуть и к кому.
public sealed partial class ReturnState { public double T; public Hero H; }

public sealed partial class Projectile : IDamageSrc {
  public string Owner, El, Color, ProjKind, Icon;   // ProjKind — pr.kind
  public Hero Src;
  public double X, Y, Vx, Vy, R, Life, Mult, Pierce, Splash, Slow, Curse, A, Ric, Dmg, Accel, Spin;
  // pr.homing: у снаряда героя — признак (true и 1 → 1), у вражеского — скорость доворота рад/с первые HomeT секунд
  public double Homing;
  public double Turn;             // скорость доворота самонаводящегося снаряда героя; 0 — 5 рад/с
  public double Born;
  public BurstDef Burst;
  public ReturnState Ret;
  public bool Back;
  public HashSet<object> HitSet;  // враги и разрушаемые предметы, уже задетые снарядом; у вражеского создаётся при первом ящике
  public bool Ghost, Wh, Dead;
  double IDamageSrc.SrcSlow { get { return Slow; } }
  string IDamageSrc.SrcEl { get { return El; } }
  bool IDamageSrc.SrcPersist { get { return false; } }
}

public sealed partial class Hazard : IDamageSrc {
  public string Owner, Color, BeamColor;   // BeamColor — z.beam (цвет луча)
  public Hero Src;
  public Enemy Boss;
  public Shape Shape;
  public double T, T0, Active, Tick, TickT, Dmg, Mult, Slow, Age, TrailT;
  public bool Persist, TelegraphOnly, Beam, Fired, Dead, Chase, Wave, Vortex;
  public HitOpts HitOpts;         // добавка к опциям удара тика (стихия следа маунта, проклятие воронки)
  public GameEvent Fx;
  public Action<Hazard, double> Follow;
  public Action<Hazard> OnFire;
  double IDamageSrc.SrcSlow { get { return Slow; } }
  string IDamageSrc.SrcEl { get { return El; } }
  bool IDamageSrc.SrcPersist { get { return Persist; } }
}

public sealed partial class ExtraRoll { public string K; public double V; }
public sealed partial class WeaponRoll { public string Arch; public List<ExtraRoll> Extras = new List<ExtraRoll>(); }

// Добыча на полу. Kind — l.kind: coin | item | orb_e | orb_h | fest. Оружие (Weapon) лежит, пока его не возьмут кнопкой.
public sealed partial class Loot : Body {
  public string Id, Uid;          // Uid — брошенный игроком экземпляр оружия
  public double N, X0, Y0, Tx, Ty, T, Pop, Age;
  public bool Magnet, Taken, Weapon;
  public WeaponRoll Roll;
  // УСТАРЕЛО: прежнее имя поля l.kind (теперь Kind из Body). Ядро и тесты им не пользуются; оставлено, пока его читает Unity/SkyArcGame.cs (чужая папка).
  public string LootKind { get { return Kind; } set { Kind = value; } }
}

public sealed partial class ChestItem { public string Kind, Id; public double N; }

public sealed partial class Chest : Body {
  public bool Stash, Opened;
  public double OpenT;
  public List<ChestItem> Contents = new List<ChestItem>();
  public Chest() { Kind = "chest"; }
}

public sealed partial class Portal : Body {
  public string Label, Next, Color;
  public bool Deeper;
  public Portal() { Kind = "portal"; }
}

public sealed partial class Npc : Body {
  public string Id, Name, Role, Sprite, Action, Dir, Filter;
  public bool Mark, Crystal, Altar;
  public Npc() { Kind = "npc"; }
}

public sealed partial class Prop : Body {
  public string Type, Icon, Label, Quest;
  public double HoldT, Hold, Auto, DirAngle;
  public double? Wander;
  public int Bed, N;
  public ArenaObj ArenaObj;
  public ArenaState Owner;
  public Prop() { Kind = "prop"; }
}

public sealed partial class Turret {
  public double X, Y, T, Cd, Mult, Range;
  public Hero Src;
  public string El;
}

// Разрушаемый предмет: ящик, бочка, горшок, ваза, взрывная бочка, стена с трещиной (world.initBreakables).
public sealed partial class Breakable {
  public string Type, Mat, Secret;   // Mat: wood | clay | boom | stone; Secret — id тайной комнаты за стеной
  public double X, Y, Hp, HitT, Fuse, BurnT;
  public int Tx, Ty;
  public bool Dead;
}

// Бомба подрывника: через T секунд взрыв.
public sealed partial class Bomb { public double X, Y, T, Dmg; public bool Done; }

// След на полу до конца уровня: пятно от врага, подпалина взрыва, обломки ящика.
public sealed partial class Decal { public double X, Y, R, Rot; public string Kind, Color; public int Seed; }

// Ловушка уровня (SA.Env.initTraps): шипы или огненная струя. Hit — кто уже задет в этом срабатывании.
public sealed partial class Trap {
  public string Kind, Room, State;
  public int Tx, Ty, Dx, Dy;
  public double X, Y, Ph;
  public HashSet<Body> Hit = new HashSet<Body>();
}

// Погода: множители скорости, ветер, обзор, ульта, урон врагов (SA.Modes.setWeather).
public sealed partial class WxState {
  public double Speed = 1, EnemySpeed = 1, Vision = 0, Ult = 1, EnemyDmg = 1, Wind = 0, WindA = 0, WindX = 0, WindY = 0;
}

public sealed partial class TimerEntry { public double T; public Action Fn; public string Tag; public bool Done; }

public sealed partial class RunStats {
  public double Kills, Coins, Xp, Time, Shards;
  public double Fest, Props;      // жетоны праздника и разбитые предметы за забег
  public OMap<double> Items = new OMap<double>();
}

public sealed partial class ModDef { public double Hp = 1, Dmg = 1, Reward = 1; }

// Ввод одного героя за кадр. У союзника его выдаёт Companion, в сетевой версии — сервер.
public sealed partial class GameInput {
  public double MoveX, MoveY;
  public bool Attack, Dodge, Skill, Ult, Potion, Interact, InteractHeld, Swap;
  public bool AttackPress;        // кнопку атаки нажали в этом кадре (она же — кнопка действия)
  public bool Auto;               // автоатака героя гостя кооператива
  public double? ClickX, ClickY;
  public double[] AimDir;         // направление, в которое тянут кнопку атаки
  public double? AimX, AimY;      // мышь в мире (ручной прицел)
  public GameInput Clone() { return (GameInput)MemberwiseClone(); }
}

public sealed partial class RewardOption {
  public string Kind, Id, Note;
  public WeaponRoll Roll;
  public double N, Coins;
}

// Событие для UI и рендера: type — те же строки, что в JS; заполняются только нужные поля.
public sealed partial class GameEvent {
  public string Type;
  public string Kind, Color, Name, Text, Sub, Tag, Id, VText;   // VText — подпись вместо числа («Промах!», «+12»)
  public string Style, El;        // fx 'atk': рисунок удара; стихия удара
  public double X, Y, X1, Y1, X2, Y2, R, W, A, Len, T, Power, V, N, Dir, Depth, LevelUp;
  public double Dur, Range, Charge;
  public bool Big, Small, Crit, Temp, First, Handled, BossFlag;
  public bool Full;               // fx 'atk': полный заряд
  public bool Armor, Hp;          // heroHit: удар пришёлся в броню / в здоровье
  public Enemy Boss;
  public Room Room;
  public Body Obj;
  public Body Src;                // fx 'atk' — герой, fx 'death' — враг (рендер разбивает его на куски)
  public LevelDef Level;
  public List<RewardOption> Options;
  public List<BlessingDef> Blessings;
  public GameEvent Copy() { return (GameEvent)MemberwiseClone(); }
}

}
