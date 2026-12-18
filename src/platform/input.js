// Ввод: клавиатура + мышь (ПК) и виртуальный джойстик + кнопки (телефон). Отдаёт нормализованный объект для ядра.
SA.Input = (function () {
  const keys = {};
  const edge = {};        // одноразовые нажатия
  let mouseDown = false, click = null;
  const mouse = { x: 0, y: 0, seen: false };          // курсор над игрой (ручной прицел на ПК)
  const aim = { id: null, ox: 0, oy: 0, dx: 0, dy: 0 };  // перетаскивание кнопки атаки (прицел на телефоне)
  const touch = { id: null, ox: 0, oy: 0, x: 0, y: 0, active: false };
  const btn = { attack: false, interact: false };
  // джойстик: плавающий (появляется там, где коснулись левой половины) или закреплённый (x, y — доли экрана); s — размер
  let joy = { mode: 'float', x: 0.15, y: 0.7, s: 1 }, joyEl = null, knobEl = null;
  const joyR = () => 50 * joy.s;
  function placeJoy(cx, cy) {
    const S = 120 * joy.s, K = 50 * joy.s;
    Object.assign(joyEl.style, { width: S + 'px', height: S + 'px', left: (cx - S / 2) + 'px', top: (cy - S / 2) + 'px' });
    Object.assign(knobEl.style, { width: K + 'px', height: K + 'px', left: (S - K) / 2 + 'px', top: (S - K) / 2 + 'px', transform: 'translate(0px,0px)' });
  }
  function setJoy(j) {
    joy = Object.assign({ mode: 'float', x: 0.15, y: 0.7, s: 1 }, j || {});
    if (joyEl && joy.mode === 'fixed') placeJoy(joy.x * window.innerWidth, joy.y * window.innerHeight);
  }
  let enabled = true;
  const listeners = {};

  const on = (name, fn) => { (listeners[name] = listeners[name] || []).push(fn); };
  const fire = (name) => (listeners[name] || []).forEach((f) => f());

  const KEYMAP = {
    Space: 'dodge', ShiftLeft: 'dodge', ShiftRight: 'dodge', KeyQ: 'skill', KeyR: 'ult', KeyF: 'potion', Digit1: 'potion', KeyX: 'swap', Digit2: 'swap',
    KeyE: 'interact', Enter: 'interact',
  };
  const UIKEYS = { KeyK: 'elements', Escape: 'pause', KeyT: 'toggleAuto', F3: 'debug', KeyM: 'map', KeyL: 'quests', KeyP: 'pets', KeyH: 'heroes', KeyY: 'toggleAim' };

  function init(canvas, jEl, kEl) {
    joyEl = jEl; knobEl = kEl;
    setJoy(joy);
    window.addEventListener('keydown', (e) => {
      if (e.target && /INPUT|TEXTAREA/.test(e.target.tagName)) return;
      if (UIKEYS[e.code]) { e.preventDefault(); fire(UIKEYS[e.code]); return; }
      if (!keys[e.code] && KEYMAP[e.code]) edge[KEYMAP[e.code]] = true;
      if (!keys[e.code] && e.code === 'KeyJ') edge.attackPress = true;
      keys[e.code] = true;
      if (/Space|Arrow|Tab/.test(e.code)) e.preventDefault();
    });
    window.addEventListener('keyup', (e) => { keys[e.code] = false; });
    window.addEventListener('blur', () => { for (const k in keys) keys[k] = false; mouseDown = false; releaseTouch(); });
    document.addEventListener('visibilitychange', () => { if (document.hidden) releaseTouch(); });   // свернули приложение с пальцем на экране

    canvas.addEventListener('mousedown', (e) => {
      if (e.button !== 0) return;
      mouseDown = true; click = { x: e.clientX, y: e.clientY }; edge.attackPress = true;
      mouse.x = e.clientX; mouse.y = e.clientY; mouse.seen = true;
    });
    window.addEventListener('mousemove', (e) => { mouse.x = e.clientX; mouse.y = e.clientY; mouse.seen = true; });
    document.addEventListener('mouseleave', () => { mouse.seen = false; });
    window.addEventListener('mouseup', () => { mouseDown = false; });
    canvas.addEventListener('contextmenu', (e) => e.preventDefault());

    // джойстик: касание левой половины экрана
    canvas.addEventListener('touchstart', (e) => {
      stale(e);
      for (const t of e.changedTouches) {
        const fixed = joy.mode === 'fixed', fx = joy.x * window.innerWidth, fy = joy.y * window.innerHeight;
        const inZone = fixed ? Math.hypot(t.clientX - fx, t.clientY - fy) < joyR() * 2.4 || t.clientX < window.innerWidth * 0.4 : t.clientX < window.innerWidth * 0.5;
        if (inZone && touch.id === null) {
          touch.id = t.identifier; touch.x = t.clientX; touch.y = t.clientY; touch.active = true;
          // закреплённый: центр на месте, ведём от него; плавающий — центр там, где коснулись
          if (fixed) { touch.ox = fx; touch.oy = fy; } else { touch.ox = t.clientX; touch.oy = t.clientY; }
          placeJoy(touch.ox, touch.oy);
          joyEl.style.display = 'block';
        } else {
          click = { x: t.clientX, y: t.clientY };   // касание правой половины — выбор цели
        }
      }
      e.preventDefault();
    }, { passive: false });
    canvas.addEventListener('touchmove', (e) => {
      stale(e);
      for (const t of e.changedTouches) if (t.identifier === touch.id) {
        touch.x = t.clientX; touch.y = t.clientY;
        let dx = touch.x - touch.ox, dy = touch.y - touch.oy;
        const l = Math.hypot(dx, dy), R = joyR(); if (l > R) { dx = dx / l * R; dy = dy / l * R; }
        knobEl.style.transform = 'translate(' + dx + 'px,' + dy + 'px)';
      }
      e.preventDefault();
    }, { passive: false });
    const end = (e) => {
      for (const t of e.changedTouches) if (t.identifier === touch.id) releaseTouch();
      stale(e);
    };
    canvas.addEventListener('touchend', end); canvas.addEventListener('touchcancel', end);
  }

  // Отпустить джойстик (и кнопку атаки): палец подняли, касание отменили или потеряли.
  function releaseTouch() {
    if (touch.id !== null || touch.active) {
      touch.id = null; touch.active = false;
      if (joyEl) { if (joy.mode === 'fixed') placeJoy(joy.x * window.innerWidth, joy.y * window.innerHeight); else joyEl.style.display = 'none'; }
    }
  }
  // Палец джойстика уже не на экране, а «отпущен» не пришло (бывает в WebView) — отпускаем по списку касаний.
  function stale(e) {
    if (touch.id === null || !e.touches) return;
    for (const t of e.touches) if (t.identifier === touch.id) return;
    releaseTouch();
  }

  // Экранные кнопки (телефон и мышь по HUD)
  function bindButton(el, action) {
    const down = (e) => {
      e.preventDefault(); e.stopPropagation();
      if (action === 'attack') {
        btn.attack = true; edge.attackPress = true;   // нажатие атаки рядом с NPC или станцией — действие
        const t = e.changedTouches ? e.changedTouches[0] : null;
        if (t) { aim.id = t.identifier; aim.ox = t.clientX; aim.oy = t.clientY; aim.dx = 0; aim.dy = 0; }
      } else edge[action] = true;
      if (action === 'interact') btn.interact = true; el.classList.add('pressed');
    };
    const up = (e) => { e.preventDefault(); if (action === 'attack') { btn.attack = false; aim.id = null; aim.dx = aim.dy = 0; el.style.setProperty('--ax', '0px'); el.style.setProperty('--ay', '0px'); } if (action === 'interact') btn.interact = false; el.classList.remove('pressed'); };
    if (action === 'attack') el.addEventListener('touchmove', (e) => {
      for (const t of e.changedTouches) if (t.identifier === aim.id) {
        aim.dx = t.clientX - aim.ox; aim.dy = t.clientY - aim.oy;
        const l = Math.hypot(aim.dx, aim.dy), k = l > 34 ? 34 / l : 1;
        el.style.setProperty('--ax', (aim.dx * k) + 'px'); el.style.setProperty('--ay', (aim.dy * k) + 'px');
      }
      e.preventDefault();
    }, { passive: false });
    el.addEventListener('touchstart', down, { passive: false });
    el.addEventListener('touchend', up); el.addEventListener('touchcancel', up);
    el.addEventListener('mousedown', down); el.addEventListener('mouseup', up); el.addEventListener('mouseleave', up);
  }

  function poll(toWorld) {
    let mx = 0, my = 0;
    if (enabled) {
      if (keys.KeyA || keys.ArrowLeft) mx -= 1;
      if (keys.KeyD || keys.ArrowRight) mx += 1;
      if (keys.KeyW || keys.ArrowUp) my -= 1;
      if (keys.KeyS || keys.ArrowDown) my += 1;
      if (touch.active) {
        const dx = touch.x - touch.ox, dy = touch.y - touch.oy, l = Math.hypot(dx, dy);
        if (l > 8 * joy.s) { const k = Math.min(1, l / joyR()); mx = dx / l * k; my = dy / l * k; }
      }
    }
    const out = {
      moveX: mx, moveY: my,
      attack: enabled && (mouseDown || keys.KeyJ || btn.attack),
      swap: enabled && !!edge.swap,
      interactHeld: enabled && (keys.KeyE || keys.Enter || btn.interact),
      dodge: enabled && !!edge.dodge, skill: enabled && !!edge.skill, ult: enabled && !!edge.ult,
      potion: enabled && !!edge.potion, interact: enabled && !!edge.interact, attackPress: enabled && !!edge.attackPress,
      clickX: null, clickY: null, aimX: null, aimY: null, aimDir: null,
    };
    if (enabled && toWorld && mouse.seen) { const w = toWorld(mouse.x, mouse.y); out.aimX = w[0]; out.aimY = w[1]; }
    if (enabled && btn.attack && aim.id !== null && Math.hypot(aim.dx, aim.dy) > 14) { const l = Math.hypot(aim.dx, aim.dy); out.aimDir = [aim.dx / l, aim.dy / l]; }
    if (click && enabled && toWorld) { const w = toWorld(click.x, click.y); out.clickX = w[0]; out.clickY = w[1]; }
    click = null;
    for (const k in edge) edge[k] = false;
    return out;
  }

  function setEnabled(v) { enabled = v; if (!v) { mouseDown = false; btn.attack = false; btn.interact = false; releaseTouch(); } }

  const mousePos = () => (mouse.seen ? mouse : null);
  const touchDevice = () => window.matchMedia && window.matchMedia('(hover: none) and (pointer: coarse)').matches;
  return { init, poll, bindButton, on, setEnabled, mousePos, touchDevice, setJoy };
})();

// Хранилище сохранений (браузер). В Unity заменяется на PlayerPrefs/файл.
SA.Storage = {
  get: (k) => { try { return localStorage.getItem(k); } catch (e) { return null; } },
  set: (k, v) => { try { localStorage.setItem(k, v); } catch (e) { /* приватный режим */ } },
};
