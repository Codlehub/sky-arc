// Экраны: заставка с синим котом, карточка героя (покупка, характеристики, навыки,
// ветки прокачки), оружейный автомат, переплавильня и мини-карта комнат процедурного данжа.
// Дополняет SA.UI (ui.js): методы добавляются в его прототип.
(function () {
  const U = SA.U, P = SA.UI.prototype, PF = () => SA.Profile;
  const $ = (s) => document.querySelector(s);
  const esc = (t) => String(t).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/\x22/g, '&quot;');

  // ---------------------------------------------------------------- заставка
  // Обложка игры: закат у каменной Арки, парящие острова, кот-самурай. Меню — подвесные таблички на канате справа:
  // главная «Играть» крупнее всех и с карточкой сохранения. Enter — играть.
  const VERSION = 'v3.6';
  P.showTitle = function (onStart) {
    // прогресс есть, если игрок уже ходил в забег или что-то нажил: новичку «Новая игра» не нужна
    const pr = this.game.profile, D = this.D, has = pr.lastSaveAt > 0 && (pr.stats.runs > 0 || PF().heroLevel(pr) > 1 || pr.coins > 0 || pr.ownedHeroes.length > 1);
    this.el.hud.classList.add('hidden');
    this.closePanel(true);
    let el = $('#title');
    if (!el) { el = document.createElement('div'); el.id = 'title'; document.body.appendChild(el); }
    el.className = 'arc2';
    const hero = D.heroes[pr.activeHero] || D.heroes.hunter;
    // вход: при первом запуске (есть сервер и вход Google) — «Войти через Google» и «Играть как гость»
    const au = SA.Auth.status(), ask = au.available && !au.chosen;
    // главная страница входа: меню сверху, название по центру, герои в дыму, большое «ИГРАТЬ» внизу, по краям — вторая кнопка и прогресс с выходом
    const nav = (id, label, on) => '<button class="tnav' + (on ? ' on' : '') + '" id="' + id + '">' + label + '</button>';
    const line = has ? SA.T('ЭТАЖ ') + PF().maxFloorUnlocked(pr) + ' · ' + esc(hero.name).toUpperCase() + ' · ' + SA.T('УР. ') + PF().heroLevel(pr) : SA.T('НОВОЕ ПРИКЛЮЧЕНИЕ · 5 ЭТАЖЕЙ · 25 БОССОВ');
    el.innerHTML = '<canvas id="titleCv" aria-hidden="true"></canvas>' +
      '<header class="ttop"><div class="tmini"><span class="tl-sky">SKY</span><span class="tl-arc">ARC</span></div>' +
      '<nav class="tnavs" aria-label="' + SA.T('Главное меню') + '">' + nav('tHome', SA.T('ГЛАВНАЯ'), true) + nav('tAbout', SA.T('ОБ ИГРЕ')) + nav('tOpt', SA.T('НАСТРОЙКИ')) + nav('tHelp', SA.T('УПРАВЛЕНИЕ')) + '</nav>' +
      '<div class="tflags" role="group" aria-label="' + SA.T('Язык') + '">' + Object.keys(SA.LANGS).map((l) => '<button class="tflag' + (l === SA.lang ? ' on' : '') + '" data-lang="' + l + '" title="' + SA.LANGS[l] + '">' + (l === 'kk' ? 'KZ' : l.toUpperCase()) + '</button>').join('') + '</div></header>' +
      '<div class="tcenter"><div class="tline">' + line + '</div><h1 class="tbig"><span class="tl-sky">SKY</span> <span class="tl-arc">ARC</span></h1><div class="tsub2">' + SA.T('Хроники парящей арки') + '</div></div>' +
      (ask
        ? '<div class="tauth">' + (au.native ? '<button class="tplay tgo" id="tGoogle">' + SA.T('Войти через Google') + '</button>' : '<div class="tgoogle"><div id="tGBtn" class="gbtn"></div></div>') +
          '<button class="tside" id="tGuest">' + SA.T('Играть как гость') + '</button><small>' + SA.T('прогресс и zCoin — в аккаунте, на любом устройстве') + '</small></div>'
        : '<button class="tplay" id="tPlay"><span>' + (has ? SA.T('ИГРАТЬ') : SA.T('НАЧАТЬ')) + '</span></button>') +
      (has ? '<button class="tside tleft2" id="tNew">' + SA.T('Новая игра') + '</button>' : '<button class="tside tleft2" id="tAbout2">' + SA.T('Об игре') + '</button>') +
      '<div class="tacct"><div class="tacct-k">' + SA.T('Ваш прогресс') + '</div><div class="tacct-v"><b>◉</b> ' + pr.coins.toLocaleString('ru-RU') + (pr.zcoin ? ' <span class="zc">zC ' + pr.zcoin + '</span>' : '') + '</div>' +
      '<button class="tside tgold" id="tExit">' + SA.T('Выйти из игры') + '</button></div>' +
      '<p class="tnote2">' + (au.available && au.google ? SA.T('Аккаунт Google: ') + esc(au.email || au.name) + ' · ' + SA.T('прогресс сохраняется в аккаунте') : au.available && au.chosen ? SA.T('Вы играете как гость · войти через Google можно в настройках') : SA.T('Сохранение хранится в этом браузере на этом устройстве.')) + '</p>' +
      '<div class="tver">' + VERSION + '</div>';
    const start = () => {
      SA.Mobile.enter();   // телефон: во весь экран и в горизонталь
      SA.Audio.ensure(); SA.Audio.setVolume(pr.settings.sound); SA.Audio.setMusicVolume(pr.settings.music); SA.Audio.play('start');
      this.modalLock = false; this.closePanel(true);
      el.classList.add('hidden'); this.titleRun = false;
      window.removeEventListener('keydown', onKey);
      onStart();
    };
    const onKey = (e) => { if (e.code === 'Enter' && !this.panelOpen && !el.classList.contains('hidden')) { e.preventDefault(); start(); } };
    if (ask) {
      // после выбора — обычная заставка; applied — сохранение аккаунта применено, игра перезагрузится сама
      const after = (r) => { this.toast(r.text); if (r.ok && !r.applied) this.showTitle(onStart); };
      $('#tGuest').onclick = () => { SA.Audio.ensure(); SA.Audio.play('click'); SA.Auth.guest(); this.showTitle(onStart); };
      const gb = $('#tGoogle');
      if (gb) gb.onclick = () => { SA.Audio.ensure(); gb.disabled = true; SA.Auth.signInNative().then((r) => { gb.disabled = false; after(r); }); };
      else SA.Auth.webButton($('#tGBtn'), after);
    } else {
      window.addEventListener('keydown', onKey);
      $('#tPlay').onclick = start;
    }
    const ng = $('#tNew');
    if (ng) ng.onclick = () => { SA.Audio.ensure(); this.ask(SA.T('Начать заново? Текущий прогресс будет удалён.'), SA.T('Новая игра'), () => { this.closePanel(true); this.game.profile = SA.Profile.reset(SA.Storage); start(); }); };
    $('#tOpt').onclick = () => { SA.Audio.ensure(); SA.Audio.play('click'); this.titleSettings(); };
    $('#tHome').onclick = () => { SA.Audio.ensure(); SA.Audio.play('click'); this.closePanel(true); };
    const about = () => {
      SA.Audio.ensure(); SA.Audio.play('click');
      this.setPanel('help', '<div class="ph"><h2>' + SA.T('Об игре') + '</h2><button class="x" data-close>✕</button></div><div class="help">' +
        SA.T('Sky Arc — приключение в небесных землях: из лобби через кристалл — в забег по этажу. Каждый уровень — новая карта с комнатами, ловушками и сундуками; на x.3 — мини-босс, на x.5 — босс этажа.') + '<br><br>' +
        SA.T('5 этажей · 25 уровней · 25 боссов · 10 героев · питомцы и маунты · 7 режимов кристалла · кооператив до 5 игроков.') + '</div>');
    };
    $('#tAbout').onclick = about;
    const ab2 = $('#tAbout2'); if (ab2) ab2.onclick = about;
    $('#tExit').onclick = () => { SA.Audio.ensure(); SA.Audio.play('click'); this.exitGame(); };
    $('#tHelp').onclick = () => {
      SA.Audio.ensure(); SA.Audio.play('click');
      this.setPanel('help', '<div class="ph"><h2>' + SA.T('Управление') + '</h2><button class="x" data-close>✕</button></div><div class="help">' +
        SA.T('WASD — движение · ЛКМ/J — атака (удержание — заряд) · Пробел — скачок · Q — навык · R — ульта · X — сменить оружие · F — зелье · E или атака рядом с NPC — действие<br>H — герои · P — питомцы · L — задания · K — стихии · M — карта<br>На телефоне: джойстик слева, кнопки справа') +
        '<br>' + SA.T('Прицел: Y — вручную (мышь, на телефоне — тянуть кнопку атаки) или авто') + '</div>');
    };
    el.querySelectorAll('[data-lang]').forEach((b) => b.onclick = () => this.pickLang(b.dataset.lang));
    setTimeout(() => { const b = $('#tPlay') || $('#tGoogle'); if (b && document.activeElement === document.body) b.focus({ preventScroll: true }); }, 50);
    this.titleAnim(el.querySelector('#titleCv'));
  };
  // Настройки прямо с заставки: громкость и язык.
  P.titleSettings = function () {
    const pr = this.game.profile, s = pr.settings;
    this.setPanel('settings', '<div class="ph"><h2>' + SA.T('Настройки') + '</h2><button class="x" data-close>✕</button></div>' +
      '<label class="opt">' + SA.T('Звуки') + ' <input type="range" min="0" max="1" step="0.05" value="' + s.sound + '" id="vol"></label>' +
      '<label class="opt">' + SA.T('Музыка') + ' <input type="range" min="0" max="1" step="0.05" value="' + s.music + '" id="mus"></label>' +
      (SA.Mobile.isTouch() && !SA.Mobile.standalone() ? '<label class="opt"><input type="checkbox" id="optFull"' + (s.fullscreen !== false ? ' checked' : '') + '> ' + SA.T('Во весь экран и в горизонтали') + '</label>' : '') +
      '<div class="menu" style="flex-direction:row;justify-content:center">' + this.langButtons() + '</div>');
    const box = this.el.panelBox;
    box.querySelector('#vol').oninput = (e) => { s.sound = +e.target.value; SA.Audio.setVolume(s.sound); SA.Audio.play('click'); this.game.save(); };
    box.querySelector('#mus').oninput = (e) => { s.music = +e.target.value; SA.Audio.setMusicVolume(s.music); this.game.save(); };
    const fs = box.querySelector('#optFull');
    if (fs) fs.onchange = (e) => { s.fullscreen = e.target.checked; SA.Mobile.setWanted(s.fullscreen); if (s.fullscreen) SA.Mobile.enter(); this.game.save(); };
    this.bindLang();
  };

  // Заставка при запуске: обложка — кот-самурай на закате у Арки, вспышка клинка, логотип; касание — пропустить.
  P.showSplash = function () {
    const el = document.createElement('div');
    el.id = 'splash';
    el.innerHTML = '<img class="sp-bg" src="assets/splash/title_bg.webp" alt=""><img class="sp-cat" src="assets/splash/title_cat.webp" alt=""><img class="sp-slash" src="assets/splash/slash.png" alt="">' +
      '<div class="sp-logo"><span class="tl-sky">SKY</span><span class="tl-arc">ARC</span></div><div class="sp-tap">' + SA.T('коснитесь, чтобы продолжить') + '</div>';
    document.body.appendChild(el);
    let gone = false;
    const close = () => { if (gone) return; gone = true; el.classList.add('out'); setTimeout(() => el.remove(), 450); };
    el.addEventListener('pointerdown', close);
    window.addEventListener('keydown', close, { once: true });
    setTimeout(close, 3200);
  };

  // Сцена главной страницы: небо Арки в багрово-бирюзовом дыму, кот-самурай в центре, два героя по бокам (силуэты
  // с подсветкой), искры и сетка кодов за «ИГРАТЬ». Не чаще 30 кадров/с; тонированные герои и сетка кодов — в своих холстах.
  P.titleAnim = function (cv) {
    const g = cv.getContext('2d'), D = this.D, pr = this.game.profile;
    const bg = new Image(); bg.src = 'assets/splash/title_bg.webp';
    const cat = new Image(); cat.src = 'assets/splash/title_cat.webp';
    // по бокам — два других героя (не тот, кем играют)
    const ids = D.heroOrder.filter((id) => D.heroes[id].art && id !== pr.activeHero && D.sprites[D.heroes[id].sprite]).slice(0, 2);
    const side = ids.map((id, i) => {
      const im = new Image(); im.src = D.sprites[D.heroes[id].sprite].frames.down.src;
      return { im, tint: null, col: i === 0 ? [255, 60, 70] : [40, 220, 230] };
    });
    // герой силуэтом: тёмная заливка по форме кадра и цветной отсвет — один раз, когда картинка загрузилась
    const tinted = (sd) => {
      if (sd.tint || !sd.im.complete || !sd.im.naturalWidth) return sd.tint;
      const w = sd.im.naturalWidth, h = sd.im.naturalHeight, c = document.createElement('canvas'); c.width = w + 8; c.height = h + 8;
      const q = c.getContext('2d'), r = sd.col[0], gg = sd.col[1], b = sd.col[2];
      q.drawImage(sd.im, 4, 4); q.globalCompositeOperation = 'source-atop';
      const gr = q.createLinearGradient(0, 0, w, h); gr.addColorStop(0, 'rgba(' + r + ',' + gg + ',' + b + ',0.7)'); gr.addColorStop(0.55, 'rgba(30,10,24,0.9)'); gr.addColorStop(1, 'rgba(8,4,10,0.95)');
      q.fillStyle = gr; q.fillRect(0, 0, c.width, c.height);
      sd.tint = c; return c;
    };
    const reduce = window.matchMedia && window.matchMedia('(prefers-reduced-motion: reduce)').matches;
    this.titleRun = true;
    const t0 = performance.now();
    const rnd = (k) => { k = Math.sin(k * 127.1) * 43758.5453; return k - Math.floor(k); };
    const sparks = Array.from({ length: 30 }, (_, i) => ({ x: rnd(i * 3.1), y: rnd(i * 7.7), s: 0.6 + rnd(i * 5.3), v: 0.03 + rnd(i * 2.9) * 0.05, ph: rnd(i) * 6.28 }));
    // сетка кодов: по два знака, часть подсвечена; меняется ~6 раз в секунду, рисуется в свой холст
    const codes = document.createElement('canvas'), cg = codes.getContext('2d'), SYM = '0123456789ABCDEFGHJKLMNPQRSTUVWXYZ';
    const COLS = 14, ROWS = 7;
    let codeT = -1;
    const cell = () => SYM[(Math.random() * SYM.length) | 0] + SYM[(Math.random() * 16) | 0];
    const grid = Array.from({ length: ROWS * COLS }, () => ({ s: cell(), hot: Math.random() < 0.12 }));
    let lastT = 0;
    const smoke = (x, y, r, c, a) => { const gr = g.createRadialGradient(x, y, 0, x, y, r); gr.addColorStop(0, 'rgba(' + c + ',' + a + ')'); gr.addColorStop(1, 'rgba(' + c + ',0)'); g.fillStyle = gr; g.fillRect(x - r, y - r, r * 2, r * 2); };
    const frame = (now) => {
      if (!this.titleRun || !cv.isConnected) return;
      if (now - lastT < 32) { requestAnimationFrame(frame); return; }   // не чаще 30 кадров/с: телефон не греется на меню
      lastT = now;
      const dpr = Math.min(2, window.devicePixelRatio || 1), W = cv.clientWidth, H = cv.clientHeight;
      if (!W || !H) { requestAnimationFrame(frame); return; }   // окно скрыто или ещё не размечено
      if (cv.width !== Math.round(W * dpr) || cv.height !== Math.round(H * dpr)) { cv.width = Math.round(W * dpr); cv.height = Math.round(H * dpr); }
      const t = reduce ? 0 : (now - t0) / 1000, tall = H > W;
      g.setTransform(dpr, 0, 0, dpr, 0, 0);
      g.imageSmoothingEnabled = true; g.imageSmoothingQuality = 'high';
      g.fillStyle = '#12070f'; g.fillRect(0, 0, W, H);
      // небо Арки — приглушённое
      if (bg.complete && bg.naturalWidth) {
        const k = Math.max(W / bg.naturalWidth, H / bg.naturalHeight) * 1.06, w = bg.naturalWidth * k, h = bg.naturalHeight * k;
        g.globalAlpha = 0.32; g.drawImage(bg, (W - w) / 2 + Math.sin(t * 0.2) * (w - W) * 0.35, (H - h) / 2, w, h); g.globalAlpha = 1;
      }
      // дым: бирюза сверху, багрянец по бокам и снизу
      smoke(W * 0.5, -H * 0.1, W * 0.6, '30,140,150', 0.55);
      smoke(W * (0.18 + Math.sin(t * 0.13) * 0.03), H * 0.55, W * 0.42, '220,30,60', 0.55);
      smoke(W * (0.82 + Math.sin(t * 0.11 + 1) * 0.03), H * 0.5, W * 0.42, '200,30,70', 0.5);
      smoke(W * 0.5, H * 1.05, W * 0.55, '240,40,50', 0.45);
      // герои по бокам
      if (!tall) side.forEach((sd, i) => {
        const c = tinted(sd); if (!c) return;
        const h = H * 0.62, w = h * c.width / c.height, x = i === 0 ? W * 0.2 : W * 0.8, y = H * 0.94 - h + Math.sin(t * 0.9 + i * 2) * 3;
        g.globalAlpha = 0.8; g.save();
        if (i === 1) { g.translate(x * 2, 0); g.scale(-1, 1); }   // правый смотрит к центру
        g.drawImage(c, x - w / 2, y, w, h); g.restore(); g.globalAlpha = 1;
      });
      // кот-самурай в центре
      if (cat.complete && cat.naturalWidth) {
        const ch = tall ? Math.min(H * 0.5, W * 1.25) : Math.min(H * 0.68, W * 0.5), cw = ch * cat.naturalWidth / cat.naturalHeight;
        const cx = W * 0.5, base = tall ? H * 0.74 : H, br = Math.sin(t * 1.9);
        g.save(); g.translate(cx, base); g.scale(1 - 0.004 * br, 1 + 0.008 * br);
        g.drawImage(cat, -cw / 2, -ch, cw, ch);
        const q = (t % 4.5) / 0.55;   // блик по клинку
        if (!reduce && q < 1) {
          const x0 = -cw * 0.21, y0 = -ch * 0.688, x1 = cw * 0.49, y1 = -ch * 0.62, bx = x0 + (x1 - x0) * q, by = y0 + (y1 - y0) * q, r = ch * 0.05 * Math.sin(q * Math.PI);
          g.globalCompositeOperation = 'lighter'; g.fillStyle = 'rgba(255,255,255,0.95)'; g.beginPath();
          for (let i = 0; i < 8; i++) { const a = i * Math.PI / 4, rr = i % 2 ? r * 0.18 : r; g.lineTo(bx + Math.cos(a) * rr * 1.4, by + Math.sin(a) * rr); }
          g.closePath(); g.fill(); g.globalCompositeOperation = 'source-over';
        }
        g.restore();
      }
      // красная дымка у ног
      const fog = g.createLinearGradient(0, H * 0.62, 0, H); fog.addColorStop(0, 'rgba(120,10,30,0)'); fog.addColorStop(1, 'rgba(70,6,22,0.85)');
      g.fillStyle = fog; g.fillRect(0, H * 0.62, W, H * 0.38);
      // искры
      g.globalCompositeOperation = 'lighter';
      for (const p of sparks) {
        const y = H - ((p.y + t * p.v) % 1.1) * H * 1.05, x = p.x * W + Math.sin(t * 1.1 + p.ph) * 18, r = p.s * Math.max(1.2, H * 0.0025);
        g.fillStyle = 'rgba(255,' + (120 + ((p.ph * 40) | 0)) + ',60,' + (0.5 + 0.4 * Math.sin(t * 3 + p.ph)) + ')';
        g.fillRect(x, y, r, r);
      }
      g.globalCompositeOperation = 'source-over';
      // сетка кодов за «ИГРАТЬ»
      const fs = Math.max(11, Math.min(18, H * 0.022)), cwid = fs * 2.3, gw = COLS * cwid, gh = ROWS * fs * 1.35;
      if (codes.width !== Math.ceil(gw * dpr) || codes.height !== Math.ceil(gh * dpr)) { codes.width = Math.ceil(gw * dpr); codes.height = Math.ceil(gh * dpr); codeT = -1; }
      if (codeT < 0 || t - codeT > 0.16) {
        codeT = t;
        for (let i = 0; i < 6; i++) { const c = grid[(Math.random() * grid.length) | 0]; c.s = cell(); c.hot = Math.random() < 0.18; }
        cg.setTransform(dpr, 0, 0, dpr, 0, 0); cg.clearRect(0, 0, gw, gh);
        cg.font = '600 ' + fs + 'px Montserrat, sans-serif'; cg.textAlign = 'center'; cg.textBaseline = 'middle';
        grid.forEach((c, i) => {
          const col = i % COLS, row = (i / COLS) | 0, edge = Math.abs(col - (COLS - 1) / 2) / (COLS / 2);
          cg.globalAlpha = Math.max(0.08, 0.6 - edge * 0.55);
          cg.fillStyle = c.hot ? '#ff9a3c' : '#d9c9d6';
          cg.fillText(c.s, col * cwid + cwid / 2, row * fs * 1.35 + fs * 0.7);
        });
        cg.globalAlpha = 1;
      }
      g.drawImage(codes, (W - gw) / 2, (tall ? H * 0.8 : H * 0.97) - gh, gw, gh);
      // виньетка
      const vg = g.createRadialGradient(W / 2, H / 2, Math.min(W, H) * 0.35, W / 2, H / 2, Math.max(W, H) * 0.75);
      vg.addColorStop(0, 'rgba(0,0,0,0)'); vg.addColorStop(1, 'rgba(0,0,0,0.6)');
      g.fillStyle = vg; g.fillRect(0, 0, W, H);
      requestAnimationFrame(frame);
    };
    requestAnimationFrame(frame);
  };

  // ---------------------------------------------------------------- карточка героя
  const FINISHER = {
    pierce: SA.T('Последний удар серии пробивает врагов насквозь.'),
    split3: SA.T('Третья атака раскалывается на три лисьих огня.'),
    shieldBash: SA.T('Третий удар даёт короткую защиту: −40% урона на 1.2 с.'),
    wave: SA.T('Третий удар выпускает пробивающую водную волну.'),
    lunge: SA.T('Последний удар серии — рывок вперёд сквозь врагов.'),
    shockwave: SA.T('Второй тяжёлый удар бьёт ударной волной вокруг.'),
    slowBolt: SA.T('Третий удар — змеиный заряд, замедляющий цель.'),
    curseBolt: SA.T('Третий удар — заряд проклятия (+урон по цели).'),
    toxinBolt: SA.T('Третий удар — ядовитый плевок, яд копится до 3 стаков.'),
  };
  const heroList = (D) => D.heroOrder.filter((id) => D.heroes[id].art);

  P.panelHero = function (heroId) {
    const D = this.D, pr = this.game.profile, list = heroList(D);
    const id = heroId || this.heroView || pr.activeHero;
    this.heroView = id;
    const h = D.heroes[id], owned = pr.ownedHeroes.includes(id), active = pr.activeHero === id;
    const lvl = owned ? PF().heroLevel(pr, id) : 1, st = PF().heroStats(pr, id);
    // шкалы относительно лучших героев
    const all = list.map((k) => PF().heroStats(pr, k));
    const mx = (f) => Math.max(...all.map(f));
    const statRow = (ic, name, val, max, col, txt) => '<div class="hs-stat"><span>' + ic + '</span><span>' + name + '</span><div class="bar2"><div style="width:' + Math.round(100 * val / max) + '%;background:' + col + '"></div></div><b>' + txt + '</b></div>';
    const stars = Math.min(7, Math.ceil(lvl / 5));
    const fin = FINISHER[h.auto.last] || '';
    const el = h.auto.el || D.weapons[h.startWeapon].el, elDef = D.elements[el];
    const left = '<div class="hs-panel hs-left">' +
      '<div class="hs-head"><img src="' + D.sprites[h.sprite].frames.down.src + '"><div><div style="font-weight:700">' + esc(h.name) + '</div><div class="hs-stars">' + '★'.repeat(stars) + '<span class="off">' + '★'.repeat(7 - stars) + '</span> <span class="small">' + SA.T('ур. ') + lvl + '</span></div></div></div>' +
      statRow('❤', SA.T('Здоровье'), st.maxHp, mx((s) => s.maxHp), '#e5383b', st.maxHp) +
      statRow('🛡', SA.T('Броня'), st.armor, mx((s) => s.armor), '#a2a8b3', st.armor) +
      statRow('◆', SA.T('Энергия'), 100, 100, '#3c8de8', 100) +
      statRow('⚔', SA.T('Атака'), st.dmgMul, mx((s) => s.dmgMul), '#ff9a3b', '×' + st.dmgMul.toFixed(2)) +
      statRow('»', SA.T('Скорость'), st.speed, mx((s) => s.speed), '#5fd36a', st.speed) +
      '<div class="hs-boxes">' +
      '<div class="hs-box" data-info="passive"><div class="sq">✦</div>' + SA.T('Пассивка') + '</div>' +
      '<div class="hs-box" data-info="weapon"><div class="sq">' + SA.UIIcons.html(h.startWeapon) + '</div>' + SA.T('Оружие') + '</div>' +
      '<div class="hs-box" data-info="element"><div class="sq" style="color:' + elDef.color + '">●</div>' + SA.T('Стихия') + '</div>' +
      '</div>' +
      '<div class="hs-info" id="hsInfo"><b>' + SA.T('Пассивный навык') + ':</b> ' + fin + '</div>' +
      '<button class="btn hs-path" id="hsTree">★ ' + SA.T('Путь развития (ветки навыков)') + '</button>' +
      '<button class="btn hs-path" id="hsTal">✦ ' + SA.T('Таланты') + (owned ? ' · ' + SA.T('очков: ') + PF().talentPoints(pr, id).free : '') + '</button>' +
      '</div>';
    const sk = (sid, tag, cls, extra) => {
      const s = D.skills[sid]; if (!s) return '';
      const pw = PF().skillPower(pr, sid), cd = s.type === 'ult' ? D.sys.ult.cd : s.cd;
      const lock = s.lvl && !PF().altOpen(pr, id, sid);
      return '<div class="hs-skill ' + (cls || '') + (lock ? ' lock' : '') + '">' + SA.UIIcons.html(sid) + '<div><div class="nm">' + esc(s.name) + '<span class="tg ' + (s.type === 'ult' ? 'u' : '') + '">' + tag + '</span> <span class="rank">' + (lock ? '<i class="uic uic-lock"></i> ' + SA.T('с ур. ') + s.lvl : ['I', 'II', 'III', 'IV'][pw.rank - 1]) + '</span></div><div class="ds">' + esc(s.desc) + '</div>' +
        (cd ? '<div class="cd">' + SA.T('Перезарядка: ') + Math.round(cd * pw.cd) + SA.T(' с') + (s.stamina ? ' · ' + SA.T('энергия ') + s.stamina : '') + '</div>' : '') + (extra || '') + '</div></div>';
    };
    // ульта: врождённая и две альтернативные — выбирается одна
    const curUlt = PF().ultOf(pr, id);
    const ultCard = (u) => {
      const open = !D.skills[u].lvl || PF().altOpen(pr, id, u);
      const btn = !owned || !open ? '' : u === curUlt ? '<div class="cd up">' + SA.T('✓ выбрана') + '</div>' : '<button class="btn sm go" data-ult="' + u + '">' + SA.T('Выбрать ульту') + '</button>';
      return sk(u, SA.T('УЛЬТА'), u === curUlt ? 'use' : '', btn);
    };
    const hits = h.auto.hits.map((x) => Math.round(x * 100) + '%').join(' / ');
    const right = '<div class="hs-panel hs-right">' +
      sk(h.special, SA.T('НАВЫК'), active ? 'use' : '') +
      (h.extra || []).map((x) => sk(x, SA.T('ДОП.'), '')).join('') +
      (h.alt || []).map((x) => sk(x, SA.T('НАВЫК'), '')).join('') +
      [h.ult].concat(h.altUlt || []).map(ultCard).join('') +
      '<div class="small" style="margin:-2px 0 8px">' + SA.T('Навыки героя выбираются для каждого оружия в окне «Снаряжение».') + '</div>' +
      '<div class="hs-skill"><div class="ico" style="display:flex;align-items:center;justify-content:center;font-size:22px">⚔</div><div><div class="nm">' + SA.T('Серия атак') + '</div><div class="ds">' + hits + SA.T(', интервал ') + h.auto.interval + SA.T(' с. ') + esc(h.desc) + '</div></div></div>' +
      '</div>';
    const z = h.currency === 'zcoin', money = z ? pr.zcoin : pr.coins;
    let act;
    if (!owned) act = '<div class="hs-price' + (z ? ' z' : '') + '">' + h.price + (z ? ' zC' : ' ◉') + '</div><button class="btn ' + (z ? 'zc' : 'go') + ' hs-lvbtn" id="hsBuy"' + (money < h.price ? ' disabled' : '') + '>' + SA.T('КУПИТЬ') + '</button>';
    else if (!active) act = '<button class="btn cyan hs-lvbtn" id="hsPick">' + SA.T('ВЫБРАТЬ') + '</button>';
    else act = '<button class="btn cyan hs-lvbtn" disabled>' + SA.T('В ИГРЕ ✓') + '</button>';
    const stage = '<div class="hs-stage"><canvas id="hsCv"></canvas><div class="hs-tip">' + SA.T('Нажмите на героя, чтобы повернуть его') + '</div><div class="hs-act">' + act + '</div></div>';
    const roster = list.map((k) => '<button class="hs-av' + (k === id ? ' on' : '') + (pr.ownedHeroes.includes(k) ? '' : ' lock') + (k === pr.activeHero ? ' cur' : '') + '" data-h="' + k + '" title="' + esc(D.heroes[k].name) + '"><img src="' + D.sprites[D.heroes[k].sprite].frames.down.src + '"></button>').join('');
    const html = '<div class="hs">' +
      '<div class="hs-top"><button class="hs-back" data-close>◀</button><h2>' + esc(h.name.toUpperCase()) + (h.nick ? ' · ' + esc(h.nick) : '') + '</h2><div class="hs-wallet"><span class="g">◉ ' + pr.coins + '</span><span class="z">zC ' + pr.zcoin + '</span></div></div>' +
      left + stage + right +
      '<div class="hs-bottom"><button class="hs-arrow" id="hsPrev">◀</button><div class="hs-roster">' + roster + '</div><button class="hs-arrow" id="hsNext">▶</button>' +
      '<button class="hs-start" id="hsStart"' + (owned ? '' : ' disabled') + '>' + SA.T('СТАРТ ▶') + '</button></div>' +
      '</div>';
    this.setPanel('hero', html, true);
    const box = this.el.panelBox;
    const go = (k) => { SA.Audio.play('click'); this.heroDir = 'down'; this.panelHero(k); };
    const i = list.indexOf(id);
    box.querySelector('#hsPrev').onclick = () => go(list[(i - 1 + list.length) % list.length]);
    box.querySelector('#hsNext').onclick = () => go(list[(i + 1) % list.length]);
    box.querySelectorAll('[data-h]').forEach((b) => b.onclick = () => go(b.dataset.h));
    box.querySelector('#hsTree').onclick = () => { SA.Audio.play('click'); this.panelTree(id); };
    box.querySelector('#hsTal').onclick = () => { SA.Audio.play('click'); this.panelTalents(id); };
    box.querySelectorAll('[data-ult]').forEach((b) => b.onclick = () => {
      const e = PF().setUlt(pr, id, b.dataset.ult);
      if (e) { this.toast(e); return; }
      SA.Audio.play('pick'); this.game.save();
      if (this.world) this.world.refreshPlayerStats();
      this.toast(SA.T('Ульта: ') + D.skills[b.dataset.ult].name); this.panelHero(id);
    });
    const info = box.querySelector('#hsInfo');
    box.querySelectorAll('[data-info]').forEach((b) => b.onclick = () => {
      box.querySelectorAll('[data-info]').forEach((o) => o.classList.toggle('on', o === b));
      SA.Audio.play('click');
      const w = D.weapons[h.startWeapon];
      if (b.dataset.info === 'passive') info.innerHTML = '<b>' + SA.T('Пассивный навык') + ':</b> ' + fin;
      else if (b.dataset.info === 'weapon') info.innerHTML = '<b>' + esc(w.name) + '</b> · ' + esc(D.classes[w.cls].name) + ' · ATK ' + w.atk + '<br>' + SA.T('Стартовое оружие героя. Два оружия на забег выбираются в окне «Снаряжение» (кристалл или Хранитель склада).');
      else info.innerHTML = '<b>' + esc(elDef.name) + '</b>: ' + SA.T('сильна против ') + (elDef.strong.map((k) => D.elements[k].name).join(', ') || '—') + '. ' + esc(D.elementEffects[elDef.effect] || '');
    });
    const buy = box.querySelector('#hsBuy');
    if (buy) buy.onclick = () => {
      const e = PF().buyHero(pr, id);
      if (e) { this.toast(e); SA.Audio.play('hurt'); return; }
      SA.Audio.play('buy'); this.toast(SA.T('Новый герой: ') + h.name);
      this.game.save();
      // на постаменте лобби герой «оживает»
      const n = this.world && this.world.npcs.find((o) => o.heroId === id);
      if (n) { n.locked = false; n.filter = null; n.role = SA.T('Выбрать героя'); this.world.emit('fx', { kind: 'sparkle', x: n.x, y: n.y - 30, color: '#ffd23f' }); }
      this.panelHero(id);
    };
    const pick = () => { pr.activeHero = id; pr.party = (pr.party || []).filter((x) => x !== id); SA.Audio.play('select'); this.heroChanged(false); };
    const pb = box.querySelector('#hsPick');
    if (pb) pb.onclick = pick;
    box.querySelector('#hsStart').onclick = () => { if (!owned) return; if (!active) pick(); else { SA.Audio.play('click'); this.closePanel(); } };
    this.heroStage(box.querySelector('#hsCv'), h);
  };

  // Сцена героя: прожектор, постамент, герой крупно; клик поворачивает (вниз → вправо → вверх → влево).
  P.heroStage = function (cv, h) {
    const g = cv.getContext('2d'), D = this.D, dirs = ['down', 'right', 'up', 'left'];
    this.heroDir = this.heroDir || 'down';
    cv.onclick = () => { this.heroDir = dirs[(dirs.indexOf(this.heroDir) + 1) % 4]; SA.Audio.play('click'); };
    const t0 = performance.now(), locked = !this.game.profile.ownedHeroes.includes(h.id);
    const frame = (now) => {
      if (!cv.isConnected || this.panelOpen !== 'hero') return;
      const dpr = Math.min(2, window.devicePixelRatio || 1), W = cv.clientWidth, H = cv.clientHeight;
      if (!W || !H) { requestAnimationFrame(frame); return; }
      if (cv.width !== Math.round(W * dpr) || cv.height !== Math.round(H * dpr)) { cv.width = Math.round(W * dpr); cv.height = Math.round(H * dpr); }
      g.setTransform(dpr, 0, 0, dpr, 0, 0);
      g.clearRect(0, 0, W, H);
      const t = (now - t0) / 1000, cx = W / 2, base = H * 0.72;
      const beam = g.createLinearGradient(0, 0, 0, base);
      beam.addColorStop(0, 'rgba(255,220,160,0)'); beam.addColorStop(1, 'rgba(255,220,160,0.22)');
      g.fillStyle = beam; g.beginPath(); g.moveTo(cx - 30, 0); g.lineTo(cx + 30, 0); g.lineTo(cx + W * 0.28, base); g.lineTo(cx - W * 0.28, base); g.closePath(); g.fill();
      // постамент
      g.fillStyle = '#2c2838'; g.beginPath(); g.ellipse(cx, base + 10, W * 0.24, 22, 0, 0, U.TAU); g.fill();
      g.fillStyle = '#4a4458'; g.beginPath(); g.ellipse(cx, base, W * 0.24, 20, 0, 0, U.TAU); g.fill();
      g.fillStyle = '#7a7290'; g.beginPath(); g.ellipse(cx, base - 3, W * 0.22, 15, 0, 0, U.TAU); g.fill();
      // красный шарф-вихрь за героем
      g.save(); g.globalAlpha = 0.55;
      for (let i = 0; i < 3; i++) {
        g.strokeStyle = ['#a81b22', '#d42a2f', '#7a1218'][i]; g.lineWidth = 10 - i * 2;
        g.beginPath(); g.ellipse(cx, base - H * 0.28, W * (0.2 + i * 0.05), H * (0.1 + i * 0.03), Math.sin(t * 0.4 + i) * 0.3, t * (0.5 + i * 0.2), t * (0.5 + i * 0.2) + 2.4); g.stroke();
      }
      g.restore();
      const fr = SA.Assets.frame(h.sprite, this.heroDir);
      if (fr) {
        const HH = Math.min(H * 0.6, 300), WW = HH * fr.w / fr.h, bob = Math.sin(t * 2.2) * 3, br = 1 + Math.sin(t * 2.4) * 0.01;
        g.save(); g.translate(cx, base - 4 + bob);
        if (fr.flip) g.scale(-1, 1);
        g.scale(1, br);
        g.imageSmoothingEnabled = false;
        if (locked) g.filter = 'brightness(0.08)';
        g.drawImage(fr.img, -WW * fr.pivot[0], -HH * fr.pivot[1], WW, HH);
        g.restore();
        if (locked) { g.font = '28px "Press Start 2P", monospace'; g.textAlign = 'center'; g.fillStyle = '#fff'; g.fillText('?', cx, base - HH * 0.45); }
      }
      requestAnimationFrame(frame);
    };
    requestAnimationFrame(frame);
  };

  // Смена героя в лобби: лобби пересобирается (герой встаёт с постамента, прежний — на постамент).
  P.heroChanged = function (reopen) {
    const pr = this.game.profile, D = this.D;
    const h = D.heroes[pr.activeHero], w = pr.items.find((i) => i.id === h.startWeapon), cur = PF().itemByUid(pr, pr.equip.weapon);
    if (w && cur && D.heroOrder.some((id) => D.heroes[id].startWeapon === cur.id)) PF().setWeapon(pr, pr.activeSet, w.uid);
    pr.sets.forEach((s) => { s.skill = null; });
    this.game.save();
    const pos = [this.world.player.x, this.world.player.y];
    this.game.startHub();
    this.world.player.x = pos[0]; this.world.player.y = pos[1];
    this.world.emit('fx', { kind: 'sparkle', x: pos[0], y: pos[1] - 26, color: '#3fd6e0' });
    this.toast(SA.T('Вы играете за: ') + h.name);
    if (reopen) this.panelHero(pr.activeHero);
  };

  // ---------------------------------------------------------------- таланты героя
  P.panelTalents = function (heroId) {
    const D = this.D, pr = this.game.profile, h = D.heroes[heroId], owned = pr.ownedHeroes.includes(heroId);
    const pts = PF().talentPoints(pr, heroId), t = (pr.talents && pr.talents[heroId]) || {}, lvl = PF().heroLevel(pr, heroId);
    const cols = Object.keys(D.sys.talentBranches).map((b) => {
      const items = D.sys.talents.filter((x) => x.branch === b).map((x) => {
        const r = t[x.id] || 0, lock = lvl < x.lvl, can = owned && !lock && r < x.max && pts.free > 0;
        return '<div class="tal' + (r ? ' got' : '') + (lock ? ' lock' : '') + '"><div class="tn">' + esc(x.name) + ' <span class="pips">' + '●'.repeat(r) + '<span class="off">' + '●'.repeat(x.max - r) + '</span></span></div>' +
          '<div class="ds">' + esc(x.desc) + (lock ? ' · ' + SA.T('с ур. ') + x.lvl : '') + '</div><button class="btn sm go" data-tal="' + x.id + '"' + (can ? '' : ' disabled') + '>+</button></div>';
      }).join('');
      return '<div class="talcol"><h3>' + esc(D.sys.talentBranches[b]) + '</h3>' + items + '</div>';
    }).join('');
    this.setPanel('talents', '<div class="ph"><div><h2>' + SA.T('Таланты') + ' · ' + esc(h.name) + '</h2><div class="psub">' + SA.T('Свободных очков: ') + '<b>' + pts.free + '</b> / ' + pts.total + SA.T(' · очко за каждый уровень героя') + '</div></div><button class="x" id="talBack">◀</button></div>' +
      (owned ? '' : '<div class="psub">' + SA.T('Купите героя, чтобы изучать таланты') + '</div>') +
      '<div class="talgrid">' + cols + '</div><div class="menu"><button class="btn" id="talReset"' + (pts.spent ? '' : ' disabled') + '>' + SA.T('Сбросить за ') + PF().TALENT_RESET + ' ◉</button></div>', true);
    const box = this.el.panelBox;
    box.querySelector('#talBack').onclick = () => { SA.Audio.play('click'); this.panelHero(heroId); };
    box.querySelectorAll('[data-tal]').forEach((b) => b.onclick = () => {
      const e = PF().learnTalent(pr, heroId, b.dataset.tal);
      if (e) { this.toast(e); SA.Audio.play('hurt'); return; }
      SA.Audio.play('levelup'); this.game.save();
      if (this.world) this.world.refreshPlayerStats();
      this.panelTalents(heroId);
    });
    box.querySelector('#talReset').onclick = () => this.ask(SA.T('Сбросить все таланты героя? Очки вернутся.'), SA.T('Сбросить за ') + PF().TALENT_RESET + ' ◉', () => {
      const e = PF().resetTalents(pr, heroId); if (e) { this.toast(e); this.panelTalents(heroId); return; }
      SA.Audio.play('coin'); this.game.save(); if (this.world) this.world.refreshPlayerStats(); this.panelTalents(heroId);
    }, () => this.panelTalents(heroId));
  };

  // ---------------------------------------------------------------- ветки навыков
  // Дерево навыка: корень (сам навык) внизу, ранги I и II вверх, на ранге III — развилка A / B, сверху — IV.
  // Изученное светится голубым, доступное — золотой рамкой; слева — навыки героя, справа — выбранный узел и цена.
  const BR = { a: SA.T('Радиус +25%'), b: SA.T('Перезарядка −20%') };
  const TREE_W = 600, TREE_H = 520;
  const NODES = [['I', 300, 330, 1], ['II', 300, 230, 2], ['IIIA', 190, 135, 3], ['IIIB', 410, 135, 3], ['IV', 300, 45, 4]];
  const LINKS = [['root', 'I'], ['I', 'II'], ['II', 'IIIA'], ['II', 'IIIB'], ['IIIA', 'IV'], ['IIIB', 'IV']];
  P.treeNodeInfo = function (k) {
    return { I: [SA.T('Ранг I'), SA.T('Основа')], II: [SA.T('Ранг II'), SA.T('+10% силы')], IIIA: [SA.T('Ранг III-A'), BR.a], IIIB: [SA.T('Ранг III-B'), BR.b], IV: [SA.T('Ранг IV'), SA.T('+15% и усиление')] }[k];
  };
  // состояние узла: got — изучен, next — следующий, off — закрыт
  const nodeState = (k, r, branch) => {
    if (k === 'IIIA' || k === 'IIIB') { const b = k === 'IIIA' ? 'a' : 'b'; return r >= 3 ? (branch === b ? 'got' : 'off') : r === 2 ? 'next' : 'off'; }
    const rank = { I: 1, II: 2, IV: 4 }[k];
    return r >= rank ? 'got' : r + 1 === rank ? 'next' : 'off';
  };
  P.panelTree = function (heroId) {
    const D = this.D, pr = this.game.profile, h = D.heroes[heroId], owned = pr.ownedHeroes.includes(heroId);
    let ids = [h.special].concat(h.extra || [], (h.alt || []).filter((s) => PF().altOpen(pr, heroId, s)), [h.ult], (h.altUlt || []).filter((s) => PF().altOpen(pr, heroId, s)));
    if (heroId === pr.activeHero) ids = ids.concat(pr.ownedSkills.filter((s) => !ids.includes(s) && D.skills[s]));
    ids = ids.filter((s) => D.skills[s]);
    const sid = ids.includes(this.treeSkill) ? this.treeSkill : ids[0], s = D.skills[sid];
    const tok = PF().count(pr, 'skill_token'), pw = PF().skillPower(pr, sid), r = pw.rank, cost = PF().skillUpgradeCost(pr, sid);
    const nextKey = r >= 4 ? 'IV' : r === 2 ? 'IIIA' : ['I', 'II', 'IIIA', 'IV'][r];
    const sel = NODES.some((n) => n[0] === this.treeNode) && this.treeSkill === sid ? this.treeNode : nextKey;
    const pos = (k) => (k === 'root' ? [300, 450] : NODES.find((n) => n[0] === k).slice(1, 3));
    const lit = (k) => k === 'root' || nodeState(k, r, pw.branch) === 'got';
    const lines = LINKS.map(([a, b]) => { const [x1, y1] = pos(a), [x2, y2] = pos(b); return '<line x1="' + x1 + '" y1="' + y1 + '" x2="' + x2 + '" y2="' + y2 + '" class="' + (lit(a) && lit(b) ? 'on' : nodeState(b, r, pw.branch) === 'next' && lit(a) ? 'next' : '') + '"/>'; }).join('');
    const pct = (x, y) => 'left:' + (x / TREE_W * 100) + '%;top:' + (y / TREE_H * 100) + '%';
    const nodes = NODES.map(([k, x, y]) => {
      const st = nodeState(k, r, pw.branch), sub = this.treeNodeInfo(k)[1];
      return '<button class="snode ' + st + (k === sel ? ' sel' : '') + '" data-node="' + k + '" style="' + pct(x, y) + '"><b>' + { I: 'I', II: 'II', IIIA: 'III-A', IIIB: 'III-B', IV: 'IV' }[k] + '</b><small>' + sub + '</small></button>';
    }).join('');
    const root = '<div class="sroot" style="' + pct(300, 450) + '">' + SA.UIIcons.html(sid) + '<small>' + esc(s.name) + '</small></div>';
    // правая панель: узел, состояние, цена, кнопки
    const [ntitle, nsub] = this.treeNodeInfo(sel), nst = nodeState(sel, r, pw.branch);
    let act = '';
    if (!owned) act = '<div class="mtext">' + SA.T('Купите героя, чтобы прокачивать его навыки') + '</div>';
    else if (!cost) act = '<div class="mtext up">' + SA.T('Максимальный ранг') + '</div>';
    else {
      const can = tok >= cost.tokens && pr.coins >= cost.coins && PF().count(pr, cost.mat) >= cost.n;
      const row = (name, have, need) => '<div class="mstat"><span>' + name + '</span><b class="' + (have >= need ? 'up' : 'down') + '">' + have + ' / ' + need + '</b></div>';
      act = '<div class="mtt">' + SA.T('Следующий ранг: ') + ['II', 'III', 'IV'][r - 1] + '</div>' + row(SA.T('Жетоны навыка'), tok, cost.tokens) + row(esc(D.materials[cost.mat].name), PF().count(pr, cost.mat), cost.n) + row(SA.T('Монеты'), pr.coins, cost.coins) +
        '<div class="mdet-act">' + (r === 2
          ? '<button class="btn go' + (sel === 'IIIA' ? ' big' : '') + '" data-up="a"' + (can ? '' : ' disabled') + '>III-A</button><button class="btn go' + (sel === 'IIIB' ? ' big' : '') + '" data-up="b"' + (can ? '' : ' disabled') + '>III-B</button>'
          : '<button class="btn big go" data-up=""' + (can ? '' : ' disabled') + '>' + SA.T('Изучить ранг ') + ['II', 'III', 'IV'][r - 1] + '</button>') + '</div>';
    }
    const detail = '<div class="mdet-head">' + SA.UIIcons.html(sid, 'mdi') + '<div><b>' + esc(s.name) + '</b><small>' + (s.type === 'ult' ? SA.T('ульта') : SA.T('навык')) + ' · ' + SA.T('ранг ') + (['I', 'II', 'III', 'IV'][r - 1] || 'I') + (pw.branch ? '-' + pw.branch.toUpperCase() : '') + '</small></div></div>' +
      '<div class="mtext small">' + esc(s.desc || '') + '</div>' +
      '<div class="snodeinfo ' + nst + '"><b>' + ntitle + '</b><span>' + nsub + '</span><small>' + (nst === 'got' ? SA.T('Изучено') : nst === 'next' ? SA.T('Можно изучить') : SA.T('Сначала предыдущий ранг')) + '</small></div>' + act;
    this.setPanel('tree', '<div class="mset mshop stree-win">' +
      '<div class="mset-top"><button class="mback" id="treeBack" title="' + SA.T('Назад') + '">←</button><h2>' + SA.T('Путь развития') + ' · ' + esc(h.name) + '</h2><span class="mset-info">' + SA.T('Жетоны навыка: ') + '<b>' + tok + '</b></span></div>' +
      '<div class="mset-main"><nav class="mset-nav">' + ids.map((k) => '<button class="' + (k === sid ? 'on' : '') + '" data-sk="' + k + '">' + SA.UIIcons.html(k, 'navi') + esc(D.skills[k].name) + '</button>').join('') + '</nav>' +
      '<div class="stree-area"><div class="stree"><svg viewBox="0 0 ' + TREE_W + ' ' + TREE_H + '" preserveAspectRatio="none">' + lines + '</svg>' + root + nodes + '</div></div>' +
      '<div class="mshop-detail">' + detail + '</div></div>' +
      '<div class="mset-foot"><span class="mtext small">' + SA.T('Жетоны навыка дают боссы, награды и Бездна. На ранге III выберите ветку.') + '</span></div></div>', true);
    const box = this.el.panelBox;
    box.querySelector('#treeBack').onclick = () => { SA.Audio.play('click'); this.panelHero(heroId); };
    box.querySelectorAll('[data-sk]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.treeSkill = b.dataset.sk; this.treeNode = null; this.panelTree(heroId); });
    box.querySelectorAll('[data-node]').forEach((b) => b.onclick = () => { SA.Audio.play('click'); this.treeSkill = sid; this.treeNode = b.dataset.node; this.panelTree(heroId); });
    box.querySelectorAll('[data-up]').forEach((b) => b.onclick = () => {
      const e = PF().upgradeSkill(pr, sid, b.dataset.up || undefined);
      if (e) { this.toast(e); SA.Audio.play('hurt'); return; }
      SA.Audio.play('levelup'); this.toast(SA.T('Навык улучшен!')); this.game.save();
      if (this.world) this.world.refreshPlayerStats();
      this.treeNode = null;
      this.panelTree(heroId);
    });
  };

  // ---------------------------------------------------------------- оружейный автомат
  P.panelVending = function (st) {
    const D = this.D, pr = this.game.profile;
    if (!st || !st.stock) return;
    const slots = st.stock.map((it, i) => {
      const def = PF().itemDef(it.id), w = it.kind === 'weapon';
      const rc = (w || it.kind === 'armor') && D.rarity[def.rarity] ? D.rarity[def.rarity].color : '#fff';
      let sub = '';
      if (w) { const A = PF().archOf({ id: it.id, arch: it.roll && it.roll.arch }); sub = esc(D.classes[def.cls].name) + ' · ' + esc(D.elements[def.el].name) + ' · ATK ' + def.atk + '<br><span class="arch">' + esc(A.name) + '</span>' + this.extrasText(it.roll); }
      else if (it.kind === 'armor') sub = SA.T('Защита ') + def.def + (def.slot === 'head' ? SA.T(' · шлем') : SA.T(' · доспех'));
      else sub = esc(def.desc || '') + (it.n > 1 ? ' ×' + it.n : '');
      return '<div class="vslot' + (it.sold ? ' sold' : '') + '" data-sold="' + SA.T('ПРОДАНО') + '">' + SA.UIIcons.html(it.id) + '<div class="vn" style="color:' + rc + '">' + esc(def.name) + '</div><div class="vs">' + sub + '</div>' +
        '<button class="btn sm go" data-buy="' + i + '"' + (it.sold || pr.coins < it.price ? ' disabled' : '') + '>' + it.price + ' ◉</button></div>';
    }).join('');
    this.setPanel('vending', '<div class="ph"><div><h2>' + (st.title || SA.T('Оружейный автомат')) + '</h2><div class="psub">' + SA.T('Монеты: ') + '<b class="gold">' + pr.coins + ' ◉</b> · ' + (st.sub || SA.T('оружие выпадет на пол — подберите его кнопкой атаки')) + '</div></div><button class="x" data-close>✕</button></div>' +
      '<div class="vmach"><div class="vscreen"><div class="vgrid">' + slots + '</div></div></div>', true);
    const box = this.el.panelBox;
    box.querySelectorAll('[data-buy]').forEach((b) => b.onclick = () => {
      const idx = +b.dataset.buy, it = st.stock[idx];
      const e = SA.Stations.buy(pr, st, idx, this.world);
      if (e) { this.toast(e); SA.Audio.play('hurt'); return; }
      SA.Audio.play('vend'); st.pop = 1;
      if (this.world) this.world.emit('fx', { kind: 'sparkle', x: st.x, y: st.y - 20, color: '#ffd23f' });
      this.toast(SA.T('Куплено: ') + PF().itemDef(it.id).name);
      this.game.save();
      if (it.kind === 'weapon' || it.kind === 'armor' || it.kind === 'pickup') this.closePanel(); else this.panelVending(st);
    });
  };

  // ---------------------------------------------------------------- переплавильня
  // Подошёл и нажал атаку — оружие из рук уже в печи; выбор: фрагменты или оружие получше. Закрыть — забрать обратно.
  P.panelForge = function (st) {
    const D = this.D, pr = this.game.profile, w = this.world;
    if (!st) return;
    const err = SA.Stations.load(pr, st);
    if (err) { this.toast(err); SA.Audio.play('hurt'); return; }
    if (w) w.refreshPlayerStats();
    const inst = PF().itemByUid(pr, st.held), def = D.weapons[inst.id], rc = D.rarity[def.rarity].color;
    const g = SA.Stations.meltGain(inst), up = SA.Stations.upgradeInfo(pr, st);
    const upTxt = up.same ? esc(def.name) + ' <b class="plus">+' + up.plus + '</b>' : '<b style="color:' + D.rarity[up.rarity].color + '">' + esc(D.rarity[up.rarity].name) + '</b> ' + SA.T('оружие этажа ') + up.floor;
    this.setPanel('forge', '<div class="ph"><div><h2>' + SA.T('Переплавильня') + '</h2><div class="psub">' + SA.T('Оружие в печи. Что из него сделать? Закройте окно, чтобы забрать его обратно.') + '</div></div><button class="x" data-close>✕</button></div>' +
      '<div class="forge2"><div class="furnace" id="furnace"><div class="fire">🔥</div><div class="fheld">' + SA.UIIcons.html(inst.id) + '<div class="fn" style="color:' + rc + '">' + esc(def.name) + (inst.plus ? ' +' + inst.plus : '') + '</div><div class="small">' + esc(D.rarity[def.rarity].name) + ' · ' + esc(D.classes[def.cls].name) + '</div></div></div>' +
      '<div class="fchoice"><button class="btn big" id="fMelt">' + SA.T('На фрагменты') + '<span class="small">' + esc(D.materials[g.mat].name) + ' ×' + g.n + ' + ' + g.coins + ' ◉</span></button>' +
      '<button class="btn big go" id="fUp">' + SA.T('Оружие получше') + '<span class="small">' + upTxt + (up.temp ? SA.T(' (находка до выхода)') : '') + '</span></button></div></div>');
    const box = this.el.panelBox;
    // закрыли без выбора — оружие возвращается в руки
    this.onPanelClose = () => { SA.Stations.unload(pr, st); if (w) w.refreshPlayerStats(); };
    const done = () => { this.onPanelClose = null; st.heat = 1; if (w) { w.emit('shake', { power: 2 }); w.refreshPlayerStats(); } this.game.save(); };
    box.querySelector('#fMelt').onclick = () => {
      const r = SA.Stations.melt(pr, st);
      if (r.err) { this.toast(r.err); return; }
      done(); SA.Audio.play('melt');
      this.toast(SA.T('Фрагменты: ') + D.materials[r.gain.mat].name + ' ×' + r.gain.n + ' +' + r.gain.coins + ' ◉');
      this.closePanel();
    };
    box.querySelector('#fUp').onclick = () => {
      const r = SA.Stations.upgrade(pr, st, w ? w.rng : null);
      if (r.err) { this.toast(r.err); SA.Audio.play('hurt'); return; }
      done(); SA.Audio.play('forge');
      const nd = D.weapons[r.id];
      this.toast(SA.T('Выковано: ') + nd.name + (r.inst.plus ? ' +' + r.inst.plus : '') + ' (' + D.rarity[nd.rarity].name + ')');
      setTimeout(() => SA.Audio.play('rare'), 380);
      this.closePanel();
    };
  };

  // ---------------------------------------------------------------- мини-карта комнат
  const baseMinimap = P.drawMinimap;
  P.drawMinimap = function () {
    const w = this.world;
    if (w && w.kind === 'hub') return hubMinimap.call(this, w);
    if (!w || !w.dungeon || !w.dungeon.map) return baseMinimap.call(this);
    const cv = this.el.mini, g = cv.getContext('2d'), big = cv.classList.contains('big');
    const want = big ? [560, 380] : [220, 150];
    if (cv.width !== want[0]) { cv.width = want[0]; cv.height = want[1]; }
    const W = cv.width, H = cv.height, dg = w.dungeon, rooms = dg.map, t = performance.now() / 1000;
    g.clearRect(0, 0, W, H);
    const byId = {}; for (const r of rooms) byId[r.id] = r;
    // на карте — только посещённые комнаты (тайник — после пролома); к неизвестным соседям ведут обрывки коридоров
    const known = (r) => (r.type !== 'secret' || r.revealed) && r.visited;
    const vis = rooms.filter(known);
    const cur = dg.current || rooms.find((r) => r.type === 'start');
    // масштаб: маленькая — вокруг текущей комнаты, большая — вся известная карта
    let cs, ox, oy;
    if (big) {
      const xs = vis.map((r) => r.gx), ys = vis.map((r) => r.gy);
      const x0 = Math.min(...xs), x1 = Math.max(...xs), y0 = Math.min(...ys), y1 = Math.max(...ys);
      cs = Math.min((W - 40) / (x1 - x0 + 1), (H - 40) / (y1 - y0 + 1), 70);
      ox = W / 2 - (x0 + x1) / 2 * cs; oy = H / 2 - (y0 + y1) / 2 * cs;
    } else { cs = 34; ox = W / 2 - cur.gx * cs; oy = H / 2 - cur.gy * cs; }
    const S = (r) => Math.round(cs * (r.type === 'boss' ? 0.62 : r.type === 'combat' ? 0.5 : 0.42));
    const C = (r) => [Math.round(ox + r.gx * cs), Math.round(oy + r.gy * cs)];
    // коридоры
    g.fillStyle = '#9aa0ae';
    for (const r of vis) for (const l of r.links) {
      const o = byId[l]; if (!o || (o.type === 'secret' && !o.revealed)) continue;
      if (known(o) && o.id < r.id) continue;
      const [ax, ay] = C(r), th = Math.max(3, Math.round(cs * 0.12));
      let [bx, by] = C(o);
      if (!known(o)) { bx = ax + (bx - ax) * 0.5; by = ay + (by - ay) * 0.5; }   // в неизвестность — половина коридора
      if (ay === by) g.fillRect(Math.min(ax, bx), ay - th / 2, Math.abs(bx - ax), th); else g.fillRect(ax - th / 2, Math.min(ay, by), th, Math.abs(by - ay));
    }
    // комнаты
    const comb = {}; for (const r of dg.all) comb[r.id] = r;
    for (const r of vis) {
      const [x, y] = C(r), s = S(r), c = comb[r.id];
      let fill = r.visited ? '#b7bcc8' : '#4b505e';
      if (r === cur) fill = '#ffffff';
      if (c && c.active) fill = c.boss ? '#ff5050' : '#ff9a6a';
      g.fillStyle = '#000'; g.fillRect(x - s / 2 - 2, y - s / 2 - 2, s + 4, s + 4);
      g.fillStyle = fill; g.fillRect(x - s / 2, y - s / 2, s, s);
      if (c && c.active) { g.strokeStyle = 'rgba(255,80,80,' + (0.5 + Math.sin(t * 6) * 0.4) + ')'; g.lineWidth = 2; g.strokeRect(x - s / 2 - 3, y - s / 2 - 3, s + 6, s + 6); }
      icon(g, r, c, x, y, s, dg, t);
      if (STATION_ROOMS.includes(r.type)) {   // печь, автомат, статуя, лавка, событие… — жёлтый «!»
        g.font = 'bold ' + Math.max(10, Math.round(s * 0.6)) + 'px sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle';
        g.lineWidth = 3; g.strokeStyle = '#1a1228'; g.fillStyle = '#ffcf4a';
        g.strokeText('!', x + s / 2, y - s / 2); g.fillText('!', x + s / 2, y - s / 2);
      }
    }
    // герой в своей комнате
    if (cur) {
      const [x, y] = C(cur), s = S(cur), p = w.player;
      const fx = (p.x - cur.rect[0]) / (cur.rect[2] - cur.rect[0]), fy = (p.y - cur.rect[1]) / (cur.rect[3] - cur.rect[1]);
      if (fx >= 0 && fx <= 1 && fy >= 0 && fy <= 1) { g.fillStyle = '#3fd6e0'; g.fillRect(Math.round(x - s / 2 + fx * s) - 2, Math.round(y - s / 2 + fy * s) - 2, 4, 4); }
    }
  };
  // Мини-карта лобби и города: план, NPC, ворота и цели задания (мигают); цель в другой сцене — подпись у ворот.
  function hubMinimap(w) {
    const cv = this.el.mini, g = cv.getContext('2d'), big = cv.classList.contains('big'), nav = w.nav;
    const want = big ? [560, 380] : [220, 150];
    if (cv.width !== want[0]) { cv.width = want[0]; cv.height = want[1]; }
    const W = cv.width, H = cv.height, t = performance.now() / 1000;
    g.clearRect(0, 0, W, H);
    const k = Math.min(W / nav.pxW, H / nav.pxH), ox = (W - nav.pxW * k) / 2, oy = (H - nav.pxH * k) / 2;
    g.imageSmoothingEnabled = false;
    if (this.miniBase) g.drawImage(this.miniBase, ox, oy, nav.pxW * k, nav.pxH * k);
    const X = (x) => ox + x * k, Y = (y) => oy + y * k;
    for (const n of w.npcs) {
      if (n.door) { g.fillStyle = '#5fd3ff'; g.fillRect(X(n.x) - 4, Y(n.y) - 4, 8, 8); continue; }
      g.fillStyle = n.crystal ? '#5fd3ff' : n.pedestal ? (n.locked ? '#555' : '#bfe9ff') : '#ffe27a';
      g.fillRect(X(n.x) - 2, Y(n.y) - 2, 4, 4);
    }
    const tg = SA.Quests.targets ? SA.Quests.targets(w, w.profile) : { here: [], other: [] };
    const pulse = 3 + Math.sin(t * 6) * 1.5;
    for (const o of w.props) if (o.quest) {
      g.fillStyle = '#ffd23f'; g.beginPath(); g.arc(X(o.x), Y(o.y), pulse + 2, 0, U.TAU); g.fill();
      g.strokeStyle = '#000'; g.lineWidth = 1; g.stroke();
    }
    if (!tg.here.length && tg.other.length) {
      const d = w.npcs.find((n) => n.door);
      if (d) {
        g.strokeStyle = '#ffd23f'; g.lineWidth = 2; g.beginPath(); g.arc(X(d.x), Y(d.y), pulse + 6, 0, U.TAU); g.stroke();
        g.font = '600 10px "Montserrat", sans-serif'; g.textAlign = 'center'; g.fillStyle = '#ffe7a8';
        g.fillText(tg.other[0].scene === 'town' ? SA.T('в город') : SA.T('в лобби'), X(d.x), Math.max(12, Y(d.y) - 10));
      }
    }
    g.fillStyle = '#fff'; g.strokeStyle = '#000'; g.lineWidth = 1;
    g.beginPath(); g.arc(X(w.player.x), Y(w.player.y), 3.5, 0, U.TAU); g.fill(); g.stroke();
  }

  // Значки комнат мини-карты: выход, автомат, печь, тайник, босс.
  const STATION_ROOMS = ['shop', 'forge', 'statue', 'merchant', 'trial', 'camp', 'stable', 'event'];
  function icon(g, r, c, x, y, s, dg, t) {
    const k = Math.max(1, Math.round(s / 12));
    const px = (dx, dy, w, h, col) => { g.fillStyle = col; g.fillRect(x + dx * k, y + dy * k, w * k, h * k); };
    switch (r.type) {
      case 'start': px(-1, -3, 2, 1, '#2bd36b'); px(-2, -2, 4, 1, '#2bd36b'); px(-3, -1, 6, 1, '#2bd36b'); px(-1, 0, 2, 3, '#2bd36b'); break;
      case 'shop': px(-2, -3, 4, 6, '#2c3e6b'); px(-1, -2, 2, 2, '#5fd3ff'); px(-1, 1, 2, 1, '#ffd23f'); break;
      case 'forge': px(-3, 0, 6, 2, '#77727f'); px(-2, -1, 4, 1, '#77727f'); px(-1, -3, 2, 2, '#ff8a3b'); px(0, -4, 1, 1, '#ffd23f'); break;
      case 'chest': px(-3, -2, 6, 4, '#a35a2a'); px(-3, -2, 6, 1, '#ffd23f'); px(-1, -1, 2, 2, '#ffd23f'); break;
      case 'statue': px(-1, -4, 2, 2, '#f0ead8'); px(-2, -2, 4, 5, '#d8d2c0'); px(-2, -5, 4, 1, '#ffd76a'); break;
      case 'merchant': px(-3, -3, 6, 2, '#c0403a'); px(-3, -1, 6, 3, '#7a4a24'); px(-1, -1, 2, 1, '#ffd23f'); break;
      case 'trial': px(-1, -4, 2, 6, '#ff5a8a'); px(-3, -2, 6, 2, '#ff5a8a'); px(-1, 3, 2, 1, '#ff5a8a'); break;
      case 'secret': px(-3, -2, 6, 4, '#6a3aa0'); px(-3, -2, 6, 1, '#ffd23f'); px(-1, -1, 2, 2, '#ffd23f'); break;
      case 'camp': px(-3, 1, 6, 2, '#c8984a'); px(-2, -1, 4, 2, '#c8984a'); px(-1, -3, 2, 2, '#c8984a'); px(0, -5, 1, 2, '#d84040'); break;
      case 'stable': px(-3, -3, 1, 5, '#c8c8d0'); px(2, -3, 1, 5, '#c8c8d0'); px(-2, 2, 4, 1, '#c8c8d0'); px(-3, -4, 1, 1, '#ffd23f'); px(2, -4, 1, 1, '#ffd23f'); break;
      case 'event': px(-2, -4, 4, 1, '#9fe3ff'); px(1, -3, 1, 2, '#9fe3ff'); px(-1, -1, 2, 2, '#9fe3ff'); px(-1, 2, 2, 1, '#9fe3ff'); break;
      case 'boss': {
        const sealed = dg.sealed && dg.sealed();
        px(-2, -3, 4, 3, '#fff'); px(-3, -2, 6, 2, '#fff'); px(-2, -2, 1, 1, '#000'); px(1, -2, 1, 1, '#000'); px(-1, 0, 2, 2, '#fff');
        if (sealed) { g.strokeStyle = '#ff4040'; g.lineWidth = 2; g.strokeRect(x - s / 2 + 1, y - s / 2 + 1, s - 2, s - 2); }
        break;
      }
      case 'combat':
        if (c && c.cleared) px(-1, -1, 2, 2, '#2bd36b');
        else if (r.visited || (c && !c.cleared)) px(-1, -2, 1, 3, '#ffd23f'), px(-1, 2, 1, 1, '#ffd23f');
        break;
    }
  }
})();
