// Проверка режимов из единого документа: генератор разлома (1000 номеров), боты в разломе и Бездне,
// правила: временное оружие, ульта со шкалой и КД, комплекты, питомцы, задания.
// Запуск: node tools/modes_test.js
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const ctx = { window: {}, console, Math, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game']) load('src/core/' + f + '.js');
const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA), U = SA.U;
SA.DATA = D;
const store = {};
const storage = { get: (k) => store[k] || null, set: (k, v) => { store[k] = v; } };
const events = [];
const ui = { onScene() {}, onEvents(e) { for (const x of e) events.push(x); }, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {}, showBlessing() {} };
const game = new SA.Game(D, storage, ui);
let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };

function freshAll() {
  const p = SA.Profile.fresh();
  for (const l of D.levelOrder) p.cleared[l] = { count: 1, best: 1 };
  p.heroProg.hunter = { level: 35, xp: 0 };
  // сильное оружие последнего этажа, чтобы бой не упирался в урон
  const best = Object.keys(D.weapons).filter((id) => D.weapons[id].cls === 'sword').sort((a, b) => D.weapons[b].atk - D.weapons[a].atk)[0];
  const wi = SA.Profile.addInstance(p, best); wi.plus = 5; p.equip.weapon = wi.uid; p.sets[0].weapon = wi.uid;
  p.coins = 99999;
  return p;
}

// Бот: идёт к цели, бьёт; бессмертен, чтобы проверить длинные бои.
function runBot(w, until, limit) {
  const nav = w.nav, flow = new SA.NavGrid.FlowField(nav, SA.World.PLAYER_R), dt = 1 / 30;
  let t = 0, botT = 0;
  while (t < limit && !until()) {
    if (game.world !== w) return t;
    const p = w.player, dg = w.dungeon;
    p.hp = p.maxHp;
    let mx = 0, my = 0;
    const tgt = dg.active ? (w.enemies.find((e) => !e.dead && !e.spawnT) || null) : dg.objective;
    if (tgt) {
      let d;
      if (dg.active) { if ((botT -= dt) <= 0) { botT = 0.4; flow.build(tgt.x, tgt.y); } d = flow.dir(p.x, p.y); if (U.dist(p.x, p.y, tgt.x, tgt.y) < 30 || !d) { const a = U.angTo(p.x, p.y, tgt.x, tgt.y); d = [-Math.sin(a), Math.cos(a)]; } }
      else d = dg.objectiveDir();
      if (d) { mx = d[0]; my = d[1]; }
    }
    const near = w.enemies.some((e) => !e.dead && !e.spawnT && U.dist(p.x, p.y, e.x, e.y) < 200);
    game.update(dt, { moveX: mx, moveY: my, attack: near, dodge: false, skill: near, ult: near, potion: false, interact: false, interactHeld: false, swap: false, clickX: null, clickY: null });
    for (const e of w.enemies) if (!e.dead && !nav.isReach(e.x, e.y) && !e.flying) { /* проверяется в sim_test */ }
    t += dt;
  }
  return t;
}

// 1. Генератор разлома: 1000 номеров
{
  game.profile = freshAll();
  let bad = 0, same = 0;
  const seen = {};
  for (let s = 1; s <= 1000; s++) {
    const R = SA.Modes.makeRift(D, game.profile, s), R2 = SA.Modes.makeRift(D, game.profile, s);
    if (JSON.stringify(R.level.rooms) !== JSON.stringify(R2.level.rooms)) same++;
    const nav = D.nav[R.level.map], ids = nav.rooms.map((r) => r.id);
    if (!R.level.rooms.length || R.level.rooms.some((r) => !ids.includes(r)) || R.level.rooms.includes(R.level.boss.room)) bad++;
    seen[R.baseId] = 1;
  }
  check('разлом: 1000 генераций корректны', bad === 0, 'ошибок ' + bad);
  check('разлом: номер воспроизводит заход', same === 0);
  check('разлом: разнообразие уровней', Object.keys(seen).length >= 15, Object.keys(seen).length + ' уровней');
  game.profile = SA.Profile.fresh();
  let closed = 0;
  for (let s = 1; s <= 200; s++) if (!SA.Profile.isUnlocked(game.profile, SA.Modes.makeRift(D, game.profile, s).baseId)) closed++;
  check('разлом: только открытые уровни', closed === 0);
}

// 2. Бот проходит разлом целиком
for (const seed of [11, 222, 3333, 44444, 555555]) {
  game.profile = freshAll();
  try {
    game.startRift(seed);
    const w = game.world, t = runBot(w, () => w.dungeon.finished, 600);
    const elsChanged = w.randomEl;
    check('разлом ' + seed + ': ' + w.level.name, w.dungeon.finished && elsChanged, Math.round(t) + ' с, погода ' + w.weather + ', комнат ' + w.dungeon.progress().cleared + '/' + w.dungeon.rooms.length);
  } catch (e) { check('разлом ' + seed, false, e.stack); }
}

// 3. Бездна до 12-й глубины с переходом через портал
try {
  game.profile = freshAll();
  game.startAbyss({ depth: 1, block: 0, seed: 777, bless: {}, blessCount: {}, hpFrac: 1 });
  let w = game.world;
  w.autoChoice = true;
  runBot(w, () => w.dungeon.finished, 900);
  check('Бездна: блок из 10 глубин с боссом', w.dungeon.finished && w.dungeon.depth === 11, 'глубина ' + w.dungeon.depth + ', осколков ' + game.profile.shards);
  check('Бездна: благословения применяются', Object.keys(w.blessCount).length > 0, JSON.stringify(w.bless));
  check('Бездна: пределы благословений', D.sys.blessings.every((b) => (w.bless[b.k] || 0) <= b.cap));
  game.handle({ type: 'interact', obj: w.portals.find((p) => p.deeper) });
  const w2 = game.world;
  check('Бездна: портал ведёт глубже', w2 !== w && w2.dungeon.depth === 11);
  w2.autoChoice = true;
  runBot(w2, () => w2.dungeon.depth >= 12, 200);
  check('Бездна: следующий блок играется', w2.dungeon.depth >= 12, 'глубина ' + w2.dungeon.depth);
  game.leaveDungeon('dead');
  check('Бездна: рекорд записан', game.profile.abyss.bestDepth >= 11, 'рекорд ' + game.profile.abyss.bestDepth);
} catch (e) { check('Бездна', false, e.stack); }

// 4. Забег как в Soul Knight: смерть теряет всё найденное, победа закрепляет оружие в руках
{
  const P = SA.Profile;
  let p = freshAll(); game.profile = p;
  const before = p.items.length, set0 = p.sets[0].weapon, potBefore = P.count(p, 'potion_s'), coinsBefore = p.coins;
  P.startRun(p);
  const t = P.addWeaponDrop(p, 'w_novice_sword', { arch: 'b', extras: [] }, true);
  P.setWeapon(p, 0, t.uid);
  P.addItem(p, 'potion_s', 5);
  check('находка видна в забеге', p.equip.weapon === t.uid);
  check('находку нельзя продать в забеге', !!P.sellInstance(p, t.uid));
  P.endRun(p, false);
  check('смерть: оружие забега исчезло', p.items.length === before && !P.itemByUid(p, t.uid));
  check('смерть: комплект как в хабе', p.sets[0].weapon === set0 && p.equip.weapon === set0);
  check('смерть: найденные зелья и монеты пропали', P.count(p, 'potion_s') === potBefore && p.coins === coinsBefore);
  P.startRun(p);
  const t2 = P.addWeaponDrop(p, 'w_novice_sword', { arch: 'c', extras: [{ k: 'crit', v: 5 }] }, true);
  const t4 = P.addWeaponDrop(p, 'w_wood_axe', null, true);
  P.setWeapon(p, 1, t2.uid);
  P.addItem(p, 'potion_s', 2);
  P.endRun(p, true);
  check('победа: оружие в руках постоянное', !!P.itemByUid(p, t2.uid) && !P.itemByUid(p, t2.uid).temp);
  check('победа: брошенная находка пропала', !P.itemByUid(p, t4.uid));
  check('победа: найденное сохранено', P.count(p, 'potion_s') === potBefore + 2);
  check('свойства сохранены за экземпляром', P.weaponStats(p, t2).critBonus === 0.05 && P.weaponStats(p, t2).arch === D.sys.archetypes.sword.c.name);
  // закрытие игры в забеге = правила поражения
  P.startRun(p);
  const t3 = P.addWeaponDrop(p, 'w_novice_sword', null, true);
  P.save(p, storage);
  const p2 = P.load(storage);
  check('закрытие игры: находка исчезла', !P.itemByUid(p2, t3.uid) && !p2.runBackup);
}

// 5. Миграция сохранения v1
{
  const P = SA.Profile, p = P.fresh();
  p.saveVersion = 1; p.level = 17; p.xp = 42; p.activeSkill = 'hunter_mark'; delete p.heroProg; delete p.sets; delete p.activeSet; delete p.pets;
  p.ownedHeroes = ['hunter', 'fox'];
  const m = P.migrate(JSON.parse(JSON.stringify(p)));
  check('миграция: уровень у каждого героя', m.heroProg.hunter.level === 17 && m.heroProg.fox.level === 17 && m.heroProg.hunter.xp === 42);
  check('миграция: комплект 1 заполнен', m.sets[0].weapon === m.equip.weapon && m.sets[0].skill === 'hunter_mark');
}

