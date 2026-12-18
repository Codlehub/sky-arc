// Отчёт по балансу. Все 25 сюжетных уровней проходит бот со СМЕРТНЫМ героем рекомендуемого уровня в типичном
// снаряжении (бот из tools/sim_test.js бессмертен — здесь он получает урон, пьёт зелья и может погибнуть),
// по нескольку зёрен на уровень. Таблица: время зачистки, полученный урон в % от здоровья, гибели, выпитые зелья,
// монеты / опыт / материалы, применения ульты. Затем экономика: доход монет за забег против цен (оружие, герои,
// улучшения, грядки, маунты — сколько забегов нужно) , цены сундуков и товаров за zCoin. Выбросы помечены.
// Данные игры (data/**) не меняет. Всё воспроизводимо: случайность — от номера зерна.
// Запуск: node tools/balance_report.js [--seeds 3] [--out отчёт.md] [--json данные.json] [уровни …]
const fs = require('fs'), path = require('path'), vm = require('vm');
const ROOT = path.join(__dirname, '..');
const args = process.argv.slice(2);
const opt = (name, def) => { const i = args.indexOf('--' + name); if (i < 0) return def; const v = args[i + 1]; args.splice(i, 2); return v; };
const SEEDS = Math.max(1, +opt('seeds', 3)), OUT = opt('out', null), JSON_OUT = opt('json', null), WEAPON = opt('weapon', null);   // --weapon <id> — своё оружие вместо типичного
// --patch <файл.json> — проверить правку данных, не меняя data/**: объект накладывается на SA.DATA в памяти
// (ключи как в SA.DATA: levels, enemies, enemyScaling, bosses, weapons, armor, sys …; массивы заменяются целиком)
const PATCH = opt('patch', null);
const ONLY = args.filter((a) => !a.startsWith('--'));

// случайность ядра (Math.random в ИИ и бою) — от зерна забега: один и тот же запуск даёт те же числа
let rs = 1;
const rnd = () => { rs = (Math.imul(rs, 1664525) + 1013904223) >>> 0; return rs / 4294967296; };
const reseed = (n) => { rs = (n * 2654435761) >>> 0 || 1; for (let i = 0; i < 4; i++) rnd(); };
const M = Object.create(Math); M.random = rnd;
const ctx = { window: {}, console, Math: M, Date, performance: { now: () => Date.now() }, setTimeout: () => 0 };
ctx.window = ctx; vm.createContext(ctx);
const load = (f) => vm.runInContext(fs.readFileSync(path.join(ROOT, f), 'utf8'), ctx, { filename: f });
load('data/bundle.js');
for (const f of ['util', 'data', 'nav', 'procgen', 'combat', 'profile', 'modes', 'guards', 'pets', 'quests', 'stations', 'env', 'world', 'ai', 'arena', 'bosses', 'dungeon', 'companion', 'game']) load('src/core/' + f + '.js');
const SA = ctx.SA, D = SA.loadData(ctx.SKY_DATA), U = SA.U, P = SA.Profile;
if (PATCH) {
  const merge = (a, b) => { for (const k in b) { const v = b[k]; if (v && typeof v === 'object' && !Array.isArray(v) && a[k] && typeof a[k] === 'object') merge(a[k], v); else a[k] = v; } };
  merge(D, JSON.parse(fs.readFileSync(path.resolve(PATCH), 'utf8')));
}
SA.DATA = D;
// чья зона: зоны, созданные во время хода врага (замах, удар, приземление прыжка), помечаются им и его приёмом
let curFoe = null;
{ const aiUp = SA.AI.update; SA.AI.update = function (w, e, dt) { const prev = curFoe; curFoe = e; try { return aiUp(w, e, dt); } finally { curFoe = prev; } }; }
const MOVE_NAME = { thrust: 'выпад', sweep: 'взмах', slam: 'удар по земле', leap: 'прыжок', mortar: 'мортира', spikes: 'шипы', blink: 'удар после скачка', trap: 'ловушка', cloud: 'облако', firedash: 'огненный след' };
const store = {};
const storage = { get: (k) => store[k] || null, set: (k, v) => { store[k] = v; } };
const ui = { onScene() {}, onEvents() {}, openPanel() {}, showReward() {}, showDefeat() {}, onRunEnd() {}, showBlessing() {} };
const game = new SA.Game(D, storage, ui);

// ---------- герой: рекомендуемый уровень и типичное снаряжение ----------
// Оружие — обычное/необычное оружие своего этажа из лавки (меч, иначе катана, иначе сильнейшее ближнее), улучшение +2;
// броня — доспех этажа с ценой в лавке и обычный шлем этажа; таланты — все очки, поровну по веткам;
// три малых зелья на уровень; благословений столько, сколько набирается к этому уровню в забеге (x.1–x.3 — одно, x.4–x.5 — два).
const BOT = { potions: 3, plus: 2, react: 0.7, dodgeAt: 0.24, potionAt: 0.4, dt: 1 / 30, limit: 900, lootTime: 40 };
function typicalWeapon(floor) {
  const W = D.weapons, ids = Object.keys(W).filter((id) => W[id].floor === floor && !W[id].relic && (W[id].rarity === 'common' || W[id].rarity === 'uncommon') && D.classes[W[id].cls].kind === 'melee');
  const best = (cls) => ids.filter((id) => !cls || W[id].cls === cls).sort((a, b) => W[b].atk - W[a].atk)[0];
  return best('sword') || best('katana') || best();
}
function typicalArmor(floor) {
  const A = D.armor, of = (helm) => Object.keys(A).filter((id) => A[id].floor === floor && P.isHelmet(id) === helm);
  const body = of(false).filter((id) => A[id].price).sort((a, b) => A[b].def - A[a].def)[0] || of(false).sort((a, b) => A[a].def - A[b].def)[0];
  const helm = of(true).filter((id) => A[id].rarity === 'common')[0] || of(true).sort((a, b) => A[a].def - A[b].def)[0];
  return { body, helm };
}
function makeProfile(lid, repeat) {
  const L = D.levels[lid], p = P.fresh();
  p.settings.devMoney = false; p.settings.devUnlock = false; p.settings.devSeason = 'off';
  p.coins = 0; p.zcoin = 0; p.tutorialDone = true;
  p.heroProg.hunter = { level: L.lvl, xp: 0 };
  for (const l of D.levelOrder) { if (l === lid && !repeat) break; p.cleared[l] = { count: 1, best: 1 }; if (l === lid) break; }
  if (WEAPON && !D.weapons[WEAPON]) throw new Error('нет оружия ' + WEAPON);
  const wi = P.addInstance(p, WEAPON || typicalWeapon(L.floor)); wi.plus = BOT.plus; p.equip.weapon = wi.uid; p.sets[0].weapon = wi.uid;
  const ar = typicalArmor(L.floor);
  if (ar.body) p.equip.armor = P.addInstance(p, ar.body).uid;
  if (ar.helm) p.equip.helmet = P.addInstance(p, ar.helm).uid;
  p.stacks.potion_s = BOT.potions;
  // таланты: по одному рангу по кругу, пока есть очки
  const T = D.sys.talents || [];
  for (let guard = 0, any = true; any && guard < 60; guard++) { any = false; for (const t of T) if (P.learnTalent(p, 'hunter', t.id) === null) any = true; }
  return p;
}

