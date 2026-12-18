// Проверка облачного сохранения: сервер (server/cloud.js через HTTP) и клиент SA.Cloud (src/platform/cloud.js).
// «Устройства» — отдельные контексты со своим хранилищем; сервер поднимается на свободном порту, данные — во временном каталоге.
// Запуск: node tools/cloud_test.js
const path = require('path'), os = require('os'), fs = require('fs'), vm = require('vm');
const { start } = require('../server/coop_server.js');
const ROOT = path.join(__dirname, '..');

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const CODE = fs.readFileSync(path.join(ROOT, 'src/platform/cloud.js'), 'utf8');

// устройство: свой контекст, своё хранилище, своё «сохранение игры»
function device(save, storage) {
  const st = {}, calls = [];
  const ctx = { console: { warn() {}, log() {} }, AbortController, setTimeout, clearTimeout, crypto: globalThis.crypto, navigator: { onLine: true }, SA: { T: (s) => s } };
  ctx.fetch = (u, o) => { calls.push(String(u).replace(/^.*\/api\//, '')); return fetch(u, o); };
  ctx.window = ctx; vm.createContext(ctx);
  vm.runInContext(CODE, ctx, { filename: 'src/platform/cloud.js' });
  const d = { st, calls, ctx, save, applied: null, C: ctx.SA.Cloud, storage: storage || { get: (k) => (k in st ? st[k] : null), set: (k, v) => { st[k] = v; } } };
  d.init = (server, extra) => d.C.init(Object.assign({ server, storage: d.storage, getSave: () => d.save, applySave: (s) => { d.applied = s; d.save = s; } }, extra));
  return d;
}
const mkSave = (at, coins) => ({ saveVersion: 2, lastSaveAt: at, coins, heroProg: { hunter: { level: 3, xp: 10 } }, netName: 'Аня' });

(async () => {
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_cloud_test_'));
  const srv = await start({ port: 0, dataDir, quiet: true, limits: { auth: 1000 } });
  const http = 'http://127.0.0.1:' + srv.port;
  const post = (p, o) => fetch(http + p, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(o) }).then(async (r) => ({ code: r.status, j: await r.json() }));
  let strict = null;
  try {
    // ---------- сервер ----------
    const id = 'ABCDEFGHJK', secret = 'LMNPQRSTUVWXYZ', now = Date.now();
    const s1 = await post('/api/cloud/save', { id, secret, lastSaveAt: now - 5000, save: '{"coins":1}' });
    check('сервер: первая запись создаёт учётную запись', s1.code === 200 && s1.j.status === 'saved' && s1.j.lastSaveAt === now - 5000);
    const raw = fs.readFileSync(path.join(dataDir, 'cloud', id + '.json'), 'utf8');
    check('сервер: сохранение лежит в файле учётной записи, секрет — только хэшем', raw.includes('{"coins":1}') && !raw.includes(secret));
    const l1 = await post('/api/cloud/load', { id, secret });
    check('сервер: сохранение отдаётся владельцу', l1.j.status === 'ok' && l1.j.save === '{"coins":1}' && l1.j.lastSaveAt === now - 5000);
    const badS = await post('/api/cloud/load', { id, secret: 'ZZZZZZZZZZZZZZ' }), badI = await post('/api/cloud/load', { id: 'ZZZZZZZZZZ', secret });
    check('сервер: чужой секрет и несуществующая запись — одна и та же ошибка', badS.code === 403 && badI.code === 403 && badS.j.err === 'auth' && badI.j.err === 'auth');
    const steal = await post('/api/cloud/save', { id, secret: 'ZZZZZZZZZZZZZZ', lastSaveAt: now, save: '{"coins":999}' });
    check('сервер: с чужим секретом запись не перезаписать', steal.code === 403 && (await post('/api/cloud/load', { id, secret })).j.save === '{"coins":1}');
    const old = await post('/api/cloud/save', { id, secret, lastSaveAt: now - 9000, save: '{"coins":0}' });
    check('сервер: более старое сохранение не принимается', old.j.status === 'older' && old.j.lastSaveAt === now - 5000 && (await post('/api/cloud/load', { id, secret })).j.save === '{"coins":1}');
    const same = await post('/api/cloud/save', { id, secret, lastSaveAt: now - 5000, save: '{"coins":1}' });
    const newer = await post('/api/cloud/save', { id, secret, lastSaveAt: now - 1000, save: '{"coins":2}' });
    check('сервер: повтор той же записи — без ошибки, более новое побеждает', same.j.status === 'saved' && newer.j.status === 'saved' && (await post('/api/cloud/load', { id, secret })).j.save === '{"coins":2}');
    const since = await post('/api/cloud/load', { id, secret, since: now - 1000 });
    check('сервер: если на сервере не новее — тело не передаётся', since.j.status === 'same' && since.j.save === undefined && since.j.lastSaveAt === now - 1000);
    const future = await post('/api/cloud/save', { id, secret, lastSaveAt: now + 86400000 * 30, save: '{"coins":3}' });
    check('сервер: время из будущего (часы спешат) обрезается', future.j.status === 'saved' && future.j.lastSaveAt < Date.now() + 10 * 60000);
    const big = await post('/api/cloud/save', { id: 'BBBBBBBBBB', secret, lastSaveAt: now, save: 'x'.repeat(600 * 1024) });
    check('сервер: сохранение больше 512 КБ отклоняется', big.code === 413 && !fs.existsSync(path.join(dataDir, 'cloud', 'BBBBBBBBBB.json')), 'код ' + big.code);
    const junk = [await post('/api/cloud/save', { id: '../../etc', secret, lastSaveAt: now, save: '{}' }), await post('/api/cloud/save', { id, secret, lastSaveAt: now, save: { a: 1 } }), await post('/api/cloud/load', { id })];
    check('сервер: неверный id, сохранение не строкой, нет секрета — отказ', junk.every((r) => r.code === 400));
    const del = await post('/api/cloud/delete', { id, secret });
    check('сервер: учётная запись удаляется по просьбе владельца', del.j.status === 'deleted' && (await post('/api/cloud/load', { id, secret })).code === 403 && !fs.existsSync(path.join(dataDir, 'cloud', id + '.json')));

    // ---------- клиент ----------
    const off = device(mkSave(now, 5));
    off.init('');
    const offPush = await off.C.push(true), offPull = await off.C.pull(), offRestore = await off.C.restore('AAAAA-AAAAA-AAAAA-AAAAA-AAAAA');
    check('клиент: без адреса сервера ничего не делает', off.C.status().state === 'off' && !off.C.status().enabled && offPush === false && offPull === null && !offRestore.ok && off.calls.length === 0 && off.C.recoveryCode() === '');

    const A = device(mkSave(now - 60000, 10));
    A.init(http, { gap: 300 });
    check('клиент: до первой отправки — «ещё не сохранено», кода восстановления нет', A.C.status().state === 'idle' && !A.C.status().account && A.C.recoveryCode() === '');
    const p1 = await A.C.push();
    const stA = A.C.status(), code = A.C.recoveryCode();
    check('клиент: сохранение уходит в облако', p1 === true && stA.state === 'ok' && stA.account && stA.savedAt === now - 60000 && stA.lastSyncAt > 0, stA.text);
    check('клиент: код восстановления — 5 групп по 5 знаков', /^([A-Z2-9]{5}-){4}[A-Z2-9]{5}$/.test(code), code);
    const keyRec = JSON.parse(A.st.skyarc2d_cloud);
    check('клиент: ключ учётной записи хранится отдельно от сохранения', keyRec.id === A.C.accountId() && keyRec.secret.length === 14 && !JSON.stringify(A.save).includes(keyRec.secret) && Object.keys(A.st).length === 1);

    // не чаще раза в «минуту» (в тесте — 300 мс): лишние вызовы сливаются в одну отложенную отправку
    const n0 = A.calls.length;
    A.save = mkSave(now - 50000, 11);
    const p2 = await A.C.push();
    A.save = mkSave(now - 40000, 12);
    const p3 = await A.C.push();
    check('клиент: частые сохранения не шлют запросы', p2 === false && p3 === false && A.calls.length === n0);
    await wait(500);
    const onSrv = JSON.parse((await post('/api/cloud/load', { id: keyRec.id, secret: keyRec.secret })).j.save);
    check('клиент: отложенная отправка уходит сама, одним запросом, с последним сохранением', A.calls.length === n0 + 1 && onSrv.coins === 12 && A.C.status().savedAt === now - 40000);
    A.save = mkSave(now - 30000, 13);
    const p4 = await A.C.push(true), p5 = await A.C.push(true);
    check('клиент: принудительная отправка — сразу; без новых сохранений — без запроса', p4 === true && p5 === false && A.calls.length === n0 + 2);

    // второе устройство: свежая установка (её сохранение «новее» облачного), подключается по коду
    const B = device(mkSave(now, 0));
    B.init(http, { gap: 300 });
    const typo = await B.C.restore(code.replace(/.$/, (c) => (c === 'A' ? 'B' : 'A'))), short = await B.C.restore(code.slice(0, 20));
    check('клиент: опечатка в коде видна без запроса к серверу', !typo.ok && typo.error === 'bad_code' && !short.ok && short.error === 'bad_code' && B.calls.length === 0, typo.text);
    const alien = device(mkSave(now, 1)); alien.init(http); await alien.C.push(); await post('/api/cloud/delete', JSON.parse(alien.st.skyarc2d_cloud));
    const gone = await B.C.restore(codeOfDeleted(alien));
    check('клиент: код несуществующей записи — «не найдено», локальное сохранение цело', !gone.ok && gone.error === 'no_account' && B.applied === null && B.save.coins === 0, gone.text);
    const rs = await B.C.restore(code.toLowerCase().replace(/-/g, ' '));
    check('клиент: восстановление по коду (регистр и разделители не важны) заменяет локальное сохранение', rs.ok && B.applied && B.applied.coins === 13 && B.applied.netName === 'Аня' && rs.lastSaveAt === now - 30000, rs.text);
    check('клиент: оба устройства — одна учётная запись, код тот же', B.C.accountId() === A.C.accountId() && B.C.recoveryCode() === code && B.C.status().state === 'ok');

    // на втором устройстве поиграли — первое при запуске узнаёт о более новом сохранении
    B.save = Object.assign({}, B.save, { lastSaveAt: now - 20000, coins: 50 });
    check('второе устройство сохраняет в ту же запись', (await B.C.push(true)) === true);
    const pl = await A.C.pull();
    check('клиент: pull() возвращает более новое сохранение, но сам его не применяет', !!pl && pl.save.coins === 50 && pl.lastSaveAt === now - 20000 && !pl.applied && A.applied === null && A.C.status().state === 'conflict' && A.C.status().remoteAt === now - 20000, A.C.status().text);
    A.save = mkSave(now - 25000, 14);   // на первом тоже сохранялись, но раньше — сервер оставит более новое
    const lose = await A.C.push(true);
    check('клиент: более старое сохранение облако не перезаписывает', lose === false && A.C.status().state === 'conflict' && JSON.parse((await post('/api/cloud/load', { id: keyRec.id, secret: keyRec.secret })).j.save).coins === 50);
    const ap = await A.C.pull({ apply: true });
    check('клиент: pull({apply}) применяет облачное сохранение', !!ap && ap.applied && A.applied.coins === 50 && A.save.coins === 50 && A.C.status().state === 'ok');
    check('клиент: если в облаке не новее — pull() ничего не возвращает', (await A.C.pull()) === null && (await B.C.pull()) === null && B.C.status().state === 'ok');

    // перезапуск игры: то же хранилище — та же учётная запись
    const A2 = device(A.save, A.storage);
    A2.init(http);
    check('клиент: после перезапуска учётная запись и код те же', A2.C.accountId() === A.C.accountId() && A2.C.recoveryCode() === code && A2.C.status().account);

    // нет сети, сервер недоступен, слишком большое сохранение, хранилище не держит данные — только статус, без исключений
    const n1 = A.calls.length;
    A.ctx.navigator.onLine = false; A.save = Object.assign({}, A.save, { lastSaveAt: now - 10000 });
    const offl = await A.C.push(true);
    check('клиент: без сети — статус «нет связи», запросов нет', offl === false && A.C.status().state === 'offline' && A.calls.length === n1 && (await A.C.pull()) === null);
    A.ctx.navigator.onLine = true;
    const dead = device(mkSave(now, 1));
    dead.init('http://127.0.0.1:1');
    const dp = await dead.C.push(true), dr = await dead.C.restore(code);
    check('клиент: сервер недоступен — статус «нет связи», игра не ждёт и не падает', dp === false && dead.C.status().state === 'offline' && !dr.ok && dr.error === 'offline' && dead.applied === null, dead.C.status().text);
    const fat = device(Object.assign(mkSave(now, 1), { blob: 'x'.repeat(600 * 1024) }));
    fat.init(http);
    check('клиент: слишком большое сохранение — ошибка в статусе', (await fat.C.push(true)) === false && fat.C.status().state === 'error' && fat.C.status().error === 'too_big', fat.C.status().text);
    const priv = device(mkSave(now, 1), { get: () => null, set: () => {} });
    priv.init(http);
    check('клиент: хранилище не держит данные (приватный режим) — облако выключено', !priv.C.status().enabled && (await priv.C.push(true)) === false && priv.calls.length === 0);
    // id случайно совпал с чужой записью: устройство берёт новый
    const C = device(mkSave(now, 77));
    C.st.skyarc2d_cloud = JSON.stringify({ id: keyRec.id, secret: 'ZZZZZZZZZZZZZZ', known: false, at: 0 });
    C.init(http, { gap: 300 });
    const c1 = await C.C.push(true), c2 = await C.C.push(true);
    check('клиент: занятый id заменяется новым, чужая запись цела', c1 === false && c2 === true && C.C.accountId() !== keyRec.id && JSON.parse((await post('/api/cloud/load', { id: keyRec.id, secret: keyRec.secret })).j.save).coins === 50);
    let thrown = false;
    try { const X = device(null); X.C.push(); X.C.pull(); X.C.status(); X.C.recoveryCode(); X.C.accountId(); await X.C.restore('x'); X.init(http, { getSave: () => { throw new Error('boom'); } }); await X.C.push(true); await X.C.pull(); } catch (e) { thrown = true; }
    check('клиент: без init и при сбое getSave исключений нет', !thrown);

    // ---------- защита ----------
    strict = await start({ port: 0, dataDir: path.join(dataDir, 'strict'), quiet: true, limits: { auth: 3, cloudNew: 2 } });
    const sp = (p, o) => fetch('http://127.0.0.1:' + strict.port + p, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(o) }).then(async (r) => ({ code: r.status, j: await r.json() }));
    const mk = [];
    for (const x of ['AAAAAAAAAA', 'BBBBBBBBBB', 'CCCCCCCCCC']) mk.push((await sp('/api/cloud/save', { id: x, secret, lastSaveAt: now, save: '{}' })).code);
    check('защита: новых учётных записей с одного адреса — не больше предела', mk.join() === '200,200,429' && (await sp('/api/cloud/save', { id: 'AAAAAAAAAA', secret, lastSaveAt: now + 1, save: '{"a":1}' })).code === 200, mk.join());
    const tries = [];
    for (let i = 0; i < 4; i++) tries.push((await sp('/api/cloud/load', { id: 'AAAAAAAAAA', secret: 'ZZZZZZZZZZZZZ' + 'ABCD'[i] })).code);
    const right = await sp('/api/cloud/load', { id: 'AAAAAAAAAA', secret });
    check('защита: после нескольких неверных секретов адрес на минуту блокируется (подбор)', tries.join() === '403,403,403,429' && right.code === 429, tries.join() + ' → ' + right.code);
  } catch (e) {
    fails++; console.log('FAIL ' + e.stack);
  } finally {
    await srv.close();
    if (strict) await strict.close();
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
  console.log(fails ? 'Ошибок: ' + fails : 'Все проверки облачного сохранения пройдены');
  process.exit(fails ? 1 : 0);
})();

// код восстановления записи, которой на сервере уже нет: считаем его тем же модулем, подставив ключ в хранилище нового устройства
function codeOfDeleted(dev) {
  const rec = JSON.parse(dev.st.skyarc2d_cloud), d = device({ lastSaveAt: 1 });
  d.st.skyarc2d_cloud = JSON.stringify(Object.assign({}, rec, { known: true }));
  d.init('http://127.0.0.1:1');
  return d.C.recoveryCode();
}
