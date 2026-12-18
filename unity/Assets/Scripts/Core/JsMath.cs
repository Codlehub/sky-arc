// Математика как в V8 (движок JS браузера и node): Math.sin, Math.cos, Math.atan2, Math.exp — порт fdlibm из src/base/ieee754.cc,
// Math.hypot — алгоритм из src/builtins/math.tq (нормировка по максимуму, сумма Кэхэна).
// Зачем: System.Math в .NET (CRT) отличается от V8 в последнем бите — у atan2 примерно в 18% случаев, у sin/cos в 2%, у exp в 10%,
// а sqrt(x²+y²) от Math.hypot — в 39%. За минуты боя такие расхождения раскачиваются (расталкивание толпы, выбор цели, ceil от длины шага)
// и меняют ход игры. С этими функциями ядро C# считает бит в бит как JS (проверено на 10⁶ случайных аргументов на каждую функцию:
// 0 расхождений с node 26). Math.pow не переносится: на аргументах игры (целые степени 1.3…2.2, lvl^1.7) .NET совпадает с V8, и итог всегда округляется.
// Аргументы |x| > 2^19·π/2 (≈ 8·10⁵ рад) для sin/cos уходят в System.Math (нужна __kernel_rem_pio2): в игре таких углов нет.
using System;

namespace SkyArc.Core {

public static partial class U {
  static int HiW(double x) { return (int)(BitConverter.DoubleToInt64Bits(x) >> 32); }
  static uint LoW(double x) { return (uint)BitConverter.DoubleToInt64Bits(x); }
  static double Words(int hi, uint lo) { return BitConverter.Int64BitsToDouble(((long)hi << 32) | lo); }

