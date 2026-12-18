"""Упаковывает data/*.json и data/nav/*.json в data/bundle.js (window.SKY_DATA = {...}),
чтобы игра открывалась двойным кликом по index.html без сервера (file:// не даёт fetch JSON).
Маски проходимости сжимаются в RLE (длины серий, начиная с «0»).
Также проверяет ссылки уровней на комнаты карт, боссов и врагов.
  python tools/pack_data.py                    data/bundle.js как есть (build.release из data/systems.json)
  python tools/pack_data.py --release [--out файл]   бандл выпуска: build.release = true — без «Режима тестирования»
                                               и тестовой оплаты; data/systems.json не меняется (так собирает build_mobile.py --release)"""
import json, os, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA = os.path.join(ROOT, 'data')


def load(p):
    with open(p, encoding='utf-8-sig') as f:
        return json.load(f)


def rle(row):
    runs, cur, n = [], '0', 0
    for c in row:
        if c == cur:
            n += 1
        else:
            runs.append(n); cur = c; n = 1
    runs.append(n)
    return runs


def main(argv=()):
    release = '--release' in argv
    dst = os.path.abspath(argv[argv.index('--out') + 1]) if '--out' in argv else os.path.join(DATA, 'bundle.js')
    out = {}
    for name in ('heroes', 'skills', 'items', 'elements', 'enemies', 'bosses', 'levels', 'sprites', 'systems'):
        out[name] = load(os.path.join(DATA, name + '.json'))
    # покадровые анимации из видео (tools/cut_anims.py); файла может не быть
    animsPath = os.path.join(DATA, 'anims.json')
    out['anims'] = load(animsPath) if os.path.exists(animsPath) else {}
    out['nav'] = {}
    for f in sorted(os.listdir(os.path.join(DATA, 'nav'))):
        if not f.endswith('.json'):
            continue
        n = load(os.path.join(DATA, 'nav', f))
        n['walkRLE'] = [rle(r) for r in n.pop('walk')]
        out['nav'][n['map']] = n

    # переводы: data/i18n/<язык>.json
    out['i18n'] = {}
    for lang in ('en', 'kk'):
        p = os.path.join(DATA, 'i18n', lang + '.json')
        if os.path.exists(p):
            out['i18n'][lang] = load(p)

    # лицензии сторонних шрифтов и библиотек (assets/fonts/OFL-*.txt, assets/licenses/*.txt) — для окна «Лицензии»
    out['licenses'] = {}
    for d in ('assets/fonts', 'assets/licenses'):
        folder = os.path.join(ROOT, *d.split('/'))
        for f in sorted(os.listdir(folder)) if os.path.isdir(folder) else []:
            if f.endswith('.txt'):
                with open(os.path.join(folder, f), encoding='utf-8') as fh:
                    out['licenses'][f[:-4]] = fh.read()

    # проверки целостности
    errors = []
    for fl in out['levels']['floors']:
        for L in fl['levels']:
            nav = out['nav'].get(L['map'])
            if not nav:
                errors.append('%s: нет карты %s' % (L['id'], L['map'])); continue
            ids = {r['id'] for r in nav['rooms']}
            for r in L['rooms'] + [L['boss']['room']]:
                if r not in ids:
                    errors.append('%s: комнаты %s нет на карте %s' % (L['id'], r, L['map']))
            if isinstance(L.get('start'), str) and L['start'] not in ids and L['start'] not in nav.get('points', {}):
                errors.append('%s: старт %s не найден' % (L['id'], L['start']))
            if L['boss']['id'] not in out['bosses']['list']:
                errors.append('%s: нет босса %s' % (L['id'], L['boss']['id']))
            for e in L['enemies'] + ([L['elite']] if L.get('elite') else []):
                if e not in out['enemies']['list']:
                    errors.append('%s: нет врага %s' % (L['id'], e))
            for k in ('relic', 'drop'):
                if L['boss'].get(k) and L['boss'][k] not in out['items']['weapons'] and L['boss'][k] not in out['items']['materials']:
                    errors.append('%s: нет предмета %s' % (L['id'], L['boss'][k]))
    for need in ('OFL-Montserrat', 'OFL-PixelifySans', 'OFL-PressStart2P', 'MIT-Capacitor', 'MPL-2.0', 'Apache-2.0', 'THIRD-PARTY'):
        if need not in out['licenses']:
            errors.append('нет файла лицензии %s.txt' % need)
    for b in out['bosses']['list'].values():
        if b['sprite'] not in out['sprites']['sprites']:
            errors.append('нет спрайта %s' % b['sprite'])
    for e in out['enemies']['list'].values():
        if e['sprite'] not in out['sprites']['sprites']:
            errors.append('нет спрайта %s' % e['sprite'])

    if release:
        out['systems']['build'] = dict(out['systems'].get('build') or {}, release=True)

    js = 'window.SKY_DATA = ' + json.dumps(out, ensure_ascii=False, separators=(',', ':')) + ';\n'
    with open(dst, 'w', encoding='utf-8') as f:
        f.write(js)
    print('%s: %.1f KB%s' % (os.path.relpath(dst, ROOT) if dst.startswith(ROOT) else dst, len(js.encode('utf-8')) / 1024, ' (выпуск)' if release else ''))
    for e in errors:
        print('ОШИБКА:', e)
    return 1 if errors else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
