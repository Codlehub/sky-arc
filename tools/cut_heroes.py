"""Нарезка листов «четыре ракурса» (2x2: ЛВ — спереди, ЛН — сзади, правые — профили) в спрайты героя.
cut_heroes.py <sheet.png> <sprite_id> [right_quadrant=TR|BR] [flip_right=0|1]
Пишет assets/sprites/<id>/{down,up,left,right}.png (высота 180 px) и обновляет data/sprites.json.
Красная/розовая кайма от неаккуратного вырезания фона удаляется."""
import sys, os, json
import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
TARGET_H = 180


def clean(a):
    """Убрать полупрозрачную кайму и красные пиксели по краю силуэта."""
    rgb, al = a[..., :3].astype(int), a[..., 3].astype(int)
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    reddish = (r > 150) & (g < 90) & (b < 110) & (r - g > 90)
    # кайма: красный пиксель, у которого рядом есть прозрачность
    trans = al < 40
    near = np.zeros_like(trans)
    for dy in (-2, -1, 0, 1, 2):
        for dx in (-2, -1, 0, 1, 2):
            near |= np.roll(np.roll(trans, dy, 0), dx, 1)
    a[..., 3] = np.where((reddish & near) | (al < 40), 0, a[..., 3])
    return a


def longest_run(present, gap=8):
    """Самый длинный отрезок индексов с присутствием (разрывы <= gap склеиваются) — отсекает соринки."""
    idx = np.where(present)[0]
    if not len(idx):
        return None
    runs, s, p = [], idx[0], idx[0]
    for i in idx[1:]:
        if i - p > gap:
            runs.append((s, p)); s = i
        p = i
    runs.append((s, p))
    return max(runs, key=lambda r: r[1] - r[0])


def crop_fig(q):
    a = clean(np.array(q))
    m = a[..., 3] > 60
    ry = longest_run(m.sum(1) > 2)
    if ry is None:
        return None
    m2 = m[ry[0]:ry[1] + 1]
    rx = longest_run(m2.sum(0) > 2)
    y0, y1, x0, x1 = ry[0], ry[1] + 1, rx[0], rx[1] + 1
    a[:y0, :, 3] = 0; a[y1:, :, 3] = 0
    return Image.fromarray(a[y0:y1, x0:x1])


def main():
    sheet, sid = sys.argv[1], sys.argv[2]
    rq = sys.argv[3] if len(sys.argv) > 3 else 'TR'
    flip = len(sys.argv) > 4 and sys.argv[4] == '1'
    im = Image.open(sheet).convert('RGBA')
    W, H = im.size
    quads = {'TL': (0, 0, W // 2, H // 2), 'TR': (W // 2, 0, W, H // 2), 'BL': (0, H // 2, W // 2, H), 'BR': (W // 2, H // 2, W, H)}
    figs = {k: crop_fig(im.crop(v)) for k, v in quads.items()}
    hmax = max(f.height for f in figs.values() if f)
    k = TARGET_H / hmax                      # общий масштаб — пропорции ракурсов сохраняются
    def sc(f):
        return f.resize((max(1, round(f.width * k)), max(1, round(f.height * k))), Image.LANCZOS)
    right = sc(figs[rq])
    if flip:
        right = right.transpose(Image.FLIP_LEFT_RIGHT)
    frames = {'down': sc(figs['TL']), 'up': sc(figs['BL']), 'right': right, 'left': right.transpose(Image.FLIP_LEFT_RIGHT)}
    out = os.path.join(ROOT, 'assets', 'sprites', sid)
    os.makedirs(out, exist_ok=True)
    sp_path = os.path.join(ROOT, 'data', 'sprites.json')
    with open(sp_path, encoding='utf-8-sig') as f:
        sp = json.load(f)
    entry = {'kind': 'four_dir', 'pivot': [0.5, 0.96], 'frames': {}}
    for d, fr in frames.items():
        fr.save(os.path.join(out, d + '.png'))
        entry['frames'][d] = {'src': 'assets/sprites/%s/%s.png' % (sid, d), 'w': fr.width, 'h': fr.height}
    sp['sprites'][sid] = entry
    with open(sp_path, 'w', encoding='utf-8') as f:
        json.dump(sp, f, ensure_ascii=False, indent=1)
    print(sid, {d: (fr.width, fr.height) for d, fr in frames.items()})


if __name__ == '__main__':
    main()
