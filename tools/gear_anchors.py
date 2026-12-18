# Точки для отображения брони на героях: голова (шлем) и плечи (наплечники, плащ) по силуэту спрайта.
# Для каждого героя и направления (down/up/left/right) — доли размера кадра: голова (x, y, ширина), плечи (y, полуширина).
# Запуск: python tools/gear_anchors.py [--preview файл.png] — записывает поле "gear" в кадры героев data/sprites.json.
import json, os, sys
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SP = os.path.join(ROOT, 'data', 'sprites.json')
# ручные поправки там, где силуэт обманчив (шляпа ведьмы, нимб ангела, большая голова кота, хвосты лиса)
FIX = {
    'hero_cat': {'head_dy': 0.04, 'head_k': 0.8},
    'hero_witch': {'head_dy': 0.10, 'head_k': 0.75},
    'hero_angel': {'head_dy': 0.03},
    # точные значения по сетке там, где силуэт не помогает: [x, y, ширина] головы и [y, полуширина] плеч
    'hero_fox': {'down': {'head': [0.45, 0.25, 0.27], 'sh': [0.4, 0.11]}, 'up': {'head': [0.53, 0.25, 0.27], 'sh': [0.41, 0.11]},
                 'left': {'head': [0.23, 0.16, 0.18], 'sh': [0.3, 0.08]}, 'right': {'head': [0.77, 0.16, 0.18], 'sh': [0.3, 0.08]}},
    # у медузы шея по силуэту находится ниже из-за змей — плечи задаём вручную
    'hero_medusa': {'down': {'sh': [0.4, 0.11]}, 'up': {'sh': [0.4, 0.11]}, 'left': {'sh': [0.39, 0.08]}, 'right': {'sh': [0.39, 0.08]}},
    # кадры клипов в профиль у лиса и ящера стоят в другой позе, чем спрайт: голова и плечи в долях высоты от ступней
    'hero_fox_clip': {'left': {'head': [-0.087, -0.745, 0.19], 'sh': [-0.58, 0.06]}, 'right': {'head': [0.087, -0.745, 0.19], 'sh': [-0.58, 0.06]}},
    'hero_lizard_clip': {'left': {'head': [-0.04, -0.89, 0.2], 'sh': [-0.745, 0.07]}, 'right': {'head': [0.04, -0.89, 0.2], 'sh': [-0.745, 0.07]}},
    'hero_griffin': {'down': {'sh': [0.375, 0.1]}, 'up': {'head': [0.5, 0.19, 0.24], 'sh': [0.37, 0.1]}, 'left': {'sh': [0.377, 0.08]}, 'right': {'sh': [0.377, 0.08]}},
    # у ангела и ведьмы ширина плеч по силуэту захватывает крылья и рукава — плечи задаём вручную
    'hero_angel_sh': {'down': {'sh': [0.36, 0.09]}, 'up': {'sh': [0.34, 0.09]}, 'left': {'sh': [0.335, 0.07]}, 'right': {'sh': [0.335, 0.07]}},
    'hero_witch_sh': {'down': {'sh': [0.345, 0.085]}, 'up': {'sh': [0.34, 0.085]}, 'left': {'sh': [0.374, 0.07]}, 'right': {'sh': [0.374, 0.07]}},
    'hero_golem': {'down': {'head': [0.5, 0.13, 0.2], 'sh': [0.25, 0.22]}, 'up': {'head': [0.5, 0.13, 0.2], 'sh': [0.25, 0.22]},
                   'left': {'head': [0.45, 0.12, 0.18], 'sh': [0.25, 0.14]}, 'right': {'head': [0.55, 0.12, 0.18], 'sh': [0.25, 0.14]}},
}


