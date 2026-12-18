// Эталон паритета рендера, часть 2: анимация существ и эффекты оружия (src/render/anim.js, src/render/weaponfx.js).
// Запускает настоящие файлы игры в node и пишет parity_render_anim.json: по каждому сценарию — журнал вызовов canvas
// (число строк, SHA-1, первые строки). Проверяющая сторона — ParityRenderAnim.cs (команда anim).
//   node parity_render_anim_gen.js            пересчитать эталон (нужно только при изменении JS или данных)
//   node parity_render_anim_gen.js --dump N   полный журнал сценария N → parity_render_anim.dump.N.log
//   node parity_render_anim_gen.js --list     список сценариев
//   node parity_render_anim_gen.js --coverage какие участки anim.js / weaponfx.js сценарии не выполнили
//
// Существа строятся настоящим ядром (new SA.World на процедурном лобби, world.makeHero, SA.AI.makeEnemy, SA.Bosses.make,
// SA.Profile.weaponStats), затем состояние задаётся прямо полями (атака, кувырок, заряд, замах, удар…) — по шагам сценария;
// после каждого шага — SA.Anim.draw. Эффекты оружия — SA.WeaponFX.spawn / chargeAura / trail / thrown / projEmit / auraEmit
// и цикл частиц как в renderer.drawFx. Те же шаги выполняет C# (ParityRenderAnim.cs).
//
// getImageData (по нему броня ищет силуэт тела) в подставном canvas возвращает нули; здесь и в C# он отдаёт одинаковый
// условный силуэт — эллипс по размеру холста (patternAlpha), чтобы выполнялась вся отрисовка доспехов.
process.env.TZ = 'UTC';
const fs = require('fs'), path = require('path');
const L = require('./render_parity_lib.js');
const S = L.S;

const W = L.createWorld({
  core: ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'companion'],
  render: ['src/render/assets.js', 'src/ui/icons.js', 'src/render/weaponfx.js', 'src/render/anim.js'],
  init(W) { W.SA.UIIcons.init(W.D); W.SA.Assets.preload(W.D); },
});
const SA = W.SA, U = W.U, D = W.D;
SA.Profile.init(D); SA.Combat.init(D);

// ---------- условный силуэт для getImageData (то же — PatternSurface в C#) ----------
function patternAlpha(x, y, cw, ch) {
  const dx = 2 * x + 1 - cw, dy = 20 * y + 10 - 12 * ch;
  return 4 * dx * dx * 5776 * ch * ch + 100 * dy * dy * cw * cw <= 5776 * cw * cw * ch * ch ? 255 : 0;
}
{
  const doc = W.ctx.document, make = doc.createElement.bind(doc);
  W.ctx.document = Object.assign(Object.create(doc), {
    createElement(tag) {
      const c = make(tag);
      if (tag !== 'canvas') return c;
      const get = c.getContext.bind(c);
      let wrapped = null;
      c.getContext = () => {
        if (wrapped) return wrapped;
        const real = get();
        const gid = (x, y, w, h) => {
          const r = real.getImageData(x, y, w, h);
          for (let j = 0; j < h; j++) for (let i = 0; i < w; i++) r.data[(j * w + i) * 4 + 3] = patternAlpha(x + i, y + j, c.width, c.height);
          return r;
        };
        wrapped = new Proxy(real, { get(t, k) { return k === 'getImageData' ? gid : t[k]; }, set(t, k, v) { t[k] = v; return true; } });
        return wrapped;
      };
      return c;
    },
  });
}

