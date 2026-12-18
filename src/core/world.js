// Мир одной сцены (хаб или уровень данжа): пати героев, враги, снаряды, зоны, лут, сундуки, порталы.
// Никакого DOM: рендер и UI читают состояние и очередь событий world.events.
// heroes[0] — игрок (ввод с клавиатуры/джойстика), остальные — союзники пати (ввод от SA.Companion;
// в сетевой версии тот же объект ввода будет приходить с сервера).
SA.World = (function () {
  const U = SA.U, C = SA.Combat;
  // Радиус «ног» меньше клетки маски (4 px карты × 2.5 = 10 px мира): герой может стоять
  // на любой клетке пола — проходимость определяется только разметкой, а не шириной прохода.
  const PLAYER_R = 9;
  const STAMINA_MAX = 100, STAMINA_REGEN = 22, DODGE_COST = 25, DODGE_TIME = 0.45, DODGE_SPEED = 300;
  // Флик вместо кувырка: мгновенный перенос на FLICK_DIST px (3 клетки по 32 px — короткий, чтобы не перелетать комнату).
  // FLICK_SHOW — сколько длится вспышка и след (герой в это время не управляется), FLICK_IFRAME — неуязвимость.
  const FLICK_DIST = 96, FLICK_SHOW = 0.12, FLICK_IFRAME = 0.2;
  const POTION_CD = 15, ULT_MAX = 100, REVIVE_TIME = 4;
  // Броня (серая шкала): поглощает урон раньше здоровья; восстанавливается, если ARMOR_DELAY с не получать ударов.
  const ARMOR_DELAY = 3, ARMOR_REGEN = 0.25;   // доля максимума в секунду

  function World(opts) {
    this.D = opts.data;
    this.profile = opts.profile;
    this.nav = opts.nav;
    this.kind = opts.kind;             // 'hub' | 'dungeon'
    this.level = opts.level || null;   // описание уровня
    this.rng = new U.RNG(opts.seed || (Date.now() & 0xffffff));
    this.time = 0;
    this.events = [];
    this.enemies = []; this.projectiles = []; this.hazards = []; this.loot = []; this.chests = [];
    this.portals = []; this.npcs = []; this.decoys = []; this.timers = []; this.props = []; this.turrets = []; this.mounts = [];
    this.breakables = []; this.bkGrid = new Map(); this.decals = []; this.hitStop = 0; this.traps = []; this.bombs = [];
    this.mod = opts.mod || { hp: 1, dmg: 1, reward: 1 };   // множители ступени сложности и режима
    this.bless = {}; this.blessCount = {}; this.elBonus = {}; this.staminaK = 1;
    // погода: множители скорости, ветер, обзор, ульта, урон врагов (SA.Modes.setWeather)
    this.wx = { speed: 1, enemySpeed: 1, vision: 0, ult: 1, enemyDmg: 1, wind: 0, windA: 0, windX: 0, windY: 0 };
    this.interactTarget = null;
    this.paused = false;
    this.runStats = { kills: 0, coins: 0, xp: 0, items: {}, time: 0 };
    const sp = opts.spawn || this.nav.start;
    this.player = this.makeHero(this.profile.activeHero, sp[0], sp[1], false);
    this.heroes = [this.player];
    this.nav.computeReach(this.player.x, this.player.y, PLAYER_R);
    for (const id of (opts.party || [])) {
      const pt = this.nav.randomSpawn(this.rng, sp[0], sp[1], 60, PLAYER_R, null, 0) || sp;
      this.heroes.push(this.makeHero(id, pt[0], pt[1], true));
    }
    // в кооперативе питомцев нет (мир у хозяина и гостей строится одинаково из seed)
    this.pet = !opts.coop && this.profile.activePet && this.profile.pets[this.profile.activePet] ? SA.Pets.make(this, this.profile.activePet) : null;
    this.flowSmall = new SA.NavGrid.FlowField(this.nav, 8);
    this.flowBig = new SA.NavGrid.FlowField(this.nav, 15);
    this.flowTimer = 0;
  }
  const P = World.prototype;

  P.emit = function (type, data) { this.events.push(Object.assign({ type }, data || {})); };
  P.after = function (delay, fn, tag) { this.timers.push({ t: delay, fn, tag }); };
  P.cancelTimers = function (tag) { this.timers = this.timers.filter((t) => t.tag !== tag); };
  P.partySize = function () { return this.heroes.length; };
  P.aliveHeroes = function () { return this.heroes.filter((h) => !h.down); };

  // Ближайший живой герой (или приманка лиса) — цель для врагов.
  P.targetFor = function (e) {
    if (e.tauntT > 0 && this.pet) return this.pet;
    if (this.decoys.length) return this.decoys[0];
    let best = null, bd = Infinity;
    for (const h of this.heroes) {
      if (h.down) continue;
      const d = U.dist2(e.x, e.y, h.x, h.y) * (h === this.player ? 0.85 : 1);
      if (d < bd) { bd = d; best = h; }
    }
    return best || this.player;
  };

  // ---------------- герои ----------------
  P.makeHero = function (heroId, x, y, companion, lvl) {
    const pr = this.profile, P_ = SA.Profile;
    const hero = this.D.heroes[heroId];
    const st = P_.heroStats(pr, heroId, companion, lvl);
    const h = {
      kind: 'player', id: heroId, companion, hero, sprite: (companion ? null : P_.heroSkinSprite(pr, heroId)) || hero.sprite, x, y, r: PLAYER_R, h: 52, reachOnly: true, steer: true,
      face: Math.PI / 2, dir: 'down', moving: false, walkT: 0,
      hp: st.maxHp, maxHp: st.maxHp, def: st.def, dmgMul: st.dmgMul, speed: st.speed, armor: st.armor, maxArmor: st.armor, armorT: 0,
      stamina: STAMINA_MAX, iframe: 0, dash: null,
      atkTimer: 0, combo: 0, comboReset: 0, target: null, lockTarget: null,
      swing: 0, swingDur: 0.24, swingA: 0, swingDir: 1, shot: 0, rush: 0,
      skillId: companion ? hero.special : P_.activeSkillId(pr), skillCd: 0, ult: companion ? 40 : 0, ultId: P_.ultOf(pr, heroId), ultCd: 0, ultGate: -9, potionCd: 0,
      setCd: [0, 0], swapT: 0, chargeT: 0, castT: 0, castKind: null, shieldHp: 0, shieldT: 0, eludeGate: 0, wardGate: 0, chainGate: 0, leech: 0, critBonus: 0,
      baseDmg: st.dmgMul, baseSpeed: st.speed, skin: companion ? null : P_.heroSkinFilter(pr, heroId), elBonus: this.elBonus,
      potions: companion ? 2 : 0, buffTime: 0, buffMult: 1, decoyBuff: 0, guardTime: 0, guardMult: 1, hurt: 0,
      down: false, reviveT: 0, status: {},
    };
    h.weapon = companion ? P_.companionWeapon(heroId, this.level ? this.level.floor : P_.maxFloorUnlocked(pr)) : P_.weaponStats(pr);
    if (!companion) h.gearVis = gearVisual(pr);
    h.tal = P_.talentFx(pr, heroId);   // таланты: крит, серия, слабость, броня, зелья, кувырок, навык, ульта
    return h;
  };
  // Наёмник на забег: союзник-герой под ИИ с уровнем данжа; идёт до конца забега (game.runCarry), опыт не копит.
  P.addMerc = function (heroId, lvl, hpFrac) {
    if (this.heroes.length >= 5 || this.heroes.some((h) => h.id === heroId)) return false;
    const p = this.player, pt = this.nav.randomSpawn(this.rng, p.x, p.y, 60, PLAYER_R, null, 0) || [p.x, p.y];
    const h = this.makeHero(heroId, pt[0], pt[1], true, lvl);
    h.merc = true; h.mercLvl = lvl;
    if (hpFrac) h.hp = Math.max(1, Math.round(h.maxHp * hpFrac));
    this.heroes.push(h);
    this.emit('fx', { kind: 'sparkle', x: h.x, y: h.y - 30, color: '#ffd23f' });
    return true;
  };
  P.refreshPlayerStats = function () {
    for (const h of this.heroes) this.refreshHeroStats(h);
  };
  P.refreshHeroStats = function (h) {
    // герой гостя кооператива — со своими статами, талантами и ультой (прислал гость)
    const st = h.netStats || SA.Profile.heroStats(this.profile, h.id, h.companion, h.mercLvl), ratio = h.hp / h.maxHp;
    const cap = this.hpCap && !h.companion ? this.hpCap : 1;   // «Хрупкость» испытания недели
    h.maxHp = Math.round(st.maxHp * cap); h.hp = h.down ? 0 : Math.max(1, Math.round(h.maxHp * ratio));
    h.def = st.def; h.baseDmg = st.dmgMul; h.baseSpeed = st.speed;
    h.maxArmor = st.armor; h.armor = Math.min(h.armor === undefined ? st.armor : h.armor, st.armor);
    h.tal = h.netTal || SA.Profile.talentFx(this.profile, h.id);
    h.ultId = h.netUlt || SA.Profile.ultOf(this.profile, h.id);
    if (!h.companion) {
      h.weapon = SA.Profile.weaponStats(this.profile);
      h.skillId = SA.Profile.activeSkillId(this.profile);
      h.skin = SA.Profile.heroSkinFilter(this.profile, h.id);
      h.sprite = SA.Profile.heroSkinSprite(this.profile, h.id) || h.hero.sprite;
      h.gearVis = gearVisual(this.profile);
    }
    this.applyBlessTo(h);
  };
  // Благословения Бездны — на всю пати.
  P.applyBlessTo = function (h) {
    const b = this.bless;
    h.dmgMul = h.baseDmg * (1 + (b.dmg || 0));
    h.speed = h.baseSpeed * (1 + (b.speed || 0));
    h.leech = b.leech || 0; h.critBonus = (b.crit || 0) + ((h.tal && h.tal.crit) || 0);
  };
  P.applyBless = function () { for (const h of this.heroes) this.applyBlessTo(h); };

  // Что надето — для отрисовки на герое. Доспех и шлем больше не рисуются (поверх кадров героя смотрелись пририсованными):
  // защита видна только числом DEF и пластинами брони в блоке состояния. Код отрисовки в anim.js (makeDress) оставлен.
  function gearVisual() { return null; }
  const dirFromAngle = (a) => {
    const c = Math.cos(a), s = Math.sin(a);
    return Math.abs(c) > Math.abs(s) * 1.05 ? (c > 0 ? 'right' : 'left') : (s > 0 ? 'down' : 'up');
  };

  const SHOCKED = { moveX: 0, moveY: 0 };
  P.updateHero = function (h, dt, inp) {
    if (h.down) { this.updateDowned(h, dt); return; }
    if (h.status.shock > 0) inp = SHOCKED;   // шок от молнии: миг без движения и атак
    h.iframe = Math.max(0, h.iframe - dt);
    h.hurt = Math.max(0, h.hurt - dt);
    if (h.armorT > 0) h.armorT -= dt;
    else if (h.armor < h.maxArmor) h.armor = Math.min(h.maxArmor, h.armor + h.maxArmor * ARMOR_REGEN * dt);
    h.skillCd = Math.max(0, h.skillCd - dt);
    h.setCd[0] = Math.max(0, h.setCd[0] - dt); h.setCd[1] = Math.max(0, h.setCd[1] - dt);
    h.ultCd = Math.max(0, h.ultCd - dt);
    h.castT = Math.max(0, h.castT - dt);
    if (h.shieldT > 0 && (h.shieldT -= dt) <= 0) h.shieldHp = 0;
    if (h.swapT > 0 && (h.swapT -= dt) <= 0) this.finishSwap(h);
    h.potionCd = Math.max(0, h.potionCd - dt);
    h.buffTime = Math.max(0, h.buffTime - dt);
    h.guardTime = Math.max(0, h.guardTime - dt);
    h.rush = Math.max(0, h.rush - dt);
    if (h.hasteT > 0) h.hasteT -= dt;
    h.swing = Math.max(0, h.swing - dt);
    h.shot = Math.max(0, h.shot - dt);
    if (h.atk && (h.atk.t += dt) > h.atk.dur) h.atk = null;
    h.atkTimer -= dt * (h.rush > 0 ? 1.8 : 1);
    h.comboReset -= dt; if (h.comboReset <= 0) h.combo = 0;
    if (!h.dash) h.stamina = Math.min(STAMINA_MAX, h.stamina + STAMINA_REGEN * this.staminaK * dt);
    const slow = h.status.slow > 0 ? 0.45 : 1;
    if (h.status.slow > 0) h.status.slow -= dt;
    // горение и яд — урон по тикам (не добивают ниже 1 HP); проклятие — в damageHero
    const st = h.status;
    for (const k of ['burn', 'poison', 'curse', 'shock', 'shockImm']) if (st[k] > 0) st[k] -= dt;
    if ((st.burn > 0 || st.poison > 0) && (h.dotT = (h.dotT || 0) + dt) >= 0.5) {
      h.dotT = 0;
      const v = Math.max(1, Math.round(h.maxHp * ((st.burn > 0 ? 0.012 : 0) + (st.poison > 0 ? 0.008 : 0))));
      if (h.hp > v + 1) { h.hp -= v; if (!h.companion) this.emit('dmg', { x: h.x, y: h.y - h.h, v, color: st.burn > 0 ? '#ff9a4a' : '#9be22d', small: true }); }
    }
    // ульта копится сама: в бою быстрее, между комнатами медленнее (systems.json ult)
    if (this.kind === 'dungeon') { const UL = this.D.sys.ult; h.ult = Math.min(ULT_MAX, h.ult + dt * (this.inCombat() ? UL.passive : UL.passiveIdle) * this.wx.ult); }

    // рывок (кувырок-уклонение или навык)
    if (h.dash) {
      const d = h.dash;
      d.t -= dt; d.age = (d.age || 0) + dt;
      this.nav.move(h, d.vx * dt, d.vy * dt);
      if (d.onTick) d.onTick(dt);
      if (d.t <= 0) { const end = d.onEnd; h.dash = null; if (end) end(); }
      h.moving = true; h.walkT += dt * 2;
      return;
    }

    let mx = inp.moveX, my = inp.moveY;
    const ml = Math.hypot(mx, my);
    if (ml > 1) { mx /= ml; my /= ml; }
    h.moving = ml > 0.12;
    let dvx = 0, dvy = 0;
    if (h.moving) {
      // ветер: по ветру быстрее, против — медленнее
      const wind = this.wx.wind ? 1 + (mx / Math.max(1, ml) * Math.cos(this.wx.windA) + my / Math.max(1, ml) * Math.sin(this.wx.windA)) * this.wx.wind / 550 : 1;
      const haste = h.hasteT > 0 ? h.hasteK : 1;
      const sp = h.speed * slow * haste * this.wx.speed * wind * (h.swing > 0 || h.shot > 0 || h.chargeT > 0 ? 0.8 : 1) * (h.carry ? 0.65 : 1) * (h.mount ? h.mount.def.speed : 1);
      dvx = mx * sp; dvy = my * sp;
      h.walkT += dt * Math.min(1, ml) * Math.sqrt(h.speed / 120);   // каденс шага растёт медленнее скорости
      if (h.swing <= 0 && h.shot <= 0) h.face = Math.atan2(my, mx);
    }
    // лёд: скорость меняется плавно — герой разгоняется, скользит и катится после отпускания
    if (SA.Env && !(h.mount && h.mount.def.hover) && SA.Env.groundAt(this.nav, h.x, h.y) === SA.ProcGen.G_ICE) {
      const k = 1 - Math.exp(-2.4 * dt);
      h.ivx = (h.ivx || 0) + (dvx - (h.ivx || 0)) * k; h.ivy = (h.ivy || 0) + (dvy - (h.ivy || 0)) * k;
      if (Math.abs(h.ivx) + Math.abs(h.ivy) > 2) this.nav.move(h, h.ivx * dt, h.ivy * dt);
    } else {
      h.ivx = dvx; h.ivy = dvy;
      if (h.moving) this.nav.move(h, dvx * dt, dvy * dt);
    }

    this.pickTarget(h, inp);
    // ручной прицел игрока: мышь в мире или направление, в которое тянут кнопку атаки
    h.aimA = null;
    if (!h.companion || h.remote) {
      if (inp.aimDir) h.aimA = Math.atan2(inp.aimDir[1], inp.aimDir[0]);
      else if (this.manualAim() && inp.aimX !== undefined && inp.aimX !== null) h.aimA = U.angTo(h.x, h.y - 16, inp.aimX, inp.aimY);
    }
    if (h.aimA !== null && (h.swing > 0 || h.shot > 0 || h.chargeT > 0 || !h.moving)) h.face = h.aimA;
    else if (h.target && (h.swing > 0 || h.shot > 0)) h.face = U.angTo(h.x, h.y, h.target.x, h.target.y);
    h.dir = dirFromAngle(h.face);

    if (inp.dodge && h.mount) { this.dismount(h, false); return; }   // верхом скачок — спешиться
    // уклонение — флик: мгновенный перенос по направлению джойстика (без него — куда смотрит герой).
    // Перенос идёт тем же nav.move, что и ходьба: сквозь стены и закрытые двери комнат не проходит, вдоль стены скользит.
    const dodgeCost = DODGE_COST * (1 - ((h.tal && h.tal.dodge) || 0));   // талант «Ловкость»
    if (inp.dodge && h.stamina >= dodgeCost && !h.carry) {
      h.stamina -= dodgeCost;
      const a = h.moving ? Math.atan2(my, mx) : h.face;
      const dist = FLICK_DIST, x0 = h.x, y0 = h.y;
      this.emit('fx', { kind: 'poof', x: x0, y: y0 - 18, color: '#cfe8ff' });
      this.nav.move(h, Math.cos(a) * dist, Math.sin(a) * dist);
      h.dash = { vx: 0, vy: 0, t: FLICK_SHOW, dur: FLICK_SHOW, roll: true, flick: true, x0, y0, a };
      h.iframe = Math.max(h.iframe, FLICK_IFRAME);
      if (h.chargeT > 0 && !h.companion) this.emit('sfx', { name: 'chargeStop' });
      h.swing = 0; h.shot = 0; h.chargeT = 0; h.atk = null;
      if (!h.companion) this.emit('sfx', { name: 'dodge' });
      this.emit('fx', { kind: 'dust', x: h.x, y: h.y });
      return;
    }

    const reach = this.attackReach(h);
    const auto = (h.remote ? inp.auto : h.companion || (this.profile.settings.autoAttack && !this.manualAim())) && h.target && this.targetInReach(h, h.target, reach);
    if (inp.swap && !h.companion && this.kind === 'dungeon') this.startSwap(h);
    if (h.swapT <= 0 && this.kind === 'dungeon') {
      const want = inp.attack || auto;
      if (h.weapon.mode === 'charge') this.updateCharge(h, dt, want);
      else if (want && h.atkTimer <= 0) this.doAttack(h);
      if (inp.skill) this.useSkill(h);
      if (inp.ult) this.useUlt(h);
    }
    if (inp.potion) this.usePotion(h);
  };

  // Упавший герой: союзник рядом поднимает за 4 с (прерывается уроном по поднимающему).
  P.updateDowned = function (h, dt) {
    let reviver = null;
    for (const o of this.heroes) if (o !== h && !o.down && U.dist(o.x, o.y, h.x, h.y) < 38) { reviver = o; break; }
    if (reviver && reviver.hurt <= 0) h.reviveT += dt; else h.reviveT = Math.max(0, h.reviveT - dt * 2);
    if (h.reviveT >= REVIVE_TIME) this.reviveHero(h, 0.4);
  };
  P.reviveHero = function (h, frac) {
    h.down = false; h.reviveT = 0; h.hp = Math.round(h.maxHp * frac); h.iframe = 1.5;
    this.emit('fx', { kind: 'heal', x: h.x, y: h.y - 20 });
    this.emit('msg', { text: (h.companion ? h.hero.name : SA.T('Вы')) + SA.T(' снова в бою!') });
    this.emit('sfx', { name: 'potion' });
  };
  // После зачистки комнаты все упавшие встают.
  P.endFight = function () {
    for (const h of this.heroes) if (h.down) this.reviveHero(h, 0.3);
  };

  P.inCombat = function () { return this.enemies.some((e) => !e.dead && !e.spawnT); };

  P.attackReach = function (h) {
    const w = h.weapon;
    return w.cls.kind === 'melee' ? w.cls.range + 8 : w.cls.range;
  };
  P.targetInReach = function (h, t, reach) {
    return U.dist(h.x, h.y, t.x, t.y) <= reach + t.r && (h.weapon.cls.kind === 'melee' || this.nav.los(h.x, h.y, t.x, t.y));
  };
  P.pickTarget = function (h, inp) {
    if (inp.clickX !== undefined && inp.clickX !== null) {
      let best = null, bd = 50 * 50;
      for (const e of this.enemies) {
        if (e.dead || e.spawnT || e.decoyOf) continue;
        const d = U.dist2(e.x, e.y - e.h * 0.4, inp.clickX, inp.clickY);
        if (d < bd) { bd = d; best = e; }
      }
      h.lockTarget = best;
    }
    if (h.lockTarget && (h.lockTarget.dead || U.dist(h.x, h.y, h.lockTarget.x, h.lockTarget.y) > 380)) h.lockTarget = null;
    if (h.lockTarget) { h.target = h.lockTarget; return; }
    let acquire = Math.max(this.attackReach(h) + 70, 170);
    if (this.wx.vision) acquire = Math.min(acquire, this.wx.vision);
    if (this.inDark) acquire = Math.min(acquire, 170);   // в тёмной комнате цель — только в круге света   // туман и пепельная буря: дальних врагов не видно
    let best = null, bd = acquire * acquire;
    for (const e of this.enemies) {
      if (e.dead || e.spawnT || e.hidden) continue;
      const d = U.dist2(h.x, h.y, e.x, e.y);
      if (d < bd && (d < 70 * 70 || this.nav.los(h.x, h.y, e.x, e.y))) { bd = d; best = e; }
    }
    h.target = best;
  };

  // Вид атаки для анимации, следа оружия и звука: у каждого класса и режима — свой рисунок движения.
  //  slash/spin — меч, flurry/spin — кинжалы, smash/heavy — булава и молот, stab/longstab — копьё,
  //  throw — метание, fan/burst/shoot — лук, cast/flick — посох и жезл; заряженные: wave, ground, overhead, javelin, pierce, orb.
  const ATK = {
    slash: 0.24, spin: 0.36, flurry: 0.16, smash: 0.3, heavy: 0.42, stab: 0.2, longstab: 0.28, thrust: 0.26, throw: 0.26,
    fan: 0.26, burst: 0.36, shoot: 0.26, cast: 0.3, flick: 0.2, wave: 0.32, ground: 0.46, overhead: 0.46, javelin: 0.34, pierce: 0.3, orb: 0.36,
  };
  P.attackKind = function (h, last, charged) {
    const w = h.weapon, cls = w.clsId;
    if (charged) return { wave: 'wave', ground: 'ground', slam: 'overhead', throw: 'javelin', pierce: 'pierce', orb: 'orb' }[w.charged] || 'heavy';
    if (w.mode === 'fan3') return w.thrown ? 'throw' : 'fan';
    if (w.mode === 'burst3') return 'burst';
    if (w.mode === 'lunge') return last ? 'longstab' : 'thrust';
    switch (cls) {
      case 'sword': return last ? 'spin' : 'slash';
      case 'dagger': return last ? 'spin' : 'flurry';
      case 'mace': case 'hammer': return last ? 'heavy' : 'smash';
      case 'spear': return last ? 'longstab' : 'stab';
      case 'bow': case 'crossbow': return 'shoot';
      case 'staff': return last ? 'orb' : 'cast';
      case 'tome': return 'cast';
      case 'wand': return 'flick';
      case 'axe': return last ? 'heavy' : 'smash';
      case 'scythe': return last ? 'spin' : 'slash';
      case 'katana': return last ? 'spin' : 'slash';
      case 'fists': return last ? 'smash' : 'flurry';
      case 'whip': return last ? 'longstab' : 'stab';
      case 'chakram': return 'throw';
    }
    return 'slash';
  };
  // Запуск анимации атаки: e.atk читают анимация (поза, клип, след) и рендер эффектов.
  P.startAtk = function (h, kind, a, extra) {
    const dur = ATK[kind] || 0.26;
    h.atk = Object.assign({ kind, t: 0, dur, a, dir: h.swingDir || 1, el: h.weapon.el }, extra || {});
    h.atkSeq = (h.atkSeq || 0) + 1;
    this.emit('fx', Object.assign({ kind: 'atk', style: kind, src: h, x: h.x, y: h.y, a, dur, color: this.D.elements[h.weapon.el].color, range: this.attackReach(h), dir: h.atk.dir, el: h.weapon.el }, extra || {}));
    if (!h.companion) { this.emit('sfx', { name: 'atk_' + kind }); this.emit('sfx', { name: 'el_' + h.weapon.el }); }
  };

  // Куда бьёт герой: ручной прицел (мышь / перетаскивание кнопки атаки), иначе выбранная цель, иначе взгляд.
  P.aimAngle = function (h) {
    if (h.aimA !== null && h.aimA !== undefined) return h.aimA;
    return h.target ? U.angTo(h.x, h.y, h.target.x, h.target.y) : h.face;
  };
  // Ручное прицеливание: включено в настройках (по умолчанию — на ПК с мышью).
  P.manualAim = function () { return this.profile.settings.aimMode === 'manual'; };

  // Автоатака героя: рисунок (серия ударов) — от героя, форма/дальность/стихия — от оружия.
  // charge: 0..1 — заряд удержания (только у оружия с режимом 'charge').
  P.doAttack = function (h, charge) {
    const w = h.weapon, A = h.hero.auto;
    const idx = h.combo % A.hits.length;
    const last = idx === A.hits.length - 1;
    const mult = A.hits[idx] * (last && h.tal && h.tal.combo ? 1 + h.tal.combo : 1);   // талант «Завершающий удар»
    h.combo++; h.comboReset = 1.6;
    h.atkTimer = A.interval * w.cls.speedMul * (w.speedK || 1);
    const a = this.aimAngle(h);
    h.face = a; h.swingA = a;
    const third = h.combo % 3 === 0, melee = w.cls.kind === 'melee';
    const charged = charge !== undefined && charge >= 0.35;
    const swing = () => { h.swingDur = Math.min(0.32, h.atkTimer * 0.6); h.swing = h.swingDur; h.swingDir = idx % 2 ? -1 : 1; };
    h.swingDir = idx % 2 ? -1 : 1;
    this.startAtk(h, this.attackKind(h, last, charged), a, { big: last, charge: charged ? charge : 0, full: charged && charge >= 0.99 });
    if (charged) {
      this.chargedAttack(h, a, mult, charge, swing);
      if (last) this.autoFinisher(h, a, mult);
      return;
    }
    switch (w.mode) {
      case 'fan3': {
        if (melee) swing(); else h.shot = 0.28;
        const range = w.thrown ? 170 : undefined, kind = w.thrown ? 'dagger' : undefined;
        for (let i = -1; i <= 1; i++) this.heroShot(h, a + i * 0.26, mult * 0.5, { wh: true, range, kind });
        break;
      }
      case 'burst3':
        h.shot = 0.28;
        for (let i = 0; i < 3; i++) this.after(i * 0.11, () => {
          if (h.down) return;
          const aa = h.target && !h.target.dead ? U.angTo(h.x, h.y, h.target.x, h.target.y) : a;
          this.heroShot(h, aa, mult * 0.42, { wh: true });
        });
        break;
      case 'lunge': {
        swing();
        const len = w.cls.range + 24, shape = { kind: 'line', x: h.x, y: h.y, a, len, w: 30 };
        this.emit('fx', { kind: 'trail', x: h.x, y: h.y, a, len, color: this.D.elements[w.el].color });
        for (const e of this.enemies) if (!e.dead && !e.spawnT && C.inShape(shape, e.x, e.y, e.r)) this.hitEnemy(e, mult, { big: last, wh: true, third }, h);
        this.nav.move(h, Math.cos(a) * 14, Math.sin(a) * 14);
        break;
      }
      default:
        if (melee) { swing(); this.meleeArc(h, a, w.cls.range + 8, U.deg(w.cls.arc), mult, { big: last, wh: true, third }); }
        else if (w.clsId === 'staff') this.staffVolley(h, a, mult, last);
        else { h.shot = 0.28; this.heroShot(h, a, mult, { pierce: last && A.last === 'pierce' ? 2 : 0, wh: true }); }
    }
    // благословение «Россыпь»: дополнительные снаряды у дальних атак
    if (!melee && this.bless.proj) for (let i = 1; i <= this.bless.proj; i++) this.heroShot(h, a + (i % 2 ? 1 : -1) * 0.34 * Math.ceil(i / 2), mult * 0.4, { wh: true });
    if (melee && last && w.props.explode) {
      this.emit('fx', { kind: 'nova', x: h.x + Math.cos(a) * 30, y: h.y + Math.sin(a) * 30, r: 56, color: this.D.elements[w.el].color });
      for (const e of this.enemiesIn(h.x + Math.cos(a) * 30, h.y + Math.sin(a) * 30, 56)) this.hitEnemy(e, mult * w.props.explode, { ignoreFront: true }, h);
    }
    if (last) this.autoFinisher(h, a, mult);
  };

  // Удержание атаки копит заряд; отпускание или полный заряд — удар.
  P.updateCharge = function (h, dt, want) {
    if (h.atkTimer > 0) { h.chargeT = 0; return; }
    const T = this.D.sys.chargeTime;
    if (want) {
      if (h.chargeT === 0 && !h.companion) this.emit('sfx', { name: 'chargeStart' });
      h.chargeT += dt;
      if (h.chargeT >= T) { h.chargeT = 0; if (!h.companion) this.emit('sfx', { name: 'chargeFull' }); this.doAttack(h, 1); }
    } else if (h.chargeT > 0) {
      const f = h.chargeT / T;
      h.chargeT = 0;
      if (!h.companion) this.emit('sfx', { name: 'chargeStop' });
      this.doAttack(h, f);
    }
  };
  P.chargedAttack = function (h, a, mult, f, swing) {
    const w = h.weapon, K = 0.6 + 1.6 * f, full = f >= 0.99, col = this.D.elements[w.el].color;
    switch (w.charged) {
      case 'wave': swing(); this.heroShot(h, a, mult * K, { pierce: 99, r: 16, speed: 300, range: 240, kind: 'crescent', color: col, ghost: true, splash: 0, wh: true }); break;
      case 'ground':
        swing(); this.emit('fx', { kind: 'quake', x: h.x, y: h.y, r: 84, color: col }); this.emit('shake', { power: 3 + (full ? 3 : 0) });
        for (const e of this.enemiesIn(h.x, h.y, 84)) this.hitEnemy(e, mult * K, { ignoreFront: true, stun: full ? 0.5 : 0, wh: true }, h);
        break;
      case 'throw': h.shot = 0.3; this.heroShot(h, a, mult * K, { pierce: 3, r: 7, speed: 420, range: 280, kind: 'javelin', color: col, splash: 0, wh: true, icon: w.id }); break;
      case 'slam':
        swing(); this.emit('shake', { power: full ? 6 : 3 });
        this.emit('fx', { kind: 'quake', x: h.x + Math.cos(a) * 34, y: h.y + Math.sin(a) * 34, r: full ? 70 : 50, color: col });
        this.meleeArc(h, a, w.cls.range + 14, U.deg(170), mult * (full ? 3 : K), { big: true, stun: full ? 0.8 : 0, wh: true });
        break;
      case 'pierce': h.shot = 0.3; this.heroShot(h, a, mult * K, { pierce: 3, r: 7, speed: 520, range: w.cls.range * 1.2, kind: 'arrow2', splash: 0, wh: true }); break;
      case 'orb': h.shot = 0.3; this.heroShot(h, a, mult * K, { r: 11, splash: 0, speed: 270, kind: 'sorb', color: col, wh: true, homing: 1, turn: 1.6, burst: { r: 64 + 26 * f, shards: full ? 10 : 7, k: 0.8 } }); break;
      default: swing();
    }
  };

  // Смена комплекта занимает 1 с и не прерывается попаданием; перезарядка неактивного комплекта идёт дальше.
  P.startSwap = function (h) {
    if (h.swapT > 0) return;
    const pr = this.profile, other = 1 - pr.activeSet;
    if (!pr.sets[other].weapon) { this.emit('msg', { text: SA.T('Второе оружие ещё не подобрано — возьмите его в данже') }); return; }
    h.swapT = this.D.sys.swapTime; h.chargeT = 0;
    this.emit('sfx', { name: 'pick' });
  };
  P.finishSwap = function (h) {
    const pr = this.profile, old = pr.activeSet, next = 1 - old;
    h.setCd[old] = h.skillCd;
    if (!SA.Profile.setActiveSet(pr, next)) return;
    h.skillCd = h.setCd[next];
    h.weapon = SA.Profile.weaponStats(pr);
    const sid = pr.sets[next].skill, issue = sid ? SA.Profile.skillIssue(pr, sid, next) : null;
    h.skillId = SA.Profile.activeSkillId(pr);
    this.emit('msg', { text: SA.T('Оружие: ') + h.weapon.def.name + (issue ? ' · ' + issue + SA.T(', навык заменён запасным') : '') });
    this.emit('fx', { kind: 'sparkle', x: h.x, y: h.y - 20, color: this.D.elements[h.weapon.el].color });
  };

  // Особый эффект последнего удара серии — свой у каждого героя.
  P.autoFinisher = function (h, a, mult) {
    const A = h.hero.auto, col = this.D.elements[A.el || h.weapon.el] ? this.D.elements[A.el || h.weapon.el].color : '#fff';
    switch (A.last) {
      case 'split3':
        for (let i = -1; i <= 1; i++) this.heroShot(h, a + i * 0.3, mult * 0.6, { range: Math.max(h.weapon.cls.range, 170), color: '#ff8ad8', kind: 'foxfire', speed: 300 });
        break;
      case 'shockwave':
        this.emit('fx', { kind: 'nova', x: h.x, y: h.y, r: 70, color: col });
        for (const e of this.enemies) if (!e.dead && !e.spawnT && U.dist(h.x, h.y, e.x, e.y) < 70 + e.r) this.hitEnemy(e, mult * 0.5, { ignoreFront: true }, h);
        break;
      case 'lunge':
        this.dashTo(h, a, 46, 420, false);
        break;
      case 'slowBolt': case 'curseBolt': case 'toxinBolt':
        this.heroShot(h, a, mult * 0.5, { color: col, kind: 'orb', speed: 260, range: 200, el: A.el, slow: A.last === 'slowBolt' ? 1.5 : 0 });
        break;
      case 'shieldBash':
        h.guardTime = 1.2; h.guardMult = 0.6;
        break;
      case 'wave':
        this.heroShot(h, a, mult * 0.7, { color: '#3fa9ff', kind: 'crescent', speed: 240, range: 200, r: 14, pierce: 9, ghost: true, el: 'water' });
        break;
    }
  };

  // Посох: обычный удар — два самонаводящихся заряда подряд (второй целится заново), последний в серии —
  // стихийная сфера: взрывается по площади, разлетается осколками и даёт эффект стихии (burstOrb),
  // даже если не попала во врага (в конце полёта или о стену).
  P.staffVolley = function (h, a, mult, last) {
    h.shot = 0.28;
    if (last) { this.heroShot(h, a, mult * 1.2, { kind: 'sorb', r: 9, speed: 290, homing: 1, turn: 2.2, splash: 0, burst: { r: 62, shards: 6, k: 0.7 }, wh: true }); return; }
    for (let i = 0; i < 2; i++) this.after(i * 0.1, () => {
      if (h.down) return;
      const t = h.target && !h.target.dead ? h.target : null;
      const aa = t ? U.angTo(h.x, h.y - 16, t.x, t.y - t.h * 0.4) : a;
      this.heroShot(h, aa + (i ? 0.07 : -0.07), mult * 0.62, { kind: 'mbolt', r: 6, speed: 340, homing: 1, turn: 3.2, wh: true });
    });
  };
  // Взрыв стихийной сферы в точке (x, y) — на уровне ног; skip — враг, уже получивший прямое попадание.
  P.burstOrb = function (pr, x, y, skip) {
    const B = pr.burst, h = pr.src, el = pr.el, col = pr.color, R = B.r;
    pr.burst = null;
    this.emit('fx', { kind: 'nova', x, y, r: R, color: col });
    this.emit('fx', { kind: 'hit', x, y: y - 10, a: 0, color: col, big: true, el });
    this.emit('sfx', { name: 'burst' });
    this.emit('shake', { power: 2 });
    const near = this.enemiesIn(x, y, R);
    for (const e of near) if (e !== skip) this.hitEnemy(e, pr.mult * B.k, { el, noUlt: true }, h);
    this.breakIn(x, y, R * 0.8);
    // осколки во все стороны
    for (let i = 0; i < B.shards; i++) {
      const a = (i + 0.5) / B.shards * U.TAU + pr.a, sp = 300;
      this.projectiles.push({ owner: 'player', src: h, x, y: y - 16, vx: Math.cos(a) * sp, vy: Math.sin(a) * sp, r: 4, life: 0.36, mult: pr.mult * 0.3, pierce: 0,
        hitSet: new Set(skip ? [skip] : []), el, color: col, kind: 'shard', splash: 0, homing: null, ghost: true, slow: 0, curse: 0, a, wh: false, ric: 0, born: this.time });
    }
    // эффект стихии
    switch (el) {
      case 'fire': case 'dragon': case 'demonic':   // горящая земля
        this.addHazard({ owner: 'player', src: h, shape: { kind: 'circle', x, y, r: R * 0.7 }, t: 0, active: 2.5, persist: true, tick: 0.5, tickT: 0.25, mult: pr.mult * 0.15, color: 'fire' });
        break;
      case 'lightning': {   // цепная молния по трём ближайшим
        let px = x, py = y - 12, n = 3;
        const list = this.enemies.filter((o) => !o.dead && !o.spawnT && U.dist(o.x, o.y, x, y) < 170).sort((m, q) => U.dist2(m.x, m.y, x, y) - U.dist2(q.x, q.y, x, y));
        for (const o of list) {
          if (n-- <= 0) break;
          this.emit('fx', { kind: 'bolt', x1: px, y1: py, x2: o.x, y2: o.y - o.h * 0.4 });
          this.hitEnemy(o, pr.mult * 0.45, { el: 'lightning', noUlt: true }, h);
          px = o.x; py = o.y - o.h * 0.4;
        }
        break;
      }
      case 'water':   // волна замедляет всех в круге
        for (const e of near) if (!e.isBoss && !e.dead) { e.status.slow = 1.6; e.status.slowPct = 0.5; }
        break;
      case 'nature': case 'toxin':   // цепкие заросли: замедляют и жалят
        this.addHazard({ owner: 'player', src: h, shape: { kind: 'circle', x, y, r: R * 0.8 }, t: 0, active: 2.5, persist: true, tick: 0.5, tickT: 0.25, slow: 1, mult: pr.mult * 0.08, color: 'green' });
        break;
      case 'dark': case 'curse':   // воронка: стягивает врагов к центру и проклинает
        for (const e of this.enemiesIn(x, y, R * 1.5)) {
          if (!e.isBoss) { const d = U.dist(e.x, e.y, x, y), a = U.angTo(e.x, e.y, x, y); this.nav.move(e, Math.cos(a) * Math.min(28, d), Math.sin(a) * Math.min(28, d)); }
          e.status.curse = 6; e.status.curseStacks = Math.min(3, (e.status.curseStacks || 0) + 1);
        }
        this.emit('fx', { kind: 'nova', x, y, r: R * 1.5, color: col, small: true });
        break;
      case 'light': case 'angelic': case 'fey':   // ослепляющая вспышка и немного лечения
        for (const e of near) if (!e.isBoss && !e.dead) e.status.stun = Math.max(e.status.stun || 0, 0.45);
        if (h && !h.down) { h.hp = Math.min(h.maxHp, h.hp + h.maxHp * 0.03); this.emit('fx', { kind: 'heal', x: h.x, y: h.y - 20 }); }
        break;
    }
  };

  P.meleeArc = function (h, a, range, width, mult, opts) {
    const shape = { kind: 'cone', x: h.x, y: h.y - 4, r: range, a, w: width };
    if (!(h.atk && h.atk.t === 0)) this.emit('fx', { kind: 'slash', x: h.x, y: h.y - 16, a, r: range, w: width, color: this.D.elements[h.weapon.el].color, big: opts && opts.big, dir: h.swingDir });
    let hit = 0;
    for (const e of this.enemies) {
      if (e.dead || e.spawnT) continue;
      if (C.inShape(shape, e.x, e.y, e.r)) { this.hitEnemy(e, mult, opts, h); hit++; }
    }
    for (const b of this.breakables) if (!b.dead && C.inShape(shape, b.x, b.y, 10)) this.hitBreakable(b, opts && opts.big ? 2 : 1, h.weapon && h.weapon.el);
    return hit;
  };

  P.heroShot = function (h, a, mult, o) {
    o = o || {};
    const w = h.weapon;
    const speed = o.speed || w.cls.projSpeed || 320;
    this.projectiles.push({
      owner: 'player', src: h, x: h.x + Math.cos(a) * 12, y: h.y - 16 + Math.sin(a) * 12, vx: Math.cos(a) * speed, vy: Math.sin(a) * speed,
      r: o.r || 5, life: (o.range || w.cls.range) / speed, mult, pierce: o.pierce || 0, hitSet: new Set(),
      el: o.el || w.el, color: o.color || this.D.elements[w.el].color, kind: o.kind || w.clsId, splash: o.splash !== undefined ? o.splash : (w.cls.splash || 0),
      homing: o.homing || (w.props && w.props.homing) || null, ghost: !!o.ghost, slow: o.slow || 0, curse: o.curse || 0, a,
      wh: !!o.wh, ric: o.wh && w.props ? w.props.ricochet || 0 : 0, icon: o.icon || (o.kind === 'dagger' ? w.id : null), born: this.time,
      turn: o.turn || 0, burst: o.burst || null,
    });
    // чакрам летит и возвращается к герою, разрезая всех на пути; гримуар — самонаводящиеся заряды
    const pr = this.projectiles[this.projectiles.length - 1];
    if (w.cls.returns && !o.kind) { pr.ret = { t: pr.life * 0.5, h }; pr.life *= 2.2; pr.pierce = 99; pr.icon = w.id; pr.kind = 'chakram'; }
    if (w.cls.homing && !o.kind && !pr.homing) pr.homing = 1;
  };

  P.hitEnemy = function (e, mult, opts, h) {
    h = h || this.player;
    if (e.dead || e.spawnT || e.invuln > 0) return;
    // стена щитов: рядом с живым щитоносцем враги получают на 30% меньше
    if (!e.isBoss && this.shieldedBy(e)) mult *= 0.7;
    const r = C.playerHit(h, e, mult, opts);
    if (e.decoyOf) { this.killEnemy(e); return; }
    // стихийный щит быстрее ломается подходящей стихией; пока он цел, здоровье не тратится
    let dealt = r.dmg;
    if (e.shieldHp > 0) {
      const sd = r.weak ? dealt * 2 : dealt;
      e.shieldHp -= sd; dealt = 0;
      if (e.shieldHp <= 0) { e.shieldHp = 0; this.emit('fx', { kind: 'poof', x: e.x, y: e.y - e.h * 0.5, color: '#6fd3ff' }); this.emit('msg', { text: SA.T('Щит разбит!') }); }
    }
    e.hp -= dealt;
    e.hurt = 0.12;
    // отбрасывание: сильнее у последнего удара серии, заряженных ударов и критов
    if (!e.isBoss) { const a = U.angTo(h.x, h.y, e.x, e.y), kb = (opts && opts.kb) || (opts && opts.big ? 13 : r.crit ? 9 : 6); this.nav.move(e, Math.cos(a) * kb, Math.sin(a) * kb); }
    // хит-стоп: на миг всё замирает — удар чувствуется
    if (!h.companion && (r.crit || (opts && opts.big))) this.hitStop = Math.max(this.hitStop, opts && opts.big ? 0.05 : 0.03);
    C.applyElement(e, r.el, r.dmg, e.isBoss);
    if (this.surf && !(opts && opts.noEnv)) SA.Env.onElement(this, e.x, e.y, r.el);   // огонь по траве, вода гасит, молния по луже
    // многоударные приёмы заряжают ульту ограниченно; питомец не заряжает её совсем
    const UL = this.D.sys.ult;
    if (!(opts && opts.noUlt) && this.time - h.ultGate >= UL.gate) {
      h.ultGate = this.time;
      h.ult = Math.min(ULT_MAX, h.ult + (e.isBoss ? UL.hitBoss : UL.hit) * this.wx.ult * (1 + ((h.tal && h.tal.ult) || 0)));
      h.ultCd = Math.max(0, h.ultCd - UL.hitCut);
    }
    if (!h.companion && !this.profile.bestiary[e.type]) this.profile.bestiary[e.type] = 1;
    if (opts && opts.wh) this.weaponProc(e, h, r, opts);
    if (h.leech && r.dmg > 0 && !(opts && opts.noUlt)) h.hp = Math.min(h.maxHp, h.hp + r.dmg * h.leech);
    // свои эффекты стихий у героя: демоническая лечит, ангельская даёт щит, молния перескакивает на соседа
    if (!(opts && opts.noUlt)) {
      if (r.el === 'demonic' && r.dmg > 0) h.hp = Math.min(h.maxHp, h.hp + r.dmg * 0.03);
      else if (r.el === 'angelic' && this.time >= (h.graceGate || 0)) { h.graceGate = this.time + 2.5; h.shieldHp = Math.min(h.maxHp * 0.12, (h.shieldHp || 0) + h.maxHp * 0.04); h.shieldT = Math.max(h.shieldT || 0, 4); }
      else if (r.el === 'lightning' && Math.random() < 0.12) {
        let o = null, od = 130 * 130;
        for (const q of this.enemies) if (q !== e && !q.dead && !q.spawnT) { const d2 = U.dist2(q.x, q.y, e.x, e.y); if (d2 < od) { od = d2; o = q; } }
        if (o) { this.emit('fx', { kind: 'bolt', x1: e.x, y1: e.y - e.h * 0.4, x2: o.x, y2: o.y - o.h * 0.4 }); this.hitEnemy(o, 0.3, { el: 'lightning', noUlt: true }, h); }
      }
    }
    if (e.affix === 'mirror' && !(opts && opts.noUlt)) this.damageHero(h, Math.min(r.dmg * 0.1, e.maxHp * 0.03));
    const color = h.companion ? '#cfe3ff' : r.crit ? '#ffd23f' : r.weak ? '#7dff7a' : r.resist ? '#9aa4b2' : '#ffffff';
    this.emit('fx', { kind: 'hit', x: e.x, y: e.y - e.h * 0.45, a: U.angTo(h.x, h.y, e.x, e.y), color: this.D.elements[r.el] ? this.D.elements[r.el].color : '#fff', crit: r.crit, big: !!(opts && opts.big), el: r.el });
    this.emit('dmg', { x: e.x, y: e.y - e.h, v: r.dmg, color, crit: r.crit, small: h.companion, tag: !h.companion && r.weak ? SA.T('Слабость!') : !h.companion && r.resist ? SA.T('Стойкость') : null });
    if (!h.companion) this.emit('sfx', { name: r.crit ? 'crit' : 'hit' });
    if (e.isBoss && r.weak) e.revealed = true;
    if (opts && opts.mark) e.status.mark = opts.mark;
    if (opts && opts.slow) { e.status.slow = e.isBoss ? 0 : opts.slow; e.status.slowPct = 0.5; }
    if (opts && opts.stun && !e.isBoss) e.status.stun = opts.stun;
    if (opts && opts.curse) { e.status.curse = 6; e.status.curseStacks = Math.min(3, (e.status.curseStacks || 0) + opts.curse); }
    if (opts && opts.toxin) { e.status.toxin = 6; e.status.toxinStacks = Math.min(3, (e.status.toxinStacks || 0) + opts.toxin); e.status.toxinDps = Math.max(e.status.toxinDps || 0, r.dmg * 0.15); }
    if (e.hp <= 0) this.killEnemy(e);
  };

  // Свойства оружия при попадании. Ни одно не даёт постоянной неуязвимости или бесконечного контроля.
  P.weaponProc = function (e, h, r, opts) {
    const pr = h.weapon.props; if (!pr) return;
    if (pr.stun3 && opts.third && !e.isBoss) e.status.stun = pr.stun3;
    if (pr.lifesteal) h.hp = Math.min(h.maxHp, h.hp + r.dmg * pr.lifesteal);
    if (pr.elude && this.time >= h.eludeGate) { h.iframe = Math.max(h.iframe, pr.elude); h.eludeGate = this.time + 0.8; }
    if (pr.bleed || pr.poison) { e.status.toxin = 6; e.status.toxinStacks = Math.min(3, (e.status.toxinStacks || 0) + 1); e.status.toxinDps = Math.max(e.status.toxinDps || 0, r.dmg * 0.1); }
    if (pr.mark) e.status.mark = pr.mark;
    if (pr.knock && !e.isBoss) { const a = U.angTo(h.x, h.y, e.x, e.y); this.nav.move(e, Math.cos(a) * pr.knock, Math.sin(a) * pr.knock); }
    if (pr.ward && this.time >= h.wardGate) { h.guardTime = Math.max(h.guardTime, 1); h.guardMult = pr.ward; h.wardGate = this.time + 3; }
    if (pr.chain && this.time >= h.chainGate) {
      h.chainGate = this.time + 0.5;
      let px = e.x, py = e.y - e.h * 0.4, n = pr.chain;
      const list = this.enemies.filter((o) => o !== e && !o.dead && !o.spawnT && U.dist(o.x, o.y, e.x, e.y) < 160).sort((m, q) => U.dist2(m.x, m.y, e.x, e.y) - U.dist2(q.x, q.y, e.x, e.y));
      for (const o of list) {
        if (n-- <= 0) break;
        this.emit('fx', { kind: 'bolt', x1: px, y1: py, x2: o.x, y2: o.y - o.h * 0.4 });
        this.hitEnemy(o, 0.35, { el: 'lightning', noUlt: true }, h);
        px = o.x; py = o.y - o.h * 0.4;
      }
    }
  };

  P.killEnemy = function (e) {
    if (e.dead) return;
    e.dead = true; e.deathT = 0.5;
    if (e.decoyOf) { this.emit('fx', { kind: 'poof', x: e.x, y: e.y - 20, color: '#c9b6ff' }); return; }
    const ec = this.D.elements[e.el] ? this.D.elements[e.el].color : '#fff';
    this.emit('fx', { kind: 'death', x: e.x, y: e.y - e.h * 0.4, color: ec, src: e });   // src — рендер разбивает врага на куски
    this.addDecal(e.x, e.y + 2, 'splat', ec, (e.r || 12) * (e.isBoss ? 2.2 : 1.3));
    if (e.elite || e.isBoss) this.hitStop = Math.max(this.hitStop, e.isBoss ? 0.18 : 0.07);
    this.emit('sfx', { name: e.isBoss ? 'bossdie' : 'die' });
    if (e.affix) SA.Modes.onDeath(this, e);
    const tr = e.def && e.def.traits;
    if (tr && tr.includes('bomber')) { this.bombs.push({ x: e.x, y: e.y, t: 0.9, dmg: e.def.atk.dmg * e.dmgMul * 1.6 }); this.emit('sfx', { name: 'fuse' }); }   // подрывник роняет зажжённую бомбу
    if (tr && tr.includes('pack')) for (const o of this.enemies) if (o !== e && !o.dead && o.def.traits && o.def.traits.includes('pack') && U.dist(o.x, o.y, e.x, e.y) < 320) SA.AI.enrage(this, o);   // стая в ярости
    if (e.summoned) return;
    this.runStats.kills++;
    this.profile.stats.kills++;
    if (this.onEnemyKilled) this.onEnemyKilled(e);
  };

  // ---------------- навыки и ульта ----------------
  P.useSkill = function (h) {
    const s = this.D.skills[h.skillId];
    if (!s || h.skillCd > 0 || h.stamina < (s.stamina || 0)) return;
    const pw = SA.Profile.skillPower(this.profile, h.skillId);
    h.stamina -= s.stamina || 0;
    h.skillCd = s.cd * pw.cd * (1 - (this.bless.cdr || 0)) * (1 - ((h.tal && h.tal.cdr) || 0));
    h.castT = 0.45; h.castKind = 'skill';
    const a = this.aimAngle(h);
    h.face = a; h.swingA = a; h.swingDur = 0.3; h.swing = 0.3; h.swingDir = 1;
    if (!h.companion) this.emit('sfx', { name: 'skill' });
    this.castSkill(h, s, a, pw);
  };
  P.useUlt = function (h) {
    if (h.ult < ULT_MAX || h.ultCd > 0) return;   // готова: шкала полна и перезарядка закончилась
    h.ult = 0; h.ultCd = this.D.sys.ult.cd;
    h.castT = 0.7; h.castKind = 'ult';
    const uid = h.ultId || h.hero.ult, s = this.D.skills[uid];
    const pw = SA.Profile.skillPower(this.profile, uid);
    if (!h.companion) { this.emit('sfx', { name: 'ult' }); this.emit('shake', { power: 6 }); }
    this.emit('banner', { text: s.name, sub: h.companion ? h.hero.name : '', small: true });
    this.castSkill(h, s, this.aimAngle(h), pw);
  };
  P.dashTo = function (h, a, dist, speed, iframes, onEnd, onTick) {
    const t = dist / speed;
    h.dash = { vx: Math.cos(a) * speed, vy: Math.sin(a) * speed, t, dur: t, onEnd, onTick, a };
    if (iframes) h.iframe = Math.max(h.iframe, t + 0.1);
  };
  P.enemiesIn = function (x, y, R) { return this.enemies.filter((e) => !e.dead && !e.spawnT && U.dist(x, y, e.x, e.y) < R + e.r); };

  // pw — сила навыка по рангу прокачки: mult (урон), area (радиус/дальность), cd (перезарядка).
  P.castSkill = function (h, s, a, pw) {
    pw = pw || { mult: 1, area: 1, cd: 1 };
    const M = (s.mult || 1) * pw.mult, A = pw.area;
    switch (s.kind) {
      case 'dashStrike': {
        const t = h.target;
        const d = t ? Math.max(0, U.dist(h.x, h.y, t.x, t.y) - t.r - 16) : 70;
        this.dashTo(h, a, Math.min(d, s.range * A), 560, true, () => this.meleeArc(h, a, 60 * A, U.deg(100), M, { mark: s.mark, big: true }));
        break;
      }
      case 'decoy':
        for (let i = 0; i < (s.count || 1); i++) {   // несколько иллюзий — по кругу от героя
          const da = (i / (s.count || 1)) * U.TAU, pt = s.count > 1 ? this.nav.safeDrop(h.x + Math.cos(da) * 46, h.y + Math.sin(da) * 46, 6) : null;
          this.decoys.push({ x: pt ? pt[0] : h.x, y: pt ? pt[1] : h.y, t: s.dur * A, sprite: h.sprite, dir: h.dir });
        }
        h.decoyBuff = s.buffHits;
        this.emit('fx', { kind: 'poof', x: h.x, y: h.y - 20, color: '#ff8ad8' });
        this.dashTo(h, a + Math.PI, 80, 380, true);
        break;
      case 'arc':
        this.meleeArc(h, a, s.range * A, U.deg(s.arc), M, { big: true, stun: s.stun, toxin: s.toxin, curse: s.curse });
        break;
      case 'dashThrough': {
        const hit = new Set();
        this.dashTo(h, a, s.range * A, 560, true, null, () => {
          for (const e of this.enemies) if (!e.dead && !e.spawnT && !hit.has(e) && U.dist(h.x, h.y, e.x, e.y) < e.r + 24) { hit.add(e); this.hitEnemy(e, M, null, h); }
        });
        this.emit('fx', { kind: 'trail', x: h.x, y: h.y, a, len: s.range * A, color: '#8a5cff' });
        break;
      }
      case 'nova': case 'sealNova': {
        const R = s.radius * A;
        this.emit('fx', { kind: 'nova', x: h.x, y: h.y - 6, r: R, color: s.color || (s.kind === 'sealNova' ? '#ffd23f' : '#fff3b0') });
        for (const e of this.enemiesIn(h.x, h.y, R)) {
          this.hitEnemy(e, M, { ignoreFront: true, stun: s.stun, curse: s.curse, toxin: s.toxin, slow: s.slow }, h);
          if (s.vuln && !e.dead) { e.shieldTime = 0; e.vulnTime = Math.max(e.vulnTime, s.vuln); }
          if (s.knock && !e.dead && !e.isBoss) { const ka = U.angTo(h.x, h.y, e.x, e.y); this.nav.move(e, Math.cos(ka) * s.knock, Math.sin(ka) * s.knock); }
        }
        if (s.buff) { h.buffTime = s.buff; h.buffMult = s.buffMult; }
        if (s.partyGuard) for (const o of this.heroes) if (!o.down && U.dist(o.x, o.y, h.x, h.y) < R * 1.5) { o.guardTime = s.partyGuard; o.guardMult = s.guardMult || 0.5; }
        break;
      }
      case 'cone': {
        const R = s.range * A;
        this.emit('fx', { kind: 'slash', x: h.x, y: h.y - 16, a, r: R, w: U.deg(s.arc), color: s.color || '#9fe3ff', big: true });
        for (const e of this.enemies) if (!e.dead && !e.spawnT && C.inShape({ kind: 'cone', x: h.x, y: h.y, r: R, a, w: U.deg(s.arc) }, e.x, e.y, e.r)) {
          this.hitEnemy(e, M, { el: s.el, slow: s.slow, stun: s.stun, curse: s.curse, kb: s.knock }, h);
          if (s.el === 'water') e.status.wet = 4;
        }
        break;
      }
      case 'guard':
        h.guardTime = s.dur * A; h.guardMult = s.guardMult;
        h.status = {};
        this.emit('fx', { kind: 'nova', x: h.x, y: h.y - 20, r: 30, color: '#fff3b0' });
        if (s.mult) for (const e of this.enemiesIn(h.x, h.y, 60 * A)) this.hitEnemy(e, M, null, h);
        break;
      case 'rush':
        h.rush = s.dur * A;
        this.dashTo(h, a, (s.range || 90) * A, 520, true, () => this.meleeArc(h, a, 56, U.deg(110), M, { big: true }));
        break;
      case 'leap': {
        const t = h.target;
        const d = t ? Math.min(s.range * A, U.dist(h.x, h.y, t.x, t.y)) : 90;
        this.dashTo(h, a, d, 460, true, () => {
          this.emit('fx', { kind: 'nova', x: h.x, y: h.y, r: s.radius * A, color: '#ffd76a' });
          this.emit('shake', { power: 4 });
          for (const e of this.enemiesIn(h.x, h.y, s.radius * A)) this.hitEnemy(e, M, { stun: s.stun }, h);
        });
        h.dash.leap = true;
        break;
      }
      case 'strikes': {
        const t = h.target || h;
        for (let i = 0; i < s.count; i++) {
          this.after(0.35 + i * 0.35, () => {
            const x = t.dead ? h.x : t.x, y = t.dead ? h.y : t.y;
            this.emit('fx', { kind: 'bolt', x1: x, y1: y - 160, x2: x, y2: y, color: s.color });
            this.emit('fx', { kind: 'nova', x, y, r: s.radius * A, color: s.color || '#ffe14a' });
            for (const e of this.enemiesIn(x, y, s.radius * A)) this.hitEnemy(e, M, { el: s.el || 'lightning', toxin: s.toxin, curse: s.curse }, h);
          });
        }
        break;
      }
      case 'pierceShot':
        this.heroShot(h, a, M, { pierce: s.pierce, r: 7, speed: 440, range: 320 * A, kind: 'arrow2' });
        break;
      case 'bolt':
        this.heroShot(h, a, M, { r: 8, speed: 300, range: 260 * A, kind: 'orb', color: s.color, el: s.el, ghost: false, curse: s.curse });
        break;
      case 'dashCloud':
        this.dashTo(h, a, s.range * A, 500, true, () => {
          this.hazards.push({ owner: 'player', src: h, shape: { kind: 'circle', x: h.x, y: h.y, r: 64 * A }, t: 0, active: 3, persist: true, tick: 0.4, tickT: 0, slow: s.slow, mult: 0.25 * pw.mult, color: s.cloud || 'pink', age: 0 });
        });
        break;
      case 'crescent':
        this.heroShot(h, a, M, { pierce: 99, r: 18 * A, speed: s.speed, range: 360 * A, kind: 'crescent', color: s.color || '#c9b6ff', ghost: true, splash: 0, el: s.el });
        break;
      case 'dashChain':
        this.dashTo(h, a, s.range * A, 520, true, () => {
          const targets = this.enemies.filter((e) => !e.dead && !e.spawnT).sort((m, n) => U.dist2(h.x, h.y, m.x, m.y) - U.dist2(h.x, h.y, n.x, n.y)).slice(0, s.chain);
          let px = h.x, py = h.y - 14;
          for (const e of targets) {
            this.emit('fx', { kind: 'bolt', x1: px, y1: py, x2: e.x, y2: e.y - e.h * 0.4 });
            this.hitEnemy(e, M, { el: 'lightning' }, h);
            px = e.x; py = e.y - e.h * 0.4;
          }
        });
        break;
      case 'nineFire':
        for (let i = 0; i < s.count; i++) {
          this.heroShot(h, (i / s.count) * U.TAU, M, { kind: 'foxfire', color: '#ff8ad8', speed: 190, range: 460 * A, homing: true, r: 6, ghost: true, splash: 0 });
        }
        break;
      case 'beam': {
        const z = { owner: 'player', src: h, shape: { kind: 'line', x: h.x, y: h.y, a, len: s.range * A, w: 28 }, t: 0, active: s.dur, persist: true, tick: 0.25, tickT: 0, mult: M, color: 'pink', age: 0, beam: s.color || this.D.elements[h.weapon.el].color };
        z.follow = (q) => { q.shape.x = h.x; q.shape.y = h.y; q.shape.a = h.target && !h.target.dead ? U.angTo(h.x, h.y, h.target.x, h.target.y) : h.face; };
        this.hazards.push(z);
        break;
      }
      case 'whirl': {
        const R = s.radius * A, z = { owner: 'player', src: h, shape: { kind: 'circle', x: h.x, y: h.y, r: R }, t: 0, active: s.dur, persist: true, tick: 0.25, tickT: 0, mult: M, color: 'pink', age: 0 };
        z.follow = (q) => { q.shape.x = h.x; q.shape.y = h.y; };
        this.hazards.push(z);
        this.emit('fx', { kind: 'nova', x: h.x, y: h.y, r: R, color: this.D.elements[h.weapon.el].color });
        break;
      }
      case 'turret': {
        const pt = this.nav.safeDrop(h.x + Math.cos(a) * 30, h.y + Math.sin(a) * 30, 6) || [h.x, h.y];
        this.turrets.push({ x: pt[0], y: pt[1], t: s.dur * A, cd: 0, src: h, mult: M, range: s.range, el: s.el || h.weapon.el });
        this.emit('fx', { kind: 'portal', x: pt[0], y: pt[1] });
        break;
      }
      case 'barrage': {   // веер снарядов (spread 360 — кольцо во все стороны)
        const n = s.count || 3, full = (s.spread || 40) >= 360, sp = U.deg(s.spread || 40);
        for (let i = 0; i < n; i++) {
          const aa = full ? a + (i / n) * U.TAU : a - sp / 2 + (n > 1 ? (sp * i) / (n - 1) : sp / 2);
          this.heroShot(h, aa, M, { kind: s.shot || 'orb', color: s.color, el: s.el, speed: s.speed || 340, range: 300 * A, r: 7, homing: s.homing ? 1 : null, turn: s.homing ? 3 : 0, splash: 0, ghost: false });
        }
        break;
      }
      case 'blink': {   // мгновенно за спину цели и удар
        const t = h.target && !h.target.dead && U.dist(h.x, h.y, h.target.x, h.target.y) < s.range * A ? h.target : null;
        if (t) {
          const ba = U.angTo(h.x, h.y, t.x, t.y), pt = this.nav.nearestFree(t.x + Math.cos(ba) * (t.r + 18), t.y + Math.sin(ba) * (t.r + 18), PLAYER_R, 40);
          this.emit('fx', { kind: 'poof', x: h.x, y: h.y - 20, color: '#8a5cff' });
          if (pt) { h.x = pt[0]; h.y = pt[1]; }
          h.face = U.angTo(h.x, h.y, t.x, t.y); h.iframe = Math.max(h.iframe, 0.3);
          this.emit('fx', { kind: 'poof', x: h.x, y: h.y - 20, color: '#8a5cff' });
          this.meleeArc(h, h.face, 64 * A, U.deg(120), M, { mark: s.mark, big: true });
        } else this.dashTo(h, a, 90, 560, true, () => this.meleeArc(h, a, 60 * A, U.deg(110), M * 0.6, { big: true }));
        break;
      }
      case 'healNova': {   // лечение отряда (или себя) и удар по области
        const R = s.radius * A;
        this.emit('fx', { kind: 'nova', x: h.x, y: h.y - 6, r: R, color: s.color || '#b8ffb0' });
        for (const o of s.self ? [h] : this.heroes) {
          if (o.down || U.dist(o.x, o.y, h.x, h.y) > R * 1.5) continue;
          const v = Math.round(o.maxHp * s.heal * pw.mult);
          o.hp = Math.min(o.maxHp, o.hp + v);
          if (s.cleanse) o.status = {};
          this.emit('dmg', { x: o.x, y: o.y - o.h, v: '+' + v, color: '#6dff8b', small: o.companion });
          this.emit('fx', { kind: 'heal', x: o.x, y: o.y - 20 });
        }
        if (s.mult) for (const e of this.enemiesIn(h.x, h.y, R)) this.hitEnemy(e, M, { ignoreFront: true, slow: s.slow, toxin: s.toxin }, h);
        break;
      }
      case 'vortex': {   // воронка у цели: стягивает врагов к центру и бьёт каждые 0,4 с
        const t = h.target && !h.target.dead ? h.target : null, R = s.radius * A;
        const d = t ? Math.min(220, U.dist(h.x, h.y, t.x, t.y)) : 90, pt = this.nav.safeDrop(h.x + Math.cos(a) * d, h.y + Math.sin(a) * d, 8) || [h.x, h.y];
        const z = { owner: 'player', src: h, shape: { kind: 'circle', x: pt[0], y: pt[1], r: R }, t: 0, active: s.dur * A, persist: true, tick: 0.4, tickT: 0, mult: M, age: 0,
          color: s.el === 'water' ? 'blue' : s.el === 'toxin' ? 'green' : 'purple', vortex: true, hitOpts: { el: s.el, curse: s.curse } };
        z.follow = (q, dt) => {
          for (const e of this.enemies) {
            if (e.dead || e.spawnT || e.isBoss) continue;
            const dd = U.dist(e.x, e.y, q.shape.x, q.shape.y);
            if (dd > R + e.r || dd < 6) continue;
            const pa = U.angTo(e.x, e.y, q.shape.x, q.shape.y), k = Math.min(dd - 4, (s.pull || 60) * dt);
            this.nav.move(e, Math.cos(pa) * k, Math.sin(pa) * k);
          }
        };
        this.hazards.push(z);
        this.emit('fx', { kind: 'nova', x: pt[0], y: pt[1], r: R, color: s.color || '#b05cff' });
        break;
      }
      case 'wave': {
        // расходящаяся волна-кольцо (сирена)
        const R = s.radius * A;
        for (let i = 0; i < 18; i++) this.heroShot(h, (i / 18) * U.TAU, M, { kind: 'crescent', color: '#3fa9ff', speed: 220, range: R, r: 12, ghost: true, pierce: 9, el: 'water', splash: 0 });
        break;
      }
    }
  };

  P.usePotion = function (h) {
    if (h.potionCd > 0 || h.hp >= h.maxHp) return;
    if (this.noPotions && !h.companion) { this.emit('msg', { text: SA.T('Испытание: зелья запрещены') }); return; }
    let heal;
    if (h.companion) {
      if (h.potions <= 0) return;
      h.potions--; heal = Math.round(h.maxHp * 0.35);
    } else {
      const pr = this.profile;
      const id = SA.Profile.count(pr, 'potion_s') > 0 ? 'potion_s' : SA.Profile.count(pr, 'potion_l') > 0 ? 'potion_l' : null;
      if (!id) { this.emit('msg', { text: SA.T('Нет зелий') }); return; }
      SA.Profile.take(pr, id, 1);
      heal = Math.round(h.maxHp * this.D.consumables[id].heal * (1 + ((h.tal && h.tal.potion) || 0)));   // талант «Травник»
      this.emit('sfx', { name: 'potion' });
    }
    h.hp = Math.min(h.maxHp, h.hp + heal);
    h.potionCd = POTION_CD;
    this.emit('dmg', { x: h.x, y: h.y - h.h, v: '+' + heal, color: '#6dff8b' });
    this.emit('fx', { kind: 'heal', x: h.x, y: h.y - 20 });
  };

  // Урон герою (raw — до брони). Учитывает неуязвимость кувырка, защиту, щиты.
  P.damageHero = function (h, raw, src) {
    if (!h || h.down || h.iframe > 0 || this.kind !== 'dungeon') return false;
    let dmg = C.playerTakes(h, raw * this.wx.enemyDmg);
    if (h.status.curse > 0) dmg = Math.round(dmg * 1.15);   // проклятие от врага: входящий урон +15%
    if (h.guardTime > 0) dmg = Math.max(1, Math.round(dmg * h.guardMult));
    if (this.bless.guard) dmg = Math.max(1, Math.round(dmg * (1 - this.bless.guard)));
    if (h.mount) {   // верхом удар принимает маунт (панцирный краб — вполсилы)
      const m = h.mount, v = Math.max(1, Math.round(dmg * (m.def.ability === 'shell' ? 0.5 : 1)));
      m.hp -= v; m.flash = 0.15; h.iframe = 0.35; h.hurt = 0.12;
      this.emit('dmg', { x: h.x, y: h.y - h.h - 8, v, color: '#e0a868', small: true });
      if (!h.companion) { this.emit('sfx', { name: 'armor' }); this.emit('shake', { power: 1.5 }); }
      if (m.hp <= 0) this.dismount(h, true);
      return true;
    }
    if (h.shieldHp > 0) { const ab = Math.min(h.shieldHp, dmg); h.shieldHp -= ab; dmg -= ab; }
    // броня принимает удар первой
    let absorbed = 0;
    if (h.armor > 0 && dmg > 0) { absorbed = Math.min(h.armor, dmg); h.armor -= absorbed; dmg -= absorbed; }
    h.armorT = Math.max(0.6, ARMOR_DELAY - ((h.tal && h.tal.armorDelay) || 0));   // талант «Второе дыхание»
    h.hp -= dmg;
    h.hurt = 0.25;
    h.iframe = 0.35;
    h.ult = Math.min(ULT_MAX, h.ult + this.D.sys.ult.hurt * this.wx.ult);
    if (dmg > 0) this.emit('dmg', { x: h.x, y: h.y - h.h, v: dmg, color: h.companion ? '#ff9a9a' : '#ff5c5c', small: h.companion });
    else if (absorbed > 0) this.emit('dmg', { x: h.x, y: h.y - h.h, v: Math.round(absorbed), color: '#c9d1dc', small: true });
    if (!h.companion) {
      this.emit('sfx', { name: dmg > 0 ? 'hurt' : 'armor' });
      if (absorbed > 0 && h.armor <= 0) { this.emit('sfx', { name: 'armorBreak' }); this.emit('fx', { kind: 'shards', x: h.x, y: h.y - 24, color: '#c9d1dc' }); }
      this.emit('shake', { power: dmg > 0 ? 3 : 1.5 });
      this.emit('heroHit', { armor: absorbed > 0, hp: dmg > 0 });
    }
    if (src && src.slow) h.status.slow = src.slow;
    if (src && src.el && (dmg > 0 || absorbed > 0)) this.heroStatus(h, src.el, src.persist ? 0.2 : 0.3);
    if (src && src.el === 'lightning' && this.surf && !src.persist) SA.Env.onElement(this, h.x, h.y, 'lightning');   // молния по герою в луже — ток по воде
    if (h.hp <= 0) this.heroDown(h);
    return true;
  };
  P.damagePlayer = function (raw, src) { return this.damageHero(this.player, raw, src); };

  // ---------------- маунты ----------------
  // Звери и механизмы (systems.json → mounts): верхом быстрее, удары принимает маунт, у каждого — своё умение.
  P.spawnMount = function (id, x, y, opts) {
    const def = this.D.sys.mounts[id];
    if (!def) return null;
    const pt = this.nav.safeDrop(x, y, 10) || this.nav.nearestFree(x, y, PLAYER_R, 40) || [x, y];
    const m = Object.assign({ kind: 'mount', id, def, x: pt[0], y: pt[1], hp: def.hp, maxHp: def.hp, face: 1, walkT: 0, moving: false, rider: null, cd: 0, trailT: 0, hit: new Map(), flash: 0 }, opts || {});
    this.mounts.push(m);
    return m;
  };
  P.mountUp = function (h, m) {
    if (h.mount || m.rider || h.down || h.carry) return;
    m.rider = h; h.mount = m;
    const pt = this.nav.nearestFree(m.x, m.y, PLAYER_R, 20);
    if (pt) { h.x = pt[0]; h.y = pt[1]; }
    this.emit('fx', { kind: 'dust', x: h.x, y: h.y });
    this.emit('sfx', { name: 'equip' });
    if (!h.companion && !this.profile.stats.rides) this.emit('msg', { text: SA.T('Верхом! Удары принимает маунт, скачок — спешиться') });
    if (!h.companion) this.profile.stats.rides = (this.profile.stats.rides || 0) + 1;
  };
  // Спешиться: маунт остаётся на месте; сломанный (прочность 0) убегает до конца уровня.
  P.dismount = function (h, broken) {
    const m = h.mount;
    if (!m) return;
    h.mount = null; m.rider = null; m.moving = false;
    if (broken) {
      m.gone = true; this.mounts = this.mounts.filter((o) => o !== m);
      this.emit('fx', { kind: 'poof', x: m.x, y: m.y - 16, color: '#d9a066' });
      this.emit('msg', { text: m.def.name + SA.T(' ранен и убегает') });
      h.iframe = Math.max(h.iframe, 0.8);
      return;
    }
    this.dashTo(h, h.face + Math.PI / 2, 34, 260, true);
    this.emit('fx', { kind: 'dust', x: m.x, y: m.y });
  };
  P.updateMounts = function (dt) {
    for (const m of this.mounts) {
      m.flash = Math.max(0, m.flash - dt);
      const h = m.rider;
      if (!h) continue;
      if (h.down) { this.dismount(h, false); continue; }
      m.x = h.x; m.y = h.y; m.walkT = h.walkT; m.moving = h.moving || !!h.dash;
      if (Math.abs(Math.cos(h.face)) > 0.2) m.face = Math.cos(h.face) >= 0 ? 1 : -1;
      if (this.kind === 'dungeon') this.mountAbility(m, h, dt);
    }
  };
  P.mountAbility = function (m, h, dt) {
    const def = m.def, A = def.ability;
    const nearest = (R) => { let best = null, bd = R * R; for (const e of this.enemies) if (!e.dead && !e.spawnT && !e.decoyOf) { const d = U.dist2(e.x, e.y, m.x, m.y); if (d < bd) { bd = d; best = e; } } return best; };
    if (A === 'ram' || A === 'shell') {   // таран на бегу; панцирь расталкивает и стоя
      if (A === 'ram' && !m.moving) return;
      for (const e of this.enemies) {
        if (e.dead || e.spawnT || e.decoyOf || U.dist(e.x, e.y, m.x, m.y) > e.r + 18 || (m.hit.get(e) || 0) > this.time) continue;
        m.hit.set(e, this.time + 0.7);
        this.hitEnemy(e, def.mult, { kb: A === 'ram' ? 28 : 18, noUlt: true }, h);
      }
    } else if (A === 'bite' || A === 'zap') {
      if ((m.cd -= dt) > 0) return;
      const e = nearest(A === 'bite' ? 64 : def.range || 200);
      if (!e) { m.cd = 0.2; return; }
      m.cd = def.cd || 1;
      if (A === 'zap') this.emit('fx', { kind: 'bolt', x1: m.x, y1: m.y - 30, x2: e.x, y2: e.y - e.h * 0.4 });
      else this.emit('fx', { kind: 'slash', x: e.x, y: e.y - 12, a: U.angTo(m.x, m.y, e.x, e.y), r: 18, w: 1.4, color: '#ffffff' });
      this.hitEnemy(e, def.mult, { el: A === 'zap' ? def.el || 'lightning' : undefined, noUlt: true }, h);
    } else if (A === 'fireTrail' || A === 'frostTrail') {   // след на бегу: горит или замораживает
      if (!m.moving || (m.trailT -= dt) > 0) return;
      m.trailT = 0.22;
      const fire = A === 'fireTrail';
      this.hazards.push({ owner: 'player', src: h, shape: { kind: 'circle', x: m.x, y: m.y, r: 16 }, t: 0, active: fire ? 1.6 : 2.2, persist: true, tick: 0.4, tickT: 0, mult: def.mult, slow: fire ? 0 : 1.5, color: fire ? 'fire' : 'blue', age: 0, hitOpts: { el: fire ? 'fire' : 'water', noUlt: true } });
    } else if (A === 'petalAura') {   // лепестки вокруг замедляют врагов
      if ((m.cd -= dt) > 0) return;
      m.cd = 0.5;
      for (const e of this.enemiesIn(m.x, m.y, 80)) if (!e.isBoss) { e.status.slow = 0.7; e.status.slowPct = 0.35; }
      this.emit('fx', { kind: 'sparkle', x: m.x, y: m.y - 14, color: '#ffb7da' });
    }
  };
  // Стихийные статусы от врагов: огонь, демоны и драконы жгут, токсин отравляет, вода и природа замедляют,
  // молния на миг оглушает (не чаще раза в 4 с), тьма и проклятие ослабляют защиту (+15% урона).
  P.heroStatus = function (h, el, chance) {
    if (h.mount || Math.random() > chance) return;   // верхом статусы ловит маунт
    const st = h.status;
    switch (el) {
      case 'fire': case 'demonic': case 'dragon': st.burn = 3; break;
      case 'toxin': st.poison = 4; break;
      case 'water': case 'nature': st.slow = Math.max(st.slow || 0, 1.2); break;
      case 'lightning': if (!(st.shockImm > 0)) { st.shock = 0.25; st.shockImm = 4; this.emit('fx', { kind: 'spark', x: h.x, y: h.y - 24, color: '#ffe24a' }); } break;
      case 'dark': case 'curse': st.curse = 4; break;
    }
  };

  P.heroDown = function (h) {
    h.hp = 0; h.dash = null; h.swing = 0; h.shot = 0; h.chargeT = 0; h.carry = false;
    this.emit('fx', { kind: 'death', x: h.x, y: h.y - 20, color: '#ff5c5c' });
    const others = this.heroes.filter((o) => o !== h && !o.down);
    // подниматься можно сколько угодно раз, пока на ногах хотя бы один участник
    if (others.length) {
      h.down = true; h.reviveT = 0;
      this.emit('msg', { text: (h.companion ? h.hero.name + SA.T(' упал(а)') : SA.T('Вы упали')) + SA.T(' — союзник поднимет за 4 с') });
      return;
    }
    // упали все
    h.down = true;
    this.player.dead = true;
    this.emit('playerDead', {});
  };

  // ---------------- снаряды и зоны ----------------
  P.updateProjectiles = function (dt) {
    for (const pr of this.projectiles) {
      if (pr.dead) continue;
      pr.life -= dt;
      if (pr.life <= 0) { if (pr.burst) this.burstOrb(pr, pr.x, pr.y + 16); pr.dead = true; continue; }
      if (pr.homing && pr.owner === 'player') {
        let best = null, bd = 280 * 280;
        for (const e of this.enemies) if (!e.dead && !e.spawnT && !pr.hitSet.has(e)) { const d = U.dist2(pr.x, pr.y, e.x, e.y); if (d < bd) { bd = d; best = e; } }
        if (best) {
          const sp = Math.hypot(pr.vx, pr.vy), a = Math.atan2(pr.vy, pr.vx), ta = U.angTo(pr.x, pr.y, best.x, best.y - best.h * 0.4);
          const turn = (pr.turn || 5) * dt, na = a + U.clamp(U.angDiff(a, ta), -turn, turn);
          pr.vx = Math.cos(na) * sp; pr.vy = Math.sin(na) * sp;
        }
      }
      // самонаводящиеся снаряды врагов: доворачивают к ближайшему герою первые homeT секунд
      if (pr.homing && pr.owner === 'enemy' && (pr.homeT -= dt) > 0) {
        let best = null, bd = Infinity;
        for (const h of this.heroes) if (!h.down) { const d = U.dist2(pr.x, pr.y, h.x, h.y); if (d < bd) { bd = d; best = h; } }
        if (best) {
          const sp = Math.hypot(pr.vx, pr.vy), a = Math.atan2(pr.vy, pr.vx), ta = U.angTo(pr.x, pr.y, best.x, best.y - 16);
          const na = a + U.clamp(U.angDiff(a, ta), -pr.homing * dt, pr.homing * dt);
          pr.vx = Math.cos(na) * sp; pr.vy = Math.sin(na) * sp;
        }
      }
      if (pr.ret && (pr.ret.t -= dt) <= 0) {
        // возврат чакрама: к герою; поймал — снаряд исчезает, задетые на обратном пути получают урон снова
        const h = pr.ret.h, sp = Math.max(260, Math.hypot(pr.vx, pr.vy)), a = U.angTo(pr.x, pr.y, h.x, h.y - 16);
        if (!pr.back) { pr.back = true; pr.hitSet.clear(); pr.ghost = true; }
        pr.vx = Math.cos(a) * sp; pr.vy = Math.sin(a) * sp;
        if (U.dist(pr.x, pr.y, h.x, h.y - 16) < 16) { pr.dead = true; continue; }
      }
      if (pr.accel) { pr.vx *= 1 + pr.accel * dt; pr.vy *= 1 + pr.accel * dt; }
      if (pr.spin) { const a = Math.atan2(pr.vy, pr.vx) + pr.spin * dt, sp = Math.hypot(pr.vx, pr.vy); pr.vx = Math.cos(a) * sp; pr.vy = Math.sin(a) * sp; }
      if (this.wx.wind && !pr.ghost) { pr.vx += this.wx.windX * 0.5 * dt; pr.vy += this.wx.windY * 0.5 * dt; }   // ветер сносит снаряды
      pr.x += pr.vx * dt; pr.y += pr.vy * dt;
      const fy = pr.y + 16;
      // ящики, бочки и вазы ловят снаряды (и героя, и врагов) и ломаются от них
      const bk = this.bkAt(pr.x, fy, 2);
      if (bk && !(pr.hitSet || (pr.hitSet = new Set())).has(bk)) {
        pr.hitSet.add(bk); this.hitBreakable(bk, 1, pr.el);
        if (!pr.ghost) { if (pr.burst) this.burstOrb(pr, pr.x, fy); pr.dead = true; continue; }
      }
      if (!pr.ghost && (!this.nav.isWalk(pr.x, fy) || (this.nav.extraBlock && this.nav.extraBlock(pr.x, fy, 0)))) {
        if (pr.burst) this.burstOrb(pr, pr.x, fy);
        pr.dead = true; this.emit('fx', { kind: 'spark', x: pr.x, y: pr.y, color: pr.color }); continue;
      }
      if (pr.owner === 'player') {
        for (const e of this.enemies) {
          if (e.dead || e.spawnT || pr.hitSet.has(e)) continue;
          if (U.dist2(pr.x, fy, e.x, e.y - 4) < (pr.r + e.r + 4) * (pr.r + e.r + 4)) {
            pr.hitSet.add(e);
            this.hitEnemy(e, pr.mult, { el: pr.el, slow: pr.slow, curse: pr.curse, wh: pr.wh }, pr.src);
            if (pr.burst) this.burstOrb(pr, pr.x, fy, e);
            if (pr.ric > 0) {
              let nxt = null, nd = 200 * 200;
              for (const o of this.enemies) if (!o.dead && !o.spawnT && !pr.hitSet.has(o)) { const q = U.dist2(pr.x, pr.y, o.x, o.y); if (q < nd) { nd = q; nxt = o; } }
              if (nxt) {
                const sp = Math.hypot(pr.vx, pr.vy), na = U.angTo(pr.x, pr.y, nxt.x, nxt.y - nxt.h * 0.4);
                pr.vx = Math.cos(na) * sp; pr.vy = Math.sin(na) * sp; pr.ric--; pr.life = Math.max(pr.life, 0.7); pr.pierce++;
              }
            }
            if (pr.splash) {
              this.emit('fx', { kind: 'nova', x: pr.x, y: fy, r: pr.splash, color: pr.color, small: true });
              for (const o of this.enemies) if (o !== e && !o.dead && !o.spawnT && U.dist(pr.x, fy, o.x, o.y) < pr.splash + o.r) this.hitEnemy(o, pr.mult * 0.5, { el: pr.el }, pr.src);
            }
            if (pr.pierce-- <= 0) { pr.dead = true; break; }
          }
        }
      } else {
        // хитбокс вражеского снаряда меньше рисунка — касание краем не считается попаданием
        for (const h of this.heroes) {
          if (h.down) continue;
          const hr = pr.r * 0.6 + h.r * 0.5;
          if (U.dist2(pr.x, fy, h.x, h.y - 4) < hr * hr) { if (this.damageHero(h, pr.dmg, pr)) { pr.dead = true; break; } }
        }
        for (const d of this.decoys) if (U.dist2(pr.x, fy, d.x, d.y) < 260) pr.dead = true;
      }
    }
    this.projectiles = this.projectiles.filter((x) => !x.dead);
  };

  // Зона: t — время до срабатывания (телеграф), active — сколько живёт после, persist — урон тиками.
  P.addHazard = function (h) {
    h.t0 = h.t; h.age = 0;
    this.hazards.push(h);
    return h;
  };
  P.updateHazards = function (dt) {
    for (const z of this.hazards) {
      z.age += dt;
      if (z.follow) z.follow(z, dt);
      if (z.t > 0) {
        z.t -= dt;
        if (z.t <= 0) {
          z.fired = true;
          if (z.onFire) z.onFire(z);
          if (!z.persist && z.owner !== 'player' && z.dmg) for (const h of this.heroes) if (!h.down && C.inShape(z.shape, h.x, h.y, h.r * 0.6)) this.damageHero(h, z.dmg, z);
          if (z.fx) this.emit('fx', Object.assign({ x: z.shape.x, y: z.shape.y }, z.fx));
        }
        continue;
      }
      z.active -= dt;
      if (z.persist) {
        z.tickT -= dt;
        if (z.tickT <= 0) {
          z.tickT = z.tick || 0.5;
          if (z.owner === 'player') {
            for (const e of this.enemies) if (!e.dead && !e.spawnT && C.inShape(z.shape, e.x, e.y, e.r)) {
              if (z.slow && !e.isBoss) { e.status.slow = z.slow; e.status.slowPct = 0.5; }
              if (z.mult) this.hitEnemy(e, z.mult, Object.assign({ noBuff: true }, z.hitOpts), z.src);
            }
          } else {
            for (const h of this.heroes) if (!h.down && C.inShape(z.shape, h.x, h.y, h.r * 0.6)) {
              if (z.dmg) this.damageHero(h, z.dmg, z);
              if (z.slow) h.status.slow = z.slow;
            }
          }
        }
      }
      if (z.active <= 0) z.dead = true;
    }
    this.hazards = this.hazards.filter((z) => !z.dead);
  };

  // ---------------- лут ----------------
  // Добыча всегда падает на достижимую героем клетку внутри текущей комнаты (не в стену, воду или за барьер).
  // Оружие-находка: свойства определяются при выпадении и видны в карточке предмета.
  P.dropWeapon = function (x, y, id) { this.dropLoot(x, y, 'item', id, 1, SA.Profile.rollWeapon(id, () => this.rng.next())); };
  // Бросить своё оружие на пол (экземпляр остаётся за игроком, пока лежит в данже).
  P.dropInstance = function (inst, x, y) {
    this.dropLoot(x, y, 'item', inst.id, 1, null);
    const l = this.loot[this.loot.length - 1];
    l.uid = inst.uid;
  };
  P.dropLoot = function (x, y, kind, id, n, roll) {
    const a = this.rng.next() * U.TAU, d = 12 + this.rng.next() * 34;
    const tx = x + Math.cos(a) * d, ty = y + Math.sin(a) * d;
    const ok = this.nav.safeDrop(tx, ty, 8) || this.nav.safeDrop(x, y, 8) || [this.player.x, this.player.y];
    const weapon = kind === 'item' && SA.Profile.itemKind(id) === 'weapon';
    this.loot.push({ kind, id, n: n || 1, x0: x, y0: y, x: ok[0], y: ok[1], tx: ok[0], ty: ok[1], t: 0, pop: 0.35, age: 0, magnet: false, roll: roll || null, weapon });
  };
  P.updateLoot = function (dt) {
    const p = this.player;
    for (const l of this.loot) {
      l.age += dt;
      if (l.t < l.pop) { l.t += dt; continue; }
      if (l.weapon) continue;   // оружие лежит, пока его не возьмут кнопкой атаки
      const d = U.dist(l.x, l.y, p.x, p.y);
      if (!l.magnet && d < (this.petCollectR || 90) && !p.down) l.magnet = true;
      if (l.magnet) {
        const sp = 300 + l.age * 80;
        const a = U.angTo(l.x, l.y, p.x, p.y);
        l.x += Math.cos(a) * Math.min(sp * dt, d); l.y += Math.sin(a) * Math.min(sp * dt, d);
        if (d < 14) this.pickup(l);
      }
    }
    this.loot = this.loot.filter((l) => !l.taken);
  };
  P.pickup = function (l) {
    const pr = this.profile;
    if (l.kind === 'orb_e' || l.kind === 'orb_h') {   // сферы: энергия (синяя) и здоровье (красное)
      const h = this.player;
      if (l.kind === 'orb_e') { h.stamina = Math.min(STAMINA_MAX, h.stamina + 20); this.emit('fx', { kind: 'sparkle', x: h.x, y: h.y - 22, color: '#5ac8ff' }); this.emit('sfx', { name: 'orb' }); }
      else { const v = Math.max(6, Math.round(h.maxHp * 0.05)); h.hp = Math.min(h.maxHp, h.hp + v); this.emit('dmg', { x: h.x, y: h.y - h.h, v: '+' + v, color: '#6dff8b', small: true }); this.emit('fx', { kind: 'heal', x: h.x, y: h.y - 22 }); this.emit('sfx', { name: 'orbh' }); }
      l.taken = true;
      return;
    }
    if (l.kind === 'fest') {   // жетон праздника
      SA.Profile.festAdd(pr, l.n); this.runStats.fest = (this.runStats.fest || 0) + l.n;
      this.emit('sfx', { name: 'coin' }); this.emit('fx', { kind: 'sparkle', x: this.player.x, y: this.player.y - 26, color: this.season ? this.season.def.color : '#ffb13b' });
      l.taken = true;
      return;
    }
    if (l.kind === 'coin') {
      pr.coins += l.n; this.runStats.coins += l.n;
      this.emit('sfx', { name: 'coin' });
    } else if (SA.Profile.itemKind(l.id) === 'pickup') {
      this.applyPickup(l.id);
    } else {
      // броня и шлемы из забега — находка до успешного выхода; надеваются сразу, если крепче надетых
      if (SA.Profile.itemKind(l.id) === 'armor') {
        const P_ = SA.Profile, temp = this.kind === 'dungeon' && !!pr.runBackup;
        const inst = P_.addInstance(pr, l.id); if (temp) inst.temp = true;
        const def = this.D.armor[l.id], cur = P_.isHelmet(l.id) ? P_.helmetDef(pr) : P_.armorDef(pr);
        if (!cur || def.def > cur.def) { P_.wear(pr, inst.uid); this.refreshPlayerStats(); this.emit('msg', { text: SA.T('Надето: ') + def.name }); }
        this.emit('pickup', { id: l.id, n: 1, name: def.name, temp });
        this.emit('sfx', { name: 'equip' });
        l.taken = true;
        return;
      }
      // оружие из забега — временная добыча до успешного выхода
      const isW = SA.Profile.itemKind(l.id) === 'weapon';
      const temp = isW && this.kind === 'dungeon' && !!this.profile.runBackup;
      const got = isW ? SA.Profile.addWeaponDrop(pr, l.id, l.roll, temp) : SA.Profile.addItem(pr, l.id, l.n);
      if (!got) { this.emit('msg', { text: SA.T('Склад полон — продайте лишнее у торговца') }); l.magnet = false; l.t = 0; l.pop = 1; return; }
      this.runStats.items[l.id] = (this.runStats.items[l.id] || 0) + l.n;
      const def = SA.Profile.itemDef(l.id);
      this.emit('pickup', { id: l.id, n: l.n, name: def ? def.name : l.id, temp });
      this.emit('sfx', { name: SA.Profile.itemKind(l.id) === 'weapon' ? 'rare' : 'pick' });
    }
    l.taken = true;
  };

  // Предмет забега: действует сразу.
  P.applyPickup = function (id) {
    const def = this.D.pickups[id], h = this.player;
    switch (def.fx) {
      case 'ult': h.ult = Math.min(ULT_MAX, h.ult + def.v); break;
      case 'armor': h.armor = h.maxArmor; this.emit('fx', { kind: 'sparkle', x: h.x, y: h.y - 24, color: '#9fd4ff' }); break;
      case 'haste': h.hasteT = def.dur; h.hasteK = 1 + def.v; this.emit('fx', { kind: 'dust', x: h.x, y: h.y }); break;
      case 'bomb': {
        let best = null, bd = 300 * 300;
        for (const e of this.enemies) if (!e.dead && !e.spawnT) { const d = U.dist2(h.x, h.y, e.x, e.y); if (d < bd) { bd = d; best = e; } }
        const x = best ? best.x : h.x + Math.cos(h.face) * 60, y = best ? best.y : h.y + Math.sin(h.face) * 60;
        this.emit('fx', { kind: 'lob', x1: h.x, y1: h.y - 20, x2: x, y2: y, t: 0.45, color: '#333' });
        this.after(0.45, () => {
          this.emit('fx', { kind: 'quake', x, y, r: 74, color: '#ffb13b' }); this.emit('shake', { power: 5 }); this.emit('sfx', { name: 'heavy' });
          for (const e of this.enemiesIn(x, y, 74)) this.hitEnemy(e, def.v, { ignoreFront: true, noUlt: true }, h);
          this.breakIn(x, y, 74);
        });
        break;
      }
    }
    this.emit('pickup', { id, n: 1, name: def.name });
    this.emit('sfx', { name: 'rare' });
  };

  // Взять оружие с пола: в свободную руку, иначе вместо оружия в руках (оно падает на пол).
  P.takeWeapon = function (l) {
    const pr = this.profile, h = this.player, P_ = SA.Profile, A = pr.activeSet, other = 1 - A;
    const temp = this.kind === 'dungeon' && !!pr.runBackup;
    const inst = (l.uid && P_.itemByUid(pr, l.uid)) || P_.addWeaponDrop(pr, l.id, l.roll, temp, true);
    if (!inst) return;
    l.taken = true;
    let dropped = null;
    if (!pr.sets[other].weapon) { pr.sets[other].weapon = inst.uid; P_.setActiveSet(pr, other); }
    else {
      dropped = P_.itemByUid(pr, pr.sets[A].weapon);
      P_.setWeapon(pr, A, inst.uid);
      if (dropped) this.dropInstance(dropped, h.x, h.y);
    }
    h.weapon = P_.weaponStats(pr); h.skillId = P_.activeSkillId(pr);
    h.swapT = 0; h.chargeT = 0; h.atk = null;
    const def = this.D.weapons[inst.id];
    this.emit('pickup', { id: inst.id, n: 1, name: def.name, temp: !!inst.temp });
    this.emit('sfx', { name: 'equip' });
    this.emit('fx', { kind: 'sparkle', x: h.x, y: h.y - 20, color: this.D.rarity[def.rarity].color });
    if (dropped) this.emit('msg', { text: SA.T('Брошено: ') + this.D.weapons[dropped.id].name });
  };

  // Кнопка атаки служит и кнопкой действия: рядом с NPC, станцией, порталом, оружием на полу или сундуком
  // (и когда в досягаемости нет врага) нажатие — это действие, удержание — удержание действия.
  P.routeUse = function (inp) {
    const p = this.player, t = this.interactTarget;
    if (!inp || p.down) return inp;
    if (inp.attackPress) this.useLatch = !!t && !this.enemyInReach(p);
    if (!this.useLatch) return inp;
    // короткое касание (нажали и отпустили между кадрами) — тоже действие
    const out = Object.assign({}, inp, { attack: false, interact: inp.interact || !!inp.attackPress, interactHeld: !!inp.attack });
    if (!inp.attack) this.useLatch = false;
    return out;
  };
  P.enemyInReach = function (h) {
    const R = this.attackReach(h) + 24;
    return this.enemies.some((e) => !e.dead && !e.spawnT && !e.decoyOf && !e.hidden && U.dist(h.x, h.y, e.x, e.y) < R + e.r);
  };

  // ---------------- взаимодействие ----------------
  P.updateInteract = function (inp, dt) {
    const p = this.player;
    let best = null, bd = 1e9;
    const consider = (obj, r) => { const d = U.dist(p.x, p.y, obj.x, obj.y); if (d < r && d < bd) { bd = d; best = obj; } };
    for (const n of this.npcs) consider(n, n.reach || (n.crystal || n.altar ? 70 : 54));
    for (const c of this.chests) if (!c.opened) consider(c, 40);
    for (const pt of this.portals) consider(pt, 46);
    for (const l of this.loot) if (l.weapon && !l.taken && l.t >= l.pop) consider(l, 40);
    if (!p.mount) for (const m of this.mounts) if (!m.rider) consider(m, 46);
    for (const o of this.props) {
      if (o.auto && U.dist(p.x, p.y, o.x, o.y) < o.auto) { this.emit('propDone', { obj: o }); o.auto = 0; continue; }
      if (o.wander === undefined) consider(o, 50);
    }
    this.interactTarget = best;
    if (p.down) return;
    if (best && best.kind === 'prop') {
      // объект с удержанием: индикатор заполняется, пока кнопка нажата
      if (best.hold) {
        best.holdT = inp.interactHeld ? best.holdT + dt : Math.max(0, best.holdT - dt * 2);
        if (best.holdT >= best.hold) { best.holdT = 0; this.emit('propDone', { obj: best }); }
      } else if (inp.interact) this.emit('propDone', { obj: best });
      return;
    }
    if (best && best.kind === 'chest' && bd < 26) this.openChest(best);
    for (const h of this.heroes) if (h.remote && !h.down) for (const c of this.chests) if (!c.opened && U.dist(h.x, h.y, c.x, c.y) < 26) this.openChest(c);   // гости открывают сундуки подходом
    if (best && inp.interact) {
      if (best.kind === 'chest') this.openChest(best);
      else if (best.weapon) this.takeWeapon(best);
      else if (best.kind === 'mount') this.mountUp(p, best);
      else this.emit('interact', { obj: best });
    }
  };
  P.openChest = function (c) {
    if (c.opened) return;
    c.opened = true; c.openT = 0;
    this.emit('sfx', { name: 'chest' });
    this.emit('fx', { kind: 'sparkle', x: c.x, y: c.y - 12, color: '#ffd76a' });
    for (const it of c.contents) {
      if (it.kind === 'coin') { const parts = Math.min(6, Math.ceil(it.n / 8)); for (let i = 0; i < parts; i++) this.dropLoot(c.x, c.y, 'coin', null, Math.ceil(it.n / parts)); }
      else if (it.kind === 'weapon') this.dropWeapon(c.x, c.y, it.id);
      else if (it.kind === 'fest') this.dropLoot(c.x, c.y, 'fest', null, it.n);
      else this.dropLoot(c.x, c.y, 'item', it.id, it.n);
    }
  };

  // Турель (навык посоха): сама стреляет в ближайшего врага.
  P.updateTurrets = function (dt) {
    for (const t of this.turrets) {
      t.t -= dt; t.cd -= dt;
      if (t.cd > 0) continue;
      let best = null, bd = t.range * t.range;
      for (const e of this.enemies) if (!e.dead && !e.spawnT) { const d = U.dist2(t.x, t.y, e.x, e.y); if (d < bd) { bd = d; best = e; } }
      if (!best) continue;
      t.cd = 0.8;
      const a = U.angTo(t.x, t.y, best.x, best.y), speed = 320;
      this.projectiles.push({ owner: 'player', src: t.src, x: t.x, y: t.y - 18, vx: Math.cos(a) * speed, vy: Math.sin(a) * speed, r: 6, life: t.range / speed, mult: t.mult, pierce: 0, hitSet: new Set(), el: t.el, color: this.D.elements[t.el].color, kind: 'orb', splash: 0, homing: null, ghost: false, slow: 0, curse: 0, a, wh: false, ric: 0 });
    }
    this.turrets = this.turrets.filter((t) => t.t > 0);
  };

  // ---------------- главный цикл ----------------
  P.update = function (dt, inp) {
    if (this.paused && !this.coopHost) return;   // в кооперативе мир идёт и при открытом окне: его ждут другие игроки
    if (this.hitStop > 0) { this.hitStop -= dt; dt *= 0.12; }   // хит-стоп: мир почти замирает на доли секунды
    this.time += dt;
    this.runStats.time += dt;
    for (const t of this.timers) { t.t -= dt; if (t.t <= 0 && !t.done) { t.done = true; t.fn(); } }
    this.timers = this.timers.filter((t) => !t.done);

    const none = { moveX: 0, moveY: 0 };
    inp = this.routeUse(inp);
    this.updateHero(this.player, dt, this.player.down ? none : inp);
    for (const h of this.heroes) {
      if (!h.companion) continue;
      // герой гостя кооператива — ввод по сети, остальные союзники — ИИ
      const ri = h.remote && this.coopHost ? this.coopHost.remoteInput(h) : null;
      this.updateHero(h, dt, h.down ? none : ri || SA.Companion.think(this, h, dt));
      if (ri && ri.interact && !h.down && !h.mount) { const m = this.mounts.find((q) => !q.rider && U.dist(q.x, q.y, h.x, h.y) < 46); if (m) this.mountUp(h, m); }
    }
    // скорость героев — по ней боссы целятся с упреждением
    for (const h of this.heroes) { if (h._lx !== undefined && dt > 0) { h.vx = (h.x - h._lx) / dt; h.vy = (h.y - h._ly) / dt; } h._lx = h.x; h._ly = h.y; }
    this.updateInteract(inp, dt);
    if (this.mounts.length) this.updateMounts(dt);
    if (this.pet) SA.Pets.update(this, dt);
    SA.Modes.updateWeather(this, dt);
    this.updateTurrets(dt);

    // поле потока к ближайшему герою (или приманке) для монстров
    this.flowTimer -= dt;
    if (this.flowTimer <= 0 && this.enemies.length) {
      this.flowTimer = 0.25;
      const tg = this.decoys.length ? [[this.decoys[0].x, this.decoys[0].y]] : this.aliveHeroes().map((h) => [h.x, h.y]);
      // при закрытой комнате путь ищется только внутри барьера — иначе монстр упрётся в него
      const room = this.dungeon && this.dungeon.active, nw = this.nav.w;
      const lim = room ? (cx, cy) => room.reg.region[cy * nw + cx] === 1 : null;
      this.flowSmall.buildMulti(tg, lim);
      this.flowBig.buildMulti(tg, lim);
    }
    for (const e of this.enemies) {
      if (e.tauntT > 0) e.tauntT -= dt;
      if (e.affix) SA.Modes.updateAffix(this, e, dt);
      SA.AI.update(this, e, dt);
    }
    this.enemies = this.enemies.filter((e) => !(e.dead && (e.deathT -= dt) <= 0));
    for (const d of this.decoys) d.t -= dt;
    this.decoys = this.decoys.filter((d) => d.t > 0);

    this.updateProjectiles(dt);
    this.updateHazards(dt);
    this.updateBreakables(dt);
    if (this.bombs.length) this.updateBombs(dt);
    if (SA.Env) SA.Env.update(this, dt);
    this.updateLoot(dt);
    for (const c of this.chests) if (c.opened) c.openT += dt;
    if (this.dungeon) this.dungeon.update(dt);
  };

  // ---------------- разрушаемые предметы и следы на полу ----------------
  // Ящики и бочки — 2 удара, горшки и вазы — 1; взрывная бочка от удара загорается и через полсекунды взрывается.
  const BK = { crate: { hp: 2, mat: 'wood' }, barrel: { hp: 2, mat: 'wood' }, pot: { hp: 1, mat: 'clay' }, vase: { hp: 1, mat: 'clay' }, xbarrel: { hp: 1, mat: 'boom' }, crackwall: { hp: 3, mat: 'stone' } };
  P.initBreakables = function () {
    this.breakables = []; this.bkGrid = new Map();
    const pr = this.nav.proc; if (!pr || !pr.deco) return;
    for (const d of pr.deco) {
      if (!d.breakable || !BK[d.type]) continue;
      const b = { type: d.type, x: (d.tx + 0.5) * pr.T, y: (d.ty + 0.5) * pr.T + 4, tx: d.tx, ty: d.ty, hp: BK[d.type].hp, mat: BK[d.type].mat, hitT: 0, fuse: 0, dead: false, secret: d.secret || null };
      d.bk = b;
      this.breakables.push(b); this.bkGrid.set(d.ty * pr.tw + d.tx, b);
    }
    this.updateDyn();
  };
  // Расстояние от каждой клетки навигации до ближайшего целого предмета (px, до 255): поля путей монстров,
  // союзников и бота обходят ящики и бочки, а не упираются в них.
  P.updateDyn = function () {
    const nav = this.nav;
    if (!this.breakables.length) { nav.dynD = null; return; }
    if (!nav.dynD) nav.dynD = new Uint8Array(nav.w * nav.h);
    nav.dynD.fill(255);
    const T = nav.proc.T, hs = T * 0.36, c = nav.cell, M = 40;
    for (const b of this.breakables) {
      if (b.dead) continue;
      const bx = (b.tx + 0.5) * T, by = (b.ty + 0.5) * T;
      const x0 = Math.max(0, Math.floor((bx - hs - M) / c)), x1 = Math.min(nav.w - 1, Math.floor((bx + hs + M) / c));
      const y0 = Math.max(0, Math.floor((by - hs - M) / c)), y1 = Math.min(nav.h - 1, Math.floor((by + hs + M) / c));
      for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
        const dx = Math.max(Math.abs((x + 0.5) * c - bx) - hs, 0), dy = Math.max(Math.abs((y + 0.5) * c - by) - hs, 0);
        const k = y * nav.w + x, d = Math.min(255, Math.round(Math.hypot(dx, dy)));
        if (d < nav.dynD[k]) nav.dynD[k] = d;
      }
    }
  };
  // Целый предмет, который задевает круг (x, y, r); null — нет.
  P.bkAt = function (x, y, r) {
    if (!this.bkGrid.size) return null;
    const pr = this.nav.proc, T = pr.T, R = r || 0, hs = T * 0.36;
    for (let ty = Math.floor((y - R) / T); ty <= Math.floor((y + R) / T); ty++) for (let tx = Math.floor((x - R) / T); tx <= Math.floor((x + R) / T); tx++) {
      const b = this.bkGrid.get(ty * pr.tw + tx);
      if (!b || b.dead) continue;
      const dx = Math.max(Math.abs(x - (tx + 0.5) * T) - hs, 0), dy = Math.max(Math.abs(y - (ty + 0.5) * T) - hs, 0);
      if (dx * dx + dy * dy <= R * R) return b;
    }
    return null;
  };
  P.hitBreakable = function (b, k, el) {
    if (b.dead) return;
    if ((el === 'fire' || el === 'dragon') && b.mat === 'wood' && this.surf) SA.Env.burnWood(this, b);   // огненное оружие поджигает дерево
    b.hitT = 0.18;
    if (b.type === 'xbarrel') { if (!(b.fuse > 0)) { b.fuse = 0.55; this.emit('sfx', { name: 'fuse' }); } return; }
    b.hp -= k || 1;
    this.emit('fx', { kind: 'spark', x: b.x, y: b.y - 12, color: b.mat === 'wood' ? '#c8955a' : '#e0c0a0' });
    if (b.hp <= 0) this.breakProp(b);
  };
  P.breakProp = function (b) {
    if (b.dead) return;
    b.dead = true; this.bkGrid.delete(b.ty * this.nav.proc.tw + b.tx); this.updateDyn();
    if (b.secret) { this.revealSecret(b.secret, b); return; }
    const wood = b.mat === 'wood';
    this.emit('fx', { kind: 'shards', x: b.x, y: b.y - 10, color: wood ? '#a0703c' : '#c89a70' });
    this.emit('fx', { kind: 'dust', x: b.x, y: b.y });
    this.emit('sfx', { name: wood ? 'crate' : 'pot' });
    this.addDecal(b.x, b.y, 'debris', wood ? '#7a4a24' : '#a07a5a', 13);
    this.profile.stats.props = (this.profile.stats.props || 0) + 1;
    this.runStats.props = (this.runStats.props || 0) + 1;
    if (this.kind !== 'dungeon') return;
    // внутри: монеты (в вазах чаще), сферы энергии и здоровья, изредка предмет забега
    const rng = this.rng, lvl = this.level ? this.level.lvl : 1;
    if (rng.chance(wood ? 0.5 : 0.75)) { const n = rng.int(1, 3) + Math.floor(lvl / 5); for (let i = 0; i < Math.min(3, n); i++) this.dropLoot(b.x, b.y, 'coin', null, Math.max(1, Math.round(n / Math.min(3, n)))); }
    if (rng.chance(0.35)) this.dropLoot(b.x, b.y, 'orb_e', null, 1);
    if (rng.chance(wood ? 0.07 : 0.12)) this.dropLoot(b.x, b.y, 'orb_h', null, 1);
    if (rng.chance(0.025)) this.dropLoot(b.x, b.y, 'item', rng.pick(Object.keys(this.D.pickups)), 1);
  };
  // Пролом в стене с трещиной: рушится весь завал, тайная комната видна и на карте.
  P.revealSecret = function (id, from) {
    if (!this.revealed) this.revealed = {};
    if (this.revealed[id]) return;
    this.revealed[id] = true;
    for (const b of this.breakables) if (b.secret === id && !b.dead) { b.dead = true; this.bkGrid.delete(b.ty * this.nav.proc.tw + b.tx); }
    for (const b of this.breakables) if (b.secret === id) { this.emit('fx', { kind: 'shards', x: b.x, y: b.y - 14, color: '#8a8a96' }); this.emit('fx', { kind: 'dust', x: b.x, y: b.y }); }
    this.updateDyn();
    this.emit('shake', { power: 5 }); this.emit('sfx', { name: 'rumble' });
    this.emit('banner', { text: SA.T('Тайный проход!'), sub: SA.T('За стеной — тайник') });
    const m = this.dungeon && this.dungeon.map && this.dungeon.map.find((r) => r.id === id); if (m) m.revealed = true;
    this.profile.stats.secrets = (this.profile.stats.secrets || 0) + 1;
  };
  // Взрыв бочки: огонь по кругу (враги ×2,4 от силы героя, герои — 12% здоровья), цепь соседних бочек, горящая земля.
  P.explodeBarrel = function (b) {
    b.dead = true; this.bkGrid.delete(b.ty * this.nav.proc.tw + b.tx); this.updateDyn();
    const R = 80, x = b.x, y = b.y, h = this.player;
    this.emit('fx', { kind: 'quake', x, y, r: R, color: '#ff8a2a' });
    this.emit('fx', { kind: 'nova', x, y: y - 6, r: R, color: '#ffb13b' });
    this.emit('fx', { kind: 'hit', x, y: y - 12, a: 0, color: '#ff8a2a', big: true, el: 'fire' });
    this.emit('fx', { kind: 'shards', x, y: y - 10, color: '#8a2a1a' });
    this.emit('shake', { power: 7 }); this.emit('sfx', { name: 'boom' });
    this.hitStop = Math.max(this.hitStop, 0.06);
    let kills = 0;
    for (const e of this.enemiesIn(x, y, R)) {
      this.hitEnemy(e, 2.4, { ignoreFront: true, noUlt: true, kb: 26, el: 'fire' }, h);
      this.trueDamage(e, e.maxHp * (e.isBoss ? 0.04 : e.elite ? 0.2 : 0.35));   // бочка опасна на любом этаже
      if (e.dead) kills++;
    }
    if (kills) this.profile.stats.barrelKills = (this.profile.stats.barrelKills || 0) + kills;
    for (const hh of this.heroes) if (!hh.down && U.dist(hh.x, hh.y, x, y) < R * 0.8) this.damageHero(hh, hh.maxHp * 0.12, { el: 'fire' });
    this.breakIn(x, y, R);
    this.addHazard({ owner: 'player', src: h, shape: { kind: 'circle', x, y, r: R * 0.55 }, t: 0, active: 2.2, persist: true, tick: 0.5, tickT: 0.3, mult: 0.25, color: 'fire' });
    this.addDecal(x, y, 'scorch', '#2a1a14', R * 0.8);
  };
  // Урон без формул героя (взрыв бочки и т. п.): сразу по здоровью, с числом урона.
  P.trueDamage = function (e, v) {
    if (e.dead || e.invuln > 0) return;
    v = Math.max(1, Math.round(v)); e.hp -= v; e.hurt = 0.12;
    this.emit('dmg', { x: e.x, y: e.y - e.h, v, color: '#ffb13b' });
    if (e.hp <= 0) this.killEnemy(e);
  };
  // Всё разрушаемое в круге: предметы ломаются, взрывные бочки загораются (цепь).
  P.breakIn = function (x, y, R) {
    for (const b of this.breakables) {
      if (b.dead || U.dist(b.x, b.y, x, y) > R + 10) continue;
      if (b.type === 'xbarrel') { if (!(b.fuse > 0)) b.fuse = 0.2; } else this.breakProp(b);
    }
  };
  P.shieldedBy = function (e) {
    for (const o of this.enemies) if (o !== e && !o.dead && !o.spawnT && o.def && o.def.traits && o.def.traits.includes('shieldwall') && U.dist2(o.x, o.y, e.x, e.y) < 100 * 100) return o;
    return null;
  };
  // Бомбы подрывников: через 0,9 с взрыв — ранит героев и врагов рядом, ломает ящики.
  P.updateBombs = function (dt) {
    for (const b of this.bombs) {
      if ((b.t -= dt) > 0) continue;
      b.done = true;
      this.emit('fx', { kind: 'quake', x: b.x, y: b.y, r: 58, color: '#ff8a2a' }); this.emit('fx', { kind: 'nova', x: b.x, y: b.y - 4, r: 58, color: '#ffb13b' });
      this.emit('shake', { power: 4 }); this.emit('sfx', { name: 'boom' });
      for (const h of this.heroes) if (!h.down && U.dist(h.x, h.y, b.x, b.y) < 60) this.damageHero(h, b.dmg, { el: 'fire' });
      for (const e of this.enemiesIn(b.x, b.y, 58)) this.trueDamage(e, e.maxHp * (e.isBoss ? 0.02 : 0.2));
      this.breakIn(b.x, b.y, 58);
      this.addDecal(b.x, b.y, 'scorch', '#2a1a14', 40);
    }
    this.bombs = this.bombs.filter((b) => !b.done);
  };
  P.updateBreakables = function (dt) {
    for (const b of this.breakables) {
      if (b.dead) continue;
      if (b.hitT > 0) b.hitT -= dt;
      if (b.fuse > 0 && (b.fuse -= dt) <= 0) this.explodeBarrel(b);
    }
  };
  // След на полу до конца уровня: пятно от врага, подпалина взрыва, обломки ящика.
  P.addDecal = function (x, y, kind, color, r) {
    this.decals.push({ x, y, kind, color, r: r || 14, rot: Math.random() * U.TAU, seed: (Math.random() * 4) | 0 });
    if (this.decals.length > 160) this.decals.shift();
  };

  World.PLAYER_R = PLAYER_R;
  World.ULT_MAX = ULT_MAX;
  World.STAMINA_MAX = STAMINA_MAX;
  World.REVIVE_TIME = REVIVE_TIME;
  return World;
})();
