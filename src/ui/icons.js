// Иконки предметов: настоящие из атласов, где есть, иначе процедурные (по классу оружия / цвету материала).
SA.UIIcons = (function () {
  const cache = {};
  let D = null;
  const init = (data) => { D = data; };

  function canvas(size) { const c = document.createElement('canvas'); c.width = c.height = size || 48; return c; }

  function drawWeapon(g, cls, color) {
    g.lineCap = 'round'; g.lineJoin = 'round';
    const steel = '#dfe6ee', wood = '#8a5a2b';
    switch (cls) {
      case 'bow':
        g.strokeStyle = wood; g.lineWidth = 4; g.beginPath(); g.arc(30, 24, 18, Math.PI * 0.62, Math.PI * 1.38); g.stroke();
        g.strokeStyle = '#eee'; g.lineWidth = 1; g.beginPath(); g.moveTo(16, 10); g.lineTo(16, 38); g.stroke();
        g.strokeStyle = color; g.lineWidth = 2; g.beginPath(); g.moveTo(14, 24); g.lineTo(40, 24); g.stroke();
        g.fillStyle = color; g.beginPath(); g.moveTo(44, 24); g.lineTo(38, 20); g.lineTo(38, 28); g.fill();
        break;
      case 'spear':
        g.strokeStyle = wood; g.lineWidth = 3; g.beginPath(); g.moveTo(8, 42); g.lineTo(36, 14); g.stroke();
        g.fillStyle = color; g.beginPath(); g.moveTo(44, 5); g.lineTo(33, 12); g.lineTo(38, 17); g.closePath(); g.fill();
        break;
      case 'hammer': case 'mace':
        g.strokeStyle = wood; g.lineWidth = 4; g.beginPath(); g.moveTo(10, 40); g.lineTo(30, 18); g.stroke();
        g.fillStyle = steel; g.save(); g.translate(32, 15); g.rotate(-0.8);
        if (cls === 'hammer') g.fillRect(-11, -6, 22, 12); else { g.beginPath(); g.arc(0, 0, 8, 0, Math.PI * 2); g.fill(); }
        g.fillStyle = color; g.fillRect(-3, -3, 6, 6); g.restore();
        break;
      case 'dagger':
        for (const off of [-5, 5]) {
          g.save(); g.translate(24 + off, 24); g.rotate(-0.8 + off * 0.04);
          g.fillStyle = steel; g.beginPath(); g.moveTo(0, -18); g.lineTo(4, -2); g.lineTo(-4, -2); g.closePath(); g.fill();
          g.fillStyle = color; g.fillRect(-6, -2, 12, 3); g.fillStyle = wood; g.fillRect(-2, 1, 4, 9); g.restore();
        }
        break;
      case 'staff': case 'wand':
        g.strokeStyle = wood; g.lineWidth = cls === 'staff' ? 4 : 3; g.beginPath(); g.moveTo(10, 42); g.lineTo(34, 14); g.stroke();
        g.fillStyle = color; g.shadowColor = color; g.shadowBlur = 8; g.beginPath(); g.arc(36, 12, cls === 'staff' ? 7 : 5, 0, Math.PI * 2); g.fill();
        break;
      default:
        g.save(); g.translate(24, 24); g.rotate(-0.8);
        g.fillStyle = steel; g.fillRect(-3, -20, 6, 26); g.fillStyle = color; g.fillRect(-9, 5, 18, 4); g.fillStyle = wood; g.fillRect(-2, 9, 4, 10);
        g.restore();
    }
  }

  function drawGem(g, color, shape) {
    g.fillStyle = color; g.strokeStyle = 'rgba(0,0,0,0.6)'; g.lineWidth = 2;
    g.shadowColor = color; g.shadowBlur = 8;
    g.beginPath();
    if (shape === 1) { g.arc(24, 26, 12, 0, Math.PI * 2); }
    else if (shape === 2) { g.moveTo(24, 8); g.lineTo(38, 24); g.lineTo(24, 40); g.lineTo(10, 24); g.closePath(); }
    else { g.moveTo(16, 12); g.lineTo(34, 12); g.lineTo(40, 22); g.lineTo(24, 40); g.lineTo(8, 22); g.closePath(); }
    g.fill(); g.shadowBlur = 0; g.stroke();
    g.fillStyle = 'rgba(255,255,255,0.55)'; g.beginPath(); g.ellipse(19, 18, 4, 2.5, -0.5, 0, Math.PI * 2); g.fill();
  }

  // Процедурная иконка (canvas, не «загрязнённый» — годится и для DOM через dataURL).
  function procedural(id) {
    const c = canvas(48), g = c.getContext('2d');
    const w = D.weapons[id], a = D.armor[id], m = D.materials[id], s = D.skills[id], sd = D.seeds && D.seeds[id];
    if (sd) {   // семя: мешочек с ростком, цвет растения
      g.fillStyle = '#8a5a32'; g.beginPath(); g.ellipse(24, 32, 13, 11, 0, 0, Math.PI * 2); g.fill();
      g.fillStyle = '#a8784a'; g.beginPath(); g.ellipse(21, 29, 6, 4, -0.5, 0, Math.PI * 2); g.fill();
      g.fillStyle = '#5e3a1a'; g.fillRect(16, 21, 16, 4);
      g.strokeStyle = '#3c8a2a'; g.lineWidth = 3; g.beginPath(); g.moveTo(24, 21); g.quadraticCurveTo(22, 12, 26, 6); g.stroke();
      g.fillStyle = sd.color || '#7ac84a'; g.beginPath(); g.ellipse(30, 9, 6, 3.5, -0.5, 0, Math.PI * 2); g.ellipse(19, 13, 5, 3, 0.5, 0, Math.PI * 2); g.fill();
    } else if (w) drawWeapon(g, w.cls, D.elements[w.el].color);
    else if (a) { g.fillStyle = '#8fa3b8'; g.beginPath(); g.moveTo(24, 6); g.lineTo(40, 12); g.lineTo(36, 34); g.lineTo(24, 42); g.lineTo(12, 34); g.lineTo(8, 12); g.closePath(); g.fill(); }
    else if (m) drawGem(g, m.color, id.length % 3);
    else if (s) {
      g.fillStyle = s.type === 'ult' ? '#ffd23f' : '#9fe3ff';
      g.beginPath(); g.arc(24, 24, 20, 0, Math.PI * 2); g.fill();
      if (s.color || s.el) { g.strokeStyle = s.color || D.elements[s.el].color; g.lineWidth = 3; g.beginPath(); g.arc(24, 24, 18, 0, Math.PI * 2); g.stroke(); }   // кольцо стихии
      g.fillStyle = '#1a1f2e'; g.font = 'bold 22px sans-serif'; g.textAlign = 'center'; g.textBaseline = 'middle';
      g.fillText(skillGlyph(s.kind), 24, 26);
    } else { g.fillStyle = '#888'; g.fillRect(12, 12, 24, 24); }
    return c;
  }
  function skillGlyph(kind) {
    return { dashStrike: '➶', decoy: '✧', arc: '⟆', dashThrough: '»', nova: '✺', pierceShot: '➹', dashCloud: '❀', crescent: '☾', dashChain: 'ϟ', sealNova: '✪', nineFire: '❉',
      barrage: '⁂', blink: '↯', healNova: '✚', vortex: '◎', strikes: 'ϟ', cone: '◭', guard: '⛨', whirl: '✲', turret: '♜', bolt: '●', wave: '≈', rush: '»', leap: '⤒', beam: '│' }[kind] || '★';
  }

  function realIconKey(id) {
    if (D.icons['art_' + id]) return 'art_' + id;   // нарисованная иконка предмета, семени или навыка (tools/cut_icons24.py)
    const def = D.weapons[id] || D.armor[id] || D.consumables[id] || D.materials[id] || (D.pickups && D.pickups[id]) || (D.seeds && D.seeds[id]);
    if (!def) return null;
    if (def.icon) return def.icon;
    // своя иконка вида оружия (tools/draw_weapons.py), иначе — иконка класса
    if (D.weapons[id]) return D.icons['wpn_' + id] ? 'wpn_' + id : D.classes[def.cls].icon;
    return null;
  }

  // Для canvas: картинка или процедурная иконка
  function iconFor(id) {
    const key = realIconKey(id);
    if (key) { const img = SA.Assets.icon(key); if (img) return img; }
    if (!cache[id]) cache[id] = procedural(id);
    return cache[id];
  }
  // Для DOM: <img> с путём или dataURL
  function html(id, cls) {
    const key = realIconKey(id);
    const def = D.weapons[id] || D.armor[id];
    const hue = def && D.weapons[id] ? ' style="filter: drop-shadow(0 0 4px ' + D.elements[def.el].color + ')"' : '';
    if (key && D.icons[key]) return '<img class="' + (cls || 'ico') + '" src="' + D.icons[key] + '"' + hue + '>';
    if (!cache['url_' + id]) cache['url_' + id] = (cache[id] || (cache[id] = procedural(id))).toDataURL();
    return '<img class="' + (cls || 'ico') + '" src="' + cache['url_' + id] + '">';
  }

  return { init, iconFor, html };
})();
