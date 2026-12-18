// Пиксельная отрисовка процедурных карт: пол, стены с лицевой гранью, декор (порт src/render/tiles.js).
// Всё рисуется кодом, без внешних картинок: один тайл = 16 px холста = 32 мировых px (пиксель арта = 2 мировых px).
// Статичная часть (пол, стены, ковры) собирается один раз в холст; препятствия, факелы и станции —
// отдельные спрайты, которые рендер сортирует по Y вместе с существами.
//
// Файлы: Tiles.cs — палитры, hash, build (холст карты); Tiles.Sprites.cs — sprite (спрайты декора);
// Tiles.Decor.cs — decor, glow, drawDecor.
// Ключ палитры: в JS это номер этажа (число) или строка 'lobby'; здесь — int, лобби = Tiles.LOBBY.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

// Палитра этажа: пол (3 оттенка + шов), стена (лицо, кирпич, верх), пустота, акцент декора.
public sealed partial class TileTheme {
  public string Name;
  public string[] Floor, Face;
  public string Seam, Top, Rim, Void, VoidDot, Accent, Grass, Detail, Torch;
}

public static partial class Tiles {
  public const int TP = 16;       // пикселей холста на тайл
  public const int LOBBY = -1;    // ключ палитры 'lobby'
  public const int TOWN = -2;   // улица: город на парящем острове (небо вокруг)
  public static bool Outdoor(int key) { return key == TOWN; }
  // Ключ палитры карты: своя тема (proc.themeKey) или лобби / этаж.
  public static int KeyOf(string themeKey, int fallback) { return themeKey == "town" ? TOWN : themeKey == "lobby" ? LOBBY : fallback; }

  static TileTheme Th(string name, string[] floor, string seam, string[] face, string top, string rim, string vd, string voidDot, string accent, string grass, string detail, string torch) {
    return new TileTheme { Name = name, Floor = floor, Seam = seam, Face = face, Top = top, Rim = rim, Void = vd, VoidDot = voidDot, Accent = accent, Grass = grass, Detail = detail, Torch = torch };
  }
  public static readonly Dictionary<int, TileTheme> THEMES = new Dictionary<int, TileTheme> {
    { 1, Th("sakura", new[] { "#d8c2b6", "#cfb6aa", "#e2cfc4" }, "#b49a8f", new[] { "#6e6077", "#5d5066", "#4b4054" }, "#2a2131", "#8d7b98", "#121a24", "#1b2a36", "#ff9ccc", "#7fae6a", "#f4a9c8", "#ffb36b") },
    { 2, Th("moon", new[] { "#3e5966", "#38515d", "#446170" }, "#2b414c", new[] { "#3b4762", "#323d55", "#283147" }, "#141a28", "#56658a", "#070b16", "#0f1830", "#9fd8ff", "#4f8a6e", "#bfe3ff", "#8fd0ff") },
    { 3, Th("storm", new[] { "#5f7088", "#56667d", "#687a93" }, "#46546a", new[] { "#47566c", "#3d4a5e", "#333e50" }, "#18202d", "#6c7d98", "#08131f", "#0f2236", "#ffe14a", "#5d8f8a", "#a9c9e8", "#fff09a") },
    { 4, Th("ash", new[] { "#4a3c3a", "#433533", "#524341" }, "#332726", new[] { "#5c3b31", "#4f322a", "#3f2822" }, "#1c1212", "#7a4e40", "#1a0805", "#3a1208", "#ff7a2f", "#6b5a3a", "#ff8a3b", "#ff8a3b") },
    { 5, Th("astral", new[] { "#5a4a88", "#52437e", "#634f94" }, "#3f3368", new[] { "#40356f", "#372d61", "#2d2552" }, "#140f2c", "#6c5bb0", "#06041a", "#1a1450", "#d9b8ff", "#6a5aa8", "#fff3b0", "#d9b8ff") },
    { TOWN, Th("town", new[] { "#6fa84e", "#67a048", "#79b457" }, "#5d8f40", new[] { "#3f7a3a", "#356a31", "#2b5828" }, "#1f4a1f", "#62a656", "#8cc8f0", "#eef8ff", "#ffd76a", "#4f8a3a", "#ffe27a", "#ffb36b") },
    { LOBBY, Th("lobby", new[] { "#8a5a36", "#7f522f", "#93623c" }, "#5e3a20", new[] { "#7c6a58", "#6d5c4b", "#5d4e40" }, "#241a14", "#9a8672", "#0d0a09", "#1a1410", "#ffcf6a", "#6f9a55", "#c99a5a", "#ffb35a") },
  };
  public static TileTheme Theme(int key) { TileTheme t; return THEMES.TryGetValue(key, out t) ? t : THEMES[1]; }

