// Проверка пополнения zCoin с сайта: сервер (server/topup.js, wallet.grant) через HTTP и адаптер server/zerdeli.js
// против поддельного сервера «Зердели» (проверяет подпись, умеет отказывать, молчать и терять ответы).
// Запуск: node tools/topup_test.js
//   node tools/topup_test.js --demo   сайт с поддельным «Зердели» на http://127.0.0.1:8795/topup — посмотреть страницу
const path = require('path'), os = require('os'), fs = require('fs'), http = require('http'), crypto = require('crypto');
const { start } = require('../server/coop_server.js');
const zerdeli = require('../server/zerdeli.js');

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra !== undefined ? ' — ' + extra : '')); if (!ok) fails++; };
const SECRET = 'test-secret-only';

// поддельный «Зердели»: счета, одноразовые коды, идемпотентность по txId
function fakeZerdeli() {
  const z = { coins: { zuser1: 500, zuser2: 100000 }, code: { zuser1: 'Z111', zuser2: 'Z222' }, tx: {}, mode: '', debits: 0, badSig: 0 };
  z.server = http.createServer((req, res) => {
    let text = '';
    req.on('data', (d) => { text += d; });
    req.on('end', () => {
      const out = (code, o) => { res.writeHead(code, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(o)); };
      const sig = crypto.createHmac('sha256', SECRET).update(req.headers['x-timestamp'] + '.' + text).digest('hex');
      if (sig !== req.headers['x-signature']) { z.badSig++; return out(401, {}); }
      const m = JSON.parse(text);
      if (req.url === '/status') return z.mode === 'down' ? out(500, {}) : out(200, z.tx[m.txId] || { status: 'not_found' });
      if (z.mode === 'down') return out(500, {});
      if (!z.tx[m.txId]) {
        if (!(m.uid in z.coins)) z.tx[m.txId] = { status: 'declined', reason: 'not_found' };
        else if (z.code[m.uid] !== m.code) z.tx[m.txId] = { status: 'declined', reason: 'bad_code' };
        else if (z.coins[m.uid] < m.amount) z.tx[m.txId] = { status: 'declined', reason: 'insufficient' };
        else { z.coins[m.uid] -= m.amount; z.debits++; z.tx[m.txId] = { status: 'ok' }; }
      }
      if (z.mode === 'lost') return req.socket.destroy();   // списал, но ответ потерялся
      out(200, z.tx[m.txId]);
    });
  });
  return new Promise((r) => z.server.listen(0, '127.0.0.1', () => { z.url = 'http://127.0.0.1:' + z.server.address().port; r(z); }));
}
const ID1 = 'ABCDEFGHJK', S1 = 'LMNPQRSTUVWXYZ', ID2 = 'BBCDEFGHJK', S2 = 'MMNPQRSTUVWXYZ';
const newTx = () => crypto.randomBytes(16).toString('hex');

