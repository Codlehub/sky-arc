// Уникальные стражи уровней: помимо обычной атаки у каждого есть фирменный приём и окно уязвимости после него.
// Зоны приёма до удара не рисуются; перед каждым ударом страж делает замах (warn → SA.AI.cue).
SA.Guards = (function () {
  const U = SA.U;
  const col = (w, e) => (w.D.elements[e.el] ? w.D.elements[e.el].color : '#ff5c5c');
  const dmgOf = (e, k) => e.def.dmg * e.dmgMul * k;

  function zone(w, e, shape, t, k, extra) {
    return w.addHazard(Object.assign({ owner: 'enemy', color: 'red', shape, t, active: 0.2, dmg: dmgOf(e, k) }, extra || {}));
  }
  function shoot(w, e, a, speed, k) {
    speed *= w.D.sys.pace.enemyProj || 1;
    w.projectiles.push({
      owner: 'enemy', x: e.x + Math.cos(a) * (e.r + 4), y: e.y - 14 + Math.sin(a) * (e.r + 4), vx: Math.cos(a) * speed, vy: Math.sin(a) * speed,
      r: 6, life: 2.4, dmg: dmgOf(e, k), color: col(w, e), kind: 'orb', ghost: false, accel: 0, spin: 0, slow: 0,
    });
  }
  const later = (w, e, t, fn) => w.after(t, () => { if (!e.dead) fn(); });
  // Замах перед каждым ударом приёма (SA.AI.cue — тот же, что у обычных атак): ts — моменты ударов от начала приёма, с.
  // Удар ближе WIND_MIN к предыдущему своего замаха не получает: серию предупреждает первый.
  function warn(w, e, ts) {
    let prev = 0;
    for (const t of ts) {
      const d = Math.min(t - prev, SA.AI.WIND_MAX), at = t - d;
      if (d < SA.AI.WIND_MIN - 0.01) continue;
      if (at < 0.02) SA.AI.cue(w, e, d); else later(w, e, at, () => SA.AI.cue(w, e, d));
      prev = t;
    }
  }

  // Каждый приём: что делает и сколько секунд страж занят (потом — окно уязвимости).
  const CAST = {
    ring: { busy: 1.5, run(w, e) {
      warn(w, e, [0.7, 1.2]);
      for (let v = 0; v < 2; v++) later(w, e, 0.7 + v * 0.5, () => { for (let i = 0; i < 12; i++) shoot(w, e, (i + v * 0.5) / 12 * U.TAU, 130, 0.8); });
    } },
    cross: { busy: 1.3, run(w, e) {
      const t = w.targetFor(e), a = U.angTo(e.x, e.y, t.x, t.y);
      warn(w, e, [0.9]);
      for (let i = 0; i < 4; i++) zone(w, e, { kind: 'line', x: e.x, y: e.y, a: a + i * Math.PI / 2, len: 280, w: 36 }, 0.9, 1.3);
    } },
    shock: { busy: 1.7, run(w, e) {
      warn(w, e, [0.8, 1.15, 1.5]);
      for (let i = 0; i < 3; i++) zone(w, e, { kind: 'ring', x: e.x, y: e.y, r1: 34 + i * 58, r2: 74 + i * 58 }, 0.8 + i * 0.35, 1.2);
    } },
    charge3: { busy: 3, run(w, e) {
      for (let i = 0; i < 3; i++) later(w, e, i * 0.9, () => {
        const t = w.targetFor(e), a = U.angTo(e.x, e.y, t.x, t.y), len = 180;
        e.face = a;
        warn(w, e, [0.55]);
        zone(w, e, { kind: 'line', x: e.x, y: e.y, a, len, w: 36 }, 0.55, 1.1);
        later(w, e, 0.55, () => w.nav.move(e, Math.cos(a) * len, Math.sin(a) * len));
      });
    } },
    zones: { busy: 2, run(w, e) {
      warn(w, e, [1, 1.8]);
      for (let v = 0; v < 2; v++) later(w, e, v * 0.8, () => {
        for (const h of w.aliveHeroes().slice(0, 3)) {
          const pt = w.nav.safeDrop(h.x + (w.rng.next() - 0.5) * 50, h.y + (w.rng.next() - 0.5) * 50, 4) || [h.x, h.y];
          zone(w, e, { kind: 'circle', x: pt[0], y: pt[1], r: 48 }, 1, 1.2);
        }
      });
    } },
    beam: { busy: 3.2, run(w, e) {
      const t = w.targetFor(e), dir = w.rng.chance(0.5) ? 1 : -1;
      warn(w, e, [0.9]);
      w.addHazard({
        owner: 'enemy', color: 'red', shape: { kind: 'line', x: e.x, y: e.y, a: U.angTo(e.x, e.y, t.x, t.y) - dir * 0.6, len: 270, w: 24 }, t: 0.9, active: 2.2, persist: true, tick: 0.3, tickT: 0, dmg: dmgOf(e, 0.6), beam: true,
        follow(q, dt) { if (e.dead) { q.active = 0; return; } if (q.t <= 0) q.shape.a += dir * 1.15 * dt; q.shape.x = e.x; q.shape.y = e.y; },
      });
    } },
    cloud: { busy: 1.2, run(w, e) {
      warn(w, e, [0.7]);
      for (const h of w.aliveHeroes().slice(0, 2)) zone(w, e, { kind: 'circle', x: h.x, y: h.y, r: 64 }, 0.7, 0.3, { active: 3.5, persist: true, tick: 0.5, tickT: 0, slow: 1.2, color: 'purple' });
    } },
    blink: { busy: 1.4, run(w, e) {
      const t = w.targetFor(e), back = (t.face || 0) + Math.PI;
      const pt = w.nav.safeDrop(t.x + Math.cos(back) * 54, t.y + Math.sin(back) * 54, e.r);
      w.emit('fx', { kind: 'poof', x: e.x, y: e.y - 20, color: col(w, e) });
      if (pt) { e.x = pt[0]; e.y = pt[1]; }
      const a = U.angTo(e.x, e.y, t.x, t.y);
      e.face = a;
      w.emit('fx', { kind: 'poof', x: e.x, y: e.y - 20, color: col(w, e) });
      warn(w, e, [0.65]);
      zone(w, e, { kind: 'cone', x: e.x, y: e.y, r: 90, a, w: U.deg(110) }, 0.65, 1.4);
    } },
    shieldup: { busy: 2.6, run(w, e) {
      e.shieldTime = 2.6;
      warn(w, e, [0.7, 1.6]);
      const t = w.targetFor(e), a = U.angTo(e.x, e.y, t.x, t.y);
      for (let v = 0; v < 2; v++) later(w, e, 0.7 + v * 0.9, () => { for (let i = -2; i <= 2; i++) shoot(w, e, a + i * 0.28, 150, 0.8); });
    } },
    summon: { busy: 1.2, run(w, e) {
      const alive = w.enemies.filter((o) => !o.dead && o.summonedBy === e).length;
      for (let i = alive; i < Math.min(alive + 2, 3); i++) {
        const type = w.rng.pick(w.level.enemies), pt = w.nav.safeDrop(e.x + (w.rng.next() - 0.5) * 120, e.y + (w.rng.next() - 0.5) * 120, 12);
        if (!pt) continue;
        const m = SA.AI.makeEnemy(w, type, pt[0], pt[1], { summoned: true, hpMul: 0.4 });
        m.room = e.room; m.summonedBy = e;
        w.enemies.push(m);
        w.emit('fx', { kind: 'portal', x: pt[0], y: pt[1] });
      }
    } },
  };

  // true — страж занят приёмом, обычное поведение в этот кадр не выполняется.
  function update(w, e, dt) {
    if (e.sigBusy > 0) {
      e.sigBusy -= dt;
      if (e.sigBusy <= 0) e.vulnTime = Math.max(e.vulnTime, 1.5);   // окно для ответа
      return true;
    }
    if (e.sigCd === undefined) e.sigCd = 2.5;
    e.sigCd -= dt;
    if (e.sigCd > 0 || e.state !== 'idle') return false;
    const t = w.targetFor(e);
    if (U.dist(e.x, e.y, t.x, t.y) > 340) return false;
    const c = CAST[e.def.sig.kind];
    e.sigCd = e.def.sig.cd || 7;
    e.sigBusy = c.busy;
    e.moving = false;
    c.run(w, e);
    return true;
  }

  return { update, KINDS: Object.keys(CAST) };
})();
