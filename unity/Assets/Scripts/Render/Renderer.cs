// Отрисовка мира на canvas в два слоя (порт src/render/renderer.js): пол, стены и зоны — в низком разрешении на пиксельной сетке
// (целое число экранных пикселей на пиксель рисунка), а существа, декор, снаряды, эффекты и подписи — прямо на экранном холсте
// в полном разрешении: кадры персонажей запекаются ровно в экранный размер, поэтому они чёткие.
// Здесь — холсты, камера, события, эффекты и кадр целиком; слои мира — Renderer.World.cs, существа и объекты — Renderer.Ents.cs,
// снаряды, частицы, числа, атмосфера и подсказки — Renderer.Fx.cs.
//
// Отличия от JS: размер окна и плотность пикселей берутся из RenderEnv (Vw, Vh, Dpr) — Resize() вызывает платформа при смене размера;
// SA.Input.mousePos() — RenderEnv.MousePos; Date.now() — RenderEnv.NowMs().
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

// Павший враг: клип падения доигрывается, потом тело тает.
public sealed class Corpse { public double X, Y, T, Dur, Life; public Enemy Src; }

public sealed partial class Renderer {
  public readonly Canvas Cv;       // экранный холст (в JS — canvas страницы)
  public readonly Ctx Screen;
  public readonly Canvas Lo;       // весь мир рисуется в низком разрешении на одной пиксельной сетке
  public readonly Ctx G;
  public List<LabelItem> Labels = new List<LabelItem>();
  public RenderCam Cam = new RenderCam { X = 0, Y = 0, Zoom = 2, Shake = 0 };
  public bool WeatherOn = true, ShakeOn = true, FxLow;   // настройки: погода и частицы, тряска, меньше частиц ударов
  public List<FxPart> Fx = new List<FxPart>();        // частицы и вспышки
  public List<DmgNum> Nums = new List<DmgNum>();      // всплывающие числа урона
  public List<AtmoPart> Atmo = new List<AtmoPart>();  // частицы атмосферы этажа (экранные)
  public double Time;
  public World World;
  public double Dpr, Vw, Vh;
  public int Pix;
  public Dictionary<string, Canvas> Vignette = new Dictionary<string, Canvas>();
  public bool Blank;
  public IImage MapImg;
  public List<DecorItem> Decor = new List<DecorItem>();
  public TileTheme Theme;
  public bool Fog;
  public string FxKind;
  public ViewRect View;
  public double FrameDt;
  public double EntScale;
  public List<double[]> FireTiles;
  public double DarkA;
  public Canvas DarkCanvas;
  public QuestGoal QuestGoal;
  // поля, которые читают Anim и WeaponFX (IFxHost), — Renderer.FxHost.cs (часть «рендер 2»)
  // nav.debug в JS (ставится вручную из консоли): сетка проходимости поверх карты
  public static bool NavDebug;

  const double PIXEL = 1;   // мировых единиц на пиксель низкого слоя: пиксель рисунка тайлов (2 ед.) = 2 пикселя слоя
  // Общий свет этажа: один оттенок ложится и на карту, и на персонажей.
  static readonly Dictionary<int, string> GRADE = new Dictionary<int, string> {
    { 1, "rgba(255,170,190,0.22)" }, { 2, "rgba(90,120,220,0.3)" }, { 3, "rgba(90,120,190,0.3)" }, { 4, "rgba(255,110,50,0.3)" }, { 5, "rgba(170,130,255,0.26)" },
  };

  public Renderer(Canvas canvas) {
    Cv = canvas;
    Screen = canvas.GetContext();
    Lo = GfxHost.CreateCanvas();
    G = Lo.GetContext();
    Time = 0;
    World = null;
    Resize();
    // window.addEventListener('resize', …) — Resize() вызывает платформа
  }

  // Сброс кэшей модуля (в браузере — перезагрузка страницы): следы на полу, пятно света тёмной комнаты.
  public static void ResetCaches() { decalCache.Clear(); holeImg = null; }

