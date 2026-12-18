// Эталон паритета рендера, часть 3: главный рендер и дополнения (src/render/renderer.js, src/render/extras.js) — целые кадры игры.
// В node запускаются настоящие ядро (src/core, без coop.js), рендер (assets, tiles, anim, weaponfx, renderer, extras, icons) и данные
// с подставным canvas (../SkyArc.Tests/fake_canvas.js). Каждый сценарий — игра по сценарию: профиль, сцены (лобби, город, уровни,
// Бездна, «Только боссы», испытание недели), кадры с вводом бота (ходьба, бой, прицел), телепорты, погода, маунты, поверхности.
// Журнал canvas разбит по кадрам (Renderer.render): в эталоне — свёртка всего журнала, свёртка и число строк каждого кадра, первые строки.
// После каждого кадра в журнал пишется строка данных «# f=…» (положение героя, число врагов, снарядов, вызовов Math.random…) —
// при расхождении по ней видно, разошлось ли ядро или сам рендер. Проверяющая сторона — ParityRenderMain.cs (команда renderer).
//   node parity_render_main_gen.js            пересчитать эталон parity_render_main.json
//   node parity_render_main_gen.js --dump N   полный журнал сценария N → parity_render_main.dump.N.log
//   node parity_render_main_gen.js --list     список сценариев
//   node parity_render_main_gen.js --coverage [N]  какие участки renderer.js / extras.js сценарии не выполнили
process.env.TZ = 'UTC';
const fs = require('fs'), path = require('path'), crypto = require('crypto');
const L = require('./render_parity_lib.js');

const CORE = ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses',
  'dungeon', 'companion', 'game', 'guide', 'tour'];
const RENDER = ['src/render/assets.js', 'src/render/tiles.js', 'src/render/anim.js', 'src/render/weaponfx.js', 'src/render/renderer.js', 'src/render/extras.js', 'src/ui/icons.js'];

// Число для строк данных: 3 знака, как Ctx.N (журнал), — мелкие расхождения sin/cos в ядре (1e-12) строку не меняют.
const N = require('../SkyArc.Tests/fake_canvas.js').N;
const NOW0 = 1700000000000;   // часы сценария: NOW0 + now (стоят; от них зависят зёрна карт уровней)

// ---------- профили (JSON уходит в эталон; C# читает его через ProfileData.FromJObject) ----------
function makeProfile(SA, D, o, now) {
  const P = SA.Profile, p = P.fresh();
  for (let i = 0; i < (o.cleared || 0); i++) { p.cleared[D.levelOrder[i]] = { count: 1, best: 30 + i }; p.tiers[D.levelOrder[i]] = 3; }
  p.stats.runs = o.runs || 0;
  p.coins = 5000; p.zcoin = 50;
  p.tutorialDone = true;
  if (o.heroes) p.ownedHeroes = o.heroes.slice();
  if (o.hero) { p.activeHero = o.hero; if (!p.ownedHeroes.includes(o.hero)) p.ownedHeroes.push(o.hero); }
  if (o.party) p.party = o.party.slice();
  if (o.pet) { p.pets[o.pet] = { lvl: o.petLvl || 3 }; p.activePet = o.pet; }
  if (o.mounts) { p.mounts.owned = o.mounts.slice(); p.mounts.active = o.mounts[0]; }
  p.settings.devSeason = o.season || 'off';
  if (o.showDamage === false) p.settings.showDamage = false;
  if (o.textScale) p.settings.textScale = o.textScale;
  if (o.saver) p.settings.saver = true;
  if (o.aim) p.settings.aimMode = 'manual';
  if (o.garden) {
    p.garden.open = 4;
    const seeds = Object.keys(D.seeds);
    p.garden.plots[0] = { seed: seeds[0], at: now - 60000 * 3, watered: true };
    p.garden.plots[1] = { seed: seeds[1], at: now - 60000 * 6000, watered: false };
    p.garden.plots[2] = { seed: seeds[4 % seeds.length], at: now - 1000, watered: false };
    p.garden.plots[3] = { seed: seeds[3 % seeds.length], at: now - 60000 * 40, watered: true };
  }
  return JSON.stringify(p);
}

// ---------- бот: ввод игрока за кадр (то же делает ParityRenderMain.Bot) ----------
function blankInput() {
  return { moveX: 0, moveY: 0, attack: false, swap: false, interactHeld: false, dodge: false, skill: false, ult: false, potion: false, interact: false, attackPress: false,
    clickX: null, clickY: null, aimX: null, aimY: null, aimDir: null };
}
// fight — к ближайшему врагу с атакой (нет врагов — по стрелке цели), навык, ульта, кувырок, зелье, взаимодействие по таймеру;
// slay — то же и каждые 12 кадров мощный удар (hitEnemy ×40) по ближайшему: враги и боссы гибнут, комнаты зачищаются;
// aim — fight с ручным прицелом мышью (aimX/aimY = toWorld(мышь)).
function bot(w, r, f, kind, a, b, mouse) {
  const inp = blankInput(), p = w.player;
  if (kind === 'walk') { inp.moveX = a; inp.moveY = b; return inp; }
  if (kind === 'idle') return inp;
  let best = null, bd = Infinity;
  for (const e of w.enemies) {
    if (e.dead || e.spawnT > 0 || e.hidden) continue;
    const dx = e.x - p.x, dy = e.y - p.y, d2 = dx * dx + dy * dy;
    if (d2 < bd) { bd = d2; best = e; }
  }
  if (best) {
    const d = Math.sqrt(bd);
    if (d > 40) { inp.moveX = (best.x - p.x) / d; inp.moveY = (best.y - p.y) / d; }
    inp.attack = true;
    if (kind === 'slay' && f % 12 === 6) w.hitEnemy(best, 40, {}, p);
  } else {
    const dir = w.dungeon ? w.dungeon.objectiveDir() : null;
    if (dir) { inp.moveX = dir[0]; inp.moveY = dir[1]; }
    inp.attack = f % 2 === 0;
  }
  inp.skill = f % 97 === 40; inp.ult = f % 211 === 150; inp.dodge = f % 173 === 90;
  inp.potion = p.hp < p.maxHp * 0.35 && f % 50 === 0;
  inp.interact = f % 45 === 20;
  if (kind === 'aim' && mouse) { const q = r.toWorld(mouse.x, mouse.y); inp.aimX = q[0]; inp.aimY = q[1]; }
  return inp;
}

