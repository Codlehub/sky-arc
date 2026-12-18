// Существа и объекты (часть порта src/render/renderer.js): сортировка по глубине, герои, всадники, враги, NPC, кристалл,
// алтарь, станции, ворота, постаменты, сундуки, порталы, бомбы, подписи, кольцо цели, подсказка задания в хабе.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SkyArc.Core;
using SkyArc.Gfx;
using static SkyArc.Core.I18n;

namespace SkyArc.Render {

public sealed partial class Renderer {
  // Подсветка автомата после покупки (в JS окно покупки пишет st.pop = 1 прямо в станцию; у Npc ядра такого поля нет).
  static readonly ConditionalWeakTable<Npc, StrongBox<double>> pops = new ConditionalWeakTable<Npc, StrongBox<double>>();
  public static void SetPop(Npc s, double v) { pops.GetOrCreateValue(s).Value = v; }
  public static double GetPop(Npc s) { StrongBox<double> b; return pops.TryGetValue(s, out b) ? b.Value : 0; }

  // Элемент списка отрисовки: объект и его вид (e.kind) — у копий (приманка, турель, бомба) вид задаёт рендер.
  // Запись списка отрисовки — структура в переиспользуемом списке: без выделений памяти каждый кадр (сборщик мусора на телефоне).
  struct Ent { public object O; public string Kind; public double X, Y; public int I; }
  readonly List<Ent> entList = new List<Ent>();
  static readonly Comparison<Ent> EntOrder = (a, b) => a.Y < b.Y ? -1 : a.Y > b.Y ? 1 : a.I.CompareTo(b.I);
  // Object.assign({…}, npc): копия жителя для Anim.Draw и подписи — новая на каждый кадр, как литерал в JS
  // (поля, которые читают drawCreature и SA.Anim.draw; состояние анимации у копии живёт один кадр).
  static Npc Copy(Npc e) {
    return new Npc { Kind = e.Kind, Id = e.Id, Name = e.Name, Sprite = e.Sprite, Dir = e.Dir, Filter = e.Filter, X = e.X, Y = e.Y, H = e.H, R = e.R, Face = e.Face,
      Speed = e.Speed, Dead = e.Dead, Down = e.Down, Pedestal = e.Pedestal, Locked = e.Locked, HeroId = e.HeroId };
  }

