// Динамический декор процедурных карт (порт decor, glow, drawDecor из src/render/tiles.js):
// список предметов уровня в мировых координатах, свечение источников света и рисование одного предмета.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

// Запись списка декора (в JS — объект-литерал {kind: 'decor', …}; у каждого вида свой набор полей).
// Отсутствующее в JS поле = false / null / 0.
public sealed partial class DecorItem {
  public string Kind = "decor";
  public string Type;
  public bool Wall, Flat, Torch;
  public Canvas Img;            // спрайт; у lavaglow / poisonbub / convbelt — null
  public double X, Y;           // мир; y — точка опоры для сортировки
  public double Dw, Dh, Ax, Ay;
  public TileTheme Th;
  public string Text, Arrow;    // табличка: text — null, если подписи нет; arrow — "" (у стен, порталов и постаментов оба null)
  public ProcDeco Src;          // разрушаемый: рендер прячет разбитый и качает задетый
  public string Art;            // нарисованный предмет (assets/decor/…png); не загрузился — рисуется Img
  public double Ph;             // фаза (lavaglow, poisonbub)
  public double T;              // размер тайла, мировых px (lavaglow, poisonbub, convbelt)
  public int V;                 // вид поверхности 7–10 (convbelt)
}

public static partial class Tiles {
  // Нарисованный декор (assets/decor, генерация Higgsfield; нарезка — tools/cut_decor.py): у этажа свой набор, остальное — общий.
  // Картинка рисуется в прямоугольник прежнего спрайта кода (опора, свет, размер те же); не загрузилась — спрайт кода.
  static readonly Dictionary<int, string[]> DECOR_ART = new Dictionary<int, string[]> {
    { 1, "pillar stonelantern sakura bush bamboo sapling shrine lantern rock scroll vines".Split(' ') },
    { 2, "pillar ruin moontree lamppost mushtall rootsbig owlstatue reeds brokenpillar grave moonsign vines".Split(' ') },
    { 3, "pillar anchor net ropecoil rod cannon rock reeds lifebuoy barrel crate".Split(' ') },
    { 4, "pillar brokenpillar brazier bonepile candles cauldron skullpile weaponrack chainwall warbanner anvil banner".Split(' ') },
    { 5, "pillar brokenpillar starstone crystal shardlet floatrock statue orrery wallrune candles mirror window".Split(' ') },
  };
  static readonly string[] DECOR_COMMON = "crate barrel xbarrel pot vase plant torch torii skull crown eclipse".Split(' ');
  static readonly string[] DECOR_TOWN = "house_red house_blue house_green bakery well fountain mstall flowercart signpost mailbox townboard streetlamp laundry applecrates flowerbarrel wagon stump logpile birdhouse fruitstall catstatue rosearch pumpkins vegbed church".Split(' ');   // город (assets/decor/town)
  static readonly string[] DECOR_LOBBY = "pedestal counter shelf rack banner hay trough sofa armchair teatable cafetable bookcase clock floorlamp monstera catbed globe telescope piano arcade jukebox aquarium drinkvend fridge cooler dummy trophycase shipmodel maptable noticeboard radio grindstone armorstand swordbarrel coalpile quench bellows cratestack sacks potionshelf scales goldchest cart wateringcan wheelbarrow beehive bench flowerpots scarecrow saddlerack bucket slime robot sheep sleepcat painting wallclock skywindow poster dragonhead swordshield wallshelf toolrack horseshoes herbs worldmap arrowsign".Split(' ');
  // предметы лобби без спрайта кода: размер в пикселях спрайта (как у спрайтов кода — 2 мировых px на пиксель)
  static readonly Dictionary<string, int[]> ART_SIZE = new Dictionary<string, int[]> { { "sofa", new[] { 40, 24 } }, { "armchair", new[] { 18, 20 } }, { "teatable", new[] { 22, 14 } }, { "cafetable", new[] { 26, 20 } }, { "bookcase", new[] { 22, 34 } }, { "clock", new[] { 14, 34 } }, { "floorlamp", new[] { 12, 30 } }, { "monstera", new[] { 22, 30 } }, { "catbed", new[] { 20, 14 } }, { "globe", new[] { 14, 22 } }, { "telescope", new[] { 18, 24 } }, { "piano", new[] { 30, 28 } }, { "arcade", new[] { 18, 30 } }, { "jukebox", new[] { 18, 28 } }, { "aquarium", new[] { 40, 28 } }, { "drinkvend", new[] { 20, 32 } }, { "fridge", new[] { 16, 28 } }, { "cooler", new[] { 12, 24 } }, { "dummy", new[] { 16, 26 } }, { "trophycase", new[] { 24, 30 } }, { "shipmodel", new[] { 26, 22 } }, { "maptable", new[] { 26, 20 } }, { "noticeboard", new[] { 24, 26 } }, { "radio", new[] { 14, 18 } }, { "grindstone", new[] { 22, 20 } }, { "armorstand", new[] { 16, 28 } }, { "swordbarrel", new[] { 16, 22 } }, { "coalpile", new[] { 20, 12 } }, { "quench", new[] { 18, 18 } }, { "bellows", new[] { 22, 18 } }, { "cratestack", new[] { 22, 24 } }, { "sacks", new[] { 22, 18 } }, { "potionshelf", new[] { 22, 20 } }, { "scales", new[] { 16, 20 } }, { "goldchest", new[] { 22, 18 } }, { "cart", new[] { 26, 20 } }, { "wateringcan", new[] { 12, 10 } }, { "wheelbarrow", new[] { 22, 14 } }, { "beehive", new[] { 14, 18 } }, { "bench", new[] { 26, 16 } }, { "flowerpots", new[] { 20, 16 } }, { "scarecrow", new[] { 18, 30 } }, { "saddlerack", new[] { 18, 18 } }, { "bucket", new[] { 12, 12 } }, { "slime", new[] { 12, 10 } }, { "robot", new[] { 12, 14 } }, { "sheep", new[] { 18, 14 } }, { "sleepcat", new[] { 14, 9 } }, { "painting", new[] { 22, 16 } }, { "wallclock", new[] { 14, 14 } }, { "skywindow", new[] { 16, 20 } }, { "poster", new[] { 16, 22 } }, { "dragonhead", new[] { 20, 20 } }, { "swordshield", new[] { 20, 18 } }, { "wallshelf", new[] { 22, 14 } }, { "toolrack", new[] { 22, 14 } }, { "horseshoes", new[] { 18, 10 } }, { "herbs", new[] { 16, 18 } }, { "worldmap", new[] { 24, 18 } }, { "arrowsign", new[] { 18, 10 } }, { "house_red", new[] { 80, 76 } }, { "house_blue", new[] { 80, 76 } }, { "house_green", new[] { 80, 76 } }, { "bakery", new[] { 80, 76 } }, { "mstall", new[] { 40, 36 } }, { "flowercart", new[] { 30, 24 } }, { "signpost", new[] { 18, 30 } }, { "mailbox", new[] { 12, 24 } }, { "townboard", new[] { 24, 26 } }, { "streetlamp", new[] { 12, 40 } }, { "laundry", new[] { 40, 28 } }, { "applecrates", new[] { 20, 20 } }, { "flowerbarrel", new[] { 16, 20 } }, { "wagon", new[] { 34, 24 } }, { "stump", new[] { 18, 16 } }, { "logpile", new[] { 22, 14 } }, { "birdhouse", new[] { 12, 32 } }, { "fruitstall", new[] { 40, 36 } }, { "catstatue", new[] { 18, 28 } }, { "rosearch", new[] { 26, 36 } }, { "pumpkins", new[] { 26, 16 } }, { "vegbed", new[] { 30, 18 } } };
  public static readonly string[] DECOR_SRC = DecorSrcList();
  static string[] DecorSrcList() {
    var o = new List<string>();
    foreach (var kv in DECOR_ART) foreach (string t in kv.Value) o.Add("assets/decor/f" + kv.Key + "/" + t + ".png");
    foreach (string t in DECOR_COMMON) o.Add("assets/decor/common/" + t + ".png");
    foreach (string t in DECOR_LOBBY) o.Add("assets/decor/lobby/" + t + ".png");
    foreach (string t in DECOR_TOWN) o.Add("assets/decor/town/" + t + ".png");
    return o.ToArray();
  }
  static string DecorArt(string type, int key) {
    string[] set;
    if (DECOR_ART.TryGetValue(key, out set) && Array.IndexOf(set, type) >= 0) return "assets/decor/f" + key + "/" + type + ".png";
    if (key == LOBBY && Array.IndexOf(DECOR_LOBBY, type) >= 0) return "assets/decor/lobby/" + type + ".png";
    // город: свой набор (дома, собор, ларьки…); деревья и камни — из сада сакуры и лунных руин, скамьи и клумбы — из лобби
    if (Outdoor(key)) {
      if (Array.IndexOf(DECOR_TOWN, type) >= 0) return "assets/decor/town/" + type + ".png";
      if (Array.IndexOf(DECOR_ART[1], type) >= 0) return "assets/decor/f1/" + type + ".png";
      if (Array.IndexOf(DECOR_LOBBY, type) >= 0) return "assets/decor/lobby/" + type + ".png";
      if (Array.IndexOf(DECOR_ART[2], type) >= 0) return "assets/decor/f2/" + type + ".png";
    }
    return Array.IndexOf(DECOR_COMMON, type) >= 0 ? "assets/decor/common/" + type + ".png" : null;
  }