// ---------- бот ----------
// Идёт к цели по полю потока, бьёт, использует навык и ульту. Как игрок, видит только то, что нарисовано: замах врага
// (windT), прыжок врага, летящие снаряды и уже появившиеся зоны. Замах и приземление замечает в 70% случаев и тогда
// кувыркается в сторону за ~0,25 с до удара; от снаряда уходит в половине случаев; из лужи/облака выходит; зелье пьёт
// ниже 40% здоровья.
function runLevel(lid, seed, repeat) {
  const L = D.levels[lid];
  reseed(seed * 131 + D.levelOrder.indexOf(lid) * 7 + 1);
  game.profile = makeProfile(lid, repeat);
  const w = game.enterDungeon(L, { mode: 'story', tier: 1, seed: seed * 1009 + D.levelOrder.indexOf(lid) * 17 + 5 });
  const nav = w.nav, dg = w.dungeon, dt = BOT.dt, pr = game.profile;
  w.autoChoice = true;
  const n = +String(lid).split('.')[1];
  for (let i = 0; i < (n >= 4 ? 2 : 1); i++) dg.offerBlessing();
  const flow = new SA.NavGrid.FlowField(nav, SA.World.PLAYER_R);
  const S = { lid, seed, time: 0, clear: 0, finished: false, src: {}, deaths: 0, deathsBoss: 0, bossT: 0, dmgBoss: 0, dmgHp: 0, dmgArmor: 0, potions: 0, ults: 0, kills: 0, coins: 0, coinsMobs: 0, xp: 0, mats: 0, tokens: 0, gear: 0, potFound: 0, lvlUps: 0, err: null, maxHp: w.player.maxHp, maxArmor: w.player.maxArmor, weapon: w.player.weapon.id };
  let t = 0, flowT = 0, flowKey = '', after = 0, prevHp = w.player.hp, prevArmor = w.player.armor, prevPot = 0, prevUlt = 0, strafe = 1, strafeT = 0, lootWait = 0;
  const lvl0 = P.heroLevel(pr, 'hunter');
  // от чего герой теряет здоровье: касание, рывок, снаряд, удар зоны, длительная зона (лужа, облако, след); остальное — горение и яд
  const ah = w.addHazard;
  w.addHazard = function (z) { if (curFoe && z.owner === 'enemy' && !z._by) { z._by = curFoe.type; z._mv = curFoe.isBoss ? null : curFoe.state === 'leap' ? 'leap' : curFoe.move; z._boss = !!(curFoe.isBoss || curFoe.mini); } return ah.call(this, z); };
  const dh = w.damageHero;
  w.damageHero = function (h, raw, src) {
    const hp0 = h.hp, ok = dh.call(this, h, raw, src);
    if (h === this.player && h.hp < hp0) {
      const nm = (t) => (D.enemies[t] ? D.enemies[t].name : D.bosses[t] ? D.bosses[t].name : t);
      // без источника — ловушки, отражённый урон (аффикс «зеркало»), механизмы арены; {el, persist} — огонь и ток на земле;
      // {el} — шипы и огонь ловушек, взрывная бочка, бомба
      const k = !src ? 'ловушка, отражение, механизм арены' : !src.kind && !src.shape && src.vx === undefined ? (src.persist ? 'огонь или ток на земле' : 'ловушка, бочка, бомба') : src.kind === 'enemy' ? (src.isBoss || src.mini ? 'босс' : src.state === 'dash' ? 'рывок' : 'касание') + ': ' + nm(src.type)
        : src.vx !== undefined ? 'снаряд' + (src.kind && src.kind !== 'orb' ? ' (' + src.kind + ')' : '') : src.shape ? (src.boss || src._boss ? 'зона босса' : src._by ? (src.persist ? 'лужа/след' : MOVE_NAME[src._mv] || 'удар зоной') + ': ' + nm(src._by) : src.persist ? 'лужа, облако, след' : 'удар зоной') : 'прочее';
      S.src[k] = (S.src[k] || 0) + (hp0 - Math.max(0, h.hp));
    }
    return ok;
  };
  // откуда монеты: с обычных врагов (середина вилки, уже с множителем уровня) — остальное дают сундуки и боссы
  const onKill = w.onEnemyKilled;
  w.onEnemyKilled = (e) => { if (!e.isBoss && !e.mini && e.coins) S.coinsMobs += (e.coins[0] + e.coins[1]) / 2 * w.mod.reward; onKill(e); };
  const goTo = (x, y, key) => { if (key !== flowKey || (flowT -= dt) <= 0) { flowKey = key; flowT = 0.4; flow.build(x, y); } return flow.dir(w.player.x, w.player.y); };
  const side = (p, ax, ay) => {   // шаг в сторону от линии угрозы — туда, где свободно
    const l = Math.hypot(ax, ay) || 1, c = [[-ay / l, ax / l], [ay / l, -ax / l]];
    if (strafe < 0) c.reverse();
    for (const d of c) { const q = { x: p.x, y: p.y, r: p.r, reachOnly: true }; if (nav.move(q, d[0] * 26, d[1] * 26) && U.dist(q.x, q.y, p.x, p.y) > 18) return d; }
    return c[0];
  };
  try {
    while (t < BOT.limit) {
      const p = w.player;
      if (p.down) {   // гибель: считаем и поднимаем с полным здоровьем — уровень меряется до конца
        S.deaths++; if (dg.boss && !dg.boss.dead) S.deathsBoss++;
        p.down = false; p.dead = false; p.reviveT = 0; p.hp = p.maxHp; p.armor = p.maxArmor; p.iframe = 2; p.status = {}; p.dash = null;
        prevHp = p.hp; prevArmor = p.armor;
      }
      const foes = w.enemies.filter((e) => e.kind === 'enemy' && !e.dead && !e.spawnT);
      const real = foes.filter((e) => !e.decoyOf);
      let tgt = null, td = 1e9;
      for (const e of (real.length ? real : foes)) { const d = U.dist(p.x, p.y, e.x, e.y); if (d < td) { td = d; tgt = e; } }
      let mx = 0, my = 0, dodge = false;
      if (dg.active && tgt) {
        let d = goTo(tgt.x, tgt.y, 'e');
        const reach = w.attackReach(p) + tgt.r - 8;
        if (td < 90 && td >= 30 && nav.los(p.x, p.y, tgt.x, tgt.y)) {
          const a = U.angTo(p.x, p.y, tgt.x, tgt.y), q = { x: p.x, y: p.y, r: p.r, reachOnly: true };
          if (nav.move(q, Math.cos(a) * 3, Math.sin(a) * 3) && U.dist(q.x, q.y, tgt.x, tgt.y) < td - 1) d = [Math.cos(a), Math.sin(a)];
        }
        if ((strafeT -= dt) <= 0) { strafeT = 1.5 + rnd() * 1.5; strafe = -strafe; }
        if (td < Math.max(30, reach * 0.7) || !d) { const a = U.angTo(p.x, p.y, tgt.x, tgt.y); d = [-Math.sin(a) * strafe, Math.cos(a) * strafe]; }
        if (d) { mx = d[0]; my = d[1]; }
      } else if (!dg.active) {
        // вне боя: добыча рядом → сундук комнаты → следующая цель уровня
        let goal = null, gd = 1e9;
        for (const l of w.loot) {
          if (l.weapon || l.taken || l._skip) continue;
          const d = U.dist(p.x, p.y, l.x, l.y);
          if (d < 420 && d < gd) { gd = d; goal = l; }
        }
        if (!goal) for (const c of w.chests) {
          if (c.opened || c.stash || c.secret || c._skip) continue;
          const d = U.dist(p.x, p.y, c.x, c.y);
          if (d < gd) { gd = d; goal = c; }
        }
        if (goal) {
          const d = goTo(goal.x, goal.y, 'g' + Math.round(goal.x) + ',' + Math.round(goal.y));
          goal._t = (goal._t || 0) + dt;
          if (!d || goal._t > (goal.kind === 'chest' ? 60 : 6)) goal._skip = true;   // недостижимо — не ждём
          else if (gd > 10) { mx = d[0]; my = d[1]; }
          lootWait = 0.8;
        } else if ((lootWait -= dt) <= 0) {
          const d = dg.finished ? null : dg.objectiveDir();
          if (d) { mx = d[0]; my = d[1]; }
        }
      }
      // угрозы, которые видит игрок
      if (!p.dash) {
        for (const e of foes) {
          // прыжок врага виден (полёт и тень): приземление ловится так же, как конец замаха
          if (e.state === 'leap' && e.jumpT > 0 && e.jumpT <= BOT.dodgeAt && p.stamina >= 25 && U.dist(p.x, p.y, e.x, e.y) < 200) {
            if (!e._jump) e._jump = rnd() < BOT.react ? 1 : 2;
            if (e._jump === 1) { const s = side(p, p.x - e.x, p.y - e.y); mx = s[0]; my = s[1]; dodge = true; e._jump = 3; break; }
          } else if (e.state !== 'leap') e._jump = 0;
          const was = e._w || 0; e._w = e.windT || 0;
          if (!(e.windT > 0)) { e._seen = 0; continue; }
          if (e.windT > was + 0.05) e._seen = 0;               // новый замах (в серии ударов — сразу за прежним)
          if (!e._seen) e._seen = rnd() < BOT.react ? 1 : 2;   // 1 — заметил этот замах, 2 — проморгал
          const d = U.dist(p.x, p.y, e.x, e.y);
          if (e._seen === 1 && e.windT <= BOT.dodgeAt && d < (e.isBoss ? 520 : 260) && p.stamina >= 25) {
            const s = side(p, p.x - e.x, p.y - e.y); mx = s[0]; my = s[1]; dodge = true; e._seen = 3; break;
          }
        }
        if (!dodge) for (const q of w.projectiles) {
          if (q.owner === 'player' || q.dead) continue;
          const dx = p.x - q.x, dy = p.y - 14 - q.y, d = Math.hypot(dx, dy), v = Math.hypot(q.vx, q.vy) || 1;
          if (d > 70 || (dx * q.vx + dy * q.vy) / (d * v || 1) < 0.75 || d / v > 0.3) continue;
          if (!q._seen) q._seen = rnd() < 0.5 ? 1 : 2;
          if (q._seen !== 1) continue;
          const s = side(p, q.vx, q.vy); mx = s[0]; my = s[1];
          if (p.stamina >= 25) { dodge = true; q._seen = 3; }
          break;
        }
        if (!dodge) for (const z of w.hazards) {
          if (z.owner === 'player' || !z.shape) continue;
          const seen = (z.persist && !(z.t > 0)) || (z.owner === 'env' && z.t > 0);
          if (!seen || !SA.Combat.inShape(z.shape, p.x, p.y, 14)) continue;
          if (z.shape.kind === 'line') { const s = side(p, Math.cos(z.shape.a), Math.sin(z.shape.a)); mx = s[0]; my = s[1]; }
          else { const a = U.angTo(z.shape.x, z.shape.y, p.x, p.y); mx = Math.cos(a); my = Math.sin(a); }
          break;
        }
      }
      const near = tgt && td < 150;
      const inp = { moveX: mx, moveY: my, attack: true, dodge, skill: !!near && p.skillCd <= 0, ult: !!near && p.ult >= 100 && p.ultCd <= 0,
        potion: p.hp < p.maxHp * BOT.potionAt && p.potionCd <= 0 && (P.count(pr, 'potion_s') > 0 || P.count(pr, 'potion_l') > 0), interact: false, interactHeld: false, swap: false, clickX: null, clickY: null };
      w.update(dt, inp);
      w.events.length = 0;
      t += dt;
      // учёт (бой с боссом или мини-боссом — отдельно)
      const inBoss = !!(dg.boss && !dg.boss.dead && !S.finished);
      if (inBoss) S.bossT += dt;
      if (p.hp < prevHp) { S.dmgHp += prevHp - p.hp; if (inBoss) S.dmgBoss += prevHp - p.hp; }
      if (p.armor < prevArmor) S.dmgArmor += prevArmor - p.armor;
      if (p.potionCd > prevPot + 1) S.potions++;
      if (p.ultCd > prevUlt + 1) S.ults++;
      prevHp = p.hp; prevArmor = p.armor; prevPot = p.potionCd; prevUlt = p.ultCd;
      if (dg.finished && !S.finished) { S.finished = true; S.clear = w.runStats.time; }
      if (S.finished) {
        after += dt;
        const left = w.loot.some((l) => !l.weapon && !l.taken && !l._skip) || w.chests.some((c) => !c.opened && !c.stash && !c.secret && !c._skip);
        if ((!left && after > 2.5) || after > BOT.lootTime) break;
      }
    }
  } catch (e) { S.err = e.stack.split('\n').slice(0, 3).join(' | '); }
  const R = w.runStats;
  S.time = R.time; S.kills = R.kills; S.coins = R.coins; S.xp = Math.round(R.xp);
  for (const id in R.items) {
    const k = R.items[id];
    if (id === 'skill_token') S.tokens += k;
    else if (id === 'potion_s' || id === 'potion_l') S.potFound += k;
    else if (D.materials[id] && D.materials[id].floor) S.mats += k;
  }
  S.gear = pr.items.filter((i) => i.temp).length;
  S.lvlUps = P.heroLevel(pr, 'hunter') - lvl0;
  if (!S.finished) S.clear = R.time;
  return S;
}