  public void Resize() {
    double dpr = Math.Min(U.Or(RenderEnv.Dpr, 1), 2);
    Dpr = dpr;
    Vw = RenderEnv.Vw; Vh = RenderEnv.Vh;
    Cv.Width = (int)U.Round(Vw * dpr); Cv.Height = (int)U.Round(Vh * dpr);
    // целое число экранных пикселей на пиксель мира — карта и персонажи получают одинаковый размер пикселя
    double want = U.Clamp(Math.Min(Vh / 520, Vw / 680), 0.8, 3) * dpr * PIXEL;
    Pix = (int)Math.Max(1, U.Round(want));
    Lo.Width = (int)Math.Ceiling((double)Cv.Width / Pix); Lo.Height = (int)Math.Ceiling((double)Cv.Height / Pix);
    Cam.Zoom = Pix / (PIXEL * dpr);
    Vignette = new Dictionary<string, Canvas>(); Blank = false;
  }
  // Затемнение по краям (red — красное при малом здоровье): рисуется один раз на маленький холст и растягивается.
  public Canvas VignetteCanvas(bool red = false) {
    string k = red ? "red" : "dark";
    Canvas cached;
    if (Vignette.TryGetValue(k, out cached)) return cached;
    int W = 160, H = (int)Math.Max(40, U.Round(160 * Vh / Vw)); Canvas c = GfxHost.CreateCanvas();
    c.Width = W; c.Height = H;
    Ctx g = c.GetContext(); Gradient v = g.CreateRadialGradient(W / 2.0, H / 2.0, H * (red ? 0.3 : 0.45), W / 2.0, H / 2.0, H * (red ? 0.8 : 0.95));
    v.AddColorStop(0, red ? "rgba(120,0,0,0)" : "rgba(0,0,0,0)"); v.AddColorStop(1, red ? "rgba(170,0,0,0.5)" : "rgba(0,0,0,0.35)");
    g.FillStyle = v; g.FillRect(0, 0, W, H);
    Vignette[k] = c;
    return c;
  }

  public void SetWorld(World w) {
    World = w;
    Fx.Clear(); Nums.Clear(); Atmo.Clear(); Corpses.Clear();
    LevelDef L = w.Level;
    // память: держим только атласы героев пати и боссов этой сцены, кэш кадров — заново
    var keep = new HashSet<string>();
    foreach (Hero h in w.Heroes) keep.Add(h.Sprite);
    var bossIds = new List<string>();
    if (L != null && L.Boss != null) bossIds.Add(L.Boss.Id);
    if (w.Dungeon != null && w.Dungeon.BossIds != null) bossIds.AddRange(w.Dungeon.BossIds);
    foreach (string id in bossIds) if (w.D.Bosses[id] != null) keep.Add(w.D.Bosses[id].Sprite);
    if (w.Npcs != null) foreach (var n in w.Npcs) if ((n.Sprite ?? "").StartsWith("npc_", StringComparison.Ordinal)) keep.Add(n.Sprite);   // жители хаба (ролик покоя)
    foreach (string s in Anim.FoeSprites(w)) keep.Add(s);   // враги уровня
    if (w.Pet != null) keep.Add("pet_" + w.Pet.Def.File);
    Assets.ReleaseAnims(keep);
    Anim.ClearCache();
    if (w.Nav.Proc != null) {
      // процедурная карта: тайлы и декор рисуются кодом в палитре этажа (лобби — тёплый зал)
      int key = Tiles.KeyOf(w.Nav.Proc.ThemeKey, w.Kind == "hub" ? Tiles.LOBBY : (L != null ? (int)L.Floor : 1));   // город и земли «Пути героя» — своя тема
      Canvas map = Tiles.Build(w.Nav, key);
      MapImg = map;
      string grade;
      if (L != null && GRADE.TryGetValue((int)L.Floor, out grade) && L.Floor == (int)L.Floor && w.Nav.Proc.ThemeKey == null) {
        // общий свет этажа — один раз в картинку карты, а не полноэкранным наложением каждый кадр
        Ctx mg = map.GetContext();
        mg.Save(); mg.GlobalCompositeOperation = "soft-light"; mg.FillStyle = grade; mg.FillRect(0, 0, map.Width, map.Height); mg.Restore();
      }
      Decor = Tiles.Decor(w.Nav, key);
      Theme = Tiles.Theme(key);
      Fog = w.Nav.Proc.Theme != null && w.Nav.Proc.Theme.Fog;
    } else {
      MapImg = Assets.MapImage(w.Nav.Map, L != null ? L.Tint : null);
      Decor = new List<DecorItem>(); Theme = null; Fog = false;
    }
    FxKind = L != null ? L.Fx : w.Nav.Proc != null ? "motes" : "hub";
    Cam.X = w.Player.X; Cam.Y = w.Player.Y;
  }