  public void DrawEntities(Ctx g, World w) {
    Anim.Prefetch(w);   // атласы покадровых анимаций: пати и босс уровня
    var list = entList; list.Clear();
    ViewRect v = View;
    Action<object, string, double, double> push = (o, k, x, y) => list.Add(new Ent { O = o, Kind = k, X = x, Y = y, I = list.Count });
    foreach (Npc n in w.Npcs) push(n, n.Kind, n.X, n.Y);
    foreach (Chest c in w.Chests) if (!HiddenAt(w, c.X, c.Y)) push(c, c.Kind, c.X, c.Y);   // сундук тайника не виден до пролома
    foreach (Portal pt in w.Portals) push(pt, pt.Kind, pt.X, pt.Y);
    foreach (Decoy d in w.Decoys) push(d, "decoy", d.X, d.Y);
    foreach (Enemy e in w.Enemies) push(e, e.Kind, e.X, e.Y);
    foreach (Hero h in w.Heroes) push(h, h.Kind, h.X, h.Y);
    foreach (Mount m in w.Mounts) if (m.Rider == null) push(m, m.Kind, m.X, m.Y);   // свободные маунты (с всадником рисуются вместе с ним)
    if (w.Pet != null) push(w.Pet, w.Pet.Kind, w.Pet.X, w.Pet.Y);
    if (Corpses.Count > 0) {
      for (int i = Corpses.Count - 1; i >= 0; i--) { Corpses[i].T += FrameDt; if (!(Corpses[i].T < Corpses[i].Life)) Corpses.RemoveAt(i); }
      foreach (Corpse cp in Corpses) push(cp, "corpse", cp.X, cp.Y);
    }
    foreach (Prop o in w.Props) push(o, o.Kind, o.X, o.Y);
    if (w.Arena != null) foreach (ArenaObj o in w.Arena.Objects) if (!o.Floor) push(o, o.Kind, o.X, o.Y);
    foreach (Turret q in w.Turrets) push(q, "turret", q.X, q.Y);
    if (w.Bombs != null) foreach (Bomb b in w.Bombs) push(b, "bomb", b.X, b.Y);
    foreach (DecorItem d in Decor) {
      Breakable bk = d.Src != null ? d.Src.Bk as Breakable : null;
      // декор карты (его сотни) — только видимый на экране: сортировать и проверять меньше (порядок видимых тот же)
      if (!d.Flat && !d.Wall && InView(v, d.X, d.Y) && !(bk != null && bk.Dead) && !HiddenAt(w, d.X, d.Y)) push(d, d.Kind, d.X, d.Y);   // разбитые и тайные не рисуются
    }
    // list.sort((a, b) => a.y - b.y): сортировка в V8 устойчивая
    list.Sort(EntOrder);
    Dungeon fog = w.Dungeon != null && w.Dungeon.Fog != null ? w.Dungeon : null;
    foreach (Ent it in list) {
      if (!InView(v, it.X, it.Y)) continue;
      if (fog != null && it.Kind != "player" && !fog.Seen(it.X, it.Y)) continue;   // в тумане ничего не видно
      switch (it.Kind) {
        case "player": {
          var e = (Hero)it.O;
          if (e.Mount != null) { DrawRider(g, e, w); break; }
          if (e.ChargeT > 0 && !e.Down) WeaponFX.ChargeAura(this, g, e, w.D.Sys.ChargeTime);
          DrawCreature(g, e, new AnimOpts { Player = e == w.Player }); RenderExtras.DrawHeroMarks(g, e, Time);
          break;
        }
        case "mount": {
          var e = (Mount)it.O;
          RenderExtras.DrawMount(g, e, Time, "back"); RenderExtras.DrawMount(g, e, Time, "front");
          Label(g, e.Def.Name, e.X, e.Y - RenderExtras.MountTop(e) - 6, e.Own ? "#9fe3ff" : "#ffd9a0");
          break;
        }
        case "enemy": {
          var e = (Enemy)it.O;
          DrawCreature(g, e, new AnimOpts()); RenderExtras.DrawEnemyMarks(g, e, w, Time);
          if (!e.Dead && !e.IsBoss && w.ShieldedBy(e) != null) RenderExtras.DrawShieldMark(g, e, Time);
          break;
        }
        case "corpse": Anim.DrawCorpse(this, g, (Corpse)it.O); break;
        case "pet": RenderExtras.DrawPet(g, (Pet)it.O, Time, this); break;
        case "prop": RenderExtras.DrawProp(g, (Prop)it.O, Time); break;
        case "arena": RenderExtras.DrawArenaObj(g, (ArenaObj)it.O, Time, w, this); break;
        case "turret": RenderExtras.DrawTurret(g, (Turret)it.O, Time, w.D); break;
        case "decoy": {
          var e = (Decoy)it.O;
          // литерал { sprite, dir, x, y, h: 52, r: 12, walkT: 0, alpha: 0.55 } без kind
          var d = new Decoy { Kind = null, Sprite = e.Sprite, Dir = e.Dir, X = e.X, Y = e.Y, H = 52, R = 12 };
          DrawCreature(g, d, new AnimOpts { Ghost = true, Alpha = 0.55 });
          break;
        }
        case "npc": {
          var e = (Npc)it.O;
          if (e.Crystal) DrawCrystal(g, e);
          else if (e.Altar) DrawAltar(g, e);
          else if (!string.IsNullOrEmpty(e.Station)) DrawStation(g, e, w);
          else if (e.Door) DrawGate(g, e);
          else if (e.Pedestal) DrawPedestalHero(g, e, w);
          else if (e.Plot >= 0) DrawPlot(g, e, w);
          else if (e.Sign != null) { /* табличка: рисует сам декор */ }
          else if (e.Soon) Label(g, e.Name + " · " + e.Role, e.X, e.Y - 34 + Math.Sin(Time * 2.5) * 2, "#ffd37a");   // закрытое здание: сама дверь нарисована на карте
          else {
            // Object.assign({ h: 52, r: 12, walkT: 0 }, e): у жителей нет своих h и r; копия новая каждый кадр, как в JS
            Npc c = Copy(e); if (!U.Truthy(c.H)) c.H = 52; if (!U.Truthy(c.R)) c.R = 12;
            DrawCreature(g, c, new AnimOpts { Npc = true });
          }
          RenderExtras.DrawNpcMark(g, e, Time, w.Profile.Quests.Active != null);
          break;
        }
        case "decor": {
          var e = (DecorItem)it.O;
          g.ImageSmoothingEnabled = false;
          Breakable bk = e.Src != null ? e.Src.Bk as Breakable : null;
          if (bk != null && (bk.HitT > 0 || bk.Fuse > 0)) {
            // задетый предмет качается; горящая бочка дрожит, светится и искрит фитилём
            g.Save(); g.Translate(bk.Fuse > 0 ? Math.Sin(Time * 70) * 1.2 : Math.Sin(bk.HitT * 70) * bk.HitT * 9, 0);
            Tiles.DrawDecor(g, e, Time);
            if (bk.Fuse > 0) {
              double top = e.Y - e.Dh * e.Ay;
              Tiles.Glow(g, e.X, top + 4, 22 + Math.Sin(Time * 30) * 4, "255,120,40", 0.6);
              g.FillStyle = Math.Sin(Time * 40) > 0 ? "#ffe07a" : "#ff6a1a"; g.FillRect(e.X - 1.5, top - 2, 3, 3);
              if (U.Random() < 0.5) { double pvx = (U.Random() - 0.5) * 60, pvy = -60 - U.Random() * 40; Fx.Add(new FxPart { Kind = "p", X = e.X, Y = top, Vx = pvx, Vy = pvy, Color = "#ffd23f", Life = 0.3, T = 0, Size = 1.5, Glow = true }); }
            }
            g.Restore();
          } else Tiles.DrawDecor(g, e, Time);
          if (!string.IsNullOrEmpty(e.Text)) Label(g, e.Text + (!string.IsNullOrEmpty(e.Arrow) ? " " + e.Arrow : ""), e.X, e.Y - e.Dh * 0.62, "#ffe7b0");
          break;
        }
        case "chest": {
          var e = (Chest)it.O;
          DrawChest(g, e); if (e.Stash && !e.Opened && w.Pet != null && w.Pet.Id == "moonfox") RenderExtras.DrawStashHint(g, e, Time);
          break;
        }
        case "portal": DrawPortal(g, (Portal)it.O); break;
        case "bomb": {   // зажжённая бомба: чёрный шар, фитиль искрит, к взрыву мигает
          var e = (Bomb)it.O;
          bool blink = e.T < 0.35 && Math.Sin(Time * 50) > 0;
          g.FillStyle = "rgba(0,0,0,0.3)"; g.BeginPath(); g.Ellipse(e.X, e.Y, 8, 3, 0, 0, U.TAU); g.Fill();
          g.FillStyle = blink ? "#ff5a3a" : "#22202a"; g.BeginPath(); g.Arc(e.X, e.Y - 7, 7, 0, U.TAU); g.Fill();
          g.FillStyle = "rgba(255,255,255,0.35)"; g.FillRect(e.X - 4, e.Y - 11, 3, 2);
          g.StrokeStyle = "#8a6a3a"; g.LineWidth = 1.5; g.BeginPath(); g.MoveTo(e.X + 3, e.Y - 13); g.LineTo(e.X + 6, e.Y - 17); g.Stroke();
          Tiles.Glow(g, e.X + 6, e.Y - 18, 10 + U.Random() * 4, "255,180,60", 0.8);
          break;
        }
      }
    }
  }