// ---------- мир и существа ----------
function makeWorld(sc) {
  const p = SA.Profile.fresh();
  const nav = new SA.NavGrid(SA.ProcGen.lobby({ season: null, town: false }));
  const lv = sc.level ? D.levels[sc.level] : null;
  const w = new SA.World({ data: D, profile: p, nav, kind: lv ? 'dungeon' : 'hub', level: lv, seed: 7 });
  return { w, p };
}
function weaponOf(p, spec) { return SA.Profile.weaponStats(p, { id: spec.id, arch: spec.arch || undefined, plus: 0 }); }
function makeEnt(E, spec) {
  const { w, p } = E;
  switch (spec.make) {
    case 'hero': {
      if (spec.skin) p.skins.hero[spec.id] = spec.skin;
      const h = w.makeHero(spec.id, spec.x || 100, spec.y || 100, !!spec.companion);
      if (spec.weapon) h.weapon = weaponOf(p, spec.weapon);
      if (spec.gear) h.gearVis = { armor: spec.gear.armor || null, helmet: spec.gear.helmet || null };
      if (spec.party) w.heroes.push(h);
      return h;
    }
    case 'enemy': {
      const e = SA.AI.makeEnemy(w, spec.type, spec.x || 100, spec.y || 100, { elite: !!spec.elite, noSpawnAnim: true });
      if (spec.affix) SA.Modes.applyAffix(w, e, spec.affix);
      return e;
    }
    case 'boss': return SA.Bosses.make(w, spec.id, spec.x || 100, spec.y || 100, null);
    case 'bossDecoy': {
      const b = SA.Bosses.make(w, spec.id, spec.x || 100, spec.y || 100, null);
      return { kind: 'enemy', decoyOf: b, type: b.type, def: b.def, name: b.name, sprite: b.sprite, tint: b.tint, x: b.x + 30, y: b.y, r: b.r, h: b.h,
        hp: 1, maxHp: 1, el: b.el, speed: b.speed, face: 0, dir: 'down', walkT: 0, status: {}, vulnTime: 0, shieldTime: 0, invuln: 0, hurt: 0,
        contactCd: 9, spawnT: 0, alpha: 0.85, lifeT: 5, summoned: true, atkCd: 99 };
    }
    case 'npc': { const n = { kind: 'npc', id: 'n', name: 'n', sprite: spec.sprite, x: spec.x || 100, y: spec.y || 100, dir: spec.dir || 'down', filter: spec.filter || null }; if (spec.h !== undefined) n.h = spec.h; return n; }
    case 'fox': return { sprite: spec.sprite, dir: spec.dir || 'down', x: spec.x || 100, y: spec.y || 100 };
  }
  throw new Error('нет вида ' + spec.make);
}
// Объект, который рисуется на шаге: у литералов renderer.js — новый на каждый кадр (как Object.assign в drawEntities).
function drawTarget(spec, e) {
  if (spec.make === 'npc') return Object.assign({ h: 52, r: 12, walkT: 0 }, e);
  if (spec.make === 'fox') return { sprite: e.sprite, dir: e.dir, x: e.x, y: e.y, h: 52, r: 12, walkT: 0, alpha: 0.55 };
  return e;
}
function applySet(E, e, k, v) {
  switch (k) {
    case 'atk': e.atk = v ? Object.assign({}, v) : null; return;
    case 'dash': e.dash = v ? Object.assign({ vx: 0, vy: 0 }, v) : null; return;
    case 'gearVis': e.gearVis = v ? { armor: v.armor || null, helmet: v.helmet || null } : null; return;
    case 'weapon': e.weapon = weaponOf(E.p, v); return;
    case 'stun': e.status.stun = v; return;
    case 'history': e.history = []; for (let i = 0; i < v; i++) e.history.push('x'); return;
    default: e[k] = v;
  }
}
const newR = () => ({ time: 0, entScale: 0, cam: { zoom: 2, shake: 0 }, dpr: 1, fx: [], frameDt: 0 });
function setR(r, o) {
  if (!o) return;
  if (o.time !== undefined) r.time = o.time;
  if (o.entScale !== undefined) r.entScale = o.entScale;
  if (o.zoom !== undefined) r.cam.zoom = o.zoom;
  if (o.dpr !== undefined) r.dpr = o.dpr;
  if (o.frameDt !== undefined) r.frameDt = o.frameDt;
}
const pnum = (v) => W.env.N(v === undefined ? 0 : v);   // 3 знака, как числа команд canvas (иначе — разница в последнем бите sin/cos)
function dumpFx(W, r, from) {
  for (let i = from; i < r.fx.length; i++) {
    const f = r.fx[i];
    W.data('fx ' + f.kind + ' ' + [f.x, f.y, f.vx, f.vy, f.life, f.size, f.rot, f.vr, f.seed, f.r, f.w, f.a].map(pnum).join(' ') + ' ' + (f.color || '') + ' ' + (f.style || ''));
  }
}
// цикл частиц как в renderer.drawFx (новые частицы, добавленные во время обхода, рисуются в том же кадре)
function fxLoop(W, r, g, n, dt) {
  const FX = SA.WeaponFX;
  for (let k = 0; k < n; k++) {
    r.time += dt;
    for (const f of r.fx) {
      f.t += dt;
      if (f.kind === 'ep') { FX.drawEP(g, f, dt); continue; }
      g.save();
      if (FX.draw(r, g, f, dt)) { g.restore(); continue; }
      g.restore();
    }
    r.fx = r.fx.filter((f) => f.t < f.life);
    W.data('fx frame ' + k + ' n=' + r.fx.length + ' shake=' + S(r.cam.shake));
  }
}
async function warm(sc) {
  // атласы покадровых анимаций: в браузере первый anim() начинает загрузку и отдаёт null — грузим заранее без цвета
  for (const k of (sc.warm || []).concat(Object.keys(W.D.anims).filter((n) => /^(mob|hero)_/.test(n)))) SA.Assets.anim(k);
  await W.tick(); await W.tick();
}

