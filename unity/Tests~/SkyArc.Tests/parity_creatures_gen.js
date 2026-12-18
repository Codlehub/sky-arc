// Эталон паритета части «D — существа»: запускает настоящие src/core/{ai,bosses,guards,arena,modes,pets}.js (и то, на чём они стоят:
// util, data, nav, procgen, combat, profile, world) в node и пишет parity_creatures.json. ParityCreatures.cs повторяет те же случаи в C#.
// Мир — «минимальный»: объект с прототипом SA.World, у которого заданы только нужные поля (без makeHero, лута, профиля забега).
// Герои — простые объекты с iframe = 1e9: damageHero сразу отвечает false, поэтому урон по героям не участвует (это часть C).
// Math.random — mulberry32 со счётчиком вызовов, свой для каждого случая; часы фиксированы. Math.hypot и тригонометрия — настоящие (в C# — порт V8, JsMath.cs).
// Чтобы сверить внутренние функции, в текст bosses.js, guards.js, ai.js и pets.js на лету дописывается их экспорт (поведение не меняется).
// Запуск: node parity_creatures_gen.js
process.env.TZ = 'UTC';
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..', '..', '..');
const NOW = 1700000000000;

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
const RS = { rnd: mulberry(1), calls: 0 };
const reseed = (seed) => { RS.rnd = mulberry(seed); RS.calls = 0; };
const M = {};
for (const k of Object.getOwnPropertyNames(Math)) M[k] = Math[k];
M.random = () => { RS.calls++; return RS.rnd(); };
function FakeDate(...a) { return a.length ? new Date(...a) : new Date(NOW); }
FakeDate.now = () => NOW;

const ctx = { console, Math: M, Date: FakeDate, performance: { now: () => 0 }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const PATCH = {
  'src/core/ai.js': ['return { makeEnemy, update,', 'return { pickMove, maxReach, makeEnemy, update,'],
  'src/core/bosses.js': ['return { make, update, generic, hz, dmgOf };', 'return { make, update, generic, hz, dmgOf, pool, leadAt, W, SP, windCue, HARD, EXTRA, DEFAULT_EXTRA };'],
  'src/core/guards.js': ['return { update, KINDS: Object.keys(CAST) };', 'return { update, KINDS: Object.keys(CAST), CAST, warn };'],
  'src/core/pets.js': ['return { make, update };', 'return { make, update, targetOf, cast };'],
};
const load = (f) => {
  let src = fs.readFileSync(path.join(ROOT, f), 'utf8');
  if (PATCH[f]) { if (!src.includes(PATCH[f][0])) throw new Error('нет строки экспорта в ' + f); src = src.replace(PATCH[f][0], PATCH[f][1]); }
  vm.runInContext(src, ctx, { filename: f });
};
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'companion']) load('src/core/' + f + '.js');
const SA = ctx.SA, U = SA.U, D = SA.loadData(ctx.SKY_DATA);
SA.DATA = D; SA.Profile.init(D); if (SA.Combat.init) SA.Combat.init(D);
const AI = SA.AI, B = SA.Bosses, G = SA.Guards, MO = SA.Modes, PE = SA.Pets;

