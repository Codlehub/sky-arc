#!/usr/bin/env python3
"""Нарезка нарисованного декора карт (Higgsfield, 19.11.2026) → assets/decor/<набор>/<предмет>.png.

Исходники — листы предметов 4×3 на сплошном фоне (assets_src/decor/<набор>.png), список предметов и цвет фона —
tools/decor_hf19.json. Каждый предмет вырезается из своей клетки листа, фон убирается (с очисткой цветной каймы),
предмет вписывается в прямоугольник прежнего спрайта кода (src/render/tiles.js → sprite) в DECOR_K раз крупнее:
стоячий — по низу и по центру, с мягкой тенью, настенный — по центру. В игре картинка рисуется ровно туда, где был
спрайт кода, поэтому точка опоры, свет и столкновения не меняются.

Запуск: python tools/cut_decor.py [--preview <файл.png>]
Какие предметы нарисованы, игра знает из списков src/render/tiles.js → DECOR_ART и Unity Tiles.Decor.cs → DECOR_ART:
при добавлении предметов в tools/decor_hf19.json обновите оба.
"""
import json, os, sys
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPEC = os.path.join(ROOT, 'tools', 'decor_hf19.json')
OUT = os.path.join(ROOT, 'assets', 'decor')
DECOR_K = 4   # пикселей картинки на пиксель спрайта кода (2 на мировой пиксель)

# размеры спрайтов кода (ширина, высота) — src/render/tiles.js → sprite()
SIZES = {
    'pillar': (16, 30), 'pot': (16, 18), 'stonelantern': (14, 26), 'sakura': (40, 54), 'bush': (16, 13), 'bamboo': (12, 44),
    'sapling': (14, 22), 'shrine': (18, 24), 'lantern': (12, 24), 'rock': (16, 14), 'torch': (10, 16), 'barrel': (16, 20),
    'plant': (16, 24), 'crate': (16, 20), 'vase': (16, 20), 'xbarrel': (16, 20), 'scroll': (12, 22), 'vines': (16, 26),
    'torii': (56, 44), 'ruin': (16, 28), 'moontree': (40, 54), 'lamppost': (10, 40), 'mushtall': (12, 16), 'rootsbig': (22, 12),
    'owlstatue': (14, 26), 'reeds': (12, 20), 'brokenpillar': (16, 18), 'grave': (12, 18), 'moonsign': (14, 16), 'eclipse': (22, 22),
    'anchor': (16, 24), 'net': (18, 10), 'ropecoil': (14, 9), 'rod': (10, 42), 'cannon': (20, 16), 'lifebuoy': (14, 14),
    'brazier': (18, 22), 'bonepile': (16, 9), 'candles': (12, 12), 'cauldron': (18, 18), 'skullpile': (16, 12), 'weaponrack': (18, 24),
    'chainwall': (12, 26), 'warbanner': (12, 26), 'anvil': (18, 14), 'banner': (20, 26), 'starstone': (16, 24), 'crystal': (18, 28),
    'shardlet': (10, 16), 'floatrock': (12, 18), 'statue': (16, 36), 'orrery': (18, 30), 'wallrune': (14, 14), 'mirror': (16, 30),
    'skull': (30, 18), 'window': (14, 22), 'crown': (20, 24),
    # лобби (20.11.2026): у этих предметов нет спрайта кода — размер задаёт эта таблица (её же копии в tiles.js и Tiles.Decor.cs → ART_SIZE)
    'sofa': (40, 24), 'armchair': (18, 20), 'teatable': (22, 14), 'cafetable': (26, 20), 'bookcase': (22, 34), 'clock': (14, 34),
    'floorlamp': (12, 30), 'monstera': (22, 30), 'catbed': (20, 14), 'globe': (14, 22), 'telescope': (18, 24), 'piano': (30, 28),
    'arcade': (18, 30), 'jukebox': (18, 28), 'aquarium': (40, 28), 'drinkvend': (20, 32), 'fridge': (16, 28), 'cooler': (12, 24),
    'dummy': (16, 26), 'trophycase': (24, 30), 'shipmodel': (26, 22), 'maptable': (26, 20), 'noticeboard': (24, 26), 'radio': (14, 18),
    'grindstone': (22, 20), 'armorstand': (16, 28), 'swordbarrel': (16, 22), 'coalpile': (20, 12), 'quench': (18, 18), 'bellows': (22, 18),
    'cratestack': (22, 24), 'sacks': (22, 18), 'potionshelf': (22, 20), 'scales': (16, 20), 'goldchest': (22, 18), 'cart': (26, 20),
    'wateringcan': (12, 10), 'wheelbarrow': (22, 14), 'beehive': (14, 18), 'bench': (26, 16), 'flowerpots': (20, 16), 'scarecrow': (18, 30),
    'saddlerack': (18, 18), 'bucket': (12, 12), 'slime': (12, 10), 'robot': (12, 14), 'sheep': (18, 14), 'sleepcat': (14, 9),
    'painting': (22, 16), 'wallclock': (14, 14), 'skywindow': (16, 20), 'poster': (16, 22), 'dragonhead': (20, 20), 'swordshield': (20, 18),
    'wallshelf': (22, 14), 'toolrack': (22, 14), 'horseshoes': (18, 10), 'herbs': (16, 18), 'worldmap': (24, 18), 'arrowsign': (18, 10),
    # лобби (26.11.2026): прежние спрайты кода — подставка героя, прилавок, полка, стойка с оружием, знамя, сено, корыто
    'pedestal': (26, 12), 'counter': (16, 22), 'shelf': (16, 30), 'rack': (16, 30), 'hay': (16, 13), 'trough': (22, 12),
    # город (27.11.2026): дома, собор, колодец, фонтан — как спрайты кода; остальное — новые предметы (копии в tiles.js и Tiles.Decor.cs → ART_SIZE)
    'house_red': (80, 76), 'house_blue': (80, 76), 'house_green': (80, 76), 'bakery': (80, 76), 'well': (28, 38), 'fountain': (64, 52), 'mstall': (40, 36), 'flowercart': (30, 24), 'signpost': (18, 30), 'mailbox': (12, 24), 'townboard': (24, 26), 'streetlamp': (12, 40), 'laundry': (40, 28), 'applecrates': (20, 20), 'flowerbarrel': (16, 20), 'wagon': (34, 24), 'stump': (18, 16), 'logpile': (22, 14), 'birdhouse': (12, 32), 'fruitstall': (40, 36), 'catstatue': (18, 28), 'rosearch': (26, 36), 'pumpkins': (26, 16), 'vegbed': (30, 18), 'church': (144, 150),
}
WALL = {'scroll', 'vines', 'moonsign', 'lifebuoy', 'chainwall', 'warbanner', 'banner', 'wallrune', 'window', 'torch',
        'painting', 'wallclock', 'skywindow', 'poster', 'dragonhead', 'swordshield', 'wallshelf', 'toolrack', 'horseshoes', 'herbs', 'worldmap', 'arrowsign'}
