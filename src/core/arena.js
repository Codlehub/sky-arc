// Механизмы боссовых арен: объекты (обелиски, пилоны, клапаны, колонны…) и связка
// «фирменная опасность → ответ игрока» для каждого из 25 боссов (таблица 3.2 единого документа).
// Правила:
//  • позиции берутся только из пола комнаты (room.reg) — карта может быть любой (Бездна);
//  • объекты не имеют коллизии — не могут перекрыть единственный проход;
//  • сломать — обычной атакой (мишень-заместитель в world.enemies, её видит автоприцел), включить — E (world.props);
//  • механизм только ускоряет и облегчает бой: неиспользованный не делает босса неубиваемым, любая защита истекает сама;
//  • время сигналов не зависит от размера пати, случайность — только world.rng.
SA.Arena = (function () {
  const U = SA.U;
  const B = () => SA.Bosses, inShape = (s, x, y, r) => SA.Combat.inShape(s, x, y, r), AI = () => SA.AI;

  // ---------------- рабочее место: состояние арены одного босса ----------------
  function attach(world, b) {
    const a = { world, boss: b, room: b.arena, objects: [], hints: {}, mods: [], pts: {}, pushes: [], time: 0, guardT: 0, hpLast: b.hp, cx: b.x, cy: b.y, R: 220 };
    b.mech = a;
    world.arena = a;
    if (!a.room || !a.room.reg) return a;
    const pts = points(a, 12);
    if (pts.length) {
      let sx = 0, sy = 0, sd = 0;
      for (const p of pts) { sx += p[0]; sy += p[1]; }
      a.cx = sx / pts.length; a.cy = sy / pts.length;
      for (const p of pts) sd += U.dist(p[0], p[1], a.cx, a.cy);
      a.R = Math.max(120, sd / pts.length * 1.5);   // для круга средний радиус = 2/3 R
    }
    // при гибели босса объекты исчезают раньше общей зачистки врагов
    const prev = world.onEnemyKilled;
    world.onEnemyKilled = (e) => { if (e === b) clear(a); if (prev) prev(e); };
    const rec = RECIPES[b.type];
    a.mods = rec ? rec() : [];
    for (const m of a.mods) if (m.setup) m.setup(a);
    return a;
  }

  function clear(a) {
    for (const o of a.objects) { dropTarget(a, o); dropUse(a, o); }
    a.objects = []; a.mods = []; a.pushes = []; a.water = null; a.lava = null;
    a.world.arena = null;
  }

  // Точки пола комнаты с запасом до стен, не в дверях.
  function points(a, clear) {
    if (a.pts[clear]) return a.pts[clear];
    const nav = a.world.nav, reg = a.room.reg, out = [];
    for (const i of reg.cells) {
      if (nav.clr[i] < clear || reg.doorDist[i] < 4) continue;
      out.push([(i % nav.w + 0.5) * nav.cell, (Math.floor(i / nav.w) + 0.5) * nav.cell]);
    }
    return (a.pts[clear] = out);
  }
  // Ближайшая к (x,y) свободная точка пола этой комнаты.
  function snap(a, x, y, clear) {
    const nav = a.world.nav, reg = a.room.reg;
    return nav.safeDrop(x, y, clear || 12, (px, py) => nav.inRegion(reg, px, py)) || [a.cx, a.cy];
  }
  // n точек по кольцу вокруг центра комнаты (frac — доля радиуса): разнесены и не наезжают на другие объекты.
  function ring(a, n, frac, opt) {
    opt = opt || {};
    const pts = points(a, opt.clear || 14), sep = opt.sep || 80, out = [];
    const a0 = opt.a0 !== undefined ? opt.a0 : a.world.rng.next() * U.TAU;
    const far = (p, s) => out.every((q) => U.dist(p[0], p[1], q[0], q[1]) >= s) && a.objects.every((o) => o.floor || U.dist(p[0], p[1], o.x, o.y) >= s * 0.6);
    const nearest = (list, tx, ty) => { let best = null, bd = Infinity; for (const p of list) { const d = U.dist2(p[0], p[1], tx, ty); if (d < bd) { bd = d; best = p; } } return best; };
    for (let k = 0; k < n; k++) {
      const ang = a0 + k / n * U.TAU, tx = a.cx + Math.cos(ang) * a.R * frac, ty = a.cy + Math.sin(ang) * a.R * frac;
      const p = nearest(pts.filter((q) => far(q, sep)), tx, ty) || nearest(pts.filter((q) => far(q, sep / 2)), tx, ty) || snap(a, tx, ty);
      if (p) out.push(p);
    }
    return out;
  }
  // Регулярная сетка клеток по полу комнаты.
  function grid(a, step, clear) {
    const nav = a.world.nav, reg = a.room.reg, R = a.R * 1.35, out = [];
    let i = 0;
    for (let y = a.cy - R + step / 2; y < a.cy + R; y += step, i++) {
      let j = 0;
      for (let x = a.cx - R + step / 2; x < a.cx + R; x += step, j++) if (nav.inRegion(reg, x, y) && nav.clearAt(x, y) >= clear) out.push({ x, y, i, j });
    }
    return out;
  }
  function shuffled(rng, arr) {
    const o = arr.slice();
    for (let i = o.length - 1; i > 0; i--) { const j = rng.int(0, i), t = o[i]; o[i] = o[j]; o[j] = t; }
    return o;
  }

  // ---------------- объекты, мишени, кнопки ----------------
  function add(a, type, x, y, extra) {
    const o = Object.assign({ kind: 'arena', type, x, y, r: 12, h: 30, t: 0, flash: 0 }, extra || {});
    a.objects.push(o);
    return o;
  }
  // Объект, который бьют обычной атакой: мишень-заместитель в списке врагов (автоприцел, ближний и дальний бой, союзники).
  function targetOf(a, o, hits, onBreak) {
    dropTarget(a, o);
    o.hits = o.maxHits = hits; o.onBreak = onBreak;
    o.proxy = { kind: 'arenaTarget', arenaObj: o, type: a.boss.type, name: SA.T('Механизм'), def: {}, x: o.x, y: o.y, r: o.r, h: o.h, hp: 1e9, maxHp: 1e9, hp0: 1e9, el: null,
      status: { stun: 1e6 }, vulnTime: 0, shieldTime: 0, invuln: 0, front: 0, face: 0, hurt: 0, contactCd: 0, atkCd: 1e6, spawnT: 0, alpha: 1, speed: 0, dir: 'down', walkT: 0, reachOnly: true };
    a.world.enemies.push(o.proxy);
  }
  function dropTarget(a, o) {
    if (o.proxy) { o.proxy.dead = true; o.proxy.deathT = 0; o.proxy = null; }
  }
  // Объект с кнопкой E (удержание hold секунд): запись в world.props, готовый индикатор — из updateInteract.
  function useOf(a, o, label, hold, fn) {
    dropUse(a, o);
    o.onUse = fn;
    o.prop = { kind: 'prop', arenaObj: o, owner: a, type: 'arena', label, x: o.x, y: o.y, hold, holdT: 0 };
    a.world.props.push(o.prop);
  }
  function dropUse(a, o) {
    if (o.prop) { a.world.props = a.world.props.filter((p) => p !== o.prop); o.prop = null; }
  }
  const remove = (a, o) => { dropTarget(a, o); dropUse(a, o); o.gone = true; };
  function hint(a, key, text) {
    if (a.hints[key]) return;
    a.hints[key] = 1;
    a.world.emit('msg', { text });
  }

  // ---------------- кадр: E, попадания по мишеням, таймеры ----------------
  function update(world, b, dt) {
    const a = b.mech;
    a.time += dt;
    for (const ev of world.events) {
      if (ev.type !== 'propDone' || !ev.obj.arenaObj || ev.obj.owner !== a || ev.handled) continue;
      ev.handled = true;
      const o = ev.obj.arenaObj;
      if (o.onUse) { o.onUse(o); world.emit('sfx', { name: 'pick' }); }
    }
    let gone = false;
    for (const o of a.objects) {
      o.t += dt; o.flash = Math.max(0, o.flash - dt);
      if (o.ttl !== undefined && (o.ttl -= dt) <= 0) remove(a, o);
      if (o.gone) { gone = true; continue; }
      if (o.follow) { o.x = o.follow.x; o.y = o.follow.y; }
      if (o.zone) { o.x = o.zone.shape.x; o.y = o.zone.shape.y; }
      if (o.proxy) {
        const q = o.proxy;
        q.x = o.x; q.y = o.y; q.status = { stun: 1e6 };   // мишень не ходит и не копит эффекты
        if (q.hp < q.hp0) {
          q.hp0 = q.hp; o.flash = 0.15; o.hits--;
          world.emit('fx', { kind: 'spark', x: o.x, y: o.y - o.h * 0.5, color: '#ffe9a8' });
          if (o.hits <= 0) { const fn = o.onBreak; dropTarget(a, o); if (fn) fn(o); }
        }
      }
    }
    if (gone) a.objects = a.objects.filter((o) => !o.gone);
    if (a.guardT > 0 && (a.guardT -= dt) <= 0) releaseGuard(a);
    for (const m of a.mods) if (m.update) m.update(a, dt);
    if (a.pushes.length) {
      for (const f of a.pushes) {
        f.t -= dt;
        for (const h of world.aliveHeroes()) if (!h.dash) world.nav.move(h, f.vx * dt, f.vy * dt);
      }
      a.pushes = a.pushes.filter((f) => f.t > 0);
    }
    a.hpLast = b.hp;
  }

  function pattern(world, b, name, prm) {
    const a = b.mech;
    for (const m of a.mods) if (m.pattern) { const d = m.pattern(a, b, name, prm); if (d !== undefined) return d; }
    return undefined;
  }

  function onPhase(world, b) {
    const a = b.mech;
    releaseGuard(a);
    a.pushes = [];
    for (const m of a.mods) if (m.phase) m.phase(a);
  }

  // ---------------- общие приёмы ----------------
  const dmg = (a, prm, k) => B().dmgOf(a.boss, prm, k);
  const zone = (a, z) => B().hz(a.world, a.boss, z);
  // Читаемое окно после сильной атаки, когда в данных она не помечена как фирменная.
  function opening(a, dur, len) {
    const b = a.boss;
    a.world.after(dur, () => {
      if (b.dead) return;
      b.vulnTime = Math.max(b.vulnTime, len); b.busy = Math.max(b.busy, len);
      a.world.emit('dmg', { x: b.x, y: b.y - b.h - 10, v: SA.T('Уязвим!'), color: '#7dff7a' });
    }, b.tag);
  }
  // Защита с фронта на время (b.front — множитель урона спереди); снимается сама.
  function guard(a, k, len, lockNow) {
    const b = a.boss;
    b.front = k; a.guardT = len;
    if (lockNow) b.faceLock = true;
  }
  function releaseGuard(a) {
    const b = a.boss;
    b.front = 0; b.faceLock = false; a.guardT = 0; a.reflectT = 0;
  }
  // Награда за механизм: окно, оглушение, доля HP (не зависит от оружия — важно для стартового героя).
  function payoff(a, o) {
    const b = a.boss, w = a.world;
    if (b.dead) return;
    if (o.vuln) b.vulnTime = Math.max(b.vulnTime, o.vuln);
    if (o.stun) b.busy = Math.max(b.busy, o.stun);
    if (o.hp && !(b.invuln > 0)) {
      const d = Math.round(b.maxHp * o.hp);
      b.hp -= d;
      w.emit('dmg', { x: b.x, y: b.y - b.h, v: d, color: '#ffd23f', crit: true });
      if (b.hp <= 0) { w.killEnemy(b); return; }
    }
    w.emit('dmg', { x: b.x, y: b.y - b.h - 10, v: SA.T('Уязвим!'), color: '#7dff7a' });
    w.emit('shake', { power: 4 });
  }
  const killDecoys = (a) => { for (const e of a.world.enemies) if (e.decoyOf === a.boss && !e.dead) a.world.killEnemy(e); };

  // Вращающийся луч с защитой: safe(h) — герой укрыт, block(s,dt) — длина луча (преграда на пути), cancel() — заряд сорван.
  function sweep(a, prm, opt) {
    const w = a.world, b = a.boss, p = b.tgt || w.player, arms = prm.arms || 1, dur = prm.dur || 3, wind = prm.windup || 1.0;
    const turn = U.deg(prm.turn || 40) * (w.rng.chance(0.5) ? 1 : -1), LEN = 380, WID = 26, d = dmg(a, prm, 0.55), a0 = U.angTo(b.x, b.y, p.x, p.y);
    for (let k = 0; k < arms; k++) {
      const off = a0 + k / arms * U.TAU;
      const tel = zone(a, { telegraphOnly: true, shape: { kind: 'line', x: b.x, y: b.y, a: off, len: LEN, w: WID }, t: wind, active: 0 });
      if (opt.onCharge) opt.onCharge(tel);
      w.after(wind, () => {
        if (b.dead || (opt.cancel && opt.cancel())) return;
        const s = { kind: 'line', x: b.x, y: b.y, a: off, len: LEN, w: WID };
        let tickT = 0;
        const spot = opt.light ? add(a, 'lightspot', b.x, b.y, { floor: true, r: 42, ttl: dur }) : null;
        zone(a, {
          shape: s, t: 0, active: dur, persist: true, tick: 9, tickT: 9, dmg: 0, beam: true,
          follow: (z, dt) => {
            if (b.dead) { z.dead = true; return; }
            s.a += turn * dt; s.x = b.x; s.y = b.y;
            s.len = opt.block ? opt.block(s, dt) : LEN;
            if (spot) { const q = s.a - Math.sign(turn) * 0.9, r = Math.min(120, a.R * 0.5); spot.x = b.x + Math.cos(q) * r; spot.y = b.y + Math.sin(q) * r; }
            if ((tickT -= dt) > 0) return;
            tickT = 0.3;
            for (const h of w.aliveHeroes()) if (inShape(s, h.x, h.y, h.r * 0.6) && !(opt.safe && opt.safe(h))) w.damageHero(h, d, z);
          },
        });
      }, b.tag);
    }
    return wind + dur + 0.3;
  }

  // Преграда на отрезке босс → цель (укрытие адмирала).
  function coverOn(a, list, x1, y1, x2, y2) {
    let best = null, bd = Infinity;
    const L = U.dist(x1, y1, x2, y2) || 1, ux = (x2 - x1) / L, uy = (y2 - y1) / L;
    for (const c of list) {
      if (c.hp <= 0) continue;
      const along = (c.x - x1) * ux + (c.y - y1) * uy, across = Math.abs(-(c.x - x1) * uy + (c.y - y1) * ux);
      if (along < 0 || along > L + 8 || across > c.r + 10) continue;
      if (along < bd) { bd = along; best = c; }
    }
    return best;
  }

  // ---------------- механики ----------------
  const note = (name, key, text) => ({ pattern(a, b, n, prm) { if (n === name && prm.sig) hint(a, key, text); } });

  // 1.1 Кольцо лепестков с широким пробелом; остановившийся бутон — цель внутри кольца.
  function petalRing() {
    return {
      pattern(a, b, n, prm) {
        if (n !== 'spiral' || !prm.sig) return;
        const w = a.world, wind = 0.9, dur = prm.dur || 3, R = U.clamp(a.R * 0.55, 90, 140), gapW = U.deg(b.phase ? 80 : 105), spin = U.deg(50) * (w.rng.chance(0.5) ? 1 : -1);
        const cx = b.x, cy = b.y, tg = b.tgt || w.player, gapA = U.angTo(cx, cy, tg.x, tg.y);
        hint(a, 'bud', SA.T('Войдите в пробел кольца и ударьте бутон, когда он замрёт'));
        zone(a, { telegraphOnly: true, shape: { kind: 'ring', x: cx, y: cy, r1: R, r2: R + 28, gapA, gapW }, t: wind, active: 0, color: 'pink' });
        w.after(wind, () => {
          if (b.dead) return;
          const s = { kind: 'ring', x: cx, y: cy, r1: R, r2: R + 28, gapA, gapW };
          zone(a, { shape: s, t: 0, active: dur, persist: true, tick: 0.3, tickT: 0, dmg: dmg(a, prm, 0.7), color: 'pink', follow: (z, dt) => { s.gapA += spin * dt; } });
          const bud = add(a, 'bud', cx, cy, { r: 14, h: 26, orbit: gapA, orbitR: R * 0.55, moving: true, cx, cy });
          a.bud = bud;
          w.after(dur * 0.6, () => {
            if (bud.gone) return;
            bud.moving = false;
            const pt = snap(a, bud.x, bud.y, 10); bud.x = pt[0]; bud.y = pt[1];
            targetOf(a, bud, 3, (o) => { remove(a, o); payoff(a, { hp: 0.04, vuln: 4, stun: 2 }); });
            w.after(dur * 0.4 + 2.5, () => { if (!bud.gone) remove(a, bud); }, b.tag);
          }, b.tag);
        }, b.tag);
        return wind + dur + 0.3;
      },
      update(a, dt) {
        const o = a.bud;
        if (o && o.moving) { o.orbit += dt * 1.4; o.x = o.cx + Math.cos(o.orbit) * o.orbitR; o.y = o.cy + Math.sin(o.orbit) * o.orbitR; }
      },
      phase(a) { if (a.bud && !a.bud.gone) remove(a, a.bud); },
    };
  }

  // 1.2 Шипы остаются на отмеченных клетках.
  function thornMarks() {
    return { pattern(a, b, n, prm) {
      if (n !== 'cross' || !prm.sig) return;
      hint(a, 'thorn', SA.T('Шипы остаются на отметках: уходите по диагонали и не возвращайтесь'));
      return B().generic(a.world, b, 'cross', Object.assign({}, prm, { stay: 3.5 }));
    } };
  }

  // 1.4 Знамя защищает фронт; после третьего выпада босс не разворачивается — окно для обхода.
  function banner() {
    return {
      setup(a) { a.banner = add(a, 'banner', a.boss.x, a.boss.y, { r: 8, h: 54 }); add(a, 'arc', 0, 0, { floor: true }); },
      update(a) { const b = a.boss, o = a.banner; o.x = b.x + Math.cos(b.face) * 30; o.y = b.y + Math.sin(b.face) * 16 + 2; },
      pattern(a, b, n, prm) {
        if (n !== 'lines' || !prm.sig) return;
        hint(a, 'banner', SA.T('Знамя закрывает фронт: после третьего выпада зайдите сбоку'));
        const d = B().generic(a.world, b, n, prm);
        guard(a, 0.2, d + (prm.vuln || 2) + 0.3);
        a.world.after(d, () => { if (!b.dead) b.faceLock = true; }, b.tag);
        return d;
      },
    };
  }

  // 1.5 Корни делят арену на дорожки, по занятым идёт вихрь; одна дорожка свободна.
  function rootLanes() {
    return { pattern(a, b, n, prm) {
      if (n !== 'lanes') return;
      const w = a.world, count = prm.count || 4, horiz = w.rng.chance(0.5), D = a.R * 2.3, laneW = D / count, wind = 1.3, speed = 320;
      // свободной выбирается дорожка, где есть пол
      const tally = new Array(count).fill(0);
      for (const p of points(a, 10)) { const k = Math.floor(((horiz ? p[1] - a.cy : p[0] - a.cx) + D / 2) / laneW); if (k >= 0 && k < count) tally[k]++; }
      const top = Math.max.apply(null, tally), ok = [];
      tally.forEach((v, i) => { if (v >= top * 0.5) ok.push(i); });
      const free = w.rng.pick(ok);
      const ang = horiz ? 0 : Math.PI / 2, ca = Math.cos(ang), sa = Math.sin(ang), dur = wind + D / speed + 0.2;
      hint(a, 'lanes', SA.T('Корни делят арену: перейдите на свободную зелёную дорожку и бейте после вихря'));
      for (let i = 0; i < count; i++) {
        const off = -D / 2 + laneW * (i + 0.5), x = horiz ? a.cx - D / 2 : a.cx + off, y = horiz ? a.cy + off : a.cy - D / 2;
        if (i === free) { add(a, 'freelane', x, y, { floor: true, ang, len: D, w: laneW, ttl: dur }); continue; }
        zone(a, { telegraphOnly: true, shape: { kind: 'line', x, y, a: ang, len: D, w: laneW * 0.94 }, t: wind, active: 0 });
        const s = { kind: 'circle', x, y, r: laneW * 0.42 };
        zone(a, { shape: s, t: wind, active: D / speed, persist: true, tick: 0.2, tickT: 0, dmg: dmg(a, prm), follow: (z, dt) => { if (z.t <= 0) { s.x += ca * speed * dt; s.y += sa * speed * dt; } } });
      }
      if (!prm.sig) opening(a, dur, 2);
      return dur;
    } };
  }

  // 2.1 Облако пыльцы идёт зигзагом вокруг светящейся сердцевины и взрывается.
  function pollen() {
    return { pattern(a, b, n, prm) {
      if (n !== 'chase' || !prm.sig) return;
      hint(a, 'pollen', SA.T('Следите за сердцевиной облака: перед взрывом выйдите из него'));
      return B().generic(a.world, b, n, Object.assign({}, prm, { zigzag: true, onMark: (h) => { add(a, 'pollen', h.shape.x, h.shape.y, { floor: true, zone: h, r: h.shape.r, ttl: h.t + 0.2 }); } }));
    } };
  }

  // 2.2 Метка под героем; за ней ползут корни.
  function rootMark() {
    return { pattern(a, b, n, prm) {
      if (n !== 'chase' || !prm.sig) return;
      hint(a, 'rootmark', SA.T('Корни ползут за меткой: уведите её подальше от босса'));
      const p = b.tgt || a.world.player;
      add(a, 'rootmark', p.x, p.y, { floor: true, follow: p, r: 22, ttl: prm.dur || 3 });
    } };
  }

  // 2.3 / 5.1 Иллюзии: настоящий оставляет след; фонарь или зеркало открывают его.
  function illusion(cfg) {
    return {
      setup(a) {
        const pt = ring(a, 1, 0.7)[0], o = add(a, cfg.type, pt[0], pt[1], { r: 12, h: 46, lit: 0, cd: 0 });
        a.reveal = o; a.trailT = 0;
        const arm = () => useOf(a, o, cfg.label, 0.6, () => {
          o.lit = 5; o.cd = 13; dropUse(a, o);
          killDecoys(a);
          a.world.emit('fx', { kind: 'nova', x: o.x, y: o.y - 20, r: 90, color: cfg.color });
          payoff(a, { vuln: 3 });
          a.world.emit('msg', { text: cfg.done });
        });
        o.arm = arm; arm();
      },
      update(a, dt) {
        const o = a.reveal, b = a.boss;
        if (!o) return;
        o.lit = Math.max(0, o.lit - dt);
        if (o.cd > 0 && (o.cd -= dt) <= 0) o.arm();
        if (a.world.enemies.some((e) => e.decoyOf === b && !e.dead) && (a.trailT -= dt) <= 0) {
          a.trailT = 0.2;
          add(a, 'truetrail', b.x, b.y, { floor: true, r: b.r, ttl: 1.4, color: cfg.color, ttl0: 1.4 });
        }
      },
      pattern(a, b, n, prm) {
        if (n !== 'decoys' || !prm.sig) return;
        hint(a, 'illusion', cfg.hint);
        if (a.reveal && a.reveal.lit > 0) {
          const d = B().generic(a.world, b, n, prm);
          killDecoys(a);
          return d;
        }
      },
    };
  }

  // 2.4 / 5.2 Щит с отмеченной стороны отражает удары; зайдите с другой.
  function sideShield(copy) {
    return {
      setup(a) { add(a, 'arc', 0, 0, { floor: true }); },
      update(a, dt) {
        const b = a.boss, w = a.world;
        if (a.reflectT > 0) {
          a.reflectT -= dt;
          if (b.hp < a.hpLast && a.time - (a.lastRefl || -9) > 0.4) {
            for (const h of w.aliveHeroes()) {
              if (!(h.swing > 0 || h.shot > 0)) continue;
              if (Math.abs(U.angDiff(b.face, U.angTo(b.x, b.y, h.x, h.y))) > 0.9) continue;
              a.lastRefl = a.time;
              w.damageHero(h, b.def.dmg * b.dmgMul * 0.35);
              w.emit('dmg', { x: b.x, y: b.y - b.h - 6, v: SA.T('Отражено!'), color: '#9ad1ff', small: true });
              break;
            }
          }
        }
        if (copy) { const p = b.tgt || w.player; if (p.dash && p.dash.roll) a.lastMove = 'dash'; else if (p.castT > 0 && p.castKind === 'skill') a.lastMove = 'ring'; }
      },
      pattern(a, b, n, prm) {
        if (n !== 'shield') return;
        const w = a.world, dur = prm.dur || 3, p = b.tgt || w.player;
        hint(a, 'side', SA.T('Щит отражает удары спереди: смените сторону'));
        b.face = U.angTo(b.x, b.y, p.x, p.y);
        guard(a, 0.12, dur + 0.1, true);
        a.reflectT = dur;
        w.emit('dmg', { x: b.x, y: b.y - b.h - 6, v: SA.T('Щит!'), color: '#9ad1ff', small: true });
        w.after(dur, () => {
          if (b.dead) return;
          releaseGuard(a);
          // копия: дуэлянт повторяет последний приём героя (кувырок — выпад, навык — кольцо)
          const mv = copy ? a.lastMove : null;
          a.lastMove = null;
          if (mv) { hint(a, 'copy', SA.T('Дуэлянт повторяет ваш приём: выдержите паузу и бейте после него')); B().generic(w, b, mv, {}); }
          else AI().fireFan(w, b, U.angTo(b.x, b.y, (b.tgt || w.player).x, (b.tgt || w.player).y), 5, 50, 140, dmg(a, prm), { r: 7 });
        }, b.tag);
        return dur + 0.4;
      },
    };
  }

  // 2.5 Обелиски: E включает свет, внутри него луч не бьёт.
  function obelisks() {
    return {
      setup(a) {
        a.obelisks = ring(a, 3, 0.66, { sep: 110 }).map((p) => {
          const o = add(a, 'obelisk', p[0], p[1], { r: 12, h: 56, lit: 0, safe: 68 });
          o.arm = () => useOf(a, o, SA.T('Включить обелиск'), 0.5, () => {
            o.lit = 13; dropUse(a, o);
            a.world.emit('fx', { kind: 'sparkle', x: o.x, y: o.y - 40, color: '#ffe9a8' });
            a.world.emit('msg', { text: SA.T('Обелиск светит: в его круге луч не достанет') });
          });
          o.arm();
          return o;
        });
      },
      update(a, dt) { for (const o of a.obelisks) if (o.lit > 0 && (o.lit -= dt) <= 0) { o.lit = 0; o.arm(); } },
      pattern(a, b, n, prm) {
        if (n !== 'beam') return;
        hint(a, 'obelisk', SA.T('Держитесь за светом луча или включите обелиск (E)'));
        return sweep(a, prm, { light: true, safe: (h) => a.obelisks.some((o) => o.lit > 0 && U.dist(h.x, h.y, o.x, o.y) < o.safe) });
      },
    };
  }

  // 3.1 Клешни заряжают мокрые клетки; сухие безопасны, панцирь защищает спереди.
  function wetCells() {
    return {
      setup(a) {
        // шахматка: мокрая через одну, между ними всегда есть сухой проход
        a.wet = grid(a, 104, 14).filter((c) => (c.i + c.j) % 2 === 0).map((c) => add(a, 'wet', c.x, c.y, { floor: true, r: 42, charged: 0 }));
        add(a, 'arc', 0, 0, { floor: true });
      },
      update(a, dt) { for (const o of a.wet) if (o.charged > 0) o.charged -= dt; },
      pattern(a, b, n, prm) {
        if (n !== 'cells' || !prm.sig || !a.wet.length) return;
        hint(a, 'wet', SA.T('Мокрые клетки под разрядом: встаньте на сухое, после ударьте сзади'));
        const list = shuffled(a.world.rng, a.wet).slice(0, prm.count || 9);
        for (const o of list) {
          o.charged = 1.5;
          zone(a, { shape: { kind: 'circle', x: o.x, y: o.y, r: o.r }, t: 1.2, active: 0.25, dmg: dmg(a, prm), color: 'purple', fx: { kind: 'impact', r: o.r } });
        }
        guard(a, 0.3, 1.8 + (prm.vuln || 2) + 0.3, true);
        return 1.8;
      },
    };
  }

  // 3.2 Порыв после пикирования сдвигает героев от линии удара.
  function gust() {
    return { pattern(a, b, n, prm) {
      if (n !== 'dash' || !prm.sig) return;
      hint(a, 'gust', SA.T('Уходите поперёк тени и держитесь центра: порыв ветра сдвигает'));
      const w = a.world, wind = prm.windup || 0.7, rep = prm.repeat || 1;
      for (let i = 0; i < rep; i++) {
        w.after(i * (wind + 0.9) + wind + 0.4, () => {
          if (b.dead) return;
          const p = b.tgt || w.player;
          const side = Math.sign(-(p.x - b.x) * Math.sin(b.face) + (p.y - b.y) * Math.cos(b.face)) || 1;
          const dir = b.face + side * Math.PI / 2;
          a.pushes.push({ vx: Math.cos(dir) * 170, vy: Math.sin(dir) * 170, t: 0.4 });
          w.emit('fx', { kind: 'trail', x: p.x, y: p.y, a: dir, len: 70, color: '#cfe3ff' });
        }, b.tag);
      }
    } };
  }

  // 3.3 Вода поднимается, колесо катается перед клапаном; клапан сливает воду и открывает двигатель.
  function pump() {
    function stop(a) {
      if (!a.water) return;
      a.water = null;
      dropUse(a, a.valve);
      if (a.wheelZone) a.wheelZone.dead = true;
      if (a.wheel) { remove(a, a.wheel); a.wheel = null; }
    }
    return {
      setup(a) {
        const pts = ring(a, 2, 0.7, { sep: 140 });
        a.valve = add(a, 'valve', pts[0][0], pts[0][1], { r: 14, h: 24, dry: 60 });
        const e = pts[1] || snap(a, a.cx, a.cy);
        a.engine = add(a, 'engine', e[0], e[1], { r: 18, h: 36, open: 0 });
      },
      update(a, dt) {
        const w = a.world, b = a.boss, E = a.engine;
        if (E.open > 0 && (E.open -= dt) <= 0) { E.open = 0; dropTarget(a, E); }
        const W = a.water;
        if (!W) return;
        W.t += dt; W.level = Math.min(1, W.t / 4.5);
        if (W.t >= W.dur) { stop(a); return; }
        if (W.level >= 0.6 && (W.tick -= dt) <= 0) {
          W.tick = 0.6;
          for (const h of w.aliveHeroes()) if (U.dist(h.x, h.y, a.valve.x, a.valve.y) > a.valve.dry) w.damageHero(h, b.def.dmg * b.dmgMul * 0.2);
        }
      },
      pattern(a, b, n, prm) {
        if (n !== 'lanes' || !prm.sig || a.water) return;
        const w = a.world, V = a.valve, dur = 9.5;
        a.water = { t: 0, dur, level: 0, tick: 0 };
        hint(a, 'pump', SA.T('Вода поднимается! Проскочите колесо, откройте клапан (E) и бейте двигатель'));
        useOf(a, V, SA.T('Открыть клапан'), 0.8, () => {
          stop(a);
          a.engine.open = 9;
          targetOf(a, a.engine, 5, () => { a.engine.open = 0; payoff(a, { hp: 0.05, vuln: 5, stun: 3 }); });
          w.emit('msg', { text: SA.T('Клапан открыт: двигатель без защиты!') });
          w.emit('sfx', { name: 'unlock' });
        });
        // колесо катается по хорде перед клапаном: путь надо проскочить, но он не перекрыт навсегда
        const ang = U.angTo(a.cx, a.cy, V.x, V.y) + Math.PI / 2, ca = Math.cos(ang), sa = Math.sin(ang), mx = V.x + (a.cx - V.x) * 0.3, my = V.y + (a.cy - V.y) * 0.3;
        let lo = 0, hi = 0;
        const reg = a.room.reg, nav = w.nav;
        while (lo < a.R && nav.inRegion(reg, mx - ca * (lo + 20), my - sa * (lo + 20))) lo += 20;
        while (hi < a.R && nav.inRegion(reg, mx + ca * (hi + 20), my + sa * (hi + 20))) hi += 20;
        const span = lo + hi + 1, s = { kind: 'circle', x: mx, y: my, r: 30 }, wheel = add(a, 'wheel', mx, my, { r: 26, h: 44 });
        a.wheel = wheel;
        let t = 0;
        a.wheelZone = zone(a, { shape: s, t: 0, active: dur, persist: true, tick: 0.4, tickT: 0, dmg: dmg(a, prm, 0.6), follow: (z, dt) => {
          t += dt;
          const u = (Math.sin(t * 1.4) + 1) / 2, along = -lo + span * u;
          s.x = mx + ca * along; s.y = my + sa * along; wheel.x = s.x; wheel.y = s.y;
        } });
        return 3.4;
      },
      phase(a) { stop(a); if (a.engine.open) { a.engine.open = 0; dropTarget(a, a.engine); } },
    };
  }

  // 3.4 Четыре пилона рождают сеть молний; разбитый пилон выключает свои линии.
  function pylons() {
    return {
      setup(a) {
        a.pylons = ring(a, 4, 0.72, { a0: Math.PI / 4, sep: 130 }).map((p) => {
          const o = add(a, 'pylon', p[0], p[1], { r: 12, h: 46, on: true, off: 0 });
          o.arm = () => targetOf(a, o, 3, () => {
            o.on = false; o.off = 16;
            a.world.emit('fx', { kind: 'bolt', x1: o.x, y1: o.y - 46, x2: o.x, y2: o.y });
            if (a.pylons.every((q) => !q.on)) { a.boss.shieldTime = 0; payoff(a, { hp: 0.04, vuln: 5, stun: 2 }); a.world.emit('msg', { text: SA.T('Сеть разорвана!') }); }
          });
          o.arm();
          return o;
        });
      },
      update(a, dt) { for (const o of a.pylons) if (!o.on && (o.off -= dt) <= 0) { o.on = true; o.arm(); } },
      pattern(a, b, n, prm) {
        if (n !== 'cross' || !prm.sig) return;
        const live = a.pylons.filter((o) => o.on);
        if (live.length < 2) return;   // сеть не собирается — обычный удар
        const w = a.world, rep = prm.repeat || 1, wind = 1.2, act = 0.7, step = 2.3;
        hint(a, 'pylon', SA.T('Пилоны питают сеть молний: разбейте их по очереди'));
        const net = () => {
          for (let i = 0; i < live.length; i++) for (let j = i + 1; j < live.length; j++) {
            if (!live[i].on || !live[j].on) continue;
            const A = live[i], C2 = live[j], len = U.dist(A.x, A.y, C2.x, C2.y), ang = U.angTo(A.x, A.y, C2.x, C2.y);
            zone(a, { shape: { kind: 'line', x: A.x, y: A.y, a: ang, len, w: 18 }, t: wind, active: act, persist: true, tick: 0.3, tickT: 0, dmg: dmg(a, prm, 0.7), color: 'purple', fx: { kind: 'bolt', x1: A.x, y1: A.y - 30, x2: C2.x, y2: C2.y - 30 } });
          }
        };
        const dur = wind + act + (rep - 1) * step + 0.3;
        b.shieldTime = dur;                     // пока сеть цела, босс под щитом; щит истекает сам
        for (let i = 0; i < rep; i++) { if (i === 0) net(); else w.after(i * step, () => { if (!b.dead) net(); }, b.tag); }
        return dur;
      },
    };
  }

  // 3.5 Цепная молния: метки на двух героях, укрытие принимает удар и ломается.
  function covers() {
    return {
      setup(a) { a.covers = ring(a, 4, 0.5, { sep: 110 }).map((p) => add(a, 'cover', p[0], p[1], { r: 15, h: 28, hp: 2, maxHp: 2, regrow: 0 })); },
      update(a, dt) {
        for (const c of a.covers) if (c.hp <= 0 && (c.regrow -= dt) <= 0) { c.hp = c.maxHp; a.world.emit('fx', { kind: 'poof', x: c.x, y: c.y - 14, color: '#c9e4ff' }); }
      },
      pattern(a, b, n, prm) {
        if (n !== 'chase' || !prm.sig) return;
        const w = a.world, heroes = w.aliveHeroes().slice(0, Math.max(1, Math.min(2, prm.count || 2))), dur = prm.dur || 2.8, r = prm.r || 44;
        hint(a, 'storm', heroes.length > 1 ? SA.T('Молния метит двоих: разойдитесь и встаньте за укрытия') : SA.T('Молния летит от Адмирала: встаньте за укрытие (выдержит два удара)'));
        b.moveWhileBusy = false;
        const marks = [];
        heroes.forEach((h) => {
          const s = { kind: 'circle', x: h.x, y: h.y, r }, m = { s, h };
          marks.push(m);
          const line = { kind: 'line', x: b.x, y: b.y, a: 0, len: 10, w: 10 };
          zone(a, { telegraphOnly: true, shape: line, t: dur, active: 0, follow: () => { line.a = U.angTo(b.x, b.y, s.x, s.y); line.len = U.dist(b.x, b.y, s.x, s.y); line.x = b.x; line.y = b.y; } });
          zone(a, {
            shape: s, t: dur, active: 0.15, dmg: 0, chase: true,
            follow: (z) => { if (z.t > 0.6) { s.x = h.x; s.y = h.y; } },
            onFire: (z) => {
              w.emit('fx', { kind: 'bolt', x1: b.x, y1: b.y - b.h * 0.6, x2: s.x, y2: s.y });
              const c = coverOn(a, a.covers, b.x, b.y, s.x, s.y);
              if (c) {
                c.hp--; c.flash = 0.2;
                w.emit('fx', { kind: 'spark', x: c.x, y: c.y - 14, color: '#fff59a' });
                if (c.hp <= 0) { c.regrow = 16; w.emit('fx', { kind: 'poof', x: c.x, y: c.y - 14, color: '#c9e4ff' }); hint(a, 'coverbreak', SA.T('Укрытие разрушено — перейдите к другому')); }
              } else for (const g of w.aliveHeroes()) if (inShape(s, g.x, g.y, g.r * 0.6)) w.damageHero(g, dmg(a, prm), z);
            },
          });
        });
        if (marks.length > 1) w.after(dur, () => {
          if (b.dead) return;
          const [m1, m2] = marks;
          if (U.dist(m1.s.x, m1.s.y, m2.s.x, m2.s.y) > 160) return;
          w.emit('fx', { kind: 'bolt', x1: m1.s.x, y1: m1.s.y - 20, x2: m2.s.x, y2: m2.s.y - 20 });
          for (const m of marks) if (!m.h.down) w.damageHero(m.h, dmg(a, prm, 0.7));
        }, b.tag);
        return dur + 0.4;
      },
    };
  }

  // 4.1 Дуги горящего следа с незажжёнными промежутками.
  function ashGaps() {
    return { pattern(a, b, n, prm) {
      if (n !== 'dash' || !prm.sig || !prm.trail) return;
      hint(a, 'gaps', SA.T('Пересекайте след там, где он не горит'));
      return B().generic(a.world, b, n, Object.assign({}, prm, { gaps: true }));
    } };
  }

  // 4.2 Конвейер уносит героя под молоты; наковальня питает их.
  function forge() {
    const inBelt = (a, h) => {
      const o = a.belt, ca = Math.cos(o.ang), sa = Math.sin(o.ang);
      return inShape({ kind: 'line', x: o.x - ca * o.len / 2, y: o.y - sa * o.len / 2, a: o.ang, len: o.len, w: o.w }, h.x, h.y, 0);
    };
    return {
      setup(a) {
        const ang = a.world.rng.next() * U.TAU, nav = a.world.nav, reg = a.room.reg;
        // лента через весь пол: от центра в обе стороны, пока идёт пол
        let lo = 0, hi = 0;
        const ca = Math.cos(ang), sa = Math.sin(ang);
        while (lo < a.R * 1.4 && nav.inRegion(reg, a.cx - ca * (lo + 16), a.cy - sa * (lo + 16))) lo += 16;
        while (hi < a.R * 1.4 && nav.inRegion(reg, a.cx + ca * (hi + 16), a.cy + sa * (hi + 16))) hi += 16;
        const len = Math.max(180, lo + hi);
        a.belt = add(a, 'belt', a.cx + ca * (hi - lo) / 2, a.cy + sa * (hi - lo) / 2, { floor: true, ang, len, w: 92, on: true, off: 0, speed: 62 });
        const pt = ring(a, 1, 0.74, { a0: ang + Math.PI / 2 })[0];
        const o = a.anvil = add(a, 'anvil', pt[0], pt[1], { r: 14, h: 26, on: true });
        o.arm = () => targetOf(a, o, 4, () => {
          o.on = false; a.belt.on = false; a.belt.off = 14;
          a.world.emit('msg', { text: SA.T('Наковальня отключена: конвейер встал') });
          payoff(a, { hp: 0.03, vuln: 4 });
        });
        o.arm();
      },
      update(a, dt) {
        const o = a.belt, w = a.world;
        if (!o.on) { if ((o.off -= dt) <= 0) { o.on = true; a.anvil.on = true; a.anvil.arm(); } return; }
        for (const h of w.aliveHeroes()) if (!h.dash && inBelt(a, h)) w.nav.move(h, Math.cos(o.ang) * o.speed * dt, Math.sin(o.ang) * o.speed * dt);
      },
      pattern(a, b, n, prm) {
        if (n !== 'cells' || !prm.sig) return;
        const w = a.world, o = a.belt, count = o.on ? (prm.count || 3) : Math.ceil((prm.count || 3) / 2), r = Math.min(prm.r || 64, 56);
        hint(a, 'forge', SA.T('Идите против ленты — молот бьёт по ходу движения. Разбейте наковальню, чтобы остановить её'));
        for (let i = 0; i < count; i++) {
          w.after(i * 0.7, () => {
            if (b.dead) return;
            const p = b.tgt || w.player;
            let x = p.x, y = p.y;
            if (o.on && inBelt(a, p)) { x += Math.cos(o.ang) * o.speed * 1.2; y += Math.sin(o.ang) * o.speed * 1.2; }   // по ходу ленты
            add(a, 'hammer', x, y, { r, h: 40, ttl: 1.0, ttl0: 1.0 });
            zone(a, { shape: { kind: 'circle', x, y, r }, t: 1.0, active: 0.25, dmg: dmg(a, prm), fx: { kind: 'impact', r } });
          }, b.tag);
        }
        return count * 0.7 + 1.2;
      },
    };
  }

  // 4.3 Руны по очереди проклинают сектора; выделенную активную руну можно разбить.
  function runes() {
    function off(a, r) { r.active = false; dropTarget(a, r); if (r.zone) { r.zone.dead = true; r.zone = null; } }
    return {
      setup(a) { a.runes = ring(a, 4, 0.6, { a0: Math.PI / 4, sep: 130 }).map((p, i) => add(a, 'rune', p[0], p[1], { r: 12, h: 26, on: true, active: false, regrow: 0, idx: i })); a.runeNext = 0; },
      update(a, dt) { for (const r of a.runes) if (!r.on && (r.regrow -= dt) <= 0) r.on = true; },
      phase(a) { for (const r of a.runes) off(a, r); },
      pattern(a, b, n, prm) {
        if (n !== 'cross' || !prm.sig) return;
        if (!a.runes.some((r) => r.on)) return;   // все разбиты — обычная атака
        const w = a.world, count = b.phase ? 3 : 2, step = 3.0, tel = 1.1, act = 1.7;
        hint(a, 'rune', SA.T('Руна проклинает свой сектор: разбейте горящую руну или уйдите в другой'));
        const R = a.R * 1.7;
        for (let i = 0; i < count; i++) {
          w.after(i * step, () => {
            if (b.dead) return;
            const list = a.runes.filter((r) => r.on), r = list[a.runeNext % Math.max(1, list.length)];
            a.runeNext++;
            if (!r) return;
            const ang = U.angTo(a.cx, a.cy, r.x, r.y);
            r.active = true;
            r.zone = zone(a, { shape: { kind: 'cone', x: a.cx, y: a.cy, r: R, a: ang, w: U.deg(92) }, t: tel, active: act, persist: true, tick: 0.35, tickT: 0, dmg: dmg(a, prm, 0.6), color: 'purple' });
            targetOf(a, r, 3, () => { r.on = false; r.regrow = 18; off(a, r); payoff(a, { hp: 0.03, vuln: 3 }); w.emit('fx', { kind: 'poof', x: r.x, y: r.y - 12, color: '#c9b6ff' }); });
            w.after(tel + act, () => { if (r.active) off(a, r); }, b.tag);
          }, b.tag);
        }
        return count * step + 0.3;
      },
    };
  }

  // 4.4 Лава с двух сторон, островок; вентиль остужает одну сторону.
  function lavaCanal() {
    function stop(a) { if (!a.lava) return; a.lava = null; dropUse(a, a.vent); }
    return {
      setup(a) {
        const c = ring(a, 1, 0.3, { clear: 26 })[0];
        a.island = add(a, 'island', c[0], c[1], { floor: true, r: 54 });
        const v = ring(a, 1, 0.74)[0];
        a.vent = add(a, 'vent', v[0], v[1], { r: 14, h: 28 });
      },
      phase(a) { stop(a); },
      update(a, dt) {
        const L = a.lava, w = a.world, b = a.boss;
        if (!L) return;
        L.t += dt;
        if (L.t >= L.T + L.hold) { stop(a); return; }
        if ((L.tick -= dt) <= 0) {
          L.tick = 0.4;
          for (const h of w.aliveHeroes()) {
            if (U.dist(h.x, h.y, a.island.x, a.island.y) <= a.island.r) continue;
            if (inShape(L.A, h.x, h.y, h.r * 0.5) || inShape(L.B, h.x, h.y, h.r * 0.5)) w.damageHero(h, b.def.dmg * b.dmgMul * 0.45);
          }
        }
      },
      pattern(a, b, n, prm) {
        if (n !== 'lanes' || !prm.sig || a.lava) return;
        const w = a.world, I = a.island, ang = w.rng.next() * U.TAU, ca = Math.cos(ang), sa = Math.sin(ang), LEN = a.R * 1.9, T = 5.5, hold = 2.0;
        hint(a, 'lava', SA.T('Лава идёт с двух сторон: бегите на островок или охладите канал вентилем (E)'));
        const L = a.lava = { t: 0, T, hold, tick: 0, cooled: false,
          A: { kind: 'line', x: I.x - ca * LEN, y: I.y - sa * LEN, a: ang, len: 0, w: LEN * 2 },
          B: { kind: 'line', x: I.x + ca * LEN, y: I.y + sa * LEN, a: ang + Math.PI, len: 0, w: LEN * 2 } };
        zone(a, { shape: L.A, t: 0, active: T + hold, persist: true, tick: 9, tickT: 9, dmg: 0, follow: () => { L.A.len = LEN * Math.min(1, L.t / T); } });
        zone(a, { shape: L.B, t: 0, active: T + hold, persist: true, tick: 9, tickT: 9, dmg: 0, follow: (z, dt) => { L.B.len = L.cooled ? Math.max(0, L.B.len - 300 * dt) : LEN * Math.min(1, L.t / T); } });
        useOf(a, a.vent, SA.T('Охладить канал'), 0.8, () => { L.cooled = true; dropUse(a, a.vent); w.emit('msg', { text: SA.T('Канал остыл: лава отступает с одной стороны') }); w.emit('fx', { kind: 'nova', x: a.vent.x, y: a.vent.y, r: 80, color: '#9fe3ff' }); });
        return 3.4;
      },
    };
  }

  // 4.5 Печати закрывают сектора по порядку, затем сектора горят в том же порядке; один сектор свободен.
  function sealSectors() {
    return { pattern(a, b, n, prm) {
      if (n !== 'cells' || !prm.sig) return;
      const w = a.world, N = 6, secW = U.TAU / N, base = w.rng.next() * U.TAU, order = shuffled(w.rng, [0, 1, 2, 3, 4, 5]), count = Math.min(prm.count || 4, N - 1);
      const seq = order.slice(0, count), free = order[N - 1], R = a.R * 1.7, step = 0.55, memo = 1.0, burn = 0.75;
      hint(a, 'seals', SA.T('Запомните порядок печатей: сектора сгорят так же, один останется свободным'));
      const angOf = (k) => base + k * secW;
      const T0 = count * step + memo;
      add(a, 'sector', a.cx, a.cy, { floor: true, ang: angOf(free), w: secW, R, free: true, ttl: T0 + count * burn + 0.5 });
      seq.forEach((k, i) => {
        w.after(i * step, () => { if (!b.dead) add(a, 'sector', a.cx, a.cy, { floor: true, ang: angOf(k), w: secW, R, order: i + 1, ttl: T0 - i * step }); }, b.tag);
        w.after(T0 + i * burn, () => {
          if (b.dead) return;
          zone(a, { shape: { kind: 'cone', x: a.cx, y: a.cy, r: R, a: angOf(k), w: secW }, t: burn, active: 0.3, dmg: dmg(a, prm), fx: { kind: 'nova', r: 60, color: '#ff9a4a' } });
        }, b.tag);
      });
      return T0 + count * burn + burn + 0.4;
    } };
  }

  // 5.3 Луч виверна рушит колонны; за целой колонной он не достаёт, заряд сбивается ударами.
  function columns(cfg) {
    cfg = cfg || {};
    const need = cfg.interrupt || 3;
    return {
      setup(a) { a.cols = ring(a, cfg.n || 4, 0.58, { sep: 110 }).map((p) => add(a, 'column', p[0], p[1], { r: 14, h: 62, hp: 1.3, maxHp: 1.3, regrow: 0 })); },
      update(a, dt) {
        const b = a.boss;
        for (const c of a.cols) if (c.hp <= 0 && (c.regrow -= dt) <= 0) c.hp = c.maxHp;
        const ch = a.charge;
        if (ch && ch.left > 0) {
          ch.left -= dt;
          if (b.hp < a.hpLast && ++ch.hits >= need) {
            ch.left = 0; ch.cancelled = true;
            for (const tel of ch.tels) tel.dead = true;
            b.busy = 0.3;
            a.world.emit('dmg', { x: b.x, y: b.y - b.h - 8, v: SA.T('Заряд сорван!'), color: '#7dff7a' });
            payoff(a, { vuln: 3 });
          }
        }
      },
      pattern(a, b, n, prm) {
        if (n !== 'beam' || !prm.sig) return;
        hint(a, 'column', SA.T('Спрячьтесь за целой колонной или сорвите заряд ударами'));
        const ch = a.charge = { left: prm.windup || 1.3, hits: 0, cancelled: false, tels: [] };
        return sweep(a, prm, {
          onCharge: (tel) => ch.tels.push(tel), cancel: () => ch.cancelled,
          block: (s, dt) => {
            const ca = Math.cos(s.a), sa = Math.sin(s.a);
            let len = 380, hit = null;
            for (const c of a.cols) {
              if (c.hp <= 0) continue;
              const along = (c.x - s.x) * ca + (c.y - s.y) * sa, across = Math.abs(-(c.x - s.x) * sa + (c.y - s.y) * ca);
              if (along > 0 && along < len && across < c.r + 6) { len = along; hit = c; }
            }
            if (hit) { hit.flash = 0.1; if ((hit.hp -= dt) <= 0) { hit.regrow = 18; a.world.emit('fx', { kind: 'poof', x: hit.x, y: hit.y - 30, color: '#d9c9a8' }); } }
            return len;
          },
        });
      },
    };
  }

  // Щит с ядром: ядро разбивается обычными ударами, щит и так истечёт сам (ни одна защита не вечна).
  function shieldCore(a, dur, hits) {
    const b = a.boss, pt = ring(a, 1, 0.45, { sep: 90 })[0];
    b.shieldTime = Math.max(b.shieldTime, dur);
    const o = add(a, 'core', pt[0], pt[1], { r: 12, h: 34, ttl: dur });
    targetOf(a, o, hits, () => { b.shieldTime = 0; remove(a, o); payoff(a, { hp: 0.03, vuln: 4 }); });
    hint(a, 'core', SA.T('Разбейте ядро щита — и босс снова уязвим'));
    return o;
  }

  // 5.4 Приговор бьёт по клеткам волной от героя; затем щит с ядром.
  function judge() {
    return {
      setup(a) { a.cells = grid(a, 88, 12); },
      pattern(a, b, n, prm) {
        if (n !== 'cells' || !prm.sig || !a.cells.length) return;
        const w = a.world, p = b.tgt || w.player, wind = 1.0, step = 0.3;
        hint(a, 'judge', SA.T('Приговор бьёт по порядку: уходите на уже отстрелявшие клетки'));
        const list = a.cells.slice().sort((m, q) => U.dist2(m.x, m.y, p.x, p.y) - U.dist2(q.x, q.y, p.x, p.y)).slice(0, (prm.count || 6) + 3);
        list.forEach((c, i) => {
          add(a, 'judge', c.x, c.y, { floor: true, r: 40, order: i + 1, ttl: wind + i * step, ttl0: wind + i * step });
          zone(a, { shape: { kind: 'circle', x: c.x, y: c.y, r: 40 }, t: wind + i * step, active: 0.2, dmg: dmg(a, prm), color: 'pink', fx: { kind: 'impact', r: 40 } });
        });
        const d = wind + list.length * step + 0.4, vuln = prm.vuln || 2;
        w.after(d + vuln, () => { if (!b.dead) shieldCore(a, 5.5, 4); }, b.tag);
        return d;
      },
    };
  }

  // 5.5: по фазам — корона меняет цвет и ответ: зеркало, колонны, ядро щита, руна.
  function angelShield() {
    return { pattern(a, b, n, prm) {
      if (n !== 'shield') return;
      const dur = 4.5, d = B().generic(a.world, b, n, Object.assign({}, prm, { dur }));
      shieldCore(a, dur, 4);
      return d;
    } };
  }
  function demonRune() {
    return { pattern(a, b, n, prm) {
      if (n !== 'chase' || !prm.sig) return;
      const w = a.world, d = B().generic(w, b, n, prm), pt = ring(a, 1, 0.45, { sep: 90 })[0];
      hint(a, 'demon', SA.T('Разбейте руну, и метки погаснут'));
      const r = add(a, 'rune', pt[0], pt[1], { r: 12, h: 26, on: true, active: true, ttl: d });
      targetOf(a, r, 3, () => {
        for (const z of w.hazards) if (z.boss === b && z.chase) z.dead = true;
        remove(a, r);
        payoff(a, { hp: 0.03, vuln: 3 });
      });
      return d;
    } };
  }
  function astral() {
    const STAGES = [
      { sfx: 'portal', text: SA.T('Корона фей: настоящую покажет зеркало'), make: () => illusion({ type: 'mirror', label: SA.T('Посмотреть в зеркало'), color: '#d9b6ff', hint: SA.T('Настоящий оставляет искристый след; зеркало (E) покажет его'), done: SA.T('Зеркало показало настоящего!') }) },
      { sfx: 'heavy', text: SA.T('Корона драконов: укрывайтесь за колоннами'), make: () => columns({ n: 3 }) },
      { sfx: 'rare', text: SA.T('Корона ангелов: разбейте ядро щита'), make: () => angelShield() },
      { sfx: 'hurt', text: SA.T('Корона демонов: разбейте руну, чтобы снять метки'), make: () => demonRune() },
    ];
    let cur = null, objs = [];
    function enter(a) {
      for (const o of objs) remove(a, o);
      a.objects = a.objects.filter((o) => !o.gone);
      const before = a.objects.length, st = STAGES[Math.min(a.boss.phase, STAGES.length - 1)];
      cur = st.make();
      if (cur.setup) cur.setup(a);
      objs = a.objects.slice(before);
      a.world.emit('msg', { text: st.text });
      a.world.emit('sfx', { name: st.sfx });
    }
    return {
      setup(a) { a.crown = add(a, 'crown', a.boss.x, a.boss.y, { follow: a.boss }); enter(a); },
      update(a, dt) { if (cur && cur.update) cur.update(a, dt); },
      pattern(a, b, n, prm) { return cur && cur.pattern ? cur.pattern(a, b, n, prm) : undefined; },
      phase(a) { if (cur && cur.phase) cur.phase(a); enter(a); },
    };
  }

  // Какая механика у какого босса. Фабрики, потому что у механик есть замыкания на состояние.
  const RECIPES = {
    garden_elder: () => [petalRing()],
    thorn_queen: () => [thornMarks()],
    spring_keeper: () => [note('shockwave', 'waves', SA.T('Кольца идут одно за другим: перепрыгните первое и дождитесь второго'))],
    wood_captain: () => [banner()],
    gate_guardian: () => [rootLanes()],
    moth_mother: () => [pollen()],
    root_lord: () => [rootMark()],
    fog_warden: () => [illusion({ type: 'lantern', label: SA.T('Зажечь фонарь'), color: '#ffe08a', hint: SA.T('Настоящий Страж оставляет тень; фонарь (E) покажет его'), done: SA.T('Фонарь рассеял иллюзии!') })],
    moonstone_knight: () => [sideShield(false)],
    eclipse_queen: () => [obelisks()],
    shell_crab: () => [wetCells()],
    thunder_harpy: () => [gust()],
    pump_giant: () => [pump()],
    glass_thunder: () => [pylons()],
    storm_admiral: () => [covers()],
    ash_beast: () => [ashGaps()],
    chain_smith: () => [forge()],
    seal_master: () => [runes()],
    lava_mother: () => [lavaCanal()],
    ash_regent: () => [sealSectors()],
    illusion_lady: () => [illusion({ type: 'mirror', label: SA.T('Активировать зеркало'), color: '#d9b6ff', hint: SA.T('Настоящая оставляет искристый след; зеркало (E) покажет её'), done: SA.T('Зеркало показало настоящую!') })],
    mirror_duelist: () => [sideShield(true)],
    ancient_wyvern: () => [columns()],
    rift_judge: () => [judge()],
    astral_lord: () => [astral()],
  };

  return { attach, update, pattern, onPhase, clear, RECIPES };
})();
