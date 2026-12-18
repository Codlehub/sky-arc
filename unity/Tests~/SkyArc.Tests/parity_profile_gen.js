// Эталон паритета «данные + профиль»: запускает настоящие src/core/{util,data,profile,stations}.js в node и пишет parity_profile.json.
// Сценарий — последовательность шагов «операция + аргументы»; после каждого шага записаны результат, число вызовов Math.random,
// сохранение (JSON.stringify профиля целиком или его SHA-1) и содержимое хранилища. ParityProfile.cs повторяет те же шаги в C#.
// У каждого сценария свой контекст: свои часы, свой Math.random (mulberry32) и свой счётчик uid.
// Запуск: node parity_profile_gen.js [--full]   (--full — писать сохранение целиком на каждом шаге, для разбора расхождений)
process.env.TZ = 'UTC';
const fs = require('fs'), path = require('path'), vm = require('vm'), crypto = require('crypto');
const ROOT = path.join(__dirname, '..', '..', '..');
const FULL = process.argv.includes('--full');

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
const sha = (s) => crypto.createHash('sha1').update(s, 'utf8').digest('hex').slice(0, 16);
const clone = (v) => (v === undefined ? null : JSON.parse(JSON.stringify(v)));

const NOW0 = 1700000000000;   // 2023-11-14T22:13:20Z — идёт осенний праздник
const KEY = 'skyarc2d_save';
const SCRIPTS = ['data/bundle.js', 'src/core/util.js', 'src/core/data.js', 'src/core/profile.js', 'src/core/stations.js']
  .map((f) => new vm.Script(fs.readFileSync(path.join(ROOT, f), 'utf8'), { filename: f }));

// Свежий контекст ядра: фиксированные часы (clock.now), Math.random со счётчиком, хранилище в памяти.
function makeEnv(now, seed) {
  const clock = { now }, st = { calls: 0, warns: 0 }, rnd = mulberry(seed), store = {};
  const M = {};
  for (const k of Object.getOwnPropertyNames(Math)) M[k] = Math[k];
  M.random = () => { st.calls++; return rnd(); };
  class FakeDate extends Date {
    constructor(...a) { if (a.length === 0) super(clock.now); else super(...a); }
    static now() { return clock.now; }
  }
  const ctx = { console: { log() {}, warn() { st.warns++; }, error() { st.warns++; } }, Math: M, Date: FakeDate, performance: { now: () => 0 }, setTimeout: () => 0 };
  ctx.window = ctx; vm.createContext(ctx);
  for (const s of SCRIPTS) s.runInContext(ctx);
  const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA);
  SA.DATA = D; SA.Profile.init(D);
  const storage = { get: (k) => (k in store ? store[k] : null), set: (k, v) => { store[k] = v; } };
  return { SA, D, P: SA.Profile, clock, st, store, storage, p: null };
}