  public void DrawCreature(Ctx g, Body e, AnimOpts o) {
    Hero hero = e as Hero; Enemy en = e as Enemy;
    if (o.Player && hero != null && hero.Target != null && !e.Dead && !e.Down) DrawTargetRing(g, hero.Target);
    double H = Anim.Draw(this, g, e, o);
    if (!U.Truthy(H)) return;
    // союзник пати: имя и полоска HP
    if (e.Kind == "player" && hero != null && hero.IsCompanion && !e.Down) {
      g.FillStyle = "rgba(0,0,0,0.6)"; g.FillRect(e.X - 12, e.Y - H - 7, 24, 3);
      g.FillStyle = "#5ad18a"; g.FillRect(e.X - 12, e.Y - H - 7, 24 * Math.Max(0, hero.Hp / hero.MaxHp), 3);
      Label(g, !string.IsNullOrEmpty(hero.NetName) ? hero.NetName : hero.Def.Name, e.X, e.Y - H - 10, !string.IsNullOrEmpty(hero.NetName) ? "#ffe9a8" : "#bfe9ff");   // игрок кооператива — своим именем
    }
    // щит босса / стража
    if (en != null && en.ShieldTime > 0) {
      g.Save(); g.StrokeStyle = "rgba(150,210,255,0.8)"; g.FillStyle = "rgba(150,210,255,0.15)"; g.LineWidth = 2;
      g.BeginPath(); g.Arc(e.X, e.Y - H * 0.45, H * 0.55, 0, U.TAU); g.Fill(); g.Stroke(); g.Restore();
    }
    // полоска HP и подписи
    if (o.Npc) Label(g, ((Npc)e).Name, e.X, e.Y - H - 4, "#ffe9a8");
    if (e.Kind == "enemy" && en != null && !en.IsBoss && en.DecoyOf == null && !e.Dead && en.SpawnT <= 0 && (en.Hp < en.MaxHp || en.Elite)) {
      double bw = Math.Max(22, e.R * 2.6);
      g.FillStyle = "rgba(0,0,0,0.6)"; g.FillRect(e.X - bw / 2, e.Y - H - 6, bw, 3.5);
      g.FillStyle = en.Elite ? "#ffb13b" : "#ff4d4d"; g.FillRect(e.X - bw / 2, e.Y - H - 6, bw * Math.Max(0, en.Hp / en.MaxHp), 3.5);
      if (en.Elite) Label(g, en.Name, e.X, e.Y - H - 9, "#ffb13b");
    }
    StatusBag st = hero != null ? hero.Status : en != null ? en.Status : null;
    if (st != null && st.Mark > 0) { g.FillStyle = "#ffd23f"; g.Font = "bold 10px sans-serif"; g.TextAlign = "center"; g.FillText("◆", e.X, e.Y - H - 10); }
    if (en != null && en.VulnTime > 0 && !en.IsBoss && !e.Dead) { g.FillStyle = "#7dff7a"; g.Font = "bold 8px sans-serif"; g.TextAlign = "center"; g.FillText("!", e.X + e.R, e.Y - H); }
  }
  // Всадник: маунт, герой на седле (ноги спрятаны за телом зверя), передняя часть маунта и его прочность.
  public void DrawRider(Ctx g, Hero e, World w) {
    Mount m = e.Mount; RenderExtras.Seat seat = RenderExtras.MountSeat(m, Time);
    if (e == w.Player && e.Target != null && !e.Down) DrawTargetRing(g, e.Target);   // кольцо цели — без сдвига на седло
    RenderExtras.DrawMount(g, m, Time, "back");
    g.Save();
    if (seat.Cut) { g.BeginPath(); g.Rect(e.X - 200, e.Y - 400, 400, 400 + seat.Dy + 2); g.Clip(); }   // ниже седла героя не видно
    g.Translate(seat.Dx, seat.Dy + (seat.Cut ? 15 : 0));
    if (e.ChargeT > 0 && !e.Down) WeaponFX.ChargeAura(this, g, e, w.D.Sys.ChargeTime);
    DrawCreature(g, e, new AnimOpts { NoShadow = true }); RenderExtras.DrawHeroMarks(g, e, Time);
    g.Restore();
    RenderExtras.DrawMount(g, m, Time, "front");
    if (e == w.Player) {
      g.FillStyle = "rgba(0,0,0,0.6)"; g.FillRect(e.X - 14, e.Y + 5, 28, 3);
      g.FillStyle = m.Hp / m.MaxHp > 0.35 ? "#e0a868" : "#ff6a4a"; g.FillRect(e.X - 14, e.Y + 5, 28 * Math.Max(0, m.Hp / m.MaxHp), 3);
    }
  }
  public void Label(Ctx g, string text, double x, double y, string color) { Labels.Add(new LabelItem { Text = text, X = x, Y = y, Color = color }); }
  public void DrawLabel(Ctx g, LabelItem l) {
    double f = FontPx(13);
    g.Save(); g.Font = "600 " + Js.Fixed(f, 2) + "px \"Montserrat\", \"Segoe UI\", sans-serif"; g.TextAlign = "center";
    g.LineWidth = f * 0.3; g.LineJoin = "round"; g.StrokeStyle = "rgba(0,0,0,0.8)"; g.StrokeText(l.Text, l.X, l.Y);
    g.FillStyle = l.Color ?? "#fff"; g.FillText(l.Text, l.X, l.Y); g.Restore();
  }
  public void DrawTargetRing(Ctx g, Enemy t) {
    if (t.Dead) return;
    g.Save(); g.StrokeStyle = "rgba(255,90,90,0.9)"; g.LineWidth = 1.3;
    g.SetLineDash(new double[] { 4, 3 }); g.LineDashOffset = -Time * 20;
    g.BeginPath(); g.Ellipse(t.X, t.Y, t.R * 1.7, t.R * 0.8, 0, 0, U.TAU); g.Stroke(); g.Restore();
  }

