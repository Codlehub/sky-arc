"""Мобильная сборка: копирует в отдельную папку только то, что игра реально загружает.
  python tools/build_mobile.py [папка] [--release]      по умолчанию — dist/mobile рядом с проектом
  --release — сборка для выпуска (Google Play): data/bundle.js пересобирается с build.release = true,
              «Режим тестирования» и тестовая оплата недоступны; data/systems.json в проекте не меняется.

Что НЕ попадает в сборку (в проекте остаётся, ничего не удаляется):
  * видео-исходники анимаций assets/sprites/*/*.mp4 (из них нарезаны атласы anim_*.webp) — около 1,4 ГБ;
  * нарисованные карты уровней assets/maps/*.png, кроме hub.webp (город): уровни теперь процедурные;
  * черновики и инструменты: _higgsfield_repo, _src_new, tools, unity, docs, data/nav*, data/*.json (всё уже в data/bundle.js).
Список нужных спрайтов берётся из data/sprites.json и data/anims.json — тех же данных, что упакованы в bundle.js."""
import json, os, shutil, sys
import pack_data

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ARGS = [a for a in sys.argv[1:] if not a.startswith('--')]
RELEASE = '--release' in sys.argv[1:]
OUT = os.path.abspath(ARGS[0]) if ARGS else os.path.join(os.path.dirname(ROOT), 'dist', 'mobile')


def load(p):
    with open(os.path.join(ROOT, p), encoding='utf-8-sig') as f:
        return json.load(f)


files = set()
add = lambda p: files.add(p.split('?')[0].replace('\\', '/'))
for p in ['index.html', 'manifest.webmanifest', 'data/bundle.js']:
    add(p)
for d in ['src', 'css', 'assets/fonts', 'assets/icons', 'assets/music', 'assets/licenses', 'assets/tiles', 'assets/decor', 'assets/objects', 'assets/town']:
    for base, _, names in os.walk(os.path.join(ROOT, d)):
        for n in names:
            add(os.path.relpath(os.path.join(base, n), ROOT))
# заставка: пиксельный кот с мечом (без превью ×4)
add('assets/splash/cat_sword.png'); add('assets/splash/slash.png'); add('assets/splash/title_bg.webp'); add('assets/splash/title_cat.webp')
# город — единственная нарисованная карта, которая ещё используется
add('assets/maps/hub.webp')
# спрайты: кадры по направлениям, иконки предметов, питомцы, атласы анимаций
spr = load('data/sprites.json')
for s in spr['sprites'].values():
    for f in s['frames'].values():
        add(f['src'])
for src in spr.get('icons', {}).values():
    add(src)
for n in os.listdir(os.path.join(ROOT, 'assets', 'sprites', 'pets')):
    if n.endswith('.webp'):
        add('assets/sprites/pets/' + n)
for a in load('data/anims.json').values():
    if isinstance(a, dict):
        for src in a.get('src', []):
            add(src)

missing = [p for p in sorted(files) if not os.path.exists(os.path.join(ROOT, p))]
if os.path.exists(OUT):
    shutil.rmtree(OUT)
total = 0
for p in sorted(files):
    src = os.path.join(ROOT, p)
    if not os.path.exists(src):
        continue
    dst = os.path.join(OUT, p)
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    shutil.copy2(src, dst)
    total += os.path.getsize(src)


# выпуск: свой бандл с build.release = true поверх скопированного
if RELEASE and pack_data.main(['--release', '--out', os.path.join(OUT, 'data', 'bundle.js')]):
    sys.exit('ошибки в данных — сборка выпуска остановлена')


def dir_size(d):
    return sum(os.path.getsize(os.path.join(b, n)) for b, _, ns in os.walk(d) for n in ns)


full = sum(dir_size(os.path.join(ROOT, d)) for d in ['assets', 'src', 'css', 'data']) + os.path.getsize(os.path.join(ROOT, 'index.html'))
print('сборка:', OUT, '(выпуск: build.release = true)' if RELEASE else '(разработка: build.release из data/systems.json)')
print('файлов: %d, размер: %.1f МБ (игра в проекте с исходниками ассетов: %.1f МБ)' % (len(files) - len(missing), total / 1e6, full / 1e6))
if missing:
    print('нет файлов (%d):' % len(missing), ', '.join(missing[:10]))
