"""Собирает содержимое Unity-версии игры в проект Unity (папка Assets/SkyArc):
  python tools/unity_sync.py <папка проекта Unity> [--no-assets] [--release]
  --release — сборка для выпуска: build.release = true (без тестовых денег и тестовой оплаты)

  unity/Assets/Scripts  → Assets/SkyArc/Scripts            (код: ядро, слой рисования, рендер, запуск в Unity)
  unity/Assets/SkyArc   → Assets/SkyArc                    (шейдеры, шрифты, сцена)
  data/*.json, i18n, nav → Assets/SkyArc/Resources/SkyArc/Data
  assets/sprites, icons, tiles, decor, objects, town, maps/hub.webp, splash, music → Assets/SkyArc/Resources/SkyArc/…  (WebP переводится в PNG: Unity его не читает)

Файлы .meta в проекте Unity не трогаются (в них идентификаторы ассетов); лишние файлы удаляются вместе со своими .meta.
Исходники игры не меняются."""
import json, os, shutil, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
args = [a for a in sys.argv[1:] if not a.startswith('--')]
if not args:
    sys.exit(__doc__)
PROJ = os.path.abspath(args[0])
NO_ASSETS = '--no-assets' in sys.argv
DST = os.path.join(PROJ, 'Assets', 'SkyArc')
RES = os.path.join(DST, 'Resources', 'SkyArc')
stats = {'copied': 0, 'converted': 0, 'removed': 0, 'same': 0}


def newer(src, dst):
    return not os.path.exists(dst) or os.path.getmtime(src) > os.path.getmtime(dst) + 1e-6 or os.path.getsize(src) != os.path.getsize(dst)


def copy(src, dst):
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    if newer(src, dst):
        shutil.copy2(src, dst); stats['copied'] += 1
    else:
        stats['same'] += 1


def to_png(src, dst):
    """WebP → PNG без потерь (пересобирается только если исходник новее)."""
    os.makedirs(os.path.dirname(dst), exist_ok=True)
    if os.path.exists(dst) and os.path.getmtime(dst) >= os.path.getmtime(src):
        stats['same'] += 1; return
    from PIL import Image
    im = Image.open(src)
    im.convert('RGBA').save(dst, 'PNG', optimize=False, compress_level=6)
    stats['converted'] += 1


def mirror(src_dir, dst_dir, keep=lambda rel: True, protect=()):
    """Копирует дерево; в приёмнике удаляет файлы, которых нет в источнике (кроме .meta живых файлов и защищённых папок)."""
    wanted = set()
    for base, _, names in os.walk(src_dir):
        for n in names:
            rel = os.path.relpath(os.path.join(base, n), src_dir)
            if n.endswith('.meta') or not keep(rel.replace(os.sep, '/')):
                continue
            wanted.add(rel)
            copy(os.path.join(base, n), os.path.join(dst_dir, rel))
    prune(dst_dir, wanted, protect)


def prune(dst_dir, wanted, protect=()):
    if not os.path.isdir(dst_dir):
        return
    for base, dirs, names in os.walk(dst_dir, topdown=False):
        relbase = os.path.relpath(base, dst_dir).replace(os.sep, '/')
        if any(relbase == p or relbase.startswith(p + '/') for p in protect):
            continue
        for n in names:
            if n.endswith('.meta'):
                continue
            rel = os.path.relpath(os.path.join(base, n), dst_dir)
            if rel not in wanted:
                os.remove(os.path.join(base, n)); stats['removed'] += 1
                if os.path.exists(os.path.join(base, n) + '.meta'):
                    os.remove(os.path.join(base, n) + '.meta')
        # пустая папка — вместе с её .meta
        if base != dst_dir and not [x for x in os.listdir(base)]:
            os.rmdir(base)
            if os.path.exists(base + '.meta'):
                os.remove(base + '.meta')


def load(p):
    with open(os.path.join(ROOT, p), encoding='utf-8-sig') as f:
        return json.load(f)