  // Нарисованная плитка пола по этажам (assets/tiles, генерация Higgsfield): лист 4×4 картинок 32×32,
  // одна картинка закрывает блок 2×2 тайла. Нет картинки (не загрузилась, тесты) — пол рисуется кодом, как раньше.
  // Rare — номера узорных картинок (розетки, руны, решётки, ковёр): они встречаются редко, остальные — вперемешку.
  sealed class TileSet { public string Src; public int[] Rare, Common, Path, Dirt; }
  static TileSet TS(string src, params int[] rare) {
    var common = new List<int>();
    for (int i = 0; i < 16; i++) if (Array.IndexOf(rare, i) < 0) common.Add(i);
    return new TileSet { Src = src, Rare = rare, Common = common.ToArray() };
  }
  static readonly Dictionary<int, TileSet> TILESET = new Dictionary<int, TileSet> {
    { 1, TS("assets/tiles/f1_floor.png", 8, 9) },
    { 2, TS("assets/tiles/f2_floor.png", 6, 9) },
    { 3, TS("assets/tiles/f3_floor.png", 5, 6, 10, 13) },
    { 4, TS("assets/tiles/f4_floor.png", 4, 9, 11) },
    { 5, TS("assets/tiles/f5_floor.png", 5, 8, 10, 11) },
    { LOBBY, TS("assets/tiles/hub_floor.png", 9, 10) },
    // город: 0–7 трава (пол), 8–11 мостовая (дорожки, код 11), 12–15 земля (дорога, код 12)
    { TOWN, new TileSet { Src = "assets/tiles/town_floor.png", Rare = new int[0], Common = new[] { 0, 1, 2, 3, 4, 5, 6, 7 }, Path = new[] { 8, 9, 10, 11 }, Dirt = new[] { 12, 13, 14, 15 } } },
  };
  public static readonly string[] TILESET_SRC = { "assets/tiles/f1_floor.png", "assets/tiles/f2_floor.png", "assets/tiles/f3_floor.png", "assets/tiles/f4_floor.png", "assets/tiles/f5_floor.png", "assets/tiles/hub_floor.png", "assets/tiles/town_floor.png" };
  static void FloorFromSet(Ctx g, int x, int y, IImage img, TileSet ts) {
    int bx = x >> 1, by = y >> 1; double r = Hash(bx, by, 31);
    int idx = r < 0.04 && ts.Rare.Length > 0 ? ts.Rare[(int)Math.Floor(Hash(bx, by, 33) * ts.Rare.Length)] : ts.Common[(int)Math.Floor(Hash(bx, by, 32) * ts.Common.Length)];
    g.DrawImage(img, (idx % 4) * 32 + (x & 1) * 16, (idx / 4) * 32 + (y & 1) * 16, 16, 16, x * TP, y * TP, TP, TP);
  }

  // Детерминированный «шум» по координатам тайла.
  public static double Hash(long x, long y, long s = 0) {
    unchecked {
      uint h = (uint)(x * 374761393L + y * 668265263L + s * 2246822519L);
      h = (h ^ (h >> 13)) * 1274126177u;
      return (h ^ (h >> 16)) / 4294967296.0;
    }
  }

  // Сброс кэшей спрайтов и свечений (смена сцены на платформе, тесты).
  public static void ResetCaches() { cache.Clear(); glowCache.Clear(); rgbCache.Clear(); }

  // ---------- статичный холст карты ----------
  static int At(ProcInfo P, int x, int y) { return x < 0 || y < 0 || x >= P.Tw || y >= P.Th ? ProcGen.VOID : P.Tiles[y * P.Tw + x]; }
  static bool IsFloor(ProcInfo P, int x, int y) { int v = At(P, x, y); return v == ProcGen.FLOOR || v == ProcGen.BLOCK; }

  public static Canvas Build(NavGrid nav, int themeKey) {
    ProcInfo P = nav.Proc; TileTheme th = Theme(themeKey);
    Canvas c = GfxHost.CreateCanvas();
    c.Width = P.Tw * TP; c.Height = P.Th * TP;
    Ctx g = c.GetContext();
    g.ImageSmoothingEnabled = false;
    // пустота
    g.FillStyle = th.Void; g.FillRect(0, 0, c.Width, c.Height);
    for (int y = 0; y < P.Th; y++) for (int x = 0; x < P.Tw; x++) if (At(P, x, y) == ProcGen.VOID && Hash(x, y, 9) < 0.18) {
      g.FillStyle = th.VoidDot; g.FillRect(x * TP + Math.Floor(Hash(x, y, 1) * 14), y * TP + Math.Floor(Hash(x, y, 2) * 14), 2, 2);
    }
    // пол
    for (int y = 0; y < P.Th; y++) for (int x = 0; x < P.Tw; x++) if (IsFloor(P, x, y)) FloorTile(g, x, y, th, themeKey);
    // ковры и возвышения (лобби) — поверх пола, под стенами
    foreach (ProcDeco d in P.Deco) if (d.Type == "rug") Rug(g, d, th); else if (d.Type == "dais") Dais(g, d, th);
    // стихийные поверхности: лава, шипы, вода, доски мостов
    if (P.Ground != null) for (int y = 0; y < P.Th; y++) for (int x = 0; x < P.Tw; x++) {
      int v = P.Ground[y * P.Tw + x];
      if (v != 0) GroundTile(g, P, x, y, v, themeKey);
    }
    // узор пола по биому в каждой комнате
    if (themeKey != LOBBY && !Outdoor(themeKey) && nav.Rooms != null) foreach (NavRoom r in nav.Rooms) RoomPattern(g, nav, r, themeKey, th);
    // наземные детали (лепестки, руны, грибы…)
    foreach (ProcDeco d in P.Deco) if (d.Flat) Decal(g, d.Type, d.Tx * TP, d.Ty * TP, d.Seed, th);
    // тень от стены на пол
    g.FillStyle = "rgba(0,0,0,0.28)";
    for (int y = 0; y < P.Th; y++) for (int x = 0; x < P.Tw; x++) {
      if (!IsFloor(P, x, y)) continue;
      if (At(P, x, y - 1) == ProcGen.WALL) g.FillRect(x * TP, y * TP, TP, 4);
      if (At(P, x - 1, y) == ProcGen.WALL) g.FillRect(x * TP, y * TP, 2, TP);
      if (At(P, x + 1, y) == ProcGen.WALL) g.FillRect(x * TP + TP - 1, y * TP, 1, TP);
    }
    // стены
    for (int y = 0; y < P.Th; y++) for (int x = 0; x < P.Tw; x++) {
      if (At(P, x, y) != ProcGen.WALL) continue;
      if (IsFloor(P, x, y + 1)) WallFace(g, x, y, th);
      else WallTop(g, P, x, y, th);
    }
    return c;
  }

