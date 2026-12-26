// Точка входа: загрузка данных и картинок, игровой цикл.

// Ограничитель кадров: due(now, fps) — рисовать ли этот кадр экрана. Частота экрана почти никогда не делится на выбранную
// нацело (144 Гц и 60), поэтому считаем не «сколько прошло с прошлого кадра», а расписание: в среднем выходит ровно fps.
function frameLimiter() {
  let prev = 0, last = -1e9, next = 0, per = 0;   // per — средний промежуток между кадрами экрана, мс
  return (now, fps) => {
    const d = Math.min(50, now - prev), step = 1000 / fps; prev = now;
    if (d > 0) per = per ? per + (d - per) * 0.05 : d;
    const r = step / (per || step), k = Math.max(1, Math.round(r));
    if (r <= 1 || Math.abs(r - k) < 0.03 * k) {   // экран не быстрее или кратен (120 Гц и 60): ровно каждый k-й кадр
      if (now - last < (k - 0.5) * per) return false;
      last = next = now; next += step; return true;
    }
    next = Math.min(next, last + step + 2);   // частоту подняли (закрыли окно) — не ждать старого срока
    if (now < next - 2) return false;
    last = now; next = Math.max(next + step, now); return true;
  };
}

(function () {
  const loadEl = document.getElementById('loading'), barEl = document.getElementById('loadFill');
  if (!window.SKY_DATA) {
    loadEl.innerHTML = SA.T('<div class="lerr">Не найден data/bundle.js. Запустите tools/pack_data.py.</div>');
    return;
  }
  const D = SA.loadData(window.SKY_DATA);
  document.documentElement.lang = SA.lang;
  document.querySelectorAll('[title]').forEach((el) => { el.title = SA.T(el.title); });
  document.querySelectorAll('[data-t]').forEach((el) => { el.textContent = SA.T(el.textContent); });
  SA.DATA = D;
  SA.UIIcons.init(D);

  const canvas = document.getElementById('game');
  const renderer = new SA.Renderer(canvas);
  renderer.maxPx = 2e6; renderer.resize();   // холст не больше 2 Мп (планшеты)
  const ui = new SA.UI(D);
  const game = new SA.Game(D, SA.Storage, ui);
  SA.game = game; // для отладки из консоли
  ui.bind(game, renderer);
  ui.applyGfx();   // качество графики из настроек: авто, высокое, экономия

  // аналитика и отчёты о сбоях; облачное сохранение. Адрес — systems.json → net.api (пусто — всё выключено)
  const api = SA.Net.api(), TM = SA.Telemetry, native = !!(window.Capacitor && window.Capacitor.isNativePlatform && window.Capacitor.isNativePlatform());
  TM.init({ server: api, enabled: !!(D.sys.telemetry && D.sys.telemetry.enabled), optIn: !!(D.sys.telemetry && D.sys.telemetry.optIn), platform: native ? 'android' : 'web', storage: SA.Storage });
  let cloudApplying = false;
  SA.Cloud.init({
    server: api, storage: SA.Storage,
    getSave: () => game.profile,
    // присланное сохранение — в хранилище и перезагрузка; флаг — чтобы game.save() при закрытии страницы его не затёр
    applySave: (save) => {
      if (!SA.Profile.put(SA.Storage, JSON.stringify(save))) { ui.saveFailed(); return; }   // не записалось — остаёмся на прежнем
      cloudApplying = true; SA.Wallet.adopt(); location.reload();
    },
  });
  // вход: Google или гость (без сервера и client ID — все гости, выбор не показывается)
  SA.Auth.init({ storage: SA.Storage, clientId: D.sys.net && D.sys.net.googleClientId, onSignOut: () => { game.profile.zcoin = 0; SA.Wallet.adopt(); game.save(); } });
  const saveLocal = game.save.bind(game);
  // общий zCoin (SA.Wallet): тот же счёт в других приложениях игры под этой учётной записью облака
  SA.Wallet.init({
    storage: SA.Storage, profile: () => game.profile,
    onBalance: (diff, status) => {
      saveLocal(); SA.Cloud.push();
      ui.toast(status === 'short' ? SA.T('Часть zCoin уже потрачена в другом приложении — баланс обновлён') : SA.T('zCoin обновлены с общего счёта: ') + (diff > 0 ? '+' : '') + diff);
    },
  });
  game.save = function () { if (cloudApplying || !saveLocal()) return false; SA.Cloud.push(); SA.Wallet.sync(); return true; };
  // при запуске: в облаке новее (играли на другом устройстве) — на заставке применяем сразу, позже только сообщаем
  SA.Cloud.pull().then((r) => { if (r && game.scene === 'title') SA.Cloud.apply(r); else if (r) ui.toast(SA.T('В облаке есть более новое сохранение. Загрузить его можно в настройках.')); if (!r) SA.Wallet.sync(true); });

  // события аналитики: начало и конец забега, уровни, покупки
  const enterDungeon = game.enterDungeon.bind(game);
  game.enterDungeon = function (L, o) {
    const fresh = !game.profile.runBackup;   // новый забег, а не следующий уровень того же
    const w = enterDungeon(L, o);
    if (w && !w.coopGuest) {
      const p = { mode: w.mode, level: w.mode === 'story' ? L.id : w.mode, tier: w.tier, hero: game.profile.activeHero, coop: !!w.coopHost };
      if (fresh) TM.event('run_start', p);
      TM.event('level_start', p);
    }
    return w;
  };
  const leaveDungeon = game.leaveDungeon.bind(game);
  game.leaveDungeon = function (reason, nextId) {
    const w = game.world;
    if (w && w.kind === 'dungeon' && !w.coopGuest) TM.event('run_end', { reason, mode: w.mode, level: w.mode === 'story' ? w.level.id : w.mode, tier: w.tier, time: Math.round(w.runStats.time), kills: w.runStats.kills });
    return leaveDungeon(reason, nextId);
  };
  const buyPack = game.buyPack.bind(game);
  game.buyPack = (sku) => buyPack(sku).then((r) => { TM.event('purchase', { sku, status: r.status, reason: r.reason || '' }); return r; });

  // покупки: в Android-приложении — Google Play; в браузере — тестовый провайдер, в выпуске для браузера покупок нет
  const pay = SA.Payments, play = pay.playPlugin();
  // проверка покупки на сервере перед выдачей (systems.json → net.verifyPurchases); выключена — выдаём сразу, как раньше
  const verify = D.sys.net && D.sys.net.verifyPurchases ? pay.serverVerifier({ server: api, account: () => SA.Cloud.accountId() }) : null;
  if (play) pay.use(pay.playProvider(D.sys.zcoinPacks, play, verify), () => {
    // Google Play отвечает асинхронно: незавершённые покупки выдаём, как только список пришёл
    const zc = game.restorePurchases();
    if (zc) ui.toast(SA.T('Зачислено: +') + zc + ' zC');
    if (ui.panelOpen === 'zshop') ui.panelZShop();   // пришли цены или новые zCoin
  });
  else if (!D.sys.build.release) pay.use(pay.testProvider(SA.Storage, (sku) => ui.confirmTestPurchase(sku), D.sys.zcoinPacks));
  game.restorePurchases();
  SA.Input.init(canvas, document.getElementById('joy'), document.getElementById('knob'));
  SA.Mobile.init(game.profile.settings);
  // размер текста и раскладка кнопок/джойстика — из настроек игрока
  document.documentElement.style.setProperty('--fs', game.profile.settings.textScale || 1.15);   // по умолчанию — «L»: крупнее для планшетов
  document.documentElement.style.setProperty('--bs', game.profile.settings.btnScale || 1);
  SA.Layout.apply(game.profile.settings);
  // свернули игру (другое приложение, погас экран): сохранить, выключить звук, бой — на паузу.
  // Свёрнутую игру Android может закрыть в любой момент, а автосохранение — раз в 30 с.
  SA.Mobile.onLifecycle(() => { game.save(); SA.Cloud.push(true); SA.Wallet.sync(true); SA.Audio.suspend(); ui.autoPause(); }, () => SA.Audio.resume());
  SA.Mobile.onBack(() => ui.back());

  // карту уровня подгружаем перед входом (только для старых нарисованных карт; процедурные строятся сразу)
  if (SA.Game.CLASSIC_MAPS) {
    const origStart = game.startLevel.bind(game);
    game.startLevel = function (lid, opts) {
      const L = D.levels[lid];
      const img = SA.Assets.get(SA.Assets.mapSrc(L.map));
      if (img) return origStart(lid, opts);
      ui.toast(SA.T('Загрузка карты…'));
      SA.Assets.loadMap(L.map).then(() => { const e = origStart(lid, opts); if (e) ui.toast(e); });
      return null;
    };
    // случайные режимы выбирают карту сами — ждём, пока загрузятся все
    let mapsReady = null;
    for (const name of ['startRift', 'startAbyss']) {
      const orig = game[name].bind(game);
      game[name] = function (a) {
        if (!mapsReady) mapsReady = Promise.all([...new Set(D.levelOrder.map((l) => D.levels[l].map))].map((m) => SA.Assets.loadMap(m)));
        ui.toast(SA.T('Подготовка разлома…'));
        mapsReady.then(() => orig(a));
        return null;
      };
    }
  }


  // Главная страница появляется сразу: ей нужны только свои 4 картинки. Спрайты, иконки, плитка и декор (~660 файлов)
  // догружаются в фоне, пока игрок на заставке; нажал «Играть» раньше — короткая полоса загрузки.
  let assetsDone = false;
  const assetsReady = SA.Assets.preload(D, (k) => { barEl.style.width = Math.round(k * 100) + '%'; }).then(() => { assetsDone = true; });
  const whenReady = (fn) => {
    if (assetsDone) { fn(); return; }
    loadEl.classList.remove('hidden');
    assetsReady.then(() => { loadEl.classList.add('hidden'); fn(); });
  };
  Promise.resolve().then(() => {
    loadEl.classList.add('hidden');
    // остальные карты — в фоне
    if (SA.Game.CLASSIC_MAPS) for (const m of new Set(D.levelOrder.map((l) => D.levels[l].map))) SA.Assets.loadMap(m);
    // перезапуск после смены языка — сразу в хаб, к настройкам; иначе — заставка
    let resume = null; try { resume = sessionStorage.getItem('skyarc2d_resume'); sessionStorage.removeItem('skyarc2d_resume'); } catch (e) { /* приватный режим */ }
    if (resume === 'lang') whenReady(() => { game.startHub(); ui.setTab = 'lang'; ui.panelSettings(); });
    else { ui.showTitle(() => whenReady(() => game.startHub())); ui.showSplash(); }
    ui.loadNote = SA.Profile.loadNote();   // сохранение было повреждено — сказать игроку (окно откроет ui.frame)
    let last = performance.now(), errors = 0, fpsN = 0, fpsT = last;
    const fpsEl = document.createElement('div'); fpsEl.id = 'fpsBox'; document.body.appendChild(fpsEl);
    // Медленное устройство: больше половины кадров за 3 секунды идут в полтора раза дольше нормы — холст мельче (renderer.lowerQuality)
    const t0 = last; let qT = 0, qN = 0, qSlow = 0;
    // Не чаще частоты из настроек (10 — на паузе и в окнах): иначе на экранах 90–144 Гц кадров вдвое больше,
    // и телефон греется. Ошибка в кадре не останавливает цикл.
    const due = frameLimiter();
    function loop(now) {
      requestAnimationFrame(loop);
      const st = game.profile.settings, w = game.world;
      const idle = !w || (w.paused && !w.coopHost && !w.coopGuest) || SA.Mobile.portraitBlocked();
      const fps = idle ? 10 : ui.fps();   // частота из настроек: 30–120 (выше, чем умеет экран, не будет)
      if (!due(now, fps)) return;
      const gap = now - last, dt = Math.min(0.05, gap / 1000);
      last = now;
      // счётчик FPS (Настройки → Основное → «Показывать FPS»): раз в полсекунды
      fpsN++; if (now - fpsT >= 500) { if (st.showFps) fpsEl.textContent = Math.round(fpsN * 1000 / (now - fpsT)) + ' FPS'; fpsN = 0; fpsT = now; }
      if (!idle && now - t0 > 6000 && gap < 250 && document.visibilityState === 'visible') {
        qN++; if (gap > 1000 / fps * 1.5) qSlow++;   // 1,5: на экране 90 Гц кадры при пределе 60 идут через 22 мс
        if ((qT += gap) > 3000) { if (qSlow * 2 > qN && renderer.autoQuality !== false) renderer.lowerQuality(); qT = qN = qSlow = 0; }   // только при «Авто» (Настройки → Основное)
      }
      try {
        const inp = SA.Input.poll((x, y) => renderer.toWorld(x, y));
        if (!SA.Mobile.portraitBlocked()) game.update(dt, inp);   // телефон в вертикали — пауза
        renderer.render(dt);
        ui.frame();
      } catch (e) {
        SA.Telemetry.error(e, 'frame');   // одинаковые сбои отправляются один раз
        if (errors++ < 5) console.error(e);   // кадр пропущен, игра идёт дальше
      }
    }
    requestAnimationFrame(loop);
  });
})();
