"""Увеличенный фрагмент отладочной/исходной картинки: crop.py <png> x y w h [scale] [out]"""
import sys, os
from PIL import Image

src, x, y, w, h = sys.argv[1], *map(int, sys.argv[2:6])
scale = float(sys.argv[6]) if len(sys.argv) > 6 else 2
out = sys.argv[7] if len(sys.argv) > 7 else os.path.join(os.path.dirname(os.path.abspath(__file__)), '_debug', 'crop.png')
im = Image.open(src).crop((x, y, x + w, y + h))
im = im.resize((int(w * scale), int(h * scale)), Image.NEAREST)
im.save(out)
print(out)