FLOAT = {'shardlet', 'floatrock'}   # парят: тень маленькая и ниже предмета


def key_out(rgb, bg):
    """Альфа по расстоянию до цвета фона и цвет без примеси фона на краях."""
    bgv = np.array(bg, np.float32)
    d = np.sqrt(((rgb - bgv) ** 2).sum(axis=2))
    a = np.clip((d - 60.0) / 90.0, 0.0, 1.0)
    # цвет края: убрать долю фона (rgb = a*fg + (1-a)*bg)
    safe = np.maximum(a, 0.05)[..., None]
    fg = np.clip((rgb - (1.0 - a[..., None]) * bgv) / safe, 0, 255)
    return np.where(a[..., None] > 0, fg, 0), a


def pieces(m, step=4):
    """Связные куски маски (по сетке step×step, без scipy), крупные первыми: рамка, маска внутри рамки, касается ли края."""
    h, w = m.shape
    gh, gw = (h + step - 1) // step, (w + step - 1) // step
    g = np.zeros((gh, gw), bool)
    for y in range(step):
        for x in range(step):
            sub = m[y::step, x::step]
            g[:sub.shape[0], :sub.shape[1]] |= sub
    seen = np.zeros_like(g); out = []
    for sy, sx in zip(*np.nonzero(g)):
        if seen[sy, sx]:
            continue
        stack = [(sy, sx)]; seen[sy, sx] = True; cells = []
        while stack:
            y, x = stack.pop(); cells.append((y, x))
            for ny, nx in ((y - 1, x), (y + 1, x), (y, x - 1), (y, x + 1), (y - 1, x - 1), (y - 1, x + 1), (y + 1, x - 1), (y + 1, x + 1)):
                if 0 <= ny < gh and 0 <= nx < gw and g[ny, nx] and not seen[ny, nx]:
                    seen[ny, nx] = True; stack.append((ny, nx))
        ys = [c[0] for c in cells]; xs = [c[1] for c in cells]
        y0, y1, x0, x1 = min(ys) * step, min(h, (max(ys) + 1) * step), min(xs) * step, min(w, (max(xs) + 1) * step)
        cm = np.zeros((gh, gw), bool); cm[ys, xs] = True
        full = np.repeat(np.repeat(cm, step, axis=0), step, axis=1)[:h, :w] & m
        out.append({'n': len(cells), 'y0': y0, 'y1': y1, 'x0': x0, 'x1': x1, 'mask': full[y0:y1, x0:x1],
                    'edge': y0 == 0 or x0 == 0 or y1 >= h or x1 >= w})
    out.sort(key=lambda c: -c['n'])
    return out


