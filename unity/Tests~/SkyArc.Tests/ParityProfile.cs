// Паритет «данные + профиль» с JS: эталон parity_profile.json пишет parity_profile_gen.js, выполняя настоящие
// src/core/{util,data,profile,stations}.js в node. Здесь те же сценарии повторяются шаг за шагом: после каждого шага
// сравниваются результат функции, число вызовов Math.random, сохранение (строка JSON целиком или её SHA-1) и хранилище.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using P = SkyArc.Core.ProfileService;

namespace SkyArc.Tests {

public static class ParityProfile {
  static GameData D;
  static ProfileData p;
  static MemoryStorage storage;
  static long now;
  static int warns;
  static int checks, bad, shown;
  const int SHOW = 14;

  static JObject Strict(string s) { using (var r = new JsonTextReader(new StringReader(s)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double }) return JObject.Load(r); }
  static string Sha(string s) {
    using (var h = SHA1.Create()) {
      var b = h.ComputeHash(Encoding.UTF8.GetBytes(s));
      var sb = new StringBuilder();
      for (int i = 0; i < 8; i++) sb.Append(b[i].ToString("x2"));
      return sb.ToString();
    }
  }
  // Эталон лежит рядом с исходниками тестов: ищем подъёмом от папки сборки.
  static string FindFile(string name) {
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d != null && !File.Exists(Path.Combine(d.FullName, name))) d = d.Parent;
    if (d == null) throw new Exception("Не найден " + name + " (создайте: node parity_profile_gen.js)");
    return Path.Combine(d.FullName, name);
  }
  static void Fail(string where, string what) {
    bad++;
    if (shown++ < SHOW) Console.WriteLine("FAIL " + where + " — " + what);
  }
  static string Short(string s, int n = 220) { return s == null ? "null" : s.Length <= n ? s : s.Substring(0, n) + "…"; }
  static string Diff(string a, string b) {
    if (a == null || b == null) return "C# " + Short(a) + " / JS " + Short(b);
    int i = 0;
    while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
    int st = Math.Max(0, i - 40);
    return "первое расхождение на " + i + ": C#…" + a.Substring(st, Math.Min(130, a.Length - st)) + " / JS…" + b.Substring(st, Math.Min(130, b.Length - st));
  }

  // ---------- сравнение значений JSON: числа — как double, порядок ключей объектов значим ----------
  static bool IsNull(JToken t) { return t == null || t.Type == JTokenType.Null || t.Type == JTokenType.Undefined; }
  static bool IsNum(JToken t) { return t.Type == JTokenType.Integer || t.Type == JTokenType.Float; }
  static bool Same(JToken a, JToken b) {
    if (IsNull(a) || IsNull(b)) return IsNull(a) && IsNull(b);
    if (IsNum(a) || IsNum(b)) return IsNum(a) && IsNum(b) && (double)a == (double)b;
    if (a.Type != b.Type) return false;
    switch (a.Type) {
      case JTokenType.String: return (string)a == (string)b;
      case JTokenType.Boolean: return (bool)a == (bool)b;
      case JTokenType.Array: {
        var x = (JArray)a; var y = (JArray)b;
        if (x.Count != y.Count) return false;
        for (int i = 0; i < x.Count; i++) if (!Same(x[i], y[i])) return false;
        return true;
      }
      case JTokenType.Object: {
        var x = new List<JProperty>(((JObject)a).Properties()); var y = new List<JProperty>(((JObject)b).Properties());
        if (x.Count != y.Count) return false;
        for (int i = 0; i < x.Count; i++) if (x[i].Name != y[i].Name || !Same(x[i].Value, y[i].Value)) return false;
        return true;
      }
    }
    return false;
  }

