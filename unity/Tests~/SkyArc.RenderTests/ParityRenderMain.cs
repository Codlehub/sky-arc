// Паритет рендера, часть 3: главный рендер и дополнения (Render/Renderer*.cs, RenderExtras*.cs) против parity_render_main.json
// (node parity_render_main_gen.js). Каждый сценарий — игра по сценарию на слитом ядре: профиль, сцены, кадры с вводом бота,
// телепорты, погода, маунты; Renderer.Render(dt) каждый кадр. Журнал canvas сравнивается по кадрам (число строк и свёртка);
// при расхождении печатается первый несовпавший кадр и первая несовпавшая строка (полный журнал JS — через --dump).
// Операции и бот — строка в строку как в генераторе.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.RenderTests.RenderParity;

namespace SkyArc.RenderTests {

public static partial class ParityRenderMain {
  static GameData D;
  static FileData Src;

  sealed class CountRnd : IRandomSource {
    readonly Mulberry m; public long Calls;
    public CountRnd(uint seed) { m = new Mulberry(seed); }
    public double Next() { Calls++; return m.Next(); }
  }
  sealed class Storage : IStorage {
    readonly Dictionary<string, string> s = new Dictionary<string, string>();
    public string Get(string k) { string v; return s.TryGetValue(k, out v) ? v : null; }
    public void Set(string k, string v) { s[k] = v; }
  }
  // UI-заглушка: сцена → renderer.setWorld, события → renderer.onEvent (как onScene/onEvents в ui.js)
  sealed class Ui : IGameUI {
    public Renderer R;
    public void OnScene(string scene, World w) { R.SetWorld(w); }
    public void OnEvents(List<GameEvent> events) { foreach (var ev in events) R.OnEvent(ev); }
    public void OpenPanel(string action, Body obj) { }
    public void ShowReward(GameEvent ev) { }
    public void ShowDefeat(RunStats stats, LevelDef level, string mode) { }
    public void OnRunEnd(string reason, RunStats stats, LevelDef level, List<string> lost) { }
    public void ShowBlessing(GameEvent ev) { }
    public void Achievement(AchievementDef a) { }
    public void Banner(string text, string sub) { }
    public Enemy Boss { get; set; }
  }

  static JObject Strict(string s) { using (var r = new JsonTextReader(new StringReader(s)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double }) return JObject.Load(r); }

  // ---------- бот (bot в генераторе) ----------
  static GameInput Bot(World w, Renderer r, int f, string kind, double a, double b, MousePoint mouse) {
    var inp = new GameInput(); Hero p = w.Player;
    if (kind == "walk") { inp.MoveX = a; inp.MoveY = b; return inp; }
    if (kind == "idle") return inp;
    Enemy best = null; double bd = double.PositiveInfinity;
    foreach (Enemy e in w.Enemies) {
      if (e.Dead || e.SpawnT > 0 || e.Hidden) continue;
      double dx = e.X - p.X, dy = e.Y - p.Y, d2 = dx * dx + dy * dy;
      if (d2 < bd) { bd = d2; best = e; }
    }
    if (best != null) {
      double d = Math.Sqrt(bd);
      if (d > 40) { inp.MoveX = (best.X - p.X) / d; inp.MoveY = (best.Y - p.Y) / d; }
      inp.Attack = true;
      if (kind == "slay" && f % 12 == 6) w.HitEnemy(best, 40, new HitOpts(), p);
    } else {
      double dx, dy;
      if (w.Dungeon != null && w.Dungeon.ObjectiveDir(out dx, out dy)) { inp.MoveX = dx; inp.MoveY = dy; }
      inp.Attack = f % 2 == 0;
    }
    inp.Skill = f % 97 == 40; inp.Ult = f % 211 == 150; inp.Dodge = f % 173 == 90;
    inp.Potion = p.Hp < p.MaxHp * 0.35 && f % 50 == 0;
    inp.Interact = f % 45 == 20;
    if (kind == "aim" && mouse != null) { double[] q = r.ToWorld(mouse.X, mouse.Y); inp.AimX = q[0]; inp.AimY = q[1]; }
    return inp;
  }