// ---------- прогон ----------
const avg = (a) => (a.length ? a.reduce((s, v) => s + v, 0) / a.length : 0);
const med = (a) => { const s = a.slice().sort((x, y) => x - y); return s.length ? (s.length % 2 ? s[(s.length - 1) / 2] : (s[s.length / 2 - 1] + s[s.length / 2]) / 2) : 0; };
const f0 = (v) => String(Math.round(v)), f1 = (v) => (Math.round(v * 10) / 10).toFixed(1).replace('.', ',');
const levels = D.levelOrder.filter((l) => !ONLY.length || ONLY.includes(l));
const rows = [], runs = [];
const t0 = Date.now();
for (const lid of levels) {
  const L = D.levels[lid], rs_ = [];
  for (let s = 1; s <= SEEDS; s++) { const r = runLevel(lid, s, true); rs_.push(r); runs.push(r); }
  const g = (k) => rs_.map((r) => r[k]);
  const row = {
    lid, name: L.name, lvl: L.lvl, floor: L.floor, finale: L.finale || 'boss', n: rs_.length, done: rs_.filter((r) => r.finished).length,
    clear: avg(g('clear')), clearMin: Math.min(...g('clear')), clearMax: Math.max(...g('clear')), total: avg(g('time')),
    dmg: avg(rs_.map((r) => r.dmgHp / r.maxHp * 100)), dmgMax: Math.max(...rs_.map((r) => r.dmgHp / r.maxHp * 100)), armor: avg(rs_.map((r) => r.dmgArmor / Math.max(1, r.maxHp) * 100)),
    bossT: avg(g('bossT')), roomT: avg(rs_.map((r) => r.clear - r.bossT)), dmgBoss: avg(rs_.map((r) => r.dmgBoss / r.maxHp * 100)), dmgRoom: avg(rs_.map((r) => (r.dmgHp - r.dmgBoss) / r.maxHp * 100)),
    deathsBoss: avg(g('deathsBoss')),
    deaths: avg(g('deaths')), deathRuns: rs_.filter((r) => r.deaths > 0).length, potions: avg(g('potions')), ults: avg(g('ults')), kills: avg(g('kills')),
    coins: avg(g('coins')), coinsMobs: avg(g('coinsMobs')), xp: avg(g('xp')), xpLvl: avg(g('xp')) / P.xpNeed(L.lvl) * 100, mats: avg(g('mats')), tokens: avg(g('tokens')), gear: avg(g('gear')), potFound: avg(g('potFound')),
    maxHp: rs_[0].maxHp, weapon: rs_[0].weapon, errs: rs_.filter((r) => r.err).map((r) => r.err),
  };
  // источники урона: % здоровья за заход в среднем; не попавшее в damageHero — горение и яд
  const src = {};
  for (const r of rs_) {
    let named = 0;
    for (const k in r.src) { src[k] = (src[k] || 0) + r.src[k] / r.maxHp * 100 / rs_.length; named += r.src[k]; }
    const dot = Math.max(0, r.dmgHp - named);
    if (dot > 0.5) src['горение и яд'] = (src['горение и яд'] || 0) + dot / r.maxHp * 100 / rs_.length;
  }
  row.src = Object.entries(src).sort((a, b) => b[1] - a[1]);
  rows.push(row);
  console.error(lid + ' ' + L.name + ': ' + f0(row.clear) + ' с, урон ' + f0(row.dmg) + '%, гибелей ' + f1(row.deaths) + ', монет ' + f0(row.coins) + (row.done < row.n ? ' — НЕ ПРОЙДЕН ' + (row.n - row.done) + ' из ' + row.n : '') + (row.errs.length ? ' — ОШИБКА ' + row.errs[0] : ''));
}

