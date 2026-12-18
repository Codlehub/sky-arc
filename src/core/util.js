// Языки: русский — исходный, ключ перевода равен русской строке. Смена языка перезапускает страницу, прогресс не теряется.
window.SA = window.SA || {};
SA.LANGS = { ru: 'Русский', en: 'English', kk: 'Қазақша' };
SA.lang = (function () {
  try {
    const saved = localStorage.getItem('skyarc2d_lang');
    if (SA.LANGS[saved]) return saved;
    const nav = (navigator.language || '').slice(0, 2);
    return nav === 'ru' || nav === 'kk' ? nav : 'en';
  } catch (e) { return 'ru'; }   // без браузера (тесты) — русский
})();
SA.T = function (s) {
  const d = window.SKY_DATA && window.SKY_DATA.i18n && window.SKY_DATA.i18n[SA.lang];
  return (d && d[s]) || s;
};
// Смена языка перезапускает страницу; из игры (resume) после перезапуска — сразу в хаб к настройкам (main.js, skyarc2d_resume), а не на заставку.
SA.setLang = function (l, resume) {
  try { localStorage.setItem('skyarc2d_lang', l); if (resume) sessionStorage.setItem('skyarc2d_resume', 'lang'); } catch (e) { /* приватный режим */ }
  location.reload();
};

// Общие утилиты. Ядро (src/core) не трогает DOM — его можно 1:1 перенести в C# (см. docs/UNITY_PORT.md).
var SA = window.SA || (window.SA = {});

SA.U = (function () {
  const TAU = Math.PI * 2;
  const clamp = (v, a, b) => (v < a ? a : v > b ? b : v);
  const lerp = (a, b, t) => a + (b - a) * t;
  const dist2 = (ax, ay, bx, by) => (ax - bx) * (ax - bx) + (ay - by) * (ay - by);
  const dist = (ax, ay, bx, by) => Math.sqrt(dist2(ax, ay, bx, by));
  const angTo = (ax, ay, bx, by) => Math.atan2(by - ay, bx - ax);
  const angDiff = (a, b) => { let d = (b - a) % TAU; if (d > Math.PI) d -= TAU; if (d < -Math.PI) d += TAU; return d; };
  const deg = (d) => d * Math.PI / 180;

  // Детерминированный ГСЧ (mulberry32) — одинаковый результат в JS и C#.
  function RNG(seed) {
    let s = seed >>> 0;
    this.next = function () {
      s = (s + 0x6D2B79F5) >>> 0;
      let t = s;
      t = Math.imul(t ^ (t >>> 15), t | 1);
      t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
      return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
    this.range = (a, b) => a + (b - a) * this.next();
    this.int = (a, b) => Math.floor(a + (b - a + 1) * this.next());
    this.pick = (arr) => arr[Math.floor(this.next() * arr.length)];
    this.chance = (p) => this.next() < p;
  }

  function weightedPick(rng, items, weightFn) {
    let total = 0;
    for (const it of items) total += weightFn(it);
    let r = rng.next() * total;
    for (const it of items) { r -= weightFn(it); if (r <= 0) return it; }
    return items[items.length - 1];
  }

  let uidCounter = Date.now() % 100000;
  const uid = (p) => (p || 'u') + (uidCounter++).toString(36) + Math.floor(Math.random() * 1e4).toString(36);

  return { TAU, clamp, lerp, dist, dist2, angTo, angDiff, deg, RNG, weightedPick, uid };
})();
