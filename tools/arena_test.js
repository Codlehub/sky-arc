// Проверка механизмов боссовых арен (src/core/arena.js): расстановка на любой карте, поломка объектов, кнопка E,
// укрытия, вода/лава, щиты по таймеру и 25 боссов «без механизмов» — бой не должен зависать.
// Запуск: node tools/arena_test.js
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const ctx = { window: {}, console, Math, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game']) load('src/core/' + f + '.js');
const SA = ctx.SA, U = SA.U, D = SA.loadData(ctx.SKY_DATA);
SA.DATA = D;
const store = {};
const storage = { get: (k) => store[k] || null, set: (k, v) => { store[k] = v; } };
const events = [];
const ui = { onScene() {}, onEvents(e) { for (const x of e) events.push(x); }, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {}, showBlessing() {} };
const game = new SA.Game(D, storage, ui);
let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };
const none = () => ({ moveX: 0, moveY: 0, attack: false, dodge: false, skill: false, ult: false, potion: false, interact: false, interactHeld: false, swap: false, clickX: null, clickY: null });

function freshProfile() {
  const p = SA.Profile.fresh();
  for (const l of D.levelOrder) p.cleared[l] = { count: 1, best: 1 };
  p.heroProg.hunter = { level: 30, xp: 0 };
  return p;
}
function step(w, sec, inp) { const n = Math.ceil(sec * 60); for (let i = 0; i < n; i++) game.update(1 / 60, inp || none()); }

// Бой один на один на арене карты map (по умолчанию уровень 1.1): герой уже внутри, босс появился, атаки по вызову теста.
function arena(bossId, map) {
  game.profile = freshProfile();
  const base = D.levels['1.1'], nav0 = D.nav[map || base.map], big = nav0.rooms.slice().sort((a, b) => b.r - a.r)[0];
  const L = Object.assign({}, base, { id: 'T:' + bossId, map: map || base.map, rooms: nav0.rooms.filter((r) => r.id !== big.id).slice(0, 1).map((r) => r.id), boss: Object.assign({}, base.boss, { id: bossId, room: big.id }), lvl: 5, finale: 'boss' });
  L.start = (nav0.rooms[0] || {}).id || base.start;
  const w = game.enterDungeon(L, { mode: 'story', seed: 4242 });
  const dg = w.dungeon, room = dg.bossRoom;
  for (const r of dg.rooms) r.cleared = true;
  dg.need = 0;
  const at = dg.roomAnchor(room);
  w.player.x = at[0]; w.player.y = at[1];
  for (let i = 0; i < 300 && !(dg.boss && dg.boss.spawnT <= 0 && dg.boss.mech); i++) game.update(1 / 60, none());
  const b = dg.boss;
  if (!b) throw new Error('босс не появился: ' + bossId + ' на ' + (map || base.map));
  b.speed = 0; b.idleT = 1e9; b.busy = 0;   // в тестах босс атакует только по вызову
  b.mech.world.player.hp = b.mech.world.player.maxHp = 1e6;
  b.mech.world.player.armor = b.mech.world.player.maxArmor = 0;   // броня поглощала бы удар — тест меряет потерю HP
  events.length = 0;
  return { w, dg, b, a: b.mech, room, p: w.player };
}
const hit = (w, o, n) => { for (let i = 0; i < (n || 1); i++) { if (o.proxy) w.hitEnemy(o.proxy, 1, null, w.player); step(w, 1 / 60); } };
function press(w, o, sec) { w.player.x = o.x; w.player.y = o.y + 8; const q = Object.assign(none(), { interactHeld: true, interact: true }); step(w, sec, q); }
const objs = (a, type) => a.objects.filter((o) => o.type === type && !o.gone);

