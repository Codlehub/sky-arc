"""Готовит спрайты питомцев: обрезает пустые поля исходных картинок из assets/sprites/pets
и сохраняет компактные WebP с прозрачностью (<id>.webp). Исходники не меняются.
Порядок файлов по имени совпадает с таблицей питомцев в едином документе."""
import glob, os
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIR = os.path.join(ROOT, 'assets', 'sprites', 'pets')
IDS = ['grove', 'moonfox', 'spark', 'droplet', 'ember', 'owl', 'moth', 'dragon']
SIZE = 192

srcs = sorted(f for f in glob.glob(os.path.join(DIR, '*.png')))
if len(srcs) != len(IDS):
    raise SystemExit('ожидалось %d картинок, найдено %d' % (len(IDS), len(srcs)))
for pid, f in zip(IDS, srcs):
    im = Image.open(f).convert('RGBA')
    # полупрозрачный мусор по краям не считается частью спрайта
    box = im.getchannel('A').point(lambda a: 255 if a > 24 else 0).getbbox()
    im = im.crop(box)
    im.thumbnail((SIZE, SIZE), Image.LANCZOS)
    out = os.path.join(DIR, pid + '.webp')
    im.save(out, 'WEBP', quality=90, method=6)
    print(pid, im.size, os.path.getsize(out) // 1024, 'KB')
