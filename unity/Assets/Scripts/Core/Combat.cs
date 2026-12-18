// Расчёт урона, стихии, статусы и геометрия опасных зон (телеграфов) — порт src/core/combat.js.
using System;

namespace SkyArc.Core {

public enum ShapeKind { Circle, Ring, Cone, Arc, Line }

// shape: circle(x,y,r) | ring(x,y,r1,r2,gapA,gapW) | cone/arc(x,y,r,a,w) | line(x,y,a,len,w)
public sealed partial class Shape {
  public ShapeKind Kind;
  public double X, Y, R, R1, R2, GapA, GapW, A, W, Len;
  public static Shape Circle(double x, double y, double r) { return new Shape { Kind = ShapeKind.Circle, X = x, Y = y, R = r }; }
  public static Shape Ring(double x, double y, double r1, double r2, double gapA = 0, double gapW = 0) { return new Shape { Kind = ShapeKind.Ring, X = x, Y = y, R1 = r1, R2 = r2, GapA = gapA, GapW = gapW }; }
  public static Shape Cone(double x, double y, double r, double a, double w) { return new Shape { Kind = ShapeKind.Cone, X = x, Y = y, R = r, A = a, W = w }; }
  public static Shape Line(double x, double y, double a, double len, double w) { return new Shape { Kind = ShapeKind.Line, X = x, Y = y, A = a, Len = len, W = w }; }
}

public sealed partial class HitOpts {
  public string El;
  public bool NoBuff, IgnoreFront, NoUlt, Wh, Big, Third;
  public bool NoEnv;              // удар не трогает стихийное окружение (SA.Env.onElement)
  public double Mark, Stun, Slow, Toxin, Curse;
  public double Kb;               // своё отбрасывание, px; 0 — обычное (6, крит 9, сильный удар 13)
  public HitOpts Clone() { return (HitOpts)MemberwiseClone(); }
}

public struct HitResult { public double Dmg; public bool Crit, Weak, Resist; public string El; }

public static partial class Combat {
  static GameData D;
  public static void Init(GameData data) { D = data; }

  // Множитель стихии атаки против стихии цели.
  public static double ElementMult(string atkEl, string defEl) {
    if (string.IsNullOrEmpty(atkEl) || string.IsNullOrEmpty(defEl) || D.Elements[atkEl] == null) return 1;
    var e = D.Elements[atkEl];
    if (e.Strong.Contains(defEl)) return D.ElementMult.Strong;
    if (e.Resisted.Contains(defEl)) return D.ElementMult.Weak;
    return 1;
  }

  // Удар игрока по врагу. Возвращает {dmg, crit, weak, resist}.
  public static HitResult PlayerHit(Hero player, Enemy target, double baseMult, HitOpts opts) {
    string el = (opts != null ? opts.El : null);
    if (string.IsNullOrEmpty(el)) el = player.Weapon.El;
    bool ignoreFront = opts != null && opts.IgnoreFront, noBuff = opts != null && opts.NoBuff;
    double m = baseMult * player.Weapon.Atk * player.DmgMul;
    double em = ElementMult(el, target.El);
    if (el == "lightning" && target.Status.Wet > 0) em *= D.ElementMult.WetLightning;
    if (player.ElBonus != null && U.Truthy(player.ElBonus[el])) em *= player.ElBonus[el];   // погода и стихийный прилив
    em = Math.Min(em, D.ElementMult.Cap);
    m *= em;
    if (em > 1.01 && player.Tal != null && U.Truthy(player.Tal["weak"])) m *= 1 + player.Tal["weak"];   // талант «Знание слабостей»
    if (target.Status.Mark > 0) m *= 1.2;
    if (target.Status.Curse > 0) m *= 1 + 0.08 * target.Status.CurseStacks;
    if (target.Status.Corrupt > 0) m *= 1.12;
    if (target.Status.Exposed > 0) m *= 1.1;
    if (target.Status.Sunder > 0) m *= 1 + 0.04 * target.Status.SunderStacks;
    if (target.VulnTime > 0) m *= 1.5;
    if (player.BuffTime > 0) m *= player.BuffMult;
    if (player.DecoyBuff > 0 && !noBuff) { m *= 1.5; player.DecoyBuff--; }
    // фронтальная защита (стражи)
    if (U.Truthy(target.Front) && !ignoreFront) {
      double a = U.AngTo(target.X, target.Y, player.X, player.Y);
      if (Math.Abs(U.AngDiff(target.Face, a)) < 0.9) m *= target.Front;
    }
    if (target.ShieldTime > 0) m *= 0.25;
    // крит: базовые 5%, удар в спину +15 п.п., максимум 40%
    double critChance = 0.05 + player.Weapon.CritBonus + player.CritBonus;
    bool behind = Math.Abs(U.AngDiff(target.Face, U.AngTo(target.X, target.Y, player.X, player.Y))) > 2.2;
    if (behind) critChance += 0.15;
    if (target.Status.Mark > 0) critChance += 0.1;
    critChance = Math.Min(critChance, 0.4);
    bool crit = U.Random() < critChance;
    if (crit) m *= 1.5;
    m *= 0.9 + U.Random() * 0.2;
    return new HitResult { Dmg = Math.Max(1, U.Round(m)), Crit = crit, Weak = em > 1.01, Resist = em < 0.99, El = el };
  }

