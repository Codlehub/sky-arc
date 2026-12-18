// Эталон для проверки паритета C# с JS: запускает настоящие файлы src/core в node и пишет parity_expected.json.
// Math.random и часы подменяются воспроизводимыми, поэтому те же вычисления можно повторить в C#.
// Запуск: node parity_gen.js (~3 мин; пишет parity_expected.json)
process.env.TZ = 'UTC';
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
let rnd = mulberry(999), randCalls = 0;
const M = {};
for (const k of Object.getOwnPropertyNames(Math)) M[k] = Math[k];
M.random = () => { randCalls++; return rnd(); };
// Math.hypot, sin, cos, atan2, exp — настоящие: ядро C# считает их как V8 (JsMath.cs), сравнение точное
function FakeDate() { return new Date(NOW); }
FakeDate.now = () => NOW;

const ctx = { window: {}, console, Math: M, Date: FakeDate, performance: { now: () => 0 }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
// все файлы ядра в порядке index.html (без coop.js: сети в тестах нет)
const CORE = ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game', 'guide', 'tour'];
for (const f of CORE) load('src/core/' + f + '.js');
const SA = ctx.SA, U = SA.U, D = SA.loadData(ctx.SKY_DATA), P = SA.Profile, C = SA.Combat;
SA.DATA = D;
P.init(D); C.init(D);
const reset = (seed) => { rnd = mulberry(seed); randCalls = 0; };
const out = {};

// 1. ГСЧ
out.rng = {};
for (const seed of [1, 42, 777, 4242, 123456789]) { const r = new U.RNG(seed); out.rng[seed] = Array.from({ length: 20 }, () => r.next()); }
{
  const r = new U.RNG(2024), arr = ['a', 'b', 'c', 'd', 'e'], d = [];
  for (let i = 0; i < 40; i++) d.push([r.range(-3, 7.5), r.int(0, 9), r.pick(arr), r.chance(0.3)]);
  out.rngDerived = d;
}

// 2. Стихии
out.elementMult = {};
const els = Object.keys(D.elements).concat(['', 'none']);
for (const a of els) for (const b of els) out.elementMult[a + '|' + b] = C.elementMult(a, b);

// 3. Удары
out.hits = [];
{
  const gen = mulberry(31337), pick = (arr) => arr[Math.floor(gen() * arr.length)];
  const elist = Object.keys(D.elements);
  for (let i = 0; i < 300; i++) {
    const el = pick(elist), tEl = gen() < 0.1 ? null : pick(elist);
    const player = {
      weapon: { el, atk: Math.floor(gen() * 140) + 10, critBonus: gen() < 0.5 ? 0 : gen() * 0.2 }, dmgMul: 0.8 + gen(), x: gen() * 400, y: gen() * 400,
      elBonus: gen() < 0.3 ? { [el]: 1.15 } : {}, buffTime: gen() < 0.3 ? 1 : 0, buffMult: 1.3, decoyBuff: gen() < 0.3 ? 2 : 0, critBonus: gen() < 0.3 ? 0.06 : 0,
    };
    const target = {
      el: tEl, x: gen() * 400, y: gen() * 400, face: gen() * 6.28 - 3.14, vulnTime: gen() < 0.3 ? 1 : 0, shieldTime: gen() < 0.2 ? 1 : 0, front: gen() < 0.3 ? 0.4 : 0,
      status: { wet: gen() < 0.3 ? 1 : 0, mark: gen() < 0.3 ? 1 : 0, curse: gen() < 0.3 ? 1 : 0, curseStacks: Math.floor(gen() * 4) },
    };
    const baseMult = 0.3 + gen() * 3;
    const opts = gen() < 0.5 ? null : { el: gen() < 0.5 ? pick(elist) : undefined, noBuff: gen() < 0.3, ignoreFront: gen() < 0.3 };
    const r1 = gen(), r2 = gen();
    const input = JSON.parse(JSON.stringify({ player, target, baseMult, opts, r1, r2 }));
    let seq = [r1, r2], si = 0;
    M.random = () => seq[si++];
    const res = C.playerHit(player, target, baseMult, opts);
    M.random = () => { randCalls++; return rnd(); };
    input.res = res; input.decoyAfter = player.decoyBuff;
    out.hits.push(input);
  }
}
out.takes = [];
for (const [raw, def] of [[10, 0], [33.3, 7], [120, 82], [1, 500], [57.5, 15], [999, 164]]) out.takes.push([raw, def, C.playerTakes({ def }, raw)]);
out.apply = [];
reset(4646);   // applyElement тратит Math.random (свет, пыльца фей)
for (const el of Object.keys(D.elements)) for (const boss of [false, true]) for (const pre of [{}, { ccImmune: 1, burn: 2, burnStacks: 3, burnDps: 9, toxinStacks: 1, toxinDps: 2, curseStacks: 2 }]) {
  const target = { status: Object.assign({}, pre) };
  C.applyElement(target, el, 37, boss);
  out.apply.push({ el, boss, pre, status: target.status });
}

// 4. Геометрия зон
out.inShape = [];
{
  const gen = mulberry(555);
  for (let i = 0; i < 400; i++) {
    const kinds = ['circle', 'ring', 'cone', 'arc', 'line'], kind = kinds[Math.floor(gen() * 5)];
    const s = { kind, x: gen() * 300, y: gen() * 300, r: 20 + gen() * 200, r1: gen() * 100, r2: 100 + gen() * 100, gapA: gen() * 6.28 - 3.14, gapW: gen() < 0.5 ? 0 : gen() * 2, a: gen() * 6.28 - 3.14, w: gen() * 120, len: gen() * 300 };
    const px = gen() * 400, py = gen() * 400, pr = gen() < 0.5 ? 0 : gen() * 20;
    out.inShape.push({ s, px, py, pr, res: C.inShape(s, px, py, pr) });
  }
}

// 5. Профиль: формулы и форма сохранения
out.xpNeed = []; for (let l = 1; l <= 35; l++) out.xpNeed.push(P.xpNeed(l));
reset(1234);
out.round = [0.5, 1.5, 2.5, -0.5, -1.5, 0.49999999999999994, 1e15 + 1, 2.4999].map((v) => M.round(v));
out.weaponStats = [];
{
  const p = P.fresh();
  for (const id of Object.keys(D.weapons).slice(0, 40)) {
    for (const [plus, arch, extras] of [[0, undefined, undefined], [3, 'b', [{ k: 'atkPct', v: 7 }, { k: 'leech', v: 2 }, { k: 'haste', v: 5 }, { k: 'crit', v: 3 }]]]) {
      const st = P.weaponStats(p, { uid: 'x', id, plus, arch, extras });
      out.weaponStats.push({ id, plus, arch: arch || null, extras: extras || null, atk: st.atk, mode: st.mode, charged: st.charged, thrown: st.thrown, archName: st.arch, archSkill: st.archSkill, speedK: st.speedK, critBonus: st.critBonus, lifesteal: st.props.lifesteal || 0 });
    }
  }
}
out.heroStats = [];
{
  const p = P.fresh();
  for (const id of D.heroOrder) for (const lvl of [1, 7, 20, 35]) for (const comp of [false, true]) {
    p.heroProg[id] = { level: lvl, xp: 0 };
    out.heroStats.push(Object.assign({ id, lvl, comp }, P.heroStats(p, id, comp)));
  }
}
reset(777);
out.rollWeapon = [];
{
  const g = mulberry(4321);
  for (const id of Object.keys(D.weapons)) out.rollWeapon.push({ id, roll: P.rollWeapon(id, g) });
}

// Сохранение: те же часы и ГСЧ → байт в байт.
reset(2025);
const fresh = P.fresh();
out.freshJson = JSON.stringify(fresh);
{
  const p = P.fresh();
  p.coins = 1234; p.zcoin = 55; p.shards = 3; p.ownedHeroes.push('fox'); p.heroProg.fox = { level: 12, xp: 345 }; p.party = ['fox'];
  const w = P.addWeaponDrop(p, 'w_thorn_blade', { arch: 'b', extras: [{ k: 'crit', v: 4 }] }, false);
  P.addWeaponDrop(p, 'w_novice_sword', null, true); w.plus = 2;
  p.stacks.pollen = 7; p.sets[1].weapon = w.uid; p.sets[1].skill = 'slash_wave'; p.ownedSkills.push('slash_wave'); p.skillRanks.slash_wave = { rank: 3, branch: 'a' };
  p.chestPity.premium = { rare: 2, epic: 5 }; p.chestHistory.push({ t: 5, type: 'premium', id: 'w_fey_fan', rarity: 'common' }); p.chestOpened = 1;
  p.purchases.push({ orderId: 'A', sku: 'zcoin_100', zc: 100, t: 6 });
  p.cleared['1.1'] = { count: 2, best: 77.5 }; p.firstRewards['1.1'] = true; p.tiers['1.1'] = 2; p.bestiary.petal_spirit = 1;
  P.startRun(p);
  p.pets.spark = { lvl: 2 }; p.activePet = 'spark';
  p.quests = { day: '2026-11-09', done: { crates: true }, once: {}, active: { id: 'garden', step: 0, can: true, beds: [true, null, true] } };
  p.skins = { owned: ['dawn'], hero: { hunter: 'dawn' } };
  p.abyss = { bestDepth: 11, bestTime: 123.25, runs: 2 }; p.riftWins = 1; p.tutorialDone = true;
  p.stats = { kills: 10, deaths: 1, runs: 3, playTime: 456.5 };
  p.settings.sound = 0.25; p.futureField = { a: [1, 2] };
  out.webSave = JSON.stringify(p);
  reset(2026);
  out.webSaveRoundtrip = JSON.stringify(P.migrate(JSON.parse(out.webSave)));
}
{
  const p = P.fresh();
  p.saveVersion = 1; p.level = 9; p.xp = 12; p.activeSkill = 'hunter_mark'; delete p.heroProg; delete p.sets; delete p.activeSet; delete p.pets; delete p.settings.music; delete p.stats.deaths;
  p.chestPity = { floor: { rare: 1, epic: 2 } };
  p.ownedHeroes = ['hunter', 'angel'];
  out.v1Save = JSON.stringify(p);
  out.v1Migrated = JSON.stringify(P.migrate(JSON.parse(out.v1Save)));
}

// 6. Карты
out.nav = {};
for (const map of ['sak1', 'lun3', 'f4_2', 'hub']) {
  const n = new SA.NavGrid(D.nav[map]);
  let clrSum = 0; for (let i = 0; i < n.clr.length; i++) clrSum += n.clr[i];
  const reach = n.computeReach(n.start[0], n.start[1], SA.World.PLAYER_R);
  let reachN = 0; for (let i = 0; i < reach.length; i++) reachN += reach[i];
  const flow = new SA.NavGrid.FlowField(n, 8);
  flow.build(n.start[0], n.start[1]);
  let flowSum = 0; for (let i = 0; i < flow.dist.length; i++) flowSum += flow.dist[i];
  const dirs = [];
  const gen = mulberry(99);
  for (let i = 0; i < 200; i++) { const x = gen() * n.pxW, y = gen() * n.pxH, d = flow.dir(x, y); dirs.push([x, y, d, flow.distAt(x, y)]); }
  const regs = n.rooms.map((r) => { const g = n.computeRoomRegion(r); let dd = 0; for (const c of g.cells) dd += g.doorDist[c]; return { id: r.id, cells: g.cells.length, doors: g.doors.length, maxD: g.maxDoorDist, dd, dx: g.doors.map((d) => d.x), dy: g.doors.map((d) => d.y) }; });
  const near = [];
  for (let i = 0; i < 100; i++) { const x = gen() * n.pxW, y = gen() * n.pxH, r = 4 + gen() * 16; near.push([x, y, r, n.nearestFree(x, y, r, 12), n.safeDrop(x, y, r), n.free(x, y, r), n.los(x, y, n.start[0], n.start[1])]); }
  const spawnRng = new U.RNG(4711), spawns = [];
  for (let i = 0; i < 50; i++) spawns.push(n.randomSpawn(spawnRng, n.start[0], n.start[1], 120, 12, { x: n.start[0], y: n.start[1] }, 30));
  const moves = [];
  { // движение с автообходом по случайным рывкам
    const ent = { x: n.start[0], y: n.start[1], r: 9, reachOnly: true, steer: true };
    const s0 = n.nearestFree(ent.x, ent.y, 9, 40, (x, y) => n.isReach(x, y)); ent.x = s0[0]; ent.y = s0[1];
    for (let i = 0; i < 2000; i++) {
      const a = gen() * 6.283, L = gen() * 40;
      const ok = n.move(ent, Math.cos(a) * L, Math.sin(a) * L);
      moves.push([ent.x, ent.y, ok]);
    }
  }
  out.nav[map] = { clrSum, reachN, flowSum, dirs, regs, near, spawns, moves };
}

// 7. Прогон кадров: целые забеги на нынешних процедурных картах — тот же бот, те же случайные числа, тот же ход игры.
// Свой контекст ядра (как в parity_flow_gen.js): часы, местное время (UTC), Math.random со счётчиком, uid со своим счётчиком,
// setTimeout — по времени игры (как отложенные вызовы Game.cs: идут в начале Game.update), U.RNG со счётчиком вызовов (мировой ГСЧ).
// Бот: в бою — к первому живому врагу по полю потока (вплотную — кружит), бьёт всегда, изредка кувырок и навык, ульта по готовности;
// вне боя — по стрелке цели; после уровня — к порталу «дальше» (иначе к первому) и действие (не раньше 2,5 с после победы); в хабе — задания, ворота, маунт, обход NPC.
// Окно награды босса и благословения выбирает «интерфейс» сразу (вариант по счётчику выборов).
out.trace = {};
{
  const TNOW = Date.UTC(2026, 10, 18, 12, 0, 0);   // 18.11.2026: идёт осенний праздник (жетоны, праздничная лавка)
  const clock = { now: TNOW }, st = { calls: 0, rnd: mulberry(1), uid: 5000 }, timeouts = [];
  const M2 = {};
  for (const k of Object.getOwnPropertyNames(Math)) M2[k] = Math[k];
  M2.random = () => { st.calls++; return st.rnd(); };
  class FakeDate2 extends Date {
    constructor(...a) { if (a.length === 0) super(clock.now); else super(...a); }
    static now() { return clock.now; }
  }
  const ctx2 = { console: { log() {}, warn() {}, error() {} }, Math: M2, Date: FakeDate2, performance: { now: () => 0 }, setTimeout: (fn, ms) => { timeouts.push({ t: ms / 1000, fn }); return 0; } };
  ctx2.window = ctx2; vm.createContext(ctx2);
  const l2 = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx2, { filename: f });
  l2('data/bundle.js');
  for (const f of CORE) l2('src/core/' + f + '.js');
  const S2 = ctx2.SA, U2 = S2.U, D2 = S2.loadData(ctx2.SKY_DATA), P2 = S2.Profile;
  S2.DATA = D2;
  S2.U.uid = (p) => (p || 'u') + (st.uid++).toString(36) + Math.floor(M2.random() * 1e4).toString(36);
  // мировой ГСЧ со счётчиком: та же последовательность, плюс state() — внутреннее состояние mulberry32 (C# читает поле s)
  const RNG0 = U2.RNG;
  U2.RNG = function (seed) {
    RNG0.call(this, seed);
    const nx = this.next, s0 = seed >>> 0; let n = 0;
    this.next = () => { n++; return nx(); };
    this.state = () => (s0 + Math.imul(n, 0x6D2B79F5)) >>> 0;
  };

  const PICKS = { reward: 0, bless: 0 };
  const W = (id) => D2.weapons[id];
  // Профиль «дошёл до уровня lid»: уровень героя, пройденные уровни, лучшее оружие и броня этажа (как tools/sim_test.js).
  function profFor(lid, o) {
    o = o || {};
    const p = P2.fresh(), L = D2.levels[lid];
    p.heroProg.hunter = { level: o.lvl || L.lvl, xp: 0 };
    for (const l of D2.levelOrder) { if (l === lid && !o.all) break; p.cleared[l] = { count: 1, best: 1 }; }
    if (!o.tutorial) p.tutorialDone = true;
    if (!o.noGear) {
      const ws = (f) => Object.keys(D2.weapons).filter((id) => f(W(id))).sort((a, b) => W(b).atk - W(a).atk)[0];
      const wid = ws((d) => d.floor === L.floor && !d.relic && d.cls === 'sword') || ws((d) => d.floor === L.floor && !d.relic);
      const aid = Object.keys(D2.armor).filter((id) => D2.armor[id].floor === L.floor).sort((a, b) => D2.armor[b].def - D2.armor[a].def)[0];
      const wi = P2.addInstance(p, wid); wi.plus = 2; p.equip.weapon = wi.uid; p.sets[0].weapon = wi.uid;
      p.equip.armor = P2.addInstance(p, aid).uid;
    }
    if (o.party) {
      p.ownedHeroes = D2.heroOrder.filter((id) => D2.heroes[id].art);
      p.party = p.ownedHeroes.filter((id) => id !== 'hunter').slice(0, o.party);
      for (const id of p.ownedHeroes) p.heroProg[id] = { level: L.lvl, xp: 0 };
    }
    if (o.pet) { p.pets[o.pet] = { lvl: 3 }; p.activePet = o.pet; }
    if (o.mount) { p.mounts.owned = [o.mount]; p.mounts.active = o.mount; }
    if (o.tier) p.tiers[lid] = o.tier;
    p.coins = 500;
    return p;
  }

  function trace(name, cfg) {
    st.rnd = mulberry(cfg.seed || 4242); st.calls = 0; st.uid = 5000; clock.now = cfg.now || TNOW;
    timeouts.length = 0; PICKS.reward = 0; PICKS.bless = 0;
    const store = {}, storage = { get: (k) => (k in store ? store[k] : null), set: (k, v) => { store[k] = v; } };
    let game = null;
    const EV = {}, UI = { scenes: [], panels: [], runEnd: [], reward: 0, bless: 0, ach: 0 };
    const ui = {
      onScene(sc) { UI.scenes.push(sc); }, onEvents(evs) { for (const e of evs) EV[e.type] = (EV[e.type] || 0) + 1; },
      openPanel(a) { UI.panels.push(a); }, onRunEnd(reason) { UI.runEnd.push(reason); }, achievement(a) { UI.ach++; }, banner() {}, boss: null,
      // награда босса: вариант по очереди (0, 1, 2, …)
      showReward(ev) { UI.reward++; const o = ev.options[PICKS.reward++ % ev.options.length]; game.claimReward(ev, o); if (game.world) game.world.refreshPlayerStats(); },
      showBlessing(ev) { UI.bless++; const w = game.world; S2.Modes.applyBlessing(w, ev.options[PICKS.bless++ % ev.options.length]); w.awaitChoice = false; },
    };
    game = new S2.Game(D2, storage, ui);
    cfg.setup(game);
    const dt = 1 / 30, rows = [], B = { w: null, worlds: 0, quests: (cfg.quests || []).slice() };
    let f = 0;
    for (; f < cfg.max && B.worlds <= cfg.worlds; f++) {
      let w = game.world;
      if (w.kind === 'hub' && !game.profile.quests.active && B.quests.length) S2.Quests.start(game, B.quests.shift());
      if (!w.player.down && w.player.hp < w.player.maxHp * 0.4) w.player.hp = w.player.maxHp;   // бот почти бессмертен: длинные бои доходят до конца
      const inp = bot(game, B, dt, cfg);
      // отложенные вызовы (setTimeout) — как в C#: в начале Game.update
      for (let i = 0; i < timeouts.length; i++) { const q = timeouts[i]; q.t -= dt; if (q.t <= 0) { timeouts.splice(i--, 1); q.fn(); } }
      game.update(dt, inp);
      w = game.world;
      if (w !== B.seen) { B.seen = w; B.worlds++; }
      if (f % cfg.every === 0 || B.worlds > cfg.worlds || f === cfg.max - 1) rows.push(row(game, f));
    }
    // итог: события мира по видам (то, что ушло в ui.onEvents), вызовы интерфейса, сохранение профиля
    const events = Object.keys(EV).sort().map((k) => [k, EV[k]]);
    out.trace[name] = { every: cfg.every, max: cfg.max, worlds: cfg.worlds, frames: f, rows, events, ui: [UI.scenes.join(','), UI.panels.join(','), UI.runEnd.join(','), UI.reward, UI.bless, UI.ach], save: JSON.stringify(game.profile) };
  }
  function row(game, f) {
    const w = game.world, p = w.player, dg = w.dungeon;
    let sx = 0, sy = 0, shp = 0, alive = 0;
    for (const e of w.enemies) { sx += e.x; sy += e.y; shp += e.hp; if (!e.dead) alive++; }
    const tag = w.kind === 'dungeon' ? (w.mode + ':' + w.level.id) : ('hub:' + (w.hubScene || ''));
    return [f, st.calls, w.rng.state(), tag, p.x, p.y, p.hp, p.armor, p.ult, alive, sx, sy, shp, w.loot.length, w.hazards.length, w.projectiles.length,
      w.portals.length, w.chests.length, w.mounts.length, w.heroes.length, game.profile.coins, game.profile.zcoin, game.profile.shards,
      dg ? dg.clearedCount() : -1, dg ? (dg.finished ? 1 : 0) : -1, dg ? (dg.depth || 0) : -1, w.props.length, w.npcs.length];
  }
  // ---------- бот ----------
  function bot(game, B, dt, cfg) {
    const w = game.world, p = w.player, nav = w.nav, dg = w.dungeon;
    if (B.w !== w) { B.w = w; B.flow = new S2.NavGrid.FlowField(nav, S2.World.PLAYER_R); B.t = 0; B.key = null; B.kt = 0; B.visit = 0; B.fin = 0; }
    // путь к точке по своему полю потока; поле строится заново при смене цели и раз в 0,4 с
    const toward = (x, y, key) => {
      if (key !== B.key) { B.key = key; B.kt = 0; B.t = 0.4; B.flow.build(x, y); }
      else if ((B.t -= dt) <= 0) { B.t = 0.4; B.flow.build(x, y); }
      B.kt += dt;
      const d = B.flow.dir(p.x, p.y);
      if (d) return d;
      const a = U2.angTo(p.x, p.y, x, y);
      return [M2.cos(a), M2.sin(a)];
    };
    let d = null, interact = false, held = false;
    const hub = w.kind === 'hub';
    if (!hub) {
      if (dg.active) {
        const tgt = w.enemies.find((e) => !e.dead && !e.spawnT) || null;
        if (tgt) {
          d = toward(tgt.x, tgt.y, tgt);
          const dd = U2.dist(p.x, p.y, tgt.x, tgt.y);
          if (dd < 90 && dd >= 30 && nav.los(p.x, p.y, tgt.x, tgt.y)) {
            const a = U2.angTo(p.x, p.y, tgt.x, tgt.y), probe = { x: p.x, y: p.y, r: p.r, reachOnly: true };
            if (nav.move(probe, M2.cos(a) * 3, M2.sin(a) * 3) && U2.dist(probe.x, probe.y, tgt.x, tgt.y) < dd - 1) d = [M2.cos(a), M2.sin(a)];
          }
          if (dd < 30) { const a = U2.angTo(p.x, p.y, tgt.x, tgt.y); d = [-M2.sin(a), M2.cos(a)]; }
        }
      } else if (dg.finished && w.portals.length) {
        const pt = w.portals.find((q) => q.run || q.deeper || q.rush) || w.portals[0];
        const dd = U2.dist(p.x, p.y, pt.x, pt.y);
        B.fin += dt;   // у портала ждёт окно награды босса (оно открывается через 1,6 с после победы)
        if (dd < 24 || (B.key === pt && B.kt > 6 && dd < 44)) interact = B.fin > 2.5;
        else d = toward(pt.x, pt.y, pt);
      } else d = dg.objectiveDir();
    } else {
      const pr = game.profile;
      let tgt = null, use = 0;
      let bd = 1e9;
      for (const o of w.props) if (o.quest) { const q = U2.dist(p.x, p.y, o.x, o.y); if (q < bd) { bd = q; tgt = o; } }
      if (tgt) use = tgt.hold ? 2 : tgt.auto ? 0 : 1;
      else if (pr.quests.active && S2.Quests.targets(w, pr).other.length) { tgt = w.npcs.find((n) => n.door) || null; use = 1; }
      else if (cfg.ride && !p.mount && w.mounts.some((m) => !m.rider)) { tgt = w.mounts.find((m) => !m.rider); use = 1; }
      else if (w.npcs.length) {
        tgt = w.npcs[B.visit % w.npcs.length];
        if (U2.dist(p.x, p.y, tgt.x, tgt.y) < 50 || (B.key === tgt && B.kt > 6)) { B.visit++; tgt = w.npcs[B.visit % w.npcs.length]; }
      }
      if (tgt) {
        const dd = U2.dist(p.x, p.y, tgt.x, tgt.y);
        if (use && (dd < 24 || (B.key === tgt && B.kt > 6 && dd < 44))) { if (use === 2) held = true; else interact = true; }
        else d = toward(tgt.x, tgt.y, tgt);
      }
    }
    return {
      moveX: d ? d[0] : 0, moveY: d ? d[1] : 0, attack: !hub, dodge: M2.random() < 0.01, skill: !hub && M2.random() < 0.02, ult: !hub, potion: false,
      interact, interactHeld: held, swap: false, clickX: null, clickY: null,
    };
  }

  const start = (lid, o, so) => (game) => { game.profile = profFor(lid, o); game.startLevel(lid, so); };
  trace('story 1.1 → 1.2 (обучение)', { every: 15, max: 15000, worlds: 2, setup: start('1.1', { tutorial: true }) });
  trace('story 1.4 → 1.5 → 2.1 (босс этажа)', { every: 15, max: 27000, worlds: 3, setup: start('1.4') });
  trace('story 2.3 party (мини-босс, спутники, питомец, маунт)', { every: 15, max: 16000, worlds: 2, setup: start('2.3', { party: 2, pet: 'spark', mount: 'wolf' }) });
  trace('story 3.5 → 4.1', { every: 15, max: 21000, worlds: 2, setup: start('3.5') });
  trace('story 4.3 hardened tier 2', { every: 15, max: 15000, worlds: 2, setup: start('4.3', { tier: 2, all: true }, { tier: 2, hardened: true }) });
  trace('story 5.5 → Бездна', { every: 15, max: 24000, worlds: 2, setup: start('5.5', { mount: 'carpet' }) });
  trace('rift', { every: 15, max: 12000, worlds: 1, setup: (game) => { game.profile = profFor('3.1', { all: true, lvl: 25 }); game.startRift(3333); } });
  trace('daily', { every: 15, max: 12000, worlds: 1, setup: (game) => { game.profile = profFor('2.4', { all: true, lvl: 22 }); game.startDaily(); } });
  trace('weekly (все условия)', { every: 15, max: 12000, worlds: 1, setup: (game) => { game.profile = profFor('4.2', { all: true, lvl: 30 }); game.startWeekly(game.WEEKLY_MODS.map((m) => m.id)); } });
  trace('boss rush ×3', { every: 15, max: 15000, worlds: 3, setup: (game) => { game.profile = profFor('5.5', { all: true }); game.startBossRush({ list: ['1.5', '3.3', '5.2'], idx: 0 }); } });
  trace('abyss (благословения, глубже)', { every: 15, max: 20000, worlds: 2, setup: (game) => { game.profile = profFor('5.5', { all: true, pet: 'ember' }); game.startAbyss({ depth: 1, block: 0, seed: 777, bless: {}, blessCount: {}, hpFrac: 1 }); } });
  trace('lobby (задания, ворота, маунт)', { every: 15, max: 9000, worlds: 99, ride: true, quests: ['letters', 'catch', 'lamps', 'crates'], setup: (game) => { game.profile = profFor('3.1', { mount: 'boar', pet: 'owl' }); game.startHub(); } });
  // каждый босс на своей арене (режим «Только боссы»: одна боевая комната и арена уровня)
  for (const lid of D2.levelOrder) trace('arena ' + lid + ' ' + D2.levels[lid].boss.id, { every: 30, max: 3600, worlds: 1, setup: (game) => { game.profile = profFor(lid, { all: true }); game.startBossRush({ list: [lid], idx: 0 }); } });
}