// ---------- представления для JSON (те же поля и правила, что в ParityCreatures.cs) ----------
// Число: отсутствующее поле JS (undefined) — 0, как значение по умолчанию поля C#; NaN пишется как null.
const n0 = (v) => (v === undefined || v === null ? 0 : typeof v === 'boolean' ? (v ? 1 : 0) : v);
const b0 = (v) => !!v;
const s0 = (v) => (v === undefined || v === null || v === '' ? null : String(v));
const ST_KEYS = ['burn', 'burnStacks', 'burnDps', 'wet', 'slow', 'slowPct', 'toxin', 'stun', 'curse', 'mark', 'poison', 'shock', 'shockImm'];
const stView = (s) => ST_KEYS.map((k) => n0(s[k]));
function enemyView(e) {
  return [e.type, s0(e.name), s0(e.sprite), s0(e.tint), e.x, e.y, e.r, e.h, n0(e.hp), n0(e.maxHp), n0(e.dmgMul), s0(e.el), n0(e.speed), n0(e.face), s0(e.dir), n0(e.walkT),
    s0(e.state), n0(e.stateT), n0(e.atkCd), n0(e.contactCd), n0(e.vulnTime), n0(e.shieldTime), n0(e.invuln), n0(e.front), n0(e.hurt), n0(e.spawnT), b0(e.summoned), n0(e.alpha),
    n0(e.xp), (e.coins || []).map(n0), e.moves ? e.moves.slice() : null, (e.lastMoves || []).slice(), n0(e.jumpT), n0(e.jumpDur), b0(e.elite), b0(e.reachOnly), b0(e.hidden), b0(e.moving),
    n0(e.windT), n0(e.windD), b0(e.windFx), n0(e.strikeT), s0(e.move), n0(e.orbT), n0(e.orbDir), n0(e.dashLen), n0(e.dashSpeed), n0(e.dashK), b0(e.dashHit), n0(e.dashKnock), n0(e.dashKFor),
    n0(e.chain), n0(e.trailT), b0(e.dashTrail), n0(e.leapVx), n0(e.leapVy), n0(e.atkA), n0(e.cdMul), b0(e.enraged), s0(e.filter), e.sigCd === undefined ? null : e.sigCd, n0(e.sigBusy), n0(e.dotT),
    s0(e.affix), n0(e.shieldHp), n0(e.shieldMax), n0(e.summonCd), n0(e.summons), n0(e.tauntT), b0(e.dead), stView(e.status || {})];
}
function bossView(b) {
  return [enemyView(b), b0(b.isBoss), s0(b.baseEl), n0(b.tele), n0(b.projK), n0(b.lead), n0(b.phase), n0(b.busy), n0(b.idleT), (b.history || []).slice(), n0(b.sinceSig), b0(b.revealed),
    b0(b.moveWhileBusy), b0(b.dashing), b0(b.faceLock), b.strikes ? b.strikes.slice() : null, b.decoyOf ? 1 : 0, n0(b.lifeT)];
}
const shapeView = (s) => [s.kind, n0(s.x), n0(s.y), n0(s.r), n0(s.r1), n0(s.r2), n0(s.a), n0(s.w), n0(s.len)];
const hzView = (z) => [s0(z.owner), s0(z.color), shapeView(z.shape), n0(z.t), n0(z.t0), n0(z.active), n0(z.dmg), b0(z.persist), n0(z.tick), n0(z.tickT), n0(z.slow), s0(z.el),
  b0(z.telegraphOnly), b0(z.beam), b0(z.wave), b0(z.chase), n0(z.trailT), z.fx ? [s0(z.fx.kind), n0(z.fx.r), n0(z.fx.a), n0(z.fx.len), s0(z.fx.color)] : null, b0(z.boss), b0(z.onFire), b0(z.follow)];
const prView = (p) => [s0(p.owner), p.x, p.y, p.vx, p.vy, n0(p.r), n0(p.life), n0(p.dmg), s0(p.color), s0(p.kind), b0(p.ghost), n0(p.accel), n0(p.spin), n0(p.slow), b0(p.homing), n0(p.homeT), s0(p.el)];
const evView = (ev) => [ev.type, s0(ev.kind), s0(ev.name), s0(ev.text), ev.sub === undefined ? null : ev.sub, ev.type === 'dmg' ? (typeof ev.v === 'string' ? ev.v : n0(ev.v)) : null, ev.type === 'banner' ? b0(ev.small) : null];
const heroView = (h) => [h.x, h.y, n0(h.hp), n0(h.shieldHp), n0(h.shieldT), stView(h.status), n0(h.vx), n0(h.vy)];
const petView = (p) => [p.id, p.x, p.y, n0(p.face), n0(p.cd), n0(p.cdT), n0(p.flash), n0(p.stuck), b0(p.moving), n0(p.walkT), p.power.lvl, p.power.mul, p.power.cd];
const PRM_NUM = ['n', 'spread', 'dmg', 'count', 'len', 'windup', 'arms', 'dur', 'spikes', 'repeat', 'delay', 'r', 'stay', 'w', 'arc', 'interval', 'speed', 'turn', 'vuln', 'width'];
const PRM_BOOL = ['sig', 'diag', 'seq', 'trail', 'zigzag', 'gaps'];
const prmView = (p) => { p = p || {}; return [PRM_BOOL.map((k) => b0(p[k])), PRM_NUM.map((k) => n0(p[k])), s0(p.around), s0(p.type)]; };