  // Улица (город, земли «Пути героя»): трава кодом — пятна оттенков, травинки, цветы.
  static readonly string[] FLOWERS = { "#ffe27a", "#ffffff", "#ff9ccc", "#b6a8ff" };
  static void GrassTile(Ctx g, int x, int y, TileTheme th) {
    int px = x * TP, py = y * TP; double r = Hash(x, y, 3), b = Hash(x >> 1, y >> 1, 4);
    g.FillStyle = th.Floor[b < 0.3 ? 1 : b > 0.85 ? 2 : 0]; g.FillRect(px, py, TP, TP);
    g.FillStyle = "rgba(0,0,0,0.06)"; if (r < 0.5) g.FillRect(px + Math.Floor(Hash(x, y, 5) * 10), py + Math.Floor(Hash(x, y, 6) * 10), 6, 4);
    g.FillStyle = th.Grass;
    for (int i = 0; i < 3; i++) { double sx = px + 1 + Math.Floor(Hash(x, y, 30 + i) * 13), sy = py + 2 + Math.Floor(Hash(x, y, 40 + i) * 11); g.FillRect(sx, sy, 1, 3); g.FillRect(sx + 1, sy + 1, 1, 2); }
    g.FillStyle = "rgba(255,255,255,0.10)"; g.FillRect(px + Math.Floor(Hash(x, y, 7) * 14), py + Math.Floor(Hash(x, y, 8) * 14), 2, 1);
    double f = Hash(x, y, 9);
    if (f < 0.05) { g.FillStyle = FLOWERS[(int)Math.Floor(Hash(x, y, 10) * 4)]; double sx = px + 3 + Math.Floor(Hash(x, y, 11) * 9), sy = py + 3 + Math.Floor(Hash(x, y, 12) * 9); g.FillRect(sx, sy, 2, 2); g.FillStyle = "#3f7a2e"; g.FillRect(sx, sy + 2, 1, 2); }
  }
  static void FloorTile(Ctx g, int x, int y, TileTheme th, int key) {
    TileSet ts; IImage set = TILESET.TryGetValue(key, out ts) ? Assets.Get(ts.Src) : null;
    if (set != null) { FloorFromSet(g, x, y, set, ts); return; }
    if (Outdoor(key)) { GrassTile(g, x, y, th); return; }   // картинка травы не загрузилась — трава кодом
    int px = x * TP, py = y * TP; double r = Hash(x, y, 3);
    // плитка 2×2 тайла с лёгким шахматным оттенком
    int big = ((x >> 1) + (y >> 1)) & 1;
    g.FillStyle = th.Floor[big != 0 ? 1 : r < 0.12 ? 2 : 0];
    g.FillRect(px, py, TP, TP);
    g.FillStyle = th.Seam;
    if ((x & 1) == 0) g.FillRect(px, py, 1, TP);
    if ((y & 1) == 0) g.FillRect(px, py, TP, 1);
    // блик на краю плитки
    g.FillStyle = "rgba(255,255,255,0.07)";
    if ((x & 1) == 0) g.FillRect(px + 1, py, 1, TP);
    if ((y & 1) == 0) g.FillRect(px, py + 1, TP, 1);
    // детали: трещины, камешки, травинки, лепестки
    double d = Hash(x, y, 5);
    if (key == LOBBY) {
      // доски
      g.FillStyle = "rgba(0,0,0,0.18)";
      g.FillRect(px, py + 7, TP, 1);
      if (Hash(x, y, 6) < 0.5) g.FillRect(px + Math.Floor(Hash(x, y, 7) * 14), py, 1, 7); else g.FillRect(px + Math.Floor(Hash(x, y, 8) * 14), py + 8, 1, 8);
      if (d < 0.08) { g.FillStyle = "rgba(0,0,0,0.25)"; g.FillRect(px + 5, py + 3, 2, 1); }
      return;
    }
    if (d < 0.07) { // трещина
      g.FillStyle = "rgba(0,0,0,0.22)";
      double sx = px + 3 + Math.Floor(Hash(x, y, 11) * 8), sy = py + 3 + Math.Floor(Hash(x, y, 12) * 8);
      g.FillRect(sx, sy, 3, 1); g.FillRect(sx + 2, sy + 1, 1, 2); g.FillRect(sx + 3, sy + 3, 2, 1);
    } else if (d < 0.14) { // камешки
      g.FillStyle = "rgba(0,0,0,0.18)"; g.FillRect(px + 4 + Math.Floor(Hash(x, y, 13) * 8), py + 4 + Math.Floor(Hash(x, y, 14) * 8), 2, 2);
      g.FillStyle = "rgba(255,255,255,0.12)"; g.FillRect(px + 9, py + 10, 1, 1);
    } else if (d < 0.2) { // трава / мох
      g.FillStyle = th.Grass;
      double sx = px + 3 + Math.Floor(Hash(x, y, 15) * 9), sy = py + 6 + Math.Floor(Hash(x, y, 16) * 6);
      g.FillRect(sx, sy, 1, 3); g.FillRect(sx + 2, sy - 1, 1, 4); g.FillRect(sx + 4, sy + 1, 1, 2);
    } else if (d < 0.24) { // цветок/лепесток/искра — акцент этажа
      g.FillStyle = th.Detail;
      double sx = px + 4 + Math.Floor(Hash(x, y, 17) * 8), sy = py + 4 + Math.Floor(Hash(x, y, 18) * 8);
      g.FillRect(sx, sy, 2, 1); g.FillRect(sx, sy + 1, 1, 1);
    }
    if (key == 4 && Hash(x, y, 19) < 0.05) { // тлеющие трещины пепельной цитадели
      g.FillStyle = "#ff6a2a"; double sx = px + 2 + Math.Floor(Hash(x, y, 20) * 10); g.FillRect(sx, py + 8, 4, 1); g.FillRect(sx + 3, py + 9, 1, 2);
    }
    if (key == 5 && Hash(x, y, 21) < 0.06) { g.FillStyle = "#fff3b0"; g.FillRect(px + 7, py + 7, 1, 1); g.FillRect(px + 6, py + 8, 3, 0.6); }
    if (key == 3 && Hash(x, y, 22) < 0.04) { g.FillStyle = "rgba(160,200,255,0.25)"; g.FillRect(px + 2, py + 9, 9, 3); }
  }