// 8. Локализация данных при загрузке (свой контекст: loadData переводит бандл на месте).
out.lang = {};
for (const lang of ['en', 'kk']) {
  const c2 = { window: {}, console, Math, Date, performance: { now: () => 0 }, setTimeout: () => 0, localStorage: { getItem: () => lang, setItem() {} }, navigator: { language: lang } };
  c2.window = c2; vm.createContext(c2);
  const l2 = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), c2, { filename: f });
  l2('data/bundle.js'); l2('src/core/util.js'); l2('src/core/data.js');
  const S = c2.SA, E = S.loadData(c2.SKY_DATA);
  out.lang[lang] = {
    lang: S.lang,
    heroes: E.heroOrder.map((id) => [E.heroes[id].name, E.heroes[id].desc]),
    skills: Object.keys(E.skills).map((k) => [k, E.skills[k].name, E.skills[k].desc || null]),
    weapons: Object.keys(E.weapons).map((k) => [k, E.weapons[k].name]),
    armor: Object.keys(E.armor).map((k) => [k, E.armor[k].name]),
    materials: Object.keys(E.materials).map((k) => [k, E.materials[k].name]),
    elements: Object.keys(E.elements).map((k) => [k, E.elements[k].name]),
    enemies: Object.keys(E.enemies).map((k) => [k, E.enemies[k].name]),
    bosses: Object.keys(E.bosses).map((k) => [k, E.bosses[k].name]),
    levels: E.levelOrder.map((k) => [k, E.levels[k].name, E.levels[k].floorName]),
    weather: Object.keys(E.sys.weather).map((k) => [k, E.sys.weather[k].name, E.sys.weather[k].desc]),
    quests: Object.keys(E.sys.quests).map((k) => [k, E.sys.quests[k].name, E.sys.quests[k].desc]),
    sample: ['Щит разбит!', 'Фаза ', 'Комплект ', 'нет такой строки'].map((s) => [s, S.T(s)]),
  };
}

fs.writeFileSync(path.join(__dirname, 'parity_expected.json'), JSON.stringify(out));
console.log('parity_expected.json:', Math.round(fs.statSync(path.join(__dirname, 'parity_expected.json')).size / 1024), 'KB');