  // Нарисованные предметы мира (assets/objects, генерация Higgsfield; нарезка — tools/cut_icons24.py): высота в мировых
  // единицах, ширина — по картинке, опора — середина низа. Картинки нет — рисуется прежний спрайт кода.
  static readonly Dictionary<string, double> OBJ_H = new Dictionary<string, double> {
    { "chest_1", 29 }, { "chest_2", 29 }, { "chest_3", 29 }, { "chest_4", 29 }, { "chest_5", 29 }, { "chest_rare", 31 }, { "chest_1o", 35 }, { "chest_2o", 35 }, { "chest_3o", 35 }, { "chest_4o", 35 }, { "chest_5o", 35 }, { "chest_rareo", 37 },
    { "forge", 92 }, { "vending", 80 }, { "godstatue", 84 }, { "seal", 58 }, { "stall", 72 }, { "ev_fortune", 58 }, { "ev_alchemist", 60 }, { "ev_slots", 66 }, { "ev_traveler", 54 }, { "ev_camp", 74 }, { "altar", 72 }, { "crystal", 84 }, { "gate", 98 },
    { "stablepost", 62 }, { "stablepen", 60 }, { "fest_autumn", 78 }, { "fest_winter", 78 }, { "fest_spring", 78 }, { "fest_summer", 78 }, { "bed", 34 }, { "bed_locked", 34 }, { "bed_sprout", 34 }, { "bed_grow", 34 }, { "bed_ripe", 34 }, { "portal", 50 }, { "portal_gold", 50 }, { "coin", 10 },
    { "mount_disc", 9 }, { "mount_pumpkin", 39 }, { "mount_sled", 35 }, { "mount_cloud", 23 }, { "mount_carpet", 18 },
  };
  public static readonly string[] OBJ_SRC = ObjSrcList();
  static string[] ObjSrcList() { var o = new List<string>(); foreach (string k in OBJ_H.Keys) o.Add("assets/objects/" + k + ".webp"); return o.ToArray(); }
  public sealed class ObjRef { public IImage Img; public double W, H; }
  public static ObjRef ObjArt(string id) {
    double h;
    if (id == null || !OBJ_H.TryGetValue(id, out h)) return null;
    IImage img = Assets.Get("assets/objects/" + id + ".webp");
    return img != null ? new ObjRef { Img = img, H = h, W = h * img.Width / img.Height } : null;
  }
  // Предмет с опорой (x, y) — середина низа; вернёт высоту или 0, если картинки нет.
  public static double DrawObj(Ctx g, string id, double x, double y) {
    ObjRef o = ObjArt(id);
    if (o == null) return 0;
    bool sm = g.ImageSmoothingEnabled;
    g.ImageSmoothingEnabled = true;
    g.DrawImage(o.Img, x - o.W / 2, y - o.H, o.W, o.H);
    g.ImageSmoothingEnabled = sm;
    return o.H;
  }

