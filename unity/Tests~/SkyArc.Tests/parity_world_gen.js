// Эталон для проверки паритета C# с JS по части «C — мир» (world.js, combat.js, env.js):
// запускает настоящие src/core в node и пишет parity_world.json. Проверяющая сторона — ParityWorld.cs (команда world в Program.cs).
// Запуск: node parity_world_gen.js
//
// Что внутри:
//  1) прямые вызовы SA.Combat (elementMult, playerHit, playerTakes, applyElement, inShape) и чистых функций мира;
//  2) сцены: мир строится, как в игре (хаб на нарисованной карте и на процедурном лобби, данж на процедурной и нарисованной карте),
//     по кадрам подаётся записанный ввод и «операции» (прямые вызовы мира: маунт, лут, сундук, урон, стихии…),
//     после каждого кадра пишется свёртка состояния (герой, снаряды, зоны, лут, маунты, предметы, поверхности, ГСЧ, события).
//     Обычная сцена идёт через w.update (врагов нет — ИИ части D не нужен). Сцена «стенд» — с неподвижными врагами-манекенами:
//     вместо w.update — тот же цикл без ИИ, погоды, питомца, союзников и данжа (benchStep — одинаковый в JS и C#).
//     Сцена с env: после шага мира — SA.Env.update(w, dt) с данжем-заглушкой {active, current} (данж части E не нужен).
// PW_DEBUG=1 — печатать, сколько раз в каждой сцене вызваны основные функции мира (для подбора сценариев).
process.env.TZ = 'UTC';   // местное время профиля (праздники) — UTC; в C# U.LocalTime тоже UTC
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..', '..', '..');