// ---------- операции: имя → вызов функции SA.Profile и вид результата, пригодный для JSON ----------
const PROP_KEYS = ['stun3', 'lifesteal', 'elude', 'bleed', 'poison', 'mark', 'knock', 'ward', 'chain', 'homing', 'ricochet', 'explode'];
const un = (v) => (v === null ? undefined : v);
const nn = (v) => (v === undefined ? null : v);
const rngOf = (seed) => (seed == null ? undefined : mulberry(seed));
const wsView = (st) => ({
  id: st.id, defName: st.def.name, clsName: st.cls.name, clsId: st.clsId, el: st.el || null, atk: st.atk, plus: st.plus, mode: st.mode, charged: st.charged || null, thrown: !!st.thrown,
  arch: st.arch || null, archSkill: st.archSkill || null, props: PROP_KEYS.map((k) => st.props[k] || 0), speedK: st.speedK, critBonus: st.critBonus,
});
const seasonView = (s) => (s ? { id: s.id, key: s.key, name: s.def.name } : null);
const OPS = {
  fresh: (e) => { e.p = e.P.fresh(); },
  load: (e) => { e.p = e.P.load(e.storage); },
  save: (e) => { e.P.save(e.p, e.storage); },
  reset: (e) => { e.p = e.P.reset(e.storage); },
  migrate: (e, json) => { e.p = e.P.migrate(JSON.parse(json)); },
  applyDev: (e) => { e.P.applyDev(e.p); },
  consts: (e) => ({
    key: e.P.KEY, invCap: e.P.INV_CAP, maxLevel: e.P.MAX_LEVEL, talentReset: e.P.TALENT_RESET, plotPrice: e.P.PLOT_PRICE,
    chests: e.P.chestIds().map((k) => { const c = e.D ? e.D.sys.chests[k] : D.sys.chests[k]; return { id: k, name: c.name, price: c.price, grow: c.grow, drops: c.drops.length }; }),
  }),
  itemDef: (e, id) => { const d = e.P.itemDef(id); return d ? { name: d.name, price: d.price || 0, floor: d.floor || 0, relic: !!d.relic } : null; },
  itemKind: (e, id) => e.P.itemKind(id),
  itemByUid: (e, uid) => { const i = e.P.itemByUid(e.p, uid); return i ? i.id : null; },
  addItem: (e, id, n) => e.P.addItem(e.p, id, un(n)),
  addInstance: (e, id) => e.P.addInstance(e.p, id).uid,
  addWeaponDrop: (e, id, roll, temp, force) => { const i = e.P.addWeaponDrop(e.p, id, roll, temp, force); return i ? i.uid : null; },
  rollWeapon: (e, id, seed) => e.P.rollWeapon(id, mulberry(seed)),
  count: (e, id) => e.P.count(e.p, id),
  take: (e, id, n) => e.P.take(e.p, id, n),
  archOf: (e, uid) => e.P.archOf(e.P.itemByUid(e.p, uid)).name,
  weaponStats: (e, uid) => wsView(e.P.weaponStats(e.p, uid == null ? undefined : e.P.itemByUid(e.p, uid))),
  armorDef: (e) => { const d = e.P.armorDef(e.p); return d ? d.name : null; },
  helmetDef: (e) => { const d = e.P.helmetDef(e.p); return d ? d.name : null; },
  isHelmet: (e, id) => e.P.isHelmet(id),
  wear: (e, uid) => e.P.wear(e.p, uid),
  heroStats: (e, heroId, comp, lvl) => { const s = e.P.heroStats(e.p, un(heroId), !!comp, un(lvl)); return { maxHp: s.maxHp, def: s.def, dmgMul: s.dmgMul, speed: s.speed, armor: s.armor }; },
  heroLevel: (e, heroId) => e.P.heroLevel(e.p, un(heroId)),
  heroXp: (e, heroId) => e.P.heroXp(e.p, un(heroId)),
  setHeroLevel: (e, heroId, lvl) => { e.P.setHeroLevel(e.p, heroId, lvl); },
  xpNeed: (e, lvl) => e.P.xpNeed(lvl),
  addXP: (e, xp, heroId) => e.P.addXP(e.p, xp, un(heroId)),
  setWeapon: (e, slot, uid) => { e.P.setWeapon(e.p, slot, uid); },
  setSkill: (e, slot, sid) => { e.P.setSkill(e.p, slot, sid); },
  setActiveSet: (e, slot) => e.P.setActiveSet(e.p, slot),
  skillIssue: (e, sid, slot) => e.P.skillIssue(e.p, sid, slot),
  hasSkill: (e, sid) => e.P.hasSkill(e.p, sid),
  runningSkill: (e, slot) => e.P.runningSkill(e.p, slot),
  equipped: (e, uid) => e.P.equipped(e.p, uid),
  startRun: (e) => { e.P.startRun(e.p); },
  endRun: (e, ok) => { e.P.endRun(e.p, ok); },
  tempWeapons: (e) => e.P.tempWeapons(e.p).map((i) => i.uid),
  isCleared: (e, lid) => e.P.isCleared(e.p, lid),
  isUnlocked: (e, lid) => e.P.isUnlocked(e.p, lid),
  markCleared: (e, lid, time) => e.P.markCleared(e.p, lid, time),
  maxFloorUnlocked: (e) => e.P.maxFloorUnlocked(e.p),
  unlockedLevels: (e) => e.P.unlockedLevels(e.p),
  tierOpen: (e, lid) => e.P.tierOpen(e.p, lid),
  raiseTier: (e, lid, played) => e.P.raiseTier(e.p, lid, played),
  hardenedOpen: (e) => e.P.hardenedOpen(e.p),
  shopList: (e) => e.P.shopList(e.p).map((x) => [x.id, x.price]),
  consumableList: (e) => e.P.consumableList().map((x) => [x.id, x.price]),
  isBaseLine: (e, id) => e.P.isBaseLine(id),
  buy: (e, id, price) => e.P.buy(e.p, id, price),
  sellPrice: (e, id, plus) => e.P.sellPrice(id, un(plus)),
  sellInstance: (e, uid) => e.P.sellInstance(e.p, uid),
  sellStack: (e, id, n) => e.P.sellStack(e.p, id, n),
  recipeAvailable: (e, i) => e.P.recipeAvailable(e.p, e.D.recipes[i]),
  canCraft: (e, i) => e.P.canCraft(e.p, e.D.recipes[i]),
  craft: (e, i) => e.P.craft(e.p, e.D.recipes[i]),
  upgradeCost: (e, uid) => { const c = e.P.upgradeCost(e.P.itemByUid(e.p, uid)); return { coins: c.coins, mat: nn(c.mat), n: c.n }; },
  upgrade: (e, uid) => e.P.upgrade(e.p, uid),
  rerollCost: (e, uid) => e.P.rerollCost(e.P.itemByUid(e.p, uid)),
  reroll: (e, uid, idx) => e.P.reroll(e.p, uid, idx),
  dismantleGain: (e, uid) => { const g = e.P.dismantleGain(e.P.itemByUid(e.p, uid)); return { mat: nn(g.mat), n: g.n }; },
  dismantle: (e, uid) => e.P.dismantle(e.p, uid),
  activeSkillId: (e) => e.P.activeSkillId(e.p),
  skillChoices: (e, slot) => e.P.skillChoices(e.p, un(slot)),
  altOpen: (e, heroId, sid) => e.P.altOpen(e.p, heroId, sid),
  ultOf: (e, heroId) => e.P.ultOf(e.p, heroId),
  setUlt: (e, heroId, sid) => e.P.setUlt(e.p, heroId, sid),
  buyMount: (e, id) => e.P.buyMount(e.p, id),
  setMount: (e, id) => e.P.setMount(e.p, id),
  seasonNow: (e, now) => seasonView(e.P.seasonNow(e.p, un(now))),
  seasonNowNoProfile: (e, now) => seasonView(e.P.seasonNow(null, un(now))),
  festSync: (e, now) => seasonView(e.P.festSync(e.p, un(now))),
  festAdd: (e, n) => e.P.festAdd(e.p, n),
  festBuy: (e, i) => e.P.festBuy(e.p, i),
  netName: (e) => e.P.netName(e.p),
  buyHero: (e, id) => e.P.buyHero(e.p, id),
  companionWeapon: (e, heroId, floor) => wsView(e.P.companionWeapon(heroId, floor)),
  partyList: (e) => e.P.partyList(e.p),
  coinPrice: (e, id) => e.P.coinPrice(id),
  skillRank: (e, sid) => e.P.skillRank(e.p, sid),
  skillPower: (e, sid) => { const s = e.P.skillPower(e.p, sid); return { rank: s.rank, mult: s.mult, area: s.area, cd: s.cd, branch: s.branch }; },
  skillUpgradeCost: (e, sid) => { const c = e.P.skillUpgradeCost(e.p, sid); return c ? { tokens: c.tokens, coins: c.coins, mat: nn(c.mat), n: c.n } : null; },
  upgradeSkill: (e, sid, branch) => e.P.upgradeSkill(e.p, sid, un(branch)),
  chestPool: (e) => { const b = e.P.chestPool(e.p); return { common: b.common, uncommon: b.uncommon, rare: b.rare, epic: b.epic }; },
  chestPrice: (e, type) => e.P.chestPrice(e.p, type),
  chestDrops: (e, type) => { const r = e.P.chestDrops(e.p, type); return { forced: r.forced, list: r.list.map((d) => [d.kind, d.id, d.n, d.rarity, d.chance]) }; },
  openChest: (e, type, seed) => {
    const r = e.P.openChest(e.p, type, rngOf(seed));
    return r.err ? { err: r.err } : { kind: r.kind, id: nn(r.id), n: r.n, rarity: r.rarity, hist: e.P.historyName(e.p.chestHistory[0]), count: r.list.length };
  },
  zsetPrice: (e, id) => e.P.zsetPrice(e.p, id),
  buyZset: (e, id) => e.P.buyZset(e.p, id),
  petLevel: (e, id) => e.P.petLevel(e.p, id),
  petPower: (e, id) => { const s = e.P.petPower(e.p, id); return { lvl: s.lvl, mul: s.mul, cd: s.cd }; },
  grantPet: (e, id) => { e.P.grantPet(e.p, id); },
  buyPet: (e, id) => e.P.buyPet(e.p, id),
  petUpgradeCost: (e, id) => { const c = e.P.petUpgradeCost(e.p, id); return c ? { feed: c.feed, coins: c.coins } : null; },
  upgradePet: (e, id) => e.P.upgradePet(e.p, id),
  buySkin: (e, id) => e.P.buySkin(e.p, id),
  heroSkinFilter: (e, heroId) => e.P.heroSkinFilter(e.p, heroId),
  grantReward: (e, r) => e.P.grantReward(e.p, r),
  applyPurchase: (e, order) => e.P.applyPurchase(e.p, order),
  codexHas: (e, id) => e.P.codexHas(e.p, id),
  achieveValue: (e, i) => e.P.achieveValue(e.p, e.D.sys.achievements[i]),
  checkAchievements: (e) => e.P.checkAchievements(e.p).map((a) => a.id),
  talentPoints: (e, heroId) => { const t = e.P.talentPoints(e.p, heroId); return { total: t.total, spent: t.spent, free: t.free }; },
  learnTalent: (e, heroId, tid) => e.P.learnTalent(e.p, heroId, tid),
  resetTalents: (e, heroId) => e.P.resetTalents(e.p, heroId),
  talentFx: (e, heroId) => e.P.talentFx(e.p, heroId),
  gardenOf: (e) => { const g = e.P.gardenOf(e.p); return { open: g.open, n: g.plots.length }; },
  plotState: (e, i, now) => {
    const s = e.P.plotState(e.p, i, now);
    return { locked: !!s.locked, price: nn(s.price), empty: !!s.empty, seed: nn(s.seed), k: nn(s.k), left: nn(s.left), ripe: !!s.ripe, watered: !!s.watered };
  },
  plant: (e, i, seed, now) => e.P.plant(e.p, i, seed, now),
  water: (e, i, now) => e.P.water(e.p, i, now),
  unlockPlot: (e) => e.P.unlockPlot(e.p),
  harvest: (e, i, now, seed) => {
    const r = e.P.harvest(e.p, i, now, rngOf(seed));
    return r.err ? { err: r.err } : { seed: nn(r.seed), out: r.out.map((o) => (o.coins !== undefined ? { coins: o.coins } : { id: o.id, n: o.n })) };
  },
  rndSeed: (e, seed) => e.P.rndSeed(rngOf(seed)),
  // --- подготовка состояния (не функции профиля): C# делает то же самое со своим сохранением ---
  // patch: список [путь, значение, удалить?]; путь — ключи и индексы от корня сохранения
  patch: (e, list) => {
    for (const [pth, v, del] of list) {
      let o = e.p;
      for (let i = 0; i < pth.length - 1; i++) o = o[pth[i]];
      if (del) delete o[pth[pth.length - 1]]; else o[pth[pth.length - 1]] = v;
    }
  },
  trimItems: (e, n) => { e.p.items = e.p.items.slice(0, n); },
  keepEquipped: (e) => { e.p.items = e.p.items.filter((i) => e.P.equipped(e.p, i.uid)); },
};

const out = { note: 'parity_profile_gen.js', scenarios: [] };
let totalSteps = 0;

// Сценарий: opts — { now, seed, tz (смещение местного времени от UTC в часах), release }.
function scenario(name, opts, fn) {
  const now = opts.now || NOW0, seed = opts.seed || 1, tz = opts.tz || 0;
  process.env.TZ = tz ? 'Etc/GMT' + (tz > 0 ? '-' : '+') + Math.abs(tz) : 'UTC';
  const e = makeEnv(now, seed), steps = [];
  if (opts.release) e.D.sys.build.release = true;
  let lastP = null, lastS, lastW = 0, nState = 0;
  const tail = (rec, forceFull) => {
    rec.c = e.st.calls;
    const pj = e.p ? JSON.stringify(e.p) : null;
    if (pj !== lastP) { if (FULL || forceFull || opts.full) rec.p = pj; else rec.h = pj === null ? null : sha(pj); lastP = pj; }
    const sj = e.store[KEY];
    if (sj !== lastS) { rec.s = sj === undefined ? null : sj; lastS = sj; }
    if (e.st.warns !== lastW) { rec.w = e.st.warns; lastW = e.st.warns; }
    steps.push(rec);
  };
  const S = {
    e, D: e.D, P: e.P, name,
    get p() { return e.p; },
    get now() { return e.clock.now; },
    step(op, ...a) {
      if (!OPS[op]) throw new Error('нет операции ' + op);
      const rec = { op, a: clone(a) };
      let r;
      try { r = OPS[op](e, ...clone(a)); } catch (err) { throw new Error('сценарий «' + name + '», шаг ' + steps.length + ' ' + op + ' ' + JSON.stringify(a) + ': ' + err.stack); }
      rec.r = clone(r);
      tail(rec, false);
      return r;
    },
    // Прямое изменение сохранения в JS (подготовка состояния): C# перечитывает сохранение из записанного JSON и проверяет, что пишет его так же.
    // Точечная правка сохранения: set('coins', 5, 'settings.devMoney', false, ['cleared', '1.1'], {…}) — пары «путь, значение».
    set(...kv) {
      const list = [];
      for (let i = 0; i < kv.length; i += 2) list.push([Array.isArray(kv[i]) ? kv[i] : kv[i].split('.'), kv[i + 1]]);
      return S.step('patch', list);
    },
    del(pth) { return S.step('patch', [[Array.isArray(pth) ? pth : pth.split('.'), null, true]]); },
    mut(f) { f(e.p); nState++; const rec = { op: 'state' }; lastP = null; tail(rec, true); },
    clock(t) { e.clock.now = t; steps.push({ op: 'clock', a: [t] }); },
    release(on) { e.D.sys.build.release = on; steps.push({ op: 'release', a: [on] }); },
    store(v) { e.store[KEY] = v; lastS = v; steps.push({ op: 'storageSet', a: [v] }); },
  };
  fn(S);
  totalSteps += steps.length;
  out.scenarios.push({ name, now, seed, tz, release: !!opts.release, steps });
}

