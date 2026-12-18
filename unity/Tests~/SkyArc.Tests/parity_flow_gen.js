// Эталон паритета части «E — ход игры»: запускает настоящие src/core/*.js в node и пишет parity_flow.json.
// Разделы: guide (SA.Guide на сценариях профиля), procnav (опции, которые Game.procNav передаёт в ProcGen.dungeon),
// dates (dailyInfo / weekInfo на фиксированных датах и поясах), hub (лобби и город: NPC, объекты заданий),
// quests (состояния, цели, прохождение заданий, урок стихий, движение зверьков), stations (выбор оружия, ассортимент,
// расстановка станций, покупка, переплавка, автомат удачи, события), dungeon (данж на процедурной карте:
// конструктор, комнаты, сундуки, порталы, награды, Бездна, «Только боссы», испытания недели и дня).
// ParityFlow.cs повторяет те же шаги в C# и сравнивает дерево результатов поле за полем.
// Запуск: node parity_flow_gen.js
process.env.TZ = 'UTC';
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..', '..', '..');
const OUT = path.join(__dirname, 'parity_flow.json');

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
const NOW0 = Date.UTC(2026, 10, 18, 12, 0, 0);   // 18.11.2026 — идёт осенний праздник
const DAY = 86400000;
const FILES = ['data/bundle.js', 'src/core/util.js', 'src/core/data.js', 'src/core/nav.js', 'src/core/procgen.js', 'src/core/combat.js', 'src/core/profile.js',
  'src/core/modes.js', 'src/core/guards.js', 'src/core/pets.js', 'src/core/quests.js', 'src/core/stations.js', 'src/core/env.js', 'src/core/world.js',
  'src/core/ai.js', 'src/core/arena.js', 'src/core/bosses.js', 'src/core/dungeon.js', 'src/core/companion.js', 'src/core/game.js', 'src/core/guide.js', 'src/core/tour.js'];
const SCRIPTS = FILES.map((f) => new vm.Script(fs.readFileSync(path.join(ROOT, f), 'utf8'), { filename: f }));

// Контекст ядра: часы (clock.now), Math.random со счётчиком (reseed), uid со своим счётчиком, хранилище в памяти, заглушка UI.
function makeEnv() {
  const clock = { now: NOW0 }, st = { calls: 0, rnd: mulberry(1), uid: 1000 }, store = {};
  const M = {};
  for (const k of Object.getOwnPropertyNames(Math)) M[k] = Math[k];
  M.random = () => { st.calls++; return st.rnd(); };
  class FakeDate extends Date {
    constructor(...a) { if (a.length === 0) super(clock.now); else super(...a); }
    static now() { return clock.now; }
  }
  const ctx = { console: { log() {}, warn() {}, error() {} }, Math: M, Date: FakeDate, performance: { now: () => 0 }, setTimeout: () => 0 };
  ctx.window = ctx; vm.createContext(ctx);
  for (const s of SCRIPTS) s.runInContext(ctx);
  const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA);
  SA.DATA = D;
  // uid со счётчиком, который задаёт сценарий (та же формула, что в util.js; C# — U.ResetUid)
  SA.U.uid = (p) => (p || 'u') + (st.uid++).toString(36) + Math.floor(M.random() * 1e4).toString(36);
  const storage = { get: (k) => (k in store ? store[k] : null), set: (k, v) => { store[k] = v; } };
  const ui = { onScene() {}, onEvents() {}, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {}, showBlessing() {}, achievement() {}, banner() {}, boss: null };
  const game = new SA.Game(D, storage, ui);
  const env = { SA, D, P: SA.Profile, U: SA.U, clock, st, store, storage, game };
  env.reseed = (seed, uid) => { st.rnd = mulberry(seed); st.calls = 0; if (uid !== undefined) st.uid = uid; };
  env.setTime = (now, tz) => { clock.now = now; process.env.TZ = tz ? 'Etc/GMT' + (tz > 0 ? '-' : '+') + Math.abs(tz) : 'UTC'; };
  return env;
}
const E = makeEnv();
const { SA, D, P, U, game } = E;
const json = (p) => JSON.stringify(p);
const parse = (s) => JSON.parse(s);
const nn = (v) => (v === undefined ? null : v);

// ---------- представления объектов (то же строит ParityFlow.cs) ----------
const rollV = (r) => (r ? { arch: r.arch || null, extras: (r.extras || []).map((e) => [e.k, e.v]) } : null);
const stockV = (it) => ({ kind: it.kind, id: it.id, roll: rollV(it.roll), n: it.n || 0, price: it.price, sold: !!it.sold });
const npcV = (n) => ({
  id: n.id, name: nn(n.name), role: nn(n.role), sprite: n.sprite || null, action: n.action || null, x: n.x, y: n.y, dir: n.dir || null, filter: n.filter || null,
  mark: !!n.mark, reach: n.reach || 0, crystal: !!n.crystal, body: !!n.body, altar: !!n.altar, station: n.station || null, event: n.event || null,
  door: !!n.door, to: n.to || null, plot: n.plot === undefined ? -1 : n.plot, heroId: n.heroId || null, pedestal: !!n.pedestal, locked: !!n.locked, h: n.h || 0,
  stock: n.stock ? n.stock.map(stockV) : null, title: n.title || null, sub: n.sub || null, heat: n.heat || 0, held: n.held || null, slot: n.slot || 0,
  price: n.price || 0, used: !!n.used, spins: n.spins || 0, offers: n.offers || null, lvl: n.lvl || 0, room: n.room || null,
});
const chestV = (c) => ({ x: c.x, y: c.y, stash: !!c.stash, rare: !!c.rare, secret: !!c.secret, opened: !!c.opened, contents: c.contents.map((i) => [i.kind, i.id || null, i.n || 0]) });
const lootV = (l) => ({ kind: l.kind, id: l.id || null, n: l.n, x: l.x, y: l.y, roll: rollV(l.roll) });
const portalV = (o) => ({ x: o.x, y: o.y, label: o.label, next: typeof o.next === 'string' ? o.next : null, nextTrue: o.next === true, home: !!o.home, run: !!o.run, abyss: !!o.abyss, rush: !!o.rush, deeper: !!o.deeper, color: o.color || null });
const propV = (o) => ({ type: o.type, icon: o.icon || null, label: o.label || null, x: o.x, y: o.y, hold: o.hold || 0, holdT: o.holdT || 0, bed: o.bed === undefined ? -1 : o.bed, n: o.n === undefined ? -1 : o.n, auto: o.auto || 0, wander: o.wander === undefined ? null : o.wander, quest: o.quest || null });
const optV = (o) => ({ kind: o.kind, id: o.id, note: o.note || null, n: o.n || 0, coins: o.coins || 0, roll: rollV(o.roll) });
const evV = (e) => ({
  type: e.type, text: nn(e.text), sub: e.sub || null, name: e.name || null, kind: e.kind || null, x: e.x || 0, y: e.y || 0, color: e.color || null, big: !!e.big,
  bossFlag: e.type === 'banner' ? !!e.boss : false, room: e.room ? e.room.id : null, power: e.power || 0, first: !!e.first,
  depth: e.type === 'blessing' ? e.depth || 0 : 0, level: e.type === 'levelUp' ? e.level : e.type === 'reward' ? e.level.id : null,
  options: e.type === 'blessing' ? e.options.map((b) => b.id) : e.type === 'reward' ? e.options.map(optV) : null,
});
const takeEvents = (w) => { const out = w.events.map(evV); w.events.length = 0; return out; };

const out = { now0: NOW0, sections: {} };
const sec = (name) => (out.sections[name] = []);