  // Урон игроку с учётом защиты брони.
  public static double PlayerTakes(Hero player, double raw) {
    double def = player.DefV;
    return Math.Max(1, U.Round(raw * 100 / (100 + def)));
  }

  // Наложение стихийного эффекта (до 3 стаков, 6 с; у боссов контроль короче).
  public static void ApplyElement(Enemy target, string el, double dmg, bool isBoss) {
    var s = target.Status;
    var e = D.Elements[el];
    switch (e != null ? e.Effect : null) {
      case "burn": s.Burn = 6; s.BurnStacks = Math.Min(3, s.BurnStacks + 1); s.BurnDps = Math.Max(s.BurnDps, dmg * 0.12); s.Wet = 0; break;
      case "wet": s.Wet = 4; s.Burn = 0; break;
      case "root": if (!isBoss || !(s.CcImmune > 0)) { s.Slow = isBoss ? 0.5 : 2; s.SlowPct = 0.3; if (isBoss) s.CcImmune = 8; } break;
      case "toxin": s.Toxin = 6; s.ToxinStacks = Math.Min(3, s.ToxinStacks + 1); s.ToxinDps = Math.Max(s.ToxinDps, dmg * 0.1); break;
      case "curse": s.Curse = 6; s.CurseStacks = Math.Min(3, s.CurseStacks + 1); break;
      case "corrupt": s.Corrupt = 6; break;   // порча: +12% входящего урона (PlayerHit)
      case "cleanse":   // свет: ослепление — обычных врагов на миг оглушает, боссы открываются (+10% урона)
        if (!isBoss) { if (U.Random() < 0.15) s.Stun = Math.Max(s.Stun, 0.4); } else s.Exposed = 3;
        break;
      default: break;
    }
    // стихии без своего ключа эффекта
    if (el == "fey" && !isBoss) { s.Slow = Math.Max(s.Slow, 1.2); s.SlowPct = Math.Max(s.SlowPct, 0.25); if (U.Random() < 0.08) s.Stun = Math.Max(s.Stun, 0.6); }   // пыльца фей
    if (el == "dragon") { s.Sunder = 8; s.SunderStacks = Math.Min(5, s.SunderStacks + 1); }   // раскол брони: +4% урона за стак
  }

  // ---------- геометрия зон ----------
  public static bool InShape(Shape s, double px, double py, double pr = 0) {
    double dx = px - s.X, dy = py - s.Y, d = U.Hypot(dx, dy);
    switch (s.Kind) {
      case ShapeKind.Circle: return d <= s.R + pr;
      case ShapeKind.Ring: {
        if (d < s.R1 - pr || d > s.R2 + pr) return false;
        if (U.Truthy(s.GapW)) { double a = U.Atan2(dy, dx); if (Math.Abs(U.AngDiff(s.GapA, a)) < s.GapW / 2) return false; }
        return true;
      }
      case ShapeKind.Cone: case ShapeKind.Arc: {
        if (d > s.R + pr) return false;
        if (d < pr + 4) return true;
        double a = U.Atan2(dy, dx);
        return Math.Abs(U.AngDiff(s.A, a)) <= s.W / 2 + U.Atan2(pr, d);
      }
      case ShapeKind.Line: {
        double ca = U.Cos(s.A), sa = U.Sin(s.A);
        double along = dx * ca + dy * sa, across = -dx * sa + dy * ca;
        return along >= -pr && along <= s.Len + pr && Math.Abs(across) <= s.W / 2 + pr;
      }
      default: return false;
    }
  }
}

}
