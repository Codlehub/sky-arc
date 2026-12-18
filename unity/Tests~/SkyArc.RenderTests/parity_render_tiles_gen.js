// Эталон паритета рендера, часть 1: тайлы, иконки, картинки (src/render/tiles.js, src/ui/icons.js, src/render/assets.js).
// Запускает настоящие файлы игры в node и пишет parity_render_tiles.json: по каждому сценарию — журнал вызовов canvas
// (число строк, SHA-1, первые строки). Проверяющая сторона — ParityRenderTiles.cs (команда tiles).
//   node parity_render_tiles_gen.js            пересчитать эталон (нужно только при изменении JS или данных)
//   node parity_render_tiles_gen.js --dump N   полный журнал сценария N → parity_render_tiles.dump.N.log
//   node parity_render_tiles_gen.js --list     список сценариев
//   node parity_render_tiles_gen.js --coverage какие блоки tiles.js / icons.js / assets.js сценарии не выполнили
const fs = require('fs'), path = require('path');
const L = require('./render_parity_lib.js');
const S = L.S;

const W = L.createWorld({
  core: ['util', 'data', 'nav', 'procgen'],
  render: ['src/render/assets.js', 'src/render/tiles.js', 'src/ui/icons.js'],
  init(W) { W.SA.UIIcons.init(W.D); W.SA.Assets.preload(W.D); },   // с подставным Image все спрайты и иконки «загружены» сразу
});
const SA = W.SA, U = W.U, D = W.D;

// ---------- карты ----------
// Опции данжа — как в Game.procNav (src/core/game.js): 3–5 боевых комнат, автомат, переплавильня, случайные особые комнаты.
function procOpts(lv, o, seed) {
  const rng = new U.RNG(seed * 7 + 3);
  const combat = o.mode === 'abyss' ? 6 : o.mode === 'rush' ? 1 : U.clamp((lv.rooms ? lv.rooms.length : 2) + 1, 3, 5);
  const specials = o.mode === 'rush' ? [] : ['shop', 'forge'];
  if (o.mode !== 'rush' && ((o.stashRooms && o.stashRooms.length) || rng.chance(0.4))) specials.push('chest');
  if (o.mode !== 'abyss' && o.mode !== 'rush') {
    if (rng.chance(0.55)) specials.push('statue');
    if (rng.chance(0.35)) specials.push('merchant');
    if (rng.chance(0.45)) specials.push('trial');
    if (rng.chance(0.35)) specials.push('secret');
    if (rng.chance(0.5)) specials.push('event');
    if (rng.chance(0.3)) specials.push('camp');
    if (rng.chance(0.3)) specials.push('stable');
  }
  return { kind: 'dungeon', seed, combat, specials, floor: lv.floor, level: o.baseLevelId || lv.id };
}
function makeNav(m) {
  if (m.kind === 'town') return new SA.NavGrid(SA.ProcGen.town());
  return new SA.NavGrid(m.kind === 'lobby' ? SA.ProcGen.lobby({ season: m.season, town: m.town })
    : SA.ProcGen.dungeon({ seed: m.seed, combat: m.combat, specials: m.specials, floor: m.floor, level: m.level }));
}
// Искусственная правка карты (одинаково с ParityRenderTiles.Mutate): все виды поверхностей на полу, все виды наземных
// деталей и все виды спрайтов декора — чтобы выполнить ветки, которых нет на обычных картах выбранных зёрен.
function mutate(nav, mut) {
  const P = nav.proc, G = SA.ProcGen, T = SA.Tiles;
  if (mut.ground) {
    if (!P.ground) P.ground = new Uint8Array(P.tw * P.th);
    for (let y = 0; y < P.th; y++) for (let x = 0; x < P.tw; x++) { const i = y * P.tw + x; if (P.tiles[i] === G.FLOOR) P.ground[i] = Math.floor(T.hash(x, y, 777) * 11); }
  }
  let nf = 0, np = 0;
  for (const d of P.deco) {
    if (d.flat) { if (mut.decals) d.type = mut.decals[nf++ % mut.decals.length]; }
    else if (!d.station && d.type !== 'rug' && d.type !== 'dais' && mut.types) d.type = mut.types[np++ % mut.types.length];
  }
}
const imgName = (o) => (o ? o.__name + ' ' + (o.naturalWidth || o.width) + 'x' + (o.naturalHeight || o.height) : 'null');

