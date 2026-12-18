"""Разметка карт с явно нарисованными дорогами: маска берётся из цвета дороги, комнаты — самые широкие площадки.
Запуск: python tools/auto_nav.py sak1 sak2 ...   Результат: data/nav_src/<карта>.json (дальше — tools/build_nav.py)
Параметры карты можно уточнить в AUTO ниже: цвет дороги, минимальный радиус площадки."""
import json, os, sys, colorsys
import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CELL = 4
# светлый камень дороги: низкая насыщенность, высокая яркость
ROAD = [{"h": [12, 62], "s": [0.03, 0.34], "v": [0.66, 1.0]}, {"h": [0, 360], "s": [0, 0.1], "v": [0.74, 1.0]}]
MIN_ROOM_R = 36     # радиус площадки в пикселях карты
OPEN, CLOSE = 1, 5  # чистка маски в клетках
# перемычки там, где ворота рисунком прерывают дорогу: x1, y1, x2, y2, ширина (пиксели карты)
BRIDGES = {
    "sak1": [(512, 520, 512, 595, 64), (512, 900, 512, 985, 64), (512, 1355, 512, 1445, 64)],
    "sak2": [(675, 955, 745, 950, 48), (320, 770, 412, 770, 56), (250, 1350, 345, 1290, 48), (190, 1410, 150, 1465, 48)],
    "sak3": [(512, 470, 512, 625, 60)],
    "sak5": [(222, 860, 226, 1000, 60)],
    "lun1": [(512, 1355, 512, 1445, 64)],
    "lun2": [(320, 770, 412, 770, 56)],
    "lun5": [(498, 1300, 498, 1405, 64)],
}
# площадки-кольца с прудом в середине: узор не заливается
KEEP = {"sak1": ["p4"], "sak5": ["p1"], "lun1": ["p4"], "lun5": ["p1"]}
CUTS = {"sak1": [(512, 880, 26)]}
# комнаты каждой карты: id, x, y, радиус (пиксели карты); последняя — арена босса
AUTO = {
    "sak1": [("p1", 512, 1218, 100), ("p2", 175, 938, 100), ("p3", 849, 938, 100), ("p4", 512, 836, 120), ("A", 512, 229, 150)],
    "sak2": [("p1", 221, 1369, 85), ("p2", 808, 943, 105), ("p3", 243, 768, 105), ("A", 512, 229, 150)],
    "sak3": [("p1", 512, 876, 80), ("p2", 175, 728, 95), ("p3", 849, 728, 95), ("p4", 512, 687, 75), ("A", 512, 229, 165)],
    "sak4": [("p1", 499, 768, 100), ("p2", 229, 930, 85), ("p3", 795, 930, 85), ("p4", 229, 647, 85), ("p5", 795, 647, 85), ("A", 499, 216, 160)],
    "lun1": [("p1", 512, 1226, 100), ("p2", 175, 943, 100), ("p3", 849, 943, 100), ("p4", 512, 836, 120), ("A", 512, 243, 150)],
    "lun2": [("p1", 221, 1374, 85), ("p2", 808, 943, 105), ("p3", 256, 768, 105), ("A", 512, 237, 150)],
    "lun3": [("p1", 507, 889, 85), ("p2", 167, 755, 95), ("p3", 849, 755, 95), ("A", 512, 229, 165)],
    "lun4": [("p1", 504, 768, 100), ("p2", 232, 943, 85), ("p3", 787, 943, 85), ("p4", 232, 660, 85), ("p5", 787, 660, 85), ("A", 504, 270, 150)],
    "lun5": [("p1", 499, 795, 115), ("p2", 224, 1065, 85), ("p3", 790, 1065, 85), ("p4", 156, 552, 85), ("p5", 862, 552, 85), ("A", 499, 243, 165)],
    "sak5": [("p1", 512, 795, 115), ("p2", 234, 1065, 85), ("p3", 795, 1065, 85), ("p4", 162, 552, 85), ("p5", 889, 552, 85), ("A", 517, 229, 165)],
}


def rgb_hsv(a):
    r, g, b = a[..., 0] / 255., a[..., 1] / 255., a[..., 2] / 255.
    mx, mn = a.max(-1) / 255., a.min(-1) / 255.
    d = mx - mn + 1e-9
    h = np.zeros_like(mx)
    h = np.where(mx == r, (g - b) / d % 6, h)
    h = np.where(mx == g, (b - r) / d + 2, h)
    h = np.where(mx == b, (r - g) / d + 4, h)
    return h * 60, np.where(mx > 0, d / (mx + 1e-9), 0), mx