// Уровень героя, если играть все уровни подряд по одному разу: опыт копится от уровня к уровню (первая победа над
// мини-боссом и боссом даёт 300 вместо 110 базового опыта — прибавка по формуле dungeon.bossDefeated).
{
  let lvl = 1, xp = 0;
  for (const r of rows) {
    r.heroLvl = lvl;
    const L = D.levels[r.lid], boss = D.bosses[L.boss.id] || {};
    const first = r.finale === 'exit' ? 0 : (300 - 110) * (1 + 0.35 * (L.lvl - 1)) * (r.finale === 'boss' && boss.floorBoss ? 2 : 1);
    xp += r.xp + first;
    while (lvl < 35 && xp >= P.xpNeed(lvl)) { xp -= P.xpNeed(lvl); lvl++; }
  }
}

// ---------- выбросы ----------
// Значение уровня сравнивается с медианой до четырёх соседей в списке list (по два с каждой стороны).
// Комнаты — со всеми соседними уровнями; бой с боссом — только с соседними боссами того же вида (мини-босс / босс этажа),
// иначе каждый уровень с боссом выглядел бы выбросом просто потому, что на нём есть босс.
function outliers(key, k, minAbs, list) {
  const out = {};
  list = list || rows;
  list.forEach((r, i) => {
    const nb = list.filter((_, j) => j !== i && Math.abs(j - i) <= 2).map((x) => x[key]);
    if (nb.length < 2) return;
    const m = med(nb);
    if (r[key] > m * k && r[key] - m > minAbs) out[r.lid] = { v: r[key], base: m, k: m > 0 ? r[key] / m : Infinity };
  });
  return out;
}
const minis = rows.filter((r) => r.finale === 'mini'), bossesL = rows.filter((r) => r.finale === 'boss');
const oRoomT = outliers('roomT', 1.45, 40), oRoomD = outliers('dmgRoom', 1.6, 25);
const oBossT = Object.assign(outliers('bossT', 1.45, 30, minis), outliers('bossT', 1.45, 30, bossesL));
const oBossD = Object.assign(outliers('dmgBoss', 1.6, 40, minis), outliers('dmgBoss', 1.6, 40, bossesL));
const full0 = levels.length === D.levelOrder.length;   // прогон всех уровней по порядку
const mark = (o, lid) => (o[lid] ? ' ⚠' : '');

