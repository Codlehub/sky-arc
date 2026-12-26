// Сохранение игрока и экономика (покупка, продажа, крафт, улучшение, опыт, таланты, сад, маунты, праздники) — порт src/core/profile.js.
// Хранилище подключается снаружи (IStorage: PlayerPrefs/файл в Unity).
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class HeroStatsData { public double MaxHp, Def, DmgMul, Speed, Armor; }
public sealed partial class ShopEntry { public string Id; public double Price; }
public sealed partial class ItemUpgradeCost { public double Coins, N; public string Mat; }
public sealed partial class DismantleGainData { public string Mat; public double N; }
public sealed partial class SkillPowerData { public double Rank, Mult = 1, Area = 1, Cd = 1; public string Branch; }
public sealed partial class SkillCost { public double Tokens, Coins, N; public string Mat; }
public sealed partial class ChestPool {
  public List<string> Common = new List<string>(), Uncommon = new List<string>(), Rare = new List<string>(), Epic = new List<string>();
  public List<string> Of(string r) { return r == "epic" ? Epic : r == "rare" ? Rare : r == "uncommon" ? Uncommon : Common; }
}
public sealed partial class ChestDrop { public string Kind, Id, Rarity; public double N, W, Chance; }
public sealed partial class ChestDropList { public List<ChestDrop> List; public string Forced; }
public sealed partial class ChestResult { public string Err, Kind, Id, Rarity; public double N; public List<ChestDrop> List; }
public sealed partial class PetPower { public double Lvl, Mul, Cd; }
public sealed partial class PetCost { public double Feed, Coins; }
public sealed partial class TalentPointsData { public double Total, Spent, Free; }
// Состояние грядки: закрыта (Locked, Price) / пусто (Empty) / растёт (Seed, K 0…1, Left — осталось мс) / созрело (Ripe).
// Price у закрытой грядки вне таблицы цен — NaN (в JS undefined).
public sealed partial class PlotStateData { public bool Locked, Empty, Ripe, Watered; public double Price, K, Left; public string Seed; }
// Строка урожая: предмет {Id, N} либо монеты {Coins} (IsCoins).
public sealed partial class HarvestItem { public string Id; public double N, Coins; public bool IsCoins; }
public sealed partial class HarvestResult { public string Err, Seed; public List<HarvestItem> Out; }
// Идущий праздник: Key — «id-год начала» (жетоны живут, пока ключ тот же).
public sealed partial class SeasonInfo { public string Id, Key; public SeasonDef Def; }

public static partial class ProfileService {
  public const int SAVE_VERSION = 2;
  public const string KEY = "skyarc2d_save";
  public const int INV_CAP = 40;
  public const int MAX_LEVEL = 35;

  static GameData D;   // игровые данные (SA.DATA)
  public static void Init(GameData data) { D = data; }

  public static ProfileData Fresh() {
    var p = new ProfileData {
      SaveVersion = SAVE_VERSION, CreatedAt = U.NowMs(), LastSaveAt = 0,
      Coins = 0, Zcoin = 0, Shards = 0,
      ActiveHero = "hunter",
    };
    p.OwnedHeroes.Add("hunter");
    p.HeroProg["hunter"] = new HeroProgress { Level = 1, Xp = 0 };
    p.Stacks["potion_s"] = 2;
    p.Sets.Add(new WeaponSet()); p.Sets.Add(new WeaponSet());
    for (int i = 0; i < PLOTS; i++) p.Garden.Plots.Add(new PlotData());
    // devMoney — тестовый режим: монеты и zCoin не кончаются (включён на время тестирования)
    var w = AddInstance(p, D.Heroes["hunter"].StartWeapon);
    var a = AddInstance(p, "a_cloak");
    p.Sets[0].Weapon = w.Uid; p.Equip.Weapon = w.Uid; p.Equip.Armor = a.Uid;
    return p;
  }

  // Миграции: каждая версия добавляет поля со значениями по умолчанию, ничего не теряя.
  public static ProfileData Migrate(JObject p) {
    var bas = Fresh().ToJObject();
    double had = U.Or(J.Num(p, "saveVersion"), 1);
    foreach (var kv in bas.Properties()) if (p.Property(kv.Name) == null) p[kv.Name] = kv.Value.DeepClone();
    FillMissing(p, bas, "settings");
    FillMissing(p, bas, "stats");
    if (had < 2) {
      // v1 → v2: общий уровень становится уровнем каждого купленного героя, активный навык — навыком комплекта 1
      var prog = (JObject)p["heroProg"];
      string active = J.Str(p, "activeHero");
      foreach (var id in J.StrList(p, "ownedHeroes")) prog[id] = new JObject { ["level"] = J.Val(U.Or(J.Num(p, "level"), 1)), ["xp"] = J.Val(id == active ? J.Num(p, "xp") : 0) };
      p["sets"] = new JArray(
        new JObject { ["weapon"] = J.ValOrNull(J.Str(J.Obj(p, "equip"), "weapon")), ["skill"] = J.ValOrNull(string.IsNullOrEmpty(J.Str(p, "activeSkill")) ? null : J.Str(p, "activeSkill")) },
        new JObject { ["weapon"] = JValue.CreateNull(), ["skill"] = JValue.CreateNull() });
      p["activeSet"] = 0;
      p.Remove("level"); p.Remove("xp"); p.Remove("activeSkill");
      var pity = J.Obj(p, "chestPity");
      if (pity != null) {
        var fl = J.Get(pity, "floor"); var pr = J.Get(pity, "premium");
        if (pr != null || fl != null) p["chestPity"] = new JObject { ["premium"] = (fl ?? pr).DeepClone() };
      }
    }
    var d = ProfileData.FromJObject(p);
    d.SaveVersion = SAVE_VERSION;
    foreach (var id in d.OwnedHeroes) if (d.HeroProg[id] == null) d.HeroProg[id] = new HeroProgress { Level = 1, Xp = 0 };
    if (ItemByUid(d, d.Equip.Weapon) == null) {
      var w = d.Items.Find((i) => D.Weapons[i.Id] != null) ?? AddInstance(d, "w_novice_sword");
      d.Equip.Weapon = w.Uid; d.Sets[0].Weapon = w.Uid; d.ActiveSet = 0;
    }
    return d;
  }
  // «for (k in base.sec) if (p.sec[k] === undefined) p.sec[k] = base.sec[k]»; p.sec === null в JS — ошибка (загрузка начнёт новый профиль).
  static void FillMissing(JObject p, JObject bas, string sec) {
    var src = J.Obj(bas, sec); var dst = p[sec] as JObject;
    if (dst == null) {
      if (p[sec] == null || p[sec].Type == JTokenType.Null) throw new InvalidOperationException("save: " + sec + " is null");
      return;
    }
    foreach (var kv in src.Properties()) if (dst.Property(kv.Name) == null) dst[kv.Name] = kv.Value.DeepClone();
  }

  // Две последние копии: KEY — текущая, PREV — предыдущая. BAD — повреждённая запись: её не затираем, вдруг её удастся разобрать.
  public const string PREV = KEY + "_prev", BAD = KEY + "_bad";
  // Чем кончилась загрузка: "" — обычная, "restored" — взята предыдущая копия, "lost" — обе копии не читаются.
  public static string LoadNote = "";
  sealed class SaveRead { public ProfileData P; public string Raw; }   // P == null — запись повреждена
  // null — записи нет.
  static SaveRead ReadSave(IStorage storage, string key) {
    string raw = null;
    try {
      raw = storage.Get(key);
      if (string.IsNullOrEmpty(raw)) return null;
      var p = Migrate(ParseSave(raw));
      // игру закрыли во время забега: действуют правила поражения (теряется только новое оружие забега)
      if (p.RunBackup != null) EndRun(p, false);
      return new SaveRead { P = p, Raw = raw };
    } catch (Exception e) { U.Warn("save load failed: " + e); return new SaveRead { Raw = raw }; }
  }
  public static ProfileData Load(IStorage storage) {
    LoadNote = "";
    var a = ReadSave(storage, KEY);
    if (a != null && a.P != null) return ApplyDev(a.P);
    var b = ReadSave(storage, PREV);
    if (a == null && b == null) return ApplyDev(Fresh());
    bool ok = b != null && b.P != null;
    string bad = a != null ? a.Raw : ok ? null : b.Raw;
    if (!string.IsNullOrEmpty(bad)) Write(storage, BAD, bad);
    LoadNote = ok ? "restored" : "lost";
    if (a == null || !string.IsNullOrEmpty(a.Raw)) Write(storage, KEY, ok ? b.Raw : "");   // испорченная запись не должна стать предыдущей копией
    return ApplyDev(ok ? b.P : Fresh());
  }
  // Записать и прочитать обратно: true — данные точно в хранилище (диск может отказать молча).
  static bool Write(IStorage storage, string key, string text) {
    try { storage.Set(key, text); return (storage.Get(key) ?? "") == text; } catch (Exception e) { U.Warn("save failed: " + key + " " + e); return false; }
  }
  // Заменить текущее сохранение, прежнее становится предыдущей копией.
  public static bool Put(IStorage storage, string text) {
    string cur = null;
    try { cur = storage.Get(KEY); } catch (Exception) { /* не читается — предыдущая копия остаётся */ }
    if (!string.IsNullOrEmpty(cur) && cur != text) Write(storage, PREV, cur);
    return Write(storage, KEY, text);
  }
  // JSON.parse сохранения: текст после значения и значение-не-объект (null, число, строка, массив) — ошибка, как в profile.js.
  static JObject ParseSave(string raw) {
    JToken t;
    using (var r = new JsonTextReader(new StringReader(raw)) { DateParseHandling = DateParseHandling.None }) {
      t = JToken.ReadFrom(r);
      while (r.Read()) if (r.TokenType != JsonToken.Comment) throw new JsonReaderException("save: лишний текст после JSON");
    }
    var o = t as JObject;
    if (o == null) { throw new InvalidOperationException("save: не объект"); }
    return o;
  }
  // Тестовый режим «бесконечные деньги»: кошелёк всегда полон.
  public static ProfileData ApplyDev(ProfileData p) {
    if (D.Sys.BuildRelease) { p.Settings.DevMoney = false; p.Settings.DevUnlock = false; p.Settings.DevSeason = ""; return p; }   // в выпуске тестовых режимов нет
    if (p.Settings != null && p.Settings.DevMoney) { if (p.Coins < 9000000) p.Coins = 9999999; if (p.Zcoin < 9000000) p.Zcoin = 9999999; }
    return p;
  }
  // true — сохранение точно записано.
  public static bool Save(ProfileData p, IStorage storage) {
    var was = p.LastSaveAt;
    p.LastSaveAt = U.NowMs();
    bool ok = false;
    try { ok = Put(storage, p.ToJson()); } catch (Exception e) { U.Warn("save failed: " + e); }
    if (!ok) p.LastSaveAt = was;
    return ok;
  }
  public static ProfileData Reset(IStorage storage) { foreach (var k in new[] { PREV, BAD, KEY }) Write(storage, k, ""); LoadNote = ""; return Fresh(); }