  static string Seg(List<string> log, int a, int b, out int n) {
    n = b - a;
    using (var h = SHA1.Create()) {
      var enc = new UTF8Encoding(false);
      for (int i = a; i < b; i++) { byte[] x = enc.GetBytes(Norm(log[i]) + "\n"); h.TransformBlock(x, 0, x.Length, null, 0); }
      h.TransformFinalBlock(new byte[0], 0, 0);
      var sb = new StringBuilder();
      foreach (byte x in h.Hash) sb.Append(x.ToString("x2"));
      return sb.ToString().Substring(0, 12);
    }
  }

  // Сценарий целиком: журнал и границы кадров.
  static void RunScenario(JObject sc, List<string> log, List<int[]> bounds, List<string> hashes) {
    long NOW = (long)(double)sc["now"];
    U.ResetUid(1000);
    Renderer.NavDebug = false;
    var rnd = new CountRnd((uint)(int)sc["rngSeed"]);
    U.RandomSource = rnd;
    U.NowMs = () => NOW; RenderEnv.NowMs = () => NOW;
    U.LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime;
    RenderEnv.Vw = (double)sc["vw"]; RenderEnv.Vh = (double)sc["vh"]; RenderEnv.Dpr = (double)sc["dpr"];
    RenderEnv.MousePos = null;
    var ui = new Ui();
    var game = new Game(D, new Storage(), ui);
    game.Profile = ProfileData.FromJObject(Strict((string)sc["profile"])); game.FestShown = false; game.World = null; game.Scene = "title";
    var r = new Renderer(GfxHost.CreateCanvas());
    ui.R = r;
    int fstart = 0, fi = 0;
    Action<string> data = (s) => log.Add("# " + s);
    foreach (JArray op in (JArray)sc["ops"]) {
      string k = (string)op[0]; World w = game.World;
      switch (k) {
        case "hub": game.StartHub(); break;
        case "scene": game.GoScene((string)op[1]); break;
        case "season": game.Profile.Settings.DevSeason = (string)op[1]; break;
        case "level": game.StartLevel((string)op[1], (double)op[2] > 1 ? new LevelStartOpts { Tier = (double)op[2] } : null); if (game.World != null) game.World.AutoChoice = true; break;
        case "abyss": game.StartAbyss(); if (game.World != null) game.World.AutoChoice = true; break;
        case "rush": game.StartBossRush(); if (game.World != null) game.World.AutoChoice = true; break;
        case "weekly": { var ids = new List<string>(); foreach (var x in (JArray)op[1]) ids.Add((string)x); game.StartWeekly(ids); if (game.World != null) game.World.AutoChoice = true; break; }
        case "view": RenderEnv.Vw = (double)op[1]; RenderEnv.Vh = (double)op[2]; RenderEnv.Dpr = (double)op[3]; r.Resize(); break;
        case "mouse": RenderEnv.MousePos = new MousePoint { X = (double)op[1], Y = (double)op[2] }; break;
        case "weather": Modes.SetWeather(w, (string)op[1]); break;
        case "hurt": w.Player.Hp = w.Player.MaxHp * (double)op[1]; break;
        case "hurtMount": if (w.Player.Mount != null) w.Player.Mount.Hp = w.Player.Mount.MaxHp * (double)op[1]; break;
        case "quest": Quests.Start(game, (string)op[1]); break;
        case "dismount": if (w.Player.Mount != null) w.Dismount(w.Player, false); break;
        case "mountIcons": foreach (string id in D.Sys.Mounts.Keys) RenderExtras.MountIconURL(id); break;
        case "kit": Kit(w, r); break;
        case "reveal": { ProcInfo P = w.Nav.Proc; if (P != null && P.Secrets != null && P.Secrets.Count > 0) w.RevealSecret(P.Secrets[0].Room); break; }
        case "navDebug": Renderer.NavDebug = (bool)op[1]; break;
        case "decoy": w.Decoys.Add(new Decoy { X = w.Player.X + 30, Y = w.Player.Y, T = 3, Sprite = w.Player.Sprite, Dir = w.Player.Dir }); break;
        case "bomb": w.Bombs.Add(new Bomb { X = w.Player.X - 40, Y = w.Player.Y + 10, T = 0.9, Dmg = 5 }); break;
        case "surf": {   // поверхности вокруг героя: огонь (потом пепел), лужи, лужа под током
          if (w.Surf == null) break;
          ProcInfo P = w.Nav.Proc; double T = P.T; int tx = (int)Math.Floor(w.Player.X / T), ty = (int)Math.Floor(w.Player.Y / T);
          for (int dy = -2; dy <= 2; dy++) for (int dx = -3; dx <= 3; dx++) {
            int x = tx + dx, y = ty + dy;
            if (x < 0 || y < 0 || x >= P.Tw || y >= P.Th || dx == 0) continue;
            if (dx < 0) Env.Ignite(w, y * P.Tw + x, true); else Env.Soak(w, y * P.Tw + x, 1);
          }
          Env.Electrify(w, ty * P.Tw + tx + 2);
          break;
        }
        case "fx": {   // все виды renderer.spawnFx и числа урона со строкой и меткой (как в генераторе)
          Hero p = w.Player; double x = p.X, y = p.Y; Enemy e = w.Enemies.Find((q) => !q.IsBoss && !string.IsNullOrEmpty(q.Sprite));
          var list = new List<GameEvent> {
            new GameEvent { Kind = "slash", X = x, Y = y - 16, A = 0.4, R = 34, W = 1.8, Color = "#ffd23f", Dir = 1 }, new GameEvent { Kind = "impact", X = x, Y = y }, new GameEvent { Kind = "impact", X = x, Y = y, R = 60 },
            new GameEvent { Kind = "roots", X = x, Y = y }, new GameEvent { Kind = "thrust", X = x, Y = y, A = 0.5, Len = 40 }, new GameEvent { Kind = "slashBig", X = x, Y = y, A = 1, R = 30 },
            new GameEvent { Kind = "portal", X = x + 20, Y = y, Big = true }, new GameEvent { Kind = "portal", X = x - 20, Y = y }, new GameEvent { Kind = "trail", X = x, Y = y, A = 2, Len = 50, Color = "#cfe3ff" },
            new GameEvent { Kind = "charge", X = x, Y = y, Color = "#ffd23f" }, new GameEvent { Kind = "charge", X = x, Y = y, Color = "#ffd23f", T = 0.3 },
            new GameEvent { Kind = "lob", X1 = x, Y1 = y, X2 = x + 60, Y2 = y + 30, Color = "#333" }, new GameEvent { Kind = "lob", X1 = x, Y1 = y, X2 = x - 60, Y2 = y, Color = "#f33", T = 0.4 },
            new GameEvent { Kind = "bolt", X1 = x, Y1 = y - 40, X2 = x + 80, Y2 = y }, new GameEvent { Kind = "poof", X = x, Y = y }, new GameEvent { Kind = "nova", X = x, Y = y, R = 50, Color = "#fff", Small = true },
            new GameEvent { Kind = "death", X = x, Y = y, Color = "#f0f" }, new GameEvent { Kind = "heal", X = x, Y = y }, new GameEvent { Kind = "dust", X = x, Y = y },
            new GameEvent { Kind = "sparkle", X = x, Y = y, Color = "#ffd23f" }, new GameEvent { Kind = "spark", X = x, Y = y, Color = "#9fe8ff" },
          };
          if (e != null) list.Add(new GameEvent { Kind = "death", X = e.X, Y = e.Y, Color = "#ff0", Src = e });
          foreach (var f in list) w.Emit("fx", f);
          w.Emit("dmg", new GameEvent { X = x, Y = y - 30, VText = "Промах!", Color = "#fff", Small = true });
          w.Emit("dmg", new GameEvent { X = x, Y = y - 40, V = 77, Color = "#ffd23f", Crit = true, Tag = "КРИТ" });
          w.Emit("dmg", new GameEvent { X = x, Y = y - 50, V = 12.5, Color = "#9fe3ff", Tag = "щит" });
          w.Emit("shake", new GameEvent { Power = 6 });
          break;
        }
        case "tpNpc": {
          Npc n = w.Npcs.Find((q) => q.Id == (string)op[1]);
          if (n != null) { double[] pt = w.Nav.NearestFree(n.X, n.Y + 30, 9, 40) ?? new[] { n.X, n.Y + 30 }; w.Player.X = pt[0]; w.Player.Y = pt[1]; }
          data("tpNpc " + (string)op[1] + " " + (n != null ? Ctx.N(w.Player.X) + "," + Ctx.N(w.Player.Y) : "нет"));
          break;
        }
        case "clear": if (w.Dungeon != null) foreach (Room rm in w.Dungeon.Rooms) rm.Cleared = true; break;
        case "mount": { Mount m = w.SpawnMount((string)op[1], w.Player.X + 20, w.Player.Y); if (m != null) w.MountUp(w.Player, m); break; }
        case "freeMount": w.SpawnMount((string)op[1], w.Player.X + 40 + w.Mounts.Count * 30, w.Player.Y + 10); break;
        case "tp": {
          double[] to = null; string where = (string)op[1];
          if (w.Dungeon == null) { }   // герой пал, сцена — хаб
          else if (where == "boss") { Room b = w.Dungeon.BossRoom; to = new[] { b.X, b.Y }; }
          else if (where == "combat") { Room rm = w.Dungeon.Rooms[(int)op[2] % w.Dungeon.Rooms.Count]; to = new[] { rm.X, rm.Y }; }
          else if (where == "special") { NavRoom nr = w.Nav.Rooms.Find((q) => q.Type == (string)op[2]); if (nr != null) to = new[] { nr.X, nr.Y }; }
          if (to != null) { double[] pt = w.Nav.NearestFree(to[0], to[1], 9, 40) ?? to; w.Player.X = pt[0]; w.Player.Y = pt[1]; }
          data("tp " + where + " " + (to != null ? Ctx.N(w.Player.X) + "," + Ctx.N(w.Player.Y) : "нет"));
          break;
        }
        case "frames": {
          int n = (int)op[1]; string bot = (string)op[2];
          double a = op.Count > 3 ? (double)op[3] : 0, b = op.Count > 4 ? (double)op[4] : 0;
          for (int i = 0; i < n; i++) {
            double dt = fi % 7 == 3 ? 0.033 : 1.0 / 60;
            World g = game.World;
            GameInput inp = g != null ? Bot(g, r, fi, bot, a, b, RenderEnv.MousePos) : new GameInput();
            game.Update(dt, inp);
            r.Render(dt);
            World ww = game.World;
            data("f=" + fi + " rnd=" + rnd.Calls + (ww != null ? " " + ww.Kind + " p=" + Ctx.N(ww.Player.X) + "," + Ctx.N(ww.Player.Y) + " hp=" + Ctx.N(ww.Player.Hp) + " e=" + ww.Enemies.Count +
              " pr=" + ww.Projectiles.Count + " hz=" + ww.Hazards.Count + " loot=" + ww.LootList.Count : " нет мира") + " fx=" + r.Fx.Count + " n=" + r.Nums.Count);
            int cnt; hashes.Add(Seg(log, fstart, log.Count, out cnt)); bounds.Add(new[] { fstart, log.Count });
            fstart = log.Count; fi++;
          }
          break;
        }
        default: throw new Exception("нет операции " + k);
      }
    }
    if (fstart < log.Count) { int cnt; hashes.Add(Seg(log, fstart, log.Count, out cnt)); bounds.Add(new[] { fstart, log.Count }); }
  }

