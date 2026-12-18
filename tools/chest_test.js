// Сундуки: показанные шансы совпадают с выпадением, гарант, повторы скинов/питомцев/маунтов, цены, сундуки за zCoin без случайности.
// Запуск: node tools/chest_test.js
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const ctx = { window: {}, console, Math, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile']) load('src/core/' + f + '.js');
const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA), P = SA.Profile;
SA.DATA = D; P.init(D);
let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra !== undefined ? ' — ' + extra : '')); if (!ok) fails++; };
let seed = 12345;
const rnd = () => { seed = (seed + 0x6D2B79F5) | 0; let t = Math.imul(seed ^ (seed >>> 15), 1 | seed); t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t; return ((t ^ (t >>> 14)) >>> 0) / 4294967296; };
const at = (f) => { const p = P.fresh(); for (const l of D.levelOrder) { if (D.levels[l].floor >= f) break; p.cleared[l] = { count: 1, best: 1 }; } p.coins = 1e9; p.zcoin = 1e6; return p; };
const key = (d) => d.kind + ':' + d.id;
const own = (p) => {
  for (const c of P.chestIds()) for (const d of D.sys.chests[c].drops) for (const id of d.ids || []) {
    if (d.kind === 'skin' && !p.skins.owned.includes(id)) p.skins.owned.push(id);
    if (d.kind === 'pet') P.grantPet(p, id);
    if (d.kind === 'mount' && !p.mounts.owned.includes(id)) p.mounts.owned.push(id);
  }
};

const CH = P.chestIds(), RAR = ['common', 'uncommon', 'rare', 'epic'];
check('сундуков за монеты 6, за zCoin 5', CH.length === 6 && P.zsetIds().length === 5);
check('случайные сундуки — только за монеты', CH.every((c) => D.sys.chests[c].currency === 'coins'));
let bad = [];
for (const c of CH) for (let f = 1; f <= 5; f++) {
  const dr = P.chestDrops(at(f), c), sum = dr.list.reduce((s, d) => s + d.chance, 0);
  if (Math.abs(sum - 1) > 1e-9 || dr.list.some((d) => !(d.chance > 0) || !RAR.includes(d.rarity) || P.rewardName(d.kind, d.id) === d.id)) bad.push(c + ' этаж ' + f);
}
check('шансы каждого сундука на каждом этаже дают 100%, у каждой награды есть имя', !bad.length, bad.join());