// 1. Расстановка: все карты, все комнаты-арены, все боссы — только проходимые клетки своей комнаты, не вплотную друг к другу.
{
  const STAND = { lantern: 1, mirror: 1, obelisk: 1, valve: 1, engine: 1, pylon: 1, cover: 1, anvil: 1, rune: 1, vent: 1, column: 1 };
  let bad = 0, count = 0, maps = 0, tooClose = 0, sample = '';
  for (const map of Object.keys(D.nav)) {
    const nav0 = D.nav[map]; if (!nav0.rooms || !nav0.rooms.length) continue;
    maps++;
    game.profile = freshProfile();
    const big = nav0.rooms.slice().sort((a, b) => b.r - a.r)[0], rest = nav0.rooms.filter((r) => r.id !== big.id).map((r) => r.id);
    const L = Object.assign({}, D.levels['1.1'], { id: 'P:' + map, map, rooms: rest.slice(0, 1), boss: { id: 'garden_elder', room: big.id }, finale: 'boss' });
    L.start = rest[0] || big.id;
    const w = game.enterDungeon(L, { mode: 'story', seed: 1 }), nav = w.nav;
    for (const room of w.dungeon.all) {
      for (const bid of Object.keys(D.bosses)) {
        w.enemies = []; w.props = []; w.events.length = 0; w.arena = null;
        const pt = nav.safeDrop(room.x, room.y, D.bosses[bid].r + 2) || [room.x, room.y];
        const b = SA.Bosses.make(w, bid, pt[0], pt[1], room);
        SA.Arena.attach(w, b);
        const stand = b.mech.objects.filter((o) => STAND[o.type]);
        count += stand.length;
        for (const o of stand) {
          if (!nav.inRegion(room.reg, o.x, o.y) || nav.clearAt(o.x, o.y) < SA.World.PLAYER_R || !nav.isReach(o.x, o.y)) { bad++; if (!sample) sample = bid + '/' + o.type + ' на ' + map + ':' + room.id; }
        }
        for (let i = 0; i < stand.length; i++) for (let j = i + 1; j < stand.length; j++) if (U.dist(stand[i].x, stand[i].y, stand[j].x, stand[j].y) < 36) { tooClose++; if (!sample) sample = 'близко: ' + bid + ' на ' + map + ':' + room.id; }
        for (const o of b.mech.objects) if (Number.isNaN(o.x) || Number.isNaN(o.y)) { bad++; if (!sample) sample = 'NaN ' + bid; }
        SA.Arena.clear(b.mech);
      }
    }
  }
  check('расстановка на всех картах', bad === 0 && tooClose === 0, maps + ' карт, объектов ' + count + ', вне пола ' + bad + ', слишком близко ' + tooClose + (sample ? ' · ' + sample : ''));
}

// 2. Страж тумана: фонарь снимает иллюзии (та же логика у зеркала)
{
  const { w, b, a } = arena('fog_warden'), lamp = objs(a, 'lantern')[0];
  check('фонарь: стоит и ждёт E', !!lamp && !!lamp.prop);
  b.busy = SA.Arena.pattern(w, b, 'decoys', { sig: true, n: 2 }) || SA.Bosses.generic(w, b, 'decoys', { n: 2 });
  step(w, 0.2);
  const fakes = () => w.enemies.filter((e) => e.decoyOf === b && !e.dead).length;
  check('фонарь: иллюзии появились', fakes() === 2);
  press(w, lamp, 0.8);
  check('фонарь: E убирает иллюзии', fakes() === 0 && lamp.lit > 0, 'осталось ' + fakes());
  check('фонарь: босс открыт', b.vulnTime > 0);
  step(w, 14);
  check('фонарь снова доступен', !!lamp.prop);
}

// 3. Обелиски: свет защищает от луча, снаружи луч бьёт
{
  const { w, b, a, p } = arena('eclipse_queen'), O = objs(a, 'obelisk');
  check('обелиски: три штуки', O.length === 3);
  press(w, O[0], 0.7);
  check('обелиск включается', O[0].lit > 0);
  // луч всегда направлен на героя, герой стоит в свете
  p.x = O[0].x; p.y = O[0].y;
  b.tgt = p;
  const hp0 = p.hp;
  b.busy = SA.Arena.pattern(w, b, 'beam', { arms: 1, dur: 2, windup: 0.3, turn: 1 });
  step(w, 2.6);
  check('обелиск: в свете луч не ранит', p.hp === hp0, 'потеря ' + (hp0 - p.hp));
  O[0].lit = 0.01; step(w, 0.1);
  const hp1 = p.hp;
  b.tgt = p; b.busy = SA.Arena.pattern(w, b, 'beam', { arms: 1, dur: 2, windup: 0.3, turn: 1 });
  step(w, 2.6);
  check('обелиск: без света луч ранит', p.hp < hp1, 'потеря ' + (hp1 - p.hp));
}

