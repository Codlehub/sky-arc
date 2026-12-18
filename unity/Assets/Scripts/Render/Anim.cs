// Анимация персонажей: кадры из атласов, а где клипа нет — целый спрайт с покачиванием (спрайт никогда не разрезается).
// Кувырок, прыжок, взмах оружием, выстрел из лука/посоха, падение.
// Оружие героя рисуется в руке и соответствует экипированному (иконка предмета, лук — отдельно).
// Порт src/render/anim.js (SA.Anim). Надетая броня и шлем — Anim.Dress.cs.
//
// В JS draw(r, g, e, o) принимает любой объект с полями существа (героя, врага, босса, его иллюзии, объект-литерал
// рендерера) и кладёт на него своё состояние (e._anim — проигрываемый клип, e._step — шаг для пыли).
// Здесь Draw принимает Body (Hero, Enemy, Npc, Decoy): поля копируются в общий вид Subj, а состояние живёт
// в таблице рядом с объектом (ConditionalWeakTable).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

// o из renderer.drawCreature: ghost — иллюзия (без тени), noShadow — всадник, player — свой герой, npc — житель.
// Alpha — поле alpha объекта-литерала (иллюзия-лис: 0.55); NaN — берётся у самой сущности (у врага — Enemy.Alpha, иначе 1).
public sealed partial class AnimOpts { public bool Ghost, NoShadow, Player, Npc; public double Alpha = double.NaN; }

public sealed partial class AnimCacheInfo { public int Frames; public double Mb; }

// Состояние анимации, которое JS хранит на самой сущности.
internal sealed class AnimMemo {
  public ClipState Anim;          // e._anim
  public bool HasStep; public double Step;   // e._step (HasStep = false — undefined)
}
internal sealed class OneShot { public string Name; public double T0, Dur, From; public bool Heavy; }
internal sealed class ClipState {
  public double DownAt; public bool Casting, Charging; public int Seq, AtkI, Hl;
  public OneShot One;
  public double HitT;   // враг: время начала удара
}
internal sealed class ClipPick { public AnimClipDef Clip; public double I; public string Name; public bool One, Heavy; public double Charging; }
internal sealed class Pose { public double A, Lunge, Pull, Glow; public string Cls; public bool Hidden; }

// Поля существа, которые читает draw (общий вид героя, врага и объекта-литерала).
internal sealed class Subj {
  public string Kind, Sprite, Dir, Tint, State, Ai, Skin, Filter, CastKind;
  public bool Dead, Shattered, IsBoss, IsDecoy, Down, Moving, Companion, Dashing;
  public WeaponStats Weapon; public HeroDef Hero; public GearVisual GearVis;
  public double Face, Alpha = 1, SpawnT, DeathT, JumpDur, JumpT, X, Y, R, H, ReviveT;
  public bool HasFace;
  public DashState Dash; public AtkState Atk;
  public double Swing, SwingDur, SwingA, SwingDir, Shot, ChargeT, CastT;
  public double WindT, WindD, StrikeT, AtkA, Hurt, Stun, WalkT, VulnTime, GuardTime, Speed = double.NaN;
  public int AtkSeq, HistoryLen; public double SinceSig = double.NaN, Busy;
  public AnimMemo M;
}

public static partial class Assets {
  // SA.DATA для рендера: данные, с которыми вызван Init / Preload
  public static GameData Data { get { return D; } }
}

public sealed partial class AnimDef {
  internal List<string> AtkList;   // an.def._atk: клипы атак по алфавиту
}

public static partial class Anim {
  static GameData D { get { return Assets.Data; } }
  const double OUTLINE = 1; // толщина контура в мировых px (на экране — 2–3 пикселя)
  static readonly int[][] RIM = { new[] { -1, 0 }, new[] { 1, 0 }, new[] { 0, -1 }, new[] { 0, 1 } };   // сдвиги каймы вспышки замаха

  // Контур: тёмный силуэт в четыре стороны, поверх — сам кадр. Единый приём для всех персонажей.
  // Кадр с контуром один раз рисуется в маленький холст ровно того размера, в каком он виден на экране,
  // и дальше выводится одним drawImage. Кэш ограничен по памяти и сбрасывается при смене сцены.
  const double CACHE_LIMIT = 48e6;   // байт пикселей (≈ 48 МБ)
  sealed class Baked { public Canvas C; public int Px, Pt; }   // c._px, c._pt — запас холста брони
  // Map с порядком вставки: недавно использованный — в конец, вытесняется первый
  static Dictionary<string, LinkedListNode<KeyValuePair<string, Baked>>> cache = new Dictionary<string, LinkedListNode<KeyValuePair<string, Baked>>>();
  static LinkedList<KeyValuePair<string, Baked>> order = new LinkedList<KeyValuePair<string, Baked>>();
  static double cacheBytes = 0, zNow = 1;
  // CSS-фильтр кадра (вспышка удара, скин, оттенок жителя): применяется один раз при запекании, а не каждый кадр
  static string curFilter = "";
  // Надетая броня героя (собирается в draw): дорисовывается в кадр при запекании, входит в ключ кэша
  static Dress curDress = null;
  static Canvas Mk(int w, int h) { return GfxHost.CreateCanvas(w, h); }
  // Контур без запекания: силуэт четырьмя сдвинутыми копиями и кадр поверх — прямо на экран, без своих холстов.
  // На телефоне так быстрее: не создаются текстуры и не переключается цель рисования посреди кадра.
  // Включает платформа Unity; в тестах паритета (как в веб-версии) — запекание.
  public static bool Direct;
  const string SILHOUETTE = "sa-solid(#1a1228)";
  // Ореол вспышки замаха: светлое пятно ступенями — рисуется один раз, дальше только растягивается под врага.
  static Canvas glowImg = null;
  static Canvas WindGlow() {
    if (glowImg != null) return glowImg;
    glowImg = Mk(32, 32); Ctx q = glowImg.GetContext();
    q.FillStyle = "rgba(255,244,214,0.16)";
    for (int r = 16; r >= 4; r -= 2) { q.BeginPath(); q.Arc(16, 16, r, 0, Math.PI * 2); q.Fill(); }
    return glowImg;
  }
  sealed class ImgId { public int V; }
  static ConditionalWeakTable<object, ImgId> imgIds = new ConditionalWeakTable<object, ImgId>(); static int nextImgId = 1;
  static int IdOf(IImage img) { ImgId id; if (!imgIds.TryGetValue(img, out id)) { id = new ImgId { V = nextImgId++ }; imgIds.Add(img, id); } return id.V; }
  static readonly int[][] Offs = { new[] { -1, 0 }, new[] { 1, 0 }, new[] { 0, -1 }, new[] { 0, 1 } };

