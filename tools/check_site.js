// Проверка размещённого сервера снаружи (только безобидные запросы): node tools/check_site.js https://game.example.com
const tls = require('tls');
const base = String(process.argv[2] || '').replace(/\/+$/, '');
if (!/^https:\/\/[a-z0-9.-]+$/i.test(base)) { console.log('Нужен адрес: node tools/check_site.js https://game.example.com'); process.exit(2); }
const host = new URL(base).hostname;
let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra !== undefined ? ' — ' + extra : '')); if (!ok) fails++; };
const get = (p, o) => fetch(base + p, Object.assign({ redirect: 'manual', signal: AbortSignal.timeout(15000) }, o));
const post = (p, o, h) => get(p, { method: 'POST', headers: Object.assign({ 'Content-Type': 'application/json' }, h), body: JSON.stringify(o) });
const handshake = (opt) => new Promise((r) => { const s = tls.connect(Object.assign({ host, port: 443, servername: host }, opt), () => { r({ proto: s.getProtocol(), cert: s.getPeerCertificate() }); s.end(); }); s.on('error', () => r(null)); s.setTimeout(10000, () => { s.destroy(); r(null); }); });
(async () => {
  const t = await handshake({});
  check('сертификат действителен', !!t, t && t.proto + ', до ' + t.cert.valid_to);
  check('старый TLS 1.1 не принимается', !(await handshake({ minVersion: 'TLSv1', maxVersion: 'TLSv1.1', ciphers: 'DEFAULT@SECLEVEL=0' })));
  const r = await fetch('http://' + host + '/topup', { redirect: 'manual' }).catch(() => null);
  check('http переводит на https', r && r.status >= 301 && r.status <= 308 && /^https:/.test(r.headers.get('location') || ''));
  const pg = await get('/topup'), h = (n) => pg.headers.get(n) || '';
  check('страница открывается', pg.status === 200);
  check('HSTS, CSP, запрет рамок и подмены типа', /max-age=\d{7,}/.test(h('strict-transport-security')) && /default-src 'none'/.test(h('content-security-policy')) && h('x-frame-options') === 'DENY' && h('x-content-type-options') === 'nosniff');
  check('сервер не называет себя', !h('server') && !h('x-powered-by'));
  const cfg = await (await get('/api/topup/config')).json();
  console.log('     пополнение: ' + (cfg.enabled ? 'включено' : 'не подключено'));
  for (const p of ['/auth.js', '/coop_server.js', '/data/scores.json', '/.env', '/.git/config', '/topup%2f..%2fauth.js']) check('закрыто: ' + p, (await get(p)).status === 404);
  check('сводка без ключа закрыта', [403, 404].includes((await get('/api/stats')).status));
  check('чужой сайт не обращается', (await post('/api/wallet/sync', {}, { Origin: 'https://evil.example' })).status === 403);
  check('своя страница обращается', (await post('/api/topup/status', {}, { Origin: base })).status === 401);
  check('домашний адрес разработки закрыт', (await post('/api/wallet/sync', {}, { Origin: 'http://192.168.0.5:8765' })).status === 403);
  const direct = await fetch('http://' + host + ':8790/healthz', { signal: AbortSignal.timeout(5000) }).then(() => true, () => false);
  check('порт игры наружу закрыт', !direct);
  console.log(fails ? 'Ошибок: ' + fails : 'Сайт размещён правильно');
  process.exit(fails ? 1 : 0);
})().catch((e) => { console.log('FAIL ' + (e && e.message)); process.exit(1); });