// Сохранение для проверок загрузки: делается в отдельном контексте, чтобы не трогать ГСЧ сценария.
function makeSave(seed, f) {
  const t = makeEnv(NOW0 - 86400000 * 30, seed), p = t.P.fresh();
  f(p, t);
  return JSON.stringify(p);
}
const NEW_KEYS = ['codex', 'achieved', 'daily', 'weekly', 'garden', 'talents', 'ultSel', 'mounts', 'fest', 'netName'];
const DAY = 86400000;
const utc = (y, m, d, h) => Date.UTC(y, m - 1, d, h || 0, 0, 0);

// ---------- 0. Данные: всё, что отдаёт SA.loadData (кроме карт, спрайтов и текстов лицензий) ----------
{
  const e = makeEnv(NOW0, 1), D = e.D;
  out.data = {
    heroes: D.heroOrder.map((id) => D.heroes[id]), heroOrder: D.heroOrder, skills: D.skills, classes: D.classes, rarity: D.rarity,
    weapons: D.weapons, armor: D.armor, consumables: D.consumables, materials: D.materials, recipes: D.recipes, pickups: D.pickups, seeds: D.seeds, upgrade: D.upgrade,
    elements: D.elements, elementMult: D.elementMult, elementEffects: D.elementEffects, elementWeakTo: D.elementWeakTo, elementResists: D.elementResists,
    enemies: D.enemies, enemyScaling: D.enemyScaling, bosses: D.bosses, bossScaling: D.bossScaling, floors: D.floors, levels: D.levels, levelOrder: D.levelOrder, sys: D.sys,
  };
}

// ---------- 1. Пустое хранилище: форма нового профиля, запись и чтение ----------
scenario('новый профиль: load на пустом хранилище, save → load, reset', { seed: 2025, full: true }, (S) => {
  S.step('consts');
  S.step('load');
  S.step('save');
  S.step('load');
  S.step('applyDev');
  S.mut((p) => { p.settings.devMoney = false; p.coins = 120; p.zcoin = 7; });
  S.step('applyDev');
  S.step('save'); S.step('load');
  S.step('reset');
  S.step('fresh');
  S.step('save'); S.step('load');
});
scenario('выпуск: тестовых режимов нет', { seed: 77, release: true, full: true }, (S) => {
  S.step('load');
  S.step('save'); S.step('load');
  S.mut((p) => { p.settings.devMoney = true; p.settings.devUnlock = true; p.settings.devSeason = 'winter'; p.coins = 5; });
  S.step('seasonNow', null);
  S.step('applyDev');
  S.step('seasonNow', null);
  S.release(false);
  S.mut((p) => { p.settings.devMoney = true; });
  S.step('applyDev');
  S.step('save'); S.step('load');
});

// ---------- 2. Миграции и повреждённые сохранения ----------
{
  const v1 = makeSave(11, (p) => {
    p.saveVersion = 1; p.level = 9; p.xp = 12; p.activeSkill = 'hunter_mark';
    delete p.heroProg; delete p.sets; delete p.activeSet; delete p.pets; delete p.settings.music; delete p.stats.deaths; delete p.equip.helmet;
    for (const k of NEW_KEYS) delete p[k];
    p.chestPity = { floor: { rare: 1, epic: 2 } };
    p.ownedHeroes = ['hunter', 'angel'];
  });
  const v1b = makeSave(12, (p) => {
    delete p.saveVersion; p.level = 0; p.activeSkill = ''; p.heroProg = { hunter: { level: 3, xp: 7 } };
    delete p.settings.devMoney; delete p.equip.helmet;
    for (const k of NEW_KEYS) delete p[k];
    p.chestPity = { premium: { rare: 4, epic: 9 }, floor: null };
    p.ownedHeroes = ['hunter', 'fox', 'witch']; p.activeHero = 'fox'; p.xp = 55;
  });
  // сохранение прежней сборки v2: нет новых разделов, запас забега старого вида, настройки интерфейса, неизвестные ключи
  const old2 = makeSave(13, (p, t) => {
    for (const k of NEW_KEYS) delete p[k];
    delete p.equip.helmet; delete p.settings.devMoney;
    p.settings.aimMode = 'auto'; p.settings.textScale = 1.15; p.settings.caps = false; p.settings.layout = { atk: [10, 20] };
    p.stats.runsWon = 3; p.stats.kills = 41;
    const w = t.P.addWeaponDrop(p, 'w_thorn_blade', { arch: 'b', extras: [{ k: 'crit', v: 4 }] }, false); w.plus = 2;
    const tmp = t.P.addWeaponDrop(p, 'w_novice_sword', null, true);
    p.runBackup = { sets: p.sets.map((s) => Object.assign({}, s)), activeSet: 0 };
    p.sets[1].weapon = tmp.uid; p.sets[1].skill = 'slash_wave'; p.ownedSkills.push('slash_wave'); p.skillRanks.slash_wave = { rank: 3, branch: 'a' };
    p.coins = 1234; p.zcoin = 55; p.shards = 3; p.ownedHeroes.push('fox'); p.heroProg.fox = { level: 12, xp: 345 }; p.party = ['fox'];
    p.stacks.pollen = 7; p.chestPity.premium = { rare: 2, epic: 5 }; p.chestHistory.push({ t: 5, type: 'premium', id: 'w_fey_fan', rarity: 'common' }); p.chestOpened = 1;
    p.purchases.push({ orderId: 'A', sku: 'zcoin_100', zc: 100, t: 6 });
    p.cleared['1.1'] = { count: 2, best: 77.5 }; p.firstRewards['1.1'] = true; p.tiers['1.1'] = 2; p.bestiary.petal_spirit = 1;
    p.pets.spark = { lvl: 2 }; p.activePet = 'spark';
    p.quests = { day: '2026-11-09', done: { crates: true }, once: {}, active: { id: 'garden', step: 0, can: true, beds: [true, null, true] } };
    p.skins = { owned: ['dawn'], hero: { hunter: 'dawn' } };
    p.abyss = { bestDepth: 11, bestTime: 123.25, runs: 2 }; p.riftWins = 1; p.tutorialDone = true;
    p.guide = { seen: ['heroes', 'grocer'], steps: { move: 1, attack: 1 } };
    p.futureField = { a: [1, 2], b: 'x' };
  });
  // сохранение нынешней сборки со всеми разделами
  const cur = makeSave(14, (p, t) => {
    p.settings.devMoney = false; p.settings.devSeason = 'off'; p.settings.netUrl = 'http://x'; p.coins = 800; p.zcoin = 31;
    p.daily = { 20261117: 91, 20261030: 120 }; p.weekly = { 202647: 35, 202640: 10 };
    p.achieved = { first_blood: 1699990000000 }; p.codex.w_fey_fan = 1;
    p.garden.open = 4; p.garden.plots[1] = { seed: 'seed_sunberry', at: NOW0 - 1e6 - 0.25, watered: true };
    p.talents = { hunter: { t_power: 2 }, fox: {} }; p.ultSel = { hunter: 'hunter_pillars' };
    p.mounts = { owned: ['boar', 'disc'], active: 'disc' }; p.fest = { key: 'autumn-2023', tokens: 45 }; p.netName = 'Игрок 321';
    const h = t.P.addInstance(p, 'h_leather_cap'); p.equip.helmet = h.uid;
    const tmp = t.P.addWeaponDrop(p, 'w_wood_axe', t.P.rollWeapon('w_wood_axe', mulberry(5)), true);
    t.P.startRun(p);
    t.P.setWeapon(p, 1, tmp.uid); p.coins += 500; p.shards += 2; p.stacks.pollen = 4; p.stacks.potion_s = 1;
    p.quests.active = { id: 'crates', step: 1, carry: false };
    p.stats.festTokens = 45; p.stats.harvests = 2;
  });
  const dangling = makeSave(15, (p) => { p.items = p.items.filter((i) => i.id === 'a_cloak'); p.equip.weapon = 'nope'; });
  const dangling2 = makeSave(16, (p, t) => { t.P.addInstance(p, 'a_leather'); const w = t.P.addInstance(p, 'w_fey_fan'); p.equip.weapon = null; p.sets[0].weapon = null; p.activeSet = 1; p.sets[1].weapon = w.uid; });
  // забег, после которого оружия не остаётся: в JS загрузка падает внутри endRun и начинается новый профиль
  const broken = makeSave(17, (p, t) => {
    const tmp = t.P.addWeaponDrop(p, 'w_wood_axe', null, true);
    p.items = p.items.filter((i) => i.id !== 'w_novice_sword');
    t.P.startRun(p); p.runBackup.sets[0].weapon = 'gone';
    p.sets[0].weapon = tmp.uid; p.equip.weapon = tmp.uid;
  });
  const saves = { 'v1': v1, 'v1 без saveVersion': v1b, 'v2 прежней сборки': old2, 'v2 нынешней сборки, игра закрыта в забеге': cur, 'нет оружия': dangling, 'оружие не в комплекте': dangling2, 'забег без оружия': broken };
  let n = 0;
  for (const name in saves) {
    scenario('загрузка сохранения: ' + name, { seed: 300 + n, now: NOW0 + n * 1000, full: true }, (S) => {
      S.step('migrate', saves[name]);
      S.step('save');
      S.step('load');
      S.store(saves[name]);
      S.step('load');
      S.step('save'); S.step('load');
      S.step('checkAchievements');
      S.step('heroStats', null, false, null);
      S.step('weaponStats', null);
      S.step('skillChoices', null);
    });
    n++;
  }
  scenario('загрузка: повреждённые сохранения', { seed: 350, full: true }, (S) => {
    for (const raw of ['{bad json', '', '{"settings":null}', '{"saveVersion":2,"stats":null}', '{}', '{"saveVersion":2}', '[1,2]x', 'null', '123', '"abc"', 'true', '{"saveVersion":2}x', '{"saveVersion":2} ']) {
      S.store(raw);
      S.step('load');
      S.step('save');
    }
  });
}

