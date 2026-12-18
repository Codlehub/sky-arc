// Функциональные проверки окон группы 1 (кузнец, алтарь сундуков, магазин zCoin, справочник):
// нажатие кнопки окна (по ключу из kit.Clickables) меняет профиль ровно так же, как функция ядра, которую вызывает JS,
// на копии профиля с тем же ГСЧ.   dotnet run -c Release --no-build -- --checks1
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using SkyArc.Ui;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.UiTests {

static class ChecksGroup1 {
  sealed class SeedRnd : IRandomSource { readonly Random r; public SeedRnd(int s) { r = new Random(s); } public double Next() { return r.NextDouble(); } }

  static Kit kit; static HubUi hub; static Windows win; static Canvas screen; static Game game; static GameData D;
  static readonly List<string> toasts = new List<string>();
  static readonly List<string> texts = new List<string>();
  static int fails, passes;

  static void Frame(List<Ptr> ptrs) {
    var g = screen.GetContext();
    kit.Ptrs.Clear(); if (ptrs != null) kit.Ptrs.AddRange(ptrs);
    kit.Clickables = new List<KeyValuePair<string, Box>>();
    kit.Begin(g, 1280, 720, 1, 1);
    if (hub.Open != null) hub.Frame(); else if (win.Open != null) win.Frame();
    kit.End();
  }
  static bool Has(string key) { Frame(null); return kit.Clickables.Any((c) => c.Key == key); }
  // Найти кнопку по ключу (с прокруткой окна вниз, если её не видно) и нажать. Перед нажатием — сид ГСЧ, если задан.
  static bool Press(string key, int? seed = null) {
    kit.Wheel = -100000; kit.MouseX = 640; kit.MouseY = 360; Frame(null);   // с верха окна
    for (int i = 0; i < 40; i++) {
      Frame(null);
      var c = kit.Clickables.FirstOrDefault((x) => x.Key == key);
      if (c.Key != null) {
        if (seed.HasValue) U.RandomSource = new SeedRnd(seed.Value);
        Frame(new List<Ptr> { new Ptr { Id = 1, X = c.Value.Cx, Y = c.Value.Cy, Pressed = true, Held = true } });
        Frame(new List<Ptr> { new Ptr { Id = 1, X = c.Value.Cx, Y = c.Value.Cy, Released = true } });
        return true;
      }
      kit.Wheel = 300; kit.MouseX = 640; kit.MouseY = 360;
    }
    return false;
  }
  static void Ok(bool cond, string what) {
    if (cond) { passes++; Console.WriteLine("  ok   " + what); } else { fails++; Console.WriteLine("  FAIL " + what); }
  }
  static ProfileData Clone(ProfileData p) { return ProfileData.FromJObject(JObject.Parse(p.ToJson())); }
  // Отпечаток профиля без uid (uid берут счётчик и время): деньги, стопки, предметы, снаряжение, сундуки, покупки.
  static string Sig(ProfileData p) {
    var sb = new StringBuilder();
    sb.Append("coins=").Append(p.Coins).Append(" zc=").Append(p.Zcoin).Append('\n');
    foreach (var k in p.Stacks.Keys.OrderBy((x) => x, StringComparer.Ordinal)) if (p.Stacks[k] != 0) sb.Append(k).Append('=').Append(p.Stacks[k]).Append(' ');
    sb.Append('\n');
    Func<string, int> idx = (uid) => p.Items.FindIndex((i) => i.Uid == uid);
    foreach (var it in p.Items) {
      sb.Append(it.Id).Append('+').Append(it.Plus).Append(' ').Append(it.Arch).Append(it.Temp ? " temp" : "");
      if (it.Extras != null) foreach (var e in it.Extras) sb.Append(' ').Append(e.K).Append(':').Append(e.V);
      sb.Append('\n');
    }
    sb.Append("set=").Append(p.ActiveSet);
    foreach (var s in p.Sets) sb.Append(" w").Append(idx(s.Weapon));
    sb.Append(" a").Append(idx(p.Equip.Armor)).Append(" h").Append(idx(p.Equip.Helmet)).Append('\n');
    foreach (var kv in p.ChestPity) sb.Append("pity ").Append(kv.Key).Append(' ').Append(kv.Value.Rare).Append('/').Append(kv.Value.Epic).Append('\n');
    sb.Append("opened=").Append(p.ChestOpened);
    foreach (var h in p.ChestHistory) sb.Append(' ').Append(h.Id).Append(':').Append(h.Rarity);
    sb.Append('\n');
    foreach (var x in p.Purchases) sb.Append("buy ").Append(x.Sku).Append(' ').Append(x.Zc).Append('\n');
    return sb.ToString();
  }
  static void Same(ProfileData got, ProfileData want, string what) {
    string a = Sig(got), b = Sig(want);
    Ok(a == b, what);
    if (a != b) Console.WriteLine("    окно:\n" + Indent(a) + "    ядро:\n" + Indent(b));
  }
  static string Indent(string s) { return string.Join("\n", s.TrimEnd('\n').Split('\n').Select((l) => "      " + l)) + "\n"; }
  static bool Toasted(string prefix) { return toasts.Any((t) => t.StartsWith(prefix, StringComparison.Ordinal)); }
  static void Open(string name) { if (hub.Open != null) hub.Close(); if (win.Open != null) win.Open = null; toasts.Clear(); hub.OpenForTest(name); }
  static void Tab(string key) { Ok(Press(key), "вкладка " + key); }

  public static int Run() {
    Console.OutputEncoding = new UTF8Encoding(false);
    I18n.Lang = "ru";
    var src = new FileData();
    GfxHost.NewSurface = (w, h) => new NullSurface(w, h);
    GfxHost.LoadImage = (s) => new StubImage { Width = 32, Height = 32, Name = s };
    D = DataLoader.Load(src);
    Assets.Init(D, src); UiIcons.Init(D);
    kit = new Kit();
    screen = GfxHost.CreateCanvas(1280, 720);
    var ui = new GameUi();
    game = new Game(D, new Mem(), ui);
    win = new Windows(kit);
    hub = new HubUi(kit) { Game = game, D = D, Win = win, Toast = (t) => toasts.Add(t), Sound = (n) => { } };
    ui.Hub = hub;
    var pr = game.Profile;
    pr.Settings.DevMoney = false; pr.Settings.DevUnlock = true;
    foreach (var l in D.LevelOrder) pr.Cleared[l] = new ClearedData { Count = 1, Best = 60 };
    game.StartHub();
    pr = game.Profile;

    Smith(); Chests(); ZShop(); Elements();

    Console.WriteLine(fails == 0 ? "Проверки группы 1: все " + passes + " прошли" : "Проверки группы 1: провалено " + fails + " из " + (fails + passes));
    return fails == 0 ? 0 : 1;
  }

  // ---------- кузнец ----------
  static void Smith() {
    Console.WriteLine("кузнец:");
    var pr = game.Profile;
    pr.Coins = 1000000;
    // создать: первый доступный рецепт оружия, материалов — ровно на один раз
    int ri = D.Recipes.FindIndex((r) => PF.RecipeAvailable(pr, r) && D.Weapons[r.Out] != null);
    var rec = D.Recipes[ri];
    foreach (var m in rec.Mat.Keys) pr.Stacks[m] = rec.Mat[m];
    Open("smith");
    var want = Clone(pr);
    U.RandomSource = new SeedRnd(11);
    int n0 = want.Items.Count; string e0 = PF.Craft(want, rec);
    if (e0 == null && want.Items.Count > n0) {   // ui.equipNew: новое оружие — во второй набор, если он пуст, иначе в руки
      var inst = want.Items[want.Items.Count - 1]; int other = 1 - (int)want.ActiveSet;
      if (string.IsNullOrEmpty(want.Sets[other].Weapon)) { want.Sets[other].Weapon = inst.Uid; PF.SetActiveSet(want, other); } else PF.SetWeapon(want, (int)want.ActiveSet, inst.Uid);
    }
    Ok(Press("smith:t_cr_" + ri), "плитка рецепта " + rec.Out);
    Ok(Press("smith:cr_" + ri + ":craft", 11), "кнопка «Создать · " + rec.Coins + " ◉» рецепта " + rec.Out);
    Same(pr, want, "создать = ProfileService.Craft + надеть новое");
    Ok(Toasted("Создано!"), "сообщение «Создано!»");
    toasts.Clear();
    Ok(Press("smith:cr_" + ri + ":craft") == false || !Toasted("Создано!"), "без материалов кнопка недоступна");

    // улучшить
    Tab("smith:~mcat_up");
    var w = pr.Items.First((i) => D.Weapons[i.Id] != null && !i.Temp && i.Plus < D.Upgrade.Max);
    var c = PF.UpgradeCost(w); pr.Stacks[c.Mat] = c.N + 3;
    want = Clone(pr); PF.Upgrade(want, w.Uid);
    double plus0 = w.Plus;
    Ok(Press("smith:t_up_" + w.Uid), "плитка оружия");
    Ok(Press("smith:up_" + w.Uid + ":up"), "кнопка «Улучшить +1 · " + c.Coins + " ◉»");
    Same(pr, want, "улучшить = ProfileService.Upgrade");
    Ok(w.Plus == plus0 + 1 && Toasted("Улучшено!"), "plus +1 и «Улучшено!»");
    toasts.Clear();
    pr.Stacks[PF.UpgradeCost(w).Mat] = 0;
    want = Clone(pr);
    Press("smith:up_" + w.Uid + ":up");
    Same(pr, want, "без материала профиль не меняется");
    Ok(Toasted("Не хватает ресурсов"), "сообщение «Не хватает ресурсов»");

    // свойства: оружие с добавками (сменить одно) и разборка
    Tab("smith:~mcat_mod");
    string rid = D.Weapons.Keys.First((id) => D.Sys.ExtrasByRarity[D.Weapons[id].Rarity] >= 2 && !D.Weapons[id].Relic);
    U.RandomSource = new SeedRnd(3);
    var rw = PF.AddWeaponDrop(pr, rid, PF.RollWeapon(rid, U.Random), false);
    want = Clone(pr);
    U.RandomSource = new SeedRnd(21); PF.Reroll(want, rw.Uid, 1);
    Ok(Press("smith:t_md_" + rw.Uid), "плитка оружия с добавками");
    Ok(Press("smith:mdb_" + rw.Uid + "_1", 21), "кнопка «Сменить …» второго свойства");
    Same(pr, want, "сменить свойство = ProfileService.Reroll(uid, 1) с тем же ГСЧ");
    Ok(Toasted("Свойство изменено"), "сообщение «Свойство изменено»");
    int disIdx = rw.Extras.Count;
    want = Clone(pr); PF.Dismantle(want, rw.Uid);
    Ok(Press("smith:mdb_" + rw.Uid + "_" + disIdx), "кнопка «Разобрать: …»");
    Same(pr, want, "разобрать = ProfileService.Dismantle");
    Ok(PF.ItemByUid(pr, rw.Uid) == null && Toasted("Разобрано"), "оружие ушло, «Разобрано»");
    var eq = PF.ItemByUid(pr, pr.Sets[(int)pr.ActiveSet].Weapon);
    Press("smith:t_md_" + eq.Uid);
    Frame(null);
    Ok(!kit.Clickables.Any((k) => k.Key == "smith:mdb_" + eq.Uid + "_" + (eq.Extras != null ? eq.Extras.Count : 0)), "у оружия в руках нет кнопки «Разобрать»");

    // слияние: два оружия одной редкости
    Tab("smith:~mcat_fuse");
    string fr = D.Weapons.Keys.First((id) => D.Weapons[id].Rarity == "common" && !D.Weapons[id].Relic);
    var a = PF.AddWeaponDrop(pr, fr, null, false); var b = PF.AddWeaponDrop(pr, fr, null, false);
    Frame(null);
    Ok(kit.Clickables.All((k) => k.Key != "smith:fuseGo_0"), "«Слить» недоступно без выбора");
    Ok(Press("smith:fs_" + a.Uid + ":sel") && Press("smith:fs_" + b.Uid + ":sel"), "выбраны два оружия");
    want = Clone(pr);
    U.RandomSource = new SeedRnd(5); var fres = Stations.Fuse(want, new List<string> { a.Uid, b.Uid });
    Ok(Press("smith:fuseGo_0", 5), "кнопка «Слить»");
    Same(pr, want, "слить = Stations.Fuse с тем же ГСЧ");
    Ok(fres.Err == null && Toasted("Слияние: " + D.Weapons[fres.Id].Name), "сообщение «Слияние: " + (fres.Id != null ? D.Weapons[fres.Id].Name : "?") + "»");
    hub.Close();
  }

  // ---------- алтарь сундуков ----------
  static void Chests() {
    Console.WriteLine("алтарь сундуков:");
    var pr = game.Profile;
    double price = PF.ChestPrice(pr, "wood");
    pr.Zcoin = 250; pr.Coins = price * 2 + 100;
    Open("chests");
    Ctx.Log = (l) => { if (l.Contains("fillText(")) texts.Add(l); };
    texts.Clear(); Frame(null); Ctx.Log = null;
    var drops = PF.ChestDrops(pr, "wood");
    Ok(Math.Abs(drops.List.Sum((d) => d.Chance) - 1) < 1e-9, "шансы в сумме дают 100%");
    Ok(texts.Any((t) => t.Contains("%")), "шансы показаны до открытия");
    var want = Clone(pr);
    U.RandomSource = new SeedRnd(77); var res = PF.OpenChest(want, "wood");
    Ok(Press("chests:open", 77), "кнопка «Открыть»");
    Same(pr, want, "открыть = ProfileService.OpenChest с тем же ГСЧ");
    Ok(!Has("chests:open"), "пока крутится лента, кнопка недоступна");
    Ok(!Toasted("Выпало"), "итог — после ленты, не сразу");
    for (int i = 0; i < 12; i++) Frame(null);
    string msg = "Выпало: " + PF.RewardName(res.Kind, res.Id) + (res.N > 1 ? " ×" + res.N : "") + " (" + D.Rarity[res.Rarity].Name + ")";
    Ok(toasts.Contains(msg), "сообщение «" + msg + "»");
    // сеянный ГСЧ ядра напрямую: тот же результат при том же сиде
    var p2 = Clone(want); var p3 = Clone(want);
    var r2 = PF.OpenChest(p2, "wood", new Rng(9).Next); var r3 = PF.OpenChest(p3, "wood", new Rng(9).Next);
    Ok(r2.Id == r3.Id && Sig(p2) == Sig(p3), "OpenChest(rng) повторяем при одном сиде");
    toasts.Clear();
    Ok(Press("chests:open"), "второе открытие");
    hub.Close();   // закрыли во время ленты — итог показан сразу
    Ok(Toasted("Выпало"), "закрытие во время ленты показывает итог");
    Ok(pr.Coins == 100 && pr.Zcoin == 250, "списаны две цены в монетах, zCoin не тронуты");
    Open("chests"); Frame(null);
    Ok(!Has("chests:open"), "монет меньше цены — кнопка недоступна");
    Ok(Press("chests:~ct_z"), "вкладка сундуков за zCoin"); Frame(null);
    Ok(Press("chests:zset_travel"), "купить сундук путника");
    Ok(pr.Zcoin == 170 && PF.Count(pr, "potion_l") >= 10, "списано 80 zC, выдано содержимое");
    pr.Zcoin = 100;
    Ok(!Has("chests:zset_cats"), "не хватает zCoin — кнопка недоступна");
    Press("chests:~ct_wood");
    hub.Close();
  }

  // ---------- магазин zCoin ----------
  // Ответить на вопрос для взрослых; wrong — неверно. false — вопроса нет.
  static bool Gate(bool wrong = false) {
    if (hub.Open != "gate") return false;
    Ctx.Log = (l) => { if (l.Contains("fillText(")) texts.Add(l); };
    texts.Clear(); Frame(null); Ctx.Log = null;
    string line = "";
    foreach (var t in texts) { var q = System.Text.RegularExpressions.Regex.Match(t, @"fillText\(([^,]*),"); if (q.Success) line += q.Groups[1].Value.Trim('"', ' ') + " "; }
    var m = System.Text.RegularExpressions.Regex.Match(line, @"(\d+) +× +(\d+)");
    if (!m.Success) { Console.WriteLine("    " + line); return false; }
    int a = int.Parse(m.Groups[1].Value), b = int.Parse(m.Groups[2].Value);
    string ans = wrong ? "1" : (a * b).ToString();
    foreach (char c in ans) { int d = c - '0'; if (!Press(d >= 1 && d <= 5 ? "gate:g1_" + (d - 1) : "gate:g2_" + ((d + 4) % 5))) return false; }
    return Press("gate:gk_0");
  }
  static void ZShop() {
    Console.WriteLine("магазин zCoin:");
    var pr = game.Profile;
    Open("zshop");
    Ok(Payments.Available() && Payments.IsTest(), "без выпуска подключён тестовый провайдер");
    var pack = D.Sys.ZcoinPacks[1];
    double z0 = pr.Zcoin;
    Ok(Press("zshop:pack_1"), "кнопка пакета " + pack.Price);
    Ok(hub.Open == "gate" && pr.Zcoin == z0, "сначала — вопрос для взрослых");
    Ok(Gate(true) && hub.Open == "gate" && Toasted("Неверно"), "неверный ответ — оплаты нет");
    Ok(Press("gate:gk_1") && hub.Open == "zshop", "«Отмена» возвращает в магазин");
    Press("zshop:pack_1"); Ok(Gate(), "верный ответ");
    Ok(hub.Open == "zpay", "открылось окно тестовой оплаты");
    Ok(Press("zpay:pay_1"), "«Отмена»");
    Ok(hub.Open == "zshop" && pr.Zcoin == z0 && pr.Purchases.Count == 0, "отмена ничего не начисляет");
    Press("zshop:pack_1"); Gate(); toasts.Clear();
    Ok(Press("zpay:pay_0"), "«Оплатить»");
    Ok(pr.Zcoin == z0 + pack.Zc + pack.Bonus, "начислено " + (pack.Zc + pack.Bonus) + " zC");
    Ok(pr.Purchases.Count == 1 && pr.Purchases[0].Sku == pack.Sku && Payments.Pending().Count == 0, "покупка записана, заказ закрыт");
    Ok(Toasted("Зачислено: +" + (pack.Zc + pack.Bonus) + " zC"), "сообщение «Зачислено»");
    // восстановление: оплаченный, но не выданный заказ
    game.Storage.Set(Payments.KEY, "[{\"orderId\":\"TEST-restore-1\",\"sku\":\"" + D.Sys.ZcoinPacks[0].Sku + "\"}]");
    toasts.Clear(); z0 = pr.Zcoin;
    Ok(Press("zshop:restore_0"), "«Восстановить покупки»");
    Ok(pr.Zcoin == z0 + D.Sys.ZcoinPacks[0].Zc + D.Sys.ZcoinPacks[0].Bonus && Toasted("Восстановлено: +"), "восстановлено и выдано");
    toasts.Clear(); Press("zshop:restore_0");
    Ok(Toasted("Нет покупок для восстановления"), "повтор — «Нет покупок для восстановления»");
    // окно оплаты закрыли без ответа — отмена
    Press("zshop:pack_0"); Gate(); z0 = pr.Zcoin;
    hub.Back();
    Ok(hub.Open == null && pr.Zcoin == z0 && Payments.Pending().Count == 0, "закрытие окна оплаты = отмена");
    // выпуск без магазина: окно есть, покупок нет
    Payments.Use(null); D.Sys.BuildRelease = true;
    Open("zshop");
    Ctx.Log = (l) => { if (l.Contains("fillText(")) texts.Add(l); };
    texts.Clear(); Frame(null); Ctx.Log = null;
    Ok(hub.Open == "zshop" && texts.Any((t) => t.Contains("недоступны.")) && !kit.Clickables.Any((k) => k.Key.StartsWith("zshop:pack_")), "выпуск: «Покупки сейчас недоступны», пакетов нет");
    hub.Close();
    D.Sys.BuildRelease = false; pr.Settings.DevUnlock = true;
  }

  // ---------- справочник ----------
  static void Elements() {
    Console.WriteLine("справочник:");
    var pr = game.Profile;
    string seenId = D.Enemies.Keys[0], unseen = D.Enemies.Keys[D.Enemies.Keys.Count - 1];
    pr.Bestiary[seenId] = 1; pr.Bestiary.Remove(unseen);
    Open("elements");
    Ctx.Log = (l) => { if (l.Contains("fillText(")) texts.Add(l); };
    texts.Clear(); Frame(null);
    Ok(texts.Any((t) => t.Contains("Круг высших")) && texts.Any((t) => t.Contains(D.Elements[D.Elements.Keys[0]].Name)), "вкладка «Что сильнее»: круги и таблица");
    Tab("elements:~et_best"); texts.Clear(); Frame(null);
    Ok(texts.Any((t) => t.Contains("(" + D.Enemies[seenId].Name + ",")), "бестиарий: встреченный враг по имени");
    Ok(texts.Any((t) => t.Contains("(???,")), "бестиарий: невстреченные — «???»");
    Tab("elements:~et_weapons"); texts.Clear(); Frame(null);
    int known = D.Weapons.Keys.Count((id) => PF.CodexHas(pr, id));
    Ok(texts.Any((t) => t.Contains("fillText(" + known + " ,")) && texts.Any((t) => t.Contains("fillText(" + D.Weapons.Count + ",")), "оружие: «Найдено: " + known + " / " + D.Weapons.Count + "»");
    Tab("elements:~et_armor"); Tab("elements:~et_ach"); Tab("elements:~et_stats");
    texts.Clear(); Frame(null);
    Ok(texts.Any((t) => t.Contains("Врагов побеждено")), "статистика");
    Ctx.Log = null;
    hub.Close();
  }
}

}
