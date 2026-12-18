// Обучение-демо первого входа (SA.Tour): бот обходит лобби, начинает уровень 1.1, проводит первый бой и отдаёт управление;
// пропуск в любой момент; второй раз не начинается. Запуск: node tools/tour_test.js
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const ctx = { window: {}, console, Math, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game', 'guide', 'tour']) load('src/core/' + f + '.js');
const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA), T = SA.Tour;
SA.DATA = D;
const store = {}, storage = { get: (k) => store[k] || null, set: (k, v) => { store[k] = v; } };
const ui = { onScene() {}, onEvents() {}, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {}, showBlessing() {} };
const game = new SA.Game(D, storage, ui);
let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const freshGame = () => { const p = SA.Profile.fresh(); p.settings.devMoney = false; p.settings.devUnlock = false; game.profile = p; game.tour = null; game.coop = null; return p; };
const none = { moveX: 0, moveY: 0 };
// кадры по 1/30 с, пока cond не выполнится или не выйдет время; ввод игрока — пустой (ведёт бот)
const run = (sec, cond) => { let t = 0; while (t < sec) { game.update(1 / 30, none); if (game.world.blessOffer) game.world.blessOffer = null; t += 1 / 30; if (cond && cond()) return t; } return -1; };

// 1. Новичок: обход начинается сам, места — те, что стоят в лобби, кристалл — последним
{
  const p = freshGame();
  game.startHub();
  const tr = game.tour;
  check('новичку обход начинается при входе в лобби', !!tr && tr.phase === 'walk');
  const keys = tr ? tr.stops.map((s) => s.key) : [];
  check('места обхода: торговец, кузнец, герои, сад, конюшня, ворота… и кристалл последним', keys.includes('merchant') && keys.includes('smith') && keys.includes('hero') && keys.includes('townDoor') && keys[keys.length - 1] === 'crystal', keys.join(','));
  check('закрытых мест в обходе нет', !keys.includes('grocer') && !keys.includes('board') && !keys.includes('quest'));
  const h = game.world.player, x0 = h.x, y0 = h.y;
  run(1.5);
  check('бот сам ведёт героя', Math.hypot(h.x - x0, h.y - y0) > 40, Math.round(Math.hypot(h.x - x0, h.y - y0)) + ' px');
  // обход до входа в забег
  const tIn = run(150, () => game.world.kind === 'dungeon');
  check('бот обошёл лобби и начал уровень 1.1', tIn >= 0 && game.world.level && game.world.level.id === D.levelOrder[0], tIn >= 0 ? Math.round(tIn) + ' с' : 'не дошёл');
  check('во время показа подпись есть', !!T.caption(game) && !!T.caption(game).title);
  // первый бой: бот идёт в комнату и дерётся, потом «Ваша очередь»
  const tEnd = run(70, () => !game.tour || game.tour.phase === 'end');
  const dg = game.world.dungeon;
  check('бот провёл первый бой и отдал управление', tEnd >= 0 && (!game.tour || game.tour.phase === 'end'), tEnd >= 0 ? Math.round(tEnd) + ' с' : 'бой не закончился');
  check('бот зачистил комнату (или вовремя остановился)', dg && (dg.rooms.some((r) => r.cleared && !r.free) || game.world.player.hp < game.world.player.maxHp * 0.4));
  check('на «Ваша очередь» управление у игрока', !T.driving(game));
  run(5);
  check('обучение-демо закончилось и отмечено', !game.tour && p.guide.tour === 1);
  check('шаги обучения первого забега не засчитаны ботом', !SA.Guide.stepDone(p, 'move') && !SA.Guide.stepDone(p, 'attack'));
  check('забег идёт дальше', game.world.kind === 'dungeon' && !game.world.player.dead);
}

// 2. Пропуск — сразу, и второй раз не начинается
{
  const p = freshGame();
  game.startHub();
  run(2);
  T.finish(game, true);
  check('пропуск: бот больше не ведёт', !game.tour && p.guide.tour === 1);
  const h = game.world.player, x0 = h.x, y0 = h.y;
  run(1);
  check('после пропуска герой стоит (ведёт игрок)', Math.hypot(h.x - x0, h.y - y0) < 1);
  game.startHub();
  check('второй раз не начинается', !game.tour);
}

// 3. Старое сохранение (уже были забеги) — без обхода
{
  const p = freshGame();
  p.stats.runs = 3; p.tutorialDone = true;
  game.startHub();
  check('игроку с забегами обход не показывается', !game.tour);
}

console.log(fails ? 'Ошибок: ' + fails : 'Все проверки обучения-демо пройдены');
process.exit(fails ? 1 : 0);