  // Лицевая грань стены: кирпичная кладка с верхней кромкой.
  static void WallFace(Ctx g, int x, int y, TileTheme th) {
    int px = x * TP, py = y * TP;
    g.FillStyle = th.Face[0]; g.FillRect(px, py, TP, TP);
    g.FillStyle = th.Face[2];
    for (int row = 0; row < 4; row++) {
      int by = py + 3 + row * 4;
      g.FillRect(px, by, TP, 1);
      int off = ((row + x) & 1) != 0 ? 0 : 4;
      for (int bx = off; bx < TP; bx += 8) g.FillRect(px + bx, by - 3, 1, 3);
    }
    g.FillStyle = th.Face[1];
    for (int row = 0; row < 4; row++) if (Hash(x, y, row) < 0.35) g.FillRect(px + Math.Floor(Hash(x, y, row + 7) * 10), py + row * 4, 5, 3);
    // кромка сверху и тёмный низ
    g.FillStyle = th.Rim; g.FillRect(px, py, TP, 2);
    g.FillStyle = "rgba(0,0,0,0.35)"; g.FillRect(px, py + TP - 2, TP, 2);
  }
  // Верх стены: тёмная заливка с обводкой по краям, где стена кончается.
  static void WallTop(Ctx g, ProcInfo P, int x, int y, TileTheme th) {
    int px = x * TP, py = y * TP;
    g.FillStyle = th.Top; g.FillRect(px, py, TP, TP);
    g.FillStyle = th.Rim;
    if (At(P, x, y - 1) != ProcGen.WALL) g.FillRect(px, py, TP, 2);
    if (At(P, x - 1, y) != ProcGen.WALL) g.FillRect(px, py, 2, TP);
    if (At(P, x + 1, y) != ProcGen.WALL) g.FillRect(px + TP - 2, py, 2, TP);
    if (At(P, x, y + 1) != ProcGen.WALL) g.FillRect(px, py + TP - 2, TP, 2);
    if (Hash(x, y, 30) < 0.15) { g.FillStyle = "rgba(255,255,255,0.05)"; g.FillRect(px + 5, py + 5, 4, 3); }
  }

