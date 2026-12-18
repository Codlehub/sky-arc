// Проверка общего zCoin: сервер (server/wallet.js через HTTP и напрямую) и клиент SA.Wallet (src/platform/wallet.js).
// «Приложения» — отдельные контексты со своим хранилищем и своим сохранением, вошедшие под одной учётной записью облака.
// Запуск: node tools/wallet_test.js
const path = require('path'), os = require('os'), fs = require('fs'), vm = require('vm');
const { start } = require('../server/coop_server.js');
const walletStore = require('../server/wallet.js');
const ROOT = path.join(__dirname, '..');

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const CLOUD = fs.readFileSync(path.join(ROOT, 'src/platform/cloud.js'), 'utf8');
const WALLET = fs.readFileSync(path.join(ROOT, 'src/platform/wallet.js'), 'utf8');

// приложение: своё хранилище и сохранение; облако и кошелёк — настоящие модули игры
function app(server, zcoin) {
  const st = {}, storage = { get: (k) => (k in st ? st[k] : null), set: (k, v) => { st[k] = v; } };
  const ctx = { console: { warn() {}, log() {} }, AbortController, setTimeout, clearTimeout, setInterval: () => 0, clearInterval() {}, crypto: globalThis.crypto, navigator: { onLine: true }, SA: { T: (s) => s }, fetch };
  ctx.window = ctx; vm.createContext(ctx);
  vm.runInContext(CLOUD, ctx); vm.runInContext(WALLET, ctx);
  const a = { st, storage, profile: { saveVersion: 2, lastSaveAt: Date.now(), zcoin }, events: [], C: ctx.SA.Cloud, W: ctx.SA.Wallet };
  a.C.init({ server, storage, getSave: () => a.profile, applySave: (s) => { a.W.adopt(); a.profile = s; } });
  a.W.init({ storage, profile: () => a.profile, onBalance: (d, s) => a.events.push([d, s]) });
  a.save = () => { a.profile.lastSaveAt = Date.now() + a.events.length; return a.C.push(true); };
  return a;
}

