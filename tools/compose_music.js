'use strict';
// Процедурный композитор музыки Sky Arc 2D.
// Чистый JS-синтез (Float32 PCM) → WAV → mp3 через ffmpeg. Без npm-пакетов и сети.
// Запуск: node tools/compose_music.js [имя ...]   — без аргументов рендерятся все треки.
// Временные WAV кладутся в MUSIC_TMP (по умолчанию <системный tmp>/skyarc_music).
// Каждый трек — целое число тактов. Всё пишется в кольцевой буфер длиной ровно в цикл:
// хвосты нот, реверб и задержка заворачиваются в начало, эффекты считаются «по кольцу»,
// поэтому стык при loop = true бесшовный (последний сэмпл непрерывно переходит в первый).

const fs = require('fs');
const path = require('path');
const os = require('os');
const { spawnSync } = require('child_process');

const SR = 44100;
const TAU = Math.PI * 2;
const ROOT_DIR = path.resolve(__dirname, '..');
const OUT_DIR = path.join(ROOT_DIR, 'assets', 'music');
const TMP_DIR = process.env.MUSIC_TMP || path.join(os.tmpdir(), 'skyarc_music');

// ---------- Базовые утилиты ----------
function mulberry32(seed) {
  let a = seed >>> 0;
  return function () {
    a = (a + 0x6D2B79F5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
let R = mulberry32(1); // текущий ГСЧ трека — детерминированный (сид задаётся треком)
const rnd = (a = 0, b = 1) => a + (b - a) * R();
const clamp = (x, a, b) => (x < a ? a : x > b ? b : x);
const mtof = (m) => 440 * Math.pow(2, (m - 69) / 12);
const opCoef = (fc) => 1 - Math.exp(-TAU * fc / SR); // коэффициент однополюсного ФНЧ
const sat = (x, d) => Math.tanh(x * d) / Math.tanh(d); // мягкое насыщение

// ---------- Осцилляторы (PolyBLEP против алиасинга) ----------
function blep(t, dt) {
  if (t < dt) { t /= dt; return t + t - t * t - 1; }
  if (t > 1 - dt) { t = (t - 1) / dt; return t * t + t + t + 1; }
  return 0;
}
class Osc {
  constructor(type, phase) { this.type = type; this.p = phase === undefined ? 0 : phase; }
  next(f) {
    const dt = f / SR, p = this.p;
    let v;
    switch (this.type) {
      case 'saw': v = 2 * p - 1 - blep(p, dt); break;
      case 'sqr': {
        let q = p + 0.5; if (q >= 1) q -= 1;
        v = (p < 0.5 ? 1 : -1) + blep(p, dt) - blep(q, dt); break;
      }
      case 'tri': v = 4 * Math.abs(p - 0.5) - 1; break; // у треугольника алиасинг слабый
      default: v = Math.sin(TAU * p);
    }
    let np = p + dt; if (np >= 1) np -= 1;
    this.p = np;
    return v;
  }
}

// ---------- Фильтры ----------
// Фильтр переменного состояния (TPT SVF): устойчив при модуляции частоты среза.
class SVF {
  constructor(fc = 1000, q = 0.707) { this.ic1 = 0; this.ic2 = 0; this.lp = 0; this.bp = 0; this.hp = 0; this.set(fc, q); }
  set(fc, q) {
    const g = Math.tan(Math.PI * clamp(fc, 10, SR * 0.45) / SR);
    this.k = 1 / q;
    this.a1 = 1 / (1 + g * (g + this.k)); this.a2 = g * this.a1; this.a3 = g * this.a2;
  }
  proc(v0) {
    const v3 = v0 - this.ic2;
    const v1 = this.a1 * this.ic1 + this.a2 * v3;
    const v2 = this.ic2 + this.a2 * this.ic1 + this.a3 * v3;
    this.ic1 = 2 * v1 - this.ic1; this.ic2 = 2 * v2 - this.ic2;
    this.lp = v2; this.bp = v1 * this.k; this.hp = v0 - this.k * v1 - v2; // bp нормирован (пик = 1)
    return v2;
  }
}

// ---------- Огибающие ----------
// ADSR: атака линейная, спад/релиз экспоненциальные (постоянные времени d, r).
function makeEnv(gate, a, d, s, r) {
  const da = Math.max(a, 1e-4), dd = Math.max(d, 1e-4), dr = Math.max(r, 1e-4);
  const lv = (t) => (t < da ? t / da : s + (1 - s) * Math.exp(-(t - da) / dd));
  const vg = lv(gate);
  return (t) => (t <= gate ? lv(t) : vg * Math.exp(-(t - gate) / dr));
}
// Короткие фейды на краях ноты, чтобы обрезка не щёлкала.
function fadeEdges(buf, inS = 16, outS = 64) {
  const n = buf.length;
  for (let i = 0; i < inS && i < n; i++) buf[i] *= i / inS;
  for (let i = 0; i < outS && i < n; i++) buf[n - 1 - i] *= i / outS;
  return buf;
}
const white = () => R() * 2 - 1;

// =====================================================================
//                       МЕЛОДИЧЕСКИЕ ИНСТРУМЕНТЫ
// Сигнатура: fn(частота, длительность_сек, громкость 0..1, параметры) → Float32Array | {L, R}
// =====================================================================

// Струна Карплуса–Стронга (кото, лютня, арфа). decay — секунды до −60 дБ,
// damp 0..0.5 — потери в петле (0.5 — мягкая струна, 0.1 — яркая), bright — яркость щипка.
function pluck(f, dur, vel, p) {
  const decay = p.decay || 2, S = p.damp === undefined ? 0.5 : p.damp;
  const bright = clamp((p.bright === undefined ? 0.6 : p.bright) * (0.7 + 0.3 * vel), 0.02, 1);
  const rel = p.release || 0.12;
  const ring = Math.min(dur, decay * 1.2);
  const N = Math.ceil((ring + rel * 6) * SR);
  const y = new Float32Array(N);
  const period = SR / f, P = Math.ceil(period) + 2;
  // возбуждение: шум через ФНЧ (яркость) и гребёнку позиции щипка
  const ex = new Float32Array(P), a = opCoef(150 + bright * bright * 14000);
  let lp = 0, mean = 0;
  for (let i = 0; i < P; i++) { lp += a * (white() - lp); ex[i] = lp; }
  const pos = Math.max(1, Math.round(period * (p.pick || 0.13)));
  for (let i = P - 1; i >= pos; i--) ex[i] -= ex[i - pos];
  for (let i = 0; i < P; i++) mean += ex[i];
  mean /= P;
  let pk = 1e-9;
  for (let i = 0; i < P; i++) { ex[i] -= mean; pk = Math.max(pk, Math.abs(ex[i])); }
  for (let i = 0; i < P && i < N; i++) y[i] = ex[i] / pk;
  // петля: дробная задержка (линейная интерполяция) + двухточечный ФНЧ потерь
  const g = Math.pow(0.001, 1 / (decay * f));
  const Dr = period - S, di = Math.floor(Dr), fr = Dr - di;
  for (let n = P; n < N; n++) {
    const a0 = y[n - di] * (1 - fr) + y[n - di - 1] * fr;
    const a1 = y[n - di - 1] * (1 - fr) + y[n - di - 2] * fr;
    y[n] = g * ((1 - S) * a0 + S * a1);
  }
  // приглушение после конца ноты + удаление постоянной составляющей
  const hc = opCoef(25); let lo = 0;
  const body = p.body || 0; // примесь чистого синуса для «тела» (низ у кото/лютни)
  const kb = Math.exp(-3 / (decay * SR)), kr = Math.exp(-1 / (rel * SR)), nRing = Math.floor(ring * SR);
  const w = TAU * f / SR;
  let eb = body, er = 1;
  for (let n = 0; n < N; n++) {
    let v = y[n];
    if (body) { v += eb * Math.sin(w * n) * Math.min(1, n / 110); eb *= kb; }
    lo += hc * (v - lo);
    if (n > nRing) er *= kr;
    y[n] = (v - lo) * er;
  }
  return fadeEdges(y, 4, 64);
}

// FM-колокол: несущая + модулятор (ratio), индекс модуляции затухает (idecay).
// decay — секунды до −60 дБ. detune (Гц) добавляет второй слой с биениями.
function bell(f, dur, vel, p) {
  const ratio = p.ratio || 1.4, idx0 = (p.index === undefined ? 3 : p.index) * (0.6 + 0.4 * vel);
  const decay = p.decay || 2.5, idec = p.idecay || decay * 0.25, atk = p.attack || 0.002;
  const rel = p.release || 0.4, det = p.detune || 0, isus = p.indexSus || 0;
  const N = Math.ceil(Math.min(decay, dur + rel * 6) * SR);
  const out = new Float32Array(N);
  const kd = Math.exp(-6.9 / (decay * SR)), kr = Math.exp(-1 / (rel * SR)), ki = Math.exp(-1 / (idec * SR));
  const nDur = Math.floor(dur * SR), w1 = TAU * f / SR, w2 = TAU * (f + det) / SR;
  let ed = 1, er = 1, ei = idx0;
  for (let n = 0; n < N; n++) {
    const t = n / SR;
    if (n > nDur) er *= kr;
    const env = (t < atk ? t / atk : 1) * ed * er;
    const I = ei + isus;
    let v = Math.sin(w1 * n + I * Math.sin(w1 * ratio * n));
    if (det) v = 0.5 * (v + Math.sin(w2 * n + I * Math.sin(w2 * ratio * n)));
    out[n] = v * env;
    ed *= kd; ei *= ki;
  }
  return fadeEdges(out, 8, 64);
}

// Субтрактивный синтезатор: бас, лид, медь, пэды, пиццикато, арпеджио.
// p: wave/wave2/mix2/oct2, voices+detune (центы), stereo, sub, noise, cutoff/q/fenv/fdecay/fatk/keytrack,
//    a/d/s/r, vib/vibRate/vibDelay, glideFrom/glideTime, pitchEnv/pitchDecay, drive (после фильтра), drivePre.
function synth(f, dur, vel, p) {
  const nv = p.voices || 1, det = p.detune || 0;
  const a = p.a ?? 0.005, d = p.d ?? 0.25, s = p.s ?? 0.7, r = p.r ?? 0.1;
  const env = makeEnv(dur, a, d, s, r);
  const N = Math.ceil((dur + r * 6) * SR);
  const stereo = !!p.stereo;
  const L = new Float32Array(N), Rr = stereo ? new Float32Array(N) : null;
  const wave = p.wave || 'saw', wave2 = p.wave2, mix2 = p.mix2 ?? 0.5, oct2 = p.oct2 || 1;
  const vo = [], ratios = [], side = [];
  for (let i = 0; i < nv; i++) {
    vo.push(new Osc(wave, R()));
    ratios.push(Math.pow(2, (nv === 1 ? 0 : det * (i / (nv - 1) - 0.5) * 2) / 1200));
    side.push(nv === 1 ? 0.5 : (i % 2 === 0 ? 0.25 : 0.75) + (i === 0 ? 0.25 : 0));
  }
  const o2 = wave2 ? new Osc(wave2, R()) : null;
  const subO = p.sub ? new Osc('sin', 0) : null;
  const fl = new SVF(), fr = stereo ? new SVF() : null;
  const cutoff = p.cutoff || 2000, q = p.q || 0.75, fenv = p.fenv || 0;
  const fdec = p.fdecay || 0.2, fatk = p.fatk || 0;
  const kt = Math.pow(f / 261.6, p.keytrack ?? 0.5);
  const vib = p.vib || 0, vibRate = p.vibRate || 5.5, vibDelay = p.vibDelay ?? 0.2;
  const g0 = p.glideFrom || 0, gT = p.glideTime || 0.06;
  const pe = p.pitchEnv || 0, pd = p.pitchDecay || 0.03;
  const drive = p.drive || 0, drivePre = p.drivePre || 0, noise = p.noise || 0;
  const vbright = 0.6 + 0.4 * vel, norm = 1 / Math.sqrt(nv);
  const vph = R() * TAU;
  for (let n = 0; n < N; n++) {
    const t = n / SR;
    if ((n & 15) === 0) {
      let fe = fatk ? (1 - Math.exp(-t / fatk)) * Math.exp(-Math.max(0, t - fatk) / fdec) : Math.exp(-t / fdec);
      const fc = cutoff * kt + fenv * fe * vbright;
      fl.set(fc, q); if (fr) fr.set(fc, q);
    }
    let semi = 0;
    if (vib) semi += vib * Math.min(1, Math.max(0, (t - vibDelay) / 0.3)) * Math.sin(TAU * vibRate * t + vph);
    if (pe) semi += pe * Math.exp(-t / pd);
    let ff = f * (semi ? Math.pow(2, semi / 12) : 1);
    if (g0) ff *= Math.pow(g0 / f, Math.exp(-t / gT));
    let sl = 0, sr = 0;
    for (let i = 0; i < nv; i++) {
      const v = vo[i].next(ff * ratios[i]);
      sl += v * (1 - side[i]); sr += v * side[i];
    }
    sl *= norm * 2; sr *= norm * 2;
    if (!stereo) sl = (sl + sr) * 0.5;
    if (o2) { const v2 = o2.next(ff * oct2) * mix2; sl += v2; sr += v2; }
    if (noise) { const nz = white() * noise; sl += nz; sr += nz; }
    if (drivePre) { sl = sat(sl, drivePre); sr = sat(sr, drivePre); }
    let yl = fl.proc(sl), yr = fr ? fr.proc(sr) : 0;
    if (subO) { const sv = subO.next(ff * 0.5) * p.sub; yl += sv; yr += sv; }
    if (drive) { yl = sat(yl, drive); yr = sat(yr, drive); }
    const e = env(t);
    L[n] = yl * e;
    if (Rr) Rr[n] = yr * e;
  }
  fadeEdges(L, 8, 64);
  if (Rr) { fadeEdges(Rr, 8, 64); return { L, R: Rr }; }
  return L;
}

// Флейта / сякухати: синус + гармоники, дыхательный шум, вибрато с задержкой,
// подъезд снизу (bend), падение высоты в конце (fall), crescendo на длинных нотах (swell).
function flute(f, dur, vel, p) {
  const a = p.a ?? 0.05, r = p.r ?? 0.12;
  const env = makeEnv(dur, a, 0.4, p.s ?? 0.85, r);
  const N = Math.ceil((dur + r * 6) * SR);
  const out = new Float32Array(N);
  const bend = p.bend || 0, bT = p.bendTime || 0.09, fall = p.fall || 0;
  const vib = p.vib ?? 0.15, vibRate = p.vibRate || 5, vibDelay = p.vibDelay ?? 0.25;
  const breath = p.breath ?? 0.2, h2 = p.h2 ?? 0.22, h3 = p.h3 ?? 0.08, swell = p.swell || 0;
  const g0 = p.glideFrom || 0, gT = p.glideTime || 0.05;
  const bpf = new SVF(Math.min(f * 2, 9000), 1.5), hpn = new SVF(5000, 0.7);
  let ph = 0;
  for (let n = 0; n < N; n++) {
    const t = n / SR;
    const vamt = vib * Math.min(1, Math.max(0, (t - vibDelay) / 0.35));
    const vs = Math.sin(TAU * vibRate * t);
    let semi = vamt * vs;
    if (bend) semi += bend * Math.exp(-t / bT);
    if (fall && t > dur) semi -= fall * Math.min(1, (t - dur) / (r * 2));
    let ff = f * Math.pow(2, semi / 12);
    if (g0) ff *= Math.pow(g0 / f, Math.exp(-t / gT));
    ph += ff / SR; if (ph > 1) ph -= 1;
    const tone = Math.sin(TAU * ph) + h2 * Math.sin(2 * TAU * ph) + h3 * Math.sin(3 * TAU * ph);
    const w = white();
    bpf.proc(w); hpn.proc(w);
    const nz = (bpf.bp * 0.8 + hpn.hp * 0.15) * breath * (0.4 + 1.6 * Math.exp(-t / 0.05));
    let e = env(t) * (1 + 0.12 * vamt * vs);
    if (swell) e *= 1 - swell + swell * Math.min(1, t / Math.max(0.05, dur));
    out[n] = (tone * 0.75 + nz) * e;
  }
  return fadeEdges(out, 8, 64);
}

// Хор: несколько пил с вибрато через три полосовых фильтра-форманты гласной.
const VOWELS = {
  a: [[800, 1, 80], [1150, 0.5, 90], [2900, 0.25, 120]],
  o: [[450, 1, 70], [800, 0.35, 80], [2830, 0.1, 100]],
  u: [[325, 1, 50], [700, 0.25, 60], [2530, 0.08, 170]],
  e: [[400, 1, 60], [1600, 0.4, 80], [2700, 0.25, 120]],
};
function choir(f, dur, vel, p) {
  const nv = p.voices || 4, a = p.a ?? 0.35, r = p.r ?? 0.5;
  const env = makeEnv(dur, a, 0.5, p.s ?? 0.9, r);
  const N = Math.ceil((dur + r * 6) * SR);
  const L = new Float32Array(N), Rr = new Float32Array(N);
  const fm = VOWELS[p.vowel || 'a'];
  const bankL = fm.map(([F, , bw]) => new SVF(F, F / bw)), bankR = fm.map(([F, , bw]) => new SVF(F * 1.02, F / bw));
  const vo = [], det = [], rate = [], vph = [];
  for (let i = 0; i < nv; i++) {
    vo.push(new Osc('saw', R()));
    det.push(Math.pow(2, ((i / Math.max(1, nv - 1)) - 0.5) * 2 * (p.detune || 12) / 1200));
    rate.push(4.6 + R() * 1.1); vph.push(R() * TAU);
  }
  const vib = p.vib ?? 0.12;
  for (let n = 0; n < N; n++) {
    const t = n / SR;
    let sl = 0, sr = 0;
    for (let i = 0; i < nv; i++) {
      const semi = vib * Math.sin(TAU * rate[i] * t + vph[i]);
      const v = vo[i].next(f * det[i] * (1 + semi * 0.0578));
      if (i % 2) sr += v; else sl += v;
    }
    const br = white() * 0.08;
    sl += br; sr += br;
    let yl = 0, yr = 0;
    for (let k = 0; k < fm.length; k++) {
      bankL[k].proc(sl); bankR[k].proc(sr);
      yl += bankL[k].bp * fm[k][1]; yr += bankR[k].bp * fm[k][1];
    }
    const e = env(t) * 0.9;
    L[n] = yl * e; Rr[n] = yr * e;
  }
  fadeEdges(L, 8, 64); fadeEdges(Rr, 8, 64);
  return { L, R: Rr };
}

// =====================================================================
//                    УДАРНЫЕ И ШУМОВЫЕ ЭФФЕКТЫ
// Сигнатура: fn(громкость, параметры) → Float32Array | {L, R}. tau — постоянные времени (с).
// =====================================================================
const buf = (sec) => new Float32Array(Math.ceil(sec * SR));

// Бочка: синус со спадом частоты + щелчок атаки.
function kick(vel, p) {
  const f0 = p.f0 || 150, f1 = p.f1 || 47, pd = p.pdecay || 0.035, tau = p.tau || 0.14;
  const click = p.click ?? 0.3, drv = p.drive || 1.2;
  const out = buf(tau * 7);
  let ph = 0, hp = 0, lpn = 0;
  const ca = opCoef(3000);
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    const ff = f1 + (f0 - f1) * Math.exp(-t / pd);
    ph += ff / SR;
    let v = Math.sin(TAU * ph) * Math.exp(-t / tau) * Math.min(1, t / 0.0015);
    const w = white(); lpn += ca * (w - lpn); hp = w - lpn;
    v += click * hp * Math.exp(-t / 0.004);
    out[n] = sat(v, drv);
  }
  return fadeEdges(out, 2, 64);
}

// Малый барабан: тон с подъездом + шумовая «пружина».
function snare(vel, p) {
  const tone = p.tone || 185, ttau = p.ttau || 0.035, ntau = p.ntau || 0.07;
  const snappy = p.snappy ?? 0.9, lpF = p.lp || 9000;
  const out = buf(ntau * 7 + 0.02);
  const hpf = new SVF(p.hp || 1500, 0.7), la = opCoef(lpF);
  let ph = 0, l = 0;
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    ph += tone * (1 + 0.3 * Math.exp(-t / 0.012)) / SR;
    const tv = Math.sin(TAU * ph) * Math.exp(-t / ttau);
    hpf.proc(white()); l += la * (hpf.hp - l);
    const nv = l * Math.exp(-t / ntau) * snappy;
    out[n] = sat((tv * 0.7 + nv) * Math.min(1, t / 0.0008), 1.3);
  }
  return fadeEdges(out, 2, 64);
}

// Хлопок: три быстрые вспышки шума + хвост.
function clap(vel, p) {
  const out = buf(0.35);
  const bp = new SVF(p.f || 1200, 1.4);
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    let e = 0;
    for (const o of [0, 0.009, 0.019]) if (t >= o) e += Math.exp(-(t - o) / 0.005);
    e += 0.6 * Math.exp(-t / (p.tau || 0.08)) * Math.min(1, t / 0.02);
    bp.proc(white());
    out[n] = bp.bp * e * 1.6;
  }
  return fadeEdges(out, 2, 64);
}

