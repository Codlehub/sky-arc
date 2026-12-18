// Разбор JSON в типизированные описания (порт src/core/data.js). Разбор идёт вручную через дерево JToken:
// никакой рефлексии при десериализации — поэтому под IL2CPP ничего не вырезается и порядок ключей сохраняется.
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkyArc.Core {

// Чтение полей дерева JSON по правилам JS: нет поля или null — значение по умолчанию.
public static partial class J {
  public static JToken Get(JObject o, string k) {
    if (o == null) return null;
    JToken t;
    return o.TryGetValue(k, out t) && t.Type != JTokenType.Null ? t : null;
  }
  public static string Str(JObject o, string k) { var t = Get(o, k); return t == null ? null : t.Type == JTokenType.String ? (string)t : t.ToString(); }
  public static double Num(JObject o, string k, double def = 0) { var t = Get(o, k); return t == null ? def : (double)t; }
  public static int Int(JObject o, string k, int def = 0) { var t = Get(o, k); return t == null ? def : (int)(double)t; }
  public static bool Bool(JObject o, string k) {
    var t = Get(o, k);
    if (t == null) return false;
    if (t.Type == JTokenType.Boolean) return (bool)t;
    if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (double)t != 0;
    return true;
  }
  public static JObject Obj(JObject o, string k) { return Get(o, k) as JObject; }
  public static JArray Arr(JObject o, string k) { return Get(o, k) as JArray; }

  public static List<string> StrList(JObject o, string k) {
    var a = Arr(o, k);
    if (a == null) return null;
    var r = new List<string>(a.Count);
    foreach (var t in a) r.Add(t.Type == JTokenType.Null ? null : (string)t);
    return r;
  }
  public static List<double> NumList(JObject o, string k) {
    var a = Arr(o, k);
    if (a == null) return null;
    var r = new List<double>(a.Count);
    foreach (var t in a) r.Add((double)t);
    return r;
  }
  public static double[] NumArr(JToken t) {
    var a = t as JArray;
    if (a == null) return null;
    var r = new double[a.Count];
    for (int i = 0; i < a.Count; i++) r[i] = (double)a[i];
    return r;
  }
  public static OMap<double> NumMap(JObject o) {
    var r = new OMap<double>();
    // null в сохранении (JSON.stringify пишет так NaN) в арифметике JS равен нулю
    if (o != null) foreach (var p in o.Properties()) r[p.Name] = p.Value.Type == JTokenType.Null ? 0 : (double)p.Value;
    return r;
  }
  public static OMap<T> Map<T>(JObject o, Func<string, JObject, T> f) {
    var r = new OMap<T>();
    if (o != null) foreach (var p in o.Properties()) r[p.Name] = f(p.Name, p.Value as JObject);
    return r;
  }

  // Число в JSON как у JSON.stringify: целое — без «.0», NaN и бесконечность — null.
  public static JValue Val(double v) {
    if (double.IsNaN(v) || double.IsInfinity(v)) return JValue.CreateNull();
    if (Math.Abs(v) < 9e15 && v == Math.Floor(v)) return new JValue((long)v);
    return new JValue(v);
  }
  // Порядок ключей объекта JS: сначала ключи-целые (индексы массива: "0", "17", "202647") по возрастанию, затем остальные по порядку вставки.
  public static List<string> JsKeyOrder(List<string> keys) {
    bool any = false;
    foreach (var k in keys) if (IsIndexKey(k)) { any = true; break; }
    if (!any) return keys;
    var ints = new List<string>(); var rest = new List<string>();
    foreach (var k in keys) (IsIndexKey(k) ? ints : rest).Add(k);
    ints.Sort((a, b) => long.Parse(a).CompareTo(long.Parse(b)));
    ints.AddRange(rest);
    return ints;
  }
  static bool IsIndexKey(string k) {
    if (string.IsNullOrEmpty(k) || k.Length > 10 || (k.Length > 1 && k[0] == '0')) return false;
    foreach (char ch in k) if (ch < '0' || ch > '9') return false;
    return long.Parse(k) <= 4294967294L;
  }
  public static JToken ValOrNull(string s) { return s == null ? JValue.CreateNull() : new JValue(s); }
}

public static partial class DataLoader {
  static readonly string[] Localized = { "heroes", "skills", "items", "elements", "enemies", "bosses", "levels", "systems" };

  // Файл может начинаться с BOM.
  public static JObject ParseObj(string text) {
    using (var r = new JsonTextReader(new StringReader(text.TrimStart('﻿'))) { DateParseHandling = DateParseHandling.None })
      return JObject.Load(r);
  }

  static JObject ReadObj(IDataSource src, string path) {
    var t = src.ReadText(path);
    if (t == null) throw new Exception("Нет файла данных: " + path);
    return ParseObj(t);
  }

  // Загрузить все данные. Язык — I18n.Lang: задать до вызова. Названия и описания заменяются переводом при загрузке.
  public static GameData Load(IDataSource src) {
    LoadTranslations(src);
    var raw = new Dictionary<string, JObject>();
    foreach (var k in Localized) raw[k] = ReadObj(src, k + ".json");
    if (I18n.Lang != "ru") foreach (var k in Localized) LocalizeData(raw[k]);
    var D = Build(raw);
    ParseSprites(D, ReadObj(src, "sprites.json"));
    var names = new List<string>(src.ListNavMaps());
    names.Sort(string.CompareOrdinal);
    foreach (var f in names) {
      var n = LoadNav(src.ReadText("nav/" + f + ".json"));
      D.Nav[n.Map] = n;
    }
    GameData.Current = D;
    return D;
  }

  public static void LoadTranslations(IDataSource src) {
    foreach (var lang in new[] { "en", "kk" }) {
      var t = src.ReadText("i18n/" + lang + ".json");
      if (t == null) continue;
      var d = new Dictionary<string, string>();
      foreach (var p in ParseObj(t).Properties()) if (p.Value.Type == JTokenType.String) d[p.Name] = (string)p.Value;
      // В JS часть ключей — куски HTML ('<div class="partybox"><b>Пати '). Окна Unity рисуют текст без разметки,
      // поэтому у таких ключей есть второй вариант — без тегов (если такого ключа ещё нет).
      var extra = new List<KeyValuePair<string, string>>();
      foreach (var kv in d) if (kv.Key.IndexOf('<') >= 0) {
        string k2 = StripTags(kv.Key), v2 = StripTags(kv.Value);
        if (k2.Trim().Length > 0 && !d.ContainsKey(k2)) extra.Add(new KeyValuePair<string, string>(k2, v2));
      }
      foreach (var kv in extra) if (!d.ContainsKey(kv.Key)) d[kv.Key] = kv.Value;
      I18n.Tables[lang] = d;
    }
  }

  static string StripTags(string s) {
    var sb = new System.Text.StringBuilder(); bool tag = false;
    foreach (char c in s) { if (c == '<') tag = true; else if (c == '>') tag = false; else if (!tag) sb.Append(c); }
    return sb.ToString();
  }

  // Заменяет все строковые значения дерева их переводом.
  public static void LocalizeData(JToken o) {
    var ob = o as JObject;
    if (ob != null) {
      foreach (var p in ob.Properties()) {
        if (p.Value.Type == JTokenType.String) p.Value = new JValue(I18n.T((string)p.Value));
        else LocalizeData(p.Value);
      }
      return;
    }
    var ar = o as JArray;
    if (ar != null) {
      for (int i = 0; i < ar.Count; i++) {
        if (ar[i].Type == JTokenType.String) ar[i] = new JValue(I18n.T((string)ar[i]));
        else LocalizeData(ar[i]);
      }
    }
  }

  static HeroDef ParseHero(JObject o) {
    var a = J.Obj(o, "auto");
    return new HeroDef {
      Id = J.Str(o, "id"), Name = J.Str(o, "name"), Nick = J.Str(o, "nick"), Sprite = J.Str(o, "sprite"), Art = J.Bool(o, "art"),
      Hp = J.Num(o, "hp"), Speed = J.Num(o, "speed"), AtkMul = J.Num(o, "atkMul"), Def = J.Num(o, "def"),
      Auto = new HeroAuto { Hits = J.NumList(a, "hits") ?? new List<double>(), Interval = J.Num(a, "interval"), Last = J.Str(a, "last"), El = J.Str(a, "el") },
      Special = J.Str(o, "special"), Extra = J.StrList(o, "extra"), Ult = J.Str(o, "ult"), StartWeapon = J.Str(o, "startWeapon"),
      Alt = J.StrList(o, "alt"), AltUlt = J.StrList(o, "altUlt"),
      Price = J.Num(o, "price"), Currency = J.Str(o, "currency"), Desc = J.Str(o, "desc"),
    };
  }

  static SkillDef ParseSkill(string id, JObject o) {
    return new SkillDef {
      Id = id, Name = J.Str(o, "name"), Type = J.Str(o, "type"), Kind = J.Str(o, "kind"), Desc = J.Str(o, "desc"), El = J.Str(o, "el"), Color = J.Str(o, "color"),
      Boss = J.Str(o, "boss"), Arch = J.Str(o, "arch"), Req = J.StrList(o, "req"),
      Mult = J.Num(o, "mult"), Range = J.Num(o, "range"), Mark = J.Num(o, "mark"), Cd = J.Num(o, "cd"), Stamina = J.Num(o, "stamina"), Dur = J.Num(o, "dur"),
      BuffHits = J.Num(o, "buffHits"), BuffMult = J.Num(o, "buffMult"), Arc = J.Num(o, "arc"), Pierce = J.Num(o, "pierce"), Radius = J.Num(o, "radius"), Slow = J.Num(o, "slow"),
      Speed = J.Num(o, "speed"), Chain = J.Num(o, "chain"), Vuln = J.Num(o, "vuln"), GuardMult = J.Num(o, "guardMult"), Stun = J.Num(o, "stun"), Curse = J.Num(o, "curse"),
      Toxin = J.Num(o, "toxin"), PartyGuard = J.Num(o, "partyGuard"), Knock = J.Num(o, "knock"), Count = J.Num(o, "count"), Buff = J.Num(o, "buff"),
      Spread = J.Num(o, "spread"), Lvl = J.Num(o, "lvl"), Heal = J.Num(o, "heal"), Pull = J.Num(o, "pull"),
      Shot = J.Str(o, "shot"), Hero = J.Str(o, "hero"), Cloud = J.Str(o, "cloud"),
      Homing = J.Bool(o, "homing"), Cleanse = J.Bool(o, "cleanse"), Self = J.Bool(o, "self"),
    };
  }

  static void FillItem(ItemDef d, string id, JObject o) {
    d.Id = id; d.Name = J.Str(o, "name"); d.Rarity = J.Str(o, "rarity"); d.Icon = J.Str(o, "icon"); d.Desc = J.Str(o, "desc");
    d.Floor = J.Num(o, "floor"); d.Price = J.Num(o, "price"); d.Relic = J.Bool(o, "relic");
  }
  static WeaponDef ParseWeapon(string id, JObject o) { var d = new WeaponDef { Cls = J.Str(o, "cls"), El = J.Str(o, "el"), Arch = J.Str(o, "arch"), Atk = J.Num(o, "atk") }; FillItem(d, id, o); return d; }
  static ArmorDef ParseArmor(string id, JObject o) {
    var d = new ArmorDef { Def = J.Num(o, "def"), Look = J.Str(o, "look"), Tint = J.Str(o, "tint"), Slot = J.Str(o, "slot"), Gem = J.Str(o, "gem"), Crest = J.Str(o, "crest") };
    FillItem(d, id, o); return d;
  }
  static ConsumableDef ParseConsumable(string id, JObject o) { var d = new ConsumableDef { Heal = J.Num(o, "heal") }; FillItem(d, id, o); return d; }
  static MaterialDef ParseMaterial(string id, JObject o) { var d = new MaterialDef { Color = J.Str(o, "color") }; FillItem(d, id, o); return d; }
  static PickupDef ParsePickup(string id, JObject o) { var d = new PickupDef { Fx = J.Str(o, "fx"), V = J.Num(o, "v"), Dur = J.Num(o, "dur") }; FillItem(d, id, o); return d; }
  static SeedDef ParseSeed(string id, JObject o) { var d = new SeedDef { Color = J.Str(o, "color"), Grow = J.Num(o, "grow") }; FillItem(d, id, o); return d; }

  static ElementDef ParseElement(string id, JObject o) {
    return new ElementDef { Id = id, Name = J.Str(o, "name"), Color = J.Str(o, "color"), Effect = J.Str(o, "effect"), Strong = J.StrList(o, "strong") ?? new List<string>(), Resisted = J.StrList(o, "resisted") ?? new List<string>() };
  }

  static EnemyDef ParseEnemy(string id, JObject o) {
    var a = J.Obj(o, "atk");
    var e = new EnemyDef {
      Id = id, Name = J.Str(o, "name"), Sprite = J.Str(o, "sprite"), Tint = J.Str(o, "tint"), El = J.Str(o, "el"), Ai = J.Str(o, "ai"),
      H = J.Num(o, "h"), R = J.Num(o, "r"), Hp = J.Num(o, "hp"), Dmg = J.Num(o, "dmg"), Speed = J.Num(o, "speed"), Xp = J.Num(o, "xp"), Front = J.Num(o, "front"),
      Atk = new EnemyAtkDef {
        N = J.Num(a, "n"), Spread = J.Num(a, "spread"), Speed = J.Num(a, "speed"), Dmg = J.Num(a, "dmg"), Windup = J.Num(a, "windup"), Cd = J.Num(a, "cd"),
        Range = J.Num(a, "range"), DashSpeed = J.Num(a, "dashSpeed"), Trap = J.Num(a, "trap"), Len = J.Num(a, "len"), W = J.Num(a, "w"), Arc = J.Num(a, "arc"),
      },
      Coins = J.NumList(o, "coins") ?? new List<double>(),
      Moves = J.StrList(o, "moves"), Traits = J.StrList(o, "traits"),
    };
    var dr = J.Arr(o, "drops");
    if (dr != null) foreach (var d in dr) e.Drops.Add(new DropDef { Id = (string)d[0], Chance = (double)d[1] });
    var sig = J.Obj(o, "sig");
    if (sig != null) e.Sig = new EnemySigDef { Kind = J.Str(sig, "kind"), Cd = J.Num(sig, "cd") };
    return e;
  }

  public static PatternParams ParseParams(JObject o) {
    if (o == null) return null;
    return new PatternParams {
      Sig = J.Bool(o, "sig"), Diag = J.Bool(o, "diag"), Seq = J.Bool(o, "seq"), Trail = J.Bool(o, "trail"), Zigzag = J.Bool(o, "zigzag"), Gaps = J.Bool(o, "gaps"),
      N = J.Num(o, "n"), Spread = J.Num(o, "spread"), Dmg = J.Num(o, "dmg"), Count = J.Num(o, "count"), Len = J.Num(o, "len"), Windup = J.Num(o, "windup"),
      Arms = J.Num(o, "arms"), Dur = J.Num(o, "dur"), Spikes = J.Num(o, "spikes"), Repeat = J.Num(o, "repeat"), Delay = J.Num(o, "delay"), R = J.Num(o, "r"),
      Stay = J.Num(o, "stay"), W = J.Num(o, "w"), Arc = J.Num(o, "arc"), Interval = J.Num(o, "interval"), Speed = J.Num(o, "speed"), Turn = J.Num(o, "turn"),
      Vuln = J.Num(o, "vuln"), Width = J.Num(o, "width"), Around = J.Str(o, "around"), Type = J.Str(o, "type"),
    };
  }

  static BossDef ParseBoss(string id, JObject o) {
    var b = new BossDef {
      Id = id, Name = J.Str(o, "name"), Sprite = J.Str(o, "sprite"), Tint = J.Str(o, "tint"), El = J.Str(o, "el"),
      H = J.Num(o, "h"), R = J.Num(o, "r"), Hp = J.Num(o, "hp"), Speed = J.Num(o, "speed"), Dmg = J.Num(o, "dmg"), FloorBoss = J.Bool(o, "floorBoss"),
    };
    foreach (JObject ph in J.Arr(o, "phases")) {
      var p = new BossPhase { At = J.Num(ph, "at"), El = J.Str(ph, "el") };
      foreach (var pt in J.Arr(ph, "patterns")) p.Patterns.Add(new BossPattern { Name = (string)pt[0], Prm = ((JArray)pt).Count > 1 ? ParseParams(pt[1] as JObject) : null });
      b.Phases.Add(p);
    }
    return b;
  }

  static LevelDef ParseLevel(JObject o, FloorDef f) {
    var b = J.Obj(o, "boss");
    var l = new LevelDef {
      Id = J.Str(o, "id"), Name = J.Str(o, "name"), Map = J.Str(o, "map"), Elite = J.Str(o, "elite"), Finale = J.Str(o, "finale"),
      Rooms = J.StrList(o, "rooms") ?? new List<string>(), Enemies = J.StrList(o, "enemies") ?? new List<string>(),
      Boss = new LevelBossDef { Room = J.Str(b, "room"), Id = J.Str(b, "id"), Relic = J.Str(b, "relic"), Skill = J.Str(b, "skill"), Drop = J.Str(b, "drop") },
      Lvl = J.Num(o, "lvl"), Waves = J.Num(o, "waves"), PerWave = J.Num(o, "perWave"),
      Floor = f.Id, FloorName = f.Name,
    };
    var st = J.Get(o, "start");
    if (st != null) { if (st.Type == JTokenType.String) l.StartId = (string)st; else l.StartXY = J.NumArr(st); }
    l.Tint = o.Property("tint") != null ? J.Str(o, "tint") : f.Tint;   // явный null перекрывает tint этажа
    l.Fx = J.Str(o, "fx");
    if (string.IsNullOrEmpty(l.Fx)) l.Fx = f.Fx;
    return l;
  }

  static WeaponProps ParseProps(JObject o) {
    return new WeaponProps {
      Stun3 = J.Num(o, "stun3"), Lifesteal = J.Num(o, "lifesteal"), Elude = J.Num(o, "elude"), Bleed = J.Num(o, "bleed"), Poison = J.Num(o, "poison"), Mark = J.Num(o, "mark"),
      Knock = J.Num(o, "knock"), Ward = J.Num(o, "ward"), Chain = J.Num(o, "chain"), Homing = J.Num(o, "homing"), Ricochet = J.Num(o, "ricochet"), Explode = J.Num(o, "explode"),
    };
  }

  static SystemsDef ParseSystems(JObject o) {
    var S = new SystemsDef();
    S.BuildRelease = J.Bool(J.Obj(o, "build"), "release");
    foreach (JObject p in J.Arr(o, "zcoinPacks")) S.ZcoinPacks.Add(new ZcoinPack { Sku = J.Str(p, "sku"), Price = J.Str(p, "price"), Zc = J.Num(p, "zc"), Bonus = J.Num(p, "bonus") });
    var u = J.Obj(o, "ult");
    S.Ult = new UltDef { Cd = J.Num(u, "cd"), HitCut = J.Num(u, "hitCut"), Gate = J.Num(u, "gate"), Passive = J.Num(u, "passive"), PassiveIdle = J.Num(u, "passiveIdle"), Hit = J.Num(u, "hit"), HitBoss = J.Num(u, "hitBoss"), Hurt = J.Num(u, "hurt") };
    var pc = J.Obj(o, "pace");
    if (pc != null) S.Pace = new PaceDef { Hero = J.Num(pc, "hero"), Dodge = J.Num(pc, "dodge"), Enemy = J.Num(pc, "enemy"), Dash = J.Num(pc, "dash"), Boss = J.Num(pc, "boss"), EnemyProj = J.Num(pc, "enemyProj"), EnemyCd = J.Num(pc, "enemyCd") };
    var df = J.Obj(o, "difficulty");
    if (df != null) S.Difficulty = new DifficultyDef { Hp = J.Num(df, "hp"), Dmg = J.Num(df, "dmg"), ExtraPerWave = J.Num(df, "extraPerWave"), BossHp = J.Num(df, "bossHp") };
    S.SwapTime = J.Num(o, "swapTime"); S.ChargeTime = J.Num(o, "chargeTime");
    var t = J.Obj(o, "tiers"); S.Tiers = new TiersDef { Max = J.Num(t, "max"), Hp = J.Num(t, "hp"), Dmg = J.Num(t, "dmg"), Reward = J.Num(t, "reward") };
    var h = J.Obj(o, "hardened"); S.Hardened = new HardenedDef { Hp = J.Num(h, "hp"), Dmg = J.Num(h, "dmg"), Reward = J.Num(h, "reward"), Affixes = J.Num(h, "affixes") };
    var r = J.Obj(o, "repeatBossDrop"); S.RepeatBossDrop = new RepeatBossDropDef { Rare = J.Num(r, "rare"), Epic = J.Num(r, "epic") };
    S.Materials = J.Map(J.Obj(o, "materials"), ParseMaterial);
    S.WeaponSkills = J.Map(J.Obj(o, "weaponSkills"), ParseSkill);
    S.Archetypes = J.Map(J.Obj(o, "archetypes"), (cls, m) => J.Map(m, (k, a) => new ArchetypeDef {
      Name = J.Str(a, "name"), Mode = J.Str(a, "mode"), Charged = J.Str(a, "charged"), Skill = J.Str(a, "skill"), Desc = J.Str(a, "desc"),
      Thrown = J.Bool(a, "thrown"), Speed = J.Num(a, "speed"), Props = ParseProps(J.Obj(a, "props")),
    }));
    foreach (JObject e in J.Arr(o, "extras")) S.Extras.Add(new ExtraDef { K = J.Str(e, "k"), Name = J.Str(e, "name"), Unit = J.Str(e, "unit"), Min = J.Num(e, "min"), Max = J.Num(e, "max") });
    S.ExtrasByRarity = J.NumMap(J.Obj(o, "extrasByRarity"));
    S.Affixes = J.Map(J.Obj(o, "affixes"), (k, a) => new AffixDef { Name = J.Str(a, "name"), Icon = J.Str(a, "icon"), Color = J.Str(a, "color") });
    S.Weather = J.Map(J.Obj(o, "weather"), (k, a) => new WeatherDef {
      Name = J.Str(a, "name"), Desc = J.Str(a, "desc"), El = J.Str(a, "el"), Fx = J.Str(a, "fx"), Icon = J.Str(a, "icon"),
      Wind = J.Num(a, "wind"), Stamina = J.Num(a, "stamina"), Speed = J.Num(a, "speed"), EnemySpeed = J.Num(a, "enemySpeed"), Vision = J.Num(a, "vision"), Ult = J.Num(a, "ult"), EnemyDmg = J.Num(a, "enemyDmg"),
    });
    var wbf = J.Obj(o, "weatherByFloor");
    if (wbf != null) foreach (var p in wbf.Properties()) S.WeatherByFloor[p.Name] = J.StrList(wbf, p.Name) ?? new List<string>();
    S.WeatherChange = J.NumArr(J.Get(o, "weatherChange"));
    foreach (JObject b in J.Arr(o, "blessings")) S.Blessings.Add(new BlessingDef { Id = J.Str(b, "id"), Name = J.Str(b, "name"), Desc = J.Str(b, "desc"), K = J.Str(b, "k"), Icon = J.Str(b, "icon"), V = J.Num(b, "v"), Cap = J.Num(b, "cap") });
    var ab = J.Obj(o, "abyss");
    S.Abyss = new AbyssDef { Hp = J.Num(ab, "hp"), Dmg = J.Num(ab, "dmg"), PerWaveEvery = J.Num(ab, "perWaveEvery"), MaxSame = J.Num(ab, "maxSame"), BlockSize = J.Num(ab, "blockSize"), EliteEvery = J.Num(ab, "eliteEvery"), BossEvery = J.Num(ab, "bossEvery") };
    var shop = J.Arr(ab, "shop");
    if (shop != null) foreach (JObject s in shop) S.Abyss.Shop.Add(new AbyssShopItem { Id = J.Str(s, "id"), Mat = J.Bool(s, "mat"), N = J.Num(s, "n"), Price = J.Num(s, "price") });
    S.Pets = J.Map(J.Obj(o, "pets"), (k, a) => new PetDef {
      Id = k, Name = J.Str(a, "name"), File = J.Str(a, "file"), Role = J.Str(a, "role"), Ability = J.Str(a, "ability"), El = J.Str(a, "el"), Desc = J.Str(a, "desc"),
      Source = J.Str(a, "source"), Quest = J.Str(a, "quest"), Currency = J.Str(a, "currency"), BossDrop = J.Bool(a, "bossDrop"),
      Cd = J.Num(a, "cd"), Radius = J.Num(a, "radius"), Dur = J.Num(a, "dur"), Pct = J.Num(a, "pct"), Heal = J.Num(a, "heal"), Shield = J.Num(a, "shield"), Price = J.Num(a, "price"),
    });
    var pl = J.Obj(o, "petLevel"); S.PetLevel = new PetLevelDef { Max = J.Num(pl, "max"), Power = J.Num(pl, "power"), Cd = J.Num(pl, "cd"), Feed = J.Num(pl, "feed"), Coins = J.Num(pl, "coins") };
    S.Quests = J.Map(J.Obj(o, "quests"), (k, a) => {
      var rw = J.Obj(a, "reward");
      return new QuestDef { Id = k, Name = J.Str(a, "name"), Desc = J.Str(a, "desc"), Daily = J.Bool(a, "daily"),
        Reward = new QuestReward { Coins = J.Num(rw, "coins"), Feed = J.Num(rw, "feed"), Potion = J.Num(rw, "potion"), Mat = J.Num(rw, "mat"), Token = J.Num(rw, "token"), Pet = J.Str(rw, "pet") } };
    });
    S.Skins = J.Map(J.Obj(o, "skins"), (k, a) => new SkinDef { Name = J.Str(a, "name"), Filter = J.Str(a, "filter"), Currency = J.Str(a, "currency"), Season = J.Str(a, "season"), Hero = J.Str(a, "hero"), Sprite = J.Str(a, "sprite"), Rarity = J.Str(a, "rarity"), Price = J.Num(a, "price") });
    var chs = J.Obj(o, "chests");
    if (chs != null) foreach (var kv in chs) {
      var a = kv.Value as JObject; if (a == null) continue;   // «_note» — строка
      var c = new ChestDef { Name = J.Str(a, "name"), Color = J.Str(a, "color"), Currency = J.Str(a, "currency"), Price = J.Num(a, "price"), Grow = J.Num(a, "grow"), PityRare = J.Num(a, "pityRare"), PityEpic = J.Num(a, "pityEpic") };
      foreach (JObject d in J.Arr(a, "drops")) c.Drops.Add(new ChestDropDef { Kind = J.Str(d, "kind"), Rarity = J.Str(d, "rarity"), Ids = J.StrList(d, "ids"), N = J.Num(d, "n"), W = J.Num(d, "w") });
      S.Chests[kv.Key] = c;
    }
    var zss = J.Obj(o, "zsets");
    if (zss != null) foreach (var kv in zss) {
      var a = kv.Value as JObject; if (a == null) continue;
      var z = new ZsetDef { Name = J.Str(a, "name"), Color = J.Str(a, "color"), Discount = J.Num(a, "discount") };
      foreach (JObject d in J.Arr(a, "parts")) z.Parts.Add(new ZsetPart { Kind = J.Str(d, "kind"), Id = J.Str(d, "id"), N = J.Num(d, "n"), V = J.Num(d, "v") });
      S.Zsets[kv.Key] = z;
    }
    var ach = J.Arr(o, "achievements");
    if (ach != null) {
      S.Achievements = new List<AchievementDef>();
      foreach (JObject a in ach) S.Achievements.Add(new AchievementDef { Id = J.Str(a, "id"), Name = J.Str(a, "name"), Desc = J.Str(a, "desc"), Kind = J.Str(a, "kind"), Key = J.Str(a, "key"), Need = J.Num(a, "need"), Coins = J.Num(a, "coins"), Zcoin = J.Num(a, "zcoin") });
    }
    var tal = J.Arr(o, "talents");
    if (tal != null) {
      S.Talents = new List<TalentDef>();
      foreach (JObject a in tal) S.Talents.Add(new TalentDef { Id = J.Str(a, "id"), Branch = J.Str(a, "branch"), Name = J.Str(a, "name"), Desc = J.Str(a, "desc"), K = J.Str(a, "k"), Max = J.Num(a, "max"), Lvl = J.Num(a, "lvl"), V = J.Num(a, "v") });
    }
    var tb = J.Obj(o, "talentBranches");
    if (tb != null) foreach (var p in tb.Properties()) S.TalentBranches[p.Name] = p.Value.Type == JTokenType.String ? (string)p.Value : null;
    S.Mounts = J.Map(J.Obj(o, "mounts"), (k, a) => new MountDef {
      Id = k, Name = J.Str(a, "name"), Kind = J.Str(a, "kind"), Art = J.Str(a, "art"), Sprite = J.Str(a, "sprite"), Ability = J.Str(a, "ability"), Currency = J.Str(a, "currency"),
      Desc = J.Str(a, "desc"), Season = J.Str(a, "season"), El = J.Str(a, "el"),
      H = J.Num(a, "h"), Speed = J.Num(a, "speed"), Hp = J.Num(a, "hp"), Mult = J.Num(a, "mult"), Floor = J.Num(a, "floor"), Price = J.Num(a, "price"), Cd = J.Num(a, "cd"),
      Range = J.Num(a, "range"), Seat = J.Num(a, "seat"), Saddle = J.NumArr(J.Get(a, "saddle")), Hover = J.Bool(a, "hover"),
    });
    var sea = J.Obj(o, "seasons");
    if (sea != null) S.Seasons = J.Map(sea, (k, a) => new SeasonDef {
      Id = k, Name = J.Str(a, "name"), TokenName = J.Str(a, "tokenName"), Icon = J.Str(a, "icon"), Color = J.Str(a, "color"), Fx = J.Str(a, "fx"), Mount = J.Str(a, "mount"), Skin = J.Str(a, "skin"),
      From = J.NumArr(J.Get(a, "from")), To = J.NumArr(J.Get(a, "to")),
    });
    var fs = J.Arr(o, "festShop");
    if (fs != null) foreach (JObject a in fs) S.FestShop.Add(new FestShopItem { Kind = J.Str(a, "kind"), Id = J.Str(a, "id"), N = J.Num(a, "n"), Price = J.Num(a, "price") });
    var net = J.Obj(o, "net"); S.Net = new NetDef { Url = J.Str(net, "url"), Api = J.Str(net, "api"), VerifyPurchases = J.Bool(net, "verifyPurchases"), GoogleClientId = J.Str(net, "googleClientId"), Topup = J.Bool(net, "topup") };
    var tel = J.Obj(o, "telemetry"); S.Telemetry = new TelemetryDef { Enabled = J.Bool(tel, "enabled"), OptIn = J.Bool(tel, "optIn") };
    return S;
  }

  static GameData Build(Dictionary<string, JObject> raw) {
    var D = new GameData();
    foreach (JObject h in J.Arr(raw["heroes"], "list")) { var d = ParseHero(h); D.Heroes[d.Id] = d; D.HeroOrder.Add(d.Id); }
    D.Skills = J.Map(J.Obj(raw["skills"], "list"), ParseSkill);
    var it = raw["items"];
    D.Classes = J.Map(J.Obj(it, "classes"), (k, c) => new ClassDef { Name = J.Str(c, "name"), Kind = J.Str(c, "kind"), Icon = J.Str(c, "icon"), Range = J.Num(c, "range"), Arc = J.Num(c, "arc"), SpeedMul = J.Num(c, "speedMul"), ProjSpeed = J.Num(c, "projSpeed"), Splash = J.Num(c, "splash"), Returns = J.Bool(c, "returns"), Homing = J.Bool(c, "homing") });
    D.Rarity = J.Map(J.Obj(it, "rarity"), (k, r) => new RarityDef { Name = J.Str(r, "name"), Color = J.Str(r, "color") });
    D.Weapons = J.Map(J.Obj(it, "weapons"), ParseWeapon);
    D.Armor = J.Map(J.Obj(it, "armor"), ParseArmor);
    D.Consumables = J.Map(J.Obj(it, "consumables"), ParseConsumable);
    D.Materials = J.Map(J.Obj(it, "materials"), ParseMaterial);
    D.Pickups = J.Map(J.Obj(it, "pickups"), ParsePickup);
    D.Seeds = J.Map(J.Obj(it, "seeds"), ParseSeed);
    foreach (JObject r in J.Arr(it, "recipes")) D.Recipes.Add(new RecipeDef { Out = J.Str(r, "out"), Mat = J.NumMap(J.Obj(r, "mat")), Coins = J.Num(r, "coins"), Floor = J.Num(r, "floor") });
    var u = J.Obj(it, "upgrade");
    D.Upgrade = new UpgradeDef { Max = J.Num(u, "max"), AtkPerLevel = J.Num(u, "atkPerLevel"), CoinsBase = J.Num(u, "coinsBase"), CoinsPerFloor = J.Num(u, "coinsPerFloor"), MatCount = J.Num(u, "matCount") };

    var el = raw["elements"];
    D.Elements = J.Map(J.Obj(el, "list"), ParseElement);
    var m = J.Obj(el, "mult");
    D.ElementMult = new ElementMultDef { Strong = J.Num(m, "strong"), Weak = J.Num(m, "weak"), WetLightning = J.Num(m, "wetLightning"), Cap = J.Num(m, "cap") };
    var eff = J.Obj(el, "effects");
    if (eff != null) foreach (var p in eff.Properties()) D.ElementEffects[p.Name] = p.Value.Type == JTokenType.String ? (string)p.Value : null;
    // обратные связи: кто силён против стихии X (для подсказок «слабость босса»)
    foreach (var k in D.Elements.Keys) { D.ElementWeakTo[k] = new List<string>(); D.ElementResists[k] = new List<string>(); }
    foreach (var k in D.Elements.Keys) {
      foreach (var t in D.Elements[k].Strong) D.ElementWeakTo[t].Add(k);
      foreach (var t in D.Elements[k].Resisted) D.ElementResists[t].Add(k);
    }

    D.Enemies = J.Map(J.Obj(raw["enemies"], "list"), ParseEnemy);
    var es = J.Obj(raw["enemies"], "scaling");
    D.EnemyScaling = new EnemyScalingDef { HpPerLevel = J.Num(es, "hpPerLevel"), DmgPerLevel = J.Num(es, "dmgPerLevel"), XpPerLevel = J.Num(es, "xpPerLevel"), CoinsPerLevel = J.Num(es, "coinsPerLevel"), EliteHp = J.Num(es, "eliteHp"), EliteDmg = J.Num(es, "eliteDmg"), EliteScale = J.Num(es, "eliteScale") };
    D.Bosses = J.Map(J.Obj(raw["bosses"], "list"), ParseBoss);
    var bs = J.Obj(raw["bosses"], "scaling");
    D.BossScaling = new BossScalingDef { HpPerLevel = J.Num(bs, "hpPerLevel"), DmgPerLevel = J.Num(bs, "dmgPerLevel") };

    foreach (JObject fo in J.Arr(raw["levels"], "floors")) {
      var f = new FloorDef { Id = J.Num(fo, "id"), Name = J.Str(fo, "name"), Tint = J.Str(fo, "tint"), Fx = J.Str(fo, "fx") };
      foreach (JObject lo in J.Arr(fo, "levels")) { var l = ParseLevel(lo, f); f.Levels.Add(l); D.Levels[l.Id] = l; D.LevelOrder.Add(l.Id); }
      D.Floors.Add(f);
    }

    D.Sys = ParseSystems(raw["systems"]);
    foreach (var kv in D.Sys.WeaponSkills) D.Skills[kv.Key] = kv.Value;
    foreach (var kv in D.Sys.Materials) D.Materials[kv.Key] = kv.Value;
    return D;
  }

  static SpriteFrameDef ParseFrame(string k, JObject o) { return new SpriteFrameDef { Src = J.Str(o, "src"), W = J.Num(o, "w"), H = J.Num(o, "h") }; }
  static void ParseSprites(GameData D, JObject o) {
    D.Sprites = J.Map(J.Obj(o, "sprites"), (k, s) => new SpriteDef { Kind = J.Str(s, "kind"), Pivot = J.NumArr(J.Get(s, "pivot")), Frames = J.Map(J.Obj(s, "frames"), ParseFrame) });
    var ic = J.Obj(o, "icons");
    if (ic != null) foreach (var p in ic.Properties()) D.Icons[p.Name] = p.Value.Type == JTokenType.String ? (string)p.Value : null;
    D.Maps = J.Map(J.Obj(o, "maps"), ParseFrame);
    var tfx = J.Arr(o, "townFx");
    if (tfx != null) foreach (JObject f in tfx) D.TownFx.Add(new TownFx { Src = J.Str(f, "src"), X = J.Num(f, "x"), Y = J.Num(f, "y"), W = J.Num(f, "w"), H = J.Num(f, "h"), Fw = (int)J.Num(f, "fw"), Fh = (int)J.Num(f, "fh"), N = (int)J.Num(f, "n"), Cols = (int)J.Num(f, "cols"), Fps = J.Num(f, "fps") });
  }

  // Карта: сырые строки walk (не RLE из bundle.js).
  public static NavJson LoadNav(string text) {
    var o = ParseObj(text);
    var n = new NavJson {
      Map = J.Str(o, "map"), W = J.Int(o, "w"), H = J.Int(o, "h"), Cell = J.Num(o, "cell"), ImgW = J.Num(o, "imgW"), ImgH = J.Num(o, "imgH"), Scale = J.Num(o, "scale"),
      Start = J.NumArr(J.Get(o, "start")),
    };
    var rooms = J.Arr(o, "rooms");
    if (rooms != null) foreach (JObject r in rooms) n.Rooms.Add(new NavRoomDef { Id = J.Str(r, "id"), X = J.Num(r, "x"), Y = J.Num(r, "y"), R = J.Num(r, "r"), SpawnCells = J.Num(r, "spawnCells") });
    var pts = J.Obj(o, "points");
    if (pts != null) foreach (var p in pts.Properties()) n.Points[p.Name] = J.NumArr(p.Value);
    var walk = J.Arr(o, "walk");
    n.Walk = new byte[n.W * n.H];
    for (int y = 0; y < n.H; y++) {
      var row = (string)walk[y];
      for (int x = 0; x < n.W; x++) n.Walk[y * n.W + x] = (byte)(x < row.Length && row[x] == '1' ? 1 : 0);
    }
    return n;
  }
}

}
