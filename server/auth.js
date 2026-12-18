// Вход через Google: аккаунт Google ↔ учётная запись облака (id и секрет из src/platform/cloud.js).
// Игра присылает ID-токен Google (его выдаёт окно входа Google на телефоне или в браузере); сервер проверяет его у Google
// и отдаёт ключ учётной записи, привязанной к этому аккаунту. Так прогресс и общий zCoin находятся на любом устройстве.
// Первая привязка: если игрок уже играл гостем, к Google привязывается его гостевая запись — прогресс не теряется.
// Файлы: <каталог данных>/auth/google/<HMAC(sub)>.json — {id, sealed, createdAt};
//        <каталог данных>/auth/byid/<id>.json — обратная ссылка {link}: к какому аккаунту Google привязана запись.
// Секрет записи нужен серверу, чтобы вернуть её на новое устройство: он зашифрован (AES-256-GCM) ключом AUTH_KEY, которого в
// каталоге данных нет, — украденная копия данных не даёт войти в чужие записи. Почта и имя не хранятся: они только в ответе игре.
const fs = require('fs'), path = require('path'), crypto = require('crypto');

const ID = /^[A-Z2-9]{10}$/, SECRET = /^[A-Z2-9]{14}$/, CHARS = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
const ISSUERS = ['accounts.google.com', 'https://accounts.google.com'], SKEW = 300;
const CERTS = 'https://www.googleapis.com/oauth2/v3/certs';

function rnd(n) { const b = crypto.randomBytes(n); let s = ''; for (let i = 0; i < n; i++) s += CHARS[b[i] & 31]; return s; }

// Проверка подписи ID-токена (JWT, RS256) открытыми ключами Google; ключи кэшируются. → claims | null
// certs() → { keys: [JWK, …], ttl } — для тестов; по умолчанию — ключи Google.
async function googleCerts() {
  const r = await fetch(CERTS, { redirect: 'error', signal: AbortSignal.timeout(8000) });
  if (r.status !== 200) throw new Error('certs ' + r.status);
  const m = /max-age=(\d+)/.exec(r.headers.get('cache-control') || '');
  return { keys: (await r.json()).keys, ttl: Math.min(86400, m ? +m[1] : 3600) };
}
function jwtVerifier(certs) {
  let keys = [], until = 0, last = 0;
  async function keyFor(kid) {
    const now = Date.now();
    let k = keys.find((x) => x.kid === kid);
    // ключи сменились — перечитываем, но не чаще раза в минуту: поддельный kid не заставит дёргать Google
    if ((!k || now > until) && now - last > 60000) { last = now; const c = await certs(); keys = c.keys || []; until = now + c.ttl * 1000; k = keys.find((x) => x.kid === kid); }
    return k;
  }
  return async (idToken) => {
    const p = String(idToken).split('.');
    if (p.length !== 3) return null;
    let head, claims;
    try { head = JSON.parse(Buffer.from(p[0], 'base64url')); claims = JSON.parse(Buffer.from(p[1], 'base64url')); } catch (e) { return null; }
    if (!head || head.alg !== 'RS256' || typeof head.kid !== 'string') return null;
    const jwk = await keyFor(head.kid);
    if (!jwk || jwk.kty !== 'RSA') return null;
    const ok = crypto.verify('RSA-SHA256', Buffer.from(p[0] + '.' + p[1]), crypto.createPublicKey({ key: jwk, format: 'jwk' }), Buffer.from(p[2], 'base64url'));
    return ok ? claims : null;
  };
}