// ---------- 3. Справочные функции по всем данным ----------
scenario('справочник: предметы, цены, оружие, герои', { seed: 41 }, (S) => {
  const D = S.D;
  S.step('load');
  S.set('settings.devMoney', false, 'coins', 0, 'zcoin', 0);
  for (let l = 1; l <= 36; l++) S.step('xpNeed', l);
  const all = [].concat(Object.keys(D.weapons), Object.keys(D.armor), Object.keys(D.consumables), Object.keys(D.materials), Object.keys(D.pickups), Object.keys(D.seeds), ['nope', '']);
  for (const id of all) { S.step('itemDef', id); S.step('itemKind', id); S.step('coinPrice', id); S.step('sellPrice', id, null); S.step('sellPrice', id, 3); S.step('isHelmet', id); S.step('codexHas', id); }
  for (const id of Object.keys(D.weapons)) S.step('isBaseLine', id);
  S.step('consumableList');
  // оружие: каждый вид с каждым типом и добавками
  for (const id of Object.keys(D.weapons)) {
    const u0 = S.step('addWeaponDrop', id, null, false, true);
    S.step('weaponStats', u0); S.step('archOf', u0); S.step('rerollCost', u0); S.step('dismantleGain', u0); S.step('upgradeCost', u0);
    for (const arch of ['a', 'b', 'c', 'zz']) {
      const u = S.step('addWeaponDrop', id, { arch, extras: [{ k: 'atkPct', v: 7 }, { k: 'leech', v: 2 }, { k: 'haste', v: 5 }, { k: 'crit', v: 3 }] }, arch === 'b', true);
      S.set(['items', S.p.items.length - 1, 'plus'], arch === 'a' ? 0 : arch === 'b' ? 3 : 5);
      S.step('weaponStats', u); S.step('archOf', u); S.step('dismantleGain', u); S.step('upgradeCost', u);
    }
    S.step('trimItems', 2);
  }
  for (const id of Object.keys(D.armor)) { const u = S.step('addInstance', id); S.step('upgradeCost', u); S.step('trimItems', 2); }
  for (let i = 0; i < 12; i++) for (const id of Object.keys(D.weapons)) S.step('rollWeapon', id, 4321 + i * 17 + id.length);
  for (const id of D.heroOrder) for (let f = 1; f <= 6; f++) S.step('companionWeapon', id, f);
  // герои: уровни, союзник, уровень данжа вместо своего
  for (const id of D.heroOrder) for (const lvl of [1, 7, 20, 35]) {
    S.step('setHeroLevel', id, lvl);
    S.step('heroStats', id, false, null); S.step('heroStats', id, true, null); S.step('heroStats', id, true, lvl + 3);
    S.step('ultOf', id);
    for (const sid of [].concat(D.heroes[id].alt || [], D.heroes[id].altUlt || [])) S.step('altOpen', id, sid);
  }
  S.step('heroStats', null, false, null);
  for (const lid of D.levelOrder) {
    S.step('isUnlocked', lid); S.step('isCleared', lid); S.step('tierOpen', lid);
    S.step('markCleared', lid, 100.5); S.step('markCleared', lid, 80.25); S.step('markCleared', lid, 90);
    S.step('maxFloorUnlocked'); S.step('hardenedOpen');
    if (D.levelOrder.indexOf(lid) % 5 === 4) { S.step('shopList'); S.step('chestPool'); S.step('unlockedLevels'); for (let i = 0; i < D.recipes.length; i++) S.step('recipeAvailable', i); }
    for (let t = 1; t <= 6; t++) S.step('raiseTier', lid, t === 3 ? 1 : t);
  }
  for (let i = 0; i < D.sys.achievements.length; i++) S.step('achieveValue', i);
});

// ---------- 4. Магазин, кузница, склад ----------
scenario('экономика: покупка, продажа, крафт, улучшение, свойства, разборка', { seed: 51, full: true }, (S) => {
  const D = S.D;
  S.step('load');
  S.mut((p) => { p.settings.devMoney = false; p.coins = 100; p.zcoin = 0; });
  const shop = S.step('shopList');
  S.step('buy', shop[0][0], shop[0][1]);
  S.step('buy', shop[3][0], 5000);
  S.mut((p) => { p.coins = 50000; });
  for (const [id, price] of shop.slice(0, 6)) S.step('buy', id, price);
  for (const [id, price] of S.step('consumableList')) { S.step('buy', id, price); S.step('buy', id, price); }
  S.step('buy', 'nope', 1);
  S.step('addItem', 'pollen', null); S.step('addItem', 'thorn', 30); S.step('addItem', 'plate', 30); S.step('addItem', 'petal', 30); S.step('addItem', 'crystal_s', 30); S.step('addItem', 'nope', 2);
  S.step('addItem', 'i_rage', 1); S.step('addItem', 'seed_mystic', 2);
  S.step('count', 'thorn'); S.step('count', 'nope'); S.step('take', 'thorn', 5); S.step('take', 'thorn', 500); S.step('take', 'nope', 1);
  for (let i = 0; i < D.recipes.length; i++) { S.step('canCraft', i); S.step('craft', i); }
  S.step('sellStack', 'thorn', 3); S.step('sellStack', 'thorn', 999); S.step('sellStack', 'potion_s', 1); S.step('sellStack', 'seed_mystic', 1); S.step('sellStack', 'i_rage', 1);
  // улучшение до предела и дальше
  const sword = S.p.sets[0].weapon;
  for (let i = 0; i < 7; i++) { S.step('upgradeCost', sword); S.step('upgrade', sword); S.step('addItem', 'pollen', 10); S.step('addItem', 'thorn', 10); S.step('addItem', 'plate', 10); S.step('addItem', 'petal', 10); S.step('addItem', 'crystal_s', 10); }
  S.step('upgrade', S.p.equip.armor); S.step('upgrade', 'nope');
  // случайные свойства
  const roll = S.step('rollWeapon', 'w_thorn_blade', 99);
  const wd = S.step('addWeaponDrop', 'w_thorn_blade', roll, false, false);
  const epicId = Object.keys(D.weapons).find((id) => D.weapons[id].rarity === 'epic' && !D.weapons[id].relic);
  const ep = S.step('addWeaponDrop', epicId, S.step('rollWeapon', epicId, 7), false, false);
  for (let i = 0; i < 6; i++) { S.step('reroll', ep, i % 4); S.step('reroll', wd, i % 3); S.step('weaponStats', ep); }
  S.step('reroll', ep, -1); S.step('reroll', 'nope', 0); S.step('reroll', sword, 0);
  S.mut((p) => { p.coins = 3; });
  S.step('reroll', ep, 0); S.step('upgrade', wd); S.step('craft', 0); S.step('buy', 'potion_s', 15);
  S.mut((p) => { p.coins = 99999; });
  // продажа и разборка
  S.step('sellInstance', sword); S.step('dismantle', sword); S.step('sellInstance', S.p.equip.armor); S.step('sellInstance', 'nope'); S.step('dismantle', 'nope'); S.step('dismantle', S.p.equip.armor);
  const relicId = Object.keys(D.weapons).find((id) => D.weapons[id].relic);
  const rel = S.step('addInstance', relicId);
  S.step('sellInstance', rel); S.step('dismantle', rel);
  const tmp = S.step('addWeaponDrop', 'w_wood_axe', null, true, false);
  S.step('sellInstance', tmp); S.step('dismantle', tmp); S.step('tempWeapons');
  S.step('dismantleGain', ep); S.step('dismantle', ep); S.step('sellInstance', wd);
  for (const i of S.p.items.slice()) if (!S.P.equipped(S.p, i.uid) && !i.temp && !D.weapons[i.id]) S.step('sellInstance', i.uid);
  // склад полон
  while (S.p.items.length < 40) S.step('addInstance', 'w_novice_sword');
  S.step('addItem', 'w_fey_fan', 2); S.step('addItem', 'a_leather', 1); S.step('buy', 'w_novice_sword', 10); S.step('craft', 0);
  S.step('addWeaponDrop', 'w_fey_fan', null, false, false); S.step('addWeaponDrop', 'w_fey_fan', null, true, true);
  S.mut((p) => { p.zcoin = 500; });
  S.step('openChest', 'wood', 5);
  S.step('buyHero', 'fox');
  // списание нуля из пустой ячейки: в JS получается NaN (в сохранении null)
  S.step('take', 'glass', 0); S.step('count', 'glass'); S.step('addItem', 'glass', 2); S.step('sellStack', 'obsidian', 0);
  S.step('save');
});