  // экран ↔ мир
  public double[] ToWorld(double sx, double sy) {
    RenderCam c = Cam;
    return new[] { (sx - Vw / 2) / c.Zoom + c.X, (sy - Vh / 2) / c.Zoom + c.Y };
  }

  // ---------- события мира → эффекты ----------
  public void OnEvent(GameEvent ev) {
    switch (ev.Type) {
      case "dmg":
        if (World != null && World.Profile.Settings.ShowDamage == false && ev.VText == null) return;
        if (Nums.Count >= (FxLow ? 16 : 40)) Nums.RemoveAt(0);   // в толпе — не больше 40 чисел (на «Экономии» 16): обводка текста дорогая
        Nums.Add(new DmgNum { X = ev.X + (U.Random() - 0.5) * 10, Y = ev.Y, V = ev.V, VText = ev.VText, Color = ev.Color, Crit = ev.Crit, Small = ev.Small, T = 0, Tag = ev.Tag });
        break;
      case "shake": Cam.Shake = Math.Max(Cam.Shake, ev.Power); break;
      case "fx": SpawnFx(ev); break;
    }
  }
  void Add(FxPart o) { o.T = 0; Fx.Add(o); }
  public void SpawnFx(GameEvent e) {
    if (e.Kind == "atk" || e.Kind == "hit" || e.Kind == "quake" || e.Kind == "shards" || e.Kind == "starfall") { WeaponFX.Spawn(this, e); return; }
    switch (e.Kind) {
      case "slash": Add(new FxPart { Kind = "slash", X = e.X, Y = e.Y, A = e.A, R = e.R, W = e.W, Color = e.Color, Life = 0.18, Big = e.Big }); break;
      case "slashBig": Add(new FxPart { Kind = "slash", X = e.X, Y = e.Y - 10, A = e.A, R = e.R, W = 2.4, Color = "#ff8a7a", Life = 0.25, Big = true }); break;
      case "thrust": Add(new FxPart { Kind = "thrust", X = e.X, Y = e.Y, A = e.A, Len = e.Len, Life = 0.22 }); break;
      case "nova": Add(new FxPart { Kind = "nova", X = e.X, Y = e.Y, R = e.R, Color = e.Color, Life = e.Small ? 0.25 : 0.45 }); break;
      case "impact": Add(new FxPart { Kind = "nova", X = e.X, Y = e.Y, R = U.Or(e.R, 40), Color = "#ffb199", Life = 0.3 }); Burst(e.X, e.Y, "#c9a27a", 8, 60); break;
      case "roots": break;
      case "portal": Add(new FxPart { Kind = "portal", X = e.X, Y = e.Y, Life = e.Big ? 1.4 : 0.9, Big = e.Big }); break;
      case "death": {
        Burst(e.X, e.Y, e.Color, 18, 110); Add(new FxPart { Kind = "nova", X = e.X, Y = e.Y + 12, R = 34, Color = e.Color, Life = 0.35 });
        Enemy src = e.Src as Enemy;
        if (src != null && src.DecoyOf == null && !string.IsNullOrEmpty(src.Sprite) && !FallDown(src) && !src.IsBoss) Shatter(src);
        break;
      }
      case "poof": Burst(e.X, e.Y, e.Color ?? "#fff", 14, 70); break;
      case "spark": Burst(e.X, e.Y, e.Color, 5, 50); break;
      case "sparkle": Burst(e.X, e.Y, e.Color, 12, 60, true); break;
      case "dust": Burst(e.X, e.Y, "#e8dcc0", 6, 40); break;
      case "heal": Burst(e.X, e.Y, "#6dff8b", 14, 50, true); break;
      case "bolt": Add(new FxPart { Kind = "bolt", X1 = e.X1, Y1 = e.Y1, X2 = e.X2, Y2 = e.Y2, Life = 0.25 }); break;
      case "trail": Add(new FxPart { Kind = "trail", X = e.X, Y = e.Y, A = e.A, Len = e.Len, Color = e.Color, Life = 0.3 }); break;
      case "charge": Add(new FxPart { Kind = "charge", X = e.X, Y = e.Y, Color = e.Color, Life = U.Or(e.T, 0.6) }); break;
      case "lob": Add(new FxPart { Kind = "lob", X1 = e.X1, Y1 = e.Y1, X2 = e.X2, Y2 = e.Y2, Color = e.Color, Life = U.Or(e.T, 0.8) }); break;
    }
  }
  // Враг или босс с клипом падения: тело проигрывает клип, лежит и тает (рисуется в общей сортировке по Y).
  public readonly List<Corpse> Corpses = new List<Corpse>();   // павшие враги
  public bool FallDown(Enemy e) {
    AnimClipDef a = Anim.DownClip(e);
    if (a == null) return false;
    e.Shattered = true;
    double n = Math.Min(a.Frames.Length / a.Fps, e.IsBoss ? 2.4 : 1.15);   // в бою — быстрее ролика
    Corpses.Add(new Corpse { X = e.X, Y = e.Y, T = 0, Dur = n, Life = n + (e.IsBoss ? 1.6 : 0.9), Src = e });
    if (Corpses.Count > 24) Corpses.RemoveAt(0);
    return true;
  }
  // Враг разлетается на куски своего рисунка: куски взлетают, падают на пол и гаснут.
  static readonly double[] PIVOT0 = { 0.5, 0.94 };
  public void Shatter(Enemy e) {
    SpriteFrame fr = Assets.Frame(e.Sprite, e.Dir ?? "down", e.Tint); if (fr == null || fr.Img == null) return;
    e.Shattered = true;
    double H = U.Or(e.H, 40), W = H * fr.W / fr.H; IImage img = fr.Img; double iw = img.Width, ih = img.Height;
    int n = e.Elite ? 4 : 3; double[] pv = fr.Pivot ?? PIVOT0; double cy = e.Y - H * 0.5;
    for (int j = 0; j < n; j++) for (int i = 0; i < n; i++) {
      double px = e.X - W * pv[0] + W * (i + 0.5) / n, py = e.Y - H * pv[1] + H * (j + 0.5) / n;
      double a = Math.Atan2(py - cy, px - e.X) + (U.Random() - 0.5) * 0.7, sp = 50 + U.Random() * 90;
      double life = 0.9 + U.Random() * 0.5, vr = (U.Random() - 0.5) * 12, floor = e.Y - 2 + U.Random() * 8;
      Fx.Add(new FxPart { Kind = "frag", T = 0, Life = life, Img = img, Sx = iw * i / n, Sy = ih * j / n, Sw = iw / n, Sh = ih / n, W = W / n, H = H / n,
        X = px, Y = py, Vx = Math.Cos(a) * sp, Vy = Math.Sin(a) * sp - 100, Rot = 0, Vr = vr, Floor = floor });
    }
  }
  // Город: вода, фонтан, листва, дым — листы кадров поверх карты (sprites.json → townFx, нарезка tools/cut_town24.py).
  void DrawTownFx(Ctx g, NavGrid nav) {
    ViewRect v = View; double t = Time;
    g.ImageSmoothingEnabled = true;
    // ветер: слой листвы и травы выводится клетками со сдвигом вбок — соседние клетки почти в одной фазе, швов не видно
    IImage fol = Assets.Get("assets/town/foliage.webp");
    if (fol != null) {
      const double CW = 120, CH = 10; double kx = fol.Width / nav.PxW, ky = fol.Height / nav.PxH;
      int i0 = (int)Math.Max(0, Math.Floor(v.X0 / CW)), i1 = (int)Math.Min(Math.Ceiling(nav.PxW / CW) - 1, Math.Floor(v.X1 / CW));
      int j0 = (int)Math.Max(0, Math.Floor(v.Y0 / CH)), j1 = (int)Math.Min(Math.Ceiling(nav.PxH / CH) - 1, Math.Floor(v.Y1 / CH));
      for (int j = j0; j <= j1; j++) for (int i = i0; i <= i1; i++) {
        double x = i * CW, y = j * CH, W = Math.Min(CW, nav.PxW - x), H = Math.Min(CH, nav.PxH - y);
        double dx = Math.Sin(t * 1.5 - i * 0.35 - j * 0.16) * 1.1 + Math.Sin(t * 2.7 + j * 0.31) * 0.5;
        g.DrawImage(fol, x * kx, y * ky, W * kx, H * ky, x + dx, y, W, H);
      }
    }
    foreach (TownFx f in World.D.TownFx) {
      double x = f.X * nav.PxW, y = f.Y * nav.PxH, W = f.W * nav.PxW, H = f.H * nav.PxH;
      if (x > v.X1 || x + W < v.X0 || y > v.Y1 || y + H < v.Y0) continue;
      IImage img = Assets.Get(f.Src);
      if (img == null) continue;
      int i = (int)(Math.Floor(t * f.Fps) % f.N), cx = i % f.Cols, cy = i / f.Cols;
      g.DrawImage(img, cx * (f.Fw + 2) + 1, cy * (f.Fh + 2) + 1, f.Fw, f.Fh, x, y, W, H);
    }
    g.ImageSmoothingEnabled = false;
  }
  public void Burst(double x, double y, string color, int n, double speed, bool up = false) {
    for (int i = 0; i < n; i++) {
      double a = U.Random() * U.TAU, s = speed * (0.3 + U.Random() * 0.7);
      double life = 0.4 + U.Random() * 0.4, size = 1.5 + U.Random() * 2;
      Fx.Add(new FxPart { Kind = "p", X = x, Y = y, Vx = Math.Cos(a) * s, Vy = Math.Sin(a) * s - (up ? 40 : 0), Color = color, Life = life, T = 0, Size = size });
    }
  }

