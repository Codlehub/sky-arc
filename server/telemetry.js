// Аналитика и отчёты о сбоях: события игры (src/platform/telemetry.js) пишутся в <каталог данных>/events-ГГГГ-ММ-ДД.jsonl
// (сутки — по времени сервера, UTC), по строке на событие: {ts, t, id, sid, app, plat, lang, n, p}.
//   ts — когда сервер принял, t — когда случилось (по часам сервера), id — случайный номер установки, sid — сеанс,
//   n — имя события, p — поля. Сбой — событие 'error' {msg, stack, src, env}. Адрес (IP) игрока в файл не пишется.
// Ограничения: событий в пачке, длина строки, событий в сутки на установку, размер файла за сутки; старые файлы удаляются.
const fs = require('fs'), path = require('path'), { StringDecoder } = require('string_decoder');

const NAME = /^[a-z][a-z0-9_.:-]{0,39}$/, HEX = /^[a-f0-9]{8,40}$/, KEY = /^[A-Za-z0-9_]{1,24}$/, FILE = /^events-(\d{4}-\d{2}-\d{2})\.jsonl$/;
const DAY = 86400000, MAX_LINE = 4096;
const dayOf = (ms) => new Date(ms).toISOString().slice(0, 10);
const str = (v, n) => String(v === undefined || v === null ? '' : v).replace(/[\u0000-\u0008\u000b-\u001f]/g, '').slice(0, n);

// поля события: только числа, да/нет и короткие строки — вложенные объекты и лишние ключи отбрасываются
function props(p) {
  const out = {};
  if (!p || typeof p !== 'object' || Array.isArray(p)) return out;
  let n = 0;
  for (const k of Object.keys(p)) {
    if (n >= 24) break;
    const v = p[k];
    if (!KEY.test(k)) continue;
    if (typeof v === 'number' ? isFinite(v) : typeof v === 'boolean') out[k] = v;
    else if (typeof v === 'string') out[k] = str(v, k === 'stack' ? 2000 : 300);
    else continue;
    n++;
  }
  return out;
}

function eachLine(file, fn) {
  let fd;
  try { fd = fs.openSync(file, 'r'); } catch (e) { return; }
  const buf = Buffer.alloc(1 << 20), dec = new StringDecoder('utf8');
  let rest = '', n;
  try {
    while ((n = fs.readSync(fd, buf, 0, buf.length, null)) > 0) {
      const parts = (rest + dec.write(buf.subarray(0, n))).split('\n');
      rest = parts.pop();
      for (const l of parts) if (l) fn(l);
    }
    if (rest) fn(rest);
  } finally { fs.closeSync(fd); }
}

// Сводка за последние days суток: установки, сеансы и их длина, забеги, смерти по уровням, частые сбои.
// События игры: session_start, session_end {dur}, run_start {mode, level}, level_start {mode, level},
// run_end {reason: 'win'|'dead'|'leave', mode, level, time}, error {msg, stack}.
function summarize(dir, days, now) {
  days = Math.max(1, Math.min(90, Math.round(+days) || 7)); now = now || Date.now();
  const S = { from: dayOf(now - (days - 1) * DAY), to: dayOf(now), days, events: 0, installs: 0, sessions: 0, session: { n: 0, avg: 0, median: 0, p90: 0 },
    runs: { started: 0, ended: 0, win: 0, dead: 0, leave: 0 }, levels: {}, errors: [], names: {}, byDay: [] };
  const ids = new Set(), sess = new Map(), errs = new Map();
  const lvl = (e) => { const k = str(e.p.level || e.p.mode || '?', 24); return S.levels[k] || (S.levels[k] = { start: 0, dead: 0, win: 0 }); };
  for (let i = days - 1; i >= 0; i--) {
    const day = dayOf(now - i * DAY), d = { day, events: 0, installs: 0, sessions: 0, started: 0, win: 0, dead: 0, errors: 0 }, dIds = new Set(), dSess = new Set();
    eachLine(path.join(dir, 'events-' + day + '.jsonl'), (line) => {
      let e;
      try { e = JSON.parse(line); } catch (x) { return; }
      if (!e || typeof e.n !== 'string') return;
      e.p = e.p || {};
      const sk = e.id + '/' + e.sid;
      S.events++; d.events++; S.names[e.n] = (S.names[e.n] || 0) + 1;
      ids.add(e.id); dIds.add(e.id); dSess.add(sk);
      if (!sess.has(sk)) sess.set(sk, 0);
      if (e.n === 'session_end' && e.p.dur > sess.get(sk)) sess.set(sk, +e.p.dur);
      else if (e.n === 'run_start') { S.runs.started++; d.started++; }
      else if (e.n === 'level_start') lvl(e).start++;
      else if (e.n === 'run_end') {
        const r = e.p.reason === 'win' ? 'win' : e.p.reason === 'dead' ? 'dead' : 'leave';
        S.runs.ended++; S.runs[r]++;
        if (r !== 'leave') { lvl(e)[r]++; d[r]++; }
      } else if (e.n === 'error') {
        const msg = str(e.p.msg, 160), at = str(String(e.p.stack || '').split('\n').map((s) => s.trim()).filter((s) => s && s !== msg && !s.endsWith(msg))[0] || '', 160), k = msg + '\n' + at;
        const x = errs.get(k) || { msg, at, n: 0, ids: new Set(), apps: new Set(), last: 0 };
        x.n++; x.ids.add(e.id); if (e.app) x.apps.add(e.app); x.last = Math.max(x.last, +e.ts || 0);
        errs.set(k, x); d.errors++;
      }
    });
    d.installs = dIds.size; d.sessions = dSess.size;
    S.byDay.push(d);
  }
  S.installs = ids.size; S.sessions = sess.size;
  const durs = [...sess.values()].filter((v) => v > 0).sort((a, b) => a - b);
  if (durs.length) S.session = { n: durs.length, avg: Math.round(durs.reduce((s, v) => s + v, 0) / durs.length), median: durs[Math.floor((durs.length - 1) / 2)], p90: durs[Math.floor((durs.length - 1) * 0.9)] };
  S.errors = [...errs.values()].sort((a, b) => b.n - a.n).slice(0, 20).map((x) => ({ msg: x.msg, at: x.at, n: x.n, installs: x.ids.size, apps: [...x.apps].slice(0, 5), last: x.last ? new Date(x.last).toISOString() : '' }));
  return S;
}

