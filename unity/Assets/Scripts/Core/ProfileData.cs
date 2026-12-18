// Модель сохранения: та же форма JSON и те же имена ключей, что у профиля в JS (saveVersion 2, src/core/profile.js → fresh()).
// Порядок ключей при записи — как у JSON.stringify: ключи загруженного сохранения остаются на своих местах, новые дописываются в конец.
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkyArc.Core {

public sealed partial class ItemInst { public string Uid, Id, Arch; public double Plus; public List<ExtraRoll> Extras; public bool Temp; }
public sealed partial class HeroProgress { public double Level, Xp; }
public sealed partial class EquipData {
  public string Weapon, Armor;
  string helmet;
  public bool HasHelmet = true;   // в сохранении прежних версий ключа helmet нет: он появляется при первой записи
  public string Helmet { get { return helmet; } set { helmet = value; HasHelmet = true; } }
}
public sealed partial class WeaponSet { public string Weapon, Skill; public WeaponSet Clone() { return (WeaponSet)MemberwiseClone(); } }
public sealed partial class SkillRankData { public double Rank; public string Branch; }
public sealed partial class ChestPityData { public double Rare, Epic; }
public sealed partial class ChestHistoryEntry { public double T; public string Type, Id, Rarity; }
public sealed partial class PurchaseRecord { public string OrderId, Sku; public double Zc, T; }
public sealed partial class ClearedData { public double Count, Best; }
// Запас на входе в забег. Has* — есть ли ключ: у сохранений прежних версий запомнен только комплект (в JS «B.armor !== undefined»).
public sealed partial class RunBackupData {
  public List<WeaponSet> Sets = new List<WeaponSet>();
  public int ActiveSet;
  public string Armor, Helmet;
  public double Coins, Shards;
  public OMap<double> Stacks;
  public bool HasArmor, HasHelmet, HasCoins, HasShards;
}
public sealed partial class PetState { public double Lvl; }
public sealed partial class QuestActive {
  public string Id;
  public double Step;
  public bool? Carry;                  // задание «ящики»: null — ключа нет (в JS undefined)
  public bool Can;
  public List<bool> Beds, Sent, Lit;   // как разреженные массивы JS: false записывается в JSON как null
}
public sealed partial class QuestsData { public string Day = ""; public OMap<bool> Done = new OMap<bool>(), Once = new OMap<bool>(); public QuestActive Active; }
public sealed partial class SkinsData { public List<string> Owned = new List<string>(); public OMap<string> Hero = new OMap<string>(); }
public sealed partial class AbyssRecord { public double BestDepth, BestTime, Runs; }
// Грядка сада: пустая — Seed == null (в JSON «{}»); At — время посадки в мс (после полива сдвигается назад).
public sealed partial class PlotData { public string Seed; public double At; public bool Watered; }
public sealed partial class GardenData { public double Open = 3; public List<PlotData> Plots = new List<PlotData>(); }
public sealed partial class MountsData { public List<string> Owned = new List<string>(); public string Active; }
public sealed partial class FestData { public string Key; public double Tokens; }
// Состояние обучения (src/core/guide.js): seen — уже объявленные возможности (null до первого sync), steps — пройденные шаги.
public sealed partial class GuideData { public List<string> Seen; public OMap<double> Steps = new OMap<double>(); public double? Tour; }   // Tour — обучение-демо показано (или пропущено)

// Счётчики игрока. В JS это объект с произвольными ключами (p.stats[k]): порядок ключей — порядок первого появления.
public sealed partial class StatsData {
  public readonly OMap<double> Map = new OMap<double>();
  public StatsData() { Map["kills"] = 0; Map["deaths"] = 0; Map["runs"] = 0; Map["playTime"] = 0; }
  public StatsData(bool empty) { if (!empty) { Map["kills"] = 0; Map["deaths"] = 0; Map["runs"] = 0; Map["playTime"] = 0; } }
  public double this[string k] { get { return Map[k]; } set { Map[k] = value; } }
  public bool Has(string k) { return Map.Has(k); }
  public double Kills { get { return Map["kills"]; } set { Map["kills"] = value; } }
  public double Deaths { get { return Map["deaths"]; } set { Map["deaths"] = value; } }
  public double Runs { get { return Map["runs"]; } set { Map["runs"] = value; } }
  public double PlayTime { get { return Map["playTime"]; } set { Map["playTime"] = value; } }
}

public sealed partial class SettingsData {
  public double Sound = 0.6, Music = 0.5;
  // DevMoney — тестовый режим: монеты и zCoin не кончаются (включён на время тестирования)
  public bool AutoAttack = true, ShowDamage = true, DevUnlock, DevMoney = true;
  public string DevSeason;      // тестовый праздник: id праздника, "off" или ""; null — ключа нет
  public JObject Extra;         // настройки интерфейса (aimMode, caps, layout, textScale…): ядру не нужны, но не теряются
  public List<string> Order;    // порядок ключей загруженного сохранения
}

public sealed partial class ProfileData {
  public double SaveVersion, CreatedAt, LastSaveAt, Coins, Zcoin, Shards;
  public string ActiveHero;
  public List<string> OwnedHeroes = new List<string>();
  public OMap<HeroProgress> HeroProg = new OMap<HeroProgress>();
  public List<ItemInst> Items = new List<ItemInst>();
  public OMap<double> Stacks = new OMap<double>();
  public EquipData Equip = new EquipData();
  public List<WeaponSet> Sets = new List<WeaponSet>();
  public int ActiveSet;
  public List<string> OwnedSkills = new List<string>();
  public OMap<SkillRankData> SkillRanks = new OMap<SkillRankData>();
  public List<string> Party = new List<string>();
  public OMap<ChestPityData> ChestPity = new OMap<ChestPityData>();
  public List<ChestHistoryEntry> ChestHistory = new List<ChestHistoryEntry>();
  public double ChestOpened;
  public List<PurchaseRecord> Purchases = new List<PurchaseRecord>();
  public OMap<ClearedData> Cleared = new OMap<ClearedData>();
  public OMap<bool> FirstRewards = new OMap<bool>();
  public JObject BossPity = new JObject();
  public OMap<double> Tiers = new OMap<double>();
  public OMap<double> Bestiary = new OMap<double>();
  // Разделы codex, achieved, garden, talents, ultSel, fest после загрузки (Migrate) есть всегда; null — только если ключа нет
  // в разобранном JSON (в JS функции профиля сами создают такой раздел при первом обращении, ключ дописывается в конец).
  public OMap<double> Codex = new OMap<double>();       // справочник: встреченные виды предметов (id → 1)
  public OMap<double> Achieved = new OMap<double>();    // достижения: id → время получения в мс
  public OMap<double> Daily = new OMap<double>();       // испытание дня: ключ дня (ггггммдд) → лучшее время
  public OMap<double> Weekly = new OMap<double>();      // испытание недели: ключ недели (ггггнн) → лучший процент
  public GardenData Garden = new GardenData();
  public OMap<OMap<double>> Talents = new OMap<OMap<double>>();   // герой → талант → ранг
  public OMap<string> UltSel = new OMap<string>();      // герой → выбранная особая ульта
  public MountsData Mounts = new MountsData();
  public FestData Fest = new FestData();
  public string NetName = "";
  public RunBackupData RunBackup;
  public OMap<PetState> Pets = new OMap<PetState>();
  public string ActivePet;
  public QuestsData Quests = new QuestsData();
  public SkinsData Skins = new SkinsData();
  public AbyssRecord Abyss = new AbyssRecord();
  public double RiftWins;
  public bool TutorialDone;
  public StatsData Stats = new StatsData();
  public SettingsData Settings = new SettingsData();
  public GuideData Guide;   // появляется при первом обращении SA.Guide.state (ключ дописывается в конец)
  public JObject Extra;     // неизвестные ключи сохранения не теряются
  public List<string> Order;   // порядок ключей загруженного сохранения

  static readonly HashSet<string> Known = new HashSet<string> {
    "saveVersion", "createdAt", "lastSaveAt", "coins", "zcoin", "shards", "activeHero", "ownedHeroes", "heroProg", "items", "stacks", "equip", "sets", "activeSet",
    "ownedSkills", "skillRanks", "party", "chestPity", "chestHistory", "chestOpened", "purchases", "cleared", "firstRewards", "bossPity", "tiers", "bestiary",
    "codex", "achieved", "daily", "weekly", "garden", "talents", "ultSel", "mounts", "fest", "netName", "runBackup",
    "pets", "activePet", "quests", "skins", "abyss", "riftWins", "tutorialDone", "stats", "settings", "guide",
  };
  static readonly string[] Optional = { "codex", "achieved", "garden", "talents", "ultSel", "fest" };
  static readonly HashSet<string> KnownSettings = new HashSet<string> { "sound", "music", "autoAttack", "showDamage", "devUnlock", "devMoney", "devSeason" };

  // ---------- JSON → модель ----------
  static WeaponSet ParseSet(JObject o) { return new WeaponSet { Weapon = J.Str(o, "weapon"), Skill = J.Str(o, "skill") }; }
  static List<ExtraRoll> ParseExtras(JArray a) {
    if (a == null) return null;
    var r = new List<ExtraRoll>(a.Count);
    foreach (JObject e in a) r.Add(new ExtraRoll { K = J.Str(e, "k"), V = J.Num(e, "v") });
    return r;
  }
  static ItemInst ParseItem(JObject o) {
    return new ItemInst { Uid = J.Str(o, "uid"), Id = J.Str(o, "id"), Plus = J.Num(o, "plus"), Arch = J.Str(o, "arch"), Extras = ParseExtras(J.Arr(o, "extras")), Temp = J.Bool(o, "temp") };
  }
  static List<bool> ParseFlags(JArray a) {
    if (a == null) return null;
    var r = new List<bool>(a.Count);
    foreach (var t in a) r.Add(t.Type == JTokenType.Boolean ? (bool)t : false);
    return r;
  }
  static OMap<bool> ParseBoolMap(JObject o) {
    var r = new OMap<bool>();
    if (o != null) foreach (var p in o.Properties()) r[p.Name] = p.Value.Type == JTokenType.Boolean ? (bool)p.Value : p.Value.Type != JTokenType.Null;
    return r;
  }
  static OMap<string> ParseStrMap(JObject o) {
    var r = new OMap<string>();
    if (o != null) foreach (var kv in o.Properties()) r[kv.Name] = kv.Value.Type == JTokenType.Null ? null : (string)kv.Value;
    return r;
  }
  static List<string> KeysOf(JObject o) { var l = new List<string>(); foreach (var kv in o.Properties()) l.Add(kv.Name); return l; }

  public static ProfileData FromJObject(JObject o) {
    var p = new ProfileData {
      SaveVersion = J.Num(o, "saveVersion"), CreatedAt = J.Num(o, "createdAt"), LastSaveAt = J.Num(o, "lastSaveAt"),
      Coins = J.Num(o, "coins"), Zcoin = J.Num(o, "zcoin"), Shards = J.Num(o, "shards"), ActiveHero = J.Str(o, "activeHero"),
      OwnedHeroes = J.StrList(o, "ownedHeroes") ?? new List<string>(),
      HeroProg = J.Map(J.Obj(o, "heroProg"), (k, g) => new HeroProgress { Level = J.Num(g, "level"), Xp = J.Num(g, "xp") }),
      Stacks = J.NumMap(J.Obj(o, "stacks")),
      ActiveSet = J.Int(o, "activeSet"),
      OwnedSkills = J.StrList(o, "ownedSkills") ?? new List<string>(),
      SkillRanks = J.Map(J.Obj(o, "skillRanks"), (k, r) => new SkillRankData { Rank = J.Num(r, "rank"), Branch = J.Str(r, "branch") }),
      Party = J.StrList(o, "party") ?? new List<string>(),
      ChestOpened = J.Num(o, "chestOpened"),
      Cleared = J.Map(J.Obj(o, "cleared"), (k, c) => new ClearedData { Count = J.Num(c, "count"), Best = J.Num(c, "best") }),
      FirstRewards = ParseBoolMap(J.Obj(o, "firstRewards")),
      BossPity = J.Obj(o, "bossPity") ?? new JObject(),
      Tiers = J.NumMap(J.Obj(o, "tiers")),
      Bestiary = J.NumMap(J.Obj(o, "bestiary")),
      Codex = J.Obj(o, "codex") != null ? J.NumMap(J.Obj(o, "codex")) : null,
      Achieved = J.Obj(o, "achieved") != null ? J.NumMap(J.Obj(o, "achieved")) : null,
      Daily = J.NumMap(J.Obj(o, "daily")),
      Weekly = J.NumMap(J.Obj(o, "weekly")),
      Talents = J.Obj(o, "talents") != null ? J.Map(J.Obj(o, "talents"), (k, t) => J.NumMap(t)) : null,
      UltSel = J.Obj(o, "ultSel") != null ? ParseStrMap(J.Obj(o, "ultSel")) : null,
      NetName = J.Str(o, "netName") ?? "",
      Pets = J.Map(J.Obj(o, "pets"), (k, s) => new PetState { Lvl = J.Num(s, "lvl") }),
      ActivePet = J.Str(o, "activePet"), RiftWins = J.Num(o, "riftWins"), TutorialDone = J.Bool(o, "tutorialDone"),
      Order = KeysOf(o),
    };
    var items = J.Arr(o, "items");
    if (items != null) foreach (JObject i in items) p.Items.Add(ParseItem(i));
    var eq = J.Obj(o, "equip");
    p.Equip = new EquipData { Weapon = J.Str(eq, "weapon"), Armor = J.Str(eq, "armor"), Helmet = J.Str(eq, "helmet") };
    p.Equip.HasHelmet = eq != null && eq.Property("helmet") != null;
    var sets = J.Arr(o, "sets");
    if (sets != null) foreach (JObject s in sets) p.Sets.Add(ParseSet(s));
    var pity = J.Obj(o, "chestPity");
    if (pity != null) foreach (var kv in pity.Properties()) { var c = kv.Value as JObject; if (c != null) p.ChestPity[kv.Name] = new ChestPityData { Rare = J.Num(c, "rare"), Epic = J.Num(c, "epic") }; }
    var hist = J.Arr(o, "chestHistory");
    if (hist != null) foreach (JObject h in hist) p.ChestHistory.Add(new ChestHistoryEntry { T = J.Num(h, "t"), Type = J.Str(h, "type"), Id = J.Str(h, "id"), Rarity = J.Str(h, "rarity") });
    var pur = J.Arr(o, "purchases");
    if (pur != null) foreach (JObject h in pur) p.Purchases.Add(new PurchaseRecord { OrderId = J.Str(h, "orderId"), Sku = J.Str(h, "sku"), Zc = J.Num(h, "zc"), T = J.Num(h, "t") });
    var gd = J.Obj(o, "garden");
    p.Garden = null;
    if (gd != null) {
      p.Garden = new GardenData { Open = J.Num(gd, "open") };
      var plots = J.Arr(gd, "plots");
      if (plots != null) foreach (var t in plots) { var pl = t as JObject; p.Garden.Plots.Add(new PlotData { Seed = J.Str(pl, "seed"), At = J.Num(pl, "at"), Watered = J.Bool(pl, "watered") }); }
    }
    var mo = J.Obj(o, "mounts");
    p.Mounts = new MountsData { Owned = J.StrList(mo, "owned") ?? new List<string>(), Active = J.Str(mo, "active") };
    var fe = J.Obj(o, "fest");
    p.Fest = fe != null ? new FestData { Key = J.Str(fe, "key"), Tokens = J.Num(fe, "tokens") } : null;
    var rb = J.Obj(o, "runBackup");
    if (rb != null) {
      p.RunBackup = new RunBackupData {
        ActiveSet = J.Int(rb, "activeSet"), Armor = J.Str(rb, "armor"), Helmet = J.Str(rb, "helmet"), Coins = J.Num(rb, "coins"), Shards = J.Num(rb, "shards"),
        HasArmor = rb.Property("armor") != null, HasHelmet = rb.Property("helmet") != null, HasCoins = rb.Property("coins") != null, HasShards = rb.Property("shards") != null,
      };
      var bs = J.Arr(rb, "sets");
      if (bs != null) foreach (JObject s in bs) p.RunBackup.Sets.Add(ParseSet(s));
      var st0 = J.Obj(rb, "stacks");
      if (st0 != null) p.RunBackup.Stacks = J.NumMap(st0);
    }
    var q = J.Obj(o, "quests");
    p.Quests = new QuestsData { Day = J.Str(q, "day") ?? "", Done = ParseBoolMap(J.Obj(q, "done")), Once = ParseBoolMap(J.Obj(q, "once")) };
    var a = J.Obj(q, "active");
    if (a != null) {
      p.Quests.Active = new QuestActive { Id = J.Str(a, "id"), Step = J.Num(a, "step"), Can = J.Bool(a, "can"), Beds = ParseFlags(J.Arr(a, "beds")), Sent = ParseFlags(J.Arr(a, "sent")), Lit = ParseFlags(J.Arr(a, "lit")) };
      if (a.Property("carry") != null) p.Quests.Active.Carry = J.Bool(a, "carry");
    }
    var sk = J.Obj(o, "skins");
    p.Skins = new SkinsData { Owned = J.StrList(sk, "owned") ?? new List<string>(), Hero = ParseStrMap(J.Obj(sk, "hero")) };
    var ab = J.Obj(o, "abyss");
    p.Abyss = new AbyssRecord { BestDepth = J.Num(ab, "bestDepth"), BestTime = J.Num(ab, "bestTime"), Runs = J.Num(ab, "runs") };
    p.Stats = new StatsData(true);
    var st = J.Obj(o, "stats");
    if (st != null) foreach (var kv in st.Properties()) p.Stats.Map[kv.Name] = kv.Value.Type == JTokenType.Null ? 0 : (double)kv.Value;
    var se = J.Obj(o, "settings");
    p.Settings = new SettingsData {
      Sound = J.Num(se, "sound"), Music = J.Num(se, "music"), AutoAttack = J.Bool(se, "autoAttack"), ShowDamage = J.Bool(se, "showDamage"), DevUnlock = J.Bool(se, "devUnlock"), DevMoney = J.Bool(se, "devMoney"),
      DevSeason = J.Str(se, "devSeason"),
    };
    if (se != null) {
      p.Settings.Order = KeysOf(se);
      foreach (var kv in se.Properties()) if (!KnownSettings.Contains(kv.Name)) { if (p.Settings.Extra == null) p.Settings.Extra = new JObject(); p.Settings.Extra[kv.Name] = kv.Value.DeepClone(); }
    }
    var gu = J.Obj(o, "guide");
    if (gu != null) p.Guide = new GuideData { Seen = J.StrList(gu, "seen"), Steps = J.NumMap(J.Obj(gu, "steps")), Tour = gu["tour"] != null && gu["tour"].Type != JTokenType.Null ? (double?)(double)gu["tour"] : null };
    foreach (var kv in o.Properties()) if (!Known.Contains(kv.Name)) { if (p.Extra == null) p.Extra = new JObject(); p.Extra[kv.Name] = kv.Value.DeepClone(); }
    return p;
  }

  // ---------- модель → JSON ----------
  static JObject SetJ(WeaponSet s) { return new JObject { ["weapon"] = J.ValOrNull(s.Weapon), ["skill"] = J.ValOrNull(s.Skill) }; }
  static JArray SetsJ(List<WeaponSet> l) { var a = new JArray(); foreach (var s in l) a.Add(SetJ(s)); return a; }
  static JArray StrsJ(List<string> l) { var a = new JArray(); foreach (var s in l) a.Add(J.ValOrNull(s)); return a; }
  static JArray FlagsJ(List<bool> l) { var a = new JArray(); foreach (var b in l) a.Add(b ? new JValue(true) : JValue.CreateNull()); return a; }
  static JObject BoolsJ(OMap<bool> m) { var o = new JObject(); foreach (var kv in m) o[kv.Key] = new JValue(kv.Value); return o; }
  static JObject StrMapJ(OMap<string> m) { var o = new JObject(); foreach (var kv in m) o[kv.Key] = J.ValOrNull(kv.Value); return o; }
  // Числовой словарь в порядке ключей объекта JS: сначала целые ключи по возрастанию (ключи дня и недели), затем остальные по порядку вставки.
  static JObject NumsJ(OMap<double> m) {
    var o = new JObject();
    foreach (var k in J.JsKeyOrder(m.Keys)) o[k] = J.Val(m[k]);
    return o;
  }

  static JObject ItemJ(ItemInst i) {
    var o = new JObject { ["uid"] = J.ValOrNull(i.Uid), ["id"] = J.ValOrNull(i.Id), ["plus"] = J.Val(i.Plus) };
    if (i.Arch != null) o["arch"] = i.Arch;
    if (i.Extras != null) {
      var a = new JArray();
      foreach (var e in i.Extras) a.Add(new JObject { ["k"] = e.K, ["v"] = J.Val(e.V) });
      o["extras"] = a;
    }
    if (i.Temp) o["temp"] = true;
    return o;
  }

  static JToken QuestActiveJ(QuestActive a) {
    if (a == null) return JValue.CreateNull();
    var o = new JObject { ["id"] = a.Id, ["step"] = J.Val(a.Step) };
    if (a.Carry != null) o["carry"] = a.Carry.Value;
    if (a.Can) o["can"] = true;
    if (a.Beds != null) o["beds"] = FlagsJ(a.Beds);
    if (a.Sent != null) o["sent"] = FlagsJ(a.Sent);
    if (a.Lit != null) o["lit"] = FlagsJ(a.Lit);
    return o;
  }

  static JToken RunBackupJ(RunBackupData b) {
    if (b == null) return JValue.CreateNull();
    var o = new JObject { ["sets"] = SetsJ(b.Sets), ["activeSet"] = b.ActiveSet };
    if (b.HasArmor) o["armor"] = J.ValOrNull(b.Armor);
    if (b.HasHelmet) o["helmet"] = J.ValOrNull(b.Helmet);
    if (b.HasCoins) o["coins"] = J.Val(b.Coins);
    if (b.HasShards) o["shards"] = J.Val(b.Shards);
    if (b.Stacks != null) o["stacks"] = NumsJ(b.Stacks);
    return o;
  }

  // Ключи в порядке загруженного сохранения, новые — в конец (как у объекта JS после миграции).
  static JObject Reorder(JObject canon, List<string> order) {
    if (order == null || order.Count == 0) return canon;
    var r = new JObject();
    foreach (var k in order) {
      var prop = canon.Property(k);
      if (prop == null) continue;
      prop.Remove(); r.Add(prop);
    }
    foreach (var prop in new List<JProperty>(canon.Properties())) { prop.Remove(); r.Add(prop); }
    return r;
  }

  JObject SettingsJ() {
    var s = Settings;
    var o = new JObject { ["sound"] = J.Val(s.Sound), ["music"] = J.Val(s.Music), ["autoAttack"] = s.AutoAttack, ["showDamage"] = s.ShowDamage, ["devUnlock"] = s.DevUnlock, ["devMoney"] = s.DevMoney };
    if (s.DevSeason != null) o["devSeason"] = s.DevSeason;
    if (s.Extra != null) foreach (var kv in s.Extra.Properties()) o[kv.Name] = kv.Value.DeepClone();
    return Reorder(o, s.Order);
  }

  public JObject ToJObject() {
    var heroProg = new JObject();
    foreach (var kv in HeroProg) heroProg[kv.Key] = new JObject { ["level"] = J.Val(kv.Value.Level), ["xp"] = J.Val(kv.Value.Xp) };
    var items = new JArray();
    foreach (var i in Items) items.Add(ItemJ(i));
    var equip = new JObject { ["weapon"] = J.ValOrNull(Equip.Weapon), ["armor"] = J.ValOrNull(Equip.Armor) };
    if (Equip.HasHelmet) equip["helmet"] = J.ValOrNull(Equip.Helmet);
    var ranks = new JObject();
    foreach (var kv in SkillRanks) { var r = new JObject { ["rank"] = J.Val(kv.Value.Rank) }; if (kv.Value.Branch != null) r["branch"] = kv.Value.Branch; ranks[kv.Key] = r; }
    var pity = new JObject();
    foreach (var kv in ChestPity) pity[kv.Key] = new JObject { ["rare"] = J.Val(kv.Value.Rare), ["epic"] = J.Val(kv.Value.Epic) };
    var hist = new JArray();
    foreach (var h in ChestHistory) hist.Add(new JObject { ["t"] = J.Val(h.T), ["type"] = h.Type, ["id"] = h.Id, ["rarity"] = h.Rarity });
    var pur = new JArray();
    foreach (var h in Purchases) pur.Add(new JObject { ["orderId"] = h.OrderId, ["sku"] = h.Sku, ["zc"] = J.Val(h.Zc), ["t"] = J.Val(h.T) });
    var cleared = new JObject();
    foreach (var kv in Cleared) cleared[kv.Key] = new JObject { ["count"] = J.Val(kv.Value.Count), ["best"] = J.Val(kv.Value.Best) };
    var plots = new JArray();
    if (Garden != null) foreach (var pl in Garden.Plots) plots.Add(string.IsNullOrEmpty(pl.Seed) ? new JObject() : new JObject { ["seed"] = pl.Seed, ["at"] = J.Val(pl.At), ["watered"] = pl.Watered });
    var talents = new JObject();
    if (Talents != null) foreach (var kv in Talents) talents[kv.Key] = NumsJ(kv.Value);
    var pets = new JObject();
    foreach (var kv in Pets) pets[kv.Key] = new JObject { ["lvl"] = J.Val(kv.Value.Lvl) };

    var o = new JObject {
      ["saveVersion"] = J.Val(SaveVersion), ["createdAt"] = J.Val(CreatedAt), ["lastSaveAt"] = J.Val(LastSaveAt),
      ["coins"] = J.Val(Coins), ["zcoin"] = J.Val(Zcoin), ["shards"] = J.Val(Shards),
      ["activeHero"] = J.ValOrNull(ActiveHero), ["ownedHeroes"] = StrsJ(OwnedHeroes), ["heroProg"] = heroProg,
      ["items"] = items, ["stacks"] = NumsJ(Stacks),
      ["equip"] = equip,
      ["sets"] = SetsJ(Sets), ["activeSet"] = ActiveSet,
      ["ownedSkills"] = StrsJ(OwnedSkills), ["skillRanks"] = ranks,
      ["party"] = StrsJ(Party), ["chestPity"] = pity, ["chestHistory"] = hist, ["chestOpened"] = J.Val(ChestOpened), ["purchases"] = pur,
      ["cleared"] = cleared, ["firstRewards"] = BoolsJ(FirstRewards), ["bossPity"] = BossPity.DeepClone(), ["tiers"] = NumsJ(Tiers), ["bestiary"] = NumsJ(Bestiary),
      ["codex"] = Codex != null ? NumsJ(Codex) : null, ["achieved"] = Achieved != null ? NumsJ(Achieved) : null, ["daily"] = NumsJ(Daily), ["weekly"] = NumsJ(Weekly),
      ["garden"] = Garden != null ? new JObject { ["open"] = J.Val(Garden.Open), ["plots"] = plots } : null,
      ["talents"] = Talents != null ? talents : null, ["ultSel"] = UltSel != null ? StrMapJ(UltSel) : null,
      ["mounts"] = new JObject { ["owned"] = StrsJ(Mounts.Owned), ["active"] = J.ValOrNull(Mounts.Active) },
      ["fest"] = Fest != null ? new JObject { ["key"] = J.ValOrNull(Fest.Key), ["tokens"] = J.Val(Fest.Tokens) } : null,
      ["netName"] = J.ValOrNull(NetName),
      ["runBackup"] = RunBackupJ(RunBackup),
      ["pets"] = pets, ["activePet"] = J.ValOrNull(ActivePet),
      ["quests"] = new JObject { ["day"] = Quests.Day, ["done"] = BoolsJ(Quests.Done), ["once"] = BoolsJ(Quests.Once), ["active"] = QuestActiveJ(Quests.Active) },
      ["skins"] = new JObject { ["owned"] = StrsJ(Skins.Owned), ["hero"] = StrMapJ(Skins.Hero) },
      ["abyss"] = new JObject { ["bestDepth"] = J.Val(Abyss.BestDepth), ["bestTime"] = J.Val(Abyss.BestTime), ["runs"] = J.Val(Abyss.Runs) },
      ["riftWins"] = J.Val(RiftWins), ["tutorialDone"] = TutorialDone,
      ["stats"] = NumsJ(Stats.Map),
      ["settings"] = SettingsJ(),
    };
    foreach (var k in Optional) if (o[k].Type == JTokenType.Null) o.Remove(k);
    if (Guide != null) { o["guide"] = new JObject { ["seen"] = Guide.Seen == null ? (JToken)JValue.CreateNull() : StrsJ(Guide.Seen), ["steps"] = NumsJ(Guide.Steps) }; if (Guide.Tour != null) o["guide"]["tour"] = J.Val(Guide.Tour.Value); }
    if (Extra != null) foreach (var kv in Extra.Properties()) o[kv.Name] = kv.Value.DeepClone();
    return Reorder(o, Order);
  }

  public string ToJson() { return ToJObject().ToString(Formatting.None); }
}

}
