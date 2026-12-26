// Модель сохранения игрока + экономика (покупка, продажа, крафт, улучшение, опыт).
// Хранилище подключается снаружи (SA.Storage в браузере, PlayerPrefs/файл в Unity).
SA.Profile = (function () {
  const U = SA.U;
  const SAVE_VERSION = 2;
  const KEY = 'skyarc2d_save';
  const INV_CAP = 40;

  let D = null; // игровые данные (SA.DATA)
  const init = (data) => { D = data; };

  function fresh() {
    const p = {
      saveVersion: SAVE_VERSION, createdAt: Date.now(), lastSaveAt: 0,
      coins: 0, zcoin: 0, shards: 0,
      activeHero: 'hunter', ownedHeroes: ['hunter'],
      heroProg: { hunter: { level: 1, xp: 0 } },
      items: [], stacks: { potion_s: 2 },
      equip: { weapon: null, armor: null, helmet: null },
      sets: [{ weapon: null, skill: null }, { weapon: null, skill: null }], activeSet: 0,
      ownedSkills: [], skillRanks: {},
      party: [], chestPity: {}, chestHistory: [], chestOpened: 0, purchases: [],
      cleared: {}, firstRewards: {}, bossPity: {}, tiers: {}, bestiary: {}, codex: {}, achieved: {}, daily: {}, weekly: {}, garden: { open: 3, plots: [{}, {}, {}, {}, {}, {}] }, talents: {}, ultSel: {}, mounts: { owned: [], active: null }, fest: { key: null, tokens: 0 }, netName: '',
      runBackup: null,
      pets: {}, activePet: null,
      quests: { day: '', done: {}, once: {}, active: null },
      skins: { owned: [], hero: {} },
      abyss: { bestDepth: 0, bestTime: 0, runs: 0 }, riftWins: 0,
      tutorialDone: false,
      stats: { kills: 0, deaths: 0, runs: 0, playTime: 0 },
      // devMoney — тестовый режим: монеты и zCoin не кончаются (включён на время тестирования)
      settings: { sound: 0.6, music: 0.5, autoAttack: true, showDamage: true, devUnlock: false, devMoney: true },
    };
    const w = addInstance(p, D.heroes.hunter.startWeapon);
    const a = addInstance(p, 'a_cloak');
    p.sets[0].weapon = w.uid; p.equip.weapon = w.uid; p.equip.armor = a.uid;
    return p;
  }

  // Миграции: каждая версия добавляет поля со значениями по умолчанию, ничего не теряя.
  function migrate(p) {
    const base = fresh();
    const had = p.saveVersion || 1;
    for (const k in base) if (p[k] === undefined) p[k] = base[k];
    for (const k in base.settings) if (p.settings[k] === undefined) p.settings[k] = base.settings[k];
    for (const k in base.stats) if (p.stats[k] === undefined) p.stats[k] = base.stats[k];
    if (had < 2) {
      // v1 → v2: общий уровень становится уровнем каждого купленного героя, активный навык — навыком комплекта 1
      for (const id of p.ownedHeroes) p.heroProg[id] = { level: p.level || 1, xp: id === p.activeHero ? (p.xp || 0) : 0 };
      p.sets = [{ weapon: p.equip.weapon, skill: p.activeSkill || null }, { weapon: null, skill: null }];
      p.activeSet = 0;
      delete p.level; delete p.xp; delete p.activeSkill;
      if (p.chestPity.premium || p.chestPity.floor) p.chestPity = { premium: p.chestPity.floor || p.chestPity.premium };
    }
    p.saveVersion = SAVE_VERSION;
    for (const id of p.ownedHeroes) if (!p.heroProg[id]) p.heroProg[id] = { level: 1, xp: 0 };
    if (!itemByUid(p, p.equip.weapon)) {
      const w = p.items.find((i) => D.weapons[i.id]) || addInstance(p, 'w_novice_sword');
      p.equip.weapon = w.uid; p.sets[0].weapon = w.uid; p.activeSet = 0;
    }
    return p;
  }

  // Две последние копии: KEY — текущая, PREV — предыдущая. BAD — повреждённая запись: её не затираем, вдруг её удастся разобрать.
  const PREV = KEY + '_prev', BAD = KEY + '_bad';
  let note = '';   // чем кончилась загрузка: '' — обычная, 'restored' — взята предыдущая копия, 'lost' — обе копии не читаются
  // null — записи нет; { p, raw } — прочитана; { raw } — повреждена.
  function readSave(storage, key) {
    let raw = null;
    try {
      raw = storage.get(key);
      if (!raw) return null;
      const o = JSON.parse(raw);
      if (!o || typeof o !== 'object' || Array.isArray(o)) throw new Error('save is not an object');
      const p = migrate(o);
      // игру закрыли во время забега: действуют правила поражения (теряется только новое оружие забега)
      if (p.runBackup) endRun(p, false);
      return { p, raw };
    } catch (e) { console.warn('save load failed', e); return { p: null, raw }; }
  }
  function load(storage) {
    note = '';
    const a = readSave(storage, KEY);
    if (a && a.p) return applyDev(a.p);
    const b = readSave(storage, PREV);
    if (!a && !b) return applyDev(fresh());
    const bad = a ? a.raw : b.p ? null : b.raw;
    if (bad) write(storage, BAD, bad);
    note = b && b.p ? 'restored' : 'lost';
    if (!a || a.raw) write(storage, KEY, b && b.p ? b.raw : '');   // испорченная запись не должна стать предыдущей копией
    return applyDev(b && b.p ? b.p : fresh());
  }
  const loadNote = () => note;
  // Записать и прочитать обратно: true — данные точно в хранилище (браузер и диск могут отказать молча).
  function write(storage, key, text) {
    try { storage.set(key, text); return (storage.get(key) || '') === text; } catch (e) { console.warn('save failed', key, e); return false; }
  }
  // Заменить текущее сохранение, прежнее становится предыдущей копией.
  function put(storage, text) {
    let cur = null;
    try { cur = storage.get(KEY); } catch (e) { /* не читается — предыдущая копия остаётся */ }
    if (cur && cur !== text) write(storage, PREV, cur);
    return write(storage, KEY, text);
  }
  // Тестовый режим «бесконечные деньги»: кошелёк всегда полон.
  function applyDev(p) {
    if (D.sys.build.release) { p.settings.devMoney = false; p.settings.devUnlock = false; p.settings.devSeason = ''; return p; }   // в выпуске тестовых режимов нет
    if (p.settings && p.settings.devMoney) { if (p.coins < 9000000) p.coins = 9999999; if (p.zcoin < 9000000) p.zcoin = 9999999; }
    return p;
  }
  // true — сохранение точно записано.
  function save(p, storage) {
    const was = p.lastSaveAt;
    p.lastSaveAt = Date.now();
    const ok = put(storage, JSON.stringify(p));
    if (!ok) p.lastSaveAt = was;
    return ok;
  }
  function reset(storage) { for (const k of [PREV, BAD, KEY]) write(storage, k, ''); note = ''; return fresh(); }

  // ---------- предметы ----------
  function itemDef(id) {
    return D.weapons[id] || D.armor[id] || D.consumables[id] || D.materials[id] || (D.pickups && D.pickups[id]) || (D.seeds && D.seeds[id]) || null;
  }
  function itemKind(id) {
    if (D.weapons[id]) return 'weapon';
    if (D.armor[id]) return 'armor';
    if (D.consumables[id]) return 'consumable';
    if (D.materials[id]) return 'material';
    if (D.pickups && D.pickups[id]) return 'pickup';   // предметы забега: срабатывают сразу при подборе
    if (D.seeds && D.seeds[id]) return 'seed';           // семена для сада хаба
    return null;
  }
  function itemByUid(p, uid) { return p.items.find((i) => i.uid === uid) || null; }
  function addInstance(p, id) {
    const inst = { uid: U.uid('i'), id, plus: 0 };
    p.items.push(inst);
    (p.codex || (p.codex = {}))[id] = 1;   // справочник: вид предмета встречен
    return inst;
  }
  // ---------- справочник и достижения ----------
  const codexHas = (p, id) => !!((p.codex && p.codex[id]) || p.items.some((i) => i.id === id));
  function achieveValue(p, a) {
    switch (a.kind) {
      case 'stat': return p.stats[a.key] || 0;
      case 'cleared': return p.cleared[a.key] ? 1 : 0;
      case 'bosses': return Object.keys(D.bosses).filter((id) => p.bestiary[id]).length;
      case 'abyss': return (p.abyss && p.abyss.bestDepth) || 0;
      case 'codexW': return Object.keys(D.weapons).filter((id) => codexHas(p, id)).length;
      case 'codexA': return Object.keys(D.armor).filter((id) => codexHas(p, id)).length;
      case 'plus': return p.items.reduce((m, i) => Math.max(m, i.plus || 0), 0);
      case 'heroes': return p.ownedHeroes.length;
    }
    return 0;
  }
  // Разовая награда монетами: остаётся и после поражения — прибавляется и к сумме, до которой откатывает endRun.
  function addKeptCoins(p, n) {
    p.coins += n;
    if (p.runBackup && p.runBackup.coins !== undefined) p.runBackup.coins += n;
  }
  // То же для складываемых предметов (жетоны, зелья).
  function addKeptStack(p, id, n) {
    p.stacks[id] = (p.stacks[id] || 0) + n;
    if (p.runBackup && p.runBackup.stacks) p.runBackup.stacks[id] = (p.runBackup.stacks[id] || 0) + n;
  }
  // Новые выполненные достижения: награда сразу на счёт; возвращает список полученных.
  function checkAchievements(p) {
    const got = [];
    if (!p.achieved) p.achieved = {};
    for (const a of D.sys.achievements || []) {
      if (p.achieved[a.id] || achieveValue(p, a) < a.need) continue;
      p.achieved[a.id] = Date.now();
      if (a.coins) addKeptCoins(p, a.coins);
      if (a.zcoin) p.zcoin += a.zcoin;
      got.push(a);
    }
    return got;
  }
  // Случайные свойства оружия из сундука, стража или босса: архетип и добавки по редкости.
  function rollWeapon(id, rnd) {
    const def = D.weapons[id], S = D.sys;
    const archs = Object.keys(S.archetypes[def.cls]);
    const n = S.extrasByRarity[def.rarity] || 0, pool = S.extras.slice(), extras = [];
    for (let i = 0; i < n && pool.length; i++) {
      const e = pool.splice(Math.floor(rnd() * pool.length), 1)[0];
      extras.push({ k: e.k, v: e.min + Math.floor(rnd() * (e.max - e.min + 1)) });
    }
    return { arch: archs[Math.floor(rnd() * archs.length)], extras };
  }
  // Добавить предмет любого типа. Возвращает false, если инвентарь полон.
  function addItem(p, id, n) {
    n = n || 1;
    const k = itemKind(id);
    if (k === 'weapon' || k === 'armor') {
      for (let i = 0; i < n; i++) {
        if (p.items.length >= INV_CAP) return false;
        addInstance(p, id);
      }
      return true;
    }
    if (k) { p.stacks[id] = (p.stacks[id] || 0) + n; return true; }
    return false;
  }
  // Оружие-находка: с уже определёнными свойствами; temp — временная добыча до успешного выхода.
  // force — без проверки места на складе (оружие в руках в данже, место освободится при выходе)
  function addWeaponDrop(p, id, roll, temp, force) {
    if (p.items.length >= INV_CAP && !force) return null;
    const inst = addInstance(p, id);
    if (roll) { inst.arch = roll.arch; inst.extras = roll.extras; }
    if (temp) inst.temp = true;
    return inst;
  }
  const count = (p, id) => p.stacks[id] || 0;
  function take(p, id, n) {
    if (count(p, id) < n) return false;
    p.stacks[id] -= n; return true;
  }

  // Архетип экземпляра: свойства, записанные за предметом, иначе базовый тип класса.
  function archOf(inst) {
    const def = D.weapons[inst.id], t = D.sys.archetypes[def.cls];
    return t[inst.arch] || t[def.arch] || t.a;
  }
  function weaponStats(p, inst) {
    inst = inst || itemByUid(p, p.equip.weapon);
    const def = D.weapons[inst.id];
    const cls = D.classes[def.cls];
    const A = archOf(inst), ex = {};
    for (const e of inst.extras || []) ex[e.k] = e.v;
    const atk = Math.round(def.atk * (1 + D.upgrade.atkPerLevel * (inst.plus || 0)) * (1 + (ex.atkPct || 0) / 100));
    const props = Object.assign({}, A.props);
    if (ex.leech) props.lifesteal = Math.min(0.08, (props.lifesteal || 0) + ex.leech / 100);
    return {
      id: inst.id, def, cls, clsId: def.cls, el: def.el, atk, plus: inst.plus || 0,
      mode: A.mode, charged: A.charged || null, thrown: !!A.thrown, arch: A.name, archSkill: A.skill || null, props,
      speedK: (A.speed || 1) * (1 - (ex.haste || 0) / 100), critBonus: (ex.crit || 0) / 100,
    };
  }
  function armorDef(p) {
    const inst = itemByUid(p, p.equip.armor);
    return inst ? D.armor[inst.id] : null;
  }
  // Шлем — броня со slot: 'head'; надевается отдельно от брони на тело.
  const isHelmet = (id) => !!(D.armor[id] && D.armor[id].slot === 'head');
  function helmetDef(p) {
    const inst = itemByUid(p, p.equip.helmet);
    return inst ? D.armor[inst.id] : null;
  }
  // Надеть броню или шлем в свой слот.
  function wear(p, uid) {
    const inst = itemByUid(p, uid);
    if (!inst || !D.armor[inst.id]) return false;
    p.equip[isHelmet(inst.id) ? 'helmet' : 'armor'] = uid;
    return true;
  }

  // ---------- комплекты: два набора «оружие + особый навык» ----------
  function setWeapon(p, slot, uid) {
    const other = p.sets[1 - slot];
    if (other.weapon === uid) other.weapon = p.sets[slot].weapon;
    p.sets[slot].weapon = uid;
    if (slot === p.activeSet) syncEquip(p);
    else if (!p.sets[p.activeSet].weapon) syncEquip(p);
  }
  function setSkill(p, slot, sid) { p.sets[slot].skill = sid; }
  function syncEquip(p) {
    if (p.sets[p.activeSet].weapon) p.equip.weapon = p.sets[p.activeSet].weapon;
  }
  function setActiveSet(p, slot) {
    if (!p.sets[slot].weapon || !itemByUid(p, p.sets[slot].weapon)) return false;
    p.activeSet = slot;
    syncEquip(p);
    return true;
  }
  // Почему выбранный навык нельзя применить в этом комплекте (null — можно).
  function skillIssue(p, sid, slot) {
    const hero = D.heroes[p.activeHero], def = D.skills[sid];
    if (!def) return SA.T('Навык не найден');
    const inst = itemByUid(p, p.sets[slot].weapon);
    if (!inst) return null;
    const cls = D.weapons[inst.id].cls;
    if (def.req && def.req.length && !def.req.includes(cls)) return SA.T('Не подходит к оружию: ') + D.classes[cls].name;
    if (def.arch && archOf(inst).skill !== sid) return SA.T('Нужно оружие типа «') + D.sys.archetypes[cls][def.arch].name + '»';
    if (!hasSkill(p, sid) && !(def.arch && archOf(inst).skill === sid)) return SA.T('Навык не открыт');
    return hero ? null : SA.T('Нет героя');
  }
  function hasSkill(p, sid) {
    const hero = D.heroes[p.activeHero];
    return sid === hero.special || (hero.extra || []).includes(sid) || ((hero.alt || []).includes(sid) && altOpen(p, hero.id, sid)) || p.ownedSkills.includes(sid);
  }
  // Маунты (systems.json → mounts): покупка в конюшне лобби за монеты или zCoin, праздничные — в праздничной лавке.
  function buyMount(p, id) {
    const m = D.sys.mounts[id];
    if (!m) return SA.T('Нет такого маунта');
    if (p.mounts.owned.includes(id)) return SA.T('Уже есть');
    if (m.currency === 'fest') return SA.T('Только в праздничной лавке');
    const z = m.currency === 'zcoin';
    if ((z ? p.zcoin : p.coins) < m.price) return z ? SA.T('Не хватает zCoin') : SA.T('Не хватает монет');
    if (z) p.zcoin -= m.price; else p.coins -= m.price;
    p.mounts.owned.push(id);
    if (!p.mounts.active) p.mounts.active = id;
    return null;
  }
  function setMount(p, id) {
    if (id && !p.mounts.owned.includes(id)) return SA.T('Сначала купите маунта');
    p.mounts.active = id || null;
    return null;
  }
  // ---------- праздники (systems.json → seasons: from/to — [месяц, день]; зимний переходит через Новый год) ----------
  // Тестовый режим: settings.devSeason — id праздника или 'off'.
  function seasonNow(p, now) {
    const S = D.sys.seasons || {}, dev = p && p.settings && p.settings.devSeason;
    if (dev === 'off') return null;
    const d = new Date(now || Date.now()), y = d.getFullYear(), md = (d.getMonth() + 1) * 100 + d.getDate();
    for (const id in S) {
      const s = S[id], a = s.from[0] * 100 + s.from[1], b = s.to[0] * 100 + s.to[1];
      const on = dev ? dev === id : a <= b ? md >= a && md <= b : md >= a || md <= b;
      if (!on) continue;
      return { id, def: s, key: id + '-' + (a <= b || md >= a ? y : y - 1) };
    }
    return null;
  }
  // Жетоны праздника живут, пока идёт этот праздник: с началом следующего прежние сгорают.
  function festSync(p, now) {
    const s = seasonNow(p, now);
    if (!p.fest) p.fest = { key: null, tokens: 0 };
    if (s && p.fest.key !== s.key) { p.fest.key = s.key; p.fest.tokens = 0; }
    return s;
  }
  function festAdd(p, n) {
    if (!festSync(p)) return 0;
    p.fest.tokens += n; p.stats.festTokens = (p.stats.festTokens || 0) + n;
    return n;
  }
  // Праздничная лавка: маунт и скин праздника, припасы — за жетоны.
  function festBuy(p, i) {
    const s = festSync(p), it = D.sys.festShop[i];
    if (!s) return SA.T('Праздник закончился');
    if (!it) return SA.T('Нет товара');
    const need = (price) => p.fest.tokens < price ? SA.T('Не хватает: ') + s.def.tokenName : null;
    if (it.kind === 'mount') {
      const id = s.def.mount, m = D.sys.mounts[id];
      if (p.mounts.owned.includes(id)) return SA.T('Уже есть');
      const e = need(m.price); if (e) return e;
      p.fest.tokens -= m.price; p.mounts.owned.push(id);
      if (!p.mounts.active) p.mounts.active = id;
      return null;
    }
    if (it.kind === 'skin') {
      const id = s.def.skin, sk = D.sys.skins[id];
      if (p.skins.owned.includes(id)) return SA.T('Уже есть');
      const e = need(sk.price); if (e) return e;
      p.fest.tokens -= sk.price; p.skins.owned.push(id);
      return null;
    }
    const e = need(it.price); if (e) return e;
    if (!addItem(p, it.id, it.n)) return SA.T('Склад полон');
    p.fest.tokens -= it.price;
    return null;
  }
  // Имя в сети (комнаты кооператива, таблицы рекордов): задаётся в окне «Кооп», по умолчанию «Игрок 123».
  function netName(p) {
    if (!p.netName) p.netName = SA.T('Игрок') + ' ' + (100 + Math.floor(Math.random() * 900));
    return p.netName;
  }
  // Альтернативные навыки и ульты героя (heroes.json → alt, altUlt) открываются его уровнем (skills.json → lvl).
  function altOpen(p, heroId, sid) { const s = D.skills[sid]; return !!s && heroLevel(p, heroId) >= (s.lvl || 1); }
  // Ульта героя: выбранная, если открыта, иначе врождённая.
  function ultOf(p, heroId) {
    const h = D.heroes[heroId], sel = p.ultSel && p.ultSel[heroId];
    return sel && (h.altUlt || []).includes(sel) && altOpen(p, heroId, sel) ? sel : h.ult;
  }
  function setUlt(p, heroId, sid) {
    const h = D.heroes[heroId];
    if (!p.ownedHeroes.includes(heroId)) return SA.T('Сначала купите героя');
    if (sid !== h.ult && !(h.altUlt || []).includes(sid)) return SA.T('Навык не найден');
    if (!altOpen(p, heroId, sid)) return SA.T('Нужен уровень героя ') + D.skills[sid].lvl;
    if (!p.ultSel) p.ultSel = {};
    if (sid === h.ult) delete p.ultSel[heroId]; else p.ultSel[heroId] = sid;
    return null;
  }

  function runningSkill(p, slot) {
    const hero = D.heroes[p.activeHero];
    const s = p.sets[slot].skill;
    return s && !skillIssue(p, s, slot) ? s : hero.special; // запасной навык — врождённый навык героя
  }
  function activeSkillId(p) { return runningSkill(p, p.activeSet); }
  function skillChoices(p, slot) {
    const hero = D.heroes[p.activeHero];
    const base = [hero.special].concat(hero.extra || [], (hero.alt || []).filter((s) => altOpen(p, hero.id, s)));
    const out = base.concat(p.ownedSkills.filter((s) => !base.includes(s)));
    const inst = itemByUid(p, p.sets[slot === undefined ? p.activeSet : slot].weapon);
    if (inst && archOf(inst).skill && !out.includes(archOf(inst).skill)) out.push(archOf(inst).skill);
    return out;
  }

  // ---------- забег: временная добыча ----------
  // Забег: запоминаем кошелёк и запасы на входе — при поражении всё найденное пропадает.
  function startRun(p) {
    p.runBackup = { sets: p.sets.map((s) => Object.assign({}, s)), activeSet: p.activeSet, armor: p.equip.armor, helmet: p.equip.helmet || null, coins: p.coins, shards: p.shards, stacks: Object.assign({}, p.stacks) };
  }
  // ok — успешный выход: оружие в руках становится постоянным, брошенные в данже находки пропадают.
  // Иначе пропадает всё найденное: оружие-находки, монеты, осколки и материалы сверх запаса на входе (потраченное не возвращается).
  function endRun(p, ok) {
    const B = p.runBackup;
    if (ok) {
      const carried = new Set(p.sets.map((s) => s.weapon).concat([p.equip.armor, p.equip.helmet]));
      p.items = p.items.filter((i) => !i.temp || carried.has(i.uid));
      for (const i of p.items) delete i.temp;
    } else {
      p.items = p.items.filter((i) => !i.temp);
      if (B) {
        p.sets = B.sets; p.activeSet = B.activeSet; syncEquip(p);
        if (B.armor !== undefined) { p.equip.armor = B.armor; p.equip.helmet = B.helmet || null; }
        if (B.coins !== undefined && !p.settings.devMoney) p.coins = Math.min(p.coins, B.coins);
        if (B.shards !== undefined) p.shards = Math.min(p.shards, B.shards);
        if (B.stacks) for (const id in p.stacks) p.stacks[id] = Math.min(p.stacks[id], B.stacks[id] || 0);
      }
      if (!itemByUid(p, p.equip.weapon)) {
        const w = p.items.find((i) => D.weapons[i.id]);
        p.sets[0].weapon = w.uid; p.activeSet = 0; p.equip.weapon = w.uid;
      }
    }
    p.runBackup = null;
  }
  const tempWeapons = (p) => p.items.filter((i) => i.temp);

  // ---------- характеристики ----------
  const xpNeed = (lvl) => Math.round(150 * Math.pow(lvl, 1.7));
  const MAX_LEVEL = 35;
  function heroLevel(p, heroId) { const g = p.heroProg[heroId || p.activeHero]; return g ? g.level : 1; }
  function heroXp(p, heroId) { const g = p.heroProg[heroId || p.activeHero]; return g ? g.xp : 0; }
  function setHeroLevel(p, heroId, lvl) { p.heroProg[heroId] = { level: Math.min(MAX_LEVEL, lvl), xp: 0 }; }
  function heroStats(p, heroId, companion, lvlOverride) {
    const id = heroId || p.activeHero;
    const h = D.heroes[id];
    const L = lvlOverride || heroLevel(p, id);   // наёмник — уровня данжа
    const armor = armorDef(p), helm = helmetDef(p);
    const armorDefv = (armor ? armor.def : 0) + (helm ? helm.def : 0);
    const tf = talentFx(p, id);   // таланты героя
    return {
      maxHp: Math.round(h.hp * (1 + 0.12 * (L - 1)) * (1 + (tf.hp || 0))),
      def: Math.round(armorDefv * (companion ? 0.8 : 1)) + (h.def || 0),
      dmgMul: (h.atkMul || 1) * (1 + 0.03 * (L - 1)) * (1 + (tf.dmg || 0)),
      speed: h.speed * (D.sys.pace ? D.sys.pace.hero : 1) * (1 + (tf.speed || 0)),   // темп игры (systems.json pace)
      // броня: восстанавливаемый запас поверх здоровья (растёт с уровнем и врождённой защитой)
      armor: Math.round((h.hp * 0.18 * (1 + 0.06 * (L - 1)) + (h.def || 0) + armorDefv * 0.5) * (1 + (tf.armor || 0))),
    };
  }
  // ---------- таланты: три ветки по 4 таланта, ранги 1–3, одно очко за каждый уровень героя ----------
  function talentsOf(p, heroId) { if (!p.talents) p.talents = {}; return p.talents[heroId] || (p.talents[heroId] = {}); }
  function talentPoints(p, heroId) {
    const t = (p.talents && p.talents[heroId]) || {}, total = Math.max(0, heroLevel(p, heroId) - 1);
    const spent = Object.values(t).reduce((s, v) => s + v, 0);
    return { total, spent, free: Math.max(0, total - spent) };
  }
  function learnTalent(p, heroId, tid) {
    const def = (D.sys.talents || []).find((t) => t.id === tid);
    if (!def) return SA.T('Нет такого таланта');
    if (!p.ownedHeroes.includes(heroId)) return SA.T('Сначала купите героя');
    const t = talentsOf(p, heroId);
    if ((t[tid] || 0) >= def.max) return SA.T('Максимальный ранг');
    if (heroLevel(p, heroId) < def.lvl) return SA.T('Нужен уровень героя ') + def.lvl;
    if (talentPoints(p, heroId).free <= 0) return SA.T('Нет свободных очков');
    t[tid] = (t[tid] || 0) + 1;
    return null;
  }
  const TALENT_RESET = 200;
  function resetTalents(p, heroId) {
    if (p.coins < TALENT_RESET) return SA.T('Не хватает монет');
    p.coins -= TALENT_RESET; talentsOf(p, heroId); p.talents[heroId] = {};
    return null;
  }
  // Итог талантов героя: {dmg, crit, combo, weak, hp, armor, armorDelay, potion, speed, dodge, cdr, ult}.
  function talentFx(p, heroId) {
    const out = {}, t = (p.talents && p.talents[heroId]) || {};
    for (const d of D.sys.talents || []) if (t[d.id]) out[d.k] = (out[d.k] || 0) + d.v * t[d.id];
    return out;
  }

  // ---------- сад: шесть грядок (три открыты сразу), семена растут по реальному времени ----------
  const PLOTS = 6, PLOT_PRICE = [0, 0, 0, 400, 900, 1600];
  function gardenOf(p) {
    if (!p.garden) p.garden = { open: 3, plots: [] };
    while (p.garden.plots.length < PLOTS) p.garden.plots.push({});
    return p.garden;
  }
  // Состояние грядки: закрыта / пусто / растёт (k 0…1, осталось мс) / созрело.
  function plotState(p, i, now) {
    const G = gardenOf(p), pl = G.plots[i];
    if (i >= G.open) return { locked: true, price: PLOT_PRICE[i] };
    if (!pl.seed || !D.seeds[pl.seed]) return { empty: true };
    const total = D.seeds[pl.seed].grow * 60000, left = Math.max(0, pl.at + total - now);
    return { seed: pl.seed, k: 1 - left / total, left, ripe: left <= 0, watered: !!pl.watered };
  }
  function plant(p, i, seed, now) {
    const G = gardenOf(p);
    if (i >= G.open) return SA.T('Грядка закрыта');
    if (G.plots[i].seed) return SA.T('Грядка занята');
    if (!D.seeds[seed] || !(p.stacks[seed] > 0)) return SA.T('Нет семян');
    p.stacks[seed]--;
    G.plots[i] = { seed, at: now, watered: false };
    return null;
  }
  // Полив: оставшееся время короче на треть (один раз за посадку).
  function water(p, i, now) {
    const pl = gardenOf(p).plots[i], s = plotState(p, i, now);
    if (!pl.seed || s.ripe || pl.watered) return SA.T('Поливать не нужно');
    pl.watered = true; pl.at -= s.left / 3;
    return null;
  }
  function unlockPlot(p) {
    const G = gardenOf(p);
    if (G.open >= PLOTS) return SA.T('Все грядки открыты');
    const price = PLOT_PRICE[G.open];
    if (p.coins < price) return SA.T('Не хватает монет');
    p.coins -= price; G.open++;
    return null;
  }
  // Случайное семя для добычи (чем ценнее, тем реже).
  const SEED_DROP = [['seed_petfern', 30], ['seed_moonflower', 25], ['seed_sunberry', 20], ['seed_goldvine', 12], ['seed_mystic', 8], ['seed_starbloom', 5]];
  function rndSeed(rnd) { let r = (rnd || Math.random)() * 100; for (const [id, w] of SEED_DROP) if ((r -= w) < 0) return id; return 'seed_petfern'; }
  // Урожай: всё сразу на склад и в кошелёк. Возвращает {seed, out: [{id, n} | {coins}]}.
  function harvest(p, i, now, rnd) {
    rnd = rnd || Math.random;
    const s = plotState(p, i, now);
    if (!s.ripe) return { err: SA.T('Ещё не созрело') };
    const G = gardenOf(p), seed = G.plots[i].seed;
    // таинственное семя может дать оружие или броню: нет места — урожай ждёт на грядке (проверка до розыгрыша, приз не перебрать)
    if (seed === 'seed_mystic' && p.items.length >= INV_CAP) return { err: SA.T('Склад полон — продайте лишнее у торговца') };
    G.plots[i] = {};
    const out = [], floor = maxFloorUnlocked(p), give = (id, n) => { if (addItem(p, id, n)) out.push({ id, n }); };
    const mats = (f) => Object.keys(D.materials).filter((m) => D.materials[m].floor === f && !/heart|core|token/.test(m));
    const pickMat = (f) => { const l = mats(f || 1 + Math.floor(rnd() * floor)); return l.length ? l[Math.floor(rnd() * l.length)] : null; };
    const coins = (c) => { c = Math.round(c); p.coins += c; out.push({ coins: c }); };
    switch (seed) {
      case 'seed_petfern': give('pet_food', 3); break;
      case 'seed_moonflower': for (let k = 3 + (rnd() < 0.4 ? 1 : 0); k > 0; k--) { const m = pickMat(); if (m) give(m, 1); } break;
      case 'seed_sunberry': give('potion_s', 2); if (rnd() < 0.4) give('potion_l', 1); break;
      case 'seed_goldvine': coins((200 + rnd() * 200) * (1 + 0.25 * (floor - 1))); break;
      case 'seed_starbloom': give('skill_token', 2); for (let k = 0; k < 2; k++) { const m = pickMat(floor); if (m) give(m, 1); } break;
      case 'seed_mystic': {
        const r = rnd();
        if (r < 0.4) {
          const id = SA.Stations.pickWeapon({ pick: (a) => a[Math.floor(rnd() * a.length)], next: rnd }, floor, rnd() < 0.2 ? 'epic' : 'rare');
          if (addWeaponDrop(p, id, rollWeapon(id, rnd), false)) out.push({ id, n: 1 });
        } else if (r < 0.7) {
          const ids = Object.keys(D.armor).filter((a) => (D.armor[a].floor || 1) === floor);
          const id = ids[Math.floor(rnd() * ids.length)];
          if (id) give(id, 1);
        } else { coins(500 * (1 + 0.25 * (floor - 1))); give(rndSeed(rnd), 2); }
        break;
      }
    }
    p.stats.harvests = (p.stats.harvests || 0) + 1;
    return { seed, out };
  }
  // Оружие союзника: класс и стихия его стартового оружия, сила — средняя для этажа уровня.
  function companionWeapon(heroId, floor) {
    const h = D.heroes[heroId], def = D.weapons[h.startWeapon];
    const pool = Object.values(D.weapons).filter((w) => w.floor === floor && !w.relic);
    const avg = pool.reduce((s, w) => s + w.atk, 0) / Math.max(1, pool.length);
    const cls = D.classes[def.cls];
    return { id: h.startWeapon, def, cls, clsId: def.cls, el: def.el, atk: Math.round(Math.max(def.atk, avg * 0.9)), plus: 0, mode: 'series', props: {}, speedK: 1, critBonus: 0 };
  }
  function partyList(p) {
    return (p.party || []).filter((id) => id !== p.activeHero && p.ownedHeroes.includes(id) && D.heroes[id] && D.heroes[id].art).slice(0, 4);
  }
  // Опыт идёт конкретному герою. Возвращает число полученных уровней.
  function addXP(p, xp, heroId) {
    const g = p.heroProg[heroId || p.activeHero];
    if (!g) return 0;
    let ups = 0;
    g.xp += Math.round(xp);
    while (g.level < MAX_LEVEL && g.xp >= xpNeed(g.level)) { g.xp -= xpNeed(g.level); g.level++; ups++; }
    if (g.level >= MAX_LEVEL) g.xp = Math.min(g.xp, xpNeed(g.level));
    return ups;
  }

  // ---------- прогресс данжей ----------
  function levelList() { return D.levelOrder; }
  function isCleared(p, lid) { return !!(p.cleared[lid] && p.cleared[lid].count > 0); }
  function isUnlocked(p, lid) {
    if (p.settings && p.settings.devUnlock) return true;   // тестовый доступ: все уровни открыты
    const order = levelList();
    const i = order.indexOf(lid);
    if (i <= 0) return true;
    return isCleared(p, order[i - 1]);
  }
  function maxFloorUnlocked(p) {
    let f = 1;
    for (const lid of levelList()) if (isUnlocked(p, lid)) f = Math.max(f, D.levels[lid].floor);
    return f;
  }
  function markCleared(p, lid, time) {
    const c = p.cleared[lid] || (p.cleared[lid] = { count: 0, best: 0 });
    const first = c.count === 0;
    c.count++;
    if (!c.best || time < c.best) c.best = time;
    return first;
  }
  const tierOpen = (p, lid) => p.tiers[lid] || 1;
  // Победа на самой высокой открытой ступени открывает следующую (предел — 5).
  function raiseTier(p, lid, played) {
    const cur = tierOpen(p, lid);
    if (played >= cur && cur < D.sys.tiers.max) { p.tiers[lid] = cur + 1; return true; }
    return false;
  }
  const hardenedOpen = (p) => isCleared(p, D.levelOrder[D.levelOrder.length - 1]);
  const unlockedLevels = (p) => levelList().filter((l) => isUnlocked(p, l));

  // ---------- магазин и кузница ----------
  // Цена за обычную валюту (монеты): явная из данных или по силе предмета и этажу.
  function coinPrice(id) {
    const w = D.weapons[id], a = D.armor[id];
    if (w) return w.price || Math.round(w.atk * 9 * (1 + 0.25 * (w.floor - 1)) * ({ common: 1, uncommon: 1.3, rare: 1.8 }[w.rarity] || 2) / 10) * 10;
    if (a) return a.price || Math.round(a.def * 14 * (1 + 0.25 * (a.floor - 1)) / 10) * 10;
    return (D.consumables[id] || {}).price || 0;
  }
  // Базовая линейка: обычное и необычное оружие, которое не создаётся у кузнеца.
  function isBaseLine(id) {
    const w = D.weapons[id];
    return !w.relic && (w.rarity === 'common' || w.rarity === 'uncommon') && !D.recipes.some((r) => r.out === id);
  }
  function shopList(p) {
    const f = maxFloorUnlocked(p), out = [];
    for (const id in D.weapons) if (D.weapons[id].floor <= f && isBaseLine(id)) out.push({ id, price: coinPrice(id) });
    for (const id in D.armor) if (D.armor[id].floor <= f) out.push({ id, price: coinPrice(id) });
    return out;
  }
  function consumableList() {
    const seeds = Object.keys(D.seeds || {}).filter((id) => D.seeds[id].price).map((id) => ({ id, price: D.seeds[id].price }));
    return [{ id: 'potion_s', price: D.consumables.potion_s.price }, { id: 'potion_l', price: D.consumables.potion_l.price }, { id: 'pet_food', price: 40 }].concat(seeds);
  }
  function buy(p, id, price) {
    if (p.coins < price) return SA.T('Не хватает монет');
    if (!addItem(p, id, 1)) return SA.T('Склад полон — продайте лишнее у торговца');
    p.coins -= price;
    return null;
  }
  function sellPrice(id, plus) {
    const def = itemDef(id); if (!def) return 0;
    if (def.price) return Math.floor(def.price * 0.4);
    if (D.weapons[id] || D.armor[id]) return Math.round(25 * Math.pow(2.1, (def.floor || 1) - 1) * (1 + (plus || 0) * 0.3));
    if (D.materials[id]) return Math.round(4 * Math.pow(2, (def.floor || 1) - 1));
    return 1;
  }
  const equipped = (p, uid) => uid === p.equip.armor || uid === p.equip.helmet || p.sets.some((s) => s.weapon === uid);
  function sellInstance(p, uid) {
    if (equipped(p, uid)) return SA.T('Нельзя продать экипированное');
    const inst = itemByUid(p, uid); if (!inst) return SA.T('Нет предмета');
    if (inst.temp) return SA.T('Находка станет вашей после успешного выхода');
    const def = itemDef(inst.id);
    if (def.relic) return SA.T('Реликвии не продаются');
    p.coins += sellPrice(inst.id, inst.plus);
    p.items = p.items.filter((i) => i.uid !== uid);
    return null;
  }
  function sellStack(p, id, n) {
    if (!take(p, id, n)) return SA.T('Нет предметов');
    p.coins += sellPrice(id) * n;
    return null;
  }
  function recipeAvailable(p, r) { return r.floor <= maxFloorUnlocked(p); }
  function canCraft(p, r) {
    if (p.coins < r.coins) return false;
    for (const m in r.mat) if (count(p, m) < r.mat[m]) return false;
    return true;
  }
  function craft(p, r) {
    if (!canCraft(p, r)) return SA.T('Не хватает материалов или монет');
    if (p.items.length >= INV_CAP) return SA.T('Склад полон — продайте лишнее у торговца');
    for (const m in r.mat) take(p, m, r.mat[m]);
    p.coins -= r.coins;
    addItem(p, r.out, 1);
    return null;
  }
  // Улучшение +1..+5: монеты и 2 материала этажа предмета.
  function upgradeCost(inst) {
    const def = itemDef(inst.id), f = def.floor || 1, u = D.upgrade;
    const mats = Object.keys(D.materials).filter((m) => D.materials[m].floor === f && !/heart|core|token/.test(m));
    const mat = mats[(inst.plus || 0) % mats.length];
    return { coins: Math.round(u.coinsBase * Math.pow(2.2, f - 1) * (1 + (inst.plus || 0))), mat, n: u.matCount + (inst.plus || 0) };
  }
  function upgrade(p, uid) {
    const inst = itemByUid(p, uid);
    if (!inst || !D.weapons[inst.id]) return SA.T('Улучшать можно только оружие');
    if ((inst.plus || 0) >= D.upgrade.max) return SA.T('Максимальное улучшение');
    const c = upgradeCost(inst);
    if (p.coins < c.coins || count(p, c.mat) < c.n) return SA.T('Не хватает ресурсов');
    p.coins -= c.coins; take(p, c.mat, c.n);
    inst.plus = (inst.plus || 0) + 1;
    return null;
  }
  // Кузнец меняет одно случайное свойство: цена растёт с этажом предмета.
  const rerollCost = (inst) => Math.round(120 * Math.pow(1.8, (D.weapons[inst.id].floor || 1) - 1));
  function reroll(p, uid, idx) {
    const inst = itemByUid(p, uid);
    if (!inst || !(inst.extras || [])[idx]) return SA.T('Нет такого свойства');
    const c = rerollCost(inst);
    if (p.coins < c) return SA.T('Не хватает монет');
    p.coins -= c;
    const used = inst.extras.map((e, i) => (i === idx ? null : e.k));
    const pool = D.sys.extras.filter((e) => !used.includes(e.k));
    const e = pool[Math.floor(Math.random() * pool.length)];
    inst.extras[idx] = { k: e.k, v: e.min + Math.floor(Math.random() * (e.max - e.min + 1)) };
    return null;
  }
  // Разборка: материалы этажа предмета вместо лишнего оружия.
  function dismantleGain(inst) {
    const def = D.weapons[inst.id], f = def.floor || 1;
    return { mat: Object.keys(D.materials).filter((m) => D.materials[m].floor === f && !/heart|core|token/.test(m))[0], n: 1 + (D.sys.extrasByRarity[def.rarity] || 0) + (inst.plus || 0) };
  }
  function dismantle(p, uid) {
    const inst = itemByUid(p, uid);
    if (!inst || !D.weapons[inst.id]) return SA.T('Нет предмета');
    if (equipped(p, uid)) return SA.T('Сначала снимите оружие');
    if (inst.temp) return SA.T('Находка станет вашей после успешного выхода');
    if (D.weapons[inst.id].relic) return SA.T('Реликвии не разбираются');
    const g = dismantleGain(inst);
    addItem(p, g.mat, g.n);
    p.items = p.items.filter((i) => i.uid !== uid);
    return null;
  }

  function buyHero(p, id) {
    const h = D.heroes[id];
    if (!h || !h.art) return SA.T('Персонаж ещё в разработке');
    if (p.ownedHeroes.includes(id)) return null;
    const z = h.currency === 'zcoin';
    if ((z ? p.zcoin : p.coins) < h.price) return z ? SA.T('Не хватает zCoin') : SA.T('Не хватает монет');
    if (z) p.zcoin -= h.price; else p.coins -= h.price;
    p.ownedHeroes.push(id);
    p.heroProg[id] = { level: 1, xp: 0 };
    addInstance(p, h.startWeapon);   // и при полном складе: герой без оружия не приходит
    return null;
  }

  // ---------- прокачка навыков: ранги I–IV ----------
  // II: +10% эффекта; III: выбор ветки (a — радиус/дальность +25%, b — перезарядка −20%); IV: ещё +15% и усиленный эффект.
  function skillRank(p, sid) { return (p.skillRanks[sid] && p.skillRanks[sid].rank) || 1; }
  function skillPower(p, sid) {
    const r = p.skillRanks[sid] || { rank: 1 };
    const rank = r.rank || 1;
    let mult = 1 + 0.1 * Math.min(rank - 1, 1) + (rank >= 4 ? 0.15 : 0) + (rank >= 3 ? 0.05 : 0);
    let area = 1, cd = 1;
    if (rank >= 3 && r.branch === 'a') area = 1.25;
    if (rank >= 3 && r.branch === 'b') cd = 0.8;
    if (rank >= 4) { area *= 1.1; cd *= 0.9; }
    return { rank, mult, area, cd, branch: r.branch || null };
  }
  function skillUpgradeCost(p, sid) {
    const rank = skillRank(p, sid);
    if (rank >= 4) return null;
    const f = Math.max(1, maxFloorUnlocked(p));
    const mats = Object.keys(D.materials).filter((m) => D.materials[m].floor === f && !/heart|core/.test(m));
    return { tokens: rank, coins: Math.round(100 * rank * Math.pow(1.8, f - 1)), mat: mats[rank % mats.length], n: 2 + rank };
  }
  function upgradeSkill(p, sid, branch) {
    const c = skillUpgradeCost(p, sid);
    if (!c) return SA.T('Максимальный ранг');
    const rank = skillRank(p, sid);
    if (rank === 2 && !branch) return SA.T('Выберите ветку');
    if (count(p, 'skill_token') < c.tokens) return SA.T('Нужно жетонов навыка: ') + c.tokens;
    if (p.coins < c.coins) return SA.T('Не хватает монет');
    if (count(p, c.mat) < c.n) return SA.T('Не хватает материала: ') + D.materials[c.mat].name;
    take(p, 'skill_token', c.tokens); take(p, c.mat, c.n); p.coins -= c.coins;
    const r = p.skillRanks[sid] || (p.skillRanks[sid] = { rank: 1 });
    r.rank = rank + 1;
    if (branch) r.branch = branch;
    return null;
  }

  // ---------- сундуки (systems.json → chests, zsets) ----------
  // За монеты — случайная награда, шанс каждой вещи виден до открытия; за zCoin — сундук с известным содержимым.
  const isChest = (id) => id[0] !== '_';
  const chestIds = () => Object.keys(D.sys.chests).filter(isChest), zsetIds = () => Object.keys(D.sys.zsets).filter(isChest);
  function chestPrice(p, type) {
    const c = D.sys.chests[type], v = c.price * Math.pow(c.grow, maxFloorUnlocked(p) - 1);
    return c.grow === 1 ? c.price : Math.round(v / 50) * 50;
  }
  function chestPool(p) {
    const f = maxFloorUnlocked(p);
    const all = Object.keys(D.weapons).filter((id) => D.weapons[id].floor <= f && D.weapons[id].floor >= f - 1).concat(Object.keys(D.armor).filter((id) => D.armor[id].floor <= f && D.armor[id].floor >= f - 1));
    const byR = { common: [], uncommon: [], rare: [], epic: [] };
    for (const id of all) { const d = itemDef(id); byR[d.rarity].push(id); }
    return byR;
  }
  const isUnique = (kind) => kind === 'skin' || kind === 'pet' || kind === 'mount';
  function ownsReward(p, kind, id) {
    return kind === 'skin' ? p.skins.owned.includes(id) : kind === 'pet' ? !!p.pets[id] : kind === 'mount' ? p.mounts.owned.includes(id) : false;
  }
  function rewardName(kind, id) {
    const d = kind === 'skin' ? D.sys.skins[id] : kind === 'pet' ? D.sys.pets[id] : kind === 'mount' ? D.sys.mounts[id] : itemDef(id);
    return d ? d.name : id;
  }
  // Все возможные награды следующего открытия с точными шансами (сумма 1). forced — сработал гарант: 'epic', 'rare' или null
  // (если такой награды в сундуке не осталось, гарант не действует).
  function chestDrops(p, type) {
    const c = D.sys.chests[type], pool = chestPool(p), f = maxFloorUnlocked(p), pity = p.chestPity[type] || { rare: 0, epic: 0 };
    let list = [];
    for (const d of c.drops) {
      const ids = d.kind === 'gear' ? pool[d.rarity] : d.kind === 'mat' ? Object.keys(D.materials).filter((m) => D.materials[m].floor === f) : d.ids.filter((id) => !ownsReward(p, d.kind, id));
      for (const id of ids) list.push({ kind: d.kind, id, n: d.n || 1, rarity: d.rarity, w: d.w / ids.length });
    }
    let forced = null;
    const only = (fn, name) => { const l = list.filter(fn); if (l.length) { list = l; forced = name; } };
    if (c.pityEpic && pity.epic + 1 >= c.pityEpic) only((d) => d.rarity === 'epic', 'epic');
    if (!forced && c.pityRare && pity.rare + 1 >= c.pityRare) only((d) => d.rarity === 'epic' || d.rarity === 'rare', 'rare');
    const sum = list.reduce((s, d) => s + d.w, 0);
    for (const d of list) d.chance = d.w / sum;
    return { list, forced };
  }
  function grantDrop(p, d, rnd) {
    if (d.kind === 'skin') p.skins.owned.push(d.id);
    else if (d.kind === 'pet') grantPet(p, d.id);
    else if (d.kind === 'mount') { p.mounts.owned.push(d.id); if (!p.mounts.active) p.mounts.active = d.id; }
    else if (D.weapons[d.id]) addWeaponDrop(p, d.id, rollWeapon(d.id, rnd), false);
    else addItem(p, d.id, d.n);
  }
  function openChest(p, type, rng) {
    const c = D.sys.chests[type], price = chestPrice(p, type), rnd = rng || Math.random;
    if (p.coins < price) return { err: SA.T('Не хватает монет') };
    const drops = chestDrops(p, type);
    if (drops.list.some((d) => d.kind === 'gear') && p.items.length >= INV_CAP) return { err: SA.T('Склад полон — продайте лишнее у торговца') };
    const pity = p.chestPity[type] || (p.chestPity[type] = { rare: 0, epic: 0 });
    let r = rnd(), drop = drops.list[drops.list.length - 1];
    for (const d of drops.list) { r -= d.chance; if (r < 0) { drop = d; break; } }
    // списание, выдача и запись в историю — одной операцией
    p.coins -= price;
    grantDrop(p, drop, rnd);
    pity.rare = drop.rarity === 'rare' || drop.rarity === 'epic' ? 0 : pity.rare + 1;
    pity.epic = drop.rarity === 'epic' ? 0 : pity.epic + 1;
    p.chestOpened = (p.chestOpened || 0) + 1;
    p.chestHistory.unshift({ t: Date.now(), type, id: isUnique(drop.kind) ? drop.kind + ':' + drop.id : drop.id, rarity: drop.rarity });
    p.chestHistory = p.chestHistory.slice(0, 30);
    return { kind: drop.kind, id: drop.id, n: drop.n, rarity: drop.rarity, list: drops.list };
  }
  function historyName(h) {
    const i = h.id.indexOf(':');
    return i > 0 ? rewardName(h.id.slice(0, i), h.id.slice(i + 1)) : rewardName('item', h.id);
  }
  // Цена сундука за zCoin: только за то, чего ещё нет; 0 — всё содержимое уже у игрока.
  function zsetPrice(p, id) {
    const s = D.sys.zsets[id], uniq = s.parts.filter((x) => isUnique(x.kind));
    const left = s.parts.filter((x) => !ownsReward(p, x.kind, x.id));
    if (uniq.length && !left.some((x) => isUnique(x.kind))) return 0;
    return Math.ceil(left.reduce((v, x) => v + x.v, 0) * (1 - s.discount) / 10 - 1e-9) * 10;
  }
  function buyZset(p, id) {
    const price = zsetPrice(p, id);
    if (!price) return SA.T('Уже есть');
    if (p.zcoin < price) return SA.T('Не хватает zCoin');
    p.zcoin -= price;
    for (const x of D.sys.zsets[id].parts) if (!ownsReward(p, x.kind, x.id)) grantDrop(p, x);
    return null;
  }

  // ---------- покупка zCoin ----------
  // Выдача один раз на номер заказа: повтор того же заказа ничего не начисляет.
  function applyPurchase(p, order) {
    const pack = D.sys.zcoinPacks.find((x) => x.sku === order.sku);
    if (!pack || p.purchases.some((x) => x.orderId === order.orderId)) return 0;
    const zc = pack.zc + pack.bonus;
    p.zcoin += zc;
    p.purchases.unshift({ orderId: order.orderId, sku: order.sku, zc, t: Date.now() });
    p.purchases = p.purchases.slice(0, 1000);
    return zc;
  }

  // Покупка не сохранилась: снять начисленное; заказ останется незакрытым и будет выдан позже.
  function undoPurchase(p, orderId) {
    const x = p.purchases.find((o) => o.orderId === orderId);
    if (!x) return;
    p.zcoin = Math.max(0, p.zcoin - x.zc);
    p.purchases = p.purchases.filter((o) => o !== x);
  }

  // ---------- питомцы ----------
  function petLevel(p, id) { return p.pets[id] ? p.pets[id].lvl : 0; }
  function petPower(p, id) {
    const L = D.sys.petLevel, lvl = Math.max(1, petLevel(p, id));
    return { lvl, mul: 1 + L.power * (lvl - 1), cd: 1 - L.cd * (lvl - 1) };
  }
  function grantPet(p, id) { if (!p.pets[id]) p.pets[id] = { lvl: 1 }; if (!p.activePet) p.activePet = id; }
  function buyPet(p, id) {
    const d = D.sys.pets[id];
    if (p.pets[id]) return null;
    if (d.source !== 'shop') return SA.T('Этого питомца даёт задание: ') + D.sys.quests[d.quest].name;
    const z = d.currency === 'zcoin';
    if ((z ? p.zcoin : p.coins) < d.price) return z ? SA.T('Не хватает zCoin') : SA.T('Не хватает монет');
    if (z) p.zcoin -= d.price; else p.coins -= d.price;
    grantPet(p, id);
    return null;
  }
  function petUpgradeCost(p, id) {
    const L = D.sys.petLevel, lvl = petLevel(p, id);
    return lvl >= L.max ? null : { feed: L.feed * lvl, coins: L.coins * lvl };
  }
  function upgradePet(p, id) {
    const c = petUpgradeCost(p, id);
    if (!c) return SA.T('Максимальный уровень');
    if (count(p, 'pet_food') < c.feed) return SA.T('Нужно корма: ') + c.feed;
    if (p.coins < c.coins) return SA.T('Не хватает монет');
    take(p, 'pet_food', c.feed); p.coins -= c.coins;
    p.pets[id].lvl++;
    return null;
  }

  // ---------- скины: только внешний вид ----------
  function buySkin(p, id) {
    const s = D.sys.skins[id];
    if (p.skins.owned.includes(id)) return null;
    if (s.currency === 'fest') return SA.T('Только в праздничной лавке');
    if (s.currency === 'chest') return SA.T('Только в сундуках');
    const z = s.currency === 'zcoin';
    if ((z ? p.zcoin : p.coins) < s.price) return z ? SA.T('Не хватает zCoin') : SA.T('Не хватает монет');
    if (z) p.zcoin -= s.price; else p.coins -= s.price;
    p.skins.owned.push(id);
    return null;
  }
  function heroSkinFilter(p, heroId) {
    const s = D.sys.skins[p.skins.hero[heroId]];
    return s && s.filter ? s.filter : null;
  }
  // Скин-переодевание: своя модель героя (спрайт и анимации, data/sys.skins → sprite) — только для своего героя.
  function heroSkinSprite(p, heroId) {
    const s = D.sys.skins[p.skins.hero[heroId]];
    return s && s.sprite && (!s.hero || s.hero === heroId) ? s.sprite : null;
  }

  // Награда: монеты, корм, зелье, материал текущего этажа, жетон. Возвращает строку для сообщения.
  function grantReward(p, r) {
    const out = [];
    if (r.coins) { p.coins += r.coins; out.push(r.coins + ' ◉'); }
    if (r.feed) { addItem(p, 'pet_food', r.feed); out.push(SA.T('корм ×') + r.feed); }
    if (r.potion) { addItem(p, 'potion_s', r.potion); out.push(SA.T('зелье ×') + r.potion); }
    if (r.token) { addItem(p, 'skill_token', r.token); out.push(SA.T('жетон ×') + r.token); }
    if (r.mat) {
      const f = maxFloorUnlocked(p), mats = Object.keys(D.materials).filter((m) => D.materials[m].floor === f && !/heart|core/.test(m));
      const m = mats[Math.floor(Math.random() * mats.length)];
      addItem(p, m, r.mat); out.push(D.materials[m].name + ' ×' + r.mat);
    }
    if (r.pet) { grantPet(p, r.pet); out.push(SA.T('питомец: ') + D.sys.pets[r.pet].name); }
    return out.join(', ');
  }

  return {
    init, fresh, load, loadNote, save, put, reset, migrate, applyDev, KEY, PREV, BAD, INV_CAP, addKeptCoins, addKeptStack, undoPurchase, MAX_LEVEL,
    itemDef, itemKind, itemByUid, addItem, addInstance, addWeaponDrop, rollWeapon, count, take, archOf,
    weaponStats, armorDef, helmetDef, isHelmet, wear, heroStats, heroLevel, heroXp, setHeroLevel, xpNeed, addXP,
    setWeapon, setSkill, setActiveSet, skillIssue, hasSkill, runningSkill, equipped,
    startRun, endRun, tempWeapons,
    isCleared, isUnlocked, markCleared, maxFloorUnlocked, unlockedLevels, tierOpen, raiseTier, hardenedOpen,
    shopList, consumableList, isBaseLine, buy, sellPrice, sellInstance, sellStack, recipeAvailable, canCraft, craft,
    upgradeCost, upgrade, rerollCost, reroll, dismantleGain, dismantle,
    activeSkillId, skillChoices, altOpen, ultOf, setUlt, buyMount, setMount, seasonNow, festSync, festAdd, festBuy, netName, buyHero, companionWeapon, partyList, coinPrice,
    skillRank, skillPower, skillUpgradeCost, upgradeSkill, chestIds, zsetIds, chestPrice, chestPool, chestDrops, openChest, rewardName, historyName, isUnique, ownsReward, zsetPrice, buyZset,
    petLevel, petPower, grantPet, buyPet, petUpgradeCost, upgradePet,
    buySkin, heroSkinFilter, heroSkinSprite, grantReward, applyPurchase,
    codexHas, achieveValue, checkAchievements,
    talentPoints, learnTalent, resetTalents, talentFx, TALENT_RESET,
    gardenOf, plotState, plant, water, unlockPlot, harvest, rndSeed, PLOT_PRICE,
  };
})();
