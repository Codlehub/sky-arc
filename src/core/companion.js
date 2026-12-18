// ИИ союзника пати. Выдаёт тот же объект ввода, что и игрок (moveX/moveY/attack/dodge/skill/ult/potion) —
// в сетевой версии вместо него придёт ввод другого игрока.
SA.Companion = (function () {
  const U = SA.U, C = SA.Combat;

  function think(world, h, dt) {
    const inp = { moveX: 0, moveY: 0, attack: false, dodge: false, skill: false, ult: false, potion: false, interact: false, clickX: null, clickY: null };
    const p = world.player;
    if (!h.flow) { h.flow = new SA.NavGrid.FlowField(world.nav, SA.World.PLAYER_R); h.flowT = 0; h.slot = world.heroes.indexOf(h); }
    h.flowT -= dt;

    // 1) опасность: стоим в будущей зоне удара — выходим (и кувыркаемся, если близко к срабатыванию)
    for (const z of world.hazards) {
      if (z.owner === 'player' || !(z.t > 0 || z.persist)) continue;
      if (!C.inShape(z.shape, h.x, h.y, h.r + 6)) continue;
      let a;
      if (z.shape.kind === 'line') { const n = z.shape.a + Math.PI / 2, side = Math.sign(-(h.x - z.shape.x) * Math.sin(z.shape.a) + (h.y - z.shape.y) * Math.cos(z.shape.a)) || 1; a = n + (side < 0 ? Math.PI : 0); }
      else a = U.angTo(z.shape.x, z.shape.y, h.x, h.y);
      inp.moveX = Math.cos(a); inp.moveY = Math.sin(a);
      if (z.t > 0 && z.t < 0.35 && h.stamina > 40) inp.dodge = true;
      return inp;
    }

    // 2) поднять упавшего союзника (если рядом нет врагов)
    const downed = world.heroes.find((o) => o !== h && o.down && o.reviveT > -1);
    if (downed && !world.enemies.some((e) => !e.dead && !e.spawnT && U.dist(e.x, e.y, downed.x, downed.y) < 70)) {
      goTo(world, h, downed.x, downed.y, inp, 20);
      return inp;
    }

    // 3) бой
    if (h.hp < h.maxHp * 0.35) inp.potion = true;
    const t = nearestEnemy(world, h);
    if (t) {
      const melee = h.weapon.cls.kind === 'melee';
      const reach = world.attackReach(h);
      const want = melee ? reach * 0.7 : reach * 0.65;
      const d = U.dist(h.x, h.y, t.x, t.y);
      h.lockTarget = t;
      if (d > want + t.r || (!melee && !world.nav.los(h.x, h.y, t.x, t.y))) goTo(world, h, t.x, t.y, inp, want);
      else if (!melee && d < want * 0.5) { const a = U.angTo(t.x, t.y, h.x, h.y); inp.moveX = Math.cos(a); inp.moveY = Math.sin(a); }
      else { // обход по кругу, чтобы не стоять столбом
        const a = U.angTo(t.x, t.y, h.x, h.y) + (h.slot % 2 ? 1 : -1) * 1.2;
        inp.moveX = Math.cos(a) * 0.35; inp.moveY = Math.sin(a) * 0.35;
      }
      inp.attack = world.targetInReach(h, t, reach);
      if (inp.attack && h.skillCd <= 0 && Math.random() < dt * 0.8) inp.skill = true;
      if (h.ult >= SA.World.ULT_MAX && h.ultCd <= 0 && (t.isBoss || world.enemies.filter((e) => !e.dead).length >= 3)) inp.ult = true;
      return inp;
    }

    // 4) следовать за игроком своим местом в строю
    const ang = (h.slot / Math.max(1, world.heroes.length - 1)) * Math.PI + Math.PI * 0.5 + (p.face || 0);
    const fx = p.x + Math.cos(ang) * 46, fy = p.y + Math.sin(ang) * 46;
    if (U.dist(h.x, h.y, p.x, p.y) > 380) { // отстал слишком далеко — догоняет рядом с игроком
      const pt = world.nav.randomSpawn(world.rng, p.x, p.y, 60, h.r, null, 0);
      if (pt) { h.x = pt[0]; h.y = pt[1]; world.emit('fx', { kind: 'poof', x: h.x, y: h.y - 20, color: '#9fe3ff' }); }
    } else if (U.dist(h.x, h.y, fx, fy) > 24) goTo(world, h, fx, fy, inp, 10);
    return inp;
  }

  function nearestEnemy(world, h) {
    let best = null, bd = 520 * 520;
    for (const e of world.enemies) {
      if (e.dead || e.spawnT || e.hidden) continue;
      const d = U.dist2(h.x, h.y, e.x, e.y);
      if (d < bd) { bd = d; best = e; }
    }
    return best;
  }

  // Путь по полю потока (обходит стены), вблизи — напрямую.
  function goTo(world, h, x, y, inp, stopAt) {
    const d = U.dist(h.x, h.y, x, y);
    if (d <= stopAt) return;
    let dir = null;
    if (d < 90 && world.nav.los(h.x, h.y, x, y)) { dir = [(x - h.x) / d, (y - h.y) / d]; }
    else {
      if (h.flowT <= 0 || !h.flowGoal || U.dist(h.flowGoal[0], h.flowGoal[1], x, y) > 40) {
        h.flow.build(x, y); h.flowGoal = [x, y]; h.flowT = 0.4;
      }
      dir = h.flow.dir(h.x, h.y) || [(x - h.x) / d, (y - h.y) / d];
    }
    inp.moveX = dir[0]; inp.moveY = dir[1];
  }

  return { think };
})();
