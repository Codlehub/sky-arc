#!/usr/bin/env python3
"""Тайминг роликов от 24.11.2026 (Higgsfield: враги, боссы, питомцы, скины) → tools/anims_hf24.json для tools/cut_anims.py.

Ролики — 4 с на сером фоне: assets/sprites/<имя>/hf_20261124_<клип>.mp4. Отрезок действия ищется по движению (hf_timing.active).
  враг:    walk → idle (первый кадр) и walk (петля), attack, down
  босс:    down, walk (если прежней не было); у boss_lava_mother — весь набор
  питомец: walk → idle и walk, act
  скин:    как у героя (8 роликов)

Запуск: python tools/hf24_timing.py   (потом python tools/cut_anims.py <имена…>)
"""
import glob, json, os, sys
import numpy as np
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import hf_timing as T

ROOT = T.ROOT
OUT = os.path.join(ROOT, 'tools', 'anims_hf24.json')
L = lambda p: json.load(open(os.path.join(ROOT, 'data', p), encoding='utf-8-sig'))


def has(name, clip): return os.path.exists(os.path.join(T.SPRITES, name, 'hf_20261124_%s.mp4' % clip))


def smooth(a): return np.convolve(a, np.ones(3) / 3, mode='same')


def act(name, clip, out, n, tail, opt, as_=None, lo=5.0, hi=12.0):
    """Клип действия: от начала движения через самую дальнюю от исходной позу (удар) до возврата. hit — доля клипа до удара."""
    if not has(name, clip): return False
    try: f = T.frames(os.path.join(T.SPRITES, name, 'hf_20261124_%s.mp4' % clip))
    except Exception: print('ролик не читается', name, clip); return False
    D = smooth(np.abs(f - f[0]).mean(axis=(1, 2))); D[0] = 0; D[-1] = D[-2]; mx = D.max()
    if clip == 'down':   # падение: от первого движения до последней позы (дальше она держится)
        E = np.abs(f - f[-1]).mean(axis=(1, 2)); end = len(f) - 1
        while end > 1 and E[end - 1] < 0.1 * E.max(): end -= 1
        st = int(np.argmax(D > 0.12 * mx))
        t0, t1 = max(0.0, st / T.SAMPLE - 0.12), min(len(f) / T.SAMPLE - 0.05, end / T.SAMPLE + 0.12)
        if t1 - t0 < 0.5: t0 = max(0.0, t1 - 0.8)
        hit = 0
    else:
        pk = int(np.argmax(D > 0.92 * mx))   # первый момент дальней позы — удар
        st = pk
        while st > 0 and D[st - 1] > 0.1 * mx: st -= 1
        st = max(st, pk - int(0.9 * T.SAMPLE)); en = pk + int(round((0.45 + tail) * T.SAMPLE))
        t0, t1 = max(0.0, st / T.SAMPLE - 0.1), min(len(f) / T.SAMPLE - 0.05, max(en / T.SAMPLE, pk / T.SAMPLE + 0.3))
        hit = round(min(0.75, max(0.3, (pk / T.SAMPLE - t0) / (t1 - t0))), 2)
    fps = round(min(hi, max(lo, n / (t1 - t0))), 2)
    o = dict(opt)
    if hit: o['hit'] = hit
    out.append([as_ or clip, 'hf_20261124_%s' % clip, round(t0, 2), round(t1, 2), fps, o])
    return True


def main():
    res = {'mobs': {}, 'bosses': {}, 'pets': {}, 'skins': {}}
    enemies = L('enemies.json')['list']; bosses = L('bosses.json')['list']; pets = L('systems.json')['pets']
    for k, d in enemies.items():
        if not isinstance(d, dict): continue
        s = d['sprite']; c = []
        if has(s, 'walk'):
            c.append(['idle', 'hf_20261124_walk', 0.0, 0.04, 2, {'loop': 1, 'faces': 'r'}])
            c.append(['walk', 'hf_20261124_walk', 0.25, 3.85, 10, {'loop': 1, 'fit': 1, 'faces': 'r'}])
        act(s, 'attack', c, 9, 0.1, {'faces': 'r', 'area': 1.8, 'edge': 1}, hi=10.0)
        act(s, 'down', c, 13, 0.25, {'faces': 'r', 'area': 2.5, 'edge': 1}, hi=10.0, lo=6.0)
        if c: res['mobs'][s] = {'h': d['h'], 'clips': c}
    for k, d in bosses.items():
        if not isinstance(d, dict): continue
        s = d['sprite']; c = []
        if has(s, 'idle'): c.append(['idle', 'hf_20261124_idle', 0.1, 3.9, 8, {'loop': 1, 'fit': 1}])
        if has(s, 'walk'): c.append(['walk', 'hf_20261124_walk', 0.25, 3.85, 9, {'loop': 1, 'fit': 1, 'faces': 'r'}])
        for a in ('attack', 'attack2'): act(s, a, c, 10, 0.1, {'area': 1.8, 'edge': 1}, hi=10.0)
        act(s, 'cast', c, 11, 0.2, {'area': 1.8, 'edge': 1}, hi=10.0)
        act(s, 'down', c, 15, 0.3, {'area': 2.5, 'edge': 1}, hi=10.0, lo=6.0)
        if c: res['bosses'][s] = {'h': d['h'], 'full': has(s, 'idle'), 'clips': c}
    for k, d in pets.items():
        if not isinstance(d, dict) or 'file' not in d: continue
        s = 'pet_' + d['file']; c = []
        if has(s, 'walk'):
            c.append(['idle', 'hf_20261124_walk', 0.0, 0.04, 2, {'loop': 1, 'faces': 'r'}])
            c.append(['walk', 'hf_20261124_walk', 0.25, 3.85, 9, {'loop': 1, 'fit': 1, 'faces': 'r'}])
        act(s, 'act', c, 9, 0.2, {'faces': 'r', 'area': 1.8, 'edge': 1}, hi=10.0)
        if c: res['pets'][s] = {'h': 42, 'clips': c}
    for p in sorted(glob.glob(os.path.join(T.SPRITES, 'hero_*', 'hf_20261124_walk_down.mp4'))):
        s = os.path.basename(os.path.dirname(p)); c = []
        for v in ('side', 'down', 'up'):
            o = {'loop': 1, 'anchor': 'self'}
            if v == 'side': o['faces'] = 'r'
            c.append(['idle_' + v, 'hf_20261124_walk_' + v, 0.0, 0.04, 2, dict(o)])
            c.append(['walk_' + v, 'hf_20261124_walk_' + v, 0.25, 3.85, 12, dict(o, fit=1)])
        for name, tail, n, extra in [('attack', 0.1, 9, {'area': 1.6}), ('attack2', 0.1, 9, {'area': 1.6}), ('skill', 0.1, 9, {'area': 1.5}), ('ult', 0.25, 10, {'area': 1.6})]:
            act(s, name, c, n, tail, dict(extra, anchor='self', faces='r'))
        act(s, 'down', c, 10, 0.3, {'anchor': 'self'})
        res['skins'][s] = c
    json.dump(res, open(OUT, 'w', encoding='utf-8'), ensure_ascii=False, indent=1)
    print({k: len(v) for k, v in res.items()}, 'клипов', sum(len(v['clips']) if isinstance(v, dict) else len(v) for g in res.values() for v in g.values()))


if __name__ == '__main__':
    main()
