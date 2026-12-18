// Питомец: сопровождает героя в хабе и данже, без HP и столкновений, не заменяет участника пати.
// Способность срабатывает сама; попадания питомца не заряжают ульту героя.
SA.Pets = (function () {
  const U = SA.U;

  function make(world, id) {
    const def = world.D.sys.pets[id], pw = SA.Profile.petPower(world.profile, id), p = world.player;
    if (def.ability === 'collect') world.petCollectR = def.radius;
    return {
      kind: 'pet', id, def, power: pw, cd: def.cd * pw.cd, cdT: 1, x: p.x + 24, y: p.y + 18, r: 6, h: 34, reachOnly: true, steer: true,
      face: 0, moving: false, walkT: 0, stuck: 0, flash: 0,
    };
  }

  function teleport(world, pet) {
    const p = world.player, pt = world.nav.randomSpawn(world.rng, p.x, p.y, 56, 8, null, 0) || [p.x, p.y];
    pet.x = pt[0]; pet.y = pt[1]; pet.stuck = 0;
    world.emit('fx', { kind: 'poof', x: pet.x, y: pet.y - 16, color: '#c9b6ff' });
  }

  function targetOf(world, pet, range) {
    const p = world.player;
    if (p.target && !p.target.dead && !p.target.spawnT && U.dist(p.x, p.y, p.target.x, p.target.y) < range) return p.target;
    let best = null, bd = range * range;
    for (const e of world.enemies) {
      if (e.dead || e.spawnT || e.hidden) continue;
      const d = U.dist2(p.x, p.y, e.x, e.y);
      if (d < bd) { bd = d; best = e; }
    }
    return best;
  }

  function update(world, dt) {
    const pet = world.pet, p = world.player;
    if (!pet) return;
    pet.flash = Math.max(0, pet.flash - dt);
    pet.walkT += dt;
    // держится сбоку-сзади от героя
    const a = (p.face || 0) + Math.PI * 0.75, tx = p.x + Math.cos(a) * 34, ty = p.y + Math.sin(a) * 34;
    const d = U.dist(pet.x, pet.y, tx, ty), far = U.dist(pet.x, pet.y, p.x, p.y);
    pet.moving = d > 14;
    if (far > 300) teleport(world, pet);
    else if (pet.moving) {
      const k = Math.min(1, far / 90), sp = (p.speed || 130) * (0.85 + 0.6 * k), x0 = pet.x, y0 = pet.y;
      world.nav.move(pet, (tx - pet.x) / d * sp * dt, (ty - pet.y) / d * sp * dt);
      if (Math.abs(tx - pet.x) > 2) pet.face = tx > pet.x ? 1 : -1;
      // застрял: почти не сдвинулся, хотя должен идти
      pet.stuck = U.dist(pet.x, pet.y, x0, y0) < sp * dt * 0.25 ? pet.stuck + dt : 0;
      if (pet.stuck > 0.7) teleport(world, pet);
    }
    if (world.kind !== 'dungeon' || p.down) return;
    pet.cdT -= dt;
    if (pet.cdT > 0) return;
    if (cast(world, pet)) { pet.cdT = pet.cd; pet.flash = 0.3; }
    else pet.cdT = 0.3;
  }

  const hitOpts = (el) => ({ el, noUlt: true, noBuff: true, ignoreFront: true });

  // Возвращает true, если способность сработала.
  function cast(world, pet) {
    const d = pet.def, M = pet.power.mul, p = world.player;
    switch (d.ability) {
      case 'collect':
        return false; // радиус сбора действует постоянно
      case 'bolt': {
        const t = targetOf(world, pet, 300); if (!t) return false;
        world.emit('fx', { kind: 'bolt', x1: pet.x, y1: pet.y - 16, x2: t.x, y2: t.y - t.h * 0.4 });
        world.hitEnemy(t, d.pct * M, hitOpts(d.el), p);
        return true;
      }
      case 'bite': {
        const t = targetOf(world, pet, 240); if (!t) return false;
        pet.x = t.x + (pet.x < t.x ? -t.r - 8 : t.r + 8); pet.y = t.y;
        world.emit('fx', { kind: 'spark', x: t.x, y: t.y - t.h * 0.4, color: '#ff7a3c' });
        world.hitEnemy(t, d.pct * M, hitOpts(d.el), p);
        return true;
      }
      case 'breath': {
        const t = targetOf(world, pet, 280); if (!t) return false;
        world.emit('fx', { kind: 'nova', x: t.x, y: t.y, r: d.radius, color: '#ff8a3c' });
        for (const e of world.enemiesIn(t.x, t.y, d.radius)) world.hitEnemy(e, d.pct * M, hitOpts(d.el), p);
        return true;
      }
      case 'wetheal': {
        const t = targetOf(world, pet, 280);
        if (!t && p.hp >= p.maxHp) return false;
        if (t) { t.status.wet = 4; world.emit('fx', { kind: 'spark', x: t.x, y: t.y - t.h * 0.4, color: '#3fa9ff' }); }
        if (p.hp < p.maxHp) heal(world, p, d.heal * M);
        return true;
      }
      case 'shield':
        if (!world.inCombat()) return false;
        p.shieldHp = Math.round(p.maxHp * d.shield * M); p.shieldT = d.dur;
        world.emit('fx', { kind: 'nova', x: p.x, y: p.y - 20, r: 30, color: '#b9a7ff' });
        return true;
      case 'cleanse': {
        const bad = Object.keys(p.status).filter((k) => p.status[k] > 0);
        if (p.hp >= p.maxHp * 0.92 && !bad.length) return false;
        if (bad.length) p.status[bad[0]] = 0;
        heal(world, p, d.heal * M);
        return true;
      }
      case 'taunt': {
        const list = world.enemies.filter((e) => !e.dead && !e.spawnT && !e.isBoss && U.dist(e.x, e.y, p.x, p.y) < 320);
        if (!list.length) return false;
        const e = world.rng.pick(list);
        e.tauntT = d.dur * M;
        world.emit('fx', { kind: 'poof', x: e.x, y: e.y - e.h, color: '#c9b6ff' });
        return true;
      }
    }
    return false;
  }

  function heal(world, h, frac) {
    const v = Math.round(h.maxHp * frac);
    h.hp = Math.min(h.maxHp, h.hp + v);
    world.emit('dmg', { x: h.x, y: h.y - h.h, v: '+' + v, color: '#6dff8b' });
    world.emit('fx', { kind: 'heal', x: h.x, y: h.y - 20 });
  }

  return { make, update };
})();
