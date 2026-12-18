"""Нарезка листов Higgsfield от 24.11 (assets_src/hf25/ic/NN.png) на иконки и предметы.
  python tools/cut_icons24.py [--check]   # --check — сводные листы в assets_src/hf25/ic/_cut_*.png
Иконки → assets/icons/art/<id>.webp (128×128) и запись art_<id> в data/sprites.json → icons;
предметы → assets/objects/<id>.webp (обрезаны по краю картинки, высота — по OBJ)."""
import json, os, re, sys
import numpy as np
from PIL import Image, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); os.chdir(ROOT)
SRC = 'assets_src/hf25/ic/%02d.png'
load = lambda p: json.load(open(p, encoding='utf-8-sig'))
it = load('data/items.json'); sk = list(load('data/skills.json')['list'])
W = list(it['weapons']); A = list(it['armor'])
SHEETS = {}
for i in range(7): SHEETS[i] = W[i * 16:i * 16 + 16]
for i in range(3): SHEETS[7 + i] = A[i * 16:i * 16 + 16]
SHEETS[10] = 'silverwood water_crystal eclipse_heart spark_shell cloud_feather copper_coil storm_core ash_ore obsidian demon_seal furnace_heart star_dust mirror_shard dragon_scale crown_shard skill_token'.split()
for i in range(5): SHEETS[11 + i] = sk[i * 16:i * 16 + 16]
SHEETS[23] = ['altar_' + k for k in 'wood silver gold style beast star travel cats wheels sky royal'.split()]   # сундуки и наборы алтаря
SHEETS[19] = 'pollen thorn plate petal crystal_s moondust shadowroot moonstone glass seed_petfern seed_moonflower seed_sunberry seed_goldvine seed_starbloom seed_mystic pet_food'.split()
OBJ = {
    20: 'chest_1 chest_2 chest_3 chest_4 chest_1o chest_2o chest_3o chest_4o chest_5 chest_5o chest_rare chest_rareo forge vending godstatue anvil'.split(),
    21: 'seal stall ev_fortune ev_alchemist ev_slots ev_traveler ev_camp altar crystal gate stablepost stablepen fest_autumn fest_winter fest_spring fest_summer'.split(),
    22: 'bed bed_locked bed_sprout bed_grow bed_ripe crate barrel xbarrel vase pot portal portal_gold coins coin crackwall counter'.split(),
}
SKIP = {'crackwall', 'counter', 'crate', 'barrel', 'vase', 'pot', 'xbarrel', 'anvil', 'coins'}   # уже нарисованы раньше или не подходят по месту
SMALL = {'coin': 48}


def key(im):
    """Маджента → прозрачность: мягкий край, розовый ореол убирается."""
    if im.mode == 'RGBA' and im.getchannel('A').getextrema()[0] < 10:
        return im
    a = np.asarray(im.convert('RGB')).astype(float)
    d = np.sqrt(((a - np.array([255, 0, 255])) ** 2).sum(2))
    al = np.clip((d - 40) / 110, 0, 1)
    # снять примесь фона у полупрозрачных краёв
    k = np.maximum(al, 0.05)[..., None]
    rgb = np.where(al[..., None] < 1, (a - (1 - k) * np.array([255, 0, 255])) / k, a)
    out = np.dstack([np.clip(rgb, 0, 255), al * 255]).astype('uint8')
    return Image.fromarray(out, 'RGBA')