  // ---------- предметы ----------
  public static ItemDef ItemDefOf(string id) {
    return (ItemDef)D.Weapons[id] ?? (ItemDef)D.Armor[id] ?? (ItemDef)D.Consumables[id] ?? (ItemDef)D.Materials[id] ?? (ItemDef)D.Pickups[id] ?? D.Seeds[id];
  }
  public static string ItemKind(string id) {
    if (D.Weapons[id] != null) return "weapon";
    if (D.Armor[id] != null) return "armor";
    if (D.Consumables[id] != null) return "consumable";
    if (D.Materials[id] != null) return "material";
    if (D.Pickups[id] != null) return "pickup";   // предметы забега: срабатывают сразу при подборе
    if (D.Seeds[id] != null) return "seed";       // семена для сада хаба
    return null;
  }
  public static ItemInst ItemByUid(ProfileData p, string uid) { return p.Items.Find((i) => i.Uid == uid); }
  public static ItemInst AddInstance(ProfileData p, string id) {
    var inst = new ItemInst { Uid = U.Uid("i"), Id = id, Plus = 0 };
    p.Items.Add(inst);
    if (p.Codex == null) p.Codex = new OMap<double>();
    p.Codex[id] = 1;   // справочник: вид предмета встречен
    return inst;
  }
  // ---------- справочник и достижения ----------
  public static bool CodexHas(ProfileData p, string id) { return (p.Codex != null && U.Truthy(p.Codex[id])) || p.Items.Exists((i) => i.Id == id); }
  public static double AchieveValue(ProfileData p, AchievementDef a) {
    switch (a.Kind) {
      case "stat": return U.Or(p.Stats[a.Key], 0);
      case "cleared": return p.Cleared[a.Key] != null ? 1 : 0;
      case "bosses": { int n = 0; foreach (var id in D.Bosses.Keys) if (U.Truthy(p.Bestiary[id])) n++; return n; }
      case "abyss": return p.Abyss != null ? U.Or(p.Abyss.BestDepth, 0) : 0;
      case "codexW": { int n = 0; foreach (var id in D.Weapons.Keys) if (CodexHas(p, id)) n++; return n; }
      case "codexA": { int n = 0; foreach (var id in D.Armor.Keys) if (CodexHas(p, id)) n++; return n; }
      case "plus": { double m = 0; foreach (var i in p.Items) m = Math.Max(m, i.Plus); return m; }
      case "heroes": return p.OwnedHeroes.Count;
    }
    return 0;
  }
  // Разовая награда монетами: остаётся и после поражения — прибавляется и к сумме, до которой откатывает EndRun.
  public static void AddKeptCoins(ProfileData p, double n) {
    p.Coins += n;
    if (p.RunBackup != null && p.RunBackup.HasCoins) p.RunBackup.Coins += n;
  }
  // То же для складываемых предметов (жетоны, зелья).
  public static void AddKeptStack(ProfileData p, string id, double n) {
    p.Stacks[id] = U.Or(p.Stacks[id], 0) + n;
    if (p.RunBackup != null && p.RunBackup.Stacks != null) p.RunBackup.Stacks[id] = U.Or(p.RunBackup.Stacks[id], 0) + n;
  }
  // Новые выполненные достижения: награда сразу на счёт; возвращает список полученных.
  public static List<AchievementDef> CheckAchievements(ProfileData p) {
    var got = new List<AchievementDef>();
    if (p.Achieved == null) p.Achieved = new OMap<double>();
    if (D.Sys.Achievements == null) return got;
    foreach (var a in D.Sys.Achievements) {
      if (U.Truthy(p.Achieved[a.Id]) || AchieveValue(p, a) < a.Need) continue;
      p.Achieved[a.Id] = U.NowMs();
      if (U.Truthy(a.Coins)) AddKeptCoins(p, a.Coins);
      if (U.Truthy(a.Zcoin)) p.Zcoin += a.Zcoin;
      got.Add(a);
    }
    return got;
  }
  // Случайные свойства оружия из сундука, стража или босса: архетип и добавки по редкости.
  public static WeaponRoll RollWeapon(string id, Func<double> rnd) {
    var def = D.Weapons[id]; var S = D.Sys;
    var archs = S.Archetypes[def.Cls].Keys;
    double n = S.ExtrasByRarity[def.Rarity];
    var pool = new List<ExtraDef>(S.Extras);
    var extras = new List<ExtraRoll>();
    for (int i = 0; i < n && pool.Count > 0; i++) {
      int at = (int)Math.Floor(rnd() * pool.Count);
      var e = pool[at]; pool.RemoveAt(at);
      extras.Add(new ExtraRoll { K = e.K, V = e.Min + Math.Floor(rnd() * (e.Max - e.Min + 1)) });
    }
    return new WeaponRoll { Arch = archs[(int)Math.Floor(rnd() * archs.Count)], Extras = extras };
  }
  // Добавить предмет любого типа. Возвращает false, если инвентарь полон.
  public static bool AddItem(ProfileData p, string id, double n = 1) {
    n = U.Or(n, 1);
    string k = ItemKind(id);
    if (k == "weapon" || k == "armor") {
      for (int i = 0; i < n; i++) {
        if (p.Items.Count >= INV_CAP) return false;
        AddInstance(p, id);
      }
      return true;
    }
    if (k != null) { p.Stacks[id] = U.Or(p.Stacks[id], 0) + n; return true; }
    return false;
  }
  // Оружие-находка: с уже определёнными свойствами; temp — временная добыча до успешного выхода.
  // force — без проверки места на складе (оружие в руках в данже, место освободится при выходе)
  public static ItemInst AddWeaponDrop(ProfileData p, string id, WeaponRoll roll, bool temp, bool force = false) {
    if (p.Items.Count >= INV_CAP && !force) return null;
    var inst = AddInstance(p, id);
    if (roll != null) { inst.Arch = roll.Arch; inst.Extras = roll.Extras; }
    if (temp) inst.Temp = true;
    return inst;
  }
  public static double Count(ProfileData p, string id) { return U.Or(p.Stacks[id], 0); }
  public static bool Take(ProfileData p, string id, double n) {
    if (Count(p, id) < n) return false;
    // «p.stacks[id] -= n»: если записи нет (n = 0), в JS получается NaN
    p.Stacks[id] = (p.Stacks.Has(id) ? p.Stacks[id] : double.NaN) - n; return true;
  }

