// Пополнение zCoin с сайта (/topup): перевод монет приложения «Зердели» в игру. Только в одну сторону.
// Игрок подтверждает обе стороны одноразовыми кодами: UID и код игры (Настройки → «Данные»), UID и код «Зердели».
//   uid     — номер игрока из 9 цифр: публичный, не связан с секретом записи облака;
//   код     — 6 цифр, 10 минут, одно использование, 5 попыток; в памяти, только хэш;
//   перевод — журнал <каталог данных>/topup/tx/<txId>.json: запись появляется ДО списания, поэтому сбой на любом шаге виден:
//     debiting — исход списания неизвестен (спрашиваем status), paid — списано, не начислено, done, failed, review (сутки без ответа).
// Начисление идёт в общий кошелёк (wallet.grant) и идемпотентно по txId: повтор и перезапуск сервера не начислят дважды.
// Код «Зердели» не сохраняется и не попадает в журнал. После FAILS отказов за час игрок и UID «Зердели» ждут час: подбирать
// чужие коды через сайт нельзя. Несостоявшиеся переводы старше KEEP_FAILED удаляются.
const fs = require('fs'), path = require('path'), crypto = require('crypto');

const ID = /^[A-Z2-9]{10}$/, UID = /^[1-9]\d{8}$/, TX = /^[A-Za-z0-9_-]{16,40}$/, ZUID = /^[A-Za-z0-9_-]{3,40}$/, ZCODE = /^[A-Za-z0-9-]{4,16}$/;
const CODE_TTL = 10 * 60000, SESSION_TTL = 30 * 60000, TRIES = 5, GIVE_UP = 24 * 3600000, NOT_FOUND_AFTER = 2 * 60000, HOUR = 3600000, FAILS = 5, KEEP_FAILED = 30 * 86400000;
const sha = (s) => crypto.createHash('sha256').update(String(s)).digest();
const day = (t) => Math.floor(t / 86400000);