function mulberry(seed) {
  let s = seed >>> 0;
  return () => {
    s = (s + 0x6D2B79F5) >>> 0;
    let t = s;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const NOW = 1700000000000;
let rnd = mulberry(1), randCalls = 0;
const M = {};
for (const k of Object.getOwnPropertyNames(Math)) M[k] = Math[k];
M.random = () => { randCalls++; return rnd(); };
// Math.hypot, sin, cos, atan2, exp — настоящие: ядро C# считает их как V8 (JsMath.cs)
function FakeDate() { return new Date(NOW); }
FakeDate.now = () => NOW;

const ctx = { window: {}, console, Math: M, Date: FakeDate, performance: { now: () => 0 }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'env', 'world']) load('src/core/' + f + '.js');
const SA = ctx.SA, U = SA.U, D = SA.loadData(ctx.SKY_DATA), P = SA.Profile, C = SA.Combat, E = SA.Env, PG = SA.ProcGen, W = SA.World;
SA.DATA = D;
P.init(D); C.init(D);
// счётчик U.uid: в JS он начинается с Date.now() % 100000 (= 0 при фиксированных часах) и растёт на каждом вызове
let uidCalls = 0;
{ const u0 = U.uid; U.uid = (p) => { uidCalls++; return u0(p); }; }
const reset = (seed) => { rnd = mulberry(seed); randCalls = 0; };

const out = { combat: {}, pure: {}, scenes: [] };

// ======================================================================
// 1. Прямые вызовы SA.Combat
// ======================================================================
{
  const els = Object.keys(D.elements).concat(['', 'none']);
  out.combat.elementMult = [];
  for (const a of els) for (const b of els) out.combat.elementMult.push([a, b, C.elementMult(a, b)]);

  const gen = mulberry(4242), pick = (arr) => arr[Math.floor(gen() * arr.length)], elist = Object.keys(D.elements);
  out.combat.hits = [];
  for (let i = 0; i < 600; i++) {
    const el = pick(elist), tEl = gen() < 0.1 ? null : pick(elist);
    const player = {
      weapon: { el, atk: Math.floor(gen() * 140) + 10, critBonus: gen() < 0.5 ? 0 : gen() * 0.2 }, dmgMul: 0.8 + gen(), x: gen() * 400, y: gen() * 400,
      elBonus: gen() < 0.3 ? { [el]: 1.15 + gen() } : {}, buffTime: gen() < 0.3 ? 1 : 0, buffMult: 1.3, decoyBuff: gen() < 0.3 ? 2 : 0, critBonus: gen() < 0.3 ? 0.06 : 0,
      tal: gen() < 0.4 ? { weak: gen() * 0.3 } : null,
    };
    const st = {};
    for (const k of ['wet', 'mark', 'corrupt', 'exposed']) if (gen() < 0.25) st[k] = gen() < 0.8 ? 1 : 0;
    if (gen() < 0.3) { st.curse = 1; st.curseStacks = 1 + Math.floor(gen() * 3); }
    if (gen() < 0.3) { st.sunder = 1; st.sunderStacks = 1 + Math.floor(gen() * 5); }
    const target = {
      el: tEl, x: gen() * 400, y: gen() * 400, face: gen() * 6.28 - 3.14, vulnTime: gen() < 0.3 ? 1 : 0, shieldTime: gen() < 0.2 ? 1 : 0, front: gen() < 0.3 ? 0.4 : 0, status: st,
    };
    const baseMult = 0.3 + gen() * 3;
    const opts = gen() < 0.4 ? null : { el: gen() < 0.5 ? pick(elist) : undefined, noBuff: gen() < 0.3, ignoreFront: gen() < 0.3 };
    const r1 = gen(), r2 = gen();
    const input = JSON.parse(JSON.stringify({ player, target, baseMult, opts, r1, r2 }));
    const seq = [r1, r2]; let si = 0;
    M.random = () => seq[si++];
    const res = C.playerHit(player, target, baseMult, opts);
    M.random = () => { randCalls++; return rnd(); };
    input.res = [res.dmg, res.crit, res.weak, res.resist, res.el, si]; input.decoyAfter = player.decoyBuff;
    out.combat.hits.push(input);
  }
  out.combat.takes = [];
  for (const [raw, def] of [[10, 0], [33.3, 7], [120, 82], [1, 500], [57.5, 15], [999, 164], [0, 0], [7.5, 0], [12.5, 25]]) out.combat.takes.push([raw, def, C.playerTakes({ def }, raw)]);
  out.combat.apply = [];
  for (const el of Object.keys(D.elements).concat(['', 'none'])) for (const boss of [false, true]) for (const pre of [{}, { ccImmune: 1, burn: 2, burnStacks: 3, burnDps: 9, toxinStacks: 1, toxinDps: 2, curseStacks: 2, slow: 0.5, slowPct: 0.4, stun: 0.2, sunderStacks: 5 }]) {
    for (const r of [0.01, 0.5, 0.99]) {
      const target = { status: Object.assign({}, pre) };
      let n = 0; M.random = () => { n++; return r; };
      C.applyElement(target, el, 37, boss);
      M.random = () => { randCalls++; return rnd(); };
      out.combat.apply.push({ el, boss, pre, r, n, status: target.status });
    }
  }
  out.combat.inShape = [];
  {
    const g = mulberry(555);
    for (let i = 0; i < 1500; i++) {
      const kinds = ['circle', 'ring', 'cone', 'arc', 'line'], kind = kinds[Math.floor(g() * 5)];
      const s = { kind, x: g() * 300, y: g() * 300, r: 20 + g() * 200, r1: g() * 100, r2: 100 + g() * 100, gapA: g() * 6.28 - 3.14, gapW: g() < 0.5 ? 0 : g() * 2, a: g() * 6.28 - 3.14, w: g() * 3, len: g() * 300 };
      const px = g() * 400, py = g() * 400, pr = g() < 0.3 ? 0 : g() * 20;
      out.combat.inShape.push([s, px, py, pr, C.inShape(s, px, py, pr)]);
    }
  }
}

// ======================================================================
// 2. Чистые функции мира: вид атаки для всех оружий и архетипов, константы, groundAt/tileOf
// ======================================================================
{
  out.pure.consts = [W.PLAYER_R, W.ULT_MAX, W.STAMINA_MAX, W.REVIVE_TIME, E.S_GRASS, E.S_FIRE, E.S_ASH, E.S_PUDDLE, E.S_SHOCK];
  const p = P.fresh(), w0 = { profile: p };
  out.pure.attackKind = [];
  for (const id of Object.keys(D.weapons)) for (const arch of [undefined, 'a', 'b', 'c']) {
    const st = P.weaponStats(p, { uid: 'x', id, plus: 0, arch, extras: [] });
    const h = { weapon: st };
    const r = [];
    for (const last of [false, true]) for (const charged of [false, true]) r.push(W.prototype.attackKind.call(w0, h, last, charged));
    out.pure.attackKind.push([id, arch || null, r]);
  }
}

// ======================================================================
// 3. Сцены
// ======================================================================
const num = (v) => (v === undefined || v === null ? 0 : typeof v === 'boolean' ? (v ? 1 : 0) : Number.isFinite(v) ? v : Number.isNaN(v) ? 'NaN' : v > 0 ? 'Inf' : '-Inf');
const str = (v) => (v === undefined || v === null ? '' : String(v));
const sum = (a, f) => { let s = 0; for (const x of a) { const v = f(x); s += v === undefined ? 0 : v; } return num(s); };   // нет поля — 0 (как у поля C# по умолчанию)
const DT = 1 / 60;

function heroDigest(d, w, h) {
  const st = h.status;
  d.push(num(h.x), num(h.y), num(h.hp), num(h.maxHp), num(h.armor), num(h.maxArmor), num(h.armorT), num(h.stamina), num(h.ult), num(h.ultCd), num(h.skillCd),
    num(h.potionCd), num(h.iframe), num(h.hurt), num(h.atkTimer), num(h.combo), num(h.comboReset), num(h.swing), num(h.swingDur), num(h.swingDir), num(h.swingA), num(h.shot),
    num(h.chargeT), num(h.swapT), num(h.castT), str(h.castKind), num(h.face), str(h.dir), num(h.moving), num(h.walkT),
    h.dash ? num(h.dash.t) : -1, h.dash ? num(h.dash.vx) : 0, h.dash ? num(h.dash.vy) : 0, h.mount ? str(h.mount.id) : '',
    num(h.guardTime), num(h.guardMult), num(h.buffTime), num(h.buffMult), num(h.shieldHp), num(h.shieldT), num(h.hasteT), num(h.rush), num(h.decoyBuff),
    num(h.dmgMul), num(h.speed), num(h.def), num(h.leech), num(h.critBonus), str(h.weapon.id), str(h.skillId), str(h.ultId),
    h.atk ? str(h.atk.kind) : '', num(h.atkSeq), h.target ? w.enemies.indexOf(h.target) : -1, num(h.down), num(h.dead),
    num(st.burn), num(st.poison), num(st.slow), num(st.curse), num(st.shock), num(st.shockImm), num(h.dotT), num(h.ivx), num(h.ivy), num(h.aimA),
    num(h.setCd[0]), num(h.setCd[1]), num(h.potions), num(h.carry), num(h.vx), num(h.vy), num(h.reviveT), num(h.ultGate), num(h.eludeGate), num(h.wardGate), num(h.chainGate), num(h.graceGate));
}
function evDigest(d, w) {
  d.push(w.events.length);
  for (const ev of w.events) {
    d.push(str(ev.type), str(ev.kind), str(ev.name), str(ev.text), str(ev.sub), str(ev.style), typeof ev.v === 'string' ? ev.v : num(ev.v), str(ev.color),
      num(ev.x), num(ev.y), num(ev.r), num(ev.power), num(ev.a), num(ev.big), num(ev.crit), num(ev.small), str(ev.tag), str(ev.el), str(ev.id), num(ev.n), num(ev.temp));
  }
}
function itemId(p, uid) { const i = uid && P.itemByUid(p, uid); return i ? i.id : ''; }
function digest(w) {
  const d = [], p = w.player, pr = w.profile;
  d.push(randCalls, w._rc, num(w.time), num(w.hitStop), w.heroes.length);
  heroDigest(d, w, p);
  const PJ = w.projectiles;
  d.push(PJ.length, sum(PJ, (x) => x.x), sum(PJ, (x) => x.y), sum(PJ, (x) => x.vx), sum(PJ, (x) => x.vy), sum(PJ, (x) => x.life), sum(PJ, (x) => x.mult), sum(PJ, (x) => x.pierce), sum(PJ, (x) => x.r),
    PJ.map((x) => str(x.kind) + ':' + str(x.el) + ':' + (x.homing ? 1 : 0) + (x.ghost ? 1 : 0) + (x.ret ? 1 : 0) + (x.back ? 1 : 0) + (x.burst ? 1 : 0) + ':' + str(x.color) + ':' + str(x.icon) + ':' + num(x.splash) + ':' + num(x.ric)).join('|'));
  const HZ = w.hazards;
  d.push(HZ.length, sum(HZ, (z) => z.shape.x), sum(HZ, (z) => z.shape.y), sum(HZ, (z) => z.t), sum(HZ, (z) => z.active), sum(HZ, (z) => z.age), sum(HZ, (z) => num(z.tickT)), sum(HZ, (z) => num(z.mult)),
    HZ.map((z) => str(z.owner) + ':' + str(z.shape.kind) + ':' + str(z.color) + ':' + (z.persist ? 1 : 0) + (z.fired ? 1 : 0) + (z.vortex ? 1 : 0) + ':' + num(z.slow) + ':' + num(z.dmg)).join('|'));
  d.push(w.loot.length);
  for (const l of w.loot) d.push(str(l.kind), str(l.id), num(l.n), num(l.x), num(l.y), num(l.t), num(l.age), num(l.pop), num(l.magnet), num(l.weapon), str(l.uid));
  d.push(w.decoys.length, sum(w.decoys, (x) => x.x), sum(w.decoys, (x) => x.y), sum(w.decoys, (x) => x.t));
  d.push(w.turrets.length, sum(w.turrets, (x) => x.t), sum(w.turrets, (x) => x.cd), sum(w.turrets, (x) => x.x));
  d.push(w.mounts.length);
  for (const m of w.mounts) d.push(str(m.id), num(m.x), num(m.y), num(m.hp), m.rider ? 1 : 0, num(m.cd), num(m.trailT), num(m.face), num(m.moving), num(m.flash), num(m.walkT), num(m.own), num(m.wild));
  const BK = w.breakables.filter((b) => !b.dead);
  d.push(w.breakables.length, BK.length, sum(BK, (b) => b.hp), sum(w.breakables, (b) => num(b.fuse)), sum(w.breakables, (b) => num(b.hitT)), sum(w.breakables, (b) => num(b.burnT)), w.bkGrid.size,
    w.nav.dynD ? sum(w.nav.dynD, (x) => x) : -1);
  d.push(w.decals.length, sum(w.decals, (x) => x.r), sum(w.decals, (x) => x.rot), sum(w.decals, (x) => x.seed), sum(w.decals, (x) => x.x), w.decals.map((x) => x.kind).join(''));
  if (w.surf) {
    let ss = 0, st = 0; for (let i = 0; i < w.surf.length; i++) { ss += w.surf[i] * (1 + (i % 7)); st += w.surfT[i]; }
    d.push(1, ss, st, w.surfOn.size, num(w.puddleN), num(w.surfTick), num(w.surfHeroT), num(w.rainT));
  } else d.push(0);
  d.push(num(w.envT), w.strikeT === undefined ? 'U' : num(w.strikeT));
  d.push(w.enemies.length);
  for (const e of w.enemies) {
    const s = e.status;
    d.push(num(e.hp), num(e.x), num(e.y), num(e.dead), num(e.deathT), num(e.hurt), num(s.slow), num(s.slowPct), num(s.burn), num(s.burnStacks), num(s.burnDps), num(s.curse), num(s.curseStacks),
      num(s.toxin), num(s.toxinStacks), num(s.toxinDps), num(s.stun), num(s.wet), num(s.mark), num(s.sunder), num(s.sunderStacks), num(s.exposed), num(s.corrupt), num(s.ccImmune),
      num(e.vulnTime), num(e.shieldTime), num(e.shieldHp), num(e.revealed));
  }
  d.push(w.traps.map((t) => t.state).join(','));
  d.push(w.chests.length, sum(w.chests, (c) => (c.opened ? 1 : 0)), sum(w.chests, (c) => num(c.openT)));
  d.push(w.timers.length, w.props.length, sum(w.props, (o) => num(o.holdT)), sum(w.props, (o) => num(o.auto)));
  const it = w.interactTarget;
  d.push(it ? str(it.kind) + ':' + str(it.kind === 'npc' || it.kind === 'mount' || it.kind === 'item' || it.kind === 'coin' || it.weapon ? it.id : '') : '');
  d.push(num(pr.coins), P.count(pr, 'potion_s'), P.count(pr, 'potion_l'), pr.items.length, num(pr.stats.kills), num(pr.stats.rides), num(pr.stats.props), num(pr.stats.secrets), num(pr.stats.barrelKills),
    pr.activeSet, itemId(pr, pr.sets[0].weapon), itemId(pr, pr.sets[1].weapon), itemId(pr, pr.equip.armor), itemId(pr, pr.equip.helmet), num(pr.fest && pr.fest.tokens), Object.keys(pr.bestiary).length);
  d.push(num(w.runStats.kills), num(w.runStats.coins), num(w.runStats.time), num(w.runStats.props), num(w.runStats.fest), Object.keys(w.runStats.items).map((k) => k + '=' + w.runStats.items[k]).join(','));
  d.push(w.tips ? Object.keys(w.tips).join(',') : '', w.revealed ? Object.keys(w.revealed).join(',') : '', num(w.useLatch), num(w.lavaTip), num(w.thornTip));
  evDigest(d, w);
  w.events = [];
  return d;
}

// Враг-манекен: те же поля, что у ai.makeEnemy, но без ИИ (стоит на месте; двигают его только отбрасывание и воронка).
function dummy(w, o) {
  const def = D.enemies[o.type];
  const e = {
    kind: 'enemy', type: o.type, def, name: def.name, sprite: def.sprite, tint: def.tint || null, x: o.x, y: o.y, r: def.r, h: def.h, elite: !!o.elite, reachOnly: true,
    hp: o.hp, maxHp: o.hp, dmgMul: 1, el: o.el || def.el, speed: def.speed, face: o.face === undefined ? Math.PI / 2 : o.face, dir: 'down', walkT: 0, state: 'idle', stateT: 0, atkCd: 1, contactCd: 0,
    status: {}, vulnTime: 0, shieldTime: 0, invuln: 0, front: o.front || 0, hurt: 0, spawnT: 0, summoned: !!o.summoned, alpha: 1,
  };
  if (o.boss) e.isBoss = true;
  if (o.shieldHp) e.shieldHp = o.shieldHp;
  if (o.affix) e.affix = o.affix;
  if (o.decoyOf !== undefined) e.decoyOf = w.enemies[o.decoyOf];
  if (o.hidden) e.hidden = true;
  w.enemies.push(e);
  return e;
}

// Шаг стенда: w.update без ИИ, погоды, питомца, союзников, поля потока и данжа (тот же цикл в ParityWorld.cs).
function benchStep(w, dt, inp) {
  if (w.hitStop > 0) { w.hitStop -= dt; dt *= 0.12; }
  w.time += dt; w.runStats.time += dt;
  for (const t of w.timers) { t.t -= dt; if (t.t <= 0 && !t.done) { t.done = true; t.fn(); } }
  w.timers = w.timers.filter((t) => !t.done);
  inp = w.routeUse(inp);
  w.updateHero(w.player, dt, w.player.down ? { moveX: 0, moveY: 0 } : inp);
  // союзники (наёмники) стоят на месте: ввод без движения — бьют автоатакой, падают, их поднимают
  for (const h of w.heroes) if (h.companion) w.updateHero(h, dt, { moveX: 0, moveY: 0 });
  for (const h of w.heroes) { if (h._lx !== undefined && dt > 0) { h.vx = (h.x - h._lx) / dt; h.vy = (h.y - h._ly) / dt; } h._lx = h.x; h._ly = h.y; }
  w.updateInteract(inp, dt);
  if (w.mounts.length) w.updateMounts(dt);
  w.updateTurrets(dt);
  for (const e of w.enemies) if (e.tauntT > 0) e.tauntT -= dt;
  w.enemies = w.enemies.filter((e) => !(e.dead && (e.deathT -= dt) <= 0));
  for (const d of w.decoys) d.t -= dt;
  w.decoys = w.decoys.filter((d) => d.t > 0);
  w.updateProjectiles(dt);
  w.updateHazards(dt);
  w.updateBreakables(dt);
  if (w.bombs.length) w.updateBombs(dt);
  w.updateLoot(dt);
  for (const c of w.chests) if (c.opened) c.openT += dt;
}

// ---------- операции (то же в ParityWorld.Op) ----------
function applyOp(S, o) {
  const w = S.w, p = w.player, pr = w.profile;
  switch (o.op) {
    case 'p': p[o.k] = o.v; return null;                         // поле героя
    case 'pst': p.status[o.k] = o.v; return null;                // статус героя
    case 'w': w[o.k] = o.v; return null;                         // поле мира
    case 'wx': w.wx[o.k] = o.v; return null;                     // погода
    case 'set': pr.settings[o.k] = o.v; return null;            // настройки профиля
    case 'wel': p.weapon.el = o.v; return null;                  // стихия оружия в руках (для веток стихий)
    case 'elb': w.elBonus[o.k] = o.v; return null;
    case 'tp': p.x = o.x; p.y = o.y; return null;
    case 'weapon': {                                             // новое оружие в комплект и пересчёт героя
      const inst = P.addWeaponDrop(pr, o.id, o.roll || null, false, true);
      P.setWeapon(pr, o.set || 0, inst.uid);
      w.refreshPlayerStats();
      return null;
    }
    case 'item': P.addItem(pr, o.id, o.n); return null;
    case 'refresh': w.refreshPlayerStats(); return null;
    case 'bless': w.bless[o.k] = o.v; w.applyBless(); return null;
    case 'mount': { const m = w.spawnMount(o.id, o.x, o.y, o.o); return [m ? 1 : 0]; }
    case 'mountUp': w.mountUp(p, w.mounts[o.i]); return null;
    case 'dismount': w.dismount(p, !!o.broken); return null;
    case 'loot': w.dropLoot(o.x, o.y, o.kind, o.id, o.n); return null;
    case 'wdrop': w.dropWeapon(o.x, o.y, o.id); return null;
    case 'chest': w.chests.push({ kind: 'chest', x: o.x, y: o.y, opened: false, openT: 0, contents: o.c }); return null;
    case 'npc': w.npcs.push({ kind: 'npc', id: o.id, name: o.id, x: o.x, y: o.y, reach: o.reach || 0, crystal: !!o.crystal, altar: !!o.altar }); return null;
    case 'prop': { const q = { kind: 'prop', x: o.x, y: o.y, holdT: 0 }; if (o.hold) q.hold = o.hold; if (o.auto) q.auto = o.auto; w.props.push(q); return null; }
    case 'after': w.after(o.t, () => w.emit('msg', { text: o.text }), o.tag); return null;
    case 'cancel': w.cancelTimers(o.tag); return null;
    case 'enemy': dummy(w, o); return null;
    case 'damage': {
      const src = o.src === undefined ? undefined : o.src;
      return [w.damageHero(p, o.raw, src) ? 1 : 0];
    }
    case 'hitE': w.hitEnemy(w.enemies[o.i], o.mult, o.o || null, p); return null;
    case 'killE': w.killEnemy(w.enemies[o.i]); return null;
    case 'trueE': w.trueDamage(w.enemies[o.i], o.v); return null;
    case 'breakables': w.initBreakables(); return null;
    case 'surfaces': E.initSurfaces(w); return null;
    case 'traps': E.initTraps(w); return null;
    case 'ignite': E.ignite(w, o.i, !!o.f); return null;
    case 'soak': E.soak(w, o.i, o.c); return null;
    case 'electrify': E.electrify(w, o.i); return null;
    case 'onEl': E.onElement(w, o.x, o.y, o.el); return null;
    case 'burnWood': E.burnWood(w, w.breakables[o.b]); return null;
    case 'hitBk': w.hitBreakable(w.breakables[o.b], o.k, o.el); return null;
    case 'breakIn': w.breakIn(o.x, o.y, o.r); return null;
    case 'room': S.fake.active = o.active ? { id: o.active.id, rect: o.active.rect } : null; S.fake.current = o.current ? { rect: o.current } : null; return null;
    case 'merc': {
      const ok = w.addMerc(o.id, o.lvl, o.hp);
      const h = w.heroes[w.heroes.length - 1], d = [ok ? 1 : 0, w.heroes.length];
      if (ok) { heroDigest(d, w, h); w.heroes.pop(); }
      return d;
    }
    case 'heal': p.down = false; p.dead = false; p.hp = p.maxHp; p.iframe = 0; p.status = {}; p.dash = null; return null;
    case 'home': p.x = S.home[0]; p.y = S.home[1]; p.face = 0; p.dash = null; return null;
    case 'sethome': S.home = [p.x, p.y]; return null;
    case 'mercAdd': return [w.addMerc(o.id, o.lvl, o.hp) ? 1 : 0];
    case 'damageH': return [w.damageHero(w.heroes[o.i], o.raw, o.src) ? 1 : 0];
    case 'damageP': return [w.damagePlayer(o.raw, o.src) ? 1 : 0];
    case 'onKill': w.onEnemyKilled = (e) => w.emit('msg', { text: 'kill ' + e.type }); return null;
    case 'eproj': w.projectiles.push({ owner: 'enemy', x: o.x, y: o.y, vx: o.vx, vy: o.vy, r: o.r || 6, life: o.life || 2.6, dmg: o.dmg, color: o.color || '#ff5c5c', kind: o.kind || 'orb', ghost: !!o.ghost,
      accel: o.accel || 0, spin: o.spin || 0, slow: o.slow || 0, homing: o.homing || 0, homeT: o.homeT || 0, el: o.el }); return null;
    case 'zone': {
      const z = { owner: 'enemy', color: o.color || 'red', shape: o.shape, t: o.t, active: o.active, dmg: o.dmg, el: o.el };
      if (o.persist) { z.persist = true; z.tick = o.tick; z.tickT = 0; }
      if (o.slow) z.slow = o.slow;
      if (o.fx) z.fx = o.fx;
      w.addHazard(z); return null;
    }
    case 'barrier': { const r = o.rect; w.nav.extraBlock = r ? (x, y) => x >= r[0] && x <= r[2] && y >= r[1] && y <= r[3] : null; return null; }
    case 'endFight': w.endFight(); return null;
    case 'portal': w.portals.push({ kind: 'portal', x: o.x, y: o.y, label: 'p' }); return null;
    case 'take': P.take(pr, o.id, P.count(pr, o.id)); return null;
    case 'probe': {                                             // чистые запросы мира в этом кадре
      const r = [];
      r.push(w.inCombat() ? 1 : 0, w.enemyInReach(p) ? 1 : 0, w.attackReach(p), w.aimAngle(p), w.manualAim() ? 1 : 0, w.partySize(), w.aliveHeroes().length);
      const t = w.targetFor({ x: o.x, y: o.y, tauntT: 0 }); r.push(t === p ? 'p' : 'o');
      const b = w.bkAt(o.x, o.y, o.r); r.push(b ? w.breakables.indexOf(b) : -1);
      r.push(w.enemiesIn(o.x, o.y, o.r).length, w.shieldedBy(w.enemies[0] || { x: 0, y: 0 }) ? 1 : 0);
      r.push(E.groundAt(w.nav, o.x, o.y), w.surf ? E.tileOf(w, o.x, o.y) : -2);
      return r;
    }
  }
  throw new Error('неизвестная операция ' + o.op);
}

// ---------- сцена ----------
function navOf(spec) {
  if (spec.type === 'classic') return new SA.NavGrid(D.nav[spec.id]);
  if (spec.type === 'lobby') return new SA.NavGrid(PG.lobby({ season: spec.season || null, town: spec.town !== false }));
  return new SA.NavGrid(PG.dungeon({ seed: spec.seed, combat: spec.combat, specials: spec.specials || [], floor: spec.floor, level: spec.level }));
}
// cfg: { name, hero, weapon:{id,roll}, weapon2:{id,roll}, items:[[id,n]], settings:{}, prof(p), nav, kind, level, wseed, rseed, bench, env, spawn }
function runScene(cfg, script) {
  // профиль: те же шаги, что у игрока (покупки, оружие), — до сброса ГСЧ; в C# он читается из JSON
  const p = P.fresh();
  if (cfg.hero && cfg.hero !== 'hunter') { p.ownedHeroes.push(cfg.hero); p.activeHero = cfg.hero; p.heroProg[cfg.hero] = { level: 1, xp: 0 }; }
  if (cfg.lvl) p.heroProg[p.activeHero].level = cfg.lvl;
  if (cfg.weapon) { const inst = P.addWeaponDrop(p, cfg.weapon.id, cfg.weapon.roll || null, false, true); P.setWeapon(p, 0, inst.uid); }
  if (cfg.weapon2) { const inst = P.addWeaponDrop(p, cfg.weapon2.id, cfg.weapon2.roll || null, false, true); P.setWeapon(p, 1, inst.uid); }
  for (const [id, n] of cfg.items || []) P.addItem(p, id, n);
  Object.assign(p.settings, cfg.settings || {});
  if (cfg.prof) cfg.prof(p);
  const pjson = JSON.stringify(p);
  const uid = uidCalls;
  reset(cfg.rseed || 7);
  const nav = navOf(cfg.nav);
  const spawn = cfg.spawn ? cfg.spawn(nav) : null;
  const level = cfg.level ? D.levels[cfg.level] : null;
  const w = new W({ data: D, profile: p, nav, kind: cfg.kind, level, seed: cfg.wseed || 1234, spawn });
  w._rc = 0; { const n0 = w.rng.next; w.rng.next = () => { w._rc++; return n0(); }; }
  const S = { w, fake: { active: null, current: null, map: null, update() {} }, frames: [], cfg };
  const rec = { name: cfg.name, rseed: cfg.rseed || 7, uid, profile: pjson, nav: cfg.nav, kind: cfg.kind, level: cfg.level || null, wseed: cfg.wseed || 1234, spawn, bench: !!cfg.bench, env: !!cfg.env, frames: S.frames };
  rec.init = digest(w);
  // Запись кадра сжата: i — ввод (только заданные поля; нет — как в прошлом кадре), dt — только если не 1/60,
  // d — свёртка целиком (если её длина изменилась), иначе c — [индекс, значение, …] изменившихся мест; s: 1 — кадр без свёртки.
  let prevD = rec.init, prevI = '{}';
  // f(n, inp, ops, dt): n кадров с одним вводом; ops — только в первом из них
  const f = (n, inp, ops, dt) => {
    for (let k = 0; k < n; k++) {
      const fr = {};
      const step = dt || DT;
      if (step !== DT) fr.dt = step;
      const ii = typeof inp === 'function' ? inp(k, w) : inp || {};
      const is = JSON.stringify(ii);
      if (is !== prevI) { fr.i = ii; prevI = is; }
      const full = Object.assign({ moveX: 0, moveY: 0 }, ii);
      const oo = k === 0 && ops ? (typeof ops === 'function' ? ops(w) : ops) : null;
      if (oo && oo.length) { fr.o = oo; fr.r = oo.map((o) => applyOp(S, o)); }
      if (cfg.bench) benchStep(w, step, Object.assign({}, full));
      else w.update(step, Object.assign({}, full));
      if (cfg.env) { w.dungeon = S.fake; E.update(w, step); w.dungeon = null; }
      // свёртка — через кадр (и в каждом кадре с операциями); пропущенный кадр помечен s: 1, события копятся до следующей
      if (S.frames.length % 2 === 0 && !fr.o) { fr.s = 1; S.frames.push(fr); continue; }
      const d = digest(w);
      if (d.length !== prevD.length) fr.d = d;
      else { const c = []; for (let j = 0; j < d.length; j++) if (d[j] !== prevD[j] && !(Number.isNaN(d[j]) && Number.isNaN(prevD[j]))) c.push(j, d[j]); if (c.length) fr.c = c; }
      prevD = d;
      S.frames.push(fr);
    }
  };
  const tally = {};
  if (process.env.PW_DEBUG) for (const k of ['hitEnemy', 'weaponProc', 'killEnemy', 'damageHero', 'castSkill', 'doAttack', 'mountAbility', 'burstOrb', 'hitBreakable', 'pickup', 'openChest', 'heroDown']) {
    const f0 = w[k]; w[k] = function () { tally[k] = (tally[k] || 0) + 1; return f0.apply(this, arguments); };
  }
  script(f, w, S);
  if (process.env.PW_DEBUG) console.log(cfg.name.padEnd(28), S.frames.length, JSON.stringify(tally));
  out.scenes.push(rec);
  return rec;
}

// ---------- помощники сценариев ----------
const DIRS = [[1, 0], [1, 1], [0, 1], [-1, 1], [-1, 0], [-1, -1], [0, -1], [1, -1]];
const free = (w, x, y) => w.nav.nearestFree(x, y, 9, 80) || [x, y];
function moveScript(f) {
  for (const [dx, dy] of DIRS) f(30, { moveX: dx, moveY: dy });
  f(20, { moveX: 0.5, moveY: 0 });
  f(10, { moveX: 0.1, moveY: 0.05 });          // ниже порога — стоит
  f(20, { moveX: 1.4, moveY: 1.4 });           // длиннее 1 — нормируется
  f(160, { moveX: 0, moveY: -1 });             // в стену
  f(140, { moveX: -1, moveY: 0 });
  f(60, { moveX: 0.7, moveY: -0.7 });
  // кувырки: в движении, на месте, до исчерпания энергии
  for (let i = 0; i < 6; i++) { f(1, { moveX: 1, moveY: 0, dodge: true }); f(8, { moveX: 1, moveY: 0 }); }
  f(1, { dodge: true }); f(40);
  for (let i = 0; i < 3; i++) { f(1, { moveX: -1, moveY: 1, dodge: true }); f(30, { moveX: -1, moveY: 1 }); }
  f(30, {}, null, 1 / 30); f(10, { moveX: 1, moveY: 0 }, null, 0.05);
}

function hubScript(f, w) {
  f(5);
  moveScript(f);
  // ввод атаки, навыка, ульты, смены в хабе — без действия
  f(3, { attack: true, attackPress: true, skill: true, ult: true, swap: true }); f(5);
  // зелья: полное здоровье, нет зелий, есть зелья, перезарядка, «Без зелий»
  f(1, { potion: true }); f(1, {}, [{ op: 'p', k: 'hp', v: 40 }]); f(1, { potion: true });
  f(1, {}, [{ op: 'take', id: 'potion_s' }, { op: 'take', id: 'potion_l' }]); f(1, { potion: true });
  f(1, {}, [{ op: 'item', id: 'potion_l', n: 1 }]); f(1, { potion: true }); f(1, {}, [{ op: 'p', k: 'potionCd', v: 0 }, { op: 'p', k: 'hp', v: 40 }]);
  f(1, {}, [{ op: 'item', id: 'potion_s', n: 2 }, { op: 'item', id: 'potion_l', n: 1 }]); f(1, { potion: true }); f(10, { potion: true });
  f(1, {}, [{ op: 'p', k: 'potionCd', v: 0 }, { op: 'p', k: 'hp', v: 10 }]); f(1, { potion: true });
  f(1, {}, [{ op: 'p', k: 'potionCd', v: 0 }, { op: 'p', k: 'hp', v: 10 }, { op: 'w', k: 'noPotions', v: true }]); f(1, { potion: true }); f(1, {}, [{ op: 'w', k: 'noPotions', v: false }]);
  // таймеры
  f(1, {}, [{ op: 'after', t: 0.2, tag: 'a', text: 'Таймер A' }, { op: 'after', t: 0.5, tag: 'b', text: 'Таймер B' }, { op: 'after', t: 0.3, tag: 'b', text: 'Таймер B2' }, { op: 'after', t: 0.01, text: 'Таймер C' }]);
  f(15); f(1, {}, [{ op: 'cancel', tag: 'b' }]); f(30);
  // NPC: подойти, нажать (кнопка атаки — кнопка действия), удержать
  f(1, {}, (w) => { const p = w.player, q = free(w, p.x + 40, p.y); return [{ op: 'npc', id: 'merchant', x: q[0], y: q[1] }, { op: 'npc', id: 'crystal', x: q[0] + 300, y: q[1], crystal: true }, { op: 'npc', id: 'board', x: q[0] - 400, y: q[1], reach: 90 }]; });
  f(2); f(1, { attack: true, attackPress: true }); f(3, { attack: true }); f(2); f(1, { interact: true }); f(1, { attackPress: true }); f(2);
  // объект с удержанием и объект «подойди»
  f(1, {}, (w) => { const p = w.player, q = free(w, p.x, p.y + 30); return [{ op: 'prop', x: q[0], y: q[1], hold: 0.5 }, { op: 'prop', x: p.x - 200, y: p.y, auto: 60 }, { op: 'prop', x: p.x - 120, y: p.y + 4 }, { op: 'portal', x: p.x + 160, y: p.y }]; });
  f(1, { attack: true, attackPress: true }); f(40, { attack: true }); f(10); f(1, { attack: true, attackPress: true }); f(8, { attack: true }); f(20);
  f(20, { interact: true }); f(1, { attack: true, attackPress: true }); f(10, { attack: true });
  f(60, { moveX: -1, moveY: 0 }); f(1, { interact: true }); f(3); f(70, { moveX: 1, moveY: 0 }); f(1, { interact: true }); f(1, { attack: true, attackPress: true }); f(3);
  // подсказки ручного прицела
  f(1, {}, [{ op: 'set', k: 'aimMode', v: 'manual' }]);
  f(10, { aimX: w.player.x + 100, aimY: w.player.y - 50 }); f(10, { aimDir: [0, 1] }); f(10, { moveX: 1, moveY: 0, aimX: w.player.x, aimY: w.player.y + 300 });
  f(1, {}, [{ op: 'set', k: 'aimMode', v: 'auto' }]);
  // ветер, благословения, «Хрупкость»
  f(1, {}, [{ op: 'wx', k: 'wind', v: 90 }, { op: 'wx', k: 'windA', v: 0.3 }, { op: 'wx', k: 'speed', v: 1.1 }]); f(40, { moveX: 1, moveY: 0 }); f(40, { moveX: -1, moveY: 0.2 });
  f(1, {}, [{ op: 'wx', k: 'wind', v: 0 }, { op: 'bless', k: 'speed', v: 0.3 }, { op: 'bless', k: 'dmg', v: 0.24 }, { op: 'bless', k: 'crit', v: 0.05 }, { op: 'bless', k: 'leech', v: 0.03 }]);
  f(30, { moveX: 0, moveY: 1 });
  f(1, {}, [{ op: 'w', k: 'hpCap', v: 0.7 }, { op: 'refresh' }]); f(3); f(1, {}, [{ op: 'w', k: 'hpCap', v: 0 }, { op: 'refresh' }]); f(3);
  // наёмник (только создание: союзников ведёт ИИ части D)
  f(1, {}, [{ op: 'merc', id: 'golem', lvl: 7, hp: 0.5 }, { op: 'merc', id: 'hunter', lvl: 3 }, { op: 'merc', id: 'fox', lvl: 12, hp: 0 }]);
  lootScript(f, w);
  mountScript(f, w, false);
  f(1, {}, (w) => [{ op: 'probe', x: w.player.x + 10, y: w.player.y, r: 30 }]);
}

function lootScript(f, w) {
  // сундук: монеты, предметы, оружие, жетоны, предмет забега, броня и шлем
  f(1, {}, (w) => {
    const p = w.player, q = free(w, p.x + 34, p.y);
    return [{ op: 'chest', x: q[0], y: q[1], c: [{ kind: 'coin', n: 43 }, { kind: 'item', id: 'potion_s', n: 2 }, { kind: 'weapon', id: 'w_dark_claws' }, { kind: 'fest', n: 3 }, { kind: 'item', id: 'i_armor', n: 1 }, { kind: 'item', id: 'a_leather', n: 1 }, { kind: 'item', id: 'h_apprentice_hood', n: 1 }, { kind: 'item', id: 'i_speed', n: 1 }, { kind: 'item', id: 'h_crown_halo', n: 1 }, { kind: 'item', id: 'a_cloak', n: 1 }] }];
  });
  f(2); f(1, { interact: true }); f(90);
  // вплотную к сундуку — открывается сам
  f(1, {}, (w) => { const p = w.player, q = free(w, p.x - 20, p.y + 10); return [{ op: 'chest', x: q[0], y: q[1], c: [{ kind: 'coin', n: 5 }, { kind: 'item', id: 'i_rage', n: 1 }] }]; });
  f(80);
  // одиночная добыча вокруг: сферы, монеты, жетоны, предметы забега (бомба — по таймеру и ломает предметы рядом)
  f(1, {}, (w) => { const p = w.player; return [{ op: 'heal' }, { op: 'p', k: 'hp', v: Math.round(p.maxHp * 0.5) }, { op: 'p', k: 'stamina', v: 20 }, { op: 'loot', x: p.x + 50, y: p.y, kind: 'orb_e', n: 1 }, { op: 'loot', x: p.x - 50, y: p.y, kind: 'orb_h', n: 1 },
    { op: 'loot', x: p.x, y: p.y + 70, kind: 'coin', n: 7 }, { op: 'loot', x: p.x, y: p.y - 70, kind: 'fest', n: 2 }, { op: 'loot', x: p.x + 200, y: p.y, kind: 'item', id: 'i_bomb', n: 1 }, { op: 'loot', x: p.x + 30, y: p.y + 30, kind: 'item', id: 'mat_petal', n: 3 }]; });
  f(60); f(60, { moveX: 1, moveY: 0 }); f(40);
  // оружие на полу: взять (в свободный комплект), ещё одно — вместо оружия в руках (старое падает)
  f(1, {}, (w) => { const p = w.player; return [{ op: 'wdrop', x: p.x + 20, y: p.y, id: 'w_water_wand' }]; });
  f(30); f(1, { interact: true }); f(5); f(1, { attackPress: true, attack: true }); f(10);
  f(1, {}, (w) => { const p = w.player; return [{ op: 'wdrop', x: p.x - 20, y: p.y, id: 'w_moon_ring' }]; });
  f(30); f(1, { interact: true }); f(30); f(1, { interact: true }); f(30);
}

function mountScript(f, w, fight) {
  const ids = Object.keys(D.sys.mounts);
  f(1, {}, (w) => [{ op: 'mount', id: 'no_such_mount', x: w.player.x, y: w.player.y }, { op: 'dismount', broken: false }]);
  for (let i = 0; i < ids.length; i++) {
    const id = ids[i];
    f(1, {}, (w) => { const p = w.player; return [{ op: 'mount', id, x: p.x + 30, y: p.y + 8, o: i % 3 === 0 ? { own: true } : i % 3 === 1 ? { wild: true } : null }]; });
    f(3); f(1, { interact: true }); f(2);
    if (!w.player.mount) { f(1, {}, [{ op: 'mountUp', i: w.mounts.length - 1 }]); }
    if (fight) {
      f(1, {}, [{ op: 'home' }]); f(90); f(120, (k) => ({ moveX: Math.cos(k / 8), moveY: Math.sin(k / 8) }));
      f(1, {}, (w) => { const e = w.enemies.find((x) => !x.dead && !x.decoyOf && !x.isBoss); return e ? [{ op: 'tp', x: e.x - 30, y: e.y }] : []; }); f(150, { moveX: 0.15, moveY: 0 });   // медленно сквозь врага: повторные удары тараном
      f(1, {}, [{ op: 'home' }]);
    }
    for (const [dx, dy] of [[1, 0], [0, 1], [-1, 0], [0, -1]]) f(25, { moveX: dx, moveY: dy, attack: fight && dx > 0, attackPress: false });
    f(10);
    if (fight) { f(1, {}, [{ op: 'damage', raw: 30 }]); f(20); f(1, {}, [{ op: 'damage', raw: 15, src: { el: 'fire' } }]); f(20); }
    if (i % 2) { f(1, { dodge: true }); f(30); } else { f(1, {}, [{ op: 'dismount', broken: false }]); f(30); }
    // ещё раз сесть и сойти через кувырок
    f(1, {}, [{ op: 'mountUp', i: w.mounts.length - 1 }]); f(10, { moveX: 1, moveY: 0 }); f(1, { dodge: true }); f(20);
  }
  if (fight) {
    // сломанный маунт убегает
    f(1, {}, (w) => { const p = w.player; return [{ op: 'mount', id: 'boar', x: p.x, y: p.y }]; });
    f(1, {}, (w) => [{ op: 'mountUp', i: w.mounts.length - 1 }]);
    for (let k = 0; k < 12; k++) { f(1, {}, [{ op: 'p', k: 'iframe', v: 0 }, { op: 'damage', raw: 400 }]); f(5); }
    f(30);
  }
  // занятый маунт и всадник с грузом
  f(1, {}, (w) => { const p = w.player; return [{ op: 'mount', id: 'wolf', x: p.x + 20, y: p.y }, { op: 'p', k: 'carry', v: true }]; });
  f(1, {}, (w) => [{ op: 'mountUp', i: w.mounts.length - 1 }]); f(10, { moveX: 1, moveY: 0 }); f(1, {}, [{ op: 'p', k: 'carry', v: false }]); f(1, { interact: true }); f(10);
  f(1, {}, [{ op: 'p', k: 'down', v: true }]); f(3); f(1, {}, [{ op: 'p', k: 'down', v: false }]); f(5);
}

// ---------- набор сцен ----------
const LOBBY = { type: 'lobby', season: null, town: true };
const DG = (seed, floor, level, specials) => ({ type: 'dungeon', seed, combat: 3, specials: specials || [], floor, level });

// Хаб: нарисованная карта и процедурное лобби
runScene({ name: 'hub classic', nav: { type: 'classic', id: 'hub' }, kind: 'hub', rseed: 11, spawn: (nav) => nav.points.spawn }, hubScript);
runScene({ name: 'hub lobby', nav: LOBBY, kind: 'hub', rseed: 12, spawn: (nav) => nav.points.spawn }, (f, w) => {
  hubScript(f, w);
  // в лобби нет разрушаемых предметов и травы: поле до ящиков пустое, поверхности — нули
  f(1, {}, [{ op: 'breakables' }, { op: 'surfaces' }, { op: 'traps' }]); f(5, { moveX: 1, moveY: 0 });
});
runScene({ name: 'hub lobby winter', nav: { type: 'lobby', season: 'winter', town: false }, kind: 'hub', rseed: 13, hero: 'golem', spawn: (nav) => nav.points.spawn }, (f, w) => { f(3); moveScript(f); lootScript(f, w); });
runScene({ name: 'hub lobby fox', nav: { type: 'lobby', season: 'autumn', town: true }, kind: 'hub', rseed: 14, hero: 'fox', spawn: (nav) => nav.points.fromTown }, (f, w) => { f(3); mountScript(f, w, false); });

// Данж: оружие всех классов и архетипов (атака сериями, удержание, заряд, смена комплекта)
const CLS = {};
for (const id of Object.keys(D.weapons)) { const c = D.weapons[id].cls; (CLS[c] = CLS[c] || []).push(id); }
function attackScript(f, w, arches, wid, bench) {
  for (const arch of arches) {
    f(1, {}, [{ op: 'weapon', id: wid, roll: arch ? { arch, extras: bench ? [{ k: 'leech', v: 3 }, { k: 'crit', v: 4 }, { k: 'haste', v: 6 }] : [] } : null, set: 0 }].concat(bench ? [{ op: 'home' }] : []));
    // серия касаний
    for (let k = 0; k < 8; k++) { f(1, { attack: true, attackPress: true }); f(12, { attack: false }); }
    if (bench) f(1, {}, [{ op: 'home' }]);
    // удержание: полный заряд, частичный, слабый; в движении
    f(70, { attack: true }); f(20);
    f(20, { attack: true }); f(1); f(20);
    f(8, { attack: true }); f(1); f(20);
    if (bench) f(1, {}, [{ op: 'home' }]);
    f(30, { attack: true, moveX: 1, moveY: 0 }); f(1, { moveX: 1, moveY: 0 }); f(20);
    f(30, { attack: true, aimDir: [0, -1] }); f(30, { attack: true }); f(1, { dodge: true }); f(30);
    if (bench) f(1, {}, [{ op: 'home' }]);
    f(60, { attack: true });   // долгая серия
    f(30);
  }
}
let sceneSeed = 100;
for (const cls of Object.keys(CLS)) {
  const ids = CLS[cls], arches = D.sys.archetypes[cls] ? [null].concat(Object.keys(D.sys.archetypes[cls])) : [null];
  const other = cls === 'sword' ? 'w_water_wand' : 'w_novice_sword';
  const lv = ['1.2', '2.2', '3.2', '4.2', '5.2'][sceneSeed % 5];
  const odd = sceneSeed % 2;
  runScene({ name: 'dungeon weapons ' + cls, nav: DG(3 + sceneSeed % 5, 1 + sceneSeed % 5, lv), level: lv, kind: 'dungeon', rseed: sceneSeed, wseed: sceneSeed * 7, weapon2: { id: other },
    prof: (p) => { p.sets[1].skill = odd ? 'w_beam' : null; } }, (f, w) => {
    f(3);
    attackScript(f, w, arches, ids[0], false);
    if (ids[1] && sceneSeed % 4 === 0) attackScript(f, w, [null], ids[1], false);
    // смена комплекта: начало, перезарядка неактивного навыка, атака сменённым
    f(1, {}, [{ op: 'p', k: 'skillCd', v: 3 }]);
    f(1, { swap: true }); f(30); f(1, { swap: true }); f(80); f(40, { attack: true }); f(1, { swap: true }); f(70); f(20, { attack: true, attackPress: true });
    // ветер сносит снаряды, «Россыпь» добавляет снаряды
    f(1, {}, [{ op: 'bless', k: 'proj', v: 2 }, { op: 'wx', k: 'wind', v: 120 }, { op: 'wx', k: 'windX', v: 80 }, { op: 'wx', k: 'windY', v: -40 }]); for (let k = 0; k < 4; k++) { f(1, { attack: true, attackPress: true }); f(15); }
    // барьер комнаты ловит снаряды
    f(1, {}, (w) => [{ op: 'barrier', rect: [w.player.x + 40, w.player.y - 200, w.player.x + 400, w.player.y + 200] }]); for (let k = 0; k < 4; k++) { f(1, { attack: true, attackPress: true, aimDir: [1, 0] }); f(15, { moveX: 0.5, moveY: 0 }); }
    f(1, {}, [{ op: 'barrier', rect: null }]); f(5);
  });
  sceneSeed++;
}

// Навыки и ульты всех героев: обычный навык, особые, своя ульта и особые
const HEROES = Object.keys(D.heroes);
function skillsScript(f, w, hero, bench) {
  const H = D.heroes[hero];
  const skills = [H.special].concat(H.alt || []), ults = [H.ult].concat(H.altUlt || []);
  for (const s of skills) {
    f(1, {}, [{ op: 'p', k: 'skillId', v: s }, { op: 'p', k: 'skillCd', v: 0 }, { op: 'p', k: 'stamina', v: 100 }].concat(bench ? [{ op: 'home' }] : []));
    f(1, { skill: true }); f(bench ? 70 : 50, (k) => (k < 20 ? { moveX: 0.3, moveY: 0 } : {}));
    f(1, { skill: true }); f(10);   // на перезарядке
  }
  for (const s of ults) {
    f(1, {}, [{ op: 'p', k: 'ultId', v: s }, { op: 'p', k: 'ult', v: 100 }, { op: 'p', k: 'ultCd', v: 0 }].concat(bench ? [{ op: 'home' }] : []));
    f(1, { ult: true }); f(bench ? 150 : 90);
    f(1, { ult: true }); f(5);   // шкала пуста
  }
  // серия автоатак героя (финишер последнего удара)
  if (bench) f(1, {}, [{ op: 'home' }]);
  for (let k = 0; k < 10; k++) { f(1, { attack: true, attackPress: true }); f(10); }
  f(1, { swap: true }); f(3);   // второго оружия нет
}
for (const hero of HEROES) {
  runScene({ name: 'dungeon skills ' + hero, nav: DG(7, 2, '2.2'), level: '2.2', kind: 'dungeon', rseed: 300 + HEROES.indexOf(hero), hero,
    prof: (p) => { p.skillRanks[D.heroes[hero].special] = { rank: 4, branch: 'a' }; p.skillRanks[D.heroes[hero].ult] = { rank: 3, branch: 'b' }; } }, (f, w) => { f(2); skillsScript(f, w, hero, false); });
}

// Стенд: те же навыки и атаки по неподвижным врагам-манекенам; рядом наёмники (стоят, бьют автоатакой)
function placeDummies(w, list) {
  const p = w.player, ops = [];
  for (const [dx, dy, type, hp, extra] of list) { const q = free(w, p.x + dx, p.y + dy); ops.push(Object.assign({ op: 'enemy', type, x: q[0], y: q[1], hp }, extra || {})); }
  return ops;
}
const FOES = [[50, 0, 'boar', 4000], [90, -30, 'wolf', 30000, { el: 'water' }], [70, 40, 'kobold', 60], [140, 0, 'boar', 5000, { front: 0.4, face: Math.PI }], [-60, 0, 'boar', 2500, { boss: true }],
  [0, 80, 'boar', 3500, { shieldHp: 300 }], [200, 60, 'boar', 40], [30, -60, 'kobold_guard', 3000], [100, 30, 'boar', 25, { elite: true }], [-90, -40, 'boar', 30, { boss: true }],
  [60, -10, 'boar', 1, { decoyOf: 0 }], [120, -80, 'boar', 900, { hidden: true }]];
const benchStart = (merc) => (f, w) => {
  f(1, {}, (w) => placeDummies(w, FOES).concat([{ op: 'sethome' }, { op: 'onKill' }]).concat(merc ? [{ op: 'mercAdd', id: merc[0], lvl: 8, hp: 0.6 }, { op: 'mercAdd', id: merc[1], lvl: 14 }] : []));
  f(2);
};
for (const hero of HEROES) {
  const mates = HEROES.filter((h) => h !== hero), merc = [mates[HEROES.indexOf(hero) % mates.length], mates[(HEROES.indexOf(hero) + 3) % mates.length]];
  runScene({ name: 'bench skills ' + hero, nav: DG(9, 3, '3.2'), level: '3.2', kind: 'dungeon', rseed: 400 + HEROES.indexOf(hero), wseed: 77, hero, bench: true, lvl: 30,
    prof: (p) => { for (const t of D.sys.talents) for (let k = 0; k < 3; k++) P.learnTalent(p, hero, t.id); } }, (f, w) => {
    benchStart(merc)(f, w);
    skillsScript(f, w, hero, true);
    // наёмник падает и встаёт, пока герой рядом; герой лечит отряд
    f(1, {}, [{ op: 'damageH', i: 1, raw: 9999 }, { op: 'damageH', i: 2, raw: 30, src: { el: 'water', slow: 0.8 } }]);
    f(1, {}, (w) => [{ op: 'tp', x: w.heroes[1].x + 10, y: w.heroes[1].y }]); f(280);
    f(1, {}, [{ op: 'damageH', i: 1, raw: 9999 }]); f(1, {}, (w) => [{ op: 'tp', x: w.heroes[1].x + 200, y: w.heroes[1].y }]); f(60); f(1, {}, [{ op: 'endFight' }]); f(5);
    f(1, {}, [{ op: 'p', k: 'skillId', v: 'angel_mend' }, { op: 'p', k: 'skillCd', v: 0 }, { op: 'p', k: 'stamina', v: 100 }]); f(1, { skill: true }); f(5);
  });
}
// Стенд: все навыки, которых нет у героев (навыки оружия и архетипов)
{
  const heroSkills = new Set(); for (const h of HEROES) { const H = D.heroes[h]; [H.special, H.ult].concat(H.alt || [], H.altUlt || [], H.extra || []).forEach((s) => heroSkills.add(s)); }
  const rest = Object.keys(D.skills).filter((s) => !heroSkills.has(s));
  runScene({ name: 'bench other skills', nav: DG(9, 3, '3.2'), level: '3.2', kind: 'dungeon', rseed: 451, wseed: 78, bench: true }, (f, w) => {
    benchStart(['angel', 'siren'])(f, w);
    for (const s of rest) {
      f(1, {}, [{ op: 'p', k: 'skillId', v: s }, { op: 'p', k: 'skillCd', v: 0 }, { op: 'p', k: 'stamina', v: 100 }, { op: 'home' }]);
      f(1, { skill: true }); f(80);
    }
  });
}
// Стенд: оружие всех классов и архетипов по врагам (свойства, цепь, рикошет, сферы, возврат чакрама)
sceneSeed = 500;
for (const cls of Object.keys(CLS)) {
  const ids = CLS[cls], arches = D.sys.archetypes[cls] ? [null].concat(Object.keys(D.sys.archetypes[cls])) : [null];
  runScene({ name: 'bench weapons ' + cls, nav: DG(11, 4, '4.2'), level: '4.2', kind: 'dungeon', rseed: sceneSeed, wseed: sceneSeed * 3, bench: true }, (f, w) => {
    benchStart(null)(f, w);
    f(1, {}, [{ op: 'bless', k: 'leech', v: 0.03 }]);
    attackScript(f, w, arches, ids[0], true);
    // выбор цели щелчком, захват, потеря захвата
    f(1, {}, [{ op: 'home' }]);
    f(1, (k, w) => { const e = w.enemies.find((x) => !x.dead && !x.decoyOf && !x.hidden && x !== w.enemies[0]); return e ? { clickX: e.x, clickY: e.y - e.h * 0.4 } : {}; });
    for (let k = 0; k < 4; k++) { f(1, { attack: true, attackPress: true }); f(12); }
    f(1, (k, w) => ({ clickX: w.player.x + 3000, clickY: w.player.y })); f(5);
    f(60, { moveX: -1, moveY: 0, attack: true }); f(5);
  });
  sceneSeed++;
}
// Стенд: стихийные сферы посоха — эффект каждой стихии; стихия оружия меняется на лету
runScene({ name: 'bench staff elements', nav: DG(11, 4, '4.2'), level: '4.2', kind: 'dungeon', rseed: 600, bench: true, weapon: { id: CLS.staff[0] } }, (f, w) => {
  benchStart(null)(f, w);
  for (const el of Object.keys(D.elements)) {
    f(1, {}, [{ op: 'wel', v: el }, { op: 'p', k: 'hp', v: 100 }, { op: 'home' }]);
    for (let k = 0; k < 4; k++) { f(1, { attack: true, attackPress: true }); f(25); }
    f(45, { attack: true }); f(50);
  }
  f(1, {}, [{ op: 'elb', k: 'fire', v: 1.3 }, { op: 'wel', v: 'fire' }]); f(45, { attack: true }); f(40);
  // обзор погоды и тёмная комната сужают поиск цели
  f(1, {}, [{ op: 'wx', k: 'vision', v: 60 }]); f(30, { attack: true }); f(1, {}, [{ op: 'wx', k: 'vision', v: 0 }, { op: 'w', k: 'inDark', v: true }]); f(30, { attack: true }); f(1, {}, [{ op: 'w', k: 'inDark', v: false }]);
});
// Стенд: маунты с умениями против врагов и урон верхом
runScene({ name: 'bench mounts', nav: DG(13, 1, '1.2'), level: '1.2', kind: 'dungeon', rseed: 610, bench: true }, (f, w) => {
  benchStart(null)(f, w);
  mountScript(f, w, true);
});
// Стенд: убийства (подрывник — бомба), щит, прямые удары с опциями, снаряды и зоны врагов, урон по герою
runScene({ name: 'bench kills and damage', nav: DG(13, 2, '2.2'), level: '2.2', kind: 'dungeon', rseed: 620, bench: true, weapon: { id: 'w_novice_sword', roll: { arch: 'a', extras: [] } } }, (f, w) => {
  f(1, {}, (w) => placeDummies(w, [[40, 0, 'kobold', 30], [60, 20, 'kobold', 30], [40, -20, 'kobold_guard', 50], [-40, 0, 'boar', 500, { affix: 'mirror' }], [0, 50, 'boar', 900, { el: 'fire' }], [90, 0, 'boar', 600, { boss: true }]]).concat([{ op: 'sethome' }]));
  f(2);
  f(1, {}, [{ op: 'hitE', i: 0, mult: 3, o: { big: true, kb: 20 } }, { op: 'hitE', i: 2, mult: 0.5, o: { stun: 1, curse: 2, toxin: 1, mark: 2, slow: 1.5 } }]);
  f(60);
  f(1, {}, [{ op: 'killE', i: 1 }]); f(70);
  f(1, {}, [{ op: 'hitE', i: 0, mult: 1, o: { el: 'lightning', wh: true, third: true } }, { op: 'trueE', i: 0, v: 12.5 }]); f(30);
  for (let k = 0; k < 6; k++) { f(1, { attack: true, attackPress: true }); f(15); }
  // урон по герою: броня, щит, защита, проклятие, благословение «Стойкость», стихии источника, падение
  const dm = [[20], [5, { el: 'fire' }], [5, { el: 'toxin' }], [5, { el: 'water', slow: 1 }], [5, { el: 'lightning' }], [5, { el: 'lightning', persist: true }], [5, { el: 'dark' }], [5, { el: 'curse' }], [5, { el: 'nature' }], [5, { el: 'demonic' }], [30]];
  for (let r = 0; r < 3; r++) for (const [raw, src] of dm) { f(1, {}, [{ op: 'heal' }, { op: 'damage', raw, src }]); f(25); }
  f(1, {}, [{ op: 'heal' }, { op: 'p', k: 'shieldHp', v: 15 }, { op: 'p', k: 'shieldT', v: 2 }, { op: 'damage', raw: 40 }]); f(10);
  f(1, {}, [{ op: 'heal' }, { op: 'p', k: 'guardTime', v: 2 }, { op: 'p', k: 'guardMult', v: 0.5 }, { op: 'damage', raw: 40 }]); f(10);
  for (const raw of [13, 27, 61, 88, 120, 7]) { f(1, {}, [{ op: 'heal' }, { op: 'pst', k: 'curse', v: 3 }, { op: 'damage', raw }]); f(10); }
  f(1, {}, [{ op: 'heal' }, { op: 'pst', k: 'curse', v: 3 }, { op: 'bless', k: 'guard', v: 0.2 }, { op: 'damageP', raw: 40 }]); f(10);
  f(1, {}, [{ op: 'heal' }, { op: 'wx', k: 'enemyDmg', v: 1.3 }, { op: 'wx', k: 'ult', v: 1.5 }, { op: 'damage', raw: 25 }]); f(200);
  f(1, {}, [{ op: 'heal' }, { op: 'pst', k: 'burn', v: 2 }, { op: 'pst', k: 'poison', v: 2 }, { op: 'pst', k: 'shock', v: 0.3 }]); f(150, { moveX: 1, moveY: 0, attack: true });
  // снаряды врагов: прямой, самонаводящийся, с ускорением и закруткой, призрачный; ловит приманка
  f(1, {}, (w) => { const p = w.player; return [{ op: 'heal' }, { op: 'eproj', x: p.x - 120, y: p.y - 16, vx: 200, vy: 0, dmg: 12, el: 'fire' }, { op: 'eproj', x: p.x + 150, y: p.y - 60, vx: -150, vy: 40, dmg: 9, el: 'water', homing: 2.2, homeT: 1.5, slow: 1 },
    { op: 'eproj', x: p.x, y: p.y - 200, vx: 0, vy: 120, dmg: 7, accel: 0.8, spin: 0.5, el: 'lightning' }, { op: 'eproj', x: p.x + 300, y: p.y, vx: -260, vy: 0, dmg: 5, ghost: true, kind: 'wisp' }]; });
  f(120);
  f(1, {}, [{ op: 'heal' }, { op: 'p', k: 'skillId', v: 'fox_decoy' }, { op: 'p', k: 'skillCd', v: 0 }, { op: 'p', k: 'stamina', v: 100 }]); f(1, { skill: true }); f(30);
  f(1, {}, (w) => { const d = w.decoys[0] || w.player; return [{ op: 'eproj', x: d.x - 100, y: d.y - 16, vx: 200, vy: 0, dmg: 12 }, { op: 'probe', x: w.player.x, y: w.player.y, r: 50 }]; }); f(60);
  // зоны врагов: с сигналом, тиками, замедлением, вспышкой
  f(1, {}, (w) => { const p = w.player; return [{ op: 'heal' }, { op: 'zone', shape: { kind: 'circle', x: p.x, y: p.y, r: 40 }, t: 0.5, active: 0.15, dmg: 14, el: 'fire', fx: { kind: 'quake', r: 40, color: '#f00' } },
    { op: 'zone', shape: { kind: 'line', x: p.x - 60, y: p.y, a: 0, len: 120, w: 26 }, t: 0.3, active: 1.2, dmg: 4, persist: true, tick: 0.3, slow: 0.9, color: 'purple', el: 'toxin' },
    { op: 'zone', shape: { kind: 'cone', x: p.x + 40, y: p.y, r: 80, a: Math.PI, w: 1.5 }, t: 0.8, active: 0.2, dmg: 9 }]; });
  f(120);
  for (let k = 0; k < 8; k++) { f(1, {}, [{ op: 'p', k: 'iframe', v: 0 }, { op: 'damage', raw: 200 }]); f(3); }
  f(30, { moveX: 1, moveY: 0, potion: true, dodge: true });
  // бомба (предмет забега) по врагам; много убийств — следы на полу по кругу (не больше 160)
  f(1, {}, [{ op: 'heal' }, { op: 'home' }]);
  lootScript(f, w);
  f(1, {}, (w) => { const p = w.player, ops = []; for (let k = 0; k < 170; k++) ops.push({ op: 'enemy', type: 'boar', x: p.x + 30 + (k % 10) * 6, y: p.y - 30 + Math.floor(k / 10) * 4, hp: 1 }); return ops; });
  f(1, {}, (w) => { const ops = []; for (let k = 0; k < w.enemies.length; k++) ops.push({ op: 'killE', i: k }); return ops; }); f(40);
});

// Данж: разрушаемые предметы, взрывные бочки, тайники, поверхности и ловушки (с SA.Env.update)
function propsScript(f, w) {
  f(1, {}, [{ op: 'breakables' }, { op: 'traps' }, { op: 'surfaces' }]);
  f(2);
  const bks = w.breakables.slice();
  // подойти к каждому из первых предметов и бить мечом; огнём; снарядами
  for (let i = 0; i < Math.min(14, bks.length); i++) {
    const b = bks[i];
    if (b.dead) continue;
    f(1, {}, (w) => { const q = free(w, b.x - 26, b.y - 4); return [{ op: 'heal' }, { op: 'tp', x: q[0], y: q[1] }, { op: 'p', k: 'face', v: 0 }, { op: 'wel', v: i % 3 === 0 ? 'fire' : 'water' }]; });
    for (let k = 0; k < 4; k++) { f(1, { attack: true, attackPress: true, aimDir: [1, 0] }); f(14); }
    f(20);
  }
  f(1, {}, (w) => { const b = w.breakables.find((x) => !x.dead && x.type === 'xbarrel'); return b ? [{ op: 'hitBk', b: w.breakables.indexOf(b), k: 1 }] : []; });
  f(60);
  // снаряды врагов о ящики: у вражеского снаряда набор задетых заводится при первом ящике
  f(1, {}, (w) => { const b = w.breakables.filter((x) => !x.dead).slice(0, 2); return b.map((x) => ({ op: 'eproj', x: x.x - 80, y: x.y - 16, vx: 240, vy: 0, dmg: 3, ghost: b.indexOf(x) === 1 })); });
  f(40);
  f(1, {}, (w) => { const b = w.breakables.filter((x) => !x.dead && x.mat === 'wood').slice(0, 3); return b.map((x) => ({ op: 'burnWood', b: w.breakables.indexOf(x) })); });
  f(120);
  f(1, {}, (w) => { const b = w.breakables.find((x) => !x.dead && x.secret); return b ? [{ op: 'hitBk', b: w.breakables.indexOf(b), k: 1 }, { op: 'hitBk', b: w.breakables.indexOf(b), k: 5 }] : []; });
  f(20);
  f(1, {}, (w) => { const b = w.breakables.find((x) => !x.dead && x.type !== 'xbarrel'); return b ? [{ op: 'breakIn', x: b.x, y: b.y, r: 160 }] : []; });
  f(40);
  f(1, {}, (w) => [{ op: 'probe', x: w.player.x + 20, y: w.player.y + 10, r: 40 }, { op: 'probe', x: -500, y: -500, r: 10 }, { op: 'probe', x: 1e5, y: 30, r: 10 }]);
}
function surfScript(f, w) {
  if (!w.surf) return;
  const P_ = w.nav.proc, T = P_.T, tw = P_.tw;
  f(1, {}, (w) => [{ op: 'heal' }, { op: 'ignite', i: -1 }, { op: 'soak', i: -1 }, { op: 'onEl', x: -100, y: -100, el: 'fire' }, { op: 'onEl', x: w.player.x, y: w.player.y, el: null }]);
  // трава: найти траву и поджечь, огонь бежит; вода гасит; лужи и ток
  const grass = []; for (let i = 0; i < w.surf.length; i++) if (w.surf[i] === E.S_GRASS) grass.push(i);
  if (grass.length) {
    const g0 = grass[0], gx = (g0 % tw + 0.5) * T, gy = (Math.floor(g0 / tw) + 0.5) * T;
    f(1, {}, (w) => { const q = free(w, gx + 30, gy); return [{ op: 'tp', x: q[0], y: q[1] }, { op: 'ignite', i: g0 }, { op: 'pst', k: 'burn', v: 3 }]; });
    f(120);
    f(1, {}, [{ op: 'heal' }, { op: 'onEl', x: gx, y: gy, el: 'water' }, { op: 'soak', i: g0 + 1 }, { op: 'soak', i: g0 + 2, c: 0.5 }]);
    f(60);
    const gm = grass[Math.floor(grass.length / 2)], mx = (gm % tw + 0.5) * T, my = (Math.floor(gm / tw) + 0.5) * T;
    for (let k = 0; k < 6; k++) f(1, {}, [{ op: 'onEl', x: mx + k * 8, y: my, el: k % 2 ? 'fire' : 'dragon' }]);
    f(1, {}, [{ op: 'heal' }, { op: 'tp', x: gx, y: gy }, { op: 'pst', k: 'burn', v: 3 }]); f(100, (k) => ({ moveX: k < 50 ? 0.3 : 0, moveY: 0 }));
    // огонь в ливень гаснет быстрее; вода на пожар — пар
    f(1, {}, [{ op: 'heal' }, { op: 'w', k: 'weather', v: 'rain' }, { op: 'ignite', i: grass[grass.length - 1] }, { op: 'ignite', i: grass[grass.length - 2] || g0, f: true }]); f(60);
    f(1, {}, [{ op: 'w', k: 'weather', v: null }]);
  }
  // лужи на пустом полу рядом с героем, молния по ним, огонь сушит
  f(1, {}, (w) => { const i0 = E.tileOf(w, w.player.x, w.player.y), ops = [{ op: 'heal' }]; for (const d of [0, 1, -1, tw, -tw, 2, tw + 1]) ops.push({ op: 'soak', i: i0 + d }); return ops; });
  f(10);
  f(1, {}, (w) => [{ op: 'heal' }, { op: 'onEl', x: w.player.x, y: w.player.y, el: 'lightning' }]); f(90);
  f(1, {}, (w) => [{ op: 'heal' }, { op: 'soak', i: E.tileOf(w, w.player.x, w.player.y) }, { op: 'damage', raw: 5, src: { el: 'lightning' } }]); f(60);
  f(1, {}, (w) => { const i0 = E.tileOf(w, w.player.x, w.player.y); return [{ op: 'heal' }, { op: 'soak', i: i0 }, { op: 'soak', i: i0 + 1 }, { op: 'ignite', i: i0 }, { op: 'ignite', i: i0 + 3, f: true }, { op: 'electrify', i: i0 + 1 }]; });
  f(120);
  // пятна огня и воды (следы маунтов) на тайлы: огненный и морозный маунт
  for (const id of ['hound', 'sled']) {
    f(1, {}, (w) => [{ op: 'heal' }, { op: 'mount', id, x: w.player.x, y: w.player.y }]); f(1, {}, (w) => [{ op: 'mountUp', i: w.mounts.length - 1 }]);
    f(80, (k) => ({ moveX: Math.cos(k / 12), moveY: Math.sin(k / 12) })); f(1, {}, [{ op: 'dismount', broken: false }]); f(30);
  }
  // ливень и зной
  f(1, {}, (w) => [{ op: 'heal' }, { op: 'w', k: 'weather', v: 'rain' }, { op: 'room', active: null, current: [w.player.x - 200, w.player.y - 200, w.player.x + 200, w.player.y + 200] }]);
  f(160);
  f(1, {}, [{ op: 'w', k: 'weather', v: 'storm' }]); f(90);
  f(1, {}, [{ op: 'w', k: 'weather', v: 'heat' }, { op: 'room', active: null, current: null }]); f(200);
  f(1, {}, [{ op: 'w', k: 'weather', v: null }]);
}
function groundScript(f, w) {
  // клетки особого пола: подойти к первой клетке каждого вида и постоять; затем — на парящем маунте
  const P_ = w.nav.proc; if (!P_ || !P_.ground) return;
  const T = P_.T, tw = P_.tw, seen = {}, cells = [];
  for (let i = 0; i < P_.ground.length; i++) {
    const g = P_.ground[i];
    if (!g || seen[g]) continue;
    const x = (i % tw + 0.5) * T, y = (Math.floor(i / tw) + 0.5) * T;
    if (!w.nav.isWalk(x, y)) continue;
    seen[g] = 1; cells.push([x, y]);
  }
  for (const [x, y] of cells) {
    f(1, {}, [{ op: 'heal' }, { op: 'tp', x, y }]);
    f(60, (k) => ({ moveX: k > 30 ? 0.6 : 0, moveY: k > 45 ? -0.4 : 0 })); f(1, { dodge: true }); f(30);
  }
  if (cells.length) {
    f(1, {}, (w) => [{ op: 'heal' }, { op: 'mount', id: 'carpet', x: w.player.x, y: w.player.y }]); f(1, {}, (w) => [{ op: 'mountUp', i: w.mounts.length - 1 }]);
    for (const [x, y] of cells) { f(1, {}, [{ op: 'tp', x, y }]); f(40); }
    f(1, {}, [{ op: 'dismount', broken: false }]); f(30);
  }
  // ловушки: встать на шипы и в струю
  for (const t of w.traps.slice(0, 4)) {
    const x = t.kind === 'vent' ? t.x + t.dx * T * 1.5 : t.x, y = t.kind === 'vent' ? t.y + t.dy * T * 1.5 : t.y;
    f(1, {}, [{ op: 'heal' }, { op: 'tp', x, y }]); f(150);
  }
}
function strikeScript(f, w) {
  const env = w.nav.proc && w.nav.proc.env;
  if (!env || !env.hazard) return;
  const rod = env.rods[0], room = rod ? w.nav.rooms.find((r) => r.id === rod.room) : w.nav.rooms.find((r) => r.type === 'combat');
  if (!room) return;
  f(1, {}, (w) => { const q = free(w, room.x, room.y); return [{ op: 'heal' }, { op: 'tp', x: q[0], y: q[1] }, { op: 'room', active: { id: room.id, rect: room.rect }, current: room.rect }]; });
  f(300, (k) => ({ moveX: Math.cos(k / 40), moveY: Math.sin(k / 50) }));
  f(1, {}, [{ op: 'heal' }]); f(200, (k) => ({ moveX: Math.cos(k / 30), moveY: Math.sin(k / 45) }));
  f(1, {}, [{ op: 'room', active: { id: 'zz', rect: room.rect }, current: null }]); f(60);
  f(1, {}, [{ op: 'room', active: null, current: null }]); f(10);
}
const ENVMAPS = [[1, 1, '1.2', ['secret']], [1, 2, '2.2', ['secret', 'shop']], [1, 3, '3.2', []], [1, 4, '4.2', ['secret']], [1, 5, '5.2', []]];
for (let i = 0; i < ENVMAPS.length; i++) {
  const [seed, floor, lv, sp] = ENVMAPS[i];
  runScene({ name: 'dungeon env f' + floor + ' s' + seed, nav: DG(seed, floor, lv, sp), level: lv, kind: 'dungeon', rseed: 700 + i, wseed: 900 + i, env: true, weapon: { id: 'w_novice_sword' } }, (f, w) => {
    f(2);
    propsScript(f, w);
    surfScript(f, w);
    groundScript(f, w);
    strikeScript(f, w);
  });
}
// Стенд с поверхностями: враги в огне, в луже, под током, на особом полу, у взрывной бочки, в ловушках
runScene({ name: 'bench env', nav: DG(1, 1, '1.2', ['secret']), level: '1.2', kind: 'dungeon', rseed: 800, bench: true, env: true }, (f, w) => {
  f(1, {}, [{ op: 'breakables' }, { op: 'surfaces' }, { op: 'traps' }]);
  f(1, {}, (w) => placeDummies(w, FOES.slice(0, 4)).concat([{ op: 'sethome' }])); f(2);
  f(1, {}, (w) => { const ops = []; for (const e of w.enemies) { const i = E.tileOf(w, e.x, e.y); ops.push({ op: 'ignite', i, f: true }); } return ops; }); f(60);
  f(1, {}, (w) => { const ops = []; for (const e of w.enemies) { const i = E.tileOf(w, e.x, e.y); ops.push({ op: 'soak', i: i + 1 }, { op: 'soak', i: i + 1 + w.nav.proc.tw }); } return ops; }); f(20);
  f(1, {}, (w) => { const e = w.enemies[1]; return [{ op: 'soak', i: E.tileOf(w, e.x, e.y) }, { op: 'onEl', x: e.x, y: e.y, el: 'lightning' }]; }); f(60);
  f(1, {}, [{ op: 'wel', v: 'fire' }]); for (let k = 0; k < 6; k++) { f(1, { attack: true, attackPress: true }); f(15); }
  f(1, {}, [{ op: 'wel', v: 'water' }]); for (let k = 0; k < 6; k++) { f(1, { attack: true, attackPress: true }); f(15); }
  f(1, {}, [{ op: 'wel', v: 'lightning' }]); for (let k = 0; k < 6; k++) { f(1, { attack: true, attackPress: true }); f(15); }
  f(1, {}, [{ op: 'p', k: 'skillId', v: 'w_whirl' }, { op: 'p', k: 'skillCd', v: 0 }]); f(1, { skill: true }); f(120);
  // враги на траве горят и поджигают её; враг-босс в огне и под током
  f(1, {}, (w) => { const P_ = w.nav.proc, ops = []; let n = 0; for (let i = 0; i < w.surf.length && n < 3; i++) if (w.surf[i] === E.S_GRASS) { const x = (i % P_.tw + 0.5) * P_.T, y = (Math.floor(i / P_.tw) + 0.5) * P_.T; if (w.nav.isWalk(x, y)) { ops.push({ op: 'enemy', type: 'boar', x, y, hp: 3000, boss: n === 2 }); n++; i += 40; } } return ops; });
  for (let k = 0; k < 6; k++) { f(1, {}, (w) => { const ops = []; for (const e of w.enemies.slice(-3)) ops.push({ op: 'hitE', i: w.enemies.indexOf(e), mult: 0.2, o: { el: 'fire' } }); return ops; }); f(100); }
  // враги на особом полу (лава, яд, шипы) и в ловушках
  f(1, {}, (w) => { const P_ = w.nav.proc, ops = [], seen = {}; for (let i = 0; i < P_.ground.length; i++) { const g = P_.ground[i]; if (!g || seen[g]) continue; const x = (i % P_.tw + 0.5) * P_.T, y = (Math.floor(i / P_.tw) + 0.5) * P_.T; if (!w.nav.isWalk(x, y)) continue; seen[g] = 1; ops.push({ op: 'enemy', type: 'boar', x, y, hp: 2000 }); }
    for (const t of w.traps.slice(0, 3)) ops.push({ op: 'enemy', type: 'kobold', x: t.x, y: t.y, hp: 800 }); return ops; });
  f(240);
  // взрывная бочка рядом с врагами и героем
  f(1, {}, (w) => { const b = w.breakables.find((x) => !x.dead && x.type === 'xbarrel'); if (!b) return []; return [{ op: 'heal' }, { op: 'enemy', type: 'kobold', x: b.x + 20, y: b.y, hp: 20 }, { op: 'enemy', type: 'boar', x: b.x - 20, y: b.y, hp: 5000, boss: true }, { op: 'enemy', type: 'boar', x: b.x, y: b.y + 30, hp: 300, elite: true }, { op: 'tp', x: b.x + 10, y: b.y + 10 }, { op: 'breakIn', x: b.x, y: b.y, r: 10 }]; });
  f(120);
});
// Данж на нарисованной карте: движение, атаки, лут
runScene({ name: 'dungeon classic sak1', nav: { type: 'classic', id: 'sak1' }, level: '1.1', kind: 'dungeon', rseed: 900, weapon: { id: CLS.bow[0] }, items: [['potion_s', 3]] }, (f, w) => {
  f(2); moveScript(f); attackScript(f, w, [null, 'a', 'b'], CLS.bow[0], false); lootScript(f, w);
  f(1, {}, [{ op: 'heal' }, { op: 'p', k: 'hp', v: 20 }]); f(1, { potion: true }); f(2);
  f(1, {}, [{ op: 'breakables' }, { op: 'surfaces' }, { op: 'traps' }]); f(10, { attack: true });
});
// Забег с запасом: находки временные (temp)
runScene({ name: 'dungeon run loot', nav: DG(21, 2, '2.3'), level: '2.3', kind: 'dungeon', rseed: 910, prof: (p) => P.startRun(p) }, (f, w) => { f(2); lootScript(f, w); });

// ---------- запись ----------
const file = path.join(__dirname, 'parity_world.json');
fs.writeFileSync(file, JSON.stringify(out));
let frames = 0; for (const s of out.scenes) frames += s.frames.length;
console.log('Сцен: ' + out.scenes.length + ', кадров: ' + frames + ', ударов: ' + out.combat.hits.length + ', фигур: ' + out.combat.inShape.length + ' → ' + file + ' (' + (fs.statSync(file).size / 1048576).toFixed(1) + ' МБ)');