// ---------- сценарии ----------
const SCEN = [];
const sc = (name, prof, ops, o) => SCEN.push(Object.assign({ name, prof, ops, vw: 1280, vh: 720, dpr: 1, rngSeed: 4242 + SCEN.length, now: SCEN.length * 7777777 }, o || {}));
const PHONE = { vw: 812, vh: 375, dpr: 2 };
const HEROES = ['hunter', 'fox', 'angel', 'siren', 'werewolf', 'golem', 'griffin', 'medusa', 'witch', 'lizard'];
const PETS = ['grove', 'moonfox', 'spark', 'droplet', 'ember', 'owl', 'moth', 'dragon'];
const ALL = { cleared: 25, runs: 9 };
const P = (o) => Object.assign({}, ALL, o);

sc('заставка без мира', {}, [['frames', 3, 'idle'], ['hub'], ['frames', 2, 'idle']]);
sc('лобби: новичок', { cleared: 0 }, [['hub'], ['frames', 40, 'walk', 1, 0.3], ['frames', 20, 'walk', -0.5, 1]]);
sc('лобби: осень, сад, питомец, маунты, иконки маунтов', P({ season: 'autumn', pet: 'moonfox', mounts: ['boar', 'disc'], garden: true, heroes: ['hunter', 'fox', 'golem'], hero: 'fox' }),
  [['hub'], ['mountIcons'], ['frames', 20, 'walk', 0.6, -0.8], ['kit'], ['freeMount', 'pumpkin'], ['freeMount', 'sled'], ['freeMount', 'disc'], ['freeMount', 'sakura'], ['freeMount', 'carpet'], ['freeMount', 'walker'],
    ['frames', 30, 'walk', -1, 0.2], ['mount', 'wolf'], ['frames', 30, 'walk', 0.3, 1], ['tpNpc', 'plot0'], ['frames', 30, 'idle'], ['tpNpc', 'plot2'], ['frames', 20, 'walk', 0.2, 0.1]]);
sc('лобби: зима, телефон, грядки', P({ season: 'winter', pet: 'spark', mounts: ['sakura'], garden: true, textScale: 1.3 }),
  [['hub'], ['frames', 30, 'walk', 0.8, 0.8], ['tpNpc', 'plot1'], ['frames', 20, 'idle'], ['tpNpc', 'crystal'], ['frames', 20, 'idle'], ['tpNpc', 'altar'], ['frames', 15, 'idle']], PHONE);
sc('лобби: весна и лето, постаменты', P({ season: 'spring', pet: 'dragon', mounts: ['carpet'], heroes: ['hunter', 'siren'] }),
  [['hub'], ['mount', 'carpet'], ['frames', 30, 'walk', -0.7, -0.4], ['tpNpc', 'hero_fox'], ['frames', 20, 'idle'], ['tpNpc', 'hero_siren'], ['frames', 10, 'idle'],
    ['season', 'summer'], ['hub'], ['frames', 30, 'walk', 0.4, 0.9], ['tpNpc', 'townDoor'], ['frames', 20, 'idle'], ['tpNpc', 'fest'], ['frames', 20, 'idle'], ['tpNpc', 'stable'], ['frames', 10, 'idle'], ['tpNpc', 'luck'], ['frames', 20, 'idle']]);
