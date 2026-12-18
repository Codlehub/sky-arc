// Напарник для проверок кооператива C# (CoopTest.cs): настоящие src/core/*.js, src/platform/net.js и server/coop_server.js.
//   node coop_peer.js serve           сервер на свободном порту + игра, которой управляют командами JSON по строкам stdin;
//                                     ответ на каждую команду — строка JSON в stdout
//   node coop_peer.js parity <файл>   эталон: хозяин JS с заданным seed, ввод по кадрам и все его сообщения (кроме отложенных часов)
// Запускает CoopTest.cs сам; отдельно запускать не нужно.
process.env.TZ = 'UTC';
const fs = require('fs'), path = require('path'), vm = require('vm'), os = require('os');
const ROOT = path.join(__dirname, '..', '..', '..');
const FILES = ['data/bundle.js'].concat(['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game', 'guide', 'tour', 'coop'].map((f) => 'src/core/' + f + '.js'));

function makeSA(fixed) {
  const ctx = { window: {}, console: { log() {}, warn() {}, error() {} }, performance: { now: () => Date.now() }, setTimeout: fixed ? () => 0 : setTimeout, clearTimeout, WebSocket, fetch };
  ctx.window = ctx; vm.createContext(ctx);
  if (fixed) vm.runInContext('Date.now = () => ' + fixed + '; Math.random = () => 0.5;', ctx);
  for (const f of FILES) vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
  const SA = ctx.SA;
  SA.DATA = SA.loadData(ctx.SKY_DATA);
  new SA.Game(SA.DATA, storage(), uiStub(newStats()));   // заводит SA.Profile и SA.Combat
  return { SA, ctx, D: SA.DATA, U: SA.U };
}
const uiStub = (st) => ({ onScene() {}, onEvents(evs) { for (const e of evs) { if (e.type === 'fx' && e.kind === 'atk') { st.atk++; if (e.src) st.atkSrc++; } if (e.type === 'fx' && e.kind === 'death') st.death++; if (e.type === 'sfx') st.sfx++; if (e.type === 'bossStart') st.boss++; } },
  openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {}, showBlessing() {}, toast(t) { st.toasts.push(t); }, banner(t) { st.banners.push(t); }, closePanel() {}, boss: null });