  // Поверхность соседнего тайла (за краем карты — 0).
  static int Nb(ProcInfo P, int x, int y) { return x >= 0 && y >= 0 && x < P.Tw && y < P.Th ? P.Ground[y * P.Tw + x] : 0; }
  // Кайма по сторонам, где сосед другого вида.
  static void Edge(Ctx g, ProcInfo P, int x, int y, int v, string col, int w) {
    int px = x * TP, py = y * TP;
    g.FillStyle = col;
    if (Nb(P, x, y - 1) != v) g.FillRect(px, py, TP, w);
    if (Nb(P, x, y + 1) != v) g.FillRect(px, py + TP - w, TP, w);
    if (Nb(P, x - 1, y) != v) g.FillRect(px, py, w, TP);
    if (Nb(P, x + 1, y) != v) g.FillRect(px + TP - w, py, w, TP);
  }
  static readonly string[] BED = { "#ff6a8a", "#ffe27a", "#ffffff", "#9a7aff" };
  // Поверхность тайла: 11 — мощёная дорожка, 12 — земля, 13 — клумба (улица); 1 — лава, 2 — шипы, 3 — вода, 4 — доски, 5 — лёд, 6 — яд, 7–10 — конвейер.
  static void GroundTile(Ctx g, ProcInfo P, int x, int y, int v, int key) {
    int px = x * TP, py = y * TP; double r = Hash(x, y, 60);
    // город: мостовая и дорога из нарисованного листа (картинки нет — кодом, ниже)
    TileSet ts; IImage set = (v == 11 || v == 12) && TILESET.TryGetValue(key, out ts) && ts.Path != null ? Assets.Get(ts.Src) : null;
    if (set != null) { var t = TILESET[key]; FloorFromSet(g, x, y, set, new TileSet { Rare = new int[0], Common = v == 11 ? t.Path : t.Dirt }); Edge(g, P, x, y, v, v == 11 ? "rgba(60,90,40,0.35)" : "rgba(70,100,45,0.45)", v == 11 ? 1 : 2); return; }
    if (v == 11) {   // мощёная дорожка: светлый камень, плитки разного размера
      g.FillStyle = "#cdbb98"; g.FillRect(px, py, TP, TP);
      int o = (y & 1) * 4;
      g.FillStyle = "#b7a37f"; g.FillRect(px, py + 7, TP, 1); g.FillRect(px, py + 15, TP, 1); g.FillRect(px + ((o + 6) & 15), py, 1, 7); g.FillRect(px + ((o + 12) & 15), py + 8, 1, 7);
      g.FillStyle = "rgba(255,255,255,0.18)"; g.FillRect(px + ((o + 1) & 15), py + 1, 4, 1); g.FillRect(px + ((o + 8) & 15), py + 9, 3, 1);
      if (r < 0.15) { g.FillStyle = "#5f9a44"; g.FillRect(px + 2 + Math.Floor(r * 60) % 12, py + 6, 2, 1); }
      Edge(g, P, x, y, v, "rgba(60,90,40,0.35)", 1);
      return;
    }
    if (v == 12) {   // утоптанная земля дороги
      g.FillStyle = "#b08a5a"; g.FillRect(px, py, TP, TP);
      g.FillStyle = "#9c7a4e"; g.FillRect(px + 2 + Math.Floor(r * 9), py + 4, 3, 2); g.FillRect(px + 9, py + 10 + Math.Floor(r * 3), 4, 2);
      g.FillStyle = "rgba(255,255,255,0.12)"; g.FillRect(px + 5, py + 8, 2, 1);
      Edge(g, P, x, y, v, "rgba(70,100,45,0.45)", 2);
      return;
    }
    if (v == 13) {   // клумба: тёмная земля и цветы
      g.FillStyle = "#6a4a30"; g.FillRect(px, py, TP, TP);
      for (int i = 0; i < 4; i++) { double sx = px + 2 + Math.Floor(Hash(x, y, 80 + i) * 11), sy = py + 2 + Math.Floor(Hash(x, y, 85 + i) * 11); g.FillStyle = "#3f7a2e"; g.FillRect(sx, sy + 1, 2, 2); g.FillStyle = BED[(x + y + i) & 3]; g.FillRect(sx, sy, 2, 2); }
      Edge(g, P, x, y, v, "#4a3020", 1);
      return;
    }
    if (v == 1) {
      g.FillStyle = "#c2310f"; g.FillRect(px, py, TP, TP);
      g.FillStyle = "#ff6a1a"; g.FillRect(px + 2, py + 3, 9, 3); g.FillRect(px + 6, py + 9, 8, 3);
      g.FillStyle = "#ffd23f"; g.FillRect(px + 4 + Math.Floor(r * 6), py + 4, 3, 1); g.FillRect(px + 8, py + 10, 3, 1);
      Edge(g, P, x, y, v, "#3a1a10", 2); Edge(g, P, x, y, v, "#7a2a12", 3);
    } else if (v == 2) {
      g.FillStyle = "rgba(40,60,30,0.85)"; g.FillRect(px, py, TP, TP);
      for (int i = 0; i < 5; i++) {
        double sx = px + Math.Floor(Hash(x, y, 61 + i) * 13), sy = py + Math.Floor(Hash(x, y, 71 + i) * 12);
        g.FillStyle = "#2e4a22"; g.FillRect(sx, sy, 3, 3);
        g.FillStyle = "#c86ad8"; g.FillRect(sx + 1, sy - 1, 1, 2);
      }
      g.FillStyle = "#5a7a3a"; g.FillRect(px + 3, py + 7, 10, 1); g.FillRect(px + 7, py + 3, 1, 9);
      Edge(g, P, x, y, v, "rgba(20,30,15,0.7)", 1);
    } else if (v == 3) {
      g.FillStyle = key == 4 ? "#2a1a14" : "#2f6a9a"; g.FillRect(px, py, TP, TP);
      g.FillStyle = "#4a8cc4"; g.FillRect(px + 2, py + 4 + Math.Floor(r * 4), 6, 1); g.FillRect(px + 8, py + 10, 5, 1);
      g.FillStyle = "rgba(255,255,255,0.35)"; g.FillRect(px + 3, py + 3, 2, 1);
      if (key == 1 && r < 0.3) { g.FillStyle = "#5a9a4a"; g.FillRect(px + 6, py + 6, 5, 3); g.FillStyle = "#ffb3d0"; g.FillRect(px + 8, py + 6, 2, 1); }
      Edge(g, P, x, y, v, "#1d4060", 1); Edge(g, P, x, y, v, "rgba(200,230,255,0.25)", 2);
    } else if (v == 5) {   // лёд: голубой, блики и трещины
      g.FillStyle = "#9fd4f0"; g.FillRect(px, py, TP, TP);
      g.FillStyle = "#c8ecff"; g.FillRect(px + 2, py + 2, 6, 1); g.FillRect(px + 9, py + 8, 4, 1);
      g.FillStyle = "#ffffff"; g.FillRect(px + 3 + Math.Floor(r * 5), py + 5, 2, 1);
      g.FillStyle = "#6aa8cc"; g.FillRect(px + 5, py + 10, 1, 3); g.FillRect(px + 6, py + 12, 3, 1); g.FillRect(px + 11, py + 2, 1, 3);
      Edge(g, P, x, y, v, "#5a8aaa", 1); Edge(g, P, x, y, v, "rgba(255,255,255,0.35)", 2);
      return;
    } else if (v == 6) {   // ядовитая лужа
      g.FillStyle = "#2f4a14"; g.FillRect(px, py, TP, TP);
      g.FillStyle = "#5a9a22"; g.FillRect(px + 1, py + 1, TP - 2, TP - 2);
      g.FillStyle = "#7cc832"; g.FillRect(px + 3, py + 4, 5, 2); g.FillRect(px + 9, py + 9, 4, 2);
      g.FillStyle = "#b8ff6a"; g.FillRect(px + 4 + Math.Floor(r * 6), py + 7, 2, 2);
      g.FillStyle = "rgba(120,60,150,0.45)"; g.FillRect(px + 10, py + 3, 3, 2);
      Edge(g, P, x, y, v, "#22380c", 1);
      return;
    } else if (v >= 7 && v <= 10) {   // конвейер: металлическая лента, бортики вдоль хода (стрелки — оверлей)
      bool horiz = v <= 8;
      g.FillStyle = "#3a3e48"; g.FillRect(px, py, TP, TP);
      g.FillStyle = "#2a2d36"; for (int i = 0; i < TP; i += 4) { if (horiz) g.FillRect(px + i, py + 3, 1, TP - 6); else g.FillRect(px + 3, py + i, TP - 6, 1); }
      g.FillStyle = "#6a6e7a";
      if (horiz) { g.FillRect(px, py, TP, 2); g.FillRect(px, py + TP - 2, TP, 2); } else { g.FillRect(px, py, 2, TP); g.FillRect(px + TP - 2, py, 2, TP); }
      g.FillStyle = "#ffd23f"; if (horiz) { g.FillRect(px + 2, py, 2, 1); g.FillRect(px + 10, py + TP - 1, 2, 1); } else { g.FillRect(px, py + 2, 1, 2); g.FillRect(px + TP - 1, py + 10, 1, 2); }
      return;
    } else if (v == 4) {
      g.FillStyle = "#7a5230"; g.FillRect(px, py, TP, TP);
      g.FillStyle = "#5a3a20";
      for (int i = 0; i < TP; i += 4) g.FillRect(px, py + i, TP, 1);
      g.FillStyle = "#9a6a40"; g.FillRect(px + Math.Floor(r * 10), py + 1, 4, 1);
      g.FillStyle = "#3a2614"; g.FillRect(px + 2, py + 2, 1, 1); g.FillRect(px + 13, py + 10, 1, 1);
    }
  }