  static readonly double[][] CRYSTAL = { new double[] { 0, -26 }, new double[] { 14, -6 }, new double[] { 8, 18 }, new double[] { -8, 18 }, new double[] { -14, -6 } };
  public void DrawCrystal(Ctx g, Npc c) {
    double t = Time;
    if (c.HasBody && Tiles.ObjArt("crystal") != null) {
      g.FillStyle = "rgba(0,0,0,0.3)"; g.BeginPath(); g.Ellipse(c.X, c.Y - 2, 34, 9, 0, 0, U.TAU); g.Fill();
      Tiles.DrawObj(g, "crystal", c.X, c.Y + 5);
    } else if (c.HasBody) {
      // кристалл лобби: парящий самоцвет над постаментом
      double fy = c.Y - 44 + Math.Sin(t * 1.8) * 4;
      g.Save();
      g.FillStyle = "rgba(0,0,0,0.3)"; g.BeginPath(); g.Ellipse(c.X, c.Y - 2, 16 - Math.Sin(t * 1.8) * 2, 5, 0, 0, U.TAU); g.Fill();
      g.FillStyle = "#4a4458"; g.FillRect(c.X - 14, c.Y - 12, 28, 10); g.FillStyle = "#7a7290"; g.FillRect(c.X - 16, c.Y - 14, 32, 4);
      g.Translate(c.X, fy);
      g.FillStyle = "#3a8fd0"; g.BeginPath(); for (int i = 0; i < CRYSTAL.Length; i++) { if (i != 0) g.LineTo(CRYSTAL[i][0], CRYSTAL[i][1]); else g.MoveTo(CRYSTAL[i][0], CRYSTAL[i][1]); } g.ClosePath(); g.Fill();
      g.FillStyle = "#7fd6ff"; g.BeginPath(); g.MoveTo(0, -26); g.LineTo(14, -6); g.LineTo(0, 0); g.LineTo(-14, -6); g.ClosePath(); g.Fill();
      g.FillStyle = "#d9f6ff"; g.BeginPath(); g.MoveTo(0, -26); g.LineTo(-5, -6); g.LineTo(0, 0); g.ClosePath(); g.Fill();
      g.StrokeStyle = "#1a3a66"; g.LineWidth = 1.5; g.BeginPath(); for (int i = 0; i < CRYSTAL.Length; i++) { if (i != 0) g.LineTo(CRYSTAL[i][0], CRYSTAL[i][1]); else g.MoveTo(CRYSTAL[i][0], CRYSTAL[i][1]); } g.ClosePath(); g.Stroke();
      g.Restore();
    }
    g.Save();
    g.GlobalCompositeOperation = "lighter";
    Gradient grd = g.CreateRadialGradient(c.X, c.Y - 40, 2, c.X, c.Y - 40, 60);
    grd.AddColorStop(0, "rgba(120,220,255," + Js.Str(0.35 + Math.Sin(t * 2) * 0.1) + ")"); grd.AddColorStop(1, "rgba(120,220,255,0)");
    g.FillStyle = grd; g.BeginPath(); g.Arc(c.X, c.Y - 40, 60, 0, U.TAU); g.Fill();
    for (int i = 0; i < 5; i++) {
      double a = t * 0.8 + i * U.TAU / 5;
      g.FillStyle = "rgba(180,240,255,0.8)";
      g.BeginPath(); g.Arc(c.X + Math.Cos(a) * 26, c.Y - 40 + Math.Sin(a) * 9 - Math.Sin(t * 2 + i) * 6, 1.6, 0, U.TAU); g.Fill();
    }
    g.Restore();
    Label(g, T("Кристалл перемещения"), c.X, c.Y - (c.HasBody ? 84 : 74), "#9fe3ff");
  }