(async () => {
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_wallet_test_'));
  const srv = await start({ port: 0, dataDir, quiet: true, limits: { auth: 1000 }, rateScale: 0 });
  const http = 'http://127.0.0.1:' + srv.port;
  const post = (p, o) => fetch(http + p, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(o) }).then(async (r) => ({ code: r.status, j: await r.json() }));
  try {
    // ---------- сервер ----------
    const id = 'ABCDEFGHJK', secret = 'LMNPQRSTUVWXYZ';
    const r0 = await post('/api/wallet/sync', { id, secret, op: 'op00000001', base: 0, local: 100 });
    check('сервер: без учётной записи облака кошелька нет', r0.code === 403);
    await post('/api/cloud/save', { id, secret, lastSaveAt: Date.now(), save: '{}' });
    const bad = await post('/api/wallet/sync', { id, secret: 'XXXXXXXXXXXXXX', op: 'op00000002', base: 0, local: 100 });
    check('сервер: чужой секрет — отказ', bad.code === 403);
    const r1 = await post('/api/wallet/sync', { id, secret, op: 'op00000003', base: 0, local: 300 });
    check('сервер: первый обмен переносит zCoin устройства', r1.code === 200 && r1.j.balance === 300 && r1.j.created);
    const r2 = await post('/api/wallet/sync', { id, secret, op: 'op00000004', base: 300, local: 200 });
    check('сервер: трата уменьшает общий баланс', r2.j.balance === 200 && r2.j.status === 'ok');
    const r3 = await post('/api/wallet/sync', { id, secret, op: 'op00000005', base: 300, local: 350 });
    check('сервер: начисление другого устройства прибавляется к общему', r3.j.balance === 250);
    const r3b = await post('/api/wallet/sync', { id, secret, op: 'op00000005', base: 300, local: 350 });
    check('сервер: повтор того же обмена — прежний ответ, баланс не меняется', r3b.j.balance === 250 && r3b.j.again);
    const r4 = await post('/api/wallet/sync', { id, secret, op: 'op00000006', base: 250, local: 0 });
    const r5 = await post('/api/wallet/sync', { id, secret, op: 'op00000007', base: 250, local: 150 });
    check('сервер: трата уже потраченного — short, баланс не уходит в минус', r4.j.balance === 0 && r5.j.status === 'short' && r5.j.balance === 0);
    const r6 = await post('/api/wallet/sync', { id, secret, op: 'x', base: 0, local: 5 });
    const r7 = await post('/api/wallet/sync', { id, secret, op: 'op00000008', base: -1, local: 5 });
    check('сервер: неверный номер обмена и отрицательные числа отклоняются', r6.code === 400 && r7.code === 400);

    // строгий режим: плюс только по подтверждённым покупкам и дневному пределу наград
    const sDir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_wallet_strict_'));
    const W = walletStore({ dataDir: sDir, strict: true, earnPerDay: 10 }), ok = () => true;
    const s1 = W.sync({ id, secret, op: 'st000001', base: 0, local: 1000 }, ok);
    check('строгий: первый перенос урезан до дневного предела', s1.body.status === 'clamped' && s1.body.balance === 10);
    W.credit(id, 'zcoin_550');
    const s2 = W.sync({ id, secret, op: 'st000002', base: 10, local: 560 }, ok);
    check('строгий: подтверждённая покупка прибавляется целиком', s2.body.status === 'ok' && s2.body.balance === 560);
    const s3 = W.sync({ id, secret, op: 'st000003', base: 560, local: 1560 }, ok);
    check('строгий: прибавка без покупки — не больше остатка дневного предела', s3.body.status === 'clamped' && s3.body.balance === 560);
    const s4 = W.sync({ id, secret, op: 'st000004', base: 560, local: 460 }, ok);
    check('строгий: траты не ограничены', s4.body.balance === 460 && s4.body.status === 'ok');
    const W2 = walletStore({ dataDir: sDir, strict: true, earnPerDay: 0 }), id2 = 'BBBBBBBBBB';
    W2.credit(id2, 'zcoin_100');
    const s5 = W2.sync({ id: id2, secret, op: 'st000005', base: 0, local: 100 }, ok);
    check('строгий: покупка до первого обмена учитывается при переносе', s5.body.balance === 100 && s5.body.status === 'ok');

    // ---------- клиент: два приложения на одной учётной записи ----------
    const A = app(http, 500);
    check('клиент: без записи в облаке кошелёк молчит', (await A.W.sync(true)) === false && !A.W.status().enabled);
    await A.save();
    await A.W.sync(true);
    check('клиент: первое приложение заводит общий счёт своим балансом', A.W.status().base === 500 && A.profile.zcoin === 500);
    // второе приложение подключает ту же запись по коду (как Unity-версия) — его сохранение заменяется облачным
    const B = app(http, 0);
    const res = await B.C.restore(A.C.recoveryCode());
    check('клиент: второе приложение входит по коду восстановления', res.ok);
    await B.W.sync(true);
    check('клиент: после входа второе приложение видит общий баланс', B.profile.zcoin === 500 && B.W.status().base === 500, 'zC ' + B.profile.zcoin);
    // покупка во втором: +550
    B.profile.zcoin += 550;
    await B.W.sync(true);
    await A.W.sync(true);
    check('клиент: покупка в одном приложении пополняет другое', A.profile.zcoin === 1050 && B.profile.zcoin === 1050 && A.events.some((e) => e[0] === 550), 'A ' + A.profile.zcoin + ', B ' + B.profile.zcoin);
    // трата в первом, пока идёт обмен второго
    A.profile.zcoin -= 100;
    const pending = B.W.sync(true);
    B.profile.zcoin -= 50;   // тратит во время запроса
    await pending;
    await A.W.sync(true); await B.W.sync(true); await A.W.sync(true);
    check('клиент: траты в обоих приложениях сходятся в одном балансе', A.profile.zcoin === 900 && B.profile.zcoin === 900, 'A ' + A.profile.zcoin + ', B ' + B.profile.zcoin);
    // ответ потерялся: сервер начислил, устройство ответа не получило — повтор того же обмена не начисляет дважды
    A.profile.zcoin += 30;
    const realReq = A.C.request;
    A.C.request = (p, b) => realReq(p, b).then(() => { throw new Error('ответ потерян'); });
    await A.W.sync(true);
    A.C.request = realReq;
    await A.W.sync(true); await B.W.sync(true);
    check('клиент: потерянный ответ — повтор того же обмена, без двойного начисления', A.profile.zcoin === 930 && B.profile.zcoin === 930, 'A ' + A.profile.zcoin + ', B ' + B.profile.zcoin);
    // сохранение заменено облачным (adopt): его zCoin уже на общем счёте — не прибавляются второй раз
    A.profile = Object.assign({}, A.profile, { zcoin: 930 });
    A.W.adopt();
    await A.W.sync(true); await B.W.sync(true);
    check('клиент: после замены сохранения облачным баланс не удваивается', A.profile.zcoin === 930 && B.profile.zcoin === 930);
    // ---------- Unity-версия (C#, SharedWallet) против того же сервера ----------
    if (!process.argv.includes('--no-cs')) {
      // асинхронно: сервер живёт в этом же процессе и должен отвечать, пока работает dotnet
      const { spawn } = require('child_process');
      const cs = await new Promise((done) => {
        const ch = spawn('dotnet', ['run', '-c', 'Release', '--', 'wallet', http, A.C.recoveryCode(), String(A.profile.zcoin)], { cwd: path.join(ROOT, 'unity', 'Tests~', 'SkyArc.Tests') });
        let stdout = '', stderr = '';
        ch.stdout.on('data', (d) => { stdout += d; }); ch.stderr.on('data', (d) => { stderr += d; });
        ch.on('error', (error) => done({ error })); ch.on('close', (status) => done({ status, stdout, stderr }));
      });
      if (cs.error) console.log('SKIP C#: dotnet не запустился — ' + cs.error.message);
      else {
        const out = String(cs.stdout || '');
        for (const line of out.split(/\r?\n/)) if (/^(OK|FAIL)/.test(line)) console.log(line.trim());
        const m = /RESULT (\d+)/.exec(out);
        check('C#: Unity-версия отработала без ошибок', cs.status === 0, cs.status ? String(cs.stderr || '').slice(-300) : '');
        await A.W.sync(true);
        check('клиент: траты и пополнения Unity-версии видны в веб-версии', m && A.profile.zcoin === +m[1], 'веб ' + A.profile.zcoin + ', Unity ' + (m && m[1]));
      }
    }
  } catch (e) {
    console.log('FAIL исключение: ' + (e && e.stack || e)); fails++;
  } finally {
    await srv.close();
  }
  console.log(fails ? 'Ошибок: ' + fails : 'Все проверки общего zCoin пройдены');
  process.exit(fails ? 1 : 0);
})();