  public static int BakeCount;   // сколько кадров запечено (замер скорости)
  static Baked BakeFrame(IImage img, double sx, double sy, double sw, double sh, int W, int H, int o, string filter, Dress dress) {
    BakeCount++;
    if (dress != null) return BakeDressed(img, sx, sy, sw, sh, W, H, o, filter, dress);
    Canvas c = GfxHost.CreateCanvas(); c.Width = W + o * 2; c.Height = H + o * 2;
    Ctx g = c.GetContext();
    g.ImageSmoothingEnabled = true; g.ImageSmoothingQuality = "high";
    g.DrawImage(img, sx, sy, sw, sh, o, o, W, H);
    // силуэт той же формы — тёмная копия кадра
    Canvas s = GfxHost.CreateCanvas(); s.Width = c.Width; s.Height = c.Height;
    Ctx sg = s.GetContext();
    sg.DrawImage(c, 0, 0); sg.GlobalCompositeOperation = "source-in"; sg.FillStyle = "#1a1228"; sg.FillRect(0, 0, s.Width, s.Height);
    g.ClearRect(0, 0, c.Width, c.Height);
    foreach (int[] d in Offs) g.DrawImage(s, d[0] * o, d[1] * o);
    if (!string.IsNullOrEmpty(filter)) g.Filter = filter;
    g.DrawImage(img, sx, sy, sw, sh, o, o, W, H);
    g.Filter = "none";
    return new Baked { C = c };
  }
  // Кадр героя в надетой броне: кадр → доспех и шлем (DressFrame) → контур по новому силуэту → фильтр.
  static Baked BakeDressed(IImage img, double sx, double sy, double sw, double sh, int W, int H, int o, string filter, Dress dress) {
    int px = (int)U.Round(W * 0.25), pt = (int)U.Round(H * 0.3);   // запас: шлемы, рога, гребни и нимбы выше кадра
    Canvas D_ = Mk(W + o * 2 + px * 2, H + o * 2 + pt); Ctx dg = D_.GetContext();
    dg.ImageSmoothingEnabled = true; dg.ImageSmoothingQuality = "high";
    dg.DrawImage(img, sx, sy, sw, sh, o + px, o + pt, W, H);
    DressFrame(D_, W, H, o, dress, px, pt);
    Canvas c = Mk(D_.Width, D_.Height); Ctx g = c.GetContext();
    Canvas s = Mk(D_.Width, D_.Height); Ctx sg = s.GetContext();
    sg.DrawImage(D_, 0, 0); sg.GlobalCompositeOperation = "source-in"; sg.FillStyle = "#1a1228"; sg.FillRect(0, 0, s.Width, s.Height);
    foreach (int[] d in Offs) g.DrawImage(s, d[0] * o, d[1] * o);
    if (!string.IsNullOrEmpty(filter)) g.Filter = filter;
    g.DrawImage(D_, 0, 0);
    g.Filter = "none";
    return new Baked { C = c, Px = px, Pt = pt };
  }
  static string K(double v) { return Js.Str(v == 0 ? 0 : v); }
  static void Outlined(Ctx g, IImage img, double sx, double sy, double sw, double sh, double dx, double dy, double dw, double dh) {
    double z = zNow, Wd = U.Round(dw * z), Hd = U.Round(dh * z); int o = (int)Math.Max(1, U.Round(OUTLINE * z));
    // неверный размер кадра (NaN, ноль, огромный) — пропустить кадр, а не уронить игровой цикл
    if (!(Wd >= 1 && Hd >= 1 && Wd <= 4096 && Hd <= 4096 && sw > 0 && sh > 0)) return;
    int W = (int)Wd, H = (int)Hd;
    string f = curFilter; Dress d = curDress != null && curDress.F != null ? curDress : null;
    if (Direct && d == null && g.GlobalAlpha >= 1 && g.GlobalCompositeOperation == "source-over") {
      double X = U.Round(dx * z) / z, Y = U.Round(dy * z) / z, Wz = W / z, Hz = H / z, oz = o / z;
      g.Save(); g.ImageSmoothingEnabled = true; g.Filter = SILHOUETTE;
      foreach (int[] s in Offs) g.DrawImage(img, sx, sy, sw, sh, X + s[0] * oz, Y + s[1] * oz, Wz, Hz);
      g.Filter = string.IsNullOrEmpty(f) ? "none" : f;
      g.DrawImage(img, sx, sy, sw, sh, X, Y, Wz, Hz);
      g.Restore();
      return;
    }
    string key = IdOf(img) + ":" + K(sx) + "," + K(sy) + "," + K(sw) + "," + K(sh) + ":" + W + "x" + H + (!string.IsNullOrEmpty(f) ? "|" + f : "");
    if (d != null) {
      var parts = new string[d.F.Length];
      for (int i = 0; i < parts.Length; i++) parts[i] = K(U.Round(d.F[i] * 400));
      key += "|" + d.Key + ":" + string.Join(",", parts);
    }
    Baked c;
    LinkedListNode<KeyValuePair<string, Baked>> node;
    if (cache.TryGetValue(key, out node)) { c = node.Value.Value; order.Remove(node); order.AddLast(node); }   // недавно использованный — в конец очереди
    else {
      c = BakeFrame(img, sx, sy, sw, sh, W, H, o, f, d);
      cache[key] = order.AddLast(new KeyValuePair<string, Baked>(key, c)); cacheBytes += (double)c.C.Width * c.C.Height * 4;
      while (cacheBytes > CACHE_LIMIT && cache.Count > 1) {
        var first = order.First; order.RemoveFirst(); cache.Remove(first.Value.Key);
        cacheBytes -= (double)first.Value.Value.C.Width * first.Value.Value.C.Height * 4;
      }
    }
    // кадр запечён ровно в экранный размер — выводим на целые пиксели экрана, без пересэмплирования
    g.DrawImage(c.C, U.Round(dx * z - o - c.Px) / z, U.Round(dy * z - o - c.Pt) / z, c.C.Width / z, c.C.Height / z);
  }
  static double Snap(double v) { return U.Round(v * zNow) / zNow; }
  static double tNow = 0;   // время кадра (колыхание плащей)
  public static void ClearCache() {
    cache = new Dictionary<string, LinkedListNode<KeyValuePair<string, Baked>>>();
    order = new LinkedList<KeyValuePair<string, Baked>>();
    cacheBytes = 0;
  }
  public static AnimCacheInfo CacheInfo() { return new AnimCacheInfo { Frames = cache.Count, Mb = U.Round(cacheBytes / 1e6) }; }
  static void OutlinedWhole(Ctx g, IImage img, double dx, double dy, double dw, double dh) {
    if (curDress != null) curDress.F = curDress.Sf;   // целый спрайт: точки головы и плеч — прямо из его разметки
    Outlined(g, img, 0, 0, img.Width, img.Height, dx, dy, dw, dh);
  }

  // Длина оружия в руке (мировые px) и положение кисти относительно ступней.
  static readonly Dictionary<string, double> WSIZE = new Dictionary<string, double> {
    { "sword", 34 }, { "dagger", 22 }, { "mace", 30 }, { "spear", 50 }, { "hammer", 36 }, { "staff", 44 }, { "wand", 28 }, { "bow", 30 }, { "axe", 36 }, { "scythe", 50 },
    { "katana", 38 }, { "fists", 18 }, { "whip", 30 }, { "crossbow", 32 }, { "chakram", 22 }, { "tome", 22 },
  };
  static double WSize(string cls) { double v; return cls != null && WSIZE.TryGetValue(cls, out v) ? v : 30; }
  static readonly Dictionary<string, double[]> HAND = new Dictionary<string, double[]> {
    { "down", new[] { 10, -0.42 } }, { "up", new[] { -9, -0.42 } }, { "right", new[] { 5, -0.42 } }, { "left", new[] { -5, -0.42 } },
  };
  static double[] Hand(string dir) { double[] v; return dir != null && HAND.TryGetValue(dir, out v) ? v : HAND["down"]; }
  static double Ease(double k) { return 1 - Math.Pow(1 - k, 3); }

  // Ходьба без своего клипа: два подскока на шаг, приседание в момент касания земли, наклон вперёд по ходу
  // (вид сбоку) или лёгкое покачивание (спереди/сзади). lean — куда наклоняться (+1 вправо, −1 влево).
  // gear(phase) — накидка за спиной героя: рисуется в той же системе координат, что и тело (качается вместе с ним).
  // sway — шаг врага (у них один кадр на направление): корпус переваливается с ноги на ногу — смещается вбок
  // (вид спереди/сзади) или раскачивается вперёд-назад вокруг наклона (вид сбоку); 0 — прежняя походка героя.
  static double DrawBody(Ctx g, IImage img, double W, double H, double[] pv, double phase, double amp, bool side, double lean, Action<string> gear, double sway) {
    double s = Math.Sin(phase), c = Math.Abs(s);
    double bob = -c * 3.4 * amp, land = Math.Pow(1 - c, 4);
    g.Save();
    g.Translate(sway != 0 && !side ? Snap(s * sway) : 0, Snap(bob));
    g.Rotate(side ? lean * 0.08 * amp + (sway != 0 ? s * 0.04 * amp : 0) : s * (sway != 0 ? 0.055 : 0.03) * amp);
    g.Scale(1 + land * 0.05 * amp, 1 - land * 0.07 * amp);
    if (gear != null) gear("back");
    OutlinedWhole(g, img, -W * pv[0], -H * pv[1], W, H);
    g.Restore();
    return bob;
  }

