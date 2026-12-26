// Станции процедурного данжа (порт src/core/stations.js): оружейный автомат (покупка за монеты прямо в забеге), переплавильня
// (оружие из рук → фрагменты-материалы или оружие редкостью выше), статуя, торговец, печать испытания, события, лагерь,
// загон, тайник; автомат удачи в хабе.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

// Товар автомата или лавки: {kind: weapon | armor | pickup | item, id, roll, n, price, sold}.
public sealed partial class StockItem {
  public string Kind, Id;
  public WeaponRoll Roll;
  public double N, Price;
  public bool Sold;
}
// Что даёт плавка оружия: материал этажа, его количество и монеты.
public sealed partial class MeltGain { public string Mat; public double N, Coins; }
// «Оружие получше» (upgradeInfo) и сплав двух оружий (fuseInfo): редкость и этаж результата. Err != null — нельзя.
public sealed partial class UpgradeInfo {
  public string Err, Rarity;
  public bool Same, Temp;
  public double Plus, Floor;
}
public sealed partial class MeltResult { public string Err; public MeltGain Gain; }
// Итог переплавки в оружие получше и сплава: {id, inst} либо {err}.
public sealed partial class ForgeResult { public string Err, Id; public ItemInst Inst; }
// Итог события: {text, bless, reels, next}. Bless — подпись выбора благословения (его показывает интерфейс), иначе null.
public sealed partial class EventResult {
  public string Text, Bless;
  public List<string> Reels;
  public double Next;
}
public sealed partial class LuckPrize { public string Id; public double N; }
public sealed partial class LuckResult {
  public string Err, Tier;
  public List<LuckPrize> Out;
  public string[] Sym;
}

public static partial class Stations {
  static readonly string[] RAR = { "common", "uncommon", "rare", "epic" };
  static int T_ { get { return ProcGen.T; } }
  static GameData DD;
  static GameData Data { get { return DD ?? GameData.Current; } }

  // Выбор из списка по правилам rng.pick: пустой список даёт null (в JS undefined), число всё равно расходуется.
  static Func<List<string>, string> PickBy(Func<double> rnd) {
    return (a) => { int i = (int)Math.Floor(rnd() * a.Count); return i < a.Count ? a[i] : null; };
  }

