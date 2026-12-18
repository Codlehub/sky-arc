// Загрузка картинок и кэш перекрашенных копий (порт src/render/assets.js).
// В браузере картинки грузятся асинхронно (Image + Promise); здесь — синхронно через GfxHost.LoadImage,
// при первом обращении. Результаты те же, что в JS после окончания загрузки: frame / icon / mapImage / anim
// возвращают null, только если файла картинки нет.
//
// Чего нет в GameData (ядро этого не читает), загружается здесь из тех же JSON через IDataSource:
// data/anims.json (покадровые анимации) и поля gear / gearClip кадров из data/sprites.json.
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

// Точки головы и плеч кадра для брони (sprites.json → frames.*.gear): head — [x, y, ширина], sh — [y, ширина].
public sealed partial class GearDef { public double[] Head, Sh; }

// Клип покадровой анимации (anims.json → clips.*). Кадр — [sx, sy, sw, sh, ox, oy] в атласе.
public sealed partial class AnimClipDef {
  public double Fps;
  public double Hit;        // доля клипа, на которой приходится удар; 0 — нет
  public double[][] Frames;
  public bool Loop, Hw;     // в данных — 1 или поля нет
  public string Faces;      // "r" / "l" — куда смотрит персонаж в кадрах; null — клип не зеркалится
}
// Покадровая анимация спрайта (anims.json): атласы, пикселей на единицу высоты, высота, клипы.
public sealed partial class AnimDef {
  public string Id;
  public List<string> Src = new List<string>();
  public double Ppu, H;
  public OMap<AnimClipDef> Clips = new OMap<AnimClipDef>();
}

// Кадр спрайта по направлению: то, что возвращает SA.Assets.frame.
public sealed partial class SpriteFrame {
  public IImage Img;
  public double W, H;
  public double[] Pivot;
  public bool Flip, Single;
  public GearDef Gear, GearClip;
}
// То, что возвращает SA.Assets.anim: описание и атлас (перекрашенный, если задан tint).
public sealed partial class AnimRef { public AnimDef Def; public IImage Img; }

public static partial class Assets {
  static readonly Dictionary<string, IImage> imgs = new Dictionary<string, IImage>();   // null — картинки нет
  static readonly Dictionary<string, Canvas> tinted = new Dictionary<string, Canvas>();
  static GameData D;
  // D.anims и gear / gearClip кадров (нет в GameData)
  public static OMap<AnimDef> Anims;
  static Dictionary<SpriteFrameDef, GearDef[]> gear = new Dictionary<SpriteFrameDef, GearDef[]>();

  // Платформа может выгрузить текстуру (src — путь картинки) и холст перекрашенной копии, когда releaseAnims их бросает.
  public static Action<string> OnRelease;
  public static Action<Canvas> OnReleaseCanvas;
  // SA.Game.CLASSIC_MAPS: нарисованные карты вместо процедурных (в игре выключено)
  public static bool ClassicMaps;

  public static IImage LoadImage(string src) {
    IImage img;
    if (imgs.TryGetValue(src, out img)) return img;
    img = GfxHost.LoadImage(src);
    if (img == null) U.Warn("Нет картинки " + src);
    imgs[src] = img;
    return img;
  }
  // SA.Assets.get: в браузере — только уже загруженная картинка; здесь загрузка синхронная, поэтому Get грузит при первом обращении.
  public static IImage Get(string src) { IImage img = LoadImage(src); return img != null && img.Width != 0 ? img : null; }
  // Загружена ли уже картинка (то, что в JS вернул бы get без загрузки): без обращения к GfxHost.
  public static IImage Peek(string src) { IImage img; return imgs.TryGetValue(src, out img) && img != null && img.Width != 0 ? img : null; }