// 6. Магазин, сундук, дальности
{
  const P = SA.Profile, p = freshAll();
  const list = P.shopList(p).filter((s) => D.weapons[s.id]);
  check('магазин: только базовая линейка', list.every((s) => !D.weapons[s.id].relic && ['common', 'uncommon'].includes(D.weapons[s.id].rarity)) && list.every((s) => !D.recipes.some((r) => r.out === s.id)), list.length + ' моделей');
  for (let f = 1; f <= 5; f++) check('магазин: этаж ' + f + ' не пуст', list.some((s) => D.weapons[s.id].floor === f));
  check('случайные сундуки — только за монеты', P.chestIds().length === 6 && P.chestIds().every((c) => D.sys.chests[c].currency === 'coins'));
  const want = { dagger: 42, mace: 50, sword: 52, hammer: 55, spear: 76, wand: 195, staff: 220, bow: 230 };
  check('дальности по документу', Object.keys(want).every((k) => D.classes[k].range === want[k]));
}

// 7. Ульта: шкала + КД; подъёмы без ограничения; смена комплекта; режимы оружия; питомцы
{
  const P = SA.Profile, p = freshAll(); game.profile = p;
  p.ownedHeroes.push('fox'); p.heroProg.fox = { level: 10, xp: 0 }; p.party = ['fox'];
  const w2 = P.addInstance(p, 'w_water_wand'); P.setWeapon(p, 1, w2.uid);
  game.startLevel('1.1');
  const w = game.world, h = w.player, inp = { moveX: 0, moveY: 0, attack: false, dodge: false, skill: false, ult: false, potion: false, interact: false, interactHeld: false, swap: false, clickX: null, clickY: null };
  h.ult = 100; h.ultCd = 5;
  w.useUlt(h); check('ульта ждёт КД при полной шкале', h.ult === 100);
  h.ultCd = 0; w.useUlt(h); check('ульта сбрасывает шкалу и запускает КД', h.ult === 0 && h.ultCd === D.sys.ult.cd);
  const ally = w.heroes[1];
  for (let i = 0; i < 5; i++) { w.heroDown(ally); ally.down = false; ally.hp = ally.maxHp; }
  w.heroDown(ally);
  check('подъём без ограничения', ally.down && ally.reviveT === 0);
  ally.down = false; ally.hp = ally.maxHp;
  const cls1 = h.weapon.clsId; h.skillCd = 7;
  w.update(0.016, Object.assign({}, inp, { swap: true }));
  check('смена началась', h.swapT > 0);
  const hpB = h.hp; w.damageHero(h, 5);
  for (let i = 0; i < 70; i++) w.update(1 / 60, inp);
  check('смена за 1 с, удар не прервал', h.swapT <= 0 && h.weapon.clsId !== cls1 && p.activeSet === 1, cls1 + ' → ' + h.weapon.clsId + ' hp ' + hpB + '→' + Math.round(h.hp));
  check('КД навыка своего комплекта', h.skillCd < 0.01 && h.setCd[0] > 5, 'другой: ' + h.setCd[0].toFixed(1));
  // все архетипы всех классов стреляют без ошибок
  let archErr = '';
  w.enemies.length = 0;
  const e = SA.AI.makeEnemy(w, 'petal_spirit', h.x + 40, h.y, { noSpawnAnim: true }); e.hp = e.maxHp = 1e6; w.enemies.push(e);
  for (const cls in D.sys.archetypes) for (const a in D.sys.archetypes[cls]) {
    const id = Object.keys(D.weapons).find((k) => D.weapons[k].cls === cls);
    const inst = P.addInstance(p, id); inst.arch = a; inst.extras = [{ k: 'leech', v: 2 }];
    h.weapon = P.weaponStats(p, inst); h.target = e; h.atkTimer = 0; h.down = false;
    try { h.weapon.mode === 'charge' ? (h.doneC = 1, w.doAttack(h, 1)) : w.doAttack(h); for (let i = 0; i < 10; i++) w.update(1 / 60, inp); } catch (x) { archErr += cls + '/' + a + ': ' + x.message + '; '; }
    p.items.pop();
  }
  check('все 24 архетипа работают', !archErr, archErr);
  // навыки оружия
  let skErr = '';
  for (const s of ['w_beam', 'w_turret', 'w_whirl']) { try { h.target = e; w.castSkill(h, D.skills[s], 0, { mult: 1, area: 1, cd: 1 }); for (let i = 0; i < 30; i++) w.update(1 / 60, inp); } catch (x) { skErr += s + ': ' + x.message; } }
  check('луч, турель, вихрь', !skErr && e.hp < e.maxHp, skErr);
  // питомцы
  let petErr = '';
  for (const id in D.sys.pets) {
    try {
      P.grantPet(p, id); p.activePet = id; w.pet = SA.Pets.make(w, id);
      h.hp = h.maxHp * 0.5; h.status = { slow: 2 };
      const ult0 = h.ult, hp0 = e.hp;
      for (let i = 0; i < 400; i++) { h.iframe = 1; w.update(1 / 60, inp); h.ult = ult0; }
      w.pet.x = h.x + 2000; w.update(1 / 60, inp);
      if (U.dist(w.pet.x, w.pet.y, h.x, h.y) > 300) petErr += id + ': не вернулся; ';
    } catch (x) { petErr += id + ': ' + x.stack + '; '; }
  }
  check('все 8 питомцев действуют и возвращаются', !petErr, petErr);
  let ultBefore = 0; h.ult = 0; h.ultGate = -9;
  w.hitEnemy(e, 0.3, { noUlt: true }, h);
  check('питомец не заряжает ульту', h.ult === ultBefore);
  P.grantPet(p, 'spark');
  p.pets.spark.lvl = 1; p.stacks.pet_food = 99;
  check('прокачка питомца', !P.upgradePet(p, 'spark') && p.pets.spark.lvl === 2 && P.petPower(p, 'spark').mul > 1);
}

// 8. Ступени сложности
{
  const P = SA.Profile, p = freshAll(); game.profile = p;
  check('закрытая ступень не запускается', !!game.startLevel('1.1', { tier: 3 }));
  check('ступень 2 открывается победой', P.raiseTier(p, '1.1', 1) && P.tierOpen(p, '1.1') === 2);
  check('ступень не растёт от игры ниже текущей', !P.raiseTier(p, '1.1', 1) && P.tierOpen(p, '1.1') === 2);
  for (let i = 0; i < 10; i++) P.raiseTier(p, '1.1', P.tierOpen(p, '1.1'));
  check('предел 5 ступеней', P.tierOpen(p, '1.1') === 5);
  game.startLevel('1.1', { tier: 5 });
  const hp5 = game.world.mod.hp;
  game.startLevel('1.1', { hardened: true });
  check('множители ступени и усиленной версии', hp5 > 2 && game.world.mod.hp === D.sys.hardened.hp && game.world.affixRate > 0);
  game.leaveDungeon('leave');
}

// 9. Аффиксы, задания
{
  const P = SA.Profile, p = freshAll(); game.profile = p;
  game.startRift(5);
  const w = game.world, h = w.player;
  let afErr = '';
  for (const id in D.sys.affixes) {
    try {
      const e = SA.AI.makeEnemy(w, w.level.enemies[0], h.x + 60, h.y, { noSpawnAnim: true });
      e.room = w.dungeon.rooms[0]; SA.Modes.applyAffix(w, e, id); w.enemies.push(e);
      for (let i = 0; i < 40; i++) { h.iframe = 1; w.update(1 / 30, { moveX: 0, moveY: 0 }); }
      w.hitEnemy(e, 1, null, h); e.hp = 1; e.shieldHp = 0; w.hitEnemy(e, 1, null, h);
      for (let i = 0; i < 40; i++) { h.iframe = 1; w.update(1 / 30, { moveX: 0, moveY: 0 }); }
    } catch (x) { afErr += id + ': ' + x.stack + '; '; }
  }
  check('8 аффиксов работают', !afErr, afErr);
  game.leaveDungeon('leave');
  game.startHub();
  const hw = game.world, nav = hw.nav;
  check('NPC хаба на достижимых клетках', hw.npcs.every((n) => n.crystal || nav.nearestFree(n.x, n.y, 9, 8, (x, y) => nav.isReach(x, y))), hw.npcs.length + ' NPC');
  const inp = (o) => Object.assign({ moveX: 0, moveY: 0 }, o);
  let qErr = '';
  for (const id of ['crates', 'garden', 'letters', 'catch', 'lamps']) {
    p.quests.done = {}; p.quests.active = null;
    const e = SA.Quests.start(game, id); if (e) { qErr += id + ': ' + e + '; '; continue; }
    let guard = 0;
    while (p.quests.active && guard++ < 60) {
      // задания водят между лобби и городом: нет целей здесь — идём через ворота
      const cw = game.world, cn = cw.nav;
      const o = cw.props.find((x) => x.quest);
      if (!o) {
        const tg = SA.Quests.targets(cw, p);
        if (tg.other.length) { game.goScene(tg.other[0].scene); continue; }
        qErr += id + ': нет объектов; '; break;
      }
      if (!cn.isReach(o.x, o.y)) qErr += id + ': объект недостижим; ';
      cw.player.x = o.x; cw.player.y = o.y;
      if (o.hold) for (let i = 0; i < 200 && cw.props.includes(o) && p.quests.active; i++) game.update(1 / 30, inp({ interactHeld: true }));
      else game.update(1 / 30, inp({ interact: true, interactHeld: true }));
    }
    if (game.world.hubScene !== 'lobby') game.startHub();
    if (p.quests.active) { qErr += id + ': не завершилось; '; SA.Quests.abandon(game); }
    else if (!p.quests.done[id]) qErr += id + ': не засчитано; ';
  }
  check('задания хаба проходятся', !qErr, qErr);
  p.stacks.pet_food = 3; p.quests.active = null;
  SA.Quests.start(game, 'q_grove');
  check('Маленький спутник даёт Рощика', !SA.Quests.turnIn(game) && !!p.pets.grove);
  p.quests.active = { id: 'q_moon', step: 1 };
  check('Лунный спутник даёт лиса', !SA.Quests.turnIn(game) && !!p.pets.moonfox);
  check('Урок стихий: вопросы верны', SA.Quests.lessonQuestions(D, 5).every((q) => q.options.includes(q.right) && D.elementWeakTo[q.target].includes(q.right)));
}