def cells(n, N=4):
    if n == 23:   # по краям ячеек — бледные линии сетки: ровная сетка с отступом, тонкое отбрасывается
        im = Image.open(SRC % n)
        for i in range(N * N):
            c = im.crop((i % N * 512 + 6, i // N * 512 + 6, i % N * 512 + 506, i // N * 512 + 506)); a = c.getchannel('A')
            m = a.point(lambda v: 255 if v > 60 else 0).filter(ImageFilter.MinFilter(7)).filter(ImageFilter.MaxFilter(15))
            c.putalpha(Image.composite(a, Image.new('L', a.size), m)); yield i, c, c.getchannel('A').getbbox()
        return
    im = key(Image.open(SRC % n)); S = im.width / N
    al = np.asarray(im.getchannel('A')) > 40
    def cuts(m, L):   # границы ячеек: самая пустая линия рядом с ровной сеткой (рисунок бывает сдвинут)
        pr = m.sum(0 if m.shape[1] == L else 1).astype(float); out = [0]
        for i in range(1, N):
            c0 = round(i * L / N); r = round(L / N * 0.14); lo = np.arange(c0 - r, c0 + r + 1); out.append(int(lo[np.argmin(pr[lo] + np.abs(lo - c0) * 0.02)]))
        return out + [L]
    ry = cuts(al, im.height) if im.height != im.width else [0] + [int(v) for v in cuts(al.T, im.height)[1:-1]] + [im.height]
    for i in range(N * N):
        r = i // N; band = al[ry[r]:ry[r + 1]]
        pr = band.sum(0).astype(float); xs = [0]
        for j in range(1, N):
            c0 = round(j * S); w = round(S * 0.14); lo = np.arange(c0 - w, c0 + w + 1); xs.append(int(lo[np.argmin(pr[lo] + np.abs(lo - c0) * 0.02)]))
        xs.append(im.width)
        c = im.crop((xs[i % N], ry[r], xs[i % N + 1], ry[r + 1]))
        bb = c.getchannel('A').point(lambda v: 255 if v > 24 else 0).getbbox()
        if bb and (bb[0] == 0 or bb[1] == 0 or bb[2] == c.width or bb[3] == c.height): print('лист %d ячейка %d касается края' % (n, i), bb)
        yield i, c, bb


def square(c, bb, size, pad):
    c = c.crop(bb); s = max(c.size); k = (size - 2 * pad) / s
    c = c.resize((max(1, round(c.width * k)), max(1, round(c.height * k))), Image.LANCZOS)
    o = Image.new('RGBA', (size, size)); o.paste(c, ((size - c.width) // 2, (size - c.height) // 2)); return o


os.makedirs('assets/icons/art', exist_ok=True); os.makedirs('assets/objects', exist_ok=True)
made = []
for n, ids in SHEETS.items():
    for i, c, bb in cells(n):
        if i >= len(ids): break
        o = square(c, bb, 128, 2)
        o.save('assets/icons/art/%s.webp' % ids[i], quality=88, method=6); made.append(ids[i])
objs = {}
ONE = {30: 'demon_seal', 31: 'ev_traveler'}   # перерисованные по одной (без сетки)
for n, i in ONE.items():
    c = key(Image.open(SRC % n)); bb = c.getchannel('A').point(lambda v: 255 if v > 24 else 0).getbbox()
    if n == 30: square(c, bb, 128, 2).save('assets/icons/art/%s.webp' % i, quality=88, method=6)
for n, ids in OBJ.items():
    for i, c, bb in cells(n):
        if ids[i] in SKIP: continue
        c = c.crop(bb); m = SMALL.get(ids[i], 160 if ids[i].startswith(('chest', 'bed')) else 256); k = min(1, m / max(c.size))
        c = c.resize((round(c.width * k), round(c.height * k)), Image.LANCZOS); c.save('assets/objects/%s.webp' % ids[i], quality=90, method=6); objs[ids[i]] = c.size
c = key(Image.open(SRC % 31)); c = c.crop(c.getchannel('A').point(lambda v: 255 if v > 24 else 0).getbbox()); c.thumbnail((256, 256), Image.LANCZOS)
c.save('assets/objects/ev_traveler.webp', quality=90, method=6); objs['ev_traveler'] = c.size
# запись в sprites.json: по строке на иконку, остальное не трогается
p = 'data/sprites.json'; s = open(p, encoding='utf-8', newline='').read(); nl = '\r\n' if '\r\n' in s else '\n'
J = json.loads(s); ic = J['icons']
for k in [k for k in ic if k.startswith('art_')]: del ic[k]
for k in made: ic['art_' + k] = 'assets/icons/art/%s.webp' % k
a = s.index('"icons"'); lines = s[s.index('{', a) + 1:s.index('}', a)].strip().splitlines()
lines = [l.strip().rstrip(',') for l in lines if '"art_' not in l] + ['"art_%s": "assets/icons/art/%s.webp"' % (k, k) for k in made]
s = s[:s.index('{', a) + 1] + nl + (',' + nl).join('  ' + l for l in lines) + nl + ' ' + s[s.index('}', a):]
json.loads(s); open(p, 'w', encoding='utf-8', newline='').write(s)
print(len(made), 'иконок;', objs)
if '--check' in sys.argv:
    L = Image.new('RGB', (24 * 70, 11 * 70), (70, 62, 80))
    for i, k in enumerate(made):
        im = Image.open('assets/icons/art/%s.webp' % k).resize((64, 64), Image.LANCZOS); L.paste(im, (i % 24 * 70 + 3, i // 24 * 70 + 3), im)
    L.save('assets_src/hf25/ic/_cut_i.png')
    L = Image.new('RGB', (10 * 170, 5 * 170), (90, 110, 80))
    for i, k in enumerate(objs):
        im = Image.open('assets/objects/%s.webp' % k); im.thumbnail((164, 164)); L.paste(im, (i % 10 * 170 + 3, i // 10 * 170 + 3), im)
    L.save('assets_src/hf25/ic/_cut_o.png')
