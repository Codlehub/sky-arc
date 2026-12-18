// Проверка сервера на ноутбуке через туннель — то же, что делает игра: кооператив (WebSocket), рекорды, облачное сохранение, аналитика.
//   node tools/laptop_probe.js [https://….trycloudflare.com]   (без адреса — server/data/address.txt)
const fs = require('fs'), path = require('path'), crypto = require('crypto');
const url = (process.argv[2] || fs.readFileSync(path.join(__dirname, '..', 'server', 'data', 'address.txt'), 'utf8')).replace(/^﻿/, '').trim().replace(/\/+$/, '');
const H = { 'Content-Type': 'application/json', Origin: 'https://localhost' };
let fails = 0;
const ok = (c, msg) => { console.log((c ? 'OK   ' : 'FAIL ') + msg); if (!c) fails++; };
const post = (p, o) => fetch(url + p, { method: 'POST', headers: H, body: JSON.stringify(o) }).then(async (r) => ({ code: r.status, body: await r.json().catch(() => null), cors: r.headers.get('access-control-allow-origin') }));
(async () => {
  console.log('сервер: ' + url);
  const h = await fetch(url + '/api/health').then((r) => r.json()).catch(() => null);
  ok(h && h.ok, 'сервер отвечает');
  // кооператив: два игрока в одной комнате
  const ws = (u) => new Promise((res, rej) => { const s = new WebSocket(u); s.onopen = () => res(s); s.onerror = () => rej(new Error('ws')); });
  const next = (s) => new Promise((res) => { s.onmessage = (m) => res(JSON.parse(m.data)); });
  try {
    const wsu = url.replace(/^http/, 'ws') + '/ws', a = await ws(wsu), b = await ws(wsu);
    a.send(JSON.stringify({ t: 'create', name: 'Проверка' })); const j = await next(a);
    ok(j.t === 'joined' && j.code, 'кооператив: комната создана (' + j.code + ')');
    const pa = next(a); b.send(JSON.stringify({ t: 'join', code: j.code, name: 'Гость' })); const jb = await next(b);
    ok(jb.t === 'joined' && jb.code === j.code, 'кооператив: второй игрок вошёл');
    const seen = await Promise.race([pa, new Promise((r) => setTimeout(() => r(null), 4000))]);
    ok(!!seen, 'кооператив: хозяин увидел гостя (' + (seen && seen.t) + ')');
    a.close(); b.close();
  } catch (e) { ok(false, 'кооператив: ' + e.message); }
  // рекорды
  const top = await fetch(url + '/api/top?board=test&key=probe&n=3').then((r) => r.json()).catch(() => null);
  ok(top && Array.isArray(top.top), 'рекорды читаются');
  // облачное сохранение
  const A = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789', rnd = (n) => Array.from(crypto.randomBytes(n), (b) => A[b % A.length]).join('');
  const id = rnd(10), secret = rnd(14);   // как в игре (src/platform/cloud.js)
  const sv = await post('/api/cloud/save', { id, secret, lastSaveAt: Date.now(), save: JSON.stringify({ probe: true, coins: 5 }) });
  ok(sv.code === 200, 'облако: сохранение записано (' + sv.code + (sv.body && sv.body.err ? ' ' + sv.body.err : '') + ')');
  ok(sv.cors === 'https://localhost', 'облако: приложению разрешено обращаться');
  const ld = await post('/api/cloud/load', { id, secret, since: 0 });
  ok(ld.code === 200 && ld.body && String(ld.body.save || '').includes('"coins":5'), 'облако: сохранение читается');
  const bad = await post('/api/cloud/load', { id, secret: (secret[0] === 'A' ? 'B' : 'A') + secret.slice(1), since: 0 });
  ok(bad.code !== 200, 'облако: чужой ключ не подходит (' + bad.code + ')');
  const del = await post('/api/cloud/delete', { id, secret });
  ok(del.code === 200, 'облако: удаление аккаунта');
  const ev = await fetch(url + '/api/events', { method: 'POST', headers: { 'Content-Type': 'text/plain', Origin: 'https://localhost' }, body: JSON.stringify({ v: 1, events: [] }) }).then((r) => r.status).catch(() => 0);
  ok(ev > 0 && ev < 500, 'аналитика: сервер принимает (' + ev + ')');
  const foreign = await fetch(url + '/api/health', { headers: { Origin: 'https://evil.example' } }).then((r) => r.headers.get('access-control-allow-origin')).catch(() => null);
  ok(!foreign, 'чужой сайт не допущен');
  console.log(fails ? 'Ошибок: ' + fails : 'Сервер на ноутбуке работает');
  process.exit(fails ? 1 : 0);
})();
