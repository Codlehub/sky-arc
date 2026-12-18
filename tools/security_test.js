// Атаки на живой сервер (локально): поток кадров и пустых фрагментов WebSocket, не читающий клиент, захват соединений,
// подбор кодов комнат, чужой Origin, обход путей, служебные ключи, огромные и битые тела, подделка X-Forwarded-For.
// Запуск: node tools/security_test.js [путь к coop_server.js]
const net = require('net'), os = require('os'), fs = require('fs'), path = require('path'), crypto = require('crypto');
const { start } = require(path.resolve(process.argv[2] || path.join(__dirname, '../server/coop_server.js')));

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra !== undefined ? ' — ' + extra : '')); if (!ok) fails++; };
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
process.on('uncaughtException', (e) => { check('сервер не падает', false, e.stack); });

function frame(op, data, fin, masked) {
  const b = Buffer.from(data), m = masked === false ? Buffer.alloc(0) : crypto.randomBytes(4);
  const head = b.length < 126 ? Buffer.from([(fin ? 0x80 : 0) | op, (m.length ? 0x80 : 0) | b.length]) : Buffer.from([(fin ? 0x80 : 0) | op, (m.length ? 0x80 : 0) | 126, b.length >> 8, b.length & 255]);
  const out = Buffer.from(b);
  if (m.length) for (let i = 0; i < out.length; i++) out[i] ^= m[i & 3];
  return Buffer.concat([head, m, out]);
}
function ws(port, headers) {
  return new Promise((resolve) => {
    const s = net.connect(port, '127.0.0.1'), c = { s, open: false, closed: false, text: '' };
    s.on('error', () => {}); s.on('close', () => { c.closed = true; resolve(c); });
    s.on('data', (d) => { c.text += d.toString('latin1'); if (!c.open && /101 Switching/.test(c.text)) { c.open = true; resolve(c); } });
    s.write('GET /ws HTTP/1.1\r\nHost: x\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Version: 13\r\nSec-WebSocket-Key: ' + crypto.randomBytes(16).toString('base64') + '\r\n' + (headers || '') + '\r\n');
  });
}
const json = (c, o) => c.s.write(frame(1, JSON.stringify(o), true));