(async () => {
  const z = await fakeZerdeli(), source = zerdeli({ url: z.url, partner: 'skyarc', secret: SECRET, timeout: 2000 });
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_topup_'));
  let clock = Date.now();
  const opts = (extra) => ({ port: 0, dataDir, quiet: true, rateScale: 0, topup: Object.assign({ source, max: 1000, dayMax: 1500, now: () => clock }, extra) });
  const demo = process.argv.includes('--demo');
  let srv = await start(demo ? Object.assign(opts({ now: Date.now }), { port: 8795, host: '127.0.0.1' }) : opts()), base = 'http://127.0.0.1:' + srv.port;
  const post = (p, o, headers) => fetch(base + p, { method: 'POST', headers: Object.assign({ 'Content-Type': 'application/json' }, headers), body: JSON.stringify(o) }).then(async (r) => ({ code: r.status, j: await r.json() }));
  const save = (id, secret) => post('/api/cloud/save', { id, secret, lastSaveAt: Date.now(), save: '{}' });
  if (demo) {
    await save(ID1, S1);
    const c = (await post('/api/link/code', { id: ID1, secret: S1 })).j;
    console.log('Сайт: ' + base + '/topup   игра: UID ' + c.uid + ', код ' + c.code + '   «Зердели» (поддельное): zuser1 / Z111, 500 монет');
    return;
  }
  const wallet = (id, secret, b, l) => post('/api/wallet/sync', { id, secret, op: newTx(), base: b, local: l }).then((r) => r.j.balance);
  const login = async (id, secret) => { const c = (await post('/api/link/code', { id, secret })).j; return (await post('/api/topup/session', { uid: c.uid, code: c.code })).j; };
  try {
    // ---------- UID и коды ----------
    check('код: без записи в облаке не выдаётся', (await post('/api/link/code', { id: ID1, secret: S1 })).code === 403);
    await save(ID1, S1); await save(ID2, S2);
    check('код: чужой секрет — отказ', (await post('/api/link/code', { id: ID1, secret: S2 })).code === 403);
    const c1 = (await post('/api/link/code', { id: ID1, secret: S1 })).j, c1b = (await post('/api/link/code', { id: ID1, secret: S1 })).j, c2 = (await post('/api/link/code', { id: ID2, secret: S2 })).j;
    check('UID: 9 цифр, постоянный, у каждого свой', /^[1-9]\d{8}$/.test(c1.uid) && c1.uid === c1b.uid && c1.uid !== c2.uid, c1.uid);
    if (c1.code !== c1b.code) check('код: новый отменяет прежний', (await post('/api/topup/session', { uid: c1.uid, code: c1.code })).code === 403);
    check('код: от другого игрока не подходит', c1b.code === c2.code || (await post('/api/topup/session', { uid: c1.uid, code: c2.code })).code === 403);
    const s1 = (await post('/api/topup/session', { uid: c1.uid, code: c1b.code })).j;
    check('вход на сайт по UID и коду', /^[0-9a-f]{64}$/.test(s1.token) && s1.uid === c1.uid);
    check('код: второй раз не работает', (await post('/api/topup/session', { uid: c1.uid, code: c1b.code })).code === 403);
    const c3 = (await post('/api/link/code', { id: ID2, secret: S2 })).j, wrong = c3.code === '000000' ? '000001' : '000000';
    for (let i = 0; i < 5; i++) await post('/api/topup/session', { uid: c3.uid, code: wrong });
    check('код: после 5 неверных попыток сгорает', (await post('/api/topup/session', { uid: c3.uid, code: c3.code })).code === 403);
    const c4 = (await post('/api/link/code', { id: ID2, secret: S2 })).j;
    clock += 11 * 60000;
    check('код: через 10 минут не работает', (await post('/api/topup/session', { uid: c4.uid, code: c4.code })).code === 403);
    clock -= 11 * 60000;

    // ---------- перевод ----------
    const send = (o) => post('/api/topup/transfer', Object.assign({ token: s1.token, tx: newTx(), zuid: 'zuser1', zcode: 'Z111', amount: 100 }, o));
    check('перевод: без входа — отказ', (await send({ token: 'x' })).code === 401);
    await wallet(ID1, S1, 0, 40);
    const tx1 = newTx(), r1 = await send({ tx: tx1 });
    check('перевод: списано в «Зердели», начислено в игре', r1.j.state === 'done' && z.coins.zuser1 === 400, JSON.stringify(r1.j));
    check('игра: устройство видит zCoin при обмене', (await wallet(ID1, S1, 40, 40)) === 140);
    const r1b = await send({ tx: tx1 });
    check('повтор того же перевода ничего не меняет', r1b.j.state === 'done' && z.coins.zuser1 === 400 && (await wallet(ID1, S1, 140, 140)) === 140);
    const s2 = await login(ID2, S2);
    check('чужой номер перевода не виден', (await send({ token: s2.token, tx: tx1 })).code === 409);
    check('отказы «Зердели»: код, UID, нехватка', (await send({ zcode: 'Z999' })).j.reason === 'bad_code' && (await send({ zuid: 'nobody' })).j.reason === 'not_found' && (await send({ amount: 999 })).j.reason === 'insufficient');
    check('после отказов баланс не изменился', (await wallet(ID1, S1, 140, 140)) === 140 && z.coins.zuser1 === 400);
    const bads = [];
    for (const a of [0, -5, 1.5, 1001, '100', null]) bads.push((await send({ amount: a })).code);
    check('сумма: ноль, минус, дробь, больше предела, не число — отказ', bads.every((c) => c === 400), bads.join());
    const z2 = { token: s2.token, zuid: 'zuser2', zcode: 'Z222' };
    check('первый перевод игроку без кошелька', (await send(Object.assign({ amount: 1000 }, z2))).j.state === 'done');
    check('он прибавляется к zCoin устройства при первом обмене', (await wallet(ID2, S2, 0, 7)) === 1007);
    check('дневной предел', (await send(Object.assign({ amount: 600 }, z2))).j.err === 'day');

    const s9 = await (async () => { await save('CBCDEFGHJK', 'NMNPQRSTUVWXYZ'); return login('CBCDEFGHJK', 'NMNPQRSTUVWXYZ'); })();
    const z9 = { token: s9.token, zuid: 'zuser9', zcode: 'AAAA' };
    for (let i = 0; i < 5; i++) await send(Object.assign({}, z9));
    const before9 = Object.keys(z.tx).length;
    check('подбор чужого кода «Зердели»: после 5 отказов запросы к ним прекращаются', (await send(z9)).code === 429 && (await send(Object.assign({}, z2, { zuid: 'zuser9' }))).code === 429 && Object.keys(z.tx).length === before9);

    // ---------- сбои ----------
    z.mode = 'lost';
    const tx2 = newTx(), r2 = await send({ tx: tx2, amount: 50 });
    check('ответ потерян: перевод проверяется, не начислен', r2.j.state === 'pending' && (await wallet(ID1, S1, 140, 140)) === 140 && z.coins.zuser1 === 350);
    z.mode = '';
    const r2b = await send({ tx: tx2, amount: 50 });
    check('повтор страницы не списывает второй раз', r2b.j.state === 'pending' && z.coins.zuser1 === 350);
    await srv.close();
    srv = await start(opts()); base = 'http://127.0.0.1:' + srv.port;
    clock += 60000; await srv.topup.tick();
    check('после перезапуска сервера перевод доведён: начислен один раз', (await wallet(ID1, S1, 140, 140)) === 190 && z.coins.zuser1 === 350);
    await srv.topup.tick();
    check('повторная сверка не начисляет', (await wallet(ID1, S1, 190, 190)) === 190);
    const s3 = await login(ID1, S1);
    z.mode = 'down';
    const tx3 = newTx(), r3 = await send({ token: s3.token, tx: tx3 });
    z.mode = '';
    check('«Зердели» недоступно: исход неизвестен', r3.j.state === 'pending');
    clock += 40000; await srv.topup.tick();
    const st1 = (await post('/api/topup/status', { token: s3.token, tx: tx3 })).j.transfer.state;
    clock += 10 * 60000; await srv.topup.tick();
    const st2 = (await post('/api/topup/status', { token: s3.token, tx: tx3 })).j.transfer;
    check('списания не было: сразу не закрывается, позже — «не выполнен»', st1 === 'pending' && st2.state === 'failed' && st2.reason === 'no_debit' && z.coins.zuser1 === 350, st1 + ' → ' + st2.state);
    const tx4 = newTx(), f = path.join(dataDir, 'topup', 'tx', tx4 + '.json');   // сервер упал между списанием и начислением
    fs.writeFileSync(f, JSON.stringify({ tx: tx4, id: ID1, uid: s3.uid, zuid: 'zuser1', amount: 5, zc: 5, state: 'paid', at: clock }));
    await srv.close();
    srv = await start(opts()); base = 'http://127.0.0.1:' + srv.port;
    await srv.topup.tick(); await srv.topup.tick();
    check('сбой между списанием и начислением: доначислено один раз', (await wallet(ID1, S1, 190, 190)) === 195);
    const all = fs.readdirSync(path.join(dataDir, 'topup', 'tx')).map((n) => fs.readFileSync(path.join(dataDir, 'topup', 'tx', n), 'utf8')).join();
    check('код «Зердели» на диск не попадает', !/Z111|Z222|Z999/.test(all));
    check('подпись: неверный секрет — отказ без списания', (await zerdeli({ url: z.url, partner: 'skyarc', secret: 'wrong', timeout: 2000 }).debit({ txId: newTx(), uid: 'zuser1', code: 'Z111', amount: 1 })).reason === 'config' && z.coins.zuser1 === 350);
    check('адаптер: обычный http наружу не допускается', !zerdeli({ url: 'http://example.com', partner: 'a', secret: 'b' }).configured);

    // ---------- сайт ----------
    const pg = await fetch(base + '/topup'), html = await pg.text();
    check('страница отдаётся с запретом чужих скриптов и рамок', pg.status === 200 && /script-src 'self'/.test(pg.headers.get('content-security-policy')) && /frame-ancestors 'none'/.test(pg.headers.get('content-security-policy')) && !/<script>|onclick=|style="/.test(html));
    check('страница: свой адрес допускается, чужой — нет', (await post('/api/topup/status', { token: 'x' }, { Origin: base })).code === 401 && (await post('/api/topup/status', { token: 'x' }, { Origin: 'https://evil.example' })).code === 403);
    await srv.close();
    srv = await start({ port: 0, dataDir, quiet: true, rateScale: 0 }); base = 'http://127.0.0.1:' + srv.port;
    const cfg = await fetch(base + '/api/topup/config').then((r) => r.json());
    check('без подключённого «Зердели» пополнение выключено', cfg.enabled === false && (await post('/api/topup/session', { uid: '123456789', code: '000000' })).code === 503 && (await send({})).code === 503);
  } catch (e) {
    console.log('FAIL исключение: ' + (e && e.stack || e)); fails++;
  } finally {
    await srv.close(); z.server.close(); if (z.server.closeAllConnections) z.server.closeAllConnections();
  }
  console.log(fails ? 'Ошибок: ' + fails : 'Все проверки пополнения пройдены');
  process.exit(fails ? 1 : 0);
})();
