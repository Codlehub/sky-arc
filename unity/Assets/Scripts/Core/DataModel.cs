// Типизированные описания data/*.json. Необязательные поля: строки и объекты — null, числа — 0
// (в JS они читаются как undefined и везде используются через «x || значение» либо как ложь).
using System.Collections.Generic;

namespace SkyArc.Core {

public sealed partial class HeroAuto { public List<double> Hits = new List<double>(); public double Interval; public string Last; public string El; }

public sealed partial class HeroDef {
  public string Id, Name, Nick, Sprite, Special, Ult, StartWeapon, Currency, Desc;
  public bool Art;
  public double Hp, Speed, AtkMul, Def, Price;
  public HeroAuto Auto;
  public List<string> Extra;
  public List<string> Alt, AltUlt;   // особые навыки и ульты, открываются уровнем героя (skills.json → lvl)
}

public sealed partial class SkillDef {
  public string Id, Name, Type, Kind, Desc, El, Color, Boss, Arch;
  public double Mult, Range, Mark, Cd, Stamina, Dur, BuffHits, BuffMult, Arc, Pierce, Radius, Slow, Speed, Chain,
    Vuln, GuardMult, Stun, Curse, Toxin, PartyGuard, Knock, Count, Buff, Spread, Lvl, Heal, Pull;
  public string Shot, Hero, Cloud;
  public bool Homing, Cleanse, Self;
  public List<string> Req;
}

public sealed partial class ClassDef { public string Name, Kind, Icon; public double Range, Arc, SpeedMul, ProjSpeed, Splash; public bool Returns, Homing; }
public sealed partial class RarityDef { public string Name, Color; }

public partial class ItemDef { public string Id, Name, Rarity, Icon, Desc; public double Floor, Price; public bool Relic; }
public sealed partial class WeaponDef : ItemDef { public string Cls, El, Arch; public double Atk; }
public sealed partial class ArmorDef : ItemDef { public double Def; public string Look, Tint, Slot, Gem, Crest; }   // Slot "head" — шлем
public sealed partial class ConsumableDef : ItemDef { public double Heal; }
public sealed partial class MaterialDef : ItemDef { public string Color; }
// Предметы забега: срабатывают сразу при подборе (items.json → pickups).
public sealed partial class PickupDef : ItemDef { public string Fx; public double V, Dur; }
// Семена для сада хаба (items.json → seeds). Grow — минуты роста.
public sealed partial class SeedDef : ItemDef { public string Color; public double Grow; }

public sealed partial class RecipeDef { public string Out; public OMap<double> Mat = new OMap<double>(); public double Coins, Floor; }
public sealed partial class UpgradeDef { public double Max, AtkPerLevel, CoinsBase, CoinsPerFloor, MatCount; }

public sealed partial class ElementDef { public string Id, Name, Color, Effect; public List<string> Strong = new List<string>(), Resisted = new List<string>(); }
public sealed partial class ElementMultDef { public double Strong, Weak, WetLightning, Cap; }

public sealed partial class EnemyAtkDef { public double N, Spread, Speed, Dmg, Windup, Cd, Range, DashSpeed, Trap, Len, W, Arc; }
public sealed partial class EnemySigDef { public string Kind; public double Cd; }
public sealed partial class DropDef { public string Id; public double Chance; }

public sealed partial class EnemyDef {
  public string Id, Name, Sprite, Tint, El, Ai;
  public double H, R, Hp, Dmg, Speed, Xp, Front;
  public EnemyAtkDef Atk = new EnemyAtkDef();
  public List<double> Coins = new List<double>();
  public List<DropDef> Drops = new List<DropDef>();
  public EnemySigDef Sig;
  public List<string> Moves, Traits;
}
public sealed partial class EnemyScalingDef { public double HpPerLevel, DmgPerLevel, XpPerLevel, CoinsPerLevel, EliteHp, EliteDmg, EliteScale; }

// Параметры паттерна босса. В JS это свободный объект — здесь все поля, встречающиеся в данных и в коде арены.
public sealed partial class PatternParams {
  public bool Sig, Diag, Seq, Trail, Zigzag, Gaps;
  public double N, Spread, Dmg, Count, Len, Windup, Arms, Dur, Spikes, Repeat, Delay, R, Stay, W, Arc, Interval, Speed, Turn, Vuln, Width;
  public string Around, Type;
  public System.Action<Hazard, int> OnMark;
  public PatternParams Clone() { return (PatternParams)MemberwiseClone(); }
}
public sealed partial class BossPattern { public string Name; public PatternParams Prm; }
public sealed partial class BossPhase { public double At; public string El; public List<BossPattern> Patterns = new List<BossPattern>(); }
public sealed partial class BossDef {
  public string Id, Name, Sprite, Tint, El;
  public double H, R, Hp, Speed, Dmg;
  public bool FloorBoss;
  public List<BossPhase> Phases = new List<BossPhase>();
}
public sealed partial class BossScalingDef { public double HpPerLevel, DmgPerLevel; }

public sealed partial class LevelBossDef {
  public string Room, Id, Relic, Skill, Drop;
  public LevelBossDef Clone() { return (LevelBossDef)MemberwiseClone(); }
}
public sealed class TownFx { public string Src; public double X, Y, W, H, Fps; public int Fw, Fh, N, Cols; }   // доли карты; лист кадров Fw×Fh, Cols в ряду, N кадров
public sealed partial class LevelDef {
  public string Id, Name, Map, Elite, Tint, Fx, FloorName, Finale;
  public double[] StartXY;    // start: [x, y] в пикселях картинки карты
  public string StartId;      // start: id комнаты или точки карты
  public List<string> Rooms = new List<string>();
  public List<string> Enemies = new List<string>();
  public LevelBossDef Boss;
  public double Lvl, Waves, PerWave, Floor;
  public LevelDef Clone() { return (LevelDef)MemberwiseClone(); }
}
public sealed partial class FloorDef { public double Id; public string Name, Tint, Fx; public List<LevelDef> Levels = new List<LevelDef>(); }

public sealed partial class NavRoomDef { public string Id; public double X, Y, R, SpawnCells; }
public sealed partial class NavJson {
  public string Map;
  public int W, H;
  public double Cell, ImgW, ImgH, Scale;
  public double[] Start;
  public List<NavRoomDef> Rooms = new List<NavRoomDef>();
  public OMap<double[]> Points = new OMap<double[]>();
  public byte[] Walk;        // строки "0101…" разобраны в одномерную маску W×H; только для чтения
  public float[] ClrCache;   // считается один раз: каждая новая NavGrid видит ту же маску
}

// ---------- systems.json ----------
public sealed partial class ZcoinPack { public string Sku, Price; public double Zc, Bonus; }
public sealed partial class UltDef { public double Cd, HitCut, Gate, Passive, PassiveIdle, Hit, HitBoss, Hurt; }
// Темп игры: множители скорости героя, кувырка, врагов, боссов, вражеских снарядов и перезарядки атак врагов.
public sealed partial class PaceDef { public double Hero, Dodge, Enemy, Dash, Boss, EnemyProj, EnemyCd; }
// Общая сложность сюжета.
public sealed partial class DifficultyDef { public double Hp, Dmg, ExtraPerWave, BossHp; }
public sealed partial class TiersDef { public double Max, Hp, Dmg, Reward; }
public sealed partial class HardenedDef { public double Hp, Dmg, Reward, Affixes; }
public sealed partial class RepeatBossDropDef { public double Rare, Epic; }
public sealed partial class WeaponProps {
  public double Stun3, Lifesteal, Elude, Bleed, Poison, Mark, Knock, Ward, Chain, Homing, Ricochet, Explode;
  public WeaponProps Clone() { return (WeaponProps)MemberwiseClone(); }
}
public sealed partial class ArchetypeDef { public string Name, Mode, Charged, Skill, Desc; public bool Thrown; public double Speed; public WeaponProps Props = new WeaponProps(); }
public sealed partial class ExtraDef { public string K, Name, Unit; public double Min, Max; }
public sealed partial class AffixDef { public string Name, Icon, Color; }
public sealed partial class WeatherDef { public string Name, Desc, El, Fx, Icon; public double Wind, Stamina, Speed, EnemySpeed, Vision, Ult, EnemyDmg; }
public sealed partial class BlessingDef { public string Id, Name, Desc, K, Icon; public double V, Cap; }
public sealed partial class AbyssShopItem { public string Id; public bool Mat; public double N, Price; }
public sealed partial class AbyssDef { public double Hp, Dmg, PerWaveEvery, MaxSame, BlockSize, EliteEvery, BossEvery; public List<AbyssShopItem> Shop = new List<AbyssShopItem>(); }
public sealed partial class PetDef {
  public string Id, Name, File, Role, Ability, El, Desc, Source, Quest, Currency;
  public double Cd, Radius, Dur, Pct, Heal, Shield, Price;
  public bool BossDrop;
}
public sealed partial class PetLevelDef { public double Max, Power, Cd, Feed, Coins; }
public sealed partial class QuestReward { public double Coins, Feed, Potion, Mat, Token; public string Pet; }
public sealed partial class QuestDef { public string Id, Name, Desc; public bool Daily; public QuestReward Reward = new QuestReward(); }
public sealed partial class SkinDef { public string Name, Filter, Currency, Season, Hero, Sprite, Rarity; public double Price; }   // Hero, Sprite — переодевание (своя модель героя)
// Достижение: kind — stat | cleared | bosses | abyss | codexW | codexA | plus | heroes.
public sealed partial class AchievementDef { public string Id, Name, Desc, Kind, Key; public double Need, Coins, Zcoin; }
public sealed partial class TalentDef { public string Id, Branch, Name, Desc, K; public double Max, Lvl, V; }
public sealed partial class MountDef {
  public string Id, Name, Kind, Art, Sprite, Ability, Currency, Desc, Season, El;
  public double H, Speed, Hp, Mult, Floor, Price, Cd, Range, Seat;
  public double[] Saddle;
  public bool Hover;
}
// Праздник: from/to — [месяц, день]; зимний переходит через Новый год.
public sealed partial class SeasonDef { public string Id, Name, TokenName, Icon, Color, Fx, Mount, Skin; public double[] From, To; }
// Товар праздничной лавки: kind "mount" / "skin" — маунт и скин текущего праздника, иначе предмет id × n за price жетонов.
public sealed partial class FestShopItem { public string Kind, Id; public double N, Price; }
public sealed partial class NetDef { public string Url, Api, GoogleClientId; public bool VerifyPurchases, Topup; }   // GoogleClientId, Topup — вход через Google и сайт пополнения (в Unity-версии пока не используются)
// Сундук за монеты: drops — награды с весами; сундук за zCoin: parts — известное содержимое.
public sealed partial class ChestDropDef { public string Kind, Rarity; public List<string> Ids; public double N, W; }
public sealed partial class ChestDef { public string Name, Color, Currency; public double Price, Grow, PityRare, PityEpic; public List<ChestDropDef> Drops = new List<ChestDropDef>(); }
public sealed partial class ZsetPart { public string Kind, Id; public double N, V; }
public sealed partial class ZsetDef { public string Name, Color; public double Discount; public List<ZsetPart> Parts = new List<ZsetPart>(); }
public sealed partial class TelemetryDef { public bool Enabled, OptIn; }

public sealed partial class SystemsDef {
  public bool BuildRelease;
  public List<ZcoinPack> ZcoinPacks = new List<ZcoinPack>();
  public UltDef Ult = new UltDef();
  public PaceDef Pace;               // нет в данных — null (в JS «D.sys.pace ? … : 1»)
  public DifficultyDef Difficulty;   // нет в данных — null (в JS «D.sys.difficulty || {}»)
  public double SwapTime, ChargeTime;
  public TiersDef Tiers = new TiersDef();
  public HardenedDef Hardened = new HardenedDef();
  public RepeatBossDropDef RepeatBossDrop = new RepeatBossDropDef();
  public OMap<MaterialDef> Materials = new OMap<MaterialDef>();
  public OMap<SkillDef> WeaponSkills = new OMap<SkillDef>();
  public OMap<OMap<ArchetypeDef>> Archetypes = new OMap<OMap<ArchetypeDef>>();
  public List<ExtraDef> Extras = new List<ExtraDef>();
  public OMap<double> ExtrasByRarity = new OMap<double>();
  public OMap<AffixDef> Affixes = new OMap<AffixDef>();
  public OMap<WeatherDef> Weather = new OMap<WeatherDef>();
  public OMap<List<string>> WeatherByFloor = new OMap<List<string>>();   // ключ — номер этажа строкой: "1"…"5"
  public double[] WeatherChange;     // [от, до] секунд до смены погоды
  public List<BlessingDef> Blessings = new List<BlessingDef>();
  public AbyssDef Abyss = new AbyssDef();
  public OMap<PetDef> Pets = new OMap<PetDef>();
  public PetLevelDef PetLevel = new PetLevelDef();
  public OMap<QuestDef> Quests = new OMap<QuestDef>();
  public OMap<SkinDef> Skins = new OMap<SkinDef>();
  public OMap<ChestDef> Chests = new OMap<ChestDef>();
  public OMap<ZsetDef> Zsets = new OMap<ZsetDef>();
  public List<AchievementDef> Achievements;   // нет в данных — null (в JS «D.sys.achievements || []»)
  public List<TalentDef> Talents;             // нет в данных — null (в JS «D.sys.talents || []»)
  public OMap<string> TalentBranches = new OMap<string>();
  public OMap<MountDef> Mounts = new OMap<MountDef>();
  public OMap<SeasonDef> Seasons;             // нет в данных — null (в JS «D.sys.seasons || {}»)
  public List<FestShopItem> FestShop = new List<FestShopItem>();
  public NetDef Net = new NetDef();
  public TelemetryDef Telemetry = new TelemetryDef();
}

// ---------- sprites.json ----------
public sealed partial class SpriteFrameDef { public string Src; public double W, H; }
public sealed partial class SpriteDef {
  public string Kind;
  public double[] Pivot;
  public OMap<SpriteFrameDef> Frames = new OMap<SpriteFrameDef>();
}

// Аналог SA.DATA (результат SA.loadData).
public sealed partial class GameData {
  public static GameData Current;   // SA.DATA