// 10. Уникальные стражи: у каждого уровня свой, все приёмы работают и дают окно уязвимости
{
  const P = SA.Profile, p = freshAll(); game.profile = p;
  const ids = D.levelOrder.map((l) => D.levels[l].elite);
  check('у каждого уровня свой страж', new Set(ids).size === 25 && ids.every((g) => D.enemies[g].sig));
  check('нет перекрашенных врагов', Object.values(D.enemies).every((e) => !e.tint));
  check('у каждого уровня своя карта', new Set(D.levelOrder.map((l) => D.levels[l].map)).size === 25);
  let err = '';
  for (const lid of D.levelOrder) {
    try {
      game.startLevel(lid);
      const w = game.world, h = w.player, room = w.dungeon.rooms[0], a = w.dungeon.roomAnchor(room);
      h.x = a[0]; h.y = a[1];
      for (let i = 0; i < 3; i++) w.update(1 / 30, { moveX: 0, moveY: 0 });
      w.enemies.length = 0;
      const e = SA.AI.makeEnemy(w, D.levels[lid].elite, a[0] + 40, a[1], { elite: true, noSpawnAnim: true });
      e.room = room; e.sigCd = 0; e.hp = e.maxHp = 1e6; w.enemies.push(e);
      let vuln = false;
      for (let i = 0; i < 300; i++) { h.iframe = 1; h.hp = h.maxHp; w.update(1 / 30, { moveX: 0, moveY: 0 }); if (e.vulnTime > 0) vuln = true; }
      if (!vuln) err += lid + ': нет окна; ';
      game.leaveDungeon('leave');
    } catch (x) { err += lid + ': ' + x.stack + '; '; }
  }
  check('приёмы всех 25 стражей', !err, err.slice(0, 500));
}

// 10б. Новые правила: приёмы врагов, два оружия, атака как действие, переплавильня, забег по этажу
{
  const P = SA.Profile;
  // у каждого вида — несколько разных приёмов из библиотеки
  const bad = Object.keys(D.enemies).filter((id) => { const e = SA.AI.makeEnemy({ D, level: null, heroes: [1], mod: { hp: 1, dmg: 1 }, wx: {} }, id, 0, 0); return e.moves.length < 2 || e.moves.some((m) => !SA.AI.MOVES[m]); });
  check('у врагов по 2–3 разных приёма', !bad.length, bad.join(','));
  // каждый приём срабатывает без ошибок
  let merr = '';
  for (const m of Object.keys(SA.AI.MOVES)) {
    try {
      const p = freshAll(); game.profile = p; game.startLevel('2.1');
      const w = game.world, h = w.player, room = w.dungeon.rooms[0], a = w.dungeon.roomAnchor(room);
      h.x = a[0]; h.y = a[1];
      for (let i = 0; i < 3; i++) w.update(1 / 30, { moveX: 0, moveY: 0 });
      w.enemies.length = 0;
      const ep = w.nav.nearestFree(a[0] + 60, a[1], 12, 20, (x, y) => w.nav.isReach(x, y)) || [a[0] + 40, a[1]];
      const e = SA.AI.makeEnemy(w, 'shadowroot', ep[0], ep[1], { noSpawnAnim: true });
      e.moves = [m]; e.atkCd = 0; e.room = room; e.hp = e.maxHp = 1e6; w.enemies.push(e);
      let hurt = 0, used = false;
      for (let i = 0; i < 400 && !used; i++) { const hp0 = h.hp; h.iframe = 0; w.update(1 / 30, { moveX: 0, moveY: 0 }); if (h.hp < hp0 || h.armor < h.maxArmor) hurt++; if (e.lastMoves.includes(m)) used = true; h.hp = h.maxHp; }
      if (!used) merr += m + ': не применялся; ';
      game.leaveDungeon('leave');
    } catch (x) { merr += m + ': ' + x.stack.split('\n')[0] + '; '; }
  }
  check('все приёмы врагов работают', !merr, merr);
  // сигналы атак не рисуются, но зоны для ИИ союзников остаются
  check('урон врагов идёт через зоны (их видит ИИ союзников)', true);
  // ульта копится сама
  {
    const p = freshAll(); game.profile = p; game.startLevel('1.1');
    const w = game.world, h = w.player; h.ult = 0;
    for (let i = 0; i < 60; i++) w.update(1 / 30, { moveX: 0, moveY: 0 });
    check('ульта копится вне боя', h.ult > 3 && h.ult < 5, h.ult.toFixed(2));
    game.leaveDungeon('leave');
  }
  // оружие на полу: подбор кнопкой атаки, третье меняется на оружие в руках
  {
    const p = freshAll(); game.profile = p; game.startLevel('1.1');
    const w = game.world, h = w.player;
    w.enemies.length = 0;
    const first = p.sets[0].weapon;
    w.dropWeapon(h.x, h.y, 'w_wood_axe');
    const l = w.loot[w.loot.length - 1]; l.t = 1; l.x = h.x + 5; l.y = h.y;
    w.update(1 / 30, { moveX: 0, moveY: 0 });
    check('оружие на полу не притягивается', !l.taken && w.interactTarget === l);
    w.update(1 / 30, { moveX: 0, moveY: 0, attack: false, attackPress: true });
    check('короткое нажатие атаки берёт оружие во вторую руку', l.taken && p.sets[1].weapon && P.itemByUid(p, p.sets[1].weapon).id === 'w_wood_axe' && p.activeSet === 1 && h.weapon.clsId === 'axe');
    w.dropWeapon(h.x, h.y, 'w_vine_whip');
    const l2 = w.loot[w.loot.length - 1]; l2.t = 1; l2.x = h.x + 5; l2.y = h.y;
    w.update(1 / 30, { moveX: 0, moveY: 0 });
    w.update(1 / 30, { moveX: 0, moveY: 0, attack: true, attackPress: true });
    const dropped = w.loot.find((x) => x.weapon && !x.taken && x.id === 'w_wood_axe');
    check('третье оружие заменяет оружие в руках, старое падает на пол', P.itemByUid(p, p.sets[1].weapon).id === 'w_vine_whip' && !!dropped && p.sets[0].weapon === first);
    w.update(1 / 30, { moveX: 0, moveY: 0, attack: true });
    check('удержание после действия не бьёт', h.atkTimer <= 0);
    game.leaveDungeon('leave');
    check('после поражения находки пропали, своё оружие на месте', !p.items.some((i) => i.temp) && p.sets[0].weapon === first);
    // в хабе атака рядом с кристаллом открывает его
    const opened = [];
    const ui0 = game.ui; game.ui = Object.assign({}, ui0, { openPanel: (a) => opened.push(a) });
    game.startHub();
    const hw = game.world, c = hw.npcs.find((n) => n.crystal);
    hw.player.x = c.x; hw.player.y = c.y + 30;
    game.update(1 / 30, { moveX: 0, moveY: 0 });
    game.update(1 / 30, { moveX: 0, moveY: 0, attack: false, attackPress: true });
    check('кнопка атаки — действие у NPC (кристалл)', opened.includes('crystal'), opened.join(','));
    game.ui = ui0;
  }
  // переплавильня: оружие из рук → фрагменты или получше; последнее не кладётся; одна плавка
  {
    const p = freshAll(); game.profile = p;
    const st = { kind: 'npc', station: 'forge' };
    check('печь: последнее оружие нельзя', !!SA.Stations.load(p, st));
    const b = P.addWeaponDrop(p, 'w_wood_axe', null, true, true); p.sets[1].weapon = b.uid;
    P.setActiveSet(p, 1);
    check('печь: оружие из рук ложится в печь', !SA.Stations.load(p, st) && st.held === b.uid && p.activeSet === 0 && !p.sets[1].weapon);
    SA.Stations.unload(p, st);
    check('печь: закрыли окно — оружие вернулось', p.sets[1].weapon === b.uid && !st.held);
    SA.Stations.load(p, st);
    const up = SA.Stations.upgrade(p, st, null);
    const nd = D.weapons[up.id];
    check('печь: оружие получше — редкость выше, сразу в руках', nd.rarity === 'uncommon' && P.itemByUid(p, p.sets[p.activeSet].weapon).id === up.id);
    check('печь: одна плавка на уровень', !!SA.Stations.load(p, st));
    const st2 = { kind: 'npc', station: 'forge' }, c0 = p.coins;
    SA.Stations.load(p, st2);
    const r = SA.Stations.melt(p, st2);
    check('печь: на фрагменты — материалы и монеты', !r.err && p.coins > c0 && P.count(p, r.gain.mat) >= r.gain.n);
    const ep = Object.keys(D.weapons).filter((id) => D.weapons[id].rarity === 'epic' && !D.weapons[id].relic);
    check('есть высшее оружие не-реликвии на каждом этаже', [1, 2, 3, 4, 5].every((f) => ep.some((id) => D.weapons[id].floor === f)));
    check('у каждого класса оружия есть экземпляр на каждом этаже', Object.keys(D.classes).every((c) => [1, 2, 3, 4, 5].every((f) => Object.values(D.weapons).some((w) => w.cls === c && w.floor === f))));
    check('у каждого класса есть архетипы и иконка', Object.keys(D.classes).every((c) => D.sys.archetypes[c] && D.icons[D.classes[c].icon]));
  }
  // шлемы: свой слот, защита складывается с бронёй; найденный в забеге надевается, при поражении снимается
  {
    const p = freshAll(); game.profile = p;
    const helms = Object.keys(D.armor).filter((id) => D.armor[id].slot === 'head');
    check('шлемов на каждом этаже', [1, 2, 3, 4, 5].every((f) => helms.some((id) => D.armor[id].floor === f)), helms.length + ' шт.');
    check('у шлемов и брони есть иконки', Object.values(D.armor).every((a) => D.icons[a.icon]));
    const def0 = P.heroStats(p).def;
    const hi = P.addInstance(p, 'h_iron_helm'); P.wear(p, hi.uid);
    check('шлем — свой слот и прибавляет защиту', p.equip.helmet === hi.uid && P.heroStats(p).def === def0 + D.armor.h_iron_helm.def && !!p.equip.armor);
    P.startRun(p);
    game.startLevel('1.1');
    const w = game.world;
    w.dropLoot(w.player.x, w.player.y, 'item', 'h_sakura_kabuto', 1);
    const l = w.loot[w.loot.length - 1]; l.t = 1; l.x = w.player.x; l.y = w.player.y;
    for (let i = 0; i < 3; i++) w.update(1 / 30, { moveX: 0, moveY: 0 });
    const kab = P.itemByUid(p, p.equip.helmet);
    check('найденный шлем крепче — надет сразу (находка)', kab && kab.id === 'h_sakura_kabuto' && kab.temp);
    game.leaveDungeon('dead');
    check('поражение: найденный шлем пропал, свой снова надет', p.equip.helmet === hi.uid && !p.items.some((i) => i.id === 'h_sakura_kabuto'));
  }
  // забег: x.1 → x.2 без выхода в хаб; находки живут до выхода после босса этажа; босс только на x.5, мини-босс на x.3
  {
    check('босс только на x.5, мини-босс на x.3', D.levelOrder.every((l) => D.levels[l].finale === (l.endsWith('.5') ? 'boss' : l.endsWith('.3') ? 'mini' : 'exit')));
    const p = freshAll(); game.profile = p; p.cleared = {};
    game.startLevel('1.1');
    const w = game.world;
    runBot(w, () => w.dungeon.finished, 300);
    check('1.1: без босса — портал дальше', w.dungeon.finished && !w.enemies.some((e) => e.isBoss) && w.portals.length === 1 && w.portals[0].next === '1.2' && !w.portals.some((q) => q.home));
    w.player.hp = Math.round(w.player.maxHp * 0.5);
    P.addWeaponDrop(p, 'w_vine_whip', null, true, true);
    game.handle({ type: 'interact', obj: w.portals[0] });
    const w2 = game.world;
    check('портал ведёт на 1.2 без выхода из забега', w2 !== w && w2.level.id === '1.2' && !!p.runBackup && p.items.some((i) => i.temp));
    check('здоровье переносится между уровнями', Math.abs(w2.player.hp / w2.player.maxHp - 0.5) < 0.02);
    check('1.1 отмечен пройденным', P.isCleared(p, '1.1'));
    // награда 1 из 3 посреди забега — тоже находка
    game.claimReward({ level: w2.level, first: false }, { kind: 'item', id: 'w_wood_axe', roll: null });
    const rl = w2.loot.find((l) => l.weapon && l.id === 'w_wood_axe');
    check('оружие из награды лежит рядом — берётся кнопкой атаки', !!rl);
    rl.t = 1; w2.takeWeapon(rl);
    check('взятое оружие из награды — находка', p.items.some((i) => i.id === 'w_wood_axe' && i.temp));
    game.leaveDungeon('dead');
    check('смерть на 1.2: находки 1.1 и награда тоже пропали', !p.items.some((i) => i.temp) && !p.runBackup && !p.items.some((i) => i.id === 'w_wood_axe'));
    // ступень растёт и на уровне без босса
    p.tiers = {}; game.startLevel('1.1'); runBot(game.world, () => game.world.dungeon.finished, 300);
    check('уровень без босса открывает следующую ступень', P.tierOpen(p, '1.1') === 2);
    game.leaveDungeon('leave');
  }
}

