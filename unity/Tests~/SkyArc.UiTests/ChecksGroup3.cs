// Функциональные проверки окон группы 3 (питомник, сад, конюшня, праздничная лавка, автомат удачи, задания, обучение):
// нажатие кнопки окна (по ключу из kit.Clickables) должно менять профиль ровно так, как функция ядра, которую вызывает JS,
// применённая к копии профиля. Часы (U.NowMs) зафиксированы, случайность (U.RandomSource) — с одинаковым зерном.
//   dotnet run -c Release --no-build -- --checks3
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using SkyArc.Ui;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.UiTests {

static class ChecksGroup3 {
  sealed class Seeded : IRandomSource { readonly Rng r; public Seeded(long s) { r = new Rng(s); } public double Next() { return r.Next(); } }

  static Kit kit; static HubUi hub; static Windows win; static Canvas screen; static Game game, refGame; static GameData D;
  static readonly List<string> toasts = new List<string>();
  static long now = 1767225600000;   // 2026-01-01 00:00 UTC
  static int pass, fail;

  static void Frame(List<Ptr> ptrs = null) {
    kit.Ptrs.Clear(); if (ptrs != null) kit.Ptrs.AddRange(ptrs);
    kit.Clickables = new List<KeyValuePair<string, Box>>();
    kit.Begin(screen.GetContext(), 1280, 720, 1, 1);
    if (hub.Open != null) hub.Frame(); else if (win.Open != null) win.Frame();
    kit.End();
  }
  static bool Has(string key) { Frame(); return kit.Clickables.Any((c) => c.Key == key); }
  // Нажать кнопку окна по ключу (прокручивая окно колесом, пока она не появится).
  static bool Press(string key) {
    for (int i = 0; i < 30; i++) {
      Frame();
      var c = kit.Clickables.FirstOrDefault((x) => x.Key == key);
      if (c.Key != null) {
        Frame(new List<Ptr> { new Ptr { Id = 1, X = c.Value.Cx, Y = c.Value.Cy, Pressed = true, Held = true } });
        Frame(new List<Ptr> { new Ptr { Id = 1, X = c.Value.Cx, Y = c.Value.Cy, Released = true } });
        return true;
      }
      kit.Wheel = 120; kit.MouseX = 640; kit.MouseY = 360; Frame();
    }
    Fail("нет кнопки " + key + " (окно " + (hub.Open ?? "закрыто") + ")");
    return false;
  }

  static void Ok(bool c, string what) { if (c) pass++; else Fail(what); }
  static void Fail(string what) { fail++; Console.WriteLine("  FAIL " + what); }
  static string Snap(ProfileData p) { var j = JObject.Parse(p.ToJson()); j.Remove("lastSaveAt"); return j.ToString(Formatting.None); }
  static ProfileData Clone(ProfileData p) { return ProfileData.FromJObject(JObject.Parse(p.ToJson())); }   // без Load: та не трогает забег (runBackup)
  static void Same(ProfileData a, ProfileData b, string what) {
    string sa = Snap(a), sb = Snap(b);
    if (sa == sb) { pass++; Console.WriteLine("  ok   " + what); return; }
    int i = 0; while (i < sa.Length && i < sb.Length && sa[i] == sb[i]) i++;
    Fail(what + ": профиль окна отличается от ядра у «…" + sa.Substring(Math.Max(0, i - 60), Math.Min(140, sa.Length - Math.Max(0, i - 60))) + "» / «…" + sb.Substring(Math.Max(0, i - 60), Math.Min(140, sb.Length - Math.Max(0, i - 60))) + "»");
  }
  // Копия профиля для эталона: ядро вызывается на ней (refGame — для функций, которым нужна игра).
  static ProfileData Ref() { var r = Clone(game.Profile); refGame.Profile = r; return r; }
  static void Open(string name, Body obj = null) { if (hub.Open != null) hub.Close(); Ok(hub.OpenPanel(name, obj), "окно " + name + " открылось"); }

  public static int Run() {
    Console.OutputEncoding = new UTF8Encoding(false);
    I18n.Lang = "ru";
    U.NowMs = () => now;
    var src = new FileData();
    GfxHost.NewSurface = (w, h) => new NullSurface(w, h);
    GfxHost.LoadImage = (s) => new StubImage { Width = 32, Height = 32, Name = s };
    D = DataLoader.Load(src);
    Assets.Init(D, src); UiIcons.Init(D);
    kit = new Kit(); screen = GfxHost.CreateCanvas(1280, 720);
    var ui = new GameUi();
    game = new Game(D, new Mem(), ui);
    refGame = new Game(D, new Mem(), new GameUi());
    win = new Windows(kit);
    hub = new HubUi(kit) { Game = game, D = D, Win = win, Toast = (t) => toasts.Add(t), Sound = (n) => { } };
    ui.Hub = hub;
    var pr = game.Profile;
    pr.Settings.DevMoney = false; pr.Settings.DevUnlock = true;
    foreach (var l in D.LevelOrder) pr.Cleared[l] = new ClearedData { Count = 1, Best = 60 };
    pr.Coins = 200000; pr.Zcoin = 5000;
    game.StartHub(); refGame.StartHub();
    Ok(Snap(Clone(pr)) == Snap(pr), "копия профиля совпадает с исходным");

    try { Pets(); } catch (Exception e) { Fail("питомник: " + e); }
    try { Garden(); } catch (Exception e) { Fail("сад: " + e); }
    try { Stable(); } catch (Exception e) { Fail("конюшня: " + e); }
    try { Fest(); } catch (Exception e) { Fail("праздник: " + e); }
    try { Luck(); } catch (Exception e) { Fail("автомат удачи: " + e); }
    try { QuestsCheck(); } catch (Exception e) { Fail("задания: " + e); }
    try { GuideCheck(); } catch (Exception e) { Fail("обучение: " + e); }
    if (hub.Open != null) hub.Close();
    Console.WriteLine("Проверки группы 3: " + (fail == 0 ? "все прошли" : "ошибок " + fail) + " (успешно " + pass + ")");
    return fail == 0 ? 0 : 1;
  }

  static void Pets() {
    Console.WriteLine("Питомник");
    var pr = game.Profile;
    Open("pets");
    var r = Ref(); toasts.Clear();
    Press("pets:pet_spark:buy"); PF.BuyPet(r, "spark");
    Same(pr, r, "купить Искорку (монеты) = ProfileService.BuyPet");
    Ok(pr.ActivePet == "spark" && hub.Game.World.Pet != null && hub.Game.World.Pet.Id == "spark", "первый питомец сразу с вами и появился в мире");
    Ok(toasts.Contains("Новый питомец: " + D.Sys.Pets["spark"].Name), "сообщение о покупке");
    r = Ref();
    Press("pets:pet_moth:buy"); PF.BuyPet(r, "moth");
    Same(pr, r, "купить мотылька (zCoin) = ProfileService.BuyPet");
    PF.AddItem(pr, "pet_food", 12);
    r = Ref(); double lvl = PF.PetLevel(pr, "spark"), coins = pr.Coins, food = PF.Count(pr, "pet_food");
    var cost = PF.PetUpgradeCost(pr, "spark");
    Press("pets:pet_spark:up"); PF.UpgradePet(r, "spark");
    Same(pr, r, "развить Искорку = ProfileService.UpgradePet");
    Ok(PF.PetLevel(pr, "spark") == lvl + 1 && pr.Coins == coins - cost.Coins && PF.Count(pr, "pet_food") == food - cost.Feed, "уровень +1, корм и монеты списаны");
    Ok(hub.Game.World.Pet.Power.Lvl == lvl + 1, "питомец в мире пересоздан с новым уровнем");
    r = Ref();
    Press("pets:pet_moth:pick"); r.ActivePet = "moth";
    Same(pr, r, "взять мотылька (activePet)");
    Ok(hub.Game.World.Pet != null && hub.Game.World.Pet.Id == "moth", "в мире — мотылёк");
    r = Ref();
    Press("pets:petOff_0"); r.ActivePet = null;
    Same(pr, r, "оставить питомца дома");
    Ok(hub.Game.World.Pet == null, "питомца в мире нет");
    Ok(!Has("pets:petOff_0"), "кнопки «Оставить дома» больше нет");
  }

  static void Garden() {
    Console.WriteLine("Сад");
    var pr = game.Profile;
    Npc plot0 = game.World.Npcs.FirstOrDefault((n) => n.Action == "garden" && n.Plot == 0);
    Ok(plot0 != null, "грядка 0 в лобби");
    PF.AddItem(pr, "seed_petfern", 1); PF.AddItem(pr, "seed_goldvine", 1);
    Open("garden", plot0);
    var r = Ref(); toasts.Clear();
    Press("garden:gs_seed_petfern:plant"); PF.Plant(r, 0, "seed_petfern", now);
    Same(pr, r, "посадить = ProfileService.Plant");
    Ok(toasts.Contains("Посажено"), "сообщение «Посажено»");
    now += 60000;
    r = Ref();
    Press("garden:water_0"); PF.Water(r, 0, now);
    Same(pr, r, "полить через минуту = ProfileService.Water");
    Ok(pr.Garden.Plots[0].Watered && !Has("garden:water_0"), "полито, кнопка выключена");
    var st = PF.PlotState(pr, 0, now);
    now += (long)st.Left + 1000;
    Ok(Has("garden:harvest_0"), "созрело — есть «Собрать урожай»");
    r = Ref(); toasts.Clear();
    Press("garden:harvest_0"); var hr = PF.Harvest(r, 0, now);
    Same(pr, r, "собрать урожай = ProfileService.Harvest");
    Ok(toasts.Any((t) => t.StartsWith("Урожай: ")), "сообщение об урожае");
    // золотая лоза — урожай со случайностью: одно зерно для окна и ядра
    r = Ref();
    Press("garden:gs_seed_goldvine:plant"); PF.Plant(r, 0, "seed_goldvine", now);
    now += (long)(D.Seeds["seed_goldvine"].Grow * 60000) + 1000;
    r = Ref();
    U.RandomSource = new Seeded(7); Press("garden:harvest_0");
    U.RandomSource = new Seeded(7); PF.Harvest(r, 0, now);
    Same(pr, r, "урожай золотой лозы (зерно 7) = ProfileService.Harvest");
    // открыть грядку 4 (первая закрытая)
    int open = (int)PF.GardenOf(pr).Open;
    Press("garden:~plot_" + open);
    Ok(hub.gardenSel == open, "выбрана закрытая грядка " + (open + 1));
    r = Ref();
    Press("garden:unlock_0"); PF.UnlockPlot(r);
    Same(pr, r, "открыть грядку = ProfileService.UnlockPlot");
    Ok(PF.GardenOf(pr).Open == open + 1, "грядок открыто на одну больше");
  }

  static void Stable() {
    Console.WriteLine("Конюшня");
    var pr = game.Profile;
    Open("stable");
    var r = Ref(); toasts.Clear();
    Press("stable:m_boar:buy"); PF.BuyMount(r, "boar");
    Same(pr, r, "купить вепря (монеты) = ProfileService.BuyMount");
    Ok(pr.Mounts.Active == "boar" && game.World.Mounts.Any((m) => m.Id == "boar"), "первый маунт выбран и стоит во дворе");
    r = Ref();
    Press("stable:m_walker:buy"); PF.BuyMount(r, "walker");
    Same(pr, r, "купить шагохода (zCoin) = ProfileService.BuyMount");
    r = Ref();
    Press("stable:m_walker:pick"); PF.SetMount(r, "walker");
    Same(pr, r, "выбрать шагохода = ProfileService.SetMount");
    Ok(game.World.Mounts.Count == 1 && game.World.Mounts[0].Id == "walker", "во дворе — только шагоход");
    var yard = game.World.Nav.Points["mountYard"];
    Ok(yard != null && U.Dist(game.World.Mounts[0].X, game.World.Mounts[0].Y, yard[0], yard[1]) < 60, "маунт — во дворе (у точки mountYard)");
    r = Ref();
    Press("stable:mNone_0"); PF.SetMount(r, null);
    Same(pr, r, "ходить пешком = SetMount(null)");
    Ok(game.World.Mounts.Count == 0, "двор пуст");
    Press("stable:m_boar:pick");
  }

  static void Fest() {
    Console.WriteLine("Праздничная лавка");
    var pr = game.Profile;
    pr.Settings.DevSeason = "off";
    Open("fest"); toasts.Clear(); Frame();
    Ok(hub.Open == null && toasts.Contains("Праздник закончился"), "без праздника окно не открывается");
    pr.Settings.DevSeason = "winter";
    PF.FestSync(pr); pr.Fest.Tokens = 2000;
    game.StartHub();
    var st = game.World.Npcs.FirstOrDefault((n) => n.Action == "fest");
    Ok(st != null, "в лобби — праздничная лавка");
    Open("fest", st);
    var r = Ref(); toasts.Clear();
    Press("fest:f_2:buy"); PF.FestBuy(r, 2);
    Same(pr, r, "купить жетон навыка за жетоны = ProfileService.FestBuy(2)");
    Ok(toasts.Contains("Куплено"), "сообщение «Куплено»");
    r = Ref();
    Press("fest:f_0:buy"); PF.FestBuy(r, 0);
    Same(pr, r, "купить праздничного маунта = ProfileService.FestBuy(0)");
    Ok(pr.Mounts.Owned.Contains("sled") && !Has("fest:f_0:buy"), "сани куплены, кнопки покупки нет");
    r = Ref();
    Press("fest:f_1:buy"); PF.FestBuy(r, 1);
    Same(pr, r, "купить праздничный скин = ProfileService.FestBuy(1)");
    pr.Settings.DevSeason = null;
  }

  static void Luck() {
    Console.WriteLine("Автомат удачи");
    var pr = game.Profile;
    Open("luck");
    for (int seed = 1; seed <= 12; seed++) {
      var r = Ref();
      U.ResetUid(5000 + seed); U.RandomSource = new Seeded(seed); Press("luck:luck_0");
      U.ResetUid(5000 + seed); U.RandomSource = new Seeded(seed); var lr = Stations.LuckSpin(r);
      Same(pr, r, "попытка с зерном " + seed + " (" + lr.Tier + ") = Stations.LuckSpin");
      Ok(hub.luckLast != null && string.Join("", hub.luckLast.Sym) == string.Join("", lr.Sym), "барабаны окна = результат ядра");
    }
    U.RandomSource = new SystemRandomSource();
    pr.Coins = 100; Frame();
    Ok(!Has("luck:luck_0"), "без монет кнопка выключена");
    pr.Coins = 200000;
    Press("luck:luck_1"); Ok(hub.Open == null, "«Уйти» закрывает окно");
  }

  static void QuestsCheck() {
    Console.WriteLine("Задания");
    var pr = game.Profile;
    game.StartHub(); refGame.StartHub();
    Quests.Refresh(pr);
    Open("quests");
    var r = Ref();
    Press("quests:q_crates:take"); Quests.Start(refGame, "crates");
    Same(pr, r, "взять «ящики» = Quests.Start");
    Ok(hub.Open == null && pr.Quests.Active != null && pr.Quests.Active.Id == "crates" && game.World.Props.Count((o) => o.Quest == "crates") == refGame.World.Props.Count((o) => o.Quest == "crates"), "окно закрыто, задание активно, объекты задания расставлены как у ядра");
    Open("quests");
    Ok(!Has("quests:q_lamps:take"), "другие задания не взять, пока есть текущее");
    r = Ref();
    Press("quests:q_crates:drop"); Quests.Abandon(refGame);
    Same(pr, r, "бросить = Quests.Abandon");
    // готовка: три попадания в зелёную зону
    r = Ref();
    U.RandomSource = new Seeded(3); Press("quests:q_cook:take");
    U.RandomSource = new Seeded(3); Quests.Start(refGame, "cook");
    Ok(hub.Open == "cook", "открыта готовка");
    int guard = 0;
    while (hub.Open == "cook" && guard++ < 5000) {
      Frame();
      double p = 50 + 50 * Math.Sin((hub.cookT + 0.048) * 3.4);   // положение в кадре отпускания (Press рисует ещё три кадра)
      if (p >= hub.cookZone + 2 && p <= hub.cookZone + 18) Press("cook:ckBtn_0");
    }
    Quests.Complete(refGame, "cook");
    Same(pr, r, "готовка: три попадания = Quests.Complete(cook)");
    Ok(Quests.State(pr, "cook") == "done", "готовка выполнена");
    // урок стихий: сначала неверный ответ, затем верные
    r = Ref();
    Open("quests");
    Press("quests:q_lesson:take"); Quests.Start(refGame, "lesson");
    Ok(hub.Open == "lesson", "открыт урок");
    toasts.Clear();
    var q0 = hub.lessonQs[0]; string wrong = q0.Options.First((k) => k != q0.Right);
    Press("lesson:a_" + wrong);
    Ok(toasts.Contains("Подсказка: окно стихий — кнопка K") && !Has("lesson:a_" + wrong) && hub.lessonI == 0, "неверный ответ: подсказка, кнопка выключена");
    while (hub.Open == "lesson") Press("lesson:a_" + hub.lessonQs[hub.lessonI].Right);
    Quests.Complete(refGame, "lesson");
    Same(pr, r, "урок: пять ответов = Quests.Complete(lesson)");
    // разовое задание со сдачей
    Open("quests");
    r = Ref();
    Press("quests:q_q_grove:take"); Quests.Start(refGame, "q_grove");
    Same(pr, r, "взять «Маленький спутник» = Quests.Start");
    PF.AddItem(pr, "pet_food", 3);
    r = Ref();
    Open("quests");
    Press("quests:q_q_grove:turn"); Quests.TurnIn(refGame);
    Same(pr, r, "сдать = Quests.TurnIn");
    Ok(pr.Pets["grove"] != null && Quests.State(pr, "q_grove") == "done", "Рощик получен, задание выполнено");
  }

  static void GuideCheck() {
    Console.WriteLine("Обучение");
    var pr = game.Profile;
    var info = hub.GuideScene("hub", game.World);
    Ok(info.Heroes && info.Quests && info.Pets, "в хабе открыты герои, задания, питомцы");
    Ok(hub.GuideTick(game.World, pr, game.World.Player) == null && hub.GuideBtn == null, "в хабе шага нет");
    // новичок в данже: первый шаг — «двигайтесь», подсветка джойстика
    var fresh = Clone(pr); fresh.Guide = new GuideData(); fresh.Settings.DevUnlock = false;
    game.Profile = fresh;
    game.StartLevel(D.LevelOrder[0]);
    var w = game.World;
    hub.GuideTouch = true;
    string text = hub.GuideTick(w, fresh, w.Player);
    Ok(text == Guide.STEPS.First((s) => s.Id == "move").Text[0] && hub.GuideBtn == "joy", "первый шаг — движение, подсвечен джойстик");
    w.Player.X += 200;
    Ok(hub.GuideTick(w, fresh, w.Player) == null && Guide.StepDone(fresh, "move"), "шаг засчитан после 90+ px");
    var r = Clone(fresh);
    hub.GuideSkip(); Guide.Skip(r);
    Same(fresh, r, "пропустить обучение = Guide.Skip");
    toasts.Clear();
    hub.GuideEvent(new GameEvent { Type = "roomClear" });
    Ok(toasts.Count == 2 && Guide.StepDone(fresh, "tipClear"), "зачистка комнаты: две подсказки один раз");
    game.Profile = pr; game.StartHub();
  }
}

}