// Хэт: высокочастотный шум + «металл» из квадратов (как у 808).
const HAT_F = [205.3, 304.4, 369.6, 522.7, 540, 800];
function hat(vel, p) {
  const tau = p.tau || 0.02, out = buf(tau * 7 + 0.01);
  const hpf = new SVF(p.hp || 7000, 0.7), bpm = new SVF(10000, 1.2);
  const oscs = HAT_F.map(() => new Osc('sqr', R()));
  const metal = p.metal ?? 0.5;
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    let m = 0;
    for (let i = 0; i < 6; i++) m += oscs[i].next(HAT_F[i] * 1.7);
    bpm.proc(m / 6);
    hpf.proc(white() * (1 - metal) + bpm.bp * metal * 2);
    out[n] = hpf.hp * Math.exp(-t / tau) * Math.min(1, t / 0.0005);
  }
  return fadeEdges(out, 2, 32);
}

// Шейкер: полосовой шум с мягкой атакой.
function shaker(vel, p) {
  const out = buf(0.16), bp = new SVF(p.f || 5500, 1.2);
  const tau = p.tau || 0.03;
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    bp.proc(white());
    out[n] = bp.bp * Math.min(1, t / 0.008) * Math.exp(-t / tau) * 1.4;
  }
  return fadeEdges(out, 2, 32);
}

// Том: синус со спадом высоты + немного шума.
function tom(vel, p) {
  const f = p.f || 110, tau = p.tau || 0.17, sw = p.sweep ?? 0.7;
  const out = buf(tau * 7);
  const lp = new SVF(1500, 0.7);
  let ph = 0;
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    ph += f * (1 + sw * Math.exp(-t / 0.03)) / SR;
    lp.proc(white());
    const v = Math.sin(TAU * ph) * Math.exp(-t / tau) + lp.lp * 0.4 * Math.exp(-t / 0.02);
    out[n] = sat(v * Math.min(1, t / 0.001), 1.2);
  }
  return fadeEdges(out, 2, 64);
}

// Тайко: низкий «удар» мембраны (основной тон + две моды) + шлепок бати.
function taiko(vel, p) {
  const f = p.f || 68, tau = p.tau || 0.35;
  const out = buf(tau * 6 + 0.05);
  const lpn = new SVF(700, 0.7), bps = new SVF(1800, 1.5);
  let p1 = 0, p2 = 0, p3 = 0;
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    const bend = 1 + 0.5 * Math.exp(-t / 0.025);
    p1 += f * bend / SR; p2 += f * 1.58 * bend / SR; p3 += f * 2.13 * bend / SR;
    let v = Math.sin(TAU * p1) * Math.exp(-t / tau)
      + 0.35 * Math.sin(TAU * p2) * Math.exp(-t / (tau * 0.4))
      + 0.15 * Math.sin(TAU * p3) * Math.exp(-t / (tau * 0.2));
    const w = white(); lpn.proc(w); bps.proc(w);
    v += lpn.lp * 0.9 * Math.exp(-t / 0.03) + bps.bp * (p.slap ?? 0.35) * Math.exp(-t / 0.008);
    out[n] = sat(v * Math.min(1, t / 0.001), 1.5);
  }
  return fadeEdges(out, 2, 64);
}

// Деревянные колотушки (хёсиги) / римшот: резонанс + короткий щелчок.
function wood(vel, p) {
  const f = p.f || 2300, tau = p.tau || 0.016, out = buf(0.12);
  const bp = new SVF(f * 1.2, 4);
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    bp.proc(white());
    out[n] = (Math.sin(TAU * f * t) * Math.exp(-t / tau) + 0.5 * Math.sin(TAU * f * 1.51 * t) * Math.exp(-t / (tau * 0.6))
      + bp.bp * 1.2 * Math.exp(-t / 0.004));
  }
  return fadeEdges(out, 1, 32);
}

// Наковальня / металл: негармонические парциалы с разным затуханием.
function anvil(vel, p) {
  const f = p.f || 780, dk = p.decay || 1;
  const parts = [[1, 1, 1.0], [2.76, 0.6, 0.7], [5.4, 0.45, 0.45], [8.93, 0.3, 0.3], [13.34, 0.18, 0.18]];
  const out = buf(1.4 * dk + 0.05), hp = new SVF(4000, 0.7);
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    let v = 0;
    for (const [m, g, d] of parts) {
      const tt = d * dk * 0.25;
      v += g * Math.exp(-t / tt) * (Math.sin(TAU * f * m * t) + 0.5 * Math.sin(TAU * (f * m + 1.7) * t));
    }
    hp.proc(white());
    out[n] = v * 0.45 + hp.hp * Math.exp(-t / 0.003) * 0.8;
  }
  return fadeEdges(out, 1, 64);
}

// Тарелка (стерео): шум + металл, длинный хвост.
function crash(vel, p) {
  const tau = p.tau || 0.55, N = Math.ceil(tau * 7 * SR);
  const L = new Float32Array(N), Rr = new Float32Array(N);
  const hl = new SVF(p.hp || 3500, 0.7), hr = new SVF((p.hp || 3500) * 1.05, 0.7);
  const oscs = HAT_F.map(() => new Osc('sqr', R()));
  for (let n = 0; n < N; n++) {
    const t = n / SR;
    let m = 0;
    for (let i = 0; i < 6; i++) m += oscs[i].next(HAT_F[i] * 2.3);
    m /= 6;
    const e = Math.exp(-t / tau) * (1 + 1.5 * Math.exp(-t / 0.03)) * Math.min(1, t / 0.002);
    hl.proc(white() + m * 0.5); hr.proc(white() + m * 0.5);
    L[n] = hl.hp * e * 0.6; Rr[n] = hr.hp * e * 0.6;
  }
  fadeEdges(L, 2, 128); fadeEdges(Rr, 2, 128);
  return { L, R: Rr };
}

// Литавры: модальные парциалы + мягкий удар колотушки.
function timpani(vel, p) {
  const f = p.f || 73, tau = p.tau || 0.7, out = buf(tau * 6);
  const parts = [[1, 1, 1], [1.5, 0.5, 0.6], [1.99, 0.3, 0.45], [2.44, 0.15, 0.3]];
  const lp = new SVF(500, 0.7);
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    const bend = 1 + 0.08 * Math.exp(-t / 0.05);
    let v = 0;
    for (const [m, g, d] of parts) v += g * Math.sin(TAU * f * m * bend * t) * Math.exp(-t / (tau * d));
    lp.proc(white());
    out[n] = sat((v + lp.lp * Math.exp(-t / 0.02)) * Math.min(1, t / 0.002), 1.2);
  }
  return fadeEdges(out, 2, 64);
}

// Гром (стерео): треск в начале + долгий раскат из «коричневого» шума с медленной модуляцией.
function thunder(vel, p) {
  const dur = p.dur || 4, N = Math.ceil(dur * SR);
  const ch = [new Float32Array(N), new Float32Array(N)];
  for (let c = 0; c < 2; c++) {
    const lp = new SVF(300, 0.8), hp = new SVF(2500, 0.7);
    let b = 0, mod = 0.5, modT = 0.5;
    const out = ch[c];
    for (let n = 0; n < N; n++) {
      const t = n / SR;
      if ((n & 1023) === 0) modT = 0.25 + R() * 0.75;
      mod += (modT - mod) * 0.0004;
      b = b * 0.996 + white() * 0.06;
      if ((n & 15) === 0) lp.set(90 + 500 * Math.exp(-t / 0.5) + 250 * mod, 0.8);
      lp.proc(b);
      let v = lp.lp * Math.min(1, t / 0.12) * Math.exp(-t / (dur * 0.32)) * mod * 2.2;
      if (p.crack !== false) { hp.proc(white()); v += hp.hp * 0.5 * Math.exp(-t / 0.09) * (0.5 + R() * 0.5); }
      out[n] = v;
    }
    fadeEdges(out, 4, 4000);
  }
  return { L: ch[0], R: ch[1] };
}

// Подъём (стерео): шум через полосовой фильтр со скольжением частоты вверх.
function riser(vel, p) {
  const dur = p.dur || 2, N = Math.ceil(dur * SR);
  const L = new Float32Array(N), Rr = new Float32Array(N);
  const bl = new SVF(400, 2), br = new SVF(400, 2);
  const f0 = p.f0 || 300, f1 = p.f1 || 9000;
  for (let n = 0; n < N; n++) {
    const t = n / SR, k = t / dur;
    if ((n & 31) === 0) { const fc = f0 * Math.pow(f1 / f0, k); bl.set(fc, 2); br.set(fc * 1.03, 2); }
    bl.proc(white()); br.proc(white());
    const e = k * k;
    L[n] = bl.bp * e; Rr[n] = br.bp * e;
  }
  fadeEdges(L, 64, 256); fadeEdges(Rr, 64, 256);
  return { L, R: Rr };
}

// Удар-«бум» для акцентов: низкий синус с падением высоты + шумовой хвост.
function boom(vel, p) {
  const tau = p.tau || 0.5, out = buf(tau * 6);
  const lp = new SVF(400, 0.7);
  let ph = 0;
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    ph += (38 + 70 * Math.exp(-t / 0.06)) / SR;
    lp.proc(white());
    out[n] = sat((Math.sin(TAU * ph) * Math.exp(-t / tau) + lp.lp * 0.8 * Math.exp(-t / 0.15)) * Math.min(1, t / 0.002), 1.4);
  }
  return fadeEdges(out, 2, 128);
}

// Капля воды: короткий синус с быстрым подъёмом высоты.
function drip(vel, p) {
  const f = p.f || 1400, out = buf(0.3);
  let ph = 0;
  for (let n = 0; n < out.length; n++) {
    const t = n / SR;
    ph += f * (0.6 + 0.8 * (1 - Math.exp(-t / 0.025))) / SR;
    out[n] = Math.sin(TAU * ph) * Math.exp(-t / 0.045) * Math.min(1, t / 0.002);
  }
  return fadeEdges(out, 2, 64);
}

// =====================================================================
//                  ЭФФЕКТЫ (считаются по кольцу цикла)
// Перед основным проходом фильтры «прогреваются» на последних секундах цикла,
// поэтому состояние на стыке совпадает и хвост конца звучит в начале.
// =====================================================================
const COMB = [1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617], ALLP = [556, 441, 341, 225];
function reverbRing(inL, inR, p) {
  const len = inL.length, outL = new Float32Array(len), outR = new Float32Array(len);
  const fb = 0.7 + 0.28 * p.size, damp = p.damp, warm = Math.min(len, Math.ceil(8 * SR));
  const pre = Math.round((p.predelay || 0) * SR);
  for (let c = 0; c < 2; c++) {
    const inp = c ? inR : inL, out = c ? outR : outL, sp = c ? 23 : 0;
    const cb = COMB.map((n) => new Float32Array(n + sp)), cf = new Float64Array(8), ci = new Int32Array(8);
    const ab = ALLP.map((n) => new Float32Array(n + sp)), ai = new Int32Array(4);
    const hpc = opCoef(p.hp || 200), lpc = opCoef(p.lp || 9000);
    let hl = 0, ll = 0;
    for (let k = -warm; k < len; k++) {
      const idx = k < 0 ? k + len : k;
      let x = inp[idx];
      hl += hpc * (x - hl); x -= hl; ll += lpc * (x - ll); x = ll * 0.015;
      let s = 0;
      for (let j = 0; j < 8; j++) {
        const b = cb[j], o = b[ci[j]];
        cf[j] = o * (1 - damp) + cf[j] * damp;
        b[ci[j]] = x + cf[j] * fb;
        if (++ci[j] >= b.length) ci[j] = 0;
        s += o;
      }
      for (let j = 0; j < 4; j++) {
        const b = ab[j], o = b[ai[j]];
        b[ai[j]] = s + o * 0.5;
        s = o - s;
        if (++ai[j] >= b.length) ai[j] = 0;
      }
      if (k >= 0) out[(idx + pre) % len] = s * 3;
    }
  }
  return [outL, outR];
}

// Пинг-понг задержка с ФНЧ в обратной связи.
function delayRing(inL, inR, p, spb) {
  const len = inL.length, D = Math.max(1, Math.round(p.beats * spb * SR)), fb = p.fb;
  const lpc = opCoef(p.lp || 4000), hpc = opCoef(p.hp || 180);
  const bl = new Float32Array(D), br = new Float32Array(D);
  const outL = new Float32Array(len), outR = new Float32Array(len);
  const warm = Math.min(len, Math.ceil(6 * SR));
  let i = 0, l1 = 0, l2 = 0, h = 0;
  for (let k = -warm; k < len; k++) {
    const idx = k < 0 ? k + len : k;
    const oL = bl[i], oR = br[i];
    l1 += lpc * (oR - l1); l2 += lpc * (oL - l2);
    const x = (inL[idx] + inR[idx]) * 0.5;
    h += hpc * (x - h);
    bl[i] = (x - h) + l1 * fb;
    br[i] = l2 * fb;
    if (++i >= D) i = 0;
    if (k >= 0) { outL[idx] = oL; outR[idx] = oR; }
  }
  return [outL, outR];
}

// ФВЧ против постоянной составляющей (по кольцу).
function dcRing(x, fc) {
  const len = x.length, a = opCoef(fc), warm = Math.min(len, Math.ceil(2 * SR));
  let lo = 0;
  for (let k = -warm; k < len; k++) {
    const idx = k < 0 ? k + len : k;
    lo += a * (x[idx] - lo);
    if (k >= 0) x[idx] -= lo;
  }
}

// Пиковый лимитер с упреждением (по кольцу): пик гарантированно ≤ thr.
function limitRing(L, Rr, thr, pre) {
  const len = L.length, W = Math.round(0.0025 * SR);
  const gn = new Float32Array(len), h = new Float32Array(len);
  for (let i = 0; i < len; i++) {
    const a = Math.max(Math.abs(L[i]), Math.abs(Rr[i])) * pre;
    gn[i] = a > thr ? thr / a : 1;
  }
  // h[k] = min(gn[k..k+W]) по кольцу — скользящий минимум на деке
  const dq = new Int32Array(len + W + 1);
  let head = 0, tail = 0;
  for (let k = len + W - 1; k >= 0; k--) {
    const v = gn[k % len];
    while (tail > head && gn[dq[tail - 1] % len] >= v) tail--;
    dq[tail++] = k;
    while (dq[head] > k + W) head++;
    if (k < len) h[k] = gn[dq[head] % len];
  }
  const s = new Float32Array(len);
  let sum = 0;
  for (let j = len - W; j < len; j++) sum += h[j];
  for (let i = 0; i < len; i++) { sum += h[i] - h[(i - W + len) % len]; s[i] = sum / W; }
  const rc = 1 - Math.exp(-1 / (0.08 * SR));
  let r = 1;
  for (let pass = 0; pass < 2; pass++) {
    for (let i = 0; i < len; i++) {
      r = s[i] < r ? s[i] : r + (s[i] - r) * rc;
      if (pass) { L[i] *= pre * r; Rr[i] *= pre * r; }
    }
  }
}

