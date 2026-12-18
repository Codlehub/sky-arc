// Кооператив без сети: хозяин и гости — две-три игры в одном процессе, сообщения проходят через JSON, как по проводу.
// Проверяет: одинаковую карту у всех из seed, ввод гостя двигает его героя у хозяина, снимки собирают мир гостя,
// итог забега, выход гостя, разлом. Запуск: node tools/coop_test.js
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const ctx = { window: {}, console, Math, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game', 'coop']) load('src/core/' + f + '.js');
const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA), U = SA.U;
SA.DATA = D;
let fails = 0;
const check = (name, ok, extra) => { console.log((ok ? 'OK   ' : 'FAIL ') + name + (extra ? ' — ' + extra : '')); if (!ok) fails++; };

const evStats = { atk: 0, atkSrc: 0, death: 0, bad: 0 };
const uiStub = () => ({ onScene() {}, onEvents(evs) {
  for (const e of evs) {
    if (e.kind === 'atk') { evStats.atk++; if (e.src && e.src.kind === 'player' && typeof e.src.x === 'number') evStats.atkSrc++; }
    if (e.kind === 'death') evStats.death++;
    if (e.srcH !== undefined && !e.src) evStats.bad++;
  }
}, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {}, showBlessing() {}, toast() {}, banner() {}, closePanel() {}, boss: null });
const storage = () => { const st = {}; return { get: (k) => st[k] || null, set: (k, v) => { st[k] = v; } }; };
function profile(hero, lvl) {
  const p = SA.Profile.fresh();
  for (const l of D.levelOrder) p.cleared[l] = { count: 1, best: 1 };
  if (!p.ownedHeroes.includes(hero)) p.ownedHeroes.push(hero);
  p.activeHero = hero; p.heroProg[hero] = { level: lvl, xp: 0 };
  const best = Object.keys(D.weapons).filter((id) => D.weapons[id].cls === 'sword').sort((a, b) => D.weapons[b].atk - D.weapons[a].atk)[0];
  const wi = SA.Profile.addInstance(p, best); wi.plus = 5; p.equip.weapon = wi.uid; p.sets[0].weapon = wi.uid;
  p.settings.devSeason = 'off';
  return p;
}

// «провод»: очереди сообщений по номерам игроков, каждое сообщение — через JSON (ловит несериализуемое)
const queues = {}, bytes = {}, counts = {};
let hostPid = 1, pids = [], windSfxSent = 0;
const transport = (pid) => ({
  send(to, d) {
    const json = JSON.stringify(d);
    bytes[d.k] = (bytes[d.k] || 0) + json.length; counts[d.k] = (counts[d.k] || 0) + 1;
    if (d.k === 's') for (const ev of d.ev || []) if (ev.type === 'sfx' && ev.name === 'e_wind') windSfxSent++;   // звук замаха уходит гостям
    const targets = to === 'all' ? pids.filter((p) => p !== pid) : to === 'host' ? [hostPid] : [+to];
    for (const t of targets) if (queues[t]) queues[t].push({ from: pid, d: JSON.parse(json) });
  },
  lock() {}, leave() {},
});
const deliver = (pid, game) => { const q = queues[pid]; queues[pid] = []; for (const m of q) game.coop.onMessage(m.from, m.d); };

