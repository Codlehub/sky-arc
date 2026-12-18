// Паритет рендера, часть 2: анимация существ и эффекты оружия (Render/Anim*.cs, WeaponFX*.cs) против
// parity_render_anim.json (node parity_render_anim_gen.js). Операции сценариев — те же, что в генераторе, строка в строку:
// существа строятся настоящим ядром (World на процедурном лобби, MakeHero, AI.MakeEnemy, Bosses.Make, WeaponStatsOf),
// состояние задаётся полями по шагам, после каждого шага — Anim.Draw; эффекты — WeaponFX.* и цикл частиц как в renderer.drawFx.
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.RenderTests.RenderParity;

namespace SkyArc.RenderTests {

// Поверхность без вывода, у которой getImageData отдаёт условный силуэт (эллипс по размеру холста) — как patternAlpha в генераторе.
public sealed class PatternSurface : ISurface {
  public int Width { get; private set; }
  public int Height { get; private set; }
  public PatternSurface(int w, int h) { Width = w; Height = h; }
  public void Resize(int w, int h) { Width = w; Height = h; }
  public void Fill(List<Contour> contours, bool convex, bool overlap, in DrawState st) { }
  public void Image(IImage src, double sx, double sy, double sw, double sh, float[] quad, in DrawState st) { }
  public double MeasureText(FontSpec font, string text) { return text.Length * font.Px * 0.5; }
  public void Text(FontSpec font, string text, double x, double y, string align, string baseline, in Mat2D m, double strokeWidth, in DrawState st) { }
  public void SetClip(List<Contour> contours) { }
  public static int Alpha(double x, double y, double cw, double ch) {
    double dx = 2 * x + 1 - cw, dy = 20 * y + 10 - 12 * ch;
    return 4 * dx * dx * 5776 * ch * ch + 100 * dy * dy * cw * cw <= 5776 * cw * cw * ch * ch ? 255 : 0;
  }
  public byte[] ReadPixels(int x, int y, int w, int h) {
    var d = new byte[Math.Max(0, w) * Math.Max(0, h) * 4];
    for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) d[(j * w + i) * 4 + 3] = (byte)Alpha(x + i, y + j, Width, Height);
    return d;
  }
  public void WritePixels(byte[] rgba, int x, int y, int w, int h) { }
}

// r в anim.js / weaponfx.js: поля рендерера.
public sealed class TestHost : IFxHost {
  public double TimeV, EntScaleV, Zoom = 2, DprV = 1, Shake, FrameDtV;
  public List<FxPart> List = new List<FxPart>();
  public double Time { get { return TimeV; } }
  public double EntScale { get { return EntScaleV; } }
  public double CamZoom { get { return Zoom; } }
  public double Dpr { get { return DprV; } }
  public double CamShake { get { return Shake; } set { Shake = value; } }
  public double FrameDt { get { return FrameDtV; } }
  public List<FxPart> Fx { get { return List; } }
}

public static class ParityRenderAnim {
  static GameData D;
  static FileData Src;
  const long NOW = 1700000000000;

  static bool Has(JToken o, string k) { return o is JObject jo && jo[k] != null; }
  static double N(JToken t) { return t == null || t.Type == JTokenType.Null ? 0 : t.Type == JTokenType.Boolean ? ((bool)t ? 1 : 0) : (double)t; }
  static bool Bv(JToken t) { return t != null && t.Type != JTokenType.Null && (t.Type == JTokenType.Object || t.Type == JTokenType.Array || (t.Type == JTokenType.Boolean ? (bool)t : t.Type == JTokenType.String ? (string)t != "" : N(t) != 0)); }
  static string Str(JToken t) { return t == null || t.Type == JTokenType.Null ? null : (string)t; }

  static void Reset(JObject sc) {
    bool none = Bv(sc["noImages"]);
    GfxHost.LoadImage = none ? (Func<string, IImage>)LoadNone : LoadStub;
    GfxHost.NewSurface = (w, h) => new PatternSurface(w, h);
    Tiles.ResetCaches(); UiIcons.ResetCaches(); Assets.ResetCaches(); Anim.ResetAll(); WeaponFX.ResetAll();
    UiIcons.Init(D); Assets.Preload(D, Src);
    U.RandomSource = new Mulberry(12345u);
  }
  static void Seed(JObject sc, int add) { U.RandomSource = new Mulberry(unchecked((uint)((long)N(sc["seed"]) + add))); }