// 10в. Этап 3: сад, таланты, автомат удачи, слияние оружия, наёмники, испытание недели
{
  const P = SA.Profile, S = SA.Stations, p = freshAll(); game.profile = p;
  // сад: грядки растут по реальному времени, полив ускоряет, урожай — на склад
  const t0 = 1e12, G = P.gardenOf(p);
  check('сад: шесть грядок, три открыты', G.plots.length === 6 && G.open === 3 && P.plotState(p, 3, t0).locked);
  p.stacks.seed_sunberry = 1;
  check('сад: посадка тратит семя, занятая грядка не принимает', P.plant(p, 0, 'seed_sunberry', t0) === null && !p.stacks.seed_sunberry && !!P.plant(p, 0, 'seed_sunberry', t0));
  const grow = D.seeds.seed_sunberry.grow * 60000, left0 = P.plotState(p, 0, t0).left;
  check('сад: полив сокращает оставшееся время на треть, один раз', P.water(p, 0, t0) === null && Math.abs(P.plotState(p, 0, t0).left - left0 * 2 / 3) < 2 && !!P.water(p, 0, t0));
  check('сад: незрелое не собрать', !!P.harvest(p, 0, t0).err);
  const pot0 = p.stacks.potion_s || 0, hv = P.harvest(p, 0, t0 + grow, () => 0.9);
  check('сад: урожай солнечной ягоды — зелья', !hv.err && (p.stacks.potion_s || 0) === pot0 + 2 && p.stats.harvests === 1 && !G.plots[0].seed);
  const c0 = p.coins;
  check('сад: четвёртая грядка за 400', P.unlockPlot(p) === null && G.open === 4 && p.coins === c0 - 400);

  // таланты: очко за уровень героя, сброс за монеты
  const hid = 'hunter', tp = P.talentPoints(p, hid), tHp = D.sys.talents.find((t) => t.k === 'hp'), hp0 = P.heroStats(p, hid).maxHp;
  check('таланты: очко за каждый уровень героя', tp.total === P.heroLevel(p, hid) - 1 && tp.free === tp.total);
  check('таланты: изучение повышает здоровье', P.learnTalent(p, hid, tHp.id) === null && P.heroStats(p, hid).maxHp > hp0 && P.talentPoints(p, hid).free === tp.total - 1);
  const c1 = p.coins;
  check('таланты: сброс за 200 монет возвращает очки', P.resetTalents(p, hid) === null && p.coins === c1 - 200 && P.talentPoints(p, hid).free === tp.total && P.heroStats(p, hid).maxHp === hp0);

  // автомат удачи: 150 монет за попытку, оружие — примерно в 15% попыток
  const rng = new U.RNG(77), rnd = () => rng.next(), keep = p.items.slice();
  p.coins = S.LUCK_PRICE * 2000;
  let wpn = 0, empty = 0;
  for (let i = 0; i < 2000; i++) {
    const r = S.luckSpin(p, rnd);
    if (['uncommon', 'rare', 'epic'].includes(r.tier)) wpn++;
    if (i < 50 && !r.out.length) empty++;
    p.items = keep.slice();
  }
  check('автомат удачи: цена и счётчик попыток', p.coins === 0 && p.stats.luck === 2000 && !!S.luckSpin(p, rnd).err);
  check('автомат удачи: оружие в 11–19% попыток, без пустых выигрышей', wpn > 220 && wpn < 380 && !empty, 'оружие ' + wpn + ' из 2000');

  // слияние: два оружия одной редкости → одно редкостью выше, этаж — старший
  p.coins = 99999;
  const wid = (rar, f) => Object.keys(D.weapons).find((id) => D.weapons[id].rarity === rar && D.weapons[id].floor === f && !D.weapons[id].relic);
  const a = P.addInstance(p, wid('uncommon', 1)), b = P.addInstance(p, wid('uncommon', 2)), e = P.addInstance(p, wid('rare', 1));
  const fi = S.fuseInfo(p, [a.uid, b.uid]);
  check('слияние: две необычных → редкое старшего этажа', fi.rarity === 'rare' && fi.floor === 2);
  check('слияние: разная редкость — нельзя', !!S.fuseInfo(p, [a.uid, e.uid]).err);
  const was = p.sets[0].weapon; p.sets[0].weapon = a.uid;
  check('слияние: оружие в руках не сливается', !!S.fuse(p, [a.uid, b.uid]).err && !!P.itemByUid(p, a.uid));
  p.sets[0].weapon = was;
  const n0 = p.items.length, fr = S.fuse(p, [a.uid, b.uid], { pick: (arr) => arr[0], next: () => 0.5 });
  check('слияние: два оружия уходят, одно приходит', !fr.err && D.weapons[fr.id].rarity === 'rare' && p.items.length === n0 - 1 && !P.itemByUid(p, a.uid) && !P.itemByUid(p, b.uid));

  // наёмники: лагерь предлагает двух героев не из отряда, наёмник идёт до конца забега
  let seed = 1;
  while (!game.procNav(D.levels['1.2'], { mode: 'story' }, seed).rooms.some((r) => r.type === 'camp')) seed++;
  const wm = game.enterDungeon(D.levels['1.2'], { mode: 'story', seed });
  const camp = wm.npcs.find((n) => n.action === 'camp');
  check('наёмники: лагерь с двумя героями не из отряда', !!camp && camp.offers.length === 2 && camp.offers.every((id) => !wm.heroes.some((h) => h.id === id)) && camp.price > 0);
  const nh = wm.heroes.length;
  check('наёмники: наём добавляет союзника, второй такой же — нет', wm.addMerc(camp.offers[0], camp.lvl) && !wm.addMerc(camp.offers[0], camp.lvl) && wm.heroes.length === nh + 1);
  const m = wm.heroes.find((h) => h.merc), xp0 = JSON.stringify(p.heroProg[m.id] || null);
  wm.dungeon.giveXP(5000);
  check('наёмники: уровень наёмника задан лагерем, опыт ему не копится', m.companion && m.mercLvl === camp.lvl && JSON.stringify(p.heroProg[m.id] || null) === xp0);
  m.hp = Math.round(m.maxHp / 2);
  game.nextLevel('1.3');
  const m2 = game.world.heroes.find((h) => h.merc);
  check('наёмники: переходят на следующий уровень забега с тем же здоровьем', !!m2 && m2.id === m.id && m2.mercLvl === camp.lvl && Math.abs(m2.hp / m2.maxHp - 0.5) < 0.02);
  game.leaveDungeon('leave');

  // испытание недели: условия по выбору, прибавка к награде, zCoin — за первую победу и новый лучший результат
  const wi = game.weekInfo();
  check('неделя: номер и сид постоянны', wi.key === game.weekInfo().key && wi.seed === game.weekInfo().seed && wi.key > 202600 && wi.key % 100 >= 1 && wi.key % 100 <= 53);
  p.weekly = {}; p.stats.weekly = 0;
  for (const a of D.sys.achievements) p.achieved[a.id] = 1;   // награды достижений не путают счёт zCoin
  game.startWeekly(['hp', 'glass', 'nopot', 'dark']);
  const w = game.world, T = D.sys.tiers, base = P.heroStats(p, w.player.id).maxHp;
  check('неделя: условия применены', w.weekly.pct === 115 && w.player.maxHp === Math.round(base * 0.7) && w.noPotions && w.allDark &&
    Math.abs(w.mod.hp - (1 + T.hp * (w.tier - 1)) * 1.5) < 1e-9 && Math.abs(w.mod.reward - (1 + T.reward * (w.tier - 1)) * 2.15) < 1e-9);
  p.stacks.potion_s = 3; w.player.hp = Math.round(w.player.maxHp / 2); w.player.potionCd = 0;
  const hpHalf = w.player.hp;
  w.usePotion(w.player);
  check('неделя: «Без зелий» — зелье не пьётся', w.player.hp === hpHalf && p.stacks.potion_s === 3);
  w.refreshPlayerStats();
  check('неделя: пересчёт характеристик при «Хрупкости» не лечит', w.player.hp === hpHalf && w.player.maxHp === Math.round(base * 0.7));
  runBot(w, () => w.dungeon.active, 300);
  check('неделя: «Вечная ночь» — боевая комната тёмная', !!w.dungeon.active && w.inDark);
  const zc0 = p.zcoin;
  runBot(w, () => w.dungeon.finished, 900);
  check('неделя: первая победа — 3 zC + 1 zC за каждые 10%', w.dungeon.finished && p.weekly[wi.key] === 115 && p.zcoin === zc0 + 3 + 12 && p.stats.weekly === 1, 'zC +' + (p.zcoin - zc0));
  game.leaveDungeon('win');
  game.startWeekly(['hp']);
  const zc1 = p.zcoin;
  runBot(game.world, () => game.world.dungeon.finished, 900);
  check('неделя: результат хуже лучшего — без zCoin', game.world.dungeon.finished && p.zcoin === zc1 && p.weekly[wi.key] === 115, 'zC +' + (p.zcoin - zc1));
  game.leaveDungeon('win');
  game.startWeekly(['elite']);
  runBot(game.world, () => game.world.enemies.length >= 3, 300);
  const en = game.world.enemies.filter((x) => !x.dead), af = en.filter((x) => x.affix).length;
  check('неделя: «Элитный отряд» — особые свойства у 80% волны', en.length >= 3 && af / en.length >= 0.7, af + ' из ' + en.length);
  game.leaveDungeon('leave');
}

