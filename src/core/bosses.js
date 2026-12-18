// Боссы: фазы по HP, библиотека атак-паттернов, фирменная атака с окном уязвимости.
// Каждый паттерн: сигнал (красный контур) → удар → пауза. Не больше двух одинаковых атак подряд.
SA.Bosses = (function () {
  const U = SA.U, AI = () => SA.AI;
  // Сложность боссов: урон и HP поверх данных, время сигналов (меньше — труднее увернуться),
  // скорость снарядов и упреждение прицела (доля движения героя, на которую босс целится вперёд).
  const HARD = { dmg: 1.4, dmgFloor: 0.07, hp: 1.1, tele: 0.8, telePhase: 0.07, teleMin: 0.6, proj: 1.25, lead: 0.5, leadPhase: 0.15, contactCd: 1.0, enrageAt: 0.3 };
  // Дополнительные приёмы по стихии босса: в каждой фазе их становится больше (фаза 1 — +1, 2 — +2, 3+ — +3 и связки).
  const EXTRA = {
    fey: [['volley', { count: 4 }], ['spiral', { arms: 6, dur: 2.4 }], ['chase', { count: 2, zigzag: true }]],
    nature: [['rain', { n: 12, r: 36 }], ['cells', { count: 7, stay: 2 }], ['chase', { count: 2 }]],
    water: [['nova', { n: 18 }], ['shockwave', { count: 3, delay: 0.6 }], ['lines', { count: 3, interval: 0.45 }]],
    light: [['cross', { diag: true }], ['volley', { count: 5 }], ['beam', { arms: 2, dur: 2.4 }]],
    dark: [['chase', { count: 3, trail: true }], ['volley', { count: 4 }], ['spiral', { arms: 4, dur: 2.6 }]],
    lightning: [['rain', { n: 14, r: 32, seq: true }], ['dash', { repeat: 3, trail: true }], ['cross', {}]],
    fire: [['rain', { n: 14, r: 38, stay: 2.5 }], ['dash', { repeat: 2, trail: true }], ['nova', { n: 20 }]],
    demonic: [['beam', { arms: 3, dur: 2.6 }], ['chase', { count: 2, trail: true }], ['nova', { n: 22 }]],
    dragon: [['dash', { repeat: 3, trail: true }], ['fan', { n: 11, spread: 110, repeat: 2 }], ['shockwave', { count: 3, delay: 0.6 }]],
    angelic: [['cross', { diag: true }], ['beam', { arms: 4, dur: 2.2 }], ['rain', { n: 12, r: 40 }]],
  };
  const DEFAULT_EXTRA = [['volley', { count: 4 }], ['rain', { n: 12 }], ['nova', { n: 18 }]];

  function make(world, bossId, x, y, arena) {
    const D = world.D, def = D.bosses[bossId], sc = D.bossScaling;
    const L = world.level ? world.level.lvl : 1;
    // пати из N героев: HP босса × (1 + 0.65·(N−1)); скорость сигналов и размер зон не меняются
    const party = world.heroes ? world.heroes.length : 1;
    const DF = D.sys.difficulty || {}, PC = D.sys.pace || {};
    const hp = Math.round(def.hp * HARD.hp * (DF.bossHp || 1) * (1 + sc.hpPerLevel * (L - 1)) * (1 + 0.65 * (party - 1)) * world.mod.hp);
    return {
      kind: 'enemy', isBoss: true, type: bossId, def, name: def.name, sprite: def.sprite, tint: def.tint || null,
      x, y, r: def.r, h: def.h, hp, maxHp: hp, reachOnly: true, dmgMul: (HARD.dmg + HARD.dmgFloor * ((world.level ? world.level.floor : 1) - 1)) * (1 + sc.dmgPerLevel * (L - 1)) * world.mod.dmg, el: def.el, baseEl: def.el,
      tele: HARD.tele, projK: HARD.proj * (PC.enemyProj || 1), lead: HARD.lead, enraged: false,
      speed: def.speed * 1.3 * (PC.boss || 1), face: Math.PI / 2, dir: 'down', walkT: 0, status: {}, vulnTime: 0, shieldTime: 0, invuln: 0,
      hurt: 0, contactCd: 0, spawnT: 1.2, atkCd: 0, alpha: 1,
      phase: 0, busy: 1.0, idleT: 0, history: [], sinceSig: 0, arena, revealed: false, tag: 'boss' + Math.random(),
      strikes: [],   // моменты ударов без зон (залп после щита, залп иллюзий) — для замаха
    };
  }
  // Замах босса — тот же, что у врагов (SA.AI.cue): корпус сжимается за ~0,4 с до ближайшего удара — зоны или залпа
  // с невидимым сигналом. Удары, идущие подряд чаще, чем раз в ~0,3 с (дождь, очередь шипов), предупреждает один замах
  // перед первым. На бой не влияет: только поля windT / windD для рисунка.
  function windCue(world, b) {
    let nx = 0;
    for (const h of world.hazards) if (h.boss === b && h.t > 0 && (h.telegraphOnly || !h.persist || h.t0 >= 0.6) && (!nx || h.t < nx)) nx = h.t;
    if (b.strikes && b.strikes.length) {
      b.strikes = b.strikes.filter((t) => t > world.time);
      for (const t of b.strikes) if (!nx || t - world.time < nx) nx = t - world.time;
    }
    if (b.windT > 0) { if (!nx) b.windT = 0; }   // удар отменён (смена фазы)
    else if (nx >= 0.3 && nx <= AI().WIND_MIN + 0.07) {
      AI().cue(world, b, nx);
      for (const d of world.enemies) if (d.decoyOf === b && !d.dead) AI().cue(world, d, nx);   // иллюзии замахиваются вместе с боссом
    }
  }

  function update(world, b, dt) {
    // механизмы арены (src/core/arena.js): обелиски, пилоны, клапаны и т. п.
    if (!b.mech) SA.Arena.attach(world, b);
    SA.Arena.update(world, b, dt);
    if (b.dead) return;   // механизм мог добить босса
    windCue(world, b);
    // цель — ближайший герой; после атаки босс может сменить цель
    if (!b.tgt || b.tgt.down || b.busy <= 0) b.tgt = world.targetFor(b);
    const p = b.tgt, def = b.def;
    // смена фазы
    const next = def.phases[b.phase + 1];
    if (next && b.hp / b.maxHp <= next.at) {
      b.phase++;
      b.invuln = 1.2; b.busy = 1.4; b.shieldTime = 0;
      b.tele = Math.max(HARD.teleMin, HARD.tele - HARD.telePhase * b.phase) * (b.enraged ? 0.88 : 1);
      b.lead = Math.min(1, HARD.lead + HARD.leadPhase * b.phase);
      if (next.el) b.el = next.el;
      world.cancelTimers(b.tag);
      world.hazards = world.hazards.filter((h) => h.boss !== b);
      if (b.strikes) b.strikes.length = 0;
      SA.Arena.onPhase(world, b);
      world.emit('banner', { text: SA.T('Фаза ') + (b.phase + 1), sub: next.el ? SA.T('Стихия: ') + world.D.elements[next.el].name : '' });
      world.emit('shake', { power: 8 });
      world.emit('fx', { kind: 'nova', x: b.x, y: b.y, r: 120, color: '#ffffff' });
    }
    // ярость: на малом HP атаки чаще, сигналы короче, снаряды быстрее
    if (!b.enraged && b.hp / b.maxHp <= HARD.enrageAt) {
      b.enraged = true; b.tele *= 0.88; b.projK *= 1.12;
      world.emit('banner', { text: SA.T('Ярость!'), sub: b.name, small: true });
      world.emit('fx', { kind: 'nova', x: b.x, y: b.y, r: 90, color: '#ff4040' });
      world.emit('shake', { power: 5 });
    }
    // контактный урон
    if (b.contactCd <= 0) for (const h of world.heroes) if (!h.down && U.dist(b.x, b.y, h.x, h.y) < b.r * 0.8 + h.r) { if (world.damageHero(h, def.dmg * b.dmgMul * 0.5)) { b.contactCd = HARD.contactCd; break; } }
    if (!b.faceLock) b.face = U.angTo(b.x, b.y, p.x, p.y);   // при щите со стороны босс не разворачивается
    b.dir = AI().dirFromAngle(b.face);
    if (b.dashing) return;

    if (b.busy > 0) {
      b.busy -= dt;
      if (b.moveWhileBusy) AI().approach(world, b, p.x, p.y, b.speed * 0.5, dt);
      return;
    }
    // короткое сближение между атаками
    b.idleT -= dt;
    if (U.dist(b.x, b.y, p.x, p.y) > 80) AI().approach(world, b, p.x, p.y, b.speed * (b.status.slow > 0 ? 0.6 : 1), dt);
    if (b.idleT > 0) return;

    const list = pool(b);
    let choice;
    const sigIdx = list.findIndex((x) => x[1] && x[1].sig);
    if (sigIdx >= 0 && b.sinceSig >= 2) choice = list[sigIdx];
    else {
      const last2 = b.history.slice(-2);
      const pool = list.filter((x) => !(last2.length === 2 && last2[0] === x[0] && last2[1] === x[0]));
      choice = world.rng.pick(pool.length ? pool : list);
    }
    b.history.push(choice[0]);
    const prm = choice[1] || {};
    b.sinceSig = prm.sig ? 0 : b.sinceSig + 1;
    b.moveWhileBusy = false;
    const dur = run(world, b, choice[0], prm);
    b.busy = dur;
    b.idleT = (0.35 + world.rng.next() * 0.35) * (b.enraged ? 0.6 : 1);
    if (prm.sig) {
      world.after(dur, () => {
        if (b.dead) return;
        b.vulnTime = prm.vuln || 2.0;
        b.busy = Math.max(b.busy, prm.vuln || 2.0);
        world.emit('dmg', { x: b.x, y: b.y - b.h - 10, v: SA.T('Уязвим!'), color: '#7dff7a' });
      }, b.tag);
    }
  }

  const dmgOf = (b, prm, k) => (prm.dmg || b.def.dmg) * b.dmgMul * (k || 1);
  // Набор приёмов фазы: из данных + приёмы стихии (больше с каждой фазой) + связки с фазы 2.
  function pool(b) {
    const base = b.def.phases[b.phase].patterns, ex = EXTRA[b.baseEl] || DEFAULT_EXTRA;
    const add = ex.slice(0, Math.min(ex.length, b.phase + 1)).filter((x) => !base.some((y) => y[0] === x[0]));
    const out = base.concat(add);
    if (b.phase >= 1) out.push(['combo', {}]);
    return out;
  }
  // Точка прицела с упреждением: босс бьёт туда, куда герой идёт.
  function leadAt(b, p, t) {
    const k = (b.lead || 0) * t;
    return [p.x + (p.vx || 0) * k, p.y + (p.vy || 0) * k];
  }
  // Время сигнала приёма; не короче минимума замаха (очередь залпов и нова в поздних фазах были 0,21–0,33 с).
  const W = (b, w) => Math.max(AI().WIND_MIN, w * (b.tele || 1));
  const SP = (b, v) => v * (b.projK || 1);
  const elc = (world, b) => (world.D.elements[b.el] ? world.D.elements[b.el].color : '#ff5c5c');
  function hz(world, b, h) { h.owner = 'enemy'; h.boss = b; h.color = h.color || 'red'; return world.addHazard(h); }
  function arenaPoint(world, b, minClear) {
    const a = b.arena;
    return world.nav.randomSpawn(world.rng, a.x, a.y, a.r * 0.8, minClear || 10, null, 0) || [a.x, a.y];
  }

  // Механизм арены может заменить паттерн своим вариантом; иначе — общая библиотека.
  function run(world, b, name, prm) {
    const d = SA.Arena.pattern(world, b, name, prm);
    return d !== undefined ? d : generic(world, b, name, prm);
  }

  // Возвращает длительность паттерна (с).
  function generic(world, b, name, prm) {
    // в поздних фазах приёмы повторяются чаще и плотнее
    const p = b.tgt || world.player, rep = (prm.repeat || 1) + (b.phase >= 1 ? 1 : 0), dense = b.phase >= 1 ? 1.25 : 1.1;
    switch (name) {
      case 'fan': {
        const n = Math.round((prm.n || 7) * dense), spread = prm.spread || 70, wind = W(b, prm.windup || 0.7);
        for (let i = 0; i < rep; i++) {
          world.after(i * 0.75, () => {
            if (b.dead) return;
            const q = leadAt(b, p, 0.6), a = U.angTo(b.x, b.y, q[0], q[1]);
            hz(world, b, { telegraphOnly: true, shape: { kind: 'cone', x: b.x, y: b.y, r: 170, a, w: U.deg(spread + 8) }, t: wind, active: 0 });
            world.after(wind, () => { if (!b.dead) AI().fireFan(world, b, a, n, spread, SP(b, prm.speed || 130), dmgOf(b, prm), { kind: 'petal', r: 7 }); }, b.tag);
          }, b.tag);
        }
        return rep * 0.75 + 0.5;
      }
      case 'ring': {
        const n = Math.round((prm.n || 16) * dense), wind = W(b, prm.windup || 0.7);
        for (let i = 0; i < rep; i++) {
          world.after(i * 0.7, () => {
            if (b.dead) return;
            hz(world, b, { telegraphOnly: true, shape: { kind: 'circle', x: b.x, y: b.y, r: b.r + 18 }, t: wind, active: 0 });
            world.after(wind, () => {
              if (b.dead) return;
              const off = world.rng.next() * U.TAU, gap = world.rng.int(0, n - 1);
              for (let k = 0; k < n; k++) {
                if (k === gap || k === (gap + 1) % n) continue;   // безопасный разрыв
                AI().fireFan(world, b, off + k / n * U.TAU, 1, 0, SP(b, prm.speed || 110), dmgOf(b, prm), { r: 7, life: 3.2 });
              }
            }, b.tag);
          }, b.tag);
        }
        return rep * 0.7 + wind;
      }
      case 'spiral': {
        const arms = (prm.arms || 5) + (b.phase >= 1 ? 1 : 0), dur = prm.dur || 3, wind = W(b, 0.8);
        hz(world, b, { telegraphOnly: true, shape: { kind: 'ring', x: b.x, y: b.y, r1: b.r, r2: b.r + 26 }, t: wind, active: 0 });
        const start = world.rng.next() * U.TAU, dir = world.rng.chance(0.5) ? 1 : -1;
        const steps = Math.floor(dur / 0.22);
        for (let s = 0; s < steps; s++) {
          world.after(wind + s * 0.22, () => {
            if (b.dead) return;
            const base = start + dir * s * 0.2;
            for (let k = 0; k < arms; k++) AI().fireFan(world, b, base + k / arms * U.TAU, 1, 0, SP(b, prm.speed || 95), dmgOf(b, prm), { kind: 'petal', r: 7, life: 3.4 });
          }, b.tag);
        }
        return wind + dur + 0.3;
      }
      case 'lines': {
        const count = (prm.count || 1) + (b.phase >= 1 ? 1 : 0), interval = prm.interval || 0.6, len = prm.len || 300, w = prm.w || 30, wind = W(b, prm.windup || 0.9);
        for (let i = 0; i < count; i++) {
          world.after(i * interval, () => {
            if (b.dead) return;
            const q = leadAt(b, p, wind), a = U.angTo(b.x, b.y, q[0], q[1]);
            hz(world, b, { shape: { kind: 'line', x: b.x, y: b.y, a, len, w }, t: wind, active: 0.2, dmg: dmgOf(b, prm), fx: { kind: 'thrust', a, len } });
          }, b.tag);
        }
        return count * interval + wind + 0.2;
      }
      case 'cross': {
        const wind = W(b, prm.windup || 1.0);
        for (let i = 0; i < rep; i++) {
          world.after(i * 1.4, () => {
            if (b.dead) return;
            const base = prm.diag ? Math.PI / 4 : 0;
            for (let k = 0; k < 4; k++) {
              const a = base + k * Math.PI / 2;
              hz(world, b, { shape: { kind: 'line', x: b.x, y: b.y, a, len: 420, w: 34 }, t: wind, active: 0.2, dmg: dmgOf(b, prm), fx: { kind: 'thrust', a, len: 420 } });
            }
            // шипы на подсвеченных клетках вокруг героя
            world.after(wind + 0.2, () => cells(world, b, { count: prm.spikes || 6, r: 30, dmg: prm.dmg, stay: prm.stay }, 'player'), b.tag);
          }, b.tag);
        }
        return rep * 1.4 + wind + 1.0;
      }
      case 'cells': {
        if (prm.seq) {
          const count = prm.count || 4;
          for (let i = 0; i < count; i++) {
            world.after(i * 0.5, () => {
              if (b.dead) return;
              const q = leadAt(b, p, 0.5);
              hz(world, b, { shape: { kind: 'circle', x: q[0], y: q[1], r: prm.r || 60 }, t: W(b, 1.0), active: 0.25, dmg: dmgOf(b, prm), fx: { kind: 'impact', r: prm.r || 60 } });
            }, b.tag);
          }
          return count * 0.5 + W(b, 1.0) + 0.2;
        }
        cells(world, b, prm, prm.around || 'player');
        return W(b, 1.0) + 0.5;
      }
      case 'chase': {
        const count = prm.count || 1, dur = prm.dur || 3, r = prm.r || 48;
        for (let i = 0; i < count; i++) {
          const off = i * 1.6;
          const h = hz(world, b, {
            shape: { kind: 'circle', x: p.x + Math.cos(off) * 50 * i, y: p.y + Math.sin(off) * 50 * i, r }, t: dur, active: 0.25, dmg: dmgOf(b, prm), chase: true,
            fx: { kind: 'impact', r }, trailT: 0,
            follow: (hh, dt) => {
              if (hh.t <= 0.6) return; // последние 0.6 с метка фиксируется
              const sp = p.speed * (prm.zigzag ? 0.6 : 0.85), a = U.angTo(hh.shape.x, hh.shape.y, p.x, p.y), d = U.dist(hh.shape.x, hh.shape.y, p.x, p.y);
              hh.shape.x += Math.cos(a) * Math.min(d, sp * dt); hh.shape.y += Math.sin(a) * Math.min(d, sp * dt);
              if (prm.zigzag) { const zz = Math.sin(hh.age * 4.2) * 120 * dt; hh.shape.x += -Math.sin(a) * zz; hh.shape.y += Math.cos(a) * zz; }
              if (prm.trail && (hh.trailT -= dt) <= 0) {
                hh.trailT = 0.25;
                hz(world, b, { shape: { kind: 'circle', x: hh.shape.x, y: hh.shape.y, r: 16 }, t: 0.5, active: 1.6, persist: true, tick: 0.4, tickT: 0, dmg: dmgOf(b, prm, 0.3), color: 'purple' });
              }
            },
          });
          if (prm.onMark) prm.onMark(h, i);
        }
        b.moveWhileBusy = true;
        return dur + 0.4;
      }
      case 'dash': {
        const wind = W(b, prm.windup || 0.7), w = prm.w || b.r * 2;
        for (let i = 0; i < rep; i++) {
          world.after(i * (wind + 0.75), () => {
            if (b.dead) return;
            const q = leadAt(b, p, wind * 0.6), a = U.angTo(b.x, b.y, q[0], q[1]);
            const len = Math.min(320, U.dist(b.x, b.y, p.x, p.y) + 80);
            hz(world, b, { telegraphOnly: true, shape: { kind: 'line', x: b.x, y: b.y, a, len, w }, t: wind, active: 0 });
            world.after(wind, () => {
              if (b.dead) return;
              b.dashing = true;
              let t = len / 380, trailT = 0, way = 0;
              const hitSet = new Set();
              const tick = () => {
                if (b.dead) { b.dashing = false; return; }
                const dt = 1 / 60;
                const moved = world.nav.move(b, Math.cos(a) * 380 * dt, Math.sin(a) * 380 * dt);
                for (const h of world.heroes) if (!h.down && !hitSet.has(h) && U.dist(b.x, b.y, h.x, h.y) < b.r + h.r + 4 && world.damageHero(h, dmgOf(b, prm))) hitSet.add(h);
                way += 380 * dt;
                // prm.gaps: след дугами — через каждые ~100 px остаётся незажжённый промежуток
                if (prm.trail && (trailT -= dt) <= 0 && !(prm.gaps && (way % 150) > 100)) { trailT = 0.08; hz(world, b, { shape: { kind: 'circle', x: b.x, y: b.y, r: 18 }, t: 0.3, active: 2.0, persist: true, tick: 0.4, tickT: 0, dmg: dmgOf(b, prm, 0.3) }); }
                t -= dt;
                if (t > 0 && moved) world.after(dt, tick, b.tag); else b.dashing = false;
              };
              tick();
              world.emit('sfx', { name: 'dash' });
            }, b.tag);
          }, b.tag);
        }
        return rep * (wind + 0.75) + 0.3;
      }
      case 'slam': {
        const r = prm.r || 90, wind = W(b, prm.windup || 1.0);
        const a = U.angTo(b.x, b.y, p.x, p.y);
        const shape = prm.arc ? { kind: 'cone', x: b.x, y: b.y, r, a, w: U.deg(prm.arc) } : { kind: 'circle', x: b.x, y: b.y, r };
        hz(world, b, { shape, t: wind, active: 0.25, dmg: dmgOf(b, prm), fx: { kind: prm.arc ? 'slashBig' : 'impact', a, r } });
        world.after(wind, () => world.emit('shake', { power: 6 }), b.tag);
        return wind + 0.5;
      }
      case 'summon': {
        const alive = world.enemies.filter((e) => e.summoned && !e.dead).length;
        const n = Math.max(0, Math.min(prm.n || 1, 4 - alive));
        const pool = world.level.enemies;
        for (let i = 0; i < n; i++) {
          const type = prm.type || world.rng.pick(pool);
          const pt = world.nav.randomSpawn(world.rng, b.x, b.y, 110, world.D.enemies[type].r + 2, p, 70);
          if (!pt) continue;
          const e = AI().makeEnemy(world, type, pt[0], pt[1], { summoned: true, hpMul: 0.7 });
          world.enemies.push(e);
          world.emit('fx', { kind: 'portal', x: pt[0], y: pt[1] });
        }
        world.emit('dmg', { x: b.x, y: b.y - b.h - 6, v: SA.T('Призыв!'), color: '#ffb36b', small: true });
        return 1.2;
      }
      case 'shockwave': {
        const count = prm.count || 2, delay = prm.delay || 0.8, speed = SP(b, prm.speed || 160), width = prm.width || 18, maxR = (b.arena ? b.arena.r : 200) + 40, tw = W(b, 0.7);
        hz(world, b, { telegraphOnly: true, shape: { kind: 'circle', x: b.x, y: b.y, r: b.r + 30 }, t: tw, active: 0 });
        for (let i = 0; i < count; i++) {
          world.after(tw + i * delay, () => {
            if (b.dead) return;
            const cx = b.x, cy = b.y;
            const hitSet = new Set();
            hz(world, b, {
              shape: { kind: 'ring', x: cx, y: cy, r1: 0, r2: width }, t: 0, active: maxR / speed, persist: true, tick: 0.05, tickT: 0, dmg: 0, wave: true,
              follow: (hh, dt) => {
                if (hh.t > 0) return;
                hh.shape.r1 += speed * dt; hh.shape.r2 = hh.shape.r1 + width;
                for (const h of world.heroes) if (!h.down && !hitSet.has(h) && SA.Combat.inShape(hh.shape, h.x, h.y, h.r * 0.5) && world.damageHero(h, dmgOf(b, prm))) hitSet.add(h);
              },
            });
            world.emit('sfx', { name: 'heavy' });
          }, b.tag);
        }
        return tw + count * delay + 0.5;
      }
      case 'beam': {
        const arms = prm.arms || 1, dur = prm.dur || 3, wind = W(b, prm.windup || 1.0), turn = U.deg((prm.turn || 40) * (1 + 0.15 * b.phase)) * (world.rng.chance(0.5) ? 1 : -1), len = 380;
        const a0 = U.angTo(b.x, b.y, p.x, p.y);
        for (let k = 0; k < arms; k++) {
          const off = a0 + k / arms * U.TAU;
          hz(world, b, { telegraphOnly: true, shape: { kind: 'line', x: b.x, y: b.y, a: off, len, w: 26 }, t: wind, active: 0 });
          world.after(wind, () => {
            if (b.dead) return;
            hz(world, b, {
              shape: { kind: 'line', x: b.x, y: b.y, a: off, len, w: 26 }, t: 0, active: dur, persist: true, tick: 0.3, tickT: 0, dmg: dmgOf(b, prm, 0.55), beam: true,
              follow: (hh, dt) => { hh.shape.a += turn * dt; hh.shape.x = b.x; hh.shape.y = b.y; if (b.dead) hh.dead = true; },
            });
          }, b.tag);
        }
        return wind + dur + 0.3;
      }
      case 'lanes': {
        const a = b.arena || { x: b.x, y: b.y, r: 200 };
        const count = prm.count || 4, horiz = world.rng.chance(0.5), D2 = a.r * 2.2, laneW = D2 / (count * 2);
        const wave = (shift) => {
          for (let i = 0; i < count; i++) {
            const o = -a.r * 1.1 + laneW * (i * 2 + shift) + laneW / 2;
            const x = horiz ? a.x - a.r * 1.2 : a.x + o, y = horiz ? a.y + o : a.y - a.r * 1.2;
            hz(world, b, { shape: { kind: 'line', x, y, a: horiz ? 0 : Math.PI / 2, len: a.r * 2.4, w: laneW }, t: W(b, 1.2), active: 0.3, dmg: dmgOf(b, prm), fx: { kind: 'roots' } });
          }
        };
        wave(0);
        world.after(W(b, 1.2) + 0.45, () => { if (!b.dead) wave(1); }, b.tag);
        return W(b, 1.2) * 2 + 0.8;
      }
      case 'shield': {
        b.shieldTime = prm.dur || 3;
        world.emit('dmg', { x: b.x, y: b.y - b.h - 6, v: SA.T('Щит!'), color: '#9ad1ff', small: true });
        b.moveWhileBusy = true;
        if (b.strikes) b.strikes.push(world.time + b.shieldTime);
        world.after(b.shieldTime, () => { if (!b.dead) AI().fireFan(world, b, U.angTo(b.x, b.y, p.x, p.y), 7, 70, SP(b, 140), dmgOf(b, prm), { r: 7 }); }, b.tag);
        return b.shieldTime + 0.4;
      }
      case 'decoys': {
        const n = prm.n || 2;
        world.emit('fx', { kind: 'poof', x: b.x, y: b.y - b.h * 0.4, color: '#c9b6ff' });
        const bp = arenaPoint(world, b, b.r); b.x = bp[0]; b.y = bp[1];
        const fakes = [];
        for (let i = 0; i < n; i++) {
          const pt = arenaPoint(world, b, b.r);
          const d = { kind: 'enemy', decoyOf: b, type: b.type, def: b.def, name: b.name, sprite: b.sprite, tint: b.tint, x: pt[0], y: pt[1], r: b.r, h: b.h,
            hp: 1, maxHp: 1, el: b.el, speed: b.speed, face: 0, dir: 'down', walkT: 0, status: {}, vulnTime: 0, shieldTime: 0, invuln: 0, hurt: 0,
            contactCd: 9, spawnT: 0, alpha: 0.85, lifeT: 5, summoned: true, atkCd: 99 };
          world.enemies.push(d); fakes.push(d);
          world.emit('fx', { kind: 'poof', x: pt[0], y: pt[1] - b.h * 0.4, color: '#c9b6ff' });
        }
        if (b.strikes) b.strikes.push(world.time + 1.1);
        world.after(1.1, () => {
          for (const src of [b].concat(fakes)) if (!src.dead) AI().fireFan(world, src, U.angTo(src.x, src.y, p.x, p.y), 5, 50, SP(b, 120), dmgOf(b, prm, src === b ? 1 : 0.6), { kind: 'petal', r: 7 });
        }, b.tag);
        return 2.4;
      }
      // очередь прицельных залпов по три снаряда с упреждением
      case 'volley': {
        const count = prm.count || 4, gap = 0.42;
        for (let i = 0; i < count; i++) {
          world.after(i * gap, () => {
            if (b.dead) return;
            const wind = W(b, 0.4), q = leadAt(b, p, 0.5), a = U.angTo(b.x, b.y, q[0], q[1]);
            hz(world, b, { telegraphOnly: true, shape: { kind: 'line', x: b.x, y: b.y, a, len: 200, w: 10 }, t: wind, active: 0 });
            world.after(wind, () => { if (!b.dead) AI().fireFan(world, b, a, 3, 16, SP(b, 175), dmgOf(b, prm, 0.8), { r: 6 }); }, b.tag);
          }, b.tag);
        }
        return count * gap + W(b, 0.4) + 0.3;
      }
      // «дождь»: удары падают по всей арене волной, первые — у героя
      case 'rain': {
        const n = prm.n || 12, r = prm.r || 34, step = prm.seq ? 0.16 : 0.09;
        for (let i = 0; i < n; i++) {
          world.after(i * step, () => {
            if (b.dead) return;
            let x, y;
            if (i < 3) { const q = leadAt(b, p, 0.6); x = q[0] + (i ? (world.rng.next() - 0.5) * 120 : 0); y = q[1] + (i ? (world.rng.next() - 0.5) * 90 : 0); }
            else { const pt = b.arena ? arenaPoint(world, b, 6) : [p.x + (world.rng.next() - 0.5) * 300, p.y + (world.rng.next() - 0.5) * 220]; x = pt[0]; y = pt[1]; }
            hz(world, b, { shape: { kind: 'circle', x, y, r }, t: W(b, 0.95), active: 0.25, dmg: dmgOf(b, prm), fx: { kind: 'impact', r } });
            if (prm.stay) hz(world, b, { shape: { kind: 'circle', x, y, r }, t: W(b, 0.95), active: prm.stay, persist: true, tick: 0.5, tickT: 0.5, dmg: dmgOf(b, prm, 0.3), color: 'purple' });
          }, b.tag);
        }
        return n * step + W(b, 0.95) + 0.3;
      }
      // нова: два быстрых кольца со смещёнными разрывами
      case 'nova': {
        const n = prm.n || 18, wind = W(b, 0.55);
        hz(world, b, { telegraphOnly: true, shape: { kind: 'circle', x: b.x, y: b.y, r: b.r + 40 }, t: wind, active: 0 });
        for (let j = 0; j < 2; j++) {
          world.after(wind + j * 0.35, () => {
            if (b.dead) return;
            const off = world.rng.next() * U.TAU, gap = world.rng.int(0, n - 1);
            for (let k = 0; k < n; k++) {
              if (k === gap || k === (gap + 1) % n || k === (gap + 2) % n) continue;
              AI().fireFan(world, b, off + k / n * U.TAU, 1, 0, SP(b, 125 + j * 25), dmgOf(b, prm), { r: 7, life: 3.2 });
            }
            world.emit('sfx', { name: 'heavy' });
          }, b.tag);
        }
        return wind + 0.35 + 0.6;
      }
      // связка: два приёма подряд с наложением — с фазы 2
      case 'combo': {
        const opts = b.def.phases[b.phase].patterns.concat(EXTRA[b.baseEl] || DEFAULT_EXTRA)
          .filter((x) => !['summon', 'combo', 'shield', 'decoys'].includes(x[0]) && !(x[1] && x[1].sig));
        if (opts.length < 2) return 0.5;
        const A = world.rng.pick(opts), Bp = world.rng.pick(opts.filter((x) => x[0] !== A[0]).concat([A]));
        const d1 = run(world, b, A[0], A[1] || {});
        world.after(d1 * 0.55, () => { if (!b.dead) run(world, b, Bp[0], Bp[1] || {}); }, b.tag);
        return d1 * 0.55 + Math.max(1.6, d1 * 0.7);
      }
    }
    return 1;
  }

  // Падающие объекты/шипы: зоны вокруг героя или по арене.
  function cells(world, b, prm, around) {
    const p = b.tgt || world.player, count = Math.round((prm.count || 5) * (b.phase >= 1 ? 1.4 : 1.2)), r = prm.r || 34;
    for (let i = 0; i < count; i++) {
      let x, y;
      if (around === 'arena' && b.arena) { const pt = arenaPoint(world, b, 6); x = pt[0]; y = pt[1]; }
      else if (i === 0) { x = p.x; y = p.y; }
      else { const a = world.rng.next() * U.TAU, d = 40 + world.rng.next() * 100; x = p.x + Math.cos(a) * d; y = p.y + Math.sin(a) * d; }
      hz(world, b, { shape: { kind: 'circle', x, y, r }, t: W(b, 1.0) + i * 0.05, active: 0.25, dmg: dmgOf(b, prm), fx: { kind: 'impact', r } });
      // prm.stay: отмеченная клетка ещё какое-то время опасна — на неё нельзя возвращаться
      if (prm.stay) hz(world, b, { shape: { kind: 'circle', x, y, r }, t: W(b, 1.0) + i * 0.05, active: prm.stay, persist: true, tick: 0.5, tickT: 0.5, dmg: dmgOf(b, prm, 0.35), color: 'purple' });
    }
  }

  return { make, update, generic, hz, dmgOf };
})();