// =====================================================================================================
// guide: сценарии профиля — что открыто в хабе, объявления «Открыто: …», шаги обучения, подписи кнопок.
{
  const S = sec('guide');
  S.push({ name: 'meta', features: SA.Guide.FEATURES.map((f) => [f.id, f.name, f.hint]), steps: SA.Guide.STEPS.map((s) => [s.id, s.btn || null, !!s.seq, s.text[0], s.text[1]]) });
  const IDS = SA.Guide.FEATURES.map((f) => f.id).concat(['base', 'nope']);
  const NPCS = [{ id: 'grocer' }, { id: 'board' }, { id: 'townDoor' }, { id: 'altar' }, { id: 'luck' }, { id: 'fest' }, { id: 'stable' }, { id: 'quest' },
    { id: 'hero_fox', heroId: 'fox' }, { id: 'plot0', plot: 0 }, { id: 'plot4', plot: 4 }, { id: 'merchant' }, { id: 'crystal' }, { id: 'lobbyDoor' }, { id: 'kennel' }];
  const probe = (p) => {
    const open = IDS.map((id) => SA.Guide.open(p, id));
    const list = SA.Guide.openList(p).map((f) => f.id);
    const sync = SA.Guide.sync(p).map((f) => f.id);
    const npc = NPCS.map((n) => [SA.Guide.npcFeature(n), SA.Guide.npcOpen(p, n)]);
    const steps = SA.Guide.STEPS.map((s) => SA.Guide.stepDone(p, s.id));
    return { open, list, sync, npc, steps, basics: SA.Guide.basicsDone(p), active: SA.Guide.active(p), caps: SA.Guide.caps(p), p: json(p) };
  };
  const setPath = (o, keys, v) => { let x = o; for (let i = 0; i < keys.length - 1; i++) { if (x[keys[i]] === undefined || x[keys[i]] === null) x[keys[i]] = {}; x = x[keys[i]]; } if (v && v.$del) delete x[keys[keys.length - 1]]; else x[keys[keys.length - 1]] = v; };
  const scen = (name, p0, fn) => {
    const steps = [];
    let p = parse(json(p0));
    const api = {
      patch: (...pairs) => { for (const [k, v] of pairs) setPath(p, k, v); p = parse(json(p)); steps.push({ op: 'patch', pairs }); },
      probe: () => steps.push({ op: 'probe', r: probe(p) }),
      finish: (id) => { SA.Guide.finish(p, id); steps.push({ op: 'finish', id, p: json(p) }); },
      skip: () => { SA.Guide.skip(p); steps.push({ op: 'skip', p: json(p) }); },
    };
    fn(api);
    S.push({ name, p0: json(p0), steps });
  };
  const fresh = () => P.fresh();
  scen('новичок → прогресс по уровням', fresh(), (a) => {
    a.probe();
    a.patch([['stats', 'runs'], 1]); a.probe();
    a.patch([['stats', 'deaths'], 1]); a.probe();
    for (let i = 0; i < D.levelOrder.length; i++) { a.patch([['cleared', D.levelOrder[i]], { count: 1, best: 40 + i }]); if ([0, 1, 2, 3, 4, 8, 9, 10, 24].includes(i)) a.probe(); }
    a.finish('move'); a.finish('attack'); a.probe();
    a.finish('dodge'); a.finish('skill'); a.finish('room'); a.probe();
    a.finish('potion'); a.probe();
  });
  scen('второй забег без смертей', fresh(), (a) => { a.patch([['stats', 'runs'], 2]); a.probe(); a.patch([['stats', 'runs'], 3]); a.probe(); a.patch([['stats', 'runs'], 4]); a.probe(); });
  scen('старое сохранение: обучение пройдено', fresh(), (a) => { a.patch([['tutorialDone'], true], [['stats', 'runs'], 2]); a.probe(); a.probe(); });
  scen('старое сохранение: один забег', fresh(), (a) => { a.patch([['tutorialDone'], true], [['stats', 'runs'], 1]); a.probe(); });
  scen('разработчик: всё открыто', fresh(), (a) => { a.probe(); a.patch([['settings', 'devUnlock'], true]); a.probe(); a.patch([['settings', 'devUnlock'], false]); a.probe(); });
  scen('подписи кнопок', fresh(), (a) => {
    for (const v of [true, false, 0, 1, '', 'x', null]) { a.patch([['settings', 'caps'], v]); a.probe(); }
    a.patch([['settings', 'caps'], { $del: 1 }]);
    for (let r = 0; r <= 5; r++) { a.patch([['stats', 'runs'], r]); a.probe(); }
  });
  scen('объявления по частям', fresh(), (a) => {
    a.patch([['guide'], { seen: ['heroes'], steps: { move: 1 } }]); a.probe();
    a.patch([['stats', 'deaths'], 2]); a.probe();
    a.patch([['cleared', '1.2'], { count: 0, best: 0 }]); a.probe();
    a.patch([['cleared', '1.1'], { count: 2, best: 9 }], [['cleared', '1.3'], { count: 1, best: 9 }]); a.probe();
    a.skip(); a.probe();
  });
  scen('пустые разделы', fresh(), (a) => { a.patch([['cleared'], {}], [['stats', 'runs'], 0], [['stats', 'deaths'], 0]); a.probe(); a.patch([['guide'], { seen: [], steps: {} }]); a.probe(); });
}

// =====================================================================================================
// procnav: что Game.procNav передаёт в ProcGen.dungeon (число боевых комнат, особые комнаты, этаж, уровень темы).
{
  const S = sec('procnav');
  const real = SA.ProcGen.dungeon, STOP = {};
  let got = null;
  SA.ProcGen.dungeon = (o) => { got = o; throw STOP; };
  const cap = (L, o, seed) => { got = null; try { game.procNav(L, o, seed); } catch (e) { if (e !== STOP) throw e; } return { seed: got.seed, combat: got.combat, specials: got.specials.slice(), floor: got.floor, level: got.level }; };
  const seeds = [1, 2, 3, 7, 42, 77, 1000, 12345, 99999, 500000, 999999, 1000006];
  const r = mulberry(5);
  for (let i = 0; i < 40; i++) seeds.push(1 + Math.floor(r() * 1000000));
  for (const lid of D.levelOrder) for (const mode of ['story', 'rift', 'abyss', 'rush']) for (let k = 0; k < 4; k++) {
    const seed = seeds[(D.levelOrder.indexOf(lid) * 7 + k * 13 + mode.length) % seeds.length];
    const rooms = k === 3 ? null : k === 2 ? 0 : (D.levels[lid].rooms || []).length;   // null — у уровня нет rooms; 0 — пустой список
    const stash = mode === 'rift' ? (k % 2 ? ['r1', 'r2'] : []) : null;
    const base = k === 1 ? '2.3' : null;
    const L = Object.assign({}, D.levels[lid]);
    if (rooms === null) delete L.rooms; else if (rooms === 0) L.rooms = [];
    const o = { mode }; if (stash) o.stashRooms = stash; if (base) o.baseLevelId = base;
    S.push({ lid, floor: L.floor, rooms, mode, stash, base, seed, out: cap(L, o, seed) });
  }
  // разлом, Бездна и «Только боссы» так, как их собирает игра
  const pr = P.fresh(); for (const l of D.levelOrder) pr.cleared[l] = { count: 1, best: 9 };
  for (let i = 0; i < 30; i++) {
    const s = seeds[i % seeds.length] + i;
    const R = SA.Modes.makeRift(D, pr, s);
    S.push({ lid: R.level.id, floor: R.level.floor, rooms: R.level.rooms.length, mode: 'rift', stash: R.stashRooms, base: R.baseId, seed: s, out: cap(R.level, { mode: 'rift', stashRooms: R.stashRooms, baseLevelId: R.baseId }, s) });
    const B = SA.Modes.makeAbyssBlock(D, pr, s);
    S.push({ lid: B.level.id, floor: B.level.floor, abyssOf: s, rooms: (B.level.rooms || []).length, mode: 'abyss', stash: null, base: null, seed: s + 7919, out: cap(B.level, { mode: 'abyss' }, s + 7919) });
  }
  SA.ProcGen.dungeon = real;
}