// 4. Стеклянный гром: пилоны отключаются по одному, всё отключено — щит снят; щит истекает сам
{
  const { w, b, a } = arena('glass_thunder'), P = objs(a, 'pylon');
  check('пилоны: четыре, бьются обычной атакой', P.length === 4 && P.every((o) => o.proxy && w.enemies.includes(o.proxy)));
  b.busy = SA.Arena.pattern(w, b, 'cross', { sig: true, diag: true, spikes: 6 });
  check('сеть молний выставлена', w.hazards.filter((h) => h.boss === b && h.shape.kind === 'line').length === 6);
  hit(w, P[0], 3); hit(w, P[1], 3); hit(w, P[2], 3);
  check('пилон выключен после 3 ударов', !P[0].on && !P[0].proxy);
  hit(w, P[3], 3);
  check('все пилоны: щит снят, окно открыто', b.shieldTime === 0 && b.vulnTime > 0);
  step(w, 17);
  check('пилоны включаются снова', P.every((o) => o.on && o.proxy));
  const dur = SA.Arena.pattern(w, b, 'cross', { sig: true, diag: true, spikes: 6 });
  b.busy = dur; step(w, dur + 0.5);
  check('щит сети истекает сам', b.shieldTime === 0);
}

// 5. Насосный исполин: вода, клапан, двигатель; без клапана вода уходит сама
{
  const { w, b, a, p } = arena('pump_giant');
  const V = objs(a, 'valve')[0], E = objs(a, 'engine')[0];
  b.busy = SA.Arena.pattern(w, b, 'lanes', { sig: true, count: 4 });
  check('вода поднимается, колесо и клапан', !!a.water && !!a.wheel && !!V.prop);
  step(w, 5);
  check('уровень воды вырос', a.water.level > 0.9);
  press(w, V, 0.95);
  check('клапан сливает воду', !a.water && E.open > 0 && !!E.proxy);
  hit(w, E, 5);
  check('двигатель разбит: окно', !E.proxy && b.vulnTime > 0);
  const hpB = b.hp;
  b.busy = SA.Arena.pattern(w, b, 'lanes', { sig: true, count: 4 });
  step(w, 10.2);
  check('без клапана вода уходит сама', !a.water && !V.prop && !a.wheel, 'hp ' + hpB + ' → ' + Math.round(b.hp));
}

// 6. Адмирал: укрытие держит два удара и ломается
{
  const { w, b, a, p } = arena('storm_admiral'), C = objs(a, 'cover');
  check('укрытия поставлены', C.length >= 3);
  const c = C[0], ang = U.angTo(b.x, b.y, c.x, c.y);
  // герой строго за укрытием
  const place = () => { p.x = c.x + Math.cos(ang) * 30; p.y = c.y + Math.sin(ang) * 30; };
  place();
  for (const k of [1, 2]) {
    const hp0 = p.hp;
    b.tgt = p;
    b.busy = SA.Arena.pattern(w, b, 'chase', { sig: true, count: 2, dur: 0.8 });
    for (let i = 0; i < 60; i++) { place(); step(w, 1 / 60); }
    check('укрытие держит удар ' + k, p.hp === hp0 && c.hp === 2 - k, 'hp укрытия ' + c.hp);
  }
  const hp2 = p.hp;
  b.tgt = p; b.busy = SA.Arena.pattern(w, b, 'chase', { sig: true, count: 2, dur: 0.8 });
  for (let i = 0; i < 60; i++) { place(); step(w, 1 / 60); }
  check('сломанное укрытие не спасает', p.hp < hp2);
  step(w, 17);
  check('укрытие восстанавливается', c.hp === 2);
}

// 7. Кузнец: конвейер двигает, наковальня останавливает
{
  const { w, b, a, p } = arena('chain_smith'), A = objs(a, 'anvil')[0], belt = objs(a, 'belt')[0];
  p.x = belt.x; p.y = belt.y;
  const x0 = p.x, y0 = p.y;
  step(w, 0.5);
  check('конвейер уносит героя', U.dist(p.x, p.y, x0, y0) > 10, Math.round(U.dist(p.x, p.y, x0, y0)) + ' px');
  hit(w, A, 4);
  check('наковальня отключена, лента стоит', !A.on && !belt.on && !A.proxy);
  p.x = belt.x; p.y = belt.y; step(w, 0.5);
  check('на стоящей ленте герой не едет', U.dist(p.x, p.y, belt.x, belt.y) < 2);
  step(w, 15);
  check('наковальня заработала снова', A.on && belt.on && !!A.proxy);
}