  // Алтарь платных сундуков: пьедестал с парящим сияющим сундуком.
  public void DrawAltar(Ctx g, Npc a) {
    double t = Time, fl = Math.Sin(t * 2) * 3;
    g.Save(); g.Translate(a.X, a.Y);
    g.FillStyle = "rgba(0,0,0,0.3)"; g.BeginPath(); g.Ellipse(0, 0, 30, 9, 0, 0, U.TAU); g.Fill();
    bool drawn = Tiles.DrawObj(g, "altar", 0, 6) > 0;
    if (!drawn) { g.FillStyle = "#5b4a7a"; g.FillRect(-16, -12, 32, 12); g.FillStyle = "#8a74b8"; g.FillRect(-18, -14, 36, 4); }
    g.GlobalCompositeOperation = "lighter";
    Gradient grd = g.CreateRadialGradient(0, -34 + fl, 2, 0, -34 + fl, 34);
    grd.AddColorStop(0, "rgba(255,200,90,0.55)"); grd.AddColorStop(1, "rgba(255,200,90,0)");
    g.FillStyle = grd; g.BeginPath(); g.Arc(0, -34 + fl, 34, 0, U.TAU); g.Fill();
    g.GlobalCompositeOperation = "source-over";
    if (!drawn) {
      g.Translate(0, -30 + fl);
      g.FillStyle = "#7a2fb0"; g.FillRect(-12, -8, 24, 14); g.FillStyle = "#ffd23f"; g.FillRect(-12, -8, 24, 3); g.FillRect(-2, -6, 4, 7);
      g.FillStyle = "#9b45d6"; g.FillRect(-12, -15, 24, 7); g.FillStyle = "#ffd23f"; g.FillRect(-12, -10, 24, 2);
    }
    g.Restore();
    Label(g, T("Алтарь сундуков · zCoin"), a.X, a.Y - 70, "#ffd76a");
  }