const ops = {
  async ent(sc, W) {
    W.ctx.Math.random = L.mulberry(sc.seed);
    await warm(sc);
    const E = makeWorld(sc), spec = sc.ent;
    const e = makeEnt(E, spec);
    if (sc.prefetch) SA.Anim.prefetch(E.w);
    W.ctx.Math.random = L.mulberry(sc.seed + 1);
    const g = W.newCanvas().getContext('2d');
    const r = newR();
    for (const st of sc.steps) {
      if (st.set) for (const k of Object.keys(st.set)) applySet(E, e, k, st.set[k]);
      setR(r, st.r);
      if (st.clear) SA.Anim.clearCache();
      const n0 = r.fx.length;
      const H = SA.Anim.draw(r, g, drawTarget(spec, e), st.o || {});
      W.data('H=' + S(H) + ' fx=' + r.fx.length);
      dumpFx(W, r, n0);
    }
    if (sc.fxFrames) fxLoop(W, r, g, sc.fxFrames, 1 / 60);
    const ci = SA.Anim.cacheInfo();
    W.data('cache frames=' + ci.frames + ' mb=' + ci.mb + ' rnd=' + S(W.ctx.Math.random()));
  },
  async wfx(sc, W) {
    W.ctx.Math.random = L.mulberry(sc.seed);
    const E = makeWorld(sc);
    const h = E.w.makeHero(sc.hero || 'hunter', 200, 160, false);
    if (sc.weapon) h.weapon = weaponOf(E.p, sc.weapon);
    W.ctx.Math.random = L.mulberry(sc.seed + 1);
    const FX = SA.WeaponFX;
    const g = W.newCanvas().getContext('2d');
    const r = newR();
    const projs = [];
    for (const st of sc.steps) {
      setR(r, st.r);
      const n0 = r.fx.length;
      if (st.spawn) { const ev = Object.assign({}, st.spawn); if (ev.src === 'hero') ev.src = h; FX.spawn(r, ev); }
      if (st.aura) { h.chargeT = st.aura.chargeT; if (st.aura.weapon) h.weapon = weaponOf(E.p, st.aura.weapon); FX.chargeAura(r, g, h, st.aura.T); }
      if (st.emitScale !== undefined) FX.setEmitScale(st.emitScale);
      if (st.auraEmit) FX.auraEmit(r, st.auraEmit.el, st.auraEmit.x, st.auraEmit.y);
      if (st.emit) { const m = st.emit; FX.emitEl(r, m.el, m.x, m.y, m.n, m.a === null ? undefined : m.a, m.spread, m.o); }
      if (st.rgba) for (const [hex, a] of st.rgba) W.data('rgba ' + hex + ' ' + S(a) + ' = ' + FX.rgba(hex, a));
      if (st.proj) projs.push(Object.assign({}, st.proj));
      if (st.projFrames) {
        for (let k = 0; k < st.projFrames; k++) {
          r.time += 1 / 60;
          for (const p of projs) {
            p.x += p.vx / 60; p.y += p.vy / 60;
            FX.trail(g, p);
            if (p.owner === 'player' && p.kind !== 'shard') FX.projEmit(r, p);
            W.data('thrown ' + FX.thrown(g, p, r.time));
          }
        }
      }
      W.data('fx=' + r.fx.length);
      dumpFx(W, r, n0);
      if (st.fx) fxLoop(W, r, g, st.fx, st.dt || 1 / 60);
    }
    W.data('rnd=' + S(W.ctx.Math.random()));
  },
};

// ---------- сценарии ----------
const scenarios = [];
const add = (sc) => scenarios.push(sc);
let seedN = 1000;
const nextSeed = () => (seedN += 17);
const uniq = (a) => a.filter((v, i) => a.indexOf(v) === i);
const DIRS = ['down', 'right', 'up', 'left'];
const FACE = { down: Math.PI / 2, right: 0, up: -Math.PI / 2, left: Math.PI };
const heroIds = Object.keys(D.heroes);
const animKeys = Object.keys(D.anims);
const weaponIds = Object.keys(D.weapons);
const byClass = {};
for (const id of weaponIds) { const c = D.weapons[id].cls; (byClass[c] = byClass[c] || []).push(id); }
const classes = Object.keys(D.classes);
const elIds = Object.keys(D.elements);
const bodyArmor = Object.keys(D.armor).filter((k) => D.armor[k].slot !== 'head');
const helmets = Object.keys(D.armor).filter((k) => D.armor[k].slot === 'head');
const skinFilters = Object.keys(D.sys.skins);
const ATK_KINDS = ['slash', 'spin', 'flurry', 'smash', 'heavy', 'stab', 'longstab', 'thrust', 'wave', 'ground', 'overhead', 'javelin', 'throw', 'shoot', 'pierce', 'fan', 'burst', 'cast', 'orb', 'flick', 'нет_такого'];
const bossLevel = Object.keys(D.levels).find((k) => D.levels[k].boss && D.bosses[D.levels[k].boss.id] && D.bosses[D.levels[k].boss.id].tint) || Object.keys(D.levels).find((k) => D.levels[k].boss);