  static Pose WeaponPose(Subj e) {
    WeaponStats w = e.Weapon; if (w == null) return null;
    string cls = w.ClsId; bool ranged = w.Cls.Kind == "ranged";
    bool right = Math.Cos(e.Face) >= 0;
    double a = 0, lunge = 0, pull = 0, glow = 0; bool hidden = false;
    double T = D.Sys.ChargeTime;
    if (e.ChargeT > 0 && e.Atk == null) {
      // заряд: оружие отведено назад и дрожит, свечение растёт
      double f = Math.Min(1, e.ChargeT / T), jit = (U.Random() - 0.5) * 0.12 * f;
      if (ranged) { a = e.Face + jit; pull = cls == "bow" ? f : 0; glow = f; lunge = -2 * f; }
      else { a = e.Face + (right ? -1 : 1) * (2.2 + 0.4 * f) + jit; glow = f; lunge = -3 * f; }
      return new Pose { A = a, Lunge = lunge, Pull = pull, Glow = glow, Cls = cls, Hidden = hidden };
    }
    if (e.Atk != null && !ranged) {
      double k = Ease(Math.Min(1, e.Atk.T / e.Atk.Dur)), A = e.Atk.A, d = U.Or(e.Atk.Dir, 1);
      switch (e.Atk.Kind) {
        case "spin": a = A + d * U.TAU * k; break;
        case "heavy": case "overhead": case "smash": a = A - d * 2.2 + d * 2.6 * k; lunge = k > 0.7 ? 5 : 0; break;
        case "stab": case "thrust": case "longstab": a = A; lunge = Math.Sin(k * Math.PI) * (e.Atk.Kind == "longstab" ? 22 : 14); break;
        case "javelin": case "throw": a = A - d * 1.4 + d * 2.2 * k; hidden = k > 0.35 && k < 0.92; break;
        case "flurry": a = A + d * (-1 + 2 * ((k * 2) % 1)); lunge = 4; break;
        case "wave": a = A + d * (-1.9 + 3.2 * k); glow = 1 - k; break;
        case "ground": a = A - d * 2.4 + d * 2.4 * k; lunge = k > 0.8 ? 3 : 0; break;
        default: a = A + d * (-1.4 + 2.8 * k); break;
      }
      return new Pose { A = a, Lunge = lunge, Pull = pull, Glow = glow, Cls = cls, Hidden = hidden };
    }
    if (e.Swing > 0 && !ranged) {
      double k = Ease(1 - e.Swing / U.Or(e.SwingDur, 0.24));
      if (cls == "spear") { a = e.SwingA; lunge = Math.Sin(k * Math.PI) * 14; }
      else a = e.SwingA + U.Or(e.SwingDir, 1) * (-1.4 + 2.8 * k);
    } else if (e.Shot > 0 && ranged) {
      a = e.SwingA;
      double k = 1 - e.Shot / 0.28;
      if (cls == "bow") pull = k < 0.55 ? k / 0.55 : 0; else glow = 1 - k;
      lunge = k > 0.55 ? -2 : 0;
      if (e.Atk != null && e.Atk.Kind == "burst") { double q = (e.Atk.T % 0.11) / 0.11; lunge = -3 * (1 - q); pull = 0.4; }
      if (e.Atk != null && e.Atk.Kind == "pierce") { lunge = -5 * (1 - k); glow = 1 - k; }
    } else if (e.Swing > 0 && ranged) { a = e.SwingA; glow = 0.6; }
    else {
      // покой: оружие опущено, смотрит в сторону взгляда
      if (e.Dir == "up") a = -Math.PI / 2 + 0.5;
      else if (e.Dir == "down") a = Math.PI / 2 - 0.9;
      else a = right ? 0.95 : Math.PI - 0.95;
      if (ranged && cls != "bow") a = e.Dir == "up" ? -Math.PI / 2 + 0.3 : right ? -0.5 : Math.PI + 0.5;
      if (cls == "bow") a = right ? 0.25 : Math.PI - 0.25;
    }
    return new Pose { A = a, Lunge = lunge, Pull = pull, Glow = glow, Cls = cls, Hidden = hidden };
  }

  static string ElColor(string el) { ElementDef ed = el != null ? D.Elements[el] : null; return ed != null && !string.IsNullOrEmpty(ed.Color) ? ed.Color : "#fff"; }
  static void DrawWeapon(Ctx g, Subj e, Pose pose, double H, double bob) {
    if (pose.Hidden) return;   // оружие в полёте (метание)
    double[] hand = Hand(e.Dir);
    double hx = hand[0], hy = hand[1] * H + bob;
    double len = WSize(pose.Cls);
    string col = ElColor(e.Weapon.El);
    g.Save();
    g.Translate(hx + Math.Cos(pose.A) * pose.Lunge, hy + Math.Sin(pose.A) * pose.Lunge);
    g.Rotate(pose.A);
    if (pose.Cls == "bow") {
      // лук перпендикулярно направлению; тетива оттягивается при натяжении
      double R = len * 0.55, pull = pose.Pull * 9;
      g.StrokeStyle = "#8a5a2b"; g.LineWidth = 2.6; g.LineCap = "round";
      g.BeginPath(); g.Arc(-R * 0.35, 0, R, -1.15, 1.15); g.Stroke();
      double tx = -R * 0.35 + Math.Cos(1.15) * R, ty = Math.Sin(1.15) * R;
      g.StrokeStyle = "#f0e6d0"; g.LineWidth = 0.8;
      g.BeginPath(); g.MoveTo(tx, -ty); g.LineTo(tx - pull, 0); g.LineTo(tx, ty); g.Stroke();
      if (pose.Pull > 0.05) { g.StrokeStyle = col; g.LineWidth = 1.4; g.BeginPath(); g.MoveTo(tx - pull, 0); g.LineTo(tx - pull + 18, 0); g.Stroke(); }
    } else {
      IImage img = UiIcons.IconFor(e.Weapon.Id);
      g.Rotate(Math.PI / 4); // иконки нарисованы клинком вверх-вправо, рукоять внизу-слева
      g.ImageSmoothingEnabled = true;
      if (img != null) g.DrawImage(img, -len * 0.18, -len * 0.82, len, len);
      if (pose.Glow > 0) {
        g.GlobalCompositeOperation = "lighter";
        g.FillStyle = col; g.GlobalAlpha = pose.Glow;
        g.BeginPath(); g.Arc(len * 0.62, -len * 0.62, 6 + pose.Glow * 5, 0, U.TAU); g.Fill();
      }
    }
    g.Restore();
  }

  // ─── Покадровые клипы из видео (data/anims.json → Assets.Anims) ───────────
  // Клип выбирается по состоянию сущности; если у персонажа нет нужного клипа — null,
  // и рисуется старая процедурная анимация. Состояние проигрывания живёт в e._anim (AnimMemo.Anim).
  static List<string> AttacksOf(AnimRef an) {
    if (an.Def.AtkList != null) return an.Def.AtkList;
    var l = new List<string>();
    foreach (string k in an.Def.Clips.Keys) if (k.IndexOf("attack", StringComparison.Ordinal) == 0) l.Add(k);
    l.Sort(string.CompareOrdinal);
    return an.Def.AtkList = l;
  }
  static string DirKey(Subj e) { return e.Dir == "up" ? "up" : e.Dir == "left" || e.Dir == "right" ? "side" : "down"; }

  static void PlayOnce(ClipState S, string name, double t, double dur) { S.One = new OneShot { Name = name, T0 = t, Dur = Math.Max(0.05, dur) }; }
  static readonly HashSet<string> HEAVY = new HashSet<string> { "spin", "heavy", "longstab", "wave", "ground", "overhead", "javelin", "pierce", "orb" };
  static readonly Dictionary<string, double> FAST = new Dictionary<string, double> { { "flurry", 0.7 }, { "flick", 0.8 }, { "stab", 0.85 }, { "thrust", 0.9 } };
  static bool IsHeavy(string kind) { return kind != null && HEAVY.Contains(kind); }
  static double Mod(double i, int n) { return ((i % n) + n) % n; }

