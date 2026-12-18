// Сервер Sky Arc 2D: комнаты кооператива, таблицы рекордов, облачное сохранение, проверка покупок, аналитика.
// Без внешних зависимостей (Node 18+).
//   node server/coop_server.js            порт 8790 (или PORT=...), данные — server/data (или DATA_DIR=...)
// Все переменные окружения и размещение на хостинге с HTTPS — в server/README.md.
// Мир считает хозяин комнаты; сервер только пересылает сообщения между игроками комнаты (2–4 игрока).
// WebSocket /ws — сообщения JSON:
//   → {t:'create', name}                 ← {t:'joined', code, pid, host:true, players}
//   → {t:'join', code, name}             ← {t:'joined', ...} или {t:'error', msg:'no_room'|'full'|'started'}
//   → {t:'to', to:'host'|'all'|pid, d}   ← получателям {t:'msg', from:pid, d}
//   → {t:'lock', on}                     хозяин закрывает комнату для входа (забег начался)
//   → {t:'leave'}                        ← остальным {t:'players', players}; ушёл хозяин — {t:'closed'}
// HTTP: GET /api/top?board=daily|weekly&key=…   POST /api/score {board, key, name, hero, time, pct}
//   GET  /healthz                                              проверка «сервер жив» для хостинга
//   POST /api/cloud/save {id, secret, lastSaveAt, save}        ← {status:'saved'|'older', lastSaveAt}       (server/cloud.js)
//   POST /api/cloud/load {id, secret, since}                   ← {status:'ok', lastSaveAt, save} | {status:'same'}
//   POST /api/cloud/delete {id, secret}                        ← {status:'deleted'}
//   POST /api/wallet/sync {id, secret, op, base, local}           ← {status:'ok'|'short'|'clamped', balance}  общий zCoin (server/wallet.js)
//   POST /api/auth/google {idToken, id?, secret?}              ← {status:'ok'|'linked'|'created', id, secret, email, name}  вход через Google (server/auth.js)
//   POST /api/link/code {id, secret}                           ← {uid, code, ttl}  UID игрока и одноразовый код для сайта
//   GET  /topup — сайт пополнения; POST /api/topup/session|transfer|status, GET /api/topup/config (server/topup.js)
//   POST /api/purchase {account, sku, purchaseToken, orderId, packageName}
//                                                              ← {status:'verified'|'replay'|'invalid'|'unconfigured'|'pending'} (server/purchases.js)
//   POST /api/events {id, sid, app, plat, lang, sent, ev:[{t, n, p}]}   события и сбои → events-ГГГГ-ММ-ДД.jsonl (server/telemetry.js)
//   GET  /api/stats?days=7                                     сводка; заголовок X-Admin-Key: <ADMIN_KEY>
const http = require('http'), crypto = require('crypto'), fs = require('fs'), path = require('path');
const cloudStore = require('./cloud.js'), playPurchases = require('./purchases.js'), telemetry = require('./telemetry.js'), walletStore = require('./wallet.js'), authStore = require('./auth.js'),
  topupStore = require('./topup.js'), zerdeli = require('./zerdeli.js');

const GUID = '258EAFA5-E914-47DA-95CA-C5AB0DC85B11';
const MAX_FRAME = 512 * 1024, MAX_FRAGS = 64, MAX_QUEUE = 4 * 1024 * 1024, MAX_ROOM = 4, CODE_CHARS = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
// Откуда браузер может обращаться к серверу (CORS). Приложение — всегда: Capacitor отдаёт страницу с https://localhost
// (Android) или capacitor://localhost (iOS). Если CORS_ORIGINS не задан — ещё страница с диска (file://) и локальная сеть:
// для разработки и игры по Wi-Fi.
const APP_ORIGIN = ['https://localhost', 'http://localhost', 'capacitor://localhost'];
const LOCAL_ORIGIN = /^https?:\/\/(localhost|127\.0\.0\.1|\[::1\]|10\.\d+\.\d+\.\d+|192\.168\.\d+\.\d+|172\.(1[6-9]|2\d|3[01])\.\d+\.\d+)(:\d+)?$/;
// запросов с одного адреса (IP): в минуту, новых учётных записей облака — в час
const LIMITS = { http: 600, score: 30, cloud: 60, cloudNew: 30, topup: 30, purchase: 30, events: 120, auth: 10, ws: 60, join: 20 };
// WebSocket: соединений с одного адреса и сообщений в секунду с одного соединения (игра шлёт до 30)
const WS_PER_IP = 24, WS_MSGS = 120;
const csv = (s) => String(s || '').split(',').map((x) => x.trim()).filter(Boolean);
const sha = (s) => crypto.createHash('sha256').update(String(s)).digest();
const safeEq = (a, b) => crypto.timingSafeEqual(sha(a), sha(b));   // сравнение секретов за постоянное время

