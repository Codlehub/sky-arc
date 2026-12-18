"""Своя иконка у каждого вида оружия: рисунок класса из draw_assets.py в палитре стихии оружия
(клинок, древко-металл, камень), металл гарды и рукояти — по редкости, дерево и кожа — по этажу,
у редкого и высшего — свечение и искры. Иконка видна и в интерфейсе, и в руке героя.
Пишет assets/icons/wpn/<id>.png и ключи wpn_<id> в data/sprites.json → icons (у оружия с полем icon — своя картинка, не трогаем).
Запуск: python tools/draw_weapons.py [--preview DIR]"""
import os, sys, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import draw_assets as A
from PIL import Image

ROOT = A.ROOT
OUT = os.path.join(ROOT, 'assets', 'icons', 'wpn')

# клинок / рабочая часть (6 тонов, от тёмного к светлому)
BLADE = {
    'fire': ('#3a1410', '#6a2418', '#a8402a', '#d8703e', '#f2a868', '#fff0c8'),
    'water': ('#1c2a48', '#2f4a78', '#4a74a8', '#7aa8d8', '#b8dcf6', '#f0faff'),
    'nature': ('#1e3020', '#2f5030', '#4a7a40', '#78a858', '#b0d888', '#eaffd0'),
    'lightning': ('#2a2a3a', '#4a4a62', '#7a7a96', '#b8b8c8', '#f0f0a8', '#ffffe0'),
    'light': ('#5a4a30', '#8a7a58', '#c8b890', '#ece0c0', '#fff6dc', '#ffffff'),
    'dark': ('#120c1c', '#22183a', '#3a2a5a', '#5a4880', '#8a78b0', '#c8b8f0'),
    'fey': ('#3a1830', '#6a2a58', '#a84a8a', '#d87ab8', '#f6b0dc', '#fff0fa'),
    'demonic': ('#1a0808', '#3a0c0c', '#6a1414', '#a02020', '#d84a3a', '#ff9a7a'),
    'angelic': ('#4a4a5a', '#7a7a8a', '#b0b0c0', '#d8d8e8', '#f4f4fc', '#ffffff'),
    'dragon': ('#0c2a1c', '#14442c', '#1e6a40', '#3a9a5a', '#78c88a', '#d0ffd8'),
    'curse': ('#1a1424', '#2c2040', '#4a2a60', '#6a3a7a', '#9a5aa0', '#d8a0d8'),
    'toxin': ('#16200c', '#2a3c12', '#46621c', '#6a9a28', '#a8d84a', '#eaffa0'),
}
# камень в гарде и навершии
GEM = {
    'fire': ('#4a0c08', '#a01e10', '#e04a1a', '#ff8a3a', '#ffd08a', '#ffffff'),
    'water': ('#0c2a5a', '#1e5ab0', '#3a90e8', '#7ac8ff', '#c8eeff', '#ffffff'),
    'nature': ('#0c3a14', '#1e7a2a', '#3ab04a', '#7ae07a', '#c8ffc0', '#ffffff'),
    'lightning': ('#4a3a08', '#a08a10', '#e0c81e', '#fff05a', '#ffffb0', '#ffffff'),
    'light': ('#6a5a20', '#b8a040', '#f0d870', '#fff0a8', '#fffbe0', '#ffffff'),
    'dark': ('#1a0c2a', '#3a1a6a', '#6a3ab0', '#a070e8', '#d8b8ff', '#ffffff'),
    'fey': ('#4a0c3a', '#a01e7a', '#e04ab0', '#ff8ad8', '#ffd0f0', '#ffffff'),
    'demonic': ('#2a0404', '#7a0a0a', '#c01414', '#ff3a3a', '#ff9a9a', '#ffffff'),
    'angelic': ('#5a4a1a', '#a88a30', '#e8c858', '#fff0a0', '#fffbe0', '#ffffff'),
    'dragon': ('#04301c', '#0a7040', '#14b060', '#4ae890', '#b0ffd0', '#ffffff'),
    'curse': ('#2a0c2a', '#5a1a5a', '#8a2a8a', '#c05ac0', '#f0a8f0', '#ffffff'),
    'toxin': ('#1a2a04', '#3a6a0a', '#6ab014', '#a8f03a', '#e0ffa0', '#ffffff'),
}
# металл гарды, навершия и оковок — по редкости
METAL = {
    'common': ('#3a2a1a', '#5e4428', '#86653a', '#a8864e', '#d0b070'),
    'uncommon': ('#2b2f48', '#5a6480', '#8a96b0', '#c0cae0', '#f0f6ff'),
    'rare': ('#4c2c0f', '#8c5819', '#c98b23', '#efbf45', '#fff0a6'),
    'epic': ('#3a1a4c', '#6a2a8c', '#a855c8', '#e0a0ff', '#fff0ff'),
}
# дерево и кожа рукояти — по этажу
WOODS = {
    1: ('#3b2116', '#5f351f', '#86502b', '#ab6d3a', '#cf9256'),
    2: ('#1e1a2a', '#2e2a44', '#45405e', '#5e5a7a', '#807ca0'),
    3: ('#2a2018', '#4a3a2a', '#6a5a40', '#8a7a58', '#b0a078'),
    4: ('#1c0e0a', '#3a1a12', '#5a2a1a', '#7a3a22', '#a0502a'),
    5: ('#1a1438', '#2e2660', '#463a8a', '#6252b0', '#8a78d8'),
}
LEATHERS = {
    1: ('#2b1414', '#4f2520', '#74372a', '#985035', '#ba6d45'),
    2: ('#141629', '#222848', '#323c68', '#47548a', '#6070a8'),
    3: ('#14262a', '#1e3a40', '#2a5058', '#3a6a72', '#508a92'),
    4: ('#1a0a0a', '#3a1414', '#5a1e1e', '#7a2a2a', '#9a3a3a'),
    5: ('#1c1030', '#30204e', '#48307a', '#6444a0', '#8460c8'),
}
GLOW = {'rare': ((90, 170, 255), 3, 90), 'epic': ((200, 120, 255), 4, 120)}


