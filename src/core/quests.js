// Побочные задания хаба: ежедневные на 30–90 секунд и разовые, дающие питомцев.
// Объекты заданий стоят только на достижимых клетках и не мешают проходу.
SA.Quests = (function () {
  const U = SA.U;

  const today = () => new Date().toISOString().slice(0, 10);
  function refresh(pr) {
    const q = pr.quests;
    if (q.day !== today()) { q.day = today(); q.done = {}; if (q.active && SA.DATA.sys.quests[q.active.id].daily) q.active = null; }
  }
  function state(pr, id) {
    const q = pr.quests, def = SA.DATA.sys.quests[id];
    if (q.active && q.active.id === id) return 'active';
    return (def.daily ? q.done[id] : q.once[id]) ? 'done' : 'open';
  }
  // Очки активности (как в лобби MOBA): каждое ежедневное задание — +20 очков на день и на неделю. За день — четыре сундука,
  // за неделю — две большие награды; сундук открывается нажатием, когда очков хватает. Сбрасывается вместе с заданиями
  // (день — по UTC, неделя — с понедельника). Состояние — profile.activity: { day, pts, got, week, wpts, wgot } (got — взятые).
  const ACT = {
    per: 20,
    day: [{ at: 20, r: { coins: 40 } }, { at: 60, r: { coins: 60, feed: 1 } }, { at: 100, r: { coins: 80, potion: 1 } }, { at: 140, r: { coins: 120, token: 1 } }],
    week: [{ at: 300, r: { coins: 300, mat: 2 } }, { at: 600, r: { coins: 600, token: 2 } }],
  };
  const weekOf = (day) => Math.floor((Date.parse(day) / 86400000 + 3) / 7);
  function activity(pr) {
    const day = today(), a = pr.activity || (pr.activity = { day: '', pts: 0, got: [], week: 0, wpts: 0, wgot: [] }), wk = weekOf(day);
    if (a.day !== day) { a.day = day; a.pts = 0; a.got = []; }
    if (a.week !== wk) { a.week = wk; a.wpts = 0; a.wgot = []; }
    return a;
  }
  // Очки для показа (окно заданий): то же, что activity, но профиль не меняется — запись появляется при первом начислении.
  function activityView(pr) {
    const day = today(), a = pr.activity, wk = weekOf(day);
    const sameDay = a && a.day === day, sameWeek = a && a.week === wk;
    return { day, pts: sameDay ? a.pts : 0, got: sameDay ? a.got : [], week: wk, wpts: sameWeek ? a.wpts : 0, wgot: sameWeek ? a.wgot : [] };
  }
  // Открыть сундук активности: kind — 'day' | 'week', i — номер. { err } — нельзя, { text } — что выдано.
  function claimActivity(pr, kind, i) {
    const a = activity(pr), m = ACT[kind] && ACT[kind][i], week = kind === 'week', got = week ? a.wgot : a.got;
    if (!m) return { err: SA.T('Награда не найдена') };
    if (got.includes(i)) return { err: SA.T('Уже получено') };
    if ((week ? a.wpts : a.pts) < m.at) return { err: SA.T('Нужно очков активности: ') + m.at };
    got.push(i);
    return { text: SA.Profile.grantReward(pr, m.r) };
  }
  // Точка на проходимой клетке рядом с опорной (cx, cy — смещение в пикселях карты).
  function near(nav, base, dx, dy) {
    const s = nav.scale, p = nav.points[base], x = p[0] + dx * s, y = p[1] + dy * s;
    return nav.nearestFree(x, y, 14, 60, (px, py) => nav.isReach(px, py)) || nav.nearestFree(p[0], p[1], 14, 80) || [p[0], p[1]];
  }
  function prop(pt, type, icon, label, extra) {
    return Object.assign({ kind: 'prop', type, icon, label, x: pt[0], y: pt[1], holdT: 0 }, extra || {});
  }

  function start(game, id) {
    const pr = game.profile, world = game.world;
    refresh(pr);
    if (pr.quests.active) return SA.T('Сначала закончите текущее задание');
    if (state(pr, id) === 'done') return SA.T('Уже выполнено');
    pr.quests.active = { id, step: 0 };
    build(world, pr);
    game.save();
    return null;
  }
  function abandon(game) {
    const pr = game.profile, w = game.world;
    pr.quests.active = null;
    if (w) { w.props = w.props.filter((o) => !o.quest); w.player.carry = false; w.lampT = 0; }
    game.save();
  }
  function complete(game, id) {
    const pr = game.profile, def = game.D.sys.quests[id], w = game.world;
    if (def.daily) { pr.quests.done[id] = true; const a = activity(pr); a.pts += ACT.per; a.wpts += ACT.per; } else pr.quests.once[id] = true;
    pr.quests.active = null;
    const txt = SA.Profile.grantReward(pr, def.reward);
    if (w) { w.props = w.props.filter((o) => !o.quest); w.player.carry = false; w.lampT = 0; }
    game.save();
    if (w) { w.emit('banner', { text: SA.T('Задание выполнено'), sub: def.name + ': ' + txt }); w.emit('sfx', { name: 'rare' }); }
    if (def.reward.pet && w && w.kind === 'hub' && pr.activePet === def.reward.pet) w.pet = SA.Pets.make(w, def.reward.pet);
  }

  // Где лежат объекты активного задания: список {scene, point, dx, dy, ...} для обеих сцен хаба.
  // scene: 'lobby' — здание (зал, кузница, лавка), 'town' — город. Смещения: в городе — пиксели карты, в лобби — мировые px.
  // На старой карте (одна сцена) всё в 'town'. Задания нарочно водят «туда-сюда» между городом и лобби.
  function spec(a, twoScenes) {
    const L = twoScenes ? 'lobby' : 'town';
    const s = (scene, point, dx, dy, type, icon, label, extra) => Object.assign({ scene, point, dx, dy, type, icon, label }, extra || {});
    const out = [];
    switch (a.id) {
      case 'crates':
        if (a.carry) out.push(twoScenes ? s(L, 'merchant', 0, 92, 'dropoff', '🏷', SA.T('Поставить ящик у торговца')) : s(L, 'merchant', 34, 30, 'dropoff', '🏷', SA.T('Поставить ящик у торговца')));
        else out.push(s('town', 'storage', -34, 34, 'crate', '📦', SA.T('Взять ящик (') + (a.step + 1) + '/3)'));
        break;
      case 'garden':
        if (!a.can) out.push(s('town', 'quest', 40, 40, 'well', '💧', SA.T('Набрать воды'), { hold: 1 }));
        else [[-46, 58], [0, 70], [46, 58]].forEach((o, i) => { if (!(a.beds || [])[i]) out.push(s('town', 'crystal', o[0], o[1] + 30, 'bed', '🌱', SA.T('Полить грядку'), { hold: 1.5, bed: i })); });
        break;
      case 'letters':
        [[L, 'smith', 0, twoScenes ? 92 : 36, 0], ['town', 'storage', 0, 36, 1], [L, 'merchant', 0, twoScenes ? 92 : 36, 2]].forEach((o) => {
          if (!(a.sent || [])[o[4]]) out.push(s(o[0], o[1], o[2], o[3], 'letter', '✉', SA.T('Отдать письмо'), { n: o[4] }));
        });
        break;
      case 'catch':
        for (let i = (a.step || 0); i < 4; i++) out.push(s('town', 'crystal', -90 + 60 * i, 90, 'critter', '🐇', SA.T('Зверёк'), { auto: 34, wander: 0 }));
        break;
      case 'lamps':
        [[-80, 40], [80, 40], [-110, 110], [110, 110]].forEach((o, i) => { if (!(a.lit || [])[i]) out.push(s('town', 'crystal', o[0], o[1], 'lamp', '🏮', SA.T('Зажечь фонарь'), { n: i })); });
        break;
    }
    return out;
  }
  // Цели задания по сценам (для стрелки-подсказки и мини-карты): {here: [...], other: [...]}
  function targets(world, pr) {
    const a = pr.quests.active;
    if (!a || world.kind !== 'hub') return { here: [], other: [] };
    const two = !!world.hubScene && world.npcs.some((n) => n.door), list = spec(a, two);
    return { here: list.filter((t) => t.scene === (two ? world.hubScene : 'town')), other: two ? list.filter((t) => t.scene !== world.hubScene) : [] };
  }

  // Расставить объекты активного задания в текущей сцене хаба (при входе и при каждом шаге задания).
  function build(world, pr) {
    if (world.kind !== 'hub') return;
    world.props = world.props.filter((o) => !o.quest);
    const a = pr.quests.active; if (!a) return;
    world.player.carry = a.id === 'crates' && !!a.carry;
    const nav = world.nav, add = (o) => { o.quest = a.id; world.props.push(o); };
    for (const t of targets(world, pr).here) {
      const pt = nav.scale === 1 && nav.proc ? nearPx(nav, t.point, t.dx, t.dy) : near(nav, t.point, t.dx, t.dy);
      const extra = Object.assign({}, t); delete extra.scene; delete extra.point; delete extra.dx; delete extra.dy; delete extra.type; delete extra.icon; delete extra.label;
      add(prop(pt, t.type, t.icon, t.label, extra));
    }
  }
  // То же для процедурного лобби: смещение в мировых px.
  function nearPx(nav, base, dx, dy) {
    const p = nav.points[base], x = p[0] + dx, y = p[1] + dy;
    return nav.nearestFree(x, y, 14, 60, (px, py) => nav.isReach(px, py)) || nav.nearestFree(p[0], p[1], 14, 80) || [p[0], p[1]];
  }

  function onProp(game, world, o) {
    const pr = game.profile, a = pr.quests.active;
    if (o.type === 'wounded') {
      if (a && a.id === 'q_moon') { a.step = 1; world.props = world.props.filter((x) => x !== o); world.emit('msg', { text: SA.T('Зверёк спасён! Вернитесь к доске заданий.') }); world.emit('sfx', { name: 'potion' }); game.save(); }
      return;
    }
    if (!a || o.quest !== a.id) return;
    world.emit('sfx', { name: 'pick' });
    switch (o.type) {
      case 'crate': a.carry = true; world.player.carry = true; break;
      case 'dropoff':
        a.carry = false; world.player.carry = false; a.step++;
        if (a.step >= 3) return complete(game, a.id);
        break;
      case 'well': a.can = true; break;
      case 'bed':
        (a.beds = a.beds || [])[o.bed] = true;
        if (a.beds.filter(Boolean).length >= 3) return complete(game, a.id);
        break;
      case 'letter':
        (a.sent = a.sent || [])[o.n] = true;
        if (a.sent.filter(Boolean).length >= 3) return complete(game, a.id);
        break;
      case 'critter':
        a.step = (a.step || 0) + 1;
        world.emit('fx', { kind: 'poof', x: o.x, y: o.y - 10, color: '#fff' });
        if (a.step >= 4) return complete(game, a.id);
        break;
      case 'lamp':
        (a.lit = a.lit || [])[o.n] = true;
        if (!world.lampT) world.lampT = 40;
        world.emit('fx', { kind: 'sparkle', x: o.x, y: o.y - 12, color: '#ffd76a' });
        if (a.lit.filter(Boolean).length >= 4) return complete(game, a.id);
        break;
    }
    game.save();
    build(world, pr);
  }

  // Движение зверьков и таймер фонарей.
  function update(game, world, dt) {
    const pr = game.profile, a = pr.quests.active;
    if (world.kind !== 'hub' || !a) return;
    if (a.id === 'catch') {
      for (const o of world.props) {
        if (o.type !== 'critter') continue;
        o.wander -= dt;
        if (o.wander <= 0) { o.wander = 0.8 + Math.random() * 1.4; o.dir = Math.random() * U.TAU; }
        const d = U.dist(o.x, o.y, world.player.x, world.player.y), sp = d < 120 ? 62 : 34;
        const a2 = d < 120 ? U.angTo(world.player.x, world.player.y, o.x, o.y) : o.dir;
        if (!o.r) { o.r = 6; o.reachOnly = true; }
        world.nav.move(o, Math.cos(a2) * sp * dt, Math.sin(a2) * sp * dt);
      }
    }
    if (a.id === 'lamps' && world.lampT > 0) {
      world.lampT -= dt;
      if (world.lampT <= 0) { a.lit = []; world.lampT = 0; world.emit('msg', { text: SA.T('Время вышло — фонари погасли. Попробуйте ещё раз!') }); build(world, pr); }
    }
  }

  // Прогресс для журнала и подсказки на экране.
  function progressText(pr) {
    const a = pr.quests.active; if (!a) return '';
    switch (a.id) {
      case 'crates': return SA.T('Ящики: ') + a.step + '/3';
      case 'garden': return a.can ? SA.T('Грядки: ') + (a.beds || []).filter(Boolean).length + '/3' : SA.T('Наберите воды у колодца');
      case 'letters': return SA.T('Письма: ') + (a.sent || []).filter(Boolean).length + '/3';
      case 'catch': return SA.T('Зверьки: ') + (a.step || 0) + '/4';
      case 'lamps': return SA.T('Фонари: ') + (a.lit || []).filter(Boolean).length + '/4';
      case 'cook': return SA.T('Откройте журнал, чтобы готовить');
      case 'lesson': return SA.T('Откройте журнал, чтобы ответить');
      case 'q_grove': return SA.T('Корм: ') + SA.Profile.count(pr, 'pet_food') + '/3';
      case 'q_moon': return a.step ? SA.T('Вернитесь к доске заданий') : SA.T('Найдите зверька на этаже 2');
    }
    return '';
  }
  function canTurnIn(pr) {
    const a = pr.quests.active; if (!a) return false;
    if (a.id === 'q_grove') return SA.Profile.count(pr, 'pet_food') >= 3;
    if (a.id === 'q_moon') return a.step >= 1;
    return false;
  }
  function turnIn(game) {
    const pr = game.profile, a = pr.quests.active;
    if (!canTurnIn(pr)) return SA.T('Задание ещё не выполнено');
    if (a.id === 'q_grove') SA.Profile.take(pr, 'pet_food', 3);
    complete(game, a.id);
    return null;
  }

  // Вопросы «Урока стихий»: какая стихия сильнее против этой.
  function lessonQuestions(D, n) {
    const keys = Object.keys(D.elements).filter((k) => D.elementWeakTo[k].length), out = [];
    while (out.length < n && keys.length) {
      const k = keys.splice(Math.floor(Math.random() * keys.length), 1)[0];
      const right = D.elementWeakTo[k][0], wrong = Object.keys(D.elements).filter((x) => !D.elementWeakTo[k].includes(x) && x !== k).sort(() => Math.random() - 0.5).slice(0, 2);
      out.push({ target: k, right, options: [right].concat(wrong).sort(() => Math.random() - 0.5) });
    }
    return out;
  }

  return { refresh, state, start, abandon, complete, build, onProp, update, progressText, canTurnIn, turnIn, lessonQuestions, targets, ACT, activity, activityView, claimActivity };
})();
