// Телефон: полный экран и фиксация горизонтали по первому касанию (Android; на iPhone — через «На экран „Домой“»),
// пауза и просьба повернуть телефон в вертикальной ориентации.
SA.Mobile = (function () {
  let wanted = true;   // настройка «Во весь экран»; false — игрок сам вышел из полного экрана в настройках
  const isTouch = () => !!(SA.Input && SA.Input.touchDevice && SA.Input.touchDevice());
  const portraitMQ = window.matchMedia ? window.matchMedia('(orientation: portrait)') : null;
  // Android-приложение (Capacitor): окно уже во весь экран и в горизонтали — это задаёт само приложение
  const native = () => !!(window.Capacitor && window.Capacitor.isNativePlatform && window.Capacitor.isNativePlatform());
  const standalone = () => native() || (window.matchMedia && window.matchMedia('(display-mode: fullscreen), (display-mode: standalone)').matches) || window.navigator.standalone === true;

  function lockLandscape() {
    try { if (screen.orientation && screen.orientation.lock) screen.orientation.lock('landscape').catch(() => {}); } catch (e) { /* не поддерживается */ }
  }
  // Запрос полного экрана — только из обработчика касания (требование браузеров).
  function enter() {
    if (!isTouch() || !wanted || standalone()) return;
    const el = document.documentElement;
    if (document.fullscreenElement || document.webkitFullscreenElement) { lockLandscape(); return; }
    const req = el.requestFullscreen || el.webkitRequestFullscreen;
    if (!req) return;   // iPhone: полного экрана для страниц нет — помогает установка на главный экран
    try {
      const p = req.call(el, { navigationUI: 'hide' });
      if (p && p.then) p.then(lockLandscape).catch(() => {}); else lockLandscape();
    } catch (e) { /* отказ браузера — играем в окне */ }
  }
  function exit() {
    const ex = document.exitFullscreen || document.webkitExitFullscreen;
    if ((document.fullscreenElement || document.webkitFullscreenElement) && ex) ex.call(document).catch(() => {});
  }
  function setWanted(v) { wanted = v; if (!v) exit(); }

  // Вертикальная ориентация на телефоне: мир стоит на паузе, поверх — просьба повернуть.
  const portraitBlocked = () => isTouch() && !!portraitMQ && portraitMQ.matches;

  function init(settings) {
    wanted = settings.fullscreen !== false;
    // первое касание экрана в игре (после выхода из полного экрана — снова)
    window.addEventListener('touchend', () => enter(), { passive: true });
  }

  // Плагин App в Android-приложении: события и методы через мост Capacitor (игра собирается без @capacitor/core).
  const appPlugin = () => native() && !!window.Capacitor.nativeCallback && (window.Capacitor.PluginHeaders || []).some((h) => h.name === 'App');
  function appListen(eventName, fn) {
    if (appPlugin()) window.Capacitor.nativeCallback('App', 'addListener', { eventName }, (data, err) => { if (!err) fn(data); });
  }
  function appCall(method) { if (appPlugin()) window.Capacitor.nativePromise('App', method, {}).catch(() => {}); }

  // Игру свернули / вернули: в браузере — visibilitychange и pagehide, в приложении ещё pause/resume
  // (они же — когда поверх игры открыто окно оплаты Google Play). Обработчики могут сработать дважды.
  function onLifecycle(hide, show) {
    document.addEventListener('visibilitychange', () => (document.hidden ? hide() : show()));
    window.addEventListener('pagehide', hide);
    appListen('pause', hide);
    appListen('resume', show);
  }
  // Кнопка и жест «Назад» на Android. back() вернул false — в игре делать нечего, приложение сворачивается.
  // Пока слушатель есть, Android сам игру по «Назад» не закрывает.
  function onBack(back) { appListen('backButton', () => { if (!back()) appCall('minimizeApp'); }); }

  return { init, enter, exit, setWanted, portraitBlocked, isTouch, standalone, onLifecycle, onBack };
})();