  // Клип героя: кувырок/падение отдаются старому коду (кроме 'down'), атака и каст — одноразовые.
  static ClipPick PickHero(Subj e, AnimRef an, double t) {
    ClipState S = e.M.Anim ?? (e.M.Anim = new ClipState());
    OMap<AnimClipDef> clips = an.Def.Clips;
    if (e.Down) {
      if (clips["down"] == null) return null;
      if (S.DownAt == 0 || double.IsNaN(S.DownAt)) S.DownAt = t;
      AnimClipDef c = clips["down"];
      return new ClipPick { Clip = c, I = Math.Min(c.Frames.Length - 1, Math.Floor((t - S.DownAt) * c.Fps)), Name = "down" };
    }
    S.DownAt = 0;
    if (e.Dash != null && e.Dash.Roll && !e.Dash.Flick) return null;     // кувырок — старый поворот спрайта
    // одноразовые: каст навыка/ульты (e.castT>0, e.castKind='skill'|'ult'), атака
    if (!string.IsNullOrEmpty(e.CastKind) && e.CastT > 0 && !S.Casting) {
      S.Casting = true;
      if (clips[e.CastKind] != null) {
        AnimClipDef c = clips[e.CastKind]; double nat = c.Frames.Length / c.Fps;
        PlayOnce(S, e.CastKind, t, nat);   // e.castDur || nat: поля castDur нет ни у кого
      }
    }
    if (!(e.CastT > 0)) S.Casting = false;
    // новая атака: лёгкие чередуют клипы и играют быстрее, тяжёлые/заряженные — последний клип и медленнее
    if (e.AtkSeq != S.Seq) {
      S.Seq = e.AtkSeq;
      List<string> list = AttacksOf(an);
      if (e.Atk != null && list.Count > 0 && !(S.One != null && (S.One.Name == "skill" || S.One.Name == "ult"))) {
        bool heavy = IsHeavy(e.Atk.Kind);
        string name;
        if (heavy) name = list[list.Count - 1];
        else { S.AtkI = S.AtkI + 1; name = list[S.AtkI % Math.Min(2, list.Count)]; }
        AnimClipDef c = clips[name]; double nat = c.Frames.Length / c.Fps;
        double fk; if (e.Atk.Kind == null || !FAST.TryGetValue(e.Atk.Kind, out fk)) fk = 1;
        double dur = heavy ? Math.Max(nat * 0.85, e.Atk.Dur + 0.16) : Math.Min(nat, Math.Max(0.18, (e.Atk.Dur + 0.1) * fk));
        PlayOnce(S, name, t, dur);
        S.One.From = S.Charging ? 0.3 : 0;   // заряженный удар продолжается с кадра замаха
        S.One.Heavy = heavy;
      }
      S.Charging = false;
    }
    if (S.One != null) {
      AnimClipDef c = clips[S.One.Name]; double k = (t - S.One.T0) / S.One.Dur;
      if (c != null && k < 1) {
        double from = S.One.From;
        double i = Math.Min(c.Frames.Length - 1, Math.Floor((from + k * (1 - from)) * c.Frames.Length));
        return new ClipPick { Clip = c, I = i, Name = S.One.Name, One = true, Heavy = S.One.Heavy };
      }
      S.One = null;
    }
    // заряд: замирает на кадре замаха тяжёлого клипа
    if (e.ChargeT > 0) {
      List<string> list = AttacksOf(an);
      if (list.Count > 0) {
        AnimClipDef c = clips[list[list.Count - 1]]; double f = Math.Min(1, e.ChargeT / D.Sys.ChargeTime);
        S.Charging = true;
        return new ClipPick { Clip = c, I = Math.Min(c.Frames.Length - 1, Math.Floor(c.Frames.Length * (0.08 + 0.22 * f))), Name = "charge", Charging = f };
      }
    }
    // ходьба / покой по направлению; нет клипа — процедурная анимация (old-style)
    bool moving = e.Moving || (e.Dash != null && !e.Dash.Roll);
    string nm = (moving ? "walk_" : "idle_") + DirKey(e);
    AnimClipDef cc = clips[nm];
    if (cc == null) return null;
    double ii = moving ? Math.Floor(e.WalkT * cc.Fps) : Math.Floor(t * cc.Fps);
    return new ClipPick { Clip = cc, I = Mod(ii, cc.Frames.Length), Name = nm };
  }

  // Клип босса: атака определяется по новому паттерну в e.history (фирменная → 'cast').
  static ClipPick PickBoss(Subj e, AnimRef an, double t) {
    ClipState S = e.M.Anim ?? (e.M.Anim = new ClipState { Hl = 0 });
    OMap<AnimClipDef> clips = an.Def.Clips;
    int hl = e.HistoryLen;
    if (hl != S.Hl) {
      S.Hl = hl;
      if (hl > 0) {
        List<string> list = AttacksOf(an); bool sig = e.SinceSig == 0 && clips["cast"] != null;
        S.AtkI = S.AtkI + 1;
        string name = sig ? "cast" : (list.Count > 0 ? list[S.AtkI % list.Count] : null);
        if (name != null) {
          AnimClipDef c = clips[name]; double nat = c.Frames.Length / c.Fps;
          PlayOnce(S, name, t, Math.Min(nat * 1.4, Math.Max(nat, Math.Min(U.Or(e.Busy, nat), nat * 1.4))));
        }
      }
    }
    if (S.One != null) {
      AnimClipDef c = clips[S.One.Name]; double k = (t - S.One.T0) / S.One.Dur;
      if (c != null && k < 1) {
        double i = Math.Min(c.Frames.Length - 1, Math.Floor(k * c.Frames.Length));
        return new ClipPick { Clip = c, I = i, Name = S.One.Name, One = true };
      }
      S.One = null;
    }
    bool moving = e.Moving || e.Dashing;
    AnimClipDef cw = moving ? clips["walk"] : null;
    AnimClipDef cc = cw ?? clips["idle"];
    if (cc == null) return null;
    double raw = moving && clips["walk"] != null ? e.WalkT * cc.Fps : t * cc.Fps;
    return new ClipPick { Clip = cc, I = Mod(Math.Floor(raw), cc.Frames.Length), Name = moving && clips["walk"] != null ? "walk" : "idle" };
  }

  // Клип врага: замах — первая часть клипа удара, удар и отдача — остальное; иначе ходьба или покой.
  const double HIT_AT = 0.5;   // доля клипа, на которой приходится удар (в данных — clip.hit)
  static ClipPick PickMob(Subj e, AnimRef an, double t) {
    ClipState S = e.M.Anim ?? (e.M.Anim = new ClipState());
    OMap<AnimClipDef> clips = an.Def.Clips; AnimClipDef A = clips["attack"];
    if (A != null && !(e.SpawnT > 0)) {
      int n = A.Frames.Length;
      if (e.WindT > 0) {
        S.HitT = 0;
        double k = U.Clamp(1 - e.WindT / Math.Max(0.05, U.Or(e.WindD, 0.3)), 0, 1);
        return new ClipPick { Clip = A, I = Math.Min(n - 1, Math.Floor(k * n * U.Or(A.Hit, HIT_AT))), Name = "attack", One = true };
      }
      if (e.StrikeT > 0 && S.HitT == 0) S.HitT = U.Or(t, 1e-6);
      if (S.HitT != 0) {
        double k = (t - S.HitT) / 0.42;
        if (k < 1) return new ClipPick { Clip = A, I = Math.Min(n - 1, Math.Floor((U.Or(A.Hit, HIT_AT) + k * (1 - U.Or(A.Hit, HIT_AT))) * n)), Name = "attack", One = true };
        if (!(e.StrikeT > 0)) S.HitT = 0;
      }
    }
    bool moving = e.Moving && clips["walk"] != null; AnimClipDef c = moving ? clips["walk"] : clips["idle"] ?? clips["walk"];
    if (c == null) return null;
    double i = moving ? Math.Floor(e.WalkT * c.Fps * U.Clamp(U.Or(e.Speed, 105) / 105, 0.7, 1.5)) : clips["idle"] != null ? Math.Floor(t * c.Fps) : 0;
    return new ClipPick { Clip = c, I = Mod(i, c.Frames.Length), Name = moving ? "walk" : "idle" };
  }
  // Кадр ходьбы или покоя по направлению (без клипов удара); null — у героя такого клипа нет или в нём нарисовано оружие.
  static ClipPick BaseClip(Subj e, AnimRef an, double t) {
    bool moving = e.Moving || (e.Dash != null && !e.Dash.Roll);
    string name = (moving ? "walk_" : "idle_") + DirKey(e); AnimClipDef c = an.Def.Clips[name];
    if (c == null || c.Hw) return null;
    double i = moving ? Math.Floor(e.WalkT * c.Fps) : Math.Floor(t * c.Fps);
    return new ClipPick { Clip = c, I = Mod(i, c.Frames.Length), Name = name };
  }
  static ClipPick PickClip(Subj e, AnimRef an, double t) {
    if (an == null) return null;
    if (e.Kind == "npc") return BaseClip(e, an, t);   // житель хаба: дыхание и жесты на месте (idle_down)
    return e.Kind == "player" ? PickHero(e, an, t) : (e.IsBoss || e.IsDecoy) ? PickBoss(e, an, t) : e.Kind == "enemy" ? PickMob(e, an, t) : null;
  }