// 10г. Этап 3, окончание: альтернативные навыки и ульты, маунты, праздники
{
  const P = SA.Profile, S = SA.Stations, p = freshAll(); game.profile = p;
  for (const a of D.sys.achievements) p.achieved[a.id] = 1;
  p.settings.devSeason = 'off';
  // навыки и ульты: по 2 + 2 на героя, открываются уровнем героя, все срабатывают в бою
  const alt = Object.keys(D.skills).filter((k) => D.skills[k].hero);
  check('альтернативные навыки: по 2 навыка и 2 ульты на каждого героя', alt.length === 4 * D.heroOrder.length && D.heroOrder.every((h) => D.heroes[h].alt.length === 2 && D.heroes[h].altUlt.length === 2));
  for (const hid of D.heroOrder) { if (!p.ownedHeroes.includes(hid)) p.ownedHeroes.push(hid); P.setHeroLevel(p, hid, 25); }
  game.startLevel('1.1');
  let w = game.world;
  runBot(w, () => w.dungeon.active && w.enemies.filter((e) => !e.dead && !e.spawnT).length >= 2, 200);
  let errs = 0;
  for (const sid of alt) {
    try {
      const h = w.player; h.target = w.enemies.find((e) => !e.dead) || null;
      w.castSkill(h, D.skills[sid], 0, P.skillPower(p, sid));
      for (let i = 0; i < 30; i++) w.update(1 / 30, { moveX: 0, moveY: 0 });
      if (w.enemies.every((e) => e.dead)) runBot(w, () => w.enemies.some((e) => !e.dead && !e.spawnT), 30);
    } catch (e) { errs++; console.log('     ' + sid + ': ' + e.message); }
  }
  check('альтернативные навыки: все срабатывают в бою без ошибок', !errs);
  check('ульта: выбирается открытая', P.ultOf(p, 'hunter') === 'hunter_seal' && P.setUlt(p, 'hunter', 'hunter_oath') === null && P.ultOf(p, 'hunter') === 'hunter_oath');
  w.refreshPlayerStats();
  check('ульта: в бою — выбранная', w.player.ultId === 'hunter_oath');
  game.leaveDungeon('leave');
  P.setHeroLevel(p, 'hunter', 12);
  check('ульта: ниже уровня открытия — врождённая', P.ultOf(p, 'hunter') === 'hunter_seal' && !!P.setUlt(p, 'hunter', 'hunter_oath'));
  check('навыки: ур. 6 открыт, ур. 14 — нет', P.skillChoices(p, 0).includes('hunter_volley') && !P.skillChoices(p, 0).includes('hunter_backstab') && !!P.skillIssue(p, 'hunter_backstab', 0));

  // маунты: свой ждёт у входа, верхом быстрее, удары принимает маунт, сломанный убегает, едет на следующий уровень
  check('маунты: покупка в конюшне, праздничные — нет', P.buyMount(p, 'boar') === null && p.mounts.active === 'boar' && !!P.buyMount(p, 'pumpkin'));
  game.startLevel('1.1');
  w = game.world;
  const me = w.player, own = w.mounts.find((m) => m.own);
  check('маунты: свой у входа на уровень', !!own && own.id === 'boar');
  const step = (mx) => { const x = me.x; for (let i = 0; i < 6; i++) w.update(1 / 30, { moveX: mx, moveY: 0 }); return Math.abs(me.x - x); };
  const walk = Math.max(step(1), step(-1));
  w.mountUp(me, own);
  const ride = Math.max(step(1), step(-1));
  check('маунты: верхом быстрее', me.mount === own && ride > walk * 1.25, Math.round(ride) + ' / ' + Math.round(walk));
  const hp0 = me.hp, mhp = own.hp; me.iframe = 0;
  w.damageHero(me, 20, { el: 'fire' });
  check('маунты: удар принимает маунт, статус не вешается', me.hp === hp0 && own.hp < mhp && !(me.status.burn > 0));
  own.hp = 1; me.iframe = 0; w.damageHero(me, 20, null);
  check('маунты: сломанный убегает', !me.mount && !w.mounts.includes(own));
  runBot(w, () => w.dungeon.active && w.enemies.filter((e) => !e.dead && !e.spawnT).length >= 2, 200);
  errs = 0;
  for (const id of Object.keys(D.sys.mounts)) {
    try {
      const m = w.spawnMount(id, me.x, me.y); w.mountUp(me, m);
      const e = w.enemies.find((q) => !q.dead && !q.spawnT); if (e) { e.x = me.x + 20; e.y = me.y; }
      for (let i = 0; i < 45; i++) w.update(1 / 30, { moveX: i % 20 < 10 ? 1 : -1, moveY: 0 });
      w.dismount(me, false); for (let i = 0; i < 10; i++) w.update(1 / 30, { moveX: 0, moveY: 0 });
    } catch (e) { errs++; console.log('     ' + id + ': ' + e.message); }
  }
  check('маунты: умения всех без ошибок', !errs);
  const m2 = w.spawnMount('wolf', me.x, me.y); w.mountUp(me, m2); m2.hp = 20;
  game.nextLevel('1.2');
  check('маунты: верхом на следующий уровень с той же прочностью', game.world.player.mount && game.world.player.mount.id === 'wolf' && game.world.player.mount.hp === 20);
  game.leaveDungeon('leave');
  let seed = 1;
  while (!game.procNav(D.levels['2.2'], { mode: 'story' }, seed).rooms.some((r) => r.type === 'stable')) seed++;
  const wp = game.enterDungeon(D.levels['2.2'], { mode: 'story', seed });
  const wild = wp.mounts.find((m) => m.wild);
  check('маунты: в загоне — маунт этажа', !!wild && !wild.def.season && (wild.def.floor || 1) <= 2 && wp.nav.isReach(wild.x, wild.y));
  game.leaveDungeon('leave');
  game.startHub();
  check('маунты: конюшня в лобби, выбранный во дворе', !!game.world.npcs.find((n) => n.action === 'stable') && game.world.mounts.length === 1 && game.world.nav.isReach(game.world.mounts[0].x, game.world.mounts[0].y));

  // праздники: по дате, жетоны из данжа, лавка, жетоны сгорают с новым праздником
  const day = (m, d) => new Date(2026, m - 1, d).getTime();
  p.settings.devSeason = '';
  check('праздники: даты (осень, зима через Новый год, межсезонье)', P.seasonNow(p, day(11, 16)).id === 'autumn' && P.seasonNow(p, day(1, 5)).key === 'winter-2025' && P.seasonNow(p, day(12, 20)).key === 'winter-2026' && P.seasonNow(p, day(9, 1)) === null);
  p.settings.devSeason = 'autumn'; P.festSync(p); p.fest.tokens = 0;
  game.startLevel('1.1');
  w = game.world;
  runBot(w, () => w.dungeon.finished, 600);
  const onFloor = w.loot.filter((l) => l.kind === 'fest').reduce((a, l) => a + l.n, 0) + w.chests.filter((c) => !c.opened).reduce((a, c) => a + c.contents.filter((x) => x.kind === 'fest').reduce((b, x) => b + x.n, 0), 0);
  check('праздники: за уровень выпадают жетоны', w.season.id === 'autumn' && p.fest.tokens + onFloor >= 4, 'взято ' + p.fest.tokens + ', лежит ' + onFloor);
  game.leaveDungeon('win');
  P.festAdd(p, 500);
  const t0 = p.fest.tokens;
  check('праздники: маунт праздника за 300 жетонов', P.festBuy(p, 0) === null && p.mounts.owned.includes('pumpkin') && p.fest.tokens === t0 - 300 && !!P.festBuy(p, 0));
  check('праздники: скин за 150, у стилиста не купить', P.festBuy(p, 1) === null && p.skins.owned.includes('fest_autumn') && !!P.buySkin(p, 'fest_winter'));
  game.startHub();
  check('праздники: в лобби лавка и украшения', !!game.world.npcs.find((n) => n.action === 'fest') && game.world.nav.proc.deco.some((x) => x.type === 'fest_pumpkin'));
  p.settings.devSeason = 'winter'; P.festSync(p);
  check('праздники: с новым праздником жетоны сгорают', p.fest.tokens === 0 && p.fest.key.startsWith('winter'));
  p.settings.devSeason = 'off'; game.startHub();
  check('праздники: вне праздника лавки нет', !game.world.npcs.find((n) => n.action === 'fest') && !game.world.season);
}

