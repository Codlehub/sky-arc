// Функциональные проверки окон группы 2 (герои и снаряжение): нажатие конкретной кнопки окна (ключ из kit.Clickables)
// меняет профиль ровно так же, как функция ядра, которую вызывает JS, применённая к копии профиля.
//   dotnet run -c Release -- --checks2            проверки
//   dotnet run -c Release -- --checks2 keys <окно>  ключи кнопок окна (отладка)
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

public static class ChecksGroup2 {
  static Kit kit; static HubUi hub; static Windows win; static Canvas screen; static Game game; static GameData D;
  static readonly List<string> toasts = new List<string>();
  static int fails, passes;
  static ProfileData Pr { get { return game.Profile; } }

  static void Frame(List<Ptr> ptrs) {
    var g = screen.GetContext();
    kit.Ptrs.Clear(); if (ptrs != null) kit.Ptrs.AddRange(ptrs);
    kit.Clickables = new List<KeyValuePair<string, Box>>();
    kit.Begin(g, 1280, 720, 1, 1);
    if (hub.Open != null) hub.Frame(); else if (win.Open != null) win.Frame();
    kit.End();
  }
  // Нажать кнопку по ключу (с прокруткой окна, пока кнопка не покажется). false — кнопки нет.
  static bool Press(string key) {
    if (hub.Open != null) Top();
    for (int page = 0; page < 30; page++) {
      Frame(null);
      var c = kit.Clickables.FirstOrDefault((x) => x.Key == key);
      if (c.Key != null) {
        Frame(new List<Ptr> { new Ptr { Id = 1, X = c.Value.Cx, Y = c.Value.Cy, Pressed = true, Held = true } });
        Frame(new List<Ptr> { new Ptr { Id = 1, X = c.Value.Cx, Y = c.Value.Cy, Released = true } });
        return true;
      }
      kit.Wheel = 120; kit.MouseX = 640; kit.MouseY = 360; Frame(null);
    }
    return false;
  }
  static void Top() { for (int i = 0; i < 40; i++) { kit.Wheel = -400; kit.MouseX = 640; kit.MouseY = 360; Frame(null); } }
  static ProfileData Clone(ProfileData p) { return ProfileData.FromJObject(JObject.Parse(p.ToJson())); }
  static string Json(ProfileData p, double saveAt) { var c = Clone(p); c.LastSaveAt = saveAt; return c.ToJson(); }
  // Новые предметы получают случайный uid: у копии он заменяется на uid настоящего профиля (по порядку).
  static void AlignUids(ProfileData real, ProfileData refp, int from) {
    for (int i = from; i < real.Items.Count && i < refp.Items.Count; i++) {
      string a = refp.Items[i].Uid, b = real.Items[i].Uid;
      refp.Items[i].Uid = b;
      foreach (var s in refp.Sets) if (s.Weapon == a) s.Weapon = b;
      if (refp.Equip.Weapon == a) refp.Equip.Weapon = b;
    }
  }
  static void Ok(string name, bool cond, string detail = null) {
    if (cond) { passes++; Console.WriteLine("OK   " + name + (detail != null ? " — " + detail : "")); }
    else { fails++; Console.WriteLine("FAIL " + name + (detail != null ? " — " + detail : "")); }
  }
  // Сравнить профиль после нажатия с копией, к которой применена функция ядра.
  static void Same(string name, ProfileData refp, string extra = null) {
    string a = Json(Pr, 0), b = Json(refp, 0);
    if (a == b) { Ok(name, true, extra); return; }
    int i = 0; while (i < a.Length && i < b.Length && a[i] == b[i]) i++;
    int s = Math.Max(0, i - 80);
    Ok(name, false, "профиль отличается:\n  окно: " + a.Substring(s, Math.Min(200, a.Length - s)) + "\n  ядро: " + b.Substring(s, Math.Min(200, b.Length - s)));
  }
  static void OpenHero(string id) { if (hub.Open != null) hub.Close(); hub.OpenPanel("hero", new Npc { HeroId = id }); Top(); }
  static void OpenWin(string name) { if (hub.Open != null) hub.Close(); hub.OpenPanel(name, null); Top(); }

