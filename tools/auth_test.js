// Проверка входа через Google и гостевого режима: сервер (server/auth.js через HTTP) и клиент SA.Auth + SA.Cloud
// (src/platform/auth.js, cloud.js) — два «устройства» со своим хранилищем. Google подменён: токен «TEST|sub|email|aud|exp».
// Запуск: node tools/auth_test.js
const path = require('path'), os = require('os'), fs = require('fs'), vm = require('vm');
const { start } = require('../server/coop_server.js');
const ROOT = path.join(__dirname, '..');

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const CLOUD = fs.readFileSync(path.join(ROOT, 'src/platform/cloud.js'), 'utf8');
const AUTH = fs.readFileSync(path.join(ROOT, 'src/platform/auth.js'), 'utf8');
const CLIENT = 'web-client.apps.googleusercontent.com', KEY = 'test-auth-key-0123456789-0123456789';
const tok = (sub, email, o) => ['TEST', sub, email, (o && o.aud) || CLIENT, (o && o.exp) || Math.floor(Date.now() / 1000) + 3600, 'x'.repeat(20)].join('|');
// подмена Google: разбирает тестовый токен в claims, как tokeninfo
const verify = async (t) => { const [k, sub, email, aud, exp] = t.split('|'); return k === 'TEST' ? { sub, email, name: email.split('@')[0], aud, exp, iss: 'https://accounts.google.com' } : null; };

// устройство: своё хранилище и сохранение; облако и вход — настоящие модули игры
function device(server, coins) {
  const st = {}, storage = { get: (k) => (k in st ? st[k] : null), set: (k, v) => { st[k] = v; } };
  const ctx = { console: { warn() {}, log() {} }, AbortController, setTimeout, clearTimeout, crypto: globalThis.crypto, navigator: { onLine: true }, SA: { T: (s) => s }, fetch };
  ctx.window = ctx; vm.createContext(ctx);
  vm.runInContext(CLOUD, ctx); vm.runInContext(AUTH, ctx);
  const d = { st, profile: { saveVersion: 2, lastSaveAt: Date.now(), coins }, applied: 0, C: ctx.SA.Cloud, A: ctx.SA.Auth };
  d.C.init({ server, storage, getSave: () => d.profile, applySave: (s) => { d.applied++; d.profile = s; } });
  d.A.init({ storage, clientId: CLIENT });
  d.save = () => { d.profile = Object.assign({}, d.profile, { lastSaveAt: Date.now() + Math.random() }); return d.C.push(true); };
  return d;
}