  static readonly Dictionary<string, string> EV_COL = new Dictionary<string, string> {
    { "ev_fortune", "199,125,255" }, { "ev_alchemist", "155,226,45" }, { "ev_slots", "255,210,63" }, { "ev_traveler", "255,190,110" }, { "ev_camp", "255,150,60" },
  };
  // Станции данжа: оружейный автомат и переплавильня (пиксельные спрайты + свет).
  public void DrawStation(Ctx g, Npc s, World w) {
    double t = Time; TileTheme th = Theme ?? Tiles.Theme(1); Canvas img = Tiles.Sprite(s.Station, th); double k = 2;
    Tiles.ObjRef art = Tiles.ObjArt(s.Station);
    if (img == null && art == null) return;
    double H = art != null ? art.H : img.Height * k, W = art != null ? art.W : img.Width * k, gk = art != null ? 0.5 : 1;   // поверх рисунка свет мягче
    g.Save();
    if (art != null) {
      g.FillStyle = "rgba(0,0,0,0.28)"; g.BeginPath(); g.Ellipse(s.X, s.Y, W * 0.46, 8, 0, 0, U.TAU); g.Fill();
      Tiles.DrawObj(g, s.Station, s.X, s.Y + 4);
    } else g.DrawImage(img, U.Round(s.X - W / 2), U.Round(s.Y - H + 4), W, H);
    g.GlobalCompositeOperation = "lighter";
    if (!string.IsNullOrEmpty(s.Event)) {
      // события: у гадалки светится шар, у алхимика — колбы, автомат мигает огнями
      string col; EV_COL.TryGetValue(s.Station, out col);
      double a = s.Used && s.Event != "slots" ? 0.1 : 0.35 + Math.Sin(t * 4) * 0.12;
      Tiles.Glow(g, s.X, s.Y - H * 0.55, 40, col, a * gk);
      if (s.Event == "slots" && U.Random() < 0.3) { double px = s.X + (U.Random() - 0.5) * 20; string pc = U.Random() < 0.5 ? "#ffd23f" : "#ff5a8a"; Fx.Add(new FxPart { Kind = "p", X = px, Y = s.Y - H * 0.8, Vx = 0, Vy = -20, Color = pc, Life = 0.5, T = 0, Size = 1.6, Glow = true }); }
    } else if (s.Station == "godstatue" || s.Station == "seal" || s.Station == "stall") {
      // статуя сияет, пока не дала благословение; печать пульсирует, пока цела; у лавки — тёплый фонарь
      bool live = !s.Used; string col = s.Station == "godstatue" ? "255,215,106" : s.Station == "seal" ? "255,90,138" : "255,190,110";
      double a = live ? 0.4 + Math.Sin(t * 3) * 0.15 : 0.12;
      Tiles.Glow(g, s.X, s.Y - H * 0.6, s.Station == "stall" ? 50 : 44, col, a * gk);
      if (live && s.Station != "stall" && U.Random() < 0.25) { double px = s.X + (U.Random() - 0.5) * 18, pvx = (U.Random() - 0.5) * 10, pvy = -30 - U.Random() * 25; Fx.Add(new FxPart { Kind = "p", X = px, Y = s.Y - H * 0.5, Vx = pvx, Vy = pvy, Color = s.Station == "seal" ? "#ff8ab0" : "#fff3b0", Life = 0.8, T = 0, Size = 1.6, Glow = true }); }
    } else if (s.Station.StartsWith("fest_", StringComparison.Ordinal)) {   // праздничная лавка светится цветом праздника
      SeasonInfo S = w.Season; string col = S != null ? HexRgb(S.Def.Color) : "255,177,59";
      Tiles.Glow(g, s.X, s.Y - H * 0.6, 54, col, (0.32 + Math.Sin(t * 3) * 0.1) * gk);
      if (U.Random() < 0.2) { double px = s.X + (U.Random() - 0.5) * 40, pvx = (U.Random() - 0.5) * 8, pvy = -16 - U.Random() * 14; Fx.Add(new FxPart { Kind = "p", X = px, Y = s.Y - H * 0.8, Vx = pvx, Vy = pvy, Color = S != null ? S.Def.Color : "#ffb13b", Life = 0.9, T = 0, Size = 1.5, Glow = true }); }
    } else if (s.Station == "stablepost" || s.Station == "stablepen") {
      // конюшня и загон без огней
    } else if (s.Station == "vending") {
      // экран мигает, если есть товар
      bool any = s.Stock != null && s.Stock.Exists((it) => !it.Sold);
      double a = any ? 0.25 + Math.Sin(t * 3) * 0.1 : 0.06;
      Gradient grd = g.CreateRadialGradient(s.X, s.Y - H * 0.55, 2, s.X, s.Y - H * 0.55, 60);
      grd.AddColorStop(0, "rgba(95,211,255," + Js.Str(a * gk) + ")"); grd.AddColorStop(1, "rgba(95,211,255,0)");
      g.FillStyle = grd; g.BeginPath(); g.Arc(s.X, s.Y - H * 0.55, 60, 0, U.TAU); g.Fill();
      double pop = GetPop(s);
      if (pop > 0) { pop -= U.Or(FrameDt, 1.0 / 60); SetPop(s, pop); g.FillStyle = "rgba(255,230,120," + Js.Str(pop) + ")"; g.FillRect(s.X - 16, s.Y - 18, 32, 12); }
    } else {
      // печь: огонь в топке, разгорается при переплавке
      s.Heat = Math.Max(0, U.Or(s.Heat, 0) - U.Or(FrameDt, 1.0 / 60) * 0.6);
      double hk = 0.35 + U.Or(s.Heat, 0) * 0.65, fl = Math.Sin(t * 12) * 2;
      double fx = s.X, fy = art != null ? s.Y - H * 0.2 : s.Y - H * 0.38;
      Gradient grd = g.CreateRadialGradient(fx, fy, 3, fx, fy, 70 + hk * 40);
      grd.AddColorStop(0, "rgba(255,140,50," + Js.Str(0.45 * hk) + ")"); grd.AddColorStop(1, "rgba(255,140,50,0)");
      g.FillStyle = grd; g.BeginPath(); g.Arc(fx, fy, 70 + hk * 40, 0, U.TAU); g.Fill();
      g.GlobalCompositeOperation = "source-over";
      if (art != null) {   // языки пламени в нарисованной топке
        Tiles.Glow(g, fx, fy + 2, 20 + hk * 10 + fl, "255,150,60", 0.4 + hk * 0.35);
        for (int i = 0; i < 4; i++) { double q = (t * 2.2 + i * 0.25) % 1; g.FillStyle = "rgba(255," + Js.Str(U.Round(220 - q * 120)) + ",70," + Js.Str(0.8 * (1 - q)) + ")"; g.FillRect(fx - 9 + i * 5 + Math.Sin(t * 9 + i) * 1.5, fy + 5 - q * 16, 3, 4 * (1 - q) + 1); }
      } else {
        g.FillStyle = "#ff6a2a"; g.FillRect(fx - 14, fy - 4 - fl, 28, 12 + fl);
        g.FillStyle = "#ffd23f"; g.FillRect(fx - 8, fy - fl, 16, 8 + fl);
        g.FillStyle = "#fff3c4"; g.FillRect(fx - 3, fy + 3, 6, 4);
      }
      if (U.Random() < (0.15 + hk * 0.4) * U.Or(FrameDt, 1.0 / 60) * 60) {
        double px = fx + (U.Random() - 0.5) * 20, pvx = (U.Random() - 0.5) * 20, pvy = -40 - U.Random() * 50; string pc = U.Random() < 0.5 ? "#ffb13b" : "#ff6a2a";
        double life = 0.6 + U.Random() * 0.5, size = 1.5 + U.Random() * 1.5;
        Fx.Add(new FxPart { Kind = "p", X = px, Y = fy - 4, Vx = pvx, Vy = pvy, Color = pc, Life = life, T = 0, Size = size, Glow = true });
      }
    }
    g.Restore();
    Label(g, s.Name, s.X, s.Y - H - 2, s.Station == "vending" ? "#9fe3ff" : s.Station == "godstatue" ? "#ffe7a8" : s.Station == "seal" ? "#ff9ac0" : "#ffb36b");
    // в данже ещё не тронутая станция (печь, автомат, статуя, событие, лагерь…) — жёлтый «!» над ней
    if (w.Kind == "dungeon" && !s.Used && !(s.Station == "vending" && s.Stock != null && !s.Stock.Exists((it) => !it.Sold))) RenderExtras.DrawBang(g, s.X, s.Y - H - 18, t);
  }

