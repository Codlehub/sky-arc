// Механики конкретных боссов (часть Arena, порт раздела «механики» из src/core/arena.js).
using System;
using System.Collections.Generic;
using static SkyArc.Core.I18n;

namespace SkyArc.Core {

public static partial class Arena {
  static ArenaMod Note(string name, string key, string text) {
    return new ArenaMod { Pattern = (a, b, n, prm) => { if (n == name && prm.Sig) Hint(a, key, text); return null; } };
  }

  // 1.1 Кольцо лепестков с широким пробелом; остановившийся бутон — цель внутри кольца.
  static ArenaMod PetalRing() {
    return new ArenaMod {
      Pattern = (a, b, n, prm) => {
        if (n != "spiral" || !prm.Sig) return null;
        var w = a.World; double wind = 0.9, dur = U.Or(prm.Dur, 3), R = U.Clamp(a.R * 0.55, 90, 140), gapW = U.Deg(b.Phase != 0 ? 80 : 105), spin = U.Deg(50) * (w.Rng.Chance(0.5) ? 1 : -1);
        double cx = b.X, cy = b.Y; Body tg = b.Tgt ?? w.Player; double gapA = U.AngTo(cx, cy, tg.X, tg.Y);
        Hint(a, "bud", T("Войдите в пробел кольца и ударьте бутон, когда он замрёт"));
        Zone(a, new Hazard { TelegraphOnly = true, Shape = Shape.Ring(cx, cy, R, R + 28, gapA, gapW), T = wind, Active = 0, Color = "pink" });
        w.After(wind, () => {
          if (b.Dead) return;
          var s = Shape.Ring(cx, cy, R, R + 28, gapA, gapW);
          Zone(a, new Hazard { Shape = s, T = 0, Active = dur, Persist = true, Tick = 0.3, TickT = 0, Dmg = Dmg(a, prm, 0.7), Color = "pink", Follow = (z, dt) => { s.GapA += spin * dt; } });
          var bud = Add(a, new ArenaObj { Type = "bud", X = cx, Y = cy, R = 14, H = 26, Orbit = gapA, OrbitR = R * 0.55, Moving = true, Cx = cx, Cy = cy });
          a.Bud = bud;
          w.After(dur * 0.6, () => {
            if (bud.Gone) return;
            bud.Moving = false;
            var pt = Snap(a, bud.X, bud.Y, 10); bud.X = pt[0]; bud.Y = pt[1];
            TargetOf(a, bud, 3, (o) => { Remove(a, o); Payoff(a, hp: 0.04, vuln: 4, stun: 2); });
            w.After(dur * 0.4 + 2.5, () => { if (!bud.Gone) Remove(a, bud); }, b.Tag);
          }, b.Tag);
        }, b.Tag);
        return wind + dur + 0.3;
      },
      Update = (a, dt) => {
        var o = a.Bud;
        if (o != null && o.Moving) { o.Orbit += dt * 1.4; o.X = o.Cx + U.Cos(o.Orbit) * o.OrbitR; o.Y = o.Cy + U.Sin(o.Orbit) * o.OrbitR; }
      },
      Phase = (a) => { if (a.Bud != null && !a.Bud.Gone) Remove(a, a.Bud); },
    };
  }

