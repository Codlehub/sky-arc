// Аналитика и отчёты о сбоях: события копятся в очереди и уходят на сервер игры пачками (POST /api/events) —
// раз в ~30 с и при сворачивании игры (sendBeacon, иначе fetch keepalive). Нет связи — очередь ждёт в хранилище,
// но не растёт без конца: лишние старые события отбрасываются.
// Личных данных нет: случайный номер установки, версия игры, платформа, язык; из текста сбоев убираются пути к файлам.
// Аналитика выключена (в конфиге или игроком) либо не задан адрес сервера — ничего не копится и не отправляется.
SA.Telemetry = (function () {
  const KEY = 'skyarc2d_tm', QKEY = 'skyarc2d_tmq', BATCH = 50, MAX_ERRORS = 20, BODY_MAX = 30000, IDLE_GAP = 30 * 60000;
  // отметка сборки из адреса скрипта (?v=…) — версия по умолчанию
  const stamp = (function () { try { const m = /[?&]v=([\w.-]+)/.exec(document.currentScript.src); return m ? m[1] : ''; } catch (e) { return ''; } })();
  let cfg = null, me = null, queue = [], flying = [], sid = '', timer = 0, fails = 0, skip = 0, hooked = false;
  let errSeen = {}, errCount = 0, activeMs = 0, shownAt = 0, hiddenAt = 0;

  function hex(n) {
    const a = new Uint8Array(n), c = typeof crypto !== 'undefined' ? crypto : null;
    if (c && c.getRandomValues) c.getRandomValues(a); else for (let i = 0; i < n; i++) a[i] = Math.floor(Math.random() * 256);
    let s = '';
    for (let i = 0; i < n; i++) s += (a[i] < 16 ? '0' : '') + a[i].toString(16);
    return s;
  }
  const cut = (s, n) => (s.length > n ? s.slice(0, n) : s);
  const read = (k) => { try { return JSON.parse(cfg.storage.get(k) || 'null'); } catch (e) { return null; } };
  const write = (k, v) => { try { cfg.storage.set(k, v === null ? '' : JSON.stringify(v)); } catch (e) { /* хранилище недоступно */ } };
  const available = () => !!(cfg && cfg.enabled && cfg.server);
  const on = () => available() && !(me && me.off);
  const online = () => !(typeof navigator !== 'undefined' && navigator.onLine === false);
  const hidden = () => typeof document !== 'undefined' && !!document.hidden;

  // Адреса файлов игры — без адреса страницы: у страницы с диска (file://) в нём имя пользователя компьютера.
  function scrub(s) {
    return String(s).replace(/(?:file|https?|capacitor|ionic):\/\/[^\s)]+/g, (u) => {
      const q = u.replace(/\?[^:\s)]*/, ''), i = Math.max(q.lastIndexOf('/src/'), q.lastIndexOf('/data/'));
      return i >= 0 ? q.slice(i + 1) : q.slice(q.replace(/:\d+(?::\d+)?$/, '').lastIndexOf('/') + 1);
    });
  }
  // система и браузер без модели устройства: «Android 14; Chrome 126»
  function env() {
    const ua = (typeof navigator !== 'undefined' && navigator.userAgent) || '';
    const os = /Android \d+/.exec(ua) || /iPhone|iPad|Windows|Mac OS X|Linux/.exec(ua), br = /(?:Chrome|Firefox|Version)\/\d+/.exec(ua);
    return [os ? os[0] : '', br ? br[0].replace('/', ' ') : ''].filter(Boolean).join('; ');
  }
  // поля события: числа, да/нет и короткие строки
  function props(p) {
    const o = {};
    let n = 0;
    for (const k in p || {}) {
      const v = p[k];
      if (n >= 20) break;
      if (typeof v === 'number' ? isFinite(v) : typeof v === 'boolean') o[k] = v;
      else if (typeof v === 'string') o[k] = cut(v, k === 'stack' ? 1500 : 200);
      else continue;
      n++;
    }
    return o;
  }

  function add(name, p) {
    queue.push({ t: Date.now(), n: String(name), p: props(p), s: sid });
    if (queue.length > cfg.maxQueue) queue = queue.filter((e) => flying.includes(e)).concat(queue.filter((e) => !flying.includes(e)).slice(-cfg.maxQueue));
    write(QKEY, queue);
  }
  // Событие игры: name — латиницей ('run_start'), props — плоский объект { level: '1.3', time: 95 }.
  function event(name, p) { try { if (on()) add(name, p); } catch (e) { /* аналитика не должна мешать игре */ } }
  // Сбой: Error или текст. Одинаковые сбои за запуск отправляются один раз, всего за запуск — не больше 20 разных.
  function error(err, src) {
    try {
      if (!on()) return;
      const msg = cut(scrub(err && err.message !== undefined ? err.message : err), 200), stack = err && err.stack ? cut(scrub(err.stack), 1500) : '';
      const sig = msg + '|' + (stack.split('\n')[1] || '');
      if (errSeen[sig] || errCount >= MAX_ERRORS) return;
      errSeen[sig] = 1; errCount++;
      add('error', { msg, stack, src: src || 'manual', env: env() });
    } catch (e) { /* аналитика не должна мешать игре */ }
  }

  const pack = (part) => JSON.stringify({ v: 1, id: me.id, sid, app: cfg.appVersion, plat: cfg.platform, lang: SA.lang || '', sent: Date.now(), ev: part });
  function drop(part) { queue = queue.filter((e) => !part.includes(e)); write(QKEY, queue); }
  // Обычная отправка: пачка уходит из очереди, только когда сервер её принял. Тип text/plain — без лишнего предварительного запроса (CORS).
  function flush() {
    try {
      if (!on() || flying.length || !queue.length || !online()) return Promise.resolve(false);
      if (skip > 0) { skip--; return Promise.resolve(false); }   // после неудач — реже
      const part = flying = queue.slice(0, BATCH);
      return fetch(cfg.server + '/api/events', { method: 'POST', headers: { 'Content-Type': 'text/plain' }, body: pack(part) }).then((r) => {
        // 4xx (кроме 429) — пачку сервер не примет и при повторе: не держим её
        if (!r.ok && !(r.status >= 400 && r.status < 500 && r.status !== 429)) throw new Error('http ' + r.status);
        drop(part); fails = 0;
        return r.ok;
      }).catch(() => { fails++; skip = Math.min(8, fails); return false; }).then((ok) => { flying = []; return ok; });
    } catch (e) { flying = []; return Promise.resolve(false); }
  }
  // Игра сворачивается: ответа ждать некогда — sendBeacon (или fetch keepalive) доставит пачку и после закрытия страницы.
  function flushNow() {
    try {
      if (!on() || !online()) return;
      let part = queue.filter((e) => !flying.includes(e)).slice(0, BATCH);
      if (!part.length) return;
      let body = pack(part);
      while (body.length > BODY_MAX && part.length > 1) { part = part.slice(0, part.length >> 1); body = pack(part); }
      const url = cfg.server + '/api/events';
      let sent = false;
      try { sent = typeof navigator !== 'undefined' && !!navigator.sendBeacon && navigator.sendBeacon(url, body); } catch (e) { sent = false; }
      if (sent) return drop(part);
      fetch(url, { method: 'POST', headers: { 'Content-Type': 'text/plain' }, body, keepalive: true }).then((r) => { if (r.ok) drop(part); }, () => {});
    } catch (e) { /* аналитика не должна мешать игре */ }
  }

  // Сеанс: от запуска (или возврата после получаса в фоне) до сворачивания; dur — секунды на экране.
  function newSession() { sid = hex(8); activeMs = 0; shownAt = hidden() ? 0 : Date.now(); errSeen = {}; errCount = 0; event('session_start', {}); }
  function onHide() {
    if (!shownAt) return;
    activeMs += Date.now() - shownAt; shownAt = 0; hiddenAt = Date.now();
    event('session_end', { dur: Math.round(activeMs / 1000) });
    flushNow();
  }
  function onShow() {
    if (shownAt) return;
    if (hiddenAt && Date.now() - hiddenAt > IDLE_GAP && on()) newSession();
    shownAt = Date.now();
  }
  function hook() {
    if (hooked || typeof window === 'undefined' || !window.addEventListener) return;
    hooked = true;
    window.addEventListener('error', (e) => error(e.error || e.message || 'error', 'onerror'));
    window.addEventListener('unhandledrejection', (e) => error(e.reason === undefined ? 'unhandledrejection' : e.reason, 'promise'));
    window.addEventListener('pagehide', onHide);
    if (typeof document !== 'undefined' && document.addEventListener) document.addEventListener('visibilitychange', () => (document.hidden ? onHide() : onShow()));
  }
  function run() {
    if (!me || !me.id) { me = { id: hex(16), off: cfg.optIn }; write(KEY, me); }   // optIn — только с согласия игрока (игра для детей)
    queue = (read(QKEY) || []).filter((e) => e && typeof e.n === 'string').slice(-cfg.maxQueue);
    newSession();
    if (!timer) timer = setInterval(flush, cfg.batchSec * 1000);
  }
  function stop() {
    if (timer) { clearInterval(timer); timer = 0; }
    queue = []; flying = [];
    if (cfg) write(QKEY, null);
  }

  // o: { server — адрес (пусто — аналитика выключена), enabled — включена ли в конфиге (systems.json → telemetry.enabled),
  //      appVersion, platform — 'android' | 'web', storage — {get, set} }.
  function init(o) {
    try {
      o = o || {};
      if (timer) { clearInterval(timer); timer = 0; }
      cfg = { server: String(o.server || '').trim().replace(/\/+$/, ''), enabled: !!o.enabled, optIn: !!o.optIn, appVersion: cut(String(o.appVersion || stamp), 24), platform: cut(String(o.platform || 'web'), 16),
        storage: o.storage || SA.Storage, batchSec: o.batchSec || 30, maxQueue: o.maxQueue || 200 };
      queue = []; flying = []; fails = 0; skip = 0;
      me = read(KEY);
      hook();
      if (on()) run(); else if (cfg.storage.get(QKEY)) write(QKEY, null);   // выключено — прежняя очередь не хранится
    } catch (e) { /* аналитика не должна мешать игре */ }
  }
  // Выбор игрока (окно настроек); запоминается на устройстве. Выключение стирает неотправленные события.
  function setEnabled(v) {
    try {
      if (!cfg) return;
      const was = on();
      me = Object.assign({}, me, { off: !v }); write(KEY, me);
      if (on() && !was) run(); else if (!on() && was) stop();
    } catch (e) { /* аналитика не должна мешать игре */ }
  }

  return { init, event, error, flush, setEnabled, enabled: on, available, queued: () => queue.length };
})();