// =====================================================================================================
// dates: испытание дня и недели на фиксированных датах (местное время — по поясу).
{
  const S = sec('dates');
  const pts = [];
  for (const [y, m, d] of [[2026, 0, 1], [2026, 11, 31], [2027, 0, 1], [2027, 0, 3], [2027, 0, 4], [2020, 11, 31], [2021, 0, 3], [2021, 0, 4], [2024, 1, 29], [2024, 11, 30],
    [2025, 11, 29], [2026, 5, 15], [2026, 10, 18], [2015, 11, 31], [2016, 0, 1], [2032, 11, 31], [2009, 11, 31], [2010, 0, 3], [2026, 2, 29], [2026, 9, 25]]) {
    for (const h of [0, 3, 12, 20, 23]) pts.push(Date.UTC(y, m, d, h, 30, 0));
  }
  const r = mulberry(9);
  for (let i = 0; i < 150; i++) pts.push(Date.UTC(2000, 0, 1) + Math.floor(r() * 45 * 365) * DAY + Math.floor(r() * DAY));
  pts.forEach((t, i) => {
    const tz = [0, 5, -8, 3, 14, -12, 9][i % 7];
    E.setTime(t, tz);
    const di = game.dailyInfo(), wi = game.weekInfo();
    S.push({ now: t, tz, daily: { key: di.key, seed: di.seed, mods: di.mods.map((m) => m.id) }, week: { key: wi.key, seed: wi.seed } });
  });
  S.push({ meta: true, daily: game.dailyInfo().mods.length, dmods: [['elite', 'tough', 'fury', 'gold', 'storm']], wmods: game.WEEKLY_MODS.map((m) => [m.id, m.name, m.desc, m.pct]) });
  E.setTime(NOW0, 0);
}

// =====================================================================================================
// hub: лобби (процедурное) и город — NPC по прогрессу и празднику, объекты заданий, сохранение после входа.
const cleared = (p, k) => { for (let i = 0; i < k; i++) p.cleared[D.levelOrder[i]] = { count: 1, best: 30 + i }; return p; };
const hubView = (w) => ({
  kind: w.kind, hubScene: w.hubScene || null, season: w.season ? w.season.id : null, player: [w.player.x, w.player.y], face: w.player.face, dir: w.player.dir,
  npcs: w.npcs.map(npcV), props: w.props.map(propV), timers: w.timers.length, carry: !!w.player.carry,
});
{
  const S = sec('hub');
  const dates = [[NOW0, 0], [Date.UTC(2026, 11, 20, 10), 0], [Date.UTC(2027, 0, 10, 10), 5], [Date.UTC(2026, 3, 1, 10), -8], [Date.UTC(2026, 6, 1, 10), 3], [Date.UTC(2026, 1, 15, 10), 0], [Date.UTC(2026, 8, 1, 23, 30), 3]];
  const profs = [];
  profs.push(['новичок', P.fresh()]);
  profs.push(['погиб в первом забеге', (() => { const p = P.fresh(); p.stats.runs = 1; p.stats.deaths = 1; return p; })()]);
  for (const k of [1, 2, 3, 5, 10, 25]) profs.push(['пройдено ' + k, (() => { const p = cleared(P.fresh(), k); p.stats.runs = k + 1; return p; })()]);
  profs.push(['разработчик', (() => { const p = P.fresh(); p.settings.devUnlock = true; return p; })()]);
  profs.push(['свой маунт и герои', (() => { const p = cleared(P.fresh(), 25); p.mounts.owned = ['boar', 'sakura']; p.mounts.active = 'sakura'; p.ownedHeroes = ['hunter', 'fox', 'golem', 'witch']; p.activeHero = 'fox'; return p; })()]);
  profs.push(['ящик в руках', (() => { const p = cleared(P.fresh(), 3); p.quests.day = '2026-11-18'; p.quests.active = { id: 'crates', step: 1, carry: true }; return p; })()]);
  profs.push(['письма частично', (() => { const p = cleared(P.fresh(), 3); p.quests.day = '2026-11-18'; p.quests.active = { id: 'letters', step: 0, sent: [true, null] }; return p; })()]);
  profs.push(['грядки', (() => { const p = cleared(P.fresh(), 3); p.quests.day = '2026-11-18'; p.quests.active = { id: 'garden', step: 0, can: true, beds: [null, true] }; return p; })()]);
  profs.push(['зверьки (старый день)', (() => { const p = cleared(P.fresh(), 3); p.quests.day = '2026-11-01'; p.quests.active = { id: 'catch', step: 1 }; return p; })()]);
  profs.push(['фонари', (() => { const p = cleared(P.fresh(), 3); p.quests.day = '2026-11-18'; p.quests.active = { id: 'lamps', step: 0, lit: [true] }; return p; })()]);
  profs.push(['лунный спутник', (() => { const p = cleared(P.fresh(), 6); p.quests.active = { id: 'q_moon', step: 0 }; return p; })()]);
  profs.push(['праздник выключен', (() => { const p = cleared(P.fresh(), 25); p.settings.devSeason = 'off'; return p; })()]);
  profs.push(['праздник зимы вручную', (() => { const p = cleared(P.fresh(), 25); p.settings.devSeason = 'winter'; return p; })()]);
  let n = 0;
  for (const [pname, p0] of profs) for (const how of ['hub', 'fromTown', 'town']) {
    const [now, tz] = dates[n++ % dates.length];
    E.setTime(now, tz);
    const p = parse(json(p0));
    game.profile = p; game.festShown = false;
    if (how === 'town') game.startTown(); else game.startHub(how === 'fromTown' ? { from: 'town' } : undefined);
    const w = game.world;
    S.push({ name: pname + ' / ' + how, now, tz, how, p0: json(p0), out: Object.assign(hubView(w), { scene: game.scene, events: takeEvents(w), p: json(p) }) });
  }
  E.setTime(NOW0, 0);
}