for (const q of ['crates', 'garden', 'cook', 'letters', 'catch', 'lamps', 'q_grove']) {
  sc('лобби и город: задание ' + q, P({ pet: 'owl', season: q === 'crates' ? 'autumn' : 'off' }),
    [['hub'], ['quest', q], ['frames', 30, 'walk', 1, 0], ['frames', 30, 'walk', -1, 0.5], ['scene', 'town'], ['frames', 40, 'walk', 0.5, -1], ['scene', 'lobby'], ['frames', 20, 'walk', 0, 1]],
    q === 'letters' ? PHONE : {});
}
sc('город', P({ season: 'autumn', pet: 'owl', heroes: ['hunter', 'witch'], party: ['witch'] }), [['hub'], ['scene', 'town'], ['frames', 50, 'walk', 0.9, -0.2], ['scene', 'lobby'], ['frames', 10, 'idle']]);
sc('город: телефон', { cleared: 6, runs: 2, season: 'off' }, [['hub'], ['scene', 'town'], ['frames', 40, 'walk', -0.6, 0.7]], PHONE);
// бой на этажах: комнаты, двери, станции, ловушки, поверхности, лут, сундуки, разбитые враги
const FLOOR_LV = ['1.2', '2.3', '3.1', '4.4', '5.2', '1.4', '3.4', '5.5'];
FLOOR_LV.forEach((lid, k) => {
  sc('уровень ' + lid + ': комнаты, станции и бой', P({ pet: PETS[k % PETS.length], hero: HEROES[(k * 3) % 10], heroes: ['hunter', 'fox', 'angel'], party: k % 3 === 0 ? ['angel'] : [], season: k === 2 ? 'winter' : 'off' }),
    [['level', lid, 1], ['frames', 30, 'fight'], ['tp', 'combat', 0], ['frames', 180, 'slay'], ['surf'], ['frames', 60, 'slay'], ['kit'], ['frames', 2, 'idle'], ['reveal'], ['frames', 10, 'fight'], ['tp', 'special', 'forge'], ['frames', 20, 'fight'],
      ['tp', 'special', 'shop'], ['frames', 20, 'fight'], ['tp', 'special', 'event'], ['frames', 20, 'fight'], ['tp', 'special', 'camp'], ['frames', 20, 'fight'],
      ['tp', 'special', 'stable'], ['frames', 20, 'fight'], ['tp', 'special', 'statue'], ['frames', 15, 'fight'], ['tp', 'special', 'merchant'], ['frames', 15, 'fight'],
      ['tp', 'special', 'chest'], ['frames', 20, 'fight'], ['tp', 'special', 'trial'], ['frames', 20, 'fight'], ['tp', 'special', 'secret'], ['frames', 20, 'fight'],
      ['tp', 'combat', 1], ['frames', 160, 'slay'], ['fx'], ['frames', 30, 'fight'], ['tp', 'combat', 2], ['frames', 120, 'slay']],
    k === 5 ? PHONE : {});
});
// босс и механизмы арены каждого из 25 уровней (до смерти босса: награда, порталы)
const LEVELS = ['1.1', '1.2', '1.3', '1.4', '1.5', '2.1', '2.2', '2.3', '2.4', '2.5', '3.1', '3.2', '3.3', '3.4', '3.5', '4.1', '4.2', '4.3', '4.4', '4.5', '5.1', '5.2', '5.3', '5.4', '5.5'];
LEVELS.forEach((lid, k) => {
  sc('босс ' + lid + ' и арена', P({ hero: HEROES[k % 10], pet: PETS[(k + 3) % PETS.length], heroes: ['hunter'], party: k % 5 === 2 ? ['hunter'] : [] }),
    [['level', lid, k % 4 === 1 ? 2 : 1], ['frames', 10, 'idle'], ['clear'], ['tp', 'boss'], ['frames', 200, 'fight'], ['frames', 160, 'slay'], ['frames', 50, 'fight'], ['hurt', 0.2], ['frames', 20, 'fight']].concat(k % 8 === 3 ? [['kit'], ['frames', 2, 'idle']] : []),
    k % 6 === 4 ? PHONE : {});
});
sc('погода: дождь, туман, пепел…', P({}),
  [['level', '3.3', 1], ['weather', 'rain'], ['frames', 40, 'fight'], ['weather', 'fog'], ['tp', 'combat', 0], ['frames', 60, 'slay'], ['weather', 'ashstorm'], ['frames', 40, 'fight'],
    ['weather', 'wind'], ['frames', 30, 'fight'], ['weather', 'petals'], ['frames', 30, 'fight'], ['weather', 'heat'], ['frames', 20, 'fight'], ['weather', 'eclipse'], ['frames', 20, 'fight'],
    ['weather', 'stars'], ['frames', 10, 'fight'], ['weather', 'moon'], ['frames', 10, 'fight'], ['weather', 'storm'], ['surf'], ['frames', 40, 'fight'], ['weather', 'clear'], ['frames', 10, 'fight']]);
sc('погода на телефоне', P({}), [['level', '2.1', 1], ['weather', 'fog'], ['frames', 40, 'fight'], ['weather', 'storm'], ['frames', 40, 'fight']], PHONE);
sc('неделя: тьма, элита', P({ hero: 'hunter' }), [['weekly', ['dark', 'elite']], ['frames', 30, 'fight'], ['tp', 'combat', 0], ['frames', 160, 'slay'], ['surf'], ['frames', 40, 'slay'], ['tp', 'combat', 1], ['frames', 100, 'slay']]);
sc('неделя: тьма на телефоне', P({ hero: 'witch' }), [['weekly', ['dark', 'speed']], ['tp', 'combat', 0], ['frames', 120, 'slay']], PHONE);
sc('Бездна', P({ pet: 'ember' }), [['abyss'], ['frames', 40, 'fight'], ['tp', 'combat', 0], ['frames', 160, 'slay'], ['tp', 'combat', 1], ['frames', 120, 'slay']]);
sc('Только боссы', P({}), [['rush'], ['frames', 20, 'idle'], ['clear'], ['tp', 'boss'], ['frames', 200, 'slay'], ['frames', 60, 'fight']]);
sc('верхом в бою, прицел мышью', P({ mounts: ['hound'], aim: true }),
  [['level', '2.2', 1], ['frames', 10, 'aim'], ['mouse', 900, 300], ['mount', 'hound'], ['frames', 40, 'aim'], ['tp', 'combat', 0], ['frames', 100, 'aim'], ['mouse', 200, 600], ['frames', 60, 'aim'],
    ['mouse', 640, 360], ['frames', 20, 'aim'], ['hurtMount', 0.2], ['kit'], ['frames', 10, 'aim']]);
sc('верхом: все маунты в данже', P({ mounts: ['boar'], hero: 'golem' }),
  [['level', '1.3', 1], ['mount', 'disc'], ['frames', 20, 'fight'], ['dismount'], ['mount', 'pumpkin'], ['frames', 20, 'fight'], ['dismount'], ['mount', 'sled'], ['frames', 20, 'fight'],
    ['dismount'], ['mount', 'sakura'], ['frames', 20, 'fight'], ['dismount'], ['mount', 'shellcrab'], ['tp', 'combat', 0], ['frames', 80, 'slay']]);