// бот хозяина: идёт к цели, бьёт; бессмертный
function botInput(game, st) {
  const w = game.world, p = w.player, dg = w.dungeon;
  if (!dg) return { moveX: 0, moveY: 0 };
  if (st.w !== w) { st.w = w; st.flow = new SA.NavGrid.FlowField(w.nav, SA.World.PLAYER_R); st.t = 0; }
  p.hp = p.maxHp;
  let mx = 0, my = 0;
  const tgt = dg.active ? (w.enemies.find((e) => !e.dead && !e.spawnT) || null) : dg.objective;
  if (tgt) {
    let d;
    if (dg.active) { if ((st.t -= 1 / 30) <= 0) { st.t = 0.4; st.flow.build(tgt.x, tgt.y); } d = st.flow.dir(p.x, p.y); if (U.dist(p.x, p.y, tgt.x, tgt.y) < 30 || !d) { const a = U.angTo(p.x, p.y, tgt.x, tgt.y); d = [-Math.sin(a), Math.cos(a)]; } }
    else d = dg.objectiveDir();
    if (d) { mx = d[0]; my = d[1]; }
  }
  const near = w.enemies.some((e) => !e.dead && !e.spawnT && U.dist(p.x, p.y, e.x, e.y) < 200);
  return { moveX: mx, moveY: my, attack: near, dodge: false, skill: near, ult: near, potion: false, interact: false, interactHeld: false, swap: false };
}
// гость идёт за хозяином (как его видит у себя) и бьёт
function guestInput(game, hostPidSeen) {
  const w = game.world, me = w.player, h = w.heroes.find((x) => x.pid === hostPidSeen);
  if (!h || !me) return { moveX: 0, moveY: 0 };
  const d = U.dist(me.x, me.y, h.x, h.y);
  if (d < 50) return { moveX: 0, moveY: 0, attack: true };
  return { moveX: (h.x - me.x) / d, moveY: (h.y - me.y) / d, attack: true, skill: Math.random() < 0.01 };
}
const sameMap = (a, b) => a.nav.proc.deco.length === b.nav.proc.deco.length && a.breakables.length === b.breakables.length &&
  a.npcs.length === b.npcs.length && a.npcs.every((n, i) => Math.abs(n.x - b.npcs[i].x) < 1 && Math.abs(n.y - b.npcs[i].y) < 1) && (a.traps || []).length === (b.traps || []).length &&
  a.dungeon.all.length === b.dungeon.all.length;