  // Данные для рендера: GameData и то, чего в ней нет (anims.json, gear кадров). Картинки грузятся по требованию.
  public static void Init(GameData data, IDataSource src) {
    D = data;
    Anims = new OMap<AnimDef>();
    gear = new Dictionary<SpriteFrameDef, GearDef[]>();
    if (src == null) return;
    string t = src.ReadText("anims.json");
    if (t != null) foreach (JProperty p in JObject.Parse(t).Properties()) {
      JObject o = p.Value as JObject;
      if (o == null) continue;
      var a = new AnimDef { Id = p.Name, Ppu = Num(o["ppu"]), H = Num(o["h"]) };
      JArray srcs = o["src"] as JArray;
      if (srcs != null) foreach (JToken s in srcs) a.Src.Add((string)s);
      JObject clips = o["clips"] as JObject;
      if (clips != null) foreach (JProperty cp in clips.Properties()) {
        JObject c = (JObject)cp.Value;
        var clip = new AnimClipDef { Fps = Num(c["fps"]), Hit = Num(c["hit"]), Loop = Truthy(c["loop"]), Hw = Truthy(c["hw"]), Faces = c["faces"] != null && c["faces"].Type == JTokenType.String ? (string)c["faces"] : null };
        JArray fr = c["frames"] as JArray;
        clip.Frames = new double[fr != null ? fr.Count : 0][];
        for (int i = 0; i < clip.Frames.Length; i++) clip.Frames[i] = NumArr(fr[i]);
        a.Clips[cp.Name] = clip;
      }
      Anims[p.Name] = a;
    }
    t = src.ReadText("sprites.json");
    JObject sprites = t != null ? JObject.Parse(t)["sprites"] as JObject : null;
    if (sprites != null) foreach (JProperty p in sprites.Properties()) {
      SpriteDef sd = D.Sprites[p.Name];
      JObject frames = p.Value["frames"] as JObject;
      if (sd == null || frames == null) continue;
      foreach (JProperty fp in frames.Properties()) {
        SpriteFrameDef fd = sd.Frames[fp.Name];
        GearDef g = ParseGear(fp.Value["gear"]), gc = ParseGear(fp.Value["gearClip"]);
        if (fd != null && (g != null || gc != null)) gear[fd] = new[] { g, gc };
      }
    }
  }
  static double Num(JToken t) { return t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) ? (double)t : 0; }
  static bool Truthy(JToken t) { return t != null && (t.Type == JTokenType.Boolean ? (bool)t : Num(t) != 0); }
  static double[] NumArr(JToken t) {
    JArray a = t as JArray;
    if (a == null) return null;
    var r = new double[a.Count];
    for (int i = 0; i < r.Length; i++) r[i] = Num(a[i]);
    return r;
  }
  static GearDef ParseGear(JToken t) {
    JObject o = t as JObject;
    return o == null ? null : new GearDef { Head = NumArr(o["head"]), Sh = NumArr(o["sh"]) };
  }

  // Предзагрузка: все спрайты и иконки (карты — по требованию).
  public static void Preload(GameData data, IDataSource src, Action<double> onProgress = null) {
    Init(data, src);
    var list = PreloadList();
    int done = 0;
    foreach (string s in list) { LoadImage(s); done++; if (onProgress != null) onProgress((double)done / list.Count); }
  }
  // Что грузить заранее: кадры спрайтов, иконки, плитка, декор и предметы (в Unity — в фоне, UnityHost.Warm).
  public static List<string> PreloadList() {
    var list = new List<string>();
    foreach (var k in D.Sprites) foreach (var d in k.Value.Frames) list.Add(d.Value.Src);
    foreach (var k in D.Icons) if (k.Value != null) list.Add(k.Value);
    foreach (string s in Tiles.TILESET_SRC) list.Add(s);   // нарисованная плитка этажей
    foreach (string s in Tiles.DECOR_SRC) list.Add(s);     // нарисованный декор
    foreach (string s in Tiles.OBJ_SRC) list.Add(s);       // сундуки, печи, лавки, порталы
    if (ClassicMaps) list.Add(MapSrc("hub"));
    return list;
  }
  public static string MapSrc(string name) { return "assets/maps/" + name + (name == "hub" ? ".webp" : ".png"); }
  public static IImage LoadMap(string name) { return LoadImage(MapSrc(name)); }

  // Кадр спрайта по направлению: {img, w, h, pivot, flip}
  public static SpriteFrame Frame(string key, string dir, string tint = null) {
    SpriteDef s = D.Sprites[key];
    if (s == null) return null;
    SpriteFrameDef f = s.Frames[dir]; bool flip = false;
    if (f == null) { f = s.Frames["down"]; flip = dir == "left"; }
    IImage img = Get(f.Src);
    if (img == null) return null;
    if (!string.IsNullOrEmpty(tint)) img = TintedCopy(f.Src, img, tint);
    GearDef[] gr;
    gear.TryGetValue(f, out gr);
    return new SpriteFrame { Img = img, W = f.W, H = f.H, Pivot = s.Pivot, Flip = flip, Single = s.Kind == "single", Gear = gr != null ? gr[0] : null, GearClip = gr != null ? gr[1] : null };
  }

  public static Canvas TintedCopy(string src, IImage img, string filter) {
    string key = src + "|" + filter;
    Canvas c;
    if (tinted.TryGetValue(key, out c)) return c;
    c = GfxHost.CreateCanvas();
    c.Width = img.Width; c.Height = img.Height;
    Ctx g = c.GetContext();
    g.Filter = filter;
    g.DrawImage(img, 0, 0);
    tinted[key] = c;
    return c;
  }

  // Тёмный силуэт картинки: из него рисуется контур персонажа (без чтения пикселей — работает и с file://).
  static ConditionalWeakTable<IImage, Canvas> silhouettes = new ConditionalWeakTable<IImage, Canvas>();
  public static Canvas Silhouette(IImage img) {
    Canvas c;
    if (silhouettes.TryGetValue(img, out c)) return c;
    c = GfxHost.CreateCanvas();
    c.Width = img.Width; c.Height = img.Height;
    Ctx g = c.GetContext();
    g.DrawImage(img, 0, 0);
    g.GlobalCompositeOperation = "source-in";
    g.FillStyle = "#1a1228";
    g.FillRect(0, 0, c.Width, c.Height);
    silhouettes.Add(img, c);
    return c;
  }

  // Перекрашенная копия карты (для этажей 3–5, использующих существующие карты).
  public static IImage MapImage(string name, string filter) {
    IImage img = Get(MapSrc(name));
    if (img == null || string.IsNullOrEmpty(filter)) return img;
    return TintedCopy(MapSrc(name), img, filter);
  }

  public static IImage Icon(string key) { string src = D.Icons[key]; return !string.IsNullOrEmpty(src) ? Get(src) : null; }

  // Покадровые анимации из видео: атлас грузится при первом запросе (пати и текущий босс);
  // если атласа нет, всегда возвращается null и рисуется старая процедурная анимация.
  sealed class AnimState {
    public bool Ready;
    public List<IImage> Imgs;
    public AnimRef Plain;
    public readonly Dictionary<string, AnimRef> Tinted = new Dictionary<string, AnimRef>();
  }
  static readonly OMap<AnimState> animState = new OMap<AnimState>();
  public static AnimRef Anim(string key, string tint = null) {
    AnimDef a = D != null && Anims != null ? Anims[key] : null;
    if (a == null) return null;
    AnimState st = animState[key];
    if (st == null) {
      st = animState[key] = new AnimState();
      var list = new List<IImage>(); bool all = true;
      foreach (string s in a.Src) { IImage im = LoadImage(s); list.Add(im); if (im == null) all = false; }
      if (all) { st.Imgs = list; st.Ready = true; }   // нет атласа — остаётся процедурная анимация
    }
    if (!st.Ready) return null;
    // в JS на каждый вызов создаётся новый объект {def, img}; здесь он один на состояние и цвет (читается, но не меняется)
    if (string.IsNullOrEmpty(tint)) return st.Plain ?? (st.Plain = new AnimRef { Def = a, Img = st.Imgs[0] });
    AnimRef r;
    if (!st.Tinted.TryGetValue(tint, out r)) st.Tinted[tint] = r = new AnimRef { Def = a, Img = TintedCopy(a.Src[0], st.Imgs[0], tint) };
    return r;
  }
  public static bool HasAnim(string key) { return D != null && Anims != null && Anims[key] != null; }

  // Выгрузить атласы, которые не нужны в новой сцене (оставить героев пати и босса уровня).
  // Распакованный атлас босса — до 22 МБ памяти; без выгрузки после нескольких уровней телефон может закрыть приложение.
  public static void ReleaseAnims(ICollection<string> keep) {
    foreach (string key in animState.KeysCopy()) {
      if (keep.Contains(key)) continue;
      AnimDef a = D != null && Anims != null ? Anims[key] : null;
      if (a != null) foreach (string src in a.Src) {
        imgs.Remove(src);
        string prefix = src + "|";
        var drop = new List<string>();
        foreach (string k in tinted.Keys) if (k.StartsWith(prefix, StringComparison.Ordinal)) drop.Add(k);
        foreach (string k in drop) { Canvas c = tinted[k]; tinted.Remove(k); if (OnReleaseCanvas != null) OnReleaseCanvas(c); }
        if (OnRelease != null) OnRelease(src);
      }
      animState.Remove(key);
    }
  }

  // Сброс всех кэшей картинок (тесты; смена набора данных на платформе).
  public static void ResetCaches() {
    imgs.Clear(); tinted.Clear(); animState.Clear();
    silhouettes = new ConditionalWeakTable<IImage, Canvas>();
  }
}

}