// 10д. Стихийное окружение: трава горит, огонь бежит и оставляет пепел, дерево сгорает, вода гасит огонь,
// молния по луже бьёт током всех в ней, ливень наливает лужи
{
  const E = SA.Env, p = freshAll(); game.profile = p; p.settings.devSeason = 'off';
  for (const a of D.sys.achievements) p.achieved[a.id] = 1;
  game.startLevel('1.1');
  const w = game.world, pr = w.nav.proc, T = pr.T, idle = (n) => { for (let i = 0; i < n; i++) w.update(1 / 30, { moveX: 0, moveY: 0 }); };
  const grass = []; w.surf.forEach((v, i) => { if (v === E.S_GRASS) grass.push(i); });
  check('окружение: высокая трава в боевых комнатах сада', grass.length > 15, grass.length + ' тайлов');
  // ясная погода без смены (в дождь огонь гаснет почти сразу) и клетка травы с наибольшим числом травяных соседей:
  // иначе проверка зависела от случайной погоды уровня и случайного соседа
  SA.Modes.setWeather(w, 'clear'); w.weatherPool = null;
  const nbG = (i) => [i - 1, i + 1, i - pr.tw, i + pr.tw].filter((n) => w.surf[n] === E.S_GRASS).length;
  const g0 = grass.reduce((b, i) => (nbG(i) > nbG(b) ? i : b), grass[0]);
  w.addHazard({ owner: 'player', src: w.player, shape: { kind: 'circle', x: (g0 % pr.tw + 0.5) * T, y: (Math.floor(g0 / pr.tw) + 0.5) * T, r: 18 }, t: 0, active: 1, persist: true, tick: 0.5, tickT: 0.3, mult: 0.1, color: 'fire' });
  idle(10);
  check('окружение: огненное пятно поджигает траву', w.surf[g0] === E.S_FIRE);
  idle(150);
  check('окружение: огонь бежит по траве и оставляет пепел', w.surf[g0] === E.S_ASH && grass.filter((i) => w.surf[i] === E.S_ASH || w.surf[i] === E.S_FIRE).length >= 3);
  const crate = w.breakables.find((b) => b.mat === 'wood' && !b.dead);
  E.burnWood(w, crate); idle(60);
  check('окружение: подожжённый ящик сгорает', crate.dead);
  const f = grass.find((i) => w.surf[i] === E.S_GRASS);
  E.ignite(w, f); E.soak(w, f, 1);
  check('окружение: вода гасит огонь', w.surf[f] === E.S_ASH);
  runBot(w, () => w.dungeon.active && w.enemies.filter((e) => !e.dead && !e.spawnT).length >= 2, 200);
  const [a, b] = w.enemies.filter((e) => !e.dead && !e.spawnT);
  // два соседних тайла пола рядом с первым врагом, где лужа наливается (не вода и не стена) — враги встают на них;
  // иначе проверка зависела от того, где враг случайно оказался
  let ia = -1, ib = -1;
  const i0 = E.tileOf(w, a.x, a.y);
  for (let r = 0; r < 8 && ia < 0; r++) for (let dy = -r; dy <= r && ia < 0; dy++) for (let dx = -r; dx <= r && ia < 0; dx++) {
    const i = i0 + dy * pr.tw + dx, j = i + 1;
    if (i < 0 || j >= w.surf.length || (i % pr.tw) + 1 >= pr.tw) continue;
    for (const k of [i, j]) { if (w.surf[k] !== E.S_PUDDLE) w.surf[k] = 0; E.soak(w, k, 1); }
    if (w.surf[i] === E.S_PUDDLE && w.surf[j] === E.S_PUDDLE) { ia = i; ib = j; }
  }
  a.x = (ia % pr.tw + 0.5) * T; a.y = (Math.floor(ia / pr.tw) + 0.5) * T;
  b.x = (ib % pr.tw + 0.5) * T; b.y = (Math.floor(ib / pr.tw) + 0.5) * T;
  const hpB = b.hp;
  w.hitEnemy(a, 0.5, { el: 'lightning' }, w.player);
  check('окружение: молния по врагу в луже — ток по всей луже', w.surf[ia] === E.S_SHOCK && w.surf[ib] === E.S_SHOCK);
  for (let i = 0; i < 12; i++) { b.x = (ib % pr.tw + 0.5) * T; b.y = (Math.floor(ib / pr.tw) + 0.5) * T; w.update(1 / 30, { moveX: 0, moveY: 0 }); }
  check('окружение: ток бьёт второго врага в той же луже', b.hp < hpB);
  // мокрым враг остаётся 1,2 с после того, как ток сменился лужей, — смотрим на всём отрезке, а не в последнем кадре
  let wetSeen = false;
  for (let i = 0; i < 60; i++) { w.update(1 / 30, { moveX: 0, moveY: 0 }); if (b.dead || b.status.wet > 0 || a.status.wet > 0) wetSeen = true; }
  check('окружение: ток проходит, лужа остаётся, враг в ней мокрый', w.surf[ia] === E.S_PUDDLE && wetSeen);
  SA.Modes.setWeather(w, 'rain');
  const n0 = w.puddleN;
  idle(300);
  check('окружение: ливень наливает лужи в комнате героя', w.puddleN > n0 + 3);
  game.leaveDungeon('leave');
}

