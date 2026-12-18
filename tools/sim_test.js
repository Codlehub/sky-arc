// Headless-проверка ядра: прогоняет каждый уровень (комнаты + босс) с ботом-игроком.
// Ловит исключения в паттернах боссов/ИИ и проверяет, что монстры, лут и сундуки стоят на достижимых клетках.
// Запуск: node tools/sim_test.js [levelId ...]
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const ctx = { window: {}, console, Math, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game']) load('src/core/' + f + '.js');
const PARTY = +(process.env.PARTY || 0);   // PARTY=4 — прогон с пати из 5 героев
const SA = ctx.SA;
const D = SA.loadData(ctx.SKY_DATA);
const store = {};
const storage = { get: (k) => store[k] || null, set: (k, v) => { store[k] = v; } };
const ui = { onScene() {}, onEvents() {}, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {} };
const game = new SA.Game(D, storage, ui);

let only = process.argv.slice(2);
let fails = 0;
const U = SA.U;
// --bosses: каждый босс на арене уровня 1.1 (проверка всех паттернов, пока не у всех уровней есть карты)
if (only[0] === '--bosses') {
  const base = D.levels['1.1'];
  only = [];
  for (const bid of Object.keys(D.bosses)) {
    const id = 'B:' + bid;
    D.levels[id] = Object.assign({}, base, { id, name: D.bosses[bid].name, boss: Object.assign({}, base.boss, { id: bid }), lvl: 5, finale: 'boss' });
    D.levelOrder.push(id); only.push(id);
  }
}
for (const lid of D.levelOrder) {
  if (only.length && !only.includes(lid)) continue;
  const L = D.levels[lid];
  game.profile = SA.Profile.fresh();
  game.profile.heroProg.hunter = { level: L.lvl, xp: 0 };
  for (const l of D.levelOrder) { if (l === lid) break; game.profile.cleared[l] = { count: 1, best: 1 }; }
  // оружие и броня уровня этажа (обычный крафт/магазин, без реликвий), +2 улучшения
  const wid = Object.keys(D.weapons).filter((id) => D.weapons[id].floor === L.floor && !D.weapons[id].relic && D.weapons[id].cls === 'sword').sort((a, b) => D.weapons[b].atk - D.weapons[a].atk)[0]
    || Object.keys(D.weapons).filter((id) => D.weapons[id].floor === L.floor && !D.weapons[id].relic).sort((a, b) => D.weapons[b].atk - D.weapons[a].atk)[0];
  const aid = Object.keys(D.armor).filter((id) => D.armor[id].floor === L.floor).sort((a, b) => D.armor[b].def - D.armor[a].def)[0];
  const wi = SA.Profile.addInstance(game.profile, wid); wi.plus = 2; game.profile.equip.weapon = wi.uid; game.profile.sets[0].weapon = wi.uid;
  game.profile.equip.armor = SA.Profile.addInstance(game.profile, aid).uid;
  if (PARTY) {
    game.profile.ownedHeroes = D.heroOrder.filter((id) => D.heroes[id].art);
    game.profile.party = game.profile.ownedHeroes.filter((id) => id !== 'hunter').slice(0, PARTY);
    for (const id of game.profile.ownedHeroes) game.profile.heroProg[id] = { level: L.lvl, xp: 0 };   // у каждого героя свой уровень
  }
  const err = game.startLevel(lid);
  if (err) { console.log(lid, 'ERR', err); fails++; continue; }
  const w = game.world, nav = w.nav, dg = w.dungeon;
  const problems = [];
  let t = 0, bossSeen = false, rewardSeen = false, botT = 0;
  const dt = 1 / 30;
  const botFlow = new SA.NavGrid.FlowField(nav, SA.World.PLAYER_R);
  try {
    // бот: идёт к цели по полю потока, бьёт, уворачивается; бессмертен для проверки длинных боёв
    while (t < 900 && !dg.finished) {   // бот не оптимален: на 5.5 ему бывает нужно больше 10 минут
      const p = w.player;
      p.hp = p.maxHp;
      let mx = 0, my = 0;
      const tgt = dg.active ? (w.enemies.find((e) => !e.dead && !e.spawnT) || null) : dg.objective;
      if (tgt) {
        let d = null;
        if (dg.active) {
          if ((botT -= dt) <= 0) { botT = 0.4; botFlow.build(tgt.x, tgt.y); }
          d = botFlow.dir(p.x, p.y);
          const dd = U.dist(p.x, p.y, tgt.x, tgt.y);
          if (dd < 90 && dd >= 30 && nav.los(p.x, p.y, tgt.x, tgt.y)) {
            const a = U.angTo(p.x, p.y, tgt.x, tgt.y), probe = { x: p.x, y: p.y, r: p.r, reachOnly: true };
            if (nav.move(probe, Math.cos(a) * 3, Math.sin(a) * 3) && U.dist(probe.x, probe.y, tgt.x, tgt.y) < dd - 1) d = [Math.cos(a), Math.sin(a)];
          }
          if (dd < 30 || !d) { const a = U.angTo(p.x, p.y, tgt.x, tgt.y); d = [-Math.sin(a), Math.cos(a)]; }
        }
        else d = dg.objectiveDir();
        if (d) { mx = d[0]; my = d[1]; }
      }
      const inp = { moveX: mx, moveY: my, attack: true, dodge: Math.random() < 0.01, skill: Math.random() < 0.02, ult: true, potion: false, interact: false, clickX: null, clickY: null };
      w.update(dt, inp);
      for (const ev of w.events) if (ev.type === 'reward') rewardSeen = true;
      w.events.length = 0;
      for (const e of w.enemies) {
        if (e.isBoss || e.mini) bossSeen = true;
        if (e.dead || e.decoyOf) continue;
        if (!nav.isWalk(e.x, e.y)) problems.push('враг ' + e.type + ' в стене ' + Math.round(e.x) + ',' + Math.round(e.y));
        else if (!nav.isReach(e.x, e.y)) problems.push('враг ' + e.type + ' вне зоны досягаемости героя ' + Math.round(e.x) + ',' + Math.round(e.y));
      }
      // лут внутри закрытой комнаты — в её зоне досягаемости; лут снаружи (из прошлых комнат) — в общей
      const globalReach = (x, y) => { const cx = nav.cx(x), cy = nav.cy(y); return nav.inside(cx, cy) && nav.reach[cy * nav.w + cx] === 1; };
      for (const l of w.loot) {
        if (l.t < l.pop) continue;
        const inRoom = dg.active && nav.inRegion(dg.active.reg, l.tx, l.ty);
        if (inRoom ? !nav.isReach(l.tx, l.ty) : !globalReach(l.tx, l.ty)) problems.push('лут в недоступном месте ' + Math.round(l.tx) + ',' + Math.round(l.ty));
      }
      if (!nav.isWalk(p.x, p.y)) problems.push('герой в стене');
      else if (!nav.isReach(p.x, p.y)) problems.push('герой вне проверенной зоны ' + Math.round(p.x) + ',' + Math.round(p.y));
      t += dt;
    }
    for (const c of w.chests) if (!nav.isReach(c.x, c.y)) problems.push('сундук недоступен');
    for (const pt of w.portals) if (!nav.isReach(pt.x, pt.y)) problems.push('портал недоступен');
  } catch (e) {
    problems.push('ИСКЛЮЧЕНИЕ: ' + e.stack.split('\n').slice(0, 3).join(' | '));
  }
  if (!dg.finished) {
    problems.push('комнаты: ' + dg.all.map((r) => r.id + (r.cleared ? '✓' : r.active ? '*' : '·') + (r.wave ? 'w' + r.wave : '')).join(' ') +
      ' | игрок ' + Math.round(w.player.x) + ',' + Math.round(w.player.y) + ' | враги: ' + w.enemies.filter((e) => !e.dead).map((e) => e.type + '@' + Math.round(e.x) + ',' + Math.round(e.y) + ' ' + e.state + ' hp' + e.hp).join('; '));
  }
  // финал уровня: босс (x.5), мини-босс (x.3) или портал дальше без босса; разлом и тест боссов — всегда с боссом
  const fin = dg.finale, needBoss = fin !== 'exit';
  if (!w.portals.length) problems.push('нет портала после уровня');
  if (fin === 'boss' && dg.mode === 'story' && !w.portals.some((q) => q.home)) problems.push('нет выхода в хаб после босса этажа');
  if (fin !== 'boss' && w.portals.some((q) => q.home)) problems.push('выход в хаб до босса этажа');
  const ok = dg.finished && bossSeen === needBoss && problems.length === 0;
  if (!ok) fails++;
  const uniq = [...new Set(problems)].slice(0, 5);
  const what = fin === 'exit' ? 'без босса' + (bossSeen ? ' — НО БОСС БЫЛ' : '') : (fin === 'mini' ? 'мини-босс ' : 'босс ') + (bossSeen ? 'был' : 'НЕ появился');
  console.log((ok ? 'OK  ' : 'FAIL') + ' ' + lid + ' ' + L.name + ' — ' + Math.round(t) + ' с, ' + what + (dg.finished ? ', пройден' : ', не пройден') + (uniq.length ? '\n     ' + uniq.join('\n     ') : ''));
}
console.log(fails ? 'Проблем: ' + fails : 'Все уровни пройдены ботом без ошибок');
process.exit(fails ? 1 : 0);