  // Узор пола комнаты по биому: дорожки из камней, мох, решётки, лавовые трещины, звёздные руны (рисуется в холст карты).
  static void RoomPattern(Ctx g, NavGrid nav, NavRoom r, int key, TileTheme th) {
    if (r.Rect == null || r.Type == "start" && key == LOBBY) return;
    ProcInfo P = nav.Proc;
    double T = P.T;
    int x0 = U.RoundI(r.Rect[0] / T), y0 = U.RoundI(r.Rect[1] / T), x1 = U.RoundI(r.Rect[2] / T) - 1, y1 = U.RoundI(r.Rect[3] / T) - 1;
    int cx = U.RoundI((x0 + x1) / 2.0), cy = U.RoundI((y0 + y1) / 2.0), seed = x0 * 31 + y0 * 17;
    if (key == 1) {
      // каменные плиты-ступени от центра к дверям и кольцо из лепестков
      for (int x = x0; x <= x1; x++) if (Fl(P, x, cy) && (x + seed) % 2 == 0) { int px = x * TP, py = cy * TP; g.FillStyle = "#a89a94"; g.FillRect(px + 3, py + 3, 10, 9); g.FillStyle = "#c4b8b2"; g.FillRect(px + 3, py + 3, 10, 2); g.FillStyle = "#8a7c76"; g.FillRect(px + 3, py + 11, 10, 1); }
      for (int y = y0; y <= y1; y++) if (Fl(P, cx, y) && (y + seed) % 2 == 0) { int px = cx * TP, py = y * TP; g.FillStyle = "#a89a94"; g.FillRect(px + 3, py + 3, 10, 9); g.FillStyle = "#c4b8b2"; g.FillRect(px + 3, py + 3, 10, 2); g.FillStyle = "#8a7c76"; g.FillRect(px + 3, py + 11, 10, 1); }
      for (int k = 0; k < 18; k++) { double a = k / 18.0 * U.TAU, R = Math.Min(x1 - x0, y1 - y0) * 0.32 * TP, px = (cx + 0.5) * TP + Math.Cos(a) * R, py = (cy + 0.5) * TP + Math.Sin(a) * R * 0.8; g.FillStyle = k % 2 != 0 ? "#ffb3d0" : "#ff8fbf"; g.FillRect(U.Round(px), U.Round(py), 3, 2); }
    } else if (key == 2) {
      // мох у стен и треснувшие плиты
      for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) {
        if (!Fl(P, x, y)) continue;
        bool edge = x == x0 || x == x1 || y == y0 || y == y1; double h = Hash(x, y, 120);
        int px = x * TP, py = y * TP;
        if (edge && h < 0.6) { g.FillStyle = "rgba(70,130,90,0.5)"; g.FillRect(px + (int)(h * 6), py + 2, 12, 10); g.FillStyle = "rgba(120,190,130,0.4)"; g.FillRect(px + 3, py + 4, 4, 2); }
        else if (h < 0.08) { g.FillStyle = th.Seam; g.FillRect(px + 2, py + 7, 12, 1); g.FillRect(px + 7, py + 2, 1, 12); }
      }
    } else if (key == 3) {
      // металлические решётки-настилы и мокрые полосы
      for (int y = cy - 1; y <= cy + 1; y++) for (int x = x0 + 2; x <= x1 - 2; x++) {
        if (!Fl(P, x, y) || Hash(x, y, 130) < 0.35) continue;
        int px = x * TP, py = y * TP; g.FillStyle = "#4a5468"; g.FillRect(px + 1, py + 1, 14, 14); g.FillStyle = "#6a768e";
        for (int i = 3; i < 14; i += 3) g.FillRect(px + 1, py + i, 14, 1);
        g.FillStyle = "#8a96ae"; g.FillRect(px + 1, py + 1, 14, 1);
      }
      for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) if (Fl(P, x, y) && Hash(x, y, 131) < 0.12) { int px = x * TP, py = y * TP; g.FillStyle = "rgba(120,170,220,0.35)"; g.FillRect(px, py + 6, 16, 3); g.FillStyle = "rgba(220,240,255,0.4)"; g.FillRect(px + 4, py + 6, 4, 1); }
    } else if (key == 4) {
      // светящиеся лавовые трещины
      g.StrokeStyle = "#ff6a1a"; g.LineWidth = 1;
      for (int k = 0; k < 4; k++) {
        double px = (x0 + 1 + Hash(k, seed, 140) * (x1 - x0 - 2)) * TP, py = (y0 + 1 + Hash(seed, k, 141) * (y1 - y0 - 2)) * TP;
        g.BeginPath(); g.MoveTo(px, py);
        for (int i = 0; i < 6; i++) { px += (Hash(k, i, 142) - 0.5) * 20; py += 6 + Hash(i, k, 143) * 6; if (!Fl(P, (int)Math.Floor(px / TP), (int)Math.Floor(py / TP))) break; g.LineTo(U.Round(px) + 0.5, U.Round(py) + 0.5); }
        g.Stroke();
      }
      g.FillStyle = "rgba(255,120,40,0.18)";
      for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++) if (Fl(P, x, y) && Hash(x, y, 144) < 0.1) { int px = x * TP, py = y * TP; g.FillRect(px + 2, py + 2, 12, 12); }
    } else if (key == 5) {
      // руна-круг в центре и созвездие
      double R = Math.Min(x1 - x0, y1 - y0) * 0.36 * TP, mx = (cx + 0.5) * TP, my = (cy + 0.5) * TP;
      g.StrokeStyle = "rgba(217,184,255,0.45)"; g.LineWidth = 2; g.BeginPath(); g.Arc(mx, my, R, 0, U.TAU); g.Stroke();
      g.LineWidth = 1; g.BeginPath(); g.Arc(mx, my, R * 0.78, 0, U.TAU); g.Stroke();
      g.FillStyle = "rgba(255,243,176,0.8)";
      for (int k = 0; k < 8; k++) { double a = k / 8.0 * U.TAU; g.FillRect(U.Round(mx + Math.Cos(a) * R * 0.89) - 1, U.Round(my + Math.Sin(a) * R * 0.89) - 1, 3, 3); }
      g.StrokeStyle = "rgba(255,243,176,0.35)"; g.BeginPath();
      for (int k = 0; k < 5; k++) { double px = (x0 + 1 + Hash(k, seed, 150) * (x1 - x0 - 1)) * TP, py = (y0 + 1 + Hash(seed, k, 151) * (y1 - y0 - 1)) * TP; if (k != 0) g.LineTo(px, py); else g.MoveTo(px, py); g.FillRect(U.Round(px) - 1, U.Round(py) - 1, 3, 3); }
      g.Stroke();
    }
    // арена: кольцо-эмблема у всех биомов
    if (r.Type == "boss") {
      double mx = (cx + 0.5) * TP, my = (cy + 0.5) * TP, R = Math.Min(x1 - x0, y1 - y0) * 0.42 * TP;
      g.StrokeStyle = "rgba(255,90,90,0.35)"; g.LineWidth = 3; g.BeginPath(); g.Arc(mx, my, R, 0, U.TAU); g.Stroke();
      g.LineWidth = 1; g.StrokeStyle = "rgba(255,200,120,0.35)"; g.BeginPath(); g.Arc(mx, my, R - 6, 0, U.TAU); g.Stroke();
    }
  }
  static bool Fl(ProcInfo P, int x, int y) { return At(P, x, y) == ProcGen.FLOOR; }

  // Наземные детали (проходимы): рисуются прямо в холст карты. Неизвестный вид — ничего (в JS: нет ключа в DECALS).
  static readonly int[][] RunePts = { new[] { 2, 3 }, new[] { 7, 2 }, new[] { 12, 6 }, new[] { 9, 11 }, new[] { 4, 9 } };
  static void Decal(Ctx g, string type, int x, int y, int s, TileTheme th) {
    switch (type) {
      case "petals": g.FillStyle = "#ffb3d0"; for (int i = 0; i < 4; i++) g.FillRect(x + ((s * 7 + i * 5) % 13), y + ((s * 3 + i * 7) % 13), 2, 1); break;
      case "mushroom": { int ox = x + 4 + s % 6, oy = y + 6 + s % 4; g.FillStyle = "#d9f0ff"; g.FillRect(ox + 1, oy + 2, 1, 3); g.FillStyle = "#5fd3ff"; g.FillRect(ox - 1, oy, 5, 2); g.FillStyle = "#bff3ff"; g.FillRect(ox, oy, 1, 1); break; }
      case "puddle": g.FillStyle = "rgba(80,140,200,0.55)"; g.FillRect(x + 2 + s % 4, y + 6, 9, 4); g.FillStyle = "rgba(220,240,255,0.5)"; g.FillRect(x + 4 + s % 4, y + 7, 3, 1); break;
      case "ember": g.FillStyle = "#ff6a2a"; g.FillRect(x + 3 + s % 9, y + 5 + s % 7, 2, 1); g.FillStyle = "#3a2a24"; g.FillRect(x + 6, y + 9, 5, 2); break;
      case "rune": g.FillStyle = "#d9b8ff"; foreach (int[] p in RunePts) g.FillRect(x + p[0], y + p[1], 1, 1); g.FillStyle = "rgba(217,184,255,0.35)"; g.FillRect(x + 2, y + 3, 5, 1); g.FillRect(x + 7, y + 2, 1, 4); break;
      case "thorns": g.FillStyle = "#3a5a2a"; g.FillRect(x + 3, y + 8, 9, 1); g.FillStyle = "#c86ad8"; g.FillRect(x + 5, y + 7, 1, 1); g.FillRect(x + 9, y + 7, 1, 1); break;
      case "lily": g.FillStyle = "#5a9a4a"; g.FillRect(x + 4 + s % 5, y + 5, 5, 3); g.FillStyle = "#ffd6e8"; g.FillRect(x + 6 + s % 5, y + 5, 2, 1); break;
      case "roots": g.FillStyle = "#5a3a20"; g.FillRect(x, y + 6 + s % 4, 10, 2); g.FillRect(x + 8, y + 3, 2, 8); g.FillRect(x + 10, y + 10, 6, 1); break;
      case "gear": g.FillStyle = "#6a7080"; g.FillRect(x + 4, y + 4, 8, 8); g.FillStyle = "#3a404c"; g.FillRect(x + 6, y + 6, 4, 4); g.FillStyle = "#6a7080"; g.FillRect(x + 7, y + 2, 2, 12); g.FillRect(x + 2, y + 7, 12, 2); break;
      case "ash": g.FillStyle = "rgba(160,150,140,0.45)"; g.FillRect(x + 2 + s % 6, y + 4, 8, 5); g.FillRect(x + 5, y + 8, 6, 3); break;
      case "grass": for (int i = 0; i < 3; i++) { int ox = x + 2 + ((s * 5 + i * 4) % 11), oy = y + 5 + ((s + i * 3) % 6); g.FillStyle = "rgba(0,0,0,0.18)"; g.FillRect(ox - 2, oy + 5, 6, 1); g.FillStyle = th.Grass; g.FillRect(ox, oy, 1, 5); g.FillRect(ox + 1, oy + 1, 1, 4); g.FillRect(ox - 1, oy + 2, 1, 3); g.FillRect(ox + 2, oy + 2, 1, 3); g.FillStyle = "#ffffff33"; g.FillRect(ox, oy, 1, 2); } break;
      case "flowers": { string[] cols = { "#ffd23f", "#ff9ccc", "#ffffff", th.Detail }; for (int i = 0; i < 4; i++) { int ox = x + 2 + ((s * 7 + i * 5) % 12), oy = y + 2 + ((s * 3 + i * 4) % 12); g.FillStyle = th.Grass; g.FillRect(ox, oy + 1, 1, 2); g.FillStyle = cols[(s + i) % 4]; g.FillRect(ox - 1, oy, 3, 1); g.FillRect(ox, oy - 1, 1, 1); } break; }
      case "pebbles": for (int i = 0; i < 4; i++) { int ox = x + 1 + ((s * 3 + i * 6) % 13), oy = y + 2 + ((s * 5 + i * 3) % 12); g.FillStyle = th.Face[1]; g.FillRect(ox, oy, 2, 2); g.FillStyle = th.Rim; g.FillRect(ox, oy, 1, 1); } break;
      case "crack": { g.FillStyle = th.Seam; int cx = x + 2 + s % 5, cy = y + 3; for (int i = 0; i < 7; i++) { g.FillRect(cx, cy, 1, 2); cx += (i + s) % 2 != 0 ? 1 : 2; cy += 1 + ((i * s) % 2); } g.FillRect(x + 8, y + 7, 3, 1); break; }
      case "moss": g.FillStyle = "rgba(80,140,90,0.55)"; g.FillRect(x + 1 + s % 4, y + 3, 9, 5); g.FillRect(x + 4, y + 7, 8, 4); g.FillStyle = "rgba(140,200,140,0.5)"; g.FillRect(x + 5, y + 4, 2, 1); break;
      case "bones": g.FillStyle = "#d8d0bc"; g.FillRect(x + 3, y + 8, 8, 1); g.FillRect(x + 2, y + 7, 2, 3); g.FillRect(x + 10, y + 7, 2, 3); if (s % 2 != 0) { g.FillRect(x + 7, y + 3, 4, 3); g.FillStyle = "#2a1d14"; g.FillRect(x + 8, y + 4, 1, 1); g.FillRect(x + 10, y + 4, 1, 1); } break;
      case "leaves": { string[] cols = { "#c87a3a", "#d8a040", "#8a5a2a" }; for (int i = 0; i < 5; i++) { g.FillStyle = cols[(s + i) % 3]; g.FillRect(x + ((s * 5 + i * 3) % 14), y + ((s * 7 + i * 5) % 14), 2, 1); } break; }
      case "sparkle": { g.FillStyle = th.Detail; int ox = x + 3 + s % 9, oy = y + 3 + (s * 3) % 9; g.FillRect(ox, oy - 2, 1, 5); g.FillRect(ox - 2, oy, 5, 1); g.FillStyle = "#ffffff"; g.FillRect(ox, oy, 1, 1); break; }
      case "debris": g.FillStyle = th.Face[2]; g.FillRect(x + 2 + s % 6, y + 5, 4, 3); g.FillRect(x + 9, y + 9 + s % 3, 3, 2); g.FillStyle = th.Rim; g.FillRect(x + 2 + s % 6, y + 5, 4, 1); break;
      case "tiles": g.FillStyle = th.Seam; g.FillRect(x + 1, y + 1, 14, 14); g.FillStyle = th.Floor[2]; g.FillRect(x + 2, y + 2, 5, 5); g.FillRect(x + 9, y + 2, 5, 5); g.FillRect(x + 2, y + 9, 5, 5); if (s % 3 != 0) g.FillRect(x + 9, y + 9, 5, 5); g.FillStyle = th.Accent; g.FillRect(x + 7, y + 7, 2, 2); break;
      case "pond":
        g.FillStyle = "#3a7ab0"; g.FillRect(x + 1, y + 3, 14, 10); g.FillRect(x + 3, y + 2, 10, 12);
        g.FillStyle = "#5aa0d8"; g.FillRect(x + 3, y + 4, 10, 2); g.FillStyle = "#ff8a3b"; g.FillRect(x + 4 + s % 5, y + 8, 3, 1); g.FillRect(x + 4 + s % 5, y + 7, 1, 1);
        g.FillStyle = "#ffffff"; g.FillRect(x + 9, y + 10, 2, 1); g.FillStyle = "#5a9a4a"; g.FillRect(x + 11, y + 4, 3, 2); g.FillStyle = "#8a8696"; g.FillRect(x + 1, y + 12, 3, 2); g.FillRect(x + 12, y + 2, 3, 2);
        break;
      case "nebula": g.FillStyle = "rgba(217,184,255,0.18)"; g.FillRect(x + 1, y + 4, 14, 8); g.FillRect(x + 4, y + 1, 8, 14); g.FillStyle = th.Detail; g.FillRect(x + 4 + s % 7, y + 5, 1, 1); g.FillRect(x + 10, y + 10 - s % 4, 1, 1); break;
      case "seal": g.StrokeStyle = "rgba(255,90,60,0.6)"; g.LineWidth = 1; g.BeginPath(); g.Arc(x + 8, y + 8, 6, 0, U.TAU); g.Stroke(); g.FillStyle = "rgba(255,90,60,0.7)"; g.FillRect(x + 7, y + 4, 2, 8); g.FillRect(x + 4, y + 7, 8, 2); break;
    }
  }

  static void Rug(Ctx g, ProcDeco d, TileTheme th) {
    int px = d.Tx * TP, py = d.Ty * TP, W = d.W * TP, H = d.H * TP;
    string[] col = d.Color == "blue" ? new[] { "#2d4f8a", "#3c66ad", "#ffcf6a" } : new[] { "#8a2433", "#a8333f", "#ffcf6a" };
    g.FillStyle = col[0]; g.FillRect(px + 2, py + 2, W - 4, H - 4);
    g.FillStyle = col[1]; g.FillRect(px + 5, py + 5, W - 10, H - 10);
    g.FillStyle = col[2];
    g.FillRect(px + 7, py + 7, W - 14, 1); g.FillRect(px + 7, py + H - 8, W - 14, 1); g.FillRect(px + 7, py + 7, 1, H - 14); g.FillRect(px + W - 8, py + 7, 1, H - 14);
    for (int yy = py + 14; yy < py + H - 14; yy += 12) { g.FillRect(px + W / 2.0 - 2, yy, 4, 4); }
    g.FillStyle = "rgba(0,0,0,0.25)"; g.FillRect(px + 2, py + H - 2, W - 4, 2);
  }
  static void Dais(Ctx g, ProcDeco d, TileTheme th) {
    int px = d.Tx * TP, py = d.Ty * TP;
    g.FillStyle = "#6a6a86"; g.FillRect(px, py, TP, TP);
    g.FillStyle = "#7d7d9c"; g.FillRect(px + 1, py + 1, TP - 2, TP - 2);
    g.FillStyle = "#5a5a74"; g.FillRect(px, py + TP - 1, TP, 1); g.FillRect(px + TP - 1, py, 1, TP);
    if (Hash(d.Tx, d.Ty, 40) < 0.3) { g.FillStyle = "#9fe3ff"; g.FillRect(px + 7, py + 7, 2, 2); }
  }
}

}
