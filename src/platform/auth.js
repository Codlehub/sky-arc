// Вход в игру: через аккаунт Google или гостем.
// Гость — анонимная учётная запись облака этого устройства (SA.Cloud): прогресс переносится кодом восстановления.
// Google — та же запись, привязанная на сервере к аккаунту Google (server/auth.js → /api/auth/google): на любом устройстве
// после входа подтягиваются прогресс и общий zCoin. Первый вход привязывает к аккаунту прогресс, накопленный гостем.
// ID-токен Google даёт: в Android-приложении — плагин @capgo/capacitor-social-login (окно выбора аккаунта Android),
// в браузере — Google Identity Services (кнопка Google на странице). Нужны адрес сервера (net.api) и OAuth client ID
// веб-приложения (net.googleClientId); без них вход через Google не показывается и все играют гостями, как раньше.
// Состояние — в хранилище (ключ skyarc2d_auth), отдельно от сохранения: { mode: 'guest' | 'google', email, name }.
SA.Auth = (function () {
  const KEY = 'skyarc2d_auth', GIS = 'https://accounts.google.com/gsi/client', PLUGIN = 'SocialLogin';
  let cfg = { storage: null, clientId: '' }, st = null, gis = null, nativeReady = null;

  function read() { try { const s = JSON.parse(cfg.storage.get(KEY) || 'null'); return s && (s.mode === 'guest' || s.mode === 'google') ? s : null; } catch (e) { return null; } }
  function write() { try { cfg.storage.set(KEY, JSON.stringify(st)); } catch (e) { /* хранилище недоступно: выбор спросят снова */ } }

  // Android-приложение с плагином входа (вызовы — через мост Capacitor: игра собирается без @capacitor/core)
  function plugin() {
    const C = typeof window !== 'undefined' ? window.Capacitor : null;
    return !!(C && C.isNativePlatform && C.isNativePlatform() && C.nativePromise && (C.PluginHeaders || []).some((h) => h.name === PLUGIN));
  }
  const nativeCall = (method, opts) => window.Capacitor.nativePromise(PLUGIN, method, opts || {});
  const available = () => !!(cfg.clientId && SA.Cloud.status().enabled && (plugin() || (typeof document !== 'undefined' && !(window.Capacitor && window.Capacitor.isNativePlatform && window.Capacitor.isNativePlatform()))));

  // o: { storage — {get, set}, clientId — OAuth client ID веб-приложения (systems.json → net.googleClientId),
  //      onSignOut() — обнулить zCoin устройства: они остались на счёте аккаунта }
  function init(o) {
    o = o || {};
    cfg = { storage: o.storage || SA.Storage, clientId: String(o.clientId || '').trim(), onSignOut: o.onSignOut };
    st = read();
    return status();
  }
  // available — вход через Google возможен; native — окно входа Android; chosen — игрок уже выбрал (Google или гость)
  function status() {
    const g = !!(st && st.mode === 'google');
    return { available: available(), native: plugin(), chosen: !!st, mode: st ? st.mode : null, google: g, email: g ? st.email || '' : '', name: g ? st.name || '' : '' };
  }
  function guest() { st = { mode: 'guest' }; write(); return status(); }

  const result = (ok, err, extra) => Object.assign({
    ok, error: err || '',
    text: ok ? SA.T('Вы вошли через Google') : err === 'cancel' ? SA.T('Вход отменён') : err === 'offline' ? SA.T('Нет связи с сервером')
      : err === 'unconfigured' || err === 'off' ? SA.T('Вход через Google пока недоступен') : err === 'token' ? SA.T('Google не подтвердил вход. Попробуйте ещё раз.') : SA.T('Не удалось войти через Google'),
  }, extra || {});

  // ID-токен → сервер → учётная запись аккаунта. Promise<{ ok, error, text, status, applied }>; applied — сохранение
  // с сервера уже применено (игра перезагружается сама).
  function finish(idToken) {
    if (!idToken) return Promise.resolve(result(false, 'token'));
    let req;
    const had = !!SA.Cloud.creds();   // у устройства уже есть запись на сервере: её zCoin лежат на её счёте
    try { req = SA.Cloud.request('/api/auth/google', Object.assign({ idToken }, SA.Cloud.deviceCreds() || {})); } catch (e) { return Promise.resolve(result(false, 'off')); }
    return req.then((r) => {
      if (r.code !== 200 || !r.j || !r.j.id) return result(false, r.code === 503 && r.j && r.j.err === 'unconfigured' ? 'unconfigured' : r.code === 401 ? 'token' : 'server');
      st = { mode: 'google', email: String(r.j.email || ''), name: String(r.j.name || '') };
      write();   // до useAccount: он может перезагрузить страницу
      return SA.Cloud.useAccount({ id: r.j.id, secret: r.j.secret }).then((u) => {
        if (had && u.switched && !u.applied && cfg.onSignOut) cfg.onSignOut();   // другая запись без сохранения: zCoin прежней не копируются
        if (!u.applied) SA.Cloud.push(true);   // гостевой прогресс — сразу в облако аккаунта
        return result(true, '', { status: r.j.status, applied: !!u.applied });
      });
    }, (e) => result(false, e && e.message === 'off' ? 'off' : 'offline'));
  }

  // Android: окно выбора аккаунта Google. Promise<результат finish()>
  function signInNative() {
    if (!plugin() || !cfg.clientId) return Promise.resolve(result(false, 'off'));
    if (!nativeReady) nativeReady = nativeCall('initialize', { google: { webClientId: cfg.clientId, skipAuthOnlyAuthorizationAfterSignIn: true } }).catch((e) => { nativeReady = null; throw e; });
    return nativeReady.then(() => nativeCall('login', { provider: 'google', options: {} }))
      .then((r) => finish(r && r.result && r.result.idToken), (e) => result(false, /cancel/i.test(String(e && (e.message || e.code))) ? 'cancel' : 'native'));
  }

  // Браузер: официальная кнопка Google в контейнере el; после входа — done(результат finish()).
  function webButton(el, done) {
    if (!el || !cfg.clientId || plugin()) return false;
    const draw = () => {
      const g = window.google && window.google.accounts && window.google.accounts.id;
      if (!g) return;
      g.initialize({ client_id: cfg.clientId, callback: (resp) => { finish(resp && resp.credential).then((r) => { if (done) done(r); }); }, ux_mode: 'popup' });
      el.innerHTML = '';
      g.renderButton(el, { theme: 'filled_blue', size: 'large', shape: 'pill', text: 'signin_with', locale: SA.lang === 'kk' ? 'kk' : SA.lang === 'en' ? 'en' : 'ru' });
    };
    if (!gis) gis = new Promise((resolve, reject) => { const s = document.createElement('script'); s.src = GIS; s.async = true; s.onload = resolve; s.onerror = () => { gis = null; reject(new Error('gis')); }; document.head.appendChild(s); });
    gis.then(draw, () => { el.textContent = SA.T('Не удалось загрузить вход Google'); });
    return true;
  }

  // Выйти из аккаунта Google: устройство продолжает гостем со своей новой записью. Прогресс на нём остаётся копией, а zCoin —
  // только на счёте аккаунта (cfg.onSignOut обнуляет их на устройстве): иначе выход размножал бы валюту.
  // Поэтому сначала — обмен с сервером: без связи выйти нельзя, чтобы не потерять ещё не отправленные zCoin.
  function signOut() {
    const synced = SA.Wallet ? SA.Wallet.sync(true) : Promise.resolve(true);
    return Promise.resolve(synced).then((ok) => {
      if (!ok) return result(false, 'offline');
      return Promise.resolve(SA.Cloud.push(true)).then(() => {
        if (plugin()) nativeCall('logout', { provider: 'google' }).catch(() => {});
        try { if (window.google && window.google.accounts && window.google.accounts.id) window.google.accounts.id.disableAutoSelect(); } catch (e) { /* нет */ }
        SA.Cloud.newGuest();
        guest();
        if (cfg.onSignOut) cfg.onSignOut();
        return { ok: true, error: '', text: '' };
      });
    });
  }

  // Удалить аккаунт игры целиком (Google требует такую кнопку в самой игре). Аккаунт Google остаётся у игрока — удаляется привязка.
  function remove() {
    return SA.Cloud.removeAccount().then((r) => {
      if (!r.ok) return r;
      if (plugin()) nativeCall('logout', { provider: 'google' }).catch(() => {});
      try { if (window.google && window.google.accounts && window.google.accounts.id) window.google.accounts.id.disableAutoSelect(); } catch (e) { /* нет */ }
      if (status().google) guest();
      if (cfg.onSignOut) cfg.onSignOut();
      return r;
    });
  }

  return { init, status, guest, signInNative, webButton, finish, signOut, remove };
})();
