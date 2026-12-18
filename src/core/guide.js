// Первый час игрока: что уже открыто в хабе и кристалле и чему учит первый забег.
// Логика без DOM (показ — src/ui/guide.js). Состояние — profile.guide: { seen, steps, caps }.
SA.Guide = (function () {
  const cl = (p, i) => !!(p.cleared && p.cleared[SA.DATA.levelOrder[i]]);
  // «вернулся из первого забега»: погиб, прошёл уровень или пошёл во второй забег
  const ran = (p) => (p.stats.runs || 0) >= 2 || (p.stats.deaths || 0) >= 1 || Object.keys(p.cleared || {}).length > 0;

  // Возможности открываются по мере прогресса: [id, название, где искать, условие].
  // Новичок видит кристалл, торговца, кузнеца, героев на постаментах и ворота в город (их можно купить сразу); остальное появляется с сообщением «Открыто: …».
  const FEATURES = [
    ['heroes', SA.T('Наставник и зал героев'), SA.T('новые герои и навыки — в лобби'), ran],
    ['grocer', SA.T('Лавочница'), SA.T('зелья и корм — в лавке справа'), ran],
    ['elements', SA.T('Справочник стихий'), SA.T('кнопка вверху экрана'), ran],
    ['town', SA.T('Город'), SA.T('ворота внизу лобби: склад, питомник, стилист'), () => true],   // ворота в город — с первого входа
    ['quests', SA.T('Доска заданий'), SA.T('задания хаба — в лобби'), (p) => cl(p, 0)],
    ['coop', SA.T('Кооператив'), SA.T('кристалл → «Режимы»'), (p) => cl(p, 0)],
    ['altar', SA.T('Алтарь сундуков'), SA.T('сундуки с наградами — у кристалла'), (p) => cl(p, 1)],
    ['luck', SA.T('Автомат удачи'), SA.T('призы за монеты — в лобби'), (p) => cl(p, 1)],
    ['garden', SA.T('Сад'), SA.T('оранжерея под кузницей'), () => true],   // сад и конюшня — с первого входа (комнаты в лобби есть всегда)
    ['stable', SA.T('Конюшня'), SA.T('маунты — под лавкой'), () => true],
    ['fest', SA.T('Праздничная лавка'), SA.T('жетоны праздника — в лобби'), (p) => cl(p, 2)],
    ['rift', SA.T('Случайный разлом'), SA.T('кристалл → «Режимы»'), (p) => cl(p, 4)],
    ['daily', SA.T('Испытание дня'), SA.T('кристалл → «Режимы»'), (p) => cl(p, 4)],
    ['weekly', SA.T('Испытание недели'), SA.T('кристалл → «Режимы»'), (p) => cl(p, 9)],
    ['rush', SA.T('Только боссы'), SA.T('кристалл → «Режимы»'), (p) => cl(p, 9)],
    ['abyss', SA.T('Бездна'), SA.T('кристалл → «Режимы»'), (p) => cl(p, 9)],
  ].map(([id, name, hint, when]) => ({ id, name, hint, when }));

  function state(p) {
    if (p.guide) return p.guide;
    // старое сохранение, где обучение уже пройдено: шаги не повторяем
    const old = p.tutorialDone && (p.stats.runs || 0) > 1;
    p.guide = { seen: null, steps: {} };
    if (old) for (const s of STEPS) p.guide.steps[s.id] = 1;
    return p.guide;
  }
  const dev = (p) => !!(p.settings && p.settings.devUnlock);
  const open = (p, id) => id === 'base' || dev(p) || FEATURES.some((f) => f.id === id && f.when(p));
  const openList = (p) => FEATURES.filter((f) => open(p, f.id));

  // Что открылось с прошлого раза. Первый вызов (и старое сохранение) только запоминает открытое — без объявлений.
  function sync(p) {
    const g = state(p), now = openList(p).map((f) => f.id);
    if (!g.seen) { g.seen = now; return []; }
    const fresh = now.filter((id) => !g.seen.includes(id));
    g.seen = g.seen.concat(fresh);
    return fresh.map((id) => FEATURES.find((f) => f.id === id));
  }

  // К какой возможности относится объект хаба.
  const NPC = { grocer: 'grocer', board: 'quests', townDoor: 'town', altar: 'altar', luck: 'luck', fest: 'fest', stable: 'stable' };
  function npcFeature(n) {
    if (n.heroId) return 'base';   // герои на постаментах — с первого входа
    if (n.id === 'quest') return 'heroes';
    if (n.plot !== undefined) return 'garden';
    return NPC[n.id] || 'base';
  }
  const npcOpen = (p, n) => open(p, npcFeature(n));

  // ---------- обучение по шагам ----------
  // Шаг показывается, когда выполнено when, и закрывается действием игрока (done). s — память шага (x0, y0, set0).
  // seq — основы по порядку в начале первого забега (следующий ждёт предыдущего); остальные — по событию
  // в любом забеге, по одному разу, и никого не задерживают (оружие на полу можно и не брать).
  // text — [для сенсорного экрана, для клавиатуры]; btn — какую кнопку подсветить.
  const potions = (p) => SA.Profile.count(p, 'potion_s') + SA.Profile.count(p, 'potion_l');
  const STEPS = [
    { id: 'potion', btn: 'pot', text: [SA.T('Мало здоровья — выпейте зелье'), SA.T('Мало здоровья — выпейте зелье: F')],
      when: (w, p, h) => h.hp > 0 && h.hp < h.maxHp * 0.45 && potions(p) > 0 && h.potionCd <= 0, done: (w, p, h) => h.potionCd > 0 || h.hp >= h.maxHp * 0.7 },
    { id: 'ult', btn: 'ult', text: [SA.T('Ульта готова — нажмите её кнопку'), SA.T('Ульта готова — нажмите R')],
      when: (w, p, h) => !!w.dungeon.active && h.ult >= SA.World.ULT_MAX && h.ultCd <= 0, done: (w, p, h) => h.ult < SA.World.ULT_MAX },
    { id: 'move', seq: true, btn: 'joy', text: [SA.T('Проведите пальцем по левой половине экрана — герой пойдёт'), SA.T('Двигайтесь: WASD или стрелки')],
      when: () => true, done: (w, p, h, s) => SA.U.dist(h.x, h.y, s.x0, s.y0) > 90 },
    { id: 'attack', seq: true, btn: 'atk', text: [SA.T('Большая кнопка — атака. Попробуйте ударить'), SA.T('Атака — левая кнопка мыши или J')],
      when: () => true, done: (w, p, h) => h.swing > 0 || h.shot > 0 || h.chargeT > 0.05 },
    { id: 'dodge', seq: true, btn: 'dodge', text: [SA.T('Кнопка » — скачок по направлению джойстика: в этот миг вас не ранят'), SA.T('Пробел — скачок по направлению движения: в этот миг вас не ранят')],
      when: () => true, done: (w, p, h) => !!(h.dash && h.dash.roll) },
    { id: 'skill', seq: true, btn: 'skill', text: [SA.T('Синяя кнопка — навык оружия'), SA.T('Q — навык оружия')],
      when: () => true, done: (w, p, h) => h.skillCd > 0 },
    { id: 'pickup', btn: 'atk', text: [SA.T('Оружие на полу: подойдите и нажмите кнопку атаки'), SA.T('Оружие на полу: подойдите и нажмите J или E')],
      when: (w, p, h) => !w.dungeon.active && w.loot.some((l) => l.weapon && !l.taken && SA.U.dist(l.x, l.y, h.x, h.y) < 320), done: (w, p) => !!(p.sets[0].weapon && p.sets[1].weapon) },
    { id: 'swap', btn: 'swap', text: [SA.T('Кнопка с оружием — смена. У каждого оружия свой навык'), SA.T('X — сменить оружие. У каждого оружия свой навык')],
      when: (w, p) => !w.dungeon.active && !!(p.sets[0].weapon && p.sets[1].weapon), done: (w, p, h, s) => p.activeSet !== s.set0 },
    { id: 'room', seq: true, text: [SA.T('Идите в комнату. Двери закроются — победите всех врагов'), SA.T('Идите в комнату. Двери закроются — победите всех врагов')],
      when: (w) => !w.dungeon.active, done: (w) => !!w.dungeon.active },
  ];
  const stepDone = (p, id) => !!state(p).steps[id];
  const basicsDone = (p) => STEPS.every((s) => !s.seq || stepDone(p, s.id));

  // Текущий шаг: срочные (зелье, ульта) важнее основ; основы идут по порядку — следующий ждёт предыдущего.
  function nextStep(w, p, h) {
    if (!w.dungeon || h.dead || h.down) return null;
    const g = state(p);
    for (const s of STEPS) {
      if (g.steps[s.id]) continue;
      if (s.when(w, p, h)) return s;
      if (s.seq) return null;
    }
    return null;
  }
  function finish(p, id) { state(p).steps[id] = 1; }
  function skip(p) { const g = state(p); for (const s of STEPS) g.steps[s.id] = 1; p.tutorialDone = true; }
  const active = (p) => !basicsDone(p);

  // Подписи под кнопками боя: первые три забега (или как выбрано в настройках).
  const caps = (p) => (p.settings.caps === undefined ? (p.stats.runs || 0) <= 3 : !!p.settings.caps);

  return { FEATURES, STEPS, state, open, openList, sync, npcFeature, npcOpen, nextStep, finish, skip, active, basicsDone, stepDone, caps };
})();