const newStats = () => ({ atk: 0, atkSrc: 0, death: 0, sfx: 0, boss: 0, toasts: [], banners: [] });
const storage = () => { const st = {}; return { get: (k) => st[k] || null, set: (k, v) => { st[k] = v; } }; };
function profile(E, hero, lvl, name) {
  const { SA, D } = E, p = SA.Profile.fresh();
  for (const l of D.levelOrder) p.cleared[l] = { count: 1, best: 1 };
  if (!p.ownedHeroes.includes(hero)) p.ownedHeroes.push(hero);
  p.activeHero = hero; p.heroProg[hero] = { level: lvl, xp: 0 };
  const best = Object.keys(D.weapons).filter((id) => D.weapons[id].cls === 'sword').sort((a, b) => D.weapons[b].atk - D.weapons[a].atk)[0];
  const wi = SA.Profile.addInstance(p, best); wi.plus = 5; p.equip.weapon = wi.uid; p.sets[0].weapon = wi.uid;
  p.settings.devSeason = 'off'; p.settings.devMoney = false; p.tutorialDone = true; p.netName = name;
  return p;
}
// бот: идёт к цели, бьёт
function botInput(E, game, st) {
  const { SA, U } = E, w = game.world, p = w.player, dg = w.dungeon;
  if (!dg) return { moveX: 0, moveY: 0 };
  if (st.w !== w) { st.w = w; st.flow = new SA.NavGrid.FlowField(w.nav, SA.World.PLAYER_R); st.t = 0; }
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
function followInput(E, game, hostKey) {
  const w = game.world, me = w.player, h = w.heroes.find((x) => String(x.pid) === String(hostKey));
  if (!h || !me) return { moveX: 0, moveY: 0 };
  const d = E.U.dist(me.x, me.y, h.x, h.y);
  if (d < 50) return { moveX: 0, moveY: 0, attack: true };
  return { moveX: (h.x - me.x) / d, moveY: (h.y - me.y) / d, attack: true };
}
// что построено из seed: сравнивается с C#
const mapSig = (w) => ({ deco: w.nav.proc.deco.length, bk: w.breakables.map((b) => [b.type, b.tx, b.ty]), npcs: w.npcs.map((n) => [n.id, Math.round(n.x * 100) / 100, Math.round(n.y * 100) / 100]), traps: (w.traps || []).map((t) => [t.kind, t.tx, t.ty]),
  rooms: w.dungeon.all.map((r) => [r.id, r.waves]), level: w.level.name, mode: w.mode, tier: w.tier, seed: w.seed });
function state(E, game) {
  const w = game.world, r = (v) => Math.round(v * 10) / 10;
  return {
    scene: game.scene, coopGuest: !!w.coopGuest, role: game.coop ? game.coop.role : null, inRun: !!(game.coop && game.coop.inRun), players: game.coop ? game.coop.players : [],
    heroes: w.heroes.map((h) => ({ pid: String(h.pid), id: h.id, x: r(h.x), y: r(h.y), hp: Math.round(h.hp), name: h.netName || '', remote: h.remote || 0, weapon: h.weapon && h.weapon.id, ult: h.ultId || '' })),
    enemies: w.enemies.filter((e) => !e.dead).map((e) => ({ n: w.coopGuest ? e.nid : (game.coop && game.coop.ids.get(e)) || 0, type: e.type, x: r(e.x), y: r(e.y), hp: Math.round(e.hp * 100) / 100 })),
    loot: w.loot.length, chests: w.chests.map((c) => [r(c.x), r(c.y), !!c.opened]), portals: w.portals.length, broken: w.breakables.filter((b) => b.dead).length,
    rooms: w.dungeon ? w.dungeon.all.map((q) => (q.active ? 1 : 0) | (q.cleared ? 2 : 0)) : [], arena: w.arena ? w.arena.objects.map((o) => o.type) : null,
    coins: game.profile.coins, xp: JSON.stringify(game.profile.heroProg[game.profile.activeHero]), kills: w.runStats ? w.runStats.kills : 0,
  };
}

// ---------- эталон ----------
function parity(file) {
  const NOW = 1764000123456, E = makeSA(NOW), { SA, D, U } = E, DT = 1 / 30;
  const runs = [];
  for (const spec of [{ name: 'сюжет 1.1', s: { mode: 'story', lid: '1.1' }, frames: 900 }, { name: 'разлом', s: { mode: 'rift' }, frames: 450 }, { name: 'босс 1.5', s: { mode: 'story', lid: '1.5' }, frames: 900, boss: true }, { name: 'босс 4.5', s: { mode: 'story', lid: '4.5' }, frames: 700, boss: true }]) {
    const prs = [profile(E, 'hunter', 30, 'Хозяин'), profile(E, 'fox', 20, 'Лиса'), profile(E, 'golem', 12, 'Голем')];
    prs[1].mounts = { owned: ['wolf'].filter((m) => D.sys.mounts[m]), active: Object.keys(D.sys.mounts)[0] };
    const run = { name: spec.name, spec: spec.s, boss: !!spec.boss, profiles: prs.map((p) => JSON.stringify(p)), out: [], hellos: [], frames: [] };
    const host = new SA.Game(D, storage(), uiStub(newStats()));
    host.profile = JSON.parse(run.profiles[0]);
    host.startHub();
    for (let i = 1; i < 3; i++) {
      const g = new SA.Game(D, storage(), uiStub(newStats())); g.profile = JSON.parse(run.profiles[i]);
      const c = new SA.Coop.Coop(g, { send() {}, lock() {}, leave() {} });
      run.hellos.push(JSON.parse(JSON.stringify(c.loadout())));
    }
    host.coop = new SA.Coop.Coop(host, { send: (to, d) => run.out.push({ f: run.frames.length, to: String(to), d: JSON.parse(JSON.stringify(d)) }), lock: (on) => run.out.push({ f: run.frames.length, lock: !!on }), leave() {} });
    host.coop.joined('TEST', 1, true, [{ pid: 1, name: 'Хозяин', host: true }, { pid: 2, name: 'Лиса' }, { pid: 3, name: 'Голем' }]);
    host.coop.onMessage(2, run.hellos[0]); host.coop.onMessage(3, run.hellos[1]);
    run.err = host.coop.hostStart(spec.s);
    run.sig = mapSig(host.world);
    if (spec.boss) {
      const w = host.world, dg = w.dungeon;
      for (const r of dg.rooms) r.cleared = true;
      for (const h of w.heroes) { h.x = dg.bossRoom.x; h.y = dg.bossRoom.y + 40; }
    }
    const st = {}, cnt = [0, 0];
    for (let f = 0; f < spec.frames; f++) {
      const w = host.world;
      for (const h of w.heroes) h.hp = h.maxHp;
      const ins = [];
      if (f % 2 === 0) for (let k = 0; k < 2; k++) {
        if (f % (50 + k * 20) === 0) cnt[k]++;
        const a = f * 0.05 + k * 2;
        ins.push([k + 2, { k: 'in', mx: Math.round(Math.cos(a) * 100) / 100, my: Math.round(Math.sin(a) * 100) / 100, at: f % 40 < 30 ? 1 : 0, au: k, ad: k ? [0.6, 0.8] : null, dodge: cnt[k], skill: cnt[k], ult: cnt[k] >> 1, potion: 0, interact: cnt[k] }]);
      }
      for (const [pid, d] of ins) host.coop.onMessage(pid, d);
      const inp = botInput(E, host, st);
      run.frames.push({ inp: [inp.moveX, inp.moveY, inp.attack ? 1 : 0, inp.skill ? 1 : 0, inp.ult ? 1 : 0], ins });
      host.update(DT, inp);
    }
    host.coop.setPlayers([{ pid: 1, name: 'Хозяин', host: true }, { pid: 3, name: 'Голем' }], 2);
    run.kills = host.world.runStats.kills;
    host.leaveDungeon('win');
    runs.push(run);
  }
  fs.writeFileSync(file, JSON.stringify({ now: NOW, dt: DT, runs }));
}

// ---------- команды ----------
async function serve() {
  const { start } = require(path.join(ROOT, 'server', 'coop_server.js'));
  const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'skyarc_coop_peer_'));
  const srv = await start({ port: 0, host: '127.0.0.1', dataDir, quiet: true, rateScale: 0 });
  const E = makeSA(0), { SA, D } = E, st = newStats();
  vm.runInContext(fs.readFileSync(path.join(ROOT, 'src/platform/net.js'), 'utf8'), E.ctx, { filename: 'net.js' });
  const game = new SA.Game(D, storage(), uiStub(st));
  SA.game = game;
  game.profile = profile(E, 'golem', 25, 'Браузер');
  game.profile.settings.netUrl = 'http://127.0.0.1:' + srv.port;
  game.startHub();
  let errs = 0, lastErr = '';
  const guard = (fn) => { try { fn(); } catch (e) { errs++; lastErr = e.stack.split('\n').slice(0, 4).join(' | '); } };
  const c = game.coop = new SA.Coop.Coop(game, { send: SA.Net.send, lock: SA.Net.lock, leave: SA.Net.leave });
  const netErrs = [];
  SA.Net.on('joined', (d) => guard(() => c.joined(d.code, d.pid, d.host, d.players)));
  SA.Net.on('players', (d) => guard(() => c.setPlayers(d.players, d.left)));
  SA.Net.on('msg', (m) => guard(() => c.onMessage(m.from, m.d)));
  SA.Net.on('closed', (d) => guard(() => c.closed(d.reason)));
  SA.Net.on('error', (d) => netErrs.push(d.msg));
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const until = async (fn, ms) => { const t = Date.now(); while (!fn()) { if (Date.now() - t > (ms || 5000)) throw new Error('не дождались'); await sleep(5); } };
  const bst = {};
  async function run(o) {
    for (let f = 0; f < o.frames; f++) {
      guard(() => {
        const w = game.world;
        if (o.immortal && !w.coopGuest) for (const h of w.heroes) h.hp = h.maxHp;
        const inp = o.mode === 'bot' ? botInput(E, game, bst) : o.mode === 'follow' ? followInput(E, game, o.host) : o.mode === 'move' ? { moveX: o.mx, moveY: o.my } : { moveX: 0, moveY: 0 };
        game.update(1 / 30, inp);
      });
      await sleep(o.ms === undefined ? 6 : o.ms);
    }
  }
  const cmds = {
    create: async () => { await SA.Net.create(game.profile.netName); await until(() => c.role === 'host'); return { code: c.code, pid: c.me }; },
    join: async (o) => { await SA.Net.join(o.code, game.profile.netName); await until(() => c.role === 'guest' || netErrs.length); return { pid: c.me, role: c.role, err: netErrs.pop() || null }; },
    start: async (o) => { const err = c.hostStart(o.spec); return { err, sig: err ? null : mapSig(game.world) }; },
    sig: async () => mapSig(game.world),
    waitRun: async () => { await until(() => game.world.coopGuest); return { sig: mapSig(game.world) }; },
    waitHub: async () => { await until(() => game.scene === 'hub'); return {}; },
    run: async (o) => { await run(o); return state(E, game); },
    state: async () => state(E, game),
    stats: async () => Object.assign({ errs, lastErr }, st),
    boss: async () => { const w = game.world, dg = w.dungeon; for (const r of dg.rooms) r.cleared = true; for (const h of w.heroes) { h.x = dg.bossRoom.x; h.y = dg.bossRoom.y + 40; } return {}; },
    reward: async (o) => { game.world.runStats.coins += o.coins; game.world.runStats.xp += o.xp; game.world.runStats.items[o.item] = o.n; return {}; },
    end: async (o) => { game.leaveDungeon(o.reason); return state(E, game); },
    leave: async () => { c.leave(); return {}; },
    top: async (o) => ({ top: await SA.Net.top(o.board, o.key, 10) }),
    submit: async (o) => SA.Net.submit(o.board, o.key, o.row),
    quit: async () => { setTimeout(() => process.exit(0), 50); return {}; },
  };
  console.log(JSON.stringify({ ready: true, port: srv.port }));
  require('readline').createInterface({ input: process.stdin }).on('line', async (line) => {
    let o; try { o = JSON.parse(line); } catch (e) { return; }
    try { console.log(JSON.stringify({ id: o.id, ok: await cmds[o.cmd](o) })); }
    catch (e) { console.log(JSON.stringify({ id: o.id, err: String(e && e.stack) })); }
  }).on('close', () => process.exit(0));
}

if (process.argv[2] === 'parity') parity(process.argv[3]);
else serve();