  // ---------- аргументы шага ----------
  static string S(JArray a, int i) { return a != null && i < a.Count && !IsNull(a[i]) ? (string)a[i] : null; }
  static double N(JArray a, int i) { return a != null && i < a.Count && !IsNull(a[i]) ? (double)a[i] : 0; }
  static int I(JArray a, int i) { return (int)N(a, i); }
  static bool B(JArray a, int i) { return a != null && i < a.Count && !IsNull(a[i]) && (bool)a[i]; }
  static bool Has(JArray a, int i) { return a != null && i < a.Count && !IsNull(a[i]); }
  static Func<double> Rnd(JArray a, int i) {
    if (!Has(a, i)) return null;
    var g = new Rng((long)N(a, i));
    return () => g.Next();
  }
  static WeaponRoll Roll(JToken t) {
    var o = t as JObject;
    if (o == null) return null;
    var r = new WeaponRoll { Arch = J.Str(o, "arch"), Extras = null };
    var ex = J.Arr(o, "extras");
    if (ex != null) { r.Extras = new List<ExtraRoll>(); foreach (JObject e in ex) r.Extras.Add(new ExtraRoll { K = J.Str(e, "k"), V = J.Num(e, "v") }); }
    return r;
  }

  // ---------- вид результата: тот же, что строит parity_profile_gen.js ----------
  static JToken V(double v) { return J.Val(v); }
  static JToken V(string s) { return J.ValOrNull(s); }
  static JToken V(bool b) { return new JValue(b); }
  static JArray L(IEnumerable<string> l) { var a = new JArray(); foreach (var s in l) a.Add(J.ValOrNull(s)); return a; }
  static JToken Nul() { return JValue.CreateNull(); }
  static string Ne(string s) { return string.IsNullOrEmpty(s) ? null : s; }
  static JToken WsView(WeaponStats st) {
    var pr = st.Props;
    return new JObject {
      ["id"] = V(st.Id), ["defName"] = V(st.Def.Name), ["clsName"] = V(st.Cls.Name), ["clsId"] = V(st.ClsId), ["el"] = V(Ne(st.El)), ["atk"] = V(st.Atk), ["plus"] = V(st.Plus), ["mode"] = V(st.Mode),
      ["charged"] = V(Ne(st.Charged)), ["thrown"] = V(st.Thrown), ["arch"] = V(Ne(st.Arch)), ["archSkill"] = V(Ne(st.ArchSkill)),
      ["props"] = new JArray(V(pr.Stun3), V(pr.Lifesteal), V(pr.Elude), V(pr.Bleed), V(pr.Poison), V(pr.Mark), V(pr.Knock), V(pr.Ward), V(pr.Chain), V(pr.Homing), V(pr.Ricochet), V(pr.Explode)),
      ["speedK"] = V(st.SpeedK), ["critBonus"] = V(st.CritBonus),
    };
  }
  static JToken SeasonView(SeasonInfo s) { return s == null ? Nul() : new JObject { ["id"] = V(s.Id), ["key"] = V(s.Key), ["name"] = V(s.Def.Name) }; }
  static JToken Shop(List<ShopEntry> l) { var a = new JArray(); foreach (var x in l) a.Add(new JArray(V(x.Id), V(x.Price))); return a; }
  static JToken Pool(ChestPool b) { return new JObject { ["common"] = L(b.Common), ["uncommon"] = L(b.Uncommon), ["rare"] = L(b.Rare), ["epic"] = L(b.Epic) }; }

  // Правка сохранения по пути (операция patch): то же, что присваивание и delete в JS, — через JSON сохранения.
  static void Patch(JArray list) {
    var o = p.ToJObject();
    foreach (JArray it in list) {
      var path = (JArray)it[0];
      JToken cur = o;
      for (int i = 0; i < path.Count - 1; i++) cur = path[i].Type == JTokenType.Integer ? ((JArray)cur)[(int)path[i]] : ((JObject)cur)[(string)path[i]];
      var last = path[path.Count - 1];
      bool del = it.Count > 2 && !IsNull(it[2]) && (bool)it[2];
      if (last.Type == JTokenType.Integer) ((JArray)cur)[(int)last] = it[1].DeepClone();
      else if (del) ((JObject)cur).Remove((string)last);
      else ((JObject)cur)[(string)last] = it[1].DeepClone();
    }
    p = ProfileData.FromJObject(o);
  }

