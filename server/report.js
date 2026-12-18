// Сводка аналитики Sky Arc 2D: забеги, смерти по уровням, длина сеанса, частые сбои.
//   node server/report.js [--days 7] [--dir каталог]      по файлам events-*.jsonl (каталог данных: --dir, DATA_DIR или server/data)
//   node server/report.js --url https://адрес [--key КЛЮЧ]  с работающего сервера: GET /api/stats (ключ — ADMIN_KEY, можно из окружения)
//   --json — вывести сводку как есть (JSON)
const path = require('path');
const { summarize } = require('./telemetry.js');

const time = (s) => (s >= 3600 ? Math.floor(s / 3600) + ' ч ' : '') + Math.floor((s % 3600) / 60) + ' мин ' + String(Math.round(s % 60)).padStart(2, '0') + ' с';
const pct = (a, b) => (b ? Math.round((a / b) * 100) + '%' : '—');
const pad = (s, n) => String(s).padEnd(n);
const num = (s, n) => String(s).padStart(n);
// порядок уровней: 1.1, 1.2, … 5.5, потом режимы по алфавиту
const byLevel = (a, b) => { const x = a.split('.').map(Number), y = b.split('.').map(Number), nx = x.some(isNaN), ny = y.some(isNaN); return nx !== ny ? (nx ? 1 : -1) : nx ? a.localeCompare(b) : x[0] - y[0] || x[1] - y[1]; };

function format(S) {
  const out = [], R = S.runs;
  out.push('Sky Arc 2D — сводка за ' + S.days + ' сут. (' + S.from + ' … ' + S.to + ', время сервера UTC)');
  out.push('Установок: ' + S.installs + '   сеансов: ' + S.sessions + '   событий: ' + S.events);
  out.push('Длина сеанса: ' + (S.session.n ? 'средняя ' + time(S.session.avg) + ', медиана ' + time(S.session.median) + ', 90% короче ' + time(S.session.p90) + ' (сеансов с длиной: ' + S.session.n + ')' : 'нет данных'));
  out.push('');
  out.push('Забеги: начато ' + R.started + ', закончено ' + R.ended + ' — победа ' + R.win + ' (' + pct(R.win, R.ended) + '), смерть ' + R.dead + ' (' + pct(R.dead, R.ended) + '), выход ' + R.leave + ' (' + pct(R.leave, R.ended) + ')');
  const lv = Object.keys(S.levels).sort(byLevel);
  if (lv.length) {
    out.push('');
    out.push('Смерти по уровням:');
    out.push('  ' + pad('уровень', 12) + num('входов', 8) + num('смертей', 9) + num('побед', 7) + num('смертей/вход', 14));
    for (const k of lv) { const L = S.levels[k]; out.push('  ' + pad(k, 12) + num(L.start, 8) + num(L.dead, 9) + num(L.win, 7) + num(pct(L.dead, L.start), 14)); }
  }
  out.push('');
  out.push(S.errors.length ? 'Частые сбои:' : 'Сбоев нет.');
  S.errors.forEach((e, i) => {
    out.push('  ' + (i + 1) + '. ×' + e.n + ' (установок: ' + e.installs + (e.apps.length ? ', версии: ' + e.apps.join(', ') : '') + (e.last ? ', последний: ' + e.last.slice(0, 16).replace('T', ' ') : '') + ')');
    out.push('     ' + e.msg + (e.at ? '\n     ' + e.at : ''));
  });
  if (S.byDay.length > 1) {
    out.push('');
    out.push('По дням:');
    out.push('  ' + pad('день', 12) + num('установок', 10) + num('сеансов', 9) + num('забегов', 9) + num('побед', 7) + num('смертей', 9) + num('сбоев', 7));
    for (const d of S.byDay) out.push('  ' + pad(d.day, 12) + num(d.installs, 10) + num(d.sessions, 9) + num(d.started, 9) + num(d.win, 7) + num(d.dead, 9) + num(d.errors, 7));
  }
  const names = Object.keys(S.names).sort((a, b) => S.names[b] - S.names[a]);
  if (names.length) { out.push(''); out.push('События: ' + names.map((n) => n + ' ' + S.names[n]).join(', ')); }
  return out.join('\n');
}

async function main(argv) {
  const arg = (name) => { const i = argv.indexOf('--' + name); return i >= 0 ? argv[i + 1] : undefined; };
  const days = +arg('days') || 7, url = arg('url');
  let S;
  if (url) {
    const key = arg('key') || process.env.ADMIN_KEY || '';
    const r = await fetch(url.replace(/\/+$/, '') + '/api/stats?days=' + days, { headers: { 'X-Admin-Key': key } });
    if (!r.ok) { console.error('Сервер ответил ' + r.status + (r.status === 403 ? ': неверный ключ администратора (--key или ADMIN_KEY)' : r.status === 404 ? ': на сервере не задан ADMIN_KEY' : '')); return 1; }
    S = await r.json();
  } else S = summarize(path.resolve(arg('dir') || process.env.DATA_DIR || path.join(__dirname, 'data')), days);
  console.log(argv.includes('--json') ? JSON.stringify(S, null, 2) : format(S));
  return 0;
}

module.exports = { format };
if (require.main === module) main(process.argv.slice(2)).then((code) => process.exit(code), (e) => { console.error('Не удалось получить сводку: ' + e.message); process.exit(1); });