// ---------- мир и карта ----------
function mkNav(seed, floor, level, barrier) {
  const nav = new SA.NavGrid(SA.ProcGen.dungeon({ seed, combat: 3, floor, level }));
  const room = nav.rooms.find((r) => r.type === 'combat') || nav.rooms[0];
  nav.computeReach(room.x, room.y, 9);
  if (barrier) { const R = room.rect; nav.extraBlock = (x, y, r) => x - r < R[0] || x + r > R[2] || y - r < R[1] || y + r > R[3]; }
  return { nav, room };
}
function mkHero(i, x, y) {
  return { kind: 'hero', id: 'h' + i, x, y, r: 9, h: 40, face: 0, down: false, iframe: 1e9, status: {}, speed: 130, hp: 100, maxHp: 100, baseDmg: 1, baseSpeed: 130, dmgMul: 1, ph: i * 1.7 };
}
// o: { seed, nav, kind, level, mod:[hp,dmg], heroes: [[x,y]…], profile }
function mkWorld(o) {
  const w = Object.create(SA.World.prototype);
  Object.assign(w, {
    D, profile: o.profile || null, nav: o.nav || null, kind: o.kind || 'dungeon', level: o.level || null, rng: new U.RNG(o.seed), time: 0,
    events: [], enemies: [], projectiles: [], hazards: [], timers: [], decoys: [],
    mod: { hp: o.mod ? o.mod[0] : 1, dmg: o.mod ? o.mod[1] : 1, reward: 1 }, bless: {}, blessCount: {}, elBonus: {}, staminaK: 1,
    wx: { speed: 1, enemySpeed: 1, vision: 0, ult: 1, enemyDmg: 1, wind: 0, windA: 0, windX: 0, windY: 0 },
    pet: null, flowTimer: 0, weather: null, tide: null, weatherT: 0,
  });
  w.heroes = (o.heroes || []).map((p, i) => mkHero(i, p[0], p[1]));
  w.player = w.heroes[0] || null;
  if (w.nav) { w.flowSmall = new SA.NavGrid.FlowField(w.nav, 8); w.flowBig = new SA.NavGrid.FlowField(w.nav, 15); }
  return w;
}
// Кадр стенда: таймеры (как world.update), движение героев по формуле, скорость героев, питомец, погода, поле потока, враги.
function frame(w, dt, opt) {
  w.time += dt;
  for (const t of w.timers) { t.t -= dt; if (t.t <= 0 && !t.done) { t.done = true; t.fn(); } }
  w.timers = w.timers.filter((t) => !t.done);
  if (opt.moveHero) for (const h of w.heroes) w.nav.move(h, Math.cos(w.time * 0.7 + h.ph) * 55 * dt, Math.sin(w.time * 1.1 + h.ph) * 55 * dt);
  for (const h of w.heroes) { if (h._lx !== undefined && dt > 0) { h.vx = (h.x - h._lx) / dt; h.vy = (h.y - h._ly) / dt; } h._lx = h.x; h._ly = h.y; }
  if (opt.pets && w.pet) PE.update(w, dt);
  if (opt.weather) MO.updateWeather(w, dt);
  if (opt.windCue) B.windCue(w, opt.windCue);
  // зоны: упрощённый шаг (возраст, отсчёт сигнала, follow) — одинаковый в обоих стендах; урона по героям нет (iframe)
  if (opt.hz) for (const z of w.hazards) { z.age += dt; if (z.t > 0) z.t -= dt; if (z.follow) z.follow(z, dt); }
  w.flowTimer -= dt;
  if (w.flowTimer <= 0 && w.enemies.length) {
    w.flowTimer = 0.25;
    const tg = w.aliveHeroes().map((h) => [h.x, h.y]);
    w.flowSmall.buildMulti(tg, null); w.flowBig.buildMulti(tg, null);
  }
  if (opt.enemies) for (const e of w.enemies) {
    if (opt.enemies === 'boss' && !e.isBoss) continue;
    if (e.tauntT > 0) e.tauntT -= dt;
    if (e.affix) MO.updateAffix(w, e, dt);
    AI.update(w, e, dt);
  }
}
const tail = (w) => ({ hz: w.hazards.map(hzView), pr: w.projectiles.map(prView), ev: w.events.map(evView), probe: w.rng.next(), calls: RS.calls });

const out = { note: 'parity_creatures_gen.js', consts: null, make: [], boss: [], pool: [], modes: {}, sim: [], bsim: [], pat: [], pets: [], guards: null };
const ENEMY_IDS = Object.keys(D.enemies), BOSS_IDS = Object.keys(D.bosses), AFFIX = Object.keys(D.sys.affixes), LEVELS = D.levelOrder;