// ---------- экономика ----------
const fl = [1, 2, 3, 4, 5];
const byFloor = (f) => rows.filter((r) => r.floor === f);
const income = {}, runTime = {}, xpRun = {}, matsRun = {};
for (const f of fl) { const b = byFloor(f); income[f] = b.reduce((s, r) => s + r.coins, 0); runTime[f] = b.reduce((s, r) => s + r.total, 0); xpRun[f] = b.reduce((s, r) => s + r.xp, 0); matsRun[f] = b.reduce((s, r) => s + r.mats, 0); }
const full = fl.every((f) => byFloor(f).length === 5);
// разовая прибавка первой победы (по формулам dungeon.bossDefeated): мини-босс x.3 и босс этажа x.5
const firstBonus = (f) => D.levelOrder.filter((l) => D.levels[l].floor === f).reduce((s, l) => {
  const L = D.levels[l], fin = L.finale || 'boss';
  if (fin === 'exit') return s;
  const boss = D.bosses[L.boss.id] || {};
  return s + Math.round((60 - 25) * (1 + 0.3 * (L.lvl - 1)) * (fin === 'mini' ? 0.6 : 1) * (fin === 'boss' && boss.floorBoss ? 2 : 1));
}, 0);
const pAll = P.fresh(); pAll.settings.devMoney = false; for (const l of D.levelOrder) pAll.cleared[l] = { count: 1, best: 1 };
const buys = [];   // {group, name, price, floor, runs}
const add = (group, name, price, floor, note) => buys.push({ group, name, price, floor, runs: income[floor] ? price / income[floor] : NaN, note: note || '' });
for (const f of fl) {
  const W = P.shopList(pAll).filter((s) => D.weapons[s.id] && D.weapons[s.id].floor === f).sort((a, b) => a.price - b.price);
  const A = P.shopList(pAll).filter((s) => D.armor[s.id] && D.armor[s.id].floor === f).sort((a, b) => a.price - b.price);
  if (W.length) { add('Оружие в лавке', 'этаж ' + f + ': самое дешёвое — ' + D.weapons[W[0].id].name, W[0].price, f); add('Оружие в лавке', 'этаж ' + f + ': самое дорогое — ' + D.weapons[W[W.length - 1].id].name, W[W.length - 1].price, f, 'в лавке ' + W.length + ' шт., медиана ' + med(W.map((x) => x.price))); }
  if (A.length) { add('Броня и шлемы в лавке', 'этаж ' + f + ': самое дешёвое — ' + D.armor[A[0].id].name, A[0].price, f); add('Броня и шлемы в лавке', 'этаж ' + f + ': самое дорогое — ' + D.armor[A[A.length - 1].id].name, A[A.length - 1].price, f, 'в лавке ' + A.length + ' шт., медиана ' + med(A.map((x) => x.price))); }
  const rc = D.recipes.filter((r) => r.floor === f).map((r) => r.coins);
  if (rc.length) add('Кузнец: создание', 'этаж ' + f + ': рецепты ' + Math.min(...rc) + '–' + Math.max(...rc) + ' монет + материалы', Math.max(...rc), f, rc.length + ' рецептов');
  const wid = typicalWeapon(f);
  let sum = 0, steps = [], mats = 0;
  for (let plus = 0; plus < D.upgrade.max; plus++) { const c = P.upgradeCost({ id: wid, plus }); sum += c.coins; mats += c.n; steps.push(c.coins); }
  add('Улучшение оружия', 'этаж ' + f + ': +1 (первый шаг)', steps[0], f);
  add('Улучшение оружия', 'этаж ' + f + ': от +0 до +' + D.upgrade.max + ' целиком', sum, f, 'шаги ' + steps.join(' / ') + ' монет и ' + mats + ' материалов этажа (за забег падает ≈ ' + f0(matsRun[f]) + ')');
  add('Прокачка навыка', 'этаж ' + f + ': ранги II–IV целиком', [1, 2, 3].reduce((s, r) => s + Math.round(100 * r * Math.pow(1.8, f - 1)), 0), f, 'и 6 жетонов навыка');
}
for (const id of D.heroOrder) { const h = D.heroes[id]; if (h.art && h.price && h.currency === 'coins') add('Герои', h.name, h.price, 1); }
for (const id in D.sys.mounts) { const m = D.sys.mounts[id]; if (m.currency === 'coins') add('Маунты', m.name, m.price, m.floor || 1); }
for (const id in D.sys.pets) { const m = D.sys.pets[id]; if (m.source === 'shop' && m.currency === 'coins') add('Питомцы', m.name, m.price, 1); }
{ const PL = D.sys.petLevel; let s = 0; for (let l = 1; l < PL.max; l++) s += PL.coins * l; add('Питомцы', 'прокачка питомца до ' + PL.max + ' ур. целиком', s, 2, 'и ' + (PL.feed * (PL.max * (PL.max - 1) / 2)) + ' корма'); }
P.PLOT_PRICE.forEach((pr, i) => { if (pr) add('Грядки сада', 'грядка ' + (i + 1), pr, 1); });
for (const id in D.sys.skins) { const s = D.sys.skins[id]; if (s.currency === 'coins') add('Скины', s.name, s.price, 1); }
add('Мелочи', 'сброс талантов', P.TALENT_RESET, 1);
add('Мелочи', 'попытка в автомате удачи', SA.Stations.LUCK_PRICE, 1);
add('Мелочи', 'малое зелье', D.consumables.potion_s.price, 1);
add('Мелочи', 'большое зелье', D.consumables.potion_l.price, 1);
const BIG = 4, CHEAP = 0.25, bigBuys = buys.filter((b) => b.runs > BIG), cheapBuys = buys.filter((b) => b.runs < CHEAP && b.price >= 100);

