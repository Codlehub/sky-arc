// Связь с сервером приложения «Зердели» (чужое приложение): списать его монеты по UID и одноразовому коду игрока.
// Здесь — ПРЕДЛОЖЕННЫЙ договор (server/README.md → «Пополнение zCoin с сайта»): настоящего описания API у нас пока нет.
// Когда разработчики «Зердели» дадут своё, меняется только этот файл.
//   POST <ZERDELI_API_URL>/debit  {txId, uid, code, amount, gameUid} → {status:'ok'} | {status:'declined', reason}
//   POST <ZERDELI_API_URL>/status {txId}                             → {status:'ok'|'declined'|'not_found'|'pending', reason?}
// Подпись: X-Partner-Id, X-Timestamp (мс), X-Signature = hex HMAC-SHA256(секрет, '<timestamp>.<тело>').
// debit обязан быть идемпотентным по txId: повтор не списывает второй раз.
const crypto = require('crypto');
const REASONS = ['bad_code', 'not_found', 'insufficient', 'limit'];

// o: { url, partner, secret, timeout }. Ответы: {status:'ok'} | {status:'declined', reason} | {status:'unknown'} — исход неизвестен
// (таймаут, сбой): повторять списание нельзя, исход узнаётся через status().
module.exports = function zerdeli(o) {
  const url = String(o.url || '').replace(/\/+$/, ''), local = /^http:\/\/(127\.0\.0\.1|localhost)(:\d+)?(\/|$)/.test(url);
  const configured = !!(url && o.partner && o.secret && (url.startsWith('https://') || local));
  async function call(path, body) {
    const text = JSON.stringify(body), ts = String(Date.now());
    const sig = crypto.createHmac('sha256', o.secret).update(ts + '.' + text).digest('hex');
    const r = await fetch(url + path, {
      method: 'POST', body: text, redirect: 'error', signal: AbortSignal.timeout(o.timeout || 10000),
      headers: { 'Content-Type': 'application/json', 'X-Partner-Id': o.partner, 'X-Timestamp': ts, 'X-Signature': sig },
    });
    return { code: r.status, j: await r.json().catch(() => ({})) };
  }
  const reason = (r) => (REASONS.includes(r) ? r : 'declined');
  async function debit(t) {
    try {
      const r = await call('/debit', { txId: t.txId, uid: t.uid, code: t.code, amount: t.amount, gameUid: t.gameUid });
      if (r.code === 200 && r.j.status === 'ok') return { status: 'ok' };
      if (r.code === 200 && r.j.status === 'declined') return { status: 'declined', reason: reason(r.j.reason) };
      if (r.code === 401 || r.code === 403) return { status: 'declined', reason: 'config' };   // подпись не принята — запрос не выполнен
    } catch (e) { /* таймаут или сбой сети: исход неизвестен */ }
    return { status: 'unknown' };
  }
  async function status(txId) {
    try {
      const r = await call('/status', { txId });
      if (r.code === 200 && r.j.status === 'declined') return { status: 'declined', reason: reason(r.j.reason) };
      if (r.code === 200 && (r.j.status === 'ok' || r.j.status === 'not_found')) return { status: r.j.status };
    } catch (e) { /* спросим позже */ }
    return { status: 'unknown' };
  }
  return { configured, debit, status };
};
