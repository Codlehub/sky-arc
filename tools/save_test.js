// Сохранения и награды: зависание из-за ошибки в окне, отказ хранилища, две копии сохранения, разовые награды,
// полный склад. Те же проверки в Unity: dotnet run -c Release -- save (unity/Tests~/SkyArc.Tests/SaveTest.cs).
// Запуск: node tools/save_test.js
const fs = require('fs'), path = require('path'), vm = require('vm'), ROOT = path.join(__dirname, '..');
const quiet = Object.assign({}, console, { warn: () => {} });
const ctx = { console: quiet, Math, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 }; ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game']) load('src/core/' + f + '.js');
load('src/platform/payments.js');
const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA), PF = SA.Profile;

let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra !== undefined ? ' — ' + extra : '')); if (!ok) fails++; };
// mode: '' — обычное, 'throw' — запись с ошибкой, 'silent' — запись молча не проходит, 'noread' — чтение с ошибкой
const store = () => { const s = {}, st = { s, mode: '', get: (k) => { if (st.mode === 'noread') throw new Error('read'); return s[k] || null; }, set: (k, v) => { if (st.mode === 'throw') throw new Error('quota'); if (st.mode !== 'silent') s[k] = v; } }; return st; };
const makeUi = () => ({ failed: 0, opens: 0, onScene() {}, onEvents() {}, openPanel() {}, showReward() {}, onRunEnd() {}, showBlessing() {}, achievement() {}, banner() {}, saveFailed() { this.failed++; } });
const make = (st, ui) => { const g = new SA.Game(D, st, ui || makeUi()); g.profile.settings.devMoney = false; return g; };
const fill = (p, n) => { while (p.items.length < n) PF.addInstance(p, 'w_novice_sword'); };