// 8. Хозяин печатей: активная руна разбивается, проклятие снимается
{
  const { w, b, a } = arena('seal_master');
  const dur = SA.Arena.pattern(w, b, 'cross', { sig: true, spikes: 6 });
  b.busy = dur;
  step(w, 0.2);
  const r = a.objects.find((o) => o.type === 'rune' && o.active), z = r && r.zone;
  check('руна активна и бьётся', !!r && !!r.proxy && !!z);
  hit(w, r, 3);
  check('руна разбита, сектор снят', r && !r.on && z.dead === true && !r.proxy);
}

// 9. Лавовая матка: островок спасает, вентиль отгоняет лаву, сама лава уходит
{
  const { w, b, a, p } = arena('lava_mother'), I = objs(a, 'island')[0], V = objs(a, 'vent')[0];
  b.busy = SA.Arena.pattern(w, b, 'lanes', { sig: true, count: 5 });
  check('лава и вентиль', !!a.lava && !!V.prop);
  p.x = I.x; p.y = I.y;
  const hp0 = p.hp;
  step(w, 5.8);
  check('островок: лава не бьёт', p.hp === hp0, 'потеря ' + (hp0 - p.hp));
  const L = a.lava;
  press(w, V, 0.9);
  check('вентиль остужает канал', L.cooled === true);
  step(w, 3);
  check('лава уходит сама', !a.lava);
  b.busy = SA.Arena.pattern(w, b, 'lanes', { sig: true, count: 5 });
  p.x = I.x + 200; p.y = I.y;
  const away = w.nav.safeDrop(I.x + 150, I.y, 12) || [I.x + 150, I.y];
  p.x = away[0]; p.y = away[1];
  const h1 = p.hp;
  for (let i = 0; i < 60 * 7; i++) { p.x = away[0]; p.y = away[1]; step(w, 1 / 60); }
  check('вне островка лава ранит', p.hp < h1, 'потеря ' + Math.round(h1 - p.hp));
}

// 10. Регент: один сектор свободен, порядок есть
{
  const { w, b, a } = arena('ash_regent');
  const dur = SA.Arena.pattern(w, b, 'cells', { sig: true, count: 4, seq: true, r: 80 });
  b.busy = dur;
  step(w, 0.1);
  const free = a.objects.filter((o) => o.type === 'sector' && o.free);
  step(w, 4 * 0.55);
  const marked = a.objects.filter((o) => o.type === 'sector' && o.order);
  check('печати: номера и свободный сектор', free.length === 1 && marked.length === 4 && marked.every((o) => Math.abs(U.angDiff(o.ang, free[0].ang)) > 0.5), marked.map((o) => o.order).join(','));
}

// 11. Виверн: колонна режет луч и разрушается; заряд сбивается ударами
{
  const { w, b, a, p } = arena('ancient_wyvern'), C = objs(a, 'column');
  check('колонны поставлены', C.length >= 3);
  const c = C[0], ang = U.angTo(b.x, b.y, c.x, c.y), dist = U.dist(b.x, b.y, c.x, c.y);
  const place = () => { p.x = c.x + Math.cos(ang) * 22; p.y = c.y + Math.sin(ang) * 22; b.face = ang; };
  place();
  b.tgt = p;
  b.busy = SA.Arena.pattern(w, b, 'beam', { sig: true, arms: 1, dur: 1, turn: 1, windup: 0.2 });
  const hp0 = p.hp;
  let minLen = 999;
  for (let i = 0; i < 80; i++) { place(); step(w, 1 / 60); const bm = w.hazards.find((h) => h.boss === b && h.beam); if (bm) minLen = Math.min(minLen, bm.shape.len); }
  check('колонна: луч упирается и не ранит за ней', p.hp === hp0 && minLen < dist + 1, 'длина ' + Math.round(minLen) + ', до колонны ' + Math.round(dist));
  // вторая попытка выбивает колонну
  c.hp = 0.2; b.tgt = p; b.busy = SA.Arena.pattern(w, b, 'beam', { sig: true, arms: 1, dur: 1.2, turn: 1, windup: 0.2 });
  for (let i = 0; i < 90; i++) { place(); step(w, 1 / 60); }
  check('колонна разрушается лучом', c.hp <= 0);
  // срыв заряда
  b.tgt = p; b.busy = SA.Arena.pattern(w, b, 'beam', { sig: true, arms: 1, dur: 1, turn: 1, windup: 1.2 });
  for (let i = 0; i < 3; i++) { w.hitEnemy(b, 1, null, p); step(w, 0.1); }
  step(w, 1.5);
  check('заряд срывается тремя ударами', a.charge.cancelled && !w.hazards.some((h) => h.boss === b && h.beam));
}

