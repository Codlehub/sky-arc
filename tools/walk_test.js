// Тест проходимости «как человек с клавиатурой»: на каждой карте герой идёт от входа к каждой комнате и точке
// (NPC, сундук, выход), нажимая только 8 направлений WASD (направление пути округляется до 45°).
// Если 3 с нет прогресса — фиксируем место застревания. Запуск: node tools/walk_test.js [map ...]
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const ctx = { console, Math, Date, performance: { now: () => Date.now() } }; ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game']) load('src/core/' + f + '.js');
const SA = ctx.SA, U = SA.U, D = SA.loadData(ctx.SKY_DATA);
SA.Profile.init(D); SA.Combat.init(D);
const only = process.argv.slice(2);
let fails = 0;
// карты: нарисованные (data/nav) + процедурные — лобби и данжи нескольких генераций
const MAPS = {};
for (const k of Object.keys(D.nav)) MAPS[k] = () => D.nav[k];
MAPS.proc_lobby = () => SA.ProcGen.lobby();
for (const seed of [1, 2, 3, 7, 42, 99, 512, 2024]) MAPS['proc_d' + seed] = () => SA.ProcGen.dungeon({ seed, combat: 3 + (seed % 3), specials: ['shop', 'forge', 'chest'] });
// данж каждого уровня со своими стихийными элементами (громоотводы, сакуры, лава…)
D.levelOrder.forEach((lid, i) => { MAPS['proc_' + lid] = () => SA.ProcGen.dungeon({ seed: 300 + i * 17, combat: 4, specials: ['shop', 'forge', 'chest'], floor: D.levels[lid].floor, level: lid }); });
for (const map of Object.keys(MAPS)) {
  if (only.length && !only.includes(map)) continue;
  const nav = new SA.NavGrid(MAPS[map]());
  const w = new SA.World({ data: D, profile: SA.Profile.fresh(), nav, kind: 'hub', spawn: nav.start });
  const p = w.player, flow = new SA.NavGrid.FlowField(nav, SA.World.PLAYER_R);
  const targets = nav.rooms.map((r) => ({ id: 'комната ' + r.id, x: r.x, y: r.y, tol: Math.min(r.r * 0.5, 60) }))
    .concat(Object.entries(nav.points).map(([k, v]) => ({ id: 'точка ' + k, x: v[0], y: v[1], tol: 40 })));
  const stuck = [];
  for (const t of targets) {
    // цель — ближайшая клетка пола (точка NPC может стоять на краю клумбы/пьедестала, взаимодействие — в радиусе)
    const snapT = nav.nearestFree(t.x, t.y, p.r, 12, (x, y) => nav.isReach(x, y));
    if (snapT) { t.tol += U.dist(snapT[0], snapT[1], t.x, t.y); t.x = snapT[0]; t.y = snapT[1]; }
    p.x = nav.start[0]; p.y = nav.start[1];
    const s0 = nav.nearestFree(p.x, p.y, p.r, 40, (x, y) => nav.isReach(x, y)); p.x = s0[0]; p.y = s0[1];
    flow.build(t.x, t.y);
    let time = 0, lastProg = 0, best = Infinity, ok = false;
    while (time < 90) {
      const d = U.dist(p.x, p.y, t.x, t.y);
      if (d < t.tol) { ok = true; break; }
      const fd = flow.distAt(p.x, p.y);
      if (fd >= 0 && fd < best - 0.5) { best = fd; lastProg = time; }
      if (time - lastProg > 3) break;
      let dir = flow.dir(p.x, p.y) || [(t.x - p.x) / d, (t.y - p.y) / d];
      // клавиатура: только 8 направлений
      const a = Math.round(Math.atan2(dir[1], dir[0]) / (Math.PI / 4)) * (Math.PI / 4);
      w.updateHero(p, 1 / 60, { moveX: Math.round(Math.cos(a)), moveY: Math.round(Math.sin(a)) });
      time += 1 / 60;
    }
    if (!ok) stuck.push(t.id + ' — застрял у (' + Math.round(p.x / nav.scale) + ',' + Math.round(p.y / nav.scale) + ') px карты');
  }
  if (stuck.length) fails++;
  console.log((stuck.length ? 'FAIL ' : 'OK   ') + map + ': целей ' + targets.length + (stuck.length ? '\n     ' + stuck.join('\n     ') : ''));
}
console.log(fails ? 'Карт с проблемами: ' + fails : 'Все цели на всех картах достижимы клавиатурой');
process.exit(fails ? 1 : 0);