// =====================================================================================================
// quests
{
  const S = sec('quests');
  const QIDS = Object.keys(D.sys.quests);
  // (a) состояние и смена дня
  const states = [];
  const qa = [null, { id: 'crates', step: 1 }, { id: 'q_grove', step: 0 }, { id: 'q_moon', step: 1 }, { id: 'lamps', step: 0, lit: [true] }];
  [['2026-11-18', NOW0], ['2026-11-17', NOW0], ['', NOW0], ['2026-11-18', NOW0 + 13 * 3600000], ['2026-11-19', NOW0 + 13 * 3600000]].forEach(([day, now], i) => {
    for (const a of qa) {
      const p = P.fresh(); p.quests.day = day; p.quests.done = { crates: true, lamps: true }; p.quests.once = { q_grove: true }; p.quests.active = a ? parse(json(a)) : null;
      const p0 = json(p);
      E.setTime(now, 0);
      const before = QIDS.map((id) => SA.Quests.state(p, id));
      SA.Quests.refresh(p);
      const after = QIDS.map((id) => SA.Quests.state(p, id));
      states.push({ now, p0, before, after, p: json(p) });
    }
  });
  S.push({ part: 'state', ids: QIDS, cases: states });
  E.setTime(NOW0, 0);
  // (b) цели заданий по сценам, текст прогресса, можно ли сдать
  const A = [
    { id: 'crates', step: 0 }, { id: 'crates', step: 2, carry: true }, { id: 'crates', step: 1, carry: false },
    { id: 'garden', step: 0 }, { id: 'garden', step: 0, can: true }, { id: 'garden', step: 0, can: true, beds: [true] }, { id: 'garden', step: 0, can: true, beds: [null, true, null] }, { id: 'garden', step: 0, can: true, beds: [true, true] },
    { id: 'letters', step: 0 }, { id: 'letters', step: 0, sent: [true] }, { id: 'letters', step: 0, sent: [null, true] }, { id: 'letters', step: 0, sent: [true, null, true] },
    { id: 'catch', step: 0 }, { id: 'catch', step: 2 }, { id: 'catch' }, { id: 'catch', step: 4 },
    { id: 'lamps', step: 0 }, { id: 'lamps', step: 0, lit: [true, null, true] }, { id: 'lamps', step: 0, lit: [true, true, true, null] },
    { id: 'cook', step: 0 }, { id: 'lesson', step: 0 }, { id: 'q_grove', step: 0 }, { id: 'q_moon', step: 0 }, { id: 'q_moon', step: 1 }, { id: 'unknown', step: 0 },
  ];
  const tv = (t) => ({ scene: t.scene, point: t.point, dx: t.dx, dy: t.dy, type: t.type, icon: t.icon, label: t.label, hold: t.hold || 0, bed: t.bed === undefined ? -1 : t.bed, n: t.n === undefined ? -1 : t.n, auto: t.auto || 0, wander: t.wander === undefined ? null : t.wander });
  const tcases = [];
  for (const a of A) for (const food of [0, 3]) {
    const p = P.fresh(); p.quests.active = parse(json(a)); if (food) P.addItem(p, 'pet_food', food);
    const rows = [];
    for (const [kind, hubScene, door] of [['hub', 'lobby', true], ['hub', 'town', true], ['hub', 'town', false], ['hub', null, true], ['dungeon', 'lobby', true]]) {
      const fw = { kind, hubScene, npcs: door ? [{ id: 'x' }, { id: 'townDoor', door: true }] : [{ id: 'x' }] };
      const t = SA.Quests.targets(fw, p);
      rows.push({ kind, hubScene, door, here: t.here.map(tv), other: t.other.map(tv) });
    }
    tcases.push({ a, food, p0: json(p), rows, text: SA.Quests.progressText(p), turn: SA.Quests.canTurnIn(p) });
  }
  { const p = P.fresh(); tcases.push({ a: null, food: 0, p0: json(p), rows: [{ kind: 'hub', hubScene: 'lobby', door: true, here: [], other: [] }], text: SA.Quests.progressText(p), turn: SA.Quests.canTurnIn(p) }); }
  S.push({ part: 'targets', cases: tcases });
  // (c) прохождение задания: лобби ↔ город, объекты, текст, награда
  const play = [];
  const playOne = (qid, p0, seed, opts) => {
    opts = opts || {};
    E.reseed(seed, 3000 + seed);
    const p = parse(json(p0)); game.profile = p; game.festShown = false;
    game.startHub();
    const steps = [];
    const snap = (what, extra) => { const w = game.world; steps.push(Object.assign({ what, scene: w.hubScene || null, props: w.props.map(propV), text: SA.Quests.progressText(p), turn: SA.Quests.canTurnIn(p), active: json(p.quests.active), carry: !!w.player.carry, lampT: w.lampT || 0, events: takeEvents(w), calls: E.st.calls }, extra || {})); };
    takeEvents(game.world);
    const err = SA.Quests.start(game, qid);
    snap('start', { err: nn(err) });
    if (opts.again) snap('again', { err: nn(SA.Quests.start(game, qid)) });
    let guard = 0, lampsTried = false, critTried = false, aband = false;
    while (p.quests.active && guard++ < 60) {
      const cw = game.world;
      if (qid === 'catch' && !critTried && cw.props.some((x) => x.type === 'critter')) {
        critTried = true;
        const pos = [];
        for (let i = 0; i < 8; i++) {
          const c0 = cw.props.find((x) => x.type === 'critter');
          if (i === 3) { cw.player.x = c0.x + 40; cw.player.y = c0.y; }
          SA.Quests.update(game, cw, 0.25 + i * 0.1);
          pos.push(cw.props.filter((x) => x.type === 'critter').map((x) => [x.x, x.y, x.wander, x.dir || 0, x.r || 0]));
        }
        snap('critters', { pos });
      }
      const o = cw.props.find((x) => x.quest);
      if (!o) {
        const tg = SA.Quests.targets(cw, p);
        if (tg.other.length) { game.goScene(tg.other[0].scene); snap('go'); continue; }
        snap('none'); break;
      }
      if (opts.abandonAt !== undefined && guard === opts.abandonAt && !aband) { aband = true; SA.Quests.abandon(game); snap('abandon'); break; }
      cw.player.x = o.x; cw.player.y = o.y;
      SA.Quests.onProp(game, cw, o);
      snap('prop ' + o.type);
      if (qid === 'lamps' && !lampsTried && p.quests.active && cw.lampT > 0) {
        lampsTried = true;
        cw.lampT = 0.05; SA.Quests.update(game, cw, 0.1);
        snap('lamps timeout');
      }
    }
    if (opts.again) snap('done again', { err: nn(SA.Quests.start(game, qid)) });
    play.push({ qid, seed, p0: json(p0), steps, p: json(p), uid: E.st.uid });
  };
  const base = () => { const p = cleared(P.fresh(), 3); p.stats.runs = 4; return p; };
  let sd = 1;
  for (const q of ['crates', 'garden', 'letters', 'catch', 'lamps']) {
    playOne(q, base(), sd++, { again: true });
    playOne(q, cleared(P.fresh(), 10), sd++);
    playOne(q, base(), sd++, { abandonAt: 2 });
  }
  // разовые задания: корм, раненый зверёк
  {
    E.reseed(77, 4000);
    const p = base(), p0once = json(p); game.profile = p; game.startHub(); takeEvents(game.world);
    const steps = [];
    const snap = (what, extra) => { const w = game.world; steps.push(Object.assign({ what, props: w.props.map(propV), text: SA.Quests.progressText(p), turn: SA.Quests.canTurnIn(p), active: json(p.quests.active), events: takeEvents(w), p: json(p) }, extra || {})); };
    snap('start grove', { err: nn(SA.Quests.start(game, 'q_grove')) });
    snap('turn early', { err: nn(SA.Quests.turnIn(game)) });
    P.addItem(p, 'pet_food', 4);
    snap('food');
    snap('turn', { err: nn(SA.Quests.turnIn(game)) });
    snap('grove again', { err: nn(SA.Quests.start(game, 'q_grove')) });
    snap('start moon', { err: nn(SA.Quests.start(game, 'q_moon')) });
    const w = game.world;
    const wounded = { kind: 'prop', type: 'wounded', icon: '🦊', label: 'x', x: w.player.x, y: w.player.y, hold: 1.5, holdT: 0 };
    w.props.push(wounded);
    SA.Quests.onProp(game, w, wounded); snap('wounded');
    SA.Quests.onProp(game, w, { kind: 'prop', type: 'crate', quest: 'q_moon', x: 0, y: 0 }); snap('alien prop');
    snap('turn moon', { err: nn(SA.Quests.turnIn(game)) });
    play.push({ qid: 'once', seed: 77, p0: p0once, steps, p: json(p), uid: E.st.uid });
  }
  S.push({ part: 'play', cases: play });
  // (d) урок стихий
  const lessons = [];
  for (let n = 0; n <= 8; n++) for (const seed of [1, 2, 3, 50 + n]) { E.reseed(seed); const qs = SA.Quests.lessonQuestions(D, n); lessons.push({ n, seed, qs: qs.map((q) => [q.target, q.right, q.options]), calls: E.st.calls }); }
  S.push({ part: 'lesson', cases: lessons });
}