  // ---------- мир и существа ----------
  sealed class Env { public World W; public ProfileData P; }
  static Env MakeWorld(JObject sc) {
    ProfileData p = ProfileService.Fresh();
    var nav = new NavGrid(ProcGen.Lobby(new ProcLobbyOpts { Season = null, Town = false }));
    string lvId = Str(sc["level"]);
    LevelDef lv = lvId != null ? D.Levels[lvId] : null;
    var w = new World(new WorldOpts { Data = D, Profile = p, Nav = nav, Kind = lv != null ? "dungeon" : "hub", Level = lv, Seed = 7 });
    return new Env { W = w, P = p };
  }
  static WeaponStats WeaponOf(ProfileData p, JToken spec) {
    string arch = Str(spec["arch"]);
    return ProfileService.WeaponStatsOf(p, new ItemInst { Id = Str(spec["id"]), Arch = string.IsNullOrEmpty(arch) ? null : arch, Plus = 0 });
  }
  static double Or(JToken t, double d) { double v = N(t); return U.Or(v, d); }
  static Body MakeEnt(Env E, JObject spec) {
    World w = E.W; ProfileData p = E.P;
    switch (Str(spec["make"])) {
      case "hero": {
        string id = Str(spec["id"]);
        if (Bv(spec["skin"])) p.Skins.Hero[id] = Str(spec["skin"]);
        Hero h = w.MakeHero(id, Or(spec["x"], 100), Or(spec["y"], 100), Bv(spec["companion"]));
        if (Bv(spec["weapon"])) h.Weapon = WeaponOf(p, spec["weapon"]);
        if (Bv(spec["gear"])) h.GearVis = new GearVisual { Armor = Str(spec["gear"]["armor"]), Helmet = Str(spec["gear"]["helmet"]) };
        if (Bv(spec["party"])) w.Heroes.Add(h);
        return h;
      }
      case "enemy": {
        Enemy e = AI.MakeEnemy(w, Str(spec["type"]), Or(spec["x"], 100), Or(spec["y"], 100), new EnemyOpts { Elite = Bv(spec["elite"]), NoSpawnAnim = true });
        if (Bv(spec["affix"])) Modes.ApplyAffix(w, e, Str(spec["affix"]));
        return e;
      }
      case "boss": return Bosses.Make(w, Str(spec["id"]), Or(spec["x"], 100), Or(spec["y"], 100), null);
      case "bossDecoy": {
        Enemy b = Bosses.Make(w, Str(spec["id"]), Or(spec["x"], 100), Or(spec["y"], 100), null);
        return new Enemy {
          Kind = "enemy", DecoyOf = b, Type = b.Type, Def = b.Def, BossDef = b.BossDef, Name = b.Name, Sprite = b.Sprite, Tint = b.Tint, X = b.X + 30, Y = b.Y, R = b.R, H = b.H,
          Hp = 1, MaxHp = 1, El = b.El, Speed = b.Speed, Face = 0, Dir = "down", WalkT = 0, VulnTime = 0, ShieldTime = 0, Invuln = 0, HurtT = 0,
          ContactCd = 9, SpawnT = 0, Alpha = 0.85, LifeT = 5, Summoned = true, AtkCd = 99,
        };
      }
      case "npc": return new Npc { Id = "n", Name = "n", Sprite = Str(spec["sprite"]), X = Or(spec["x"], 100), Y = Or(spec["y"], 100), Dir = Str(spec["dir"]) ?? "down", Filter = Bv(spec["filter"]) ? Str(spec["filter"]) : null, H = Has(spec, "h") ? N(spec["h"]) : double.NaN };
      case "fox": return new Decoy { Sprite = Str(spec["sprite"]), Dir = Str(spec["dir"]) ?? "down", X = Or(spec["x"], 100), Y = Or(spec["y"], 100) };
    }
    throw new Exception("нет вида " + Str(spec["make"]));
  }
  // Объект, который рисуется на шаге: у литералов renderer.js — новый на каждый кадр (Object.assign({ h: 52, r: 12, walkT: 0 }, npc)).
  static Body DrawTarget(Body e) {
    if (e is Npc n) return new Npc { Kind = "npc", Id = n.Id, Name = n.Name, Sprite = n.Sprite, X = n.X, Y = n.Y, Dir = n.Dir, Filter = n.Filter, H = double.IsNaN(n.H) ? 52 : n.H, R = 12 };
    if (e is Decoy d) return new Decoy { Kind = null, Sprite = d.Sprite, Dir = d.Dir, X = d.X, Y = d.Y, H = 52, R = 12 };
    return e;
  }
  static AtkState Atk(JToken v) {
    if (v == null || v.Type == JTokenType.Null) return null;
    return new AtkState { Kind = Str(v["kind"]), T = N(v["t"]), Dur = N(v["dur"]), A = N(v["a"]), Dir = N(v["dir"]) };
  }
  static DashState Dash(JToken v) {
    if (v == null || v.Type == JTokenType.Null) return null;
    return new DashState { Roll = Bv(v["roll"]), Leap = Bv(v["leap"]), T = N(v["t"]), Dur = N(v["dur"]), A = N(v["a"]), Vx = 0, Vy = 0 };
  }
  static void ApplySet(Env E, Body b, string k, JToken v) {
    switch (k) {
      case "x": b.X = N(v); return;
      case "y": b.Y = N(v); return;
      case "face": b.Face = N(v); return;
      case "h": b.H = N(v); return;
      case "dead": b.Dead = Bv(v); return;
      case "down": b.Down = Bv(v); return;
    }
    if (b is Hero h) {
      switch (k) {
        case "dir": h.Dir = Str(v); return;
        case "moving": h.Moving = Bv(v); return;
        case "walkT": h.WalkT = N(v); return;
        case "reviveT": h.ReviveT = N(v); return;
        case "hurt": h.HurtT = N(v); return;
        case "swing": h.Swing = N(v); return;
        case "swingDur": h.SwingDur = N(v); return;
        case "swingA": h.SwingA = N(v); return;
        case "swingDir": h.SwingDir = N(v); return;
        case "shot": h.Shot = N(v); return;
        case "chargeT": h.ChargeT = N(v); return;
        case "castT": h.CastT = N(v); return;
        case "castKind": h.CastKind = Str(v); return;
        case "atkSeq": h.AtkSeq = (int)N(v); return;
        case "atk": h.Atk = Atk(v); return;
        case "dash": h.Dash = Dash(v); return;
        case "guardTime": h.GuardTime = N(v); return;
        case "gearVis": h.GearVis = v == null || v.Type == JTokenType.Null ? null : new GearVisual { Armor = Str(v["armor"]), Helmet = Str(v["helmet"]) }; return;
        case "weapon": h.Weapon = WeaponOf(E.P, v); return;
        case "stun": h.Status.Stun = N(v); return;
      }
    } else if (b is Enemy e) {
      switch (k) {
        case "dir": e.Dir = Str(v); return;
        case "moving": e.Moving = Bv(v); return;
        case "walkT": e.WalkT = N(v); return;
        case "deathT": e.DeathT = N(v); return;
        case "shattered": e.Shattered = Bv(v); return;
        case "spawnT": e.SpawnT = N(v); return;
        case "alpha": e.Alpha = N(v); return;
        case "hurt": e.HurtT = N(v); return;
        case "windT": e.WindT = N(v); return;
        case "windD": e.WindD = N(v); return;
        case "strikeT": e.StrikeT = N(v); return;
        case "atkA": e.AtkA = N(v); return;
        case "state": e.State = Str(v); return;
        case "jumpT": e.JumpT = N(v); return;
        case "jumpDur": e.JumpDur = N(v); return;
        case "vulnTime": e.VulnTime = N(v); return;
        case "dashing": e.Dashing = Bv(v); return;
        case "history": { e.History = new List<string>(); int n = (int)N(v); for (int i = 0; i < n; i++) e.History.Add("x"); return; }
        case "sinceSig": e.SinceSig = N(v); return;
        case "busy": e.Busy = N(v); return;
        case "stun": e.Status.Stun = N(v); return;
        case "filter": e.Filter = Str(v); return;
      }
    } else if (b is Npc n) {
      switch (k) {
        case "dir": n.Dir = Str(v); return;
        case "sprite": n.Sprite = Str(v); return;
      }
    } else if (b is Decoy d) {
      switch (k) {
        case "dir": d.Dir = Str(v); return;
      }
    }
    throw new Exception("нет поля " + k + " у " + b.GetType().Name);
  }
  static void SetR(TestHost r, JToken o) {
    if (o == null || o.Type == JTokenType.Null) return;
    if (Has(o, "time")) r.TimeV = N(o["time"]);
    if (Has(o, "entScale")) r.EntScaleV = N(o["entScale"]);
    if (Has(o, "zoom")) r.Zoom = N(o["zoom"]);
    if (Has(o, "dpr")) r.DprV = N(o["dpr"]);
    if (Has(o, "frameDt")) r.FrameDtV = N(o["frameDt"]);
  }
  static void DumpFx(Action<string> data, TestHost r, int from) {
    for (int i = from; i < r.List.Count; i++) {
      FxPart f = r.List[i];
      data("fx " + f.Kind + " " + string.Join(" ", new[] { Ctx.N(f.X), Ctx.N(f.Y), Ctx.N(f.Vx), Ctx.N(f.Vy), Ctx.N(f.Life), Ctx.N(f.Size), Ctx.N(f.Rot), Ctx.N(f.Vr), Ctx.N(f.Seed), Ctx.N(f.R), Ctx.N(f.W), Ctx.N(f.A) }) + " " + (f.Color ?? "") + " " + (f.Style ?? ""));
    }
  }
  // цикл частиц как в renderer.drawFx (новые частицы, добавленные во время обхода, рисуются в том же кадре)
  static void FxLoop(Action<string> data, TestHost r, Ctx g, int n, double dt) {
    for (int k = 0; k < n; k++) {
      r.TimeV += dt;
      for (int i = 0; i < r.List.Count; i++) {
        FxPart f = r.List[i];
        f.T += dt;
        if (f.Kind == "ep") { WeaponFX.DrawEP(g, f, dt); continue; }
        g.Save();
        if (WeaponFX.Draw(r, g, f, dt)) { g.Restore(); continue; }
        g.Restore();
      }
      r.List = r.List.FindAll((f) => f.T < f.Life);
      data("fx frame " + k + " n=" + r.List.Count + " shake=" + S(r.Shake));
    }
  }
  static AnimOpts Opts(JToken o) {
    var a = new AnimOpts();
    if (o != null && o.Type == JTokenType.Object) { a.Ghost = Bv(o["ghost"]); a.NoShadow = Bv(o["noShadow"]); a.Player = Bv(o["player"]); a.Npc = Bv(o["npc"]); }
    return a;
  }