  // Ворота между лобби и городом: каменная арка со светящимся проходом.
  public void DrawGate(Ctx g, Npc d) {
    double t = Time;
    if (Tiles.ObjArt("gate") != null) {
      g.Save(); g.Translate(d.X, d.Y);
      g.FillStyle = "rgba(0,0,0,0.32)"; g.BeginPath(); g.Ellipse(0, 2, 46, 9, 0, 0, U.TAU); g.Fill();
      Tiles.DrawObj(g, "gate", 0, 6);
      Tiles.Glow(g, 0, -32, 40 + Math.Sin(t * 3) * 3, "110,210,255", 0.3);
      for (int i = 0; i < 4; i++) { double yy = -8 - ((t * 24 + i * 13) % 46); g.FillStyle = "rgba(210,245,255,0.7)"; g.FillRect(-13 + i * 9, yy, 2, 2); }
      g.Restore();
      Label(g, d.Name, d.X, d.Y - 96, "#9fe3ff");
      return;
    }
    g.Save(); g.Translate(d.X, d.Y);
    g.FillStyle = "rgba(0,0,0,0.32)"; g.BeginPath(); g.Ellipse(0, 2, 44, 9, 0, 0, U.TAU); g.Fill();
    g.FillStyle = "#2a1e16"; g.FillRect(-30, -66, 60, 66);
    g.GlobalCompositeOperation = "lighter";
    Gradient grd = g.CreateLinearGradient(0, -66, 0, 0);
    grd.AddColorStop(0, "rgba(120,220,255,0.05)"); grd.AddColorStop(1, "rgba(140,230,255," + Js.Str(0.38 + Math.Sin(t * 3) * 0.1) + ")");
    g.FillStyle = grd; g.FillRect(-30, -66, 60, 66);
    for (int i = 0; i < 4; i++) { double yy = -((t * 30 + i * 17) % 64); g.FillStyle = "rgba(200,245,255,0.5)"; g.FillRect(-20 + i * 12, yy, 2, 2); }
    g.GlobalCompositeOperation = "source-over";
    g.FillStyle = "#6e6672"; g.FillRect(-42, -74, 12, 74); g.FillRect(30, -74, 12, 74);
    g.FillStyle = "#8a8296"; g.FillRect(-42, -74, 4, 74); g.FillRect(30, -74, 4, 74);
    g.FillStyle = "#7a6450"; g.FillRect(-48, -84, 96, 12); g.FillStyle = "#9a8070"; g.FillRect(-48, -84, 96, 3);
    g.FillStyle = "#ffcf4a"; g.FillRect(-6, -82, 12, 8);
    g.Restore();
    Label(g, d.Name, d.X, d.Y - 90, "#9fe3ff");
  }

  // Задание в хабе: маркеры над целями, стрелка у героя; цель в другой сцене — стрелка к воротам.
  public void DrawQuestGuide(Ctx g, World w) {
    QuestGoal = null;
    if (w.Kind != "hub" || w.Profile.Quests.Active == null) return;
    Hero p = w.Player; double t = Time; List<Prop> props = w.Props.FindAll((o) => !string.IsNullOrEmpty(o.Quest));
    Body goal = null; string label = "";
    if (props.Count > 0) {
      // props.slice().sort(по расстоянию)[0]: устойчивая сортировка — первый из ближайших
      Prop best = null; double bd = 0;
      foreach (Prop o in props) { double d2 = U.Dist2(o.X, o.Y, p.X, p.Y); if (best == null || d2 < bd) { best = o; bd = d2; } }
      goal = best; label = best.Label;
    } else {
      QuestTargets tg = Quests.Targets(w, w.Profile);
      if (tg.Other.Count > 0) { goal = w.Npcs.Find((n) => n.Door); label = tg.Other[0].Scene == "town" ? T("Задание в городе") : T("Задание в лобби"); }
    }
    var marks = new List<Body>(props);
    Npc gd = goal as Npc;
    if (gd != null && gd.Door) marks.Add(goal);
    foreach (Body o in marks) {
      bool door = o is Npc && ((Npc)o).Door;
      double bob = Math.Sin(t * 5 + o.X) * 4, y = o.Y - (door ? 104 : 42) + bob;
      g.Save(); g.ShadowColor = "#ffd23f"; g.ShadowBlur = 10; g.FillStyle = "#ffd23f";
      g.BeginPath(); g.MoveTo(o.X - 7, y - 9); g.LineTo(o.X + 7, y - 9); g.LineTo(o.X, y); g.ClosePath(); g.Fill();
      g.Restore();
    }
    if (goal == null) return;
    double d = U.Dist(p.X, p.Y, goal.X, goal.Y);
    QuestGoal = new QuestGoal { X = goal.X, Y = goal.Y, Label = label, D = d };
    if (d < 60) return;
    double a = U.AngTo(p.X, p.Y, goal.X, goal.Y), R = 30 + Math.Sin(t * 5) * 2;
    g.Save(); g.Translate(p.X + Math.Cos(a) * R, p.Y - 10 + Math.Sin(a) * R * 0.75); g.Rotate(a);
    g.FillStyle = "#ffd23f"; g.ShadowColor = "#ffd23f"; g.ShadowBlur = 8;
    g.BeginPath(); g.MoveTo(9, 0); g.LineTo(-5, -6); g.LineTo(-2, 0); g.LineTo(-5, 6); g.ClosePath(); g.Fill();
    g.Restore();
  }

