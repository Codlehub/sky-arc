// Режимы кристалла (случайный разлом, Бездна), аффиксы врагов, погода и благословения Бездны.
SA.Modes = (function () {
  const U = SA.U;

  // ---------- случайный разлом ----------
  // Только открытые уровни не сильнее героя; текущий этаж выпадает чаще. seed воспроизводит заход.
  function riftCandidates(D, pr) {
    const hl = SA.Profile.heroLevel(pr);
    const open = SA.Profile.unlockedLevels(pr);
    const fit = open.filter((l) => D.levels[l].lvl <= hl + 6);
    return fit.length ? fit : [open[0]];
  }
  function makeRift(D, pr, seed) {
    const rng = new U.RNG(seed);
    const list = riftCandidates(D, pr), top = Math.max(...list.map((l) => D.levels[l].floor));
    const weighted = [];
    for (const l of list) for (let i = 0; i < (D.levels[l].floor === top ? 3 : 1); i++) weighted.push(l);
    const base = D.levels[rng.pick(weighted)];
    // комнаты — из всех уровней на этой карте, кроме арены босса
    const pool = [...new Set(Object.values(D.levels).filter((l) => l.map === base.map).reduce((a, l) => a.concat(l.rooms), []))].filter((r) => r !== base.boss.room);
    const rooms = [], left = pool.slice();
    const n = Math.min(left.length, rng.int(2, 4));
    for (let i = 0; i < n; i++) rooms.push(left.splice(rng.int(0, left.length - 1), 1)[0]);
    const level = Object.assign({}, base, { rooms, waves: rng.int(2, 3) });
    const wk = Object.keys(D.sys.weather), els = Object.keys(D.elements);
    return {
      mode: 'rift', seed, level, baseId: base.id, tier: SA.Profile.tierOpen(pr, base.id),
      weather: rng.pick(wk), tide: rng.pick(els), randomEl: true, affixRate: 0.3, stashRooms: left.slice(0, 2),
    };
  }

  // ---------- Бездна ----------
  function makeAbyssBlock(D, pr, seed) {
    const rng = new U.RNG(seed);
    const open = SA.Profile.unlockedLevels(pr);
    const base = D.levels[rng.pick(open)];
    const same = open.map((l) => D.levels[l]).filter((l) => l.floor === base.floor);
    const enemies = [...new Set(same.reduce((a, l) => a.concat(l.enemies), []))];
    const level = Object.assign({}, base, { id: 'abyss', name: SA.T('Бездна кристалла'), enemies, elite: rng.pick(enemies), lvl: same[0].lvl });
    return { level, bosses: same.map((l) => l.boss.id), weather: rng.pick(Object.keys(D.sys.weather)) };
  }
  // Три разных благословения: достигшие предела или выбранные 3 раза не предлагаются.
  function blessingOptions(D, w) {
    const A = D.sys.abyss, pool = D.sys.blessings.filter((b) => (w.blessCount[b.id] || 0) < A.maxSame && (w.bless[b.k] || 0) < b.cap);
    const out = [], left = pool.slice();
    for (let i = 0; i < 3 && left.length; i++) out.push(left.splice(w.rng.int(0, left.length - 1), 1)[0]);
    return out;
  }
  function applyBlessing(w, b) {
    w.blessCount[b.id] = (w.blessCount[b.id] || 0) + 1;
    if (b.k === 'heal') { for (const h of w.heroes) if (!h.down) h.hp = Math.min(h.maxHp, h.hp + Math.round(h.maxHp * b.v)); return; }
    w.bless[b.k] = Math.min(b.cap, (w.bless[b.k] || 0) + b.v);
    w.applyBless();
  }

  // ---------- аффиксы ----------
  function rollAffix(w) { return w.rng.pick(Object.keys(w.D.sys.affixes)); }
  function applyAffix(w, e, id) {
    e.affix = id;
    switch (id) {
      case 'fire': e.dmgMul *= 1.2; break;
      case 'armor': e.front = e.front ? Math.min(e.front, 0.4) : 0.4; break;
      case 'fast': e.speed *= 1.35; break;
      case 'shield': e.shieldHp = e.shieldMax = Math.round(e.maxHp * 0.4); break;
      case 'summon': e.summonCd = 5; e.summons = 0; break;
    }
  }
  function updateAffix(w, e, dt) {
    if (e.dead || e.spawnT) return;
    if (e.affix === 'vamp' && e.hp < e.maxHp) e.hp = Math.min(e.maxHp, e.hp + e.maxHp * 0.015 * dt);
    if (e.affix === 'summon' && e.summons < 2 && (e.summonCd -= dt) <= 0) {
      e.summonCd = 8;
      const room = e.room, reg = room && room.reg, nav = w.nav;
      const pt = nav.randomSpawn(w.rng, e.x, e.y, 70, e.r + 2, w.player, 60, reg ? (x, y) => reg.doorDist[nav.cy(y) * nav.w + nav.cx(x)] >= 3 : null);
      if (pt) {
        const m = SA.AI.makeEnemy(w, e.type, pt[0], pt[1], { summoned: true, hpMul: 0.5 });
        m.room = room; w.enemies.push(m); e.summons++;
        w.emit('fx', { kind: 'portal', x: pt[0], y: pt[1] });
      }
    }
  }
  function onDeath(w, e) {
    if (e.affix === 'blast') {
      w.addHazard({ owner: 'enemy', color: 'red', shape: { kind: 'circle', x: e.x, y: e.y, r: 58 }, t: 0.9, active: 0.2, dmg: e.def.dmg * e.dmgMul * 1.2 });
    } else if (e.affix === 'fire') {
      w.addHazard({ owner: 'enemy', color: 'red', shape: { kind: 'circle', x: e.x, y: e.y, r: 38 }, t: 0.8, active: 2, persist: true, tick: 0.6, tickT: 0, dmg: e.def.dmg * e.dmgMul * 0.35 });
    }
  }

  // ---------- погода ----------
  // w.wx — действующие множители погоды: скорость героев и врагов, ветер (px/с² для снарядов), обзор, ульта, урон врагов.
  function setWeather(w, id, tide) {
    w.weather = id;
    const S = w.D.sys.weather[id] || {}, b = {};
    if (S.el) b[S.el] = 1.15;
    if (tide) b[tide] = (b[tide] || 1) * 1.1;
    w.elBonus = b; w.tide = tide === undefined ? w.tide || null : tide;
    for (const h of w.heroes) h.elBonus = b;
    w.staminaK = S.stamina || 1;
    // ветер дует в одну из сторон (чаще поперёк экрана); по нему герой бежит быстрее, против — медленнее
    const wa = S.wind ? (w.rng.chance(0.7) ? (w.rng.chance(0.5) ? 0 : Math.PI) : (w.rng.chance(0.5) ? Math.PI / 2 : -Math.PI / 2)) : 0;
    w.wx = {
      speed: S.speed || 1, enemySpeed: S.enemySpeed || 1, vision: S.vision || 0, ult: S.ult || 1, enemyDmg: S.enemyDmg || 1,
      wind: S.wind || 0, windA: wa, windX: Math.cos(wa) * (S.wind || 0), windY: Math.sin(wa) * (S.wind || 0),
    };
    w.weatherT = 0;
  }
  // Погода сюжетного уровня: из набора этажа; через 60–90 с сменяется другой.
  function startWeather(w, floor) {
    const pool = w.D.sys.weatherByFloor[floor] || ['clear'];
    setWeather(w, w.rng.pick(pool));
    w.weatherPool = pool;
    w.weatherLeft = nextChange(w);
  }
  function nextChange(w) { const R = w.D.sys.weatherChange; return R[0] + w.rng.next() * (R[1] - R[0]); }
  function updateWeather(w, dt) {
    if (!w.weather || w.kind !== 'dungeon') return;
    // смена погоды по ходу уровня
    if (w.weatherPool && w.weatherPool.length > 1 && (w.weatherLeft -= dt) <= 0) {
      const next = w.rng.pick(w.weatherPool.filter((x) => x !== w.weather));
      setWeather(w, next);
      w.weatherLeft = nextChange(w);
      const S = w.D.sys.weather[next];
      w.emit('weather', { id: next });
      w.emit('msg', { text: S.icon + ' ' + S.name + ': ' + S.desc });
    }
    if (!w.inCombat()) return;
    w.weatherT -= dt;
    if (w.weatherT > 0) return;
    const lvlK = 1 + 0.13 * ((w.level ? w.level.lvl : 1) - 1);
    if (w.weather === 'rain' || w.weather === 'storm') {
      w.weatherT = 1;
      for (const e of w.enemies) if (!e.dead) e.status.wet = 3;
      // гроза: молния в случайное место рядом с героем — бьёт и героев, и врагов
      if (w.weather === 'storm' && w.rng.chance(0.3)) {
        const h = w.rng.pick(w.aliveHeroes()); if (!h) return;
        const pt = w.nav.safeDrop(h.x + (w.rng.next() - 0.5) * 220, h.y + (w.rng.next() - 0.5) * 220, 4);
        if (pt) w.addHazard({ owner: 'env', color: 'red', shape: { kind: 'circle', x: pt[0], y: pt[1], r: 40 }, t: 0.8, active: 0.2, dmg: 14 * lvlK, fx: { kind: 'quake', r: 40, color: '#fff59a' },
          onFire: (z) => {
            const x = z.shape.x, y = z.shape.y;
            w.emit('fx', { kind: 'bolt', x1: x + 10, y1: y - 260, x2: x, y2: y }); w.emit('sfx', { name: 'thunder' }); w.emit('shake', { power: 2 });
            for (const e of w.enemiesIn(x, y, 40)) w.hitEnemy(e, 0.8, { el: 'lightning', noUlt: true, ignoreFront: true }, w.player);
          } });
      }
    } else if (w.weather === 'stars') {
      w.weatherT = 4.5 + w.rng.next() * 2.5;
      const h = w.rng.pick(w.aliveHeroes());
      if (!h) return;
      const pt = w.nav.safeDrop(h.x + (w.rng.next() - 0.5) * 120, h.y + (w.rng.next() - 0.5) * 120, 4);
      if (pt) w.addHazard({ owner: 'env', color: 'purple', shape: { kind: 'circle', x: pt[0], y: pt[1], r: 46 }, t: 1.3, active: 0.2, dmg: 18 * lvlK, fx: { kind: 'starfall' } });
    } else w.weatherT = 2;
  }

  return { riftCandidates, makeRift, makeAbyssBlock, blessingOptions, applyBlessing, rollAffix, applyAffix, updateAffix, onDeath, setWeather, startWeather, updateWeather };
})();