  // Список динамического декора уровня в мировых координатах (y — точка опоры для сортировки).
  public static List<DecorItem> Decor(NavGrid nav, int themeKey) {
    ProcInfo P = nav.Proc; TileTheme th = Theme(themeKey); double T = P.T; var o = new List<DecorItem>();
    foreach (ProcDeco d in P.Deco) {
      if (d.Station || d.Type == "rug" || d.Type == "dais" || d.Type == "fireplace_part" || d.Type == "forgedeco_part" || d.Type == "crystalbase") continue;
      Canvas img = Sprite(d.Type, th, d.Type == "crackwall" && d.Side == "n" ? "n" : d.Type == "house" ? (d.Color ?? "red") : "");
      int[] sz = img == null && ART_SIZE.ContainsKey(d.Type) ? ART_SIZE[d.Type] : null;
      if (img == null && sz == null) continue;
      double iw = img != null ? img.Width : sz[0], ih = img != null ? img.Height : sz[1];   // только нарисованный (лобби): размер из ART_SIZE
      double s = T / TP * (d.Type == "church" ? 0.8 : 1);   // 2 мировых px на пиксель (собор — чуть мельче, чтобы у дверей был виден целиком)
      if (d.Gate) o.Add(new DecorItem { Type = d.Type, Wall = true, Img = img, X = (d.Tx + 0.5) * T, Y = (d.Ty + 1) * T, Dw = iw * s, Dh = ih * s, Ax = 0.5, Ay = 1, Th = th });
      else if (d.Wall) o.Add(new DecorItem { Type = d.Type, Wall = true, Img = img, X = (d.Tx + 0.5) * T, Y = (d.Ty + 1) * T - 1, Dw = iw * s, Dh = ih * s, Ax = 0.5, Ay = d.Type == "torch" ? 0.75 : 0.8, Torch = d.Type == "torch", Th = th });
      else if (d.Type == "portalpad") o.Add(new DecorItem { Type = d.Type, Flat = true, Img = img, X = (d.Tx + 0.5) * T, Y = (d.Ty + 0.5) * T, Dw = iw * s, Dh = ih * s, Ax = 0.5, Ay = 0.5, Th = th });
      else if (d.Type == "pedestal") o.Add(new DecorItem { Type = d.Type, Flat = true, Img = img, X = (d.Tx + 0.5) * T, Y = (d.Ty + 0.5) * T + 2, Dw = iw * s, Dh = ih * s, Ax = 0.5, Ay = 0.55, Th = th });
      else o.Add(new DecorItem { Type = d.Type, Img = img, X = (d.Tx + 0.5) * T + (d.Type == "fireplace" || d.Type == "forgedeco" ? T : 0), Y = (d.Ty + 1) * T - 2, Dw = iw * s, Dh = ih * s, Ax = 0.5, Ay = 0.95, Th = th, Text = string.IsNullOrEmpty(d.Text) ? null : d.Text, Arrow = d.Arrow ?? "" });
      string art = DecorArt(d.Type == "house" ? "house_" + (d.Color ?? "red") : d.Type, themeKey);   // дом: картинка по цвету крыши
      if (art != null) o[o.Count - 1].Art = art;
      if (d.Breakable) o[o.Count - 1].Src = d;   // разрушаемый: рендер прячет разбитый и качает задетый
    }
    // перелив лавы — поверх карты каждый кадр
    if (P.Ground != null) for (int y = 0; y < P.Th; y++) for (int x = 0; x < P.Tw; x++) {
      int v = P.Ground[y * P.Tw + x];
      if (v == 1) o.Add(new DecorItem { Type = "lavaglow", Flat = true, X = x * T, Y = y * T, Ph = Hash(x, y, 90) * 6, T = T });
      else if (v == 6 && Hash(x, y, 91) < 0.6) o.Add(new DecorItem { Type = "poisonbub", Flat = true, X = x * T, Y = y * T, Ph = Hash(x, y, 92) * 6, T = T });
      else if (v >= 7 && v <= 10) o.Add(new DecorItem { Type = "convbelt", Flat = true, X = x * T, Y = y * T, V = v, T = T });
    }
    return o;
  }