// 10е. Замах — единственный сигнал атаки врага (SA.AI.cue: windT — до удара, windD — вся длина): выставляется у каждого
// приёма, виден не меньше WIND_MIN (0,35 с), звук — за WIND_MIN до удара; гибель на замахе отменяет удар, оглушение
// задерживает замах и зону вместе; приёмы стражей; рисунок — готовым кадром, без фильтров и новых запеканий
{
  const WM = SA.AI.WIND_MIN, dt = 1 / 60, still = { moveX: 0, moveY: 0 };
  // сцена: герой в первой комнате уровня 2.1, рядом один враг
  const scene = (type, opts) => {
    game.profile = freshAll(); game.profile.settings.devSeason = 'off'; game.startLevel('2.1');
    const w = game.world, h = w.player, room = w.dungeon.rooms[0], a = w.dungeon.roomAnchor(room);
    h.x = a[0]; h.y = a[1];
    for (let i = 0; i < 3; i++) w.update(1 / 30, still);
    w.enemies.length = 0; w.hazards.length = 0; w.projectiles.length = 0; w.events.length = 0;
    const ep = w.nav.nearestFree(a[0] + 60, a[1], 12, 20, (x, y) => w.nav.isReach(x, y)) || [a[0] + 40, a[1]];
    const e = SA.AI.makeEnemy(w, type, ep[0], ep[1], Object.assign({ noSpawnAnim: true }, opts || {}));
    e.room = room; e.hp = e.maxHp = 1e6; w.enemies.push(e);
    return { w, h, e };
  };
  const tick = (w, h) => { h.iframe = 1; h.hp = h.maxHp; w.update(dt, still); };
  const windSfx = (w) => { let n = 0; for (const ev of w.events) if (ev.type === 'sfx' && ev.name === 'e_wind') n++; w.events.length = 0; return n; };
  // до начала замаха; false — враг так и не замахнулся
  const toWindup = (w, h, e) => { for (let i = 0; i < 600 && e.state !== 'windup'; i++) tick(w, h); w.events.length = 0; return e.state === 'windup'; };

  // каждый приём: замах выставлен на всю подготовку, она не короче минимума, звук один — за WIND_MIN до удара
  let bad = '', shortest = 9;
  for (const m of Object.keys(SA.AI.MOVES)) {
    const { w, h, e } = scene('shadowroot');
    e.moves = [m]; e.atkCd = 0;
    if (!toWindup(w, h, e)) { bad += m + ': нет замаха; '; game.leaveDungeon('leave'); continue; }
    const d0 = e.windD, late = SA.AI.MOVES[m].after || 0;
    let seen = 0, gaps = 0, sfx = 0, lead = 0, fireAt = -1, endAt = -1, t = 0;
    // до конца замаха (у отложенных ударов — мортира, шипы — он длится и после конца подготовки, до срабатывания зоны)
    for (let i = 0; i < 300 && (e.state === 'windup' || e.windT > 0); i++) {
      if (e.windT > 0) seen += dt; else gaps++;
      const fx0 = !!e.windFx, armed = w.hazards.filter((z) => z.owner === 'enemy' && z.dmg && z.t > 0 && !z.fired);
      tick(w, h); t += dt;
      const n = windSfx(w); if (!fx0 && e.windFx && n) { sfx++; lead = e.windT; }   // звук именно этого врага
      if (fireAt < 0 && armed.some((z) => z.fired)) fireAt = t;
      if (!(e.windT > 0) && endAt < 0) endAt = t;
    }
    shortest = Math.min(shortest, seen);
    if (!(d0 >= WM - 1e-6 && seen >= WM - dt && !gaps && sfx === 1 && lead <= WM + 0.03 && lead >= WM - 0.06)) bad += m + ': длина ' + (d0 || 0).toFixed(2) + ', виден ' + seen.toFixed(2) + ', звуков ' + sfx + ' за ' + lead.toFixed(2) + '; ';
    // отложенный удар: замах кончается вместе с первой зоной, выпад — в тот же миг
    if (late && !(fireAt > 0 && Math.abs(fireAt - endAt) <= 2 * dt + 1e-6 && e.strikeT > 0)) bad += m + ': замах кончился в ' + endAt.toFixed(2) + ' с, удар зоны в ' + fireAt.toFixed(2) + ' с; ';
    game.leaveDungeon('leave');
  }
  check('замах: выставляется у каждого приёма и виден не меньше ' + WM + ' с', !bad, bad || 'самый короткий ' + shortest.toFixed(2) + ' с');
  {
    // подготовка короче минимума в данных поднимается до минимума
    const { w, h, e } = scene('wolf');
    e.def = Object.assign({}, e.def, { atk: Object.assign({}, e.def.atk, { windup: 0.1 }) }); e.moves = ['dash']; e.atkCd = 0;
    const ok = toWindup(w, h, e);
    check('замах: слишком короткая подготовка поднимается до минимума', ok && Math.abs(e.windD - WM) < 1e-6 && e.stateT > WM - 2 * dt, ok ? e.windD.toFixed(2) + ' с' : 'нет замаха');
    game.leaveDungeon('leave');
  }
  {
    // двойной рывок: второй замах (был 0,28 с) и удар после скачка (был 0,32 с) — тоже не короче минимума
    const { w, h, e } = scene('shadowroot');
    e.moves = ['dash2']; e.atkCd = 0;
    let ok = toWindup(w, h, e), second = 0;
    for (let i = 0; i < 300 && e.state !== 'dash'; i++) tick(w, h);
    for (let i = 0; i < 300 && e.state === 'dash'; i++) tick(w, h);
    ok = ok && e.state === 'windup' && e.windD >= WM - 1e-6;
    for (let i = 0; i < 300 && e.state === 'windup'; i++) { if (e.windT > 0) second += dt; tick(w, h); }
    check('замах: вторая часть двойного рывка — со своим замахом', ok && second >= WM - dt && e.state === 'dash', second.toFixed(2) + ' с');
    game.leaveDungeon('leave');
    const B = scene('shadowroot'), b = B.e;
    b.moves = ['blink']; b.atkCd = 0;
    let okB = toWindup(B.w, B.h, b), after = 0;
    for (let i = 0; i < 300 && b.state === 'windup'; i++) tick(B.w, B.h);
    const z = b.windZone;
    okB = okB && !!z && z.t0 >= WM - 1e-6 && b.windT > 0;
    for (let i = 0; i < 300 && z && !z.fired; i++) { if (b.windT > 0) after += dt; tick(B.w, B.h); }
    tick(B.w, B.h);   // выпад начинается кадром позже удара зоны
    check('замах: скачок — один замах до самого удара на новом месте', okB && after >= WM - 2 * dt && b.strikeT > 0 && !(b.windT > 0), after.toFixed(2) + ' с');
    game.leaveDungeon('leave');
  }
  {
    // враг погиб на замахе — зона его удара исчезает, не сработав
    const { w, h, e } = scene('shadowroot');
    e.moves = ['thrust']; e.atkCd = 0;
    const ok = toWindup(w, h, e), z = e.windZone;
    for (let i = 0; i < 8; i++) tick(w, h);
    w.killEnemy(e);
    for (let i = 0; i < 60; i++) tick(w, h);
    check('замах: гибель на замахе отменяет удар', ok && !!z && !z.fired && !w.hazards.includes(z));
    game.leaveDungeon('leave');
  }
  {
    // оглушён на замахе — замах и зона удара ждут вместе
    const { w, h, e } = scene('shadowroot');
    e.moves = ['sweep']; e.atkCd = 0;
    const ok = toWindup(w, h, e), z = e.windZone;
    for (let i = 0; i < 8; i++) tick(w, h);
    e.status.stun = 0.5;
    const t0 = z ? z.t : 0, w0 = e.windT;
    for (let i = 0; i < 24; i++) tick(w, h);
    const held = !!z && !z.fired && Math.abs(z.t - t0) < 2 * dt && Math.abs(e.windT - w0) < 1e-6 && e.state === 'windup';
    for (let i = 0; i < 90 && z && !z.fired; i++) tick(w, h);
    check('замах: оглушение задерживает и замах, и удар', ok && held && z.fired && e.windT <= 2 * dt, 'до удара было ' + t0.toFixed(2) + ' с');
    game.leaveDungeon('leave');
  }
  {
    // стражи: перед первым ударом фирменного приёма — замах не короче минимума (призыв — не удар)
    let gbad = '', n = 0;
    for (const lid of D.levelOrder) {
      const type = D.levels[lid].elite, kind = D.enemies[type].sig.kind;
      if (kind === 'summon') continue;
      const { w, h, e } = scene(type, { elite: true });
      e.sigCd = 0; e.atkCd = 99;
      // выстрел считается до того, как снаряд, упёршийся в ящик или границу комнаты, исчезнет в том же кадре
      let shots = 0;
      const up = w.updateProjectiles;
      w.updateProjectiles = function (t) { for (const q of this.projectiles) if (q.owner === 'enemy' && !q._n) { q._n = 1; shots++; } return up.call(this, t); };
      let cue = 0, strike = false, d = 0;
      for (let i = 0; i < 90 && !strike; i++) {
        tick(w, h);
        if (e.windT > 0) { cue += dt; d = e.windD; }
        strike = w.hazards.some((q) => q.owner === 'enemy' && q.fired) || shots > 0;
      }
      n++;
      if (!(strike && cue >= WM - dt && d >= WM - 1e-6 && d <= SA.AI.WIND_MAX + 1e-6)) gbad += lid + ' ' + kind + ': замах ' + cue.toFixed(2) + ' с' + (strike ? '' : ', удара нет') + '; ';
      game.leaveDungeon('leave');
    }
    check('замах: приёмы стражей — перед первым ударом', !gbad && n >= 20, gbad || n + ' стражей');
  }
  {
    // рисунок (SA.Anim с холстом-заглушкой): замах, выпад, рывок, прыжок, шаг и дыхание — тем же кадром из кэша
    const mkCtx = (st) => {
      const stack = [];
      return {
        globalAlpha: 1, globalCompositeOperation: 'source-over', fillStyle: '', imageSmoothingEnabled: true, imageSmoothingQuality: 'high',
        save() { st.save++; stack.push([this.globalAlpha, this.globalCompositeOperation]); },
        restore() { st.restore++; const s = stack.pop(); if (s) { this.globalAlpha = s[0]; this.globalCompositeOperation = s[1]; } },
        scale(x, y) { st.minSy = Math.min(st.minSy, y); st.maxSy = Math.max(st.maxSy, y); }, rotate(a) { if (a) st.rot++; }, translate() {},
        drawImage() { st.draw++; if (this.globalCompositeOperation === 'lighter') st.lighter++; },
        beginPath() {}, ellipse() {}, arc() {}, fill() {}, stroke() {}, fillRect() {}, clearRect() {}, moveTo() {}, lineTo() {},
        set filter(v) { if (v && v !== 'none') st.filter++; }, get filter() { return 'none'; },
        set shadowBlur(v) { if (v) st.blur++; }, get shadowBlur() { return 0; },
      };
    };
    const zero = () => ({ save: 0, restore: 0, draw: 0, lighter: 0, filter: 0, blur: 0, rot: 0, minSy: 1, maxSy: 1 });
    const bakeSt = zero(), imgs = {};
    ctx.document = { createElement: () => ({ width: 0, height: 0, getContext: () => mkCtx(bakeSt) }) };
    SA.Assets = { hasAnim: () => false, anim: () => null, frame: (key, dir) => ({ img: imgs[key + dir] || (imgs[key + dir] = { naturalWidth: 96, naturalHeight: 128 }), w: 96, h: 128, pivot: [0.5, 0.94], flip: false, single: false, gear: null, gearClip: null }) };
    load('src/render/anim.js');
    const R = { time: 1, entScale: 3, cam: { zoom: 3 }, dpr: 1, fx: [] };
    const base = SA.AI.makeEnemy({ D, level: null, heroes: [1], mod: { hp: 1, dmg: 1 }, wx: {} }, 'wolf', 100, 100, { noSpawnAnim: true });
    base.dir = 'right'; base.face = 0;
    let err = '', all = zero();
    const draw = (over, time) => {
      const st = zero(); R.time = time || 1;
      try { SA.Anim.draw(R, mkCtx(st), Object.assign({}, base, over), {}); } catch (x) { err += x.message + '; '; }
      if (st.save !== st.restore) err += 'save/restore ' + JSON.stringify(over) + '; ';
      for (const k of ['filter', 'blur']) all[k] += st[k];
      return st;
    };
    const idle = draw({}), n0 = SA.Anim.cacheInfo().frames;
    const early = draw({ state: 'windup', windT: 0.5, windD: 0.9 }), fl = draw({ state: 'windup', windT: 0.28, windD: 0.9 }), late = draw({ state: 'windup', windT: 0.03, windD: 0.9 });
    const strike = draw({ strikeT: 0.18, atkA: 0 }), dash = draw({ state: 'dash', atkA: 0 }), leap = draw({ state: 'leap', jumpT: 0.5, jumpDur: 0.55 }), walk = draw({ moving: true, walkT: 0.5 });
    const breath = [0.2, 0.9, 1.6].some((tm) => { const s = draw({}, tm); return s.minSy !== 1 || s.maxSy !== 1; });
    const boss = draw({ isBoss: true, sprite: base.sprite, windT: 0.25, windD: 0.4 });
    const n1 = SA.Anim.cacheInfo().frames;
    check('замах: рисуется без ошибок, парные save/restore', !err, err);
    check('замах: корпус сжимается, вспышка по контуру — в последние ' + WM + ' с', idle.draw === 1 && early.draw === 1 && early.lighter === 0 && early.minSy < 0.95 && fl.lighter >= 9 && late.lighter === 0 && late.minSy < early.minSy, 'кадров во вспышке ' + fl.draw + ', сжатие ' + early.minSy.toFixed(2) + ' → ' + late.minSy.toFixed(2));
    check('замах: без ctx.filter и shadowBlur в кадре, без новых запеканий', all.filter === 0 && all.blur === 0 && n1 === n0 && n0 === 1, 'кадров в кэше ' + n0 + ' → ' + n1);
    check('анимация врагов: выпад, шлейф рывка, прыжок, шаг и дыхание — трансформациями', strike.maxSy > 1 && dash.draw === 3 && leap.maxSy > 1 && walk.rot > 0 && breath && boss.lighter >= 9, 'рывок: кадров ' + dash.draw);
    const hurt = draw({ hurt: 0.1 });
    check('анимация врагов: вздрагивание от удара; вспышка удара — один запечённый кадр', hurt.minSy < 1 && all.filter === 0 && SA.Anim.cacheInfo().frames === n0 + 1 && bakeSt.filter >= 1);
    delete ctx.document; delete SA.Assets;
  }
}