def road_mask(img):
    h, s, v = rgb_hsv(np.asarray(img).astype(float))
    m = np.zeros(h.shape, bool)
    for r in ROAD:
        m |= (h >= r['h'][0]) & (h <= r['h'][1]) & (s >= r['s'][0]) & (s <= r['s'][1]) & (v >= r['v'][0]) & (v <= r['v'][1])
    return m


def step4(a, full):
    n = np.pad(a, 1, constant_values=not full)
    return n[1:-1, :-2], n[1:-1, 2:], n[:-2, 1:-1], n[2:, 1:-1]


def grow(a, it):
    for _ in range(it):
        l, r, u, d = step4(a, True)
        a = a | l | r | u | d
    return a


def shrink(a, it):
    for _ in range(it):
        l, r, u, d = step4(a, False)
        a = a & l & r & u & d
    return a


def main_component(m):
    from collections import deque
    h, w = m.shape
    lab = np.zeros(m.shape, int); best = (0, 0); cur = 0
    for y in range(h):
        for x in range(w):
            if m[y, x] and not lab[y, x]:
                cur += 1; n = 0; q = deque([(x, y)]); lab[y, x] = cur
                while q:
                    a, b = q.popleft(); n += 1
                    for c, d in ((a + 1, b), (a - 1, b), (a, b + 1), (a, b - 1)):
                        if 0 <= c < w and 0 <= d < h and m[d, c] and not lab[d, c]:
                            lab[d, c] = cur; q.append((c, d))
                if n > best[1]: best = (cur, n)
    return lab == best[0]


def fill_list(m, limit=420):
    """Клетки закрытых дыр площадью не больше limit."""
    from collections import deque
    h, w = m.shape
    seen = np.zeros(m.shape, bool)
    out = []
    for y in range(h):
        for x in range(w):
            if m[y, x] or seen[y, x]: continue
            q = deque([(x, y)]); seen[y, x] = True; comp = []; edge = False
            while q:
                a, b = q.popleft(); comp.append((a, b))
                if a in (0, w - 1) or b in (0, h - 1): edge = True
                for c, d in ((a + 1, b), (a - 1, b), (a, b + 1), (a, b - 1)):
                    if 0 <= c < w and 0 <= d < h and not m[d, c] and not seen[d, c]:
                        seen[d, c] = True; q.append((c, d))
            if not edge and len(comp) <= limit: out += comp
    return out


def dist_transform(m):
    """Евклидово расстояние до ближайшей непроходимой клетки (двойной проход)."""
    h, w = m.shape
    INF = 1e9
    d = np.where(m, INF, 0.0)
    for y in range(h):
        for x in range(w):
            if d[y, x]:
                v = d[y, x]
                for dx, dy, c in ((-1, 0, 1), (0, -1, 1), (-1, -1, 1.414), (1, -1, 1.414)):
                    a, b = x + dx, y + dy
                    v = min(v, (d[b, a] if 0 <= a < w and 0 <= b < h else 0) + c)
                d[y, x] = v
    for y in range(h - 1, -1, -1):
        for x in range(w - 1, -1, -1):
            if d[y, x]:
                v = d[y, x]
                for dx, dy, c in ((1, 0, 1), (0, 1, 1), (1, 1, 1.414), (-1, 1, 1.414)):
                    a, b = x + dx, y + dy
                    v = min(v, (d[b, a] if 0 <= a < w and 0 <= b < h else 0) + c)
                d[y, x] = v
    return d


