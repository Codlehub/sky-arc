// Дополнительная отрисовка: питомец, объекты заданий, турели, метки врагов (стихия, аффикс, щит), туман.
SA.RenderExtras = (function () {
  const U = SA.U;
  const imgs = {};

  // Картинка питомца подгружается при первом показе.
  function petImage(file) {
    if (!imgs[file]) { const im = new Image(); im.src = 'assets/sprites/pets/' + file + '.webp'; imgs[file] = im; }
    return imgs[file];
  }

  function drawPet(g, pet, t, r) {
    const im = petImage(pet.def.file);
    if (!im.complete || !im.naturalWidth) return;
    const flies = ['spark', 'moth', 'owl', 'dragon', 'droplet'].includes(pet.id);
    const H = 42, W = H * im.naturalWidth / im.naturalHeight;
    const bob = flies ? 18 + Math.sin(t * 4) * 4 : Math.abs(Math.sin(pet.walkT * 7)) * (pet.moving ? 4 : 1);
    g.save();
    g.fillStyle = 'rgba(0,0,0,0.3)';
    g.beginPath(); g.ellipse(pet.x, pet.y, W * 0.3, 5, 0, 0, U.TAU); g.fill();
    g.translate(pet.x, pet.y - bob);
    if (pet.face < 0) g.scale(-1, 1);
    if (pet.flash > 0) { g.shadowColor = '#fff'; g.shadowBlur = 14; }
    g.imageSmoothingEnabled = true;
    pet.hover = flies;
    if (r && SA.Anim.drawPetClip(r, g, pet, t, H)) { g.restore(); return; }
    const sil = SA.Assets.silhouette(im);
    for (const [ox, oy] of [[-1.25, 0], [1.25, 0], [0, -1.25], [0, 1.25]]) g.drawImage(sil, -W / 2 + ox, -H + oy, W, H);
    g.drawImage(im, -W / 2, -H, W, H);
    g.restore();
  }

  // ---------------- маунты ----------------
  // Звери — спрайты врагов в профиль с седлом; механизмы и праздничные — рисуются кодом.
  // layer 'back' — всё, что за всадником; 'front' — то, что перед ним (седло, борт повозки).
  function mountBob(m, t) { return m.def.hover ? 3 + Math.sin(t * 3 + m.x * 0.01) * 2.5 : m.moving ? Math.abs(Math.sin(m.walkT * 7)) * 2.2 : 0; }
  function mountSeat(m, t) {
    const d = m.def, f = m.face < 0 ? -1 : 1, bob = mountBob(m, t);
    if (d.art === 'sprite') {
      const fr = SA.Assets.frame(d.sprite, f < 0 ? 'left' : 'right'), piv = (fr && fr.pivot) || [0.5, 0.94];
      const W = fr ? d.h * fr.w / fr.h : d.h;
      return { dx: (d.saddle[0] - 0.5) * W * f, dy: -(piv[1] - d.saddle[1]) * d.h - bob, cut: true };
    }
    return { dx: 0, dy: -(d.seat || 12) - bob, cut: false };
  }
  // Нарисованные механизмы и праздничные маунты (assets/objects/mount_<art>.webp): сдвиг низа картинки и доля, которая закрывает всадника спереди.
  const MOUNT_ART = { disc: [-8, 0], pumpkin: [4, 0.46], sled: [4, 0.42], cloud: [-4, 0.45], carpet: [-4, 0] };
  function mountTop(m) { const d = m.def; return d.art === 'sprite' ? d.h : (d.seat || 12) + 14; }
  function drawMount(g, m, t, layer) {
    const d = m.def, f = m.face < 0 ? -1 : 1, bob = mountBob(m, t), x = m.x, y = m.y;
    g.save();
    if (layer === 'back') {   // тень (у парящих — меньше и бледнее)
      g.fillStyle = d.hover ? 'rgba(0,0,0,0.2)' : 'rgba(0,0,0,0.35)';
      g.beginPath(); g.ellipse(x, y, d.hover ? 14 : 18, d.hover ? 4 : 5.5, 0, 0, U.TAU); g.fill();
    }
    if (m.flash > 0) g.filter = 'brightness(1.9)';
    if (d.art === 'sprite') {
      const fr = SA.Assets.frame(d.sprite, f < 0 ? 'left' : 'right');
      if (!fr) { g.restore(); return; }
      const H = d.h, W = H * fr.w / fr.h, piv = fr.pivot || [0.5, 0.94], sq = m.moving ? 1 + Math.sin(m.walkT * 14) * 0.03 : 1;
      if (layer === 'back') {
        g.translate(x, y - bob); g.scale(1 / sq, sq);
        const sil = SA.Assets.silhouette(fr.img);
        for (const [ox, oy] of [[-1.2, 0], [1.2, 0], [0, -1.2], [0, 1.2]]) g.drawImage(sil, -W * piv[0] + ox, -H * piv[1] + oy, W, H);
        g.drawImage(fr.img, -W * piv[0], -H * piv[1], W, H);
      } else {   // седло с попоной — поверх ног всадника
        const s = mountSeat(m, t);
        g.translate(x + s.dx, y + s.dy + 2); g.scale(f, 1);
        g.fillStyle = '#b8302a'; g.fillRect(-9, -1, 18, 6); g.fillStyle = '#e8c040'; g.fillRect(-9, 4, 18, 1);
        g.fillStyle = '#6a3a1a'; g.beginPath(); g.ellipse(0, -1, 8, 3.2, 0, 0, U.TAU); g.fill();
        g.fillStyle = '#8a5a32'; g.fillRect(-7, -3, 14, 2); g.fillStyle = '#4a2a14'; g.fillRect(4, -5, 3, 3);
        g.fillStyle = '#c8c8d0'; g.fillRect(-1, 6, 3, 2);
      }
      g.restore(); return;
    }
    g.translate(x, y); g.scale(f, 1);
    const yy = -bob, ma = MOUNT_ART[d.art] && SA.Tiles.objArt('mount_' + d.art);
    if (ma) {
      const by = yy + MOUNT_ART[d.art][0], fr = MOUNT_ART[d.art][1], iw = ma.img.naturalWidth || ma.img.width, ih = ma.img.naturalHeight || ma.img.height;
      g.imageSmoothingEnabled = true;
      if (layer === 'back') {
        if (d.hover) SA.Tiles.glow(g, 0, by - 2, 26, d.art === 'cloud' ? '255,190,225' : '120,210,255', 0.3 + Math.sin(t * 3) * 0.08);
        if (d.art === 'carpet') g.rotate(Math.sin(t * 3.2) * 0.04);
        g.drawImage(ma.img, -ma.w / 2, by - ma.h, ma.w, ma.h);
      } else if (fr) g.drawImage(ma.img, 0, ih * (1 - fr), iw, ih * fr, -ma.w / 2, by - ma.h * fr, ma.w, ma.h * fr);
      g.restore(); return;
    }
    switch (d.art) {
      case 'disc':   // облачный диск: металлический обод, светящееся кольцо рун, свет снизу
        if (layer !== 'back') break;
        g.globalCompositeOperation = 'lighter';
        g.fillStyle = 'rgba(110,200,255,0.25)'; g.beginPath(); g.ellipse(0, yy - 6, 16, 6, 0, 0, U.TAU); g.fill();
        g.globalCompositeOperation = 'source-over';
        g.fillStyle = '#4a5a78'; g.beginPath(); g.ellipse(0, yy - 12, 17, 6, 0, 0, U.TAU); g.fill();
        g.fillStyle = '#c9d6e8'; g.beginPath(); g.ellipse(0, yy - 14, 17, 5.5, 0, 0, U.TAU); g.fill();
        g.strokeStyle = '#7fd6ff'; g.lineWidth = 1.5; g.beginPath(); g.ellipse(0, yy - 14, 12, 3.6, 0, 0, U.TAU); g.stroke();
        for (let i = 0; i < 6; i++) { const a = t * 2 + i * U.TAU / 6; g.fillStyle = '#e8fbff'; g.fillRect(Math.cos(a) * 12 - 1, yy - 14 + Math.sin(a) * 3.6 - 1, 2, 2); }
        g.fillStyle = '#7fd6ff'; g.fillRect(-14, yy - 10, 3, 2); g.fillRect(11, yy - 10, 3, 2);
        break;
      case 'pumpkin':   // тыквенная повозка: колёса, тыква с вырезанным верхом и светящимся лицом
        if (layer === 'back') {
          g.fillStyle = '#3a2414'; g.beginPath(); g.arc(-12, -6, 6, 0, U.TAU); g.fill();
          g.fillStyle = '#c8681a'; g.beginPath(); g.ellipse(0, yy - 14, 19, 12, 0, 0, U.TAU); g.fill();
          g.fillStyle = '#7a3a0a'; g.beginPath(); g.ellipse(0, yy - 22, 14, 4, 0, 0, U.TAU); g.fill();
          g.strokeStyle = '#3a7a2a'; g.lineWidth = 2; g.beginPath(); g.moveTo(-13, yy - 22); g.quadraticCurveTo(-20, yy - 30, -14, yy - 32); g.stroke();
        } else {
          g.fillStyle = '#e8822a'; g.beginPath(); g.ellipse(0, yy - 11, 19, 9, 0, 0, Math.PI); g.lineTo(-19, yy - 11); g.fill();
          g.fillStyle = '#ff9a3a'; g.fillRect(-19, yy - 13, 38, 3);
          for (const ox of [-10, 0, 10]) { g.fillStyle = 'rgba(122,58,10,0.6)'; g.fillRect(ox - 0.5, yy - 12, 1, 9); }
          const fl = 0.7 + Math.sin(t * 9) * 0.3;
          g.fillStyle = 'rgba(255,220,90,' + fl + ')';
          g.beginPath(); g.moveTo(8, yy - 9); g.lineTo(12, yy - 9); g.lineTo(10, yy - 12); g.fill();
          g.beginPath(); g.moveTo(14, yy - 9); g.lineTo(18, yy - 9); g.lineTo(16, yy - 12); g.fill();
          g.fillRect(9, yy - 6, 9, 2);
          g.fillStyle = '#4a2a14'; g.beginPath(); g.arc(10, -6, 6, 0, U.TAU); g.fill();
          g.strokeStyle = '#8a5a32'; g.lineWidth = 1.2; const sp = (m.walkT || 0) * 6;
          for (let i = 0; i < 4; i++) { const a = sp + i * Math.PI / 4; g.beginPath(); g.moveTo(10 - Math.cos(a) * 5, -6 - Math.sin(a) * 5); g.lineTo(10 + Math.cos(a) * 5, -6 + Math.sin(a) * 5); g.stroke(); }
          SA.Tiles.glow(g, 26, yy - 22, 14, '255,190,80', 0.5);
          g.strokeStyle = '#3a2414'; g.lineWidth = 1.5; g.beginPath(); g.moveTo(17, yy - 14); g.lineTo(24, yy - 24); g.stroke();
          g.fillStyle = '#ffb13b'; g.fillRect(23, yy - 24, 5, 6); g.fillStyle = '#ffe9a8'; g.fillRect(24, yy - 22, 3, 3);
        }
        break;
      case 'sled':   // сани: полозья с завитком, деревянный короб, красное покрывало
        if (layer === 'back') {
          g.strokeStyle = '#c9d6e8'; g.lineWidth = 2; g.beginPath(); g.moveTo(-20, -2); g.lineTo(16, -2); g.quadraticCurveTo(24, -2, 22, -10); g.stroke();
          g.fillStyle = '#8a5a32'; g.fillRect(-18, yy - 16, 30, 4);
          g.fillStyle = '#6a4424'; g.fillRect(-20, yy - 22, 4, 12);
        } else {
          g.fillStyle = '#a8784a'; g.fillRect(-18, yy - 12, 32, 9); g.fillStyle = '#c8984a'; g.fillRect(-18, yy - 12, 32, 2);
          g.fillStyle = '#c0302a'; g.fillRect(-14, yy - 10, 22, 6); g.fillStyle = '#ffffff'; for (let i = -12; i < 8; i += 5) g.fillRect(i, yy - 8, 2, 2);
          g.strokeStyle = '#6a4424'; g.lineWidth = 2; g.beginPath(); g.moveTo(-14, -3); g.lineTo(-14, yy - 4); g.moveTo(8, -3); g.lineTo(8, yy - 4); g.stroke();
          g.fillStyle = '#ffd23f'; g.beginPath(); g.arc(18, yy - 14, 2.2, 0, U.TAU); g.fill();
        }
        break;
      case 'cloud':   // облако сакуры: розовые клубы, лепестки
        if (layer === 'back') {
          g.fillStyle = '#f2b8d6';
          for (const [cx, cy, r] of [[-12, -18, 8], [-3, -21, 9], [8, -19, 8], [14, -16, 6]]) { g.beginPath(); g.arc(cx, cy + yy, r, 0, U.TAU); g.fill(); }
          g.fillStyle = '#ffd6ea'; g.beginPath(); g.arc(-4, yy - 24, 5, 0, U.TAU); g.fill();
        } else {
          g.fillStyle = '#ffc8e2';
          for (const [cx, cy, r] of [[-14, -12, 7], [-4, -11, 8], [7, -12, 8], [16, -12, 6]]) { g.beginPath(); g.arc(cx, cy + yy, r, 0, U.TAU); g.fill(); }
          g.fillStyle = '#ff8ac0';
          for (let i = 0; i < 4; i++) { const k = (t * 0.6 + i * 0.25) % 1; g.fillRect(-14 + i * 9, yy - 6 + k * 10, 2, 2); }
        }
        break;
      case 'carpet':   // ковёр-самолёт: узор и кисти, волна
        if (layer !== 'back') break;
        for (let i = 0; i < 8; i++) {
          const x0 = -20 + i * 5, wv = Math.sin(t * 6 + i * 0.8) * 1.6;
          g.fillStyle = i % 2 ? '#b8302a' : '#c84a2a'; g.fillRect(x0, yy - 12 + wv, 5, 7);
          g.fillStyle = '#e8c040'; g.fillRect(x0, yy - 12 + wv, 5, 1); g.fillRect(x0, yy - 6 + wv, 5, 1);
          if (i % 2) { g.fillStyle = '#3a2a6a'; g.fillRect(x0 + 2, yy - 10 + wv, 1, 3); }
        }
        g.fillStyle = '#e8c040'; for (const ox of [-21, 20]) for (let k = 0; k < 3; k++) g.fillRect(ox, yy - 11 + k * 2 + Math.sin(t * 6) * 1.6, 2, 1);
        break;
    }
    g.restore();
  }
  // Иконка маунта для окон (canvas → dataURL, кэш).
  const mountIcons = {};
  function mountIconURL(id) {
    if (mountIcons[id]) return mountIcons[id];
    const c = document.createElement('canvas'); c.width = c.height = 64;
    if (!drawMountIcon(c, id)) return '';
    return (mountIcons[id] = c.toDataURL());
  }
  // Тот же рисунок прямо на canvas окна: без toDataURL, который браузер запрещает игре, открытой файлом (file://).
  function drawMountIcon(c, id) {
    const d = SA.DATA.sys.mounts[id];
    const g = c.getContext('2d'), m = { def: d, x: 32, y: 56, face: 1, walkT: 0, moving: false, flash: 0 };
    if (d.art === 'sprite') { const fr = SA.Assets.frame(d.sprite, 'right'); if (!fr) return false; const k = 58 / Math.max(d.h * fr.w / fr.h, d.h); g.translate(32, 60); g.scale(k, k); m.x = 0; m.y = 0; }
    else { g.translate(32, 50); g.scale(1.4, 1.4); m.x = 0; m.y = 0; }
    drawMount(g, m, 0, 'back'); drawMount(g, m, 0, 'front');
    return true;
  }

  function drawProp(g, o, t) {
    const pulse = 1 + Math.sin(t * 4) * 0.08;
    g.save();
    g.translate(o.x, o.y);
    g.strokeStyle = 'rgba(255,207,74,0.85)'; g.lineWidth = 2;
    g.beginPath(); g.ellipse(0, 0, 20 * pulse, 10 * pulse, 0, 0, U.TAU); g.stroke();
    if (o.hold && o.holdT > 0) {
      g.strokeStyle = '#8dff9e'; g.lineWidth = 4;
      g.beginPath(); g.ellipse(0, 0, 24, 13, 0, -Math.PI / 2, -Math.PI / 2 + U.TAU * (o.holdT / o.hold)); g.stroke();
    }
    if (o.icon) {   // кнопка механизма арены рисует только кольцо: сам объект — в drawArenaObj
      g.font = '24px "Segoe UI Emoji", "Noto Color Emoji", sans-serif';
      g.textAlign = 'center'; g.textBaseline = 'alphabetic';
      g.fillText(o.icon, 0, -8 + Math.sin(t * 3) * 2);
    }
    g.restore();
  }

  // ---------------- механизмы боссовых арен (src/core/arena.js) ----------------
  // Плитки пола: рисуются до существ, поэтому не перекрывают их.
  function drawArenaFloor(g, w, t, r) {
    const a = w.arena, b = a.boss;
    if (a.water && a.room && a.room.reg) {
      g.save(); g.imageSmoothingEnabled = false; g.globalAlpha = 0.14 + a.water.level * 0.32;
      g.drawImage(r.roomCanvas(w.nav, a.room, [60, 150, 240]), 0, 0, w.nav.w * w.nav.cell, w.nav.h * w.nav.cell);
      g.restore();
    }
    for (const o of a.objects) {
      if (o.lit > 0 && o.safe) {   // круг света обелиска
        g.save(); g.globalAlpha = 0.28 + Math.sin(t * 5) * 0.06; g.fillStyle = '#ffe7a0';
        g.beginPath(); g.arc(o.x, o.y, o.safe, 0, U.TAU); g.fill();
        g.globalAlpha = 0.8; g.strokeStyle = '#fff3b0'; g.lineWidth = 1.5; g.stroke(); g.restore();
      }
      if (!o.floor) continue;
      g.save();
      switch (o.type) {
        case 'arc': {   // сектор, защищённый щитом или знаменем
          if (!(b.front > 0)) break;
          const rr = b.r + 34;
          g.globalAlpha = 0.28 + Math.sin(t * 8) * 0.08; g.fillStyle = '#9ad1ff'; g.strokeStyle = '#d6efff'; g.lineWidth = 2;
          g.beginPath(); g.moveTo(b.x, b.y); g.arc(b.x, b.y, rr, b.face - 0.9, b.face + 0.9); g.closePath(); g.fill(); g.globalAlpha = 0.9; g.stroke();
          break;
        }
        case 'wet': {   // мокрая клетка; перед разрядом мигает
          const ch = o.charged > 0;
          g.globalAlpha = ch ? 0.55 + Math.sin(t * 22) * 0.25 : 0.34;
          g.fillStyle = ch ? '#ffe14a' : '#3f8fe0'; g.strokeStyle = ch ? '#fff59a' : '#7ec0ff'; g.lineWidth = 2;
          g.beginPath(); g.arc(o.x, o.y, o.r, 0, U.TAU); g.fill(); g.stroke();
          g.fillStyle = '#bfe6ff'; g.globalAlpha = ch ? 0.9 : 0.4;
          for (let i = 0; i < 3; i++) g.fillRect(o.x - 14 + i * 12, o.y - 6 + (i % 2) * 8, 6, 2);
          break;
        }
        case 'freelane':   // свободная дорожка
          g.translate(o.x, o.y); g.rotate(o.ang); g.globalAlpha = 0.22 + Math.sin(t * 6) * 0.05; g.fillStyle = '#7dff7a';
          g.fillRect(0, -o.w / 2, o.len, o.w);
          g.globalAlpha = 0.85; g.strokeStyle = '#b6ffb0'; g.lineWidth = 2; g.strokeRect(0, -o.w / 2, o.len, o.w);
          break;
        case 'pollen':   // облако и сердцевина
          g.globalAlpha = 0.3; g.fillStyle = '#ffd7f2';
          for (let i = 0; i < 6; i++) { const q = i / 6 * U.TAU + t * 0.7; g.beginPath(); g.arc(o.x + Math.cos(q) * o.r * 0.55, o.y + Math.sin(q) * o.r * 0.55, o.r * 0.45, 0, U.TAU); g.fill(); }
          g.globalAlpha = 0.95; g.fillStyle = '#fff3b0'; g.shadowColor = '#fff3b0'; g.shadowBlur = 8;
          g.beginPath(); g.arc(o.x, o.y, 6 + Math.sin(t * 9) * 2, 0, U.TAU); g.fill();
          break;
        case 'rootmark':   // метка под героем: шипы по кругу
          g.translate(o.x, o.y); g.rotate(t * 2); g.strokeStyle = '#7dff7a'; g.lineWidth = 2; g.globalAlpha = 0.9;
          g.beginPath(); g.arc(0, 0, o.r, 0, U.TAU); g.stroke();
          for (let i = 0; i < 6; i++) { const q = i / 6 * U.TAU; g.fillStyle = '#8bd65a'; g.fillRect(Math.cos(q) * o.r - 2, Math.sin(q) * o.r - 2, 4, 4); }
          break;
        case 'truetrail':   // тень/след настоящего босса
          g.globalAlpha = Math.max(0, o.ttl / o.ttl0) * 0.75; g.fillStyle = '#1a0f2e'; g.strokeStyle = o.color; g.lineWidth = 1.5;
          g.beginPath(); g.ellipse(o.x, o.y, o.r * 1.1, o.r * 0.55, 0, 0, U.TAU); g.fill(); g.stroke();
          break;
        case 'lightspot':
          g.globalAlpha = 0.34 + Math.sin(t * 7) * 0.08; g.fillStyle = '#ffe9a8'; g.beginPath(); g.arc(o.x, o.y, o.r, 0, U.TAU); g.fill();
          break;
        case 'island':   // островок среди лавы
          g.globalAlpha = 0.85; g.fillStyle = '#6a5a4a'; g.beginPath(); g.arc(o.x, o.y, o.r, 0, U.TAU); g.fill();
          g.fillStyle = '#8a7a64'; g.beginPath(); g.arc(o.x - 6, o.y - 5, o.r * 0.68, 0, U.TAU); g.fill();
          g.strokeStyle = a.lava ? '#fff0b0' : '#c9b08a'; g.lineWidth = a.lava ? 3 : 1.5; g.beginPath(); g.arc(o.x, o.y, o.r, 0, U.TAU); g.stroke();
          break;
        case 'belt': {   // конвейер со стрелками
          const off = o.on ? (t * o.speed) % 28 : 0;
          g.translate(o.x, o.y); g.rotate(o.ang);
          g.fillStyle = o.on ? 'rgba(70,58,50,0.6)' : 'rgba(50,50,56,0.5)'; g.fillRect(-o.len / 2, -o.w / 2, o.len, o.w);
          g.strokeStyle = '#2a2420'; g.lineWidth = 3; g.strokeRect(-o.len / 2, -o.w / 2, o.len, o.w);
          g.fillStyle = o.on ? 'rgba(255,190,90,0.75)' : 'rgba(150,150,150,0.4)';
          for (let x = -o.len / 2 + off; x < o.len / 2 - 10; x += 28) {
            g.beginPath(); g.moveTo(x, -o.w / 2 + 12); g.lineTo(x + 12, 0); g.lineTo(x, o.w / 2 - 12); g.lineTo(x + 6, o.w / 2 - 12); g.lineTo(x + 18, 0); g.lineTo(x + 6, -o.w / 2 + 12); g.closePath(); g.fill();
          }
          break;
        }
        case 'sector': {   // сектор: номер печати или свободный
          g.globalAlpha = o.free ? 0.2 : 0.3; g.fillStyle = o.free ? '#7dff7a' : '#ff9a4a'; g.strokeStyle = o.free ? '#b6ffb0' : '#ffd08a'; g.lineWidth = 2;
          g.beginPath(); g.moveTo(o.x, o.y); g.arc(o.x, o.y, o.R, o.ang - o.w / 2, o.ang + o.w / 2); g.closePath(); g.fill(); g.globalAlpha = 0.9; g.stroke();
          if (o.order) {
            const qr = Math.min(o.R * 0.45, 130), sx = o.x + Math.cos(o.ang) * qr, sy = o.y + Math.sin(o.ang) * qr;
            g.globalAlpha = 1; g.fillStyle = '#2a0f06'; g.fillRect(sx - 9, sy - 9, 18, 18); g.strokeStyle = '#ffd08a'; g.lineWidth = 1.5; g.strokeRect(sx - 9, sy - 9, 18, 18);
            g.fillStyle = '#ffd76a'; g.font = 'bold 13px sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText(o.order, sx, sy + 1);
          }
          break;
        }
        case 'judge': {   // клетка приговора с номером очереди
          g.globalAlpha = 0.22 + (1 - o.ttl / o.ttl0) * 0.25; g.fillStyle = '#ff9ad6'; g.strokeStyle = '#ffd8ee'; g.lineWidth = 1.5;
          g.fillRect(o.x - o.r, o.y - o.r, o.r * 2, o.r * 2); g.strokeRect(o.x - o.r, o.y - o.r, o.r * 2, o.r * 2);
          g.globalAlpha = 0.95; g.fillStyle = '#ffffff'; g.font = 'bold 12px sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle'; g.fillText(o.order, o.x, o.y + 1);
          break;
        }
      }
      g.restore();
    }
  }

  // Прямоугольник с контуром — основа пиксельных механизмов.
  function box(g, x, y, w, h, fill, line) { g.fillStyle = fill; g.fillRect(x, y, w, h); if (line) { g.strokeStyle = line; g.lineWidth = 1; g.strokeRect(x, y, w, h); } }
  function shadow(g, rx, ry) { g.fillStyle = 'rgba(0,0,0,0.32)'; g.beginPath(); g.ellipse(0, 0, rx, ry, 0, 0, U.TAU); g.fill(); }

  // Объекты, стоящие на полу: глубина сортируется вместе с существами.
  function drawArenaObj(g, o, t, w) {
    g.save();
    g.translate(o.x, o.y);
    const bob = Math.sin(t * 4) * 1.5, hot = o.flash > 0;
    switch (o.type) {
      case 'bud':
        shadow(g, 12, 5);
        box(g, -3, -14, 6, 14, '#5a8a3a');
        g.fillStyle = hot ? '#fff' : o.moving ? '#ff9ad6' : '#ff5fb2'; g.shadowColor = '#ff8ad8'; g.shadowBlur = o.moving ? 2 : 10;
        g.beginPath(); g.arc(0, -22 + bob, 10, 0, U.TAU); g.fill();
        box(g, -6, -28 + bob, 12, 3, '#ffd1ec');
        break;
      case 'banner': {
        const s = Math.sin(t * 3) * 3;
        box(g, -2, -56, 3, 56, '#6a4a2a');
        g.fillStyle = '#3f8a3a'; g.beginPath(); g.moveTo(1, -54); g.lineTo(26 + s, -50); g.lineTo(20 + s, -40); g.lineTo(26 + s, -30); g.lineTo(1, -30); g.closePath(); g.fill();
        box(g, 7, -46, 7, 7, '#ffd23f');
        break;
      }
      case 'lantern': {
        const on = o.lit > 0;
        shadow(g, 9, 4); box(g, -2, -40, 4, 40, '#4a4438');
        if (on) { g.shadowColor = '#ffe08a'; g.shadowBlur = 16; }
        box(g, -8, -52, 16, 14, on ? '#ffe08a' : o.cd > 0 ? '#5a4e3a' : '#a08a4a', '#2a2418');
        break;
      }
      case 'mirror': {
        const on = o.lit > 0;
        shadow(g, 12, 5); box(g, -12, -48, 24, 44, '#5a4478', '#2a1a3e');
        if (on) { g.shadowColor = '#d9b6ff'; g.shadowBlur = 16; }
        box(g, -8, -44, 16, 36, on ? '#f4e6ff' : o.cd > 0 ? '#6a5a84' : '#b9a6e0');
        box(g, -5, -40, 3, 12, 'rgba(255,255,255,0.7)');
        break;
      }
      case 'obelisk': {
        const on = o.lit > 0;
        shadow(g, 13, 5); box(g, -9, -48, 18, 48, on ? '#c9b98a' : '#3a3550', '#1a1830'); box(g, -5, -58, 10, 12, on ? '#fff3b0' : '#4a4468');
        if (on) { g.shadowColor = '#fff3b0'; g.shadowBlur = 14; box(g, -3, -40, 6, 26, '#fff9d8'); } else box(g, -3, -40, 6, 26, '#5e5880');
        break;
      }
      case 'valve': {
        shadow(g, 13, 5); box(g, -3, -16, 6, 16, '#5a6a7a');
        g.translate(0, -20); g.rotate(o.prop ? t * 0.8 : 0); g.strokeStyle = o.prop ? '#ffd76a' : '#9aa4b2'; g.lineWidth = 3;
        g.beginPath(); g.arc(0, 0, 10, 0, U.TAU); g.stroke();
        box(g, -11, -1.5, 22, 3, g.strokeStyle); box(g, -1.5, -11, 3, 22, g.strokeStyle);
        break;
      }
      case 'wheel': {
        shadow(g, 26, 8);
        g.translate(0, -24); g.rotate(t * 3); g.strokeStyle = '#a07a4a'; g.lineWidth = 5;
        g.beginPath(); g.arc(0, 0, 22, 0, U.TAU); g.stroke();
        for (let i = 0; i < 4; i++) { g.rotate(Math.PI / 4); box(g, -22, -2, 44, 4, '#7a5a30'); }
        break;
      }
      case 'engine': {
        const on = o.open > 0;
        shadow(g, 20, 7); box(g, -16, -34, 32, 34, on ? '#7a5a4a' : '#4a4a58', '#1e1e28');
        box(g, -11, -29, 22, 12, on ? '#ff7a4a' : '#23242e');
        if (on) { g.shadowColor = '#ff7a4a'; g.shadowBlur = 12; box(g, -7, -26, 14, 6, hot ? '#fff' : '#ffd08a'); }
        box(g, -14, -12, 28, 6, '#6a6a78');
        break;
      }
      case 'pylon': {
        shadow(g, 11, 4); box(g, -6, -38, 12, 38, o.on ? '#8ac0e0' : '#4a5660', '#1e2a38');
        if (o.on) { g.shadowColor = '#bfe6ff'; g.shadowBlur = 10; box(g, -4, -48 + bob, 8, 8, hot ? '#fff' : '#ffffff'); box(g, -2, -32, 4, 26, '#e8f6ff'); }
        else box(g, -4, -46, 8, 6, '#3a424a');
        break;
      }
      case 'cover':
        if (o.hp <= 0) { box(g, -14, -6, 10, 6, '#5a6a7a'); box(g, 2, -5, 12, 5, '#4a5a68'); break; }
        shadow(g, 16, 6); box(g, -14, -26, 28, 26, hot ? '#fff' : '#7a8ca0', '#2a3a48'); box(g, -14, -26, 28, 5, '#a8bccb');
        if (o.hp < o.maxHp) { g.strokeStyle = '#2a3a48'; g.lineWidth = 1.5; g.beginPath(); g.moveTo(-8, -20); g.lineTo(0, -12); g.lineTo(-4, -4); g.moveTo(6, -18); g.lineTo(2, -10); g.stroke(); }
        break;
      case 'anvil':
        shadow(g, 14, 5);
        box(g, -5, -10, 10, 10, '#3a3a44'); box(g, -14, -18, 28, 8, o.on ? '#55555f' : '#3a3a44');
        box(g, -14, -18, 28, 2, o.on ? '#ffb45a' : '#55555f');
        if (o.on) { g.shadowColor = '#ff8a3b'; g.shadowBlur = 6; box(g, -3, -26 + bob, 6, 6, hot ? '#fff' : '#ff8a3b'); }
        break;
      case 'hammer': {
        const k = 1 - Math.max(0, o.ttl / o.ttl0);
        const y = -220 * (1 - k);
        g.fillStyle = 'rgba(255,200,120,' + (0.25 + k * 0.5) + ')'; g.strokeStyle = '#ffd08a'; g.lineWidth = 1.5;
        g.beginPath(); g.ellipse(0, 0, o.r, o.r * 0.55, 0, 0, U.TAU); g.fill(); g.stroke();
        box(g, -3, y - 36, 6, 36, '#6a5a4a'); box(g, -13, y - 44, 26, 14, '#7a7a88', '#2a2a34');
        break;
      }
      case 'rune': {
        const on = o.on !== false, act = o.active;
        shadow(g, 12, 5); box(g, -9, -24, 18, 24, on ? '#5a3a78' : '#333', '#1a0f2e');
        if (act) { g.shadowColor = '#ff7ae0'; g.shadowBlur = 16; }
        g.fillStyle = act ? (hot ? '#fff' : '#ff9ae8') : on ? '#a07ad0' : '#555';
        g.fillRect(-1.5, -22, 3, 20); g.fillRect(-7, -16, 14, 3); g.fillRect(-7, -9, 14, 3);
        if (act) { g.strokeStyle = 'rgba(255,154,232,0.8)'; g.lineWidth = 2; g.beginPath(); g.ellipse(0, 0, 18 + Math.sin(t * 8) * 2, 9, 0, 0, U.TAU); g.stroke(); }
        break;
      }
      case 'vent':
        shadow(g, 14, 5); box(g, -12, -16, 24, 16, '#5a7080', '#22303a');
        box(g, -8, -13, 16, 3, o.prop ? '#9fe3ff' : '#35505a'); box(g, -8, -8, 16, 3, o.prop ? '#9fe3ff' : '#35505a');
        if (o.prop) { g.fillStyle = 'rgba(180,235,255,0.55)'; g.fillRect(-2, -28 + bob, 4, 12); }
        break;
      case 'column':
        if (o.hp <= 0) { box(g, -13, -8, 11, 8, '#7a6a54'); box(g, 1, -6, 12, 6, '#6a5a48'); box(g, -5, -14, 8, 6, '#8a7a64'); break; }
        shadow(g, 16, 6); box(g, -12, -58, 24, 58, hot ? '#fff' : '#9a8a70', '#3a3020'); box(g, -15, -62, 30, 6, '#b8a88c'); box(g, -15, -4, 30, 4, '#7a6a54');
        if (o.hp < o.maxHp * 0.6) { g.strokeStyle = '#3a3020'; g.lineWidth = 1.5; g.beginPath(); g.moveTo(-6, -48); g.lineTo(2, -36); g.lineTo(-4, -22); g.stroke(); }
        break;
      case 'core':
        shadow(g, 11, 4); g.shadowColor = '#bfe6ff'; g.shadowBlur = 12;
        box(g, -9, -30 + bob, 18, 18, hot ? '#fff' : '#9ad1ff', '#2a4a68'); box(g, -3, -26 + bob, 6, 10, '#e8f6ff');
        break;
      case 'crown': {
        const C = ['#d9b6ff', '#ff9a4a', '#fff3b0', '#ff5a7a'][Math.min(w.arena.boss.phase, 3)];
        const y = -w.arena.boss.h - 14 + bob;
        g.shadowColor = C; g.shadowBlur = 10;
        box(g, -14, y, 28, 8, C);
        for (let i = 0; i < 3; i++) box(g, -14 + i * 11, y - 9, 6, 10, C);
        box(g, -3, y + 2, 6, 4, '#ffffff');
        break;
      }
    }
    // запас прочности мишени: деления над объектом
    if (o.proxy && o.maxHits > 1) {
      const W = o.maxHits * 7, y0 = -o.h - 10;
      for (let i = 0; i < o.maxHits; i++) { g.fillStyle = i < o.hits ? '#ffe14a' : 'rgba(0,0,0,0.5)'; g.fillRect(-W / 2 + i * 7, y0, 5, 3); }
    }
    g.restore();
  }

  function drawTurret(g, q, t, D) {
    const col = D.elements[q.el].color;
    g.save();
    g.translate(q.x, q.y);
    g.fillStyle = 'rgba(0,0,0,0.3)'; g.beginPath(); g.ellipse(0, 0, 12, 5, 0, 0, U.TAU); g.fill();
    g.fillStyle = '#4a3768'; g.fillRect(-6, -18, 12, 18);
    g.fillStyle = col; g.shadowColor = col; g.shadowBlur = 12;
    g.beginPath(); g.arc(0, -24 + Math.sin(t * 5) * 2, 7, 0, U.TAU); g.fill();
    g.restore();
  }

  // Метки врага: кольцо по эффективности текущего оружия, значок стихии, аффикс, щит.
  function drawEnemyMarks(g, e, world, t) {
    if (e.dead || e.spawnT || e.hidden) return;
    const D = world.D, el = D.elements[e.el], pw = world.player.weapon.el;
    if (el) {
      const known = !e.isBoss || world.profile.bestiary[e.type];
      const eff = !known ? null : D.elementWeakTo[e.el].includes(pw) ? '#7dff7a' : D.elementResists[e.el].includes(pw) ? '#9aa4b2' : null;
      if (eff) {
        g.strokeStyle = eff; g.lineWidth = 2; g.globalAlpha = 0.85;
        g.beginPath(); g.ellipse(e.x, e.y, e.r + 7, (e.r + 7) * 0.5, 0, 0, U.TAU); g.stroke();
        g.globalAlpha = 1;
      }
      const bx = e.x - (e.r + 9), by = e.y - e.h - 2;
      g.fillStyle = el.color; g.strokeStyle = '#1a1228'; g.lineWidth = 1.5;
      g.beginPath(); g.arc(bx, by, 6, 0, U.TAU); g.fill(); g.stroke();
      g.fillStyle = '#1a1228'; g.font = 'bold 8px sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle';
      g.fillText(el.name[0], bx, by + 0.5);
    }
    if (e.affix) {
      const A = D.sys.affixes[e.affix];
      g.font = '13px "Segoe UI Emoji", "Noto Color Emoji", sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle';
      g.fillText(A.icon, e.x + e.r + 9, e.y - e.h - 2);
      g.strokeStyle = A.color; g.lineWidth = 1.5; g.globalAlpha = 0.5 + Math.sin(t * 5) * 0.2;
      g.beginPath(); g.ellipse(e.x, e.y, e.r + 12, (e.r + 12) * 0.5, 0, 0, U.TAU); g.stroke();
      g.globalAlpha = 1;
    }
    if (e.shieldHp > 0) {
      const w = Math.max(26, e.r * 2.4), x = e.x - w / 2, y = e.y - e.h - 12;
      g.fillStyle = '#0009'; g.fillRect(x, y, w, 3);
      g.fillStyle = '#6fd3ff'; g.fillRect(x, y, w * e.shieldHp / e.shieldMax, 3);
    }
    if (e.tauntT > 0) { g.font = '13px sans-serif'; g.textAlign = 'center'; g.fillStyle = '#c9b6ff'; g.fillText('!', e.x, e.y - e.h - 16); }
  }

  // Над героем: щит питомца и несомый ящик; восклицательный знак над доской заданий.
  function drawHeroMarks(g, h, t) {
    if (h.shieldHp > 0) {
      g.strokeStyle = 'rgba(185,167,255,0.9)'; g.lineWidth = 2;
      g.beginPath(); g.ellipse(h.x, h.y - 24, 20, 30, 0, 0, U.TAU); g.stroke();
    }
    if (h.carry) { g.font = '20px "Segoe UI Emoji", sans-serif'; g.textAlign = 'center'; g.textBaseline = 'alphabetic'; g.fillText('📦', h.x, h.y - h.h - 6); }
    if (h.swapT > 0) { g.font = '16px sans-serif'; g.textAlign = 'center'; g.fillStyle = '#ffcf4a'; g.fillText('⇄', h.x, h.y - h.h - 6 + Math.sin(t * 10)); }
    // статусы от врагов: горение, яд, замедление, шок, проклятие — значки над головой
    const st = h.status || {}, icons = [];
    if (st.burn > 0) icons.push('🔥'); if (st.poison > 0) icons.push('☠'); if (st.slow > 0) icons.push('🐌');
    if (st.shock > 0) icons.push('⚡'); if (st.curse > 0) icons.push('🌀');
    if (icons.length) {
      g.font = '11px "Segoe UI Emoji", sans-serif'; g.textAlign = 'center'; g.textBaseline = 'alphabetic';
      icons.forEach((ic, i) => g.fillText(ic, h.x + (i - (icons.length - 1) / 2) * 12, h.y - h.h - 12 + Math.sin(t * 6 + i) * 1.5));
    }
  }
  function drawNpcMark(g, n, t, active) {
    if (!n.mark) return;
    drawBang(g, n.x, n.y - 66, t, active ? '#9aa4b2' : '#ffcf4a');
  }
  // Жёлтый «!» над тем, к чему стоит подойти (задание, нетронутая станция данжа); y — низ знака.
  function drawBang(g, x, y, t, color) {
    g.font = 'bold 22px sans-serif'; g.textAlign = 'center'; g.textBaseline = 'alphabetic';
    g.fillStyle = color || '#ffcf4a'; g.strokeStyle = '#1a1228'; g.lineWidth = 3;
    const yy = y + Math.sin(t * 3) * 3;
    g.strokeText('!', x, yy); g.fillText('!', x, yy);
  }

  // Тайник разлома: заметен с питомцем «Лунный лис».
  function drawStashHint(g, c, t) {
    g.strokeStyle = 'rgba(201,182,255,' + (0.5 + Math.sin(t * 5) * 0.4) + ')'; g.lineWidth = 3;
    g.beginPath(); g.ellipse(c.x, c.y, 26, 13, 0, 0, U.TAU); g.stroke();
  }

  // Туман: экранная виньетка, сигналы атак под ней остаются видимыми.
  // Погода поверх сцены (экранные координаты): частицы по виду погоды и затемнение обзора в тумане и пепельной буре.
  // Затемнение рисуется один раз в маленький холст и растягивается — градиент каждый кадр дорог на телефоне.
  const WX = {
    rain: { n: 70, color: 'rgba(170,210,255,0.6)', shape: 'rain', vx: -90, vy: 560 },
    petalstorm: { n: 46, color: '#ffb7da', shape: 'petal', vx: 160, vy: 40 },
    wind: { n: 26, color: 'rgba(235,245,255,0.45)', shape: 'streak', vx: 520, vy: 30 },
    ash: { n: 60, color: '#9b8f88', shape: 'flake', vx: 60, vy: 50, tint: 'rgba(70,40,20,0.16)' },
    heat: { n: 24, color: '#ff9a4a', shape: 'ember', vx: 8, vy: -40, tint: 'rgba(255,120,40,0.08)' },
    stars: { n: 0, tint: 'rgba(20,20,60,0.12)' },
    eclipse: { n: 18, color: '#c9a2ff', shape: 'ember', vx: 0, vy: -14, tint: 'rgba(40,0,70,0.22)' },
    fog: { n: 0 },
  };
  let wxState = { world: null, id: null, parts: [], veil: {} };
  function veil(kind, vw, vh, R) {
    const key = kind + ':' + vw + 'x' + vh + ':' + R;
    if (wxState.veil[key]) return wxState.veil[key];
    const W = 200, H = Math.max(50, Math.round(200 * vh / vw)), c = document.createElement('canvas'), k = W / (vw * 2);
    c.width = W; c.height = H;
    const g = c.getContext('2d'), r0 = R * k * 0.55, r1 = Math.max(r0 + 4, R * k * 1.25);
    const col = kind === 'ash' ? '70,55,45' : '210,220,235';
    const grd = g.createRadialGradient(W / 2, H / 2, r0, W / 2, H / 2, r1);
    grd.addColorStop(0, 'rgba(' + col + ',0)'); grd.addColorStop(1, 'rgba(' + col + ',' + (kind === 'ash' ? 0.78 : 0.72) + ')');
    g.fillStyle = grd; g.fillRect(0, 0, W, H);
    return (wxState.veil[key] = c);
  }
  function drawWeather(g, world, vw, vh, t, zoom, at) {
    const id = world.weather;
    if (!id || world.kind !== 'dungeon') return;
    const S = world.D.sys.weather[id] || {}, cfg = WX[S.fx] || null;
    if (wxState.world !== world || wxState.id !== id) { wxState.world = world; wxState.id = id; wxState.parts = []; }
    const dt = Math.min(0.05, Math.max(0, t - (wxState.t || t))); wxState.t = t;
    if (cfg && cfg.tint) { g.fillStyle = cfg.tint; g.fillRect(0, 0, vw, vh); }
    if (cfg && cfg.n) {
      const P = wxState.parts, wx = world.wx || {}, dir = wx.wind ? Math.sign(Math.cos(wx.windA)) || 1 : 1;
      while (P.length < cfg.n) P.push({ x: Math.random() * vw, y: Math.random() * vh, s: 0.6 + Math.random() * 0.8, ph: Math.random() * 10 });
      g.save();
      for (const a of P) {
        a.ph += dt;
        a.x += (cfg.vx * dir + Math.sin(a.ph * 2) * 20) * dt * a.s; a.y += cfg.vy * dt * a.s;
        if (a.y > vh + 20) { a.y = -20; a.x = Math.random() * vw; } else if (a.y < -20) { a.y = vh + 20; a.x = Math.random() * vw; }
        if (a.x > vw + 30) a.x = -30; else if (a.x < -30) a.x = vw + 30;
        g.fillStyle = g.strokeStyle = cfg.color;
        if (cfg.shape === 'rain') { g.globalAlpha = 1; g.lineWidth = 1; g.beginPath(); g.moveTo(a.x, a.y); g.lineTo(a.x + cfg.vx * dir * 0.03, a.y + 16); g.stroke(); }
        else if (cfg.shape === 'streak') { g.globalAlpha = 0.5 + Math.sin(a.ph * 3) * 0.3; g.lineWidth = 1.2; g.beginPath(); g.moveTo(a.x, a.y); g.lineTo(a.x - 40 * dir * a.s, a.y - 2); g.stroke(); }
        else if (cfg.shape === 'petal') { g.globalAlpha = 0.85; g.save(); g.translate(a.x, a.y); g.rotate(a.ph * 3); g.beginPath(); g.ellipse(0, 0, 4 * a.s, 2 * a.s, 0, 0, U.TAU); g.fill(); g.restore(); }
        else if (cfg.shape === 'flake') { g.globalAlpha = 0.7; g.fillRect(a.x, a.y, 2.5 * a.s, 2.5 * a.s); }
        else { g.globalAlpha = 0.4 + Math.sin(a.ph * 4) * 0.35; g.beginPath(); g.arc(a.x, a.y, 1.8 * a.s, 0, U.TAU); g.fill(); }
      }
      g.restore();
    }
    // туман и пепельная буря: видно только вокруг героя
    const R = world.wx && world.wx.vision;
    if (R) {
      // холст пелены вдвое больше экрана, центр — на герое
      const c = veil(S.fx === 'ash' ? 'ash' : 'fog', vw, vh, Math.round(R * (zoom || 1)));
      const cx = at ? at[0] : vw / 2, cy = at ? at[1] : vh / 2;
      g.drawImage(c, cx - vw, cy - vh, vw * 2, vh * 2);
    }
  }

  // Праздник в лобби: падающие листья, снег, лепестки или светлячки (экранные координаты).
  const SEASON_FX = {
    leaves: { n: 34, colors: ['#e8822a', '#c8481a', '#ffb13b'], vx: 30, vy: 34, shape: 'leaf' },
    snow: { n: 70, colors: ['#ffffff', '#e8f4ff'], vx: 8, vy: 40, shape: 'snow' },
    petals: { n: 44, colors: ['#ffb7da', '#ffd6ea'], vx: 50, vy: 28, shape: 'petal' },
    fireflies: { n: 26, colors: ['#e8ff7a', '#fff3a0'], vx: 0, vy: -4, shape: 'glow' },
  };
  let seState = { key: null, parts: [], t: 0 };
  function drawSeason(g, world, vw, vh, t) {
    const S = world.season;
    if (!S || world.kind !== 'hub') return;
    const cfg = SEASON_FX[S.def.fx];
    if (!cfg) return;
    const key = S.key + ':' + vw + 'x' + vh;
    if (seState.key !== key) seState = { key, parts: [], t };
    const dt = Math.min(0.05, Math.max(0, t - seState.t)), P = seState.parts;
    seState.t = t;
    while (P.length < cfg.n) P.push({ x: Math.random() * vw, y: Math.random() * vh, s: 0.6 + Math.random() * 0.8, ph: Math.random() * 10, c: cfg.colors[P.length % cfg.colors.length] });
    g.save();
    for (const a of P) {
      a.ph += dt;
      a.x += (cfg.vx + Math.sin(a.ph * 1.7) * 18) * dt * a.s; a.y += (cfg.vy + (cfg.shape === 'glow' ? Math.cos(a.ph * 1.3) * 14 : 0)) * dt * a.s;
      if (a.y > vh + 20) { a.y = -20; a.x = Math.random() * vw; } else if (a.y < -20) { a.y = vh + 20; a.x = Math.random() * vw; }
      if (a.x > vw + 30) a.x = -30; else if (a.x < -30) a.x = vw + 30;
      g.fillStyle = a.c;
      if (cfg.shape === 'leaf' || cfg.shape === 'petal') {
        g.globalAlpha = 0.85; g.save(); g.translate(a.x, a.y); g.rotate(a.ph * (cfg.shape === 'leaf' ? 2 : 3));
        g.beginPath(); g.ellipse(0, 0, (cfg.shape === 'leaf' ? 4.5 : 4) * a.s, 2.1 * a.s, 0, 0, U.TAU); g.fill(); g.restore();
      } else if (cfg.shape === 'snow') { g.globalAlpha = 0.85; g.beginPath(); g.arc(a.x, a.y, 1.8 * a.s, 0, U.TAU); g.fill(); }
      else { g.globalAlpha = 0.35 + Math.sin(a.ph * 3) * 0.3; g.beginPath(); g.arc(a.x, a.y, 1.7 * a.s, 0, U.TAU); g.fill(); g.globalAlpha *= 0.4; g.beginPath(); g.arc(a.x, a.y, 4.5 * a.s, 0, U.TAU); g.fill(); }
    }
    g.restore();
  }

  // Щит у врагов рядом с кобольдом-щитоносцем.
  function drawShieldMark(g, e, t) {
    g.save(); g.globalAlpha = 0.35 + Math.sin(t * 4 + e.x) * 0.1; g.strokeStyle = '#7ac8ff'; g.lineWidth = 2;
    g.beginPath(); g.ellipse(e.x, e.y - e.h * 0.45, e.r * 1.6, e.h * 0.6, 0, 0, U.TAU); g.stroke(); g.restore();
  }
  return { drawShieldMark, drawPet, drawMount, mountSeat, mountTop, mountIconURL, drawMountIcon, drawProp, drawArenaFloor, drawArenaObj, drawTurret, drawEnemyMarks, drawHeroMarks, drawNpcMark, drawBang, drawStashHint, drawWeather, drawSeason };
})();