// 12. Судья: щит с ядром, ядро разбивается, щит истекает сам
{
  const { w, b, a } = arena('rift_judge');
  const dur = SA.Arena.pattern(w, b, 'cells', { sig: true, count: 6, r: 50, seq: true });
  b.busy = dur;
  step(w, dur + 2 + 0.1);
  let core = objs(a, 'core')[0];
  check('судья: щит после приговора, есть ядро', b.shieldTime > 0 && !!core && !!core.proxy);
  hit(w, core, 4);
  check('ядро разбито — щит снят', b.shieldTime === 0 && b.vulnTime > 0);
  b.busy = SA.Arena.pattern(w, b, 'cells', { sig: true, count: 6, r: 50, seq: true });
  step(w, dur + 2 + 0.1);
  core = objs(a, 'core')[0];
  check('новый щит', b.shieldTime > 0 && !!core);
  step(w, 6);
  check('щит истекает сам, ядро исчезает', b.shieldTime === 0 && !objs(a, 'core').length);
}

// 13. Бутон, щит со стороны, мокрые клетки, знамя
{
  let t = arena('garden_elder');
  t.b.busy = SA.Arena.pattern(t.w, t.b, 'spiral', { sig: true, arms: 5, dur: 3, dmg: 14 });
  step(t.w, 0.9 + 3 * 0.6 + 0.05);
  const bud = objs(t.a, 'bud')[0];
  check('бутон остановился и бьётся', !!bud && !bud.moving && !!bud.proxy);
  const hpB = t.b.hp;
  hit(t.w, bud, 3);
  check('удар по бутону открывает босса', t.b.vulnTime > 0 && t.b.hp < hpB && !objs(t.a, 'bud').length);

  t = arena('moonstone_knight');
  t.b.busy = SA.Arena.pattern(t.w, t.b, 'shield', { dur: 1 });
  step(t.w, 0.2);
  check('щит рыцаря: фронт и фиксация лица', t.b.front > 0 && t.b.faceLock === true);
  step(t.w, 1.2);
  check('щит рыцаря истекает', !t.b.front && !t.b.faceLock);

  t = arena('shell_crab');
  const wet = objs(t.a, 'wet');
  check('мокрые клетки разложены шахматкой', wet.length >= 4);
  const dry = t.p; t.b.busy = SA.Arena.pattern(t.w, t.b, 'cells', { sig: true, count: 9, r: 44, around: 'arena' });
  check('разряд только по мокрым клеткам', t.w.hazards.filter((h) => h.boss === t.b && h.shape.kind === 'circle').every((h) => wet.some((o) => o.x === h.shape.x && o.y === h.shape.y)));
  check('клетки заряжены, панцирь закрыт', wet.some((o) => o.charged > 0) && t.b.front > 0);

  t = arena('wood_captain');
  t.b.busy = SA.Arena.pattern(t.w, t.b, 'lines', { sig: true, count: 3, interval: 0.55, len: 300, dmg: 18 });
  check('знамя защищает фронт', t.b.front > 0);
  const banner = objs(t.a, 'banner')[0];
  check('знамя стоит у босса', !!banner);
  step(t.w, t.b.busy + 2.5);
  check('защита знамени снимается', !t.b.front && !t.b.faceLock);
}

