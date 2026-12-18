// Анимация персонажей: кадры из атласов, а где клипа нет — целый спрайт с покачиванием (спрайт никогда не разрезается).
// Кувырок, прыжок, взмах оружием, выстрел из лука/посоха, падение.
// Оружие героя рисуется в руке и соответствует экипированному (иконка предмета, лук — отдельно).
SA.Anim = (function () {
  const U = SA.U, A = SA.Assets;
  const OUTLINE = 1; // толщина контура в мировых px (на экране — 2–3 пикселя)
  const RIM = [[-1, 0], [1, 0], [0, -1], [0, 1]];   // сдвиги каймы вспышки замаха

  // Контур: тёмный силуэт в четыре стороны, поверх — сам кадр. Единый приём для всех персонажей.
  // Кадр с контуром один раз рисуется в маленький холст ровно того размера, в каком он виден на экране,
  // и дальше выводится одним drawImage (раньше — пять выборок из атласа до 2700×2000 каждый кадр:
  // на телефоне это главная нагрузка). Кэш ограничен по памяти и сбрасывается при смене сцены.
  const CACHE_LIMIT = 48e6;   // байт пикселей (≈ 48 МБ)
  let cache = new Map(), cacheBytes = 0, zNow = 1;
  // CSS-фильтр кадра (вспышка удара, скин, оттенок жителя): применяется один раз при запекании, а не каждый кадр
  let curFilter = '';
  // Надетая броня героя (собирается в draw): дорисовывается в кадр при запекании, входит в ключ кэша
  let curDress = null;
  const mk = (w, h) => { const c = document.createElement('canvas'); c.width = w; c.height = h; return c; };
  // Ореол вспышки замаха: светлое пятно ступенями — рисуется один раз, дальше только растягивается под врага.
  // Кайма из самого кадра у тёмных спрайтов почти не видна; ореол читается на любом полу и на любом спрайте.
  let glowImg = null;
  const windGlow = () => {
    if (glowImg) return glowImg;
    glowImg = mk(32, 32); const q = glowImg.getContext('2d');
    q.fillStyle = 'rgba(255,244,214,0.16)';
    for (let r = 16; r >= 4; r -= 2) { q.beginPath(); q.arc(16, 16, r, 0, Math.PI * 2); q.fill(); }
    return glowImg;
  };
  const imgIds = new WeakMap(); let nextImgId = 1;
  const idOf = (img) => { let id = imgIds.get(img); if (!id) { id = nextImgId++; imgIds.set(img, id); } return id; };
  function bakeFrame(img, sx, sy, sw, sh, W, H, o, filter, dress) {
    if (dress) return bakeDressed(img, sx, sy, sw, sh, W, H, o, filter, dress);
    const c = document.createElement('canvas'); c.width = W + o * 2; c.height = H + o * 2;
    const g = c.getContext('2d');
    g.imageSmoothingEnabled = true; g.imageSmoothingQuality = 'high';
    g.drawImage(img, sx, sy, sw, sh, o, o, W, H);
    // силуэт той же формы — тёмная копия кадра
    const s = document.createElement('canvas'); s.width = c.width; s.height = c.height;
    const sg = s.getContext('2d');
    sg.drawImage(c, 0, 0); sg.globalCompositeOperation = 'source-in'; sg.fillStyle = '#1a1228'; sg.fillRect(0, 0, s.width, s.height);
    g.clearRect(0, 0, c.width, c.height);
    for (const [ox, oy] of [[-o, 0], [o, 0], [0, -o], [0, o]]) g.drawImage(s, ox, oy);
    if (filter) g.filter = filter;
    g.drawImage(img, sx, sy, sw, sh, o, o, W, H);
    g.filter = 'none';
    return c;
  }
  // Кадр героя в надетой броне: кадр → доспех и шлем (dressFrame) → контур по новому силуэту → фильтр.
  function bakeDressed(img, sx, sy, sw, sh, W, H, o, filter, dress) {
    const px = Math.round(W * 0.25), pt = Math.round(H * 0.3);   // запас: шлемы, рога, гребни и нимбы выше кадра
    const D = mk(W + o * 2 + px * 2, H + o * 2 + pt), dg = D.getContext('2d');
    dg.imageSmoothingEnabled = true; dg.imageSmoothingQuality = 'high';
    dg.drawImage(img, sx, sy, sw, sh, o + px, o + pt, W, H);
    dressFrame(D, W, H, o, dress, px, pt);
    const c = mk(D.width, D.height), g = c.getContext('2d');
    const s = mk(D.width, D.height), sg = s.getContext('2d');
    sg.drawImage(D, 0, 0); sg.globalCompositeOperation = 'source-in'; sg.fillStyle = '#1a1228'; sg.fillRect(0, 0, s.width, s.height);
    for (const [ox, oy] of [[-o, 0], [o, 0], [0, -o], [0, o]]) g.drawImage(s, ox, oy);
    if (filter) g.filter = filter;
    g.drawImage(D, 0, 0);
    g.filter = 'none';
    c._px = px; c._pt = pt;
    return c;
  }
  function outlined(g, img, sx, sy, sw, sh, dx, dy, dw, dh) {
    const z = zNow, W = Math.round(dw * z), H = Math.round(dh * z), o = Math.max(1, Math.round(OUTLINE * z));
    // неверный размер кадра (NaN, ноль, огромный) — пропустить кадр, а не уронить игровой цикл
    if (!(W >= 1 && H >= 1 && W <= 4096 && H <= 4096 && sw > 0 && sh > 0)) return;
    const f = curFilter, d = curDress && curDress.f ? curDress : null;
    const key = idOf(img) + ':' + sx + ',' + sy + ',' + sw + ',' + sh + ':' + W + 'x' + H + (f ? '|' + f : '') +
      (d ? '|' + d.key + ':' + d.f.map((v) => Math.round(v * 400)).join(',') : '');
    let c = cache.get(key);
    if (c) { cache.delete(key); cache.set(key, c); }   // недавно использованный — в конец очереди
    else {
      c = bakeFrame(img, sx, sy, sw, sh, W, H, o, f, d);
      cache.set(key, c); cacheBytes += c.width * c.height * 4;
      while (cacheBytes > CACHE_LIMIT && cache.size > 1) { const [k0, c0] = cache.entries().next().value; cache.delete(k0); cacheBytes -= c0.width * c0.height * 4; }
    }
    // кадр запечён ровно в экранный размер — выводим на целые пиксели экрана, без пересэмплирования
    g.drawImage(c, Math.round(dx * z - o - (c._px || 0)) / z, Math.round(dy * z - o - (c._pt || 0)) / z, c.width / z, c.height / z);
  }
  const snap = (v) => Math.round(v * zNow) / zNow;
  let tNow = 0;   // время кадра (колыхание плащей)
  function clearCache() { cache = new Map(); cacheBytes = 0; }
  function outlinedWhole(g, img, dx, dy, dw, dh) {
    if (curDress) curDress.f = curDress.sf;   // целый спрайт: точки головы и плеч — прямо из его разметки
    outlined(g, img, 0, 0, img.naturalWidth || img.width, img.naturalHeight || img.height, dx, dy, dw, dh);
  }

  // Длина оружия в руке (мировые px) и положение кисти относительно ступней.
  const WSIZE = { sword: 34, dagger: 22, mace: 30, spear: 50, hammer: 36, staff: 44, wand: 28, bow: 30, axe: 36, scythe: 50, katana: 38, fists: 18, whip: 30, crossbow: 32, chakram: 22, tome: 22 };
  const HAND = { down: [10, -0.42], up: [-9, -0.42], right: [5, -0.42], left: [-5, -0.42] };
  const ease = (k) => 1 - Math.pow(1 - k, 3);

  // Ходьба без своего клипа: два подскока на шаг, приседание в момент касания земли, наклон вперёд по ходу
  // (вид сбоку) или лёгкое покачивание (спереди/сзади). lean — куда наклоняться (+1 вправо, −1 влево).
  // gear(phase) — накидка за спиной героя: рисуется в той же системе координат, что и тело (качается вместе с ним).
  // sway — шаг врага (у них один кадр на направление): корпус переваливается с ноги на ногу — смещается вбок
  // (вид спереди/сзади) или раскачивается вперёд-назад вокруг наклона (вид сбоку); 0 — прежняя походка героя.
  function drawBody(g, img, W, H, pv, phase, amp, side, lean, gear, sway) {
    const s = Math.sin(phase), c = Math.abs(s);
    const bob = -c * 3.4 * amp, land = Math.pow(1 - c, 4);
    g.save();
    g.translate(sway && !side ? snap(s * sway) : 0, snap(bob));
    g.rotate(side ? (lean || 0) * 0.08 * amp + (sway ? s * 0.04 * amp : 0) : s * (sway ? 0.055 : 0.03) * amp);
    g.scale(1 + land * 0.05 * amp, 1 - land * 0.07 * amp);
    if (gear) gear('back');
    outlinedWhole(g, img, -W * pv[0], -H * pv[1], W, H);
    g.restore();
    return bob;
  }

  function weaponPose(e) {
    const w = e.weapon; if (!w) return null;
    const cls = w.clsId, ranged = w.cls.kind === 'ranged';
    const right = Math.cos(e.face) >= 0;
    let a, lunge = 0, pull = 0, glow = 0, hidden = false;
    const T = SA.DATA.sys.chargeTime;
    if (e.chargeT > 0 && !e.atk) {
      // заряд: оружие отведено назад и дрожит, свечение растёт
      const f = Math.min(1, e.chargeT / T), jit = (Math.random() - 0.5) * 0.12 * f;
      if (ranged) { a = e.face + jit; pull = cls === 'bow' ? f : 0; glow = f; lunge = -2 * f; }
      else { a = e.face + (right ? -1 : 1) * (2.2 + 0.4 * f) + jit; glow = f; lunge = -3 * f; }
      return { a, lunge, pull, glow, cls, hidden };
    }
    if (e.atk && !ranged) {
      const k = ease(Math.min(1, e.atk.t / e.atk.dur)), A = e.atk.a, d = e.atk.dir || 1;
      switch (e.atk.kind) {
        case 'spin': a = A + d * U.TAU * k; break;
        case 'heavy': case 'overhead': case 'smash': a = A - d * 2.2 + d * 2.6 * k; lunge = k > 0.7 ? 5 : 0; break;
        case 'stab': case 'thrust': case 'longstab': a = A; lunge = Math.sin(k * Math.PI) * (e.atk.kind === 'longstab' ? 22 : 14); break;
        case 'javelin': case 'throw': a = A - d * 1.4 + d * 2.2 * k; hidden = k > 0.35 && k < 0.92; break;
        case 'flurry': a = A + d * (-1 + 2 * ((k * 2) % 1)); lunge = 4; break;
        case 'wave': a = A + d * (-1.9 + 3.2 * k); glow = 1 - k; break;
        case 'ground': a = A - d * 2.4 + d * 2.4 * k; lunge = k > 0.8 ? 3 : 0; break;
        default: a = A + d * (-1.4 + 2.8 * k);
      }
      return { a, lunge, pull, glow, cls, hidden };
    }
    if (e.swing > 0 && !ranged) {
      const k = ease(1 - e.swing / (e.swingDur || 0.24));
      if (cls === 'spear') { a = e.swingA; lunge = Math.sin(k * Math.PI) * 14; }
      else a = e.swingA + (e.swingDir || 1) * (-1.4 + 2.8 * k);
    } else if (e.shot > 0 && ranged) {
      a = e.swingA;
      const k = 1 - e.shot / 0.28;
      if (cls === 'bow') pull = k < 0.55 ? k / 0.55 : 0; else glow = 1 - k;
      lunge = k > 0.55 ? -2 : 0;
      if (e.atk && e.atk.kind === 'burst') { const q = (e.atk.t % 0.11) / 0.11; lunge = -3 * (1 - q); pull = 0.4; }
      if (e.atk && e.atk.kind === 'pierce') { lunge = -5 * (1 - k); glow = 1 - k; }
    } else if (e.swing > 0 && ranged) { a = e.swingA; glow = 0.6; }
    else {
      // покой: оружие опущено, смотрит в сторону взгляда
      if (e.dir === 'up') a = -Math.PI / 2 + 0.5;
      else if (e.dir === 'down') a = Math.PI / 2 - 0.9;
      else a = right ? 0.95 : Math.PI - 0.95;
      if (ranged && cls !== 'bow') a = e.dir === 'up' ? -Math.PI / 2 + 0.3 : right ? -0.5 : Math.PI + 0.5;
      if (cls === 'bow') a = right ? 0.25 : Math.PI - 0.25;
    }
    return { a, lunge, pull, glow, cls, hidden };
  }

  function drawWeapon(g, e, pose, H, bob) {
    if (pose.hidden) return;   // оружие в полёте (метание)
    const hand = HAND[e.dir] || HAND.down;
    const hx = hand[0], hy = hand[1] * H + bob;
    const len = WSIZE[pose.cls] || 30;
    const col = (SA.DATA.elements[e.weapon.el] || {}).color || '#fff';
    g.save();
    g.translate(hx + Math.cos(pose.a) * pose.lunge, hy + Math.sin(pose.a) * pose.lunge);
    g.rotate(pose.a);
    if (pose.cls === 'bow') {
      // лук перпендикулярно направлению; тетива оттягивается при натяжении
      const R = len * 0.55, pull = pose.pull * 9;
      g.strokeStyle = '#8a5a2b'; g.lineWidth = 2.6; g.lineCap = 'round';
      g.beginPath(); g.arc(-R * 0.35, 0, R, -1.15, 1.15); g.stroke();
      const tx = -R * 0.35 + Math.cos(1.15) * R, ty = Math.sin(1.15) * R;
      g.strokeStyle = '#f0e6d0'; g.lineWidth = 0.8;
      g.beginPath(); g.moveTo(tx, -ty); g.lineTo(tx - pull, 0); g.lineTo(tx, ty); g.stroke();
      if (pose.pull > 0.05) { g.strokeStyle = col; g.lineWidth = 1.4; g.beginPath(); g.moveTo(tx - pull, 0); g.lineTo(tx - pull + 18, 0); g.stroke(); }
    } else {
      const img = SA.UIIcons.iconFor(e.weapon.id);
      g.rotate(Math.PI / 4); // иконки нарисованы клинком вверх-вправо, рукоять внизу-слева
      g.imageSmoothingEnabled = true;
      if (img) g.drawImage(img, -len * 0.18, -len * 0.82, len, len);
      if (pose.glow > 0) {
        g.globalCompositeOperation = 'lighter';
        g.fillStyle = col; g.globalAlpha = pose.glow;
        g.beginPath(); g.arc(len * 0.62, -len * 0.62, 6 + pose.glow * 5, 0, U.TAU); g.fill();
      }
    }
    g.restore();
  }

  // ─── Покадровые клипы из видео (data/anims.json → SA.DATA.anims) ───────────
  // Клип выбирается по состоянию сущности; если у персонажа нет нужного клипа — null,
  // и рисуется старая процедурная анимация. Состояние проигрывания живёт в e._anim.
  const attacksOf = (an) => an.def._atk || (an.def._atk = Object.keys(an.def.clips).filter((k) => k.indexOf('attack') === 0).sort());
  const dirKey = (e) => (e.dir === 'up' ? 'up' : e.dir === 'left' || e.dir === 'right' ? 'side' : 'down');

  function playOnce(S, name, t, dur) { S.one = { name, t0: t, dur: Math.max(0.05, dur) }; }
  const HEAVY = { spin: 1, heavy: 1, longstab: 1, wave: 1, ground: 1, overhead: 1, javelin: 1, pierce: 1, orb: 1 };
  const FAST = { flurry: 0.7, flick: 0.8, stab: 0.85, thrust: 0.9 };

  // Клип героя: кувырок/падение отдаются старому коду (кроме 'down'), атака и каст — одноразовые.
  function pickHero(e, an, t) {
    const S = e._anim || (e._anim = {});
    const clips = an.def.clips;
    if (e.down) {
      if (!clips.down) return null;
      if (!S.downAt) S.downAt = t;
      const c = clips.down, i = Math.min(c.frames.length - 1, Math.floor((t - S.downAt) * c.fps));
      return { clip: c, i, name: 'down' };
    }
    S.downAt = 0;
    if (e.dash && e.dash.roll && !e.dash.flick) return null;     // кувырок — старый поворот спрайта
    // одноразовые: каст навыка/ульты (e.castT>0, e.castKind='skill'|'ult'), атака
    if (e.castKind && e.castT > 0 && !S.casting) {
      S.casting = true;
      if (clips[e.castKind]) {
        const c = clips[e.castKind], nat = c.frames.length / c.fps;
        playOnce(S, e.castKind, t, e.castDur || nat);
      }
    }
    if (!(e.castT > 0)) S.casting = false;
    // новая атака: лёгкие чередуют клипы и играют быстрее, тяжёлые/заряженные — последний клип и медленнее
    if ((e.atkSeq || 0) !== (S.seq || 0)) {
      S.seq = e.atkSeq || 0;
      const list = attacksOf(an);
      if (e.atk && list.length && !(S.one && (S.one.name === 'skill' || S.one.name === 'ult'))) {
        const heavy = !!HEAVY[e.atk.kind];
        let name;
        if (heavy) name = list[list.length - 1];
        else { S.atkI = (S.atkI || 0) + 1; name = list[S.atkI % Math.min(2, list.length)]; }
        const c = clips[name], nat = c.frames.length / c.fps;
        const dur = heavy ? Math.max(nat * 0.85, e.atk.dur + 0.16) : Math.min(nat, Math.max(0.18, (e.atk.dur + 0.1) * (FAST[e.atk.kind] || 1)));
        playOnce(S, name, t, dur);
        S.one.from = S.charging ? 0.3 : 0;   // заряженный удар продолжается с кадра замаха
        S.one.heavy = heavy;
      }
      S.charging = false;
    }
    if (S.one) {
      const c = clips[S.one.name], k = (t - S.one.t0) / S.one.dur;
      if (c && k < 1) {
        const from = S.one.from || 0;
        const i = Math.min(c.frames.length - 1, Math.floor((from + k * (1 - from)) * c.frames.length));
        return { clip: c, i, name: S.one.name, one: true, heavy: S.one.heavy };
      }
      S.one = null;
    }
    // заряд: замирает на кадре замаха тяжёлого клипа
    if (e.chargeT > 0) {
      const list = attacksOf(an);
      if (list.length) {
        const c = clips[list[list.length - 1]], f = Math.min(1, e.chargeT / SA.DATA.sys.chargeTime);
        S.charging = true;
        return { clip: c, i: Math.min(c.frames.length - 1, Math.floor(c.frames.length * (0.08 + 0.22 * f))), name: 'charge', charging: f };
      }
    }
    // ходьба / покой по направлению; нет клипа — процедурная анимация (old-style)
    const moving = e.moving || (e.dash && !e.dash.roll);
    const name = (moving ? 'walk_' : 'idle_') + dirKey(e);
    const c = clips[name];
    if (!c) return null;
    const i = moving ? Math.floor(e.walkT * c.fps) : Math.floor(t * c.fps);
    return { clip: c, i: ((i % c.frames.length) + c.frames.length) % c.frames.length, name };
  }

  // Клип босса: атака определяется по новому паттерну в e.history (фирменная → 'cast').
  function pickBoss(e, an, t) {
    const S = e._anim || (e._anim = { hl: 0 });
    const clips = an.def.clips;
    const hl = e.history ? e.history.length : 0;
    if (hl !== S.hl) {
      S.hl = hl;
      if (hl > 0) {
        const list = attacksOf(an), sig = e.sinceSig === 0 && clips.cast;
        S.atkI = (S.atkI || 0) + 1;
        const name = sig ? 'cast' : (list.length ? list[S.atkI % list.length] : null);
        if (name) {
          const c = clips[name], nat = c.frames.length / c.fps;
          playOnce(S, name, t, Math.min(nat * 1.4, Math.max(nat, Math.min(e.busy || nat, nat * 1.4))));
        }
      }
    }
    if (S.one) {
      const c = clips[S.one.name], k = (t - S.one.t0) / S.one.dur;
      if (c && k < 1) {
        const i = Math.min(c.frames.length - 1, Math.floor(k * c.frames.length));
        return { clip: c, i, name: S.one.name, one: true };
      }
      S.one = null;
    }
    const moving = e.moving || e.dashing;
    const c = (moving && clips.walk) || clips.idle;
    if (!c) return null;
    const raw = moving && clips.walk ? e.walkT * c.fps : t * c.fps;
    return { clip: c, i: ((Math.floor(raw) % c.frames.length) + c.frames.length) % c.frames.length, name: moving && clips.walk ? 'walk' : 'idle' };
  }

  // Клип врага: замах — первая часть клипа удара, удар и отдача — остальное; иначе ходьба или покой.
  const HIT_AT = 0.5;   // доля клипа, на которой приходится удар (в данных — clip.hit)
  function pickMob(e, an, t) {
    const S = e._anim || (e._anim = {});
    const clips = an.def.clips, A = clips.attack;
    if (A && !(e.spawnT > 0)) {
      const n = A.frames.length;
      if (e.windT > 0) {
        S.hitT = 0;
        const k = U.clamp(1 - e.windT / Math.max(0.05, e.windD || 0.3), 0, 1);
        return { clip: A, i: Math.min(n - 1, Math.floor(k * n * (A.hit || HIT_AT))), name: 'attack', one: true };
      }
      if (e.strikeT > 0 && !S.hitT) S.hitT = t || 1e-6;
      if (S.hitT) {
        const k = (t - S.hitT) / 0.42;
        if (k < 1) return { clip: A, i: Math.min(n - 1, Math.floor(((A.hit || HIT_AT) + k * (1 - (A.hit || HIT_AT))) * n)), name: 'attack', one: true };
        if (!(e.strikeT > 0)) S.hitT = 0;
      }
    }
    const moving = e.moving && clips.walk, c = moving ? clips.walk : clips.idle || clips.walk;
    if (!c) return null;
    const i = moving ? Math.floor(e.walkT * c.fps * U.clamp((e.speed || 105) / 105, 0.7, 1.5)) : clips.idle ? Math.floor(t * c.fps) : 0;
    return { clip: c, i: ((i % c.frames.length) + c.frames.length) % c.frames.length, name: moving ? 'walk' : 'idle' };
  }
  // Кадр ходьбы или покоя по направлению (без клипов удара); null — у героя такого клипа нет или в нём нарисовано оружие.
  function baseClip(e, an, t) {
    const moving = e.moving || (e.dash && !e.dash.roll);
    const name = (moving ? 'walk_' : 'idle_') + dirKey(e), c = an.def.clips[name];
    if (!c || c.hw) return null;
    const i = moving ? Math.floor(e.walkT * c.fps) : Math.floor(t * c.fps);
    return { clip: c, i: ((i % c.frames.length) + c.frames.length) % c.frames.length, name };
  }
  function pickClip(e, an, t) {
    if (!an) return null;
    if (e.kind === 'npc') return baseClip(e, an, t);   // житель хаба: дыхание и жесты на месте (idle_down)
    return e.kind === 'player' ? pickHero(e, an, t) : (e.isBoss || e.decoyOf) ? pickBoss(e, an, t) : e.kind === 'enemy' ? pickMob(e, an, t) : null;
  }

  // Рисует кадр клипа; ноги персонажа в (0, 0) текущей системы координат.
  function drawClip(g, an, cl, H) {
    const f = cl.clip.frames[cl.i];
    if (!f) return;
    const k = H / (an.def.h * an.def.ppu);
    if (curDress) {
      const P = curDress.P, dx = f[4] * k, dy = f[5] * k, dw = f[2] * k, dh = f[3] * k;
      curDress.f = [(P[0] - dx) / dw, (P[1] - dy) / dh, P[2] / dh, (P[3] - dy) / dh, P[4] / dh, -dy / dh];
    }
    outlined(g, an.img, f[0], f[1], f[2], f[3], f[4] * k, f[5] * k, f[2] * k, f[3] * k);
  }


  // ─── Надетая броня и шлем на герое ───────────────────────────────────────────
  // Броня рисуется в самом кадре героя при запекании (bakeDressed), а не картинкой поверх:
  //  тело — от плеч до пояса (мантии — почти до колен) перекрашивается в цвет доспеха строго по силуэту героя,
  //  складки и контуры рисунка проступают сквозь (мягкий свет серой карты кадра); сверху — швы и ребро лат,
  //  чешуя, ремни и шнуровка кожи, ворот и кайма мантии, пояс с пряжкой; наплечники и воротник-накидка
  //  выступают за силуэт и получают общий контур кадра.
  //  Голова: всё выше линии бровей (волосы, уши) уходит под шлем, сверху — купол по форме головы, обод,
  //  наносник и нащёчники, назатыльник; у кабуто — назатыльник-юбка и золотые рога, у рогатого — рога,
  //  у капюшона — капюшон с вырезом для лица, у венца, короны и нимба — обруч по голове с камнем.
  // Вид и цвет — поля look / tint (crest, gem) в items.json; точки головы и плеч — sprites.json → frames.*.gear.
  const LOOK_BY_ICON = { e_plate: 'plate', e_shield: 'plate', e_scale: 'scale', e_leather: 'leather', e_robe: 'cape', e_cloak: 'cape', e_mantle: 'cape' };
  const RARE_TRIM = { rare: '#4aa8ff', epic: '#c77dff' };
  const palCache = {};
  function mix(hex, to, k) {
    const n = parseInt(hex.slice(1), 16), r = n >> 16, g = (n >> 8) & 255, b = n & 255;
    return 'rgb(' + Math.round(r + (to - r) * k) + ',' + Math.round(g + (to - g) * k) + ',' + Math.round(b + (to - b) * k) + ')';
  }
  // [основной, тень, блик]
  function palette(tint) { return palCache[tint] || (palCache[tint] = [tint, mix(tint, 0, 0.5), mix(tint, 255, 0.5)]); }
  function gearPoints(fr, H, bob) {
    const gp = fr && fr.gear; if (!gp) return null;
    const pv = fr.pivot || [0.5, 0.94], Ws = H * fr.w / fr.h;
    return { hx: (gp.head[0] - pv[0]) * Ws, hy: (gp.head[1] - pv[1]) * H + bob, hw: gp.head[2] * H, sy: (gp.sh[0] - pv[1]) * H + bob, sw: gp.sh[1] * H };
  }
  const starry = (id) => /star|astral|comet/.test(id || '');
  const lookOf = (a) => a.look || LOOK_BY_ICON[a.icon] || 'plate';
  // Броня героя для запекания: что надето, вид (спереди/сзади/сбоку), куда смотрит лицо в системе кадра.
  function makeDress(e, fr, H, flipX, clip) {
    const gv = e.gearVis;
    if (!gv || (!gv.armor && !gv.helmet) || !fr.gear) return null;
    const D = SA.DATA, sg = flipX ? -1 : 1, gp = fr.gear, gc = clip && fr.gearClip;
    // gearClip — точки головы и плеч в кадрах клипа (доли высоты от ступней), если поза клипа другая
    const p = gc ? { hx: gc.head[0] * H, hy: gc.head[1] * H, hw: gc.head[2] * H, sy: gc.sh[0] * H, sw: gc.sh[1] * H } : gearPoints(fr, H, 0);
    const dir = e.dir || 'down', ds = dir === 'left' ? -1 : dir === 'right' ? 1 : 0;
    return {
      armor: gv.armor ? D.armor[gv.armor] : null, helmet: gv.helmet ? D.armor[gv.helmet] : null, armorId: gv.armor, helmetId: gv.helmet,
      view: dir === 'up' ? 'back' : dir === 'down' ? 'front' : 'side', face: ds * sg,
      P: [p.hx * sg, p.hy, p.hw, p.sy, p.sw],                                       // точки от ступней (для кадров клипа)
      sf: [gp.head[0], gp.head[1], gp.head[2], gp.sh[0], gp.sh[1], (fr.pivot || [0.5, 0.94])[1]],   // доли спрайта
      key: (gv.armor || '') + '/' + (gv.helmet || '') + '/' + dir + (flipX ? 'f' : ''), f: null,
    };
  }
  function dressFrame(c, W, H, o, d, px, pt) {
    const f = d.f, u = H / 100, X0 = o + px, Y0 = o + pt;   // u — 1% высоты кадра; (X0, Y0) — угол кадра на холсте
    const P = { HX: X0 + f[0] * W, HY: Y0 + f[1] * H, HR: f[2] * H / 2, SY: Y0 + f[3] * H, FY: Y0 + f[5] * H };
    P.SW = Math.max(f[4] * H, 7 * u);
    if (d.armor) dressBody(c, d.armor, d, P, u);
    if (d.helmet) dressHead(c, d.helmet, d, P, u);
  }
  // Перекрасить часть силуэта (path — область) в цвет tint, сохранив рисунок: сверху светлее, снизу темнее.
  function tintArea(c, path, tint, y0, y1, sheen) {
    const w = c.width, h = c.height, g = c.getContext('2d');
    const L = mk(w, h), lg = L.getContext('2d');
    lg.fillStyle = '#fff'; path(lg); lg.fill();
    lg.globalCompositeOperation = 'destination-in'; lg.drawImage(c, 0, 0);
    const T = mk(w, h), tg = T.getContext('2d');
    tg.filter = 'grayscale(1) contrast(1.5) brightness(1.12)'; tg.drawImage(c, 0, 0); tg.filter = 'none';
    tg.globalCompositeOperation = 'destination-in'; tg.drawImage(L, 0, 0);
    lg.globalCompositeOperation = 'source-in';
    const gr = lg.createLinearGradient(0, y0, 0, y1);
    gr.addColorStop(0, mix(tint, 255, sheen ? 0.4 : 0.15)); gr.addColorStop(0.35, tint); gr.addColorStop(1, mix(tint, 0, 0.35));
    lg.fillStyle = gr; lg.fillRect(0, 0, w, h);
    g.drawImage(L, 0, 0);
    g.save(); g.globalCompositeOperation = 'soft-light'; g.globalAlpha = 0.9; g.drawImage(T, 0, 0); g.restore();
  }
  function metalFill(g, x0, y0, x1, y1, m) {
    const gr = g.createLinearGradient(x0, y0, x1, y1);
    gr.addColorStop(0, m[2]); gr.addColorStop(0.45, m[0]); gr.addColorStop(1, m[1]);
    g.fillStyle = gr; g.fill();
  }
  function pauldron(g, x, y, R, m, u, look, trim) {
    g.beginPath(); g.ellipse(x, y, R, R * 0.78, 0, 0, U.TAU); metalFill(g, x - R, y - R, x + R * 0.6, y + R, m);
    g.strokeStyle = m[1]; g.lineWidth = 0.7 * u;
    if (look === 'scale') for (let j = 0; j < 2; j++) for (let i = -1; i <= 1; i++) { g.beginPath(); g.arc(x + i * R * 0.5 + j * R * 0.25, y - R * 0.2 + j * R * 0.42, R * 0.28, 0.2, Math.PI - 0.2); g.stroke(); }
    else { g.beginPath(); g.ellipse(x, y + R * 0.1, R * 0.7, R * 0.5, 0, 0.2, Math.PI - 0.2); g.stroke(); }
    if (look === 'plate') { g.fillStyle = m[2]; for (const sx of [-0.5, 0.5]) g.fillRect(x + sx * R - 0.5 * u, y - R * 0.45, u, u); }
    if (trim) { g.strokeStyle = trim; g.lineWidth = 0.8 * u; g.beginPath(); g.ellipse(x, y, R, R * 0.78, 0, 0, U.TAU); g.stroke(); }
  }
  // Тело по строкам кадра: непрерывный отрезок силуэта вокруг x0 (руки, крылья и хвосты, отделённые щелью, не входят).
  function rowSpans(c, x0, y0, y1) {
    const w = c.width, ya = Math.max(0, Math.floor(y0)), yb = Math.min(c.height - 1, Math.ceil(y1));
    if (yb <= ya) return [];
    const data = c.getContext('2d').getImageData(0, ya, w, yb - ya + 1).data, out = [];
    for (let y = ya; y <= yb; y++) {
      const row = (y - ya) * w * 4, op = (x) => x >= 0 && x < w && data[row + x * 4 + 3] > 100;
      let x = Math.round(x0);
      if (!op(x)) { let f = -1; for (let dx = 1; dx < 8 && f < 0; dx++) { if (op(x - dx)) f = x - dx; else if (op(x + dx)) f = x + dx; } if (f < 0) continue; x = f; }
      let l = x, r = x;
      while (op(l - 1)) l--;
      while (op(r + 1)) r++;
      out.push([y, l, r + 1]);
    }
    return out;
  }
  // Область доспеха: по силуэту тела, но не шире cap(k) от центра (k — доля высоты области 0…1); ext — выступ за силуэт.
  function spanPath(spans, BX, y0, y1, cap, ext) {
    const rows = [];
    for (const s of spans) {
      if (s[0] < y0 || s[0] > y1) continue;
      const cw = cap((s[0] - y0) / Math.max(1, y1 - y0)), a = Math.max(s[1] - ext, BX - cw), b = Math.min(s[2] + ext, BX + cw);
      if (b - a >= 1) rows.push([s[0], a, b]);
    }
    if (rows.length < 3) return null;
    return {
      rows,
      path(q) {
        q.beginPath(); q.moveTo(rows[0][1], rows[0][0]);
        for (const [y, l] of rows) { q.lineTo(l, y); q.lineTo(l, y + 1); }
        for (let i = rows.length - 1; i >= 0; i--) { q.lineTo(rows[i][2], rows[i][0] + 1); q.lineTo(rows[i][2], rows[i][0]); }
        q.closePath();
      },
      at(y) { let best = rows[0]; for (const r of rows) if (Math.abs(r[0] - y) < Math.abs(best[0] - y)) best = r; return best; },
    };
  }
  // Нагрудник сужается к поясу и скругляется внизу.
  const chestCap = (tw) => (k) => tw * (k < 0.72 ? 1 - 0.12 * k : 0.914 * Math.sqrt(Math.max(0.05, 1 - Math.pow((k - 0.72) / 0.28, 2) * 0.8)));
  function dressBody(c, a, d, P, u) {
    const g = c.getContext('2d'), tint = a.tint || '#9aa4b4', m = palette(tint), look = lookOf(a), view = d.view, face = d.face;
    const cloak = look === 'cape' && a.icon === 'e_cloak', robe = look === 'cape' && !cloak;
    const BX = view === 'side' ? P.HX - face * P.HR * 0.35 : P.HX;
    const top = P.SY - 2 * u, legs = Math.max(10 * u, P.FY - P.SY);
    const waist = P.SY + legs * (look === 'leather' ? 0.42 : 0.46);
    const tw = P.SW * (view === 'side' ? 1.05 : 1.35) + 2 * u;   // предел ширины: крылья и хвосты не закрываются
    const trim = RARE_TRIM[a.rarity];
    const spans = rowSpans(c, BX, top - 4 * u, P.FY);
    const chest = spanPath(spans, BX, top, waist, chestCap(tw), 0);
    if (!chest) return;
    if (!cloak) {
      tintArea(c, chest.path, tint, top, waist, look === 'plate');
      g.save(); chest.path(g); g.clip();
      const x0 = BX - tw - 2 * u, wd = tw * 2 + 4 * u, hgt = waist - top;
      if (look === 'plate') {
        for (const k of [0.36, 0.64]) { const y = top + hgt * k; g.fillStyle = m[1]; g.fillRect(x0, y, wd, 0.9 * u); g.fillStyle = m[2]; g.fillRect(x0, y + 0.9 * u, wd, 0.6 * u); }
        if (view !== 'side') { g.fillStyle = m[2]; g.fillRect(BX - 0.45 * u, top + 3 * u, 0.9 * u, hgt - 5 * u); g.fillStyle = m[1]; g.fillRect(BX + 0.45 * u, top + 3 * u, 0.5 * u, hgt - 5 * u); }
        g.globalAlpha = 0.22; g.fillStyle = '#fff';
        g.beginPath(); g.moveTo(BX - tw * 0.75, top); g.lineTo(BX - tw * 0.35, top); g.lineTo(BX - tw * 0.55, waist); g.lineTo(BX - tw * 0.95, waist); g.closePath(); g.fill();
        g.globalAlpha = 1;
      } else if (look === 'scale') {
        g.strokeStyle = m[1]; g.lineWidth = 0.7 * u;
        for (let y = top + 2 * u, r = 0; y < waist; y += 2.6 * u, r++) for (let x = x0 + (r % 2) * 1.6 * u; x < x0 + wd; x += 3.2 * u) { g.beginPath(); g.arc(x, y, 1.6 * u, 0.15, Math.PI - 0.15); g.stroke(); }
      } else if (look === 'leather') {
        if (view !== 'side') {   // ремень через грудь со стежками
          g.strokeStyle = m[1]; g.lineWidth = 2.4 * u; g.beginPath(); g.moveTo(BX - tw, top + u); g.lineTo(BX + tw * 0.9, waist - 2 * u); g.stroke();
          g.strokeStyle = m[2]; g.lineWidth = 0.5 * u; g.setLineDash([u, u]); g.stroke(); g.setLineDash([]);
        }
        if (view === 'front') { g.strokeStyle = m[1]; g.lineWidth = 0.6 * u; for (let y = top + 4 * u; y < waist - 3 * u; y += 2.4 * u) { g.beginPath(); g.moveTo(BX - 1.2 * u, y); g.lineTo(BX + 1.2 * u, y + 1.2 * u); g.stroke(); } }
      } else if (robe && view === 'front') {   // запах мантии: ворот и кайма по полам
        g.fillStyle = m[1]; g.beginPath(); g.moveTo(BX - 2.6 * u, top); g.lineTo(BX + 2.6 * u, top); g.lineTo(BX + 0.5 * u, top + 8 * u); g.lineTo(BX + 0.5 * u, waist); g.lineTo(BX - 0.5 * u, waist); g.lineTo(BX - 0.5 * u, top + 8 * u); g.closePath(); g.fill();
        g.fillStyle = m[2]; g.fillRect(BX + 0.5 * u, top + 8 * u, 0.9 * u, hgt); g.fillRect(BX - 1.4 * u, top + 8 * u, 0.9 * u, hgt);
      }
      if (robe && starry(d.armorId)) { g.fillStyle = '#fff3b0'; for (let i = 0; i < 6; i++) g.fillRect(BX + Math.sin(i * 2.3) * tw * 0.7, top + hgt * ((i * 0.37 + 0.1) % 1), 1.2 * u, 1.2 * u); }
      if (look !== 'cape') {   // пояс с пряжкой
        g.fillStyle = m[1]; g.fillRect(x0, waist - 2.6 * u, wd, 2.6 * u);
        if (view === 'front') { g.fillStyle = '#e8c860'; g.fillRect(BX - 1.3 * u, waist - 2.9 * u, 2.6 * u, 3.2 * u); g.fillStyle = m[1]; g.fillRect(BX - 0.5 * u, waist - 2 * u, u, 1.3 * u); }
        if (trim) { g.fillStyle = trim; g.fillRect(x0, waist - 2.6 * u, wd, 0.5 * u); }
      }
      // кромка нагрудника — тёмный край по его форме
      g.strokeStyle = m[1]; g.lineWidth = 1.5 * u; chest.path(g); g.stroke();
      g.restore();
    }
    // мантия: подол ниже пояса — поверх ног, расширяется книзу
    if (robe) {
      const w0 = chest.at(waist), half = Math.max(2 * u, (w0[2] - w0[1]) / 2), cx = (w0[1] + w0[2]) / 2;
      const hb = P.SY + legs * 0.82, wb = half * (view === 'side' ? 1.25 : 1.5) + 2 * u, y0 = waist - u, sw0 = Math.sin(tNow * 2.1) * 0.8 * u;
      g.beginPath(); g.moveTo(cx - half, y0); g.lineTo(cx + half, y0);
      g.quadraticCurveTo(cx + wb, (y0 + hb) / 2, cx + wb + sw0, hb);
      g.quadraticCurveTo(cx, hb + 2 * u, cx - wb + sw0, hb);
      g.quadraticCurveTo(cx - wb, (y0 + hb) / 2, cx - half, y0); g.closePath();
      const gr = g.createLinearGradient(cx - wb, 0, cx + wb, 0);
      gr.addColorStop(0, m[1]); gr.addColorStop(0.3, tint); gr.addColorStop(0.65, mix(tint, 255, 0.12)); gr.addColorStop(1, m[1]);
      g.fillStyle = gr; g.fill();
      g.save(); g.clip();
      g.strokeStyle = m[1]; g.lineWidth = 0.8 * u;
      for (const k of [-0.5, 0, 0.5]) { g.beginPath(); g.moveTo(cx + k * half, y0 + u); g.lineTo(cx + k * wb, hb); g.stroke(); }
      if (view === 'front') { g.fillStyle = m[2]; g.fillRect(cx - 0.6 * u, y0, 1.2 * u, hb - y0); }
      g.fillStyle = m[2]; g.fillRect(cx - wb - u, hb - 1.8 * u, wb * 2 + 2 * u, 1.8 * u);
      if (trim) { g.fillStyle = trim; g.fillRect(cx - wb - u, hb - 2.3 * u, wb * 2 + 2 * u, 0.5 * u); }
      if (starry(d.armorId)) { g.fillStyle = '#fff3b0'; for (let i = 0; i < 7; i++) g.fillRect(cx + Math.sin(i * 2.3) * wb * 0.75, y0 + (hb - y0) * ((i * 0.37 + 0.1) % 1), 1.2 * u, 1.2 * u); }
      g.restore();
    }
    if (look === 'cape' && view === 'back') {   // плащ на спине
      const cb = P.FY - 5 * u, w1 = chest.at(top + 2 * u), cw0 = (w1[2] - w1[1]) / 2 + u, cx = (w1[1] + w1[2]) / 2, cw = cw0 * 1.5, sw0 = Math.sin(tNow * 2.1) * u;
      g.beginPath(); g.moveTo(cx - cw0, top); g.lineTo(cx + cw0, top);
      g.quadraticCurveTo(cx + cw, (top + cb) / 2, cx + cw + sw0, cb);
      g.quadraticCurveTo(cx, cb + 2.5 * u, cx - cw + sw0, cb);
      g.quadraticCurveTo(cx - cw, (top + cb) / 2, cx - cw0, top); g.closePath();
      const gr = g.createLinearGradient(cx - cw, 0, cx + cw, 0);
      gr.addColorStop(0, m[1]); gr.addColorStop(0.35, tint); gr.addColorStop(0.6, mix(tint, 255, 0.15)); gr.addColorStop(1, m[1]);
      g.fillStyle = gr; g.fill();
      g.save(); g.clip();
      g.strokeStyle = m[1]; g.lineWidth = 0.8 * u;
      for (const k of [-0.45, 0, 0.45]) { g.beginPath(); g.moveTo(cx + k * cw0, top + 4 * u); g.lineTo(cx + k * cw, cb); g.stroke(); }
      g.fillStyle = m[2]; g.fillRect(cx - cw - u, cb - 1.6 * u, cw * 2 + 2 * u, 1.6 * u);
      if (starry(d.armorId)) { g.fillStyle = '#fff3b0'; for (let i = 0; i < 9; i++) g.fillRect(cx + Math.sin(i * 2.3) * cw * 0.7, top + (cb - top) * ((i * 0.37 + 0.1) % 1), 1.2 * u, 1.2 * u); }
      g.restore();
    }
    if (look === 'cape' && a.icon !== 'e_robe') {
      // накидка на плечах: повторяет плечи, чуть выступает за силуэт, низ скруглён
      const mant = spanPath(spans, BX, P.SY - 3 * u, P.SY + 5.5 * u, (k) => (tw + 2 * u) * (k < 0.55 ? 1 : Math.sqrt(Math.max(0.1, 1 - Math.pow((k - 0.55) / 0.45, 2) * 0.7))), 1.5 * u);
      if (mant) {
        mant.path(g); metalFill(g, BX - tw, P.SY - 3 * u, BX + tw, P.SY + 6 * u, m);
        g.save(); mant.path(g); g.clip();
        g.strokeStyle = m[1]; g.lineWidth = 0.7 * u;
        for (const k of [-0.5, 0, 0.5]) { g.beginPath(); g.moveTo(BX + k * tw, P.SY - 2 * u); g.lineTo(BX + k * tw * 1.1, P.SY + 6 * u); g.stroke(); }
        g.strokeStyle = trim || m[2]; g.lineWidth = 1.6 * u; mant.path(g); g.stroke();
        g.restore();
        if (view === 'front') { g.fillStyle = '#e8c860'; g.beginPath(); g.arc(BX, P.SY + 3.5 * u, 1.4 * u, 0, U.TAU); g.fill(); }
      }
    } else if (look !== 'cape') {
      // наплечники — на настоящих плечах (края тела на высоте плеч)
      const R = (look === 'leather' ? 3.4 : 4.4) * u, y = P.SY + 1.2 * u, sh = chest.at(y);
      if (view === 'side') pauldron(g, (sh[1] + sh[2]) / 2 + face * 0.4 * u, y, R * 1.05, m, u, look, trim);
      else { pauldron(g, sh[1] + R * 0.45, y, R, m, u, look, trim); pauldron(g, sh[2] - R * 0.45, y, R, m, u, look, trim); }
    }
  }
  function dressHead(c, hm, d, P, u) {
    const g = c.getContext('2d'), tint = hm.tint || '#9aa4b4', m = palette(tint), L = hm.look || 'helm', view = d.view, face = d.face;
    const HX = P.HX, HY = P.HY, R = P.HR;
    // линия бровей: шлем закрывает голову до неё (со спины — ниже, почти до шеи)
    const BY = HY - R * (view === 'back' ? -0.3 : 0.12);
    const capTop = (low) => {   // всё выше линии шлема (волосы, уши) — в цвет шлема по силуэту
      tintArea(c, (q) => { q.beginPath(); q.rect(HX - R * 1.45, HY - R * 3.2, R * 2.9, low - (HY - R * 3.2)); }, tint, HY - R * 1.5, low, true);
    };
    if (L === 'helm' || L === 'kabuto' || L === 'horned' || L === 'cap') {
      const cap = L === 'cap', k = cap ? 0.96 : 1.08, low = cap ? BY - R * 0.12 : BY, ry = R * (cap ? 0.9 : 1.08);
      capTop(low);
      // купол
      g.beginPath(); g.ellipse(HX, low, R * k, ry, 0, Math.PI, U.TAU); g.closePath(); metalFill(g, HX - R, low - ry, HX + R * 0.6, low, m);
      if (!cap && view !== 'side') { g.fillStyle = m[2]; g.fillRect(HX - 0.5 * u, low - ry * 0.95, u, ry * 0.95); }   // гребень-ребро
      // обод
      g.fillStyle = m[1]; g.fillRect(HX - R * k, low - 1.5 * u, R * k * 2, 1.7 * u);
      g.fillStyle = m[2]; g.fillRect(HX - R * k, low - 1.5 * u, R * k * 2, 0.5 * u);
      if (cap) {
        if (view === 'side') { g.fillStyle = m[1]; const x0 = face > 0 ? HX + R * 0.5 : HX - R * 1.4; g.fillRect(x0, low - 0.6 * u, R * 0.9, 1.8 * u); }   // козырёк
        g.fillStyle = m[2]; g.beginPath(); g.arc(HX, low - ry * 0.95, 1.2 * u, 0, U.TAU); g.fill();
      }
      if (L === 'helm' || L === 'horned') {
        if (view === 'front') {
          g.beginPath(); g.rect(HX - 0.8 * u, low, 1.6 * u, R * 0.55); metalFill(g, HX - u, low, HX + u, low + R * 0.55, m);   // наносник
          g.save(); g.globalCompositeOperation = 'source-atop';   // нащёчники по форме щёк
          for (const sx of [-1, 1]) { g.beginPath(); g.rect(sx < 0 ? HX - R * 1.3 : HX + R * 0.62, low, R * 0.68, R * 0.78); metalFill(g, HX - R, low, HX + R, low + R, m); }
          g.restore();
        } else if (view === 'side') {
          g.beginPath(); g.rect(HX + face * R * 0.88 - 0.8 * u, low, 1.6 * u, R * 0.5); metalFill(g, HX, low, HX + u, low + R * 0.5, m);
          g.save(); g.globalCompositeOperation = 'source-atop';
          g.beginPath(); g.rect(face > 0 ? HX - R * 1.4 : HX + R * 0.3, low, R * 1.1, R * 0.75); metalFill(g, HX - R, low, HX + R, low + R, m);
          g.restore();
        } else {   // назатыльник
          g.beginPath(); g.rect(HX - R * 1.02, low, R * 2.04, R * 0.5); metalFill(g, HX - R, low, HX + R, low + R * 0.5, m);
          g.fillStyle = m[1]; g.fillRect(HX - R * 1.02, low + R * 0.25, R * 2.04, 0.6 * u);
        }
      }
      if (L === 'kabuto') {   // назатыльник-юбка и боковые отвороты
        const flap = (x0, x1, x2, x3) => { g.beginPath(); g.moveTo(x0, low); g.lineTo(x1, low); g.lineTo(x2, low + R * 0.55); g.lineTo(x3, low + R * 0.55); g.closePath(); metalFill(g, x0, low, x2, low + R * 0.55, m); g.fillStyle = m[1]; for (const k2 of [0.2, 0.38]) g.fillRect(Math.min(x0, x3), low + R * k2, Math.abs(x2 - x3) + Math.abs(x1 - x0), 0.6 * u); };
        if (view === 'back') flap(HX - R * 1.1, HX + R * 1.1, HX + R * 1.55, HX - R * 1.55);
        else if (view === 'side') { if (face > 0) flap(HX - R * 1.05, HX - R * 0.2, HX - R * 0.3, HX - R * 1.55); else flap(HX + R * 0.2, HX + R * 1.05, HX + R * 1.55, HX + R * 0.3); }
        else { flap(HX - R * 1.1, HX - R * 0.7, HX - R * 0.85, HX - R * 1.6); flap(HX + R * 0.7, HX + R * 1.1, HX + R * 1.6, HX + R * 0.85); }
        // золотые рога-кувагата
        g.strokeStyle = '#f2c84a'; g.lineWidth = 1.7 * u; g.lineCap = 'round';
        const sides = view === 'side' ? [face] : [-1, 1];
        for (const sx of sides) { g.beginPath(); g.moveTo(HX + (view === 'side' ? face * R * 0.6 : 0), low - R * 0.35); g.quadraticCurveTo(HX + sx * R * 1.05, low - R * 0.6, HX + sx * R * 0.95, low - R * 1.75); g.stroke(); }
        g.lineCap = 'butt';
        if (view !== 'back') { g.fillStyle = '#f2c84a'; g.beginPath(); g.arc(HX + (view === 'side' ? face * R * 0.6 : 0), low - R * 0.35, 1.5 * u, 0, U.TAU); g.fill(); }
      }
      if (L === 'horned') {   // рога
        const sides = view === 'side' ? [-face] : [-1, 1];
        for (const sx of sides) {
          const bx = HX + sx * R * (view === 'side' ? 0.2 : 0.7), by = low - R * 0.5;
          g.beginPath(); g.moveTo(bx - sx * R * 0.12, by + R * 0.12); g.quadraticCurveTo(bx + sx * R * 1.15, by + R * 0.05, bx + sx * R * 0.95, by - R * 1.15);
          g.quadraticCurveTo(bx + sx * R * 0.6, by - R * 0.15, bx + sx * R * 0.05, by - R * 0.2); g.closePath();
          const gr = g.createLinearGradient(bx, by, bx + sx * R, by - R * 1.1); gr.addColorStop(0, '#f0e6cc'); gr.addColorStop(0.7, '#cdbb92'); gr.addColorStop(1, '#4a3a2a');
          g.fillStyle = gr; g.fill();
        }
      }
      if (hm.crest === 'wings') {
        const sides = view === 'side' ? [-face] : [-1, 1];
        for (const sx of sides) for (let i = 0; i < 3; i++) {
          g.fillStyle = i === 1 ? '#ffffff' : m[2];
          g.beginPath(); g.ellipse(HX + sx * R * (0.95 + i * 0.18), low - R * (0.55 + i * 0.22), R * 0.42, R * 0.13, sx * (-0.5 - i * 0.35), 0, U.TAU); g.fill();
        }
      } else if (hm.crest === 'flame') {
        const y0 = low - ry * 0.85;
        g.beginPath(); g.moveTo(HX - R * 0.4, y0 + R * 0.15); g.quadraticCurveTo(HX - R * 0.45, y0 - R * 0.6, HX - R * 0.05, y0 - R * 0.95);
        g.quadraticCurveTo(HX + R * 0.05, y0 - R * 0.45, HX + R * 0.2, y0 - R * 0.6); g.quadraticCurveTo(HX + R * 0.5, y0 - R * 0.2, HX + R * 0.4, y0 + R * 0.15); g.closePath();
        g.fillStyle = '#ff8a2a'; g.fill();
        g.beginPath(); g.ellipse(HX, y0 - R * 0.15, R * 0.16, R * 0.3, 0, 0, U.TAU); g.fillStyle = '#ffe07a'; g.fill();
      } else if (hm.crest === 'bolt') {
        const pts = [[0.1, -0.85], [-0.25, -1.4], [0.02, -1.36], [-0.12, -1.85], [0.32, -1.25], [0.06, -1.29], [0.28, -0.85]];
        g.beginPath(); pts.forEach(([x, y], i) => (i ? g.lineTo : g.moveTo).call(g, HX + x * R, low + y * R)); g.closePath();
        g.fillStyle = '#ffe24a'; g.fill();
      }
    } else if (L === 'hood') {
      const Hc = mk(c.width, c.height), q = Hc.getContext('2d');
      q.beginPath(); q.ellipse(HX, HY - R * 0.12, R * 1.3, R * 1.32, 0, 0, U.TAU);
      q.moveTo(HX - R * 1.2, HY); q.lineTo(HX + R * 1.2, HY); q.lineTo(HX + P.SW * 1.25 + u, P.SY + 2 * u); q.lineTo(HX - P.SW * 1.25 - u, P.SY + 2 * u); q.closePath();
      metalFill(q, HX - R, HY - R * 1.4, HX + R * 0.8, P.SY, [tint, m[1], mix(tint, 255, 0.3)]);
      if (view === 'back' || view === 'side') {   // кончик капюшона
        const px = view === 'side' ? HX - face * R * 0.9 : HX;
        q.beginPath(); q.moveTo(px - R * 0.35, HY - R * 1.1); q.quadraticCurveTo(px - face * R * 0.6, HY - R * 1.75, px + R * 0.3 - face * R * 0.5, HY - R * 1.6); q.lineTo(px + R * 0.35, HY - R * 1.1); q.closePath(); q.fillStyle = tint; q.fill();
      }
      if (view !== 'back') {   // вырез для лица и тень по его краю
        const fx = view === 'side' ? HX + face * R * 0.55 : HX, rx = R * (view === 'side' ? 0.55 : 0.72), fy = HY + R * 0.15;
        q.globalCompositeOperation = 'destination-out'; q.beginPath(); q.ellipse(fx, fy, rx, R * 0.75, 0, 0, U.TAU); q.fill();
        q.globalCompositeOperation = 'source-atop'; q.strokeStyle = m[1]; q.lineWidth = 1.6 * u; q.beginPath(); q.ellipse(fx, fy, rx + 0.6 * u, R * 0.75 + 0.6 * u, 0, 0, U.TAU); q.stroke();
        q.globalCompositeOperation = 'source-over';
      }
      q.save(); q.globalCompositeOperation = 'source-atop'; q.strokeStyle = m[1]; q.lineWidth = 0.7 * u;   // складки
      for (const k of [-0.6, 0.6]) { q.beginPath(); q.moveTo(HX + k * R, HY + R * 0.3); q.lineTo(HX + k * (P.SW + u), P.SY + u); q.stroke(); }
      if (starry(d.helmetId)) { q.fillStyle = '#fff3b0'; for (let i = 0; i < 6; i++) q.fillRect(HX + Math.sin(i * 2.1) * R * 1.05, HY - R * 1.1 + ((i * 0.41) % 1) * R * 1.6, 1.2 * u, 1.2 * u); }
      q.restore();
      g.drawImage(Hc, 0, 0);
    } else {   // венец, корона, нимб: обруч по голове
      const y = HY - R * (L === 'crown' ? 0.55 : 0.35);
      g.save(); g.globalCompositeOperation = 'source-atop';
      g.fillStyle = m[1]; g.fillRect(HX - R * 1.5, y - 1.3 * u, R * 3, 2.6 * u);
      g.fillStyle = m[0]; g.fillRect(HX - R * 1.5, y - 1.3 * u, R * 3, 1.8 * u);
      g.fillStyle = m[2]; g.fillRect(HX - R * 1.5, y - 1.3 * u, R * 3, 0.6 * u);
      g.restore();
      if (L === 'crown') {
        const n = view === 'side' ? 3 : 5;
        for (let i = 0; i < n; i++) {
          const x = HX + (i - (n - 1) / 2) * R * (view === 'side' ? 0.5 : 0.42), hgt = R * (i === (n - 1) / 2 ? 0.62 : 0.45);
          g.beginPath(); g.moveTo(x - R * 0.2, y - 1.2 * u); g.lineTo(x, y - 1.2 * u - hgt); g.lineTo(x + R * 0.2, y - 1.2 * u); g.closePath();
          metalFill(g, x - R * 0.2, y - hgt, x + R * 0.2, y, m);
          g.fillStyle = hm.gem || '#ff4a6a'; g.beginPath(); g.arc(x, y - 1.2 * u - hgt, 0.9 * u, 0, U.TAU); g.fill();
        }
      }
      if (view !== 'back') {   // камень во лбу
        const gx = view === 'side' ? HX + face * R * 0.8 : HX, s2 = 1.8 * u;
        g.beginPath(); g.moveTo(gx, y - s2); g.lineTo(gx + s2 * 0.75, y); g.lineTo(gx, y + s2); g.lineTo(gx - s2 * 0.75, y); g.closePath();
        g.fillStyle = hm.gem || '#5ad8ff'; g.fill(); g.fillStyle = '#fff'; g.fillRect(gx - 0.5 * u, y - 0.9 * u, 0.7 * u, 0.7 * u);
      }
      if (L === 'halo') {
        g.lineWidth = 1.8 * u; g.strokeStyle = '#fff1a8';
        g.beginPath(); g.ellipse(HX, HY - R * 1.45, R * 0.85, R * 0.26, 0, 0, U.TAU); g.stroke();
        g.lineWidth = 0.8 * u; g.strokeStyle = m[0]; g.stroke();
      }
    }
  }
  // Накидка за спиной (вид спереди и сбоку) у плащей и звёздных мантий: колышется отдельно от кадра.
  function drawCape(g, id, m, p, H, dir, t) {
    const side = dir === 'left' || dir === 'right', back = dir === 'left' ? 1 : dir === 'right' ? -1 : 0;
    const top = p.sy - 2, bot = -H * 0.14;
    // в профиль плащ висит за спиной, между головой и центром тела (у сутулых героев голова далеко впереди)
    const cx = side ? p.hx * 0.5 + back * p.sw * 0.9 : p.hx, w0 = side ? p.sw * 0.9 : p.sw * 1.05, w1 = side ? p.sw * 1.25 : p.sw * 1.6;
    const sway = Math.sin(t * 2.1 + p.hx) * 1.2;   // край плаща чуть колышется
    const shape = (o) => {
      g.beginPath(); g.moveTo(cx - w0 - o, top); g.lineTo(cx + w0 + o, top);
      g.quadraticCurveTo(cx + w1 * 0.9 + o, (top + bot) / 2, cx + w1 + o + sway, bot + o);
      for (let i = 1; i <= 4; i++) { const x = cx + w1 + sway - (2 * w1) * i / 4; g.quadraticCurveTo(x + w1 / 4, bot + o + (i % 2 ? 2 : -1), x - o * (i === 4 ? 1 : 0), bot + o); }
      g.quadraticCurveTo(cx - w1 * 0.9 - o, (top + bot) / 2, cx - w0 - o, top); g.closePath();
    };
    g.fillStyle = '#1a1228'; shape(1); g.fill();
    const gr = g.createLinearGradient(cx - w1, 0, cx + w1, 0);
    gr.addColorStop(0, m[1]); gr.addColorStop(0.3, m[0]); gr.addColorStop(0.7, m[0]); gr.addColorStop(1, m[1]);
    g.fillStyle = gr; shape(0); g.fill();
    g.strokeStyle = m[1]; g.lineWidth = 0.9;
    for (let i = -1; i <= 1; i += 2) { g.beginPath(); g.moveTo(cx + i * w0 * 0.45, top + 3); g.lineTo(cx + i * w1 * 0.5 + sway * 0.5, bot - 1); g.stroke(); }
    if (starry(id)) { g.fillStyle = '#fff3b0'; for (let i = 0; i < 7; i++) g.fillRect(cx + Math.sin(i * 2.3) * w1 * 0.7 - 0.7, top + (bot - top) * ((i * 0.37 + 0.1) % 1) - 0.7, 1.4, 1.4); }
  }
  // Поверх кадра — только накидка за спиной (phase 'back'); всё остальное надето в самом кадре.
  function drawGear(g, e, fr, H, bob, phase) {
    const gv = e.gearVis; if (phase !== 'back' || !gv || !gv.armor) return;
    const dir = e.dir || 'down', ad = SA.DATA.armor[gv.armor];
    if (!ad || dir === 'up' || lookOf(ad) !== 'cape' || ad.icon === 'e_robe') return;
    const p = gearPoints(fr, H, bob); if (!p) return;
    drawCape(g, gv.armor, palette(ad.tint || '#3a5a9a'), p, H, dir, tNow);
  }

  // Подгрузка заранее: атласы героев пати и босса уровня (вызывается при отрисовке сущностей).
  let prefetched = null;
  function prefetch(w) {
    if (!w || prefetched === w) return;
    prefetched = w;
    for (const h of w.heroes) if (A.hasAnim(h.sprite)) A.anim(h.sprite, h.tint);
    const L = w.level;
    if (L && L.boss && SA.DATA.bosses[L.boss.id]) { const b = SA.DATA.bosses[L.boss.id]; if (A.hasAnim(b.sprite)) A.anim(b.sprite, b.tint); }
    for (const s of foeSprites(w)) if (A.hasAnim(s)) A.anim(s);
    if (w.pet && A.hasAnim('pet_' + w.pet.def.file)) A.anim('pet_' + w.pet.def.file);
  }
  // Спрайты врагов уровня: для подгрузки атласов и чтобы renderer.setWorld их не выгрузил.
  function foeSprites(w) {
    const out = new Set(), L = w.level, E = SA.DATA.enemies;
    for (const e of w.enemies || []) if (e.kind === 'enemy' && e.sprite) out.add(e.sprite);
    const add = (id) => { const d = E[id]; if (d && d.sprite) out.add(d.sprite); };
    if (L) { for (const id of L.enemies || []) add(id); if (L.elite) add(L.elite); }
    return out;
  }
  // Клип падения врага или босса; null — нет клипа или атлас ещё не загружен.
  function downClip(e) {
    const an = A.hasAnim(e.sprite) ? A.anim(e.sprite, e.tint) : null;
    return (an && an.def.clips.down) || null;
  }
  // Павший враг: клип падения, потом тело тает и оседает.
  function drawCorpse(r, g, c) {
    const e = c.src, an = A.anim(e.sprite, e.tint), d = an && an.def.clips.down;
    if (!d) return;
    zNow = r.entScale || r.cam.zoom * r.dpr; tNow = r.time;
    const i = Math.min(d.frames.length - 1, Math.floor(c.t / c.dur * d.frames.length)), fade = c.t > c.dur ? 1 - (c.t - c.dur) / (c.life - c.dur) : 1;
    const right = Math.cos(e.face !== undefined ? e.face : 0) >= 0 || e.dir === 'right';
    g.save();
    g.globalAlpha = Math.max(0, fade);
    g.fillStyle = 'rgba(10,6,20,0.35)'; g.beginPath(); g.ellipse(e.x, e.y, e.r * 1.5, e.r * 0.62, 0, 0, U.TAU); g.fill();
    g.translate(snap(e.x), snap(e.y));
    if (d.faces && (d.faces === 'l') === right) g.scale(-1, 1);
    curFilter = c.t < 0.1 ? 'brightness(2.4) saturate(0.4)' : '';
    g.imageSmoothingEnabled = true; g.imageSmoothingQuality = 'high';
    drawClip(g, an, { clip: d, i }, e.h);
    curFilter = '';
    g.restore();
  }

  // Главная функция: рисует существо в его текущем состоянии анимации.
  function draw(r, g, e, o) {
    if (e.dead && e.shattered) return 0;   // враг разбит на куски (renderer.shatter)
    const t = r.time;
    zNow = r.entScale || r.cam.zoom * r.dpr;   // пикселей экрана на мировой px — размер кэшируемых кадров
    tNow = t;
    const fr = A.frame(e.sprite, e.dir || 'down', e.tint);
    // жители хаба (npc_*) тоже анимированы, если для их спрайта есть атлас; герои на постаментах — спрайтом
    const an = (e.kind === 'player' || e.kind === 'enemy' || e.isBoss || e.decoyOf || (e.kind === 'npc' && /^npc_/.test(e.sprite || ''))) ? A.anim(e.sprite, e.tint) : null;
    let cl = an ? pickClip(e, an, t) : null;
    // в кадрах клипа нарисовано родное оружие героя (hw) — оно не совпадает с картинкой оружия в руках.
    // Удар и навык с таким клипом показываются кадром ходьбы/покоя того же героя (замах рисуется оружием в руке),
    // чтобы картинка не прыгала между клипом и спрайтом; если и ходьба с оружием — герой рисуется спрайтом.
    // Но если в руках оружие того же класса, что у героя от рождения, клипы с родным оружием играют целиком:
    // удар, навык и ульта — своими кадрами (картинка оружия в руке на это время прячется).
    const native = e.kind === 'player' && e.weapon && e.hero && SA.DATA.weapons[e.hero.startWeapon] && SA.DATA.weapons[e.hero.startWeapon].cls === e.weapon.clsId;
    if (cl && cl.clip.hw && e.kind === 'player' && e.weapon && !native) cl = baseClip(e, an, t);
    // зеркалирование: клип с faces='l'/'r' отражаем, чтобы он смотрел в сторону взгляда; фронтальные — нет
    let flipX = fr ? fr.flip : false;
    if (cl) {
      const right = cl.clip.faces ? Math.cos(e.face !== undefined ? e.face : 0) >= 0 || e.dir === 'right' : false;
      flipX = cl.clip.faces ? (cl.clip.faces === 'l') === right : false;
    }
    let alpha = e.alpha !== undefined ? e.alpha : 1;
    let scale = 1;
    if (e.spawnT > 0) { const k = 1 - e.spawnT / (e.isBoss ? 1.2 : 0.9); scale = Math.max(0.05, k); alpha *= k; }
    if (e.dead) { alpha *= Math.max(0, e.deathT / 0.5); scale *= 1 + (0.5 - e.deathT) * 0.6; }
    const hero = e.kind === 'player';
    const dash = e.dash;
    let jump = 0;
    if (dash && dash.leap) jump = Math.sin((1 - dash.t / dash.dur) * Math.PI) * 34;
    if (e.jumpDur > 0) jump = Math.sin(U.clamp(1 - e.jumpT / e.jumpDur, 0, 1) * Math.PI) * 42;   // прыжок врага
    // тень (у иллюзий босса тени нет — по этому их отличают от настоящего)
    if (!e.decoyOf && !o.ghost && !o.noShadow) {
      const k = 1 - jump / 60;
      g.fillStyle = 'rgba(10,6,20,0.42)';
      g.beginPath(); g.ellipse(e.x, e.y, e.r * 1.5 * scale * k, e.r * 0.62 * scale * k, 0, 0, U.TAU); g.fill();
    }
    if (!fr) { g.fillStyle = '#f0f'; g.fillRect(e.x - 6, e.y - 20, 12, 20); return 0; }
    if (!(e.h > 0)) return 0;
    const H = e.h, W = H * fr.w / fr.h;
    const dress = hero && (!e.companion || e.gearVis) && !e.down ? makeDress(e, fr, H, flipX, !!cl) : null;   // доспех видно и на героях других игроков
    g.save();
    g.globalAlpha = alpha;

    // упавший герой: лежит, серый, кольцо подъёма
    if (hero && e.down) {
      if (cl) {
        g.translate(e.x, e.y);
        if (flipX) g.scale(-1, 1);
        curFilter = 'grayscale(0.6) brightness(0.85)';
        g.imageSmoothingEnabled = true; g.imageSmoothingQuality = 'high';
        drawClip(g, an, cl, H);
        curFilter = '';
      } else {
        g.translate(e.x, e.y - 6); g.rotate(Math.PI / 2 * (Math.cos(e.face) >= 0 ? 1 : -1));
        curFilter = 'grayscale(0.8) brightness(0.8)';
        outlinedWhole(g, fr.img, -W / 2, -H * 0.5, W, H);
        curFilter = '';
      }
      g.restore();
      if (e.reviveT > 0) {
        g.save(); g.strokeStyle = '#6dff8b'; g.lineWidth = 3;
        g.beginPath(); g.arc(e.x, e.y - 30, 12, -Math.PI / 2, -Math.PI / 2 + U.TAU * (e.reviveT / SA.World.REVIVE_TIME)); g.stroke(); g.restore();
      }
      return 0;
    }

    g.translate(snap(e.x), snap(e.y - jump));
    if (scale !== 1) g.scale(scale, scale);
    const pose = hero && e.weapon && !(dash && dash.roll && !dash.flick) && !(cl && cl.clip.hw) ? weaponPose(e) : null;  // в кадрах уже есть оружие (hw) — процедурное скрываем
    const weaponBehind = pose && e.dir === 'up';

    // флик: героя уже перенесло — от старого места к новому тают три бледных силуэта (тот же кадр из кэша)
    if (dash && dash.flick) {
      const k = 1 - dash.t / dash.dur, dx = (dash.x0 - e.x) / scale, dy = (dash.y0 - e.y) / scale, pv = fr.pivot || [0.5, 0.94];
      for (let i = 3; i >= 1; i--) {
        const f = i / 4;
        g.save(); g.globalAlpha = alpha * 0.35 * (1 - k) * (1.15 - f * 0.6);
        g.translate(dx * f, dy * f);
        outlinedWhole(g, fr.img, -W * pv[0], -H * pv[1], W, H);
        g.restore();
      }
    }
    // кувырок: полный оборот сжатого корпуса + шлейф
    if (dash && dash.roll && !dash.flick) {
      const k = 1 - dash.t / dash.dur, sgn = Math.cos(dash.a) >= 0 ? 1 : -1;
      for (let i = 2; i >= 1; i--) {
        g.save(); g.globalAlpha = alpha * (0.12 * i);
        g.translate(-Math.cos(dash.a) * 10 * i, -Math.sin(dash.a) * 10 * i - H * 0.4);
        g.rotate(sgn * k * U.TAU - sgn * 0.5 * i); g.scale(0.72, 0.72);
        g.drawImage(fr.img, -W / 2, -H * 0.5, W, H); g.restore();
      }
      g.translate(0, -H * 0.4); g.rotate(sgn * k * U.TAU); g.scale(0.72, 0.72);
      g.imageSmoothingEnabled = true; g.imageSmoothingQuality = 'high';
      curDress = dress;
      outlinedWhole(g, fr.img, -W / 2, -H * 0.5, W, H);
      curDress = null;
      g.restore();
      return H;
    }

    // наклон корпуса при атаке и выпад
    let lx = 0, ly = 0, sqx = 1, sqy = 1;
    if (pose && (e.swing > 0 || e.shot > 0)) { lx = Math.cos(e.face) * 2.5; ly = Math.sin(e.face) * 1.2; }
    if (hero && e.atk) {
      const k = Math.min(1, e.atk.t / e.atk.dur), heavy = HEAVY[e.atk.kind], A = e.atk.a;
      const L = Math.sin(k * Math.PI) * (heavy ? 5 : e.atk.kind === 'stab' || e.atk.kind === 'thrust' ? 4 : 2.5);
      lx = Math.cos(A) * L; ly = Math.sin(A) * L * 0.5;
      if (heavy && k > 0.7 && k < 0.95) { sqx = 1.07; sqy = 0.93; }
      if (e.atk.kind === 'burst' || e.atk.kind === 'shoot' || e.atk.kind === 'pierce') { const q = (e.atk.t % 0.11) / 0.11; lx -= Math.cos(A) * (1 - q) * 1.5; }
    }
    if (hero && e.chargeT > 0 && !e.atk) {
      const f = Math.min(1, e.chargeT / SA.DATA.sys.chargeTime);
      lx = -Math.cos(e.face) * 2 * f + (Math.random() - 0.5) * 2.2 * f; ly = (Math.random() - 0.5) * 1.2 * f;
    }
    // Враги и боссы двигаются кодом поверх готового кадра: только сдвиг, поворот и растяжение холста
    // (кадр в кэше тот же — новых запеканий и размеров нет).
    const foe = e.kind === 'enemy' && !e.dead, mob = foe && !e.isBoss && !e.decoyOf;   // иллюзии босса замахиваются вместе с ним
    const back = e.dir === 'right' ? 1 : e.dir === 'left' ? -1 : 0;   // куда смотрит спрайт сбоку
    let rot = 0, flash = 0, trail = null;
    if (foe) {
      const K = mob ? 1 : 0.5;   // у боссов свои клипы атак — замах и выпад сдержаннее
      // Замах — единственный сигнал атаки, «сейчас ударит» (SA.AI.cue): корпус прижимается к земле и откидывается назад,
      // за WIND_MIN до удара мелко дрожит и вспыхивает по контуру. Вид один для всех приёмов: ни куда, ни чем — не выдаёт.
      if (e.windT > 0 && !(e.spawnT > 0)) {
        const WF = SA.AI.WIND_MIN, k = ease(U.clamp(1 - e.windT / Math.max(WF, e.windD || WF), 0, 1)), q = U.clamp(1 - e.windT / WF, 0, 1);
        sqx *= 1 + 0.11 * k * K; sqy *= 1 - 0.13 * k * K; rot -= back * 0.09 * k * K;
        lx += Math.sin(t * 58) * 0.8 * q;
        flash = q <= 0 ? 0 : q < 0.12 ? q / 0.12 : q < 0.42 ? 1 : Math.max(0, 1 - (q - 0.42) / 0.33);
      }
      // удар: выпад вперёд с растяжением, сразу за ним — отдача назад; стрелков и магов выстрел отбрасывает назад
      if (e.strikeT > 0) {
        const j = U.clamp(1 - e.strikeT / 0.22, 0, 1), u = (j - 0.25) / 0.75, a = e.atkA || 0;
        const L = (j < 0.25 ? ease(j / 0.25) : (1 - u) * Math.cos(u * 3.93)) * K;
        const kick = mob && e.def && (e.def.ai === 'caster' || e.def.ai === 'shooter') ? -0.6 : 1;
        lx += Math.cos(a) * L * 8 * kick; ly += Math.sin(a) * L * 4 * kick;
        sqx *= 1 - 0.05 * L; sqy *= 1 + 0.07 * L; rot += back * 0.06 * L;
      }
    }
    if (mob) {
      // получил удар — вздрагивает: отшатывается от цели и на миг сжимается
      if (e.hurt > 0) { const f = Math.min(1, e.hurt / 0.12), a = e.face || 0; lx -= Math.cos(a) * 2.6 * f; ly -= Math.sin(a) * 1.3 * f; sqx *= 1 + 0.07 * f; sqy *= 1 - 0.09 * f; rot -= back * 0.07 * f; }
      // рывок: вытянут и наклонён по ходу, позади шлейф; прыжок: вытянут на взлёте и перед приземлением
      if (e.state === 'dash') { const c = Math.cos(e.atkA || 0); sqx *= 1.1; sqy *= 0.93; rot += c * 0.16; trail = [c, Math.sin(e.atkA || 0)]; }
      else if (jump > 0 && e.jumpDur > 0) { const v = Math.abs(Math.cos(U.clamp(1 - e.jumpT / e.jumpDur, 0, 1) * Math.PI)); sqx *= 1 - 0.07 * v; sqy *= 1 + 0.1 * v; }
      // покой: дышит — корпус чуть растёт и опадает, ступни на месте
      else if (!e.moving && !(e.windT > 0) && !(e.strikeT > 0) && !(e.status && e.status.stun > 0)) { const br = Math.sin(t * 2.3 + (e.walkT || 0) * 1.7); sqx *= 1 - 0.012 * br; sqy *= 1 + 0.024 * br; }
    }
    const moving = e.moving || (dash && !dash.roll);
    // фильтры (вспышка удара, уязвимость босса, щит, скин, оттенок) — в запечённом кадре, без ctx.filter каждый кадр
    if (e.hurt > 0) curFilter = 'brightness(2.4) saturate(0.4)';
    else if (e.isBoss && e.vulnTime > 0) curFilter = 'brightness(1.35)';
    else if (hero && e.guardTime > 0) curFilter = 'brightness(1.25) sepia(0.3)';
    else curFilter = e.skin || e.filter || '';   // скин героя, оттенок жителя хаба
    g.imageSmoothingEnabled = true; g.imageSmoothingQuality = 'high';
    let bob = 0;
    const side = e.dir === 'left' || e.dir === 'right';
    const lean = (e.dir === 'right' ? 1 : e.dir === 'left' ? -1 : 0) * (flipX ? -1 : 1);
    // фаза шага: у героя медленнее, у врагов чуть быстрее; на касании земли у героя и тяжёлых врагов — облачко пыли
    const stepPhase = e.walkT * (hero ? 9 : 10);
    if (moving && !dash && !jump && !e.isBoss && (hero || (e.def && (e.def.ai === 'guard' || e.def.ai === 'tank')))) {
      const step = Math.floor(stepPhase / Math.PI);
      if (e._step !== undefined && step !== e._step && r.fx.length < 300) {
        for (let i = 0; i < 2; i++) r.fx.push({ kind: 'p', t: 0, x: e.x + (Math.random() - 0.5) * e.r, y: e.y, vx: (Math.random() - 0.5) * 30, vy: -12 - Math.random() * 10, color: 'rgba(225,215,195,0.55)', life: 0.35, size: 2.2 + Math.random() * 1.5, puff: true, drag: 0.88, grav: 0 });
      }
      e._step = step;
    }
    // накидка за спиной (в несмещённой системе координат спрайта: кадры героев не зеркалятся)
    const gv = hero && e.gearVis, wearing = gv && (gv.armor || gv.helmet);
    const gearAt = (ph, b) => { g.save(); if (flipX) g.scale(-1, 1); drawGear(g, e, fr, H, b, ph); g.restore(); };
    const walkStatic = !cl && !e.isBoss && !fr.single && moving;
    // шаг врага — в такт скорости: фаза идёт от walkT (быстрее враг — чаще шаг), размах — от скорости и веса
    const stepAmp = mob ? U.clamp((e.speed || 105) / 105, 0.8, 1.25) * (e.def && (e.def.ai === 'guard' || e.def.ai === 'tank') ? 1.15 : 1) : 1;
    // Корпус в текущей позе. Шлейф рывка и вспышка замаха выводят его ещё раз — тот же готовый кадр из кэша.
    const paint = () => {
      let b = 0;
      if (cl) {
        // босс без клипа ходьбы: покачивание на кадрах покоя, как у старого спрайта
        if (e.isBoss && moving && cl.name === 'idle') { b = -Math.abs(Math.sin(e.walkT * 6)) * 3; g.translate(0, b); g.rotate(Math.sin(e.walkT * 6) * 0.03); }
        drawClip(g, an, cl, H);
      } else if (e.isBoss || fr.single) {
        // большие однокадровые спрайты: тяжёлое покачивание вместо шагов
        b = moving ? -Math.abs(Math.sin(e.walkT * 6)) * 3 : Math.sin(t * 1.6) * 1.2;
        g.rotate(moving ? Math.sin(e.walkT * 6) * 0.03 : 0);
        outlinedWhole(g, fr.img, -W * fr.pivot[0], -H * fr.pivot[1] + b, W, H);
      } else if (moving) {
        b = drawBody(g, fr.img, W, H, fr.pivot, stepPhase, stepAmp, side, lean, wearing ? (ph) => gearAt(ph, 0) : null, mob ? 1.2 : 0);
      } else if (mob) {
        // враг на месте: дыхание — растяжением корпуса (выше), ступни не сдвигаются
        outlinedWhole(g, fr.img, -W * fr.pivot[0], -H * fr.pivot[1], W, H);
      } else {
        // покой: лёгкое дыхание (сдвиг на целые пиксели экрана — картинка остаётся чёткой)
        b = snap(Math.sin(t * 2.3 + (e.x % 7)) * 0.9);
        outlinedWhole(g, fr.img, -W * fr.pivot[0], -H * fr.pivot[1] + b, W, H);
      }
      return b;
    };
    const again = (ox, oy, posed) => { g.save(); g.translate(ox, oy); if (posed) { if (rot) g.rotate(rot); g.scale(sqx, sqy); if (flipX) g.scale(-1, 1); } paint(); g.restore(); };
    // шлейф рывка: два бледных повтора корпуса позади
    if (trail) for (let i = 2; i >= 1; i--) { g.globalAlpha = alpha * (0.36 - 0.12 * i); again(lx - trail[0] * 9 * i, ly - trail[1] * 6 * i, true); }
    g.globalAlpha = alpha;
    g.translate(lx, ly);
    if (rot) g.rotate(rot);
    if (sqx !== 1 || sqy !== 1) g.scale(sqx, sqy);
    if (flipX) g.scale(-1, 1);
    if (weaponBehind) { g.save(); if (flipX) g.scale(-1, 1); drawWeapon(g, e, pose, H, 0); g.restore(); }
    if (wearing && !walkStatic) gearAt('back', cl ? 0 : snap(Math.sin(t * 2.3 + (e.x % 7)) * 0.9));
    curDress = dress;
    if (flash > 0) {
      // Вспышка замаха по контуру: готовый кадр ещё раз со сдвигом в четыре стороны в режиме сложения — из-под корпуса
      // выступает светлая кайма (без фильтров и новых запеканий); под ней — ореол (windGlow); после корпуса — лёгкий отсвет на нём самом.
      const d = OUTLINE * 2.5, pv = fr.pivot || [0.5, 0.94], gw = W * 1.6, gh = H * 1.1;
      g.save(); g.globalCompositeOperation = 'lighter'; g.globalAlpha = alpha * flash * 0.8;
      g.drawImage(windGlow(), W * (0.5 - pv[0]) - gw / 2, -H * (pv[1] - 0.5) - gh / 2, gw, gh);
      g.globalAlpha = alpha * flash;
      for (const o of RIM) { again(o[0] * d, o[1] * d); again(o[0] * d, o[1] * d); }
      g.restore();
    }
    if (flash > 0) { again(0, 0); g.save(); g.globalCompositeOperation = 'lighter'; g.globalAlpha = alpha * flash * 0.4; paint(); g.restore(); }
    else bob = paint();
    curFilter = ''; curDress = null;
    if (pose && !weaponBehind) { if (flipX) g.scale(-1, 1); drawWeapon(g, e, pose, H, bob); }
    if (pose && hero && !e.companion && e.weapon && !pose.hidden) {
      const hd = HAND[e.dir] || HAND.down, L = (WSIZE[pose.cls] || 30) * 0.8;
      SA.WeaponFX.auraEmit(r, e.weapon.el, e.x + hd[0] + Math.cos(pose.a) * L, e.y - jump + hd[1] * H + Math.sin(pose.a) * L);
    }
    g.restore();
    return H * scale;
  }

  // Питомец: кадр клипа ходьбы, покоя или действия; ноги в (0, 0). false — клипов нет.
  function drawPetClip(r, g, pet, t, H) {
    const key = 'pet_' + pet.def.file, an = A.hasAnim(key) ? A.anim(key) : null;
    if (!an) return false;
    const S = pet._anim || (pet._anim = {}), C = an.def.clips;
    if (pet.flash > 0 && C.act && !S.act) S.act = t || 1e-6;
    let cl = null;
    if (S.act) {
      const c = C.act, i = Math.floor((t - S.act) * c.fps);
      if (i < c.frames.length) cl = { clip: c, i }; else if (!(pet.flash > 0)) S.act = 0;
    }
    if (!cl) {
      const c = pet.moving || !C.idle || pet.hover ? C.walk : C.idle;
      if (!c) return false;
      cl = { clip: c, i: Math.floor(t * c.fps) % c.frames.length };
    }
    zNow = r.entScale || r.cam.zoom * r.dpr; tNow = t;
    curFilter = '';
    if (cl.clip.faces === 'l') g.scale(-1, 1);
    drawClip(g, an, cl, H);
    return true;
  }

  return { draw, drawCorpse, downClip, foeSprites, drawPetClip, prefetch, clearCache, cacheInfo: () => ({ frames: cache.size, mb: Math.round(cacheBytes / 1e6) }) };
})();