// ---------- 5. Комплекты, навыки, особые навыки и ульты ----------
scenario('навыки: комплекты, выбор, ранги, особые навыки и ульты', { seed: 61 }, (S) => {
  const D = S.D;
  S.step('load');
  S.mut((p) => { p.coins = 500000; p.zcoin = 5000; });
  for (const id of D.heroOrder.concat(['nobody'])) { S.step('buyHero', id); S.step('buyHero', id); }
  S.mut((p) => { p.settings.devMoney = false; p.coins = 100; p.zcoin = 100; p.ownedHeroes = ['hunter']; });
  S.step('buyHero', 'fox'); S.step('buyHero', 'witch');
  S.mut((p) => { p.coins = 500000; p.zcoin = 5000; p.ownedHeroes = D.heroOrder.slice(0, 6); });
  const skills = Object.keys(D.skills);
  const uids = {};
  for (const cls of Object.keys(D.classes)) {
    const id = Object.keys(D.weapons).find((w) => D.weapons[w].cls === cls);
    if (!id) continue;
    for (const arch of ['a', 'b', 'c']) uids[cls + arch] = S.step('addWeaponDrop', id, { arch, extras: [] }, false, true);
  }
  let n = 0;
  for (const k in uids) {
    S.step('setWeapon', n % 2, uids[k]); S.step('setActiveSet', n % 2);
    S.step('weaponStats', null); S.step('skillChoices', null); S.step('skillChoices', 1 - n % 2); S.step('activeSkillId');
    if (n % 3 === 0) for (const sid of skills) S.step('skillIssue', sid, n % 2);
    n++;
  }
  S.step('skillIssue', 'nope', 0);
  S.step('setWeapon', 0, uids.sworda); S.step('setWeapon', 1, uids.sworda); S.step('setWeapon', 1, uids.bowb); S.step('setWeapon', 0, uids.bowb);
  S.step('setActiveSet', 1); S.step('setWeapon', 1, null); S.step('setActiveSet', 1); S.step('setActiveSet', 0); S.step('equipped', uids.sworda); S.step('equipped', uids.bowb); S.step('equipped', null);
  S.mut((p) => { p.sets[1].weapon = 'nope'; });
  S.step('setActiveSet', 1); S.step('runningSkill', 1); S.step('skillChoices', 1);
  for (const hero of D.heroOrder.slice(0, 6)) {
    S.set('activeHero', hero);
    for (const lvl of [1, 6, 14, 35]) {
      S.step('setHeroLevel', hero, lvl);
      const h = D.heroes[hero];
      for (const sid of [h.special].concat(h.extra || [], h.alt || [], h.altUlt || [], ['slash_wave', 'nope'])) {
        S.step('hasSkill', sid); S.step('setSkill', 0, sid); S.step('runningSkill', 0); S.step('activeSkillId');
        S.step('setUlt', hero, sid); S.step('ultOf', hero);
      }
      S.step('setUlt', hero, h.ult); S.step('ultOf', hero); S.step('skillChoices', 0);
    }
    S.step('setUlt', hero, (h => (h.altUlt || [])[0] || h.ult)(D.heroes[hero]));
    S.step('setHeroLevel', hero, 3); S.step('ultOf', hero);
  }
  S.step('setUlt', 'lizard', 'lizard_rain'); S.step('setSkill', 0, null); S.step('runningSkill', 0);
  S.mut((p) => { p.ownedSkills.push('slash_wave', 'w_whirl'); });
  for (const sid of ['slash_wave', 'hunter_mark', 'w_whirl']) { S.step('hasSkill', sid); S.step('skillIssue', sid, 0); S.step('skillIssue', sid, 1); }
  // ранги навыков
  S.mut((p) => { p.settings.devMoney = false; p.coins = 150; });
  for (const sid of ['hunter_mark', 'slash_wave', 'fox_decoy']) {
    const br = sid === 'hunter_mark' ? 'a' : sid === 'slash_wave' ? 'b' : null;
    for (let i = 0; i < 6; i++) {
      S.step('skillRank', sid); S.step('skillPower', sid); S.step('skillUpgradeCost', sid);
      S.step('upgradeSkill', sid, null);
      S.step('addItem', 'skill_token', 2);
      S.step('upgradeSkill', sid, br);
      S.set('coins', S.p.coins + 2500);
      S.step('upgradeSkill', sid, br);
      for (const m of Object.keys(D.materials)) S.step('addItem', m, 3);
      S.step('upgradeSkill', sid, br || (i > 2 ? 'a' : null));
      if (i === 2) { S.step('markCleared', D.levelOrder[i], 50); for (let k = 0; k < 6; k++) S.step('markCleared', D.levelOrder[k], 50); }
    }
  }
  S.step('save'); S.step('load');
});

// ---------- 6. Таланты, броня и шлем, опыт ----------
scenario('таланты, шлем, опыт', { seed: 71, full: true }, (S) => {
  const D = S.D;
  S.step('load');
  S.mut((p) => { p.settings.devMoney = false; p.coins = 450; p.ownedHeroes.push('fox', 'golem'); p.heroProg.fox = { level: 1, xp: 0 }; p.heroProg.golem = { level: 9, xp: 3 }; });
  const tal = D.sys.talents.map((t) => t.id);
  S.step('talentPoints', 'hunter'); S.step('learnTalent', 'hunter', tal[0]); S.step('learnTalent', 'hunter', 'nope'); S.step('learnTalent', 'siren', tal[0]); S.step('talentFx', 'hunter'); S.step('talentFx', 'nobody'); S.step('talentPoints', 'nobody');
  for (const xp of [10, 140, 0.4, 0.5, 2500, 99999, 1e7, 5]) { S.step('addXP', xp, null); S.step('heroLevel', null); S.step('heroXp', null); S.step('talentPoints', 'hunter'); }
  S.step('addXP', 500, 'fox'); S.step('addXP', 500, 'nobody'); S.step('heroLevel', 'nobody'); S.step('heroXp', 'nobody'); S.step('heroLevel', 'fox'); S.step('heroXp', 'fox');
  for (let r = 0; r < 4; r++) for (const t of tal) { S.step('learnTalent', 'hunter', t); S.step('learnTalent', 'golem', t); S.step('learnTalent', 'fox', t); }
  for (const h of ['hunter', 'golem', 'fox']) { S.step('talentPoints', h); S.step('talentFx', h); S.step('heroStats', h, false, null); S.step('heroStats', h, true, 12); }
  S.step('resetTalents', 'golem'); S.step('resetTalents', 'golem'); S.step('resetTalents', 'golem'); S.step('talentPoints', 'golem'); S.step('resetTalents', 'siren');
  S.mut((p) => { p.coins = 1000; });
  S.step('resetTalents', 'newbie'); S.step('talentFx', 'golem'); S.step('learnTalent', 'golem', tal[tal.length - 1]);
  // броня и шлем
  const helms = Object.keys(D.armor).filter((a) => D.armor[a].slot === 'head'), bodies = Object.keys(D.armor).filter((a) => !D.armor[a].slot);
  S.step('armorDef'); S.step('helmetDef');
  for (const id of [helms[0], helms[helms.length - 1], bodies[2], bodies[bodies.length - 1]]) {
    const u = S.step('addInstance', id);
    S.step('wear', u); S.step('armorDef'); S.step('helmetDef'); S.step('equipped', u); S.step('heroStats', 'hunter', false, null); S.step('heroStats', 'golem', true, null);
    S.step('sellInstance', u);
  }
  S.step('wear', S.p.sets[0].weapon); S.step('wear', 'nope');
  S.mut((p) => { p.equip.helmet = null; }); S.step('helmetDef'); S.step('heroStats', 'hunter', false, null);
  S.step('save'); S.step('load');
});