(async () => {
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_auth_test_'));
  const srv = await start({ port: 0, dataDir, quiet: true, rateScale: 0, auth: { clientIds: [CLIENT], verify, key: KEY } });
  const http = 'http://127.0.0.1:' + srv.port;
  const post = (p, o) => fetch(http + p, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(o) }).then(async (r) => ({ code: r.status, j: await r.json() }));
  const off = await start({ port: 0, dataDir: fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_auth_off_')), quiet: true, rateScale: 0, auth: { clientIds: [] } });
  try {
    // ---------- сервер ----------
    const u0 = await post('/api/auth/google', { idToken: tok('s0', 'a@x.com') }).catch(() => null);
    const uOff = await fetch('http://127.0.0.1:' + off.port + '/api/auth/google', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ idToken: tok('s0', 'a@x.com') }) }).then((r) => r.status);
    check('сервер: без GOOGLE_CLIENT_IDS вход выключен (503)', uOff === 503);
    check('сервер: новый аккаунт без устройства — новая запись', u0 && u0.code === 200 && u0.j.status === 'created' && /^[A-Z2-9]{10}$/.test(u0.j.id) && /^[A-Z2-9]{14}$/.test(u0.j.secret));
    const again = await post('/api/auth/google', { idToken: tok('s0', 'a@x.com') });
    check('сервер: повторный вход — та же запись', again.j.status === 'ok' && again.j.id === u0.j.id && again.j.secret === u0.j.secret);
    const badAud = await post('/api/auth/google', { idToken: tok('s9', 'z@x.com', { aud: 'other-app' }) });
    const expired = await post('/api/auth/google', { idToken: tok('s9', 'z@x.com', { exp: Math.floor(Date.now() / 1000) - 10 }) });
    const garbage = await post('/api/auth/google', { idToken: 'не токен Google, а что-то ещё длинное' });
    check('сервер: чужое приложение, просроченный и поддельный токен — отказ (401)', badAud.code === 401 && expired.code === 401 && garbage.code === 401);
    const nokey = await start({ port: 0, dataDir: fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_auth_nokey_')), quiet: true, rateScale: 0, auth: { clientIds: [CLIENT], verify, key: 'short' } });
    const nk = await fetch('http://127.0.0.1:' + nokey.port + '/api/auth/google', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ idToken: tok('s0', 'a@x.com') }) }).then((r) => r.status);
    await nokey.close();
    check('сервер: без AUTH_KEY вход выключен (503)', nk === 503);
    const gdir = path.join(dataDir, 'auth', 'google'), disk = fs.readdirSync(gdir).map((n) => n + fs.readFileSync(path.join(gdir, n), 'utf8')).join();
    check('сервер: на диске нет ни секрета, ни почты, ни номера Google', !disk.includes(u0.j.secret) && !disk.includes('a@x.com') && !disk.includes('"s0"'));
    // настоящая проверка подписи JWT — своими ключами вместо ключей Google
    const crypto = require('crypto'), { jwtVerifier } = require('../server/auth.js');
    const kp = crypto.generateKeyPairSync('rsa', { modulusLength: 2048 }), other = crypto.generateKeyPairSync('rsa', { modulusLength: 2048 });
    const jwk = Object.assign(kp.publicKey.export({ format: 'jwk' }), { kid: 'k1' });
    const b64 = (x) => Buffer.from(JSON.stringify(x)).toString('base64url');
    const jwt = (h, c, k) => { const t = b64(h) + '.' + b64(c); return t + '.' + (k ? crypto.sign('RSA-SHA256', Buffer.from(t), k).toString('base64url') : ''); };
    let asked = 0;
    const jv = jwtVerifier(async () => { asked++; return { keys: [jwk], ttl: 3600 }; });
    const good = jwt({ alg: 'RS256', kid: 'k1' }, { sub: '7' }, kp.privateKey), parts = good.split('.');
    const r0 = await jv(good), r1 = await jv(jwt({ alg: 'RS256', kid: 'k1' }, { sub: '7' }, other.privateKey)), r2 = await jv(jwt({ alg: 'none', kid: 'k1' }, { sub: '7' })),
      r3 = await jv(parts[0] + '.' + b64({ sub: '8' }) + '.' + parts[2]), r4 = await jv(jwt({ alg: 'HS256', kid: 'k1' }, { sub: '7' }, kp.privateKey));
    for (let i = 0; i < 5; i++) await jv(jwt({ alg: 'RS256', kid: 'zz' + i }, { sub: '7' }, kp.privateKey));
    check('подпись JWT: верная — да; чужой ключ, alg none, подменённые поля, HS256 — нет', r0 && r0.sub === '7' && !r1 && !r2 && !r3 && !r4);
    check('подпись JWT: неизвестные ключи не заставляют дёргать Google', asked === 1, 'запросов ' + asked);
    check('сервер: короткий токен — 400', (await post('/api/auth/google', { idToken: 'x' })).code === 400);

    // ---------- клиент: гость → Google на первом устройстве ----------
    const A = device(http, 777);
    check('клиент: до выбора — выбор не сделан, режима нет', !A.A.status().chosen && A.A.status().mode === null);
    A.A.guest();
    check('клиент: гость запоминается', A.A.status().chosen && A.A.status().mode === 'guest' && !A.A.status().google);
    await A.save();
    const guestId = A.C.deviceCreds().id;
    const rA = await A.A.finish(tok('s1', 'cat@x.com'));
    check('клиент: первый вход через Google привязывает гостевую запись (прогресс не теряется)', rA.ok && rA.status === 'linked' && A.C.deviceCreds().id === guestId && A.applied === 0, rA.text + ' · ' + rA.status);
    check('клиент: после входа — режим Google с почтой', A.A.status().google && A.A.status().email === 'cat@x.com');
    A.profile.coins = 900; await A.save();

    // ---------- второе устройство: вход тем же аккаунтом ----------
    const B = device(http, 5);
    const rB = await B.A.finish(tok('s1', 'cat@x.com'));
    check('клиент: на другом устройстве тот же аккаунт подтягивает сохранение', rB.ok && rB.status === 'ok' && rB.applied && B.applied === 1 && B.profile.coins === 900, 'монеты ' + B.profile.coins);
    check('клиент: устройства на одной записи', B.C.deviceCreds().id === guestId);

    // ---------- выход и чужие ключи ----------
    B.A.init({ storage: { get: (k) => (k in B.st ? B.st[k] : null), set: (k, v) => { B.st[k] = v; } }, clientId: CLIENT, onSignOut: () => { B.signedOut = true; } });
    const so = await B.A.signOut();
    check('клиент: выход сообщает игре обнулить zCoin устройства (они на счёте аккаунта)', so.ok && B.signedOut);
    check('клиент: выход — гость с новой записью, аккаунт не тронут', B.A.status().mode === 'guest' && B.C.deviceCreds().id !== guestId);
    const again2 = await post('/api/auth/google', { idToken: tok('s1', 'cat@x.com') });
    check('сервер: после выхода на устройстве аккаунт по-прежнему на своей записи', again2.j.id === guestId);
    const steal = await post('/api/auth/google', Object.assign({ idToken: tok('s2', 'evil@x.com') }, A.C.deviceCreds()));
    check('сервер: запись, уже привязанная к аккаунту, к другому не привязывается', steal.j.status === 'created' && steal.j.id !== guestId);
    const C = device(http, 1); C.A.guest(); await C.save();
    const wrong = await post('/api/auth/google', { idToken: tok('s3', 'c@x.com'), id: C.C.deviceCreds().id, secret: 'ABCDEFGHJKLMNP' });
    check('сервер: чужая запись с неверным секретом не привязывается', wrong.j.status === 'created' && wrong.j.id !== C.C.deviceCreds().id);
    const D = device(http, 1);
    const rD = await D.A.finish(tok('s4', 'new@x.com'));
    check('клиент: новый игрок сразу через Google — запись устройства (ещё не в облаке) становится записью аккаунта', rD.ok && rD.status === 'linked');
    const del = await post('/api/cloud/delete', A.C.deviceCreds());
    const after = await post('/api/auth/google', { idToken: tok('s1', 'cat@x.com') });
    check('удаление записи убирает и привязку к Google', del.code === 200 && after.j.status === 'created' && after.j.id !== guestId);
    const E = device('', 1);
    check('клиент: без сервера вход через Google недоступен', !E.A.status().available && !(await E.A.finish(tok('s5', 'e@x.com'))).ok);
    // ---------- удаление аккаунта ----------
    const dd = device(http, 5);
    await dd.save();
    const dt = tok('s-del', 'del@x.com');
    await dd.A.finish(dt);
    const oldCreds = dd.C.creds();
    const rm = await dd.A.remove();
    const gone = await post('/api/cloud/load', { id: oldCreds.id, secret: oldCreds.secret, since: 0 });
    check('удаление: запись на сервере стёрта, устройство — новый гость', rm.ok && gone.code === 403 && !dd.C.creds() && dd.C.accountId() !== oldCreds.id && !dd.A.status().google);
    const back = await post('/api/auth/google', { idToken: dt });
    check('удаление: привязка Google стёрта — следующий вход начинает с нуля', back.code === 200 && back.j.status === 'created' && back.j.id !== oldCreds.id);
    const dn = device('http://127.0.0.1:1', 5); dn.C.deviceCreds();
    dn.st.skyarc2d_cloud = JSON.stringify({ id: 'AAAAAAAAAA', secret: 'LMNPQRSTUVWXYZ', known: true, at: 1 });
    dn.C.init({ server: 'http://127.0.0.1:1', storage: { get: (k) => dn.st[k] || null, set: (k, v) => { dn.st[k] = v; } }, getSave: () => dn.profile });
    const rn = await dn.A.remove();
    check('удаление без связи: отказ, ключ записи цел', !rn.ok && dn.C.accountId() === 'AAAAAAAAAA');
  } catch (e) {
    console.log('FAIL исключение: ' + (e && e.stack || e)); fails++;
  } finally {
    await srv.close(); await off.close();
  }
  console.log(fails ? 'Ошибок: ' + fails : 'Все проверки входа пройдены');
  process.exit(fails ? 1 : 0);
})();