// ---------- константы ----------
out.consts = {
  wind: [AI.WIND_MIN, AI.WIND_MAX], defMoves: Object.keys(AI.DEFAULT_MOVES).map((k) => [k, AI.DEFAULT_MOVES[k]]),
  moves: Object.keys(AI.MOVES).map((k) => [k, n0(AI.MOVES[k].wk), n0(AI.MOVES[k].after), !!AI.MOVES[k].start]),
  hard: Object.keys(B.HARD).map((k) => [k, B.HARD[k]]),
  extra: Object.keys(B.EXTRA).map((k) => [k, B.EXTRA[k].map((x) => [x[0], prmView(x[1])])]), defExtra: B.DEFAULT_EXTRA.map((x) => [x[0], prmView(x[1])]),
  kinds: G.KINDS, busy: G.KINDS.map((k) => G.CAST[k].busy),
};

// ---------- враги: makeEnemy и аффиксы ----------
const CFG = [
  { lvl: 1, elite: false, party: 1, mod: [1, 1] },
  { lvl: 7, elite: true, party: 1, mod: [1.3, 1.2] },
  { lvl: 18, elite: false, party: 3, mod: [1, 1], opts: { hpMul: 0.5, summoned: true } },
  { lvl: 25, elite: true, party: 5, mod: [2, 1.5], opts: { scale: 1.45, hpMul: 2.4, name: 'Мини-босс: тест', noSpawnAnim: true } },
  { lvl: 12, elite: false, party: 2, mod: [1, 1], bare: true },
  { lvl: 0, elite: true, party: 1, mod: [1, 1], noLevel: true },
  { lvl: 3.5, elite: false, party: 1, mod: [0.8, 0.9], opts: { scale: 0.7 } },
];
const withBare = (bare, fn) => {
  const df = D.sys.difficulty, pc = D.sys.pace;
  if (bare) { delete D.sys.difficulty; delete D.sys.pace; }
  try { return fn(); } finally { D.sys.difficulty = df; D.sys.pace = pc; }
};
ENEMY_IDS.forEach((id, i) => CFG.forEach((c, j) => {
  reseed(100 + i * 10 + j);
  const w = mkWorld({ seed: 7 + i * 13 + j, level: c.noLevel ? null : { lvl: c.lvl, floor: 1 + (j % 5) }, mod: c.mod, heroes: Array.from({ length: c.party }, () => [0, 0]) });
  const r = withBare(c.bare, () => {
    const e = AI.makeEnemy(w, id, 100 + i, 200 + j, c.opts);
    const v0 = enemyView(e), c0 = RS.calls;
    const aff = AFFIX[(i + j) % AFFIX.length], aff2 = j % 2 ? MO.rollAffix(w) : null;
    MO.applyAffix(w, e, aff); if (aff2) MO.applyAffix(w, e, aff2);
    const reach = e.moves.map((m) => AI.MOVES[m].reach(e, e.def.atk));
    return { v0, c0, aff, aff2, v1: enemyView(e), reach, max: AI.maxReach(e) };
  });
  out.make.push({ id, c: j, r, calls: RS.calls, probe: w.rng.next() });
}));

// ---------- боссы: make, набор приёмов по фазам ----------
const BCFG = [
  { lvl: 1, floor: 1, party: 1, mod: [1, 1] },
  { lvl: 9, floor: 2, party: 3, mod: [1.2, 1.1] },
  { lvl: 22, floor: 5, party: 5, mod: [1, 1], bare: true },
  { lvl: 0, floor: 0, party: 1, mod: [1, 1], noLevel: true },
];
BOSS_IDS.forEach((id, i) => BCFG.forEach((c, j) => {
  reseed(500 + i * 10 + j);
  const w = mkWorld({ seed: 3 + i, level: c.noLevel ? null : { lvl: c.lvl, floor: c.floor }, mod: c.mod, heroes: Array.from({ length: c.party }, () => [0, 0]) });
  const b = withBare(c.bare, () => B.make(w, id, 300, 400, null));
  out.boss.push({ id, c: j, v: bossView(b), calls: RS.calls });
}));
BOSS_IDS.forEach((id) => {
  const w = mkWorld({ seed: 1, heroes: [[0, 0]] });
  reseed(1);
  const b = B.make(w, id, 0, 0, null);
  const def = D.bosses[id], els = [b.baseEl, 'nope', ...Object.keys(B.EXTRA)];
  for (let p = 0; p < def.phases.length + 1; p++) for (const el of els) {
    b.phase = p; b.baseEl = el;
    let r;
    try { r = B.pool(b).map((x) => [x[0], prmView(x[1])]); } catch (err) { r = 'throw'; }
    out.pool.push({ id, p, el, r, at: def.phases[p] ? n0(def.phases[p].at) : null, pel: def.phases[p] ? s0(def.phases[p].el) : null });
  }
});

