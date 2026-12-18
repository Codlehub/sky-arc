// Облачное сохранение: копия локального сохранения на сервере игры (server/coop_server.js → /api/cloud/*).
// Учётная запись анонимная: id и секрет создаются на устройстве и лежат в хранилище отдельно от сохранения (ключ skyarc2d_cloud).
// Код восстановления — id, секрет и контрольный знак, 5 групп по 5 знаков — подключает к той же записи другое устройство.
// Сервер оставляет сохранение с более новым lastSaveAt. Без адреса сервера или без сети модуль ничего не делает,
// игру не задерживает и исключений не бросает: что пошло не так — видно только в status().
SA.Cloud = (function () {
  const KEY = 'skyarc2d_cloud', CHARS = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789', ID_LEN = 10, SECRET_LEN = 14;
  const TIMEOUT = 12000, MAX_SAVE = 500 * 1024, KEEPALIVE_MAX = 30000;
  let cfg = null, acc = null, usable = false, gap = 60000;
  let state = 'idle', error = '', busy = null, timer = 0, lastTry = 0, lastSyncAt = 0, remoteAt = 0, listener = null;

  function rnd(n) {
    const a = new Uint8Array(n), c = typeof crypto !== 'undefined' ? crypto : null;
    if (c && c.getRandomValues) c.getRandomValues(a); else for (let i = 0; i < n; i++) a[i] = Math.floor(Math.random() * 256);
    let s = '';
    for (let i = 0; i < n; i++) s += CHARS[a[i] & 31];
    return s;
  }
  const wellFormed = (s, n) => typeof s === 'string' && s.length === n && [...s].every((ch) => CHARS.includes(ch));
  // контрольный знак: опечатка в коде видна сразу, без запроса к серверу
  function checkChar(s) { let x = 7; for (let i = 0; i < s.length; i++) x = (x * 31 + CHARS.indexOf(s[i]) + 1) % 1021; return CHARS[x % 32]; }
  const codeOf = (a) => (a.id + a.secret + checkChar(a.id + a.secret)).match(/.{5}/g).join('-');
  function parseCode(code) {
    const s = String(code || '').toUpperCase().replace(/[^A-Z0-9]/g, '');
    if (!wellFormed(s, ID_LEN + SECRET_LEN + 1) || checkChar(s.slice(0, -1)) !== s.slice(-1)) return null;
    return { id: s.slice(0, ID_LEN), secret: s.slice(ID_LEN, ID_LEN + SECRET_LEN) };
  }

  function readAcc() {
    try { const a = JSON.parse(cfg.storage.get(KEY) || 'null'); return a && wellFormed(a.id, ID_LEN) && wellFormed(a.secret, SECRET_LEN) ? a : null; } catch (e) { return null; }
  }
  function store() {
    try { const s = JSON.stringify(acc); cfg.storage.set(KEY, s); return cfg.storage.get(KEY) === s; } catch (e) { return false; }
  }
  // Учётная запись создаётся при первой надобности. Хранилище не держит данные (приватный режим) — облако выключено:
  // иначе каждое открытие игры заводило бы на сервере новую запись.
  function account() {
    if (acc) return acc;
    if (!cfg || !cfg.storage) return null;
    acc = readAcc();
    if (!acc) { acc = { id: rnd(ID_LEN), secret: rnd(SECRET_LEN), known: false, at: 0 }; if (!store()) acc = null; }
    usable = !!acc;
    return acc;
  }
  const ready = () => !!(cfg && cfg.server && typeof cfg.getSave === 'function' && typeof fetch === 'function' && account());
  const offline = () => typeof navigator !== 'undefined' && navigator.onLine === false;
  const errOf = (code) => (code === 403 ? 'auth' : code === 413 ? 'too_big' : code === 429 ? 'rate' : 'server');

  function textOf(st, err) {
    if (st === 'off') return SA.T('Облачное сохранение недоступно');
    if (st === 'sync') return SA.T('Синхронизация…');
    if (st === 'offline') return SA.T('Нет связи с сервером');
    if (st === 'conflict') return SA.T('В облаке более новое сохранение');
    if (st === 'error') return err === 'too_big' ? SA.T('Сохранение слишком большое для облака') : err === 'auth' ? SA.T('Сервер не принял ключ устройства') : err === 'rate' ? SA.T('Слишком много запросов. Подождите минуту.') : SA.T('Ошибка сервера');
    return acc && acc.known ? SA.T('Сохранено в облаке') : SA.T('Ещё не сохранено в облаке');
  }
  // Состояние для окна настроек. state: 'off' | 'idle' | 'sync' | 'ok' | 'offline' | 'conflict' | 'error'.
  // account — запись уже есть на сервере; savedAt — lastSaveAt сохранения, которое там лежит от этого устройства;
  // remoteAt — lastSaveAt сохранения на сервере, если оно новее (state 'conflict'); lastSyncAt — время последнего удачного обмена.
  function status() {
    const on = !!(cfg && cfg.server && usable), st = on ? state : 'off';
    return { enabled: on, state: st, error: on ? error : '', text: textOf(st, error), account: !!(on && acc && acc.known), savedAt: on && acc ? acc.at : 0, lastSyncAt, remoteAt };
  }
  function set(st, err) {
    state = st; error = err || '';
    if (st === 'ok') lastSyncAt = Date.now();
    if (listener) { try { listener(status()); } catch (e) { /* окно уже закрыто */ } }
  }

  function call(path, body) {
    const text = JSON.stringify(body), ctl = typeof AbortController === 'function' ? new AbortController() : null;
    const to = setTimeout(() => { if (ctl) ctl.abort(); }, TIMEOUT);
    // keepalive: запрос переживает сворачивание игры; браузер разрешает его только для небольших тел
    return fetch(cfg.server + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: text, signal: ctl ? ctl.signal : undefined, keepalive: text.length < KEEPALIVE_MAX })
      .then((r) => r.json().then((j) => ({ code: r.status, j: j || {} }), () => ({ code: r.status, j: {} })))
      .then((r) => { clearTimeout(to); return r; }, (e) => { clearTimeout(to); throw e; });
  }

  // o: { server — адрес (пусто — облако выключено), storage — {get, set}, getSave() → объект сохранения (с lastSaveAt),
  //      applySave(save) — заменить локальное сохранение присланным }.
  function init(o) {
    o = o || {};
    cfg = { server: String(o.server || '').trim().replace(/\/+$/, ''), storage: o.storage || SA.Storage, getSave: o.getSave, applySave: o.applySave };
    if (o.gap) gap = o.gap;   // для тестов
    acc = null; usable = false; state = 'idle'; error = '';
    if (cfg.server) { try { account(); } catch (e) { /* хранилище недоступно */ } }
    return status();
  }

  // Отправить сохранение. Без force — не чаще раза в минуту: лишние вызовы сливаются в одну отправку в конце минуты.
  // force — сразу (игру сворачивают, игрок нажал «Сохранить в облако»). Promise<boolean>: true — сервер принял.
  function push(force) {
    try {
      if (!ready()) return Promise.resolve(false);
      if (busy) return busy;
      const wait = lastTry + gap - Date.now();
      if (!force && wait > 0) { if (!timer) timer = setTimeout(() => { timer = 0; push(); }, wait); return Promise.resolve(false); }
      const p = cfg.getSave(), at = +(p && p.lastSaveAt) || 0;
      if (!at || at === acc.at) return Promise.resolve(false);   // с прошлой отправки игра не сохранялась
      // локальное сохранение старше того, что уже лежит в облаке (часы устройства отстают): сервер его не примет
      if (at < acc.at) { remoteAt = acc.at; if (state !== 'conflict') set('conflict'); return Promise.resolve(false); }
      if (offline()) { set('offline'); return Promise.resolve(false); }
      const text = JSON.stringify(p), who = acc;
      if (text.length > MAX_SAVE) { set('error', 'too_big'); return Promise.resolve(false); }
      lastTry = Date.now();
      if (timer) { clearTimeout(timer); timer = 0; }
      set('sync');
      busy = call('/api/cloud/save', { id: who.id, secret: who.secret, lastSaveAt: at, save: text }).then((r) => {
        if (who !== acc) return false;   // пока шёл запрос, подключили другую запись (restore)
        if (r.code === 200 && r.j.status === 'saved') { acc.known = true; acc.at = at; store(); set('ok'); return true; }
        if (r.code === 200 && r.j.status === 'older') { acc.known = true; remoteAt = +r.j.lastSaveAt || 0; store(); set('conflict'); return false; }
        // id случайно совпал с чужой записью — берём новый (у своей записи секрет серверу известен, сюда она не попадает)
        if (r.code === 403 && !acc.known) { acc = { id: rnd(ID_LEN), secret: rnd(SECRET_LEN), known: false, at: 0 }; store(); lastTry = 0; }
        set('error', errOf(r.code));
        return false;
      }, () => { set('offline'); return false; }).then((ok) => { busy = null; return ok; });
      return busy;
    } catch (e) { busy = null; set('error', 'client'); return Promise.resolve(false); }
  }

  // Заменить локальное сохранение присланным с сервера: r — то, что вернул pull().
  function apply(r) {
    try {
      if (!r || !r.save || !cfg || typeof cfg.applySave !== 'function') return false;
      if (acc) { acc.at = +r.lastSaveAt || acc.at; store(); }   // до applySave: он может перезагрузить страницу
      set('ok');
      cfg.applySave(r.save);
      return true;
    } catch (e) { console.warn('cloud: applySave', e); return false; }
  }
  // Спросить сервер, нет ли там сохранения новее локального. Promise<null | { save, lastSaveAt, applied }>.
  // По умолчанию только возвращает его (state → 'conflict'); pull({ apply: true }) — сразу применяет через applySave.
  function pull(opts) {
    try {
      if (!ready() || !acc.known) return Promise.resolve(null);
      if (offline()) { set('offline'); return Promise.resolve(null); }
      const who = acc, local = cfg.getSave(), since = +(local && local.lastSaveAt) || 0;
      return call('/api/cloud/load', { id: who.id, secret: who.secret, since }).then((r) => {
        if (who !== acc) return null;
        if (r.code !== 200) { set('error', errOf(r.code)); return null; }
        if (r.j.status !== 'ok') { remoteAt = 0; set('ok'); return null; }
        let save;
        try { save = JSON.parse(r.j.save); } catch (e) { set('error', 'bad_save'); return null; }
        const res = { save, lastSaveAt: (remoteAt = +r.j.lastSaveAt || 0), applied: false };
        if (opts && opts.apply) res.applied = apply(res); else set('conflict');
        return res;
      }, () => { set('offline'); return null; });
    } catch (e) { set('error', 'client'); return Promise.resolve(null); }
  }

  // Код восстановления этого устройства; '' — пока в облаке нет ни одного сохранения (код ещё ничего не откроет).
  function recoveryCode() { try { return ready() && acc.known ? codeOf(acc) : ''; } catch (e) { return ''; } }
  const result = (ok, err) => ({
    ok, error: err || '',
    text: ok ? SA.T('Сохранение восстановлено') : err === 'bad_code' ? SA.T('Неверный код восстановления: проверьте, все ли знаки введены')
      : err === 'no_account' ? SA.T('Сохранение с таким кодом не найдено') : err === 'offline' ? SA.T('Нет связи с сервером')
        : err === 'rate' ? SA.T('Слишком много запросов. Подождите минуту.') : err === 'off' ? SA.T('Облачное сохранение недоступно') : SA.T('Ошибка сервера'),
  });
  // Подключить это устройство к записи по коду с другого устройства и взять её сохранение (локальное заменяется — applySave).
  // Promise<{ ok, error, text, lastSaveAt }>; error: 'bad_code' | 'no_account' | 'offline' | 'rate' | 'server' | 'off'.
  function restore(code) {
    try {
      const c = parseCode(code);
      if (!c) return Promise.resolve(result(false, 'bad_code'));
      if (!ready()) return Promise.resolve(result(false, 'off'));
      if (offline()) return Promise.resolve(result(false, 'offline'));
      return call('/api/cloud/load', { id: c.id, secret: c.secret, since: 0 }).then((r) => {
        if (r.code !== 200 || r.j.status !== 'ok') return result(false, r.code === 403 ? 'no_account' : errOf(r.code));
        let save;
        try { save = JSON.parse(r.j.save); } catch (e) { return result(false, 'server'); }
        // прежняя запись этого устройства не теряется: её ключ остаётся в хранилище (prev)
        const prev = acc && acc.known && acc.id !== c.id ? { id: acc.id, secret: acc.secret } : (acc && acc.prev) || undefined;
        acc = { id: c.id, secret: c.secret, known: true, at: +r.j.lastSaveAt || 0, prev };
        store(); remoteAt = 0; set('ok');
        try { if (typeof cfg.applySave === 'function') cfg.applySave(save); } catch (e) { console.warn('cloud: applySave', e); }
        return Object.assign(result(true), { lastSaveAt: acc.at });
      }, () => result(false, 'offline'));
    } catch (e) { return Promise.resolve(result(false, 'server')); }
  }
  // Ключ учётной записи для других данных на ней (общий zCoin — SA.Wallet); null — сервер о записи ещё не знает
  function creds() { try { return ready() && acc.known ? { id: acc.id, secret: acc.secret } : null; } catch (e) { return null; } }
  // Запрос к серверу игры от имени облака (тот же адрес и тайм-аут): Promise<{ code, j }>
  function request(path, body) { try { return ready() ? call(path, body) : Promise.reject(new Error('off')); } catch (e) { return Promise.reject(e); } }
  // id учётной записи (для проверки покупок); создаётся и без сервера
  function accountId() { try { const a = account(); return a ? a.id : ''; } catch (e) { return ''; } }
  // Ключ записи устройства, даже если сервер о ней ещё не знает: вход через Google привязывает к аккаунту именно её
  function deviceCreds() { try { const a = account(); return a ? { id: a.id, secret: a.secret } : null; } catch (e) { return null; } }

  // Перейти на запись, которую сервер выдал при входе через Google (SA.Auth), и взять её сохранение, если оно там есть
  // (локальное заменяется — applySave). Та же запись, что у устройства, — ничего не меняется.
  // Promise<{ ok, switched, applied }>; прежняя запись устройства остаётся в хранилище (prev).
  function useAccount(c) {
    try {
      if (!c || !wellFormed(c.id, ID_LEN) || !wellFormed(c.secret, SECRET_LEN) || !ready()) return Promise.resolve({ ok: false, switched: false, applied: false });
      if (acc.id === c.id && acc.secret === c.secret) return Promise.resolve({ ok: true, switched: false, applied: false });
      const prev = acc.known ? { id: acc.id, secret: acc.secret } : acc.prev;
      acc = { id: c.id, secret: c.secret, known: false, at: 0, prev };
      store(); remoteAt = 0; lastTry = 0;
      const who = acc;
      return call('/api/cloud/load', { id: c.id, secret: c.secret, since: 0 }).then((r) => {
        if (who !== acc) return { ok: false, switched: true, applied: false };
        if (r.code !== 200 || r.j.status !== 'ok') { set('idle'); return { ok: true, switched: true, applied: false }; }   // в облаке пусто: запись заведёт первая отправка
        let save;
        try { save = JSON.parse(r.j.save); } catch (e) { set('error', 'bad_save'); return { ok: true, switched: true, applied: false }; }
        acc.known = true; acc.at = +r.j.lastSaveAt || 0; store(); set('ok');
        try { if (typeof cfg.applySave === 'function') cfg.applySave(save); } catch (e) { console.warn('cloud: applySave', e); }
        return { ok: true, switched: true, applied: true };
      }, () => { set('offline'); return { ok: true, switched: true, applied: false }; });
    } catch (e) { return Promise.resolve({ ok: false, switched: false, applied: false }); }
  }
  // Новая гостевая запись (выход из аккаунта Google): дальше устройство сохраняется отдельно от аккаунта; прежняя запись — в prev.
  function newGuest() {
    try {
      if (!account()) return false;
      const prev = acc.known ? { id: acc.id, secret: acc.secret } : acc.prev;
      acc = { id: rnd(ID_LEN), secret: rnd(SECRET_LEN), known: false, at: 0, prev };
      remoteAt = 0; lastTry = 0;
      const ok = store(); set('idle');
      return ok;
    } catch (e) { return false; }
  }

  // Удалить запись на сервере: сохранение, общий zCoin, UID, привязку к Google. Дальше устройство — новый гость.
  // Promise<{ ok, text }>; сервер о записи не знает — удалять нечего.
  function removeAccount() {
    const done = () => { acc = { id: rnd(ID_LEN), secret: rnd(SECRET_LEN), known: false, at: 0 }; remoteAt = 0; lastTry = 0; store(); set('idle'); return { ok: true, text: '' }; };
    try {
      return Promise.resolve(busy).then(() => {   // отправка, идущая прямо сейчас, завела бы запись заново
        const c = creds();
        if (!c) return done();
        return call('/api/cloud/delete', c).then((r) => (r.code === 200 ? done() : { ok: false, text: r.code === 429 ? SA.T('Слишком много запросов. Подождите минуту.') : SA.T('Сервер не удалил аккаунт. Попробуйте позже.') }),
          () => ({ ok: false, text: SA.T('Нет связи с сервером') }));
      });
    } catch (e) { return Promise.resolve({ ok: false, text: SA.T('Нет связи с сервером') }); }
  }

  return { init, push, pull, apply, removeAccount, status, recoveryCode, restore, accountId, creds, deviceCreds, useAccount, newGuest, request, onChange: (fn) => { listener = fn; } };
})();