# ---------- код и готовые ресурсы ----------
SKIP = [a.split('=', 1)[1].split(',') for a in sys.argv[1:] if a.startswith('--skip=')]
SKIP = SKIP[0] if SKIP else []   # --skip=Core,Render — не копировать эти папки кода (пока они в работе)
mirror(os.path.join(ROOT, 'unity', 'Assets', 'Scripts'), os.path.join(DST, 'Scripts'), keep=lambda rel: rel.split('/')[0] not in SKIP, protect=SKIP)
src_extra = os.path.join(ROOT, 'unity', 'Assets', 'SkyArc')
for base, _, names in os.walk(src_extra):
    for n in names:
        if not n.endswith('.meta'):
            rel = os.path.relpath(os.path.join(base, n), src_extra)
            copy(os.path.join(base, n), os.path.join(DST, rel))

# ---------- данные ----------
wanted = set()
for n in sorted(os.listdir(os.path.join(ROOT, 'data'))):
    if n.endswith('.json'):
        copy(os.path.join(ROOT, 'data', n), os.path.join(RES, 'Data', n)); wanted.add(n)
        if n == 'systems.json' and '--release' in sys.argv:
            p = os.path.join(RES, 'Data', n)
            s = open(p, encoding='utf-8', newline='').read()
            assert s.count('"release": false') == 1
            open(p, 'w', encoding='utf-8', newline='').write(s.replace('"release": false', '"release": true'))
for sub in ('i18n', 'nav'):
    d = os.path.join(ROOT, 'data', sub)
    for n in sorted(os.listdir(d)):
        if n.endswith('.json') and n != 'keys.json':
            copy(os.path.join(d, n), os.path.join(RES, 'Data', sub, n)); wanted.add(os.path.join(sub, n))
prune(os.path.join(RES, 'Data'), wanted)

# ---------- тексты лицензий (окно «Лицензии» в настройках) ----------
wanted = set()
for d, pat in (('assets/fonts', 'OFL-'), ('assets/licenses', '')):
    for n in sorted(os.listdir(os.path.join(ROOT, d))):
        if n.endswith('.txt') and n.startswith(pat):
            copy(os.path.join(ROOT, d, n), os.path.join(RES, 'licenses', n)); wanted.add(n)
prune(os.path.join(RES, 'licenses'), wanted)

# ---------- картинки и музыка ----------
if not NO_ASSETS:
    files = set()
    add = lambda p: files.add(p.split('?')[0].replace('\\', '/'))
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
    add('assets/maps/hub.webp'); add('assets/splash/cat_sword.png'); add('assets/splash/slash.png'); add('assets/splash/title_bg.webp'); add('assets/splash/title_cat.webp')
    for d in ('icons', 'music', 'tiles', 'decor', 'objects', 'town'):
        for base, _, names in os.walk(os.path.join(ROOT, 'assets', d)):
            for n in names:
                add(os.path.relpath(os.path.join(base, n), ROOT))
    wanted = {'sprites': set(), 'icons': set(), 'tiles': set(), 'decor': set(), 'objects': set(), 'town': set(), 'maps': set(), 'splash': set(), 'music': set()}
    missing = []
    for p in sorted(files):
        src = os.path.join(ROOT, p)
        if not os.path.exists(src):
            missing.append(p); continue
        rel = p[len('assets/'):]
        top = rel.split('/')[0]
        if rel.lower().endswith('.webp'):
            rel = rel[:-5] + '.png'
            to_png(src, os.path.join(RES, rel))
        else:
            copy(src, os.path.join(RES, rel))
        if top in wanted:
            wanted[top].add(os.path.relpath(os.path.join(RES, rel), os.path.join(RES, top)))
    for top, w in wanted.items():
        prune(os.path.join(RES, top), w)
    if missing:
        print('нет файлов (%d):' % len(missing), ', '.join(missing[:10]))

size = sum(os.path.getsize(os.path.join(b, n)) for b, _, ns in os.walk(DST) for n in ns if not n.endswith('.meta'))
print('Assets/SkyArc: %.1f МБ; скопировано %d, переведено из WebP %d, без изменений %d, удалено %d' % (size / 1e6, stats['copied'], stats['converted'], stats['same'], stats['removed']))
