// Паритет рендера, часть 1: тайлы, иконки, картинки (Render/Tiles*.cs, UiIcons.cs, Assets.cs) против
// parity_render_tiles.json (node parity_render_tiles_gen.js). Операции сценариев — те же, что в генераторе, строка в строку.
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.RenderTests.RenderParity;

namespace SkyArc.RenderTests {

public static class ParityRenderTiles {
  static GameData D;
  static FileData Src;

  // ключ палитры из эталона: число этажа или 'lobby'
  static int Key(JToken t) { return t.Type == JTokenType.String ? Tiles.KeyOf((string)t, 0) is int k && k != 0 ? k : int.Parse((string)t) : (int)t; }
  static string KeyStr(JToken t) { return t.Type == JTokenType.String ? (string)t : S((double)t); }
  static string Str(JToken t) { return t == null || t.Type == JTokenType.Null ? null : (string)t; }
  static List<string> Strs(JToken t) { var o = new List<string>(); foreach (var x in (JArray)t) o.Add(Str(x)); return o; }

  static void Reset(JObject sc) {
    bool none = sc["noImages"] != null && (bool)sc["noImages"];
    GfxHost.LoadImage = none ? (Func<string, IImage>)LoadNone : LoadStub;
    Tiles.ResetCaches(); UiIcons.ResetCaches(); Assets.ResetCaches();
    UiIcons.Init(D); Assets.Preload(D, Src);
    U.RandomSource = new Mulberry(sc["rngSeed"] != null ? (uint)(int)sc["rngSeed"] : 12345u);
  }

  // ---------- карты ----------
  static NavGrid MakeNav(JObject m) {
    if ((string)m["kind"] == "town") return new NavGrid(ProcGen.Town());
    if ((string)m["kind"] == "lobby") return new NavGrid(ProcGen.Lobby(new ProcLobbyOpts { Season = Str(m["season"]), Town = (bool)m["town"] }));
    return new NavGrid(ProcGen.Dungeon(new ProcDungeonOpts { Seed = (long)m["seed"], Combat = (int)m["combat"], Specials = Strs(m["specials"]), Floor = (int)m["floor"], Level = Str(m["level"]) }));
  }
  // Искусственная правка карты (как mutate в генераторе): все поверхности, все наземные детали, все спрайты.
  static void Mutate(NavGrid nav, JObject mut) {
    ProcInfo P = nav.Proc;
    if (mut["ground"] != null && (bool)mut["ground"]) {
      if (P.Ground == null) P.Ground = new byte[P.Tw * P.Th];
      for (int y = 0; y < P.Th; y++) for (int x = 0; x < P.Tw; x++) { int i = y * P.Tw + x; if (P.Tiles[i] == ProcGen.FLOOR) P.Ground[i] = (byte)Math.Floor(Tiles.Hash(x, y, 777) * 11); }
    }
    List<string> decals = mut["decals"] != null ? Strs(mut["decals"]) : null, types = mut["types"] != null ? Strs(mut["types"]) : null;
    int nf = 0, np = 0;
    foreach (ProcDeco d in P.Deco) {
      if (d.Flat) { if (decals != null) d.Type = decals[nf++ % decals.Count]; }
      else if (!d.Station && d.Type != "rug" && d.Type != "dais" && types != null) d.Type = types[np++ % types.Count];
    }
  }