sc('без чисел урона, экономия, крупный текст', P({ showDamage: false, saver: true, textScale: 1.5 }), [['level', '4.1', 1], ['tp', 'combat', 0], ['frames', 120, 'slay'], ['fx'], ['frames', 20, 'fight']]);
sc('все вспышки и числа', P({ hero: 'fox' }), [['level', '2.4', 1], ['tp', 'combat', 0], ['frames', 30, 'fight'], ['fx'], ['decoy'], ['bomb'], ['frames', 40, 'fight'], ['fx'], ['frames', 30, 'slay']]);
sc('сетка проходимости (nav.debug)', P({}), [['level', '1.1', 1], ['navDebug', true], ['frames', 2, 'idle'], ['navDebug', false], ['frames', 2, 'idle']]);
sc('смена размера окна', { cleared: 8, runs: 3 }, [['hub'], ['frames', 10, 'walk', 1, 1], ['view', 812, 375, 2], ['frames', 10, 'walk', -1, 0], ['view', 1600, 900, 1.5], ['frames', 10, 'idle'],
  ['view', 4000, 400, 1], ['frames', 10, 'idle'], ['view', 400, 4000, 1], ['frames', 5, 'idle'], ['view', 640, 480, 0], ['frames', 5, 'idle'], ['level', '1.1', 1], ['frames', 30, 'fight'], ['view', 1280, 720, 3], ['frames', 10, 'fight']]);