function telemetry(o) {
  const dir = o.dataDir, log = o.log || (() => {});
  const maxBatch = o.maxBatch || 100, perInstall = o.perInstallDay || 5000, maxFile = (o.maxFileMb || 64) * 1024 * 1024, keepDays = o.keepDays || 90;
  const file = (day) => path.join(dir, 'events-' + day + '.jsonl');
  let cur = '', size = 0, full = false, cache = null;
  const perId = new Map();
  function open(day) {
    if (day === cur) return;
    cur = day; perId.clear(); full = false;
    try { size = fs.statSync(file(day)).size; } catch (e) { size = 0; }
    cleanup();
  }
  // Принять пачку: { id, sid, app, plat, lang, sent, ev: [{ t, n, p, s }] }. sent и t — часы устройства: время события пересчитывается в часы сервера.
  function ingest(b) {
    if (!b || typeof b.id !== 'string' || !HEX.test(b.id) || !Array.isArray(b.ev)) return { code: 400, body: { err: 'bad' } };
    const now = Date.now(), sent = +b.sent || now;
    open(dayOf(now));
    const head = { id: b.id, sid: HEX.test(b.sid) ? b.sid : '', app: str(b.app, 24), plat: str(b.plat, 16), lang: str(b.lang, 5) };
    if (!perId.has(b.id) && perId.size > 100000) return { code: 200, body: { ok: true, n: 0, dropped: b.ev.length } };   // случайные номера установок не копят память
    let used = perId.get(b.id) || 0, dropped = Math.max(0, b.ev.length - maxBatch), out = '', n = 0;
    for (const e of b.ev.slice(0, maxBatch)) {
      if (!e || typeof e.n !== 'string' || !NAME.test(e.n) || used >= perInstall || size + out.length >= maxFile) { dropped++; continue; }
      const age = sent - +e.t, line = JSON.stringify({ ts: now, t: age >= 0 && age < 30 * DAY ? now - age : now, id: head.id, sid: HEX.test(e.s) ? e.s : head.sid, app: head.app, plat: head.plat, lang: head.lang, n: e.n, p: props(e.p) });
      if (line.length > MAX_LINE) { dropped++; continue; }
      out += line + '\n'; n++; used++;
    }
    perId.set(b.id, used);
    if (size + out.length >= maxFile && !full) { full = true; log('аналитика: файл за сутки достиг предела, события отбрасываются до завтра'); }
    if (out) {
      try { fs.mkdirSync(dir, { recursive: true }); fs.appendFileSync(file(cur), out); size += Buffer.byteLength(out); cache = null; }
      catch (e) { log('не удалось записать события', e.message); return { code: 500, body: { err: 'write' } }; }
    }
    return { code: 200, body: { ok: true, n, dropped } };
  }
  // файлы старше keepDays суток удаляются (при запуске и при смене суток)
  function cleanup() {
    const min = dayOf(Date.now() - keepDays * DAY);
    let names = [];
    try { names = fs.readdirSync(dir); } catch (e) { return; }
    for (const name of names) { const m = FILE.exec(name); if (m && m[1] < min) { try { fs.unlinkSync(path.join(dir, name)); } catch (e) { /* занят */ } } }
  }
  // сводка пересчитывается не чаще раза в 30 с
  function stats(days) {
    days = Math.max(1, Math.min(90, Math.round(+days) || 7));
    if (!cache || cache.days !== days || Date.now() - cache.at > 30000) cache = { days, at: Date.now(), S: summarize(dir, days) };
    return cache.S;
  }
  cleanup();
  return { ingest, stats, cleanup };
}

module.exports = telemetry;
module.exports.summarize = summarize;
