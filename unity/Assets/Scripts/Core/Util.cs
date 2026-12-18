// Общие утилиты ядра (порт src/core/util.js). Ядро не зависит от движка: ни рендера, ни UI.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace SkyArc.Core {

// Источник случайности там, где JS вызывает Math.random. Подменяется в тестах (воспроизводимый прогон).
public interface IRandomSource { double Next(); }

public sealed partial class SystemRandomSource : IRandomSource {
  readonly Random r = new Random();
  public double Next() { return r.NextDouble(); }
}

// Детерминированный ГСЧ (mulberry32) — одинаковый результат в JS и C#.
public sealed partial class Rng {
  uint s;
  public Rng(long seed) { s = unchecked((uint)seed); }

  public double Next() {
    unchecked {
      s += 0x6D2B79F5u;
      uint t = s;
      t = (t ^ (t >> 15)) * (t | 1u);
      t ^= t + (t ^ (t >> 7)) * (t | 61u);
      return (t ^ (t >> 14)) / 4294967296.0;
    }
  }
  public double Range(double a, double b) { return a + (b - a) * Next(); }
  public int Int(int a, int b) { return (int)Math.Floor(a + (double)(b - a + 1) * Next()); }
  // Пустой список даёт значение по умолчанию (в JS — undefined); число всё равно расходуется.
  public T Pick<T>(IList<T> arr) {
    int i = (int)Math.Floor(Next() * arr.Count);
    return i < arr.Count ? arr[i] : default(T);
  }
  public bool Chance(double p) { return Next() < p; }
}

// Словарь со строковым ключом, сохраняющий порядок вставки (как объект JS: от порядка зависят Object.keys и выбор через ГСЧ).
// Отсутствующий ключ читается как default(T), то есть как undefined.
public sealed partial class OMap<T> : IEnumerable<KeyValuePair<string, T>> {
  readonly Dictionary<string, T> map = new Dictionary<string, T>();
  readonly List<string> keys = new List<string>();

  public int Count { get { return keys.Count; } }
  // Живой список ключей: только для чтения. Для изменения — KeysCopy().
  public List<string> Keys { get { return keys; } }
  public List<string> KeysCopy() { return new List<string>(keys); }
  public bool Has(string k) { return k != null && map.ContainsKey(k); }

  public T this[string k] {
    get { T v; return k != null && map.TryGetValue(k, out v) ? v : default(T); }
    set { if (!map.ContainsKey(k)) keys.Add(k); map[k] = value; }
  }
  public void Remove(string k) { if (map.Remove(k)) keys.Remove(k); }
  public void Clear() { map.Clear(); keys.Clear(); }
  public List<T> ValuesList() {
    var o = new List<T>(keys.Count);
    for (int i = 0; i < keys.Count; i++) o.Add(map[keys[i]]);
    return o;
  }
  public OMap<T> Clone() {
    var o = new OMap<T>();
    for (int i = 0; i < keys.Count; i++) o[keys[i]] = map[keys[i]];
    return o;
  }
  public IEnumerator<KeyValuePair<string, T>> GetEnumerator() {
    for (int i = 0; i < keys.Count; i++) yield return new KeyValuePair<string, T>(keys[i], map[keys[i]]);
  }
  IEnumerator IEnumerable.GetEnumerator() { return GetEnumerator(); }
}

public static partial class U {
  public const double PI = Math.PI;
  public const double TAU = Math.PI * 2;

  public static double Clamp(double v, double a, double b) { return v < a ? a : v > b ? b : v; }
  public static double Lerp(double a, double b, double t) { return a + (b - a) * t; }
  public static double Dist2(double ax, double ay, double bx, double by) { return (ax - bx) * (ax - bx) + (ay - by) * (ay - by); }
  public static double Dist(double ax, double ay, double bx, double by) { return Math.Sqrt(Dist2(ax, ay, bx, by)); }
  public static double AngTo(double ax, double ay, double bx, double by) { return U.Atan2(by - ay, bx - ax); }
  public static double AngDiff(double a, double b) { double d = (b - a) % TAU; if (d > PI) d -= TAU; if (d < -PI) d += TAU; return d; }
  public static double Deg(double d) { return d * PI / 180; }
  // Hypot, Sin, Cos, Atan2, Exp — как в V8: JsMath.cs

  // Math.round из JS: половина всегда вверх (Math.Round из .NET — банковское округление).
  public static double Round(double x) { double f = Math.Floor(x); return x - f >= 0.5 ? f + 1 : f; }
  public static int RoundI(double x) { return (int)Round(x); }
  // Math.sign из JS: NaN остаётся NaN (Math.Sign из .NET на NaN бросает исключение).
  public static double Sign(double x) { return double.IsNaN(x) ? x : x > 0 ? 1 : x < 0 ? -1 : x; }
  // Истинность числа в JS: 0 и NaN — ложь.
  public static bool Truthy(double v) { return v != 0 && !double.IsNaN(v); }
  // Аналог «v || d» для чисел.
  public static double Or(double v, double d) { return Truthy(v) ? v : d; }
  // Сравнение для сортировки: разность чисел в JS, NaN считается равенством.
  public static int Cmp(double a, double b) { return a < b ? -1 : a > b ? 1 : 0; }