(async () => {
  const mk = (o) => start(Object.assign({ port: 0, dataDir: fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_sec_')), quiet: true, host: '127.0.0.1' }, o));
  const big = { limits: { ws: 1e6, http: 1e6, cloud: 1e6 } };
  let srv = await mk(big), base = 'http://127.0.0.1:' + srv.port;
  const alive = async () => { const t = Date.now(); const r = await fetch(base + '/healthz').catch(() => null); return r && r.status === 200 ? Date.now() - t : -1; };
  const raw = (text) => new Promise((resolve) => { const s = net.connect(srv.port, '127.0.0.1'); let out = ''; s.on('data', (d) => { out += d; }); s.on('error', () => {}); s.on('close', () => resolve(out)); s.write(text); setTimeout(() => s.destroy(), 1500); });

  // ---------- WebSocket ----------
  let c = await ws(srv.port);
  c.s.write(frame(1, 'a', false));
  for (let i = 0; i < 20000 && !c.closed; i++) c.s.write(frame(0, '', false));
  await wait(800);
  check('пустые фрагменты без конца: соединение закрыто, сервер отвечает', c.closed && (await alive()) >= 0);
  c = await ws(srv.port);
  for (let i = 0; i < 5000; i++) json(c, { t: 'create', name: 'x' });
  await wait(800);
  check('поток сообщений: соединение закрыто, комнат не осталось', c.closed && srv.rooms.size === 0, 'комнат ' + srv.rooms.size);
  c = await ws(srv.port); c.s.write(frame(1, '{"t":"create"}', true, false)); await wait(200);
  check('кадр без маски: закрыто', c.closed);
  c = await ws(srv.port, 'Origin: https://evil.example\r\n');
  check('чужой сайт не открывает WebSocket', !c.open);
  for (const bad of ['{', '[]', 'null', '"x"', '{"t":{}}', '{"t":"to","to":"__proto__","d":1}', '{"t":"join","code":{"toString":1}}', '{"t":"join","code":"__proto__"}']) { const k = await ws(srv.port); k.s.write(frame(1, bad, true)); await wait(30); k.s.destroy(); }
  check('битые сообщения: сервер жив', (await alive()) >= 0);
  const many = [];
  for (let i = 0; i < 60; i++) many.push(await ws(srv.port));
  const opened = many.filter((x) => x.open && !x.closed).length;
  check('один адрес не занимает все соединения', opened <= 24, 'открыто ' + opened + ' из 60');
  for (const x of many) x.s.destroy();
  await wait(200);
  const again = await ws(srv.port); check('после закрытия место освобождается', again.open); again.s.destroy();
  let tries = 0, g = await ws(srv.port);
  while (!g.closed && tries < 100) { json(g, { t: 'join', code: 'A' + String(tries).padStart(3, '0'), name: 'x' }); tries++; await wait(15); }
  check('подбор кодов комнат обрывается', g.closed && tries <= 40, 'попыток ' + tries);
  g.s.destroy();
  // хозяин шлёт данные тому, кто их не читает: память не растёт без предела
  const h = await ws(srv.port); json(h, { t: 'create', name: 'h' }); await wait(150);
  const code = (/"code":"(\w{4})"/.exec(h.text) || [])[1], lazy = await ws(srv.port);
  if (code) { json(lazy, { t: 'join', code, name: 'l' }); await wait(150); lazy.s.pause(); }
  const m0 = process.memoryUsage().external + process.memoryUsage().arrayBuffers, blob = 'x'.repeat(60000);
  for (let i = 0; i < 900 && !h.closed; i++) { json(h, { t: 'to', to: 'all', d: blob }); if (i % 60 === 0) await wait(1000); }
  await wait(500);
  const room = code && srv.rooms.get(code);
  check('не читающий клиент отключается', !room || room.clients.size <= 1, 'игроков в комнате ' + (room ? room.clients.size : 0) + ', +' + Math.round((process.memoryUsage().external + process.memoryUsage().arrayBuffers - m0) / 1048576) + ' МБ');
  h.s.destroy(); lazy.s.destroy();

  // ---------- HTTP ----------
  const codeOf = async (p, o) => (await fetch(base + p, o)).status;
  check('служебные ключи в таблице рекордов: не ошибка сервера', (await codeOf('/api/top?board=daily&key=__proto__')) === 200 && (await codeOf('/api/top?board=daily&key=constructor')) === 200);
  const trav = [];
  for (const p of ['/topup/../wallet.js', '/topup%2f..%2fauth.js', '/..%2f..%2fetc/passwd', '/data/scores.json', '/server/auth.js', '/topup.js/../../coop_server.js', '//topup_page.js', '/auth.js']) trav.push(await raw('GET ' + p + ' HTTP/1.1\r\nHost: x\r\nConnection: close\r\n\r\n'));
  check('файлы сервера и данных по адресу не отдаются', trav.every((t) => /^HTTP\/1.1 (404|400)/.test(t)), trav.map((t) => t.slice(9, 12)).join());
  const post = (p, body, headers) => fetch(base + p, { method: 'POST', headers: Object.assign({ 'Content-Type': 'application/json' }, headers), body }).then((r) => r.status, () => 0);
  const bodies = ['', '{', 'null', '[]', '"x"', '{"id":{"a":1},"secret":[]}', '{"__proto__":{"admin":1}}', '{"id":"../../etc","secret":"LMNPQRSTUVWXYZ"}', '{"id":"AAAAAAAAAA","secret":"LMNPQRSTUVWXYZ","save":5}'];
  const codes = [];
  for (const p of ['/api/cloud/save', '/api/cloud/load', '/api/cloud/delete', '/api/wallet/sync', '/api/auth/google', '/api/link/code', '/api/topup/session', '/api/topup/transfer', '/api/topup/status', '/api/purchase', '/api/events', '/api/score']) for (const b of bodies) codes.push(await post(p, b));
  check('битые тела на всех адресах: ни одной ошибки 500', codes.every((x) => x && x !== 500), [...new Set(codes)].sort().join());
  check('прототип объектов не испорчен', ({}).admin === undefined);
  check('огромное тело отклоняется', [413, 0].includes(await post('/api/wallet/sync', 'x'.repeat(3e6))));
  check('чужой сайт не обращается к серверу', (await post('/api/wallet/sync', '{}', { Origin: 'https://evil.example' })) === 403);
  check('сводка без ключа закрыта', (await codeOf('/api/stats')) === 404);
  const pg = await fetch(base + '/topup');
  const hd = (n) => pg.headers.get(n) || '';
  check('страница: защитные заголовки', /default-src 'none'/.test(hd('content-security-policy')) && hd('x-frame-options') === 'DENY' && hd('x-content-type-options') === 'nosniff' && hd('referrer-policy') === 'no-referrer' && !!hd('permissions-policy'));
  await srv.close();

  // ---------- частота запросов ----------
  srv = await mk({}); base = 'http://127.0.0.1:' + srv.port;
  let last = 0;
  for (let i = 0; i < 40; i++) last = await post('/api/cloud/load', JSON.stringify({ id: 'AAAAAAAAAA', secret: 'LMNPQRSTUVWXYZ' }), { 'X-Forwarded-For': '1.2.3.' + i });
  check('подбор секрета ограничен, подделка X-Forwarded-For не помогает', last === 429);
  await srv.close();
  srv = await mk({ trustProxy: 1 }); base = 'http://127.0.0.1:' + srv.port;
  for (let i = 0; i < 40; i++) last = await post('/api/cloud/load', JSON.stringify({ id: 'AAAAAAAAAA', secret: 'LMNPQRSTUVWXYZ' }), { 'X-Forwarded-For': '9.9.9.' + i + ', 2001:db8:1:2:' + i.toString(16) + '::1' });
  check('за прокси: адреса одной сети IPv6 /64 считаются вместе, приписанные клиентом не учитываются', last === 429);
  await srv.close();
  console.log(fails ? 'Ошибок: ' + fails : 'Все проверки безопасности пройдены');
  process.exit(fails ? 1 : 0);
})();