def analyse(path, name):
    im = Image.open(path).convert('RGBA')
    W, H = im.size
    a = im.split()[3].load()
    rows = []
    for y in range(H):
        xs = [x for x in range(W) if a[x, y] > 120]
        rows.append(xs)
    ys = [y for y in range(H) if rows[y]]
    top, bot = ys[0], ys[-1]
    hgt = bot - top
    cx = W / 2

    # сплошной отрезок вокруг середины тела (без крыльев, хвостов, разведённых рук)
    def core(y, around):
        xs = set(rows[y])
        if not xs: return None
        c = int(round(around))
        if c not in xs:
            near = min(xs, key=lambda x: abs(x - c)); c = near
        l = r = c
        while l - 1 in xs: l -= 1
        while r + 1 in xs: r += 1
        return l, r
    # голова: от первой «плотной» строки до самой узкой строки (шеи) ниже неё
    start = top
    for y in range(top, top + hgt // 3):
        seg = core(y, cx)
        if seg and seg[1] - seg[0] > 0.12 * W: start = y; break
    best, neck = 1e9, start + int(hgt * 0.18)
    lo, hi = start + int(hgt * 0.08), start + int(hgt * 0.5)
    widths = []
    for y in range(lo, hi):
        seg = core(y, cx)
        if not seg: continue
        w = seg[1] - seg[0]
        widths.append((y, w))
    # шея — минимум ширины после максимума головы
    if widths:
        ymax = max(widths[: len(widths) // 2 + 1], key=lambda t: t[1])[0]
        cand = [t for t in widths if t[0] > ymax]
        if cand: neck = min(cand, key=lambda t: t[1])[0]
    head_rows = [core(y, cx) for y in range(start, neck)]
    head_rows = [s for s in head_rows if s]
    hl = sorted(s[0] for s in head_rows)[len(head_rows) // 2]
    hr = sorted(s[1] for s in head_rows)[len(head_rows) // 2]
    hx = (hl + hr) / 2
    hw = hr - hl
    hy = (start + neck) / 2
    f = FIX.get(name, {})
    hy += f.get('head_dy', 0) * H
    hw *= f.get('head_k', 1)
    # плечи: чуть ниже шеи, ширина корпуса
    sy = neck + int(hgt * 0.05)
    seg = core(min(bot, sy), hx) or (int(hx - 10), int(hx + 10))
    sw = (seg[1] - seg[0]) / 2
    sw = min(sw, hw * 0.95 + 4)
    return {'head': [round(hx / W, 3), round(hy / H, 3), round(hw / H, 3)], 'sh': [round(sy / H, 3), round(sw / H, 3)]}


def main():
    data = json.load(open(SP, encoding='utf-8'))
    sprites = data['sprites']
    prev = sys.argv[sys.argv.index('--preview') + 1] if '--preview' in sys.argv else None
    tiles = []
    for name, s in sprites.items():
        if not name.startswith('hero_'): continue
        for d, fr in s['frames'].items():
            g = analyse(os.path.join(ROOT, fr['src']), name)
            g.update(FIX.get(name, {}).get(d, {}))
            g.update(FIX.get(name + '_sh', {}).get(d, {}))
            gc = FIX.get(name + '_clip', {}).get(d)
            if gc: fr['gearClip'] = gc
            else: fr.pop('gearClip', None)
            fr['gear'] = g
            if prev: tiles.append((name, d, fr, g))
    # остальной файл не трогаем: заменяем только блоки героев (они записаны с отступом 1)
    raw = open(SP, 'rb').read().decode('utf-8')
    cr = '\r' if '\r\n' in raw else ''
    lines = raw.replace('\r\n', '\n').split('\n')
    for name, s in sprites.items():
        if not name.startswith('hero_'): continue
        key = '  "' + name + '": '
        i0 = next(i for i, ln in enumerate(lines) if ln.startswith(key))
        if lines[i0].rstrip().endswith('{'):
            i1 = next(i for i in range(i0 + 1, len(lines)) if lines[i].startswith('  }'))
        else:
            i1 = i0
        tail = ',' if lines[i1].rstrip().endswith(',') else ''
        body = json.dumps(s, ensure_ascii=False, indent=1).split('\n')
        block = [key + body[0]] + ['  ' + b for b in body[1:]]
        block[-1] += tail
        lines[i0:i1 + 1] = block
    open(SP, 'wb').write(('\n'.join(lines)).replace('\n', cr + '\n').encode('utf-8'))
    json.load(open(SP, encoding='utf-8'))
    print('кадров героев:', sum(1 for n in sprites if n.startswith('hero_')) * 4)
    if prev:
        cw, ch = 120, 150
        out = Image.new('RGBA', (cw * 4, ch * (len(tiles) // 4)), (40, 40, 50, 255))
        dr = ImageDraw.Draw(out)
        for i, (name, d, fr, g) in enumerate(tiles):
            im = Image.open(os.path.join(ROOT, fr['src'])).convert('RGBA')
            k = min((cw - 6) / im.width, (ch - 6) / im.height)
            im2 = im.resize((int(im.width * k), int(im.height * k)))
            ox, oy = (i % 4) * cw + 3, (i // 4) * ch + 3
            out.paste(im2, (ox, oy), im2)
            H = im2.height; W = im2.width
            hx, hy, hw = g['head']; sy, sw = g['sh']
            r = hw * H / 2
            dr.ellipse([ox + hx * W - r, oy + hy * H - r, ox + hx * W + r, oy + hy * H + r], outline=(255, 210, 60, 255), width=2)
            dr.line([ox + hx * W - sw * H, oy + sy * H, ox + hx * W + sw * H, oy + sy * H], fill=(80, 220, 255, 255), width=2)
        out.save(prev)


main()
