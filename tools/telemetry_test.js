// Проверка аналитики и отчётов о сбоях: клиент SA.Telemetry (src/platform/telemetry.js), приём на сервере
// (server/telemetry.js → events-ГГГГ-ММ-ДД.jsonl), сводка GET /api/stats и server/report.js.
// Запуск: node tools/telemetry_test.js  (сервер — на свободном порту, данные — во временном каталоге)
const path = require('path'), os = require('os'), fs = require('fs'), vm = require('vm'), { execFile, execFileSync } = require('child_process');
const { start } = require('../server/coop_server.js');
const ROOT = path.join(__dirname, '..');

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const settle = (ms) => new Promise((r) => setTimeout(r, ms || 80));
const CODE = fs.readFileSync(path.join(ROOT, 'src/platform/telemetry.js'), 'utf8');
const today = new Date().toISOString().slice(0, 10);
const lines = (dir) => { try { return fs.readFileSync(path.join(dir, 'events-' + today + '.jsonl'), 'utf8').trim().split('\n').filter(Boolean).map((l) => JSON.parse(l)); } catch (e) { return []; } };

// «игра в браузере»: свой контекст с хранилищем, окном, документом и навигатором
function client(st) {
  st = st || {};
  const c = { st, calls: [], beacons: [], timers: [], on: { window: {}, document: {} }, net: true, beaconOk: true };
  const ctx = {
    console: { warn() {}, log() {} }, crypto: globalThis.crypto, SA: { lang: 'ru', T: (s) => s },
    fetch: (u, o) => { c.calls.push({ u, o }); return c.net ? fetch(u, o) : Promise.reject(new TypeError('fetch failed')); },
    navigator: {
      onLine: true, userAgent: 'Mozilla/5.0 (Linux; Android 14; SM-G991B Build/UP1A.231005.007) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.6478.71 Mobile Safari/537.36',
      sendBeacon: (u, body) => { if (!c.beaconOk) return false; c.beacons.push(body); fetch(u, { method: 'POST', headers: { 'Content-Type': 'text/plain;charset=UTF-8' }, body }).catch(() => {}); return true; },
    },
    document: { hidden: false, currentScript: { src: 'https://localhost/src/platform/telemetry.js?v=1794810864' }, addEventListener: (ev, fn) => { c.on.document[ev] = fn; } },
    addEventListener: (ev, fn) => { c.on.window[ev] = fn; },
    setInterval: (fn, ms) => c.timers.push({ fn, ms }), clearInterval: () => {},
  };
  ctx.window = ctx; vm.createContext(ctx);
  vm.runInContext(CODE, ctx, { filename: 'src/platform/telemetry.js' });
  c.ctx = ctx; c.T = ctx.SA.Telemetry;
  c.storage = { get: (k) => (k in st ? st[k] : null), set: (k, v) => { st[k] = v; } };
  c.init = (o) => c.T.init(Object.assign({ storage: c.storage, enabled: true, platform: 'android' }, o));
  c.hide = () => { ctx.document.hidden = true; c.on.document.visibilitychange(); };
  c.show = () => { ctx.document.hidden = false; c.on.document.visibilitychange(); };
  return c;
}