// серебряный сундук: содержимое по этажам прогресса (20 000 открытий), ценность — цена вещи в лавке (монеты)
function chestStats(f, N) {
  const p = P.fresh(); p.settings.devMoney = false;
  for (const l of D.levelOrder) { if (D.levels[l].floor >= f) break; p.cleared[l] = { count: 1, best: 1 }; }
  reseed(9000 + f);
  const c = { common: 0, uncommon: 0, rare: 0, epic: 0 }; let val = 0, matVal = 0;
  for (let i = 0; i < N; i++) {
    p.coins = 1e9; p.items = p.items.slice(0, 2); p.stacks = {};
    const r = P.openChest(p, 'silver', rnd);
    if (r.err) throw new Error(r.err);
    c[r.rarity]++; if (r.kind === 'gear') val += P.coinPrice(r.id); else if (!P.isUnique(r.kind)) matVal += r.n * P.sellPrice(r.id);
  }
  return { f, N, share: c, val: val / N, matVal: matVal / N, price: P.chestPrice(p, 'silver') };
}
const chest = fl.map((f) => chestStats(f, 20000));
const chestAll = P.chestIds().map((id) => ({ id, name: D.sys.chests[id].name, price: fl.map((f) => { const p = P.fresh(); p.settings.devMoney = false; for (const l of D.levelOrder) { if (D.levels[l].floor >= f) break; p.cleared[l] = { count: 1, best: 1 }; } return P.chestPrice(p, id); }) }));
const packs = D.sys.zcoinPacks.map((k) => { const usd = +String(k.price).replace(/[^0-9.]/g, ''), zc = k.zc + k.bonus; return { sku: k.sku, usd, zc, per100: usd / zc * 100 }; });
const zGoods = [];
for (const id of D.heroOrder) { const h = D.heroes[id]; if (h.art && h.currency === 'zcoin') zGoods.push(['Герой: ' + h.name, h.price]); }
for (const id in D.sys.mounts) { const m = D.sys.mounts[id]; if (m.currency === 'zcoin') zGoods.push(['Маунт: ' + m.name, m.price]); }
for (const id in D.sys.pets) { const m = D.sys.pets[id]; if (m.currency === 'zcoin') zGoods.push(['Питомец: ' + m.name, m.price]); }
for (const id in D.sys.skins) { const s = D.sys.skins[id]; if (s.currency === 'zcoin') zGoods.push(['Скин: ' + s.name, s.price]); }
for (const id of P.zsetIds()) zGoods.push([D.sys.zsets[id].name, P.zsetPrice(P.fresh(), id)]);
const freeZ = D.sys.achievements.reduce((s, a) => s + (a.zcoin || 0), 0), freeC = D.sys.achievements.reduce((s, a) => s + (a.coins || 0), 0);
// самый дешёвый способ набрать нужное число zCoin наборами
function cheapest(zc) {
  let best = null;
  const rec = (i, left, usd, list) => {
    if (left <= 0) { if (!best || usd < best.usd - 1e-9) best = { usd, list: list.slice() }; return; }
    if (i >= packs.length || (best && usd >= best.usd)) return;
    for (let n = Math.ceil(left / packs[i].zc); n >= 0; n--) { for (let k = 0; k < n; k++) list.push(packs[i].sku); rec(i + 1, left - n * packs[i].zc, usd + n * packs[i].usd, list); list.length -= n; }
  };
  rec(0, zc, 0, []);
  return best;
}