  // Архетип экземпляра: свойства, записанные за предметом, иначе базовый тип класса.
  public static ArchetypeDef ArchOf(ItemInst inst) {
    var def = D.Weapons[inst.Id]; var t = D.Sys.Archetypes[def.Cls];
    return t[inst.Arch] ?? t[def.Arch] ?? t["a"];
  }
  public static WeaponStats WeaponStatsOf(ProfileData p, ItemInst inst = null) {
    inst = inst ?? ItemByUid(p, p.Equip.Weapon);
    var def = D.Weapons[inst.Id];
    var cls = D.Classes[def.Cls];
    var A = ArchOf(inst);
    var ex = new OMap<double>();
    if (inst.Extras != null) foreach (var e in inst.Extras) ex[e.K] = e.V;
    double atk = U.Round(def.Atk * (1 + D.Upgrade.AtkPerLevel * inst.Plus) * (1 + ex["atkPct"] / 100));
    var props = A.Props.Clone();
    if (U.Truthy(ex["leech"])) props.Lifesteal = Math.Min(0.08, props.Lifesteal + ex["leech"] / 100);
    return new WeaponStats {
      Id = inst.Id, Def = def, Cls = cls, ClsId = def.Cls, El = def.El, Atk = atk, Plus = (int)inst.Plus,
      Mode = A.Mode, Charged = A.Charged, Thrown = A.Thrown, Arch = A.Name, ArchSkill = A.Skill, Props = props,
      SpeedK = U.Or(A.Speed, 1) * (1 - ex["haste"] / 100), CritBonus = ex["crit"] / 100,
    };
  }
  public static ArmorDef ArmorDefOf(ProfileData p) {
    var inst = ItemByUid(p, p.Equip.Armor);
    return inst != null ? D.Armor[inst.Id] : null;
  }
  // Шлем — броня со slot: 'head'; надевается отдельно от брони на тело.
  public static bool IsHelmet(string id) { var a = D.Armor[id]; return a != null && a.Slot == "head"; }
  public static ArmorDef HelmetDefOf(ProfileData p) {
    var inst = ItemByUid(p, p.Equip.Helmet);
    return inst != null ? D.Armor[inst.Id] : null;
  }
  // Надеть броню или шлем в свой слот.
  public static bool Wear(ProfileData p, string uid) {
    var inst = ItemByUid(p, uid);
    if (inst == null || D.Armor[inst.Id] == null) return false;
    if (IsHelmet(inst.Id)) p.Equip.Helmet = uid; else p.Equip.Armor = uid;
    return true;
  }

  // ---------- комплекты: два набора «оружие + особый навык» ----------
  public static void SetWeapon(ProfileData p, int slot, string uid) {
    var other = p.Sets[1 - slot];
    if (other.Weapon == uid) other.Weapon = p.Sets[slot].Weapon;
    p.Sets[slot].Weapon = uid;
    if (slot == p.ActiveSet) SyncEquip(p);
    else if (string.IsNullOrEmpty(p.Sets[p.ActiveSet].Weapon)) SyncEquip(p);
  }
  public static void SetSkill(ProfileData p, int slot, string sid) { p.Sets[slot].Skill = sid; }
  static void SyncEquip(ProfileData p) {
    if (!string.IsNullOrEmpty(p.Sets[p.ActiveSet].Weapon)) p.Equip.Weapon = p.Sets[p.ActiveSet].Weapon;
  }
  public static bool SetActiveSet(ProfileData p, int slot) {
    if (string.IsNullOrEmpty(p.Sets[slot].Weapon) || ItemByUid(p, p.Sets[slot].Weapon) == null) return false;
    p.ActiveSet = slot;
    SyncEquip(p);
    return true;
  }
  // Почему выбранный навык нельзя применить в этом комплекте (null — можно).
  public static string SkillIssue(ProfileData p, string sid, int slot) {
    var hero = D.Heroes[p.ActiveHero]; var def = D.Skills[sid];
    if (def == null) return T("Навык не найден");
    var inst = ItemByUid(p, p.Sets[slot].Weapon);
    if (inst == null) return null;
    string cls = D.Weapons[inst.Id].Cls;
    if (def.Req != null && def.Req.Count > 0 && !def.Req.Contains(cls)) return T("Не подходит к оружию: ") + D.Classes[cls].Name;
    if (!string.IsNullOrEmpty(def.Arch) && ArchOf(inst).Skill != sid) return T("Нужно оружие типа «") + D.Sys.Archetypes[cls][def.Arch].Name + "»";
    if (!HasSkill(p, sid) && !(!string.IsNullOrEmpty(def.Arch) && ArchOf(inst).Skill == sid)) return T("Навык не открыт");
    return hero != null ? null : T("Нет героя");
  }
  public static bool HasSkill(ProfileData p, string sid) {
    var hero = D.Heroes[p.ActiveHero];
    return sid == hero.Special || (hero.Extra != null && hero.Extra.Contains(sid)) || (hero.Alt != null && hero.Alt.Contains(sid) && AltOpen(p, hero.Id, sid)) || p.OwnedSkills.Contains(sid);
  }
  // Маунты (systems.json → mounts): покупка в конюшне лобби за монеты или zCoin, праздничные — в праздничной лавке.
  public static string BuyMount(ProfileData p, string id) {
    var m = D.Sys.Mounts[id];
    if (m == null) return T("Нет такого маунта");
    if (p.Mounts.Owned.Contains(id)) return T("Уже есть");
    if (m.Currency == "fest") return T("Только в праздничной лавке");
    bool z = m.Currency == "zcoin";
    if ((z ? p.Zcoin : p.Coins) < m.Price) return z ? T("Не хватает zCoin") : T("Не хватает монет");
    if (z) p.Zcoin -= m.Price; else p.Coins -= m.Price;
    p.Mounts.Owned.Add(id);
    if (string.IsNullOrEmpty(p.Mounts.Active)) p.Mounts.Active = id;
    return null;
  }
  public static string SetMount(ProfileData p, string id) {
    if (!string.IsNullOrEmpty(id) && !p.Mounts.Owned.Contains(id)) return T("Сначала купите маунта");
    p.Mounts.Active = string.IsNullOrEmpty(id) ? null : id;
    return null;
  }
  // ---------- праздники (systems.json → seasons: from/to — [месяц, день]; зимний переходит через Новый год) ----------
  // Тестовый режим: settings.devSeason — id праздника или 'off'. now — метка времени в мс (0 — сейчас); дата берётся по местному времени.
  public static SeasonInfo SeasonNow(ProfileData p, double now = 0) {
    var S = D.Sys.Seasons; string dev = p != null && p.Settings != null ? p.Settings.DevSeason : null;
    if (dev == "off") return null;
    var d = U.LocalTime((long)(U.Truthy(now) ? now : U.NowMs()));
    double y = d.Year, md = d.Month * 100 + d.Day;
    if (S == null) return null;
    foreach (var kv in S) {
      string id = kv.Key; var s = kv.Value;
      double a = s.From[0] * 100 + s.From[1], b = s.To[0] * 100 + s.To[1];
      bool on = !string.IsNullOrEmpty(dev) ? dev == id : a <= b ? md >= a && md <= b : md >= a || md <= b;
      if (!on) continue;
      return new SeasonInfo { Id = id, Def = s, Key = id + "-" + U.Str(a <= b || md >= a ? y : y - 1) };
    }
    return null;
  }
  // Жетоны праздника живут, пока идёт этот праздник: с началом следующего прежние сгорают.
  public static SeasonInfo FestSync(ProfileData p, double now = 0) {
    var s = SeasonNow(p, now);
    if (p.Fest == null) p.Fest = new FestData { Key = null, Tokens = 0 };
    if (s != null && p.Fest.Key != s.Key) { p.Fest.Key = s.Key; p.Fest.Tokens = 0; }
    return s;
  }
  public static double FestAdd(ProfileData p, double n) {
    if (FestSync(p) == null) return 0;
    p.Fest.Tokens += n; p.Stats["festTokens"] = U.Or(p.Stats["festTokens"], 0) + n;
    return n;
  }
  // Праздничная лавка: маунт и скин праздника, припасы — за жетоны.
  public static string FestBuy(ProfileData p, int i) {
    var s = FestSync(p); var it = i >= 0 && i < D.Sys.FestShop.Count ? D.Sys.FestShop[i] : null;
    if (s == null) return T("Праздник закончился");
    if (it == null) return T("Нет товара");
    Func<double, string> need = (price) => p.Fest.Tokens < price ? T("Не хватает: ") + s.Def.TokenName : null;
    if (it.Kind == "mount") {
      string id = s.Def.Mount; var m = D.Sys.Mounts[id];
      if (p.Mounts.Owned.Contains(id)) return T("Уже есть");
      string e = need(m.Price); if (e != null) return e;
      p.Fest.Tokens -= m.Price; p.Mounts.Owned.Add(id);
      if (string.IsNullOrEmpty(p.Mounts.Active)) p.Mounts.Active = id;
      return null;
    }
    if (it.Kind == "skin") {
      string id = s.Def.Skin; var sk = D.Sys.Skins[id];
      if (p.Skins.Owned.Contains(id)) return T("Уже есть");
      string e = need(sk.Price); if (e != null) return e;
      p.Fest.Tokens -= sk.Price; p.Skins.Owned.Add(id);
      return null;
    }
    string err = need(it.Price); if (err != null) return err;
    if (!AddItem(p, it.Id, it.N)) return T("Склад полон");
    p.Fest.Tokens -= it.Price;
    return null;
  }
  // Имя в сети (комнаты кооператива, таблицы рекордов): задаётся в окне «Кооп», по умолчанию «Игрок 123».
  public static string NetName(ProfileData p) {
    if (string.IsNullOrEmpty(p.NetName)) p.NetName = T("Игрок") + " " + U.Str(100 + Math.Floor(U.Random() * 900));
    return p.NetName;
  }
  // Альтернативные навыки и ульты героя (heroes.json → alt, altUlt) открываются его уровнем (skills.json → lvl).
  public static bool AltOpen(ProfileData p, string heroId, string sid) { var s = D.Skills[sid]; return s != null && HeroLevel(p, heroId) >= U.Or(s.Lvl, 1); }
  // Ульта героя: выбранная, если открыта, иначе врождённая.
  public static string UltOf(ProfileData p, string heroId) {
    var h = D.Heroes[heroId]; string sel = p.UltSel != null ? p.UltSel[heroId] : null;
    return !string.IsNullOrEmpty(sel) && h.AltUlt != null && h.AltUlt.Contains(sel) && AltOpen(p, heroId, sel) ? sel : h.Ult;
  }
  public static string SetUlt(ProfileData p, string heroId, string sid) {
    var h = D.Heroes[heroId];
    if (!p.OwnedHeroes.Contains(heroId)) return T("Сначала купите героя");
    if (sid != h.Ult && !(h.AltUlt != null && h.AltUlt.Contains(sid))) return T("Навык не найден");
    if (!AltOpen(p, heroId, sid)) return T("Нужен уровень героя ") + U.Str(D.Skills[sid].Lvl);
    if (p.UltSel == null) p.UltSel = new OMap<string>();
    if (sid == h.Ult) p.UltSel.Remove(heroId); else p.UltSel[heroId] = sid;
    return null;
  }

