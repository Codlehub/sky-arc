// Проверка первого часа игрока: что открыто в хабе и кристалле по мере прогресса, шаги обучения первого забега.
// Запуск: node tools/guide_test.js
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const ctx = { window: {}, console, Math, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game', 'guide']) load('src/core/' + f + '.js');
const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA), G = SA.Guide, P = SA.Profile;
SA.DATA = D;
const store = {}, storage = { get: (k) => store[k] || null, set: (k, v) => { store[k] = v; } };
const ui = { onScene() {}, onEvents() {}, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {}, showBlessing() {} };
const game = new SA.Game(D, storage, ui);   // игра настраивает профиль на данные — нужна до первого Profile.fresh()
let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const fresh = () => { const p = P.fresh(); p.settings.devMoney = false; p.settings.devUnlock = false; return p; };
const ids = (list) => list.map((f) => f.id).join(',');
const lv = (i) => D.levelOrder[i];

// 1. Новичок: в хабе только кристалл, торговец и кузнец
{
  const p = fresh();
  check('новичку открыто основное, город, сад и конюшня', ids(G.openList(p)) === 'town,garden,stable', ids(G.openList(p)));
  const npc = (o) => G.npcOpen(p, o);
  check('кристалл, торговец, кузнец, герои на постаментах и ворота в город на месте', npc({ id: 'crystal' }) && npc({ id: 'merchant' }) && npc({ id: 'smith' }) && npc({ id: 'hero_fox', heroId: 'fox' }) && npc({ id: 'townDoor' }));
  check('остальное в лобби не стоит', !npc({ id: 'quest' }) && !npc({ id: 'grocer' }) && !npc({ id: 'board' }) && !npc({ id: 'altar' }) &&
    !npc({ id: 'luck' }) && !npc({ id: 'fest' }));
  check('сад и конюшня — с первого входа', npc({ id: 'stable' }) && npc({ id: 'plot0', plot: 0 }));
  check('первый вход ничего не объявляет', G.sync(p).length === 0 && G.sync(p).length === 0);
  check('режимы кристалла закрыты', ['coop', 'rift', 'daily', 'weekly', 'rush', 'abyss'].every((m) => !G.open(p, m)));
}

// 2. Открытие по мере прогресса: каждое объявляется один раз
{
  const p = fresh();
  G.sync(p);
  p.stats.runs = 1;
  check('во время первого забега ничего не открывается', G.sync(p).length === 0);
  p.stats.deaths = 1;
  const a = G.sync(p);
  check('после первого забега: наставник, лавочница, стихии', ids(a) === 'heroes,grocer,elements', ids(a));
  check('повтор не объявляет', G.sync(p).length === 0);
  p.cleared[lv(0)] = { count: 1 };
  check('после 1.1: задания, кооператив', ids(G.sync(p)) === 'quests,coop');
  p.cleared[lv(1)] = { count: 1 };
  check('после 1.2: алтарь и автомат удачи', ids(G.sync(p)) === 'altar,luck');
  p.cleared[lv(2)] = { count: 1 };
  check('после мини-босса 1.3: праздник (сад и конюшня — с первого входа)', ids(G.sync(p)) === 'fest');
  p.cleared[lv(3)] = { count: 1 }; p.cleared[lv(4)] = { count: 1 };
  check('после босса 1-го этажа: разлом и испытание дня', ids(G.sync(p)) === 'rift,daily');
  for (let i = 5; i < 10; i++) p.cleared[lv(i)] = { count: 1 };
  check('после босса 2-го этажа: неделя, боссы, Бездна', ids(G.sync(p)) === 'weekly,rush,abyss');
  check('всё открыто', G.openList(p).length === G.FEATURES.length && G.npcOpen(p, { id: 'plot3', plot: 3 }) && G.npcOpen(p, { id: 'hero_fox', heroId: 'fox' }));
}

// 3. Старое сохранение: всё, что положено по прогрессу, открыто сразу и молча; обучение не повторяется
{
  const p = fresh();
  delete p.guide;
  p.tutorialDone = true; p.stats.runs = 40; p.stats.deaths = 9;
  for (const l of D.levelOrder) p.cleared[l] = { count: 1 };
  check('старое сохранение: без объявлений', G.sync(p).length === 0 && G.openList(p).length === G.FEATURES.length);
  check('старое сохранение: обучение пройдено', G.basicsDone(p) && !G.active(p) && G.STEPS.every((s) => G.stepDone(p, s.id)));
  const q = fresh(); q.settings.devUnlock = true;
  check('тестовый режим «все уровни»: открыто всё', G.open(q, 'abyss') && G.npcOpen(q, { id: 'plot0', plot: 0 }));
}