// ---------- 7. Питомцы, скины, награды, покупки zCoin, сундук ----------
scenario('питомцы, скины, награды, покупки, сундук', { seed: 81 }, (S) => {
  const D = S.D;
  S.step('load');
  S.mut((p) => { p.settings.devMoney = false; p.coins = 1000; p.zcoin = 450; });
  for (const id of Object.keys(D.sys.pets)) { S.step('petLevel', id); S.step('petPower', id); S.step('petUpgradeCost', id); S.step('buyPet', id); S.step('buyPet', id); }
  S.mut((p) => { p.coins = 100000; p.zcoin = 100000; });
  for (const id of Object.keys(D.sys.pets)) S.step('buyPet', id);
  S.step('grantPet', 'grove'); S.step('grantPet', 'grove');
  for (let i = 0; i < 6; i++) { S.step('petUpgradeCost', 'spark'); S.step('upgradePet', 'spark'); S.step('addItem', 'pet_food', 9); S.step('upgradePet', 'spark'); S.step('petPower', 'spark'); }
  S.mut((p) => { p.coins = 10; }); S.step('addItem', 'pet_food', 50); S.step('upgradePet', 'grove');
  S.mut((p) => { p.coins = 600; p.zcoin = 350; });
  for (const id of Object.keys(D.sys.skins)) { S.step('buySkin', id); S.step('buySkin', id); }
  S.mut((p) => { p.skins.hero.hunter = p.skins.owned[0]; p.skins.hero.fox = 'nope'; });
  for (const h of ['hunter', 'fox', 'golem']) S.step('heroSkinFilter', h);
  for (const q of Object.keys(D.sys.quests)) S.step('grantReward', D.sys.quests[q].reward);
  S.step('grantReward', { coins: 5, feed: 1, potion: 2, token: 3, mat: 4, pet: 'owl' }); S.step('grantReward', {});
  for (const o of [{ sku: 'zcoin_100', orderId: 'A1' }, { sku: 'zcoin_100', orderId: 'A1' }, { sku: 'zcoin_7000', orderId: 'A2' }, { sku: 'bad', orderId: 'A3' }, { sku: 'zcoin_550', orderId: 'A4' }]) S.step('applyPurchase', o);
  // сундук: гарант редкого на 10-м и высшего на 80-м открытии; свой ГСЧ и общий Math.random
  S.mut((p) => { p.coins = 150; });
  S.step('chestPool'); S.step('openChest', 'wood', 1); S.mut((p) => { p.coins = 300; }); S.step('openChest', 'wood', 2);
  for (const z of Object.keys(D.sys.zsets).filter((k) => k[0] !== '_')) { S.step('zsetPrice', z); S.step('buyZset', z); }
  S.mut((p) => { p.zcoin = 3000; p.skins.owned.push('gold'); });
  for (const z of Object.keys(D.sys.zsets).filter((k) => k[0] !== '_')) { S.step('zsetPrice', z); S.step('buyZset', z); S.step('zsetPrice', z); }
  S.mut((p) => { p.coins = 9e6; for (let i = 0; i < 9; i++) p.cleared[D.levelOrder[i]] = { count: 1, best: 9 }; });
  for (let i = 0; i < 95; i++) {
    const ct = ['wood', 'silver', 'gold', 'style', 'beast', 'star'][i % 6];
    if (i < 6) { S.step('chestPrice', ct); S.step('chestDrops', ct); }
    S.step('openChest', ct, i % 5 === 0 ? null : 1000 + i);
    if (i > 88) S.step('chestDrops', ct);
    if (S.p.items.length >= 38) S.step('keepEquipped');
  }
  S.mut((p) => { p.chestPity.silver = { rare: 3, epic: 49 }; }); S.step('chestDrops', 'silver'); S.step('openChest', 'silver', 31);
  S.mut((p) => { p.chestPity.beast = { rare: 7, epic: 3 }; }); S.step('chestDrops', 'beast'); S.step('openChest', 'beast', 32);
  S.step('save'); S.step('load');
});

// ---------- 8. Сад ----------
scenario('сад: посадка, полив, урожай всех семян', { seed: 91 }, (S) => {
  const D = S.D, seeds = Object.keys(D.seeds);
  S.step('load');
  S.mut((p) => { p.settings.devMoney = false; p.coins = 500; });
  let now = NOW0;
  S.step('gardenOf');
  for (let i = 0; i < 9; i++) S.step('plotState', i, now);
  S.step('plant', 0, seeds[0], now); S.step('plant', 5, seeds[0], now); S.step('plant', 7, seeds[0], now);
  for (const s of seeds) S.step('addItem', s, 100);
  S.step('plant', 0, 'nope', now); S.step('plant', 0, 'potion_s', now);
  S.step('plant', 0, seeds[0], now); S.step('plant', 0, seeds[1], now); S.step('plant', 1, seeds[1], now + 0.5); S.step('plant', 2, seeds[5], now);
  for (const dt of [0, 60000, 5 * 60000 + 0.75, 14.99 * 60000, 15 * 60000]) for (let i = 0; i < 4; i++) S.step('plotState', i, now + dt);
  S.step('water', 0, now + 60000); S.step('water', 0, now + 120000); S.step('water', 3, now); S.step('water', 4, now); S.step('water', 1, now + 30 * 60000);
  S.step('plotState', 0, now + 9 * 60000); S.step('plotState', 0, now + 11 * 60000);
  S.step('harvest', 0, now + 5 * 60000, 3); S.step('harvest', 4, now, 3); S.step('harvest', 8, now, 3);
  S.step('unlockPlot'); S.step('unlockPlot'); S.mut((p) => { p.coins = 5000; }); S.step('unlockPlot'); S.step('unlockPlot'); S.step('unlockPlot'); S.step('unlockPlot'); S.step('gardenOf');
  for (let i = 0; i < 12; i++) S.step('rndSeed', i % 4 === 3 ? null : 500 + i);
  // каждое семя на каждом этаже: свой ГСЧ и общий Math.random
  for (let floor = 1; floor <= 5; floor++) {
    S.mut((p) => { for (let k = 0; k < (floor - 1) * 5; k++) p.cleared[D.levelOrder[k]] = { count: 1, best: 1 }; p.items = p.items.slice(0, 2); });
    for (let r = 0; r < 14; r++) {
      for (let i = 0; i < 6; i++) S.step('plant', i, seeds[i], now);
      if (r % 2) S.step('water', r % 6, now + 1000 * r);
      now += 3 * 3600000;
      for (let i = 0; i < 6; i++) S.step('harvest', i, now, r % 5 === 4 ? null : floor * 1000 + r * 10 + i);
      now += 1000;
    }
  }
  // склад полон: оружие и броня из таинственного семени не помещаются
  S.mut((p) => { p.cleared = {}; });
  while (S.p.items.length < 40) S.step('addInstance', 'a_cloak');
  for (let r = 0; r < 12; r++) { S.step('plant', 5, 'seed_mystic', now); now += 2 * 3600000; S.step('harvest', 5, now, 40 + r); }
  S.mut((p) => { p.garden.plots[2] = { seed: 'seed_gone', at: now, watered: false }; });
  S.step('plotState', 2, now); S.step('harvest', 2, now + 1e9, 1); S.step('plant', 2, seeds[0], now);
  S.step('save'); S.step('load');
});

// ---------- 9. Маунты и праздники ----------
for (const tz of [0, 5, -8]) {
  scenario('праздники и маунты, местное время UTC' + (tz >= 0 ? '+' : '') + tz, { seed: 101 + tz, tz }, (S) => {
    const D = S.D;
    S.step('load');
    S.mut((p) => { p.settings.devMoney = false; p.coins = 3000; p.zcoin = 280; });
    // границы праздников: за день, в первый и последний день, на следующий; переход зимнего через Новый год
    for (const y of [2026, 2027]) for (const id in D.sys.seasons) {
      const s = D.sys.seasons[id];
      for (const [m, d] of [s.from, s.to]) for (const dd of [-1, 0, 1]) for (const h of [0, 3, 12, 19, 23]) {
        const t = utc(y, m, d, h) + dd * DAY + 59 * 60000;
        S.step('seasonNow', t); S.step('seasonNowNoProfile', t);
      }
    }
    for (const [m, d] of [[1, 1], [12, 31], [2, 28], [5, 5], [8, 15], [1, 20], [1, 21]]) S.step('seasonNow', utc(2027, m, d, 22));
    // тестовый праздник
    for (const dev of ['off', 'summer', 'winter', '', 'nope']) { S.set('settings.devSeason', dev); S.step('seasonNow', utc(2026, 5, 5)); S.step('seasonNow', utc(2026, 12, 20)); S.step('seasonNow', utc(2027, 1, 3)); S.step('festSync', utc(2027, 1, 3)); }
    S.del('settings.devSeason');
    // маунты
    for (const id of Object.keys(D.sys.mounts).concat(['nope'])) { S.step('buyMount', id); S.step('buyMount', id); S.step('setMount', id); }
    S.step('setMount', null); S.step('setMount', ''); S.step('setMount', 'boar');
    // жетоны: часы идут через осенний праздник, межсезонье и зимний праздник
    S.clock(utc(2026, 10, 19, 12)); S.step('festAdd', 5); S.step('festSync', null); S.step('festBuy', 2);
    S.clock(utc(2026, 10, 21, 12)); S.step('festSync', null); S.step('festAdd', 25); S.step('festAdd', 30);
    for (let i = -1; i < 8; i++) S.step('festBuy', i);
    S.step('festAdd', 1000);
    for (let i = 0; i < 6; i++) { S.step('festBuy', i); S.step('festBuy', i); }
    S.step('setMount', 'pumpkin'); S.step('buyMount', 'pumpkin'); S.step('buySkin', 'fest_autumn'); S.step('buySkin', 'fest_winter');
    while (S.p.items.length < 40) S.step('addInstance', 'a_cloak');
    S.step('festBuy', 3); S.step('festBuy', 4);
    S.clock(utc(2026, 12, 5, 12)); S.step('festSync', null); S.step('festAdd', 7); S.step('festBuy', 5);
    S.clock(utc(2026, 12, 31, 20)); S.step('festAdd', 400); S.step('festBuy', 0); S.step('festBuy', 1); S.step('festBuy', 5);
    S.clock(utc(2027, 1, 1, 2)); S.step('festSync', null); S.step('festAdd', 3);
    S.clock(utc(2027, 3, 25, 2)); S.step('festAdd', 3); S.step('festSync', utc(2027, 7, 1)); S.step('festAdd', 2);
    S.mut((p) => { delete p.fest; }); S.step('festSync', null);
    S.step('netName'); S.step('netName'); S.mut((p) => { p.netName = ''; }); S.step('netName');
    S.step('save'); S.step('load');
  });
}

