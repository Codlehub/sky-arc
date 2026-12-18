#!/usr/bin/env python3
"""Растровый шрифт для Unity-версии (Unity/BitmapFont.cs): атлас белых глифов и таблица размеров из TTF.

Буквы — из Montserrat SemiBold (SIL OFL, assets/fonts/montserrat-var.ttf), набор знаков — все знаки прежних атласов
(pixel, sans) плюс русский и казахский алфавиты. Знаков, которых в Montserrat нет (◉ ★ ✓ ▸ и т. п.), берутся из прежнего
атласа sans с подгонкой размера. Таблица — как у прежних атласов: px (размер, в котором сняты глифы), ascent, descent,
glyphs [{c, x, y, w, h, ox, oy, adv, col}], где ox, oy — смещение глифа от левого верхнего угла строки (верх строки =
базовая линия − ascent), adv — продвижение.

Запуск: python tools/make_font_atlas.py   → unity/Assets/SkyArc/Resources/SkyArc/Fonts/mont.json, mont_atlas.png
"""
import json, os
from PIL import Image, ImageDraw, ImageFont

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FONTS = os.path.join(ROOT, 'unity', 'Assets', 'SkyArc', 'Resources', 'SkyArc', 'Fonts')
TTF = os.path.join(ROOT, 'assets', 'fonts', 'montserrat-var.ttf')
PX = 48
W = 2048
PAD = 2

def main():
    font = ImageFont.truetype(TTF, PX)
    font.set_variation_by_name('SemiBold')
    ascent, descent = font.getmetrics()
    old = {}
    for name in ('sans', 'pixel'):
        d = json.load(open(os.path.join(FONTS, name + '.json'), encoding='utf-8'))
        old[name] = (d, Image.open(os.path.join(FONTS, name + '_atlas.png')).convert('RGBA'))
    chars = set()
    for d, _ in old.values():
        chars.update(g['c'] for g in d['glyphs'])
    chars.update(ord(c) for c in 'абвгдеёжзийклмнопрстуфхцчшщъыьэюяАБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯәғқңөұүһіӘҒҚҢӨҰҮҺІ«»—–…№←→↑↓·×')
    chars.update(range(32, 127))
    notdef = bytes(font.getmask(''))
    sans_d, sans_img = old['sans']
    sans_by = {g['c']: g for g in sans_d['glyphs']}
    k_old = PX / sans_d['px']

    cells = []   # (c, image, ox, oy, adv, color)
    for c in sorted(chars):
        ch = chr(c)
        if c == 32:
            cells.append((c, None, 0, 0, font.getlength(' '), 0)); continue
        own = bytes(font.getmask(ch)) != notdef
        if own:
            x0, y0, x1, y1 = font.getbbox(ch, anchor='ls')
            w, h = max(1, x1 - x0), max(1, y1 - y0)
            im = Image.new('L', (w, h), 0)
            ImageDraw.Draw(im).text((-x0, -y0), ch, font=font, fill=255, anchor='ls')
            cells.append((c, Image.merge('RGBA', (Image.new('L', (w, h), 255),) * 3 + (im,)), x0, ascent + y0, font.getlength(ch), 0))
        elif c in sans_by:   # знака нет в Montserrat — из прежнего атласа sans, в размер
            g = sans_by[c]
            if g['w'] <= 0 or g['h'] <= 0:
                cells.append((c, None, 0, 0, g['adv'] * k_old, 0)); continue
            src = sans_img.crop((round(g['x']), round(g['y']), round(g['x'] + g['w']), round(g['y'] + g['h'])))
            w, h = max(1, round(g['w'] * k_old)), max(1, round(g['h'] * k_old))
            cells.append((c, src.resize((w, h), Image.LANCZOS), g['ox'] * k_old, g['oy'] * k_old - sans_d['ascent'] * k_old + ascent, g['adv'] * k_old, g.get('col', 0)))
    # укладка строками
    x = y = PAD; row_h = 0; placed = []
    for c, im, ox, oy, adv, col in cells:
        if im is None:
            placed.append({'c': c, 'x': 0, 'y': 0, 'w': 0, 'h': 0, 'ox': 0, 'oy': 0, 'adv': round(adv, 3), 'col': 0}); continue
        if x + im.width + PAD > W: x = PAD; y += row_h + PAD; row_h = 0
        placed.append({'c': c, 'x': x, 'y': y, 'w': im.width, 'h': im.height, 'ox': round(ox, 2), 'oy': round(oy, 2), 'adv': round(adv, 3), 'col': col, '_im': im})
        x += im.width + PAD; row_h = max(row_h, im.height)
    H = y + row_h + PAD
    atlas = Image.new('RGBA', (W, H), (0, 0, 0, 0))
    for p in placed:
        if '_im' in p: atlas.alpha_composite(p.pop('_im'), (p['x'], p['y']))
    atlas.save(os.path.join(FONTS, 'mont_atlas.png'), optimize=True)
    json.dump({'px': PX, 'ascent': ascent, 'descent': descent, 'glyphs': placed}, open(os.path.join(FONTS, 'mont.json'), 'w', encoding='utf-8'), ensure_ascii=False)
    print('mont: глифов', len(placed), 'атлас', W, 'x', H, 'ascent', ascent, 'descent', descent)

if __name__ == '__main__':
    main()
