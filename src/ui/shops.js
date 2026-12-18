// Лавки хаба одним макетом: торговец, лавочница, кузнец. Слева — категории, в середине — плитки предметов с ценой,
// справа — выбранный предмет: характеристики (▲▼ — сравнение с надетым), из чего собирается («дерево»: результат сверху,
// под ним материалы и монеты) и кнопка действия; снизу — что сейчас надето.
// Дополняет SA.UI (ui.js): методы добавляются в его прототип.
(function () {
  const P = SA.UI.prototype, PF = () => SA.Profile;
  const esc = (t) => String(t).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/\x22/g, '&quot;');
  const diff = (a, b) => (a === b ? '' : ' <span class="' + (a > b ? 'up' : 'down') + '">' + (a > b ? '▲' : '▼') + Math.abs(a - b) + '</span>');
  const rcol = (D, def) => (def && def.rarity ? D.rarity[def.rarity].color : '#e8dcc4');

  // o: { name, title, cats: [[ключ, название]], cat, onCat, chips (html над плитками), tiles: [{ key, id, inst, price, badge, dim, mark }],
  //      sel, onSel, detail (html правой части), bind (после вставки: свои обработчики), empty }
  P.mshop = function (o) {
    const D = this.D, pr = this.game.profile;
    const tile = (t) => {
      const def = PF().itemDef(t.id) || {};
      return '<button class="mtile' + (t.key === o.sel ? ' on' : '') + (t.dim ? ' dim' : '') + (t.mark ? ' mark' : '') + '" data-mt="' + esc(t.key) + '" style="--rc:' + rcol(D, def) + '">' +
        SA.UIIcons.html(t.id, 'mti') + (t.badge ? '<em>' + t.badge + '</em>' : '') + (t.mark ? '<i class="mchk">✓</i>' : '') +
        '<span class="mtn">' + esc(def.name || t.id) + '</span>' + (t.price !== undefined && t.price !== '' ? '<b class="mprice">' + t.price + '</b>' : '') + '</button>';
    };
    const slot = (uid, label, on) => {
      const inst = uid && PF().itemByUid(pr, uid), def = inst && PF().itemDef(inst.id);
      return '<div class="mslot' + (on ? ' on' : '') + '" title="' + esc(label) + '" style="--rc:' + rcol(D, def) + '">' + (inst ? SA.UIIcons.html(inst.id, 'mti') + (inst.plus ? '<em>+' + inst.plus + '</em>' : '') : '<span>' + label + '</span>') + '</div>';
    };
    this.setPanel(o.name, '<div class="mset mshop">' +
      '<div class="mset-top"><button class="mback" data-close title="' + SA.T('Закрыть') + '">←</button><h2>' + o.title + '</h2><span class="mset-info"><b class="gold">' + pr.coins + ' ◉</b> · <b class="zc">' + pr.zcoin + ' zC</b></span></div>' +
      '<div class="mset-main"><nav class="mset-nav">' + o.cats.map(([k, n]) => '<button class="' + (k === o.cat ? 'on' : '') + '" data-mcat="' + k + '">' + n + '</button>').join('') + '</nav>' +
      '<div class="mshop-grid">' + (o.chips || '') + (o.tiles.length ? '<div class="mtiles">' + o.tiles.map(tile).join('') + '</div>' : '<div class="empty">' + (o.empty || SA.T('Пока пусто')) + '</div>') + '</div>' +
      '<div class="mshop-detail">' + (o.detail || '') + '</div></div>' +
      '<div class="mset-foot mequip"><span class="ml">' + SA.T('Снаряжение') + '</span>' +
      slot(pr.sets[0].weapon, SA.T('Оружие 1'), pr.activeSet === 0) + slot(pr.sets[1].weapon, SA.T('Оружие 2'), pr.activeSet === 1) +
      slot(pr.equip.armor, SA.T('Броня')) + slot(pr.equip.helmet, SA.T('Шлем')) + '</div></div>', true);
    const box = this.el.panelBox;
    box.querySelectorAll('[data-mcat]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); o.onCat(b.dataset.mcat); });
    box.querySelectorAll('[data-mt]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); o.onSel(b.dataset.mt); });
    if (o.bind) o.bind(box);
  };
  // Выбранная плитка: прежняя, если она ещё есть, иначе первая.
  const pick = (tiles, cur) => (tiles.some((t) => t.key === cur) ? cur : tiles.length ? tiles[0].key : null);

  // Карточка предмета справа: значок, название цветом редкости, характеристики со сравнением с надетым.
  P.mdetail = function (id, inst, tail) {
    const D = this.D, pr = this.game.profile, def = PF().itemDef(id), kind = PF().itemKind(id);
    let sub = '', st = '';
    if (kind === 'weapon') {
      const cls = D.classes[def.cls], el = D.elements[def.el], shown = inst || { id, plus: 0 };
      const s = PF().weaponStats(pr, shown), cur = PF().weaponStats(pr), A = PF().archOf(shown);
      sub = cls.name + ' · ' + this.elChip(def.el) + (def.floor ? SA.T(' · этаж ') + def.floor : '');
      st = '<div class="mstat"><span>ATK</span><b>' + s.atk + diff(s.atk, cur.atk) + '</b></div><div class="mstat"><span>' + SA.T('Дальность') + '</span><b>' + cls.range + '</b></div>' +
        (shown.plus ? '<div class="mstat"><span>' + SA.T('Улучшение') + '</span><b class="plus">+' + shown.plus + '</b></div>' : '') +
        '<div class="mtext"><span class="arch">' + A.name + ':</span> ' + A.desc + this.extrasText(inst) + '</div>' +
        (el.strong.length ? '<div class="mtext small"><span class="up">' + SA.T('сильно: ') + el.strong.map((k) => D.elements[k].name).join(', ') + '</span>' + (el.resisted.length ? ' · <span class="down">' + SA.T('слабо: ') + el.resisted.map((k) => D.elements[k].name).join(', ') + '</span>' : '') + '</div>' : '');
    } else if (kind === 'armor') {
      const head = PF().isHelmet(id), cur = (head ? PF().helmetDef(pr) : PF().armorDef(pr)) || { def: 0 };
      sub = (head ? SA.T('Шлем') : SA.T('Броня')) + (def.floor ? SA.T(' · этаж ') + def.floor : '');
      st = '<div class="mstat"><span>DEF</span><b>' + def.def + diff(def.def, cur.def) + '</b></div>';
    } else if (kind === 'consumable') { sub = SA.T('Расходник'); st = '<div class="mtext">' + def.desc + '</div>'; }
    else if (id === 'pet_food') { sub = SA.T('Корм'); st = '<div class="mtext">' + SA.T('Развивает питомцев в питомнике') + '</div>'; }
    else if (kind === 'material') { sub = SA.T('Материал этажа ') + (def.floor || '—'); st = '<div class="mtext small">' + SA.T('Где взять: ') + this.matSource(id) + '</div>'; }
    return '<div class="mdet-head">' + SA.UIIcons.html(id, 'mdi') + '<div><b style="color:' + rcol(D, def) + '">' + esc(def.name) + (inst && inst.temp ? SA.T(' <span class="tempTag">находка</span>') : '') + '</b><small>' + sub + '</small></div></div>' +
      '<div class="mdet-stats">' + st + '</div>' + (tail || '');
  };
  P.matSource = function (m) {
    const D = this.D, f = D.materials[m] ? D.materials[m].floor : '—';
    const who = Object.keys(D.enemies).filter((e) => D.enemies[e].drops.some((d) => d[0] === m)).map((e) => D.enemies[e].name);
    return (who.length ? who.slice(0, 2).join(', ') : SA.T('сундуки и боссы')) + SA.T(' (этаж ') + f + ')';
  };
  // «Дерево» сборки: результат сверху, линии к материалам снизу (есть/нужно), монеты.
  P.mtree = function (topId, topBadge, parts, coins) {
    const pr = this.game.profile;
    return '<div class="mtree"><div class="mtt">' + SA.T('Синтез') + '</div><div class="mtop">' + SA.UIIcons.html(topId, 'mti') + (topBadge ? '<em>' + topBadge + '</em>' : '') + '</div>' +
      '<div class="mlinks" style="--n:' + (parts.length + (coins ? 1 : 0)) + '"></div><div class="mparts">' +
      parts.map((p) => { const have = PF().count(pr, p.id); return '<div class="mpart' + (have >= p.n ? ' ok' : '') + '" title="' + esc(SA.T('Где взять: ') + this.matSource(p.id)) + '">' + SA.UIIcons.html(p.id, 'mti') + '<b>' + have + '/' + p.n + '</b><small>' + esc(this.D.materials[p.id] ? this.D.materials[p.id].name : p.id) + '</small></div>'; }).join('') +
      (coins ? '<div class="mpart coin' + (pr.coins >= coins ? ' ok' : '') + '"><span class="mcoin">◉</span><b>' + coins + '</b><small>' + SA.T('монеты') + '</small></div>' : '') + '</div></div>';
  };
  const actBtn = (id, text, price, kind, dis) => '<div class="mdet-act">' + (price !== undefined ? '<span class="mprice big">' + price + '</span>' : '') + '<button class="btn big ' + (kind || 'go') + '" id="' + id + '"' + (dis ? ' disabled' : '') + '>' + text + '</button></div>';

  // ---------- торговец ----------
  P.panelShop = function () {
    const D = this.D, pr = this.game.profile;
    const cat = this.shopCat || 'rec', cls = this.shopCls || 'all', redraw = () => this.panelShop();
    let tiles = [], chips = '', detail = '';
    if (cat === 'sell') {
      for (const it of pr.items) {
        if (PF().equipped(pr, it.uid) || it.temp) continue;
        const def = PF().itemDef(it.id); if (def.relic) continue;
        tiles.push({ key: 'i:' + it.uid, id: it.id, inst: it, price: '+' + PF().sellPrice(it.id, it.plus) + ' ◉', badge: it.plus ? '+' + it.plus : '' });
      }
      for (const id in pr.stacks) {
        if (!pr.stacks[id] || !D.materials[id] || id === 'skill_token') continue;
        tiles.push({ key: 's:' + id, id, price: '+' + PF().sellPrice(id) + ' ◉', badge: '×' + pr.stacks[id] });
      }
    } else {
      const w = PF().weaponStats(pr), arm = PF().armorDef(pr) || { def: 0 }, helm = PF().helmetDef(pr) || { def: 0 };
      for (const s of PF().shopList(pr)) {
        const k = PF().itemKind(s.id), def = PF().itemDef(s.id), head = PF().isHelmet(s.id);
        const better = k === 'weapon' ? D.weapons[s.id].cls === w.clsId && def.atk > w.atk : k === 'armor' && def.def > (head ? helm.def : arm.def);
        if (cat === 'rec' && !better) continue;
        if (cat === 'weapon' && (k !== 'weapon' || (cls !== 'all' && def.cls !== cls))) continue;
        if (cat === 'armor' && (k !== 'armor' || head)) continue;
        if (cat === 'helmet' && !head) continue;
        tiles.push({ key: 'b:' + s.id, id: s.id, price: s.price + ' ◉', dim: pr.coins < s.price, cost: s.price, badge: def.floor ? SA.T('эт.') + def.floor : '' });
      }
      if (cat === 'weapon') chips = '<div class="tabs small mchips">' + [['all', SA.T('Все классы')]].concat(Object.keys(D.classes).map((c) => [c, D.classes[c].name])).map(([k, n]) => '<button class="tab' + (k === cls ? ' on' : '') + '" data-cls="' + k + '">' + n + '</button>').join('') + '</div>';
    }
    const sel = this.shopSel = pick(tiles, this.shopSel), t = tiles.find((x) => x.key === sel);
    if (t && cat === 'sell') detail = this.mdetail(t.id, t.inst, actBtn('mAct', SA.T('Продать'), t.price, 'alt'));
    else if (t) detail = this.mdetail(t.id, null, actBtn('mAct', pr.coins < t.cost ? SA.T('Не хватает монет') : SA.T('Купить'), t.price, 'go', pr.coins < t.cost));
    this.mshop({
      name: 'shop', title: SA.T('Торговец'), cat, sel, chips, tiles, detail,
      cats: [['rec', SA.T('Лучше надетого')], ['weapon', SA.T('Оружие')], ['armor', SA.T('Броня')], ['helmet', SA.T('Шлемы')], ['sell', SA.T('Продать')]],
      empty: cat === 'rec' ? SA.T('Лучше надетого в лавке ничего нет — загляните в другие разделы') : cat === 'sell' ? SA.T('Нечего продать') : SA.T('Пока пусто'),
      onCat: (k) => { this.shopCat = k; redraw(); }, onSel: (k) => { this.shopSel = k; redraw(); },
      bind: (box) => {
        box.querySelectorAll('[data-cls]').forEach((b) => b.onclick = () => { this.shopCls = b.dataset.cls; redraw(); });
        const a = box.querySelector('#mAct');
        if (a && t) a.onclick = () => {
          if (t.key.startsWith('b:')) this.actEquip(() => PF().buy(pr, t.id, t.cost), SA.T('Куплено'), redraw);
          else if (t.key.startsWith('i:')) this.act(PF().sellInstance(pr, t.inst.uid), SA.T('Продано'), redraw);
          else this.act(PF().sellStack(pr, t.id, 1), SA.T('Продано'), redraw);
        };
      },
    });
  };

  // ---------- лавочница ----------
  P.panelGrocer = function () {
    const pr = this.game.profile, cat = this.grocerCat || 'all', redraw = () => this.panelGrocer();
    const tiles = PF().consumableList().filter((s) => cat === 'all' || (cat === 'food') === (s.id === 'pet_food'))
      .map((s) => ({ key: s.id, id: s.id, price: s.price + ' ◉', cost: s.price, dim: pr.coins < s.price, badge: '×' + PF().count(pr, s.id) }));
    const sel = this.grocerSel = pick(tiles, this.grocerSel), t = tiles.find((x) => x.key === sel);
    this.mshop({
      name: 'grocer', title: SA.T('Лавочница'), cat, sel, tiles,
      cats: [['all', SA.T('Всё')], ['potion', SA.T('Зелья')], ['food', SA.T('Корм')]],
      detail: t ? this.mdetail(t.id, null, '<div class="mtext small">' + SA.T('Есть: ') + PF().count(pr, t.id) + '</div>' + actBtn('mAct', pr.coins < t.cost ? SA.T('Не хватает монет') : SA.T('Купить'), t.price, 'go', pr.coins < t.cost)) : '',
      onCat: (k) => { this.grocerCat = k; redraw(); }, onSel: (k) => { this.grocerSel = k; redraw(); },
      bind: (box) => { const a = box.querySelector('#mAct'); if (a && t) a.onclick = () => this.act(PF().buy(pr, t.id, t.cost), SA.T('Куплено'), redraw); },
    });
  };

  // ---------- кузнец ----------
  P.panelSmith = function () {
    const D = this.D, pr = this.game.profile, tab = this.smithTab || 'craft', redraw = () => this.panelSmith();
    const weapons = pr.items.filter((i) => D.weapons[i.id] && !i.temp);
    let tiles = [], detail = '', chips = '', run = null;
    if (tab === 'craft') {
      D.recipes.forEach((r, i) => { if (PF().recipeAvailable(pr, r)) tiles.push({ key: 'cr' + i, id: r.out, price: r.coins + ' ◉', dim: !PF().canCraft(pr, r), r, i }); });
    } else if (tab === 'up' || tab === 'mod') {
      tiles = weapons.map((it) => ({ key: 'w:' + it.uid, id: it.id, inst: it, badge: it.plus ? '+' + it.plus : '', price: tab === 'up' && (it.plus || 0) >= D.upgrade.max ? SA.T('МАКС') : '' }));
    } else {
      const sel = (this.fuseSel || []).filter((u) => PF().itemByUid(pr, u));
      this.fuseSel = sel;
      tiles = SA.Stations.meltable(pr).filter((i) => !i.temp).map((it) => ({ key: 'f:' + it.uid, id: it.id, inst: it, badge: it.plus ? '+' + it.plus : '', mark: sel.includes(it.uid) }));
      chips = '<div class="psub">' + SA.T('Выберите два оружия одной редкости — получится одно оружие редкостью выше (этаж — старший из двух).') + '</div>';
    }
    const sel = this.smithSel = tab === 'fuse' ? null : pick(tiles, this.smithSel), t = tiles.find((x) => x.key === sel);
    if (tab === 'craft' && t) {
      const r = t.r;
      detail = this.mdetail(r.out, null, this.mtree(r.out, '', Object.keys(r.mat).map((m) => ({ id: m, n: r.mat[m] })), r.coins) +
        actBtn('mAct', SA.T('Создать'), r.coins + ' ◉', 'go', !PF().canCraft(pr, r)));
      run = () => this.actEquip(() => PF().craft(pr, r), SA.T('Создано!'), redraw);
    } else if (tab === 'up' && t) {
      const it = t.inst, max = (it.plus || 0) >= D.upgrade.max;
      if (max) detail = this.mdetail(it.id, it, '<div class="mtext">' + SA.T('Улучшено до предела') + '</div>');
      else {
        const c = PF().upgradeCost(it), next = Object.assign({}, it, { plus: (it.plus || 0) + 1 });
        const a0 = PF().weaponStats(pr, it).atk, a1 = PF().weaponStats(pr, next).atk;
        detail = this.mdetail(it.id, it, '<div class="mstat"><span>' + SA.T('После улучшения') + '</span><b>ATK ' + a0 + ' → ' + a1 + diff(a1, a0) + '</b></div>' +
          this.mtree(it.id, '+' + ((it.plus || 0) + 1), [{ id: c.mat, n: c.n }], c.coins) +
          actBtn('mAct', SA.T('Улучшить +1'), c.coins + ' ◉', 'go'));   // нехватку объяснит сообщение
        run = () => this.act(PF().upgrade(pr, it.uid), SA.T('Улучшено!'), redraw);
      }
    } else if (tab === 'mod' && t) {
      const it = t.inst, ex = it.extras || [], g = PF().dismantleGain(it);
      const can = !PF().equipped(pr, it.uid) && !D.weapons[it.id].relic;
      detail = this.mdetail(it.id, it, '<div class="mdet-btns">' +
        ex.map((e, i) => '<button class="btn alt" data-rr="' + i + '">' + SA.T('Сменить ') + D.sys.extras.find((x) => x.k === e.k).name + ' · ' + PF().rerollCost(it) + ' ◉</button>').join('') +
        (ex.length ? '' : '<div class="mtext small">' + SA.T('У этого оружия нет добавок') + '</div>') +
        (can ? '<button class="btn danger" id="mDis">' + SA.T('Разобрать: ') + D.materials[g.mat].name + ' ×' + g.n + '</button>' : '<div class="mtext small">' + SA.T('Оружие в руках не разбирается') + '</div>') + '</div>');
    } else if (tab === 'fuse') {
      const s = this.fuseSel, info = s.length === 2 ? SA.Stations.fuseInfo(pr, s) : null;
      const slotHtml = (u) => { const it = u && PF().itemByUid(pr, u); return '<div class="mfslot">' + (it ? SA.UIIcons.html(it.id, 'mti') : '<span>?</span>') + '</div>'; };
      detail = '<div class="mfuse">' + slotHtml(s[0]) + '<b>+</b>' + slotHtml(s[1]) + '</div>' +
        '<div class="mtext">' + (info ? (info.err ? '<b class="down">' + info.err + '</b>' : SA.T('Получится: ') + '<b style="color:' + D.rarity[info.rarity].color + '">' + D.rarity[info.rarity].name + '</b>' + SA.T(' оружие этажа ') + info.floor) : SA.T('Выберите два оружия слева')) + '</div>' +
        actBtn('fuseGo', SA.T('Слить'), undefined, 'go', !(info && !info.err));
    }
    this.mshop({
      name: 'smith', title: SA.T('Кузнец'), cat: tab, sel, chips, tiles, detail,
      cats: [['craft', SA.T('Создать')], ['up', SA.T('Улучшить')], ['mod', SA.T('Свойства и разборка')], ['fuse', SA.T('Слияние')]],
      onCat: (k) => { this.smithTab = k; redraw(); },
      onSel: (k) => {
        if (tab !== 'fuse') { this.smithSel = k; redraw(); return; }
        const u = k.slice(2), s = this.fuseSel || (this.fuseSel = []);
        if (s.includes(u)) s.splice(s.indexOf(u), 1); else { if (s.length >= 2) s.shift(); s.push(u); }
        redraw();
      },
      bind: (box) => {
        const a = box.querySelector('#mAct'); if (a && run) a.onclick = run;
        box.querySelectorAll('[data-rr]').forEach((b) => b.onclick = () => this.act(PF().reroll(pr, t.inst.uid, +b.dataset.rr), SA.T('Свойство изменено'), redraw));
        const d = box.querySelector('#mDis'); if (d) d.onclick = () => this.act(PF().dismantle(pr, t.inst.uid), SA.T('Разобрано'), redraw);
        const fg = box.querySelector('#fuseGo');
        if (fg) fg.onclick = () => {
          const r = SA.Stations.fuse(pr, this.fuseSel || []);
          if (r.err) { this.toast(r.err); return; }
          this.fuseSel = []; SA.Audio.play('rare'); this.game.save();
          this.toast(SA.T('Слияние: ') + D.weapons[r.id].name); redraw();
        };
      },
    });
  };
})();