  // ---------- кадр ----------
  public static Action<string> Prof;   // замер по частям кадра (Bench); обычно null
  public void Render(double dt) {
    FrameDt = dt;
    World w = World; Ctx g = G; RenderCam c = Cam; Ctx @out = Screen;
    Time += dt;
    // нет мира (заставка) — экран один раз заливается и больше не перерисовывается
    if (w == null) { if (!Blank) { @out.SetTransform(1, 0, 0, 1, 0, 0); @out.FillStyle = "#0b0d14"; @out.FillRect(0, 0, Cv.Width, Cv.Height); Blank = true; } return; }
    Blank = false;
    g.SetTransform(1, 0, 0, 1, 0, 0);
    g.FillStyle = "#0b0d14";
    g.FillRect(0, 0, Lo.Width, Lo.Height);
    // камера с мягким следованием, в пределах карты
    Hero p = w.Player;
    c.X += (p.X - c.X) * Math.Min(1, dt * 8);
    c.Y += (p.Y - 10 - c.Y) * Math.Min(1, dt * 8);
    double halfW = Vw / 2 / c.Zoom, halfH = Vh / 2 / c.Zoom;
    double mw = w.Nav.PxW, mh = w.Nav.PxH;
    c.X = mw > halfW * 2 ? U.Clamp(c.X, halfW, mw - halfW) : mw / 2;
    c.Y = mh > halfH * 2 ? U.Clamp(c.Y, halfH, mh - halfH) : mh / 2;
    c.Shake = !ShakeOn ? 0 : Math.Max(0, c.Shake - dt * 20);   // тряску можно выключить в настройках
    double sx = (U.Random() - 0.5) * c.Shake, sy = (U.Random() - 0.5) * c.Shake;
    // камера привязана к сетке пикселей, иначе при движении карта «дрожит»
    double camX = U.Round((c.X + sx) / PIXEL) * PIXEL, camY = U.Round((c.Y + sy) / PIXEL) * PIXEL;
    double z = c.Zoom * Dpr / Pix;
    double tx = U.Round((Vw / 2 - camX * c.Zoom) * Dpr / Pix), ty = U.Round((Vh / 2 - camY * c.Zoom) * Dpr / Pix);
    g.SetTransform(z, 0, 0, z, tx, ty);
    View = new ViewRect { X0 = c.X - halfW - 40, Y0 = c.Y - halfH - 40, X1 = c.X + halfW + 40, Y1 = c.Y + halfH + 120 };

    // 1) низкий слой: карта, плоский и настенный декор, комнаты, зоны, плитки арены
    g.ImageSmoothingEnabled = false;
    if (MapImg != null) g.DrawImage(MapImg, 0, 0, w.Nav.PxW, w.Nav.PxH);
    if (Prof != null) Prof("н.карта");
    if (w.Nav.Proc == null && w.Nav.Map == "hub") DrawTownFx(g, w.Nav);
    if (NavDebug) DrawNavDebug(g, w.Nav);
    foreach (DecorItem d in Decor) if ((d.Flat || d.Wall) && InView(View, d.X, d.Y)) Tiles.DrawDecor(g, d, Time);
    if (Prof != null) Prof("н.декор");
    DrawDecals(g, w);
    if (Prof != null) Prof("н.пятна");
    DrawSurfaces(g, w);
    DrawTraps(g, w);
    if (Prof != null) Prof("н.поверхности");
    // нераскрытые тайные комнаты и проходы к ним — пустота, как за краем карты
    if (w.Nav.Proc != null && w.Nav.Proc.Secrets != null) foreach (ProcSecret s in w.Nav.Proc.Secrets) {
      if (w.Revealed != null && w.Revealed[s.Room]) continue;
      double T = w.Nav.Proc.T; int[] cv = s.Cover;
      g.FillStyle = (Theme != null ? Theme.Void : null) ?? "#07070f";
      g.FillRect(cv[0] * T, cv[1] * T, (cv[2] - cv[0] + 1) * T, (cv[3] - cv[1] + 1) * T);
    }
    DrawRooms(g, w);
    if (Prof != null) Prof("н.комнаты");
    DrawHazards(g, w);
    if (Prof != null) Prof("н.зоны");
    if (w.Arena != null) RenderExtras.DrawArenaFloor(g, w, Time, this);   // плитки механизмов арены — под существами
    if (w.Dungeon != null && w.Dungeon.Fog != null) DrawDungeonFog(g, w);
    @out.SetTransform(1, 0, 0, 1, 0, 0);
    @out.ImageSmoothingEnabled = false;
    @out.DrawImage(Lo, 0, 0, Lo.Width * Pix, Lo.Height * Pix);
    if (Prof != null) Prof("низ");

    // 2) экранный слой в полном разрешении: целое число пикселей экрана на мировую единицу
    double zs = c.Zoom * Dpr;
    EntScale = zs;
    Action wt = () => @out.SetTransform(zs, 0, 0, zs, tx * Pix, ty * Pix);
    wt();
    DrawLoot(@out, w);
    DrawEntities(@out, w);
    if (Prof != null) Prof("существа");
    DrawQuestGuide(@out, w);
    DrawProjectiles(@out, w);
    DrawFx(@out, dt);
    DrawDarkness(@out, w, camX, camY, dt);
    if (Prof != null) Prof("эффекты");

    // 3) атмосфера — в экранных координатах
    @out.SetTransform(Dpr, 0, 0, Dpr, 0, 0);
    if (WeatherOn) DrawAtmosphere(@out, dt);   // погоду и частицы можно выключить в настройках
    if (Fog) DrawFog(@out);
    if (WeatherOn) RenderExtras.DrawWeather(@out, w, Vw, Vh, Time, c.Zoom, new[] { (p.X - camX) * c.Zoom + Vw / 2, (p.Y - 20 - camY) * c.Zoom + Vh / 2 });
    RenderExtras.DrawSeason(@out, w, Vw, Vh, Time);
    @out.ImageSmoothingEnabled = true;
    @out.DrawImage(VignetteCanvas(), 0, 0, Vw, Vh);
    if (p.HurtT > 0) { @out.FillStyle = "rgba(255,40,40," + Js.Str(p.HurtT * 0.6) + ")"; @out.FillRect(0, 0, Vw, Vh); }
    if (p.Hp > 0 && p.Hp < p.MaxHp * 0.25 && w.Kind == "dungeon") {
      @out.Save(); @out.GlobalAlpha = 0.55 + Math.Sin(Time * 6) * 0.3;
      @out.DrawImage(VignetteCanvas(true), 0, 0, Vw, Vh); @out.Restore();
    }
    if (Prof != null) Prof("атмосфера");
    // 4) подписи и числа — поверх, крупным шрифтом в пикселях экрана
    wt();
    foreach (LabelItem l in Labels) DrawLabel(@out, l);
    Labels.Clear();
    DrawNums(@out, dt);
    DrawGoalEdge(@out, camX, camY);
    DrawAim(@out, w);
    @out.SetTransform(1, 0, 0, 1, 0, 0);
  }
  // Размер текста в мировых единицах, чтобы на экране было px пикселей CSS (с учётом настройки «Размер текста»).
  public double FontPx(double px) {
    double fs = World != null ? SettingNum(World.Profile, "textScale") : 0;
    if (!U.Truthy(fs)) fs = 1.15;   // по умолчанию — «L»
    return px * fs / Cam.Zoom;
  }
  // Настройки интерфейса (textScale, saver…) лежат в SettingsData.Extra: ядру они не нужны.
  static double SettingNum(ProfileData p, string key) {
    JObject x = p != null && p.Settings != null ? p.Settings.Extra : null;
    JToken t = x != null ? x[key] : null;
    if (t == null) return 0;
    if (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) return (double)t;
    if (t.Type == JTokenType.Boolean) return (bool)t ? 1 : 0;
    return 0;
  }