// 14. Владыка короны: четыре фазы — свои объекты и смена при падении HP
{
  const { w, b, a } = arena('astral_lord');
  const crown = objs(a, 'crown')[0];
  check('корона есть', !!crown);
  const hasAnswer = (type) => a.objects.some((o) => o.type === type && !o.gone);
  check('фаза 1: зеркало', hasAnswer('mirror'));
  b.hp = b.maxHp * 0.7; step(w, 0.05);
  check('фаза 2: колонны, зеркала нет', b.phase === 1 && hasAnswer('column') && !hasAnswer('mirror'));
  b.hp = b.maxHp * 0.45; b.invuln = 0; step(w, 0.05);
  check('фаза 3 ангельская', b.phase === 2 && !hasAnswer('column'));
  b.shieldTime = 0;
  const d = SA.Arena.pattern(w, b, 'shield', { dur: 3 });
  check('щит с ядром ангельской фазы', d > 0 && b.shieldTime > 0 && hasAnswer('core'));
  step(w, 5.5);
  check('ангельский щит истекает', b.shieldTime === 0 && !hasAnswer('core'));
  b.hp = b.maxHp * 0.2; b.invuln = 0; step(w, 0.05);
  check('фаза 4 демоническая', b.phase === 3);
  const dd = SA.Arena.pattern(w, b, 'chase', { sig: true, count: 2, dur: 1 });
  const r = objs(a, 'rune')[0];
  check('демон: руна-ответ', !!r && !!r.proxy && !!dd);
  hit(w, r, 3);
  check('демон: руна снимает метки', !w.hazards.some((h) => h.boss === b && h.chase));
  check('корона пережила все фазы', a.objects.includes(crown));
}

// 15. Объекты не мешают смерти босса: всё исчезает, портал появляется
{
  const { w, dg, b, a } = arena('glass_thunder');
  check('до смерти: мишени в списке врагов', w.enemies.some((e) => e.kind === 'arenaTarget'));
  b.hp = 1; w.hitEnemy(b, 5, null, w.player); step(w, 1 / 60);
  check('смерть босса: мишени и кнопки убраны', !w.arena && !w.enemies.some((e) => e.kind === 'arenaTarget' && !e.dead) && !w.props.some((o) => o.arenaObj));
  check('бой завершён', dg.finished && w.portals.length > 0);
}

// 16. Пати и размер: время сигнала не зависит от числа героев
{
  const sig = (party) => {
    const p = freshProfile();
    p.ownedHeroes = D.heroOrder.filter((id) => D.heroes[id].art); p.party = p.ownedHeroes.filter((id) => id !== 'hunter').slice(0, party);
    for (const id of p.ownedHeroes) p.heroProg[id] = { level: 30, xp: 0 };
    game.profile = p;
    const base = D.levels['1.1'], L = Object.assign({}, base, { id: 'T:sig', boss: Object.assign({}, base.boss, { id: 'eclipse_queen' }), lvl: 5, finale: 'boss' });
    const w = game.enterDungeon(L, { mode: 'story', seed: 7 }), dg = w.dungeon;
    for (const r of dg.rooms) r.cleared = true; dg.need = 0;
    const at = dg.roomAnchor(dg.bossRoom); w.player.x = at[0]; w.player.y = at[1];
    for (let i = 0; i < 300 && !(dg.boss && dg.boss.spawnT <= 0 && dg.boss.mech); i++) game.update(1 / 60, none());
    const b = dg.boss;
    return SA.Arena.pattern(w, b, 'beam', { arms: 1, dur: 3, windup: 1.3 });
  };
  const a1 = sig(0), a4 = sig(3);
  check('сигнал одинаков для соло и пати', a1 === a4, a1 + ' / ' + a4);
}

// 17. Без механизмов: каждому боссу 40 с — бой не встаёт, защита не держится вечно
{
  let worst = '', bad = 0;
  for (const bid of Object.keys(D.bosses)) {
    const { w, b } = arena(bid);
    b.idleT = 0; b.speed = D.bosses[bid].speed * 1.3;
    let shield = 0, maxShield = 0;
    for (let i = 0; i < 40 * 30; i++) {
      w.player.hp = 1e6;
      game.update(1 / 30, none());
      shield = (b.shieldTime > 0 || b.invuln > 0) ? shield + 1 / 30 : 0;
      maxShield = Math.max(maxShield, shield);
      if (b.dead) break;
    }
    if (maxShield > 12) { bad++; worst = bid + ' щит ' + maxShield.toFixed(1) + ' с'; }
  }
  check('никакая защита не держится вечно', bad === 0, worst || 'макс. непрерывная защита в пределах 12 с');
}