  // Свечение источника света: радиальный градиент рисуется один раз на маленький холст (по цвету)
  // и дальше выводится одним drawImage — градиенты каждый кадр заметно нагружают телефон.
  static readonly Dictionary<string, Canvas> glowCache = new Dictionary<string, Canvas>();
  // Свет и свечение можно выключить в настройках (слабые устройства): тогда Glow ничего не рисует.
  public static bool LightOn = true;
  public static void Glow(Ctx g, double x, double y, double R, string rgb, double a) {
    if (!LightOn) return;
    Canvas c;
    if (!glowCache.TryGetValue(rgb, out c)) {
      c = GfxHost.CreateCanvas(); c.Height = 64; c.Width = 64;   // в JS «c.width = c.height = 64»: сначала высота, потом ширина
      Ctx q = c.GetContext(); Gradient grd = q.CreateRadialGradient(32, 32, 1, 32, 32, 32);
      grd.AddColorStop(0, "rgba(" + rgb + ",1)"); grd.AddColorStop(1, "rgba(" + rgb + ",0)");
      q.FillStyle = grd; q.FillRect(0, 0, 64, 64);
      glowCache[rgb] = c;
    }
    g.Save(); g.GlobalCompositeOperation = "lighter"; g.GlobalAlpha = Math.Max(0, Math.Min(1, a)); g.ImageSmoothingEnabled = true;
    g.DrawImage(c, x - R, y - R, R * 2, R * 2);
    g.Restore();
  }
  // '#rrggbb' → 'r,g,b' (строка не меняется — считается один раз на цвет)
  static readonly Dictionary<string, string> rgbCache = new Dictionary<string, string>();
  static string RgbOf(string hex) {
    string v;
    if (rgbCache.TryGetValue(hex, out v)) return v;
    int n = Convert.ToInt32(hex.Substring(1), 16);
    v = Js.Str((n >> 16) & 255) + "," + Js.Str((n >> 8) & 255) + "," + Js.Str(n & 255);
    rgbCache[hex] = v;
    return v;
  }

