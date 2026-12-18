"""Сборка масок проходимости (nav) для карт Sky Arc 2D.

Источник: data/nav_src/<map>.json   Результат: data/nav/<map>.json + tools/_debug/nav_<map>.png

Формат источника:
{
  "cell": 4,                       # размер клетки в пикселях карты
  "start": [x, y],                 # точка входа (пиксели карты)
  "base": "nav_legacy/sakura.json",# (необяз.) старая маска, OR-объединяется
  "auto": [{"h":[0,360],"s":[0,1],"v":[0,1]}],  # (необяз.) цвета дороги в HSV
  "fill": 0.45,                    # доля пикселей клетки, чтобы считать её дорогой
  "open": 1, "close": 1,           # морфологическая чистка (итерации)
  "add":  [shape...],              # что гарантированно проходимо
  "cut":  [shape...],              # что гарантированно непроходимо
  "rooms": [{"id":"a","x":..,"y":..,"r":..}]   # комнаты/арены карты
}
shape: {"poly":[[x,y],...]} | {"line":[[x,y],...],"w":ширина} | {"circle":[x,y,r]} | {"rect":[x,y,w,h]}

Проверки (печатаются в отчёт, код выхода 1 при ошибке):
  * старт и центр каждой комнаты лежат на клетке с запасом >= PLAYER_R (герой не застрянет);
    центр комнаты автоматически притягивается к ближайшей такой клетке в пределах 0.6*r;
  * каждая комната связана со стартом по «суженной» маске (ширина прохода >= 2*PLAYER_R);
  * в каждой комнате достаточно клеток для спавна монстров (запас >= SPAWN_R).
"""
import json, sys, os
from collections import deque
from PIL import Image, ImageDraw
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
# Мир крупнее картинки карты: 1 px карты = SCALE мировых px (персонажи заметно меньше дорог и комнат).
# Радиусы задаются в мировых px и пересчитываются в px карты: PLAYER_R = PLAYER_R_WORLD / scale.
DEFAULT_SCALE = 2.5
PLAYER_R_WORLD = 9    # радиус «ног» героя (меньше клетки: любая клетка пола проходима)
SPAWN_R_WORLD = 18    # запас вокруг точки спавна монстра (элитный страж)
MIN_SPAWN_CELLS = 12


def load_json(path):
    with open(path, encoding='utf-8-sig') as f:
        return json.load(f)


def raster(shape, W, H):
    """Растеризует фигуру в булеву маску размера карты (пиксели)."""
    im = Image.new('L', (W, H), 0)
    d = ImageDraw.Draw(im)
    if 'poly' in shape:
        d.polygon([tuple(p) for p in shape['poly']], fill=255)
    elif 'line' in shape:
        pts = [tuple(p) for p in shape['line']]
        w = shape.get('w', 32)
        d.line(pts, fill=255, width=int(w))
        for x, y in pts:
            d.ellipse([x - w / 2, y - w / 2, x + w / 2, y + w / 2], fill=255)
    elif 'circle' in shape:
        x, y, r = shape['circle']
        d.ellipse([x - r, y - r, x + r, y + r], fill=255)
    elif 'rect' in shape:
        x, y, w, h = shape['rect']
        d.rectangle([x, y, x + w, y + h], fill=255)
    return np.array(im) > 127


def to_cells(mask_px, cell, thr=0.5):
    H, W = mask_px.shape
    gh, gw = H // cell, W // cell
    m = mask_px[:gh * cell, :gw * cell].reshape(gh, cell, gw, cell).mean(axis=(1, 3))
    return m >= thr


def shift(a, dy, dx, fill):
    out = np.full_like(a, fill)
    h, w = a.shape
    ys, yd = (slice(0, h - dy), slice(dy, h)) if dy >= 0 else (slice(-dy, h), slice(0, h + dy))
    xs, xd = (slice(0, w - dx), slice(dx, w)) if dx >= 0 else (slice(-dx, w), slice(0, w + dx))
    out[yd, xd] = a[ys, xs]
    return out


def erode(a, it=1):
    for _ in range(it):
        b = a.copy()
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            b &= shift(a, dy, dx, False)
        a = b
    return a


def dilate(a, it=1):
    for _ in range(it):
        b = a.copy()
        for dy, dx in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            b |= shift(a, dy, dx, False)
        a = b
    return a


def flood(walk, sx, sy):
    h, w = walk.shape
    seen = np.zeros_like(walk)
    if not walk[sy, sx]:
        return seen
    q = deque([(sx, sy)])
    seen[sy, sx] = True
    while q:
        x, y = q.popleft()
        for nx, ny in ((x + 1, y), (x - 1, y), (x, y + 1), (x, y - 1)):
            if 0 <= nx < w and 0 <= ny < h and walk[ny, nx] and not seen[ny, nx]:
                seen[ny, nx] = True
                q.append((nx, ny))
    return seen


