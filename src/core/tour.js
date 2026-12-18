// Обучение-демо при первом входе: бот сам обходит лобби (у каждого места — подпись, что там делают), подходит к
// кристаллу, начинает первый забег, проводит первый бой — и отдаёт управление игроку. Пропустить можно в любой момент.
// Логика без DOM: Tour.input подменяет ввод героя ботом; показ подписи и кнопки «Пропустить» — src/ui/guide.js.
// Состояние — game.tour (на время показа), «уже показано» — profile.guide.tour.
SA.Tour = (function () {
  const U = SA.U;
  const WALK_MAX = 12, SHOW_T = 2.3, FIGHT_MAX = 50, END_T = 3.2, FAST = 1.6;   // FAST — бот идёт между местами быстрее
  // Места лобби по порядку обхода: [что ищем, название, подпись]. Кристалл — последним: из него бот идёт в забег.
  const STOPS = [
    ['merchant', SA.T('Торговец'), SA.T('Оружие и броня за монеты из забегов')],
    ['smith', SA.T('Кузнец'), SA.T('Улучшает оружие и собирает новое из материалов')],
    ['hero', SA.T('Зал героев'), SA.T('Герои на постаментах: подойдите, чтобы выбрать, кем играть')],
    ['quest', SA.T('Наставник'), SA.T('Новые герои и навыки')],
    ['grocer', SA.T('Лавочница'), SA.T('Зелья лечения и корм для питомцев')],
    ['board', SA.T('Доска заданий'), SA.T('Задания на день и неделю — за них сундуки активности')],
    ['altar', SA.T('Алтарь сундуков'), SA.T('Сундуки с наградами')],
    ['luck', SA.T('Автомат удачи'), SA.T('Призы за монеты')],
    ['stable', SA.T('Конюшня'), SA.T('Маунты: купить, выбрать и прокатиться')],
    ['plot', SA.T('Сад'), SA.T('Грядки: посадите семена, поливайте и собирайте урожай')],
    ['townDoor', SA.T('Ворота в город'), SA.T('Склад, питомник и стилист — в городе')],
    ['crystal', SA.T('Кристалл перемещения'), SA.T('Здесь выбирают режим и начинают забег. Сейчас бот покажет первый бой')],
  ];
  const match = (key, n) => key === 'hero' ? !!n.heroId : key === 'plot' ? n.plot === 0 : n.id === key && !n.heroId && n.plot === undefined;

  const state = (p) => SA.Guide.state(p);
  // Показывать ли: новый игрок, ни одного забега, обучение не пройдено и не пропущено.
  const want = (p) => !state(p).tour && !p.tutorialDone && !(p.stats.runs || 0) && !(p.settings && p.settings.devUnlock);

  // Начать обход лобби: места, которые есть в этом лобби и уже открыты.
  function start(game, w) {
    const p = game.profile, all = [];
    for (const [key, title, text] of STOPS) {
      let best = null, bd = Infinity;
      for (const n of w.npcs) {
        if (!match(key, n) || !SA.Guide.npcOpen(p, n)) continue;
        const d = U.dist(n.x, n.y, w.player.x, w.player.y);
        if (d < bd) { bd = d; best = n; }
      }
      if (!best) continue;
      // NPC часто стоит за прилавком или на клумбе — идём к ближайшей проходимой точке перед ним
      const ap = w.nav.nearestFree(best.x, best.y + 30, SA.World.PLAYER_R, 140, (x, y) => w.nav.isReach(x, y)) || [best.x, best.y];
      all.push({ key, title, text, x: best.x, y: best.y, ax: ap[0], ay: ap[1], reach: (best.reach || 50) + 14 });
    }
    // порядок — от ближайшего места к ближайшему (меньше ходьбы), кристалл — последним
    const stops = [], last = all.filter((s) => s.key === 'crystal');
    let rest = all.filter((s) => s.key !== 'crystal'), cx = w.player.x, cy = w.player.y;
    while (rest.length) {
      let bi = 0;
      for (let i = 1; i < rest.length; i++) if (U.dist(rest[i].x, rest[i].y, cx, cy) < U.dist(rest[bi].x, rest[bi].y, cx, cy)) bi = i;
      const s = rest.splice(bi, 1)[0]; stops.push(s); cx = s.x; cy = s.y;
    }
    stops.push(...last);
    game.tour = { phase: 'walk', i: 0, t: 0, stops, cap: null, act: null, actT: 0, flow: null };
    if (SA.Telemetry) SA.Telemetry.event('tour_start', {});
    return game.tour;
  }

  // Закончить: показано (или пропущено) — больше не начинается. Управление сразу у игрока.
  function finish(game, skipped) {
    if (!game.tour) return;
    state(game.profile).tour = 1;
    game.tour = null;
    if (SA.Telemetry) SA.Telemetry.event(skipped ? 'tour_skip' : 'tour_done', {});
    game.save();
  }

  const idle = () => ({ moveX: 0, moveY: 0, attack: false, dodge: false, skill: false, ult: false, potion: false, interact: false, interactHeld: false, swap: false, attackPress: false, clickX: null, clickY: null, aimX: null, aimY: null, aimDir: null });

  // Путь к точке по полю потока (обходит стены); true — дошли.
  function walkTo(T, w, x, y, stop, inp) {
    const h = w.player, d = U.dist(h.x, h.y, x, y);
    if (d <= stop) return true;
    if (!T.flow) T.flow = new SA.NavGrid.FlowField(w.nav, SA.World.PLAYER_R);
    if (!T.goal || T.goal[0] !== x || T.goal[1] !== y) { T.flow.build(x, y); T.goal = [x, y]; }
    const dir = d < 90 && w.nav.los(h.x, h.y, x, y) ? [(x - h.x) / d, (y - h.y) / d] : (T.flow.dir(h.x, h.y) || [(x - h.x) / d, (y - h.y) / d]);
    inp.moveX = dir[0]; inp.moveY = dir[1];
    return false;
  }
  // Не дошёл за WALK_MAX секунд (застрял у мебели) — переносится к месту.
  function hop(w, x, y) {
    const h = w.player, pt = w.nav.nearestFree(x, y, h.r, 80, (a, b) => w.nav.isReach(a, b)) || w.nav.nearestFree(x, y, h.r, 120);
    if (!pt) return;
    h.x = pt[0]; h.y = pt[1];
    w.emit('fx', { kind: 'poof', x: h.x, y: h.y - 20, color: '#9fe3ff' });
  }

  // Ввод героя на этот кадр (вместо игрока). Возвращает null, если обход не идёт.
  function input(game, dt) {
    const T = game.tour, w = game.world;
    if (!T || !w) return null;
    const inp = idle();
    if (w.paused) return inp;
    T.t += dt; if (T.actT > 0) T.actT -= dt;
    if (w.kind === 'hub' && (T.phase === 'walk' || T.phase === 'show')) {
      const s = T.stops[T.i];
      if (!s) { T.phase = 'enter'; T.t = 0; return inp; }
      T.cap = { title: s.title, text: s.text, n: T.i + 1, of: T.stops.length };
      if (T.phase === 'walk') {
        const near = U.dist(w.player.x, w.player.y, s.x, s.y) <= s.reach;
        if (near || walkTo(T, w, s.ax, s.ay, 18, inp) || T.t > WALK_MAX) {
          if (!near && T.t > WALK_MAX) hop(w, s.ax, s.ay);
          T.phase = 'show'; T.t = 0;
        }
      } else {
        const h = w.player;
        h.face = Math.atan2(s.y - h.y, s.x - h.x);
        if (T.t >= SHOW_T) {
          if (s.key === 'crystal') { T.phase = 'enter'; T.t = 0; }
          else { T.i++; T.phase = 'walk'; T.t = 0; T.goal = null; }
        }
      }
      return inp;
    }
    if (T.phase === 'enter') {
      // бот «выбирает» сюжет в кристалле — первый уровень
      if (w.kind === 'hub') {
        T.cap = { title: SA.T('Первый забег'), text: SA.T('Кристалл → «Сюжет» → уровень 1.1') };
        if (T.t < 1.2) return inp;
        T.phase = 'fight'; T.t = 0; T.flow = null; T.goal = null;
        const err = game.startLevel(SA.DATA.levelOrder[0], { tier: 1 });
        if (err) finish(game, false);
        return idle();
      }
      T.phase = 'fight'; T.t = 0;
    }
    if (T.phase === 'fight') {
      if (w.kind !== 'dungeon' || !w.dungeon) { finish(game, false); return null; }
      const h = w.player, dg = w.dungeon;
      const cleared = dg.rooms.some((r) => r.cleared && !r.free);
      // первая комната зачищена, мало здоровья или бой затянулся — дальше сам игрок
      if ((cleared && !dg.active) || h.hp < h.maxHp * 0.4 || h.dead || h.down || T.t > FIGHT_MAX) { T.phase = 'end'; T.t = 0; return inp; }
      const foe = w.enemies.some((e) => !e.dead && !e.spawnT && !e.hidden);
      if (foe) {
        const b = SA.Companion.think(w, h, dt);
        b.potion = false;
        Object.assign(inp, b);
        // подпись — по тому, что бот сейчас делает
        if (inp.dodge) { T.act = 'dodge'; T.actT = 1.6; }
        else if (inp.skill) { T.act = 'skill'; T.actT = 1.6; }
        else if (inp.ult) { T.act = 'ult'; T.actT = 1.6; }
        else if (inp.attack && T.actT <= 0) { T.act = 'atk'; T.actT = 0.6; }
      } else {
        // к ближайшей незачищенной комнате — там закроются двери и начнётся бой
        let best = null, bd = Infinity;
        for (const r of dg.rooms) if (!r.cleared) { const d = U.dist(r.x, r.y, h.x, h.y); if (d < bd) { bd = d; best = r; } }
        if (best) walkTo(T, w, best.x, best.y, 30, inp);
        if (T.actT <= 0) T.act = null;
      }
      const ACT = {
        atk: SA.T('Атака: бот бьёт ближайшего врага'),
        dodge: SA.T('Скачок: в этот миг удары не ранят — так уходят от замаха'),
        skill: SA.T('Навык оружия: сильный приём, потом перезарядка'),
        ult: SA.T('Ульта: копится в бою, бьёт по всем вокруг'),
      };
      T.cap = { title: SA.T('Бот показывает бой'), text: T.act && T.actT > 0 ? ACT[T.act] : foe ? SA.T('Двери закрылись: победите всех врагов в комнате') : SA.T('Идём в комнату — там враги'), btn: T.act && T.actT > 0 ? T.act : null };
      return inp;
    }
    if (T.phase === 'end') {
      T.cap = { title: SA.T('Ваша очередь!'), text: SA.T('Дальше играете вы. Подсказки будут вверху экрана'), btn: null };
      if (T.t >= END_T) { finish(game, false); return null; }
      return null;   // управление уже у игрока
    }
    return inp;
  }

  // Подпись для экрана: { title, text, n, of, btn } или null.
  const caption = (game) => (game.tour ? game.tour.cap : null);
  // Идёт ли показ, где ведёт бот (на последней подписи «Ваша очередь» управление уже у игрока).
  const driving = (game) => !!game.tour && game.tour.phase !== 'end';
  // Множитель времени кадра: бот идёт по лобби между местами быстрее (у мест и в бою — обычная скорость).
  const speed = (game) => (game.tour && game.tour.phase === 'walk' && game.world && game.world.kind === 'hub' && !game.world.paused ? FAST : 1);

  return { STOPS, want, start, finish, input, caption, driving, speed };
})();
