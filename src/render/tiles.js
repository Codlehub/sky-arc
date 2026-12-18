// Пиксельная отрисовка процедурных карт: пол, стены с лицевой гранью, декор. Всё рисуется кодом,
// без внешних картинок: один тайл = 16 px холста = 32 мировых px (пиксель арта = 2 мировых px).
// Статичная часть (пол, стены, ковры) собирается один раз в холст; препятствия, факелы и станции —
// отдельные спрайты, которые рендер сортирует по Y вместе с существами.
SA.Tiles = (function () {
  const U = SA.U;
  const TP = 16;   // пикселей холста на тайл

  // Палитры этажей: пол (3 оттенка + шов), стена (лицо, кирпич, верх), пустота, акцент декора.
  const THEMES = {
    1: { name: 'sakura', floor: ['#d8c2b6', '#cfb6aa', '#e2cfc4'], seam: '#b49a8f', face: ['#6e6077', '#5d5066', '#4b4054'], top: '#2a2131', rim: '#8d7b98', void: '#121a24', voidDot: '#1b2a36', accent: '#ff9ccc', grass: '#7fae6a', detail: '#f4a9c8', torch: '#ffb36b' },
    2: { name: 'moon', floor: ['#3e5966', '#38515d', '#446170'], seam: '#2b414c', face: ['#3b4762', '#323d55', '#283147'], top: '#141a28', rim: '#56658a', void: '#070b16', voidDot: '#0f1830', accent: '#9fd8ff', grass: '#4f8a6e', detail: '#bfe3ff', torch: '#8fd0ff' },
    3: { name: 'storm', floor: ['#5f7088', '#56667d', '#687a93'], seam: '#46546a', face: ['#47566c', '#3d4a5e', '#333e50'], top: '#18202d', rim: '#6c7d98', void: '#08131f', voidDot: '#0f2236', accent: '#ffe14a', grass: '#5d8f8a', detail: '#a9c9e8', torch: '#fff09a' },
    4: { name: 'ash', floor: ['#4a3c3a', '#433533', '#524341'], seam: '#332726', face: ['#5c3b31', '#4f322a', '#3f2822'], top: '#1c1212', rim: '#7a4e40', void: '#1a0805', voidDot: '#3a1208', accent: '#ff7a2f', grass: '#6b5a3a', detail: '#ff8a3b', torch: '#ff8a3b' },
    5: { name: 'astral', floor: ['#5a4a88', '#52437e', '#634f94'], seam: '#3f3368', face: ['#40356f', '#372d61', '#2d2552'], top: '#140f2c', rim: '#6c5bb0', void: '#06041a', voidDot: '#1a1450', accent: '#d9b8ff', grass: '#6a5aa8', detail: '#fff3b0', torch: '#d9b8ff' },
    town: { name: 'town', floor: ['#6fa84e', '#67a048', '#79b457'], seam: '#5d8f40', face: ['#3f7a3a', '#356a31', '#2b5828'], top: '#1f4a1f', rim: '#62a656', void: '#8cc8f0', voidDot: '#eef8ff', accent: '#ffd76a', grass: '#4f8a3a', detail: '#ffe27a', torch: '#ffb36b' },
    lobby: { name: 'lobby', floor: ['#8a5a36', '#7f522f', '#93623c'], seam: '#5e3a20', face: ['#7c6a58', '#6d5c4b', '#5d4e40'], top: '#241a14', rim: '#9a8672', void: '#0d0a09', voidDot: '#1a1410', accent: '#ffcf6a', grass: '#6f9a55', detail: '#c99a5a', torch: '#ffb35a' },
  };
  function theme(key) { return THEMES[key] || THEMES[1]; }

  // Нарисованная плитка пола по этажам (assets/tiles, генерация Higgsfield): лист 4×4 картинок 32×32,
  // одна картинка закрывает блок 2×2 тайла. Нет картинки (не загрузилась, тесты) — пол рисуется кодом, как раньше.
  // rare — номера узорных картинок (розетки, руны, решётки, ковёр): они встречаются редко, остальные — вперемешку.
  const TILESET = {
    1: { src: 'assets/tiles/f1_floor.png', rare: [8, 9] },
    2: { src: 'assets/tiles/f2_floor.png', rare: [6, 9] },
    3: { src: 'assets/tiles/f3_floor.png', rare: [5, 6, 10, 13] },
    4: { src: 'assets/tiles/f4_floor.png', rare: [4, 9, 11] },
    5: { src: 'assets/tiles/f5_floor.png', rare: [5, 8, 10, 11] },
    lobby: { src: 'assets/tiles/hub_floor.png', rare: [9, 10] },
    // город: 0–7 трава (пол), 8–11 мостовая (дорожки, код 11), 12–15 земля (дорога, код 12)
    town: { src: 'assets/tiles/town_floor.png', rare: [], common: [0, 1, 2, 3, 4, 5, 6, 7], path: [8, 9, 10, 11], dirt: [12, 13, 14, 15] },
  };
  // Нарисованный декор (assets/decor, генерация Higgsfield; нарезка — tools/cut_decor.py): у этажа свой набор, остальное — общий.
  // Картинка рисуется в прямоугольник прежнего спрайта кода (опора, свет, размер те же); не загрузилась — спрайт кода.
  const DECOR_ART = {
    1: 'pillar stonelantern sakura bush bamboo sapling shrine lantern rock scroll vines',
    2: 'pillar ruin moontree lamppost mushtall rootsbig owlstatue reeds brokenpillar grave moonsign vines',
    3: 'pillar anchor net ropecoil rod cannon rock reeds lifebuoy barrel crate',
    4: 'pillar brokenpillar brazier bonepile candles cauldron skullpile weaponrack chainwall warbanner anvil banner',
    5: 'pillar brokenpillar starstone crystal shardlet floatrock statue orrery wallrune candles mirror window',
    common: 'crate barrel xbarrel pot vase plant torch torii skull crown eclipse',
    town: 'house_red house_blue house_green bakery well fountain mstall flowercart signpost mailbox townboard streetlamp laundry applecrates flowerbarrel wagon stump logpile birdhouse fruitstall catstatue rosearch pumpkins vegbed church',
    lobby: 'pedestal counter shelf rack banner hay trough sofa armchair teatable cafetable bookcase clock floorlamp monstera catbed globe telescope piano arcade jukebox aquarium drinkvend fridge cooler dummy trophycase shipmodel maptable noticeboard radio grindstone armorstand swordbarrel coalpile quench bellows cratestack sacks potionshelf scales goldchest cart wateringcan wheelbarrow beehive bench flowerpots scarecrow saddlerack bucket slime robot sheep sleepcat painting wallclock skywindow poster dragonhead swordshield wallshelf toolrack horseshoes herbs worldmap arrowsign',
  };
  // предметы лобби без спрайта кода: размер в пикселях спрайта (как у спрайтов кода — 2 мировых px на пиксель)
  const ART_SIZE = { sofa: [40, 24], armchair: [18, 20], teatable: [22, 14], cafetable: [26, 20], bookcase: [22, 34], clock: [14, 34], floorlamp: [12, 30], monstera: [22, 30], catbed: [20, 14], globe: [14, 22], telescope: [18, 24], piano: [30, 28], arcade: [18, 30], jukebox: [18, 28], aquarium: [40, 28], drinkvend: [20, 32], fridge: [16, 28], cooler: [12, 24], dummy: [16, 26], trophycase: [24, 30], shipmodel: [26, 22], maptable: [26, 20], noticeboard: [24, 26], radio: [14, 18], grindstone: [22, 20], armorstand: [16, 28], swordbarrel: [16, 22], coalpile: [20, 12], quench: [18, 18], bellows: [22, 18], cratestack: [22, 24], sacks: [22, 18], potionshelf: [22, 20], scales: [16, 20], goldchest: [22, 18], cart: [26, 20], wateringcan: [12, 10], wheelbarrow: [22, 14], beehive: [14, 18], bench: [26, 16], flowerpots: [20, 16], scarecrow: [18, 30], saddlerack: [18, 18], bucket: [12, 12], slime: [12, 10], robot: [12, 14], sheep: [18, 14], sleepcat: [14, 9], painting: [22, 16], wallclock: [14, 14], skywindow: [16, 20], poster: [16, 22], dragonhead: [20, 20], swordshield: [20, 18], wallshelf: [22, 14], toolrack: [22, 14], horseshoes: [18, 10], herbs: [16, 18], worldmap: [24, 18], arrowsign: [18, 10], house_red: [80, 76], house_blue: [80, 76], house_green: [80, 76], bakery: [80, 76], mstall: [40, 36], flowercart: [30, 24], signpost: [18, 30], mailbox: [12, 24], townboard: [24, 26], streetlamp: [12, 40], laundry: [40, 28], applecrates: [20, 20], flowerbarrel: [16, 20], wagon: [34, 24], stump: [18, 16], logpile: [22, 14], birdhouse: [12, 32], fruitstall: [40, 36], catstatue: [18, 28], rosearch: [26, 36], pumpkins: [26, 16], vegbed: [30, 18] };
  for (const k in DECOR_ART) DECOR_ART[k] = DECOR_ART[k].split(' ');
  const DECOR_SRC = [];
  const artDir = (k) => (k === 'common' || k === 'lobby' || k === 'town' ? k : 'f' + k);
  for (const k in DECOR_ART) for (const t of DECOR_ART[k]) DECOR_SRC.push('assets/decor/' + artDir(k) + '/' + t + '.png');
  function decorArt(type, key) {
    if (DECOR_ART[key] && DECOR_ART[key].includes(type)) return 'assets/decor/' + artDir(String(key)) + '/' + type + '.png';
    // улица (город, земли «Пути героя»): деревья и камни — из сада сакуры и лунных руин, скамьи и клумбы — из лобби
    if (OUTDOOR[key]) for (const k of [1, 'lobby', 2]) if (DECOR_ART[k].includes(type)) return 'assets/decor/' + artDir(String(k)) + '/' + type + '.png';
    return DECOR_ART.common.includes(type) ? 'assets/decor/common/' + type + '.png' : null;
  }
  // Нарисованные предметы мира (assets/objects, генерация Higgsfield; нарезка — tools/cut_icons24.py): высота в мировых
  // единицах, ширина — по картинке, опора — середина низа. Картинки нет — рисуется прежний спрайт кода.
  const OBJ_H = { chest_1: 29, chest_2: 29, chest_3: 29, chest_4: 29, chest_5: 29, chest_rare: 31, chest_1o: 35, chest_2o: 35, chest_3o: 35, chest_4o: 35, chest_5o: 35, chest_rareo: 37,
    forge: 92, vending: 80, godstatue: 84, seal: 58, stall: 72, ev_fortune: 58, ev_alchemist: 60, ev_slots: 66, ev_traveler: 54, ev_camp: 74, altar: 72, crystal: 84, gate: 98,
    stablepost: 62, stablepen: 60, fest_autumn: 78, fest_winter: 78, fest_spring: 78, fest_summer: 78, bed: 34, bed_locked: 34, bed_sprout: 34, bed_grow: 34, bed_ripe: 34, portal: 50, portal_gold: 50, coin: 10,
    mount_disc: 9, mount_pumpkin: 39, mount_sled: 35, mount_cloud: 23, mount_carpet: 18 };
  const OBJ_SRC = Object.keys(OBJ_H).map((k) => 'assets/objects/' + k + '.webp');
  function objArt(id) {
    if (!OBJ_H[id]) return null;
    const img = SA.Assets && SA.Assets.get && SA.Assets.get('assets/objects/' + id + '.webp');
    return img ? { img, h: OBJ_H[id], w: OBJ_H[id] * (img.naturalWidth || img.width) / (img.naturalHeight || img.height) } : null;
  }
  // Предмет с опорой (x, y) — середина низа; вернёт высоту или 0, если картинки нет.
  function drawObj(g, id, x, y) {
    const o = objArt(id);
    if (!o) return 0;
    const sm = g.imageSmoothingEnabled;
    g.imageSmoothingEnabled = true;
    g.drawImage(o.img, x - o.w / 2, y - o.h, o.w, o.h);
    g.imageSmoothingEnabled = sm;
    return o.h;
  }
  for (const k in TILESET) if (!TILESET[k].common) TILESET[k].common = Array.from({ length: 16 }, (_, i) => i).filter((i) => !TILESET[k].rare.includes(i));
  function floorFromSet(g, x, y, img, ts) {
    const bx = x >> 1, by = y >> 1, r = hash(bx, by, 31);
    const idx = r < 0.04 && ts.rare.length ? ts.rare[Math.floor(hash(bx, by, 33) * ts.rare.length)] : ts.common[Math.floor(hash(bx, by, 32) * ts.common.length)];
    g.drawImage(img, (idx % 4) * 32 + (x & 1) * 16, Math.floor(idx / 4) * 32 + (y & 1) * 16, 16, 16, x * TP, y * TP, TP, TP);
  }

  // Детерминированный «шум» по координатам тайла.
  const hash = (x, y, s) => { let h = (x * 374761393 + y * 668265263 + (s || 0) * 2246822519) | 0; h = Math.imul(h ^ (h >>> 13), 1274126177); return ((h ^ (h >>> 16)) >>> 0) / 4294967296; };

  // ---------- статичный холст карты ----------
  function build(nav, themeKey) {
    const P = nav.proc, th = theme(themeKey), G = SA.ProcGen;
    const c = document.createElement('canvas');
    c.width = P.tw * TP; c.height = P.th * TP;
    const g = c.getContext('2d');
    g.imageSmoothingEnabled = false;
    const at = (x, y) => (x < 0 || y < 0 || x >= P.tw || y >= P.th ? G.VOID : P.tiles[y * P.tw + x]);
    const isFloor = (x, y) => { const v = at(x, y); return v === G.FLOOR || v === G.BLOCK; };
    // пустота
    g.fillStyle = th.void; g.fillRect(0, 0, c.width, c.height);
    for (let y = 0; y < P.th; y++) for (let x = 0; x < P.tw; x++) if (at(x, y) === G.VOID && hash(x, y, 9) < 0.18) {
      g.fillStyle = th.voidDot; g.fillRect(x * TP + Math.floor(hash(x, y, 1) * 14), y * TP + Math.floor(hash(x, y, 2) * 14), 2, 2);
    }
    // пол
    for (let y = 0; y < P.th; y++) for (let x = 0; x < P.tw; x++) if (isFloor(x, y)) floorTile(g, x, y, th, themeKey);
    // ковры и возвышения (лобби) — поверх пола, под стенами
    for (const d of P.deco) if (d.type === 'rug') rug(g, d, th); else if (d.type === 'dais') dais(g, d, th);
    // стихийные поверхности: лава, шипы, вода, доски мостов
    if (P.ground) for (let y = 0; y < P.th; y++) for (let x = 0; x < P.tw; x++) {
      const v = P.ground[y * P.tw + x];
      if (v) groundTile(g, x, y, v, (dx, dy) => { const xx = x + dx, yy = y + dy; return xx >= 0 && yy >= 0 && xx < P.tw && yy < P.th ? P.ground[yy * P.tw + xx] : 0; }, themeKey);
    }
    // узор пола по биому в каждой комнате
    if (themeKey !== 'lobby' && !OUTDOOR[themeKey]) for (const r of nav.rooms || []) roomPattern(g, nav, r, themeKey, th, at, G);
    // наземные детали (лепестки, руны, грибы…)
    for (const d of P.deco) if (d.flat && DECALS[d.type]) DECALS[d.type](g, d.tx * TP, d.ty * TP, d.seed || 0, th);
    // тень от стены на пол
    g.fillStyle = 'rgba(0,0,0,0.28)';
    for (let y = 0; y < P.th; y++) for (let x = 0; x < P.tw; x++) {
      if (!isFloor(x, y)) continue;
      if (at(x, y - 1) === G.WALL) g.fillRect(x * TP, y * TP, TP, 4);
      if (at(x - 1, y) === G.WALL) g.fillRect(x * TP, y * TP, 2, TP);
      if (at(x + 1, y) === G.WALL) g.fillRect(x * TP + TP - 1, y * TP, 1, TP);
    }
    // стены
    for (let y = 0; y < P.th; y++) for (let x = 0; x < P.tw; x++) {
      if (at(x, y) !== G.WALL) continue;
      if (isFloor(x, y + 1)) wallFace(g, x, y, th);
      else wallTop(g, x, y, th, (dx, dy) => at(x + dx, y + dy) === G.WALL);
    }
    return c;
  }

  // Улица (город, земли «Пути героя»): трава кодом — пятна оттенков, травинки, цветы.
  const OUTDOOR = { town: true };
  function grassTile(g, x, y, th) {
    const px = x * TP, py = y * TP, r = hash(x, y, 3), b = hash(x >> 1, y >> 1, 4);
    g.fillStyle = th.floor[b < 0.3 ? 1 : b > 0.85 ? 2 : 0]; g.fillRect(px, py, TP, TP);
    g.fillStyle = 'rgba(0,0,0,0.06)'; if (r < 0.5) g.fillRect(px + Math.floor(hash(x, y, 5) * 10), py + Math.floor(hash(x, y, 6) * 10), 6, 4);
    g.fillStyle = th.grass;
    for (let i = 0; i < 3; i++) { const sx = px + 1 + Math.floor(hash(x, y, 30 + i) * 13), sy = py + 2 + Math.floor(hash(x, y, 40 + i) * 11); g.fillRect(sx, sy, 1, 3); g.fillRect(sx + 1, sy + 1, 1, 2); }
    g.fillStyle = 'rgba(255,255,255,0.10)'; g.fillRect(px + Math.floor(hash(x, y, 7) * 14), py + Math.floor(hash(x, y, 8) * 14), 2, 1);
    const f = hash(x, y, 9);
    if (f < 0.05) { g.fillStyle = ['#ffe27a', '#ffffff', '#ff9ccc', '#b6a8ff'][Math.floor(hash(x, y, 10) * 4)]; const sx = px + 3 + Math.floor(hash(x, y, 11) * 9), sy = py + 3 + Math.floor(hash(x, y, 12) * 9); g.fillRect(sx, sy, 2, 2); g.fillStyle = '#3f7a2e'; g.fillRect(sx, sy + 2, 1, 2); }
  }
  function floorTile(g, x, y, th, key) {
    const ts = TILESET[key], set = ts && SA.Assets && SA.Assets.get && SA.Assets.get(ts.src);
    if (set) { floorFromSet(g, x, y, set, ts); return; }
    if (OUTDOOR[key]) { grassTile(g, x, y, th); return; }   // картинка травы не загрузилась — трава кодом
    const px = x * TP, py = y * TP, r = hash(x, y, 3);
    // плитка 2×2 тайла с лёгким шахматным оттенком
    const big = ((x >> 1) + (y >> 1)) & 1;
    g.fillStyle = th.floor[big ? 1 : r < 0.12 ? 2 : 0];
    g.fillRect(px, py, TP, TP);
    g.fillStyle = th.seam;
    if ((x & 1) === 0) g.fillRect(px, py, 1, TP);
    if ((y & 1) === 0) g.fillRect(px, py, TP, 1);
    // блик на краю плитки
    g.fillStyle = 'rgba(255,255,255,0.07)';
    if ((x & 1) === 0) g.fillRect(px + 1, py, 1, TP);
    if ((y & 1) === 0) g.fillRect(px, py + 1, TP, 1);
    // детали: трещины, камешки, травинки, лепестки
    const d = hash(x, y, 5);
    if (key === 'lobby') {
      // доски
      g.fillStyle = 'rgba(0,0,0,0.18)';
      g.fillRect(px, py + 7, TP, 1);
      if (hash(x, y, 6) < 0.5) g.fillRect(px + Math.floor(hash(x, y, 7) * 14), py, 1, 7); else g.fillRect(px + Math.floor(hash(x, y, 8) * 14), py + 8, 1, 8);
      if (d < 0.08) { g.fillStyle = 'rgba(0,0,0,0.25)'; g.fillRect(px + 5, py + 3, 2, 1); }
      return;
    }
    if (d < 0.07) { // трещина
      g.fillStyle = 'rgba(0,0,0,0.22)';
      const sx = px + 3 + Math.floor(hash(x, y, 11) * 8), sy = py + 3 + Math.floor(hash(x, y, 12) * 8);
      g.fillRect(sx, sy, 3, 1); g.fillRect(sx + 2, sy + 1, 1, 2); g.fillRect(sx + 3, sy + 3, 2, 1);
    } else if (d < 0.14) { // камешки
      g.fillStyle = 'rgba(0,0,0,0.18)'; g.fillRect(px + 4 + Math.floor(hash(x, y, 13) * 8), py + 4 + Math.floor(hash(x, y, 14) * 8), 2, 2);
      g.fillStyle = 'rgba(255,255,255,0.12)'; g.fillRect(px + 9, py + 10, 1, 1);
    } else if (d < 0.2) { // трава / мох
      g.fillStyle = th.grass;
      const sx = px + 3 + Math.floor(hash(x, y, 15) * 9), sy = py + 6 + Math.floor(hash(x, y, 16) * 6);
      g.fillRect(sx, sy, 1, 3); g.fillRect(sx + 2, sy - 1, 1, 4); g.fillRect(sx + 4, sy + 1, 1, 2);
    } else if (d < 0.24) { // цветок/лепесток/искра — акцент этажа
      g.fillStyle = th.detail;
      const sx = px + 4 + Math.floor(hash(x, y, 17) * 8), sy = py + 4 + Math.floor(hash(x, y, 18) * 8);
      g.fillRect(sx, sy, 2, 1); g.fillRect(sx, sy + 1, 1, 1);
    }
    if (key === 4 && hash(x, y, 19) < 0.05) { // тлеющие трещины пепельной цитадели
      g.fillStyle = '#ff6a2a'; const sx = px + 2 + Math.floor(hash(x, y, 20) * 10); g.fillRect(sx, py + 8, 4, 1); g.fillRect(sx + 3, py + 9, 1, 2);
    }
    if (key === 5 && hash(x, y, 21) < 0.06) { g.fillStyle = '#fff3b0'; g.fillRect(px + 7, py + 7, 1, 1); g.fillRect(px + 6, py + 8, 3, 0.6); }
    if (key === 3 && hash(x, y, 22) < 0.04) { g.fillStyle = 'rgba(160,200,255,0.25)'; g.fillRect(px + 2, py + 9, 9, 3); }
  }

  // Лицевая грань стены: кирпичная кладка с верхней кромкой.
  function wallFace(g, x, y, th) {
    const px = x * TP, py = y * TP;
    g.fillStyle = th.face[0]; g.fillRect(px, py, TP, TP);
    g.fillStyle = th.face[2];
    for (let row = 0; row < 4; row++) {
      const by = py + 3 + row * 4;
      g.fillRect(px, by, TP, 1);
      const off = (row + x) & 1 ? 0 : 4;
      for (let bx = off; bx < TP; bx += 8) g.fillRect(px + bx, by - 3, 1, 3);
    }
    g.fillStyle = th.face[1];
    for (let row = 0; row < 4; row++) if (hash(x, y, row) < 0.35) g.fillRect(px + Math.floor(hash(x, y, row + 7) * 10), py + row * 4, 5, 3);
    // кромка сверху и тёмный низ
    g.fillStyle = th.rim; g.fillRect(px, py, TP, 2);
    g.fillStyle = 'rgba(0,0,0,0.35)'; g.fillRect(px, py + TP - 2, TP, 2);
  }
  // Верх стены: тёмная заливка с обводкой по краям, где стена кончается.
  function wallTop(g, x, y, th, isW) {
    const px = x * TP, py = y * TP;
    g.fillStyle = th.top; g.fillRect(px, py, TP, TP);
    g.fillStyle = th.rim;
    if (!isW(0, -1)) g.fillRect(px, py, TP, 2);
    if (!isW(-1, 0)) g.fillRect(px, py, 2, TP);
    if (!isW(1, 0)) g.fillRect(px + TP - 2, py, 2, TP);
    if (!isW(0, 1)) g.fillRect(px, py + TP - 2, TP, 2);
    if (hash(x, y, 30) < 0.15) { g.fillStyle = 'rgba(255,255,255,0.05)'; g.fillRect(px + 5, py + 5, 4, 3); }
  }

  // Поверхность тайла: 1 — лава, 2 — шипы, 3 — вода, 4 — доски. same(dx,dy) — сосед того же вида.
  function groundTile(g, x, y, v, nb, key) {
    const px = x * TP, py = y * TP, r = hash(x, y, 60);
    const edge = (col, w) => {
      g.fillStyle = col;
      if (nb(0, -1) !== v) g.fillRect(px, py, TP, w);
      if (nb(0, 1) !== v) g.fillRect(px, py + TP - w, TP, w);
      if (nb(-1, 0) !== v) g.fillRect(px, py, w, TP);
      if (nb(1, 0) !== v) g.fillRect(px + TP - w, py, w, TP);
    };
    // город: мостовая и дорога из нарисованного листа (картинки нет — кодом, ниже)
    const ts = TILESET[key], set = (v === 11 || v === 12) && ts && ts.path && SA.Assets && SA.Assets.get && SA.Assets.get(ts.src);
    if (set) { floorFromSet(g, x, y, set, { rare: [], common: v === 11 ? ts.path : ts.dirt }); edge(v === 11 ? 'rgba(60,90,40,0.35)' : 'rgba(70,100,45,0.45)', v === 11 ? 1 : 2); return; }
    if (v === 11) {   // мощёная дорожка: светлый камень, плитки разного размера
      g.fillStyle = '#cdbb98'; g.fillRect(px, py, TP, TP);
      const o = (y & 1) * 4;
      g.fillStyle = '#b7a37f'; g.fillRect(px, py + 7, TP, 1); g.fillRect(px, py + 15, TP, 1); g.fillRect(px + ((o + 6) & 15), py, 1, 7); g.fillRect(px + ((o + 12) & 15), py + 8, 1, 7);
      g.fillStyle = 'rgba(255,255,255,0.18)'; g.fillRect(px + ((o + 1) & 15), py + 1, 4, 1); g.fillRect(px + ((o + 8) & 15), py + 9, 3, 1);
      if (r < 0.15) { g.fillStyle = '#5f9a44'; g.fillRect(px + 2 + Math.floor(r * 60) % 12, py + 6, 2, 1); }
      edge('rgba(60,90,40,0.35)', 1);
      return;
    }
    if (v === 12) {   // утоптанная земля дороги
      g.fillStyle = '#b08a5a'; g.fillRect(px, py, TP, TP);
      g.fillStyle = '#9c7a4e'; g.fillRect(px + 2 + Math.floor(r * 9), py + 4, 3, 2); g.fillRect(px + 9, py + 10 + Math.floor(r * 3), 4, 2);
      g.fillStyle = 'rgba(255,255,255,0.12)'; g.fillRect(px + 5, py + 8, 2, 1);
      edge('rgba(70,100,45,0.45)', 2);
      return;
    }
    if (v === 13) {   // клумба: тёмная земля и цветы
      g.fillStyle = '#6a4a30'; g.fillRect(px, py, TP, TP);
      for (let i = 0; i < 4; i++) { const sx = px + 2 + Math.floor(hash(x, y, 80 + i) * 11), sy = py + 2 + Math.floor(hash(x, y, 85 + i) * 11); g.fillStyle = '#3f7a2e'; g.fillRect(sx, sy + 1, 2, 2); g.fillStyle = ['#ff6a8a', '#ffe27a', '#ffffff', '#9a7aff'][(x + y + i) & 3]; g.fillRect(sx, sy, 2, 2); }
      edge('#4a3020', 1);
      return;
    }
    if (v === 1) {
      g.fillStyle = '#c2310f'; g.fillRect(px, py, TP, TP);
      g.fillStyle = '#ff6a1a'; g.fillRect(px + 2, py + 3, 9, 3); g.fillRect(px + 6, py + 9, 8, 3);
      g.fillStyle = '#ffd23f'; g.fillRect(px + 4 + Math.floor(r * 6), py + 4, 3, 1); g.fillRect(px + 8, py + 10, 3, 1);
      edge('#3a1a10', 2); edge('#7a2a12', 3);
    } else if (v === 2) {
      g.fillStyle = 'rgba(40,60,30,0.85)'; g.fillRect(px, py, TP, TP);
      for (let i = 0; i < 5; i++) {
        const sx = px + Math.floor(hash(x, y, 61 + i) * 13), sy = py + Math.floor(hash(x, y, 71 + i) * 12);
        g.fillStyle = '#2e4a22'; g.fillRect(sx, sy, 3, 3);
        g.fillStyle = '#c86ad8'; g.fillRect(sx + 1, sy - 1, 1, 2);
      }
      g.fillStyle = '#5a7a3a'; g.fillRect(px + 3, py + 7, 10, 1); g.fillRect(px + 7, py + 3, 1, 9);
      edge('rgba(20,30,15,0.7)', 1);
    } else if (v === 3) {
      g.fillStyle = key === 4 ? '#2a1a14' : '#2f6a9a'; g.fillRect(px, py, TP, TP);
      g.fillStyle = '#4a8cc4'; g.fillRect(px + 2, py + 4 + Math.floor(r * 4), 6, 1); g.fillRect(px + 8, py + 10, 5, 1);
      g.fillStyle = 'rgba(255,255,255,0.35)'; g.fillRect(px + 3, py + 3, 2, 1);
      if (key === 1 && r < 0.3) { g.fillStyle = '#5a9a4a'; g.fillRect(px + 6, py + 6, 5, 3); g.fillStyle = '#ffb3d0'; g.fillRect(px + 8, py + 6, 2, 1); }
      edge('#1d4060', 1); edge('rgba(200,230,255,0.25)', 2);
    } else if (v === 5) {   // лёд: голубой, блики и трещины
      g.fillStyle = '#9fd4f0'; g.fillRect(px, py, TP, TP);
      g.fillStyle = '#c8ecff'; g.fillRect(px + 2, py + 2, 6, 1); g.fillRect(px + 9, py + 8, 4, 1);
      g.fillStyle = '#ffffff'; g.fillRect(px + 3 + Math.floor(r * 5), py + 5, 2, 1);
      g.fillStyle = '#6aa8cc'; g.fillRect(px + 5, py + 10, 1, 3); g.fillRect(px + 6, py + 12, 3, 1); g.fillRect(px + 11, py + 2, 1, 3);
      edge('#5a8aaa', 1); edge('rgba(255,255,255,0.35)', 2);
      return;
    } else if (v === 6) {   // ядовитая лужа
      g.fillStyle = '#2f4a14'; g.fillRect(px, py, TP, TP);
      g.fillStyle = '#5a9a22'; g.fillRect(px + 1, py + 1, TP - 2, TP - 2);
      g.fillStyle = '#7cc832'; g.fillRect(px + 3, py + 4, 5, 2); g.fillRect(px + 9, py + 9, 4, 2);
      g.fillStyle = '#b8ff6a'; g.fillRect(px + 4 + Math.floor(r * 6), py + 7, 2, 2);
      g.fillStyle = 'rgba(120,60,150,0.45)'; g.fillRect(px + 10, py + 3, 3, 2);
      edge('#22380c', 1);
      return;
    } else if (v >= 7 && v <= 10) {   // конвейер: металлическая лента, бортики вдоль хода (стрелки — оверлей)
      const horiz = v <= 8;
      g.fillStyle = '#3a3e48'; g.fillRect(px, py, TP, TP);
      g.fillStyle = '#2a2d36'; for (let i = 0; i < TP; i += 4) { if (horiz) g.fillRect(px + i, py + 3, 1, TP - 6); else g.fillRect(px + 3, py + i, TP - 6, 1); }
      g.fillStyle = '#6a6e7a';
      if (horiz) { g.fillRect(px, py, TP, 2); g.fillRect(px, py + TP - 2, TP, 2); } else { g.fillRect(px, py, 2, TP); g.fillRect(px + TP - 2, py, 2, TP); }
      g.fillStyle = '#ffd23f'; if (horiz) { g.fillRect(px + 2, py, 2, 1); g.fillRect(px + 10, py + TP - 1, 2, 1); } else { g.fillRect(px, py + 2, 1, 2); g.fillRect(px + TP - 1, py + 10, 1, 2); }
      return;
    } else if (v === 4) {
      g.fillStyle = '#7a5230'; g.fillRect(px, py, TP, TP);
      g.fillStyle = '#5a3a20';
      for (let i = 0; i < TP; i += 4) g.fillRect(px, py + i, TP, 1);
      g.fillStyle = '#9a6a40'; g.fillRect(px + Math.floor(r * 10), py + 1, 4, 1);
      g.fillStyle = '#3a2614'; g.fillRect(px + 2, py + 2, 1, 1); g.fillRect(px + 13, py + 10, 1, 1);
    }
  }
  // Узор пола комнаты по биому: дорожки из камней, мох, решётки, лавовые трещины, звёздные руны (рисуется в холст карты).
  function roomPattern(g, nav, r, key, th, at, G) {
    if (!r.rect || r.type === 'start' && key === 'lobby') return;
    const T = nav.proc.T, x0 = Math.round(r.rect[0] / T), y0 = Math.round(r.rect[1] / T), x1 = Math.round(r.rect[2] / T) - 1, y1 = Math.round(r.rect[3] / T) - 1;
    const cx = Math.round((x0 + x1) / 2), cy = Math.round((y0 + y1) / 2), seed = x0 * 31 + y0 * 17;
    const fl = (x, y) => at(x, y) === G.FLOOR;
    const P = (x, y) => [x * TP, y * TP];
    if (key === 1) {
      // каменные плиты-ступени от центра к дверям и кольцо из лепестков
      for (let x = x0; x <= x1; x++) for (const y of [cy]) if (fl(x, y) && (x + seed) % 2 === 0) { const [px, py] = P(x, y); g.fillStyle = '#a89a94'; g.fillRect(px + 3, py + 3, 10, 9); g.fillStyle = '#c4b8b2'; g.fillRect(px + 3, py + 3, 10, 2); g.fillStyle = '#8a7c76'; g.fillRect(px + 3, py + 11, 10, 1); }
      for (let y = y0; y <= y1; y++) if (fl(cx, y) && (y + seed) % 2 === 0) { const [px, py] = P(cx, y); g.fillStyle = '#a89a94'; g.fillRect(px + 3, py + 3, 10, 9); g.fillStyle = '#c4b8b2'; g.fillRect(px + 3, py + 3, 10, 2); g.fillStyle = '#8a7c76'; g.fillRect(px + 3, py + 11, 10, 1); }
      for (let k = 0; k < 18; k++) { const a = k / 18 * U.TAU, R = Math.min(x1 - x0, y1 - y0) * 0.32 * TP, px = (cx + 0.5) * TP + Math.cos(a) * R, py = (cy + 0.5) * TP + Math.sin(a) * R * 0.8; g.fillStyle = k % 2 ? '#ffb3d0' : '#ff8fbf'; g.fillRect(Math.round(px), Math.round(py), 3, 2); }
    } else if (key === 2) {
      // мох у стен и треснувшие плиты
      for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
        if (!fl(x, y)) continue;
        const edge = x === x0 || x === x1 || y === y0 || y === y1, h = hash(x, y, 120);
        const [px, py] = P(x, y);
        if (edge && h < 0.6) { g.fillStyle = 'rgba(70,130,90,0.5)'; g.fillRect(px + (h * 6 | 0), py + 2, 12, 10); g.fillStyle = 'rgba(120,190,130,0.4)'; g.fillRect(px + 3, py + 4, 4, 2); }
        else if (h < 0.08) { g.fillStyle = th.seam; g.fillRect(px + 2, py + 7, 12, 1); g.fillRect(px + 7, py + 2, 1, 12); }
      }
    } else if (key === 3) {
      // металлические решётки-настилы и мокрые полосы
      for (let y = cy - 1; y <= cy + 1; y++) for (let x = x0 + 2; x <= x1 - 2; x++) {
        if (!fl(x, y) || hash(x, y, 130) < 0.35) continue;
        const [px, py] = P(x, y); g.fillStyle = '#4a5468'; g.fillRect(px + 1, py + 1, 14, 14); g.fillStyle = '#6a768e';
        for (let i = 3; i < 14; i += 3) g.fillRect(px + 1, py + i, 14, 1);
        g.fillStyle = '#8a96ae'; g.fillRect(px + 1, py + 1, 14, 1);
      }
      for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) if (fl(x, y) && hash(x, y, 131) < 0.12) { const [px, py] = P(x, y); g.fillStyle = 'rgba(120,170,220,0.35)'; g.fillRect(px, py + 6, 16, 3); g.fillStyle = 'rgba(220,240,255,0.4)'; g.fillRect(px + 4, py + 6, 4, 1); }
    } else if (key === 4) {
      // светящиеся лавовые трещины
      g.strokeStyle = '#ff6a1a'; g.lineWidth = 1;
      for (let k = 0; k < 4; k++) {
        let px = (x0 + 1 + hash(k, seed, 140) * (x1 - x0 - 2)) * TP, py = (y0 + 1 + hash(seed, k, 141) * (y1 - y0 - 2)) * TP;
        g.beginPath(); g.moveTo(px, py);
        for (let i = 0; i < 6; i++) { px += (hash(k, i, 142) - 0.5) * 20; py += 6 + hash(i, k, 143) * 6; if (!fl(Math.floor(px / TP), Math.floor(py / TP))) break; g.lineTo(Math.round(px) + 0.5, Math.round(py) + 0.5); }
        g.stroke();
      }
      g.fillStyle = 'rgba(255,120,40,0.18)';
      for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) if (fl(x, y) && hash(x, y, 144) < 0.1) { const [px, py] = P(x, y); g.fillRect(px + 2, py + 2, 12, 12); }
    } else if (key === 5) {
      // руна-круг в центре и созвездие
      const R = Math.min(x1 - x0, y1 - y0) * 0.36 * TP, mx = (cx + 0.5) * TP, my = (cy + 0.5) * TP;
      g.strokeStyle = 'rgba(217,184,255,0.45)'; g.lineWidth = 2; g.beginPath(); g.arc(mx, my, R, 0, U.TAU); g.stroke();
      g.lineWidth = 1; g.beginPath(); g.arc(mx, my, R * 0.78, 0, U.TAU); g.stroke();
      g.fillStyle = 'rgba(255,243,176,0.8)';
      for (let k = 0; k < 8; k++) { const a = k / 8 * U.TAU; g.fillRect(Math.round(mx + Math.cos(a) * R * 0.89) - 1, Math.round(my + Math.sin(a) * R * 0.89) - 1, 3, 3); }
      g.strokeStyle = 'rgba(255,243,176,0.35)'; g.beginPath();
      for (let k = 0; k < 5; k++) { const px = (x0 + 1 + hash(k, seed, 150) * (x1 - x0 - 1)) * TP, py = (y0 + 1 + hash(seed, k, 151) * (y1 - y0 - 1)) * TP; if (k) g.lineTo(px, py); else g.moveTo(px, py); g.fillRect(Math.round(px) - 1, Math.round(py) - 1, 3, 3); }
      g.stroke();
    }
    // арена: кольцо-эмблема у всех биомов
    if (r.type === 'boss') {
      const mx = (cx + 0.5) * TP, my = (cy + 0.5) * TP, R = Math.min(x1 - x0, y1 - y0) * 0.42 * TP;
      g.strokeStyle = 'rgba(255,90,90,0.35)'; g.lineWidth = 3; g.beginPath(); g.arc(mx, my, R, 0, U.TAU); g.stroke();
      g.lineWidth = 1; g.strokeStyle = 'rgba(255,200,120,0.35)'; g.beginPath(); g.arc(mx, my, R - 6, 0, U.TAU); g.stroke();
    }
  }

  // Наземные детали (проходимы): рисуются прямо в холст карты.
  const DECALS = {
    petals: (g, x, y, s) => { g.fillStyle = '#ffb3d0'; for (let i = 0; i < 4; i++) g.fillRect(x + ((s * 7 + i * 5) % 13), y + ((s * 3 + i * 7) % 13), 2, 1); },
    mushroom: (g, x, y, s) => { const ox = x + 4 + s % 6, oy = y + 6 + s % 4; g.fillStyle = '#d9f0ff'; g.fillRect(ox + 1, oy + 2, 1, 3); g.fillStyle = '#5fd3ff'; g.fillRect(ox - 1, oy, 5, 2); g.fillStyle = '#bff3ff'; g.fillRect(ox, oy, 1, 1); },
    puddle: (g, x, y, s) => { g.fillStyle = 'rgba(80,140,200,0.55)'; g.fillRect(x + 2 + s % 4, y + 6, 9, 4); g.fillStyle = 'rgba(220,240,255,0.5)'; g.fillRect(x + 4 + s % 4, y + 7, 3, 1); },
    ember: (g, x, y, s) => { g.fillStyle = '#ff6a2a'; g.fillRect(x + 3 + s % 9, y + 5 + s % 7, 2, 1); g.fillStyle = '#3a2a24'; g.fillRect(x + 6, y + 9, 5, 2); },
    rune: (g, x, y, s) => { g.fillStyle = '#d9b8ff'; const pts = [[2, 3], [7, 2], [12, 6], [9, 11], [4, 9]]; for (const [a, b] of pts) g.fillRect(x + a, y + b, 1, 1); g.fillStyle = 'rgba(217,184,255,0.35)'; g.fillRect(x + 2, y + 3, 5, 1); g.fillRect(x + 7, y + 2, 1, 4); },
    thorns: (g, x, y) => { g.fillStyle = '#3a5a2a'; g.fillRect(x + 3, y + 8, 9, 1); g.fillStyle = '#c86ad8'; g.fillRect(x + 5, y + 7, 1, 1); g.fillRect(x + 9, y + 7, 1, 1); },
    lily: (g, x, y, s) => { g.fillStyle = '#5a9a4a'; g.fillRect(x + 4 + s % 5, y + 5, 5, 3); g.fillStyle = '#ffd6e8'; g.fillRect(x + 6 + s % 5, y + 5, 2, 1); },
    roots: (g, x, y, s) => { g.fillStyle = '#5a3a20'; g.fillRect(x, y + 6 + s % 4, 10, 2); g.fillRect(x + 8, y + 3, 2, 8); g.fillRect(x + 10, y + 10, 6, 1); },
    gear: (g, x, y) => { g.fillStyle = '#6a7080'; g.fillRect(x + 4, y + 4, 8, 8); g.fillStyle = '#3a404c'; g.fillRect(x + 6, y + 6, 4, 4); g.fillStyle = '#6a7080'; g.fillRect(x + 7, y + 2, 2, 12); g.fillRect(x + 2, y + 7, 12, 2); },
    ash: (g, x, y, s) => { g.fillStyle = 'rgba(160,150,140,0.45)'; g.fillRect(x + 2 + s % 6, y + 4, 8, 5); g.fillRect(x + 5, y + 8, 6, 3); },
    grass: (g, x, y, s, th) => { for (let i = 0; i < 3; i++) { const ox = x + 2 + ((s * 5 + i * 4) % 11), oy = y + 5 + ((s + i * 3) % 6); g.fillStyle = 'rgba(0,0,0,0.18)'; g.fillRect(ox - 2, oy + 5, 6, 1); g.fillStyle = th.grass; g.fillRect(ox, oy, 1, 5); g.fillRect(ox + 1, oy + 1, 1, 4); g.fillRect(ox - 1, oy + 2, 1, 3); g.fillRect(ox + 2, oy + 2, 1, 3); g.fillStyle = '#ffffff33'; g.fillRect(ox, oy, 1, 2); } },
    flowers: (g, x, y, s, th) => { const cols = ['#ffd23f', '#ff9ccc', '#ffffff', th.detail]; for (let i = 0; i < 4; i++) { const ox = x + 2 + ((s * 7 + i * 5) % 12), oy = y + 2 + ((s * 3 + i * 4) % 12); g.fillStyle = th.grass; g.fillRect(ox, oy + 1, 1, 2); g.fillStyle = cols[(s + i) % 4]; g.fillRect(ox - 1, oy, 3, 1); g.fillRect(ox, oy - 1, 1, 1); } },
    pebbles: (g, x, y, s, th) => { for (let i = 0; i < 4; i++) { const ox = x + 1 + ((s * 3 + i * 6) % 13), oy = y + 2 + ((s * 5 + i * 3) % 12); g.fillStyle = th.face[1]; g.fillRect(ox, oy, 2, 2); g.fillStyle = th.rim; g.fillRect(ox, oy, 1, 1); } },
    crack: (g, x, y, s, th) => { g.fillStyle = th.seam; let cx = x + 2 + s % 5, cy = y + 3; for (let i = 0; i < 7; i++) { g.fillRect(cx, cy, 1, 2); cx += (i + s) % 2 ? 1 : 2; cy += 1 + ((i * s) % 2); } g.fillRect(x + 8, y + 7, 3, 1); },
    moss: (g, x, y, s) => { g.fillStyle = 'rgba(80,140,90,0.55)'; g.fillRect(x + 1 + s % 4, y + 3, 9, 5); g.fillRect(x + 4, y + 7, 8, 4); g.fillStyle = 'rgba(140,200,140,0.5)'; g.fillRect(x + 5, y + 4, 2, 1); },
    bones: (g, x, y, s) => { g.fillStyle = '#d8d0bc'; g.fillRect(x + 3, y + 8, 8, 1); g.fillRect(x + 2, y + 7, 2, 3); g.fillRect(x + 10, y + 7, 2, 3); if (s % 2) { g.fillRect(x + 7, y + 3, 4, 3); g.fillStyle = '#2a1d14'; g.fillRect(x + 8, y + 4, 1, 1); g.fillRect(x + 10, y + 4, 1, 1); } },
    leaves: (g, x, y, s) => { const cols = ['#c87a3a', '#d8a040', '#8a5a2a']; for (let i = 0; i < 5; i++) { g.fillStyle = cols[(s + i) % 3]; g.fillRect(x + ((s * 5 + i * 3) % 14), y + ((s * 7 + i * 5) % 14), 2, 1); } },
    sparkle: (g, x, y, s, th) => { g.fillStyle = th.detail; const ox = x + 3 + s % 9, oy = y + 3 + (s * 3) % 9; g.fillRect(ox, oy - 2, 1, 5); g.fillRect(ox - 2, oy, 5, 1); g.fillStyle = '#ffffff'; g.fillRect(ox, oy, 1, 1); },
    debris: (g, x, y, s, th) => { g.fillStyle = th.face[2]; g.fillRect(x + 2 + s % 6, y + 5, 4, 3); g.fillRect(x + 9, y + 9 + s % 3, 3, 2); g.fillStyle = th.rim; g.fillRect(x + 2 + s % 6, y + 5, 4, 1); },
    tiles: (g, x, y, s, th) => { g.fillStyle = th.seam; g.fillRect(x + 1, y + 1, 14, 14); g.fillStyle = th.floor[2]; g.fillRect(x + 2, y + 2, 5, 5); g.fillRect(x + 9, y + 2, 5, 5); g.fillRect(x + 2, y + 9, 5, 5); if (s % 3) g.fillRect(x + 9, y + 9, 5, 5); g.fillStyle = th.accent; g.fillRect(x + 7, y + 7, 2, 2); },
    pond: (g, x, y, s) => {
      g.fillStyle = '#3a7ab0'; g.fillRect(x + 1, y + 3, 14, 10); g.fillRect(x + 3, y + 2, 10, 12);
      g.fillStyle = '#5aa0d8'; g.fillRect(x + 3, y + 4, 10, 2); g.fillStyle = '#ff8a3b'; g.fillRect(x + 4 + s % 5, y + 8, 3, 1); g.fillRect(x + 4 + s % 5, y + 7, 1, 1);
      g.fillStyle = '#ffffff'; g.fillRect(x + 9, y + 10, 2, 1); g.fillStyle = '#5a9a4a'; g.fillRect(x + 11, y + 4, 3, 2); g.fillStyle = '#8a8696'; g.fillRect(x + 1, y + 12, 3, 2); g.fillRect(x + 12, y + 2, 3, 2);
    },
    nebula: (g, x, y, s, th) => { g.fillStyle = 'rgba(217,184,255,0.18)'; g.fillRect(x + 1, y + 4, 14, 8); g.fillRect(x + 4, y + 1, 8, 14); g.fillStyle = th.detail; g.fillRect(x + 4 + s % 7, y + 5, 1, 1); g.fillRect(x + 10, y + 10 - s % 4, 1, 1); },
    seal: (g, x, y) => { g.strokeStyle = 'rgba(255,90,60,0.6)'; g.lineWidth = 1; g.beginPath(); g.arc(x + 8, y + 8, 6, 0, U.TAU); g.stroke(); g.fillStyle = 'rgba(255,90,60,0.7)'; g.fillRect(x + 7, y + 4, 2, 8); g.fillRect(x + 4, y + 7, 8, 2); },
  };

  function rug(g, d, th) {
    const px = d.tx * TP, py = d.ty * TP, W = d.w * TP, H = d.h * TP;
    const col = d.color === 'blue' ? ['#2d4f8a', '#3c66ad', '#ffcf6a'] : ['#8a2433', '#a8333f', '#ffcf6a'];
    g.fillStyle = col[0]; g.fillRect(px + 2, py + 2, W - 4, H - 4);
    g.fillStyle = col[1]; g.fillRect(px + 5, py + 5, W - 10, H - 10);
    g.fillStyle = col[2];
    g.fillRect(px + 7, py + 7, W - 14, 1); g.fillRect(px + 7, py + H - 8, W - 14, 1); g.fillRect(px + 7, py + 7, 1, H - 14); g.fillRect(px + W - 8, py + 7, 1, H - 14);
    for (let yy = py + 14; yy < py + H - 14; yy += 12) { g.fillRect(px + W / 2 - 2, yy, 4, 4); }
    g.fillStyle = 'rgba(0,0,0,0.25)'; g.fillRect(px + 2, py + H - 2, W - 4, 2);
  }
  function dais(g, d, th) {
    const px = d.tx * TP, py = d.ty * TP;
    g.fillStyle = '#6a6a86'; g.fillRect(px, py, TP, TP);
    g.fillStyle = '#7d7d9c'; g.fillRect(px + 1, py + 1, TP - 2, TP - 2);
    g.fillStyle = '#5a5a74'; g.fillRect(px, py + TP - 1, TP, 1); g.fillRect(px + TP - 1, py, 1, TP);
    if (hash(d.tx, d.ty, 40) < 0.3) { g.fillStyle = '#9fe3ff'; g.fillRect(px + 7, py + 7, 2, 2); }
  }

  // ---------- спрайты декора (сортируются по Y) ----------
  const cache = {};
  function sprite(type, th, extra) {
    const key = type + '|' + th.name + '|' + (extra || '');
    if (cache[key]) return cache[key];
    const c = document.createElement('canvas'), g = c.getContext('2d');
    g.imageSmoothingEnabled = false;
    const px = (x, y, w, h, col) => { g.fillStyle = col; g.fillRect(x, y, w, h); };
    switch (type) {
      case 'pillar':
        c.width = 16; c.height = 30;
        px(2, 26, 12, 3, 'rgba(0,0,0,0.3)');
        px(3, 4, 10, 23, th.face[0]); px(3, 4, 2, 23, th.rim); px(11, 4, 2, 23, th.face[2]);
        for (let y = 8; y < 26; y += 5) px(3, y, 10, 1, th.face[2]);
        px(1, 1, 14, 4, th.rim); px(1, 4, 14, 1, th.face[2]); px(2, 25, 12, 3, th.face[1]);
        break;
      case 'crate':
        c.width = 16; c.height = 20;
        px(1, 17, 14, 3, 'rgba(0,0,0,0.3)');
        px(1, 4, 14, 14, '#8a5a2b'); px(1, 4, 14, 2, '#b07a3c'); px(1, 16, 14, 2, '#5e3a1a');
        px(1, 4, 2, 14, '#6e451f'); px(13, 4, 2, 14, '#6e451f');
        for (let i = 0; i < 10; i++) px(3 + i, 6 + i, 1, 1, '#6e451f');
        px(3, 10, 10, 1, '#6e451f');
        break;
      case 'barrel':
        c.width = 16; c.height = 20;
        px(2, 17, 12, 3, 'rgba(0,0,0,0.3)');
        px(3, 4, 10, 14, '#7a4a24'); px(2, 6, 12, 10, '#7a4a24'); px(4, 4, 3, 14, '#9a6232');
        px(2, 8, 12, 1, '#3e3e48'); px(2, 14, 12, 1, '#3e3e48'); px(3, 3, 10, 2, '#5e3a1a');
        break;
      case 'crackwall': {   // стена с трещиной: цвет стены этажа, швы кладки, трещины и крошка у основания
        c.width = 16; c.height = extra === 'n' ? 32 : 18;
        const top = c.height - 16;
        if (extra === 'n') { px(0, 0, 16, 16, th.top); px(0, 0, 16, 1, th.rim); }
        px(0, top, 16, 16, th.face[1]); px(0, top, 16, 2, th.rim);
        for (let y = top + 5; y < top + 16; y += 5) px(0, y, 16, 1, th.face[2]);
        px(5, top + 2, 1, 3, th.face[2]); px(11, top + 7, 1, 3, th.face[2]);
        px(4, top + 3, 2, 1, '#14101a'); px(6, top + 4, 1, 3, '#14101a'); px(7, top + 7, 2, 1, '#14101a'); px(9, top + 8, 1, 4, '#14101a'); px(10, top + 12, 2, 1, '#14101a');
        px(5, top + 3, 1, 1, th.rim); px(8, top + 6, 1, 1, th.rim);
        px(2, c.height - 2, 2, 2, th.face[2]); px(12, c.height - 2, 3, 2, th.face[2]);
        break;
      }
      case 'ev_camp':   // лагерь наёмников: шатёр, флажок, костёр
        c.width = 32; c.height = 26;
        px(2, 23, 28, 3, 'rgba(0,0,0,0.3)');
        for (let i = 0; i < 12; i++) px(16 - i, 7 + i, i * 2 + 1, 1, i % 3 === 0 ? '#a8783a' : '#c8984a');
        px(4, 19, 25, 4, '#b88840'); px(14, 13, 5, 10, '#3a2414'); px(15, 14, 3, 1, '#5e3a1a');
        px(16, 1, 1, 7, '#5e3a1a'); px(17, 1, 5, 3, '#d84040');
        px(25, 20, 6, 3, '#5e3a1a'); px(26, 17, 4, 3, '#ff8a2a'); px(27, 15, 2, 2, '#ffd23f');
        break;
      case 'fest_autumn': case 'fest_winter': case 'fest_spring': case 'fest_summer': {   // праздничная лавка: навес в цветах праздника
        c.width = 30; c.height = 30;
        const C = { fest_autumn: ['#e8822a', '#7a3a0a', '#ffd07a'], fest_winter: ['#5fa8e8', '#f4f8ff', '#ffffff'], fest_spring: ['#ff8ac0', '#fff0f6', '#ffd6ea'], fest_summer: ['#ffd23f', '#e84a2a', '#fff3b0'] }[type];
        px(1, 27, 28, 3, 'rgba(0,0,0,0.3)');
        px(3, 8, 2, 20, '#6a4424'); px(25, 8, 2, 20, '#6a4424');
        px(2, 18, 26, 8, '#8a5a32'); px(2, 18, 26, 2, '#a8784a'); px(3, 25, 24, 1, '#5e3a1a');
        for (let i = 0; i < 7; i++) px(1 + i * 4, 3, 4, 6, i % 2 ? C[1] : C[0]);
        for (let i = 0; i < 7; i++) px(2 + i * 4, 9, 2, 2, i % 2 ? C[1] : C[0]);
        px(1, 2, 28, 1, C[2]);
        if (type === 'fest_autumn') { for (const x of [5, 13, 20]) { px(x, 14, 5, 4, '#e8822a'); px(x + 2, 13, 1, 1, '#3a7a2a'); px(x + 1, 15, 1, 1, '#ffe07a'); px(x + 3, 15, 1, 1, '#ffe07a'); } px(9, 11, 3, 4, '#e04a2a'); px(10, 12, 1, 2, '#ffd07a'); px(19, 11, 3, 4, '#e04a2a'); px(20, 12, 1, 2, '#ffd07a'); }
        if (type === 'fest_winter') { px(1, 1, 28, 2, '#ffffff'); px(6, 12, 5, 6, '#d84040'); px(8, 12, 1, 6, '#ffd23f'); px(6, 14, 5, 1, '#ffd23f'); px(17, 11, 6, 7, '#2a7a3a'); px(19, 9, 2, 2, '#2a7a3a'); px(19, 8, 2, 1, '#ffd23f'); px(18, 13, 1, 1, '#d84040'); px(21, 15, 1, 1, '#5fd3ff'); }
        if (type === 'fest_spring') { for (const [x, y] of [[6, 14], [12, 13], [19, 14]]) { px(x, y, 4, 4, '#ff8ac0'); px(x + 1, y + 1, 2, 2, '#ffe07a'); } px(4, 12, 2, 2, '#ffd6ea'); px(24, 12, 2, 2, '#ffd6ea'); }
        if (type === 'fest_summer') { px(12, 11, 6, 6, '#ffd23f'); px(14, 9, 2, 10, '#ffd23f'); px(10, 13, 10, 2, '#ffd23f'); px(13, 12, 4, 4, '#fff3b0'); px(5, 15, 3, 3, '#e84a2a'); px(22, 15, 3, 3, '#9be22d'); }
        break;
      }
      case 'fest_pumpkin':   // тыква-фонарь
        c.width = 14; c.height = 12;
        px(1, 10, 12, 2, 'rgba(0,0,0,0.3)');
        px(2, 3, 10, 8, '#e8822a'); px(1, 4, 12, 6, '#e8822a'); px(4, 3, 1, 8, '#c8681a'); px(9, 3, 1, 8, '#c8681a'); px(3, 9, 8, 2, '#c8681a');
        px(6, 1, 2, 2, '#3a7a2a'); px(3, 5, 2, 2, '#ffe07a'); px(9, 5, 2, 2, '#ffe07a'); px(4, 8, 6, 1, '#ffe07a');
        break;
      case 'fest_lanternpost':   // столб с бумажным фонарём
        c.width = 14; c.height = 30;
        px(3, 27, 8, 3, 'rgba(0,0,0,0.3)');
        px(5, 4, 2, 24, '#4a2a14'); px(5, 4, 7, 2, '#4a2a14'); px(10, 6, 1, 3, '#3a2414');
        px(7, 9, 7, 10, '#e04a2a'); px(8, 8, 5, 1, '#3a2414'); px(8, 19, 5, 1, '#3a2414'); px(8, 10, 1, 8, '#ff8a5a'); px(10, 11, 2, 6, '#ffd07a');
        break;
      case 'fest_snowman':   // снеговик
        c.width = 14; c.height = 20;
        px(1, 18, 12, 2, 'rgba(0,0,0,0.3)');
        px(2, 11, 10, 8, '#f4f8ff'); px(1, 12, 12, 6, '#f4f8ff'); px(2, 17, 10, 1, '#c8d6e8');
        px(4, 4, 6, 7, '#f4f8ff'); px(3, 5, 8, 5, '#f4f8ff'); px(4, 1, 6, 3, '#2a2a3a'); px(3, 3, 8, 1, '#2a2a3a');
        px(5, 6, 1, 1, '#1a1a2a'); px(8, 6, 1, 1, '#1a1a2a'); px(7, 7, 3, 1, '#ff8a2a');
        px(3, 10, 8, 2, '#d84040'); px(9, 11, 2, 4, '#d84040'); px(7, 13, 1, 1, '#1a1a2a'); px(7, 15, 1, 1, '#1a1a2a');
        break;
      case 'fest_tree':   // ёлка с игрушками и звездой
        c.width = 20; c.height = 32;
        px(3, 30, 14, 2, 'rgba(0,0,0,0.3)'); px(9, 27, 3, 4, '#5e3a1a');
        for (let i = 0; i < 4; i++) { const hw = 3 + i * 2; px(10 - hw, 6 + i * 5, hw * 2 + 1, 6, '#2a7a3a'); px(10 - hw, 6 + i * 5, hw, 1, '#3a9a4a'); }
        for (const [x, y, col] of [[7, 10, '#d84040'], [12, 13, '#ffd23f'], [5, 18, '#5fd3ff'], [14, 20, '#d84040'], [9, 24, '#ffd23f'], [4, 25, '#ff8ac0'], [15, 26, '#5fd3ff']]) px(x, y, 2, 2, col);
        px(9, 1, 3, 3, '#ffd23f'); px(10, 0, 1, 5, '#ffd23f'); px(8, 2, 5, 1, '#ffd23f');
        break;
      case 'fest_flowers':   // клумба
        c.width = 16; c.height = 12;
        px(1, 10, 14, 2, 'rgba(0,0,0,0.25)'); px(1, 7, 14, 4, '#5a3a1a'); px(2, 6, 12, 2, '#3a7a2a');
        for (const [x, col] of [[2, '#ff8ac0'], [6, '#ffd23f'], [10, '#ff8ac0'], [13, '#c8a0ff']]) { px(x, 3, 3, 3, col); px(x + 1, 4, 1, 1, '#fff3b0'); px(x + 1, 6, 1, 1, '#3a7a2a'); }
        break;
      case 'fest_sakura':   // цветущая сакура
        c.width = 20; c.height = 28;
        px(4, 26, 12, 2, 'rgba(0,0,0,0.3)'); px(9, 14, 3, 13, '#6a3a2a'); px(7, 18, 2, 2, '#6a3a2a'); px(12, 16, 2, 2, '#6a3a2a');
        for (const [x, y, w2, h2] of [[3, 4, 14, 9], [1, 7, 18, 6], [5, 1, 10, 4], [4, 12, 12, 3]]) px(x, y, w2, h2, '#ffb7da');
        for (const [x, y] of [[5, 5], [12, 3], [15, 9], [3, 10], [9, 8], [13, 12]]) px(x, y, 2, 2, '#ff8ac0');
        px(7, 3, 2, 1, '#ffe6f2'); px(11, 6, 2, 1, '#ffe6f2');
        break;
      case 'fest_sunflower':   // подсолнух
        c.width = 12; c.height = 26;
        px(2, 24, 8, 2, 'rgba(0,0,0,0.3)'); px(5, 10, 2, 15, '#3a7a2a'); px(2, 15, 3, 2, '#5a9a3a'); px(7, 18, 3, 2, '#5a9a3a');
        px(2, 2, 8, 8, '#ffd23f'); px(1, 4, 10, 4, '#ffd23f'); px(4, 1, 4, 10, '#ffd23f'); px(4, 4, 4, 4, '#7a4a1a'); px(5, 5, 1, 1, '#a8784a');
        break;
      case 'fest_flag':   // столб с флажками
        c.width = 18; c.height = 30;
        px(4, 28, 10, 2, 'rgba(0,0,0,0.3)'); px(8, 2, 2, 27, '#8a8e9a'); px(8, 1, 2, 2, '#ffd23f');
        for (let i = 0; i < 4; i++) { const col = ['#e84a2a', '#ffd23f', '#5fd3ff', '#9be22d'][i]; px(10, 4 + i * 5, 6 - i, 3, col); px(10, 5 + i * 5, 7 - i, 1, col); }
        break;
      case 'stablepost':   // конюх у коновязи: столб с подковой, седло на перекладине, ведро
        c.width = 30; c.height = 30;
        px(2, 27, 26, 3, 'rgba(0,0,0,0.3)');
        px(4, 6, 3, 22, '#6a4424'); px(23, 6, 3, 22, '#6a4424'); px(3, 8, 24, 3, '#8a5a32'); px(3, 8, 24, 1, '#a8784a');
        px(11, 0, 8, 7, '#d8c8a0'); px(12, 1, 6, 5, '#b8a070'); px(13, 2, 4, 1, '#5a4430'); px(14, 6, 2, 2, '#6a4424');   // вывеска
        px(13, 3, 1, 2, '#8a8e9a'); px(16, 3, 1, 2, '#8a8e9a'); px(13, 2, 4, 1, '#8a8e9a');   // подкова
        px(9, 11, 12, 5, '#7a3a1a'); px(10, 11, 10, 2, '#a85a2a'); px(14, 16, 2, 4, '#5a2a10'); px(13, 19, 4, 1, '#c8c8d0');   // седло и стремя
        px(19, 21, 6, 6, '#7a7e8a'); px(20, 22, 4, 1, '#5fd3ff'); px(19, 21, 6, 1, '#9aa0ac');   // ведро с водой
        px(6, 22, 8, 5, '#d8b84a'); px(7, 21, 6, 1, '#e8d070'); px(8, 23, 1, 3, '#b8983a'); px(11, 23, 1, 3, '#b8983a');   // сноп сена
        break;
      case 'stablepen':   // загон в данже: две загородки и сено
        c.width = 34; c.height = 22;
        px(1, 19, 32, 3, 'rgba(0,0,0,0.3)');
        for (const x of [2, 12, 21, 31]) px(x, 6, 2, 14, '#6a4424');
        px(1, 9, 33, 2, '#8a5a32'); px(1, 14, 33, 2, '#8a5a32'); px(1, 9, 33, 1, '#a8784a');
        px(13, 14, 8, 6, '#d8b84a'); px(14, 13, 6, 1, '#e8d070'); px(15, 15, 1, 4, '#b8983a'); px(18, 15, 1, 4, '#b8983a');
        px(5, 1, 6, 5, '#d8c8a0'); px(6, 2, 4, 1, '#8a8e9a'); px(6, 3, 1, 2, '#8a8e9a'); px(9, 3, 1, 2, '#8a8e9a');
        break;
      case 'hay':   // тюк сена
        c.width = 16; c.height = 13;
        px(1, 10, 14, 3, 'rgba(0,0,0,0.3)');
        px(1, 3, 14, 8, '#d8b84a'); px(1, 3, 14, 2, '#e8d070'); px(1, 9, 14, 2, '#b8983a');
        px(4, 3, 1, 8, '#8a5a32'); px(11, 3, 1, 8, '#8a5a32'); px(3, 6, 2, 1, '#f0e0a0'); px(9, 5, 2, 1, '#f0e0a0');
        break;
      case 'trough':   // поилка
        c.width = 22; c.height = 12;
        px(1, 9, 20, 3, 'rgba(0,0,0,0.3)');
        px(1, 4, 20, 6, '#6a4424'); px(2, 4, 18, 2, '#5fb0e8'); px(3, 4, 6, 1, '#bfe8ff'); px(1, 9, 3, 2, '#4a2a14'); px(18, 9, 3, 2, '#4a2a14');
        break;
      case 'fence':   // секция загородки
        c.width = 16; c.height = 14;
        px(0, 11, 16, 3, 'rgba(0,0,0,0.25)');
        px(2, 2, 2, 11, '#6a4424'); px(12, 2, 2, 11, '#6a4424'); px(0, 4, 16, 2, '#8a5a32'); px(0, 8, 16, 2, '#8a5a32'); px(0, 4, 16, 1, '#a8784a');
        break;
      case 'ev_traveler':   // раненый путник: сидит у стены, плащ, повязка, посох
        c.width = 20; c.height = 22;
        px(2, 19, 16, 3, 'rgba(0,0,0,0.3)');
        px(5, 10, 10, 10, '#6a4a2a'); px(4, 14, 12, 6, '#5a3a1a'); px(7, 5, 6, 6, '#e8c8a0'); px(6, 4, 8, 3, '#4a3a2a');
        px(7, 7, 6, 1, '#d84040'); px(8, 9, 1, 1, '#2a1a10'); px(11, 9, 1, 1, '#2a1a10');
        px(15, 3, 1, 17, '#8a6a3a'); px(14, 2, 3, 2, '#a88a5a'); px(3, 17, 3, 2, '#d84040');
        break;
      case 'ev_fortune':   // гадалка: столик с фиолетовой скатертью и хрустальным шаром, фигура в капюшоне
        c.width = 24; c.height = 26;
        px(2, 23, 20, 3, 'rgba(0,0,0,0.3)');
        px(8, 2, 8, 9, '#3a2a5a'); px(9, 5, 6, 4, '#e8c8a0'); px(10, 6, 1, 1, '#2a1a3a'); px(13, 6, 1, 1, '#2a1a3a'); px(7, 1, 10, 2, '#5a3a8a');
        px(2, 14, 20, 9, '#5a2a7a'); px(2, 14, 20, 2, '#8a5ab0'); px(4, 20, 2, 3, '#3a1a5a'); px(18, 20, 2, 3, '#3a1a5a');
        px(9, 9, 6, 6, '#b8e0ff'); px(10, 10, 2, 2, '#ffffff'); px(9, 14, 6, 1, '#8a6ac0');
        break;
      case 'ev_alchemist':   // алхимик: стол с колбами, котелок
        c.width = 26; c.height = 22;
        px(2, 19, 22, 3, 'rgba(0,0,0,0.3)');
        px(2, 11, 22, 3, '#8a5a32'); px(3, 14, 2, 6, '#5e3a1a'); px(21, 14, 2, 6, '#5e3a1a');
        px(4, 6, 3, 5, '#9be22d'); px(5, 4, 1, 2, '#c8c8d0'); px(9, 7, 3, 4, '#ff5a8a'); px(10, 5, 1, 2, '#c8c8d0'); px(14, 5, 3, 6, '#5ac8ff'); px(15, 3, 1, 2, '#c8c8d0');
        px(18, 7, 6, 4, '#3a3a44'); px(19, 6, 4, 1, '#9be22d'); px(20, 4, 1, 2, '#c8ffa0');
        break;
      case 'ev_slots':   // игровой автомат: красный корпус, окно с барабанами, рычаг
        c.width = 20; c.height = 28;
        px(2, 25, 16, 3, 'rgba(0,0,0,0.3)');
        px(3, 4, 13, 22, '#a8281e'); px(3, 4, 13, 2, '#d0402c'); px(4, 2, 11, 3, '#ffd23f');
        px(5, 9, 9, 6, '#f2e6c8'); px(5, 9, 9, 1, '#3a3a44'); px(6, 11, 2, 2, '#d84040'); px(9, 11, 2, 2, '#ffd23f'); px(12, 11, 1, 2, '#5ac8ff');
        px(5, 18, 9, 3, '#5a1a12'); px(7, 19, 5, 1, '#ffd23f');
        px(16, 8, 1, 8, '#c8c8d0'); px(16, 6, 3, 3, '#d84040');
        break;
      case 'godstatue':   // статуя богини: постамент, мантия, нимб, камень на груди
        c.width = 18; c.height = 32;
        px(2, 29, 14, 3, 'rgba(0,0,0,0.3)');
        px(2, 24, 14, 6, th.face[1]); px(2, 24, 14, 1, th.rim); px(3, 26, 12, 1, th.face[2]);
        px(6, 9, 6, 15, '#d8d2c0'); px(5, 13, 8, 11, '#d8d2c0'); px(4, 18, 10, 6, '#c8c0aa'); px(6, 9, 2, 15, '#f0ead8'); px(11, 12, 1, 12, '#a8a090');
        px(7, 4, 4, 5, '#e8e2d0'); px(7, 4, 1, 5, '#fffaf0');
        px(5, 2, 8, 1, '#ffd76a'); px(4, 3, 1, 1, '#ffd76a'); px(13, 3, 1, 1, '#ffd76a');
        px(3, 12, 2, 6, '#e8e2d0'); px(13, 12, 2, 6, '#e8e2d0'); px(8, 15, 2, 2, '#ffd76a');
        break;
      case 'stall':   // лавка торговца: полосатый навес, прилавок с товаром, торговец в капюшоне
        c.width = 34; c.height = 26;
        px(2, 23, 30, 3, 'rgba(0,0,0,0.3)');
        px(14, 8, 6, 5, '#4a3a6a'); px(16, 9, 2, 2, '#f0c8a0'); px(15, 7, 4, 1, '#5a4a7a');
        px(3, 12, 28, 11, '#7a4a24'); px(3, 12, 28, 2, '#9a6232'); px(3, 21, 28, 2, '#5e3a1a');
        for (let i = 0; i < 8; i++) px(1 + i * 4, 3, 4, 5, i % 2 ? '#f2e6c8' : '#c0403a');
        px(1, 8, 32, 1, '#5e1a12'); px(3, 8, 2, 5, '#5e3a1a'); px(29, 8, 2, 5, '#5e3a1a');
        px(7, 10, 3, 3, '#5ac8ff'); px(22, 9, 4, 4, '#ffd23f'); px(10, 9, 2, 4, '#ff5a6e'); px(26, 10, 3, 3, '#9aa4b4');
        break;
      case 'seal':   // печать испытания: кристалл с руной на каменной тумбе
        c.width = 20; c.height = 24;
        px(2, 21, 16, 3, 'rgba(0,0,0,0.3)');
        px(4, 12, 12, 10, th.face[1]); px(4, 12, 12, 1, th.rim); px(5, 20, 10, 2, th.face[2]);
        px(6, 2, 8, 10, '#3a2a4a'); px(5, 4, 10, 6, '#3a2a4a'); px(7, 3, 6, 8, '#5a3a7a');
        px(9, 4, 2, 6, '#ff5a8a'); px(8, 6, 4, 2, '#ff5a8a');
        break;
      case 'xbarrel':   // взрывная бочка: красная, жёлтый знак огня, пробка-фитиль
        c.width = 16; c.height = 20;
        px(2, 17, 12, 3, 'rgba(0,0,0,0.3)');
        px(3, 4, 10, 14, '#a8281e'); px(2, 6, 12, 10, '#a8281e'); px(4, 4, 3, 14, '#d0402c'); px(11, 5, 2, 12, '#7a1a12');
        px(2, 8, 12, 1, '#3e3e48'); px(2, 14, 12, 1, '#3e3e48'); px(3, 3, 10, 2, '#5e1a12');
        px(5, 9, 6, 4, '#ffd23f'); px(7, 9, 2, 3, '#2a1a10'); px(7, 12, 2, 1, '#2a1a10');
        px(7, 1, 2, 2, '#cfcfd8');
        break;
      case 'vase':   // ваза в цветах этажа
        c.width = 16; c.height = 20;
        px(3, 17, 10, 3, 'rgba(0,0,0,0.3)');
        px(5, 2, 6, 2, th.face[2]); px(6, 4, 4, 3, th.face[1]); px(4, 7, 8, 9, th.face[1]); px(3, 9, 10, 5, th.face[1]); px(5, 16, 6, 2, th.face[2]);
        px(5, 8, 2, 7, th.rim); px(4, 11, 8, 1, th.accent); px(6, 13, 4, 1, th.accent);
        break;
      case 'pot':
        c.width = 16; c.height = 18;
        px(3, 15, 10, 3, 'rgba(0,0,0,0.3)');
        px(4, 6, 8, 10, th.face[1]); px(3, 8, 10, 6, th.face[1]); px(5, 4, 6, 3, th.face[2]); px(5, 7, 2, 7, th.rim);
        px(4, 10, 8, 1, th.accent);
        break;
      case 'plant':
        c.width = 16; c.height = 24;
        px(3, 21, 10, 3, 'rgba(0,0,0,0.3)');
        px(4, 15, 8, 7, '#8a4a2a'); px(4, 15, 8, 2, '#a8603a');
        for (const [x, y, w, h] of [[7, 3, 2, 12], [3, 6, 4, 3], [9, 4, 4, 3], [2, 10, 5, 3], [9, 9, 5, 3], [6, 1, 4, 3]]) px(x, y, w, h, th.grass);
        px(4, 7, 2, 1, th.detail); px(11, 5, 1, 1, th.detail);
        break;
      case 'shelf':
        c.width = 16; c.height = 30;
        px(0, 2, 16, 28, '#4a2e1a'); px(1, 3, 14, 26, '#5e3a20');
        for (let y = 9; y < 30; y += 7) px(1, y, 14, 1, '#3a2212');
        for (let y = 4; y < 28; y += 7) for (let x = 2; x < 14; x += 3) px(x, y, 2, 5, ['#a8333f', '#3c66ad', '#4f8a3e', '#c99a3a'][(x + y) % 4]);
        break;
      case 'counter':
        c.width = 16; c.height = 22;
        px(0, 6, 16, 14, '#6e451f'); px(0, 4, 16, 4, '#b07a3c'); px(0, 8, 16, 1, '#4a2e14');
        px(0, 19, 16, 3, 'rgba(0,0,0,0.3)');
        for (let x = 3; x < 16; x += 6) px(x, 10, 1, 9, '#5e3a1a');
        break;
      case 'fireplace':
        c.width = 48; c.height = 34;
        px(0, 2, 48, 32, '#5d4e40'); px(0, 2, 48, 4, '#9a8672'); px(2, 6, 44, 2, '#7c6a58');
        px(10, 12, 28, 22, '#1a1210'); px(8, 10, 32, 3, '#9a8672');
        for (let x = 0; x < 48; x += 8) px(x, 16, 1, 18, '#4b4040');
        break;
      case 'vending':
        c.width = 24; c.height = 44;
        px(1, 40, 22, 4, 'rgba(0,0,0,0.35)');
        px(1, 2, 22, 40, '#2c3e6b'); px(1, 2, 22, 3, '#4a63a0'); px(1, 2, 2, 40, '#3a5288'); px(21, 2, 2, 40, '#1f2c4e');
        px(4, 7, 13, 22, '#0d1a2e'); px(4, 7, 13, 1, '#5fd3ff');
        for (let r = 0; r < 3; r++) { px(5, 12 + r * 6, 11, 1, '#41557d'); for (let k = 0; k < 3; k++) px(6 + k * 4, 9 + r * 6, 2, 3, ['#ff6b6b', '#ffd23f', '#5fd36a'][(r + k) % 3]); }
        px(18, 8, 3, 6, '#141c30'); px(18.5, 9, 2, 1, '#ffd23f'); px(18, 16, 3, 3, '#ff5c8a');
        px(4, 32, 16, 6, '#0a1222'); px(5, 33, 14, 1, '#41557d');
        px(3, 0, 18, 3, '#ffcf4a'); px(6, 0, 12, 2, '#fff1a8');
        break;
      case 'forge':
        c.width = 48; c.height = 40;
        px(2, 36, 44, 4, 'rgba(0,0,0,0.35)');
        px(4, 14, 40, 24, '#3d3a44'); px(4, 14, 40, 3, '#6a6672'); px(4, 35, 40, 3, '#26242c');
        for (let x = 4; x < 44; x += 8) px(x, 17, 1, 18, '#2a2830');
        px(16, 20, 16, 12, '#1a0c06'); px(14, 18, 20, 3, '#6a6672');
        px(10, 2, 8, 13, '#4b4752'); px(10, 2, 8, 2, '#77727f'); px(30, 2, 8, 13, '#4b4752'); px(30, 2, 8, 2, '#77727f');
        px(36, 24, 10, 6, '#55505e'); px(38, 22, 6, 2, '#77727f');
        break;
      case 'torch':
        c.width = 10; c.height = 16;
        px(3, 7, 4, 2, '#6e6672'); px(4, 9, 2, 6, '#5e3a1a'); px(3, 6, 4, 1, '#8a8296');
        break;
      case 'banner':
        c.width = 20; c.height = 26;
        px(0, 0, 20, 2, '#c9a441'); px(2, 2, 16, 20, '#7a2fb0'); px(2, 22, 6, 3, '#7a2fb0'); px(12, 22, 6, 3, '#7a2fb0');
        px(8, 7, 4, 8, '#ffcf4a'); px(6, 9, 8, 4, '#ffcf4a'); px(9, 5, 2, 2, '#fff1a8');
        break;
      case 'pedestal':
        c.width = 26; c.height = 12;
        px(1, 4, 24, 8, '#4a4458'); px(1, 2, 24, 4, '#7a7290'); px(3, 3, 20, 1, '#9e96b8'); px(1, 10, 24, 2, '#2c2838');
        break;
      // ---- лобби: табличка комнаты, стойка с оружием, горн кузницы ----
      case 'sign':
        c.width = 28; c.height = 22;
        px(13, 12, 2, 10, '#5e3a1a'); px(1, 1, 26, 12, '#3a2414'); px(2, 2, 24, 10, '#b07a3c'); px(2, 2, 24, 2, '#d9a456'); px(2, 10, 24, 2, '#8a5a2b');
        px(4, 5, 20, 1, '#6e451f'); px(4, 8, 14, 1, '#6e451f');
        break;
      case 'rack':
        c.width = 16; c.height = 30;
        px(1, 4, 14, 24, '#4a2e1a'); px(2, 5, 12, 22, '#5e3a20');
        for (const [x, col] of [[4, '#dfe6ee'], [8, '#c9a441'], [12, '#9fd8ff']]) { px(x - 1, 7, 2, 14, col); px(x - 2, 20, 4, 2, '#8a5a2b'); px(x - 1, 22, 2, 4, '#6e451f'); }
        break;
      case 'forgedeco':
        return sprite('forge', th);
      // ---- стихийные предметы арен ----
      case 'sakura': case 'moontree': {
        c.width = 40; c.height = 54;
        const leaf = type === 'sakura' ? ['#e8649a', '#ff9cc4', '#ffd0e4'] : ['#3e6aa8', '#6fa0d8', '#c4e4ff'];
        px(12, 50, 16, 4, 'rgba(0,0,0,0.3)');
        px(17, 30, 6, 21, '#6a3e22'); px(17, 30, 2, 21, '#8a5a32'); px(13, 46, 14, 4, '#5a3420');
        px(22, 34, 8, 3, '#6a3e22'); px(10, 36, 8, 3, '#6a3e22');
        for (const [x, y, w, h, k] of [[4, 12, 32, 20, 0], [8, 4, 24, 14, 0], [2, 18, 14, 12, 1], [24, 16, 14, 12, 1], [10, 8, 12, 8, 1], [16, 14, 10, 6, 2], [6, 22, 6, 4, 2], [28, 22, 6, 4, 2], [12, 30, 16, 6, 0]]) px(x, y, w, h, leaf[k]);
        px(4, 30, 32, 2, 'rgba(0,0,0,0.18)');
        break;
      }
      case 'lantern':
        c.width = 12; c.height = 24;
        px(1, 21, 10, 3, 'rgba(0,0,0,0.3)');
        px(4, 14, 4, 8, '#8a8296'); px(2, 20, 8, 2, '#6e6672'); px(1, 6, 10, 2, '#6e6672'); px(3, 8, 6, 6, '#3a3444'); px(4, 9, 4, 4, '#ffcf6a'); px(0, 4, 12, 2, '#8a8296'); px(4, 2, 4, 2, '#8a8296');
        break;
      case 'ruin':
        c.width = 16; c.height = 28;
        px(1, 25, 14, 3, 'rgba(0,0,0,0.3)');
        px(3, 6, 10, 20, '#7a7e96'); px(3, 6, 2, 20, '#9a9eb8'); px(11, 6, 2, 20, '#5a5e74');
        px(3, 4, 4, 2, '#7a7e96'); px(8, 2, 5, 4, '#7a7e96'); px(5, 12, 6, 1, '#5a5e74'); px(4, 18, 7, 1, '#5a5e74');
        px(2, 23, 12, 3, '#6a6e84'); px(12, 10, 2, 4, '#4f7a5a'); px(4, 20, 2, 3, '#4f7a5a');
        break;
      case 'rod':
        c.width = 10; c.height = 42;
        px(1, 39, 8, 3, 'rgba(0,0,0,0.3)');
        px(4, 6, 2, 34, '#8a8f9c'); px(4, 6, 1, 34, '#c4c9d6'); px(2, 36, 6, 4, '#4a4e5c');
        for (let y = 14; y < 34; y += 4) px(3, y, 4, 2, '#c87a3a');
        px(3, 1, 4, 5, '#ffe14a'); px(4, 0, 2, 2, '#fff7c4');
        break;
      case 'brazier':
        c.width = 18; c.height = 22;
        px(2, 19, 14, 3, 'rgba(0,0,0,0.3)');
        px(4, 12, 2, 8, '#3a3440'); px(12, 12, 2, 8, '#3a3440'); px(8, 13, 2, 7, '#3a3440');
        px(1, 8, 16, 5, '#4a4452'); px(1, 8, 16, 1, '#7a7484'); px(3, 6, 12, 2, '#2a1a14'); px(5, 6, 8, 1, '#ff6a1a');
        break;
      case 'anvil':
        c.width = 18; c.height = 14;
        px(1, 11, 16, 3, 'rgba(0,0,0,0.3)');
        px(5, 7, 8, 5, '#3e3a46'); px(3, 10, 12, 2, '#2e2a36'); px(1, 3, 16, 4, '#5a5664'); px(0, 3, 3, 2, '#5a5664'); px(1, 3, 16, 1, '#8a8696');
        break;
      case 'crystal':
        c.width = 18; c.height = 28;
        px(2, 25, 14, 3, 'rgba(0,0,0,0.3)');
        g.fillStyle = '#7a4ad8'; g.beginPath(); g.moveTo(9, 0); g.lineTo(14, 10); g.lineTo(12, 26); g.lineTo(6, 26); g.lineTo(4, 10); g.closePath(); g.fill();
        g.fillStyle = '#b48cff'; g.beginPath(); g.moveTo(9, 0); g.lineTo(4, 10); g.lineTo(9, 14); g.closePath(); g.fill();
        g.fillStyle = '#5fd3ff'; g.beginPath(); g.moveTo(3, 12); g.lineTo(6, 18); g.lineTo(5, 26); g.lineTo(1, 26); g.lineTo(0, 18); g.closePath(); g.fill();
        g.fillStyle = '#e6d6ff'; g.fillRect(8, 3, 1, 6);
        break;
      case 'starstone':
        c.width = 16; c.height = 24;
        px(1, 21, 14, 3, 'rgba(0,0,0,0.3)');
        px(4, 10, 8, 12, '#4a4078'); px(4, 10, 2, 12, '#6a5aa8'); px(2, 20, 12, 2, '#3a3060');
        break;
      case 'mirror':
        c.width = 16; c.height = 30;
        px(2, 27, 12, 3, 'rgba(0,0,0,0.3)');
        px(7, 20, 2, 8, '#c9a441'); px(4, 26, 8, 2, '#c9a441');
        g.fillStyle = '#c9a441'; g.beginPath(); g.ellipse(8, 11, 7, 10, 0, 0, U.TAU); g.fill();
        g.fillStyle = '#bfe3ff'; g.beginPath(); g.ellipse(8, 11, 5, 8, 0, 0, U.TAU); g.fill();
        px(5, 6, 2, 6, '#ffffff');
        break;
      case 'skull':
        c.width = 30; c.height = 18;
        px(2, 15, 26, 3, 'rgba(0,0,0,0.3)');
        px(4, 5, 16, 10, '#e8e0cc'); px(18, 8, 10, 6, '#e8e0cc'); px(4, 5, 16, 2, '#fffaf0'); px(8, 8, 3, 3, '#2a2420'); px(20, 12, 8, 1, '#c9c0aa');
        px(2, 2, 4, 4, '#d8d0bc'); px(1, 0, 3, 3, '#d8d0bc'); px(22, 14, 1, 2, '#fffaf0'); px(25, 14, 1, 2, '#fffaf0');
        break;
      case 'window':
        c.width = 14; c.height = 22;
        px(0, 0, 14, 22, '#2a2440'); px(2, 2, 10, 18, '#3a6ad8'); px(2, 2, 5, 9, '#d84a6a'); px(7, 11, 5, 9, '#ffcf4a'); px(7, 2, 5, 9, '#4ad8a0');
        px(6, 2, 1, 18, '#2a2440'); px(2, 10, 10, 1, '#2a2440'); px(4, 0, 6, 2, '#5a5480');
        break;
      // ---- город и земли «Пути героя»: дом (крыша по extra: red / blue / green), собор, фонтан, колодец ----
      case 'house': {
        c.width = 80; c.height = 76;
        const roof = { red: ['#b8443a', '#93332c', '#d8655a'], blue: ['#3e62a8', '#2f4d86', '#5a82c8'], green: ['#4f8a4a', '#3c6c38', '#6aa860'] }[extra] || ['#b8443a', '#93332c', '#d8655a'];
        px(4, 72, 72, 4, 'rgba(0,0,0,0.3)');
        px(8, 36, 64, 38, '#e9dcc2'); px(8, 36, 64, 2, '#f6ecd8'); px(8, 70, 64, 4, '#c9b896');
        for (const bx of [8, 38, 70]) px(bx, 36, 2, 38, '#7a4a2a');
        px(8, 52, 64, 2, '#7a4a2a');
        for (const wx of [14, 52]) { px(wx - 1, 41, 16, 11, '#7a4a2a'); px(wx, 42, 14, 9, '#bfe3ff'); px(wx + 6, 42, 2, 9, '#7a4a2a'); px(wx, 46, 14, 1, '#7a4a2a'); px(wx + 1, 43, 3, 2, '#ffffff'); }
        px(33, 55, 14, 19, '#5a3420'); px(34, 56, 12, 18, '#7a4a2a'); px(39, 56, 2, 18, '#5a3420'); px(43, 64, 2, 2, '#ffd23f'); px(31, 54, 18, 2, '#5a3420');
        for (let y = 0; y < 34; y++) {
          const half = Math.min(40, 6 + y * 1.06), x0 = Math.round(40 - half), w = Math.round(half * 2);
          px(x0, 4 + y, w, 1, (y % 4 === 3) ? roof[1] : roof[0]);
          if (y % 4 === 1) px(x0 + 1, 4 + y, w - 2, 1, roof[2]);
        }
        px(36, 2, 8, 4, roof[1]);
        px(56, 4, 8, 14, '#8a8296'); px(56, 4, 8, 2, '#a8a0b8'); px(57, 2, 6, 2, '#5d5866');
        break;
      }
      case 'church': {
        c.width = 144; c.height = 150;
        px(6, 146, 132, 4, 'rgba(0,0,0,0.3)');
        // зал
        px(14, 70, 116, 78, '#d9d2c4'); px(14, 70, 116, 3, '#ece6da'); px(14, 142, 116, 6, '#b8b0a2');
        for (let y = 76; y < 142; y += 8) px(14, y, 116, 1, '#c6bdae');
        for (const bx of [14, 36, 104, 126]) { px(bx, 70, 4, 78, '#b8b0a2'); px(bx, 70, 1, 78, '#ece6da'); }
        for (const wx of [24, 112]) { px(wx - 1, 88, 10, 34, '#6a6476'); px(wx, 90, 8, 31, '#7a6ad0'); px(wx + 3, 90, 2, 31, '#4a3a8a'); px(wx, 104, 8, 2, '#4a3a8a'); px(wx + 1, 92, 2, 6, '#c8b8ff'); }
        // крыша зала
        for (let y = 0; y < 30; y++) { const half = Math.min(62, 14 + y * 1.7), x0 = Math.round(72 - half), w = Math.round(half * 2); px(x0, 42 + y, w, 1, y % 4 === 3 ? '#2e3d6e' : '#3c4f8a'); if (y % 4 === 1) px(x0 + 2, 42 + y, w - 4, 1, '#5468a8'); }
        // башня
        px(54, 18, 36, 56, '#cfc8ba'); px(54, 18, 36, 2, '#ece6da'); px(54, 18, 3, 56, '#ece6da'); px(87, 18, 3, 56, '#a8a092');
        g.fillStyle = '#6a6476'; g.beginPath(); g.arc(72, 44, 10, 0, U.TAU); g.fill();
        g.fillStyle = '#7a6ad0'; g.beginPath(); g.arc(72, 44, 8, 0, U.TAU); g.fill();
        px(71, 36, 2, 16, '#ffd23f'); px(64, 43, 16, 2, '#ffd23f'); px(69, 41, 6, 6, '#c8b8ff');
        px(62, 58, 20, 10, '#3a3448'); px(64, 60, 16, 8, '#ffd76a');
        // шпиль со звездой
        for (let y = 0; y < 18; y++) { const half = 2 + y, x0 = 72 - half; px(x0, 2 + y, half * 2, 1, y % 3 === 2 ? '#2e3d6e' : '#3c4f8a'); }
        px(70, 0, 4, 4, '#ffd23f'); px(68, 1, 8, 2, '#ffd23f');
        // двери
        px(58, 108, 28, 40, '#3a2414'); px(60, 110, 24, 38, '#6b3f22'); px(71, 110, 2, 38, '#3a2414');
        g.fillStyle = '#3a2414'; g.beginPath(); g.arc(72, 110, 14, Math.PI, 0); g.fill();
        g.fillStyle = '#6b3f22'; g.beginPath(); g.arc(72, 110, 12, Math.PI, 0); g.fill();
        px(56, 106, 32, 2, '#ffd23f'); px(66, 126, 2, 3, '#ffd23f'); px(76, 126, 2, 3, '#ffd23f');
        px(52, 144, 40, 4, '#e6dfd2');
        break;
      }
      case 'fountain':
        c.width = 64; c.height = 52;
        px(4, 46, 56, 6, 'rgba(0,0,0,0.25)');
        g.fillStyle = '#9a9488'; g.beginPath(); g.ellipse(32, 34, 30, 15, 0, 0, U.TAU); g.fill();
        g.fillStyle = '#c9c2b2'; g.beginPath(); g.ellipse(32, 32, 30, 14, 0, 0, U.TAU); g.fill();
        g.fillStyle = '#3f86c4'; g.beginPath(); g.ellipse(32, 32, 25, 10, 0, 0, U.TAU); g.fill();
        g.fillStyle = '#6ab4ec'; g.beginPath(); g.ellipse(30, 30, 17, 6, 0, 0, U.TAU); g.fill();
        px(28, 10, 8, 22, '#c9c2b2'); px(28, 10, 2, 22, '#e6dfd2'); px(24, 8, 16, 4, '#b8b0a2');
        px(30, 2, 4, 8, '#bfe6ff'); px(26, 6, 2, 6, '#bfe6ff'); px(36, 6, 2, 6, '#bfe6ff'); px(31, 0, 2, 3, '#ffffff');
        break;
      case 'well':
        c.width = 28; c.height = 38;
        px(2, 34, 24, 4, 'rgba(0,0,0,0.25)');
        px(4, 22, 20, 14, '#8a8296'); px(4, 22, 20, 3, '#a8a0b8'); px(6, 24, 16, 3, '#2a4a6a');
        px(5, 6, 2, 17, '#6b3f22'); px(21, 6, 2, 17, '#6b3f22'); px(2, 2, 24, 5, '#93332c'); px(2, 2, 24, 1, '#d8655a'); px(12, 10, 4, 6, '#7a4a2a');
        break;
      case 'torii':
        c.width = 56; c.height = 44;
        px(8, 8, 4, 36, '#c8283a'); px(44, 8, 4, 36, '#c8283a'); px(8, 8, 1, 36, '#e85a6a'); px(44, 8, 1, 36, '#e85a6a');
        px(0, 2, 56, 4, '#2a2a34'); px(2, 6, 52, 3, '#c8283a'); px(6, 14, 44, 3, '#c8283a'); px(26, 9, 4, 5, '#c8283a');
        px(25, 9, 6, 4, '#ffcf4a');
        break;
      case 'eclipse':
        c.width = 22; c.height = 22;
        px(2, 19, 18, 3, 'rgba(0,0,0,0.3)');
        px(3, 14, 16, 6, '#3a3456'); px(3, 14, 16, 1, '#6a6496');
        g.fillStyle = '#ffcf4a'; g.beginPath(); g.arc(11, 7, 7, 0, U.TAU); g.fill();
        g.fillStyle = '#120c20'; g.beginPath(); g.arc(12, 7, 6, 0, U.TAU); g.fill();
        break;
      case 'crown':
        c.width = 20; c.height = 24;
        px(2, 21, 16, 3, 'rgba(0,0,0,0.3)');
        px(5, 12, 10, 10, '#4a4078'); px(3, 20, 14, 2, '#3a3060'); px(4, 10, 12, 2, '#6a5aa8');
        px(4, 4, 12, 5, '#ffcf4a'); px(4, 1, 2, 3, '#ffcf4a'); px(9, 0, 2, 4, '#ffcf4a'); px(14, 1, 2, 3, '#ffcf4a'); px(9, 5, 2, 2, '#d84a6a'); px(5, 6, 1, 1, '#5fd3ff'); px(14, 6, 1, 1, '#5fd3ff');
        break;
      case 'portalpad':
        c.width = 40; c.height = 22;
        g.fillStyle = '#3a3550'; g.beginPath(); g.ellipse(20, 11, 19, 10, 0, 0, U.TAU); g.fill();
        g.fillStyle = '#58507a'; g.beginPath(); g.ellipse(20, 10, 16, 8, 0, 0, U.TAU); g.fill();
        g.fillStyle = '#2b2740'; g.beginPath(); g.ellipse(20, 10, 11, 5, 0, 0, U.TAU); g.fill();
        break;
      // ---- ещё детали биомов ----
      case 'shrine':   // маленькое святилище с красной крышей (сакура)
        c.width = 18; c.height = 24;
        px(1, 21, 16, 3, 'rgba(0,0,0,0.3)');
        px(3, 10, 12, 11, '#8a5a36'); px(3, 10, 12, 2, '#a8744a'); px(6, 13, 6, 8, '#3a2418'); px(8, 15, 2, 3, '#ffcf6a');
        px(0, 6, 18, 4, '#c8303a'); px(1, 4, 16, 2, '#e04a50'); px(4, 2, 10, 2, '#c8303a'); px(0, 9, 18, 1, '#7a1a20');
        px(2, 20, 14, 2, '#6e6a7a'); px(8, 0, 2, 2, '#ffd23f');
        break;
      case 'sapling':   // молодая сакура (проходима)
        c.width = 14; c.height = 22;
        px(2, 19, 10, 3, 'rgba(0,0,0,0.22)');
        px(6, 10, 2, 11, '#6e4a2a'); px(5, 15, 1, 2, '#6e4a2a');
        px(2, 3, 10, 8, '#ffb3d0'); px(4, 1, 6, 3, '#ffc4dc'); px(1, 6, 2, 3, '#ff9cc4'); px(11, 5, 2, 3, '#ff9cc4'); px(4, 4, 2, 2, '#ffffff88');
        break;
      case 'lamppost':   // лунный фонарный столб
        c.width = 10; c.height = 40;
        px(1, 37, 8, 3, 'rgba(0,0,0,0.3)');
        px(4, 10, 2, 28, '#3a4458'); px(4, 10, 1, 28, '#5a6680'); px(2, 34, 6, 4, '#2a3244');
        px(1, 4, 8, 7, '#2a3244'); px(2, 5, 6, 5, '#9fd8ff'); px(3, 6, 4, 3, '#e8f8ff'); px(3, 2, 4, 2, '#2a3244');
        break;
      case 'rootsbig':   // корни из-под пола (проходимы)
        c.width = 22; c.height = 12;
        px(0, 9, 22, 3, 'rgba(0,0,0,0.2)');
        px(1, 6, 8, 3, '#5a3a20'); px(8, 4, 6, 3, '#6e4a2a'); px(13, 6, 8, 3, '#5a3a20'); px(4, 3, 3, 4, '#6e4a2a'); px(16, 3, 2, 4, '#6e4a2a');
        px(9, 4, 4, 1, '#8a6a3a'); px(2, 6, 4, 1, '#7a5a30');
        break;
      case 'owlstatue':
        c.width = 14; c.height = 26;
        px(1, 23, 12, 3, 'rgba(0,0,0,0.3)');
        px(2, 18, 10, 6, '#6a6e84'); px(2, 18, 10, 1, '#8a8ea6');
        px(3, 6, 8, 12, '#7a7e96'); px(3, 4, 2, 3, '#7a7e96'); px(9, 4, 2, 3, '#7a7e96'); px(3, 6, 2, 12, '#9a9eb8');
        px(4, 8, 2, 2, '#9fd8ff'); px(8, 8, 2, 2, '#9fd8ff'); px(6, 11, 2, 1, '#c9a441'); px(4, 13, 6, 4, '#6a6e84');
        break;
      case 'cannon':
        c.width = 20; c.height = 16;
        px(1, 13, 18, 3, 'rgba(0,0,0,0.3)');
        px(2, 9, 12, 5, '#6e451f'); px(3, 13, 3, 3, '#3a2418'); px(10, 13, 3, 3, '#3a2418');
        px(5, 4, 14, 6, '#3a3e4a'); px(5, 4, 14, 2, '#5a5e6a'); px(17, 3, 3, 8, '#2a2e38'); px(4, 5, 2, 4, '#2a2e38');
        break;
      case 'net':   // рыболовная сеть на полу (проходима)
        c.width = 18; c.height = 10;
        px(0, 8, 18, 2, 'rgba(0,0,0,0.18)');
        for (let x = 1; x < 17; x += 3) px(x, 1, 1, 8, '#b08a50');
        for (let y = 2; y < 9; y += 3) px(0, y, 18, 1, '#b08a50');
        px(2, 3, 2, 2, '#ffffff66'); px(13, 6, 3, 2, '#e8c070');
        break;
      case 'cauldron':
        c.width = 18; c.height = 18;
        px(1, 15, 16, 3, 'rgba(0,0,0,0.3)');
        px(3, 7, 12, 8, '#2a2a32'); px(2, 8, 14, 5, '#2a2a32'); px(3, 7, 12, 1, '#4a4a56'); px(4, 14, 2, 3, '#1a1a20'); px(12, 14, 2, 3, '#1a1a20');
        px(4, 5, 10, 3, '#ff7a2f'); px(5, 4, 8, 2, '#ffb13b'); px(7, 2, 2, 2, '#ffd23f'); px(10, 3, 1, 1, '#fff3c4');
        break;
      case 'bonepile':   // кости на полу (проходимы)
        c.width = 16; c.height = 9;
        px(1, 7, 14, 2, 'rgba(0,0,0,0.2)');
        px(1, 4, 9, 2, '#e8e0cc'); px(0, 3, 2, 4, '#e8e0cc'); px(9, 3, 2, 4, '#e8e0cc'); px(8, 1, 6, 5, '#f2ecdc'); px(9, 2, 1, 1, '#2a1d14'); px(12, 2, 1, 1, '#2a1d14');
        break;
      case 'orrery':   // астролябия (астрал)
        c.width = 18; c.height = 30;
        px(2, 27, 14, 3, 'rgba(0,0,0,0.3)');
        px(7, 16, 4, 11, '#4a4078'); px(4, 25, 10, 3, '#3a3060');
        g.strokeStyle = '#ffcf4a'; g.lineWidth = 1; g.beginPath(); g.ellipse(9, 9, 8, 3, 0.4, 0, U.TAU); g.stroke(); g.beginPath(); g.ellipse(9, 9, 3, 8, 0.4, 0, U.TAU); g.stroke();
        px(7, 7, 4, 4, '#fff3b0'); px(15, 6, 2, 2, '#9fd8ff'); px(2, 12, 2, 2, '#ff8ad8');
        break;
      case 'floatrock':   // парящий камешек со свечением (проходим)
        c.width = 12; c.height = 18;
        px(3, 16, 6, 2, 'rgba(0,0,0,0.18)');
        px(2, 3, 8, 5, th.face[0]); px(3, 2, 6, 1, th.rim); px(3, 8, 6, 2, th.face[2]); px(5, 10, 2, 1, th.face[2]);
        px(4, 4, 2, 1, th.accent);
        break;
      case 'scroll':   // свиток на стене (сакура)
        c.width = 12; c.height = 22;
        px(1, 0, 10, 2, '#6e451f'); px(2, 2, 8, 17, '#f2e6c4'); px(1, 19, 10, 2, '#6e451f');
        px(5, 5, 2, 9, '#2a1d14'); px(4, 7, 4, 1, '#2a1d14'); px(4, 11, 4, 1, '#2a1d14'); px(7, 15, 2, 2, '#c8303a');
        break;
      case 'moonsign':   // эмблема полумесяца (луна)
        c.width = 14; c.height = 16;
        px(1, 1, 12, 13, '#2a3244'); px(1, 1, 12, 1, '#5a6680');
        g.fillStyle = '#e8f8ff'; g.beginPath(); g.arc(7, 8, 5, 0, U.TAU); g.fill(); g.fillStyle = '#2a3244'; g.beginPath(); g.arc(9, 7, 4, 0, U.TAU); g.fill();
        break;
      case 'lifebuoy':   // спасательный круг (гроза)
        c.width = 14; c.height = 14;
        g.fillStyle = '#e8e0d0'; g.beginPath(); g.arc(7, 7, 6, 0, U.TAU); g.fill(); g.fillStyle = '#c8303a';
        g.beginPath(); g.moveTo(7, 7); g.arc(7, 7, 6, -0.4, 0.4); g.fill(); g.beginPath(); g.moveTo(7, 7); g.arc(7, 7, 6, Math.PI - 0.4, Math.PI + 0.4); g.fill();
        g.fillStyle = '#2a2e38'; g.beginPath(); g.arc(7, 7, 2.6, 0, U.TAU); g.fill();
        break;
      case 'warbanner':   // боевое знамя (пепел)
        c.width = 12; c.height = 26;
        px(0, 0, 12, 2, '#3a2418'); px(1, 2, 10, 18, '#7a1a1a'); px(1, 20, 4, 3, '#7a1a1a'); px(7, 20, 4, 3, '#7a1a1a');
        px(4, 6, 4, 6, '#ff8a3b'); px(5, 5, 2, 1, '#ffd23f'); px(3, 9, 6, 1, '#ffd23f'); px(1, 2, 10, 1, '#a82a2a');
        break;
      case 'wallrune':   // светящаяся руна (астрал)
        c.width = 14; c.height = 14;
        g.strokeStyle = '#d9b8ff'; g.lineWidth = 1; g.beginPath(); g.arc(7, 7, 6, 0, U.TAU); g.stroke();
        px(6, 2, 2, 10, '#fff3b0'); px(3, 6, 8, 2, '#fff3b0'); px(4, 3, 1, 1, '#d9b8ff'); px(9, 10, 1, 1, '#d9b8ff');
        break;
      // ---- детали биомов (детализация уровней) ----
      case 'stonelantern':   // каменный фонарь торо
        c.width = 14; c.height = 26;
        px(1, 23, 12, 3, 'rgba(0,0,0,0.3)');
        px(4, 14, 6, 9, '#8a8696'); px(4, 14, 2, 9, '#a8a4b4'); px(2, 21, 10, 3, '#6e6a7a');
        px(1, 6, 12, 2, '#6e6a7a'); px(3, 8, 8, 6, '#4a4656'); px(4, 9, 6, 4, '#ffcf6a'); px(5, 10, 4, 2, '#fff3c4');
        px(0, 3, 14, 3, '#8a8696'); px(0, 3, 14, 1, '#b4b0c0'); px(5, 0, 4, 3, '#8a8696');
        break;
      case 'rock':
        c.width = 16; c.height = 14;
        px(1, 11, 14, 3, 'rgba(0,0,0,0.3)');
        px(2, 5, 12, 7, th.face[1]); px(4, 3, 8, 3, th.face[0]); px(3, 4, 4, 2, th.rim); px(5, 3, 3, 1, th.rim);
        px(10, 6, 3, 5, th.face[2]); px(2, 10, 12, 2, th.face[2]); px(7, 7, 2, 1, th.face[2]);
        break;
      case 'bamboo':
        c.width = 12; c.height = 44;
        px(1, 41, 10, 3, 'rgba(0,0,0,0.25)');
        for (const [x, h] of [[2, 40], [6, 34], [9, 38]]) {
          px(x, 42 - h, 2, h, '#5f9a3a'); px(x, 42 - h, 1, h, '#8ac45a');
          for (let y = 42 - h + 6; y < 41; y += 7) px(x, y, 2, 1, '#3e6a26');
          px(x + 1, 42 - h + 3, 3, 1, '#7ab84a'); px(x - 2, 42 - h + 10, 3, 1, '#7ab84a');
        }
        break;
      case 'bush':
        c.width = 16; c.height = 13;
        px(1, 10, 14, 3, 'rgba(0,0,0,0.25)');
        px(2, 4, 12, 8, th.grass); px(4, 2, 8, 3, th.grass); px(3, 3, 4, 3, '#ffffff22');
        px(2, 10, 12, 2, 'rgba(0,0,0,0.2)'); px(5, 5, 1, 1, th.detail); px(10, 4, 1, 1, th.detail); px(8, 8, 1, 1, th.detail);
        break;
      case 'reeds':
        c.width = 12; c.height = 20;
        px(1, 17, 10, 3, 'rgba(0,0,0,0.25)');
        for (const [x, h] of [[2, 14], [5, 18], [8, 12], [10, 15]]) { px(x, 19 - h, 1, h, '#6a8a4a'); px(x, 19 - h, 1, 3, '#8a6a3a'); }
        break;
      case 'grave':
        c.width = 12; c.height = 18;
        px(1, 15, 10, 3, 'rgba(0,0,0,0.3)');
        px(2, 4, 8, 12, '#7a7e8e'); px(3, 2, 6, 2, '#7a7e8e'); px(2, 4, 2, 12, '#9a9eb0'); px(8, 4, 2, 12, '#5a5e6e');
        px(5, 6, 2, 6, '#4a4e5c'); px(4, 8, 4, 1, '#4a4e5c'); px(2, 14, 4, 2, '#4f7a5a'); px(8, 3, 2, 2, '#4f7a5a');
        break;
      case 'brokenpillar':
        c.width = 16; c.height = 18;
        px(1, 15, 14, 3, 'rgba(0,0,0,0.3)');
        px(3, 5, 10, 11, th.face[0]); px(3, 5, 2, 11, th.rim); px(11, 5, 2, 11, th.face[2]);
        px(3, 4, 3, 1, th.face[0]); px(6, 3, 4, 2, th.face[0]); px(10, 5, 3, 1, th.face[1]);
        px(1, 14, 14, 3, th.face[1]); px(13, 13, 3, 2, th.face[2]); px(0, 15, 2, 1, th.face[0]);
        break;
      case 'statue':
        c.width = 16; c.height = 36;
        px(1, 33, 14, 3, 'rgba(0,0,0,0.3)');
        px(2, 26, 12, 8, th.face[1]); px(2, 26, 12, 2, th.rim);
        px(5, 8, 6, 18, th.face[0]); px(5, 8, 2, 18, th.rim); px(3, 12, 2, 10, th.face[0]); px(11, 12, 2, 10, th.face[2]);
        px(6, 3, 4, 5, th.face[0]); px(6, 3, 2, 2, th.rim); px(12, 4, 1, 20, '#c9c4d6'); px(11, 3, 3, 2, '#c9c4d6');
        break;
      case 'anchor':
        c.width = 16; c.height = 24;
        px(1, 21, 14, 3, 'rgba(0,0,0,0.3)');
        px(7, 3, 2, 17, '#5a6070'); px(7, 3, 1, 17, '#8a90a0'); px(4, 5, 8, 2, '#5a6070'); px(6, 0, 4, 3, '#5a6070');
        px(2, 16, 2, 4, '#5a6070'); px(12, 16, 2, 4, '#5a6070'); px(3, 19, 10, 2, '#5a6070'); px(1, 14, 3, 2, '#8a90a0'); px(12, 14, 3, 2, '#8a90a0');
        px(9, 8, 4, 1, '#c8a060'); px(12, 8, 1, 6, '#c8a060');
        break;
      case 'ropecoil':
        c.width = 14; c.height = 9;
        px(1, 6, 12, 3, 'rgba(0,0,0,0.25)');
        px(2, 2, 10, 5, '#b08a50'); px(4, 3, 6, 3, '#8a6a3a'); px(5, 4, 4, 1, '#c8a060'); px(2, 2, 10, 1, '#c8a060');
        break;
      case 'weaponrack':
        c.width = 18; c.height = 24;
        px(1, 21, 16, 3, 'rgba(0,0,0,0.3)');
        px(1, 8, 16, 2, '#6e451f'); px(1, 18, 16, 2, '#6e451f'); px(2, 8, 2, 13, '#5e3a1a'); px(14, 8, 2, 13, '#5e3a1a');
        for (const x of [5, 9, 12]) { px(x, 1, 1, 18, '#c4c9d6'); px(x - 1, 14, 3, 1, '#c9a441'); px(x, 15, 1, 3, '#6e451f'); }
        break;
      case 'skullpile':
        c.width = 16; c.height = 12;
        px(1, 9, 14, 3, 'rgba(0,0,0,0.3)');
        px(2, 7, 12, 3, '#cfc6b0'); px(3, 4, 4, 4, '#e8e0cc'); px(9, 4, 4, 4, '#e8e0cc'); px(6, 2, 4, 4, '#f2ecdc');
        px(4, 5, 1, 1, '#2a1d14'); px(6, 5, 1, 1, '#2a1d14'); px(10, 5, 1, 1, '#2a1d14'); px(12, 5, 1, 1, '#2a1d14'); px(7, 3, 1, 1, '#2a1d14'); px(9, 3, 1, 1, '#2a1d14');
        break;
      case 'candles':
        c.width = 12; c.height = 12;
        px(1, 10, 10, 2, 'rgba(0,0,0,0.25)');
        for (const [x, h] of [[2, 5], [5, 8], [8, 6]]) { px(x, 11 - h, 2, h, '#f2e6c4'); px(x, 11 - h, 1, h, '#fff8e0'); px(x, 9 - h, 2, 2, '#ffb13b'); px(x, 8 - h, 1, 1, '#fff3c4'); }
        break;
      case 'shardlet':
        c.width = 10; c.height = 16;
        px(1, 13, 8, 3, 'rgba(0,0,0,0.25)');
        px(3, 4, 4, 10, th.accent); px(4, 1, 2, 3, th.accent); px(3, 4, 1, 10, '#ffffff99'); px(6, 6, 1, 7, 'rgba(0,0,0,0.25)');
        px(1, 9, 2, 5, th.accent); px(7, 10, 2, 4, th.accent);
        break;
      case 'mushtall':
        c.width = 12; c.height = 16;
        px(1, 13, 10, 3, 'rgba(0,0,0,0.25)');
        px(5, 7, 2, 7, '#d9f0ff'); px(1, 3, 10, 4, '#5fd3ff'); px(3, 2, 6, 1, '#5fd3ff'); px(2, 3, 3, 1, '#bff3ff'); px(4, 4, 1, 1, '#ffffff'); px(8, 5, 1, 1, '#ffffff');
        break;
      case 'vines':   // лианы на стене
        c.width = 16; c.height = 26;
        for (const [x, h] of [[2, 18], [6, 24], [10, 14], [13, 20]]) { px(x, 0, 1, h, '#4a7a3a'); for (let y = 3; y < h; y += 4) px(x + (y % 8 ? 1 : -1), y, 2, 1, '#6aa04a'); }
        px(5, 10, 2, 2, th.detail); px(12, 6, 2, 2, th.detail);
        break;
      case 'chainwall':   // цепи на стене
        c.width = 12; c.height = 26;
        for (const x of [3, 8]) for (let y = 0; y < 22; y += 4) { px(x, y, 2, 3, '#5a5e6a'); px(x, y, 1, 1, '#8a8e9a'); }
        px(2, 22, 9, 3, '#3a3e4a'); px(3, 23, 7, 1, '#6a6e7a');
        break;
      default: return null;
    }
    return (cache[key] = c);
  }

  // Список динамического декора уровня в мировых координатах (y — точка опоры для сортировки).
  function decor(nav, themeKey) {
    const P = nav.proc, th = theme(themeKey), T = P.T, out = [];
    for (const d of P.deco) {
      if (d.station || d.type === 'rug' || d.type === 'dais' || d.type === 'fireplace_part' || d.type === 'forgedeco_part' || d.type === 'crystalbase') continue;
      const code = sprite(d.type, th, d.type === 'crackwall' && d.side === 'n' ? 'n' : d.type === 'house' ? (d.color || 'red') : ''), sz = !code && ART_SIZE[d.type];
      if (!code && !sz) continue;
      const img = code || { width: sz[0], height: sz[1] };   // только нарисованный (лобби): размер из ART_SIZE, без спрайта кода
      const s = T / TP * (d.type === 'church' ? 0.8 : 1);   // 2 мировых px на пиксель (собор — чуть мельче, чтобы у дверей был виден целиком)
      if (d.gate) out.push({ kind: 'decor', type: d.type, wall: true, img, x: (d.tx + 0.5) * T, y: (d.ty + 1) * T, dw: img.width * s, dh: img.height * s, ax: 0.5, ay: 1, th });
      else if (d.wall) out.push({ kind: 'decor', type: d.type, wall: true, img, x: (d.tx + 0.5) * T, y: (d.ty + 1) * T - 1, dw: img.width * s, dh: img.height * s, ax: 0.5, ay: d.type === 'torch' ? 0.75 : 0.8, torch: d.type === 'torch', th });
      else if (d.type === 'portalpad') out.push({ kind: 'decor', type: d.type, flat: true, img, x: (d.tx + 0.5) * T, y: (d.ty + 0.5) * T, dw: img.width * s, dh: img.height * s, ax: 0.5, ay: 0.5, th });
      else if (d.type === 'pedestal') out.push({ kind: 'decor', type: d.type, flat: true, img, x: (d.tx + 0.5) * T, y: (d.ty + 0.5) * T + 2, dw: img.width * s, dh: img.height * s, ax: 0.5, ay: 0.55, th });
      else out.push({ kind: 'decor', type: d.type, img, x: (d.tx + 0.5) * T + (d.type === 'fireplace' || d.type === 'forgedeco' ? T : 0), y: (d.ty + 1) * T - 2, dw: img.width * s, dh: img.height * s, ax: 0.5, ay: 0.95, th, text: d.text || null, arrow: d.arrow || '' });
      const art = decorArt(d.type === 'house' ? 'house_' + (d.color || 'red') : d.type, themeKey);   // дом: картинка по цвету крыши
      if (art) out[out.length - 1].art = art;
      if (!code) out[out.length - 1].img = null;
      if (d.breakable) out[out.length - 1].src = d;   // разрушаемый: рендер прячет разбитый и качает задетый
    }
    // перелив лавы — поверх карты каждый кадр
    if (P.ground) for (let y = 0; y < P.th; y++) for (let x = 0; x < P.tw; x++) {
      const v = P.ground[y * P.tw + x];
      if (v === 1) out.push({ kind: 'decor', type: 'lavaglow', flat: true, x: x * T, y: y * T, ph: hash(x, y, 90) * 6, T });
      else if (v === 6 && hash(x, y, 91) < 0.6) out.push({ kind: 'decor', type: 'poisonbub', flat: true, x: x * T, y: y * T, ph: hash(x, y, 92) * 6, T });
      else if (v >= 7 && v <= 10) out.push({ kind: 'decor', type: 'convbelt', flat: true, x: x * T, y: y * T, v, T });
    }
    return out;
  }

  // Свечение источника света: радиальный градиент рисуется один раз на маленький холст (по цвету)
  // и дальше выводится одним drawImage — градиенты каждый кадр заметно нагружают телефон.
  const glowCache = {};
  // Свет и свечение можно выключить в настройках (слабые устройства): тогда glow ничего не рисует.
  let LIGHT = true;
  const setLight = (on) => { LIGHT = on !== false; };
  function glow(g, x, y, R, rgb, a) {
    if (!LIGHT) return;
    let c = glowCache[rgb];
    if (!c) {
      c = document.createElement('canvas'); c.width = c.height = 64;
      const q = c.getContext('2d'), grd = q.createRadialGradient(32, 32, 1, 32, 32, 32);
      grd.addColorStop(0, 'rgba(' + rgb + ',1)'); grd.addColorStop(1, 'rgba(' + rgb + ',0)');
      q.fillStyle = grd; q.fillRect(0, 0, 64, 64);
      glowCache[rgb] = c;
    }
    g.save(); g.globalCompositeOperation = 'lighter'; g.globalAlpha = Math.max(0, Math.min(1, a)); g.imageSmoothingEnabled = true;
    g.drawImage(c, x - R, y - R, R * 2, R * 2);
    g.restore();
  }
  const rgbOf = (hex) => { const n = parseInt(hex.slice(1), 16); return ((n >> 16) & 255) + ',' + ((n >> 8) & 255) + ',' + (n & 255); };

  // Рисование одного декора (вызывается рендером в общей сортировке по Y).
  function drawDecor(g, d, t) {
    if (d.type === 'poisonbub') {   // пузыри яда поднимаются и лопаются
      for (let i = 0; i < 2; i++) {
        const k = (t * 0.7 + d.ph + i * 0.5) % 1, bx = d.x + 6 + ((d.ph * 37 + i * 13) % 18), by = d.y + d.T - 7 - k * 12;
        g.fillStyle = 'rgba(200,255,120,' + (0.85 - k * 0.85) + ')'; g.fillRect(bx, by, 3 + (k > 0.8 ? 1 : 0), 3);
      }
      return;
    }
    if (d.type === 'convbelt') {   // жёлтые стрелки бегут по ходу ленты
      const dir = [[1, 0], [-1, 0], [0, 1], [0, -1]][d.v - 7], cx = d.x + d.T / 2, cy = d.y + d.T / 2;
      g.save(); g.translate(cx, cy); g.rotate(Math.atan2(dir[1], dir[0]));
      g.strokeStyle = 'rgba(255,210,63,0.75)'; g.lineWidth = 2.5;
      for (let i = 0; i < 2; i++) { const ox = ((t * 48 + i * 16) % 32) - 16; g.beginPath(); g.moveTo(ox - 4, -6); g.lineTo(ox + 2, 0); g.lineTo(ox - 4, 6); g.stroke(); }
      g.restore();
      return;
    }
    if (d.type === 'lavaglow') {
      const k = 0.5 + Math.sin(t * 2.2 + d.ph) * 0.5;
      g.save(); g.globalCompositeOperation = 'lighter';
      g.fillStyle = 'rgba(255,120,30,' + (0.08 + k * 0.14) + ')'; g.fillRect(d.x, d.y, d.T, d.T);
      if (Math.sin(t * 1.3 + d.ph * 3) > 0.92) { g.fillStyle = 'rgba(255,220,120,0.8)'; g.fillRect(d.x + 10 + (d.ph * 7) % 12, d.y + 12, 4, 4); }
      g.restore();
      return;
    }
    const art = d.art && SA.Assets && SA.Assets.get && SA.Assets.get(d.art);
    if (art) {   // нарисованный — крупнее спрайта кода: уменьшается со сглаживанием
      const sm = g.imageSmoothingEnabled;
      g.imageSmoothingEnabled = true;
      g.drawImage(art, Math.round(d.x - d.dw * d.ax), Math.round(d.y - d.dh * d.ay), d.dw, d.dh);
      g.imageSmoothingEnabled = sm;
    } else if (d.img) g.drawImage(d.img, Math.round(d.x - d.dw * d.ax), Math.round(d.y - d.dh * d.ay), d.dw, d.dh);
    else return;   // нарисованный предмет ещё не загрузился
    const top = d.y - d.dh * d.ay;
    if (d.type === 'fest_pumpkin' || d.type === 'fest_lanternpost' || d.type === 'fest_tree') {   // праздничные огоньки
      const fl = Math.sin(t * 9 + d.x) * 0.5 + 0.5, top = d.y - d.dh * d.ay;
      const at = d.type === 'fest_pumpkin' ? [d.x, top + d.dh * 0.5, 22] : d.type === 'fest_lanternpost' ? [d.x + 6, top + d.dh * 0.45, 30] : [d.x, top + 4, 26];
      glow(g, at[0], at[1], at[2], d.type === 'fest_tree' ? '255,230,120' : '255,170,70', 0.3 + fl * 0.15);
    }
    if (d.type === 'brazier' || d.type === 'lantern' || d.type === 'crystal' || d.type === 'starstone' || d.type === 'rod' || d.type === 'stonelantern' || d.type === 'candles' || d.type === 'mushtall' || d.type === 'shardlet' || d.type === 'lamppost' || d.type === 'cauldron' || d.type === 'orrery') {
      const fl = Math.sin(t * 11 + d.x) * 0.5 + 0.5;
      const col = { brazier: '255,140,50', lantern: '255,207,106', crystal: '180,140,255', starstone: '255,243,176', rod: '255,240,140', stonelantern: '255,207,106', candles: '255,190,90', mushtall: '95,211,255', shardlet: '200,170,255', lamppost: '159,216,255', cauldron: '255,140,50', orrery: '255,243,176' }[d.type];
      const fx = d.x, fy = d.type === 'brazier' ? top + 10 : d.type === 'lantern' ? top + 22 : d.type === 'stonelantern' ? top + 20 : d.type === 'rod' ? top + 4 : d.type === 'lamppost' ? top + 14 : d.type === 'cauldron' ? top + 8 : d.type === 'orrery' ? top + 18 : top + 6;
      const R = { brazier: 52, lantern: 34, crystal: 44, starstone: 30, rod: 16 + fl * 10, stonelantern: 30, candles: 20, mushtall: 18, shardlet: 16, lamppost: 44, cauldron: 34, orrery: 30 }[d.type];
      glow(g, fx, fy, R, col, 0.35 + fl * 0.15);
      if (d.type === 'brazier') { g.fillStyle = '#ff6a1a'; g.fillRect(fx - 9, fy - 12 - fl * 3, 18, 12 + fl * 3); g.fillStyle = '#ffd23f'; g.fillRect(fx - 5, fy - 9 - fl * 2, 10, 9); g.fillStyle = '#fff3c4'; g.fillRect(fx - 2, fy - 4, 4, 4); }
      if (d.type === 'starstone') { const s = 5 + fl * 3; g.fillStyle = '#fff3b0'; g.fillRect(fx - s, fy - 1, s * 2, 2); g.fillRect(fx - 1, fy - s, 2, s * 2); g.fillStyle = '#ffffff'; g.fillRect(fx - 2, fy - 2, 4, 4); }
      if (d.type === 'rod' && Math.sin(t * 7 + d.y) > 0.85) { g.strokeStyle = '#fff59a'; g.lineWidth = 1.5; g.beginPath(); g.moveTo(fx, fy); g.lineTo(fx + (Math.random() - 0.5) * 16, fy - 10); g.lineTo(fx + (Math.random() - 0.5) * 12, fy - 18); g.stroke(); }
    }
    if (d.torch) {
      const fl = Math.sin(t * 13 + d.x) * 0.5 + Math.sin(t * 7.3 + d.y) * 0.5;
      const fx = d.x, fy = d.y - d.dh * 0.75 + 4;
      glow(g, fx, fy, 46 + fl * 5, rgbOf(d.th.torch), 0.42);
      g.fillStyle = d.th.torch; g.fillRect(fx - 3, fy - 6 - fl, 6, 7 + fl);
      g.fillStyle = '#fff3c4'; g.fillRect(fx - 1.5, fy - 3 - fl * 0.5, 3, 4);
    }
    if (d.type === 'fireplace') {
      const fl = Math.sin(t * 11) * 2;
      const fx = d.x, fy = d.y - 14;
      glow(g, fx, fy, 70, '255,150,60', 0.45);
      g.fillStyle = '#ff8a3b'; g.fillRect(fx - 16, fy - 10 - fl, 32, 14 + fl);
      g.fillStyle = '#ffd23f'; g.fillRect(fx - 9, fy - 6 - fl, 18, 10 + fl);
      g.fillStyle = '#fff3c4'; g.fillRect(fx - 4, fy - 2, 8, 6);
    }
  }
  function hexA(hex, a) {
    const n = parseInt(hex.slice(1), 16);
    return 'rgba(' + ((n >> 16) & 255) + ',' + ((n >> 8) & 255) + ',' + (n & 255) + ',' + a + ')';
  }

  return { build, decor, drawDecor, sprite, theme, THEMES, hash, TP, glow, setLight, TILESET_SRC: Object.values(TILESET).map((t) => t.src), DECOR_SRC, OBJ_SRC, objArt, drawObj };
})();