// показанное = выпавшее
for (const c of CH) {
  const N = 60000, p = at(3), want = {}, got = {};
  for (const d of P.chestDrops(p, c).list) want[key(d)] = d.chance;
  const base = JSON.stringify({ skins: p.skins, pets: p.pets, mounts: p.mounts, items: p.items, stacks: p.stacks, activePet: p.activePet });
  for (let i = 0; i < N; i++) {
    Object.assign(p, JSON.parse(base)); p.chestPity = {}; p.coins = 1e9;
    const r = P.openChest(p, c, rnd); got[key(r)] = (got[key(r)] || 0) + 1;
  }
  let chi = 0, worst = 0;
  for (const k in want) { const e = want[k] * N, o = got[k] || 0; chi += (o - e) * (o - e) / e; worst = Math.max(worst, Math.abs(o - e) / Math.sqrt(e)); }
  const df = Object.keys(want).length - 1, lim = df + 4 * Math.sqrt(2 * df) + 6;
  check('шансы ' + c + ': ' + N + ' открытий сходятся с показанными', Object.keys(got).every((k) => want[k]) && chi < lim && worst < 5, 'χ² ' + chi.toFixed(1) + ' при пределе ' + lim.toFixed(1));
}
// гарант
for (const c of CH) {
  const def = D.sys.chests[c], p = at(5); let dryR = 0, dryE = 0, maxR = 0, maxE = 0, forcedOk = true;
  for (let i = 0; i < 1500; i++) {
    p.items = P.fresh().items; p.stacks = {}; p.coins = 1e9; p.skins = { owned: [], hero: {} }; p.pets = {}; p.mounts = { owned: [], active: null };
    const dr = P.chestDrops(p, c), r = P.openChest(p, c, rnd);
    if (dr.forced === 'epic' && r.rarity !== 'epic') forcedOk = false;
    if (dr.forced === 'rare' && !['rare', 'epic'].includes(r.rarity)) forcedOk = false;
    dryR = ['rare', 'epic'].includes(r.rarity) ? 0 : dryR + 1; dryE = r.rarity === 'epic' ? 0 : dryE + 1;
    maxR = Math.max(maxR, dryR); maxE = Math.max(maxE, dryE);
  }
  check('гарант ' + c, forcedOk && (!def.pityRare || maxR < def.pityRare) && (!def.pityEpic || maxE < def.pityEpic), 'без редкого подряд ' + maxR + ', без высшего ' + maxE);
}
// повторов нет; когда собрано всё, сундук продолжает работать
for (const c of CH) {
  const p = at(5), seen = {}; let dup = '';
  for (let i = 0; i < 400 && !dup; i++) {
    p.items = P.fresh().items; p.coins = 1e9;
    const r = P.openChest(p, c, rnd);
    if (r.err) dup = r.err; else if (P.isUnique(r.kind)) { if (seen[key(r)]) dup = key(r); seen[key(r)] = 1; }
  }
  check('нет повторов скинов, питомцев и маунтов: ' + c, !dup, dup || Object.keys(seen).length + ' получено');
  const q = at(5); own(q); const dr = P.chestDrops(q, c);
  check('всё собрано — сундук ' + c + ' открывается', dr.list.length > 0 && !dr.list.some((d) => P.isUnique(d.kind)) && !P.openChest(q, c, rnd).err);
}
// экономика: сундук нельзя открывать ради перепродажи
bad = [];
for (const c of CH) for (let f = 1; f <= 5; f++) {
  const p = at(f), pr = P.chestPrice(p, c); own(p);
  const ev = P.chestDrops(p, c).list.reduce((s, d) => s + d.chance * d.n * P.sellPrice(d.id), 0);
  if (ev > pr * 0.8) bad.push(c + ' этаж ' + f + ': ' + Math.round(ev) + ' из ' + pr);
}
check('перепродажа содержимого всегда дешевле сундука', !bad.length, bad.join('; '));
{ const p = at(1), n = P.chestPrice(p, 'wood') - 1; p.coins = n; check('не хватает монет — ничего не списано', !!P.openChest(p, 'wood', rnd).err && p.coins === n && p.zcoin === 1e6 && !p.chestOpened); }
{ const p = at(1); while (p.items.length < P.INV_CAP) P.addInstance(p, 'w_novice_sword'); const c0 = p.coins; check('полный склад: вещевой сундук закрыт, сундук стилиста открывается', !!P.openChest(p, 'gold', rnd).err && p.coins === c0 && !P.openChest(p, 'style', rnd).err); }
{ const p = at(3); P.openChest(p, 'beast', rnd); check('история называет награду', !!P.historyName(p.chestHistory[0]) && P.historyName({ id: 'skin:dawn' }) === D.sys.skins.dawn.name); }
// zCoin
for (const id of P.zsetIds()) {
  const p = at(3), s = D.sys.zsets[id], price = P.zsetPrice(p, id), full = s.parts.reduce((v, x) => v + x.v, 0), z = p.zcoin;
  const feed0 = P.count(p, 'pet_food'), feed = s.parts.filter((x) => x.id === 'pet_food').reduce((v, x) => v + x.n, 0);
  const e = P.buyZset(p, id);
  check('сундук ' + id + ': выдано всё показанное', !e && p.zcoin === z - price && price <= full && price >= full * (1 - s.discount) && s.parts.every((x) => !P.isUnique(x.kind) || P.ownsReward(p, x.kind, x.id)) && P.count(p, 'pet_food') === feed0 + feed, price + ' zC вместо ' + full);
  const uniq = s.parts.some((x) => P.isUnique(x.kind)), e2 = P.buyZset(p, id);
  check('повторно ' + id, uniq ? !!e2 : !e2);
}
{ const p = at(3); p.skins.owned.push('cat_pilot'); check('за имеющееся не платят', P.zsetPrice(p, 'cats') === 320); }
{ const p = at(3); p.zcoin = 10; check('не хватает zCoin', !!P.buyZset(p, 'royal') && p.zcoin === 10 && !p.skins.owned.length); }
{ const p = at(3); check('особые скины — только из сундуков', !!P.buySkin(p, 'phoenix') && !p.skins.owned.includes('phoenix')); }
console.log(fails ? 'Ошибок: ' + fails : 'Сундуки работают');
process.exit(fails ? 1 : 0);