// ---------- режимы: разлом, Бездна, благословения, аффиксы, погода ----------
function mkProfile(cleared, heroLvl) {
  const p = SA.Profile.fresh();
  for (let i = 0; i < cleared; i++) p.cleared[LEVELS[i]] = { count: 1, best: 1 };
  p.heroProg[p.activeHero] = { level: heroLvl, xp: 0 };
  return p;
}
const PROFILES = [[0, 1], [5, 8], [12, 20], [LEVELS.length, 30], [LEVELS.length, 1], [3, 14], [LEVELS.length - 1, 25]];
const SEEDS = [1, 2, 3, 7, 42, 99, 1234, 777777, 4000000000, 123456789, 2147483647, 31337];
for (let s = 0; s < 18; s++) SEEDS.push(1000 + s * 7919);
const lvView = (L) => [L.id, s0(L.name), L.map, n0(L.floor), n0(L.lvl), L.rooms.slice(), n0(L.waves), L.enemies.slice(), s0(L.elite), L.boss ? L.boss.id : null, L.boss ? s0(L.boss.room) : null];
out.modes.rift = PROFILES.map(([cl, hl]) => {
  const p = mkProfile(cl, hl);
  return { cl, hl, cand: MO.riftCandidates(D, p), r: SEEDS.map((seed) => {
    const R = MO.makeRift(D, p, seed), A = MO.makeAbyssBlock(D, p, seed), A2 = MO.makeAbyssBlock(D, p, seed + 3 * 7919);
    return [[R.mode, R.seed, lvView(R.level), R.baseId, R.tier, R.weather, R.tide, R.randomEl, R.affixRate, R.stashRooms], [lvView(A.level), A.bosses, A.weather], [lvView(A2.level), A2.bosses, A2.weather]];
  }) };
});
out.modes.bless = [5, 17, 2024].map((seed) => {
  const w = mkWorld({ seed, heroes: [[0, 0], [0, 0]] });
  w.heroes[0].hp = 30; w.heroes[1].hp = 80; w.heroes[1].maxHp = 140;
  const steps = [];
  for (let i = 0; i < 30; i++) {
    const opt = MO.blessingOptions(D, w);
    if (i === 12) w.heroes[1].down = true;
    if (opt.length) MO.applyBlessing(w, opt[(i * 7 + seed) % opt.length]);
    steps.push([opt.map((b) => b.id), Object.keys(w.bless).map((k) => [k, w.bless[k]]), Object.keys(w.blessCount).map((k) => [k, w.blessCount[k]]), w.heroes.map((h) => [h.hp, h.dmgMul, h.speed, n0(h.leech), n0(h.critBonus)])]);
  }
  return { seed, steps, probe: w.rng.next() };
});
out.modes.affix = AFFIX.map((id, i) => {
  const w = mkWorld({ seed: 11 + i, level: { lvl: 4, floor: 2 }, heroes: [[0, 0]] });
  reseed(40 + i);
  const e = AI.makeEnemy(w, ENEMY_IDS[i * 5 % ENEMY_IDS.length], 50, 60);
  MO.applyAffix(w, e, id); e.spawnT = 0; e.hp = e.maxHp * 0.5;
  MO.updateAffix(w, e, 0.5); MO.onDeath(w, e);
  return { id, v: enemyView(e), hz: w.hazards.map(hzView) };
});
const WEATHER = Object.keys(D.sys.weather), ELS = Object.keys(D.elements);
out.modes.setw = [];
WEATHER.forEach((id, i) => [undefined, ELS[i % ELS.length], ELS[(i + 3) % ELS.length]].forEach((tide, j) => {
  const w = mkWorld({ seed: 60 + i * 3 + j, heroes: [[0, 0], [0, 0]] });
  w.tide = j === 0 && i % 2 ? 'fire' : null;
  MO.setWeather(w, id, tide);
  out.modes.setw.push({ id, tide: tide === undefined ? null : tide, t0: w.tide === undefined ? null : w.tide, r: [w.weather, Object.keys(w.elBonus).map((k) => [k, w.elBonus[k]]), s0(w.tide), w.staminaK,
    [w.wx.speed, w.wx.enemySpeed, w.wx.vision, w.wx.ult, w.wx.enemyDmg, w.wx.wind, w.wx.windA, w.wx.windX, w.wx.windY], w.heroes.every((h) => h.elBonus === w.elBonus), w.weatherT], probe: w.rng.next() });
}));
WEATHER.forEach((id) => {   // неизвестная погода и «нет погоды»
  if (id !== WEATHER[0]) return;
  for (const bad of ['nope']) { const w = mkWorld({ seed: 5, heroes: [] }); MO.setWeather(w, bad, 'water'); out.modes.setw.push({ id: bad, tide: 'water', t0: null, r: [w.weather, Object.keys(w.elBonus).map((k) => [k, w.elBonus[k]]), s0(w.tide), w.staminaK, [w.wx.speed, w.wx.enemySpeed, w.wx.vision, w.wx.ult, w.wx.enemyDmg, w.wx.wind, w.wx.windA, w.wx.windX, w.wx.windY], true, w.weatherT], probe: w.rng.next() }); }
});
// сюжетная погода: выбор по этажу и смена по ходу уровня (без боя), затем погода в бою (дождь, гроза, звёзды)
out.modes.startw = [];
[1, 2, 3, 4, 5, 0, 6, 2.5].forEach((floor, i) => [0, 1, 2].forEach((k) => {
  const { nav, room } = mkNav(900 + i, Math.max(1, Math.min(5, Math.round(floor))), null, false);
  const w = mkWorld({ seed: 70 + i * 5 + k, nav, level: { lvl: 3 + i, floor }, heroes: [[room.x, room.y], [room.x + 20, room.y]] });
  MO.startWeather(w, floor);
  const seq = [[w.weather, w.weatherLeft, w.weatherPool ? w.weatherPool.slice() : null]];
  for (let s = 0; s < 400; s++) { frame(w, 1, { weather: true }); if (s % 37 === 0) seq.push([w.weather, w.weatherLeft, w.wx.windA, w.staminaK]); }
  out.modes.startw.push({ floor, k, seq, ev: w.events.map(evView), probe: w.rng.next() });
}));
out.modes.combat = [];
['rain', 'storm', 'stars', 'heat', 'clear', 'storm', 'stars'].forEach((wid, i) => {
  const { nav, room } = mkNav(950 + i, 3, null, i % 2 === 1);
  const w = mkWorld({ seed: 80 + i, nav, level: i === 4 ? null : { lvl: 2 + i * 3, floor: 3 }, heroes: [[room.x, room.y], [room.x - 30, room.y + 10]] });
  if (i >= 5) w.heroes[1].down = true;
  reseed(90 + i);
  for (let k = 0; k < 3; k++) { const e = AI.makeEnemy(w, ENEMY_IDS[(i * 3 + k) % ENEMY_IDS.length], room.x + 40 * k, room.y + 30, { noSpawnAnim: true }); w.enemies.push(e); }
  MO.setWeather(w, wid);
  for (let s = 0; s < 240; s++) { frame(w, 0.25, { weather: true, moveHero: true }); if (s === 120) w.enemies[0].dead = true; }
  out.modes.combat.push({ wid, i, en: w.enemies.map(enemyView), he: w.heroes.map(heroView), t: w.weatherT, ...tail(w) });
});