// Шаги героя: покой и ходьба во все стороны, атаки, взмах, выстрел, заряд, каст, щит, удар, кувырок, прыжок, рывок.
function heroSteps(opts) {
  const st = [];
  let t = 0.37, seq = 0;
  const push = (set, extra) => { t += 0.11; st.push(Object.assign({ set, r: { time: t } }, extra || {})); };
  for (const d of DIRS) {
    push({ dir: d, face: FACE[d], moving: false, walkT: 0 });
    push({ moving: true, walkT: 0.13 }); push({ walkT: 0.41 }); push({ walkT: 0.77 });
    push({ moving: false });
  }
  const kinds = opts.kinds || ATK_KINDS;
  for (let i = 0; i < kinds.length; i++) {
    const d = DIRS[i % 4], kind = kinds[i], dur = 0.3;
    seq++;
    for (const k of [0, 0.35, 0.8, 1.2]) push({ dir: d, face: FACE[d] + 0.2, atk: { kind, t: dur * k, dur, a: FACE[d] + 0.2, dir: i % 2 ? -1 : 1 }, atkSeq: seq, shot: kind === 'shoot' || kind === 'burst' || kind === 'pierce' ? 0.2 : 0 });
  }
  push({ atk: null, shot: 0 });
  for (const d of ['right', 'down']) for (const sw of [0.2, 0.1, 0.02]) push({ dir: d, face: FACE[d], swing: sw, swingA: FACE[d] - 0.3, swingDir: -1 });
  push({ swing: 0 });
  for (const sh of [0.25, 0.12, 0.03]) push({ shot: sh, swingA: 0.4 });
  push({ shot: 0 });
  for (const c of [0.1, 0.4, 0.75, 1.2]) push({ chargeT: c, dir: 'left', face: Math.PI });
  seq++; push({ chargeT: 0, atk: { kind: 'heavy', t: 0.02, dur: 0.4, a: Math.PI, dir: 1 }, atkSeq: seq });
  for (let k = 1; k <= 8; k++) { t += 0.04 - 0.11; push({ atk: { kind: 'heavy', t: 0.04 * k, dur: 0.4, a: Math.PI, dir: 1 } }); }
  push({ atk: null });
  for (const ck of ['skill', 'ult']) { push({ castKind: ck, castT: 0.5 }); push({ castT: 0.3 }); push({ castT: 0.1 }); push({ castT: 0, castKind: null }); }
  push({ guardTime: 1 }); push({ guardTime: 0, hurt: 0.1 }); push({ hurt: 0 });
  for (const k of [0.9, 0.5, 0.1]) push({ dash: { roll: true, t: 0.3 * k, dur: 0.3, a: 2.5 } });
  for (const k of [0.8, 0.3]) push({ dash: { leap: true, t: 0.4 * k, dur: 0.4, a: 0.3 }, moving: true });
  push({ dash: { t: 0.1, dur: 0.2, a: 1 }, moving: false });
  push({ dash: null });
  push({ down: true, reviveT: 0 }); push({ reviveT: 1.5 }); push({ dir: 'left', face: Math.PI, reviveT: 3.9 }); push({ dir: 'right', face: 0.2 }); push({ down: false, reviveT: 0 });
  if (opts.zoom) { push({}, { r: { time: t, entScale: 3.7 } }); push({}, { r: { time: t, entScale: 0, zoom: 3, dpr: 2 } }); }
  return st;
}