// ---------- набор отрисовок без игры (kit): виды объектов, которые бой по сценарию даёт редко или не даёт ----------
// Списки мира на время подменяются своими объектами, вызываются сами функции рендера, потом всё возвращается.
// То же делает ParityRenderMain.Kit.
function kit(SA, D, w, r) {
  const p = w.player, x = p.x, y = p.y, g = r.screen, t = r.time, X = SA.RenderExtras;
  const save = { npcs: w.npcs, chests: w.chests, portals: w.portals, props: w.props, loot: w.loot, projectiles: w.projectiles, hazards: w.hazards, turrets: w.turrets, arena: w.arena, season: w.season };
  // 1) станции всех видов, сундуки, порталы, кнопка с удержанием, турель, заряд героя
  const ST = [['vending', null, false, [{ sold: false }], 0.5], ['vending', null, false, [{ sold: true }], 0], ['forge', null, false, null, 0], ['godstatue', null, false, null, 0], ['godstatue', null, true, null, 0],
    ['seal', null, false, null, 0], ['stall', null, true, null, 0], ['stablepost', null, false, null, 0], ['stablepen', null, false, null, 0], ['fest_autumn', null, false, null, 0],
    ['ev_fortune', 'fortune', true, null, 0], ['ev_slots', 'slots', true, null, 0], ['ev_alchemist', 'alchemist', false, null, 0], ['ev_traveler', 'traveler', false, null, 0], ['ev_camp', 'camp', false, null, 0]];
  w.npcs = ST.map((q, i) => {
    const n = { kind: 'npc', id: 'kit' + i, station: q[0], name: 'S' + i, x: x + (i % 5) * 60 - 120, y: y - 70 + Math.floor(i / 5) * 50 };
    if (q[1]) n.event = q[1]; if (q[2]) n.used = true; if (q[3]) n.stock = q[3]; if (q[4]) n.pop = q[4]; if (q[0] === 'forge') n.heat = 0.5;
    return n;
  });
  w.chests = [{ kind: 'chest', x, y: y + 40, rare: true, opened: false, openT: 0 }, { kind: 'chest', x: x + 30, y: y + 40, opened: true, openT: 0.1 }, { kind: 'chest', x: x - 30, y: y + 40, stash: true, opened: false, openT: 0 }];
  w.portals = [{ kind: 'portal', x: x + 60, y: y + 20, next: '1.2', label: 'L' }, { kind: 'portal', x: x - 60, y: y + 20 }];
  w.props = [{ kind: 'prop', type: 'button', x, y: y + 70, hold: 2, holdT: 1, icon: '🔧' }];
  w.turrets = [{ x: x + 80, y: y - 30, t: 5, el: 'fire' }];
  const ct = p.chargeT; p.chargeT = 0.5;
  r.drawEntities(g, w);
  p.chargeT = ct;
  X.drawHeroMarks(g, { x, y, h: 52, shieldHp: 5, carry: true, swapT: 0.3, status: { burn: 1, poison: 1, slow: 1, shock: 1, curse: 1 } }, t);
  w.npcs = save.npcs; w.chests = save.chests; w.portals = save.portals; w.props = save.props; w.turrets = save.turrets;
  // 2) добыча всех видов при разных праздниках
  const first = (o, f) => Object.keys(o).find((k) => !f || f(o[k], k));
  const ids = [first(D.weapons, (d) => d.rarity === 'common'), first(D.weapons, (d) => d.rarity !== 'common'), first(D.armor), first(D.pickups), first(D.materials), first(D.seeds), first(D.consumables), 'zzz'];
  const loot = [{ kind: 'orb_e' }, { kind: 'orb_h' }, { kind: 'fest' }, { kind: 'coin' }].concat(ids.map((id) => ({ kind: 'item', id })));
  loot.forEach((l, i) => { l.x = x - 100 + i * 18; l.y = y + 30; l.x0 = x; l.y0 = y; l.tx = l.x; l.ty = l.y; l.t = i === 3 ? 0.1 : 1; l.pop = 0.35; l.age = i; });
  w.loot = loot;
  for (const sid of [null, 'autumn', 'winter', 'spring', 'summer']) { w.season = sid ? { id: sid, key: sid + '-k', def: D.sys.seasons[sid] } : null; r.drawLoot(g, w); }
  w.loot = save.loot; w.season = save.season;
  // 3) снаряды всех видов (и метаемое оружие)
  const PK = ['bow', 'arrow2', 'petal', 'crescent', 'rock', 'wisp', 'mbolt', 'sorb', 'shard', 'sword', 'dagger', 'spear', 'mace', 'hammer', 'orb'];
  const thrownId = first(D.weapons, (d, k) => !!SA.UIIcons.iconFor(k));
  const pr = PK.map((k, i) => ({ kind: k, x: x - 140 + i * 20, y: y - 40, vx: 100 - i * 13, vy: 30 + i * 7, r: 4, color: '#ffd23f', owner: i % 2 ? 'enemy' : 'player', born: 0.5, el: i % 3 ? 'fire' : null }));
  pr.push({ kind: 'javelin', x, y: y - 60, vx: 80, vy: -20, r: 4, color: '#fff', owner: 'player', born: 0.2, el: null, icon: thrownId });
  pr.push({ kind: 'dagger', x: x + 20, y: y - 60, vx: -80, vy: 20, r: 4, color: '#fff', owner: 'player', born: 0.2, el: 'dark', icon: thrownId });
  w.projectiles = pr;
  for (let k = 0; k < 3; k++) { for (const q of pr) { q.x += q.vx / 60; q.y += q.vy / 60; } r.drawProjectiles(g, w); }
  w.projectiles = save.projectiles;
  // 4) зоны: все фигуры, свои и вражеские, сигнал, след, воронка, луч, волна, все цвета
  const COL = ['purple', 'pink', 'green', 'fire', 'blue', 'red'];
  const shapes = [{ kind: 'circle', x, y, r: 30 }, { kind: 'ring', x, y, r1: 20, r2: 40, gapA: 1, gapW: 0.8 }, { kind: 'ring', x, y, r1: 20, r2: 40 }, { kind: 'cone', x, y, r: 50, a: 0.3, w: 1.2 },
    { kind: 'arc', x, y, r: 45, a: 2, w: 0.9 }, { kind: 'line', x, y, a: -0.7, len: 90, w: 18 }];
  const hz = [];
  shapes.forEach((sh, i) => {
    const c = COL[i % COL.length];
    hz.push({ owner: 'player', color: c, shape: sh, t: 0.5, t0: 1 }, { owner: 'player', color: c, shape: sh, t: 0, persist: true }, { owner: 'enemy', color: c, shape: sh, t: 0, dmg: 5, active: 0.1 },
      { owner: 'enemy', color: c, shape: sh, t: 0.4, t0: 1 }, { owner: 'player', color: c, shape: sh, t: 0.3 }, { owner: 'enemy', color: c, shape: sh, t: 0, dmg: 0, active: 0 });
  });
  hz.push({ owner: 'player', color: 'purple', shape: { kind: 'circle', x, y, r: 50 }, t: 0, vortex: true, persist: true },
    { owner: 'enemy', color: 'pink', shape: { kind: 'line', x, y, a: 0.4, len: 120, w: 16 }, t: 0, beam: true },
    { owner: 'enemy', color: 'blue', shape: { kind: 'ring', x, y, r1: 30, r2: 44 }, t: 0, wave: true });
  w.hazards = hz;
  r.drawHazards(r.g, w);
  w.hazards = save.hazards;
  // 5) механизмы арены всех видов: выключенные и включённые
  const room = w.dungeon ? w.dungeon.bossRoom : null;
  for (const v of [0, 1]) {
    const b = { x: x + 10, y: y + 10, r: 20, h: 60, face: 0.5, front: v, phase: v ? 5 : 1 };
    const mk = (type, i, o) => Object.assign({ kind: 'arena', type, x: x - 150 + (i % 8) * 40, y: y - 60 + Math.floor(i / 8) * 50, r: 14, h: 30, flash: v ? 0.2 : 0 }, o || {});
    const fl = [['arc'], ['wet', { charged: v }], ['freelane', { ang: 0.4, len: 120, w: 30 }], ['pollen', { r: 26 }], ['rootmark', { r: 22 }], ['truetrail', { ttl: 1, ttl0: 2, color: '#c9b6ff' }],
      ['lightspot', { r: 40 }], ['island', { r: 36 }], ['belt', { on: !!v, speed: 62, ang: 0.2, len: 160, w: 92 }], ['sector', { free: !!v, R: 160, ang: 1, w: 1.2, order: v ? 0 : 3 }], ['judge', { ttl: 1, ttl0: 3, order: 2 }]];
    const st = [['bud', { moving: !!v }], ['banner'], ['lantern', { lit: v, cd: 1 - v }], ['lantern', { lit: 0, cd: 0 }], ['mirror', { lit: v, cd: 1 - v }], ['mirror', { lit: 0, cd: 0 }], ['obelisk', { lit: v, safe: 60 }],
      ['valve', { prop: v ? { kind: 'prop' } : null }], ['wheel'], ['engine', { open: v }], ['pylon', { on: !!v }], ['cover', { hp: v ? 5 : 0, maxHp: 10 }], ['cover', { hp: 10, maxHp: 10 }], ['anvil', { on: !!v }],
      ['hammer', { ttl: 0.5, ttl0: 1 }], ['rune', { on: !!v, active: !!v }], ['vent', { prop: v ? { kind: 'prop' } : null }], ['column', { hp: v ? 4 : 0, maxHp: 10 }], ['column', { hp: 10, maxHp: 10 }], ['core'], ['crown'],
      ['bud', { proxy: { kind: 'enemy' }, maxHits: 3, hits: v + 1 }]];
    const objs = fl.map((q, i) => mk(q[0], i, Object.assign({ floor: true }, q[1]))).concat(st.map((q, i) => mk(q[0], i + 11, q[1])));
    w.arena = { boss: b, objects: objs, water: v ? { level: 0.5 } : null, room, lava: v ? {} : null };
    X.drawArenaFloor(r.g, w, t, r);
    for (const o of objs) if (!o.floor) X.drawArenaObj(g, o, t, w, r);
  }
  w.arena = save.arena;
  // 6) стрелка к цели (в render не вызывается) и иконки маунтов из кэша
  r.drawGuide(g, w);
  for (const id in D.sys.mounts) X.mountIconURL(id);
}