// o: { dataDir, clientIds — список OAuth client ID игры (веб и Android), cloud — server/cloud.js,
//      key — AUTH_KEY, не короче 32 знаков; verify(idToken) → claims (для тестов; по умолчанию — ключи Google), log }
module.exports = function auth(o) {
  const dir = path.join(o.dataDir, 'auth'), clientIds = o.clientIds || [], verify = o.verify || jwtVerifier(googleCerts), log = o.log || (() => {});
  const key = String(o.key || ''), configured = clientIds.length > 0 && key.length >= 32;
  if (clientIds.length && !configured) log('вход через Google выключен: задайте AUTH_KEY (не короче 32 знаков)');
  const derive = (use) => Buffer.from(crypto.hkdfSync('sha256', key, 'skyarc-auth', use, 32));
  const encKey = configured ? derive('seal') : null, macKey = configured ? derive('sub') : null;
  function seal(text, aad) {
    const iv = crypto.randomBytes(12), c = crypto.createCipheriv('aes-256-gcm', encKey, iv).setAAD(Buffer.from(aad));
    return Buffer.concat([iv, c.update(text, 'utf8'), c.final(), c.getAuthTag()]).toString('base64');
  }
  function unseal(s, aad) {
    const b = Buffer.from(s, 'base64'), d = crypto.createDecipheriv('aes-256-gcm', encKey, b.subarray(0, 12)).setAAD(Buffer.from(aad));
    d.setAuthTag(b.subarray(-16));
    return Buffer.concat([d.update(b.subarray(12, -16)), d.final()]).toString('utf8');
  }
  const subHash = (sub) => crypto.createHmac('sha256', macKey).update(sub).digest('hex');
  const gFile = (h) => path.join(dir, 'google', h + '.json');
  const idFile = (id) => path.join(dir, 'byid', id + '.json');
  const readJson = (f) => { try { return JSON.parse(fs.readFileSync(f, 'utf8')); } catch (e) { if (e.code === 'ENOENT') return null; throw e; } };
  function writeJson(f, v) {
    fs.mkdirSync(path.dirname(f), { recursive: true });
    const tmp = f + '.' + process.pid + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(v));
    fs.renameSync(tmp, f);
  }

  // claims токена годятся: выдан Google, для этой игры, не просрочен
  function good(c) {
    return !!c && typeof c.sub === 'string' && c.sub.length > 0 && ISSUERS.includes(c.iss) && clientIds.includes(c.aud)
      && +c.exp * 1000 > Date.now() && !(+c.iat > Date.now() / 1000 + SKEW);
  }

  // POST /api/auth/google {idToken, id?, secret?} — id и секрет устройства: гостевая запись, которую привязать при первом входе.
  // ← {status: 'ok' (запись уже привязана) | 'linked' (привязана гостевая запись устройства) | 'created' (новая), id, secret, email, name}
  async function google(m) {
    if (!configured) return { code: 503, body: { err: 'unconfigured' } };
    if (!m || typeof m.idToken !== 'string' || m.idToken.length < 20 || m.idToken.length > 4096) return { code: 400, body: { err: 'bad' } };
    let c;
    try { c = await verify(m.idToken); } catch (e) { log('вход Google: нет связи с Google', e && e.message); return { code: 503, body: { err: 'google_down' } }; }
    if (!good(c)) return { code: 401, body: { err: 'token' } };
    const email = typeof c.email === 'string' ? c.email.slice(0, 120) : '', name = typeof c.name === 'string' ? c.name.slice(0, 60) : '';
    const now = Date.now(), h = subHash(c.sub), f = gFile(h), link = readJson(f);
    if (link) return { code: 200, body: { status: 'ok', id: link.id, secret: unseal(link.sealed, h + link.id), email, name } };
    // гостевая запись устройства: формат верный, ещё ни к кому не привязана и (если есть на сервере) секрет совпадает
    const guest = typeof m.id === 'string' && typeof m.secret === 'string' && ID.test(m.id) && SECRET.test(m.secret)
      && !readJson(idFile(m.id)) && (!fs.existsSync(path.join(o.cloud.dir, m.id + '.json')) || o.cloud.check(m.id, m.secret));
    const acc = guest ? { id: m.id, secret: m.secret } : { id: rnd(10), secret: rnd(14) };
    writeJson(f, { id: acc.id, sealed: seal(acc.secret, h + acc.id), createdAt: now });
    writeJson(idFile(acc.id), { link: h, at: now });
    return { code: 200, body: { status: guest ? 'linked' : 'created', id: acc.id, secret: acc.secret, email, name } };
  }

  // запись облака удалена — убрать и её привязку к аккаунту Google
  function unlink(id) {
    if (!ID.test(String(id || ''))) return;
    const r = readJson(idFile(id));
    for (const f of [r && r.link ? gFile(r.link) : null, idFile(id)]) if (f) { try { fs.unlinkSync(f); } catch (e) { if (e.code !== 'ENOENT') throw e; } }
  }
  return { google, unlink, configured };
};
module.exports.jwtVerifier = jwtVerifier;
