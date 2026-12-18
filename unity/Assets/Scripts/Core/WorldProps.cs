// Разрушаемые предметы, бомбы и следы на полу (часть World, порт раздела «разрушаемые предметы и следы на полу» из src/core/world.js).
// Ящики и бочки — 2 удара, горшки и вазы — 1; взрывная бочка от удара загорается и через полсекунды взрывается.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class World {
  // BK[type] = { hp, mat }
  static bool BkDef(string type, out double hp, out string mat) {
    switch (type) {
      case "crate": hp = 2; mat = "wood"; return true;
      case "barrel": hp = 2; mat = "wood"; return true;
      case "pot": hp = 1; mat = "clay"; return true;
      case "vase": hp = 1; mat = "clay"; return true;
      case "xbarrel": hp = 1; mat = "boom"; return true;
      case "crackwall": hp = 3; mat = "stone"; return true;
    }
    hp = 0; mat = null; return false;
  }
  public void InitBreakables() {
    Breakables = new List<Breakable>(); BkGrid = new Dictionary<int, Breakable>();
    var pr = Nav.Proc; if (pr == null || pr.Deco == null) return;
    foreach (var d in pr.Deco) {
      double hp; string mat;
      if (!d.Breakable || !BkDef(d.Type, out hp, out mat)) continue;
      var b = new Breakable { Type = d.Type, X = (d.Tx + 0.5) * pr.T, Y = (d.Ty + 0.5) * pr.T + 4, Tx = d.Tx, Ty = d.Ty, Hp = hp, Mat = mat, HitT = 0, Fuse = 0, Dead = false, Secret = !string.IsNullOrEmpty(d.Secret) ? d.Secret : null };
      d.Bk = b;
      Breakables.Add(b); BkGrid[d.Ty * pr.Tw + d.Tx] = b;
    }
    UpdateDyn();
  }
  // Расстояние от каждой клетки навигации до ближайшего целого предмета (px, до 255): поля путей монстров,
  // союзников и бота обходят ящики и бочки, а не упираются в них.
  public void UpdateDyn() {
    var nav = Nav;
    if (Breakables.Count == 0) { nav.DynD = null; return; }
    if (nav.DynD == null) nav.DynD = new byte[nav.W * nav.H];
    var dyn = nav.DynD;
    for (int i = 0; i < dyn.Length; i++) dyn[i] = 255;
    double TT = nav.Proc.T, hs = TT * 0.36, c = nav.Cell, M = 40;
    for (int bi = 0; bi < Breakables.Count; bi++) {
      var b = Breakables[bi];
      if (b.Dead) continue;
      double bx = (b.Tx + 0.5) * TT, by = (b.Ty + 0.5) * TT;
      int x0 = (int)Math.Max(0, Math.Floor((bx - hs - M) / c)), x1 = (int)Math.Min(nav.W - 1, Math.Floor((bx + hs + M) / c));
      int y0 = (int)Math.Max(0, Math.Floor((by - hs - M) / c)), y1 = (int)Math.Min(nav.H - 1, Math.Floor((by + hs + M) / c));
      for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) {
        double dx = Math.Max(Math.Abs((x + 0.5) * c - bx) - hs, 0), dy = Math.Max(Math.Abs((y + 0.5) * c - by) - hs, 0);
        int k = y * nav.W + x, d = (int)Math.Min(255, U.Round(U.Hypot(dx, dy)));
        if (d < dyn[k]) dyn[k] = (byte)d;
      }
    }
  }
  // Целый предмет, который задевает круг (x, y, r); null — нет.
  public Breakable BkAt(double x, double y, double r = 0) {
    if (BkGrid.Count == 0) return null;
    var pr = Nav.Proc; double TT = pr.T, R = U.Or(r, 0), hs = TT * 0.36;
    for (double ty = Math.Floor((y - R) / TT); ty <= Math.Floor((y + R) / TT); ty++) for (double tx = Math.Floor((x - R) / TT); tx <= Math.Floor((x + R) / TT); tx++) {
      double key = ty * pr.Tw + tx;
      Breakable b;
      if (key < int.MinValue || key > int.MaxValue || !BkGrid.TryGetValue((int)key, out b) || b == null || b.Dead) continue;
      double dx = Math.Max(Math.Abs(x - (tx + 0.5) * TT) - hs, 0), dy = Math.Max(Math.Abs(y - (ty + 0.5) * TT) - hs, 0);
      if (dx * dx + dy * dy <= R * R) return b;
    }
    return null;
  }
  // k — сила удара (0 — как 1); el — стихия удара (null — нет).
  public void HitBreakable(Breakable b, double k = 1, string el = null) {
    if (b.Dead) return;
    if ((el == "fire" || el == "dragon") && b.Mat == "wood" && Surf != null) Env.BurnWood(this, b);   // огненное оружие поджигает дерево
    b.HitT = 0.18;
    if (b.Type == "xbarrel") { if (!(b.Fuse > 0)) { b.Fuse = 0.55; Emit("sfx", new GameEvent { Name = "fuse" }); } return; }
    b.Hp -= U.Or(k, 1);
    Emit("fx", new GameEvent { Kind = "spark", X = b.X, Y = b.Y - 12, Color = b.Mat == "wood" ? "#c8955a" : "#e0c0a0" });
    if (b.Hp <= 0) BreakProp(b);
  }
  public void BreakProp(Breakable b) {
    if (b.Dead) return;
    b.Dead = true; BkGrid.Remove(b.Ty * Nav.Proc.Tw + b.Tx); UpdateDyn();
    if (!string.IsNullOrEmpty(b.Secret)) { RevealSecret(b.Secret, b); return; }
    bool wood = b.Mat == "wood";
    Emit("fx", new GameEvent { Kind = "shards", X = b.X, Y = b.Y - 10, Color = wood ? "#a0703c" : "#c89a70" });
    Emit("fx", new GameEvent { Kind = "dust", X = b.X, Y = b.Y });
    Emit("sfx", new GameEvent { Name = wood ? "crate" : "pot" });
    AddDecal(b.X, b.Y, "debris", wood ? "#7a4a24" : "#a07a5a", 13);
    Profile.Stats["props"] = U.Or(Profile.Stats["props"], 0) + 1;
    RunStats.Props = U.Or(RunStats.Props, 0) + 1;
    if (Kind != "dungeon") return;
    // внутри: монеты (в вазах чаще), сферы энергии и здоровья, изредка предмет забега
    var rng = Rng; double lvl = Level != null ? Level.Lvl : 1;
    if (rng.Chance(wood ? 0.5 : 0.75)) { double n = rng.Int(1, 3) + Math.Floor(lvl / 5); for (int i = 0; i < Math.Min(3, n); i++) DropLoot(b.X, b.Y, "coin", null, Math.Max(1, U.Round(n / Math.Min(3, n)))); }
    if (rng.Chance(0.35)) DropLoot(b.X, b.Y, "orb_e", null, 1);
    if (rng.Chance(wood ? 0.07 : 0.12)) DropLoot(b.X, b.Y, "orb_h", null, 1);
    if (rng.Chance(0.025)) DropLoot(b.X, b.Y, "item", rng.Pick(D.Pickups.Keys), 1);
  }
  // Пролом в стене с трещиной: рушится весь завал, тайная комната видна и на карте.
  public void RevealSecret(string id, Breakable from = null) {
    if (Revealed == null) Revealed = new OMap<bool>();
    if (Revealed[id]) return;
    Revealed[id] = true;
    var bl = Breakables;
    for (int i = 0; i < bl.Count; i++) { var b = bl[i]; if (b.Secret == id && !b.Dead) { b.Dead = true; BkGrid.Remove(b.Ty * Nav.Proc.Tw + b.Tx); } }
    for (int i = 0; i < bl.Count; i++) { var b = bl[i]; if (b.Secret == id) { Emit("fx", new GameEvent { Kind = "shards", X = b.X, Y = b.Y - 14, Color = "#8a8a96" }); Emit("fx", new GameEvent { Kind = "dust", X = b.X, Y = b.Y }); } }
    UpdateDyn();
    Emit("shake", new GameEvent { Power = 5 }); Emit("sfx", new GameEvent { Name = "rumble" });
    Emit("banner", new GameEvent { Text = T("Тайный проход!"), Sub = T("За стеной — тайник") });
    var m = Dungeon != null && Dungeon.Map != null ? Dungeon.Map.Find((r) => r.Id == id) : null; if (m != null) m.Revealed = true;
    Profile.Stats["secrets"] = U.Or(Profile.Stats["secrets"], 0) + 1;
  }
  // Взрыв бочки: огонь по кругу (враги ×2,4 от силы героя, герои — 12% здоровья), цепь соседних бочек, горящая земля.
  public void ExplodeBarrel(Breakable b) {
    b.Dead = true; BkGrid.Remove(b.Ty * Nav.Proc.Tw + b.Tx); UpdateDyn();
    double R = 80, x = b.X, y = b.Y; var h = Player;
    Emit("fx", new GameEvent { Kind = "quake", X = x, Y = y, R = R, Color = "#ff8a2a" });
    Emit("fx", new GameEvent { Kind = "nova", X = x, Y = y - 6, R = R, Color = "#ffb13b" });
    Emit("fx", new GameEvent { Kind = "hit", X = x, Y = y - 12, A = 0, Color = "#ff8a2a", Big = true, El = "fire" });
    Emit("fx", new GameEvent { Kind = "shards", X = x, Y = y - 10, Color = "#8a2a1a" });
    Emit("shake", new GameEvent { Power = 7 }); Emit("sfx", new GameEvent { Name = "boom" });
    HitStop = Math.Max(HitStop, 0.06);
    double kills = 0;
    foreach (var e in EnemiesIn(x, y, R)) {
      HitEnemy(e, 2.4, new HitOpts { IgnoreFront = true, NoUlt = true, Kb = 26, El = "fire" }, h);
      TrueDamage(e, e.MaxHp * (e.IsBoss ? 0.04 : e.Elite ? 0.2 : 0.35));   // бочка опасна на любом этаже
      if (e.Dead) kills++;
    }
    if (U.Truthy(kills)) Profile.Stats["barrelKills"] = U.Or(Profile.Stats["barrelKills"], 0) + kills;
    for (int i = 0; i < Heroes.Count; i++) { var hh = Heroes[i]; if (!hh.Down && U.Dist(hh.X, hh.Y, x, y) < R * 0.8) DamageHero(hh, hh.MaxHp * 0.12, new DamageSrc { El = "fire" }); }
    BreakIn(x, y, R);
    AddHazard(new Hazard { Owner = "player", Src = h, Shape = Shape.Circle(x, y, R * 0.55), T = 0, Active = 2.2, Persist = true, Tick = 0.5, TickT = 0.3, Mult = 0.25, Color = "fire" });
    AddDecal(x, y, "scorch", "#2a1a14", R * 0.8);
  }
  // Урон без формул героя (взрыв бочки и т. п.): сразу по здоровью, с числом урона.
  public void TrueDamage(Enemy e, double v) {
    if (e.Dead || e.Invuln > 0) return;
    v = Math.Max(1, U.Round(v)); e.Hp -= v; e.HurtT = 0.12;
    Emit("dmg", new GameEvent { X = e.X, Y = e.Y - e.H, V = v, Color = "#ffb13b" });
    if (e.Hp <= 0) KillEnemy(e);
  }
  // Всё разрушаемое в круге: предметы ломаются, взрывные бочки загораются (цепь).
  public void BreakIn(double x, double y, double R) {
    var bl = Breakables;
    for (int i = 0; i < bl.Count; i++) {
      var b = bl[i];
      if (b.Dead || U.Dist(b.X, b.Y, x, y) > R + 10) continue;
      if (b.Type == "xbarrel") { if (!(b.Fuse > 0)) b.Fuse = 0.2; } else BreakProp(b);
    }
  }
  public Enemy ShieldedBy(Enemy e) {
    for (int i = 0; i < Enemies.Count; i++) {
      var o = Enemies[i];
      if (o != e && !o.Dead && o.SpawnT == 0 && o.Def != null && o.Def.Traits != null && o.Def.Traits.Contains("shieldwall") && U.Dist2(o.X, o.Y, e.X, e.Y) < 100 * 100) return o;
    }
    return null;
  }
  // Бомбы подрывников: через 0,9 с взрыв — ранит героев и врагов рядом, ломает ящики.
  public void UpdateBombs(double dt) {
    var list = Bombs;
    for (int bi = 0; bi < list.Count; bi++) {
      var b = list[bi];
      if ((b.T -= dt) > 0) continue;
      b.Done = true;
      Emit("fx", new GameEvent { Kind = "quake", X = b.X, Y = b.Y, R = 58, Color = "#ff8a2a" }); Emit("fx", new GameEvent { Kind = "nova", X = b.X, Y = b.Y - 4, R = 58, Color = "#ffb13b" });
      Emit("shake", new GameEvent { Power = 4 }); Emit("sfx", new GameEvent { Name = "boom" });
      for (int i = 0; i < Heroes.Count; i++) { var h = Heroes[i]; if (!h.Down && U.Dist(h.X, h.Y, b.X, b.Y) < 60) DamageHero(h, b.Dmg, new DamageSrc { El = "fire" }); }
      foreach (var e in EnemiesIn(b.X, b.Y, 58)) TrueDamage(e, e.MaxHp * (e.IsBoss ? 0.02 : 0.2));
      BreakIn(b.X, b.Y, 58);
      AddDecal(b.X, b.Y, "scorch", "#2a1a14", 40);
    }
    Bombs = Bombs.FindAll((b) => !b.Done);
  }
  public void UpdateBreakables(double dt) {
    var bl = Breakables;
    for (int i = 0; i < bl.Count; i++) {
      var b = bl[i];
      if (b.Dead) continue;
      if (b.HitT > 0) b.HitT -= dt;
      if (b.Fuse > 0 && (b.Fuse -= dt) <= 0) ExplodeBarrel(b);
    }
  }
  // След на полу до конца уровня: пятно от врага, подпалина взрыва, обломки ящика.
  public void AddDecal(double x, double y, string kind, string color, double r = 0) {
    double rot = U.Random() * U.TAU; int seed = (int)(U.Random() * 4);
    Decals.Add(new Decal { X = x, Y = y, Kind = kind, Color = color, R = U.Or(r, 14), Rot = rot, Seed = seed });
    if (Decals.Count > 160) Decals.RemoveAt(0);
  }
}

// world.js (revealSecret): m.revealed = true — тайная комната открыта и видна на мини-карте. Поле заводит world.js (часть C),
// сам класс комнаты мини-карты — dungeon.js (часть E, Dungeon.cs).
public sealed partial class DungeonMapRoom {
  public bool Revealed;
}

}