// ---------- прогон ----------
async function runScenario(scn) {
  const W = L.createWorld({ core: CORE, render: RENDER, init(W) { W.SA.UIIcons.init(W.D); W.SA.Assets.preload(W.D); } });
  const SA = W.SA, D = W.D, ctx = W.ctx;
  const NOW = NOW0 + scn.now;
  fixDate(ctx, NOW);
  SA.Profile.init(D);
  W.reset({ rngSeed: scn.rngSeed });
  // Math.random со счётчиком вызовов (строка данных кадра)
  const M = ctx.Math, orig = M.random; let calls = 0;
  // Math.hypot — настоящий V8: ядро C# считает гипотенузу так же (Core/JsMath.cs, U.Hypot); render_parity_lib подменяет его на sqrt(x²+y²)
  M.hypot = Math.hypot;
  M.random = () => { calls++; return orig(); };
  // uid со своим счётчиком (как parity_flow_gen; C# — U.ResetUid)
  let uidN = 1000;
  SA.U.uid = (p) => (p || 'u') + (uidN++).toString(36) + Math.floor(M.random() * 1e4).toString(36);
  let mouse = null;
  SA.Input = { mousePos: () => mouse };
  // setTimeout (game.js: выход из данжа через 1,4 с после поражения) — по времени игры, в начале game.update, как список
  // отложенных вызовов в C# Game.Update (в браузере — по реальному времени, то есть почти так же при 60 кадрах/с)
  const delayed = [];
  ctx.setTimeout = (fn, ms) => { delayed.push({ t: (ms || 0) / 1000, fn }); return delayed.length; };
  const runDelayed = (dt) => { for (let i = 0; i < delayed.length; i++) { const q = delayed[i]; q.t -= dt; if (q.t <= 0) { delayed.splice(i--, 1); q.fn(); } } };
  ctx.innerWidth = scn.vw; ctx.innerHeight = scn.vh; ctx.devicePixelRatio = scn.dpr; ctx.addEventListener = () => {};
  const store = {}, storage = { get: (k) => (k in store ? store[k] : null), set: (k, v) => { store[k] = v; } };
  let r = null;
  const ui = { onScene(kind, w) { r.setWorld(w); }, onEvents(evs) { for (const ev of evs) r.onEvent(ev); }, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {},
    showBlessing() {}, achievement() {}, banner() {}, boss: null };
  const game = new SA.Game(D, storage, ui);
  game.profile = JSON.parse(scn.profJson); game.festShown = false; game.world = null; game.scene = 'title';
  r = new SA.Renderer(W.newCanvas());
  const log = W.env.log, frames = [];
  let fstart = 0, fi = 0;
  const auto = () => { if (game.world) game.world.autoChoice = true; };
  // Атласы покадровых анимаций: в браузере первый anim() начинает загрузку и отдаёт null, атлас готов на следующих кадрах;
  // в C# загрузка синхронная (Assets.Anim отдаёт атлас сразу). Чтобы сравнивать одно и то же, все атласы грузятся заранее
  // и после каждой операции, которая могла сменить сцену (setWorld выгружает лишние — releaseAnims).
  // Карта города (нарисованная) в игре тоже грузится заранее: main.js — в фоне при запуске и перед первым входом (startTown).
  const warm = async () => { for (const k in D.anims) SA.Assets.anim(k); SA.Assets.loadMap('hub'); SA.Assets.loadImage('assets/town/foliage.webp'); for (const f of D.townFx) SA.Assets.loadImage(f.src); await W.tick(); await W.tick(); };
  await warm();
  for (const op of scn.ops) {
    const k = op[0], w = game.world;
    switch (k) {
      case 'hub': game.startHub(); break;
      case 'scene': game.goScene(op[1]); break;
      case 'season': game.profile.settings.devSeason = op[1]; break;
      case 'quest': SA.Quests.start(game, op[1]); break;
      case 'level': game.startLevel(op[1], op[2] > 1 ? { tier: op[2] } : undefined); auto(); break;
      case 'abyss': game.startAbyss(); auto(); break;
      case 'rush': game.startBossRush(); auto(); break;
      case 'weekly': game.startWeekly(op[1]); auto(); break;
      case 'view': ctx.innerWidth = op[1]; ctx.innerHeight = op[2]; ctx.devicePixelRatio = op[3]; r.resize(); break;
      case 'mouse': mouse = { x: op[1], y: op[2] }; break;
      case 'weather': SA.Modes.setWeather(w, op[1]); break;
      case 'hurt': w.player.hp = w.player.maxHp * op[1]; break;
      case 'hurtMount': if (w.player.mount) w.player.mount.hp = w.player.mount.maxHp * op[1]; break;
      case 'clear': if (w.dungeon) for (const rm of w.dungeon.rooms) rm.cleared = true; break;
      case 'mount': { const m = w.spawnMount(op[1], w.player.x + 20, w.player.y); if (m) w.mountUp(w.player, m); break; }
      case 'dismount': if (w.player.mount) w.dismount(w.player); break;
      case 'freeMount': w.spawnMount(op[1], w.player.x + 40 + w.mounts.length * 30, w.player.y + 10); break;
      case 'mountIcons': for (const id in D.sys.mounts) SA.RenderExtras.mountIconURL(id); break;
      case 'kit': kit(SA, D, w, r); break;
      case 'reveal': { const P = w.nav.proc; if (P && P.secrets && P.secrets.length) w.revealSecret(P.secrets[0].room); break; }
      case 'navDebug': w.nav.debug = op[1]; break;
      case 'decoy': w.decoys.push({ x: w.player.x + 30, y: w.player.y, t: 3, sprite: w.player.sprite, dir: w.player.dir }); break;
      case 'bomb': w.bombs.push({ x: w.player.x - 40, y: w.player.y + 10, t: 0.9, dmg: 5 }); break;
      case 'surf': {   // поверхности вокруг героя: огонь (потом пепел), лужи, лужа под током
        if (!w.surf) break;
        const P = w.nav.proc, T = P.T, tx = Math.floor(w.player.x / T), ty = Math.floor(w.player.y / T);
        for (let dy = -2; dy <= 2; dy++) for (let dx = -3; dx <= 3; dx++) {
          const x = tx + dx, y = ty + dy;
          if (x < 0 || y < 0 || x >= P.tw || y >= P.th || dx === 0) continue;
          if (dx < 0) SA.Env.ignite(w, y * P.tw + x, true); else SA.Env.soak(w, y * P.tw + x, 1);
        }
        SA.Env.electrify(w, ty * P.tw + tx + 2);
        break;
      }
      case 'fx': {   // события, которые ядро шлёт редко или не шлёт: все виды renderer.spawnFx и числа урона со строкой и меткой
        const p = w.player, x = p.x, y = p.y, e = w.enemies.find((q) => !q.isBoss && q.sprite);
        const list = [{ kind: 'slash', x, y: y - 16, a: 0.4, r: 34, w: 1.8, color: '#ffd23f', dir: 1 }, { kind: 'impact', x, y }, { kind: 'impact', x, y, r: 60 }, { kind: 'roots', x, y }, { kind: 'thrust', x, y, a: 0.5, len: 40 }, { kind: 'slashBig', x, y, a: 1, r: 30 },
          { kind: 'portal', x: x + 20, y, big: true }, { kind: 'portal', x: x - 20, y }, { kind: 'trail', x, y, a: 2, len: 50, color: '#cfe3ff' }, { kind: 'charge', x, y, color: '#ffd23f' },
          { kind: 'charge', x, y, color: '#ffd23f', t: 0.3 }, { kind: 'lob', x1: x, y1: y, x2: x + 60, y2: y + 30, color: '#333' }, { kind: 'lob', x1: x, y1: y, x2: x - 60, y2: y, color: '#f33', t: 0.4 },
          { kind: 'bolt', x1: x, y1: y - 40, x2: x + 80, y2: y }, { kind: 'poof', x, y }, { kind: 'nova', x, y, r: 50, color: '#fff', small: true }, { kind: 'death', x, y, color: '#f0f' },
          { kind: 'heal', x, y }, { kind: 'dust', x, y }, { kind: 'sparkle', x, y, color: '#ffd23f' }, { kind: 'spark', x, y, color: '#9fe8ff' }];
        if (e) list.push({ kind: 'death', x: e.x, y: e.y, color: '#ff0', src: e });
        for (const f of list) w.emit('fx', f);
        w.emit('dmg', { x, y: y - 30, v: 'Промах!', color: '#fff', small: true });
        w.emit('dmg', { x, y: y - 40, v: 77, color: '#ffd23f', crit: true, tag: 'КРИТ' });
        w.emit('dmg', { x, y: y - 50, v: 12.5, color: '#9fe3ff', tag: 'щит' });
        w.emit('shake', { power: 6 });
        break;
      }
      case 'tpNpc': {
        const n = w.npcs.find((q) => q.id === op[1]);
        if (n) { const pt = w.nav.nearestFree(n.x, n.y + 30, 9, 40) || [n.x, n.y + 30]; w.player.x = pt[0]; w.player.y = pt[1]; }
        W.data('tpNpc ' + op[1] + ' ' + (n ? N(w.player.x) + ',' + N(w.player.y) : 'нет'));
        break;
      }
      case 'tp': {
        let to = null;
        if (!w.dungeon) { }   // герой пал, сцена — хаб
        else if (op[1] === 'boss') { const b = w.dungeon.bossRoom; to = [b.x, b.y]; }
        else if (op[1] === 'combat') { const rm = w.dungeon.rooms[op[2] % w.dungeon.rooms.length]; to = [rm.x, rm.y]; }
        else if (op[1] === 'special') { const nr = w.nav.rooms.find((q) => q.type === op[2]); if (nr) to = [nr.x, nr.y]; }
        if (to) { const pt = w.nav.nearestFree(to[0], to[1], 9, 40) || to; w.player.x = pt[0]; w.player.y = pt[1]; }
        W.data('tp ' + op[1] + ' ' + (to ? N(w.player.x) + ',' + N(w.player.y) : 'нет'));
        break;
      }
      case 'frames': {
        for (let i = 0; i < op[1]; i++) {
          const dt = fi % 7 === 3 ? 0.033 : 1 / 60;
          const g = game.world;
          const inp = g ? bot(g, r, fi, op[2], op[3], op[4], mouse) : blankInput();
          runDelayed(dt);
          game.update(dt, inp);
          r.render(dt);
          const ww = game.world;
          W.data('f=' + fi + ' rnd=' + calls + (ww ? ' ' + ww.kind + ' p=' + N(ww.player.x) + ',' + N(ww.player.y) + ' hp=' + N(ww.player.hp) + ' e=' + ww.enemies.length +
            ' pr=' + ww.projectiles.length + ' hz=' + ww.hazards.length + ' loot=' + ww.loot.length : ' нет мира') + ' fx=' + r.fx.length + ' n=' + r.nums.length);
          frames.push(seg(log, fstart, log.length));
          fstart = log.length; fi++;
          if (ww !== g) await warm();   // сцена сменилась посреди кадров (портал, выход)
        }
        break;
      }
      default: throw new Error('нет операции ' + k);
    }
    if (k !== 'frames') await warm();
  }
  if (fstart < log.length) frames.push(seg(log, fstart, log.length));
  return { lines: log.slice(), frames };
}
// Date с остановленными часами и всеми статическими методами (Date.UTC и др.): в render_parity_lib — только now()
function fixDate(ctx, now) {
  class FakeDate extends Date {
    constructor(...a) { if (a.length === 0) super(now); else super(...a); }
    static now() { return now; }
  }
  ctx.Date = FakeDate;
}
function seg(log, a, b) {
  const h = crypto.createHash('sha1');
  for (let i = a; i < b; i++) h.update(L.norm(log[i]) + '\n', 'utf8');
  return [b - a, h.digest('hex').slice(0, 12)];
}