// 4. Шаги обучения: основы по порядку, срочные — вне очереди, необязательные никого не задерживают
{
  const p = fresh();
  const h = { x: 0, y: 0, hp: 100, maxHp: 100, potionCd: 0, ult: 0, ultCd: 0, swing: 0, shot: 0, chargeT: 0, dash: null, skillCd: 0 };
  const w = { dungeon: { active: false, finished: false }, loot: [] };
  const next = () => { const s = G.nextStep(w, p, h); return s ? s.id : null; };
  const s0 = { x0: 0, y0: 0, set0: 0 };
  const step = (id) => G.STEPS.find((s) => s.id === id);
  check('первый шаг — движение', next() === 'move' && G.active(p));
  check('движение: стоя на месте не засчитывается', !step('move').done(w, p, h, s0));
  h.x = 120;
  check('движение засчитано после 90 px', step('move').done(w, p, h, s0));
  G.finish(p, 'move');
  check('дальше — атака', next() === 'attack' && !step('attack').done(w, p, h, s0));
  h.swing = 0.2; check('удар засчитан', step('attack').done(w, p, h, s0)); h.swing = 0; G.finish(p, 'attack');
  check('дальше — кувырок', next() === 'dodge' && !step('dodge').done(w, p, h, s0));
  h.dash = { roll: true }; check('кувырок засчитан', step('dodge').done(w, p, h, s0)); h.dash = null; G.finish(p, 'dodge');
  // срочный шаг перебивает основы
  h.hp = 30;
  check('мало здоровья — зелье вне очереди', next() === 'potion');
  h.potionCd = 15; check('выпитое зелье засчитано', step('potion').done(w, p, h, s0)); G.finish(p, 'potion'); h.hp = 100; h.potionCd = 0;
  check('дальше — навык', next() === 'skill');
  h.skillCd = 4; check('навык засчитан', step('skill').done(w, p, h, s0)); G.finish(p, 'skill');
  // оружие на полу: шаг есть, только пока оно рядом
  w.loot.push({ weapon: true, x: 900, y: 0 });
  check('оружие далеко — подсказки нет, идём в комнату', next() === 'room');
  w.loot[0].x = 200;
  check('оружие рядом — «подберите»', next() === 'pickup');
  p.sets[1].weapon = 'x';
  check('подбор засчитан', step('pickup').done(w, p, h, s0)); G.finish(p, 'pickup'); w.loot.length = 0;
  check('два оружия — «смените»', next() === 'swap' && !step('swap').done(w, p, h, s0));
  p.activeSet = 1; check('смена засчитана', step('swap').done(w, p, h, s0)); G.finish(p, 'swap');
  check('последний шаг основ — комната', next() === 'room' && !G.basicsDone(p));
  w.dungeon.active = true;
  check('бой начался — основы пройдены', step('room').done(w, p, h, s0)); G.finish(p, 'room');
  check('основы пройдены', G.basicsDone(p) && !G.active(p) && next() === null);
  h.ult = SA.World.ULT_MAX;
  check('ульта готова в бою — подсказка', next() === 'ult');
  h.ult = 0; check('ульта применена — засчитано', step('ult').done(w, p, h, s0)); G.finish(p, 'ult');
  check('больше подсказок нет', next() === null);
  // пропуск
  const q = fresh();
  G.skip(q);
  check('пропуск обучения закрывает все шаги', G.basicsDone(q) && G.nextStep(w, q, h) === null && q.tutorialDone);
  check('упавшему герою шаги не показываются', (() => { const r = fresh(); return G.nextStep(w, r, Object.assign({}, h, { down: true })) === null; })());
}

// 5. Подписи под кнопками боя: первые три забега или как выбрано в настройках
{
  const p = fresh();
  check('подписи: первые забеги', G.caps(p));
  p.stats.runs = 4; check('подписи: после трёх забегов скрыты', !G.caps(p));
  p.settings.caps = true; check('подписи: включены вручную', G.caps(p));
  p.settings.caps = false; p.stats.runs = 0; check('подписи: выключены вручную', !G.caps(p));
}

// 6. Лобби в игре: новичку — 3 объекта, прошедшему всё — полный зал; стартовое оружие для обучения
{
  game.profile = fresh();
  game.startHub();
  const ids0 = game.world.npcs.map((n) => n.id), rest0 = ids0.filter((id) => !/^(hero_|sign_|plot)/.test(id)).sort().join();
  check('лобби новичка: кристалл, торговец, кузнец, конюшня, ворота в город, грядки сада и все герои на постаментах', rest0 === 'crystal,merchant,smith,stable,townDoor' && ids0.some((id) => /^plot/.test(id)) && ids0.filter((id) => /^hero_/.test(id)).length === D.heroOrder.length - 1, ids0.join());
  const full = fresh();
  for (const l of D.levelOrder) full.cleared[l] = { count: 1 };
  game.profile = full;
  game.startHub();
  const got = game.world.npcs.map((n) => n.id);
  check('лобби после прохождения: всё на месте', ['quest', 'grocer', 'board', 'altar', 'luck', 'stable', 'townDoor', 'plot0'].every((id) => got.includes(id)) && got.some((id) => /^hero_/.test(id)), got.length + ' объектов');
  game.profile = fresh();
  const err = game.startLevel(lv(0));
  const drop = game.world.loot.filter((l) => l.weapon);
  check('первый забег: у входа лежит второе оружие другого класса', !err && drop.length === 1 && D.weapons[drop[0].id].cls !== D.weapons[game.world.player.weapon.id].cls, drop.map((l) => l.id).join());
  G.finish(game.profile, 'pickup');
  game.leaveDungeon('leave');
  game.startLevel(lv(0));
  check('после обучения оружие у входа не кладётся', game.world.loot.filter((l) => l.weapon).length === 0);
}

console.log(fails ? 'Ошибок: ' + fails : 'Все проверки обучения и открытия хаба пройдены');
process.exit(fails ? 1 : 0);