def clearance(walk):
    """Chamfer 3-4 расстояние до ближайшей стены, в клетках. Край карты = стена."""
    h, w = walk.shape
    pad = np.zeros((h + 2, w + 2), dtype=np.int64)
    pad[1:-1, 1:-1] = np.where(walk, 10 ** 6, 0)
    p = pad.tolist()
    for y in range(1, h + 1):
        row, up = p[y], p[y - 1]
        for x in range(1, w + 1):
            if row[x]:
                row[x] = min(row[x], row[x - 1] + 3, up[x] + 3, up[x - 1] + 4, up[x + 1] + 4)
    for y in range(h, 0, -1):
        row, dn = p[y], p[y + 1]
        for x in range(w, 0, -1):
            if row[x]:
                row[x] = min(row[x], row[x + 1] + 3, dn[x] + 3, dn[x + 1] + 4, dn[x - 1] + 4)
    return np.array(p, dtype=np.float64)[1:-1, 1:-1] / 3.0


def snap(reach, cell, x, y, maxd):
    """Ближайшая к (x,y) клетка из reach в радиусе maxd (px) -> центр клетки в px или None."""
    ys, xs = np.nonzero(reach)
    if not len(xs):
        return None
    px, py = xs * cell + cell / 2, ys * cell + cell / 2
    d2 = (px - x) ** 2 + (py - y) ** 2
    i = int(np.argmin(d2))
    if d2[i] > maxd * maxd:
        return None
    return [float(px[i]), float(py[i])]