  // Устойчивая сортировка (Array.prototype.sort в JS устойчива, List.Sort — нет). Слияние: допускает и несогласованный компаратор.
  public static List<T> StableSort<T>(List<T> a, Comparison<T> cmp) {
    if (a.Count < 2) return a;
    var src = a.ToArray();
    var tmp = new T[src.Length];
    MergeSort(src, tmp, 0, src.Length, cmp);
    for (int i = 0; i < src.Length; i++) a[i] = src[i];
    return a;
  }
  static void MergeSort<T>(T[] a, T[] t, int lo, int hi, Comparison<T> cmp) {
    if (hi - lo < 2) return;
    int mid = (lo + hi) / 2;
    MergeSort(a, t, lo, mid, cmp);
    MergeSort(a, t, mid, hi, cmp);
    int i = lo, j = mid, k = lo;
    while (i < mid && j < hi) t[k++] = cmp(a[j], a[i]) < 0 ? a[j++] : a[i++];
    while (i < mid) t[k++] = a[i++];
    while (j < hi) t[k++] = a[j++];
    for (k = lo; k < hi; k++) a[k] = t[k];
  }

  public static T WeightedPick<T>(Rng rng, IList<T> items, Func<T, double> weightFn) {
    double total = 0;
    foreach (var it in items) total += weightFn(it);
    double r = rng.Next() * total;
    foreach (var it in items) { r -= weightFn(it); if (r <= 0) return it; }
    return items[items.Count - 1];
  }

  // ---------- окружение (подменяется в тестах и в Unity) ----------
  public static IRandomSource RandomSource = new SystemRandomSource();
  public static double Random() { return RandomSource.Next(); }
  public static Func<long> NowMs = () => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
  public static Action<string> Warn = (s) => { };
  // Местное время по метке в мс — как new Date(ms).getFullYear()/getMonth()/getDate() в JS. В тестах подменяется фиксированным поясом.
  public static Func<long, DateTime> LocalTime = (ms) => DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;

  // new Date().toISOString().slice(0, 10)
  public static string TodayUtc() {
    return DateTimeOffset.FromUnixTimeMilliseconds(NowMs()).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
  }

  static long uidCounter = -1;
  public static void ResetUid(long v) { uidCounter = v; }
  public static string Uid(string p) {
    if (uidCounter < 0) uidCounter = NowMs() % 100000;
    return (string.IsNullOrEmpty(p) ? "u" : p) + ToBase36(uidCounter++) + ToBase36((long)Math.Floor(Random() * 1e4));
  }
  public static string ToBase36(long v) {
    if (v == 0) return "0";
    const string alpha = "0123456789abcdefghijklmnopqrstuvwxyz";
    var buf = new char[16];
    int i = buf.Length;
    while (v > 0) { buf[--i] = alpha[(int)(v % 36)]; v /= 36; }
    return new string(buf, i, buf.Length - i);
  }

  // Число в строке, как при сложении строки с числом в JS (целое — без дробной части).
  public static string Str(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }
}

// Языки: русский — исходный, ключ перевода равен русской строке.
public static partial class I18n {
  public const string StorageKey = "skyarc2d_lang";
  public static readonly string[] Langs = { "ru", "en", "kk" };
  public static string Lang = "ru";     // без явного выбора (тесты) — русский
  public static readonly Dictionary<string, Dictionary<string, string>> Tables = new Dictionary<string, Dictionary<string, string>>();

  public static string T(string s) {
    Dictionary<string, string> d; string v;
    if (Tables.TryGetValue(Lang, out d) && d.TryGetValue(s, out v) && !string.IsNullOrEmpty(v)) return v;
    return s;
  }
  // Сохранённый выбор, иначе язык системы (ru/kk), иначе английский. Смена языка требует перезагрузки данных.
  public static string Detect(IStorage storage, string systemLang) {
    string saved = null;
    try { saved = storage != null ? storage.Get(StorageKey) : null; } catch (Exception) { return "ru"; }
    if (Array.IndexOf(Langs, saved) >= 0) return saved;
    string nav = (systemLang ?? "");
    if (nav.Length > 2) nav = nav.Substring(0, 2);
    return nav == "ru" || nav == "kk" ? nav : "en";
  }
  public static void SetLang(IStorage storage, string l) {
    try { storage.Set(StorageKey, l); } catch (Exception) { /* как приватный режим браузера */ }
    Lang = l;
  }
}

}