// ---------- операции (то же самое делает ParityRenderTiles.cs) ----------
const ops = {
  themes(sc) {
    const T = SA.Tiles;
    W.data('TP=' + T.TP + ' keys=' + Object.keys(T.THEMES).join(','));
    for (const k of sc.keys) {
      const th = T.theme(k);
      W.data('theme ' + k + ' ' + [th.name, th.floor.join('/'), th.seam, th.face.join('/'), th.top, th.rim, th.void, th.voidDot, th.accent, th.grass, th.detail, th.torch].join(' '));
    }
    for (let i = 0; i < sc.n; i++) {
      const x = (i * 37) % 211 - 5, y = (i * 91) % 173 - 3, s = [0, 1, 9, 60, 151, 777][i % 6];
      const h = s ? T.hash(x, y, s) : T.hash(x, y);
      W.data('hash ' + x + ' ' + y + ' ' + s + ' = ' + Math.round(h * 4294967296));
    }
  },
  build(sc) {
    const nav = makeNav(sc.map);
    if (sc.mut) mutate(nav, sc.mut);
    const c = SA.Tiles.build(nav, sc.key);
    W.data('map ' + c.__name + ' ' + c.width + 'x' + c.height + ' deco=' + nav.proc.deco.length + ' rooms=' + nav.rooms.length);
  },
  decor(sc) {
    const nav = makeNav(sc.map);
    if (sc.mut) mutate(nav, sc.mut);
    const T = SA.Tiles, P = nav.proc, list = T.decor(nav, sc.key);
    W.data('decor n=' + list.length);
    list.forEach((d, i) => W.data('decor ' + i + ' kind=' + d.kind + ' type=' + d.type + ' wall=' + !!d.wall + ' flat=' + !!d.flat + ' torch=' + !!d.torch +
      ' img=' + (d.img ? d.img.__name + ':' + d.img.width + 'x' + d.img.height : 'null') + ' x=' + S(d.x) + ' y=' + S(d.y) + ' dw=' + S(d.dw || 0) + ' dh=' + S(d.dh || 0) +
      ' ax=' + S(d.ax || 0) + ' ay=' + S(d.ay || 0) + ' th=' + (d.th ? d.th.name : 'null') + ' text=' + S(d.text) + ' arrow=' + S(d.arrow) +
      ' src=' + (d.src ? P.deco.indexOf(d.src) : -1) + ' ph=' + S(d.ph || 0) + ' T=' + S(d.T || 0) + ' v=' + S(d.v || 0)));
    const g = W.newCanvas().getContext('2d');
    for (const t of sc.times) { W.data('t=' + S(t)); for (const d of list) T.drawDecor(g, d, t); }
  },
  sprites(sc) {
    const T = SA.Tiles, th = T.theme(sc.key);
    W.data('theme ' + th.name);
    for (const [type, extra] of sc.list) {
      const a = extra === null ? T.sprite(type, th) : T.sprite(type, th, extra);
      W.data('sprite ' + type + '|' + S(extra) + ' -> ' + (a ? a.__name + ' ' + a.width + 'x' + a.height : 'null'));
      const b = extra === null ? T.sprite(type, th) : T.sprite(type, th, extra);
      W.data('again same=' + (a === b) + ' ' + (b ? b.__name : 'null'));
    }
  },
  glow(sc) {
    const g = W.newCanvas().getContext('2d');
    for (const [x, y, R, rgb, a] of sc.calls) SA.Tiles.glow(g, x, y, R, rgb, a);
  },
  icons(sc) {
    const I = SA.UIIcons;
    for (const id of sc.ids) {
      const a = I.iconFor(id);
      W.data('icon ' + id + ' -> ' + imgName(a));
      const b = I.iconFor(id);
      W.data('again same=' + (a === b));
      if (sc.html) {   // html(id) → в C# Image(id) и GlowColor(id)
        const h = I.html(id), src = /src="([^"]*)"/.exec(h)[1], glow = /drop-shadow\(0 0 4px ([^)]*)\)/.exec(h);
        W.data('html ' + id + ' src=' + src.replace(/^data:/, '') + ' glow=' + (glow ? glow[1] : 'null'));
      }
    }
  },
  frames(sc) {
    const A = SA.Assets;
    const line = (fr) => (fr ? 'img=' + imgName(fr.img) + ' w=' + S(fr.w) + ' h=' + S(fr.h) + ' pivot=' + JSON.stringify(fr.pivot) + ' flip=' + fr.flip + ' single=' + fr.single +
      ' gear=' + JSON.stringify(fr.gear) + ' gearClip=' + JSON.stringify(fr.gearClip) : 'null');
    for (const key of sc.keys) for (const dir of sc.dirs) for (const tint of sc.tints) W.data('frame ' + key + ' ' + dir + ' ' + S(tint) + ' -> ' + line(A.frame(key, dir, tint)));
    // силуэты: каждый кадр «вниз», второй вызов — из кэша; затем силуэт перекрашенной копии (canvas)
    for (const key of sc.keys) {
      const fr = A.frame(key, 'down');
      if (!fr) { W.data('sil ' + key + ' null'); continue; }
      const a = A.silhouette(fr.img), b = A.silhouette(fr.img);
      W.data('sil ' + key + ' ' + imgName(a) + ' same=' + (a === b));
    }
    for (const key of sc.keys.slice(0, 3)) {
      const fr = A.frame(key, 'left', sc.tints[sc.tints.length - 1]);
      if (!fr) { W.data('silTint ' + key + ' null'); continue; }
      const a = A.silhouette(fr.img), b = A.silhouette(fr.img);
      W.data('silTint ' + key + ' ' + imgName(a) + ' same=' + (a === b));
    }
  },
  maps(sc) {
    const A = SA.Assets;
    W.quiet = true;
    for (const n of sc.names) A.loadMap(n);   // в браузере карты грузятся заранее (main.js); в C# — при первом обращении
    W.quiet = !!sc.noImages;
    W.data('mapSrc ' + A.mapSrc('hub'));
    for (const n of sc.names) for (const f of sc.filters) {
      const a = A.mapImage(n, f), b = A.mapImage(n, f);
      W.data('map ' + n + ' ' + S(f) + ' -> ' + imgName(a) + ' same=' + (a === b));
    }
    for (const k of sc.icons) W.data('icon ' + k + ' -> ' + imgName(A.icon(k)));
  },
  async anims(sc) {
    const A = SA.Assets;
    // в браузере атлас грузится асинхронно: первый вызов anim даёт null; ждём загрузку и спрашиваем снова
    const anim = async (key, tint) => { let r = A.anim(key, tint); if (!r && A.hasAnim(key)) { await W.tick(); await W.tick(); r = A.anim(key, tint); } return r; };
    const line = (r, key) => (r ? 'img=' + imgName(r.img) + ' def=' + (r.def === D.anims[key]) + ' clips=' + Object.keys(r.def.clips).length : 'null');
    for (const key of sc.keys) {
      W.data('hasAnim ' + key + ' ' + A.hasAnim(key));
      W.data('anim ' + key + ' -> ' + line(await anim(key, null), key));
      for (const tint of sc.tints) {
        const b = await anim(key, tint), c = await anim(key, tint);
        W.data('anim ' + key + ' ' + tint + ' -> ' + line(b, key) + ' sameImg=' + (!!b && !!c && b.img === c.img));
      }
    }
    for (const key of sc.keys) {
      const a = D.anims[key];
      if (!a) continue;
      W.data('def ' + key + ' src=' + a.src.join('|') + ' ppu=' + S(a.ppu) + ' h=' + S(a.h));
      for (const cn in a.clips) {
        const c = a.clips[cn];
        let sum = 0;
        for (const f of c.frames) for (const v of f) sum += v;
        W.data('clip ' + key + '.' + cn + ' fps=' + S(c.fps) + ' n=' + c.frames.length + ' len=' + (c.frames[0] || []).length + ' sum=' + S(sum) + ' loop=' + !!c.loop + ' hw=' + !!c.hw + ' faces=' + S(c.faces));
      }
    }
    // выгрузка: остаются только атласы из keep; у остальных перекрашенные копии создаются заново
    A.releaseAnims(new Set(sc.keep));
    for (const key of sc.keys) if (A.hasAnim(key)) W.data('released ' + key + ' ' + (sc.noImages ? 'n/a' : A.get(D.anims[key].src[0]) ? 'no' : 'yes'));
    for (const key of sc.keys) for (const tint of sc.tints) W.data('anim2 ' + key + ' ' + tint + ' -> ' + line(await anim(key, tint), key));
  },
};