// 1. Каждый герой: родное оружие, другое оружие, скины, союзник
heroIds.forEach((id, hi) => {
  const hero = D.heroes[id], warmK = [hero.sprite];
  add({ name: 'герой ' + id + ': родное оружие', op: 'ent', seed: nextSeed(), warm: warmK, ent: { make: 'hero', id }, steps: heroSteps({ zoom: hi < 2 }), fxFrames: 20 });
  const cls = classes[(hi * 3 + 1) % classes.length], wid = byClass[cls][0];
  add({ name: 'герой ' + id + ': оружие ' + wid + ' (' + cls + '), скин ' + skinFilters[hi % skinFilters.length], op: 'ent', seed: nextSeed(), warm: warmK,
    ent: { make: 'hero', id, skin: skinFilters[hi % skinFilters.length], weapon: { id: wid } }, steps: heroSteps({}), fxFrames: 10 });
  add({ name: 'герой ' + id + ': союзник (без брони)', op: 'ent', seed: nextSeed(), warm: warmK, ent: { make: 'hero', id, companion: true }, steps: heroSteps({ kinds: ATK_KINDS.slice(hi % 5, hi % 5 + 4) }) });
});
// 2. Все классы оружия в руке (все архетипы) на двух героях
classes.forEach((cls, ci) => {
  const ids = byClass[cls], arches = Object.keys(D.sys.archetypes[cls] || { a: 1 });
  const hid = ci % 2 ? 'witch' : 'hunter';
  const steps = [];
  let t = 0.5;
  arches.forEach((arch, ai) => {
    const wid = ids[ai % ids.length];
    for (const d of DIRS) {
      t += 0.09;
      steps.push({ set: { weapon: { id: wid, arch }, dir: d, face: FACE[d], moving: false, atk: null, swing: 0, shot: 0, chargeT: 0 }, r: { time: t } });
      for (const sw of [0.22, 0.08]) { t += 0.05; steps.push({ set: { swing: sw, swingA: FACE[d], swingDir: 1 }, r: { time: t } }); }
      t += 0.05; steps.push({ set: { swing: 0, shot: 0.2, swingA: FACE[d] }, r: { time: t } });
      t += 0.05; steps.push({ set: { shot: 0, chargeT: 0.5 }, r: { time: t } });
      for (const kind of ['slash', 'stab', 'burst', 'pierce']) { t += 0.05; steps.push({ set: { chargeT: 0, atk: { kind, t: 0.1, dur: 0.3, a: FACE[d] } , shot: 0.15 }, r: { time: t } }); }
    }
  });
  add({ name: 'оружие ' + cls + ': ' + arches.join(',') + ' у ' + hid, op: 'ent', seed: nextSeed(), warm: [D.heroes[hid].sprite], ent: { make: 'hero', id: hid }, steps, fxFrames: 5 });
});
// 3. Броня и шлемы: каждая броня с шлемом по кругу, на всех героях по очереди; виды спереди, сбоку, сзади; кадры клипа и целый спрайт
const dressSteps = (armor, helmet) => {
  const st = [];
  let t = 1.1;
  const gear = { armor, helmet };
  for (const d of DIRS) {
    t += 0.13; st.push({ set: { gearVis: gear, dir: d, face: FACE[d], moving: false }, r: { time: t } });
    t += 0.13; st.push({ set: { moving: true, walkT: 0.3 }, r: { time: t } });
    t += 0.13; st.push({ set: { moving: false, atk: { kind: 'slash', t: 0.1, dur: 0.3, a: FACE[d] }, atkSeq: st.length }, r: { time: t } });
    t += 0.13; st.push({ set: { atk: null, dash: { roll: true, t: 0.1, dur: 0.3, a: 1 } }, r: { time: t } });
    t += 0.13; st.push({ set: { dash: null }, r: { time: t } });
  }
  return st;
};
const nDress = Math.max(bodyArmor.length, helmets.length);
for (let i = 0; i < nDress; i++) {
  const armor = bodyArmor[i % bodyArmor.length], helmet = helmets[(i * 7) % helmets.length], id = heroIds[i % heroIds.length];
  add({ name: 'броня ' + armor + ' + шлем ' + helmet + ' на ' + id, op: 'ent', seed: nextSeed(), warm: [D.heroes[id].sprite], ent: { make: 'hero', id, gear: { armor, helmet } }, steps: dressSteps(armor, helmet) });
}
// только броня / только шлем / ничего; броня на союзнике
add({ name: 'только броня (все виды) на fox', op: 'ent', seed: nextSeed(), warm: ['hero_fox'], ent: { make: 'hero', id: 'fox' }, steps: [].concat(...bodyArmor.map((a) => dressSteps(a, null).slice(0, 6))) });
add({ name: 'только шлем (все виды) на lizard', op: 'ent', seed: nextSeed(), warm: ['hero_lizard'], ent: { make: 'hero', id: 'lizard' }, steps: [].concat(...helmets.map((hm) => dressSteps(null, hm).slice(0, 6))) });
add({ name: 'броня на союзнике', op: 'ent', seed: nextSeed(), warm: ['hero_golem'], ent: { make: 'hero', id: 'golem', companion: true, gear: { armor: bodyArmor[3], helmet: helmets[2] } }, steps: dressSteps(bodyArmor[3], helmets[2]) });
add({ name: 'броня на целом спрайте (клипы с родным оружием, в руках лук)', op: 'ent', seed: nextSeed(), warm: ['hero_cat'], ent: { make: 'hero', id: 'hunter', weapon: { id: byClass.bow[0] }, gear: { armor: bodyArmor[8], helmet: helmets[5] } }, steps: dressSteps(bodyArmor[8], helmets[5]) });
add({ name: 'броня на целом спрайте: griffin с посохом', op: 'ent', seed: nextSeed(), warm: ['hero_griffin'], ent: { make: 'hero', id: 'griffin', weapon: { id: byClass.staff[0] }, gear: { armor: bodyArmor[12], helmet: helmets[9] } }, steps: dressSteps(bodyArmor[12], helmets[9]) });
// 4. Предзагрузка атласов пати и босса уровня, вытеснение кэша кадров (крупный масштаб)
add({ name: 'prefetch: пати и босс уровня ' + bossLevel, op: 'ent', seed: nextSeed(), level: bossLevel, prefetch: true, warm: animKeys, ent: { make: 'hero', id: 'medusa', party: true }, steps: heroSteps({ kinds: ['slash'] }).slice(0, 8) });
{
  const st = [];
  for (let i = 0; i < 14; i++) st.push({ set: { dir: DIRS[i % 4], face: FACE[DIRS[i % 4]], moving: i % 3 === 1, walkT: i * 0.21 }, r: { time: 1 + i * 0.3, entScale: 30 + (i % 5) * 4 } });
  for (let i = 0; i < 6; i++) st.push({ set: { dir: DIRS[i % 4] }, r: { time: 9 + i * 0.3, entScale: 30 } });
  st.push({ clear: true, r: { entScale: 2 } });
  st.push({ set: { dir: 'down' }, r: { entScale: 5000 } });   // кадр больше 4096 — пропускается
  add({ name: 'кэш кадров: вытеснение и сброс', op: 'ent', seed: nextSeed(), warm: ['hero_siren'], ent: { make: 'hero', id: 'siren', gear: { armor: bodyArmor[0], helmet: helmets[0] } }, steps: st });
}
// 5. Враги всех видов: покой, шаг, замах, удар, вздрагивание, рывок, прыжок, оглушение, появление, гибель; элита, свойства, ярость
const enemyIds = Object.keys(D.enemies);
const affixes = Object.keys(D.sys.affixes || {});
function enemySteps(i) {
  const st = [];
  let t = 0.21 + i * 0.07;
  const push = (set) => { t += 0.09; st.push({ set, r: { time: t } }); };
  for (const d of DIRS) { push({ dir: d, face: FACE[d], moving: false }); push({ moving: true, walkT: 0.2 + i * 0.01 }); push({ walkT: 0.55 }); push({ moving: false }); }
  for (const w of [1.2, 0.6, 0.33, 0.3, 0.2, 0.1, 0.02]) push({ windT: w, windD: i % 2 ? 1.2 : 0, dir: 'right' });
  push({ windT: 0 });
  for (const s of [0.21, 0.17, 0.1, 0.03]) push({ strikeT: s, atkA: 0.7 });
  push({ strikeT: 0, hurt: 0.1 }); push({ hurt: 0.03, dir: 'left' }); push({ hurt: 0 });
  push({ state: 'dash', atkA: 2.2 }); push({ atkA: -0.4, dir: 'up' }); push({ state: 'idle' });
  for (const k of [0.9, 0.5, 0.1]) push({ jumpDur: 0.6, jumpT: 0.6 * k });
  push({ jumpDur: 0, jumpT: 0 });
  push({ stun: 1 }); push({ stun: 0, filter: 'saturate(1.8) brightness(1.08) hue-rotate(-12deg)' }); push({ filter: null });
  push({ spawnT: 0.6 }); push({ spawnT: 0.2, windT: 0.2 }); push({ spawnT: 0, windT: 0 });
  push({ alpha: 0.35 }); push({ alpha: 1 });
  push({ dead: true, deathT: 0.45 }); push({ deathT: 0.1 }); push({ shattered: true }); push({ dead: false, shattered: false });
  return st;
}
enemyIds.forEach((type, i) => {
  add({ name: 'враг ' + type + (i % 4 === 1 ? ' (элита)' : '') + (i % 3 === 2 ? ' свойство ' + affixes[i % affixes.length] : ''), op: 'ent', seed: nextSeed(),
    ent: { make: 'enemy', type, elite: i % 4 === 1, affix: i % 3 === 2 ? affixes[i % affixes.length] : null }, steps: enemySteps(i), fxFrames: 3 });
});
// 6. Боссы: клипы покоя и ходьбы, атаки по истории приёмов, фирменный приём, уязвимость, замах; иллюзии босса
function bossSteps(i) {
  const st = [];
  let t = 0.3 + i * 0.05;
  const push = (set) => { t += 0.13; st.push({ set, r: { time: t } }); };
  for (const d of DIRS) { push({ dir: d, face: FACE[d], moving: false }); push({ moving: true, walkT: 0.4 }); push({ moving: false, dashing: true }); push({ dashing: false }); }
  for (let k = 1; k <= 5; k++) { push({ history: k, sinceSig: k === 3 ? 0 : k, busy: k % 2 ? 1.1 : 0 }); push({}); push({}); push({}); }
  push({ vulnTime: 2 }); push({ vulnTime: 0, hurt: 0.1 }); push({ hurt: 0 });
  for (const w of [0.9, 0.3, 0.1]) push({ windT: w, windD: 0.9 }); push({ windT: 0 });
  for (const s of [0.2, 0.05]) push({ strikeT: s, atkA: 1.2 }); push({ strikeT: 0 });
  push({ spawnT: 0.8 }); push({ spawnT: 0 });
  push({ dead: true, deathT: 0.3 });
  return st;
}
Object.keys(D.bosses).forEach((id, i) => {
  add({ name: 'босс ' + id, op: 'ent', seed: nextSeed(), warm: [D.bosses[id].sprite], ent: { make: 'boss', id }, steps: bossSteps(i) });
  if (i % 4 === 0) add({ name: 'иллюзия босса ' + id, op: 'ent', seed: nextSeed(), warm: [D.bosses[id].sprite], ent: { make: 'bossDecoy', id }, steps: bossSteps(i).slice(0, 30) });
});
// 7. Жители, герой на постаменте, иллюзия-лис, неизвестный спрайт, картинок нет
const npcSprites = uniq(Object.keys(D.sprites).filter((k) => /^npc_/.test(k))).slice(0, 6);
const litSteps = () => { const st = []; let t = 0.5; for (const d of DIRS.concat(['нет'])) { t += 0.2; st.push({ set: { dir: d }, r: { time: t } }); t += 0.2; st.push({ set: { x: 100 + t }, r: { time: t } }); } return st; };
npcSprites.forEach((sp, i) => add({ name: 'житель ' + sp, op: 'ent', seed: nextSeed(), warm: D.anims[sp] ? [sp] : [], ent: { make: 'npc', sprite: sp, filter: i % 2 ? 'hue-rotate(120deg)' : null }, steps: litSteps(), o: {} }));
add({ name: 'герой на постаменте (силуэт)', op: 'ent', seed: nextSeed(), ent: { make: 'npc', sprite: 'hero_cat', filter: 'brightness(0.12) saturate(0)', h: 52 }, steps: litSteps() });
add({ name: 'иллюзия-лис', op: 'ent', seed: nextSeed(), ent: { make: 'fox', sprite: 'hero_fox' }, steps: litSteps().map((s) => Object.assign(s, { o: { ghost: true } })) });
add({ name: 'неизвестный спрайт и высота 0', op: 'ent', seed: nextSeed(), ent: { make: 'npc', sprite: 'нет_такого' }, steps: [{ set: {}, r: { time: 1 } }, { set: { sprite: 'mob_boar', h: 0 }, r: { time: 1.2 } }, { set: { h: 30 }, r: { time: 1.3 }, o: { noShadow: true } }] });
add({ name: 'герой: картинок нет', op: 'ent', seed: nextSeed(), noImages: true, ent: { make: 'hero', id: 'hunter' }, steps: heroSteps({ kinds: ['slash'] }).slice(0, 6) });
add({ name: 'враг: картинок нет', op: 'ent', seed: nextSeed(), noImages: true, ent: { make: 'enemy', type: enemyIds[0] }, steps: enemySteps(0).slice(0, 8) });

