"""Город (24.11): карта assets/maps/hub.webp и движущиеся участки assets/town/<имя>.webp (листы кадров с прозрачностью).
Кадр участка = карта + (кадр ролика − первый кадр ролика): неподвижное остаётся резким, без швов; видно только то, что движется.
  python tools/cut_town24.py  → картинки и sprites.json → townFx: [{src, x, y, w, h (доли карты), fw, fh, n, cols, fps}]"""
import glob, json, os, re, subprocess, sys
import numpy as np
from PIL import Image, ImageFilter
ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); os.chdir(ROOT)
FF = glob.glob(r'C:\Users\torej\AppData\Local\Microsoft\WinGet\Packages\Gyan*\ffmpeg*\bin\ffmpeg.exe')[0]
T = 'assets_src/hf25/town/'; PRE = 1500.0
MAP = Image.open('assets_src/hf25/s/town.png').convert('RGB'); K = MAP.width / PRE
MAP.save('assets/maps/hub.webp', quality=90, method=6)
SC, N, FPS, SKIP, FADE = 0.6, 16, 8, 10, 4
REG = json.load(open(T + 'regions.json')) + [{'name': 'fountain', 'x0': 678, 'y0': 418, 'x1': 818, 'y1': 558}]
os.makedirs('assets/town', exist_ok=True)
MAPA = np.asarray(MAP).astype(np.float32)
out = []
for r in REG:
    name = r['name']; path = T + name + '.mp4'
    if not os.path.exists(path): path = 'assets_src/hf25/v/%s.mp4' % name
    raw = subprocess.run([FF, '-v', 'error', '-i', path, '-vf', 'fps=24,scale=320:320:flags=area', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-'], capture_output=True, check=True).stdout
    v = np.frombuffer(raw, np.uint8).reshape(-1, 320, 320, 3).astype(np.float32)
    ref = v[0]
    # лучшая замыкающаяся пара: ~2 с
    need = N * 24 // FPS; best = None
    for i in range(SKIP, len(v) - need - FADE * 3):
        d = np.abs(v[i] - v[i + need]).mean()
        if best is None or d < best[0]: best = (d, i)
    i0 = best[1]; step = 24 // FPS
    fr = [v[i0 + j * step] for j in range(N)]
    for j in range(FADE):   # хвост плавно переходит в кадры до начала
        a = (j + 1) / (FADE + 1); pre = v[max(0, i0 - (FADE - j) * step)]
        fr[N - FADE + j] = fr[N - FADE + j] * (1 - a) + pre * a
    fr = np.stack(fr)
    # маска движения: размах яркости по времени
    rng = (fr.max(0) - fr.min(0)).mean(2)
    m = Image.fromarray(np.clip((rng - 24) * 8, 0, 255).astype('uint8')).filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.GaussianBlur(5))
    m = np.clip(np.asarray(m).astype(np.float32) / 255 * 1.6, 0, 1)
    yy, xx = np.mgrid[0:320, 0:320]; edge = np.minimum.reduce([xx, yy, 319 - xx, 319 - yy]) / 28.0
    m *= np.clip(edge, 0, 1)
    if name == 'pond_ne': m *= np.clip(((yy / 320 * (r['y1'] - r['y0']) + r['y0']) - 345) / 15, 0, 1)   # дым рядом — в участке кузницы
    if m.max() < 0.2: print(name, 'почти неподвижен'); continue
    ys, xs = np.nonzero(m > 0.06); bx = (xs.min() / 320, ys.min() / 320, (xs.max() + 1) / 320, (ys.max() + 1) / 320)
    W, H = r['x1'] - r['x0'], r['y1'] - r['y0']
    X0, Y0, X1, Y1 = r['x0'] + bx[0] * W, r['y0'] + bx[1] * H, r['x0'] + bx[2] * W, r['y0'] + bx[3] * H   # в единицах эскиза
    fw, fh = round((X1 - X0) * K * SC), round((Y1 - Y0) * K * SC)
    base = np.asarray(MAP.crop((round(X0 * K), round(Y0 * K), round(X1 * K), round(Y1 * K))).resize((fw, fh), Image.LANCZOS)).astype(np.float32)
    box = (bx[0] * 320, bx[1] * 320, bx[2] * 320, bx[3] * 320)
    rs = lambda a: np.stack([np.asarray(Image.fromarray(a[..., c]).resize((fw, fh), Image.BICUBIC, box=box)) for c in range(3)], 2)
    al = np.asarray(Image.fromarray(m).resize((fw, fh), Image.BILINEAR, box=box))
    cols = 4; sheet = Image.new('RGBA', (cols * (fw + 2), (N + cols - 1) // cols * (fh + 2)))
    for j in range(N):
        c = np.clip(base + rs(fr[j] - ref), 0, 255)
        sheet.paste(Image.fromarray(np.dstack([c, al * 255]).astype('uint8'), 'RGBA'), (j % cols * (fw + 2) + 1, j // cols * (fh + 2) + 1))
    sheet.save('assets/town/%s.webp' % name, quality=84, method=6, alpha_quality=80)
    out.append({'src': 'assets/town/%s.webp' % name, 'x': round(X0 / PRE, 5), 'y': round(Y0 / (MAP.height / K), 5), 'w': round((X1 - X0) / PRE, 5), 'h': round((Y1 - Y0) / (MAP.height / K), 5), 'fw': fw, 'fh': fh, 'n': N, 'cols': cols, 'fps': FPS})
    print('%-15s петля с кадра %d (скачок %.1f), %dx%d, лист %s, %.0f КБ' % (name, i0, best[0], fw, fh, sheet.size, os.path.getsize('assets/town/%s.webp' % name) / 1024))
order = {'pond_ne': 0}   # кузница — поверх
out.sort(key=lambda o: 0 if 'pond_ne' in o['src'] else 1)
p = 'data/sprites.json'; s = open(p, encoding='utf-8', newline='').read(); nl = '\r\n' if '\r\n' in s else '\n'
body = '"townFx": [' + nl + (',' + nl).join('  ' + json.dumps(o, ensure_ascii=False) for o in out) + nl + ' ]'
if '"townFx"' in s: s = re.sub(r'"townFx": \[.*?\r?\n \]', lambda m_: body, s, flags=re.S)
else: i = s.index('"icons"'); s = s[:i] + body + ',' + nl + ' ' + s[i:]
json.loads(s); open(p, 'w', encoding='utf-8', newline='').write(s)
# листва и трава отдельным слоем: рендер выводит его полосами со сдвигом — деревья и кусты качаются от ветра
FS = 2312
sm = MAP.resize((FS, round(FS * MAP.height / MAP.width)), Image.LANCZOS)
hsv = np.asarray(sm.convert('HSV')).astype(int); hh, ss, vv = hsv[..., 0] * 360 / 255, hsv[..., 1], hsv[..., 2]
green = (hh > 52) & (hh < 150) & (ss > 90) & (vv > 35) & (vv < 235)
pink = (hh > 300) & (ss > 50) & (vv > 120)
gm = Image.fromarray(((green | pink) * 255).astype('uint8'))
gm = gm.filter(ImageFilter.MedianFilter(5)).filter(ImageFilter.MaxFilter(5)).filter(ImageFilter.GaussianBlur(1.5))
o = sm.convert('RGBA'); o.putalpha(gm); o.save('assets/town/foliage.webp', quality=86, method=6, alpha_quality=80)
print('листва', o.size, os.path.getsize('assets/town/foliage.webp') // 1024, 'КБ')
print('всего %.1f МБ; распакованных %.0f МБ' % (sum(os.path.getsize(f) for f in glob.glob('assets/town/*.webp')) / 1e6, sum(np.prod(Image.open(f).size) * 4 for f in glob.glob('assets/town/*.webp')) / 1e6))
