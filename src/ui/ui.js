// DOM-интерфейс: HUD, мини-карта, окна (кристалл, магазин, кузница, герои, снаряжение, питомцы, задания, награды, пауза).
SA.UI = (function () {
  const U = SA.U, PF = () => SA.Profile;
  const $ = (s) => document.querySelector(s);
  const uic = (name) => '<i class="uic uic-' + name + '"></i>';   // пиксельный значок из css/uicons.css

  // Рамка окна: герб, уголки и стальные боковины с шипами (свой рисунок, без внешних картинок).
  const CREST = '<svg class="pf-crest" viewBox="0 0 132 74"><path d="M66 70 28 58 8 22l26 12 6-30 26 26L92 4l6 30 26-12-20 36z" fill="#2a1d3d" stroke="#1a1228" stroke-width="3"/><path d="M34 34 8 22l20 36 16 5zM98 34l26-12-20 36-16 5z" fill="#f2b632" stroke="#7b4a0c" stroke-width="2"/><path d="M66 6 48 34l18 34 18-34z" fill="#bfeaff" stroke="#3a5687" stroke-width="3"/><path d="M66 6 48 34h36z" fill="#eafaff"/><path d="m66 34-9 0 9 24z" fill="#8fd2f2"/><circle cx="33" cy="52" r="7" fill="#e9e4f2" stroke="#1a1228" stroke-width="2"/><circle cx="99" cy="52" r="7" fill="#e9e4f2" stroke="#1a1228" stroke-width="2"/></svg>';
  const SIDE = (c) => '<svg class="pf-side ' + c + '" viewBox="0 0 30 112"><path d="M14 8 0 16l14 8zM14 36 0 44l14 8zM14 60 0 68l14 8zM14 88 0 96l14 8z" fill="#f4f1fa" stroke="#1a1228" stroke-width="1.6"/><rect x="13" y="2" width="16" height="108" rx="3" fill="#2d4369" stroke="#1a1228" stroke-width="2"/><g fill="#8ea6cf" stroke="#1a1228"><circle cx="21" cy="14" r="3.6"/><circle cx="21" cy="42" r="3.6"/><circle cx="21" cy="70" r="3.6"/><circle cx="21" cy="98" r="3.6"/></g></svg>';
  const FRAME = CREST + SIDE('l') + SIDE('r') + '<i class="pf-corner tl"></i><i class="pf-corner tr"></i><i class="pf-corner bl"></i><i class="pf-corner br"></i>';

  function UI(data) {
    this.D = data;
    this.game = null; this.renderer = null; this.world = null;
    this.panelOpen = null;
    this.toasts = [];
    this.floorTab = 1;
    this.crystalMode = 'story';
    this.chosenTier = {};
    this.el = {
      hud: $('#hud'), hp: $('#hpFill'), hpText: $('#hpText'), xp: $('#xpRing'), lvl: $('#lvl'), name: $('#heroName'),
      portrait: $('#portrait'), coins: $('#coins'), zcoins: $('#zcoins'), shards: $('#shards'), shardBox: $('#shardBox'), party: $('#partyFrames'), title: $('#lvlTitle'), sub: $('#lvlSub'), bossBar: $('#bossBar'), bossFill: $('#bossFill'),
      bossName: $('#bossName'), bossEl: $('#bossEl'), mini: $('#minimap'), prompt: $('#prompt'), toast: $('#toasts'), banner: $('#banner'),
      panel: $('#panel'), panelBox: $('#panelBox'), pickups: $('#pickups'), progress: $('#progress'), charge: $('#chargeBar'),
      skillBtn: $('#btnSkill'), ultBtn: $('#btnUlt'), potBtn: $('#btnPotion'), dodgeBtn: $('#btnDodge'), atkBtn: $('#btnAttack'), swapBtn: $('#btnSwap'), useIcon: $('#useIcon'),
      menuBtn: $('#btnMenu'), skillIcon: $('#skillIcon'), ultIcon: $('#ultIcon'), ultSec: $('#ultSec'), ultFill: $('#ultFill'), swapIcon: $('#swapIcon'),
      hpGhost: $('#hpGhost'), arGhost: $('#arGhost'), pips: Array.from(document.querySelectorAll('#enPips i')),
      ar: $('#arFill'), arText: $('#arText'), stText: $('#stText'), weaponIcon: $('#weaponIcon'), hpRow: $('.vit-hp'), arRow: $('.vit-ar'),
      wx: $('#wxTag'), skillSec: $('#skillSec'),
    };
    this.miniBase = null;
    this.el.panel.addEventListener('click', (e) => { if (e.target === this.el.panel && this.panelOpen && !this.modalLock) this.closePanel(); });
  }
  const P = UI.prototype;

  P.bind = function (game, renderer) {
    this.game = game; this.renderer = renderer;
    const I = SA.Input;
    I.bindButton(this.el.atkBtn, 'attack'); I.bindButton(this.el.skillBtn, 'skill'); I.bindButton(this.el.ultBtn, 'ult');
    I.bindButton(this.el.potBtn, 'potion'); I.bindButton(this.el.dodgeBtn, 'dodge'); I.bindButton(this.el.swapBtn, 'swap');
    // прицел по умолчанию: с мышью — вручную, на сенсорном экране — автоприцел (тянуть кнопку атаки можно всегда)
    const st = game.profile.settings;
    if (!st.aimMode) st.aimMode = SA.Input.touchDevice() ? 'auto' : 'manual';
    I.on('toggleAim', () => this.toggleAim());
    this.el.menuBtn.onclick = () => this.togglePause();
    const toggle = (name) => () => { if (!this.world || this.modalLock) return; this.panelOpen === name ? this.closePanel() : this.openPanel(name); };
    $('#btnEl').onclick = toggle('elements');
    $('#btnBuyZ').onclick = toggle('zshop');
    $('#btnPets').onclick = toggle('pets');
    $('#btnQuests').onclick = toggle('quests');
    $('#btnHeroes').onclick = toggle('hero');
    I.on('elements', toggle('elements'));
    I.on('pets', () => { if (this.world && this.world.kind === 'hub') toggle('pets')(); });
    I.on('quests', () => { if (this.world && this.world.kind === 'hub') toggle('quests')(); });
    I.on('heroes', () => { if (this.world && this.world.kind === 'hub') toggle('hero')(); });
    I.on('pause', () => this.togglePause());
    I.on('toggleAuto', () => this.toggleAuto());
    I.on('debug', () => { if (this.world) this.world.nav.debug = !this.world.nav.debug; });
    I.on('map', () => this.el.mini.classList.toggle('big'));
    this.el.mini.onclick = () => { SA.Audio.play('click'); this.el.mini.classList.toggle('big'); };
  };

  P.toggleAuto = function () {
    const s = this.game.profile.settings;
    s.autoAttack = !s.autoAttack;
    this.toast(SA.T('Автоатака: ') + (s.autoAttack ? SA.T('вкл') : SA.T('выкл')));
    this.game.save();
  };
  P.toggleAim = function () {
    const s = this.game.profile.settings;
    s.aimMode = s.aimMode === 'manual' ? 'auto' : 'manual';
    this.toast(s.aimMode === 'manual' ? SA.T('Прицел: вручную — мышью или перетаскиванием кнопки атаки') : SA.T('Прицел: автоматически по ближайшему врагу'));
    this.game.save();
  };
  P.togglePause = function () {
    if (!this.world || this.modalLock) return;
    if (this.panelOpen) { this.closePanel(); return; }
    this.openPanel('pause');
  };
  // «Назад» на Android — как Esc: окно закрывается (или в нём — шаг назад), в игре — пауза.
  // false — на заставке делать нечего (приложение свернётся).
  P.back = function () {
    if (this.modalLock) return true;   // выбор награды, поражение — только своими кнопками
    if (this.panelOpen) {
      const b = this.el.panelBox.querySelector('#backBtn');
      if (b) b.click(); else { SA.Audio.play('click'); this.closePanel(); }
      return true;
    }
    const title = document.getElementById('title');
    if (!this.world || (title && !title.classList.contains('hidden'))) return false;
    this.openPanel('pause');
    return true;
  };
  // Игру свернули посреди данжа — при возврате она ждёт на паузе, а не продолжает бой.
  P.autoPause = function () {
    if (this.world && this.world.kind === 'dungeon' && !this.panelOpen && !this.modalLock) this.openPanel('pause');
  };

  // ---------- сцены ----------
  P.onScene = function (kind, world) {
    this.world = world;
    this.renderer.setWorld(world);
    this.el.hud.classList.remove('hidden');
    this.el.hud.dataset.scene = kind;
    this.el.bossBar.classList.add('hidden');
    this.boss = null;
    this.buildMinimap(world);
    const hero = world.player.hero;
    this.el.portrait.src = this.D.sprites[hero.sprite].frames.down.src;
    this.el.name.textContent = hero.nick ? hero.nick : hero.name;
    this.sceneMusic = kind === 'hub' ? 'hub' : world.mode === 'abyss' ? 'abyss' : 'f' + world.level.floor;
    SA.Audio.music(this.sceneMusic);
    if (kind === 'hub') {
      this.el.title.textContent = world.hubScene === 'town' ? SA.T('Город «Небесная арка»') : world.hubScene === 'lobby' ? SA.T('Лобби «Небесная арка»') : SA.T('Хаб «Небесная арка»');
    } else {
      const L = world.level;
      this.el.title.textContent = world.mode === 'abyss' ? SA.T('Бездна кристалла') : (world.mode === 'rift' ? SA.T('Разлом · ') : L.id + ' · ') + L.name + (world.tier > 1 ? SA.T(' · ступень ') + world.tier : '') + (world.hardened ? SA.T(' · усиленный') : '');
    }
    this.closePanel(true);
    this.guideScene(kind, world);
  };

  P.onEvents = function (events) {
    for (const ev of events) {
      this.renderer.onEvent(ev);
      switch (ev.type) {
        case 'sfx': SA.Audio.play(ev.name); break;
        case 'msg': this.toast(ev.text); break;
        case 'banner': if (ev.small) this.toast('✪ ' + ev.text + (ev.sub ? ' — ' + ev.sub : '')); else this.banner(ev.text, ev.sub, ev.boss); break;
        case 'pickup': this.pickup(ev); break;
        case 'levelUp': this.toast(SA.T('Уровень ') + ev.level + '! ' + SA.T('HP и сила выросли')); break;
        case 'roomClear': this.guideEvent(ev); break;
        case 'bossStart': SA.Audio.music(this.world && this.world.level && this.world.mode !== 'abyss' ? 'f' + this.world.level.floor + 'b' : 'boss'); this.boss = ev.boss; this.el.bossBar.classList.remove('hidden'); this.el.bossName.textContent = ev.boss.name; break;
        case 'heroHit':
          if (ev.armor) { const r = this.el.arRow; r.classList.remove('hit'); void r.offsetWidth; r.classList.add('hit'); }
          break;
      }
    }
  };

  // ---------- HUD ----------
  // Запись в DOM только при изменении: каждая запись стиля или текста в каждом кадре нагружает телефон.
  const memo = new WeakMap();
  function setW(el, pct) {
    const v = Math.round(pct * 2) / 2, m = memo.get(el) || {};
    if (m.w !== v) { m.w = v; memo.set(el, m); el.style.width = v + '%'; }
  }
  function setH(el, pct) {
    const v = Math.round(pct), m = memo.get(el) || {};
    if (m.h !== v) { m.h = v; memo.set(el, m); el.style.height = v + '%'; }
  }
  function setT(el, text) {
    const m = memo.get(el) || {};
    if (m.t !== text) { m.t = text; memo.set(el, m); el.textContent = text; }
  }
  function setV(el, name, v) {
    const m = memo.get(el) || {}, k = 'v_' + name;
    if (m[k] !== v) { m[k] = v; memo.set(el, m); el.style.setProperty(name, v); }
  }
  function setC(el, cls, on) {
    const m = memo.get(el) || {}, k = 'c_' + cls;
    if (m[k] !== on) { m[k] = on; memo.set(el, m); el.classList.toggle(cls, on); }
  }
  P.frame = function () {
    // окна о сохранении ждут, пока закроются заставка и другое окно
    if ((this.loadNote || this.saveNote) && !this.panelOpen && !document.getElementById('splash')) { if (this.loadNote) this.panelLoadNote(); else this.panelSaveFail(); }
    const w = this.world; if (!w) return;
    if (this.langPending && !this.langBusy()) { const l = this.langPending; this.langPending = null; this.switchLang(l); return; }
    const p = w.player, pr = this.game.profile, D = this.D, S = D.sys;
    const hpP = 100 * Math.max(0, p.hp) / p.maxHp, arP = 100 * (p.maxArmor ? p.armor / p.maxArmor : 0);
    // «след урона»: светлая полоса догоняет шкалу с задержкой (CSS-переход)
    setW(this.el.hp, hpP); setW(this.el.hpGhost, hpP);
    setT(this.el.hpText, Math.max(0, Math.ceil(p.hp)) + '/' + p.maxHp);
    this.el.hpRow.classList.toggle('low', p.hp > 0 && p.hp < p.maxHp * 0.3);
    // броня — пластины: по одной на 10 брони (от 3 до 10); без брони строка скрыта
    const plates = p.maxArmor ? Math.max(3, Math.min(10, Math.round(p.maxArmor / 10))) : 0;
    setV(this.el.arRow, '--plates', plates || 1); setC(this.el.arRow, 'hidden', !plates);
    setW(this.el.ar, arP); setW(this.el.arGhost, arP);
    setT(this.el.arText, String(Math.floor(p.armor || 0)));
    // энергия — кристаллы: каждый равен четверти шкалы (один кувырок) и заполняется снизу вверх
    const pips = this.el.pips, per = SA.World.STAMINA_MAX / pips.length;
    for (let i = 0; i < pips.length; i++) {
      const f = Math.max(0, Math.min(1, (p.stamina - i * per) / per));
      setV(pips[i], '--f', Math.round(f * 10) / 10); setC(pips[i], 'full', f > 0.999);
    }
    setT(this.el.stText, String(Math.floor(p.stamina)));
    const lv = PF().heroLevel(pr);
    setV(this.el.xp, '--xp', Math.round(100 * PF().heroXp(pr) / PF().xpNeed(lv)));   // кольцо опыта вокруг портрета
    setT(this.el.lvl, String(lv));
    setT(this.el.coins, String(pr.coins));
    setT(this.el.zcoins, String(pr.zcoin));
    setT(this.el.shards, String(pr.shards));
    this.el.shardBox.classList.toggle('hidden', !pr.shards && w.mode !== 'abyss');
    // рамки союзников пати
    const comps = w.heroes.filter((h) => h.companion);
    if (this.partyKey !== comps.map((h) => h.id).join()) {
      this.partyKey = comps.map((h) => h.id).join();
      this.el.party.innerHTML = comps.map((h, i) => '<div class="pf" id="pf' + i + '"><img src="' + D.sprites[h.sprite].frames.down.src + '"><div><div class="pfn" data-down="' + SA.T(' — упал') + '">' + h.hero.name + '</div><div class="pfb"><div></div></div></div></div>').join('');
    }
    comps.forEach((h, i) => {
      const el = document.getElementById('pf' + i); if (!el) return;
      el.classList.toggle('down', !!h.down);
      setW(el.querySelector('.pfb div'), 100 * Math.max(0, h.hp) / h.maxHp);
    });
    // цель и прогресс — одной строкой
    let sub = '', prog = '', wx = '';
    if (w.dungeon) {
      const pg = w.dungeon.progress(), abyss = w.mode === 'abyss';
      if (abyss) { prog = SA.T('Глубина ') + pg.depth; sub = w.dungeon.finished ? SA.T('Портал: выйти с добычей или идти глубже') : ''; }
      else { prog = pg.cleared + '/' + pg.total; sub = pg.boss ? SA.T('Уровень пройден — войдите в портал') : pg.ready ? SA.T('Арена босса открыта') : ''; }
      if (w.weather) wx = D.sys.weather[w.weather].name + (w.tide ? SA.T(' · прилив: ') + D.elements[w.tide].name : '');
    } else {
      const q = pr.quests.active;
      // задание: прогресс и куда идти (в этой сцене или через ворота)
      let where = '';
      if (q) {
        const tg = SA.Quests.targets(w, pr);
        if (!tg.here.length && tg.other.length) where = ' · ' + (tg.other[0].scene === 'town' ? SA.T('идите в город через южные ворота') : SA.T('вернитесь в лобби'));
        else if (tg.here.length) where = ' · ' + SA.T('цель отмечена стрелкой');
      }
      sub = q ? S.quests[q.id].name + ': ' + SA.Quests.progressText(pr) + (w.lampT > 0 ? ' · ' + Math.ceil(w.lampT) + SA.T(' с') : '') + where
        : !pr.stats.runs ? (SA.Input.touchDevice() ? SA.T('Подойдите к кристаллу и нажмите кнопку атаки') : SA.T('Подойдите к кристаллу и нажмите J или E')) : '';
    }
    if (p.down && !p.dead) sub = SA.T('Вы упали — союзник поднимет вас за 4 с');
    // одна строка вверху: шаг обучения, иначе важная цель; пустая — скрыта
    const gs = this.guideTick(w, pr, p), line = gs && !(p.down && !p.dead) ? gs.text : sub;
    setT(this.el.sub, line);
    setC(this.el.sub, 'hidden', !line); setC(this.el.sub, 'guide', !!gs && line === gs.text);
    setT(this.el.progress, prog);
    setT(this.el.wx, wx); setC(this.el.wx, 'hidden', !wx);
    // кнопки и перезарядки
    const sk = D.skills[p.skillId];
    if (this.skillKey !== p.skillId) { this.skillKey = p.skillId; this.el.skillIcon.innerHTML = SA.UIIcons.html(p.skillId); }
    this.cd(this.el.skillBtn, p.skillCd / (sk ? sk.cd : 1), sk ? sk.name + ' (Q)' : '');
    setT(this.el.skillSec, p.skillCd > 0.4 ? String(Math.ceil(p.skillCd)) : '');
    setC(this.el.skillBtn, 'ready', !!sk && p.skillCd <= 0);
    const uid = p.ultId || p.hero.ult, ulS = D.skills[uid];
    if (this.ultKey !== uid) { this.ultKey = uid; this.el.ultIcon.innerHTML = SA.UIIcons.html(uid); }
    this.cd(this.el.ultBtn, p.ultCd / S.ult.cd, ulS.name + SA.T(' (R): нужна полная шкала и конец перезарядки'));
    setW(this.el.ultFill, 100 * p.ult / SA.World.ULT_MAX);
    setT(this.el.ultSec, p.ultCd > 0 ? String(Math.ceil(p.ultCd)) : '');
    setC(this.el.ultBtn, 'ready', p.ult >= SA.World.ULT_MAX && p.ultCd <= 0);
    this.cd(this.el.potBtn, p.potionCd / 15);
    setT(this.el.potBtn.querySelector('.cnt'), String(PF().count(pr, 'potion_s') + PF().count(pr, 'potion_l')));
    this.el.dodgeBtn.classList.toggle('dim', p.stamina < 25);
    const manual = pr.settings.aimMode === 'manual';
    document.body.classList.toggle('aim-manual', manual && w.kind === 'dungeon' && !this.panelOpen);
    // комплект: номер, значок второго оружия, ход смены
    const other = pr.sets[1 - pr.activeSet], swapKey = pr.activeSet + ':' + other.weapon;
    if (this.swapKey !== swapKey) {
      this.swapKey = swapKey;
      const inst = other.weapon && PF().itemByUid(pr, other.weapon);
      this.el.swapIcon.innerHTML = inst ? SA.UIIcons.html(inst.id) : '⇄';
      this.el.swapBtn.title = inst ? SA.T('Сменить оружие на: ') + PF().itemDef(inst.id).name + ' (X)' : SA.T('Второе оружие ещё не подобрано');
      this.el.swapBtn.classList.toggle('dim', !inst);
    }
    this.cd(this.el.swapBtn, p.swapT / S.swapTime);
    if (this.weaponKey !== p.weapon.id) { this.weaponKey = p.weapon.id; this.el.weaponIcon.innerHTML = SA.UIIcons.html(p.weapon.id); }
    // заряд оружия
    const T = S.chargeTime, ch = p.chargeT > 0.05;
    this.el.charge.classList.toggle('hidden', !ch);
    if (ch) setW(this.el.charge.firstChild, Math.min(100, 100 * p.chargeT / T));
    this.el.charge.classList.toggle('full', ch && p.chargeT >= T * 0.98);
    // питомец действует сам — отдельной кнопки на экране боя нет (питомцы настраиваются в лобби)
    // подсказка взаимодействия
    const it = w.interactTarget, use = it && !this.panelOpen && !w.enemyInReach(p);
    const useKey = use ? (it.weapon ? 'w:' + it.id : it.kind + ':' + (it.id || it.label || '')) : '';
    if (useKey !== this.useKey) {
      this.useKey = useKey;
      if (use) {
        let txt, ico;
        if (it.weapon) { const def = D.weapons[it.id]; txt = SA.T('Взять: ') + '<span style="color:' + D.rarity[def.rarity].color + '">' + def.name + '</span> · ' + D.classes[def.cls].name + this.floorWeaponStats(it); ico = SA.UIIcons.html(it.id); }
        else if (it.kind === 'npc') { txt = it.name + ' — ' + it.role; ico = uic(it.station === 'forge' ? 'flame' : it.station === 'vending' ? 'bag' : it.crystal ? 'crystal' : it.door ? 'door' : it.altar ? 'gift' : 'talk'); }
        else if (it.kind === 'chest') { txt = SA.T('Открыть сундук'); ico = uic('gift'); }
        else if (it.kind === 'portal') { txt = it.label || SA.T('Портал'); ico = uic('portal'); }
        else if (it.kind === 'mount') { txt = SA.T('Сесть верхом: ') + it.def.name; ico = uic('pets'); }
        else { txt = it.label || ''; ico = uic('hand'); }
        const hint = it.kind === 'prop' && it.hold ? SA.T(' (удерживайте)') : '';
        this.el.prompt.innerHTML = '<b>⚔</b> ' + txt + hint;
        this.el.useIcon.innerHTML = ico;
      }
      this.el.prompt.classList.toggle('hidden', !use);
      this.el.atkBtn.classList.toggle('using', !!use);
    }
    setH(this.el.atkBtn.querySelector('.holdring'), use && it.hold ? 100 * it.holdT / it.hold : 0);
    // босс: слабость видна после первого попадания или из бестиария
    if (this.boss) {
      const b = this.boss;
      setW(this.el.bossFill, Math.max(0, 100 * b.hp / b.maxHp));
      const el = D.elements[b.el];
      let info = SA.T('Стихия: ') + el.name;
      if (pr.bestiary[b.type]) {
        const weak = D.elementWeakTo[b.el].map((k) => D.elements[k].name);
        if (weak.length) info += SA.T(' · слабость: ') + weak.join(', ');
        const pw = p.weapon.el;
        info += D.elementWeakTo[b.el].includes(pw) ? SA.T(' · ваше оружие ×1.25 ✔') : D.elementResists[b.el].includes(pw) ? SA.T(' · ваше оружие ×0.8 ✖') : '';
      } else info += SA.T(' · слабость откроется после первого удара');
      if (b.vulnTime > 0) info += SA.T(' · УЯЗВИМ');
      if (b.shieldTime > 0) info += SA.T(' · ЩИТ');
      setT(this.el.bossEl, info);
      if (b.dead) { this.el.bossBar.classList.add('hidden'); this.boss = null; SA.Audio.music(this.sceneMusic); }
    }
    // мини-карта — 8 раз в секунду
    const now0 = performance.now();
    if (!this.miniT || now0 - this.miniT > (this.renderer && this.renderer.fxLow ? 250 : 125)) { this.miniT = now0; this.drawMinimap(); }   // на «Экономии» и «Минимуме» — 4 раза в секунду
  };
  P.cd = function (el, frac, title) {
    frac = U.clamp(frac || 0, 0, 1);
    setH(el.querySelector('.cdm'), frac * 100);
    if (title !== undefined && el.title !== title) el.title = title;
  };

  // Сообщения идут по одному в строке под верхним краем: очередь вместо стопки надписей посреди экрана.
  // Баннер (название уровня, босс) — первым; сообщения ждут, пока он уйдёт.
  P.toast = function (text) {
    if (!text) return;
    const q = this.msgQ || (this.msgQ = []);
    if ((this.msgNow && this.msgNow.text === text) || q.includes(text)) return;   // повторы не копим
    q.push(text);
    if (q.length > 5) q.splice(0, q.length - 5);
    this.msgNext();
  };
  P.msgNext = function () {
    const q = this.msgQ;
    if (this.msgNow || !q || !q.length) return;
    const wait = (this.bannerUntil || 0) - performance.now();
    clearTimeout(this.msgT);
    if (wait > 0) { this.msgT = setTimeout(() => this.msgNext(), wait + 60); return; }
    const text = q.shift(), el = document.createElement('div');
    el.className = 'toast'; el.textContent = text;
    this.el.toast.appendChild(el);
    this.msgNow = { text, el };
    // время на чтение — по длине; при очереди листаем быстрее
    const ms = Math.min(5200, 1500 + text.length * 40) * (q.length > 1 ? 0.7 : 1);
    this.msgT = setTimeout(() => {
      el.classList.add('out'); setTimeout(() => el.remove(), 350);
      this.msgNow = null; this.msgNext();
    }, ms);
  };
  P.banner = function (text, sub, boss) {
    const b = this.el.banner;
    b.innerHTML = '<div class="bt">' + text + '</div>' + (sub ? '<div class="bs">' + sub + '</div>' : '');
    b.className = 'banner show' + (boss ? ' boss' : '');
    clearTimeout(this.bannerT);
    this.bannerUntil = performance.now() + 2300;
    this.bannerT = setTimeout(() => { b.className = 'banner'; }, 2300);
  };
  P.pickup = function (ev) {
    const el = document.createElement('div');
    el.className = 'pick';
    const kind = PF().itemKind(ev.id), def = PF().itemDef(ev.id);
    const col = (kind === 'weapon' || kind === 'armor') ? this.D.rarity[def.rarity].color : '#fff';
    el.innerHTML = SA.UIIcons.html(ev.id, 'pi') + '<span style="color:' + col + '">' + ev.name + (ev.n > 1 ? ' ×' + ev.n : '') + '</span>' + (ev.temp ? SA.T(' <span class="tempmark">находка</span>') : '');
    this.el.pickups.appendChild(el);
    setTimeout(() => { el.classList.add('out'); setTimeout(() => el.remove(), 400); }, 2200);
    while (this.el.pickups.children.length > 5) this.el.pickups.firstChild.remove();
    if (kind === 'weapon') this.toast(ev.temp ? SA.T('Находка: ') + ev.name + SA.T(' — станет вашей после победы') : SA.T('Новое оружие: ') + ev.name);
  };

  // ---------- мини-карта ----------
  P.buildMinimap = function (w) {
    const nav = w.nav, c = document.createElement('canvas');
    c.width = nav.w; c.height = nav.h;
    const g = c.getContext('2d'), img = g.createImageData(nav.w, nav.h);
    for (let i = 0; i < nav.w * nav.h; i++) {
      const on = nav.walk[i];
      img.data[i * 4] = on ? 200 : 20; img.data[i * 4 + 1] = on ? 215 : 24; img.data[i * 4 + 2] = on ? 235 : 40; img.data[i * 4 + 3] = on ? 230 : 140;
    }
    g.putImageData(img, 0, 0);
    this.miniBase = c;
  };
  P.drawMinimap = function () {
    const w = this.world, cv = this.el.mini, g = cv.getContext('2d');
    const W = cv.width, H = cv.height, nav = w.nav;
    g.clearRect(0, 0, W, H);
    g.imageSmoothingEnabled = false;
    g.drawImage(this.miniBase, 0, 0, W, H);
    const sx = W / nav.pxW, sy = H / nav.pxH;
    if (w.dungeon) {
      for (const r of w.dungeon.all) {
        g.strokeStyle = r.cleared ? 'rgba(90,220,120,0.9)' : r.boss ? '#ff5050' : '#ffd23f';
        g.lineWidth = r.active ? 2.5 : 1.5;
        g.beginPath(); g.ellipse(r.x * sx, r.y * sy, r.r * sx * 0.7, r.r * sy * 0.7, 0, 0, U.TAU); g.stroke();
      }
    }
    for (const pt of w.portals) { g.fillStyle = '#5ad1ff'; g.fillRect(pt.x * sx - 3, pt.y * sy - 3, 6, 6); }
    for (const n of w.npcs) { g.fillStyle = n.crystal ? '#5ad1ff' : '#ffe27a'; g.fillRect(n.x * sx - 2, n.y * sy - 2, 4, 4); }
    for (const o of w.props) { g.fillStyle = '#ff9d3c'; g.fillRect(o.x * sx - 2, o.y * sy - 2, 4, 4); }
    for (const c of w.chests) if (!c.opened) { g.fillStyle = '#ffb13b'; g.fillRect(c.x * sx - 2, c.y * sy - 2, 4, 4); }
    for (const e of w.enemies) if (!e.dead) { g.fillStyle = e.isBoss ? '#ff2020' : '#ff6b6b'; g.beginPath(); g.arc(e.x * sx, e.y * sy, e.isBoss ? 3.5 : 2, 0, U.TAU); g.fill(); }
    g.fillStyle = '#fff'; g.strokeStyle = '#000';
    g.beginPath(); g.arc(w.player.x * sx, w.player.y * sy, 3.5, 0, U.TAU); g.fill(); g.stroke();
  };

  // ---------- окна ----------
  P.setPanel = function (name, html, wide) {
    if (this.game) SA.Profile.applyDev(this.game.profile);
    if (this.onPanelClose && name !== 'forge') { const fn = this.onPanelClose; this.onPanelClose = null; fn(); }
    // перерисовка того же окна (выбор условия, оружия, вкладки) не сбрасывает прокрутку
    const was = this.panelOpen === name && this.el.panelBox.querySelector('.pf-body'), keep = was ? was.scrollTop : 0;
    this.panelOpen = name;
    this.el.panelBox.className = 'panelBox ' + (wide ? 'wide ' : '') + 'p-' + name;
    this.el.panelBox.innerHTML = FRAME + '<div class="pf-body">' + html + '</div>';
    if (keep) this.el.panelBox.querySelector('.pf-body').scrollTop = keep;
    this.el.panel.classList.remove('hidden');
    document.body.classList.add('panel-open');
    if (this.world) this.world.paused = true;
    SA.Input.setEnabled(false);
    this.mountIcons(this.el.panelBox);
    this.el.panelBox.querySelectorAll('[data-close]').forEach((c) => { c.onclick = () => { SA.Audio.play('click'); this.closePanel(); }; });
  };
  P.closePanel = function (silent) {
    if (this.modalLock && !silent) return;
    const fn = this.onPanelClose; this.onPanelClose = null;
    if (fn) fn();   // окно с незавершённым действием (печь): откатить
    this.panelOpen = null; this.modalLock = false;
    this.el.panel.classList.add('hidden');
    document.body.classList.remove('panel-open');
    this.el.panelBox.innerHTML = '';
    if (this.world) this.world.paused = false;
    SA.Input.setEnabled(true);
  };
  const head = (title, sub) => '<div class="ph"><div><h2>– ' + title + ' –</h2>' + (sub ? '<div class="psub">' + sub + '</div>' : '') + '</div><button class="x" data-close>✕</button></div>';
  // Портрет маунта: пустой холст в разметке, рисунок в него переносит mountIcons после вставки (см. RenderExtras.mountIcon).
  const mountIco = (id) => '<canvas class="ico" width="64" height="64" data-mico="' + id + '"></canvas>';
  P.mountIcons = function (box) {
    box.querySelectorAll('[data-mico]').forEach((c) => { const src = SA.RenderExtras.mountIcon(c.dataset.mico); if (src) c.getContext('2d').drawImage(src, 0, 0); });
  };
  const petSrc = (id) => 'assets/sprites/pets/' + SA.DATA.sys.pets[id].file + '.webp';
  const wallet = (pr) => '<b class="gold">' + pr.coins + ' ◉</b> · <b class="zc">' + pr.zcoin + ' zC</b>';

  P.openPanel = function (action, obj) {
    SA.Audio.play('click');
    switch (action) {
      case 'crystal': this.modePick = true; return this.panelCrystal();   // сначала — выбор режима
      case 'shop': return this.panelShop();
      case 'grocer': return this.panelGrocer();
      case 'smith': return this.panelSmith();
      case 'heroes': return this.panelHero();
      case 'inventory': case 'gear': return this.panelGear();
      case 'pause': return this.panelPause();
      case 'chests': return this.panelChests();
      case 'elements': return this.panelElements();
      case 'pets': return this.panelPets();
      case 'quests': return this.panelQuests();
      case 'wardrobe': return this.panelWardrobe();
      case 'zshop': return this.panelZShop();
      case 'hero': return this.panelHero(obj && obj.heroId);
      case 'vending': return this.panelVending(obj);
      case 'statue': return this.panelStatue(obj);
      case 'trial': return this.askTrial(obj);
      case 'event': return this.panelEvent(obj);
      case 'garden': return this.panelGarden(obj && obj.plot);
      case 'camp': return this.panelCamp(obj);
      case 'stable': return this.panelStable();
      case 'fest': return this.panelFest();
      case 'luck': return this.panelLuck();
      case 'forge': return this.panelForge(obj);
    }
  };

  // Режимы кристалла: [ключ, название, что это]. Закрытые игроку не показываются (SA.Guide), выбор — отдельным экраном.
  const MODES = () => [['story', SA.T('Сюжет'), SA.T('Забег по этажу: с первого уровня до босса')], ['coop', SA.T('Кооператив'), SA.T('2–4 игрока в одном забеге по сети')],
    ['rift', SA.T('Случайный разлом'), SA.T('Случайный уровень: комнаты, погода и стихии перемешаны')], ['daily', SA.T('Испытание дня'), SA.T('Один уровень на весь день, за первую победу +5 zC')],
    ['weekly', SA.T('Испытание недели'), SA.T('Условия выбираете сами: чем труднее, тем больше награда')], ['rush', SA.T('Только боссы'), SA.T('До пяти боссов подряд')], ['abyss', SA.T('Бездна'), SA.T('Бесконечный спуск с выбором благословений')]];
  // Выбор режима (как в лобби MOBA) — единственный экран кристалла: слева — выбранный режим, его настройки (этаж, ступень,
  // условия испытания), пати и кнопка старта; справа — наклонная лента карточек (в центре — крупная золотая, это выбранный),
  // сбоку — круглые кнопки испытаний дня и недели. Лента листается колесом, свайпом или нажатием на соседнюю карточку;
  // нажатие на центральную карточку — то же, что кнопка старта. Отдельное окно — только у кооператива (комната) и торговца Бездны.
  const MODE_ART = { story: 'crystal', coop: 'gate', rift: 'portal', rush: 'seal', abyss: 'portal_gold', daily: 'chest_rare', weekly: 'godstatue' };
  const SIDE_MODES = ['daily', 'weekly'];
  // Подпись над золотой карточкой: прогресс игрока в этом режиме.
  P.modeSub = function (k, pr) {
    const D = this.D;
    if (k === 'story') return SA.T('Этаж ') + PF().maxFloorUnlocked(pr) + ' · ' + D.levelOrder.filter((l) => PF().isCleared(pr, l)).length + ' / ' + D.levelOrder.length;
    if (k === 'coop') return SA.T('2–4 игрока');
    if (k === 'rift') return SA.T('Побед: ') + (pr.riftWins || 0);
    if (k === 'rush') return SA.T('До пяти боссов');
    if (k === 'abyss') return SA.T('Рекорд: глубина ') + ((pr.abyss && pr.abyss.bestDepth) || 0);
    return '';
  };
  // Настройки выбранного режима под описанием и надпись кнопки старта: [html, надпись].
  P.modeOpts = function (k, pr) {
    const D = this.D, chip = (attr, on, label, dis, title) => '<button class="mx-chip' + (on ? ' on' : '') + '" ' + attr + (dis ? ' disabled' : '') + (title ? ' title="' + title + '"' : '') + '>' + label + '</button>';
    if (k === 'story') {
      const maxF = PF().maxFloorUnlocked(pr), hl = PF().heroLevel(pr);
      this.floorTab = Math.max(1, Math.min(this.floorSet ? this.floorTab : maxF, maxF));   // пока этаж не выбран — последний открытый
      const fl = D.floors.find((f) => f.id === this.floorTab), first = fl.levels[0], last = fl.levels[fl.levels.length - 1], fboss = D.bosses[last.boss.id];
      let html = '<div class="mx-row"><span>' + SA.T('Этаж') + '</span>' + D.floors.filter((f) => f.id <= maxF + 1).map((f) => chip('data-floor="' + f.id + '"', f.id === this.floorTab, f.id <= maxF ? String(f.id) : '<i class="uic uic-lock"></i>' + f.id, f.id > maxF, f.name)).join('') + '<b>' + fl.name + '</b></div>';
      const open1 = PF().tierOpen(pr, first.id), cur1 = Math.min(open1, (this.chosenTier[first.id] = this.chosenTier[first.id] || 1));
      if (open1 > 1) { let t = ''; for (let i = 1; i <= D.sys.tiers.max; i++) t += chip('data-lv="' + first.id + '" data-tier="' + i + '"', i === cur1, String(i), i > open1); html += '<div class="mx-row"><span>' + SA.T('Ступень') + '</span>' + t + '</div>'; }
      if (PF().hardenedOpen(pr)) html += '<div class="mx-row">' + chip('id="hardened"', !!this.hardened, (this.hardened ? '✓ ' : '') + SA.T('Усиленная версия')) + '</div>';
      html += '<div class="mx-small">' + SA.T('Босс этажа: ') + '<b>' + fboss.name + '</b> · ' + SA.T('рек. уровень ') + first.lvl + '–' + last.lvl + (hl < first.lvl ? ' <span class="warn">(' + SA.T('у героя ') + hl + ')</span>' : '') + '</div>';
      return [html, SA.T('Начать забег') + ' · ' + SA.T('этаж ') + fl.id];
    }
    if (k === 'weekly') {
      const wi = this.game.weekInfo(), sel = this.weeklySel || [], R = SA.Modes.makeRift(D, pr, wi.seed), best = pr.weekly && pr.weekly[wi.key];
      const pct = this.game.WEEKLY_MODS.filter((m) => sel.includes(m.id)).reduce((s, m) => s + m.pct, 0);
      return ['<div class="mx-small">' + SA.T('Уровень недели: ') + '<b>' + esc(R.level.name) + '</b></div><div class="mx-row wrap">' +
        this.game.WEEKLY_MODS.map((m) => chip('data-wm="' + m.id + '"', sel.includes(m.id), (sel.includes(m.id) ? '✓ ' : '') + SA.T(m.name) + ' +' + m.pct + '%', false, SA.T(m.desc))).join('') + '</div>' +
        '<div class="mx-small">' + SA.T('Прибавка к награде: +') + pct + '%' + (best !== undefined ? SA.T(' · лучший результат недели: +') + best + '%' : '') + '</div>', SA.T('Начать испытание')];
    }
    if (k === 'daily') {
      const di = this.game.dailyInfo(), best = pr.daily && pr.daily[di.key], R = SA.Modes.makeRift(D, pr, di.seed);
      return ['<div class="mx-small">' + SA.T('Уровень дня: ') + '<b>' + esc(R.level.name) + '</b> · ' + di.mods.map((m) => SA.T(m.name)).join(', ') + '</div>' +
        '<div class="mx-small">' + (best ? SA.T('Пройдено сегодня, лучшее время: ') + fmtTime(best) : SA.T('Сегодня ещё не пройдено')) + '</div>', SA.T('Начать испытание')];
    }
    if (k === 'abyss') return ['<div class="mx-small">' + SA.T('Осколки: ') + '<b>' + pr.shards + ' ◆</b> · <button class="mx-link" id="mxShop">' + SA.T('Торговец Бездны') + '</button></div>', SA.T('Спуститься')];
    if (k === 'rift') return ['', SA.T('Открыть разлом')];
    if (k === 'rush') return ['<div class="mx-small">' + SA.T('Пройдено раз: ') + (pr.stats.bossRush || 0) + '</div>', SA.T('Начать')];
    if (k === 'coop') { const c = this.game.coop; return [c && c.role ? '<div class="mx-small">' + SA.T('Комната: ') + '<b>' + c.code + '</b></div>' : '', SA.T('Комната кооператива')]; }
    return ['', SA.T('Начать')];
  };
  // Пати одной строкой: свой герой и союзники (нажатие — взять или оставить), рядом — снаряжение.
  P.modeParty = function (pr) {
    const D = this.D, party = PF().partyList(pr), av = (id) => '<img src="' + D.sprites[D.heroes[id].sprite].frames.down.src + '" alt="">';
    let chips = '<span class="mx-hero lead" title="' + D.heroes[pr.activeHero].name + '">' + av(pr.activeHero) + '</span>';
    for (const id of pr.ownedHeroes) if (id !== pr.activeHero && D.heroes[id].art) chips += '<button class="mx-hero' + (party.includes(id) ? ' on' : '') + '" data-party="' + id + '" title="' + D.heroes[id].name + '">' + av(id) + '</button>';
    return '<div class="mx-party"><span>' + SA.T('Пати ') + (party.length + 1) + '/5</span>' + chips + '<button class="mx-link" id="gearBtn">' + SA.T('Снаряжение') + '</button></div>';
  };
  P.crystalModes = function (modes, step) {
    const pr = this.game.profile, band = modes.filter(([k]) => !SIDE_MODES.includes(k)), side = modes.filter(([k]) => SIDE_MODES.includes(k));
    const sel = modes.find(([k]) => k === this.crystalMode) || band[0];
    let i = band.findIndex(([k]) => k === sel[0]);
    if (i < 0) i = this.mxBand || 0;   // выбрано испытание сбоку — лента стоит, где была
    this.mxBand = i;
    const at = (d) => band[(i + d + band.length * 2) % band.length], cur = at(0);
    const img = (k) => '<img src="assets/objects/' + MODE_ART[k] + '.webp" alt="" draggable="false">';
    const card = (m, d) => '<button class="mx-card' + (d ? '' : ' cur') + '" data-step="' + d + '">' + (d ? '' : '<span class="mx-sub">' + this.modeSub(m[0], pr) + '</span>') + img(m[0]) + '<b>' + m[1] + '</b></button>';
    const [opts, label] = this.modeOpts(sel[0], pr);
    this.setPanel('modes', '<div class="mx">' +
      '<div class="mx-left"><div class="mx-top"><button class="mx-back" id="mxBack" aria-label="' + SA.T('Назад') + '">←</button><span class="mx-title">' + SA.T('Кристалл перемещения') + '</span></div>' +
      '<div class="mx-info"><h2>' + sel[1] + '</h2><p>' + sel[2] + '</p>' + (opts ? '<div class="mx-opts">' + opts + '</div>' : '') + this.modeParty(pr) +
      '<button class="btn big go" id="mxGo">' + label + ' ▸</button></div></div>' +
      '<div class="mx-band' + (step > 0 ? ' up' : step < 0 ? ' down' : '') + '">' + card(at(-1), -1) + card(cur, 0) + card(at(1), 1) + '</div>' +
      '<div class="mx-side">' + side.map(([k, n]) => '<button class="mx-round' + (k === sel[0] ? ' on' : '') + '" data-mode="' + k + '"><i>' + img(k) + '</i><span>' + n + '</span></button>').join('') + '</div>' +
      '</div>', true);
    const box = this.el.panelBox, redraw = () => this.crystalModes(modes);
    const start = (k) => {
      if (k === 'coop') { SA.Audio.play('click'); this.crystalMode = 'coop'; this.modePick = false; this.panelCrystal(); return; }   // комната: создать, войти по коду
      if (this.game.coop && this.game.coop.role === 'guest') { this.toast(SA.T('Вы в комнате кооператива — забег начнёт хозяин')); return; }
      const fl = this.D.floors.find((f) => f.id === this.floorTab), first = fl.levels[0].id;
      const fn = { story: () => this.game.startLevel(first, { tier: this.chosenTier[first] || 1, hardened: !!this.hardened }), rift: () => this.game.startRift(), daily: () => this.game.startDaily(),
        weekly: () => this.game.startWeekly(this.weeklySel || []), rush: () => this.game.startBossRush(), abyss: () => this.game.startAbyss() }[k];
      SA.Audio.play('portal'); this.closePanel(true);
      const err = fn && fn(); if (err) this.toast(err);
    };
    const go = (d) => { if (!d) { start(cur[0]); return; } SA.Audio.play('click'); this.crystalMode = at(d)[0]; this.crystalModes(modes, d); };
    box.querySelectorAll('[data-step]').forEach((b) => b.onclick = () => go(+b.dataset.step));
    box.querySelectorAll('[data-mode]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.crystalMode = b.dataset.mode; redraw(); });
    box.querySelector('#mxGo').onclick = () => start(sel[0]);
    box.querySelector('#mxBack').onclick = () => { SA.Audio.play('click'); this.closePanel(); };
    box.querySelectorAll('[data-floor]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.floorTab = +b.dataset.floor; this.floorSet = true; redraw(); });
    box.querySelectorAll('[data-tier]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.chosenTier[b.dataset.lv] = +b.dataset.tier; redraw(); });
    const hard = box.querySelector('#hardened'); if (hard) hard.onclick = () => { SA.Audio.play('click'); this.hardened = !this.hardened; redraw(); };
    box.querySelectorAll('[data-wm]').forEach((b) => b.onclick = () => {
      const s = this.weeklySel || (this.weeklySel = []), id = b.dataset.wm;
      if (s.includes(id)) s.splice(s.indexOf(id), 1); else s.push(id);
      SA.Audio.play('click'); redraw();
    });
    box.querySelectorAll('[data-party]').forEach((b) => b.onclick = () => {
      const id = b.dataset.party, cur = PF().partyList(pr);
      if (cur.includes(id)) pr.party = cur.filter((x) => x !== id);
      else if (cur.length >= 4) { this.toast(SA.T('В пати максимум 5 героев')); return; }
      else pr.party = cur.concat([id]);
      SA.Audio.play('click'); this.game.save(); redraw();
    });
    box.querySelector('#gearBtn').onclick = () => this.panelGear();
    const shop = box.querySelector('#mxShop'); if (shop) shop.onclick = () => { SA.Audio.play('click'); this.crystalMode = 'abyss'; this.modePick = false; this.panelCrystal(); };
    const bandEl = box.querySelector('.mx-band');
    let wheelT = 0, y0 = null;
    bandEl.onwheel = (e) => { e.preventDefault(); const t = Date.now(); if (t - wheelT < 220 || !e.deltaY) return; wheelT = t; go(e.deltaY > 0 ? 1 : -1); };
    bandEl.ontouchstart = (e) => { y0 = e.touches[0].clientY; };
    bandEl.ontouchend = (e) => { if (y0 === null) return; const dy = e.changedTouches[0].clientY - y0; y0 = null; if (Math.abs(dy) > 30) go(dy < 0 ? 1 : -1); };
  };
  // Кристалл: главная кнопка «Начать забег» видна сразу; что берём с собой — одной строкой над ней.
  P.panelCrystal = function () {
    const pr = this.game.profile;
    const modes = MODES();   // все 7 режимов открыты сразу
    if (!modes.some(([k]) => k === this.crystalMode)) this.crystalMode = 'story';
    // всё выбирается и начинается с экрана режимов; отдельное окно — только комната кооператива и торговец Бездны
    if (this.modePick || (this.crystalMode !== 'coop' && this.crystalMode !== 'abyss')) return this.crystalModes(modes);
    this.modePick = false;
    const mode = this.crystalMode;
    // шапка окна: пока открыт один сюжет — название; дальше — текущий режим и кнопка выбора
    const hd = modes.length > 1 ? '<div class="ph cx-head"><div class="cx-mode"><span>' + SA.T('Режим: ') + '<b>' + modes.find(([k]) => k === mode)[1] + '</b></span><button class="btn sm" id="modeBtn">' + SA.T('Режимы') + ' · ' + modes.length + '</button></div><button class="x" data-close>✕</button></div>'
      : head(SA.T('Кристалл перемещения'));
    const body = mode === 'story' ? this.crystalStory(pr) : mode === 'rift' ? this.crystalRift(pr) : mode === 'daily' ? this.crystalDaily(pr) : mode === 'weekly' ? this.crystalWeekly(pr) : mode === 'coop' ? this.crystalCoop(pr) : mode === 'rush' ? this.crystalRush(pr) : this.crystalAbyss(pr);
    const dev = this.D.sys.build.release ? '' : SA.T('<details class="dev"><summary>Режим тестирования</summary><label><input type="checkbox" id="devUnlock"') + (pr.settings.devUnlock ? ' checked' : '') + SA.T('> Открыть все уровни</label>') +
      '<label><input type="checkbox" id="devMoney"' + (pr.settings.devMoney ? ' checked' : '') + SA.T('> Бесконечные деньги</label>') + (pr.settings.devUnlock ? SA.T('<button class="btn sm alt" id="devLvl">Уровень героя = рекомендуемый этажа</button>') : '') +
      '<label>' + SA.T('Праздник: ') + '<select id="devSeason">' + [['', SA.T('по дате')], ['autumn', SA.T('осень')], ['winter', SA.T('зима')], ['spring', SA.T('весна')], ['summer', SA.T('лето')], ['off', SA.T('нет')]].map(([k, n]) => '<option value="' + k + '"' + ((pr.settings.devSeason || '') === k ? ' selected' : '') + '>' + n + '</option>').join('') + '</select></label></details>';
    this.setPanel('crystal', hd + '<div class="cx-carry">' + this.partyRow(pr) + this.gearRow(pr) + '</div>' + body + dev, true);
    const box = this.el.panelBox, D = this.D;
    box.querySelector('#gearBtn').onclick = () => this.panelGear();
    const mb = box.querySelector('#modeBtn');
    if (mb) mb.onclick = () => { SA.Audio.play('click'); this.modePick = true; this.panelCrystal(); };
    if (!this.D.sys.build.release) {
      box.querySelector('#devUnlock').onchange = (e) => { pr.settings.devUnlock = e.target.checked; this.game.save(); this.panelCrystal(); };
      box.querySelector('#devMoney').onchange = (e) => this.setDevMoney(e.target.checked, () => this.panelCrystal());
      box.querySelector('#devSeason').onchange = (e) => { pr.settings.devSeason = e.target.value; this.game.save(); this.closePanel(true); this.game.festShown = false; this.game.startHub(); };
    }
    const dl = box.querySelector('#devLvl');
    if (dl) dl.onclick = () => {
      const lv = Math.max(...D.floors.find((f) => f.id === this.floorTab).levels.map((l) => l.lvl));
      PF().setHeroLevel(pr, pr.activeHero, lv); this.game.save(); this.world.refreshPlayerStats();
      this.toast(SA.T('Уровень героя: ') + PF().heroLevel(pr)); this.panelCrystal();
    };
    box.querySelectorAll('[data-party]').forEach((b) => b.onclick = () => {
      const id = b.dataset.party, cur = PF().partyList(pr);
      if (cur.includes(id)) pr.party = cur.filter((x) => x !== id);
      else if (cur.length >= 4) { this.toast(SA.T('В пати максимум 5 героев')); return; }
      else pr.party = cur.concat([id]);
      SA.Audio.play('click'); this.game.save(); this.panelCrystal();
    });
    box.querySelectorAll('[data-floor]').forEach((b) => b.onclick = () => {
      const f = +b.dataset.floor; if (f > PF().maxFloorUnlocked(pr)) { this.toast(SA.T('Этаж закрыт')); return; }
      this.floorTab = f; this.panelCrystal();
    });
    box.querySelectorAll('[data-tier]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.chosenTier[b.dataset.lv] = +b.dataset.tier; this.panelCrystal(); });
    const hard = box.querySelector('#hardened');
    if (hard) hard.onchange = (e) => { this.hardened = e.target.checked; };
    const lvd = box.querySelector('.cx-levels');
    if (lvd) lvd.ontoggle = () => { this.lvOpen = lvd.open; };
    const go = (fn) => {
      if (this.game.coop && this.game.coop.role === 'guest') { this.toast(SA.T('Вы в комнате кооператива — забег начнёт хозяин')); return; }
      SA.Audio.play('portal'); this.closePanel(true); const err = fn(); if (err) this.toast(err);
    };
    box.querySelectorAll('[data-lvl]').forEach((b) => b.onclick = () => go(() => this.game.startLevel(b.dataset.lvl, { tier: this.chosenTier[b.dataset.lvl] || 1, hardened: !!this.hardened })));
    const rift = box.querySelector('#goRift'); if (rift) rift.onclick = () => go(() => this.game.startRift());
    const abyss = box.querySelector('#goAbyss'); if (abyss) abyss.onclick = () => go(() => this.game.startAbyss());
    const daily = box.querySelector('#goDaily'); if (daily) daily.onclick = () => go(() => this.game.startDaily());
    const rush = box.querySelector('#goRush'); if (rush) rush.onclick = () => go(() => this.game.startBossRush());
    box.querySelectorAll('[data-wm]').forEach((b) => b.onclick = () => {
      const s = this.weeklySel || (this.weeklySel = []), id = b.dataset.wm;
      if (s.includes(id)) s.splice(s.indexOf(id), 1); else s.push(id);
      SA.Audio.play('click'); this.panelCrystal();
    });
    const wk = box.querySelector('#goWeekly'); if (wk) wk.onclick = () => go(() => this.game.startWeekly(this.weeklySel || []));
    if (mode === 'daily') this.fillTop('daily', String(this.game.dailyInfo().key));
    if (mode === 'weekly') this.fillTop('weekly', String(this.game.weekInfo().key));
    if (mode === 'coop') this.bindCoop(box, pr);
    box.querySelectorAll('[data-ashop]').forEach((b) => b.onclick = () => this.buyAbyss(+b.dataset.ashop));
  };
  // Что берём в забег: два оружия и броня (меняются в окне «Снаряжение»).
  P.gearRow = function (pr) {
    const w = (i) => { const inst = pr.sets[i].weapon && PF().itemByUid(pr, pr.sets[i].weapon); return inst ? SA.UIIcons.html(inst.id) + '<span>' + PF().itemDef(inst.id).name + (inst.plus ? ' +' + inst.plus : '') + '</span>' : '<span class="small">' + SA.T('пусто') + '</span>'; };
    const slotChip = (uid, empty) => { const inst = uid && PF().itemByUid(pr, uid); return '<span class="pchip">' + (inst ? SA.UIIcons.html(inst.id) + '<span>' + PF().itemDef(inst.id).name + '</span>' : '<span class="small">' + empty + '</span>') + '</span>'; };
    return '<div class="partybox gearrow"><b>' + SA.T('С собой') + '</b><div class="gchips"><span class="pchip">' + w(0) + '</span><span class="pchip">' + w(1) + '</span>' + slotChip(pr.equip.armor, SA.T('без брони')) + slotChip(pr.equip.helmet, SA.T('без шлема')) +
      '<button class="btn sm" id="gearBtn">' + SA.T('Снаряжение') + '</button></div></div>';
  };
  P.partyRow = function (pr) {
    const D = this.D, party = PF().partyList(pr), n = party.length + 1;
    if (pr.ownedHeroes.length < 2) return '';   // союзников ещё нет — выбирать некого
    let chips = '';
    for (const id of pr.ownedHeroes) {
      if (id === pr.activeHero || !D.heroes[id].art) continue;
      chips += '<button class="pchip' + (party.includes(id) ? ' on' : '') + '" data-party="' + id + '"><img src="' + D.sprites[D.heroes[id].sprite].frames.down.src + '">' + D.heroes[id].name + '</button>';
    }
    const pet = pr.activePet ? D.sys.pets[pr.activePet] : null;
    return SA.T('<div class="partybox"><b>Пати ') + n + '/5</b>' + (pet ? SA.T(' · питомец: <b>') + pet.name + '</b>' : '') +
      '<div class="pchips"><span class="pchip lead"><img src="' + D.sprites[D.heroes[pr.activeHero].sprite].frames.down.src + '">' + D.heroes[pr.activeHero].name + SA.T(' · ур. ') + PF().heroLevel(pr) + '</span>' + (chips || SA.T('<span class="small">Союзники — герои, купленные у Наставника</span>')) + '</div></div>';
  };
  P.crystalStory = function (pr) {
    const D = this.D, maxF = PF().maxFloorUnlocked(pr), hl = PF().heroLevel(pr);
    this.floorTab = Math.min(this.floorTab, maxF);
    let tabs = '';
    for (const f of D.floors) {
      const open = f.id <= maxF;
      if (f.id > maxF + 1) continue;   // дальние закрытые этажи не показываем — только следующий
      tabs += '<button class="tab' + (f.id === this.floorTab ? ' on' : '') + (open ? '' : ' locked') + '" data-floor="' + f.id + '">' + (open ? '' : '<i class="uic uic-lock"></i>') + f.id + '. ' + f.name + '</button>';
    }
    const fl = D.floors.find((f) => f.id === this.floorTab);
    let cards = '';
    for (const L of fl.levels) {
      const un = PF().isUnlocked(pr, L.id), cl = pr.cleared[L.id], boss = D.bosses[L.boss.id];
      const fin = L.finale || 'boss', start = L.id === fl.levels[0].id || pr.settings.devUnlock;
      const guard = this.D.enemies[L.elite];
      const open = PF().tierOpen(pr, L.id), cur = Math.min(open, this.chosenTier[L.id] || 1);
      this.chosenTier[L.id] = cur;
      let tiers = '';
      for (let t = 1; t <= D.sys.tiers.max; t++) tiers += '<button class="tier' + (t === cur ? ' on' : '') + '" data-lv="' + L.id + '" data-tier="' + t + '"' + (t > open ? SA.T(' disabled title="Откроется победой на ступени ') + (t - 1) + '"' : '') + '>' + t + '</button>';
      const foe = fin === 'boss' ? { id: L.boss.id, el: boss.el } : { id: L.elite, el: guard.el };
      const known = fin === 'exit' || pr.bestiary[foe.id];
      const weak = fin === 'exit' ? '—' : known ? (D.elementWeakTo[foe.el].map((k) => this.elChip(k)).join(' ') || '—') : SA.T('<span class="small">откроется после первого удара</span>');
      cards += '<div class="lvcard' + (un ? '' : ' locked') + (fin === 'boss' ? ' floorboss' : '') + '">' +
        '<div class="lvh"><span class="lvid">' + L.id + '</span><b>' + L.name + '</b>' + (cl ? '<span class="done">✓ ' + cl.count + '</span>' : '') + '</div>' +
        '<div class="lvb"><img src="' + D.sprites[fin === 'boss' ? boss.sprite : guard.sprite].frames.down.src + '"><div>' +
        (fin === 'boss' ? SA.T('<div>Босс: <b>') + boss.name + '</b> ' + this.elChip(boss.el) + '</div>' : fin === 'mini' ? '<div>' + SA.T('Мини-босс: ') + '<b>' + guard.name + '</b> ' + this.elChip(guard.el) + '</div>' : '<div>' + SA.T('Без босса — портал дальше') + '</div>') +
        SA.T('<div>Рек. уровень: <b>') + L.lvl + '</b>' + (hl < L.lvl ? SA.T(' <span class="warn">(у героя ') + hl + ')</span>' : '') + '</div>' +
        SA.T('<div class="small">Слабость: ') + weak + '</div>' +
        (cl && cl.best ? SA.T('<div class="small">Лучшее время: ') + fmtTime(cl.best) + '</div>' : '') +
        '</div></div>' +
        (L.id === fl.levels[0].id ? ''   // первый уровень этажа запускается главной кнопкой внизу окна
          : un && start ? SA.T('<div class="tiers"><span class="small">Ступень:</span> ') + tiers + '</div><button class="btn go" data-lvl="' + L.id + '">' + SA.T('Войти (тест)') + '</button>'
          : un ? '<div class="lockmsg">' + SA.T('Уровень забега — после ') + prevId(D, L.id) + '</div>' : '<div class="lockmsg">' + SA.T('Пройдите ') + prevId(D, L.id) + '</div>') +
        '</div>';
    }
    const hard = PF().hardenedOpen(pr) ? '<label class="opt"><input type="checkbox" id="hardened"' + (this.hardened ? ' checked' : '') + SA.T('> <b>Усиленная версия</b> — новые опасности и аффиксы, больше наград</label>') : '';
    // путь забега: пять уровней этажа значками; подробные карточки — по запросу
    const first = fl.levels[0], last = fl.levels[fl.levels.length - 1], fboss = D.bosses[last.boss.id];
    const track = fl.levels.map((L) => {
      const fin = L.finale || 'boss';
      return '<span class="lvnode' + (pr.cleared[L.id] ? ' done' : '') + (fin === 'exit' ? '' : ' ' + fin) + '"><b>' + L.id + '</b><i>' + (fin === 'boss' ? SA.T('босс') : fin === 'mini' ? SA.T('мини-босс') : '') + '</i></span>';
    }).join('<s></s>');
    const open1 = PF().tierOpen(pr, first.id), cur1 = this.chosenTier[first.id] || 1;
    let tiers1 = '';
    if (open1 > 1) {
      for (let t = 1; t <= D.sys.tiers.max; t++) tiers1 += '<button class="tier' + (t === cur1 ? ' on' : '') + '" data-lv="' + first.id + '" data-tier="' + t + '"' + (t > open1 ? ' disabled' : '') + '>' + t + '</button>';
      tiers1 = '<div class="tiers"><span class="small">' + SA.T('Ступень:') + '</span> ' + tiers1 + '</div>';
    }
    return '<div class="tabs floors">' + tabs + '</div>' +
      '<div class="cx-run">' + track + '</div>' +
      '<div class="cx-sum">' + SA.T('Босс этажа: ') + '<b>' + fboss.name + '</b> ' + this.elChip(fboss.el) + ' · ' + SA.T('рек. уровень ') + '<b>' + first.lvl + '–' + last.lvl + '</b>' + (hl < first.lvl ? SA.T(' <span class="warn">(у героя ') + hl + ')</span>' : '') + '</div>' +
      '<details class="cx-levels"' + (this.lvOpen ? ' open' : '') + '><summary>' + SA.T('Уровни этажа подробно') + '</summary><div class="lvgrid">' + cards + '</div></details>' +
      '<div class="pf-foot">' + tiers1 + hard + '<button class="btn big go" data-lvl="' + first.id + '">' + SA.T('Начать забег') + ' · ' + SA.T('этаж ') + fl.id + '</button></div>';
  };
  P.crystalRift = function (pr) {
    const D = this.D, list = SA.Modes.riftCandidates(D, pr);
    const floors = [...new Set(list.map((l) => D.levels[l].floor))].map((f) => '<span>' + f + '. ' + D.floors.find((x) => x.id === f).name + '</span>').join('');
    return SA.T('<div class="modebox"><b>Случайный открытый уровень.</b> Комнаты, волны, погода и тайники — случайные. Стихии обычных врагов перемешаны, у босса — своя. Выйти до победы нельзя: найденное оружие пропадёт.<div class="floorlist">') + floors + SA.T('</div><div class="small">Совет: возьмите в два комплекта оружие разных стихий. Победа открывает следующую ступень этого уровня.</div>') +
      SA.T('<div class="menu"><button class="btn big go" id="goRift">Открыть разлом</button></div></div>');
  };
  // Испытание дня: уровень и два условия — на весь день; лучшее время дня.
  P.crystalDaily = function (pr) {
    const di = this.game.dailyInfo(), best = pr.daily && pr.daily[di.key], R = SA.Modes.makeRift(this.D, pr, di.seed);
    return '<div class="modebox"><b>' + SA.T('Испытание дня.') + '</b> ' + SA.T('Один уровень и одни условия на весь день. Первая победа за день: +5 zC.') +
      '<div class="floorlist"><span>' + esc(R.level.name) + '</span>' + di.mods.map((m) => '<span>' + SA.T(m.name) + ': ' + SA.T(m.desc) + '</span>').join('') + '</div>' +
      '<div class="small">' + (best ? SA.T('Пройдено сегодня, лучшее время: ') + fmtTime(best) : SA.T('Сегодня ещё не пройдено')) + '</div>' +
      '<div class="menu"><button class="btn big go" id="goDaily">' + SA.T('Начать испытание') + '</button></div><div class="lb" id="lbBox"></div></div>';
  };
  // Испытание недели: условия по выбору, сумма — прибавка к награде; лучший результат недели.
  P.crystalWeekly = function (pr) {
    const wi = this.game.weekInfo(), sel = this.weeklySel || [], R = SA.Modes.makeRift(this.D, pr, wi.seed);
    const pct = this.game.WEEKLY_MODS.filter((m) => sel.includes(m.id)).reduce((s, m) => s + m.pct, 0), best = pr.weekly && pr.weekly[wi.key];
    const mods = this.game.WEEKLY_MODS.map((m) => '<button class="btn sm' + (sel.includes(m.id) ? ' go' : '') + '" data-wm="' + m.id + '">' + (sel.includes(m.id) ? '✓ ' : '') + SA.T(m.name) + ' · +' + m.pct + '%</button>').join(' ');
    return '<div class="modebox"><b>' + SA.T('Испытание недели.') + '</b> ' + SA.T('Один уровень на всю неделю, условия выбираете сами: каждое прибавляет к награде. Новый лучший результат недели даёт zCoin.') +
      '<div class="floorlist"><span>' + esc(R.level.name) + '</span></div><div class="btnrow">' + mods + '</div>' +
      '<div class="small">' + this.game.WEEKLY_MODS.filter((m) => sel.includes(m.id)).map((m) => SA.T(m.name) + ': ' + SA.T(m.desc)).join(' · ') + '</div>' +
      '<div class="small">' + SA.T('Прибавка к награде: +') + pct + '%' + (best !== undefined ? SA.T(' · лучший результат недели: +') + best + '%' : '') + '</div>' +
      '<div class="menu"><button class="btn big go" id="goWeekly">' + SA.T('Начать испытание') + '</button></div><div class="lb" id="lbBox"></div></div>';
  };
  // Таблица рекордов дня или недели с сервера (server/coop_server.js).
  P.fillTop = function (board, key) {
    const D = this.D, set = (html) => { const el = this.el.panelBox.querySelector('#lbBox'); if (el) el.innerHTML = html; };
    set('<div class="small">' + SA.T('Таблица рекордов: загрузка…') + '</div>');
    SA.Net.top(board, key, 10).then((list) => {
      set('<b>' + SA.T('Таблица рекордов') + '</b>' + (list.length ? '<ol class="lbList">' + list.map((r) => '<li><span>' + esc(r.name) + (D.heroes[r.hero] ? ' · ' + esc(D.heroes[r.hero].name) : '') + '</span><b>' + (board === 'weekly' ? '+' + r.pct + '% · ' : '') + fmtTime(r.time) + '</b></li>').join('') + '</ol>'
        : '<div class="small">' + SA.T('Пока никого — будьте первым!') + '</div>'));
    }).catch(() => set('<div class="small">' + SA.T('Таблица рекордов недоступна: нет связи с сервером') + '</div>'));
  };
  // Кооператив: имя, создать комнату или войти по коду; в комнате — игроки и (у хозяина) выбор уровня.
  P.crystalCoop = function (pr) {
    const c = this.game.coop, D = this.D;
    PF().netName(pr);
    let html = '<div class="modebox"><b>' + SA.T('Кооператив по сети.') + '</b> ' + SA.T('2–4 игрока в одном забеге: хозяин комнаты выбирает уровень, остальные входят по коду. Найденное оружие и броня — у того, кто подобрал; гости в конце получают монеты, опыт и материалы забега.') +
      '<div class="coopRow"><label>' + SA.T('Ваше имя: ') + '<input id="netName" maxlength="16" value="' + esc(pr.netName) + '"></label></div>';
    if (!c || !c.role) {
      html += '<div class="btnrow"><button class="btn go" id="coopCreate">' + SA.T('Создать комнату') + '</button></div>' +
        '<div class="btnrow coopRow"><input id="coopCode" maxlength="4" placeholder="ABCD" autocomplete="off"><button class="btn" id="coopJoin">' + SA.T('Войти по коду') + '</button></div>';
    } else {
      html += '<div class="psub">' + SA.T('Комната: ') + '<b class="coopCode">' + c.code + '</b> · ' + (c.role === 'host' ? SA.T('вы хозяин — назовите код друзьям') : SA.T('вы гость')) + '</div>' +
        '<div class="list">' + c.players.map((p) => '<div class="irow">' + (p.hero && D.heroes[p.hero] ? '<img class="ico" src="' + D.sprites[D.heroes[p.hero].sprite].frames.down.src + '">' : '') + '<div class="ii"><div class="in">' + (p.host ? '👑 ' : '') + esc(p.name) + (p.pid === c.me ? SA.T(' (вы)') : '') + '</div><div class="is">' +
          (p.hero && D.heroes[p.hero] ? esc(D.heroes[p.hero].name) + ' · ' + SA.T('ур. ') + p.lvl : SA.T('выбирает героя…')) + '</div></div></div>').join('') + '</div>';
      if (c.role === 'host') {
        const lv = PF().unlockedLevels(pr);
        html += '<div class="btnrow coopRow"><select id="coopLvl"><option value="rift">' + SA.T('Случайный разлом') + '</option>' + lv.map((l) => '<option value="' + l + '"' + (this.coopLvl === l ? ' selected' : '') + '>' + l + ' · ' + esc(D.levels[l].name) + '</option>').join('') + '</select>' +
          '<button class="btn big go" id="coopGo"' + (c.inRun ? ' disabled' : '') + '>' + SA.T('Начать забег') + '</button></div>';
      } else html += '<div class="psub">' + SA.T('Ждём, пока хозяин начнёт забег. Героя и оружие выберите заранее — хозяин видит ваш выбор.') + '</div>';
      html += '<div class="btnrow"><button class="btn danger" id="coopLeave">' + SA.T('Выйти из комнаты') + '</button></div>';
    }
    html += '<details class="dev"><summary>' + SA.T('Сервер') + '</summary><label>' + SA.T('Адрес: ') + '<input id="netUrl" value="' + esc(SA.Net.base()) + '"></label><div class="small">' + SA.T('Сервер запускается командой node server/coop_server.js; с телефона укажите адрес компьютера в той же сети, например http://192.168.1.5:8790.') + '</div></details></div>';
    return html;
  };
  P.ensureCoop = function () {
    const g = this.game;
    if (g.coop) return g.coop;
    const c = g.coop = new SA.Coop.Coop(g, { send: SA.Net.send, lock: SA.Net.lock, leave: SA.Net.leave });
    c.onChange = () => { if (this.panelOpen === 'crystal' && this.crystalMode === 'coop') this.panelCrystal(); };
    SA.Net.on('joined', (d) => c.joined(d.code, d.pid, d.host, d.players));
    SA.Net.on('players', (d) => c.setPlayers(d.players, d.left));
    SA.Net.on('msg', (m) => c.onMessage(m.from, m.d));
    SA.Net.on('closed', (d) => c.closed(d.reason));
    SA.Net.on('error', (d) => this.toast({ no_room: SA.T('Комната не найдена'), full: SA.T('Комната заполнена: не больше 4 игроков'), started: SA.T('Забег в этой комнате уже начался'), busy: SA.T('Сервер занят') }[d.msg] || SA.T('Ошибка сервера')));
    return c;
  };
  P.bindCoop = function (box, pr) {
    const c = this.game.coop, fail = () => this.toast(SA.T('Нет связи с сервером: ') + SA.Net.base());
    const nn = box.querySelector('#netName'); if (nn) nn.onchange = (e) => { pr.netName = e.target.value.replace(/[<>\x22&]/g, '').trim().slice(0, 16) || pr.netName; this.game.save(); };
    const nu = box.querySelector('#netUrl'); if (nu) nu.onchange = (e) => { pr.settings.netUrl = e.target.value.trim(); this.game.save(); };
    const cc = box.querySelector('#coopCreate'); if (cc) cc.onclick = () => { SA.Audio.play('click'); this.ensureCoop(); SA.Net.create(pr.netName).catch(fail); };
    const cj = box.querySelector('#coopJoin');
    if (cj) cj.onclick = () => {
      const code = box.querySelector('#coopCode').value.trim();
      if (!/^[A-Za-z0-9]{4}$/.test(code)) { this.toast(SA.T('Код комнаты — 4 знака')); return; }
      SA.Audio.play('click'); this.ensureCoop(); SA.Net.join(code, pr.netName).catch(fail);
    };
    const cg = box.querySelector('#coopGo');
    if (cg) cg.onclick = () => {
      const v = box.querySelector('#coopLvl').value;
      this.coopLvl = v;
      SA.Audio.play('portal'); this.closePanel(true);
      const e = c.hostStart(v === 'rift' ? { mode: 'rift' } : { mode: 'story', lid: v });
      if (e) this.toast(e);
    };
    const cl = box.querySelector('#coopLeave'); if (cl) cl.onclick = () => { SA.Audio.play('click'); c.leave(); this.panelCrystal(); };
  };
  P.crystalRush = function (pr) {
    return '<div class="modebox"><b>' + SA.T('Только боссы.') + '</b> ' + SA.T('До пяти боссов открытых уровней подряд, каждый на своей арене; между боями — лечение. За полный проход: 10 zC и редкое оружие.') +
      '<div class="small">' + SA.T('Пройдено раз: ') + (pr.stats.bossRush || 0) + '</div><div class="menu"><button class="btn big go" id="goRush">' + SA.T('Начать') + '</button></div></div>';
  };
  P.crystalAbyss = function (pr) {
    const D = this.D, A = pr.abyss;
    const shop = D.sys.abyss.shop.map((s, i) => {
      const name = s.mat ? SA.T('Материалы этажа') : PF().itemDef(s.id).name;
      return '<div class="irow">' + (s.mat ? '<span class="ico"></span>' : SA.UIIcons.html(s.id)) + '<div class="ii"><div class="in">' + name + ' ×' + s.n + '</div></div><button class="btn sm" data-ashop="' + i + '"' + (pr.shards < s.price ? ' disabled' : '') + '>' + s.price + ' ◆</button></div>';
    }).join('');
    return SA.T('<div class="cols"><div class="modebox"><b>Бесконечный спуск.</b> Каждая глубина — комната с волнами, каждая 5-я — элитная, каждая 10-я — босс и портал: выйти с добычей или идти глубже. После комнаты выбирайте благословение.<br><br>Рекорд: <b>глубина ') + A.bestDepth + '</b>' + (A.bestTime ? ' · ' + fmtTime(A.bestTime) : '') + SA.T(' · осколки: <b class="zc">') + pr.shards + SA.T(' ◆</b><div class="menu"><button class="btn big go" id="goAbyss">Спуститься</button></div></div>') +
      SA.T('<div><h3>Торговец Бездны</h3><div class="list">') + shop + '</div></div></div>';
  };
  P.buyAbyss = function (i) {
    const pr = this.game.profile, s = this.D.sys.abyss.shop[i];
    if (pr.shards < s.price) { this.toast(SA.T('Не хватает осколков')); return; }
    pr.shards -= s.price;
    if (s.mat) PF().grantReward(pr, { mat: s.n }); else PF().addItem(pr, s.id, s.n);
    SA.Audio.play('coin'); this.game.save(); this.toast(SA.T('Куплено')); this.panelCrystal();
  };

  // Строка предмета; inst — экземпляр (архетип, добавки, находка), plus — улучшение.
  P.itemRow = function (id, extra, inst) {
    const D = this.D, def = PF().itemDef(id), kind = PF().itemKind(id), plus = inst ? inst.plus : 0;
    let stats = '';
    if (kind === 'weapon') {
      const cls = D.classes[def.cls], el = D.elements[def.el];
      const shown = inst || { id, plus: 0 }, A = PF().archOf(shown);
      const atk = Math.round(def.atk * (1 + D.upgrade.atkPerLevel * (plus || 0)));
      stats = cls.name + ' · <span style="color:' + el.color + '">' + el.name + '</span> · ATK <b>' + atk + '</b>' + (plus ? ' <span class="plus">+' + plus + '</span>' : '') + SA.T(' · дальн. ') + cls.range +
        '<br><span class="arch">' + A.name + ': ' + A.desc + '</span>' + this.extrasText(inst) +
        (el.strong.length ? SA.T('<br><span class="up">сильно: ') + el.strong.map((k) => D.elements[k].name).join(', ') + '</span>' : '') +
        (el.resisted.length ? SA.T(' <span class="down">слабо: ') + el.resisted.map((k) => D.elements[k].name).join(', ') + '</span>' : '');
    } else if (kind === 'armor') stats = (def.slot === 'head' ? SA.T('Шлем · DEF <b>') : SA.T('Броня · DEF <b>')) + def.def + '</b>';
    else if (kind === 'consumable') stats = def.desc;
    else if (id === 'pet_food') stats = SA.T('Развивает питомцев в питомнике');
    else if (kind === 'material') stats = SA.T('Материал этажа ') + (def.floor || '—');
    const rc = def.rarity ? D.rarity[def.rarity].color : '#ddd';
    return '<div class="irow">' + SA.UIIcons.html(id) + '<div class="ii"><div class="in" style="color:' + rc + '">' + def.name + (inst && inst.temp ? SA.T(' <span class="tempTag">находка</span>') : '') + '</div><div class="is">' + stats + '</div></div>' + (extra || '') + '</div>';
  };
  // Оружие на полу: сила атаки (▲▼ — сравнение с оружием в руках), стихия, особенность и добавки — второй строкой подсказки.
  P.floorWeaponStats = function (l) {
    const PFm = SA.Profile, pr = this.game.profile, def = this.D.weapons[l.id];
    const inst = (l.uid && PFm.itemByUid(pr, l.uid)) || { id: l.id, arch: l.roll && l.roll.arch, extras: (l.roll && l.roll.extras) || [], plus: 0 };
    const s = PFm.weaponStats(pr, inst), cur = PFm.weaponStats(pr), A = PFm.archOf(inst);
    return '<div class="pstat">ATK ' + s.atk + ' ' + diff(s.atk, cur.atk) + ' · ' + this.elChip(def.el) + (inst.plus ? ' · +' + inst.plus : '') + ' · <span class="arch">' + A.name + '</span>' + this.extrasText(inst).replace('<br>', ' · ') + '</div>';
  };
  P.extrasText = function (inst) {
    if (!inst || !inst.extras || !inst.extras.length) return '';
    return '<br><span class="plus">' + inst.extras.map((e) => { const d = this.D.sys.extras.find((x) => x.k === e.k); return '+' + e.v + d.unit; }).join(' · ') + '</span>';
  };

  // Окно-пояснение (таблички лобби и т. п.): заголовок, текст, «Понятно».
  P.showInfo = function (title, text) {
    SA.Audio.play('click');
    this.setPanel('info', head(title) + '<p class="askq">' + text + '</p><div class="menu"><button class="btn big go" data-close>' + SA.T('Понятно') + '</button></div>');
  };
  // Подтверждение своим окном (системный confirm() в Android-приложении и встроенных браузерах может не появиться
  // и молча вернуть «нет»). onNo — куда вернуться при отказе.
  P.ask = function (text, yes, onYes, onNo) {
    this.setPanel('ask', '<div class="ph" style="justify-content:center"><h2>– ' + SA.T('Точно?') + ' –</h2></div><p class="askq">' + text + '</p>' +
      '<div class="menu"><button class="btn big danger" id="askYes">' + yes + '</button><button class="btn big go" id="askNo">' + SA.T('Отмена') + '</button></div>');
    const box = this.el.panelBox;
    box.querySelector('#askYes').onclick = () => { SA.Audio.play('click'); onYes(); };
    box.querySelector('#askNo').onclick = () => { SA.Audio.play('click'); if (onNo) onNo(); else this.closePanel(); };
  };
  // Сохранение не записалось (game.save): сразу — строка-сообщение, окно — как только закроется то, что открыто (frame).
  P.saveFailed = function () { this.saveNote = true; this.toast(SA.T('Не удалось сохранить')); };
  // o.back — куда вернуться; o.leave — продолжить начатое без сохранения (выход, смена языка), o.leaveText — подпись кнопки;
  // o.done — что сделать, если повторная попытка удалась (по умолчанию — вернуться).
  P.panelSaveFail = function (o) {
    o = o || {}; this.saveNote = false;
    const back = o.back || (() => this.closePanel(true));
    this.setPanel('savefail', '<div class="ph" style="justify-content:center"><h2>' + SA.T('Не удалось сохранить') + '</h2></div><p class="askq">' +
      SA.T('Прогресс не записан на это устройство. Освободите место и нажмите «Повторить». Если закрыть игру сейчас, пропадёт всё после последнего сохранения.') + '</p>' +
      '<div class="menu"><button class="btn big go" id="sfRetry">' + SA.T('Повторить') + '</button>' +
      (o.leave ? '<button class="btn big danger" id="sfLeave">' + o.leaveText + '</button>' : '') +
      '<button class="btn big" id="sfBack">' + SA.T('Вернуться в игру') + '</button></div>');
    const box = this.el.panelBox;
    box.querySelector('#sfRetry').onclick = () => {
      if (!this.game.save()) { SA.Audio.play('hurt'); this.toast(SA.T('Не удалось сохранить')); return; }
      SA.Audio.play('coin'); this.toast(SA.T('Игра сохранена'));
      const zc = this.game.restorePurchases();   // покупки, ждавшие сохранения
      if (zc) this.toast(SA.T('Зачислено: +') + zc + ' zC');
      (o.done || back)();
    };
    if (o.leave) box.querySelector('#sfLeave').onclick = () => { SA.Audio.play('click'); o.leave(); };
    box.querySelector('#sfBack').onclick = () => { SA.Audio.play('click'); back(); };
  };
  // Сохранение при запуске оказалось повреждено (Profile.loadNote): 'restored' — взята предыдущая копия, 'lost' — обе не читаются.
  P.panelLoadNote = function () {
    const ok = this.loadNote === 'restored'; this.loadNote = '';
    this.setPanel('info', head(ok ? SA.T('Сохранение восстановлено') : SA.T('Сохранение повреждено')) + '<p class="askq">' +
      (ok ? SA.T('Последнее сохранение оказалось повреждено, поэтому загружена предыдущая копия. Могли пропасть последние минуты игры.')
        : SA.T('Обе копии сохранения не читаются, поэтому игра начата заново. Повреждённая запись не удалена и осталась на устройстве.')) +
      '</p><div class="menu"><button class="btn big go" data-close>' + SA.T('Понятно') + '</button></div>');
  };
  // Купленное или выкованное в хабе оружие сразу в руках: в свободную руку, иначе вместо оружия в руках
  // (прежнее остаётся на складе). Броня надевается, если она крепче нынешней.
  P.equipNew = function (inst) {
    const pr = this.game.profile, D = this.D;
    if (!inst) return;
    if (D.weapons[inst.id]) {
      const other = 1 - pr.activeSet;
      if (!pr.sets[other].weapon) { pr.sets[other].weapon = inst.uid; PF().setActiveSet(pr, other); }
      else PF().setWeapon(pr, pr.activeSet, inst.uid);
      this.toast(SA.T('В руках: ') + D.weapons[inst.id].name);
    } else if (D.armor[inst.id]) {
      const cur = PF().isHelmet(inst.id) ? PF().helmetDef(pr) : PF().armorDef(pr);
      if (!cur || D.armor[inst.id].def > cur.def) { PF().wear(pr, inst.uid); this.toast(SA.T('Надето: ') + D.armor[inst.id].name); }
    }
    this.game.save();
    if (this.world) this.world.refreshPlayerStats();
  };
  // Предмет, добавленный действием (покупка, крафт), — последний на складе, если склад вырос.
  P.actEquip = function (fn, ok, redraw) {
    const pr = this.game.profile, n = pr.items.length;
    const err = fn();
    this.act(err, ok, null);
    if (!err && pr.items.length > n) this.equipNew(pr.items[pr.items.length - 1]);
    if (redraw) redraw();
  };
  P.act = function (err, ok, redraw) {
    SA.Profile.applyDev(this.game.profile);
    if (err) { this.toast(err); SA.Audio.play('hurt'); }
    else { this.toast(ok); SA.Audio.play('coin'); this.game.save(); if (this.world) this.world.refreshPlayerStats(); }
    if (redraw) redraw();
  };

  // Наставник: лавка героев (монеты / zCoin), прокачка навыков. Навык к каждому оружию — в окне «Снаряжение».
  P.panelHeroes = function () {
    const D = this.D, pr = this.game.profile, tab = this.heroTab || 'heroes';
    const tabs = '<div class="tabs"><button class="tab' + (tab === 'heroes' ? ' on' : '') + SA.T('" data-ht="heroes">Герои</button><button class="tab') + (tab === 'skills' ? ' on' : '') + SA.T('" data-ht="skills">Прокачка навыков</button></div>');
    let body = '';
    if (tab === 'heroes') {
      let cards = '';
      for (const id of D.heroOrder) {
        const h = D.heroes[id], owned = pr.ownedHeroes.includes(id), active = pr.activeHero === id;
        const img = h.art ? '<img src="' + D.sprites[h.sprite].frames.down.src + '">' : '<div class="noart">?</div>';
        const z = h.currency === 'zcoin';
        let btn;
        if (!h.art) btn = SA.T('<div class="lockmsg">Спрайт в разработке</div>');
        else if (active) btn = SA.T('<div class="activeTag">Играете им</div>');
        else if (owned) btn = '<button class="btn sm go" data-sel="' + id + SA.T('">Играть</button>');
        else btn = '<button class="btn sm' + (z ? ' zc' : '') + '" data-buyh="' + id + '"' + ((z ? pr.zcoin : pr.coins) < h.price ? ' disabled' : '') + '>' + h.price + (z ? ' zC' : ' ◉') + '</button>';
        cards += '<div class="hcard' + (active ? ' on' : '') + (h.art ? '' : ' locked') + '">' + img + '<div class="hn">' + h.name + '</div><div class="small">' + (owned ? SA.T('Уровень ') + PF().heroLevel(pr, id) + ' · ' : '') + 'HP ' + h.hp + SA.T(' · скор. ') + h.speed + '</div><div class="small dsc">' + h.desc + '</div>' + btn + '</div>';
      }
      body = '<div class="hgrid">' + cards + '</div>';
    } else {
      const hh = D.heroes[pr.activeHero], ults = [hh.ult].concat((hh.altUlt || []).filter((u) => PF().altOpen(pr, hh.id, u)));
      const choices = [...new Set(PF().skillChoices(pr, 0).concat(PF().skillChoices(pr, 1)))].concat(ults);
      let skills = '';
      for (const s of choices) {
        const d = D.skills[s], ult = d.type === 'ult';
        const pw = PF().skillPower(pr, s), cost = PF().skillUpgradeCost(pr, s), roman = ['I', 'II', 'III', 'IV'][pw.rank - 1];
        let up = '';
        if (cost) {
          const can = PF().count(pr, 'skill_token') >= cost.tokens && pr.coins >= cost.coins && PF().count(pr, cost.mat) >= cost.n;
          const price = SA.T('жетоны ') + PF().count(pr, 'skill_token') + '/' + cost.tokens + ' · ' + D.materials[cost.mat].name + ' ' + PF().count(pr, cost.mat) + '/' + cost.n + ' · ' + cost.coins + ' ◉';
          if (pw.rank === 2) up = '<div class="upc"><span class="small">' + price + '</span><div class="btnrow"><button class="btn sm" data-up="' + s + '" data-br="a"' + (can ? '' : ' disabled') + SA.T('>III: радиус +25%</button><button class="btn sm" data-up="') + s + '" data-br="b"' + (can ? '' : ' disabled') + SA.T('>III: перезарядка −20%</button></div></div>');
          else up = '<div class="upc"><span class="small">' + price + '</span><button class="btn sm" data-up="' + s + '"' + (can ? '' : ' disabled') + SA.T('>Ранг ') + ['II', 'III', 'IV'][pw.rank - 1] + '</button></div>';
        } else up = SA.T('<span class="cnt">МАКС</span>');
        skills += '<div class="skrow">' + SA.UIIcons.html(s) + '<div class="ii"><div class="in">' + d.name + ' <span class="rank">' + roman + '</span>' + (ult ? SA.T(' <span class="tagfb">ульта</span>') : '') + (d.boss ? SA.T(' <span class="tagfb">навык босса</span>') : '') + '</div><div class="is">' + d.desc + '</div></div>' + up + '</div>';
      }
      body = SA.T('<div class="psub">Жетоны навыка дают боссы, награды и Бездна. Какой навык к какому оружию — выбирается в окне «Снаряжение».</div><div class="list" style="margin-top:8px">') + skills + '</div>';
    }
    this.setPanel('heroes', head(SA.T('Герои'), wallet(pr)) + tabs + body, true);
    const box = this.el.panelBox;
    box.querySelectorAll('[data-ht]').forEach((b) => b.onclick = () => { this.heroTab = b.dataset.ht; this.panelHeroes(); });
    box.querySelectorAll('[data-sel]').forEach((b) => b.onclick = () => { pr.activeHero = b.dataset.sel; pr.party = (pr.party || []).filter((x) => x !== pr.activeHero); this.heroChanged(); });
    box.querySelectorAll('[data-buyh]').forEach((b) => b.onclick = () => { const e = PF().buyHero(pr, b.dataset.buyh); if (e) this.toast(e); else { SA.Audio.play('rare'); this.toast(SA.T('Новый герой: ') + D.heroes[b.dataset.buyh].name); this.game.save(); this.panelHeroes(); } });
    box.querySelectorAll('[data-up]').forEach((b) => b.onclick = () => this.act(PF().upgradeSkill(pr, b.dataset.up, b.dataset.br), SA.T('Навык улучшен!'), () => this.panelHeroes()));
  };

  // Справочник стихий и бестиарий
  P.elChip = function (k) { const e = this.D.elements[k]; return '<span class="elc" style="background:' + e.color + '">' + e.name + '</span>'; };
  // Витрина (как «карьерные достижения» в лобби MOBA): светящееся ядро с процентом, пять значков на лучах по кругу,
  // справа — сводка. badges: [{ img, name, on }] (off — серый, картинка силуэтом); side — html правой колонки.
  const SC_POS = [[50, 15], [84, 42], [71, 80], [29, 80], [16, 42]];   // вершины пятиугольника, % сцены
  P.showcase = function (coreLabel, coreValue, badges, side) {
    const lines = SC_POS.map(([x, y]) => '<line x1="50" y1="52" x2="' + x + '" y2="' + y + '"/>').join('');
    return '<div class="sc"><div class="sc-stage"><svg class="sc-links" viewBox="0 0 100 100" preserveAspectRatio="none">' + lines + '</svg><div class="sc-ring"></div>' +
      '<div class="sc-core"><span>' + coreLabel + '</span><b>' + coreValue + '</b></div>' +
      badges.slice(0, 5).map((b, i) => '<div class="sc-badge' + (b.on ? '' : ' off') + '" style="left:' + SC_POS[i][0] + '%;top:' + SC_POS[i][1] + '%"><i>' + (b.img ? '<img src="' + b.img + '" alt="">' : '') + '</i><span>' + b.name + '</span></div>').join('') +
      '</div><div class="sc-side">' + side + '</div></div>';
  };
  // Значок достижения — предмет мира по виду достижения (своих эмблем пока нет).
  const ACH_ART = { bosses: 'seal', cleared: 'crystal', abyss: 'portal_gold', codexW: 'forge', codexA: 'stall', plus: 'vending', heroes: 'godstatue' };
  const ACH_STAT_ART = { props: 'chest_2', barrelKills: 'chest_4', statues: 'godstatue', trials: 'seal', runsWon: 'gate', daily: 'chest_3', bossRush: 'portal', harvests: 'bed_ripe', mercs: 'ev_camp', luck: 'ev_slots', weekly: 'chest_5', festTokens: 'fest_winter' };
  const achArt = (a) => 'assets/objects/' + (a.kind === 'stat' && a.key === 'kills' ? (a.need < 10 ? 'chest_1' : a.need < 500 ? 'chest_rare' : a.need < 2000 ? 'chest_5' : 'altar')
    : a.kind === 'stat' ? ACH_STAT_ART[a.key] || 'chest_1' : ACH_ART[a.kind] || 'chest_1') + '.webp';   // победы над врагами — по ступени
  // Витрина достижений: самые ценные полученные, затем ближайшие к выполнению; справа — уровень, награды, «близко к выполнению».
  P.achShowcase = function (pr) {
    const list = this.D.sys.achievements || [], got = (a) => !!(pr.achieved && pr.achieved[a.id]);
    const val = (a) => (a.zcoin || 0) * 100 + (a.coins || 0), prog = (a) => a.need ? Math.min(1, PF().achieveValue(pr, a) / a.need) : 0;
    const done = list.filter(got).sort((a, b) => val(b) - val(a)), open = list.filter((a) => !got(a)).sort((a, b) => prog(b) - prog(a));
    const badges = done.concat(open).slice(0, 5).map((a) => ({ img: achArt(a), name: esc(a.name), on: got(a) }));
    const coins = done.reduce((s, a) => s + (a.coins || 0), 0), zc = done.reduce((s, a) => s + (a.zcoin || 0), 0);
    const near = open.slice(0, 2).map((a) => '<div class="sc-near"><div>' + esc(a.name) + '<em>' + Math.min(a.need, PF().achieveValue(pr, a)) + ' / ' + a.need + '</em></div><s><i style="width:' + Math.round(prog(a) * 100) + '%"></i></s></div>').join('');
    return this.showcase(SA.T('ВЫПОЛНЕНО'), Math.round(done.length / Math.max(1, list.length) * 100) + '%', badges,
      '<div class="sc-ttl">' + SA.T('Обзор достижений') + '</div><div class="sc-big">🏆</div><div class="sc-lv">' + SA.T('Ур. ') + done.length + '</div><div class="sc-sub">' + done.length + ' / ' + list.length + '</div>' +
      '<div class="sc-sub">' + SA.T('Награды: ') + '<b>' + coins + ' ◉</b>' + (zc ? ' · <b>' + zc + ' zC</b>' : '') + '</div>' + (near ? '<div class="sc-ttl small">' + SA.T('Близко к выполнению') + '</div>' + near : ''));
  };
  // Витрина бестиария: боссы этажей (неизвестные — силуэтом); справа — сколько изучено.
  P.bestShowcase = function (pr) {
    const D = this.D, fb = D.floors.map((f) => f.levels[f.levels.length - 1].boss.id);
    const nb = Object.keys(D.bosses).filter((id) => pr.bestiary[id]).length, ne = Object.keys(D.enemies).filter((id) => pr.bestiary[id]).length;
    const total = Object.keys(D.bosses).length + Object.keys(D.enemies).length;
    const badges = fb.map((id) => ({ img: D.sprites[D.bosses[id].sprite].frames.down.src, name: pr.bestiary[id] ? D.bosses[id].name : '???', on: !!pr.bestiary[id] }));
    return this.showcase(SA.T('ИЗУЧЕНО'), Math.round((nb + ne) / Math.max(1, total) * 100) + '%', badges,
      '<div class="sc-ttl">' + SA.T('Бестиарий') + '</div><div class="sc-big">📖</div><div class="sc-lv">' + (nb + ne) + ' / ' + total + '</div>' +
      '<div class="sc-sub">' + SA.T('Боссы: ') + '<b>' + nb + ' / ' + Object.keys(D.bosses).length + '</b></div><div class="sc-sub">' + SA.T('Враги: ') + '<b>' + ne + ' / ' + Object.keys(D.enemies).length + '</b></div>' +
      '<div class="sc-sub small">' + SA.T('Ударьте врага — откроется его слабость') + '</div>');
  };
  // Витрина питомника: питомец с вами, затем приручённые по уровню, затем остальные; справа — питомец с вами и корм.
  P.petShowcase = function (pr) {
    const D = this.D, S = D.sys.pets, ids = Object.keys(S), lvl = (id) => PF().petLevel(pr, id) || 0;
    const order = ids.slice().sort((a, b) => (b === pr.activePet) - (a === pr.activePet) || lvl(b) - lvl(a));
    const owned = ids.filter((id) => lvl(id) > 0).length, act = pr.activePet && S[pr.activePet];
    const badges = order.map((id) => ({ img: petSrc(id), name: S[id].name + (lvl(id) ? ' ' + '★'.repeat(lvl(id)) : ''), on: lvl(id) > 0 }));
    return this.showcase(SA.T('ПРИРУЧЕНО'), owned + ' / ' + ids.length, badges,
      '<div class="sc-ttl">' + SA.T('С вами') + '</div>' + (act ? '<div class="sc-pet"><img src="' + petSrc(pr.activePet) + '" alt=""></div><div class="sc-lv">' + act.name + '</div><div class="sc-sub">' + '★'.repeat(lvl(pr.activePet)) + '<i>' + '☆'.repeat(D.sys.petLevel.max - lvl(pr.activePet)) + '</i></div><div class="sc-sub small">' + act.desc + '</div>'
        : '<div class="sc-big">🐾</div><div class="sc-sub">' + SA.T('Питомец не выбран') + '</div>') +
      '<div class="sc-sub">' + SA.T('Корм: ') + '<b>' + PF().count(pr, 'pet_food') + '</b></div>');
  };
  P.panelElements = function () {
    const D = this.D, pr = this.game.profile, cur = PF().weaponStats(pr).el, tab = this.elTab || 'table';
    const extra = [['weapons', SA.T('Оружие')], ['armor', SA.T('Броня')], ['ach', SA.T('Достижения')], ['stats', SA.T('Статистика')]];
    const tabs = '<div class="tabs"><button class="tab' + (tab === 'table' ? ' on' : '') + SA.T('" data-et="table">Что сильнее</button><button class="tab') + (tab === 'best' ? ' on' : '') + SA.T('" data-et="best">Бестиарий</button>') +
      extra.map(([k, n]) => '<button class="tab' + (tab === k ? ' on' : '') + '" data-et="' + k + '">' + n + '</button>').join('') + '</div>';
    let body = '';
    if (tab === 'weapons' || tab === 'armor' || tab === 'ach' || tab === 'stats') body = this.codexBody(tab);
    else if (tab === 'table') {
      const chips = (list) => list.length ? list.map((k) => this.elChip(k)).join(' ') : '<span class="small">—</span>';
      let rows = '';
      for (const k in D.elements) {
        const e = D.elements[k];
        rows += '<div class="qx-row' + (k === cur ? ' on' : '') + '"><span class="qx-ico el" style="--elc:' + e.color + '"><b>' + e.name.slice(0, 1) + '</b></span>' +
          '<div class="qx-txt"><b>' + e.name + (k === cur ? ' <span class="qx-tag">' + SA.T('ваше оружие') + '</span>' : '') + '</b><span>' + (D.elementEffects[e.effect] || '') + '</span></div>' +
          '<div class="qx-el"><div><b class="up">×1.25</b> ' + chips(e.strong) + '</div><div><b class="down">×0.8</b> ' + chips(e.resisted) + '</div></div></div>';
      }
      const ring = (arr) => arr.map((k) => this.elChip(k)).join(' <b>→</b> ') + ' <b>→</b> ' + this.elChip(arr[0]);
      body = SA.T('<div class="elrings"><div><b>Круг высших</b><br>') + ring(['fey', 'dragon', 'angelic', 'demonic']) + SA.T('</div><div><b>Природа</b><br>') + this.elChip('fire') + ' <b>→</b> ' + this.elChip('nature') + ' <b>→</b> ' + this.elChip('water') + ' <b>→</b> ' + this.elChip('fire') + '</div></div>' +
        '<div class="qx-list">' + rows + '</div>';
    } else {
      const seen = (id, def) => { const k = !!pr.bestiary[id]; return '<div class="qx-row' + (k ? '' : ' done') + '"><span class="qx-ico"><img src="' + D.sprites[def.sprite].frames.down.src + '" alt=""' + (k ? '' : ' style="filter:brightness(0)"') + '></span><div class="qx-txt"><b>' + (k ? def.name : '???') + '</b><span>' + (k ? this.elChip(def.el) + SA.T(' · слабость: ') + (D.elementWeakTo[def.el].map((x) => this.elChip(x)).join(' ') || '—') : SA.T('Ударьте этого врага, чтобы узнать его слабость')) + '</span></div></div>'; };
      const nb = Object.keys(D.bosses).filter((id) => pr.bestiary[id]).length, ne = Object.keys(D.enemies).filter((id) => pr.bestiary[id]).length;
      body = this.bestShowcase(pr) + '<div class="cols"><div><div class="qx-sec">' + SA.T('Боссы') + ' · ' + nb + ' / ' + Object.keys(D.bosses).length + '</div><div class="qx-list">' + Object.keys(D.bosses).map((id) => seen(id, D.bosses[id])).join('') + '</div></div>' +
        '<div><div class="qx-sec">' + SA.T('Враги') + ' · ' + ne + ' / ' + Object.keys(D.enemies).length + '</div><div class="qx-list">' + Object.keys(D.enemies).map((id) => seen(id, D.enemies[id])).join('') + '</div></div></div>';
    }
    this.setPanel('elements', head(SA.T('Справочник')) + tabs + body, true);
    this.el.panelBox.querySelectorAll('[data-et]').forEach((b) => b.onclick = () => { this.elTab = b.dataset.et; this.panelElements(); });
  };

  const esc = (t) => String(t).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/\x22/g, '&quot;');
  // Справочник: всё оружие и броня (встреченное — с описанием, остальное — «???»), достижения с прогрессом, статистика.
  P.codexBody = function (tab) {
    const D = this.D, pr = this.game.profile;
    if (tab === 'weapons' || tab === 'armor') {
      const ids = tab === 'weapons' ? Object.keys(D.weapons) : Object.keys(D.armor);
      const known = ids.filter((id) => PF().codexHas(pr, id)).length;
      const row = (id) => {
        const def = tab === 'weapons' ? D.weapons[id] : D.armor[id], k = PF().codexHas(pr, id), rc = D.rarity[def.rarity] ? D.rarity[def.rarity].color : '#fff';
        const sub = !k ? SA.T('Ещё не найдено') : tab === 'weapons'
          ? esc(D.classes[def.cls].name) + ' · ' + this.elChip(def.el) + ' · ATK ' + def.atk + SA.T(' · этаж ') + def.floor
          : SA.T('Защита ') + def.def + (def.slot === 'head' ? SA.T(' · шлем') : SA.T(' · доспех')) + SA.T(' · этаж ') + (def.floor || 1);
        return '<div class="irow"' + (k ? '' : ' style="opacity:.55"') + '>' + SA.UIIcons.html(id) + '<div class="ii"><div class="in" style="color:' + (k ? rc : '#9aa4b2') + '">' + (k ? esc(def.name) : '???') + '</div><div class="is">' + sub + '</div></div></div>';
      };
      return '<div class="psub">' + SA.T('Найдено: ') + '<b>' + known + ' / ' + ids.length + '</b></div><div class="list">' + ids.map(row).join('') + '</div>';
    }
    if (tab === 'ach') {
      const list = D.sys.achievements || [], done = list.filter((a) => pr.achieved && pr.achieved[a.id]).length;
      const row = (a) => {
        const v = Math.min(a.need, PF().achieveValue(pr, a)), ok = !!(pr.achieved && pr.achieved[a.id]), k = a.need ? v / a.need : 0;
        const rw = (a.coins ? a.coins + ' ◉' : '') + (a.zcoin ? a.zcoin + ' zC' : '');
        return '<div class="irow"><div class="blessico">' + (ok ? '🏆' : '<i class="uic uic-lock"></i>') + '</div><div class="ii"><div class="in" style="color:' + (ok ? '#ffd23f' : '#e8e8f0') + '">' + esc(a.name) + ' <span class="small">· ' + rw + '</span></div><div class="is">' + esc(a.desc) +
          '</div><div style="height:6px;border-radius:3px;background:rgba(255,255,255,.12);margin-top:4px"><div style="height:6px;border-radius:3px;width:' + Math.round(k * 100) + '%;background:' + (ok ? '#ffd23f' : '#5ac8ff') + '"></div></div><div class="small">' + (a.need > 1 ? v + ' / ' + a.need : ok ? SA.T('получено') : '') + '</div></div></div>';
      };
      return this.achShowcase(pr) + '<div class="psub">' + SA.T('Получено: ') + '<b>' + done + ' / ' + list.length + '</b></div><div class="list">' + list.map(row).join('') + '</div>';
    }
    const s = pr.stats, fmtT = (t) => Math.floor(t / 3600) + SA.T(' ч ') + Math.floor((t % 3600) / 60) + SA.T(' мин');
    const cell = (n, v) => '<div>' + n + '<b>' + v + '</b></div>';
    return '<div class="sumgrid">' + cell(SA.T('Врагов побеждено'), s.kills || 0) + cell(SA.T('Забегов с добычей'), s.runsWon || 0) + cell(SA.T('Поражений'), s.deaths || 0) + cell(SA.T('Время в игре'), fmtT(s.playTime || 0)) +
      cell(SA.T('Разбито предметов'), s.props || 0) + cell(SA.T('Врагов взорвано'), s.barrelKills || 0) + cell(SA.T('Испытаний пройдено'), s.trials || 0) + cell(SA.T('Даров статуй'), s.statues || 0) +
      cell(SA.T('Рекорд Бездны'), (pr.abyss && pr.abyss.bestDepth) || 0) + cell(SA.T('Боссов встречено'), PF().achieveValue(pr, { kind: 'bosses' }) + ' / ' + Object.keys(D.bosses).length) +
      cell(SA.T('Оружия найдено'), PF().achieveValue(pr, { kind: 'codexW' }) + ' / ' + Object.keys(D.weapons).length) + cell(SA.T('Брони найдено'), PF().achieveValue(pr, { kind: 'codexA' }) + ' / ' + Object.keys(D.armor).length) + '</div>';
  };
  // Новое достижение: сообщение со звуком (награда уже на счёте).
  P.achievement = function (a) {
    SA.Audio.play('rare');
    this.toast('🏆 ' + SA.T('Достижение: ') + a.name + ' (+' + (a.coins ? a.coins + ' ◉' : '') + (a.zcoin ? a.zcoin + ' zC' : '') + ')');
  };

  // Магазин zCoin. В Android-приложении — Google Play; в браузере — тестовая оплата: деньги не списываются.
  P.panelZShop = function () {
    const D = this.D, pr = this.game.profile, pay = SA.Payments;
    if (!pay.available()) {
      this.setPanel('zshop', head(SA.T('Магазин zCoin')) + SA.T('<div class="empty">Покупки сейчас недоступны. Попробуйте позже.</div>'));
      return;
    }
    const prices = {};
    for (const p of pay.products()) prices[p.sku] = p.price;
    const cards = D.sys.zcoinPacks.map((p) => '<div class="pack"><div class="packz">' + (p.zc + p.bonus) + ' zC</div><div class="packb">' + (p.bonus ? '+' + p.bonus + SA.T(' в подарок') : '') + '</div><button class="btn go" data-pack="' + p.sku + '">' + prices[p.sku] + '</button></div>').join('');
    const hist = pr.purchases.slice(0, 5).map((x) => '<div class="small">' + new Date(x.t).toLocaleDateString() + ' · +' + x.zc + ' zC</div>').join('') || SA.T('<div class="small">Пока покупок не было</div>');
    this.setPanel('zshop', head(SA.T('Магазин zCoin'), SA.T('На счету: <b class="zc">') + pr.zcoin + ' zC</b>') +
      (pay.isTest() ? SA.T('<div class="testnote">Тестовый режим: настоящие деньги не списываются. Оплата через Google Play появится в версии для Android.</div>') : '') +
      '<div class="packs">' + cards + SA.T('</div><h3>История покупок</h3>') + hist +
      SA.T('<div class="menu"><button class="btn" id="restoreBtn">Восстановить покупки</button></div>'), true);
    const box = this.el.panelBox;
    box.querySelectorAll('[data-pack]').forEach((b) => b.onclick = () => this.buyZPack(b.dataset.pack));
    // сначала спросить магазин (Google Play отвечает асинхронно), потом выдать найденное
    box.querySelector('#restoreBtn').onclick = () => pay.refresh().then(() => {
      const zc = this.game.restorePurchases();
      if (!zc && this.game.saveBad) { this.panelSaveFail({ back: () => this.panelZShop() }); return; }
      this.toast(zc ? SA.T('Восстановлено: +') + zc + ' zC' : SA.T('Нет покупок для восстановления'));
      if (this.panelOpen === 'zshop') this.panelZShop();
    });
  };
  // Проверка для взрослых перед тратой настоящих денег: пример, который маленький ребёнок не решит.
  P.adultGate = function (then, back) {
    const a = 12 + Math.floor(Math.random() * 8), b = 3 + Math.floor(Math.random() * 7);
    this.setPanel('gate', head(SA.T('Только для взрослых')) + '<p class="askq">' + SA.T('Покупка за настоящие деньги. Если вы ребёнок — позовите родителей.') + '</p><p class="askq"><b>' + a + ' × ' + b + ' = ?</b></p>' +
      '<div class="btnrow" style="justify-content:center"><input type="tel" id="gateIn" maxlength="4" autocomplete="off" style="width:110px;text-align:center"></div>' +
      '<div class="menu"><button class="btn big go" id="gateYes">' + SA.T('Продолжить') + '</button><button class="btn big" id="gateNo">' + SA.T('Отмена') + '</button></div>');
    const box = this.el.panelBox, inp = box.querySelector('#gateIn');
    box.querySelector('#gateNo').onclick = () => { SA.Audio.play('click'); back(); };
    box.querySelector('#gateYes').onclick = () => {
      if (+inp.value === a * b) { SA.Audio.play('click'); then(); } else { SA.Audio.play('hurt'); this.toast(SA.T('Неверно')); this.adultGate(then, back); }
    };
  };
  P.buyZPack = function (sku) {
    this.adultGate(() => this.payZPack(sku), () => this.panelZShop());
  };
  P.payZPack = function (sku) {
    this.game.buyPack(sku).then((r) => {
      if (r.reason === 'save') { SA.Audio.play('hurt'); this.toast(SA.T('Покупка не засчитана: игра не смогла её сохранить. zCoin придут, как только сохранение заработает.')); this.panelSaveFail({ back: () => this.panelZShop() }); return; }
      if (r.status === 'ok') { SA.Audio.play('rare'); this.toast(SA.T('Зачислено: +') + r.zc + ' zC'); }
      else if (r.status === 'error' && r.reason === 'rejected') { SA.Audio.play('hurt'); this.toast(SA.T('Покупку не удалось подтвердить. Если деньги списались, Google Play вернёт их в течение 3 дней.')); }
      else if (r.status === 'error') { SA.Audio.play('hurt'); this.toast(SA.T('Покупка не прошла. Деньги не списаны.')); }
      else if (r.status === 'pending' && r.reason === 'verify') this.toast(SA.T('Оплата прошла, проверяем покупку. zCoin придут, как только сервер ответит.'));
      else if (r.status === 'pending') this.toast(SA.T('Оплата ещё не подтверждена. zCoin придут, как только она пройдёт.'));
      this.panelZShop();
    });
  };
  // Окно тестовой оплаты вместо окна Google Play.
  P.confirmTestPurchase = function (sku) {
    const pack = this.D.sys.zcoinPacks.find((p) => p.sku === sku);
    return new Promise((resolve) => {
      this.setPanel('zpay', SA.T('<div class="ph" style="justify-content:center"><h2>– оплата –</h2></div><div class="testnote">Тестовая оплата. Деньги не списываются.</div>') +
        '<div style="text-align:center"><div class="packz">' + (pack.zc + pack.bonus) + SA.T(' zC</div><div class="small">Цена: ') + pack.price + '</div></div>' +
        SA.T('<div class="menu"><button class="btn big go" id="payYes">Оплатить</button><button class="btn big" id="payNo">Отмена</button></div>'));
      this.el.panelBox.querySelector('#payYes').onclick = () => resolve(true);
      this.el.panelBox.querySelector('#payNo').onclick = () => resolve(false);
    });
  };

  // Картинка награды: вещь — иконкой, скин — героем в нём, питомец и маунт — портретом.
  P.rewardIcon = function (kind, id) {
    const D = this.D, pr = this.game.profile;
    if (kind === 'pet') return '<img class="ico" src="' + petSrc(id) + '">';
    if (kind === 'mount') return mountIco(id);
    if (kind === 'skin') { const k = D.sys.skins[id]; return '<img class="ico" src="' + D.sprites[k.sprite || D.heroes[pr.activeHero].sprite].frames.down.src + '"' + (k.filter ? ' style="filter:' + k.filter + '"' : '') + '>'; }
    return SA.UIIcons.html(id);
  };
  const kindName = (kind) => ({ skin: SA.T('скин'), pet: SA.T('питомец'), mount: SA.T('маунт') })[kind] || '';
  const pct = (v) => { const x = v * 100; return (x >= 10 ? x.toFixed(1) : x >= 0.1 ? x.toFixed(2) : x.toFixed(3)) + '%'; };
  // Алтарь: случайные сундуки за монеты (шанс каждой вещи виден до открытия) и сундуки за zCoin с известным содержимым.
  P.panelChests = function (tab) {
    const D = this.D, pr = this.game.profile, ids = PF().chestIds();
    tab = this.chestTab = tab || this.chestTab || ids[0];
    const tabs = ids.map((id) => '<button class="btn sm' + (tab === id ? ' go' : '') + '" data-ctab="' + id + '" style="box-shadow:inset 0 -4px 0 ' + D.sys.chests[id].color + '">' + D.sys.chests[id].name + '</button>').join('') +
      '<button class="btn sm' + (tab === 'z' ? ' zc' : '') + '" data-ctab="z">' + SA.T('Сундуки за zCoin') + '</button>';
    const hist = pr.chestHistory.slice(0, 8).map((h) => '<span style="color:' + D.rarity[h.rarity].color + '">' + PF().historyName(h) + '</span>').join(' · ') || SA.T('<span class="small">Пока пусто</span>');
    this.setPanel('chests', head(SA.T('Алтарь сундуков'), wallet(pr)) + '<div class="ctabs">' + tabs + '</div>' + (tab === 'z' ? this.zsetCards() : this.chestCard(tab)) +
      (tab === 'z' ? '' : '<h3>' + SA.T('История') + '</h3><div>' + hist + '</div>'), true);
    const box = this.el.panelBox;
    box.querySelectorAll('[data-ctab]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.panelChests(b.dataset.ctab); });
    box.querySelectorAll('[data-open]').forEach((b) => b.onclick = () => {
      const res = PF().openChest(pr, b.dataset.open);
      if (res.err) { this.toast(res.err); SA.Audio.play('hurt'); return; }
      this.game.save();
      this.rollAnim(res);
    });
    box.querySelectorAll('[data-zset]').forEach((b) => b.onclick = () => {
      const s = D.sys.zsets[b.dataset.zset];
      this.act(PF().buyZset(pr, b.dataset.zset), SA.T('Получено: ') + s.name, () => { if (this.world) this.world.refreshPlayerStats(); this.panelChests('z'); });
    });
  };
  // Рисунок сундука или набора алтаря (assets/icons/art/altar_<id>.webp); нет картинки — простой сундук цвета набора.
  P.chestPic = function (id, color) {
    const src = this.D.icons['art_altar_' + id];
    return src ? '<img class="chestart" src="' + src + '" alt="">' : '<i class="chestpic" style="--cc:' + color + '"></i>';
  };
  P.chestCard = function (type) {
    const D = this.D, pr = this.game.profile, c = D.sys.chests[type], price = PF().chestPrice(pr, type), dr = PF().chestDrops(pr, type), pity = pr.chestPity[type] || { rare: 0, epic: 0 };
    const order = ['epic', 'rare', 'uncommon', 'common'], sum = {};
    for (const d of dr.list) sum[d.rarity] = (sum[d.rarity] || 0) + d.chance;
    const name = (r) => '<span style="color:' + D.rarity[r].color + '">' + D.rarity[r].name + '</span>';
    const total = order.filter((r) => sum[r]).map((r) => name(r) + ': <b>' + pct(sum[r]) + '</b>').join(' · ');
    const rows = order.map((r) => dr.list.filter((d) => d.rarity === r).map((d) => '<div class="oddrow">' + this.rewardIcon(d.kind, d.id) + '<span class="oddn" style="color:' + D.rarity[r].color + '">' + PF().rewardName(d.kind, d.id) + (d.n > 1 ? ' ×' + d.n : '') + (kindName(d.kind) ? ' <i>' + kindName(d.kind) + '</i>' : '') + '</span><b>' + pct(d.chance) + '</b></div>').join('')).join('');
    const g = [];
    if (c.pityRare) g.push(SA.T('редкое или выше — не позже чем через ') + Math.max(1, c.pityRare - pity.rare) + SA.T(' откр.'));
    if (c.pityEpic) g.push(SA.T('высшее — не позже чем через ') + Math.max(1, c.pityEpic - pity.epic) + SA.T(' откр.'));
    return '<div class="chestcard"><div class="hn">' + c.name + '</div><div class="bigchest">' + this.chestPic(type, c.color) + '</div><div class="small">' + total + '</div>' +
      (g.length ? '<div class="small">' + SA.T('Гарант: ') + g.join(' · ') + '</div>' : '') +
      (dr.forced ? '<div class="activeTag">' + SA.T('Сработал гарант: шансы ниже — на это открытие') + '</div>' : '') +
      '<button class="btn big go" data-open="' + type + '"' + (pr.coins < price ? ' disabled' : '') + '>' + SA.T('Открыть · ') + price + ' ◉</button></div>' +
      '<div class="roll hidden" id="roll"><div class="rollstrip" id="rollStrip"></div><div class="rollmark"></div></div>' +
      '<h3>' + SA.T('Что может выпасть и с каким шансом') + '</h3><div class="odds">' + rows + '</div>' +
      '<div class="small">' + SA.T('Скины, питомцы и маунты, которые у вас уже есть, не выпадают — шансы пересчитаны без них.') + '</div>';
  };
  P.zsetCards = function () {
    const D = this.D, pr = this.game.profile;
    return '<div class="small">' + SA.T('Здесь нет случайности: вы получите всё, что показано. За то, что у вас уже есть, платить не нужно.') + '</div><div class="hgrid zsets">' + PF().zsetIds().map((id) => {
      const s = D.sys.zsets[id], price = PF().zsetPrice(pr, id);
      const parts = s.parts.map((x) => { const own = PF().ownsReward(pr, x.kind, x.id); return '<div class="oddrow' + (own ? ' dim' : '') + '">' + this.rewardIcon(x.kind, x.id) + '<span class="oddn">' + PF().rewardName(x.kind, x.id) + (x.n > 1 ? ' ×' + x.n : '') + (kindName(x.kind) ? ' <i>' + kindName(x.kind) + '</i>' : '') + '</span>' + (own ? '<b>✓</b>' : '') + '</div>'; }).join('');
      return '<div class="hcard"><div class="hn">' + s.name + '</div><div class="bigchest sm">' + this.chestPic(id, s.color) + '</div>' + parts +
        (price ? '<div class="small">' + SA.T('Выгода: ') + Math.round(s.discount * 100) + '%</div><button class="btn zc" data-zset="' + id + '"' + (pr.zcoin < price ? ' disabled' : '') + '>' + price + ' zC</button>' : '<div class="activeTag">' + SA.T('Уже есть') + '</div>') + '</div>';
    }).join('') + '</div>';
  };
  // Прокрутка ленты: результат уже определён и записан, анимация его только показывает.
  P.rollAnim = function (res) {
    const D = this.D, box = this.el.panelBox, roll = box.querySelector('#roll'), strip = box.querySelector('#rollStrip');
    box.querySelectorAll('[data-open],[data-ctab]').forEach((b) => b.disabled = true);
    roll.classList.remove('hidden');
    let html = '';
    const N = 34, WIN = 30;
    for (let i = 0; i < N; i++) {
      const d = i === WIN ? res : res.list[Math.floor(Math.random() * res.list.length)];
      html += '<div class="rcell" style="border-color:' + D.rarity[d.rarity].color + '">' + this.rewardIcon(d.kind, d.id) + '</div>';
    }
    strip.innerHTML = html;
    this.mountIcons(strip);
    strip.style.transition = 'none'; strip.style.transform = 'translateX(0)';
    requestAnimationFrame(() => requestAnimationFrame(() => {
      strip.style.transition = 'transform 3.2s cubic-bezier(.12,.75,.2,1)';
      const cw = 76, center = roll.clientWidth / 2;
      strip.style.transform = 'translateX(' + (center - (WIN * cw + cw / 2)) + 'px)';
    }));
    let ticks = 0;
    const tk = setInterval(() => { SA.Audio.play('click'); if (++ticks > 16) clearInterval(tk); }, 160);
    setTimeout(() => {
      SA.Audio.play(res.rarity === 'epic' || res.rarity === 'rare' ? 'rare' : 'pick');
      this.toast(SA.T('Выпало: ') + PF().rewardName(res.kind, res.id) + (res.n > 1 ? ' ×' + res.n : '') + ' (' + D.rarity[res.rarity].name + ')');
      if (this.world) this.world.refreshPlayerStats();
      setTimeout(() => { if (this.panelOpen === 'chests') this.panelChests(); }, 900);
    }, 3400);
  };
  P.heroChanged = function () {
    const pr = this.game.profile, D = this.D;
    // стартовое оружие нового героя — в руки, если сейчас в руках стартовое другого героя
    const h = D.heroes[pr.activeHero], w = pr.items.find((i) => i.id === h.startWeapon), cur = PF().itemByUid(pr, pr.equip.weapon);
    if (w && cur && D.heroOrder.some((id) => D.heroes[id].startWeapon === cur.id)) PF().setWeapon(pr, pr.activeSet, w.uid);
    pr.sets.forEach((s) => { s.skill = null; });
    this.game.save();
    const pos = [this.world.player.x, this.world.player.y];
    this.game.startHub();
    this.world.player.x = pos[0]; this.world.player.y = pos[1];
    this.panelHeroes();
  };

  // Снаряжение (только в хабе: Хранитель склада и кристалл): два оружия с собой и навык к каждому, броня, склад.
  // В данже окна нет — оружие подбирают с пола кнопкой атаки, носят два.
  P.panelGear = function () {
    const D = this.D, pr = this.game.profile, st = PF().heroStats(pr);
    const setCard = (i) => {
      const s = pr.sets[i], inst = s.weapon && PF().itemByUid(pr, s.weapon), cur = PF().runningSkill(pr, i);
      const issue = s.skill ? PF().skillIssue(pr, s.skill, i) : null;
      const opts = PF().skillChoices(pr, i).map((sid) => { const bad = PF().skillIssue(pr, sid, i); return '<option value="' + sid + '"' + (sid === cur ? ' selected' : '') + (bad ? ' disabled' : '') + '>' + D.skills[sid].name + (bad ? ' — ' + bad : '') + '</option>'; }).join('');
      return '<div class="setcard' + (pr.activeSet === i ? ' on' : '') + SA.T('"><h4>Оружие ') + (i + 1) + (pr.activeSet === i ? SA.T(' · в руках') : '') + '</h4>' +
        '<div class="setline">' + (inst ? SA.UIIcons.html(inst.id) + '<div><b>' + D.weapons[inst.id].name + (inst.plus ? ' +' + inst.plus : '') + '</b><br><span class="small">' + PF().archOf(inst).name + ' · ' + D.elements[D.weapons[inst.id].el].name + '</span></div>' : SA.T('<span class="small">Пусто — выберите оружие ниже</span>')) + '</div>' +
        (inst ? SA.T('<div class="setline">Навык: <select data-setskill="') + i + '">' + opts + '</select></div>' : '') +
        (issue ? '<div class="warn small">' + issue + SA.T(' — действует запасной: ') + D.skills[cur].name + '</div>' : '') + '</div>';
    };
    const w = PF().weaponStats(pr);
    let items = '';
    const sorted = pr.items.slice().sort((a, b) => (D.weapons[b.id] ? 1 : 0) - (D.weapons[a.id] ? 1 : 0) || (PF().itemDef(b.id).atk || PF().itemDef(b.id).def) - (PF().itemDef(a.id).atk || PF().itemDef(a.id).def));
    for (const it of sorted) {
      const def = PF().itemDef(it.id);
      let extra;
      if (D.weapons[it.id]) {
        const cmp = diff(Math.round(def.atk * (1 + D.upgrade.atkPerLevel * (it.plus || 0))), w.atk);
        extra = cmp + '<div class="btnrow">' + [0, 1].map((n) => pr.sets[n].weapon === it.uid ? SA.T('<span class="activeTag">Оружие ') + (n + 1) + '</span>' : '<button class="btn sm" data-set="' + it.uid + '" data-n="' + n + SA.T('">Взять ') + (n + 1) + '</button>').join('') + '</div>';
      } else {
        const head = PF().isHelmet(it.id), cur = (head ? PF().helmetDef(pr) : PF().armorDef(pr)) || { def: 0 };
        extra = it.uid === pr.equip.armor || it.uid === pr.equip.helmet ? SA.T('<div class="activeTag">Надето</div>') : diff(def.def, cur.def) + '<button class="btn sm" data-eq="' + it.uid + SA.T('">Надеть</button>');
      }
      items += this.itemRow(it.id, extra, it);
    }
    let stacks = '';
    for (const id in pr.stacks) if (pr.stacks[id] > 0) stacks += '<div class="stk" title="' + PF().itemDef(id).name + '">' + SA.UIIcons.html(id) + '<span>' + pr.stacks[id] + '</span><div class="stn">' + PF().itemDef(id).name + '</div></div>';
    const hero = D.heroes[pr.activeHero];
    this.setPanel('gear', head(SA.T('Снаряжение'), hero.name + SA.T(' · ур. ') + PF().heroLevel(pr) + ' · HP ' + st.maxHp + ' · DEF ' + st.def + SA.T(' · на складе ') + pr.items.length + '/' + PF().INV_CAP) +
      '<div class="small" style="margin-bottom:6px">' + SA.T('В забег берутся два оружия — меняются одной кнопкой. Новое оружие подбирается в данже кнопкой атаки.') + '</div>' +
      '<div class="sets">' + setCard(0) + setCard(1) + '</div>' +
      SA.T('<div class="cols"><div class="col"><h3>Склад</h3><div class="list">') + items + SA.T('</div></div><div class="col"><h3>Материалы и зелья</h3><div class="stacks">') + (stacks || SA.T('<div class="empty">Пусто</div>')) + '</div></div></div>', true);
    const box = this.el.panelBox, redraw = () => { this.game.save(); this.world.refreshPlayerStats(); SA.Audio.play('pick'); this.panelGear(); };
    box.querySelectorAll('[data-set]').forEach((b) => b.onclick = () => { PF().setWeapon(pr, +b.dataset.n, b.dataset.set); redraw(); });
    box.querySelectorAll('[data-eq]').forEach((b) => b.onclick = () => { PF().wear(pr, b.dataset.eq); redraw(); });
    box.querySelectorAll('[data-setskill]').forEach((b) => b.onchange = () => { PF().setSkill(pr, +b.dataset.setskill, b.value); redraw(); });
  };
  const diff = (a, b) => (a === b ? '' : '<span class="' + (a > b ? 'up' : 'down') + '">' + (a > b ? '▲' : '▼') + Math.abs(a - b) + '</span>');

  // Питомник: коллекция, покупка, развитие, выбор активного.
  P.panelPets = function () {
    const D = this.D, pr = this.game.profile, S = D.sys.pets;
    let cards = '';
    for (const id in S) {
      const d = S[id], lvl = PF().petLevel(pr, id), active = pr.activePet === id;
      let btn;
      if (lvl) {
        const c = PF().petUpgradeCost(pr, id);
        btn = (active ? SA.T('<div class="activeTag">С вами</div>') : '<button class="btn sm go" data-pick="' + id + SA.T('">Взять</button>')) +
          (c ? '<button class="btn sm" data-pup="' + id + '"' + (PF().count(pr, 'pet_food') < c.feed || pr.coins < c.coins ? ' disabled' : '') + SA.T('>Ур. ') + (lvl + 1) + SA.T(': корм ') + c.feed + ' · ' + c.coins + ' ◉</button>' : SA.T('<span class="cnt">МАКС</span>'));
      } else if (d.source === 'quest') btn = SA.T('<div class="lockmsg">Задание: ') + D.sys.quests[d.quest].name + '</div>';
      else { const z = d.currency === 'zcoin'; btn = '<button class="btn sm' + (z ? ' zc' : '') + '" data-pbuy="' + id + '"' + ((z ? pr.zcoin : pr.coins) < d.price ? ' disabled' : '') + '>' + d.price + (z ? ' zC' : ' ◉') + '</button>'; }
      cards += '<div class="qx-row pet' + (active ? ' on' : lvl ? '' : ' done') + '"><span class="qx-ico big"><img src="' + petSrc(id) + '" alt=""' + (lvl ? '' : ' style="filter:brightness(.55)"') + '>' + (active ? '<em>✓</em>' : '') + '</span>' +
        '<div class="qx-txt"><b>' + d.name + (lvl ? ' <span class="qx-stars">' + '★'.repeat(lvl) + '<i>' + '☆'.repeat(D.sys.petLevel.max - lvl) + '</i></span>' : '') + '</b><span>' + d.desc + '</span></div>' +
        '<div class="qx-side"><span class="qx-prog">' + (lvl ? SA.T('ур. ') + lvl + ' / ' + D.sys.petLevel.max : SA.T('не приручён')) + '</span><div class="qx-btns">' + btn + '</div></div></div>';
    }
    this.setPanel('pets', head(SA.T('Питомник'), wallet(pr) + SA.T(' · корм: <b>') + PF().count(pr, 'pet_food') + '</b>') + this.petShowcase(pr) + '<div class="qx-list">' + cards + '</div>' + (pr.activePet ? SA.T('<div class="menu"><button class="btn alt" id="petOff">Оставить питомца дома</button></div>') : ''), true);
    const box = this.el.panelBox, redraw = () => this.panelPets(), respawn = () => {
      const w = this.world; w.petCollectR = 0;
      w.pet = pr.activePet ? SA.Pets.make(w, pr.activePet) : null;
    };
    box.querySelectorAll('[data-pick]').forEach((b) => b.onclick = () => { pr.activePet = b.dataset.pick; respawn(); this.game.save(); SA.Audio.play('pick'); redraw(); });
    box.querySelectorAll('[data-pbuy]').forEach((b) => b.onclick = () => { const had = pr.activePet; this.act(PF().buyPet(pr, b.dataset.pbuy), SA.T('Новый питомец: ') + S[b.dataset.pbuy].name, null); if (!had && pr.activePet) respawn(); redraw(); });
    box.querySelectorAll('[data-pup]').forEach((b) => b.onclick = () => { this.act(PF().upgradePet(pr, b.dataset.pup), SA.T('Питомец вырос!'), null); if (pr.activePet === b.dataset.pup) respawn(); redraw(); });
    const off = box.querySelector('#petOff'); if (off) off.onclick = () => { pr.activePet = null; respawn(); this.game.save(); redraw(); };
  };

  // Стилист и гардероб: только внешний вид.
  P.panelWardrobe = function () {
    const D = this.D, pr = this.game.profile, S = D.sys.skins, hero = D.heroes[pr.activeHero], cur = pr.skins.hero[pr.activeHero] || '';
    const src = D.sprites[hero.sprite].frames.down.src;
    let cards = '<div class="hcard' + (!cur ? ' on' : '') + '"><img src="' + src + SA.T('"><div class="hn">Обычный</div>') + (!cur ? SA.T('<div class="activeTag">Надет</div>') : SA.T('<button class="btn sm go" data-wear="">Надеть</button>')) + '</div>';
    for (const id in S) {
      const s = S[id], own = pr.skins.owned.includes(id), z = s.currency === 'zcoin';
      if ((s.season || s.currency === 'chest') && !own) continue;   // праздничные — из лавки, особые — из сундуков
      if (s.hero && s.hero !== pr.activeHero) continue;   // переодевание — только своему герою
      const btn = cur === id ? SA.T('<div class="activeTag">Надет</div>') : own ? '<button class="btn sm go" data-wear="' + id + SA.T('">Надеть</button>') : '<button class="btn sm' + (z ? ' zc' : '') + '" data-sbuy="' + id + '"' + ((z ? pr.zcoin : pr.coins) < s.price ? ' disabled' : '') + '>' + s.price + (z ? ' zC' : ' ◉') + '</button>';
      const img = s.sprite ? '<img src="' + D.sprites[s.sprite].frames.down.src + '">' : '<img src="' + src + '" style="filter:' + s.filter + '">';
      cards += '<div class="hcard' + (cur === id ? ' on' : '') + '">' + img + '<div class="hn">' + s.name + '</div>' + btn + '</div>';
    }
    this.setPanel('wardrobe', head(SA.T('Стилист и гардероб'), hero.name + SA.T(' · скины меняют только внешний вид · ') + wallet(pr)) + '<div class="hgrid">' + cards + '</div>', true);
    const box = this.el.panelBox;
    box.querySelectorAll('[data-sbuy]').forEach((b) => b.onclick = () => this.act(PF().buySkin(pr, b.dataset.sbuy), SA.T('Скин куплен'), () => this.panelWardrobe()));
    box.querySelectorAll('[data-wear]').forEach((b) => b.onclick = () => { pr.skins.hero[pr.activeHero] = b.dataset.wear; this.game.save(); this.world.refreshPlayerStats(); SA.Audio.play('pick'); this.panelWardrobe(); });
  };

  // Журнал заданий
  // Журнал заданий (как в лобби MOBA): строка — иконка награды и очков активности, название и описание, прогресс и кнопка;
  // внизу — очки активности дня (четыре сундука на полосе) и недели (две большие награды). Стиль — наш (дерево, золото).
  const QX_CHEST = { day: ['chest_1', 'chest_2', 'chest_3', 'chest_rare'], week: ['chest_4', 'chest_5'] };
  // Сколько до обновления заданий (полночь по UTC, как SA.Quests).
  const untilReset = () => { const left = 86400000 - (Date.now() % 86400000), h = Math.floor(left / 3600000), m = Math.floor(left % 3600000 / 60000); return h + SA.T(' ч ') + m + SA.T(' мин'); };
  P.questIcon = function (r) {   // не rewardIcon: одноимённая функция выше рисует призы сундуков
    const D = this.D, mat = Object.keys(D.materials)[0];
    const tile = (inner, n) => '<span class="qx-ico">' + inner + (n ? '<em>' + n + '</em>' : '') + '</span>';
    if (r.pet) return tile('<img src="' + petSrc(r.pet) + '" alt="">', '');
    if (r.potion) return tile(SA.UIIcons.html('potion_s'), r.potion);
    if (r.feed) return tile(SA.UIIcons.html('pet_food'), r.feed);
    if (r.token) return tile(SA.UIIcons.html('skill_token'), r.token);
    if (r.mat) return tile(SA.UIIcons.html(mat), r.mat);
    return tile('<b class="qx-coin">◉</b>', r.coins || '');
  };
  P.panelQuests = function () {
    const D = this.D, pr = this.game.profile, S = D.sys.quests, Q = SA.Quests;
    Q.refresh(pr);
    const act = Q.activityView(pr), A = Q.ACT;
    const rewardText = (r) => [r.coins && r.coins + ' ◉', r.feed && SA.T('корм ×') + r.feed, r.potion && SA.T('зелье ×') + r.potion, r.token && SA.T('жетон ×') + r.token, r.mat && SA.T('материал ×') + r.mat, r.pet && SA.T('питомец: ') + D.sys.pets[r.pet].name].filter(Boolean).join(', ');
    const row = (id) => {
      const d = S[id], st = Q.state(pr, id);
      let btn;
      if (st === 'done') btn = '<span class="qx-done">✓ ' + SA.T('Готово') + '</span>';
      else if (st === 'active') {
        btn = (id === 'cook' ? '<button class="btn sm go" id="qCook">' + SA.T('Готовить') + '</button>' : id === 'lesson' ? '<button class="btn sm go" id="qLesson">' + SA.T('Отвечать') + '</button>' : Q.canTurnIn(pr) ? '<button class="btn sm go" id="qTurn">' + SA.T('Сдать') + '</button>' : '') +
          '<button class="btn sm alt" id="qDrop">' + SA.T('Бросить') + '</button>';
      } else btn = '<button class="btn sm go" data-q="' + id + '"' + (pr.quests.active ? ' disabled' : '') + '>' + SA.T('Вперёд') + '</button>';
      const prog = st === 'done' ? '1/1' : st === 'active' ? Q.progressText(pr) : '0/1';
      return '<div class="qx-row' + (st === 'active' ? ' on' : st === 'done' ? ' done' : '') + '">' + this.questIcon(d.reward) +
        (d.daily ? '<span class="qx-ico act"><b>⚡</b><em>' + A.per + '</em></span>' : '') +
        '<div class="qx-txt"><b>' + d.name + '</b><span>' + d.desc + '</span><small>' + SA.T('Награда: ') + rewardText(d.reward) + '</small></div>' +
        '<div class="qx-side"><span class="qx-prog">' + prog + '</span><div class="qx-btns">' + btn + '</div></div></div>';
    };
    // сундук активности: открыт — галочка, хватает очков — светится и открывается нажатием
    const chest = (kind, i, m, pts, got) => {
      const done = got.includes(i), ready = !done && pts >= m.at;
      return '<button class="qx-chest' + (done ? ' got' : ready ? ' ready' : '') + '" data-act="' + kind + ':' + i + '" title="' + rewardText(m.r) + '"><img src="assets/objects/' + QX_CHEST[kind][i] + (done ? 'o' : '') + '.webp" alt="">' + (done ? '<i>✓</i>' : '') + '<span>' + m.at + '</span></button>';
    };
    const max = A.day[A.day.length - 1].at, pct = Math.min(100, act.pts / max * 100);
    const actHtml = '<div class="qx-act"><div class="qx-shield"><b>' + act.pts + '</b></div><div class="qx-day"><div class="qx-lbl">⚡ ' + SA.T('Сегодняшние очки активности') + '</div>' +
      '<div class="qx-chests">' + A.day.map((m, i) => chest('day', i, m, act.pts, act.got)).join('') + '</div>' +
      '<div class="qx-track"><i style="width:' + pct.toFixed(1) + '%"></i>' + A.day.map((m) => '<s style="left:' + (m.at / max * 100).toFixed(1) + '%"></s>').join('') + '</div></div>' +
      '<div class="qx-week"><div class="qx-shield gold"><b>' + act.wpts + '</b></div><div><div class="qx-lbl">⚡ ' + SA.T('Недельные очки активности') + '</div><div class="qx-chests wk">' + A.week.map((m, i) => chest('week', i, m, act.wpts, act.wgot)).join('') + '</div></div></div></div>';
    const ids = Object.keys(S);
    this.setPanel('quests', head(SA.T('Задания'), SA.T('Задания обновятся через: ') + '<b>' + untilReset() + '</b>') +
      '<div class="qx-list">' + ids.filter((i) => S[i].daily).map(row).join('') +
      '<div class="qx-sec">' + SA.T('Друзья-питомцы') + '</div>' + ids.filter((i) => !S[i].daily).map(row).join('') + '</div>' + actHtml, true);
    const box = this.el.panelBox, redraw = () => this.panelQuests();
    box.querySelectorAll('[data-q]').forEach((b) => b.onclick = () => {
      const e = Q.start(this.game, b.dataset.q);
      if (e) { this.toast(e); return; }
      SA.Audio.play('pick');
      if (b.dataset.q === 'cook') this.cookGame(); else if (b.dataset.q === 'lesson') this.lessonGame(); else this.closePanel();
    });
    box.querySelectorAll('[data-act]').forEach((b) => b.onclick = () => {
      const [kind, i] = b.dataset.act.split(':'), r = Q.claimActivity(pr, kind, +i);
      if (r.err) { this.toast(r.err); return; }
      SA.Audio.play('rare'); this.game.save(); this.toast(SA.T('Получено: ') + r.text); redraw();
    });
    const dq = box.querySelector('#qDrop'); if (dq) dq.onclick = () => { Q.abandon(this.game); redraw(); };
    const tq = box.querySelector('#qTurn'); if (tq) tq.onclick = () => { const e = Q.turnIn(this.game); if (e) this.toast(e); this.closePanel(); };
    const ck = box.querySelector('#qCook'); if (ck) ck.onclick = () => this.cookGame();
    const ls = box.querySelector('#qLesson'); if (ls) ls.onclick = () => this.lessonGame();
  };
  // Готовка: три нажатия, пока метка в зелёной зоне.
  P.cookGame = function () {
    let round = 0, ok = 0, t = 0, raf = 0, zone = 35;
    this.setPanel('cook', head(SA.T('Обед для кузнеца'), SA.T('Нажимайте, когда метка в зелёной зоне')) + SA.T('<div class="cooktrack"><div class="cookzone" id="ckz"></div><div class="cookmark" id="ckm"></div></div><div class="menu"><button class="btn big go" id="ckBtn">Помешать!</button></div><div class="small" id="ckt" style="text-align:center"></div>'));
    const box = this.el.panelBox, m = box.querySelector('#ckm'), z = box.querySelector('#ckz'), txt = box.querySelector('#ckt');
    const place = () => { zone = 15 + Math.random() * 55; z.style.left = zone + '%'; z.style.width = '20%'; txt.textContent = SA.T('Удачно: ') + ok + SA.T(' · попытка ') + (round + 1) + SA.T(' из 5'); };
    place();
    const tick = () => { t += 0.016; m.style.left = (50 + 50 * Math.sin(t * 3.4)) + '%'; if (this.panelOpen === 'cook') raf = requestAnimationFrame(tick); };
    raf = requestAnimationFrame(tick);
    box.querySelector('#ckBtn').onclick = () => {
      const pos = 50 + 50 * Math.sin(t * 3.4);
      if (pos >= zone && pos <= zone + 20) { ok++; SA.Audio.play('coin'); } else SA.Audio.play('hurt');
      round++;
      if (ok >= 3) { cancelAnimationFrame(raf); this.closePanel(); SA.Quests.complete(this.game, 'cook'); return; }
      if (round >= 5) { round = 0; ok = 0; this.toast(SA.T('Подгорело! Ещё раз')); }
      place();
    };
  };
  // Урок стихий: пять вопросов, можно ошибаться.
  P.lessonGame = function () {
    const D = this.D, qs = SA.Quests.lessonQuestions(D, 5);
    let i = 0;
    const show = () => {
      const q = qs[i];
      this.setPanel('lesson', head(SA.T('Урок стихий'), SA.T('Вопрос ') + (i + 1) + SA.T(' из ') + qs.length) + SA.T('<div style="text-align:center;font-size:17px">Что эффективнее против стихии ') + this.elChip(q.target) + '?</div><div class="quiz">' + q.options.map((k) => '<button class="btn" data-a="' + k + '" style="background:' + D.elements[k].color + ';color:#111;text-shadow:none">' + D.elements[k].name + '</button>').join('') + '</div>');
      this.el.panelBox.querySelectorAll('[data-a]').forEach((b) => b.onclick = () => {
        if (b.dataset.a !== q.right) { SA.Audio.play('hurt'); this.toast(SA.T('Подсказка: окно стихий — кнопка K')); b.disabled = true; return; }
        SA.Audio.play('coin');
        if (++i >= qs.length) { this.closePanel(); SA.Quests.complete(this.game, 'lesson'); } else show();
      });
    };
    show();
  };

  // Тестовые деньги: при выключении кошелёк сбрасывается к 0, чтобы не путать с заработанным.
  P.setDevMoney = function (on, redraw) {
    const pr = this.game.profile;
    pr.settings.devMoney = on;
    if (on) { pr.coins = 9999999; pr.zcoin = 9999999; } else { pr.coins = 0; pr.zcoin = 0; }
    this.game.save();
    this.toast(on ? SA.T('Бесконечные деньги включены') : SA.T('Бесконечные деньги выключены'));
    if (redraw) redraw();
  };

  // Пауза: комплекты и питомец в слотах, три главные кнопки.
  P.panelPause = function () {
    const pr = this.game.profile, inD = this.world && this.world.kind === 'dungeon', w = this.world;
    const D = this.D;
    const item = (uid, empty, on) => { const inst = uid && PF().itemByUid(pr, uid); return '<span class="pchip' + (on ? ' on' : '') + '">' + (inst ? SA.UIIcons.html(inst.id) + '<span>' + PF().itemDef(inst.id).name + (inst.plus ? ' +' + inst.plus : '') + '</span>' : '<span class="small">' + empty + '</span>') + '</span>'; };
    const seed = inD && w.seed ? SA.T('<div class="small" style="text-align:center">Номер генерации: ') + w.seed + '</div>' : '';
    const temp = PF().tempWeapons(pr).length;
    // сводка: где мы и что с собой — подписано словами
    let where = '';
    if (inD) {
      const pg = w.dungeon.progress(), wx = w.weather ? D.sys.weather[w.weather] : null;
      where = '<div class="pz-where"><b>' + (w.mode === 'abyss' ? SA.T('Бездна · глубина ') + pg.depth : this.el.title.textContent) + '</b>' + (w.mode === 'abyss' ? '' : ' · ' + SA.T('комнаты ') + pg.cleared + '/' + pg.total) +
        (wx ? '<div class="small">' + wx.name + ': ' + wx.desc + '</div>' : '') + '</div>';
    }
    const bless = inD ? D.sys.blessings.filter((b) => w.blessCount && w.blessCount[b.id]).map((b) => '<span class="pchip">' + b.name + (w.blessCount[b.id] > 1 ? ' ×' + w.blessCount[b.id] : '') + ' · ' + b.desc + '</span>').join('') : '';
    const pet = pr.activePet ? D.sys.pets[pr.activePet] : null;
    this.setPanel('pause', SA.T('<div class="ph" style="justify-content:center"><h2>– пауза –</h2></div>') + where +
      '<div class="pz-grid"><div><b>' + SA.T('Оружие') + '</b><div class="gchips">' + item(pr.sets[0].weapon, SA.T('пусто'), pr.activeSet === 0) + item(pr.sets[1].weapon, SA.T('второе — найдите в данже'), pr.activeSet === 1) + '</div></div>' +
      '<div><b>' + SA.T('Защита') + '</b><div class="gchips">' + item(pr.equip.armor, SA.T('без брони')) + item(pr.equip.helmet, SA.T('без шлема')) + (pet ? '<span class="pchip"><img src="' + petSrc(pr.activePet) + '"><span>' + pet.name + '</span></span>' : '') + '</div></div></div>' +
      (bless ? '<div class="pz-bless"><b>' + SA.T('Благословения') + '</b><div class="gchips">' + bless + '</div></div>' : '') + seed +
      '<div class="menu pz-menu">' +
      SA.T('<button class="btn big go" data-close>Продолжить</button>') +
      SA.T('<button class="btn big" id="settingsBtn">Настройки</button>') +
      (inD ? '<button class="btn big" id="leaveBtn">' + (this.canLeaveWin(w) ? SA.T('В хаб с добычей') : SA.T('Покинуть забег')) + '</button>' : SA.T('<button class="btn big" id="titleBtn">Главное меню</button>')) +
      (inD && SA.Guide.active(pr) ? '<button class="btn" id="skipGuide">' + SA.T('Пропустить обучение') + '</button>' : '') +
      '<button class="btn alt" id="exitBtn">' + SA.T('Выйти из игры') + '</button></div>' +
      (inD && !this.canLeaveWin(w) ? '<div class="small" style="text-align:center">' + SA.T('Выйти с добычей можно только после босса этажа. Если покинуть забег сейчас, всё найденное пропадёт: оружие') + (temp ? ' (' + temp + SA.T(' шт.)') : '') + SA.T(', монеты, материалы и зелья. Опыт героя останется.') + '</div>' : ''));
    const box = this.el.panelBox;
    box.querySelector('#settingsBtn').onclick = () => this.panelSettings();
    const sg = box.querySelector('#skipGuide');
    if (sg) sg.onclick = () => { this.guideSkip(); this.toast(SA.T('Обучение пропущено')); this.closePanel(); };
    const lb = box.querySelector('#leaveBtn');
    if (lb) lb.onclick = () => {
      const won = this.canLeaveWin(w);
      const go = () => { this.closePanel(true); this.game.save(); this.game.leaveDungeon(won ? 'win' : 'leave'); };
      if (won) go();
      else this.ask(SA.T('Покинуть забег? Всё найденное в нём пропадёт.'), SA.T('Покинуть забег'), go, () => this.panelPause());
    };
    const tb = box.querySelector('#titleBtn');
    if (tb) tb.onclick = () => { this.game.save(); this.closePanel(true); this.showTitle(() => this.game.startHub()); };
    box.querySelector('#exitBtn').onclick = () => this.ask(SA.T('Выйти из игры? Прогресс сохранится.') + (inD && !this.canLeaveWin(w) ? ' ' + SA.T('Забег прервётся — найденное в нём пропадёт.') : ''), SA.T('Выйти из игры'), () => this.exitGame(), () => this.panelPause());
  };
  // Выход из игры: в приложении Android — закрыть приложение (@capacitor/app), в браузере — сохранить и попробовать закрыть вкладку.
  P.exitGame = function () {
    const w = this.world;
    if (w && w.kind === 'dungeon' && !this.canLeaveWin(w)) this.game.leaveDungeon('leave');   // прерванный забег — как «Покинуть забег»
    const leave = (saved) => {
      const app = window.Capacitor && window.Capacitor.Plugins && window.Capacitor.Plugins.App;
      if (app && app.exitApp) { app.exitApp(); return; }
      try { window.close(); } catch (e) { /* вкладку, открытую не скриптом, браузер не закроет */ }
      setTimeout(() => { this.closePanel(true); this.toast(saved ? SA.T('Игра сохранена — можно закрыть вкладку браузера') : SA.T('Игра не сохранена. Вкладку браузера можно закрыть.')); }, 300);
    };
    if (this.game.save()) { leave(true); return; }
    this.panelSaveFail({ done: () => leave(true), leave: () => leave(false), leaveText: SA.T('Выйти без сохранения') });
  };
  // Выйти с добычей можно после босса этажа (или после победы в разломе/Бездне).
  P.canLeaveWin = function (w) {
    const dg = w && w.dungeon;
    return !!(dg && dg.finished && (dg.mode !== 'story' || dg.finale === 'boss'));
  };
  // Настройки — окно во весь экран: вкладки слева, разделы с заголовками по центру, переключатели «Выкл. | Вкл.»,
  // карточки-пресеты (графика, прицел), снизу — язык, лицензии и сброс.
  P.panelSettings = function () {
    const pr = this.game.profile, s = pr.settings, touch = SA.Input.touchDevice(), rel = this.D.sys.build.release;
    const tabs = [['main', SA.T('Основное')], ['ctrl', SA.T('Управление')], ['ui', SA.T('Интерфейс')], ['sound', SA.T('Звук')], ['lang', SA.T('Язык')], ['data', SA.T('Аккаунт')]];
    const tab = tabs.some((t) => t[0] === this.setTab) ? this.setTab : 'main';
    const sec = (t) => '<div class="msec"><span>' + t + '</span></div>';
    // строка «подпись — Выкл. | Вкл.»; нажатие по переключателю меняет значение
    const sw = (id, on, text, dis, hint) => '<div class="mrow' + (dis ? ' dis' : '') + '"><span class="ml">' + text + '</span><button class="mseg" id="' + id + '"' + (dis ? ' disabled' : '') + '><b' + (on ? '' : ' class="on"') + '>' + SA.T('Выкл.') + '</b><b' + (on ? ' class="on"' : '') + '>' + SA.T('Вкл.') + '</b></button></div>' + (hint ? '<div class="mhint">' + hint + '</div>' : '');
    // строка с выбором из нескольких значений
    const pick = (attr, cur, opts, text) => '<div class="mrow"><span class="ml">' + text + '</span><span class="mseg multi">' + opts.map(([v, n]) => '<button data-' + attr + '="' + v + '"' + (cur === v ? ' class="on"' : '') + '>' + n + '</button>').join('') + '</span></div>';
    const card = (attr, v, on, title, sub, ico) => '<button class="mpre' + (on ? ' on' : '') + '" data-' + attr + '="' + v + '"><i>' + ico + '</i><b>' + title + '</b><small>' + sub + '</small></button>';
    let body = '';
    if (tab === 'main') {
      const g = s.gfx || 'auto';
      body = sec(SA.T('Качество графики')) + '<div class="mpresets four">' +
        card('gfx', 'auto', g === 'auto', SA.T('Авто'), SA.T('Качество подстраивается под скорость устройства'), '◉') +
        card('gfx', 'high', g === 'high', SA.T('Высокое'), SA.T('Полное разрешение. Для мощных устройств'), '✦') +
        card('gfx', 'low', g === 'low', SA.T('Экономия'), SA.T('Мельче картинка, выше скорость, меньше нагрев'), '❄') +
        card('gfx', 'min', g === 'min', SA.T('Минимум'), SA.T('Для слабых телефонов: меньше разрешение, без света и погоды'), '▽') + '</div>' +
        sec(SA.T('Частота кадров')) +
        pick('fps', fpsOf(s), [[30, '30'], [45, '45'], [60, '60'], [90, '90'], [120, '120']], SA.T('Кадров в секунду')) +
        '<div class="mhint">' + SA.T('Выше частота — плавнее, но сильнее греется и тратит батарею. Больше, чем умеет экран, не будет.') + '</div>' +
        sw('optFpsShow', !!s.showFps, SA.T('Показывать FPS')) +
        sec(SA.T('Эффекты')) +
        sw('optLight', s.light !== false, SA.T('Свет и свечение'), false, SA.T('Огни, факелы, сияние предметов и порталов')) +
        sw('optWeather', s.weather !== false, SA.T('Погода и частицы'), false, SA.T('Дождь, снег, лепестки, светлячки')) +
        sw('optShake', s.shake !== false, SA.T('Тряска экрана')) +
        (SA.Mobile.isTouch() && !SA.Mobile.standalone() ? sw('optFull', s.fullscreen !== false, SA.T('Во весь экран и в горизонтали')) : '');
    } else if (tab === 'ctrl') {
      const manual = s.aimMode === 'manual';
      body = sec(SA.T('Способ прицеливания')) + '<div class="mpresets two">' +
        card('aim', 'auto', !manual, SA.T('Автоприцел'), SA.T('Удар сам находит ближайшего врага'), '◎') +
        card('aim', 'manual', manual, SA.T('Ручной прицел'), touch ? SA.T('Тяните кнопку атаки в сторону удара') : SA.T('Бьёт туда, куда смотрит мышь'), '➶') + '</div>' +
        sec(SA.T('Бой')) +
        sw('optAuto', s.autoAttack, SA.T('Автоатака'), manual, SA.T('Автоатака бьёт ближайшего врага сама и работает при автоприцеле.')) +
        sw('optCaps', SA.Guide.caps(pr), SA.T('Подписи под кнопками боя')) +
        sec(SA.T('Кнопки и джойстик')) +
        '<div class="mrow"><span class="ml">' + SA.T('Расположение и размер каждой кнопки') + '</span><button class="btn sm" id="layoutBtn">' + SA.T('Настроить') + '</button></div>' +
        (touch ? '' : SA.T('<div class="help">WASD — движение · ЛКМ/J — атака (удержание — заряд), рядом с NPC и предметами — действие · Пробел — скачок · Q — навык · R — ульта · X — сменить оружие · F — зелье · E — действие<br>H — герои · P — питомцы · L — задания · K — стихии · M — карта</div>'));
    } else if (tab === 'ui') {
      body = sec(SA.T('Размеры')) +
        pick('fs', s.textScale || 1.15, [[0.9, 'S'], [1, 'M'], [1.15, 'L'], [1.3, 'XL']], SA.T('Размер текста')) +
        pick('bs', s.btnScale || 1, [[0.85, 'S'], [1, 'M'], [1.15, 'L'], [1.3, 'XL']], SA.T('Размер кнопок боя')) +
        '<div class="mhint">' + SA.T('Кнопки растут от правого нижнего угла. Каждую можно передвинуть: «Управление» → «Кнопки и джойстик».') + '</div>' +
        '<div class="mrow"><span class="ml">' + SA.T('Свои места и размер каждой кнопки и джойстика') + '</span><button class="btn sm go" id="layoutBtn2">' + SA.T('Настроить кнопки') + '</button></div>' +
        sec(SA.T('Бой на экране')) +
        sw('optDmg', s.showDamage !== false, SA.T('Числа урона'));
    } else if (tab === 'sound') {
      body = sec(SA.T('Громкость')) +
        '<label class="mrow rng"><span class="ml">' + SA.T('Звуки') + '</span><input type="range" min="0" max="1" step="0.05" value="' + s.sound + '" id="vol"><b id="volP">' + Math.round(s.sound * 100) + '%</b></label>' +
        '<label class="mrow rng"><span class="ml">' + SA.T('Музыка') + '</span><input type="range" min="0" max="1" step="0.05" value="' + s.music + '" id="mus"><b id="musP">' + Math.round(s.music * 100) + '%</b></label>';
    } else if (tab === 'lang') {
      body = sec(SA.T('Язык игры')) + '<div class="menu" style="flex-direction:row;justify-content:center;flex-wrap:wrap">' + this.langButtons() + '</div>';
    } else {
      body = (this.settingsData ? this.settingsData(pr) : '') +
        (rel ? '' : SA.T('<details class="dev"><summary>Режим тестирования</summary><label><input type="checkbox" id="optMoney"') + (s.devMoney ? ' checked' : '') + SA.T('> Бесконечные деньги</label><label><input type="checkbox" id="optUnlock"') + (s.devUnlock ? ' checked' : '') + SA.T('> Все уровни открыты</label></details>'));
    }
    this.setPanel('settings', '<div class="mset">' +
      '<div class="mset-top"><button class="mback" id="backBtn" title="' + SA.T('Назад') + '">←</button><h2>' + SA.T('НАСТРОЙКИ') + '</h2><span class="mset-info">' + SA.T('Время: ') + new Date().toTimeString().slice(0, 5) + '</span></div>' +
      '<div class="mset-main"><nav class="mset-nav">' + tabs.map(([k, n]) => '<button class="' + (k === tab ? 'on' : '') + '" data-stab="' + k + '">' + n + '</button>').join('') + '</nav>' +
      '<div class="mset-body">' + body + '</div></div>' +
      '<div class="mset-foot"><span class="ml">' + SA.T('Язык') + '</span><button class="btn sm alt" id="langBtn">' + SA.LANGS[this.langPending || SA.lang] + '</button>' +
      '<button class="btn sm" id="licBtn">' + SA.T('Лицензии') + '</button><button class="btn sm danger" id="resetBtn">' + SA.T('Сбросить прогресс') + '</button></div></div>', true);
    const box = this.el.panelBox, on = (sel, ev, fn) => { const el = box.querySelector(sel); if (el) el[ev] = fn; };
    const save = () => { this.game.save(); this.panelSettings(); };
    box.querySelectorAll('[data-stab]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.setTab = b.dataset.stab; this.panelSettings(); });
    on('#langBtn', 'onclick', () => { SA.Audio.play('click'); this.setTab = 'lang'; this.panelSettings(); });
    on('#vol', 'oninput', (e) => { s.sound = +e.target.value; SA.Audio.setVolume(s.sound); box.querySelector('#volP').textContent = Math.round(s.sound * 100) + '%'; this.game.save(); });
    on('#mus', 'oninput', (e) => { s.music = +e.target.value; SA.Audio.setMusicVolume(s.music); box.querySelector('#musP').textContent = Math.round(s.music * 100) + '%'; this.game.save(); });
    box.querySelectorAll('[data-gfx]').forEach((b) => b.onclick = () => {
      SA.Audio.play('click'); s.gfx = b.dataset.gfx;
      // «Минимум» сразу выключает свет и погоду и ставит 30 кадров/с; «Высокое» включает эффекты обратно
      if (s.gfx === 'min') { s.light = false; s.weather = false; if (fpsOf(s) > 30) { s.fps = 30; s.saver = true; } } else if (s.gfx === 'high') { s.light = true; s.weather = true; }
      this.applyGfx(); save();
    });
    box.querySelectorAll('[data-fps]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); s.fps = +b.dataset.fps; s.saver = s.fps <= 30; this.applyGfx(); save(); });
    on('#optFpsShow', 'onclick', () => { SA.Audio.play('click'); s.showFps = !s.showFps; this.applyGfx(); save(); });
    on('#optLight', 'onclick', () => { SA.Audio.play('click'); s.light = s.light === false; this.applyGfx(); save(); });
    on('#optWeather', 'onclick', () => { SA.Audio.play('click'); s.weather = s.weather === false; this.applyGfx(); save(); });
    on('#optShake', 'onclick', () => { SA.Audio.play('click'); s.shake = s.shake === false; this.applyGfx(); save(); });
    box.querySelectorAll('[data-aim]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); s.aimMode = b.dataset.aim; save(); });
    on('#optAuto', 'onclick', () => { SA.Audio.play('click'); s.autoAttack = !s.autoAttack; save(); });
    on('#optCaps', 'onclick', () => { SA.Audio.play('click'); s.caps = !SA.Guide.caps(pr); document.body.classList.toggle('caps', s.caps); save(); });
    on('#optDmg', 'onclick', () => { SA.Audio.play('click'); s.showDamage = s.showDamage === false; save(); });
    box.querySelectorAll('[data-fs]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); s.textScale = +b.dataset.fs; document.documentElement.style.setProperty('--fs', s.textScale); save(); });
    box.querySelectorAll('[data-bs]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); s.btnScale = +b.dataset.bs; document.documentElement.style.setProperty('--bs', s.btnScale); SA.Layout.apply(); save(); });
    const editLayout = () => {
      // правка поверх игры: окно закрыто, мир на паузе, ввод выключен
      this.closePanel(true);
      if (this.world) this.world.paused = true;
      SA.Input.setEnabled(false);
      this.modalLock = true;
      this.el.hud.classList.remove('hidden');
      SA.Layout.edit(() => { this.modalLock = false; this.game.save(); this.panelSettings(); });
    };
    on('#layoutBtn', 'onclick', editLayout); on('#layoutBtn2', 'onclick', editLayout);
    on('#optFull', 'onclick', () => { s.fullscreen = s.fullscreen === false; SA.Mobile.setWanted(s.fullscreen); if (s.fullscreen) SA.Mobile.enter(); save(); });
    on('#optMoney', 'onchange', (e) => this.setDevMoney(e.target.checked));
    on('#optUnlock', 'onchange', (e) => { s.devUnlock = e.target.checked; this.game.save(); });
    if (tab === 'lang') this.bindLang();
    if (tab === 'data' && this.bindSettingsData) this.bindSettingsData(box, pr);
    box.querySelector('#backBtn').onclick = () => { SA.Audio.play('click'); this.panelPause(); };
    on('#licBtn', 'onclick', () => { SA.Audio.play('click'); this.panelLicenses(); });
    on('#resetBtn', 'onclick', () => this.ask(SA.T('Удалить сохранение и начать заново?'), SA.T('Сбросить прогресс'), () => {
      this.game.profile = SA.Profile.reset(SA.Storage);
      this.closePanel(true); this.game.startHub();
    }, () => this.panelSettings()));
  };
  // Качество графики (Настройки → Основное): «Авто» — подстраивается само, «Высокое» — полное разрешение,
  // «Экономия» — на ступень мельче сразу. Работает через renderer (maxPx, qStep, autoQuality — его смотрит main.js).
  // «Минимум» — для слабых телефонов: холст не больше 1 Мп, на две ступени мельче. Свет, погода, тряска и частицы — свои
  // переключатели (renderer.lightOn / weatherOn / shakeOn / fxLow). Слабое устройство (≤ 2 ГБ памяти или ≤ 4 ядер) на «Авто»
  // сразу начинает на ступень мельче.
  P.fps = function () { return fpsOf(this.game.profile.settings); };   // частота кадров для main.js
  P.applyGfx = function () {
    const r = this.renderer, s = this.game.profile.settings, g = s.gfx || 'auto';
    if (!r) return;
    const weak = WEAK;
    r.maxPx = g === 'high' ? 0 : g === 'min' ? 1e6 : 2e6; r.qStep = g === 'low' || (g === 'auto' && weak) ? 1 : g === 'min' ? 2 : 0; r.autoQuality = g === 'auto';
    r.lightOn = s.light !== false; r.weatherOn = s.weather !== false; r.shakeOn = s.shake !== false; r.fxLow = g === 'min' || g === 'low' || fpsOf(s) <= 30;
    SA.Tiles.setLight(r.lightOn);
    document.body.classList.toggle('showfps', !!s.showFps);
    r.resize();
  };
  // Лицензии сторонних шрифтов и библиотек. Тексты — из бандла (assets/fonts/OFL-*.txt, assets/licenses/*.txt),
  // на английском, как в оригинале: перевод лицензии юридической силы не имеет.
  P.panelLicenses = function (open) {
    const L = this.D.licenses || {};
    const rows = [
      ['Montserrat', SA.T('шрифт текста'), 'SIL Open Font License 1.1 · © 2011 The Montserrat Project Authors', 'OFL-Montserrat'],
      ['Pixelify Sans', SA.T('пиксельный шрифт'), 'SIL Open Font License 1.1 · © 2021 The Pixelify Sans Project Authors', 'OFL-PixelifySans'],
      ['Press Start 2P', SA.T('шрифт заголовков и чисел'), 'SIL Open Font License 1.1 · © 2012 The Press Start 2P Project Authors', 'OFL-PressStart2P'],
      ['Capacitor', SA.T('оболочка приложения для Android'), 'MIT License · © 2017-present Drifty Co.', 'MIT-Capacitor'],
      ['Capacitor Native Purchases', SA.T('покупки в Google Play'), 'Mozilla Public License 2.0 · github.com/Cap-go/capacitor-native-purchases', 'MPL-2.0'],
      ['Capacitor Social Login', SA.T('вход через Google'), 'Mozilla Public License 2.0 · github.com/Cap-go/capacitor-social-login', 'MPL-2.0'],
      ['AndroidX, Kotlin, Apache Cordova', SA.T('системные библиотеки Android'), 'Apache License 2.0', 'Apache-2.0'],
      [SA.T('Все сторонние компоненты'), SA.T('полный список'), '', 'THIRD-PARTY'],
    ].filter((r) => L[r[3]]);
    const list = rows.map(([name, use, lic, key]) => '<div class="irow"><div class="ii"><div class="in">' + esc(name) + ' <span class="small">· ' + use + '</span></div>' + (lic ? '<div class="is">' + esc(lic) + '</div>' : '') + '</div>' +
      '<button class="btn sm' + (open === key ? ' go' : '') + '" data-lic="' + key + '">' + SA.T('Текст') + '</button></div>').join('');
    this.setPanel('licenses', head(SA.T('Лицензии')) +
      '<div class="psub">' + SA.T('В игре используются свободные шрифты и библиотеки — спасибо их авторам. Тексты лицензий приведены на английском, как в оригинале.') + '</div>' +
      '<div class="list">' + list + '</div>' + (open && L[open] ? '<pre class="lictext" id="licText">' + esc(L[open]) + '</pre>' : '') +
      '<div class="pf-foot"><button class="btn big" id="backBtn">' + SA.T('Назад') + '</button></div>', true);
    const box = this.el.panelBox;
    box.querySelectorAll('[data-lic]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.panelLicenses(open === b.dataset.lic ? null : b.dataset.lic); });
    box.querySelector('#backBtn').onclick = () => { this.setTab = 'data'; this.panelSettings(); };
    // открытый текст — к верху окна: дальше он листается вместе с окном, кнопка «Назад» остаётся на виду
    const t = box.querySelector('#licText'), sc = box.querySelector('.pf-body');
    if (t && sc) sc.scrollTop += t.getBoundingClientRect().top - sc.getBoundingClientRect().top - 8;
  };

  // Вкладка «Данные» в настройках: облачное сохранение (SA.Cloud) и анонимная статистика (SA.Telemetry).
  P.settingsData = function () {
    const C = SA.Cloud, st = C.status(), TM = SA.Telemetry, au = SA.Auth.status();
    const when = (t) => (t ? new Date(t).toLocaleString(SA.lang === 'en' ? 'en-GB' : 'ru-RU', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' }) : '');
    let cloud;
    if (!st.enabled) cloud = '<div class="datarow"><b>' + SA.T('Облачное сохранение') + '</b><div class="small">' + SA.T('Появится, когда к игре будет подключён сервер. Сейчас прогресс хранится только на этом устройстве.') + '</div></div>';
    else {
      const code = C.recoveryCode();
      cloud = '<div class="datarow"><b>' + SA.T('Облачное сохранение') + '</b> · <span id="cloudStat">' + st.text + (st.lastSyncAt ? ' · ' + when(st.lastSyncAt) : '') + '</span>' +
        '<div class="btnrow"><button class="btn sm" id="cloudPush">' + SA.T('Сохранить сейчас') + '</button><button class="btn sm" id="cloudPull">' + SA.T('Загрузить из облака') + '</button></div></div>' +
        '<div class="datarow"><b>' + SA.T('Код восстановления') + '</b><div class="small">' + SA.T('Запишите его: с ним прогресс можно перенести на другой телефон или вернуть после переустановки. Код — единственный ключ к сохранению, никому его не показывайте.') + '</div>' +
        (code ? '<div class="btnrow"><code id="cloudCode">' + code + '</code><button class="btn sm" id="cloudCopy">' + SA.T('Копировать') + '</button></div>' : '<div class="small">' + SA.T('Код появится после первого сохранения в облаке.') + '</div>') + '</div>' +
        '<div class="datarow"><b>' + SA.T('Общий zCoin') + '</b><div class="small">' + SA.T('zCoin общие для всех приложений игры, где введён этот код: купили в одном — пополнились и в других.') + '</div></div>' +
        (this.D.sys.net && this.D.sys.net.topup ? '<div class="datarow"><b>' + SA.T('UID игрока') + '</b><div class="small">' + SA.T('UID и одноразовый код связывают игру с сайтом игры. Код действует 10 минут, никому его не сообщайте.') + '</div>' +
          '<div class="btnrow"><code id="linkOut">' + esc(this.linkUid || '—') + '</code><button class="btn sm" id="linkCode">' + SA.T('Получить код') + '</button></div></div>' : '') +
        '<div class="datarow"><b>' + SA.T('Перенести прогресс сюда') + '</b><div class="btnrow"><input type="text" id="cloudIn" maxlength="34" placeholder="XXXXX-XXXXX-…" autocomplete="off" spellcheck="false"><button class="btn sm" id="cloudRestore">' + SA.T('Восстановить') + '</button></div></div>';
    }
    const tm = TM.available() ? '<label class="opt"><input type="checkbox" id="optTm"' + (TM.enabled() ? ' checked' : '') + '> ' + SA.T('Отправлять анонимную статистику и отчёты о сбоях') + '</label>' +
      '<div class="small">' + SA.T('Без имени и личных данных: какие уровни проходят, где погибают и какие ошибки случаются. Помогает чинить игру.') + '</div>' : '';
    // аккаунт: Google или гость
    const acc = !au.available ? '' : au.google
      ? '<div class="datarow"><b>' + SA.T('Аккаунт Google') + '</b> · ' + esc(au.email || au.name) + '<div class="small">' + SA.T('Прогресс и zCoin сохраняются в аккаунте: войдите с ним на другом устройстве — всё подтянется.') + '</div>' +
        '<div class="btnrow"><button class="btn sm" id="gOut">' + SA.T('Выйти') + '</button></div></div>'
      : '<div class="datarow"><b>' + SA.T('Вы играете как гость') + '</b><div class="small">' + SA.T('Войдите через Google, чтобы прогресс и zCoin не потерялись при смене телефона. Прогресс гостя перейдёт в аккаунт.') + '</div>' +
        '<div class="btnrow">' + (au.native ? '<button class="btn sm go" id="gIn">' + SA.T('Войти через Google') + '</button>' : '<div id="gBtn" class="gbtn"></div>') + '</div></div>';
    const del = st.enabled ? '<div class="datarow"><b>' + SA.T('Удаление аккаунта') + '</b><div class="small">' + SA.T('Сотрёт прогресс, zCoin и все данные игры на сервере и на этом устройстве. Вернуть их будет нельзя.') + '</div><div class="btnrow"><button class="btn sm danger" id="accDel">' + SA.T('Удалить аккаунт') + '</button></div></div>' : '';
    return acc + cloud + tm + del;
  };
  P.bindSettingsData = function (box) {
    const C = SA.Cloud, TM = SA.Telemetry, $b = (s) => box.querySelector(s);
    const after = (r) => { this.toast(r.text); if (r.ok && !r.applied && this.panelOpen === 'settings') this.panelSettings(); };
    if ($b('#gIn')) $b('#gIn').onclick = (e) => { e.target.disabled = true; SA.Auth.signInNative().then((r) => { e.target.disabled = false; after(r); }); };
    else if ($b('#gBtn')) SA.Auth.webButton($b('#gBtn'), after);
    if ($b('#gOut')) $b('#gOut').onclick = () => this.ask(SA.T('Выйти из аккаунта Google? Игра продолжится гостем, а прогресс и zCoin аккаунта останутся в облаке — войти снова можно в любой момент.'), SA.T('Выйти'), () => {
      SA.Auth.signOut().then((r) => { this.toast(r.ok ? SA.T('Вы вышли из аккаунта') : r.text); this.panelSettings(); });
    }, () => this.panelSettings());
    C.onChange((st) => { const el = document.getElementById('cloudStat'); if (el) el.textContent = st.text; });
    const busy = (b, on) => { if (b) b.disabled = on; };
    if ($b('#cloudPush')) $b('#cloudPush').onclick = (e) => {
      busy(e.target, true);
      C.push(true).then((ok) => { busy(e.target, false); this.toast(ok ? SA.T('Сохранено в облаке') : C.status().text); if (this.panelOpen === 'settings') this.panelSettings(); });
    };
    if ($b('#cloudPull')) $b('#cloudPull').onclick = (e) => {
      busy(e.target, true);
      C.pull().then((r) => {
        busy(e.target, false);
        if (!r) { this.toast(SA.T('В облаке нет сохранения новее этого')); return; }
        this.ask(SA.T('Загрузить сохранение из облака? Прогресс на этом устройстве заменится.'), SA.T('Загрузить'), () => C.apply(r), () => this.panelSettings());
      });
    };
    if ($b('#linkCode')) $b('#linkCode').onclick = (e) => {
      busy(e.target, true);
      // запись в облаке нужна до кода: у новичка первое сохранение отправляем сразу
      (C.creds() ? Promise.resolve() : C.push(true)).then(() => {
        const c = C.creds();
        return c ? C.request('/api/link/code', c) : { code: 0, j: {} };
      }).then((r) => {
        busy(e.target, false);
        if (r.code !== 200) { this.toast(r.code === 429 ? SA.T('Слишком много запросов. Подождите минуту.') : SA.T('Нет связи с сервером')); return; }
        this.linkUid = r.j.uid;
        const out = document.getElementById('linkOut');
        if (out) out.textContent = r.j.uid + ' · ' + SA.T('код ') + r.j.code;
      }, () => { busy(e.target, false); this.toast(SA.T('Нет связи с сервером')); });
    };
    if ($b('#cloudCopy')) $b('#cloudCopy').onclick = () => {
      const code = $b('#cloudCode').textContent;
      const done = () => this.toast(SA.T('Код скопирован'));
      if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(code).then(done, () => this.toast(code)); else this.toast(code);
    };
    if ($b('#cloudRestore')) $b('#cloudRestore').onclick = () => {
      const code = $b('#cloudIn').value.trim();
      if (!code) { this.toast(SA.T('Введите код восстановления')); return; }
      this.ask(SA.T('Перенести прогресс по коду? Сохранение на этом устройстве заменится.'), SA.T('Перенести'), () => {
        this.closePanel(true);
        C.restore(code).then((r) => { if (!r.ok) { this.toast(r.text); this.panelSettings(); } });   // при успехе игра перезапустится сама
      }, () => this.panelSettings());
    };
    if ($b('#accDel')) $b('#accDel').onclick = () => this.ask(SA.T('Удалить аккаунт, весь прогресс и купленные zCoin навсегда?'), SA.T('Удалить аккаунт'), () => {
      SA.Auth.remove().then((r) => {
        if (!r.ok) { this.toast(r.text); this.panelSettings(); return; }
        this.game.profile = SA.Profile.reset(SA.Storage);
        SA.Wallet.adopt();
        this.closePanel(true); this.game.startHub(); this.toast(SA.T('Аккаунт удалён'));
      });
    }, () => this.panelSettings());
    if ($b('#optTm')) $b('#optTm').onchange = (e) => TM.setEnabled(e.target.checked);
  };

  // Награда босса: выбрать одно из трёх; свойства оружия видны до выбора.
  P.showReward = function (ev) {
    const D = this.D;
    let cards = '';
    ev.options.forEach((o, i) => {
      let body;
      if (o.kind === 'skill') { const s = D.skills[o.id]; body = SA.UIIcons.html(o.id, 'rico') + '<div class="rn">' + s.name + '</div><div class="small">' + s.desc + '</div>'; }
      else {
        const def = PF().itemDef(o.id), kind = PF().itemKind(o.id), rc = def.rarity ? D.rarity[def.rarity].color : '#fff';
        let st = '';
        if (kind === 'weapon') {
          const A = PF().archOf({ id: o.id, arch: o.roll && o.roll.arch });
          st = D.classes[def.cls].name + ' · ' + D.elements[def.el].name + ' · ATK ' + def.atk + '<br><span class="arch">' + A.name + ': ' + A.desc + '</span>' + this.extrasText(o.roll);
        } else if (kind === 'armor') st = 'DEF ' + def.def;
        body = SA.UIIcons.html(o.id, 'rico') + '<div class="rn" style="color:' + rc + '">' + def.name + (o.n > 1 ? ' ×' + o.n : '') + '</div><div class="small">' + st + (o.coins ? '<br>+ ' + o.coins + ' ◉' : '') + '</div>';
      }
      cards += '<button class="rcard" data-r="' + i + '"><div class="rnote">' + o.note + '</div>' + body + '</button>';
    });
    this.modalLock = true;
    this.setPanel('reward', '<div class="ph" style="justify-content:center"><h2>– ' + (ev.first ? SA.T('первая победа') : SA.T('награда')) + SA.T(' –</h2></div><div class="psub" style="text-align:center;margin-bottom:10px">Выберите одну награду</div><div class="rgrid">') + cards + '</div>');
    this.el.panelBox.querySelectorAll('[data-r]').forEach((b) => b.onclick = () => {
      const o = ev.options[+b.dataset.r];
      this.game.claimReward(ev, o);
      SA.Audio.play('rare');
      this.toast(SA.T('Получено: ') + (o.kind === 'skill' ? D.skills[o.id].name : PF().itemDef(o.id).name) + (D.weapons[o.id] ? SA.T(' — лежит рядом, возьмите кнопкой атаки') : ''));
      this.modalLock = false;
      this.closePanel(true);
      if (this.world) this.world.refreshPlayerStats();
    });
  };

  // Благословение Бездны: одно из трёх после комнаты.
  P.showBlessing = function (ev) {
    const w = this.world;
    this.modalLock = true;
    const cards = ev.options.map((b, i) => '<button class="rcard" data-b="' + i + '"><div class="blessico">' + b.icon + '</div><div class="rn">' + b.name + '</div><div class="small">' + b.desc + (w.blessCount[b.id] ? SA.T(' · взято ') + w.blessCount[b.id] : '') + '</div></button>').join('');
    // в сюжете — подпись («Начало забега», «Дар статуи»), в Бездне — следующая глубина
    if (ev.sub) this.setPanel('blessing', '<div class="ph" style="justify-content:center"><h2>' + SA.T('– благословение –') + '</h2></div><div class="psub" style="text-align:center;margin-bottom:10px">' + ev.sub + SA.T(' · действует до конца забега') + '</div><div class="rgrid">' + cards + '</div>');
    else this.setPanel('blessing', SA.T('<div class="ph" style="justify-content:center"><h2>– благословение –</h2></div><div class="psub" style="text-align:center;margin-bottom:10px">Следующая глубина: ') + ev.depth + '</div><div class="rgrid">' + cards + '</div>');
    this.el.panelBox.querySelectorAll('[data-b]').forEach((btn) => btn.onclick = () => {
      SA.Modes.applyBlessing(w, ev.options[+btn.dataset.b]);
      w.awaitChoice = false;
      SA.Audio.play('rare');
      this.modalLock = false;
      this.closePanel(true);
    });
  };

  // Статуя богини в данже: пожертвовать монеты → одно из трёх благословений до конца забега (одна молитва на статую).
  P.panelStatue = function (st) {
    const pr = this.game.profile, w = this.world;
    if (!st || !w || !w.dungeon) return;
    if (st.used) { this.toast(SA.T('Статуя уже даровала благословение')); return; }
    this.setPanel('statue', '<div class="ph"><div><h2>' + SA.T('Статуя богини') + '</h2><div class="psub">' + SA.T('Монеты: ') + '<b class="gold">' + pr.coins + ' ◉</b></div></div><button class="x" data-close>✕</button></div>' +
      '<p class="askq">' + SA.T('Пожертвуйте монеты — богиня даст одно из трёх благословений до конца забега.') + '</p>' +
      '<div class="menu"><button class="btn big go" id="pray"' + (pr.coins < st.price ? ' disabled' : '') + '>' + SA.T('Пожертвовать ') + st.price + ' ◉</button><button class="btn big" data-close>' + SA.T('Уйти') + '</button></div>');
    const b = this.el.panelBox.querySelector('#pray');
    if (b) b.onclick = () => {
      if (pr.coins < st.price || st.used) return;
      this.closePanel(true);
      if (!w.dungeon.offerBlessing(SA.T('Дар статуи'))) { this.toast(SA.T('Все благословения уже взяты')); return; }
      pr.coins -= st.price; st.used = true;
      pr.stats.statues = (pr.stats.statues || 0) + 1;
      SA.Audio.play('unseal');
      w.emit('fx', { kind: 'sparkle', x: st.x, y: st.y - 40, color: '#ffe07a' });
    };
  };
  // События в данже: путник, гадалка, алхимик, игровой автомат.
  P.panelEvent = function (st, last) {
    const pr = this.game.profile, w = this.world;
    if (!st || !w) return;
    const btn = (id, text, off) => '<button class="btn big' + (off ? '' : ' go') + '" id="' + id + '"' + (off ? ' disabled' : '') + '>' + text + '</button>';
    let text = '', btns = '';
    if (st.event === 'traveler') {
      text = st.used ? SA.T('Путник поблагодарил вас и ушёл отдыхать.') : SA.T('Раненый путник просит зелье. Помогите — и он отблагодарит.');
      if (!st.used) btns = btn('evSmall', SA.T('Отдать малое зелье') + ' (' + (pr.stacks.potion_s || 0) + ')', !(pr.stacks.potion_s > 0)) + btn('evBig', SA.T('Отдать большое зелье') + ' (' + (pr.stacks.potion_l || 0) + ')', !(pr.stacks.potion_l > 0));
    } else if (st.event === 'fortune') {
      text = st.used ? SA.T('Гадалка смотрит в шар и молчит.') : SA.T('«Позолоти ручку — узнаешь судьбу». Может быть благословение, золото, удача… или дурной знак.');
      if (!st.used) btns = btn('evGo', SA.T('Погадать за ') + st.price + ' ◉', pr.coins < st.price);
    } else if (st.event === 'alchemist') {
      text = SA.T('«Глоток эликсира силы — цена: пятая часть здоровья». Ещё алхимик продаёт большие зелья.');
      btns = (st.used ? '' : btn('evGo', SA.T('Выпить эликсир (−20% здоровья)'), w.player.hp <= w.player.maxHp * 0.25)) + btn('evBuy', SA.T('Большое зелье за ') + (this.D.consumables.potion_l.price * 2) + ' ◉', pr.coins < this.D.consumables.potion_l.price * 2);
    } else if (st.event === 'slots') {
      const price = Math.round(st.price * Math.pow(1.3, st.spins) / 5) * 5;
      text = (last && last.reels ? '<span style="font-size:32px;letter-spacing:10px">' + last.reels.join(' ') + '</span><br>' : '') + SA.T('Три барабана: монеты, сферы, предметы забега, а если повезёт — джекпот. Каждая попытка дороже.');
      btns = btn('evGo', SA.T('Крутить за ') + price + ' ◉', pr.coins < price);
    }
    this.setPanel('event', '<div class="ph"><div><h2>' + st.name + '</h2><div class="psub">' + SA.T('Монеты: ') + '<b class="gold">' + pr.coins + ' ◉</b>' + (last && last.text ? ' · <b>' + last.text + '</b>' : '') + '</div></div><button class="x" data-close>✕</button></div>' +
      '<p class="askq">' + text + '</p><div class="menu">' + btns + '<button class="btn big" data-close>' + SA.T('Уйти') + '</button></div>');
    const act = (a) => {
      const r = SA.Stations.eventAct(w, st, a);
      SA.Audio.play(r.reels && r.text !== SA.T('Пусто') ? 'rare' : r.bless ? 'unseal' : 'coin');
      if (r.bless) { this.closePanel(true); this.toast(r.text); if (!w.dungeon.offerBlessing(r.bless)) this.toast(SA.T('Все благословения уже взяты')); return; }
      if (st.event === 'slots') { this.panelEvent(st, r); return; }
      this.toast(r.text); this.closePanel(true);
    };
    const on = (id, a) => { const b = this.el.panelBox.querySelector('#' + id); if (b) b.onclick = () => act(a); };
    on('evSmall', 'small'); on('evBig', 'big'); on('evGo', 'go'); on('evBuy', 'buy');
  };
  // Сад: шесть грядок; выбранная — посадить семя, полить, собрать урожай или открыть за монеты.
  P.panelGarden = function (sel) {
    const pr = this.game.profile, D = this.D, now = Date.now();
    sel = sel === undefined ? (this.gardenSel || 0) : sel; this.gardenSel = sel;
    const G = PF().gardenOf(pr), fmt = (ms) => { const m = Math.ceil(ms / 60000); return m >= 60 ? Math.floor(m / 60) + SA.T(' ч ') + (m % 60) + SA.T(' мин') : m + SA.T(' мин'); };
    const cells = G.plots.map((_, i) => {
      const s = PF().plotState(pr, i, now), name = s.seed ? D.seeds[s.seed].name : '';
      const st = s.locked ? '<i class="uic uic-lock"></i> ' + s.price + ' ◉' : s.empty ? SA.T('Пусто') : s.ripe ? '✨ ' + SA.T('Созрело!') : Math.round(s.k * 100) + '% · ' + fmt(s.left);
      return '<button class="plot' + (i === sel ? ' sel' : '') + '" data-plot="' + i + '"><div class="pn">' + SA.T('Грядка ') + (i + 1) + '</div><div class="ps">' + esc(name) + '</div><div class="pt">' + st + '</div></button>';
    }).join('');
    const s = PF().plotState(pr, sel, now);
    let body = '';
    if (s.locked) body = '<p class="askq">' + SA.T('Грядка закрыта. Откройте её — растите больше сразу.') + '</p><div class="menu"><button class="btn big go" id="gUnlock"' + (pr.coins < s.price || sel !== G.open ? ' disabled' : '') + '>' + SA.T('Открыть за ') + s.price + ' ◉</button></div>';
    else if (s.empty) {
      const own = Object.keys(D.seeds).filter((id) => PF().count(pr, id) > 0);
      body = own.length ? '<div class="list">' + own.map((id) => this.itemRow(id, '<span class="cnt">×' + PF().count(pr, id) + '</span><button class="btn sm go" data-seed="' + id + '">' + SA.T('Посадить') + '</button>')).join('') + '</div>'
        : '<p class="askq">' + SA.T('Нет семян. Семена падают в подземельях (сундуки комнат, стражи, тайники, испытания), простые продаёт лавочница.') + '</p>';
    } else if (s.ripe) body = '<p class="askq">' + esc(D.seeds[s.seed].name) + ' — ' + SA.T('урожай готов!') + '</p><div class="menu"><button class="btn big go" id="gHarvest">' + SA.T('Собрать урожай') + '</button></div>';
    else body = '<p class="askq">' + esc(D.seeds[s.seed].name) + ': ' + Math.round(s.k * 100) + '% · ' + SA.T('осталось ') + fmt(s.left) + '<br><span class="small">' + esc(D.seeds[s.seed].desc) + '</span></p>' +
      '<div class="menu"><button class="btn big" id="gWater"' + (s.watered ? ' disabled' : '') + '>' + (s.watered ? SA.T('Полито') : SA.T('Полить (растёт на треть быстрее)')) + '</button></div>';
    this.setPanel('garden', head(SA.T('Сад'), wallet(pr) + SA.T(' · растения растут, даже когда игра закрыта')) + '<div class="plots">' + cells + '</div>' + body);
    const box = this.el.panelBox, redo = () => { this.game.save(); this.panelGarden(sel); };
    box.querySelectorAll('[data-plot]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.panelGarden(+b.dataset.plot); });
    box.querySelectorAll('[data-seed]').forEach((b) => b.onclick = () => { const e = PF().plant(pr, sel, b.dataset.seed, Date.now()); if (e) { this.toast(e); return; } SA.Audio.play('pick'); this.toast(SA.T('Посажено')); redo(); });
    const on = (id, fn) => { const b = box.querySelector('#' + id); if (b) b.onclick = fn; };
    on('gUnlock', () => { const e = PF().unlockPlot(pr); if (e) { this.toast(e); return; } SA.Audio.play('buy'); redo(); });
    on('gWater', () => { const e = PF().water(pr, sel, Date.now()); if (e) { this.toast(e); return; } SA.Audio.play('orb'); this.toast(SA.T('Полито — растёт быстрее')); redo(); });
    on('gHarvest', () => {
      const r = PF().harvest(pr, sel, Date.now()); if (r.err) { this.toast(r.err); return; }
      SA.Audio.play('rare');
      this.toast(SA.T('Урожай: ') + r.out.map((o) => o.coins ? '+' + o.coins + ' ◉' : (PF().itemDef(o.id) || { name: o.id }).name + (o.n > 1 ? ' ×' + o.n : '')).join(', '));
      if (this.world) this.world.emit('fx', { kind: 'sparkle', x: this.world.player.x, y: this.world.player.y - 30, color: '#ffe07a' });
      redo();
    });
  };
  // Лагерь наёмников: нанять героя на весь забег (не больше пяти героев в отряде).
  P.panelCamp = function (st) {
    const pr = this.game.profile, w = this.world, D = this.D;
    if (!st || !w) return;
    const full = w.heroes.length >= 5;
    const rows = st.offers.map((id) => {
      const h = D.heroes[id], wd = D.weapons[h.startWeapon], hired = w.heroes.some((x) => x.id === id);
      return '<div class="irow"><img class="ico" src="' + D.sprites[h.sprite].frames.down.src + '"><div class="ii"><div class="in">' + esc(h.name) + ' · ' + SA.T('ур. ') + st.lvl + '</div><div class="is">' + esc(D.classes[wd.cls].name) + ' · ' + this.elChip(wd.el) + '</div></div>' +
        (hired ? '<span class="cnt">' + SA.T('в отряде') + '</span>' : '<button class="btn sm go" data-hire="' + id + '"' + (full || pr.coins < st.price ? ' disabled' : '') + '>' + st.price + ' ◉</button>') + '</div>';
    }).join('');
    this.setPanel('camp', head(SA.T('Лагерь наёмников'), wallet(pr) + SA.T(' · союзник идёт с вами до конца забега')) + (full ? '<div class="psub">' + SA.T('Отряд полон: не больше пяти героев') + '</div>' : '') + '<div class="list">' + rows + '</div>');
    this.el.panelBox.querySelectorAll('[data-hire]').forEach((b) => b.onclick = () => {
      if (pr.coins < st.price) return;
      if (!w.addMerc(b.dataset.hire, st.lvl)) { this.toast(SA.T('Отряд полон')); return; }
      pr.coins -= st.price; pr.stats.mercs = (pr.stats.mercs || 0) + 1;
      SA.Audio.play('buy'); this.toast(SA.T('В отряде: ') + D.heroes[b.dataset.hire].name);
      this.panelCamp(st);
    });
  };
  // Конюшня: маунты за монеты и zCoin; выбранный ждёт у входа на каждый уровень и во дворе конюшни.
  P.panelStable = function () {
    const D = this.D, pr = this.game.profile, M = D.sys.mounts, own = pr.mounts.owned, act = pr.mounts.active;
    let rows = '';
    for (const id of Object.keys(M)) {
      const m = M[id], have = own.includes(id), z = m.currency === 'zcoin';
      if (m.season && !have) continue;   // праздничные — в праздничной лавке
      const btn = have ? (act === id ? '<span class="cnt">' + SA.T('выбран') + '</span>' : '<button class="btn sm go" data-mpick="' + id + '">' + SA.T('Выбрать') + '</button>')
        : '<button class="btn sm' + (z ? ' zc' : '') + '" data-mbuy="' + id + '"' + ((z ? pr.zcoin : pr.coins) < m.price ? ' disabled' : '') + '>' + m.price + (z ? ' zC' : ' ◉') + '</button>';
      rows += '<div class="irow">' + mountIco(id) + '<div class="ii"><div class="in">' + esc(m.name) + ' <span class="small">' + (m.kind === 'mech' ? SA.T('механизм') : SA.T('зверь')) + '</span></div>' +
        '<div class="is">' + SA.T('Скорость ×') + (SA.lang === 'en' ? m.speed : String(m.speed).replace('.', ',')) + ' · ' + SA.T('прочность ') + m.hp + (m.hover ? ' · ' + SA.T('парит') : '') + '</div><div class="is">' + esc(m.desc) + '</div></div>' + btn + '</div>';
    }
    const none = act ? '<div class="menu"><button class="btn" id="mNone">' + SA.T('Ходить пешком') + '</button></div>' : '';
    this.setPanel('stable', head(SA.T('Конюшня'), wallet(pr)) + '<div class="psub">' + SA.T('Выбранный маунт ждёт у входа на каждый уровень. Сесть — кнопкой атаки рядом, спешиться — скачком. Удары принимает маунт: когда его прочность кончится, он убежит до конца уровня. В загонах данжа встречаются и чужие маунты.') + '</div><div class="list">' + rows + '</div>' + none, true);
    const box = this.el.panelBox, redo = () => { this.game.save(); this.respawnHubMount(); this.panelStable(); };
    box.querySelectorAll('[data-mbuy]').forEach((b) => b.onclick = () => {
      const e = PF().buyMount(pr, b.dataset.mbuy);
      if (e) { this.toast(e); SA.Audio.play('hurt'); return; }
      SA.Audio.play('buy'); this.toast(SA.T('Новый маунт: ') + M[b.dataset.mbuy].name); redo();
    });
    box.querySelectorAll('[data-mpick]').forEach((b) => b.onclick = () => { PF().setMount(pr, b.dataset.mpick); SA.Audio.play('pick'); redo(); });
    const nn = box.querySelector('#mNone'); if (nn) nn.onclick = () => { PF().setMount(pr, null); SA.Audio.play('click'); redo(); };
  };
  // Праздничная лавка: жетоны праздника (падают в данжах, пока он идёт) — на маунта, скин и припасы.
  const MONTHS = [SA.T('января'), SA.T('февраля'), SA.T('марта'), SA.T('апреля'), SA.T('мая'), SA.T('июня'), SA.T('июля'), SA.T('августа'), SA.T('сентября'), SA.T('октября'), SA.T('ноября'), SA.T('декабря')];
  P.panelFest = function () {
    const D = this.D, pr = this.game.profile, S = PF().festSync(pr);
    if (!S) { this.toast(SA.T('Праздник закончился')); return; }
    const sd = S.def, tok = pr.fest.tokens;
    let rows = '';
    D.sys.festShop.forEach((it, i) => {
      let name, icon, price, have = false, sub = '';
      if (it.kind === 'mount') { const m = D.sys.mounts[sd.mount]; name = m.name; icon = mountIco(sd.mount); price = m.price; have = pr.mounts.owned.includes(sd.mount); sub = m.desc; }
      else if (it.kind === 'skin') { const s = D.sys.skins[sd.skin], hero = D.heroes[pr.activeHero]; name = SA.T('Скин «') + s.name + '»'; icon = '<img class="ico" src="' + D.sprites[hero.sprite].frames.down.src + '" style="filter:' + s.filter + '">'; price = s.price; have = pr.skins.owned.includes(sd.skin); sub = SA.T('для всех героев · надевается у стилиста в городе'); }
      else { const def = PF().itemDef(it.id); name = def.name + (it.n > 1 ? ' ×' + it.n : ''); icon = SA.UIIcons.html(it.id); price = it.price; }
      const btn = have ? '<span class="cnt">' + SA.T('есть') + '</span>' : '<button class="btn sm go" data-fbuy="' + i + '"' + (tok < price ? ' disabled' : '') + '>' + price + ' ' + sd.icon + '</button>';
      rows += '<div class="irow">' + icon + '<div class="ii"><div class="in">' + esc(name) + '</div>' + (sub ? '<div class="is">' + esc(sub) + '</div>' : '') + '</div>' + btn + '</div>';
    });
    this.setPanel('fest', head(SA.T(sd.name), sd.icon + ' ' + SA.T(sd.tokenName) + ': <b>' + tok + '</b>' + SA.T(' · до ') + sd.to[1] + ' ' + MONTHS[sd.to[0] - 1]) +
      '<div class="psub">' + SA.T('Пока идёт праздник, жетоны выпадают из врагов, сундуков комнат и боссов. С началом следующего праздника оставшиеся жетоны сгорают.') + '</div><div class="list">' + rows + '</div>', true);
    this.el.panelBox.querySelectorAll('[data-fbuy]').forEach((b) => b.onclick = () => {
      const it = D.sys.festShop[+b.dataset.fbuy], e = PF().festBuy(pr, +b.dataset.fbuy);
      if (e) { this.toast(e); SA.Audio.play('hurt'); return; }
      SA.Audio.play('buy'); this.game.save();
      this.toast(it.kind === 'mount' ? SA.T('Новый маунт: ') + D.sys.mounts[sd.mount].name : it.kind === 'skin' ? SA.T('Скин куплен') : SA.T('Куплено'));
      if (it.kind === 'mount') this.respawnHubMount();
      this.panelFest();
    });
  };
  // Во дворе конюшни стоит выбранный маунт.
  P.respawnHubMount = function () {
    const w = this.world, pr = this.game.profile;
    if (!w || w.kind !== 'hub' || !w.nav.points.mountYard) return;
    const p = w.player;
    if (p.mount) w.dismount(p, false);
    w.mounts = [];
    if (pr.mounts.active) w.spawnMount(pr.mounts.active, w.nav.points.mountYard[0], w.nav.points.mountYard[1]);
  };
  // Автомат удачи в хабе: попытка за монеты, на экране — барабаны и выигрыш.
  P.panelLuck = function (last) {
    const pr = this.game.profile, price = SA.Stations.LUCK_PRICE;
    const won = last && !last.err ? last.out.map((o) => SA.UIIcons.html(o.id, 'mi') + ' ' + esc((PF().itemDef(o.id) || { name: o.id }).name) + (o.n > 1 ? ' ×' + o.n : '')).join(', ') : '';
    this.setPanel('luck', head(SA.T('Автомат удачи'), wallet(pr)) +
      '<p class="askq">' + (last && last.sym ? '<span style="font-size:34px;letter-spacing:10px">' + last.sym.join(' ') + '</span><br>' + (won ? SA.T('Выигрыш: ') + won : '') + '<br>' : '') +
      SA.T('Материалы, зелья, семена, корм, жетоны навыка, а если повезёт — оружие вплоть до высшего.') + '</p>' +
      '<div class="menu"><button class="btn big go" id="luckGo"' + (pr.coins < price ? ' disabled' : '') + '>' + SA.T('Крутить за ') + price + ' ◉</button><button class="btn big" data-close>' + SA.T('Уйти') + '</button></div>');
    this.el.panelBox.querySelector('#luckGo').onclick = () => {
      const r = SA.Stations.luckSpin(pr);
      if (r.err) { this.toast(r.err); return; }
      SA.Audio.play(r.tier === 'common' ? 'coin' : 'rare'); this.game.save();
      this.panelLuck(r);
    };
  };
  // Печать испытания: спросить и начать бой.
  P.askTrial = function (st) {
    const w = this.world;
    if (!st || !w || !w.dungeon) return;
    if (st.used) { this.toast(SA.T('Печать уже сломана')); return; }
    if (w.dungeon.active) { this.toast(SA.T('Сначала закончите бой')); return; }
    this.ask(SA.T('Сломать печать испытания? Двери закроются, придут три волны врагов, в последней — двое стражей. Награда — редкий сундук.'), SA.T('Сломать печать'), () => {
      this.closePanel(true);
      if (!w.dungeon.startTrial(st)) this.toast(SA.T('Испытание недоступно'));
    });
  };

  // Итог проигранного забега — уже в хабе: что пропало и кнопка нового забега с начала этажа.
  P.showDefeat = function (stats, L, mode, lostIds) {
    const D = this.D, lost = (lostIds || []).map((id) => (PF().itemDef(id) || { name: id }).name);
    const first = mode === 'story' && L && L.floor ? D.floors.find((f) => f.id === L.floor).levels[0].id : null;
    this.setPanel('defeat', SA.T('<div class="ph" style="justify-content:center"><h2>– поражение –</h2></div>') +
      '<div class="summary">' + summary(stats) + '<p>' + SA.T('Забег окончен: найденное в нём пропало (монеты, материалы, зелья') + (lost.length ? ', ' + lost.join(', ') : '') + SA.T('). Опыт героя сохранён.') + '</p></div>' +
      '<div class="menu">' + (first ? '<button class="btn big go" id="retry">' + SA.T('Новый забег: этаж ') + L.floor + '</button>' : '') + '<button class="btn big" data-close>' + SA.T('В хабе') + '</button></div>');
    const re = this.el.panelBox.querySelector('#retry');
    if (re) re.onclick = () => { this.closePanel(true); const err = this.game.startLevel(first); if (err) this.toast(err); };
  };
  // Итог успешного забега — уже в хабе: время, победы, добыча, разбитые предметы.
  P.showVictory = function (stats) {
    const items = Object.keys(stats.items || {}).map((id) => { const d = PF().itemDef(id); return d ? '<span class="chip">' + SA.UIIcons.html(id) + ' ' + esc(d.name) + (stats.items[id] > 1 ? ' ×' + stats.items[id] : '') + '</span>' : ''; }).join(' ');
    this.setPanel('victory', '<div class="ph" style="justify-content:center"><h2>' + SA.T('– победа –') + '</h2></div>' +
      '<div class="summary">' + summary(stats) + '<p>' + SA.T('Разбито предметов: ') + (stats.props || 0) + '</p>' + (items ? '<p>' + SA.T('Добыча забега: ') + items + '</p>' : '') + '<p>' + SA.T('Найденное теперь ваше: оружие и броня — на складе.') + '</p></div>' +
      '<div class="menu"><button class="btn big go" data-close>' + SA.T('В хабе') + '</button></div>');
  };
  P.onRunEnd = function (reason, stats, L, lost) {
    if (reason === 'dead') { const mode = this.world && this.world.mode; setTimeout(() => this.showDefeat(stats, L, mode, lost), 350); return; }
    if (reason === 'win' && stats && stats.kills) { setTimeout(() => this.showVictory(stats), 350); return; }
    setTimeout(() => this.toast(reason === 'win' ? SA.T('Выход с добычей. ') + '+' + stats.coins + ' ◉, +' + Math.round(stats.xp) + SA.T(' опыта') : SA.T('Вы покинули забег: найденное пропало.') + (lost && lost.length ? SA.T(' Оружие: ') + lost.length : '')), 300);
  };
  function summary(s) {
    return SA.T('<div class="sumgrid"><div>Время<b>') + fmtTime(s.time) + SA.T('</b></div><div>Убито<b>') + s.kills + SA.T('</b></div><div>Монеты<b>') + s.coins + SA.T('</b></div><div>Опыт<b>') + Math.round(s.xp) + '</b></div></div>';
  }
  // Слабое устройство: ≤ 2 ГБ памяти или ≤ 4 ядер (navigator.deviceMemory / hardwareConcurrency).
  const NAV = window.navigator || {}, WEAK = !!((NAV.deviceMemory && NAV.deviceMemory <= 2) || (NAV.hardwareConcurrency && NAV.hardwareConcurrency <= 4));
  // Частота кадров из настроек (старые сохранения — по «экономии батареи»); слабое устройство без своей настройки — 30.
  const fpsOf = (s) => s.fps || (s.saver || WEAK ? 30 : 60);
  const fmtTime = (t) => Math.floor(t / 60) + ':' + String(Math.floor(t % 60)).padStart(2, '0');
  const prevId = (D, lid) => { const i = D.levelOrder.indexOf(lid); return i > 0 ? D.levelOrder[i - 1] : ''; };

  // Переключатель языка: название каждого языка написано на нём самом.
  P.langButtons = function () {
    return Object.keys(SA.LANGS).map((l) => '<button class="tab' + (l === (this.langPending || SA.lang) ? ' on' : '') + '" data-lang="' + l + '">' + SA.LANGS[l] + '</button>').join('');
  };
  P.bindLang = function () {
    this.el.panelBox.querySelectorAll('[data-lang]').forEach((b) => b.onclick = () => this.pickLang(b.dataset.lang));
  };
  // Смена языка перезапускает игру. В забеге и в комнате кооператива это оборвало бы забег и связь с друзьями —
  // там выбор запоминается и применяется сам, когда игрок вернётся в хаб и выйдет из кооператива (P.frame).
  P.langBusy = function () {
    const w = this.world, c = this.game.coop;
    return !!((w && w.kind === 'dungeon') || (c && c.role));
  };
  // Смена языка перезапускает страницу: сначала сохранить. На заставке терять нечего.
  P.switchLang = function (l) {
    const go = () => SA.setLang(l, !!this.world);
    if (this.game.save() || !this.world) { go(); return; }
    this.panelSaveFail({ done: go, leave: go, leaveText: SA.T('Продолжить без сохранения') });
  };
  P.pickLang = function (l) {
    if (l === (this.langPending || SA.lang)) return;
    if (!this.langBusy()) { this.switchLang(l); return; }
    this.game.save();
    try { localStorage.setItem('skyarc2d_lang', l); } catch (e) { /* приватный режим */ }
    this.langPending = l === SA.lang ? null : l;
    SA.Audio.play('click');
    if (this.langPending) this.toast(SA.T('Язык сменится, когда вы вернётесь в хаб и выйдете из кооператива'));
    if (this.panelOpen === 'settings') this.panelSettings();
  };

  // Титульный экран
  P.showTitle = function (onStart) {
    const pr = this.game.profile;
    const has = pr.lastSaveAt > 0;
    this.el.hud.classList.add('hidden');
    this.modalLock = true;
    this.setPanel('title', SA.T('<div class="logo">Sky Arc<span>2D</span></div><div class="tagline">Хаб, кристалл, данжи, стражи и боссы</div>') +
      '<div class="menu"><button class="btn big go" id="play">' + (has ? SA.T('Продолжить') : SA.T('Начать игру')) + '</button>' +
      (has ? SA.T('<button class="btn big" id="newg">Новая игра</button>') : '') + '</div>' +
      '<div class="menu" style="flex-direction:row;justify-content:center">' + this.langButtons() + '</div>' +
      SA.T('<div class="help" style="text-align:center">WASD — движение · ЛКМ — атака и действие · Пробел — скачок · Q — навык · R — ульта · X — смена оружия<br>На телефоне: джойстик слева, кнопки справа</div>'));
    this.el.panelBox.querySelector('#play').onclick = () => { SA.Audio.ensure(); SA.Audio.setVolume(pr.settings.sound); SA.Audio.setMusicVolume(pr.settings.music); this.modalLock = false; this.closePanel(true); onStart(); };
    this.bindLang();
    const ng = this.el.panelBox.querySelector('#newg');
    if (ng) ng.onclick = () => this.ask(SA.T('Начать заново? Текущий прогресс будет удалён.'), SA.T('Новая игра'), () => { this.game.profile = SA.Profile.reset(SA.Storage); SA.Audio.ensure(); this.modalLock = false; this.closePanel(true); onStart(); }, () => this.showTitle(onStart));
  };

  return UI;
})();