  // Рисует кадр клипа; ноги персонажа в (0, 0) текущей системы координат.
  static void DrawClip(Ctx g, AnimRef an, ClipPick cl, double H) {
    double[] f = cl.I >= 0 && cl.I < cl.Clip.Frames.Length && cl.I == Math.Floor(cl.I) ? cl.Clip.Frames[(int)cl.I] : null;
    if (f == null) return;
    double k = H / (an.Def.H * an.Def.Ppu);
    if (curDress != null) {
      double[] P = curDress.P; double dx = f[4] * k, dy = f[5] * k, dw = f[2] * k, dh = f[3] * k;
      curDress.F = new[] { (P[0] - dx) / dw, (P[1] - dy) / dh, P[2] / dh, (P[3] - dy) / dh, P[4] / dh, -dy / dh };
    }
    Outlined(g, an.Img, f[0], f[1], f[2], f[3], f[4] * k, f[5] * k, f[2] * k, f[3] * k);
  }

  // Подгрузка заранее: атласы героев пати и босса уровня (вызывается при отрисовке сущностей).
  static World prefetched = null;
  public static void Prefetch(World w) {
    if (w == null || prefetched == w) return;
    prefetched = w;
    foreach (Hero h in w.Heroes) if (Assets.HasAnim(h.Sprite)) Assets.Anim(h.Sprite, null);
    LevelDef L = w.Level;
    if (L != null && L.Boss != null && L.Boss.Id != null && D.Bosses[L.Boss.Id] != null) { BossDef b = D.Bosses[L.Boss.Id]; if (Assets.HasAnim(b.Sprite)) Assets.Anim(b.Sprite, b.Tint); }
    foreach (string s in FoeSprites(w)) if (Assets.HasAnim(s)) Assets.Anim(s, null);
    if (w.Pet != null && Assets.HasAnim("pet_" + w.Pet.Def.File)) Assets.Anim("pet_" + w.Pet.Def.File, null);
  }
  // Спрайты врагов уровня: для подгрузки атласов и чтобы renderer.setWorld их не выгрузил.
  public static List<string> FoeSprites(World w) {
    var o = new List<string>(); LevelDef L = w.Level;
    Action<string> put = (s) => { if (!string.IsNullOrEmpty(s) && !o.Contains(s)) o.Add(s); };
    if (w.Enemies != null) foreach (Enemy e in w.Enemies) if (e.Kind == "enemy") put(e.Sprite);
    if (L != null) {
      if (L.Enemies != null) foreach (string id in L.Enemies) { EnemyDef d = D.Enemies[id]; if (d != null) put(d.Sprite); }
      if (!string.IsNullOrEmpty(L.Elite)) { EnemyDef d = D.Enemies[L.Elite]; if (d != null) put(d.Sprite); }
    }
    return o;
  }
  // Клип падения врага или босса; null — нет клипа или атлас ещё не загружен.
  public static AnimClipDef DownClip(Enemy e) {
    AnimRef an = Assets.HasAnim(e.Sprite) ? Assets.Anim(e.Sprite, e.Tint) : null;
    return an != null ? an.Def.Clips["down"] : null;
  }
  // Павший враг: клип падения, потом тело тает и оседает.
  public static void DrawCorpse(IFxHost r, Ctx g, Corpse c) {
    Enemy e = c.Src; AnimRef an = Assets.Anim(e.Sprite, e.Tint); AnimClipDef d = an != null ? an.Def.Clips["down"] : null;
    if (d == null) return;
    zNow = U.Or(r.EntScale, r.CamZoom * r.Dpr); tNow = r.Time;
    double i = Math.Min(d.Frames.Length - 1, Math.Floor(c.T / c.Dur * d.Frames.Length)), fade = c.T > c.Dur ? 1 - (c.T - c.Dur) / (c.Life - c.Dur) : 1;
    bool right = Math.Cos(e.Face) >= 0 || e.Dir == "right";
    g.Save();
    g.GlobalAlpha = Math.Max(0, fade);
    g.FillStyle = "rgba(10,6,20,0.35)"; g.BeginPath(); g.Ellipse(e.X, e.Y, e.R * 1.5, e.R * 0.62, 0, 0, U.TAU); g.Fill();
    g.Translate(Snap(e.X), Snap(e.Y));
    if (!string.IsNullOrEmpty(d.Faces) && (d.Faces == "l") == right) g.Scale(-1, 1);
    curFilter = c.T < 0.1 ? "brightness(2.4) saturate(0.4)" : "";
    g.ImageSmoothingEnabled = true; g.ImageSmoothingQuality = "high";
    DrawClip(g, an, new ClipPick { Clip = d, I = i }, e.H);
    curFilter = "";
    g.Restore();
  }
  // Питомец: кадр клипа ходьбы, покоя или действия; ноги в (0, 0). false — клипов нет.
  sealed class PetMemo { public double Act; }
  static readonly ConditionalWeakTable<Pet, PetMemo> petMemos = new ConditionalWeakTable<Pet, PetMemo>();
  public static bool DrawPetClip(IFxHost r, Ctx g, Pet pet, double t, double H, bool hover) {
    string key = "pet_" + pet.Def.File; AnimRef an = Assets.HasAnim(key) ? Assets.Anim(key, null) : null;
    if (an == null) return false;
    PetMemo S = petMemos.GetOrCreateValue(pet); OMap<AnimClipDef> C = an.Def.Clips;
    if (pet.Flash > 0 && C["act"] != null && S.Act == 0) S.Act = U.Or(t, 1e-6);
    ClipPick cl = null;
    if (S.Act != 0) {
      AnimClipDef c = C["act"]; double i = Math.Floor((t - S.Act) * c.Fps);
      if (i < c.Frames.Length) cl = new ClipPick { Clip = c, I = i }; else if (!(pet.Flash > 0)) S.Act = 0;
    }
    if (cl == null) {
      AnimClipDef c = pet.Moving || C["idle"] == null || hover ? C["walk"] : C["idle"];
      if (c == null) return false;
      cl = new ClipPick { Clip = c, I = Math.Floor(t * c.Fps) % c.Frames.Length };
    }
    zNow = U.Or(r.EntScale, r.CamZoom * r.Dpr); tNow = t;
    curFilter = "";
    if (cl.Clip.Faces == "l") g.Scale(-1, 1);
    DrawClip(g, an, cl, H);
    return true;
  }