  // ---------- sin / cos ----------
  const double S1 = -1.66666666666666324348e-01, S2 = 8.33333333332248946124e-03, S3 = -1.98412698298579493134e-04,
    S4 = 2.75573137070700676789e-06, S5 = -2.50507602534068634195e-08, S6 = 1.58969099521155010221e-10;
  static double KernelSin(double x, double y, int iy) {
    int ix = HiW(x) & 0x7fffffff;
    if (ix < 0x3e400000) { if ((int)x == 0) return x; }   // |x| < 2^-27
    double z = x * x, v = z * x, r = S2 + z * (S3 + z * (S4 + z * (S5 + z * S6)));
    if (iy == 0) return x + v * (S1 + z * r);
    return x - ((z * (0.5 * y - v * r) - y) - v * S1);
  }
  const double C1 = 4.16666666666666019037e-02, C2 = -1.38888888888741095749e-03, C3 = 2.48015872894767294178e-05,
    C4 = -2.75573143513906633035e-07, C5 = 2.08757232129817482790e-09, C6 = -1.13596475577881948265e-11;
  static double KernelCos(double x, double y) {
    int ix = HiW(x) & 0x7fffffff;
    if (ix < 0x3e400000) { if ((int)x == 0) return 1.0; }
    double z = x * x, r = z * (C1 + z * (C2 + z * (C3 + z * (C4 + z * (C5 + z * C6)))));
    if (ix < 0x3FD33333) return 1.0 - (0.5 * z - (z * r - x * y));   // |x| < 0.3
    double qx = ix > 0x3fe90000 ? 0.28125 : Words(ix - 0x00200000, 0);   // x/4
    double hz = 0.5 * z - qx, a = 1.0 - qx;
    return a - (hz - (z * r - x * y));
  }
  static readonly int[] Npio2Hw = {
    0x3FF921FB, 0x400921FB, 0x4012D97C, 0x401921FB, 0x401F6A7A, 0x4022D97C, 0x4025FDBB, 0x402921FB, 0x402C463A, 0x402F6A7A, 0x4031475C, 0x4032D97C,
    0x40346B9C, 0x4035FDBB, 0x40378FDB, 0x403921FB, 0x403AB41B, 0x403C463A, 0x403DD85A, 0x403F6A7A, 0x40407E4C, 0x4041475C, 0x4042106C, 0x4042D97C,
    0x4043A28C, 0x40446B9C, 0x404534AC, 0x4045FDBB, 0x4046C6CB, 0x40478FDB, 0x404858EB, 0x404921FB };
  const double InvPio2 = 6.36619772367581382433e-01, Pio2_1 = 1.57079632673412561417e+00, Pio2_1t = 6.07710050650619224932e-11,
    Pio2_2 = 6.07710050630396597660e-11, Pio2_2t = 2.02226624879595063154e-21, Pio2_3 = 2.02226624871116645580e-21, Pio2_3t = 8.47842766036889956997e-32;
  // __ieee754_rem_pio2: x = n·π/2 + (y0 + y1). false — аргумент больше 2^19·π/2 (нужна __kernel_rem_pio2).
  static bool RemPio2(double x, out int n, out double y0, out double y1) {
    int hx = HiW(x), ix = hx & 0x7fffffff;
    double z;
    n = 0; y0 = x; y1 = 0;
    if (ix <= 0x3fe921fb) return true;
    if (ix < 0x4002d97c) {   // |x| < 3π/4
      if (hx > 0) {
        z = x - Pio2_1;
        if (ix != 0x3ff921fb) { y0 = z - Pio2_1t; y1 = (z - y0) - Pio2_1t; }
        else { z -= Pio2_2; y0 = z - Pio2_2t; y1 = (z - y0) - Pio2_2t; }
        n = 1; return true;
      }
      z = x + Pio2_1;
      if (ix != 0x3ff921fb) { y0 = z + Pio2_1t; y1 = (z - y0) + Pio2_1t; }
      else { z += Pio2_2; y0 = z + Pio2_2t; y1 = (z - y0) + Pio2_2t; }
      n = -1; return true;
    }
    if (ix <= 0x413921fb) {   // |x| ≤ 2^19·π/2
      double t = Math.Abs(x);
      n = (int)(t * InvPio2 + 0.5);
      double fn = n, r = t - fn * Pio2_1, w = fn * Pio2_1t;
      if (n < 32 && ix != Npio2Hw[n - 1]) y0 = r - w;
      else {
        int j = ix >> 20;
        y0 = r - w;
        int i = j - ((HiW(y0) >> 20) & 0x7ff);
        if (i > 16) {
          t = r; w = fn * Pio2_2; r = t - w; w = fn * Pio2_2t - ((t - r) - w); y0 = r - w;
          i = j - ((HiW(y0) >> 20) & 0x7ff);
          if (i > 49) { t = r; w = fn * Pio2_3; r = t - w; w = fn * Pio2_3t - ((t - r) - w); y0 = r - w; }
        }
      }
      y1 = (r - y0) - w;
      if (hx < 0) { y0 = -y0; y1 = -y1; n = -n; }
      return true;
    }
    return false;
  }
  public static double Sin(double x) {
    int ix = HiW(x) & 0x7fffffff;
    if (ix <= 0x3fe921fb) return KernelSin(x, 0, 0);
    if (ix >= 0x7ff00000) return x - x;   // NaN, ±∞
    int n; double y0, y1;
    if (!RemPio2(x, out n, out y0, out y1)) return Math.Sin(x);
    switch (n & 3) {
      case 0: return KernelSin(y0, y1, 1);
      case 1: return KernelCos(y0, y1);
      case 2: return -KernelSin(y0, y1, 1);
      default: return -KernelCos(y0, y1);
    }
  }
  public static double Cos(double x) {
    int ix = HiW(x) & 0x7fffffff;
    if (ix <= 0x3fe921fb) return KernelCos(x, 0);
    if (ix >= 0x7ff00000) return x - x;
    int n; double y0, y1;
    if (!RemPio2(x, out n, out y0, out y1)) return Math.Cos(x);
    switch (n & 3) {
      case 0: return KernelCos(y0, y1);
      case 1: return -KernelSin(y0, y1, 1);
      case 2: return -KernelCos(y0, y1);
      default: return KernelSin(y0, y1, 1);
    }
  }