  static readonly int[][] ConvDirs = { new[] { 1, 0 }, new[] { -1, 0 }, new[] { 0, 1 }, new[] { 0, -1 } };

  // Рисование одного декора (вызывается рендером в общей сортировке по Y).
  public static void DrawDecor(Ctx g, DecorItem d, double t) {
    if (d.Type == "poisonbub") {   // пузыри яда поднимаются и лопаются
      for (int i = 0; i < 2; i++) {
        double k = (t * 0.7 + d.Ph + i * 0.5) % 1, bx = d.X + 6 + ((d.Ph * 37 + i * 13) % 18), by = d.Y + d.T - 7 - k * 12;
        g.FillStyle = "rgba(200,255,120," + Js.Str(0.85 - k * 0.85) + ")"; g.FillRect(bx, by, 3 + (k > 0.8 ? 1 : 0), 3);
      }
      return;
    }
    if (d.Type == "convbelt") {   // жёлтые стрелки бегут по ходу ленты
      int[] dir = ConvDirs[d.V - 7]; double cx = d.X + d.T / 2, cy = d.Y + d.T / 2;
      g.Save(); g.Translate(cx, cy); g.Rotate(Math.Atan2(dir[1], dir[0]));
      g.StrokeStyle = "rgba(255,210,63,0.75)"; g.LineWidth = 2.5;
      for (int i = 0; i < 2; i++) { double ox = ((t * 48 + i * 16) % 32) - 16; g.BeginPath(); g.MoveTo(ox - 4, -6); g.LineTo(ox + 2, 0); g.LineTo(ox - 4, 6); g.Stroke(); }
      g.Restore();
      return;
    }
    if (d.Type == "lavaglow") {
      double k = 0.5 + Math.Sin(t * 2.2 + d.Ph) * 0.5;
      g.Save(); g.GlobalCompositeOperation = "lighter";
      g.FillStyle = "rgba(255,120,30," + Js.Str(0.08 + k * 0.14) + ")"; g.FillRect(d.X, d.Y, d.T, d.T);
      if (Math.Sin(t * 1.3 + d.Ph * 3) > 0.92) { g.FillStyle = "rgba(255,220,120,0.8)"; g.FillRect(d.X + 10 + (d.Ph * 7) % 12, d.Y + 12, 4, 4); }
      g.Restore();
      return;
    }
    IImage art = d.Art != null ? Assets.Get(d.Art) : null;
    if (art != null) {   // нарисованный — крупнее спрайта кода: уменьшается со сглаживанием
      bool sm = g.ImageSmoothingEnabled;
      g.ImageSmoothingEnabled = true;
      g.DrawImage(art, U.Round(d.X - d.Dw * d.Ax), U.Round(d.Y - d.Dh * d.Ay), d.Dw, d.Dh);
      g.ImageSmoothingEnabled = sm;
    } else if (d.Img != null) g.DrawImage(d.Img, U.Round(d.X - d.Dw * d.Ax), U.Round(d.Y - d.Dh * d.Ay), d.Dw, d.Dh);
    else return;   // нарисованный предмет ещё не загрузился
    double top = d.Y - d.Dh * d.Ay;
    if (d.Type == "fest_pumpkin" || d.Type == "fest_lanternpost" || d.Type == "fest_tree") {   // праздничные огоньки
      double fl = Math.Sin(t * 9 + d.X) * 0.5 + 0.5;
      double ax, ay, ar;
      if (d.Type == "fest_pumpkin") { ax = d.X; ay = top + d.Dh * 0.5; ar = 22; }
      else if (d.Type == "fest_lanternpost") { ax = d.X + 6; ay = top + d.Dh * 0.45; ar = 30; }
      else { ax = d.X; ay = top + 4; ar = 26; }
      Glow(g, ax, ay, ar, d.Type == "fest_tree" ? "255,230,120" : "255,170,70", 0.3 + fl * 0.15);
    }
    if (d.Type == "brazier" || d.Type == "lantern" || d.Type == "crystal" || d.Type == "starstone" || d.Type == "rod" || d.Type == "stonelantern" || d.Type == "candles" || d.Type == "mushtall" || d.Type == "shardlet" || d.Type == "lamppost" || d.Type == "cauldron" || d.Type == "orrery") {
      double fl = Math.Sin(t * 11 + d.X) * 0.5 + 0.5;
      string col; double R;
      switch (d.Type) {
        case "brazier": col = "255,140,50"; R = 52; break;
        case "lantern": col = "255,207,106"; R = 34; break;
        case "crystal": col = "180,140,255"; R = 44; break;
        case "starstone": col = "255,243,176"; R = 30; break;
        case "rod": col = "255,240,140"; R = 16 + fl * 10; break;
        case "stonelantern": col = "255,207,106"; R = 30; break;
        case "candles": col = "255,190,90"; R = 20; break;
        case "mushtall": col = "95,211,255"; R = 18; break;
        case "shardlet": col = "200,170,255"; R = 16; break;
        case "lamppost": col = "159,216,255"; R = 44; break;
        case "cauldron": col = "255,140,50"; R = 34; break;
        default: col = "255,243,176"; R = 30; break;   // orrery
      }
      double fx = d.X, fy = d.Type == "brazier" ? top + 10 : d.Type == "lantern" ? top + 22 : d.Type == "stonelantern" ? top + 20 : d.Type == "rod" ? top + 4 : d.Type == "lamppost" ? top + 14 : d.Type == "cauldron" ? top + 8 : d.Type == "orrery" ? top + 18 : top + 6;
      Glow(g, fx, fy, R, col, 0.35 + fl * 0.15);
      if (d.Type == "brazier") { g.FillStyle = "#ff6a1a"; g.FillRect(fx - 9, fy - 12 - fl * 3, 18, 12 + fl * 3); g.FillStyle = "#ffd23f"; g.FillRect(fx - 5, fy - 9 - fl * 2, 10, 9); g.FillStyle = "#fff3c4"; g.FillRect(fx - 2, fy - 4, 4, 4); }
      if (d.Type == "starstone") { double s = 5 + fl * 3; g.FillStyle = "#fff3b0"; g.FillRect(fx - s, fy - 1, s * 2, 2); g.FillRect(fx - 1, fy - s, 2, s * 2); g.FillStyle = "#ffffff"; g.FillRect(fx - 2, fy - 2, 4, 4); }
      if (d.Type == "rod" && Math.Sin(t * 7 + d.Y) > 0.85) { g.StrokeStyle = "#fff59a"; g.LineWidth = 1.5; g.BeginPath(); g.MoveTo(fx, fy); g.LineTo(fx + (U.Random() - 0.5) * 16, fy - 10); g.LineTo(fx + (U.Random() - 0.5) * 12, fy - 18); g.Stroke(); }
    }
    if (d.Torch) {
      double fl = Math.Sin(t * 13 + d.X) * 0.5 + Math.Sin(t * 7.3 + d.Y) * 0.5;
      double fx = d.X, fy = d.Y - d.Dh * 0.75 + 4;
      Glow(g, fx, fy, 46 + fl * 5, RgbOf(d.Th.Torch), 0.42);
      g.FillStyle = d.Th.Torch; g.FillRect(fx - 3, fy - 6 - fl, 6, 7 + fl);
      g.FillStyle = "#fff3c4"; g.FillRect(fx - 1.5, fy - 3 - fl * 0.5, 3, 4);
    }
    if (d.Type == "fireplace") {
      double fl = Math.Sin(t * 11) * 2;
      double fx = d.X, fy = d.Y - 14;
      Glow(g, fx, fy, 70, "255,150,60", 0.45);
      g.FillStyle = "#ff8a3b"; g.FillRect(fx - 16, fy - 10 - fl, 32, 14 + fl);
      g.FillStyle = "#ffd23f"; g.FillRect(fx - 9, fy - 6 - fl, 18, 10 + fl);
      g.FillStyle = "#fff3c4"; g.FillRect(fx - 4, fy - 2, 8, 6);
    }
  }
  // '#rrggbb' + альфа → 'rgba(r,g,b,a)' (в tiles.js объявлена, но не используется и наружу не отдаётся)
  internal static string HexA(string hex, double a) {
    int n = Convert.ToInt32(hex.Substring(1), 16);
    return "rgba(" + Js.Str((n >> 16) & 255) + "," + Js.Str((n >> 8) & 255) + "," + Js.Str(n & 255) + "," + Js.Str(a) + ")";
  }
}

}
