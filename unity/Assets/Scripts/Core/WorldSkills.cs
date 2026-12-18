// Навыки и ульты героев (часть World, порт раздела «навыки и ульта» из src/core/world.js).
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public sealed partial class World {
  public void UseSkill(Hero h) {
    var s = D.Skills[h.SkillId];
    if (s == null || h.SkillCd > 0 || h.Stamina < U.Or(s.Stamina, 0)) return;
    var pw = ProfileService.SkillPower(Profile, h.SkillId);
    h.Stamina -= U.Or(s.Stamina, 0);
    h.SkillCd = s.Cd * pw.Cd * (1 - U.Or(Bless["cdr"], 0)) * (1 - TalOf(h, "cdr"));
    h.CastT = 0.45; h.CastKind = "skill";
    double a = AimAngle(h);
    h.Face = a; h.SwingA = a; h.SwingDur = 0.3; h.Swing = 0.3; h.SwingDir = 1;
    if (!h.IsCompanion) Emit("sfx", new GameEvent { Name = "skill" });
    CastSkill(h, s, a, pw);
  }
  public void UseUlt(Hero h) {
    if (h.Ult < ULT_MAX || h.UltCd > 0) return;   // готова: шкала полна и перезарядка закончилась
    h.Ult = 0; h.UltCd = D.Sys.Ult.Cd;
    h.CastT = 0.7; h.CastKind = "ult";
    string uid = !string.IsNullOrEmpty(h.UltId) ? h.UltId : h.Def.Ult;
    var s = D.Skills[uid];
    var pw = ProfileService.SkillPower(Profile, uid);
    if (!h.IsCompanion) { Emit("sfx", new GameEvent { Name = "ult" }); Emit("shake", new GameEvent { Power = 6 }); }
    Emit("banner", new GameEvent { Text = s.Name, Sub = h.IsCompanion ? h.Def.Name : "", Small = true });
    CastSkill(h, s, AimAngle(h), pw);
  }
  public void DashTo(Hero h, double a, double dist, double speed, bool iframes, Action onEnd = null, Action<double> onTick = null) {
    double t = dist / speed;
    h.Dash = new DashState { Vx = U.Cos(a) * speed, Vy = U.Sin(a) * speed, T = t, Dur = t, OnEnd = onEnd, OnTick = onTick, A = a };
    if (iframes) h.Iframe = Math.Max(h.Iframe, t + 0.1);
  }
  public List<Enemy> EnemiesIn(double x, double y, double R) { return Enemies.FindAll((e) => !e.Dead && e.SpawnT == 0 && U.Dist(x, y, e.X, e.Y) < R + e.R); }

  // pw — сила навыка по рангу прокачки: mult (урон), area (радиус/дальность), cd (перезарядка).
  public void CastSkill(Hero h, SkillDef s, double a, SkillPowerData pw = null) {
    pw = pw ?? new SkillPowerData();
    double M = U.Or(s.Mult, 1) * pw.Mult, A = pw.Area;
    switch (s.Kind) {
      case "dashStrike": {
        var t = h.Target;
        double d = t != null ? Math.Max(0, U.Dist(h.X, h.Y, t.X, t.Y) - t.R - 16) : 70;
        DashTo(h, a, Math.Min(d, s.Range * A), 560, true, () => MeleeArc(h, a, 60 * A, U.Deg(100), M, new HitOpts { Mark = s.Mark, Big = true }));
        break;
      }
      case "decoy": {
        double cnt = U.Or(s.Count, 1);
        for (int i = 0; i < cnt; i++) {   // несколько иллюзий — по кругу от героя
          double da = (i / cnt) * U.TAU;
          var pt = s.Count > 1 ? Nav.SafeDrop(h.X + U.Cos(da) * 46, h.Y + U.Sin(da) * 46, 6) : null;
          Decoys.Add(new Decoy { X = pt != null ? pt[0] : h.X, Y = pt != null ? pt[1] : h.Y, T = s.Dur * A, Sprite = h.Sprite, Dir = h.Dir });
        }
        h.DecoyBuff = s.BuffHits;
        Emit("fx", new GameEvent { Kind = "poof", X = h.X, Y = h.Y - 20, Color = "#ff8ad8" });
        DashTo(h, a + Math.PI, 80, 380, true);
        break;
      }
      case "arc":
        MeleeArc(h, a, s.Range * A, U.Deg(s.Arc), M, new HitOpts { Big = true, Stun = s.Stun, Toxin = s.Toxin, Curse = s.Curse });
        break;
      case "dashThrough": {
        var hit = new HashSet<Enemy>();
        DashTo(h, a, s.Range * A, 560, true, null, (dt) => {
          var list = Enemies;
          for (int i = 0; i < list.Count; i++) {
            var e = list[i];
            if (!e.Dead && e.SpawnT == 0 && !hit.Contains(e) && U.Dist(h.X, h.Y, e.X, e.Y) < e.R + 24) { hit.Add(e); HitEnemy(e, M, null, h); }
          }
        });
        Emit("fx", new GameEvent { Kind = "trail", X = h.X, Y = h.Y, A = a, Len = s.Range * A, Color = "#8a5cff" });
        break;
      }
      case "nova": case "sealNova": {
        double R = s.Radius * A;
        Emit("fx", new GameEvent { Kind = "nova", X = h.X, Y = h.Y - 6, R = R, Color = !string.IsNullOrEmpty(s.Color) ? s.Color : (s.Kind == "sealNova" ? "#ffd23f" : "#fff3b0") });
        foreach (var e in EnemiesIn(h.X, h.Y, R)) {
          HitEnemy(e, M, new HitOpts { IgnoreFront = true, Stun = s.Stun, Curse = s.Curse, Toxin = s.Toxin, Slow = s.Slow }, h);
          if (U.Truthy(s.Vuln) && !e.Dead) { e.ShieldTime = 0; e.VulnTime = Math.Max(e.VulnTime, s.Vuln); }
          if (U.Truthy(s.Knock) && !e.Dead && !e.IsBoss) { double ka = U.AngTo(h.X, h.Y, e.X, e.Y); Nav.Move(e, U.Cos(ka) * s.Knock, U.Sin(ka) * s.Knock); }
        }
        if (U.Truthy(s.Buff)) { h.BuffTime = s.Buff; h.BuffMult = s.BuffMult; }
        if (U.Truthy(s.PartyGuard)) for (int i = 0; i < Heroes.Count; i++) { var o = Heroes[i]; if (!o.Down && U.Dist(o.X, o.Y, h.X, h.Y) < R * 1.5) { o.GuardTime = s.PartyGuard; o.GuardMult = U.Or(s.GuardMult, 0.5); } }
        break;
      }
      case "cone": {
        double R = s.Range * A;
        Emit("fx", new GameEvent { Kind = "slash", X = h.X, Y = h.Y - 16, A = a, R = R, W = U.Deg(s.Arc), Color = !string.IsNullOrEmpty(s.Color) ? s.Color : "#9fe3ff", Big = true });
        var list = Enemies;
        for (int i = 0; i < list.Count; i++) {
          var e = list[i];
          if (!e.Dead && e.SpawnT == 0 && Combat.InShape(Shape.Cone(h.X, h.Y, R, a, U.Deg(s.Arc)), e.X, e.Y, e.R)) {
            HitEnemy(e, M, new HitOpts { El = s.El, Slow = s.Slow, Stun = s.Stun, Curse = s.Curse, Kb = s.Knock }, h);
            if (s.El == "water") e.Status.Wet = 4;
          }
        }
        break;
      }
      case "guard":
        h.GuardTime = s.Dur * A; h.GuardMult = s.GuardMult;
        h.Status = new StatusBag();
        Emit("fx", new GameEvent { Kind = "nova", X = h.X, Y = h.Y - 20, R = 30, Color = "#fff3b0" });
        if (U.Truthy(s.Mult)) foreach (var e in EnemiesIn(h.X, h.Y, 60 * A)) HitEnemy(e, M, null, h);
        break;
      case "rush":
        h.Rush = s.Dur * A;
        DashTo(h, a, U.Or(s.Range, 90) * A, 520, true, () => MeleeArc(h, a, 56, U.Deg(110), M, new HitOpts { Big = true }));
        break;
      case "leap": {
        var t = h.Target;
        double d = t != null ? Math.Min(s.Range * A, U.Dist(h.X, h.Y, t.X, t.Y)) : 90;
        DashTo(h, a, d, 460, true, () => {
          Emit("fx", new GameEvent { Kind = "nova", X = h.X, Y = h.Y, R = s.Radius * A, Color = "#ffd76a" });
          Emit("shake", new GameEvent { Power = 4 });
          foreach (var e in EnemiesIn(h.X, h.Y, s.Radius * A)) HitEnemy(e, M, new HitOpts { Stun = s.Stun }, h);
        });
        h.Dash.Leap = true;
        break;
      }
      case "strikes": {
        Body t = (Body)h.Target ?? h;
        for (int i = 0; i < s.Count; i++) {
          After(0.35 + i * 0.35, () => {
            double x = t.Dead ? h.X : t.X, y = t.Dead ? h.Y : t.Y;
            Emit("fx", new GameEvent { Kind = "bolt", X1 = x, Y1 = y - 160, X2 = x, Y2 = y, Color = s.Color });
            Emit("fx", new GameEvent { Kind = "nova", X = x, Y = y, R = s.Radius * A, Color = !string.IsNullOrEmpty(s.Color) ? s.Color : "#ffe14a" });
            foreach (var e in EnemiesIn(x, y, s.Radius * A)) HitEnemy(e, M, new HitOpts { El = !string.IsNullOrEmpty(s.El) ? s.El : "lightning", Toxin = s.Toxin, Curse = s.Curse }, h);
          });
        }
        break;
      }
      case "pierceShot":
        HeroShot(h, a, M, new ShotOpts { Pierce = s.Pierce, R = 7, Speed = 440, Range = 320 * A, ShotKind = "arrow2" });
        break;
      case "bolt":
        HeroShot(h, a, M, new ShotOpts { R = 8, Speed = 300, Range = 260 * A, ShotKind = "orb", Color = s.Color, El = s.El, Ghost = false, Curse = s.Curse });
        break;
      case "dashCloud":
        DashTo(h, a, s.Range * A, 500, true, () => {
          Hazards.Add(new Hazard { Owner = "player", Src = h, Shape = Shape.Circle(h.X, h.Y, 64 * A), T = 0, Active = 3, Persist = true, Tick = 0.4, TickT = 0, Slow = s.Slow, Mult = 0.25 * pw.Mult, Color = !string.IsNullOrEmpty(s.Cloud) ? s.Cloud : "pink", Age = 0 });
        });
        break;
      case "crescent":
        HeroShot(h, a, M, new ShotOpts { Pierce = 99, R = 18 * A, Speed = s.Speed, Range = 360 * A, ShotKind = "crescent", Color = !string.IsNullOrEmpty(s.Color) ? s.Color : "#c9b6ff", Ghost = true, Splash = 0, El = s.El });
        break;
      case "dashChain":
        DashTo(h, a, s.Range * A, 520, true, () => {
          var targets = U.StableSort(Enemies.FindAll((e) => !e.Dead && e.SpawnT == 0), (m, n) => U.Cmp(U.Dist2(h.X, h.Y, m.X, m.Y), U.Dist2(h.X, h.Y, n.X, n.Y)));
          if (targets.Count > s.Chain) targets.RemoveRange((int)s.Chain, targets.Count - (int)s.Chain);
          double px = h.X, py = h.Y - 14;
          foreach (var e in targets) {
            Emit("fx", new GameEvent { Kind = "bolt", X1 = px, Y1 = py, X2 = e.X, Y2 = e.Y - e.H * 0.4 });
            HitEnemy(e, M, new HitOpts { El = "lightning" }, h);
            px = e.X; py = e.Y - e.H * 0.4;
          }
        });
        break;
      case "nineFire":
        for (int i = 0; i < s.Count; i++) {
          HeroShot(h, (i / s.Count) * U.TAU, M, new ShotOpts { ShotKind = "foxfire", Color = "#ff8ad8", Speed = 190, Range = 460 * A, Homing = 1, R = 6, Ghost = true, Splash = 0 });
        }
        break;
      case "beam": {
        var z = new Hazard { Owner = "player", Src = h, Shape = Shape.Line(h.X, h.Y, a, s.Range * A, 28), T = 0, Active = s.Dur, Persist = true, Tick = 0.25, TickT = 0, Mult = M, Color = "pink", Age = 0, Beam = true, BeamColor = !string.IsNullOrEmpty(s.Color) ? s.Color : D.Elements[h.Weapon.El].Color };
        z.Follow = (q, dt) => { q.Shape.X = h.X; q.Shape.Y = h.Y; q.Shape.A = h.Target != null && !h.Target.Dead ? U.AngTo(h.X, h.Y, h.Target.X, h.Target.Y) : h.Face; };
        Hazards.Add(z);
        break;
      }
      case "whirl": {
        double R = s.Radius * A;
        var z = new Hazard { Owner = "player", Src = h, Shape = Shape.Circle(h.X, h.Y, R), T = 0, Active = s.Dur, Persist = true, Tick = 0.25, TickT = 0, Mult = M, Color = "pink", Age = 0 };
        z.Follow = (q, dt) => { q.Shape.X = h.X; q.Shape.Y = h.Y; };
        Hazards.Add(z);
        Emit("fx", new GameEvent { Kind = "nova", X = h.X, Y = h.Y, R = R, Color = D.Elements[h.Weapon.El].Color });
        break;
      }
      case "turret": {
        var pt = Nav.SafeDrop(h.X + U.Cos(a) * 30, h.Y + U.Sin(a) * 30, 6) ?? new[] { h.X, h.Y };
        Turrets.Add(new Turret { X = pt[0], Y = pt[1], T = s.Dur * A, Cd = 0, Src = h, Mult = M, Range = s.Range, El = !string.IsNullOrEmpty(s.El) ? s.El : h.Weapon.El });
        Emit("fx", new GameEvent { Kind = "portal", X = pt[0], Y = pt[1] });
        break;
      }
      case "barrage": {   // веер снарядов (spread 360 — кольцо во все стороны)
        double n = U.Or(s.Count, 3); bool full = U.Or(s.Spread, 40) >= 360; double sp = U.Deg(U.Or(s.Spread, 40));
        for (int i = 0; i < n; i++) {
          double aa = full ? a + (i / n) * U.TAU : a - sp / 2 + (n > 1 ? (sp * i) / (n - 1) : sp / 2);
          HeroShot(h, aa, M, new ShotOpts { ShotKind = !string.IsNullOrEmpty(s.Shot) ? s.Shot : "orb", Color = s.Color, El = s.El, Speed = U.Or(s.Speed, 340), Range = 300 * A, R = 7, Homing = s.Homing ? 1 : 0, Turn = s.Homing ? 3 : 0, Splash = 0, Ghost = false });
        }
        break;
      }
      case "blink": {   // мгновенно за спину цели и удар
        var t = h.Target != null && !h.Target.Dead && U.Dist(h.X, h.Y, h.Target.X, h.Target.Y) < s.Range * A ? h.Target : null;
        if (t != null) {
          double ba = U.AngTo(h.X, h.Y, t.X, t.Y);
          var pt = Nav.NearestFree(t.X + U.Cos(ba) * (t.R + 18), t.Y + U.Sin(ba) * (t.R + 18), PLAYER_R, 40);
          Emit("fx", new GameEvent { Kind = "poof", X = h.X, Y = h.Y - 20, Color = "#8a5cff" });
          if (pt != null) { h.X = pt[0]; h.Y = pt[1]; }
          h.Face = U.AngTo(h.X, h.Y, t.X, t.Y); h.Iframe = Math.Max(h.Iframe, 0.3);
          Emit("fx", new GameEvent { Kind = "poof", X = h.X, Y = h.Y - 20, Color = "#8a5cff" });
          MeleeArc(h, h.Face, 64 * A, U.Deg(120), M, new HitOpts { Mark = s.Mark, Big = true });
        } else DashTo(h, a, 90, 560, true, () => MeleeArc(h, a, 60 * A, U.Deg(110), M * 0.6, new HitOpts { Big = true }));
        break;
      }
      case "healNova": {   // лечение отряда (или себя) и удар по области
        double R = s.Radius * A;
        Emit("fx", new GameEvent { Kind = "nova", X = h.X, Y = h.Y - 6, R = R, Color = !string.IsNullOrEmpty(s.Color) ? s.Color : "#b8ffb0" });
        var who = s.Self ? new List<Hero> { h } : Heroes;
        for (int i = 0; i < who.Count; i++) {
          var o = who[i];
          if (o.Down || U.Dist(o.X, o.Y, h.X, h.Y) > R * 1.5) continue;
          double v = U.Round(o.MaxHp * s.Heal * pw.Mult);
          o.Hp = Math.Min(o.MaxHp, o.Hp + v);
          if (s.Cleanse) o.Status = new StatusBag();
          Emit("dmg", new GameEvent { X = o.X, Y = o.Y - o.H, VText = "+" + U.Str(v), Color = "#6dff8b", Small = o.IsCompanion });
          Emit("fx", new GameEvent { Kind = "heal", X = o.X, Y = o.Y - 20 });
        }
        if (U.Truthy(s.Mult)) foreach (var e in EnemiesIn(h.X, h.Y, R)) HitEnemy(e, M, new HitOpts { IgnoreFront = true, Slow = s.Slow, Toxin = s.Toxin }, h);
        break;
      }
      case "vortex": {   // воронка у цели: стягивает врагов к центру и бьёт каждые 0,4 с
        var t = h.Target != null && !h.Target.Dead ? h.Target : null; double R = s.Radius * A;
        double d = t != null ? Math.Min(220, U.Dist(h.X, h.Y, t.X, t.Y)) : 90;
        var pt = Nav.SafeDrop(h.X + U.Cos(a) * d, h.Y + U.Sin(a) * d, 8) ?? new[] { h.X, h.Y };
        var z = new Hazard { Owner = "player", Src = h, Shape = Shape.Circle(pt[0], pt[1], R), T = 0, Active = s.Dur * A, Persist = true, Tick = 0.4, TickT = 0, Mult = M, Age = 0,
          Color = s.El == "water" ? "blue" : s.El == "toxin" ? "green" : "purple", Vortex = true, HitOpts = new HitOpts { El = s.El, Curse = s.Curse } };
        z.Follow = (q, dt) => {
          var list = Enemies;
          for (int i = 0; i < list.Count; i++) {
            var e = list[i];
            if (e.Dead || e.SpawnT != 0 || e.IsBoss) continue;
            double dd = U.Dist(e.X, e.Y, q.Shape.X, q.Shape.Y);
            if (dd > R + e.R || dd < 6) continue;
            double pa = U.AngTo(e.X, e.Y, q.Shape.X, q.Shape.Y), k = Math.Min(dd - 4, U.Or(s.Pull, 60) * dt);
            Nav.Move(e, U.Cos(pa) * k, U.Sin(pa) * k);
          }
        };
        Hazards.Add(z);
        Emit("fx", new GameEvent { Kind = "nova", X = pt[0], Y = pt[1], R = R, Color = !string.IsNullOrEmpty(s.Color) ? s.Color : "#b05cff" });
        break;
      }
      case "wave": {
        // расходящаяся волна-кольцо (сирена)
        double R = s.Radius * A;
        for (int i = 0; i < 18; i++) HeroShot(h, (i / 18.0) * U.TAU, M, new ShotOpts { ShotKind = "crescent", Color = "#3fa9ff", Speed = 220, Range = R, R = 12, Ghost = true, Pierce = 9, El = "water", Splash = 0 });
        break;
      }
    }
  }
}

}
