// Верхний уровень: профиль, переходы хаб ↔ данж, обработка событий мира для UI.
SA.Game = (function () {
  const U = SA.U;

  // dx, dy — смещение от опорной точки хаба (для NPC без своей точки на карте), в пикселях карты
  // lp — точка процедурного лобби (SA.ProcGen.lobby), counter — стоит за прилавком (подойти можно лишь к прилавку)
  // where — где стоит NPC: 'lobby' (здание: зал, кузница, лавка) или 'town' (город — там идут задания)
  const NPCS = [
    { id: 'merchant', name: SA.T('Торговец'), role: SA.T('Оружие и броня'), sprite: 'npc_merchant', point: 'merchant', action: 'shop', counter: true, where: 'lobby' },
    { id: 'smith', name: SA.T('Кузнец'), role: SA.T('Крафт и улучшение'), sprite: 'npc_smith', point: 'smith', action: 'smith', counter: true, where: 'lobby' },
    { id: 'quest', name: SA.T('Наставник'), role: SA.T('Герои и навыки'), sprite: 'npc_mentor', point: 'quest', action: 'heroes', where: 'lobby' },
    { id: 'storage', name: SA.T('Хранитель склада'), role: SA.T('Снаряжение и склад'), sprite: 'npc_keeper', point: 'storage', action: 'gear', where: 'town' },
    { id: 'grocer', name: SA.T('Лавочница'), role: SA.T('Зелья и корм'), sprite: 'npc_grocer', point: 'merchant', dx: -62, dy: 34, lp: 'grocer', action: 'grocer', counter: true, where: 'lobby' },
    { id: 'kennel', name: SA.T('Питомник'), role: SA.T('Питомцы'), sprite: 'npc_smith', point: 'smith', dx: 62, dy: 34, lp: 'kennel', action: 'pets', tint: 'hue-rotate(200deg)', where: 'town' },
    { id: 'stylist', name: SA.T('Стилист'), role: SA.T('Гардероб и скины'), sprite: 'npc_mentor', point: 'quest', dx: -10, dy: 62, lp: 'stylist', action: 'wardrobe', tint: 'hue-rotate(290deg)', where: 'town' },
    { id: 'board', name: SA.T('Доска заданий'), role: SA.T('Задания хаба'), sprite: 'npc_keeper', point: 'storage', dx: 10, dy: 62, lp: 'board', action: 'quests', tint: 'hue-rotate(60deg)', mark: true, where: 'lobby' },
  ];
  // Карты: процедурные (компактные комнаты, лобби-зал) или старые нарисованные карты.
  const CLASSIC_MAPS = false;

  function Game(data, storage, ui) {
    this.D = data; this.storage = storage; this.ui = ui;
    SA.Profile.init(data); SA.Combat.init(data);
    this.profile = SA.Profile.load(storage);
    this.navCache = {};
    this.world = null;
    this.scene = 'title';
    this.saveTimer = 0;
  }
  const P = Game.prototype;

  P.nav = function (map) {
    // каждый заход — свежая копия сетки (барьеры и reach зависят от уровня)
    return new SA.NavGrid(this.D.nav[map]);
  };
  // true — записано. Не записалось — интерфейс говорит об этом один раз, пока сохранение снова не заработает (saveBad).
  P.save = function () {
    const ok = SA.Profile.save(this.profile, this.storage);
    if (ok) this.saveBad = false;
    else if (!this.saveBad) { this.saveBad = true; if (this.ui.saveFailed) this.ui.saveFailed(); }
    return ok;
  };

  // NPC на нарисованной карте: опорная точка + смещение (в пикселях карты), на ближайшей достижимой клетке.
  function placeOnMap(nav, n) {
    const base = nav.points[n.point], s = nav.scale;
    return n.dx === undefined ? base : (nav.nearestFree(base[0] + n.dx * s, base[1] + n.dy * s, 14, 60, (x, y) => nav.isReach(x, y)) || base);
  }
  const npcObj = (n, pt, reach) => ({ kind: 'npc', id: n.id, name: n.name, role: n.role, sprite: n.sprite, action: n.action, x: pt[0], y: pt[1], dir: 'down', filter: n.tint || null, mark: !!n.mark, reach: reach || 0 });

  // Что написано на табличках лобби: заголовок — надпись указателя, текст — что там и зачем.
  const SIGN_INFO = {
    forge: SA.T('Кузнец создаёт оружие из материалов, улучшает его (+1, +2…), меняет добавки, разбирает ненужное и сливает два оружия одной редкости в одно получше. Материалы падают с врагов на этажах.'),
    shop: SA.T('Торговец продаёт оружие и броню открытых этажей и покупает то, что вам не нужно. Рядом лавочница: зелья лечения и корм для питомцев.'),
    town: SA.T('Ворота в город «Небесная арка»: хранитель склада, питомник, стилист с гардеробом, кристалл перемещения и собор. Задания хаба часто ведут туда.'),
    garden: SA.T('Сад: сажайте семена из данжей в грядки и поливайте — со временем вырастут материалы и плоды. Новые грядки покупаются за монеты.'),
    stable: SA.T('Конюшня: маунты быстрее героя и принимают часть ударов на себя. Купите маунта, выберите его — и он будет ждать вас во дворе и у входа в данж.'),
  };
  // Лобби: зал с героями и кристаллом, кузница, лавка; ворота ведут в город. opts.from = 'town' — вход через ворота.
  P.startHub = function (opts) {
    opts = opts || {};
    const fest = SA.Profile.festSync(this.profile);   // идёт ли праздник: украшения, лавка и частицы в лобби
    const nav = CLASSIC_MAPS ? this.nav('hub') : new SA.NavGrid(SA.ProcGen.lobby({ season: fest ? fest.id : null, town: !SA.Guide || SA.Guide.open(this.profile, 'town') }));
    const lobby = !!nav.proc;
    const spawn = opts.from === 'town' && nav.points.fromTown ? nav.points.fromTown : nav.points.spawn;
    const w = new SA.World({ data: this.D, profile: this.profile, nav, kind: 'hub', spawn });
    w.hubScene = lobby ? 'lobby' : 'town';
    w.season = lobby ? fest : null;
    w.player.face = -Math.PI / 2; w.player.dir = 'up';
    for (const n of NPCS) {
      if (lobby && n.where !== 'lobby') continue;
      w.npcs.push(npcObj(n, lobby ? nav.points[n.lp || n.point] : placeOnMap(nav, n), lobby && n.counter ? 86 : 0));
    }
    const c = nav.points.crystal;
    w.npcs.push({ kind: 'npc', id: 'crystal', name: SA.T('Кристалл перемещения'), role: SA.T('Выбор данжа и пати'), action: 'crystal', x: c[0], y: c[1] + (lobby ? 6 : 26 * nav.scale), crystal: true, body: lobby });
    // алтарь платных сундуков (тестовая валюта zCoin) — на проходимой клетке у площади кристалла
    const ap = nav.points.altar || [c[0] - 150 * nav.scale, c[1] + 10 * nav.scale];
    const asafe = nav.nearestFree(ap[0], ap[1], 18, 60) || [c[0], c[1]];
    w.npcs.push({ kind: 'npc', id: 'altar', name: SA.T('Алтарь сундуков'), role: SA.T('Премиальный сундук (zCoin)'), action: 'chests', x: asafe[0], y: asafe[1], altar: true });
    if (lobby) {
      // автомат удачи: призы за монеты
      if (nav.points.luck) { const lp = nav.points.luck; w.npcs.push({ kind: 'npc', id: 'luck', station: 'ev_slots', event: 'luck', action: 'luck', name: SA.T('Автомат удачи'), role: SA.T('Призы за монеты'), x: lp[0], y: lp[1] + 14, reach: 64 }); }
      // праздничная лавка: маунт, скин и припасы за жетоны праздника
      if (fest && nav.points.fest) {
        const fp = nav.points.fest;
        w.npcs.push({ kind: 'npc', id: 'fest', station: 'fest_' + fest.id, action: 'fest', name: SA.T(fest.def.name), role: SA.T('Праздничная лавка: ') + SA.T(fest.def.tokenName), x: fp[0], y: fp[1] + 14, reach: 64 });
        if (!this.festShown) { this.festShown = true; w.after(1.4, () => w.emit('banner', { text: SA.T(fest.def.name), sub: SA.T('Праздник! Жетоны выпадают в данжах — обмен в праздничной лавке') })); }
      }
      // конюшня: купить и выбрать маунта; выбранный стоит во дворе — можно прокатиться
      if (nav.points.stable) { const sp = nav.points.stable; w.npcs.push({ kind: 'npc', id: 'stable', station: 'stablepost', action: 'stable', name: SA.T('Конюшня'), role: SA.T('Маунты: купить и выбрать'), x: sp[0], y: sp[1] + 14, reach: 60 }); }
      if (nav.points.mountYard && this.profile.mounts.active) w.spawnMount(this.profile.mounts.active, nav.points.mountYard[0], nav.points.mountYard[1]);
      // оранжерея: грядки сада (посадить, полить, собрать урожай)
      if (nav.plots) nav.plots.forEach((pt, i) => w.npcs.push({ kind: 'npc', id: 'plot' + i, plot: i, action: 'garden', name: SA.T('Грядка'), role: SA.T('Сад'), x: pt[0], y: pt[1] + 8, reach: 46 }));
      // ворота в город — в конце южного коридора
      const d = nav.points.townDoor;
      w.npcs.push({ kind: 'npc', id: 'townDoor', door: true, to: 'town', name: SA.T('Ворота в город'), role: SA.T('Жители и задания'), x: d[0], y: d[1] + 10, reach: 64 });
      // все герои стоят на постаментах — подойти и открыть карточку (купить, выбрать, навыки)
      let i = 0;
      for (const id of this.D.heroOrder) {
        const h = this.D.heroes[id];
        if (id === this.profile.activeHero || !h.art || i >= nav.heroSpots.length) continue;
        const sp = nav.heroSpots[i++], owned = this.profile.ownedHeroes.includes(id);
        w.npcs.push({
          kind: 'npc', id: 'hero_' + id, heroId: id, name: h.name, role: owned ? SA.T('Выбрать героя') : SA.T('Купить героя'), sprite: h.sprite, action: 'hero',
          x: sp[0], y: sp[1], dir: 'down', filter: owned ? null : 'brightness(0.12) saturate(0)', pedestal: true, locked: !owned, h: 52,
        });
      }
    }
    // таблички-указатели: подойти и «прочитать» — что там и зачем (окно ui.showInfo)
    if (lobby) for (const d of nav.proc.deco) if (d.type === 'sign' && d.info && SIGN_INFO[d.info]) {
      const T = nav.proc.T;
      w.npcs.push({ kind: 'npc', id: 'sign_' + d.info, sign: d.info, name: d.text, role: SA.T('Прочитать табличку'), x: (d.tx + 0.5) * T, y: (d.ty + 1) * T + 8, reach: 58 });
    }
    // хаб раскрывается по мере прогресса: то, что игроку ещё рано, в лобби не стоит (SA.Guide)
    if (SA.Guide) w.npcs = w.npcs.filter((n) => SA.Guide.npcOpen(this.profile, n));
    SA.Quests.refresh(this.profile);
    SA.Quests.build(w, this.profile);
    this.world = w; this.scene = 'hub';
    this.save();
    this.ui.onScene('hub', w);
    // первый вход: бот обходит лобби и показывает первый бой (SA.Tour; можно пропустить)
    if (SA.Tour && lobby && !this.tour && !this.coop && SA.Tour.want(this.profile)) SA.Tour.start(this, w);
  };

  // Город «Небесная арка» (нарисованная карта): склад, питомник, стилист, площадь с кристаллом — здесь идут задания.
  P.startTown = function () {
    const nav = CLASSIC_MAPS ? this.nav('hub') : new SA.NavGrid(SA.ProcGen.town());   // город клетками: проходимость совпадает с рисунком
    const sp = nav.points.spawn;
    const w = new SA.World({ data: this.D, profile: this.profile, nav, kind: 'hub', spawn: sp });
    w.hubScene = 'town';
    w.player.face = -Math.PI / 2; w.player.dir = 'up';
    for (const n of NPCS) if (n.where === 'town') w.npcs.push(npcObj(n, placeOnMap(nav, n)));
    const c = nav.points.crystal;
    w.npcs.push({ kind: 'npc', id: 'crystal', name: SA.T('Кристалл перемещения'), role: SA.T('Выбор данжа и пати'), action: 'crystal', x: c[0], y: c[1] + 26 * nav.scale, crystal: true, body: !!nav.proc });   // город клетками: кристалл рисуется сам (на старой карте он часть рисунка)
    // ворота обратно в лобби — у входа в город
    const d = nav.nearestFree(sp[0], sp[1] + 46 * nav.scale, 12, 40, (x, y) => nav.isReach(x, y)) || sp;
    w.npcs.push({ kind: 'npc', id: 'lobbyDoor', door: true, to: 'lobby', name: SA.T('Вход в лобби'), role: SA.T('Зал героев, кузница, лавка'), x: d[0], y: d[1], reach: 64 });
    // собор на севере площади: пока закрыт — «Скоро открытие»
    const cp = nav.points.church || [768 * nav.scale, 282 * nav.scale];
    const ch = nav.nearestFree(cp[0], cp[1], 12, 40, (x, y) => nav.isReach(x, y));
    if (ch) w.npcs.push({ kind: 'npc', id: 'church', soon: true, name: SA.T('Собор'), role: SA.T('Скоро открытие'), x: ch[0], y: ch[1], reach: 70 });
    SA.Quests.refresh(this.profile);
    SA.Quests.build(w, this.profile);
    this.world = w; this.scene = 'hub';
    this.save();
    this.ui.onScene('hub', w);
  };
  // Переход через ворота: лобби ↔ город (груз и прогресс задания хранятся в профиле).
  P.goScene = function (to) {
    if (CLASSIC_MAPS) return;
    if (to === 'town') this.startTown(); else this.startHub({ from: 'town' });
    this.world.emit('sfx', { name: 'door' });
  };

  // Общий запуск данжа. o: {mode, tier, hardened, seed, weather, tide, randomEl, affixRate, stashRooms, depth, bosses, baseLevelId}
  // Процедурная карта уровня: 3–5 боевых комнат (по сложности уровня), автомат с оружием, переплавильня,
  // иногда тайник; в Бездне комнат больше. Одинаковый seed — одинаковая карта.
  P.procNav = function (L, o, seed) {
    const rng = new U.RNG(seed * 7 + 3);
    const combat = o.mode === 'abyss' ? 6 : o.mode === 'rush' ? 1 : U.clamp((L.rooms ? L.rooms.length : 2) + 1, 3, 5);
    const specials = o.mode === 'rush' ? [] : ['shop', 'forge'];
    if (o.mode !== 'rush' && ((o.stashRooms && o.stashRooms.length) || rng.chance(0.4))) specials.push('chest');
    // статуя богини, странствующий торговец, испытание — не на каждом уровне (в Бездне и «Только боссы» — нет).
    // Статуя и событие (путник, гадалка, алхимик, автомат) — не больше одного на уровень и примерно на каждом третьем.
    if (o.mode !== 'abyss' && o.mode !== 'rush') {
      const shrine = rng.next();
      if (shrine < 0.16) specials.push('statue');
      if (rng.chance(0.35)) specials.push('merchant');
      if (rng.chance(0.45)) specials.push('trial');
      if (rng.chance(0.35)) specials.push('secret');
      if (shrine >= 0.16 && shrine < 0.34) specials.push('event');
      if (rng.chance(0.3)) specials.push('camp');
      if (rng.chance(0.3)) specials.push('stable');
    }
    return new SA.NavGrid(SA.ProcGen.dungeon({ seed, combat, specials, floor: L.floor, level: o.baseLevelId || L.id }));
  };

  P.enterDungeon = function (L, o) {
    o = o || {};
    // кооператив: у хозяина и гостей одинаковый seed — одна и та же карта, станции, ящики и ловушки
    const coopHost = !!(this.coop && this.coop.role === 'host' && this.coop.inRun), coop = coopHost || !!o.coopGuest;
    if (coop && !o.seed) o.seed = (Date.now() % 1000000) + 1;
    const nav = CLASSIC_MAPS ? this.nav(L.map) : this.procNav(L, o, o.mapSeed || o.seed || ((Date.now() % 1000000) + 1));
    const spawn = nav.proc ? null : typeof L.start === 'string' ? (nav.points[L.start] || (nav.rooms.find((r) => r.id === L.start) || {})) : L.start;
    // [x,y] в levels.json — пиксели картинки карты; переводим в мир
    const sp = Array.isArray(spawn) ? [spawn[0] * nav.scale, spawn[1] * nav.scale] : spawn && spawn.x !== undefined ? [spawn.x, spawn.y] : nav.start;
    const safe = nav.nearestFree(sp[0], sp[1], SA.World.PLAYER_R, 40) || nav.start;
    const S = this.D.sys, tier = o.tier || 1, H = o.hardened ? S.hardened : { hp: 1, dmg: 1, reward: 1 };
    const mod = {
      hp: (1 + S.tiers.hp * (tier - 1)) * H.hp, dmg: (1 + S.tiers.dmg * (tier - 1)) * H.dmg, reward: (1 + S.tiers.reward * (tier - 1)) * H.reward,
    };
    const w = new SA.World({ data: this.D, profile: this.profile, nav, kind: 'dungeon', level: L, spawn: safe, party: coop ? [] : SA.Profile.partyList(this.profile), seed: o.seed, mod, coop });
    w.mode = o.mode || 'story'; w.tier = tier; w.hardened = !!o.hardened; w.seed = o.seed || null; w.baseLevelId = o.baseLevelId || null;
    w.randomEl = !!o.randomEl;
    w.season = SA.Profile.festSync(this.profile);   // во время праздника враги и сундуки дают жетоны
    w.affixRate = o.affixRate || (o.hardened ? 0.5 : 0);
    if (o.weather) SA.Modes.setWeather(w, o.weather, o.tide);
    else if (w.mode === 'story') SA.Modes.startWeather(w, L.floor);   // сюжет: погода этажа, меняется по ходу уровня
    if (this.profile.quests.active && this.profile.quests.active.id !== 'q_moon') this.profile.quests.active = null;
    w.dungeon = new SA.Dungeon(w, { mode: w.mode, stashRooms: o.stashRooms, depth: o.depth, bosses: o.bosses });
    if (o.bless) { w.bless = o.bless; w.blessCount = o.blessCount; w.applyBless(); }
    if (o.hpFrac) w.player.hp = Math.max(1, Math.round(w.player.maxHp * o.hpFrac));
    const am = this.profile.mounts.active;   // свой маунт ждёт у входа на каждый уровень
    if (am && this.D.sys.mounts[am] && !o.coopGuest) w.spawnMount(am, w.player.x + 34, w.player.y + 8, { own: true });
    if (o.coopGuest) w.coopGuest = true;
    else {
      if (!this.profile.runBackup) SA.Profile.startRun(this.profile);
      this.profile.stats.runs++;
    }
    this.world = w; this.scene = 'dungeon';
    this.ui.onScene('dungeon', w);
    if (coopHost) { w.coopHost = this.coop; this.coop.onHostWorld(w, L, o); }
    return w;
  };

  // ---------- кооператив ----------
  // Хозяин: забег начинается обычным путём, герои гостей добавляются в enterDungeon (SA.Coop.onHostWorld).
  P.startCoopRun = function (spec) {
    if (spec.mode === 'rift') return this.startRift();
    return this.startLevel(spec.lid, { tier: 1 });
  };
  // Гость: тот же уровень с тем же seed, но мир не считается — его заполняют снимки хозяина.
  P.enterCoopGuest = function (L, o) {
    if (this.ui.boss !== undefined) this.ui.boss = null;
    const w = this.enterDungeon(L, Object.assign({}, o, { coopGuest: true }));
    w.paused = false;
    return w;
  };
  // Гость: итог забега от хозяина — победа даёт монеты, опыт и материалы, поражение — только опыт.
  P.coopGuestEnd = function (d) {
    const pr = this.profile, P_ = SA.Profile, win = d.reason === 'win';
    const coins = win ? Math.max(0, Math.round(+d.coins || 0)) : 0, xp = Math.max(0, Math.round(+d.xp || 0));
    pr.coins += coins;
    if (xp) P_.addXP(pr, xp, pr.activeHero);
    if (win) for (const id in d.items || {}) { const k = P_.itemKind(id); if (k && k !== 'weapon' && k !== 'armor' && k !== 'pickup') P_.addItem(pr, id, Math.min(99, Math.max(0, +d.items[id] || 0))); }
    pr.stats.coopRuns = (pr.stats.coopRuns || 0) + 1;
    this.save();
    this.startHub();
    if (this.ui.banner) this.ui.banner(win ? SA.T('Кооп-забег пройден!') : SA.T('Кооп-забег окончен'), (coins ? '+' + coins + ' ◉ · ' : '') + '+' + xp + SA.T(' опыта'));
  };

  // Состояние героя между уровнями одного забега: здоровье, броня, ульта, статистика.
  P.runCarry = function () {
    const w = this.world, p = w.player;
    this.profile.stats.playTime += w.runStats.time;
    const mercs = w.heroes.filter((h) => h.merc && !h.down).map((h) => ({ id: h.id, lvl: h.mercLvl, hp: h.hp / h.maxHp }));   // наёмники идут дальше
    const mount = p.mount ? { id: p.mount.id, hp: p.mount.hp } : null;   // и маунт, на котором герой сидит
    return { hpFrac: Math.max(0.05, p.hp / p.maxHp), armor: p.armor, ult: p.ult, runStats: w.runStats, tier: w.tier, hardened: w.hardened, bless: w.bless, blessCount: w.blessCount, mercs, mount };
  };
  P.applyCarry = function (w, c) {
    if (!c) return;
    w.player.hp = Math.max(1, Math.round(w.player.maxHp * c.hpFrac));
    w.player.armor = Math.min(w.player.maxArmor, c.armor);
    w.player.ult = c.ult;
    w.runStats = Object.assign(c.runStats, { time: c.runStats.time });
    // благословения действуют до конца забега
    if (c.bless) { w.bless = Object.assign({}, c.bless); w.blessCount = Object.assign({}, c.blessCount || {}); w.applyBless(); }
    for (const m of c.mercs || []) w.addMerc(m.id, m.lvl, m.hp);
    if (c.mount) {
      w.mounts = w.mounts.filter((m) => !(m.own && m.id === c.mount.id));   // свой такой же у входа не нужен
      const m = w.spawnMount(c.mount.id, w.player.x, w.player.y);
      if (m) { m.hp = c.mount.hp; w.mountUp(w.player, m); }
    }
  };
  // Следующий уровень забега: без выхода в хаб, найденное остаётся «находкой».
  P.nextLevel = function (lid) {
    const c = this.runCarry();
    const err = this.startLevel(lid, { tier: Math.min(c.tier || 1, SA.Profile.tierOpen(this.profile, lid)), hardened: c.hardened, carry: c });
    if (err) this.leaveDungeon('win');
  };
  // После босса 5.5 забег продолжается в Бездне.
  P.runToAbyss = function () {
    const c = this.runCarry();
    this.startAbyss({ depth: 1, block: 0, seed: (Date.now() % 1000000) + 1, bless: {}, blessCount: {}, hpFrac: c.hpFrac });
    this.applyCarry(this.world, Object.assign(c, { hpFrac: c.hpFrac }));
  };

  // Уровень сюжета. opts: {tier, hardened, carry}
  P.startLevel = function (lid, opts) {
    opts = opts || {};
    const L = this.D.levels[lid];
    if (!SA.Profile.isUnlocked(this.profile, lid)) return SA.T('Уровень закрыт');
    const tier = opts.tier || 1;
    if (tier > SA.Profile.tierOpen(this.profile, lid)) return SA.T('Ступень ещё закрыта');
    const w = this.enterDungeon(L, { mode: 'story', tier, hardened: opts.hardened });
    this.applyCarry(w, opts.carry);
    w.emit('banner', { text: L.name, sub: SA.T('Этаж ') + L.floor + ' · ' + L.floorName + SA.T(' · ур. ') + L.lvl + (tier > 1 ? SA.T(' · ступень ') + tier : '') + (opts.hardened ? SA.T(' · усиленный') : '') });
    if (L.id === '1.1' && (!this.profile.tutorialDone || (SA.Guide && !SA.Guide.stepDone(this.profile, 'pickup')))) this.tutorial(w);
    // выбор 1 из 3 благословений: в начале забега (x.1) и после мини-босса (x.4)
    const n = +String(L.id).split('.')[1];
    if (n === 1 || n === 4) {
      // первый забег: окно выбора не перебивает обучение — ждёт основ управления и конца боя
      const first = !!SA.Guide && n === 1 && !SA.Guide.basicsDone(this.profile);
      const offer = () => {
        if (!w.dungeon || this.world !== w) return;
        if (first && !w.dungeon.finished && (w.dungeon.active || !SA.Guide.basicsDone(this.profile))) { w.after(1.5, offer); return; }
        if (!w.dungeon.active) w.dungeon.offerBlessing(n === 1 ? SA.T('Начало забега') : SA.T('Середина этажа'));
      };
      w.after(1.6, offer);
    }
    return null;
  };

  // Первый забег. Обучение идёт по действиям игрока (SA.Guide, показ — src/ui/guide.js), а не по таймеру;
  // у входа лежит второе оружие другого класса — на нём учат подбирать и менять.
  P.tutorial = function (w) {
    this.profile.tutorialDone = true;
    if (!SA.Guide || SA.Guide.stepDone(this.profile, 'pickup')) return;
    const W = this.D.weapons, p = w.player, own = W[p.weapon.id].cls;
    const pick = (cls) => Object.keys(W).find((k) => W[k].floor === 1 && W[k].rarity === 'common' && (cls ? W[k].cls === cls : W[k].cls !== own));
    const id = (own !== 'bow' && pick('bow')) || pick();
    if (id) w.dropWeapon(p.x + 64, p.y + 10, id);
  };

  P.startRift = function (seed) {
    const s = seed || (Date.now() % 1000000) + 1;
    const R = SA.Modes.makeRift(this.D, this.profile, s);
    const w = this.enterDungeon(R.level, Object.assign({}, R, { baseLevelId: R.baseId, level: undefined }));
    const We = this.D.sys.weather[R.weather];
    w.emit('banner', { text: SA.T('Случайный разлом'), sub: R.level.name + ' · ' + We.name + SA.T(' · прилив: ') + this.D.elements[R.tide].name });
    w.after(2.6, () => w.emit('msg', { text: We.desc }));
    return null;
  };

  // Испытание дня: разлом с номером дня и двумя условиями дня — весь день у игрока одинаковые уровень и условия.
  const DAILY_MODS = [
    { id: 'elite', name: 'Элитный день', desc: 'у большинства врагов особые свойства' },
    { id: 'tough', name: 'Крепкие враги', desc: 'здоровье врагов ×1,4, награда ×1,3' },
    { id: 'fury', name: 'Ярость', desc: 'урон врагов ×1,3, награда ×1,2' },
    { id: 'gold', name: 'Золотой день', desc: 'награда ×2' },
    { id: 'storm', name: 'Буря стихий', desc: 'стихии врагов перемешаны' },
  ];
  P.dailyInfo = function () {
    const d = new Date(), key = d.getFullYear() * 10000 + (d.getMonth() + 1) * 100 + d.getDate();
    const rng = new U.RNG(key * 13 + 5), pool = DAILY_MODS.slice(), mods = [];
    for (let i = 0; i < 2; i++) mods.push(pool.splice(rng.int(0, pool.length - 1), 1)[0]);
    return { key, seed: (key % 1000000) + 7, mods };
  };
  // Испытание недели: уровень на всю неделю, условия выбирает игрок — каждое повышает награду.
  const WEEKLY_MODS = [
    { id: 'hp', name: 'Крепкие враги', desc: 'здоровье врагов ×1,5', pct: 30 },
    { id: 'dmg', name: 'Свирепые враги', desc: 'урон врагов ×1,4', pct: 30 },
    { id: 'elite', name: 'Элитный отряд', desc: 'особые свойства у 80% врагов', pct: 25 },
    { id: 'dark', name: 'Вечная ночь', desc: 'все боевые комнаты тёмные', pct: 20 },
    { id: 'nopot', name: 'Без зелий', desc: 'зелья пить нельзя', pct: 35 },
    { id: 'glass', name: 'Хрупкость', desc: 'здоровье героя −30%', pct: 30 },
    { id: 'speed', name: 'Спешка', desc: 'враги быстрее на 25%', pct: 20 },
  ];
  P.WEEKLY_MODS = WEEKLY_MODS;
  P.weekInfo = function () {
    const d = new Date(), t = new Date(Date.UTC(d.getFullYear(), d.getMonth(), d.getDate()));
    t.setUTCDate(t.getUTCDate() + 4 - (t.getUTCDay() || 7));   // неделя по ISO: четверг этой недели
    const y0 = new Date(Date.UTC(t.getUTCFullYear(), 0, 1)), wk = Math.ceil(((t - y0) / 86400000 + 1) / 7);
    const key = t.getUTCFullYear() * 100 + wk;
    return { key, seed: (key % 1000000) * 3 + 11 };
  };
  P.startWeekly = function (ids) {
    const wi = this.weekInfo(), R = SA.Modes.makeRift(this.D, this.profile, wi.seed);
    const mods = WEEKLY_MODS.filter((m) => (ids || []).includes(m.id)), pct = mods.reduce((s, m) => s + m.pct, 0);
    const w = this.enterDungeon(R.level, Object.assign({}, R, { baseLevelId: R.baseId, level: undefined }));
    w.weekly = { key: wi.key, pct, mods: mods.map((m) => m.id) };
    w.mod.reward *= 1 + pct / 100;
    for (const m of mods) {
      if (m.id === 'hp') w.mod.hp *= 1.5;
      if (m.id === 'dmg') w.mod.dmg *= 1.4;
      if (m.id === 'elite') { w.affixRate = 1; w.affixCap = 0.8; }
      if (m.id === 'dark') w.allDark = true;
      if (m.id === 'nopot') w.noPotions = true;
      if (m.id === 'glass') { w.hpCap = 0.7; w.refreshPlayerStats(); }
      if (m.id === 'speed') w.enemySpeed = 1.25;
    }
    w.emit('banner', { text: SA.T('Испытание недели'), sub: R.level.name + (mods.length ? ' · +' + pct + SA.T('% к награде') : '') });
    return null;
  };
  P.startDaily = function () {
    const di = this.dailyInfo(), R = SA.Modes.makeRift(this.D, this.profile, di.seed);
    const w = this.enterDungeon(R.level, Object.assign({}, R, { baseLevelId: R.baseId, level: undefined }));
    w.daily = di.key;
    for (const m of di.mods) {
      if (m.id === 'elite') { w.affixRate = 0.8; w.affixCap = 0.8; }
      if (m.id === 'tough') { w.mod.hp *= 1.4; w.mod.reward *= 1.3; }
      if (m.id === 'fury') { w.mod.dmg *= 1.3; w.mod.reward *= 1.2; }
      if (m.id === 'gold') w.mod.reward *= 2;
      if (m.id === 'storm') w.randomEl = true;
    }
    w.emit('banner', { text: SA.T('Испытание дня'), sub: R.level.name + ' · ' + di.mods.map((m) => SA.T(m.name)).join(' · ') });
    return null;
  };
  // «Только боссы»: до пяти боссов открытых уровней подряд, между боями — лечение; в конце — zCoin и редкое оружие.
  P.startBossRush = function (st) {
    const D = this.D;
    if (!st) {
      const pool = SA.Profile.unlockedLevels(this.profile).slice(), rng = new U.RNG((Date.now() % 1000000) + 3), list = [];
      while (list.length < 5 && pool.length) list.push(pool.splice(rng.int(0, pool.length - 1), 1)[0]);
      list.sort((a, b) => D.levels[a].lvl - D.levels[b].lvl);
      st = { list, idx: 0 };
    }
    const L = Object.assign({}, D.levels[st.list[st.idx]], { finale: 'boss' });
    const w = this.enterDungeon(L, { mode: 'rush', seed: (Date.now() % 1000000) + 11 });
    w.rush = st;
    w.emit('banner', { text: SA.T('Только боссы'), sub: SA.T('Бой ') + (st.idx + 1) + ' / ' + st.list.length + ' · ' + D.bosses[L.boss.id].name });
    return null;
  };
  P.nextRush = function () {
    const c = this.runCarry(), st = this.world.rush;
    this.startBossRush({ list: st.list, idx: st.idx + 1 });
    this.applyCarry(this.world, Object.assign(c, { hpFrac: Math.min(1, c.hpFrac + 0.4) }));
  };

  P.startAbyss = function (st) {
    st = st || { depth: 1, block: 0, seed: (Date.now() % 1000000) + 1, bless: {}, blessCount: {}, hpFrac: 1 };
    const B = SA.Modes.makeAbyssBlock(this.D, this.profile, st.seed + st.block * 7919);
    const w = this.enterDungeon(B.level, { mode: 'abyss', depth: st.depth, bosses: B.bosses, weather: B.weather, affixRate: 0.2, seed: st.seed, mapSeed: st.seed + st.block * 7919, bless: st.bless, blessCount: st.blessCount, hpFrac: st.hpFrac });
    w.abyss = st;
    w.emit('banner', { text: SA.T('Бездна кристалла'), sub: SA.T('Глубина ') + st.depth + ' · ' + this.D.sys.weather[B.weather].name });
    return null;
  };
  P.abyssDeeper = function () {
    const w = this.world, d = w.dungeon, st = w.abyss;
    this.startAbyss({ depth: d.depth, block: st.block + 1, seed: st.seed, bless: w.bless, blessCount: w.blessCount, hpFrac: w.player.hp / w.player.maxHp });
  };

  // Запись рекорда Бездны при любом завершении.
  P.recordAbyss = function (w) {
    const a = this.profile.abyss, d = w.dungeon.depth - 1;
    a.runs++;
    if (d > a.bestDepth || (d === a.bestDepth && (!a.bestTime || w.runStats.time < a.bestTime))) { a.bestDepth = d; a.bestTime = w.runStats.time; }
  };

  // reason: 'win' — успешный выход; 'dead' / 'leave' — правила поражения. nextId — сразу на следующий уровень.
  P.leaveDungeon = function (reason, nextId) {
    const w = this.world;
    if (w && w.coopGuest) { if (this.coop) this.coop.leave(); this.startHub(); return; }   // гость вышел сам — без награды
    if (w && w.kind === 'dungeon' && this.coop && this.coop.role === 'host' && this.coop.inRun) this.coop.hostEnd(reason, w);
    if (w && w.kind === 'dungeon') {
      this.profile.stats.playTime += w.runStats.time;
      if (w.mode === 'abyss') this.recordAbyss(w);
      const ok = reason === 'win';
      if (ok) this.profile.stats.runsWon = (this.profile.stats.runsWon || 0) + 1;
      const lost = ok ? [] : SA.Profile.tempWeapons(this.profile).map((i) => i.id);
      SA.Profile.endRun(this.profile, ok);
      this.ui.onRunEnd(reason, w.runStats, w.level, lost);
    }
    this.save();
    if (nextId && SA.Profile.isUnlocked(this.profile, nextId)) { const err = this.startLevel(nextId); if (!err) return; }
    this.startHub();
  };

  P.update = function (dt, input) {
    const w = this.world;
    if (!w) return;
    // тестовый режим «бесконечные деньги»: кошелёк всегда полон
    SA.Profile.applyDev(this.profile);
    // гость кооператива: мир не считается, а собирается из снимков хозяина
    if (this.coop && w.coopGuest) { this.ui.onEvents(this.coop.guestTick(w, dt, input)); return; }
    if (this.coop && this.coop.role === 'guest' && !this.coop.inRun) this.coop.idleTick(dt);
    if (this.tour) { const k = SA.Tour.speed(this), bot = SA.Tour.input(this, dt); if (bot) input = bot; dt *= k; }   // обучение-демо: героем ведёт бот
    w.update(dt, input);
    if (this.coop && this.coop.role === 'host' && this.coop.inRun && w.kind === 'dungeon') this.coop.hostTick(w, dt);
    if (!w.paused) SA.Quests.update(this, w, dt);
    // достижения: раз в 3 с — награда сразу, сообщение в интерфейсе
    if ((this.achT = (this.achT || 0) - dt) <= 0) {
      this.achT = 3;
      for (const a of SA.Profile.checkAchievements(this.profile)) if (this.ui.achievement) this.ui.achievement(a);
    }
    // Ошибка в одном событии не мешает остальным, а очередь очищается всегда: иначе то же событие
    // повторялось бы каждый кадр и игра зависала. Саму ошибку отдаём наверх (main.js её записывает, игра идёт дальше).
    let fail = null;
    for (const ev of w.events) { try { this.handle(ev); } catch (e) { fail = fail || e; } }
    try { this.ui.onEvents(w.events); } finally { w.events.length = 0; }
    if (fail) throw fail;
    this.saveTimer -= dt;
    if (this.saveTimer <= 0) { this.saveTimer = 30; this.save(); }
  };

  P.handle = function (ev) {
    const w = this.world;
    switch (ev.type) {
      case 'interact': {
        const o = ev.obj;
        if (o.kind === 'portal') {
          this.save();
          if (o.deeper) this.abyssDeeper();
          else if (o.rush) this.nextRush();
          else if (o.run && o.next) this.nextLevel(o.next);
          else if (o.run && o.abyss) this.runToAbyss();
          else this.leaveDungeon('win');
        } else if (o.kind === 'npc' && o.door) { this.save(); this.goScene(o.to); }
        else if (o.kind === 'npc' && o.sign) this.ui.showInfo(o.name, SIGN_INFO[o.sign]);
        else if (o.kind === 'npc' && o.soon) { if (this.ui.banner) this.ui.banner(o.name, SA.T('Скоро открытие — следите за обновлениями')); }
        else if (o.kind === 'npc') this.ui.openPanel(o.action, o);
        break;
      }
      case 'propDone': SA.Quests.onProp(this, w, ev.obj); break;
      case 'playerDead':
        this.profile.stats.deaths++;
        this.save();
        // поражение: короткая пауза на падение героя — и сразу в хаб; итог забега показывается уже там
        setTimeout(() => { if (this.world === w && this.scene === 'dungeon') this.leaveDungeon('dead'); }, 1400);
        break;
      case 'reward':
        this.save();
        this.ui.showReward(ev);
        break;
      case 'blessing': this.ui.showBlessing(ev); break;
      case 'levelUp':
        this.save();
        break;
    }
  };

  // Покупка zCoin: сначала выдача и сохранение, только потом заказ закрывается у магазина.
  // Не сохранилось — начисление снимается, заказ остаётся открытым (его выдаст restorePurchases), результат null.
  P.deliverOrder = function (order) {
    const zc = SA.Profile.applyPurchase(this.profile, order);
    if (!this.save()) { if (zc) SA.Profile.undoPurchase(this.profile, order.orderId); return null; }
    SA.Payments.finish(order.orderId);
    return zc;
  };
  P.buyPack = function (sku) {
    return SA.Payments.purchase(sku).then((r) => {
      if (r.status === 'ok') {
        const zc = this.deliverOrder(r);
        if (zc === null) { r.status = 'pending'; r.reason = 'save'; } else r.zc = zc;
      }
      return r;
    });
  };
  // Покупки, оплаченные, но не выданные (например, игра закрылась в момент оплаты). Возвращает начисленные zCoin.
  P.restorePurchases = function () {
    let zc = 0;
    for (const o of SA.Payments.pending()) zc += this.deliverOrder(o) || 0;
    return zc;
  };

  // Применить выбранную награду босса.
  P.claimReward = function (ev, opt) {
    const pr = this.profile, L = ev.level;
    if (opt.kind === 'item') {
      // оружие из награды в данже падает рядом с героем — берётся кнопкой атаки (находка до выхода с добычей)
      const w = this.world;
      if (this.D.weapons[opt.id] && w && w.kind === 'dungeon') w.dropLoot(w.player.x, w.player.y, 'item', opt.id, 1, opt.roll);
      else if (this.D.weapons[opt.id]) SA.Profile.addWeaponDrop(pr, opt.id, opt.roll, !!pr.runBackup, true);
      else if (ev.first && SA.Profile.itemKind(opt.id) !== 'armor') SA.Profile.addKeptStack(pr, opt.id, opt.n || 1);   // награда первой победы — разовая, не сгорает
      else SA.Profile.addItem(pr, opt.id, opt.n || 1);
    }
    if (opt.kind === 'skill' && !pr.ownedSkills.includes(opt.id)) pr.ownedSkills.push(opt.id);
    if (opt.coins) { if (ev.first) SA.Profile.addKeptCoins(pr, opt.coins); else pr.coins += opt.coins; }
    if (ev.first) pr.firstRewards[L.id] = true;
    this.save();
  };

  Game.NPCS = NPCS;
  Game.CLASSIC_MAPS = CLASSIC_MAPS;
  return Game;
})();