  static void Op(JObject sc, Action<string> data) {
    switch ((string)sc["op"]) {
      case "themes": {
        var keys = new List<string>();
        foreach (var k in Tiles.THEMES.Keys) keys.Add(k == Tiles.LOBBY ? "lobby" : k == Tiles.TOWN ? "town" : k.ToString());
        data("TP=" + Tiles.TP + " keys=" + string.Join(",", keys));
        foreach (var k in (JArray)sc["keys"]) {
          TileTheme th = Tiles.Theme(Key(k));
          data("theme " + KeyStr(k) + " " + string.Join(" ", new[] { th.Name, string.Join("/", th.Floor), th.Seam, string.Join("/", th.Face), th.Top, th.Rim, th.Void, th.VoidDot, th.Accent, th.Grass, th.Detail, th.Torch }));
        }
        int n = (int)sc["n"];
        int[] ss = { 0, 1, 9, 60, 151, 777 };
        for (int i = 0; i < n; i++) {
          int x = (i * 37) % 211 - 5, y = (i * 91) % 173 - 3, s = ss[i % 6];
          double h = s != 0 ? Tiles.Hash(x, y, s) : Tiles.Hash(x, y);
          data("hash " + x + " " + y + " " + s + " = " + S(U.Round(h * 4294967296)));
        }
        break;
      }
      case "build": {
        NavGrid nav = MakeNav((JObject)sc["map"]);
        if (sc["mut"] != null) Mutate(nav, (JObject)sc["mut"]);
        Canvas c = Tiles.Build(nav, Key(sc["key"]));
        data("map " + c.Name + " " + c.Width + "x" + c.Height + " deco=" + nav.Proc.Deco.Count + " rooms=" + nav.Rooms.Count);
        break;
      }
      case "decor": {
        NavGrid nav = MakeNav((JObject)sc["map"]);
        if (sc["mut"] != null) Mutate(nav, (JObject)sc["mut"]);
        ProcInfo P = nav.Proc;
        List<DecorItem> list = Tiles.Decor(nav, Key(sc["key"]));
        data("decor n=" + list.Count);
        for (int i = 0; i < list.Count; i++) {
          DecorItem d = list[i];
          data("decor " + i + " kind=" + d.Kind + " type=" + d.Type + " wall=" + B(d.Wall) + " flat=" + B(d.Flat) + " torch=" + B(d.Torch) +
            " img=" + (d.Img != null ? d.Img.Name + ":" + d.Img.Width + "x" + d.Img.Height : "null") + " x=" + S(d.X) + " y=" + S(d.Y) + " dw=" + S(d.Dw) + " dh=" + S(d.Dh) +
            " ax=" + S(d.Ax) + " ay=" + S(d.Ay) + " th=" + (d.Th != null ? d.Th.Name : "null") + " text=" + S(d.Text) + " arrow=" + S(d.Arrow) +
            " src=" + (d.Src != null ? P.Deco.IndexOf(d.Src) : -1) + " ph=" + S(d.Ph) + " T=" + S(d.T) + " v=" + d.V);
        }
        Ctx g = GfxHost.CreateCanvas().GetContext();
        foreach (var tt in (JArray)sc["times"]) { double t = (double)tt; data("t=" + S(t)); foreach (DecorItem d in list) Tiles.DrawDecor(g, d, t); }
        break;
      }
      case "sprites": {
        TileTheme th = Tiles.Theme(Key(sc["key"]));
        data("theme " + th.Name);
        foreach (JArray it in (JArray)sc["list"]) {
          string type = (string)it[0], extra = Str(it[1]);
          Canvas a = extra == null ? Tiles.Sprite(type, th) : Tiles.Sprite(type, th, extra);
          data("sprite " + type + "|" + S(extra) + " -> " + (a != null ? a.Name + " " + a.Width + "x" + a.Height : "null"));
          Canvas b = extra == null ? Tiles.Sprite(type, th) : Tiles.Sprite(type, th, extra);
          data("again same=" + B(a == b) + " " + (b != null ? b.Name : "null"));
        }
        break;
      }
      case "glow": {
        Ctx g = GfxHost.CreateCanvas().GetContext();
        foreach (JArray c in (JArray)sc["calls"]) Tiles.Glow(g, (double)c[0], (double)c[1], (double)c[2], (string)c[3], (double)c[4]);
        break;
      }
      case "icons": {
        bool html = sc["html"] != null && (bool)sc["html"];
        foreach (var t in (JArray)sc["ids"]) {
          string id = (string)t;
          IImage a = UiIcons.IconFor(id);
          data("icon " + id + " -> " + ImgName(a));
          IImage b = UiIcons.IconFor(id);
          data("again same=" + B(a == b));
          if (html) {   // html(id) из JS → Image(id) и GlowColor(id)
            IImage im = UiIcons.Image(id);
            data("html " + id + " src=" + (im != null ? im.Name : "null") + " glow=" + S(UiIcons.GlowColor(id)));
          }
        }
        break;
      }
      case "frames": {
        var keys = Strs(sc["keys"]); var dirs = Strs(sc["dirs"]); var tints = Strs(sc["tints"]);
        foreach (string key in keys) foreach (string dir in dirs) foreach (string tint in tints) data("frame " + key + " " + dir + " " + S(tint) + " -> " + FrameLine(Assets.Frame(key, dir, tint)));
        foreach (string key in keys) {
          SpriteFrame fr = Assets.Frame(key, "down");
          if (fr == null) { data("sil " + key + " null"); continue; }
          Canvas a = Assets.Silhouette(fr.Img), b = Assets.Silhouette(fr.Img);
          data("sil " + key + " " + ImgName(a) + " same=" + B(a == b));
        }
        for (int i = 0; i < Math.Min(3, keys.Count); i++) {
          string key = keys[i];
          SpriteFrame fr = Assets.Frame(key, "left", tints[tints.Count - 1]);
          if (fr == null) { data("silTint " + key + " null"); continue; }
          Canvas a = Assets.Silhouette(fr.Img), b = Assets.Silhouette(fr.Img);
          data("silTint " + key + " " + ImgName(a) + " same=" + B(a == b));
        }
        break;
      }
      case "maps": {
        var names = Strs(sc["names"]); var filters = Strs(sc["filters"]);
        foreach (string n in names) Assets.LoadMap(n);
        data("mapSrc " + Assets.MapSrc("hub"));
        foreach (string n in names) foreach (string f in filters) {
          IImage a = Assets.MapImage(n, f), b = Assets.MapImage(n, f);
          data("map " + n + " " + S(f) + " -> " + ImgName(a) + " same=" + B(a == b));
        }
        foreach (string k in Strs(sc["icons"])) data("icon " + k + " -> " + ImgName(Assets.Icon(k)));
        break;
      }
      case "anims": {
        var keys = Strs(sc["keys"]); var tints = Strs(sc["tints"]);
        bool none = sc["noImages"] != null && (bool)sc["noImages"];
        Func<AnimRef, string, string> line = (r, key) => r != null ? "img=" + ImgName(r.Img) + " def=" + B(r.Def == Assets.Anims[key]) + " clips=" + r.Def.Clips.Count : "null";
        foreach (string key in keys) {
          data("hasAnim " + key + " " + B(Assets.HasAnim(key)));
          data("anim " + key + " -> " + line(Assets.Anim(key, null), key));
          foreach (string tint in tints) {
            AnimRef b = Assets.Anim(key, tint), c = Assets.Anim(key, tint);
            data("anim " + key + " " + tint + " -> " + line(b, key) + " sameImg=" + B(b != null && c != null && b.Img == c.Img));
          }
        }
        foreach (string key in keys) {
          AnimDef a = Assets.Anims[key];
          if (a == null) continue;
          data("def " + key + " src=" + string.Join("|", a.Src) + " ppu=" + S(a.Ppu) + " h=" + S(a.H));
          foreach (var cp in a.Clips) {
            AnimClipDef c = cp.Value;
            double sum = 0;
            foreach (double[] f in c.Frames) foreach (double v in f) sum += v;
            data("clip " + key + "." + cp.Key + " fps=" + S(c.Fps) + " n=" + c.Frames.Length + " len=" + (c.Frames.Length > 0 ? c.Frames[0].Length : 0) + " sum=" + S(sum) + " loop=" + B(c.Loop) + " hw=" + B(c.Hw) + " faces=" + S(c.Faces));
          }
        }
        Assets.ReleaseAnims(new HashSet<string>(Strs(sc["keep"])));
        foreach (string key in keys) if (Assets.HasAnim(key)) data("released " + key + " " + (none ? "n/a" : Assets.Peek(Assets.Anims[key].Src[0]) != null ? "no" : "yes"));
        foreach (string key in keys) foreach (string tint in tints) data("anim2 " + key + " " + tint + " -> " + line(Assets.Anim(key, tint), key));
        break;
      }
      default: throw new Exception("нет операции " + (string)sc["op"]);
    }
  }

  static string Gear(GearDef g) {
    if (g == null) return "null";
    var parts = new List<string>();
    if (g.Head != null) parts.Add("\"head\":" + Arr(g.Head));
    if (g.Sh != null) parts.Add("\"sh\":" + Arr(g.Sh));
    return "{" + string.Join(",", parts) + "}";
  }
  static string FrameLine(SpriteFrame fr) {
    if (fr == null) return "null";
    return "img=" + ImgName(fr.Img) + " w=" + S(fr.W) + " h=" + S(fr.H) + " pivot=" + Arr(fr.Pivot) + " flip=" + B(fr.Flip) + " single=" + B(fr.Single) +
      " gear=" + Gear(fr.Gear) + " gearClip=" + Gear(fr.GearClip);
  }

  public static int Run(string only = null) {
    I18n.Lang = "ru";
    Src = new FileData(Root);
    D = DataLoader.Load(Src);
    return RenderParity.Run("tiles", Reset, Op, only);
  }
}

}
