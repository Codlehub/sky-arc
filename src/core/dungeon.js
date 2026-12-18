// Логика уровня данжа: вход в любую комнату → барьер → волны → сундук; порядок свободный.
// Арена босса просыпается, когда зачищено нужное число комнат (на процедурной карте — комнаты пути к ней, 1–2 боковые можно пропустить).
// Монстры спавнятся только на достижимых клетках внутри комнаты и не ближе 80px к герою.
// Режимы: story (выбранный уровень), rift (случайный разлом), abyss (бесконечная Бездна).
SA.Dungeon = (function () {
  const U = SA.U;
  const FOG_FADE = 0.45;   // за сколько секунд проявляется открытая часть карты

  // Коридоры процедурной карты: связные куски проходимого пола вне комнат. Номер куска на клетку (−1 — не коридор).
  function corridors(P, rooms) {
    const T = P.T, n = P.tw * P.th, inRoom = new Uint8Array(n), id = new Int16Array(n).fill(-1), PG = SA.ProcGen;
    for (const r of rooms) {
      const x0 = Math.max(0, Math.floor(r.rect[0] / T)), y0 = Math.max(0, Math.floor(r.rect[1] / T));
      const x1 = Math.min(P.tw - 1, Math.ceil(r.rect[2] / T) - 1), y1 = Math.min(P.th - 1, Math.ceil(r.rect[3] / T) - 1);
      for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) inRoom[y * P.tw + x] = 1;
    }
    const open = (i) => (P.tiles[i] === PG.FLOOR || P.tiles[i] === PG.BLOCK) && !inRoom[i];
    let k = 0;
    for (let s = 0; s < n; s++) {
      if (id[s] >= 0 || !open(s)) continue;
      const st = [s]; id[s] = k;
      while (st.length) {
        const i = st.pop(), x = i % P.tw, y = (i - x) / P.tw;
        if (x > 0 && id[i - 1] < 0 && open(i - 1)) { id[i - 1] = k; st.push(i - 1); }
        if (x < P.tw - 1 && id[i + 1] < 0 && open(i + 1)) { id[i + 1] = k; st.push(i + 1); }
        if (y > 0 && id[i - P.tw] < 0 && open(i - P.tw)) { id[i - P.tw] = k; st.push(i - P.tw); }
        if (y < P.th - 1 && id[i + P.tw] < 0 && open(i + P.tw)) { id[i + P.tw] = k; st.push(i + P.tw); }
      }
      k++;
    }
    return id;
  }
  // Какие комнаты соединяет каждый коридор: комнаты, чья рамка (со стенами) касается клеток коридора.
  function corridorRooms(P, id, rooms) {
    const T = P.T, out = [];
    for (let i = 0; i < id.length; i++) if (id[i] >= 0 && !out[id[i]]) out[id[i]] = [];
    for (const r of rooms) {
      const x0 = Math.max(0, Math.floor(r.rect[0] / T) - 1), y0 = Math.max(0, Math.floor(r.rect[1] / T) - 1);
      const x1 = Math.min(P.tw - 1, Math.ceil(r.rect[2] / T)), y1 = Math.min(P.th - 1, Math.ceil(r.rect[3] / T));
      for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
        const c = id[y * P.tw + x];
        if (c >= 0 && !out[c].includes(r)) out[c].push(r);
      }
    }
    for (let c = 0; c < out.length; c++) if (!out[c]) out[c] = [];
    return out;
  }

  function Dungeon(world, opts) {
    opts = opts || {};
    this.w = world;
    this.mode = opts.mode || 'story';
    const L = world.level, nav = world.nav;
    const byId = {}; for (const r of nav.rooms) byId[r.id] = r;
    // при 3–5 героях в пати — дополнительная волна в каждой комнате
    const extra = world.heroes.length >= 3 ? 1 : 0;
    const mk = (id, i) => {
      const r = byId[id];
      if (!r) throw new Error(SA.T('Комната ') + id + SA.T(' не найдена на карте ') + nav.map);
      return { id, x: r.x, y: r.y, r: r.r, idx: i, boss: false, cleared: false, active: false, waves: (L.waves || 2) + extra, wave: 0, elite: false };
    };
    this.proc = !!nav.proc;
    if (this.proc) {
      // процедурная карта: боевые комнаты в любом порядке, арена открывается последней
      const combat = nav.rooms.filter((r) => r.type === 'combat');
      this.rooms = combat.map((r, i) => Object.assign(mk(r.id, i), { rect: r.rect, type: 'combat' }));
      const br = nav.rooms.find((r) => r.type === 'boss');
      this.bossRoom = Object.assign(mk(br.id, 0), { rect: br.rect, boss: true, type: 'boss', idx: this.mode === 'abyss' ? -1 : 0 });
      if (this.mode === 'abyss') { this.depth = opts.depth; this.bossIds = opts.bosses; this.recent = []; }
      // все комнаты карты (с особыми) — для мини-карты: посещённые и соседние видны
      this.map = nav.rooms.map((r) => ({ id: r.id, type: r.type, gx: r.gx, gy: r.gy, rect: r.rect, links: r.links, x: r.x, y: r.y, visited: r.type === 'start' }));
      // туман (как в Soul Knight): открытые клетки карты (1 — видна). Сначала — стартовая комната и её коридоры; вошёл в коридор —
      // открывается комната на другом его конце (её видно, пока идёшь). fogAt — когда клетка открылась
      // (рендер проявляет её за FOG_FADE с), fogVer растёт при каждом изменении (рендер перерисовывает туман).
      const P = nav.proc;
      this.fog = new Uint8Array(P.tw * P.th); this.fogAt = new Float32Array(P.tw * P.th); this.fogVer = 0; this.fogEnd = 0;
      this.corr = corridors(P, this.map); this.corrOpen = []; this.corrRooms = corridorRooms(P, this.corr, this.map);
      for (const r of this.map) if (r.visited) this.fogRoom(r);
      // комнаты испытаний: начинаются только у печати (startTrial), в зачистку уровня не входят
      this.trials = nav.rooms.filter((r) => r.type === 'trial').map((r) => Object.assign(mk(r.id, 4), { rect: r.rect, type: 'trial', trial: true, waves: 3 + extra, elite: true }));
    } else if (this.mode === 'abyss') {
      this.depth = opts.depth;
      this.bossIds = opts.bosses;
      this.rooms = nav.rooms.map((r, i) => mk(r.id, i));
      this.bossRoom = Object.assign({}, this.rooms.slice().sort((a, b) => b.r - a.r)[0], { boss: true, idx: -1 });
      this.recent = [];
    } else {
      // бой запускается в любой комнате карты; для арены нужно зачистить столько комнат, сколько задано уровнем
      for (const id of L.rooms) if (!byId[id]) throw new Error(SA.T('Комната ') + id + SA.T(' не найдена на карте ') + nav.map);
      this.rooms = nav.rooms.filter((r) => r.id !== L.boss.room).map((r, i) => mk(r.id, i));
      const br = byId[L.boss.room];
      if (!br) throw new Error(SA.T('Арена ') + L.boss.room + SA.T(' не найдена на карте ') + nav.map);
      this.bossRoom = { id: br.id, x: br.x, y: br.y, r: br.r, boss: true, cleared: false, active: false, waves: (L.waves || 2) + extra, wave: 0, idx: 0 };
    }
    this.all = this.rooms.concat([this.bossRoom]);
    // финал уровня в сюжете: босс только на x.5, мини-босс на x.3, иначе портал дальше (разлом и Бездна — с боссом)
    this.finale = this.mode === 'story' ? (L.finale || 'boss') : 'boss';
    this.active = null;
    this.boss = null;
    this.finished = false;
    this.msgCd = 0;
    this.objFlow = new SA.NavGrid.FlowField(nav, SA.World.PLAYER_R);
    this.objective = null; this.objTimer = 0;
    // пол каждой комнаты (по стенам карты) и её двери
    for (const room of this.all) room.reg = room.rect ? nav.rectRegion(room.rect) : nav.computeRoomRegion(room);
    for (const room of this.trials || []) room.reg = nav.rectRegion(room.rect);
    if (this.proc) {
      // арена — после комнат пути к ней; 1–2 боковые можно пропустить (карты без bossNeed — все)
      if (this.mode !== 'abyss') this.need = Math.min(this.rooms.length, nav.proc.bossNeed || this.rooms.length);
      // «Только боссы»: проходная комната пуста, арена открыта сразу
      if (this.mode === 'rush') { for (const r of this.rooms) { r.cleared = true; r.free = true; } this.need = 0; }
      // печать арены: клетки её дверей непроходимы, пока не зачищены все комнаты
      this.seal = new Uint8Array(nav.w * nav.h);
      for (const d of this.bossRoom.reg.doors) for (const i of d.cells) this.seal[i] = 1;
      SA.Stations.setup(world, this, nav);
    } else if (this.mode !== 'abyss') {
      // комната, в которой герой появляется, не запирает его сразу
      for (const room of this.rooms) if (this.insideRoom(room, world.player)) { room.cleared = true; room.free = true; }
      this.need = Math.max(1, Math.min(L.rooms.length, this.rooms.filter((r) => !r.free).length));
    }
    // закрытая комната: всё за её дверями — стена для всех существ и снарядов
    world.initBreakables();
    SA.Env.initTraps(world);
    SA.Env.initSurfaces(world);
    nav.extraBlock = (x, y, r) => {
      if (world.bkGrid.size && world.bkAt(x, y, r || 0)) return true;   // целые ящики, бочки и вазы
      const a = this.active;
      if (a) return !nav.inRegion(a.reg, x, y);
      if (this.seal && this.sealed()) { const cx = nav.cx(x), cy = nav.cy(y); return nav.inside(cx, cy) && this.seal[cy * nav.w + cx] === 1; }
      return false;
    };
    world.onEnemyKilled = (e) => this.onKill(e);
    if (opts.stashRooms) this.placeStashes(opts.stashRooms, byId);
  }
  const P = Dungeon.prototype;

  // Тайники разлома: сундуки в комнатах вне маршрута.
  P.placeStashes = function (ids, byId) {
    const w = this.w, L = w.level;
    for (const id of ids) {
      const r = byId[id]; if (!r) continue;
      const pt = w.nav.safeDrop(r.x, r.y, 12); if (!pt) continue;
      const contents = [{ kind: 'coin', n: Math.round(30 * (1 + 0.3 * (L.lvl - 1))) }, { kind: 'item', id: this.floorMat(), n: 2 }];
      if (w.rng.chance(0.25)) contents.push({ kind: 'weapon', id: randomWeapon(w, L.floor, false), n: 1 });
      w.chests.push({ kind: 'chest', stash: true, x: pt[0], y: pt[1], opened: false, openT: 0, contents });
    }
  };
  P.floorMat = function () {
    const w = this.w, mats = Object.keys(w.D.materials).filter((m) => w.D.materials[m].floor === w.level.floor && !/heart|core/.test(m));
    return w.rng.pick(mats);
  };

  // Арена запечатана: сюжет/разлом — пока не зачищены все боевые комнаты; Бездна — пока глубина не кратна боссу.
  P.sealed = function () {
    if (this.bossRoom.cleared || this.finished) return false;
    if (this.mode === 'abyss') return this.depth % this.w.D.sys.abyss.bossEvery !== 0;
    return !this.bossReady();
  };

  // Открыть клетку тумана (запоминается время — рендер её проявляет).
  P.fogOpen = function (i) { if (!this.fog[i]) { this.fog[i] = 1; this.fogAt[i] = this.w.time || 0; this.fogDirty = true; } };
  // Открыть комнату целиком (со стенами вокруг) и коридоры, которые из неё выходят.
  P.fogRoom = function (r) {
    const P = this.w.nav.proc, T = P.T, x0 = Math.max(0, Math.floor(r.rect[0] / T) - 1), y0 = Math.max(0, Math.floor(r.rect[1] / T) - 2);
    const x1 = Math.min(P.tw - 1, Math.ceil(r.rect[2] / T)), y1 = Math.min(P.th - 1, Math.ceil(r.rect[3] / T));
    for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) this.fogOpen(y * P.tw + x);
    r.lit = true;
    this.corrRooms.forEach((rooms, c) => { if (rooms.includes(r) && !this.corrOpen[c]) { this.corrOpen[c] = true; this.fogCorr(c); } });
  };
  // Открыть коридор целиком: его пол и стены вокруг (две клетки сверху — верх стены).
  P.fogCorr = function (c) {
    const P = this.w.nav.proc;
    for (let i = 0; i < this.corr.length; i++) {
      if (this.corr[i] !== c) continue;
      const x = i % P.tw, y = (i - x) / P.tw;
      for (let yy = Math.max(0, y - 2); yy <= Math.min(P.th - 1, y + 1); yy++) for (let xx = Math.max(0, x - 1); xx <= Math.min(P.tw - 1, x + 1); xx++) this.fogOpen(yy * P.tw + xx);
    }
  };
  // Видна ли точка (туман открыт). Без тумана — всё видно.
  P.seen = function (x, y) {
    if (!this.fog) return true;
    const P = this.w.nav.proc, tx = Math.floor(x / P.T), ty = Math.floor(y / P.T);
    return tx < 0 || ty < 0 || tx >= P.tw || ty >= P.th || this.fog[ty * P.tw + tx] === 1;
  };
  Dungeon.FOG_FADE = FOG_FADE;
  P.update = function (dt) {
    const w = this.w, p = w.player;
    this.msgCd -= dt;
    if (this.fog) {
      // герой вошёл в коридор — открыт весь коридор; шагнул в комнату — вся комната
      const P = w.nav.proc, T = P.T;
      for (const h of w.heroes) {
        if (h.dead) continue;
        const tx = Math.floor(h.x / T), ty = Math.floor(h.y / T);
        if (tx < 0 || ty < 0 || tx >= P.tw || ty >= P.th) continue;
        const c = this.corr[ty * P.tw + tx];
        if (c >= 0) {
          if (!this.corrOpen[c]) { this.corrOpen[c] = true; this.fogCorr(c); }
          for (const r of this.corrRooms[c]) if (!r.lit) this.fogRoom(r);   // из коридора видна комната на другом конце
        }
        for (const r of this.map) if (!r.lit && h.x >= r.rect[0] && h.x < r.rect[2] && h.y >= r.rect[1] && h.y < r.rect[3]) this.fogRoom(r);
      }
      if (this.fogDirty) { this.fogDirty = false; this.fogVer++; this.fogEnd = (w.time || 0) + FOG_FADE; }
    }
    if (this.map) {
      // мини-карта: отмечаем комнату под героем; у запечатанной арены — подсказка
      const cur = this.map.find((r) => p.x >= r.rect[0] && p.x < r.rect[2] && p.y >= r.rect[1] && p.y < r.rect[3]);
      this.current = cur || null;
      // тёмная комната: рендер гасит свет, автоприцел видит только ближних врагов
      const dark = !!(cur && ((w.nav.proc.darkRooms && w.nav.proc.darkRooms.includes(cur.id)) || (w.allDark && cur.type === 'combat')));
      if (dark && !w.inDark && !(w.tips && w.tips.dark)) { (w.tips || (w.tips = {})).dark = true; w.emit('msg', { text: SA.T('Тёмная комната — враги видны только рядом') }); }
      w.inDark = dark;
      if (cur && !cur.visited) { cur.visited = true; this.fogRoom(cur); this.fogVer++; }
      if (this.seal && this.sealed() && this.msgCd <= 0) {
        if (this.bossRoom.reg.doors.some((d) => U.dist(d.x, d.y, p.x, p.y) < 70)) {
          this.msgCd = 4;
          const pg = this.progress();
          w.emit('msg', { text: this.mode === 'abyss' ? SA.T('Арена откроется на глубине, кратной ') + w.D.sys.abyss.bossEvery : SA.T('Арена запечатана: зачистите все комнаты (') + pg.cleared + '/' + pg.total + ')' });
          w.emit('sfx', { name: 'lock' });
        }
      }
    }
    // порядок свободный: двери закрываются в любой незачищенной комнате, когда герой прошёл внутрь
    if (!this.active && !this.finished && !w.awaitChoice) {
      const room = this.roomAt(p);
      if (room) this.enter(room);
    }
    if (this.active && (!this.active.boss || this.active.early)) {
      const room = this.active;
      const alive = w.enemies.filter((e) => !e.dead).length;
      if (alive === 0 && !room.spawning) {
        if (room.wave < room.waves) this.spawnWave(room);
        else this.clearRoom(room);
      }
    }
    this.updateObjective(dt);
  };

  P.insideRoom = function (room, e) {
    const nav = this.w.nav, cx = nav.cx(e.x), cy = nav.cy(e.y);
    if (!nav.inside(cx, cy)) return false;
    const i = cy * nav.w + cx, reg = room.reg;
    return reg.region[i] === 1 && reg.doorDist[i] >= Math.min(3, Math.ceil(reg.maxDoorDist / 2));
  };

  // Сколько комнат зачищено в этом заходе (стартовая не считается; ранний бой на арене считается).
  P.clearedCount = function () {
    return this.rooms.filter((r) => r.cleared && !r.free).length + (this.bossRoom.earlyDone ? 1 : 0);
  };
  P.bossReady = function () { return this.clearedCount() >= this.need; };

  // Незачищенная комната, в которой стоит герой; арена до готовности — обычная комната с волнами.
  P.roomAt = function (p) {
    if (this.mode === 'abyss') return this.abyssRoomAt(p);
    for (const r of this.rooms) {
      if (r.cleared || !this.insideRoom(r, p)) continue;
      r.idx = this.clearedCount(); r.wave = 0;
      r.elite = this.clearedCount() === this.need - 1;
      return r;
    }
    const B = this.bossRoom;
    if (B.cleared || !this.insideRoom(B, p)) return null;
    if (this.bossReady()) { B.early = false; return B; }
    if (B.earlyDone || this.proc) return null;
    B.early = true; B.idx = this.clearedCount(); B.wave = 0;
    return B;
  };

  // Бездна: глубина начинается в любой из недавно не посещённых комнат; каждая десятая — босс на арене.
  P.abyssRoomAt = function (p) {
    const A = this.w.D.sys.abyss, boss = this.depth % A.bossEvery === 0;
    let r = null;
    if (boss) { if (this.insideRoom(this.bossRoom, p)) r = this.bossRoom; }
    else r = this.rooms.find((x) => !this.recent.includes(x.id) && x.id !== this.bossRoom.id && this.insideRoom(x, p)) || null;
    if (!r) return null;
    this.prepareAbyss(r, boss);
    return r;
  };
  P.prepareAbyss = function (r, boss) {
    const w = this.w, A = w.D.sys.abyss;
    r.cleared = false;
    if (!boss) {
      r.wave = 0; r.waves = w.rng.int(2, 3); r.elite = this.depth % A.eliteEvery === 0; r.idx = this.depth - 1;
      this.recent.push(r.id);
      if (this.recent.length > Math.max(1, this.rooms.length - 2)) this.recent.shift();
    }
    w.mod.hp = 1 + A.hp * this.depth; w.mod.dmg = 1 + A.dmg * this.depth;
  };

  // Ближайшая цель (мини-карта и боты; на экране стрелки нет).
  P.nextRoom = function () {
    const p = this.w.player, near = (list) => list.sort((a, b) => U.dist2(a.x, a.y, p.x, p.y) - U.dist2(b.x, b.y, p.x, p.y))[0] || null;
    if (this.mode === 'abyss') {
      if (this.depth % this.w.D.sys.abyss.bossEvery === 0) return this.bossRoom;
      return near(this.rooms.filter((r) => !this.recent.includes(r.id) && r.id !== this.bossRoom.id)) || this.rooms[0];
    }
    if (this.bossRoom.cleared) return null;
    if (this.bossReady()) return this.bossRoom;
    return near(this.rooms.filter((r) => !r.cleared));
  };

  P.enter = function (room) {
    const w = this.w;
    this.active = room;
    room.active = true;
    // двери закрыты: передвижение, спавн и лут — только по полу этой комнаты
    w.nav.localReach = room.reg.region;
    // союзники, оставшиеся за дверями, переносятся к игроку
    for (const h of w.heroes) {
      if (h === w.player || w.nav.inRegion(room.reg, h.x, h.y)) continue;
      const pt = w.nav.randomSpawn(w.rng, w.player.x, w.player.y, 70, h.r, null, 0);
      if (pt) { h.x = pt[0]; h.y = pt[1]; h.dash = null; w.emit('fx', { kind: 'poof', x: h.x, y: h.y - 20, color: '#9fe3ff' }); }
    }
    w.emit('sfx', { name: 'lock' });
    w.emit('roomLock', { room });
    if (room.boss && !room.early && this.finale === 'mini') { this.spawnMini(room); return; }
    if (room.boss && !room.early) {
      const L = w.level, bossId = this.mode === 'abyss' ? w.rng.pick(this.bossIds) : L.boss.id, def = w.D.bosses[bossId];
      w.emit('banner', { text: def.name, sub: this.mode === 'abyss' ? SA.T('Глубина ') + this.depth : L.name + ' · ' + L.id, boss: true });
      room.spawning = true;
      w.after(1.0, () => {
        const pt = w.nav.safeDrop(room.x, room.y, def.r + 2) || [room.x, room.y];
        const b = SA.Bosses.make(w, bossId, pt[0], pt[1], room);
        w.enemies.push(b);
        this.boss = b;
        room.spawning = false;
        w.emit('fx', { kind: 'portal', x: b.x, y: b.y, big: true });
        w.emit('bossStart', { boss: b });
      });
    } else {
      w.emit('msg', { text: this.mode === 'abyss' ? SA.T('Глубина ') + this.depth + (room.elite ? SA.T(': элитная комната!') : '') : SA.T('Двери закрыты: отразите волны!') });
      this.spawnWave(room);
    }
  };

  // Мини-босс: усиленный страж уровня (крупнее, крепче, со своим приёмом) и двое помощников.
  P.spawnMini = function (room) {
    const w = this.w, L = w.level, def = w.D.enemies[L.elite];
    w.emit('banner', { text: SA.T('Мини-босс: ') + def.name, sub: L.name + ' · ' + L.id, boss: true });
    room.spawning = true;
    w.after(1.0, () => {
      const pt = w.nav.safeDrop(room.x, room.y, Math.ceil(def.r * 2) + 2) || [room.x, room.y];
      const e = SA.AI.makeEnemy(w, L.elite, pt[0], pt[1], { elite: true, hpMul: 2.4, scale: 1.45, name: SA.T('Мини-босс: ') + def.name });
      e.mini = true; e.room = room; e.dmgMul *= 1.15;
      w.enemies.push(e);
      this.boss = e;
      for (let i = 0; i < 2; i++) {
        const q = w.nav.randomSpawn(w.rng, room.x, room.y, room.r, 14, w.player, 90, (x, y) => room.reg.doorDist[w.nav.cy(y) * w.nav.w + w.nav.cx(x)] >= 3);
        if (q) { const m = SA.AI.makeEnemy(w, w.rng.pick(L.enemies), q[0], q[1]); m.room = room; w.enemies.push(m); }
      }
      room.spawning = false;
      w.emit('fx', { kind: 'portal', x: e.x, y: e.y, big: true });
      w.emit('bossStart', { boss: e });
    });
  };

  P.spawnWave = function (room) {
    const w = this.w, L = w.level;
    room.wave++;
    room.spawning = true;
    // больше врагов в каждой следующей комнате; в последней — элитный страж
    let n = (L.perWave || 3) + Math.min(2, room.idx) + (room.wave - 1) + ((w.D.sys.difficulty || {}).extraPerWave || 0);
    if (this.mode === 'abyss') n = (L.perWave || 3) + Math.floor(this.depth / w.D.sys.abyss.perWaveEvery);
    const pool = L.enemies;
    const types = [];
    for (let i = 0; i < n; i++) types.push(w.rng.pick(pool));
    if (room.elite && room.wave === room.waves && L.elite) types.push({ elite: L.elite });
    if (room.trial && room.wave === room.waves && L.elite) types.push({ elite: L.elite });   // в испытании стражей двое
    // стая: к каждому волку — ещё один (не больше двух лишних на волну)
    let pack = 0;
    for (const t of types.slice()) { const d = typeof t === 'string' && w.D.enemies[t]; if (d && d.traits && d.traits.includes('pack') && pack < 2) { types.push(t); pack++; } }
    const affixLeft = { n: Math.ceil(n * (w.affixCap || 0.5)) }, aRate = room.trial ? Math.max(0.5, w.affixRate || 0) : w.affixRate;
    w.after(0.4, () => {
      for (const t of types) {
        const typeId = t.elite || t, def = w.D.enemies[typeId];
        const scale = t.elite ? w.D.enemyScaling.eliteScale : 1;
        // по всему полу комнаты, но не в дверных проёмах
        const reg = room.reg, nav = w.nav;
        const pt = nav.randomSpawn(w.rng, room.x, room.y, room.r * 1.25, Math.ceil(def.r * scale) + 3, w.player, 80,
          (x, y) => reg.doorDist[nav.cy(y) * nav.w + nav.cx(x)] >= 3);
        if (!pt) continue;
        const e = SA.AI.makeEnemy(w, typeId, pt[0], pt[1], { elite: !!t.elite });
        e.room = room;
        if (w.enemySpeed) e.speed *= w.enemySpeed;   // испытание недели «Спешка»
        // разлом перераспределяет стихии обычных врагов (значок, урон и эффект следуют за новой стихией)
        if (w.randomEl) e.el = w.rng.pick(Object.keys(w.D.elements));
        if (aRate && affixLeft.n > 0 && w.rng.chance(aRate)) { SA.Modes.applyAffix(w, e, SA.Modes.rollAffix(w)); affixLeft.n--; }
        // сюжет: страж уровня со 2-го этажа (или на ступени выше 1) получает особое свойство
        else if (t.elite && w.mode === 'story' && !e.affix && (L.floor >= 2 || w.tier > 1)) SA.Modes.applyAffix(w, e, SA.Modes.rollAffix(w));
        w.enemies.push(e);
        w.emit('fx', { kind: 'portal', x: pt[0], y: pt[1] });
      }
      room.spawning = false;
      if (room.wave > 1) w.emit('msg', { text: SA.T('Волна ') + room.wave + '/' + room.waves });
    });
  };

  P.clearRoom = function (room) {
    const w = this.w, p = w.player;
    if (room.early) { room.early = false; room.earlyDone = true; } else room.cleared = true;
    room.active = false;
    this.active = null;
    w.nav.setLocalReach(null);
    w.endFight();
    w.emit('sfx', { name: 'unlock' });
    w.emit('roomClear', { room });
    // сундук в центре комнаты (на проходимой клетке)
    const pt = w.nav.safeDrop(room.x, room.y, 12) || [p.x, p.y];
    w.chests.push({ kind: 'chest', x: pt[0], y: pt[1], opened: false, openT: 0, rare: !!room.trial, contents: room.trial ? this.trialChest() : this.roomChest(room) });
    if (room.trial) {
      w.profile.stats.trials = (w.profile.stats.trials || 0) + 1;
      w.emit('banner', { text: SA.T('Испытание пройдено!'), sub: SA.T('Редкий сундук открыт для вас') });
      w.emit('sfx', { name: 'rare' });
      return;
    }
    if (this.mode === 'abyss') {
      const shards = 1 + Math.floor(this.depth / 5);
      w.profile.shards += shards; w.runStats.shards = (w.runStats.shards || 0) + shards;
      this.depth++;
      this.offerBlessing();
      return;
    }
    // задание «Лунный спутник»: раненый зверёк появляется в первой зачищенной комнате этажа 2
    const q = w.profile.quests.active;
    if (q && q.id === 'q_moon' && !q.step && w.level.floor === 2 && !w.props.some((o) => o.type === 'wounded')) {
      const sp = w.nav.safeDrop(room.x + 40, room.y + 30, 12) || pt;
      w.props.push({ kind: 'prop', type: 'wounded', icon: '🦊', label: SA.T('Помочь раненому зверьку'), x: sp[0], y: sp[1], hold: 1.5, holdT: 0 });
      w.emit('msg', { text: SA.T('Рядом раненый зверёк!') });
    }
    // все комнаты зачищены: уровень без босса — открывается портал дальше; иначе арена (перед боссом — лечение до 70% HP)
    if (this.bossReady() && !this.bossOpened) {
      this.bossOpened = true;
      if (this.finale === 'exit') { this.openExit(); return; }
      for (const h of w.heroes) if (h.hp < h.maxHp * 0.7) { h.hp = Math.round(h.maxHp * 0.7); w.emit('fx', { kind: 'heal', x: h.x, y: h.y - 20 }); }
      w.emit('msg', { text: this.finale === 'mini' ? SA.T('Печать арены снята! Впереди страж уровня.') : SA.T('Печать арены снята! Босс ждёт.') });
      w.emit('sfx', { name: 'unseal' });
    } else w.emit('msg', { text: SA.T('Комната очищена!') });
  };

  // Уровень без босса пройден: в дальней комнате — сундук и портал на следующий уровень забега.
  P.openExit = function () {
    const w = this.w, L = w.level, room = this.bossRoom;
    room.cleared = true; this.finished = true;
    SA.Profile.markCleared(w.profile, L.id, w.runStats.time);
    if (w.tier) SA.Profile.raiseTier(w.profile, w.baseLevelId || L.id, w.tier);   // ступень растёт и на уровнях без босса
    const nextId = w.D.levelOrder[w.D.levelOrder.indexOf(L.id) + 1];
    const pc = w.nav.safeDrop(room.x - 40, room.y, 12) || [room.x, room.y];
    w.chests.push({ kind: 'chest', x: pc[0], y: pc[1], opened: false, openT: 0, contents: this.roomChest(Object.assign({}, room, { idx: 4 })) });
    this.runPortals(room, nextId);
    w.emit('msg', { text: SA.T('Путь открыт: портал дальше — в дальней комнате') });
    w.emit('sfx', { name: 'unseal' });
  };
  // Порталы после уровня. Правило забега: выйти в хаб с добычей можно только после босса этажа.
  P.runPortals = function (room, nextId) {
    const w = this.w, story = this.mode === 'story', floorEnd = this.finale === 'boss';
    const list = [];
    if (!story) list.push({ label: SA.T('Вернуться в хаб') });
    else if (!floorEnd) list.push({ label: SA.T('Дальше: ') + nextId + ' ' + w.D.levels[nextId].name, next: nextId, run: true, color: '#ffd23f' });
    else {
      list.push({ label: SA.T('В хаб с добычей'), home: true });
      if (nextId) list.push({ label: SA.T('Дальше: этаж ') + w.D.levels[nextId].floor + ' · ' + w.D.levels[nextId].name, next: nextId, run: true, color: '#ffd23f' });
      else list.push({ label: SA.T('В Бездну: бесконечный спуск'), abyss: true, run: true, color: '#b48cff' });
    }
    let prev = null;
    list.forEach((o, i) => {
      const dx = list.length > 1 ? (i ? 50 : -50) : 0;
      const pt = w.nav.safeDrop(room.x + dx, room.y + 30, 16, prev ? (x, y) => U.dist(x, y, prev[0], prev[1]) > 60 : null) || [w.player.x + dx, w.player.y];
      prev = pt;
      w.portals.push(Object.assign({ kind: 'portal', x: pt[0], y: pt[1] }, o));
    });
  };

  // Выбор 1 из 3 благословений (sub — подпись: «Начало забега», «Дар статуи»); false — брать уже нечего.
  P.offerBlessing = function (sub) {
    const w = this.w, options = SA.Modes.blessingOptions(w.D, w);
    if (!options.length) return false;
    if (w.autoChoice) { SA.Modes.applyBlessing(w, options[0]); return true; }
    if (this.mode === 'abyss') w.awaitChoice = true;   // Бездна ждёт выбора перед следующей глубиной
    w.emit('blessing', { options, depth: this.depth, sub: sub || null });
    return true;
  };
  // Испытание: печать сломана — двери закрываются, три волны (в последней — двое стражей), награда — редкий сундук.
  P.startTrial = function (st) {
    const room = (this.trials || []).find((r) => r.id === st.room);
    if (!room || room.cleared || this.active) return false;
    st.used = true;
    room.wave = 0; room.idx = 4;
    this.w.emit('banner', { text: SA.T('Испытание'), sub: SA.T('Три волны, в последней — двое стражей') });
    this.enter(room);
    return true;
  };
  P.armorFor = function (floor) { return randomArmor(this.w, floor); };
  P.trialChest = function () {
    const w = this.w, L = w.level, rng = w.rng;
    const out = [{ kind: 'coin', n: Math.round(60 * (1 + 0.3 * (L.lvl - 1)) * w.mod.reward) }, { kind: 'item', id: this.floorMat(), n: 3 }, { kind: 'item', id: 'skill_token', n: 1 }, { kind: 'item', id: SA.Profile.rndSeed(() => rng.next()), n: 2 }];
    out.push({ kind: 'weapon', id: SA.Stations.pickWeapon(rng, L.floor, rng.chance(0.3) ? 'epic' : 'rare'), n: 1 });
    if (rng.chance(0.6)) out.push({ kind: 'item', id: randomArmor(w, L.floor), n: 1 });
    return out;
  };

  P.roomChest = function (room) {
    const w = this.w, L = w.level, rng = w.rng;
    const out = [{ kind: 'coin', n: Math.round((12 + Math.min(4, room.idx) * 6) * (1 + 0.3 * (L.lvl - 1)) * w.mod.reward) }];
    if (rng.chance(0.45)) out.push({ kind: 'item', id: 'potion_s', n: 1 });
    if (rng.chance(0.2)) out.push({ kind: 'item', id: SA.Profile.rndSeed(() => rng.next()), n: 1 });   // семя для сада
    if (w.season) out.push({ kind: 'fest', n: rng.int(1, 3) });
    out.push({ kind: 'item', id: this.floorMat(), n: rng.int(1, 2) });
    if (rng.chance(0.3)) out.push({ kind: 'item', id: 'pet_food', n: 1 });
    if (rng.chance(0.3)) out.push({ kind: 'item', id: rng.pick(Object.keys(w.D.pickups)), n: 1 });   // предмет забега
    if (rng.chance(0.06)) out.push({ kind: 'weapon', id: randomWeapon(w, L.floor, false), n: 1 });
    if (rng.chance(0.12)) out.push({ kind: 'item', id: randomArmor(w, L.floor), n: 1 });   // броня или шлем этажа
    return out;
  };

  P.onKill = function (e) {
    const w = this.w, L = w.level, rng = w.rng;
    if (e.isBoss || e.mini) { this.bossDefeated(e); return; }
    // золото и опыт гарантированы, материалы — по шансу; оружие дают только сундуки, стражи и боссы
    const coins = Math.round(rng.int(e.coins[0], e.coins[1]) * w.mod.reward);
    const parts = Math.min(4, Math.max(1, Math.round(coins / 10)));
    for (let i = 0; i < parts; i++) w.dropLoot(e.x, e.y, 'coin', null, Math.ceil(coins / parts));
    // сферы энергии и здоровья (элиты — наверняка)
    if (rng.chance(e.elite ? 1 : 0.32)) w.dropLoot(e.x, e.y, 'orb_e', null, 1);
    if (e.elite) w.dropLoot(e.x, e.y, 'orb_e', null, 1);
    if (rng.chance(e.elite ? 0.5 : 0.045)) w.dropLoot(e.x, e.y, 'orb_h', null, 1);
    for (const [id, ch] of e.def.drops) if (rng.chance(ch * (e.elite ? 1.5 : 1))) w.dropLoot(e.x, e.y, 'item', id, 1);
    if (e.elite && rng.chance(0.15)) w.dropWeapon(e.x, e.y, randomWeapon(w, L.floor, false));
    if (rng.chance(e.elite ? 0.5 : 0.04)) w.dropLoot(e.x, e.y, 'item', rng.pick(Object.keys(w.D.pickups)), 1);
    if (e.elite && rng.chance(0.25)) w.dropLoot(e.x, e.y, 'item', randomArmor(w, L.floor), 1);
    if (e.elite && rng.chance(0.15)) w.dropLoot(e.x, e.y, 'item', SA.Profile.rndSeed(() => rng.next()), 1);
    if (w.season && rng.chance(e.elite ? 0.7 : 0.1)) w.dropLoot(e.x, e.y, 'fest', null, e.elite ? 3 : 1);   // жетоны праздника
    this.giveXP(e.xp);
  };

  // Опыт получают все участники: у каждого героя свой уровень.
  P.giveXP = function (xp) {
    const w = this.w;
    w.runStats.xp += Math.round(xp);
    for (const h of w.heroes) {
      if (h.merc || h.remote) continue;   // наёмник опыт не копит; гость кооператива получит опыт у себя в конце забега
      const ups = SA.Profile.addXP(w.profile, xp, h.id);
      if (ups <= 0) continue;
      w.refreshHeroStats(h);
      if (h === w.player) {
        h.hp = h.maxHp;
        w.emit('levelUp', { level: SA.Profile.heroLevel(w.profile) });
        w.emit('sfx', { name: 'levelup' });
      }
    }
  };

  P.bossDefeated = function (b) {
    const w = this.w, L = w.level, room = this.bossRoom, pr = w.profile;
    room.cleared = true; room.active = false; this.active = null; this.finished = true;
    w.nav.setLocalReach(null);
    w.cancelTimers(b.tag);
    w.endFight();
    w.hazards = w.hazards.filter((h) => h.owner === 'player');
    w.projectiles = w.projectiles.filter((x) => x.owner === 'player');
    for (const e of w.enemies) if (!e.dead) w.killEnemy(e);
    if (this.mode === 'abyss') { this.abyssBossReward(b); return; }
    if (this.mode === 'rush') { this.rushReward(b); return; }
    const story = this.mode === 'story';
    // испытание недели: первая победа за неделю — 3 zC, каждый новый лучший результат — +1 zC за 10% прибавки сверх прежнего
    if (w.weekly && SA.Net) SA.Net.submit('weekly', String(w.weekly.key), { name: SA.Profile.netName(pr), hero: pr.activeHero, time: Math.round(w.runStats.time), pct: w.weekly.pct }).catch(() => {});   // таблица рекордов недели
    if (w.daily && SA.Net) SA.Net.submit('daily', String(w.daily), { name: SA.Profile.netName(pr), hero: pr.activeHero, time: Math.round(w.runStats.time) }).catch(() => {});   // таблица рекордов дня
    if (w.weekly) {
      const wk = w.weekly, best = pr.weekly[wk.key];
      pr.stats.weekly = (pr.stats.weekly || 0) + 1;
      if (best === undefined || wk.pct > best) {
        const zc = (best === undefined ? 3 : 0) + Math.round((wk.pct - (best || 0)) / 10);
        pr.weekly[wk.key] = wk.pct; pr.zcoin += zc;
        if (zc > 0) w.after(2.4, () => w.emit('msg', { text: SA.T('Испытание недели пройдено! +') + zc + ' zC' }));
      }
    }
    // испытание дня: лучшее время за день, первая победа за день — +5 zC
    if (w.daily) {
      const firstToday = !pr.daily[w.daily];
      if (firstToday || w.runStats.time < pr.daily[w.daily]) pr.daily[w.daily] = Math.round(w.runStats.time);
      if (firstToday) { pr.stats.daily = (pr.stats.daily || 0) + 1; pr.zcoin += 5; w.after(2.4, () => w.emit('msg', { text: SA.T('Испытание дня пройдено! +5 zC') })); }
    }
    const first = story ? SA.Profile.markCleared(pr, L.id, w.runStats.time) : false;
    if (w.tier) SA.Profile.raiseTier(pr, w.baseLevelId || L.id, w.tier);
    if (!story) pr.riftWins = (pr.riftWins || 0) + 1;
    // добыча закрепляется только при выходе в хаб (game.leaveDungeon), не здесь: впереди может быть следующий уровень забега
    w.emit('shake', { power: 10 });
    w.emit('banner', { text: SA.T('Победа!'), sub: b.name + SA.T(' повержен') + (first ? SA.T(' · первая победа') : '') });
    const cMul = (1 + 0.3 * (L.lvl - 1)) * w.mod.reward * (b.mini ? 0.6 : 1);
    const coins = Math.round((first ? 60 : 25) * cMul * (b.def.floorBoss ? 2 : 1));
    for (let i = 0; i < 6; i++) w.dropLoot(b.x, b.y, 'coin', null, Math.ceil(coins / 6));
    const mats = Object.keys(w.D.materials).filter((m) => w.D.materials[m].floor === L.floor);
    for (let i = 0; i < (first ? 3 : 2); i++) w.dropLoot(b.x, b.y, 'item', w.rng.pick(mats), 1);
    if (w.season) for (let i = 0; i < (b.mini ? 2 : 4); i++) w.dropLoot(b.x, b.y, 'fest', null, 2);
    if (L.boss.drop && (first || w.rng.chance(0.3))) {
      if (w.D.weapons[L.boss.drop]) w.dropWeapon(b.x, b.y, L.boss.drop); else w.dropLoot(b.x, b.y, 'item', L.boss.drop, 1);
    }
    // повторная победа над главным боссом: 3% редкое, 0.3% высшее
    if (!first && b.def.floorBoss) {
      const R = w.D.sys.repeatBossDrop, r = w.rng.next();
      const rar = r < R.epic ? 'epic' : r < R.epic + R.rare ? 'rare' : null;
      if (rar) w.dropWeapon(b.x, b.y, randomWeaponOf(w, L.floor, rar));
    }
    // Мини-дракончик — редкая находка у боссов этажа 5
    if (L.floor === 5 && !pr.pets.dragon && w.rng.chance(0.02)) { SA.Profile.grantPet(pr, 'dragon'); w.emit('banner', { text: SA.T('Новый питомец!'), sub: SA.T('Мини-дракончик') }); }
    w.dropLoot(b.x, b.y, 'item', 'skill_token', first ? 2 : 1);   // жетоны для прокачки навыков
    this.giveXP((first ? 300 : 110) * (1 + 0.35 * (L.lvl - 1)) * (b.def.floorBoss ? 2 : 1) * w.mod.reward);
    // порталы: после мини-босса — дальше по забегу; после босса этажа — в хаб с добычей или дальше
    const order = w.D.levelOrder, nextId = story ? order[order.indexOf(L.id) + 1] : null;
    this.runPortals(room, nextId);
    w.after(1.6, () => w.emit('reward', { level: L, first, options: this.rewardOptions(first) }));
  };

  // «Только боссы»: награда за бой, лечение и портал к следующему боссу; после последнего — zCoin, редкое оружие, выход.
  P.rushReward = function (b) {
    const w = this.w, room = this.bossRoom, pr = w.profile, st = w.rush, L = w.level;
    w.emit('shake', { power: 10 });
    const coins = Math.round(40 * (1 + 0.3 * (L.lvl - 1)));
    for (let i = 0; i < 5; i++) w.dropLoot(b.x, b.y, 'coin', null, Math.ceil(coins / 5));
    w.dropLoot(b.x, b.y, 'orb_h', null, 1); w.dropLoot(b.x, b.y, 'orb_h', null, 1); w.dropLoot(b.x, b.y, 'orb_e', null, 1);
    this.giveXP(150 * (1 + 0.35 * (L.lvl - 1)));
    const last = !st || st.idx >= st.list.length - 1;
    const pt = w.nav.safeDrop(room.x, room.y + 30, 16) || [w.player.x, w.player.y];
    if (!last) {
      w.emit('banner', { text: SA.T('Босс повержен!'), sub: SA.T('Впереди бой ') + (st.idx + 2) + ' / ' + st.list.length });
      w.portals.push({ kind: 'portal', x: pt[0], y: pt[1], rush: true, next: true, label: SA.T('Следующий босс') });
    } else {
      pr.stats.bossRush = (pr.stats.bossRush || 0) + 1;
      pr.zcoin += 10;
      w.dropWeapon(b.x, b.y, SA.Stations.pickWeapon(w.rng, L.floor, 'rare'));
      w.emit('banner', { text: SA.T('Все боссы повержены!'), sub: '+10 zC' });
      w.portals.push({ kind: 'portal', x: pt[0], y: pt[1], label: SA.T('В хаб с добычей') });
    }
  };

  // Босс Бездны: осколки и безопасный портал — выйти с добычей или идти глубже.
  P.abyssBossReward = function (b) {
    const w = this.w, room = this.bossRoom, pr = w.profile;
    pr.shards += 5; w.runStats.shards = (w.runStats.shards || 0) + 5;
    w.emit('shake', { power: 10 });
    w.emit('banner', { text: SA.T('Глубина ') + this.depth + SA.T(' пройдена'), sub: b.name + SA.T(' повержен') });
    const L = w.level;
    for (let i = 0; i < 6; i++) w.dropLoot(b.x, b.y, 'coin', null, Math.ceil((20 + this.depth * 2) * (1 + 0.3 * (L.lvl - 1)) / 6));
    w.dropLoot(b.x, b.y, 'item', 'skill_token', 1);
    if (w.rng.chance(0.4)) w.dropWeapon(b.x, b.y, randomWeapon(w, L.floor, true));
    this.giveXP(110 * (1 + 0.35 * (L.lvl - 1)));
    this.depth++;
    const pt = w.nav.safeDrop(room.x - 50, room.y + 30, 16) || [w.player.x, w.player.y];
    const pn = w.nav.safeDrop(room.x + 50, room.y + 30, 16, (x, y) => U.dist(x, y, pt[0], pt[1]) > 60) || [pt[0] + 60, pt[1]];
    w.portals.push({ kind: 'portal', x: pt[0], y: pt[1], label: SA.T('Выйти с добычей') });
    w.portals.push({ kind: 'portal', x: pn[0], y: pn[1], label: SA.T('Идти глубже'), deeper: true, color: '#b48cff' });
  };

  // Награда выбора: 3 предложения (оружие, навык, улучшение/ресурсы). Первая победа — гарантированно сильное оружие.
  P.rewardOptions = function (first) {
    const w = this.w, L = w.level, pr = w.profile, rng = w.rng, D = w.D;
    const opts = [];
    const relic = L.boss.relic && !pr.firstRewards[L.id] ? L.boss.relic : null;
    const roll = () => SA.Profile.rollWeapon;
    const weapon = (id, note) => ({ kind: 'item', id, note, roll: roll()(id, () => rng.next()) });
    if (first && relic) opts.push(weapon(relic, SA.T('Реликвия этажа')));
    else opts.push(weapon(randomWeapon(w, L.floor, first), first ? SA.T('Оружие ступени') : SA.T('Оружие')));
    const skill = L.boss.skill && !pr.ownedSkills.includes(L.boss.skill) ? L.boss.skill : null;
    if (skill && (first || rng.chance(0.05))) opts.push({ kind: 'skill', id: skill, note: SA.T('Навык босса') });
    else {
      const generic = ['slash_wave', 'shadow_step', 'holy_burst', 'pierce_arrow'].filter((s) => !pr.ownedSkills.includes(s));
      if (generic.length) opts.push({ kind: 'skill', id: rng.pick(generic), note: SA.T('Новый навык') });
      else opts.push({ kind: 'item', id: 'potion_l', n: 3, note: SA.T('Запас зелий') });
    }
    opts.push({ kind: 'item', id: 'skill_token', n: 1, coins: Math.round(80 * (1 + 0.3 * (L.lvl - 1))), note: SA.T('Жетон навыка + монеты') });
    return opts;
  };

  function randomWeapon(w, floor, better) {
    const ids = Object.keys(w.D.weapons).filter((id) => {
      const d = w.D.weapons[id];
      return d.floor === floor && !d.relic && (!better || d.rarity !== 'common');
    });
    return w.rng.pick(ids.length ? ids : Object.keys(w.D.weapons).filter((id) => w.D.weapons[id].floor === floor));
  }
  // Броня или шлем этажа (без самых редких — их дают сундуки алтаря и кузнец).
  function randomArmor(w, floor) {
    const ids = Object.keys(w.D.armor).filter((id) => w.D.armor[id].floor === floor && w.D.armor[id].rarity !== 'epic');
    return w.rng.pick(ids.length ? ids : Object.keys(w.D.armor));
  }
  function randomWeaponOf(w, floor, rarity) {
    const ids = Object.keys(w.D.weapons).filter((id) => w.D.weapons[id].floor === floor && w.D.weapons[id].rarity === rarity);
    return ids.length ? w.rng.pick(ids) : randomWeapon(w, floor, true);
  }

  // Цель для стрелки-подсказки: ближайшая неочищенная комната → арена → портал.
  P.updateObjective = function (dt) {
    const w = this.w;
    this.objTimer -= dt;
    if (this.objTimer > 0) return;
    this.objTimer = 0.5;
    let obj = null;
    if (this.active) obj = null;
    else if (this.finished) obj = w.portals[0] || null;
    else if (!w.awaitChoice) obj = this.nextRoom();
    if (obj !== this.objective) {
      this.objective = obj;
      if (obj) { const at = obj.reg ? this.roomGoal(obj) : [obj.x, obj.y]; this.objFlow.build(at[0], at[1]); }
    }
  };
  // Самая глубокая клетка пола комнаты: центр круга из разметки иногда лежит вне пола.
  // Самая глубокая клетка пола комнаты: центр круга из разметки иногда лежит вне пола.
  P.roomAnchor = function (room) {
    if (room.anchor) return room.anchor;
    const reg = room.reg, nav = this.w.nav;
    let bi = reg.cells[0], best = -1;
    for (const i of reg.cells) if (reg.doorDist[i] < 99 && reg.doorDist[i] > best) { best = reg.doorDist[i]; bi = i; }
    room.anchor = [(bi % nav.w + 0.5) * nav.cell, (Math.floor(bi / nav.w) + 0.5) * nav.cell];
    return room.anchor;
  };
  // Куда ведёт цель «следующая комната»: ближайшая к центру клетка, где герой уже «внутри» (глубина от дверей),
  // с запасом от стен и не зажатая ящиками и бочками (самая глубокая клетка — часто угол, а углы заставлены).
  P.roomGoal = function (room) {
    if (room.goal) return room.goal;
    const reg = room.reg, nav = this.w.nav, need = Math.min(3, Math.ceil(reg.maxDoorDist / 2));
    let bi = -1, bd = Infinity;
    for (const i of reg.cells) {
      const dd = reg.doorDist[i];
      if (dd >= 99 || dd < need || nav.clr[i] < 16 || (nav.dynD && nav.dynD[i] < 24)) continue;
      const d2 = U.dist2((i % nav.w + 0.5) * nav.cell, (Math.floor(i / nav.w) + 0.5) * nav.cell, room.x, room.y);
      if (d2 < bd) { bd = d2; bi = i; }
    }
    room.goal = bi < 0 ? this.roomAnchor(room) : [(bi % nav.w + 0.5) * nav.cell, (Math.floor(bi / nav.w) + 0.5) * nav.cell];
    return room.goal;
  };
  P.objectiveDir = function () {
    const p = this.w.player;
    if (!this.objective) return null;
    // в комнату стрелка ведёт, пока двери не закроются; к порталу — вплотную
    if (this.objective.reg ? this.insideRoom(this.objective, p) : U.dist(p.x, p.y, this.objective.x, this.objective.y) < 18) return null;
    return this.objFlow.dir(p.x, p.y);
  };

  P.progress = function () {
    return { cleared: this.mode === 'abyss' ? 0 : Math.min(this.clearedCount(), this.need), total: this.need, boss: this.bossRoom.cleared, depth: this.depth, ready: this.mode !== 'abyss' && this.bossReady() };
  };

  return Dungeon;
})();
