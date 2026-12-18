// Кооператив по сети: 2–4 игрока в одном забеге. Мир считает хозяин комнаты (обычный SA.World, в нём герои гостей),
// гости присылают ввод и рисуют снимки мира хозяина (12 раз в секунду) с плавным движением между ними;
// своего героя гость двигает сразу (предсказание) и мягко подтягивает к положению у хозяина.
// Транспорт: SA.Net или любой объект {send(to, d), lock(on), leave()} — в тестах хозяин и гости в одном процессе.
// Карту, станции, ящики и ловушки гость строит сам из того же seed — по сети идёт только то, что меняется.
SA.Coop = (function () {
  const U = SA.U;
  const SNAP_DT = 1 / 12, INPUT_DT = 1 / 20, MAX_SFX = 6;
  const r1 = (v) => Math.round(v * 10) / 10, r2 = (v) => Math.round(v * 100) / 100;
  // поля, которые нужны рисунку и интерфейсу; нули, «нет» и пустые строки не передаются
  const HN = ['x', 'y', 'face', 'hp', 'maxHp', 'armor', 'maxArmor', 'stamina', 'speed', 'reviveT', 'swing', 'swingA', 'swingDur', 'swingDir', 'shot', 'chargeT', 'castT', 'hurt', 'iframe', 'buffTime', 'guardTime', 'shieldHp', 'skillCd', 'ult', 'ultCd', 'potionCd', 'rush', 'swapT'];
  const HS = ['dir', 'castKind', 'skillId', 'ultId'];
  const HB = ['moving', 'down', 'carry'];
  const EN = ['x', 'y', 'face', 'hp', 'maxHp', 'deathT', 'spawnT', 'shieldTime', 'shieldHp', 'shieldMax', 'vulnTime', 'jumpT', 'jumpDur', 'windT', 'windD', 'strikeT', 'tauntT', 'hurt', 'atkA', 'atkSeq', 'sinceSig', 'busy', 'alpha'];
  const ES = ['dir', 'state', 'affix', 'el'];
  const EB = ['dead', 'moving', 'hidden', 'shattered', 'dashing', 'revealed'];
  const STAT = ['burn', 'poison', 'slow', 'shock', 'curse', 'stun', 'toxin', 'mark', 'wet'];
  // события хозяина, которые показываются и у гостей (сообщения — только если язык совпадает)
  const FWD = { fx: 1, dmg: 1, sfx: 1, banner: 1, shake: 1, bossStart: 1, msg: 1 };

  const putN = (o, src, keys) => { for (const k of keys) { const v = src[k]; if (typeof v === 'number' && v !== 0 && isFinite(v)) o[k] = r2(v); } };
  const putS = (o, src, keys) => { for (const k of keys) { const v = src[k]; if (typeof v === 'string' && v) o[k] = v; } };
  const putB = (o, src, keys) => { for (const k of keys) if (src[k]) o[k] = 1; };
  const getN = (dst, s, keys, skip) => { for (const k of keys) if (!skip || !skip[k]) dst[k] = s[k] || 0; };
  const getS = (dst, s, keys) => { for (const k of keys) dst[k] = s[k] !== undefined ? s[k] : null; };
  const getB = (dst, s, keys) => { for (const k of keys) dst[k] = !!s[k]; };
  // простые поля объекта (для арены, порталов и т. п.): числа, строки, флаги и вложенные простые объекты
  function plain(o, depth) {
    const out = {};
    for (const k in o) {
      const v = o[k];
      if (k[0] === '_' || typeof v === 'function' || v === null || v === undefined) continue;
      if (typeof v === 'number') { if (isFinite(v)) out[k] = r2(v); }
      else if (typeof v === 'string' || typeof v === 'boolean') out[k] = v;
      else if (!depth && typeof v === 'object' && !Array.isArray(v) && !(v instanceof Set) && !(v instanceof Map) && v.kind !== 'enemy' && v.kind !== 'player') out[k] = plain(v, 1);
    }
    return out;
  }

  function Coop(game, transport) {
    this.game = game; this.tr = transport;
    this.role = null; this.me = null; this.code = null;
    this.players = [];          // [{pid, name, host, hero, lvl}]
    this.loadouts = {};         // хозяин: pid → снаряжение гостя
    this.inputs = {};           // хозяин: pid → последний ввод
    this.inRun = false; this.seq = 0; this.lastHp = {};
    this.snapT = 0; this.evBuf = []; this.nid = 1; this.ids = new WeakMap(); this.sent = {};
    this.snapQ = []; this.inT = 0; this.cnt = { dodge: 0, skill: 0, ult: 0, potion: 0, interact: 0 };
    this.onChange = null;       // интерфейс перерисовывает окно комнаты
  }
  const P = Coop.prototype;
  const changed = (c) => { if (c.onChange) c.onChange(); };

  // ---------- комната ----------
  P.joined = function (code, pid, isHost, players) {
    this.code = code; this.me = pid; this.role = isHost ? 'host' : 'guest';
    this.setPlayers(players);
    if (!isHost) this.tr.send('host', this.loadout());
    changed(this);
  };
  P.setPlayers = function (list, left) {
    const old = {}; for (const p of this.players) old[p.pid] = p;
    this.players = (list || []).map((p) => Object.assign({}, old[p.pid] || {}, p));
    if (this.role === 'host') {
      for (const pid of Object.keys(this.loadouts)) if (!this.players.some((p) => String(p.pid) === pid)) delete this.loadouts[pid];
      if (left !== undefined) this.dropRemote(left);
      this.lobby();
    }
    changed(this);
  };
  // хозяин рассылает, кто каким героем идёт
  P.lobby = function () {
    for (const p of this.players) { const L = this.loadouts[p.pid]; if (L) { p.hero = L.hero; p.lvl = L.lvl; } }
    const me = this.players.find((p) => p.pid === this.me), pr = this.game.profile;
    if (me) { me.hero = pr.activeHero; me.lvl = SA.Profile.heroLevel(pr, pr.activeHero); }
    this.tr.send('all', { k: 'lobby', players: this.players.map((p) => ({ pid: p.pid, hero: p.hero, lvl: p.lvl })) });
  };
  // снаряжение гостя: герой, уровень, статы, оружие, навык, ульта, вид, маунт
  P.loadout = function () {
    const pr = this.game.profile, PF = SA.Profile, id = pr.activeHero, st = PF.heroStats(pr, id, false);
    const inst = PF.itemByUid(pr, pr.equip.weapon), arm = PF.itemByUid(pr, pr.equip.armor), helm = PF.itemByUid(pr, pr.equip.helmet);
    return {
      k: 'hello', hero: id, lvl: PF.heroLevel(pr, id),
      stats: { maxHp: st.maxHp, def: st.def, dmgMul: st.dmgMul, speed: st.speed, armor: st.armor }, tal: PF.talentFx(pr, id),
      weapon: inst ? { id: inst.id, plus: inst.plus || 0, arch: inst.arch, extras: inst.extras || [] } : null,
      skill: PF.activeSkillId(pr), ult: PF.ultOf(pr, id), skin: PF.heroSkinFilter(pr, id) || null, look: PF.heroSkinSprite(pr, id) || null,
      gear: { armor: arm ? arm.id : null, helmet: helm ? helm.id : null }, mount: pr.mounts && pr.mounts.active,
    };
  };
  P.idleTick = function (dt) {
    if ((this.helloT = (this.helloT || 0) - dt) > 0) return;
    this.helloT = 3;
    this.tr.send('host', this.loadout());
  };
  P.leave = function () {
    if (this.role === 'guest' && this.inRun) this.tr.send('host', { k: 'bye' });
    this.tr.leave();
    this.role = null; this.code = null; this.inRun = false; this.players = []; this.loadouts = {};
    changed(this);
  };
  // комната закрылась (хозяин вышел или пропала связь)
  P.closed = function (reason) {
    const g = this.game, wasRun = this.role === 'guest' && g.world && g.world.coopGuest;
    this.role = null; this.code = null; this.inRun = false; this.players = [];
    if (wasRun) { g.startHub(); if (g.ui && g.ui.toast) g.ui.toast(SA.T('Хозяин комнаты вышел — забег окончен')); }
    else if (g.ui && g.ui.toast) g.ui.toast(reason === 'host_left' ? SA.T('Хозяин закрыл комнату') : SA.T('Связь с комнатой потеряна'));
    changed(this);
  };

  // ---------- сообщения ----------
  P.onMessage = function (from, d) {
    if (!d || typeof d.k !== 'string') return;
    const g = this.game;
    if (this.role === 'host') {
      if (d.k === 'hello') { this.loadouts[from] = d; this.lobby(); changed(this); }
      else if (d.k === 'in') this.inputs[from] = d;
      else if (d.k === 'bye') this.dropRemote(from);
      return;
    }
    if (this.role !== 'guest') return;
    switch (d.k) {
      case 'lobby': for (const p of d.players || []) { const q = this.players.find((x) => x.pid === p.pid); if (q) { q.hero = p.hero; q.lvl = p.lvl; } } changed(this); break;
      case 'start':
        this.inRun = true; this.snapQ = []; this.seqSeen = undefined; this.hostLang = d.lang;   // новый хозяин считает снимки заново
        g.enterCoopGuest(d.L, d.o);
        if (g.ui && g.ui.closePanel) g.ui.closePanel(true);
        break;
      case 's': if (g.world && g.world.coopGuest) this.snapQ.push(d); break;
      case 'end': this.inRun = false; g.coopGuestEnd(d); changed(this); break;
    }
  };

  // ---------- хозяин ----------
  // Забег начинается у хозяина обычным путём (game.enterDungeon); затем в мир добавляются герои гостей.
  P.hostStart = function (spec) {
    if (this.role !== 'host') return SA.T('Вы не хозяин комнаты');
    this.inRun = true; this.lastHp = {};
    this.tr.lock(true);
    const err = this.game.startCoopRun(spec);
    if (err) { this.inRun = false; this.tr.lock(false); }
    return err;
  };
  P.onHostWorld = function (w, L, o) {
    this.seq++;
    this.snapT = 0; this.evBuf = []; this.sent = {}; this.ids = new WeakMap(); this.nid = 1;
    w.player.pid = this.me; w.player.netName = this.game.profile.netName;
    w.netInputs = this.inputs;
    const guests = this.players.filter((p) => p.pid !== this.me && this.loadouts[p.pid]);
    guests.forEach((p, i) => {
      const a = (i + 1) * U.TAU / (guests.length + 1), pt = w.nav.nearestFree(w.player.x + Math.cos(a) * 44, w.player.y + Math.sin(a) * 44, SA.World.PLAYER_R, 30) || [w.player.x, w.player.y];
      const h = this.addRemote(w, p.pid, this.loadouts[p.pid], pt[0], pt[1]);
      if (this.lastHp[p.pid] !== undefined) h.hp = Math.max(1, Math.round(h.maxHp * this.lastHp[p.pid]));
    });
    // пати из 3–4 героев: в комнатах на волну больше (как у пати с союзниками)
    if (w.dungeon && w.heroes.length >= 3 && !w.dungeon.extraWave) {
      w.dungeon.extraWave = true;
      for (const r of w.dungeon.all.concat(w.dungeon.trials || [])) if (!r.boss) r.waves++;
    }
    this.tr.send('all', { k: 'start', seq: this.seq, L, o: Object.assign({}, o, { coop: undefined }), lang: SA.lang });
  };
  P.addRemote = function (w, pid, L, x, y) {
    const D = w.D, hid = D.heroes[L.hero] ? L.hero : 'hunter', lvl = U.clamp(Math.round(+L.lvl || 1), 1, 35);
    const h = w.makeHero(hid, x, y, true, lvl);
    h.remote = pid; h.pid = pid;
    h.netName = (this.players.find((p) => p.pid === pid) || {}).name || h.hero.name;
    const st = L.stats || {};
    if (st.maxHp > 0) h.netStats = { maxHp: U.clamp(Math.round(st.maxHp), 1, 9999), def: U.clamp(+st.def || 0, 0, 500), dmgMul: U.clamp(+st.dmgMul || 1, 0.1, 20), speed: U.clamp(+st.speed || 150, 60, 400), armor: U.clamp(Math.round(+st.armor || 0), 0, 999) };
    if (L.tal && typeof L.tal === 'object') { h.netTal = {}; for (const k in L.tal) if (typeof L.tal[k] === 'number') h.netTal[k] = U.clamp(L.tal[k], 0, 2); }
    h.netUlt = D.skills[L.ult] && D.skills[L.ult].type === 'ult' ? L.ult : null;
    w.refreshHeroStats(h);
    h.hp = h.maxHp; h.armor = h.maxArmor;
    if (L.weapon && D.weapons[L.weapon.id]) {
      try { h.weapon = SA.Profile.weaponStats(w.profile, { id: L.weapon.id, plus: U.clamp(+L.weapon.plus || 0, 0, D.upgrade.max), arch: L.weapon.arch, extras: Array.isArray(L.weapon.extras) ? L.weapon.extras.slice(0, 4) : [] }); }
      catch (e) { /* чужое оружие не разобралось — остаётся стартовое героя */ }
    }
    h.skillId = D.skills[L.skill] && D.skills[L.skill].type === 'special' ? L.skill : h.hero.special;
    h.skin = typeof L.skin === 'string' ? L.skin.slice(0, 80) : null;
    // переодевание гостя: только спрайт скина этого героя из данных игры
    if (typeof L.look === 'string' && Object.values(D.sys.skins).some((s) => s.sprite === L.look && (!s.hero || s.hero === h.id))) h.sprite = L.look;
    h.gearVis = null;   // доспех и шлем на героях не рисуются (world.js → gearVisual)
    w.heroes.push(h);
    if (L.mount && D.sys.mounts[L.mount]) w.spawnMount(L.mount, x + 30, y + 8, { own: true, ownerPid: pid });
    return h;
  };
  P.dropRemote = function (pid) {
    delete this.inputs[pid];
    const w = this.game.world;
    if (!w || !w.heroes) return;
    const h = w.heroes.find((x) => x.remote === pid);
    if (!h) return;
    if (h.mount) w.dismount(h, false);
    w.heroes = w.heroes.filter((x) => x !== h);
    w.emit('msg', { text: (h.netName || h.hero.name) + SA.T(' покинул забег') });
  };
  const nidOf = (c, o) => { let n = c.ids.get(o); if (!n) { n = c.nid++; c.ids.set(o, n); } return n; };
  // события кадра — в очередь для гостей
  P.hostEvents = function (evs) {
    for (const ev of evs) {
      if (!FWD[ev.type]) continue;
      if (ev.type === 'bossStart') { this.evBuf.push({ type: 'bossStart', boss: nidOf(this, ev.boss) }); continue; }
      const o = plain(ev);
      // взмах оружия следует за героем, разлёт врага рисуется из его картинки: вместо ссылок — номера
      if (ev.src && ev.src.kind === 'player') o.srcH = ev.src.pid || ('n' + nidOf(this, ev.src));
      else if (ev.src && ev.src.kind === 'enemy') o.srcE = nidOf(this, ev.src);
      this.evBuf.push(o);
    }
  };
  P.hostTick = function (w, dt) {
    if (this.role !== 'host' || !this.inRun) return;
    this.hostEvents(w.events);
    for (const h of w.heroes) if (h.remote) this.lastHp[h.remote] = h.hp / h.maxHp;
    if ((this.snapT -= dt) > 0) return;
    this.snapT = Math.max(this.snapT + SNAP_DT, SNAP_DT * 0.5);   // в среднем ровно 12 в секунду при любой частоте кадров
    const s = this.snapshot(w);
    let sfx = 0;
    s.ev = this.evBuf.filter((e) => e.type !== 'sfx' || ++sfx <= MAX_SFX);
    this.evBuf = [];
    this.tr.send('all', s);
  };
  // Снимок мира: быстрые части — всегда, медленные (сундуки, порталы, ящики, двери, ловушки) — только при изменении.
  P.snapshot = function (w) {
    const s = { k: 's', seq: this.seq, tm: r2(w.time) };
    s.h = w.heroes.map((h) => this.heroSnap(h));
    s.e = w.enemies.map((e) => this.enemySnap(e));
    s.p = w.projectiles.map((p) => [nidOf(this, p), r1(p.x), r1(p.y), r1(p.vx), r1(p.vy), r1(p.r), p.kind || '', p.color || '', p.owner === 'player' ? 1 : 0, p.el || '', p.icon || '', p.ghost ? 1 : 0]);
    s.z = w.hazards.filter((z) => !(z.t > 0 && z.owner === 'enemy')).map((z) => ({ n: nidOf(this, z), s: plain(z.shape), c: z.color || '', t: r2(z.t || 0), t0: r2(z.t0 || 0), ac: r2(z.active || 0), ps: z.persist ? 1 : 0, ow: z.owner === 'player' ? 1 : 0, bm: z.beam || 0, wv: z.wave ? 1 : 0, vx: z.vortex ? 1 : 0, ag: r2(z.age || 0) }));
    s.l = w.loot.map((l) => [nidOf(this, l), l.kind, l.id || '', l.n, r1(l.x), r1(l.y), r1(l.x0), r1(l.y0), r1(l.tx), r1(l.ty), r2(l.t), r2(l.pop), l.weapon ? 1 : 0]);
    s.d = w.decoys.map((d) => [r1(d.x), r1(d.y), r2(d.t), d.sprite, d.dir]);
    s.tu = w.turrets.map((t) => [r1(t.x), r1(t.y), r2(t.t), t.el]);
    s.b = (w.bombs || []).map((b) => [r1(b.x), r1(b.y), r2(b.t)]);
    s.m = w.mounts.filter((m) => !m.rider).map((m) => [nidOf(this, m), m.id, r1(m.x), r1(m.y), m.face < 0 ? -1 : 1, Math.round(m.hp), m.maxHp, m.own ? 1 : 0]);
    const dg = w.dungeon;
    const slow = {
      c: w.chests.map((c) => [r1(c.x), r1(c.y), c.opened ? 1 : 0, r2(c.openT || 0), c.rare ? 1 : 0, c.secret ? 1 : 0, c.stash ? 1 : 0]),
      o: w.portals.map((o) => plain(o)),
      bk: w.breakables.reduce((a, b, i) => { if (b.dead) a.push(i); return a; }, []),
      bf: w.breakables.reduce((a, b, i) => { if (b.fuse > 0) a.push(i); return a; }, []),
      rm: dg ? dg.all.concat(dg.trials || []).map((r) => (r.active ? 1 : 0) | (r.cleared ? 2 : 0)) : [],
      fin: dg && dg.finished ? 1 : 0,
      tr: (w.traps || []).map((t) => t.state || ''),
      np: w.npcs.map((n) => (n.used ? 1 : 0)),
      rv: Object.keys(w.revealed || {}),
      wx: [w.weather || '', w.tide || ''],
      ar: w.arena ? { o: w.arena.objects.map((o) => plain(o)), b: w.arena.boss ? nidOf(this, w.arena.boss) : 0, wl: w.arena.water ? r2(w.arena.water.level) : -1 } : null,
    };
    for (const k in slow) { const j = JSON.stringify(slow[k]); if (this.sent[k] !== j) { this.sent[k] = j; s[k] = slow[k]; } }
    if (dg) s.ab = dg.active ? dg.all.concat(dg.trials || []).indexOf(dg.active) : -1;
    if (w.surfDirty && w.surfDirty.length) {   // поверхности (огонь, пепел, лужи, ток): только изменившиеся тайлы
      s.sf = [];
      for (const i of new Set(w.surfDirty)) s.sf.push(i, w.surf[i]);
      w.surfDirty.length = 0;
    }
    return s;
  };
  P.heroSnap = function (h) {
    const o = { pid: h.pid || ('n' + nidOf(this, h)), id: h.id };
    putN(o, h, HN); putS(o, h, HS); putB(o, h, HB);
    if (h.netName) o.nm = h.netName;
    if (h.skin) o.sk = h.skin;
    if (h.sprite && h.hero && h.sprite !== h.hero.sprite) o.sp = h.sprite;
    if (h.companion && !h.remote) o.ai = 1;
    if (h.atk) o.atk = { kind: h.atk.kind, t: r2(h.atk.t), dur: r2(h.atk.dur), a: r2(h.atk.a || 0), dir: h.atk.dir || 1, el: h.atk.el };
    if (h.dash) o.dash = { t: r2(h.dash.t), dur: r2(h.dash.dur), roll: h.dash.roll ? 1 : 0, leap: h.dash.leap ? 1 : 0, a: r2(h.dash.a || 0) };
    if (h.dash && h.dash.flick) Object.assign(o.dash, { fl: 1, x0: r2(h.dash.x0), y0: r2(h.dash.y0) });   // флик: откуда перенесло — для следа у гостя
    const st = {}; putN(st, h.status || {}, STAT); if (Object.keys(st).length) o.st = st;
    if (h.mount) o.mt = [h.mount.id, Math.round(h.mount.hp), h.mount.maxHp, h.mount.face < 0 ? -1 : 1];
    if (h.weapon) o.w = [h.weapon.id, h.weapon.el, h.weapon.plus || 0];
    if (h.gearVis) o.gv = [h.gearVis.armor || '', h.gearVis.helmet || ''];
    return o;
  };
  P.enemySnap = function (e) {
    const n = nidOf(this, e), o = { n };
    putN(o, e, EN); putS(o, e, ES); putB(o, e, EB);
    o.i = [e.type, e.sprite || '', r1(e.r), r1(e.h), e.name || '', e.tint || '', e.elite ? 1 : 0, e.isBoss ? 1 : 0, e.mini ? 1 : 0, e.decoyOf ? 1 : 0];   // вид, размер, имя
    const st = {}; putN(st, e.status || {}, STAT); if (Object.keys(st).length) o.st = st;
    return o;
  };
  // Конец забега у хозяина: гостям — итог (монеты, опыт, материалы); победа — всё, поражение — только опыт.
  P.hostEnd = function (reason, w) {
    if (this.role !== 'host' || !this.inRun) return;
    this.inRun = false;
    const items = {};
    for (const id in w.runStats.items) { const k = SA.Profile.itemKind(id); if (k !== 'weapon' && k !== 'armor') items[id] = w.runStats.items[id]; }
    this.tr.send('all', { k: 'end', reason, coins: w.runStats.coins, xp: Math.round(w.runStats.xp), kills: w.runStats.kills, items, time: Math.round(w.runStats.time) });
    this.tr.lock(false);
    changed(this);
  };
  // Ввод гостя для героя у хозяина: разовые нажатия — счётчиками (не теряются и не повторяются между кадрами).
  P.remoteInput = function (h) {
    const r = this.inputs[h.remote];
    if (!r) return { moveX: 0, moveY: 0 };
    const seen = h.netSeen || (h.netSeen = {}), out = { moveX: U.clamp(+r.mx || 0, -1, 1), moveY: U.clamp(+r.my || 0, -1, 1), attack: !!r.at, auto: r.au !== 0, aimDir: Array.isArray(r.ad) ? r.ad : null };
    for (const k of ['dodge', 'skill', 'ult', 'potion', 'interact']) { const n = +r[k] || 0; if (seen[k] === undefined) seen[k] = n; else if (n !== seen[k]) { seen[k] = n; out[k] = true; } }
    return out;
  };

  // ---------- гость ----------
  P.guestTick = function (w, dt, inp) {
    const evs = [];
    if (this.role !== 'guest') return evs;
    // ввод → хозяину (20 раз в секунду, нажатия — счётчиками)
    for (const k of ['dodge', 'skill', 'ult', 'potion']) if (inp[k]) this.cnt[k]++;
    if (inp.attackPress && this.nearMount(w)) this.cnt.interact++;
    if ((this.inT -= dt) <= 0) {
      this.inT = Math.max(this.inT + INPUT_DT, INPUT_DT * 0.5);
      const st = this.game.profile.settings;
      this.tr.send('host', Object.assign({ k: 'in', mx: r2(inp.moveX || 0), my: r2(inp.moveY || 0), at: inp.attack ? 1 : 0, au: st.autoAttack ? 1 : 0, ad: inp.aimDir ? [r2(inp.aimDir[0]), r2(inp.aimDir[1])] : null }, this.cnt));
    }
    while (this.snapQ.length) {
      const s = this.snapQ.shift();
      if (s.seq !== undefined && this.seqSeen !== undefined && s.seq < this.seqSeen) continue;
      this.seqSeen = s.seq;
      this.applySnap(w, s);
      for (const ev of s.ev || []) { const e = this.localEvent(w, ev); if (e) evs.push(e); }
    }
    this.smooth(w, dt, inp);
    this.guestRoom(w);
    for (const e of w.events) evs.push(e);   // свои мелочи (пыль от разбитых ящиков)
    w.events.length = 0;
    return evs;
  };
  P.nearMount = function (w) {
    const p = w.player;
    return !p.mount && w.mounts.some((m) => !m.rider && U.dist(m.x, m.y, p.x, p.y) < 46);
  };
  P.localEvent = function (w, ev) {
    if (ev.type === 'bossStart') { const b = w.enemies.find((e) => e.nid === ev.boss); return b ? { type: 'bossStart', boss: b } : null; }
    if (ev.type === 'msg' && this.hostLang !== SA.lang) return null;
    if (ev.srcH !== undefined) { ev.src = w.heroes.find((h) => h.pid === ev.srcH) || null; if (!ev.src) return null; }
    if (ev.srcE !== undefined) ev.src = w.enemies.find((e) => e.nid === ev.srcE) || undefined;
    if (ev.type === 'shake' && ev.power > 4) ev.power = 4;
    return ev;
  };
  // Снимок хозяина → объекты мира гостя (те же поля, что у настоящих; рисуются обычным рендером).
  P.applySnap = function (w, s) {
    const D = w.D;
    w.netTime = s.tm;
    if (!w.time || Math.abs(w.time - s.tm) > 0.5) w.time = s.tm;
    // герои
    const hs = new Map(w.heroes.map((h) => [h.pid, h]));
    w.heroes = s.h.map((d) => {
      let h = hs.get(d.pid);
      if (!h || h.id !== d.id) {
        h = w.makeHero(D.heroes[d.id] ? d.id : 'hunter', d.x, d.y, d.pid !== this.me);
        h.pid = d.pid; h.fresh = true;
      }
      this.applyHero(w, h, d);
      return h;
    });
    const me = w.heroes.find((h) => h.pid === this.me);
    if (me) w.player = me;
    // враги
    const es = new Map(w.enemies.map((e) => [e.nid, e]));
    w.enemies = s.e.map((d) => {
      let e = es.get(d.n);
      if (!e) {
        const i = d.i || [];
        const def = D.enemies[i[0]] || (D.bosses && D.bosses[i[0]]) || {};
        e = { kind: 'enemy', nid: d.n, type: i[0], def, sprite: i[1] || def.sprite, r: i[2] || def.r || 12, h: i[3] || def.h || 40, name: i[4] || def.name || '', tint: i[5] || null, elite: !!i[6], isBoss: !!i[7], mini: !!i[8], decoyOf: i[9] ? true : null, status: {}, walkT: Math.random() * 3, alpha: 1, x: d.x, y: d.y, fresh: true };
      }
      getN(e, d, EN, { x: 1, y: 1 }); getS(e, d, ES); getB(e, d, EB);
      if (!e.alpha) e.alpha = d.alpha || 1;
      e.tx = d.x || 0; e.ty = d.y || 0;
      if (e.fresh) { e.x = e.tx; e.y = e.ty; e.fresh = false; }
      e.status = Object.assign({}, d.st || {});
      return e;
    });
    // снаряды: свой след (_tr) сохраняется у того же снаряда
    const ps = new Map(w.projectiles.map((p) => [p.nid, p]));
    w.projectiles = s.p.map((a) => {
      let p = ps.get(a[0]);
      if (!p) p = { nid: a[0], born: w.time, hitSet: new Set() };
      Object.assign(p, { x: a[1], y: a[2], vx: a[3], vy: a[4], r: a[5], kind: a[6], color: a[7], owner: a[8] ? 'player' : 'enemy', el: a[9] || null, icon: a[10] || null, ghost: !!a[11] });
      return p;
    });
    const zs = new Map(w.hazards.map((z) => [z.nid, z]));
    w.hazards = s.z.map((d) => Object.assign(zs.get(d.n) || { nid: d.n }, { shape: d.s, color: d.c, t: d.t, t0: d.t0, active: d.ac, persist: !!d.ps, owner: d.ow ? 'player' : 'enemy', beam: d.bm || null, wave: !!d.wv, vortex: !!d.vx, age: d.ag }));
    const ls = new Map(w.loot.map((l) => [l.nid, l]));
    w.loot = s.l.map((a) => Object.assign(ls.get(a[0]) || { nid: a[0], age: 0 }, { kind: a[1], id: a[2] || null, n: a[3], x: a[4], y: a[5], x0: a[6], y0: a[7], tx: a[8], ty: a[9], t: a[10], pop: a[11], weapon: !!a[12] }));
    w.decoys = s.d.map((a) => ({ x: a[0], y: a[1], t: a[2], sprite: a[3], dir: a[4] }));
    w.turrets = s.tu.map((a) => ({ x: a[0], y: a[1], t: a[2], el: a[3] }));
    w.bombs = s.b.map((a) => ({ x: a[0], y: a[1], t: a[2] }));
    // свободные маунты (с всадником — у героя)
    const ms = new Map(w.mounts.filter((m) => !m.rider).map((m) => [m.nid, m]));
    const free = s.m.map((a) => {
      let m = ms.get(a[0]);
      if (!m) m = { kind: 'mount', nid: a[0], id: a[1], def: D.sys.mounts[a[1]], walkT: 0, moving: false, flash: 0, rider: null, x: a[2], y: a[3] };
      Object.assign(m, { tx: a[2], ty: a[3], face: a[4], hp: a[5], maxHp: a[6], own: !!a[7] });
      return m;
    }).filter((m) => m.def);
    w.mounts = free.concat(w.heroes.filter((h) => h.mount).map((h) => h.mount));
    // медленные части
    if (s.c) w.chests = s.c.map((a) => ({ kind: 'chest', x: a[0], y: a[1], opened: !!a[2], openT: a[3], rare: !!a[4], secret: !!a[5], stash: !!a[6], contents: [] }));
    if (s.o) w.portals = s.o.map((o) => Object.assign({ kind: 'portal' }, o));
    if (s.bk) {
      const dead = new Set(s.bk);
      w.breakables.forEach((b, i) => {
        if (dead.has(i) && !b.dead) { b.dead = true; w.bkGrid.delete(b.ty * w.nav.proc.tw + b.tx); w.dynDirty = true; w.emit('fx', { kind: 'dust', x: b.x, y: b.y }); }
      });
      if (w.dynDirty) { w.dynDirty = false; w.updateDyn(); }
    }
    if (s.bf) { const f = new Set(s.bf); w.breakables.forEach((b, i) => { b.fuse = f.has(i) ? 1 : 0; }); }
    const dg = w.dungeon;
    if (dg && s.rm) dg.all.concat(dg.trials || []).forEach((r, i) => { const v = s.rm[i] || 0; r.active = !!(v & 1); r.cleared = !!(v & 2); });
    if (dg && s.ab !== undefined) dg.active = s.ab >= 0 ? dg.all.concat(dg.trials || [])[s.ab] || null : null;
    if (dg && s.fin !== undefined) dg.finished = !!s.fin;
    if (s.tr) (w.traps || []).forEach((t, i) => { if (s.tr[i]) t.state = s.tr[i]; });
    if (s.np) w.npcs.forEach((n, i) => { n.used = !!s.np[i]; });
    if (s.sf && w.surf) for (let k = 0; k < s.sf.length; k += 2) w.surf[s.sf[k]] = s.sf[k + 1];
    if (s.rv) { if (!w.revealed) w.revealed = {}; for (const id of s.rv) if (!w.revealed[id]) { w.revealed[id] = true; const m = dg && dg.map && dg.map.find((r) => r.id === id); if (m) m.revealed = true; } }
    if (s.wx && s.wx[0] && s.wx[0] !== w.weather) SA.Modes.setWeather(w, s.wx[0], s.wx[1] || undefined);
    if (s.ar !== undefined) {
      if (!s.ar) w.arena = null;
      else w.arena = { objects: s.ar.o.map((o) => Object.assign({ kind: 'arena' }, o)), boss: w.enemies.find((e) => e.nid === s.ar.b) || null, room: dg ? dg.bossRoom : null, water: s.ar.wl >= 0 ? { level: s.ar.wl } : null };
    }
  };
  P.applyHero = function (w, h, d) {
    const D = w.D, mine = d.pid === this.me;
    getN(h, d, HN, { x: 1, y: 1 }); getS(h, d, HS); getB(h, d, HB);
    h.tx = d.x || 0; h.ty = d.y || 0;
    if (h.fresh) { h.x = h.tx; h.y = h.ty; h.fresh = false; }
    h.companion = !mine;
    h.netName = d.nm || null;
    h.skin = d.sk || null;
    h.sprite = d.sp && w.D.sprites[d.sp] ? d.sp : (h.hero ? h.hero.sprite : h.sprite);
    h.atk = d.atk ? Object.assign({}, d.atk) : null;
    h.dash = d.dash ? { t: d.dash.t, dur: d.dash.dur, roll: !!d.dash.roll, leap: !!d.dash.leap, a: d.dash.a, vx: 0, vy: 0 } : null;
    if (h.dash && d.dash.fl) Object.assign(h.dash, { flick: true, x0: d.dash.x0, y0: d.dash.y0 });
    h.status = Object.assign({}, d.st || {});
    if (d.w && (!h.weapon || h.weapon.id !== d.w[0]) && D.weapons[d.w[0]]) {
      const def = D.weapons[d.w[0]];
      h.weapon = { id: d.w[0], def, cls: D.classes[def.cls], clsId: def.cls, el: d.w[1] || def.el, atk: def.atk, plus: d.w[2] || 0, mode: 'series', props: {}, speedK: 1, critBonus: 0 };
    }
    h.gearVis = d.gv ? { armor: d.gv[0] || null, helmet: d.gv[1] || null } : null;
    if (d.mt && D.sys.mounts[d.mt[0]]) {
      if (!h.mount || h.mount.id !== d.mt[0]) h.mount = { kind: 'mount', id: d.mt[0], def: D.sys.mounts[d.mt[0]], walkT: 0, moving: false, flash: 0, rider: h };
      Object.assign(h.mount, { hp: d.mt[1], maxHp: d.mt[2], face: d.mt[3], x: h.x, y: h.y });
    } else h.mount = null;
  };
  // Между снимками: плавное движение к положению у хозяина, свой герой — сразу по вводу.
  P.smooth = function (w, dt, inp) {
    const k = 1 - Math.exp(-14 * dt), me = w.player;
    w.time += dt;
    let mx = inp.moveX || 0, my = inp.moveY || 0;
    const ml = Math.hypot(mx, my);
    if (ml > 1) { mx /= ml; my /= ml; }
    for (const h of w.heroes) {
      const ox = h.x, oy = h.y;
      if (h === me && !h.down && !h.dash) {
        if (ml > 0.12) {
          const sp = (h.speed || 160) * (h.mount ? h.mount.def.speed : 1) * (h.swing > 0 || h.shot > 0 ? 0.8 : 1) * (h.status.slow > 0 ? 0.45 : 1);
          w.nav.move(h, mx * sp * dt, my * sp * dt);
          if (h.swing <= 0 && h.shot <= 0) { h.face = Math.atan2(my, mx); h.dir = dirOf(h.face); }
        }
        const err = U.dist(h.x, h.y, h.tx, h.ty);
        if (err > 90) { h.x = h.tx; h.y = h.ty; }
        else { const c = 1 - Math.exp(-(ml > 0.12 ? 4 : 9) * dt); h.x += (h.tx - h.x) * c; h.y += (h.ty - h.y) * c; }
      } else if (h.dash && h.dash.flick) { h.x = h.tx; h.y = h.ty; }   // флик — перенос сразу, без плавного догона
      else { h.x += (h.tx - h.x) * k; h.y += (h.ty - h.y) * k; }
      if (h === me) h.moving = ml > 0.12 || Math.hypot(h.x - ox, h.y - oy) > 0.3;
      if (h.moving) h.walkT += dt * Math.sqrt((h.speed || 160) / 120);
      for (const f of ['swing', 'shot', 'castT', 'hurt', 'iframe', 'swapT']) if (h[f] > 0) h[f] = Math.max(0, h[f] - dt);
      if (h.atk && (h.atk.t += dt) > h.atk.dur) h.atk = null;
      if (h.dash && (h.dash.t -= dt) <= 0) h.dash = null;
      if (h.mount) { h.mount.x = h.x; h.mount.y = h.y; h.mount.walkT = h.walkT; h.mount.moving = h.moving; }
    }
    for (const e of w.enemies) {
      e.x += (e.tx - e.x) * k; e.y += (e.ty - e.y) * k;
      if (e.moving) e.walkT = (e.walkT || 0) + dt;
      if (e.dead && e.deathT > 0) e.deathT = Math.max(0, e.deathT - dt);
      if (e.spawnT > 0) e.spawnT = Math.max(0, e.spawnT - dt);
      if (e.hurt > 0) e.hurt = Math.max(0, e.hurt - dt);
      // замах (windT — до удара) и выпад идут и между снимками; оглушённый на замахе ждёт, как у хозяина
      if (e.windT > 0 && !(e.state === 'windup' && e.status.stun > 0)) e.windT = Math.max(0, e.windT - dt);
      if (e.strikeT > 0) e.strikeT = Math.max(0, e.strikeT - dt);
    }
    for (const p of w.projectiles) { p.x += p.vx * dt; p.y += p.vy * dt; }
    for (const z of w.hazards) { z.age = (z.age || 0) + dt; if (z.t > 0) z.t = Math.max(0, z.t - dt); }
    for (const l of w.loot) { if (l.t < l.pop) l.t = Math.min(l.pop, l.t + dt); l.age += dt; }
    for (const m of w.mounts) if (!m.rider && m.tx !== undefined) { m.x += (m.tx - m.x) * k; m.y += (m.ty - m.y) * k; }
    for (const c of w.chests) if (c.opened) c.openT += dt;
  };
  const dirOf = (a) => { const c = Math.cos(a), s = Math.sin(a); return Math.abs(c) > Math.abs(s) * 1.05 ? (c > 0 ? 'right' : 'left') : (s > 0 ? 'down' : 'up'); };
  // мини-карта и темнота по своему герою (часть dungeon.update, без логики уровня)
  P.guestRoom = function (w) {
    const dg = w.dungeon, p = w.player;
    if (!dg || !dg.map) return;
    const cur = dg.map.find((r) => p.x >= r.rect[0] && p.x < r.rect[2] && p.y >= r.rect[1] && p.y < r.rect[3]);
    dg.current = cur || null;
    if (cur) cur.visited = true;
    w.inDark = !!(cur && ((w.nav.proc.darkRooms && w.nav.proc.darkRooms.includes(cur.id)) || (w.allDark && cur.type === 'combat')));
  };

  return { Coop, SNAP_DT, INPUT_DT };
})();
