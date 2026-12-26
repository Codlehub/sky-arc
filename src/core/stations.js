// Станции процедурного данжа: оружейный автомат (покупка за монеты прямо в забеге), переплавильня
// (оружие из рук → фрагменты-материалы или оружие редкостью выше) и тайник.
SA.Stations = (function () {
  const PF = () => SA.Profile;
  const RAR = ['common', 'uncommon', 'rare', 'epic'];
  const T = () => SA.ProcGen.T;
  let DD = null;
  const data = () => DD || SA.DATA;

  // Расставить станции по особым комнатам (вызывается из конструктора SA.Dungeon).
  function setup(w, dg, nav) {
    DD = w.D;
    const floor = w.level ? w.level.floor : 1;
    for (const d of nav.proc.deco) {
      if (!d.station) continue;
      const x = (d.tx + 0.5) * T(), y = (d.ty + 1) * T() - 2;
      if (d.type === 'vending') {
        w.npcs.push({ kind: 'npc', id: 'vending', station: 'vending', action: 'vending', name: SA.T('Оружейный автомат'), role: SA.T('Оружие за монеты'), x, y, reach: 64, stock: vendingStock(w, floor) });
      } else if (d.type === 'forge') {
        w.npcs.push({ kind: 'npc', id: 'forge', station: 'forge', action: 'forge', name: SA.T('Переплавильня'), role: SA.T('Фрагменты или оружие получше'), x, y, reach: 70, heat: 0 });
      } else if (d.type === 'godstatue') {
        const lvl = w.level ? w.level.lvl : 1;
        w.npcs.push({ kind: 'npc', id: 'statue', station: 'godstatue', action: 'statue', name: SA.T('Статуя богини'), role: SA.T('Благословение за монеты'), x, y, reach: 66, price: Math.round((30 + 12 * lvl) / 5) * 5, used: false });
      } else if (d.type === 'stall') {
        w.npcs.push({ kind: 'npc', id: 'merchant', station: 'stall', action: 'vending', name: SA.T('Странствующий торговец'), role: SA.T('Броня, оружие и диковинки'), x, y, reach: 72, stock: merchantStock(w, floor),
          title: SA.T('Странствующий торговец'), sub: SA.T('покупки выпадут на пол перед лавкой') });
      } else if (d.type === 'stablepen') {
        // загон: маунт этажа (не праздничный) — сесть кнопкой атаки, ездить до конца уровня
        const floor = w.level ? w.level.floor : 1, M = data().sys.mounts;
        const pool = Object.keys(M).filter((id) => !M[id].season && (M[id].floor || 1) <= floor);
        w.npcs.push({ kind: 'npc', id: 'pen', station: 'stablepen', name: SA.T('Загон'), role: SA.T('Маунт на этот уровень'), x, y, reach: 1 });
        if (pool.length) w.spawnMount(w.rng.pick(pool), x, y + 52, { wild: true });
      } else if (d.type === 'ev_camp') {
        // лагерь: двое героев, которых нет в отряде, — нанять на весь забег
        const lvl = w.level ? w.level.lvl : 1, taken = new Set(w.heroes.map((h) => h.id)), DD2 = data();
        const pool = DD2.heroOrder.filter((id) => !taken.has(id) && DD2.heroes[id].art), offers = [];
        while (offers.length < 2 && pool.length) offers.push(pool.splice(w.rng.int(0, pool.length - 1), 1)[0]);
        w.npcs.push({ kind: 'npc', id: 'camp', station: 'ev_camp', event: 'camp', action: 'camp', name: SA.T('Лагерь наёмников'), role: SA.T('Союзник на забег за монеты'), x, y, reach: 72, offers, lvl, price: Math.round((90 + 30 * lvl) / 10) * 10 });
      } else if (d.event) {
        const EV = { traveler: [SA.T('Раненый путник'), SA.T('Просит зелье')], fortune: [SA.T('Гадалка'), SA.T('Судьба за монеты')], alchemist: [SA.T('Алхимик'), SA.T('Сила за здоровье')], slots: [SA.T('Игровой автомат'), SA.T('Испытайте удачу')] }[d.event];
        const lvl = w.level ? w.level.lvl : 1;
        w.npcs.push({ kind: 'npc', id: 'event', station: d.type, action: 'event', event: d.event, name: EV[0], role: EV[1], x, y, reach: 66, used: false, spins: 0, price: Math.round((15 + 6 * lvl) / 5) * 5 });
      } else if (d.type === 'seal') {
        w.npcs.push({ kind: 'npc', id: 'trial', station: 'seal', action: 'trial', name: SA.T('Печать испытания'), role: SA.T('Волны стражей → редкий сундук'), x, y, reach: 66, room: d.room, used: false });
      }
    }
    // тайная комната: редкий сундук (монеты, зелья, предмет забега, редкое оружие или броня)
    for (const r of nav.rooms) {
      if (r.type !== 'secret') continue;
      const pt = nav.safeDrop(r.x, r.y, 12); if (!pt) continue;
      const lvl = w.level ? w.level.lvl : 1;
      const contents = [{ kind: 'coin', n: Math.round(70 * (1 + 0.3 * (lvl - 1))) }, { kind: 'item', id: 'potion_s', n: 2 }, { kind: 'item', id: w.rng.pick(Object.keys(data().pickups)), n: 1 }, { kind: 'item', id: PF().rndSeed(() => w.rng.next()), n: 1 }];
      contents.push(w.rng.chance(0.55) ? { kind: 'weapon', id: pickWeapon(w.rng, floor, w.rng.chance(0.25) ? 'epic' : 'rare'), n: 1 } : { kind: 'item', id: dg.armorFor ? dg.armorFor(floor) : 'a_cloak', n: 1 });
      w.chests.push({ kind: 'chest', rare: true, secret: true, x: pt[0], y: pt[1], opened: false, openT: 0, contents });
    }
    // тайник — сундук в центре своей комнаты
    for (const r of nav.rooms) {
      if (r.type !== 'chest') continue;
      const pt = nav.safeDrop(r.x, r.y, 12); if (!pt) continue;
      const L = w.level, lvl = L ? L.lvl : 1;
      const contents = [{ kind: 'coin', n: Math.round(40 * (1 + 0.3 * (lvl - 1))) }, { kind: 'item', id: dg.floorMat(), n: 2 }];
      if (w.rng.chance(0.5)) contents.push({ kind: 'weapon', id: pickWeapon(w.rng, floor, 'uncommon'), n: 1 });
      if (w.rng.chance(0.5)) contents.push({ kind: 'item', id: 'potion_s', n: 1 });
      w.chests.push({ kind: 'chest', stash: true, x: pt[0], y: pt[1], opened: false, openT: 0, contents });
    }
  }

  // Оружие этажа нужной редкости (если такой нет — ближайшей доступной).
  function pickWeapon(rng, floor, rarity) {
    const D = data();
    let k = RAR.indexOf(rarity);
    for (let tries = 0; tries < 8; tries++) {
      const r = RAR[Math.max(0, Math.min(3, k))];
      const ids = Object.keys(D.weapons).filter((id) => D.weapons[id].floor === floor && D.weapons[id].rarity === r && !D.weapons[id].relic);
      if (ids.length) return rng.pick(ids);
      const any = Object.keys(D.weapons).filter((id) => D.weapons[id].rarity === r && !D.weapons[id].relic && Math.abs(D.weapons[id].floor - floor) <= 1);
      if (any.length) return rng.pick(any);
      k += tries % 2 ? 1 : -1;
    }
    return rng.pick(Object.keys(D.weapons).filter((id) => !D.weapons[id].relic));
  }

  // Ассортимент автомата: три оружия разной редкости и зелье.
  function vendingStock(w, floor) {
    const rng = w.rng, out = [];
    const roll = () => { const r = rng.next(); return r < 0.5 ? 'common' : r < 0.84 ? 'uncommon' : r < 0.97 ? 'rare' : 'epic'; };
    const seen = new Set();
    for (let i = 0; i < 3; i++) {
      let id = pickWeapon(rng, floor, roll());
      for (let t = 0; t < 4 && seen.has(id); t++) id = pickWeapon(rng, floor, roll());
      seen.add(id);
      const def = data().weapons[id], k = { common: 0.7, uncommon: 0.8, rare: 0.95, epic: 1.2 }[def.rarity] || 1;
      out.push({ kind: 'weapon', id, roll: PF().rollWeapon(id, () => rng.next()), price: Math.max(40, Math.round(PF().coinPrice(id) * k / 5) * 5), sold: false });
    }
    out.push({ kind: 'item', id: rng.chance(0.5) ? 'potion_l' : 'potion_s', n: 2, price: 0, sold: false });
    out[3].price = data().consumables[out[3].id].price * 2;
    return out;
  }

  // Лавка странствующего торговца: две вещи брони этажа, редкое (иногда высшее) оружие, предмет забега, большое зелье.
  function merchantStock(w, floor) {
    const rng = w.rng, D = data(), out = [];
    const arm = Object.keys(D.armor).filter((id) => { const f = D.armor[id].floor || 1; return f <= floor && f >= floor - 1; });
    for (let i = 0; i < 2 && arm.length; i++) {
      const id = arm.splice(rng.int(0, arm.length - 1), 1)[0], a = D.armor[id];
      out.push({ kind: 'armor', id, n: 1, price: Math.max(30, Math.round((a.price || a.def * 20) * 0.35 / 5) * 5), sold: false });
    }
    const wid = pickWeapon(rng, floor, rng.chance(0.25) ? 'epic' : 'rare');
    out.push({ kind: 'weapon', id: wid, roll: PF().rollWeapon(wid, () => rng.next()), price: Math.max(60, Math.round(PF().coinPrice(wid) * 0.85 / 5) * 5), sold: false });
    out.push({ kind: 'pickup', id: rng.pick(Object.keys(D.pickups)), n: 1, price: 25 + floor * 10, sold: false });
    out.push({ kind: 'item', id: 'potion_l', n: 1, price: D.consumables.potion_l.price * 2, sold: false });
    const seed = PF().rndSeed(() => rng.next());
    out.push({ kind: 'item', id: seed, n: 1, price: 40 + Math.round(D.seeds[seed].grow * 0.8 / 5) * 5, sold: false });   // семя для сада
    return out;
  }

  // Покупка из автомата: оружие выпадает на пол перед автоматом — его подбирают кнопкой атаки (в руках — два оружия).
  // У торговца так же падают броня и предметы забега (броня — находка забега, надевается, если крепче).
  function buy(pr, st, idx, w) {
    const it = st.stock[idx];
    if (!it || it.sold) return SA.T('Уже продано');
    if (pr.coins < it.price) return SA.T('Не хватает монет');
    if ((it.kind === 'armor' || it.kind === 'pickup') && w) w.dropLoot(st.x, st.y + 26, 'item', it.id, 1);
    else if (it.kind === 'weapon') {
      if (w) w.dropLoot(st.x, st.y + 26, 'item', it.id, 1, it.roll);
      else if (!PF().addWeaponDrop(pr, it.id, it.roll, false, true)) return SA.T('Склад полон');
    } else if (!PF().addItem(pr, it.id, it.n)) return SA.T('Склад полон');
    pr.coins -= it.price;
    it.sold = true;
    return null;
  }

  // ---------- переплавильня ----------
  // Подошёл, нажал атаку — оружие из рук ложится в печь; дальше выбор: фрагменты или оружие получше.
  // Одна плавка на печь за уровень; последнее оружие в печь не кладётся.
  const equipped = (pr, uid) => uid === pr.equip.weapon || pr.sets.some((s) => s.weapon === uid);
  function meltable(pr) {
    const D = data();
    return pr.items.filter((i) => D.weapons[i.id] && !equipped(pr, i.uid) && !D.weapons[i.id].relic);
  }
  function meltGain(inst) {
    const D = data(), def = D.weapons[inst.id], f = def.floor || 1;
    const mats = Object.keys(D.materials).filter((m) => D.materials[m].floor === f && !/heart|core|token/.test(m));
    const r = RAR.indexOf(def.rarity);
    return { mat: mats[(inst.id.length + r) % mats.length], n: 2 + r * 2 + (inst.plus || 0), coins: Math.round(15 * (1 + r) * Math.pow(1.6, f - 1)) };
  }
  // Положить оружие из рук в печь: в руки переходит второе.
  function load(pr, st) {
    if (st.used) return SA.T('Печь остывает — одна плавка на уровень');
    if (st.held) return null;
    const A = pr.activeSet, other = 1 - A, uid = pr.sets[A].weapon, inst = PF().itemByUid(pr, uid);
    if (!inst) return SA.T('Нет оружия в руках');
    if (!pr.sets[other].weapon) return SA.T('Нельзя расплавить последнее оружие — сначала подберите второе');
    if (data().weapons[inst.id].relic) return SA.T('Реликвию не расплавить');
    st.held = uid; st.slot = A;
    pr.sets[A].weapon = null;
    PF().setActiveSet(pr, other);
    return null;
  }
  // Забрать оружие обратно (окно закрыли без выбора).
  function unload(pr, st) {
    if (!st.held) return;
    const slot = pr.sets[st.slot].weapon ? 1 - st.slot : st.slot;
    pr.sets[slot].weapon = st.held;
    PF().setActiveSet(pr, slot);
    st.held = null;
  }
  // «Оружие получше»: редкость на ступень выше (этаж тот же); высшее — то же оружие с улучшением +1.
  function upgradeInfo(pr, st) {
    const D = data(), inst = PF().itemByUid(pr, st.held);
    if (!inst) return { err: SA.T('Нет предмета') };
    const def = D.weapons[inst.id], r = RAR.indexOf(def.rarity);
    if (r >= 3) return { same: true, plus: Math.min(D.upgrade.max, (inst.plus || 0) + 1), floor: def.floor, rarity: def.rarity, temp: !!inst.temp };
    return { rarity: RAR[r + 1], floor: def.floor, temp: !!inst.temp };
  }
  function melt(pr, st) {
    const inst = PF().itemByUid(pr, st.held);
    if (!inst) return { err: SA.T('Нет предмета') };
    const g = meltGain(inst);
    pr.items = pr.items.filter((i) => i.uid !== inst.uid);
    PF().addItem(pr, g.mat, g.n);
    pr.coins += g.coins;
    st.held = null; st.used = true;
    return { gain: g };
  }
  function upgrade(pr, st, rng) {
    const info = upgradeInfo(pr, st);
    if (info.err) return info;
    const inst = PF().itemByUid(pr, st.held), slot = pr.sets[st.slot].weapon ? 1 - st.slot : st.slot;
    let out;
    if (info.same) { inst.plus = info.plus; out = inst; }
    else {
      const rnd = rng || { pick: (a) => a[Math.floor(Math.random() * a.length)], next: Math.random };
      const id = pickWeapon(rnd, info.floor, info.rarity);
      pr.items = pr.items.filter((i) => i.uid !== inst.uid);
      out = PF().addWeaponDrop(pr, id, PF().rollWeapon(id, () => rnd.next()), info.temp, true);
    }
    pr.sets[slot].weapon = out.uid;
    PF().setActiveSet(pr, slot);
    st.held = null; st.used = true;
    return { id: out.id, inst: out };
  }
  // Два оружия одной редкости → одно редкостью выше (для склада и тестов).
  function fuseInfo(pr, uids) {
    const D = data();
    if (uids.length !== 2) return { err: SA.T('Положите в печь два оружия') };
    const a = PF().itemByUid(pr, uids[0]), b = PF().itemByUid(pr, uids[1]);
    if (!a || !b) return { err: SA.T('Нет предмета') };
    const ra = D.weapons[a.id].rarity, rb = D.weapons[b.id].rarity;
    if (ra !== rb) return { err: SA.T('Нужна одинаковая редкость') };
    if (ra === 'epic') return { err: SA.T('Высшее оружие уже не улучшить') };
    return { rarity: RAR[RAR.indexOf(ra) + 1], floor: Math.max(D.weapons[a.id].floor, D.weapons[b.id].floor), temp: !!(a.temp || b.temp) };
  }
  function fuse(pr, uids, rng) {
    const info = fuseInfo(pr, uids);
    if (info.err) return info;
    const ok = meltable(pr);
    if (uids.some((u) => !ok.some((i) => i.uid === u))) return { err: SA.T('Это оружие нельзя переплавить') };
    const rnd = rng || { pick: (a) => a[Math.floor(Math.random() * a.length)], next: Math.random };
    const id = pickWeapon(rnd, info.floor, info.rarity);
    pr.items = pr.items.filter((i) => !uids.includes(i.uid));
    const inst = PF().addWeaponDrop(pr, id, PF().rollWeapon(id, () => rnd.next()), info.temp, true);   // два ушли, одно пришло: место есть всегда
    return { id, inst };
  }

  // ---------- события в данже ----------
  // Возвращает {text, bless} — bless: подпись выбора благословения (его показывает интерфейс), иначе null.
  function eventAct(w, st, act) {
    const pr = w.profile, h = w.player, rng = w.rng, floor = w.level ? w.level.floor : 1;
    const drop = (kind, id) => kind === 'weapon' ? w.dropWeapon(st.x, st.y + 26, id) : w.dropLoot(st.x, st.y + 26, kind, id, 1);
    switch (st.event) {
      case 'traveler': {
        const pot = act === 'big' ? 'potion_l' : 'potion_s';
        if (st.used || !(pr.stacks[pot] > 0)) return { text: SA.T('Нет зелья') };
        pr.stacks[pot]--; st.used = true;
        if (rng.chance(0.5)) { drop('weapon', pickWeapon(rng, floor, act === 'big' ? 'epic' : 'rare')); return { text: SA.T('Путник отдал вам своё оружие') }; }
        return { text: SA.T('Путник благословил вас'), bless: SA.T('Благодарность путника') };
      }
      case 'fortune': {
        if (st.used) return { text: SA.T('Гадалка уже сказала своё') };
        if (pr.coins < st.price) return { text: SA.T('Не хватает монет') };
        pr.coins -= st.price; st.used = true;
        const r = rng.next();
        if (r < 0.3) return { text: SA.T('«Тебя ждёт сила»'), bless: SA.T('Предсказание гадалки') };
        if (r < 0.55) { for (let i = 0; i < 4; i++) w.dropLoot(st.x, st.y + 26, 'coin', null, Math.ceil(st.price / 2)); return { text: SA.T('«Золото вернётся вдвойне»') }; }
        if (r < 0.75) { drop('item', rng.pick(Object.keys(data().pickups))); return { text: SA.T('«Удача у твоих ног»') }; }
        if (r < 0.9) { for (let i = 0; i < 3; i++) drop('orb_e'); drop('orb_h'); return { text: SA.T('«Звёзды на твоей стороне»') }; }
        h.status.curse = 8;
        return { text: SA.T('«Дурной знак…» — проклятие на 8 с') };
      }
      case 'alchemist': {
        if (act === 'buy') {
          const price = data().consumables.potion_l.price * 2;
          if (pr.coins < price) return { text: SA.T('Не хватает монет') };
          pr.coins -= price; pr.stacks.potion_l = (pr.stacks.potion_l || 0) + 1;
          return { text: SA.T('Куплено: большое зелье') };
        }
        if (st.used) return { text: SA.T('Эликсир допит') };
        if (h.hp <= h.maxHp * 0.25) return { text: SA.T('Слишком мало здоровья') };
        h.hp = Math.max(1, Math.round(h.hp - h.maxHp * 0.2)); st.used = true;
        w.emit('fx', { kind: 'poof', x: h.x, y: h.y - 20, color: '#9be22d' });
        return { text: SA.T('Эликсир жжёт… и даёт силу'), bless: SA.T('Эликсир алхимика') };
      }
      case 'slots': {
        const price = Math.round(st.price * Math.pow(1.3, st.spins) / 5) * 5;
        if (pr.coins < price) return { text: SA.T('Не хватает монет') };
        pr.coins -= price; st.spins++;
        const sym = ['🍒', '🔔', '⭐', '💎', '7'], r = rng.next();
        let reels, text;
        if (r < 0.45) { reels = [0, 1, 2].map(() => rng.pick(sym)); if (reels[0] === reels[1] && reels[1] === reels[2]) reels[2] = sym[(sym.indexOf(reels[2]) + 1) % 5]; text = SA.T('Пусто'); }
        else if (r < 0.7) { reels = ['🍒', '🍒', '🍒']; for (let i = 0; i < 3; i++) w.dropLoot(st.x, st.y + 26, 'coin', null, Math.ceil(price * 2 / 3)); text = SA.T('Монеты ×2!'); }
        else if (r < 0.85) { reels = ['⭐', '⭐', '⭐']; drop('orb_e'); drop('orb_e'); drop('orb_h'); text = SA.T('Сферы!'); }
        else if (r < 0.95) { reels = ['🔔', '🔔', '🔔']; drop('item', rng.pick(Object.keys(data().pickups))); text = SA.T('Предмет забега!'); }
        else { reels = ['7', '7', '7']; drop('weapon', pickWeapon(rng, floor, 'rare')); for (let i = 0; i < 5; i++) w.dropLoot(st.x, st.y + 26, 'coin', null, price); text = SA.T('ДЖЕКПОТ!'); }
        return { text, reels, next: Math.round(st.price * Math.pow(1.3, st.spins) / 5) * 5 };
      }
    }
    return { text: '' };
  }

  // Автомат удачи в хабе: попытка за монеты — материалы, зелья, семена, корм, жетон, оружие (обычное — высшее).
  const LUCK_PRICE = 150;
  function luckSpin(pr, rnd) {
    rnd = rnd || Math.random;
    if (pr.coins < LUCK_PRICE) return { err: SA.T('Не хватает монет') };
    if (pr.items.length >= PF().INV_CAP) return { err: SA.T('Склад полон — продайте лишнее у торговца') };   // может выпасть оружие
    pr.coins -= LUCK_PRICE;
    const D = data(), floor = PF().maxFloorUnlocked(pr), r = rnd() * 100, out = [];
    const rng = { pick: (a) => a[Math.floor(rnd() * a.length)], next: rnd };
    const give = (id, n) => { if (PF().addItem(pr, id, n)) out.push({ id, n }); };
    let sym = ['🍒', '🍒', '🔔'], tier = 'common';
    if (r < 30) { const mats = Object.keys(D.materials).filter((m) => D.materials[m].floor && D.materials[m].floor <= floor && !/heart|core|token/.test(m)); if (mats.length) give(rng.pick(mats), 2 + Math.floor(rnd() * 2)); sym = ['🔔', '🍒', '🔔']; }
    else if (r < 50) { give('potion_s', 2); if (rnd() < 0.3) give('potion_l', 1); sym = ['🍒', '🍒', '🍒']; }
    else if (r < 65) { give(PF().rndSeed(rnd), 2); sym = ['🍀', '🍀', '🍒']; }
    else if (r < 75) { give('pet_food', 3); sym = ['🍒', '🔔', '🍒']; }
    else if (r < 85) { give('skill_token', 1); sym = ['⭐', '⭐', '🔔']; tier = 'good'; }
    else {
      const rar = r < 93 ? 'uncommon' : r < 98 ? 'rare' : 'epic', id = pickWeapon(rng, floor, rar);
      if (PF().addWeaponDrop(pr, id, PF().rollWeapon(id, rnd), false)) out.push({ id, n: 1 });
      sym = rar === 'epic' ? ['7', '7', '7'] : rar === 'rare' ? ['💎', '💎', '💎'] : ['⭐', '⭐', '⭐']; tier = rar;
    }
    pr.stats.luck = (pr.stats.luck || 0) + 1;
    return { out, sym, tier };
  }

  return { setup, vendingStock, buy, eventAct, luckSpin, LUCK_PRICE, meltable, meltGain, load, unload, upgradeInfo, melt, upgrade, fuseInfo, fuse, pickWeapon };
})();