// 18. Замах босса — тот же, что у врагов (SA.AI.cue): перед ударом (зоной или залпом) корпус в замахе не меньше минимума;
// сигналы приёмов не короче минимума даже в поздней фазе с яростью; серию ударов предупреждает один замах; смена фазы его снимает
{
  const WM = SA.AI.WIND_MIN, dt = 1 / 60;
  // приём по вызову: замахи [начало, длина], самый короткий сигнал, момент первого удара
  const run = (name, prm, tele, sec) => {
    const { w, b, p } = arena('garden_elder');
    b.tele = tele; b.tgt = p;
    b.busy = SA.Bosses.generic(w, b, name, prm) + 1;
    const cues = []; let last = 0, t = 0, minT0 = 9, strike = -1;
    for (let i = 0; i < 60 * (sec || 4); i++) {
      for (const h of w.hazards) if (h.boss === b && h.t > 0 && (h.telegraphOnly || !h.persist)) minT0 = Math.min(minT0, h.t0);
      const shots = w.projectiles.length;
      p.iframe = 1; game.update(dt, none()); t += dt;
      if (strike < 0 && (w.projectiles.length > shots || w.hazards.some((h) => h.boss === b && h.fired && h.dmg))) strike = t;
      if (b.windT > 0 && !(last > 0)) cues.push([t, b.windD]);
      last = b.windT;
    }
    return { cues, minT0, strike };
  };
  // замах начался не позже чем за WM − кадр до первого удара и закончился вместе с ним
  const before = (r) => r.cues.length > 0 && r.strike > 0 && r.cues[0][1] >= WM - 0.06 && Math.abs(r.cues[0][0] + r.cues[0][1] - r.strike) < 0.06;
  const info = (r) => r.cues.map((c) => c[0].toFixed(2) + '+' + c[1].toFixed(2)).join(', ') + ' | удар ' + r.strike.toFixed(2);
  const slam = run('slam', {}, 0.8), fan = run('fan', {}, 0.8);
  check('замах босса: перед ударом по земле', before(slam) && slam.cues.length === 1, info(slam));
  check('замах босса: перед залпом', before(fan) && fan.cues.length === 1, info(fan));
  // поздняя фаза с яростью (сигналы ×0,528): очередь залпов была 0,21 с, нова — 0,29 с
  const volley = run('volley', { count: 4 }, 0.528), nova = run('nova', {}, 0.528);
  check('сигналы приёмов босса не короче минимума замаха', volley.minT0 >= WM - 1e-6 && nova.minT0 >= WM - 1e-6, 'очередь ' + volley.minT0.toFixed(2) + ' с, нова ' + nova.minT0.toFixed(2) + ' с');
  check('замах босса: перед каждым залпом очереди', volley.cues.length === 4 && volley.cues.every((c) => c[1] >= WM - 1e-6) && before(volley), info(volley));
  const rain = run('rain', { n: 12 }, 0.8), shield = run('shield', {}, 0.8, 5);
  check('замах босса: дождь ударов предупреждает один замах', rain.cues.length === 1 && before(rain), info(rain));
  check('замах босса: перед залпом без зон (после щита)', shield.cues.length === 1 && before(shield), info(shield));
  {
    // смена фазы отменяет атаки — замах снимается вместе с ними
    const { w, b, p } = arena('garden_elder');
    b.tgt = p; b.busy = SA.Bosses.generic(w, b, 'slam', {}) + 1;
    for (let i = 0; i < 120 && !(b.windT > 0); i++) { p.iframe = 1; game.update(dt, none()); }
    const was = b.windT > 0;
    b.hp = b.maxHp * b.def.phases[1].at - 1;
    step(w, 3 * dt);
    check('замах босса: смена фазы снимает замах', was && b.phase === 1 && !(b.windT > 0));
  }
}

console.log(fails ? 'Ошибок: ' + fails : 'Все проверки механизмов пройдены');
process.exit(fails ? 1 : 0);