// o: { dataDir, cloud, wallet, source — server/zerdeli.js, log, rate, min, max, dayMax, now() }
module.exports = function topup(o) {
  const dir = path.join(o.dataDir, 'topup'), txDir = path.join(dir, 'tx'), log = o.log || (() => {}), now = o.now || Date.now;
  const rate = o.rate > 0 ? +o.rate : 1, min = o.min > 0 ? +o.min : 1, max = o.max > 0 ? +o.max : 5000, dayMax = o.dayMax > 0 ? +o.dayMax : 10000;
  const enabled = !!(o.source && o.source.configured);
  const codes = new Map(), sessions = new Map(), txs = new Map(), busy = new Set();
  const readJson = (f) => { try { return JSON.parse(fs.readFileSync(f, 'utf8')); } catch (e) { if (e.code === 'ENOENT') return null; throw e; } };
  function writeJson(f, v) {
    fs.mkdirSync(path.dirname(f), { recursive: true });
    const tmp = f + '.' + process.pid + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(v));
    fs.renameSync(tmp, f);
  }
  const txFile = (t) => path.join(txDir, t + '.json'), uidFile = (u) => path.join(dir, 'uid', u + '.json'), byId = (id) => path.join(dir, 'byid', id + '.json');
  const put = (rec) => { rec.updatedAt = now(); txs.set(rec.tx, rec); writeJson(txFile(rec.tx), rec); };
  try { for (const n of fs.readdirSync(txDir)) if (n.endsWith('.json')) { const r = readJson(path.join(txDir, n)); if (r && r.tx) txs.set(r.tx, r); } } catch (e) { if (e.code !== 'ENOENT') throw e; }

  function uidOf(id) {
    const had = readJson(byId(id));
    if (had && UID.test(had.uid)) return had.uid;
    let uid;
    do uid = String(crypto.randomInt(100000000, 1000000000)); while (fs.existsSync(uidFile(uid)));
    writeJson(uidFile(uid), { id }); writeJson(byId(id), { uid });
    return uid;
  }
  // POST /api/link/code {id, secret} — игра просит одноразовый код для сайта (новый код отменяет прежний)
  function code(m) {
    if (!m || !ID.test(String(m.id || '')) || !o.cloud.check(m.id, m.secret)) return { code: 403, body: { err: 'auth' } };
    const uid = uidOf(m.id), c = String(crypto.randomInt(0, 1000000)).padStart(6, '0');
    codes.set(uid, { id: m.id, hash: sha(uid + ':' + c), exp: now() + CODE_TTL, tries: 0 });
    return { code: 200, body: { uid, code: c, ttl: CODE_TTL / 1000 } };
  }
  const view = (r) => ({ tx: r.tx, state: r.state === 'done' || r.state === 'failed' || r.state === 'review' ? r.state : 'pending', reason: r.reason || '', amount: r.amount, zc: r.zc, at: r.at });
  const history = (id) => [...txs.values()].filter((r) => r.id === id).sort((a, b) => b.at - a.at).slice(0, 10).map(view);

  // POST /api/topup/session {uid, code} — вход на сайт; неверный UID и неверный код снаружи неотличимы
  function session(m) {
    if (!enabled) return { code: 503, body: { err: 'disabled' } };
    const uid = String((m && m.uid) || ''), c = codes.get(uid), bad = { code: 403, body: { err: 'code' } };
    if (!UID.test(uid) || !c) return bad;
    if (c.exp < now() || ++c.tries > TRIES) { codes.delete(uid); return bad; }
    if (!crypto.timingSafeEqual(c.hash, sha(uid + ':' + String(m.code || '')))) return bad;
    codes.delete(uid);
    const token = crypto.randomBytes(32).toString('hex');
    sessions.set(token, { id: c.id, uid, exp: now() + SESSION_TTL });
    return { code: 200, body: { token, uid, balance: o.wallet.balanceOf(c.id), history: history(c.id) } };
  }
  function who(token) {
    const s = typeof token === 'string' ? sessions.get(token) : null;
    if (!s) return null;
    if (s.exp < now()) { sessions.delete(token); return null; }
    return s;
  }
  // сколько сегодня уже переведено (несостоявшиеся переводы не считаются)
  const today = (key, val) => { let n = 0; for (const r of txs.values()) if (r[key] === val && r.state !== 'failed' && day(r.at) === day(now())) n += r.amount; return n; };

  const fails = (key, val) => { let n = 0; for (const r of txs.values()) if (r[key] === val && r.state === 'failed' && r.reason !== 'config' && r.reason !== 'no_debit' && now() - r.at < HOUR) n++; return n; };

  function settle(rec, res) {
    if (res.status === 'ok') {
      if (rec.state !== 'paid') { rec.state = 'paid'; put(rec); }
      o.wallet.grant(rec.id, rec.zc, 'topup:' + rec.tx);
      rec.state = 'done'; put(rec);
      log('пополнение: ' + rec.uid + ' +' + rec.zc + ' zCoin, перевод ' + rec.tx);
    } else if (res.status === 'declined') { rec.state = 'failed'; rec.reason = res.reason || 'declined'; put(rec); }
    return rec;
  }
  // POST /api/topup/transfer {token, tx, zuid, zcode, amount}; tx придумывает страница: повтор того же tx не создаёт второй перевод
  async function transfer(m) {
    if (!enabled) return { code: 503, body: { err: 'disabled' } };
    const s = who(m && m.token);
    if (!s) return { code: 401, body: { err: 'session' } };
    const tx = String(m.tx || ''), zuid = String(m.zuid || ''), zcode = String(m.zcode || ''), amount = m.amount;
    if (!TX.test(tx) || !ZUID.test(zuid) || !ZCODE.test(zcode) || !Number.isInteger(amount)) return { code: 400, body: { err: 'bad' } };
    const old = txs.get(tx);
    if (old) return old.id === s.id ? { code: 200, body: view(old) } : { code: 409, body: { err: 'tx' } };
    const zc = Math.floor(amount * rate);
    if (amount < min || amount > max || zc < 1) return { code: 400, body: { err: 'amount', min, max } };
    if (today('id', s.id) + amount > dayMax || today('zuid', zuid) + amount > dayMax) return { code: 409, body: { err: 'day', dayMax } };
    if (busy.has(s.id) || busy.has('z:' + zuid)) return { code: 409, body: { err: 'busy' } };
    if (fails('id', s.id) >= FAILS || fails('zuid', zuid) >= FAILS) return { code: 429, body: { err: 'fails' } };
    const locks = [s.id, 'z:' + zuid, 'tx:' + tx];
    for (const k of locks) busy.add(k);
    try {
      const rec = { tx, id: s.id, uid: s.uid, zuid, amount, zc, state: 'debiting', at: now(), tries: 0, nextAt: now() + 30000 };
      put(rec);
      settle(rec, await o.source.debit({ txId: tx, uid: zuid, code: zcode, amount, gameUid: s.uid }));
      return { code: 200, body: view(rec) };
    } finally { for (const k of locks) busy.delete(k); }
  }
  // POST /api/topup/status {token, tx?} — исход перевода, баланс и история
  function status(m) {
    const s = who(m && m.token);
    if (!s) return { code: 401, body: { err: 'session' } };
    const r = txs.get(String((m && m.tx) || ''));
    return { code: 200, body: { transfer: r && r.id === s.id ? view(r) : null, balance: o.wallet.balanceOf(s.id), history: history(s.id) } };
  }
  // Незавершённые переводы: исход спрашиваем у «Зердели», списанное — доначисляем
  let ticking = false;
  async function tick() {
    if (ticking) return;
    ticking = true;
    try {
      for (const [k, c] of codes) if (c.exp < now()) codes.delete(k);
      for (const [k, s] of sessions) if (s.exp < now()) sessions.delete(k);
      for (const rec of [...txs.values()]) {
        if (rec.state === 'failed' && now() - rec.at > KEEP_FAILED) { txs.delete(rec.tx); fs.unlinkSync(txFile(rec.tx)); continue; }
        if (busy.has('tx:' + rec.tx)) continue;
        if (rec.state === 'paid') { settle(rec, { status: 'ok' }); continue; }
        if (rec.state !== 'debiting' || rec.nextAt > now() || !enabled) continue;
        const res = await o.source.status(rec.tx), age = now() - rec.at;
        if (res.status === 'not_found' && age > NOT_FOUND_AFTER) settle(rec, { status: 'declined', reason: 'no_debit' });
        else if (res.status === 'ok' || res.status === 'declined') settle(rec, res);
        else if (age > GIVE_UP) { rec.state = 'review'; put(rec); log('пополнение: перевод ' + rec.tx + ' сутки без ответа — нужна ручная сверка'); }
        else { rec.tries++; rec.nextAt = now() + Math.min(15 * 60000, 30000 * Math.pow(2, Math.min(10, rec.tries))); put(rec); }
      }
    } catch (e) { log('пополнение: ошибка сверки', e && e.message); } finally { ticking = false; }
  }
  const timer = setInterval(tick, 30000); timer.unref();
  // запись облака удалена — убрать её UID (журнал переводов остаётся: он нужен для сверки)
  function unlink(id) {
    if (!ID.test(String(id || ''))) return;
    const r = readJson(byId(id));
    for (const f of [r ? uidFile(r.uid) : null, byId(id)]) if (f) { try { fs.unlinkSync(f); } catch (e) { if (e.code !== 'ENOENT') throw e; } }
    if (r) codes.delete(r.uid);
    for (const [k, x] of sessions) if (x.id === id) sessions.delete(k);
  }
  return { enabled, unlink, code, session, transfer, status, tick, config: () => ({ enabled, rate, min, max, dayMax }), close: () => clearInterval(timer) };
};
