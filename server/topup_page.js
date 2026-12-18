// Страница пополнения zCoin (server/topup.html). Коды живут только в полях ввода и стираются после отправки.
// Номер перевода tx придумывает страница и не меняет, пока исход неизвестен: повтор при обрыве связи не переводит дважды.
(function () {
  const $ = (id) => document.getElementById(id);
  const TEXT = {
    ru: {
      title: 'Пополнение zCoin', lead: 'Перевод монет из приложения «Зердели» в игру Sky Arc.',
      offTitle: 'Пополнение пока не работает', offText: 'Приложение «Зердели» ещё не подключено к этому сайту. Не вводите здесь и нигде больше его коды, пока перевод не заработает.',
      gameStep: 'Ваш игрок', gameHint: 'В игре: Настройки → «Данные» → «Получить код». Код действует 10 минут.', gameUid: 'UID игрока', gameCode: 'Код из игры', next: 'Далее',
      player: 'Игрок', balance: 'zCoin на счёте', change: 'Другой игрок',
      zStep: 'Монеты «Зердели»', zHint: 'UID и одноразовый код покажет приложение «Зердели».', zUid: 'UID в «Зердели»', zCode: 'Код из «Зердели»', amount: 'Сколько монет перевести',
      oneWay: 'Перевод идёт только в игру: вернуть zCoin обратно в «Зердели» нельзя.', send: 'Перевести', history: 'Последние переводы',
      foot: 'Сайт игры Sky Arc. Никогда не спрашивает пароль, данные карты и код восстановления сохранения.',
      get: (zc) => 'Вы получите ' + zc + ' zCoin', lim: (c) => 'От ' + c.min + ' до ' + c.max + ' за раз, до ' + c.dayMax + ' в день', confirm: (a, zc, u) => 'Перевести ' + a + ' монет «Зердели» игроку ' + u + '? Он получит ' + zc + ' zCoin.',
      wait: 'Переводим…', done: (zc) => 'Готово: +' + zc + ' zCoin. В игре появятся в течение минуты.', pending: 'Ответа от «Зердели» пока нет. Перевод проверяется сам, второй раз отправлять не нужно.', review: 'Перевод ушёл на ручную проверку.',
      state: { done: 'зачислено', pending: 'проверяется', review: 'ручная проверка', failed: 'не выполнен' },
      err: { code: 'UID или код неверны либо код устарел. Получите в игре новый.', session: 'Время вышло. Получите в игре новый код.', rate: 'Слишком много попыток. Подождите минуту.', amount: 'Проверьте сумму.', day: 'Дневной предел переводов исчерпан.', busy: 'Предыдущий перевод ещё идёт.', fails: 'Слишком много неудачных попыток. Попробуйте через час.', bad: 'Проверьте UID и код «Зердели».', net: 'Нет связи. Попробуйте ещё раз.', disabled: 'Пополнение пока не работает.',
        bad_code: 'Код «Зердели» неверен или устарел.', not_found: 'Такого UID в «Зердели» нет.', insufficient: 'В «Зердели» не хватает монет.', limit: '«Зердели» не разрешило такую сумму.', no_debit: 'Монеты не были списаны.', config: 'Сбой подключения к «Зердели». Монеты не списаны.', declined: '«Зердели» отклонило перевод. Монеты не списаны.' },
    },
    kk: {
      title: 'zCoin толтыру', lead: '«Зердели» қосымшасының монеталарын Sky Arc ойынына аудару.',
      offTitle: 'Толтыру әзірге жұмыс істемейді', offText: '«Зердели» қосымшасы бұл сайтқа әлі қосылмаған. Аударым іске қосылғанша оның кодтарын мұнда да, басқа жерде де енгізбеңіз.',
      gameStep: 'Сіздің ойыншыңыз', gameHint: 'Ойында: Баптаулар → «Деректер» → «Код алу». Код 10 минут жарамды.', gameUid: 'Ойыншы UID', gameCode: 'Ойын коды', next: 'Әрі қарай',
      player: 'Ойыншы', balance: 'Шоттағы zCoin', change: 'Басқа ойыншы',
      zStep: '«Зердели» монеталары', zHint: 'UID мен бір реттік кодты «Зердели» қосымшасы көрсетеді.', zUid: '«Зердели» UID', zCode: '«Зердели» коды', amount: 'Қанша монета аудару керек',
      oneWay: 'Аударым тек ойынға жүреді: zCoin-ді «Зерделиге» қайтару мүмкін емес.', send: 'Аудару', history: 'Соңғы аударымдар',
      foot: 'Sky Arc ойынының сайты. Құпиясөзді, карта деректерін және сақтауды қалпына келтіру кодын ешқашан сұрамайды.',
      get: (zc) => 'Сіз ' + zc + ' zCoin аласыз', lim: (c) => 'Бір рет: ' + c.min + '–' + c.max + ', күніне ' + c.dayMax + ' дейін', confirm: (a, zc, u) => a + ' «Зердели» монетасын ' + u + ' ойыншысына аударасыз ба? Ол ' + zc + ' zCoin алады.',
      wait: 'Аударылуда…', done: (zc) => 'Дайын: +' + zc + ' zCoin. Ойында бір минут ішінде пайда болады.', pending: '«Зерделиден» әзірге жауап жоқ. Аударым өзі тексеріледі, қайта жіберудің қажеті жоқ.', review: 'Аударым қолмен тексеруге жіберілді.',
      state: { done: 'түсті', pending: 'тексерілуде', review: 'қолмен тексеру', failed: 'орындалмады' },
      err: { code: 'UID немесе код қате не ескірген. Ойыннан жаңасын алыңыз.', session: 'Уақыт бітті. Ойыннан жаңа код алыңыз.', rate: 'Әрекет тым көп. Бір минут күтіңіз.', amount: 'Соманы тексеріңіз.', day: 'Күндік шек таусылды.', busy: 'Алдыңғы аударым әлі жүріп жатыр.', fails: 'Сәтсіз әрекет тым көп. Бір сағаттан кейін қайталаңыз.', bad: '«Зердели» UID мен кодын тексеріңіз.', net: 'Байланыс жоқ. Қайталап көріңіз.', disabled: 'Толтыру әзірге жұмыс істемейді.',
        bad_code: '«Зердели» коды қате немесе ескірген.', not_found: '«Зерделиде» мұндай UID жоқ.', insufficient: '«Зерделиде» монета жеткіліксіз.', limit: '«Зердели» бұл соманы рұқсат етпеді.', no_debit: 'Монеталар шегерілмеді.', config: '«Зерделимен» байланыс қатесі. Монеталар шегерілмеді.', declined: '«Зердели» аударымды қабылдамады. Монеталар шегерілмеді.' },
    },
    en: {
      title: 'Top up zCoin', lead: 'Move coins from the Zerdeli app into Sky Arc.',
      offTitle: 'Top-up is not available yet', offText: 'The Zerdeli app is not connected to this site yet. Do not enter its codes here or anywhere else until transfers are working.',
      gameStep: 'Your player', gameHint: 'In the game: Settings → Data → Get code. The code works for 10 minutes.', gameUid: 'Player UID', gameCode: 'Code from the game', next: 'Continue',
      player: 'Player', balance: 'zCoin balance', change: 'Another player',
      zStep: 'Zerdeli coins', zHint: 'The Zerdeli app shows your UID and a one-time code.', zUid: 'Zerdeli UID', zCode: 'Zerdeli code', amount: 'Coins to transfer',
      oneWay: 'Transfers go into the game only: zCoin cannot be moved back to Zerdeli.', send: 'Transfer', history: 'Recent transfers',
      foot: 'The Sky Arc game site. It never asks for a password, card details or your save recovery code.',
      get: (zc) => 'You get ' + zc + ' zCoin', lim: (c) => c.min + ' to ' + c.max + ' per transfer, up to ' + c.dayMax + ' a day', confirm: (a, zc, u) => 'Transfer ' + a + ' Zerdeli coins to player ' + u + '? They will get ' + zc + ' zCoin.',
      wait: 'Transferring…', done: (zc) => 'Done: +' + zc + ' zCoin. They appear in the game within a minute.', pending: 'No answer from Zerdeli yet. The transfer is being checked; you do not need to send it again.', review: 'The transfer was sent for a manual check.',
      state: { done: 'credited', pending: 'checking', review: 'manual check', failed: 'not completed' },
      err: { code: 'The UID or code is wrong, or the code has expired. Get a new one in the game.', session: 'Time is up. Get a new code in the game.', rate: 'Too many attempts. Wait a minute.', amount: 'Check the amount.', day: 'The daily limit is used up.', busy: 'The previous transfer is still running.', fails: 'Too many failed attempts. Try again in an hour.', bad: 'Check the Zerdeli UID and code.', net: 'No connection. Try again.', disabled: 'Top-up is not available yet.',
        bad_code: 'The Zerdeli code is wrong or expired.', not_found: 'There is no such UID in Zerdeli.', insufficient: 'Not enough coins in Zerdeli.', limit: 'Zerdeli did not allow this amount.', no_debit: 'No coins were taken.', config: 'Connection to Zerdeli failed. No coins were taken.', declined: 'Zerdeli declined the transfer. No coins were taken.' },
    },
  };
  let lang = 'ru', cfg = null, ses = null, tx = '', timer = 0;
  try { lang = localStorage.getItem('topup_lang') || (navigator.language || 'ru').slice(0, 2); } catch (e) { /* хранилище недоступно */ }
  if (!TEXT[lang]) lang = 'ru';
  const T = () => TEXT[lang];

  function draw() {
    document.documentElement.lang = lang; document.title = 'Sky Arc — ' + T().title;
    for (const el of document.querySelectorAll('[data-t]')) el.textContent = T()[el.dataset.t] || '';
    for (const b of document.querySelectorAll('[data-lang]')) { b.classList.toggle('on', b.dataset.lang === lang); b.setAttribute('aria-pressed', b.dataset.lang === lang); }
    $('off').hidden = !cfg || cfg.enabled;
    $('login').hidden = !cfg || !cfg.enabled || !!ses;
    $('who').hidden = $('pay').hidden = !ses;
    if (cfg) { $('amount').min = cfg.min; $('amount').max = cfg.max; $('lim').textContent = T().lim(cfg); }
    if (ses) { $('whoUid').textContent = ses.uid; $('whoBal').textContent = ses.balance.toLocaleString(lang); }
    sum();
    const list = ses ? ses.history : [];
    $('hist').hidden = !list.length; $('list').textContent = '';
    for (const h of list) {
      const li = document.createElement('li'), a = document.createElement('span'), b = document.createElement('span');
      a.textContent = new Date(h.at).toLocaleString(lang) + ' · ' + (h.state === 'failed' ? '' : '+') + h.zc + ' zCoin'; b.textContent = T().state[h.state] || h.state;
      li.append(a, b); $('list').append(li);
    }
  }
  const coins = () => { const n = Number($('amount').value); return cfg && Number.isInteger(n) && n > 0 ? Math.floor(n * cfg.rate) : 0; };
  function sum() { const zc = coins(); $('sum').textContent = zc ? T().get(zc.toLocaleString(lang)) : ''; }
  function say(text, kind) { $('msg').textContent = text || ''; $('msg').className = 'msg' + (kind ? ' ' + kind : ''); }
  const fail = (e) => say(T().err[e] || T().err.net, 'bad');
  async function post(path, body) {
    const r = await fetch('/api/topup/' + path, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
    return { code: r.status, j: await r.json() };
  }
  function newTx() { const a = new Uint8Array(16); crypto.getRandomValues(a); return Array.from(a, (b) => b.toString(16).padStart(2, '0')).join(''); }
  function leave() { ses = null; tx = ''; clearTimeout(timer); $('zcode').value = ''; draw(); }

  // исход перевода: t — запись с сервера
  function outcome(t) {
    clearTimeout(timer);
    if (t.state === 'done') { tx = ''; say(T().done(t.zc.toLocaleString(lang)), 'ok'); } else if (t.state === 'failed') { tx = ''; fail(t.reason); }
    else if (t.state === 'review') { tx = ''; say(T().review); } else { say(T().pending); timer = setTimeout(check, 5000); }
    $('send').disabled = !!tx;
  }
  async function check() {
    try {
      const r = await post('status', { token: ses && ses.token, tx });
      if (r.code === 401) { leave(); return fail('session'); }
      if (r.code !== 200) { timer = setTimeout(check, 15000); return; }
      ses.balance = r.j.balance; ses.history = r.j.history; draw();
      if (tx && r.j.transfer) outcome(r.j.transfer);
      else if (tx) { $('send').disabled = false; fail('net'); }   // до сервера запрос не дошёл: можно отправить снова с тем же tx
    } catch (e) { timer = setTimeout(check, 5000); }
  }

  $('login').addEventListener('submit', async (e) => {
    e.preventDefault(); say('');
    const b = e.submitter || $('login').querySelector('button'); b.disabled = true;
    try {
      const r = await post('session', { uid: $('uid').value.replace(/\D/g, ''), code: $('code').value.replace(/\D/g, '') });
      $('code').value = '';
      if (r.code === 200) { ses = r.j; draw(); $('zuid').focus(); } else fail(r.j.err);
    } catch (x) { fail('net'); }
    b.disabled = false;
  });
  $('pay').addEventListener('submit', async (e) => {
    e.preventDefault();
    const amount = Number($('amount').value), zuid = $('zuid').value.trim(), zcode = $('zcode').value.trim();
    if (!Number.isInteger(amount) || amount < cfg.min || amount > cfg.max) return fail('amount');
    if (!tx && !confirm(T().confirm(amount, coins(), ses.uid))) return;
    tx = tx || newTx();
    $('send').disabled = true; say(T().wait);
    try {
      const r = await post('transfer', { token: ses.token, tx, zuid, zcode, amount });
      $('zcode').value = '';
      if (r.code === 401) { leave(); return fail('session'); }
      if (r.code === 500 || r.code === 502 || r.code === 504) return check();   // исход неизвестен: спросить, а не начинать заново
      if (r.code !== 200) { tx = ''; $('send').disabled = false; return fail(r.j.err); }
      const t = r.j;
      if (t.state !== 'pending') { const s = tx; outcome(t); if (s) check(); } else outcome(t);
    } catch (x) { check(); }   // ответ потерялся: узнаём исход по номеру перевода
  });
  $('amount').addEventListener('input', sum);
  $('out').addEventListener('click', () => { say(''); leave(); });
  for (const b of document.querySelectorAll('[data-lang]')) b.addEventListener('click', () => { lang = b.dataset.lang; try { localStorage.setItem('topup_lang', lang); } catch (e) { /* ничего */ } draw(); });
  draw();
  fetch('/api/topup/config').then((r) => r.json()).then((c) => { cfg = c; draw(); }, () => fail('net'));
})();
