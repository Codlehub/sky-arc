// Проверка сервера кооператива и рекордов (server/coop_server.js): комнаты, пересылка, закрытие, таблицы рекордов,
// готовность к хостингу — /healthz, CORS, предел тела запроса, ограничение частоты по IP.
// Облако, проверка покупок и аналитика — в tools/cloud_test.js, purchase_test.js, telemetry_test.js.
// Запуск: node tools/net_test.js  (сервер поднимается на свободном порту, данные пишутся во временный каталог)
const path = require('path'), os = require('os'), fs = require('fs'), nodeHttp = require('http'), net = require('net');
const { start } = require('../server/coop_server.js');

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const wait = (ms) => new Promise((r) => setTimeout(r, ms));

// клиент: очередь входящих сообщений и ожидание нужного
function client(url) {
  return new Promise((resolve, reject) => {
    const ws = new WebSocket(url), inbox = [], waiters = [];
    ws.onmessage = (m) => {
      const d = JSON.parse(m.data);
      const i = waiters.findIndex((w) => w.test(d));
      if (i >= 0) { const w = waiters.splice(i, 1)[0]; w.res(d); } else inbox.push(d);
    };
    ws.onerror = () => reject(new Error('ws error'));
    ws.onopen = () => resolve({
      ws,
      send: (o) => ws.send(JSON.stringify(o)),
      next: (test, ms) => new Promise((res, rej) => {
        const i = inbox.findIndex(test);
        if (i >= 0) return res(inbox.splice(i, 1)[0]);
        const w = { test, res };
        waiters.push(w);
        setTimeout(() => { const k = waiters.indexOf(w); if (k >= 0) { waiters.splice(k, 1); rej(new Error('timeout')); } }, ms || 2000);
      }),
    });
  });
}