// ---------- вывод ----------
const out = [];
const line = (s) => out.push(s === undefined ? '' : s);
const table = (head, body) => { line('| ' + head.join(' | ') + ' |'); line('|' + head.map(() => '---').join('|') + '|'); for (const r of body) line('| ' + r.join(' | ') + ' |'); line(); };
line('## Уровни: бот со смертным героем');
line();
if (PATCH || WEAPON) { line('**Проверка правки:** ' + (PATCH ? 'данные с наложенным `' + path.basename(PATCH) + '`' : '') + (PATCH && WEAPON ? ', ' : '') + (WEAPON ? 'оружие `' + WEAPON + '` на всех уровнях' : '') + ' (data/** не менялись).'); line(); }
line('Зёрен на уровень: ' + SEEDS + '. Герой — Охотник рекомендуемого уровня, оружие этажа из лавки +' + BOT.plus + ', доспех и шлем этажа, все очки талантов, ' + BOT.potions + ' малых зелья на уровень, одно благословение на x.1–x.3 и два на x.4–x.5. Каждый уровень начинается с полным здоровьем (в настоящем забеге здоровье переходит с уровня на уровень). Уровень уже пройден раньше (повторный заход). Бот замечает ' + Math.round(BOT.react * 100) + '% замахов и уходит от них кувырком, пьёт зелье ниже ' + Math.round(BOT.potionAt * 100) + '% здоровья; погибнув, встаёт с полным здоровьем — гибель засчитана, уровень идёт дальше.');
line();
const boss_ = (r, v, o) => (r.finale === 'exit' ? '—' : v + mark(o, r.lid));
table(['Уровень', 'Ур.', 'Финал', 'Зачистка, с', 'мин–макс', 'комнаты, с', 'босс, с', 'Урон, % HP', 'в комнатах', 'от босса', 'В броню, % HP', 'Гибели за заход', 'Зелья', 'Ульты', 'Монеты', 'Опыт', 'Опыт, % уровня', 'Материалы', 'Жетоны', 'Ур. героя при игре подряд'],
  rows.map((r) => [r.lid + ' ' + r.name + (r.done < r.n ? ' ✖' : ''), r.lvl, { exit: 'портал', mini: 'мини-босс', boss: 'босс' }[r.finale], f0(r.clear), f0(r.clearMin) + '–' + f0(r.clearMax), f0(r.roomT) + mark(oRoomT, r.lid), boss_(r, f0(r.bossT), oBossT),
    f0(r.dmg), f0(r.dmgRoom) + mark(oRoomD, r.lid), boss_(r, f0(r.dmgBoss), oBossD), f0(r.armor), f1(r.deaths) + (r.deathRuns ? ' (' + r.deathRuns + ' из ' + r.n + ')' : ''), f1(r.potions), f1(r.ults), f0(r.coins), f0(r.xp), f0(r.xpLvl), f1(r.mats), f1(r.tokens), full0 ? r.heroLvl + (r.heroLvl >= r.lvl + 3 ? ' ⚠' : '') : '—']));
line('⚠ — выброс: комнаты уровня сравниваются с комнатами двух соседних уровней с каждой стороны, бой с боссом — с соседними боссами того же вида (время — в 1,45 раза выше медианы и на 40 с / 30 с, урон — в 1,6 раза и на 25 / 40 п. п.). ✖ — бот не прошёл уровень за ' + BOT.limit + ' с хотя бы в одном заходе. Урон — потеря здоровья (броня поглощает удар первой и в «Урон» не входит).');
line('«Опыт, % уровня» — сколько уровней героя даёт один заход (100% — ровно один уровень при рекомендуемом уровне). «Ур. героя при игре подряд» — каким герой приходит на уровень, если прошёл все предыдущие по одному разу (⚠ — на 3 уровня и больше выше рекомендуемого).');
line();
const outl = [];
const say = (r, o, what, unit, who) => { if (o[r.lid]) outl.push('- **' + r.lid + ' ' + r.name + '** — ' + what + ' ' + f0(o[r.lid].v) + unit + ' против ' + f0(o[r.lid].base) + unit + ' ' + who + ' (×' + f1(o[r.lid].k) + ').'); };
for (const r of rows) {
  say(r, oRoomT, 'время в комнатах', ' с', 'у соседних уровней');
  say(r, oRoomD, 'урон в комнатах', '% здоровья', 'у соседних уровней');
  say(r, oBossT, 'бой с ' + (r.finale === 'mini' ? 'мини-боссом' : 'боссом'), ' с', 'у соседних ' + (r.finale === 'mini' ? 'мини-боссов' : 'боссов'));
  say(r, oBossD, 'урон от ' + (r.finale === 'mini' ? 'мини-босса' : 'босса'), '% здоровья', 'у соседних ' + (r.finale === 'mini' ? 'мини-боссов' : 'боссов'));
  if (r.deaths >= 1) outl.push('- **' + r.lid + ' ' + r.name + '** — в среднем ' + f1(r.deaths) + ' гибели за заход (гибель в ' + r.deathRuns + ' из ' + r.n + ' заходов' + (r.deathsBoss ? ', из них в бою с боссом — ' + f1(r.deathsBoss) : '') + ').');
  if (r.done < r.n) outl.push('- **' + r.lid + ' ' + r.name + '** — не пройден ботом в ' + (r.n - r.done) + ' из ' + r.n + ' заходов.');
  for (const e of r.errs) outl.push('- **' + r.lid + '** — ошибка в ядре: `' + e + '`');
}
line('### Выбросы по уровням');
line();
line(outl.length ? outl.join('\n') : 'Нет.');
line();
line('### Откуда урон (% здоровья за заход, три главных источника)');
line();
table(['Уровень', 'Урон, % HP', '1', '2', '3'], rows.map((r) => [r.lid + ' ' + r.name, f0(r.dmg)].concat([0, 1, 2].map((i) => (r.src[i] ? r.src[i][0] + ' — ' + f0(r.src[i][1]) : '')))));
line('### По этажам (забег — пять уровней этажа подряд)');
line();
table(['Этаж', 'Время забега, мин', 'Монеты за забег', 'из них с врагов', 'Монеты в минуту', 'Рост к прошлому этажу', 'Разовая прибавка первых побед, монеты', 'Опыт за забег', 'Материалы', 'Урон за забег, % HP', 'Гибели', 'Зелья'],
  fl.filter((f) => byFloor(f).length).map((f) => { const b = byFloor(f), mob = b.reduce((s, r) => s + r.coinsMobs, 0); return [f + (b.length < 5 ? ' (уровней ' + b.length + ')' : ''), f1(runTime[f] / 60), f0(income[f]), f0(mob / Math.max(1, income[f]) * 100) + '%', f1(income[f] / (runTime[f] / 60)), income[f - 1] ? '×' + f1(income[f] / income[f - 1]) : '—', f0(firstBonus(f)), f0(xpRun[f]), f1(matsRun[f]), f0(b.reduce((s, r) => s + r.dmg, 0)), f1(b.reduce((s, r) => s + r.deaths, 0)), f1(b.reduce((s, r) => s + r.potions, 0))]; }));
