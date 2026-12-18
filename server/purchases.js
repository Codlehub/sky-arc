// Проверка покупок Google Play на сервере: Google Play Developer API, purchases.products.get, сервисный аккаунт.
// Ключ сервисного аккаунта (JSON из Google Cloud) — файл по пути PLAY_KEY_FILE или само содержимое в PLAY_KEY_JSON
// (как есть или в base64). Без ключа сервер отвечает 'unconfigured' — игра выдаёт покупку как раньше.
// Ответы: 'verified' — оплачено и не использовано; 'replay' — этот токен уже выдан другой учётной записи или уже закрыт (consume);
//         'invalid' — Google такой покупки не знает или она отменена; 'pending' — оплата ещё идёт;
//         'error' (HTTP 503) — Google недоступен или ключ не подходит: игра повторит проверку позже.
// Журнал <каталог данных>/purchases.jsonl: по строке на проверенный токен (в журнале — его хэш).
const fs = require('fs'), path = require('path'), crypto = require('crypto');

const SCOPE = 'https://www.googleapis.com/auth/androidpublisher';
const b64 = (x) => Buffer.from(typeof x === 'string' ? x : JSON.stringify(x)).toString('base64url');
const sha = (s) => crypto.createHash('sha256').update(String(s)).digest('hex');