// =====================================================================================================
// stations
const procNavOf = (L, o, seed) => game.procNav(L, o, seed);
{
  const S = sec('stations');
  // (a) оружие этажа нужной редкости
  const picks = [];
  for (const floor of [0, 1, 2, 3, 4, 5, 6, 2.5]) for (const rar of ['common', 'uncommon', 'rare', 'epic', 'mythic']) for (const seed of [1, 9, 123]) {
    const rng = new U.RNG(seed * 31 + floor * 7);
    picks.push({ floor, rar, seed: seed * 31 + floor * 7, id: SA.Stations.pickWeapon(rng, floor, rar), next: rng.next() });
  }
  S.push({ part: 'pick', cases: picks });
  // (b) ассортимент автомата
  const vend = [];
  for (const floor of [1, 2, 3, 4, 5, 6]) for (const seed of [1, 2, 3, 4, 5, 77, 1234, 99999]) {
    const rng = new U.RNG(seed + floor); vend.push({ floor, seed: seed + floor, stock: SA.Stations.vendingStock({ rng }, floor).map(stockV), next: rng.next() });
  }
  S.push({ part: 'vending', cases: vend });
  // (c) станции и сундуки на процедурных картах
  const setups = [];
  const ALL = ['shop', 'forge', 'chest', 'statue', 'merchant', 'trial', 'secret', 'event', 'camp', 'stable'];
  const r = mulberry(31);
  for (let i = 0; i < 70; i++) {
    const lid = D.levelOrder[i % D.levelOrder.length], L = D.levels[lid];
    const seed = 1 + Math.floor(r() * 900000);
    let specials;
    if (i % 3 === 0) specials = ALL.slice();
    else { specials = ALL.filter(() => r() < 0.5); if (!specials.length) specials = ['shop']; }
    const combat = 3 + (i % 3);
    const nav = new SA.NavGrid(SA.ProcGen.dungeon({ seed, combat, specials, floor: L.floor, level: lid }));
    const heroes = i % 4 === 0 ? ['hunter', 'fox', 'angel'] : ['hunter'];
    const rseed = 1000 + i;
    const mounts = [];
    const fw = { D, level: L, profile: P.fresh(), npcs: [], chests: [], rng: new U.RNG(rseed), heroes: heroes.map((id) => ({ id })), spawnMount: (id, x, y, o) => { mounts.push([id, x, y, !!(o && o.wild)]); return null; } };
    const dg = { armorFor: (f) => SA.Dungeon.prototype.armorFor.call({ w: fw }, f), floorMat: () => SA.Dungeon.prototype.floorMat.call({ w: fw }) };
    SA.Stations.setup(fw, dg, nav);
    setups.push({ lid, seed, combat, specials, heroes, rseed, npcs: fw.npcs.map(npcV), chests: fw.chests.map(chestV), mounts: mounts.length, next: fw.rng.next() });
  }
  S.push({ part: 'setup', cases: setups });
  // (d) покупка без мира (в хабе: сразу на склад)
  const buys = [];
  for (const [coins, seed] of [[0, 1], [50, 2], [400, 3], [100000, 4], [100000, 5]]) {
    const p = P.fresh(); p.coins = coins;
    if (seed === 5) { for (let k = 0; k < 400 && P.addInstance(p, 'w_novice_sword'); k++); }   // склад забит
    const st = { stock: SA.Stations.vendingStock({ rng: new U.RNG(seed) }, 2) };
    st.stock.push({ kind: 'armor', id: Object.keys(D.armor)[3], n: 1, price: 30, sold: false }, { kind: 'pickup', id: Object.keys(D.pickups)[0], n: 1, price: 35, sold: false });
    E.reseed(seed, 6000);
    const p0 = json(p), stock0 = st.stock.map(stockV), res = [];
    for (const idx of [0, 0, 1, 3, 4, 5, 2, 9, -1]) res.push({ idx, r: nn(SA.Stations.buy(p, st, idx, null)), sold: st.stock.map((x) => x.sold), coins: p.coins, p: json(p) });
    buys.push({ p0, stock: stock0, uid: 6000, seed, res });
  }
  S.push({ part: 'buy', cases: buys });
  // (e) переплавильня и сплав
  const forge = [];
  const W = Object.keys(D.weapons);
  const wOf = (floor, rar) => W.find((id) => D.weapons[id].floor === floor && D.weapons[id].rarity === rar && !D.weapons[id].relic);
  const relic = W.find((id) => D.weapons[id].relic);
  for (let c = 0; c < 10; c++) {
    E.reseed(500 + c, 7000 + c * 100);
    const p = P.fresh();
    const floor = 1 + (c % 5), rars = ['common', 'uncommon', 'rare', 'epic'];
    const ids = [wOf(floor, rars[c % 4]) || W[0], wOf(floor, rars[(c + 1) % 4]) || W[1], wOf(floor, rars[c % 4]) || W[2], relic, wOf(Math.max(1, floor - 1), 'common') || W[3]];
    const inst = ids.map((id) => P.addInstance(p, id));
    inst[0].plus = c % 3; if (c % 2) inst[2].temp = true;
    p.sets[0].weapon = inst[c === 3 ? 3 : 0].uid; p.sets[1].weapon = c === 1 ? null : inst[1].uid; p.equip.weapon = p.sets[0].weapon; p.activeSet = 0;
    const p0 = json(p), uid0 = E.st.uid, seed0 = 900 + c;
    E.reseed(seed0, uid0);
    const st = { used: false, heat: 0 }, res = [];
    const rec = (op, r) => res.push({ op, r: r === undefined ? null : r, st: [st.held || null, st.slot || 0, !!st.used], p: json(p), calls: E.st.calls });
    const ugv = (u) => ({ err: u.err || null, same: !!u.same, plus: u.plus || 0, floor: u.floor || 0, rarity: u.rarity || null, temp: !!u.temp });
    rec('meltable', P && SA.Stations.meltable(p).map((i) => i.uid));
    rec('gain', p.items.filter((i) => D.weapons[i.id]).map((i) => { const g = SA.Stations.meltGain(i); return [g.mat || null, g.n, g.coins]; }));
    rec('load', nn(SA.Stations.load(p, st)));
    rec('load2', nn(SA.Stations.load(p, st)));
    rec('info', ugv(SA.Stations.upgradeInfo(p, st)));
    if (c % 3 === 0) { SA.Stations.unload(p, st); rec('unload'); rec('load3', nn(SA.Stations.load(p, st))); }
    if (c % 2 === 0) { const m = SA.Stations.melt(p, st); rec('melt', m.err ? { err: m.err } : { gain: [m.gain.mat || null, m.gain.n, m.gain.coins] }); }
    else { const u = SA.Stations.upgrade(p, st, c % 4 === 1 ? new U.RNG(c) : undefined); rec('upgrade', u.err ? { err: u.err } : { id: u.id, uid: u.inst.uid }); }
    rec('load after', nn(SA.Stations.load(p, st)));
    const ws = p.items.filter((i) => D.weapons[i.id]).map((i) => i.uid);
    for (const pair of [[ws[0], ws[1]], [ws[2], ws[4]], [ws[1], ws[2]], [ws[3], ws[4]], [ws[0]], ['nope', ws[1]], [ws[ws.length - 1], ws[ws.length - 2]]]) {
      rec('fuseInfo', ugv(SA.Stations.fuseInfo(p, pair.filter((x) => x !== undefined))));
      const f = SA.Stations.fuse(p, pair.filter((x) => x !== undefined), c % 2 ? new U.RNG(c + 5) : undefined);
      rec('fuse', f.err ? { err: f.err } : { id: f.id, uid: f.inst ? f.inst.uid : null });
    }
    forge.push({ p0, uid0, seed0, res });
  }
  S.push({ part: 'forge', cases: forge });
  // (f) автомат удачи
  const luck = [];
  for (let c = 0; c < 120; c++) {
    const p = cleared(P.fresh(), [0, 3, 6, 12, 18, 25][c % 6]); p.coins = c % 17 === 0 ? 120 : 160 + c * 37;
    if (c % 23 === 5) { for (let k = 0; k < 400 && P.addInstance(p, 'w_novice_sword'); k++); }
    const p0 = json(p), seed = 3 + c * 11;
    E.reseed(seed + 1, 8000 + c);
    const rr = new U.RNG(seed), res = [];
    for (let k = 0; k < 3; k++) { const x = SA.Stations.luckSpin(p, c % 31 === 7 ? undefined : () => rr.next()); res.push({ err: x.err || null, out: x.out ? x.out.map((o) => [o.id, o.n]) : null, sym: x.sym || null, tier: x.tier || null, p: json(p), calls: E.st.calls }); }
    luck.push({ p0, seed, rseed: seed + 1, uid: 8000 + c, mathRandom: c % 31 === 7, res, next: rr.next() });
  }
  S.push({ part: 'luck', cases: luck, price: SA.Stations.LUCK_PRICE });
  // (g) события в данже: путник, гадалка, алхимик, игровой автомат
  const evs = [];
  for (let c = 0; c < 48; c++) {
    const lid = D.levelOrder[(c * 3) % 25], L = D.levels[lid];
    const nav = procNavOf(L, { mode: 'story' }, 50 + c);
    const p = cleared(P.fresh(), 25); p.coins = [10, 300, 5000, 60000][(c >> 2) % 4]; p.stacks.potion_s = c % 2; p.stacks.potion_l = c % 3 === 0 ? 1 : 0;
    const p0 = json(p);
    E.reseed(c + 1, 9000 + c * 50);
    const w = new SA.World({ data: D, profile: p, nav, kind: 'dungeon', level: L, spawn: nav.start, party: [], seed: 77 + c });
    w.rng = new U.RNG(4000 + c);
    const ev = ['traveler', 'fortune', 'alchemist', 'slots'][c % 4];
    const st = { kind: 'npc', id: 'event', event: ev, x: nav.start[0], y: nav.start[1] - 40, price: Math.round((15 + 6 * L.lvl) / 5) * 5, used: false, spins: 0 };
    const acts = ev === 'traveler' ? ['big', 'small', 'small', 'big'] : ev === 'alchemist' ? ['buy', 'drink', 'drink', 'buy'] : ev === 'slots' ? new Array(12).fill('spin') : ['x', 'x'];
    const res = [];
    let lootAt = 0;
    for (let k = 0; k < acts.length; k++) {
      w.player.maxHp = 1000; w.player.hp = [700, 200, 260, 1000][k % 4]; w.player.status.curse = 0;
      if (ev === 'fortune' && k === 1) { st.used = false; }
      const x = SA.Stations.eventAct(w, st, acts[k]);
      res.push({ act: acts[k], text: x.text, bless: x.bless || null, reels: x.reels || null, next: x.next || 0, coins: p.coins, pots: [p.stacks.potion_s || 0, p.stacks.potion_l || 0], used: !!st.used, spins: st.spins, hp: w.player.hp, curse: w.player.status.curse || 0,
        loot: w.loot.slice(lootAt).map(lootV), events: takeEvents(w) });
      lootAt = w.loot.length;
    }
    evs.push({ lid, nseed: 50 + c, rseed: c + 1, uid: 9000 + c * 50, wseed0: 77 + c, p0, wseed: 4000 + c, ev, st: { x: st.x, y: st.y, price: st.price }, res });
  }
  S.push({ part: 'event', cases: evs });
}