(async () => {
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_net_test_')), file = path.join(dataDir, 'scores.json');
  const srv = await start({ port: 0, dataDir, quiet: true });
  const url = 'ws://127.0.0.1:' + srv.port + '/ws', http = 'http://127.0.0.1:' + srv.port;
  const extra = [];
  try {
    const host = await client(url);
    host.send({ t: 'create', name: 'Хозяин' });
    const room = await host.next((d) => d.t === 'joined');
    check('комната создаётся с кодом из 4 знаков', room.host && /^[A-Z2-9]{4}$/.test(room.code), room.code);

    const g1 = await client(url);
    g1.send({ t: 'join', code: room.code.toLowerCase(), name: 'Гость<1>' });
    const j1 = await g1.next((d) => d.t === 'joined');
    const pl = await host.next((d) => d.t === 'players');
    check('гость входит по коду (регистр не важен), хозяин видит список', !j1.host && pl.players.length === 2 && pl.players.some((p) => p.name === 'Гость1'));

    const bad = await client(url);
    bad.send({ t: 'join', code: 'ZZZZ', name: 'x' });
    check('несуществующая комната — ошибка', (await bad.next((d) => d.t === 'error')).msg === 'no_room');

    g1.send({ t: 'to', to: 'host', d: { k: 'in', mx: 1 } });
    const toHost = await host.next((d) => d.t === 'msg');
    check('гость → хозяину, с номером отправителя', toHost.from === j1.pid && toHost.d.mx === 1);
    const big = { k: 's', e: Array.from({ length: 3000 }, (_, i) => ({ x: i, y: i * 2, hp: 100 })) };
    host.send({ t: 'to', to: 'all', d: big });
    const snap = await g1.next((d) => d.t === 'msg' && d.d.k === 's');
    check('хозяин → всем: большой снимок (>64 КБ) доходит целиком', snap.d.e.length === 3000 && JSON.stringify(big).length > 65536);

    const g2 = await client(url), g3 = await client(url), g4 = await client(url);
    for (const g of [g2, g3]) g.send({ t: 'join', code: room.code, name: 'Г' });
    await g2.next((d) => d.t === 'joined'); await g3.next((d) => d.t === 'joined');
    g4.send({ t: 'join', code: room.code, name: 'Пятый' });
    check('в комнате не больше 4 игроков', (await g4.next((d) => d.t === 'error')).msg === 'full');

    g3.send({ t: 'leave' });
    const afterLeave = await host.next((d) => d.t === 'players' && d.left);
    check('ушедший гость пропадает из списка', afterLeave.players.length === 3);
    host.send({ t: 'lock', on: true });
    await wait(50);
    g4.send({ t: 'join', code: room.code, name: 'Поздний' });
    check('после начала забега вход закрыт', (await g4.next((d) => d.t === 'error')).msg === 'started');

    host.ws.close();
    const closed = await g1.next((d) => d.t === 'closed');
    check('хозяин вышел — комната закрывается у гостей', closed.reason === 'host_left' && !srv.rooms.has(room.code));

    // рекорды: дневной — по времени, недельный — по прибавке; у игрока хранится лучший результат
    const post = (o) => fetch(http + '/api/score', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(o) }).then((r) => r.json());
    const get = (b, k) => fetch(http + '/api/top?board=' + b + '&key=' + k).then((r) => r.json());
    await post({ board: 'daily', key: '20261116', name: 'Аня', hero: 'fox', time: 300 });
    await post({ board: 'daily', key: '20261116', name: 'Боря', hero: 'golem', time: 240 });
    const worse = await post({ board: 'daily', key: '20261116', name: 'Аня', hero: 'fox', time: 500 });
    const better = await post({ board: 'daily', key: '20261116', name: 'Аня', hero: 'fox', time: 200 });
    const day = await get('daily', '20261116');
    check('дневной рейтинг: быстрее — выше, хуже своего — не записывается', !worse.best && better.best && better.place === 1 && day.top.map((r) => r.name).join() === 'Аня,Боря' && day.top[0].time === 200);
    await post({ board: 'weekly', key: '202647', name: 'Аня', hero: 'fox', time: 400, pct: 85 });
    await post({ board: 'weekly', key: '202647', name: 'Боря', hero: 'golem', time: 300, pct: 115 });
    await post({ board: 'weekly', key: '202647', name: 'Вика', hero: 'angel', time: 250, pct: 115 });
    const week = await get('weekly', '202647');
    check('недельный рейтинг: по прибавке, при равенстве — по времени', week.top.map((r) => r.name).join() === 'Вика,Боря,Аня');
    const junk = await post({ board: 'daily', key: '20261116', name: 'X', time: 3 });
    check('невозможное время отклоняется', !!junk.err);
    await wait(2200);
    check('рекорды сохраняются в файл', JSON.parse(fs.readFileSync(file, 'utf8')).daily['20261116'].length === 2);
    for (const c of [g1, g2, g4, bad]) c.ws.close();

    // ---------- хостинг: проверка «жив», CORS, размер тела, частота запросов ----------
    const hz = await fetch(http + '/healthz');
    check('/healthz: сервер жив', hz.status === 200 && (await hz.json()).ok === true);
    // запрос «из браузера» со страницы origin; POST — попытка записать рекорд
    const from = (base, origin, row, headers) => fetch(base + (row ? '/api/score' : '/api/health'), { method: row ? 'POST' : 'GET', headers: Object.assign({ Origin: origin }, row ? { 'Content-Type': 'application/json' } : {}, headers), body: row ? JSON.stringify(row) : undefined })
      .then((r) => ({ code: r.status, acao: r.headers.get('access-control-allow-origin'), retry: r.headers.get('retry-after') }));
    // подключение WebSocket со страницы origin: true — сервер принял
    const upgrade = (port, origin) => new Promise((res) => {
      const req = nodeHttp.request({ host: '127.0.0.1', port, path: '/ws', headers: Object.assign({ Connection: 'Upgrade', Upgrade: 'websocket', 'Sec-WebSocket-Key': 'dGhlIHNhbXBsZSBub25jZQ==', 'Sec-WebSocket-Version': '13' }, origin ? { Origin: origin } : {}) });
      req.on('upgrade', (r, socket) => { socket.destroy(); res(true); });
      req.on('response', () => res(false));
      req.on('error', () => res(false));
      req.end();
    });
    const app = await from(http, 'https://localhost');
    const pre = await fetch(http + '/api/cloud/save', { method: 'OPTIONS', headers: { Origin: 'https://localhost', 'Access-Control-Request-Method': 'POST', 'Access-Control-Request-Headers': 'content-type' } });
    check('CORS: приложение (Capacitor, https://localhost) допущено, предварительный запрос проходит', app.code === 200 && app.acao === 'https://localhost' && pre.status === 204 && pre.headers.get('access-control-allow-origin') === 'https://localhost' && /POST/.test(pre.headers.get('access-control-allow-methods')) && /Content-Type/i.test(pre.headers.get('access-control-allow-headers')));
    const dev = [];
    for (const o of ['http://localhost:8765', 'null', 'http://192.168.1.5:8765', 'capacitor://localhost']) dev.push(await from(http, o));
    check('CORS: локальная разработка — страница с диска, localhost и локальная сеть', dev.every((r) => r.code === 200 && r.acao) && dev[1].acao === 'null');
    const row = { board: 'daily', key: '20261117', name: 'Чужой', hero: 'fox', time: 100 };
    const evil = await from(http, 'https://evil.example'), evilPost = await from(http, 'https://evil.example', row);
    check('CORS: чужой сайт получает отказ и ничего не записывает', evil.code === 403 && !evil.acao && evilPost.code === 403 && (await get('daily', '20261117')).top.length === 0);
    check('CORS: WebSocket — приложение и запрос без Origin приняты, чужой сайт — нет', (await upgrade(srv.port, 'https://localhost')) && (await upgrade(srv.port)) && !(await upgrade(srv.port, 'https://evil.example')));
    const bigBody = await fetch(http + '/api/score', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(Object.assign({ pad: 'x'.repeat(20000) }, row)) });
    check('тело запроса больше предела — отказ 413', bigBody.status === 413 && (await get('daily', '20261117')).top.length === 0);
    // кривой запрос не роняет сервер
    const rawReq = (text) => new Promise((res) => { const s = net.connect(srv.port, '127.0.0.1', () => s.write(text)); let out = ''; s.on('data', (d) => { out += d; s.destroy(); }); s.on('close', () => res(out.split('\r\n')[0])); s.on('error', () => res('')); });
    const crooked = await rawReq('GET // HTTP/1.1\r\nHost: x\r\n\r\n');
    check('кривой адрес запроса — ответ 400, сервер работает дальше', / 400 /.test(crooked) && (await fetch(http + '/healthz')).status === 200, crooked);

    // свой список страниц (CORS_ORIGINS), сервер за обратным прокси (TRUST_PROXY=1), ограничение частоты
    const strict = await start({ port: 0, dataDir: path.join(dataDir, 'strict'), quiet: true, origins: 'https://game.example.com/', trustProxy: 1, limits: { score: 3 } });
    extra.push(strict);
    const sUrl = 'http://127.0.0.1:' + strict.port, lst = [];
    for (const o of ['https://game.example.com', 'https://localhost', 'http://192.168.1.5:8765', 'null']) lst.push((await from(sUrl, o)).code);
    check('CORS_ORIGINS: приложение и только перечисленные страницы', lst.join() === '200,200,403,403', lst.join());
    const codes = [];
    for (let i = 0; i < 4; i++) codes.push(await from(sUrl, 'https://localhost', Object.assign({}, row, { name: 'Игрок' + i }), { 'X-Forwarded-For': '203.0.113.7' }));
    const other = await from(sUrl, 'https://localhost', Object.assign({}, row, { name: 'Другой' }), { 'X-Forwarded-For': '198.51.100.9, 203.0.113.8' });
    check('частота запросов с одного адреса ограничена (429 и Retry-After)', codes.map((r) => r.code).join() === '200,200,200,429' && codes[3].retry === '60', codes.map((r) => r.code).join());
    check('за обратным прокси адрес игрока берётся из X-Forwarded-For: другой игрок не страдает', other.code === 200);
    await strict.close();
    check('при остановке сервера рекорды сразу записываются на диск', JSON.parse(fs.readFileSync(path.join(dataDir, 'strict', 'scores.json'), 'utf8')).daily['20261117'].length === 4);
    const open = await start({ port: 0, dataDir: path.join(dataDir, 'open'), quiet: true, origins: '*', rateScale: 0, limits: { score: 1 } });
    extra.push(open);
    const oUrl = 'http://127.0.0.1:' + open.port, any = await from(oUrl, 'https://any.example', row), any2 = await from(oUrl, 'https://any.example', row);
    check('CORS_ORIGINS=* открывает сервер всем; RATE_LIMIT=0 снимает ограничение частоты', any.code === 200 && any.acao === '*' && any2.code === 200);
  } catch (e) {
    fails++; console.log('FAIL ' + e.stack);
  } finally {
    await srv.close();
    for (const s of extra) await s.close();
    fs.rmSync(dataDir, { recursive: true, force: true });
  }
  console.log(fails ? 'Ошибок: ' + fails : 'Все проверки сети пройдены');
  process.exit(fails ? 1 : 0);
})();
