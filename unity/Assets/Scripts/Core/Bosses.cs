// Боссы (порт src/core/bosses.js): фазы по HP, библиотека атак-паттернов, фирменная атака с окном уязвимости.
// Каждый паттерн: сигнал (красный контур) → удар → пауза. Не больше двух одинаковых атак подряд.
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public static partial class Bosses {
  // Сложность боссов: урон и HP поверх данных, время сигналов (меньше — труднее увернуться),
  // скорость снарядов и упреждение прицела (доля движения героя, на которую босс целится вперёд).
  public static class HARD {
    public const double Dmg = 1.4, DmgFloor = 0.07, Hp = 1.1, Tele = 0.8, TelePhase = 0.07, TeleMin = 0.6, Proj = 1.25, Lead = 0.5, LeadPhase = 0.15, ContactCd = 1.0, EnrageAt = 0.3;
  }
  static BossPattern P(string name, PatternParams prm) { return new BossPattern { Name = name, Prm = prm }; }
  // Дополнительные приёмы по стихии босса: в каждой фазе их становится больше (фаза 1 — +1, 2 — +2, 3+ — +3 и связки).
  public static readonly OMap<List<BossPattern>> EXTRA = BuildExtra();
  static OMap<List<BossPattern>> BuildExtra() {
    var m = new OMap<List<BossPattern>>();
    m["fey"] = new List<BossPattern> { P("volley", new PatternParams { Count = 4 }), P("spiral", new PatternParams { Arms = 6, Dur = 2.4 }), P("chase", new PatternParams { Count = 2, Zigzag = true }) };
    m["nature"] = new List<BossPattern> { P("rain", new PatternParams { N = 12, R = 36 }), P("cells", new PatternParams { Count = 7, Stay = 2 }), P("chase", new PatternParams { Count = 2 }) };
    m["water"] = new List<BossPattern> { P("nova", new PatternParams { N = 18 }), P("shockwave", new PatternParams { Count = 3, Delay = 0.6 }), P("lines", new PatternParams { Count = 3, Interval = 0.45 }) };
    m["light"] = new List<BossPattern> { P("cross", new PatternParams { Diag = true }), P("volley", new PatternParams { Count = 5 }), P("beam", new PatternParams { Arms = 2, Dur = 2.4 }) };
    m["dark"] = new List<BossPattern> { P("chase", new PatternParams { Count = 3, Trail = true }), P("volley", new PatternParams { Count = 4 }), P("spiral", new PatternParams { Arms = 4, Dur = 2.6 }) };
    m["lightning"] = new List<BossPattern> { P("rain", new PatternParams { N = 14, R = 32, Seq = true }), P("dash", new PatternParams { Repeat = 3, Trail = true }), P("cross", new PatternParams()) };
    m["fire"] = new List<BossPattern> { P("rain", new PatternParams { N = 14, R = 38, Stay = 2.5 }), P("dash", new PatternParams { Repeat = 2, Trail = true }), P("nova", new PatternParams { N = 20 }) };
    m["demonic"] = new List<BossPattern> { P("beam", new PatternParams { Arms = 3, Dur = 2.6 }), P("chase", new PatternParams { Count = 2, Trail = true }), P("nova", new PatternParams { N = 22 }) };
    m["dragon"] = new List<BossPattern> { P("dash", new PatternParams { Repeat = 3, Trail = true }), P("fan", new PatternParams { N = 11, Spread = 110, Repeat = 2 }), P("shockwave", new PatternParams { Count = 3, Delay = 0.6 }) };
    m["angelic"] = new List<BossPattern> { P("cross", new PatternParams { Diag = true }), P("beam", new PatternParams { Arms = 4, Dur = 2.2 }), P("rain", new PatternParams { N = 12, R = 40 }) };
    return m;
  }
  public static readonly List<BossPattern> DEFAULT_EXTRA = new List<BossPattern> { P("volley", new PatternParams { Count = 4 }), P("rain", new PatternParams { N = 12 }), P("nova", new PatternParams { N = 18 }) };

  public static Enemy Make(World world, string bossId, double x, double y, Room arena) {
    var D = world.D; var def = D.Bosses[bossId]; var sc = D.BossScaling;
    double L = world.Level != null ? world.Level.Lvl : 1;
    // пати из N героев: HP босса × (1 + 0.65·(N−1)); скорость сигналов и размер зон не меняются
    int party = world.Heroes != null ? world.Heroes.Count : 1;
    var DF = D.Sys.Difficulty; var PC = D.Sys.Pace;
    double hp = U.Round(def.Hp * HARD.Hp * (DF != null ? U.Or(DF.BossHp, 1) : 1) * (1 + sc.HpPerLevel * (L - 1)) * (1 + 0.65 * (party - 1)) * world.Mod.Hp);
    double floor = world.Level != null ? world.Level.Floor : 1;
    return new Enemy {
      Kind = "enemy", IsBoss = true, Type = bossId, BossDef = def, Def = new EnemyDef(), Name = def.Name, Sprite = def.Sprite, Tint = !string.IsNullOrEmpty(def.Tint) ? def.Tint : null,
      X = x, Y = y, R = def.R, H = def.H, Hp = hp, MaxHp = hp, ReachOnly = true, DmgMul = (HARD.Dmg + HARD.DmgFloor * (floor - 1)) * (1 + sc.DmgPerLevel * (L - 1)) * world.Mod.Dmg, El = def.El, BaseEl = def.El,
      Tele = HARD.Tele, ProjK = HARD.Proj * (PC != null ? U.Or(PC.EnemyProj, 1) : 1), Lead = HARD.Lead, Enraged = false,
      Speed = def.Speed * 1.3 * (PC != null ? U.Or(PC.Boss, 1) : 1), Face = Math.PI / 2, Dir = "down", WalkT = 0, VulnTime = 0, ShieldTime = 0, Invuln = 0,
      HurtT = 0, ContactCd = 0, SpawnT = 1.2, AtkCd = 0, Alpha = 1,
      Phase = 0, Busy = 1.0, IdleT = 0, SinceSig = 0, ArenaRoom = arena, Revealed = false, Tag = "boss" + U.Str(U.Random()),
      Strikes = new List<double>(),   // моменты ударов без зон (залп после щита, залп иллюзий) — для замаха
    };
  }
  // Замах босса — тот же, что у врагов (AI.Cue): корпус сжимается за ~0,4 с до ближайшего удара — зоны или залпа
  // с невидимым сигналом. Удары, идущие подряд чаще, чем раз в ~0,3 с (дождь, очередь шипов), предупреждает один замах
  // перед первым. На бой не влияет: только поля WindT / WindD для рисунка.
  public static void WindCue(World world, Enemy b) {
    double nx = 0;
    var hzs = world.Hazards;
    for (int i = 0; i < hzs.Count; i++) { var h = hzs[i]; if (h.Boss == b && h.T > 0 && (h.TelegraphOnly || !h.Persist || h.T0 >= 0.6) && (!U.Truthy(nx) || h.T < nx)) nx = h.T; }
    if (b.Strikes != null && b.Strikes.Count > 0) {
      b.Strikes = b.Strikes.FindAll((t) => t > world.Time);
      foreach (var t in b.Strikes) if (!U.Truthy(nx) || t - world.Time < nx) nx = t - world.Time;
    }
    if (b.WindT > 0) { if (!U.Truthy(nx)) b.WindT = 0; }   // удар отменён (смена фазы)
    else if (nx >= 0.3 && nx <= AI.WIND_MIN + 0.07) {
      AI.Cue(world, b, nx);
      var en = world.Enemies;
      for (int i = 0; i < en.Count; i++) { var d = en[i]; if (d.DecoyOf == b && !d.Dead) AI.Cue(world, d, nx); }   // иллюзии замахиваются вместе с боссом
    }
  }

  public static void Update(World world, Enemy b, double dt) {
    // механизмы арены (Arena.cs): обелиски, пилоны, клапаны и т. п.
    if (b.Mech == null) Arena.Attach(world, b);
    Arena.Update(world, b, dt);
    if (b.Dead) return;   // механизм мог добить босса
    WindCue(world, b);
    // цель — ближайший герой; после атаки босс может сменить цель
    if (b.Tgt == null || b.Tgt.Down || b.Busy <= 0) b.Tgt = world.TargetFor(b);
    var p = b.Tgt; var def = b.BossDef;
    // смена фазы
    var next = b.Phase + 1 < def.Phases.Count ? def.Phases[b.Phase + 1] : null;
    if (next != null && b.Hp / b.MaxHp <= next.At) {
      b.Phase++;
      b.Invuln = 1.2; b.Busy = 1.4; b.ShieldTime = 0;
      b.Tele = Math.Max(HARD.TeleMin, HARD.Tele - HARD.TelePhase * b.Phase) * (b.Enraged ? 0.88 : 1);
      b.Lead = Math.Min(1, HARD.Lead + HARD.LeadPhase * b.Phase);
      if (!string.IsNullOrEmpty(next.El)) b.El = next.El;
      world.CancelTimers(b.Tag);
      world.Hazards = world.Hazards.FindAll((h) => h.Boss != b);
      if (b.Strikes != null) b.Strikes.Clear();
      Arena.OnPhase(world, b);
      world.Emit("banner", new GameEvent { Text = T("Фаза ") + (b.Phase + 1), Sub = !string.IsNullOrEmpty(next.El) ? T("Стихия: ") + world.D.Elements[next.El].Name : "" });
      world.Emit("shake", new GameEvent { Power = 8 });
      world.Emit("fx", new GameEvent { Kind = "nova", X = b.X, Y = b.Y, R = 120, Color = "#ffffff" });
    }
    // ярость: на малом HP атаки чаще, сигналы короче, снаряды быстрее
    if (!b.Enraged && b.Hp / b.MaxHp <= HARD.EnrageAt) {
      b.Enraged = true; b.Tele *= 0.88; b.ProjK *= 1.12;
      world.Emit("banner", new GameEvent { Text = T("Ярость!"), Sub = b.Name, Small = true });
      world.Emit("fx", new GameEvent { Kind = "nova", X = b.X, Y = b.Y, R = 90, Color = "#ff4040" });
      world.Emit("shake", new GameEvent { Power = 5 });
    }
    // контактный урон
    if (b.ContactCd <= 0) foreach (var h in world.Heroes) if (!h.Down && U.Dist(b.X, b.Y, h.X, h.Y) < b.R * 0.8 + h.R) { if (world.DamageHero(h, def.Dmg * b.DmgMul * 0.5)) { b.ContactCd = HARD.ContactCd; break; } }
    if (!b.FaceLock) b.Face = U.AngTo(b.X, b.Y, p.X, p.Y);   // при щите со стороны босс не разворачивается
    b.Dir = AI.DirFromAngle(b.Face);
    if (b.Dashing) return;

    if (b.Busy > 0) {
      b.Busy -= dt;
      if (b.MoveWhileBusy) AI.Approach(world, b, p.X, p.Y, b.Speed * 0.5, dt);
      return;
    }
    // короткое сближение между атаками
    b.IdleT -= dt;
    if (U.Dist(b.X, b.Y, p.X, p.Y) > 80) AI.Approach(world, b, p.X, p.Y, b.Speed * (b.Status.Slow > 0 ? 0.6 : 1), dt);
    if (b.IdleT > 0) return;

    var list = Pool(b);
    BossPattern choice;
    int sigIdx = list.FindIndex((x) => x.Prm != null && x.Prm.Sig);
    if (sigIdx >= 0 && b.SinceSig >= 2) choice = list[sigIdx];
    else {
      int hc = b.History.Count;
      bool have2 = hc >= 2;
      string l0 = have2 ? b.History[hc - 2] : null, l1 = have2 ? b.History[hc - 1] : null;
      var pool = list.FindAll((x) => !(have2 && l0 == x.Name && l1 == x.Name));
      choice = world.Rng.Pick(pool.Count > 0 ? pool : list);
    }
    b.History.Add(choice.Name);
    var prm = choice.Prm ?? new PatternParams();
    b.SinceSig = prm.Sig ? 0 : b.SinceSig + 1;
    b.MoveWhileBusy = false;
    double dur = Run(world, b, choice.Name, prm);
    b.Busy = dur;
    b.IdleT = (0.35 + world.Rng.Next() * 0.35) * (b.Enraged ? 0.6 : 1);
    if (prm.Sig) {
      world.After(dur, () => {
        if (b.Dead) return;
        b.VulnTime = U.Or(prm.Vuln, 2.0);
        b.Busy = Math.Max(b.Busy, U.Or(prm.Vuln, 2.0));
        world.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H - 10, VText = T("Уязвим!"), Color = "#7dff7a" });
      }, b.Tag);
    }
  }

  public static double DmgOf(Enemy b, PatternParams prm, double k = 1) { return U.Or(prm.Dmg, b.BossDef.Dmg) * b.DmgMul * U.Or(k, 1); }
  // Набор приёмов фазы: из данных + приёмы стихии (больше с каждой фазой) + связки с фазы 2.
  public static List<BossPattern> Pool(Enemy b) {
    var bas = b.BossDef.Phases[b.Phase].Patterns; var ex = (b.BaseEl != null ? EXTRA[b.BaseEl] : null) ?? DEFAULT_EXTRA;
    var add = ex.GetRange(0, Math.Min(ex.Count, b.Phase + 1)).FindAll((x) => !bas.Exists((y) => y.Name == x.Name));
    var o = new List<BossPattern>(bas);
    o.AddRange(add);
    if (b.Phase >= 1) o.Add(P("combo", new PatternParams()));
    return o;
  }
  // tg.vx || 0: скорость за кадр есть только у героя
  static double Vx(Body p) { var h = p as Hero; return h != null ? U.Or(h.Vx, 0) : 0; }
  static double Vy(Body p) { var h = p as Hero; return h != null ? U.Or(h.Vy, 0) : 0; }
  // Точка прицела с упреждением: босс бьёт туда, куда герой идёт.
  public static double[] LeadAt(Enemy b, Body p, double t) {
    double k = U.Or(b.Lead, 0) * t;
    return new[] { p.X + Vx(p) * k, p.Y + Vy(p) * k };
  }
  // Время сигнала приёма; не короче минимума замаха (очередь залпов и нова в поздних фазах были 0,21–0,33 с).
  public static double W(Enemy b, double w) { return Math.Max(AI.WIND_MIN, w * U.Or(b.Tele, 1)); }
  public static double SP(Enemy b, double v) { return v * U.Or(b.ProjK, 1); }
  public static Hazard Hz(World world, Enemy b, Hazard h) { h.Owner = "enemy"; h.Boss = b; h.Color = string.IsNullOrEmpty(h.Color) ? "red" : h.Color; return world.AddHazard(h); }
  static double[] ArenaPoint(World world, Enemy b, double minClear) {
    var a = b.ArenaRoom;
    return world.Nav.RandomSpawn(world.Rng, a.X, a.Y, a.R * 0.8, U.Or(minClear, 10), null, 0) ?? new[] { a.X, a.Y };
  }
  // rng.int(a, b) для дробных границ (как в JS: Math.floor(a + (b − a + 1)·next))
  static double RInt(Rng rng, double a, double b) { return Math.Floor(a + (b - a + 1) * rng.Next()); }

  // Механизм арены может заменить паттерн своим вариантом; иначе — общая библиотека.
  static double Run(World world, Enemy b, string name, PatternParams prm) {
    double? d = Arena.Pattern(world, b, name, prm);
    return d ?? Generic(world, b, name, prm);
  }

  // Возвращает длительность паттерна (с).
  public static double Generic(World world, Enemy b, string name, PatternParams prm) {
    // в поздних фазах приёмы повторяются чаще и плотнее
    Body p = b.Tgt ?? world.Player;
    double rep = U.Or(prm.Repeat, 1) + (b.Phase >= 1 ? 1 : 0), dense = b.Phase >= 1 ? 1.25 : 1.1;
    switch (name) {
      case "fan": {
        double n = U.Round(U.Or(prm.N, 7) * dense), spread = U.Or(prm.Spread, 70), wind = W(b, U.Or(prm.Windup, 0.7));
        for (int i = 0; i < rep; i++) {
          world.After(i * 0.75, () => {
            if (b.Dead) return;
            var q = LeadAt(b, p, 0.6); double a = U.AngTo(b.X, b.Y, q[0], q[1]);
            Hz(world, b, new Hazard { TelegraphOnly = true, Shape = Shape.Cone(b.X, b.Y, 170, a, U.Deg(spread + 8)), T = wind, Active = 0 });
            world.After(wind, () => { if (!b.Dead) AI.FireFan(world, b, a, n, spread, SP(b, U.Or(prm.Speed, 130)), DmgOf(b, prm), new FanOpts { ProjKind = "petal", R = 7 }); }, b.Tag);
          }, b.Tag);
        }
        return rep * 0.75 + 0.5;
      }
      case "ring": {
        double n = U.Round(U.Or(prm.N, 16) * dense), wind = W(b, U.Or(prm.Windup, 0.7));
        for (int i = 0; i < rep; i++) {
          world.After(i * 0.7, () => {
            if (b.Dead) return;
            Hz(world, b, new Hazard { TelegraphOnly = true, Shape = Shape.Circle(b.X, b.Y, b.R + 18), T = wind, Active = 0 });
            world.After(wind, () => {
              if (b.Dead) return;
              double off = world.Rng.Next() * U.TAU, gap = RInt(world.Rng, 0, n - 1);
              for (int k = 0; k < n; k++) {
                if (k == gap || k == (gap + 1) % n) continue;   // безопасный разрыв
                AI.FireFan(world, b, off + k / n * U.TAU, 1, 0, SP(b, U.Or(prm.Speed, 110)), DmgOf(b, prm), new FanOpts { R = 7, Life = 3.2 });
              }
            }, b.Tag);
          }, b.Tag);
        }
        return rep * 0.7 + wind;
      }
      case "spiral": {
        double arms = U.Or(prm.Arms, 5) + (b.Phase >= 1 ? 1 : 0), dur = U.Or(prm.Dur, 3), wind = W(b, 0.8);
        Hz(world, b, new Hazard { TelegraphOnly = true, Shape = Shape.Ring(b.X, b.Y, b.R, b.R + 26), T = wind, Active = 0 });
        double start = world.Rng.Next() * U.TAU;
        int dir = world.Rng.Chance(0.5) ? 1 : -1;
        double steps = Math.Floor(dur / 0.22);
        for (int s0 = 0; s0 < steps; s0++) {
          int s = s0;
          world.After(wind + s * 0.22, () => {
            if (b.Dead) return;
            double bas = start + dir * s * 0.2;
            for (int k = 0; k < arms; k++) AI.FireFan(world, b, bas + k / arms * U.TAU, 1, 0, SP(b, U.Or(prm.Speed, 95)), DmgOf(b, prm), new FanOpts { ProjKind = "petal", R = 7, Life = 3.4 });
          }, b.Tag);
        }
        return wind + dur + 0.3;
      }
      case "lines": {
        double count = U.Or(prm.Count, 1) + (b.Phase >= 1 ? 1 : 0), interval = U.Or(prm.Interval, 0.6), len = U.Or(prm.Len, 300), w = U.Or(prm.W, 30), wind = W(b, U.Or(prm.Windup, 0.9));
        for (int i = 0; i < count; i++) {
          world.After(i * interval, () => {
            if (b.Dead) return;
            var q = LeadAt(b, p, wind); double a = U.AngTo(b.X, b.Y, q[0], q[1]);
            Hz(world, b, new Hazard { Shape = Shape.Line(b.X, b.Y, a, len, w), T = wind, Active = 0.2, Dmg = DmgOf(b, prm), Fx = new GameEvent { Kind = "thrust", A = a, Len = len } });
          }, b.Tag);
        }
        return count * interval + wind + 0.2;
      }
      case "cross": {
        double wind = W(b, U.Or(prm.Windup, 1.0));
        for (int i = 0; i < rep; i++) {
          world.After(i * 1.4, () => {
            if (b.Dead) return;
            double bas = prm.Diag ? Math.PI / 4 : 0;
            for (int k = 0; k < 4; k++) {
              double a = bas + k * Math.PI / 2;
              Hz(world, b, new Hazard { Shape = Shape.Line(b.X, b.Y, a, 420, 34), T = wind, Active = 0.2, Dmg = DmgOf(b, prm), Fx = new GameEvent { Kind = "thrust", A = a, Len = 420 } });
            }
            // шипы на подсвеченных клетках вокруг героя
            world.After(wind + 0.2, () => Cells(world, b, new PatternParams { Count = U.Or(prm.Spikes, 6), R = 30, Dmg = prm.Dmg, Stay = prm.Stay }, "player"), b.Tag);
          }, b.Tag);
        }
        return rep * 1.4 + wind + 1.0;
      }
      case "cells": {
        if (prm.Seq) {
          double count = U.Or(prm.Count, 4);
          for (int i = 0; i < count; i++) {
            world.After(i * 0.5, () => {
              if (b.Dead) return;
              var q = LeadAt(b, p, 0.5);
              Hz(world, b, new Hazard { Shape = Shape.Circle(q[0], q[1], U.Or(prm.R, 60)), T = W(b, 1.0), Active = 0.25, Dmg = DmgOf(b, prm), Fx = new GameEvent { Kind = "impact", R = U.Or(prm.R, 60) } });
            }, b.Tag);
          }
          return count * 0.5 + W(b, 1.0) + 0.2;
        }
        Cells(world, b, prm, !string.IsNullOrEmpty(prm.Around) ? prm.Around : "player");
        return W(b, 1.0) + 0.5;
      }
      case "chase": {
        double count = U.Or(prm.Count, 1), dur = U.Or(prm.Dur, 3), r = U.Or(prm.R, 48);
        for (int i0 = 0; i0 < count; i0++) {
          int i = i0;
          double off = i * 1.6;
          var h = Hz(world, b, new Hazard {
            Shape = Shape.Circle(p.X + U.Cos(off) * 50 * i, p.Y + U.Sin(off) * 50 * i, r), T = dur, Active = 0.25, Dmg = DmgOf(b, prm), Chase = true,
            Fx = new GameEvent { Kind = "impact", R = r }, TrailT = 0,
            Follow = (hh, dt) => {
              if (hh.T <= 0.6) return; // последние 0.6 с метка фиксируется
              double sp = p.Speed * (prm.Zigzag ? 0.6 : 0.85), a = U.AngTo(hh.Shape.X, hh.Shape.Y, p.X, p.Y), d = U.Dist(hh.Shape.X, hh.Shape.Y, p.X, p.Y);
              hh.Shape.X += U.Cos(a) * Math.Min(d, sp * dt); hh.Shape.Y += U.Sin(a) * Math.Min(d, sp * dt);
              if (prm.Zigzag) { double zz = U.Sin(hh.Age * 4.2) * 120 * dt; hh.Shape.X += -U.Sin(a) * zz; hh.Shape.Y += U.Cos(a) * zz; }
              if (prm.Trail && (hh.TrailT -= dt) <= 0) {
                hh.TrailT = 0.25;
                Hz(world, b, new Hazard { Shape = Shape.Circle(hh.Shape.X, hh.Shape.Y, 16), T = 0.5, Active = 1.6, Persist = true, Tick = 0.4, TickT = 0, Dmg = DmgOf(b, prm, 0.3), Color = "purple" });
              }
            },
          });
          if (prm.OnMark != null) prm.OnMark(h, i);
        }
        b.MoveWhileBusy = true;
        return dur + 0.4;
      }
      case "dash": {
        double wind = W(b, U.Or(prm.Windup, 0.7)), w = U.Or(prm.W, b.R * 2);
        for (int i = 0; i < rep; i++) {
          world.After(i * (wind + 0.75), () => {
            if (b.Dead) return;
            var q = LeadAt(b, p, wind * 0.6); double a = U.AngTo(b.X, b.Y, q[0], q[1]);
            double len = Math.Min(320, U.Dist(b.X, b.Y, p.X, p.Y) + 80);
            Hz(world, b, new Hazard { TelegraphOnly = true, Shape = Shape.Line(b.X, b.Y, a, len, w), T = wind, Active = 0 });
            world.After(wind, () => {
              if (b.Dead) return;
              b.Dashing = true;
              double t = len / 380, trailT = 0, way = 0;
              var hitSet = new HashSet<Hero>();
              Action tick = null;
              tick = () => {
                if (b.Dead) { b.Dashing = false; return; }
                double dt = 1.0 / 60;
                bool moved = world.Nav.Move(b, U.Cos(a) * 380 * dt, U.Sin(a) * 380 * dt);
                foreach (var h in world.Heroes) if (!h.Down && !hitSet.Contains(h) && U.Dist(b.X, b.Y, h.X, h.Y) < b.R + h.R + 4 && world.DamageHero(h, DmgOf(b, prm))) hitSet.Add(h);
                way += 380 * dt;
                // prm.gaps: след дугами — через каждые ~100 px остаётся незажжённый промежуток
                if (prm.Trail && (trailT -= dt) <= 0 && !(prm.Gaps && (way % 150) > 100)) { trailT = 0.08; Hz(world, b, new Hazard { Shape = Shape.Circle(b.X, b.Y, 18), T = 0.3, Active = 2.0, Persist = true, Tick = 0.4, TickT = 0, Dmg = DmgOf(b, prm, 0.3) }); }
                t -= dt;
                if (t > 0 && moved) world.After(dt, tick, b.Tag); else b.Dashing = false;
              };
              tick();
              world.Emit("sfx", new GameEvent { Name = "dash" });
            }, b.Tag);
          }, b.Tag);
        }
        return rep * (wind + 0.75) + 0.3;
      }
      case "slam": {
        double r = U.Or(prm.R, 90), wind = W(b, U.Or(prm.Windup, 1.0));
        double a = U.AngTo(b.X, b.Y, p.X, p.Y);
        var shape = U.Truthy(prm.Arc) ? Shape.Cone(b.X, b.Y, r, a, U.Deg(prm.Arc)) : Shape.Circle(b.X, b.Y, r);
        Hz(world, b, new Hazard { Shape = shape, T = wind, Active = 0.25, Dmg = DmgOf(b, prm), Fx = new GameEvent { Kind = U.Truthy(prm.Arc) ? "slashBig" : "impact", A = a, R = r } });
        world.After(wind, () => world.Emit("shake", new GameEvent { Power = 6 }), b.Tag);
        return wind + 0.5;
      }
      case "summon": {
        int alive = world.Enemies.FindAll((e) => e.Summoned && !e.Dead).Count;
        double n = Math.Max(0, Math.Min(U.Or(prm.N, 1), 4 - alive));
        var pool = world.Level.Enemies;
        for (int i = 0; i < n; i++) {
          string type = !string.IsNullOrEmpty(prm.Type) ? prm.Type : world.Rng.Pick(pool);
          var pt = world.Nav.RandomSpawn(world.Rng, b.X, b.Y, 110, world.D.Enemies[type].R + 2, p, 70);
          if (pt == null) continue;
          var e = AI.MakeEnemy(world, type, pt[0], pt[1], new EnemyOpts { Summoned = true, HpMul = 0.7 });
          world.Enemies.Add(e);
          world.Emit("fx", new GameEvent { Kind = "portal", X = pt[0], Y = pt[1] });
        }
        world.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H - 6, VText = T("Призыв!"), Color = "#ffb36b", Small = true });
        return 1.2;
      }
      case "shockwave": {
        double count = U.Or(prm.Count, 2), delay = U.Or(prm.Delay, 0.8), speed = SP(b, U.Or(prm.Speed, 160)), width = U.Or(prm.Width, 18), maxR = (b.ArenaRoom != null ? b.ArenaRoom.R : 200) + 40, tw = W(b, 0.7);
        Hz(world, b, new Hazard { TelegraphOnly = true, Shape = Shape.Circle(b.X, b.Y, b.R + 30), T = tw, Active = 0 });
        for (int i = 0; i < count; i++) {
          world.After(tw + i * delay, () => {
            if (b.Dead) return;
            double cx = b.X, cy = b.Y;
            var hitSet = new HashSet<Hero>();
            Hz(world, b, new Hazard {
              Shape = Shape.Ring(cx, cy, 0, width), T = 0, Active = maxR / speed, Persist = true, Tick = 0.05, TickT = 0, Dmg = 0, Wave = true,
              Follow = (hh, dt) => {
                if (hh.T > 0) return;
                hh.Shape.R1 += speed * dt; hh.Shape.R2 = hh.Shape.R1 + width;
                foreach (var h in world.Heroes) if (!h.Down && !hitSet.Contains(h) && Combat.InShape(hh.Shape, h.X, h.Y, h.R * 0.5) && world.DamageHero(h, DmgOf(b, prm))) hitSet.Add(h);
              },
            });
            world.Emit("sfx", new GameEvent { Name = "heavy" });
          }, b.Tag);
        }
        return tw + count * delay + 0.5;
      }
      case "beam": {
        double arms = U.Or(prm.Arms, 1), dur = U.Or(prm.Dur, 3), wind = W(b, U.Or(prm.Windup, 1.0)), turn = U.Deg(U.Or(prm.Turn, 40) * (1 + 0.15 * b.Phase)) * (world.Rng.Chance(0.5) ? 1 : -1), len = 380;
        double a0 = U.AngTo(b.X, b.Y, p.X, p.Y);
        for (int k = 0; k < arms; k++) {
          double off = a0 + k / arms * U.TAU;
          Hz(world, b, new Hazard { TelegraphOnly = true, Shape = Shape.Line(b.X, b.Y, off, len, 26), T = wind, Active = 0 });
          world.After(wind, () => {
            if (b.Dead) return;
            Hz(world, b, new Hazard {
              Shape = Shape.Line(b.X, b.Y, off, len, 26), T = 0, Active = dur, Persist = true, Tick = 0.3, TickT = 0, Dmg = DmgOf(b, prm, 0.55), Beam = true,
              Follow = (hh, dt) => { hh.Shape.A += turn * dt; hh.Shape.X = b.X; hh.Shape.Y = b.Y; if (b.Dead) hh.Dead = true; },
            });
          }, b.Tag);
        }
        return wind + dur + 0.3;
      }
      case "lanes": {
        Body a = b.ArenaRoom;
        double ax = a != null ? a.X : b.X, ay = a != null ? a.Y : b.Y, ar = a != null ? a.R : 200;
        double count = U.Or(prm.Count, 4);
        bool horiz = world.Rng.Chance(0.5);
        double D2 = ar * 2.2, laneW = D2 / (count * 2);
        Action<int> wave = (shift) => {
          for (int i = 0; i < count; i++) {
            double o = -ar * 1.1 + laneW * (i * 2 + shift) + laneW / 2;
            double x = horiz ? ax - ar * 1.2 : ax + o, y = horiz ? ay + o : ay - ar * 1.2;
            Hz(world, b, new Hazard { Shape = Shape.Line(x, y, horiz ? 0 : Math.PI / 2, ar * 2.4, laneW), T = W(b, 1.2), Active = 0.3, Dmg = DmgOf(b, prm), Fx = new GameEvent { Kind = "roots" } });
          }
        };
        wave(0);
        world.After(W(b, 1.2) + 0.45, () => { if (!b.Dead) wave(1); }, b.Tag);
        return W(b, 1.2) * 2 + 0.8;
      }
      case "shield": {
        b.ShieldTime = U.Or(prm.Dur, 3);
        world.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H - 6, VText = T("Щит!"), Color = "#9ad1ff", Small = true });
        b.MoveWhileBusy = true;
        if (b.Strikes != null) b.Strikes.Add(world.Time + b.ShieldTime);
        world.After(b.ShieldTime, () => { if (!b.Dead) AI.FireFan(world, b, U.AngTo(b.X, b.Y, p.X, p.Y), 7, 70, SP(b, 140), DmgOf(b, prm), new FanOpts { R = 7 }); }, b.Tag);
        return b.ShieldTime + 0.4;
      }
      case "decoys": {
        double n = U.Or(prm.N, 2);
        world.Emit("fx", new GameEvent { Kind = "poof", X = b.X, Y = b.Y - b.H * 0.4, Color = "#c9b6ff" });
        var bp = ArenaPoint(world, b, b.R); b.X = bp[0]; b.Y = bp[1];
        var fakes = new List<Enemy>();
        for (int i = 0; i < n; i++) {
          var pt = ArenaPoint(world, b, b.R);
          var d = new Enemy {
            Kind = "enemy", DecoyOf = b, Type = b.Type, Def = b.Def, BossDef = b.BossDef, Name = b.Name, Sprite = b.Sprite, Tint = b.Tint, X = pt[0], Y = pt[1], R = b.R, H = b.H,
            Hp = 1, MaxHp = 1, El = b.El, Speed = b.Speed, Face = 0, Dir = "down", WalkT = 0, VulnTime = 0, ShieldTime = 0, Invuln = 0, HurtT = 0,
            ContactCd = 9, SpawnT = 0, Alpha = 0.85, LifeT = 5, Summoned = true, AtkCd = 99,
          };
          world.Enemies.Add(d); fakes.Add(d);
          world.Emit("fx", new GameEvent { Kind = "poof", X = pt[0], Y = pt[1] - b.H * 0.4, Color = "#c9b6ff" });
        }
        if (b.Strikes != null) b.Strikes.Add(world.Time + 1.1);
        world.After(1.1, () => {
          var all = new List<Enemy> { b };
          all.AddRange(fakes);
          foreach (var src in all) if (!src.Dead) AI.FireFan(world, src, U.AngTo(src.X, src.Y, p.X, p.Y), 5, 50, SP(b, 120), DmgOf(b, prm, src == b ? 1 : 0.6), new FanOpts { ProjKind = "petal", R = 7 });
        }, b.Tag);
        return 2.4;
      }
      // очередь прицельных залпов по три снаряда с упреждением
      case "volley": {
        double count = U.Or(prm.Count, 4), gap = 0.42;
        for (int i = 0; i < count; i++) {
          world.After(i * gap, () => {
            if (b.Dead) return;
            double wind = W(b, 0.4); var q = LeadAt(b, p, 0.5); double a = U.AngTo(b.X, b.Y, q[0], q[1]);
            Hz(world, b, new Hazard { TelegraphOnly = true, Shape = Shape.Line(b.X, b.Y, a, 200, 10), T = wind, Active = 0 });
            world.After(wind, () => { if (!b.Dead) AI.FireFan(world, b, a, 3, 16, SP(b, 175), DmgOf(b, prm, 0.8), new FanOpts { R = 6 }); }, b.Tag);
          }, b.Tag);
        }
        return count * gap + W(b, 0.4) + 0.3;
      }
      // «дождь»: удары падают по всей арене волной, первые — у героя
      case "rain": {
        double n = U.Or(prm.N, 12), r = U.Or(prm.R, 34), step = prm.Seq ? 0.16 : 0.09;
        for (int i0 = 0; i0 < n; i0++) {
          int i = i0;
          world.After(i * step, () => {
            if (b.Dead) return;
            double x, y;
            if (i < 3) { var q = LeadAt(b, p, 0.6); x = q[0] + (i != 0 ? (world.Rng.Next() - 0.5) * 120 : 0); y = q[1] + (i != 0 ? (world.Rng.Next() - 0.5) * 90 : 0); }
            else {
              double[] pt;
              if (b.ArenaRoom != null) pt = ArenaPoint(world, b, 6);
              else { double px = p.X + (world.Rng.Next() - 0.5) * 300; double py = p.Y + (world.Rng.Next() - 0.5) * 220; pt = new[] { px, py }; }
              x = pt[0]; y = pt[1];
            }
            Hz(world, b, new Hazard { Shape = Shape.Circle(x, y, r), T = W(b, 0.95), Active = 0.25, Dmg = DmgOf(b, prm), Fx = new GameEvent { Kind = "impact", R = r } });
            if (U.Truthy(prm.Stay)) Hz(world, b, new Hazard { Shape = Shape.Circle(x, y, r), T = W(b, 0.95), Active = prm.Stay, Persist = true, Tick = 0.5, TickT = 0.5, Dmg = DmgOf(b, prm, 0.3), Color = "purple" });
          }, b.Tag);
        }
        return n * step + W(b, 0.95) + 0.3;
      }
      // нова: два быстрых кольца со смещёнными разрывами
      case "nova": {
        double n = U.Or(prm.N, 18), wind = W(b, 0.55);
        Hz(world, b, new Hazard { TelegraphOnly = true, Shape = Shape.Circle(b.X, b.Y, b.R + 40), T = wind, Active = 0 });
        for (int j0 = 0; j0 < 2; j0++) {
          int j = j0;
          world.After(wind + j * 0.35, () => {
            if (b.Dead) return;
            double off = world.Rng.Next() * U.TAU, gap = RInt(world.Rng, 0, n - 1);
            for (int k = 0; k < n; k++) {
              if (k == gap || k == (gap + 1) % n || k == (gap + 2) % n) continue;
              AI.FireFan(world, b, off + k / n * U.TAU, 1, 0, SP(b, 125 + j * 25), DmgOf(b, prm), new FanOpts { R = 7, Life = 3.2 });
            }
            world.Emit("sfx", new GameEvent { Name = "heavy" });
          }, b.Tag);
        }
        return wind + 0.35 + 0.6;
      }
      // связка: два приёма подряд с наложением — с фазы 2
      case "combo": {
        var all = new List<BossPattern>(b.BossDef.Phases[b.Phase].Patterns);
        all.AddRange((b.BaseEl != null ? EXTRA[b.BaseEl] : null) ?? DEFAULT_EXTRA);
        var opts = all.FindAll((x) => x.Name != "summon" && x.Name != "combo" && x.Name != "shield" && x.Name != "decoys" && !(x.Prm != null && x.Prm.Sig));
        if (opts.Count < 2) return 0.5;
        var A = world.Rng.Pick(opts);
        var bl = opts.FindAll((x) => x.Name != A.Name); bl.Add(A);
        var Bp = world.Rng.Pick(bl);
        double d1 = Run(world, b, A.Name, A.Prm ?? new PatternParams());
        world.After(d1 * 0.55, () => { if (!b.Dead) Run(world, b, Bp.Name, Bp.Prm ?? new PatternParams()); }, b.Tag);
        return d1 * 0.55 + Math.Max(1.6, d1 * 0.7);
      }
    }
    return 1;
  }

  // Падающие объекты/шипы: зоны вокруг героя или по арене.
  static void Cells(World world, Enemy b, PatternParams prm, string around) {
    Body p = b.Tgt ?? world.Player;
    double count = U.Round(U.Or(prm.Count, 5) * (b.Phase >= 1 ? 1.4 : 1.2)), r = U.Or(prm.R, 34);
    for (int i = 0; i < count; i++) {
      double x, y;
      if (around == "arena" && b.ArenaRoom != null) { var pt = ArenaPoint(world, b, 6); x = pt[0]; y = pt[1]; }
      else if (i == 0) { x = p.X; y = p.Y; }
      else { double a = world.Rng.Next() * U.TAU, d = 40 + world.Rng.Next() * 100; x = p.X + U.Cos(a) * d; y = p.Y + U.Sin(a) * d; }
      Hz(world, b, new Hazard { Shape = Shape.Circle(x, y, r), T = W(b, 1.0) + i * 0.05, Active = 0.25, Dmg = DmgOf(b, prm), Fx = new GameEvent { Kind = "impact", R = r } });
      // prm.stay: отмеченная клетка ещё какое-то время опасна — на неё нельзя возвращаться
      if (U.Truthy(prm.Stay)) Hz(world, b, new Hazard { Shape = Shape.Circle(x, y, r), T = W(b, 1.0) + i * 0.05, Active = prm.Stay, Persist = true, Tick = 0.5, TickT = 0.5, Dmg = DmgOf(b, prm, 0.35), Color = "purple" });
    }
  }
}

}