// =====================================================================================================
// dungeon: данж на процедурной карте (с ящиками, ловушками и поверхностями — после слияния частей они настоящие).
{
  const S = sec('dungeon');
  const roomV = (r) => ({
    id: r.id, x: r.x, y: r.y, r: r.r, idx: r.idx, waves: r.waves, wave: r.wave, elite: !!r.elite, boss: !!r.boss, cleared: !!r.cleared, active: !!r.active, free: !!r.free,
    early: !!r.early, earlyDone: !!r.earlyDone, type: r.type || null, trial: !!r.trial, rect: r.rect || null, spawning: !!r.spawning,
    reg: r.reg ? [r.reg.cells.length, r.reg.maxDoorDist, r.reg.doors.map((d) => [d.x, d.y, d.cells.length])] : null,
  });
  const mapV = (m) => [m.id, m.type, m.gx, m.gy, m.rect, m.links, m.x, m.y, !!m.visited];
  const dgV = (dg) => ({
    mode: dg.mode, proc: dg.proc, finale: dg.finale, need: dg.need === undefined ? null : dg.need, depth: dg.depth === undefined ? 0 : dg.depth, bossIds: dg.bossIds ? dg.bossIds.slice() : null, recent: dg.recent ? dg.recent.slice() : null,
    rooms: dg.rooms.map(roomV), boss: roomV(dg.bossRoom), trials: dg.trials ? dg.trials.map(roomV) : null, all: dg.all.map((r) => r.id), map: dg.map ? dg.map.map(mapV) : null,
    seal: dg.seal ? dg.seal.reduce((s, v, i) => s + (v ? i : 0), 0) : -1, finished: dg.finished, active: dg.active ? dg.active.id : null, bossOpened: !!dg.bossOpened,
    current: dg.current ? dg.current.id : null,
  });
  // между снимками — только изменчивое состояние комнат и карты
  const rsV = (r) => [r.id, r.idx, r.waves, r.wave, !!r.elite, !!r.cleared, !!r.active, !!r.free, !!r.early, !!r.earlyDone, !!r.spawning];
  const dgS = (dg) => ({ rooms: dg.rooms.map(rsV), boss: rsV(dg.bossRoom), trials: dg.trials ? dg.trials.map(rsV) : null, visited: dg.map ? dg.map.map((m) => !!m.visited) : null,
    depth: dg.depth === undefined ? 0 : dg.depth, recent: dg.recent ? dg.recent.slice() : null, finished: dg.finished, active: dg.active ? dg.active.id : null, bossOpened: !!dg.bossOpened, current: dg.current ? dg.current.id : null });
  const progV = (dg) => { const g = dg.progress(); return [g.cleared === undefined || Number.isNaN(g.cleared) ? null : g.cleared, g.total === undefined ? null : g.total, g.boss, g.depth === undefined ? 0 : g.depth, g.ready]; };
  const cases = [];
  const runCase = (cfg) => {
    E.setTime(NOW0, 0);
    E.reseed(cfg.rseed, 20000 + cfg.rseed);
    const p = parse(cfg.p0);
    let L;
    if (cfg.mode === 'abyss') L = SA.Modes.makeAbyssBlock(D, p, cfg.block).level;
    else if (cfg.mode === 'rift') L = Object.assign({}, D.levels[cfg.lid], { rooms: D.levels[cfg.lid].rooms.slice(0, 2), waves: 3 });
    else if (cfg.mode === 'rush') L = Object.assign({}, D.levels[cfg.lid], { finale: 'boss' });
    else L = D.levels[cfg.lid];
    const nav = game.procNav(L, { mode: cfg.mode, stashRooms: cfg.stash || undefined, baseLevelId: cfg.base || undefined }, cfg.mseed);
    const tier = cfg.tier || 1, mod = { hp: 1 + D.sys.tiers.hp * (tier - 1), dmg: 1 + D.sys.tiers.dmg * (tier - 1), reward: (1 + D.sys.tiers.reward * (tier - 1)) * (cfg.rewardMul || 1) };
    const w = new SA.World({ data: D, profile: p, nav, kind: 'dungeon', level: L, spawn: nav.start, party: cfg.party || [], seed: cfg.rseed, mod });
    w.mode = cfg.mode; w.tier = tier; w.baseLevelId = cfg.base || null; w.affixRate = cfg.affix || 0;
    if (cfg.season) w.season = { id: cfg.season, key: cfg.season + '-2026', def: D.sys.seasons[cfg.season] };
    if (cfg.weekly) w.weekly = { key: cfg.weekly[0], pct: cfg.weekly[1], mods: [] };
    if (cfg.daily) w.daily = cfg.daily;
    if (cfg.allDark) w.allDark = true;
    if (cfg.rush) w.rush = { list: cfg.rush[0], idx: cfg.rush[1] };
    w.rng = new U.RNG(cfg.rseed);
    w.events.length = 0;
    const dg = new SA.Dungeon(w, { mode: cfg.mode, stashRooms: cfg.stash || undefined, depth: cfg.depth, bosses: cfg.mode === 'abyss' ? SA.Modes.makeAbyssBlock(D, p, cfg.block).bosses : undefined });
    w.dungeon = dg;
    const snaps = [];
    let lootAt = 0, chestAt = 0, lastP = null;
    const snap = (what, extra) => {
      const pj = json(p), full = what === 'init' || what === 'end';
      snaps.push(Object.assign({ what, dg: full ? dgV(dg) : dgS(dg), prog: progV(dg), sealed: dg.sealed(), ready: dg.bossReady(), cleared: dg.clearedCount(), events: takeEvents(w),
        loot: w.loot.slice(lootAt).map(lootV), chests: w.chests.slice(chestAt).map(chestV), portals: w.portals.map(portalV), props: w.props.map(propV),
        await: !!w.awaitChoice, mod: [w.mod.hp, w.mod.dmg, w.mod.reward], inDark: !!w.inDark, tips: !!(w.tips && w.tips.dark), xp: w.runStats.xp, shards: w.runStats.shards || 0, p: pj === lastP ? '=' : pj }, extra || {}));
      lootAt = w.loot.length; chestAt = w.chests.length; lastP = pj;
    };
    snap('init', { npcs: w.npcs.map(npcV) });
    const pl = w.player;
    const objV = () => { dg.objTimer = 0; dg.updateObjective(1); const o = dg.objective; const d = dg.objectiveDir(); return { obj: o ? (o.reg ? 'room:' + o.id : 'portal:' + o.label) : null, dir: d ? [d[0], d[1]] : null }; };
    snap('start', Object.assign({ nextRoom: dg.nextRoom() ? dg.nextRoom().id : null }, objV()));
    // у дверей запечатанной арены — подсказка
    if (dg.seal && dg.bossRoom.reg.doors.length) {
      const d0 = dg.bossRoom.reg.doors[0]; pl.x = d0.x; pl.y = d0.y;
      dg.update(0.05); dg.update(0.05);
      snap('seal door', { current: dg.current ? dg.current.id : null });
    }
    const order = dg.rooms.slice();
    if (cfg.reverse) order.reverse();
    let k = 0;
    for (const room of order) {
      if (cfg.mode === 'abyss' && k >= 3) break;
      if (room.cleared) continue;
      const goal = dg.roomGoal(room), anchor = dg.roomAnchor(room);
      pl.x = goal[0]; pl.y = goal[1];
      const inside = dg.insideRoom(room, pl);
      const r = dg.roomAt(pl);
      snap('roomAt ' + room.id, { goal, anchor, inside, got: r ? r.id : null, nextRoom: dg.nextRoom() ? dg.nextRoom().id : null });
      if (!r) continue;
      dg.enter(r);
      const timers = w.timers.length; w.timers.length = 0;
      snap('enter ' + r.id, { timers, local: !!w.nav.localReach });
      if (k === 1 && cfg.kills) {
        for (const [tid, elite] of [[L.enemies[0], false], [L.elite || L.enemies[0], true], [L.enemies[L.enemies.length - 1], false]]) {
          const def = D.enemies[tid];
          dg.onKill({ x: pl.x + 10, y: pl.y, coins: def.coins, def, elite, xp: def.xp, isBoss: false });
        }
        snap('kills');
      }
      dg.clearRoom(r);
      snap('clear ' + r.id, objV());
      w.awaitChoice = false;
      dg.update(0.05);
      snap('update ' + r.id, { current: dg.current ? dg.current.id : null });
      k++;
    }
    // испытания у печати
    for (const st of w.npcs.filter((n) => n.station === 'seal')) {
      const ok = dg.startTrial(st);
      const timers = w.timers.length; w.timers.length = 0;
      snap('trial ' + st.room, { ok, timers });
      if (ok) { const tr = dg.trials.find((t) => t.id === st.room); dg.clearRoom(tr); snap('trial clear'); snap('trial again', { ok: dg.startTrial(st) }); }
    }
    // арена
    if (!dg.finished) {
      const B = dg.bossRoom, goal = dg.roomGoal(B);
      pl.x = goal[0]; pl.y = goal[1];
      const r = dg.roomAt(pl);
      if (r) { dg.enter(r); }
      const timers = w.timers.length; w.timers.length = 0;
      snap('boss enter', { got: r ? r.id : null, timers });
      if (r) {
        let b;
        if (dg.finale === 'mini' && cfg.mode === 'story') { const def = D.enemies[L.elite]; b = { x: B.x, y: B.y, name: 'Мини-босс: ' + def.name, def, mini: true }; }
        else { const bid = cfg.mode === 'abyss' ? dg.bossIds[0] : L.boss.id, def = D.bosses[bid]; b = { x: B.x, y: B.y, name: def.name, def, isBoss: true, tag: 'bossT' }; }
        dg.bossDefeated(b);
        snap('boss down', objV());
        const ts = w.timers; w.timers = [];
        for (const t of ts) t.fn();
        snap('timers', { n: ts.length });
      }
    }
    snap('end', Object.assign({ nextRoom: dg.nextRoom() ? dg.nextRoom().id : null }, objV()));
    cases.push(Object.assign({}, cfg, { L: { id: L.id, floor: L.floor, lvl: L.lvl, finale: L.finale || null }, snaps }));
  };
  const prof = (k, f) => { const p = cleared(P.fresh(), k); p.stats.runs = 3; if (f) f(p); return json(p); };
  let rs = 1;
  for (const lid of D.levelOrder) {
    runCase({ name: 'сюжет ' + lid, mode: 'story', lid, mseed: 100 + rs, rseed: rs++, p0: prof(D.levelOrder.indexOf(lid)), kills: true });
    runCase({ name: 'сюжет повтор ' + lid, mode: 'story', lid, mseed: 300 + rs, rseed: rs++, p0: prof(25, (p) => { p.firstRewards[lid] = true; p.ownedSkills = p.ownedSkills.concat(['slash_wave', 'shadow_step']); }), tier: 2, reverse: true, season: rs % 2 ? 'autumn' : null });
  }
  for (const lid of ['1.3', '2.5', '3.3', '5.5', '4.1']) {
    runCase({ name: 'разлом ' + lid, mode: 'rift', lid, base: lid, stash: ['r1', 'r2'], mseed: 500 + rs, rseed: rs++, p0: prof(25), tier: 3, affix: 0.3, kills: true });
    runCase({ name: 'неделя ' + lid, mode: 'rift', lid, base: lid, mseed: 600 + rs, rseed: rs++, p0: prof(25, (p) => { p.weekly = { 202646: 40 }; }), weekly: [202647, 75], allDark: true, rewardMul: 1.75 });
    runCase({ name: 'неделя повтор ' + lid, mode: 'rift', lid, base: lid, mseed: 650 + rs, rseed: rs++, p0: prof(25, (p) => { p.weekly = { 202647: 40 }; }), weekly: [202647, 75] });
    runCase({ name: 'день ' + lid, mode: 'rift', lid, base: lid, mseed: 700 + rs, rseed: rs++, p0: prof(25, (p) => { p.daily = { 20261117: 50 }; }), daily: 20261118, season: 'winter' });
    runCase({ name: 'день повтор ' + lid, mode: 'rift', lid, base: lid, mseed: 750 + rs, rseed: rs++, p0: prof(25, (p) => { p.daily = { 20261118: 5000 }; }), daily: 20261118 });
    runCase({ name: 'только боссы ' + lid, mode: 'rush', lid, mseed: 800 + rs, rseed: rs++, p0: prof(25), rush: [['1.5', lid, '5.5'], 1] });
    runCase({ name: 'только боссы финал ' + lid, mode: 'rush', lid, mseed: 850 + rs, rseed: rs++, p0: prof(25), rush: [['1.5', lid], 1] });
  }
  for (const [depth, block] of [[1, 11], [9, 12], [5, 13], [19, 14], [10, 15]]) runCase({ name: 'Бездна ' + depth, mode: 'abyss', depth, block, mseed: 900 + rs, rseed: rs++, p0: prof(25), affix: 0.2, kills: true });
  runCase({ name: 'пати из трёх', mode: 'story', lid: '2.2', mseed: 999, rseed: rs++, p0: prof(8, (p) => { p.ownedHeroes = ['hunter', 'fox', 'angel']; p.party = ['fox', 'angel']; }), party: ['fox', 'angel'] });
  S.push(...cases);
}