  static void Reset() {
    GfxHost.LoadImage = LoadStub;
    GfxHost.NewSurface = (w, h) => new NullSurface(w, h);
    Tiles.ResetCaches(); UiIcons.ResetCaches(); Assets.ResetCaches(); Anim.ResetAll(); WeaponFX.ResetAll(); RenderExtras.ResetCaches(); Renderer.ResetCaches();
    UiIcons.Init(D); Assets.Preload(D, Src);
  }

  // Совпадают ли журналы с допуском: одинаковый текст вне чисел, числа — в пределах 0.001 (оба NaN — равны).
  // Возвращает число строк, совпавших только с допуском, или −1.
  static readonly System.Text.RegularExpressions.Regex NUMS = new System.Text.RegularExpressions.Regex(@"-?[0-9]+(?:\.[0-9]+)?(?:e[-+]?[0-9]+)?|NaN|-?Infinity", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.CultureInvariant);
  static int Tolerant(List<string> js, List<string> cs) {
    int near = 0;
    for (int k = 0; k < js.Count; k++) {
      string a = Norm(js[k]), b = Norm(cs[k]);
      if (a == b) continue;
      if (a.StartsWith("#", StringComparison.Ordinal) || b.StartsWith("#", StringComparison.Ordinal)) return -1;
      var ma = NUMS.Matches(a); var mb = NUMS.Matches(b);
      if (ma.Count != mb.Count || NUMS.Replace(a, "#") != NUMS.Replace(b, "#")) return -1;
      for (int q = 0; q < ma.Count; q++) {
        double x = Js.Num(ma[q].Value), y = Js.Num(mb[q].Value);
        if (double.IsNaN(x) && double.IsNaN(y)) continue;
        if (!(Math.Abs(x - y) <= 0.0011 + 1e-9 * Math.Abs(x))) return -1;
      }
      near++;
    }
    return near;
  }