  public static string RunningSkill(ProfileData p, int slot) {
    var hero = D.Heroes[p.ActiveHero];
    string s = p.Sets[slot].Skill;
    return !string.IsNullOrEmpty(s) && SkillIssue(p, s, slot) == null ? s : hero.Special; // запасной навык — врождённый навык героя
  }
  public static string ActiveSkillId(ProfileData p) { return RunningSkill(p, p.ActiveSet); }
  public static List<string> SkillChoices(ProfileData p, int? slot = null) {
    var hero = D.Heroes[p.ActiveHero];
    var bas = new List<string> { hero.Special };
    if (hero.Extra != null) bas.AddRange(hero.Extra);
    if (hero.Alt != null) foreach (var s in hero.Alt) if (AltOpen(p, hero.Id, s)) bas.Add(s);
    var o = new List<string>(bas);
    foreach (var s in p.OwnedSkills) if (!bas.Contains(s)) o.Add(s);
    var inst = ItemByUid(p, p.Sets[slot ?? p.ActiveSet].Weapon);
    if (inst != null && !string.IsNullOrEmpty(ArchOf(inst).Skill) && !o.Contains(ArchOf(inst).Skill)) o.Add(ArchOf(inst).Skill);
    return o;
  }

  // ---------- забег: временная добыча ----------
  // Забег: запоминаем кошелёк и запасы на входе — при поражении всё найденное пропадает.
  public static void StartRun(ProfileData p) {
    var b = new RunBackupData {
      ActiveSet = p.ActiveSet, Armor = p.Equip.Armor, Helmet = string.IsNullOrEmpty(p.Equip.Helmet) ? null : p.Equip.Helmet, Coins = p.Coins, Shards = p.Shards, Stacks = p.Stacks.Clone(),
      HasArmor = true, HasHelmet = true, HasCoins = true, HasShards = true,
    };
    foreach (var s in p.Sets) b.Sets.Add(s.Clone());
    p.RunBackup = b;
  }
  // ok — успешный выход: оружие в руках становится постоянным, брошенные в данже находки пропадают.
  // Иначе пропадает всё найденное: оружие-находки, монеты, осколки и материалы сверх запаса на входе (потраченное не возвращается).
  public static void EndRun(ProfileData p, bool ok) {
    var B = p.RunBackup;
    if (ok) {
      var carried = new HashSet<string>();
      foreach (var s in p.Sets) if (s.Weapon != null) carried.Add(s.Weapon);
      if (p.Equip.Armor != null) carried.Add(p.Equip.Armor);
      if (p.Equip.Helmet != null) carried.Add(p.Equip.Helmet);
      p.Items = p.Items.FindAll((i) => !i.Temp || (i.Uid != null && carried.Contains(i.Uid)));
      foreach (var i in p.Items) i.Temp = false;
    } else {
      p.Items = p.Items.FindAll((i) => !i.Temp);
      if (B != null) {
        p.Sets = B.Sets; p.ActiveSet = B.ActiveSet; SyncEquip(p);
        if (B.HasArmor) { p.Equip.Armor = B.Armor; p.Equip.Helmet = string.IsNullOrEmpty(B.Helmet) ? null : B.Helmet; }
        if (B.HasCoins && !p.Settings.DevMoney) p.Coins = Math.Min(p.Coins, B.Coins);
        if (B.HasShards) p.Shards = Math.Min(p.Shards, B.Shards);
        if (B.Stacks != null) foreach (var id in p.Stacks.KeysCopy()) p.Stacks[id] = Math.Min(p.Stacks[id], U.Or(B.Stacks[id], 0));
      }
      if (ItemByUid(p, p.Equip.Weapon) == null) {
        var w = p.Items.Find((i) => D.Weapons[i.Id] != null);
        p.Sets[0].Weapon = w.Uid; p.ActiveSet = 0; p.Equip.Weapon = w.Uid;
      }
    }
    p.RunBackup = null;
  }
  public static List<ItemInst> TempWeapons(ProfileData p) { return p.Items.FindAll((i) => i.Temp); }

  // ---------- характеристики ----------
  public static double XpNeed(double lvl) { return U.Round(150 * Math.Pow(lvl, 1.7)); }
  public static double HeroLevel(ProfileData p, string heroId = null) { var g = p.HeroProg[string.IsNullOrEmpty(heroId) ? p.ActiveHero : heroId]; return g != null ? g.Level : 1; }
  public static double HeroXp(ProfileData p, string heroId = null) { var g = p.HeroProg[string.IsNullOrEmpty(heroId) ? p.ActiveHero : heroId]; return g != null ? g.Xp : 0; }
  public static void SetHeroLevel(ProfileData p, string heroId, double lvl) { p.HeroProg[heroId] = new HeroProgress { Level = Math.Min(MAX_LEVEL, lvl), Xp = 0 }; }
  // lvlOverride — уровень вместо уровня героя (наёмник — уровня данжа); 0 — не задан.
  public static HeroStatsData HeroStats(ProfileData p, string heroId, bool companion, double lvlOverride = 0) {
    string id = string.IsNullOrEmpty(heroId) ? p.ActiveHero : heroId;
    var h = D.Heroes[id];
    double L = U.Truthy(lvlOverride) ? lvlOverride : HeroLevel(p, id);
    var armor = ArmorDefOf(p); var helm = HelmetDefOf(p);
    double armorDefv = (armor != null ? armor.Def : 0) + (helm != null ? helm.Def : 0);
    var tf = TalentFx(p, id);   // таланты героя
    return new HeroStatsData {
      MaxHp = U.Round(h.Hp * (1 + 0.12 * (L - 1)) * (1 + U.Or(tf["hp"], 0))),
      Def = U.Round(armorDefv * (companion ? 0.8 : 1)) + U.Or(h.Def, 0),
      DmgMul = U.Or(h.AtkMul, 1) * (1 + 0.03 * (L - 1)) * (1 + U.Or(tf["dmg"], 0)),
      Speed = h.Speed * (D.Sys.Pace != null ? D.Sys.Pace.Hero : 1) * (1 + U.Or(tf["speed"], 0)),   // темп игры (systems.json pace)
      // броня: восстанавливаемый запас поверх здоровья (растёт с уровнем и врождённой защитой)
      Armor = U.Round((h.Hp * 0.18 * (1 + 0.06 * (L - 1)) + U.Or(h.Def, 0) + armorDefv * 0.5) * (1 + U.Or(tf["armor"], 0))),
    };
  }
  // ---------- таланты: три ветки по 4 таланта, ранги 1–3, одно очко за каждый уровень героя ----------
  public const double TALENT_RESET = 200;
  static OMap<double> TalentsOf(ProfileData p, string heroId) {
    if (p.Talents == null) p.Talents = new OMap<OMap<double>>();
    var t = p.Talents[heroId];
    if (t == null) { t = new OMap<double>(); p.Talents[heroId] = t; }
    return t;
  }
  public static TalentPointsData TalentPoints(ProfileData p, string heroId) {
    var t = p.Talents != null ? p.Talents[heroId] : null;
    double total = Math.Max(0, HeroLevel(p, heroId) - 1);
    double spent = 0;
    if (t != null) foreach (var kv in t) spent += kv.Value;
    return new TalentPointsData { Total = total, Spent = spent, Free = Math.Max(0, total - spent) };
  }
  public static string LearnTalent(ProfileData p, string heroId, string tid) {
    var def = D.Sys.Talents != null ? D.Sys.Talents.Find((x) => x.Id == tid) : null;
    if (def == null) return T("Нет такого таланта");
    if (!p.OwnedHeroes.Contains(heroId)) return T("Сначала купите героя");
    var t = TalentsOf(p, heroId);
    if (U.Or(t[tid], 0) >= def.Max) return T("Максимальный ранг");
    if (HeroLevel(p, heroId) < def.Lvl) return T("Нужен уровень героя ") + U.Str(def.Lvl);
    if (TalentPoints(p, heroId).Free <= 0) return T("Нет свободных очков");
    t[tid] = U.Or(t[tid], 0) + 1;
    return null;
  }
  public static string ResetTalents(ProfileData p, string heroId) {
    if (p.Coins < TALENT_RESET) return T("Не хватает монет");
    p.Coins -= TALENT_RESET; TalentsOf(p, heroId); p.Talents[heroId] = new OMap<double>();
    return null;
  }
  // Итог талантов героя: {dmg, crit, combo, weak, hp, armor, armorDelay, potion, speed, dodge, cdr, ult}.
  public static OMap<double> TalentFx(ProfileData p, string heroId) {
    var o = new OMap<double>(); var t = p.Talents != null ? p.Talents[heroId] : null;
    if (t == null || D.Sys.Talents == null) return o;
    foreach (var d in D.Sys.Talents) if (U.Truthy(t[d.Id])) o[d.K] = U.Or(o[d.K], 0) + d.V * t[d.Id];
    return o;
  }