// 8. Эффекты оружия: следы ударов всех видов во всех стихиях, попадания, ударные волны, звёзды, осколки
const STYLES = ATK_KINDS.slice(0, 20);
STYLES.forEach((style, si) => {
  const steps = [];
  const els = [null].concat(elIds);
  els.forEach((el, ei) => {
    const a = (ei * 0.7) % 6.28 - 3.14;
    steps.push({ spawn: { kind: 'atk', style, src: 'hero', a, dur: 0.24 + (ei % 3) * 0.05, range: ei % 4 ? 40 + ei * 5 : 0, dir: ei % 2 ? -1 : 0, big: ei % 3 === 1, full: ei % 5 === 2, charge: ei % 5 === 2 ? 1 : 0, color: el ? D.elements[el].color : '#ffffff', el: el || undefined },
      r: { frameDt: ei % 2 ? 1 / 30 : 0 }, fx: ei % 4 === 3 ? 25 : 4, dt: 1 / 60 });
  });
  steps.push({ fx: 40, dt: 1 / 30 });
  add({ name: 'weaponfx: след ' + style + ' во всех стихиях', op: 'wfx', seed: nextSeed(), steps });
});
{
  const steps = [];
  elIds.concat([null]).forEach((el, i) => {
    steps.push({ spawn: { kind: 'hit', x: 120 + i * 3, y: 90, a: i * 0.5, color: '#ff8a7a', crit: i % 3 === 0, big: i % 3 === 1, el: el || undefined }, fx: 6 });
  });
  steps.push({ spawn: { kind: 'quake', x: 150, y: 150, r: 60, color: '#c9a27a' }, fx: 10 });
  steps.push({ spawn: { kind: 'starfall', x: 170, y: 140 }, fx: 10 });
  steps.push({ spawn: { kind: 'shards', x: 130, y: 130, color: '#9fd8ff' }, fx: 30 });
  steps.push({ spawn: { kind: 'нет_такого', x: 1, y: 1 } });
  steps.push({ fx: 60, dt: 1 / 20 });
  add({ name: 'weaponfx: попадания, ударная волна, звездопад, осколки', op: 'wfx', seed: nextSeed(), steps });
}
// предел частиц: много событий подряд
{
  const steps = [];
  for (let i = 0; i < 40; i++) steps.push({ spawn: { kind: i % 2 ? 'quake' : 'hit', x: 100 + i, y: 100, r: 50, a: i, color: '#ffffff', crit: true, el: elIds[i % elIds.length] } });
  for (let i = 0; i < 6; i++) steps.push({ spawn: { kind: 'atk', style: 'wave', src: 'hero', a: i, dur: 0.3, range: 60, dir: 1, full: true, color: '#fff', el: 'fire' } });
  steps.push({ fx: 30 });
  add({ name: 'weaponfx: предел частиц', op: 'wfx', seed: nextSeed(), steps });
}
// аура заряда для каждой стихии; стихийные частицы напрямую; дыхание оружия; экономия батареи
{
  const steps = [];
  elIds.forEach((el, i) => {
    const wid = weaponIds.find((w) => D.weapons[w].el === el) || weaponIds[0];
    for (const c of [0.05, 0.4, 0.69, 0.7, 1.5]) steps.push({ aura: { chargeT: c, T: 0.7, weapon: { id: wid } }, r: { time: i + c } });
  });
  steps.push({ fx: 20 });
  add({ name: 'weaponfx: аура заряда во всех стихиях', op: 'wfx', seed: nextSeed(), steps });
}
{
  const steps = [];
  for (const k of [1, 0.5, 0.3]) {
    steps.push({ emitScale: k });
    elIds.concat(['нет_такой']).forEach((el, i) => {
      steps.push({ emit: { el, x: 100, y: 100, n: 3.4 + i * 0.3, a: i % 3 ? i * 0.4 : null, spread: i % 4 ? 0.8 : 0, o: i % 2 ? { jit: 9, speed: 1.3, size: 0.7, life: 1.2, vx: 20, vy: -10 } : null } });
      steps.push({ auraEmit: { el, x: 90, y: 80 }, r: { frameDt: i % 3 ? 0.2 : 0 } });
    });
    steps.push({ fx: 45, dt: 1 / 45 });
  }
  steps.push({ emitScale: 1 });
  steps.push({ rgba: [['#fff', 0.5], ['#12ab9f', 0.25], ['#12ab9f80', 1], ['#1234', 0.1], ['#zz', 0.3], ['red', 0.4], [null, 1], ['', 0], ['#ffe14a', 0.123456789]] });
  add({ name: 'weaponfx: стихийные частицы, дыхание оружия, rgba', op: 'wfx', seed: nextSeed(), steps });
}
// снаряды: шлейф, стихийный след, метаемое оружие
{
  const steps = [];
  const icons = [byClass.dagger[0], byClass.spear[0], 'нет_такого', ''];
  const kinds = ['bow', 'arrow2', 'mbolt', 'javelin', 'dagger', 'shard', 'sorb', 'petal'];
  kinds.forEach((kind, i) => {
    steps.push({ proj: { kind, owner: i % 3 === 2 ? 'enemy' : 'player', x: 50 + i * 10, y: 60, vx: 200 * Math.cos(i), vy: 200 * Math.sin(i), r: 3 + i % 4, color: ['#ff5a1a', '#5cb8ff', '#ffffff', '#9be25a'][i % 4], el: i % 4 === 3 ? undefined : elIds[(i * 5) % elIds.length], icon: kind === 'javelin' ? icons[1] : kind === 'dagger' ? icons[0] : kind === 'shard' ? icons[2] : kind === 'petal' ? icons[3] : undefined, born: i % 2 ? 0.3 : undefined } });
  });
  steps.push({ projFrames: 10, r: { frameDt: 1 / 60 } });
  steps.push({ projFrames: 10, r: { frameDt: 0 } });
  steps.push({ fx: 30 });
  add({ name: 'weaponfx: снаряды (шлейф, след, метаемое)', op: 'wfx', seed: nextSeed(), steps });
}