  static void OpEnt(JObject sc, Action<string> data) {
    Seed(sc, 0);
    if (sc["warm"] is JArray warm) foreach (var k in warm) Assets.Anim(Str(k));
    Env E = MakeWorld(sc); var spec = (JObject)sc["ent"];
    Body e = MakeEnt(E, spec);
    if (Bv(sc["prefetch"])) Anim.Prefetch(E.W);
    Seed(sc, 1);
    Ctx g = GfxHost.CreateCanvas().GetContext();
    var r = new TestHost();
    foreach (JObject st in (JArray)sc["steps"]) {
      if (st["set"] is JObject set) foreach (var kv in set) ApplySet(E, e, kv.Key, kv.Value);
      SetR(r, st["r"]);
      if (Bv(st["clear"])) Anim.ClearCache();
      int n0 = r.List.Count;
      AnimOpts o = Opts(st["o"]);
      if (e is Decoy) o.Alpha = 0.55;
      double H = Anim.Draw(r, g, DrawTarget(e), o);
      data("H=" + S(H) + " fx=" + r.List.Count);
      DumpFx(data, r, n0);
    }
    if (Bv(sc["fxFrames"])) FxLoop(data, r, g, (int)N(sc["fxFrames"]), 1.0 / 60);
    AnimCacheInfo ci = Anim.CacheInfo();
    data("cache frames=" + ci.Frames + " mb=" + S(ci.Mb) + " rnd=" + S(U.Random()));
  }