  static JToken Exec(string op, JArray a) {
    switch (op) {
      case "fresh": p = P.Fresh(); return null;
      case "load": p = P.Load(storage); return null;
      case "save": P.Save(p, storage); return null;
      case "reset": p = P.Reset(storage); return null;
      case "migrate": p = P.Migrate(Strict(S(a, 0))); return null;
      case "applyDev": P.ApplyDev(p); return null;
      case "consts": {
        var pp = new JArray(); foreach (var v in P.PLOT_PRICE) pp.Add(V(v));
        var ch = new JArray(); foreach (var kv in D.Sys.Chests) ch.Add(new JObject { ["id"] = V(kv.Key), ["name"] = V(kv.Value.Name), ["price"] = V(kv.Value.Price), ["grow"] = V(kv.Value.Grow), ["drops"] = V((double)kv.Value.Drops.Count) });
        return new JObject { ["key"] = V(P.KEY), ["invCap"] = V(P.INV_CAP), ["maxLevel"] = V(P.MAX_LEVEL), ["talentReset"] = V(P.TALENT_RESET), ["plotPrice"] = pp, ["chests"] = ch };
      }
      case "itemDef": { var d = P.ItemDefOf(S(a, 0)); return d == null ? Nul() : new JObject { ["name"] = V(d.Name), ["price"] = V(d.Price), ["floor"] = V(d.Floor), ["relic"] = V(d.Relic) }; }
      case "itemKind": return V(P.ItemKind(S(a, 0)));
      case "itemByUid": { var i = P.ItemByUid(p, S(a, 0)); return i != null ? V(i.Id) : Nul(); }
      case "addItem": return V(P.AddItem(p, S(a, 0), N(a, 1)));
      case "addInstance": return V(P.AddInstance(p, S(a, 0)).Uid);
      case "addWeaponDrop": { var i = P.AddWeaponDrop(p, S(a, 0), Roll(a[1]), B(a, 2), B(a, 3)); return i != null ? V(i.Uid) : Nul(); }
      case "rollWeapon": {
        var r = P.RollWeapon(S(a, 0), Rnd(a, 1));
        var ex = new JArray(); foreach (var e in r.Extras) ex.Add(new JObject { ["k"] = V(e.K), ["v"] = V(e.V) });
        return new JObject { ["arch"] = V(r.Arch), ["extras"] = ex };
      }
      case "count": return V(P.Count(p, S(a, 0)));
      case "take": return V(P.Take(p, S(a, 0), N(a, 1)));
      case "archOf": return V(P.ArchOf(P.ItemByUid(p, S(a, 0))).Name);
      case "weaponStats": return WsView(P.WeaponStatsOf(p, Has(a, 0) ? P.ItemByUid(p, S(a, 0)) : null));
      case "armorDef": { var d = P.ArmorDefOf(p); return d != null ? V(d.Name) : Nul(); }
      case "helmetDef": { var d = P.HelmetDefOf(p); return d != null ? V(d.Name) : Nul(); }
      case "isHelmet": return V(P.IsHelmet(S(a, 0)));
      case "wear": return V(P.Wear(p, S(a, 0)));
      case "heroStats": { var s = P.HeroStats(p, S(a, 0), B(a, 1), N(a, 2)); return new JObject { ["maxHp"] = V(s.MaxHp), ["def"] = V(s.Def), ["dmgMul"] = V(s.DmgMul), ["speed"] = V(s.Speed), ["armor"] = V(s.Armor) }; }
      case "heroLevel": return V(P.HeroLevel(p, S(a, 0)));
      case "heroXp": return V(P.HeroXp(p, S(a, 0)));
      case "setHeroLevel": P.SetHeroLevel(p, S(a, 0), N(a, 1)); return null;
      case "xpNeed": return V(P.XpNeed(N(a, 0)));
      case "addXP": return V(P.AddXP(p, N(a, 0), S(a, 1)));
      case "setWeapon": P.SetWeapon(p, I(a, 0), S(a, 1)); return null;
      case "setSkill": P.SetSkill(p, I(a, 0), S(a, 1)); return null;
      case "setActiveSet": return V(P.SetActiveSet(p, I(a, 0)));
      case "skillIssue": return V(P.SkillIssue(p, S(a, 0), I(a, 1)));
      case "hasSkill": return V(P.HasSkill(p, S(a, 0)));
      case "runningSkill": return V(P.RunningSkill(p, I(a, 0)));
      case "equipped": return V(P.Equipped(p, S(a, 0)));
      case "startRun": P.StartRun(p); return null;
      case "endRun": P.EndRun(p, B(a, 0)); return null;
      case "tempWeapons": return L(P.TempWeapons(p).ConvertAll((i) => i.Uid));
      case "isCleared": return V(P.IsCleared(p, S(a, 0)));
      case "isUnlocked": return V(P.IsUnlocked(p, S(a, 0)));
      case "markCleared": return V(P.MarkCleared(p, S(a, 0), N(a, 1)));
      case "maxFloorUnlocked": return V(P.MaxFloorUnlocked(p));
      case "unlockedLevels": return L(P.UnlockedLevels(p));
      case "tierOpen": return V(P.TierOpen(p, S(a, 0)));
      case "raiseTier": return V(P.RaiseTier(p, S(a, 0), N(a, 1)));
      case "hardenedOpen": return V(P.HardenedOpen(p));
      case "shopList": return Shop(P.ShopList(p));
      case "consumableList": return Shop(P.ConsumableList());
      case "isBaseLine": return V(P.IsBaseLine(S(a, 0)));
      case "buy": return V(P.Buy(p, S(a, 0), N(a, 1)));
      case "sellPrice": return V(P.SellPrice(S(a, 0), N(a, 1)));
      case "sellInstance": return V(P.SellInstance(p, S(a, 0)));
      case "sellStack": return V(P.SellStack(p, S(a, 0), N(a, 1)));
      case "recipeAvailable": return V(P.RecipeAvailable(p, D.Recipes[I(a, 0)]));
      case "canCraft": return V(P.CanCraft(p, D.Recipes[I(a, 0)]));
      case "craft": return V(P.Craft(p, D.Recipes[I(a, 0)]));
      case "upgradeCost": { var c = P.UpgradeCost(P.ItemByUid(p, S(a, 0))); return new JObject { ["coins"] = V(c.Coins), ["mat"] = V(c.Mat), ["n"] = V(c.N) }; }
      case "upgrade": return V(P.Upgrade(p, S(a, 0)));
      case "rerollCost": return V(P.RerollCost(P.ItemByUid(p, S(a, 0))));
      case "reroll": return V(P.Reroll(p, S(a, 0), I(a, 1)));
      case "dismantleGain": { var g = P.DismantleGain(P.ItemByUid(p, S(a, 0))); return new JObject { ["mat"] = V(g.Mat), ["n"] = V(g.N) }; }
      case "dismantle": return V(P.Dismantle(p, S(a, 0)));
      case "activeSkillId": return V(P.ActiveSkillId(p));
      case "skillChoices": return L(P.SkillChoices(p, Has(a, 0) ? I(a, 0) : (int?)null));
      case "altOpen": return V(P.AltOpen(p, S(a, 0), S(a, 1)));
      case "ultOf": return V(P.UltOf(p, S(a, 0)));
      case "setUlt": return V(P.SetUlt(p, S(a, 0), S(a, 1)));
      case "buyMount": return V(P.BuyMount(p, S(a, 0)));
      case "setMount": return V(P.SetMount(p, S(a, 0)));
      case "seasonNow": return SeasonView(P.SeasonNow(p, N(a, 0)));
      case "seasonNowNoProfile": return SeasonView(P.SeasonNow(null, N(a, 0)));
      case "festSync": return SeasonView(P.FestSync(p, N(a, 0)));
      case "festAdd": return V(P.FestAdd(p, N(a, 0)));
      case "festBuy": return V(P.FestBuy(p, I(a, 0)));
      case "netName": return V(P.NetName(p));
      case "buyHero": return V(P.BuyHero(p, S(a, 0)));
      case "companionWeapon": return WsView(P.CompanionWeapon(S(a, 0), N(a, 1)));
      case "partyList": return L(P.PartyList(p));
      case "coinPrice": return V(P.CoinPrice(S(a, 0)));
      case "skillRank": return V(P.SkillRank(p, S(a, 0)));
      case "skillPower": { var s = P.SkillPower(p, S(a, 0)); return new JObject { ["rank"] = V(s.Rank), ["mult"] = V(s.Mult), ["area"] = V(s.Area), ["cd"] = V(s.Cd), ["branch"] = V(s.Branch) }; }
      case "skillUpgradeCost": { var c = P.SkillUpgradeCost(p, S(a, 0)); return c == null ? Nul() : new JObject { ["tokens"] = V(c.Tokens), ["coins"] = V(c.Coins), ["mat"] = V(c.Mat), ["n"] = V(c.N) }; }
      case "upgradeSkill": return V(P.UpgradeSkill(p, S(a, 0), S(a, 1)));
      case "chestPool": return Pool(P.ChestPoolOf(p));
      case "chestPrice": return V(P.ChestPrice(p, S(a, 0)));
      case "chestDrops": {
        var r = P.ChestDrops(p, S(a, 0)); var l = new JArray();
        foreach (var d in r.List) l.Add(new JArray { V(d.Kind), V(d.Id), V(d.N), V(d.Rarity), V(d.Chance) });
        return new JObject { ["forced"] = V(r.Forced), ["list"] = l };
      }
      case "openChest": {
        var r = P.OpenChest(p, S(a, 0), Rnd(a, 1));
        return r.Err != null ? new JObject { ["err"] = V(r.Err) } : new JObject { ["kind"] = V(r.Kind), ["id"] = V(r.Id), ["n"] = V(r.N), ["rarity"] = V(r.Rarity), ["hist"] = V(P.HistoryName(p.ChestHistory[0])), ["count"] = V((double)r.List.Count) };
      }
      case "zsetPrice": return V(P.ZsetPrice(p, S(a, 0)));
      case "buyZset": return V(P.BuyZset(p, S(a, 0)));
      case "petLevel": return V(P.PetLevel(p, S(a, 0)));
      case "petPower": { var s = P.PetPowerOf(p, S(a, 0)); return new JObject { ["lvl"] = V(s.Lvl), ["mul"] = V(s.Mul), ["cd"] = V(s.Cd) }; }
      case "grantPet": P.GrantPet(p, S(a, 0)); return null;
      case "buyPet": return V(P.BuyPet(p, S(a, 0)));
      case "petUpgradeCost": { var c = P.PetUpgradeCost(p, S(a, 0)); return c == null ? Nul() : new JObject { ["feed"] = V(c.Feed), ["coins"] = V(c.Coins) }; }
      case "upgradePet": return V(P.UpgradePet(p, S(a, 0)));
      case "buySkin": return V(P.BuySkin(p, S(a, 0)));
      case "heroSkinFilter": return V(P.HeroSkinFilter(p, S(a, 0)));
      case "grantReward": {
        var o = (JObject)a[0];
        return V(P.GrantReward(p, new QuestReward { Coins = J.Num(o, "coins"), Feed = J.Num(o, "feed"), Potion = J.Num(o, "potion"), Token = J.Num(o, "token"), Mat = J.Num(o, "mat"), Pet = J.Str(o, "pet") }));
      }
      case "applyPurchase": { var o = (JObject)a[0]; return V(P.ApplyPurchase(p, new PurchaseResult { Sku = J.Str(o, "sku"), OrderId = J.Str(o, "orderId") })); }
      case "codexHas": return V(P.CodexHas(p, S(a, 0)));
      case "achieveValue": return V(P.AchieveValue(p, D.Sys.Achievements[I(a, 0)]));
      case "checkAchievements": return L(P.CheckAchievements(p).ConvertAll((x) => x.Id));
      case "talentPoints": { var t = P.TalentPoints(p, S(a, 0)); return new JObject { ["total"] = V(t.Total), ["spent"] = V(t.Spent), ["free"] = V(t.Free) }; }
      case "learnTalent": return V(P.LearnTalent(p, S(a, 0), S(a, 1)));
      case "resetTalents": return V(P.ResetTalents(p, S(a, 0)));
      case "talentFx": { var o = new JObject(); foreach (var kv in P.TalentFx(p, S(a, 0))) o[kv.Key] = V(kv.Value); return o; }
      case "gardenOf": { var g = P.GardenOf(p); return new JObject { ["open"] = V(g.Open), ["n"] = V(g.Plots.Count) }; }
      case "plotState": {
        var s = P.PlotState(p, I(a, 0), N(a, 1));
        bool grow = s.Seed != null;
        return new JObject {
          ["locked"] = V(s.Locked), ["price"] = s.Locked ? V(s.Price) : Nul(), ["empty"] = V(s.Empty), ["seed"] = V(s.Seed),
          ["k"] = grow ? V(s.K) : Nul(), ["left"] = grow ? V(s.Left) : Nul(), ["ripe"] = V(s.Ripe), ["watered"] = V(s.Watered),
        };
      }
      case "plant": return V(P.Plant(p, I(a, 0), S(a, 1), N(a, 2)));
      case "water": return V(P.Water(p, I(a, 0), N(a, 1)));
      case "unlockPlot": return V(P.UnlockPlot(p));
      case "harvest": {
        var r = P.Harvest(p, I(a, 0), N(a, 1), Rnd(a, 2));
        if (r.Err != null) return new JObject { ["err"] = V(r.Err) };
        var o = new JArray();
        foreach (var x in r.Out) o.Add(x.IsCoins ? new JObject { ["coins"] = V(x.Coins) } : new JObject { ["id"] = V(x.Id), ["n"] = V(x.N) });
        return new JObject { ["seed"] = V(r.Seed), ["out"] = o };
      }
      case "rndSeed": return V(P.RndSeed(Rnd(a, 0)));
      // подготовка состояния
      case "patch": Patch((JArray)a[0]); return null;
      case "trimItems": p.Items = p.Items.GetRange(0, Math.Min(I(a, 0), p.Items.Count)); return null;
      case "keepEquipped": p.Items = p.Items.FindAll((i) => P.Equipped(p, i.Uid)); return null;
    }
    throw new Exception("неизвестная операция " + op);
  }