  // ---------- atan / atan2 ----------
  static readonly double[] AtanHi = { 4.63647609000806093515e-01, 7.85398163397448278999e-01, 9.82793723247329054082e-01, 1.57079632679489655800e+00 };
  static readonly double[] AtanLo = { 2.26987774529616870924e-17, 3.06161699786838301793e-17, 1.39033110312309984516e-17, 6.12323399573676603587e-17 };
  static readonly double[] AT = { 3.33333333333329318027e-01, -1.99999999998764832476e-01, 1.42857142725034663711e-01, -1.11111104054623557880e-01,
    9.09088713343650656196e-02, -7.69187620504482999495e-02, 6.66107313738753120669e-02, -5.83357013379057348645e-02, 4.97687799461593236017e-02,
    -3.65315727442169155270e-02, 1.62858201153657823623e-02 };
  public static double Atan(double x) {
    int hx = HiW(x), ix = hx & 0x7fffffff, id;
    if (ix >= 0x44100000) {   // |x| ≥ 2^66
      if (ix > 0x7ff00000 || (ix == 0x7ff00000 && LoW(x) != 0)) return x + x;
      return hx > 0 ? AtanHi[3] + AtanLo[3] : -AtanHi[3] - AtanLo[3];
    }
    if (ix < 0x3fdc0000) {   // |x| < 0.4375
      if (ix < 0x3e400000) { if (1.0e300 + x > 1.0) return x; }
      id = -1;
    } else {
      x = Math.Abs(x);
      if (ix < 0x3ff30000) {
        if (ix < 0x3fe60000) { id = 0; x = (2.0 * x - 1.0) / (2.0 + x); }
        else { id = 1; x = (x - 1.0) / (x + 1.0); }
      } else {
        if (ix < 0x40038000) { id = 2; x = (x - 1.5) / (1.0 + 1.5 * x); }
        else { id = 3; x = -1.0 / x; }
      }
    }
    double z = x * x, w = z * z;
    double s1 = z * (AT[0] + w * (AT[2] + w * (AT[4] + w * (AT[6] + w * (AT[8] + w * AT[10])))));
    double s2 = w * (AT[1] + w * (AT[3] + w * (AT[5] + w * (AT[7] + w * AT[9]))));
    if (id < 0) return x - x * (s1 + s2);
    z = AtanHi[id] - ((x * (s1 + s2) - AtanLo[id]) - x);
    return hx < 0 ? -z : z;
  }
  const double PiO4 = 7.8539816339744827900E-01, PiO2 = 1.5707963267948965580E+00, PiHi = 3.1415926535897931160E+00, PiLo = 1.2246467991473531772E-16, Tiny = 1.0e-300;
  public static double Atan2(double y, double x) {
    long bx = BitConverter.DoubleToInt64Bits(x), by = BitConverter.DoubleToInt64Bits(y);
    int hx = (int)(bx >> 32), hy = (int)(by >> 32), ix = hx & 0x7fffffff, iy = hy & 0x7fffffff;
    uint lx = (uint)bx, ly = (uint)by;
    if ((ix | (int)((lx | (uint)-(int)lx) >> 31)) > 0x7ff00000 || (iy | (int)((ly | (uint)-(int)ly) >> 31)) > 0x7ff00000) return x + y;   // NaN
    if (((hx - 0x3ff00000) | (int)lx) == 0) return Atan(y);   // x = 1
    int m = ((hy >> 31) & 1) | ((hx >> 30) & 2);   // 2·sign(x) + sign(y)
    if ((iy | (int)ly) == 0) {
      switch (m) { case 0: case 1: return y; case 2: return PiHi + Tiny; default: return -PiHi - Tiny; }
    }
    if ((ix | (int)lx) == 0) return hy < 0 ? -PiO2 - Tiny : PiO2 + Tiny;
    if (ix == 0x7ff00000) {
      if (iy == 0x7ff00000) {
        switch (m) { case 0: return PiO4 + Tiny; case 1: return -PiO4 - Tiny; case 2: return 3.0 * PiO4 + Tiny; default: return -3.0 * PiO4 - Tiny; }
      }
      switch (m) { case 0: return 0.0; case 1: return -0.0; case 2: return PiHi + Tiny; default: return -PiHi - Tiny; }
    }
    if (iy == 0x7ff00000) return hy < 0 ? -PiO2 - Tiny : PiO2 + Tiny;
    int k = (iy - ix) >> 20;
    double z;
    if (k > 60) { z = PiO2 + 0.5 * PiLo; m &= 1; }
    else if (hx < 0 && k < -60) z = 0.0;
    else z = Atan(Math.Abs(y / x));
    switch (m) {
      case 0: return z;
      case 1: return -z;
      case 2: return PiHi - (z - PiLo);
      default: return (z - PiLo) - PiHi;
    }
  }