function start(opts) {
  opts = opts || {};
  const env = process.env;
  try { process.umask(0o077); } catch (e) { /* в worker нельзя */ }   // файлы данных читает только пользователь сервера
  const port = opts.port !== undefined ? opts.port : +(env.PORT || 8790);
  const dataDir = path.resolve(opts.dataDir || env.DATA_DIR || path.join(__dirname, 'data'));
  const file = opts.file || path.join(dataDir, 'scores.json');
  const log = opts.quiet ? () => {} : (...a) => console.log(new Date().toTimeString().slice(0, 8), ...a);
  const adminKey = String(opts.adminKey !== undefined ? opts.adminKey : env.ADMIN_KEY || '');
  const origins = csv(opts.origins !== undefined ? opts.origins : env.CORS_ORIGINS).map((s) => s.replace(/\/+$/, ''));
  const trustProxy = +(opts.trustProxy !== undefined ? opts.trustProxy : env.TRUST_PROXY || 0) || 0;
  const rateScale = opts.rateScale !== undefined ? +opts.rateScale : env.RATE_LIMIT !== undefined ? +env.RATE_LIMIT : 1;   // 0 — без ограничения частоты
  const limits = Object.assign({}, LIMITS, opts.limits);
  const maxConns = +(opts.maxConns || env.MAX_CONNS || 2000);

  const cloud = cloudStore({ dataDir, maxBytes: (+(opts.cloudMaxKb || env.CLOUD_MAX_KB) || 512) * 1024, maxAccounts: +env.CLOUD_MAX_ACCOUNTS || 0 });
  const play = playPurchases(Object.assign({
    dataDir, log, keyFile: env.PLAY_KEY_FILE || '', keyJson: env.PLAY_KEY_JSON || '',
    packages: csv(env.PLAY_PACKAGE), skus: csv(env.PLAY_SKUS), apiBase: env.PLAY_API_BASE || '',
  }, opts.play));
  // общий zCoin: WALLET_STRICT=1 — плюс только по подтверждённым покупкам и дневному пределу наград (WALLET_EARN_DAY, по умолчанию 100)
  const packsEnv = {}; for (const p of csv(env.WALLET_PACKS)) { const [k, v] = p.split(':'); if (k && +v > 0) packsEnv[k] = +v; }
  const wallet = walletStore(Object.assign({ dataDir, strict: env.WALLET_STRICT === '1', earnPerDay: env.WALLET_EARN_DAY !== undefined ? +env.WALLET_EARN_DAY : undefined, packs: packsEnv }, opts.wallet));
  // вход через Google: OAuth client ID игры (веб и Android) — GOOGLE_CLIENT_IDS через запятую
  const auth = authStore(Object.assign({ dataDir, log, cloud, clientIds: csv(env.GOOGLE_CLIENT_IDS), key: env.AUTH_KEY }, opts.auth));
  // пополнение zCoin с сайта: включено, только когда заданы адрес, имя и секрет сервера «Зердели»
  const topup = topupStore(Object.assign({
    dataDir, cloud, wallet, log, rate: +env.TOPUP_RATE, min: +env.TOPUP_MIN, max: +env.TOPUP_MAX, dayMax: +env.TOPUP_DAY,
    source: zerdeli({ url: env.ZERDELI_API_URL, partner: env.ZERDELI_PARTNER, secret: env.ZERDELI_SECRET }),
  }, opts.topup));
  const tm = telemetry(Object.assign({ dataDir, log, maxFileMb: +env.EVENTS_MAX_MB || 0, keepDays: +env.EVENTS_KEEP_DAYS || 0 }, opts.telemetry));

  // ---------- таблицы рекордов ----------
  let scores = { daily: {}, weekly: {} }, dirty = false;
  try { scores = Object.assign(scores, JSON.parse(fs.readFileSync(file, 'utf8'))); } catch (e) { /* первый запуск */ }
  function saveScores() {
    if (!dirty) return;
    dirty = false;
    try { fs.mkdirSync(path.dirname(file), { recursive: true }); fs.writeFileSync(file, JSON.stringify(scores)); } catch (e) { log('не удалось сохранить рекорды', e.message); }
  }
  const saveTimer = setInterval(saveScores, 2000);
  // дневной рейтинг — по времени (меньше лучше), недельный — по прибавке к награде, при равенстве — по времени
  const better = (board, a, b) => board === 'weekly' ? (a.pct !== b.pct ? a.pct > b.pct : a.time < b.time) : a.time < b.time;
  const sorted = (board, list) => list.slice().sort((a, b) => (better(board, a, b) ? -1 : better(board, b, a) ? 1 : 0));
  function submit(o) {
    const board = o.board === 'weekly' ? 'weekly' : o.board === 'daily' ? 'daily' : null;
    const key = String(o.key || '').replace(/[^0-9]/g, '').slice(0, 8);
    const name = String(o.name || '').replace(/[<>"&]/g, '').trim().slice(0, 16);
    const time = Math.round(+o.time), pct = Math.round(+o.pct || 0), hero = String(o.hero || '').replace(/[^a-z_]/g, '').slice(0, 16);
    if (!board || !key || !name || !(time >= 10 && time <= 7200) || !(pct >= 0 && pct <= 400)) return { err: 'bad' };
    const list = scores[board][key] || (scores[board][key] = []);
    const row = { name, hero, time, pct, at: Date.now() };
    const i = list.findIndex((r) => r.name === name);
    if (i >= 0 && !better(board, row, list[i])) return { ok: true, best: false, place: sorted(board, list).findIndex((r) => r.name === name) + 1 };
    if (i >= 0) list.splice(i, 1);
    list.push(row);
    scores[board][key] = sorted(board, list).slice(0, 100);
    // старые дни и недели не храним
    const keys = Object.keys(scores[board]).sort();
    while (keys.length > (board === 'daily' ? 40 : 12)) delete scores[board][keys.shift()];
    dirty = true;
    return { ok: true, best: true, place: scores[board][key].findIndex((r) => r.name === name) + 1 };
  }
  function top(board, key, n) {
    const list = ((scores[board === 'weekly' ? 'weekly' : 'daily'] || {})[String(key || '').replace(/[^0-9]/g, '')] || []);
    return list.slice(0, Math.max(1, Math.min(50, n || 10))).map((r) => ({ name: r.name, hero: r.hero, time: r.time, pct: r.pct }));
  }

  // ---------- защита: откуда запрос, как часто, какого размера ----------
  // CORS_ORIGINS=https://game.example.com,… — приложение и только эти страницы; * — любые; не задано — приложение, диск и локальная сеть.
  // Запросы без заголовка Origin (не из браузера) проходят всегда.
  const originOk = (o) => !o || APP_ORIGIN.includes(o) || (origins.length ? origins.includes('*') || origins.includes(o) : o === 'null' || o === 'file://' || LOCAL_ORIGIN.test(o));
  // за обратным прокси адрес игрока — в X-Forwarded-For; верим заголовку, только если задано число своих прокси (TRUST_PROXY=1)
  function ipOf(req) {
    const xf = trustProxy ? csv(req.headers['x-forwarded-for']) : [];
    const ip = (xf.length ? xf[Math.max(0, xf.length - trustProxy)] : req.socket.remoteAddress) || '?';
    return /:.*:/.test(ip) && !/^::ffff:/i.test(ip) ? net6(ip) : ip;
  }
  // IPv6: у одного абонента целая сеть /64 — ограничения считаются на неё
  function net6(ip) {
    const [a, b] = ip.split('%')[0].split('::'), h = a ? a.split(':') : [], t = b ? b.split(':') : [];
    const full = b === undefined ? h : h.concat(Array(Math.max(0, 8 - h.length - t.length)).fill('0'), t);
    return full.slice(0, 4).map((x) => parseInt(x, 16) || 0).map((n) => n.toString(16)).join(':') + '::/64';
  }
  const hits = new Map();
  function over(ip, bucket, win) {
    if (!rateScale) return false;
    const k = bucket + ' ' + ip, now = Date.now();
    let h = hits.get(k);
    if (!h && hits.size > 200000) return true;   // под атакой с множества адресов память не растёт
    if (!h || h.until <= now) hits.set(k, h = { n: 0, until: now + (win || 60000) });
    return ++h.n > limits[bucket] * rateScale;
  }
  // после нескольких неверных секретов адрес минуту не обслуживается там, где нужен секрет, — подбор не ускорить
  const locked = (ip) => { const h = hits.get('auth ' + ip); return !!rateScale && !!h && h.until > Date.now() && h.n >= limits.auth * rateScale; };
  const sweepTimer = setInterval(() => { const now = Date.now(); for (const [k, h] of hits) if (h.until <= now) hits.delete(k); }, 60000);

  // ---------- HTTP ----------
  const json = (res, code, obj) => {
    const h = { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store', 'X-Content-Type-Options': 'nosniff' };
    if (res.origin) Object.assign(h, { 'Access-Control-Allow-Origin': res.origin, Vary: 'Origin', 'Access-Control-Allow-Methods': 'GET, POST, OPTIONS', 'Access-Control-Allow-Headers': 'Content-Type, Authorization, X-Admin-Key', 'Access-Control-Max-Age': '86400' });
    if (code === 429) h['Retry-After'] = '60';
    res.writeHead(code, h);
    res.end(JSON.stringify(obj));
  };
  // сайт пополнения: без внешних файлов и встроенных скриптов, в чужую рамку не вставляется
  const PAGES = { '/topup': ['topup.html', 'text/html'], '/topup.css': ['topup.css', 'text/css'], '/topup.js': ['topup_page.js', 'text/javascript'] };
  function page(res, f) {
    res.writeHead(200, {
      'Content-Type': f[1] + '; charset=utf-8', 'Cache-Control': 'no-cache', 'X-Content-Type-Options': 'nosniff', 'Referrer-Policy': 'no-referrer',
      'Content-Security-Policy': "default-src 'none'; script-src 'self'; style-src 'self'; connect-src 'self'; img-src 'self' data:; base-uri 'none'; form-action 'none'; frame-ancestors 'none'",
      'X-Frame-Options': 'DENY', 'Cross-Origin-Opener-Policy': 'same-origin', 'Cross-Origin-Resource-Policy': 'same-origin', 'Permissions-Policy': 'camera=(), microphone=(), geolocation=(), payment=()',
    });
    res.end(fs.readFileSync(path.join(__dirname, f[0])));
  }
  const tooMany = (res) => json(res, 429, { err: 'rate' });
  // Тело запроса — не больше max байт: лишнее не копится, ответ — 413; намного больше — соединение обрывается.
  function readBody(req, res, max) {
    return new Promise((resolve) => {
      const hard = max * 4 + (1 << 20), parts = [];
      let size = 0;
      if (+req.headers['content-length'] > hard) { req.destroy(); return resolve(null); }
      req.on('data', (d) => { size += d.length; if (size > hard) req.destroy(); else if (size <= max) parts.push(d); });
      req.on('end', () => { if (size > max) { json(res, 413, { err: 'too_big', max }); resolve(null); } else resolve(Buffer.concat(parts).toString('utf8')); });
      req.on('error', () => resolve(null));
      req.on('close', () => resolve(null));
    });
  }
  // POST: предел тела (байт), ограничение частоты, нужен ли секрет, обработчик → { code, body }
  const posts = {
    '/api/score': { max: 4096, rate: 'score', run: (o) => { const r = submit(o); return { code: r.err ? 400 : 200, body: r }; } },
    '/api/cloud/save': { max: cloud.maxBytes * 2 + 4096, rate: 'cloud', secret: true, run: (o, ip) => cloud.save(o, () => !over(ip, 'cloudNew', 3600000)) },
    '/api/cloud/load': { max: 4096, rate: 'cloud', secret: true, run: (o) => cloud.load(o) },
    '/api/cloud/delete': { max: 4096, rate: 'cloud', secret: true, run: (o) => { const r = cloud.remove(o); if (r.code === 200) { wallet.remove(o.id); auth.unlink(o.id); topup.unlink(o.id); } return r; } },
    '/api/wallet/sync': { max: 4096, rate: 'cloud', secret: true, run: (o) => wallet.sync(o, cloud.check) },
    '/api/link/code': { max: 4096, rate: 'cloud', secret: true, run: (o) => topup.code(o) },
    '/api/topup/session': { max: 1024, rate: 'topup', secret: true, run: (o) => topup.session(o) },
    '/api/topup/transfer': { max: 1024, rate: 'topup', run: (o) => topup.transfer(o) },
    '/api/topup/status': { max: 1024, rate: 'topup', run: (o) => topup.status(o) },
    '/api/auth/google': { max: 8192, rate: 'cloud', run: (o) => auth.google(o) },
    // подтверждённая покупка разрешает прибавить её zCoin в общем кошельке (строгий режим)
    '/api/purchase': { max: 8192, rate: 'purchase', run: (o) => Promise.resolve(play.verify(o)).then((r) => { if (r.body && r.body.status === 'verified' && !r.body.again) wallet.credit(String(o.account || ''), String(o.sku || '')); return r; }) },
    '/api/events': { max: 65536, rate: 'events', run: (o) => tm.ingest(o) },
  };
  function handle(req, res) {
    let u;
    try { u = new URL(req.url, 'http://x'); } catch (e) { res.writeHead(400); res.end(); return; }
    const origin = req.headers.origin, ip = ipOf(req), p = u.pathname;
    // сайт пополнения отдаёт этот же сервер: его страница обращается к своему адресу
    const own = () => { try { return new URL(origin).host === req.headers.host; } catch (e) { return false; } };
    res.origin = origin && (originOk(origin) || (p.startsWith('/api/topup/') && own())) ? (origins.includes('*') ? '*' : origin) : '';
    if (p === '/healthz') return json(res, 200, { ok: true, uptime: Math.round(process.uptime()) });
    if (origin && !res.origin) return json(res, 403, { err: 'origin' });
    if (req.method === 'OPTIONS') return json(res, 204, {});
    if (over(ip, 'http')) return tooMany(res);
    if (req.method === 'GET' && PAGES[p]) return page(res, PAGES[p]);
    if (p === '/api/topup/config' && req.method === 'GET') return json(res, 200, topup.config());
    if (p === '/api/health') return json(res, 200, { ok: true, rooms: rooms.size });
    if (p === '/api/top' && req.method === 'GET') return json(res, 200, { board: u.searchParams.get('board'), key: u.searchParams.get('key'), top: top(u.searchParams.get('board'), u.searchParams.get('key'), +u.searchParams.get('n')) });
    if (p === '/api/stats' && req.method === 'GET') {
      if (!adminKey) return json(res, 404, { err: 'disabled' });
      if (locked(ip)) return tooMany(res);
      const key = String(req.headers['x-admin-key'] || String(req.headers.authorization || '').replace(/^Bearer\s+/i, ''));
      if (!key || !safeEq(key, adminKey)) { over(ip, 'auth'); return json(res, 403, { err: 'auth' }); }
      return json(res, 200, tm.stats(u.searchParams.get('days')));
    }
    const route = req.method === 'POST' && posts[p];
    if (!route) return json(res, 404, { err: 'not_found' });
    if (over(ip, route.rate) || (route.secret && locked(ip))) return tooMany(res);
    readBody(req, res, route.max).then((text) => {
      if (text === null) return;
      let o;
      try { o = JSON.parse(text); } catch (e) { o = null; }
      if (!o || typeof o !== 'object') return json(res, 400, { err: 'json' });
      return Promise.resolve(route.run(o, ip)).then((r) => { if (r.code === 403) over(ip, 'auth'); json(res, r.code, r.body); });
    }).catch((e) => { log('ошибка запроса', p, e && e.message); if (!res.headersSent) json(res, 500, { err: 'server' }); });
  }
  const server = http.createServer((req, res) => {
    try { handle(req, res); } catch (e) { log('ошибка запроса', req.url, e && e.message); if (!res.headersSent) json(res, 500, { err: 'server' }); }
  });
  server.maxConnections = maxConns * 2; server.keepAliveTimeout = 65000;
  server.requestTimeout = 60000; server.headersTimeout = 20000;   // медленные и оборванные запросы не держат соединения

  // ---------- WebSocket (RFC 6455, только то, что нужно игре) ----------
  const rooms = new Map(), conns = new Set(), perIp = new Map();
  let nextId = 1;
  function frame(op, payload) {
    const len = payload.length;
    let head;
    if (len < 126) { head = Buffer.alloc(2); head[1] = len; }
    else if (len < 65536) { head = Buffer.alloc(4); head[1] = 126; head.writeUInt16BE(len, 2); }
    else { head = Buffer.alloc(10); head[1] = 127; head.writeBigUInt64BE(BigInt(len), 2); }
    head[0] = 0x80 | op;
    return Buffer.concat([head, payload]);
  }
  // не читающий клиент не копит память сервера: очередь больше MAX_QUEUE — соединение закрывается
  function sendTo(c, obj) { if (c.open) { if (c.socket.writableLength > MAX_QUEUE) return drop(c); try { c.socket.write(frame(1, Buffer.from(JSON.stringify(obj), 'utf8'))); } catch (e) { drop(c); } } }
  function drop(c) {
    if (!c.open) return;
    c.open = false; conns.delete(c);
    const n = (perIp.get(c.ip) || 1) - 1; if (n > 0) perIp.set(c.ip, n); else perIp.delete(c.ip);
    try { c.socket.destroy(); } catch (e) { /* уже закрыт */ }
    leaveRoom(c);
  }
  function parse(c) {
    for (;;) {
      const b = c.buf;
      if (b.length < 2) return;
      const fin = (b[0] & 0x80) !== 0, op = b[0] & 0x0f, masked = (b[1] & 0x80) !== 0;
      let len = b[1] & 0x7f, off = 2;
      if (len === 126) { if (b.length < 4) return; len = b.readUInt16BE(2); off = 4; }
      else if (len === 127) { if (b.length < 10) return; const big = b.readBigUInt64BE(2); if (big > BigInt(MAX_FRAME)) return drop(c); len = Number(big); off = 10; }
      if (len > MAX_FRAME || !masked) return drop(c);   // клиент обязан маскировать кадры
      if (b.length < off + 4 + len) return;
      const mask = b.subarray(off, off + 4), data = Buffer.from(b.subarray(off + 4, off + 4 + len));
      for (let i = 0; i < data.length; i++) data[i] ^= mask[i & 3];
      c.buf = b.subarray(off + 4 + len);
      c.seen = Date.now();
      if (c.seen - c.sec >= 1000) { c.sec = c.seen; c.n = 0; }
      if (rateScale && ++c.n > WS_MSGS * rateScale) return drop(c);   // поток кадров
      if (op === 8) { try { c.socket.write(frame(8, Buffer.alloc(0))); } catch (e) { /* нет связи */ } return drop(c); }
      if (op === 9) { try { c.socket.write(frame(10, data)); } catch (e) { return drop(c); } continue; }
      if (op === 10) continue;
      if (op === 1 || op === 2) c.frag = [data];
      else if (op === 0 && c.frag) c.frag.push(data);
      else continue;
      if (c.frag.length > MAX_FRAGS) return drop(c);
      if (c.frag.reduce((s, x) => s + x.length, 0) > MAX_FRAME) return drop(c);
      if (fin) { const text = Buffer.concat(c.frag).toString('utf8'); c.frag = null; onText(c, text); }
    }
  }
  server.on('upgrade', (req, socket) => {
    socket.on('error', () => socket.destroy());
    const key = req.headers['sec-websocket-key'], ip = ipOf(req);
    if (!key || !/websocket/i.test(req.headers.upgrade || '') || !originOk(req.headers.origin) || conns.size >= maxConns || over(ip, 'ws') || (rateScale && (perIp.get(ip) || 0) >= WS_PER_IP * rateScale)) { socket.destroy(); return; }
    const accept = crypto.createHash('sha1').update(key + GUID).digest('base64');
    socket.write('HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: ' + accept + '\r\n\r\n');
    socket.setNoDelay(true);
    const c = { id: nextId++, socket, buf: Buffer.alloc(0), frag: null, open: true, room: null, name: '', seen: Date.now(), ip, sec: 0, n: 0 };
    conns.add(c); perIp.set(ip, (perIp.get(ip) || 0) + 1);
    // ошибка в разборе чужих данных закрывает только это соединение
    socket.on('data', (d) => { try { c.buf = c.buf.length ? Buffer.concat([c.buf, d]) : d; parse(c); } catch (e) { log('ошибка сообщения', e && e.message); drop(c); } });
    socket.on('end', () => drop(c));   // после upgrade сокет полуоткрыт: без этого ушедшие висели бы до минуты
    socket.on('close', () => drop(c));
    socket.on('error', () => drop(c));
  });
  // молчащих дольше минуты отключаем, остальным — ping
  const pingTimer = setInterval(() => {
    for (const c of [...conns]) {
      if (Date.now() - c.seen > 60000) drop(c);
      else try { c.socket.write(frame(9, Buffer.alloc(0))); } catch (e) { drop(c); }
    }
  }, 20000);

  // ---------- комнаты ----------
  const playersOf = (r) => [...r.clients.values()].map((c) => ({ pid: c.id, name: c.name, host: c === r.host }));
  function newCode() {
    for (let k = 0; k < 1000; k++) {
      let s = '';
      for (let i = 0; i < 4; i++) s += CODE_CHARS[crypto.randomInt(CODE_CHARS.length)];
      if (!rooms.has(s)) return s;
    }
    return null;
  }
  function leaveRoom(c) {
    const r = c.room;
    if (!r) return;
    c.room = null;
    r.clients.delete(c.id);
    if (r.host === c) {   // хозяин ушёл — комната закрывается
      for (const o of r.clients.values()) { o.room = null; sendTo(o, { t: 'closed', reason: 'host_left' }); }
      rooms.delete(r.code);
      log('комната', r.code, 'закрыта');
      return;
    }
    for (const o of r.clients.values()) sendTo(o, { t: 'players', players: playersOf(r), left: c.id });
  }
  function onText(c, text) {
    let m;
    try { m = JSON.parse(text); } catch (e) { return; }
    if (!m || typeof m.t !== 'string') return;
    const name = (s) => (typeof s === 'string' ? s : '').replace(/[<>"&]/g, '').trim().slice(0, 16) || 'Игрок';
    switch (m.t) {
      case 'create': {
        leaveRoom(c);
        const code = newCode();
        if (!code) return sendTo(c, { t: 'error', msg: 'busy' });
        const r = { code, host: c, clients: new Map([[c.id, c]]), locked: false, created: Date.now() };
        rooms.set(code, r);
        c.room = r; c.name = name(m.name);
        sendTo(c, { t: 'joined', code, pid: c.id, host: true, players: playersOf(r) });
        log('комната', code, 'создана');
        break;
      }
      case 'join': {
        const r = rooms.get(typeof m.code === 'string' ? m.code.toUpperCase().trim() : '');
        if (!r && over(c.ip, 'join')) return drop(c);   // подбор кодов чужих комнат
        if (!r) return sendTo(c, { t: 'error', msg: 'no_room' });
        if (r.locked) return sendTo(c, { t: 'error', msg: 'started' });
        if (r.clients.size >= MAX_ROOM && !r.clients.has(c.id)) return sendTo(c, { t: 'error', msg: 'full' });
        if (c.room !== r) leaveRoom(c);
        c.room = r; c.name = name(m.name);
        r.clients.set(c.id, c);
        sendTo(c, { t: 'joined', code: r.code, pid: c.id, host: false, players: playersOf(r) });
        for (const o of r.clients.values()) if (o !== c) sendTo(o, { t: 'players', players: playersOf(r), joined: c.id });
        break;
      }
      case 'lock': if (c.room && c.room.host === c) c.room.locked = !!m.on; break;
      case 'leave': leaveRoom(c); break;
      case 'to': {
        const r = c.room;
        if (!r) return;
        const out = { t: 'msg', from: c.id, d: m.d };
        if (m.to === 'host') sendTo(r.host, out);
        else if (m.to === 'all') { for (const o of r.clients.values()) if (o !== c) sendTo(o, out); }
        else { const o = r.clients.get(+m.to); if (o) sendTo(o, out); }
        break;
      }
      case 'ping': sendTo(c, { t: 'pong', at: m.at }); break;
    }
  }

  return new Promise((resolve) => {
    server.listen(port, opts.host || env.HOST || '0.0.0.0', () => {
      log('Sky Arc 2D: сервер кооператива и рекордов на порту', server.address().port);
      log('Данные: ' + dataDir + ' · проверка покупок Google Play: ' + (play.configured ? 'включена' : 'не настроена') + ' · вход через Google: ' + (auth.configured ? 'включён' : 'не настроен') + ' · пополнение с сайта: ' + (topup.enabled ? 'включено' : 'не подключено') + ' · сводка /api/stats: ' + (adminKey ? 'под ключом' : 'выключена'));
      // адрес, который вводят на телефонах (кристалл → «Кооп» → «Сервер»): телефоны — в той же Wi-Fi-сети
      const ips = [];
      for (const list of Object.values(require('os').networkInterfaces())) for (const a of list || []) if (a.family === 'IPv4' && !a.internal && !a.address.startsWith('169.254.')) ips.push(a.address);
      log(ips.length ? 'Адрес для телефонов: ' + ips.map((ip) => 'http://' + ip + ':' + server.address().port).join('  или  ') : 'Компьютер не подключён к сети — телефоны не смогут подключиться');
      log('Окно не закрывайте, пока идёт игра. Остановить сервер — Ctrl+C.');
      resolve({
        server, port: server.address().port, rooms, submit, top, dataDir, topup,
        close: () => new Promise((res) => {
          topup.close(); clearInterval(saveTimer); clearInterval(pingTimer); clearInterval(sweepTimer);
          saveScores();   // рекорды последних секунд — на диск
          for (const c of [...conns]) drop(c);
          server.close(() => res());
          if (server.closeAllConnections) server.closeAllConnections();
        }),
      });
    });
  });
}

module.exports = { start };
// хостинг останавливает сервер сигналом SIGTERM (Ctrl+C — SIGINT): сохранить рекорды и выйти
if (require.main === module) start().then((h) => { for (const s of ['SIGTERM', 'SIGINT']) process.on(s, () => { setTimeout(() => process.exit(0), 3000).unref(); h.close().then(() => process.exit(0)); }); });
