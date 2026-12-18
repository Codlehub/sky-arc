// Отрисовка мира на canvas в два слоя: пол, стены и зоны — в низком разрешении на пиксельной сетке (целое число
// экранных пикселей на пиксель рисунка), а существа, декор, снаряды, эффекты и подписи — прямо на экранном холсте
// в полном разрешении: кадры персонажей запекаются ровно в экранный размер, поэтому они чёткие.
SA.Renderer = (function () {
  const U = SA.U, A = SA.Assets;

  function Renderer(canvas) {
    this.cv = canvas;
    this.screen = canvas.getContext('2d');
    this.lo = document.createElement('canvas');   // весь мир рисуется в низком разрешении на одной пиксельной сетке
    this.g = this.lo.getContext('2d');
    this.labels = [];
    this.cam = { x: 0, y: 0, zoom: 2, shake: 0 };
    this.fx = [];        // частицы и вспышки
    this.nums = [];      // всплывающие числа урона
    this.corpses = [];   // павшие враги: клип падения доигрывается
    this.atmo = [];      // частицы атмосферы этажа (экранные)
    this.time = 0;
    this.world = null;
    this.resize();
    window.addEventListener('resize', () => this.resize());
  }
  const P = Renderer.prototype;
  const PIXEL = 1;   // мировых единиц на пиксель низкого слоя: пиксель рисунка тайлов (2 ед.) = 2 пикселя слоя
  // Общий свет этажа: один оттенок ложится и на карту, и на персонажей.
  const GRADE = { 1: 'rgba(255,170,190,0.22)', 2: 'rgba(90,120,220,0.3)', 3: 'rgba(90,120,190,0.3)', 4: 'rgba(255,110,50,0.3)', 5: 'rgba(170,130,255,0.26)' };

  P.resize = function () {
    this.vw = window.innerWidth; this.vh = window.innerHeight;
    let dpr = Math.min(window.devicePixelRatio || 1, 2);
    // целое число экранных пикселей на пиксель мира — карта и персонажи получают одинаковый размер пикселя
    let pix = Math.max(1, Math.round(U.clamp(Math.min(this.vh / 520, this.vw / 680), 0.8, 3) * dpr * PIXEL));
    // предел размера холста (maxPx, задаёт main.js) и ступень качества (qStep): на пиксель мира — меньше пикселей холста,
    // холст мельче и растягивается браузером, а масштаб мира прежний. Без предела (тесты) — как раньше.
    if (this.maxPx) {
      const zoom = pix / (PIXEL * dpr);
      while (pix > 1 && this.vw * this.vh * (pix / (PIXEL * zoom)) ** 2 > this.maxPx) pix--;
      pix = Math.max(1, pix - (this.qStep || 0));
      dpr = pix / (PIXEL * zoom);
    }
    this.dpr = dpr; this.pix = pix;
    this.cv.width = Math.round(this.vw * dpr); this.cv.height = Math.round(this.vh * dpr);
    this.cv.style.width = this.vw + 'px'; this.cv.style.height = this.vh + 'px';
    this.lo.width = Math.ceil(this.cv.width / this.pix); this.lo.height = Math.ceil(this.cv.height / this.pix);
    this.cam.zoom = this.pix / (PIXEL * dpr);
    this.vignette = {}; this.blank = false;
  };
  // Медленное устройство: на пиксель мира на один пиксель холста меньше (холст мельче, масштаб мира прежний). false — ниже некуда.
  P.lowerQuality = function () {
    if (!this.maxPx || this.pix <= 1) return false;
    this.qStep = (this.qStep || 0) + 1;
    this.resize();
    return true;
  };
  // Затемнение по краям (red — красное при малом здоровье): рисуется один раз на маленький холст и растягивается.
  P.vignetteCanvas = function (red) {
    const k = red ? 'red' : 'dark';
    if (this.vignette[k]) return this.vignette[k];
    const W = 160, H = Math.max(40, Math.round(160 * this.vh / this.vw)), c = document.createElement('canvas');
    c.width = W; c.height = H;
    const g = c.getContext('2d'), v = g.createRadialGradient(W / 2, H / 2, H * (red ? 0.3 : 0.45), W / 2, H / 2, H * (red ? 0.8 : 0.95));
    v.addColorStop(0, red ? 'rgba(120,0,0,0)' : 'rgba(0,0,0,0)'); v.addColorStop(1, red ? 'rgba(170,0,0,0.5)' : 'rgba(0,0,0,0.35)');
    g.fillStyle = v; g.fillRect(0, 0, W, H);
    return (this.vignette[k] = c);
  };

  P.setWorld = function (w) {
    this.world = w;
    this.fx.length = 0; this.nums.length = 0; this.atmo.length = 0; this.corpses.length = 0;
    const L = w.level;
    // память: держим только атласы героев пати и боссов этой сцены, кэш кадров — заново
    const keep = new Set(w.heroes.map((h) => h.sprite));
    const bossIds = (L && L.boss ? [L.boss.id] : []).concat(w.dungeon && w.dungeon.bossIds ? w.dungeon.bossIds : []);
    for (const id of bossIds) if (w.D.bosses[id]) keep.add(w.D.bosses[id].sprite);
    for (const n of w.npcs || []) if (/^npc_/.test(n.sprite || '')) keep.add(n.sprite);   // жители хаба (ролик покоя)
    for (const s of SA.Anim.foeSprites(w)) keep.add(s);   // враги уровня
    if (w.pet) keep.add('pet_' + w.pet.def.file);
    A.releaseAnims(keep);
    SA.Anim.clearCache();
    if (w.nav.proc) {
      // процедурная карта: тайлы и декор рисуются кодом в палитре этажа (лобби — тёплый зал)
      const key = w.nav.proc.themeKey || (w.kind === 'hub' ? 'lobby' : (L ? L.floor : 1));   // город и земли «Пути героя» — своя тема
      this.mapImg = SA.Tiles.build(w.nav, key);
      if (L && GRADE[L.floor] && !w.nav.proc.themeKey) {
        // общий свет этажа — один раз в картинку карты, а не полноэкранным наложением каждый кадр
        const mg = this.mapImg.getContext('2d');
        mg.save(); mg.globalCompositeOperation = 'soft-light'; mg.fillStyle = GRADE[L.floor]; mg.fillRect(0, 0, this.mapImg.width, this.mapImg.height); mg.restore();
      }
      this.decor = SA.Tiles.decor(w.nav, key);
      this.theme = SA.Tiles.theme(key);
      this.fog = !!(w.nav.proc.theme && w.nav.proc.theme.fog);
    } else {
      this.mapImg = A.mapImage(w.nav.map, L ? L.tint : null);
      this.decor = []; this.theme = null; this.fog = false;
    }
    this.fxKind = L ? L.fx : w.nav.proc ? 'motes' : 'hub';
    this.cam.x = w.player.x; this.cam.y = w.player.y;
  };

  // экран ↔ мир
  P.toWorld = function (sx, sy) {
    const c = this.cam;
    return [(sx - this.vw / 2) / c.zoom + c.x, (sy - this.vh / 2) / c.zoom + c.y];
  };

  // ---------- события мира → эффекты ----------
  P.onEvent = function (ev) {
    switch (ev.type) {
      case 'dmg':
        if (this.world && this.world.profile.settings.showDamage === false && typeof ev.v === 'number') return;
        if (this.nums.length >= (this.fxLow ? 16 : 40)) this.nums.shift();   // в толпе — не больше 40 чисел (на «Экономии» 16): обводка текста дорогая
        this.nums.push({ x: ev.x + (Math.random() - 0.5) * 10, y: ev.y, v: ev.v, color: ev.color, crit: ev.crit, small: ev.small, t: 0, tag: ev.tag });
        break;
      case 'shake': this.cam.shake = Math.max(this.cam.shake, ev.power); break;
      case 'fx': this.spawnFx(ev); break;
    }
  };
  P.spawnFx = function (e) {
    if (e.kind === 'atk' || e.kind === 'hit' || e.kind === 'quake' || e.kind === 'shards' || e.kind === 'starfall') { SA.WeaponFX.spawn(this, e); return; }
    const add = (o) => this.fx.push(Object.assign({ t: 0 }, o));
    switch (e.kind) {
      case 'slash': add({ kind: 'slash', x: e.x, y: e.y, a: e.a, r: e.r, w: e.w, color: e.color, life: 0.18, big: e.big }); break;
      case 'slashBig': add({ kind: 'slash', x: e.x, y: e.y - 10, a: e.a, r: e.r, w: 2.4, color: '#ff8a7a', life: 0.25, big: true }); break;
      case 'thrust': add({ kind: 'thrust', x: e.x, y: e.y, a: e.a, len: e.len, life: 0.22 }); break;
      case 'nova': add({ kind: 'nova', x: e.x, y: e.y, r: e.r, color: e.color, life: e.small ? 0.25 : 0.45 }); break;
      case 'impact': add({ kind: 'nova', x: e.x, y: e.y, r: e.r || 40, color: '#ffb199', life: 0.3 }); this.burst(e.x, e.y, '#c9a27a', 8, 60); break;
      case 'roots': break;
      case 'portal': add({ kind: 'portal', x: e.x, y: e.y, life: e.big ? 1.4 : 0.9, big: e.big }); break;
      case 'death':
        this.burst(e.x, e.y, e.color, 18, 110); add({ kind: 'nova', x: e.x, y: e.y + 12, r: 34, color: e.color, life: 0.35 });
        if (e.src && !e.src.decoyOf && e.src.sprite && !this.fallDown(e.src) && !e.src.isBoss) this.shatter(e.src);
        break;
      case 'poof': this.burst(e.x, e.y, e.color || '#fff', 14, 70); break;
      case 'spark': this.burst(e.x, e.y, e.color, 5, 50); break;
      case 'sparkle': this.burst(e.x, e.y, e.color, 12, 60, true); break;
      case 'dust': this.burst(e.x, e.y, '#e8dcc0', 6, 40); break;
      case 'heal': this.burst(e.x, e.y, '#6dff8b', 14, 50, true); break;
      case 'bolt': add({ kind: 'bolt', x1: e.x1, y1: e.y1, x2: e.x2, y2: e.y2, life: 0.25 }); break;
      case 'trail': add({ kind: 'trail', x: e.x, y: e.y, a: e.a, len: e.len, color: e.color, life: 0.3 }); break;
      case 'charge': add({ kind: 'charge', x: e.x, y: e.y, color: e.color, life: e.t || 0.6 }); break;
      case 'lob': add({ kind: 'lob', x1: e.x1, y1: e.y1, x2: e.x2, y2: e.y2, color: e.color, life: e.t || 0.8 }); break;
    }
  };
  // Враг или босс с клипом падения: тело проигрывает клип, лежит и тает (рисуется в общей сортировке по Y).
  P.fallDown = function (e) {
    const a = SA.Anim.downClip(e);
    if (!a) return false;
    e.shattered = true;
    const n = Math.min(a.frames.length / a.fps, e.isBoss ? 2.4 : 1.15);   // в бою — быстрее ролика
    this.corpses.push({ kind: 'corpse', x: e.x, y: e.y, t: 0, dur: n, life: n + (e.isBoss ? 1.6 : 0.9), src: e });
    if (this.corpses.length > 24) this.corpses.shift();
    return true;
  };
  // Враг разлетается на куски своего рисунка: куски взлетают, падают на пол и гаснут.
  P.shatter = function (e) {
    const fr = SA.Assets.frame(e.sprite, e.dir || 'down', e.tint); if (!fr || !fr.img) return;
    e.shattered = true;
    const H = e.h || 40, W = H * fr.w / fr.h, img = fr.img, iw = img.naturalWidth || img.width, ih = img.naturalHeight || img.height;
    const n = e.elite ? 4 : 3, pv = fr.pivot || [0.5, 0.94], cy = e.y - H * 0.5;
    for (let j = 0; j < n; j++) for (let i = 0; i < n; i++) {
      const px = e.x - W * pv[0] + W * (i + 0.5) / n, py = e.y - H * pv[1] + H * (j + 0.5) / n;
      const a = Math.atan2(py - cy, px - e.x) + (Math.random() - 0.5) * 0.7, sp = 50 + Math.random() * 90;
      this.fx.push({ kind: 'frag', t: 0, life: 0.9 + Math.random() * 0.5, img, sx: iw * i / n, sy: ih * j / n, sw: iw / n, sh: ih / n, w: W / n, h: H / n,
        x: px, y: py, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp - 100, rot: 0, vr: (Math.random() - 0.5) * 12, floor: e.y - 2 + Math.random() * 8 });
    }
  };
  // Следы на полу: рисунок один раз на маленький холст (по виду и цвету), дальше — одним drawImage.
  const decalCache = {};
  function decalSprite(kind, color, seed) {
    const key = kind + color + seed;
    if (decalCache[key]) return decalCache[key];
    const c = document.createElement('canvas'); c.width = c.height = 32;
    const q = c.getContext('2d'), rnd = (i) => { const v = Math.sin(seed * 91.7 + i * 12.9898) * 43758.5453; return v - Math.floor(v); };
    if (kind === 'scorch') {
      const gr = q.createRadialGradient(16, 16, 1, 16, 16, 16); gr.addColorStop(0, 'rgba(20,12,8,0.9)'); gr.addColorStop(0.6, 'rgba(40,24,14,0.55)'); gr.addColorStop(1, 'rgba(40,24,14,0)');
      q.fillStyle = gr; q.fillRect(0, 0, 32, 32);
      q.fillStyle = 'rgba(255,140,40,0.35)'; for (let i = 0; i < 6; i++) q.fillRect(6 + rnd(i) * 20, 6 + rnd(i + 9) * 20, 1.5, 1.5);
    } else if (kind === 'debris') {
      for (let i = 0; i < 7; i++) { q.fillStyle = i % 3 ? color : 'rgba(255,255,255,0.25)'; q.save(); q.translate(6 + rnd(i) * 20, 8 + rnd(i + 5) * 16); q.rotate(rnd(i + 2) * 6); q.fillRect(-2.5, -1, 5, 2); q.restore(); }
    } else {   // пятно: капли вокруг большого пятна, края темнее
      const dark = 'rgba(0,0,0,0.25)';
      q.fillStyle = color; q.globalAlpha = 0.55;
      q.beginPath(); q.ellipse(16, 16, 9 + rnd(1) * 3, 7 + rnd(2) * 3, rnd(3) * 3, 0, Math.PI * 2); q.fill();
      for (let i = 0; i < 6; i++) { const a = rnd(i + 4) * 6.28, d = 9 + rnd(i + 8) * 6; q.beginPath(); q.arc(16 + Math.cos(a) * d, 16 + Math.sin(a) * d, 1 + rnd(i) * 2, 0, Math.PI * 2); q.fill(); }
      q.globalAlpha = 1; q.globalCompositeOperation = 'source-atop'; q.fillStyle = dark; q.beginPath(); q.ellipse(18, 18, 8, 6, 0, 0, Math.PI * 2); q.fill();
    }
    return (decalCache[key] = c);
  }
  P.drawDecals = function (g, w) {
    if (!w.decals.length) return;
    for (const d of w.decals) {
      if (!inView(this.view, d.x, d.y)) continue;
      const img = decalSprite(d.kind, d.color, d.seed), s = d.r / 12;
      g.save(); g.translate(d.x, d.y); g.scale(1, 0.62); g.rotate(d.rot);
      g.globalAlpha = d.kind === 'scorch' ? 0.85 : 0.75;
      g.drawImage(img, -16 * s, -16 * s, 32 * s, 32 * s);
      g.restore();
    }
  };
  // Ловушки: плита шипов (кончики перед выдвижением, шипы вверх), решётка струи (разогрев светится, огонь — частицами).
  // Поверхности тайлов (SA.Env): трава, огонь, пепел, лужа, лужа под током.
  P.drawSurfaces = function (g, w) {
    const S = w.surf; this.fireTiles = [];
    if (!S) return;
    const P = w.nav.proc, T = P.T, v = this.view, t = this.time, rain = w.weather === 'rain' || w.weather === 'storm';
    const x0 = Math.max(0, Math.floor(v.x0 / T)), x1 = Math.min(P.tw - 1, Math.floor(v.x1 / T)), y0 = Math.max(0, Math.floor(v.y0 / T)), y1 = Math.min(P.th - 1, Math.floor(v.y1 / T));
    const hash = (a, b) => { const s = Math.sin(a * 127.1 + b * 311.7) * 43758.5453; return s - Math.floor(s); };
    for (let ty = y0; ty <= y1; ty++) for (let tx = x0; tx <= x1; tx++) {
      const s = S[ty * P.tw + tx];
      if (!s) continue;
      const x = tx * T, y = ty * T, hv = hash(tx, ty);
      if (s === 1) {   // высокая трава: густые пучки стеблей колышутся на ветру
        g.fillStyle = 'rgba(52,96,40,0.35)'; g.fillRect(x + 1, y + 6, T - 2, T - 6);
        for (let k = 0; k < 4; k++) {
          const bx = x + 5 + ((hv * 97 + k * 0.27) % 1) * (T - 10), by = y + 12 + ((hv * 53 + k * 0.41) % 1) * (T - 14);
          for (let j = -2; j <= 2; j++) {
            const hgt = 9 + ((hv * 13 + k + j * 3) % 5), sw = Math.sin(t * 2.2 + bx * 0.12 + j) * 1.8 + j * 1.6;
            g.fillStyle = (j + k) % 3 === 0 ? '#8fd068' : (j + k) % 3 === 1 ? '#5fae48' : '#3f8a34';
            g.beginPath(); g.moveTo(bx + j * 2 - 1.6, by + 4); g.lineTo(bx + j * 2 + sw, by - hgt); g.lineTo(bx + j * 2 + 1.6, by + 4); g.fill();   // треугольник: в пиксельном слое как кривая, а в Unity — без трафарета
          }
        }
      } else if (s === 2) {   // огонь: языки пламени и свечение
        this.fireTiles.push([x + T / 2, y + T / 2]);
        g.fillStyle = 'rgba(40,20,10,0.45)'; g.fillRect(x + 2, y + 2, T - 4, T - 4);
        SA.Tiles.glow(g, x + T / 2, y + T / 2, T * 0.9, '255,140,40', 0.45 + Math.sin(t * 12 + hv * 9) * 0.1);
        for (let k = 0; k < 3; k++) {
          const fx = x + 6 + k * 10 + hv * 4, fh = 9 + Math.sin(t * 14 + k * 2 + hv * 7) * 4;
          g.fillStyle = '#ff6a1a'; g.beginPath(); g.moveTo(fx - 4, y + T - 6); g.quadraticCurveTo(fx, y + T - 6 - fh * 1.6, fx + 4, y + T - 6); g.fill();
          g.fillStyle = '#ffd23f'; g.beginPath(); g.moveTo(fx - 2, y + T - 6); g.quadraticCurveTo(fx, y + T - 6 - fh, fx + 2, y + T - 6); g.fill();
        }
        if (Math.random() < 0.05) this.fx.push({ kind: 'p', x: x + Math.random() * T, y: y + T * 0.4, vx: (Math.random() - 0.5) * 10, vy: -30 - Math.random() * 30, color: '#ffb13b', life: 0.7, t: 0, size: 1.4, glow: true });
      } else if (s === 3) {   // пепел
        g.fillStyle = 'rgba(30,26,24,0.5)'; g.fillRect(x + 3, y + 3, T - 6, T - 6);
        g.fillStyle = 'rgba(120,110,100,0.5)'; for (let k = 0; k < 4; k++) g.fillRect(x + 5 + ((hv * 61 + k * 5.1) % 1) * (T - 10), y + 5 + ((hv * 29 + k * 3.3) % 1) * (T - 10), 2, 2);
      } else {   // лужа (под током — светится и трещит)
        const shock = s === 5;
        g.fillStyle = shock ? 'rgba(120,220,255,0.55)' : 'rgba(70,140,220,0.42)';
        g.fillRect(x + 2, y + 3, T - 4, T - 6); g.fillRect(x + 4, y + 1, T - 8, T - 2);
        g.fillStyle = 'rgba(200,235,255,0.45)'; g.fillRect(x + 6, y + 6, 8, 2);
        if (rain && !shock) {
          const k = (t * 1.3 + hv) % 1;
          g.strokeStyle = 'rgba(220,240,255,' + (0.6 - k * 0.6) + ')'; g.lineWidth = 1;
          g.beginPath(); g.ellipse(x + 8 + hv * 16, y + 10 + hv * 12, 2 + k * 7, 1 + k * 3, 0, 0, U.TAU); g.stroke();
        }
        if (shock) {
          this.fireTiles.push([x + T / 2, y + T / 2]);
          SA.Tiles.glow(g, x + T / 2, y + T / 2, T * 0.8, '150,230,255', 0.5);
          g.strokeStyle = '#e8fbff'; g.lineWidth = 1.2; g.beginPath();
          let px = x + 2, py = y + T / 2;
          g.moveTo(px, py);
          for (let k = 1; k <= 5; k++) { px = x + 2 + k * (T - 4) / 5; py = y + T / 2 + (Math.random() - 0.5) * 12; g.lineTo(px, py); }
          g.stroke();
        }
      }
    }
  };
  P.drawTraps = function (g, w) {
    if (!w.traps || !w.traps.length) return;
    const T = w.nav.proc ? w.nav.proc.T : 32, h = T * 0.42, dt = this.frameDt || 1 / 60;
    for (const t of w.traps) {
      if (!inView(this.view, t.x, t.y)) continue;
      if (t.kind === 'spikes') {
        g.fillStyle = '#2a2a33'; g.fillRect(t.x - h, t.y - h, h * 2, h * 2);
        g.fillStyle = '#4a4a56'; g.fillRect(t.x - h + 1, t.y - h + 1, h * 2 - 2, h * 2 - 2);
        const up = t.state === 'up' ? 1 : t.state === 'rise' ? 0.35 : 0;
        for (const [ox, oy] of [[-0.5, -0.5], [0.5, -0.5], [-0.5, 0.5], [0.5, 0.5]]) {
          const sx = t.x + ox * h, sy = t.y + oy * h + 3;
          g.fillStyle = '#16161c'; g.fillRect(sx - 2.5, sy - 1, 5, 3);
          if (up) {
            const ht = 3 + up * 9;
            g.fillStyle = '#c8ccd8'; g.beginPath(); g.moveTo(sx - 3, sy); g.lineTo(sx, sy - ht); g.lineTo(sx + 3, sy); g.closePath(); g.fill();
            g.fillStyle = '#ffffff'; g.fillRect(sx - 0.5, sy - ht + 1, 1, ht * 0.5);
          }
        }
      } else if (t.kind === 'vent') {
        g.fillStyle = '#26262e'; g.fillRect(t.x - h, t.y - h, h * 2, h * 2);
        g.fillStyle = '#55555f'; for (let i = -1; i <= 1; i++) { if (t.dx) g.fillRect(t.x - h + 2, t.y + i * h * 0.6 - 1, h * 2 - 4, 2); else g.fillRect(t.x + i * h * 0.6 - 1, t.y - h + 2, 2, h * 2 - 4); }
        if (t.state === 'warm' || t.state === 'fire') SA.Tiles.glow(g, t.x, t.y, t.state === 'fire' ? 34 : 20 + Math.sin(this.time * 30) * 4, '255,120,40', t.state === 'fire' ? 0.8 : 0.5);
        if (t.state === 'fire') {
          for (let k = 0; k < 3; k++) SA.Tiles.glow(g, t.x + t.dx * T * (0.9 + k * 0.9), t.y + t.dy * T * (0.9 + k * 0.9), 26, '255,150,50', 0.45);
          if (this.fx.length < 380) for (let i = 0; i < 4; i++) {
            const s = 160 + Math.random() * 120, sp = (Math.random() - 0.5) * 0.5, a = Math.atan2(t.dy, t.dx) + sp;
            this.fx.push({ kind: 'p', x: t.x, y: t.y - 6, vx: Math.cos(a) * s, vy: Math.sin(a) * s - 20, color: Math.random() < 0.5 ? '#ffd23f' : '#ff6a1a', life: 0.42, t: 0, size: 3 + Math.random() * 3, glow: true, drag: 0.97, grav: -40 });
          }
        } else if (t.state === 'warm' && Math.random() < dt * 20) this.fx.push({ kind: 'p', x: t.x + (Math.random() - 0.5) * 10, y: t.y - 4, vx: 0, vy: -30, color: 'rgba(80,80,90,0.6)', life: 0.6, t: 0, size: 3, puff: true, drag: 0.95, grav: 0 });
      }
    }
  };
  // Тёмная комната: экран гаснет, светло только вокруг героев, факелов, жаровен, выстрелов героя и огня.
  // Темнота рисуется в холст вчетверо меньше экрана и растягивается — на телефоне это дёшево.
  let holeImg = null;
  const hole = () => {
    if (holeImg) return holeImg;
    holeImg = document.createElement('canvas'); holeImg.width = holeImg.height = 64;
    const q = holeImg.getContext('2d'), gr = q.createRadialGradient(32, 32, 2, 32, 32, 32);
    gr.addColorStop(0, 'rgba(255,255,255,1)'); gr.addColorStop(0.55, 'rgba(255,255,255,0.85)'); gr.addColorStop(1, 'rgba(255,255,255,0)');
    q.fillStyle = gr; q.fillRect(0, 0, 64, 64);
    return holeImg;
  };
  const LIGHTS = { brazier: 90, lantern: 70, stonelantern: 70, lamppost: 80, crystal: 60, candles: 50, cauldron: 60, mushtall: 45 };
  P.drawDarkness = function (out, w, camX, camY, dt) {
    this.darkA = (this.darkA || 0) + ((w.inDark ? 1 : 0) - (this.darkA || 0)) * Math.min(1, dt * 4);
    if (this.darkA < 0.02) return;
    const z = this.cam.zoom, q = 4, cw = Math.ceil(this.vw / q), ch = Math.ceil(this.vh / q);
    let c = this.darkCanvas;
    if (!c || c.width !== cw || c.height !== ch) { c = this.darkCanvas = document.createElement('canvas'); c.width = cw; c.height = ch; }
    const g = c.getContext('2d');
    g.globalCompositeOperation = 'source-over'; g.globalAlpha = 1; g.clearRect(0, 0, cw, ch);
    g.fillStyle = 'rgba(4,4,14,' + (0.93 * this.darkA) + ')'; g.fillRect(0, 0, cw, ch);
    g.globalCompositeOperation = 'destination-out';
    const img = hole(), flick = 1 + Math.sin(this.time * 9) * 0.04;
    const light = (x, y, R, a) => {
      const sx = ((x - camX) * z + this.vw / 2) / q, sy = ((y - camY) * z + this.vh / 2) / q, r = R * z / q;
      if (sx < -r || sy < -r || sx > cw + r || sy > ch + r) return;
      g.globalAlpha = a; g.drawImage(img, sx - r, sy - r, r * 2, r * 2);
    };
    for (const h of w.heroes) if (!h.down) light(h.x, h.y - 20, (h === w.player ? 150 : 95) * flick, 1);
    for (const d of this.decor) { const R = d.torch ? 75 : LIGHTS[d.type]; if (R) light(d.x, d.y - 24, R * flick, 0.9); }
    for (const p of w.projectiles) if (p.owner === 'player') light(p.x, p.y, 44, 0.7);
    for (const zz of w.hazards) if (zz.owner === 'player' && zz.shape && zz.shape.r) light(zz.shape.x, zz.shape.y, zz.shape.r * 1.4, 0.7);
    for (const t of w.traps || []) if (t.kind === 'vent' && t.state === 'fire') light(t.x + t.dx * 48, t.y + t.dy * 48, 90, 0.9);
    for (const [fx, fy] of this.fireTiles || []) light(fx, fy, 56 * flick, 0.75);   // горящая трава и лужи под током светят
    g.globalAlpha = 1; g.globalCompositeOperation = 'source-over';
    out.save(); out.setTransform(this.dpr, 0, 0, this.dpr, 0, 0); out.imageSmoothingEnabled = true;
    out.drawImage(c, 0, 0, this.vw, this.vh);
    out.restore();
  };
  // Туман данжа: неоткрытые клетки — пустота цвета края карты. Маска «клетка = пиксель» растягивается со сглаживанием —
  // край тумана мягкий. Перерисовывается, только когда туман изменился (dungeon.fogVer).
  P.drawDungeonFog = function (g, w) {
    // открытая часть проявляется за FOG_FADE с (пока идёт проявление — туман перерисовывается каждый кадр, и ещё раз после)
    const dg = w.dungeon, Pn = w.nav.proc, now = w.time || 0, anim = now < dg.fogEnd, FADE = SA.Dungeon.FOG_FADE;
    if (!this.fogCv || this.fogDg !== dg || this.fogVer !== dg.fogVer || anim || this.fogAnim) {
      const c = this.fogCv && this.fogDg === dg ? this.fogCv : document.createElement('canvas');
      if (c.width !== Pn.tw || c.height !== Pn.th) { c.width = Pn.tw; c.height = Pn.th; }
      const cg = c.getContext('2d'), img = cg.createImageData(Pn.tw, Pn.th), col = hexRgb((this.theme && this.theme.void) || '#07070f').split(',').map(Number);
      for (let i = 0; i < dg.fog.length; i++) {
        let a = 255;
        if (dg.fog[i]) { const k = 1 - (now - dg.fogAt[i]) / FADE; if (k <= 0) continue; a = Math.floor(255 * Math.min(1, k)); }
        img.data[i * 4] = col[0]; img.data[i * 4 + 1] = col[1]; img.data[i * 4 + 2] = col[2]; img.data[i * 4 + 3] = a;
      }
      cg.putImageData(img, 0, 0);
      this.fogCv = c; this.fogDg = dg; this.fogVer = dg.fogVer; this.fogAnim = anim;
    }
    g.save(); g.imageSmoothingEnabled = true;
    g.drawImage(this.fogCv, 0, 0, Pn.tw * Pn.T, Pn.th * Pn.T);
    g.restore();
  };
  // Точка внутри ещё не раскрытой тайной комнаты или прохода к ней.
  P.hiddenAt = function (w, x, y) {
    const P = w.nav.proc; if (!P || !P.secrets || !P.secrets.length) return false;
    for (const s of P.secrets) {
      if (w.revealed && w.revealed[s.room]) continue;
      const T = P.T, c = s.cover;
      if (x >= c[0] * T && x < (c[2] + 1) * T && y >= c[1] * T && y < (c[3] + 1) * T) return true;
    }
    return false;
  };
  // Грядка сада: земля с бороздами; росток → куст → бутоны → созревшее растение со светом; закрытая — доска с замком.
  P.drawPlot = function (g, e, w) {
    const s = SA.Profile.plotState(w.profile, e.plot, Date.now()), x = e.x, y = e.y - 6, t = this.time;
    const bed = s.locked ? 'bed_locked' : s.seed ? (s.ripe ? 'bed_ripe' : s.k > 0.5 ? 'bed_grow' : 'bed_sprout') : 'bed';
    if (SA.Tiles.drawObj(g, bed, x, y + 16)) {
      if (s.locked) { this.label(g, s.price + ' ◉', x, y - 18, '#c9b38a'); return; }
      if (s.seed) {
        const def = this.world.D.seeds[s.seed];
        if (s.ripe) {
          SA.Tiles.glow(g, x, y - 4, 26 + Math.sin(t * 4) * 3, '255,230,140', 0.5);
          if (Math.random() < 0.1) this.fx.push({ kind: 'p', x: x + (Math.random() - 0.5) * 24, y: y - 10, vx: 0, vy: -20, color: '#fff3b0', life: 0.8, t: 0, size: 1.6, glow: true });
        }
        g.save();
        for (let i = 0; i < 3; i++) { const q = (t * 0.5 + i / 3 + e.plot * 0.17) % 1; g.globalAlpha = 1 - q; g.fillStyle = def.color; g.fillRect(x - 10 + i * 9, y - q * 14, 2, 2); }   // искры цвета растения
        g.restore();
        if (s.watered && !s.ripe) { g.fillStyle = 'rgba(90,170,255,0.35)'; g.fillRect(x - 13, y + 8, 26, 3); }
      }
      this.plotLabel(g, s, x, y); return;
    }
    g.save();
    g.fillStyle = 'rgba(0,0,0,0.3)'; g.fillRect(x - 15, y - 9, 32, 21);
    g.fillStyle = s.locked ? '#5a4632' : '#5a3a22'; g.fillRect(x - 16, y - 10, 32, 20);
    g.fillStyle = s.locked ? '#7a6248' : '#7a5232'; g.fillRect(x - 16, y - 10, 32, 3);
    if (s.locked) {
      g.fillStyle = '#8a7258'; for (let i = -12; i <= 12; i += 8) g.fillRect(x + i - 3, y - 7, 6, 16);
      g.font = '14px "Segoe UI Emoji", sans-serif'; g.textAlign = 'center'; g.fillText('🔒', x, y + 5);
      g.restore(); this.label(g, s.price + ' ◉', x, y - 16, '#c9b38a'); return;
    }
    g.fillStyle = '#3e2614'; for (let i = -11; i <= 11; i += 7) g.fillRect(x + i - 1, y - 6, 2, 14);   // борозды
    if (s.seed) {
      const def = this.world.D.seeds[s.seed], col = def.color, k = s.ripe ? 1 : s.k, sway = Math.sin(t * 2 + e.plot) * 1.2;
      const hgt = 4 + k * 16;
      for (const dx of [-8, 0, 8]) {
        g.strokeStyle = '#3c8a2a'; g.lineWidth = 2; g.beginPath(); g.moveTo(x + dx, y + 4); g.quadraticCurveTo(x + dx + sway, y + 4 - hgt * 0.6, x + dx + sway * 1.5, y + 4 - hgt); g.stroke();
        if (k > 0.33) { g.fillStyle = '#5ab83a'; g.beginPath(); g.ellipse(x + dx - 3 + sway, y + 4 - hgt * 0.55, 3.5, 1.8, -0.6, 0, U.TAU); g.ellipse(x + dx + 3 + sway, y + 4 - hgt * 0.7, 3.5, 1.8, 0.6, 0, U.TAU); g.fill(); }
        if (k > 0.66) { g.fillStyle = s.ripe ? col : '#c8e8a0'; g.beginPath(); g.arc(x + dx + sway * 1.5, y + 3 - hgt, s.ripe ? 3.5 : 2.2, 0, U.TAU); g.fill(); }
      }
      if (s.ripe) {
        SA.Tiles.glow(g, x, y - 12, 26 + Math.sin(t * 4) * 3, '255,230,140', 0.5);
        if (Math.random() < 0.1) this.fx.push({ kind: 'p', x: x + (Math.random() - 0.5) * 24, y: y - 16, vx: 0, vy: -20, color: '#fff3b0', life: 0.8, t: 0, size: 1.6, glow: true });
      }
      if (s.watered && !s.ripe) { g.fillStyle = 'rgba(90,170,255,0.35)'; g.fillRect(x - 16, y + 6, 32, 3); }
    }
    g.restore();
    this.plotLabel(g, s, x, y);
  };
  P.plotLabel = function (g, s, x, y) {
    const left = s.left || 0, mm = Math.floor(left / 60000), ss = Math.floor((left % 60000) / 1000);
    const txt = s.empty ? SA.T('Пусто') : s.ripe ? SA.T('Созрело!') : (mm >= 60 ? Math.floor(mm / 60) + ':' + String(mm % 60).padStart(2, '0') : mm + ':' + String(ss).padStart(2, '0'));
    this.label(g, txt, x, y - 26, s.ripe ? '#ffd23f' : s.empty ? '#9aa4b2' : '#bfe8a0');
  };
  P.burst = function (x, y, color, n, speed, up) {
    for (let i = 0; i < n; i++) {
      const a = Math.random() * U.TAU, s = speed * (0.3 + Math.random() * 0.7);
      this.fx.push({ kind: 'p', x, y, vx: Math.cos(a) * s, vy: Math.sin(a) * s - (up ? 40 : 0), color, life: 0.4 + Math.random() * 0.4, t: 0, size: 1.5 + Math.random() * 2 });
    }
  };

  // ---------- кадр ----------
  P.render = function (dt) {
    this.frameDt = dt;
    const w = this.world, g = this.g, c = this.cam, out = this.screen;
    this.time += dt;
    // нет мира (заставка) — экран один раз заливается и больше не перерисовывается
    if (!w) { if (!this.blank) { out.setTransform(1, 0, 0, 1, 0, 0); out.fillStyle = '#0b0d14'; out.fillRect(0, 0, this.cv.width, this.cv.height); this.blank = true; } return; }
    this.blank = false;
    g.setTransform(1, 0, 0, 1, 0, 0);
    g.fillStyle = '#0b0d14';
    g.fillRect(0, 0, this.lo.width, this.lo.height);
    // камера с мягким следованием, в пределах карты
    const p = w.player;
    c.x += (p.x - c.x) * Math.min(1, dt * 8);
    c.y += (p.y - 10 - c.y) * Math.min(1, dt * 8);
    const halfW = this.vw / 2 / c.zoom, halfH = this.vh / 2 / c.zoom;
    const mw = w.nav.pxW, mh = w.nav.pxH;
    c.x = mw > halfW * 2 ? U.clamp(c.x, halfW, mw - halfW) : mw / 2;
    c.y = mh > halfH * 2 ? U.clamp(c.y, halfH, mh - halfH) : mh / 2;
    c.shake = this.shakeOn === false ? 0 : Math.max(0, c.shake - dt * 20);   // тряску можно выключить в настройках
    const sx = (Math.random() - 0.5) * c.shake, sy = (Math.random() - 0.5) * c.shake;
    // камера привязана к сетке пикселей, иначе при движении карта «дрожит»
    const camX = Math.round((c.x + sx) / PIXEL) * PIXEL, camY = Math.round((c.y + sy) / PIXEL) * PIXEL;
    const z = c.zoom * this.dpr / this.pix;
    const tx = Math.round((this.vw / 2 - camX * c.zoom) * this.dpr / this.pix), ty = Math.round((this.vh / 2 - camY * c.zoom) * this.dpr / this.pix);
    g.setTransform(z, 0, 0, z, tx, ty);
    this.view = { x0: c.x - halfW - 40, y0: c.y - halfH - 40, x1: c.x + halfW + 40, y1: c.y + halfH + 120 };

    // 1) низкий слой: карта, плоский и настенный декор, комнаты, зоны, плитки арены
    g.imageSmoothingEnabled = false;
    if (this.mapImg) g.drawImage(this.mapImg, 0, 0, w.nav.pxW, w.nav.pxH);
    if (!w.nav.proc && w.nav.map === 'hub') this.drawTownFx(g, w.nav);
    if (w.nav.debug) this.drawNavDebug(g, w.nav);
    for (const d of this.decor) if ((d.flat || d.wall) && inView(this.view, d.x, d.y)) SA.Tiles.drawDecor(g, d, this.time);
    this.drawDecals(g, w);
    this.drawSurfaces(g, w);
    this.drawTraps(g, w);
    // нераскрытые тайные комнаты и проходы к ним — пустота, как за краем карты
    if (w.nav.proc && w.nav.proc.secrets) for (const s of w.nav.proc.secrets) {
      if (w.revealed && w.revealed[s.room]) continue;
      const T = w.nav.proc.T, c = s.cover;
      g.fillStyle = (this.theme && this.theme.void) || '#07070f';
      g.fillRect(c[0] * T, c[1] * T, (c[2] - c[0] + 1) * T, (c[3] - c[1] + 1) * T);
    }
    this.drawRooms(g, w);
    this.drawHazards(g, w);
    if (w.arena) SA.RenderExtras.drawArenaFloor(g, w, this.time, this);   // плитки механизмов арены — под существами
    if (w.dungeon && w.dungeon.fog) this.drawDungeonFog(g, w);
    out.setTransform(1, 0, 0, 1, 0, 0);
    out.imageSmoothingEnabled = false;
    out.drawImage(this.lo, 0, 0, this.lo.width * this.pix, this.lo.height * this.pix);

    // 2) экранный слой в полном разрешении: целое число пикселей экрана на мировую единицу
    const zs = c.zoom * this.dpr;
    this.entScale = zs;
    const wt = () => out.setTransform(zs, 0, 0, zs, tx * this.pix, ty * this.pix);
    wt();
    this.drawLoot(out, w);
    this.drawEntities(out, w);
    this.drawQuestGuide(out, w);
    this.drawProjectiles(out, w);
    this.drawFx(out, dt);
    this.drawDarkness(out, w, camX, camY, dt);

    // 3) атмосфера — в экранных координатах
    out.setTransform(this.dpr, 0, 0, this.dpr, 0, 0);
    if (this.weatherOn !== false) this.drawAtmosphere(out, dt);   // погоду и частицы можно выключить в настройках
    if (this.fog) this.drawFog(out);
    if (this.weatherOn !== false) SA.RenderExtras.drawWeather(out, w, this.vw, this.vh, this.time, c.zoom, [(p.x - camX) * c.zoom + this.vw / 2, (p.y - 20 - camY) * c.zoom + this.vh / 2]);
    SA.RenderExtras.drawSeason(out, w, this.vw, this.vh, this.time);
    out.imageSmoothingEnabled = true;
    out.drawImage(this.vignetteCanvas(), 0, 0, this.vw, this.vh);
    if (p.hurt > 0) { out.fillStyle = 'rgba(255,40,40,' + (p.hurt * 0.6) + ')'; out.fillRect(0, 0, this.vw, this.vh); }
    if (p.hp > 0 && p.hp < p.maxHp * 0.25 && w.kind === 'dungeon') {
      out.save(); out.globalAlpha = 0.55 + Math.sin(this.time * 6) * 0.3;
      out.drawImage(this.vignetteCanvas(true), 0, 0, this.vw, this.vh); out.restore();
    }
    // 4) подписи и числа — поверх, крупным шрифтом в пикселях экрана
    wt();
    for (const l of this.labels) this.drawLabel(out, l);
    this.labels.length = 0;
    this.drawNums(out, dt);
    this.drawGoalEdge(out, camX, camY);
    this.drawAim(out, w, camX, camY);
    out.setTransform(1, 0, 0, 1, 0, 0);
  };
  // Размер текста в мировых единицах, чтобы на экране было px пикселей CSS (с учётом настройки «Размер текста»).
  P.fontPx = function (px) {
    const fs = (this.world && this.world.profile.settings.textScale) || 1.15;   // по умолчанию — «L»
    return px * fs / this.cam.zoom;
  };

  const inView = (v, x, y) => x > v.x0 && x < v.x1 && y > v.y0 && y < v.y1;
  const hexRgb = (h) => { if (!h || h[0] !== '#' || h.length < 7) return '255,255,255'; const n = parseInt(h.slice(1, 7), 16); return ((n >> 16) & 255) + ',' + ((n >> 8) & 255) + ',' + (n & 255); };

  // Город: вода, фонтан, листва, дым — листы кадров поверх карты (sprites.json → townFx, нарезка tools/cut_town24.py).
  P.drawTownFx = function (g, nav) {
    const list = SA.DATA.townFx || [], v = this.view, t = this.time;
    g.imageSmoothingEnabled = true;
    // ветер: слой листвы и травы выводится клетками со сдвигом вбок — соседние клетки почти в одной фазе, швов не видно
    const fol = A.get('assets/town/foliage.webp');
    if (!fol) A.loadImage('assets/town/foliage.webp');
    else {
      const CW = 120, CH = 10, kx = (fol.naturalWidth || fol.width) / nav.pxW, ky = (fol.naturalHeight || fol.height) / nav.pxH;
      const i0 = Math.max(0, Math.floor(v.x0 / CW)), i1 = Math.min(Math.ceil(nav.pxW / CW) - 1, Math.floor(v.x1 / CW));
      const j0 = Math.max(0, Math.floor(v.y0 / CH)), j1 = Math.min(Math.ceil(nav.pxH / CH) - 1, Math.floor(v.y1 / CH));
      for (let j = j0; j <= j1; j++) for (let i = i0; i <= i1; i++) {
        const x = i * CW, y = j * CH, W = Math.min(CW, nav.pxW - x), H = Math.min(CH, nav.pxH - y);
        const dx = Math.sin(t * 1.5 - i * 0.35 - j * 0.16) * 1.1 + Math.sin(t * 2.7 + j * 0.31) * 0.5;
        g.drawImage(fol, x * kx, y * ky, W * kx, H * ky, x + dx, y, W, H);
      }
    }
    for (const f of list) {
      const x = f.x * nav.pxW, y = f.y * nav.pxH, W = f.w * nav.pxW, H = f.h * nav.pxH;
      if (x > v.x1 || x + W < v.x0 || y > v.y1 || y + H < v.y0) continue;
      const img = A.get(f.src);
      if (!img) { A.loadImage(f.src); continue; }
      const i = Math.floor(this.time * f.fps) % f.n, cx = i % f.cols, cy = Math.floor(i / f.cols);
      g.drawImage(img, cx * (f.fw + 2) + 1, cy * (f.fh + 2) + 1, f.fw, f.fh, x, y, W, H);
    }
    g.imageSmoothingEnabled = false;
  };
  P.drawNavDebug = function (g, nav) {
    g.save(); g.globalAlpha = 0.35;
    for (let y = 0; y < nav.h; y++) for (let x = 0; x < nav.w; x++) {
      const i = y * nav.w + x;
      if (!nav.walk[i]) { g.fillStyle = '#000'; g.fillRect(x * nav.cell, y * nav.cell, nav.cell, nav.cell); }
      else if (nav.clr[i] < SA.World.PLAYER_R) { g.fillStyle = '#ffcc00'; g.fillRect(x * nav.cell, y * nav.cell, nav.cell, nav.cell); }
    }
    g.restore();
  };

  // Пол комнаты как полупрозрачная заливка (кэш-холст на сетке маски).
  P.roomCanvas = function (nav, r, rgb) {
    const key = '_cv' + rgb.join();
    if (r[key]) return r[key];
    const c = document.createElement('canvas'); c.width = nav.w; c.height = nav.h;
    const g = c.getContext('2d'), img = g.createImageData(nav.w, nav.h);
    for (const i of r.reg.cells) { img.data[i * 4] = rgb[0]; img.data[i * 4 + 1] = rgb[1]; img.data[i * 4 + 2] = rgb[2]; img.data[i * 4 + 3] = 255; }
    g.putImageData(img, 0, 0);
    return (r[key] = c);
  };
  // Двери комнаты: решётка-ворота на каждой клетке прохода наружу.
  // Ворота-решётка на проёме: цельная створка вдоль двери со столбами по краям (коллизия — по клеткам двери).
  P.drawDoors = function (g, nav, r, t, boss, sealed) {
    const cs = nav.cell, glow = boss ? '#ff5a5a' : '#7fdcff';
    for (const d of r.reg.doors) {
      let x0 = Infinity, x1 = -Infinity, y0 = Infinity, y1 = -Infinity;
      for (const i of d.cells) {
        const x = (i % nav.w) * cs, y = ((i / nav.w) | 0) * cs;
        x0 = Math.min(x0, x); x1 = Math.max(x1, x + cs); y0 = Math.min(y0, y); y1 = Math.max(y1, y + cs);
      }
      const horiz = (x1 - x0) >= (y1 - y0);
      g.save();
      if (horiz) {
        // проём «поперёк экрана»: решётка стоит, высота 34 px
        const yb = (y0 + y1) / 2 + cs / 2, H = 34;
        g.fillStyle = 'rgba(0,0,0,0.35)'; g.fillRect(x0 - 4, yb - 2, x1 - x0 + 8, 6);
        g.fillStyle = 'rgba(40,44,54,0.92)'; g.fillRect(x0, yb - H, x1 - x0, H);
        g.fillStyle = '#9aa2b5';
        for (let x = x0 + 3; x < x1 - 1; x += 7) g.fillRect(x, yb - H, 2.5, H);         // прутья
        g.fillRect(x0, yb - H, x1 - x0, 3); g.fillRect(x0, yb - H * 0.45, x1 - x0, 2);   // перекладины
        g.fillStyle = '#c9a441';
        for (let x = x0 + 3; x < x1 - 1; x += 7) g.fillRect(x - 0.5, yb - H - 3, 3.5, 3); // наконечники
        g.fillStyle = '#5b6070'; g.fillRect(x0 - 6, yb - H - 6, 7, H + 8); g.fillRect(x1 - 1, yb - H - 6, 7, H + 8); // столбы
        g.globalAlpha = 0.45 + Math.sin(t * 5) * 0.2; g.shadowColor = glow; g.shadowBlur = 14;
        g.strokeStyle = glow; g.lineWidth = 2; g.strokeRect(x0, yb - H, x1 - x0, H);
      } else {
        // проём «вдоль экрана»: решётка видна сбоку — узкая стенка с прутьями
        const xm = (x0 + x1) / 2, Wd = 12, H = 30;
        g.fillStyle = 'rgba(0,0,0,0.35)'; g.fillRect(xm - Wd / 2 - 2, y0, Wd + 4, y1 - y0 + 4);
        g.fillStyle = 'rgba(40,44,54,0.92)'; g.fillRect(xm - Wd / 2, y0 - H + cs, Wd, y1 - y0 + H - cs);
        g.fillStyle = '#9aa2b5';
        for (let y = y0 - H + cs + 3; y < y1; y += 6) g.fillRect(xm - Wd / 2, y, Wd, 2);  // перекладины
        g.fillRect(xm - 1.5, y0 - H + cs, 3, y1 - y0 + H - cs);
        g.fillStyle = '#5b6070'; g.fillRect(xm - Wd / 2 - 2, y0 - H + cs - 8, Wd + 4, 8); g.fillRect(xm - Wd / 2 - 2, y1 - 2, Wd + 4, 6); // столбы
        g.globalAlpha = 0.45 + Math.sin(t * 5) * 0.2; g.shadowColor = glow; g.shadowBlur = 14;
        g.strokeStyle = glow; g.lineWidth = 2; g.strokeRect(xm - Wd / 2, y0 - H + cs, Wd, y1 - y0 + H - cs);
      }
      g.restore();
      if (sealed) this.drawSeal(g, (x0 + x1) / 2, horiz ? (y0 + y1) / 2 - 14 : (y0 + y1) / 2 - 8, t);
    }
  };
  // Печать арены босса: висячий замок с красной руной.
  P.drawSeal = function (g, x, y, t) {
    g.save(); g.translate(x, y + Math.sin(t * 3) * 1.5);
    g.globalCompositeOperation = 'lighter';
    const grd = g.createRadialGradient(0, 0, 2, 0, 0, 26);
    grd.addColorStop(0, 'rgba(255,60,60,' + (0.5 + Math.sin(t * 4) * 0.15) + ')'); grd.addColorStop(1, 'rgba(255,60,60,0)');
    g.fillStyle = grd; g.beginPath(); g.arc(0, 0, 26, 0, U.TAU); g.fill();
    g.globalCompositeOperation = 'source-over';
    g.strokeStyle = '#c9c9d6'; g.lineWidth = 3; g.beginPath(); g.arc(0, -6, 6, Math.PI, 0); g.stroke();
    g.fillStyle = '#c9a441'; g.fillRect(-9, -6, 18, 14); g.fillStyle = '#8a6a1a'; g.fillRect(-9, 6, 18, 2);
    g.fillStyle = '#ff3b3b'; g.fillRect(-2, -3, 4, 4); g.fillRect(-1, 1, 2, 4);
    g.restore();
  };
  // Комнаты: активная — подсветка всего пола и закрытые двери; следующая по очереди — мягкое мерцание и номер.
  P.drawRooms = function (g, w) {
    if (!w.dungeon) return;
    const t = this.time, nav = w.nav;
    for (const r of w.dungeon.all) {
      if (r.cleared && !r.active) continue;
      g.save();
      g.imageSmoothingEnabled = false;
      if (r.active) {
        g.globalAlpha = 0.1 + Math.sin(t * 3) * 0.03;
        g.drawImage(this.roomCanvas(nav, r, r.boss ? [255, 80, 80] : [120, 220, 255]), 0, 0, nav.w * nav.cell, nav.h * nav.cell);
        g.globalAlpha = 1;
        this.drawDoors(g, nav, r, t, r.boss);
      }
      g.restore();
    }
    // арена запечатана, пока не зачищены комнаты
    const dg = w.dungeon;
    if (dg.seal && dg.sealed() && !dg.bossRoom.active) this.drawDoors(g, nav, dg.bossRoom, t, true, true);
  };

  P.drawHazards = function (g, w) {
    for (const h of w.hazards) {
      const s = h.shape;
      const pending = h.t > 0;
      // сигналы атак врагов и боссов не показываются: видно только сам удар и следы на земле
      // (когда ударит, говорит замах на теле врага — SA.Anim по полям windT / windD; куда и чем — не говорит ничто)
      if (pending && h.owner === 'enemy') continue;
      const prog = pending && h.t0 ? 1 - h.t / h.t0 : 1;
      const col = h.color === 'purple' ? [170, 90, 255] : h.color === 'pink' ? [255, 140, 210] : h.color === 'green' ? [120, 220, 70] : h.color === 'fire' ? [255, 130, 40] : h.color === 'blue' ? [80, 170, 255] : [255, 60, 60];
      const rgba = (a) => 'rgba(' + col[0] + ',' + col[1] + ',' + col[2] + ',' + a + ')';
      g.save();
      if (h.vortex && !pending) {   // воронка: круг и три закрученных рукава
        g.fillStyle = rgba(0.22); g.beginPath(); g.arc(s.x, s.y, s.r, 0, U.TAU); g.fill();
        g.strokeStyle = rgba(0.8); g.lineWidth = 2.5; g.lineCap = 'round';
        for (let k = 0; k < 3; k++) {
          g.beginPath();
          for (let i = 0; i <= 18; i++) { const f = i / 18, an = -this.time * 4 + k * U.TAU / 3 + f * 3.2, rr = s.r * (1 - f * 0.9); const px = s.x + Math.cos(an) * rr, py = s.y + Math.sin(an) * rr * 0.6; if (i) g.lineTo(px, py); else g.moveTo(px, py); }
          g.stroke();
        }
        g.restore(); continue;
      }
      if (h.beam && !pending) {
        g.translate(s.x, s.y); g.rotate(s.a);
        g.fillStyle = rgba(0.25); g.fillRect(0, -s.w / 2 - 4, s.len, s.w + 8);
        const grd = g.createLinearGradient(0, -s.w / 2, 0, s.w / 2);
        grd.addColorStop(0, 'rgba(255,255,255,0)'); grd.addColorStop(0.5, 'rgba(255,240,255,0.95)'); grd.addColorStop(1, 'rgba(255,255,255,0)');
        g.fillStyle = grd; g.fillRect(0, -s.w / 2, s.len, s.w);
        g.restore(); continue;
      }
      if (h.wave && !pending) {
        g.strokeStyle = rgba(0.85); g.lineWidth = s.r2 - s.r1; g.shadowColor = rgba(1); g.shadowBlur = 10;
        g.beginPath(); g.arc(s.x, s.y, (s.r1 + s.r2) / 2, 0, U.TAU); g.stroke();
        g.restore(); continue;
      }
      if (!pending && !h.persist) {
        // вспышка в момент удара (форма зоны), 0.15 с
        if (h.owner === 'enemy' && h.dmg && h.active > 0) {
          const k = Math.max(0, h.active / 0.15);
          g.globalAlpha = Math.min(1, k) * 0.55; g.fillStyle = '#fff1e0';
          this.pathShape(g, s, 1); g.fill();
        }
        g.restore(); continue;
      }
      const fillA = h.persist && !pending ? 0.28 + Math.sin(this.time * 8) * 0.06 : 0.12;
      g.fillStyle = rgba(fillA); g.strokeStyle = rgba(0.85); g.lineWidth = 1.5;
      this.pathShape(g, s, 1); g.fill(); g.stroke();
      if (pending) { g.fillStyle = rgba(0.3); this.pathShape(g, s, prog); g.fill(); }
      g.restore();
    }
  };
  // Контур фигуры; k<1 — «заполнение» сигнала (растущая внутренняя часть).
  P.pathShape = function (g, s, k) {
    g.beginPath();
    switch (s.kind) {
      case 'circle': g.arc(s.x, s.y, Math.max(0.1, s.r * k), 0, U.TAU); break;
      case 'ring': {
        const r2 = s.r1 + (s.r2 - s.r1) * k;
        if (s.gapW) { g.arc(s.x, s.y, r2, s.gapA + s.gapW / 2, s.gapA - s.gapW / 2 + U.TAU); g.arc(s.x, s.y, s.r1, s.gapA - s.gapW / 2 + U.TAU, s.gapA + s.gapW / 2, true); }
        else { g.arc(s.x, s.y, r2, 0, U.TAU); g.arc(s.x, s.y, s.r1, 0, U.TAU, true); }
        break;
      }
      case 'cone': case 'arc':
        g.moveTo(s.x, s.y); g.arc(s.x, s.y, s.r * k, s.a - s.w / 2, s.a + s.w / 2); g.closePath(); break;
      case 'line': {
        const ca = Math.cos(s.a), sa = Math.sin(s.a), hw = s.w / 2, L = s.len * k;
        g.moveTo(s.x - sa * hw, s.y + ca * hw); g.lineTo(s.x + ca * L - sa * hw, s.y + sa * L + ca * hw);
        g.lineTo(s.x + ca * L + sa * hw, s.y + sa * L - ca * hw); g.lineTo(s.x + sa * hw, s.y - ca * hw); g.closePath();
        break;
      }
    }
  };

  P.drawLoot = function (g, w) {
    for (const l of w.loot) {
      let x = l.x, y = l.y, hop = 0;
      if (l.t < l.pop) { const k = l.t / l.pop; x = U.lerp(l.x0, l.tx, k); y = U.lerp(l.y0, l.ty, k); hop = Math.sin(k * Math.PI) * 16; }
      else hop = Math.sin(this.time * 4 + l.age) * 1.5 + 2;
      g.fillStyle = 'rgba(0,0,0,0.3)';
      g.beginPath(); g.ellipse(x, y + 1, 4, 2, 0, 0, U.TAU); g.fill();
      if (l.kind === 'orb_e' || l.kind === 'orb_h') {   // сферы энергии и здоровья: светятся и пульсируют
        const e = l.kind === 'orb_e', yy = y - hop - 5, q = 1 + Math.sin(this.time * 8 + l.age * 3) * 0.12;
        SA.Tiles.glow(g, x, yy, 12, e ? '90,200,255' : '255,90,110', 0.55);
        g.fillStyle = e ? '#5ac8ff' : '#ff5a6e'; g.beginPath(); g.arc(x, yy, (e ? 3.2 : 3.8) * q, 0, U.TAU); g.fill();
        g.fillStyle = '#ffffff'; g.fillRect(x - 1.4, yy - 1.8, 1.6, 1.6);
        if (!e) { g.fillStyle = '#ffffff'; g.fillRect(x - 0.6, yy - 2, 1.2, 4); g.fillRect(x - 2, yy - 0.6, 4, 1.2); }
      } else if (l.kind === 'fest') {   // жетон праздника: фонарик, снежинка, цветок или солнышко
        const S = this.world.season, fx = S ? S.def.fx : 'leaves', yy = y - hop - 6;
        SA.Tiles.glow(g, x, yy, 13, S ? hexRgb(S.def.color) : '255,177,59', 0.55);
        if (fx === 'leaves') { g.fillStyle = '#e04a2a'; g.fillRect(x - 3, yy - 4, 6, 7); g.fillStyle = '#ffd07a'; g.fillRect(x - 1, yy - 2, 2, 3); g.fillStyle = '#3a2414'; g.fillRect(x - 2, yy - 5, 4, 1); g.fillRect(x - 2, yy + 3, 4, 1); }
        else if (fx === 'snow') { g.strokeStyle = '#ffffff'; g.lineWidth = 1.3; g.beginPath(); for (let k = 0; k < 3; k++) { const a = k * Math.PI / 3 + this.time; g.moveTo(x - Math.cos(a) * 4.5, yy - Math.sin(a) * 4.5); g.lineTo(x + Math.cos(a) * 4.5, yy + Math.sin(a) * 4.5); } g.stroke(); }
        else if (fx === 'petals') { g.fillStyle = '#ff9ccb'; for (let k = 0; k < 5; k++) { const a = k * U.TAU / 5 + this.time * 0.8; g.beginPath(); g.arc(x + Math.cos(a) * 2.6, yy + Math.sin(a) * 2.6, 2, 0, U.TAU); g.fill(); } g.fillStyle = '#ffe07a'; g.fillRect(x - 1, yy - 1, 2, 2); }
        else { g.fillStyle = '#ffd23f'; g.beginPath(); g.arc(x, yy, 3, 0, U.TAU); g.fill(); g.strokeStyle = '#ffb13b'; g.lineWidth = 1; g.beginPath(); for (let k = 0; k < 4; k++) { const a = k * Math.PI / 4 + this.time; g.moveTo(x + Math.cos(a) * 4, yy + Math.sin(a) * 4); g.lineTo(x + Math.cos(a) * 6, yy + Math.sin(a) * 6); g.moveTo(x - Math.cos(a) * 4, yy - Math.sin(a) * 4); g.lineTo(x - Math.cos(a) * 6, yy - Math.sin(a) * 6); } g.stroke(); }
      } else if (l.kind === 'coin') {
        if (!SA.Tiles.drawObj(g, 'coin', x, y - hop + 2)) {
          g.fillStyle = '#ffd23f'; g.strokeStyle = '#a8740d'; g.lineWidth = 1;
          g.beginPath(); g.arc(x, y - hop - 3, 3.2, 0, U.TAU); g.fill(); g.stroke();
        }
      } else {
        const kind = SA.Profile.itemKind(l.id);
        const def = SA.Profile.itemDef(l.id) || {};
        const col = kind === 'weapon' || kind === 'armor' ? this.world.D.rarity[def.rarity].color : def.color || '#ff7aa8';
        g.save();
        SA.Tiles.glow(g, x, y - hop - 8, kind === 'weapon' ? 20 : 12, col === '#c9d1d9' ? '220,225,235' : hexRgb(col), 0.45);
        const ic = SA.UIIcons ? SA.UIIcons.iconFor(l.id) : null;
        const sz = kind === 'weapon' ? 24 : kind === 'pickup' ? 18 : 14;   // оружие на полу — крупно: его берут кнопкой атаки
        if (ic) { g.imageSmoothingEnabled = true; g.drawImage(ic, x - sz / 2, y - hop - sz, sz, sz); }
        else { g.fillStyle = col; g.beginPath(); g.arc(x, y - hop - 4, 4, 0, U.TAU); g.fill(); }
        if (kind === 'weapon') { g.strokeStyle = col; g.globalAlpha = 0.5 + Math.sin(this.time * 5) * 0.3; g.beginPath(); g.moveTo(x, y - hop - 30); g.lineTo(x, y - hop - 16); g.stroke(); }
        g.restore();
      }
    }
  };

  P.drawEntities = function (g, w) {
    SA.Anim.prefetch(w);   // атласы покадровых анимаций: пати и босс уровня
    const list = [];
    const v = this.view;
    for (const n of w.npcs) list.push(n);
    for (const c of w.chests) if (!this.hiddenAt(w, c.x, c.y)) list.push(c);   // сундук тайника не виден до пролома
    for (const pt of w.portals) list.push(pt);
    for (const d of w.decoys) list.push(Object.assign({ kind: 'decoy' }, d));
    for (const e of w.enemies) list.push(e);
    for (const h of w.heroes) list.push(h);
    for (const m of w.mounts) if (!m.rider) list.push(m);   // свободные маунты (с всадником рисуются вместе с ним)
    if (w.pet) list.push(w.pet);
    if (this.corpses.length) {
      this.corpses = this.corpses.filter((c) => (c.t += this.frameDt || 0) < c.life);
      for (const c of this.corpses) list.push(c);
    }
    for (const o of w.props) list.push(o);
    if (w.arena) for (const o of w.arena.objects) if (!o.floor) list.push(o);
    for (const q of w.turrets) list.push(Object.assign({ kind: 'turret' }, q));
    for (const b of w.bombs || []) list.push({ kind: 'bomb', x: b.x, y: b.y, t: b.t });
    // декор карты (его сотни) — только видимый на экране: сортировать и проверять меньше (порядок видимых тот же)
    for (const d of this.decor) if (!d.flat && !d.wall && inView(v, d.x, d.y) && !(d.src && d.src.bk && d.src.bk.dead) && !this.hiddenAt(w, d.x, d.y)) list.push(d);   // разбитые и тайные не рисуются
    list.sort((a, b) => a.y - b.y);
    const X = SA.RenderExtras;
    const fog = w.dungeon && w.dungeon.fog ? w.dungeon : null;
    for (const e of list) {
      if (!inView(v, e.x, e.y)) continue;
      if (fog && e.kind !== 'player' && !fog.seen(e.x, e.y)) continue;   // в тумане ничего не видно
      switch (e.kind) {
        case 'player':
          if (e.mount) { this.drawRider(g, e, w); break; }
          if (e.chargeT > 0 && !e.down) SA.WeaponFX.chargeAura(this, g, e, w.D.sys.chargeTime);
          this.drawCreature(g, e, { player: e === w.player }); X.drawHeroMarks(g, e, this.time);
          break;
        case 'mount':
          X.drawMount(g, e, this.time, 'back'); X.drawMount(g, e, this.time, 'front');
          this.label(g, e.def.name, e.x, e.y - X.mountTop(e) - 6, e.own ? '#9fe3ff' : '#ffd9a0');
          break;
        case 'enemy': this.drawCreature(g, e, {}); X.drawEnemyMarks(g, e, w, this.time); if (!e.dead && !e.isBoss && w.shieldedBy(e)) X.drawShieldMark(g, e, this.time); break;
        case 'corpse': SA.Anim.drawCorpse(this, g, e); break;
        case 'pet': X.drawPet(g, e, this.time, this); break;
        case 'prop': X.drawProp(g, e, this.time); break;
        case 'arena': X.drawArenaObj(g, e, this.time, w, this); break;
        case 'turret': X.drawTurret(g, e, this.time, w.D); break;
        case 'decoy': this.drawCreature(g, { sprite: e.sprite, dir: e.dir, x: e.x, y: e.y, h: 52, r: 12, walkT: 0, alpha: 0.55 }, { ghost: true }); break;
        case 'npc':
          if (e.crystal) this.drawCrystal(g, e);
          else if (e.altar) this.drawAltar(g, e);
          else if (e.station) this.drawStation(g, e, w);
          else if (e.door) this.drawGate(g, e);
          else if (e.pedestal) this.drawPedestalHero(g, e, w);
          else if (e.plot !== undefined) this.drawPlot(g, e, w);
          else if (e.sign) { /* табличка: рисует сам декор */ }
          else if (e.soon) this.label(g, e.name + ' · ' + e.role, e.x, e.y - 34 + Math.sin(this.time * 2.5) * 2, '#ffd37a');   // закрытое здание: сама дверь нарисована на карте
          else this.drawCreature(g, Object.assign({ h: 52, r: 12, walkT: 0 }, e), { npc: true });
          X.drawNpcMark(g, e, this.time, !!w.profile.quests.active);
          break;
        case 'decor': {
          g.imageSmoothingEnabled = false;
          const bk = e.src && e.src.bk;
          if (bk && (bk.hitT > 0 || bk.fuse > 0)) {
            // задетый предмет качается; горящая бочка дрожит, светится и искрит фитилём
            g.save(); g.translate(bk.fuse > 0 ? Math.sin(this.time * 70) * 1.2 : Math.sin(bk.hitT * 70) * bk.hitT * 9, 0);
            SA.Tiles.drawDecor(g, e, this.time);
            if (bk.fuse > 0) {
              const top = e.y - e.dh * e.ay;
              SA.Tiles.glow(g, e.x, top + 4, 22 + Math.sin(this.time * 30) * 4, '255,120,40', 0.6);
              g.fillStyle = Math.sin(this.time * 40) > 0 ? '#ffe07a' : '#ff6a1a'; g.fillRect(e.x - 1.5, top - 2, 3, 3);
              if (Math.random() < 0.5) this.fx.push({ kind: 'p', x: e.x, y: top, vx: (Math.random() - 0.5) * 60, vy: -60 - Math.random() * 40, color: '#ffd23f', life: 0.3, t: 0, size: 1.5, glow: true });
            }
            g.restore();
          } else SA.Tiles.drawDecor(g, e, this.time);
          if (e.text) this.label(g, e.text + (e.arrow ? ' ' + e.arrow : ''), e.x, e.y - e.dh * 0.62, '#ffe7b0');
          break;
        }
        case 'chest': this.drawChest(g, e); if (e.stash && !e.opened && w.pet && w.pet.id === 'moonfox') X.drawStashHint(g, e, this.time); break;
        case 'portal': this.drawPortal(g, e); break;
        case 'bomb': {   // зажжённая бомба: чёрный шар, фитиль искрит, к взрыву мигает
          const blink = e.t < 0.35 && Math.sin(this.time * 50) > 0;
          g.fillStyle = 'rgba(0,0,0,0.3)'; g.beginPath(); g.ellipse(e.x, e.y, 8, 3, 0, 0, U.TAU); g.fill();
          g.fillStyle = blink ? '#ff5a3a' : '#22202a'; g.beginPath(); g.arc(e.x, e.y - 7, 7, 0, U.TAU); g.fill();
          g.fillStyle = 'rgba(255,255,255,0.35)'; g.fillRect(e.x - 4, e.y - 11, 3, 2);
          g.strokeStyle = '#8a6a3a'; g.lineWidth = 1.5; g.beginPath(); g.moveTo(e.x + 3, e.y - 13); g.lineTo(e.x + 6, e.y - 17); g.stroke();
          SA.Tiles.glow(g, e.x + 6, e.y - 18, 10 + Math.random() * 4, '255,180,60', 0.8);
          break;
        }
      }
    }
  };

  P.drawCreature = function (g, e, o) {
    if (o.player && e.target && !e.dead && !e.down) this.drawTargetRing(g, e.target);
    const H = SA.Anim.draw(this, g, e, o);
    if (!H) return;
    // союзник пати: имя и полоска HP
    if (e.kind === 'player' && e.companion && !e.down) {
      g.fillStyle = 'rgba(0,0,0,0.6)'; g.fillRect(e.x - 12, e.y - H - 7, 24, 3);
      g.fillStyle = '#5ad18a'; g.fillRect(e.x - 12, e.y - H - 7, 24 * Math.max(0, e.hp / e.maxHp), 3);
      this.label(g, e.netName || e.hero.name, e.x, e.y - H - 10, e.netName ? '#ffe9a8' : '#bfe9ff');
    }
    // щит босса / стража
    if (e.shieldTime > 0) {
      g.save(); g.strokeStyle = 'rgba(150,210,255,0.8)'; g.fillStyle = 'rgba(150,210,255,0.15)'; g.lineWidth = 2;
      g.beginPath(); g.arc(e.x, e.y - H * 0.45, H * 0.55, 0, U.TAU); g.fill(); g.stroke(); g.restore();
    }
    // полоска HP и подписи
    if (o.npc) this.label(g, e.name, e.x, e.y - H - 4, '#ffe9a8');
    if (e.kind === 'enemy' && !e.isBoss && !e.decoyOf && !e.dead && e.spawnT <= 0 && (e.hp < e.maxHp || e.elite)) {
      const bw = Math.max(22, e.r * 2.6);
      g.fillStyle = 'rgba(0,0,0,0.6)'; g.fillRect(e.x - bw / 2, e.y - H - 6, bw, 3.5);
      g.fillStyle = e.elite ? '#ffb13b' : '#ff4d4d'; g.fillRect(e.x - bw / 2, e.y - H - 6, bw * Math.max(0, e.hp / e.maxHp), 3.5);
      if (e.elite) this.label(g, e.name, e.x, e.y - H - 9, '#ffb13b');
    }
    if (e.status && e.status.mark > 0) { g.fillStyle = '#ffd23f'; g.font = 'bold 10px sans-serif'; g.textAlign = 'center'; g.fillText('◆', e.x, e.y - H - 10); }
    if (e.vulnTime > 0 && !e.isBoss && !e.dead) { g.fillStyle = '#7dff7a'; g.font = 'bold 8px sans-serif'; g.textAlign = 'center'; g.fillText('!', e.x + e.r, e.y - H); }
  };
  // Всадник: маунт, герой на седле (ноги спрятаны за телом зверя), передняя часть маунта и его прочность.
  P.drawRider = function (g, e, w) {
    const X = SA.RenderExtras, m = e.mount, seat = X.mountSeat(m, this.time);
    if (e === w.player && e.target && !e.down) this.drawTargetRing(g, e.target);   // кольцо цели — без сдвига на седло
    X.drawMount(g, m, this.time, 'back');
    g.save();
    if (seat.cut) { g.beginPath(); g.rect(e.x - 200, e.y - 400, 400, 400 + seat.dy + 2); g.clip(); }   // ниже седла героя не видно
    g.translate(seat.dx, seat.dy + (seat.cut ? 15 : 0));
    if (e.chargeT > 0 && !e.down) SA.WeaponFX.chargeAura(this, g, e, w.D.sys.chargeTime);
    this.drawCreature(g, e, { noShadow: true }); X.drawHeroMarks(g, e, this.time);
    g.restore();
    X.drawMount(g, m, this.time, 'front');
    if (e === w.player) {
      g.fillStyle = 'rgba(0,0,0,0.6)'; g.fillRect(e.x - 14, e.y + 5, 28, 3);
      g.fillStyle = m.hp / m.maxHp > 0.35 ? '#e0a868' : '#ff6a4a'; g.fillRect(e.x - 14, e.y + 5, 28 * Math.max(0, m.hp / m.maxHp), 3);
    }
  };
  P.label = function (g, text, x, y, color) { this.labels.push({ text, x, y, color }); };
  P.drawLabel = function (g, l) {
    const f = this.fontPx(13);
    g.save(); g.font = '600 ' + f.toFixed(2) + 'px "Montserrat", "Segoe UI", sans-serif'; g.textAlign = 'center';
    g.lineWidth = f * 0.3; g.lineJoin = 'round'; g.strokeStyle = 'rgba(0,0,0,0.8)'; g.strokeText(l.text, l.x, l.y);
    g.fillStyle = l.color || '#fff'; g.fillText(l.text, l.x, l.y); g.restore();
  };
  P.drawTargetRing = function (g, t) {
    if (t.dead) return;
    g.save(); g.strokeStyle = 'rgba(255,90,90,0.9)'; g.lineWidth = 1.3;
    g.setLineDash([4, 3]); g.lineDashOffset = -this.time * 20;
    g.beginPath(); g.ellipse(t.x, t.y, t.r * 1.7, t.r * 0.8, 0, 0, U.TAU); g.stroke(); g.restore();
  };

  P.drawCrystal = function (g, c) {
    const t = this.time;
    if (c.body && SA.Tiles.objArt('crystal')) {
      g.fillStyle = 'rgba(0,0,0,0.3)'; g.beginPath(); g.ellipse(c.x, c.y - 2, 34, 9, 0, 0, U.TAU); g.fill();
      SA.Tiles.drawObj(g, 'crystal', c.x, c.y + 5);
    } else if (c.body) {
      // кристалл лобби: парящий самоцвет над постаментом
      const fy = c.y - 44 + Math.sin(t * 1.8) * 4;
      g.save();
      g.fillStyle = 'rgba(0,0,0,0.3)'; g.beginPath(); g.ellipse(c.x, c.y - 2, 16 - Math.sin(t * 1.8) * 2, 5, 0, 0, U.TAU); g.fill();
      g.fillStyle = '#4a4458'; g.fillRect(c.x - 14, c.y - 12, 28, 10); g.fillStyle = '#7a7290'; g.fillRect(c.x - 16, c.y - 14, 32, 4);
      const pts = [[0, -26], [14, -6], [8, 18], [-8, 18], [-14, -6]];
      g.translate(c.x, fy);
      g.fillStyle = '#3a8fd0'; g.beginPath(); pts.forEach(([x, y], i) => (i ? g.lineTo(x, y) : g.moveTo(x, y))); g.closePath(); g.fill();
      g.fillStyle = '#7fd6ff'; g.beginPath(); g.moveTo(0, -26); g.lineTo(14, -6); g.lineTo(0, 0); g.lineTo(-14, -6); g.closePath(); g.fill();
      g.fillStyle = '#d9f6ff'; g.beginPath(); g.moveTo(0, -26); g.lineTo(-5, -6); g.lineTo(0, 0); g.closePath(); g.fill();
      g.strokeStyle = '#1a3a66'; g.lineWidth = 1.5; g.beginPath(); pts.forEach(([x, y], i) => (i ? g.lineTo(x, y) : g.moveTo(x, y))); g.closePath(); g.stroke();
      g.restore();
    }
    g.save();
    g.globalCompositeOperation = 'lighter';
    const grd = g.createRadialGradient(c.x, c.y - 40, 2, c.x, c.y - 40, 60);
    grd.addColorStop(0, 'rgba(120,220,255,' + (0.35 + Math.sin(t * 2) * 0.1) + ')'); grd.addColorStop(1, 'rgba(120,220,255,0)');
    g.fillStyle = grd; g.beginPath(); g.arc(c.x, c.y - 40, 60, 0, U.TAU); g.fill();
    for (let i = 0; i < 5; i++) {
      const a = t * 0.8 + i * U.TAU / 5;
      g.fillStyle = 'rgba(180,240,255,0.8)';
      g.beginPath(); g.arc(c.x + Math.cos(a) * 26, c.y - 40 + Math.sin(a) * 9 - Math.sin(t * 2 + i) * 6, 1.6, 0, U.TAU); g.fill();
    }
    g.restore();
    this.label(g, SA.T('Кристалл перемещения'), c.x, c.y - (c.body ? 84 : 74), '#9fe3ff');
  };

  // Алтарь платных сундуков: пьедестал с парящим сияющим сундуком.
  P.drawAltar = function (g, a) {
    const t = this.time, fl = Math.sin(t * 2) * 3;
    g.save(); g.translate(a.x, a.y);
    g.fillStyle = 'rgba(0,0,0,0.3)'; g.beginPath(); g.ellipse(0, 0, 30, 9, 0, 0, U.TAU); g.fill();
    const drawn = SA.Tiles.drawObj(g, 'altar', 0, 6) > 0;
    if (!drawn) { g.fillStyle = '#5b4a7a'; g.fillRect(-16, -12, 32, 12); g.fillStyle = '#8a74b8'; g.fillRect(-18, -14, 36, 4); }
    g.globalCompositeOperation = 'lighter';
    const grd = g.createRadialGradient(0, -34 + fl, 2, 0, -34 + fl, 34);
    grd.addColorStop(0, 'rgba(255,200,90,0.55)'); grd.addColorStop(1, 'rgba(255,200,90,0)');
    g.fillStyle = grd; g.beginPath(); g.arc(0, -34 + fl, 34, 0, U.TAU); g.fill();
    g.globalCompositeOperation = 'source-over';
    if (!drawn) {
      g.translate(0, -30 + fl);
      g.fillStyle = '#7a2fb0'; g.fillRect(-12, -8, 24, 14); g.fillStyle = '#ffd23f'; g.fillRect(-12, -8, 24, 3); g.fillRect(-2, -6, 4, 7);
      g.fillStyle = '#9b45d6'; g.fillRect(-12, -15, 24, 7); g.fillStyle = '#ffd23f'; g.fillRect(-12, -10, 24, 2);
    }
    g.restore();
    this.label(g, SA.T('Алтарь сундуков · zCoin'), a.x, a.y - 70, '#ffd76a');
  };

  // Станции данжа: оружейный автомат и переплавильня (пиксельные спрайты + свет).
  P.drawStation = function (g, s, w) {
    const t = this.time, th = this.theme || SA.Tiles.theme(1), img = SA.Tiles.sprite(s.station, th), k = 2;
    const art = SA.Tiles.objArt(s.station);
    if (!img && !art) return;
    const H = art ? art.h : img.height * k, W = art ? art.w : img.width * k, gk = art ? 0.5 : 1;   // поверх рисунка свет мягче
    g.save();
    if (art) {
      g.fillStyle = 'rgba(0,0,0,0.28)'; g.beginPath(); g.ellipse(s.x, s.y, W * 0.46, 8, 0, 0, U.TAU); g.fill();
      SA.Tiles.drawObj(g, s.station, s.x, s.y + 4);
    } else g.drawImage(img, Math.round(s.x - W / 2), Math.round(s.y - H + 4), W, H);
    g.globalCompositeOperation = 'lighter';
    if (s.event) {
      // события: у гадалки светится шар, у алхимика — колбы, автомат мигает огнями
      const col = { ev_fortune: '199,125,255', ev_alchemist: '155,226,45', ev_slots: '255,210,63', ev_traveler: '255,190,110', ev_camp: '255,150,60' }[s.station];
      const a = s.used && s.event !== 'slots' ? 0.1 : 0.35 + Math.sin(t * 4) * 0.12;
      SA.Tiles.glow(g, s.x, s.y - H * 0.55, 40, col, a * gk);
      if (s.event === 'slots' && Math.random() < 0.3) this.fx.push({ kind: 'p', x: s.x + (Math.random() - 0.5) * 20, y: s.y - H * 0.8, vx: 0, vy: -20, color: Math.random() < 0.5 ? '#ffd23f' : '#ff5a8a', life: 0.5, t: 0, size: 1.6, glow: true });
    } else if (s.station === 'godstatue' || s.station === 'seal' || s.station === 'stall') {
      // статуя сияет, пока не дала благословение; печать пульсирует, пока цела; у лавки — тёплый фонарь
      const live = !s.used, col = s.station === 'godstatue' ? '255,215,106' : s.station === 'seal' ? '255,90,138' : '255,190,110';
      const a = live ? 0.4 + Math.sin(t * 3) * 0.15 : 0.12;
      SA.Tiles.glow(g, s.x, s.y - H * 0.6, s.station === 'stall' ? 50 : 44, col, a * gk);
      if (live && s.station !== 'stall' && Math.random() < 0.25) this.fx.push({ kind: 'p', x: s.x + (Math.random() - 0.5) * 18, y: s.y - H * 0.5, vx: (Math.random() - 0.5) * 10, vy: -30 - Math.random() * 25, color: s.station === 'seal' ? '#ff8ab0' : '#fff3b0', life: 0.8, t: 0, size: 1.6, glow: true });
    } else if (String(s.station).startsWith('fest_')) {   // праздничная лавка светится цветом праздника
      const S = w.season, col = S ? hexRgb(S.def.color) : '255,177,59';
      SA.Tiles.glow(g, s.x, s.y - H * 0.6, 54, col, (0.32 + Math.sin(t * 3) * 0.1) * gk);
      if (Math.random() < 0.2) this.fx.push({ kind: 'p', x: s.x + (Math.random() - 0.5) * 40, y: s.y - H * 0.8, vx: (Math.random() - 0.5) * 8, vy: -16 - Math.random() * 14, color: S ? S.def.color : '#ffb13b', life: 0.9, t: 0, size: 1.5, glow: true });
    } else if (s.station === 'stablepost' || s.station === 'stablepen') {
      // конюшня и загон без огней
    } else if (s.station === 'vending') {
      // экран мигает, если есть товар
      const any = s.stock && s.stock.some((it) => !it.sold);
      const a = any ? 0.25 + Math.sin(t * 3) * 0.1 : 0.06;
      const grd = g.createRadialGradient(s.x, s.y - H * 0.55, 2, s.x, s.y - H * 0.55, 60);
      grd.addColorStop(0, 'rgba(95,211,255,' + a * gk + ')'); grd.addColorStop(1, 'rgba(95,211,255,0)');
      g.fillStyle = grd; g.beginPath(); g.arc(s.x, s.y - H * 0.55, 60, 0, U.TAU); g.fill();
      if (s.pop > 0) { s.pop -= this.frameDt || 1 / 60; g.fillStyle = 'rgba(255,230,120,' + s.pop + ')'; g.fillRect(s.x - 16, s.y - 18, 32, 12); }
    } else {
      // печь: огонь в топке, разгорается при переплавке
      s.heat = Math.max(0, (s.heat || 0) - (this.frameDt || 1 / 60) * 0.6);
      const hk = 0.35 + (s.heat || 0) * 0.65, fl = Math.sin(t * 12) * 2;
      const fx = s.x, fy = art ? s.y - H * 0.2 : s.y - H * 0.38;
      const grd = g.createRadialGradient(fx, fy, 3, fx, fy, 70 + hk * 40);
      grd.addColorStop(0, 'rgba(255,140,50,' + (0.45 * hk) + ')'); grd.addColorStop(1, 'rgba(255,140,50,0)');
      g.fillStyle = grd; g.beginPath(); g.arc(fx, fy, 70 + hk * 40, 0, U.TAU); g.fill();
      g.globalCompositeOperation = 'source-over';
      if (art) {   // языки пламени в нарисованной топке
        SA.Tiles.glow(g, fx, fy + 2, 20 + hk * 10 + fl, '255,150,60', 0.4 + hk * 0.35);
        for (let i = 0; i < 4; i++) { const q = (t * 2.2 + i * 0.25) % 1; g.fillStyle = 'rgba(255,' + Math.round(220 - q * 120) + ',70,' + (0.8 * (1 - q)) + ')'; g.fillRect(fx - 9 + i * 5 + Math.sin(t * 9 + i) * 1.5, fy + 5 - q * 16, 3, 4 * (1 - q) + 1); }
      } else {
        g.fillStyle = '#ff6a2a'; g.fillRect(fx - 14, fy - 4 - fl, 28, 12 + fl);
        g.fillStyle = '#ffd23f'; g.fillRect(fx - 8, fy - fl, 16, 8 + fl);
        g.fillStyle = '#fff3c4'; g.fillRect(fx - 3, fy + 3, 6, 4);
      }
      if (Math.random() < (0.15 + hk * 0.4) * (this.frameDt || 1 / 60) * 60) this.fx.push({ kind: 'p', x: fx + (Math.random() - 0.5) * 20, y: fy - 4, vx: (Math.random() - 0.5) * 20, vy: -40 - Math.random() * 50, color: Math.random() < 0.5 ? '#ffb13b' : '#ff6a2a', life: 0.6 + Math.random() * 0.5, t: 0, size: 1.5 + Math.random() * 1.5, glow: true });
    }
    g.restore();
    this.label(g, s.name, s.x, s.y - H - 2, s.station === 'vending' ? '#9fe3ff' : s.station === 'godstatue' ? '#ffe7a8' : s.station === 'seal' ? '#ff9ac0' : '#ffb36b');
    // в данже ещё не тронутая станция (печь, автомат, статуя, событие, лагерь…) — жёлтый «!» над ней
    if (w.kind === 'dungeon' && !s.used && !(s.station === 'vending' && s.stock && !s.stock.some((it) => !it.sold))) SA.RenderExtras.drawBang(g, s.x, s.y - H - 18, t);
  };

  // Ворота между лобби и городом: каменная арка со светящимся проходом.
  P.drawGate = function (g, d) {
    const t = this.time;
    if (SA.Tiles.objArt('gate')) {
      g.save(); g.translate(d.x, d.y);
      g.fillStyle = 'rgba(0,0,0,0.32)'; g.beginPath(); g.ellipse(0, 2, 46, 9, 0, 0, U.TAU); g.fill();
      SA.Tiles.drawObj(g, 'gate', 0, 6);
      SA.Tiles.glow(g, 0, -32, 40 + Math.sin(t * 3) * 3, '110,210,255', 0.3);
      for (let i = 0; i < 4; i++) { const yy = -8 - ((t * 24 + i * 13) % 46); g.fillStyle = 'rgba(210,245,255,0.7)'; g.fillRect(-13 + i * 9, yy, 2, 2); }
      g.restore();
      this.label(g, d.name, d.x, d.y - 96, '#9fe3ff');
      return;
    }
    g.save(); g.translate(d.x, d.y);
    g.fillStyle = 'rgba(0,0,0,0.32)'; g.beginPath(); g.ellipse(0, 2, 44, 9, 0, 0, U.TAU); g.fill();
    g.fillStyle = '#2a1e16'; g.fillRect(-30, -66, 60, 66);
    g.globalCompositeOperation = 'lighter';
    const grd = g.createLinearGradient(0, -66, 0, 0);
    grd.addColorStop(0, 'rgba(120,220,255,0.05)'); grd.addColorStop(1, 'rgba(140,230,255,' + (0.38 + Math.sin(t * 3) * 0.1) + ')');
    g.fillStyle = grd; g.fillRect(-30, -66, 60, 66);
    for (let i = 0; i < 4; i++) { const yy = -((t * 30 + i * 17) % 64); g.fillStyle = 'rgba(200,245,255,0.5)'; g.fillRect(-20 + i * 12, yy, 2, 2); }
    g.globalCompositeOperation = 'source-over';
    g.fillStyle = '#6e6672'; g.fillRect(-42, -74, 12, 74); g.fillRect(30, -74, 12, 74);
    g.fillStyle = '#8a8296'; g.fillRect(-42, -74, 4, 74); g.fillRect(30, -74, 4, 74);
    g.fillStyle = '#7a6450'; g.fillRect(-48, -84, 96, 12); g.fillStyle = '#9a8070'; g.fillRect(-48, -84, 96, 3);
    g.fillStyle = '#ffcf4a'; g.fillRect(-6, -82, 12, 8);
    g.restore();
    this.label(g, d.name, d.x, d.y - 90, '#9fe3ff');
  };

  // Задание в хабе: маркеры над целями, стрелка у героя; цель в другой сцене — стрелка к воротам.
  P.drawQuestGuide = function (g, w) {
    this.questGoal = null;
    if (w.kind !== 'hub' || !w.profile.quests.active || !SA.Quests.targets) return;
    const p = w.player, t = this.time, props = w.props.filter((o) => o.quest);
    let goal = null, label = '';
    if (props.length) { goal = props.slice().sort((a, b) => U.dist2(a.x, a.y, p.x, p.y) - U.dist2(b.x, b.y, p.x, p.y))[0]; label = goal.label; }
    else {
      const tg = SA.Quests.targets(w, w.profile);
      if (tg.other.length) { goal = w.npcs.find((n) => n.door); label = tg.other[0].scene === 'town' ? SA.T('Задание в городе') : SA.T('Задание в лобби'); }
    }
    const marks = props.slice(); if (goal && goal.door) marks.push(goal);
    for (const o of marks) {
      const bob = Math.sin(t * 5 + o.x) * 4, y = o.y - (o.door ? 104 : 42) + bob;
      g.save(); g.shadowColor = '#ffd23f'; g.shadowBlur = 10; g.fillStyle = '#ffd23f';
      g.beginPath(); g.moveTo(o.x - 7, y - 9); g.lineTo(o.x + 7, y - 9); g.lineTo(o.x, y); g.closePath(); g.fill();
      g.restore();
    }
    if (!goal) return;
    const d = U.dist(p.x, p.y, goal.x, goal.y);
    this.questGoal = { x: goal.x, y: goal.y, label, d };
    if (d < 60) return;
    const a = U.angTo(p.x, p.y, goal.x, goal.y), R = 30 + Math.sin(t * 5) * 2;
    g.save(); g.translate(p.x + Math.cos(a) * R, p.y - 10 + Math.sin(a) * R * 0.75); g.rotate(a);
    g.fillStyle = '#ffd23f'; g.shadowColor = '#ffd23f'; g.shadowBlur = 8;
    g.beginPath(); g.moveTo(9, 0); g.lineTo(-5, -6); g.lineTo(-2, 0); g.lineTo(-5, 6); g.closePath(); g.fill();
    g.restore();
  };
  // Ручной прицел: пунктир от героя по направлению удара и перекрестие на месте курсора.
  P.drawAim = function (out, w) {
    const p = w.player;
    if (w.kind !== 'dungeon' || p.down || p.aimA === null || p.aimA === undefined) return;
    const a = p.aimA, x0 = p.x + Math.cos(a) * 16, y0 = p.y - 16 + Math.sin(a) * 16, L = Math.max(60, Math.min(220, w.attackReach(p) + 20));
    out.save();
    out.setLineDash([5, 5]); out.lineDashOffset = -this.time * 30;
    out.strokeStyle = 'rgba(255,255,255,0.45)'; out.lineWidth = 1.2;
    out.beginPath(); out.moveTo(x0, y0); out.lineTo(x0 + Math.cos(a) * L, y0 + Math.sin(a) * L); out.stroke();
    out.restore();
    const m = SA.Input.mousePos && SA.Input.mousePos();
    if (!m || !w.manualAim()) return;
    const dpr = this.dpr;
    out.save(); out.setTransform(dpr, 0, 0, dpr, 0, 0); out.translate(Math.round(m.x), Math.round(m.y));
    const R = 9 + (p.swing > 0 || p.shot > 0 ? 3 : 0);
    out.strokeStyle = '#000'; out.lineWidth = 4;
    for (const pass of [0, 1]) {
      if (pass) { out.strokeStyle = p.chargeT > 0 ? '#ffd23f' : '#ffffff'; out.lineWidth = 2; }
      out.beginPath(); out.arc(0, 0, R, 0, U.TAU); out.stroke();
      out.beginPath(); out.moveTo(-R - 6, 0); out.lineTo(-R + 3, 0); out.moveTo(R - 3, 0); out.lineTo(R + 6, 0); out.moveTo(0, -R - 6); out.lineTo(0, -R + 3); out.moveTo(0, R - 3); out.lineTo(0, R + 6); out.stroke();
    }
    out.fillStyle = '#ff5c5c'; out.fillRect(-1.5, -1.5, 3, 3);
    out.restore();
  };

  // Цель задания за краем экрана: значок у края с подписью и расстоянием.
  P.drawGoalEdge = function (out, camX, camY) {
    const q = this.questGoal; if (!q) return;
    const c = this.cam, dpr = this.dpr;
    let sx = (q.x - camX) * c.zoom + this.vw / 2, sy = (q.y - camY) * c.zoom + this.vh / 2;
    const m = 56;
    if (sx > m && sx < this.vw - m && sy > m && sy < this.vh - m) return;
    const cx = this.vw / 2, cy = this.vh / 2, a = Math.atan2(sy - cy, sx - cx);
    const k = Math.min(Math.abs((this.vw / 2 - m) / (Math.cos(a) || 1e-6)), Math.abs((this.vh / 2 - m) / (Math.sin(a) || 1e-6)));
    sx = cx + Math.cos(a) * k; sy = cy + Math.sin(a) * k;
    out.save(); out.setTransform(dpr, 0, 0, dpr, 0, 0);
    out.translate(sx, sy);
    out.fillStyle = 'rgba(20,12,6,0.85)'; out.beginPath(); out.arc(0, 0, 18, 0, U.TAU); out.fill();
    out.strokeStyle = '#ffd23f'; out.lineWidth = 2; out.stroke();
    out.save(); out.rotate(a); out.fillStyle = '#ffd23f';
    out.beginPath(); out.moveTo(13, 0); out.lineTo(3, -7); out.lineTo(3, 7); out.closePath(); out.fill(); out.restore();
    out.font = '600 12px "Montserrat", sans-serif'; out.textAlign = 'center'; out.lineWidth = 3; out.strokeStyle = '#000';
    const txt = q.label + ' · ' + Math.round(q.d / 32) + SA.T(' м');
    const ty = sy > this.vh / 2 ? -26 : 34;
    out.strokeText(txt, 0, ty); out.fillStyle = '#ffe7a8'; out.fillText(txt, 0, ty);
    out.restore();
  };

  // Герой на постаменте в лобби: купленные — в цвете, остальные — силуэт с ценой.
  P.drawPedestalHero = function (g, e, w) {
    const bob = Math.sin(this.time * 2 + e.x * 0.01) * 1.2;
    this.drawCreature(g, Object.assign({ r: 12, walkT: 0 }, e, { y: e.y + bob - 6 }), {});
    const h = w.D.heroes[e.heroId];
    if (e.locked) {
      this.label(g, '?', e.x, e.y - 30, '#ffffff');
      this.label(g, h.price + (h.currency === 'zcoin' ? ' zC' : ' ◉'), e.x, e.y - 64, h.currency === 'zcoin' ? '#d9b4ff' : '#ffd23f');
    } else this.label(g, h.name, e.x, e.y - 64, '#bfe9ff');
  };

  P.drawChest = function (g, c) {
    const open = c.opened, k = open ? Math.min(1, c.openT * 4) : 0;
    const L = this.world && this.world.level, key = 'chest_' + (c.rare ? 'rare' : L && L.floor >= 1 && L.floor <= 5 ? L.floor : 1) + (open ? 'o' : '');
    if (SA.Tiles.objArt(key)) {
      g.save(); g.translate(c.x, c.y);
      g.fillStyle = 'rgba(0,0,0,0.32)'; g.beginPath(); g.ellipse(0, 1, 17, 5, 0, 0, U.TAU); g.fill();
      const glow = open ? Math.max(0, 1 - c.openT * 0.5) : 0.55 + Math.sin(this.time * 4) * 0.2;
      if (glow > 0) SA.Tiles.glow(g, 0, -15, open ? 34 : 24, c.rare ? '199,125,255' : '255,215,106', glow * 0.55);
      if (open && k < 1) { const q = Math.sin(k * Math.PI); g.scale(1 - 0.1 * q, 1 + 0.14 * q); }   // крышка откинулась — сундук подпрыгнул
      SA.Tiles.drawObj(g, key, 0, 3);
      g.restore();
      if (!open) this.label(g, SA.T('Сундук'), c.x, c.y - 32, '#ffd76a');
      return;
    }
    g.save(); g.translate(c.x, c.y);
    g.fillStyle = 'rgba(0,0,0,0.3)'; g.beginPath(); g.ellipse(0, 0, 10, 4, 0, 0, U.TAU); g.fill();
    if (!open) { g.shadowColor = c.rare ? '#c77dff' : '#ffd76a'; g.shadowBlur = (c.rare ? 14 : 8) + Math.sin(this.time * 4) * 4; }
    // редкий сундук (испытание) — фиолетовый с золотом
    g.fillStyle = c.rare ? '#4a2a7a' : '#8a4b22'; g.fillRect(-9, -10, 18, 10);
    g.fillStyle = c.rare ? '#ffd23f' : '#d9a441'; g.fillRect(-9, -10, 18, 2); g.fillRect(-1.5, -9, 3, 5);
    g.save(); g.translate(0, -10); g.rotate(-k * 1.1);
    g.fillStyle = c.rare ? '#6a3aa0' : '#a35a2a'; g.fillRect(-9, -6, 18, 6); g.fillStyle = c.rare ? '#ffd23f' : '#d9a441'; g.fillRect(-9, -1, 18, 1.5);
    g.restore();
    g.restore();
    if (!open) this.label(g, SA.T('Сундук'), c.x, c.y - 20, '#ffd76a');
  };

  P.drawPortal = function (g, p) {
    const t = this.time;
    const gold = !!p.next;
    g.save(); g.translate(p.x, p.y);
    const drawn = SA.Tiles.drawObj(g, gold ? 'portal_gold' : 'portal', 0, 25) > 0;
    if (drawn) SA.Tiles.glow(g, 0, -2, 42 + Math.sin(t * 3) * 4, gold ? '255,210,90' : '110,205,255', 0.4);
    g.scale(1, drawn ? 0.75 : 0.45);
    for (let i = 0; i < 3; i++) {
      g.strokeStyle = (gold ? 'rgba(255,210,63,' : 'rgba(120,220,255,') + (0.8 - i * 0.2) + ')'; g.lineWidth = 3 - i;
      if (drawn) { g.beginPath(); g.arc(0, 0, 6 + i * 4 + Math.sin(t * 3 + i), t * (2 + i), t * (2 + i) + 3.6); g.stroke(); }
      else { g.beginPath(); g.arc(0, 0, 18 + i * 5 + Math.sin(t * 3 + i) * 2, t * (1 + i), t * (1 + i) + 4.5); g.stroke(); }
    }
    if (!drawn) { g.fillStyle = 'rgba(120,220,255,0.25)'; g.beginPath(); g.arc(0, 0, 18, 0, U.TAU); g.fill(); }
    g.restore();
    this.label(g, p.label || SA.T('Портал'), p.x, p.y - 26, '#9fe3ff');
  };

  P.drawProjectiles = function (g, w) {
    g.save();
    for (const p of w.projectiles) {
      const a = Math.atan2(p.vy, p.vx);
      SA.WeaponFX.trail(g, p);
      if (p.owner === 'player' && p.kind !== 'shard') SA.WeaponFX.projEmit(this, p);   // у осколков сферы — только след
      if (p.icon && SA.WeaponFX.thrown(g, p, this.time)) continue;
      g.save(); g.translate(p.x, p.y);
      g.fillStyle = 'rgba(0,0,0,0.2)'; g.beginPath(); g.ellipse(0, 14, p.r, p.r * 0.4, 0, 0, U.TAU); g.fill();
      // ореол — полупрозрачный круг вместо shadowBlur (снарядов на экране десятки)
      g.globalAlpha = 0.28; g.fillStyle = p.color; g.beginPath(); g.arc(0, 0, p.r * 1.9, 0, U.TAU); g.fill(); g.globalAlpha = 1;
      if (p.kind === 'bow' || p.kind === 'arrow2') {
        g.rotate(a); g.strokeStyle = '#e8d8b0'; g.lineWidth = 1.6; g.beginPath(); g.moveTo(-8, 0); g.lineTo(6, 0); g.stroke();
        g.fillStyle = p.color; g.beginPath(); g.moveTo(8, 0); g.lineTo(3, -2.5); g.lineTo(3, 2.5); g.fill();
      } else if (p.kind === 'petal') {
        g.rotate(a + this.time * 6); g.fillStyle = p.color; g.beginPath(); g.ellipse(0, 0, p.r, p.r * 0.55, 0, 0, U.TAU); g.fill();
        g.fillStyle = 'rgba(255,255,255,0.7)'; g.beginPath(); g.ellipse(0, 0, p.r * 0.4, p.r * 0.2, 0, 0, U.TAU); g.fill();
      } else if (p.kind === 'crescent') {
        g.rotate(a); g.strokeStyle = p.color; g.lineWidth = 5; g.beginPath(); g.arc(-6, 0, p.r, -1.2, 1.2); g.stroke();
        g.strokeStyle = '#fff'; g.lineWidth = 2; g.stroke();
      } else if (p.kind === 'rock') {
        g.rotate(this.time * 5); g.fillStyle = '#7a6048'; g.beginPath(); g.moveTo(-p.r, -2); g.lineTo(-3, -p.r); g.lineTo(p.r - 2, -4); g.lineTo(p.r, 4); g.lineTo(0, p.r); g.lineTo(-p.r + 2, 5); g.closePath(); g.fill();
        g.fillStyle = '#a88b6a'; g.fillRect(-3, -4, 4, 3);
      } else if (p.kind === 'wisp') {
        const q = 1 + Math.sin(this.time * 14) * 0.15;
        g.fillStyle = p.color; g.globalAlpha = 0.45; g.beginPath(); g.arc(-Math.cos(a) * 5, -Math.sin(a) * 5, p.r * 0.8, 0, U.TAU); g.fill();
        g.globalAlpha = 1; g.beginPath(); g.arc(0, 0, p.r * q, 0, U.TAU); g.fill();
        g.fillStyle = '#fff'; g.beginPath(); g.arc(0, 0, p.r * 0.4, 0, U.TAU); g.fill();
      } else if (p.kind === 'mbolt') {
        // заряд посоха: хвост, ядро и две искры по кругу
        g.fillStyle = p.color; g.globalAlpha = 0.5;
        g.beginPath(); g.ellipse(-Math.cos(a) * 6, -Math.sin(a) * 6, p.r * 1.2, p.r * 0.7, a, 0, U.TAU); g.fill();
        g.globalAlpha = 1; g.beginPath(); g.arc(0, 0, p.r, 0, U.TAU); g.fill();
        g.fillStyle = '#fff'; g.beginPath(); g.arc(0, 0, p.r * 0.5, 0, U.TAU); g.fill();
        const s = this.time * 14 + (p.born || 0) * 7;
        for (let i = 0; i < 2; i++) { const q = s + i * Math.PI; g.fillRect(Math.cos(q) * p.r * 1.6 - 1, Math.sin(q) * p.r - 1, 2, 2); }
      } else if (p.kind === 'sorb') {
        // стихийная сфера: пульсирующее ядро и вращающееся кольцо с тремя огоньками
        const q = 1 + Math.sin(this.time * 16) * 0.12;
        g.fillStyle = p.color; g.beginPath(); g.arc(0, 0, p.r * q, 0, U.TAU); g.fill();
        g.fillStyle = 'rgba(255,255,255,0.85)'; g.beginPath(); g.arc(-p.r * 0.25, -p.r * 0.25, p.r * 0.45, 0, U.TAU); g.fill();
        g.rotate(this.time * 5); g.strokeStyle = p.color; g.lineWidth = 1.5;
        g.beginPath(); g.ellipse(0, 0, p.r * 1.7, p.r * 0.8, 0, 0, U.TAU); g.stroke();
        g.fillStyle = '#fff';
        for (let i = 0; i < 3; i++) { const b = i * U.TAU / 3; g.fillRect(Math.cos(b) * p.r * 1.7 - 1.2, Math.sin(b) * p.r * 0.8 - 1.2, 2.4, 2.4); }
      } else if (p.kind === 'shard') {
        g.rotate(a); g.fillStyle = p.color;
        g.beginPath(); g.moveTo(6, 0); g.lineTo(0, -2.2); g.lineTo(-5, 0); g.lineTo(0, 2.2); g.closePath(); g.fill();
        g.fillStyle = '#fff'; g.fillRect(-1, -0.6, 4, 1.2);
      } else if (p.kind === 'sword' || p.kind === 'dagger' || p.kind === 'spear' || p.kind === 'mace' || p.kind === 'hammer') {
        g.rotate(a); g.fillStyle = p.color; g.beginPath(); g.ellipse(0, 0, 9, 3, 0, 0, U.TAU); g.fill();
      } else {
        g.fillStyle = p.color; g.beginPath(); g.arc(0, 0, p.r, 0, U.TAU); g.fill();
        g.fillStyle = 'rgba(255,255,255,0.8)'; g.beginPath(); g.arc(0, 0, p.r * 0.45, 0, U.TAU); g.fill();
      }
      g.restore();
    }
    g.restore();
  };

  P.drawFx = function (g, dt) {
    SA.WeaponFX.setEmitScale(this.fxLow || (this.world && this.world.profile.settings.saver) ? 0.5 : 1);
    for (const f of this.fx) {
      f.t += dt;
      if (f.kind === 'ep') { SA.WeaponFX.drawEP(g, f, dt); continue; }   // стихийные частицы — без save/restore
      const k = f.t / f.life;
      g.save();
      if (SA.WeaponFX.draw(this, g, f, dt)) { g.restore(); continue; }
      switch (f.kind) {
        case 'p':
          f.x += f.vx * dt; f.y += f.vy * dt; f.vx *= 0.92; f.vy = f.vy * 0.92 + 30 * dt;
          g.globalAlpha = 1 - k; g.fillStyle = f.color; g.fillRect(f.x - f.size / 2, f.y - f.size / 2, f.size, f.size);
          break;
        case 'frag': {   // кусок разбитого врага
          if (f.y < f.floor) {
            f.vy += 520 * dt; f.x += f.vx * dt; f.y += f.vy * dt; f.rot += f.vr * dt;
            if (f.y >= f.floor) { f.y = f.floor; f.vx *= 0.3; f.vy = 0; }
          } else { f.x += f.vx * dt; f.vx *= 0.85; }
          g.globalAlpha = Math.min(1, (1 - k) * 2.5);
          g.translate(f.x, f.y); g.rotate(f.rot);
          g.imageSmoothingEnabled = true;
          g.drawImage(f.img, f.sx, f.sy, f.sw, f.sh, -f.w / 2, -f.h / 2, f.w, f.h);
          break;
        }
        case 'slash': {
          g.globalAlpha = 1 - k; g.strokeStyle = f.color; g.lineWidth = f.big ? 5 : 3.5; g.shadowColor = f.color; g.shadowBlur = 10;
          const sweep = f.w * (0.4 + k * 0.6);
          g.beginPath(); g.arc(f.x, f.y, f.r * (0.75 + k * 0.25), f.a - sweep / 2, f.a + sweep / 2); g.stroke();
          g.strokeStyle = '#fff'; g.lineWidth = 1.2; g.stroke();
          break;
        }
        case 'thrust':
          g.globalAlpha = 1 - k; g.translate(f.x, f.y); g.rotate(f.a);
          g.fillStyle = 'rgba(255,200,180,0.8)'; g.fillRect(0, -2, f.len * Math.min(1, k * 3), 4);
          break;
        case 'nova':
          g.globalAlpha = (1 - k) * 0.9; g.strokeStyle = f.color; g.lineWidth = 3; g.shadowColor = f.color; g.shadowBlur = 12;
          g.beginPath(); g.ellipse(f.x, f.y, f.r * (0.3 + k * 0.7), f.r * (0.3 + k * 0.7) * 0.7, 0, 0, U.TAU); g.stroke();
          break;
        case 'portal': {
          g.translate(f.x, f.y); g.scale(1, 0.45);
          g.globalAlpha = Math.sin(k * Math.PI);
          g.strokeStyle = f.big ? '#ff6a6a' : '#b47dff'; g.lineWidth = 2.5; g.shadowColor = g.strokeStyle; g.shadowBlur = 10;
          const R = (f.big ? 40 : 18);
          g.beginPath(); g.arc(0, 0, R, this.time * 6, this.time * 6 + 4.6); g.stroke();
          g.beginPath(); g.arc(0, 0, R * 0.6, -this.time * 8, -this.time * 8 + 4); g.stroke();
          break;
        }
        case 'bolt': {
          g.globalAlpha = 1 - k; g.strokeStyle = '#fff59a'; g.lineWidth = 2; g.shadowColor = '#ffe14a'; g.shadowBlur = 10;
          g.beginPath(); g.moveTo(f.x1, f.y1);
          for (let i = 1; i < 6; i++) { const tt = i / 6; g.lineTo(U.lerp(f.x1, f.x2, tt) + (Math.random() - 0.5) * 10, U.lerp(f.y1, f.y2, tt) + (Math.random() - 0.5) * 10); }
          g.lineTo(f.x2, f.y2); g.stroke();
          break;
        }
        case 'trail':
          g.globalAlpha = (1 - k) * 0.6; g.translate(f.x, f.y - 14); g.rotate(f.a);
          g.fillStyle = f.color; g.fillRect(0, -6, f.len, 12);
          break;
        case 'charge':
          g.globalAlpha = 0.8; g.strokeStyle = f.color; g.lineWidth = 2; g.shadowColor = f.color; g.shadowBlur = 8;
          g.beginPath(); g.arc(f.x, f.y, 14 * (1 - k) + 3, 0, U.TAU); g.stroke();
          break;
        case 'lob': {
          // снаряд по дуге (миномёт врага): место падения не подсвечивается
          const x = U.lerp(f.x1, f.x2, k), y = U.lerp(f.y1, f.y2, k) - Math.sin(k * Math.PI) * 70;
          g.fillStyle = 'rgba(0,0,0,0.25)'; g.beginPath(); g.ellipse(U.lerp(f.x1, f.x2, k), U.lerp(f.y1 + 20, f.y2, k), 5, 2, 0, 0, U.TAU); g.fill();
          g.fillStyle = f.color; g.beginPath(); g.arc(x, y, 6, 0, U.TAU); g.fill();
          g.fillStyle = '#fff'; g.beginPath(); g.arc(x - 1.5, y - 1.5, 2.2, 0, U.TAU); g.fill();
          break;
        }
      }
      g.restore();
    }
    this.fx = this.fx.filter((f) => f.t < f.life);
  };

  P.drawNums = function (g, dt) {
    g.save(); g.textAlign = 'center';
    for (const n of this.nums) {
      n.t += dt;
      const k = n.t / 0.9;
      const y = n.y - k * 22;
      g.globalAlpha = k < 0.7 ? 1 : 1 - (k - 0.7) / 0.3;
      const size = this.fontPx(n.crit ? 22 : n.small ? 13 : typeof n.v === 'string' ? 15 : 17);
      g.font = '800 ' + size.toFixed(2) + 'px "Segoe UI", sans-serif';
      g.lineWidth = size * 0.28; g.lineJoin = 'round'; g.strokeStyle = 'rgba(0,0,0,0.85)';
      // урон по герою после брони бывает дробным — на экране целое число
      const txt = typeof n.v === 'number' ? Math.round(n.v) : n.v;
      g.strokeText(txt, n.x, y); g.fillStyle = n.color; g.fillText(txt, n.x, y);
      if (n.tag) { const ts = this.fontPx(12); g.font = '700 ' + ts.toFixed(2) + 'px sans-serif'; g.lineWidth = ts * 0.28; g.strokeText(n.tag, n.x, y - size); g.fillText(n.tag, n.x, y - size); }
    }
    g.restore();
    let j = 0;   // без нового массива каждый кадр
    for (const n of this.nums) if (n.t < 0.9) this.nums[j++] = n;
    this.nums.length = j;
  };

  // Стрелка-подсказка к следующей комнате (по полю потока — указывает реальный путь по дороге).
  P.drawGuide = function (g, w) {
    if (!w.dungeon) return;
    const d = w.dungeon.objectiveDir();
    if (!d) return;
    const p = w.player, a = Math.atan2(d[1], d[0]);
    const R = 26 + Math.sin(this.time * 5) * 2;
    g.save(); g.translate(p.x + Math.cos(a) * R, p.y - 6 + Math.sin(a) * R * 0.75); g.rotate(a);
    g.globalAlpha = 0.85; g.fillStyle = w.dungeon.finished ? '#9fe3ff' : w.dungeon.rooms.every((r) => r.cleared) ? '#ff6a6a' : '#ffe27a';
    g.shadowColor = g.fillStyle; g.shadowBlur = 6;
    g.beginPath(); g.moveTo(7, 0); g.lineTo(-4, -5); g.lineTo(-2, 0); g.lineTo(-4, 5); g.closePath(); g.fill();
    g.restore();
  };

  // Туманная низина: медленные полосы тумана поверх сцены.
  P.drawFog = function (g) {
    const W = this.vw, H = this.vh, t = this.time;
    g.save();
    for (let i = 0; i < 4; i++) {
      const y = H * (0.2 + i * 0.22) + Math.sin(t * 0.3 + i) * 20, x = ((t * (12 + i * 5) + i * 300) % (W + 600)) - 300;
      const grd = g.createRadialGradient(x, y, 10, x, y, 260);
      grd.addColorStop(0, 'rgba(200,215,235,0.22)'); grd.addColorStop(1, 'rgba(200,215,235,0)');
      g.fillStyle = grd; g.fillRect(x - 300, y - 260, 600, 520);
    }
    g.restore();
  };

  // Атмосфера этажей: лепестки, светлячки, дождь, пепел, звёзды.
  P.drawAtmosphere = function (g, dt) {
    const kind = this.fxKind, W = this.vw, H = this.vh;
    const cfg = {
      hub: { n: 18, color: '#ffd1ec', vy: 18, vx: 10, size: 3, shape: 'petal' },
      petals: { n: 30, color: '#ffb7da', vy: 24, vx: 14, size: 3.5, shape: 'petal' },
      fireflies: { n: 26, color: '#d9f7ff', vy: -4, vx: 0, size: 2.2, shape: 'glow' },
      rain: { n: 90, color: 'rgba(170,210,255,0.55)', vy: 520, vx: -80, size: 1, shape: 'rain' },
      embers: { n: 40, color: '#ff8a3b', vy: -30, vx: 6, size: 2.2, shape: 'glow' },
      stars: { n: 34, color: '#fff3b0', vy: 6, vx: 0, size: 2, shape: 'star' },
      motes: { n: 22, color: '#ffd9a0', vy: -7, vx: 3, size: 1.6, shape: 'glow' },
    }[kind];
    if (!cfg) return;
    while (this.atmo.length < cfg.n) this.atmo.push({ x: Math.random() * W, y: Math.random() * H, ph: Math.random() * 10, s: 0.6 + Math.random() * 0.8 });
    g.save();
    for (const a of this.atmo) {
      a.ph += dt;
      a.x += (cfg.vx + Math.sin(a.ph) * 10) * dt * a.s; a.y += cfg.vy * dt * a.s;
      if (a.y > H + 10) { a.y = -10; a.x = Math.random() * W; } if (a.y < -10) { a.y = H + 10; a.x = Math.random() * W; }
      if (a.x > W + 10) a.x = -10; if (a.x < -10) a.x = W + 10;
      if (cfg.shape === 'rain') { g.strokeStyle = cfg.color; g.lineWidth = 1; g.beginPath(); g.moveTo(a.x, a.y); g.lineTo(a.x + cfg.vx * 0.03, a.y + 14); g.stroke(); continue; }
      g.globalAlpha = cfg.shape === 'glow' || cfg.shape === 'star' ? 0.4 + Math.sin(a.ph * 3) * 0.35 : 0.75;
      g.fillStyle = cfg.color;
      if (cfg.shape === 'petal') { g.save(); g.translate(a.x, a.y); g.rotate(a.ph); g.beginPath(); g.ellipse(0, 0, cfg.size * a.s, cfg.size * 0.5 * a.s, 0, 0, U.TAU); g.fill(); g.restore(); }
      else {
        // свечение — полупрозрачный круг побольше вместо shadowBlur (дёшево на телефоне)
        const r0 = cfg.size * a.s, al = g.globalAlpha;
        g.globalAlpha = al * 0.18; g.beginPath(); g.arc(a.x, a.y, r0 * 1.9, 0, U.TAU); g.fill();
        g.globalAlpha = al; g.beginPath(); g.arc(a.x, a.y, r0, 0, U.TAU); g.fill();
      }
    }
    g.restore();
    if (kind === 'rain') { g.fillStyle = 'rgba(20,40,80,0.18)'; g.fillRect(0, 0, W, H); }
    if (kind === 'embers') { g.fillStyle = 'rgba(80,20,0,0.12)'; g.fillRect(0, 0, W, H); }
  };

  return Renderer;
})();