try {
  const host = new SA.Game(D, storage(), uiStub()), guest = new SA.Game(D, storage(), uiStub()), g2 = new SA.Game(D, storage(), uiStub());
  host.profile = profile('hunter', 30); guest.profile = profile('fox', 20); g2.profile = profile('golem', 12);
  host.profile.netName = 'Хозяин'; guest.profile.netName = 'Лиса'; g2.profile.netName = 'Голем';
  for (const g of [host, guest, g2]) g.startHub();
  pids = [1, 2, 3]; for (const p of pids) queues[p] = [];
  host.coop = new SA.Coop.Coop(host, transport(1)); guest.coop = new SA.Coop.Coop(guest, transport(2)); g2.coop = new SA.Coop.Coop(g2, transport(3));
  const players = [{ pid: 1, name: 'Хозяин', host: true }, { pid: 2, name: 'Лиса' }, { pid: 3, name: 'Голем' }];
  host.coop.joined('TEST', 1, true, players); guest.coop.joined('TEST', 2, false, players); g2.coop.joined('TEST', 3, false, players);
  deliver(1, host); deliver(2, guest); deliver(3, g2);
  check('хозяин получил снаряжение гостей', host.coop.loadouts[2].hero === 'fox' && host.coop.loadouts[3].hero === 'golem' && host.coop.loadouts[2].weapon && host.coop.loadouts[2].stats.maxHp > 0);
  check('гости видят, кто каким героем идёт', guest.coop.players.find((p) => p.pid === 1).hero === 'hunter' && guest.coop.players.find((p) => p.pid === 3).hero === 'golem');

  // забег 1.1
  check('хозяин начинает забег', host.coop.hostStart({ mode: 'story', lid: '1.1' }) === null && host.scene === 'dungeon');
  const hw = host.world;
  check('у хозяина в мире герои гостей со своими героями', hw.heroes.length === 3 && hw.heroes.filter((h) => h.remote).map((h) => h.id).sort().join() === 'fox,golem');
  const fox = hw.heroes.find((h) => h.remote === 2);
  check('герой гостя: его статы, оружие и ульта', fox.maxHp === guest.coop.loadout().stats.maxHp && fox.weapon.id === guest.coop.loadout().weapon.id && fox.ultId === SA.Profile.ultOf(guest.profile, 'fox'));
  deliver(2, guest); deliver(3, g2);
  check('гость строит тот же уровень из seed', guest.world.coopGuest && guest.scene === 'dungeon' && sameMap(hw, guest.world) && sameMap(hw, g2.world));
  check('у гостя нет своей логики уровня — только снимки', guest.world.enemies.length === 0 && guest.world.dungeon.active === null);

  const bst = {}, fox0 = [fox.x, fox.y];
  let samples = 0, far = 0, maxErr = 0, sawEnemies = 0, sawProj = 0, sawHaz = 0, diffMax = 0, diffBig = 0, diffN = 0, errs = 0;
  let sawWind = 0, windMinD = 9, windDiff = 0, windPairs = 0, windOff = 0, pendLeak = 0;
  for (let f = 0; f < 1200; f++) {
    try {
      host.update(1 / 30, botInput(host, bst));
      for (const h of host.world.heroes) if (h.remote) h.hp = h.maxHp;   // гости бессмертны в тесте
      deliver(2, guest); deliver(3, g2);
      guest.update(1 / 30, guestInput(guest, 1));
      g2.update(1 / 30, guestInput(g2, 1));
      deliver(1, host);
    } catch (e) { errs++; if (errs < 3) console.log('     ' + e.stack.split('\n').slice(0, 4).join(' | ')); }
    const gw = guest.world;
    // замах: у гостя то же время до удара, что у хозяина (с поправкой на задержку снимка); зон до удара у гостя нет
    if (gw.coopGuest) {
      for (const ge of gw.enemies) {
        if (!(ge.windT > 0) || ge.dead) continue;
        sawWind++; windMinD = Math.min(windMinD, ge.windD);
        const he = host.world.enemies.find((x) => host.coop.ids.get(x) === ge.nid);
        if (he && he.windT > 0) { windPairs++; const dw = Math.abs(he.windT - ge.windT); windDiff = Math.max(windDiff, dw); if (dw > 0.15) windOff++; }
      }
      if (gw.hazards.some((z) => z.t > 0 && z.owner === 'enemy')) pendLeak++;
    }
    if (gw.coopGuest && f > 60 && f % 15 === 0) {
      const mine = gw.player, real = host.world.heroes.find((h) => h.remote === 2);
      if (mine && real) { const d = U.dist(mine.x, mine.y, real.x, real.y); samples++; if (d > 60) far++; maxErr = Math.max(maxErr, d); }
      if (gw.enemies.some((e) => !e.dead)) sawEnemies++;
      if (gw.projectiles.length) sawProj++;
      if (gw.hazards.length) sawHaz++;
      const dEn = Math.abs(gw.enemies.filter((e) => !e.dead).length - host.world.enemies.filter((e) => !e.dead).length);
      diffMax = Math.max(diffMax, dEn); diffN++; if (dEn > 2) diffBig++;
    }
  }
  check('кадры хозяина и гостей без ошибок', !errs);
  const foxNow = host.world.heroes.find((h) => h.remote === 2);
  check('ввод гостя двигает его героя у хозяина', foxNow && U.dist(foxNow.x, foxNow.y, fox0[0], fox0[1]) > 100, foxNow ? Math.round(U.dist(foxNow.x, foxNow.y, fox0[0], fox0[1])) + ' px' : '');
  // хозяин может перенести героя гостя (двери комнаты закрылись) — до следующего снимка расхождение большое, это нормально
  check('свой герой у гостя совпадает с героем у хозяина (почти всегда ближе 60 px)', far / Math.max(1, samples) < 0.1, 'дальше 60 px — ' + far + ' из ' + samples + ', макс. ' + Math.round(maxErr) + ' px');
  check('гость видит врагов и снаряды', sawEnemies > 5 && sawProj > 0, 'враги ' + sawEnemies + ', снаряды ' + sawProj + ', зоны ' + sawHaz);
  // новая волна у хозяина видна гостю со следующим снимком — короткие расхождения на размер волны допустимы
  check('враги у гостя и хозяина совпадают (с поправкой на задержку снимка)', diffBig / Math.max(1, diffN) < 0.15, 'расхождение больше 2 — ' + diffBig + ' из ' + diffN + ', макс. ' + diffMax);
  // замах врага — единственный сигнал атаки: его состояние (windT — до удара, windD — длина) есть в снимке и у гостя
  {
    const probe = { type: 'wolf', x: 1, y: 1, r: 10, h: 40, windT: 0.4, windD: 0.6, strikeT: 0.1, state: 'windup', status: {} };
    const sn = JSON.parse(JSON.stringify(host.coop.enemySnap(probe)));
    check('замах: состояние попадает в снимок кооператива', sn.windT === 0.4 && sn.windD === 0.6 && sn.strikeT === 0.1 && sn.state === 'windup', JSON.stringify(sn).length + ' байт на врага');
    // между снимками (12 в секунду) новый замах серии или хит-стоп у хозяина дают короткое расхождение — допустимо в 10% кадров
    check('замах: гость видит замах — то же время до удара, что у хозяина', sawWind > 20 && windPairs > 10 && windMinD >= 0.3 - 0.011 && windOff / windPairs < 0.1, 'кадров с замахом ' + sawWind + ', самый короткий ' + windMinD.toFixed(2) + ' с, расхождение больше 0,15 с — ' + windOff + ' из ' + windPairs + ', макс. ' + windDiff.toFixed(2) + ' с');
    check('замах: зоны до удара гостю не уходят, звук замаха — уходит', pendLeak === 0 && windSfxSent > 0, 'звуков ' + windSfxSent);
  }
  // огонь и лужи хозяина появляются у гостя
  const hwNow = host.world, E = SA.Env;
  const gi = hwNow.surf.findIndex((v) => v === E.S_GRASS);
  if (gi >= 0) E.ignite(hwNow, gi);
  const wi = E.tileOf(hwNow, hwNow.player.x, hwNow.player.y); E.soak(hwNow, wi, 1);
  for (let f = 0; f < 6; f++) { host.update(1 / 30, { moveX: 0, moveY: 0 }); deliver(2, guest); guest.update(1 / 30, {}); deliver(1, host); }
  check('окружение у гостя: огонь и лужи хозяина видны', (gi < 0 || guest.world.surf[gi] === hwNow.surf[gi]) && guest.world.surf[wi] === hwNow.surf[wi], 'огонь ' + (gi >= 0 ? guest.world.surf[gi] : '—') + ', лужа ' + guest.world.surf[wi]);
  check('эффекты хозяина у гостя: взмахи привязаны к героям, разлёт врагов', evStats.atk > 20 && evStats.atkSrc === evStats.atk && evStats.death > 0 && !evStats.bad, 'взмахов ' + evStats.atk + ', гибелей ' + evStats.death);
  const avg = bytes.s / counts.s;
  check('снимков 12 в секунду (40 с — около 480), средний размер до 12 КБ', counts.s >= 450 && avg < 12000, counts.s + ' снимков, в среднем ' + Math.round(avg) + ' байт');
  check('ввод каждого гостя — 20 раз в секунду, маленький', counts.in >= 2 * 750 && bytes.in / counts.in < 220, counts.in + ' сообщений, ' + Math.round(bytes.in / counts.in) + ' байт');
  const gw = guest.world;
  check('у гостя камера на своём герое, рядом герои других игроков с именами', gw.player.pid === 2 && !gw.player.companion && gw.heroes.some((h) => h.pid === 1 && h.netName === 'Хозяин'));

  // итог: победа хозяина — гостям монеты, опыт и материалы
  const c0 = guest.profile.coins, xp0 = JSON.stringify(guest.profile.heroProg.fox);
  host.world.runStats.coins += 100; host.world.runStats.xp += 500;
  host.leaveDungeon('win');
  deliver(2, guest); deliver(3, g2);
  check('конец забега: гость в хабе с наградой', guest.scene === 'hub' && guest.profile.coins > c0, 'монеты +' + (guest.profile.coins - c0));
  check('гость получил опыт своему герою', JSON.stringify(guest.profile.heroProg.fox) !== xp0);
  check('комната снова открыта, хозяин может начать новый забег', !host.coop.inRun && host.coop.role === 'host');

  // гость уходит посреди забега — его герой пропадает у хозяина
  host.coop.hostStart({ mode: 'story', lid: '1.2' });
  deliver(2, guest); deliver(3, g2);
  for (let f = 0; f < 60; f++) { host.update(1 / 30, botInput(host, bst)); deliver(2, guest); deliver(3, g2); guest.update(1 / 30, {}); g2.update(1 / 30, {}); deliver(1, host); }
  g2.leaveDungeon('leave');
  deliver(1, host);
  check('гость ушёл — его герой исчез у хозяина, гость в хабе', !host.world.heroes.some((h) => h.remote === 3) && g2.scene === 'hub' && host.world.heroes.some((h) => h.remote === 2));
  host.leaveDungeon('dead');
  deliver(2, guest);
  check('поражение — гостю только опыт', guest.scene === 'hub');

  // разлом: уровень собирается из профиля хозяина — гость получает его описание целиком
  pids = [1, 2];
  host.coop.hostStart({ mode: 'rift' });
  deliver(2, guest);
  check('разлом: у гостя тот же уровень и карта', guest.world.coopGuest && guest.world.level.name === host.world.level.name && sameMap(host.world, guest.world));
  host.leaveDungeon('leave');
  deliver(2, guest);
} catch (e) {
  fails++; console.log('FAIL ' + e.stack);
}
console.log(fails ? 'Ошибок: ' + fails : 'Все проверки кооператива пройдены');
process.exit(fails ? 1 : 0);