def build(name):
    src = load_json(os.path.join(ROOT, 'data', 'nav_src', name + '.json'))
    img = Image.open(os.path.join(ROOT, 'assets', 'maps', name + '.png')).convert('RGB')
    W, H = img.size
    cell = src.get('cell', 4)
    gw, gh = W // cell, H // cell
    walk = np.zeros((gh, gw), dtype=bool)

    if src.get('auto'):
        hsv = np.array(img.convert('HSV')).astype(np.float32)
        hh, ss, vv = hsv[..., 0] * 360 / 255, hsv[..., 1] / 255, hsv[..., 2] / 255
        m = np.zeros((H, W), dtype=bool)
        for r in src['auto']:
            m |= (hh >= r['h'][0]) & (hh <= r['h'][1]) & (ss >= r['s'][0]) & (ss <= r['s'][1]) & \
                 (vv >= r['v'][0]) & (vv <= r['v'][1])
        walk |= to_cells(m, cell, src.get('fill', 0.45))
        if src.get('open'):
            walk = dilate(erode(walk, src['open']), src['open'])
        if src.get('close'):
            walk = erode(dilate(walk, src['close']), src['close'])

    if src.get('base'):
        b = load_json(os.path.join(ROOT, 'data', src['base']))
        bw = np.array([[c == '1' for c in row] for row in b['walk']], dtype=bool)
        k = b['cell'] // cell
        bw = np.kron(bw, np.ones((k, k), dtype=bool))
        pw = np.zeros((gh, gw), dtype=bool)
        hh_, ww_ = min(gh, bw.shape[0]), min(gw, bw.shape[1])
        pw[:hh_, :ww_] = bw[:hh_, :ww_]
        walk |= pw

    for s in src.get('add', []):
        walk |= to_cells(raster(s, W, H), cell, 0.35)
    for s in src.get('cut', []):
        walk &= ~to_cells(raster(s, W, H), cell, 0.2)

    sx, sy = int(src['start'][0] // cell), int(src['start'][1] // cell)
    walk = flood(walk, sx, sy)

    # «Только по дорогам»: убрать краевую полосу маски (1 клетка у края) там, где дорога широкая,
    # чтобы герой держался середины пути и не заходил на траву/декор. Узкие проходы (2 клетки) не трогаем.
    if src.get('shrink', 1):
        cc = clearance(walk)
        nb = np.zeros_like(cc)
        for dy in (-1, 0, 1):
            for dx in (-1, 0, 1):
                if dy or dx:
                    nb = np.maximum(nb, shift(cc, dy, dx, 0))
        removable = walk & (cc <= 1.01) & (nb >= 1.99)
        core = walk & ~removable
        if not core[sy, sx]:
            ys_, xs_ = np.nonzero(core)
            i = int(np.argmin((xs_ - sx) ** 2 + (ys_ - sy) ** 2))
            sx, sy = int(xs_[i]), int(ys_[i])
        walk = flood(core, sx, sy)

    clr = clearance(walk) * cell  # в пикселях
    scale = src.get('scale', DEFAULT_SCALE)
    PLAYER_R = PLAYER_R_WORLD / scale
    SPAWN_R = SPAWN_R_WORLD / scale
    ok_player = clr >= PLAYER_R
    reach_player = flood(ok_player, sx, sy)
    ok_spawn = (clr >= SPAWN_R) & reach_player

    errors = []
    if not ok_player[sy, sx]:
        errors.append('старт слишком близко к стене (запас %.1fpx)' % clr[sy, sx])
    rooms_out = []
    yy, xx = np.ogrid[:gh, :gw]
    for r in src.get('rooms', []):
        c = snap(reach_player, cell, r['x'], r['y'], r['r'] * 0.6)
        if c is None:
            errors.append('комната %s: рядом с центром нет достижимой клетки' % r['id'])
            c = [r['x'], r['y']]
        inside = ((xx * cell + cell / 2 - c[0]) ** 2 + (yy * cell + cell / 2 - c[1]) ** 2) <= (r['r'] * 0.85) ** 2
        n = int((inside & ok_spawn).sum())
        if n < MIN_SPAWN_CELLS:
            errors.append('комната %s: мало мест для спавна (%d)' % (r['id'], n))
        rooms_out.append(dict(r, x=c[0], y=c[1], spawnCells=n))

    # каждая точка (NPC, кристалл, выход, сундук) должна быть достижима героем
    for k, (px, py) in src.get('points', {}).items():
        if snap(reach_player, cell, px, py, 30) is None:
            errors.append('точка %s (%d,%d): герой до неё не дойдёт' % (k, px, py))

    out = {
        'map': name, 'w': gw, 'h': gh, 'cell': cell, 'imgW': W, 'imgH': H, 'scale': scale,
        'start': src['start'],
        'rooms': rooms_out,
        'points': src.get('points', {}),
        'walk': [''.join('1' if v else '0' for v in row) for row in walk],
    }
    os.makedirs(os.path.join(ROOT, 'data', 'nav'), exist_ok=True)
    with open(os.path.join(ROOT, 'data', 'nav', name + '.json'), 'w', encoding='utf-8') as f:
        json.dump(out, f, ensure_ascii=False, separators=(',', ':'))

    # отладочная картинка: светлое = проходимо, жёлтое = узко для героя, тёмное = стена
    ov = img.copy().convert('RGBA')
    a = np.zeros((gh, gw, 4), dtype=np.uint8)
    a[walk] = (60, 255, 60, 40)
    a[walk & ~ok_player] = (255, 200, 0, 140)
    a[~walk] = (0, 0, 40, 120)
    lay = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    lay.paste(Image.fromarray(a, 'RGBA').resize((gw * cell, gh * cell), Image.NEAREST), (0, 0))
    ov = Image.alpha_composite(ov, lay)
    d = ImageDraw.Draw(ov)
    for x in range(0, W, 100):
        d.line([(x, 0), (x, H)], fill=(255, 255, 255, 90))
        d.text((x + 2, 2), str(x), fill=(255, 255, 0, 255))
    for y in range(0, H, 100):
        d.line([(0, y), (W, y)], fill=(255, 255, 255, 90))
        d.text((2, y + 2), str(y), fill=(255, 255, 0, 255))
    x, y = src['start']
    d.ellipse([x - 8, y - 8, x + 8, y + 8], outline=(255, 0, 255, 255), width=3)
    for r in rooms_out:
        d.ellipse([r['x'] - r['r'], r['y'] - r['r'], r['x'] + r['r'], r['y'] + r['r']], outline=(0, 200, 255, 255), width=2)
        d.ellipse([r['x'] - 4, r['y'] - 4, r['x'] + 4, r['y'] + 4], fill=(0, 200, 255, 255))
        d.text((r['x'] + 6, r['y'] - 6), r['id'], fill=(255, 255, 255, 255))
    for k, (px, py) in src.get('points', {}).items():
        d.rectangle([px - 5, py - 5, px + 5, py + 5], outline=(255, 80, 80, 255), width=2)
        d.text((px + 7, py - 6), k, fill=(255, 180, 180, 255))
    os.makedirs(os.path.join(ROOT, 'tools', '_debug'), exist_ok=True)
    ov.convert('RGB').save(os.path.join(ROOT, 'tools', '_debug', 'nav_%s.png' % name))

    print('[%s] клеток=%d, проходимых=%d, комнат=%d' % (name, gw * gh, int(walk.sum()), len(rooms_out)))
    for r in rooms_out:
        print('   комната %-5s (%4d,%4d) r=%d спавн-клеток %d' % (r['id'], r['x'], r['y'], r['r'], r['spawnCells']))
    for e in errors:
        print('   ОШИБКА:', e)
    return not errors


if __name__ == '__main__':
    names = sys.argv[1:] or sorted(f[:-5] for f in os.listdir(os.path.join(ROOT, 'data', 'nav_src')) if f.endswith('.json'))
    ok = all([build(n) for n in names])
    sys.exit(0 if ok else 1)
