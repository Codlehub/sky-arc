// Эталон для проверки паритета C# с JS по части «навигация + процедурные карты»:
// запускает настоящие src/core/util.js, data.js, nav.js и procgen.js в node и пишет parity_procgen.json.
// Проверяющая сторона — ParityProcgen.cs (команда procgen в Program.cs).
// Запуск: node parity_procgen_gen.js
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..', '..', '..');

function mulberry(seed) {
  let s = seed >>> 0;
  return () => {
    s = (s + 0x6D2B79F5) >>> 0;
    let t = s;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const NOW = 1700000000000;
const rnd = mulberry(999);
const M = {};
for (const k of Object.getOwnPropertyNames(Math)) M[k] = Math[k];
M.random = () => rnd();
// Math.hypot — настоящий (U.Hypot в C# повторяет алгоритм V8, см. JsMath.cs)
const hypot = Math.hypot;
function FakeDate() { return new Date(NOW); }
FakeDate.now = () => NOW;

const ctx = { window: {}, console, Math: M, Date: FakeDate, performance: { now: () => 0 }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen']) load('src/core/' + f + '.js');
const SA = ctx.SA, U = SA.U, D = SA.loadData(ctx.SKY_DATA), PG = SA.ProcGen, FF = SA.NavGrid.FlowField;
const PLAYER_R = 9;   // SA.World.PLAYER_R (world.js здесь не загружается)

// ---------- свёртки (те же, что в ParityProcgen.cs) ----------
function Hasher() { this.h = 0x811c9dc5; }
Hasher.prototype.byte = function (b) { this.h = Math.imul(this.h ^ (b & 255), 0x01000193) >>> 0; return this; };
Hasher.prototype.i32 = function (v) { v |= 0; return this.byte(v).byte(v >>> 8).byte(v >>> 16).byte(v >>> 24); };
Hasher.prototype.str = function (s) {
  if (s === null || s === undefined) return this.byte(0xfe);
  for (let i = 0; i < s.length; i++) { const c = s.charCodeAt(i); this.byte(c).byte(c >>> 8); }
  return this.byte(0xff);
};
const f64 = new Float64Array(1), f64b = new Uint8Array(f64.buffer);
Hasher.prototype.f64 = function (v) { f64[0] = v; for (let i = 0; i < 8; i++) this.byte(f64b[i]); return this; };
Hasher.prototype.hex = function () { return ('00000000' + this.h.toString(16)).slice(-8); };
const hashBytes = (a) => { const H = new Hasher(); for (let i = 0; i < a.length; i++) H.byte(a[i]); return H.hex(); };
const hashI32 = (a) => { const H = new Hasher(); for (let i = 0; i < a.length; i++) H.i32(a[i]); return H.hex(); };
const hashF32 = (a) => { const u = new Uint32Array(a.buffer, a.byteOffset, a.length), H = new Hasher(); for (let i = 0; i < u.length; i++) H.i32(u[i]); return H.hex(); };
const hashF64 = (a) => { const H = new Hasher(); for (const v of a) H.f64(v); return H.hex(); };
const count = (a) => { let n = 0; for (let i = 0; i < a.length; i++) if (a[i]) n++; return n; };
const sum = (a) => { let s = 0; for (let i = 0; i < a.length; i++) s += a[i]; return s; };
const bits = (a) => a.map((v) => (v ? '1' : '0')).join('');
// Свёртка сетки по строкам: 16 бит на строку, одинаковые подряд — «hhhh*n».
function rowsDigest(a, w, h) {
  const out = []; let prev = null, run = 0;
  for (let y = 0; y < h; y++) {
    const H = new Hasher(); for (let x = 0; x < w; x++) H.byte(a[y * w + x]);
    const v = ('0000' + (((H.h ^ (H.h >>> 16)) & 0xffff)).toString(16)).slice(-4);
    if (v === prev) run++; else { if (prev !== null) out.push(run > 1 ? prev + '*' + run : prev); prev = v; run = 1; }
  }
  if (prev !== null) out.push(run > 1 ? prev + '*' + run : prev);
  return out.join(',');
}
const grid = (a, w, h) => ({ n: count(a), h: hashBytes(a), rows: rowsDigest(a, w, h) });
// Числа со многими повторами: словарь значений и индексы (null — −1).
function pack(list) {
  const d = [], idx = new Map(), i = [];
  for (const v of list) {
    if (v === null || v === undefined) { i.push(-1); continue; }
    if (!idx.has(v)) { idx.set(v, d.length); d.push(v); }
    i.push(idx.get(v));
  }
  return { d, i };
}

// ---------- описание карты ----------
const DECO_STR = ['type', 'room', 'event', 'secret', 'side', 'color', 'text', 'arrow'];
const DECO_BOOL = ['block', 'station', 'breakable', 'rod', 'soft', 'flat', 'gate', 'wall', 'first', 'last'];
const DECO_INT = ['tx', 'ty', 'seed', 'w', 'h', 'plot'];
const decoInt = (d, k) => (d[k] === undefined ? (k === 'plot' ? -1 : 0) : d[k]);
function decoCols(deco) {
  const c = {};
  for (const k of DECO_STR) { const H = new Hasher(); for (const d of deco) H.str(d[k]); c[k] = H.hex(); }
  for (const k of DECO_BOOL) { const H = new Hasher(); for (const d of deco) H.byte(d[k] ? 1 : 0); c[k] = H.hex(); }
  for (const k of DECO_INT) { const H = new Hasher(); for (const d of deco) H.i32(decoInt(d, k)); c[k] = H.hex(); }
  return c;
}
const decoRow = (d) => DECO_STR.map((k) => (d[k] === undefined ? null : d[k])).concat(DECO_BOOL.map((k) => (d[k] ? 1 : 0)), DECO_INT.map((k) => decoInt(d, k)));
const roomRow = (r) => [r.id, r.type === undefined ? null : r.type, r.x, r.y, r.r, r.rect || null, r.gx === undefined ? 0 : r.gx, r.gy === undefined ? 0 : r.gy,
  r.links || null, r.doors ? r.doors.map((d) => [d.side, d.to]) : null, r.spawnCells || 0];
const themeRow = (t) => ({ floor: t.floor, props: t.props, soft: t.soft, wall: t.wall, decals: t.decals, ground: t.ground || 0, strike: t.strike || null, gates: !!t.gates, windows: t.windows || null,
  planks: !!t.planks, extra: t.extra, fog: !!t.fog, grass: !!t.grass, lavaMore: !!t.lavaMore });
function describe(o, full) {
  const P = o.proc, R = {
    map: o.map, w: o.w, h: o.h, cell: o.cell, scale: o.scale, imgW: o.imgW, imgH: o.imgH, start: o.start,
    points: Object.keys(o.points).map((k) => [k, o.points[k][0], o.points[k][1]]),
    rooms: o.rooms.map(roomRow), walk: grid(o.walkArr, o.w, o.h),
    plots: o.plots || null, heroSpots: o.heroSpots || null,
    tw: P.tw, th: P.th, T: P.T, kind: P.kind, tiles: grid(P.tiles, P.tw, P.th),
    decoN: P.deco.length, deco: decoCols(P.deco),
    edges: P.edges || null, ground: P.ground ? grid(P.ground, P.tw, P.th) : null, grass: P.grass ? grid(P.grass, P.tw, P.th) : null,
    traps: P.traps ? P.traps.map((t) => [t.kind, t.tx, t.ty, t.dx || 0, t.dy || 0, t.room, t.ph]) : null,
    secrets: P.secrets ? P.secrets.map((s) => [s.room, s.cover]) : null,
    dark: P.darkRooms || null,
    env: P.env ? { hazard: P.env.hazard, rods: P.env.rods.map((r) => [r.x, r.y, r.room]) } : null,
    theme: P.theme ? themeRow(P.theme) : null,
  };
  if (full) R.decoFull = P.deco.map(decoRow);
  return R;
}

const out = { playerR: PLAYER_R };
out.consts = { T: PG.T, CELL: PG.CELL, VOID: PG.VOID, FLOOR: PG.FLOOR, WALL: PG.WALL, BLOCK: PG.BLOCK, G_LAVA: PG.G_LAVA, G_THORN: PG.G_THORN, G_WATER: PG.G_WATER, G_PLANK: PG.G_PLANK, G_ICE: PG.G_ICE, G_POISON: PG.G_POISON, G_CONV: PG.G_CONV };

// ---------- 1. темы ----------
const LEVELS = D.levelOrder.slice();
out.themes = [];
for (const lid of LEVELS.concat(['', 'x.y', '9.9'])) for (const floor of [1, 2, 3, 4, 5, 6, 0, -1]) {
  // у каждого уровня — свой этаж и ещё один чужой; у несуществующих — все
  const own = +lid[0];
  if (D.levels[lid] && floor !== own && floor !== (own % 5) + 1 && floor !== 6) continue;
  out.themes.push({ floor, level: lid, t: themeRow(PG.themeOf(floor, lid)) });
}

// ---------- 2. граф комнат (ProcGen.layout) ----------
const ALL = ['shop', 'forge', 'chest', 'statue', 'merchant', 'trial', 'secret', 'event', 'camp', 'stable'];
out.layouts = [];
for (let seed = 1; seed <= 40; seed++) for (const combat of [1, 2, 3, 4, 5, 6, 9]) {
  const specials = seed % 3 === 0 ? ALL : seed % 3 === 1 ? ['shop', 'forge'] : ['shop', 'forge', 'chest', 'secret', 'trial'];
  const L = PG.layout({ seed: seed * 977 + combat, combat, specials });
  out.layouts.push({ seed: seed * 977 + combat, combat, specials, start: L.start.id, rooms: L.rooms.map((r) => [r.id, r.type, r.gx, r.gy, r.links.map((o) => o.id)]), edges: L.edges.map(([a, b]) => [a.id, b.id]) });
}

// ---------- 3. данжи ----------
// Особые комнаты уровня — как в Game.procNav (src/core/game.js).
function procNavOpts(L, o, seed) {
  const rng = new U.RNG(seed * 7 + 3);
  const combat = o.mode === 'abyss' ? 6 : o.mode === 'rush' ? 1 : U.clamp((L.rooms ? L.rooms.length : 2) + 1, 3, 5);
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
  return { seed, combat, specials, floor: L.floor, level: o.baseLevelId || L.id };
}
const cases = [];
{
  const g = mulberry(20261117);
  const pick = (a) => a[Math.floor(g() * a.length)];
  // 40 зёрен × число боевых комнат 1, 3, 4, 5, 6; уровень и набор особых комнат — случайные (по своему генератору)
  for (let seed = 1; seed <= 40; seed++) for (const combat of [1, 3, 4, 5, 6]) {
    const level = pick(LEVELS), mode = Math.floor(g() * 4);
    let specials;
    if (mode === 0) specials = ALL.slice();
    else if (mode === 1) specials = procNavOpts(D.levels[level], { mode: 'story' }, seed).specials;
    else if (mode === 2) { specials = ALL.filter(() => g() < 0.5); for (let i = specials.length - 1; i > 0; i--) { const j = Math.floor(g() * (i + 1)), t = specials[i]; specials[i] = specials[j]; specials[j] = t; } }
    else specials = combat === 1 ? [] : ['shop', 'forge'];
    cases.push({ seed, combat, specials, floor: D.levels[level].floor, level });
  }
  // как в игре: каждый уровень в сюжете, Бездне и «Только боссы», зёрна — как у Date.now() % 1000000 + 1
  for (const lid of LEVELS) {
    const L = D.levels[lid];
    cases.push(procNavOpts(L, { mode: 'story' }, 1 + Math.floor(g() * 1000000)));
    cases.push(procNavOpts(L, { mode: 'story', stashRooms: ['a'] }, 1 + Math.floor(g() * 1000000)));
    cases.push(procNavOpts(L, { mode: 'abyss' }, 1 + Math.floor(g() * 1000000)));
    cases.push(procNavOpts(L, { mode: 'rush' }, 1 + Math.floor(g() * 1000000)));
  }
  // края: большие зёрна, значения по умолчанию, чужой этаж, неизвестные типы комнат, повторы
  for (const seed of [123456, 999983, 1000001, 4294967, 77777777, 2147483647, 4294967295, 5000000000]) cases.push({ seed, combat: pick([3, 4, 5]), specials: ALL.slice(), floor: pick([1, 2, 3, 4, 5]), level: pick(LEVELS) });
  cases.push({ seed: 0, combat: 0, specials: ['shop'], floor: 0, level: '' });
  cases.push({ seed: 5 });
  cases.push({ seed: 6, combat: 2, floor: 3 });
  cases.push({ seed: 8, combat: 8, specials: ALL.concat(ALL), floor: 2, level: '4.4' });
  cases.push({ seed: 9, combat: 12, specials: ALL.slice(), floor: 5, level: '3.2' });
  cases.push({ seed: 10, combat: 4, specials: ['shop', 'forge', 'vault', 'secret', 'secret'], floor: 6, level: '1.1' });
  cases.push({ seed: 11, combat: 5, specials: ['secret', 'secret', 'secret', 'trial', 'trial'], floor: 7, level: 'zzz' });
  cases.push({ seed: 12, combat: -3, specials: ['event', 'event', 'event', 'event'], floor: -1, level: '2.5' });
  for (let seed = 200; seed < 225; seed++) cases.push({ seed, combat: 4 + (seed % 3), specials: ['shop', 'forge', 'secret', 'event', 'stable'], floor: 1 + (seed % 5), level: (1 + (seed % 5)) + '.' + (1 + (seed % 4)) });
}
out.dungeons = cases.map((o, i) => ({ o: [o.seed === undefined ? 0 : o.seed, o.combat || 0, o.specials || null, o.floor || 0, o.level === undefined ? null : o.level], r: describe(PG.dungeon(o), i < 3) }));

// ---------- 4. лобби ----------
const SEASONS = Object.keys(D.sys.seasons || {});
out.seasons = SEASONS;
out.lobbies = [];
{
  const list = [{ none: true }, { opts: {} }];
  for (const season of [null].concat(SEASONS)) for (const town of [true, false]) list.push({ opts: { season, town } });
  list.push({ opts: { season: SEASONS[0] } });
  list.forEach((c, i) => out.lobbies.push({ o: c.none ? null : [c.opts.season || null, c.opts.town === undefined ? null : c.opts.town], r: describe(c.none ? PG.lobby() : PG.lobby(c.opts), i < 2 || i === 5) }));
}

// город клетками (startTown): улицы, дома, собор, пруд, точки NPC
out.town = describe(PG.town(), true);

// город клетками (startTown): улицы, дома, собор, пруд, предметы, точки NPC
out.town = describe(PG.town(), true);

// ---------- 5. NavGrid ----------
const regDigest = (g) => [g.cells.length, hashI32(g.cells), hashBytes(g.region), g.doors.map((d) => [d.cells.length, hashI32(d.cells), d.x, d.y]), hashI32(g.doorDist), g.maxDoorDist];
function jerks(n, ent, gen, N) {
  let ok = ''; const cp = [];
  for (let i = 0; i < N; i++) {
    const a = gen() * 6.283, L = gen() * 40;
    ok += n.move(ent, Math.cos(a) * L, Math.sin(a) * L) ? '1' : '0';
    if (i % 25 === 24) cp.push([ent.x, ent.y]);
  }
  return { ok, cp, steer: [ent.steerSide || 0, ent.steerSteps || 0] };
}
// Ходок «с клавиатуры»: идёт по полю потока к цели, направление округляется до 45°.
function walker(n, ent, tx, ty, steps) {
  const flow = new FF(n, ent.r); flow.build(tx, ty);
  const cp = []; let s = 0;
  for (; s < steps; s++) {
    const dist = U.dist(ent.x, ent.y, tx, ty);
    if (dist < 12) break;
    let d = flow.dir(ent.x, ent.y);
    if (!d) d = [(tx - ent.x) / dist, (ty - ent.y) / dist];
    const a = Math.round(Math.atan2(d[1], d[0]) / (Math.PI / 4)) * (Math.PI / 4);
    const mx = Math.round(Math.cos(a)), my = Math.round(Math.sin(a)), l = hypot(mx, my);
    n.move(ent, mx / l * 3.2, my / l * 3.2);
    if (s % 40 === 39) cp.push([ent.x, ent.y]);
  }
  return { steps: s, end: [ent.x, ent.y], cp };
}
// Целые ящики и бочки — как world.initBreakables / updateDyn / bkAt (src/core/world.js).
function bkSetup(n) {
  const pr = n.proc, list = [], g = new Map();
  for (const d of pr.deco) { if (!d.breakable) continue; const b = { tx: d.tx, ty: d.ty, dead: false }; list.push(b); g.set(d.ty * pr.tw + d.tx, b); }
  return { list, grid: g };
}
function updateDyn(n, bk) {
  if (!bk.list.length) { n.dynD = null; return; }
  if (!n.dynD) n.dynD = new Uint8Array(n.w * n.h);
  n.dynD.fill(255);
  const T = n.proc.T, hs = T * 0.36, c = n.cell, Mg = 40;
  for (const b of bk.list) {
    if (b.dead) continue;
    const bx = (b.tx + 0.5) * T, by = (b.ty + 0.5) * T;
    const x0 = Math.max(0, Math.floor((bx - hs - Mg) / c)), x1 = Math.min(n.w - 1, Math.floor((bx + hs + Mg) / c));
    const y0 = Math.max(0, Math.floor((by - hs - Mg) / c)), y1 = Math.min(n.h - 1, Math.floor((by + hs + Mg) / c));
    for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
      const dx = Math.max(Math.abs((x + 0.5) * c - bx) - hs, 0), dy = Math.max(Math.abs((y + 0.5) * c - by) - hs, 0);
      const k = y * n.w + x, d = Math.min(255, Math.round(hypot(dx, dy)));
      if (d < n.dynD[k]) n.dynD[k] = d;
    }
  }
}
function bkAt(n, bk, x, y, r) {
  if (!bk.grid.size) return null;
  const pr = n.proc, T = pr.T, R = r || 0, hs = T * 0.36;
  for (let ty = Math.floor((y - R) / T); ty <= Math.floor((y + R) / T); ty++) for (let tx = Math.floor((x - R) / T); tx <= Math.floor((x + R) / T); tx++) {
    const b = bk.grid.get(ty * pr.tw + tx);
    if (!b || b.dead) continue;
    const dx = Math.max(Math.abs(x - (tx + 0.5) * T) - hs, 0), dy = Math.max(Math.abs(y - (ty + 0.5) * T) - hs, 0);
    if (dx * dx + dy * dy <= R * R) return b;
  }
  return null;
}
const dirsOf = (flow, pts) => { const flat = [], dist = []; for (const p of pts) { const d = flow.dir(p[0], p[1]); flat.push(d ? d[0] : null, d ? d[1] : null); dist.push(flow.distAt(p[0], p[1])); } return { dir: pack(flat), dist }; };

function navChecks(n, seed, heavy) {
  const R = {}, gen = mulberry(seed), w = n.w, h = n.h, cell = n.cell, sx = n.start[0], sy = n.start[1];
  R.base = [n.map, n.scale, w, h, cell, n.pxW, n.pxH, sx, sy, n.proc ? n.proc.kind : null];
  R.points = Object.keys(n.points).map((k) => [k, n.points[k][0], n.points[k][1]]);
  R.rooms = n.rooms.map(roomRow);
  R.heroSpots = n.heroSpots; R.plots = n.plots;
  R.walk = grid(n.walk, w, h);
  R.clr = [sum(n.clr), hashF32(n.clr)];
  R.pre = bits([n.isReach(sx, sy), n.isReach(-5, -5), n.free(sx, sy, 9)]);   // до computeReach достижимо всё
  R.regs0 = n.rooms.map((r) => regDigest(n.computeRoomRegion(r)));           // и пол комнат считается по маске проходимости
  const reach = n.computeReach(sx, sy, PLAYER_R);
  R.reach = [count(reach), hashBytes(reach)];
  const regs = n.rooms.map((r) => (r.rect ? n.rectRegion(r.rect) : n.computeRoomRegion(r)));
  R.regs = n.rooms.map((r, i) => ({ c: regDigest(n.computeRoomRegion(r)), r: r.rect ? regDigest(regs[i]) : null }));
  // прямоугольники: вся карта (комната без дверей) и выходящие за край карты; «комната» на всю карту
  R.rects = [[0, 0, n.pxW, n.pxH], [-8 * cell, -8 * cell, 30 * cell, 30 * cell], [n.pxW - 12 * cell, n.pxH - 12 * cell, n.pxW + 10 * cell, n.pxH + 10 * cell]].map((rc) => regDigest(n.rectRegion(rc)));
  R.regAll = regDigest(n.computeRoomRegion({ x: n.pxW / 2, y: n.pxH / 2, r: Math.max(n.pxW, n.pxH) }));
  const flow = new FF(n, 8);
  flow.build(sx, sy);
  R.flow = [sum(flow.dist), hashI32(flow.dist)];
  if (!heavy) return R;

  // точки выборки: 100 случайных по карте и 100 на проходимых клетках
  const walkCells = []; for (let i = 0; i < w * h; i++) if (n.walk[i]) walkCells.push(i);
  const pts = [];
  for (let i = 0; i < 100; i++) { const x = gen() * n.pxW, y = gen() * n.pxH; pts.push([x, y]); }
  for (let i = 0; i < 100; i++) { const c = walkCells[Math.floor(gen() * walkCells.length)], x = (c % w + gen()) * cell, y = (Math.floor(c / w) + gen()) * cell; pts.push([x, y]); }
  pts.push([-10, n.pxH * 0.5], [n.pxW + 5, n.pxH * 0.3], [n.pxW * 0.4, -3], [n.pxW * 0.6, n.pxH + 20], [-1, -1], [n.pxW, n.pxH]);   // и 6 за краем карты
  R.isWalk = bits(pts.map((p) => n.isWalk(p[0], p[1])));
  R.isReach = bits(pts.map((p) => n.isReach(p[0], p[1])));
  R.free9 = bits(pts.map((p) => n.free(p[0], p[1], 9)));
  R.free15 = bits(pts.map((p) => n.free(p[0], p[1], 15)));
  R.clearAt = pack(pts.map((p) => n.clearAt(p[0], p[1])));
  R.los = bits(pts.map((p) => n.los(p[0], p[1], sx, sy)));
  R.dirs = dirsOf(flow, pts);
  // поле потока для крупных монстров, несколько целей
  const flowB = new FF(n, 15), targets = [[sx, sy]].concat(n.rooms.slice(0, 3).map((r) => [r.x, r.y]));
  flowB.buildMulti(targets);
  R.flowB = [sum(flowB.dist), hashI32(flowB.dist)];
  R.dirsB = dirsOf(flowB, pts);
  // поля к разным целям (в том числе у стен: стартовые клетки вокруг цели отсекаются прямой видимостью)
  R.flowPts = [];
  for (let i = 0; i < 12; i++) { const p = pts[100 + i * 7], f = i % 2 ? flowB : flow; f.build(p[0], p[1]); R.flowPts.push([sum(f.dist), hashI32(f.dist)]); }
  // ближайшие свободные точки
  R.near = [];
  for (let i = 0; i < 70; i++) {
    const p = pts[Math.floor(gen() * pts.length)], r = 4 + gen() * 16, x = p[0], y = p[1];
    R.near.push([n.nearestFree(x, y, r, 12), n.nearestFree(x, y, r, 30, (px, py) => n.isReach(px, py)), n.nearestFree(x, y, r, 20, (px, py, cx, cy) => (cx + cy) % 2 === 0),
      n.safeDrop(x, y, r), n.safeDrop(x, y, r, (px, py) => px > x), n.free(x, y, r) ? 1 : 0]);
  }
  // случайные точки спавна
  const srng = new U.RNG(4711 + seed);
  R.spawns = [];
  for (let i = 0; i < 40; i++) R.spawns.push(n.randomSpawn(srng, sx, sy, 120, 12, { x: sx, y: sy }, 30));
  n.rooms.slice(0, 4).forEach((r, ri) => { for (let i = 0; i < 10; i++) R.spawns.push(n.randomSpawn(srng, r.x, r.y, r.r, 14, null, 0, (x, y) => n.inRegion(regs[ri], x, y))); });
  // подходящей точки нет: после 120 попыток — safeDrop
  R.spawnFb = [n.randomSpawn(srng, sx, sy, 100, 12, null, 0, () => false), n.randomSpawn(srng, -500, -500, 30, 12, null, 0)];
  // зона внутри закрытой комнаты
  R.local = n.rooms.slice(0, 3).map((r) => {
    n.setLocalReach(r, r.x, r.y, PLAYER_R);
    const o = { n: n.localReach ? count(n.localReach) : -1, h: n.localReach ? hashBytes(n.localReach) : null, reach: bits(pts.map((p) => n.isReach(p[0], p[1]))) };
    o.spawn = n.randomSpawn(srng, r.x, r.y, r.r, 10, null, 0);
    o.drop = n.safeDrop(r.x + r.r, r.y, 12);
    // герой стоит на краю комнаты и далеко от неё: зона строится от ближайшей подходящей клетки или не строится
    n.setLocalReach(r, r.x + r.r, r.y, PLAYER_R); o.n2 = n.localReach ? count(n.localReach) : -1; o.h2 = n.localReach ? hashBytes(n.localReach) : null;
    n.setLocalReach(r, sx, sy, PLAYER_R); o.n3 = n.localReach ? count(n.localReach) : -1; o.h3 = n.localReach ? hashBytes(n.localReach) : null;
    n.setLocalReach(null);
    return o;
  });
  // барьер закрытой комнаты (как nav.extraBlock в SA.Dungeon): всё вне пола комнаты — стена
  if (n.rooms.length) {
    const ri = n.rooms.length - 1, r = n.rooms[ri], reg = regs[ri];
    n.extraBlock = (x, y) => !n.inRegion(reg, x, y);
    n.localReach = reg.region;
    const B = { free: bits(pts.map((p) => n.free(p[0], p[1], 9))), reach: bits(pts.map((p) => n.isReach(p[0], p[1]))), near: pts.slice(100, 130).map((p) => n.nearestFree(p[0], p[1], 9, 25)) };
    const fl = new FF(n, 8);
    fl.build(r.x, r.y, (cx, cy) => reg.region[cy * w + cx] === 1);
    B.flow = [sum(fl.dist), hashI32(fl.dist)];
    B.spawns = []; for (let i = 0; i < 10; i++) B.spawns.push(n.randomSpawn(srng, r.x, r.y, r.r, 12, { x: r.x, y: r.y }, 40));
    const ent = { x: r.x, y: r.y, r: 9, reachOnly: true, steer: true };
    const s0 = n.nearestFree(ent.x, ent.y, 9, 30, (x, y) => n.isReach(x, y)); if (s0) { ent.x = s0[0]; ent.y = s0[1]; }
    B.moves = jerks(n, ent, gen, 300);
    n.extraBlock = null; n.localReach = null;
    R.barrier = B;
  }
  // печать арены и целые ящики — только у процедурного данжа
  if (n.proc && n.proc.kind === 'dungeon') {
    const bi = n.rooms.findIndex((r) => r.type === 'boss');
    const seal = new Uint8Array(w * h);
    for (const d of regs[bi].doors) for (const i of d.cells) seal[i] = 1;
    n.extraBlock = (x, y) => { const cx = n.cx(x), cy = n.cy(y); return n.inside(cx, cy) && seal[cy * w + cx] === 1; };
    const S = { n: count(seal), free: bits(regs[bi].doors.map((d) => n.free(d.x, d.y, 4))), near: regs[bi].doors.map((d) => n.nearestFree(d.x, d.y, 9, 12)) };
    const ent = { x: sx, y: sy, r: 9, reachOnly: true, steer: true };
    S.walk = walker(n, ent, n.rooms[bi].x, n.rooms[bi].y, 1200);
    n.extraBlock = null;
    R.seal = S;

    const bk = bkSetup(n);
    updateDyn(n, bk);
    n.extraBlock = (x, y, r) => !!(bk.grid.size && bkAt(n, bk, x, y, r || 0));
    const K = { n: bk.list.length, dyn: n.dynD ? [sum(n.dynD), hashBytes(n.dynD)] : null };
    K.free = bits(pts.map((p) => n.free(p[0], p[1], 9)));
    const fs8 = new FF(n, 8), fs15 = new FF(n, 15);
    fs8.buildMulti(targets); fs15.buildMulti(targets);
    K.flow8 = [sum(fs8.dist), hashI32(fs8.dist)]; K.flow15 = [sum(fs15.dist), hashI32(fs15.dist)];
    K.dirs8 = dirsOf(fs8, pts); K.dirs15 = dirsOf(fs15, pts);
    // цели вплотную к целым предметам: путь может закончиться у предмета, но не идёт сквозь него
    K.flowBk = bk.list.slice(0, 10).map((b, i) => { const f = i % 2 ? fs15 : fs8; f.build((b.tx + 0.5) * n.proc.T + 14, (b.ty + 0.5) * n.proc.T + 6); return [sum(f.dist), hashI32(f.dist)]; });
    K.near = pts.slice(100, 140).map((p) => [n.nearestFree(p[0], p[1], 9, 12), n.safeDrop(p[0], p[1], 12)]);
    const e1 = { x: sx, y: sy, r: 9, reachOnly: true, steer: true };
    K.moves = jerks(n, e1, gen, 600);
    const far = n.rooms[n.rooms.length - 1], e2 = { x: sx, y: sy, r: 9, reachOnly: true, steer: true };
    K.walk = walker(n, e2, far.x, far.y, 1500);
    // часть предметов разбита: поле расстояний пересчитано
    bk.list.forEach((b, i) => { if (i % 3 === 0) { b.dead = true; bk.grid.delete(b.ty * n.proc.tw + b.tx); } });
    updateDyn(n, bk);
    K.dyn2 = n.dynD ? [sum(n.dynD), hashBytes(n.dynD)] : null;
    fs8.buildMulti(targets);
    K.flow8b = [sum(fs8.dist), hashI32(fs8.dist)];
    K.dirs8b = dirsOf(fs8, pts);
    n.extraBlock = null; n.dynD = null;
    R.bk = K;
  }
  // движение: герой с автообходом, крупное существо без него, ходок к дальней цели
  const a = { x: sx, y: sy, r: 9, reachOnly: true, steer: true };
  const s0 = n.nearestFree(a.x, a.y, 9, 40, (x, y) => n.isReach(x, y)); a.x = s0[0]; a.y = s0[1];
  R.movesA = jerks(n, a, gen, 1500);
  const b = { x: sx, y: sy, r: 14, reachOnly: false, steer: false };
  const s1 = n.nearestFree(b.x, b.y, 14, 40); if (s1) { b.x = s1[0]; b.y = s1[1]; }
  R.movesB = jerks(n, b, gen, 500);
  // существо оказалось в стене или за краем карты: шаг выталкивает его на ближайшую свободную клетку; нулевой шаг — не движение
  R.push = pts.filter((p) => !n.free(p[0], p[1], 9)).slice(0, 14).map((p, i) => {
    const e = { x: p[0], y: p[1], r: 9, reachOnly: i % 2 === 0, steer: true }, cp = [];
    let ok = n.move(e, 5, 3) ? '1' : '0'; cp.push([e.x, e.y]);
    ok += n.move(e, 0, 0) ? '1' : '0';
    ok += n.move(e, 6, -4) ? '1' : '0'; cp.push([e.x, e.y]);
    return { ok, cp };
  });
  let far = null, fd = -1;
  for (const r of n.rooms) { const d = U.dist(r.x, r.y, sx, sy); if (d > fd) { fd = d; far = [r.x, r.y]; } }
  for (const k of Object.keys(n.points)) { const p = n.points[k], d = U.dist(p[0], p[1], sx, sy); if (d > fd) { fd = d; far = p; } }
  if (far) {
    const t = n.nearestFree(far[0], far[1], 9, 12, (x, y) => n.isReach(x, y)) || far;
    const e = { x: a.x, y: a.y, r: 9, reachOnly: true, steer: true };
    e.x = s0[0]; e.y = s0[1];
    R.walk1 = walker(n, e, t[0], t[1], 2500);
  }
  // точка глубоко в стене: nearestFree не находит пола, зона досягаемости строится от самой точки
  let deep = null;
  for (let cy = 0; cy < h && !deep; cy += 16) for (let cx = 0; cx < w; cx += 16) {
    const x = cx * cell + cell / 2, y = cy * cell + cell / 2;
    if (!n.nearestFree(x, y, PLAYER_R, 40)) { deep = [x, y]; break; }
  }
  if (deep) { const rc = n.computeReach(deep[0], deep[1], PLAYER_R); R.deep = [deep[0], deep[1], count(rc), hashBytes(rc)]; } else R.deep = null;
  return R;
}

out.nav = { proc: [], lobby: [], classic: {}, synth: [] };
// Искусственные карты: пол до самого края сетки (край карты — стена), описание без scale, imgW, rooms и points.
function synth(seed, w, h, blocks) {
  const g = mulberry(seed), walk = new Uint8Array(w * h).fill(1);
  for (let k = 0; k < blocks; k++) {
    const bw = 2 + Math.floor(g() * 9), bh = 2 + Math.floor(g() * 7), bx = Math.floor(g() * (w - bw)), by = Math.floor(g() * (h - bh));
    for (let y = by; y < by + bh; y++) for (let x = bx; x < bx + bw; x++) walk[y * w + x] = 0;
  }
  const cells = []; for (let i = 0; i < w * h; i++) if (walk[i]) cells.push(i);
  const at = (cell) => { const c = cells[Math.floor(g() * cells.length)]; return [(c % w + 0.5) * cell, (Math.floor(c / w) + 0.5) * cell]; };
  return { walk, at };
}
{
  const a = synth(71, 60, 44, 16), b = synth(72, 52, 60, 22);
  const pa = a.at(8), p1 = b.at(4), p2 = b.at(4), p3 = b.at(4), p4 = b.at(4), p5 = b.at(4);
  const list = [
    { map: 'syn_a', w: 60, h: 44, cell: 8, start: pa, walkArr: a.walk },
    { map: 'syn_b', w: 52, h: 60, cell: 4, scale: 2.5, imgW: 52 * 4 + 6, imgH: 60 * 4 + 2, start: p1, rooms: [{ id: 'r1', x: p2[0], y: p2[1], r: 40 }, { id: 'r2', x: p3[0], y: p3[1], r: 24 }], points: { gate: p4, well: p5 }, walkArr: b.walk },
  ];
  list.forEach((j, i) => {
    const rows = []; for (let y = 0; y < j.h; y++) rows.push(Array.from(j.walkArr.subarray(y * j.w, (y + 1) * j.w)).join(''));
    out.nav.synth.push({ j: { map: j.map, w: j.w, h: j.h, cell: j.cell, scale: j.scale || null, imgW: j.imgW || null, imgH: j.imgH || null, start: j.start, rooms: j.rooms ? j.rooms.map((r) => [r.id, r.x, r.y, r.r]) : null,
      points: j.points ? Object.keys(j.points).map((k) => [k, j.points[k][0], j.points[k][1]]) : null, walk: rows }, r: navChecks(new SA.NavGrid(j), 4000 + i, true) });
  });
}
const NAV_DUNGEONS = [
  { seed: 1, combat: 4, specials: ['shop', 'forge'], floor: 1, level: '1.1' },
  { seed: 7, combat: 5, specials: ALL.slice(), floor: 3, level: '3.2' },
  { seed: 42, combat: 6, specials: ['shop', 'forge', 'chest'], floor: 5, level: '5.4' },
  { seed: 1234, combat: 1, specials: [], floor: 4, level: '4.4' },
  { seed: 777, combat: 3, specials: ALL.slice(), floor: 2, level: '2.4' },
  { seed: 31337, combat: 5, specials: ['shop', 'forge', 'secret', 'trial', 'event'], floor: 4, level: '4.2' },
  { seed: 99, combat: 4, specials: ['shop', 'forge', 'statue', 'stable', 'camp'], floor: 3, level: '3.4' },
  { seed: 2026, combat: 6, specials: ALL.slice(), floor: 1, level: '1.5' },
  { seed: 555555, combat: 4, specials: ['shop', 'forge', 'chest', 'secret'], floor: 2, level: '2.2' },
  { seed: 314159, combat: 5, specials: ['shop', 'forge', 'merchant', 'event'], floor: 5, level: '5.1' },
];
NAV_DUNGEONS.forEach((o, i) => out.nav.proc.push({ o: [o.seed, o.combat, o.specials, o.floor, o.level], r: navChecks(new SA.NavGrid(PG.dungeon(o)), 1000 + i, true) }));
[[null, true], ['winter', false], ['summer', true]].forEach(([season, town], i) => out.nav.lobby.push({ o: [season, town], r: navChecks(new SA.NavGrid(PG.lobby({ season, town })), 2000 + i, true) }));
out.nav.town = navChecks(new SA.NavGrid(PG.town()), 2500, true);
out.nav.town = navChecks(new SA.NavGrid(PG.town()), 2500, true);
const HEAVY = ['sak1', 'lun3', 'f4_2', 'hub', 'f3_1', 'f5_5', 'labyrinth', 'moon'];
Object.keys(D.nav).sort().forEach((map, i) => { out.nav.classic[map] = navChecks(new SA.NavGrid(D.nav[map]), 3000 + i, HEAVY.includes(map)); });

const file = path.join(__dirname, 'parity_procgen.json');
fs.writeFileSync(file, JSON.stringify(out));
console.log('parity_procgen.json:', Math.round(fs.statSync(file).size / 1024), 'KB;', 'тем', out.themes.length, 'графов', out.layouts.length, 'данжей', out.dungeons.length, 'лобби', out.lobbies.length,
  'карт NavGrid', out.nav.proc.length + out.nav.lobby.length + Object.keys(out.nav.classic).length + out.nav.synth.length);