// ---------- зависание ----------
{
  const ui = makeUi(), g = make(store(), ui); g.startHub();
  ui.openPanel = () => { ui.opens++; throw new Error('panel'); };
  let seen = 0, thrown = 0; ui.onEvents = (evs) => { seen += evs.filter((e) => e.type === 'interact').length; };
  g.world.emit('interact', { obj: { kind: 'npc', id: 't', action: 'stable', name: 't' } });
  g.world.emit('interact', { obj: { kind: 'npc', id: 't', action: 'fest', name: 't' } });
  for (let i = 0; i < 60; i++) try { g.update(0.016, {}); } catch (e) { thrown++; }
  check('ошибка в окне: одна, игра идёт дальше', thrown === 1 && g.world.events.length === 0, 'ошибок ' + thrown);
  check('ошибка в событии не мешает следующему', ui.opens === 2 && seen === 2, 'открытий ' + ui.opens);
}
// ---------- не удалось сохранить ----------
for (const mode of ['throw', 'silent']) {
  const st = store(), ui = makeUi(), g = make(st, ui); g.profile.coins = 5;
  check(mode + ': обычное сохранение удалось', g.save() === true && ui.failed === 0);
  const disk = st.s[PF.KEY]; let fin = 0; const order = { status: 'ok', orderId: 'X1', sku: 'zcoin_100' };
  SA.Payments.use({ test: true, products: () => [], purchase: () => Promise.resolve(order), pending: () => (fin ? [] : [order]), finish: () => { fin++; } });
  st.mode = mode; g.profile.coins = 6; const z = g.profile.zcoin;
  const r1 = g.save(), r2 = g.save();
  check(mode + ': отказ виден, сообщение одно', r1 === false && r2 === false && ui.failed === 1, 'сообщений ' + ui.failed);
  check(mode + ': покупка не засчитана', g.deliverOrder(order) === null && fin === 0 && g.profile.zcoin === z && !g.profile.purchases.length);
  check(mode + ': на диске прежнее сохранение', st.s[PF.KEY] === disk);
  st.mode = '';
  const got = g.restorePurchases(), saved = JSON.parse(st.s[PF.KEY]);
  check(mode + ': хранилище заработало — покупка выдана один раз', got > 0 && fin === 1 && saved.zcoin === z + got && saved.purchases.length === 1 && g.restorePurchases() === 0, '+' + got);
  st.mode = mode; g.profile.coins = 7; g.save(); check(mode + ': новый отказ — новое сообщение', ui.failed === 2);
}
// ---------- две копии ----------
{
  const st = store(), g = make(st), p = g.profile;
  p.coins = 100; g.save(); p.coins = 200; g.save();
  check('хранятся две последние копии', JSON.parse(st.s[PF.KEY]).coins === 200 && JSON.parse(st.s[PF.PREV]).coins === 100);
  const good = Object.assign({}, st.s), cut = (k) => { st.s[k] = st.s[k].slice(0, -50); };
  let q = PF.load(st); check('целое сохранение: без сообщений', q.coins === 200 && PF.loadNote() === '');
  for (const bad of ['cut', 'null', '[]', '5']) {
    Object.assign(st.s, good); if (bad === 'cut') cut(PF.KEY); else st.s[PF.KEY] = bad;
    const was = st.s[PF.KEY]; q = PF.load(st);
    check('испорчена текущая (' + bad + '): взята предыдущая', q.coins === 100 && PF.loadNote() === 'restored' && st.s[PF.BAD] === was);
    PF.save(q, st); check('  и после записи обе копии целые', JSON.parse(st.s[PF.KEY]).coins === 100 && JSON.parse(st.s[PF.PREV]).coins === 100);
  }
  Object.assign(st.s, good); st.s[PF.KEY] = ''; q = PF.load(st);
  check('текущей нет: взята предыдущая', q.coins === 100 && PF.loadNote() === 'restored');
  Object.assign(st.s, good); cut(PF.KEY); cut(PF.PREV); const was = st.s[PF.KEY]; q = PF.load(st);
  check('испорчены обе: новая игра, запись отложена', q.coins !== 100 && PF.loadNote() === 'lost' && st.s[PF.BAD] === was);
  PF.save(q, st); check('  отложенная запись не затёрта', st.s[PF.BAD] === was && PF.load(st) && PF.loadNote() === '');
  Object.assign(st.s, good); PF.reset(st);
  check('«Новая игра» не возвращает старое', !st.s[PF.KEY] && !st.s[PF.PREV] && !st.s[PF.BAD] && PF.load(st) && PF.loadNote() === '');
  Object.assign(st.s, good); delete st.s[PF.PREV]; check('сохранение прежних версий (одна копия)', PF.load(st).coins === 200 && PF.loadNote() === '');
  Object.assign(st.s, good); st.mode = 'noread'; q = PF.load(st); st.mode = '';
  check('чтение не удалось: это не новая игра', PF.loadNote() === 'lost' && st.s[PF.KEY] === good[PF.KEY]);
  PF.save(q, st); check('  целое сохранение осталось предыдущей копией', JSON.parse(st.s[PF.PREV]).coins === 200);
}
// ---------- разовые награды ----------
for (const how of ['defeat', 'close', 'success']) {
  const st = store(), g = make(st), p = g.profile; p.coins = 100; p.cleared['1.1'] = { count: 1, best: 1 };
  g.startLevel('1.1'); p.coins += 40;   // монеты забега
  for (const a of D.sys.achievements) if (a.kind === 'stat') p.stats[a.key] = 1e6;
  const sum = PF.checkAchievements(p).reduce((s, a) => s + (a.coins || 0), 0); let q = p;
  if (how === 'close') { g.save(); q = PF.load(st); } else PF.endRun(p, how === 'success');
  check('достижения, ' + how + ': награда осталась', sum > 0 && q.coins === 100 + sum + (how === 'success' ? 40 : 0), q.coins);
  check('  второй раз не выдаётся', PF.checkAchievements(q).length === 0);
}
for (const first of [true, false]) {
  const g = make(store()), p = g.profile; p.coins = 100; g.startLevel('1.1'); const id = 'skill_token', n = p.stacks[id] || 0;
  g.claimReward({ first, level: g.level || { id: '1.1' }, obj: {} }, { kind: 'item', id, n: 2, coins: 50 }); PF.endRun(p, false);
  check('награда босса, поражение, первая победа ' + first, p.coins === (first ? 150 : 100) && (p.stacks[id] || 0) === n + (first ? 2 : 0), p.coins + ' / ' + id + ' ' + (p.stacks[id] || 0));
}
// ---------- полный склад ----------
for (const n of [39, 40]) for (const id of D.heroOrder.filter((h) => h !== 'hunter')) {
  const p = PF.fresh(); p.settings.devMoney = false; p.coins = p.zcoin = 1e6; fill(p, n); const err = PF.buyHero(p, id);
  if (err || !p.ownedHeroes.includes(id) || !p.items.some((i) => i.id === D.heroes[id].startWeapon)) check('герой ' + id + ' при ' + n + ' предметах с оружием', false, err);
}
check('каждый купленный герой — с оружием, и при полном складе', true);
{
  let kept = 0, lost = 0;
  for (let k = 0; k < 500; k++) for (const n of [39, 40]) {
    const p = PF.fresh(); fill(p, n); PF.gardenOf(p).plots[0] = { seed: 'seed_mystic', at: 1, t: 1 }; const r = PF.harvest(p, 0, Date.now());
    if (n === 40) { if (r.err && PF.gardenOf(p).plots[0].seed === 'seed_mystic') kept++; } else if (r.err || !r.out.length) lost++;
  }
  check('грядка: склад полон — урожай на месте', kept === 500, kept); check('грядка: место есть — урожай получен', lost === 0);
  const p = PF.fresh(); fill(p, 40); const plain = 'seed_sunberry';
  { PF.gardenOf(p).plots[0] = { seed: plain, at: 1, t: 1 }; const r = PF.harvest(p, 0, Date.now()); check('обычный урожай при полном складе собирается', !r.err && r.out.length > 0); }
}
{
  const p = PF.fresh(); p.settings.devMoney = false; p.coins = 1000; fill(p, 40); const r = SA.Stations.luckSpin(p);
  check('автомат удачи: склад полон — монеты не списаны', !!r.err && p.coins === 1000);
  fill(p, 41); p.items.pop(); p.items.pop(); check('автомат удачи: место есть — крутится', !SA.Stations.luckSpin(p).err && p.coins < 1000);
  for (const n of [40, 41, 42, 45]) { const q = PF.fresh(); fill(q, n); const x = SA.Stations.fuse(q, SA.Stations.meltable(q).slice(0, 2).map((i) => i.uid)); check('слияние при ' + n + ' предметах', !x.err && !!x.inst && q.items.length === n - 1); }
}
console.log(fails ? 'Ошибок: ' + fails : 'Все проверки сохранений и наград пройдены'); process.exit(fails ? 1 : 0);