// =====================================================================================================
// game: связка game.js — запуск уровней и режимов, переносимое между уровнями, выход, порталы, награда, кооператив без сети.
// Погода (modes.js) и ящики (world.js) — настоящие (после слияния частей).
{
  const S = sec('game');
  const gV = () => {
    const w = game.world;
    if (!w) return { scene: game.scene, world: null, p: json(game.profile) };
    const dg = w.dungeon;
    return {
      scene: game.scene, kind: w.kind, hubScene: w.hubScene || null, mode: w.mode || null, tier: w.tier || 0, hardened: !!w.hardened, seed: w.seed || 0, base: w.baseLevelId || null,
      randomEl: !!w.randomEl, affixRate: w.affixRate || 0, affixCap: w.affixCap || 0, enemySpeed: w.enemySpeed || 0, hpCap: w.hpCap || 0, noPotions: !!w.noPotions, allDark: !!w.allDark,
      weekly: w.weekly ? [w.weekly.key, w.weekly.pct, w.weekly.mods] : null, daily: w.daily || 0, rush: w.rush ? [w.rush.list.slice(), w.rush.idx] : null,
      abyss: w.abyss ? [w.abyss.depth, w.abyss.block, w.abyss.seed] : null, mod: [w.mod.hp, w.mod.dmg, w.mod.reward], season: w.season ? w.season.id : null,
      weather: w.weather || null, tide: w.tide || null, level: w.level ? [w.level.id, w.level.finale || null, w.level.rooms ? w.level.rooms.length : -1, w.level.waves || 0] : null,
      player: [w.player.x, w.player.y], coopGuest: !!w.coopGuest, paused: !!w.paused, bless: Object.entries(w.bless || {}), blessCount: Object.entries(w.blessCount || {}),
      dg: dg ? { mode: dg.mode, finale: dg.finale, need: dg.need === undefined ? null : dg.need, depth: dg.depth || 0, rooms: dg.rooms.map((r) => [r.id, r.waves, !!r.cleared, !!r.free]), boss: [dg.bossRoom.id, dg.bossRoom.idx] } : null,
      npcs: w.npcs.map(npcV), chests: w.chests.map(chestV), loot: w.loot.map(lootV), portals: w.portals.map(portalV), props: w.props.map(propV), timers: w.timers.length, events: takeEvents(w),
      p: json(game.profile),
    };
  };
  const scen = (name, fn) => {
    E.setTime(NOW0, 0); E.reseed(41, 30000);
    const ops = [];
    const api = {};
    const run = (op, args, f) => { const r = f(); ops.push({ op, args, r: r === undefined ? null : r, s: gV() }); };
    api.prof = (p) => { E.reseed(41, 30000); game.profile = p; game.festShown = false; game.world = null; game.scene = 'title'; ops.push({ op: 'prof', args: [json(p)] }); };
    api.time = (now, tz) => { E.setTime(now, tz); ops.push({ op: 'time', args: [now, tz] }); };
    api.hub = () => run('hub', [], () => { game.startHub(); });
    api.level = (lid, o) => run('level', [lid, o || null], () => game.startLevel(lid, o ? { tier: o.tier, hardened: o.hardened } : undefined));
    api.next = (lid) => run('next', [lid], () => { game.nextLevel(lid); });
    api.rift = (seed) => run('rift', [seed || 0], () => game.startRift(seed || undefined));
    api.daily = () => run('daily', [], () => game.startDaily());
    api.weekly = (ids) => run('weekly', [ids], () => game.startWeekly(ids || undefined));
    api.rush = () => run('rush', [], () => game.startBossRush());
    api.nextRush = () => run('nextRush', [], () => { game.nextRush(); });
    api.abyss = () => run('abyss', [], () => game.startAbyss());
    api.deeper = () => run('deeper', [], () => { game.abyssDeeper(); });
    api.toAbyss = () => run('toAbyss', [], () => { game.runToAbyss(); });
    api.leave = (reason, nextId) => run('leave', [reason, nextId || null], () => { game.leaveDungeon(reason, nextId || undefined); });
    api.timers = () => run('timers', [], () => { const w = game.world, ts = w.timers; w.timers = []; for (const t of ts) t.fn(); return ts.length; });
    api.portal = (o) => run('portal', [o], () => { game.handle({ type: 'interact', obj: Object.assign({ kind: 'portal', x: 0, y: 0 }, o) }); });
    api.door = (to) => run('door', [to], () => { game.handle({ type: 'interact', obj: { kind: 'npc', id: 'townDoor', door: true, to, x: 0, y: 0 } }); });
    api.dead = () => run('dead', [], () => { game.handle({ type: 'playerDead' }); });
    api.claim = (first, lid, opt) => run('claim', [first, lid, opt], () => { const o = Object.assign({}, opt); if (opt.roll) o.roll = { arch: opt.roll.arch, extras: opt.roll.extras.map(([k, v]) => ({ k, v })) }; game.claimReward({ type: 'reward', level: D.levels[lid], first }, o); });
    api.goScene = (to) => run('goScene', [to], () => { game.goScene(to); });
    api.coopEnd = (d) => run('coopEnd', [d], () => { game.coopGuestEnd(d); });
    api.coopRun = (spec) => run('coopRun', [spec], () => game.startCoopRun(spec));
    api.coopGuest = (lid, seed) => run('coopGuest', [lid, seed], () => { game.enterCoopGuest(D.levels[lid], { mode: 'story', seed }); });
    api.carry = () => run('carry', [], () => { const c = game.runCarry(); return { tier: c.tier, hardened: !!c.hardened, mercs: c.mercs.length, mount: c.mount ? c.mount.id : null, bless: Object.entries(c.bless || {}) }; });
    fn(api);
    S.push({ name, ops });
  };
  const all = () => { const p = cleared(P.fresh(), 25); p.stats.runs = 9; p.coins = 5000; return p; };
  scen('первый забег 1.1', (a) => { a.prof(P.fresh()); a.hub(); a.level('1.1'); a.timers(); a.timers(); a.carry(); a.dead(); a.leave('dead'); });
  scen('закрытые уровни и ступени', (a) => { a.prof(P.fresh()); a.hub(); a.level('2.1'); a.level('1.1', { tier: 2 }); a.prof(all()); a.level('3.2', { tier: 9 }); a.level('3.2', { tier: 1, hardened: true }); a.leave('leave'); });
  scen('забег по уровням', (a) => { const p = all(); p.tiers = { '2.3': 3 }; a.prof(p); a.level('2.3', { tier: 2 }); a.carry(); a.next('2.4'); a.next('2.5'); a.portal({ run: true, next: '3.1' }); a.portal({ home: true }); });
  scen('следующий уровень закрыт', (a) => { const p = cleared(P.fresh(), 2); a.prof(p); a.level('1.2'); a.next('1.4'); });
  scen('после 5.5 — в Бездну', (a) => { a.prof(all()); a.level('5.5'); a.toAbyss(); a.deeper(); a.portal({ deeper: true }); a.leave('dead'); a.hub(); });
  scen('выход с переходом', (a) => { a.prof(cleared(P.fresh(), 4)); a.level('1.4'); a.leave('win', '1.5'); a.leave('win', '3.3'); });
  scen('разлом', (a) => { a.prof(all()); a.rift(12345); a.timers(); a.leave('win'); a.rift(); a.portal({ label: 'x' }); });
  for (const [t, tz] of [[NOW0, 0], [Date.UTC(2026, 0, 1, 2), -5], [Date.UTC(2027, 0, 3, 23), 3]]) {
    scen('испытание дня ' + t, (a) => { a.time(t, tz); a.prof(all()); a.daily(); a.leave('dead'); a.daily(); a.leave('win'); });
    scen('испытание недели ' + t, (a) => { a.time(t, tz); a.prof(all()); a.weekly(['hp', 'dmg', 'elite', 'dark', 'nopot', 'glass', 'speed']); a.leave('leave'); a.weekly([]); a.leave('win'); a.weekly(['dark', 'x']); });
  }
  scen('только боссы', (a) => { a.prof(all()); a.rush(); a.nextRush(); a.portal({ rush: true, next: true }); a.leave('win'); a.prof(cleared(P.fresh(), 3)); a.rush(); a.leave('dead'); });
  scen('Бездна', (a) => { a.prof(all()); a.abyss(); a.carry(); a.deeper(); a.leave('leave'); });
  scen('награда босса', (a) => {
    const p = all(); a.prof(p); a.level('2.5');
    a.claim(true, '2.5', { kind: 'item', id: 'w_novice_sword', n: 0, coins: 0, roll: { arch: 'b', extras: [['crit', 5]] }, note: 'x' });
    a.claim(false, '2.5', { kind: 'skill', id: 'holy_burst', note: 'x' });
    a.claim(false, '2.5', { kind: 'skill', id: 'holy_burst', note: 'x' });
    a.claim(true, '2.5', { kind: 'item', id: 'skill_token', n: 1, coins: 152, note: 'x' });
    a.claim(false, '2.5', { kind: 'item', id: 'potion_l', n: 3, note: 'x' });
    a.leave('win');
    a.claim(false, '2.5', { kind: 'item', id: 'w_novice_sword', note: 'x' });
    a.claim(false, '2.5', { kind: 'item', id: 'potion_s', note: 'x' });
  });
  scen('лобби и город', (a) => { a.prof(cleared(P.fresh(), 3)); a.hub(); a.door('town'); a.door('lobby'); a.goScene('town'); a.goScene('lobby'); a.timers(); });
  scen('кооператив без сети', (a) => {
    a.prof(all()); a.hub();
    a.coopEnd({ reason: 'win', coins: 120.4, xp: 300, items: { potion_s: 3, w_novice_sword: 1, pet_food: 150, skill_token: -2, a_cloak: 1, nothing: 2 } });
    a.coopEnd({ reason: 'dead', coins: 999, xp: 0 });
    a.coopEnd({ reason: 'win', coins: 7, xp: 25.6 });
    a.coopRun({ mode: 'rift' }); a.leave('leave');
    a.coopRun({ mode: 'story', lid: '1.2' }); a.leave('win');
    a.coopGuest('1.3', 777); a.leave('win');
    a.coopGuest('1.3', 0); a.leave('win');
  });
}

fs.writeFileSync(OUT, JSON.stringify(out));
let n = 0; for (const k in out.sections) n += out.sections[k].length;
console.log('parity_flow.json: ' + (fs.statSync(OUT).size / 1048576).toFixed(2) + ' МБ, записей ' + n);
