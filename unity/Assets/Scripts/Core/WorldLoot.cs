// Добыча, предметы забега, сундуки и взаимодействие (часть World, порт разделов «лут» и «взаимодействие» из src/core/world.js).
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class World {
  // ---------------- лут ----------------
  // Добыча всегда падает на достижимую героем клетку внутри текущей комнаты (не в стену, воду или за барьер).
  // Оружие-находка: свойства определяются при выпадении и видны в карточке предмета.
  public void DropWeapon(double x, double y, string id) { DropLoot(x, y, "item", id, 1, ProfileService.RollWeapon(id, () => Rng.Next())); }
  // Бросить своё оружие на пол (экземпляр остаётся за игроком, пока лежит в данже).
  public void DropInstance(ItemInst inst, double x, double y) {
    DropLoot(x, y, "item", inst.Id, 1, null);
    var l = LootList[LootList.Count - 1];
    l.Uid = inst.Uid;
  }
  public void DropLoot(double x, double y, string kind, string id, double n, WeaponRoll roll = null) {
    double a = Rng.Next() * U.TAU, d = 12 + Rng.Next() * 34;
    double tx = x + U.Cos(a) * d, ty = y + U.Sin(a) * d;
    var ok = Nav.SafeDrop(tx, ty, 8) ?? Nav.SafeDrop(x, y, 8) ?? new[] { Player.X, Player.Y };
    bool weapon = kind == "item" && ProfileService.ItemKind(id) == "weapon";
    LootList.Add(new Loot { Kind = kind, Id = id, N = U.Or(n, 1), X0 = x, Y0 = y, X = ok[0], Y = ok[1], Tx = ok[0], Ty = ok[1], T = 0, Pop = 0.35, Age = 0, Magnet = false, Roll = roll, Weapon = weapon });
  }
  public void UpdateLoot(double dt) {
    var p = Player;
    var list = LootList;
    for (int i = 0; i < list.Count; i++) {
      var l = list[i];
      l.Age += dt;
      if (l.T < l.Pop) { l.T += dt; continue; }
      if (l.Weapon) continue;   // оружие лежит, пока его не возьмут кнопкой атаки
      double d = U.Dist(l.X, l.Y, p.X, p.Y);
      if (!l.Magnet && d < U.Or(PetCollectR, 90) && !p.Down) l.Magnet = true;
      if (l.Magnet) {
        double sp = 300 + l.Age * 80;
        double a = U.AngTo(l.X, l.Y, p.X, p.Y);
        l.X += U.Cos(a) * Math.Min(sp * dt, d); l.Y += U.Sin(a) * Math.Min(sp * dt, d);
        if (d < 14) Pickup(l);
      }
    }
    LootList = LootList.FindAll((l) => !l.Taken);
  }
  public void Pickup(Loot l) {
    var pr = Profile;
    if (l.Kind == "orb_e" || l.Kind == "orb_h") {   // сферы: энергия (синяя) и здоровье (красное)
      var h = Player;
      if (l.Kind == "orb_e") { h.Stamina = Math.Min(STAMINA_MAX, h.Stamina + 20); Emit("fx", new GameEvent { Kind = "sparkle", X = h.X, Y = h.Y - 22, Color = "#5ac8ff" }); Emit("sfx", new GameEvent { Name = "orb" }); }
      else { double v = Math.Max(6, U.Round(h.MaxHp * 0.05)); h.Hp = Math.Min(h.MaxHp, h.Hp + v); Emit("dmg", new GameEvent { X = h.X, Y = h.Y - h.H, VText = "+" + U.Str(v), Color = "#6dff8b", Small = true }); Emit("fx", new GameEvent { Kind = "heal", X = h.X, Y = h.Y - 22 }); Emit("sfx", new GameEvent { Name = "orbh" }); }
      l.Taken = true;
      return;
    }
    if (l.Kind == "fest") {   // жетон праздника
      ProfileService.FestAdd(pr, l.N); RunStats.Fest = U.Or(RunStats.Fest, 0) + l.N;
      Emit("sfx", new GameEvent { Name = "coin" }); Emit("fx", new GameEvent { Kind = "sparkle", X = Player.X, Y = Player.Y - 26, Color = Season != null ? Season.Def.Color : "#ffb13b" });
      l.Taken = true;
      return;
    }
    if (l.Kind == "coin") {
      pr.Coins += l.N; RunStats.Coins += l.N;
      Emit("sfx", new GameEvent { Name = "coin" });
    } else if (ProfileService.ItemKind(l.Id) == "pickup") {
      ApplyPickup(l.Id);
    } else {
      // броня и шлемы из забега — находка до успешного выхода; надеваются сразу, если крепче надетых
      if (ProfileService.ItemKind(l.Id) == "armor") {
        bool tempA = Kind == "dungeon" && pr.RunBackup != null;
        var inst = ProfileService.AddInstance(pr, l.Id); if (tempA) inst.Temp = true;
        var adef = D.Armor[l.Id]; var cur = ProfileService.IsHelmet(l.Id) ? ProfileService.HelmetDefOf(pr) : ProfileService.ArmorDefOf(pr);
        if (cur == null || adef.Def > cur.Def) { ProfileService.Wear(pr, inst.Uid); RefreshPlayerStats(); Emit("msg", new GameEvent { Text = T("Надето: ") + adef.Name }); }
        Emit("pickup", new GameEvent { Id = l.Id, N = 1, Name = adef.Name, Temp = tempA });
        Emit("sfx", new GameEvent { Name = "equip" });
        l.Taken = true;
        return;
      }
      // оружие из забега — временная добыча до успешного выхода
      bool isW = ProfileService.ItemKind(l.Id) == "weapon";
      bool temp = isW && Kind == "dungeon" && Profile.RunBackup != null;
      bool got = isW ? ProfileService.AddWeaponDrop(pr, l.Id, l.Roll, temp) != null : ProfileService.AddItem(pr, l.Id, l.N);
      if (!got) { Emit("msg", new GameEvent { Text = T("Склад полон — продайте лишнее у торговца") }); l.Magnet = false; l.T = 0; l.Pop = 1; return; }
      RunStats.Items[l.Id] = U.Or(RunStats.Items[l.Id], 0) + l.N;
      var def = ProfileService.ItemDefOf(l.Id);
      Emit("pickup", new GameEvent { Id = l.Id, N = l.N, Name = def != null ? def.Name : l.Id, Temp = temp });
      Emit("sfx", new GameEvent { Name = ProfileService.ItemKind(l.Id) == "weapon" ? "rare" : "pick" });
    }
    l.Taken = true;
  }

  // Предмет забега: действует сразу.
  public void ApplyPickup(string id) {
    var def = D.Pickups[id]; var h = Player;
    switch (def.Fx) {
      case "ult": h.Ult = Math.Min(ULT_MAX, h.Ult + def.V); break;
      case "armor": h.Armor = h.MaxArmor; Emit("fx", new GameEvent { Kind = "sparkle", X = h.X, Y = h.Y - 24, Color = "#9fd4ff" }); break;
      case "haste": h.HasteT = def.Dur; h.HasteK = 1 + def.V; Emit("fx", new GameEvent { Kind = "dust", X = h.X, Y = h.Y }); break;
      case "bomb": {
        Enemy best = null; double bd = 300 * 300;
        for (int i = 0; i < Enemies.Count; i++) { var e = Enemies[i]; if (!e.Dead && e.SpawnT == 0) { double d = U.Dist2(h.X, h.Y, e.X, e.Y); if (d < bd) { bd = d; best = e; } } }
        double x = best != null ? best.X : h.X + U.Cos(h.Face) * 60, y = best != null ? best.Y : h.Y + U.Sin(h.Face) * 60;
        Emit("fx", new GameEvent { Kind = "lob", X1 = h.X, Y1 = h.Y - 20, X2 = x, Y2 = y, T = 0.45, Color = "#333" });
        After(0.45, () => {
          Emit("fx", new GameEvent { Kind = "quake", X = x, Y = y, R = 74, Color = "#ffb13b" }); Emit("shake", new GameEvent { Power = 5 }); Emit("sfx", new GameEvent { Name = "heavy" });
          foreach (var e in EnemiesIn(x, y, 74)) HitEnemy(e, def.V, new HitOpts { IgnoreFront = true, NoUlt = true }, h);
          BreakIn(x, y, 74);
        });
        break;
      }
    }
    Emit("pickup", new GameEvent { Id = id, N = 1, Name = def.Name });
    Emit("sfx", new GameEvent { Name = "rare" });
  }

  // Взять оружие с пола: в свободную руку, иначе вместо оружия в руках (оно падает на пол).
  public void TakeWeapon(Loot l) {
    var pr = Profile; var h = Player; int A = pr.ActiveSet, other = 1 - A;
    bool temp = Kind == "dungeon" && pr.RunBackup != null;
    var inst = (!string.IsNullOrEmpty(l.Uid) ? ProfileService.ItemByUid(pr, l.Uid) : null) ?? ProfileService.AddWeaponDrop(pr, l.Id, l.Roll, temp, true);
    if (inst == null) return;
    l.Taken = true;
    ItemInst dropped = null;
    if (string.IsNullOrEmpty(pr.Sets[other].Weapon)) { pr.Sets[other].Weapon = inst.Uid; ProfileService.SetActiveSet(pr, other); }
    else {
      dropped = ProfileService.ItemByUid(pr, pr.Sets[A].Weapon);
      ProfileService.SetWeapon(pr, A, inst.Uid);
      if (dropped != null) DropInstance(dropped, h.X, h.Y);
    }
    h.Weapon = ProfileService.WeaponStatsOf(pr); h.SkillId = ProfileService.ActiveSkillId(pr);
    h.SwapT = 0; h.ChargeT = 0; h.Atk = null;
    var def = D.Weapons[inst.Id];
    Emit("pickup", new GameEvent { Id = inst.Id, N = 1, Name = def.Name, Temp = inst.Temp });
    Emit("sfx", new GameEvent { Name = "equip" });
    Emit("fx", new GameEvent { Kind = "sparkle", X = h.X, Y = h.Y - 20, Color = D.Rarity[def.Rarity].Color });
    if (dropped != null) Emit("msg", new GameEvent { Text = T("Брошено: ") + D.Weapons[dropped.Id].Name });
  }

  // Кнопка атаки служит и кнопкой действия: рядом с NPC, станцией, порталом, оружием на полу или сундуком
  // (и когда в досягаемости нет врага) нажатие — это действие, удержание — удержание действия.
  public GameInput RouteUse(GameInput inp) {
    var p = Player; var t = InteractTarget;
    if (inp == null || p.Down) return inp;
    if (inp.AttackPress) UseLatch = t != null && !EnemyInReach(p);
    if (!UseLatch) return inp;
    // короткое касание (нажали и отпустили между кадрами) — тоже действие
    var o = inp.Clone();
    o.Attack = false; o.Interact = inp.Interact || inp.AttackPress; o.InteractHeld = inp.Attack;
    if (!inp.Attack) UseLatch = false;
    return o;
  }
  public bool EnemyInReach(Hero h) {
    double R = AttackReach(h) + 24;
    return Enemies.Exists((e) => !e.Dead && e.SpawnT == 0 && e.DecoyOf == null && !e.Hidden && U.Dist(h.X, h.Y, e.X, e.Y) < R + e.R);
  }

  // ---------------- взаимодействие ----------------
  public void UpdateInteract(GameInput inp, double dt) {
    var p = Player;
    Body best = null; double bd = 1e9;
    void Consider(Body obj, double r) { double d = U.Dist(p.X, p.Y, obj.X, obj.Y); if (d < r && d < bd) { bd = d; best = obj; } }
    for (int i = 0; i < Npcs.Count; i++) { var n = Npcs[i]; Consider(n, U.Truthy(n.Reach) ? n.Reach : (n.Crystal || n.Altar ? 70 : 54)); }
    for (int i = 0; i < Chests.Count; i++) { var c = Chests[i]; if (!c.Opened) Consider(c, 40); }
    for (int i = 0; i < Portals.Count; i++) Consider(Portals[i], 46);
    for (int i = 0; i < LootList.Count; i++) { var l = LootList[i]; if (l.Weapon && !l.Taken && l.T >= l.Pop) Consider(l, 40); }
    if (p.Mount == null) for (int i = 0; i < Mounts.Count; i++) { var m = Mounts[i]; if (m.Rider == null) Consider(m, 46); }
    var props = Props;
    for (int i = 0; i < props.Count; i++) {
      var o = props[i];
      if (U.Truthy(o.Auto) && U.Dist(p.X, p.Y, o.X, o.Y) < o.Auto) { Emit("propDone", new GameEvent { Obj = o }); o.Auto = 0; continue; }
      if (!o.Wander.HasValue) Consider(o, 50);
    }
    InteractTarget = best;
    if (p.Down) return;
    if (best != null && best.Kind == "prop") {
      var bp = (Prop)best;
      // объект с удержанием: индикатор заполняется, пока кнопка нажата
      if (U.Truthy(bp.Hold)) {
        bp.HoldT = inp.InteractHeld ? bp.HoldT + dt : Math.Max(0, bp.HoldT - dt * 2);
        if (bp.HoldT >= bp.Hold) { bp.HoldT = 0; Emit("propDone", new GameEvent { Obj = bp }); }
      } else if (inp.Interact) Emit("propDone", new GameEvent { Obj = bp });
      return;
    }
    if (best != null && best.Kind == "chest" && bd < 26) OpenChest((Chest)best);
    // гости открывают сундуки подходом
    for (int i = 0; i < Heroes.Count; i++) { var h = Heroes[i]; if (h.Remote && !h.Down) for (int j = 0; j < Chests.Count; j++) { var c = Chests[j]; if (!c.Opened && U.Dist(h.X, h.Y, c.X, c.Y) < 26) OpenChest(c); } }
    if (best != null && inp.Interact) {
      var bl = best as Loot;
      if (best.Kind == "chest") OpenChest((Chest)best);
      else if (bl != null && bl.Weapon) TakeWeapon(bl);
      else if (best.Kind == "mount") MountUp(p, (Mount)best);
      else Emit("interact", new GameEvent { Obj = best });
    }
  }
  public void OpenChest(Chest c) {
    if (c.Opened) return;
    c.Opened = true; c.OpenT = 0;
    Emit("sfx", new GameEvent { Name = "chest" });
    Emit("fx", new GameEvent { Kind = "sparkle", X = c.X, Y = c.Y - 12, Color = "#ffd76a" });
    foreach (var it in c.Contents) {
      if (it.Kind == "coin") { int parts = (int)Math.Min(6, Math.Ceiling(it.N / 8)); for (int i = 0; i < parts; i++) DropLoot(c.X, c.Y, "coin", null, Math.Ceiling(it.N / parts)); }
      else if (it.Kind == "weapon") DropWeapon(c.X, c.Y, it.Id);
      else if (it.Kind == "fest") DropLoot(c.X, c.Y, "fest", null, it.N);
      else DropLoot(c.X, c.Y, "item", it.Id, it.N);
    }
  }
}

}