// ---------- 10. Забег: запас на входе, победа, поражение ----------
scenario('забег: startRun / endRun, временные находки', { seed: 111, full: true }, (S) => {
  const D = S.D;
  for (const dev of [false, true]) {
    S.step('fresh');
    S.mut((p) => { p.settings.devMoney = dev; p.coins = 700; p.shards = 4; p.stacks.pollen = 3; });
    S.step('applyDev');
    const helm = S.step('addInstance', 'h_leather_cap'), arm = S.step('addInstance', 'a_leather'), w2 = S.step('addWeaponDrop', 'w_fey_fan', { arch: 'b', extras: [] }, false, false);
    S.step('setWeapon', 1, w2); S.step('wear', helm);
    const set0 = S.p.sets[0].weapon;
    // поражение
    S.step('startRun');
    const t1 = S.step('addWeaponDrop', 'w_novice_sword', { arch: 'b', extras: [] }, true, false), t2 = S.step('addWeaponDrop', 'w_wood_axe', null, true, true);
    S.step('setWeapon', 0, t1); S.step('setActiveSet', 1); S.step('wear', arm); S.mut((p) => { p.equip.helmet = null; });
    S.step('addItem', 'potion_s', 5); S.step('addItem', 'thorn', 2); S.step('take', 'pollen', 2);
    S.mut((p) => { p.coins += 900; p.shards += 3; });
    S.step('tempWeapons'); S.step('sellInstance', t1); S.step('sellInstance', t2); S.step('equipped', t1); S.step('weaponStats', null);
    S.step('endRun', false);
    S.step('tempWeapons'); S.step('itemByUid', t1); S.step('weaponStats', null); S.step('armorDef'); S.step('helmetDef');
    // победа: оружие в руках остаётся, брошенная находка пропадает
    S.step('startRun');
    const t3 = S.step('addWeaponDrop', 'w_novice_sword', { arch: 'c', extras: [{ k: 'crit', v: 5 }] }, true, false), t4 = S.step('addWeaponDrop', 'w_wood_axe', null, true, false);
    const t5 = S.step('addInstance', 'h_iron_helm'); S.mut((p) => { p.items.find((i) => i.uid === t5).temp = true; p.coins -= 50; });
    S.step('setWeapon', 1, t3); S.step('wear', t5); S.step('addItem', 'potion_s', 2);
    S.step('endRun', true);
    S.step('itemByUid', t3); S.step('itemByUid', t4); S.step('itemByUid', t5); S.step('tempWeapons'); S.step('weaponStats', t3);
    // без запаса; запас прежнего вида; оружие комплекта продано во время забега
    S.step('endRun', false); S.step('endRun', true);
    S.step('startRun'); S.mut((p) => { p.runBackup = { sets: p.runBackup.sets, activeSet: 1 }; p.coins += 77; p.stacks.thorn = 50; });
    S.step('addWeaponDrop', 'w_wood_axe', null, true, false); S.step('endRun', false);
    S.step('startRun'); const t6 = S.step('addWeaponDrop', 'w_wood_axe', null, true, false);
    S.step('setWeapon', 0, t6); S.step('setWeapon', 1, t6); S.step('sellInstance', set0); S.step('sellInstance', t3);
    S.step('endRun', false);
    S.step('weaponStats', null); S.step('skillChoices', 0); S.step('skillChoices', 1);
    // игра закрыта в забеге: загрузка действует как поражение
    S.step('startRun'); S.step('addWeaponDrop', 'w_wood_axe', null, true, false); S.step('addItem', 'potion_l', 3); S.mut((p) => { p.coins += 10; });
    S.step('save'); S.step('load'); S.step('save');
  }
});

// ---------- 11. Достижения ----------
scenario('достижения', { seed: 121, full: true }, (S) => {
  const D = S.D, A = D.sys.achievements;
  S.step('load');
  S.mut((p) => { p.settings.devMoney = false; p.coins = 0; p.zcoin = 0; });
  S.step('checkAchievements');
  for (let round = 0; round < 6; round++) {
    S.mut((p) => {
      for (const a of A) if (a.kind === 'stat') p.stats[a.key] = (p.stats[a.key] || 0) + Math.ceil(a.need / 3);
      for (let k = 0; k < (round + 1) * 5 && k < D.levelOrder.length; k++) p.cleared[D.levelOrder[k]] = { count: 1, best: 1 };
      Object.keys(D.bosses).slice(0, round * 6).forEach((b) => { p.bestiary[b] = 1; });
      p.abyss.bestDepth = round * 9;
      Object.keys(D.weapons).slice(0, round * 25).forEach((w) => { p.codex[w] = 1; });
      Object.keys(D.armor).slice(0, round * 10).forEach((w) => { p.codex[w] = 1; });
      p.items[0].plus = round; p.ownedHeroes = D.heroOrder.slice(0, 1 + round * 2);
    });
    S.clock(NOW0 + round * 1234567);
    for (let i = 0; i < A.length; i++) S.step('achieveValue', i);
    S.step('checkAchievements'); S.step('checkAchievements');
  }
  S.step('save'); S.step('load');
});

