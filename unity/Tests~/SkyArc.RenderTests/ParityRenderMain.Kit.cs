// Набор отрисовок без игры (операция kit генератора parity_render_main_gen.js): списки мира на время подменяются своими
// объектами всех видов (станции, сундуки, порталы, добыча, снаряды, зоны, механизмы арен), вызываются сами функции рендера,
// потом всё возвращается. Строка в строку как kit() в генераторе.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;

namespace SkyArc.RenderTests {

public static partial class ParityRenderMain {
  static string First<T>(OMap<T> o, Func<T, bool> f = null) { foreach (string k in o.Keys) if (f == null || f(o[k])) return k; return null; }

  static void Kit(World w, Renderer r) {
    Hero p = w.Player; double x = p.X, y = p.Y, t = r.Time; Ctx g = r.Screen;
    var sNpcs = w.Npcs; var sChests = w.Chests; var sPortals = w.Portals; var sProps = w.Props; var sLoot = w.LootList; var sProj = w.Projectiles;
    var sHaz = w.Hazards; var sTur = w.Turrets; var sArena = w.Arena; var sSeason = w.Season;
    // 1) станции всех видов, сундуки, порталы, кнопка с удержанием, турель, заряд героя
    var ST = new object[][] {
      new object[] { "vending", null, false, false, 0.5 }, new object[] { "vending", null, false, true, 0.0 }, new object[] { "forge", null, false, null, 0.0 }, new object[] { "godstatue", null, false, null, 0.0 },
      new object[] { "godstatue", null, true, null, 0.0 }, new object[] { "seal", null, false, null, 0.0 }, new object[] { "stall", null, true, null, 0.0 }, new object[] { "stablepost", null, false, null, 0.0 },
      new object[] { "stablepen", null, false, null, 0.0 }, new object[] { "fest_autumn", null, false, null, 0.0 }, new object[] { "ev_fortune", "fortune", true, null, 0.0 }, new object[] { "ev_slots", "slots", true, null, 0.0 },
      new object[] { "ev_alchemist", "alchemist", false, null, 0.0 }, new object[] { "ev_traveler", "traveler", false, null, 0.0 }, new object[] { "ev_camp", "camp", false, null, 0.0 },
    };
    var npcs = new List<Npc>();
    for (int i = 0; i < ST.Length; i++) {
      var q = ST[i];
      var n = new Npc { Id = "kit" + i, Station = (string)q[0], Name = "S" + i, X = x + (i % 5) * 60 - 120, Y = y - 70 + Math.Floor(i / 5.0) * 50 };
      if (q[1] != null) n.Event = (string)q[1];
      if ((bool)q[2]) n.Used = true;
      if (q[3] != null) n.Stock = new List<StockItem> { new StockItem { Sold = (bool)q[3] } };
      if ((double)q[4] != 0) Renderer.SetPop(n, (double)q[4]);
      if ((string)q[0] == "forge") n.Heat = 0.5;
      npcs.Add(n);
    }
    w.Npcs = npcs;
    w.Chests = new List<Chest> { new Chest { X = x, Y = y + 40, Rare = true, Opened = false, OpenT = 0 }, new Chest { X = x + 30, Y = y + 40, Opened = true, OpenT = 0.1 }, new Chest { X = x - 30, Y = y + 40, Stash = true, Opened = false, OpenT = 0 } };
    w.Portals = new List<Portal> { new Portal { X = x + 60, Y = y + 20, Next = "1.2", Label = "L" }, new Portal { X = x - 60, Y = y + 20 } };
    w.Props = new List<Prop> { new Prop { Type = "button", X = x, Y = y + 70, Hold = 2, HoldT = 1, Icon = "🔧" } };
    w.Turrets = new List<Turret> { new Turret { X = x + 80, Y = y - 30, T = 5, El = "fire" } };
    double ct = p.ChargeT; p.ChargeT = 0.5;
    r.DrawEntities(g, w);
    p.ChargeT = ct;
    RenderExtras.DrawHeroMarks(g, new Hero { X = x, Y = y, H = 52, ShieldHp = 5, Carry = true, SwapT = 0.3, Status = new StatusBag { Burn = 1, Poison = 1, Slow = 1, Shock = 1, Curse = 1 } }, t);
    w.Npcs = sNpcs; w.Chests = sChests; w.Portals = sPortals; w.Props = sProps; w.Turrets = sTur;
    // 2) добыча всех видов при разных праздниках
    var ids = new List<string> { First(D.Weapons, (d) => d.Rarity == "common"), First(D.Weapons, (d) => d.Rarity != "common"), First(D.Armor), First(D.Pickups), First(D.Materials), First(D.Seeds), First(D.Consumables), "zzz" };
    var loot = new List<Loot> { new Loot { Kind = "orb_e" }, new Loot { Kind = "orb_h" }, new Loot { Kind = "fest" }, new Loot { Kind = "coin" } };
    foreach (string id in ids) loot.Add(new Loot { Kind = "item", Id = id });
    for (int i = 0; i < loot.Count; i++) { Loot l = loot[i]; l.X = x - 100 + i * 18; l.Y = y + 30; l.X0 = x; l.Y0 = y; l.Tx = l.X; l.Ty = l.Y; l.T = i == 3 ? 0.1 : 1; l.Pop = 0.35; l.Age = i; }
    w.LootList = loot;
    foreach (string sid in new[] { null, "autumn", "winter", "spring", "summer" }) { w.Season = sid != null ? new SeasonInfo { Id = sid, Key = sid + "-k", Def = D.Sys.Seasons[sid] } : null; r.DrawLoot(g, w); }
    w.LootList = sLoot; w.Season = sSeason;
    // 3) снаряды всех видов (и метаемое оружие)
    string[] PK = { "bow", "arrow2", "petal", "crescent", "rock", "wisp", "mbolt", "sorb", "shard", "sword", "dagger", "spear", "mace", "hammer", "orb" };
    string thrownId = First(D.Weapons, (d) => UiIcons.IconFor(d.Id) != null);
    var pr = new List<Projectile>();
    for (int i = 0; i < PK.Length; i++) pr.Add(new Projectile { ProjKind = PK[i], X = x - 140 + i * 20, Y = y - 40, Vx = 100 - i * 13, Vy = 30 + i * 7, R = 4, Color = "#ffd23f", Owner = i % 2 != 0 ? "enemy" : "player", Born = 0.5, El = i % 3 != 0 ? "fire" : null });
    pr.Add(new Projectile { ProjKind = "javelin", X = x, Y = y - 60, Vx = 80, Vy = -20, R = 4, Color = "#fff", Owner = "player", Born = 0.2, El = null, Icon = thrownId });
    pr.Add(new Projectile { ProjKind = "dagger", X = x + 20, Y = y - 60, Vx = -80, Vy = 20, R = 4, Color = "#fff", Owner = "player", Born = 0.2, El = "dark", Icon = thrownId });
    w.Projectiles = pr;
    for (int k = 0; k < 3; k++) { foreach (Projectile q in pr) { q.X += q.Vx / 60; q.Y += q.Vy / 60; } r.DrawProjectiles(g, w); }
    w.Projectiles = sProj;
    // 4) зоны: все фигуры, свои и вражеские, сигнал, след, воронка, луч, волна, все цвета
    string[] COL = { "purple", "pink", "green", "fire", "blue", "red" };
    var shapes = new List<Shape> { Shape.Circle(x, y, 30), Shape.Ring(x, y, 20, 40, 1, 0.8), Shape.Ring(x, y, 20, 40), Shape.Cone(x, y, 50, 0.3, 1.2),
      new Shape { Kind = ShapeKind.Arc, X = x, Y = y, R = 45, A = 2, W = 0.9 }, Shape.Line(x, y, -0.7, 90, 18) };
    var hz = new List<Hazard>();
    for (int i = 0; i < shapes.Count; i++) {
      Shape sh = shapes[i]; string c = COL[i % COL.Length];
      hz.Add(new Hazard { Owner = "player", Color = c, Shape = sh, T = 0.5, T0 = 1 }); hz.Add(new Hazard { Owner = "player", Color = c, Shape = sh, T = 0, Persist = true });
      hz.Add(new Hazard { Owner = "enemy", Color = c, Shape = sh, T = 0, Dmg = 5, Active = 0.1 }); hz.Add(new Hazard { Owner = "enemy", Color = c, Shape = sh, T = 0.4, T0 = 1 });
      hz.Add(new Hazard { Owner = "player", Color = c, Shape = sh, T = 0.3 }); hz.Add(new Hazard { Owner = "enemy", Color = c, Shape = sh, T = 0, Dmg = 0, Active = 0 });
    }
    hz.Add(new Hazard { Owner = "player", Color = "purple", Shape = Shape.Circle(x, y, 50), T = 0, Vortex = true, Persist = true });
    hz.Add(new Hazard { Owner = "enemy", Color = "pink", Shape = Shape.Line(x, y, 0.4, 120, 16), T = 0, Beam = true });
    hz.Add(new Hazard { Owner = "enemy", Color = "blue", Shape = Shape.Ring(x, y, 30, 44), T = 0, Wave = true });
    w.Hazards = hz;
    r.DrawHazards(r.G, w);
    w.Hazards = sHaz;
    // 5) механизмы арены всех видов: выключенные и включённые
    Room room = w.Dungeon != null ? w.Dungeon.BossRoom : null;
    for (int v = 0; v <= 1; v++) {
      var b = new Enemy { X = x + 10, Y = y + 10, R = 20, H = 60, Face = 0.5, Front = v, Phase = v != 0 ? 5 : 1 };
      int vv = v;
      Func<string, int, ArenaObj> mk = (type, i) => new ArenaObj { Type = type, X = x - 150 + (i % 8) * 40, Y = y - 60 + Math.Floor(i / 8.0) * 50, R = 14, H = 30, Flash = vv != 0 ? 0.2 : 0 };
      var objs = new List<ArenaObj>();
      Action<string, Action<ArenaObj>> fl = (type, set) => { var o = mk(type, objs.Count); o.Floor = true; if (set != null) set(o); objs.Add(o); };
      fl("arc", null); fl("wet", (o) => o.Charged = vv); fl("freelane", (o) => { o.Ang = 0.4; o.Len = 120; o.W = 30; }); fl("pollen", (o) => o.R = 26); fl("rootmark", (o) => o.R = 22);
      fl("truetrail", (o) => { o.Ttl = 1; o.Ttl0 = 2; o.Color = "#c9b6ff"; }); fl("lightspot", (o) => o.R = 40); fl("island", (o) => o.R = 36);
      fl("belt", (o) => { o.On = vv != 0; o.Speed = 62; o.Ang = 0.2; o.Len = 160; o.W = 92; }); fl("sector", (o) => { o.Free = vv != 0; o.SectorR = 160; o.Ang = 1; o.W = 1.2; o.Order = vv != 0 ? 0 : 3; });
      fl("judge", (o) => { o.Ttl = 1; o.Ttl0 = 3; o.Order = 2; });
      Action<string, Action<ArenaObj>> st = (type, set) => { var o = mk(type, objs.Count); if (set != null) set(o); objs.Add(o); };
      st("bud", (o) => o.Moving = vv != 0); st("banner", null); st("lantern", (o) => { o.Lit = vv; o.Cd = 1 - vv; }); st("lantern", (o) => { o.Lit = 0; o.Cd = 0; });
      st("mirror", (o) => { o.Lit = vv; o.Cd = 1 - vv; }); st("mirror", (o) => { o.Lit = 0; o.Cd = 0; }); st("obelisk", (o) => { o.Lit = vv; o.Safe = 60; });
      st("valve", (o) => o.Prop = vv != 0 ? new Prop() : null); st("wheel", null); st("engine", (o) => o.Open = vv); st("pylon", (o) => o.On = vv != 0);
      st("cover", (o) => { o.Hp = vv != 0 ? 5 : 0; o.MaxHp = 10; }); st("cover", (o) => { o.Hp = 10; o.MaxHp = 10; }); st("anvil", (o) => o.On = vv != 0);
      st("hammer", (o) => { o.Ttl = 0.5; o.Ttl0 = 1; }); st("rune", (o) => { o.On = vv != 0; o.Active = vv != 0; }); st("vent", (o) => o.Prop = vv != 0 ? new Prop() : null);
      st("column", (o) => { o.Hp = vv != 0 ? 4 : 0; o.MaxHp = 10; }); st("column", (o) => { o.Hp = 10; o.MaxHp = 10; }); st("core", null); st("crown", null);
      st("bud", (o) => { o.Proxy = new Enemy(); o.MaxHits = 3; o.Hits = vv + 1; });
      w.Arena = new ArenaState { World = w, Boss = b, Objects = objs, Water = v != 0 ? new WaterState { Level = 0.5 } : null, Room = room, Lava = v != 0 ? new LavaState() : null };
      RenderExtras.DrawArenaFloor(r.G, w, t, r);
      foreach (ArenaObj o in objs) if (!o.Floor) RenderExtras.DrawArenaObj(g, o, t, w, r);
    }
    w.Arena = sArena;
    // 6) стрелка к цели (в render не вызывается) и иконки маунтов из кэша
    r.DrawGuide(g, w);
    foreach (string id in D.Sys.Mounts.Keys) RenderExtras.MountIconURL(id);
  }
}

}