  static void OpWfx(JObject sc, Action<string> data) {
    Seed(sc, 0);
    Env E = MakeWorld(sc);
    Hero h = E.W.MakeHero(Str(sc["hero"]) ?? "hunter", 200, 160, false);
    if (Bv(sc["weapon"])) h.Weapon = WeaponOf(E.P, sc["weapon"]);
    Seed(sc, 1);
    Ctx g = GfxHost.CreateCanvas().GetContext();
    var r = new TestHost();
    var projs = new List<Projectile>();
    foreach (JObject st in (JArray)sc["steps"]) {
      SetR(r, st["r"]);
      int n0 = r.List.Count;
      if (st["spawn"] is JObject sp) {
        var ev = new GameEvent {
          Type = "fx", Kind = Str(sp["kind"]), Style = Str(sp["style"]), Src = Str(sp["src"]) == "hero" ? h : null, A = N(sp["a"]), Dur = N(sp["dur"]), Range = N(sp["range"]), Dir = N(sp["dir"]),
          Big = Bv(sp["big"]), Full = Bv(sp["full"]), Charge = N(sp["charge"]), Color = Str(sp["color"]), El = Str(sp["el"]), X = N(sp["x"]), Y = N(sp["y"]), R = N(sp["r"]), Crit = Bv(sp["crit"]),
        };
        WeaponFX.Spawn(r, ev);
      }
      if (st["aura"] is JObject au) { h.ChargeT = N(au["chargeT"]); if (Bv(au["weapon"])) h.Weapon = WeaponOf(E.P, au["weapon"]); WeaponFX.ChargeAura(r, g, h, N(au["T"])); }
      if (Has(st, "emitScale")) WeaponFX.SetEmitScale(N(st["emitScale"]));
      if (st["auraEmit"] is JObject ae) WeaponFX.AuraEmit(r, Str(ae["el"]), N(ae["x"]), N(ae["y"]));
      if (st["emit"] is JObject m) {
        EmitOpts eo = null;
        if (m["o"] is JObject oo) eo = new EmitOpts { Jit = N(oo["jit"]), Speed = N(oo["speed"]), Size = N(oo["size"]), Life = N(oo["life"]), Vx = N(oo["vx"]), Vy = N(oo["vy"]) };
        double? a = m["a"] == null || m["a"].Type == JTokenType.Null ? (double?)null : N(m["a"]);
        WeaponFX.EmitEl(r, Str(m["el"]), N(m["x"]), N(m["y"]), N(m["n"]), a, N(m["spread"]), eo);
      }
      if (st["rgba"] is JArray rg) foreach (JArray pair in rg) { string hex = Str(pair[0]); double a = N(pair[1]); data("rgba " + S(hex) + " " + S(a) + " = " + WeaponFX.Rgba(hex, a)); }
      if (st["proj"] is JObject pj) projs.Add(new Projectile {
        ProjKind = Str(pj["kind"]), Owner = Str(pj["owner"]), X = N(pj["x"]), Y = N(pj["y"]), Vx = N(pj["vx"]), Vy = N(pj["vy"]), R = N(pj["r"]), Color = Str(pj["color"]),
        El = Str(pj["el"]), Icon = Str(pj["icon"]), Born = N(pj["born"]),
      });
      if (Has(st, "projFrames")) {
        int nf = (int)N(st["projFrames"]);
        for (int k = 0; k < nf; k++) {
          r.TimeV += 1.0 / 60;
          foreach (Projectile p in projs) {
            p.X += p.Vx / 60; p.Y += p.Vy / 60;
            WeaponFX.Trail(g, p);
            if (p.Owner == "player" && p.ProjKind != "shard") WeaponFX.ProjEmit(r, p);
            data("thrown " + B(WeaponFX.Thrown(g, p, r.TimeV)));
          }
        }
      }
      data("fx=" + r.List.Count);
      DumpFx(data, r, n0);
      if (Has(st, "fx")) FxLoop(data, r, g, (int)N(st["fx"]), Has(st, "dt") ? N(st["dt"]) : 1.0 / 60);
    }
    data("rnd=" + S(U.Random()));
  }