// ---------- 12. Случайные последовательности ----------
function fuzz(n, nSteps) {
  const g = mulberry(n * 7919 + 13);   // ГСЧ сценария — отдельный от Math.random игры
  const ri = (k) => Math.floor(g() * k), pick = (a) => a[ri(a.length)], chance = (x) => g() < x;
  scenario('случайная последовательность ' + n, { seed: 1000 + n, now: NOW0 + n * 37 * DAY + ri(DAY), tz: [0, 5, -8, 3][n % 4] }, (S) => {
    const D = S.D, P = S.P, st = S.step;
    const ids = {
      weapons: Object.keys(D.weapons), armor: Object.keys(D.armor), mats: Object.keys(D.materials), cons: Object.keys(D.consumables), seeds: Object.keys(D.seeds), pickups: Object.keys(D.pickups),
      heroes: D.heroOrder, skills: Object.keys(D.skills), pets: Object.keys(D.sys.pets), skins: Object.keys(D.sys.skins), mounts: Object.keys(D.sys.mounts),
      talents: D.sys.talents.map((t) => t.id), seasons: Object.keys(D.sys.seasons), bosses: Object.keys(D.bosses),
    };
    const anyItem = () => (chance(0.03) ? 'nope' : pick(pick([ids.weapons, ids.armor, ids.mats, ids.mats, ids.cons, ids.seeds, ids.pickups])));
    const stackId = () => { const k = Object.keys(S.p.stacks); return k.length && chance(0.8) ? pick(k) : pick(ids.mats); };
    const weaponInsts = () => S.p.items.filter((i) => D.weapons[i.id]);
    const anyUid = () => (S.p.items.length && chance(0.93) ? pick(S.p.items).uid : 'nope');
    const weaponUid = () => { const w = weaponInsts(); return w.length ? pick(w).uid : null; };
    const hero = () => pick(ids.heroes), owned = () => pick(S.p.ownedHeroes);
    const seed = () => (chance(0.3) ? null : 1 + ri(1e6));
    const now = () => S.now + ri(5000);
    const T = [];
    const add = (w, f) => T.push([w, f]);
    add(6, () => st('addItem', anyItem(), chance(0.3) ? null : 1 + ri(6)));
    add(5, () => { const id = pick(ids.weapons); const roll = chance(0.85) ? st('rollWeapon', id, 1 + ri(1e6)) : null; st('addWeaponDrop', id, roll, chance(0.4), chance(0.15)); });
    add(2, () => { if (S.p.items.length < 45) st('addInstance', pick(chance(0.5) ? ids.armor : ids.weapons)); });
    add(4, () => { const l = st(chance(0.6) ? 'shopList' : 'consumableList'); const it = pick(l); st('buy', it[0], it[1]); });
    add(3, () => st('sellInstance', anyUid()));
    add(3, () => st('sellStack', stackId(), 1 + ri(3)));
    add(3, () => { const i = ri(D.recipes.length); st('recipeAvailable', i); st('canCraft', i); st('craft', i); });
    add(3, () => st('upgrade', anyUid()));
    add(1, () => { if (S.p.items.length) st('upgradeCost', pick(S.p.items).uid); });
    add(3, () => st('reroll', anyUid(), ri(5) - 1));
    add(1, () => { const u = weaponUid(); if (u) { st('rerollCost', u); st('dismantleGain', u); st('archOf', u); st('weaponStats', u); } });
    add(2, () => st('dismantle', anyUid()));
    add(4, () => st('setWeapon', ri(2), chance(0.05) ? null : weaponUid()));
    add(3, () => st('setSkill', ri(2), chance(0.1) ? null : pick(ids.skills)));
    add(3, () => st('setActiveSet', ri(2)));
    add(3, () => st('wear', anyUid()));
    add(2, () => { const sl = ri(2); st('skillIssue', chance(0.05) ? 'nope' : pick(ids.skills), sl); st('hasSkill', pick(ids.skills)); st('runningSkill', sl); st('activeSkillId'); st('skillChoices', chance(0.5) ? null : sl); });
    add(2, () => { const w = P.itemByUid(S.p, S.p.equip.weapon); if (w && D.weapons[w.id]) st('weaponStats', null); st('armorDef'); st('helmetDef'); });
    add(2, () => st('heroStats', chance(0.2) ? null : hero(), chance(0.3), chance(0.3) ? 1 + ri(30) : null));
    add(3, () => { const h = chance(0.3) ? null : hero(); st('addXP', chance(0.2) ? g() * 300 : ri(6000), h); st('heroLevel', h); st('heroXp', h); });
    add(2, () => st('setHeroLevel', owned(), 1 + ri(40)));
    add(3, () => st('buyHero', chance(0.05) ? 'nobody' : hero()));
    add(3, () => { const id = hero(), h = D.heroes[id]; const sid = pick([h.ult].concat(h.altUlt || [], h.alt || [], [pick(ids.skills)])); st('altOpen', id, sid); st('setUlt', id, sid); st('ultOf', id); });
    add(2, () => st('startRun'));
    add(2, () => { const ok = chance(0.5); if (ok || S.p.items.some((i) => !i.temp && D.weapons[i.id])) st('endRun', ok); st('tempWeapons'); });
    add(3, () => { const next = D.levelOrder.find((l) => !P.isCleared(S.p, l)); st('markCleared', chance(0.7) && next ? next : pick(D.levelOrder), chance(0.5) ? ri(300) : g() * 300); });
    add(2, () => { const l = pick(D.levelOrder); st('isCleared', l); st('isUnlocked', l); st('maxFloorUnlocked'); st('tierOpen', l); st('raiseTier', l, 1 + ri(5)); st('hardenedOpen'); if (chance(0.2)) st('unlockedLevels'); });
    add(1, () => { const id = anyItem(); st('itemDef', id); st('itemKind', id); st('coinPrice', id); st('sellPrice', id, chance(0.5) ? null : ri(6)); st('codexHas', id); st('count', id); st('isBaseLine', pick(ids.weapons)); });
    add(1, () => { const u = anyUid(); st('itemByUid', u); st('equipped', u); st('take', stackId(), 1 + ri(3)); });
    add(3, () => { const s = pick(ids.skills); st('skillRank', s); st('skillPower', s); st('skillUpgradeCost', s); st('upgradeSkill', s, pick([null, 'a', 'b'])); });
    add(4, () => { if (chance(0.2)) st('chestPool'); const ct = pick(['wood', 'silver', 'gold', 'style', 'beast', 'star']); st('chestPrice', ct); st('openChest', ct, seed()); if (chance(0.2)) { const z = pick(['travel', 'cats', 'wheels', 'sky', 'royal']); st('zsetPrice', z); st('buyZset', z); } });
    add(2, () => { const id = pick(ids.pets); st('petLevel', id); st('petPower', id); st('petUpgradeCost', id); st('buyPet', id); });
    add(1, () => st('grantPet', pick(ids.pets)));
    add(2, () => { const k = Object.keys(S.p.pets); if (k.length) st('upgradePet', pick(k)); });
    add(2, () => { st('buySkin', pick(ids.skins)); st('heroSkinFilter', hero()); });
    add(2, () => { const r = {}; if (chance(0.6)) r.coins = 1 + ri(300); if (chance(0.3)) r.feed = 1 + ri(3); if (chance(0.3)) r.potion = 1 + ri(2); if (chance(0.3)) r.token = 1; if (chance(0.4)) r.mat = 1 + ri(4); if (chance(0.15)) r.pet = pick(ids.pets); st('grantReward', r); });
    add(2, () => st('applyPurchase', { sku: chance(0.1) ? 'bad' : pick(D.sys.zcoinPacks).sku, orderId: 'O' + ri(8) }));
    add(2, () => { st('achieveValue', ri(D.sys.achievements.length)); st('checkAchievements'); });
    add(4, () => { const h = chance(0.8) ? owned() : hero(); st('talentPoints', h); st('learnTalent', h, chance(0.05) ? 'nope' : pick(ids.talents)); if (chance(0.3)) st('talentFx', h); });
    add(1, () => st('resetTalents', owned()));
    add(1, () => { st('gardenOf'); st('plotState', ri(8), now()); });
    add(4, () => st('plant', ri(7), chance(0.05) ? 'nope' : pick(ids.seeds), now()));
    add(2, () => st('water', ri(6), now()));
    add(1, () => st('unlockPlot'));
    add(4, () => st('harvest', ri(7), now(), seed()));
    add(1, () => st('rndSeed', seed()));
    add(3, () => { const id = chance(0.05) ? 'nope' : pick(ids.mounts); st('buyMount', id); st('setMount', chance(0.1) ? null : chance(0.5) ? id : pick(ids.mounts)); });
    add(2, () => { st('seasonNow', chance(0.5) ? null : S.now + ri(400) * DAY); st('festSync', chance(0.7) ? null : S.now + ri(400) * DAY); });
    add(3, () => st('festAdd', 1 + ri(250)));
    add(4, () => st('festBuy', ri(8) - 1));
    add(1, () => st('netName'));
    add(1, () => { st('companionWeapon', hero(), 1 + ri(5)); st('partyList'); });
    add(4, () => S.clock(S.now + (chance(0.6) ? ri(180) * 60000 + ri(60000) : ri(45) * DAY)));
    add(1, () => { st('save'); st('load'); });
    add(1, () => st('applyDev'));
    add(5, () => {
      const p = S.p;
      switch (ri(12)) {
        case 0: S.set('coins', pick([0, 30, 500, 5000, 80000]) + ri(50), 'zcoin', pick([0, 90, 600, 9000]) + ri(20), 'shards', ri(9)); break;
        case 1: if (chance(0.5)) S.set('settings.devMoney', !p.settings.devMoney); else S.set('settings.devUnlock', !p.settings.devUnlock); break;
        case 2: { const v = pick([undefined, '', 'off'].concat(ids.seasons)); if (v === undefined) S.del('settings.devSeason'); else S.set('settings.devSeason', v); break; }
        case 3: S.set('activeHero', pick(p.ownedHeroes)); break;
        case 4: { const party = p.ownedHeroes.filter(() => chance(0.6)); if (chance(0.2)) party.push('nobody'); S.set('party', party); break; }
        case 5: S.set(['bestiary', pick(ids.bosses)], 1, 'abyss.bestDepth', ri(40)); break;
        case 6: if (p.skins.owned.length) S.set(['skins', 'hero', pick(p.ownedHeroes)], pick(p.skins.owned)); break;
        case 7: { const sk = pick(ids.skills); if (!p.ownedSkills.includes(sk)) S.set('ownedSkills', p.ownedSkills.concat([sk])); break; }
        case 8: { const k = pick(['kills', 'runs', 'deaths', 'playTime', 'runsWon', 'props', 'rides', 'luck']); S.set(['stats', k], (p.stats[k] || 0) + ri(400)); break; }
        case 9: if (chance(0.5)) S.set('settings.aimMode', pick(['auto', 'manual'])); else S.set('settings.caps', chance(0.5)); break;
        case 10: { const k = ri(D.levelOrder.length + 1), kv = []; for (let i = 0; i < k; i++) if (!p.cleared[D.levelOrder[i]]) kv.push(['cleared', D.levelOrder[i]], { count: 1, best: 60 + i }); if (kv.length) S.set(...kv); break; }
        case 11: { const kv = []; for (const h of p.ownedHeroes) if (chance(0.5)) kv.push(['heroProg', h], { level: 1 + ri(35), xp: ri(100) }); if (kv.length) S.set(...kv); break; }
      }
    });
    let total = 0;
    for (const t of T) total += t[0];
    st('load');
    if (chance(0.7)) S.set('settings.devMoney', false, 'coins', ri(30000), 'zcoin', ri(4000));
    for (let k = 0; k < nSteps; k++) {
      let r = g() * total;
      for (const t of T) { r -= t[0]; if (r <= 0) { t[1](); break; } }
    }
    st('save'); st('load'); st('save');
  });
}
for (let n = 1; n <= 40; n++) fuzz(n, 260);

process.env.TZ = 'UTC';
const file = path.join(__dirname, 'parity_profile.json');
fs.writeFileSync(file, JSON.stringify(out));
console.log('parity_profile.json:', Math.round(fs.statSync(file).size / 1024), 'KB, сценариев', out.scenarios.length, ', шагов', totalSteps);