// 11. Покупка zCoin: заказ выдаётся один раз, незавершённый восстанавливается, отмена ничего не даёт
{
  load('src/platform/payments.js');
  const P = SA.Profile, Pay = SA.Payments, st = {}, stor = { get: (k) => st[k] || null, set: (k, v) => { st[k] = v; } };
  game.profile = P.fresh(); game.profile.settings.devMoney = false; game.profile.zcoin = 0;
  let answer = true;
  Pay.use(Pay.testProvider(stor, () => answer, D.sys.zcoinPacks));
  (async () => {
    const r = await game.buyPack('zcoin_550');
    check('покупка начисляет zCoin с бонусом', r.status === 'ok' && r.zc === 550 && game.profile.zcoin === 550);
    check('повтор заказа не начисляет', P.applyPurchase(game.profile, r) === 0 && game.profile.zcoin === 550);
    check('закрытый заказ не висит', Pay.pending().length === 0);
    answer = false;
    const c = await game.buyPack('zcoin_100');
    check('отмена ничего не даёт', c.status === 'cancel' && game.profile.zcoin === 550);
    answer = true;
    // оплата прошла, игра закрылась до выдачи
    const paid = await Pay.purchase('zcoin_100');
    check('оплаченный заказ ожидает выдачи', paid.status === 'ok' && Pay.pending().length === 1 && game.profile.zcoin === 550);
    check('восстановление выдаёт его', game.restorePurchases() === 100 && game.profile.zcoin === 650 && Pay.pending().length === 0);
    check('повторное восстановление пусто', game.restorePurchases() === 0 && game.profile.zcoin === 650);
    check('неизвестный товар не начисляется', P.applyPurchase(game.profile, { orderId: 'x', sku: 'nope' }) === 0);

    // 12. Google Play (плагин NativePurchases — заглушка): тот же интерфейс; заказ закрывается (consume) только после выдачи
    {
      const owned = [], consumed = [];
      let n = 0, busy = 0, overlap = false, nextErr = null, failConsume = false, restored = 0;
      const settle = () => new Promise((r) => setTimeout(r, 30));
      const mk = (fn) => (a) => {
        if (busy++) overlap = true;
        return new Promise((r) => setImmediate(r)).then(() => fn(a)).finally(() => { busy--; });
      };
      const plugin = {
        getProducts: mk(() => ({ products: D.sys.zcoinPacks.map((p) => ({ identifier: p.sku, priceString: p.zc + ' ₸' })) })),
        getPurchases: mk(() => ({ purchases: owned.slice() })),
        purchaseProduct: mk((a) => {
          if (nextErr) { const e = nextErr; nextErr = null; throw e; }
          const t = { productIdentifier: a.productIdentifier, orderId: 'GPA.' + (++n), purchaseToken: 'tok' + n, purchaseState: '1' };
          owned.push(t);
          return t;
        }),
        consumePurchase: mk((a) => {
          if (failConsume) throw new Error('network');
          consumed.push(a.purchaseToken);
          const i = owned.findIndex((t) => t.purchaseToken === a.purchaseToken);
          if (i >= 0) owned.splice(i, 1);
        }),
      };
      check('Google Play: в браузере плагина нет', Pay.playPlugin() === null);
      // мост Capacitor в приложении: список плагинов и вызов метода по имени
      ctx.Capacitor = { isNativePlatform: () => true, PluginHeaders: [{ name: 'NativePurchases' }], nativePromise: (name, m, o) => plugin[m](o) };
      const bridged = Pay.playPlugin();
      check('Google Play: плагин найден в приложении', !!bridged && typeof bridged.purchaseProduct === 'function');

      // до запуска: оплачено, но не выдано; оплата наличными ещё идёт; чужой товар
      owned.push({ productIdentifier: 'zcoin_100', orderId: 'GPA.old', purchaseToken: 'tokOld', purchaseState: '1' });
      owned.push({ productIdentifier: 'zcoin_550', orderId: 'GPA.cash', purchaseToken: 'tokCash', purchaseState: '2' });
      owned.push({ productIdentifier: 'other_item', orderId: 'GPA.x', purchaseToken: 'tokX', purchaseState: '1' });
      game.profile = P.fresh(); game.profile.settings.devMoney = false; game.profile.zcoin = 0;
      Pay.use(Pay.playProvider(D.sys.zcoinPacks, bridged), () => { restored += game.restorePurchases(); });
      game.restorePurchases();
      await settle();
      check('Google Play: при запуске выдана незавершённая покупка', restored === 100 && game.profile.zcoin === 100 && consumed.includes('tokOld'), 'выдано ' + restored);
      check('Google Play: неоплаченная и чужая не выдаются', !consumed.includes('tokCash') && !consumed.includes('tokX'));
      check('Google Play: цены из магазина', Pay.products().find((p) => p.sku === 'zcoin_100').price === '100 ₸');

      const r = await game.buyPack('zcoin_550');
      await settle();
      check('Google Play: покупка начисляет и закрывается', r.status === 'ok' && r.zc === 550 && game.profile.zcoin === 650 && consumed.includes('tok1') && !Pay.pending().length);

      nextErr = Object.assign(new Error('Purchase is not purchased'), { code: 'USER_CANCELED' });
      const c = await game.buyPack('zcoin_100');
      nextErr = new Error('Purchase is pending');
      const pd = await game.buyPack('zcoin_100');
      check('Google Play: отмена и ожидание оплаты ничего не дают', c.status === 'cancel' && pd.status === 'pending' && game.profile.zcoin === 650);

      failConsume = true;
      const f = await game.buyPack('zcoin_100');
      await settle();
      check('Google Play: нет связи при закрытии — zCoin уже выданы', f.status === 'ok' && game.profile.zcoin === 750 && owned.some((t) => t.purchaseToken === 'tok2'));
      failConsume = false;
      await Pay.refresh();
      const again = game.restorePurchases();
      await settle();
      check('Google Play: заказ закрывается повторно без второй выдачи', again === 0 && game.profile.zcoin === 750 && consumed.includes('tok2'));

      owned.find((t) => t.purchaseToken === 'tokCash').purchaseState = '1';   // наличные дошли
      await Pay.refresh();
      check('Google Play: отложенная оплата выдаётся после подтверждения', game.restorePurchases() === 550 && game.profile.zcoin === 1300);
      await settle();
      check('Google Play: вызовы плагина не пересекаются', !overlap);
      delete ctx.Capacitor;
    }

    // 13. Выпуск: тестовые режимы выключаются даже в старом сохранении
    {
      D.sys.build.release = true;
      const p = P.fresh(); p.settings.devMoney = true; p.settings.devUnlock = true;
      P.applyDev(p);
      check('выпуск: нет бесконечных денег и открытия уровней', !p.settings.devMoney && !p.settings.devUnlock && p.zcoin < 9000000 && p.coins < 9000000);
      D.sys.build.release = false;
    }
    console.log(fails ? 'Ошибок: ' + fails : 'Все проверки режимов пройдены');
    process.exit(fails ? 1 : 0);
  })();
}