  // Расставить станции по особым комнатам (вызывается из конструктора Dungeon).
  public static void Setup(World w, Dungeon dg, NavGrid nav) {
    DD = w.D;
    double floor = w.Level != null ? w.Level.Floor : 1;
    foreach (var d in nav.Proc.Deco) {
      if (!d.Station) continue;
      double x = (d.Tx + 0.5) * T_, y = (d.Ty + 1) * T_ - 2;
      if (d.Type == "vending") {
        w.Npcs.Add(new Npc { Id = "vending", Station = "vending", Action = "vending", Name = T("Оружейный автомат"), Role = T("Оружие за монеты"), X = x, Y = y, Reach = 64, Stock = VendingStock(w, floor) });
      } else if (d.Type == "forge") {
        w.Npcs.Add(new Npc { Id = "forge", Station = "forge", Action = "forge", Name = T("Переплавильня"), Role = T("Фрагменты или оружие получше"), X = x, Y = y, Reach = 70, Heat = 0 });
      } else if (d.Type == "godstatue") {
        double lvl = w.Level != null ? w.Level.Lvl : 1;
        w.Npcs.Add(new Npc { Id = "statue", Station = "godstatue", Action = "statue", Name = T("Статуя богини"), Role = T("Благословение за монеты"), X = x, Y = y, Reach = 66, Price = U.Round((30 + 12 * lvl) / 5) * 5, Used = false });
      } else if (d.Type == "stall") {
        w.Npcs.Add(new Npc { Id = "merchant", Station = "stall", Action = "vending", Name = T("Странствующий торговец"), Role = T("Броня, оружие и диковинки"), X = x, Y = y, Reach = 72, Stock = MerchantStock(w, floor),
          Title = T("Странствующий торговец"), Sub = T("покупки выпадут на пол перед лавкой") });
      } else if (d.Type == "stablepen") {
        // загон: маунт этажа (не праздничный) — сесть кнопкой атаки, ездить до конца уровня
        double floor2 = w.Level != null ? w.Level.Floor : 1; var M = Data.Sys.Mounts;
        var pool = M.Keys.FindAll((id) => string.IsNullOrEmpty(M[id].Season) && U.Or(M[id].Floor, 1) <= floor2);
        w.Npcs.Add(new Npc { Id = "pen", Station = "stablepen", Name = T("Загон"), Role = T("Маунт на этот уровень"), X = x, Y = y, Reach = 1 });
        if (pool.Count > 0) w.SpawnMount(w.Rng.Pick(pool), x, y + 52, new MountOpts { Wild = true });
      } else if (d.Type == "ev_camp") {
        // лагерь: двое героев, которых нет в отряде, — нанять на весь забег
        double lvl = w.Level != null ? w.Level.Lvl : 1; var DD2 = Data;
        var taken = new HashSet<string>(); foreach (var h in w.Heroes) taken.Add(h.Id);
        var pool = DD2.HeroOrder.FindAll((id) => !taken.Contains(id) && DD2.Heroes[id].Art); var offers = new List<string>();
        while (offers.Count < 2 && pool.Count > 0) { int at = w.Rng.Int(0, pool.Count - 1); offers.Add(pool[at]); pool.RemoveAt(at); }
        w.Npcs.Add(new Npc { Id = "camp", Station = "ev_camp", Event = "camp", Action = "camp", Name = T("Лагерь наёмников"), Role = T("Союзник на забег за монеты"), X = x, Y = y, Reach = 72, Offers = offers, Lvl = lvl, Price = U.Round((90 + 30 * lvl) / 10) * 10 });
      } else if (!string.IsNullOrEmpty(d.Event)) {
        string[] EV = null;
        switch (d.Event) {
          case "traveler": EV = new[] { T("Раненый путник"), T("Просит зелье") }; break;
          case "fortune": EV = new[] { T("Гадалка"), T("Судьба за монеты") }; break;
          case "alchemist": EV = new[] { T("Алхимик"), T("Сила за здоровье") }; break;
          case "slots": EV = new[] { T("Игровой автомат"), T("Испытайте удачу") }; break;
        }
        double lvl = w.Level != null ? w.Level.Lvl : 1;
        // неизвестное событие: в JS — TypeError (EV[0] у undefined), здесь — NullReferenceException
        w.Npcs.Add(new Npc { Id = "event", Station = d.Type, Action = "event", Event = d.Event, Name = EV[0], Role = EV[1], X = x, Y = y, Reach = 66, Used = false, Spins = 0, Price = U.Round((15 + 6 * lvl) / 5) * 5 });
      } else if (d.Type == "seal") {
        w.Npcs.Add(new Npc { Id = "trial", Station = "seal", Action = "trial", Name = T("Печать испытания"), Role = T("Волны стражей → редкий сундук"), X = x, Y = y, Reach = 66, Room = d.Room, Used = false });
      }
    }
    // тайная комната: редкий сундук (монеты, зелья, предмет забега, редкое оружие или броня)
    foreach (var r in nav.Rooms) {
      if (r.Type != "secret") continue;
      var pt = nav.SafeDrop(r.X, r.Y, 12); if (pt == null) continue;
      double lvl = w.Level != null ? w.Level.Lvl : 1;
      var contents = new List<ChestItem> { new ChestItem { Kind = "coin", N = U.Round(70 * (1 + 0.3 * (lvl - 1))) }, new ChestItem { Kind = "item", Id = "potion_s", N = 2 } };
      contents.Add(new ChestItem { Kind = "item", Id = w.Rng.Pick(Data.Pickups.Keys), N = 1 });
      contents.Add(new ChestItem { Kind = "item", Id = ProfileService.RndSeed(() => w.Rng.Next()), N = 1 });
      if (w.Rng.Chance(0.55)) {
        string rar = w.Rng.Chance(0.25) ? "epic" : "rare";
        contents.Add(new ChestItem { Kind = "weapon", Id = PickWeapon(w.Rng, floor, rar), N = 1 });
      } else contents.Add(new ChestItem { Kind = "item", Id = dg != null ? dg.ArmorFor(floor) : "a_cloak", N = 1 });
      w.Chests.Add(new Chest { Rare = true, Secret = true, X = pt[0], Y = pt[1], Opened = false, OpenT = 0, Contents = contents });
    }
    // тайник — сундук в центре своей комнаты
    foreach (var r in nav.Rooms) {
      if (r.Type != "chest") continue;
      var pt = nav.SafeDrop(r.X, r.Y, 12); if (pt == null) continue;
      var L = w.Level; double lvl = L != null ? L.Lvl : 1;
      var contents = new List<ChestItem> { new ChestItem { Kind = "coin", N = U.Round(40 * (1 + 0.3 * (lvl - 1))) } };
      contents.Add(new ChestItem { Kind = "item", Id = dg.FloorMat(), N = 2 });
      if (w.Rng.Chance(0.5)) contents.Add(new ChestItem { Kind = "weapon", Id = PickWeapon(w.Rng, floor, "uncommon"), N = 1 });
      if (w.Rng.Chance(0.5)) contents.Add(new ChestItem { Kind = "item", Id = "potion_s", N = 1 });
      w.Chests.Add(new Chest { Stash = true, X = pt[0], Y = pt[1], Opened = false, OpenT = 0, Contents = contents });
    }
  }

