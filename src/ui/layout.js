// Расположение и размер кнопок и джойстика — настраивает сам игрок (Настройки → «Кнопки и джойстик»).
// profile.settings.layout: { btn: { atk: { x, y, s }, … }, joy: { mode: 'float' | 'fixed', x, y, s } };
// x, y — центр в долях экрана, s — размер (1 — как по умолчанию). Пустой btn — раскладка по умолчанию из CSS.
SA.Layout = (function () {
  const BTN = {
    atk: ['#btnAttack', 104, 104], skill: ['#btnSkill', 66, 66], ult: ['#btnUlt', 58, 58],
    swap: ['#btnSwap', 84, 62], dodge: ['#btnDodge', 58, 58], pot: ['#btnPotion', 54, 54],
  };
  const SMIN = 0.6, SMAX = 1.8;
  const $ = (s) => document.querySelector(s);
  let st = null;

  function cfg() {
    const L = st.layout || (st.layout = {});
    if (!L.btn) L.btn = {};
    if (!L.joy) L.joy = { mode: 'float', x: 0.15, y: 0.7, s: 1 };
    return L;
  }

  function apply(settings) {
    if (settings) st = settings;
    if (!st) return;
    const L = cfg(), custom = Object.keys(L.btn).length > 0;
    $('#actions').classList.toggle('custom', custom);
    for (const id in BTN) {
      const [sel, w, h] = BTN[id], el = $(sel), b = L.btn[id];
      if (!custom || !b) { for (const k of ['left', 'top', 'right', 'bottom', 'width', 'height']) el.style[k] = ''; continue; }
      const k = st.btnScale || 1, W = w * b.s * k, H = h * b.s * k;   // btnScale — общий размер кнопок (Настройки → Интерфейс)
      el.style.width = W + 'px'; el.style.height = H + 'px';
      el.style.left = Math.round(b.x * innerWidth - W / 2) + 'px'; el.style.top = Math.round(b.y * innerHeight - H / 2) + 'px';
      el.style.right = 'auto'; el.style.bottom = 'auto';
    }
    document.body.classList.toggle('joy-fixed', L.joy.mode === 'fixed');
    SA.Input.setJoy(L.joy);
  }

  // Текущее положение кнопок (раскладка по умолчанию из CSS) — в доли экрана, чтобы дальше двигать.
  function capture() {
    const L = cfg();
    for (const id in BTN) {
      if (L.btn[id]) continue;
      const [sel, w] = BTN[id], r = $(sel).getBoundingClientRect();
      L.btn[id] = { x: (r.left + r.width / 2) / innerWidth, y: (r.top + r.height / 2) / innerHeight, s: r.width / w / (st.btnScale || 1) };
    }
  }

  // Режим правки поверх игры: тянуть кнопки и джойстик, «−/+» — размер выбранного.
  function edit(done) {
    capture(); apply();
    const L = cfg();
    let sel = 'atk', drag = null;
    const ov = document.createElement('div');
    ov.id = 'layoutEd';
    ov.innerHTML = '<div class="le-bar"><b>' + SA.T('Перетащите кнопки и джойстик') + '</b>' +
      '<button class="btn sm" data-le="minus">−</button><span id="leSize"></span><button class="btn sm" data-le="plus">+</button>' +
      '<button class="btn sm" data-le="joy"></button><button class="btn sm" data-le="reset">' + SA.T('Сбросить') + '</button>' +
      '<button class="btn sm go" data-le="done">' + SA.T('Готово') + '</button></div><div class="le-joy" id="leJoy"><i></i><span></span></div>';
    document.body.appendChild(ov);
    document.body.classList.add('layout-edit');
    const joyEl = ov.querySelector('#leJoy');
    const scaleOf = (id) => (id === 'joy' ? L.joy.s : L.btn[id].s);
    const refresh = () => {
      apply();
      const j = L.joy, S = 120 * j.s;
      Object.assign(joyEl.style, { width: S + 'px', height: S + 'px', left: (j.x * innerWidth - S / 2) + 'px', top: (j.y * innerHeight - S / 2) + 'px' });
      joyEl.querySelector('span').textContent = j.mode === 'fixed' ? SA.T('джойстик') : SA.T('джойстик: где коснулись');
      joyEl.classList.toggle('on', sel === 'joy');
      for (const id in BTN) $(BTN[id][0]).classList.toggle('le-on', sel === id);
      ov.querySelector('#leSize').textContent = Math.round(scaleOf(sel) * 100) + '%';
      ov.querySelector('[data-le="joy"]').textContent = j.mode === 'fixed' ? SA.T('Джойстик: закреплён') : SA.T('Джойстик: плавающий');
    };
    const idOf = (el) => { for (const id in BTN) if (el && el.closest(BTN[id][0])) return id; return el && el.closest('#leJoy') ? 'joy' : null; };
    const down = (e) => {
      const id = idOf(e.target);
      if (!id) return;
      e.preventDefault(); e.stopPropagation();
      sel = id;
      const p = id === 'joy' ? L.joy : L.btn[id];
      drag = { id, sx: e.clientX, sy: e.clientY, x: p.x, y: p.y };
      refresh();
    };
    const move = (e) => {
      if (!drag) return;
      const p = drag.id === 'joy' ? L.joy : L.btn[drag.id];
      p.x = Math.min(0.97, Math.max(0.03, drag.x + (e.clientX - drag.sx) / innerWidth));
      p.y = Math.min(0.97, Math.max(0.05, drag.y + (e.clientY - drag.sy) / innerHeight));
      refresh();
    };
    const up = () => { drag = null; };
    document.addEventListener('pointerdown', down, true);
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
    ov.querySelector('.le-bar').onclick = (e) => {
      const b = e.target.closest('[data-le]'); if (!b) return;
      SA.Audio.play('click');
      const k = b.dataset.le, p = sel === 'joy' ? L.joy : L.btn[sel];
      if (k === 'minus' || k === 'plus') p.s = Math.min(SMAX, Math.max(SMIN, Math.round((p.s + (k === 'plus' ? 0.1 : -0.1)) * 10) / 10));
      else if (k === 'joy') { L.joy.mode = L.joy.mode === 'fixed' ? 'float' : 'fixed'; sel = 'joy'; }
      else if (k === 'reset') { L.btn = {}; L.joy = { mode: 'float', x: 0.15, y: 0.7, s: 1 }; apply(); capture(); sel = 'atk'; }
      else if (k === 'done') {
        document.removeEventListener('pointerdown', down, true);
        window.removeEventListener('pointermove', move);
        window.removeEventListener('pointerup', up);
        ov.remove(); document.body.classList.remove('layout-edit');
        for (const id in BTN) $(BTN[id][0]).classList.remove('le-on');
        apply();
        if (done) done();
        return;
      }
      refresh();
    };
    refresh();
  }

  window.addEventListener('resize', () => apply());
  return { apply, edit, BTN };
})();