  // ---------- сад: шесть грядок (три открыты сразу), семена растут по реальному времени ----------
  public const int PLOTS = 6;
  public static readonly double[] PLOT_PRICE = { 0, 0, 0, 400, 900, 1600 };
  public static GardenData GardenOf(ProfileData p) {
    if (p.Garden == null) p.Garden = new GardenData { Open = 3 };
    while (p.Garden.Plots.Count < PLOTS) p.Garden.Plots.Add(new PlotData());
    return p.Garden;
  }
  // Состояние грядки: закрыта / пусто / растёт (k 0…1, осталось мс) / созрело.
  public static PlotStateData PlotState(ProfileData p, int i, double now) {
    var G = GardenOf(p);
    if (i >= G.Open) return new PlotStateData { Locked = true, Price = i >= 0 && i < PLOT_PRICE.Length ? PLOT_PRICE[i] : double.NaN };
    var pl = G.Plots[i];
    if (string.IsNullOrEmpty(pl.Seed) || D.Seeds[pl.Seed] == null) return new PlotStateData { Empty = true };
    double total = D.Seeds[pl.Seed].Grow * 60000, left = Math.Max(0, pl.At + total - now);
    return new PlotStateData { Seed = pl.Seed, K = 1 - left / total, Left = left, Ripe = left <= 0, Watered = pl.Watered };
  }
  public static string Plant(ProfileData p, int i, string seed, double now) {
    var G = GardenOf(p);
    if (i >= G.Open) return T("Грядка закрыта");
    if (!string.IsNullOrEmpty(G.Plots[i].Seed)) return T("Грядка занята");
    if (D.Seeds[seed] == null || !(p.Stacks[seed] > 0)) return T("Нет семян");
    p.Stacks[seed] = p.Stacks[seed] - 1;
    G.Plots[i] = new PlotData { Seed = seed, At = now, Watered = false };
    return null;
  }
  // Полив: оставшееся время короче на треть (один раз за посадку).
  public static string Water(ProfileData p, int i, double now) {
    var pl = GardenOf(p).Plots[i]; var s = PlotState(p, i, now);
    if (string.IsNullOrEmpty(pl.Seed) || s.Ripe || pl.Watered) return T("Поливать не нужно");
    // у закрытой грядки и неизвестного семени left в JS — undefined (вычитание даёт NaN)
    pl.Watered = true; pl.At -= (s.Seed != null ? s.Left : double.NaN) / 3;
    return null;
  }
  public static string UnlockPlot(ProfileData p) {
    var G = GardenOf(p);
    if (G.Open >= PLOTS) return T("Все грядки открыты");
    double price = PLOT_PRICE[(int)G.Open];
    if (p.Coins < price) return T("Не хватает монет");
    p.Coins -= price; G.Open++;
    return null;
  }
  // Случайное семя для добычи (чем ценнее, тем реже).
  static readonly string[] SEED_DROP_ID = { "seed_petfern", "seed_moonflower", "seed_sunberry", "seed_goldvine", "seed_mystic", "seed_starbloom" };
  static readonly double[] SEED_DROP_W = { 30, 25, 20, 12, 8, 5 };
  public static string RndSeed(Func<double> rnd = null) {
    double r = (rnd ?? U.Random)() * 100;
    for (int i = 0; i < SEED_DROP_ID.Length; i++) if ((r -= SEED_DROP_W[i]) < 0) return SEED_DROP_ID[i];
    return "seed_petfern";
  }
  // Урожай: всё сразу на склад и в кошелёк. Возвращает {seed, out: [{id, n} | {coins}]}.
  public static HarvestResult Harvest(ProfileData p, int i, double now, Func<double> rnd = null) {
    rnd = rnd ?? U.Random;
    var s = PlotState(p, i, now);
    if (!s.Ripe) return new HarvestResult { Err = T("Ещё не созрело") };
    var G = GardenOf(p); string seed = G.Plots[i].Seed;
    // таинственное семя может дать оружие или броню: нет места — урожай ждёт на грядке (проверка до розыгрыша, приз не перебрать)
    if (seed == "seed_mystic" && p.Items.Count >= INV_CAP) return new HarvestResult { Err = T("Склад полон — продайте лишнее у торговца") };
    G.Plots[i] = new PlotData();
    var o = new List<HarvestItem>(); double floor = MaxFloorUnlocked(p);
    Action<string, double> give = (id, n) => { if (AddItem(p, id, n)) o.Add(new HarvestItem { Id = id, N = n }); };
    // f = 0 — случайный из открытых этажей
    Func<double, string> pickMat = (f) => {
      var l = FloorMats(U.Truthy(f) ? f : 1 + Math.Floor(rnd() * floor), true);
      return l.Count > 0 ? l[(int)Math.Floor(rnd() * l.Count)] : null;
    };
    Action<double> coins = (c) => { c = U.Round(c); p.Coins += c; o.Add(new HarvestItem { Coins = c, IsCoins = true }); };
    switch (seed) {
      case "seed_petfern": give("pet_food", 3); break;
      case "seed_moonflower": for (int k = 3 + (rnd() < 0.4 ? 1 : 0); k > 0; k--) { string m = pickMat(0); if (m != null) give(m, 1); } break;
      case "seed_sunberry": give("potion_s", 2); if (rnd() < 0.4) give("potion_l", 1); break;
      case "seed_goldvine": coins((200 + rnd() * 200) * (1 + 0.25 * (floor - 1))); break;
      case "seed_starbloom": give("skill_token", 2); for (int k = 0; k < 2; k++) { string m = pickMat(floor); if (m != null) give(m, 1); } break;
      case "seed_mystic": {
        double r = rnd();
        if (r < 0.4) {
          string rar = rnd() < 0.2 ? "epic" : "rare";
          string id = PickWeapon((a) => a[(int)Math.Floor(rnd() * a.Count)], floor, rar);
          var roll = RollWeapon(id, rnd);
          if (AddWeaponDrop(p, id, roll, false) != null) o.Add(new HarvestItem { Id = id, N = 1 });
        } else if (r < 0.7) {
          var ids = D.Armor.Keys.FindAll((a) => U.Or(D.Armor[a].Floor, 1) == floor);
          int at = (int)Math.Floor(rnd() * ids.Count);
          string id = at < ids.Count ? ids[at] : null;
          if (!string.IsNullOrEmpty(id)) give(id, 1);
        } else { coins(500 * (1 + 0.25 * (floor - 1))); give(RndSeed(rnd), 2); }
        break;
      }
    }
    p.Stats["harvests"] = U.Or(p.Stats["harvests"], 0) + 1;
    return new HarvestResult { Seed = seed, Out = o };
  }
  // Оружие нужной редкости для этажа — порт SA.Stations.pickWeapon (src/core/stations.js); pick — выбор из списка (rng.pick).
  // Когда появится порт станций, тот может вызывать этот метод или заменить его своим.
  static readonly string[] RAR = { "common", "uncommon", "rare", "epic" };
  public static string PickWeapon(Func<List<string>, string> pick, double floor, string rarity) {
    int k = Array.IndexOf(RAR, rarity);
    for (int tries = 0; tries < 8; tries++) {
      string r = RAR[Math.Max(0, Math.Min(3, k))];
      var ids = D.Weapons.Keys.FindAll((id) => D.Weapons[id].Floor == floor && D.Weapons[id].Rarity == r && !D.Weapons[id].Relic);
      if (ids.Count > 0) return pick(ids);
      var any = D.Weapons.Keys.FindAll((id) => D.Weapons[id].Rarity == r && !D.Weapons[id].Relic && Math.Abs(D.Weapons[id].Floor - floor) <= 1);
      if (any.Count > 0) return pick(any);
      k += tries % 2 != 0 ? 1 : -1;
    }
    return pick(D.Weapons.Keys.FindAll((id) => !D.Weapons[id].Relic));
  }
  // Оружие союзника: класс и стихия его стартового оружия, сила — средняя для этажа уровня.
  public static WeaponStats CompanionWeapon(string heroId, double floor) {
    var h = D.Heroes[heroId]; var def = D.Weapons[h.StartWeapon];
    double sum = 0; int cnt = 0;
    foreach (var kv in D.Weapons) if (kv.Value.Floor == floor && !kv.Value.Relic) { sum += kv.Value.Atk; cnt++; }
    double avg = sum / Math.Max(1, cnt);
    var cls = D.Classes[def.Cls];
    return new WeaponStats { Id = h.StartWeapon, Def = def, Cls = cls, ClsId = def.Cls, El = def.El, Atk = U.Round(Math.Max(def.Atk, avg * 0.9)), Plus = 0, Mode = "series", Props = new WeaponProps(), SpeedK = 1, CritBonus = 0 };
  }
  public static List<string> PartyList(ProfileData p) {
    var o = new List<string>();
    if (p.Party == null) return o;
    foreach (var id in p.Party) {
      if (id != p.ActiveHero && p.OwnedHeroes.Contains(id) && D.Heroes[id] != null && D.Heroes[id].Art && o.Count < 4) o.Add(id);
    }
    return o;
  }
  // Опыт идёт конкретному герою. Возвращает число полученных уровней.
  public static int AddXP(ProfileData p, double xp, string heroId = null) {
    var g = p.HeroProg[string.IsNullOrEmpty(heroId) ? p.ActiveHero : heroId];
    if (g == null) return 0;
    int ups = 0;
    g.Xp += U.Round(xp);
    while (g.Level < MAX_LEVEL && g.Xp >= XpNeed(g.Level)) { g.Xp -= XpNeed(g.Level); g.Level++; ups++; }
    if (g.Level >= MAX_LEVEL) g.Xp = Math.Min(g.Xp, XpNeed(g.Level));
    return ups;
  }