  // ─── Вид существа для draw ───────────────────────────────────────────────────
  static ConditionalWeakTable<object, AnimMemo> memos = new ConditionalWeakTable<object, AnimMemo>();
  static AnimMemo MemoOf(object o) { return memos.GetValue(o, (_) => new AnimMemo()); }
  static Subj Of(Hero h) {
    return new Subj {
      Kind = h.Kind, Sprite = h.Sprite, Dir = h.Dir, Tint = null, Dead = h.Dead, Down = h.Down, Moving = h.Moving, Companion = h.IsCompanion,
      Weapon = h.Weapon, Hero = h.Def, GearVis = h.GearVis, Face = h.Face, HasFace = true, X = h.X, Y = h.Y, R = h.R, H = h.H, ReviveT = h.ReviveT,
      Dash = h.Dash, Atk = h.Atk, Swing = h.Swing, SwingDur = h.SwingDur, SwingA = h.SwingA, SwingDir = h.SwingDir, Shot = h.Shot, ChargeT = h.ChargeT,
      CastT = h.CastT, CastKind = h.CastKind, AtkSeq = h.AtkSeq, Hurt = h.HurtT, Stun = h.Status != null ? h.Status.Stun : 0, WalkT = h.WalkT,
      GuardTime = h.GuardTime, Skin = h.Skin, Speed = h.Speed, M = MemoOf(h),
      DeathT = double.NaN,   // у героя в JS нет deathT; player.dead = true (world.js, поражение) → alpha NaN, как в JS (правка рендера 3)
    };
  }
  static Subj Of(Enemy e) {
    return new Subj {
      Kind = e.Kind, Sprite = e.Sprite, Dir = e.Dir, Tint = e.Tint, Dead = e.Dead, Shattered = e.Shattered, IsBoss = e.IsBoss, IsDecoy = e.DecoyOf != null,
      Down = e.Down, Moving = e.Moving, Dashing = e.Dashing, Face = e.Face, HasFace = true, Alpha = e.Alpha, SpawnT = e.SpawnT, DeathT = e.DeathT,
      JumpDur = e.JumpDur, JumpT = e.JumpT, X = e.X, Y = e.Y, R = e.R, H = e.H, WindT = e.WindT, WindD = e.WindD, StrikeT = e.StrikeT, AtkA = e.AtkA,
      Ai = e.Def != null ? e.Def.Ai : null, Hurt = e.HurtT, State = e.State, Stun = e.Status != null ? e.Status.Stun : 0, WalkT = e.WalkT, VulnTime = e.VulnTime,
      Filter = e.Filter, Speed = e.Speed, HistoryLen = e.History != null ? e.History.Count : 0, SinceSig = e.SinceSig, Busy = e.Busy, M = MemoOf(e),
    };
  }
  // Литералы renderer.js создаются заново на каждый кадр — их e._anim / e._step живут один кадр, как в JS.
  static Subj Of(Npc c) {
    return new Subj { Kind = c.Kind, Sprite = c.Sprite, Dir = c.Dir, Filter = c.Filter, X = c.X, Y = c.Y, H = c.H, R = c.R, Dead = c.Dead, Down = c.Down, Speed = c.Speed, M = MemoOf(c) };
  }
  static Subj Of(Decoy c) {
    return new Subj { Kind = c.Kind, Sprite = c.Sprite, Dir = c.Dir, X = c.X, Y = c.Y, H = c.H, R = c.R, Dead = c.Dead, Down = c.Down, Speed = c.Speed, M = MemoOf(c) };
  }
  static Subj OfBody(Body c) {
    return new Subj { Kind = c.Kind, X = c.X, Y = c.Y, H = c.H, R = c.R, Dead = c.Dead, Down = c.Down, Speed = c.Speed, M = MemoOf(c) };
  }

  // Главная функция: рисует существо в его текущем состоянии анимации. Возвращает высоту рисунка (0 — не нарисовано).
  // e — Hero, Enemy (враг, босс, иллюзия босса) или объект-литерал renderer.js: Npc (житель, герой на постаменте — копия с h, r),
  // Decoy (иллюзия-лис, Kind = null; alpha — в o.Alpha); другой Body — только общие поля.
  public static double Draw(IFxHost r, Ctx g, Body e, AnimOpts o) {
    Subj s = e is Hero h ? Of(h) : e is Enemy en ? Of(en) : e is Npc n ? Of(n) : e is Decoy dc ? Of(dc) : OfBody(e);
    if (o != null && !double.IsNaN(o.Alpha)) s.Alpha = o.Alpha;
    return Draw(r, g, s, o);
  }