  static void Op(JObject sc, Action<string> data) {
    switch ((string)sc["op"]) {
      case "ent": OpEnt(sc, data); break;
      case "wfx": OpWfx(sc, data); break;
      default: throw new Exception("нет операции " + (string)sc["op"]);
    }
  }

  // Полный журнал C# одного сценария в файл (для разбора расхождений: сравнить с parity_render_anim_gen.js --dump N).
  public static void DumpScenario(int i, string file) {
    I18n.Lang = "ru";
    Src = new FileData(Root);
    D = DataLoader.Load(Src);
    ProfileService.Init(D); Combat.Init(D);
    U.NowMs = () => NOW;
    U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
    var sc = (JObject)((JArray)LoadJson("parity_render_anim.json")["scenarios"])[i];
    var lines = new List<string>();
    Reset(sc); Canvas.ResetIds();
    Ctx.Log = (s) => lines.Add(s);
    try { Op(sc, (s) => lines.Add("# " + s)); } finally { Ctx.Log = null; }
    System.IO.File.WriteAllText(file, string.Join("\n", lines) + "\n");
  }

  public static int Run(string only = null) {
    I18n.Lang = "ru";
    Src = new FileData(Root);
    D = DataLoader.Load(Src);
    ProfileService.Init(D); Combat.Init(D);
    var oldNow = U.NowMs; var oldLocal = U.LocalTime; var oldSurf = GfxHost.NewSurface; var oldRnd = U.RandomSource;
    U.NowMs = () => NOW;
    U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
    try { return RenderParity.Run("anim", Reset, Op, only); }
    finally { U.NowMs = oldNow; U.LocalTime = oldLocal; GfxHost.NewSurface = oldSurf; U.RandomSource = oldRnd; }
  }
}

}