  // ---------- прогресс данжей ----------
  static List<string> LevelList() { return D.LevelOrder; }
  public static bool IsCleared(ProfileData p, string lid) { var c = p.Cleared[lid]; return c != null && c.Count > 0; }
  public static bool IsUnlocked(ProfileData p, string lid) {
    if (p.Settings != null && p.Settings.DevUnlock) return true;   // тестовый доступ: все уровни открыты
    var order = LevelList();
    int i = order.IndexOf(lid);
    if (i <= 0) return true;
    return IsCleared(p, order[i - 1]);
  }
  public static double MaxFloorUnlocked(ProfileData p) {
    double f = 1;
    foreach (var lid in LevelList()) if (IsUnlocked(p, lid)) f = Math.Max(f, D.Levels[lid].Floor);
    return f;
  }
  public static bool MarkCleared(ProfileData p, string lid, double time) {
    var c = p.Cleared[lid];
    if (c == null) { c = new ClearedData(); p.Cleared[lid] = c; }
    bool first = c.Count == 0;
    c.Count++;
    if (!U.Truthy(c.Best) || time < c.Best) c.Best = time;
    return first;
  }
  public static double TierOpen(ProfileData p, string lid) { return U.Or(p.Tiers[lid], 1); }
  // Победа на самой высокой открытой ступени открывает следующую (предел — 5).
  public static bool RaiseTier(ProfileData p, string lid, double played) {
    double cur = TierOpen(p, lid);
    if (played >= cur && cur < D.Sys.Tiers.Max) { p.Tiers[lid] = cur + 1; return true; }
    return false;
  }
  public static bool HardenedOpen(ProfileData p) { return IsCleared(p, D.LevelOrder[D.LevelOrder.Count - 1]); }
  public static List<string> UnlockedLevels(ProfileData p) { return LevelList().FindAll((l) => IsUnlocked(p, l)); }

  // ---------- магазин и кузница ----------
  // Цена за обычную валюту (монеты): явная из данных или по силе предмета и этажу.
  public static double CoinPrice(string id) {
    var w = D.Weapons[id]; var a = D.Armor[id];
    if (w != null) {
      double rm = w.Rarity == "common" ? 1 : w.Rarity == "uncommon" ? 1.3 : w.Rarity == "rare" ? 1.8 : 2;
      return U.Truthy(w.Price) ? w.Price : U.Round(w.Atk * 9 * (1 + 0.25 * (w.Floor - 1)) * rm / 10) * 10;
    }
    if (a != null) return U.Truthy(a.Price) ? a.Price : U.Round(a.Def * 14 * (1 + 0.25 * (a.Floor - 1)) / 10) * 10;
    var c = D.Consumables[id];
    return c != null ? U.Or(c.Price, 0) : 0;
  }
  // Базовая линейка: обычное и необычное оружие, которое не создаётся у кузнеца.
  public static bool IsBaseLine(string id) {
    var w = D.Weapons[id];
    return !w.Relic && (w.Rarity == "common" || w.Rarity == "uncommon") && !D.Recipes.Exists((r) => r.Out == id);
  }
  public static List<ShopEntry> ShopList(ProfileData p) {
    double f = MaxFloorUnlocked(p);
    var o = new List<ShopEntry>();
    foreach (var id in D.Weapons.Keys) if (D.Weapons[id].Floor <= f && IsBaseLine(id)) o.Add(new ShopEntry { Id = id, Price = CoinPrice(id) });
    foreach (var id in D.Armor.Keys) if (D.Armor[id].Floor <= f) o.Add(new ShopEntry { Id = id, Price = CoinPrice(id) });
    return o;
  }
  public static List<ShopEntry> ConsumableList() {
    var o = new List<ShopEntry> {
      new ShopEntry { Id = "potion_s", Price = D.Consumables["potion_s"].Price },
      new ShopEntry { Id = "potion_l", Price = D.Consumables["potion_l"].Price },
      new ShopEntry { Id = "pet_food", Price = 40 },
    };
    foreach (var id in D.Seeds.Keys) if (U.Truthy(D.Seeds[id].Price)) o.Add(new ShopEntry { Id = id, Price = D.Seeds[id].Price });
    return o;
  }
  public static string Buy(ProfileData p, string id, double price) {
    if (p.Coins < price) return T("Не хватает монет");
    if (!AddItem(p, id, 1)) return T("Склад полон — продайте лишнее у торговца");
    p.Coins -= price;
    return null;
  }
  public static double SellPrice(string id, double plus = 0) {
    var def = ItemDefOf(id); if (def == null) return 0;
    if (U.Truthy(def.Price)) return Math.Floor(def.Price * 0.4);
    if (D.Weapons[id] != null || D.Armor[id] != null) return U.Round(25 * Math.Pow(2.1, U.Or(def.Floor, 1) - 1) * (1 + plus * 0.3));
    if (D.Materials[id] != null) return U.Round(4 * Math.Pow(2, U.Or(def.Floor, 1) - 1));
    return 1;
  }
  public static bool Equipped(ProfileData p, string uid) { return uid == p.Equip.Armor || uid == p.Equip.Helmet || p.Sets.Exists((s) => s.Weapon == uid); }
  public static string SellInstance(ProfileData p, string uid) {
    if (Equipped(p, uid)) return T("Нельзя продать экипированное");
    var inst = ItemByUid(p, uid); if (inst == null) return T("Нет предмета");
    if (inst.Temp) return T("Находка станет вашей после успешного выхода");
    var def = ItemDefOf(inst.Id);
    if (def.Relic) return T("Реликвии не продаются");
    p.Coins += SellPrice(inst.Id, inst.Plus);
    p.Items = p.Items.FindAll((i) => i.Uid != uid);
    return null;
  }
  public static string SellStack(ProfileData p, string id, double n) {
    if (!Take(p, id, n)) return T("Нет предметов");
    p.Coins += SellPrice(id) * n;
    return null;
  }
  public static bool RecipeAvailable(ProfileData p, RecipeDef r) { return r.Floor <= MaxFloorUnlocked(p); }
  public static bool CanCraft(ProfileData p, RecipeDef r) {
    if (p.Coins < r.Coins) return false;
    foreach (var m in r.Mat.Keys) if (Count(p, m) < r.Mat[m]) return false;
    return true;
  }
  public static string Craft(ProfileData p, RecipeDef r) {
    if (!CanCraft(p, r)) return T("Не хватает материалов или монет");
    if (p.Items.Count >= INV_CAP) return T("Склад полон — продайте лишнее у торговца");
    foreach (var m in r.Mat.Keys) Take(p, m, r.Mat[m]);
    p.Coins -= r.Coins;
    AddItem(p, r.Out, 1);
    return null;
  }
  // Материалы этажа: без сердец и ядер боссов; noToken — и без жетонов (/heart|core|token/ против /heart|core/).
  static List<string> FloorMats(double f, bool noToken) {
    var o = new List<string>();
    foreach (var m in D.Materials.Keys) if (D.Materials[m].Floor == f && !m.Contains("heart") && !m.Contains("core") && (!noToken || !m.Contains("token"))) o.Add(m);
    return o;
  }
  // Улучшение +1..+5: монеты и 2 материала этажа предмета.
  public static ItemUpgradeCost UpgradeCost(ItemInst inst) {
    var def = ItemDefOf(inst.Id); double f = U.Or(def.Floor, 1); var u = D.Upgrade;
    var mats = FloorMats(f, true);
    string mat = mats[(int)(inst.Plus % mats.Count)];
    return new ItemUpgradeCost { Coins = U.Round(u.CoinsBase * Math.Pow(2.2, f - 1) * (1 + inst.Plus)), Mat = mat, N = u.MatCount + inst.Plus };
  }
  public static string Upgrade(ProfileData p, string uid) {
    var inst = ItemByUid(p, uid);
    if (inst == null || D.Weapons[inst.Id] == null) return T("Улучшать можно только оружие");
    if (inst.Plus >= D.Upgrade.Max) return T("Максимальное улучшение");
    var c = UpgradeCost(inst);
    if (p.Coins < c.Coins || Count(p, c.Mat) < c.N) return T("Не хватает ресурсов");
    p.Coins -= c.Coins; Take(p, c.Mat, c.N);
    inst.Plus = inst.Plus + 1;
    return null;
  }
  // Кузнец меняет одно случайное свойство: цена растёт с этажом предмета.
  public static double RerollCost(ItemInst inst) { return U.Round(120 * Math.Pow(1.8, U.Or(D.Weapons[inst.Id].Floor, 1) - 1)); }
  public static string Reroll(ProfileData p, string uid, int idx) {
    var inst = ItemByUid(p, uid);
    if (inst == null || inst.Extras == null || idx < 0 || idx >= inst.Extras.Count) return T("Нет такого свойства");
    double c = RerollCost(inst);
    if (p.Coins < c) return T("Не хватает монет");
    p.Coins -= c;
    var used = new List<string>();
    for (int i = 0; i < inst.Extras.Count; i++) used.Add(i == idx ? null : inst.Extras[i].K);
    var pool = D.Sys.Extras.FindAll((x) => !used.Contains(x.K));
    var e = pool[(int)Math.Floor(U.Random() * pool.Count)];
    inst.Extras[idx] = new ExtraRoll { K = e.K, V = e.Min + Math.Floor(U.Random() * (e.Max - e.Min + 1)) };
    return null;
  }
  // Разборка: материалы этажа предмета вместо лишнего оружия.
  public static DismantleGainData DismantleGain(ItemInst inst) {
    var def = D.Weapons[inst.Id]; double f = U.Or(def.Floor, 1);
    return new DismantleGainData { Mat = FloorMats(f, true)[0], N = 1 + D.Sys.ExtrasByRarity[def.Rarity] + inst.Plus };
  }
  public static string Dismantle(ProfileData p, string uid) {
    var inst = ItemByUid(p, uid);
    if (inst == null || D.Weapons[inst.Id] == null) return T("Нет предмета");
    if (Equipped(p, uid)) return T("Сначала снимите оружие");
    if (inst.Temp) return T("Находка станет вашей после успешного выхода");
    if (D.Weapons[inst.Id].Relic) return T("Реликвии не разбираются");
    var g = DismantleGain(inst);
    AddItem(p, g.Mat, g.N);
    p.Items = p.Items.FindAll((i) => i.Uid != uid);
    return null;
  }