  static double Draw(IFxHost r, Ctx g, Subj e, AnimOpts o) {
    o = o ?? new AnimOpts();
    if (e.Dead && e.Shattered) return 0;   // враг разбит на куски (renderer.shatter)
    double t = r.Time;
    zNow = U.Or(r.EntScale, r.CamZoom * r.Dpr);   // пикселей экрана на мировой px — размер кэшируемых кадров
    tNow = t;
    SpriteFrame fr = Assets.Frame(e.Sprite, !string.IsNullOrEmpty(e.Dir) ? e.Dir : "down", e.Tint);
    // жители хаба (npc_*) тоже анимированы, если для их спрайта есть атлас; герои на постаментах — спрайтом
    AnimRef an = (e.Kind == "player" || e.Kind == "enemy" || e.IsBoss || e.IsDecoy || (e.Kind == "npc" && (e.Sprite ?? "").StartsWith("npc_", StringComparison.Ordinal))) ? Assets.Anim(e.Sprite, e.Tint) : null;
    ClipPick cl = an != null ? PickClip(e, an, t) : null;
    // в кадрах клипа нарисовано родное оружие героя (hw) — оно не совпадает с картинкой оружия в руках.
    // Удар и навык с таким клипом показываются кадром ходьбы/покоя того же героя (замах рисуется оружием в руке),
    // чтобы картинка не прыгала между клипом и спрайтом; если и ходьба с оружием — герой рисуется спрайтом.
    // Но если в руках оружие того же класса, что у героя от рождения, клипы с родным оружием играют целиком:
    // удар, навык и ульта — своими кадрами (картинка оружия в руке на это время прячется).
    WeaponDef sw = e.Kind == "player" && e.Weapon != null && e.Hero != null && e.Hero.StartWeapon != null ? D.Weapons[e.Hero.StartWeapon] : null;
    bool native = sw != null && sw.Cls == e.Weapon.ClsId;
    if (cl != null && cl.Clip.Hw && e.Kind == "player" && e.Weapon != null && !native) cl = BaseClip(e, an, t);
    // зеркалирование: клип с faces='l'/'r' отражаем, чтобы он смотрел в сторону взгляда; фронтальные — нет
    bool flipX = fr != null ? fr.Flip : false;
    if (cl != null) {
      bool right = !string.IsNullOrEmpty(cl.Clip.Faces) ? Math.Cos(e.HasFace ? e.Face : 0) >= 0 || e.Dir == "right" : false;
      flipX = !string.IsNullOrEmpty(cl.Clip.Faces) ? (cl.Clip.Faces == "l") == right : false;
    }
    double alpha = e.Alpha;
    double scale = 1;
    if (e.SpawnT > 0) { double k = 1 - e.SpawnT / (e.IsBoss ? 1.2 : 0.9); scale = Math.Max(0.05, k); alpha *= k; }
    if (e.Dead) { alpha *= Math.Max(0, e.DeathT / 0.5); scale *= 1 + (0.5 - e.DeathT) * 0.6; }
    bool hero = e.Kind == "player";
    DashState dash = e.Dash;
    double jump = 0;
    if (dash != null && dash.Leap) jump = Math.Sin((1 - dash.T / dash.Dur) * Math.PI) * 34;
    if (e.JumpDur > 0) jump = Math.Sin(U.Clamp(1 - e.JumpT / e.JumpDur, 0, 1) * Math.PI) * 42;   // прыжок врага
    // тень (у иллюзий босса тени нет — по этому их отличают от настоящего)
    if (!e.IsDecoy && !o.Ghost && !o.NoShadow) {
      double k = 1 - jump / 60;
      g.FillStyle = "rgba(10,6,20,0.42)";
      g.BeginPath(); g.Ellipse(e.X, e.Y, e.R * 1.5 * scale * k, e.R * 0.62 * scale * k, 0, 0, U.TAU); g.Fill();
    }
    if (fr == null) { g.FillStyle = "#f0f"; g.FillRect(e.X - 6, e.Y - 20, 12, 20); return 0; }
    if (!(e.H > 0)) return 0;
    double H = e.H, W = H * fr.W / fr.H;
    Dress dress = hero && (!e.Companion || e.GearVis != null) && !e.Down ? MakeDress(e, fr, H, flipX, cl != null) : null;   // доспех видно и на героях других игроков
    g.Save();
    g.GlobalAlpha = alpha;

    // упавший герой: лежит, серый, кольцо подъёма
    if (hero && e.Down) {
      if (cl != null) {
        g.Translate(e.X, e.Y);
        if (flipX) g.Scale(-1, 1);
        curFilter = "grayscale(0.6) brightness(0.85)";
        g.ImageSmoothingEnabled = true; g.ImageSmoothingQuality = "high";
        DrawClip(g, an, cl, H);
        curFilter = "";
      } else {
        g.Translate(e.X, e.Y - 6); g.Rotate(Math.PI / 2 * (Math.Cos(e.Face) >= 0 ? 1 : -1));
        curFilter = "grayscale(0.8) brightness(0.8)";
        OutlinedWhole(g, fr.Img, -W / 2, -H * 0.5, W, H);
        curFilter = "";
      }
      g.Restore();
      if (e.ReviveT > 0) {
        g.Save(); g.StrokeStyle = "#6dff8b"; g.LineWidth = 3;
        g.BeginPath(); g.Arc(e.X, e.Y - 30, 12, -Math.PI / 2, -Math.PI / 2 + U.TAU * (e.ReviveT / World.REVIVE_TIME)); g.Stroke(); g.Restore();
      }
      return 0;
    }

    g.Translate(Snap(e.X), Snap(e.Y - jump));
    if (scale != 1) g.Scale(scale, scale);
    Pose pose = hero && e.Weapon != null && !(dash != null && dash.Roll && !dash.Flick) && !(cl != null && cl.Clip.Hw) ? WeaponPose(e) : null;  // в кадрах уже есть оружие (hw) — процедурное скрываем
    bool weaponBehind = pose != null && e.Dir == "up";

    // флик: героя уже перенесло — от старого места к новому тают три бледных силуэта (тот же кадр из кэша)
    if (dash != null && dash.Flick) {
      double k = 1 - dash.T / dash.Dur, dx = (dash.X0 - e.X) / scale, dy = (dash.Y0 - e.Y) / scale;
      for (int i = 3; i >= 1; i--) {
        double f = i / 4.0;
        g.Save(); g.GlobalAlpha = alpha * 0.35 * (1 - k) * (1.15 - f * 0.6);
        g.Translate(dx * f, dy * f);
        OutlinedWhole(g, fr.Img, -W * fr.Pivot[0], -H * fr.Pivot[1], W, H);
        g.Restore();
      }
    }
    // кувырок: полный оборот сжатого корпуса + шлейф
    if (dash != null && dash.Roll && !dash.Flick) {
      double k = 1 - dash.T / dash.Dur, sgn = Math.Cos(dash.A) >= 0 ? 1 : -1;
      for (int i = 2; i >= 1; i--) {
        g.Save(); g.GlobalAlpha = alpha * (0.12 * i);
        g.Translate(-Math.Cos(dash.A) * 10 * i, -Math.Sin(dash.A) * 10 * i - H * 0.4);
        g.Rotate(sgn * k * U.TAU - sgn * 0.5 * i); g.Scale(0.72, 0.72);
        g.DrawImage(fr.Img, -W / 2, -H * 0.5, W, H); g.Restore();
      }
      g.Translate(0, -H * 0.4); g.Rotate(sgn * k * U.TAU); g.Scale(0.72, 0.72);
      g.ImageSmoothingEnabled = true; g.ImageSmoothingQuality = "high";
      curDress = dress;
      OutlinedWhole(g, fr.Img, -W / 2, -H * 0.5, W, H);
      curDress = null;
      g.Restore();
      return H;
    }

    // наклон корпуса при атаке и выпад
    double lx = 0, ly = 0, sqx = 1, sqy = 1;
    if (pose != null && (e.Swing > 0 || e.Shot > 0)) { lx = Math.Cos(e.Face) * 2.5; ly = Math.Sin(e.Face) * 1.2; }
    if (hero && e.Atk != null) {
      double k = Math.Min(1, e.Atk.T / e.Atk.Dur), A = e.Atk.A; bool heavy = IsHeavy(e.Atk.Kind);
      double L = Math.Sin(k * Math.PI) * (heavy ? 5 : e.Atk.Kind == "stab" || e.Atk.Kind == "thrust" ? 4 : 2.5);
      lx = Math.Cos(A) * L; ly = Math.Sin(A) * L * 0.5;
      if (heavy && k > 0.7 && k < 0.95) { sqx = 1.07; sqy = 0.93; }
      if (e.Atk.Kind == "burst" || e.Atk.Kind == "shoot" || e.Atk.Kind == "pierce") { double q = (e.Atk.T % 0.11) / 0.11; lx -= Math.Cos(A) * (1 - q) * 1.5; }
    }
    if (hero && e.ChargeT > 0 && e.Atk == null) {
      double f = Math.Min(1, e.ChargeT / D.Sys.ChargeTime);
      lx = -Math.Cos(e.Face) * 2 * f + (U.Random() - 0.5) * 2.2 * f; ly = (U.Random() - 0.5) * 1.2 * f;
    }
    // Враги и боссы двигаются кодом поверх готового кадра: только сдвиг, поворот и растяжение холста
    // (кадр в кэше тот же — новых запеканий и размеров нет).
    bool foe = e.Kind == "enemy" && !e.Dead, mob = foe && !e.IsBoss && !e.IsDecoy;   // иллюзии босса замахиваются вместе с ним
    double back = e.Dir == "right" ? 1 : e.Dir == "left" ? -1 : 0;   // куда смотрит спрайт сбоку
    double rot = 0, flash = 0; double[] trail = null;
    if (foe) {
      double K = mob ? 1 : 0.5;   // у боссов свои клипы атак — замах и выпад сдержаннее
      // Замах — единственный сигнал атаки, «сейчас ударит» (SA.AI.cue): корпус прижимается к земле и откидывается назад,
      // за WIND_MIN до удара мелко дрожит и вспыхивает по контуру. Вид один для всех приёмов: ни куда, ни чем — не выдаёт.
      if (e.WindT > 0 && !(e.SpawnT > 0)) {
        double WF = AI.WIND_MIN, k = Ease(U.Clamp(1 - e.WindT / Math.Max(WF, U.Or(e.WindD, WF)), 0, 1)), q = U.Clamp(1 - e.WindT / WF, 0, 1);
        sqx *= 1 + 0.11 * k * K; sqy *= 1 - 0.13 * k * K; rot -= back * 0.09 * k * K;
        lx += Math.Sin(t * 58) * 0.8 * q;
        flash = q <= 0 ? 0 : q < 0.12 ? q / 0.12 : q < 0.42 ? 1 : Math.Max(0, 1 - (q - 0.42) / 0.33);
      }
      // удар: выпад вперёд с растяжением, сразу за ним — отдача назад; стрелков и магов выстрел отбрасывает назад
      if (e.StrikeT > 0) {
        double j = U.Clamp(1 - e.StrikeT / 0.22, 0, 1), u = (j - 0.25) / 0.75, a = U.Or(e.AtkA, 0);
        double L = (j < 0.25 ? Ease(j / 0.25) : (1 - u) * Math.Cos(u * 3.93)) * K;
        double kick = mob && (e.Ai == "caster" || e.Ai == "shooter") ? -0.6 : 1;
        lx += Math.Cos(a) * L * 8 * kick; ly += Math.Sin(a) * L * 4 * kick;
        sqx *= 1 - 0.05 * L; sqy *= 1 + 0.07 * L; rot += back * 0.06 * L;
      }
    }
    if (mob) {
      // получил удар — вздрагивает: отшатывается от цели и на миг сжимается
      if (e.Hurt > 0) { double f = Math.Min(1, e.Hurt / 0.12), a = U.Or(e.Face, 0); lx -= Math.Cos(a) * 2.6 * f; ly -= Math.Sin(a) * 1.3 * f; sqx *= 1 + 0.07 * f; sqy *= 1 - 0.09 * f; rot -= back * 0.07 * f; }
      // рывок: вытянут и наклонён по ходу, позади шлейф; прыжок: вытянут на взлёте и перед приземлением
      if (e.State == "dash") { double c = Math.Cos(U.Or(e.AtkA, 0)); sqx *= 1.1; sqy *= 0.93; rot += c * 0.16; trail = new[] { c, Math.Sin(U.Or(e.AtkA, 0)) }; }
      else if (jump > 0 && e.JumpDur > 0) { double v = Math.Abs(Math.Cos(U.Clamp(1 - e.JumpT / e.JumpDur, 0, 1) * Math.PI)); sqx *= 1 - 0.07 * v; sqy *= 1 + 0.1 * v; }
      // покой: дышит — корпус чуть растёт и опадает, ступни на месте
      else if (!e.Moving && !(e.WindT > 0) && !(e.StrikeT > 0) && !(e.Stun > 0)) { double br = Math.Sin(t * 2.3 + U.Or(e.WalkT, 0) * 1.7); sqx *= 1 - 0.012 * br; sqy *= 1 + 0.024 * br; }
    }
    bool moving = e.Moving || (dash != null && !dash.Roll);
    // фильтры (вспышка удара, уязвимость босса, щит, скин, оттенок) — в запечённом кадре, без ctx.filter каждый кадр
    if (e.Hurt > 0) curFilter = "brightness(2.4) saturate(0.4)";
    else if (e.IsBoss && e.VulnTime > 0) curFilter = "brightness(1.35)";
    else if (hero && e.GuardTime > 0) curFilter = "brightness(1.25) sepia(0.3)";
    else curFilter = !string.IsNullOrEmpty(e.Skin) ? e.Skin : !string.IsNullOrEmpty(e.Filter) ? e.Filter : "";   // скин героя, оттенок жителя хаба
    g.ImageSmoothingEnabled = true; g.ImageSmoothingQuality = "high";
    double bob = 0;
    bool side = e.Dir == "left" || e.Dir == "right";
    double lean = (e.Dir == "right" ? 1 : e.Dir == "left" ? -1 : 0) * (flipX ? -1 : 1);
    // фаза шага: у героя медленнее, у врагов чуть быстрее; на касании земли у героя и тяжёлых врагов — облачко пыли
    double stepPhase = e.WalkT * (hero ? 9 : 10);
    if (moving && dash == null && (jump == 0 || double.IsNaN(jump)) && !e.IsBoss && (hero || e.Ai == "guard" || e.Ai == "tank")) {
      double step = Math.Floor(stepPhase / Math.PI);
      if (e.M.HasStep && step != e.M.Step && r.Fx.Count < 300) {
        for (int i = 0; i < 2; i++) {
          double px = e.X + (U.Random() - 0.5) * e.R, vx = (U.Random() - 0.5) * 30, vy = -12 - U.Random() * 10, size = 2.2 + U.Random() * 1.5;
          r.Fx.Add(new FxPart { Kind = "p", T = 0, X = px, Y = e.Y, Vx = vx, Vy = vy, Color = "rgba(225,215,195,0.55)", Life = 0.35, Size = size, Puff = true, Drag = 0.88, Grav = 0 });
        }
      }
      e.M.HasStep = true; e.M.Step = step;
    }
    // накидка за спиной (в несмещённой системе координат спрайта: кадры героев не зеркалятся)
    GearVisual gv = hero ? e.GearVis : null; bool wearing = gv != null && (!string.IsNullOrEmpty(gv.Armor) || !string.IsNullOrEmpty(gv.Helmet));
    Action<string, double> gearAt = (ph, b) => { g.Save(); if (flipX) g.Scale(-1, 1); DrawGear(g, e, fr, H, b, ph); g.Restore(); };
    bool walkStatic = cl == null && !e.IsBoss && !fr.Single && moving;
    // шаг врага — в такт скорости: фаза идёт от walkT (быстрее враг — чаще шаг), размах — от скорости и веса
    double stepAmp = mob ? U.Clamp(U.Or(e.Speed, 105) / 105, 0.8, 1.25) * (e.Ai == "guard" || e.Ai == "tank" ? 1.15 : 1) : 1;
    // Корпус в текущей позе. Шлейф рывка и вспышка замаха выводят его ещё раз — тот же готовый кадр из кэша.
    Func<double> paint = () => {
      double b = 0;
      if (cl != null) {
        // босс без клипа ходьбы: покачивание на кадрах покоя, как у старого спрайта
        if (e.IsBoss && moving && cl.Name == "idle") { b = -Math.Abs(Math.Sin(e.WalkT * 6)) * 3; g.Translate(0, b); g.Rotate(Math.Sin(e.WalkT * 6) * 0.03); }
        DrawClip(g, an, cl, H);
      } else if (e.IsBoss || fr.Single) {
        // большие однокадровые спрайты: тяжёлое покачивание вместо шагов
        b = moving ? -Math.Abs(Math.Sin(e.WalkT * 6)) * 3 : Math.Sin(t * 1.6) * 1.2;
        g.Rotate(moving ? Math.Sin(e.WalkT * 6) * 0.03 : 0);
        OutlinedWhole(g, fr.Img, -W * fr.Pivot[0], -H * fr.Pivot[1] + b, W, H);
      } else if (moving) {
        b = DrawBody(g, fr.Img, W, H, fr.Pivot, stepPhase, stepAmp, side, lean, wearing ? (Action<string>)((ph) => gearAt(ph, 0)) : null, mob ? 1.2 : 0);
      } else if (mob) {
        // враг на месте: дыхание — растяжением корпуса (выше), ступни не сдвигаются
        OutlinedWhole(g, fr.Img, -W * fr.Pivot[0], -H * fr.Pivot[1], W, H);
      } else {
        // покой: лёгкое дыхание (сдвиг на целые пиксели экрана — картинка остаётся чёткой)
        b = Snap(Math.Sin(t * 2.3 + (e.X % 7)) * 0.9);
        OutlinedWhole(g, fr.Img, -W * fr.Pivot[0], -H * fr.Pivot[1] + b, W, H);
      }
      return b;
    };
    Action<double, double, bool> again = (ox, oy, posed) => { g.Save(); g.Translate(ox, oy); if (posed) { if (rot != 0) g.Rotate(rot); g.Scale(sqx, sqy); if (flipX) g.Scale(-1, 1); } paint(); g.Restore(); };
    // шлейф рывка: два бледных повтора корпуса позади
    if (trail != null) for (int i = 2; i >= 1; i--) { g.GlobalAlpha = alpha * (0.36 - 0.12 * i); again(lx - trail[0] * 9 * i, ly - trail[1] * 6 * i, true); }
    g.GlobalAlpha = alpha;
    g.Translate(lx, ly);
    if (rot != 0) g.Rotate(rot);
    if (sqx != 1 || sqy != 1) g.Scale(sqx, sqy);
    if (flipX) g.Scale(-1, 1);
    if (weaponBehind) { g.Save(); if (flipX) g.Scale(-1, 1); DrawWeapon(g, e, pose, H, 0); g.Restore(); }
    if (wearing && !walkStatic) gearAt("back", cl != null ? 0 : Snap(Math.Sin(t * 2.3 + (e.X % 7)) * 0.9));
    curDress = dress;
    if (flash > 0) {
      // Вспышка замаха по контуру: готовый кадр ещё раз со сдвигом в четыре стороны в режиме сложения — из-под корпуса
      // выступает светлая кайма (без фильтров и новых запеканий); под ней — ореол (windGlow); после корпуса — лёгкий отсвет на нём самом.
      double d = OUTLINE * 2.5; double[] pv = fr.Pivot ?? new[] { 0.5, 0.94 }; double gw = W * 1.6, gh = H * 1.1;
      g.Save(); g.GlobalCompositeOperation = "lighter"; g.GlobalAlpha = alpha * flash * 0.8;
      g.DrawImage(WindGlow(), W * (0.5 - pv[0]) - gw / 2, -H * (pv[1] - 0.5) - gh / 2, gw, gh);
      g.GlobalAlpha = alpha * flash;
      foreach (int[] rr in RIM) { again(rr[0] * d, rr[1] * d, false); again(rr[0] * d, rr[1] * d, false); }
      g.Restore();
    }
    if (flash > 0) { again(0, 0, false); g.Save(); g.GlobalCompositeOperation = "lighter"; g.GlobalAlpha = alpha * flash * 0.4; paint(); g.Restore(); }
    else bob = paint();
    curFilter = ""; curDress = null;
    if (pose != null && !weaponBehind) { if (flipX) g.Scale(-1, 1); DrawWeapon(g, e, pose, H, bob); }
    if (pose != null && hero && !e.Companion && e.Weapon != null && !pose.Hidden) {
      double[] hd = Hand(e.Dir); double L = WSize(pose.Cls) * 0.8;
      WeaponFX.AuraEmit(r, e.Weapon.El, e.X + hd[0] + Math.Cos(pose.A) * L, e.Y - jump + hd[1] * H + Math.Sin(pose.A) * L);
    }
    g.Restore();
    return H * scale;
  }

  // Сброс всего состояния модуля (тесты; в JS — перезагрузка страницы).
  public static void ResetAll() {
    ClearCache();
    zNow = 1; curFilter = ""; curDress = null; glowImg = null; tNow = 0; prefetched = null;
    imgIds = new ConditionalWeakTable<object, ImgId>(); nextImgId = 1;
    memos = new ConditionalWeakTable<object, AnimMemo>();
    palCache.Clear();
  }
}

}
