// Подставные canvas и Image для node: ничего не рисуют, но записывают каждую команду в журнал.
// Тот же журнал пишет C# (SkyArc.Gfx.Ctx.Log) — так проверяется, что порт рендера делает те же вызовы в том же порядке.
// Форматы строк должны совпадать с unity/Assets/Scripts/Gfx/Ctx.cs и GfxTypes.cs символ в символ.
//
//   const F = require('./fake_canvas.js');
//   const env = F.create({ root: путь_к_проекту });   // env.log — массив строк, env.document, env.Image
//   ctx.document = env.document; ctx.Image = env.Image;   // подставить в контекст vm с кодом игры
const fs = require('fs'), path = require('path');

// число: три знака после запятой, как Ctx.N в C#
function N(v) {
  if (typeof v !== 'number') return String(v);
  if (Number.isNaN(v) || !Number.isFinite(v)) return String(v);
  const r = Math.floor(v * 1000 + 0.5) / 1000;
  return String(Object.is(r, -0) ? 0 : r);
}

// размер картинки из заголовка файла (PNG, WebP) — без декодирования
function imageSize(file) {
  let b;
  try { const fd = fs.openSync(file, 'r'); b = Buffer.alloc(64); fs.readSync(fd, b, 0, 64, 0); fs.closeSync(fd); } catch (e) { return null; }
  if (b.readUInt32BE(0) === 0x89504e47) return { w: b.readUInt32BE(16), h: b.readUInt32BE(20) };
  if (b.toString('ascii', 0, 4) === 'RIFF' && b.toString('ascii', 8, 12) === 'WEBP') {
    const kind = b.toString('ascii', 12, 16);
    if (kind === 'VP8X') return { w: 1 + b.readUIntLE(24, 3), h: 1 + b.readUIntLE(27, 3) };
    if (kind === 'VP8L') { const v = b.readUInt32LE(21); return { w: 1 + (v & 0x3fff), h: 1 + ((v >> 14) & 0x3fff) }; }
    if (kind === 'VP8 ') return { w: b.readUInt16LE(26) & 0x3fff, h: b.readUInt16LE(28) & 0x3fff };
  }
  return null;
}

