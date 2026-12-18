// Синтезированные звуки (WebAudio) — без внешних файлов: свой звук у каждого вида атаки,
// нарастающий тон заряда, броня, автомат, печь, интерфейс. Музыка — mp3 из assets/music.
SA.Audio = (function () {
  let ctx = null, master = null, vol = 0.6;
  function ensure() {
    if (ctx) return true;
    try {
      ctx = new (window.AudioContext || window.webkitAudioContext)();
      master = ctx.createGain(); master.gain.value = vol * 0.35; master.connect(ctx.destination);
      return true;
    } catch (e) { return false; }
  }
  function setVolume(v) { vol = v; if (master) master.gain.value = v * 0.35; }

  // Музыка: файлы assets/music/<имя>.mp3, смена с плавным переходом.
  let track = null, trackName = null, musicVol = 0.5, fadeT = null, suspended = false;
  function fadeTo(a, target, ms, done) {
    const from = a.volume, t0 = performance.now();
    const id = setInterval(() => {
      const k = Math.min(1, (performance.now() - t0) / ms);
      a.volume = Math.max(0, Math.min(1, from + (target - from) * k));
      if (k >= 1) { clearInterval(id); if (done) done(); }
    }, 40);
    return id;
  }
  function music(name) {
    if (name === trackName) return;
    trackName = name;
    const old = track;
    if (old) fadeTo(old, 0, 700, () => old.pause());
    track = null;
    if (!name) return;
    const a = new Audio('assets/music/' + name + '.mp3');
    a.loop = true; a.volume = 0;
    // нет файла (например, боевой темы босса этажа) — общая тема босса
    a.onerror = () => { if (track === a && name !== 'boss' && /b$/.test(name)) { trackName = null; music('boss'); } };
    if (!suspended) a.play().catch(() => { /* автозапуск запрещён до первого нажатия */ });
    track = a;
    clearInterval(fadeT);
    fadeT = fadeTo(a, musicVol, 900);
  }
  function setMusicVolume(v) { musicVol = v; clearInterval(fadeT); if (track) track.volume = v; }
  // Браузер (и WebView в приложении) не дал запустить трек без нажатия — запускаем при первом же нажатии или клавише.
  function kick() { if (track && track.paused && !suspended) track.play().catch(() => {}); }
  if (typeof document !== 'undefined') for (const ev of ['pointerdown', 'touchstart', 'keydown']) document.addEventListener(ev, kick, true);
  // Игра свёрнута: музыка на паузе, синтез остановлен (иначе в Android-приложении музыка играет в фоне); при возврате — дальше.
  function suspend() {
    suspended = true;
    if (track) track.pause();
    if (ctx && ctx.state === 'running') Promise.resolve(ctx.suspend()).catch(() => {});
  }
  function resume() {
    if (!suspended) return;
    suspended = false;
    if (track) track.play().catch(() => {});
    if (ctx && ctx.state === 'suspended') Promise.resolve(ctx.resume()).catch(() => {});
  }

  // ---------- кирпичики ----------
  function tone(freq, dur, type, slide, gain, delay) {
    const t = ctx.currentTime + (delay || 0);
    const o = ctx.createOscillator(), g = ctx.createGain();
    o.type = type || 'square'; o.frequency.setValueAtTime(freq, t);
    if (slide) o.frequency.exponentialRampToValueAtTime(Math.max(30, freq * slide), t + dur);
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(gain || 0.3, t + 0.005); g.gain.exponentialRampToValueAtTime(0.001, t + dur);
    o.connect(g); g.connect(master); o.start(t); o.stop(t + dur + 0.02);
  }
  let noiseBuf = null;
  function buf() {
    if (noiseBuf) return noiseBuf;
    const n = ctx.sampleRate * 1.5; noiseBuf = ctx.createBuffer(1, n, ctx.sampleRate);
    const d = noiseBuf.getChannelData(0); for (let i = 0; i < n; i++) d[i] = Math.random() * 2 - 1;
    return noiseBuf;
  }
  // Шум через фильтр с проходом частоты: свист клинка (bandpass), грохот (lowpass), шипение (highpass).
  function noise(dur, gain, type, f0, f1, q, delay) {
    const t = ctx.currentTime + (delay || 0);
    const s = ctx.createBufferSource(); s.buffer = buf();
    const f = ctx.createBiquadFilter(); f.type = type || 'bandpass'; f.Q.value = q || 1.2;
    f.frequency.setValueAtTime(f0 || 1000, t); if (f1) f.frequency.exponentialRampToValueAtTime(f1, t + dur);
    const g = ctx.createGain();
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(gain || 0.25, t + Math.min(0.03, dur * 0.3)); g.gain.exponentialRampToValueAtTime(0.001, t + dur);
    s.connect(f); f.connect(g); g.connect(master); s.start(t, Math.random() * 0.5); s.stop(t + dur + 0.02);
  }
  const whoosh = (dur, f0, f1, gain, delay) => noise(dur, gain || 0.3, 'bandpass', f0, f1, 1.4, delay);
  const boom = (gain, delay) => { tone(95, 0.35, 'sine', 0.4, gain || 0.45, delay); noise(0.35, (gain || 0.45) * 0.6, 'lowpass', 400, 80, 0.7, delay); };
  const metal = (f, gain, delay) => { for (const m of [1, 2.76, 5.4]) tone(f * m, 0.25 / m + 0.05, 'square', 0.98, (gain || 0.1) / m, delay); };
  const pluck = (f, gain, delay) => { tone(f, 0.16, 'triangle', 0.55, gain || 0.22, delay); noise(0.03, 0.12, 'highpass', 3000, 0, 0.7, delay); };

  // Нарастающий тон заряда: звучит, пока удерживается атака.
  let chargeOsc = null;
  function chargeStart() {
    chargeStop();
    const t = ctx.currentTime, o = ctx.createOscillator(), o2 = ctx.createOscillator(), g = ctx.createGain();
    o.type = 'sawtooth'; o2.type = 'sine';
    o.frequency.setValueAtTime(140, t); o.frequency.exponentialRampToValueAtTime(520, t + 0.7);
    o2.frequency.setValueAtTime(280, t); o2.frequency.exponentialRampToValueAtTime(1040, t + 0.7);
    const f = ctx.createBiquadFilter(); f.type = 'lowpass'; f.frequency.setValueAtTime(600, t); f.frequency.exponentialRampToValueAtTime(2600, t + 0.7);
    g.gain.setValueAtTime(0.0001, t); g.gain.exponentialRampToValueAtTime(0.09, t + 0.12);
    o.connect(f); o2.connect(f); f.connect(g); g.connect(master); o.start(t); o2.start(t);
    chargeOsc = { o, o2, g };
  }
  function chargeStop() {
    if (!chargeOsc) return;
    const c = chargeOsc, t = ctx.currentTime;
    c.g.gain.cancelScheduledValues(t); c.g.gain.setValueAtTime(Math.max(0.0001, c.g.gain.value), t); c.g.gain.exponentialRampToValueAtTime(0.0001, t + 0.06);
    c.o.stop(t + 0.08); c.o2.stop(t + 0.08);
    chargeOsc = null;
  }

  const last = {};
  function play(name) {
    if (!vol || !ensure()) return;
    const now = performance.now();
    if (last[name] && now - last[name] < 45) return;
    last[name] = now;
    switch (name) {
      // ---- атаки оружием: у каждого вида — свой звук ----
      // стихия оружия — тихий слой поверх звука удара
      case 'el_fire': noise(0.28, 0.16, 'bandpass', 500, 2600, 0.9); for (let i = 0; i < 4; i++) noise(0.02, 0.1, 'highpass', 3000, 0, 0.7, 0.04 + i * 0.05); break;
      case 'el_water': noise(0.22, 0.15, 'bandpass', 2200, 500, 1.2); tone(500, 0.12, 'sine', 2.2, 0.06, 0.05); break;
      case 'el_nature': noise(0.16, 0.1, 'bandpass', 3200, 1600, 1.6); noise(0.14, 0.08, 'bandpass', 2600, 1400, 1.6, 0.08); break;
      case 'el_lightning': tone(1900, 0.07, 'sawtooth', 0.35, 0.06); noise(0.1, 0.12, 'highpass', 5000, 2000, 0.8, 0.01); tone(2600, 0.05, 'square', 0.5, 0.03, 0.05); break;
      case 'el_light': tone(1568, 0.18, 'sine', 1.02, 0.06); tone(2093, 0.16, 'sine', 1.02, 0.05, 0.04); break;
      case 'el_dark': noise(0.3, 0.14, 'lowpass', 500, 140, 0.8); tone(110, 0.25, 'sine', 0.7, 0.08); break;
      case 'el_fey': tone(2637, 0.08, 'triangle', 1, 0.05); tone(3136, 0.08, 'triangle', 1, 0.04, 0.05); tone(3520, 0.1, 'triangle', 1, 0.03, 0.1); break;
      case 'el_demonic': tone(70, 0.3, 'sawtooth', 0.8, 0.07); noise(0.25, 0.12, 'lowpass', 900, 200, 0.8); break;
      case 'el_angelic': [880, 1109, 1319].forEach((f, i) => tone(f, 0.32, 'sine', 1.01, 0.035, i * 0.02)); break;
      case 'el_dragon': noise(0.32, 0.15, 'bandpass', 400, 140, 1); tone(90, 0.3, 'sawtooth', 0.85, 0.05); break;
      case 'el_curse': tone(440, 0.3, 'triangle', 0.7, 0.05); tone(466, 0.3, 'triangle', 0.7, 0.04); break;
      case 'el_toxin': [300, 520, 760].forEach((f, i) => tone(f, 0.06, 'sine', 2, 0.05, i * 0.05)); break;
      case 'atk_slash': whoosh(0.13, 900, 3800, 0.32); break;
      case 'atk_spin': whoosh(0.32, 700, 2600, 0.3); whoosh(0.2, 1800, 4200, 0.18, 0.12); break;
      case 'atk_flurry': whoosh(0.07, 2200, 5200, 0.25); whoosh(0.07, 2600, 5600, 0.22, 0.06); break;
      case 'atk_smash': whoosh(0.18, 500, 1500, 0.32); tone(120, 0.12, 'sine', 0.5, 0.3, 0.12); break;
      case 'atk_heavy': whoosh(0.26, 380, 1300, 0.34); boom(0.4, 0.2); break;
      case 'atk_overhead': whoosh(0.3, 300, 1200, 0.36); boom(0.55, 0.22); noise(0.25, 0.2, 'lowpass', 900, 120, 0.7, 0.24); break;
      case 'atk_ground': boom(0.6); noise(0.4, 0.25, 'lowpass', 700, 90, 0.7, 0.05); break;
      case 'atk_stab': case 'atk_thrust': whoosh(0.07, 2500, 6000, 0.3); tone(900, 0.04, 'square', 0.7, 0.06); break;
      case 'atk_longstab': whoosh(0.14, 1800, 6000, 0.32); metal(1400, 0.08, 0.06); break;
      case 'atk_throw': whoosh(0.16, 2400, 900, 0.26); tone(1300, 0.22, 'sine', 0.7, 0.06, 0.02); break;
      case 'atk_javelin': whoosh(0.24, 1600, 600, 0.32); tone(900, 0.3, 'sine', 0.6, 0.07, 0.03); break;
      case 'atk_shoot': pluck(190, 0.24); whoosh(0.1, 3000, 1500, 0.12, 0.02); break;
      case 'atk_fan': pluck(220, 0.2); pluck(260, 0.16, 0.03); pluck(200, 0.14, 0.06); break;
      case 'atk_burst': pluck(240, 0.2); pluck(250, 0.18, 0.11); pluck(260, 0.18, 0.22); break;
      case 'atk_pierce': pluck(150, 0.3); tone(1900, 0.32, 'sine', 0.3, 0.1, 0.01); whoosh(0.2, 4000, 1200, 0.18); break;
      case 'atk_cast': [660, 880, 1320].forEach((f, i) => tone(f, 0.14, 'sine', 1.3, 0.1, i * 0.035)); break;
      // ---- разрушаемые предметы и сферы ----
      case 'crate': noise(0.16, 0.18, 'bandpass', 900, 300, 1.1); for (let i = 0; i < 3; i++) noise(0.03, 0.08, 'highpass', 2500, 0, 0.8, 0.03 + i * 0.04); tone(140, 0.1, 'triangle', 0.6, 0.08); break;
      case 'pot': tone(1800, 0.06, 'triangle', 0.7, 0.07); noise(0.12, 0.12, 'highpass', 3000, 1500, 1.2); for (let i = 0; i < 3; i++) tone(2400 + i * 600, 0.04, 'sine', 0.8, 0.04, 0.03 + i * 0.035); break;
      case 'e_roar': tone(150, 0.4, 'sawtooth', 0.6, 0.07); noise(0.35, 0.08, 'bandpass', 500, 250, 1.2); break;
      case 'rumble': noise(0.9, 0.3, 'lowpass', 600, 60, 0.7); tone(55, 0.8, 'sine', 0.7, 0.2); for (let i = 0; i < 5; i++) noise(0.05, 0.08, 'bandpass', 900, 400, 1, 0.1 + i * 0.12); break;
      case 'spike': tone(1400, 0.05, 'square', 0.5, 0.04); noise(0.07, 0.07, 'highpass', 3500, 2000, 1); break;
      case 'flame': noise(0.6, 0.12, 'bandpass', 400, 1600, 0.8); noise(0.4, 0.06, 'highpass', 2500, 4000, 0.6, 0.05); break;
      case 'fuse': noise(0.45, 0.05, 'highpass', 4000, 6000, 0.6); break;
      case 'steam': noise(0.55, 0.09, 'highpass', 2600, 5200, 0.5); noise(0.3, 0.05, 'bandpass', 1400, 900, 0.8, 0.04); break;   // огонь встретил воду
      case 'zap': tone(1700, 0.08, 'sawtooth', 0.35, 0.07); noise(0.16, 0.13, 'highpass', 4800, 2600, 0.8, 0.01); tone(2500, 0.06, 'square', 0.45, 0.04, 0.05); break;   // ток по воде
      case 'boom': noise(0.6, 0.35, 'lowpass', 1200, 80, 0.7); tone(70, 0.5, 'sine', 0.4, 0.3); noise(0.25, 0.15, 'bandpass', 2000, 400, 1, 0.02); break;
      case 'orb': tone(880, 0.08, 'sine', 1.5, 0.05); tone(1320, 0.08, 'sine', 1.3, 0.04, 0.04); break;
      case 'orbh': tone(660, 0.12, 'sine', 1.4, 0.06); tone(990, 0.12, 'sine', 1.2, 0.05, 0.05); break;
      // ---- приёмы врагов: тише и ниже, чем у героя ----
      case 'e_shot': tone(520, 0.08, 'square', 0.6, 0.03); noise(0.06, 0.035, 'bandpass', 1800, 900, 1.2); break;
      case 'e_snipe': tone(900, 0.12, 'sawtooth', 0.4, 0.035); noise(0.1, 0.045, 'highpass', 2500, 1200, 0.8); break;
      case 'e_cast': tone(330, 0.2, 'triangle', 1.6, 0.04); tone(495, 0.16, 'sine', 1.4, 0.025, 0.04); break;
      case 'e_throw': noise(0.14, 0.06, 'bandpass', 700, 300, 1); tone(180, 0.12, 'sine', 0.6, 0.035); break;
      case 'e_swing': noise(0.12, 0.07, 'bandpass', 1200, 500, 1.4); break;
      case 'e_dash': noise(0.2, 0.06, 'bandpass', 600, 1500, 0.9); break;
      case 'e_blink': tone(1400, 0.1, 'sine', 0.3, 0.035); tone(700, 0.12, 'sine', 2, 0.025, 0.05); break;
      case 'e_wind': noise(0.16, 0.045, 'bandpass', 500, 1500, 1.6); tone(230, 0.15, 'triangle', 1.6, 0.03); break;   // замах врага: короткий вдох перед ударом, один для всех приёмов
      case 'burst': tone(150, 0.32, 'sine', 0.4, 0.16); noise(0.26, 0.15, 'lowpass', 1800, 260, 0.9); [1320, 1760].forEach((f, i) => tone(f, 0.12, 'triangle', 1.3, 0.04, 0.05 + i * 0.04)); break;   // взрыв сферы посоха
      case 'atk_flick': tone(1200, 0.09, 'sine', 1.5, 0.12); tone(1800, 0.06, 'triangle', 1.2, 0.05, 0.03); break;
      case 'atk_orb': tone(220, 0.35, 'sine', 2.4, 0.16); tone(330, 0.3, 'triangle', 1.8, 0.08, 0.04); [990, 1480].forEach((f, i) => tone(f, 0.12, 'sine', 1.2, 0.07, 0.1 + i * 0.05)); break;
      case 'atk_wave': whoosh(0.22, 800, 4500, 0.32); tone(900, 0.3, 'sine', 2, 0.1, 0.03); break;
      case 'chargeStart': chargeStart(); break;
      case 'chargeStop': chargeStop(); break;
      case 'chargeFull': chargeStop(); tone(1320, 0.2, 'sine', 1, 0.16); tone(1980, 0.25, 'sine', 1, 0.1, 0.03); break;
      // ---- попадания и урон ----
      case 'hit': tone(150, 0.07, 'square', 0.5, 0.12); noise(0.06, 0.14, 'lowpass', 1800, 400, 0.8); break;
      case 'crit': tone(320, 0.1, 'square', 0.4, 0.16); metal(1600, 0.08); noise(0.08, 0.16, 'highpass', 3000, 0, 0.7); break;
      case 'hurt': tone(120, 0.18, 'sawtooth', 0.5, 0.2); noise(0.1, 0.12, 'lowpass', 900, 200, 0.8); break;
      case 'armor': metal(1700, 0.08); noise(0.05, 0.08, 'highpass', 4000, 0, 0.7); break;
      case 'armorBreak': noise(0.3, 0.22, 'highpass', 2500, 6000, 0.7); [1600, 1200, 800].forEach((f, i) => tone(f, 0.12, 'triangle', 0.8, 0.08, i * 0.05)); break;
      case 'die': tone(300, 0.2, 'triangle', 0.3, 0.15); noise(0.15, 0.1, 'lowpass', 1200, 200, 0.8); break;
      case 'bossdie': tone(200, 0.8, 'sawtooth', 0.2, 0.25); boom(0.5, 0.1); noise(0.6, 0.2, 'lowpass', 600, 60, 0.7); break;
      // ---- предметы и интерфейс ----
      case 'coin': tone(1320, 0.06, 'square', 1, 0.07); tone(1760, 0.08, 'square', 1, 0.07, 0.05); break;
      case 'pick': tone(660, 0.08, 'triangle', 1.5, 0.12); break;
      case 'rare': [523, 659, 784, 1046].forEach((f, i) => tone(f, 0.15, 'triangle', 1, 0.12, i * 0.07)); break;
      case 'chest': tone(392, 0.1, 'square', 1, 0.1); tone(523, 0.15, 'square', 1, 0.1, 0.08); noise(0.12, 0.08, 'lowpass', 900, 300, 0.8); break;
      case 'dodge': whoosh(0.18, 600, 1800, 0.18); break;
      case 'dash': whoosh(0.22, 500, 2200, 0.22); break;
      case 'heavy': tone(90, 0.25, 'sawtooth', 0.5, 0.2); break;
      case 'skill': tone(440, 0.2, 'sawtooth', 2, 0.12); whoosh(0.2, 800, 3000, 0.15); break;
      case 'ult': [330, 440, 660, 880].forEach((f, i) => tone(f, 0.25, 'sawtooth', 1.2, 0.12, i * 0.05)); boom(0.3, 0.15); break;
      case 'potion': tone(500, 0.2, 'sine', 1.8, 0.15); tone(750, 0.15, 'sine', 1.5, 0.08, 0.08); break;
      case 'lock': metal(220, 0.16); noise(0.25, 0.2, 'lowpass', 600, 120, 0.8); break;
      case 'unlock': tone(440, 0.12, 'triangle', 1.5, 0.15); tone(660, 0.2, 'triangle', 1.5, 0.12, 0.1); break;
      case 'unseal': [392, 523, 659, 784].forEach((f, i) => tone(f, 0.3, 'square', 1, 0.08, i * 0.09)); boom(0.3, 0.3); break;
      case 'levelup': [523, 659, 784, 1046, 1318].forEach((f, i) => tone(f, 0.18, 'square', 1, 0.1, i * 0.08)); break;
      case 'click': tone(800, 0.04, 'square', 1, 0.06); break;
      case 'portal': tone(300, 0.6, 'sine', 3, 0.15); break;
      case 'thunder': noise(0.08, 0.3, 'highpass', 3000, 0, 0.7); boom(0.5, 0.04); noise(0.9, 0.25, 'lowpass', 500, 60, 0.7, 0.05); break;
      case 'starfall': tone(1800, 0.3, 'sine', 0.3, 0.12); noise(0.2, 0.15, 'highpass', 4000, 1500, 0.7, 0.18); boom(0.3, 0.22); break;
      case 'door': whoosh(0.3, 300, 900, 0.22); tone(140, 0.2, 'triangle', 0.8, 0.1, 0.1); break;
      case 'vend': tone(140, 0.06, 'square', 0.8, 0.14); tone(120, 0.06, 'square', 0.8, 0.14, 0.09); metal(900, 0.06, 0.2); tone(1320, 0.2, 'sine', 1, 0.1, 0.28); break;
      case 'forge': metal(380, 0.2); metal(420, 0.16, 0.18); noise(0.7, 0.16, 'highpass', 2500, 5000, 0.7, 0.05); tone(180, 0.4, 'sawtooth', 0.6, 0.06, 0.05); break;
      case 'melt': noise(0.6, 0.18, 'highpass', 2000, 5000, 0.7); [300, 360, 280].forEach((f, i) => tone(f, 0.12, 'sine', 1.6, 0.07, 0.1 + i * 0.12)); break;
      case 'buy': [784, 988, 1175, 1568].forEach((f, i) => tone(f, 0.12, 'square', 1, 0.08, i * 0.06)); break;
      case 'select': [392, 523, 784].forEach((f, i) => tone(f, 0.14, 'triangle', 1, 0.12, i * 0.06)); break;
      case 'equip': metal(1100, 0.08); whoosh(0.12, 2000, 4000, 0.12); break;
      case 'start': [262, 330, 392, 523].forEach((f, i) => tone(f, 0.18, 'square', 1, 0.09, i * 0.07)); break;
      case 'swing': whoosh(0.1, 1200, 3500, 0.25); break;
      case 'swing2': whoosh(0.14, 900, 3000, 0.3); break;
      case 'bow': pluck(200, 0.2); break;
      case 'magic': tone(880, 0.12, 'sine', 1.6, 0.12); break;
    }
  }
  return { play, setVolume, music, setMusicVolume, ensure, suspend, resume };
})();