  // 1.2 Шипы остаются на отмеченных клетках.
  static ArenaMod ThornMarks() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "cross" || !prm.Sig) return null;
      Hint(a, "thorn", T("Шипы остаются на отметках: уходите по диагонали и не возвращайтесь"));
      var p2 = prm.Clone(); p2.Stay = 3.5;
      return Bosses.Generic(a.World, b, "cross", p2);
    } };
  }

  // 1.4 Знамя защищает фронт; после третьего выпада босс не разворачивается — окно для обхода.
  static ArenaMod Banner() {
    return new ArenaMod {
      Setup = (a) => { a.BannerObj = Add(a, new ArenaObj { Type = "banner", X = a.Boss.X, Y = a.Boss.Y, R = 8, H = 54 }); Add(a, new ArenaObj { Type = "arc", Floor = true }); },
      Update = (a, dt) => { var b = a.Boss; var o = a.BannerObj; o.X = b.X + U.Cos(b.Face) * 30; o.Y = b.Y + U.Sin(b.Face) * 16 + 2; },
      Pattern = (a, b, n, prm) => {
        if (n != "lines" || !prm.Sig) return null;
        Hint(a, "banner", T("Знамя закрывает фронт: после третьего выпада зайдите сбоку"));
        double d = Bosses.Generic(a.World, b, n, prm);
        Guard(a, 0.2, d + U.Or(prm.Vuln, 2) + 0.3);
        a.World.After(d, () => { if (!b.Dead) b.FaceLock = true; }, b.Tag);
        return d;
      },
    };
  }

  // 1.5 Корни делят арену на дорожки, по занятым идёт вихрь; одна дорожка свободна.
  static ArenaMod RootLanes() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "lanes") return null;
      var w = a.World; double count = U.Or(prm.Count, 4); bool horiz = w.Rng.Chance(0.5); double D = a.R * 2.3, laneW = D / count, wind = 1.3, speed = 320;
      // свободной выбирается дорожка, где есть пол
      var tally = new double[(int)count];
      foreach (var p in Points(a, 10)) { double k = Math.Floor(((horiz ? p[1] - a.Cy : p[0] - a.Cx) + D / 2) / laneW); if (k >= 0 && k < count) tally[(int)k]++; }
      double top = double.NegativeInfinity;
      foreach (var v in tally) top = Math.Max(top, v);
      var ok = new List<int>();
      for (int i = 0; i < tally.Length; i++) if (tally[i] >= top * 0.5) ok.Add(i);
      int free = w.Rng.Pick(ok);
      double ang = horiz ? 0 : Math.PI / 2, ca = U.Cos(ang), sa = U.Sin(ang), dur = wind + D / speed + 0.2;
      Hint(a, "lanes", T("Корни делят арену: перейдите на свободную зелёную дорожку и бейте после вихря"));
      for (int i = 0; i < count; i++) {
        double off = -D / 2 + laneW * (i + 0.5), x = horiz ? a.Cx - D / 2 : a.Cx + off, y = horiz ? a.Cy + off : a.Cy - D / 2;
        if (i == free) { Add(a, new ArenaObj { Type = "freelane", X = x, Y = y, Floor = true, Ang = ang, Len = D, W = laneW, Ttl = dur }); continue; }
        Zone(a, new Hazard { TelegraphOnly = true, Shape = Shape.Line(x, y, ang, D, laneW * 0.94), T = wind, Active = 0 });
        var s = Shape.Circle(x, y, laneW * 0.42);
        Zone(a, new Hazard { Shape = s, T = wind, Active = D / speed, Persist = true, Tick = 0.2, TickT = 0, Dmg = Dmg(a, prm), Follow = (z, dt) => { if (z.T <= 0) { s.X += ca * speed * dt; s.Y += sa * speed * dt; } } });
      }
      if (!prm.Sig) Opening(a, dur, 2);
      return dur;
    } };
  }

  // 2.1 Облако пыльцы идёт зигзагом вокруг светящейся сердцевины и взрывается.
  static ArenaMod Pollen() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "chase" || !prm.Sig) return null;
      Hint(a, "pollen", T("Следите за сердцевиной облака: перед взрывом выйдите из него"));
      var p2 = prm.Clone(); p2.Zigzag = true;
      p2.OnMark = (h, i) => { Add(a, new ArenaObj { Type = "pollen", X = h.Shape.X, Y = h.Shape.Y, Floor = true, Zone = h, R = h.Shape.R, Ttl = h.T + 0.2 }); };
      return Bosses.Generic(a.World, b, n, p2);
    } };
  }

  // 2.2 Метка под героем; за ней ползут корни.
  static ArenaMod RootMark() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "chase" || !prm.Sig) return null;
      Hint(a, "rootmark", T("Корни ползут за меткой: уведите её подальше от босса"));
      Body p = b.Tgt ?? a.World.Player;
      Add(a, new ArenaObj { Type = "rootmark", X = p.X, Y = p.Y, Floor = true, Follow = p, R = 22, Ttl = U.Or(prm.Dur, 3) });
      return null;
    } };
  }

  sealed class IllusionCfg { public string Type, Label, Color, HintText, Done; }

  // 2.3 / 5.1 Иллюзии: настоящий оставляет след; фонарь или зеркало открывают его.
  static ArenaMod Illusion(IllusionCfg cfg) {
    return new ArenaMod {
      Setup = (a) => {
        var pt = Ring(a, 1, 0.7)[0];
        var o = Add(a, new ArenaObj { Type = cfg.Type, X = pt[0], Y = pt[1], R = 12, H = 46, Lit = 0, Cd = 0 });
        a.Reveal = o; a.TrailT = 0;
        Action arm = () => UseOf(a, o, cfg.Label, 0.6, (x) => {
          o.Lit = 5; o.Cd = 13; DropUse(a, o);
          KillDecoys(a);
          a.World.Emit("fx", new GameEvent { Kind = "nova", X = o.X, Y = o.Y - 20, R = 90, Color = cfg.Color });
          Payoff(a, vuln: 3);
          a.World.Emit("msg", new GameEvent { Text = cfg.Done });
        });
        o.Arm = arm; arm();
      },
      Update = (a, dt) => {
        var o = a.Reveal; var b = a.Boss;
        if (o == null) return;
        o.Lit = Math.Max(0, o.Lit - dt);
        if (o.Cd > 0 && (o.Cd -= dt) <= 0) o.Arm();
        if (a.World.Enemies.Exists((e) => e.DecoyOf == b && !e.Dead) && (a.TrailT -= dt) <= 0) {
          a.TrailT = 0.2;
          Add(a, new ArenaObj { Type = "truetrail", X = b.X, Y = b.Y, Floor = true, R = b.R, Ttl = 1.4, Color = cfg.Color, Ttl0 = 1.4 });
        }
      },
      Pattern = (a, b, n, prm) => {
        if (n != "decoys" || !prm.Sig) return null;
        Hint(a, "illusion", cfg.HintText);
        if (a.Reveal != null && a.Reveal.Lit > 0) {
          double d = Bosses.Generic(a.World, b, n, prm);
          KillDecoys(a);
          return d;
        }
        return null;
      },
    };
  }

  // 2.4 / 5.2 Щит с отмеченной стороны отражает удары; зайдите с другой.
  static ArenaMod SideShield(bool copy) {
    return new ArenaMod {
      Setup = (a) => { Add(a, new ArenaObj { Type = "arc", Floor = true }); },
      Update = (a, dt) => {
        var b = a.Boss; var w = a.World;
        if (a.ReflectT > 0) {
          a.ReflectT -= dt;
          if (b.Hp < a.HpLast && a.Time - U.Or(a.LastRefl, -9) > 0.4) {
            foreach (var h in w.AliveHeroes()) {
              if (!(h.Swing > 0 || h.Shot > 0)) continue;
              if (Math.Abs(U.AngDiff(b.Face, U.AngTo(b.X, b.Y, h.X, h.Y))) > 0.9) continue;
              a.LastRefl = a.Time;
              w.DamageHero(h, b.BossDef.Dmg * b.DmgMul * 0.35);
              w.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H - 6, VText = T("Отражено!"), Color = "#9ad1ff", Small = true });
              break;
            }
          }
        }
        if (copy) { var p = (b.Tgt ?? w.Player) as Hero; if (p != null) { if (p.Dash != null && p.Dash.Roll) a.LastMove = "dash"; else if (p.CastT > 0 && p.CastKind == "skill") a.LastMove = "ring"; } }
      },
      Pattern = (a, b, n, prm) => {
        if (n != "shield") return null;
        var w = a.World; double dur = U.Or(prm.Dur, 3); Body p = b.Tgt ?? w.Player;
        Hint(a, "side", T("Щит отражает удары спереди: смените сторону"));
        b.Face = U.AngTo(b.X, b.Y, p.X, p.Y);
        Guard(a, 0.12, dur + 0.1, true);
        a.ReflectT = dur;
        w.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H - 6, VText = T("Щит!"), Color = "#9ad1ff", Small = true });
        w.After(dur, () => {
          if (b.Dead) return;
          ReleaseGuard(a);
          // копия: дуэлянт повторяет последний приём героя (кувырок — выпад, навык — кольцо)
          string mv = copy ? a.LastMove : null;
          a.LastMove = null;
          if (!string.IsNullOrEmpty(mv)) { Hint(a, "copy", T("Дуэлянт повторяет ваш приём: выдержите паузу и бейте после него")); Bosses.Generic(w, b, mv, new PatternParams()); }
          else { Body t = b.Tgt ?? w.Player; AI.FireFan(w, b, U.AngTo(b.X, b.Y, t.X, t.Y), 5, 50, 140, Dmg(a, prm), new FanOpts { R = 7 }); }
        }, b.Tag);
        return dur + 0.4;
      },
    };
  }

  // 2.5 Обелиски: E включает свет, внутри него луч не бьёт.
  static ArenaMod Obelisks() {
    return new ArenaMod {
      Setup = (a) => {
        a.Obelisks = Ring(a, 3, 0.66, new RingOpts { Sep = 110 }).ConvertAll((p) => {
          var o = Add(a, new ArenaObj { Type = "obelisk", X = p[0], Y = p[1], R = 12, H = 56, Lit = 0, Safe = 68 });
          o.Arm = () => UseOf(a, o, T("Включить обелиск"), 0.5, (x) => {
            o.Lit = 13; DropUse(a, o);
            a.World.Emit("fx", new GameEvent { Kind = "sparkle", X = o.X, Y = o.Y - 40, Color = "#ffe9a8" });
            a.World.Emit("msg", new GameEvent { Text = T("Обелиск светит: в его круге луч не достанет") });
          });
          o.Arm();
          return o;
        });
      },
      Update = (a, dt) => { foreach (var o in a.Obelisks) if (o.Lit > 0 && (o.Lit -= dt) <= 0) { o.Lit = 0; o.Arm(); } },
      Pattern = (a, b, n, prm) => {
        if (n != "beam") return null;
        Hint(a, "obelisk", T("Держитесь за светом луча или включите обелиск (E)"));
        return Sweep(a, prm, new SweepOpts { Light = true, Safe = (h) => a.Obelisks.Exists((o) => o.Lit > 0 && U.Dist(h.X, h.Y, o.X, o.Y) < o.Safe) });
      },
    };
  }

  // 3.1 Клешни заряжают мокрые клетки; сухие безопасны, панцирь защищает спереди.
  static ArenaMod WetCells() {
    return new ArenaMod {
      Setup = (a) => {
        // шахматка: мокрая через одну, между ними всегда есть сухой проход
        a.Wet = Grid(a, 104, 14).FindAll((c) => (c.I + c.J) % 2 == 0).ConvertAll((c) => Add(a, new ArenaObj { Type = "wet", X = c.X, Y = c.Y, Floor = true, R = 42, Charged = 0 }));
        Add(a, new ArenaObj { Type = "arc", Floor = true });
      },
      Update = (a, dt) => { foreach (var o in a.Wet) if (o.Charged > 0) o.Charged -= dt; },
      Pattern = (a, b, n, prm) => {
        if (n != "cells" || !prm.Sig || a.Wet.Count == 0) return null;
        Hint(a, "wet", T("Мокрые клетки под разрядом: встаньте на сухое, после ударьте сзади"));
        var list = Shuffled(a.World.Rng, a.Wet);
        int cnt = (int)U.Or(prm.Count, 9);
        if (list.Count > cnt) list.RemoveRange(cnt, list.Count - cnt);
        foreach (var o in list) {
          o.Charged = 1.5;
          Zone(a, new Hazard { Shape = Shape.Circle(o.X, o.Y, o.R), T = 1.2, Active = 0.25, Dmg = Dmg(a, prm), Color = "purple", Fx = new GameEvent { Kind = "impact", R = o.R } });
        }
        Guard(a, 0.3, 1.8 + U.Or(prm.Vuln, 2) + 0.3, true);
        return 1.8;
      },
    };
  }

  // 3.2 Порыв после пикирования сдвигает героев от линии удара.
  static ArenaMod Gust() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "dash" || !prm.Sig) return null;
      Hint(a, "gust", T("Уходите поперёк тени и держитесь центра: порыв ветра сдвигает"));
      var w = a.World; double wind = U.Or(prm.Windup, 0.7), rep = U.Or(prm.Repeat, 1);
      for (int i = 0; i < rep; i++) {
        w.After(i * (wind + 0.9) + wind + 0.4, () => {
          if (b.Dead) return;
          Body p = b.Tgt ?? w.Player;
          double side = U.Or(U.Sign(-(p.X - b.X) * U.Sin(b.Face) + (p.Y - b.Y) * U.Cos(b.Face)), 1);
          double dir = b.Face + side * Math.PI / 2;
          a.Pushes.Add(new ArenaPush { Vx = U.Cos(dir) * 170, Vy = U.Sin(dir) * 170, T = 0.4 });
          w.Emit("fx", new GameEvent { Kind = "trail", X = p.X, Y = p.Y, A = dir, Len = 70, Color = "#cfe3ff" });
        }, b.Tag);
      }
      return null;
    } };
  }

  // 3.3 Вода поднимается, колесо катается перед клапаном; клапан сливает воду и открывает двигатель.
  static void PumpStop(ArenaState a) {
    if (a.Water == null) return;
    a.Water = null;
    DropUse(a, a.Valve);
    if (a.WheelZone != null) a.WheelZone.Dead = true;
    if (a.Wheel != null) { Remove(a, a.Wheel); a.Wheel = null; }
  }
  static ArenaMod Pump() {
    return new ArenaMod {
      Setup = (a) => {
        var pts = Ring(a, 2, 0.7, new RingOpts { Sep = 140 });
        a.Valve = Add(a, new ArenaObj { Type = "valve", X = pts[0][0], Y = pts[0][1], R = 14, H = 24, Dry = 60 });
        var e = pts.Count > 1 ? pts[1] : Snap(a, a.Cx, a.Cy);
        a.Engine = Add(a, new ArenaObj { Type = "engine", X = e[0], Y = e[1], R = 18, H = 36, Open = 0 });
      },
      Update = (a, dt) => {
        var w = a.World; var b = a.Boss; var E = a.Engine;
        if (E.Open > 0 && (E.Open -= dt) <= 0) { E.Open = 0; DropTarget(a, E); }
        var W = a.Water;
        if (W == null) return;
        W.T += dt; W.Level = Math.Min(1, W.T / 4.5);
        if (W.T >= W.Dur) { PumpStop(a); return; }
        if (W.Level >= 0.6 && (W.Tick -= dt) <= 0) {
          W.Tick = 0.6;
          foreach (var h in w.AliveHeroes()) if (U.Dist(h.X, h.Y, a.Valve.X, a.Valve.Y) > a.Valve.Dry) w.DamageHero(h, b.BossDef.Dmg * b.DmgMul * 0.2);
        }
      },
      Pattern = (a, b, n, prm) => {
        if (n != "lanes" || !prm.Sig || a.Water != null) return null;
        var w = a.World; var V = a.Valve; double dur = 9.5;
        a.Water = new WaterState { T = 0, Dur = dur, Level = 0, Tick = 0 };
        Hint(a, "pump", T("Вода поднимается! Проскочите колесо, откройте клапан (E) и бейте двигатель"));
        UseOf(a, V, T("Открыть клапан"), 0.8, (x) => {
          PumpStop(a);
          a.Engine.Open = 9;
          TargetOf(a, a.Engine, 5, (y) => { a.Engine.Open = 0; Payoff(a, hp: 0.05, vuln: 5, stun: 3); });
          w.Emit("msg", new GameEvent { Text = T("Клапан открыт: двигатель без защиты!") });
          w.Emit("sfx", new GameEvent { Name = "unlock" });
        });
        // колесо катается по хорде перед клапаном: путь надо проскочить, но он не перекрыт навсегда
        double ang = U.AngTo(a.Cx, a.Cy, V.X, V.Y) + Math.PI / 2, ca = U.Cos(ang), sa = U.Sin(ang), mx = V.X + (a.Cx - V.X) * 0.3, my = V.Y + (a.Cy - V.Y) * 0.3;
        double lo = 0, hi = 0;
        var reg = a.Room.Reg; var nav = w.Nav;
        while (lo < a.R && nav.InRegion(reg, mx - ca * (lo + 20), my - sa * (lo + 20))) lo += 20;
        while (hi < a.R && nav.InRegion(reg, mx + ca * (hi + 20), my + sa * (hi + 20))) hi += 20;
        double span = lo + hi + 1;
        var s = Shape.Circle(mx, my, 30);
        var wheel = Add(a, new ArenaObj { Type = "wheel", X = mx, Y = my, R = 26, H = 44 });
        a.Wheel = wheel;
        double t = 0;
        a.WheelZone = Zone(a, new Hazard { Shape = s, T = 0, Active = dur, Persist = true, Tick = 0.4, TickT = 0, Dmg = Dmg(a, prm, 0.6), Follow = (z, dt) => {
          t += dt;
          double u = (U.Sin(t * 1.4) + 1) / 2, along = -lo + span * u;
          s.X = mx + ca * along; s.Y = my + sa * along; wheel.X = s.X; wheel.Y = s.Y;
        } });
        return 3.4;
      },
      Phase = (a) => { PumpStop(a); if (U.Truthy(a.Engine.Open)) { a.Engine.Open = 0; DropTarget(a, a.Engine); } },
    };
  }

  // 3.4 Четыре пилона рождают сеть молний; разбитый пилон выключает свои линии.
  static ArenaMod Pylons() {
    return new ArenaMod {
      Setup = (a) => {
        a.Pylons = Ring(a, 4, 0.72, new RingOpts { A0 = Math.PI / 4, Sep = 130 }).ConvertAll((p) => {
          var o = Add(a, new ArenaObj { Type = "pylon", X = p[0], Y = p[1], R = 12, H = 46, On = true, Off = 0 });
          o.Arm = () => TargetOf(a, o, 3, (x) => {
            o.On = false; o.Off = 16;
            a.World.Emit("fx", new GameEvent { Kind = "bolt", X1 = o.X, Y1 = o.Y - 46, X2 = o.X, Y2 = o.Y });
            if (a.Pylons.TrueForAll((q) => !q.On)) { a.Boss.ShieldTime = 0; Payoff(a, hp: 0.04, vuln: 5, stun: 2); a.World.Emit("msg", new GameEvent { Text = T("Сеть разорвана!") }); }
          });
          o.Arm();
          return o;
        });
      },
      Update = (a, dt) => { foreach (var o in a.Pylons) if (!o.On && (o.Off -= dt) <= 0) { o.On = true; o.Arm(); } },
      Pattern = (a, b, n, prm) => {
        if (n != "cross" || !prm.Sig) return null;
        var live = a.Pylons.FindAll((o) => o.On);
        if (live.Count < 2) return null;   // сеть не собирается — обычный удар
        var w = a.World; double rep = U.Or(prm.Repeat, 1), wind = 1.2, act = 0.7, step = 2.3;
        Hint(a, "pylon", T("Пилоны питают сеть молний: разбейте их по очереди"));
        Action net = () => {
          for (int i = 0; i < live.Count; i++) for (int j = i + 1; j < live.Count; j++) {
            if (!live[i].On || !live[j].On) continue;
            var A = live[i]; var C2 = live[j];
            double len = U.Dist(A.X, A.Y, C2.X, C2.Y), ang = U.AngTo(A.X, A.Y, C2.X, C2.Y);
            Zone(a, new Hazard { Shape = Shape.Line(A.X, A.Y, ang, len, 18), T = wind, Active = act, Persist = true, Tick = 0.3, TickT = 0, Dmg = Dmg(a, prm, 0.7), Color = "purple", Fx = new GameEvent { Kind = "bolt", X1 = A.X, Y1 = A.Y - 30, X2 = C2.X, Y2 = C2.Y - 30 } });
          }
        };
        double dur = wind + act + (rep - 1) * step + 0.3;
        b.ShieldTime = dur;                     // пока сеть цела, босс под щитом; щит истекает сам
        for (int i = 0; i < rep; i++) { if (i == 0) net(); else w.After(i * step, () => { if (!b.Dead) net(); }, b.Tag); }
        return dur;
      },
    };
  }

  sealed class CoverMark { public Shape S; public Hero H; }

  // 3.5 Цепная молния: метки на двух героях, укрытие принимает удар и ломается.
  static ArenaMod Covers() {
    return new ArenaMod {
      Setup = (a) => { a.Covers = Ring(a, 4, 0.5, new RingOpts { Sep = 110 }).ConvertAll((p) => Add(a, new ArenaObj { Type = "cover", X = p[0], Y = p[1], R = 15, H = 28, Hp = 2, MaxHp = 2, Regrow = 0 })); },
      Update = (a, dt) => {
        foreach (var c in a.Covers) if (c.Hp <= 0 && (c.Regrow -= dt) <= 0) { c.Hp = c.MaxHp; a.World.Emit("fx", new GameEvent { Kind = "poof", X = c.X, Y = c.Y - 14, Color = "#c9e4ff" }); }
      },
      Pattern = (a, b, n, prm) => {
        if (n != "chase" || !prm.Sig) return null;
        var w = a.World;
        var heroes = w.AliveHeroes();
        int take = (int)Math.Max(1, Math.Min(2, U.Or(prm.Count, 2)));
        if (heroes.Count > take) heroes.RemoveRange(take, heroes.Count - take);
        double dur = U.Or(prm.Dur, 2.8), r = U.Or(prm.R, 44);
        Hint(a, "storm", heroes.Count > 1 ? T("Молния метит двоих: разойдитесь и встаньте за укрытия") : T("Молния летит от Адмирала: встаньте за укрытие (выдержит два удара)"));
        b.MoveWhileBusy = false;
        var marks = new List<CoverMark>();
        foreach (var h in heroes) {
          var s = Shape.Circle(h.X, h.Y, r);
          var m = new CoverMark { S = s, H = h };
          marks.Add(m);
          var line = Shape.Line(b.X, b.Y, 0, 10, 10);
          Zone(a, new Hazard { TelegraphOnly = true, Shape = line, T = dur, Active = 0, Follow = (z, dt) => { line.A = U.AngTo(b.X, b.Y, s.X, s.Y); line.Len = U.Dist(b.X, b.Y, s.X, s.Y); line.X = b.X; line.Y = b.Y; } });
          Zone(a, new Hazard {
            Shape = s, T = dur, Active = 0.15, Dmg = 0, Chase = true,
            Follow = (z, dt) => { if (z.T > 0.6) { s.X = h.X; s.Y = h.Y; } },
            OnFire = (z) => {
              w.Emit("fx", new GameEvent { Kind = "bolt", X1 = b.X, Y1 = b.Y - b.H * 0.6, X2 = s.X, Y2 = s.Y });
              var c = CoverOn(a, a.Covers, b.X, b.Y, s.X, s.Y);
              if (c != null) {
                c.Hp--; c.Flash = 0.2;
                w.Emit("fx", new GameEvent { Kind = "spark", X = c.X, Y = c.Y - 14, Color = "#fff59a" });
                if (c.Hp <= 0) { c.Regrow = 16; w.Emit("fx", new GameEvent { Kind = "poof", X = c.X, Y = c.Y - 14, Color = "#c9e4ff" }); Hint(a, "coverbreak", T("Укрытие разрушено — перейдите к другому")); }
              } else foreach (var g in w.AliveHeroes()) if (Combat.InShape(s, g.X, g.Y, g.R * 0.6)) w.DamageHero(g, Dmg(a, prm), z);
            },
          });
        }
        if (marks.Count > 1) w.After(dur, () => {
          if (b.Dead) return;
          var m1 = marks[0]; var m2 = marks[1];
          if (U.Dist(m1.S.X, m1.S.Y, m2.S.X, m2.S.Y) > 160) return;
          w.Emit("fx", new GameEvent { Kind = "bolt", X1 = m1.S.X, Y1 = m1.S.Y - 20, X2 = m2.S.X, Y2 = m2.S.Y - 20 });
          foreach (var m in marks) if (!m.H.Down) w.DamageHero(m.H, Dmg(a, prm, 0.7));
        }, b.Tag);
        return dur + 0.4;
      },
    };
  }

  // 4.1 Дуги горящего следа с незажжёнными промежутками.
  static ArenaMod AshGaps() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "dash" || !prm.Sig || !prm.Trail) return null;
      Hint(a, "gaps", T("Пересекайте след там, где он не горит"));
      var p2 = prm.Clone(); p2.Gaps = true;
      return Bosses.Generic(a.World, b, n, p2);
    } };
  }

  // 4.2 Конвейер уносит героя под молоты; наковальня питает их.
  static bool InBelt(ArenaState a, Body h) {
    var o = a.Belt; double ca = U.Cos(o.Ang), sa = U.Sin(o.Ang);
    return Combat.InShape(Shape.Line(o.X - ca * o.Len / 2, o.Y - sa * o.Len / 2, o.Ang, o.Len, o.W), h.X, h.Y, 0);
  }
  static ArenaMod Forge() {
    return new ArenaMod {
      Setup = (a) => {
        double ang = a.World.Rng.Next() * U.TAU; var nav = a.World.Nav; var reg = a.Room.Reg;
        // лента через весь пол: от центра в обе стороны, пока идёт пол
        double lo = 0, hi = 0;
        double ca = U.Cos(ang), sa = U.Sin(ang);
        while (lo < a.R * 1.4 && nav.InRegion(reg, a.Cx - ca * (lo + 16), a.Cy - sa * (lo + 16))) lo += 16;
        while (hi < a.R * 1.4 && nav.InRegion(reg, a.Cx + ca * (hi + 16), a.Cy + sa * (hi + 16))) hi += 16;
        double len = Math.Max(180, lo + hi);
        a.Belt = Add(a, new ArenaObj { Type = "belt", X = a.Cx + ca * (hi - lo) / 2, Y = a.Cy + sa * (hi - lo) / 2, Floor = true, Ang = ang, Len = len, W = 92, On = true, Off = 0, Speed = 62 });
        var pt = Ring(a, 1, 0.74, new RingOpts { A0 = ang + Math.PI / 2 })[0];
        var o = a.Anvil = Add(a, new ArenaObj { Type = "anvil", X = pt[0], Y = pt[1], R = 14, H = 26, On = true });
        o.Arm = () => TargetOf(a, o, 4, (x) => {
          o.On = false; a.Belt.On = false; a.Belt.Off = 14;
          a.World.Emit("msg", new GameEvent { Text = T("Наковальня отключена: конвейер встал") });
          Payoff(a, hp: 0.03, vuln: 4);
        });
        o.Arm();
      },
      Update = (a, dt) => {
        var o = a.Belt; var w = a.World;
        if (!o.On) { if ((o.Off -= dt) <= 0) { o.On = true; a.Anvil.On = true; a.Anvil.Arm(); } return; }
        foreach (var h in w.AliveHeroes()) if (h.Dash == null && InBelt(a, h)) w.Nav.Move(h, U.Cos(o.Ang) * o.Speed * dt, U.Sin(o.Ang) * o.Speed * dt);
      },
      Pattern = (a, b, n, prm) => {
        if (n != "cells" || !prm.Sig) return null;
        var w = a.World; var o = a.Belt;
        double count = o.On ? U.Or(prm.Count, 3) : Math.Ceiling(U.Or(prm.Count, 3) / 2), r = Math.Min(U.Or(prm.R, 64), 56);
        Hint(a, "forge", T("Идите против ленты — молот бьёт по ходу движения. Разбейте наковальню, чтобы остановить её"));
        for (int i = 0; i < count; i++) {
          w.After(i * 0.7, () => {
            if (b.Dead) return;
            Body p = b.Tgt ?? w.Player;
            double x = p.X, y = p.Y;
            if (o.On && InBelt(a, p)) { x += U.Cos(o.Ang) * o.Speed * 1.2; y += U.Sin(o.Ang) * o.Speed * 1.2; }   // по ходу ленты
            Add(a, new ArenaObj { Type = "hammer", X = x, Y = y, R = r, H = 40, Ttl = 1.0, Ttl0 = 1.0 });
            Zone(a, new Hazard { Shape = Shape.Circle(x, y, r), T = 1.0, Active = 0.25, Dmg = Dmg(a, prm), Fx = new GameEvent { Kind = "impact", R = r } });
          }, b.Tag);
        }
        return count * 0.7 + 1.2;
      },
    };
  }

  // 4.3 Руны по очереди проклинают сектора; выделенную активную руну можно разбить.
  static void RuneOff(ArenaState a, ArenaObj r) { r.Active = false; DropTarget(a, r); if (r.Zone != null) { r.Zone.Dead = true; r.Zone = null; } }
  static ArenaMod Runes() {
    return new ArenaMod {
      Setup = (a) => {
        var pts = Ring(a, 4, 0.6, new RingOpts { A0 = Math.PI / 4, Sep = 130 });
        a.Runes = new List<ArenaObj>();
        for (int i = 0; i < pts.Count; i++) a.Runes.Add(Add(a, new ArenaObj { Type = "rune", X = pts[i][0], Y = pts[i][1], R = 12, H = 26, On = true, Active = false, Regrow = 0, Idx = i }));
        a.RuneNext = 0;
      },
      Update = (a, dt) => { foreach (var r in a.Runes) if (!r.On && (r.Regrow -= dt) <= 0) r.On = true; },
      Phase = (a) => { foreach (var r in a.Runes) RuneOff(a, r); },
      Pattern = (a, b, n, prm) => {
        if (n != "cross" || !prm.Sig) return null;
        if (!a.Runes.Exists((r) => r.On)) return null;   // все разбиты — обычная атака
        var w = a.World; int count = b.Phase != 0 ? 3 : 2; double step = 3.0, tel = 1.1, act = 1.7;
        Hint(a, "rune", T("Руна проклинает свой сектор: разбейте горящую руну или уйдите в другой"));
        double R = a.R * 1.7;
        for (int i = 0; i < count; i++) {
          w.After(i * step, () => {
            if (b.Dead) return;
            var list = a.Runes.FindAll((x) => x.On);
            int at = a.RuneNext % Math.Max(1, list.Count);
            var r = at < list.Count ? list[at] : null;
            a.RuneNext++;
            if (r == null) return;
            double ang = U.AngTo(a.Cx, a.Cy, r.X, r.Y);
            r.Active = true;
            r.Zone = Zone(a, new Hazard { Shape = Shape.Cone(a.Cx, a.Cy, R, ang, U.Deg(92)), T = tel, Active = act, Persist = true, Tick = 0.35, TickT = 0, Dmg = Dmg(a, prm, 0.6), Color = "purple" });
            TargetOf(a, r, 3, (x) => { r.On = false; r.Regrow = 18; RuneOff(a, r); Payoff(a, hp: 0.03, vuln: 3); w.Emit("fx", new GameEvent { Kind = "poof", X = r.X, Y = r.Y - 12, Color = "#c9b6ff" }); });
            w.After(tel + act, () => { if (r.Active) RuneOff(a, r); }, b.Tag);
          }, b.Tag);
        }
        return count * step + 0.3;
      },
    };
  }

  // 4.4 Лава с двух сторон, островок; вентиль остужает одну сторону.
  static void LavaStop(ArenaState a) { if (a.Lava == null) return; a.Lava = null; DropUse(a, a.Vent); }
  static ArenaMod LavaCanal() {
    return new ArenaMod {
      Setup = (a) => {
        var c = Ring(a, 1, 0.3, new RingOpts { Clear = 26 })[0];
        a.Island = Add(a, new ArenaObj { Type = "island", X = c[0], Y = c[1], Floor = true, R = 54 });
        var v = Ring(a, 1, 0.74)[0];
        a.Vent = Add(a, new ArenaObj { Type = "vent", X = v[0], Y = v[1], R = 14, H = 28 });
      },
      Phase = (a) => { LavaStop(a); },
      Update = (a, dt) => {
        var L = a.Lava; var w = a.World; var b = a.Boss;
        if (L == null) return;
        L.T += dt;
        if (L.T >= L.TEnd + L.Hold) { LavaStop(a); return; }
        if ((L.Tick -= dt) <= 0) {
          L.Tick = 0.4;
          foreach (var h in w.AliveHeroes()) {
            if (U.Dist(h.X, h.Y, a.Island.X, a.Island.Y) <= a.Island.R) continue;
            if (Combat.InShape(L.A, h.X, h.Y, h.R * 0.5) || Combat.InShape(L.B, h.X, h.Y, h.R * 0.5)) w.DamageHero(h, b.BossDef.Dmg * b.DmgMul * 0.45);
          }
        }
      },
      Pattern = (a, b, n, prm) => {
        if (n != "lanes" || !prm.Sig || a.Lava != null) return null;
        var w = a.World; var I = a.Island;
        double ang = w.Rng.Next() * U.TAU, ca = U.Cos(ang), sa = U.Sin(ang), LEN = a.R * 1.9, Tt = 5.5, hold = 2.0;
        Hint(a, "lava", T("Лава идёт с двух сторон: бегите на островок или охладите канал вентилем (E)"));
        var L = a.Lava = new LavaState { T = 0, TEnd = Tt, Hold = hold, Tick = 0, Cooled = false,
          A = Shape.Line(I.X - ca * LEN, I.Y - sa * LEN, ang, 0, LEN * 2),
          B = Shape.Line(I.X + ca * LEN, I.Y + sa * LEN, ang + Math.PI, 0, LEN * 2) };
        Zone(a, new Hazard { Shape = L.A, T = 0, Active = Tt + hold, Persist = true, Tick = 9, TickT = 9, Dmg = 0, Follow = (z, dt) => { L.A.Len = LEN * Math.Min(1, L.T / Tt); } });
        Zone(a, new Hazard { Shape = L.B, T = 0, Active = Tt + hold, Persist = true, Tick = 9, TickT = 9, Dmg = 0, Follow = (z, dt) => { L.B.Len = L.Cooled ? Math.Max(0, L.B.Len - 300 * dt) : LEN * Math.Min(1, L.T / Tt); } });
        UseOf(a, a.Vent, T("Охладить канал"), 0.8, (x) => { L.Cooled = true; DropUse(a, a.Vent); w.Emit("msg", new GameEvent { Text = T("Канал остыл: лава отступает с одной стороны") }); w.Emit("fx", new GameEvent { Kind = "nova", X = a.Vent.X, Y = a.Vent.Y, R = 80, Color = "#9fe3ff" }); });
        return 3.4;
      },
    };
  }

  // 4.5 Печати закрывают сектора по порядку, затем сектора горят в том же порядке; один сектор свободен.
  static ArenaMod SealSectors() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "cells" || !prm.Sig) return null;
      var w = a.World; const int N = 6; double secW = U.TAU / N, bas = w.Rng.Next() * U.TAU;
      var order = Shuffled(w.Rng, new List<int> { 0, 1, 2, 3, 4, 5 });
      int count = (int)Math.Min(U.Or(prm.Count, 4), N - 1);
      var seq = order.GetRange(0, count);
      int free = order[N - 1];
      double R = a.R * 1.7, step = 0.55, memo = 1.0, burn = 0.75;
      Hint(a, "seals", T("Запомните порядок печатей: сектора сгорят так же, один останется свободным"));
      Func<int, double> angOf = (k) => bas + k * secW;
      double T0 = count * step + memo;
      Add(a, new ArenaObj { Type = "sector", X = a.Cx, Y = a.Cy, Floor = true, Ang = angOf(free), W = secW, SectorR = R, Free = true, Ttl = T0 + count * burn + 0.5 });
      for (int i0 = 0; i0 < seq.Count; i0++) {
        int i = i0, k = seq[i0];
        w.After(i * step, () => { if (!b.Dead) Add(a, new ArenaObj { Type = "sector", X = a.Cx, Y = a.Cy, Floor = true, Ang = angOf(k), W = secW, SectorR = R, Order = i + 1, Ttl = T0 - i * step }); }, b.Tag);
        w.After(T0 + i * burn, () => {
          if (b.Dead) return;
          Zone(a, new Hazard { Shape = Shape.Cone(a.Cx, a.Cy, R, angOf(k), secW), T = burn, Active = 0.3, Dmg = Dmg(a, prm), Fx = new GameEvent { Kind = "nova", R = 60, Color = "#ff9a4a" } });
        }, b.Tag);
      }
      return T0 + count * burn + burn + 0.4;
    } };
  }

  sealed class ColumnsCfg { public int Interrupt = 0; public int N; }

  // 5.3 Луч виверна рушит колонны; за целой колонной он не достаёт, заряд сбивается ударами.
  static ArenaMod Columns(ColumnsCfg cfg = null) {
    cfg = cfg ?? new ColumnsCfg();
    int need = cfg.Interrupt != 0 ? cfg.Interrupt : 3;
    return new ArenaMod {
      Setup = (a) => { a.Cols = Ring(a, cfg.N != 0 ? cfg.N : 4, 0.58, new RingOpts { Sep = 110 }).ConvertAll((p) => Add(a, new ArenaObj { Type = "column", X = p[0], Y = p[1], R = 14, H = 62, Hp = 1.3, MaxHp = 1.3, Regrow = 0 })); },
      Update = (a, dt) => {
        var b = a.Boss;
        foreach (var c in a.Cols) if (c.Hp <= 0 && (c.Regrow -= dt) <= 0) c.Hp = c.MaxHp;
        var ch = a.Charge;
        if (ch != null && ch.Left > 0) {
          ch.Left -= dt;
          if (b.Hp < a.HpLast && ++ch.Hits >= need) {
            ch.Left = 0; ch.Cancelled = true;
            foreach (var tel in ch.Tels) tel.Dead = true;
            b.Busy = 0.3;
            a.World.Emit("dmg", new GameEvent { X = b.X, Y = b.Y - b.H - 8, VText = T("Заряд сорван!"), Color = "#7dff7a" });
            Payoff(a, vuln: 3);
          }
        }
      },
      Pattern = (a, b, n, prm) => {
        if (n != "beam" || !prm.Sig) return null;
        Hint(a, "column", T("Спрячьтесь за целой колонной или сорвите заряд ударами"));
        var ch = a.Charge = new ChargeState { Left = U.Or(prm.Windup, 1.3), Hits = 0, Cancelled = false };
        return Sweep(a, prm, new SweepOpts {
          OnCharge = (tel) => ch.Tels.Add(tel), Cancel = () => ch.Cancelled,
          Block = (s, dt) => {
            double ca = U.Cos(s.A), sa = U.Sin(s.A);
            double len = 380; ArenaObj hit = null;
            foreach (var c in a.Cols) {
              if (c.Hp <= 0) continue;
              double along = (c.X - s.X) * ca + (c.Y - s.Y) * sa, across = Math.Abs(-(c.X - s.X) * sa + (c.Y - s.Y) * ca);
              if (along > 0 && along < len && across < c.R + 6) { len = along; hit = c; }
            }
            if (hit != null) { hit.Flash = 0.1; if ((hit.Hp -= dt) <= 0) { hit.Regrow = 18; a.World.Emit("fx", new GameEvent { Kind = "poof", X = hit.X, Y = hit.Y - 30, Color = "#d9c9a8" }); } }
            return len;
          },
        });
      },
    };
  }

  // Щит с ядром: ядро разбивается обычными ударами, щит и так истечёт сам (ни одна защита не вечна).
  static ArenaObj ShieldCore(ArenaState a, double dur, double hits) {
    var b = a.Boss; var pt = Ring(a, 1, 0.45, new RingOpts { Sep = 90 })[0];
    b.ShieldTime = Math.Max(b.ShieldTime, dur);
    var o = Add(a, new ArenaObj { Type = "core", X = pt[0], Y = pt[1], R = 12, H = 34, Ttl = dur });
    TargetOf(a, o, hits, (x) => { b.ShieldTime = 0; Remove(a, o); Payoff(a, hp: 0.03, vuln: 4); });
    Hint(a, "core", T("Разбейте ядро щита — и босс снова уязвим"));
    return o;
  }

  // 5.4 Приговор бьёт по клеткам волной от героя; затем щит с ядром.
  static ArenaMod Judge() {
    return new ArenaMod {
      Setup = (a) => { a.Cells = Grid(a, 88, 12); },
      Pattern = (a, b, n, prm) => {
        if (n != "cells" || !prm.Sig || a.Cells.Count == 0) return null;
        var w = a.World; Body p = b.Tgt ?? w.Player; double wind = 1.0, step = 0.3;
        Hint(a, "judge", T("Приговор бьёт по порядку: уходите на уже отстрелявшие клетки"));
        var list = U.StableSort(new List<GridCell>(a.Cells), (m, q) => U.Cmp(U.Dist2(m.X, m.Y, p.X, p.Y), U.Dist2(q.X, q.Y, p.X, p.Y)));
        int cnt = (int)U.Or(prm.Count, 6) + 3;
        if (list.Count > cnt) list.RemoveRange(cnt, list.Count - cnt);
        for (int i = 0; i < list.Count; i++) {
          var c = list[i];
          Add(a, new ArenaObj { Type = "judge", X = c.X, Y = c.Y, Floor = true, R = 40, Order = i + 1, Ttl = wind + i * step, Ttl0 = wind + i * step });
          Zone(a, new Hazard { Shape = Shape.Circle(c.X, c.Y, 40), T = wind + i * step, Active = 0.2, Dmg = Dmg(a, prm), Color = "pink", Fx = new GameEvent { Kind = "impact", R = 40 } });
        }
        double d = wind + list.Count * step + 0.4, vuln = U.Or(prm.Vuln, 2);
        w.After(d + vuln, () => { if (!b.Dead) ShieldCore(a, 5.5, 4); }, b.Tag);
        return d;
      },
    };
  }

  // 5.5: по фазам — корона меняет цвет и ответ: зеркало, колонны, ядро щита, руна.
  static ArenaMod AngelShield() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "shield") return null;
      double dur = 4.5;
      var p2 = prm.Clone(); p2.Dur = dur;
      double d = Bosses.Generic(a.World, b, n, p2);
      ShieldCore(a, dur, 4);
      return d;
    } };
  }
  static ArenaMod DemonRune() {
    return new ArenaMod { Pattern = (a, b, n, prm) => {
      if (n != "chase" || !prm.Sig) return null;
      var w = a.World; double d = Bosses.Generic(w, b, n, prm); var pt = Ring(a, 1, 0.45, new RingOpts { Sep = 90 })[0];
      Hint(a, "demon", T("Разбейте руну, и метки погаснут"));
      var r = Add(a, new ArenaObj { Type = "rune", X = pt[0], Y = pt[1], R = 12, H = 26, On = true, Active = true, Ttl = d });
      TargetOf(a, r, 3, (x) => {
        foreach (var z in w.Hazards) if (z.Boss == b && z.Chase) z.Dead = true;
        Remove(a, r);
        Payoff(a, hp: 0.03, vuln: 3);
      });
      return d;
    } };
  }

  sealed class AstralStage { public string Sfx, Text; public Func<ArenaMod> Make; }

  static ArenaMod Astral() {
    var STAGES = new[] {
      new AstralStage { Sfx = "portal", Text = T("Корона фей: настоящую покажет зеркало"), Make = () => Illusion(new IllusionCfg { Type = "mirror", Label = T("Посмотреть в зеркало"), Color = "#d9b6ff", HintText = T("Настоящий оставляет искристый след; зеркало (E) покажет его"), Done = T("Зеркало показало настоящего!") }) },
      new AstralStage { Sfx = "heavy", Text = T("Корона драконов: укрывайтесь за колоннами"), Make = () => Columns(new ColumnsCfg { N = 3 }) },
      new AstralStage { Sfx = "rare", Text = T("Корона ангелов: разбейте ядро щита"), Make = () => AngelShield() },
      new AstralStage { Sfx = "hurt", Text = T("Корона демонов: разбейте руну, чтобы снять метки"), Make = () => DemonRune() },
    };
    ArenaMod cur = null;
    var objs = new List<ArenaObj>();
    Action<ArenaState> enter = (a) => {
      foreach (var o in objs) Remove(a, o);
      a.Objects = a.Objects.FindAll((o) => !o.Gone);
      int before = a.Objects.Count;
      var st = STAGES[Math.Min(a.Boss.Phase, STAGES.Length - 1)];
      cur = st.Make();
      if (cur.Setup != null) cur.Setup(a);
      objs = a.Objects.GetRange(before, a.Objects.Count - before);
      a.World.Emit("msg", new GameEvent { Text = st.Text });
      a.World.Emit("sfx", new GameEvent { Name = st.Sfx });
    };
    return new ArenaMod {
      Setup = (a) => { a.Crown = Add(a, new ArenaObj { Type = "crown", X = a.Boss.X, Y = a.Boss.Y, Follow = a.Boss }); enter(a); },
      Update = (a, dt) => { if (cur != null && cur.Update != null) cur.Update(a, dt); },
      Pattern = (a, b, n, prm) => cur != null && cur.Pattern != null ? cur.Pattern(a, b, n, prm) : null,
      Phase = (a) => { if (cur != null && cur.Phase != null) cur.Phase(a); enter(a); },
    };
  }

  // Какая механика у какого босса. Фабрики, потому что у механик есть замыкания на состояние.
  // SA.Arena.RECIPES[type]() (экспорт arena.js); у босса без своей механики — пустой список (в JS attach: rec ? rec() : [])
  public static List<ArenaMod> Recipe(string type) {
    ArenaMod m;
    switch (type) {
      case "garden_elder": m = PetalRing(); break;
      case "thorn_queen": m = ThornMarks(); break;
      case "spring_keeper": m = Note("shockwave", "waves", T("Кольца идут одно за другим: перепрыгните первое и дождитесь второго")); break;
      case "wood_captain": m = Banner(); break;
      case "gate_guardian": m = RootLanes(); break;
      case "moth_mother": m = Pollen(); break;
      case "root_lord": m = RootMark(); break;
      case "fog_warden": m = Illusion(new IllusionCfg { Type = "lantern", Label = T("Зажечь фонарь"), Color = "#ffe08a", HintText = T("Настоящий Страж оставляет тень; фонарь (E) покажет его"), Done = T("Фонарь рассеял иллюзии!") }); break;
      case "moonstone_knight": m = SideShield(false); break;
      case "eclipse_queen": m = Obelisks(); break;
      case "shell_crab": m = WetCells(); break;
      case "thunder_harpy": m = Gust(); break;
      case "pump_giant": m = Pump(); break;
      case "glass_thunder": m = Pylons(); break;
      case "storm_admiral": m = Covers(); break;
      case "ash_beast": m = AshGaps(); break;
      case "chain_smith": m = Forge(); break;
      case "seal_master": m = Runes(); break;
      case "lava_mother": m = LavaCanal(); break;
      case "ash_regent": m = SealSectors(); break;
      case "illusion_lady": m = Illusion(new IllusionCfg { Type = "mirror", Label = T("Активировать зеркало"), Color = "#d9b6ff", HintText = T("Настоящая оставляет искристый след; зеркало (E) покажет её"), Done = T("Зеркало показало настоящую!") }); break;
      case "mirror_duelist": m = SideShield(true); break;
      case "ancient_wyvern": m = Columns(); break;
      case "rift_judge": m = Judge(); break;
      case "astral_lord": m = Astral(); break;
      default: return new List<ArenaMod>();
    }
    return new List<ArenaMod> { m };
  }
}

}