if (full) {
  line('## Экономика: доход монет против цен');
  line();
  line('«Забегов» — цена, делённая на доход монет за повторный забег опорного этажа (без продажи добычи, заданий и достижений). ⚠ — больше ' + BIG + ' забегов на одну покупку; ⬇ — меньше ' + CHEAP + ' забега (покупка за сотню монет и дороже почти ничего не стоит).');
  line();
  let grp = null; const body = [];
  const fr = (v) => (v < 0.1 ? (Math.round(v * 100) / 100).toFixed(2).replace('.', ',') : f1(v));
  for (const b of buys) { body.push([b.group === grp ? '' : '**' + b.group + '**', b.name, b.price, b.floor, fr(b.runs) + (b.runs > BIG ? ' ⚠' : b.runs < CHEAP && b.price >= 100 ? ' ⬇' : ''), b.note]); grp = b.group; }
  table(['Раздел', 'Покупка', 'Цена, монеты', 'Опорный этаж', 'Забегов', 'Примечание'], body);
  line('### Дорогие покупки (больше ' + BIG + ' забегов)');
  line();
  line(bigBuys.length ? bigBuys.sort((a, b) => b.runs - a.runs).map((b) => '- ' + b.group + ' — ' + b.name + ': ' + b.price + ' монет = ' + f1(b.runs) + ' забега этажа ' + b.floor + ' (≈ ' + f0(b.runs * runTime[b.floor] / 60) + ' мин игры).').join('\n') : 'Нет.');
  line();
  line('### Слишком дешёвые покупки (меньше ' + CHEAP + ' забега, цена от 100 монет)');
  line();
  line(cheapBuys.length ? 'Всего ' + cheapBuys.length + ' из ' + buys.filter((b) => b.price >= 100).length + '. Дороже всех относительно дохода — ' + cheapBuys.slice().sort((a, b) => b.runs - a.runs).slice(0, 3).map((b) => b.name + ' (' + fr(b.runs) + ')').join(', ') + '; дешевле всех — ' + cheapBuys.slice().sort((a, b) => a.runs - b.runs).slice(0, 3).map((b) => b.name + ' (' + fr(b.runs) + ')').join(', ') + '.' : 'Нет.');
  line();
  line('Герои, питомцы, грядки и скины не привязаны к этажу — сколько забегов нужно при доходе каждого этажа:');
  line();
  table(['Покупка', 'Цена, монеты'].concat(fl.map((f) => 'этаж ' + f)), buys.filter((b) => ['Герои', 'Питомцы', 'Грядки сада', 'Скины'].includes(b.group)).map((b) => [b.name, b.price].concat(fl.map((f) => fr(b.price / income[f])))));
  line('Разовые награды достижений: ' + freeC + ' монет и ' + freeZ + ' zCoin за все ' + D.sys.achievements.length + '.');
  line();
  line('## Сундуки за монеты');
  line();
  line('Цена в монетах по открытому этажу и сколько это забегов этажа. Случайные сундуки за zCoin не продаются.');
  line();
  table(['Сундук'].concat(fl.map((f) => 'этаж ' + f)), chestAll.map((c) => [c.name].concat(c.price.map((v, i) => v + ' (' + f1(v / income[fl[i]]) + ' заб.)'))));
  line('Содержимое серебряного сундука:');
  line();
  table(['Открыт этаж', 'Обычное', 'Необычное', 'Редкое', 'Высшее', 'Цена', 'Ценность вещей, монеты', 'Минут игры на сундук'],
    chest.map((c) => [c.f, f1(c.share.common / c.N * 100) + '%', f1(c.share.uncommon / c.N * 100) + '%', f1(c.share.rare / c.N * 100) + '%', f1(c.share.epic / c.N * 100) + '%', c.price, f0(c.val) + ' (+' + f0(c.matVal) + ' прочее)', f0(c.price / income[c.f] * runTime[c.f] / 60)]));
  line('## zCoin: наборы и товары');
  line();
  table(['Набор', 'Цена', 'zCoin (с бонусом)', '$ за 100 zC'], packs.map((k) => [k.sku, '$' + k.usd.toFixed(2), k.zc, '$' + k.per100.toFixed(2)]));
  table(['Товар за zCoin', 'Цена, zC', 'Самый дешёвый способ купить', '$', 'Останется zC'], zGoods.map(([name, zc]) => {
    const b = cheapest(zc), got = b.list.reduce((s, sku) => s + packs.find((k) => k.sku === sku).zc, 0), cnt = {};
    for (const sku of b.list) cnt[sku] = (cnt[sku] || 0) + 1;
    return [name, zc, Object.keys(cnt).map((sku) => (cnt[sku] > 1 ? cnt[sku] + ' × ' : '') + sku).join(' + '), '$' + b.usd.toFixed(2), got - zc];
  }));
  line('Бесплатные zCoin: достижения — ' + freeZ + ' zC разом за всю игру; испытание дня — 5 zC в день; испытание недели — 3 zC и по 1 zC за каждые 10% прибавки; «Только боссы» — 10 zC за прохождение.');
  line();
}
line('_Время расчёта: ' + Math.round((Date.now() - t0) / 1000) + ' с. Команда: `node tools/balance_report.js --seeds ' + SEEDS + '`._');
const text = out.join('\n') + '\n';
if (OUT) { fs.writeFileSync(path.resolve(OUT), text); console.error('Отчёт: ' + path.resolve(OUT)); } else process.stdout.write(text);
if (JSON_OUT) fs.writeFileSync(path.resolve(JSON_OUT), JSON.stringify({ seeds: SEEDS, bot: BOT, rows, runs, income, runTime, buys, chest, chestAll, packs }, null, 1));
const broken = runs.filter((r) => r.err).length;
process.exit(broken ? 1 : 0);
