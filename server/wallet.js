// Общий кошелёк zCoin: один баланс на учётную запись облака (server/cloud.js) — его видят все приложения игры
// (веб-версия и Android-обёртка, Unity-версия), в которые игрок вошёл под этой учётной записью.
// Файл: <каталог данных>/wallet/<id>.json — { balance, allow, allowAt, ops: [[op, ответ], …], gift, refs }.
//
// Синхронизация разностью: устройство помнит base — баланс сервера после прошлого обмена — и шлёт свой текущий баланс local.
// Сервер прибавляет local − base: траты устройства уменьшают общий баланс, начисления (покупка, награда) увеличивают.
// В ответ — новый баланс сервера; устройство берёт его себе вместе с тем, что успело измениться за время запроса.
//   первый обмен учётной записи — баланс сервера = local (перенос того, что уже было на устройстве);
//   op — номер обмена: повтор того же op (ответ не дошёл) получает прежний ответ и ничего не меняет;
//   трата больше баланса — 'short': баланс не меняется (другое устройство уже потратило эти zCoin);
//   strict — плюс не больше «разрешённого»: подтверждённых сервером покупок (credit) и дневного предела наград (earnPerDay).
const fs = require('fs'), path = require('path');

const ID = /^[A-Z2-9]{10}$/, OP = /^[A-Za-z0-9_-]{8,40}$/, KEEP_OPS = 64, KEEP_REFS = 1000, MAX = 1e9;
// zCoin за набор (data/systems.json → zcoinPacks: zc + bonus); переопределяется WALLET_PACKS="sku:zc,…"
const PACKS = { zcoin_100: 100, zcoin_550: 550, zcoin_1200: 1200, zcoin_2600: 2600, zcoin_7000: 7000 };
const day = (t) => Math.floor(t / 86400000);

module.exports = function wallet(o) {
  const dir = path.join(o.dataDir, 'wallet'), strict = !!o.strict, earnPerDay = o.earnPerDay !== undefined ? +o.earnPerDay : 100;
  const packs = Object.assign({}, PACKS, o.packs || {});
  const file = (id) => path.join(dir, id + '.json');
  function read(id) {
    try { return JSON.parse(fs.readFileSync(file(id), 'utf8')); } catch (e) { if (e.code === 'ENOENT') return null; throw e; }
  }
  function write(id, w) {
    fs.mkdirSync(dir, { recursive: true });
    const tmp = file(id) + '.' + process.pid + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(w));
    fs.renameSync(tmp, file(id));
  }
  const num = (v) => (typeof v === 'number' && Number.isFinite(v) ? Math.round(v) : NaN);
  // сколько ещё можно прибавить в строгом режиме: покупки + награды за сегодня
  function allowance(w, now) {
    if (w.allowAt !== day(now)) { w.allowAt = day(now); w.earn = 0; }
    return (w.allow || 0) + Math.max(0, earnPerDay - (w.earn || 0));
  }
  function spendAllowance(w, n) {
    const fromBuy = Math.min(w.allow || 0, n);
    w.allow = (w.allow || 0) - fromBuy; w.earn = (w.earn || 0) + (n - fromBuy);
  }

  // m: { id, secret, op, base, local } ; check(id, secret) — учётная запись облака существует и секрет верен
  function sync(m, check) {
    m = m || {};
    const base = num(m.base), local = num(m.local), op = String(m.op || '');
    if (!ID.test(String(m.id || '')) || !OP.test(op) || !(local >= 0) || !(base >= 0) || local > MAX || base > MAX) return { code: 400, body: { err: 'bad' } };
    if (!check(m.id, m.secret)) return { code: 403, body: { err: 'auth' } };
    const now = Date.now();
    let w = read(m.id);
    if (!w || w.pending) {
      // первый обмен: на сервер переносится то, что было на устройстве (в строгом режиме — не больше разрешённого;
      // покупка, подтверждённая до первого обмена, уже лежит в allow)
      const gift = w ? w.gift || 0 : 0;   // начислено сервером до первого обмена (grant)
      w = { balance: 0, allow: w ? w.allow || 0 : 0, allowAt: day(now), earn: 0, ops: [], refs: w ? w.refs || [] : [], createdAt: now };
      const put = strict ? Math.min(local, allowance(w, now)) : local;
      if (strict) spendAllowance(w, put);
      w.balance = Math.min(MAX, put + gift);
      const body = { status: put < local ? 'clamped' : 'ok', balance: w.balance, created: true };
      w.ops.push([op, body]); w.updatedAt = now; write(m.id, w);
      return { code: 200, body };
    }
    const had = w.ops.find((x) => x[0] === op);
    if (had) return { code: 200, body: Object.assign({}, had[1], { again: true }) };
    let delta = local - base, status = 'ok';
    if (delta < 0 && w.balance + delta < 0) { status = 'short'; delta = 0; }
    if (delta > 0 && strict) {
      const can = allowance(w, now);
      if (delta > can) { status = 'clamped'; delta = can; }
      spendAllowance(w, delta);
    }
    w.balance = Math.min(MAX, w.balance + delta);
    const body = { status, balance: w.balance };
    w.ops.push([op, body]); if (w.ops.length > KEEP_OPS) w.ops.splice(0, w.ops.length - KEEP_OPS);
    w.updatedAt = now; write(m.id, w);
    return { code: 200, body };
  }
  // Покупка подтверждена сервером (server/purchases.js): в строгом режиме разрешаем прибавить её zCoin.
  // Сам баланс не трогаем — начисление придёт обычной разностью от устройства, которое покупку выдало.
  function credit(id, sku) {
    if (!ID.test(String(id || '')) || !packs[sku]) return false;
    const w = read(id) || { balance: 0, allow: 0, allowAt: day(Date.now()), earn: 0, ops: [], createdAt: Date.now(), pending: true };
    w.allow = (w.allow || 0) + packs[sku];
    write(id, w);
    return true;
  }
  // Начислить с сервера (перевод с сайта, server/topup.js): баланс растёт сразу, устройства увидят его при следующем обмене.
  // ref — номер начисления: повтор с тем же ref ничего не меняет (сбой между журналом перевода и кошельком).
  function grant(id, n, ref) {
    n = num(n);
    if (!ID.test(String(id || '')) || !(n > 0) || !ref) return false;
    const w = read(id) || { balance: 0, allow: 0, allowAt: day(Date.now()), earn: 0, ops: [], createdAt: Date.now(), pending: true };
    w.refs = w.refs || [];
    if (w.refs.includes(ref)) return true;
    if (w.pending) w.gift = Math.min(MAX, (w.gift || 0) + n); else w.balance = Math.min(MAX, w.balance + n);
    w.refs.push(ref); if (w.refs.length > KEEP_REFS) w.refs.splice(0, w.refs.length - KEEP_REFS);
    w.updatedAt = Date.now(); write(id, w);
    return true;
  }
  const balanceOf = (id) => { const w = ID.test(String(id || '')) ? read(id) : null; return !w ? 0 : w.pending ? w.gift || 0 : w.balance; };
  function remove(id) { if (ID.test(String(id || ''))) { try { fs.unlinkSync(file(id)); } catch (e) { if (e.code !== 'ENOENT') throw e; } } }
  return { sync, credit, remove, grant, balanceOf, strict, dir };
};