  public static string BuyHero(ProfileData p, string id) {
    var h = D.Heroes[id];
    if (h == null || !h.Art) return T("Персонаж ещё в разработке");
    if (p.OwnedHeroes.Contains(id)) return null;
    bool z = h.Currency == "zcoin";
    if ((z ? p.Zcoin : p.Coins) < h.Price) return z ? T("Не хватает zCoin") : T("Не хватает монет");
    if (z) p.Zcoin -= h.Price; else p.Coins -= h.Price;
    p.OwnedHeroes.Add(id);
    p.HeroProg[id] = new HeroProgress { Level = 1, Xp = 0 };
    AddInstance(p, h.StartWeapon);   // и при полном складе: герой без оружия не приходит
    return null;
  }

  // ---------- прокачка навыков: ранги I–IV ----------
  // II: +10% эффекта; III: выбор ветки (a — радиус/дальность +25%, b — перезарядка −20%); IV: ещё +15% и усиленный эффект.
  public static double SkillRank(ProfileData p, string sid) { var r = p.SkillRanks[sid]; return r != null && U.Truthy(r.Rank) ? r.Rank : 1; }
  public static SkillPowerData SkillPower(ProfileData p, string sid) {
    var r = p.SkillRanks[sid] ?? new SkillRankData { Rank = 1 };
    double rank = U.Or(r.Rank, 1);
    double mult = 1 + 0.1 * Math.Min(rank - 1, 1) + (rank >= 4 ? 0.15 : 0) + (rank >= 3 ? 0.05 : 0);
    double area = 1, cd = 1;
    if (rank >= 3 && r.Branch == "a") area = 1.25;
    if (rank >= 3 && r.Branch == "b") cd = 0.8;
    if (rank >= 4) { area *= 1.1; cd *= 0.9; }
    return new SkillPowerData { Rank = rank, Mult = mult, Area = area, Cd = cd, Branch = string.IsNullOrEmpty(r.Branch) ? null : r.Branch };
  }
  public static SkillCost SkillUpgradeCost(ProfileData p, string sid) {
    double rank = SkillRank(p, sid);
    if (rank >= 4) return null;
    double f = Math.Max(1, MaxFloorUnlocked(p));
    var mats = FloorMats(f, false);
    return new SkillCost { Tokens = rank, Coins = U.Round(100 * rank * Math.Pow(1.8, f - 1)), Mat = mats[(int)(rank % mats.Count)], N = 2 + rank };
  }
  public static string UpgradeSkill(ProfileData p, string sid, string branch) {
    var c = SkillUpgradeCost(p, sid);
    if (c == null) return T("Максимальный ранг");
    double rank = SkillRank(p, sid);
    if (rank == 2 && string.IsNullOrEmpty(branch)) return T("Выберите ветку");
    if (Count(p, "skill_token") < c.Tokens) return T("Нужно жетонов навыка: ") + U.Str(c.Tokens);
    if (p.Coins < c.Coins) return T("Не хватает монет");
    if (Count(p, c.Mat) < c.N) return T("Не хватает материала: ") + D.Materials[c.Mat].Name;
    Take(p, "skill_token", c.Tokens); Take(p, c.Mat, c.N); p.Coins -= c.Coins;
    var r = p.SkillRanks[sid];
    if (r == null) { r = new SkillRankData { Rank = 1 }; p.SkillRanks[sid] = r; }
    r.Rank = rank + 1;
    if (!string.IsNullOrEmpty(branch)) r.Branch = branch;
    return null;
  }

  // ---------- сундуки (systems.json → chests, zsets) ----------
  // За монеты — случайная награда, шанс каждой вещи виден до открытия; за zCoin — сундук с известным содержимым.
  public static double ChestPrice(ProfileData p, string type) {
    var c = D.Sys.Chests[type];
    return c.Grow == 1 ? c.Price : Math.Floor(c.Price * Math.Pow(c.Grow, MaxFloorUnlocked(p) - 1) / 50 + 0.5) * 50;
  }
  public static ChestPool ChestPoolOf(ProfileData p) {
    double f = MaxFloorUnlocked(p);
    var byR = new ChestPool();
    foreach (var id in D.Weapons.Keys) if (D.Weapons[id].Floor <= f && D.Weapons[id].Floor >= f - 1) byR.Of(D.Weapons[id].Rarity).Add(id);
    foreach (var id in D.Armor.Keys) if (D.Armor[id].Floor <= f && D.Armor[id].Floor >= f - 1) byR.Of(D.Armor[id].Rarity).Add(id);
    return byR;
  }
  public static bool IsUniqueReward(string kind) { return kind == "skin" || kind == "pet" || kind == "mount"; }
  public static bool OwnsReward(ProfileData p, string kind, string id) {
    return kind == "skin" ? p.Skins.Owned.Contains(id) : kind == "pet" ? p.Pets[id] != null : kind == "mount" && p.Mounts.Owned.Contains(id);
  }
  public static string RewardName(string kind, string id) {
    if (kind == "skin") return D.Sys.Skins[id] != null ? D.Sys.Skins[id].Name : id;
    if (kind == "pet") return D.Sys.Pets[id] != null ? D.Sys.Pets[id].Name : id;
    if (kind == "mount") return D.Sys.Mounts[id] != null ? D.Sys.Mounts[id].Name : id;
    var d = ItemDefOf(id); return d != null ? d.Name : id;
  }
  // Все возможные награды следующего открытия с точными шансами (сумма 1). Forced — сработал гарант: "epic", "rare" или null
  // (если такой награды в сундуке не осталось, гарант не действует).
  public static ChestDropList ChestDrops(ProfileData p, string type) {
    var c = D.Sys.Chests[type]; var pool = ChestPoolOf(p); double f = MaxFloorUnlocked(p);
    var pity = p.ChestPity[type] ?? new ChestPityData();
    var list = new List<ChestDrop>();
    foreach (var d in c.Drops) {
      var ids = new List<string>();
      if (d.Kind == "gear") ids = pool.Of(d.Rarity);
      else if (d.Kind == "mat") { foreach (var m in D.Materials.Keys) if (D.Materials[m].Floor == f) ids.Add(m); }
      else foreach (var id in d.Ids) if (!OwnsReward(p, d.Kind, id)) ids.Add(id);
      foreach (var id in ids) list.Add(new ChestDrop { Kind = d.Kind, Id = id, N = U.Or(d.N, 1), Rarity = d.Rarity, W = d.W / ids.Count });
    }
    string forced = null;
    if (c.PityEpic > 0 && pity.Epic + 1 >= c.PityEpic) { var l = list.FindAll((d) => d.Rarity == "epic"); if (l.Count > 0) { list = l; forced = "epic"; } }
    if (forced == null && c.PityRare > 0 && pity.Rare + 1 >= c.PityRare) { var l = list.FindAll((d) => d.Rarity == "epic" || d.Rarity == "rare"); if (l.Count > 0) { list = l; forced = "rare"; } }
    double sum = 0; foreach (var d in list) sum += d.W;
    foreach (var d in list) d.Chance = d.W / sum;
    return new ChestDropList { List = list, Forced = forced };
  }
  static void GrantDrop(ProfileData p, string kind, string id, double n, Func<double> rnd) {
    if (kind == "skin") p.Skins.Owned.Add(id);
    else if (kind == "pet") GrantPet(p, id);
    else if (kind == "mount") { p.Mounts.Owned.Add(id); if (string.IsNullOrEmpty(p.Mounts.Active)) p.Mounts.Active = id; }
    else if (D.Weapons[id] != null) AddWeaponDrop(p, id, RollWeapon(id, rnd), false);
    else AddItem(p, id, n);
  }
  public static ChestResult OpenChest(ProfileData p, string type, Func<double> rng = null) {
    double price = ChestPrice(p, type); Func<double> rnd = rng ?? U.Random;
    if (p.Coins < price) return new ChestResult { Err = T("Не хватает монет") };
    var drops = ChestDrops(p, type);
    if (drops.List.Exists((d) => d.Kind == "gear") && p.Items.Count >= INV_CAP) return new ChestResult { Err = T("Склад полон — продайте лишнее у торговца") };
    var pity = p.ChestPity[type];
    if (pity == null) { pity = new ChestPityData(); p.ChestPity[type] = pity; }
    double r = rnd(); var drop = drops.List[drops.List.Count - 1];
    foreach (var d in drops.List) { r -= d.Chance; if (r < 0) { drop = d; break; } }
    // списание, выдача и запись в историю — одной операцией
    p.Coins -= price;
    GrantDrop(p, drop.Kind, drop.Id, drop.N, rnd);
    pity.Rare = drop.Rarity == "rare" || drop.Rarity == "epic" ? 0 : pity.Rare + 1;
    pity.Epic = drop.Rarity == "epic" ? 0 : pity.Epic + 1;
    p.ChestOpened = U.Or(p.ChestOpened, 0) + 1;
    p.ChestHistory.Insert(0, new ChestHistoryEntry { T = U.NowMs(), Type = type, Id = IsUniqueReward(drop.Kind) ? drop.Kind + ":" + drop.Id : drop.Id, Rarity = drop.Rarity });
    if (p.ChestHistory.Count > 30) p.ChestHistory.RemoveRange(30, p.ChestHistory.Count - 30);
    return new ChestResult { Kind = drop.Kind, Id = drop.Id, N = drop.N, Rarity = drop.Rarity, List = drops.List };
  }
  public static string HistoryName(ChestHistoryEntry h) {
    int i = h.Id.IndexOf(':');
    return i > 0 ? RewardName(h.Id.Substring(0, i), h.Id.Substring(i + 1)) : RewardName("item", h.Id);
  }
  // Цена сундука за zCoin: только за то, чего ещё нет; 0 — всё содержимое уже у игрока.
  public static double ZsetPrice(ProfileData p, string id) {
    var s = D.Sys.Zsets[id];
    var left = s.Parts.FindAll((x) => !OwnsReward(p, x.Kind, x.Id));
    if (s.Parts.Exists((x) => IsUniqueReward(x.Kind)) && !left.Exists((x) => IsUniqueReward(x.Kind))) return 0;
    double v = 0; foreach (var x in left) v += x.V;
    return Math.Ceiling(v * (1 - s.Discount) / 10 - 1e-9) * 10;
  }
  public static string BuyZset(ProfileData p, string id) {
    double price = ZsetPrice(p, id);
    if (price == 0) return T("Уже есть");
    if (p.Zcoin < price) return T("Не хватает zCoin");
    p.Zcoin -= price;
    foreach (var x in D.Sys.Zsets[id].Parts) if (!OwnsReward(p, x.Kind, x.Id)) GrantDrop(p, x.Kind, x.Id, x.N, null);
    return null;
  }

