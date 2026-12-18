// Облачное сохранение: одна запись на учётную запись — файл <каталог данных>/cloud/<id>.json.
// Учётная запись анонимная: id и секрет придумывает устройство (src/platform/cloud.js); на сервере — только хэш секрета.
// Правило: побеждает сохранение с более новым lastSaveAt (время сохранения на устройстве, мс).
// Файл: первая строка — служебная запись {key, lastSaveAt, updatedAt}, дальше — само сохранение как есть (сервер его не разбирает).
const fs = require('fs'), path = require('path'), crypto = require('crypto');

const ID = /^[A-Z2-9]{10}$/, SECRET = /^[A-Z2-9]{14}$/, SKEW = 5 * 60 * 1000;
const hash = (s) => crypto.createHash('sha256').update(String(s)).digest();

module.exports = function cloud(o) {
  const dir = path.join(o.dataDir, 'cloud'), maxBytes = o.maxBytes || 512 * 1024, maxAccounts = o.maxAccounts || 200000;
  let count = -1;   // число учётных записей; считается при первой новой записи
  const file = (id) => path.join(dir, id + '.json');
  function read(id) {
    let s;
    try { s = fs.readFileSync(file(id), 'utf8'); } catch (e) { if (e.code === 'ENOENT') return null; throw e; }
    const i = s.indexOf('\n');
    return { meta: JSON.parse(s.slice(0, i)), save: s.slice(i + 1) };
  }
  // сначала во временный файл: обрыв записи не портит прежнее сохранение
  function write(id, meta, save) {
    fs.mkdirSync(dir, { recursive: true });
    const tmp = file(id) + '.' + process.pid + '.tmp';
    fs.writeFileSync(tmp, JSON.stringify(meta) + '\n' + save);
    fs.renameSync(tmp, file(id));
  }
  // секрет сравнивается по хэшу и за постоянное время; нет записи и неверный секрет снаружи неотличимы
  function auth(rec, secret) {
    const a = rec ? Buffer.from(String(rec.meta.key), 'hex') : hash(''), b = hash(secret);
    return a.length === b.length && crypto.timingSafeEqual(a, b) && !!rec;
  }
  const valid = (m) => !!m && typeof m.id === 'string' && typeof m.secret === 'string' && ID.test(m.id) && SECRET.test(m.secret);
  const accounts = () => { if (count < 0) { try { count = fs.readdirSync(dir).filter((n) => n.endsWith('.json')).length; } catch (e) { count = 0; } } return count; };

  // Записать сохранение. Новая учётная запись создаётся первой записью; canCreate() — ограничение частоты новых записей.
  function save(m, canCreate) {
    if (!valid(m) || typeof m.save !== 'string' || !m.save || !(+m.lastSaveAt > 0)) return { code: 400, body: { err: 'bad' } };
    if (Buffer.byteLength(m.save) > maxBytes) return { code: 413, body: { err: 'too_big', max: maxBytes } };
    const now = Date.now(), at = Math.min(Math.round(+m.lastSaveAt), now + SKEW);   // часы устройства спешат — будущее не «занять»
    const rec = read(m.id);
    if (rec && !auth(rec, m.secret)) return { code: 403, body: { err: 'auth' } };
    if (rec && rec.meta.lastSaveAt >= at) return { code: 200, body: { status: rec.meta.lastSaveAt === at ? 'saved' : 'older', lastSaveAt: rec.meta.lastSaveAt } };
    if (!rec) {
      if (accounts() >= maxAccounts) return { code: 503, body: { err: 'full' } };
      if (canCreate && !canCreate()) return { code: 429, body: { err: 'rate' } };
      count++;
    }
    write(m.id, { key: rec ? rec.meta.key : hash(m.secret).toString('hex'), lastSaveAt: at, updatedAt: now, createdAt: rec ? rec.meta.createdAt : now }, m.save);
    return { code: 200, body: { status: 'saved', lastSaveAt: at } };
  }
  // Отдать сохранение; since — lastSaveAt локального сохранения: если на сервере не новее, тело не передаётся.
  function load(m) {
    if (!valid(m)) return { code: 400, body: { err: 'bad' } };
    const rec = read(m.id);
    if (!auth(rec, m.secret)) return { code: 403, body: { err: 'auth' } };
    if (+m.since > 0 && rec.meta.lastSaveAt <= +m.since) return { code: 200, body: { status: 'same', lastSaveAt: rec.meta.lastSaveAt } };
    return { code: 200, body: { status: 'ok', lastSaveAt: rec.meta.lastSaveAt, save: rec.save } };
  }
  // Удалить учётную запись вместе с сохранением (по просьбе игрока).
  function remove(m) {
    if (!valid(m)) return { code: 400, body: { err: 'bad' } };
    if (!auth(read(m.id), m.secret)) return { code: 403, body: { err: 'auth' } };
    fs.unlinkSync(file(m.id));
    if (count > 0) count--;
    return { code: 200, body: { status: 'deleted' } };
  }
  // Учётная запись есть и секрет верен — для других хранилищ на той же учётной записи (server/wallet.js)
  const check = (id, secret) => valid({ id, secret }) && auth(read(id), secret);
  return { save, load, remove, check, dir, maxBytes };
};