async function main() {
  const args = process.argv.slice(2);
  // профили строятся заранее в отдельном контексте (чтобы fresh() не тратил ГСЧ сценария)
  const W0 = L.createWorld({ core: CORE, render: [] });
  W0.SA.Profile.init(W0.D);
  for (const s of SCEN) { fixDate(W0.ctx, NOW0 + s.now); s.profJson = makeProfile(W0.SA, W0.D, s.prof, NOW0 + s.now); }
  const file = path.join(__dirname, 'parity_render_main.json');
  if (args[0] === '--list') { SCEN.forEach((s, i) => console.log(i + '\t' + s.name)); return; }
  if (args[0] === '--coverage') return coverage(args[1] !== undefined ? +args[1] : -1);
  if (args[0] === '--dump') {
    const i = +args[1], s = SCEN[i];
    if (!s) throw new Error('нет сценария ' + args[1]);
    const res = await runScenario(s);
    const out = path.join(__dirname, 'parity_render_main.dump.' + i + '.log');
    fs.writeFileSync(out, res.lines.join('\n') + '\n');
    console.log('сценарий ' + i + ' «' + s.name + '»: ' + res.lines.length + ' строк → ' + out);
    return;
  }
  const t0 = Date.now(), out = [];
  let total = 0, nframes = 0;
  for (const s of SCEN) {
    const res = await runScenario(s);
    total += res.lines.length; nframes += res.frames.length;
    const d = L.digest(res.lines);
    out.push({ name: s.name, vw: s.vw, vh: s.vh, dpr: s.dpr, rngSeed: s.rngSeed, now: NOW0 + s.now, profile: s.profJson, ops: s.ops, lines: d.lines, hash: d.hash, head: d.head, frames: res.frames });
    process.stdout.write('.');
  }
  const meta = { part: 'main', scenarios: out.length, lines: total, frames: nframes, head: L.HEAD, generated: new Date().toISOString().slice(0, 10) };
  fs.writeFileSync(file, JSON.stringify({ meta, scenarios: out }));
  console.log('\nparity_render_main.json: сценариев ' + out.length + ', кадров ' + nframes + ', строк журнала ' + total + ', ' + ((Date.now() - t0) / 1000).toFixed(1) + ' с, ' + (fs.statSync(file).size / 1024).toFixed(0) + ' КБ');
}
// Покрытие renderer.js и extras.js сценариями (V8 precise coverage): невыполненные участки кода.
async function coverage(only) {
  const inspector = require('inspector'), session = new inspector.Session();
  session.connect();
  const post = (m, p) => new Promise((res, rej) => session.post(m, p, (e, r) => (e ? rej(e) : res(r))));
  await post('Profiler.enable');
  await post('Profiler.startPreciseCoverage', { callCount: true, detailed: true });
  for (let i = 0; i < SCEN.length; i++) if (only < 0 || only === i) await runScenario(SCEN[i]);
  const { result } = await post('Profiler.takePreciseCoverage');
  for (const f of ['src/render/renderer.js', 'src/render/extras.js']) {
    const text = fs.readFileSync(path.join(L.ROOT, f), 'utf8');
    const hit = new Uint8Array(text.length), seen = new Uint8Array(text.length);
    for (const s of result.filter((r) => r.url === f)) {
      const cur = new Uint8Array(text.length).fill(1);
      for (const fn of s.functions) for (const r of fn.ranges) for (let i = r.startOffset; i < r.endOffset; i++) cur[i] = r.count > 0 ? 1 : 0;
      for (let i = 0; i < text.length; i++) { seen[i] = 1; if (cur[i]) hit[i] = 1; }
    }
    const miss = [];
    let i = 0, missed = 0;
    while (i < text.length) {
      if (!seen[i] || hit[i]) { i++; continue; }
      let j = i; while (j < text.length && !hit[j]) j++;
      missed += j - i;
      const frag = text.slice(i, j).replace(/\s+/g, ' ').trim();
      if (frag.length > 1) miss.push('  строка ' + text.slice(0, i).split('\n').length + ': ' + frag.slice(0, 140));
      i = j;
    }
    console.log(f + ': выполнено ' + (100 * (1 - missed / text.length)).toFixed(1) + ' % байтов, невыполненных участков ' + miss.length);
    for (const m of miss) console.log(m);
  }
}

main().catch((e) => { console.error(e); process.exit(1); });
