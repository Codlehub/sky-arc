// Проверка покупок на сервере: POST /api/purchase (server/purchases.js) с заглушкой Google (выдача токена доступа по JWT
// и purchases.products.get) и клиент — SA.Payments.playProvider с проверяющим (src/platform/payments.js) и заглушкой плагина.
// Запуск: node tools/purchase_test.js  (всё на свободных портах, данные — во временном каталоге)
const http = require('http'), path = require('path'), os = require('os'), fs = require('fs'), vm = require('vm'), crypto = require('crypto');
const { start } = require('../server/coop_server.js');
const ROOT = path.join(__dirname, '..');

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const settle = (ms) => new Promise((r) => setTimeout(r, ms || 60));
const PKG = 'com.skyarc.game', EMAIL = 'checker@skyarc-test.iam.gserviceaccount.com', SCOPE = 'https://www.googleapis.com/auth/androidpublisher';

// Заглушка Google: /token меняет подписанный JWT на токен доступа, дальше — purchases.products.get.
function googleStub(publicKey) {
  const g = { tokenCalls: 0, apiCalls: 0, purchases: {}, down: false, revoke: false, denied: false, claims: null, badJwt: 0 };
  const server = http.createServer((req, res) => {
    let body = '';
    req.on('data', (d) => { body += d; });
    req.on('end', () => {
      const send = (code, o) => { res.writeHead(code, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(o)); };
      if (req.url === '/token' && req.method === 'POST') {
        g.tokenCalls++;
        const q = new URLSearchParams(body), [h, p, sig] = String(q.get('assertion')).split('.');
        let ok = false;
        try {
          const head = JSON.parse(Buffer.from(h, 'base64url')), c = g.claims = JSON.parse(Buffer.from(p, 'base64url')), now = Date.now() / 1000;
          ok = q.get('grant_type') === 'urn:ietf:params:oauth:grant-type:jwt-bearer' && head.alg === 'RS256' && c.iss === EMAIL && c.scope === SCOPE && c.aud === g.url + '/token'
            && Math.abs(c.iat - now) < 60 && c.exp - c.iat <= 3600 && c.exp > now && crypto.createVerify('RSA-SHA256').update(h + '.' + p).verify(publicKey, sig, 'base64url');
        } catch (e) { ok = false; }
        if (!ok) { g.badJwt++; return send(400, { error: 'invalid_grant' }); }
        return send(200, { access_token: 'access-' + g.tokenCalls, expires_in: 3600, token_type: 'Bearer' });
      }
      const m = /^\/androidpublisher\/v3\/applications\/([^/]+)\/purchases\/products\/([^/]+)\/tokens\/([^/]+)$/.exec(req.url);
      if (!m || req.method !== 'GET') return send(404, {});
      g.apiCalls++;
      if (g.down) return send(503, { error: { code: 503 } });
      if (g.revoke || req.headers.authorization !== 'Bearer access-' + g.tokenCalls) { g.revoke = false; return send(401, { error: { code: 401 } }); }
      if (g.denied) return send(403, { error: { code: 403, message: 'The current user has insufficient permissions' } });
      const [pkg, sku, tok] = m.slice(1).map(decodeURIComponent), p = g.purchases[tok];
      if (!p || pkg !== PKG || p.sku !== sku) return send(/^garbage/.test(tok) ? 400 : 404, { error: { code: 404 } });
      send(200, { kind: 'androidpublisher#productPurchase', purchaseState: p.state || 0, consumptionState: p.consumed ? 1 : 0, orderId: p.orderId, acknowledgementState: 0, purchaseType: p.test ? 0 : undefined });
    });
  });
  return new Promise((resolve) => server.listen(0, '127.0.0.1', () => { g.url = 'http://127.0.0.1:' + server.address().port; g.close = () => new Promise((r) => { server.close(r); server.closeAllConnections(); }); resolve(g); }));
}