  // ---------- покупка zCoin ----------
  // Выдача один раз на номер заказа: повтор того же заказа ничего не начисляет.
  public static double ApplyPurchase(ProfileData p, PurchaseResult order) {
    var pack = D.Sys.ZcoinPacks.Find((x) => x.Sku == order.Sku);
    if (pack == null || p.Purchases.Exists((x) => x.OrderId == order.OrderId)) return 0;
    double zc = pack.Zc + pack.Bonus;
    p.Zcoin += zc;
    p.Purchases.Insert(0, new PurchaseRecord { OrderId = order.OrderId, Sku = order.Sku, Zc = zc, T = U.NowMs() });
    if (p.Purchases.Count > 1000) p.Purchases.RemoveRange(1000, p.Purchases.Count - 1000);
    return zc;
  }

  // Покупка не сохранилась: снять начисленное; заказ останется незакрытым и будет выдан позже.
  public static void UndoPurchase(ProfileData p, string orderId) {
    var x = p.Purchases.Find((o) => o.OrderId == orderId);
    if (x == null) return;
    p.Zcoin = Math.Max(0, p.Zcoin - x.Zc);
    p.Purchases.Remove(x);
  }

  // ---------- питомцы ----------
  public static double PetLevel(ProfileData p, string id) { var s = p.Pets[id]; return s != null ? s.Lvl : 0; }
  public static PetPower PetPowerOf(ProfileData p, string id) {
    var L = D.Sys.PetLevel; double lvl = Math.Max(1, PetLevel(p, id));
    return new PetPower { Lvl = lvl, Mul = 1 + L.Power * (lvl - 1), Cd = 1 - L.Cd * (lvl - 1) };
  }
  public static void GrantPet(ProfileData p, string id) {
    if (p.Pets[id] == null) p.Pets[id] = new PetState { Lvl = 1 };
    if (string.IsNullOrEmpty(p.ActivePet)) p.ActivePet = id;
  }
  public static string BuyPet(ProfileData p, string id) {
    var d = D.Sys.Pets[id];
    if (p.Pets[id] != null) return null;
    if (d.Source != "shop") return T("Этого питомца даёт задание: ") + D.Sys.Quests[d.Quest].Name;
    bool z = d.Currency == "zcoin";
    if ((z ? p.Zcoin : p.Coins) < d.Price) return z ? T("Не хватает zCoin") : T("Не хватает монет");
    if (z) p.Zcoin -= d.Price; else p.Coins -= d.Price;
    GrantPet(p, id);
    return null;
  }
  public static PetCost PetUpgradeCost(ProfileData p, string id) {
    var L = D.Sys.PetLevel; double lvl = PetLevel(p, id);
    return lvl >= L.Max ? null : new PetCost { Feed = L.Feed * lvl, Coins = L.Coins * lvl };
  }
  public static string UpgradePet(ProfileData p, string id) {
    var c = PetUpgradeCost(p, id);
    if (c == null) return T("Максимальный уровень");
    if (Count(p, "pet_food") < c.Feed) return T("Нужно корма: ") + U.Str(c.Feed);
    if (p.Coins < c.Coins) return T("Не хватает монет");
    Take(p, "pet_food", c.Feed); p.Coins -= c.Coins;
    p.Pets[id].Lvl++;
    return null;
  }

  // ---------- скины: только внешний вид ----------
  public static string BuySkin(ProfileData p, string id) {
    var s = D.Sys.Skins[id];
    if (p.Skins.Owned.Contains(id)) return null;
    if (s.Currency == "fest") return T("Только в праздничной лавке");
    if (s.Currency == "chest") return T("Только в сундуках");
    bool z = s.Currency == "zcoin";
    if ((z ? p.Zcoin : p.Coins) < s.Price) return z ? T("Не хватает zCoin") : T("Не хватает монет");
    if (z) p.Zcoin -= s.Price; else p.Coins -= s.Price;
    p.Skins.Owned.Add(id);
    return null;
  }
  public static string HeroSkinFilter(ProfileData p, string heroId) {
    var s = D.Sys.Skins[p.Skins.Hero[heroId]];
    return s != null && !string.IsNullOrEmpty(s.Filter) ? s.Filter : null;
  }
  // Скин-переодевание: своя модель героя (спрайт и анимации, data/sys.skins → sprite) — только для своего героя.
  public static string HeroSkinSprite(ProfileData p, string heroId) {
    var s = D.Sys.Skins[p.Skins.Hero[heroId]];
    return s != null && !string.IsNullOrEmpty(s.Sprite) && (string.IsNullOrEmpty(s.Hero) || s.Hero == heroId) ? s.Sprite : null;
  }

  // Награда: монеты, корм, зелье, материал текущего этажа, жетон. Возвращает строку для сообщения.
  public static string GrantReward(ProfileData p, QuestReward r) {
    var o = new List<string>();
    if (U.Truthy(r.Coins)) { p.Coins += r.Coins; o.Add(U.Str(r.Coins) + " ◉"); }
    if (U.Truthy(r.Feed)) { AddItem(p, "pet_food", r.Feed); o.Add(T("корм ×") + U.Str(r.Feed)); }
    if (U.Truthy(r.Potion)) { AddItem(p, "potion_s", r.Potion); o.Add(T("зелье ×") + U.Str(r.Potion)); }
    if (U.Truthy(r.Token)) { AddItem(p, "skill_token", r.Token); o.Add(T("жетон ×") + U.Str(r.Token)); }
    if (U.Truthy(r.Mat)) {
      double f = MaxFloorUnlocked(p);
      var mats = FloorMats(f, false);
      string m = mats[(int)Math.Floor(U.Random() * mats.Count)];
      AddItem(p, m, r.Mat); o.Add(D.Materials[m].Name + " ×" + U.Str(r.Mat));
    }
    if (!string.IsNullOrEmpty(r.Pet)) { GrantPet(p, r.Pet); o.Add(T("питомец: ") + D.Sys.Pets[r.Pet].Name); }
    return string.Join(", ", o);
  }
}

}
