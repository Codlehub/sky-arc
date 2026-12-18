// Поведение обычных и элитных врагов. Боссы — в bosses.js.
// Каждый тип: подход по полю потока (никогда не упирается в стену), замах, приём из своего набора, окно уязвимости.
// Зоны урона создаются как обычно (по ним уворачиваются союзники), но не рисуются до удара.
// Единственный сигнал атаки — замах на теле врага (cue): говорит, КОГДА ударит, но не куда и не чем.
SA.AI = (function () {
  const U = SA.U;
  const pace = (w) => w.D.sys.pace || {};

  // ---------------- замах ----------------
  // e.windT — сколько секунд осталось до удара, e.windD — вся длина замаха. Вид один для всех приёмов: корпус сжимается,
  // за WIND_MIN до удара — светлая вспышка по контуру и тихий звук (рисует SA.Anim; гостям кооператива уходит в снимке).
  // Короче WIND_MIN подготовка удара не бывает; у приёмов стражей замах тянется не дольше WIND_MAX (начинается позже).
  const WIND_MIN = 0.35, WIND_MAX = 0.9;
  function cue(w, e, t) {
    if (e.dead) return;
    e.windT = e.windD = Math.max(0.05, t); e.windFx = false;
  }
  // Удар отменён (враг погиб на замахе): зона исчезает, не сработав.
  function dropZone(z) { if (z && z.t > 0) { z.t = 0; z.active = 0; z.dmg = 0; z.fx = null; } }

  // Наборы приёмов по типу поведения (если у вида в enemies.json нет своего списка moves).
  const DEFAULT_MOVES = {
    caster: ['fan', 'ring', 'homing'],
    shooter: ['aimed', 'burst3', 'snipe'],
    dasher: ['dash', 'dash2', 'leap'],
    ambusher: ['dash', 'blink', 'trap'],
    guard: ['thrust', 'bash', 'slam'],
    tank: ['sweep', 'slam', 'rock'],
  };

  function makeEnemy(world, typeId, x, y, opts) {
    opts = opts || {};
    const D = world.D, def = D.enemies[typeId], sc = D.enemyScaling, DF = D.sys.difficulty || {};
    const L = world.level ? world.level.lvl : 1;
    const elite = !!opts.elite;
    // пати из N героев: HP обычных врагов × (1 + 0.4·(N−1)); урон не растёт
    const party = world.heroes ? world.heroes.length : 1;
    const hpMul = (1 + sc.hpPerLevel * (L - 1)) * (elite ? sc.eliteHp : 1) * (opts.hpMul || 1) * (1 + 0.4 * (party - 1)) * world.mod.hp * (DF.hp || 1);
    const dmgMul = (1 + sc.dmgPerLevel * (L - 1)) * (elite ? sc.eliteDmg : 1) * world.mod.dmg * (DF.dmg || 1);
    const scale = (elite ? sc.eliteScale : 1) * (opts.scale || 1);
    const e = {
      kind: 'enemy', type: typeId, def, name: opts.name || ((elite ? SA.T('Страж: ') : '') + def.name), sprite: def.sprite, tint: def.tint || null,
      x, y, r: Math.round(def.r * scale), h: Math.round(def.h * scale), elite, reachOnly: true,
      hp: Math.round(def.hp * hpMul), maxHp: Math.round(def.hp * hpMul), dmgMul, el: def.el,
      speed: def.speed * 1.3 * (pace(world).enemy || 1), face: Math.PI / 2, dir: 'down', walkT: Math.random() * 3,
      state: 'idle', stateT: 0, atkCd: 0.8 + Math.random() * 1.0, contactCd: 0,
      status: {}, vulnTime: 0, shieldTime: 0, invuln: 0, front: def.front || 0, hurt: 0,
      spawnT: opts.noSpawnAnim ? 0 : 0.9, summoned: !!opts.summoned, alpha: 1,
      xp: def.xp * (1 + sc.xpPerLevel * (L - 1)) * (elite ? 3 : 1),
      coins: def.coins.map((c) => Math.round(c * (1 + sc.coinsPerLevel * (L - 1)) * (elite ? 2.5 : 1))),
      moves: (def.moves || DEFAULT_MOVES[def.ai] || ['dash']).filter((m) => MOVES[m]), lastMoves: [], jumpT: 0, jumpDur: 0,
    };
    if (!e.moves.length) e.moves = ['dash'];
    return e;
  }

  const dirFromAngle = (a) => {
    const c = Math.cos(a), s = Math.sin(a);
    return Math.abs(c) > Math.abs(s) * 1.05 ? (c > 0 ? 'right' : 'left') : (s > 0 ? 'down' : 'up');
  };

  function target(world, e) { return world.targetFor(e); }

  // Шаг к цели: напрямую при видимости и близости, иначе по полю потока.
  function approach(world, e, tx, ty, speed, dt, away) {
    const d = U.dist(e.x, e.y, tx, ty);
    let dx, dy;
    if (away) {
      const a = U.angTo(tx, ty, e.x, e.y); dx = Math.cos(a); dy = Math.sin(a);
    } else if (d < 90 && world.nav.los(e.x, e.y, tx, ty)) {
      dx = (tx - e.x) / d; dy = (ty - e.y) / d;
    } else {
      const f = (e.r >= 14 ? world.flowBig : world.flowSmall).dir(e.x, e.y);
      if (f) { dx = f[0]; dy = f[1]; } else { dx = (tx - e.x) / (d || 1); dy = (ty - e.y) / (d || 1); }
    }
    // лёгкое расталкивание соседей, чтобы не слипались
    for (const o of world.enemies) {
      if (o === e || o.dead) continue;
      const od = U.dist(e.x, e.y, o.x, o.y), min = e.r + o.r + 8;
      if (od < min) {
        const k = 1.6 * (1 - od / min) + 0.4;
        if (od > 0.01) { dx += (e.x - o.x) / od * k; dy += (e.y - o.y) / od * k; }
        else { dx += Math.cos(e.walkT * 7) * k; dy += Math.sin(e.walkT * 7) * k; }
      }
    }
    const l = Math.hypot(dx, dy) || 1;
    world.nav.move(e, dx / l * speed * dt, dy / l * speed * dt);
    e.walkT += dt * Math.sqrt(Math.max(20, speed) / 60);
    e.moving = true;
  }
  // Обход цели по кругу на дистанции want: враг не стоит столбом — кружит, меняет направление, держит дистанцию.
  function orbit(world, e, tg, d, want, speed, dt) {
    e.orbT = (e.orbT || 0) - dt;
    if (e.orbT <= 0 || !e.orbDir) { e.orbT = 1.1 + Math.random() * 1.8; e.orbDir = Math.random() < 0.5 ? -1 : 1; }
    const a = U.angTo(tg.x, tg.y, e.x, e.y), ta = a + e.orbDir * Math.PI / 2;
    const err = U.clamp((d - want) / Math.max(30, want), -1, 1);   // > 0 — далеко, < 0 — близко
    let dx = Math.cos(ta) - Math.cos(a) * err * 1.4, dy = Math.sin(ta) - Math.sin(a) * err * 1.4;
    const l = Math.hypot(dx, dy) || 1;
    if (!world.nav.move(e, dx / l * speed * dt, dy / l * speed * dt)) { e.orbDir = -e.orbDir; e.orbT = 0.8; }
    e.walkT += dt * Math.sqrt(Math.max(20, speed) / 60);
    e.moving = true;
  }

  function fireFan(world, e, a, n, spread, speed, dmg, opts) {
    opts = opts || {};
    for (let i = 0; i < n; i++) {
      const t = n === 1 ? 0 : i / (n - 1) - 0.5;
      const aa = a + U.deg(spread) * t;
      world.projectiles.push({
        owner: 'enemy', x: e.x + Math.cos(aa) * (e.r + 4), y: e.y - 14 + Math.sin(aa) * (e.r + 4), vx: Math.cos(aa) * speed, vy: Math.sin(aa) * speed,
        r: opts.r || 6, life: opts.life || 2.6, dmg, color: opts.color || elColor(world, e.el), kind: opts.kind || 'orb', ghost: !!opts.ghost,
        accel: opts.accel || 0, spin: opts.spin || 0, slow: opts.slow || 0, homing: opts.homing || 0, homeT: opts.homeT || 0, el: e.el,
      });
    }
  }
  const elColor = (world, el) => (world.D.elements[el] ? world.D.elements[el].color : '#ff5c5c');

  // ---------------- библиотека приёмов ----------------
  // reach — с какой дистанции приём начинается; wk — множитель замаха; start — при начале замаха (зоны, срабатывающие в конце);
  // release — в конце замаха. Урон: atk.dmg вида × множитель приёма.
  const dmgOf = (e, k) => e.def.atk.dmg * e.dmgMul * (k || 1);
  const projSp = (w, e, k) => (e.def.atk.speed || 125) * (pace(w).enemyProj || 1) * (k || 1);
  function zone(w, e, shape, t, k, extra) {
    return w.addHazard(Object.assign({ owner: 'enemy', color: 'red', shape, t, active: 0.15, dmg: dmgOf(e, k), el: e.el }, extra || {}));
  }
  // Невидимая подсказка для ИИ союзников: куда сейчас ударят (урона не наносит).
  function hint(w, shape, t) { w.addHazard({ owner: 'enemy', telegraphOnly: true, shape, t, active: 0 }); }
  const later = (w, e, t, fn) => w.after(t, () => { if (!e.dead && !e.status.stun) fn(); });
  // Точка рядом с героем на полу текущей комнаты (не в стене и не за закрытой дверью).
  function floorNear(w, x, y, r) {
    const nav = w.nav;
    return nav.nearestFree(x, y, r || 8, 30, (px, py) => nav.isReach(px, py) && !(nav.extraBlock && nav.extraBlock(px, py, 0)));
  }
  function startDash(w, e, a, len, speed, k, extra) {
    e.atkA = a; e.face = a; e.dashLen = len; e.dashSpeed = speed * (pace(w).dash || 1); e.dashK = k || 1; e.dashHit = false;
    e.state = 'dash'; e.stateT = len / e.dashSpeed;
    Object.assign(e, { dashTrail: false, dashKnock: 0 }, extra || {});
    w.emit('sfx', { name: 'dash' });
  }
  const dashLenTo = (e, tg, extra) => Math.min((e.def.atk.range || 160) + 40, U.dist(e.x, e.y, tg.x, tg.y) + (extra || 50));

  const MOVES = {
    // ---- снаряды ----
    fan: { reach: (e, A) => A.range || 160, wk: 1,
      start(w, e, a) { const A = e.def.atk; hint(w, { kind: 'cone', x: e.x, y: e.y, r: (A.range || 160) * 0.8, a, w: U.deg((A.spread || 60) + 10) }, e.stateT); },
      release(w, e, a) { const A = e.def.atk; fireFan(w, e, a, A.n || 5, A.spread || 60, projSp(w, e), dmgOf(e), { kind: 'petal' }); return 1.1; } },
    aimed: { reach: (e, A) => A.range || 170, wk: 1,
      release(w, e, a, tg) { const A = e.def.atk; fireFan(w, e, U.angTo(e.x, e.y, tg.x, tg.y), A.n || 3, A.spread || 28, projSp(w, e), dmgOf(e)); e.vulnTime = 0.9; return 0.9; } },
    ring: { reach: (e, A) => Math.min(A.range || 160, 150), wk: 1.1,
      release(w, e) { const off = w.rng.next() * U.TAU; for (let i = 0; i < 10; i++) fireFan(w, e, off + i / 10 * U.TAU, 1, 0, projSp(w, e, 0.8), dmgOf(e, 0.8), { r: 6, life: 2.4 }); return 1.1; } },
    spiral: { reach: (e, A) => A.range || 160, wk: 0.9,
      release(w, e, a) {
        for (let v = 0; v < 3; v++) later(w, e, v * 0.16, () => { for (let i = 0; i < 4; i++) fireFan(w, e, a + v * 0.42 + i / 4 * U.TAU, 1, 0, projSp(w, e, 0.9), dmgOf(e, 0.7), { kind: 'petal', r: 6 }); });
        return 1.3;
      } },
    homing: { reach: (e, A) => (A.range || 160) + 20, wk: 1.1,
      release(w, e, a) { for (const s of [-0.5, 0.5]) fireFan(w, e, a + s, 1, 0, projSp(w, e, 0.65), dmgOf(e, 1.1), { r: 7, life: 3.4, homing: 2.2, homeT: 2.2, kind: 'wisp' }); return 1.2; } },
    burst3: { reach: (e, A) => A.range || 170, wk: 0.8,
      release(w, e) {
        for (let i = 0; i < 3; i++) later(w, e, i * 0.16, () => { const tg = target(w, e); fireFan(w, e, U.angTo(e.x, e.y, tg.x, tg.y), 1, 0, projSp(w, e, 1.15), dmgOf(e, 0.75)); });
        e.vulnTime = 1.0; return 1.1;
      } },
    snipe: { reach: (e, A) => (A.range || 170) + 40, wk: 1.35,
      release(w, e, a, tg) { const lead = 0.25; fireFan(w, e, U.angTo(e.x, e.y, tg.x + (tg.vx || 0) * lead, tg.y + (tg.vy || 0) * lead), 1, 0, projSp(w, e, 2), dmgOf(e, 1.5), { r: 8, kind: 'arrow2' }); e.vulnTime = 1.1; return 1.0; } },
    rock: { reach: () => 210, wk: 1.1,
      release(w, e, a, tg) { fireFan(w, e, U.angTo(e.x, e.y, tg.x, tg.y), 1, 0, 150 * (pace(w).enemyProj || 1), dmgOf(e, 1.3), { r: 11, kind: 'rock', color: '#9a7b5a', life: 2 }); return 1.1; } },
    // ---- удары по земле (места удара не подсвечиваются) ----
    // after — через сколько секунд после конца подготовки срабатывает первая зона: замах тянется до неё (см. startAttack)
    mortar: { reach: () => 220, wk: 1, after: 0.75,
      release(w, e, a, tg) {
        const n = e.elite ? 3 : 2;
        for (let i = 0; i < n; i++) {
          const pt = floorNear(w, tg.x + (tg.vx || 0) * 0.5 + (w.rng.next() - 0.5) * 70, tg.y + (tg.vy || 0) * 0.5 + (w.rng.next() - 0.5) * 60);
          if (!pt) continue;
          const fly = 0.75 + i * 0.12;
          w.emit('fx', { kind: 'lob', x1: e.x, y1: e.y - e.h * 0.6, x2: pt[0], y2: pt[1], t: fly, color: elColor(w, e.el) });
          zone(w, e, { kind: 'circle', x: pt[0], y: pt[1], r: 40 }, fly, 1.1, { fx: { kind: 'quake', r: 40, color: elColor(w, e.el) } });
        }
        return 1.1;
      } },
    spikes: { reach: () => 190, wk: 0.9, after: 0.5,
      release(w, e, a, tg) {
        for (let i = 0; i < 3; i++) {
          const pt = i === 0 ? [tg.x, tg.y] : floorNear(w, tg.x + (w.rng.next() - 0.5) * 110, tg.y + (w.rng.next() - 0.5) * 90);
          if (pt) zone(w, e, { kind: 'circle', x: pt[0], y: pt[1], r: 26 }, 0.5 + i * 0.18, 0.9, { fx: { kind: 'quake', r: 26, color: elColor(w, e.el) } });
        }
        return 1.0;
      } },
    trap: { reach: () => 190, wk: 0.8,
      release(w, e, a, tg) {
        const pt = floorNear(w, tg.x, tg.y);
        if (pt) w.addHazard({ owner: 'enemy', shape: { kind: 'circle', x: pt[0], y: pt[1], r: 26 }, t: 0.35, active: 5, persist: true, tick: 0.3, tickT: 0, slow: (e.def.atk.trap || 1.4), dmg: 0, color: 'purple' });
        return 0.8;
      } },
    cloud: { reach: () => 190, wk: 1,
      release(w, e, a, tg) {
        const pt = floorNear(w, tg.x, tg.y);
        if (pt) w.addHazard({ owner: 'enemy', shape: { kind: 'circle', x: pt[0], y: pt[1], r: 44 }, t: 0.45, active: 4, persist: true, tick: 0.5, tickT: 0, dmg: dmgOf(e, 0.28), color: 'green' });
        return 1.0;
      } },
    // ---- ближний бой ----
    thrust: { reach: (e, A) => A.range || 72, wk: 1,
      start(w, e, a) { const A = e.def.atk, len = A.len || 80; e.windZone = zone(w, e, { kind: 'line', x: e.x, y: e.y, a, len, w: A.w || 26 }, e.stateT, 1, { fx: { kind: 'thrust', a, len } }); },
      release() { return 1.0; } },
    sweep: { reach: (e, A) => A.range || 64, wk: 1,
      start(w, e, a) { const A = e.def.atk, r = (A.range || 64) + 10; e.windZone = zone(w, e, { kind: 'cone', x: e.x, y: e.y, r, a, w: U.deg(A.arc || 150) }, e.stateT, 1, { fx: { kind: 'slashBig', a, r } }); },
      release() { return 1.0; } },
    slam: { reach: () => 80, wk: 1.1,
      start(w, e) { e.windZone = zone(w, e, { kind: 'circle', x: e.x, y: e.y, r: 78 }, e.stateT, 1.1, { fx: { kind: 'quake', r: 78, color: elColor(w, e.el) } }); },
      release(w) { w.emit('shake', { power: 2 }); return 1.1; } },
    // ---- рывки и прыжки ----
    dash: { reach: (e, A) => A.range || 160, wk: 1,
      start(w, e, a, tg) { e.dashLen = dashLenTo(e, tg); hint(w, { kind: 'line', x: e.x, y: e.y, a, len: e.dashLen, w: e.r * 2 + 8 }, e.stateT); },
      release(w, e, a) { startDash(w, e, a, e.dashLen, e.def.atk.dashSpeed || 320, 1); } },
    dash2: { reach: (e, A) => A.range || 160, wk: 0.9,
      start(w, e, a, tg) { e.dashLen = dashLenTo(e, tg); hint(w, { kind: 'line', x: e.x, y: e.y, a, len: e.dashLen, w: e.r * 2 + 8 }, e.stateT); },
      release(w, e, a) { e.chain = 1; startDash(w, e, a, e.dashLen, e.def.atk.dashSpeed || 320, 0.85); } },
    firedash: { reach: (e, A) => A.range || 170, wk: 1,
      start(w, e, a, tg) { e.dashLen = dashLenTo(e, tg, 70); hint(w, { kind: 'line', x: e.x, y: e.y, a, len: e.dashLen, w: e.r * 2 + 8 }, e.stateT); },
      release(w, e, a) { startDash(w, e, a, e.dashLen, e.def.atk.dashSpeed || 320, 1, { dashTrail: true, trailT: 0 }); } },
    bash: { reach: () => 110, wk: 0.7,
      release(w, e, a, tg) { startDash(w, e, U.angTo(e.x, e.y, tg.x, tg.y), Math.min(90, U.dist(e.x, e.y, tg.x, tg.y) + 20), 380, 1.1, { dashKnock: 46 }); } },
    charge: { reach: () => 240, wk: 1.3,
      start(w, e, a) { hint(w, { kind: 'line', x: e.x, y: e.y, a, len: 260, w: e.r * 2 + 10 }, e.stateT); },
      release(w, e, a) { startDash(w, e, a, 260, Math.max(320, e.def.atk.dashSpeed || 0), 1.4, { dashKnock: 30 }); } },
    leap: { reach: () => 200, wk: 0.8,
      release(w, e, a, tg) {
        const pt = floorNear(w, tg.x + (tg.vx || 0) * 0.3, tg.y + (tg.vy || 0) * 0.3, e.r) || [tg.x, tg.y];
        const dur = 0.55;
        e.state = 'leap'; e.stateT = dur; e.jumpT = dur; e.jumpDur = dur;
        e.leapVx = (pt[0] - e.x) / dur; e.leapVy = (pt[1] - e.y) / dur; e.face = U.angTo(e.x, e.y, pt[0], pt[1]);
        hint(w, { kind: 'circle', x: pt[0], y: pt[1], r: 56 }, dur);
        w.emit('sfx', { name: 'dash' });
      } },
    // скачок за спину и удар: один замах на всё — скачок в его середине, вспышка и удар уже на новом месте
    blink: { reach: () => 220, wk: 0.8, after: WIND_MIN,
      release(w, e, a, tg) {
        const ba = U.angTo(e.x, e.y, tg.x, tg.y);
        const pt = floorNear(w, tg.x + Math.cos(ba) * 44, tg.y + Math.sin(ba) * 44, e.r);
        if (pt) {
          w.emit('fx', { kind: 'poof', x: e.x, y: e.y - e.h * 0.5, color: elColor(w, e.el) });
          e.x = pt[0]; e.y = pt[1];
          w.emit('fx', { kind: 'poof', x: e.x, y: e.y - e.h * 0.5, color: elColor(w, e.el) });
        }
        const sa = U.angTo(e.x, e.y, tg.x, tg.y);
        e.face = sa;
        // удар через after после скачка (было 0,32 с — поднято до минимума замаха); погиб до удара — удара нет
        e.windZone = zone(w, e, { kind: 'cone', x: e.x, y: e.y, r: 58, a: sa, w: U.deg(140) }, WIND_MIN, 1.1, { fx: { kind: 'slashBig', a: sa, r: 58 } });
        return 1.0;
      } },
  };

  // Выбор приёма: только доступные с текущей дистанции; один и тот же не чаще двух раз подряд.
  function pickMove(w, e, d) {
    const A = e.def.atk;
    let list = e.moves.filter((m) => d <= MOVES[m].reach(e, A));
    if (!list.length) return null;
    const lm = e.lastMoves;
    if (lm.length >= 2 && lm[0] === lm[1] && list.length > 1) list = list.filter((m) => m !== lm[0]);
    return w.rng.pick(list);
  }
  const maxReach = (e) => Math.max(...e.moves.map((m) => MOVES[m].reach(e, e.def.atk)));

  function update(world, e, dt) {
    if (e.dead) { if (e.windZone) { dropZone(e.windZone); e.windZone = null; } return; }   // погиб на замахе — удара не будет
    if (e.spawnT > 0) { e.spawnT -= dt; if (e.spawnT <= 0) e.spawnT = 0; return; }
    const s = e.status;
    for (const k of ['burn', 'wet', 'slow', 'toxin', 'curse', 'mark', 'corrupt', 'ccImmune', 'stun', 'exposed', 'sunder']) if (s[k] > 0) s[k] -= dt;
    if (e.def.traits && e.def.traits.includes('enrage') && e.hp < e.maxHp * 0.5) enrage(world, e);   // кабан: ранен — в ярости
    if ((s.burn > 0 || s.toxin > 0) && (e.dotT = (e.dotT || 0) + dt) >= 1) {
      e.dotT = 0;
      const dot = Math.round((s.burn > 0 ? s.burnDps * s.burnStacks : 0) + (s.toxin > 0 ? s.toxinDps * s.toxinStacks : 0));
      if (dot > 0) { e.hp -= dot; world.emit('dmg', { x: e.x, y: e.y - e.h, v: dot, color: s.burn > 0 ? '#ff9a4a' : '#9be22d', small: true }); if (e.hp <= 0) { world.killEnemy(e); return; } }
    }
    e.hurt = Math.max(0, e.hurt - dt);
    e.vulnTime = Math.max(0, e.vulnTime - dt);
    e.shieldTime = Math.max(0, e.shieldTime - dt);
    e.invuln = Math.max(0, e.invuln - dt);
    e.contactCd = Math.max(0, e.contactCd - dt);
    e.atkCd -= dt;
    e.strikeT = Math.max(0, (e.strikeT || 0) - dt);   // выпад в момент удара (анимация)
    // замах: в состоянии 'windup' идёт вместе с подготовкой (ниже), иначе — по своим часам (страж, босс, отложенный удар)
    if (e.windT > 0) {
      if (e.state !== 'windup' && (e.windT -= dt) <= 0) { e.windT = 0; e.strikeT = 0.22; e.atkA = e.face; }   // удар по своим часам — выпад по взгляду
      if (!e.windFx && e.windT > 0 && e.windT <= WIND_MIN + 0.02) { e.windFx = true; world.emit('sfx', { name: 'e_wind' }); }
    }
    e.moving = false;

    if (e.isBoss) { SA.Bosses.update(world, e, dt); return; }
    if (e.decoyOf) { decoyUpdate(world, e, dt); return; }
    if (s.stun > 0 && e.state !== 'leap') {
      // оглушён на замахе: подготовка стоит, и зона его удара ждёт вместе с ним (замах и удар не расходятся)
      if (e.state === 'windup' && e.windZone && e.windZone.t > 0) e.windZone.t += dt;
      return;
    }
    if (e.def.sig && e.state === 'idle' && SA.Guards.update(world, e, dt)) return;

    const tg = target(world, e);
    e.tgt = tg;
    const d = U.dist(e.x, e.y, tg.x, tg.y);
    const speed = e.speed * (s.slow > 0 ? 1 - (s.slowPct || 0.3) : 1) * world.wx.enemySpeed;
    const A = e.def.atk;
    const toT = U.angTo(e.x, e.y, tg.x, tg.y);
    const air = e.state === 'dash' || e.state === 'leap';

    // контактный урон любому герою пати
    if (e.contactCd <= 0 && !air) {
      for (const h of world.heroes) if (!h.down && U.dist(e.x, e.y, h.x, h.y) < e.r + h.r) { if (world.damageHero(h, e.def.dmg * e.dmgMul, e)) { e.contactCd = 1.0; break; } }
    }

    // расталкивание, чтобы враги не стояли друг в друге
    if (!air) {
      let px = 0, py = 0;
      for (const o of world.enemies) {
        if (o === e || o.dead || o.isBoss) continue;
        const od = U.dist(e.x, e.y, o.x, o.y), min = e.r + o.r + 6;
        if (od < min) { const k = (1 - od / min); if (od > 0.01) { px += (e.x - o.x) / od * k; py += (e.y - o.y) / od * k; } else { px += Math.cos(e.walkT * 9) * k; py += Math.sin(e.walkT * 9) * k; } }
      }
      if (px || py) world.nav.move(e, px * 40 * dt, py * 40 * dt);
    }

    e.stateT -= dt;
    switch (e.state) {
      case 'idle': {
        const ai = e.def.ai, ranged = ai === 'caster' || ai === 'shooter', heavy = ai === 'guard' || ai === 'tank';
        const want = ai === 'shooter' ? A.range * 0.7 : ai === 'caster' ? A.range * 0.75 : 0;
        if (ranged && d < want * 0.6) approach(world, e, tg.x, tg.y, speed, dt, true);
        else if (d > Math.max(want, (A.range || 60) * (heavy ? 0.85 : 0.9)) || !world.nav.los(e.x, e.y, tg.x, tg.y)) approach(world, e, tg.x, tg.y, speed * (e.hidden ? 1.2 : 1), dt);
        // на своей дистанции не стоит: маги и стрелки кружат вокруг героя, бойцы обходят его, выбирая момент
        else if (ranged) orbit(world, e, tg, d, want, speed * 0.75, dt);
        else if (e.atkCd > 0.3) orbit(world, e, tg, d, Math.max(36, (A.range || 60) * 0.8), speed * (heavy ? 0.35 : 0.6), dt);
        if (ai === 'guard' || ai === 'tank') e.face = turnTo(e.face, toT, 2.2 * dt);
        else e.face = toT;
        if (ai === 'ambusher') { e.hidden = e.atkCd > 0.3; e.alpha = e.hidden ? 0.35 : 1; }
        if (e.atkCd <= 0 && d < maxReach(e) && (world.nav.los(e.x, e.y, tg.x, tg.y) || d < 50)) {
          const m = pickMove(world, e, d);
          if (m) startAttack(world, e, toT, m);
        }
        break;
      }
      case 'windup':
        if (e.def.ai === 'guard' || e.def.ai === 'tank') e.face = turnTo(e.face, toT, 0.6 * dt);
        e.windT = Math.max(0, e.stateT) + (MOVES[e.move].after || 0);
        if (e.stateT <= 0) releaseAttack(world, e);
        break;
      case 'dash': {
        const moved = world.nav.move(e, Math.cos(e.atkA) * e.dashSpeed * dt, Math.sin(e.atkA) * e.dashSpeed * dt);
        if (!e.dashHit) for (const h of world.heroes) if (!h.down && U.dist(e.x, e.y, h.x, h.y) < e.r + h.r + 6) {
          if (world.damageHero(h, dmgOf(e, e.dashK), e)) {
            e.dashHit = true;
            if (e.dashKnock) world.nav.move(h, Math.cos(e.atkA) * e.dashKnock, Math.sin(e.atkA) * e.dashKnock);
            break;
          }
        }
        // огненный след: горящие пятна на пути
        if (e.dashTrail && (e.trailT -= dt) <= 0) {
          e.trailT = 0.07;
          world.addHazard({ owner: 'enemy', shape: { kind: 'circle', x: e.x, y: e.y, r: 16 }, t: 0.05, active: 2.4, persist: true, tick: 0.5, tickT: 0.2, dmg: dmgOf(e, 0.3), color: 'red' });
        }
        if (e.stateT <= 0 || !moved) {
          if (e.def.ai === 'ambusher' && A.trap && !e.chain) {
            world.addHazard({ owner: 'enemy', shape: { kind: 'circle', x: e.x, y: e.y, r: 20 }, t: 0.6, active: 4, persist: true, tick: 0.3, tickT: 0, slow: A.trap, dmg: 0, color: 'purple' });
          }
          // вторая часть двойного рывка: короткий замах (было 0,28 с — поднято до минимума) и снова к цели
          if (e.chain > 0) { e.chain--; e.state = 'windup'; e.stateT = WIND_MIN; cue(world, e, e.stateT); e.atkA = toT; e.face = toT; e.move = 'dash'; e.dashLen = dashLenTo(e, tg); e.dashKFor = 0.85; break; }
          e.state = 'recover'; e.stateT = 0.8; e.vulnTime = e.dashHit ? 0 : 1.0;
          if (!e.dashHit) world.emit('dmg', { x: e.x, y: e.y - e.h, v: SA.T('Промах!'), color: '#9ad1ff', small: true });
        }
        break;
      }
      case 'leap': {
        world.nav.move(e, e.leapVx * dt, e.leapVy * dt);
        e.jumpT -= dt;
        if (e.jumpT <= 0) {
          e.jumpT = 0; e.jumpDur = 0;
          zone(world, e, { kind: 'circle', x: e.x, y: e.y, r: 56 }, 0.01, 1.2, { fx: { kind: 'quake', r: 56, color: elColor(world, e.el) } });
          world.emit('shake', { power: 2 });
          e.state = 'recover'; e.stateT = 0.9; e.vulnTime = 0.8;
        }
        break;
      }
      case 'recover':
        // после удара — отходит назад (ближний бой) или уходит в сторону (дальний), а не стоит на месте
        if (e.stateT > 0.1 && e.strikeT <= 0) {
          if (e.def.ai === 'caster' || e.def.ai === 'shooter') orbit(world, e, tg, d, A.range * 0.75, speed * 0.55, dt);
          else if (d < (A.range || 60) * 1.4) approach(world, e, tg.x, tg.y, speed * 0.45, dt, true);
        }
        if (e.stateT <= 0) { e.state = 'idle'; e.atkCd = (A.cd || 2.2) * (pace(world).enemyCd || 1) * (0.8 + Math.random() * 0.4) * (e.cdMul || 1); }
        break;
    }
    e.dir = dirFromAngle(e.face);
  }

  function turnTo(a, b, maxStep) { return a + U.clamp(U.angDiff(a, b), -maxStep, maxStep); }

  function startAttack(world, e, a, m) {
    const A = e.def.atk, M = MOVES[m];
    e.state = 'windup'; e.stateT = Math.max(WIND_MIN, (A.windup || 0.7) * (M.wk || 1)); e.atkA = a; e.hidden = false; e.alpha = 1;
    e.move = m; e.windZone = null;
    // замах — до настоящего удара: у мортиры, шипов и скачка удар позже конца подготовки (M.after)
    cue(world, e, e.stateT + (M.after || 0));
    e.lastMoves.unshift(m); if (e.lastMoves.length > 2) e.lastMoves.length = 2;
    if (M.start) M.start(world, e, a, e.tgt || world.player);
  }

  // Звук приёма врага (тише, чем у героя): выстрелы, заклинания, броски, удары, рывки.
  const MOVE_SFX = {
    fan: 'e_shot', aimed: 'e_shot', ring: 'e_shot', spiral: 'e_shot', burst3: 'e_shot', snipe: 'e_snipe', homing: 'e_cast',
    rock: 'e_throw', mortar: 'e_throw', spikes: 'e_cast', trap: 'e_cast', cloud: 'e_cast',
    thrust: 'e_swing', sweep: 'e_swing', bash: 'e_swing', dash: 'e_dash', dash2: 'e_dash', firedash: 'e_dash', charge: 'e_dash', leap: 'e_dash', blink: 'e_blink',
  };
  function releaseAttack(world, e) {
    const tg = e.tgt || world.player, a = e.atkA;
    const M = MOVES[e.move];
    if (!M.after) e.windT = 0;   // отложенный удар: замах идёт дальше по своим часам и кончается выпадом в момент удара
    e.windZone = null;
    // вторая часть двойного рывка
    if (e.move === 'dash' && e.dashKFor) { const k = e.dashKFor; e.dashKFor = 0; startDash(world, e, a, e.dashLen, e.def.atk.dashSpeed || 320, k); return; }
    e.strikeT = M.after ? 0 : 0.22;
    if (MOVE_SFX[e.move]) world.emit('sfx', { name: MOVE_SFX[e.move] });
    const rec = M.release(world, e, a, tg);
    if (e.state === 'windup') {
      e.state = 'recover'; e.stateT = (rec || 1) * (pace(world).enemyCd || 1);
      if (e.move === 'thrust' || e.move === 'sweep' || e.move === 'slam') world.emit('sfx', { name: 'heavy' });
    }
    e.atkCd = (e.def.atk.cd || 2.2) * (pace(world).enemyCd || 1) * (e.cdMul || 1);
  }
  // Ярость: быстрее ходит и чаще бьёт, краснеет (кабан на половине здоровья, волки — когда гибнет вожак стаи).
  function enrage(world, e) {
    if (e.enraged || e.dead) return;
    e.enraged = true; e.speed *= 1.35; e.cdMul = 0.7; e.filter = 'saturate(1.8) brightness(1.08) hue-rotate(-12deg)';
    world.emit('fx', { kind: 'poof', x: e.x, y: e.y - e.h * 0.6, color: '#ff4a3a' });
    world.emit('sfx', { name: 'e_roar' });
  }

  // Иллюзии босса: двигаются, при ударе исчезают.
  function decoyUpdate(world, e, dt) {
    e.lifeT -= dt;
    if (e.lifeT <= 0) { world.killEnemy(e); return; }
    const p = world.player;
    e.face = U.angTo(e.x, e.y, p.x, p.y); e.dir = dirFromAngle(e.face);
    if (U.dist(e.x, e.y, p.x, p.y) > 90) approach(world, e, p.x, p.y, e.speed * 0.6, dt);
  }

  return { makeEnemy, update, fireFan, approach, dirFromAngle, MOVES, DEFAULT_MOVES, enrage, cue, WIND_MIN, WIND_MAX };
})();