  // Полный журнал JS (генератор --dump i).
  static List<string> Dump(int i) {
    string file = Path.Combine(Here, "parity_render_main.dump." + i + ".log");
    bool mine = !File.Exists(file);
    if (mine) {
      try {
        var psi = new ProcessStartInfo("node", "\"" + Path.Combine(Here, "parity_render_main_gen.js") + "\" --dump " + i) { WorkingDirectory = Here, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd(); p.WaitForExit(); }
      } catch (Exception) { }
    }
    if (!File.Exists(file)) return null;
    var lines = new List<string>(File.ReadAllText(file, Encoding.UTF8).Split('\n'));
    if (lines.Count > 0 && lines[lines.Count - 1] == "") lines.RemoveAt(lines.Count - 1);
    if (mine) File.Delete(file);
    return lines;
  }

  public static int Run(string only = null) {
    I18n.Lang = "ru";
    Src = new FileData(Root);
    D = DataLoader.Load(Src);
    var oldNow = U.NowMs; var oldRnd = U.RandomSource; var oldLocal = U.LocalTime;
    JObject E = LoadJson("parity_render_main.json");
    var scs = (JArray)E["scenarios"];
    int fails = 0, n = 0, tolScen = 0; long total = 0, frames = 0, tolLines = 0;
    var t0 = DateTime.Now;
    try {
      for (int i = 0; i < scs.Count; i++) {
        if (only != null && only != i.ToString()) continue;
        var sc = (JObject)scs[i];
        n++;
        var log = new List<string>(); var bounds = new List<int[]>(); var hashes = new List<string>();
        string err = null;
        try {
          Reset();
          Canvas.ResetIds();
          Ctx.Log = (s) => log.Add(s);
          RunScenario(sc, log, bounds, hashes);
        } catch (Exception e) {
          err = e.GetType().Name + ": " + e.Message + " | " + string.Join(" | ", e.StackTrace.Split('\n'), 0, Math.Min(4, e.StackTrace.Split('\n').Length)).Replace("\r", "");
        } finally { Ctx.Log = null; }
        total += log.Count; frames += hashes.Count;
        // отладка: RENDER_CS_DUMP=1 — журнал C# в parity_render_main.cs.<i>.log (пара к --dump генератора)
        if (Environment.GetEnvironmentVariable("RENDER_CS_DUMP") == "1") File.WriteAllText(Path.Combine(Here, "parity_render_main.cs." + i + ".log"), string.Join("\n", log) + "\n", new UTF8Encoding(false));
        var jf = (JArray)sc["frames"];
        int bad = -1;
        for (int f = 0; f < Math.Max(jf.Count, hashes.Count); f++) {
          if (f >= jf.Count || f >= hashes.Count || (string)jf[f][1] != hashes[f] || (int)jf[f][0] != bounds[f][1] - bounds[f][0]) { bad = f; break; }
        }
        bool ok = err == null && bad < 0 && log.Count == (int)sc["lines"] && Sha1(log, true) == (string)sc["hash"];
        if (ok) continue;
        // Последний бит Math.sin/cos в V8 и .NET может различаться: изредка число на границе округления до 3 знаков
        // уходит в соседнее (1928.199 / 1928.2). Такие строки сравниваются с допуском ±0.001 по полному журналу JS.
        if (err == null && log.Count == (int)sc["lines"]) {
          var full = Dump(i);
          int near = full != null && full.Count == log.Count ? Tolerant(full, log) : -1;
          if (near >= 0) { tolLines += near; tolScen++; continue; }
        }
        fails++;
        Console.WriteLine("FAIL #" + i + " «" + (string)sc["name"] + "»: строк " + log.Count + " (JS " + (int)sc["lines"] + "), кадров " + hashes.Count + " (JS " + jf.Count + ")" +
          (bad >= 0 ? ", первый несовпавший кадр " + bad : "") + (err != null ? "\n    исключение " + err : ""));
        // первая несовпавшая строка
        var head = (JArray)sc["head"];
        int at = -1; string js = null, cs = null;
        for (int k = 0; k < head.Count; k++) {
          string x = (string)head[k], y = k < log.Count ? log[k] : "<нет строки>";
          if (Norm(x) != Norm(y)) { at = k; js = x; cs = y; break; }
        }
        if (at < 0) {
          var full = Dump(i);
          if (full == null) Console.WriteLine("    полный журнал JS не получен (node parity_render_main_gen.js --dump " + i + ")");
          else for (int k = 0; k < Math.Max(full.Count, log.Count); k++) {
            string x = k < full.Count ? full[k] : "<нет строки>", y = k < log.Count ? log[k] : "<нет строки>";
            if (Norm(x) != Norm(y)) { at = k; js = x; cs = y; break; }
          }
          if (at >= 0 && full != null) {
            // последняя строка данных перед расхождением (номер кадра, состояние ядра)
            for (int k = at - 1; k >= 0; k--) if (full[k].StartsWith("# f=", StringComparison.Ordinal)) { Console.WriteLine("    после кадра: " + full[k]); break; }
          }
        }
        if (at >= 0) Console.WriteLine("    строка " + (at + 1) + ":\n      JS: " + js + "\n      C#: " + cs);
      }
    } finally { U.NowMs = oldNow; U.RandomSource = oldRnd; U.LocalTime = oldLocal; }
    if (tolScen > 0) Console.WriteLine("  в пределах ±0.001 (последний бит sin/cos): строк " + tolLines + " в " + tolScen + " сценариях");
    Console.WriteLine("render renderer: сценариев " + n + ", кадров " + frames + ", строк журнала " + total + ", расхождений " + fails + ", " +
      (DateTime.Now - t0).TotalSeconds.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " с");
    return fails == 0 ? 0 : 1;
  }
}

}
