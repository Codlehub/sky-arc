"""Вырезка одиночных картинок 24.11 (серый фон): питомцы → assets/sprites/pets/<файл>.webp, маунты → assets/objects/mount_<art>.webp,
скины героев → assets/sprites/hero_<герой>_<скин>/{down,right,left,up}.png и записи в data/sprites.json.
  python tools/cut_stills24.py"""
import glob, json, os, re
import numpy as np
from PIL import Image, ImageFilter, ImageDraw, ImageOps
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); os.chdir(ROOT)
S = 'assets_src/hf25/'


def cut(path):
    """Фон — всё, что похоже на серую рамку и связано с краем; маленькие щели того же цвета внутри фигуры тоже прозрачны."""
    im = Image.open(path).convert('RGB'); a = np.asarray(im).astype(int)
    b = np.concatenate([a[:6].reshape(-1, 3), a[-6:].reshape(-1, 3), a[:, :6].reshape(-1, 3), a[:, -6:].reshape(-1, 3)])
    bg = np.median(b, 0); d = np.abs(a - bg).max(2); sat = a.max(2) - a.min(2)
    like = (d < 26) & (sat < 16)
    m = Image.fromarray((like * 255).astype('uint8')); w, h = m.size
    big = Image.new('L', (w + 2, h + 2), 255); big.paste(m, (1, 1)); ImageDraw.floodfill(big, (0, 0), 128)
    out = np.asarray(big)[1:-1, 1:-1] == 128
    # щели между хвостами, руками и телом: крупные однородные куски точно цвета фона
    inner = np.asarray(Image.fromarray(((like & ~out & (d < 12)) * 255).astype('uint8')).filter(ImageFilter.MinFilter(5)).filter(ImageFilter.MaxFilter(7))) > 0
    al = Image.fromarray(((~(out | (inner & like))) * 255).astype('uint8')).filter(ImageFilter.MinFilter(3)).filter(ImageFilter.GaussianBlur(0.7))
    o = im.convert('RGBA'); o.putalpha(al)
    return o.crop(al.point(lambda v: 255 if v > 60 else 0).getbbox())


def scaled(im, h): return im.resize((max(1, round(im.width * h / im.height)), h), Image.LANCZOS)


for p in sorted(glob.glob(S + 'pets/*.png')):
    n = os.path.basename(p)[:-4]; o = cut(p)
    if n == 'spark':   # искорка — электрически-голубая
        hsv = np.asarray(o.convert('RGB').convert('HSV')).copy(); hsv[..., 0] = (hsv[..., 0].astype(int) + 104) % 256
        a = o.getchannel('A'); o = Image.fromarray(hsv, 'HSV').convert('RGBA'); o.putalpha(a)
    scaled(o, 200).save('assets/sprites/pets/%s.webp' % n, quality=90, method=6); print('питомец', n, o.size)
for p in sorted(glob.glob(S + 'mounts/*.png')):
    n = os.path.basename(p)[:-4]; o = cut(p); k = 224 / o.width
    o.resize((224, round(o.height * k)), Image.LANCZOS).save('assets/objects/mount_%s.webp' % n, quality=90, method=6); print('маунт', n, o.size)
rec = {}
for p in sorted(glob.glob(S + 'skins/*_front.png')):
    n = 'hero_' + os.path.basename(p)[:-10]; d = 'assets/sprites/' + n; os.makedirs(d, exist_ok=True)
    f, s, b = (cut(p.replace('_front', '_' + v)) for v in ('front', 'side', 'back'))
    fr = {}
    for k, o in (('down', f), ('up', b), ('right', s), ('left', ImageOps.mirror(s))):
        o = scaled(o, 180); o.save('%s/%s.png' % (d, k)); fr[k] = {'src': '%s/%s.png' % (d, k), 'w': o.width, 'h': o.height}
    rec[n] = {'kind': 'four_dir', 'pivot': [0.5, 0.94], 'frames': {k: fr[k] for k in ('down', 'up', 'right', 'left')}}
    print('скин', n, [fr[k]['w'] for k in fr])
P = 'data/sprites.json'; t = open(P, encoding='utf-8', newline='').read(); nl = '\r\n' if '\r\n' in t else '\n'
for n in rec:
    line = '  "%s": %s,' % (n, json.dumps(rec[n]))
    if '"%s":' % n in t: t = re.sub(r'  "%s": \{.*\},' % n, lambda m: line, t)
    else: i = t.index('  "hero_cat_pilot"'); t = t[:i] + line + nl + t[i:]
json.loads(t); open(P, 'w', encoding='utf-8', newline='').write(t)
W = Image.new('RGB', (1500, 760), (150, 120, 170))
x = 0
for i, p in enumerate(sorted(glob.glob('assets/sprites/pets/*.webp'))): im = Image.open(p).convert('RGBA'); im.thumbnail((150, 150)); W.paste(im, (i * 165 + 5, 5), im)
for i, p in enumerate(sorted(glob.glob('assets/objects/mount_*.webp'))): im = Image.open(p); W.paste(im, (i * 240 + 5, 170), im)
for i, n in enumerate(rec):
    for j, k in enumerate(('down', 'right', 'up')): im = Image.open('assets/sprites/%s/%s.png' % (n, k)); im.thumbnail((160, 140)); W.paste(im, (i * 165 + 5, 310 + j * 148), im)
W.save(S + 'skins/_cut.png')
