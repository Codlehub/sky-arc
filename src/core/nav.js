// Навигационная сетка карты: проходимость, запас до стены (clearance), движение со скольжением,
// поле потока для монстров, безопасные точки спавна/лута.
// Мировые координаты = пиксели исходной картинки карты.
SA.NavGrid = (function () {
  const U = SA.U;

  // json — в пикселях картинки карты; мир крупнее в scale раз (персонажи заметно меньше дорог и комнат).
  function NavGrid(json) {
    const S = this.scale = json.scale || 1;
    this.map = json.map;
    this.w = json.w; this.h = json.h; this.cell = json.cell * S;
    this.pxW = (json.imgW || json.w * json.cell) * S;
    this.pxH = (json.imgH || json.h * json.cell) * S;
    this.rooms = (json.rooms || []).map((r) => Object.assign({}, r, { x: r.x * S, y: r.y * S, r: r.r * S }));
    this.points = {};
    for (const k in (json.points || {})) this.points[k] = [json.points[k][0] * S, json.points[k][1] * S];
    this.start = [json.start[0] * S, json.start[1] * S];
    const n = this.w * this.h;
    this.walk = new Uint8Array(n);
    this.proc = json.proc || null;   // процедурная карта (SA.ProcGen): тайлы и декор для отрисовки
    this.heroSpots = json.heroSpots || [];
    this.plots = json.plots || [];   // грядки сада в лобби
    if (json.walkArr) this.walk.set(json.walkArr);
    else if (json.walkRLE) {
      // строки как массивы длин серий, начиная с «0»
      for (let y = 0; y < this.h; y++) {
        const runs = json.walkRLE[y]; let x = 0, v = 0;
        for (const len of runs) { if (v) this.walk.fill(1, y * this.w + x, y * this.w + x + len); x += len; v ^= 1; }
      }
    } else {
      for (let y = 0; y < this.h; y++) {
        const row = json.walk[y];
        for (let x = 0; x < this.w; x++) this.walk[y * this.w + x] = row.charCodeAt(x) === 49 ? 1 : 0;
      }
    }
    this.clr = computeClearance(this.walk, this.w, this.h, this.cell);
    this.extraBlock = null;   // функция (x,y,r) -> true, если точка заблокирована барьером комнаты
    this.reach = null;        // клетки, достижимые героем от старта
  }

  // Chamfer 3-4: расстояние (px) от центра клетки до ближайшей непроходимой клетки. Край карты — стена.
  function computeClearance(walk, w, h, cell) {
    const INF = 1e9;
    const d = new Float32Array(w * h);
    for (let i = 0; i < w * h; i++) d[i] = walk[i] ? INF : 0;
    const get = (x, y) => (x < 0 || y < 0 || x >= w || y >= h ? 0 : d[y * w + x]);
    for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
      const i = y * w + x; if (!d[i]) continue;
      d[i] = Math.min(d[i], get(x - 1, y) + 3, get(x, y - 1) + 3, get(x - 1, y - 1) + 4, get(x + 1, y - 1) + 4);
    }
    for (let y = h - 1; y >= 0; y--) for (let x = w - 1; x >= 0; x--) {
      const i = y * w + x; if (!d[i]) continue;
      d[i] = Math.min(d[i], get(x + 1, y) + 3, get(x, y + 1) + 3, get(x + 1, y + 1) + 4, get(x - 1, y + 1) + 4);
    }
    for (let i = 0; i < w * h; i++) d[i] = d[i] / 3 * cell;
    return d;
  }

  const P = NavGrid.prototype;

  P.cx = function (x) { return Math.floor(x / this.cell); };
  P.cy = function (y) { return Math.floor(y / this.cell); };
  P.inside = function (cx, cy) { return cx >= 0 && cy >= 0 && cx < this.w && cy < this.h; };
  P.isWalk = function (x, y) {
    const cx = this.cx(x), cy = this.cy(y);
    return this.inside(cx, cy) && this.walk[cy * this.w + cx] === 1;
  };
  P.clearAt = function (x, y) {
    const cx = this.cx(x), cy = this.cy(y);
    return this.inside(cx, cy) ? this.clr[cy * this.w + cx] : 0;
  };
  // Может ли круг радиуса r стоять в точке (тот же критерий, что в tools/build_nav.py).
  P.free = function (x, y, r) {
    if (this.clearAt(x, y) < r) return false;
    if (this.extraBlock && this.extraBlock(x, y, r)) return false;
    return true;
  };

  // Движение круга на (dx,dy) со скольжением вдоль стен: прямо → по осям → с поворотом до ±80°.
  // Благодаря поворотам герой плавно «обтекает» изгибы дороги и не застревает на углах.
  const ROT = [0.35, -0.35, 0.7, -0.7, 1.05, -1.05, 1.4, -1.4];
  P.move = function (ent, dx, dy) {
    const len = Math.hypot(dx, dy);
    if (len < 1e-6) return false;
    const steps = Math.max(1, Math.ceil(len / (this.cell * 0.5)));
    const sx = dx / steps, sy = dy / steps;
    let moved = false;
    for (let s = 0; s < steps; s++) {
      if (!this.step(ent, sx, sy)) break;
      moved = true;
    }
    return moved;
  };
  // Герой (reachOnly) дополнительно ограничен проверенной зоной достижимости: не проскользнёт
  // по диагонали в карман, связанный с остальной картой только углом клетки.
  P.freeFor = function (ent, x, y) {
    return this.free(x, y, ent.r) && (!ent.reachOnly || this.isReach(x, y));
  };
  P.step = function (ent, dx, dy) {
    const x = ent.x, y = ent.y;
    if (!this.freeFor(ent, x, y)) {        // вытолкнуть, если оказались в стене (например, после барьера)
      const p = this.nearestFree(x, y, ent.r, 8, ent.reachOnly ? (px, py) => this.isReach(px, py) : null);
      if (p) { ent.x = p[0]; ent.y = p[1]; }
      return false;
    }
    // идёт начатый обход: пока впереди нет свободного пути, продолжаем манёвр, а не лезем обратно в выемку
    if (ent.steer && ent.steerSteps > 0) {
      ent.steerSteps--;
      const L0 = Math.hypot(dx, dy);
      if (!this.clearAhead(ent, x, y, dx / L0, dy / L0) && this.steerMove(ent, dx, dy)) return true;
    }
    if (this.freeFor(ent, x + dx, y + dy)) { ent.x += dx; ent.y += dy; return true; }
    const ax = Math.abs(dx) >= Math.abs(dy);
    const tries = ax ? [[dx, 0], [0, dy]] : [[0, dy], [dx, 0]];
    for (const [tx, ty] of tries) {
      if ((tx || ty) && Math.hypot(tx, ty) > 0.15 * Math.hypot(dx, dy) && this.freeFor(ent, x + tx, y + ty)) {
        ent.x += tx; ent.y += ty; return true;
      }
    }
    const a = Math.atan2(dy, dx), L = Math.hypot(dx, dy);
    for (const da of ROT) {
      const k = Math.cos(da);
      const nx = Math.cos(a + da) * L * k, ny = Math.sin(a + da) * L * k;
      if (this.freeFor(ent, x + nx, y + ny)) { ent.x += nx; ent.y += ny; return true; }
    }
    // Автообход: упёрлись в препятствие (колонна, кристалл, угол) — ищем, в какую сторону вбок
    // ближе всего освобождается путь вперёд, и соскальзываем туда. Сторона запоминается, чтобы не дёргаться.
    if (ent.steer && this.steerMove(ent, dx, dy)) { ent.steerSteps = 40; return true; }
    return false;
  };

  // Свободен ли путь вперёд на ~60 px мира (а не только на один шаг).
  P.clearAhead = function (ent, x, y, ux, uy) {
    const inc = this.cell * 0.5, n = Math.ceil(60 / inc);
    for (let i = 1; i <= n; i++) if (!this.freeFor(ent, x + ux * inc * i, y + uy * inc * i)) return false;
    return true;
  };
  // Автообход препятствия: ищем ближайший сдвиг вбок (при необходимости — после отступа назад, если стоим
  // в выемке «П»), откуда путь вперёд свободен; делаем один шаг этого манёвра. Сторона запоминается.
  P.steerMove = function (ent, dx, dy) {
    const x = ent.x, y = ent.y, L = Math.hypot(dx, dy);
    const ux = dx / L, uy = dy / L, inc = this.cell * 0.5, maxK = Math.ceil(320 / inc), maxB = Math.ceil(80 / inc);
    const probe = (ox, oy, sgn) => {
      const nx = -uy * sgn, ny = ux * sgn;
      for (let k = 1; k <= maxK; k++) {
        const px = ox + nx * inc * k, py = oy + ny * inc * k;
        if (!this.freeFor(ent, px, py)) return Infinity;              // вбок упёрлись в стену
        if (this.clearAhead(ent, px, py, ux, uy)) return k;
      }
      return Infinity;
    };
    let best = null;
    for (let b = 0; b <= maxB; b++) {
      const ox = x - ux * inc * b, oy = y - uy * inc * b;
      if (b > 0 && !this.freeFor(ent, ox, oy)) break;                  // назад тоже стена
      for (const sgn of [1, -1]) {
        const k = probe(ox, oy, sgn);
        if (k === Infinity) continue;
        let cost = k + b * 2;
        if (sgn === ent.steerSide) cost -= 3;                           // держимся выбранной стороны
        if (!best || cost < best.cost) best = { cost, b, sgn };
      }
      if (best && best.b <= b) break;
    }
    if (!best) return false;
    ent.steerSide = best.sgn;
    const sx = best.b > 0 ? -ux * L : -uy * best.sgn * L, sy = best.b > 0 ? -uy * L : ux * best.sgn * L;
    if (this.freeFor(ent, x + sx, y + sy)) { ent.x += sx; ent.y += sy; return true; }
    return false;
  };

  // Ближайшая свободная точка (BFS по клеткам) в пределах maxCells клеток; опционально — фильтр.
  P.nearestFree = function (x, y, r, maxCells, filter) {
    const w = this.w, cell = this.cell;
    let sx = U.clamp(this.cx(x), 0, w - 1), sy = U.clamp(this.cy(y), 0, this.h - 1);
    const seen = new Set([sy * w + sx]);
    let q = [[sx, sy]];
    for (let d = 0; d <= maxCells && q.length; d++) {
      let best = null, bd = Infinity;
      for (const [cx, cy] of q) {
        const px = cx * cell + cell / 2, py = cy * cell + cell / 2;
        if (this.free(px, py, r) && (!filter || filter(px, py, cx, cy))) {
          const dd = U.dist2(px, py, x, y);
          if (dd < bd) { bd = dd; best = [px, py]; }
        }
      }
      if (best) return best;
      const nq = [];
      for (const [cx, cy] of q) {
        for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
          const nx = cx + ox, ny = cy + oy;
          if (!this.inside(nx, ny)) continue;
          const k = ny * w + nx;
          if (!seen.has(k)) { seen.add(k); nq.push([nx, ny]); }
        }
      }
      q = nq;
    }
    return null;
  };

  // Клетки, куда герой реально может дойти от точки входа (с учётом ширины проходов).
  P.computeReach = function (x, y, r) {
    const w = this.w, h = this.h;
    const reach = new Uint8Array(w * h);
    const s = this.nearestFree(x, y, r, 40) || [x, y];
    const sx = this.cx(s[0]), sy = this.cy(s[1]);
    const q = [sy * w + sx]; reach[q[0]] = 1;
    while (q.length) {
      const i = q.pop(), cx = i % w, cy = (i / w) | 0;
      for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const nx = cx + ox, ny = cy + oy;
        if (!this.inside(nx, ny)) continue;
        const k = ny * w + nx;
        if (!reach[k] && this.clr[k] >= r) { reach[k] = 1; q.push(k); }
      }
    }
    this.reach = reach;
    return reach;
  };
  P.isReach = function (x, y) {
    if (!this.reach) return true;
    const cx = this.cx(x), cy = this.cy(y);
    if (!this.inside(cx, cy)) return false;
    const i = cy * this.w + cx;
    return this.reach[i] === 1 && (!this.localReach || this.localReach[i] === 1);
  };
  // Комната данжа: её пол — связная область проходимых клеток вокруг центра, ограниченная
  // стенами карты (и окружностью r×1.25 там, где стен нет). «Двери» — клетки сразу за краем области
  // на проходах наружу; при закрытой комнате они непроходимы. doorDist — расстояние (в клетках) от дверей.
  P.computeRoomRegion = function (room) {
    const w = this.w, h = this.h, cell = this.cell, R = room.r * 1.8;
    const inC = (cx, cy) => U.dist(cx * cell + cell / 2, cy * cell + cell / 2, room.x, room.y) <= R;
    const okReach = (k) => this.reach ? this.reach[k] === 1 : this.walk[k] === 1;
    const s = this.nearestFree(room.x, room.y, 1, 30, (px, py) => okReach(this.cy(py) * w + this.cx(px))) || [room.x, room.y];
    const s0 = this.cy(s[1]) * w + this.cx(s[0]);
    // 1) порог ширины: «комната» — где запас до стены большой, проход — где он мал
    let c0 = 0;
    const rr = Math.ceil(room.r * 0.5 / cell), scx = s0 % w, scy = (s0 / w) | 0;
    for (let oy = -rr; oy <= rr; oy++) for (let ox = -rr; ox <= rr; ox++) {
      const nx = scx + ox, ny = scy + oy;
      if (nx >= 0 && ny >= 0 && nx < w && ny < h && okReach(ny * w + nx)) c0 = Math.max(c0, this.clr[ny * w + nx]);
    }
    const T = U.clamp(c0 * 0.72, 2.5 * cell, 6 * cell);
    // 2) ядро: заливка по широким клеткам
    const core = new Uint8Array(w * h);
    let start = s0;
    if (this.clr[start] < T) { // центр в узком месте — стартуем из самой широкой клетки рядом
      let best = -1;
      for (let oy = -rr; oy <= rr; oy++) for (let ox = -rr; ox <= rr; ox++) {
        const k = (scy + oy) * w + scx + ox;
        if (scx + ox >= 0 && scy + oy >= 0 && scx + ox < w && scy + oy < h && okReach(k) && (best < 0 || this.clr[k] > this.clr[best])) best = k;
      }
      if (best >= 0) start = best;
    }
    const st = [start]; core[start] = 1;
    while (st.length) {
      const i = st.pop(), cx = i % w, cy = (i / w) | 0;
      for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const nx = cx + ox, ny = cy + oy, k = ny * w + nx;
        if (nx < 0 || ny < 0 || nx >= w || ny >= h || core[k] || !okReach(k) || this.clr[k] < T || !inC(nx, ny)) continue;
        core[k] = 1; st.push(k);
      }
    }
    // 3) расширение ядра до стен: + ceil(T/cell)+1 клеток по проходимому полу (двери встают в начале прохода)
    const region = new Uint8Array(w * h);
    const grow = Math.ceil(T / cell) + 1;
    let front = [];
    for (let i = 0; i < w * h; i++) if (core[i]) { region[i] = 1; front.push(i); }
    for (let step = 0; step < grow; step++) {
      const nf = [];
      for (const i of front) {
        const cx = i % w, cy = (i / w) | 0;
        for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
          const nx = cx + ox, ny = cy + oy, k = ny * w + nx;
          if (nx < 0 || ny < 0 || nx >= w || ny >= h || region[k] || !okReach(k) || !inC(nx, ny)) continue;
          region[k] = 1; nf.push(k);
        }
      }
      front = nf;
    }
    // 4) закутки: участки пола снаружи зоны, которые никуда дальше не ведут (замкнуты внутри круга),
    //    присоединяются к комнате — тогда двери остаются только на настоящих выходах
    const seenO = new Uint8Array(w * h);
    for (let i0 = 0; i0 < w * h; i0++) {
      if (region[i0] || seenO[i0] || !okReach(i0) || !inC(i0 % w, (i0 / w) | 0)) continue;
      const comp = [], st2 = [i0]; seenO[i0] = 1; let touchesRoom = false, leaks = false;
      while (st2.length) {
        const i = st2.pop(), cx = i % w, cy = (i / w) | 0; comp.push(i);
        for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
          const nx = cx + ox, ny = cy + oy, k = ny * w + nx;
          if (nx < 0 || ny < 0 || nx >= w || ny >= h || !okReach(k)) continue;
          if (region[k]) { touchesRoom = true; continue; }
          if (!inC(nx, ny)) { leaks = true; continue; }
          if (!seenO[k]) { seenO[k] = 1; st2.push(k); }
        }
      }
      if (touchesRoom && !leaks) for (const i of comp) region[i] = 1;
    }
    const cells = [];
    for (let i = 0; i < w * h; i++) if (region[i]) cells.push(i);
    // клетки дверей: проходимые соседи области, лежащие снаружи
    const outer = new Set();
    for (const i of cells) {
      const cx = i % w, cy = (i / w) | 0;
      for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const nx = cx + ox, ny = cy + oy, k = ny * w + nx;
        if (nx >= 0 && ny >= 0 && nx < w && ny < h && !region[k] && okReach(k)) outer.add(k);
      }
    }
    // группируем в отдельные двери (связные отрезки)
    const doors = [], seen = new Set();
    for (const k of outer) {
      if (seen.has(k)) continue;
      const seg = [], st = [k]; seen.add(k);
      while (st.length) {
        const i = st.pop(); seg.push(i);
        const cx = i % w, cy = (i / w) | 0;
        for (let oy = -1; oy <= 1; oy++) for (let ox = -1; ox <= 1; ox++) {
          const n = (cy + oy) * w + cx + ox;
          if (outer.has(n) && !seen.has(n)) { seen.add(n); st.push(n); }
        }
      }
      let sx = 0, sy = 0;
      for (const i of seg) { sx += i % w; sy += (i / w) | 0; }
      doors.push({ cells: seg, x: (sx / seg.length) * cell + cell / 2, y: (sy / seg.length) * cell + cell / 2 });
    }
    // расстояние от дверей внутри комнаты (для безопасного закрытия и спавна не у входа)
    const doorDist = new Int16Array(w * h).fill(-1);
    let qd = [];
    for (const d of doors) for (const i of d.cells) {
      const cx = i % w, cy = (i / w) | 0;
      for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const k = (cy + oy) * w + cx + ox;
        if (region[k] && doorDist[k] < 0) { doorDist[k] = 1; qd.push(k); }
      }
    }
    let maxD = 1;
    while (qd.length) {
      const nq = [];
      for (const i of qd) {
        const cx = i % w, cy = (i / w) | 0;
        for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
          const k = (cy + oy) * w + cx + ox;
          if (region[k] && doorDist[k] < 0) { doorDist[k] = doorDist[i] + 1; maxD = Math.max(maxD, doorDist[k]); nq.push(k); }
        }
      }
      qd = nq;
    }
    for (const i of cells) if (doorDist[i] < 0) doorDist[i] = 99;   // комната без дверей (тупик)
    return { region, cells, doors, doorDist, maxDoorDist: maxD };
  };
  // Комната-прямоугольник процедурной карты: пол — все проходимые клетки прямоугольника, двери — клетки
  // коридоров сразу за его краем. Формат тот же, что у computeRoomRegion.
  P.rectRegion = function (rect) {
    const w = this.w, h = this.h, cell = this.cell;
    const x0 = Math.round(rect[0] / cell), y0 = Math.round(rect[1] / cell), x1 = Math.round(rect[2] / cell) - 1, y1 = Math.round(rect[3] / cell) - 1;
    const region = new Uint8Array(w * h), cells = [];
    for (let y = y0; y <= y1; y++) for (let x = x0; x <= x1; x++) {
      const k = y * w + x;
      if (this.walk[k]) { region[k] = 1; cells.push(k); }
    }
    const outer = [];
    const seen = new Uint8Array(w * h);
    for (const i of cells) {
      const cx = i % w, cy = (i / w) | 0;
      for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const nx = cx + ox, ny = cy + oy, k = ny * w + nx;
        if (nx >= 0 && ny >= 0 && nx < w && ny < h && !region[k] && this.walk[k] && !seen[k]) { seen[k] = 1; outer.push(k); }
      }
    }
    // двери: связные отрезки клеток снаружи
    const doors = [], used = new Uint8Array(w * h);
    for (const k of outer) {
      if (used[k]) continue;
      const seg = [], st = [k]; used[k] = 1;
      while (st.length) {
        const i = st.pop(); seg.push(i);
        const cx = i % w, cy = (i / w) | 0;
        for (let oy = -1; oy <= 1; oy++) for (let ox = -1; ox <= 1; ox++) {
          const n = (cy + oy) * w + cx + ox;
          if (seen[n] && !used[n]) { used[n] = 1; st.push(n); }
        }
      }
      let sx = 0, sy = 0;
      for (const i of seg) { sx += i % w; sy += (i / w) | 0; }
      doors.push({ cells: seg, x: (sx / seg.length) * cell + cell / 2, y: (sy / seg.length) * cell + cell / 2 });
    }
    const doorDist = new Int16Array(w * h).fill(-1);
    let q = [], maxD = 1;
    for (const d of doors) for (const i of d.cells) {
      const cx = i % w, cy = (i / w) | 0;
      for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const k = (cy + oy) * w + cx + ox;
        if (region[k] && doorDist[k] < 0) { doorDist[k] = 1; q.push(k); }
      }
    }
    while (q.length) {
      const nq = [];
      for (const i of q) {
        const cx = i % w, cy = (i / w) | 0;
        for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
          const k = (cy + oy) * w + cx + ox;
          if (region[k] && doorDist[k] < 0) { doorDist[k] = doorDist[i] + 1; maxD = Math.max(maxD, doorDist[k]); nq.push(k); }
        }
      }
      q = nq;
    }
    for (const i of cells) if (doorDist[i] < 0) doorDist[i] = 99;
    return { region, cells, doors, doorDist, maxDoorDist: maxD };
  };
  P.inRegion = function (reg, x, y) {
    const cx = this.cx(x), cy = this.cy(y);
    return this.inside(cx, cy) && reg.region[cy * this.w + cx] === 1;
  };

  // Зона досягаемости внутри закрытой комнаты: связная с героем часть круга (без обхода снаружи барьера).
  // Пока она задана, спавн, лут и передвижение монстров ограничены ею.
  P.setLocalReach = function (room, fromX, fromY, r) {
    if (!room) { this.localReach = null; return; }
    const w = this.w, cell = this.cell, R = room.r - r;
    const lr = new Uint8Array(w * this.h);
    const ok = (cx, cy) => this.inside(cx, cy) && this.reach[cy * w + cx] === 1 && U.dist(cx * cell + cell / 2, cy * cell + cell / 2, room.x, room.y) <= R;
    let s = [this.cx(fromX), this.cy(fromY)];
    if (!ok(s[0], s[1])) { const p = this.nearestFree(fromX, fromY, r, 20, (px, py, qx, qy) => ok(qx, qy)); if (!p) { this.localReach = null; return; } s = [this.cx(p[0]), this.cy(p[1])]; }
    const q = [s[1] * w + s[0]]; lr[q[0]] = 1;
    while (q.length) {
      const i = q.pop(), cx = i % w, cy = (i / w) | 0;
      for (const [ox, oy] of [[1, 0], [-1, 0], [0, 1], [0, -1]]) {
        const nx = cx + ox, ny = cy + oy, k = ny * w + nx;
        if (ok(nx, ny) && !lr[k]) { lr[k] = 1; q.push(k); }
      }
    }
    this.localReach = lr;
  };

  // Безопасная точка для лута/сундука: достижима героем, есть запас, не за барьером.
  P.safeDrop = function (x, y, minClear, extraFilter) {
    const f = (px, py) => this.isReach(px, py) && (!extraFilter || extraFilter(px, py));
    if (this.free(x, y, minClear) && f(x, y)) return [x, y];
    return this.nearestFree(x, y, minClear, 60, f);
  };

  // Случайная точка спавна внутри круга (cx,cy,R): достижима, запас >= minClear, не ближе avoidR к avoid.
  P.randomSpawn = function (rng, cx, cy, R, minClear, avoid, avoidR, filter) {
    for (let i = 0; i < 120; i++) {
      const a = rng.next() * U.TAU, d = Math.sqrt(rng.next()) * R;
      const x = cx + Math.cos(a) * d, y = cy + Math.sin(a) * d;
      if (!this.free(x, y, minClear) || !this.isReach(x, y)) continue;
      if (filter && !filter(x, y)) continue;
      if (avoid && U.dist2(x, y, avoid.x, avoid.y) < avoidR * avoidR) continue;
      return [x, y];
    }
    return this.safeDrop(cx, cy, minClear);
  };

  // Прямая видимость по маске проходимости (для автоприцела).
  P.los = function (ax, ay, bx, by) {
    const d = U.dist(ax, ay, bx, by), n = Math.ceil(d / (this.cell * 0.75));
    for (let i = 1; i < n; i++) {
      const t = i / n;
      if (!this.isWalk(ax + (bx - ax) * t, ay + (by - ay) * t)) return false;
    }
    return true;
  };

  // Поле потока (BFS, 8 соседей) от цели по клеткам с запасом >= minClear. Монстры спускаются по нему.
  function FlowField(nav, minClear) {
    this.nav = nav; this.minClear = minClear;
    this.dist = new Int32Array(nav.w * nav.h);
    this.queue = new Int32Array(nav.w * nav.h);
  }
  FlowField.prototype.build = function (tx, ty, limitFn) { this.buildMulti([[tx, ty]], limitFn); };
  // Несколько целей сразу (вся пати): каждая клетка хранит расстояние до ближайшей цели.
  FlowField.prototype.buildMulti = function (targets, limitFn) {
    const nav = this.nav, w = nav.w, h = nav.h, D = this.dist, Q = this.queue;
    D.fill(-1);
    let head = 0, tail = 0;
    for (const [tx, ty] of targets) {
      const cx = U.clamp(nav.cx(tx), 0, w - 1), cy = U.clamp(nav.cy(ty), 0, h - 1);
      const s = cy * w + cx; if (D[s] === -1) { D[s] = 0; Q[tail++] = s; }
      // старт со всех подходящих клеток вокруг цели: крупный монстр подойдёт вплотную,
      // даже если сама цель стоит в узком месте, куда он не помещается
      const R = Math.ceil((this.minClear + 10) / nav.cell);
      for (let oy = -R; oy <= R; oy++) for (let ox = -R; ox <= R; ox++) {
        const nx = cx + ox, ny = cy + oy;
        if (nx < 0 || ny < 0 || nx >= w || ny >= h || ox * ox + oy * oy > R * R) continue;
        const k = ny * w + nx;
        if (D[k] !== -1 || nav.clr[k] < this.minClear || (limitFn && !limitFn(nx, ny))) continue;
        if (!nav.los(nx * nav.cell + nav.cell / 2, ny * nav.cell + nav.cell / 2, tx, ty)) continue;
        D[k] = 0; Q[tail++] = k;
      }
    }
    while (head < tail) {
      const i = Q[head++], x = i % w, y = (i / w) | 0, nd = D[i] + 1;
      for (let oy = -1; oy <= 1; oy++) for (let ox = -1; ox <= 1; ox++) {
        if (!ox && !oy) continue;
        const nx = x + ox, ny = y + oy;
        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        const k = ny * w + nx;
        if (D[k] !== -1 || nav.clr[k] < this.minClear) continue;
        // целые ящики и бочки (world.updateDyn): путь обходит их, но может закончиться у предмета, если цель рядом с ним
        if (nav.dynD && nav.dynD[k] < this.minClear && !(nav.dynD[i] < this.minClear)) continue;
        if (ox && oy && (nav.clr[y * w + nx] < this.minClear || nav.clr[ny * w + x] < this.minClear)) continue;
        if (limitFn && !limitFn(nx, ny)) continue;
        D[k] = nd; Q[tail++] = k;
      }
    }
  };
  // Направление спуска из точки (x,y) или null.
  FlowField.prototype.dir = function (x, y) {
    const nav = this.nav, w = nav.w, h = nav.h, D = this.dist;
    const cx = nav.cx(x), cy = nav.cy(y);
    if (!nav.inside(cx, cy)) return null;
    const cur = D[cy * w + cx];
    let best = cur < 0 ? 1e9 : cur, bx = 0, by = 0;
    for (let oy = -1; oy <= 1; oy++) for (let ox = -1; ox <= 1; ox++) {
      if (!ox && !oy) continue;
      const nx = cx + ox, ny = cy + oy;
      if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
      const v = D[ny * w + nx];
      if (v >= 0 && v < best) { best = v; bx = ox; by = oy; }
    }
    if (!bx && !by && cur < 0) {
      // зажат у ящика или бочки (клетки рядом закрыты для путей): выйти к ближайшей клетке с путём в радиусе 3
      let bd = 1e9;
      for (let oy = -3; oy <= 3; oy++) for (let ox = -3; ox <= 3; ox++) {
        const nx = cx + ox, ny = cy + oy;
        if ((!ox && !oy) || nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
        const v = D[ny * w + nx];
        if (v < 0) continue;
        const sc = v + Math.hypot(ox, oy) * 2;
        if (sc < bd) { bd = sc; bx = ox; by = oy; }
      }
    }
    if (!bx && !by) return null;
    const l = Math.hypot(bx, by);
    return [bx / l, by / l];
  };
  FlowField.prototype.distAt = function (x, y) {
    const nav = this.nav, cx = nav.cx(x), cy = nav.cy(y);
    return nav.inside(cx, cy) ? this.dist[cy * nav.w + cx] : -1;
  };

  NavGrid.FlowField = FlowField;
  return NavGrid;
})();