  // Герой на постаменте в лобби: купленные — в цвете, остальные — силуэт с ценой.
  public void DrawPedestalHero(Ctx g, Npc e, World w) {
    double bob = Math.Sin(Time * 2 + e.X * 0.01) * 1.2;
    // Object.assign({ r: 12, walkT: 0 }, e, { y: e.y + bob - 6 })
    Npc c = Copy(e); if (!U.Truthy(c.R)) c.R = 12; c.Y = e.Y + bob - 6;
    DrawCreature(g, c, new AnimOpts());
    HeroDef h = w.D.Heroes[e.HeroId];
    if (e.Locked) {
      Label(g, "?", e.X, e.Y - 30, "#ffffff");
      Label(g, Js.Str(h.Price) + (h.Currency == "zcoin" ? " zC" : " ◉"), e.X, e.Y - 64, h.Currency == "zcoin" ? "#d9b4ff" : "#ffd23f");
    } else Label(g, h.Name, e.X, e.Y - 64, "#bfe9ff");
  }

  public void DrawChest(Ctx g, Chest c) {
    bool open = c.Opened; double k = open ? Math.Min(1, c.OpenT * 4) : 0;
    LevelDef L = World != null ? World.Level : null; string key = "chest_" + (c.Rare ? "rare" : L != null && L.Floor >= 1 && L.Floor <= 5 ? Js.Str(L.Floor) : "1") + (open ? "o" : "");
    if (Tiles.ObjArt(key) != null) {
      g.Save(); g.Translate(c.X, c.Y);
      g.FillStyle = "rgba(0,0,0,0.32)"; g.BeginPath(); g.Ellipse(0, 1, 17, 5, 0, 0, U.TAU); g.Fill();
      double glow = open ? Math.Max(0, 1 - c.OpenT * 0.5) : 0.55 + Math.Sin(Time * 4) * 0.2;
      if (glow > 0) Tiles.Glow(g, 0, -15, open ? 34 : 24, c.Rare ? "199,125,255" : "255,215,106", glow * 0.55);
      if (open && k < 1) { double q = Math.Sin(k * Math.PI); g.Scale(1 - 0.1 * q, 1 + 0.14 * q); }   // крышка откинулась — сундук подпрыгнул
      Tiles.DrawObj(g, key, 0, 3);
      g.Restore();
      if (!open) Label(g, T("Сундук"), c.X, c.Y - 32, "#ffd76a");
      return;
    }
    g.Save(); g.Translate(c.X, c.Y);
    g.FillStyle = "rgba(0,0,0,0.3)"; g.BeginPath(); g.Ellipse(0, 0, 10, 4, 0, 0, U.TAU); g.Fill();
    if (!open) { g.ShadowColor = c.Rare ? "#c77dff" : "#ffd76a"; g.ShadowBlur = (c.Rare ? 14 : 8) + Math.Sin(Time * 4) * 4; }
    // редкий сундук (испытание) — фиолетовый с золотом
    g.FillStyle = c.Rare ? "#4a2a7a" : "#8a4b22"; g.FillRect(-9, -10, 18, 10);
    g.FillStyle = c.Rare ? "#ffd23f" : "#d9a441"; g.FillRect(-9, -10, 18, 2); g.FillRect(-1.5, -9, 3, 5);
    g.Save(); g.Translate(0, -10); g.Rotate(-k * 1.1);
    g.FillStyle = c.Rare ? "#6a3aa0" : "#a35a2a"; g.FillRect(-9, -6, 18, 6); g.FillStyle = c.Rare ? "#ffd23f" : "#d9a441"; g.FillRect(-9, -1, 18, 1.5);
    g.Restore();
    g.Restore();
    if (!open) Label(g, T("Сундук"), c.X, c.Y - 20, "#ffd76a");
  }

  public void DrawPortal(Ctx g, Portal p) {
    double t = Time;
    bool gold = !string.IsNullOrEmpty(p.Next) || p.NextTrue;
    g.Save(); g.Translate(p.X, p.Y);
    bool drawn = Tiles.DrawObj(g, gold ? "portal_gold" : "portal", 0, 25) > 0;
    if (drawn) Tiles.Glow(g, 0, -2, 42 + Math.Sin(t * 3) * 4, gold ? "255,210,90" : "110,205,255", 0.4);
    g.Scale(1, drawn ? 0.75 : 0.45);
    for (int i = 0; i < 3; i++) {
      g.StrokeStyle = (gold ? "rgba(255,210,63," : "rgba(120,220,255,") + Js.Str(0.8 - i * 0.2) + ")"; g.LineWidth = 3 - i;
      if (drawn) { g.BeginPath(); g.Arc(0, 0, 6 + i * 4 + Math.Sin(t * 3 + i), t * (2 + i), t * (2 + i) + 3.6); g.Stroke(); }
      else { g.BeginPath(); g.Arc(0, 0, 18 + i * 5 + Math.Sin(t * 3 + i) * 2, t * (1 + i), t * (1 + i) + 4.5); g.Stroke(); }
    }
    if (!drawn) { g.FillStyle = "rgba(120,220,255,0.25)"; g.BeginPath(); g.Arc(0, 0, 18, 0, U.TAU); g.Fill(); }
    g.Restore();
    Label(g, !string.IsNullOrEmpty(p.Label) ? p.Label : T("Портал"), p.X, p.Y - 26, "#9fe3ff");
  }
}

}
