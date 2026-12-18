"""Языки игры. Исходный язык — русский: ключ перевода равен русской строке.
  python tools/i18n_tool.py mark   обернуть русские строки кода в SA.T('...') (повторный запуск безопасен)
  python tools/i18n_tool.py keys   собрать все строки кода и данных в data/i18n/keys.json
  python tools/i18n_tool.py check  проверить переводы data/i18n/en.json и kk.json
Перевод: {"русская строка": "перевод"}. Теги, числа и пробелы по краям должны совпадать с исходной строкой."""
import glob, json, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
CYR = re.compile('[А-Яа-яЁё]')
DATA_FILES = ('heroes', 'skills', 'items', 'elements', 'enemies', 'bosses', 'levels', 'systems')
CODE = sorted(glob.glob(os.path.join(ROOT, 'src', '**', '*.js'), recursive=True))
OUT = os.path.join(ROOT, 'data', 'i18n')


def literals(src):
    """Позиции строк в одинарных кавычках вне комментариев: (начало, конец включая кавычки)."""
    i, n, res = 0, len(src), []
    while i < n:
        c = src[i]
        if src.startswith('//', i):
            i = src.find('\n', i)
            if i < 0: break
        elif src.startswith('/*', i):
            i = src.find('*/', i) + 2
        elif c in '\'"`':
            j = i + 1
            while src[j] != c:
                if src[j] == '\\': j += 1
                j += 1
            if c == "'": res.append((i, j + 1))
            i = j + 1
        else:
            i += 1
    return res


def unescape(s):
    return re.sub(r'\\(.)', lambda m: {'n': '\n', 't': '\t'}.get(m.group(1), m.group(1)), s)


def mark():
    total = 0
    for f in CODE:
        src = open(f, encoding='utf-8', newline='').read()
        if f.endswith(os.path.join('core', 'util.js')): continue
        out, last = [], 0
        for a, b in literals(src):
            lit = src[a:b]
            if not CYR.search(lit): continue
            before = src[max(0, a - 80):a]
            line_start = src.rfind('\n', 0, a) + 1
            if 'console.' in src[line_start:a] or before.endswith('SA.T('): continue
            out.append(src[last:a]); out.append('SA.T(' + lit + ')'); last = b; total += 1
        if out:
            out.append(src[last:])
            open(f, 'w', encoding='utf-8', newline='').write(''.join(out))
    print('обёрнуто строк:', total)


def walk(o, keys):
    if isinstance(o, str):
        if CYR.search(o): keys.add(o)
    elif isinstance(o, dict):
        for k, v in o.items():
            if not k.startswith('_'): walk(v, keys)
    elif isinstance(o, list):
        for v in o: walk(v, keys)


def collect():
    keys = set()
    for f in CODE:
        src = open(f, encoding='utf-8', newline='').read()
        for a, b in literals(src):
            lit = src[a:b]
            if CYR.search(lit) and src[max(0, a - 5):a] == 'SA.T(':
                keys.add(unescape(lit[1:-1]))
    html = open(os.path.join(ROOT, 'index.html'), encoding='utf-8').read()
    keys |= {m for m in re.findall(r'title="([^"]+)"', html) if CYR.search(m)}
    keys |= {m for m in re.findall(r'data-t>([^<]+)<', html) if CYR.search(m)}
    for n in DATA_FILES:
        walk(json.load(open(os.path.join(ROOT, 'data', n + '.json'), encoding='utf-8-sig')), keys)
    return sorted(keys)


def do_keys():
    os.makedirs(OUT, exist_ok=True)
    k = collect()
    json.dump(k, open(os.path.join(OUT, 'keys.json'), 'w', encoding='utf-8'), ensure_ascii=False, indent=0)
    print('строк:', len(k), 'символов:', sum(map(len, k)))


TAG = re.compile(r'<[^>]+>')
NUM = re.compile(r'\d+(?:[.,]\d+)?')
# числа строки без тегов; десятичная запятая и точка — одно число (1,5 в русском = 1.5 в английском)
nums = lambda s: sorted(n.replace(',', '.') for n in NUM.findall(TAG.sub('', s)))


def check():
    keys = collect()
    bad = 0
    for lang in ('en', 'kk'):
        p = os.path.join(OUT, lang + '.json')
        if not os.path.exists(p):
            print(lang, 'нет файла'); bad += 1; continue
        d = json.load(open(p, encoding='utf-8-sig'))
        miss = [k for k in keys if k not in d]
        problems = []
        for k, v in d.items():
            if k not in keys: continue
            if sorted(TAG.findall(k)) != sorted(TAG.findall(v)): problems.append(('теги', k, v))
            if nums(k) != nums(v): problems.append(('числа', k, v))
            if (k[:1] == ' ') != (v[:1] == ' ') or (k[-1:] == ' ') != (v[-1:] == ' '): problems.append(('пробелы', k, v))
            if lang == 'en' and CYR.search(TAG.sub('', v)): problems.append(('кириллица', k, v))
        print(lang, 'всего', len(d), 'нет перевода', len(miss), 'замечаний', len(problems))
        for m in miss[:15]: print('   нет:', m[:90])
        for t, k, v in problems[:25]: print('  ', t, '|', k[:70], '=>', v[:70])
        bad += len(miss) + len(problems)
    sys.exit(1 if bad else 0)


{'mark': mark, 'keys': do_keys, 'check': check}[sys.argv[1]]()