def process(name):
    img = Image.open(os.path.join(ROOT, 'assets', 'maps', name + '.png')).convert('RGB')
    W, H = img.size
    raw = road_mask(img)
    # чистка: сглаживание по окну отбрасывает отдельные цветы и лепестки, закрывает узоры на плитах
    gw, gh = W // CELL, H // CELL
    frac = raw[:gh * CELL, :gw * CELL].reshape(gh, CELL, gw, CELL).mean(axis=(1, 3))
    m = frac >= 0.42
    m = grow(shrink(m, OPEN), OPEN)
    m = shrink(grow(m, CLOSE), CLOSE)   # ворота и фонари на дороге не разрывают её
    # ворота перекрывают рисунок дороги: перемычки заданы вручную
    from PIL import ImageDraw
    bridges = BRIDGES.get(name, [])
    if bridges:
        pad = Image.new('L', (gw, gh), 0); dr = ImageDraw.Draw(pad)
        for (x1, y1, x2, y2, w) in bridges:
            dr.line([(x1 / CELL, y1 / CELL), (x2 / CELL, y2 / CELL)], fill=255, width=max(1, int(w / CELL)))
        m = m | (np.array(pad) > 127)
    # узор в центре площадок перекрывает плиты: центр всегда проходим
    pad2 = Image.new('L', (gw, gh), 0); dr2 = ImageDraw.Draw(pad2)
    centers = [r for r in AUTO[name] if r[0] not in KEEP.get(name, [])]
    for rid, x, y, r in centers:
        R0 = r * 0.55 / CELL
        dr2.ellipse([x / CELL - R0, y / CELL - R0, x / CELL + R0, y / CELL + R0], fill=255)
    m = m | (np.array(pad2) > 127)
    for x, y, r in CUTS.get(name, []):
        yy, xx = np.ogrid[:gh, :gw]
        m &= (xx - x / CELL) ** 2 + (yy - y / CELL) ** 2 > (r / CELL) ** 2
    full = m.copy()
    m = main_component(m)
    # узоры на плитах площадок — небольшие закрытые дыры, заливаем их; пруды внутри колец остаются
    holes = fill_list(m)
    for hx, hy in holes: m[hy, hx] = True
    d = dist_transform(m)
    if os.environ.get('NAVDBG'):
        o = np.asarray(img).astype(float)[:gh * CELL, :gw * CELL].copy()
        kw = np.kron(m, np.ones((CELL, CELL), bool)); kf = np.kron(full & ~m, np.ones((CELL, CELL), bool))
        o[~(kw | kf)] *= .45; o[kw] = o[kw] * .6 + np.array([60, 255, 60]) * .4; o[kf] = o[kf] * .5 + np.array([255, 60, 60]) * .5
        Image.fromarray(o.astype('uint8')).save(os.path.join(os.environ['NAVDBG'], name + '.png'))
    # площадки размечены вручную по картинке; центр притягивается к самому широкому месту рядом
    rooms = []
    for rid, x, y, r in AUTO[name]:
        cx, cy = x // CELL, y // CELL
        R = 3
        win = d[max(0, cy - R):cy + R + 1, max(0, cx - R):cx + R + 1]
        wy, wx = np.unravel_index(int(np.argmax(win)), win.shape)
        rooms.append({"id": rid, "x": (max(0, cx - R) + int(wx)) * CELL + CELL // 2, "y": (max(0, cy - R) + int(wy)) * CELL + CELL // 2, "r": r})
    arena = rooms[-1]
    # вход — нижний край дороги с запасом до стен
    ys, xs = np.nonzero((d >= 4) & (np.arange(d.shape[0])[:, None] < d.shape[0] - 14))
    y0 = ys.max()
    xs0 = xs[ys == y0]
    start = [int(np.median(xs0)) * CELL + CELL // 2, int(y0) * CELL + CELL // 2]
    # маска передаётся готовыми клетками: узоры на площадках закрываются кругами комнат
    circles = [{"circle": [x, y, int(r * 0.55)]} for rid, x, y, r in centers]
    cut = [{"circle": list(c)} for c in CUTS.get(name, [])]
    add = circles + [{"line": [[b[0], b[1]], [b[2], b[3]]], "w": b[4]} for b in bridges] + [{"rect": [hx * CELL, hy * CELL, CELL - 1, CELL - 1]} for hx, hy in holes]
    src = {"cell": CELL, "start": start, "auto": ROAD, "fill": 0.42, "open": OPEN, "close": CLOSE, "add": add, "cut": cut, "rooms": rooms, "points": {"exit": [arena["x"], arena["y"]]}}
    with open(os.path.join(ROOT, 'data', 'nav_src', name + '.json'), 'w', encoding='utf-8') as f:
        json.dump(src, f, ensure_ascii=False)
    print(name, img.size, 'комнат', len(rooms), [(r['id'], r['x'], r['y'], r['r']) for r in rooms], 'старт', start)


for n in sys.argv[1:]:
    process(n)
