# Копирует игру в репозиторий Higgsfield (_higgsfield_repo/app/public) для деплоя на sky-arc-2d.higgsfield.app.
# Карты сжимаются в WebP, путь к картам в assets.js переписывается на .webp. Исходники проекта не меняются.
import os, re, shutil, sys
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
APP = os.path.join(ROOT, '_higgsfield_repo', 'app')
PUB = os.path.join(APP, 'public')

if not os.path.isdir(APP):
    sys.exit('нет _higgsfield_repo/app — сначала клонируйте репозиторий игры')

# public/ целиком принадлежит игре: шаблонные index.html/client.js заменяются
if os.path.isdir(PUB):
    shutil.rmtree(PUB)
os.makedirs(PUB)

# исходные видео и большие PNG питомцев в игре не нужны
skip = shutil.ignore_patterns('*.mp4', 'Изображение*.png')
for d in ('css', 'src', os.path.join('assets', 'sprites'), os.path.join('assets', 'icons'), os.path.join('assets', 'music')):
    shutil.copytree(os.path.join(ROOT, d), os.path.join(PUB, d), ignore=skip)
os.makedirs(os.path.join(PUB, 'data'))
shutil.copy2(os.path.join(ROOT, 'data', 'bundle.js'), os.path.join(PUB, 'data', 'bundle.js'))

maps_out = os.path.join(PUB, 'assets', 'maps')
os.makedirs(maps_out)
src_total = out_total = 0
for f in sorted(os.listdir(os.path.join(ROOT, 'assets', 'maps'))):
    if not f.lower().endswith('.png'):
        continue
    src = os.path.join(ROOT, 'assets', 'maps', f)
    dst = os.path.join(maps_out, f[:-4] + '.webp')
    Image.open(src).convert('RGB').save(dst, 'WEBP', quality=86, method=6)
    src_total += os.path.getsize(src)
    out_total += os.path.getsize(dst)
print('карты: %.1f МБ PNG -> %.1f МБ WebP' % (src_total / 2**20, out_total / 2**20))

assets_js = os.path.join(PUB, 'src', 'render', 'assets.js')
s = open(assets_js, encoding='utf-8').read()
s2 = s.replace("'assets/maps/' + name + '.png'", "'assets/maps/' + name + '.webp'")
if s2 == s:
    sys.exit('не найден путь карт в assets.js')
open(assets_js, 'w', encoding='utf-8', newline='\n').write(s2)

html = open(os.path.join(ROOT, 'index.html'), encoding='utf-8').read()
og = ('<meta name="description" content="Кооперативная action RPG: хаб, кристалл и данжи с комнатами, стражами и боссами. 10 героев, 12 стихий, 25 уровней.">\n'
      '<meta property="og:title" content="Sky Arc 2D">\n'
      '<meta property="og:description" content="Кооперативная action RPG: хаб, кристалл и данжи с комнатами, стражами и боссами. 10 героев, 12 стихий, 25 уровней.">\n')
if 'og:title' not in html:
    html = html.replace('<title>Sky Arc 2D</title>\n', '<title>Sky Arc 2D</title>\n' + og)
open(os.path.join(PUB, 'index.html'), 'w', encoding='utf-8', newline='\n').write(html)

# единый документ игры едет вместе с кодом (не публикуется — лежит вне public/)
design = os.path.join(APP, 'design')
os.makedirs(design, exist_ok=True)
for f in ('Sky Arc 2D — единый документ игры.md', 'Логика игры — текущая документация.md'):
    shutil.copy2(os.path.join(ROOT, 'docs', f), os.path.join(design, f))

n = sum(len(fs) for _, _, fs in os.walk(PUB))
size = sum(os.path.getsize(os.path.join(p, f)) for p, _, fs in os.walk(PUB) for f in fs)
print('public/: %d файлов, %.1f МБ' % (n, size / 2**20))