module.exports = function purchases(o) {
  const log = o.log || (() => {}), journal = path.join(o.dataDir, 'purchases.jsonl');
  const apiBase = String(o.apiBase || 'https://androidpublisher.googleapis.com').replace(/\/+$/, '');
  const packages = o.packages && o.packages.length ? o.packages : ['com.skyarc.game'], skus = o.skus && o.skus.length ? o.skus : null;
  const configured = !!(o.keyFile || o.keyJson);
  let sa = null, token = null, tokenUntil = 0;

  // журнал: хэш токена → кому и когда выдан
  const seen = new Map();
  try {
    for (const line of fs.readFileSync(journal, 'utf8').split('\n')) { if (!line) continue; try { const r = JSON.parse(line); seen.set(r.token, r); } catch (e) { /* оборванная строка */ } }
  } catch (e) { /* журнала ещё нет */ }
  function record(r) {
    seen.set(r.token, r);
    try { fs.mkdirSync(o.dataDir, { recursive: true }); fs.appendFileSync(journal, JSON.stringify(r) + '\n'); } catch (e) { log('не удалось записать журнал покупок', e.message); }
  }

  function account() {
    if (sa) return sa;
    try {
      let text = o.keyJson || fs.readFileSync(o.keyFile, 'utf8');
      if (!/^\s*\{/.test(text)) text = Buffer.from(text, 'base64').toString('utf8');   // содержимое ключа можно задать и в base64
      const k = JSON.parse(text);
      if (!k.client_email || !k.private_key) throw new Error('нет client_email или private_key');
      return (sa = k);
    } catch (e) { throw Object.assign(new Error('ключ сервисного аккаунта не читается: ' + e.message), { auth: true }); }
  }
  // Токен доступа: JWT (RS256), подписанный ключом сервисного аккаунта, меняется у Google на access_token (живёт час).
  async function accessToken() {
    if (token && Date.now() < tokenUntil) return token;
    const k = account(), now = Math.floor(Date.now() / 1000), aud = k.token_uri || 'https://oauth2.googleapis.com/token';
    const head = b64({ alg: 'RS256', typ: 'JWT', kid: k.private_key_id }), body = b64({ iss: k.client_email, scope: SCOPE, aud, iat: now, exp: now + 3600 });
    const jwt = head + '.' + body + '.' + crypto.createSign('RSA-SHA256').update(head + '.' + body).sign(k.private_key, 'base64url');
    const r = await fetch(aud, { method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded' }, body: 'grant_type=' + encodeURIComponent('urn:ietf:params:oauth:grant-type:jwt-bearer') + '&assertion=' + jwt, signal: AbortSignal.timeout(8000) });
    const j = await r.json().catch(() => ({}));
    if (!r.ok || !j.access_token) throw Object.assign(new Error('Google не выдал токен доступа: ' + r.status + ' ' + (j.error_description || j.error || '')), { auth: r.status >= 400 && r.status < 500 });
    token = j.access_token; tokenUntil = Date.now() + Math.max(60, (+j.expires_in || 3600) - 120) * 1000;
    return token;
  }
  async function ask(pkg, sku, tok) {
    const url = apiBase + '/androidpublisher/v3/applications/' + encodeURIComponent(pkg) + '/purchases/products/' + encodeURIComponent(sku) + '/tokens/' + encodeURIComponent(tok);
    for (let attempt = 0; ; attempt++) {
      const r = await fetch(url, { headers: { Authorization: 'Bearer ' + (await accessToken()) }, signal: AbortSignal.timeout(8000) });
      if (r.status === 401 && !attempt) { token = null; continue; }   // токен доступа отозван раньше срока — берём новый
      return { code: r.status, j: await r.json().catch(() => ({})) };
    }
  }

  const fail = (reason) => ({ code: 503, body: { status: 'error', reason } });
  const reply = (status, extra) => ({ code: 200, body: Object.assign({ status }, extra) });
  // m: { account, sku, purchaseToken, orderId, packageName }
  async function verify(m) {
    m = m || {};
    const sku = String(m.sku || ''), tok = String(m.purchaseToken || ''), pkg = String(m.packageName || packages[0]);
    const who = String(m.account || '').slice(0, 64), orderId = String(m.orderId || '').slice(0, 200);
    if (!/^[A-Za-z0-9_.]{1,100}$/.test(sku) || tok.length < 8 || tok.length > 4000 || /\s/.test(tok)) return reply('invalid', { reason: 'bad_request' });
    if (!configured) return reply('unconfigured');
    if (!packages.includes(pkg)) return reply('invalid', { reason: 'package' });
    if (skus && !skus.includes(sku)) return reply('invalid', { reason: 'sku' });
    const key = sha(tok), had = seen.get(key);
    // повторный запрос того же устройства (ответ не дошёл, игра закрылась до выдачи) — тот же ответ; чужой — повтор
    if (had) return had.account === who && had.sku === sku ? reply('verified', { orderId: had.orderId, again: true }) : reply('replay');
    let r;
    try { r = await ask(pkg, sku, tok); } catch (e) {
      log('проверка покупки: ' + e.message);
      return fail(e.auth ? 'google_auth' : 'google_unavailable');
    }
    if (r.code === 401 || r.code === 403) {
      log('проверка покупки: Google отказал сервисному аккаунту (' + r.code + ') — проверьте права в Play Console и включён ли Google Play Android Developer API');
      return fail('google_auth');
    }
    if (r.code === 400 || r.code === 404 || r.code === 410) return reply('invalid', { reason: 'google_' + r.code });
    if (r.code !== 200) return fail('google_unavailable');
    const p = r.j;
    if (p.purchaseState === 2) return reply('pending');
    if (p.purchaseState !== 0) return reply('invalid', { reason: 'canceled' });
    if (p.productId && p.productId !== sku) return reply('invalid', { reason: 'sku' });
    if (p.consumptionState === 1) return reply('replay', { reason: 'consumed' });
    const now = seen.get(key);   // пока ждали Google, тот же токен мог подтвердить другой запрос
    if (now) return now.account === who && now.sku === sku ? reply('verified', { orderId: now.orderId, again: true }) : reply('replay');
    const rec = { at: Date.now(), token: key, account: who, sku, pkg, orderId: p.orderId || orderId, test: p.purchaseType === 0 };
    record(rec);
    log('покупка подтверждена:', sku, rec.orderId, rec.test ? '(тестовая)' : '');
    return reply('verified', { orderId: rec.orderId });
  }
  return { verify, configured, seen };
};
