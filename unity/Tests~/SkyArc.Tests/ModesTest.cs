// Порт tools/modes_test.js. Проверка режимов из единого документа: генератор разлома (1000 номеров), боты в разломе и Бездне,
// правила: временное оружие, ульта со шкалой и КД, комплекты, питомцы, задания.
using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using P = SkyArc.Core.ProfileService;

namespace SkyArc.Tests {

public static class ModesTest {
  static GameData D;
  static Game game;
  static MemoryStorage storage;
  static Checker c;

  static ProfileData FreshAll() {
    var p = P.Fresh();
    foreach (var l in D.LevelOrder) p.Cleared[l] = new ClearedData { Count = 1, Best = 1 };
    p.HeroProg["hunter"] = new HeroProgress { Level = 35, Xp = 0 };
    // сильное оружие последнего этажа, чтобы бой не упирался в урон
    string best = U.StableSort(D.Weapons.Keys.FindAll((id) => D.Weapons[id].Cls == "sword"), (a, b) => U.Cmp(D.Weapons[b].Atk, D.Weapons[a].Atk))[0];
    var wi = P.AddInstance(p, best); wi.Plus = 5; p.Equip.Weapon = wi.Uid; p.Sets[0].Weapon = wi.Uid;
    p.Coins = 99999;
    return p;
  }

  // Бот: идёт к цели, бьёт; бессмертен, чтобы проверить длинные бои.
  static double RunBot(World w, Func<bool> until, double limit) {
    var nav = w.Nav; var flow = new FlowField(nav, World.PLAYER_R);
    const double dt = 1.0 / 30;
    double t = 0, botT = 0;
    while (t < limit && !until()) {
      if (game.World != w) return t;
      var p = w.Player; var dg = w.Dungeon;
      p.Hp = p.MaxHp;
      double mx = 0, my = 0;
      Body tgt = dg.Active != null ? (Body)w.Enemies.Find((e) => !e.Dead && e.SpawnT == 0) : dg.Objective;
      if (tgt != null) {
        bool has; double dx = 0, dy = 0;
        if (dg.Active != null) {
          if ((botT -= dt) <= 0) { botT = 0.4; flow.Build(tgt.X, tgt.Y); }
          has = flow.Dir(p.X, p.Y, out dx, out dy);
          if (U.Dist(p.X, p.Y, tgt.X, tgt.Y) < 30 || !has) { double a = U.AngTo(p.X, p.Y, tgt.X, tgt.Y); dx = -Math.Sin(a); dy = Math.Cos(a); has = true; }
        }
        else has = dg.ObjectiveDir(out dx, out dy);
        if (has) { mx = dx; my = dy; }
      }
      bool near = w.Enemies.Exists((e) => !e.Dead && e.SpawnT == 0 && U.Dist(p.X, p.Y, e.X, e.Y) < 200);
      game.Update(dt, new GameInput { MoveX = mx, MoveY = my, Attack = near, Skill = near, Ult = near });
      t += dt;
    }
    return t;
  }

  static GameInput Blank() { return new GameInput(); }

