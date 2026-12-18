// Сеть Unity-версии (Cloud, Auth, Telemetry, покупки) против настоящего сервера и вместе с веб-версией: одно облако на двоих.
// Нужен .NET SDK. Запуск: node tools/unity_online_test.js
const path = require('path'), os = require('os'), fs = require('fs'), vm = require('vm');
const { spawn } = require('child_process');
const { start } = require('../server/coop_server.js');
const ROOT = path.join(__dirname, '..');
let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const CLIENT = 'web-client.apps.googleusercontent.com';
// подмена Google: токен «TEST|sub|email»
const verify = async (t) => { const [k, sub, email] = t.split('|'); return k === 'TEST' ? { sub, email, name: email, aud: CLIENT, exp: Math.floor(Date.now() / 1000) + 3600, iss: 'https://accounts.google.com' } : null; };
(async () => {
  const srv = await start({ port: 0, dataDir: fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_unity_')), quiet: true, rateScale: 0, limits: { cloud: 1e6, cloudNew: 1e6, http: 1e6, auth: 1e6, events: 1e6, purchase: 1e6 }, auth: { clientIds: [CLIENT], verify, key: 'test-auth-key-0123456789-0123456789' }, topup: { shops: {} } });
  const http = 'http://127.0.0.1:' + srv.port;
  // веб-версия: своё сохранение в облаке
  const st = {}, ctx = { console: { warn() {}, log() {} }, AbortController, setTimeout, clearTimeout, crypto: globalThis.crypto, navigator: { onLine: true }, SA: { T: (s) => s }, fetch };
  ctx.window = ctx; vm.createContext(ctx);
  vm.runInContext(fs.readFileSync(path.join(ROOT, 'src/platform/cloud.js'), 'utf8'), ctx);
  const bundle = { window: {} }; bundle.window = bundle; vm.createContext(bundle);
  bundle.setTimeout = () => 0;
  const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), bundle);
  load('data/bundle.js'); for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile']) load('src/core/' + f + '.js');
  bundle.SA.DATA = bundle.SA.loadData(bundle.SKY_DATA); bundle.SA.Profile.init(bundle.SA.DATA);
  let prof = bundle.SA.Profile.fresh(); prof.coins = 4321; prof.lastSaveAt = Date.now();
  const C = ctx.SA.Cloud;
  C.init({ server: http, storage: { get: (k) => st[k] || null, set: (k, v) => { st[k] = v; } }, getSave: () => prof, applySave: (s) => { prof = s; } });
  check('веб: сохранение в облаке', await C.push(true));
  const run = await new Promise((done) => {
    const ch = spawn('dotnet', ['run', '-c', 'Release', '--', 'online', http, C.recoveryCode(), '4321', 'TEST|unity-1|unity@x.com'], { cwd: path.join(ROOT, 'unity', 'Tests~', 'SkyArc.Tests') });
    let out = '', err = '';
    ch.stdout.on('data', (d) => { out += d; }); ch.stderr.on('data', (d) => { err += d; });
    ch.on('error', (e) => done({ status: 1, out, err: String(e) })); ch.on('close', (status) => done({ status, out, err }));
  });
  for (const l of run.out.split(/\r?\n/)) if (/^(OK|FAIL)/.test(l)) { console.log(l); if (/^FAIL/.test(l)) fails++; }
  check('Unity-версия отработала без ошибок', run.status === 0, run.status ? run.err.slice(-400) + run.out.slice(-300) : '');
  const r = await C.pull({ apply: true });
  check('веб: прогресс из Unity подтянулся обратно', r && prof.coins === 5321, 'монет ' + prof.coins);
  check('веб: сохранение из Unity проходит миграцию без потерь', (() => { const p = bundle.SA.Profile.migrate(JSON.parse(JSON.stringify(prof))); return p.coins === 5321 && p.items.length > 0 && !!p.skins; })());
  await srv.close();
  console.log(fails ? 'Ошибок: ' + fails : 'Сеть Unity-версии работает');
  process.exit(fails ? 1 : 0);
})().catch((e) => { console.log('FAIL ' + (e && e.stack)); process.exit(1); });