// ---------- обычные враги и стражи в бою (стенд с настоящим ai.js / guards.js / modes.js) ----------
function simCase(i, types, opt) {
  const { nav, room } = mkNav(2000 + i * 31, 1 + (i % 5), null, i % 3 === 1);
  const lid = LEVELS[i % LEVELS.length];
  const w = mkWorld({ seed: 5000 + i, nav, level: { lvl: 1 + (i * 3) % 25, floor: 1 + (i % 5), enemies: D.levels[lid].enemies.slice() }, heroes: opt.party === 2 ? [[room.x, room.y], [room.x + 26, room.y - 12]] : [[room.x, room.y]] });
  reseed(7000 + i);
  types.forEach((t, k) => {
    const pt = nav.randomSpawn(w.rng, room.x, room.y, 140, D.enemies[t].r + 2, w.player, 50) || [room.x + 40, room.y + 40];
    const e = AI.makeEnemy(w, t, pt[0], pt[1], { elite: k === 2 });
    if (opt.affix && k === 1) MO.applyAffix(w, e, opt.affix);
    w.enemies.push(e);
  });
  const snaps = [];
  for (let f = 0; f < 600; f++) {
    if (f === 100 && w.enemies[2]) w.enemies[2].hp = w.enemies[2].maxHp * 0.4;
    if (f === 150 && w.enemies[0]) w.enemies[0].status.stun = 0.6;
    if (f === 250 && w.enemies[1]) { w.enemies[1].status.slow = 2; w.enemies[1].status.slowPct = 0.5; }
    if (f === 330 && w.enemies[0]) { const s = w.enemies[0].status; s.burn = 3; s.burnDps = 2; s.burnStacks = 1; }
    if (f === 420 && w.enemies[1]) w.enemies[1].status.stun = 0.3;
    if (f === 330 && w.enemies[1]) { const s = w.enemies[1].status; s.toxin = 2; s.toxinDps = 1.5; s.toxinStacks = 2; }
    if (f === 480 && w.enemies[1]) w.enemies[1].dead = true;   // погиб (в том числе на замахе): зона удара исчезает
    frame(w, 1 / 60, { moveHero: true, enemies: true, hz: true });
    if (f % 60 === 59) snaps.push([w.enemies.map(enemyView), w.heroes.map(heroView), w.hazards.length, w.projectiles.length, w.timers.length, RS.calls]);
  }
  return { types, opt, snaps, ...tail(w) };
}
ENEMY_IDS.forEach((t, i) => {
  const mix = [t, t, ENEMY_IDS[(i * 7 + 3) % ENEMY_IDS.length]];
  out.sim.push(simCase(i, mix, { party: i % 4 === 0 ? 2 : 1, affix: i % 2 ? AFFIX[(i >> 1) % AFFIX.length] : null }));
});