  public OMap<HeroDef> Heroes = new OMap<HeroDef>();
  public List<string> HeroOrder = new List<string>();
  public OMap<SkillDef> Skills = new OMap<SkillDef>();
  public OMap<ClassDef> Classes = new OMap<ClassDef>();
  public OMap<RarityDef> Rarity = new OMap<RarityDef>();
  public OMap<WeaponDef> Weapons = new OMap<WeaponDef>();
  public OMap<ArmorDef> Armor = new OMap<ArmorDef>();
  public OMap<ConsumableDef> Consumables = new OMap<ConsumableDef>();
  public OMap<MaterialDef> Materials = new OMap<MaterialDef>();
  public OMap<PickupDef> Pickups = new OMap<PickupDef>();
  public OMap<SeedDef> Seeds = new OMap<SeedDef>();
  public List<RecipeDef> Recipes = new List<RecipeDef>();
  public UpgradeDef Upgrade = new UpgradeDef();
  public OMap<ElementDef> Elements = new OMap<ElementDef>();
  public ElementMultDef ElementMult = new ElementMultDef();
  public OMap<string> ElementEffects = new OMap<string>();
  public OMap<List<string>> ElementWeakTo = new OMap<List<string>>();
  public OMap<List<string>> ElementResists = new OMap<List<string>>();
  public OMap<EnemyDef> Enemies = new OMap<EnemyDef>();
  public EnemyScalingDef EnemyScaling = new EnemyScalingDef();
  public OMap<BossDef> Bosses = new OMap<BossDef>();
  public BossScalingDef BossScaling = new BossScalingDef();
  public List<FloorDef> Floors = new List<FloorDef>();
  public OMap<LevelDef> Levels = new OMap<LevelDef>();
  public List<string> LevelOrder = new List<string>();
  public OMap<NavJson> Nav = new OMap<NavJson>();
  public SystemsDef Sys = new SystemsDef();
  // для слоя отображения; ядру не нужны
  public OMap<SpriteDef> Sprites = new OMap<SpriteDef>();
  public OMap<string> Icons = new OMap<string>();
  public List<TownFx> TownFx = new List<TownFx>();   // движущиеся участки карты города
  public OMap<SpriteFrameDef> Maps = new OMap<SpriteFrameDef>();
}

}