def cut_item(cell, bg):
    rgb = np.asarray(cell.convert('RGB'), np.float32)
    fg, a = key_out(rgb, bg)
    m = a > 0.5
    # куски соседних предметов, залезшие в клетку, касаются её края — убрать их (сам предмет — самый крупный кусок)
    for comp in pieces(m)[1:]:
        if comp['edge']:
            a[comp['y0']:comp['y1'], comp['x0']:comp['x1']][comp['mask']] = 0
    m = a > 0.5
    rows = np.where(m.sum(axis=1) > 2)[0]; cols = np.where(m.sum(axis=0) > 2)[0]
    if not len(rows) or not len(cols):
        return None
    y0, y1, x0, x1 = rows[0], rows[-1] + 1, cols[0], cols[-1] + 1
    out = np.dstack([fg, a * 255])[y0:y1, x0:x1].astype(np.uint8)
    return Image.fromarray(out, 'RGBA')


# Прилавок стоит из клеток подряд: берётся одна панель из середины нарисованного куска (края — по стыкам панелей)
# и растягивается на всю клетку, без тени и отступов — соседние клетки сходятся без шва.
TILED = {'counter'}
FLAT = {'pedestal'}   # лежит на полу под героем: во всю клетку, без тени


def place(item, typ):
    """Вписать предмет в прямоугольник спрайта кода × DECOR_K."""
    w, h = SIZES[typ]
    W, H = w * DECOR_K, h * DECOR_K
    if typ in TILED:
        x0, x1 = round(item.width / 3), round(item.width * 2 / 3)
        return _tile(item.crop((x0, 0, x1, item.height)), W, H)
    wall, flt = typ in WALL, typ in FLOAT
    pad = 0 if wall or typ in FLAT else DECOR_K * 2   # снизу — место для тени (у плоской подставки тени нет — во всю высоту)
    k = min(W / item.width, (H - pad) / item.height)
    nw, nh = max(1, round(item.width * k)), max(1, round(item.height * k))
    it = item.resize((nw, nh), Image.LANCZOS)
    canvas = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    x = (W - nw) // 2
    y = (H - nh) // 2 if wall else H - pad - nh
    if not wall and typ not in FLAT:
        sh = Image.new('RGBA', (W, H), (0, 0, 0, 0))
        sw = nw * (0.45 if flt else 0.8)
        sy = H - pad // 2 - DECOR_K * (0 if flt else 1)
        ImageDraw.Draw(sh).ellipse([W / 2 - sw / 2, sy - DECOR_K * 1.5, W / 2 + sw / 2, sy + DECOR_K * 1.5], fill=(0, 0, 0, 80))
        canvas = Image.alpha_composite(canvas, sh.filter(ImageFilter.GaussianBlur(DECOR_K * 0.8)))
        if flt:
            y -= DECOR_K * 2
    canvas.alpha_composite(it, (x, max(0, y)))
    return canvas


def _tile(strip, W, H):
    canvas = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    canvas.alpha_composite(strip.resize((W, H - DECOR_K), Image.LANCZOS), (0, 0))
    return canvas


def main():
    spec = json.load(open(SPEC, encoding='utf-8'))
    prev = sys.argv[sys.argv.index('--preview') + 1] if '--preview' in sys.argv else None
    tiles = []
    for name, s in spec['sets'].items():
        sheet = Image.open(os.path.join(ROOT, s['sheet'])).convert('RGB')
        cols, rows = s.get('grid', [4, 3])   # лист 4×3; отдельная картинка (собор) — 1×1
        cw, ch = sheet.width / cols, sheet.height / rows
        dest = s.get('out', name)   # несколько листов могут складываться в один набор (lobby1…5 → lobby)
        os.makedirs(os.path.join(OUT, dest), exist_ok=True)
        for i, typ in enumerate(s['items']):
            if typ in s.get('skip', []):
                continue
            c, r = i % cols, i // cols
            cell = sheet.crop((round(c * cw), round(r * ch), round((c + 1) * cw), round((r + 1) * ch)))
            item = cut_item(cell, s['bg'])
            if item is None:
                print('пусто:', name, typ); continue
            img = place(item, typ)
            img.save(os.path.join(OUT, dest, typ + '.png'), optimize=True)
            tiles.append((dest + '/' + typ, img))
    print('предметов:', len(tiles))
    if prev:
        cols, cell = 10, 240
        rows = (len(tiles) + cols - 1) // cols
        sheet = Image.new('RGBA', (cols * cell, rows * cell), (40, 44, 52, 255))
        for i, (_, img) in enumerate(tiles):
            t = img.copy(); t.thumbnail((cell - 16, cell - 16))
            sheet.alpha_composite(t, ((i % cols) * cell + (cell - t.width) // 2, (i // cols) * cell + cell - 8 - t.height))
        sheet.convert('RGB').save(prev)


if __name__ == '__main__':
    main()