  // ---------- сценарий ----------
  static int steps, scenarios, byteExact, hashed;
  static void RunScenario(JObject sc) {
    string name = (string)sc["name"];
    now = (long)(double)sc["now"];
    double tz = (double)sc["tz"];
    var mul = new Mulberry((long)(double)sc["seed"]);
    U.NowMs = () => now;
    U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.AddHours(tz);
    U.ResetUid(now % 100000);
    U.RandomSource = mul;
    D.Sys.BuildRelease = (bool)sc["release"];
    storage = new MemoryStorage(); p = null; warns = 0;
    scenarios++;
    int n = -1;
    foreach (JObject st in (JArray)sc["steps"]) {
      n++; steps++;
      string op = (string)st["op"]; var a = st["a"] as JArray;
      string where = "«" + name + "», шаг " + n + " " + op + (a != null ? " " + Short(a.ToString(Formatting.None), 160) : "");
      if (op == "clock") { now = (long)(double)a[0]; continue; }
      if (op == "release") { D.Sys.BuildRelease = (bool)a[0]; continue; }
      if (op == "storageSet") { storage.Set(P.KEY, (string)a[0]); continue; }
      int before = bad;
      try {
        if (op == "state") p = ProfileData.FromJObject(Strict((string)st["p"]));
        else {
          var r = Exec(op, a);
          checks++;
          if (!Same(st["r"], r)) Fail(where, "результат: C# " + Short(r == null ? "null" : r.ToString(Formatting.None)) + " / JS " + Short(st["r"] == null ? "null" : st["r"].ToString(Formatting.None)));
        }
      } catch (Exception e) {
        Fail(where, "исключение: " + TestUtil.FirstLines(e, 3));
      }
      if (bad == before) {
        checks++;
        if (mul.Calls != (long)(double)st["c"]) Fail(where, "вызовов Math.random: C# " + mul.Calls + " / JS " + (long)(double)st["c"]);
        if (st.Property("p") != null) {
          checks++;
          string want = IsNull(st["p"]) ? null : (string)st["p"], got = p == null ? null : p.ToJson();
          if (got != want) Fail(where, "сохранение: " + Diff(got, want)); else byteExact++;
        } else if (st.Property("h") != null) {
          checks++;
          string want = IsNull(st["h"]) ? null : (string)st["h"], got = p == null ? null : Sha(p.ToJson());
          if (got != want) Fail(where, "сохранение (SHA-1) не совпало; C#: " + Short(p == null ? null : p.ToJson(), 600)); else hashed++;
        }
        if (st.Property("s") != null) {
          checks++;
          string want = IsNull(st["s"]) ? null : (string)st["s"], got;
          if (!storage.Store.TryGetValue(P.KEY, out got)) got = null;
          if (got != want) Fail(where, "хранилище: " + Diff(got, want));
        }
        if (st.Property("w") != null) {
          checks++;
          if (warns != (int)(double)st["w"]) Fail(where, "предупреждений: C# " + warns + " / JS " + (int)(double)st["w"]);
        }
      }
      // дальше сценарий идёт по разошедшемуся состоянию — его остаток не считаем
      if (bad != before) { int rest = ((JArray)sc["steps"]).Count - n - 1; if (rest > 0) Console.WriteLine("     …сценарий прерван, не выполнено шагов: " + rest); skipped += rest; return; }
    }
  }
  static int skipped;