  // Оружие этажа нужной редкости (если такой нет — ближайшей доступной). pick — выбор из списка (rng.pick).
  public static string PickWeapon(Func<List<string>, string> pick, double floor, string rarity) {
    var D = Data;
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
  public static string PickWeapon(Rng rng, double floor, string rarity) { return PickWeapon((a) => rng.Pick(a), floor, rarity); }

  // Ассортимент автомата: три оружия разной редкости и зелье.
  public static List<StockItem> VendingStock(World w, double floor) {
    var rng = w.Rng; var o = new List<StockItem>();
    Func<string> roll = () => { double r = rng.Next(); return r < 0.5 ? "common" : r < 0.84 ? "uncommon" : r < 0.97 ? "rare" : "epic"; };
    var seen = new HashSet<string>();
    for (int i = 0; i < 3; i++) {
      string id = PickWeapon(rng, floor, roll());
      for (int t = 0; t < 4 && seen.Contains(id); t++) id = PickWeapon(rng, floor, roll());
      seen.Add(id);
      var def = Data.Weapons[id];
      double k = def.Rarity == "common" ? 0.7 : def.Rarity == "uncommon" ? 0.8 : def.Rarity == "rare" ? 0.95 : def.Rarity == "epic" ? 1.2 : 1;
      var wr = ProfileService.RollWeapon(id, () => rng.Next());
      o.Add(new StockItem { Kind = "weapon", Id = id, Roll = wr, Price = Math.Max(40, U.Round(ProfileService.CoinPrice(id) * k / 5) * 5), Sold = false });
    }
    o.Add(new StockItem { Kind = "item", Id = rng.Chance(0.5) ? "potion_l" : "potion_s", N = 2, Price = 0, Sold = false });
    o[3].Price = Data.Consumables[o[3].Id].Price * 2;
    return o;
  }

  // Лавка странствующего торговца: две вещи брони этажа, редкое (иногда высшее) оружие, предмет забега, большое зелье.
  public static List<StockItem> MerchantStock(World w, double floor) {
    var rng = w.Rng; var D = Data; var o = new List<StockItem>();
    var arm = D.Armor.Keys.FindAll((id) => { double f = U.Or(D.Armor[id].Floor, 1); return f <= floor && f >= floor - 1; });
    for (int i = 0; i < 2 && arm.Count > 0; i++) {
      int at = rng.Int(0, arm.Count - 1);
      string id = arm[at]; arm.RemoveAt(at);
      var a = D.Armor[id];
      o.Add(new StockItem { Kind = "armor", Id = id, N = 1, Price = Math.Max(30, U.Round(U.Or(a.Price, a.Def * 20) * 0.35 / 5) * 5), Sold = false });
    }
    string rar = rng.Chance(0.25) ? "epic" : "rare";
    string wid = PickWeapon(rng, floor, rar);
    var wr = ProfileService.RollWeapon(wid, () => rng.Next());
    o.Add(new StockItem { Kind = "weapon", Id = wid, Roll = wr, Price = Math.Max(60, U.Round(ProfileService.CoinPrice(wid) * 0.85 / 5) * 5), Sold = false });
    o.Add(new StockItem { Kind = "pickup", Id = rng.Pick(D.Pickups.Keys), N = 1, Price = 25 + floor * 10, Sold = false });
    o.Add(new StockItem { Kind = "item", Id = "potion_l", N = 1, Price = D.Consumables["potion_l"].Price * 2, Sold = false });
    string seed = ProfileService.RndSeed(() => rng.Next());
    o.Add(new StockItem { Kind = "item", Id = seed, N = 1, Price = 40 + U.Round(D.Seeds[seed].Grow * 0.8 / 5) * 5, Sold = false });   // семя для сада
    return o;
  }

  // Покупка из автомата: оружие выпадает на пол перед автоматом — его подбирают кнопкой атаки (в руках — два оружия).
  // У торговца так же падают броня и предметы забега (броня — находка забега, надевается, если крепче).
  // Возвращает текст ошибки или null.
  public static string Buy(ProfileData pr, Npc st, int idx, World w) {
    var it = st.Stock != null && idx >= 0 && idx < st.Stock.Count ? st.Stock[idx] : null;
    if (it == null || it.Sold) return T("Уже продано");
    if (pr.Coins < it.Price) return T("Не хватает монет");
    if ((it.Kind == "armor" || it.Kind == "pickup") && w != null) w.DropLoot(st.X, st.Y + 26, "item", it.Id, 1);
    else if (it.Kind == "weapon") {
      if (w != null) w.DropLoot(st.X, st.Y + 26, "item", it.Id, 1, it.Roll);
      else if (ProfileService.AddWeaponDrop(pr, it.Id, it.Roll, false, true) == null) return T("Склад полон");
    } else if (!ProfileService.AddItem(pr, it.Id, it.N)) return T("Склад полон");
    pr.Coins -= it.Price;
    it.Sold = true;
    return null;
  }

  // ---------- переплавильня ----------
  // Подошёл, нажал атаку — оружие из рук ложится в печь; дальше выбор: фрагменты или оружие получше.
  // Одна плавка на печь за уровень; последнее оружие в печь не кладётся.
  static bool Equipped(ProfileData pr, string uid) { return uid == pr.Equip.Weapon || pr.Sets.Exists((s) => s.Weapon == uid); }
  public static List<ItemInst> Meltable(ProfileData pr) {
    var D = Data;
    return pr.Items.FindAll((i) => D.Weapons[i.Id] != null && !Equipped(pr, i.Uid) && !D.Weapons[i.Id].Relic);
  }
  static bool MeltMat(string m) { return !m.Contains("heart") && !m.Contains("core") && !m.Contains("token"); }
  public static MeltGain MeltGain(ItemInst inst) {
    var D = Data; var def = D.Weapons[inst.Id]; double f = U.Or(def.Floor, 1);
    var mats = D.Materials.Keys.FindAll((m) => D.Materials[m].Floor == f && MeltMat(m));
    int r = Array.IndexOf(RAR, def.Rarity);
    // нет материалов этажа — в JS mats[NaN] → undefined
    return new MeltGain { Mat = mats.Count > 0 ? mats[(inst.Id.Length + r) % mats.Count] : null, N = 2 + r * 2 + U.Or(inst.Plus, 0), Coins = U.Round(15 * (1 + r) * Math.Pow(1.6, f - 1)) };
  }
  // Положить оружие из рук в печь: в руки переходит второе. Возвращает текст ошибки или null.
  public static string Load(ProfileData pr, Npc st) {
    if (st.Used) return T("Печь остывает — одна плавка на уровень");
    if (!string.IsNullOrEmpty(st.Held)) return null;
    int A = pr.ActiveSet, other = 1 - A; string uid = pr.Sets[A].Weapon; var inst = ProfileService.ItemByUid(pr, uid);
    if (inst == null) return T("Нет оружия в руках");
    if (string.IsNullOrEmpty(pr.Sets[other].Weapon)) return T("Нельзя расплавить последнее оружие — сначала подберите второе");
    if (Data.Weapons[inst.Id].Relic) return T("Реликвию не расплавить");
    st.Held = uid; st.Slot = A;
    pr.Sets[A].Weapon = null;
    ProfileService.SetActiveSet(pr, other);
    return null;
  }
  // Забрать оружие обратно (окно закрыли без выбора).
  public static void Unload(ProfileData pr, Npc st) {
    if (string.IsNullOrEmpty(st.Held)) return;
    int slot = !string.IsNullOrEmpty(pr.Sets[st.Slot].Weapon) ? 1 - st.Slot : st.Slot;
    pr.Sets[slot].Weapon = st.Held;
    ProfileService.SetActiveSet(pr, slot);
    st.Held = null;
  }
  // «Оружие получше»: редкость на ступень выше (этаж тот же); высшее — то же оружие с улучшением +1.
  public static UpgradeInfo UpgradeInfo(ProfileData pr, Npc st) {
    var D = Data; var inst = ProfileService.ItemByUid(pr, st.Held);
    if (inst == null) return new UpgradeInfo { Err = T("Нет предмета") };
    var def = D.Weapons[inst.Id]; int r = Array.IndexOf(RAR, def.Rarity);
    if (r >= 3) return new UpgradeInfo { Same = true, Plus = Math.Min(D.Upgrade.Max, U.Or(inst.Plus, 0) + 1), Floor = def.Floor, Rarity = def.Rarity, Temp = inst.Temp };
    return new UpgradeInfo { Rarity = RAR[r + 1], Floor = def.Floor, Temp = inst.Temp };
  }
  public static MeltResult Melt(ProfileData pr, Npc st) {
    var inst = ProfileService.ItemByUid(pr, st.Held);
    if (inst == null) return new MeltResult { Err = T("Нет предмета") };
    var g = MeltGain(inst);
    pr.Items = pr.Items.FindAll((i) => i.Uid != inst.Uid);
    ProfileService.AddItem(pr, g.Mat, g.N);
    pr.Coins += g.Coins;
    st.Held = null; st.Used = true;
    return new MeltResult { Gain = g };
  }
  // rng == null — как в JS без rng: выбор и свойства через Math.random.
  public static ForgeResult Upgrade(ProfileData pr, Npc st, Rng rng = null) {
    var info = UpgradeInfo(pr, st);
    if (info.Err != null) return new ForgeResult { Err = info.Err };
    var inst = ProfileService.ItemByUid(pr, st.Held); int slot = !string.IsNullOrEmpty(pr.Sets[st.Slot].Weapon) ? 1 - st.Slot : st.Slot;
    ItemInst o;
    if (info.Same) { inst.Plus = info.Plus; o = inst; }
    else {
      Func<double> next = rng != null ? (Func<double>)rng.Next : U.Random;
      Func<List<string>, string> pick = rng != null ? (Func<List<string>, string>)((a) => rng.Pick(a)) : PickBy(U.Random);
      string id = PickWeapon(pick, info.Floor, info.Rarity);
      pr.Items = pr.Items.FindAll((i) => i.Uid != inst.Uid);
      o = ProfileService.AddWeaponDrop(pr, id, ProfileService.RollWeapon(id, () => next()), info.Temp, true);
    }
    pr.Sets[slot].Weapon = o.Uid;
    ProfileService.SetActiveSet(pr, slot);
    st.Held = null; st.Used = true;
    return new ForgeResult { Id = o.Id, Inst = o };
  }
  // Два оружия одной редкости → одно редкостью выше (для склада и тестов).
  public static UpgradeInfo FuseInfo(ProfileData pr, List<string> uids) {
    var D = Data;
    if (uids.Count != 2) return new UpgradeInfo { Err = T("Положите в печь два оружия") };
    var a = ProfileService.ItemByUid(pr, uids[0]); var b = ProfileService.ItemByUid(pr, uids[1]);
    if (a == null || b == null) return new UpgradeInfo { Err = T("Нет предмета") };
    string ra = D.Weapons[a.Id].Rarity, rb = D.Weapons[b.Id].Rarity;
    if (ra != rb) return new UpgradeInfo { Err = T("Нужна одинаковая редкость") };
    if (ra == "epic") return new UpgradeInfo { Err = T("Высшее оружие уже не улучшить") };
    return new UpgradeInfo { Rarity = RAR[Array.IndexOf(RAR, ra) + 1], Floor = Math.Max(D.Weapons[a.Id].Floor, D.Weapons[b.Id].Floor), Temp = a.Temp || b.Temp };
  }
  public static ForgeResult Fuse(ProfileData pr, List<string> uids, Rng rng = null) {
    var info = FuseInfo(pr, uids);
    if (info.Err != null) return new ForgeResult { Err = info.Err };
    var ok = Meltable(pr);
    if (uids.Exists((u) => !ok.Exists((i) => i.Uid == u))) return new ForgeResult { Err = T("Это оружие нельзя переплавить") };
    Func<double> next = rng != null ? (Func<double>)rng.Next : U.Random;
    Func<List<string>, string> pick = rng != null ? (Func<List<string>, string>)((a) => rng.Pick(a)) : PickBy(U.Random);
    string id = PickWeapon(pick, info.Floor, info.Rarity);
    pr.Items = pr.Items.FindAll((i) => !uids.Contains(i.Uid));
    var inst = ProfileService.AddWeaponDrop(pr, id, ProfileService.RollWeapon(id, () => next()), info.Temp, true);   // два ушли, одно пришло: место есть всегда
    return new ForgeResult { Id = id, Inst = inst };
  }

  // ---------- события в данже ----------
  // Возвращает {text, bless} — bless: подпись выбора благословения (его показывает интерфейс), иначе null.
  public static EventResult EventAct(World w, Npc st, string act) {
    var pr = w.Profile; var h = w.Player; var rng = w.Rng; double floor = w.Level != null ? w.Level.Floor : 1;
    Action<string, string> drop = (kind, id) => { if (kind == "weapon") w.DropWeapon(st.X, st.Y + 26, id); else w.DropLoot(st.X, st.Y + 26, kind, id, 1); };
    switch (st.Event) {
      case "traveler": {
        string pot = act == "big" ? "potion_l" : "potion_s";
        if (st.Used || !(pr.Stacks[pot] > 0)) return new EventResult { Text = T("Нет зелья") };
        pr.Stacks[pot] = pr.Stacks[pot] - 1; st.Used = true;
        if (rng.Chance(0.5)) { drop("weapon", PickWeapon(rng, floor, act == "big" ? "epic" : "rare")); return new EventResult { Text = T("Путник отдал вам своё оружие") }; }
        return new EventResult { Text = T("Путник благословил вас"), Bless = T("Благодарность путника") };
      }
      case "fortune": {
        if (st.Used) return new EventResult { Text = T("Гадалка уже сказала своё") };
        if (pr.Coins < st.Price) return new EventResult { Text = T("Не хватает монет") };
        pr.Coins -= st.Price; st.Used = true;
        double r = rng.Next();
        if (r < 0.3) return new EventResult { Text = T("«Тебя ждёт сила»"), Bless = T("Предсказание гадалки") };
        if (r < 0.55) { for (int i = 0; i < 4; i++) w.DropLoot(st.X, st.Y + 26, "coin", null, Math.Ceiling(st.Price / 2)); return new EventResult { Text = T("«Золото вернётся вдвойне»") }; }
        if (r < 0.75) { drop("item", rng.Pick(Data.Pickups.Keys)); return new EventResult { Text = T("«Удача у твоих ног»") }; }
        if (r < 0.9) { for (int i = 0; i < 3; i++) drop("orb_e", null); drop("orb_h", null); return new EventResult { Text = T("«Звёзды на твоей стороне»") }; }
        h.Status.Curse = 8;
        return new EventResult { Text = T("«Дурной знак…» — проклятие на 8 с") };
      }
      case "alchemist": {
        if (act == "buy") {
          double price = Data.Consumables["potion_l"].Price * 2;
          if (pr.Coins < price) return new EventResult { Text = T("Не хватает монет") };
          pr.Coins -= price; pr.Stacks["potion_l"] = U.Or(pr.Stacks["potion_l"], 0) + 1;
          return new EventResult { Text = T("Куплено: большое зелье") };
        }
        if (st.Used) return new EventResult { Text = T("Эликсир допит") };
        if (h.Hp <= h.MaxHp * 0.25) return new EventResult { Text = T("Слишком мало здоровья") };
        h.Hp = Math.Max(1, U.Round(h.Hp - h.MaxHp * 0.2)); st.Used = true;
        w.Emit("fx", new GameEvent { Kind = "poof", X = h.X, Y = h.Y - 20, Color = "#9be22d" });
        return new EventResult { Text = T("Эликсир жжёт… и даёт силу"), Bless = T("Эликсир алхимика") };
      }
      case "slots": {
        double price = U.Round(st.Price * Math.Pow(1.3, st.Spins) / 5) * 5;
        if (pr.Coins < price) return new EventResult { Text = T("Не хватает монет") };
        pr.Coins -= price; st.Spins++;
        var sym = new List<string> { "🍒", "🔔", "⭐", "💎", "7" }; double r = rng.Next();
        List<string> reels; string text;
        if (r < 0.45) {
          reels = new List<string>(); for (int i = 0; i < 3; i++) reels.Add(rng.Pick(sym));
          if (reels[0] == reels[1] && reels[1] == reels[2]) reels[2] = sym[(sym.IndexOf(reels[2]) + 1) % 5];
          text = T("Пусто");
        } else if (r < 0.7) { reels = new List<string> { "🍒", "🍒", "🍒" }; for (int i = 0; i < 3; i++) w.DropLoot(st.X, st.Y + 26, "coin", null, Math.Ceiling(price * 2 / 3)); text = T("Монеты ×2!"); }
        else if (r < 0.85) { reels = new List<string> { "⭐", "⭐", "⭐" }; drop("orb_e", null); drop("orb_e", null); drop("orb_h", null); text = T("Сферы!"); }
        else if (r < 0.95) { reels = new List<string> { "🔔", "🔔", "🔔" }; drop("item", rng.Pick(Data.Pickups.Keys)); text = T("Предмет забега!"); }
        else { reels = new List<string> { "7", "7", "7" }; drop("weapon", PickWeapon(rng, floor, "rare")); for (int i = 0; i < 5; i++) w.DropLoot(st.X, st.Y + 26, "coin", null, price); text = T("ДЖЕКПОТ!"); }
        return new EventResult { Text = text, Reels = reels, Next = U.Round(st.Price * Math.Pow(1.3, st.Spins) / 5) * 5 };
      }
    }
    return new EventResult { Text = "" };
  }

  // Автомат удачи в хабе: попытка за монеты — материалы, зелья, семена, корм, жетон, оружие (обычное — высшее).
  public const double LUCK_PRICE = 150;
  public static LuckResult LuckSpin(ProfileData pr, Func<double> rnd = null) {
    rnd = rnd ?? U.Random;
    if (pr.Coins < LUCK_PRICE) return new LuckResult { Err = T("Не хватает монет") };
    if (pr.Items.Count >= ProfileService.INV_CAP) return new LuckResult { Err = T("Склад полон — продайте лишнее у торговца") };   // может выпасть оружие
    pr.Coins -= LUCK_PRICE;
    var D = Data; double floor = ProfileService.MaxFloorUnlocked(pr), r = rnd() * 100; var o = new List<LuckPrize>();
    var pick = PickBy(rnd);
    Action<string, double> give = (id, n) => { if (ProfileService.AddItem(pr, id, n)) o.Add(new LuckPrize { Id = id, N = n }); };
    string[] sym = { "🍒", "🍒", "🔔" }; string tier = "common";
    if (r < 30) {
      var mats = D.Materials.Keys.FindAll((m) => U.Truthy(D.Materials[m].Floor) && D.Materials[m].Floor <= floor && MeltMat(m));
      if (mats.Count > 0) { string m = pick(mats); double n = 2 + Math.Floor(rnd() * 2); give(m, n); }
      sym = new[] { "🔔", "🍒", "🔔" };
    } else if (r < 50) { give("potion_s", 2); if (rnd() < 0.3) give("potion_l", 1); sym = new[] { "🍒", "🍒", "🍒" }; }
    else if (r < 65) { give(ProfileService.RndSeed(rnd), 2); sym = new[] { "🍀", "🍀", "🍒" }; }
    else if (r < 75) { give("pet_food", 3); sym = new[] { "🍒", "🔔", "🍒" }; }
    else if (r < 85) { give("skill_token", 1); sym = new[] { "⭐", "⭐", "🔔" }; tier = "good"; }
    else {
      string rar = r < 93 ? "uncommon" : r < 98 ? "rare" : "epic"; string id = PickWeapon(pick, floor, rar);
      if (ProfileService.AddWeaponDrop(pr, id, ProfileService.RollWeapon(id, rnd), false) != null) o.Add(new LuckPrize { Id = id, N = 1 });
      sym = rar == "epic" ? new[] { "7", "7", "7" } : rar == "rare" ? new[] { "💎", "💎", "💎" } : new[] { "⭐", "⭐", "⭐" }; tier = rar;
    }
    pr.Stats["luck"] = U.Or(pr.Stats["luck"], 0) + 1;
    return new LuckResult { Out = o, Sym = sym, Tier = tier };
  }
}

}