  public static int Run() {
    var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
    Console.OutputEncoding = new UTF8Encoding(false);
    I18n.Lang = "ru";
    var src = new FileData();
    GfxHost.NewSurface = (w, h) => new NullSurface(w, h);
    GfxHost.LoadImage = (s) => new StubImage { Width = 32, Height = 48, Name = s };
    D = DataLoader.Load(src);
    Assets.Init(D, src); UiIcons.Init(D);
    kit = new Kit();
    screen = GfxHost.CreateCanvas(1280, 720);
    var ui = new GameUi();
    game = new Game(D, new Mem(), ui);
    win = new Windows(kit);
    hub = new HubUi(kit) { Game = game, D = D, Win = win, Toast = (t) => toasts.Add(t), Sound = (n) => { } };
    ui.Hub = hub;
    foreach (var l in D.LevelOrder) Pr.Cleared[l] = new ClearedData { Count = 1, Best = 60 };
    Pr.Settings.DevMoney = false; Pr.Settings.DevUnlock = false;   // кошелёк настоящий: списания видны
    Pr.Coins = 5000000; Pr.Zcoin = 50000;
    game.StartHub();

    if (args.Length >= 3 && args[1] == "keys") {
      OpenWin(args[2]);
      Frame(null);
      foreach (var c in kit.Clickables.Select((x) => x.Key).Distinct()) Console.WriteLine(c);
      return 0;
    }

    // ---------- 1. купить героя в карточке ----------
    string buyId = D.HeroOrder.First((id) => D.Heroes[id].Art && !Pr.OwnedHeroes.Contains(id) && D.Heroes[id].Currency != "zcoin");
    {
      OpenHero(buyId);
      var refp = Clone(Pr); int n0 = Pr.Items.Count;
      string e = PF.BuyHero(refp, buyId);
      toasts.Clear();
      bool pressed = Press("hero:buy");
      AlignUids(Pr, refp, n0);
      Same("карточка: КУПИТЬ " + buyId, refp, pressed ? "сообщение: " + string.Join(" | ", toasts) : "кнопки нет");
      Ok("карточка: КУПИТЬ — ошибки ядра нет и герой куплен", pressed && e == null && Pr.OwnedHeroes.Contains(buyId));
      var npc = game.World.Npcs.FirstOrDefault((o) => o.HeroId == buyId);
      Ok("карточка: КУПИТЬ — постамент ожил", npc == null || (!npc.Locked && npc.Filter == null && npc.Role == I18n.T("Выбрать героя")), npc == null ? "героя нет на постаменте" : "роль: " + npc.Role);
    }
    // ---------- 2. сменить героя (ВЫБРАТЬ) ----------
    {
      OpenHero(buyId);
      var refp = Clone(Pr); var oldWorld = game.World;
      // heroChanged из screens.js
      refp.ActiveHero = buyId; refp.Party = refp.Party.FindAll((x) => x != buyId);
      var h = D.Heroes[refp.ActiveHero]; var w = refp.Items.Find((i) => i.Id == h.StartWeapon); var cur = PF.ItemByUid(refp, refp.Equip.Weapon);
      if (w != null && cur != null && D.HeroOrder.Exists((id) => D.Heroes[id].StartWeapon == cur.Id)) PF.SetWeapon(refp, refp.ActiveSet, w.Uid);
      foreach (var s in refp.Sets) s.Skill = null;
      double px = oldWorld.Player.X, py = oldWorld.Player.Y;
      toasts.Clear();
      bool pressed = Press("hero:pick");
      Ok("карточка: ВЫБРАТЬ — герой, пати, комплекты и оружие как в heroChanged", pressed && Pr.ActiveHero == refp.ActiveHero && string.Join(",", Pr.Party) == string.Join(",", refp.Party)
        && Pr.Equip.Weapon == refp.Equip.Weapon && Pr.ActiveSet == refp.ActiveSet && string.Join(";", Pr.Sets.Select((s) => s.Weapon + "/" + s.Skill)) == string.Join(";", refp.Sets.Select((s) => s.Weapon + "/" + s.Skill)),
        "в руках " + PF.ItemByUid(Pr, Pr.Equip.Weapon).Id);
      Ok("карточка: ВЫБРАТЬ — лобби пересобрано, игрок на месте, спрайт нового героя", game.World != oldWorld && game.World.Player.Id == buyId && game.World.Player.Sprite == D.Heroes[buyId].Sprite
        && game.World.Player.X == px && game.World.Player.Y == py && !game.World.Npcs.Exists((o) => o.HeroId == buyId), "сообщение: " + string.Join(" | ", toasts));
      Ok("карточка: ВЫБРАТЬ — окно закрыто, мир не на паузе (как onScene → closePanel)", hub.Open == null && !game.World.Paused);
    }
    // ---------- 3. ульта ----------
    {
      string hid = D.HeroOrder.FirstOrDefault((id) => D.Heroes[id].Art && D.Heroes[id].AltUlt != null && D.Heroes[id].AltUlt.Count > 0);
      if (hid != null) {
        if (!Pr.OwnedHeroes.Contains(hid)) { PF.BuyHero(Pr, hid); }
        PF.SetHeroLevel(Pr, hid, 60);
        string u = D.Heroes[hid].AltUlt[0];
        OpenHero(hid);
        var refp = Clone(Pr); PF.SetUlt(refp, hid, u);
        bool pressed = Press("hero:ult_" + u);
        Same("карточка: «Выбрать ульту» " + u, refp, pressed ? null : "кнопки нет");
        Ok("карточка: ульта выбрана", pressed && PF.UltOf(Pr, hid) == u);
      } else Ok("карточка: ульта — нет героя с альтернативной ультой", true);
    }
    // ---------- 4. прокачка навыка: путь развития и наставник ----------
    {
      string act = Pr.ActiveHero, sid = D.Heroes[act].Special;
      Pr.Stacks["skill_token"] = 50;
      foreach (var m in D.Materials) Pr.Stacks[m.Key] = 100;
      if (hub.Open != null) hub.Close(); hub.OpenPanel("tree", new Npc { HeroId = act }); Top();
      for (int step = 0; step < 3; step++) {
        double rank = PF.SkillRank(Pr, sid); string br = rank == 2 ? "a" : null;
        var refp = Clone(Pr); string e = PF.UpgradeSkill(refp, sid, br);
        toasts.Clear();
        bool pressed = Press("tree:up_" + sid + (br != null ? "_" + br : ""));
        Same("путь развития: ранг " + rank + " → " + (rank + 1) + (br != null ? " (ветка III-A)" : "") + " " + sid, refp, pressed ? "сообщение: " + string.Join(" | ", toasts) : "кнопки нет");
        Ok("путь развития: ошибки ядра нет", pressed && e == null && PF.SkillRank(Pr, sid) == rank + 1);
      }
      // наставник, вкладка «Прокачка навыков»: следующий навык с рангом I
      OpenWin("mentor");
      Press("mentor:~ht_skills");
      var choices = PF.SkillChoices(Pr, 0);
      string s2 = choices.FirstOrDefault((s) => s != sid && PF.SkillRank(Pr, s) == 1) ?? D.Heroes[act].Ult;
      int idx = -1; { var all = new List<string>(); foreach (var s in PF.SkillChoices(Pr, 0).Concat(PF.SkillChoices(Pr, 1))) if (!all.Contains(s)) all.Add(s); all.Add(D.Heroes[act].Ult); idx = all.IndexOf(s2); }
      var refp2 = Clone(Pr); PF.UpgradeSkill(refp2, s2, null);
      toasts.Clear();
      bool p2 = Press("mentor:sk" + idx + "_" + s2 + ":up");
      Same("наставник: «Ранг II» " + s2, refp2, p2 ? "сообщение: " + string.Join(" | ", toasts) : "кнопки нет");
    }
    // ---------- 5. таланты ----------
    {
      string act = Pr.ActiveHero;
      PF.SetHeroLevel(Pr, act, 12);
      var tal = D.Sys.Talents.First((x) => x.Lvl <= 12);
      if (hub.Open != null) hub.Close(); hub.OpenPanel("talents", new Npc { HeroId = act }); Top();
      for (int k = 0; k < 2; k++) {
        var refp = Clone(Pr); string e = PF.LearnTalent(refp, act, tal.Id);
        bool pressed = Press("talents:tal_" + tal.Id);
        Same("таланты: «+» " + tal.Id + " (ранг " + (k + 1) + ")", refp, pressed ? "свободных очков: " + PF.TalentPoints(Pr, act).Free : "кнопки нет");
        Ok("таланты: ошибки ядра нет", pressed && e == null);
      }
      var refr = Clone(Pr); PF.ResetTalents(refr, act);
      bool asked = Press("talents:reset_0");
      bool yes = asked && win.Open == "ask" && Press("ask_yes");
      Same("таланты: «Сбросить за 200 ◉» → «да»", refr, yes ? "окно после ответа: " + hub.Open : "вопроса нет");
      Ok("таланты: после сброса окно талантов открыто", hub.Open == "talents");
    }
    // ---------- 6. снаряжение: оружие в оба комплекта, броня, шлем, навык комплекта ----------
    {
      var weapons = D.Weapons.Keys.Where((id) => !Pr.Items.Exists((i) => i.Id == id)).Take(2).ToList();
      var w1 = PF.AddInstance(Pr, weapons[0]); var w2 = PF.AddInstance(Pr, weapons[1]);
      string armorId = D.Armor.Keys.First((id) => !PF.IsHelmet(id) && !Pr.Items.Exists((i) => i.Id == id));
      string helmId = D.Armor.Keys.First((id) => PF.IsHelmet(id) && !Pr.Items.Exists((i) => i.Id == id));
      var a1 = PF.AddInstance(Pr, armorId); var hm = PF.AddInstance(Pr, helmId);
      OpenWin("gear");
      var r1 = Clone(Pr); PF.SetWeapon(r1, 1, w1.Uid);
      bool p1 = Press("gear:gi_" + w1.Uid + ":set1");
      Same("снаряжение: «Взять 2» " + w1.Id, r1, p1 ? "комплект 2: " + Pr.Sets[1].Weapon : "кнопки нет");
      var r0 = Clone(Pr); PF.SetWeapon(r0, 0, w2.Uid);
      bool p0 = Press("gear:gi_" + w2.Uid + ":set0");
      Same("снаряжение: «Взять 1» " + w2.Id, r0, p0 ? "в руках: " + PF.ItemByUid(Pr, Pr.Equip.Weapon).Id : "кнопки нет");
      Ok("снаряжение: оружие в обоих комплектах", Pr.Sets[0].Weapon == w2.Uid && Pr.Sets[1].Weapon == w1.Uid && Pr.Equip.Weapon == w2.Uid);
      var ra = Clone(Pr); PF.Wear(ra, a1.Uid);
      bool pa = Press("gear:gi_" + a1.Uid + ":eq");
      Same("снаряжение: «Надеть» броню " + armorId, ra, pa ? "DEF героя: " + PF.HeroStats(Pr, null, false).Def : "кнопки нет");
      var rh = Clone(Pr); PF.Wear(rh, hm.Uid);
      bool ph = Press("gear:gi_" + hm.Uid + ":eq");
      Same("снаряжение: «Надеть» шлем " + helmId, rh, ph ? "шлем: " + Pr.Equip.Helmet : "кнопки нет");
      Ok("снаряжение: мир пересчитал героя (DEF)", game.World.Player.DefV == PF.HeroStats(Pr, null, false).Def, "DEF " + game.World.Player.DefV);
      string cur = PF.RunningSkill(Pr, 1);
      string sk = PF.SkillChoices(Pr, 1).FirstOrDefault((s) => s != cur && PF.SkillIssue(Pr, s, 1) == null);
      if (sk != null) {
        var rs = Clone(Pr); PF.SetSkill(rs, 1, sk);
        bool ps = Press("gear:sk1_" + sk);
        Same("снаряжение: навык комплекта 2 → " + sk, rs, ps ? null : "кнопки нет");
      } else Ok("снаряжение: навык комплекта — нет второго подходящего навыка", true);
    }
    // ---------- 7. гардероб: купить и надеть скин ----------
    {
      string skin = D.Sys.Skins.Keys.First((k) => string.IsNullOrEmpty(D.Sys.Skins[k].Season) && D.Sys.Skins[k].Currency != "fest" && !Pr.Skins.Owned.Contains(k));
      OpenWin("wardrobe");
      var rb = Clone(Pr); PF.BuySkin(rb, skin);
      toasts.Clear();
      bool pb = Press("wardrobe:sbuy_" + skin);
      Same("гардероб: купить скин " + skin, rb, pb ? "сообщение: " + string.Join(" | ", toasts) : "кнопки нет");
      var rw = Clone(Pr); rw.Skins.Hero[rw.ActiveHero] = skin;
      bool pw = Press("wardrobe:wear_" + skin);
      Same("гардероб: «Надеть» " + skin, rw, pw ? "фильтр героя в мире: " + game.World.Player.Skin : "кнопки нет");
      Ok("гардероб: герой в мире перекрашен", game.World.Player.Skin == D.Sys.Skins[skin].Filter);
      var rd = Clone(Pr); rd.Skins.Hero[rd.ActiveHero] = "";
      bool pd = Press("wardrobe:wear_");
      Same("гардероб: «Надеть» обычный вид", rd, pd ? null : "кнопки нет");
    }
    // ---------- 8. наставник: купить и выбрать героя ----------
    {
      string hid = D.HeroOrder.FirstOrDefault((id) => D.Heroes[id].Art && !Pr.OwnedHeroes.Contains(id));
      if (hid != null) {
        OpenWin("mentor");
        Press("mentor:~ht_heroes");
        var refp = Clone(Pr); int n0 = Pr.Items.Count; PF.BuyHero(refp, hid);
        bool pb = Press("mentor:buyh_" + hid);
        AlignUids(Pr, refp, n0);
        Same("наставник: купить героя " + hid, refp, pb ? null : "кнопки нет");
        bool ps = Press("mentor:sel_" + hid);
        Ok("наставник: «Играть» — герой выбран, лобби пересобрано, окно закрыто", ps && Pr.ActiveHero == hid && game.World.Player.Id == hid && hub.Open == null);
      }
    }
    Console.WriteLine((fails == 0 ? "Все проверки группы 2 пройдены" : "Проверок с ошибками: " + fails) + " — пройдено " + passes);
    return fails == 0 ? 0 : 1;
  }
}

}
