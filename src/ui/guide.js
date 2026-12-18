// Показ обучения и постепенного открытия хаба (логика — src/core/guide.js):
// шаг обучения стоит в строке цели вверху экрана и подсвечивает нужную кнопку; при входе в хаб — «Открыто: …».
(function () {
  const P = SA.UI.prototype, G = SA.Guide;
  const BTN = { atk: '#btnAttack', dodge: '#btnDodge', skill: '#btnSkill', ult: '#btnUlt', swap: '#btnSwap', pot: '#btnPotion' };
  const $ = (s) => document.querySelector(s);

  // Подсветить кнопку шага (или джойстик); null — снять подсветку.
  P.guideMark = function (btn) {
    if (this.gMark === btn) return;
    if (BTN[this.gMark]) $(BTN[this.gMark]).classList.remove('guide-hl');
    this.gMark = btn || null;
    if (BTN[btn]) $(BTN[btn]).classList.add('guide-hl');
    document.body.classList.toggle('guide-joy', btn === 'joy');
  };

  // Обучение-демо (SA.Tour): плашка с подписью места и кнопкой «Пропустить». true — героем ведёт бот.
  P.tourTick = function () {
    const g = this.game, cap = SA.Tour ? SA.Tour.caption(g) : null;
    let box = this.tourBox;
    if (!cap) { if (box) { box.remove(); this.tourBox = null; this.tourKey = null; document.body.classList.remove('touring'); } return false; }
    if (!box) {
      box = this.tourBox = document.createElement('div');
      box.className = 'tour-box';
      box.innerHTML = '<div class="tour-tag"></div><b class="tour-title"></b><div class="tour-text"></div><button class="btn tour-skip">' + SA.T('Пропустить обучение') + '</button>';
      box.querySelector('.tour-skip').onclick = () => { SA.Audio.play('click'); this.guideMark(null); SA.Tour.finish(g, true); this.toast(SA.T('Обучение пропущено — подсказки будут вверху экрана')); };
      document.body.appendChild(box);
      document.body.classList.add('touring');
    }
    const key = cap.title + '|' + cap.text + '|' + (cap.n || '');
    if (key !== this.tourKey) {
      this.tourKey = key;
      box.querySelector('.tour-tag').textContent = SA.T('Обучение') + (cap.n ? ' · ' + cap.n + '/' + cap.of : '') + (SA.Tour.driving(g) ? ' · ' + SA.T('ведёт бот') : '');
      box.querySelector('.tour-title').textContent = cap.title;
      box.querySelector('.tour-text').textContent = cap.text;
      box.querySelector('.tour-skip').classList.toggle('hidden', !SA.Tour.driving(g));
    }
    if (!SA.Tour.driving(g)) return false;
    this.gStep = null; this.guideMark(cap.btn || null);
    return true;
  };

  // Каждый кадр из frame(): текущий шаг обучения ({ text }) или null.
  P.guideTick = function (w, pr, h) {
    if (this.tourTick()) return null;   // пока ведёт бот, шаги обучения не идут
    let cur = this.gStep;
    if (w.kind !== 'dungeon' || (this.game.coop && this.game.coop.role === 'guest')) {
      if (cur) { this.gStep = null; this.guideMark(null); }
      return null;
    }
    const now = performance.now();
    if (cur && cur.w === w && cur.step.done(w, pr, h, cur.s)) {
      G.finish(pr, cur.step.id);
      if (SA.Telemetry) SA.Telemetry.event('guide_step', { id: cur.step.id, runs: pr.stats.runs || 0 });
      SA.Audio.play('select');
      this.gWait = now + 450;   // короткая пауза: игрок видит, что шаг засчитан
      cur = null;
    }
    const want = G.nextStep(w, pr, h);
    if (cur && (cur.w !== w || cur.step !== want)) cur = null;   // другая сцена, срочный шаг или условие пропало
    // новый шаг не показываем поверх баннера с названием уровня
    if (!cur && want && now >= (this.gWait || 0) && now >= (this.bannerUntil || 0)) cur = { w, step: want, s: { x0: h.x, y0: h.y, set0: pr.activeSet }, text: want.text[SA.Input.touchDevice() ? 0 : 1] };
    if (cur !== this.gStep) { this.gStep = cur; this.guideMark(cur ? cur.step.btn : null); }
    // разовые подсказки по событиям — в очередь сообщений
    if (w.dungeon.active && !G.stepDone(pr, 'tipFight')) { G.finish(pr, 'tipFight'); this.toast(SA.T('Перед ударом враг замахивается — в этот момент уходите скачком')); }
    if (w.dungeon.finished && !G.stepDone(pr, 'tipPortal')) { G.finish(pr, 'tipPortal'); this.toast(SA.T('Забег идёт до босса этажа. Выйдете раньше — найденное пропадёт')); }
    return cur;
  };
  P.guideEvent = function (ev) {
    const pr = this.game.profile;
    if (ev.type === 'roomClear' && !G.stepDone(pr, 'tipClear')) { G.finish(pr, 'tipClear'); this.toast(SA.T('Комната зачищена. Сундук открывается кнопкой атаки')); this.toast(SA.T('Синие сферы — энергия, красные — здоровье')); }
  };
  P.guideSkip = function () {
    if (SA.Telemetry) SA.Telemetry.event('guide_skip', { runs: this.game.profile.stats.runs || 0 });
    G.skip(this.game.profile);
    this.gStep = null; this.guideMark(null);
    this.game.save();
  };

  // Смена сцены: кнопки верхней строки — только открытое; в хабе — объявить новое и отметить его знаком над NPC.
  P.guideScene = function (kind, w) {
    const pr = this.game.profile;
    this.gStep = null; this.guideMark(null);
    const fresh = kind === 'hub' ? G.sync(pr) : [];
    const show = (sel, on) => { const el = $(sel); if (el) el.classList.toggle('locked', !on); };
    show('#btnHeroes', G.open(pr, 'heroes'));
    show('#btnPets', G.open(pr, 'town') || Object.keys(pr.pets).length > 0);
    show('#btnQuests', G.open(pr, 'quests'));
    show('#btnEl', G.open(pr, 'elements'));
    show('.zpill', G.open(pr, 'heroes') || pr.zcoin > 0);
    document.body.classList.toggle('caps', G.caps(pr));
    if (!fresh.length) return;
    SA.Audio.play('rare');
    if (SA.Telemetry) for (const f of fresh) SA.Telemetry.event('feature_open', { id: f.id, runs: pr.stats.runs || 0 });
    fresh.slice(0, 3).forEach((f) => this.toast(SA.T('Открыто: ') + f.name + ' — ' + f.hint));
    if (fresh.length > 3) this.toast(SA.T('…и ещё: ') + fresh.slice(3).map((f) => f.name).join(', '));
    for (const n of w.npcs) if (!n.heroId && n.plot === undefined && fresh.some((f) => f.id === G.npcFeature(n))) n.mark = true;
    this.game.save();
  };
})();
