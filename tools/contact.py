"""Контактный лист: contact.py out.png img1 img2 ... — уменьшенные превью в сетку 4xN с подписями."""
import sys
from PIL import Image, ImageDraw

out, files = sys.argv[1], sys.argv[2:]
T = 300
cols = 4
rows = (len(files) + cols - 1) // cols
sheet = Image.new('RGB', (cols * T, rows * (T + 16)), (40, 40, 50))
d = ImageDraw.Draw(sheet)
for i, f in enumerate(files):
    im = Image.open(f).convert('RGBA')
    im.thumbnail((T, T))
    x, y = (i % cols) * T, (i // cols) * (T + 16)
    sheet.paste(im, (x, y + 16), im)
    d.text((x + 4, y + 2), f.replace('\\', '/').split('/')[-1][:40], fill=(255, 255, 0))
sheet.save(out)
print(out)