  public static int Run() {
    D = TestUtil.LoadData();
    storage = new MemoryStorage();
    var ui = new StubUi();
    game = new Game(D, storage, ui);
    c = new Checker();

    // 1. Генератор разлома: 1000 номеров
    {
      game.Profile = FreshAll();
      int bad = 0, same = 0;
      var seen = new HashSet<string>();
      for (int s = 1; s <= 1000; s++) {
        var R = Modes.MakeRift(D, game.Profile, s); var R2 = Modes.MakeRift(D, game.Profile, s);
        if (string.Join(",", R.Level.Rooms) != string.Join(",", R2.Level.Rooms)) same++;
        var nav = D.Nav[R.Level.Map]; var ids = nav.Rooms.ConvertAll((r) => r.Id);
        if (R.Level.Rooms.Count == 0 || R.Level.Rooms.Exists((r) => !ids.Contains(r)) || R.Level.Rooms.Contains(R.Level.Boss.Room)) bad++;
        seen.Add(R.BaseId);
      }
      c.Check("разлом: 1000 генераций корректны", bad == 0, "ошибок " + bad);
      c.Check("разлом: номер воспроизводит заход", same == 0);
      c.Check("разлом: разнообразие уровней", seen.Count >= 15, seen.Count + " уровней");
      game.Profile = P.Fresh();
      int closed = 0;
      for (int s = 1; s <= 200; s++) if (!P.IsUnlocked(game.Profile, Modes.MakeRift(D, game.Profile, s).BaseId)) closed++;
      c.Check("разлом: только открытые уровни", closed == 0);
    }

    // 2. Бот проходит разлом целиком
    foreach (var seed in new long[] { 11, 222, 3333, 44444, 555555 }) {
      game.Profile = FreshAll();
      try {
        game.StartRift(seed);
        var w = game.World; double t = RunBot(w, () => w.Dungeon.Finished, 600);
        bool elsChanged = w.RandomEl;
        c.Check("разлом " + seed + ": " + w.Level.Name, w.Dungeon.Finished && elsChanged, TestUtil.Fmt(t) + " с, погода " + w.Weather + ", комнат " + w.Dungeon.Progress().Cleared + "/" + w.Dungeon.Rooms.Count);
      } catch (Exception e) { c.Check("разлом " + seed, false, e.ToString()); }
    }

    // 3. Бездна до 12-й глубины с переходом через портал
    try {
      game.Profile = FreshAll();
      game.StartAbyss(new AbyssState { Depth = 1, Block = 0, Seed = 777, Bless = new OMap<double>(), BlessCount = new OMap<double>(), HpFrac = 1 });
      var w = game.World;
      w.AutoChoice = true;
      RunBot(w, () => w.Dungeon.Finished, 900);
      c.Check("Бездна: блок из 10 глубин с боссом", w.Dungeon.Finished && w.Dungeon.Depth == 11, "глубина " + w.Dungeon.Depth + ", осколков " + game.Profile.Shards);
      c.Check("Бездна: благословения применяются", w.BlessCount.Count > 0, string.Join(",", w.Bless.Select((kv) => kv.Key + "=" + kv.Value)));
      c.Check("Бездна: пределы благословений", D.Sys.Blessings.TrueForAll((b) => w.Bless[b.K] <= b.Cap));
      game.Handle(new GameEvent { Type = "interact", Obj = w.Portals.Find((p) => p.Deeper) });
      var w2 = game.World;
      c.Check("Бездна: портал ведёт глубже", w2 != w && w2.Dungeon.Depth == 11);
      w2.AutoChoice = true;
      RunBot(w2, () => w2.Dungeon.Depth >= 12, 200);
      c.Check("Бездна: следующий блок играется", w2.Dungeon.Depth >= 12, "глубина " + w2.Dungeon.Depth);
      game.LeaveDungeon("dead");
      c.Check("Бездна: рекорд записан", game.Profile.Abyss.BestDepth >= 11, "рекорд " + game.Profile.Abyss.BestDepth);
    } catch (Exception e) { c.Check("Бездна", false, e.ToString()); }

    // 4. Забег как в Soul Knight: смерть теряет всё найденное, победа закрепляет оружие в руках
    {
      var p = FreshAll(); game.Profile = p;
      int before = p.Items.Count; string set0 = p.Sets[0].Weapon; double potBefore = P.Count(p, "potion_s"), coinsBefore = p.Coins;
      P.StartRun(p);
      var t = P.AddWeaponDrop(p, "w_novice_sword", new WeaponRoll { Arch = "b" }, true);
      P.SetWeapon(p, 0, t.Uid);
      P.AddItem(p, "potion_s", 5);
      c.Check("находка видна в забеге", p.Equip.Weapon == t.Uid);
      c.Check("находку нельзя продать в забеге", P.SellInstance(p, t.Uid) != null);
      P.EndRun(p, false);
      c.Check("смерть: оружие забега исчезло", p.Items.Count == before && P.ItemByUid(p, t.Uid) == null);
      c.Check("смерть: комплект как в хабе", p.Sets[0].Weapon == set0 && p.Equip.Weapon == set0);
      c.Check("смерть: найденные зелья и монеты пропали", P.Count(p, "potion_s") == potBefore && p.Coins == coinsBefore);
      P.StartRun(p);
      var t2 = P.AddWeaponDrop(p, "w_novice_sword", new WeaponRoll { Arch = "c", Extras = new List<ExtraRoll> { new ExtraRoll { K = "crit", V = 5 } } }, true);
      var t4 = P.AddWeaponDrop(p, "w_wood_axe", null, true);
      P.SetWeapon(p, 1, t2.Uid);
      P.AddItem(p, "potion_s", 2);
      P.EndRun(p, true);
      c.Check("победа: оружие в руках постоянное", P.ItemByUid(p, t2.Uid) != null && !P.ItemByUid(p, t2.Uid).Temp);
      c.Check("победа: брошенная находка пропала", P.ItemByUid(p, t4.Uid) == null);
      c.Check("победа: найденное сохранено", P.Count(p, "potion_s") == potBefore + 2);
      c.Check("свойства сохранены за экземпляром", P.WeaponStatsOf(p, t2).CritBonus == 0.05 && P.WeaponStatsOf(p, t2).Arch == D.Sys.Archetypes["sword"]["c"].Name);
      // закрытие игры в забеге = правила поражения
      P.StartRun(p);
      var t3 = P.AddWeaponDrop(p, "w_novice_sword", null, true);
      P.Save(p, storage);
      var p2 = P.Load(storage);
      c.Check("закрытие игры: находка исчезла", P.ItemByUid(p2, t3.Uid) == null && p2.RunBackup == null);
    }

    // 5. Миграция сохранения v1
    {
      var j = P.Fresh().ToJObject();
      j["saveVersion"] = 1; j["level"] = 17; j["xp"] = 42; j["activeSkill"] = "hunter_mark"; j.Remove("heroProg"); j.Remove("sets"); j.Remove("activeSet"); j.Remove("pets");
      j["ownedHeroes"] = new JArray("hunter", "fox");
      var m = P.Migrate(JObject.Parse(j.ToString()));
      c.Check("миграция: уровень у каждого героя", m.HeroProg["hunter"].Level == 17 && m.HeroProg["fox"].Level == 17 && m.HeroProg["hunter"].Xp == 42);
      c.Check("миграция: комплект 1 заполнен", m.Sets[0].Weapon == m.Equip.Weapon && m.Sets[0].Skill == "hunter_mark");
    }

    // 6. Магазин, сундук, дальности
    {
      var p = FreshAll();
      var list = P.ShopList(p).FindAll((s) => D.Weapons[s.Id] != null);
      c.Check("магазин: только базовая линейка", list.TrueForAll((s) => !D.Weapons[s.Id].Relic && (D.Weapons[s.Id].Rarity == "common" || D.Weapons[s.Id].Rarity == "uncommon")) && list.TrueForAll((s) => !D.Recipes.Exists((r) => r.Out == s.Id)), list.Count + " моделей");
      for (int f = 1; f <= 5; f++) { int ff = f; c.Check("магазин: этаж " + f + " не пуст", list.Exists((s) => D.Weapons[s.Id].Floor == ff)); }
      c.Check("случайные сундуки — только за монеты", D.Sys.Chests.Count == 6 && D.Sys.Chests.All((kv) => kv.Value.Currency == "coins"));
      var want = new Dictionary<string, double> { { "dagger", 42 }, { "mace", 50 }, { "sword", 52 }, { "hammer", 55 }, { "spear", 76 }, { "wand", 195 }, { "staff", 220 }, { "bow", 230 } };
      c.Check("дальности по документу", want.All((kv) => D.Classes[kv.Key].Range == kv.Value));
    }

    // 7. Ульта: шкала + КД; подъёмы без ограничения; смена комплекта; режимы оружия; питомцы
    {
      var p = FreshAll(); game.Profile = p;
      p.OwnedHeroes.Add("fox"); p.HeroProg["fox"] = new HeroProgress { Level = 10, Xp = 0 }; p.Party = new List<string> { "fox" };
      var w2i = P.AddInstance(p, "w_water_wand"); P.SetWeapon(p, 1, w2i.Uid);
      game.StartLevel("1.1");
      var w = game.World; var h = w.Player; var inp = Blank();
      h.Ult = 100; h.UltCd = 5;
      w.UseUlt(h); c.Check("ульта ждёт КД при полной шкале", h.Ult == 100);
      h.UltCd = 0; w.UseUlt(h); c.Check("ульта сбрасывает шкалу и запускает КД", h.Ult == 0 && h.UltCd == D.Sys.Ult.Cd);
      var ally = w.Heroes[1];
      for (int i = 0; i < 5; i++) { w.HeroDown(ally); ally.Down = false; ally.Hp = ally.MaxHp; }
      w.HeroDown(ally);
      c.Check("подъём без ограничения", ally.Down && ally.ReviveT == 0);
      ally.Down = false; ally.Hp = ally.MaxHp;
      string cls1 = h.Weapon.ClsId; h.SkillCd = 7;
      w.Update(0.016, new GameInput { Swap = true });
      c.Check("смена началась", h.SwapT > 0);
      double hpB = h.Hp; w.DamageHero(h, 5);
      for (int i = 0; i < 70; i++) w.Update(1.0 / 60, inp);
      c.Check("смена за 1 с, удар не прервал", h.SwapT <= 0 && h.Weapon.ClsId != cls1 && p.ActiveSet == 1, cls1 + " → " + h.Weapon.ClsId + " hp " + hpB + "→" + TestUtil.Fmt(h.Hp));
      c.Check("КД навыка своего комплекта", h.SkillCd < 0.01 && h.SetCd[0] > 5, "другой: " + h.SetCd[0].ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
      // все архетипы всех классов стреляют без ошибок
      string archErr = "";
      w.Enemies.Clear();
      var e = AI.MakeEnemy(w, "petal_spirit", h.X + 40, h.Y, new EnemyOpts { NoSpawnAnim = true }); e.Hp = e.MaxHp = 1e6; w.Enemies.Add(e);
      foreach (var cls in D.Sys.Archetypes.Keys) foreach (var a in D.Sys.Archetypes[cls].Keys) {
        string id = D.Weapons.Keys.Find((k) => D.Weapons[k].Cls == cls);
        var inst = P.AddInstance(p, id); inst.Arch = a; inst.Extras = new List<ExtraRoll> { new ExtraRoll { K = "leech", V = 2 } };
        h.Weapon = P.WeaponStatsOf(p, inst); h.Target = e; h.AtkTimer = 0; h.Down = false;
        try { if (h.Weapon.Mode == "charge") w.DoAttack(h, 1); else w.DoAttack(h); for (int i = 0; i < 10; i++) w.Update(1.0 / 60, inp); } catch (Exception x) { archErr += cls + "/" + a + ": " + x.Message + "; "; }
        p.Items.RemoveAt(p.Items.Count - 1);
      }
      c.Check("все 24 архетипа работают", archErr == "", archErr);
      // навыки оружия
      string skErr = "";
      foreach (var s in new[] { "w_beam", "w_turret", "w_whirl" }) { try { h.Target = e; w.CastSkill(h, D.Skills[s], 0, new SkillPowerData()); for (int i = 0; i < 30; i++) w.Update(1.0 / 60, inp); } catch (Exception x) { skErr += s + ": " + x.Message; } }
      c.Check("луч, турель, вихрь", skErr == "" && e.Hp < e.MaxHp, skErr);
      // питомцы
      string petErr = "";
      foreach (var id in D.Sys.Pets.Keys) {
        try {
          P.GrantPet(p, id); p.ActivePet = id; w.Pet = Pets.Make(w, id);
          h.Hp = h.MaxHp * 0.5; h.Status = new StatusBag { Slow = 2 };
          double ult0 = h.Ult;
          for (int i = 0; i < 400; i++) { h.Iframe = 1; w.Update(1.0 / 60, inp); h.Ult = ult0; }
          w.Pet.X = h.X + 2000; w.Update(1.0 / 60, inp);
          if (U.Dist(w.Pet.X, w.Pet.Y, h.X, h.Y) > 300) petErr += id + ": не вернулся; ";
        } catch (Exception x) { petErr += id + ": " + x + "; "; }
      }
      c.Check("все 8 питомцев действуют и возвращаются", petErr == "", petErr);
      h.Ult = 0; h.UltGate = -9;
      w.HitEnemy(e, 0.3, new HitOpts { NoUlt = true }, h);
      c.Check("питомец не заряжает ульту", h.Ult == 0);
      P.GrantPet(p, "spark");
      p.Pets["spark"].Lvl = 1; p.Stacks["pet_food"] = 99;
      c.Check("прокачка питомца", P.UpgradePet(p, "spark") == null && p.Pets["spark"].Lvl == 2 && P.PetPowerOf(p, "spark").Mul > 1);
    }

    // 8. Ступени сложности
    {
      var p = FreshAll(); game.Profile = p;
      c.Check("закрытая ступень не запускается", game.StartLevel("1.1", new LevelStartOpts { Tier = 3 }) != null);
      c.Check("ступень 2 открывается победой", P.RaiseTier(p, "1.1", 1) && P.TierOpen(p, "1.1") == 2);
      c.Check("ступень не растёт от игры ниже текущей", !P.RaiseTier(p, "1.1", 1) && P.TierOpen(p, "1.1") == 2);
      for (int i = 0; i < 10; i++) P.RaiseTier(p, "1.1", P.TierOpen(p, "1.1"));
      c.Check("предел 5 ступеней", P.TierOpen(p, "1.1") == 5);
      game.StartLevel("1.1", new LevelStartOpts { Tier = 5 });
      double hp5 = game.World.Mod.Hp;
      game.StartLevel("1.1", new LevelStartOpts { Hardened = true });
      c.Check("множители ступени и усиленной версии", hp5 > 2 && game.World.Mod.Hp == D.Sys.Hardened.Hp && game.World.AffixRate > 0);
      game.LeaveDungeon("leave");
    }

    // 9. Аффиксы, задания
    {
      var p = FreshAll(); game.Profile = p;
      game.StartRift(5);
      var w = game.World; var h = w.Player;
      string afErr = "";
      foreach (var id in D.Sys.Affixes.Keys) {
        try {
          var e = AI.MakeEnemy(w, w.Level.Enemies[0], h.X + 60, h.Y, new EnemyOpts { NoSpawnAnim = true });
          e.Room = w.Dungeon.Rooms[0]; Modes.ApplyAffix(w, e, id); w.Enemies.Add(e);
          for (int i = 0; i < 40; i++) { h.Iframe = 1; w.Update(1.0 / 30, Blank()); }
          w.HitEnemy(e, 1, null, h); e.Hp = 1; e.ShieldHp = 0; w.HitEnemy(e, 1, null, h);
          for (int i = 0; i < 40; i++) { h.Iframe = 1; w.Update(1.0 / 30, Blank()); }
        } catch (Exception x) { afErr += id + ": " + x + "; "; }
      }
      c.Check("8 аффиксов работают", afErr == "", afErr);
      game.LeaveDungeon("leave");
      game.StartHub();
      var hw = game.World; var nav = hw.Nav;
      c.Check("NPC хаба на достижимых клетках", hw.Npcs.TrueForAll((n) => n.Crystal || nav.NearestFree(n.X, n.Y, 9, 8, (x, y) => nav.IsReach(x, y)) != null), hw.Npcs.Count + " NPC");
      string qErr = "";
      foreach (var id in new[] { "crates", "garden", "letters", "catch", "lamps" }) {
        p.Quests.Done = new OMap<bool>(); p.Quests.Active = null;
        string e = Quests.Start(game, id); if (e != null) { qErr += id + ": " + e + "; "; continue; }
        int guard = 0;
        while (p.Quests.Active != null && guard++ < 60) {
          // задания водят между лобби и городом: нет целей здесь — идём через ворота
          var cw = game.World; var cn = cw.Nav;
          var o = cw.Props.Find((x) => !string.IsNullOrEmpty(x.Quest));
          if (o == null) {
            var tg = Quests.Targets(cw, p);
            if (tg.Other.Count > 0) { game.GoScene(tg.Other[0].Scene); continue; }
            qErr += id + ": нет объектов; "; break;
          }
          if (!cn.IsReach(o.X, o.Y)) qErr += id + ": объект недостижим; ";
          cw.Player.X = o.X; cw.Player.Y = o.Y;
          if (U.Truthy(o.Hold)) { for (int i = 0; i < 200 && cw.Props.Contains(o) && p.Quests.Active != null; i++) game.Update(1.0 / 30, new GameInput { InteractHeld = true }); }
          else game.Update(1.0 / 30, new GameInput { Interact = true, InteractHeld = true });
        }
        if (game.World.HubScene != "lobby") game.StartHub();
        if (p.Quests.Active != null) { qErr += id + ": не завершилось; "; Quests.Abandon(game); }
        else if (!p.Quests.Done[id]) qErr += id + ": не засчитано; ";
      }
      c.Check("задания хаба проходятся", qErr == "", qErr);
      p.Stacks["pet_food"] = 3; p.Quests.Active = null;
      Quests.Start(game, "q_grove");
      c.Check("Маленький спутник даёт Рощика", Quests.TurnIn(game) == null && p.Pets["grove"] != null);
      p.Quests.Active = new QuestActive { Id = "q_moon", Step = 1 };
      c.Check("Лунный спутник даёт лиса", Quests.TurnIn(game) == null && p.Pets["moonfox"] != null);
      c.Check("Урок стихий: вопросы верны", Quests.LessonQuestions(D, 5).TrueForAll((q) => q.Options.Contains(q.Right) && D.ElementWeakTo[q.Target].Contains(q.Right)));
    }

    // 10. Уникальные стражи: у каждого уровня свой, все приёмы работают и дают окно уязвимости
    {
      var p = FreshAll(); game.Profile = p;
      var ids = D.LevelOrder.ConvertAll((l) => D.Levels[l].Elite);
      c.Check("у каждого уровня свой страж", ids.Distinct().Count() == 25 && ids.TrueForAll((g) => D.Enemies[g].Sig != null));
      c.Check("нет перекрашенных врагов", D.Enemies.ValuesList().TrueForAll((e) => string.IsNullOrEmpty(e.Tint)));
      c.Check("у каждого уровня своя карта", D.LevelOrder.Select((l) => D.Levels[l].Map).Distinct().Count() == 25);
      string err = "";
      foreach (var lid in D.LevelOrder) {
        try {
          game.StartLevel(lid);
          var w = game.World; var h = w.Player; var room = w.Dungeon.Rooms[0]; var a = w.Dungeon.RoomAnchor(room);
          h.X = a[0]; h.Y = a[1];
          for (int i = 0; i < 3; i++) w.Update(1.0 / 30, Blank());
          w.Enemies.Clear();
          var e = AI.MakeEnemy(w, D.Levels[lid].Elite, a[0] + 40, a[1], new EnemyOpts { Elite = true, NoSpawnAnim = true });
          e.Room = room; e.SigCd = 0; e.Hp = e.MaxHp = 1e6; w.Enemies.Add(e);
          bool vuln = false;
          for (int i = 0; i < 300; i++) { h.Iframe = 1; h.Hp = h.MaxHp; w.Update(1.0 / 30, Blank()); if (e.VulnTime > 0) vuln = true; }
          if (!vuln) err += lid + ": нет окна; ";
          game.LeaveDungeon("leave");
        } catch (Exception x) { err += lid + ": " + x + "; "; }
      }
      c.Check("приёмы всех 25 стражей", err == "", err.Length > 500 ? err.Substring(0, 500) : err);
    }

    // 11. Покупка zCoin: заказ выдаётся один раз, незавершённый восстанавливается, отмена ничего не даёт
    {
      var stor = new MemoryStorage();
      game.Profile = P.Fresh(); game.Profile.Settings.DevMoney = false; game.Profile.Zcoin = 0;
      bool answer = true;
      Payments.Use(new TestPaymentProvider(stor, (Func<string, bool>)((sku) => answer), D.Sys.ZcoinPacks));
      PurchaseResult r = null, cn = null, paid = null;
      game.BuyPack("zcoin_550", (x) => r = x);
      c.Check("покупка начисляет zCoin с бонусом", r.Status == "ok" && r.Zc == 550 && game.Profile.Zcoin == 550);
      c.Check("повтор заказа не начисляет", P.ApplyPurchase(game.Profile, r) == 0 && game.Profile.Zcoin == 550);
      c.Check("закрытый заказ не висит", Payments.Pending().Count == 0);
      answer = false;
      game.BuyPack("zcoin_100", (x) => cn = x);
      c.Check("отмена ничего не даёт", cn.Status == "cancel" && game.Profile.Zcoin == 550);
      answer = true;
      // оплата прошла, игра закрылась до выдачи
      Payments.Purchase("zcoin_100", (x) => paid = x);
      c.Check("оплаченный заказ ожидает выдачи", paid.Status == "ok" && Payments.Pending().Count == 1 && game.Profile.Zcoin == 550);
      c.Check("восстановление выдаёт его", game.RestorePurchases() == 100 && game.Profile.Zcoin == 650 && Payments.Pending().Count == 0);
      c.Check("повторное восстановление пусто", game.RestorePurchases() == 0 && game.Profile.Zcoin == 650);
      c.Check("неизвестный товар не начисляется", P.ApplyPurchase(game.Profile, new PurchaseResult { OrderId = "x", Sku = "nope" }) == 0);
    }
    Console.WriteLine(c.Fails != 0 ? "Ошибок: " + c.Fails : "Все проверки режимов пройдены");
    return c.Fails != 0 ? 1 : 0;
  }
}

}
