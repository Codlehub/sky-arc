// Стихии арен в бою: лава жжёт, шипы замедляют, громоотводы бьют молнией, на астральных этажах падают звёзды.
// Удары молний и звёзд — с красным сигналом, только пока закрыта комната (идёт бой) и только героям.
SA.Env = (function () {
  const U = SA.U;

  function groundAt(nav, x, y) {
    const P = nav.proc; if (!P || !P.ground) return 0;
    const tx = Math.floor(x / P.T), ty = Math.floor(y / P.T);
    return tx < 0 || ty < 0 || tx >= P.tw || ty >= P.th ? 0 : P.ground[ty * P.tw + tx];
  }

  // Ловушки уровня → объекты мира: координаты, фаза цикла, кто уже задет в этом срабатывании.
  function initTraps(w) {
    const P = w.nav.proc; w.traps = [];
    if (!P || !P.traps) return;
    for (const t of P.traps) w.traps.push(Object.assign({ x: (t.tx + 0.5) * P.T, y: (t.ty + 0.5) * P.T, hit: new Set(), state: 'down' }, t));
  }
  const tip = (w, key, text) => { if (!w.tips) w.tips = {}; if (!w.tips[key]) { w.tips[key] = true; w.emit('msg', { text }); } };

  // ---------- стихийное окружение ----------
  // w.surf — поверхность каждого тайла: 1 трава, 2 огонь, 3 пепел, 4 лужа, 5 лужа под током.
  // Огонь бежит по траве и оставляет пепел, поджигает ящики и бочки; вода гасит огонь, огонь сушит лужу паром;
  // молния по воде (лужа или вода пола) бьёт током всех, кто в ней стоит; ливень заливает пол лужами, зной сушит.
  const S_GRASS = 1, S_FIRE = 2, S_ASH = 3, S_PUDDLE = 4, S_SHOCK = 5;
  const FIRE_T = 3.2, SHOCK_T = 1.2, MAX_PUDDLES = 90;
  function initSurfaces(w) {
    const P = w.nav.proc;
    w.surf = P && P.grass ? Uint8Array.from(P.grass) : P && P.tw ? new Uint8Array(P.tw * P.th) : null;
    if (!w.surf) return;
    w.surfT = new Float32Array(w.surf.length);
    w.surfOn = new Set();    // горящие тайлы и тайлы под током
    w.surfDirty = [];        // изменения для гостей кооператива
    w.puddleN = 0; w.surfTick = 0; w.surfHeroT = 0; w.rainT = 0;
  }
  const tileOf = (w, x, y) => { const P = w.nav.proc, tx = Math.floor(x / P.T), ty = Math.floor(y / P.T); return tx < 0 || ty < 0 || tx >= P.tw || ty >= P.th ? -1 : ty * P.tw + tx; };
  const centerOf = (w, i) => { const P = w.nav.proc; return [(i % P.tw + 0.5) * P.T, (Math.floor(i / P.tw) + 0.5) * P.T]; };
  function setSurf(w, i, s, t) {
    const pool = (v) => (v === S_PUDDLE || v === S_SHOCK) && w.nav.proc.ground[i] !== SA.ProcGen.G_WATER;   // налитые лужи (не вода пола)
    if (pool(w.surf[i]) !== pool(s)) w.puddleN += pool(s) ? 1 : -1;
    w.surf[i] = s; w.surfT[i] = t || 0;
    if (s === S_FIRE || s === S_SHOCK) w.surfOn.add(i); else w.surfOn.delete(i);
    if (w.coopHost) w.surfDirty.push(i);
  }
  const isWater = (w, i) => i >= 0 && (w.surf[i] === S_PUDDLE || w.surf[i] === S_SHOCK || w.nav.proc.ground[i] === SA.ProcGen.G_WATER);
  const rainy = (w) => w.weather === 'rain' || w.weather === 'storm';
  // огонь: трава загорается, лужа испаряется
  function ignite(w, i, force) {
    if (i < 0) return;
    const s = w.surf[i];
    if (s === S_GRASS || (force && (s === 0 || s === S_ASH) && !isWater(w, i))) {
      setSurf(w, i, S_FIRE, (rainy(w) ? 0.55 : 1) * (force && s !== S_GRASS ? 1.6 : FIRE_T));
      const [x, y] = centerOf(w, i);
      if (U.dist(x, y, w.player.x, w.player.y) < 260) tip(w, 'grassfire', SA.T('Трава горит — огонь бежит по ней!'));
    } else if (s === S_PUDDLE) { setSurf(w, i, 0); steam(w, i); }
  }
  // вода: огонь гаснет, на пустом полу — лужа
  function soak(w, i, chance) {
    if (i < 0) return;
    const s = w.surf[i];
    if (s === S_FIRE) { setSurf(w, i, S_ASH); steam(w, i); }
    else if ((s === 0 || s === S_ASH) && w.puddleN < MAX_PUDDLES && w.nav.proc.ground[i] === 0 && floorTile(w, i) && w.rng.chance(chance === undefined ? 1 : chance)) setSurf(w, i, S_PUDDLE);
  }
  const floorTile = (w, i) => { const [x, y] = centerOf(w, i); return w.nav.isWalk(x, y); };
  function steam(w, i) {
    const [x, y] = centerOf(w, i);
    w.emit('fx', { kind: 'poof', x, y: y - 6, color: '#e8f4ff' });
    w.emit('sfx', { name: 'steam' });
  }
  // молния по воде: ток по всей связанной воде (до 48 тайлов)
  function electrify(w, i) {
    if (!isWater(w, i) || w.surf[i] === S_SHOCK) return;
    const P = w.nav.proc, tw = P.tw, seen = new Set([i]), q = [i];
    while (q.length && seen.size < 48) {
      const k = q.shift();
      for (const n of [k - 1, k + 1, k - tw, k + tw]) {
        if (n < 0 || n >= w.surf.length || seen.has(n) || Math.abs((n % tw) - (k % tw)) > 1 || !isWater(w, n)) continue;
        seen.add(n); q.push(n);
      }
    }
    for (const k of seen) setSurf(w, k, S_SHOCK, SHOCK_T);
    const [x, y] = centerOf(w, i);
    w.emit('fx', { kind: 'spark', x, y: y - 4, color: '#9fe8ff' });
    w.emit('sfx', { name: 'zap' });
    if (U.dist(x, y, w.player.x, w.player.y) < 300) tip(w, 'shock', SA.T('Молния по воде — ток бьёт всех, кто стоит в луже!'));
  }
  // Удар стихией по точке (попадание по врагу, по герою, разряд грозы).
  function onElement(w, x, y, el) {
    if (!w.surf || !el) return;
    const i = tileOf(w, x, y);
    if (i < 0) return;
    if (el === 'fire' || el === 'dragon' || el === 'demonic') { if (w.surf[i] === S_GRASS && w.rng.chance(0.5)) ignite(w, i); }
    else if (el === 'water') soak(w, i, 0.35);
    else if (el === 'lightning') electrify(w, i);
  }
  // Огонь у дерева: ящик загорается и через 1,2 с ломается, взрывная бочка взрывается.
  function burnWood(w, b) {
    if (b.dead || b.burnT > 0) return;
    if (b.mat === 'wood') { b.burnT = 1.2; ignite(w, b.ty * w.nav.proc.tw + b.tx, true); }
    else if (b.type === 'xbarrel') w.hitBreakable(b, 1);
  }
  function updateSurfaces(w, dt, floor, lvl) {
    if (!w.surf) return;
    const P = w.nav.proc, tw = P.tw, spread = (rainy(w) ? 0.8 : w.weather === 'heat' ? 3.4 : 2.4) * dt;
    for (const i of [...w.surfOn]) {
      if ((w.surfT[i] -= dt) <= 0) { setSurf(w, i, w.surf[i] === S_FIRE ? S_ASH : P.ground[i] === SA.ProcGen.G_WATER ? 0 : S_PUDDLE); continue; }
      if (w.surf[i] !== S_FIRE) continue;
      // огонь бежит по траве; дерево рядом загорается
      if (w.rng.next() < spread) { const n = [i - 1, i + 1, i - tw, i + tw][w.rng.int(0, 3)]; if (n >= 0 && n < w.surf.length && Math.abs((n % tw) - (i % tw)) <= 1 && w.surf[n] === S_GRASS) ignite(w, n); }
      if (w.bkGrid.size) for (const n of [i, i - 1, i + 1, i - tw, i + tw]) { const b = w.bkGrid.get(n); if (b) burnWood(w, b); }
    }
    for (const b of w.breakables) if (b.burnT > 0 && !b.dead && (b.burnT -= dt) <= 0) { w.hitBreakable(b, 99); ignite(w, b.ty * tw + b.tx); }
    if ((w.surfTick -= dt) > 0) return;
    w.surfTick = 0.25;
    // враги: огонь поджигает, ток бьёт и оглушает, вода делает мокрыми (молния сильнее, горение гаснет)
    for (const e of w.enemies) {
      if (e.dead || e.spawnT) continue;
      const i = tileOf(w, e.x, e.y); if (i < 0) continue;
      const s = w.surf[i], st = e.status;
      if (s === S_FIRE) { st.burn = 3; st.burnStacks = Math.min(3, (st.burnStacks || 0) + 1); st.burnDps = Math.max(st.burnDps || 0, e.maxHp * (e.isBoss ? 0.006 : 0.025)); st.wet = 0; }
      else if (s === S_SHOCK) { w.trueDamage(e, e.maxHp * (e.isBoss ? 0.006 : 0.035)); if (!e.isBoss) st.stun = Math.max(st.stun || 0, 0.3); w.emit('fx', { kind: 'spark', x: e.x, y: e.y - 10, color: '#9fe8ff' }); }
      else if (isWater(w, i)) { st.wet = Math.max(st.wet || 0, 1.2); st.burn = 0; }
      if (s === S_GRASS && st.burn > 0 && w.rng.chance(0.12)) ignite(w, i);   // горящий враг поджигает траву под собой
    }
    // огненные и водяные пятна (удары, взрывы, следы маунтов, приёмы врагов) — на тайлы под собой
    for (const z of w.hazards) {
      if (z.t > 0 || !z.shape || z.shape.kind !== 'circle') continue;
      const fire = z.color === 'fire' || z.el === 'fire', water = z.color === 'blue' || z.el === 'water';
      if (!fire && !water) continue;
      const R = z.shape.r * 0.75, T = P.T;
      for (let ty = Math.floor((z.shape.y - R) / T); ty <= Math.floor((z.shape.y + R) / T); ty++) for (let tx = Math.floor((z.shape.x - R) / T); tx <= Math.floor((z.shape.x + R) / T); tx++) {
        if (tx < 0 || ty < 0 || tx >= tw || ty >= P.th || U.dist((tx + 0.5) * T, (ty + 0.5) * T, z.shape.x, z.shape.y) > R + T * 0.5) continue;
        const i = ty * tw + tx;
        if (fire) ignite(w, i); else soak(w, i, 0.15);
      }
    }
    // герои: огонь и ток ранят (как лава — не чаще раза в 0,5 с), горящий герой поджигает траву
    if ((w.surfHeroT -= 0.25) <= 0) {
      w.surfHeroT = 0.5;
      for (const h of w.heroes) {
        if (h.down || h.dash || (h.mount && h.mount.def.hover)) continue;
        const i = tileOf(w, h.x, h.y); if (i < 0) continue;
        const s = w.surf[i], k = 1 + 0.08 * (lvl - 1);
        if (s === S_FIRE) w.damageHero(h, (2 + floor * 2) * k, { el: 'fire', persist: true });
        else if (s === S_SHOCK) w.damageHero(h, (3 + floor * 2) * k, { el: 'lightning', persist: true });
        else if (s === S_GRASS && h.status.burn > 0 && w.rng.chance(0.25)) ignite(w, i);
      }
    }
    // ливень: в комнате героя растут лужи; зной сушит лужи
    const room = w.dungeon && (w.dungeon.active || w.dungeon.current);
    if (rainy(w) && room && room.rect && (w.rainT -= 0.25) <= 0) {
      w.rainT = w.weather === 'storm' ? 0.6 : 0.9;
      const T = P.T, r = room.rect;
      for (let a = 0; a < 6; a++) {
        const tx = w.rng.int(Math.floor(r[0] / T) + 1, Math.floor(r[2] / T) - 2), ty = w.rng.int(Math.floor(r[1] / T) + 1, Math.floor(r[3] / T) - 2), i = ty * tw + tx;
        if (i < 0 || i >= w.surf.length) continue;
        const near = [i - 1, i + 1, i - tw, i + tw].some((n) => w.surf[n] === S_PUDDLE);
        if (!near && w.rng.chance(0.6)) continue;   // лужи растут от уже налитых
        soak(w, i, 1);
        if (U.dist((tx + 0.5) * T, (ty + 0.5) * T, w.player.x, w.player.y) < 300) tip(w, 'puddles', SA.T('Ливень заливает пол лужами — молния бьёт по воде'));
        break;
      }
    } else if (w.weather === 'heat' && w.puddleN > 0 && w.rng.chance(0.08)) {
      for (let a = 0; a < 40; a++) { const i = w.rng.int(0, w.surf.length - 1); if (w.surf[i] === S_PUDDLE) { setSurf(w, i, 0); steam(w, i); break; } }
    }
  }
  // Шипы: 2 с внизу, 0,3 с показываются кончики, 0,9 с выдвинуты. Струя: 2,6 с тихо, 0,35 с разогрев, 0,65 с огонь.
  const SPIKE = [2.0, 2.3, 3.2], VENT = [2.6, 2.95, 3.6];
  function updateTraps(w, dt, floor, lvl) {
    const T = w.nav.proc.T, p = w.player;
    const ents = w.heroes.filter((h) => !h.down).concat(w.enemies.filter((e) => !e.dead && !e.spawnT));
    for (const t of w.traps) {
      const near = U.dist(p.x, p.y, t.x, t.y) < 150;
      if (t.kind === 'spikes') {
        const ph = (w.time + t.ph) % SPIKE[2], st = ph < SPIKE[0] ? 'down' : ph < SPIKE[1] ? 'rise' : 'up';
        if (st !== t.state) { t.state = st; if (st === 'up') { t.hit.clear(); if (near) w.emit('sfx', { name: 'spike' }); } }
        if (st !== 'up') continue;
        if (near) tip(w, 'spikes', SA.T('Шипы выдвигаются по очереди — ловите ритм'));
        for (const e of ents) {
          if (t.hit.has(e) || Math.abs(e.x - t.x) > T * 0.45 + e.r * 0.5 || Math.abs(e.y - t.y) > T * 0.45 + e.r * 0.3) continue;
          t.hit.add(e);
          if (e.kind === 'player') { if (!e.dash && !(e.mount && e.mount.def.hover)) w.damageHero(e, (4 + floor * 3) * (1 + 0.08 * (lvl - 1)), null); }
          else w.trueDamage(e, e.maxHp * (e.isBoss ? 0.01 : 0.08));
        }
      } else if (t.kind === 'vent') {
        const ph = (w.time + t.ph) % VENT[2], st = ph < VENT[0] ? 'down' : ph < VENT[1] ? 'warm' : 'fire';
        if (st !== t.state) { t.state = st; if (st === 'fire') { t.hit.clear(); if (near) w.emit('sfx', { name: 'flame' }); } }
        if (st !== 'fire') continue;
        if (near) tip(w, 'vent', SA.T('Огненные струи бьют от стен — пережидайте'));
        const shape = { kind: 'line', x: t.x - t.dx * T * 0.4, y: t.y - t.dy * T * 0.4, a: Math.atan2(t.dy, t.dx), len: T * 3.6, w: T * 0.8 };
        if (w.surf) for (let k = 0; k < 4; k++) ignite(w, tileOf(w, t.x + t.dx * T * k, t.y + t.dy * T * k));
        for (const e of ents) {
          if (t.hit.has(e) || !SA.Combat.inShape(shape, e.x, e.y - 6, e.r * 0.5)) continue;
          t.hit.add(e);
          if (e.kind === 'player') { if (!e.dash) w.damageHero(e, (5 + floor * 3) * (1 + 0.08 * (lvl - 1)), { el: 'fire' }); }
          else { w.trueDamage(e, e.maxHp * (e.isBoss ? 0.015 : 0.1)); if (!e.dead) { e.status.burn = 3; e.status.burnStacks = Math.min(3, (e.status.burnStacks || 0) + 1); e.status.burnDps = Math.max(e.status.burnDps || 0, e.maxHp * 0.02); } }
        }
      }
    }
  }
  // Конвейеры сносят героев и врагов (кроме боссов) по ходу ленты.
  const CONV = [[1, 0], [-1, 0], [0, 1], [0, -1]];
  function conveyors(w, dt) {
    const G = SA.ProcGen;
    for (const e of w.heroes.concat(w.enemies)) {
      if (e.down || e.dead || e.isBoss || e.dash || (e.mount && e.mount.def.hover)) continue;
      const g = groundAt(w.nav, e.x, e.y);
      if (g < G.G_CONV || g > G.G_CONV + 3) continue;
      const d = CONV[g - G.G_CONV];
      w.nav.move(e, d[0] * 62 * dt, d[1] * 62 * dt);
      if (e === w.player) tip(w, 'conv', SA.T('Конвейер сносит в сторону'));
    }
  }

  function update(w, dt) {
    const P = w.nav.proc;
    if (!P || P.kind !== 'dungeon' || !w.dungeon) return;
    const G = SA.ProcGen, floor = w.level ? w.level.floor : 1, lvl = w.level ? w.level.lvl : 1;
    if (w.traps && w.traps.length) updateTraps(w, dt, floor, lvl);
    conveyors(w, dt);
    updateSurfaces(w, dt, floor, lvl);
    // поверхности под ногами героев
    w.envT = (w.envT || 0) - dt;
    if (w.envT <= 0) {
      w.envT = 0.4;
      for (const h of w.heroes) {
        if (h.down || h.dash || (h.mount && h.mount.def.hover)) continue;   // парящий маунт не касается пола
        const g = groundAt(w.nav, h.x, h.y);
        if (g === G.G_LAVA) {
          w.damageHero(h, (3 + floor * 2) * (1 + 0.08 * (lvl - 1)), null);
          w.emit('fx', { kind: 'spark', x: h.x, y: h.y - 4, color: '#ff8a3b' });
          if (!h.companion && !w.lavaTip) { w.lavaTip = true; w.emit('msg', { text: SA.T('Лава обжигает — обходите её!') }); }
        } else if (g === G.G_THORN) {
          h.status.slow = 0.5;
          if (!h.companion && !w.thornTip) { w.thornTip = true; w.emit('msg', { text: SA.T('Шипы замедляют шаг') }); }
        } else if (g === G.G_POISON) {
          w.heroStatus(h, 'toxin', 0.6);
          if (!h.companion) tip(w, 'poison', SA.T('Ядовитая лужа отравляет'));
        } else if (g === G.G_ICE && !h.companion) tip(w, 'ice', SA.T('Лёд — скользко!'));
      }
      // лава, яд и шипы действуют и на врагов: их можно заманить
      for (const e of w.enemies) {
        if (e.dead || e.spawnT || e.isBoss) continue;
        const g = groundAt(w.nav, e.x, e.y);
        if (g === G.G_LAVA) { w.trueDamage(e, e.maxHp * 0.05); w.emit('fx', { kind: 'spark', x: e.x, y: e.y - 4, color: '#ff8a3b' }); }
        else if (g === G.G_POISON) { const s = e.status; s.toxin = 3; s.toxinStacks = Math.min(3, (s.toxinStacks || 0) + 1); s.toxinDps = Math.max(s.toxinDps || 0, e.maxHp * 0.015); }
        else if (g === G.G_THORN) { e.status.slow = 0.6; e.status.slowPct = 0.3; }
      }
    }
    // удары стихии во время боя
    const env = P.env, room = w.dungeon.active;
    if (!env || !env.hazard || !room) { w.strikeT = 2.5; return; }
    w.strikeT = (w.strikeT === undefined ? 2.5 : w.strikeT) - dt;
    if (w.strikeT > 0) return;
    const rods = env.hazard === 'storm' ? env.rods.filter((r) => r.room === room.id) : [];
    if (env.hazard === 'storm' && !rods.length) { w.strikeT = 2; return; }
    w.strikeT = (env.hazard === 'storm' ? 3.6 : 4.2) - Math.min(1.2, rods.length * 0.3) + w.rng.next() * 1.4;
    const heroes = w.aliveHeroes(); if (!heroes.length) return;
    const h = w.rng.pick(heroes);
    const x = h.x + (h.vx || 0) * 0.5 + (w.rng.next() - 0.5) * 40, y = h.y + (h.vy || 0) * 0.5 + (w.rng.next() - 0.5) * 30;
    const r = env.hazard === 'storm' ? 34 : 40, dmg = (6 + floor * 3) * (1 + 0.1 * (lvl - 1)), wind = 1.0;
    w.addHazard({
      owner: 'env', shape: { kind: 'circle', x, y, r }, t: wind, active: 0.2, dmg, color: env.hazard === 'storm' ? 'red' : 'purple',
      onFire: () => {
        if (env.hazard === 'storm') {
          onElement(w, x, y, 'lightning');   // разряд в воду — ток по всей луже
          const rod = w.rng.pick(rods);
          w.emit('fx', { kind: 'bolt', x1: rod.x, y1: rod.y - 40, x2: x, y2: y });
          w.emit('sfx', { name: 'thunder' });
        } else {
          w.emit('fx', { kind: 'starfall', x, y });
          w.emit('sfx', { name: 'starfall' });
        }
        w.emit('fx', { kind: 'quake', x, y, r, color: env.hazard === 'storm' ? '#fff59a' : '#d9b8ff' });
        w.emit('shake', { power: 2 });
      },
    });
  }

  return { update, groundAt, initTraps, initSurfaces, onElement, ignite, soak, electrify, burnWood, tileOf, S_GRASS, S_FIRE, S_ASH, S_PUDDLE, S_SHOCK };
})();
