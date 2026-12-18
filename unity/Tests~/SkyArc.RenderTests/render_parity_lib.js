// Общая часть генераторов эталона рендера (parity_render_<часть>_gen.js).
// Запускает настоящие файлы игры в node через vm с подставными canvas и Image (../SkyArc.Tests/fake_canvas.js),
// фиксированным Math.random (mulberry32) и часами; по каждому сценарию считает журнал вызовов canvas и
// пишет в эталон число строк, SHA-1 журнала и первые строки. Проверяющая сторона — RenderParity.cs.
//
//   const L = require('./render_parity_lib.js');
//   const W = L.createWorld({ core: ['util', 'data', …], render: ['src/render/assets.js', …], init(W) { … } });
//   L.main({ part: 'tiles', world: W, scenarios: [{ name, op, …параметры }], ops: { op: async (sc, W) => { … } } });
//
// Строки данных (не команды canvas) добавляются в тот же журнал через W.data('…') — с «# » в начале.
const fs = require('fs'), path = require('path'), vm = require('vm'), crypto = require('crypto');
const ROOT = path.join(__dirname, '..', '..', '..');
const F = require('../SkyArc.Tests/fake_canvas.js');
const HEAD = 200;   // сколько первых строк журнала хранится в эталоне

function mulberry(seed) {
  let s = seed >>> 0;
  return () => {
    s = (s + 0x6D2B79F5) >>> 0;
    let t = s;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

// Нормализация строки журнала перед свёрткой: числа с 7+ знаками после запятой и числа с экспонентой
// (они попадают в журнал только внутри строк цвета вида 'rgba(…,' + число + ')') округляются до 6 знаков.
// Math.sin / Math.cos в V8 и в .NET могут отличаться последним битом — без этого свёртки разошлись бы из-за 17-го знака.
// Строки данных («# …») не трогаются. То же самое делает RenderParity.Norm в C#.
const NUM = /(?<![#A-Za-z0-9_.])-?[0-9]+(?:\.[0-9]+)?e[-+]?[0-9]+|(?<![#A-Za-z0-9_.])-?[0-9]+\.[0-9]{7,}/g;
function norm(line) {
  if (line.charCodeAt(0) === 35) return line;
  return line.replace(NUM, (m) => { const r = Math.floor(parseFloat(m) * 1e6 + 0.5) / 1e6; return String(Object.is(r, -0) ? 0 : r); });
}
function digest(lines) {
  const h = crypto.createHash('sha1'), raw = crypto.createHash('sha1');
  for (const l of lines) { raw.update(l + '\n', 'utf8'); h.update(norm(l) + '\n', 'utf8'); }
  return { lines: lines.length, hash: h.digest('hex'), rawHash: raw.digest('hex'), head: lines.slice(0, HEAD) };
}

// Число для строк данных: как String(v) в JS / Js.Str в C#.
const S = (v) => (v === undefined || v === null ? 'null' : String(Object.is(v, -0) ? 0 : v));

// Контекст vm с игрой. opts: { core: имена файлов src/core без .js, render: пути файлов рендера (перезагружаются
// перед каждым сценарием — так сбрасываются их кэши), init(W) — после каждой перезагрузки }.
function createWorld(opts) {
  const env = F.create({ root: ROOT, sync: true });
  const envNone = F.create({ root: path.join(ROOT, '__no_images__'), sync: true });   // картинок нет: все Image дают onerror
  const W = { ROOT, env, opts, warnings: 0, clock: 0 };
  let rnd = mulberry(1);
  const M = {};
  for (const k of Object.getOwnPropertyNames(Math)) M[k] = Math[k];
  M.random = () => rnd();
  M.hypot = (...a) => Math.sqrt(a.reduce((s, v) => s + v * v, 0));   // как U.Hypot в C#
  const NOW = 1700000000000;
  function FakeDate(...a) { return a.length ? new Date(...a) : new Date(NOW + W.clock); }
  FakeDate.now = () => NOW + W.clock;
  const con = { log() { }, info() { }, error: console.error, warn() { if (!W.quiet) W.warnings++; } };
  const ctx = { console: con, Math: M, Date: FakeDate, performance: { now: () => W.clock }, setTimeout: () => 0, clearTimeout() { },
    document: env.document, Image: env.Image };
  ctx.window = ctx; vm.createContext(ctx);
  W.ctx = ctx;
  const script = (f) => new vm.Script(fs.readFileSync(path.join(ROOT, f), 'utf8'), { filename: f });
  script('data/bundle.js').runInContext(ctx);
  for (const f of opts.core || []) script('src/core/' + f + '.js').runInContext(ctx);
  W.SA = ctx.SA; W.U = ctx.SA.U;
  W.D = ctx.SA.loadData(ctx.SKY_DATA); ctx.SA.DATA = W.D;
  const render = (opts.render || []).map(script);
  // Перед сценарием: модули рендера заново (пустые кэши), ГСЧ с начала, номера canvas и градиентов с единицы.
  W.reset = (sc) => {
    ctx.Image = sc && sc.noImages ? envNone.Image : env.Image;
    W.quiet = !!(sc && sc.noImages);
    for (const s of render) s.runInContext(ctx);
    if (opts.init) opts.init(W, sc);
    rnd = mulberry(sc && sc.rngSeed !== undefined ? sc.rngSeed : 12345);
    W.clock = 0;
    env.enabled = true; env.reset();
  };
  W.data = (s) => env.log.push('# ' + s);
  W.newCanvas = () => env.newCanvas();
  W.tick = () => new Promise((r) => setImmediate(r));
  return W;
}

// Запуск: без аргументов — пересчитать эталон parity_render_<part>.json; --dump N — полный журнал сценария N
// в parity_render_<part>.dump.N.log (его читает C#-проверка при расхождении); --list — список сценариев.
async function main(cfg) {
  const W = cfg.world, args = process.argv.slice(2);
  const file = path.join(__dirname, 'parity_render_' + cfg.part + '.json');
  const run = async (sc) => {
    W.reset(sc);
    const op = cfg.ops[sc.op];
    if (!op) throw new Error('нет операции ' + sc.op);
    await op(sc, W);
    return W.env.log.slice();
  };
  if (args[0] === '--list') { cfg.scenarios.forEach((sc, i) => console.log(i + '\t' + sc.name)); return; }
  if (args[0] === '--dump') {
    const i = +args[1], sc = cfg.scenarios[i];
    if (!sc) throw new Error('нет сценария ' + args[1]);
    const lines = await run(sc);
    const out = path.join(__dirname, 'parity_render_' + cfg.part + '.dump.' + i + '.log');
    fs.writeFileSync(out, lines.join('\n') + '\n');
    console.log('сценарий ' + i + ' «' + sc.name + '»: ' + lines.length + ' строк → ' + out);
    return;
  }
  const t0 = Date.now(), out = [];
  let total = 0;
  for (const sc of cfg.scenarios) {
    const lines = await run(sc);
    total += lines.length;
    out.push(Object.assign({}, sc, digest(lines)));
  }
  const meta = Object.assign({ part: cfg.part, scenarios: out.length, lines: total, head: HEAD, generated: new Date().toISOString().slice(0, 10) }, cfg.meta ? cfg.meta(W) : {});
  fs.writeFileSync(file, JSON.stringify({ meta, scenarios: out }));
  console.log('parity_render_' + cfg.part + '.json: сценариев ' + out.length + ', строк журнала ' + total + ', предупреждений console.warn ' + W.warnings + ', ' + ((Date.now() - t0) / 1000).toFixed(1) + ' с, ' + (fs.statSync(file).size / 1024).toFixed(0) + ' КБ');
  if (cfg.after) cfg.after(W);
}

module.exports = { ROOT, mulberry, norm, digest, createWorld, main, S, HEAD };