(async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_purchase_test_'));
  const { publicKey, privateKey } = crypto.generateKeyPairSync('rsa', { modulusLength: 2048 });
  const google = await googleStub(publicKey);
  const key = { type: 'service_account', client_email: EMAIL, private_key_id: 'k1', private_key: privateKey.export({ type: 'pkcs8', format: 'pem' }), token_uri: google.url + '/token' };
  const keyFile = path.join(dir, 'service-account.json');
  fs.writeFileSync(keyFile, JSON.stringify(key));
  const servers = [];
  const server = async (o) => { const s = await start(Object.assign({ port: 0, quiet: true }, o)); servers.push(s); s.url = 'http://127.0.0.1:' + s.port; return s; };
  const ask = (s, o) => fetch(s.url + '/api/purchase', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(o) }).then(async (r) => Object.assign({ code: r.status }, await r.json()));
  const buyAt = (tok, sku, extra) => { const orderId = 'GPA.' + tok.replace('token-', 'order-'); google.purchases[tok] = Object.assign({ sku, orderId }, extra); return { account: 'ACC1', sku, purchaseToken: tok, orderId, packageName: PKG }; };
  try {
    // ---------- сервер ----------
    const bare = await server({ dataDir: path.join(dir, 'bare'), play: { keyFile: '', keyJson: '' } });
    const un = await ask(bare, buyAt('token-unconf', 'zcoin_100'));
    check('сервер без ключа Google: «не настроено», Google не спрашивают', un.code === 200 && un.status === 'unconfigured' && google.apiCalls === 0);

    const srv = await server({ dataDir: path.join(dir, 'main'), play: { keyFile, apiBase: google.url }, limits: { purchase: 1000 } });
    const o1 = buyAt('token-0001', 'zcoin_550', { test: true });
    const v1 = await ask(srv, o1);
    check('настоящая покупка подтверждается', v1.code === 200 && v1.status === 'verified' && v1.orderId === 'GPA.order-0001', JSON.stringify(v1));
    check('токен доступа получен по JWT, подписанному ключом сервисного аккаунта (RS256)', google.tokenCalls === 1 && google.badJwt === 0 && google.claims.iss === EMAIL && google.claims.scope === SCOPE);
    const calls = google.apiCalls;
    const again = await ask(srv, o1);
    check('повтор с того же устройства — тот же ответ, без запроса к Google', again.status === 'verified' && again.again === true && google.apiCalls === calls);
    const replay = await ask(srv, Object.assign({}, o1, { account: 'ACC2' }));
    check('тот же токен от другой учётной записи — повтор', replay.status === 'replay' && google.apiCalls === calls);
    const jr = fs.readFileSync(path.join(dir, 'main', 'purchases.jsonl'), 'utf8');
    check('журнал: строка на токен, сам токен — хэшем', jr.trim().split('\n').length === 1 && !jr.includes('token-0001') && JSON.parse(jr).account === 'ACC1' && JSON.parse(jr).test === true);

    const fake = await ask(srv, { account: 'ACC1', sku: 'zcoin_100', purchaseToken: 'token-fake-0001', orderId: 'GPA.fake', packageName: PKG });
    const garbage = await ask(srv, { account: 'ACC1', sku: 'zcoin_100', purchaseToken: 'garbage-token', packageName: PKG });
    check('токен, которого Google не знает, — недействителен', fake.status === 'invalid' && garbage.status === 'invalid');
    const canceled = await ask(srv, buyAt('token-canceled', 'zcoin_100', { state: 1 })), pending = await ask(srv, buyAt('token-pending', 'zcoin_100', { state: 2 }));
    check('отменённая покупка — недействительна, неоплаченная — «ждёт»', canceled.status === 'invalid' && pending.status === 'pending');
    const consumed = await ask(srv, buyAt('token-consumed', 'zcoin_100', { consumed: true }));
    check('уже закрытая (consume) покупка, которой нет в журнале, — повтор', consumed.status === 'replay');
    const wrongSku = await ask(srv, Object.assign(buyAt('token-sku', 'zcoin_100'), { sku: 'zcoin_7000' }));
    check('токен дешёвого пака не проходит как дорогой', wrongSku.status === 'invalid');
    const c2 = google.apiCalls;
    const wrongPkg = await ask(srv, Object.assign(buyAt('token-pkg', 'zcoin_100'), { packageName: 'com.other.app' })), noTok = await ask(srv, { account: 'ACC1', sku: 'zcoin_100' });
    check('чужое приложение и запрос без токена отклоняются сразу', wrongPkg.status === 'invalid' && noTok.status === 'invalid' && google.apiCalls === c2);
    const noPkg = await ask(srv, Object.assign(buyAt('token-nopkg', 'zcoin_100'), { packageName: '' }));
    check('имя приложения можно не передавать — берётся из настроек сервера', noPkg.status === 'verified');

    google.down = true;
    const o2 = buyAt('token-0002', 'zcoin_100');
    const down = await ask(srv, o2);
    check('Google недоступен — ошибка 503, покупка не отклонена', down.code === 503 && down.status === 'error' && down.reason === 'google_unavailable');
    google.down = false;
    const t0 = google.tokenCalls;
    const up = await ask(srv, o2);
    check('Google снова доступен — та же покупка подтверждается; токен доступа не запрашивается заново', up.status === 'verified' && google.tokenCalls === t0 && t0 === 1);
    google.revoke = true;
    const rev = await ask(srv, buyAt('token-0003', 'zcoin_100'));
    check('токен доступа отозван раньше срока — берётся новый', rev.status === 'verified' && google.tokenCalls === 2);
    google.denied = true;
    const den = await ask(srv, buyAt('token-0004', 'zcoin_100'));
    google.denied = false;
    check('у сервисного аккаунта нет прав — ошибка 503 (не «недействительна»)', den.code === 503 && den.reason === 'google_auth');

    // журнал переживает перезапуск сервера
    const srv2 = await server({ dataDir: path.join(dir, 'main'), play: { keyFile, apiBase: google.url } });
    const c3 = google.apiCalls;
    const r2 = await ask(srv2, Object.assign({}, o1, { account: 'ACC9' })), a2 = await ask(srv2, o1);
    check('после перезапуска сервера журнал на месте', r2.status === 'replay' && a2.status === 'verified' && google.apiCalls === c3);
    // ключ — содержимым в переменной (base64), сломанный ключ, ограничение частоты
    const srv3 = await server({ dataDir: path.join(dir, 'b64'), play: { keyFile: '', keyJson: Buffer.from(JSON.stringify(key)).toString('base64'), apiBase: google.url, skus: ['zcoin_100'] } });
    const b64 = await ask(srv3, buyAt('token-0005', 'zcoin_100')), offList = await ask(srv3, buyAt('token-0006', 'zcoin_550'));
    check('ключ можно передать содержимым (base64); товар не из списка PLAY_SKUS отклоняется', b64.status === 'verified' && offList.status === 'invalid');
    fs.writeFileSync(path.join(dir, 'broken.json'), '{"client_email":');
    const srv4 = await server({ dataDir: path.join(dir, 'broken'), play: { keyFile: path.join(dir, 'broken.json'), apiBase: google.url }, limits: { purchase: 2 } });
    const br = await ask(srv4, buyAt('token-0007', 'zcoin_100')), br2 = await ask(srv4, buyAt('token-0008', 'zcoin_100')), br3 = await ask(srv4, buyAt('token-0009', 'zcoin_100'));
    check('ключ задан, но не читается — ошибка 503, а не «не настроено»', br.code === 503 && br.reason === 'google_auth' && br2.code === 503);
    check('частота проверок с одного адреса ограничена', br3.code === 429);

    // ---------- клиент: playProvider с проверкой ----------
    const ctx = { console: { warn() {}, log() {} }, fetch, AbortController, clearTimeout, SA: {} }, retries = [];
    ctx.setTimeout = (fn, ms) => (ms >= 30000 ? retries.push(fn) : setTimeout(fn, ms));   // повтор проверки (30 с и больше) запускаем вручную
    ctx.window = ctx; vm.createContext(ctx);
    vm.runInContext(fs.readFileSync(path.join(ROOT, 'src/platform/payments.js'), 'utf8'), ctx, { filename: 'src/platform/payments.js' });
    const Pay = ctx.SA.Payments, packs = [{ sku: 'zcoin_100', zc: 100 }, { sku: 'zcoin_550', zc: 550 }];
    const owned = [], consumed2 = [], delivered = [];
    let n = 100, hacked = false, updates = 0;
    const plugin = {
      getProducts: async () => ({ products: packs.map((p) => ({ identifier: p.sku, priceString: p.zc + ' ₸' })) }),
      getPurchases: async () => ({ purchases: owned.slice() }),
      // hacked — взломанный магазин на устройстве: «покупка прошла», но Google о ней не знает
      purchaseProduct: async (a) => { const tok = 'token-app-' + (++n), t = { productIdentifier: a.productIdentifier, orderId: 'GPA.' + tok, purchaseToken: tok, purchaseState: '1' }; if (!hacked) google.purchases[tok] = { sku: a.productIdentifier, orderId: t.orderId }; owned.push(t); return t; },
      consumePurchase: async (a) => { consumed2.push(a.purchaseToken); const i = owned.findIndex((t) => t.purchaseToken === a.purchaseToken); if (i >= 0) owned.splice(i, 1); if (google.purchases[a.purchaseToken]) google.purchases[a.purchaseToken].consumed = true; },
    };
    // «игра»: выдать и только потом закрыть заказ
    const give = (o) => { if (!delivered.includes(o.orderId)) delivered.push(o.orderId); Pay.finish(o.orderId); };
    const restore = () => { const list = Pay.pending(); list.forEach(give); return list.length; };
    const buy = (sku) => Pay.purchase(sku).then((r) => { if (r.status === 'ok') give(r); return r; });
    let target = srv.url;
    check('проверяющий без адреса сервера не создаётся (поведение как раньше)', Pay.serverVerifier({ server: '' }) === null && typeof Pay.serverVerifier({ server: srv.url }) === 'function');
    const verify = (o) => Pay.serverVerifier({ server: target, account: () => 'DEVICE0001', packageName: PKG })(o);

    // до запуска: оплачено, но игра закрылась до выдачи
    google.purchases['token-app-old'] = { sku: 'zcoin_100', orderId: 'GPA.old' };
    owned.push({ productIdentifier: 'zcoin_100', orderId: 'GPA.old', purchaseToken: 'token-app-old', purchaseState: '1' });
    Pay.use(Pay.playProvider(packs, plugin, verify), () => { updates++; restore(); });
    await settle();
    check('клиент: незавершённая покупка при запуске выдаётся после проверки', delivered.includes('GPA.old') && consumed2.includes('token-app-old') && updates >= 1);
    const b1 = await buy('zcoin_550');
    await settle();
    check('клиент: покупка проверена сервером, выдана и закрыта', b1.status === 'ok' && delivered.includes(b1.orderId) && consumed2.includes('token-app-101') && Pay.pending().length === 0);
    check('журнал сервера: покупка записана на учётную запись устройства', fs.readFileSync(path.join(dir, 'main', 'purchases.jsonl'), 'utf8').includes('"account":"DEVICE0001"'));

    hacked = true;
    const b2 = await buy('zcoin_550');
    hacked = false;
    await Pay.refresh();
    check('клиент: поддельная покупка не выдаётся и не закрывается', b2.status === 'error' && b2.reason === 'rejected' && !delivered.includes('GPA.token-app-102') && !consumed2.includes('token-app-102') && restore() === 0);

    // сервер недоступен: заказ остаётся незавершённым и проверяется при следующей синхронизации
    target = 'http://127.0.0.1:1';
    const b3 = await buy('zcoin_100');
    check('клиент: сервер недоступен — заказ не выдан и не закрыт у Google', b3.status === 'pending' && b3.reason === 'verify' && delivered.length === 2 && !consumed2.includes('token-app-103') && owned.some((t) => t.purchaseToken === 'token-app-103') && Pay.pending().length === 0);
    await Pay.refresh();
    check('клиент: пока сервера нет, синхронизация заказ не выдаёт; назначен повтор', restore() === 0 && retries.length === 1);
    target = srv.url;
    retries.shift()();   // сработал таймер повтора
    await settle(200);
    check('клиент: сервер вернулся — заказ проверен и выдан при следующей синхронизации', delivered.includes('GPA.token-app-103') && consumed2.includes('token-app-103') && delivered.length === 3);

    // чужая незавершённая покупка: тот же аккаунт Google на другом устройстве уже получил её
    google.purchases['token-app-shared'] = { sku: 'zcoin_100', orderId: 'GPA.shared' };
    await ask(srv, { account: 'OTHERDEVICE', sku: 'zcoin_100', purchaseToken: 'token-app-shared', packageName: PKG });
    owned.push({ productIdentifier: 'zcoin_100', orderId: 'GPA.shared', purchaseToken: 'token-app-shared', purchaseState: '1' });
    await Pay.refresh();
    check('клиент: покупка, уже выданная другому устройству, второй раз не выдаётся', restore() === 0 && !delivered.includes('GPA.shared'));

    // сервер без ключа Google и провайдер без проверки — как раньше
    target = bare.url;
    const b4 = await buy('zcoin_100');
    await settle();
    check('клиент: сервер «не настроен» — покупка выдаётся как без проверки', b4.status === 'ok' && consumed2.includes('token-app-104'));
    Pay.use(Pay.playProvider(packs, plugin), () => {});
    await settle();
    const all = restore(), b5 = await buy('zcoin_100');
    await settle();
    check('клиент: без проверяющего поведение прежнее — выдаётся всё, что вернул магазин', all === 2 && b5.status === 'ok' && consumed2.includes('token-app-105') && consumed2.includes('token-app-shared'));
  } catch (e) {
    fails++; console.log('FAIL ' + e.stack);
  } finally {
    for (const s of servers) await s.close();
    await google.close();
    fs.rmSync(dir, { recursive: true, force: true });
  }
  console.log(fails ? 'Ошибок: ' + fails : 'Все проверки покупок пройдены');
  process.exit(fails ? 1 : 0);
})();
