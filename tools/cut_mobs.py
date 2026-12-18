"""Режет листы существ (4 ракурса в ряд: спереди, сзади, влево, вправо) на спрайты assets/sprites/mob_<id>/{down,up,left,right}.webp.
Запуск: python tools/cut_mobs.py КАТАЛОГ_С_ЛИСТАМИ [id ...]"""
import glob, os, sys
import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPR = os.path.join(ROOT, 'assets', 'sprites')
TARGET_H = 190   # высота спрайта в пикселях; в игре масштабируется до роста существа


def split(a):
    """Границы четырёх фигур по столбцам альфы; мелкие кусочки между фигурами объединяются."""
    cols = (a > 40).sum(0) > 1
    segs, x, n = [], None, len(cols)
    for i in range(n + 1):
        on = i < n and cols[i]
        if on and x is None: x = i
        if not on and x is not None:
            segs.append([x, i]); x = None
    # соседние куски с маленьким разрывом — одна фигура
    gap = 14
    merged = []
    for s in segs:
        if merged and s[0] - merged[-1][1] < gap: merged[-1][1] = s[1]
        else: merged.append(s)
    return [s for s in merged if s[1] - s[0] > 24]


def process(path, cid):
    im = Image.open(path).convert('RGBA')
    a = np.asarray(im)[..., 3]
    segs = split(a)
    if len(segs) != 4:
        return 'листов фигур %d вместо 4' % len(segs)
    boxes = []
    for x0, x1 in segs:
        ys = np.nonzero((a[:, x0:x1] > 40).sum(1) > 1)[0]
        boxes.append((x0, int(ys[0]), x1, int(ys[-1]) + 1))
    # общий масштаб по самой высокой фигуре — ракурсы одного роста
    k = TARGET_H / max(b[3] - b[1] for b in boxes)
    d = os.path.join(SPR, 'mob_' + cid)
    os.makedirs(d, exist_ok=True)
    info = {}
    for name, b in zip(('down', 'up', 'left', 'right'), boxes):
        c = im.crop(b)
        c = c.resize((max(1, int(c.width * k)), max(1, int(c.height * k))), Image.LANCZOS)
        p = os.path.join(d, name + '.webp')
        c.save(p, 'WEBP', quality=90, method=3)
        info[name] = (c.width, c.height)
    return info


def main():
    src = sys.argv[1]
    ids = sys.argv[2:] or [os.path.basename(f)[:-4] for f in sorted(glob.glob(os.path.join(src, '*.png'))) if not os.path.basename(f).startswith('_')]
    bad = 0
    for cid in ids:
        r = process(os.path.join(src, cid + '.png'), cid)
        if isinstance(r, str):
            bad += 1
            print('ОШИБКА', cid, r)
    print('готово', len(ids) - bad, 'из', len(ids))


main()