// =====================================================================
//                 НОТЫ, ЛАДЫ, АККОРДЫ, ПАРТИТУРА
// =====================================================================
const SCALES = {
  major: [0, 2, 4, 5, 7, 9, 11], minor: [0, 2, 3, 5, 7, 8, 10], harm: [0, 2, 3, 5, 7, 8, 11],
  phryg: [0, 1, 3, 5, 7, 8, 10], phrygDom: [0, 1, 4, 5, 7, 8, 10], dorian: [0, 2, 3, 5, 7, 9, 10],
  miyako: [0, 1, 5, 7, 8], // ин-лад (мияко-буси): D Eb G A Bb
};
function degMidi(root, scale, deg, acc = 0) {
  const n = scale.length, o = Math.floor(deg / n), i = ((deg % n) + n) % n;
  return root + 12 * o + scale[i] + acc;
}
// Мелодия строкой: «ступень[#|b]:длительность_в_16-х[!]», «-:4» — пауза. «!» — акцент.
function parseMel(str) {
  const out = [];
  let pos = 0;
  for (const tok of str.trim().split(/\s+/)) {
    if (tok === '|' || tok === '') continue;
    const m = /^(-|r|-?\d+)([#b]?)(?::(\d+(?:\.\d+)?))?(!?)$/.exec(tok);
    if (!m) throw new Error('Плохой токен мелодии: ' + tok);
    const dur = m[3] ? parseFloat(m[3]) : 2;
    if (m[1] !== '-' && m[1] !== 'r') {
      out.push({ deg: parseInt(m[1], 10), acc: m[2] === '#' ? 1 : m[2] === 'b' ? -1 : 0, pos, dur, accent: m[4] === '!' });
    }
    pos += dur;
  }
  return { notes: out, len: pos };
}
const PC = { C: 0, D: 2, E: 4, F: 5, G: 7, A: 9, B: 11 };
const QUAL = {
  '': [0, 4, 7], m: [0, 3, 7], 5: [0, 7], sus4: [0, 5, 7], sus2: [0, 2, 7], dim: [0, 3, 6],
  aug: [0, 4, 8], 7: [0, 4, 7, 10], m7: [0, 3, 7, 10], maj7: [0, 4, 7, 11], madd9: [0, 3, 7, 14], add9: [0, 4, 7, 14],
};
function chord(name) {
  const m = /^([A-G])([#b]?)(.*)$/.exec(name);
  if (!m || !QUAL[m[3]]) throw new Error('Плохой аккорд: ' + name);
  const root = (PC[m[1]] + (m[2] === '#' ? 1 : m[2] === 'b' ? -1 : 0) + 12) % 12;
  const iv = QUAL[m[3]];
  return { name, root, iv, pcs: iv.map((x) => (root + x) % 12) };
}
const pcOf = (m) => ((m % 12) + 12) % 12;
// Ближайшая к center нота класса pc.
function nearPc(pc, center) {
  let best = center, bd = 99;
  for (let m = center - 6; m <= center + 6; m++) if (pcOf(m) === pc && Math.abs(m - center) < bd) { bd = Math.abs(m - center); best = m; }
  return best;
}
// Все тоны аккорда в диапазоне [lo, hi] по возрастанию (для арпеджио).
function chordRange(ch, lo, hi) {
  const out = [];
  for (let m = lo; m <= hi; m++) if (ch.pcs.includes(pcOf(m))) out.push(m);
  return out;
}
// Тесное расположение вокруг center.
function voicing(ch, center) {
  return [...new Set(ch.pcs.map((pc) => nearPc(pc, center)))].sort((a, b) => a - b);
}
const VEL = { X: 1, x: 0.82, o: 0.58, g: 0.32 };
const V = (fn, p, mix) => ({ fn, p: p || {}, mix: mix || {} });

class Track {
  constructor(o) {
    Object.assign(this, o);
    this.spb = 60 / o.bpm;
    this.len = Math.round(o.bars * 4 * this.spb * SR);
    const L = this.len;
    this.dL = new Float32Array(L); this.dR = new Float32Array(L);
    this.rL = new Float32Array(L); this.rR = new Float32Array(L);
    this.eL = new Float32Array(L); this.eR = new Float32Array(L);
    this.rev = Object.assign({ size: 0.82, damp: 0.35, wet: 1, hp: 220, lp: 9000, predelay: 0.012 }, o.rev || {});
    this.dly = Object.assign({ beats: 0.75, fb: 0.35, lp: 3500, wet: 1, toRev: 0.3 }, o.dly || {});
    this.duckCurve = null;
    this.energy = {};
    this.cache = {};
    R = mulberry32(o.seed || 1);
  }
  // Положить сигнал в кольцевой буфер (позиция в секундах может быть отрицательной).
  add(sig, tSec, m) {
    const len = this.len, st = Math.round(tSec * SR);
    const g = m.gain ?? 1, pan = clamp(m.pan ?? 0, -1, 1);
    const isSt = !(sig instanceof Float32Array);
    let gl, gr;
    if (isSt) { gl = pan > 0 ? 1 - pan : 1; gr = pan < 0 ? 1 + pan : 1; } else {
      const th = (pan + 1) * Math.PI / 4; gl = Math.cos(th) * Math.SQRT2; gr = Math.sin(th) * Math.SQRT2;
    }
    gl *= g; gr *= g;
    const rv = m.rev || 0, dl = m.dly || 0, dd = m.duck || 0, duck = dd && this.duckCurve ? this.duckCurve : null;
    const A = isSt ? sig.L : sig, B = isSt ? sig.R : sig;
    let idx = ((st % len) + len) % len, e = 0, lo = 0;
    const kw = 0.017; // ФВЧ ~120 Гц для оценки баланса (грубое K-взвешивание)
    for (let i = 0; i < A.length; i++) {
      const k = duck ? 1 - dd * (1 - duck[idx]) : 1;
      const l = A[i] * gl * k, r = B[i] * gr * k;
      this.dL[idx] += l; this.dR[idx] += r;
      if (rv) { this.rL[idx] += l * rv; this.rR[idx] += r * rv; }
      if (dl) { this.eL[idx] += l * dl; this.eR[idx] += r * dl; }
      const s = l + r; lo += kw * (s - lo); e += (s - lo) * (s - lo);
      if (++idx === len) idx = 0;
    }
    const nm = m.name || '?';
    this.energy[nm] = (this.energy[nm] || 0) + e;
  }
  // Нота: beat — доля от начала трека, durB — длительность в долях.
  n(v, beat, durB, midi, vel = 1, ex) {
    const p = ex && ex.p ? Object.assign({}, v.p, ex.p) : v.p;
    const m = ex ? Object.assign({}, v.mix, ex) : v.mix;
    const sig = v.fn(mtof(midi), durB * this.spb, vel, p);
    const jit = (m.jit ?? 0.004) * (R() * 2 - 1);
    this.add(sig, beat * this.spb + jit, Object.assign({}, m, { gain: (m.gain ?? 1) * vel }));
  }
  // Удар ударного инструмента.
  hit(v, beat, vel = 1, ex) {
    const p = ex && ex.p ? Object.assign({}, v.p, ex.p) : v.p;
    const m = ex ? Object.assign({}, v.mix, ex) : v.mix;
    const hv = vel * (1 + ((m.hum ?? 0.1) * (R() - 0.5)));
    // кеш: по 3 варианта на набор параметров (ударные не зависят от громкости внутри)
    const key = v.fn.name + JSON.stringify(p);
    const c = this.cache[key] || (this.cache[key] = []);
    let sig;
    if (c.length < 3) { sig = v.fn(1, p); c.push(sig); } else sig = c[Math.floor(R() * 3)];
    const jit = (m.jit ?? 0.0015) * (R() * 2 - 1);
    this.add(sig, beat * this.spb + jit, Object.assign({}, m, { gain: (m.gain ?? 1) * hv }));
  }
  // Ритм строкой: символ = шаг (по умолчанию 16-я). X x o g — громкости, «.» — пусто.
  pat(v, bar, str, ex = {}) {
    const s = str.replace(/[\s|]/g, ''), step = ex.step || 0.25, vm = ex.vel ?? 1, sw = ex.swing || 0;
    for (let i = 0; i < s.length; i++) {
      const vel = VEL[s[i]];
      if (!vel) continue;
      const b = bar * 4 + (ex.off || 0) + i * step + (i % 2 ? sw * step : 0);
      this.hit(v, b, vel * vm, ex);
    }
  }
  // Мелодия строкой (см. parseMel) в ладу o.scale от o.root; o.glide — легато с портаменто.
  mel(v, beat, str, o) {
    const { notes, len } = parseMel(str);
    let prevF = 0, prevEnd = -1;
    for (const nt of notes) {
      const midi = degMidi(o.root, o.scale, nt.deg, nt.acc) + (o.oct || 0);
      const pp = Object.assign({}, o.p || {});
      if (o.glide && prevEnd === nt.pos) pp.glideFrom = prevF;
      if (o.pfn) Object.assign(pp, o.pfn(nt, midi));
      const ex = Object.assign({}, o.ex || {}, { p: pp });
      const vel = (o.vel ?? 0.9) * (nt.accent ? 1.15 : 1) * (1 + (R() - 0.5) * 0.08);
      this.n(v, beat + nt.pos * 0.25, nt.dur * 0.25 * (o.legato ?? 0.92), midi, vel, ex);
      prevF = mtof(midi); prevEnd = nt.pos + nt.dur;
    }
    return len * 0.25;
  }
  // Аккорд-удар: тесное расположение вокруг center.
  chordHit(v, beat, durB, ch, center, vel = 1, ex) {
    for (const m of voicing(ch, center)) this.n(v, beat, durB, m, vel, ex);
  }
  // Арпеджио по тонам аккорда: idx — индексы в chordRange(lo..hi), -1 — пауза; шаг в долях.
  arp(v, beat, ch, idx, lo, hi, o = {}) {
    const tones = chordRange(ch, lo, hi), step = o.step || 0.25;
    idx.forEach((k, i) => {
      if (k < 0) return;
      const m = tones[Math.min(k, tones.length - 1)];
      const vel = (o.vel ?? 0.8) * (o.accent && i % (o.accent) === 0 ? 1.15 : 1) * (1 + (R() - 0.5) * 0.1);
      this.n(v, beat + i * step, step * (o.gate || 1.5), m, vel, o.ex);
    });
  }
  // Сайдчейн: провалы громкости после каждой из долей beats (для «качающих» пэдов/баса).
  setDuck(beats, relB = 0.5) {
    const len = this.len, c = new Float32Array(len).fill(1), rel = Math.round(relB * this.spb * SR), pre = 120;
    for (const b of beats) {
      const st = Math.round(b * this.spb * SR);
      for (let i = -pre; i < rel; i++) {
        const g = i < 0 ? -i / pre : Math.pow(i / rel, 0.6);
        const k = ((st + i) % len + len) % len;
        if (g < c[k]) c[k] = g;
      }
    }
    this.duckCurve = c;
  }
  // Сведение: задержка → реверб → сумма → ФВЧ → лимитер.
  master() {
    const len = this.len;
    const [dlL, dlR] = delayRing(this.eL, this.eR, this.dly, this.spb);
    const tr = this.dly.toRev;
    for (let i = 0; i < len; i++) { this.rL[i] += dlL[i] * tr; this.rR[i] += dlR[i] * tr; }
    const [rvL, rvR] = reverbRing(this.rL, this.rR, this.rev);
    const L = this.dL, Rr = this.dR, dw = this.dly.wet, rw = this.rev.wet;
    for (let i = 0; i < len; i++) { L[i] += dlL[i] * dw + rvL[i] * rw; Rr[i] += dlR[i] * dw + rvR[i] * rw; }
    dcRing(L, 20); dcRing(Rr, 20);
    let pk = 1e-9, ss = 0;
    for (let i = 0; i < len; i++) { pk = Math.max(pk, Math.abs(L[i]), Math.abs(Rr[i])); ss += L[i] * L[i] + Rr[i] * Rr[i]; }
    const rms = Math.sqrt(ss / (2 * len)) / pk;
    for (let i = 0; i < len; i++) { L[i] /= pk; Rr[i] /= pk; }
    // мягкое лимитирование до пик-фактора ~14 дБ (хватает для −16 LUFS при TP −1.5), не больше 4 дБ
    const thr = 0.89, pre = clamp(thr * Math.pow(10, -14 / 20) / rms, 1, Math.pow(10, 4 / 20));
    limitRing(L, Rr, thr, pre);
    this.crestIn = 20 * Math.log10(1 / rms); this.limDb = 20 * Math.log10(pre);
    // Точка начала файла: самая тихая точка (у нуля в обоих каналах) за 25 мс до сильной доли.
    // Кольцо непрерывно, поэтому поворот не ломает стык, а первый/последний сэмплы — у нуля
    // (на случай, если браузер вставит паузу при loop). Плюс микро-фейд 32 сэмпла по краям.
    const win = Math.round(0.025 * SR);
    let best = 0, bv = 9;
    for (let k = len - win; k < len; k++) {
      const v = Math.max(Math.abs(L[k]), Math.abs(Rr[k])) + Math.max(Math.abs(L[k - 1]), Math.abs(Rr[k - 1]));
      if (v < bv) { bv = v; best = k; }
    }
    const oL = new Float32Array(len), oR = new Float32Array(len);
    for (let i = 0; i < len; i++) { const k = (best + i) % len; oL[i] = L[k]; oR[i] = Rr[k]; }
    for (let i = 0; i < 32; i++) {
      const g = 0.5 - 0.5 * Math.cos(Math.PI * i / 32);
      oL[i] *= g; oR[i] *= g; oL[len - 1 - i] *= g; oR[len - 1 - i] *= g;
    }
    this.startOffsetMs = (len - best) / SR * 1000;
    return { L: oL, R: oR };
  }
}

// ---------- Запись WAV и кодирование ----------
function writeWav(file, L, Rr) {
  const n = L.length, b = Buffer.alloc(44 + n * 4);
  b.write('RIFF', 0); b.writeUInt32LE(36 + n * 4, 4); b.write('WAVE', 8); b.write('fmt ', 12);
  b.writeUInt32LE(16, 16); b.writeUInt16LE(1, 20); b.writeUInt16LE(2, 22); b.writeUInt32LE(SR, 24);
  b.writeUInt32LE(SR * 4, 28); b.writeUInt16LE(4, 32); b.writeUInt16LE(16, 34); b.write('data', 36); b.writeUInt32LE(n * 4, 40);
  const dr = mulberry32(12345); // TPDF-дизеринг (свой ГСЧ)
  for (let i = 0; i < n; i++) {
    const dl = (dr() - dr()), dR = (dr() - dr());
    b.writeInt16LE(clamp(Math.round(L[i] * 32767 + dl), -32768, 32767), 44 + i * 4);
    b.writeInt16LE(clamp(Math.round(Rr[i] * 32767 + dR), -32768, 32767), 46 + i * 4);
  }
  fs.writeFileSync(file, b);
}
function ffmpeg(args) {
  const r = spawnSync('ffmpeg', args, { encoding: 'utf8', maxBuffer: 64 << 20 });
  if (r.status !== 0) throw new Error('ffmpeg: ' + (r.stderr || '').slice(-1500));
  return r.stderr || '';
}
// Двухпроходная нормализация громкости: замер loudnorm → линейное усиление до −16 LUFS
// (линейное, чтобы громкость не «плыла» и стык цикла оставался ровным), TP ≤ −1.5 дБ.
function encode(wav, mp3) {
  const s = ffmpeg(['-hide_banner', '-nostats', '-i', wav, '-af', 'loudnorm=I=-16:TP=-1.5:LRA=11:print_format=json', '-f', 'null', '-']);
  const js = JSON.parse(s.slice(s.lastIndexOf('{'), s.lastIndexOf('}') + 1));
  const I = parseFloat(js.input_i), TP = parseFloat(js.input_tp);
  let gain = -16 - I;
  if (TP + gain > -1.5) gain = -1.5 - TP;
  ffmpeg(['-hide_banner', '-nostats', '-y', '-i', wav, '-af', `volume=${gain.toFixed(2)}dB`,
    '-ar', '44100', '-ac', '2', '-codec:a', 'libmp3lame', '-b:a', '96k', mp3]);
  return { I, TP, gain };
}

// =====================================================================
//                              ТРЕКИ
// =====================================================================
const TRACKS = {};
function def(name, meta, fn) { TRACKS[name] = { meta: Object.assign({ name }, meta), fn }; }
// Шаг баса к следующему корню по ладу (проходящая нота на последней восьмой).
function approach(from, to, pcs) {
  if (to === from) return from + 7 > 52 ? from - 5 : from + 7;
  const dir = to > from ? -1 : 1;
  for (const d of [1, 2]) if (pcs.includes(pcOf(to + dir * d))) return to + dir * d;
  return to + dir;
}

// ---------------------------------------------------------------------
// HUB — тёплая тема города/лобби (не боевая). Соль мажор, 90 BPM.
// Лютня перебором, мягкий пэд, флейта, челеста, лёгкая перкуссия.
// ---------------------------------------------------------------------
def('hub', {
  bpm: 90, bars: 24, seed: 101, key: 'G major',
  desc: 'лютня (KS), флейта, челеста (FM), пэд, бас, шейкер/бочка/римшот',
  rev: { size: 0.8, damp: 0.45 }, dly: { beats: 0.75, fb: 0.3 },
}, (T) => {
  const lute = V(pluck, { decay: 2.4, damp: 0.38, bright: 0.5, pick: 0.18, body: 0.12, release: 0.15 }, { gain: 0.75, pan: -0.15, rev: 0.3, name: 'lute' });
  const luteLead = V(pluck, { decay: 2.8, damp: 0.22, bright: 0.68, pick: 0.12, body: 0.1 }, { gain: 1.6, pan: 0.12, rev: 0.35, dly: 0.18, name: 'luteLead' });
  const fl = V(flute, { breath: 0.14, vib: 0.12, a: 0.06, r: 0.16 }, { gain: 0.42, pan: 0.1, rev: 0.4, dly: 0.14, name: 'flute' });
  const pad = V(synth, { wave: 'saw', voices: 4, detune: 14, stereo: true, cutoff: 850, keytrack: 0, q: 0.7, a: 0.7, d: 1, s: 0.9, r: 0.8 }, { gain: 0.09, rev: 0.5, name: 'pad' });
  const bass = V(synth, { wave: 'tri', wave2: 'sin', mix2: 0.7, cutoff: 500, keytrack: 0, fenv: 900, fdecay: 0.12, a: 0.004, d: 0.35, s: 0.55, r: 0.1 }, { gain: 0.29, name: 'bass' });
  const cel = V(bell, { ratio: 3.5, index: 1.1, decay: 2.4, idecay: 0.4 }, { gain: 0.22, pan: 0.3, rev: 0.45, dly: 0.25, name: 'celesta' });
  const kk = V(kick, { f0: 115, f1: 50, tau: 0.11, click: 0.08 }, { gain: 0.32, name: 'kick' });
  const sh = V(shaker, { f: 6200, tau: 0.028 }, { gain: 0.22, pan: 0.35, rev: 0.12, name: 'shaker' });
  const rim = V(wood, { f: 1750, tau: 0.02 }, { gain: 0.22, pan: -0.25, rev: 0.25, name: 'rim' });

  const A = ['G', 'Em', 'C', 'D', 'G', 'Em', 'Am', 'D'], B = ['C', 'D', 'Bm', 'Em', 'Am', 'Bm', 'C', 'D'];
  const prog = [...A, ...B, ...A].map(chord);
  const root = 67, scale = SCALES.major, keyPcs = scale.map((x) => (x + 7) % 12);
  const mA = ['2:4 4:4 7:6 6:2', '5:4 4:2 2:2 0:8', '1:2 2:2 3:4 5:4 4:2 3:2', '2:4 1:12',
    '2:2 4:2 7:4 8:2 7:2 6:2 4:2', '5:4 7:4 6:2 5:2 4:4', '3:4 5:4 4:2 3:2 2:2 1:2', '4:8 -:8'];
  const mB = ['5:6 4:2 3:4 0:4', '6:6 5:2 4:4 1:4', '4:4 6:4 4:4 2:4', '5:8 7:4 5:4',
    '8:4 7:4 5:4 3:4', '6:4 4:4 2:4 4:4', '5:4 4:4 3:4 5:4', '6:8 4:4 1:4'];

  for (let bar = 0; bar < 24; bar++) {
    const ch = prog[bar], b0 = bar * 4, inB = bar >= 8 && bar < 16;
    T.chordHit(pad, b0, 4, ch, 62, 0.8);
    // лютня: басовая струна + перебор восьмыми
    T.n(lute, b0, 2, nearPc(ch.root, 50), 0.9);
    T.arp(lute, b0 + 0.5, ch, inB ? [2, 1, 3, 2, 4, 3, 2] : [1, 2, 3, 1, 2, 3, 2], 55, 74, { step: 0.5, gate: 2.5, vel: 0.6 });
    // бас: корень — квинта — корень — проходящая
    const br = nearPc(ch.root, 43), fifth = br + 7 > 52 ? br - 5 : br + 7;
    const nr = nearPc(prog[(bar + 1) % 24].root, 43);
    T.n(bass, b0, 1.4, br, 0.9); T.n(bass, b0 + 1.5, 0.45, fifth, 0.55);
    T.n(bass, b0 + 2, 1.4, br, 0.75); T.n(bass, b0 + 3.5, 0.45, approach(br, nr, keyPcs), 0.55);
    // перкуссия
    T.pat(sh, bar, 'x.o.x.o.x.o.x.oo', { vel: bar < 4 ? 0.7 : 1 });
    if (bar >= 4) T.pat(kk, bar, inB ? 'x.......x..x....' : 'x.......x.......');
    if (bar >= 8) T.pat(rim, bar, bar % 8 === 7 ? '....x.......x.xx' : '....x.......x...');
    if (inB) { T.n(cel, b0, 1.8, nearPc(ch.pcs[1], 79), 0.7); T.n(cel, b0 + 2, 1.8, nearPc(ch.pcs[2], 79), 0.55); }
  }
  T.mel(fl, 0, mA.join(' '), { root, scale, vel: 0.85, legato: 0.96, glide: true });
  T.mel(luteLead, 32, mB.join(' '), { root, scale, vel: 0.8, legato: 1.7 });
  T.mel(fl, 64, mA.join(' '), { root, scale, vel: 0.9, legato: 0.96, glide: true });
  T.mel(cel, 80, mA.slice(4).join(' '), { root, scale, vel: 0.55, legato: 1.2 });
});

// Общий помощник формы: секции [имя, ключ_прогрессии] → список тактов с аккордами.
function layout(form, P) {
  const bars = [];
  for (const [sec, pk] of form) P[pk].forEach((c, i) => bars.push({ sec, i, n: P[pk].length, ch: chord(c), name: c }));
  bars.forEach((b, k) => { b.bar = k; });
  return bars;
}
const cut = (s, steps) => s.slice(0, 16 - steps) + '.'.repeat(steps); // освободить конец такта под сбивку
// Втора к мелодии: ближайший тон текущего аккорда на 3–7 полутонов ниже каждой ноты.
function harmony(T, bars, v, beat, str, o) {
  const { notes } = parseMel(str);
  for (const nt of notes) {
    const bt = beat + nt.pos * 0.25, ch = bars[Math.floor(bt / 4) % bars.length].ch;
    const m = degMidi(o.root, o.scale, nt.deg, nt.acc) + (o.oct || 0);
    let h = m - 3;
    while (h > m - 8 && !ch.pcs.includes(pcOf(h))) h--;
    if (!ch.pcs.includes(pcOf(h))) h = m - 12;
    T.n(v, bt, nt.dur * 0.25 * (o.legato ?? 0.95), h, (o.vel ?? 0.8) * (1 + (R() - 0.5) * 0.08));
  }
}
// Мелодию по секциям: возвращает долю начала секции.
const secStart = (bars, sec) => bars.findIndex((b) => b.sec === sec) * 4;

// ---------------------------------------------------------------------
// F1 / F1B — «Сакуровая долина». Ин-лад мияко-буси на D (D Eb G A Bb).
// Кото (KS), сякухати (дыхание, подъезды, вибрато), тайко/симэ/хёсиги.
// ---------------------------------------------------------------------
function biome1(T, boss) {
  const scale = SCALES.miyako, root = 62, sPcs = scale.map((x) => (x + 2) % 12);
  const koto = V(pluck, { decay: 1.7, damp: 0.12, bright: 0.85, pick: 0.08, body: 0.1, release: 0.1 }, { gain: 1.3, pan: 0.2, rev: 0.3, dly: 0.1, name: 'koto' });
  const ost = V(pluck, { decay: 1.0, damp: 0.22, bright: 0.65, pick: 0.15, release: 0.08 }, { gain: boss ? 0.55 : 0.5, pan: -0.3, rev: 0.25, name: 'kotoOst' });
  const shaku = V(flute, { breath: 0.42, vib: 0.22, vibRate: 5.3, vibDelay: 0.3, a: 0.07, r: 0.14, h2: 0.3, h3: 0.12, fall: 0.7, swell: 0.25 },
    { gain: 0.42, pan: -0.1, rev: 0.45, dly: 0.12, name: 'shakuhachi' });
  const bass = V(synth, { wave: 'saw', sub: 0.7, cutoff: 360, keytrack: 0, fenv: 900, fdecay: 0.08, q: 0.9, a: 0.003, d: 0.15, s: 0.6, r: 0.06, drive: 1.3 },
    { gain: boss ? 0.36 : 0.3, name: 'bass' });
  const pad = V(synth, { voices: 5, detune: 16, stereo: true, cutoff: 1400, keytrack: 0, a: 0.4, d: 1, s: 0.85, r: 0.5 }, { gain: 0.07, rev: 0.5, name: 'strings' });
  const stabS = V(synth, { voices: 5, detune: 18, stereo: true, cutoff: 900, fenv: 4000, fdecay: 0.12, keytrack: 0, a: 0.004, d: 0.2, s: 0.3, r: 0.15, drive: 1.5 }, { gain: 0.16, rev: 0.35, name: 'stab' });
  const oda = V(taiko, { f: 58, tau: 0.5, slap: 0.3 }, { gain: 0.45, rev: 0.25, name: 'odaiko' });
  const chu = V(taiko, { f: 108, tau: 0.22, slap: 0.45 }, { gain: 0.36, pan: 0.15, rev: 0.2, name: 'chudaiko' });
  const chuLo = V(taiko, { f: 86, tau: 0.25, slap: 0.4 }, { gain: 0.36, pan: -0.15, rev: 0.2, name: 'chudaiko' });
  const shime = V(tom, { f: 430, tau: 0.045, sweep: 0.35 }, { gain: 0.25, pan: 0.35, rev: 0.15, name: 'shime' });
  const hyo = V(wood, { f: 2100, tau: 0.02 }, { gain: 0.38, pan: -0.2, rev: 0.3, name: 'hyoshigi' });
  const sn = V(snare, { tone: 200, ntau: 0.08, snappy: 0.8 }, { gain: 0.42, rev: 0.15, name: 'snare' });
  const kane = V(anvil, { f: 1250, decay: 0.35 }, { gain: 0.11, pan: 0.4, rev: 0.2, name: 'kane' });
  const kk = V(kick, { f0: 140, f1: 48, tau: 0.12, click: 0.25 }, { gain: 0.5, name: 'kick' });
  const cr = V(crash, { tau: 0.5 }, { gain: 0.25, rev: 0.2, name: 'crash' });
  const rs = V(riser, {}, { gain: 0.25, rev: 0.3, name: 'riser' });

  const P = {
    intro: ['D5', 'D5', 'Bb', 'Asus4'],
    A: ['D5', 'D5', 'Bb', 'Asus4', 'D5', 'Gm', 'Eb', 'Asus4'],
    B: ['Gm', 'Gm', 'D5', 'D5', 'Eb', 'Bb', 'Asus4', 'Asus4'],
    C: ['D5', 'Bb', 'Gm', 'Asus4', 'D5', 'Bb', 'Eb', 'Asus4'],
    out: ['Eb', 'Bb', 'Asus4', 'Asus4'],
    bA: ['D5', 'Eb', 'D5', 'Bb', 'Gm', 'Eb', 'Asus4', 'Asus4'],
    bB: ['Gm', 'Eb', 'Bb', 'Asus4', 'Gm', 'Eb', 'Asus4', 'Asus4'],
    brk: ['D5', 'Eb', 'D5', 'Eb'],
  };
  const form = boss
    ? [['intro', 'brk'], ['A', 'bA'], ['B', 'bB'], ['brk', 'brk'], ['A2', 'bA'], ['C', 'B'], ['D', 'bA']]
    : [['intro', 'intro'], ['A', 'A'], ['A1', 'A'], ['B', 'B'], ['C', 'C'], ['A2', 'A'], ['out', 'out']];
  const bars = layout(form, P);
  const inSet = (ch) => ({ root: ch.root, pcs: ch.pcs.filter((pc) => sPcs.includes(pc)) });
  const ostA = [0, 1, 2, 1, 0, 1, 2, 3, 0, 1, 2, 1, 3, 2, 1, 0], ostB = [0, 2, 1, 2, 0, 2, 3, 2, 0, 2, 1, 2, 3, 2, 1, 2];
  const strum = (beat, set, center, dur, vel) => voicing(set, center).forEach((m, k) => T.n(koto, beat + k * 0.035, dur, m, vel * 0.8));
  const stab = (beat, ch, vel) => {
    const set = inSet(ch);
    strum(beat, set, 69, 1, vel);
    T.chordHit(stabS, beat, 0.4, set, 62, vel);
    T.n(bass, beat, 0.5, nearPc(ch.root, 40), vel);
    T.hit(oda, beat, vel);
  };

  const G = {
    intro: { oda: 'X.......X.......', chu: '....x.......x...', shime: 'o.g.o.g.o.g.o.g.' },
    main: { oda: 'X..x..x.X.......', chu: '....x.......x.o.', shime: 'x.o.x.o.x.o.x.oo', hyo: '....x.......x...', sn: '....x.......x...' },
    light: { oda: 'X.....x.X.......', chu: '....x.......x...', shime: 'x.o.x.o.x.o.x.o.', hyo: '....x.......x...', sn: '....o.......o...' },
    drive: { oda: 'X..x..x.X.......', chu: '....x.......x.o.', shime: 'x.o.x.o.x.o.x.oo', hyo: '....x.......x...', sn: '....x.......x...', kane: '..x...x...x...x.' },
    half: { oda: 'X...............', chu: '........x.......', shime: 'x...x...x...x...' },
    build: { oda: 'X.......X.......', chu: 'x.x.x.x.x.x.x.x.', shime: 'xoxoxoxoxoxoxoxo', sn: '....o.......o...' },
    bmain: { kk: 'x...x...x...x...', oda: 'X..x..x.X..x..x.', chu: '....X.......X...', sn: '....X..g....X.gg', shime: 'xoxoxoxoxoxoxoxo', hyo: '....x.......x...', kane: '..x...x...x...x.' },
    bhalf: { kk: 'x.......x.......', oda: 'X.....x.X.....x.', chu: '....X.......X...', sn: '........X.......', shime: 'x.o.x.o.x.o.x.o.' },
    bbrk: { kk: 'x..x..x...x.x...', oda: 'X..X..X...X.X...', shime: 'xoxoxoxoxoxoxoxo' },
  };
  const VOX = { oda, chu, shime, hyo, sn, kane, kk };

  for (const b of bars) {
    const { ch, bar, i, n, sec } = b, b0 = bar * 4, set = inSet(ch);
    const r = nearPc(ch.root, 40), sec2 = r + ((set.pcs[1] - ch.root + 12) % 12);
    // --- гармония
    if (sec !== 'brk' && !(boss && sec === 'intro')) T.chordHit(pad, b0, 4, set, 64, 0.8);
    const lowOst = sec === 'C' && i < 4;
    if (!(boss && (sec === 'brk' || sec === 'intro'))) {
      T.arp(ost, b0, set, bar % 2 ? ostB : ostA, lowOst ? 50 : 62, lowOst ? 69 : 81, { step: 0.25, gate: 1.6, vel: lowOst ? 0.7 : 0.55, accent: 4 });
    }
    // --- бас
    if (boss && (sec === 'brk' || sec === 'intro')) { /* только удары */ } else if (boss) {
      [r, r, r + 12, r, r, r, sec2, r, r, r, r + 12, r, sec2, r, r + 12, r].forEach((m, k) => T.n(bass, b0 + k * 0.25, 0.2, m, k % 4 === 0 ? 1 : 0.7));
    } else if (sec === 'C' && i < 4) {
      T.n(bass, b0, 2.5, r, 0.9); T.n(bass, b0 + 3, 0.9, sec2, 0.6);
    } else if (sec !== 'intro' || i >= 2) {
      [r, r, r + 12, r, r, sec2, r + 12, r].forEach((m, k) => T.n(bass, b0 + k * 0.5, 0.42, m, k % 2 ? 0.65 : 0.9));
    }
    // --- удары
    let g;
    if (boss) g = sec === 'brk' || sec === 'intro' ? G.bbrk : sec === 'B' ? G.bhalf : G.bmain;
    else g = { intro: G.intro, A: G.main, A1: G.light, B: G.drive, A2: G.drive, out: G.main }[sec] || (i < 4 ? G.half : G.build);
    const last = i === n - 1, fill = last ? 8 : i % 4 === 3 ? 4 : 0;
    for (const k of Object.keys(g)) {
      const s = fill && (k === 'chu' || k === 'oda' || k === 'sn') ? cut(g[k], fill) : g[k];
      T.pat(VOX[k], bar, s, { vel: g === G.build && k === 'chu' ? 0.6 + 0.1 * (i - 4) : 1 });
    }
    if (sec === 'C' && i >= 6) T.pat(chu, bar, 'oooooooooooooooo', { vel: 0.5 + 0.15 * (i - 6) });
    if (fill) {
      for (let k = 16 - fill; k < 16; k++) T.hit(k % 2 ? chuLo : chu, b0 + k * 0.25, 0.5 + 0.5 * (k - 16 + fill) / fill);
      if (last) T.hit(oda, b0 + 3.75, 1);
    }
    if (i === 0 && sec !== 'intro') T.hit(cr, b0, 0.9);
    if (boss && (sec === 'brk' || sec === 'intro')) {
      [0, 3, 6, 10, 12].forEach((k, j) => stab(b0 + k * 0.25, ch, j === 0 ? 1 : 0.8));
      if (last) T.hit(rs, b0, 1, { p: { dur: 4 * T.spb } });
    }
    if (boss && sec === 'D' && i % 2 === 0) stab(b0, ch, 0.9);
    if (!boss && sec === 'C' && i === 7) T.hit(rs, b0, 1, { p: { dur: 4 * T.spb } });
  }

  // --- мелодии
  const kA = '5:2 5:1 5:1 7:2 8:4 7:2 6:4 5:6 4:2 3:8 4:2 5:2 6:2 5:2 4:4 3:4 3:4 2:2 3:2 5:8 ' +
    '10:2 9:2 8:4 7:2 8:2 9:4 7:6 5:2 4:8 6:4 7:2 6:2 4:4 6:4 5:4 3:4 5:2 3:2 2:2 1:2';
  const sA = '5:12 6:2 5:2 3:16 4:8 6:8 5:12 3:4 7:8 8:4 9:4 7:16 6:8 4:4 6:4 5:16';
  const callK = '7:2 7:2 9:2 7:2 5:4 4:4 -:16 8:2 8:2 10:2 8:2 7:2 6:2 5:4 -:16 6:2 7:2 9:2 7:2 6:2 4:2 2:4 -:16 ' +
    '3:2 5:2 8:2 5:2 3:2 5:2 8:4 6:4 5:4 3:4 1:4';
  const callS = '-:16 4:4 5:4 7:8 -:16 5:4 3:4 5:8 -:16 4:8 5:4 4:4 3:2 5:2 8:2 5:2 3:2 5:2 8:4 6:4 5:4 3:4 1:4';
  const kB = '5:1 6:1 5:2 3:2 5:2 8:4 7:2 8:2 9:4 7:2 6:2 7:4 4:4 5:2 8:2 10:4 9:2 8:2 7:2 8:2 9:6 8:2 9:4 5:4 ' +
    '7:2 9:2 10:4 9:2 7:2 4:4 6:2 7:2 9:4 7:2 6:2 4:4 8:4 5:2 8:2 10:4 8:4 8:2 7:2 6:2 5:2 3:2 2:2 1:4';
  const sB = '7:8 9:4 10:4 9:8 7:4 6:4 4:4 5:4 9:8 8:16 7:4 9:4 10:8 9:4 7:4 6:4 4:4 5:8 3:8 5:16';
  const M = { root, scale };
  // сякухати: подъезд снизу на длинных нотах, лёгкий — на коротких
  const shk = (o) => Object.assign({}, M, { glide: true, legato: 0.97, pfn: (nt) => ({ bend: nt.dur >= 8 ? -1.6 : nt.dur >= 4 ? -0.7 : 0, swell: nt.dur >= 8 ? 0.35 : 0.1 }) }, o);
  const kt = (o) => Object.assign({}, M, { legato: 1.4 }, o);
  if (!boss) {
    T.mel(shaku, secStart(bars, 'intro'), '5:24 -:8 4:8 6:8 3:12 -:4', shk({ vel: 0.8 }));
    T.mel(koto, secStart(bars, 'A'), kA, kt({ vel: 0.9 }));
    T.mel(shaku, secStart(bars, 'A1'), sA, shk({ vel: 0.9 }));
    T.mel(koto, secStart(bars, 'B'), callK, kt({ vel: 0.95 }));
    T.mel(shaku, secStart(bars, 'B'), callS, shk({ vel: 0.85 }));
    T.mel(shaku, secStart(bars, 'C'), '8:16 9:8 8:8 7:16 5:8 3:8', shk({ vel: 0.8 }));
    T.mel(koto, secStart(bars, 'C') + 16, '5:2 6:2 7:2 8:2 9:2 8:2 7:2 6:2 4:2 5:2 6:2 7:2 9:4 7:4 6:2 7:2 9:2 10:2 9:2 7:2 6:2 4:2 3:4 5:4 8:8', kt({ vel: 0.85 }));
    T.mel(koto, secStart(bars, 'A2'), kA, kt({ vel: 1 }));
    T.mel(shaku, secStart(bars, 'A2'), kA, shk({ vel: 0.55, oct: -12 }));
    T.mel(koto, secStart(bars, 'out'), '6:2 7:2 9:4 7:2 6:2 4:4 4:4 5:4 9:8 8:8 5:8 -:16', kt({ vel: 0.85 }));
  } else {
    T.mel(shaku, secStart(bars, 'intro'), '5:16 6:12 5:4 5:16 4:8 6:8', shk({ vel: 0.9 }));
    T.mel(koto, secStart(bars, 'A'), kB, kt({ vel: 1 }));
    T.mel(shaku, secStart(bars, 'B'), sB, shk({ vel: 0.95 }));
    T.mel(koto, secStart(bars, 'A2'), kB, kt({ vel: 1 }));
    T.mel(shaku, secStart(bars, 'A2'), kB, shk({ vel: 0.5, oct: -12 }));
    T.mel(koto, secStart(bars, 'C'), callK, kt({ vel: 1 }));
    T.mel(shaku, secStart(bars, 'C'), callS, shk({ vel: 0.9 }));
    T.mel(koto, secStart(bars, 'D'), kB, kt({ vel: 1 }));
    T.mel(shaku, secStart(bars, 'D'), kB, shk({ vel: 0.55 }));
  }
}
def('f1', { bpm: 156, bars: 48, seed: 201, key: 'D ин-лад (D Eb G A Bb)', desc: 'кото, сякухати, тайко, симэ, хёсиги, бас, струнный пэд',
  rev: { size: 0.78, damp: 0.4 }, dly: { beats: 0.75, fb: 0.28 } }, (T) => biome1(T, false));
def('f1b', { bpm: 166, bars: 48, seed: 202, key: 'D ин-лад (D Eb G A Bb)', desc: 'кото, сякухати, тайко + бочка, малый, стабы, бас 16-ми',
  rev: { size: 0.75, damp: 0.4 }, dly: { beats: 0.75, fb: 0.25 } }, (T) => biome1(T, true));

// ---------------------------------------------------------------------
// F2 / F2B — «Лунный лес и руины прилива». Ми минор (V — мажорный B).
// Арфа (KS), челеста и колокола (FM), окарина, пульсирующий бас, томы, шейкер, капли.
// ---------------------------------------------------------------------
function biome2(T, boss) {
  const root = 64, scale = SCALES.minor;
  const harp = V(pluck, { decay: 3.2, damp: 0.45, bright: 0.42, pick: 0.25, body: 0.1, release: 0.3 }, { gain: 0.55, pan: -0.25, rev: 0.45, dly: 0.1, name: 'harp' });
  const cel = V(bell, { ratio: 4, index: 1.0, decay: 1.6, idecay: 0.25, detune: 0.6 }, { gain: 0.5, pan: 0.2, rev: 0.45, dly: 0.22, name: 'celesta' });
  const bells = V(bell, { ratio: 1.4, index: 2.2, decay: 4, idecay: 1.0, detune: 0.4 }, { gain: 0.2, pan: 0.35, rev: 0.6, name: 'bells' });
  const oca = V(flute, { breath: 0.09, h2: 0.06, h3: 0.03, vib: 0.14, vibRate: 5.4, a: 0.04, r: 0.14 }, { gain: 0.42, pan: -0.05, rev: 0.45, dly: 0.2, name: 'ocarina' });
  const bass = V(synth, { wave: 'saw', sub: 0.8, cutoff: 260, keytrack: 0, fenv: 700, fdecay: 0.07, q: 1.1, a: 0.004, d: 0.12, s: 0.5, r: 0.05 }, { gain: boss ? 0.36 : 0.32, name: 'bass' });
  const pad = V(synth, { voices: 4, detune: 12, stereo: true, cutoff: 800, keytrack: 0, q: 0.9, a: 0.8, d: 1, s: 0.9, r: 1.0 }, { gain: 0.08, rev: 0.6, name: 'pad' });
  const cho = V(choir, { vowel: 'o', a: 0.6, r: 0.8 }, { gain: 0.3, rev: 0.6, name: 'choir' });
  const kk = V(kick, { f0: 120, f1: 45, tau: 0.13, click: 0.15 }, { gain: 0.5, name: 'kick' });
  const tLo = V(tom, { f: 82, tau: 0.22, sweep: 0.6 }, { gain: 0.42, pan: -0.25, rev: 0.25, name: 'toms' });
  const tMid = V(tom, { f: 123, tau: 0.17 }, { gain: 0.36, pan: 0.1, rev: 0.25, name: 'toms' });
  const tHi = V(tom, { f: 165, tau: 0.14 }, { gain: 0.3, pan: 0.3, rev: 0.25, name: 'toms' });
  const sh = V(shaker, { f: 5200, tau: 0.035 }, { gain: 0.32, pan: 0.3, rev: 0.15, name: 'shaker' });
  const sn = V(snare, { tone: 175, ttau: 0.03, ntau: 0.11, snappy: 1.0, hp: 1200, lp: 7000 }, { gain: 0.36, rev: 0.25, name: 'snare' });
  const rim = V(wood, { f: 1500, tau: 0.03 }, { gain: 0.22, pan: -0.3, rev: 0.3, name: 'rim' });
  const dr = V(drip, {}, { gain: 0.14, rev: 0.7, dly: 0.3, name: 'drip' });
  const cr = V(crash, { tau: 0.6, hp: 4000 }, { gain: 0.2, rev: 0.3, name: 'crash' });
  const bm = V(boom, { tau: 0.45 }, { gain: 0.45, rev: 0.3, name: 'boom' });

  const P = {
    intro: ['Em', 'C', 'D', 'B'], A: ['Em', 'C', 'D', 'Bm', 'Em', 'C', 'Am', 'B'],
    B: ['C', 'D', 'Em', 'Em', 'Am', 'Bm', 'C', 'B'], out: ['Em', 'C', 'Am', 'B'],
    bA: ['Em', 'Em', 'C', 'D', 'Em', 'Em', 'C', 'B'], bB: ['Am', 'Am', 'Em', 'Em', 'C', 'D', 'B', 'B'], brk: ['Em', 'C', 'Em', 'B'],
  };
  const form = boss
    ? [['intro', 'brk'], ['A', 'bA'], ['B', 'bB'], ['brk', 'brk'], ['A2', 'bA'], ['B2', 'bB'], ['out', 'out']]
    : [['intro', 'intro'], ['A', 'A'], ['B', 'B'], ['A2', 'A'], ['B2', 'B'], ['out', 'out']];
  const bars = layout(form, P);
  const hA = [0, 2, 4, 2, 1, 3, 5, 3, 2, 4, 6, 4, 3, 5, 4, 2], hB = [0, 1, 2, 3, 4, 5, 6, 5, 4, 3, 2, 3, 4, 3, 2, 1];
  const G = {
    intro: { sh: 'x.o.x.o.x.o.x.o.', tLo: 'x.......x.......', rim: '..o...o...o...o.' },
    main: { kk: 'x.....x.x.......', sn: '....x.......x...', tLo: '...o......o..o..', tMid: '.......o.......o', sh: 'xgogxgogxgogxgog' },
    drive: { kk: 'x.....x.x.......', sn: '....x.......x...', tLo: '...o......o..o..', tMid: '.......o.......o', sh: 'xgogxgogxgogxgog', rim: '..o...o...o...o.' },
    bmain: { kk: 'x..x..x.x..x....', sn: '....X..g.g..X.gg', tLo: 'x..o..o...o..o..', tMid: '..o....o..o....o', sh: 'xoxoxoxoxoxoxoxo', rim: '..x...x...x...x.' },
    bbrk: { tLo: 'X..X..X...X.X...', tMid: '..o..o..o..o..oo', sh: 'xoxoxoxoxoxoxoxo' },
    out: { kk: 'x.......x.......', sn: '....x.......x...', tLo: '...o......o.....', sh: 'xgogxgogxgogxgog' },
  };
  const VOX = { kk, sn, tLo, tMid, sh, rim };
  const drips = [88, 91, 93, 95, 100]; // E6 G6 A6 B6 E7 — пентатоника
  for (const b of bars) {
    const { ch, bar, i, n, sec } = b, b0 = bar * 4;
    const r = nearPc(ch.root, 40), hard = boss && (sec === 'intro' || sec === 'brk');
    T.chordHit(pad, b0, 4, ch, 60, 0.8);
    if (!hard) T.arp(harp, b0, ch, (bar % 2 ? hB : hA), 52, 79, { step: 0.25, gate: 3, vel: 0.55, accent: 4 });
    else T.arp(harp, b0, ch, [0, 1, 2, 3, 4, 5, 6, 7], 52, 84, { step: 0.125, gate: 6, vel: 0.6 });
    // бас
    if (boss && !hard) {
      for (let k = 0; k < 16; k++) T.n(bass, b0 + k * 0.25, 0.2, k % 8 === 6 ? r + 12 : r, k % 4 === 0 ? 1 : 0.6);
    } else if (!hard && (sec !== 'intro' || i >= 2)) {
      [r, r, r + 12, r, r, r, r + 12, r].forEach((m, k) => T.n(bass, b0 + k * 0.5, 0.4, m, k % 2 ? 0.6 : 0.9));
    }
    // колокола на сильную долю: корень+квинта, в интро и вторых проведениях
    if (sec === 'intro' || sec === 'B2' || sec === 'out' || hard || (sec === 'A2' && i % 2 === 0)) {
      T.n(bells, b0, 6, nearPc(ch.root, 64), 0.8);
      T.n(bells, b0 + 0.02, 6, nearPc(ch.pcs[2], 71), 0.5);
    }
    if (sec === 'B2' || (boss && sec === 'B')) T.chordHit(cho, b0, 4, ch, 64, 0.8);
    // капли воды
    if ((sec === 'intro' || sec === 'B' || sec === 'out') && R() < 0.8) {
      T.n(dr, b0 + Math.floor(R() * 8) * 0.5, 0.1, drips[Math.floor(R() * drips.length)], 0.6 + R() * 0.4, { pan: R() * 1.4 - 0.7 });
    }
    // удары
    const g = boss ? (hard ? G.bbrk : sec === 'out' ? G.out : G.bmain) : ({ intro: G.intro, A: G.main, B: G.main, A2: G.drive, B2: G.drive, out: G.out }[sec]);
    const last = i === n - 1, fill = last ? 8 : i % 4 === 3 ? 4 : 0;
    for (const k of Object.keys(g)) T.pat(VOX[k], bar, fill && k !== 'sh' && k !== 'rim' ? cut(g[k], fill) : g[k]);
    if (fill) {
      const seq = fill === 8 ? [tHi, tHi, tMid, tHi, tMid, tMid, tLo, tLo] : [tHi, tMid, tMid, tLo];
      seq.forEach((v, k) => T.hit(v, b0 + 4 - fill * 0.25 + k * 0.25, 0.55 + 0.45 * k / seq.length));
      if (last) T.hit(sn, b0 + 3.75, 0.9);
    }
    if (i === 0 && sec !== 'intro') T.hit(cr, b0, 0.8);
    if (hard) [0, 3, 6, 10, 12].forEach((k) => { T.hit(bm, b0 + k * 0.25, k ? 0.7 : 1); T.n(bass, b0 + k * 0.25, 0.4, r, 1); });
  }
  const mA = '7:3 6:1 7:2 9:2 11:6 9:2 12:4 11:2 9:2 7:8 8:3 7:1 8:2 10:2 11:4 10:4 11:6 8:2 6:8 ' +
    '7:2 9:2 11:6 12:2 11:4 9:6 7:2 5:4 4:4 5:4 7:4 10:4 9:2 7:2 6#:4 8:4 11:8';
  const mB = '4:6 5:2 7:8 8:6 7:2 6:8 7:12 6:2 7:2 4:16 5:6 7:2 10:8 8:6 10:2 11:8 12:4 11:4 9:4 7:4 8:8 6#:8';
  const bA = '7:2 9:2 11:2 9:2 7:2 9:2 11:2 14:2 13:2 11:2 9:2 7:2 6:4 4:4 5:2 7:2 9:2 12:2 11:4 9:4 8:2 10:2 13:2 10:2 8:4 6:4 ' +
    '7:2 11:2 14:2 11:2 7:2 11:2 14:4 13:4 11:2 9:2 11:4 7:4 9:2 7:2 5:2 7:2 9:4 12:4 11:4 8:4 6#:4 4:4';
  const bB = '10:8 12:4 10:4 9:4 7:4 5:8 7:8 9:4 11:4 11:16 12:8 11:4 9:4 10:8 8:4 6:4 6#:8 8:4 11:4 10:4 8:4 6#:8';
  const M = { root, scale };
  const ocaO = (o) => Object.assign({}, M, { glide: true, legato: 0.97 }, o);
  const celO = (o) => Object.assign({}, M, { legato: 1.5 }, o);
  if (!boss) {
    T.mel(cel, secStart(bars, 'intro') + 8, '8:8 6:8 6#:8 8:8', celO({ vel: 0.7 }));
    T.mel(cel, secStart(bars, 'A'), mA, celO({ vel: 0.9 }));
    T.mel(oca, secStart(bars, 'B'), mB, ocaO({ vel: 0.9 }));
    T.mel(cel, secStart(bars, 'A2'), mA, celO({ vel: 0.95 }));
    T.mel(oca, secStart(bars, 'A2'), mA, ocaO({ vel: 0.5, oct: -12 }));
    T.mel(oca, secStart(bars, 'B2'), mB, ocaO({ vel: 0.95 }));
    T.mel(cel, secStart(bars, 'B2'), mB, celO({ vel: 0.45, oct: 12 }));
    T.mel(cel, secStart(bars, 'out'), '7:8 11:8 9:8 7:8 5:8 7:8 6#:16', celO({ vel: 0.7 }));
  } else {
    T.mel(oca, secStart(bars, 'intro'), '7:16 9:12 8:4 7:16 6#:16', ocaO({ vel: 0.85 }));
    T.mel(cel, secStart(bars, 'A'), bA, celO({ vel: 0.95 }));
    T.mel(oca, secStart(bars, 'B'), bB, ocaO({ vel: 0.95 }));
    T.mel(cel, secStart(bars, 'B'), bB, celO({ vel: 0.4 }));
    T.mel(cel, secStart(bars, 'A2'), bA, celO({ vel: 1 }));
    T.mel(oca, secStart(bars, 'A2'), bA, ocaO({ vel: 0.45, oct: -12 }));
    T.mel(oca, secStart(bars, 'B2'), bB, ocaO({ vel: 1 }));
    T.mel(cel, secStart(bars, 'B2'), bB, celO({ vel: 0.5, oct: 12 }));
    T.mel(cel, secStart(bars, 'out'), '7:2 9:2 11:2 14:2 11:2 9:2 7:4 5:2 7:2 9:2 12:2 9:2 7:2 5:4 7:16 6#:8 8:8', celO({ vel: 0.8 }));
  }
}
def('f2', { bpm: 140, bars: 40, seed: 301, key: 'E minor', desc: 'арфа (KS), челеста, колокола (FM), окарина, хор, пульс-бас, томы, шейкер, капли',
  rev: { size: 0.88, damp: 0.3 }, dly: { beats: 0.75, fb: 0.38 } }, (T) => biome2(T, false));
def('f2b', { bpm: 148, bars: 44, seed: 302, key: 'E minor', desc: 'арфа, челеста, колокола, окарина, хор, бас 16-ми, томы-ролл, бум-стабы',
  rev: { size: 0.86, damp: 0.3 }, dly: { beats: 0.75, fb: 0.33 } }, (T) => biome2(T, true));

// ---------------------------------------------------------------------
// F3 / F3B — «Грозовой архипелаг». До минор (гармонический G).
// Бас-остинато 16-ми, пауэр-аккорды из расстроенных пил, лид, арпеджио, брейкбит, гром.
// ---------------------------------------------------------------------
function biome3(T, boss) {
  const root = 60, scale = SCALES.minor;
  const bass = V(synth, { wave: 'saw', wave2: 'sqr', mix2: 0.4, sub: 0.6, cutoff: 480, keytrack: 0, fenv: 2200, fdecay: 0.06, q: 1.4, a: 0.002, d: 0.1, s: 0.55, r: 0.04, drive: 1.6 },
    { gain: boss ? 0.32 : 0.27, name: 'bass' });
  const power = V(synth, { wave: 'saw', voices: 3, detune: 14, stereo: true, cutoff: 2600, keytrack: 0, q: 0.8, a: 0.004, d: 0.3, s: 0.75, r: 0.12, drivePre: 2.5 }, { gain: 0.13, rev: 0.2, name: 'power' });
  const leadP = { wave: 'saw', wave2: 'sqr', mix2: 0.5, voices: 2, detune: 10, cutoff: 3200, keytrack: 0.3, q: 1.0, a: 0.01, d: 0.3, s: 0.8, r: 0.12, vib: 0.18, vibRate: 6, vibDelay: 0.18, glideTime: 0.04 };
  const lead = V(synth, leadP, { gain: 0.24, pan: 0.05, rev: 0.25, dly: 0.2, name: 'lead' });
  const lead2 = V(synth, leadP, { gain: 0.13, pan: -0.35, rev: 0.3, dly: 0.1, name: 'lead2' });
  const arpV = V(synth, { wave: 'sqr', cutoff: 1100, keytrack: 0.2, fenv: 3500, fdecay: 0.07, a: 0.002, d: 0.12, s: 0.2, r: 0.08 }, { gain: 0.17, pan: 0.3, dly: 0.3, rev: 0.25, name: 'arp' });
  const pad = V(synth, { voices: 5, detune: 18, stereo: true, cutoff: 1600, keytrack: 0, a: 0.5, s: 0.9, r: 0.7 }, { gain: 0.06, rev: 0.5, name: 'pad' });
  const kk = V(kick, { f0: 170, f1: 50, tau: 0.11, click: 0.35, drive: 1.6 }, { gain: 0.62, name: 'kick' });
  const sn = V(snare, { tone: 195, ttau: 0.04, ntau: 0.08, snappy: 1.0 }, { gain: 0.48, rev: 0.18, name: 'snare' });
  const hh = V(hat, { tau: 0.018 }, { gain: 0.28, pan: 0.25, name: 'hats' });
  const oh = V(hat, { tau: 0.11 }, { gain: 0.14, pan: 0.25, rev: 0.1, name: 'hats' });
  const cr = V(crash, { tau: 0.6 }, { gain: 0.24, rev: 0.25, name: 'crash' });
  const th = V(thunder, { dur: 4.5 }, { gain: 1.0, rev: 0.4, name: 'thunder' });
  const tHi = V(tom, { f: 190, tau: 0.13 }, { gain: 0.32, pan: 0.3, rev: 0.2, name: 'toms' });
  const tMid = V(tom, { f: 140, tau: 0.15 }, { gain: 0.34, pan: 0, rev: 0.2, name: 'toms' });
  const tLo = V(tom, { f: 98, tau: 0.18 }, { gain: 0.36, pan: -0.3, rev: 0.2, name: 'toms' });
  const rs = V(riser, {}, { gain: 0.2, rev: 0.3, name: 'riser' });

  const P = {
    intro: ['Cm', 'Cm', 'Ab', 'G'], A: ['Cm', 'Cm', 'Ab', 'Bb', 'Cm', 'Cm', 'Ab', 'G'],
    B: ['Fm', 'Ab', 'Bb', 'Cm', 'Fm', 'Ab', 'G', 'G'], brk: ['Cm', 'Ab', 'Bb', 'G', 'Cm', 'Ab', 'Bb', 'G'], out: ['Ab', 'Bb', 'G', 'G'],
    bA: ['Cm', 'Ab', 'Fm', 'G', 'Cm', 'Ab', 'Bb', 'G'], bB: ['Fm', 'Fm', 'Ab', 'Ab', 'Bb', 'Bb', 'G', 'G'], bbrk: ['Cm', 'Ab', 'Bb', 'G'],
  };
  const form = boss
    ? [['intro', 'bbrk'], ['A', 'bA'], ['B', 'bB'], ['brk', 'bbrk'], ['A2', 'bA'], ['C', 'A'], ['D', 'bA']]
    : [['intro', 'intro'], ['A', 'A'], ['A2', 'A'], ['B', 'B'], ['brk', 'brk'], ['A3', 'A'], ['out', 'out']];
  const bars = layout(form, P);
  const ostF = [0, 0, 12, 0, 0, 7, 0, 12, 0, 0, 12, 0, 7, 0, 12, 7], ostB = [0, 12, 0, 0, 12, 0, 7, 0, 0, 12, 0, 0, 12, 0, 7, 12];
  const pw = (beat, ch, durB, vel) => { const r = nearPc(ch.root, 50); for (const m of [r, r + 7, r + 12]) T.n(power, beat, durB, m, vel); };
  const G = {
    amen1: { kk: 'x.x.......xx....', sn: '....X..o.o..X..o', hh: 'xoxoxoxoxoxoxoxo' },
    amen2: { kk: 'x.x.....x.x.....', sn: '....X..o....X.o.', hh: 'xoxoxoxoxoxo.oxo', oh: '............x...' },
    half: { kk: 'x.........x.....', sn: '........X.......', hh: 'x.x.x.x.x.x.x.x.' },
    build: { kk: 'x...x...x...x...', sn: 'o.o.o.o.o.o.o.o.', hh: 'xoxoxoxoxoxoxoxo' },
    boss: { kk: 'x.x...x.x.x...x.', sn: '....X..g.g..X.gg', hh: 'xoxoxoxoxoxoxoxo', oh: '..x.......x.....' },
    bhalf: { kk: 'x.........x.....', sn: '........X.......', hh: 'xoxoxoxoxoxoxoxo' },
    hits: { kk: 'x..x..x...x.x...', hh: 'xoxoxoxoxoxoxoxo' },
  };
  const VOX = { kk, sn, hh, oh };
  for (const b of bars) {
    const { ch, bar, i, n, sec } = b, b0 = bar * 4;
    const r = nearPc(ch.root, 36), hard = sec === 'intro' || (boss && sec === 'brk');
    T.chordHit(pad, b0, 4, ch, 63, 0.8);
    // бас
    if (!boss && sec === 'brk' && i < 4) { T.n(bass, b0, 3.5, r, 0.9); T.n(bass, b0 + 3.5, 0.4, r + 12, 0.6); } else if (hard) {
      [0, 3, 6, 10, 12].forEach((k) => T.n(bass, b0 + k * 0.25, 0.5, r, 1));
    } else {
      (boss ? ostB : ostF).forEach((o, k) => T.n(bass, b0 + k * 0.25, 0.2, r + o, k % 4 === 0 ? 1 : 0.65));
    }
    // пауэр-аккорды
    if (hard) [0, 3, 6, 10, 12].forEach((k, j) => pw(b0 + k * 0.25, ch, j === 4 ? 1 : 0.5, j ? 0.8 : 1));
    else if (sec === 'B' || sec === 'C') pw(b0, ch, 3.8, 0.75);
    else if (sec === 'A2' || sec === 'A3' || sec === 'D' || sec === 'out') ['X..X..X...X.X...'].forEach((s) => {
      for (let k = 0; k < 16; k++) if (s[k] !== '.') pw(b0 + k * 0.25, ch, k === 12 ? 1 : 0.5, s[k] === 'X' ? 1 : 0.8);
    });
    // арпеджио
    if (sec === 'brk' || sec === 'B' || sec === 'A3' || sec === 'C') {
      T.arp(arpV, b0, ch, [0, 1, 2, 3, 4, 3, 2, 1, 0, 1, 2, 3, 4, 5, 4, 3], 60, 86, { step: 0.25, gate: 0.8, vel: 0.7, accent: 4 });
    }
    // удары
    let g;
    if (boss) g = hard ? G.hits : sec === 'B' ? G.bhalf : G.boss;
    else if (sec === 'brk') g = i < 4 ? G.half : G.build;
    else if (sec === 'intro') g = i < 2 ? G.half : G.amen1;
    else g = bar % 2 ? G.amen2 : G.amen1;
    const last = i === n - 1, fill = last ? 8 : i % 4 === 3 ? 4 : 0;
    for (const k of Object.keys(g)) T.pat(VOX[k], bar, fill && (k === 'sn' || k === 'kk') ? cut(g[k], fill) : g[k],
      { vel: g === G.build && k === 'sn' ? 0.5 + 0.12 * (i - 4) : 1 });
    if (fill) {
      const seq = fill === 8 ? [sn, sn, tHi, tHi, tMid, tMid, tLo, sn] : [sn, tHi, tMid, tLo];
      seq.forEach((v, k) => T.hit(v, b0 + 4 - fill * 0.25 + k * 0.25, 0.6 + 0.4 * k / seq.length));
      if (last) T.hit(kk, b0 + 3.75, 0.8);
    }
    if (i === 0) T.hit(cr, b0, 1);
    if ((i === 0 && ['intro', 'B', 'brk', 'A3', 'D'].includes(sec)) || (sec === 'brk' && i === 4 && !boss)) T.hit(th, b0, 1, { pan: R() - 0.5 });
    if (last && (sec === 'brk' || sec === 'intro')) T.hit(rs, b0, 1, { p: { dur: 4 * T.spb } });
  }
  const m1 = '7:4 9:2 10:2 11:4 10:2 9:2 11:6 10:2 9:4 7:4 12:4 11:2 12:2 14:4 12:4 13:6 12:2 11:4 8:4 ' +
    '7:2 7:2 9:2 11:2 14:4 11:4 13:4 12:2 11:2 9:8 12:6 11:2 9:4 7:4 6#:4 8:4 11:8';
  const m2 = '10:8 12:4 14:4 14:8 12:4 9:4 13:8 12:4 10:4 11:10 9:2 11:4 10:4 12:4 14:8 14:4 12:4 9:8 11:4 8:4 6#:8 8:4 11:4 13#:8';
  const b1 = '7:2 11:2 14:4 11:2 9:2 7:4 12:4 9:2 12:2 14:4 12:4 10:2 12:2 14:4 12:2 10:2 7:4 11:4 13#:4 15:8 ' +
    '14:2 13#:2 14:2 11:2 9:2 11:2 7:4 12:2 11:2 12:2 9:2 5:2 9:2 12:4 13:4 12:2 10:2 8:4 10:4 11:4 8:4 6#:4 4:4';
  const b2 = '10:12 9:2 10:2 12:16 12:12 11:2 12:2 14:16 13:12 12:2 13:2 15:16 13#:8 15:8 11:16';
  const L = (o) => Object.assign({ root, scale, glide: true, legato: 0.95 }, o);
  const H = (sec, str, vel) => harmony(T, bars, lead2, secStart(bars, sec), str, { root, scale, vel });
  if (!boss) {
    T.mel(lead, secStart(bars, 'A'), m1, L({ vel: 0.9 }));
    T.mel(lead, secStart(bars, 'A2'), m1, L({ vel: 0.95 }));
    H('A2', m1, 0.8);
    T.mel(lead, secStart(bars, 'B'), m2, L({ vel: 0.95 }));
    T.mel(lead, secStart(bars, 'brk') + 16, '14:16 13:16 12:16 11:16', L({ vel: 0.8 }));
    T.mel(lead, secStart(bars, 'A3'), m1, L({ vel: 1 }));
    T.mel(lead2, secStart(bars, 'A3'), m1, L({ vel: 0.8, oct: -12 }));
    T.mel(lead, secStart(bars, 'out'), '12:8 14:8 13:8 10:8 11:16 8:8 6#:8', L({ vel: 0.9 }));
  } else {
    T.mel(lead, secStart(bars, 'intro'), '14:16 12:16 13:16 13#:16', L({ vel: 0.8 }));
    T.mel(lead, secStart(bars, 'A'), b1, L({ vel: 0.95 }));
    T.mel(lead, secStart(bars, 'B'), b2, L({ vel: 0.95 }));
    T.mel(lead2, secStart(bars, 'B'), b2, L({ vel: 0.75, oct: -12 }));
    T.mel(lead, secStart(bars, 'A2'), b1, L({ vel: 1 }));
    T.mel(lead2, secStart(bars, 'A2'), b1, L({ vel: 0.7, oct: -12 }));
    T.mel(lead, secStart(bars, 'C'), m1, L({ vel: 1 }));
    H('C', m1, 0.8);
    T.mel(lead, secStart(bars, 'D'), b1, L({ vel: 1 }));
    H('D', b1, 0.85);
  }
}
def('f3', { bpm: 170, bars: 48, seed: 401, key: 'C minor', desc: 'бас-остинато (пила+квадрат), пауэр-аккорды, лид, арпеджио, брейкбит, гром',
  rev: { size: 0.8, damp: 0.4 }, dly: { beats: 0.75, fb: 0.3 } }, (T) => biome3(T, false));
def('f3b', { bpm: 178, bars: 48, seed: 402, key: 'C minor', desc: 'бас 16-ми с октавами, пауэр-стабы, двойной лид, плотный брейкбит, гром',
  rev: { size: 0.78, damp: 0.4 }, dly: { beats: 0.75, fb: 0.28 } }, (T) => biome3(T, true));

// ---------------------------------------------------------------------
// F4 / F4B — «Пепельная цитадель». Ми фригийский доминантовый (E F G# A B C D).
// Дисторшн-бас и «гитара» в рифе, медь, хор, наковальни, военные барабаны.
// ---------------------------------------------------------------------
function biome4(T, boss) {
  const root = 64, scale = SCALES.phrygDom;
  const bass = V(synth, { wave: 'saw', voices: 2, detune: 8, sub: 0.6, drivePre: 4, cutoff: 700, keytrack: 0, fenv: 1500, fdecay: 0.08, q: 1.2, a: 0.002, d: 0.12, s: 0.7, r: 0.05 },
    { gain: boss ? 0.27 : 0.24, name: 'bass' });
  const gtr = V(synth, { wave: 'saw', voices: 3, detune: 12, stereo: true, drivePre: 5, cutoff: 2200, keytrack: 0, q: 0.9, a: 0.003, d: 0.15, s: 0.7, r: 0.08 }, { gain: 0.11, rev: 0.15, name: 'guitar' });
  const brass = V(synth, { wave: 'saw', voices: 4, detune: 10, stereo: true, cutoff: 500, fenv: 2500, fatk: 0.04, fdecay: 0.25, keytrack: 0, a: 0.02, d: 0.3, s: 0.7, r: 0.15, vib: 0.08 },
    { gain: 0.21, rev: 0.35, name: 'brass' });
  const lead = V(synth, { wave: 'saw', wave2: 'saw', oct2: 1.006, mix2: 0.7, cutoff: 2800, keytrack: 0.3, q: 1.1, drive: 2.2, a: 0.01, d: 0.3, s: 0.85, r: 0.12, vib: 0.22, vibRate: 5.8, vibDelay: 0.2, glideTime: 0.05 },
    { gain: 0.2, rev: 0.3, dly: 0.18, name: 'lead' });
  const lead2 = V(synth, { wave: 'saw', wave2: 'saw', oct2: 1.006, mix2: 0.7, cutoff: 2400, keytrack: 0.3, q: 1.0, drive: 2, a: 0.01, d: 0.3, s: 0.85, r: 0.12, vib: 0.18, vibRate: 5.5 },
    { gain: 0.11, pan: -0.35, rev: 0.3, name: 'lead2' });
  const cho = V(choir, { vowel: 'a', a: 0.5, r: 0.6 }, { gain: 0.48, rev: 0.5, name: 'choir' });
  const anv = V(anvil, { f: 820, decay: 1 }, { gain: 0.28, pan: 0.35, rev: 0.3, name: 'anvil' });
  const anv2 = V(anvil, { f: 1040, decay: 0.8 }, { gain: 0.24, pan: -0.35, rev: 0.3, name: 'anvil' });
  const war = V(taiko, { f: 52, tau: 0.45, slap: 0.25 }, { gain: 0.34, rev: 0.3, name: 'wardrums' });
  const war2 = V(taiko, { f: 78, tau: 0.3, slap: 0.35 }, { gain: 0.29, pan: 0.2, rev: 0.3, name: 'wardrums' });
  const kk = V(kick, { f0: 160, f1: 45, tau: 0.13, click: 0.4, drive: 2 }, { gain: 0.5, name: 'kick' });
  const sn = V(snare, { tone: 170, ttau: 0.05, ntau: 0.1, snappy: 1.1 }, { gain: 0.5, rev: 0.25, name: 'snare' });
  const hh = V(hat, { tau: 0.025, hp: 6000 }, { gain: 0.26, pan: 0.2, name: 'hats' });
  const cr = V(crash, { tau: 0.7 }, { gain: 0.24, rev: 0.25, name: 'crash' });
  const bm = V(boom, { tau: 0.5 }, { gain: 0.5, rev: 0.3, name: 'boom' });
  const rum = V(thunder, { dur: 5, crack: false }, { gain: 0.7, rev: 0.3, name: 'rumble' });
  const rs = V(riser, {}, { gain: 0.2, rev: 0.3, name: 'riser' });

  const P = {
    intro: ['E', 'E', 'F', 'E'], A: ['E', 'E', 'F', 'E', 'Am', 'Dm', 'F', 'E'], B: ['Am', 'Am', 'F', 'F', 'Dm', 'Dm', 'E', 'E'],
    br: ['E', 'F', 'E', 'F'], out: ['Am', 'F', 'E', 'E'],
    bA: ['E', 'F', 'Dm', 'E', 'Am', 'F', 'Dm', 'E'], bB: ['Dm', 'Dm', 'Am', 'Am', 'F', 'F', 'E', 'E'],
  };
  const form = boss
    ? [['intro', 'br'], ['A', 'bA'], ['B', 'bB'], ['brk', 'br'], ['A2', 'bA'], ['C', 'A'], ['out', 'out']]
    : [['intro', 'intro'], ['A', 'A'], ['A2', 'A'], ['B', 'B'], ['brk', 'br'], ['A3', 'A'], ['out', 'out']];
  const bars = layout(form, P);
  // риф: «смещение:длительность_в_16-х»; на E — фригийские ходы, на прочих — корень/квинта/октава
  const riffE = ['0:2 0:1 0:1 12:2 0:2 1:2 0:2 4:2 5:2', '0:2 0:1 0:1 12:2 0:2 7:3 5:3 1:2'];
  const riffX = '0:2 0:1 0:1 12:2 0:2 0:2 7:2 0:2 12:2';
  const riff = (b0, r, str, vel, guitar) => {
    let pos = 0;
    for (const tok of str.split(' ')) {
      const [o, d] = tok.split(':').map(Number);
      const dur = d * 0.25 * (d === 1 ? 0.6 : 0.85);
      T.n(bass, b0 + pos * 0.25, dur, r + o, vel * (pos % 4 === 0 ? 1 : 0.8));
      if (guitar) for (const m of [r + 12 + o, r + 19 + o]) T.n(gtr, b0 + pos * 0.25, dur, m, vel * (d === 1 ? 0.7 : 0.9));
      pos += d;
    }
  };
  const G = {
    intro: { war: 'X..x..x.X.......', war2: '....x.x.....x.xx' },
    main: { kk: 'x.x...x.x.x...x.', sn: '....X.......X...', hh: 'x.x.x.x.x.x.x.x.', war: 'X.......X.....x.', war2: '...x......x.x...' },
    forge: { kk: 'x.x...x.x.x...x.', sn: '....X.......X...', hh: 'xoxoxoxoxoxoxoxo', war: 'X.......X.......' },
    half: { war: 'X.......X.......', war2: '....x.......x...', sn: '........X.......' },
    bA: { kk: 'x.x.x.x.x.x.x.x.', sn: '....X.......X...', hh: 'xoxoxoxoxoxoxoxo', war: 'X.....x.X.....x.', war2: '...x......x.x...' },
    bB: { kk: 'xoxoxoxoxoxoxoxo', sn: '....X..g....X.g.', hh: 'x.x.x.x.x.x.x.x.', war: 'X.......X.......' },
    hits: { war: 'X..X..X...X.X...', war2: 'oooooooooooooooo', kk: 'x..x..x...x.x...' },
  };
  const VOX = { kk, sn, hh, war, war2 };
  for (const b of bars) {
    const { ch, bar, i, n, sec, name } = b, b0 = bar * 4;
    const r = nearPc(ch.root, 40), hard = boss && (sec === 'intro' || sec === 'brk');
    // риф / бас
    if (sec === 'intro' && !boss) { if (i >= 2) T.n(bass, b0, 3.8, r, 0.8); } else if (sec === 'brk' && !boss) {
      T.n(bass, b0, 3.8, r, 0.85);
    } else if (hard) {
      [0, 3, 6, 10, 12].forEach((k, j) => {
        T.n(bass, b0 + k * 0.25, 0.6, r, 1);
        T.chordHit(brass, b0 + k * 0.25, j === 4 ? 1 : 0.5, ch, 64, j ? 0.85 : 1);
        T.hit(bm, b0 + k * 0.25, j ? 0.6 : 1);
      });
    } else {
      riff(b0, r, name === 'E' ? riffE[bar % 2] : riffX, 0.95, sec !== 'A' || i >= 4 || boss);
    }
    // медь и хор
    if ((sec === 'A' || sec === 'A3' || sec === 'C') && i % 2 === 0) T.chordHit(brass, b0, 1.5, ch, 64, 0.85);
    if (sec === 'A' && i % 2 === 1) T.chordHit(brass, b0 + 2.5, 0.5, ch, 64, 0.7);
    if (sec === 'B' || sec === 'brk' || sec === 'intro') T.chordHit(cho, b0, 4, ch, 60, sec === 'B' ? 0.8 : 0.9);
    // наковальни
    if (sec === 'B' || sec === 'C') { T.hit(anv, b0 + 1, 0.8); T.hit(anv2, b0 + 3, 0.7); } else if (sec !== 'brk') T.hit(i % 2 ? anv2 : anv, b0 + 3.5, 0.9);
    if (sec === 'brk' && !boss) T.pat(anv, bar, 'x...........x.x.', { vel: 0.7 });
    // удары
    let g;
    if (boss) g = hard ? G.hits : sec === 'B' ? G.bB : sec === 'out' ? G.main : G.bA;
    else g = { intro: G.intro, A: G.main, A2: G.main, B: G.forge, brk: G.half, A3: G.main, out: G.main }[sec];
    const last = i === n - 1, fill = last ? 8 : i % 4 === 3 ? 4 : 0;
    for (const k of Object.keys(g)) T.pat(VOX[k], bar, fill && k !== 'hh' ? cut(g[k], fill) : g[k]);
    if (fill) {
      for (let k = 16 - fill; k < 16; k++) T.hit(k % 2 ? war2 : (k > 13 ? sn : war), b0 + k * 0.25, 0.55 + 0.45 * (k - 16 + fill) / fill);
    }
    if (i === 0 && sec !== 'intro') { T.hit(cr, b0, 1); T.hit(bm, b0, 0.8); }
    if (i === 0 && (sec === 'brk' || sec === 'intro')) T.hit(rum, b0, 1);
    if (last && (sec === 'brk' || sec === 'intro')) T.hit(rs, b0, 1, { p: { dur: 4 * T.spb } });
  }
  const L1 = '7:4 8:2 7:2 9:4 8:2 7:2 11:6 10:2 9:4 7:4 8:4 10:4 12:4 10:4 9:6 8:2 7:8 ' +
    '3:4 5:4 7:4 10:4 13:6 12:2 10:4 6:4 12:4 10:4 8:4 5:4 8:4 7:2 6:2 7:8';
  const L2 = '10:8 12:4 10:4 9:2 10:2 9:2 7:2 5:8 8:8 10:4 12:4 12:12 10:4 6:4 8:4 10:4 13:4 12:4 10:4 8:4 10:4 9:8 11:4 9:4 8:4 7:12';
  const B1 = '7:2 8:2 9:2 11:2 14:4 11:4 12:4 10:2 8:2 10:4 12:4 13:4 12:2 10:2 8:4 6:4 9:6 8:2 9:4 11:4 ' +
    '10:2 12:2 14:4 12:2 10:2 7:4 12:4 10:4 8:2 10:2 12:4 13:4 10:4 8:4 6:4 8:2 7:2 8:2 9:2 7:8';
  const B2 = '6:8 8:4 10:4 13:16 10:8 12:4 14:4 14:12 12:2 14:2 12:8 10:4 8:4 10:16 9:8 11:4 14:4 13:4 12:4 11:4 9:4';
  const LO = (o) => Object.assign({ root, scale, glide: true, legato: 0.95 }, o);
  const H = (sec, str, vel) => harmony(T, bars, lead2, secStart(bars, sec), str, { root, scale, vel });
  if (!boss) {
    T.mel(lead, secStart(bars, 'A2'), L1, LO({ vel: 0.9 }));
    T.mel(lead, secStart(bars, 'B'), L2, LO({ vel: 0.95 }));
    T.mel(lead, secStart(bars, 'brk'), '7:16 8:16 7:16 8:8 10:8', LO({ vel: 0.8 }));
    T.mel(lead, secStart(bars, 'A3'), L1, LO({ vel: 1 }));
    H('A3', L1, 0.8);
    T.mel(brass, secStart(bars, 'out'), '10:8 12:8 12:8 10:8 9:16 8:4 7:12', LO({ vel: 0.9, glide: false }));
  } else {
    T.mel(lead, secStart(bars, 'intro'), '7:16 8:16 7:16 8:8 10:8', LO({ vel: 0.85 }));
    T.mel(lead, secStart(bars, 'A'), B1, LO({ vel: 0.95 }));
    T.mel(lead, secStart(bars, 'B'), B2, LO({ vel: 0.95 }));
    H('B', B2, 0.75);
    T.mel(lead, secStart(bars, 'A2'), B1, LO({ vel: 1 }));
    H('A2', B1, 0.8);
    T.mel(lead, secStart(bars, 'C'), L1, LO({ vel: 1 }));
    T.mel(lead2, secStart(bars, 'C'), L1, LO({ vel: 0.7, oct: -12 }));
    T.mel(brass, secStart(bars, 'out'), '10:8 12:8 12:8 10:8 9:16 8:4 7:12', LO({ vel: 0.95, glide: false }));
  }
}
def('f4', { bpm: 145, bars: 44, seed: 501, key: 'E phrygian dominant', desc: 'дисторшн-бас, «гитара», медь, лид, хор, наковальни, военные барабаны, рокот',
  rev: { size: 0.8, damp: 0.45 }, dly: { beats: 0.75, fb: 0.28 } }, (T) => biome4(T, false));
def('f4b', { bpm: 152, bars: 44, seed: 502, key: 'E phrygian dominant', desc: 'дисторшн-бас, двойная бочка, медь-стабы, двойной лид, хор, наковальни, бумы',
  rev: { size: 0.78, damp: 0.45 }, dly: { beats: 0.75, fb: 0.25 } }, (T) => biome4(T, true));

// ---------------------------------------------------------------------
// F5 / F5B — «Астральная корона». Ля минор, транс: бочка «в пол» с сайдчейном,
// арпеджио-пиццикато, суперсо-пэд, мерцающий слой, хор, кристальные колокола, суперсо-лид.
// ---------------------------------------------------------------------
function biome5(T, boss) {
  const root = 69, scale = SCALES.minor;
  const arpV = V(synth, { wave: 'saw', voices: 2, detune: 8, cutoff: 900, keytrack: 0.3, fenv: 4500, fdecay: 0.09, q: 1.3, a: 0.002, d: 0.15, s: 0.15, r: 0.1 },
    { gain: 0.19, pan: 0.15, dly: 0.35, rev: 0.3, duck: 0.4, name: 'arp' });
  const pad = V(synth, { voices: 7, detune: 22, stereo: true, cutoff: 3000, keytrack: 0, q: 0.7, a: 0.25, d: 1, s: 0.9, r: 0.6 }, { gain: 0.075, rev: 0.5, duck: 0.6, name: 'pad' });
  const shim = V(synth, { wave: 'tri', voices: 3, detune: 10, stereo: true, cutoff: 6000, keytrack: 0, a: 0.8, s: 1, r: 1.2, vib: 0.05 }, { gain: 0.07, rev: 0.7, dly: 0.3, duck: 0.3, name: 'shimmer' });
  const cho = V(choir, { vowel: 'a', a: 0.7, r: 0.9 }, { gain: 0.42, rev: 0.6, duck: 0.4, name: 'choir' });
  const lead = V(synth, { wave: 'saw', voices: 5, detune: 16, stereo: true, cutoff: 4200, keytrack: 0.2, q: 0.8, a: 0.01, d: 0.4, s: 0.8, r: 0.25, vib: 0.1, vibRate: 5.5, vibDelay: 0.3, glideTime: 0.03 },
    { gain: 0.24, rev: 0.4, dly: 0.25, name: 'lead' });
  const lead2 = V(synth, { wave: 'saw', voices: 3, detune: 14, stereo: true, cutoff: 3000, keytrack: 0.2, a: 0.01, d: 0.4, s: 0.8, r: 0.25 }, { gain: 0.12, rev: 0.4, dly: 0.2, name: 'lead2' });
  const crys = V(bell, { ratio: 3.5, index: 1.5, decay: 1.8, idecay: 0.3, detune: 0.8 }, { gain: 0.32, pan: -0.15, rev: 0.5, dly: 0.3, name: 'crystal' });
  const bass = V(synth, { wave: 'saw', sub: 0.8, cutoff: 420, keytrack: 0, fenv: 1200, fdecay: 0.05, q: 1.2, a: 0.002, d: 0.08, s: 0.6, r: 0.04 }, { gain: boss ? 0.33 : 0.3, duck: 0.5, name: 'bass' });
  const stabS = V(synth, { voices: 7, detune: 20, stereo: true, cutoff: 1200, fenv: 5000, fdecay: 0.15, keytrack: 0, a: 0.003, d: 0.25, s: 0.4, r: 0.2 }, { gain: 0.12, rev: 0.4, dly: 0.2, name: 'stab' });
  const kk = V(kick, { f0: 150, f1: 46, tau: 0.14, click: 0.3, drive: 1.5 }, { gain: 0.62, name: 'kick' });
  const cl = V(clap, {}, { gain: 0.6, rev: 0.25, name: 'clap' });
  const sn = V(snare, { tone: 200, ntau: 0.06 }, { gain: 0.3, rev: 0.2, name: 'snare' });
  const oh = V(hat, { tau: 0.08 }, { gain: 0.3, pan: 0.15, name: 'hats' });
  const ch_ = V(hat, { tau: 0.015 }, { gain: 0.15, pan: -0.2, name: 'hats' });
  const cr = V(crash, { tau: 0.8 }, { gain: 0.24, rev: 0.3, name: 'crash' });
  const rs = V(riser, {}, { gain: 0.24, rev: 0.4, name: 'riser' });
  const bm = V(boom, { tau: 0.6 }, { gain: 0.45, rev: 0.4, name: 'boom' });

  const P = {
    intro: ['Am', 'F', 'C', 'G'], A: ['Am', 'F', 'C', 'G', 'Am', 'F', 'C', 'G'], B: ['F', 'G', 'Em', 'Am', 'F', 'G', 'E', 'E'],
    bA: ['Am', 'F', 'C', 'G', 'Dm', 'F', 'E', 'E'], bbrk: ['F', 'G', 'E', 'E'], bint: ['Am', 'F', 'G', 'E'],
  };
  const form = boss
    ? [['intro', 'bint'], ['A', 'bA'], ['brk', 'bbrk'], ['B', 'B'], ['C', 'bA'], ['D', 'B']]
    : [['intro', 'intro'], ['A', 'A'], ['brk', 'B'], ['B', 'B'], ['A2', 'A'], ['out', 'intro']];
  const bars = layout(form, P);
  // бочка «в пол» везде, кроме брейкдауна (в последнем такте брейка — нарастание дробью)
  const kickBeats = [];
  for (const b of bars) if (b.sec !== 'brk' && !(boss && b.sec === 'intro')) for (let k = 0; k < 4; k++) kickBeats.push(b.bar * 4 + k);
  T.setDuck(kickBeats, 0.55);
  const arpA = [0, 2, 4, 2, 1, 3, 5, 3, 0, 2, 4, 2, 1, 3, 5, 6], arpB = [0, 1, 2, 4, 2, 1, 3, 5, 3, 2, 4, 6, 4, 3, 5, 4];
  for (const b of bars) {
    const { ch, bar, i, n, sec } = b, b0 = bar * 4;
    const r = nearPc(ch.root, 38), brk = sec === 'brk', last = i === n - 1;
    const hard = boss && sec === 'intro';
    // пэды
    T.chordHit(pad, b0, 4, ch, 64, 0.8);
    if (sec !== 'intro' || boss) T.chordHit(shim, b0, 4, ch, 81, 0.6);
    if (brk || sec === 'B' || sec === 'D' || sec === 'out') T.chordHit(cho, b0, 4, ch, 62, 0.8);
    // арпеджио: в интро фильтр открывается, в конце — закрывается
    let cut0 = 900;
    if (sec === 'intro' && !boss) cut0 = 350 + 180 * i;
    if (sec === 'out') cut0 = 900 - 130 * i;
    if (!hard) T.arp(arpV, b0, ch, bar % 2 ? arpB : arpA, 64, 86, { step: 0.25, gate: 0.9, vel: 0.75, accent: 4, ex: { p: { cutoff: cut0 } } });
    // бас: катящиеся 16-е между ударами бочки
    if (!brk && !hard) {
      for (let k = 0; k < 16; k++) if (k % 4) T.n(bass, b0 + k * 0.25, 0.2, k % 4 === 3 && boss ? r + 12 : r, k % 4 === 2 ? 0.9 : 0.7);
    } else if (brk) T.n(bass, b0, 3.8, r, 0.6, { duck: 0 });
    // удары
    if (!brk && !hard) {
      T.pat(kk, bar, 'x...x...x...x...');
      if (sec !== 'intro' || i >= 2) T.pat(oh, bar, '..x...x...x...x.');
      if (sec !== 'intro') T.pat(cl, bar, '....x.......x...');
      if (sec === 'B' || sec === 'D' || boss) T.pat(ch_, bar, 'xoxoxoxoxoxoxoxo');
      if (boss) T.pat(sn, bar, i % 4 === 3 ? '.......g..g.xgxx' : '.......g......g.');
    }
    if (brk && i >= n - 2) T.pat(sn, bar, i === n - 1 ? 'xxxxxxxxxxxxxxxx' : 'x.x.x.x.x.x.x.x.', { vel: i === n - 1 ? 0.75 : 0.55 });
    if (brk && last) T.hit(rs, b0 - 4, 1, { p: { dur: 8 * T.spb } });
    if (sec === 'intro' && last && !boss) T.hit(rs, b0, 0.8, { p: { dur: 4 * T.spb } });
    if (i === 0 && (sec === 'B' || sec === 'A' || sec === 'D' || sec === 'C' || sec === 'A2')) { T.hit(cr, b0, 1); T.hit(bm, b0, sec === 'B' ? 1 : 0.6); }
    if (!brk && !hard && i % 4 === 3) T.pat(oh, bar, '............x.xx', { vel: 0.8 });
    // драматичные стабы (босс): интро — ритмом, дальше — на каждый второй такт
    if (hard) {
      [0, 3, 6, 10, 12].forEach((k, j) => { T.chordHit(stabS, b0 + k * 0.25, 0.5, ch, 69, j ? 0.85 : 1); T.hit(bm, b0 + k * 0.25, j ? 0.5 : 0.9); T.n(bass, b0 + k * 0.25, 0.5, r, 1, { duck: 0 }); });
      T.pat(sn, bar, last ? 'x.x.x.x.xxxxxxxx' : '................', { vel: 0.6 });
    } else if (boss && (sec === 'C' || sec === 'D') && i % 2 === 0) T.chordHit(stabS, b0, 0.5, ch, 69, 0.9);
  }
  const hook = '7:2 -:2 4:2 7:2 -:2 9:2 7:4 5:2 -:2 2:2 5:2 -:2 7:2 5:4 4:2 -:2 2:2 4:2 -:2 6:2 4:4 3:2 -:2 1:2 3:2 -:2 6:2 8:4';
  const drop = '7:3 5:3 2:2 7:3 5:3 9:2 8:3 6:3 3:2 8:3 6:3 10:2 6:3 4:3 1:2 6:3 4:3 8:2 7:6 4:2 7:4 9:4 ' +
    '7:3 5:3 2:2 7:3 5:3 9:2 8:3 6:3 3:2 8:3 6:3 10:2 4:3 6#:3 8:2 6#:3 4:3 1:2 4:8 6#:4 8:4';
  const slow = '7:8 5:4 2:4 8:8 6:4 3:4 6:8 4:4 1:4 7:16 7:8 5:4 9:4 8:8 6:4 10:4 4:8 6#:4 8:4 6#:16';
  const bL = '4:2 7:2 9:2 7:2 4:2 2:2 4:4 5:2 7:2 9:2 7:2 5:2 2:2 0:4 4:2 6:2 9:2 6:2 4:2 2:2 6:4 3:2 6:2 8:2 6:2 3:2 1:2 8:4 ' +
    '3:2 5:2 7:2 10:4 7:2 5:4 5:4 7:2 9:2 7:4 5:4 4:2 6#:2 8:2 11:2 8:2 6#:2 4:4 6#:4 8:4 6#:4 4:4';
  const LO = (o) => Object.assign({ root, scale, glide: true, legato: 0.95 }, o);
  const CO = (o) => Object.assign({ root, scale, legato: 1.3 }, o);
  const H = (sec, str, vel) => harmony(T, bars, lead2, secStart(bars, sec), str, { root, scale, vel });
  if (!boss) {
    T.mel(crys, secStart(bars, 'A'), hook + ' ' + hook, CO({ vel: 0.9 }));
    T.mel(crys, secStart(bars, 'brk'), slow, CO({ vel: 0.85 }));
    T.mel(lead, secStart(bars, 'brk') + 16, '7:16 6:16 4:16 6#:16', LO({ vel: 0.5 }));
    T.mel(lead, secStart(bars, 'B'), drop, LO({ vel: 0.95 }));
    H('B', drop, 0.7);
    T.mel(crys, secStart(bars, 'A2'), hook + ' ' + hook, CO({ vel: 0.85 }));
    T.mel(lead, secStart(bars, 'A2'), '9:16 9:8 7:8 6:16 6:8 8:8 9:16 7:8 5:8 6:16 8:16', LO({ vel: 0.75 }));
    T.mel(crys, secStart(bars, 'out'), hook, CO({ vel: 0.7 }));
  } else {
    T.mel(lead, secStart(bars, 'intro'), '7:16 9:16 8:16 6#:16', LO({ vel: 0.8 }));
    T.mel(lead, secStart(bars, 'A'), bL, LO({ vel: 0.95 }));
    T.mel(crys, secStart(bars, 'A'), hook, CO({ vel: 0.55 }));
    T.mel(crys, secStart(bars, 'brk'), '7:8 5:4 2:4 8:8 6:4 3:4 4:8 6#:4 8:4 6#:16', CO({ vel: 0.85 }));
    T.mel(lead, secStart(bars, 'B'), drop, LO({ vel: 1 }));
    H('B', drop, 0.75);
    T.mel(lead, secStart(bars, 'C'), bL, LO({ vel: 1 }));
    H('C', bL, 0.75);
    T.mel(crys, secStart(bars, 'D'), slow, CO({ vel: 0.7 }));
    T.mel(lead, secStart(bars, 'D'), drop, LO({ vel: 1 }));
    T.mel(lead2, secStart(bars, 'D'), drop, LO({ vel: 0.6, oct: -12 }));
  }
}
def('f5', { bpm: 138, bars: 40, seed: 601, key: 'A minor', desc: 'бочка «в пол» + сайдчейн, арпеджио, суперсо-пэд, мерцание, хор, кристальные колокола, суперсо-лид',
  rev: { size: 0.9, damp: 0.25, predelay: 0.02 }, dly: { beats: 0.75, fb: 0.4 } }, (T) => biome5(T, false));
def('f5b', { bpm: 142, bars: 40, seed: 602, key: 'A minor', desc: 'транс-драйв: бас с октавами, стабы, двойной лид, хор, кристаллы, дробь малого',
  rev: { size: 0.88, damp: 0.25, predelay: 0.02 }, dly: { beats: 0.75, fb: 0.36 } }, (T) => biome5(T, true));

// ---------------------------------------------------------------------
// BOSS — общий босс-трек (запасной). Ре гармонический минор, 160 BPM.
// Струнное остинато 16-ми, медь (тема), скрипки, хор, литавры, тайко, стабы.
// ---------------------------------------------------------------------
def('boss', {
  bpm: 160, bars: 44, seed: 701, key: 'D harmonic minor', desc: 'струнное остинато, медь, скрипки, хор, литавры, тайко, бочка/малый, колокол, стабы',
  rev: { size: 0.86, damp: 0.35, predelay: 0.02 }, dly: { beats: 0.75, fb: 0.25 },
}, (T) => {
  const root = 62, scale = SCALES.harm;
  const str = V(synth, { voices: 3, detune: 10, stereo: true, cutoff: 2500, keytrack: 0.3, a: 0.003, d: 0.08, s: 0.3, r: 0.05 }, { gain: 0.2, rev: 0.3, name: 'strings' });
  const brass = V(synth, { wave: 'saw', voices: 4, detune: 10, stereo: true, cutoff: 600, fenv: 3000, fatk: 0.05, fdecay: 0.3, keytrack: 0, a: 0.03, d: 0.3, s: 0.8, r: 0.15, vib: 0.1, vibDelay: 0.3, glideTime: 0.05 },
    { gain: 0.24, rev: 0.35, name: 'brass' });
  const vio = V(synth, { voices: 5, detune: 12, stereo: true, cutoff: 3500, keytrack: 0.2, a: 0.08, d: 0.5, s: 0.9, r: 0.3, vib: 0.15, vibRate: 5.5, vibDelay: 0.25, glideTime: 0.06 },
    { gain: 0.2, rev: 0.45, name: 'violins' });
  const cho = V(choir, { vowel: 'a', a: 0.4, r: 0.6 }, { gain: 0.45, rev: 0.55, name: 'choir' });
  const bass = V(synth, { wave: 'saw', sub: 0.7, cutoff: 400, keytrack: 0, fenv: 1200, fdecay: 0.08, q: 1.1, drive: 1.5, a: 0.003, d: 0.12, s: 0.6, r: 0.05 }, { gain: 0.3, name: 'bass' });
  const timp = V(timpani, { f: 73.4 }, { gain: 0.36, rev: 0.35, name: 'timpani' });
  const timpLo = V(timpani, { f: 55 }, { gain: 0.36, rev: 0.35, name: 'timpani' });
  const war = V(taiko, { f: 55, tau: 0.45 }, { gain: 0.26, rev: 0.3, name: 'taiko' });
  const kk = V(kick, { f0: 150, f1: 46, tau: 0.13, click: 0.3, drive: 1.6 }, { gain: 0.5, name: 'kick' });
  const sn = V(snare, { tone: 190, ntau: 0.09 }, { gain: 0.42, rev: 0.3, name: 'snare' });
  const hh = V(hat, { tau: 0.02 }, { gain: 0.18, pan: 0.25, name: 'hats' });
  const tb = V(bell, { ratio: 2.76, index: 2, decay: 3.5, idecay: 0.6 }, { gain: 0.16, pan: 0.3, rev: 0.6, name: 'bell' });
  const cr = V(crash, { tau: 0.8 }, { gain: 0.24, rev: 0.3, name: 'crash' });
  const bm = V(boom, { tau: 0.6 }, { gain: 0.5, rev: 0.4, name: 'boom' });
  const rs = V(riser, {}, { gain: 0.22, rev: 0.4, name: 'riser' });
  const P = {
    intro: ['Dm', 'Dm', 'Bb', 'A'], A: ['Dm', 'Dm', 'Bb', 'A', 'Dm', 'Gm', 'Bb', 'A'], B: ['Gm', 'Dm', 'Bb', 'F', 'Gm', 'A', 'Dm', 'A'],
    brk: ['Bb', 'A', 'Bb', 'A'], out: ['Gm', 'A', 'Dm', 'A'],
  };
  const bars = layout([['intro', 'intro'], ['A', 'A'], ['B', 'B'], ['brk', 'brk'], ['A2', 'A'], ['B2', 'B'], ['out', 'out']], P);
  const G = {
    main: { kk: 'x...x...x...x...', sn: '....X.......X...', hh: 'x.x.x.x.x.x.x.x.', war: 'X..x..x.........' },
    drive: { kk: 'x.x.x...x.x.x...', sn: '....X..g....X.gg', hh: 'xoxoxoxoxoxoxoxo', war: 'X..x..x.X..x..x.' },
    hits: { kk: 'x..x..x...x.x...', war: 'X..X..X...X.X...' },
  };
  const VOX = { kk, sn, hh, war };
  for (const b of bars) {
    const { ch, bar, i, n, sec } = b, b0 = bar * 4, last = i === n - 1;
    const r = nearPc(ch.root, 40), hard = sec === 'intro' || sec === 'brk';
    if (!hard) {
      T.arp(str, b0, ch, [0, 1, 2, 1, 0, 1, 2, 1, 0, 1, 2, 1, 0, 1, 2, 3], 57, 76, { step: 0.25, gate: 0.8, vel: 0.7, accent: 4 });
      [r, r, r, r, r, r, r + 12, r].forEach((m, k) => T.n(bass, b0 + k * 0.5, 0.42, m, k % 2 ? 0.7 : 1));
      T.hit(ch.root === 2 || ch.root === 7 ? timp : timpLo, b0, 0.9);
      T.hit(ch.root === 2 || ch.root === 7 ? timp : timpLo, b0 + 2, 0.6);
    } else {
      [0, 3, 6, 10, 12].forEach((k, j) => {
        const bt = b0 + k * 0.25;
        T.chordHit(brass, bt, j === 4 ? 1 : 0.45, ch, 62, j ? 0.85 : 1);
        T.n(bass, bt, 0.5, r, 1); T.hit(bm, bt, j ? 0.55 : 0.9);
      });
      T.chordHit(cho, b0, 4, ch, 62, 0.9);
      if (last) { T.pat(timp, bar, 'x.x.x.x.xxxxxxxx', { vel: 0.7 }); T.hit(rs, b0, 1, { p: { dur: 4 * T.spb } }); }
      if (i % 2 === 0) T.n(vio, b0, 7.6, nearPc(ch.root, 74), 0.6);
    }
    if (sec === 'B' || sec === 'B2') T.chordHit(cho, b0, 4, ch, 60, 0.75);
    const g = hard ? G.hits : (sec === 'A' ? G.main : G.drive);
    const fill = last ? 8 : i % 4 === 3 ? 4 : 0;
    for (const k of Object.keys(g)) T.pat(VOX[k], bar, fill && k !== 'hh' ? cut(g[k], fill) : g[k]);
    if (fill) for (let k = 16 - fill; k < 16; k++) T.hit(k % 2 ? sn : war, b0 + k * 0.25, 0.55 + 0.45 * (k - 16 + fill) / fill);
    if (i === 0) { T.hit(cr, b0, 1); T.n(tb, b0, 4, nearPc(ch.root, 74), 0.8); }
  }
  const mA = '7:6 8:2 9:4 7:4 11:6 10:2 9:4 8:4 12:6 11:2 9:4 7:4 6:8 8:4 11:4 ' +
    '14:6 13:2 14:4 11:4 12:6 11:2 10:4 7:4 9:4 10:2 12:2 11:4 9:4 8:8 6:4 4:4';
  const mB = '10:8 12:4 14:4 14:8 11:8 12:8 9:4 12:4 11:12 9:4 10:8 12:4 10:4 13:8 11:4 8:4 9:8 11:4 14:4 13:16';
  const LO = (o) => Object.assign({ root, scale, glide: true, legato: 0.95 }, o);
  const H = (v, sec, s, vel) => harmony(T, bars, v, secStart(bars, sec), s, { root, scale, vel });
  T.mel(vio, secStart(bars, 'intro') + 8, '7:16 6:16', LO({ vel: 0.7 }));
  T.mel(brass, secStart(bars, 'A'), mA, LO({ vel: 0.95 }));
  T.mel(vio, secStart(bars, 'B'), mB, LO({ vel: 0.95 }));
  H(brass, 'B', mB, 0.7);
  T.mel(brass, secStart(bars, 'A2'), mA, LO({ vel: 1 }));
  H(vio, 'A2', mA, 0.75);
  T.mel(vio, secStart(bars, 'B2'), mB, LO({ vel: 1 }));
  H(brass, 'B2', mB, 0.8);
  T.mel(brass, secStart(bars, 'out'), '10:8 12:8 13:8 11:8 14:12 11:4 13:16', LO({ vel: 0.95 }));
});

// ---------------------------------------------------------------------
// ABYSS — бесконечный «кристальный провал». До-диез фригийский, 150 BPM.
// Гул-дрон, пульс-бас 16-ми, кристаллы (FM), «терменвокс», напряжённые струнные, индастриал-ударные.
// ---------------------------------------------------------------------
def('abyss', {
  bpm: 150, bars: 44, seed: 801, key: 'C# phrygian', desc: 'дрон, пульс-бас 16-ми, кристальные колокола, «терменвокс», струнные, металл-перкуссия, индастриал-ударные',
  rev: { size: 0.9, damp: 0.3, predelay: 0.025 }, dly: { beats: 0.75, fb: 0.42, lp: 3000 },
}, (T) => {
  const root = 61, scale = SCALES.phryg;
  const drone = V(synth, { voices: 4, detune: 8, stereo: true, cutoff: 350, q: 1.5, keytrack: 0, a: 1.5, d: 1, s: 1, r: 1.5, vib: 0.03 }, { gain: 0.16, rev: 0.5, name: 'drone' });
  const bass = V(synth, { wave: 'saw', wave2: 'sqr', mix2: 0.3, sub: 0.6, cutoff: 300, fenv: 1600, fdecay: 0.05, q: 1.6, keytrack: 0, a: 0.002, d: 0.08, s: 0.5, r: 0.03, drive: 1.5 },
    { gain: 0.3, name: 'bass' });
  const crys = V(bell, { ratio: 2.83, index: 2.5, decay: 2.2, idecay: 0.35, detune: 1.2 }, { gain: 0.26, pan: 0.25, rev: 0.6, dly: 0.35, name: 'crystal' });
  const ther = V(synth, { wave: 'sin', wave2: 'tri', mix2: 0.35, cutoff: 3000, keytrack: 0, a: 0.08, d: 0.3, s: 0.9, r: 0.25, vib: 0.35, vibRate: 6.2, vibDelay: 0.15, glideTime: 0.12 },
    { gain: 0.2, rev: 0.5, dly: 0.25, name: 'theremin' });
  const strs = V(synth, { voices: 5, detune: 14, stereo: true, cutoff: 2500, keytrack: 0, a: 0.3, d: 1, s: 0.9, r: 0.5, vib: 0.12, vibRate: 7 }, { gain: 0.07, rev: 0.5, name: 'strings' });
  const kk = V(kick, { f0: 180, f1: 44, tau: 0.12, click: 0.45, drive: 2.5 }, { gain: 0.55, name: 'kick' });
  const cl = V(clap, { f: 1500, tau: 0.06 }, { gain: 0.6, rev: 0.3, name: 'clap' });
  const sn = V(snare, { tone: 210, ntau: 0.06, snappy: 1.1 }, { gain: 0.3, rev: 0.2, name: 'snare' });
  const hh = V(hat, { tau: 0.016, metal: 0.6 }, { gain: 0.4, pan: 0.3, name: 'hats' });
  const shard = V(anvil, { f: 1600, decay: 0.4 }, { gain: 0.2, pan: -0.4, rev: 0.45, dly: 0.2, name: 'shards' });
  const tLo = V(tom, { f: 70, tau: 0.25, sweep: 1.0 }, { gain: 0.38, rev: 0.3, name: 'toms' });
  const tHi = V(tom, { f: 120, tau: 0.18 }, { gain: 0.32, pan: 0.25, rev: 0.3, name: 'toms' });
  const bm = V(boom, { tau: 0.7 }, { gain: 0.5, rev: 0.5, name: 'boom' });
  const rum = V(thunder, { dur: 5, crack: false }, { gain: 0.6, rev: 0.4, name: 'rumble' });
  const rs = V(riser, { f0: 200, f1: 6000 }, { gain: 0.22, rev: 0.4, name: 'riser' });
  const cr = V(crash, { tau: 0.7, hp: 5000 }, { gain: 0.2, rev: 0.35, name: 'crash' });
  const P = {
    intro: ['C#m', 'C#m', 'D', 'C#m'], A: ['C#m', 'C#m', 'D', 'C#m', 'A', 'Bm', 'D', 'C#m'], B: ['F#m', 'F#m', 'D', 'D', 'A', 'Bm', 'D', 'D'],
    brk: ['C#m', 'D', 'C#m', 'D'], out: ['A', 'Bm', 'D', 'D'],
  };
  const bars = layout([['intro', 'intro'], ['A', 'A'], ['B', 'B'], ['brk', 'brk'], ['A2', 'A'], ['B2', 'B'], ['out', 'out']], P);
  const G = {
    intro: { kk: 'x.........x.....', hh: 'x.x.x.x.x.x.x.x.' },
    A: { kk: 'x...x...x...x...', cl: '....x.......x...', hh: 'xoxoxoxoxoxoxoxo', shard: '...o.......o....' },
    B: { kk: 'x...x...x...x.x.', cl: '....x.......x...', sn: '.......g..g....g', hh: 'xoxoxoxoxoxoxoxo', shard: '...o.......o..o.' },
    brk: { kk: 'x..x............', tLo: '........o.......' },
  };
  const VOX = { kk, cl, sn, hh, shard, tLo };
  for (const b of bars) {
    const { ch, bar, i, n, sec } = b, b0 = bar * 4, last = i === n - 1;
    const r = nearPc(ch.root, 37);
    // дрон: корень + квинта, длинными нотами по два такта
    if (i % 2 === 0) { T.n(drone, b0, 7.6, nearPc(ch.root, 37), 0.8); T.n(drone, b0, 7.6, nearPc(ch.root, 37) + 7, 0.6); }
    // пульс-бас 16-ми с акцентами (фильтр открывается на акцентах)
    if (sec !== 'brk' && !(sec === 'intro' && i < 2)) {
      const acc = 'X.x.x.X.x.x.X.x.';
      for (let k = 0; k < 16; k++) T.n(bass, b0 + k * 0.25, 0.2, k === 14 && bar % 2 ? r + 12 : r, acc[k] === 'X' ? 1 : acc[k] === 'x' ? 0.72 : 0.55);
    }
    // кристаллы: редкое арпеджио восьмыми
    if (sec === 'A2' || sec === 'brk' || sec === 'intro' || sec === 'out') {
      T.arp(crys, b0, ch, [0, -1, 2, -1, 1, -1, 3, -1, 2, -1, 4, -1, 3, -1, 1, -1], 73, 92, { step: 0.25, gate: 6, vel: 0.6 });
    }
    if (sec === 'B' || sec === 'B2' || sec === 'brk') T.chordHit(strs, b0, 4, ch, 78, 0.8);
    const g = G[sec === 'A2' ? 'A' : sec === 'B2' ? 'B' : sec === 'out' ? 'A' : sec];
    const fill = last ? 8 : i % 4 === 3 ? 4 : 0;
    for (const k of Object.keys(g)) T.pat(VOX[k], bar, fill && k !== 'hh' ? cut(g[k], fill) : g[k]);
    if (fill && sec !== 'brk') for (let k = 16 - fill; k < 16; k++) T.hit(k % 2 ? tHi : (k > 13 ? sn : tLo), b0 + k * 0.25, 0.55 + 0.45 * (k - 16 + fill) / fill);
    if (sec === 'brk' && last) { T.pat(sn, bar, 'x.x.x.x.xxxxxxxx', { vel: 0.6 }); T.hit(rs, b0 - 4, 1, { p: { dur: 8 * T.spb } }); }
    if (i === 0 && sec !== 'intro') { T.hit(cr, b0, 0.9); T.hit(bm, b0, 0.8); }
    if (i === 0 && (sec === 'intro' || sec === 'brk' || sec === 'B2')) T.hit(rum, b0, 1);
  }
  const mA = '7:8 8:4 7:4 9:12 7:4 8:8 10:4 12:4 11:16 12:8 9:4 7:4 13:8 10:4 8:4 12:6 10:2 8:8 8:4 7:12';
  const mB = '10:8 12:8 14:12 12:4 12:8 10:8 8:16 9:8 12:8 13:8 10:8 12:12 10:4 8:8 7:8';
  const LO = (o) => Object.assign({ root, scale, glide: true, legato: 0.98 }, o);
  T.mel(ther, secStart(bars, 'intro') + 8, '7:16 8:8 7:8', LO({ vel: 0.7 }));
  T.mel(ther, secStart(bars, 'A'), mA, LO({ vel: 0.9 }));
  T.mel(ther, secStart(bars, 'B'), mB, LO({ vel: 0.95 }));
  T.mel(crys, secStart(bars, 'B'), mB, Object.assign(LO({ vel: 0.4, glide: false, legato: 1.2 }), { oct: 0 }));
  T.mel(ther, secStart(bars, 'A2'), mA, LO({ vel: 0.95 }));
  T.mel(ther, secStart(bars, 'B2'), mB, LO({ vel: 1 }));
  harmony(T, bars, strs, secStart(bars, 'B2'), mB, { root, scale, vel: 0.9 });
  T.mel(ther, secStart(bars, 'out'), '12:16 13:16 12:8 10:8 8:16', LO({ vel: 0.85 }));
});


// =====================================================================
function main() {
  const args = process.argv.slice(2);
  const list = args.length ? args : Object.keys(TRACKS);
  fs.mkdirSync(TMP_DIR, { recursive: true });
  fs.mkdirSync(OUT_DIR, { recursive: true });
  for (const name of list) {
    const d = TRACKS[name];
    if (!d) { console.error('Нет такого трека: ' + name + ' (есть: ' + Object.keys(TRACKS).join(', ') + ')'); process.exitCode = 1; continue; }
    const t0 = Date.now();
    const T = new Track(d.meta);
    d.fn(T);
    const { L, R: Rr } = T.master();
    const wav = path.join(TMP_DIR, name + '.wav'), mp3 = path.join(OUT_DIR, name + '.mp3');
    writeWav(wav, L, Rr);
    const enc = encode(wav, mp3);
    const size = fs.statSync(mp3).size;
    console.log(`${name.padEnd(6)} ${(T.len / SR).toFixed(1)} с | ${T.bpm} BPM | ${T.bars} тактов | ${T.key} | ` +
      `${(size / 1024).toFixed(0)} КБ | ${enc.I.toFixed(1)} LUFS → ${enc.gain >= 0 ? '+' : ''}${enc.gain.toFixed(1)} дБ | ` +
      `лимитер ${T.limDb.toFixed(1)} дБ | ${((Date.now() - t0) / 1000).toFixed(1)} с → ${path.relative(ROOT_DIR, mp3)}`);
    if (process.env.MUSIC_STATS) {
      const es = Object.entries(T.energy).sort((a, b) => b[1] - a[1]), top = es[0][1];
      console.log('   ' + es.map(([k, e]) => `${k} ${(10 * Math.log10(e / top)).toFixed(1)}`).join(' | '));
    }
  }
}
main();
