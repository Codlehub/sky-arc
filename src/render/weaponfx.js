// Эффекты оружия: след удара для каждого вида атаки (взмах, вихрь, серия кинжалов, удар сверху, укол,
// метание, выстрел, каст, заряженные удары), искры попаданий, ударные волны, аура заряда, шлейфы снарядов.
// Частицы живут в renderer.fx; здесь — их создание и отрисовка.
SA.WeaponFX = (function () {
  const U = SA.U;
  const ease = (k) => 1 - Math.pow(1 - k, 3);
  const MAXP = 420;   // предел частиц, чтобы большие бои не тормозили

  function rgba(hex, a) {
    if (!hex || hex[0] !== '#') return 'rgba(255,255,255,' + a + ')';
    const n = parseInt(hex.length === 4 ? hex.slice(1).split('').map((c) => c + c).join('') : hex.slice(1, 7), 16);
    return 'rgba(' + ((n >> 16) & 255) + ',' + ((n >> 8) & 255) + ',' + (n & 255) + ',' + a + ')';
  }
  // Точка «кисти» героя: от неё идут выстрелы и касты.
  const hand = (s, a) => [s.x + Math.cos(a) * 12, s.y - 18 + Math.sin(a) * 7];

  function part(r, o) { if (r.fx.length < MAXP) r.fx.push(Object.assign({ kind: 'p', t: 0 }, o)); }
  function sparks(r, x, y, a, spread, n, speed, color, glow, line) {
    for (let i = 0; i < n; i++) {
      const aa = a + (Math.random() - 0.5) * spread, s = speed * (0.4 + Math.random() * 0.8);
      part(r, { x, y, vx: Math.cos(aa) * s, vy: Math.sin(aa) * s, color, life: 0.22 + Math.random() * 0.3, size: 1.2 + Math.random() * 1.6, glow, line, drag: 0.86, grav: 60 });
    }
  }


  // ---------- стихийные частицы ----------
  // У каждой стихии свой вид: огонь — языки пламени, вода — брызги, природа — листья, молния — разряды, свет — искры,
  // тьма — дым, фейская — лепестки, демоническая — адское пламя, ангельская — перья, драконья — угли, проклятие — руны,
  // токсин — пузыри. Частицы идут за кончиком оружия при взмахе, за снарядами, вспыхивают при попадании и слегка
  // струятся от оружия в руке. Общий предел частиц — MAXP (в режиме экономии батареи частиц вдвое меньше).
  const EL = {
    fire: { cols: ['#ffe14a', '#ffa42b', '#ff5a1a', '#b8200a'], shape: 'flame', grav: -110, size: [4.5, 9], life: [0.3, 0.55], speed: 45 },
    water: { cols: ['#bfe6ff', '#5cb8ff', '#1f7ad0'], shape: 'drop', grav: 420, size: [2.4, 4], life: [0.35, 0.6], speed: 120 },
    nature: { cols: ['#9be25a', '#59c13a', '#2f8a2a'], shape: 'leaf', grav: 45, size: [3.6, 5.6], life: [0.6, 1], speed: 65, spin: 7 },
    lightning: { cols: ['#fff59a', '#ffe14a', '#4ab8ff'], shape: 'arc', grav: 0, size: [7, 12], life: [0.1, 0.2], speed: 30 },
    light: { cols: ['#ffe9a0', '#ffd23f', '#e8a820'], shape: 'star', grav: -15, size: [3, 5.5], life: [0.35, 0.7], speed: 40 },
    dark: { cols: ['#8a5cff', '#4a2f7a', '#21163a'], shape: 'smoke', grav: -25, size: [5, 10], life: [0.45, 0.8], speed: 25 },
    fey: { cols: ['#ffb0e6', '#ff8ad8', '#e05ab8'], shape: 'petal', grav: 35, size: [3, 5], life: [0.55, 0.9], speed: 70, spin: 9 },
    demonic: { cols: ['#ff6a8a', '#d1243a', '#7a0a30', '#2a0018'], shape: 'flame', grav: -95, size: [4.5, 8.5], life: [0.3, 0.55], speed: 45 },
    angelic: { cols: ['#fffaf0', '#fff0c0', '#ffd76a'], shape: 'feather', grav: 22, size: [4, 6.5], life: [0.7, 1.1], speed: 50, spin: 4 },
    dragon: { cols: ['#ffd23f', '#ff9d3b', '#c8401a'], shape: 'ember', grav: -70, size: [2.4, 4.2], life: [0.4, 0.8], speed: 85 },
    curse: { cols: ['#d8a0ff', '#b05cff', '#5a1a8a'], shape: 'rune', grav: -35, size: [3.6, 5.5], life: [0.5, 0.85], speed: 30, spin: 3 },
    toxin: { cols: ['#c8ff6a', '#9be22d', '#4a8a10'], shape: 'bubble', grav: -45, size: [2.6, 4.6], life: [0.5, 0.85], speed: 35 },
  };
  let emitK = 1;   // множитель числа частиц (экономия батареи — 0.5)
  function setEmitScale(k) { emitK = k; }
  const rnd = (a, b) => a + Math.random() * (b - a);
  // n частиц стихии el в точке (x, y): разлёт в направлении a (spread — разброс угла), vx/vy — скорость носителя.
  function emitEl(r, el, x, y, n, a, spread, o) {
    const E = EL[el]; if (!E) return;
    o = o || {};
    let cnt = n * emitK; cnt = Math.floor(cnt) + (Math.random() < cnt % 1 ? 1 : 0);
    for (let i = 0; i < cnt && r.fx.length < MAXP; i++) {
      const aa = a === undefined ? Math.random() * U.TAU : a + (Math.random() - 0.5) * (spread || 1), sp = E.speed * (o.speed || 1) * (0.4 + Math.random() * 0.8);
      r.fx.push({
        kind: 'ep', E, t: 0, life: rnd(E.life[0], E.life[1]) * (o.life || 1), size: rnd(E.size[0], E.size[1]) * (o.size || 1),
        x: x + (Math.random() - 0.5) * (o.jit || 4), y: y + (Math.random() - 0.5) * (o.jit || 4),
        vx: Math.cos(aa) * sp + (o.vx || 0), vy: Math.sin(aa) * sp + (o.vy || 0), rot: Math.random() * U.TAU, vr: (Math.random() - 0.5) * (E.spin || 0), seed: Math.random() * 1000,
      });
    }
  }
  // Цвет по возрасту частицы: от первого цвета палитры к последнему.
  function elCol(E, k) { const c = E.cols, i = Math.min(c.length - 1, Math.floor(k * c.length)); return c[i]; }
  function drawEP(g, f, dt) {
    const E = f.E, k = f.t / f.life;
    f.vx *= 0.94; f.vy = f.vy * 0.94 + E.grav * dt;
    f.x += f.vx * dt; f.y += f.vy * dt; f.rot += f.vr * dt;
    const a = Math.max(0, 1 - k), col = elCol(E, k);
    g.globalCompositeOperation = E.add ? 'lighter' : 'source-over';
    g.fillStyle = g.strokeStyle = col;
    const s = f.size;
    switch (E.shape) {
      case 'flame': {
        // язык пламени: капля, вытянутая вверх, с яркой сердцевиной
        const S = s * (1 - k * 0.55); g.globalAlpha = Math.min(1, a * 1.2);
        g.beginPath(); g.moveTo(f.x, f.y - S * 1.5); g.quadraticCurveTo(f.x + S * 0.9, f.y, f.x, f.y + S * 0.6); g.quadraticCurveTo(f.x - S * 0.9, f.y, f.x, f.y - S * 1.5); g.fill();
        if (k < 0.6) { g.globalCompositeOperation = 'lighter'; g.globalAlpha = a * 0.7; g.fillStyle = '#fff3c4'; g.beginPath(); g.arc(f.x, f.y + S * 0.1, S * 0.35, 0, U.TAU); g.fill(); }
        break;
      }
      case 'drop': g.globalAlpha = a; g.beginPath(); g.ellipse(f.x, f.y, s * 0.6, s, Math.atan2(f.vy, f.vx) + Math.PI / 2, 0, U.TAU); g.fill(); break;
      case 'leaf': case 'petal': g.globalAlpha = Math.min(1, a * 1.4); g.beginPath(); g.ellipse(f.x, f.y, s, s * 0.45, f.rot, 0, U.TAU); g.fill(); if (E.shape === 'leaf') { g.globalAlpha = a * 0.6; g.strokeStyle = '#1e5a1a'; g.lineWidth = 0.6; g.beginPath(); g.moveTo(f.x - Math.cos(f.rot) * s, f.y - Math.sin(f.rot) * s); g.lineTo(f.x + Math.cos(f.rot) * s, f.y + Math.sin(f.rot) * s); g.stroke(); } break;
      case 'arc': {
        // ломаная искра-разряд, каждый кадр новая
        g.globalAlpha = a; g.lineWidth = 1.4; g.beginPath(); g.moveTo(f.x, f.y);
        let px = f.x, py = f.y; const dir = f.rot;
        for (let i = 0; i < 3; i++) { px += Math.cos(dir + (Math.random() - 0.5) * 1.6) * s * 0.5; py += Math.sin(dir + (Math.random() - 0.5) * 1.6) * s * 0.5; g.lineTo(px, py); }
        g.stroke(); g.fillStyle = '#ffffff'; g.fillRect(f.x - 1, f.y - 1, 2, 2); break;
      }
      case 'star': { const S = s * (0.6 + 0.4 * Math.sin(f.seed + f.t * 20)); g.globalAlpha = a; g.fillRect(f.x - S, f.y - 0.6, S * 2, 1.2); g.fillRect(f.x - 0.6, f.y - S, 1.2, S * 2); g.fillStyle = '#ffffff'; g.fillRect(f.x - 1, f.y - 1, 2, 2); break; }
      case 'smoke': g.globalAlpha = a * 0.45; g.beginPath(); g.arc(f.x, f.y, s * (0.6 + k * 0.9), 0, U.TAU); g.fill(); break;
      case 'feather': {
        g.globalAlpha = a; g.beginPath(); g.ellipse(f.x, f.y, s, s * 0.32, f.rot, 0, U.TAU); g.fill();
        g.globalAlpha = a * 0.7; g.strokeStyle = '#d8c070'; g.lineWidth = 0.6; g.beginPath(); g.moveTo(f.x - Math.cos(f.rot) * s * 1.2, f.y - Math.sin(f.rot) * s * 1.2); g.lineTo(f.x + Math.cos(f.rot) * s * 0.8, f.y + Math.sin(f.rot) * s * 0.8); g.stroke(); break;
      }
      case 'ember': g.globalAlpha = a; g.fillRect(f.x - s / 2, f.y - s / 2, s, s); g.globalCompositeOperation = 'lighter'; g.globalAlpha = a * 0.35; g.fillRect(f.x - s, f.y - s, s * 2, s * 2); break;
      case 'rune': { const S = s; g.globalAlpha = a; g.lineWidth = 1; g.beginPath(); g.moveTo(f.x + Math.cos(f.rot) * S, f.y + Math.sin(f.rot) * S); for (let i = 1; i <= 3; i++) { const aa = f.rot + i * U.TAU / 3; g.lineTo(f.x + Math.cos(aa) * S, f.y + Math.sin(aa) * S); } g.stroke(); g.fillRect(f.x - 0.8, f.y - 0.8, 1.6, 1.6); break; }
      case 'bubble': { const S = s * (1 + k * 0.4); g.globalAlpha = a; g.lineWidth = 1; g.beginPath(); g.arc(f.x, f.y, S, 0, U.TAU); g.stroke(); g.globalAlpha = a * 0.25; g.fill(); g.globalAlpha = a; g.fillStyle = '#ffffff'; g.fillRect(f.x - S * 0.5, f.y - S * 0.5, 1.2, 1.2); break; }
    }
    g.globalAlpha = 1; g.globalCompositeOperation = 'source-over';
  }
  // Кончик оружия при взмахе: частицы по касательной к дуге (количество — по времени кадра).
  function tipEmit(r, f, px, py, ang, rate) {
    if (!f.el || !EL[f.el]) return;
    const dt = r.frameDt || 1 / 60;
    emitEl(r, f.el, px, py, rate * 1.6 * dt, ang, 1.2, { jit: 7 });
  }
  // Снаряд героя оставляет стихийный след.
  function projEmit(r, p) {
    if (!p.el || !EL[p.el]) return;
    const dt = r.frameDt || 1 / 60, back = Math.atan2(-p.vy, -p.vx);
    emitEl(r, p.el, p.x, p.y, 34 * dt, back, 0.9, { jit: 3, size: 0.8, life: 0.8 });
  }
  // Оружие в руке слегка «дышит» стихией.
  function auraEmit(r, el, x, y) {
    if (!EL[el] || Math.random() > (r.frameDt || 1 / 60) * 7) return;
    emitEl(r, el, x, y, 1, -Math.PI / 2, 1.2, { jit: 5, size: 0.75, speed: 0.5 });
  }

  // ---------- создание ----------
  function spawn(r, e) {
    const add = (o) => { if (r.fx.length < MAXP + 60) r.fx.push(Object.assign({ t: 0 }, o)); };
    switch (e.kind) {
      case 'atk': {
        const extra = { slash: 0.14, spin: 0.16, flurry: 0.1, smash: 0.16, heavy: 0.2, stab: 0.1, longstab: 0.16, thrust: 0.12, wave: 0.18, ground: 0.12, overhead: 0.2, pierce: 0.2 }[e.style] || 0.12;
        add({ kind: 'atk', style: e.style, src: e.src, a: e.a, dur: e.dur, life: e.dur + extra, color: e.color, range: e.range, dir: e.dir || 1, big: e.big, full: e.full, charge: e.charge, done: {}, el: e.el });
        const [hx, hy] = hand(e.src, e.a);
        // стихийная вспышка у руки в начале удара (заряженный — сильнее)
        if (e.el) emitEl(r, e.el, hx, hy, e.full ? 16 : e.big ? 9 : 5, e.a, 1.4, { jit: 6, speed: e.full ? 1.6 : 1 });
        // моментальные частицы в начале атаки
        if (e.style === 'shoot' || e.style === 'pierce') sparks(r, hx, hy, e.a, 0.5, e.style === 'pierce' ? 14 : 5, e.style === 'pierce' ? 220 : 120, e.color, true, true);
        if (e.style === 'cast' || e.style === 'flick' || e.style === 'orb') sparks(r, hx, hy, e.a, 1.4, e.style === 'orb' ? 16 : 7, 90, e.color, true);
        if (e.style === 'fan') for (let i = -1; i <= 1; i++) sparks(r, hx, hy, e.a + i * 0.26, 0.2, 3, 160, e.color, true, true);
        if (e.style === 'wave') sparks(r, hx, hy, e.a, 0.9, 12, 200, '#ffffff', true, true);
        if (e.style === 'throw' || e.style === 'javelin') sparks(r, hx, hy, e.a, 0.6, 5, 140, '#e8dcc0', false, true);
        break;
      }
      case 'hit': {
        const col = e.crit ? '#ffd23f' : e.color;
        if (e.el) emitEl(r, e.el, e.x, e.y, e.crit ? 12 : e.big ? 9 : 6, e.a, 1.8, { jit: 8, speed: 1.4 });
        sparks(r, e.x, e.y, e.a, 1.3, e.crit ? 12 : e.big ? 9 : 6, e.crit ? 230 : 170, col, true, true);
        sparks(r, e.x, e.y, e.a + Math.PI, 2, 3, 60, '#ffffff', true);
        add({ kind: 'flash', x: e.x, y: e.y, a: e.a, life: e.crit ? 0.16 : 0.1, size: e.crit ? 14 : e.big ? 11 : 8, color: col });
        if (e.crit) add({ kind: 'ring', x: e.x, y: e.y, r: 22, life: 0.22, color: '#ffd23f', w: 2 });
        break;
      }
      case 'quake': {
        add({ kind: 'ring', x: e.x, y: e.y, r: e.r, life: 0.38, color: e.color, w: 4, flat: true });
        add({ kind: 'ring', x: e.x, y: e.y, r: e.r * 0.65, life: 0.28, color: '#ffffff', w: 2, flat: true });
        add({ kind: 'crack', x: e.x, y: e.y, r: e.r * 0.7, life: 0.9, seed: Math.random() * 100 });
        for (let i = 0; i < 16; i++) {
          const a = Math.random() * U.TAU, s = 60 + Math.random() * 110;
          part(r, { x: e.x + Math.cos(a) * 8, y: e.y + Math.sin(a) * 4, vx: Math.cos(a) * s, vy: Math.sin(a) * s * 0.5 - 90 - Math.random() * 60, color: Math.random() < 0.5 ? '#8a7a66' : '#c9b49a', life: 0.5 + Math.random() * 0.3, size: 2 + Math.random() * 2.5, grav: 420, drag: 0.97, rock: true });
        }
        for (let i = 0; i < 10; i++) { const a = Math.random() * U.TAU; part(r, { x: e.x + Math.cos(a) * e.r * 0.5, y: e.y + Math.sin(a) * e.r * 0.25, vx: Math.cos(a) * 30, vy: -10, color: 'rgba(230,220,200,0.7)', life: 0.6, size: 5 + Math.random() * 4, puff: true, drag: 0.9 }); }
        break;
      }
      case 'starfall': {
        // звезда падает с неба: светящийся след сверху вниз и вспышка
        add({ kind: 'streak', x: e.x, y: e.y, life: 0.22, color: '#fff3b0' });
        sparks(r, e.x, e.y, -Math.PI / 2, 2.6, 14, 160, '#d9b8ff', true, true);
        add({ kind: 'flash', x: e.x, y: e.y, a: 0, life: 0.2, size: 18, color: '#fff3b0' });
        break;
      }
      case 'shards':
        for (let i = 0; i < 12; i++) { const a = Math.random() * U.TAU, s = 80 + Math.random() * 90; part(r, { x: e.x, y: e.y, vx: Math.cos(a) * s, vy: Math.sin(a) * s - 40, color: i % 3 ? e.color : '#ffffff', life: 0.5, size: 2.5, grav: 260, drag: 0.95, shard: true, rot: Math.random() * 6 }); }
        add({ kind: 'ring', x: e.x, y: e.y, r: 26, life: 0.25, color: '#dfe6ee', w: 2 });
        break;
    }
  }

  // ---------- аура заряда (каждый кадр, пока герой копит удар) ----------
  function chargeAura(r, g, h, T) {
    const f = Math.min(1, h.chargeT / T), col = (SA.DATA.elements[h.weapon.el] || {}).color || '#fff';
    const full = f > 0.92, t = r.time;
    g.save();
    g.globalCompositeOperation = 'lighter';
    // кольцо на земле сжимается к герою
    const R = 34 - f * 16;
    g.strokeStyle = full ? 'rgba(255,255,255,' + (0.6 + Math.sin(t * 40) * 0.3) + ')' : rgba(col, 0.35 + f * 0.5);
    g.lineWidth = 1.5 + f * 2;
    g.beginPath(); g.ellipse(h.x, h.y, R, R * 0.45, 0, 0, U.TAU); g.stroke();
    // свечение вокруг корпуса
    const grd = g.createRadialGradient(h.x, h.y - 22, 2, h.x, h.y - 22, 26 + f * 14);
    grd.addColorStop(0, rgba(full ? '#ffffff' : col, 0.15 + f * 0.35)); grd.addColorStop(1, rgba(col, 0));
    g.fillStyle = grd; g.beginPath(); g.arc(h.x, h.y - 22, 26 + f * 14, 0, U.TAU); g.fill();
    g.restore();
    // частицы стягиваются к руке
    if (Math.random() < 0.5 + f) {
      const a = Math.random() * U.TAU, d = 34 + Math.random() * 16, hx = h.x, hy = h.y - 20;
      part(r, { x: hx + Math.cos(a) * d, y: hy + Math.sin(a) * d * 0.7, tx: hx, ty: hy, color: full ? '#ffffff' : col, life: 0.32, size: 1.5 + f * 1.5, glow: true, home: true });
    }
  }

  // ---------- отрисовка ----------
  // Серповидная полоса взмаха: от угла a0 до a1, внешний радиус R, толщина th (сужается к концам).
  function crescent(g, x, y, R, th, a0, a1, color, alpha, flat) {
    const n = 18, sy = flat ? 0.55 : 0.8;
    g.beginPath();
    for (let i = 0; i <= n; i++) { const k = i / n, a = a0 + (a1 - a0) * k; g.lineTo(x + Math.cos(a) * R, y + Math.sin(a) * R * sy); }
    for (let i = n; i >= 0; i--) { const k = i / n, a = a0 + (a1 - a0) * k, w = th * Math.pow(Math.sin(Math.PI * Math.min(1, k * 1.05)), 0.7); g.lineTo(x + Math.cos(a) * (R - w), y + Math.sin(a) * (R - w) * sy); }
    g.closePath();
    g.fillStyle = rgba(color, alpha); g.fill();
    g.globalCompositeOperation = 'lighter';
    g.beginPath();
    for (let i = Math.floor(n * 0.15); i <= n; i++) { const k = i / n, a = a0 + (a1 - a0) * k; g.lineTo(x + Math.cos(a) * (R - 1), y + Math.sin(a) * (R - 1) * sy); }
    g.strokeStyle = 'rgba(255,255,255,' + alpha + ')'; g.lineWidth = 1.6; g.stroke();
    g.globalCompositeOperation = 'source-over';
  }
  function lance(g, x, y, a, len, w, color, alpha) {
    g.save(); g.translate(x, y); g.rotate(a);
    g.fillStyle = rgba(color, alpha * 0.6);
    g.beginPath(); g.moveTo(0, -w); g.lineTo(len, 0); g.lineTo(0, w); g.closePath(); g.fill();
    g.fillStyle = 'rgba(255,255,255,' + alpha + ')';
    g.beginPath(); g.moveTo(len * 0.25, -w * 0.35); g.lineTo(len, 0); g.lineTo(len * 0.25, w * 0.35); g.closePath(); g.fill();
    g.restore();
  }

  function drawAtk(r, g, f) {
    const s = f.src, k = Math.min(1, f.t / f.dur), out = f.t > f.dur ? 1 - (f.t - f.dur) / (f.life - f.dur) : 1;
    const x = s.x, y = s.y - 16, R = Math.max(30, f.range || 50), col = f.color, a = f.a, d = f.dir;
    const [hx, hy] = hand(s, a);
    g.save();
    g.globalCompositeOperation = 'source-over';
    switch (f.style) {
      case 'slash': case 'smash': case 'heavy': case 'overhead': case 'wave': {
        // широта и наклон взмаха по виду атаки
        const W = { slash: 2.1, smash: 2.3, heavy: 3.1, overhead: 3.0, wave: 2.4 }[f.style];
        const start = f.style === 'overhead' || f.style === 'heavy' ? a - d * W * 0.75 : a - d * W / 2;
        const cur = start + d * W * ease(k);
        const th = { slash: 12, smash: 16, heavy: 20, overhead: 22, wave: 18 }[f.style] * (f.big ? 1.2 : 1);
        crescent(g, x, y, R * (f.style === 'wave' ? 1.05 : 0.95), th, start, cur, col, 0.55 * out, f.style === 'overhead' || f.style === 'heavy');
        if (k < 1) { const sy = f.style === 'overhead' || f.style === 'heavy' ? 0.55 : 0.8; tipEmit(r, f, x + Math.cos(cur) * R * 0.9, y + Math.sin(cur) * R * 0.9 * sy, cur + d * Math.PI / 2, f.style === 'slash' ? 110 : 150); }
        if (f.style === 'wave') crescent(g, x, y, R * 0.8, th * 0.6, start + d * 0.2, cur, '#ffffff', 0.35 * out);
        // удар о землю в конце тяжёлого взмаха
        if ((f.style === 'heavy' || f.style === 'overhead' || f.style === 'smash') && k >= 0.85 && !f.done.hit) {
          f.done.hit = true;
          const ix = s.x + Math.cos(a) * R * 0.7, iy = s.y + Math.sin(a) * R * 0.4;
          r.fx.push({ kind: 'ring', x: ix, y: iy, r: f.style === 'smash' ? 26 : 44, life: 0.3, color: col, w: 3, flat: true, t: 0 });
          for (let i = 0; i < (f.style === 'smash' ? 5 : 10); i++) { const aa = Math.random() * U.TAU; part(r, { x: ix, y: iy, vx: Math.cos(aa) * 70, vy: -60 - Math.random() * 70, color: '#c9b49a', life: 0.45, size: 2 + Math.random() * 2, grav: 380, rock: true }); }
          r.cam.shake = Math.max(r.cam.shake, f.style === 'smash' ? 1.5 : 4);
        }
        break;
      }
      case 'spin': {
        // полный оборот вокруг героя
        const cur = a + d * U.TAU * ease(k);
        crescent(g, x, y + 4, R * 0.9, 13, cur - d * Math.min(U.TAU * 0.92, U.TAU * ease(k)), cur, col, 0.5 * out, true);
        if (k < 1) tipEmit(r, f, x + Math.cos(cur) * R * 0.85, y + 4 + Math.sin(cur) * R * 0.85 * 0.55, cur + d * Math.PI / 2, 160);
        g.strokeStyle = 'rgba(255,255,255,' + 0.25 * out + ')'; g.lineWidth = 1;
        for (let i = 0; i < 3; i++) { g.beginPath(); g.ellipse(x, y + 4, R * (0.55 + i * 0.12), R * (0.3 + i * 0.07), 0, cur + i, cur + i + 1.4); g.stroke(); }
        break;
      }
      case 'flurry': {
        // две быстрые накрест
        for (let i = 0; i < 2; i++) {
          const kk = U.clamp((k - i * 0.35) / 0.65, 0, 1); if (kk <= 0) continue;
          const aa = a + (i ? -0.55 : 0.55), L = R * 0.95, cx = x + Math.cos(a) * R * 0.45, cy = y + Math.sin(a) * R * 0.3;
          const p0 = [cx - Math.cos(aa + Math.PI / 2) * L * 0.5, cy - Math.sin(aa + Math.PI / 2) * L * 0.5];
          g.strokeStyle = rgba(col, 0.8 * out); g.lineWidth = 3.5; g.lineCap = 'round';
          g.beginPath(); g.moveTo(p0[0], p0[1]); g.lineTo(p0[0] + Math.cos(aa + Math.PI / 2) * L * ease(kk), p0[1] + Math.sin(aa + Math.PI / 2) * L * ease(kk)); g.stroke();
          g.strokeStyle = 'rgba(255,255,255,' + 0.9 * out + ')'; g.lineWidth = 1.2; g.stroke();
          if (kk < 1) tipEmit(r, f, p0[0] + Math.cos(aa + Math.PI / 2) * L * ease(kk), p0[1] + Math.sin(aa + Math.PI / 2) * L * ease(kk), aa + Math.PI / 2, 90);
        }
        break;
      }
      case 'stab': case 'thrust': case 'longstab': {
        const reach = (f.style === 'longstab' ? 1.25 : 1) * R, ext = k < 0.45 ? ease(k / 0.45) : 1 - (k - 0.45) / 0.55 * 0.4;
        lance(g, s.x + Math.cos(a) * 6, y + Math.sin(a) * 4, a, reach * ext, f.style === 'longstab' ? 7 : 5, col, 0.9 * out);
        if (k < 0.6) tipEmit(r, f, s.x + Math.cos(a) * (6 + reach * ext), y + Math.sin(a) * (4 + reach * ext), a, 120);
        // линии скорости
        g.strokeStyle = 'rgba(255,255,255,' + 0.4 * out + ')'; g.lineWidth = 1;
        for (let i = -1; i <= 1; i += 2) { const ox = -Math.sin(a) * i * 9, oy = Math.cos(a) * i * 6; g.beginPath(); g.moveTo(s.x + ox, y + oy); g.lineTo(s.x + ox + Math.cos(a) * reach * ext * 0.7, y + oy + Math.sin(a) * reach * ext * 0.7); g.stroke(); }
        if (f.style === 'longstab' && k > 0.3 && !f.done.tip) { f.done.tip = true; r.fx.push({ kind: 'flash', x: s.x + Math.cos(a) * reach, y: y + Math.sin(a) * reach * 0.8, a, life: 0.12, size: 12, color: col, t: 0 }); }
        break;
      }
      case 'throw': case 'javelin': {
        // короткий замах кистью вперёд
        crescent(g, x, y, 22, 8, a - d * 1.6, a - d * 1.6 + d * 1.8 * ease(k), '#e8dcc0', 0.45 * out);
        break;
      }
      case 'shoot': case 'pierce': case 'fan': case 'burst': {
        // вспышка тетивы/ствола; у очереди — три вспышки
        const shots = f.style === 'burst' ? 3 : 1;
        for (let i = 0; i < shots; i++) {
          const kk = (f.t - i * 0.11) / 0.12; if (kk < 0 || kk > 1) continue;
          g.fillStyle = rgba(i === 0 && f.style === 'pierce' ? '#ffffff' : col, 0.8 * (1 - kk));
          g.beginPath(); g.arc(hx + Math.cos(a) * 6, hy + Math.sin(a) * 6, 4 + (1 - kk) * 5, 0, U.TAU); g.fill();
          if (!f.done['s' + i] && f.style === 'burst') { f.done['s' + i] = true; sparks(r, hx, hy, a, 0.4, 4, 150, col, true, true); }
        }
        if (f.style === 'pierce') { g.strokeStyle = 'rgba(255,255,255,' + 0.7 * out * (1 - k) + ')'; g.lineWidth = 3; g.beginPath(); g.moveTo(hx, hy); g.lineTo(hx + Math.cos(a) * R * 1.3, hy + Math.sin(a) * R * 1.3); g.stroke(); }
        break;
      }
      case 'cast': case 'orb': case 'flick': {
        // магический круг у руки
        const Rc = f.style === 'flick' ? 7 : f.style === 'orb' ? 16 : 11, rot = r.time * 6;
        g.strokeStyle = rgba(col, 0.85 * out); g.lineWidth = 1.5;
        g.beginPath(); g.ellipse(hx, hy, Rc * (0.6 + k * 0.6), Rc * (0.6 + k * 0.6) * 0.6, 0, 0, U.TAU); g.stroke();
        for (let i = 0; i < 6; i++) { const aa = rot + i * U.TAU / 6; g.fillStyle = rgba(col, out); g.fillRect(hx + Math.cos(aa) * Rc - 1, hy + Math.sin(aa) * Rc * 0.6 - 1, 2, 2); }
        g.fillStyle = 'rgba(255,255,255,' + 0.7 * (1 - k) + ')'; g.beginPath(); g.arc(hx, hy, 3 + (1 - k) * 4, 0, U.TAU); g.fill();
        if (k < 1) tipEmit(r, f, hx, hy, undefined, 60);
        break;
      }
      case 'ground': {
        // вертикальный удар в землю
        const ext = ease(k);
        g.fillStyle = rgba(col, 0.6 * out); g.fillRect(s.x - 4, s.y - 60 + 44 * ext, 8, 20);
        if (k > 0.8 && !f.done.burst) { f.done.burst = true; emitEl(r, f.el, s.x, s.y - 4, 22, -Math.PI / 2, 3, { jit: 30, speed: 1.6 }); }
        break;
      }
    }
    g.restore();
  }

  // Возвращает true, если частица/эффект нарисован здесь.
  function draw(r, g, f, dt) {
    const k = f.t / f.life;
    switch (f.kind) {
      case 'atk': if (f.src) drawAtk(r, g, f); return true;
      case 'p': {
        if (f.home) { f.x += (f.tx - f.x) * Math.min(1, dt * 9); f.y += (f.ty - f.y) * Math.min(1, dt * 9); }
        else {
          const dr = f.drag || 0.92;
          f.x += f.vx * dt; f.y += f.vy * dt; f.vx *= dr; f.vy = f.vy * dr + (f.grav !== undefined ? f.grav : 30) * dt;
        }
        g.globalAlpha = Math.max(0, 1 - k);
        if (f.glow) g.globalCompositeOperation = 'lighter';
        g.fillStyle = f.color;
        if (f.line) { g.strokeStyle = f.color; g.lineWidth = f.size; g.beginPath(); g.moveTo(f.x, f.y); g.lineTo(f.x - f.vx * 0.03, f.y - f.vy * 0.03); g.stroke(); }
        else if (f.puff) { g.beginPath(); g.arc(f.x, f.y, f.size * (1 + k), 0, U.TAU); g.fill(); }
        else if (f.shard) { g.translate(f.x, f.y); g.rotate(f.rot + k * 8); g.fillRect(-f.size, -f.size * 0.4, f.size * 2, f.size * 0.8); }
        else g.fillRect(f.x - f.size / 2, f.y - f.size / 2, f.size, f.size);
        return true;
      }
      case 'flash': {
        g.globalCompositeOperation = 'lighter'; g.globalAlpha = 1 - k;
        g.translate(f.x, f.y); g.rotate(f.a + Math.PI / 4);
        const S = f.size * (1 - k * 0.4);
        g.fillStyle = f.color; g.fillRect(-S, -1.5, S * 2, 3); g.fillRect(-1.5, -S, 3, S * 2);
        g.fillStyle = '#ffffff'; g.fillRect(-S * 0.5, -0.8, S, 1.6); g.fillRect(-0.8, -S * 0.5, 1.6, S);
        return true;
      }
      case 'ring': {
        g.globalCompositeOperation = 'lighter'; g.globalAlpha = (1 - k) * 0.9;
        g.strokeStyle = f.color; g.lineWidth = f.w * (1 - k * 0.5);
        const R = f.r * (0.3 + ease(k) * 0.7);
        g.beginPath(); g.ellipse(f.x, f.y, R, R * (f.flat ? 0.45 : 0.75), 0, 0, U.TAU); g.stroke();
        return true;
      }
      case 'streak': {
        g.globalCompositeOperation = 'lighter'; g.globalAlpha = 1 - k;
        const grd = g.createLinearGradient(f.x, f.y - 220, f.x, f.y);
        grd.addColorStop(0, 'rgba(255,243,176,0)'); grd.addColorStop(1, f.color);
        g.strokeStyle = grd; g.lineWidth = 5 * (1 - k * 0.5); g.beginPath(); g.moveTo(f.x + 40, f.y - 220); g.lineTo(f.x, f.y); g.stroke();
        return true;
      }
      case 'crack': {
        g.globalAlpha = Math.min(1, (1 - k) * 2) * 0.55; g.strokeStyle = '#1a1210'; g.lineWidth = 2;
        let sd = f.seed;
        const rnd = () => { sd = (sd * 9301 + 49297) % 233280; return sd / 233280; };
        for (let i = 0; i < 6; i++) {
          let a = i * U.TAU / 6 + rnd() * 0.6, px = f.x, py = f.y;
          g.beginPath(); g.moveTo(px, py);
          for (let j = 0; j < 3; j++) { a += (rnd() - 0.5) * 0.8; const L = f.r / 3 * (0.6 + rnd() * 0.6); px += Math.cos(a) * L; py += Math.sin(a) * L * 0.5; g.lineTo(px, py); }
          g.stroke();
        }
        return true;
      }
    }
    return false;
  }

  // Шлейф снаряда (позиции хранятся на самом снаряде).
  function trail(g, p) {
    const tr = p._tr || (p._tr = []);
    tr.push(p.x, p.y);
    if (tr.length > 16) tr.splice(0, 2);
    if (tr.length < 4) return;
    g.save(); g.globalCompositeOperation = 'lighter';
    const n = tr.length / 2, w = p.kind === 'bow' || p.kind === 'arrow2' ? 1.4 : Math.max(2, p.r * 0.9);
    for (let i = 1; i < n; i++) {
      g.strokeStyle = rgba(p.color, (i / n) * 0.55); g.lineWidth = w * (i / n);
      g.beginPath(); g.moveTo(tr[(i - 1) * 2], tr[(i - 1) * 2 + 1]); g.lineTo(tr[i * 2], tr[i * 2 + 1]); g.stroke();
    }
    g.restore();
  }
  // Метаемое оружие летит, вращаясь (кинжалы) или остриём вперёд (копьё).
  function thrown(g, p, t) {
    const img = p.icon && SA.UIIcons.iconFor(p.icon);
    if (!img) return false;
    const a = Math.atan2(p.vy, p.vx), S = p.kind === 'javelin' ? 30 : 18;
    g.save(); g.translate(p.x, p.y);
    g.rotate(p.kind === 'javelin' ? a + Math.PI / 4 : (t - (p.born || 0)) * 22);
    g.imageSmoothingEnabled = true;
    g.drawImage(img, -S / 2, -S / 2, S, S);
    g.restore();
    return true;
  }

  return { spawn, draw, chargeAura, trail, thrown, rgba, emitEl, drawEP, projEmit, auraEmit, setEmitScale, EL };
})();