  // ---------- данные: каждое поле JSON должно быть загружено в типизированное описание ----------
  static int dataChecks, dataBad;
  static void DFail(string path, string what) { dataBad++; bad++; if (shown++ < SHOW) Console.WriteLine("FAIL данные " + path + " — " + what); }
  static string Cap(string s) { return char.ToUpperInvariant(s[0]) + s.Substring(1); }
  static bool IsDefault(object v) {
    if (v == null) return true;
    if (v is double) return (double)v == 0;
    if (v is int) return (int)v == 0;
    if (v is bool) return !(bool)v;
    if (v is string) return (string)v == "";
    if (v is ICollection) return ((ICollection)v).Count == 0;
    return false;
  }
  static void CmpData(JToken js, object cs, string path) {
    if (IsNull(js)) { dataChecks++; if (!IsDefault(cs)) DFail(path, "в JS null, в C# " + cs); return; }
    switch (js.Type) {
      case JTokenType.Integer: case JTokenType.Float: {
        dataChecks++;
        if (cs is double) { if ((double)cs != (double)js) DFail(path, "C# " + cs + " / JS " + js); }
        else if (cs is int) { if ((int)cs != (double)js) DFail(path, "C# " + cs + " / JS " + js); }
        else DFail(path, "число JS " + js + ", в C# " + (cs == null ? "null" : cs.GetType().Name));
        return;
      }
      case JTokenType.String: dataChecks++; if (!(cs is string) || (string)cs != (string)js) DFail(path, "C# " + (cs ?? "null") + " / JS " + js); return;
      case JTokenType.Boolean: dataChecks++; if (!(cs is bool) || (bool)cs != (bool)js) DFail(path, "C# " + (cs ?? "null") + " / JS " + js); return;
      case JTokenType.Array: {
        var arr = (JArray)js; var list = cs as IList;
        dataChecks++;
        if (list == null) { DFail(path, "массив JS, в C# " + (cs == null ? "null" : cs.GetType().Name)); return; }
        if (list.Count != arr.Count) { DFail(path, "длина: C# " + list.Count + " / JS " + arr.Count); return; }
        for (int i = 0; i < arr.Count; i++) CmpData(arr[i], list[i], path + "[" + i + "]");
        return;
      }
      case JTokenType.Object: {
        var o = (JObject)js;
        if (cs == null) { dataChecks++; DFail(path, "объект JS, в C# null"); return; }
        var t = cs.GetType();
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(OMap<>)) {
          var keys = (List<string>)t.GetProperty("Keys").GetValue(cs);
          var jk = new List<string>(); foreach (var pr in o.Properties()) if (!pr.Name.StartsWith("_")) jk.Add(pr.Name);
          dataChecks++;
          if (string.Join(",", keys) != string.Join(",", jk)) DFail(path, "ключи: C# " + Short(string.Join(",", keys)) + " / JS " + Short(string.Join(",", jk)));
          var item = t.GetProperty("Item");
          foreach (var pr in o.Properties()) if (!pr.Name.StartsWith("_")) CmpData(pr.Value, item.GetValue(cs, new object[] { pr.Name }), path + "." + pr.Name);
          return;
        }
        foreach (var pr in o.Properties()) {
          if (pr.Name.StartsWith("_")) continue;
          string at = path + "." + pr.Name;
          // поля, у которых в C# другая форма
          if (cs is EnemyDef && pr.Name == "drops") {
            var dl = ((EnemyDef)cs).Drops; var ja = (JArray)pr.Value;
            dataChecks++;
            if (dl.Count != ja.Count) { DFail(at, "длина"); continue; }
            for (int i = 0; i < ja.Count; i++) { CmpData(ja[i][0], dl[i].Id, at + "[" + i + "].id"); CmpData(ja[i][1], dl[i].Chance, at + "[" + i + "].chance"); }
            continue;
          }
          if (cs is BossPhase && pr.Name == "patterns") {
            var pl = ((BossPhase)cs).Patterns; var ja = (JArray)pr.Value;
            dataChecks++;
            if (pl.Count != ja.Count) { DFail(at, "длина"); continue; }
            for (int i = 0; i < ja.Count; i++) { var pt = (JArray)ja[i]; CmpData(pt[0], pl[i].Name, at + "[" + i + "].name"); if (pt.Count > 1) CmpData(pt[1], pl[i].Prm, at + "[" + i + "].prm"); }
            continue;
          }
          if (cs is LevelDef && pr.Name == "start") {
            var lv = (LevelDef)cs;
            if (pr.Value.Type == JTokenType.String) CmpData(pr.Value, lv.StartId, at); else CmpData(pr.Value, lv.StartXY, at);
            continue;
          }
          if (cs is SystemsDef && pr.Name == "build") { CmpData(pr.Value["release"], ((SystemsDef)cs).BuildRelease, at + ".release"); continue; }
          var f = t.GetField(Cap(pr.Name), BindingFlags.Public | BindingFlags.Instance);
          if (f == null) { dataChecks++; DFail(at, "поле не загружается: в " + t.Name + " нет " + Cap(pr.Name)); continue; }
          CmpData(pr.Value, f.GetValue(cs), at);
        }
        return;
      }
    }
  }
  static void CheckData(JObject data) {
    var heroes = (JArray)data["heroes"];
    dataChecks++;
    if (heroes.Count != D.Heroes.Count) DFail("heroes", "число героев");
    foreach (JObject h in heroes) CmpData(h, D.Heroes[(string)h["id"]], "heroes." + (string)h["id"]);
    foreach (var pr in data.Properties()) {
      if (pr.Name == "heroes") continue;
      var f = typeof(GameData).GetField(Cap(pr.Name), BindingFlags.Public | BindingFlags.Instance);
      if (f == null) { dataChecks++; DFail(pr.Name, "в GameData нет " + Cap(pr.Name)); continue; }
      CmpData(pr.Value, f.GetValue(D), pr.Name);
    }
    checks += dataChecks;
    Console.WriteLine((dataBad == 0 ? "OK   " : "FAIL ") + "данные: SA.loadData против DataLoader — сравнений " + dataChecks + ", расхождений " + dataBad);
  }

  public static int Run() {
    var exp = Strict(File.ReadAllText(FindFile("parity_profile.json")));
    var oldNow = U.NowMs; var oldRnd = U.RandomSource; var oldLocal = U.LocalTime; var oldWarn = U.Warn;
    D = TestUtil.LoadData();
    bool oldRelease = D.Sys.BuildRelease;
    P.Init(D);
    checks = bad = shown = steps = scenarios = byteExact = hashed = skipped = dataChecks = dataBad = 0;
    U.Warn = (s) => { warns++; };
    try {
      CheckData((JObject)exp["data"]);
      foreach (JObject sc in (JArray)exp["scenarios"]) {
        int before = bad;
        RunScenario(sc);
        if (!((string)sc["name"]).StartsWith("случайная") || bad != before) Console.WriteLine((bad == before ? "OK   " : "FAIL ") + (string)sc["name"] + " — шагов " + ((JArray)sc["steps"]).Count);
      }
    } finally {
      U.NowMs = oldNow; U.RandomSource = oldRnd; U.LocalTime = oldLocal; U.Warn = oldWarn;
      D.Sys.BuildRelease = oldRelease;
    }
    Console.WriteLine("Сценариев " + scenarios + ", шагов " + steps + (skipped != 0 ? " (не выполнено после расхождения: " + skipped + ")" : "") + ", сравнений " + checks +
      " (из них сохранений строка в строку: " + byteExact + ", по SHA-1: " + hashed + ", полей данных: " + dataChecks + "), расхождений " + bad);
    Console.WriteLine(bad != 0 ? "Ошибок паритета профиля: " + bad : "Паритет профиля и данных с JS подтверждён");
    return bad != 0 ? 1 : 0;
  }
}

}