// ---------- сценарии ----------
const src = fs.readFileSync(path.join(L.ROOT, 'src/render/tiles.js'), 'utf8');
const cut = (a, b) => src.slice(src.indexOf(a), src.indexOf(b));
const uniq = (a) => [...new Set(a)];
// все виды спрайтов — метки case внутри функции sprite; все виды наземных деталей — ключи DECALS
const SPRITES = uniq([...cut('function sprite(', '// Список динамического декора').matchAll(/case '([^']+)'/g)].map((m) => m[1]));
const DECALS = uniq([...cut('const DECALS = {', 'function rug(').matchAll(/^\s{4}(\w+): \(g/gm)].map((m) => m[1]));
const ALL_SPECIALS = ['shop', 'forge', 'chest', 'statue', 'merchant', 'trial', 'secret', 'event', 'camp', 'stable'];
const TIMES = [0, 0.4, 1.7, 13.37, 127.05], TIMES_MUT = [0, 0.13, 0.4, 0.77, 1.7, 2.9, 13.37, 44.4, 127.05, 600.01];
const scenarios = [];
const add = (sc) => scenarios.push(sc);

add({ name: 'палитры и hash', op: 'themes', keys: [1, 2, 3, 4, 5, 'lobby', 'town', 0, 6, 99], n: 900 });
const spriteList = [];
for (const t of SPRITES) { spriteList.push([t, null]); if (t === 'crackwall') { spriteList.push([t, 'n']); spriteList.push([t, '']); } }
spriteList.push(['pillar', ''], ['нет_такого', null], ['petals', ''], ['house', 'blue'], ['house', 'green'], ['house', 'red']);
for (const key of [1, 2, 3, 4, 5, 'lobby', 'town', 9]) add({ name: 'спрайты декора, палитра ' + key, op: 'sprites', key, list: spriteList });
add({ name: 'glow', op: 'glow', calls: [[100, 80, 40, '255,140,50', 0.5], [10.5, -3.25, 12, '255,140,50', 0.35], [0, 0, 70, '95,211,255', 1.4], [5, 6, 7.5, '95,211,255', -0.2],
  [300, 200, 0, '1,2,3', 0], [64, 64, 33.333, '255,243,176', 0.4999], [1, 1, 1, '255,140,50', 1]] });

const dungeons = [];
for (let f = 1; f <= 5; f++) {
  const lv = D.floors[f - 1].levels;
  [[lv[0], 1 + f], [lv[2], 31337 + f * 11], [lv[4], 900000 + f * 7]].forEach(([l, seed]) => dungeons.push(['сюжет ' + l.id + ' seed ' + seed, procOpts(l, { mode: 'story' }, seed), f]));
  dungeons.push(['все особые комнаты, этаж ' + f, { kind: 'dungeon', seed: 500 + f, combat: 5, specials: ALL_SPECIALS, floor: f, level: lv[1].id }, f]);
}
dungeons.push(['Бездна на 2.3', procOpts(D.levels['2.3'], { mode: 'abyss' }, 777001), 2]);
dungeons.push(['Бездна на 4.4', procOpts(D.levels['4.4'], { mode: 'abyss', stashRooms: ['x'] }, 424242), 4]);
dungeons.push(['«Только боссы» на 3.5', procOpts(D.levels['3.5'], { mode: 'rush' }, 31), 3]);
dungeons.push(['«Только боссы» на 5.5', procOpts(D.levels['5.5'], { mode: 'rush' }, 99999), 5]);
dungeons.push(['«Только боссы» на 1.2 (уровень-основа 1.5)', procOpts(D.levels['1.2'], { mode: 'rush', baseLevelId: '1.5' }, 5), 1]);
for (const [name, map, key] of dungeons) {
  add({ name: 'build: ' + name, op: 'build', map, key });
  add({ name: 'decor: ' + name, op: 'decor', map, key, times: TIMES });
}
// палитра не от этажа карты
add({ name: 'build: данж этажа 3 в палитре 9 (нет такой)', op: 'build', map: dungeons[9][1], key: 9 });
add({ name: 'build: данж этажа 2 в палитре лобби', op: 'build', map: dungeons[4][1], key: 'lobby' });
// искусственные карты: все поверхности, все наземные детали, все спрайты
const MUT = { ground: true, decals: DECALS.concat(['нет_такой']), types: SPRITES.concat(['нет_такого']) };
for (const key of [1, 2, 3, 4, 5, 9]) {
  const map = { kind: 'dungeon', seed: 8800 + key, combat: 4, specials: ALL_SPECIALS, floor: key <= 5 ? key : 1, level: (key <= 5 ? key : 1) + '.3' };
  add({ name: 'build: искусственная карта, палитра ' + key, op: 'build', map, key, mut: MUT });
  add({ name: 'decor: искусственная карта, палитра ' + key, op: 'decor', map, key, mut: MUT, times: TIMES_MUT, rngSeed: 100 + key });
}
for (const season of [null, 'autumn', 'winter', 'spring', 'summer']) for (const town of [true, false]) {
  const map = { kind: 'lobby', season, town }, name = 'лобби, праздник ' + (season || 'нет') + ', город ' + (town ? 'открыт' : 'закрыт');
  add({ name: 'build: ' + name, op: 'build', map, key: 'lobby' });
  add({ name: 'decor: ' + name, op: 'decor', map, key: 'lobby', times: TIMES });
}
// город (улица: трава, дорожки, клумбы, дома)
add({ name: 'build: город', op: 'build', map: { kind: 'town' }, key: 'town' });
add({ name: 'decor: город', op: 'decor', map: { kind: 'town' }, key: 'town', times: TIMES });
add({ name: 'build: искусственное лобби', op: 'build', map: { kind: 'lobby', season: 'winter', town: true }, key: 'lobby', mut: MUT });
add({ name: 'decor: искусственное лобби', op: 'decor', map: { kind: 'lobby', season: 'winter', town: true }, key: 'lobby', mut: MUT, times: TIMES_MUT });

// иконки: все предметы и навыки из данных
const itemIds = uniq([].concat(Object.keys(D.weapons), Object.keys(D.armor), Object.keys(D.consumables), Object.keys(D.materials), Object.keys(D.pickups), Object.keys(D.seeds), Object.keys(D.skills), ['нет_такого', '']));
add({ name: 'иконки: iconFor для всех предметов и навыков', op: 'icons', ids: itemIds, html: true });
add({ name: 'иконки: все процедурные (картинок нет)', op: 'icons', ids: itemIds, noImages: true });

// картинки
const tints = uniq(Object.keys(D.sys.skins || {}).map((k) => D.sys.skins[k].filter).filter(Boolean)).slice(0, 2);
while (tints.length < 2) tints.push(['hue-rotate(90deg) saturate(1.4)', 'brightness(0.7) sepia(0.4)'][tints.length]);
const spriteKeys = Object.keys(D.sprites).concat(['нет_такого']);
add({ name: 'Assets.frame: все спрайты и направления, силуэты', op: 'frames', keys: spriteKeys, dirs: ['down', 'up', 'left', 'right', 'нет'], tints: [null].concat(tints) });
add({ name: 'Assets.frame: картинок нет', op: 'frames', keys: spriteKeys.slice(0, 6).concat(['нет_такого']), dirs: ['down', 'left'], tints: [null, tints[0]], noImages: true });
const mapNames = uniq(Object.keys(D.maps).concat(['hub', 'moon', 'нет_такой']));
add({ name: 'Assets.mapImage и Assets.icon', op: 'maps', names: mapNames, filters: [null, '', 'hue-rotate(40deg) saturate(0.8)', tints[0]], icons: Object.keys(D.icons).concat(['нет_такой']) });
add({ name: 'Assets.mapImage и Assets.icon: картинок нет', op: 'maps', names: mapNames.slice(0, 3), filters: [null, tints[0]], icons: Object.keys(D.icons).slice(0, 5), noImages: true });
const animKeys = Object.keys(D.anims).concat(['нет_такой']);
add({ name: 'Assets.anim / hasAnim / releaseAnims', op: 'anims', keys: animKeys, tints, keep: [animKeys[0], animKeys[3], animKeys[10], 'чужой'] });
add({ name: 'Assets.anim: атласов нет', op: 'anims', keys: animKeys.slice(0, 4), tints: tints.slice(0, 1), keep: [animKeys[1]], noImages: true });

// ---------- покрытие: какие функции и блоки файлов рендера не выполнены ----------
async function coverage() {
  const inspector = require('inspector'), session = new inspector.Session();
  session.connect();
  const post = (m, p) => new Promise((res, rej) => session.post(m, p, (e, r) => (e ? rej(e) : res(r))));
  await post('Profiler.enable');
  await post('Profiler.startPreciseCoverage', { callCount: true, detailed: true });
  for (const sc of scenarios) { W.reset(sc); await ops[sc.op](sc, W); }
  const { result } = await post('Profiler.takePreciseCoverage');
  for (const f of ['src/render/tiles.js', 'src/ui/icons.js', 'src/render/assets.js']) {
    const text = fs.readFileSync(path.join(L.ROOT, f), 'utf8');
    // модуль перезагружается перед каждым сценарием: блок выполнен, если выполнен хотя бы в одном экземпляре сценария
    const hit = new Uint8Array(text.length), seen = new Uint8Array(text.length);
    for (const s of result.filter((r) => r.url === f)) {
      const cur = new Uint8Array(text.length).fill(1);
      for (const fn of s.functions) for (const r of fn.ranges) for (let i = r.startOffset; i < r.endOffset; i++) cur[i] = r.count > 0 ? 1 : 0;
      for (let i = 0; i < text.length; i++) { seen[i] = 1; if (cur[i]) hit[i] = 1; }
    }
    const miss = [];
    let i = 0;
    while (i < text.length) {
      if (!seen[i] || hit[i]) { i++; continue; }
      let j = i; while (j < text.length && !hit[j]) j++;
      const frag = text.slice(i, j).replace(/\s+/g, ' ').trim();
      if (frag.length > 1) miss.push('  строка ' + text.slice(0, i).split('\n').length + ': ' + frag.slice(0, 150));
      i = j;
    }
    console.log(f + ': невыполненных участков ' + miss.length);
    for (const m of miss) console.log(m);
  }
}

if (process.argv[2] === '--coverage') coverage();
else L.main({ part: 'tiles', world: W, scenarios, ops, meta: () => ({ sprites: SPRITES.length, decals: DECALS.length, items: itemIds.length, spriteKeys: spriteKeys.length, anims: animKeys.length }) });
