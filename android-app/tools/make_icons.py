"""Иконки и заставка Android-приложения из иконки игры ../SkyArcOnline2D/assets/icons/app-512.png.
  python tools/make_icons.py      (или npm run icons) — после замены app-512.png

Пишет в android/app/src/main/res:
  mipmap-*/ic_launcher.png, ic_launcher_round.png  — для Android 7 (квадрат со скруглением и круг);
  mipmap-*/ic_launcher_foreground.png               — адаптивная иконка (Android 8+): картинка занимает
      центральные 72 dp из 108 dp, чтобы маска лаунчера (круг, капля, квадрат) не срезала кота;
      полосы фона продолжены до краёв — их видно при анимации иконки;
  values/ic_launcher_background.xml                 — цвет подложки адаптивной иконки;
  drawable*/splash.png                              — заставка: иконка по центру на цвете игры #241f52.
Нужен Pillow (pip install pillow)."""
import os
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(os.path.dirname(HERE), 'SkyArcOnline2D', 'assets', 'icons', 'app-512.png')
RES = os.path.join(HERE, 'android', 'app', 'src', 'main', 'res')
BG = (0x24, 0x1f, 0x52)
DENSITY = {'mdpi': 1, 'hdpi': 1.5, 'xhdpi': 2, 'xxhdpi': 3, 'xxxhdpi': 4}

src = Image.open(SRC).convert('RGBA')


def save(img, *parts):
    path = os.path.join(RES, *parts)
    os.makedirs(os.path.dirname(path), exist_ok=True)
    img.save(path, optimize=True)


def masked(img, radius):
    """Скруглённые углы (radius в долях стороны; 0.5 — круг)."""
    n = img.size[0]
    m = Image.new('L', (n * 4, n * 4), 0)
    ImageDraw.Draw(m).rounded_rectangle((0, 0, n * 4 - 1, n * 4 - 1), radius=int(n * 4 * radius), fill=255)
    out = img.copy()
    out.putalpha(m.resize((n, n), Image.LANCZOS))
    return out


def adaptive(n):
    """Слой 108 dp: картинка в центральных 72 dp, каждая строка продолжена её крайним цветом."""
    inner = round(n * 72 / 108)
    pic = src.resize((inner, inner), Image.LANCZOS)
    off = (n - inner) // 2
    canvas = Image.new('RGBA', (n, n))
    px, cp = pic.load(), canvas.load()
    for y in range(n):
        sy = min(inner - 1, max(0, y - off))
        left, right = px[0, sy], px[inner - 1, sy]
        for x in range(n):
            cp[x, y] = left if x < n // 2 else right
    canvas.paste(pic, (off, off))
    return canvas


for name, k in DENSITY.items():
    legacy = src.resize((round(48 * k), round(48 * k)), Image.LANCZOS)
    save(masked(legacy, 0.16), 'mipmap-' + name, 'ic_launcher.png')
    save(masked(legacy, 0.5), 'mipmap-' + name, 'ic_launcher_round.png')
    save(adaptive(round(108 * k)), 'mipmap-' + name, 'ic_launcher_foreground.png')

top = src.getpixel((src.size[0] // 2, 0))
with open(os.path.join(RES, 'values', 'ic_launcher_background.xml'), 'w', encoding='utf-8') as f:
    f.write('<?xml version="1.0" encoding="utf-8"?>\n<resources>\n'
            '    <color name="ic_launcher_background">#%02X%02X%02X</color>\n</resources>\n' % top[:3])

# заставка: те же размеры, что у шаблона Capacitor
for d in sorted(os.listdir(RES)):
    p = os.path.join(RES, d, 'splash.png')
    if not os.path.exists(p):
        continue
    w, h = Image.open(p).size
    s = round(min(w, h) * 0.42)
    img = Image.new('RGB', (w, h), BG)
    icon = masked(src.resize((s, s), Image.LANCZOS), 0.16)
    img.paste(icon, ((w - s) // 2, (h - s) // 2), icon)
    img.save(p, optimize=True)
print('иконки и заставка обновлены:', RES)