(async () => {
  const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_telemetry_test_'));
  const servers = [];
  const server = async (name, o) => { const d = path.join(dir, name); fs.mkdirSync(d, { recursive: true }); const s = await start(Object.assign({ port: 0, quiet: true, dataDir: d }, o)); servers.push(s); s.url = 'http://127.0.0.1:' + s.port; s.dir = d; return s; };
  const send = (s, body, headers) => fetch(s.url + '/api/events', { method: 'POST', headers: Object.assign({ 'Content-Type': 'text/plain' }, headers), body: typeof body === 'string' ? body : JSON.stringify(body) }).then(async (r) => Object.assign({ code: r.status, acao: r.headers.get('access-control-allow-origin') }, await r.json().catch(() => ({}))));
  try {
    const srv = await server('main', { adminKey: 'secret-admin-key', limits: { events: 1000 } });

    // ---------- клиент ----------
    const off = client();
    off.init({ server: srv.url, enabled: false });
    off.T.event('run_start', { level: '1.1' }); off.T.error(new Error('x'));
    const none = client();
    none.init({ server: '' });
    none.T.event('run_start', { level: '1.1' });
    check('выключено в конфиге или нет адреса сервера — ничего не копится и не шлётся', off.T.queued() === 0 && none.T.queued() === 0 && (await off.T.flush()) === false && (await none.T.flush()) === false && !off.calls.length && !none.calls.length && !Object.keys(off.st).length && !Object.keys(none.st).length && !off.T.enabled() && !off.timers.length);

    const A = client();
    A.init({ server: srv.url });
    A.T.event('run_start', { mode: 'story', level: '1.1', hero: 'hunter' });
    A.T.event('junk', { nested: { a: 1 }, list: [1, 2], long: 'я'.repeat(500), ok: true, n: 3, bad: NaN });
    check('события копятся в очереди и в хранилище; отправка — раз в 30 с', A.T.queued() === 3 && JSON.parse(A.st.skyarc2d_tmq).length === 3 && A.timers.length === 1 && A.timers[0].ms === 30000 && A.T.enabled());
    const me = JSON.parse(A.st.skyarc2d_tm);
    check('номер установки — случайный, без личных данных', /^[a-f0-9]{32}$/.test(me.id) && Object.keys(me).sort().join() === 'id,off');
    const sent = await A.T.flush();
    const L = lines(srv.dir), start0 = L.find((e) => e.n === 'session_start'), run = L.find((e) => e.n === 'run_start'), junk = L.find((e) => e.n === 'junk');
    check('пачка принята сервером и записана в файл за сегодня', sent === true && L.length === 3 && A.T.queued() === 0 && JSON.parse(A.st.skyarc2d_tmq).length === 0, 'строк: ' + L.length);
    check('в строке — установка, сеанс, версия (из ?v= скрипта), платформа, язык, поля события', !!run && run.id === me.id && /^[a-f0-9]{16}$/.test(run.sid) && run.app === '1794810864' && run.plat === 'android' && run.lang === 'ru' && run.p.level === '1.1' && run.p.hero === 'hunter' && !!start0 && Math.abs(run.ts - Date.now()) < 5000);
    check('поля события: только числа, да/нет и короткие строки', !!junk && junk.p.nested === undefined && junk.p.list === undefined && junk.p.bad === undefined && junk.p.ok === true && junk.p.n === 3 && junk.p.long.length === 200);
    check('адрес игрока (IP) и модель устройства в файл не пишутся', !JSON.stringify(L).includes('127.0.0.1') && !JSON.stringify(L).includes('SM-G991B'));

    // сбои: window.onerror, необработанный отказ промиса, вручную; одинаковые — один раз
    const err = new Error('Не удалось прочитать x');
    err.stack = 'TypeError: Не удалось прочитать x\n    at World.update (file:///C:/Users/torej/Desktop/game/src/core/world.js?v=1794810864:120:15)\n    at loop (https://localhost/src/main.js?v=17:93:9)\n    at https://localhost/index.html:5:1';
    A.on.window.error({ error: err, message: 'ignored' });
    A.on.window.error({ error: err });
    A.on.window.unhandledrejection({ reason: new Error('promise boom') });
    A.T.error('ручной отчёт');
    check('сбои ловятся сами (onerror, unhandledrejection) и вручную; повтор того же сбоя не копится', A.T.queued() === 3);
    await A.T.flush();
    const E = lines(srv.dir).filter((e) => e.n === 'error'), e0 = E.find((e) => e.p.src === 'onerror');
    check('в отчёте о сбое — текст, стек, откуда пойман, система и браузер', E.length === 3 && !!e0 && e0.p.msg === 'Не удалось прочитать x' && e0.p.env === 'Android 14; Chrome 126' && E.some((e) => e.p.src === 'promise' && e.p.msg === 'promise boom') && E.some((e) => e.p.src === 'manual' && e.p.msg === 'ручной отчёт'));
    check('из стека убраны адрес страницы и путь на диске (имя пользователя)', !!e0 && !/Users|torej|file:|localhost|\?v=/.test(e0.p.stack) && e0.p.stack.includes('src/core/world.js:120:15') && e0.p.stack.includes('src/main.js:93:9') && e0.p.stack.includes('index.html:5:1'), e0 && e0.p.stack);
    for (let i = 0; i < 40; i++) A.T.error(new Error('разный сбой ' + i));
    check('за запуск — не больше 20 разных сбоев', A.T.queued() === 20 - 3);
    await A.T.flush();

    // нет сети: очередь ждёт в хранилище и не растёт без конца
    A.ctx.navigator.onLine = false;
    const n0 = A.calls.length;
    A.T.event('offline_1', {});
    check('без сети отправки нет, событие ждёт в очереди', (await A.T.flush()) === false && A.calls.length === n0 && A.T.queued() === 1);
    A.ctx.navigator.onLine = true; A.net = false;
    const f1 = await A.T.flush(), f2 = await A.T.flush();
    check('сервер недоступен — события остаются, повтор — реже', f1 === false && f2 === false && A.calls.length === n0 + 1 && A.T.queued() === 1);
    for (let i = 0; i < 300; i++) A.T.event('spam', { i });
    const q = JSON.parse(A.st.skyarc2d_tmq);
    check('очередь ограничена: старые события отбрасываются', A.T.queued() === 200 && q.length === 200 && q[q.length - 1].p.i === 299 && q[0].n === 'spam');

    // перезапуск игры: очередь из хранилища уходит на сервер, установка та же, сеанс новый
    const A2 = client(A.st);
    A2.init({ server: srv.url, appVersion: '1.2.0' });
    const before = lines(srv.dir).length;
    check('после перезапуска очередь восстановлена из хранилища', A2.T.queued() === 200);
    for (let i = 0; i < 6 && A2.T.queued(); i++) await A2.T.flush();
    const all = lines(srv.dir), spam = all.filter((e) => e.n === 'spam');
    check('отложенные события доставлены пачками; установка та же, сеансы разные', A2.T.queued() === 0 && all.length === before + 200 && spam.length === 199 && spam.every((e) => e.id === me.id && e.sid === run.sid && e.app === '1.2.0') && all.some((e) => e.n === 'session_start' && e.sid !== run.sid));

    // сворачивание: длина сеанса и немедленная отправка через sendBeacon
    A2.T.event('level_start', { level: '1.1' });
    await settle(1100);
    A2.hide();
    A2.on.window.pagehide();
    await settle(150);
    const bz = A2.beacons.map((b) => JSON.parse(b)), end = bz[0] && bz[0].ev.find((e) => e.n === 'session_end');
    check('при сворачивании пачка уходит через sendBeacon, один раз, с длиной сеанса', bz.length === 1 && bz[0].ev.length === 2 && !!end && end.p.dur >= 1 && end.p.dur <= 5 && A2.T.queued() === 0 && lines(srv.dir).some((e) => e.n === 'session_end' && e.p.dur === end.p.dur));
    A2.show();
    A2.beaconOk = false;
    A2.T.event('level_start', { level: '1.2' });
    const n1 = A2.calls.length;
    A2.hide();
    await settle(150);
    const ka = A2.calls[A2.calls.length - 1];
    check('sendBeacon недоступен — fetch с keepalive', A2.calls.length === n1 + 1 && ka.o.keepalive === true && A2.T.queued() === 0 && lines(srv.dir).filter((e) => e.n === 'session_end').length === 2);
    A2.show();

    // игрок выключил аналитику в настройках
    A2.T.event('before_off', {});
    A2.T.setEnabled(false);
    A2.T.event('after_off', {});
    const A3 = client(A.st);
    A3.init({ server: srv.url });
    A3.T.event('still_off', {});
    check('игрок выключил: очередь стёрта, выбор запомнен и после перезапуска', A2.T.queued() === 0 && !A2.T.enabled() && A2.T.available() && !A.st.skyarc2d_tmq && !A3.T.enabled() && A3.T.queued() === 0 && (await A3.T.flush()) === false);
    A3.T.setEnabled(true);
    A3.T.event('back_on', {});
    check('игрок включил обратно: события снова копятся, установка та же', A3.T.enabled() && A3.T.queued() === 2 && JSON.parse(A.st.skyarc2d_tm).id === me.id && (await A3.T.flush()) === true);
    let thrown = false;
    try { const X = client(); X.T.event('a', {}); X.T.error(null); X.T.setEnabled(true); await X.T.flush(); X.T.init(); X.T.init({ server: srv.url, enabled: true, storage: { get() { throw new Error('no'); }, set() { throw new Error('no'); } } }); X.T.event('a', { toString: null }); X.T.error(undefined); } catch (e) { thrown = true; }
    check('без init и при сбое хранилища исключений нет', !thrown);

    // ---------- сервер: проверки и пределы ----------
    const id = 'ab'.repeat(16), ev = (n, p, t) => ({ t: t || Date.now(), n, p: p || {} });
    const bad = [await send(srv, { ev: [ev('x')] }), await send(srv, { id: 'НЕ-HEX', ev: [] }), await send(srv, { id, ev: 'нет' }), await send(srv, 'не json')];
    check('сервер: пачка без номера установки или не JSON — отказ', bad.every((r) => r.code === 400));
    const names = await send(srv, { id, sid: 'cd'.repeat(8), sent: Date.now(), ev: [ev('ok_name'), ev('Плохое имя'), ev('UPPER'), ev('x'.repeat(50)), { n: 5 }, null] });
    check('сервер: события с негодными именами отбрасываются', names.code === 200 && names.n === 1 && names.dropped === 5);
    const many = await send(srv, { id, ev: Array.from({ length: 150 }, (_, i) => ev('bulk', { i })) });
    check('сервер: в пачке не больше 100 событий', many.n === 100 && many.dropped === 50);
    const fat = await send(srv, { id, ev: [ev('fat', Object.fromEntries(Array.from({ length: 24 }, (_, i) => ['k' + i, 'x'.repeat(300)])))] });
    check('сервер: слишком длинная строка события отбрасывается', fat.n === 0 && fat.dropped === 1);
    const huge = await send(srv, { id, ev: [ev('huge', { s: 'x'.repeat(100000) })] });
    check('сервер: тело запроса больше 64 КБ — отказ 413', huge.code === 413);
    const t5 = Date.now();
    await send(srv, { id, sent: t5 + 3600000, ev: [ev('clock', {}, t5 + 3600000 - 5000)] });   // часы устройства спешат на час
    const clock = lines(srv.dir).find((e) => e.n === 'clock');
    check('сервер: время события пересчитано в часы сервера', !!clock && Math.abs(clock.ts - clock.t - 5000) < 50 && Math.abs(clock.ts - t5) < 3000);
    const okOrigin = await send(srv, { id, ev: [ev('cors_ok')] }, { Origin: 'https://localhost' }), badOrigin = await send(srv, { id, ev: [ev('cors_bad')] }, { Origin: 'https://evil.example' });
    check('сервер: приложение (https://localhost) допущено, чужой сайт — нет', okOrigin.code === 200 && okOrigin.acao === 'https://localhost' && badOrigin.code === 403 && !lines(srv.dir).some((e) => e.n === 'cors_bad'));

    fs.mkdirSync(path.join(dir, 'limits'), { recursive: true });
    fs.writeFileSync(path.join(dir, 'limits', 'events-2020-01-01.jsonl'), '{}\n');
    fs.writeFileSync(path.join(dir, 'limits', 'events-' + today + '.jsonl'), '');
    const lim = await server('limits', { adminKey: '', limits: { events: 4 }, telemetry: { perInstallDay: 5, maxFileMb: 0.002, keepDays: 30 } });
    check('сервер: старые файлы событий удаляются, свежие остаются', !fs.existsSync(path.join(lim.dir, 'events-2020-01-01.jsonl')) && fs.existsSync(path.join(lim.dir, 'events-' + today + '.jsonl')));
    const cap = await send(lim, { id, ev: Array.from({ length: 8 }, () => ev('cap')) });
    check('сервер: событий в сутки с одной установки — не больше предела', cap.n === 5 && cap.dropped === 3);
    const fill = await send(lim, { id: 'cd'.repeat(16), ev: Array.from({ length: 5 }, () => ev('fill', { s: 'x'.repeat(280) })) });
    const full = await send(lim, { id: 'ef'.repeat(16), ev: [ev('late')] });
    check('сервер: файл за сутки не растёт больше предела', fill.n >= 1 && full.n === 0 && full.dropped === 1 && fs.statSync(path.join(lim.dir, 'events-' + today + '.jsonl')).size < 4096, 'принято ' + fill.n);
    const r4 = await send(lim, { id, ev: [] }), r5 = await send(lim, { id, ev: [] });
    check('сервер: частота пачек с одного адреса ограничена', r4.code === 200 && r5.code === 429);
    check('сервер без ADMIN_KEY: сводка выключена', (await fetch(lim.url + '/api/stats')).status === 404);

    // ---------- сводка ----------
    const st = await server('stats', { adminKey: 'secret-admin-key' });
    const a = 'a1'.repeat(16), b = 'b2'.repeat(16), s1 = '11'.repeat(8), s2 = '22'.repeat(8);
    const stack = 'TypeError: x is undefined\n    at World.update (src/core/world.js:120:15)\n    at loop (src/main.js:93:9)';
    await send(st, { id: a, sid: s1, app: '1.2.0', plat: 'android', lang: 'ru', sent: Date.now(), ev: [
      ev('session_start'), ev('run_start', { mode: 'story', level: '1.1' }), ev('level_start', { mode: 'story', level: '1.1' }), ev('level_start', { mode: 'story', level: '1.2' }),
      ev('run_end', { reason: 'dead', mode: 'story', level: '1.2', time: 200 }), ev('run_start', { mode: 'story', level: '1.1' }), ev('level_start', { mode: 'story', level: '1.1' }),
      ev('run_end', { reason: 'win', mode: 'story', level: '1.1', time: 150 }), ev('session_end', { dur: 120 }), ev('session_end', { dur: 300 })] });
    await send(st, { id: b, sid: s2, app: '1.2.0', plat: 'web', lang: 'en', sent: Date.now(), ev: [
      ev('session_start'), ev('run_start', { mode: 'story', level: '1.2' }), ev('level_start', { mode: 'story', level: '1.2' }), ev('run_end', { reason: 'dead', mode: 'story', level: '1.2', time: 90 }),
      ev('error', { msg: 'x is undefined', stack, src: 'onerror' }), ev('session_end', { dur: 60 }), ev('run_start', { mode: 'rift', level: 'rift' }), ev('level_start', { mode: 'rift', level: 'rift' }),
      ev('error', { msg: 'x is undefined', stack, src: 'onerror' }), ev('error', { msg: 'редкий сбой', stack: '', src: 'manual' }), ev('run_end', { reason: 'leave', mode: 'rift', level: 'rift', time: 30 })] });
    const noKey = await fetch(st.url + '/api/stats'), wrongKey = await fetch(st.url + '/api/stats', { headers: { 'X-Admin-Key': 'secret-admin-kez' } });
    const inUrl = await fetch(st.url + '/api/stats?key=secret-admin-key');
    check('сводка закрыта ключом администратора (ключ — только в заголовке)', noKey.status === 403 && wrongKey.status === 403 && inUrl.status === 403);
    const S = await fetch(st.url + '/api/stats?days=2', { headers: { Authorization: 'Bearer secret-admin-key' } }).then((r) => r.json());
    check('сводка: установки, сеансы, длина сеанса', S.installs === 2 && S.sessions === 2 && S.session.n === 2 && S.session.avg === 180 && S.session.median === 60 && S.days === 2 && S.byDay.length === 2, JSON.stringify(S.session));
    check('сводка: начато и закончено забегов', S.runs.started === 4 && S.runs.ended === 4 && S.runs.win === 1 && S.runs.dead === 2 && S.runs.leave === 1, JSON.stringify(S.runs));
    check('сводка: смерти по уровням', S.levels['1.2'].dead === 2 && S.levels['1.2'].start === 2 && S.levels['1.1'].dead === 0 && S.levels['1.1'].win === 1 && S.levels['1.1'].start === 2 && S.levels.rift.start === 1, JSON.stringify(S.levels));
    check('сводка: частые сбои — по убыванию, с местом в коде', S.errors.length === 2 && S.errors[0].msg === 'x is undefined' && S.errors[0].n === 2 && S.errors[0].installs === 1 && S.errors[0].at === 'at World.update (src/core/world.js:120:15)' && S.errors[1].n === 1, JSON.stringify(S.errors[0]));
    await st.close();   // отчёт по файлам — без сервера
    const rep = execFileSync(process.execPath, [path.join(ROOT, 'server/report.js'), '--dir', st.dir, '--days', '2'], { encoding: 'utf8' });
    check('report.js: сводка по файлам каталога данных', /Забеги: начато 4, закончено 4 — победа 1 \(25%\), смерть 2 \(50%\), выход 1/.test(rep) && /1\.2\s+2\s+2\s+0\s+100%/.test(rep) && rep.includes('средняя 3 мин 00 с') && rep.includes('×2') && rep.includes('x is undefined') && rep.includes('Установок: 2'));
    const st2 = await server('stats', { adminKey: 'secret-admin-key' });
    // сервер — в этом же процессе, поэтому отчёт запускается без ожидания «в лоб» (иначе сервер не сможет ответить)
    const report = (...args) => new Promise((res) => execFile(process.execPath, [path.join(ROOT, 'server/report.js'), '--url', st2.url, ...args], { encoding: 'utf8' }, (err, out, errOut) => res({ code: err ? err.code : 0, out, err: errOut })));
    const rep2 = await report('--key', 'secret-admin-key', '--days', '2', '--json'), rep3 = await report('--key', 'wrong');
    check('report.js: сводка с работающего сервера по ключу', rep2.code === 0 && JSON.parse(rep2.out).runs.started === 4 && rep3.code === 1 && /неверный ключ/.test(rep3.err), rep2.err || rep3.err.trim());
  } catch (e) {
    fails++; console.log('FAIL ' + e.stack);
  } finally {
    for (const s of servers) await s.close();
    fs.rmSync(dir, { recursive: true, force: true });
  }
  console.log(fails ? 'Ошибок: ' + fails : 'Все проверки аналитики пройдены');
  process.exit(fails ? 1 : 0);
})();