// ---------- боссы в бою: фазы, ярость, выбор приёмов, замах (bosses.update без механизмов арены) ----------
function bossCase(id, i, seed) {
  const { nav, room } = mkNav(3000 + i * 17 + seed, 1 + (i % 5), null, seed % 2 === 1);
  const lid = LEVELS[(i * 3) % LEVELS.length];
  const w = mkWorld({ seed: 6000 + i * 10 + seed, nav, level: { lvl: 2 + i, floor: 1 + (i % 5), enemies: D.levels[lid].enemies.slice() }, heroes: [[room.x - 50, room.y + 30]] });
  reseed(8000 + i * 10 + seed);
  const b = B.make(w, id, room.x + 40, room.y - 20, { x: room.x, y: room.y, r: room.r });
  w.enemies.push(b);
  const def = D.bosses[id], snaps = [];
  for (let f = 0; f < 720; f++) {
    if (f === 200 && def.phases[1]) b.hp = b.maxHp * (def.phases[1].at - 0.01);
    if (f === 420) b.hp = b.maxHp * Math.min(0.29, def.phases[2] ? def.phases[2].at - 0.01 : 0.29);
    if (f === 300) b.status.slow = 1.5;
    frame(w, 1 / 60, { moveHero: true, enemies: 'boss', hz: true });
    if (f % 60 === 59) snaps.push([bossView(b), w.enemies.length, w.hazards.length, w.projectiles.length, w.timers.length, RS.calls]);
  }
  return { id, seed, snaps, en: w.enemies.map((e) => (e === b ? null : enemyView(e))), ...tail(w) };
}
BOSS_IDS.forEach((id, i) => [1, 2].forEach((seed) => out.bsim.push(bossCase(id, i, seed))));

// ---------- каждый приём боссов по отдельности (generic) в каждой фазе ----------
BOSS_IDS.forEach((id, i) => {
  const def = D.bosses[id];
  for (let p = 0; p < def.phases.length; p++) {
    const w0 = mkWorld({ seed: 1, heroes: [[0, 0]] }); reseed(1);
    const b0 = B.make(w0, id, 0, 0, null); b0.phase = p;
    B.pool(b0).forEach((x, k) => {
      const { nav, room } = mkNav(4000 + i * 7 + p, 1 + (i % 5), null, k % 3 === 2);
      const lid = LEVELS[(i + k) % LEVELS.length];
      const w = mkWorld({ seed: 9000 + i * 100 + p * 10 + k, nav, level: { lvl: 3 + i, floor: 1 + (i % 5), enemies: D.levels[lid].enemies.slice() }, heroes: [[room.x - 60, room.y + 40]] });
      reseed(9500 + i * 100 + p * 10 + k);
      const b = B.make(w, id, room.x + 30, room.y - 10, k % 4 === 3 && x[0] !== 'decoys' ? null : { x: room.x, y: room.y, r: room.r });
      b.phase = p; b.tgt = w.player; b.spawnT = 0;
      if (k % 2) { b.tele = 0.65; b.lead = 0.8; b.projK = 1.5; }
      w.enemies.push(b);
      SA.Arena.attach(w, b);
      const d = B.generic(w, b, x[0], x[1] || {});
      for (let f = 0; f < 300; f++) { if (f === 40 && k % 5 === 4) b.dead = true; frame(w, 1 / 60, { moveHero: true, windCue: b, hz: true }); }
      out.pat.push({ id, p, k, name: x[0], d, b: bossView(b), en: w.enemies.map((e) => (e === b ? null : enemyView(e))), ...tail(w) });
    });
  }
});