// ---------- покрытие ----------
async function coverage() {
  const inspector = require('inspector'), session = new inspector.Session();
  session.connect();
  const post = (m, p) => new Promise((res, rej) => session.post(m, p, (e, r) => (e ? rej(e) : res(r))));
  await post('Profiler.enable');
  await post('Profiler.startPreciseCoverage', { callCount: true, detailed: true });
  for (const sc of scenarios) { W.reset(sc); await ops[sc.op](sc, W); }
  const { result } = await post('Profiler.takePreciseCoverage');
  for (const f of ['src/render/anim.js', 'src/render/weaponfx.js']) {
    const text = fs.readFileSync(path.join(L.ROOT, f), 'utf8');
    const hit = new Uint8Array(text.length), seen = new Uint8Array(text.length);
    for (const s of result.filter((r) => r.url === f)) {
      const cur = new Uint8Array(text.length).fill(1);
      for (const fn of s.functions) for (const r of fn.ranges) for (let i = r.startOffset; i < r.endOffset; i++) cur[i] = r.count > 0 ? 1 : 0;
      for (let i = 0; i < text.length; i++) { seen[i] = 1; if (cur[i]) hit[i] = 1; }
    }
    const miss = [];
    let i = 0;
    while (i < text.length) {
      if (!seen[i] || hit[i]) { i++; continue; }
      let j = i; while (j < text.length && !hit[j]) j++;
      const frag = text.slice(i, j).replace(/\s+/g, ' ').trim();
      if (frag.length > 1) miss.push('  строка ' + text.slice(0, i).split('\n').length + ': ' + frag.slice(0, 150));
      i = j;
    }
    console.log(f + ': невыполненных участков ' + miss.length);
    for (const m of miss) console.log(m);
  }
}

if (process.argv[2] === '--coverage') coverage();
else L.main({ part: 'anim', world: W, scenarios, ops, meta: () => ({ heroes: heroIds.length, enemies: enemyIds.length, bosses: Object.keys(D.bosses).length, armor: bodyArmor.length, helmets: helmets.length, classes: classes.length }) });
