// Процедурные карты: компактная сетка комнат, соединённых коридорами, и лобби-зал.
// Карта собирается из тайлов (T мировых px); маска проходимости — те же тайлы, по CPT клеток на тайл.
// Результат — объект в формате data/nav/*.json (его принимает SA.NavGrid) плюс разметка для отрисовки.
SA.ProcGen = (function () {
  const U = SA.U;
  const T = 32;            // тайл, мировых px
  const CPT = 4;           // клеток навигации на тайл
  const CELL = T / CPT;    // 8 px
  const G = 23;            // шаг сетки комнат, тайлов
  const CW = 3;            // ширина коридора, тайлов
  const PAD = 4;           // пустота вокруг карты, тайлов
  const VOID = 0, FLOOR = 1, WALL = 2, BLOCK = 3;
  const DIRS = [[1, 0], [-1, 0], [0, 1], [0, -1]];
  const SIZES = {
    start: [11, 11], combat: null, boss: [21, 19], shop: [11, 9], forge: [11, 9], chest: [9, 9],
    statue: [11, 9], merchant: [11, 9], trial: [13, 11], secret: [9, 9], event: [11, 9], camp: [11, 9], stable: [11, 9],
  };

  // ---------- граф комнат ----------
  // opts: {seed, combat, specials:['shop','forge','chest'...]}
  // Путь к арене — цепочка боевых комнат от старта; арена босса — тупик за последней комнатой цепочки.
  // 1–2 боевые комнаты (при 4+ боевых — две) стоят в стороне от пути: их можно пропустить и сразу идти к боссу,
  // поэтому по прохождению арена — последняя или предпоследняя комната. Петли не сокращают путь к арене.
  function layout(opts) {
    const rng = new U.RNG(opts.seed || 1);
    const nComb = Math.max(1, opts.combat || 4), specials = opts.specials || [];
    const at = new Map(), rooms = [], edges = [];
    const key = (x, y) => x + ',' + y;
    const add = (type, gx, gy, from) => {
      const r = { id: type === 'boss' ? 'B' : type[0] + rooms.length, type, gx, gy, links: [] };
      if (type === 'combat') r.id = 'c' + rooms.filter((q) => q.type === 'combat').length;
      rooms.push(r); at.set(key(gx, gy), r);
      if (from) link(from, r);
      return r;
    };
    const link = (a, b) => { if (a.links.includes(b)) return; a.links.push(b); b.links.push(a); edges.push([a, b]); };
    const freeAround = (r) => DIRS.map(([dx, dy]) => [r.gx + dx, r.gy + dy]).filter(([x, y]) => !at.has(key(x, y)));
    function neighbors(p) { return DIRS.filter(([dx, dy]) => at.has(key(p[0] + dx, p[1] + dy))).length; }
    // свободная клетка рядом с r: по возможности такая, что касается только r (комнаты не слипаются)
    const spotNear = (r) => { const all = freeAround(r), lone = all.filter((s) => neighbors(s) === 1); return all.length ? rng.pick(lone.length ? lone : all) : null; };
    const start = add('start', 0, 0);
    const skip = nComb >= 4 ? 2 : nComb >= 2 ? 1 : 0;
    // путь: цепочка боевых комнат
    const chain = [];
    for (let i = 0, cur = start; i < nComb - skip; i++) {
      const s = spotNear(cur);
      if (!s) break;
      cur = add('combat', s[0], s[1], cur); chain.push(cur);
    }
    // арена — тупик за последней комнатой пути (ставится раньше особых комнат, чтобы ей хватило места)
    const last = chain.length ? chain[chain.length - 1] : start, bs = spotNear(last);
    if (bs) add('boss', bs[0], bs[1], last);
    // пропускаемые боевые комнаты — отводки от старта и комнат пути (кроме последней)
    let guard = 0;
    while (rooms.filter((r) => r.type === 'combat').length < nComb && guard++ < 500) {
      const pool = [start].concat(chain.slice(0, Math.max(1, chain.length - 1))).filter((r) => freeAround(r).length);
      if (!pool.length) break;
      const r = rng.pick(pool), s = spotNear(r);
      add('combat', s[0], s[1], r);
    }
    // особые комнаты (автомат, переплавильня, тайник) — на боковых ветках боевых комнат
    for (const type of specials) {
      const pool = rooms.filter((r) => (r.type === 'combat' || r.type === 'start') && freeAround(r).length);
      if (!pool.length) break;
      const r = rng.pick(pool.filter((q) => q.type === 'combat').length ? pool.filter((q) => q.type === 'combat') : pool);
      const s = rng.pick(freeAround(r));
      add(type, s[0], s[1], r);
    }
    // пара петель между соседними боевыми комнатами — путь не всегда линейный, но к арене не короче
    const need = pathNeed(start);
    for (const r of rooms) {
      if (r.type !== 'combat') continue;
      for (const [dx, dy] of DIRS) {
        const o = at.get(key(r.gx + dx, r.gy + dy));
        if (!o || o.type !== 'combat' || r.links.includes(o) || !rng.chance(0.3)) continue;
        link(r, o);
        if (pathNeed(start) < need) { r.links.pop(); o.links.pop(); edges.pop(); }
      }
    }
    return { rooms, edges, start, need };
  }
  // Сколько боевых комнат минимум проходит путь от старта до арены (в каждой закрываются двери).
  // Очередь по возрастанию: комнат мало, простая сортировка достаточна.
  function pathNeed(start) {
    const d = new Map([[start, 0]]), q = [start];
    while (q.length) {
      q.sort((a, b) => d.get(a) - d.get(b));
      const r = q.shift();
      if (r.type === 'boss') return d.get(r);
      for (const o of r.links) {
        if (o.type !== 'combat' && o.type !== 'boss') continue;
        const v = d.get(r) + (o.type === 'combat' ? 1 : 0);
        if (!d.has(o) || v < d.get(o)) { d.set(o, v); if (!q.includes(o)) q.push(o); }
      }
    }
    return 0;
  }

  // ---------- тайлы ----------
  function makeGrid(tw, th) { return { tw, th, t: new Uint8Array(tw * th), deco: [] }; }
  const tget = (m, x, y) => (x < 0 || y < 0 || x >= m.tw || y >= m.th ? VOID : m.t[y * m.tw + x]);
  const tset = (m, x, y, v) => { if (x >= 0 && y >= 0 && x < m.tw && y < m.th) m.t[y * m.tw + x] = v; };
  function fill(m, x0, y0, x1, y1, v) { for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) tset(m, x, y, v); }
  // Стены: всё пустое вокруг пола (8 соседей) + второй ряд над «лицевой» стеной — у стен видна толщина.
  function buildWalls(m) {
    const isF = (x, y) => { const v = tget(m, x, y); return v === FLOOR || v === BLOCK; };
    for (let y = 0; y < m.th; y++) for (let x = 0; x < m.tw; x++) {
      if (tget(m, x, y) !== VOID) continue;
      let near = false;
      for (let oy = -1; oy <= 1 && !near; oy++) for (let ox = -1; ox <= 1; ox++) if (isF(x + ox, y + oy)) { near = true; break; }
      if (!near && isF(x, y + 2) && !isF(x, y + 1)) near = true;
      if (near) tset(m, x, y, WALL);
    }
  }

  // ---------- данж ----------
  // opts: {seed, combat, specials, floor}
  function dungeon(opts) {
    const rng = new U.RNG((opts.seed || 1) * 31 + 7);
    const L = layout(opts);
    // размеры комнат
    for (const r of L.rooms) {
      const s = SIZES[r.type];
      r.w = s ? s[0] : rng.pick([13, 15, 17]);
      r.h = s ? s[1] : rng.pick([11, 13, 15]);
    }
    let gx0 = Infinity, gy0 = Infinity, gx1 = -Infinity, gy1 = -Infinity;
    for (const r of L.rooms) { gx0 = Math.min(gx0, r.gx); gy0 = Math.min(gy0, r.gy); gx1 = Math.max(gx1, r.gx); gy1 = Math.max(gy1, r.gy); }
    const half = 11;   // половина самой большой комнаты (арена 21×19)
    const tw = (gx1 - gx0) * G + half * 2 + 1 + PAD * 2, th = (gy1 - gy0) * G + half * 2 + 1 + PAD * 2 + 1;
    const m = makeGrid(tw, th);
    for (const r of L.rooms) {
      r.cx = PAD + half + (r.gx - gx0) * G; r.cy = PAD + half + 1 + (r.gy - gy0) * G;
      r.x0 = r.cx - (r.w - 1) / 2; r.x1 = r.cx + (r.w - 1) / 2; r.y0 = r.cy - (r.h - 1) / 2; r.y1 = r.cy + (r.h - 1) / 2;
      fill(m, r.x0, r.y0, r.x1, r.y1, FLOOR);
    }
    // коридоры по прямой между центрами соседних клеток
    const k = (CW - 1) / 2;
    for (const [a, b] of L.edges) {
      if (a.gy === b.gy) { const l = a.gx < b.gx ? a : b, rr = l === a ? b : a; fill(m, l.x1 + 1, a.cy - k, rr.x0 - 1, a.cy + k, FLOOR); }
      else { const t = a.gy < b.gy ? a : b, bb = t === a ? b : a; fill(m, a.cx - k, t.y1 + 1, a.cx + k, bb.y0 - 1, FLOOR); }
    }
    // двери: полоса коридора сразу за краем комнаты
    for (const r of L.rooms) {
      r.doors = [];
      for (const o of r.links) {
        const side = o.gx > r.gx ? 'e' : o.gx < r.gx ? 'w' : o.gy > r.gy ? 's' : 'n';
        r.doors.push({ side, to: o.id });
      }
    }
    // укрытия в боевых комнатах: колонны/ящики узором, не у стен, не в центре
    for (const r of L.rooms) if (r.type === 'combat') placeCover(m, r, rng);
    // станции особых комнат стоят у верхней части комнаты и непроходимы
    for (const r of L.rooms) {
      if (r.type === 'shop') { tset(m, r.cx, r.cy - 2, BLOCK); m.deco.push({ type: 'vending', tx: r.cx, ty: r.cy - 2, block: true, station: true, room: r.id }); }
      if (r.type === 'forge') { fill(m, r.cx - 1, r.cy - 2, r.cx + 1, r.cy - 2, BLOCK); m.deco.push({ type: 'forge', tx: r.cx, ty: r.cy - 2, block: true, station: true, room: r.id }); }
      if (r.type === 'start') m.deco.push({ type: 'portalpad', tx: r.cx, ty: r.cy });
      // статуя богини (благословение за монеты), лавка странствующего торговца, печать испытания
      if (r.type === 'statue') { tset(m, r.cx, r.cy - 2, BLOCK); m.deco.push({ type: 'godstatue', tx: r.cx, ty: r.cy - 2, block: true, station: true, room: r.id }); }
      if (r.type === 'merchant') { fill(m, r.cx - 1, r.cy - 2, r.cx + 1, r.cy - 2, BLOCK); m.deco.push({ type: 'stall', tx: r.cx, ty: r.cy - 2, block: true, station: true, room: r.id }); }
      if (r.type === 'trial') { tset(m, r.cx, r.cy - 3, BLOCK); m.deco.push({ type: 'seal', tx: r.cx, ty: r.cy - 3, block: true, station: true, room: r.id }); }
      if (r.type === 'camp') { fill(m, r.cx - 1, r.cy - 2, r.cx + 1, r.cy - 2, BLOCK); m.deco.push({ type: 'ev_camp', tx: r.cx, ty: r.cy - 2, block: true, station: true, room: r.id }); }   // лагерь наёмников
      if (r.type === 'stable') { fill(m, r.cx - 1, r.cy - 2, r.cx + 1, r.cy - 2, BLOCK); m.deco.push({ type: 'stablepen', tx: r.cx, ty: r.cy - 2, block: true, station: true, room: r.id }); }   // загон с маунтом
      // событие: раненый путник, гадалка, алхимик или игровой автомат
      if (r.type === 'event') { const ev = rng.pick(['traveler', 'fortune', 'alchemist', 'slots']); tset(m, r.cx, r.cy - 2, BLOCK); m.deco.push({ type: 'ev_' + ev, tx: r.cx, ty: r.cy - 2, block: true, station: true, room: r.id, event: ev }); }
    }
    // тайная комната: проход к ней закрыт стеной с трещинами (ломается, как ящик), за ней — темнота до пролома
    m.secrets = [];
    for (const s of L.rooms) {
      if (s.type !== 'secret') continue;
      const e = L.edges.find(([a, b]) => a === s || b === s); if (!e) continue;
      const p = e[0] === s ? e[1] : e[0], k = (CW - 1) / 2, walls = [];
      let cover;
      if (s.gx > p.gx) { for (let y = p.cy - k; y <= p.cy + k; y++) walls.push([p.x1 + 1, y, 'e']); cover = [p.x1 + 2, p.cy - k - 2, s.x1 + 1, s.y1 + 1]; cover[1] = Math.min(cover[1], s.y0 - 2); }
      else if (s.gx < p.gx) { for (let y = p.cy - k; y <= p.cy + k; y++) walls.push([p.x0 - 1, y, 'w']); cover = [s.x0 - 1, Math.min(p.cy - k - 2, s.y0 - 2), p.x0 - 2, Math.max(p.cy + k + 1, s.y1 + 1)]; }
      else if (s.gy > p.gy) { for (let x = p.cx - k; x <= p.cx + k; x++) walls.push([x, p.y1 + 1, 's']); cover = [Math.min(p.cx - k - 1, s.x0 - 1), p.y1 + 2, Math.max(p.cx + k + 1, s.x1 + 1), s.y1 + 1]; }
      else { for (let x = p.cx - k; x <= p.cx + k; x++) walls.push([x, p.y0 - 1, 'n']); cover = [Math.min(p.cx - k - 1, s.x0 - 1), s.y0 - 2, Math.max(p.cx + k + 1, s.x1 + 1), p.y0 - 3]; }
      if (s.gx > p.gx) cover[3] = Math.max(p.cy + k + 1, s.y1 + 1);
      for (const [x, y, side] of walls) { tset(m, x, y, BLOCK); m.deco.push({ type: 'crackwall', tx: x, ty: y, breakable: true, secret: s.id, side, room: p.id }); }
      m.secrets.push({ room: s.id, cover });
    }
    // стихийные элементы этажа и уровня: лава, шипы, вода, громоотводы, сакуры, кристаллы…
    m.ground = new Uint8Array(m.tw * m.th);
    const theme = themeOf(opts.floor || 1, opts.level || '');
    themeRooms(m, L.rooms, L.edges, rng, theme);
    buildWalls(m);
    // декор: факелы на лицевых стенах комнат, растения и бочки по углам
    decorate(m, L.rooms, rng, theme);
    placeTraps(m, L.rooms, rng, opts.floor || 1);
    ensurePassable(m, L.rooms);
    for (const d of m.deco) if (d.breakable) tset(m, d.tx, d.ty, FLOOR);   // проход закрывают сами предметы, пока целы
    const out = toNav(m, 'proc_d' + (opts.seed || 1), L.rooms, L.rooms.find((r) => r.type === 'start'));
    out.proc.kind = 'dungeon';
    out.proc.edges = L.edges.map(([a, b]) => [a.id, b.id]);
    out.proc.bossNeed = L.need;   // столько комнат нужно зачистить до арены (остальные можно пропустить)
    out.proc.ground = m.ground;
    out.proc.traps = m.traps;
    out.proc.secrets = m.secrets;
    // тёмные комнаты: светло только у героев, факелов и выстрелов (чаще — в лунных руинах и на звёздном этаже)
    const DARK = { 1: 0.12, 2: 0.35, 3: 0.2, 4: 0.15, 5: 0.25 };
    out.proc.darkRooms = L.rooms.filter((r) => r.type === 'combat' && rng.chance(DARK[opts.floor || 1] || 0.15)).map((r) => r.id);
    out.proc.env = { hazard: theme.strike || null, rods: m.deco.filter((d) => d.rod).map((d) => ({ x: (d.tx + 0.5) * T, y: (d.ty + 0.5) * T, room: d.room })) };
    out.proc.theme = theme;
    out.proc.grass = grassPatches(m, L.rooms, theme, opts.seed || 1);
    return out;
  }
  // Высокая трава в боевых комнатах (свой генератор: остальная карта от неё не меняется).
  function grassPatches(m, rooms, t, seed) {
    const g = new Uint8Array(m.tw * m.th);
    if (!t.grass) return g;
    const rng = new U.RNG(seed * 131 + 17);
    for (const r of rooms) {
      if (r.type !== 'combat') continue;
      for (let k = rng.int(2, 4); k > 0; k--) {
        const sx = rng.int(r.x0 + 1, r.x1 - 3), sy = rng.int(r.y0 + 1, r.y1 - 2), w = rng.int(2, 4), h = rng.int(2, 3);
        for (let y = sy; y < sy + h; y++) for (let x = sx; x < sx + w; x++) {
          if (x > r.x1 - 1 || y > r.y1 - 1 || tget(m, x, y) !== FLOOR || m.ground[y * m.tw + x] || rng.chance(0.15)) continue;
          g[y * m.tw + x] = 1;
        }
      }
    }
    return g;
  }

  // ---------- стихии арен ----------
  // Поверхности (ground): 1 — лава (жжёт), 2 — шипы (замедляют), 3 — вода, 4 — доски моста.
  const G_LAVA = 1, G_THORN = 2, G_WATER = 3, G_PLANK = 4, G_ICE = 5, G_POISON = 6, G_CONV = 7;   // конвейер: 7 →, 8 ←, 9 ↓, 10 ↑
  // Этаж задаёт основу, слова в названии уровня — особые детали.
  // Названия уровней на русском — ключи стихийных деталей (не зависят от языка интерфейса).
  const LEVEL_NAMES = {
    '1.1': 'Сакуровые сады', '1.2': 'Шипастая роща', '1.3': 'Родник сакуры', '1.4': 'Корневой лабиринт', '1.5': 'Цветущие врата',
    '2.1': 'Серебряная тропа', '2.2': 'Тенекорневая чаща', '2.3': 'Туманная низина', '2.4': 'Лунные руины', '2.5': 'Зал затмения',
    '3.1': 'Дождевой берег', '3.2': 'Висячие мосты', '3.3': 'Затопленная машина', '3.4': 'Башни молний', '3.5': 'Сердце бури',
    '4.1': 'Пепельные ворота', '4.2': 'Кузнечные залы', '4.3': 'Зал печатей', '4.4': 'Лавовый канал', '4.5': 'Чёрный трон',
    '5.1': 'Сады парящих звёзд', '5.2': 'Зеркальный перевал', '5.3': 'Драконьи скалы', '5.4': 'Сломанный собор', '5.5': 'Зал астральной короны',
  };
  function themeOf(floor, levelId) {
    const n = (LEVEL_NAMES[levelId] || '').toLowerCase(), has = (w) => n.indexOf(w) >= 0;
    // props — крупные предметы (непроходимы), soft — мелкие стоячие (проходимы), decals — наземные детали, wall — на стенах
    const T0 = {
      1: { props: ['sakura', 'lantern', 'stonelantern', 'rock', 'sakura', 'shrine'], soft: ['bush', 'bamboo', 'bush', 'bamboo', 'sapling'], decals: ['petals', 'grass', 'flowers', 'pebbles', 'petals', 'pond'], wall: ['vines', 'scroll'], ground: null, strike: null },
      2: { props: ['moontree', 'ruin', 'grave', 'brokenpillar', 'lamppost', 'owlstatue'], soft: ['mushtall', 'reeds', 'bush', 'rootsbig'], decals: ['mushroom', 'moss', 'leaves', 'crack', 'grass'], wall: ['vines', 'moonsign'], ground: null, strike: null },
      3: { props: ['rod', 'rod', 'barrel', 'anchor', 'rock', 'crate', 'cannon'], soft: ['reeds', 'ropecoil', 'net'], decals: ['puddle', 'pebbles', 'debris', 'crack', 'puddle'], wall: ['lifebuoy'], ground: G_WATER, strike: 'storm' },
      4: { props: ['brazier', 'brazier', 'weaponrack', 'skullpile', 'brokenpillar', 'cauldron'], soft: ['candles', 'bonepile'], decals: ['ember', 'bones', 'crack', 'debris'], wall: ['chainwall', 'warbanner'], ground: G_LAVA, strike: null },
      5: { props: ['crystal', 'starstone', 'statue', 'brokenpillar', 'orrery'], soft: ['shardlet', 'shardlet', 'candles', 'floatrock'], decals: ['rune', 'sparkle', 'tiles', 'sparkle', 'nebula'], wall: ['wallrune'], ground: null, strike: 'starfall' },
    }[floor] || { props: ['pillar'], soft: [], decals: [], wall: [], ground: null, strike: null };
    const t = { floor, props: T0.props.slice(), soft: T0.soft.slice(), wall: T0.wall.slice(), decals: T0.decals.slice(), ground: T0.ground, strike: T0.strike, gates: false, windows: false, planks: false, extra: [], fog: false, grass: floor <= 2 };
    if (has('сад') || has('рощ') || has('лес')) t.grass = true;   // высокая трава: горит, огонь бежит по ней
    if (has('шип')) { t.ground = G_THORN; t.decals.push('thorns'); }
    if (has('родник') || has('дождев') || has('затоплен')) { t.ground = G_WATER; t.decals.push('lily'); }
    if (has('корн')) t.decals.push('roots');
    if (has('врата') || has('ворота')) t.gates = true;
    if (has('серебр')) t.props.push('moontree');
    if (has('туман')) t.fog = true;
    if (has('руин')) t.props.push('ruin', 'ruin');
    if (has('затмен')) t.extra.push('eclipse');
    if (has('мост')) t.planks = true;
    if (has('машин')) t.decals.push('gear');
    if (has('башни') || has('бури')) t.props.push('rod', 'rod');
    if (has('пеплов') || has('пепел')) t.decals.push('ash');
    if (has('кузнеч')) t.props.push('anvil', 'anvil');
    if (has('печат')) t.decals.push('seal');
    if (has('лав')) t.lavaMore = true;
    if (has('трон')) t.windows = 'banner';
    if (has('звёзд') || has('звезд')) t.props.push('starstone', 'starstone');
    if (has('зеркал')) t.props.push('mirror', 'mirror');
    if (has('дракон')) t.props.push('skull');
    if (has('собор')) t.windows = 'window';
    if (has('корон')) t.extra.push('crown');
    return t;
  }

  // Свободная клетка комнаты: не у центральных «крестовых» проходов к дверям, не на препятствиях.
  function roomSpots(m, r, margin) {
    const out = [];
    for (let y = r.y0 + margin; y <= r.y1 - margin; y++) for (let x = r.x0 + margin; x <= r.x1 - margin; x++) {
      if (Math.abs(x - r.cx) <= 2 || Math.abs(y - r.cy) <= 2) continue;
      if (tget(m, x, y) !== FLOOR || m.ground[y * m.tw + x]) continue;
      out.push([x, y]);
    }
    return out;
  }
  function themeRooms(m, rooms, edges, rng, t) {
    for (const r of rooms) {
      const combat = r.type === 'combat';
      // поверхности — только в боевых комнатах (в арене свои механизмы)
      if (combat && t.ground) {
        const patches = t.ground === G_LAVA ? (t.lavaMore ? 4 : 2) : 3;
        for (let k = 0; k < patches; k++) {
          const spots = roomSpots(m, r, 1);
          if (!spots.length) break;
          const [sx, sy] = rng.pick(spots), w = rng.int(2, 3), h = rng.int(1, 2);
          for (let y = sy; y < sy + h; y++) for (let x = sx; x < sx + w; x++) {
            if (x > r.x1 - 1 || y > r.y1 - 1 || Math.abs(x - r.cx) <= 2 || Math.abs(y - r.cy) <= 2 || tget(m, x, y) !== FLOOR) continue;
            m.ground[y * m.tw + x] = t.ground;
          }
        }
      }
      // крупные стихийные предметы (непроходимы)
      const nProps = r.type === 'boss' ? 4 : combat ? rng.int(4, 6) : r.type === 'start' ? 3 : 2;
      if (r.type === 'boss') {
        // арена: по углам, вдали от центра и механизмов
        const hw = (r.w - 1) / 2 - 2, hh = (r.h - 1) / 2 - 2;
        for (const [dx, dy] of [[-hw, -hh], [hw, -hh], [-hw, hh], [hw, hh]]) {
          const x = r.cx + dx, y = r.cy + dy, type = rng.pick(t.props);
          if (tget(m, x, y) !== FLOOR) continue;
          tset(m, x, y, BLOCK); m.deco.push({ type, tx: x, ty: y, block: true, rod: type === 'rod', room: r.id });
        }
      } else {
        for (let k = 0; k < nProps; k++) {
          const spots = roomSpots(m, r, combat ? 1 : 0).filter(([x, y]) => !m.deco.some((d) => d.block && Math.abs(d.tx - x) + Math.abs(d.ty - y) < 3));
          if (!spots.length) break;
          const [x, y] = rng.pick(spots), type = rng.pick(t.props);
          tset(m, x, y, BLOCK); m.deco.push({ type, tx: x, ty: y, block: true, rod: type === 'rod', room: r.id });
        }
      }
      // особые предметы уровня: алтарь затмения, корона — в стартовой комнате
      if (r.type === 'start') for (const type of t.extra) {
        const spots = roomSpots(m, r, 1);
        if (!spots.length) break;
        const [x, y] = rng.pick(spots);
        tset(m, x, y, BLOCK); m.deco.push({ type, tx: x, ty: y, block: true, room: r.id });
      }
      // мелкие стоячие детали (проходимы): кусты, бамбук, свечи, кристаллики — не в проходах к дверям
      const nSoft = !t.soft.length ? 0 : combat ? rng.int(7, 11) : r.type === 'boss' ? 6 : r.type === 'start' ? 5 : 3;
      for (let k = 0; k < nSoft; k++) {
        const spots = roomSpots(m, r, 0).filter(([x, y]) => !m.deco.some((d) => d.tx === x && d.ty === y));
        if (!spots.length) break;
        const [x, y] = rng.pick(spots);
        m.deco.push({ type: rng.pick(t.soft), tx: x, ty: y, soft: true, room: r.id });
      }
      // мелкие наземные детали (проходимы): лепестки, трава, цветы, грибы, руны, лужи, трещины…
      const nDec = r.type === 'boss' ? 40 : combat ? 46 : 20;
      for (let k = 0; k < nDec && t.decals.length; k++) {
        const x = rng.int(r.x0, r.x1), y = rng.int(r.y0, r.y1);
        if (tget(m, x, y) !== FLOOR || m.ground[y * m.tw + x]) continue;
        m.deco.push({ type: rng.pick(t.decals), tx: x, ty: y, flat: true, seed: rng.int(0, 999) });
      }
    }
    // коридоры: наземные детали и редкие мелкие предметы (проходимы), чтобы переходы не были пустыми
    for (const [a, b] of edges) {
      const k = (CW - 1) / 2, cells = [];
      if (a.gy === b.gy) { const l = a.gx < b.gx ? a : b, rr = l === a ? b : a; for (let x = l.x1 + 1; x < rr.x0; x++) for (let y = a.cy - k; y <= a.cy + k; y++) cells.push([x, y]); }
      else { const tp = a.gy < b.gy ? a : b, bb = tp === a ? b : a; for (let y = tp.y1 + 1; y < bb.y0; y++) for (let x = a.cx - k; x <= a.cx + k; x++) cells.push([x, y]); }
      for (const [x, y] of cells) {
        if (tget(m, x, y) !== FLOOR || m.ground[y * m.tw + x]) continue;
        const r0 = rng.next();
        if (r0 < 0.35 && t.decals.length) m.deco.push({ type: rng.pick(t.decals.filter((d) => d !== 'pond')) || t.decals[0], tx: x, ty: y, flat: true, seed: rng.int(0, 999) });
        else if (r0 < 0.42 && t.soft.length) m.deco.push({ type: rng.pick(t.soft), tx: x, ty: y, soft: true });
      }
    }
    // висячие мосты: коридоры выложены досками
    if (t.planks) for (const [a, b] of edges) {
      const k = (CW - 1) / 2;
      if (a.gy === b.gy) { const l = a.gx < b.gx ? a : b, rr = l === a ? b : a; for (let x = l.x1 + 1; x < rr.x0; x++) for (let y = a.cy - k; y <= a.cy + k; y++) m.ground[y * m.tw + x] = G_PLANK; }
      else { const tp = a.gy < b.gy ? a : b, bb = tp === a ? b : a; for (let y = tp.y1 + 1; y < bb.y0; y++) for (let x = a.cx - k; x <= a.cx + k; x++) m.ground[y * m.tw + x] = G_PLANK; }
    }
    // врата: тории над входами сверху и снизу комнат
    if (t.gates) for (const r of rooms) for (const d of r.doors || []) {
      if (d.side === 'n') m.deco.push({ type: 'torii', tx: r.cx, ty: r.y0, gate: true });
      if (d.side === 's') m.deco.push({ type: 'torii', tx: r.cx, ty: r.y1 + 1, gate: true });
    }
  }

  function placeCover(m, r, rng) {
    const hw = (r.w - 1) / 2, hh = (r.h - 1) / 2;
    if (hw < 6 || hh < 5) return;
    const ax = hw - 3, ay = hh - 3, bx = Math.max(2, Math.floor(hw / 2)), by = Math.max(2, Math.floor(hh / 2));
    const patterns = [
      [],
      [[-ax, -ay], [ax, -ay], [-ax, ay], [ax, ay]],
      [[-bx, -by], [bx, -by], [-bx, by], [bx, by]],
      [[-ax, 0], [ax, 0], [0, -ay], [0, ay]],
      [[-bx, -by], [-bx - 1, -by], [bx, by], [bx + 1, by]],
      [[-ax, -by], [-ax, by], [ax, -by], [ax, by], [0, -ay], [0, ay]],
    ];
    const pat = rng.pick(patterns), kind = rng.pick(['pillar', 'crate', 'pillar', 'pot']);
    for (const [dx, dy] of pat) {
      const x = r.cx + dx, y = r.cy + dy;
      if (Math.abs(dx) <= 1 && Math.abs(dy) <= 1) continue;
      tset(m, x, y, BLOCK);
      // ящики и горшки ломаются (world.breakables); колонны — нет
      m.deco.push(BREAKABLE[kind] ? { type: kind, tx: x, ty: y, breakable: true, room: r.id } : { type: kind, tx: x, ty: y, block: true });
    }
  }

  // Разрушаемые предметы: пока строится карта, клетка занята (BLOCK), чтобы другие предметы её обходили;
  // перед построением навигации клетка снова становится полом — проход закрывает сам предмет (world.bkAt).
  const BREAKABLE = { crate: 1, barrel: 1, pot: 1, vase: 1, xbarrel: 1 };
  function scatterBreakables(m, r, rng) {
    const used = new Set(m.deco.map((d) => d.tx + ',' + d.ty));
    const ok = (x, y) => {
      if (tget(m, x, y) !== FLOOR || used.has(x + ',' + y)) return false;
      if (Math.abs(x - r.cx) <= 2 && Math.abs(y - r.cy) <= 2) return false;           // середина свободна
      if (Math.abs(x - r.cx) <= 2 && (y <= r.y0 + 1 || y >= r.y1 - 1)) return false;   // проходы к дверям сверху и снизу
      if (Math.abs(y - r.cy) <= 2 && (x <= r.x0 + 1 || x >= r.x1 - 1)) return false;   // и слева, справа
      return true;
    };
    const put = (x, y, type) => { tset(m, x, y, BLOCK); m.deco.push({ type, tx: x, ty: y, breakable: true, room: r.id }); used.add(x + ',' + y); };
    // ящики, бочки и вазы — у стен, часто кучками по два-три
    const n = r.type === 'start' ? rng.int(1, 2) : rng.int(3, 6), kinds = ['crate', 'crate', 'pot', 'vase', 'barrel', 'vase'];
    for (let i = 0, tries = 0; i < n && tries < 80; tries++) {
      let x = rng.int(r.x0, r.x1), y = rng.int(r.y0, r.y1);
      if (rng.chance(0.75)) { if (rng.chance(0.5)) x = rng.chance(0.5) ? r.x0 + rng.int(0, 1) : r.x1 - rng.int(0, 1); else y = rng.chance(0.5) ? r.y0 + rng.int(0, 1) : r.y1 - rng.int(0, 1); }
      if (!ok(x, y)) continue;
      const t = rng.pick(kinds);
      put(x, y, t); i++;
      for (const [dx, dy] of [[1, 0], [0, 1], [-1, 0], [0, -1]]) if (i < n + 2 && rng.chance(0.3) && ok(x + dx, y + dy)) { put(x + dx, y + dy, rng.pick(kinds)); i++; }
    }
    // взрывные бочки — в боевых комнатах, ближе к центру, чтобы ими можно было подорвать врагов
    if (r.type === 'combat' && rng.chance(0.7)) {
      const k = rng.int(1, 2);
      for (let i = 0, tries = 0; i < k && tries < 60; tries++) {
        const x = rng.int(r.x0 + 2, r.x1 - 2), y = rng.int(r.y0 + 2, r.y1 - 2);
        if (ok(x, y)) { put(x, y, 'xbarrel'); i++; }
      }
    }
  }

  // Проходимость: из центра каждой комнаты достижимы все её двери, даже пока ящики и бочки целы
  // (кучки предметов не должны замыкать проход); иначе убирается предмет, ближайший к закрытой двери.
  function ensurePassable(m, rooms) {
    for (const r of rooms) {
      if (!r.doors || !r.doors.length) continue;
      const entries = r.doors.map((d) => d.side === 'n' ? [r.cx, r.y0] : d.side === 's' ? [r.cx, r.y1] : d.side === 'w' ? [r.x0, r.cy] : [r.x1, r.cy]);
      for (let guard = 0; guard < 16; guard++) {
        const seen = new Set([r.cx + ',' + r.cy]), q = [[r.cx, r.cy]];
        while (q.length) {
          const [x, y] = q.pop();
          for (const [dx, dy] of DIRS) {
            const nx = x + dx, ny = y + dy, k = nx + ',' + ny;
            if (seen.has(k) || nx < r.x0 || nx > r.x1 || ny < r.y0 || ny > r.y1 || tget(m, nx, ny) !== FLOOR) continue;
            seen.add(k); q.push([nx, ny]);
          }
        }
        const shut = entries.find(([x, y]) => !seen.has(x + ',' + y));
        if (!shut) break;
        let best = null, bd = 1e9;
        for (const d of m.deco) if (d.breakable && !d.secret && d.tx >= r.x0 && d.tx <= r.x1 && d.ty >= r.y0 && d.ty <= r.y1) { const dd = Math.abs(d.tx - shut[0]) + Math.abs(d.ty - shut[1]); if (dd < bd) { bd = dd; best = d; } }
        if (!best) break;
        tset(m, best.tx, best.ty, FLOOR); m.deco.splice(m.deco.indexOf(best), 1);
      }
    }
  }

  // Ловушки боевых комнат по этажам: выдвижные шипы и огненные струи (m.traps), яд, лёд и конвейеры (m.ground).
  const TRAPS = { 1: ['spikes', 'poison'], 2: ['spikes', 'ice'], 3: ['conveyor', 'spikes'], 4: ['vent', 'conveyor'], 5: ['vent', 'ice', 'spikes'] };
  function placeTraps(m, rooms, rng, floor) {
    m.traps = [];
    const kinds = TRAPS[floor] || TRAPS[1];
    for (const r of rooms) {
      if (r.type !== 'combat' || !rng.chance(0.75)) continue;
      const lane = (x, y) => (Math.abs(x - r.cx) <= 1 && (y <= r.y0 + 1 || y >= r.y1 - 1)) || (Math.abs(y - r.cy) <= 1 && (x <= r.x0 + 1 || x >= r.x1 - 1));
      const ok = (x, y) => tget(m, x, y) === FLOOR && !m.ground[y * m.tw + x] && !lane(x, y) && !(Math.abs(x - r.cx) <= 1 && Math.abs(y - r.cy) <= 1) && !m.traps.some((t) => t.tx === x && t.ty === y);
      const inner = (x, y) => x > r.x0 && x < r.x1 && y > r.y0 && y < r.y1 && ok(x, y);
      for (let gI = rng.int(1, 2); gI > 0; gI--) {
        const kind = rng.pick(kinds);
        for (let tries = 0; tries < 24; tries++) {
          const x0 = rng.int(r.x0 + 1, r.x1 - 1), y0 = rng.int(r.y0 + 1, r.y1 - 1), horiz = rng.chance(0.5);
          if (kind === 'spikes') {
            const cells = [];
            for (let i = 0, n = rng.int(3, 5); i < n; i++) cells.push(horiz ? [x0 + i, y0] : [x0, y0 + i]);
            if (!cells.every(([x, y]) => inner(x, y))) continue;
            cells.forEach(([x, y], i) => m.traps.push({ kind: 'spikes', tx: x, ty: y, room: r.id, ph: i * 0.18 }));
            break;
          }
          if (kind === 'vent') {   // струя бьёт от стены внутрь комнаты
            const side = rng.pick(['w', 'e', 'n', 's']);
            const x = side === 'w' ? r.x0 : side === 'e' ? r.x1 : rng.int(r.x0 + 2, r.x1 - 2), y = side === 'n' ? r.y0 : side === 's' ? r.y1 : rng.int(r.y0 + 2, r.y1 - 2);
            if (!ok(x, y)) continue;
            const d = { w: [1, 0], e: [-1, 0], n: [0, 1], s: [0, -1] }[side];
            m.traps.push({ kind: 'vent', tx: x, ty: y, dx: d[0], dy: d[1], room: r.id, ph: rng.next() * 3 });
            break;
          }
          // поверхности: яд и лёд — пятна, конвейер — полоса
          const w = kind === 'conveyor' ? (horiz ? rng.int(4, 6) : 1) : rng.int(2, kind === 'ice' ? 4 : 3);
          const h = kind === 'conveyor' ? (horiz ? 1 : rng.int(4, 6)) : rng.int(2, 3);
          const cells = [];
          for (let y = y0; y < y0 + h; y++) for (let x = x0; x < x0 + w; x++) cells.push([x, y]);
          if (!cells.every(([x, y]) => inner(x, y))) continue;
          const v = kind === 'ice' ? G_ICE : kind === 'poison' ? G_POISON : G_CONV + (horiz ? (rng.chance(0.5) ? 0 : 1) : (rng.chance(0.5) ? 2 : 3));
          for (const [x, y] of cells) m.ground[y * m.tw + x] = v;
          break;
        }
      }
    }
  }

  function decorate(m, rooms, rng, theme) {
    const has = (x, y, v) => tget(m, x, y) === v;
    for (const r of rooms) {
      // факелы — на верхней (лицевой) стене, симметрично
      const ty = r.y0 - 1;
      const xs = r.w >= 13 ? [r.x0 + 2, r.x1 - 2] : [r.x0 + 1, r.x1 - 1];
      if (r.type === 'boss') xs.push(r.cx - 5, r.cx + 5);
      for (const x of xs) if (has(x, ty, WALL) && has(x, ty + 1, FLOOR)) m.deco.push({ type: 'torch', tx: x, ty, wall: true });
      // витражи собора / знамёна тронного зала — между факелами
      if (theme && theme.windows) for (const x of [r.cx - 4, r.cx + 4]) if (has(x, ty, WALL) && has(x, ty + 1, FLOOR)) m.deco.push({ type: theme.windows, tx: x, ty, wall: true });
      // лианы, цепи — на свободных местах верхней стены
      if (theme && theme.wall && theme.wall.length) {
        const used = new Set(m.deco.filter((d) => d.wall && d.ty === ty).map((d) => d.tx));
        for (let x = r.x0 + 1; x <= r.x1 - 1; x++) {
          if (used.has(x) || used.has(x - 1) || used.has(x + 1) || !rng.chance(0.42)) continue;
          if (has(x, ty, WALL) && has(x, ty + 1, FLOOR)) { m.deco.push({ type: rng.pick(theme.wall), tx: x, ty, wall: true }); used.add(x); }
        }
      }
      // мелочи у стен (не на пути и не в дверях)
      if (r.type === 'combat' || r.type === 'start') {
        const corners = [[r.x0, r.y0], [r.x1, r.y0], [r.x0, r.y1], [r.x1, r.y1]];
        for (const [x, y] of corners) if (rng.chance(0.55) && has(x, y, FLOOR)) {
          tset(m, x, y, BLOCK);
          const type = rng.pick(['barrel', 'plant', 'plant', 'crate']);
          m.deco.push(BREAKABLE[type] ? { type, tx: x, ty: y, breakable: true, room: r.id } : { type, tx: x, ty: y, block: true });
        }
        scatterBreakables(m, r, rng);
      }
    }
  }

  // Тайлы → маска навигации и описание для NavGrid.
  function toNav(m, name, rooms, startRoom) {
    const w = m.tw * CPT, h = m.th * CPT, walk = new Uint8Array(w * h);
    for (let ty = 0; ty < m.th; ty++) for (let tx = 0; tx < m.tw; tx++) {
      if (m.t[ty * m.tw + tx] !== FLOOR) continue;
      for (let cy = 0; cy < CPT; cy++) for (let cx = 0; cx < CPT; cx++) walk[(ty * CPT + cy) * w + tx * CPT + cx] = 1;
    }
    const navRooms = rooms.map((r) => ({
      id: r.id, type: r.type, x: (r.cx + 0.5) * T, y: (r.cy + 0.5) * T, r: (Math.min(r.w, r.h) / 2 - 0.5) * T,
      rect: [r.x0 * T, r.y0 * T, (r.x1 + 1) * T, (r.y1 + 1) * T], gx: r.gx, gy: r.gy, links: r.links.map((o) => o.id), doors: r.doors || [],
    }));
    const st = startRoom ? [(startRoom.cx + 0.5) * T, (startRoom.cy + 1.5) * T] : [w * CELL / 2, h * CELL / 2];
    return {
      map: name, w, h, cell: CELL, scale: 1, imgW: m.tw * T, imgH: m.th * T, start: st, rooms: navRooms, points: {}, walkArr: walk,
      proc: { tiles: m.t, tw: m.tw, th: m.th, T, deco: m.deco },
    };
  }

  // ---------- лобби ----------
  // Здание лобби из трёх комнат: зал (кристалл данжа, герои на постаментах, наставник, доска заданий, алтарь),
  // слева — кузница, справа — лавка, снизу — коридор с воротами в город.
  // Координаты точек — в мировых px (scale = 1).
  function lobby(opts) {
    const season = opts && opts.season;
    const HW = 31, HH = 21, SW = 15, SH = 13, CORR = 4;
    const XS = PAD, XH = XS + SW + CORR, XR = XH + HW + CORR, YH = PAD + 1, YS = YH + (HH - SH) / 2;
    const GW = 15, GH = 10, XG = XS, YG = YS + SH + CORR;   // оранжерея (сад) — под кузницей, конюшня — под лавкой
    const m = makeGrid(XR + SW + PAD, Math.max(YH + HH + CORR + 2, YG + GH + 1) + PAD);
    fill(m, XH, YH, XH + HW - 1, YH + HH - 1, FLOOR);                 // зал
    fill(m, XS, YS, XS + SW - 1, YS + SH - 1, FLOOR);                 // кузница
    fill(m, XR, YS, XR + SW - 1, YS + SH - 1, FLOOR);                 // лавка
    const cy = YH + (HH - 1) / 2, cx = XH + (HW - 1) / 2;
    fill(m, XS + SW, cy - 1, XH - 1, cy + 1, FLOOR);                  // коридор в кузницу
    fill(m, XH + HW, cy - 1, XR - 1, cy + 1, FLOOR);                  // коридор в лавку
    fill(m, cx - 1, YH + HH, cx + 1, YH + HH + CORR - 1, FLOOR);      // коридор к воротам города
    fill(m, XG, YG, XG + GW - 1, YG + GH - 1, FLOOR);                 // оранжерея
    fill(m, XS + (SW - 1) / 2 - 1, YS + SH, XS + (SW - 1) / 2 + 1, YG - 1, FLOOR);   // проход из кузницы в оранжерею
    fill(m, XR, YG, XR + GW - 1, YG + GH - 1, FLOOR);                 // конюшня
    fill(m, XR + (SW - 1) / 2 - 1, YS + SH, XR + (SW - 1) / 2 + 1, YG - 1, FLOOR);   // проход из лавки в конюшню
    const at = (X0, Y0) => (tx, ty) => [(X0 + tx + 0.5) * T, (Y0 + ty + 0.5) * T];
    const P = at(XH, YH), PS = at(XS, YS), PR = at(XR, YS);
    const block = (X0, Y0) => (tx, ty, type, extra) => { tset(m, X0 + tx, Y0 + ty, BLOCK); m.deco.push(Object.assign({ type, tx: X0 + tx, ty: Y0 + ty, block: true }, extra || {})); };
    const deco = (X0, Y0) => (tx, ty, type, extra) => m.deco.push(Object.assign({ type, tx: X0 + tx, ty: Y0 + ty }, extra || {}));
    const bH = block(XH, YH), dH = deco(XH, YH), bS = block(XS, YS), dS = deco(XS, YS), bR = block(XR, YS), dR = deco(XR, YS);
    // --- зал ---
    dH(13, 5, 'rug', { w: 5, h: 16, color: 'red' });
    for (let x = 12; x <= 18; x++) for (let y = 1; y <= 4; y++) dH(x, y, 'dais');
    bH(15, 3, 'crystalbase');
    for (const x of [1, 2, 28, 29]) bH(x, 0, 'shelf');
    bH(5, 0, 'fireplace', { w: 3 }); bH(6, 0, 'fireplace_part'); bH(7, 0, 'fireplace_part');
    bH(23, 0, 'fireplace', { w: 3 }); bH(24, 0, 'fireplace_part'); bH(25, 0, 'fireplace_part');
    for (const [x, y] of [[0, 20], [30, 20], [0, 4], [30, 4], [10, 0], [20, 0]]) bH(x, y, 'plant');
    for (const x of [3, 9, 12, 18, 21, 27]) dH(x, -1, 'torch', { wall: true });
    dH(15, -1, 'banner', { wall: true });
    const heroSpots = [[3, 8], [7, 8], [3, 12], [7, 12], [5, 16], [27, 8], [23, 8], [27, 12], [23, 12], [25, 16]].map(([x, y]) => { dH(x, y, 'pedestal'); return P(x, y); });
    bH(19, 12, 'luckmachine', { station: true });   // автомат удачи (призы за монеты)
    if (season) {   // праздник: лавка напротив автомата удачи и украшения зала
      bH(11, 12, 'fest_' + season, { station: true });
      const D4 = { autumn: ['fest_pumpkin', 'fest_lanternpost'], winter: ['fest_snowman', 'fest_tree'], spring: ['fest_flowers', 'fest_sakura'], summer: ['fest_sunflower', 'fest_flag'] }[season];
      for (const [x, y] of [[1, 8], [29, 8], [1, 14], [29, 14]]) bH(x, y, D4[0]);
      for (const [x, y] of [[10, 4], [20, 4]]) bH(x, y, D4[1]);
    }
    dH(10, 16, 'rug', { w: 3, h: 3, color: 'blue' }); dH(18, 16, 'rug', { w: 3, h: 3, color: 'blue' });
    // таблички над проходами
    dH(-1, (HH - 1) / 2 - 2, 'sign', { text: SA.T('Кузница'), arrow: '◀', info: 'forge' });
    dH(HW, (HH - 1) / 2 - 2, 'sign', { text: SA.T('Лавка'), arrow: '▶', info: 'shop' });
    if (!opts || opts.town !== false) dH((HW - 1) / 2 + 3, HH - 1, 'sign', { text: SA.T('Город'), arrow: '▼', info: 'town' });   // пока город закрыт новичку — указателя нет
    // --- кузница: прилавок-наковальня, горн, стойки с оружием ---
    for (let x = 3; x <= 11; x++) bS(x, 4, 'counter', { first: x === 3, last: x === 11 });
    bS(1, 0, 'forgedeco'); bS(2, 0, 'forgedeco_part'); bS(3, 0, 'forgedeco_part');
    bS(12, 0, 'rack'); bS(13, 0, 'rack');
    for (const [x, y] of [[2, 9], [12, 9]]) bS(x, y, 'anvil');
    for (const [x, y] of [[0, 12], [14, 12]]) bS(x, y, 'brazier');
    for (const x of [5, 9]) dS(x, -1, 'torch', { wall: true });
    dS(5, 7, 'rug', { w: 5, h: 4, color: 'red' });
    // --- лавка: два прилавка, полки, бочки ---
    for (let x = 0; x <= 5; x++) bR(x, 4, 'counter', { first: x === 0, last: x === 5 });
    for (let x = 9; x <= 14; x++) bR(x, 4, 'counter', { first: x === 9, last: x === 14 });
    for (const x of [1, 2, 4, 10, 12, 13]) bR(x, 0, 'shelf');
    for (const [x, y] of [[0, 12], [14, 12], [14, 8]]) bR(x, y, 'barrel');
    bR(0, 8, 'crate');
    for (const x of [7]) dR(x, -1, 'banner', { wall: true });
    for (const x of [3, 11]) dR(x, -1, 'torch', { wall: true });
    dR(5, 7, 'rug', { w: 5, h: 4, color: 'blue' });
    // --- оранжерея: шесть грядок, растения по углам, фонари ---
    const PG = at(XG, YG), bG = block(XG, YG), dG = deco(XG, YG);
    const plots = [[3, 3], [7, 3], [11, 3], [3, 7], [7, 7], [11, 7]].map(([x, y], i) => { bG(x, y, 'gardenbed', { station: true, plot: i }); return PG(x, y); });
    for (const [x, y] of [[0, 0], [14, 0], [0, 9], [14, 9]]) bG(x, y, 'plant');
    for (const x of [4, 10]) dG(x, -1, 'torch', { wall: true });
    dG(5, 4, 'rug', { w: 5, h: 2, color: 'blue' });
    dS((SW - 1) / 2 + 2, SH - 1, 'sign', { text: SA.T('Сад'), arrow: '▼', info: 'garden' });
    // --- конюшня: конюх у коновязи, сено, поилка, загородки; выбранный маунт стоит во дворе ---
    const PT = at(XR, YG), bT = block(XR, YG), dT = deco(XR, YG);
    bT(3, 1, 'stablepost', { station: true });
    for (const [x, y] of [[0, 0], [1, 0], [13, 0], [14, 0], [0, 9], [14, 9]]) bT(x, y, 'hay');
    bT(11, 1, 'trough');
    for (const x of [0, 1, 2, 3, 11, 12, 13, 14]) bT(x, 6, 'fence', { first: x === 0 || x === 11, last: x === 3 || x === 14 });
    for (const x of [4, 10]) dT(x, -1, 'torch', { wall: true });
    dT(5, 3, 'rug', { w: 5, h: 5, color: 'red' });
    dR((SW - 1) / 2 + 2, SH - 1, 'sign', { text: SA.T('Конюшня'), arrow: '▼', info: 'stable' });
    // --- обжитое лобби: мебель, автоматы, растения, зверьки (нарисованные предметы assets/decor/lobby) ---
    // [x, y, предмет, вид]: вид ≥ 1 — непроходимый, столько клеток в ширину (по центру); 0 — проходимый; -1 — на стене (y = -1)
    const furnish = (X0, Y0, list) => {
      for (const [x, y, type, k] of list) {
        if (k === 0) m.deco.push({ type, tx: X0 + x, ty: Y0 + y, soft: true });
        else if (k < 0) m.deco.push({ type, tx: X0 + x, ty: Y0 + y, wall: true });
        else { for (let i = -(k - 1) / 2; i <= (k - 1) / 2; i++) tset(m, X0 + x + i, Y0 + y, BLOCK); m.deco.push({ type, tx: X0 + x, ty: Y0 + y, block: true }); }
      }
    };
    furnish(XH, YH, [[3, 0, 'clock', 1], [4, 0, 'bookcase', 1], [8, 0, 'piano', 1], [22, 0, 'arcade', 1], [26, 0, 'jukebox', 1], [27, 0, 'drinkvend', 1], [3, 3, 'sofa', 3], [3, 5, 'teatable', 0], [6, 4, 'armchair', 1], [1, 2, 'floorlamp', 1], [8, 4, 'globe', 1], [27, 3, 'aquarium', 3], [23, 2, 'fridge', 1], [22, 4, 'cooler', 1], [29, 2, 'telescope', 1], [21, 7, 'dummy', 1], [2, 19, 'cafetable', 1], [1, 17, 'monstera', 1], [7, 19, 'catbed', 0], [5, 19, 'maptable', 1], [28, 19, 'trophycase', 1], [22, 19, 'shipmodel', 1], [25, 19, 'radio', 1], [29, 17, 'armchair', 1], [9, 7, 'slime', 0], [24, 6, 'robot', 0], [4, -1, 'skywindow', -1], [10, -1, 'painting', -1], [13, -1, 'wallclock', -1], [17, -1, 'poster', -1], [20, -1, 'worldmap', -1], [26, -1, 'skywindow', -1]]);
    furnish(XS, YS, [[0, 6, 'grindstone', 1], [0, 9, 'quench', 1], [14, 10, 'armorstand', 1], [4, 0, 'bellows', 1], [10, 0, 'coalpile', 1], [3, 12, 'cratestack', 1], [11, 12, 'swordbarrel', 1], [7, -1, 'toolrack', -1], [12, -1, 'swordshield', -1]]);
    furnish(XR, YS, [[7, 0, 'potionshelf', 1], [0, 10, 'sacks', 1], [14, 10, 'goldchest', 1], [3, 12, 'cart', 1], [11, 12, 'cratestack', 1], [5, -1, 'wallshelf', -1], [9, -1, 'dragonhead', -1]]);
    furnish(XG, YG, [[0, 4, 'beehive', 1], [14, 5, 'wheelbarrow', 1], [5, 9, 'bench', 1], [9, 9, 'flowerpots', 1], [1, 5, 'wateringcan', 0], [12, 9, 'sleepcat', 0], [13, 2, 'scarecrow', 1], [2, -1, 'herbs', -1]]);
    furnish(XR, YG, [[2, 0, 'saddlerack', 1], [12, 0, 'saddlerack', 1], [12, 2, 'bucket', 0], [2, 8, 'sheep', 0], [12, 8, 'sheep', 0], [2, -1, 'horseshoes', -1], [12, -1, 'horseshoes', -1]]);
    buildWalls(m);
    const out = toNav(m, 'proc_lobby', [], null);
    out.start = P(15, 18);
    out.points = {
      spawn: P(15, 18), crystal: P(15, 3), altar: P(11, 17), quest: P(11, 9), board: P(19, 17),
      smith: PS(7, 2), merchant: PR(3, 2), grocer: PR(11, 2),
      townDoor: P(15, HH + CORR - 1), fromTown: P(15, HH + 1), luck: P(19, 12), stable: PT(3, 1), mountYard: PT(7, 4),
    };
    if (season) out.points.fest = P(11, 12);
    out.plots = plots;   // грядки сада (точки — отдельно: NavGrid хранит в points только пары координат)
    out.heroSpots = heroSpots;
    out.proc.kind = 'lobby';
    return out;
  }

  // ---------- город ----------
  // Город «Небесная арка» клетками (как лобби): трава, мощёные улицы, площадь с фонтаном и кристаллом, собор на севере,
  // дома с дворами, пруд. Проходимость — по клеткам: дома, деревья, фонари и вода непроходимы, всё остальное — свободно.
  // Точки (мировые px): spawn — у южных ворот, crystal, church (двери собора), storage, smith (питомник), quest (стилист).
  function town() {
    const W = 50, H = 38, X0 = PAD, Y0 = PAD;
    const m = makeGrid(W + PAD * 2, H + PAD * 2);
    m.ground = new Uint8Array(m.tw * m.th);
    fill(m, X0, Y0, X0 + W - 1, Y0 + H - 1, FLOOR);
    const gset = (rx, ry, v) => { const x = X0 + rx, y = Y0 + ry; if (x >= 0 && y >= 0 && x < m.tw && y < m.th) m.ground[y * m.tw + x] = v; };
    const gfill = (x0, y0, x1, y1, v) => { for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) gset(x, y, v); };
    const free = (rx, ry) => tget(m, X0 + rx, Y0 + ry) === FLOOR;
    const block = (rx, ry, type, extra) => { tset(m, X0 + rx, Y0 + ry, BLOCK); m.deco.push(Object.assign({ type, tx: X0 + rx, ty: Y0 + ry, block: true }, extra || {})); };
    const deco = (rx, ry, type, extra) => m.deco.push(Object.assign({ type, tx: X0 + rx, ty: Y0 + ry }, extra || {}));
    // постройка: прямоугольник клеток непроходим, рисунок — у середины нижнего ряда
    const building = (cx, by, w, h, type, extra) => { fill(m, X0 + cx - (w - 1) / 2, Y0 + by - h + 1, X0 + cx + (w - 1) / 2, Y0 + by, BLOCK); m.deco.push(Object.assign({ type, tx: X0 + cx, ty: Y0 + by, block: true }, extra || {})); };
    // улицы
    gfill(23, 8, 25, H - 1, 11);          // главная улица: от собора к южным воротам
    gfill(2, 19, W - 3, 20, 11);          // поперечная улица
    gfill(2, 9, W - 3, 10, 12);           // верхняя дорога вдоль домов
    gfill(2, 29, W - 3, 30, 12);          // нижняя дорога
    gfill(17, 14, 31, 24, 11);            // площадь
    for (const [x0, x1] of [[6, 8], [40, 42]]) gfill(x0, 15, x1, 18, 12);   // дворы склада и питомника — к улице
    // клумбы по углам площади
    for (const [x, y] of [[17, 14], [30, 14], [17, 23], [30, 23]]) gfill(x, y, x + 1, y + 1, 13);
    // собор, фонтан
    building(24, 7, 9, 4, 'church');
    building(24, 18, 3, 2, 'fountain');
    // дома: верхний ряд, склад и питомник, нижние кварталы
    building(7, 7, 5, 2, 'house', { color: 'red' }); building(15, 7, 5, 2, 'house', { color: 'blue' });
    building(33, 7, 5, 2, 'house', { color: 'green' }); building(41, 7, 5, 2, 'house', { color: 'red' });
    building(7, 14, 5, 2, 'house', { color: 'blue' }); building(41, 14, 5, 2, 'house', { color: 'green' });
    building(9, 27, 5, 2, 'house', { color: 'red' }); building(17, 34, 5, 2, 'house', { color: 'green' });
    building(39, 27, 5, 2, 'house', { color: 'blue' }); building(32, 34, 5, 2, 'bakery');   // пекарня у южных ворот
    // склад: ящики и бочки во дворе; питомник: сено, корыто, овечки
    block(4, 16, 'cratestack'); block(4, 17, 'barrel'); block(10, 16, 'sacks');
    block(44, 16, 'hay'); block(45, 18, 'trough'); deco(38, 17, 'sheep'); deco(46, 17, 'sleepcat');
    // пруд на юго-востоке
    for (let y = 32; y <= 35; y++) for (let x = 43; x <= 48; x++) if ((x - 45.5) * (x - 45.5) / 9 + (y - 33.5) * (y - 33.5) / 4 <= 1.05) { tset(m, X0 + x, Y0 + y, BLOCK); gset(x, y, 3); }
    deco(42, 34, 'reeds'); deco(47, 31, 'reeds'); deco(42, 32, 'flowerpots');
    block(12, 31, 'well');
    // фонари вдоль главной улицы и у площади
    for (const y of [11, 26, 32]) { block(22, y, 'lamppost'); block(26, y, 'lamppost'); }
    for (const [x, y] of [[16, 14], [32, 14], [16, 24], [32, 24]]) block(x, y, 'stonelantern');
    // скамейки у фонтана
    deco(20, 16, 'bench'); deco(28, 16, 'bench');
    // деревья и кусты по краям и между домами
    const trees = [[1, 1], [1, 5], [1, 12], [1, 23], [1, 27], [1, 34], [48, 1], [48, 5], [48, 12], [48, 23], [48, 27], [3, 36], [11, 1], [19, 1], [29, 1], [37, 1], [12, 12], [20, 12], [28, 12], [36, 12],
      [13, 23], [35, 23], [5, 32], [24, 1], [44, 25], [27, 36], [21, 36], [45, 36]];
    trees.forEach(([x, y], i) => { if (free(x, y) && !m.ground[(Y0 + y) * m.tw + X0 + x]) block(x, y, i % 3 === 0 ? 'moontree' : 'sakura'); });
    const bushes = [[3, 3], [10, 3], [18, 3], [30, 3], [38, 3], [46, 3], [3, 21], [46, 21], [14, 16], [34, 16], [21, 27], [27, 27], [3, 28], [46, 29], [15, 37], [35, 37]];
    for (const [x, y] of bushes) if (free(x, y)) deco(x, y, 'bush');
    deco(35, 31, 'flowerpots'); deco(14, 25, 'beehive'); deco(30, 31, 'wheelbarrow'); deco(6, 23, 'scarecrow');
    // заполнение (нарисованный набор города): ларьки на площади, статуи у собора, фонари вдоль дорог, двор с бельём и огородом,
    // повозка у дороги, скворечники, розовые арки. [x, y, предмет, ширина в клетках] — все непроходимы, улицы и площадь свободны
    for (const [x, y, type, w] of [[20, 23, 'mstall', 3], [28, 23, 'fruitstall', 3], [31, 22, 'applecrates', 1], [21, 15, 'flowercart', 1], [19, 8, 'catstatue', 1], [29, 8, 'catstatue', 1], [29, 11, 'townboard', 1], [11, 8, 'mailbox', 1], [22, 28, 'signpost', 1], [12, 11, 'streetlamp', 1], [36, 11, 'streetlamp', 1], [12, 28, 'streetlamp', 1], [36, 28, 'streetlamp', 1], [5, 8, 'flowerbarrel', 1], [43, 8, 'flowerbarrel', 1], [9, 24, 'laundry', 3], [5, 25, 'pumpkins', 1], [43, 22, 'vegbed', 1], [33, 31, 'wagon', 1], [45, 11, 'stump', 1], [47, 15, 'logpile', 1], [18, 12, 'birdhouse', 1], [30, 12, 'birdhouse', 1], [36, 25, 'rosearch', 1], [12, 21, 'rosearch', 1]]) {
      if (!free(x, y)) continue;
      for (let i = -((w - 1) >> 1); i <= (w - 1) >> 1; i++) tset(m, X0 + x + i, Y0 + y, BLOCK);
      m.deco.push({ type, tx: X0 + x, ty: Y0 + y, block: true });
    }
    const out = toNav(m, 'proc_town', [], null);
    const P = (rx, ry) => [(X0 + rx + 0.5) * T, (Y0 + ry + 0.5) * T];
    out.points = {
      spawn: P(24, 33), crystal: P(24, 22), church: P(24, 8), storage: P(7, 17), smith: P(38, 16), quest: P(12, 24),
    };
    out.proc.kind = 'town';
    out.proc.themeKey = 'town';
    out.proc.ground = m.ground;
    return out;
  }

  return { dungeon, lobby, town, layout, themeOf, T, CELL, VOID, FLOOR, WALL, BLOCK, G_LAVA, G_THORN, G_WATER, G_PLANK, G_ICE, G_POISON, G_CONV };
})();