def draw(cls, el, rarity, floor):
    """Иконка класса в палитрах оружия: глобальные палитры draw_assets на время рисования подменяются
    (и значения по умолчанию у помощников, где палитра — параметр)."""
    blade, gem, metal = A.P(*BLADE[el]), A.P(*GEM[el]), A.P(*METAL[rarity])
    wood, leather = A.P(*WOODS.get(floor, WOODS[1])), A.P(*LEATHERS.get(floor, LEATHERS[1]))
    saved = {k: getattr(A, k) for k in ('STEEL', 'CRYST', 'GOLD', 'WOOD', 'LEATHER')}
    dflt = {f: f.__defaults__ for f in (A.blade_cols, A.grip, A.band, A.shaft)}
    try:
        A.STEEL, A.CRYST, A.GOLD, A.WOOD, A.LEATHER = blade, gem, metal, wood, leather
        A.blade_cols.__defaults__ = (blade, True)
        A.grip.__defaults__ = (leather, True, A.OUT)
        A.band.__defaults__ = (metal, A.OUT)
        A.shaft.__defaults__ = (wood, A.OUT)
        ic = A.WEAPONS['w_cls_' + cls]()
        if rarity in GLOW:
            col, r, a = GLOW[rarity]
            ic.glow(col, radius=r, alpha=a)
        if rarity == 'epic':
            ic.sparkle(8, 10, 2, gem[4], A.WHITE)
            ic.sparkle(54, 50, 1, gem[4])
        return ic.finish()
    finally:
        for k, v in saved.items(): setattr(A, k, v)
        for f, d in dflt.items(): f.__defaults__ = d


def main():
    args = sys.argv[1:]
    preview = args[args.index('--preview') + 1] if '--preview' in args else None
    items = json.load(open(os.path.join(ROOT, 'data', 'items.json'), encoding='utf-8'))
    os.makedirs(OUT, exist_ok=True)
    made, keys = [], {}
    for wid, w in items['weapons'].items():
        if w.get('icon'):
            continue
        im = draw(w['cls'], w['el'], w['rarity'], w.get('floor', 1))
        im.save(os.path.join(OUT, wid + '.png'), optimize=True)
        keys['wpn_' + wid] = 'assets/icons/wpn/' + wid + '.png'
        made.append((wid, im))
    # регистрация в sprites.json → icons (вставка строк, остальной файл не трогаем)
    p = os.path.join(ROOT, 'data', 'sprites.json')
    s = open(p, 'rb').read().decode('utf-8')
    i = s.index(' "icons": {') + len(' "icons": {')
    add = ''.join('\n  "%s": "%s",' % (k, v) for k, v in keys.items() if '"%s"' % k not in s)
    s = s[:i] + add + s[i:]
    json.loads(s)
    open(p, 'wb').write(s.encode('utf-8'))
    if preview:
        os.makedirs(preview, exist_ok=True)
        A.contact(made, os.path.join(preview, 'sheet_wpn.png'))
    print('иконок оружия:', len(made))


if __name__ == '__main__':
    main()