  static bool InView(ViewRect v, double x, double y) { return x > v.X0 && x < v.X1 && y > v.Y0 && y < v.Y1; }
  // '#rrggbb' → 'r,g,b' (как parseInt: берутся ведущие шестнадцатеричные цифры)
  static string HexRgb(string h) {
    if (string.IsNullOrEmpty(h) || h[0] != '#' || h.Length < 7) return "255,255,255";
    string s = h.Substring(1, 6); long n = 0; int k = 0;
    for (; k < s.Length; k++) { int d = Uri.IsHexDigit(s[k]) ? Convert.ToInt32(s[k].ToString(), 16) : -1; if (d < 0) break; n = n * 16 + d; }
    if (k == 0) n = 0;   // parseInt → NaN, (NaN >> 16) & 255 = 0
    return ((n >> 16) & 255) + "," + ((n >> 8) & 255) + "," + (n & 255);
  }

  public void DrawNavDebug(Ctx g, NavGrid nav) {
    g.Save(); g.GlobalAlpha = 0.35;
    for (int y = 0; y < nav.H; y++) for (int x = 0; x < nav.W; x++) {
      int i = y * nav.W + x;
      if (nav.Walk[i] == 0) { g.FillStyle = "#000"; g.FillRect(x * nav.Cell, y * nav.Cell, nav.Cell, nav.Cell); }
      else if (nav.Clr[i] < World.PLAYER_R) { g.FillStyle = "#ffcc00"; g.FillRect(x * nav.Cell, y * nav.Cell, nav.Cell, nav.Cell); }
    }
    g.Restore();
  }
}

}