  // ---------- exp ----------
  const double ExpOver = 7.09782712893383973096e+02, ExpUnder = -7.45133219101941108420e+02, InvLn2 = 1.44269504088896338700e+00,
    P1 = 1.66666666666666019037e-01, P2 = -2.77777777770155933842e-03, P3 = 6.61375632143793436117e-05, P4 = -1.65339022054652515390e-06, P5 = 4.13813679705723846039e-08,
    TwoM1000 = 9.33263618503218878990e-302;
  static readonly double[] HalfS = { 0.5, -0.5 }, Ln2Hi = { 6.93147180369123816490e-01, -6.93147180369123816490e-01 }, Ln2Lo = { 1.90821492927058770002e-10, -1.90821492927058770002e-10 };
  public static double Exp(double x) {
    double y, hi = 0, lo = 0, c, t; int k = 0;
    int hx = HiW(x), xsb = (hx >> 31) & 1; hx &= 0x7fffffff;
    if (hx >= 0x40862E42) {   // |x| ≥ 709.78
      if (hx >= 0x7ff00000) { if (((hx & 0xfffff) | (int)LoW(x)) != 0) return x + x; return xsb == 0 ? x : 0.0; }
      if (x > ExpOver) return double.PositiveInfinity;
      if (x < ExpUnder) return 0.0;
    }
    if (hx > 0x3fd62e42) {   // |x| > ln2 / 2
      if (hx < 0x3FF0A2B2) { hi = x - Ln2Hi[xsb]; lo = Ln2Lo[xsb]; k = 1 - xsb - xsb; }
      else { k = (int)(InvLn2 * x + HalfS[xsb]); t = k; hi = x - t * Ln2Hi[0]; lo = t * Ln2Lo[0]; }
      x = hi - lo;
    } else if (hx < 0x3e300000) { if (1.0e300 + x > 1.0) return 1.0 + x; }   // |x| < 2^-28
    else k = 0;
    t = x * x;
    c = x - t * (P1 + t * (P2 + t * (P3 + t * (P4 + t * P5))));
    if (k == 0) return 1.0 - ((x * c) / (c - 2.0) - x);
    y = 1.0 - ((lo - (x * c) / (2.0 - c)) - hi);
    if (k >= -1021) { if (k == 1024) return y * 2.0 * Words(0x7fe00000, 0); return y * Words(0x3ff00000 + (k << 20), 0); }
    return y * Words(0x3ff00000 + ((k + 1000) << 20), 0) * TwoM1000;
  }

  // ---------- hypot (два аргумента; в ядре других вызовов нет) ----------
  public static double Hypot(double x, double y) {
    double ax = Math.Abs(x), ay = Math.Abs(y), max = 0;
    bool nan = false;
    if (double.IsNaN(x)) nan = true; else if (ax > max) max = ax;
    if (double.IsNaN(y)) nan = true; else if (ay > max) max = ay;
    if (double.IsPositiveInfinity(max)) return double.PositiveInfinity;
    if (nan) return double.NaN;
    if (max == 0) return 0;
    double sum = 0, comp = 0, n, summand, pre;
    n = ax / max; summand = n * n - comp; pre = sum + summand; comp = (pre - sum) - summand; sum = pre;
    n = ay / max; summand = n * n - comp; pre = sum + summand; comp = (pre - sum) - summand; sum = pre;
    return Math.Sqrt(sum) * max;
  }
}

}