function create(opts) {
  opts = opts || {};
  const log = [];
  let canvasIds = 0, gradIds = 0;
  const put = (s) => { if (env.enabled) log.push(s); };
  const nameOf = (o) => (o == null ? 'null' : o.__name || String(o));
  const fontPx = (font) => { const m = /(\d*\.?\d+)px/.exec(font || ''); return m ? +m[1] : 10; };

  function makeCtx(canvas) {
    const tag = canvas.__name + '.';
    // состояние, которое код может читать обратно
    const st = { fillStyle: '#000000', strokeStyle: '#000000', lineWidth: 1, miterLimit: 10, lineCap: 'butt', lineJoin: 'miter', globalAlpha: 1,
      globalCompositeOperation: 'source-over', font: '10px sans-serif', textAlign: 'start', textBaseline: 'alphabetic', shadowBlur: 0, shadowColor: 'rgba(0, 0, 0, 0)',
      shadowOffsetX: 0, shadowOffsetY: 0, filter: 'none', imageSmoothingEnabled: true, imageSmoothingQuality: 'low', lineDashOffset: 0 };
    const stack = [];
    const fmtProp = (k, v) => (typeof v === 'number' ? N(v) : typeof v === 'boolean' ? String(v) : v && v.__grad ? v.__name : String(v));
    const methods = {
      save() { put(tag + 'save()'); stack.push(Object.assign({}, st)); },
      restore() { put(tag + 'restore()'); if (stack.length) Object.assign(st, stack.pop()); },
      arc(x, y, r, a0, a1, ccw) { put(tag + 'arc(' + [x, y, r, a0, a1].map(N).join(',') + ',' + (ccw ? 'true' : 'false') + ')'); },
      ellipse(x, y, rx, ry, rot, a0, a1, ccw) { put(tag + 'ellipse(' + [x, y, rx, ry, rot, a0, a1].map(N).join(',') + ',' + (ccw ? 'true' : 'false') + ')'); },
      fill() { put(tag + 'fill()'); },
      stroke() { put(tag + 'stroke()'); },
      clip() { put(tag + 'clip()'); },
      fillText(t, x, y) { put(tag + 'fillText(' + t + ',' + N(x) + ',' + N(y) + ')'); },
      strokeText(t, x, y) { put(tag + 'strokeText(' + t + ',' + N(x) + ',' + N(y) + ')'); },
      measureText(t) { return { width: t == null || t === '' ? 0 : String(t).length * fontPx(st.font) * 0.5 }; },
      setLineDash(a) { put(tag + 'setLineDash([' + a.map(N).join(',') + '])'); },
      getLineDash() { return []; },
      drawImage(img, ...a) { put(tag + 'drawImage(' + nameOf(img) + ',' + a.map(N).join(',') + ')'); },
      createLinearGradient(...a) { return grad(tag + 'createLinearGradient(' + a.map(N).join(',') + ')'); },
      createRadialGradient(...a) { return grad(tag + 'createRadialGradient(' + a.map(N).join(',') + ')'); },
      createImageData(w, h) { put(tag + 'createImageData(' + w + ',' + h + ')'); return { width: w, height: h, data: new Uint8ClampedArray(w * h * 4) }; },
      getImageData(x, y, w, h) { put(tag + 'getImageData(' + x + ',' + y + ',' + w + ',' + h + ')'); return { width: w, height: h, data: new Uint8ClampedArray(Math.max(0, w) * Math.max(0, h) * 4) }; },
      putImageData(d, x, y) { put(tag + 'putImageData(' + d.width + 'x' + d.height + ',' + x + ',' + y + ')'); },
    };
    function grad(line) {
      const g = { __grad: true, __name: 'grad' + (++gradIds), addColorStop(o, c) { put(g.__name + '.addColorStop(' + N(o) + ',' + c + ')'); } };
      put(line + '=' + g.__name);
      return g;
    }
    // остальные команды (translate, moveTo, fillRect…) записываются одинаково: имя(числа через запятую)
    const generic = ['translate', 'rotate', 'scale', 'transform', 'setTransform', 'resetTransform', 'beginPath', 'closePath', 'moveTo', 'lineTo', 'rect',
      'quadraticCurveTo', 'bezierCurveTo', 'fillRect', 'clearRect', 'strokeRect'];
    for (const m of generic) methods[m] = (...a) => { put(tag + m + '(' + a.map(N).join(',') + ')'); };
    return new Proxy({}, {
      get(_, k) {
        if (k === 'canvas') return canvas;
        if (k in methods) return methods[k];
        if (k in st) return st[k];
        if (typeof k === 'symbol') return undefined;
        throw new Error('fake_canvas: нет метода или свойства ctx.' + String(k));
      },
      set(_, k, v) {
        if (!(k in st)) throw new Error('fake_canvas: нет свойства ctx.' + String(k));
        put(tag + k + '=' + fmtProp(k, v));
        // недопустимые значения браузер молча отбрасывает
        if (k === 'globalAlpha' && !(v >= 0 && v <= 1)) return true;
        if ((k === 'lineWidth' || k === 'miterLimit') && !(v > 0 && Number.isFinite(v))) return true;
        st[k] = v;
        return true;
      },
    });
  }

  function makeCanvas() {
    let w = 300, h = 150, ctx = null;
    const c = {
      __name: 'canvas' + (++canvasIds),
      get width() { return w; }, set width(v) { w = v | 0; put(c.__name + '.width=' + w); },
      get height() { return h; }, set height(v) { h = v | 0; put(c.__name + '.height=' + h); },
      getContext() { return ctx || (ctx = makeCtx(c)); },
      toDataURL() { return 'data:' + c.__name; },
      style: {},
      getBoundingClientRect() { return { left: 0, top: 0, width: w, height: h }; },
      addEventListener() { },
    };
    put('new ' + c.__name);
    return c;
  }

  // Image: размер берётся из файла; onload вызывается на следующем шаге цикла событий
  function FakeImage() {
    let src = '';
    const im = this;
    im.complete = false; im.naturalWidth = 0; im.naturalHeight = 0; im.width = 0; im.height = 0; im.onload = null; im.onerror = null;
    im.decode = () => Promise.resolve();
    Object.defineProperty(im, 'src', {
      get() { return src; },
      set(v) {
        src = v; im.__name = v;
        const s = opts.root ? imageSize(path.join(opts.root, v.split('?')[0])) : null;
        im.complete = true;
        if (s) { im.naturalWidth = im.width = s.w; im.naturalHeight = im.height = s.h; }
        const cb = s ? () => im.onload && im.onload() : () => im.onerror && im.onerror();
        if (opts.sync) cb(); else Promise.resolve().then(cb);
      },
    });
  }

  const env = {
    log, enabled: true, N, imageSize,
    Image: FakeImage,
    document: {
      createElement(tag) { if (tag === 'canvas') return makeCanvas(); return { style: {}, appendChild() { }, addEventListener() { }, classList: { add() { }, remove() { }, toggle() { } } }; },
      getElementById() { return null; }, querySelector() { return null; }, querySelectorAll() { return []; }, addEventListener() { },
      documentElement: { style: { setProperty() { } }, lang: 'ru' }, body: { appendChild() { }, classList: { add() { }, remove() { }, toggle() { } } },
    },
    newCanvas: makeCanvas,
    reset() { log.length = 0; canvasIds = 0; gradIds = 0; },
  };
  return env;
}

module.exports = { create, N, imageSize };