// ---------- питомцы ----------
const PET_IDS = Object.keys(D.sys.pets);
PET_IDS.forEach((id, i) => [1, 3, 5, 9].forEach((lvl, j) => {
  const pr = SA.Profile.fresh(); pr.pets[id] = { lvl }; pr.activePet = id;
  const { nav, room } = mkNav(5000 + i * 5 + j, 1 + ((i + j) % 5), null, j === 2);
  const kind = ['bolt', 'bite', 'breath'].includes(D.sys.pets[id].ability) || j === 3 ? 'hub' : 'dungeon';
  const w = mkWorld({ seed: 300 + i * 10 + j, nav, kind, profile: pr, level: { lvl: 4, floor: 2 }, heroes: [[room.x, room.y]] });
  reseed(400 + i * 10 + j);
  const h = w.player; h.hp = j === 1 ? 100 : 40; h.face = 0.3 * j;
  w.pet = PE.make(w, id);
  const made = [petView(w.pet), n0(w.petCollectR)];
  for (let k = 0; k < 2; k++) { const e = AI.makeEnemy(w, ENEMY_IDS[(i + k * 9) % ENEMY_IDS.length], room.x + 60 + 30 * k, room.y + 20, { noSpawnAnim: true }); w.enemies.push(e); }
  const snaps = [];
  for (let f = 0; f < 900; f++) {
    if (f === 30) h.status.curse = 5;
    if (f === 60) h.status.slow = 4;
    if (f === 90) h.status.burn = 3;
    if (f === 200) { h.status.poison = 4; h.hp = 30; }
    if (f === 260) { h.status = {}; h.status.shockImm = 4; }
    if (f === 300) h.status.slow = 2;
    if (f === 450) { const r2 = nav.rooms[(nav.rooms.indexOf(room) + 1) % nav.rooms.length]; h.x = r2.x; h.y = r2.y; }
    if (f === 600) w.enemies[0].dead = true;
    frame(w, 1 / 60, { moveHero: true, pets: true });
    if (f % 60 === 59) snaps.push([petView(w.pet), heroView(h), w.enemies.map((e) => [n0(e.tauntT), n0(e.status.wet)])]);
  }
  out.pets.push({ id, lvl, kind, made, snaps, ...tail(w) });
}));

// ---------- стражи: расписание замаха warn ----------
out.guards = [[0.7, 1.2], [0.9], [0.8, 1.15, 1.5], [0.55], [1, 1.8], [0.65], [0.7, 1.6], [0.2, 0.3, 1.4], [0.01], [2.5, 2.6, 4]].map((ts, i) => {
  const w = mkWorld({ seed: 1, heroes: [[0, 0]] });
  const e = { kind: 'enemy', dead: false, windT: 0, windD: 0, status: {} };
  G.warn(w, e, ts);
  const log = [[0, n0(e.windT), n0(e.windD)]];
  for (let f = 0; f < 300; f++) { const t0 = e.windT; frame(w, 1 / 60, {}); if (e.windT !== t0) log.push([f, e.windT, e.windD]); }
  return { ts, log };
});

const file = path.join(__dirname, 'parity_creatures.json');
fs.writeFileSync(file, JSON.stringify(out));
const sz = fs.statSync(file).size;
console.log('parity_creatures.json:', (sz / 1048576).toFixed(2), 'МБ;', 'make', out.make.length, 'boss', out.boss.length, 'pool', out.pool.length, 'sim', out.sim.length, 'bsim', out.bsim.length, 'pat', out.pat.length, 'pets', out.pets.length);
