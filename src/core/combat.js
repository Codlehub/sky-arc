// Расчёт урона, стихии, статусы и геометрия опасных зон (телеграфов).
SA.Combat = (function () {
  const U = SA.U;
  let D = null;
  const init = (data) => { D = data; };

  // Множитель стихии атаки против стихии цели.
  function elementMult(atkEl, defEl) {
    if (!atkEl || !defEl || !D.elements[atkEl]) return 1;
    const e = D.elements[atkEl];
    if (e.strong.includes(defEl)) return D.elementMult.strong;
    if (e.resisted.includes(defEl)) return D.elementMult.weak;
    return 1;
  }

  // Удар игрока по врагу. Возвращает {dmg, crit, weak, resist}.
  function playerHit(player, target, baseMult, opts) {
    opts = opts || {};
    const el = opts.el || player.weapon.el;
    let m = baseMult * player.weapon.atk * player.dmgMul;
    let em = elementMult(el, target.el);
    if (el === 'lightning' && target.status.wet > 0) em *= D.elementMult.wetLightning;
    if (player.elBonus && player.elBonus[el]) em *= player.elBonus[el];   // погода и стихийный прилив
    em = Math.min(em, D.elementMult.cap);
    m *= em;
    if (em > 1.01 && player.tal && player.tal.weak) m *= 1 + player.tal.weak;   // талант «Знание слабостей»
    if (target.status.mark > 0) m *= 1.2;
    if (target.status.curse > 0) m *= 1 + 0.08 * target.status.curseStacks;
    if (target.status.corrupt > 0) m *= 1.12;
    if (target.status.exposed > 0) m *= 1.1;
    if (target.status.sunder > 0) m *= 1 + 0.04 * target.status.sunderStacks;
    if (target.vulnTime > 0) m *= 1.5;
    if (player.buffTime > 0) m *= player.buffMult;
    if (player.decoyBuff > 0 && !opts.noBuff) { m *= 1.5; player.decoyBuff--; }
    // фронтальная защита (стражи)
    if (target.front && !opts.ignoreFront) {
      const a = U.angTo(target.x, target.y, player.x, player.y);
      if (Math.abs(U.angDiff(target.face, a)) < 0.9) m *= target.front;
    }
    if (target.shieldTime > 0) m *= 0.25;
    // крит: базовые 5%, удар в спину +15 п.п., максимум 40%
    let critChance = 0.05 + (player.weapon.critBonus || 0) + (player.critBonus || 0);
    const behind = Math.abs(U.angDiff(target.face, U.angTo(target.x, target.y, player.x, player.y))) > 2.2;
    if (behind) critChance += 0.15;
    if (target.status.mark > 0) critChance += 0.1;
    critChance = Math.min(critChance, 0.4);
    const crit = Math.random() < critChance;
    if (crit) m *= 1.5;
    m *= 0.9 + Math.random() * 0.2;
    return { dmg: Math.max(1, Math.round(m)), crit, weak: em > 1.01, resist: em < 0.99, el };
  }

  // Урон игроку с учётом защиты брони.
  function playerTakes(player, raw) {
    const def = player.def || 0;
    return Math.max(1, Math.round(raw * 100 / (100 + def)));
  }

  // Наложение стихийного эффекта (до 3 стаков, 6 с; у боссов контроль короче).
  function applyElement(target, el, dmg, isBoss) {
    const s = target.status;
    switch (D.elements[el] && D.elements[el].effect) {
      case 'burn': s.burn = 6; s.burnStacks = Math.min(3, (s.burnStacks || 0) + 1); s.burnDps = Math.max(s.burnDps || 0, dmg * 0.12); s.wet = 0; break;
      case 'wet': s.wet = 4; s.burn = 0; break;
      case 'root': if (!isBoss || !(s.ccImmune > 0)) { s.slow = isBoss ? 0.5 : 2; s.slowPct = 0.3; if (isBoss) s.ccImmune = 8; } break;
      case 'toxin': s.toxin = 6; s.toxinStacks = Math.min(3, (s.toxinStacks || 0) + 1); s.toxinDps = Math.max(s.toxinDps || 0, dmg * 0.1); break;
      case 'curse': s.curse = 6; s.curseStacks = Math.min(3, (s.curseStacks || 0) + 1); break;
      case 'corrupt': s.corrupt = 6; break;   // порча: +12% входящего урона (playerHit)
      case 'cleanse':   // свет: ослепление — обычных врагов на миг оглушает, боссы открываются (+10% урона)
        if (!isBoss) { if (Math.random() < 0.15) s.stun = Math.max(s.stun || 0, 0.4); } else s.exposed = 3;
        break;
      default: break;
    }
    // стихии без своего ключа эффекта
    if (el === 'fey' && !isBoss) { s.slow = Math.max(s.slow || 0, 1.2); s.slowPct = Math.max(s.slowPct || 0, 0.25); if (Math.random() < 0.08) s.stun = Math.max(s.stun || 0, 0.6); }   // пыльца фей
    if (el === 'dragon') { s.sunder = 8; s.sunderStacks = Math.min(5, (s.sunderStacks || 0) + 1); }   // раскол брони: +4% урона за стак
  }

  // ---------- геометрия зон ----------
  // shape: {kind:'circle',x,y,r} | {kind:'ring',x,y,r1,r2,gapA,gapW} | {kind:'cone',x,y,r,a,w}
  //        | {kind:'line',x,y,a,len,w} | {kind:'arc',x,y,r,a,w} (то же, что cone)
  function inShape(s, px, py, pr) {
    pr = pr || 0;
    const dx = px - s.x, dy = py - s.y, d = Math.hypot(dx, dy);
    switch (s.kind) {
      case 'circle': return d <= s.r + pr;
      case 'ring': {
        if (d < s.r1 - pr || d > s.r2 + pr) return false;
        if (s.gapW) { const a = Math.atan2(dy, dx); if (Math.abs(U.angDiff(s.gapA, a)) < s.gapW / 2) return false; }
        return true;
      }
      case 'cone': case 'arc': {
        if (d > s.r + pr) return false;
        if (d < pr + 4) return true;
        const a = Math.atan2(dy, dx);
        return Math.abs(U.angDiff(s.a, a)) <= s.w / 2 + Math.atan2(pr, d);
      }
      case 'line': {
        const ca = Math.cos(s.a), sa = Math.sin(s.a);
        const along = dx * ca + dy * sa, across = -dx * sa + dy * ca;
        return along >= -pr && along <= s.len + pr && Math.abs(across) <= s.w / 2 + pr;
      }
      default: return false;
    }
  }

  return { init, elementMult, playerHit, playerTakes, applyElement, inShape };
})();
