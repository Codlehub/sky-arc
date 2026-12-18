"""Процедурный пиксель-арт для Sky Arc 2D: иконки классов оружия, брони, шлемов, предметов забега и сплэш кота.
draw_assets.py [weapons|armor|items|helmets|splash|all] [--preview DIR]
Иконки рисуются на сетке 64×64 (палитры по 4–6 тонов, свет сверху-слева, контур #1a1228)
и увеличиваются ×2 «ближайшим соседом» до 128×128 — пиксели остаются чёткими.
Оружие лежит по диагонали: рукоять в левом нижнем углу, рабочий конец (остриё/навершие) — в правом верхнем
(игра поворачивает иконку на π/4 и считает, что «боевой» конец смотрит вправо-вверх).
Шлемы (h_*) — вид спереди, по центру холста.
Пишет только новые файлы: assets/icons/{w_cls_*,e_robe,e_leather,e_plate,e_scale,e_mantle,i_*,h_*}.png
и assets/splash/{cat_sword,cat_sword_x4,slash}.png. Существующие иконки не трогает."""
import os, sys, math
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
ICONS = os.path.join(ROOT, 'assets', 'icons')
SPLASH = os.path.join(ROOT, 'assets', 'splash')
N = 64            # рабочая сетка иконки
UP = 2            # во сколько раз увеличиваем (64 → 128)


# ---------------------------------------------------------------- палитры (от тёмного к светлому)
def C(h, a=255):
    h = h.lstrip('#')
    return (int(h[0:2], 16), int(h[2:4], 16), int(h[4:6], 16), a)


def P(*hs):
    return [C(h) for h in hs]


OUT = C('#1a1228')                       # общий тёмный контур (как у существующих иконок)
STEEL = P('#2b2f48', '#4a5373', '#7480a0', '#a3aec8', '#d3dbeb', '#f6faff')
IRON = P('#1e2033', '#30354e', '#474e6a', '#646d8a', '#8a93ad')
WOOD = P('#3b2116', '#5f351f', '#86502b', '#ab6d3a', '#cf9256')
LEATHER = P('#2b1414', '#4f2520', '#74372a', '#985035', '#ba6d45')
GOLD = P('#4c2c0f', '#8c5819', '#c98b23', '#efbf45', '#fff0a6')
CRYST = P('#1c2c66', '#3657b8', '#5f95e6', '#9cd0ff', '#e2f6ff', '#ffffff')
IVORY = P('#5c4a3c', '#9a8570', '#cbb89c', '#ece0c6', '#fffaf0')
RED = P('#3e0f1a', '#7a1a26', '#b52d32', '#e0503f', '#ff8a5c')
CORD = P('#141629', '#222848', '#323c68', '#47548a')
PAGE = P('#7a6650', '#b8a17f', '#e2d2b0', '#fbf2db')
WHITE = (255, 255, 255, 255)

L3 = np.array([-1.0, -1.0, 1.25])
L3 /= np.linalg.norm(L3)                 # свет сверху-слева и немного «из экрана»


def ramp(pal, v):
    """Значение 0..1 → цвет палитры (ступенчато, без сглаживания)."""
    arr = np.array(pal, np.uint8)
    idx = np.clip((np.asarray(v) * len(pal)).astype(int), 0, len(pal) - 1)
    return arr[idx]


def lam_v(lam, lo=-0.75, hi=0.95):
    """Ламберт (-1..1) → 0..1 для ramp."""
    return np.clip((lam - lo) / (hi - lo), 0, 1)


def dilate(m, conn=8):
    """Расширить маску на 1 пиксель (4- или 8-связность)."""
    p = np.pad(m, 1)
    r = p[1:-1, 1:-1] | p[:-2, 1:-1] | p[2:, 1:-1] | p[1:-1, :-2] | p[1:-1, 2:]
    if conn == 8:
        r |= p[:-2, :-2] | p[:-2, 2:] | p[2:, :-2] | p[2:, 2:]
    return r


def erode(m, conn=4):
    return ~dilate(~m, conn)


class Frame:
    """Локальная система координат: s — вдоль оружия (к боевому концу), t — поперёк (t>0 — вправо-вниз, в тень)."""

    def __init__(self, ic, ang, ox, oy):
        r = math.radians(ang)
        self.d = (math.cos(r), -math.sin(r))
        self.n = (-self.d[1], self.d[0])
        self.ox, self.oy = ox, oy
        X, Y = ic.X - ox, ic.Y - oy
        self.S = X * self.d[0] + Y * self.d[1]
        self.T = X * self.n[0] + Y * self.n[1]

    def xy(self, s, t):
        return (self.ox + s * self.d[0] + t * self.n[0], self.oy + s * self.d[1] + t * self.n[1])

    def cyl(self, hw, tc=0.0):
        """Освещённость цилиндра, идущего вдоль s, с полушириной hw."""
        nt = np.clip((self.T - tc) / np.maximum(hw, 1e-3), -1, 1)
        nz = np.sqrt(1 - nt ** 2)
        return nt * self.n[0] * L3[0] + nt * self.n[1] * L3[1] + nz * L3[2]

    def circ(self, s0, t0, r):
        return (self.S - s0) ** 2 + (self.T - t0) ** 2 <= r * r

    def box(self, s0, s1, t0, t1):
        return (self.S >= s0) & (self.S <= s1) & (self.T >= t0) & (self.T <= t1)


class Icon:
    def __init__(self, n=N):
        self.n = n
        self.a = np.zeros((n, n, 4), np.uint8)
        yy, xx = np.mgrid[0:n, 0:n].astype(float)
        self.X, self.Y = xx + 0.5, yy + 0.5

    def frame(self, ang=45, ox=None, oy=None, shift=0.0):
        """shift сдвигает начало координат вдоль оси (чтобы отцентровать предмет)."""
        ox = self.n / 2 if ox is None else ox
        oy = self.n / 2 if oy is None else oy
        r = math.radians(ang)
        return Frame(self, ang, ox - shift * math.cos(r), oy + shift * math.sin(r))

    @property
    def solid(self):
        return self.a[..., 3] > 0

    def paint(self, m, col, edge=None):
        """Залить маску цветом (константа или карта цветов). edge — внутренний контур поверх уже нарисованного."""
        m = np.asarray(m, bool)
        if edge is not None:
            e = dilate(m, 4) & ~m & self.solid
            self.a[e] = edge
        if isinstance(col, np.ndarray) and col.ndim == 3:
            self.a[m] = col[m]
        else:
            self.a[m] = col

    def px(self, pts, col):
        for x, y in pts:
            if 0 <= x < self.n and 0 <= y < self.n:
                self.a[int(y), int(x)] = col

    def sph(self, cx, cy, r):
        nx, ny = (self.X - cx) / r, (self.Y - cy) / r
        nz = np.sqrt(np.clip(1 - nx * nx - ny * ny, 0, 1))
        return nx * L3[0] + ny * L3[1] + nz * L3[2]

    def disk(self, cx, cy, r):
        return (self.X - cx) ** 2 + (self.Y - cy) ** 2 <= r * r

    def seg(self, p0, p1, r):
        """Отрезок толщиной 2r (в экранных координатах)."""
        (x0, y0), (x1, y1) = p0, p1
        vx, vy = x1 - x0, y1 - y0
        L2 = vx * vx + vy * vy or 1e-9
        u = np.clip(((self.X - x0) * vx + (self.Y - y0) * vy) / L2, 0, 1)
        return (self.X - x0 - u * vx) ** 2 + (self.Y - y0 - u * vy) ** 2 <= r * r

    def poly(self, pts):
        im = Image.new('L', (self.n, self.n), 0)
        ImageDraw.Draw(im).polygon([(x, y) for x, y in pts], fill=255)
        return np.array(im) > 0

    def sparkle(self, x, y, size=2, col=WHITE, core=None):
        """Четырёхлучевая искорка."""
        pts = [(x, y)]
        for k in range(1, size + 1):
            pts += [(x + k, y), (x - k, y), (x, y + k), (x, y - k)]
        self.px(pts, col)
        if core:
            self.px([(x, y)], core)

    def glow(self, col, radius=3, alpha=110):
        """Мягкое свечение вокруг силуэта (ступенчатая прозрачность — в духе пиксель-арта)."""
        base = self.solid
        ring = base.copy()
        for k in range(radius):
            nxt = dilate(ring, 8 if k % 2 == 0 else 4)
            band = nxt & ~ring & ~self.solid
            a = int(alpha * (1 - k / radius))
            self.a[band] = (col[0], col[1], col[2], a)
            ring = nxt

    def finish(self, outline=True, conn=8):
        """Внешний контур + чистка одиночных пикселей контура → картинка 128×128."""
        if outline:
            sol = self.a[..., 3] >= 200
            o = dilate(sol, conn) & ~sol
            self.a[o] = OUT
        im = Image.fromarray(self.a, 'RGBA')
        return im.resize((self.n * UP, self.n * UP), Image.NEAREST)


def cyl_ramp(F, pal, hw, tc=0.0, lo=-0.75, hi=0.95):
    return ramp(pal, lam_v(F.cyl(hw, tc), lo, hi))


def wrap_stripes(F, period=2.83, width=1.0, slant=0.6):
    """Обмотка рукояти: косые тёмные полосы."""
    return ((F.S + F.T * slant) % period) < width


# ---------------------------------------------------------------- детали оружия
def grip(ic, F, s0, s1, hw, pal=LEATHER, stripes=True, edge=OUT):
    m = F.box(s0, s1, -hw, hw)
    col = cyl_ramp(F, pal, hw)
    if stripes:
        dark = ramp(pal, lam_v(F.cyl(hw)) * 0.55)
        st = wrap_stripes(F)
        col = np.where(st[..., None], dark, col)
    ic.paint(m, col, edge)
    return m


def ball(ic, F, s, t, r, pal, edge=OUT, spec=True):
    cx, cy = F.xy(s, t)
    m = ic.disk(cx, cy, r)
    ic.paint(m, ramp(pal, lam_v(ic.sph(cx, cy, r), -0.5, 0.95)), edge)
    if spec and r >= 2.5:
        ic.px([(cx - r * 0.45, cy - r * 0.45)], pal[-1])
    return m


def band(ic, F, s0, s1, hw, pal=GOLD, edge=OUT):
    m = F.box(s0, s1, -hw, hw)
    ic.paint(m, cyl_ramp(F, pal, hw), edge)
    return m


def blade_cols(F, hw, pal=STEEL, ridge=True):
    """Клинок: левая (освещённая) половина светлая, правая — темнее, по центру — ребро."""
    tn = F.T / np.maximum(hw, 1e-3)
    idx = np.select([tn < -0.62, tn < -0.12, tn < 0.55], [4, 3, 2], 1)
    if ridge:
        idx = np.where(np.abs(F.T) < 0.36, 4, idx)
    arr = np.array(pal, np.uint8)
    return arr[idx]


def shaft(ic, F, s0, s1, hw, pal=WOOD, edge=OUT):
    m = F.box(s0, s1, -hw, hw)
    ic.paint(m, cyl_ramp(F, pal, hw), edge)
    return m


# ---------------------------------------------------------------- 16 классов оружия
def w_sword():
    ic = Icon()
    F = ic.frame(45, shift=0.5)
    S, T = F.S, F.T
    hw = np.where(S < 29, 3.9, 3.9 * (41 - S) / 12)
    blade = (S >= -20) & (S <= 41) & (np.abs(T) <= hw)
    ic.paint(blade, blade_cols(F, hw))
    # дол — тёмная бороздка вдоль клинка
    ic.paint((np.abs(T - 0.71) < 0.36) & (S > -18) & (S < 24), STEEL[1])
    grip(ic, F, -35, -22, 2.2)
    ball(ic, F, -37.6, 0, 3.1, GOLD)
    g = (np.abs(S + 20.6) <= 1.8) & (np.abs(T) <= 10.5)
    g |= F.circ(-20.0, -10.2, 2.4) | F.circ(-20.0, 10.2, 2.4)
    v = 0.78 - 0.28 * (T / 11) - 0.18 * np.abs(S + 20.6) / 1.8
    ic.paint(g, ramp(GOLD, v), OUT)
    ball(ic, F, -20.6, 0, 2.0, CRYST, OUT)
    ic.sparkle(*map(int, F.xy(30, -6)), size=1)
    return ic


def w_dagger():
    ic = Icon()
    F = ic.frame(45, shift=3)
    S, T = F.S, F.T
    hw = 6.6 * np.clip((31 - S) / 41, 0, 1) ** 0.7
    blade = (S >= -10) & (S <= 31) & (np.abs(T) <= hw)
    ic.paint(blade, blade_cols(F, hw))
    grip(ic, F, -25, -12.5, 2.3, LEATHER)
    # кольцо-навершие
    cx, cy = F.xy(-28.6, 0)
    ring = ic.disk(cx, cy, 3.6)
    ic.paint(ring, ramp(GOLD, lam_v(ic.sph(cx, cy, 3.6), -0.5, 0.95)), OUT)
    ic.paint(ic.disk(cx, cy, 1.3), OUT)
    # гарда с загнутыми концами (к острию)
    g = (np.abs(S + 11.2) <= 1.7) & (np.abs(T) <= 8.0)
    g |= F.circ(-9.6, -8.6, 2.0) | F.circ(-9.6, 8.6, 2.0) | F.circ(-7.8, -9.4, 1.5) | F.circ(-7.8, 9.4, 1.5)
    v = 0.8 - 0.3 * (T / 9) - 0.15 * np.abs(S + 11.2) / 1.7
    ic.paint(g, ramp(GOLD, v), OUT)
    ic.sparkle(*map(int, F.xy(24, -6)), size=1)
    return ic


def w_mace():
    ic = Icon()
    F = ic.frame(45, shift=-1)
    S, T = F.S, F.T
    shaft(ic, F, -40, 18, 1.9, WOOD)
    grip(ic, F, -38, -19, 2.3, LEATHER)
    ball(ic, F, -40, 0, 2.7, IRON)
    band(ic, F, -19.5, -17.5, 2.6, GOLD)
    hc_s = 20.5
    cx, cy = F.xy(hc_s, 0)
    # шипы: 7 направлений (вниз-влево — к рукояти — не рисуем)
    for k in range(8):
        a = math.radians(k * 45)
        ux, uy = math.cos(a), -math.sin(a)
        if ux < -0.5 and uy > 0.5:
            continue
        tip = 14.2 if k % 2 else 15.6
        u = (ic.X - cx) * ux + (ic.Y - cy) * uy
        w = (ic.X - cx) * (-uy) + (ic.Y - cy) * ux
        m = (u >= 4) & (u <= tip) & (np.abs(w) <= 3.6 * (tip - u) / (tip - 4))
        side = w * (-uy) * L3[0] + w * ux * L3[1]          # >0 — грань к свету
        idx = np.where(side > 0.3, 3, np.where(side < -0.3, 1, 2))
        idx = np.where(u > tip - 2.0, 4, idx)
        ic.paint(m, np.array(STEEL, np.uint8)[idx], OUT)
    band(ic, F, 9.5, 12.5, 3.2, GOLD)
    head = ic.disk(cx, cy, 8.8)
    ic.paint(head, ramp(IRON + [STEEL[3], STEEL[4]], lam_v(ic.sph(cx, cy, 8.8), -0.7, 1.05)), OUT)
    # пояс-обод по экватору шара
    belt = head & (np.abs(F.S - hc_s) < 1.1)
    ic.paint(belt, ramp(GOLD, np.clip(0.8 - 0.35 * F.T / 9, 0, 1)))
    ic.px([(cx - 4, cy - 4), (cx - 3, cy - 5), (cx - 5, cy - 3)], STEEL[5])
    return ic


def w_spear():
    ic = Icon()
    F = ic.frame(45, shift=0)
    S, T = F.S, F.T
    shaft(ic, F, -41, 20, 1.45, WOOD)
    band(ic, F, -42, -38, 1.9, IRON)
    grip(ic, F, -16, -4, 1.9, LEATHER)
    # кисточка под наконечником
    for t0, s1 in ((2.2, 6.5), (3.4, 8.5), (1.2, 9.0)):
        p0 = F.xy(17.5, 1.0)
        p1 = F.xy(s1, t0 + 4.5)
        ic.paint(ic.seg(p0, p1, 0.75), RED[3], OUT)
    u = np.clip((S - 19.5) / 22.0, 0, 1)
    hw = 5.4 * np.sin(np.pi * u ** 0.72) ** 0.85
    tip = (S >= 19.5) & (S <= 41.5) & (np.abs(T) <= hw)
    ic.paint(tip, blade_cols(F, np.maximum(hw, 0.5)), OUT)
    band(ic, F, 16.5, 21, 2.4, GOLD)
    ic.paint(F.box(18.2, 19.0, -2.4, 2.4), GOLD[1])
    return ic


def w_hammer():
    ic = Icon()
    F = ic.frame(45, shift=1.5)
    S, T = F.S, F.T
    shaft(ic, F, -38.5, 31.5, 2.0, WOOD)
    grip(ic, F, -37, -17, 2.4, LEATHER)
    ball(ic, F, -39.2, 0, 2.8, IRON)
    band(ic, F, -17.5, -15.5, 2.8, GOLD)
    # головка-молот: прямоугольный блок поперёк рукояти, с видимой верхней гранью
    s0, s1, hwh = 11.5, 30.0, 13.4
    core = F.box(s0 + 1, s1 - 1, -hwh + 3, hwh - 3)
    ends = F.box(s0, s1, -hwh, -hwh + 3) | F.box(s0, s1, hwh - 3, hwh)
    head = core | ends
    v = 0.58 - 0.22 * (T / hwh)
    v = np.where(S > s1 - 3.2, v + 0.2, v)              # верхняя грань — светлее
    v = np.where(S < s0 + 2.2, v - 0.2, v)              # нижняя кромка — в тени
    v = np.where(T < -hwh + 1.2, 0.97, v)               # торец к свету
    v = np.where(T > hwh - 1.2, 0.12, v)                # торец в тени
    ic.paint(head, ramp(STEEL, np.clip(v, 0, 0.99)), OUT)
    for tb in (-hwh + 3, hwh - 3):
        bd = F.box(s0, s1, tb - 0.75, tb + 0.75) & head
        ic.paint(bd, ramp(IRON, np.clip(0.6 - 0.25 * (T / hwh) + np.where(S > s1 - 3.2, 0.2, 0), 0, 0.99)))
    ic.paint(F.box(s1 - 3.4, s1 - 2.7, -hwh + 1, hwh - 1) & head, STEEL[1])
    plate = (np.abs(S - 20.0) + np.abs(T) * 0.9 <= 5.0)
    ic.paint(plate, ramp(GOLD, 0.75 - 0.35 * (T + (S - 20.0)) / 8), OUT)
    ic.px([F.xy(20.0, 0)], CRYST[3])
    for tt in (-hwh + 1.5, hwh - 1.5):
        for ss in (14.5, 24.5):
            ic.px([F.xy(ss, tt)], STEEL[5] if tt < 0 else STEEL[1])
    return ic


def w_bow():
    ic = Icon()
    F = ic.frame(45, shift=6.0)
    S, T = F.S, F.T
    TT = 26.5
    sl = 6 - 15.0 * (T / TT) ** 2
    th = 3.0 - 1.5 * np.abs(T) / TT
    limb = (np.abs(S - sl) <= th) & (np.abs(T) <= TT)
    # тетива
    tip_s = 6 - 15.0
    string = (np.abs(S - tip_s) < 0.4) & (np.abs(T) <= TT)
    ic.paint(string, IVORY[3])
    # стрела
    shaft_m = (np.abs(T) < 0.4) & (S >= tip_s - 2) & (S <= 27)
    ic.paint(shaft_m, WOOD[3])
    ic.paint((np.abs(T + 0.71) < 0.4) & (S >= tip_s - 2) & (S <= 27), WOOD[4])
    fl = (S >= tip_s - 6) & (S <= tip_s + 2.5) & (np.abs(T) <= 0.6 + 2.6 * np.clip((tip_s + 2.5 - S) / 6, 0, 1)) & (np.abs(T) > 0.36)
    ic.paint(fl, np.where((T < 0)[..., None], np.array(RED[3], np.uint8), np.array(RED[2], np.uint8)), OUT)
    head = (S >= 25) & (S <= 33) & (np.abs(T) <= 2.9 * (33 - S) / 8)
    ic.paint(head, blade_cols(F, 2.9 * np.clip((33 - S) / 8, 0.1, 1)), OUT)
    # плечи лука (дерево) и обмотка рукояти
    ic.paint(limb, ramp(WOOD, np.clip(0.75 - 0.35 * (S - sl) / np.maximum(th, 0.5) - 0.2 * T / TT, 0, 1)), OUT)
    gm = limb & (np.abs(T) <= 3.6)
    ic.paint(gm, ramp(LEATHER, np.clip(0.7 - 0.3 * T / 4, 0, 1)), OUT)
    for sg in (-1, 1):
        nock = F.circ(tip_s + 0.6, sg * (TT - 0.4), 1.5)
        ic.paint(nock, GOLD[3] if sg < 0 else GOLD[2], OUT)
    return ic


def w_staff():
    ic = Icon()
    F = ic.frame(45, shift=-0.5)
    S, T = F.S, F.T
    shaft(ic, F, -40, 22, 2.1, WOOD)
    for k in (-27, -2, 12):
        ic.paint(F.box(k, k + 0.8, -2.1, 2.1), WOOD[1])
    band(ic, F, -42, -37.5, 2.4, GOLD)
    grip(ic, F, -16, -5, 2.5, LEATHER)
    # деревянные «когти», держащие кристалл
    for sg in (-1, 1):
        u = np.clip((S - 17) / 18, 0, 1)
        tc = sg * (1.5 + 5.8 * np.sin(np.pi * u ** 0.85))
        claw = (S >= 17) & (S <= 34.5) & (np.abs(T - tc) <= 1.35)
        ic.paint(claw, ramp(WOOD, 0.75 if sg < 0 else 0.45), OUT)
    # кристалл-шестигранник вдоль оси
    hw_c = np.select([S < 26, S < 33], [5.4 * (S - 20.5) / 5.5, 5.4], 5.4 * (40.5 - S) / 7.5)
    cr = (S >= 20.5) & (S <= 40.5) & (np.abs(T) <= hw_c)
    tn = T / np.maximum(hw_c, 0.5)
    idx = np.select([tn < -0.45, tn < 0.0, tn < 0.5], [4, 3, 2], 1)
    idx = np.where((S > 33) & (tn < 0.2), np.minimum(idx + 1, 5), idx)
    idx = np.where(np.abs(T + 1.4) < 0.36, 5, idx)
    ic.paint(cr, np.array(CRYST, np.uint8)[idx], OUT)
    # зубцы когтей поверх кристалла
    for sg in (-1, 1):
        ic.paint(F.circ(33.5, sg * 5.6, 1.3), WOOD[3] if sg < 0 else WOOD[2], OUT)
    x, y = F.xy(24, -14)
    ic.sparkle(int(x), int(y), 2, CRYST[4], WHITE)
    x, y = F.xy(37, 9)
    ic.sparkle(int(x), int(y), 1, CRYST[4])
    return ic


def w_wand():
    ic = Icon()
    F = ic.frame(45, shift=-3)
    S, T = F.S, F.T
    hw = 1.25 + 0.8 * np.clip((12 - S) / 40, 0, 1)
    body = (S >= -27) & (S <= 13) & (np.abs(T) <= hw)
    ic.paint(body, ramp(IVORY, lam_v(F.cyl(hw))), OUT)
    grip(ic, F, -27, -13, 2.2, WOOD, stripes=False)
    for k in (-24, -18):
        ic.paint(F.box(k, k + 1.2, -2.3, 2.3), GOLD[3])
    band(ic, F, -13.5, -11.5, 2.5, GOLD)
    ball(ic, F, -29.5, 0, 2.6, GOLD)
    # спираль золотой нити вдоль древка
    spir = body & (((F.S + F.T * 1.6) % 4.2) < 1.1) & (S > -11)
    ic.paint(spir, GOLD[3])
    band(ic, F, 11.5, 14, 2.2, GOLD)
    # звезда
    cs = 22.5
    cx, cy = F.xy(cs, 0)
    pts = []
    for k in range(10):
        a = math.radians(45 + k * 36)
        r = 12.2 if k % 2 == 0 else 5.2
        pts.append((cx + r * math.cos(a), cy - r * math.sin(a)))
    star = ic.poly(pts)
    sv = lam_v(ic.sph(cx, cy, 12), -0.6, 1.0)
    ic.paint(star, ramp(GOLD, sv * 0.8 + 0.22), OUT)
    ic.paint(ic.disk(cx, cy, 2.4), ramp(GOLD, 1.0))
    ic.px([(cx - 1, cy - 1)], WHITE)
    ic.sparkle(int(cx - 13), int(cy - 3), 2, GOLD[4], WHITE)
    ic.sparkle(int(cx + 2), int(cy + 12), 1, GOLD[4])
    ic.sparkle(int(cx - 6), int(cy + 9), 1, GOLD[3])
    return ic


def w_axe():
    ic = Icon()
    F = ic.frame(45, shift=1)
    S, T = F.S, F.T
    shaft(ic, F, -40, 26, 2.0, WOOD)
    grip(ic, F, -38, -20, 2.4, LEATHER)
    ball(ic, F, -40.5, 0, 2.7, IRON)
    hs = 15.0
    # шип-обух сзади (вправо-вниз)
    spike = (T >= 2) & (T <= 10.5) & (np.abs(S - hs) <= 2.6 * (10.5 - T) / 8.5)
    ic.paint(spike, ramp(STEEL, 0.5 - 0.2 * (S - hs) / 3), OUT)
    # лезвие-полумесяц влево-вверх
    flare = 3.8 + 0.034 * np.clip(-T - 3, 0, None) ** 2
    blade = (T <= -2) & (np.abs(S - hs) <= flare) & F.circ(hs, 6.0, 26.5)
    edge_d = np.sqrt((S - hs) ** 2 + (T - 6.0) ** 2)
    v = 0.42 - 0.16 * (S - hs) / 10 + 0.1 * np.clip((-T - 3) / 14, 0, 1)
    v = np.where(edge_d > 25.0, 0.95, v)
    v = np.where((edge_d > 23.6) & (edge_d <= 25.0), 0.72, v)
    ic.paint(blade, ramp(STEEL, v), OUT)
    sock = F.box(hs - 4.2, hs + 4.2, -3.2, 3.2)
    ic.paint(sock, ramp(IRON, 0.65 - 0.3 * T / 3.2), OUT)
    for ss in (hs - 2.2, hs + 2.2):
        ic.px([F.xy(ss, -1.4)], STEEL[4])
    band(ic, F, hs + 4.3, hs + 6.0, 2.3, IRON)
    return ic


def w_scythe():
    ic = Icon()
    F = ic.frame(45, shift=-2)
    S, T = F.S, F.T
    shaft(ic, F, -40, 25.5, 1.75, WOOD)
    grip(ic, F, -38, -25, 2.2, LEATHER)
    ball(ic, F, -40.6, 0, 2.5, IRON)
    peg = F.box(-6.5, -4.0, 1.5, 7.0)
    ic.paint(peg, ramp(WOOD, 0.55), OUT)
    ic.paint(F.box(-7, -3.5, 1.5, 2.6), GOLD[2])
    # лезвие: полумесяц из двух смещённых окружностей, слева-сверху от древка
    A = F.circ(7.0, -6.0, 21.5)
    B = F.circ(2.0, -8.5, 19.0)
    blade = A & ~B & (T <= 1.0) & (S >= -6)
    dA = np.sqrt((S - 7.0) ** 2 + (T + 6.0) ** 2)
    dB = np.sqrt((S - 2.0) ** 2 + (T + 8.5) ** 2)
    v = np.full(S.shape, 0.5)
    v = np.where(dA > 20.3, 0.3, v)                 # обух
    v = np.where(dB < 20.3, 0.9, v)                 # режущая кромка (вогнутая)
    v = np.where((dB >= 20.3) & (dB < 21.3), 0.72, v)
    ic.paint(blade, ramp(STEEL, v), OUT)
    band(ic, F, 22, 26.5, 2.5, IRON)
    ic.px([F.xy(24.3, -1.4)], STEEL[4])
    x, y = F.xy(6, -27)
    ic.sparkle(int(x) + 1, int(y) + 3, 1)
    return ic


def w_katana():
    ic = Icon()
    F = ic.frame(45, shift=2.0)
    S, T = F.S, F.T
    tc = -0.0007 * np.clip(S + 16, 0, None) ** 2          # лёгкий изгиб клинка (лезвие на выпуклой стороне)
    TT = T - tc
    hw, end = 2.5, 38.5
    # кончик кисаки: лезвие поднимается к острию, обух чуть сходится — острый «клюв»
    k = np.clip((S - (end - 8.0)) / 8.0, 0, 1)
    edge_lim = hw - 1.75 * hw * k
    spine_lim = -hw + 0.25 * hw * np.clip((S - (end - 3.0)) / 3.0, 0, 1)
    blade = (S >= -16) & (S <= end) & (TT >= spine_lim) & (TT <= edge_lim)
    idx = np.full(S.shape, 3)
    idx = np.where(TT < -1.5, 2, idx)                       # обух
    idx = np.where(TT > 0.0, 4, idx)                        # закалённая полоса
    idx = np.where((TT > 0.0) & (TT < 0.75) & (np.sin(S * 0.8) > 0.3), 3, idx)   # хамон
    idx = np.where(TT > edge_lim - 0.75, 5, idx)            # режущая кромка
    ic.paint(blade, np.array(STEEL, np.uint8)[idx], OUT)
    band(ic, F, -18, -15.5, 2.9, GOLD)
    # круглая цуба
    tsu = ((S + 20) / 2.1) ** 2 + (T / 7.4) ** 2 <= 1
    ic.paint(tsu, ramp(GOLD, np.clip(0.8 - 0.35 * T / 7.4, 0, 0.99)), OUT)
    inner = ((S + 20) / 1.3) ** 2 + (T / 6.0) ** 2 <= 1
    ic.paint(inner, ramp(IRON, np.clip(0.7 - 0.35 * T / 6, 0, 0.99)))
    # цука: тёмная оплётка с ромбами светлой кожи ската
    tsuka = F.box(-39, -22, -2.5, 2.5)
    ic.paint(tsuka, cyl_ramp(F, CORD, 2.5), OUT)
    P_ = 4.24
    ph = ((S + 22) % P_) - P_ / 2
    dia = tsuka & (np.abs(T) * 1.05 + np.abs(ph) <= 1.75)
    ic.paint(dia, ramp(IVORY, np.clip(0.75 - 0.3 * T / 2.5, 0, 0.99)))
    band(ic, F, -41.2, -39, 2.7, GOLD)
    ic.sparkle(*map(int, F.xy(26, -8.5)), size=1)
    return ic


def w_fists():
    ic = Icon()
    F = ic.frame(45, shift=-5)
    S, T = F.S, F.T
    MID = [STEEL[0], STEEL[1], STEEL[2], STEEL[3], STEEL[4]]
    # наруч (кожа + стальные кольца)
    hw_c = 7.6 + 1.4 * np.clip((-S - 20) / 14, 0, 1)
    cuff = (S >= -36) & (S <= -9) & (np.abs(T) <= hw_c)
    ic.paint(cuff, ramp(LEATHER, lam_v(F.cyl(hw_c))), OUT)
    for s0 in (-36.5, -23):
        ring = (S >= s0) & (S <= s0 + 2.8) & (np.abs(T) <= hw_c + 0.8)
        ic.paint(ring, ramp(GOLD, lam_v(F.cyl(hw_c + 0.8)) * 0.85 + 0.1), OUT)
    # кулак: тыл кисти + четыре согнутых пальца (скруглённые костяшки спереди)
    fist_hw = 11.2
    back = (S >= -11) & (S <= 6) & (np.abs(T) <= fist_hw)
    back &= ~((S < -7) & (np.abs(T) > fist_hw - 3) & ((S + 7) ** 2 + (np.abs(T) - fist_hw + 3) ** 2 > 9))
    ic.paint(back, ramp(MID, np.clip(lam_v(F.cyl(fist_hw)) * 0.8 + 0.12, 0, 0.99)), OUT)
    for tg in (-8.4, -2.8, 2.8, 8.4):
        fg = F.box(4, 11.5, tg - 2.7, tg + 2.7) | F.circ(11.5, tg, 2.7)
        v = 0.62 - 0.3 * (T - tg) / 2.7 - 0.12 * tg / 9
        ic.paint(fg, ramp(MID, np.clip(v, 0, 0.99)), OUT)
    # пластина на тыле кисти с заклёпкой
    plate = F.box(-8, 2.5, -6.5, 6.5)
    ic.paint(plate, ramp(MID, np.clip(0.85 - 0.45 * (T + 6.5) / 13, 0, 0.99)), OUT)
    ic.paint(F.circ(-2.8, 0, 2.1), ramp(GOLD, np.clip(0.85 - 0.3 * T / 2, 0, 0.99)), OUT)
    # большой палец поверх пальцев (сверху-слева)
    thumb = ic.seg(F.xy(-4, -11.0), F.xy(7.0, -5.6), 2.6)
    ic.paint(thumb, ramp(MID, np.clip(0.9 - 0.35 * (T + 9) / 4, 0, 0.99)), OUT)
    # шипы на костяшках
    for tg in (-8.4, -2.8, 2.8, 8.4):
        sp = (S >= 13) & (S <= 20.5) & (np.abs(T - tg) <= 2.0 * (20.5 - S) / 7.5)
        idx = np.where(T < tg - 0.2, 4, 2)
        idx = np.where(S > 18.5, 5, idx)
        ic.paint(sp, np.array(STEEL, np.uint8)[idx], OUT)
    return ic


def w_whip():
    ic = Icon()
    F = ic.frame(45, shift=0)
    S, T = F.S, F.T
    # плеть: кольца из толстого шнура
    rope_hw = 1.6
    coils = [((37.5, 28.5), 15.5, 12.0), ((36.0, 30.0), 12.0, 9.2), ((38.5, 27.0), 18.5, 14.5)]
    yy, xx = ic.Y, ic.X

    def ring(c, rx, ry, tilt):
        a = math.radians(tilt)
        dx, dy = xx - c[0], yy - c[1]
        u = dx * math.cos(a) + dy * math.sin(a)
        w = -dx * math.sin(a) + dy * math.cos(a)
        rr = np.sqrt((u / rx) ** 2 + (w / ry) ** 2)
        return np.abs(rr - 1) * min(rx, ry), u, w

    braid = ((np.floor(xx) + 2 * np.floor(yy)) % 4 == 0)
    for (c, rx, ry) in coils:
        d, u, w = ring(c, rx, ry, -40)
        m = d <= rope_hw
        v = 0.62 - 0.3 * (d * np.sign(np.sqrt((u / rx) ** 2 + (w / ry) ** 2) - 1)) / rope_hw
        v = v - 0.25 * ((xx - c[0]) + (yy - c[1])) / (rx + ry)
        col = ramp(LEATHER, np.clip(v, 0, 1))
        col = np.where(braid[..., None], ramp(LEATHER, np.clip(v - 0.3, 0, 1)), col)
        ic.paint(m, col, OUT)
    # хвост с «хлопушкой»
    tail = ic.seg((47, 17), (55, 8), 0.9) | ic.seg((55, 8), (58.5, 5.5), 0.6)
    ic.paint(tail, LEATHER[3], OUT)
    ic.px([(59, 4), (60, 5), (59, 6), (60, 3)], IVORY[3])
    # переход от рукояти к кольцам
    neck = ic.seg(F.xy(-21, 0), (23.5, 34), 1.7)
    ic.paint(neck, ramp(LEATHER, 0.55), OUT)
    # рукоять
    grip(ic, F, -38, -20, 2.6, WOOD, stripes=True)
    band(ic, F, -21, -18.5, 2.9, GOLD)
    band(ic, F, -40.5, -37.5, 2.9, GOLD)
    ic.paint(F.circ(-41.2, 0, 1.6), GOLD[2], OUT)
    return ic


def w_crossbow():
    ic = Icon()
    F = ic.frame(45, shift=4)
    S, T = F.S, F.T
    # ложе
    hw = np.where(S < -24, 3.2 + 1.6 * np.clip((-24 - S) / 14, 0, 1), 2.9)
    stock = (S >= -38) & (S <= 18) & (np.abs(T) <= hw)
    ic.paint(stock, ramp(WOOD, lam_v(F.cyl(hw))), OUT)
    ic.paint(stock & (np.abs(T) < 0.36) & (S > -20), WOOD[1])
    ic.paint(F.box(-38.5, -36.5, -4.9, 4.9), ramp(IRON, 0.55), OUT)
    # спусковой крючок (вниз-вправо)
    trig = ic.seg(F.xy(-15, 3), F.xy(-19, 7.5), 1.0)
    ic.paint(trig, IRON[3], OUT)
    # дуга
    TT = 22.0
    sp = 12.5 - 7.0 * (T / TT) ** 2
    th = 1.9 - 0.7 * np.abs(T) / TT
    prod = (np.abs(S - sp) <= th) & (np.abs(T) <= TT)
    # тетива: от концов к замку
    nut = (-7.0, 0.0)
    for sg in (-1, 1):
        a, b = F.xy(12.5 - 7.0, sg * (TT - 0.6)), F.xy(*nut)
        ic.paint(ic.seg(a, b, 0.5), IVORY[3])
    ic.paint(prod, ramp(STEEL, np.clip(0.75 - 0.3 * (S - sp) / 2 - 0.25 * T / TT, 0, 1)), OUT)
    for sg in (-1, 1):
        ic.paint(F.circ(12.5 - 7.0 + 0.4, sg * (TT - 0.3), 1.5), GOLD[3 if sg < 0 else 2], OUT)
    # болт
    bolt = (np.abs(T) < 0.6) & (S >= -6) & (S <= 30)
    ic.paint(bolt, ramp(WOOD, np.where(T < 0, 0.9, 0.7)), OUT)
    head = (S >= 29) & (S <= 37) & (np.abs(T) <= 2.6 * (37 - S) / 8)
    ic.paint(head, blade_cols(F, 2.6 * np.clip((37 - S) / 8, 0.1, 1)), OUT)
    fl = (S >= -5) & (S <= 0) & (np.abs(T) <= 0.6 + 1.6 * (0 - S) / 5) & (np.abs(T) > 0.5)
    ic.paint(fl, RED[3], OUT)
    ic.paint(F.box(-8, -6, -3.0, 3.0), ramp(IRON, 0.6), OUT)
    band(ic, F, 10.3, 14.6, 3.4, IRON)
    return ic


def w_chakram():
    ic = Icon()
    cx = cy = 32.0
    dx, dy = ic.X - cx, ic.Y - cy
    rho = np.sqrt(dx * dx + dy * dy)
    phi = np.arctan2(-dy, dx)
    R0, R1 = 11.0, 18.5
    lit = (dx * L3[0] + dy * L3[1]) / np.maximum(rho, 1e-3)      # >0 — сторона к свету
    # зубцы-лезвия, закрученные по кругу (все в одну сторону)
    for k in range(8):
        th = k * math.pi / 4
        dphi = (phi - th + math.pi) % (2 * math.pi) - math.pi
        u = np.clip((rho - 16.0) / (28.5 - 16.0), 0, 1)
        lo = -0.42 + 0.60 * u            # задняя (вогнутая) кромка уходит вперёд
        hi = 0.20 - 0.02 * u + 0.0 * u   # передняя кромка почти радиальная
        hi = np.maximum(hi, lo)
        m = (rho >= 16.0) & (rho <= 28.5) & (dphi >= lo) & (dphi <= hi)
        cut = (dphi - lo) / np.maximum(hi - lo, 1e-3)
        v = np.where(cut < 0.4, 0.88, 0.5) + 0.12 * lit
        ic.paint(m, ramp(STEEL, np.clip(v, 0, 0.99)), OUT)
    ring = (rho >= R0) & (rho <= R1)
    mid, half = (R0 + R1) / 2, (R1 - R0) / 2
    u = np.clip((rho - mid) / half, -1, 1)
    nx = u * dx / np.maximum(rho, 1e-3)
    ny = u * dy / np.maximum(rho, 1e-3)
    nz = np.sqrt(1 - u * u)
    lam = nx * L3[0] + ny * L3[1] + nz * L3[2]
    RING = [STEEL[0], STEEL[1], STEEL[2], STEEL[3], STEEL[4]]
    ic.paint(ring, ramp(RING, lam_v(lam, -0.8, 1.15)), OUT)
    # гравировка по средней линии кольца
    ic.paint(ring & (np.abs(rho - mid) < 0.55), ramp(IRON, np.clip(0.35 + 0.45 * lit, 0, 0.99)))
    # кожаная обмотка-хват (внизу слева)
    ang = np.degrees(phi) % 360
    wrap = ring & (ang > 200) & (ang < 250)
    v = lam_v(lam, -0.8, 1.15)
    col = np.where(((np.round(ang / 7) % 2) == 0)[..., None], ramp(LEATHER, v * 0.5), ramp(LEATHER, v))
    ic.paint(wrap, col, OUT)
    ic.px([(22, 22), (21, 23), (23, 21)], STEEL[5])
    return ic


def w_tome():
    ic = Icon()
    ang = 26.565  # наклон 2:1 — ровные ступеньки
    a = math.radians(ang)
    cx, cy = 31.0, 33.0
    ux, uy = math.cos(a), -math.sin(a)       # вдоль ширины книги (вправо-вверх)
    vx, vy = math.sin(a), math.cos(a)        # вдоль высоты книги (вниз)
    dx, dy = ic.X - cx, ic.Y - cy
    U = dx * ux + dy * uy
    V = dx * vx + dy * vy
    W, H = 13.0, 17.0
    # блок страниц (сдвинут вправо-вниз — видна толщина)
    pages = (U >= -W + 3) & (U <= W + 3.2) & (V >= -H + 2.5) & (V <= H + 3.2)
    lines = ((np.floor(U * 1.4) % 2) == 0)
    pc = np.where(lines[..., None], ramp(PAGE, 0.55), ramp(PAGE, 0.85))
    ic.paint(pages, pc, OUT)
    back = (U >= -W + 3) & (U <= W + 3.2) & (V >= H + 2.0) & (V <= H + 3.6)
    ic.paint(back, ramp(LEATHER, 0.3))
    # закладка
    rib = (np.abs(U - 5) <= 1.3) & (V >= H) & (V <= H + 8.5)
    ic.paint(rib, np.where((U < 5)[..., None], np.array(RED[3], np.uint8), np.array(RED[2], np.uint8)), OUT)
    # обложка
    cover = (U >= -W) & (U <= W) & (V >= -H) & (V <= H)
    v = 0.62 - 0.12 * (U / W) - 0.12 * (V / H)
    ic.paint(cover, ramp(LEATHER, v), OUT)
    # корешок
    spine = cover & (U < -W + 3.6)
    sv = np.where(U < -W + 1.2, 0.85, 0.42)
    ic.paint(spine, ramp(LEATHER, sv))
    for vv in (-11, -4, 4, 11):
        ic.paint(spine & (np.abs(V - vv) < 0.8), GOLD[2])
    # рамка-тиснение
    frame_m = cover & ~spine & (((np.abs(U - 1.8) > 8.3) & (np.abs(U - 1.8) < 9.4) & (np.abs(V) < 14.5)) |
                                ((np.abs(V) > 13.4) & (np.abs(V) < 14.5) & (np.abs(U - 1.8) < 9.4)))
    ic.paint(frame_m, GOLD[2])
    # уголки
    for (uu, vv) in ((W, -H), (W, H)):
        cm = cover & (np.abs(U - uu) + np.abs(V - vv) <= 5.0)
        ic.paint(cm, ramp(GOLD, 0.75 - 0.15 * np.sign(vv)), OUT)
    # медальон с камнем
    med = (np.abs(U - 1.8) ** 2 + np.abs(V) ** 2) <= 5.6 ** 2
    mx, my = cx + 1.8 * ux, cy + 1.8 * uy
    ic.paint(med & cover, ramp(GOLD, lam_v(ic.sph(mx, my, 5.6), -0.5, 1.0)), OUT)
    gem = (np.abs(U - 1.8) + np.abs(V)) <= 3.0
    ic.paint(gem, ramp(CRYST, lam_v(ic.sph(mx, my, 3.2), -0.6, 1.0) * 0.9 + 0.1), OUT)
    ic.px([(round(mx - 1), round(my - 1))], WHITE)
    ic.glow((255, 230, 140), radius=3, alpha=120)
    ic.sparkle(10, 12, 2, GOLD[4], WHITE)
    ic.sparkle(55, 44, 1, GOLD[4])
    ic.sparkle(52, 9, 1, GOLD[3])
    return ic


WEAPONS = {
    'w_cls_sword': w_sword, 'w_cls_dagger': w_dagger, 'w_cls_mace': w_mace, 'w_cls_spear': w_spear,
    'w_cls_hammer': w_hammer, 'w_cls_bow': w_bow, 'w_cls_staff': w_staff, 'w_cls_wand': w_wand,
    'w_cls_axe': w_axe, 'w_cls_scythe': w_scythe, 'w_cls_katana': w_katana, 'w_cls_fists': w_fists,
    'w_cls_whip': w_whip, 'w_cls_crossbow': w_crossbow, 'w_cls_chakram': w_chakram, 'w_cls_tome': w_tome,
}


# ---------------------------------------------------------------- броня (вид спереди)
ROBE = P('#1a1440', '#2c226e', '#42369c', '#5e50c2', '#8577e0')
HIDE = P('#2e1a12', '#4e2d1b', '#74462a', '#9a6239', '#bf8450')
JADE = P('#10282a', '#1b4945', '#2a6d62', '#43937e', '#6fbd9d', '#a9e3c4')
NIGHT = P('#0d0a24', '#1a1546', '#29226c', '#3b3594', '#5554bd', '#7c7fe0')


def sym(half):
    """Левая половина контура (сверху вниз) → симметричный многоугольник относительно x=32."""
    return half + [(64 - x, y) for x, y in reversed(half)]


def side_light(ic, base, k=0.28):
    """Свет сверху-слева: левая сторона светлее, низ темнее."""
    return base - k * (ic.X - 32) / 32 - 0.12 * (ic.Y - 32) / 32


def box(ic, x0, x1, y0, y1):
    return (ic.X >= x0) & (ic.X <= x1) & (ic.Y >= y0) & (ic.Y <= y1)


def ell(ic, cx, cy, rx, ry):
    return ((ic.X - cx) / rx) ** 2 + ((ic.Y - cy) / ry) ** 2 <= 1


def e_robe():
    ic = Icon()
    X, Y = ic.X, ic.Y
    # капюшон, откинутый за спину
    ic.paint(ell(ic, 32, 11, 13.5, 7.0), ramp(ROBE, np.clip(side_light(ic, 0.35), 0, 0.99)))
    # широкие рукава-колокола с золотыми манжетами
    for sg in (-1, 1):
        sl = [(32 + sg * 12, 12), (32 + sg * 19, 15), (32 + sg * 27, 38), (32 + sg * 26, 47),
              (32 + sg * 15, 45), (32 + sg * 12, 26)]
        m = ic.poly(sl)
        v = side_light(ic, 0.5) - 0.15 * (sg > 0)
        ic.paint(m, ramp(ROBE, np.clip(v, 0, 0.99)), OUT)
        cuff = m & ~ic.poly([(x, y - 3) for x, y in sl]) & (Y > 38)
        ic.paint(cuff, ramp(GOLD, np.clip(0.75 - 0.3 * sg, 0, 0.99)))
    half = [(23, 9), (18, 15), (16, 38), (11, 58), (18, 60), (25, 59), (32, 60)]
    body = ic.poly(sym(half[:-1]))
    v = side_light(ic, 0.62)
    v = np.where(((np.abs(X - 23) < 0.6) | (np.abs(X - 41) < 0.6)) & (Y > 34), v - 0.3, v)   # складки
    v = np.where((np.abs(X - 24) < 0.6) & (Y > 36), v + 0.15, v)
    ic.paint(body, ramp(ROBE, np.clip(v, 0, 0.99)), OUT)
    # подол: золотая кайма
    hem = body & ~ic.poly([(x, y - 3) for x, y in sym(half[:-1])])
    ic.paint(hem & (Y > 50), ramp(GOLD, np.clip(0.8 - 0.4 * (X - 11) / 42, 0, 0.99)))
    # вырез и центральная планка
    ic.paint(ic.poly([(26, 9), (38, 9), (32, 19)]), ROBE[0])
    trim = (np.abs(X - 32) < 1.6) & (Y > 18) & body
    ic.paint(trim, ramp(GOLD, np.where(X < 32, 0.85, 0.55)))
    for y in (24, 37, 45, 53):
        ic.px([(31, y), (32, y)], CRYST[3])
    col = ic.seg((26, 9), (32, 19), 0.9) | ic.seg((38, 9), (32, 19), 0.9)
    ic.paint(col, ramp(GOLD, np.clip(0.9 - 0.4 * (X - 26) / 12, 0, 0.99)))
    # пояс с пряжкой-камнем
    belt = body & (Y >= 29) & (Y <= 32)
    ic.paint(belt, ramp(GOLD, np.clip(0.8 - 0.4 * (X - 16) / 32 - 0.15 * (Y - 29), 0, 0.99)), OUT)
    gem = (np.abs(X - 32) + np.abs(Y - 30.5) <= 3.3)
    ic.paint(gem, ramp(CRYST, np.clip(0.95 - 0.12 * (X - 29) - 0.1 * (Y - 28), 0, 0.99)), OUT)
    ic.sparkle(22, 47, 1, GOLD[4])
    ic.sparkle(42, 42, 1, GOLD[3])
    return ic


def e_leather():
    ic = Icon()
    X, Y = ic.X, ic.Y
    body = ic.poly(sym([(24, 8), (17, 11), (15, 20), (16, 44), (17, 46)]))
    ic.paint(body, ramp(HIDE, np.clip(side_light(ic, 0.6), 0, 0.99)), OUT)
    # V-вырез с рубахой
    ic.paint(ic.poly([(25, 8), (39, 8), (32, 18)]), ramp(IVORY, np.clip(0.75 - 0.3 * (X - 25) / 14, 0, 0.99)), OUT)
    # шнуровка
    ic.paint((np.abs(X - 32) < 0.5) & (Y > 18) & (Y < 35), HIDE[0])
    for y in range(19, 33, 3):
        ic.px([(30, y), (34, y), (31, y + 1), (33, y + 1), (32, y + 2)], IVORY[3])
    # юбка из полос под ремнём
    for i, x0 in enumerate((16, 24, 33, 41)):
        flap = ic.poly([(x0, 40), (x0 + 7, 40), (x0 + 7, 55), (x0 + 5.5, 58), (x0 + 1.5, 58), (x0, 55)])
        v = 0.62 - 0.12 * i - 0.2 * (Y - 40) / 18
        ic.paint(flap, ramp(HIDE, np.clip(v, 0, 0.99)), OUT)
        ic.paint(flap & (np.abs(X - (x0 + 3.5)) < 0.5) & (Y < 56) & ((np.floor(Y) % 2) == 0), HIDE[4])
    # ремень с пряжкой
    ic.paint(box(ic, 15, 49, 36, 41), ramp(HIDE, np.clip(0.35 - 0.2 * (X - 15) / 34, 0, 0.99)), OUT)
    ic.paint(box(ic, 28, 36, 35, 42), ramp(GOLD, np.clip(0.85 - 0.35 * (X - 28) / 8, 0, 0.99)), OUT)
    ic.paint(box(ic, 30, 34, 37, 40), HIDE[0])
    ic.paint((np.abs(Y - 38.5) < 0.6) & (X > 30) & (X < 34.5), GOLD[3])
    # наплечники со строчкой и клёпкой
    for sg in (-1, 1):
        cx = 32 + sg * 17
        pad = ell(ic, cx, 15, 9.5, 7.5) & (Y < 21)
        v = 0.75 - 0.28 * (X - cx) / 9 - 0.3 * (Y - 9) / 12 - 0.12 * (sg > 0)
        ic.paint(pad, ramp(HIDE, np.clip(v, 0, 0.99)), OUT)
        st = pad & ell(ic, cx, 15, 7.5, 5.5) & ~ell(ic, cx, 15, 6.5, 4.5) & (Y < 19)
        ic.paint(st & ((np.floor(X) + np.floor(Y)) % 2 == 0), HIDE[4])
        ic.px([(cx - 1, 13)], GOLD[4])
        ic.px([(cx, 13)], GOLD[2])
    # строчка по краю корпуса
    edge = erode(body) & ~erode(erode(erode(body)))
    ic.paint(edge & (Y > 21) & (Y < 35) & ((np.floor(Y) % 2) == 0), HIDE[4])
    return ic


def e_plate():
    ic = Icon()
    X, Y = ic.X, ic.Y
    # наплечники (за корпусом), по три пластины
    for sg in (-1, 1):
        cx = 32 + sg * 18.5
        for i, (yy, rx, ry) in enumerate(((27, 8.5, 4.5), (23.5, 9.5, 5), (18, 10, 7.5))):
            m = ell(ic, cx, yy, rx, ry) & (Y < yy + (2.5 if i < 2 else 5))
            v = 0.72 - 0.3 * (X - cx) / rx - 0.25 * (Y - (yy - ry)) / (2 * ry) - 0.1 * (sg > 0) - 0.08 * (2 - i)
            ic.paint(m, ramp(STEEL, np.clip(v, 0, 0.99)), OUT)
        trim = ell(ic, cx, 18, 10, 7.5) & ~ell(ic, cx, 18, 8.8, 6.3) & (Y < 18)
        ic.paint(trim, ramp(GOLD, np.clip(0.85 - 0.3 * (X - cx) / 10 - 0.2 * (sg > 0), 0, 0.99)))
    # набедренные пластины
    # набедренные пластины: дугами, провисают к центру (рисуем снизу вверх — верхняя перекрывает)
    for i, (y0, hw_) in reversed(list(enumerate(((42, 13.5), (47, 14.5), (52, 15.0))))):
        yb = y0 + 1.0 + 0.02 * (hw_ ** 2 - (X - 32) ** 2)
        m = (np.abs(X - 32) <= hw_) & (Y >= yb - 1) & (Y <= yb + 5.5)
        v = side_light(ic, 0.6 - 0.06 * i)
        v = np.where(Y > yb + 4.0, v - 0.22, v)
        v = np.where(Y < yb + 0.6, v + 0.15, v)
        ic.paint(m, ramp(STEEL, np.clip(v, 0, 0.99)), OUT)
        ic.px([(32 - hw_ + 2, int(yb[0, int(32 - hw_ + 2)]) + 2)], STEEL[5])
    # кираса
    body = ic.poly(sym([(26, 9), (20, 12), (17, 22), (18, 36), (22, 45), (32, 49)]))
    nx, ny = (X - 32) / 18, (Y - 26) / 30
    nz = np.sqrt(np.clip(1 - nx * nx - ny * ny, 0, 1))
    lam = nx * L3[0] + ny * L3[1] + nz * L3[2]
    v = lam_v(lam, -0.3, 1.0) * 0.8 + 0.08
    v = np.where(X >= 32.5, v - 0.18, v)
    ic.paint(body, ramp(STEEL, np.clip(v, 0, 0.99)), OUT)
    ic.paint(body & (np.abs(X - 31.5) < 0.5) & (Y > 13), STEEL[5])
    ic.paint(body & (np.abs(X - 32.5) < 0.5) & (Y > 13), STEEL[1])
    # грудные дуги
    for sg in (-1, 1):
        cxx = 32 + sg * 8
        arc = ell(ic, cxx, 25, 8, 5) & ~ell(ic, cxx, 25, 8 * 0.84, 5 * 0.84) & (Y > 25)
        ic.paint(arc & body, STEEL[1] if sg > 0 else STEEL[2])
    # горжет и золотая кайма ворота
    gor = ell(ic, 32, 10, 8.5, 4)
    ic.paint(gor, ramp(IRON, np.clip(0.75 - 0.4 * (X - 24) / 17, 0, 0.99)), OUT)
    rim = gor & ~ell(ic, 32, 9, 6.5, 2.5) & (Y > 10)
    ic.paint(rim, ramp(GOLD, np.clip(0.9 - 0.4 * (X - 24) / 17, 0, 0.99)))
    # эмблема
    emb = (np.abs(X - 32) + np.abs(Y - 34) * 0.8 <= 4.2)
    ic.paint(emb, ramp(GOLD, np.clip(0.9 - 0.12 * (X - 28) - 0.06 * (Y - 30), 0, 0.99)), OUT)
    ic.px([(31, 33)], WHITE)
    for x, y in ((21, 15), (19, 24), (20, 33), (43, 15), (45, 24), (44, 33), (26, 44), (38, 44)):
        ic.px([(x, y)], STEEL[5] if x < 32 else STEEL[3])
    return ic


def e_scale():
    ic = Icon()
    X, Y = ic.X, ic.Y
    body = ic.poly(sym([(24, 9), (19, 10), (11, 15), (6, 28), (13, 31), (16, 25), (17, 55)]))
    ic.paint(body, ramp(JADE, 0.2), OUT)
    # чешуя: ряды «черепицы» снизу вверх — верхний ряд перекрывает нижний, у каждой чешуйки тёмная кромка
    cw, step, chh = 8, 5, 7
    rows = list(range(11, 56, step))
    for ri, yt in enumerate(reversed(rows)):
        off = (cw / 2) if (len(rows) - 1 - ri) % 2 else 0
        for xc in np.arange(32 - 5 * cw + off, 32 + 5 * cw + off + 1, cw):
            r_ = cw / 2
            yc = yt + chh - r_
            m = (np.abs(X - xc) <= r_) & (Y >= yt) & (Y <= yt + chh)
            m &= (Y <= yc) | ((X - xc) ** 2 + (Y - yc) ** 2 <= r_ * r_)
            m &= body
            if not m.any():
                continue
            v = side_light(ic, 0.72, 0.3) - 0.38 * (Y - yt) / chh - 0.12 * (X - xc) / r_
            col = ramp(JADE, np.clip(v, 0, 0.99))
            ic.paint(m, col, JADE[0])
            for hx in (xc - 2, xc - 1):
                if 0 <= hx < N and m[int(yt + 1), int(hx)]:
                    ic.px([(hx, yt + 1)], JADE[5])
    # ворот и кайма рукавов
    ic.paint(ell(ic, 32, 9, 9, 5) & body, ramp(GOLD, np.clip(0.85 - 0.4 * (X - 23) / 18, 0, 0.99)), OUT)
    ic.paint(ell(ic, 32, 8, 6, 3.2), JADE[0])
    for sg in (-1, 1):
        cuff = body & ic.seg((32 + sg * 26, 28.5), (32 + sg * 19.5, 30.5), 1.4)
        ic.paint(cuff, ramp(GOLD, 0.8 if sg < 0 else 0.5))
    # ремень
    ic.paint(body & (Y >= 39) & (Y <= 42), ramp(HIDE, np.clip(0.55 - 0.3 * (X - 17) / 30, 0, 0.99)), OUT)
    ic.paint(box(ic, 29, 35, 38, 43), ramp(GOLD, np.clip(0.85 - 0.35 * (X - 29) / 6, 0, 0.99)), OUT)
    ic.paint(box(ic, 31, 33, 40, 41), HIDE[0])
    ic.paint(body & (Y >= 53), ramp(GOLD, np.clip(0.8 - 0.4 * (X - 17) / 30, 0, 0.99)))
    return ic


def e_mantle():
    ic = Icon()
    X, Y = ic.X, ic.Y
    rng = np.random.RandomState(7)
    # плащ: широкий, с волнистым подолом
    half = [(25, 8), (19, 12), (13, 26), (8, 44), (5, 55), (11, 58), (17, 55), (24, 59), (32, 56)]
    cape = ic.poly(sym(half[:-1]))
    v = side_light(ic, 0.5, 0.35)
    v = np.where((np.sin((X - 32) * 0.55 + (Y - 30) * 0.05) > 0.75) & (Y > 26), v - 0.18, v)
    ic.paint(cape, ramp(NIGHT, np.clip(v, 0, 0.99)), OUT)
    # распахнутые полы: видна тёмная звёздная подкладка
    lining = ic.poly([(32, 16), (36, 22), (38, 40), (40, 57), (32, 56), (24, 59), (26, 40), (28, 22)])
    ic.paint(lining, ramp(NIGHT, np.clip(0.18 - 0.1 * (Y - 16) / 40, 0, 0.99)), OUT)
    for _ in range(26):
        x, y = rng.randint(8, 56), rng.randint(14, 56)
        if cape[y, x]:
            ic.px([(x, y)], [WHITE, GOLD[4], NIGHT[5], CRYST[4]][rng.randint(4)])
    for x, y in ((31, 30), (34, 44), (16, 40), (45, 30)):
        ic.sparkle(x, y, 1, GOLD[4], WHITE)
    # созвездие на левой поле
    pts = [(14, 47), (18, 43), (21, 47), (24, 44)]
    for a, b in zip(pts, pts[1:]):
        ic.paint(ic.seg((a[0] + 0.5, a[1] + 0.5), (b[0] + 0.5, b[1] + 0.5), 0.35) & cape, NIGHT[4])
    ic.px(pts, GOLD[4])
    # золотая кайма подола
    hem = cape & ~ic.poly([(x, y - 2.2) for x, y in sym(half[:-1])])
    ic.paint(hem & (Y > 40), ramp(GOLD, np.clip(0.85 - 0.45 * (X - 5) / 54, 0, 0.99)))
    # стоячий воротник
    collar = ic.poly(sym([(22, 3), (19, 6), (21, 13)]) + [(32, 16)])
    ic.paint(collar, ramp(NIGHT, np.clip(side_light(ic, 0.75, 0.4), 0, 0.99)), OUT)
    inner = ic.poly(sym([(23.5, 4.5), (21, 7), (22.5, 12)]) + [(32, 14.5)])
    ic.paint(collar & ~inner, ramp(GOLD, np.clip(0.9 - 0.4 * (X - 19) / 26, 0, 0.99)))
    # застёжка-полумесяц с камнем
    moon = ic.disk(32, 17, 5.2) & ~ic.disk(34.2, 15.6, 4.2)
    ic.paint(moon, ramp(GOLD, np.clip(0.9 - 0.08 * (X - 27) - 0.05 * (Y - 12), 0, 0.99)), OUT)
    ic.paint(ic.disk(34.5, 17.5, 1.9), ramp(CRYST, np.clip(0.95 - 0.15 * (X - 33) - 0.15 * (Y - 16), 0, 0.99)), OUT)
    ic.px([(34, 17)], WHITE)
    return ic


ARMOR = {'e_robe': e_robe, 'e_leather': e_leather, 'e_plate': e_plate, 'e_scale': e_scale, 'e_mantle': e_mantle}


# ---------------------------------------------------------------- предметы забега
FIRE = P('#3a0610', '#7a1012', '#c0261a', '#ee5420', '#ff9030', '#ffcf55', '#fff4c4')
LEAF = P('#0f2c1a', '#195a2a', '#26893a', '#45b84c', '#86e070', '#d6ffb0')
BOMB = P('#0c0c16', '#1a1a2c', '#2b2c42', '#43465f', '#666b88')
GLASS = P('#4f7d90', '#86b7c6', '#c4e7ee', '#f0fcff')


def i_rage():
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx, cy, r = 32, 34, 18.5
    dx, dy = X - cx, Y - cy
    rho = np.sqrt(dx * dx + dy * dy)
    ang = np.arctan2(dy, dx)
    # языки пламени над шаром
    for (x0, h, w) in ((24, 13, 4.5), (32, 17, 5.5), (40, 12, 4.2), (18, 7, 3.0), (46, 7, 3.0)):
        top = cy - r - h + 9
        u = np.clip((Y - top) / (cy - top), 0, 1)
        sway = 1.6 * np.sin(u * 3.1)
        m = (np.abs(X - x0 - sway) <= w * u ** 0.7) & (Y >= top) & (Y < cy)
        ic.paint(m, ramp(FIRE, np.clip(0.45 + 0.4 * u - 0.25 * np.abs(X - x0 - sway) / (w + 0.1), 0, 0.99)))
    orb = rho <= r
    swirl = np.sin(ang * 3 + rho * 0.35)
    v = 0.3 + 0.55 * np.clip(1 - rho / r, 0, 1) + 0.1 * swirl + 0.18 * ic.sph(cx, cy, r)
    ic.paint(orb, ramp(FIRE, np.clip(v, 0, 0.99)), OUT)
    ic.paint(ell(ic, cx - 7, cy - 9, 3.6, 2.3), FIRE[6])
    ic.px([(cx - 11, cy - 4), (cx - 11, cy - 3)], FIRE[5])
    ic.glow((255, 120, 40), radius=4, alpha=150)
    for (x, y) in ((10, 20), (54, 24), (50, 54), (12, 50)):
        ic.sparkle(x, y, 1, FIRE[5], FIRE[6])
    return ic


def i_armor():
    ic = Icon()
    X, Y = ic.X, ic.Y

    def shard(pts, light=0.0):
        m = ic.poly(pts)
        xs = [p[0] for p in pts]
        xl, xr = min(xs), max(xs)
        xm = (xl + xr) / 2
        top_y = min(p[1] for p in pts)
        v = np.where(X < xm - (xr - xl) * 0.18, 0.78, np.where(X < xm + (xr - xl) * 0.12, 0.58, 0.32))
        v = np.where(Y < top_y + (xr - xl) * 0.55, v + 0.18, v)
        ic.paint(m, ramp(CRYST, np.clip(v + light, 0, 0.99)), OUT)
        return m

    shard([(13, 25), (19, 22), (24, 30), (23, 54), (17, 57), (12, 52)], -0.08)
    shard([(46, 21), (52, 24), (53, 50), (47, 56), (42, 52), (41, 29)], -0.1)
    main = shard([(31, 4), (40, 14), (39, 50), (31, 59), (23, 50), (22, 14)], 0.05)
    ic.paint(main & (np.abs(X - 26.5) < 0.5) & (Y > 16) & (Y < 50), CRYST[5])
    ic.paint(ic.seg((24, 15), (31, 7), 0.5), CRYST[5])
    ic.sparkle(17, 13, 2, CRYST[4], WHITE)
    ic.sparkle(51, 13, 1, CRYST[4])
    ic.sparkle(48, 58, 1, CRYST[3])
    ic.glow((120, 190, 255), radius=3, alpha=110)
    return ic


def i_speed():
    ic = Icon()
    X, Y = ic.X, ic.Y
    # крыло (справа, за колбой)
    feathers = [((40, 30), (60, 13), 3.6), ((41, 34), (61, 22), 3.4), ((41, 38), (59, 31), 3.0), ((40, 41), (55, 39), 2.6)]
    for i, (a, b, r) in enumerate(feathers):
        v = 0.92 - 0.12 * i - 0.25 * (Y - a[1]) / 12
        ic.paint(ic.seg(a, b, r), ramp(IVORY, np.clip(v, 0, 0.99)), OUT)
    ic.paint(ic.seg((40, 30), (58, 15), 0.5), IVORY[4])
    # колба
    flask = ic.disk(28, 42, 15) | box(ic, 22.5, 33.5, 13, 30)
    ic.paint(flask, ramp(GLASS, np.clip(lam_v(ic.sph(28, 42, 15), -0.6, 1.0), 0, 0.99)), OUT)
    liquid = ic.disk(28, 42, 13.2) & (Y >= 35 + 0.6 * np.sin(X * 0.7))
    ic.paint(liquid, ramp(LEAF, np.clip(lam_v(ic.sph(28, 43, 13), -0.6, 1.0) * 0.85 + 0.1, 0, 0.99)))
    ic.paint(liquid & (Y < 36.5 + 0.6 * np.sin(X * 0.7)), LEAF[4])
    for (x, y, rr) in ((24, 46, 1.6), (31, 41, 1.1), (33, 49, 1.3), (22, 40, 0.8)):
        ic.paint(ic.disk(x, y, rr), LEAF[5])
    ic.paint(ic.seg((19, 36), (17, 43), 0.8), WHITE)
    ic.px([(24, 31)], WHITE)
    # горлышко и пробка
    ic.paint(box(ic, 21.5, 34.5, 12, 15), ramp(GOLD, np.clip(0.85 - 0.4 * (X - 21) / 13, 0, 0.99)), OUT)
    cork = box(ic, 23, 33, 4, 12)
    ic.paint(cork, ramp(WOOD, np.clip(0.95 - 0.5 * (X - 23) / 10, 0, 0.99)), OUT)
    ic.paint(cork & ((np.floor(X) + np.floor(Y)) % 4 == 0), WOOD[2])
    # линии скорости
    for (y, x0, x1) in ((24, 3, 12), (31, 1, 10), (52, 3, 11)):
        ic.paint((np.abs(Y - y) < 0.5) & (X > x0) & (X < x1), LEAF[4])
    return ic


def i_bomb():
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx, cy, r = 28, 38, 19
    fuse = ic.seg((41, 24), (46, 15), 1.3) | ic.seg((46, 15), (52, 10), 1.2)
    ic.paint(fuse, ramp(IVORY, np.where((np.floor(X) + np.floor(Y)) % 3 == 0, 0.4, 0.75)), OUT)
    body = ic.disk(cx, cy, r)
    ic.paint(body, ramp(BOMB, lam_v(ic.sph(cx, cy, r), -0.7, 1.05)), OUT)
    # горловина, повёрнутая к фитилю
    F = ic.frame(45, ox=cx, oy=cy)
    ic.paint(F.box(r - 4, r + 3.2, -5.2, 5.2), ramp(IRON, np.clip(lam_v(F.cyl(5.2)) * 0.9 + 0.05, 0, 0.99)), OUT)
    ic.paint(F.box(r + 1.4, r + 3.2, -5.2, 5.2), ramp(GOLD, np.clip(lam_v(F.cyl(5.2)), 0, 0.99)))
    # блик-полумесяц
    ic.paint(ic.disk(cx - 6, cy - 7, 7) & ~ic.disk(cx - 4, cy - 5, 7) & body, BOMB[4])
    ic.paint(ic.disk(cx - 9, cy - 9, 1.6), (200, 210, 240, 255))
    # искра
    sx, sy = 53, 9
    for (dx, dy, L) in ((1, 0, 7), (-1, 0, 6), (0, 1, 6), (0, -1, 7), (1, 1, 4), (-1, -1, 4), (1, -1, 4), (-1, 1, 4)):
        pts = [(sx + dx * k, sy + dy * k) for k in range(1, L)]
        ic.px(pts[:2], FIRE[6])
        ic.px(pts[2:4], FIRE[5])
        ic.px(pts[4:], FIRE[4])
    ic.paint(ic.disk(sx + 0.5, sy + 0.5, 2.3), FIRE[6])
    ic.px([(sx, sy)], WHITE)
    ic.px([(45, 5), (60, 17), (58, 3), (47, 15)], FIRE[5])
    return ic


ITEMS = {'i_rage': i_rage, 'i_armor': i_armor, 'i_speed': i_speed, 'i_bomb': i_bomb}


# ---------------------------------------------------------------- шлемы (вид спереди, по центру)
LACQ = P('#22070e', '#430f19', '#6c1a22', '#99292b', '#c4463a')      # красный лак кабуто
BOLT = P('#5c3a06', '#a5690b', '#dfa616', '#ffd93a', '#fff5a0')      # жёлтые молнии
COPPER = P('#2e130b', '#5b2914', '#8d431f', '#bf6a2e', '#e9a35c')    # медь кузнечного шлема
SOOT = P('#1a1219', '#2c2129', '#41323a', '#5a4748', '#7a6159')      # закопчённое железо
BONE = P('#3a2f2b', '#6a5950', '#9b897a', '#cdbca8', '#f2e8d4')      # рога
HOLY = P('#59607f', '#949dbd', '#c8d0e8', '#eaeefa', '#ffffff')      # белая эмаль
VOID = P('#07050d', '#110e1c', '#1b172b')                            # темнота внутри шлема


def pick(cond, a, b):
    """Карта цветов: a там, где cond, иначе b."""
    return np.where(np.asarray(cond)[..., None], np.array(a, np.uint8), np.array(b, np.uint8))


def hlam(ic, cx, cy, rx, ry):
    """Освещённость шлема-«капсулы»: выше cy — полуэллипсоид купола, ниже — вертикальный цилиндр."""
    nx = np.clip((ic.X - cx) / rx, -1, 1)
    ny = np.clip(np.minimum(ic.Y - cy, 0) / ry, -1, 1)
    nz = np.sqrt(np.clip(1 - nx * nx - ny * ny, 0, 1))
    return nx * L3[0] + ny * L3[1] + nz * L3[2]


def hcol(ic, pal, cx, cy, rx, ry, lo=-0.6, hi=1.0, k=1.0, b=0.0):
    return ramp(pal, np.clip(lam_v(hlam(ic, cx, cy, rx, ry), lo, hi) * k + b, 0, 0.99))


def capsule(ic, cx, cy, rx, ry, y1, rx1=None):
    """Купол (верхняя половина эллипса) + бока вниз до y1; rx1 — полуширина у нижнего края."""
    rx1 = rx if rx1 is None else rx1
    w = rx + (rx1 - rx) * np.clip((ic.Y - cy) / max(y1 - cy, 1), 0, 1)
    dome = ell(ic, cx, cy, rx, ry) & (ic.Y <= cy)
    return dome | ((np.abs(ic.X - cx) <= w) & (ic.Y >= cy) & (ic.Y <= y1))


def meridian(ic, cx, cy, rx, ry, phi, r=0.5, t0=0):
    """Шов/ребро купола: меридиан под азимутом phi (0 — по центру), от края купола (t0°) к макушке."""
    s = math.sin(math.radians(phi))
    pts = [(cx + rx * s * math.cos(math.radians(t)), cy - ry * math.sin(math.radians(t))) for t in range(t0, 91, 5)]
    m = np.zeros((ic.n, ic.n), bool)
    for a, b in zip(pts, pts[1:]):
        m |= ic.seg(a, b, r)
    return m


def star_pts(cx, cy, ro, ri, n=5, rot=90.0):
    pts = []
    for k in range(2 * n):
        a = math.radians(rot + k * 180.0 / n)
        r = ro if k % 2 == 0 else ri
        pts.append((cx + r * math.cos(a), cy - r * math.sin(a)))
    return pts


def rivet(ic, x, y, pal):
    """Заклёпка 2×2: блик сверху-слева, тень снизу-справа."""
    ic.px([(x, y)], pal[-1])
    ic.px([(x + 1, y), (x, y + 1)], pal[len(pal) // 2])
    ic.px([(x + 1, y + 1)], pal[1])


def bez(p0, p1, p2, u):
    a, b, c = (1 - u) ** 2, 2 * (1 - u) * u, u * u
    return (a * p0[0] + b * p1[0] + c * p2[0], a * p0[1] + b * p1[1] + c * p2[1])


def bez_field(ic, p0, p1, p2, steps=72):
    """Для каждого пикселя — ближайшая точка квадратичной кривой Безье: параметр u, знаковое смещение по нормали,
    расстояние и сама нормаль (касательная, повёрнутая по часовой). Нужна для рогов, колпака и т.п."""
    sh = (ic.n, ic.n)
    best = np.full(sh, np.inf)
    U, Sg, NX, NY = np.zeros(sh), np.zeros(sh), np.zeros(sh), np.zeros(sh)
    for i in range(steps + 1):
        u = i / steps
        x, y = bez(p0, p1, p2, u)
        tx = 2 * (1 - u) * (p1[0] - p0[0]) + 2 * u * (p2[0] - p1[0])
        ty = 2 * (1 - u) * (p1[1] - p0[1]) + 2 * u * (p2[1] - p1[1])
        ln = math.hypot(tx, ty) or 1e-9
        nx, ny = -ty / ln, tx / ln
        dx, dy = ic.X - x, ic.Y - y
        d2 = dx * dx + dy * dy
        sel = d2 < best
        best = np.where(sel, d2, best)
        U = np.where(sel, u, U)
        Sg = np.where(sel, dx * nx + dy * ny, Sg)
        NX = np.where(sel, nx, NX)
        NY = np.where(sel, ny, NY)
    return U, Sg, np.sqrt(best), NX, NY


def tube_lam(Sg, w, NX, NY):
    """Ламберт для изогнутой трубки полушириной w (по данным bez_field)."""
    q = np.clip(Sg / np.maximum(w, 1e-3), -1, 1)
    return q * (NX * L3[0] + NY * L3[1]) + np.sqrt(1 - q * q) * L3[2]


def glow_around(ic, m, col, radius=3, alpha=120):
    """Свечение только вокруг маски m (ступенчатая прозрачность), не затирая уже нарисованное."""
    ring = m.copy()
    for k in range(radius):
        nxt = dilate(ring, 8 if k % 2 == 0 else 4)
        band_ = nxt & ~ring & ~ic.solid
        ic.a[band_] = (col[0], col[1], col[2], int(alpha * (1 - k / radius)))
        ring = nxt


def h_cap():
    """Кожаная шапка: купол из клиньев со швами, скатанный околыш со строчкой, наушники на завязках."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx, cy, rx, ry = 32, 37, 21, 24          # макушка на y=13
    # наушники (под околышем) со строчкой по краю и завязками
    for sg in (-1, 1):
        flap = ic.poly([(cx + sg * 20.5, 36), (cx + sg * 11, 36), (cx + sg * 11, 49), (cx + sg * 15, 54),
                        (cx + sg * 19.5, 50)])
        v = 0.55 - 0.3 * (X - cx) / 21 - 0.3 * (Y - 38) / 16
        ic.paint(flap, ramp(HIDE, np.clip(v, 0, 0.99)), OUT)
        inner = erode(erode(flap, 8), 4)
        ring = inner & ~erode(inner, 4) & (Y > 41)
        ic.paint(ring & ((np.floor(X) + np.floor(Y)) % 2 == 0), IVORY[2] if sg < 0 else IVORY[1])
    dome = ell(ic, cx, cy, rx, ry) & (Y <= cy + 1)
    ic.paint(dome, hcol(ic, HIDE, cx, cy, rx, ry, -0.55, 1.0), OUT)
    # швы-клинья
    for phi in (-50, 0, 50):
        ic.paint(dome & meridian(ic, cx, cy, rx, ry, phi, 0.55), HIDE[1])
    # пуговка на макушке
    ic.paint(ic.disk(cx, cy - ry + 1.2, 2.6), ramp(HIDE, np.clip(0.9 - 0.12 * (X - 30) - 0.12 * (Y - 12), 0, 0.99)), OUT)
    # околыш: валик по краю, чуть провисает к середине (вид немного сверху)
    hw = rx + 1.5
    yb = cy + 1.0 + 2.5 * np.clip(1 - ((X - cx) / hw) ** 2, 0, 1)
    brim = (np.abs(X - cx) <= hw) & (np.abs(Y - yb) <= 3.4)
    v = 0.66 - 0.3 * (X - cx) / hw - 0.34 * (Y - yb) / 3.4
    ic.paint(brim, ramp(HIDE, np.clip(v, 0, 0.99)), OUT)
    stitch = brim & (np.abs(Y - yb + 0.4) < 0.5) & ((np.floor(X) % 3) != 0) & (np.abs(X - cx) < hw - 1.5)
    ic.paint(stitch, pick(X < cx + 6, IVORY[3], IVORY[2]))
    return ic


def h_iron():
    """Простой железный шлем: купол с гребнем, обод с заклёпками, наносник, Т-образный вырез лица."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    ax = np.abs(X - 32)
    cx, cy, rx, ry = 32, 31, 19.5, 23        # макушка на y=8
    body = capsule(ic, cx, cy, rx, ry, 56, rx1=21)
    ic.paint(body, hcol(ic, STEEL, cx, cy, rx, ry, -0.6, 1.0, 0.8, 0.04), OUT)
    ic.paint(body & (ax < 1.4) & (Y < 26) & (Y > 9), pick(X < cx, STEEL[4], STEEL[1]))     # гребень
    ic.px([(23, 13), (22, 14), (21, 15), (20, 17)], STEEL[5])                              # блик
    # обод над лицом
    band_ = body & (Y >= 25.5) & (Y <= 31)
    ic.paint(band_, ramp(STEEL, np.clip(0.55 - 0.32 * (X - cx) / rx - 0.3 * (Y - 25.5) / 5.5, 0, 0.99)), STEEL[0])
    for x in (15, 20, 25, 38, 43, 48):
        rivet(ic, x, 27, STEEL)
    # нижняя кромка нащёчников
    ic.paint(body & (Y >= 53), ramp(STEEL, np.clip(0.45 - 0.25 * (X - cx) / rx, 0, 0.99)), STEEL[0])
    # вырез лица: Т-образный, книзу чуть шире
    hwf = 10.5 + 2.5 * np.clip((Y - 34) / 22, 0, 1)
    face = (ax <= hwf) & (Y >= 32.5)
    face &= ~((ax > hwf - 4) & (Y < 36.5) & ((ax - (hwf - 4)) ** 2 + (Y - 36.5) ** 2 > 16))
    face &= body
    ic.paint(face, pick(Y < 39, VOID[0], VOID[1]), OUT)
    for x in (16, 47):
        rivet(ic, x, 47, STEEL)
    # наносник
    nose = (ax <= 2.3 + 0.7 * np.clip((Y - 43) / 4, 0, 1)) & (Y >= 25) & (Y <= 48)
    ic.paint(nose, ramp(STEEL, np.clip(0.8 - 0.32 * (X - cx) / 2.5 - 0.15 * (Y - 25) / 23, 0, 0.99)), OUT)
    ic.px([(30, 34), (30, 35), (30, 36)], STEEL[5])
    return ic


def h_hood():
    """Колпак мага: широкие поля, конус с заломленной макушкой, золотая лента и звёздочка."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    brim = ell(ic, 32, 50, 27, 7)
    ic.paint(brim, ramp(ROBE, np.clip(0.6 - 0.35 * (X - 32) / 27 + 0.1 * (Y - 50) / 7, 0, 0.99)), OUT)
    ic.paint(brim & ~ell(ic, 32, 49.2, 27, 6.2) & (Y > 50), ROBE[1])
    # конус вдоль кривой Безье: от полей вверх, кончик заламывается вправо
    p0, p1, p2 = (32, 48), (29, 6), (54, 13)
    U, Sg, D, NX, NY = bez_field(ic, p0, p1, p2)
    w = 15.5 * (1 - U) ** 0.85 + 0.7
    sag = 2.5 * np.clip(1 - ((X - 32) / 16) ** 2, 0, 1)
    cone = (D <= w) & (Y <= 48 + sag)
    v = lam_v(tube_lam(Sg, w, NX, NY), -0.7, 0.95)
    v = np.where(np.abs(U - 0.6) < 0.012, v - 0.35, v)        # залом
    ic.paint(cone, ramp(ROBE, np.clip(v, 0, 0.99)), OUT)
    ic.paint(cone & (np.abs(U - 0.6) < 0.012), ROBE[0])
    # золотая лента
    band_ = cone & (Y >= 39.5 + sag * 0.8) & (Y <= 44.5 + sag * 0.8)
    ic.paint(band_, ramp(GOLD, np.clip(0.88 - 0.45 * (X - 17) / 30 - 0.12 * (Y - 40) / 6, 0, 0.99)), OUT)
    # звёздочка на тулье и шарик на кончике
    st = ic.poly(star_pts(30.5, 30, 6, 2.6))
    ic.paint(st, ramp(GOLD, np.clip(0.98 - 0.05 * (X - 25) - 0.04 * (Y - 24), 0, 0.99)), OUT)
    ic.px([(29, 29)], WHITE)
    ic.paint(ic.disk(54, 13.5, 2.0), ramp(GOLD, np.clip(0.95 - 0.12 * (X - 52) - 0.12 * (Y - 12), 0, 0.99)), OUT)
    ic.sparkle(11, 28, 2, GOLD[4], WHITE)
    ic.sparkle(49, 30, 1, GOLD[3])
    return ic


def h_kabuto():
    """Кабуто: купол из красного лака с рёбрами, ярусы сикоро, отвороты фукигаэси, золотой полумесяц маэдатэ."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx = 32
    ax = np.abs(X - cx)
    # сикоро: три яруса пластин, каждый ниже и шире (снизу вверх — верхний перекрывает)
    sag = 0.009 * (X - cx) ** 2
    for i, (y0, h, w0, w1) in enumerate(((46, 7, 24.5, 28.5), (41, 7, 21.5, 25.5), (36, 7, 19, 22.5))):
        top, bot = y0 + sag, y0 + h + sag
        hw = w0 + (w1 - w0) * np.clip((Y - top) / h, 0, 1)
        m = (ax <= hw) & (Y >= top) & (Y <= bot)
        v = 0.66 - 0.28 * (X - cx) / 26 - 0.4 * (Y - top) / h
        ic.paint(m, ramp(LACQ, np.clip(v, 0, 0.99)), OUT)
        ic.paint(m & (Y < top + 1.0), LACQ[4])
        lace = m & ((np.floor(X) % 3) == 0) & (Y > top + 2) & (Y < top + 4)
        ic.paint(lace, GOLD[2])
    # вырез лица, в нём — маска мэмпо и ярусы горловой защиты
    face = (ax <= 9.5) & (Y >= 35) & (Y <= 51) & ~((ax > 5.5) & (Y < 39) & ((ax - 5.5) ** 2 + (Y - 39) ** 2 > 16))
    ic.paint(face, VOID[0], OUT)
    thr = (ax <= 9.5) & (Y >= 49.5) & (Y <= 54)
    ic.paint(thr, ramp(LACQ, np.clip(0.75 - 0.3 * (X - cx) / 10 - 0.35 * (Y - 49.5) / 4.5, 0, 0.99)), OUT)
    ic.paint(thr & ((np.floor(X) % 3) == 1) & (np.abs(Y - 52) < 0.6), GOLD[2])
    menpo = (ax <= 8 - 0.4 * np.clip(Y - 46, 0, None)) & (Y >= 42) & (Y <= 51) & ell(ic, cx, 47, 8.5, 6.5)
    ic.paint(menpo, ramp(IRON, np.clip(0.55 - 0.3 * (X - cx) / 8 - 0.25 * (Y - 42) / 9, 0, 0.99)), OUT)
    ic.paint(menpo & (ax <= 4) & (np.abs(Y - 48.5) < 0.6), VOID[0])
    ic.paint(menpo & (np.abs(X - 31.5) < 0.6) & (Y < 47), IRON[4])
    # фукигаэси — отвороты по бокам
    for sg in (-1, 1):
        flap = ic.poly([(cx + sg * 15, 31), (cx + sg * 25.5, 28), (cx + sg * 27, 36.5), (cx + sg * 16, 40)])
        v = 0.7 - 0.3 * (X - cx) / 26 - 0.3 * (Y - 28) / 12
        ic.paint(flap, ramp(LACQ, np.clip(v, 0, 0.99)), OUT)
        rim = flap & ~erode(flap, 8)
        ic.paint(rim & (Y < 38.5), GOLD[3] if sg < 0 else GOLD[2])
        mx, my = cx + sg * 21, 34
        ic.paint(ic.disk(mx, my, 1.8), ramp(GOLD, np.clip(0.9 - 0.15 * (X - mx + 1) - 0.15 * (Y - my + 1), 0, 0.99)))
    # хати — купол с рёбрами
    dcy, drx, dry = 35, 18, 20               # макушка на y=15
    dome = ell(ic, cx, dcy, drx, dry) & (Y <= dcy)
    ic.paint(dome, hcol(ic, LACQ, cx, dcy, drx, dry, -0.55, 1.0), OUT)
    for phi in (-62, -32, 0, 32, 62):
        ic.paint(dome & meridian(ic, cx, dcy, drx, dry, phi, 0.5), LACQ[1])
    ic.paint(ic.disk(cx, dcy - dry + 1.0, 2.3), ramp(GOLD, np.clip(0.9 - 0.15 * (X - 30), 0, 0.99)), OUT)
    # мабидзаси — козырёк
    yb = 33.5 + 1.5 * np.clip(1 - ((X - cx) / 20) ** 2, 0, 1)
    brim = (ax <= 20) & (Y >= yb - 1.5) & (Y <= yb + 2.5)
    ic.paint(brim, ramp(LACQ, np.clip(0.55 - 0.3 * (X - cx) / 20 - 0.35 * (Y - yb) / 2.5, 0, 0.99)), OUT)
    ic.paint(brim & (Y > yb + 1.5), pick(X < cx, GOLD[3], GOLD[2]))
    # полумесяц маэдатэ (рожками вверх) и золотая основа на лбу
    cres = ic.disk(cx, 9, 23) & ~ic.disk(cx, 5, 22) & (Y < 33) & (Y >= 4)
    v = 0.92 - 0.3 * (X - cx) / 22 - 0.2 * np.clip((Y - 20) / 13, 0, 1)
    ic.paint(cres, ramp(GOLD, np.clip(v, 0, 0.99)), OUT)
    base = (ax + np.abs(Y - 30.5) * 1.15 <= 4.6)
    ic.paint(base, ramp(GOLD, np.clip(0.9 - 0.12 * (X - 28) - 0.08 * (Y - 27), 0, 0.99)), OUT)
    ic.paint(ic.disk(cx, 30.5, 1.7), LACQ[3])
    ic.px([(31, 30)], LACQ[4])
    return ic


def h_circlet():
    """Лунный обруч: тонкое серебряное кольцо в лёгкой перспективе, спереди — полумесяц с синим камнем."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx, cy, R, s, h, d = 32, 41, 24, 0.42, 4.0, 2.4

    def E(r, yc):
        return ((X - cx) / r) ** 2 + ((Y - yc) / (r * s)) ** 2 <= 1

    sil = np.zeros((ic.n, ic.n), bool)
    for t in np.arange(0, h + 0.01, 0.5):
        sil |= E(R, cy + t)
    hole = E(R - d, cy) & E(R - d, cy + h)
    back = E(R - d, cy) & ~E(R - d, cy + h)          # внутренняя сторона задней стенки
    rim = E(R, cy) & ~E(R - d, cy)                   # верхний торец обруча
    front = sil & ~E(R, cy) & ~hole & ~back           # внешняя сторона передней стенки
    ic.paint(sil & ~hole, ramp(STEEL, 0.4))
    ic.paint(back, ramp(STEEL, np.clip(0.3 - 0.12 * (X - cx) / R, 0, 0.99)))
    ic.paint(front, ramp(STEEL, np.clip(0.72 - 0.35 * (X - cx) / R - 0.2 * np.clip((Y - cy) / 16, 0, 1), 0, 0.99)))
    ic.paint(rim, ramp(STEEL, np.clip(0.95 - 0.3 * (X - cx) / R, 0, 0.99)))
    ic.paint(front & (np.abs(Y - (cy + s * R * np.sqrt(np.clip(1 - ((X - cx) / R) ** 2, 0, 1)) + 3.2)) < 0.5)
             & (np.abs(X - cx) < 20), STEEL[2])
    # маленькие камни на ободе
    for sg in (-1, 1):
        gx = cx + sg * 14
        gy = cy + s * R * math.sqrt(1 - (14 / R) ** 2) + 2.4
        ic.paint(ic.disk(gx, gy, 1.6), CRYST[3] if sg < 0 else CRYST[2], OUT)
        ic.px([(gx - 1, gy - 1)], WHITE)
    # спереди: синий камень в оправе, над ним — серп луны (рожками вправо-вверх)
    gx, gy, gr = cx, 49.5, 4.4
    ic.paint(ic.disk(gx, gy, gr + 1.4), ramp(STEEL, np.clip(0.9 - 0.08 * (X - gx + 5) - 0.04 * (Y - gy + 5), 0, 0.99)), OUT)
    ic.paint(ic.disk(gx, gy, gr), ramp(CRYST, np.clip(lam_v(ic.sph(gx, gy, gr), -0.6, 1.0) * 0.72 + 0.02, 0, 0.99)), OUT)
    ic.px([(gx - 2, gy - 2), (gx - 1, gy - 2), (gx - 2, gy - 1)], WHITE)
    mx, my, mr = 30.5, 30.5, 12.0
    moon = ic.disk(mx, my, mr) & ~ic.disk(mx + 6.2, my - 4.2, 9.8)
    v = 0.98 - 0.25 * (X - mx + mr) / (2 * mr) - 0.3 * (Y - my + mr) / (2 * mr)
    ic.paint(moon, ramp(STEEL, np.clip(v, 0.35, 0.99)), OUT)
    ic.paint(moon & ~ic.disk(mx + 0.8, my + 0.6, mr - 1.6), STEEL[2])        # тень по внешнему краю
    ic.paint(moon & ic.disk(mx - 1.2, my - 1.0, mr - 1.6) & ~ic.disk(mx + 5.0, my - 5.0, 9.8) &
             ~ic.disk(mx, my, mr - 2.6), WHITE)                                # светлая кромка слева-сверху
    ic.sparkle(48, 14, 2, CRYST[4], WHITE)
    ic.sparkle(45, 28, 1, CRYST[4])
    ic.sparkle(12, 22, 1, CRYST[3])
    return ic


def h_storm():
    """Шлем бури: стальной купол с открытым лицом, по бокам — крылья-молнии, на лбу — жёлтый разряд."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    ax = np.abs(X - 32)
    cx, cy, rx, ry = 32, 32, 16, 19          # макушка на y=13
    half = [(20, 35), (11, 28), (16, 25.5), (5.5, 15), (11.5, 14), (3.5, 2.5), (19, 14), (14, 17.5), (21.5, 24)]
    for sg in (-1, 1):
        pts = half if sg < 0 else [(64 - x, y) for x, y in half]
        m = ic.poly(pts)
        v = 0.86 - 0.3 * (Y - 2) / 32 - (0.22 if sg > 0 else 0.0)
        ic.paint(m, ramp(BOLT, np.clip(v, 0, 0.99)), OUT)
        hl = m & ~np.roll(np.roll(m, 1, 0), -sg, 1)   # светлая кромка с наружной-верхней стороны
        ic.paint(hl & (Y < 30), BOLT[4])
    body = capsule(ic, cx, cy, rx, ry, 55, rx1=17)
    ic.paint(body, hcol(ic, STEEL, cx, cy, rx, ry, -0.6, 1.0, 0.95), OUT)
    # обод на лбу
    band_ = body & (Y >= 30) & (Y <= 34)
    ic.paint(band_, ramp(STEEL, np.clip(0.55 - 0.3 * (X - cx) / rx - 0.3 * (Y - 30) / 4, 0, 0.99)), STEEL[0])
    # открытое лицо-арка
    face = (ax <= 9) & (Y >= 35) & ((Y >= 40) | ell(ic, cx, 40, 9, 5))
    ic.paint(face & body, pick(Y < 41, VOID[0], VOID[1]), OUT)
    ic.paint(body & (Y >= 52), ramp(STEEL, np.clip(0.45 - 0.25 * (X - cx) / rx, 0, 0.99)), STEEL[0])
    # молния на лбу
    bolt = ic.poly([(35, 13.5), (28.5, 24), (32, 24), (29, 33.5), (36.5, 21), (33, 21), (36.5, 13.5)])
    ic.paint(bolt, ramp(BOLT, np.clip(0.95 - 0.06 * (X - 29) - 0.02 * (Y - 14), 0, 0.99)), OUT)
    ic.px([(34, 15), (33, 17)], BOLT[4])
    return ic


def h_horned():
    """Рогатый демонический шлем: тёмное железо, красные глазницы-щели, изогнутые рога из кости."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx, cy, rx, ry = 32, 32, 16.5, 19        # макушка на y=13
    ax = np.abs(X - cx)
    for sg in (-1, 1):
        U, Sg, D, NX, NY = bez_field(ic, (cx + sg * 12, 31), (cx + sg * 33, 28), (cx + sg * 23, 3))
        w = 5.2 - 4.4 * U
        m = D <= w
        v = lam_v(tube_lam(Sg, w, NX, NY), -0.6, 1.0) * 0.8 + 0.08 + 0.15 * U
        v = np.where(((U * 8) % 1 < 0.2) & (U < 0.8), v - 0.25, v)       # кольца на роге
        ic.paint(m, ramp(BONE, np.clip(v, 0, 0.99)), OUT)
    body = capsule(ic, cx, cy, rx, ry, 56, rx1=15)
    body &= Y <= 47 + 9 * (1 - ax / (rx + 1))                          # заострённый подбородок
    ic.paint(body, hcol(ic, IRON, cx, cy, rx, ry, -0.6, 1.0), OUT)
    ic.paint(body & (np.abs(X - 31.5) < 0.5) & (Y > 14), IRON[4])
    ic.paint(body & (np.abs(X - 32.5) < 0.5) & (Y > 14), IRON[0])
    # нахмуренные надбровья
    for sg in (-1, 1):
        brow = ic.poly([(cx + sg * 16.5, 27), (cx + sg * 2, 31.5), (cx + sg * 2, 34), (cx + sg * 16.5, 30)])
        ic.paint(brow & body, ramp(IRON, 0.85 if sg < 0 else 0.55), OUT)
    # глазницы-щели: тёмная впадина и раскалённая щель
    for sg in (-1, 1):
        eye = ic.poly([(cx + sg * 15, 32), (cx + sg * 3, 36), (cx + sg * 3, 38.5), (cx + sg * 14, 35.5)])
        ic.paint(dilate(eye) & body, VOID[0])
        ic.paint(eye, FIRE[3])
        ic.paint(eye & erode(eye, 4), FIRE[5])
    # решётка рта
    for xs in (26, 29.5, 34.5, 38):
        sl = (np.abs(X - xs) < 0.9) & (Y >= 42) & (Y <= 49 - 0.25 * abs(xs - cx))
        ic.paint(sl, pick(Y < 45, VOID[0], FIRE[2]))
    for x, y in ((19, 22), (44, 22)):
        rivet(ic, x, y, IRON)
    ic.sparkle(55, 38, 1, FIRE[4], FIRE[6])
    ic.sparkle(8, 42, 1, FIRE[3], FIRE[5])
    return ic


def h_ember():
    """Кузнечный шлем-ведро: закопчённое железо, медные обручи и ребро, раскалённая смотровая щель."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx, cy, rx, ry = 32, 19, 18, 11          # пологая макушка: верх на y=8
    ax = np.abs(X - cx)
    body = capsule(ic, cx, cy, rx, ry, 55, rx1=16.5)
    ic.paint(body, hcol(ic, SOOT, cx, cy, rx, ry, -0.6, 1.0), OUT)

    def sag(k):
        return k * np.clip(1 - ((X - cx) / rx) ** 2, 0, 1)

    # медные обручи сверху и снизу
    for y0 in (17, 50):
        yb = y0 + sag(1.8)
        m = body & (Y >= yb) & (Y <= yb + 3.5)
        ic.paint(m, ramp(COPPER, np.clip(0.8 - 0.38 * (X - cx) / rx - 0.3 * (Y - yb) / 3.5, 0, 0.99)), OUT)
    for x in (17, 24, 40, 47):
        rivet(ic, x, int(18 + 1.8 * (1 - ((x - cx) / rx) ** 2)), COPPER)
    # вертикальное ребро
    ridge = body & (ax <= 2.3) & (Y >= 19)
    ic.paint(ridge, ramp(COPPER, np.clip(0.85 - 0.4 * (X - cx) / 2.3, 0, 0.99)), OUT)
    # раскалённая смотровая щель с отсветом на металле
    ys = 30.5 + sag(1.5)
    slit = body & (np.abs(Y - ys - 1) <= 1.6) & (ax >= 3.6) & (ax <= rx - 2.6)
    warm = dilate(dilate(slit)) & body & ~slit & ~ridge
    ic.paint(warm, pick(Y < ys, FIRE[1], C('#5a1a12')))
    ic.paint(slit, FIRE[4])
    ic.paint(slit & (np.abs(Y - ys - 1) < 0.6), FIRE[6])
    ic.paint(slit & (ax > rx - 5), FIRE[3])
    # дыхательные отверстия
    for sg in (-1, 1):
        for i, y in enumerate((38, 42, 46)):
            for k in range(3 - i):
                x = cx + sg * (6.5 + 3.2 * k)
                ic.px([(x, y)], FIRE[4] if k == 0 else FIRE[3])
    ic.sparkle(55, 9, 1, FIRE[5], FIRE[6])
    ic.sparkle(9, 14, 1, FIRE[4], FIRE[5])
    ic.px([(58, 18), (6, 24), (52, 3)], FIRE[4])
    return ic


def h_halo():
    """Ангельский шлем: белая эмаль с золотой каймой, перьевые крылья по бокам, золотой нимб над макушкой."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx, cy, rx, ry = 32, 37, 14, 15          # макушка на y=22
    ax = np.abs(X - cx)
    feathers = [((20, 33), (6, 15), 3.5), ((20, 37), (5, 25.5), 3.3), ((21, 41), (6.5, 35), 2.9), ((22, 45), (11, 44), 2.5)]
    for sg in (-1, 1):
        for i, (a, b, r) in enumerate(feathers):
            if sg > 0:
                a, b = (64 - a[0], a[1]), (64 - b[0], b[1])
            v = 0.98 - 0.11 * i - 0.25 * (Y - b[1]) / 10 - (0.18 if sg > 0 else 0.0)
            ic.paint(ic.seg(a, b, r), ramp(HOLY, np.clip(v, 0, 0.99)), OUT)
        a, b = feathers[0][0], feathers[0][1]
        if sg > 0:
            a, b = (64 - a[0], a[1]), (64 - b[0], b[1])
        ic.paint(ic.seg(a, b, 0.5), HOLY[1] if sg > 0 else HOLY[2])
    body = capsule(ic, cx, cy, rx, ry, 56, rx1=15.5)
    ic.paint(body, hcol(ic, HOLY, cx, cy, rx, ry, -0.75, 0.95), OUT)
    # золотой гребень и кайма вокруг лица
    face = (ax <= 8) & (Y >= 38) & ((Y >= 42) | ell(ic, cx, 42, 8, 4.5))
    trim = dilate(dilate(face, 8), 4) & body & ~face
    ic.paint(trim, ramp(GOLD, np.clip(0.88 - 0.4 * (X - 22) / 20, 0, 0.99)))
    ic.paint(face & body, pick(Y < 44, VOID[0], VOID[1]), OUT)
    ic.paint(body & (ax <= 1.6) & (Y < 34) & (Y > 22), pick(X < cx, GOLD[4], GOLD[2]))
    ic.paint(body & (Y >= 54), ramp(GOLD, np.clip(0.85 - 0.4 * (X - 17) / 30, 0, 0.99)), OUT)
    gx, gy = cx, 33.5
    ic.paint(ic.disk(gx, gy, 2.5), ramp(CRYST, np.clip(lam_v(ic.sph(gx, gy, 2.5), -0.6, 1.0), 0, 0.99)), OUT)
    ic.px([(gx - 1, gy - 1)], WHITE)
    # нимб
    halo = ell(ic, cx, 10, 14, 4.6) & ~ell(ic, cx, 10, 10.5, 2.3)
    ic.paint(halo, ramp(GOLD, np.clip(0.98 - 0.3 * (X - 18) / 28 - 0.25 * np.clip((Y - 9) / 5, 0, 1), 0.3, 0.99)), OUT)
    glow_around(ic, halo, (255, 226, 120), radius=2, alpha=150)
    ic.sparkle(53, 7, 1, GOLD[4], WHITE)
    ic.sparkle(10, 5, 1, GOLD[3])
    return ic


def h_star():
    """Астральная корона: сине-фиолетовый бархатный купол в звёздах, золотой венец с зубцами, звёзды на зубцах."""
    ic = Icon()
    X, Y = ic.X, ic.Y
    cx = 32
    ax = np.abs(X - cx)
    ccy, crx, cry = 45, 19.5, 31             # купол: верх на y=14
    cap = ell(ic, cx, ccy, crx, cry) & (Y <= ccy)
    ic.paint(cap, hcol(ic, NIGHT, cx, ccy, crx, cry, -0.6, 1.0, 0.92), OUT)
    for phi in (-45, 45):
        ic.paint(cap & meridian(ic, cx, ccy, crx, cry, phi, 0.5), NIGHT[1])
    # звёздное небо на бархате
    for (x, y, sz) in ((24, 20, 1), (39, 19, 0), (19, 28, 0), (45, 27, 1), (35, 15, 0), (27, 25, 0), (42, 35, 0)):
        if sz:
            ic.sparkle(x, y, 1, CRYST[4], WHITE)
        else:
            ic.px([(x, y)], WHITE)
    # зубцы венца
    tips = []
    for (xp, yt, w) in ((cx - 18, 32, 4.0), (cx + 18, 32, 4.0), (cx - 10, 28, 4.6), (cx + 10, 28, 4.6)):
        tri = ic.poly([(xp - w, 43), (xp, yt), (xp + w, 43)])
        v = 0.85 - 0.35 * (X - cx) / 20 - 0.25 * (Y - yt) / (43 - yt) + 0.15 * np.sign(xp - X) * 0.5
        ic.paint(tri, ramp(GOLD, np.clip(v, 0, 0.99)), OUT)
        tips.append((xp, yt))
    # обод с камнями
    yb = 44 + 2.0 * np.clip(1 - (ax / 21.5) ** 2, 0, 1)
    band_ = (ax <= 21.5) & (Y >= yb - 4) & (Y <= yb + 3.5)
    ic.paint(band_, ramp(GOLD, np.clip(0.85 - 0.4 * (X - cx) / 21.5 - 0.3 * (Y - yb + 4) / 7.5, 0, 0.99)), OUT)
    for k, xg in enumerate((cx - 16, cx - 8, cx + 8, cx + 16)):
        gy = 44 + 2.0 * (1 - ((xg - cx) / 21.5) ** 2)
        ic.paint(ic.disk(xg, gy, 1.7), NIGHT[4] if xg < cx else NIGHT[3], OUT)
        ic.px([(xg - 1, gy - 1)], CRYST[4])
    # большая звезда спереди
    sy = 34.5
    st = ic.poly(star_pts(cx, sy, 9.5, 4.0))
    sv = np.clip(0.98 - 0.035 * (X - cx + 5) - 0.03 * (Y - sy + 5), 0, 0.99)
    ic.paint(st, ramp(GOLD, sv), OUT)
    inner = ic.poly(star_pts(cx, sy, 4.8, 2.0))
    ic.paint(inner, pick(X < cx + 1, WHITE, GOLD[4]))
    # шарики-звёзды на кончиках зубцов
    for (xp, yt) in tips:
        ic.paint(ic.disk(xp, yt, 1.9), ramp(GOLD, np.clip(0.98 - 0.15 * (X - xp + 1.5) - 0.15 * (Y - yt + 1.5), 0, 0.99)), OUT)
        ic.px([(xp - 1, yt - 1)], WHITE)
    ic.sparkle(cx, 8, 2, WHITE, WHITE)
    ic.sparkle(52, 16, 1, CRYST[4], WHITE)
    ic.sparkle(11, 18, 1, GOLD[4])
    ic.a = np.roll(ic.a, 3, axis=0)          # отцентровать по вертикали (верхние ряды пустые)
    return ic


HELMETS = {
    'h_cap': h_cap, 'h_iron': h_iron, 'h_hood': h_hood, 'h_kabuto': h_kabuto, 'h_circlet': h_circlet,
    'h_storm': h_storm, 'h_horned': h_horned, 'h_ember': h_ember, 'h_halo': h_halo, 'h_star': h_star,
}


# ---------------------------------------------------------------- сплэш: кот с мечом
ATLAS = os.path.join(ROOT, 'assets', 'sprites', 'hero_cat', 'anim_0.webp')
CAT_FRAME = (2, 2, 80, 111)       # кадр атласа: стойка с поднятым мечом
CAT_SCALE = 0.79                  # 111 px кадра → ~86 px спрайта
CAT_COLORS = 28


def blade_center(y):
    """Ось клинка в координатах кадра (клинок чуть наклонён: остриё левее гарды)."""
    return 5.0 + 0.1 * (y - 4)


def kmeans_palette(pts, k, iters=14):
    """Палитра из k цветов: старт с median cut, затем уточнение k-средними (розовое ухо не сливается с оранжевыми очками)."""
    strip = Image.fromarray(pts.reshape(1, -1, 3).astype(np.uint8), 'RGB')
    q = strip.quantize(colors=k, method=Image.Quantize.MEDIANCUT, dither=Image.Dither.NONE)
    cent = np.array(q.getpalette()[:k * 3], float).reshape(-1, 3)
    X = pts.astype(float)
    for _ in range(iters):
        lab = ((X[:, None, :] - cent[None]) ** 2).sum(-1).argmin(1)
        for j in range(k):
            sel = lab == j
            if sel.any():
                cent[j] = X[sel].mean(0)
    return np.round(cent).astype(np.int32)


def despeckle(q, solid, max_contrast=90):
    """Убрать «шум» квантования: одиночный пиксель без соседей своего цвета, если вокруг явное большинство
    другого близкого цвета. Контрастные детали (блики, зрачки, линии) не трогаем."""
    from collections import Counter
    H, W = solid.shape
    out = q.copy()
    for y in range(1, H - 1):
        for x in range(1, W - 1):
            if not solid[y, x]:
                continue
            c = tuple(q[y, x])
            n4 = [tuple(q[y + dy, x + dx]) for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)) if solid[y + dy, x + dx]]
            if c in n4:
                continue
            n8 = [tuple(q[y + dy, x + dx]) for dy in (-1, 0, 1) for dx in (-1, 0, 1)
                  if (dy or dx) and solid[y + dy, x + dx]]
            if not n8:
                continue
            mc, cnt = Counter(n8).most_common(1)[0]
            if cnt >= 4 and abs(sum(mc) - sum(c)) / 3 <= max_contrast:
                out[y, x] = mc
    return out


def cat_sword():
    src = Image.open(ATLAS).convert('RGBA')
    x, y, w, h = CAT_FRAME
    a = np.array(src.crop((x, y, x + w, y + h))).astype(np.int32)
    yy, xx = np.mgrid[0:h, 0:w]
    r, g, b, al = a[..., 0], a[..., 1], a[..., 2], a[..., 3]
    # 1) убрать клинок с розовым шлейфом (над гардой), не задевая ухо: его рисуем заново чётким
    dx = np.abs(xx + 0.5 - blade_center(yy))
    fur = (b - r >= 30) & (r < 140)
    blade = (yy <= 43) & ((dx <= 2.6) | ((dx <= 5.0) & ~fur))
    a[blade, 3] = 0
    # 2) срезать полупрозрачную «дымку» и уменьшить с предумножением альфы
    a[al < 60, 3] = 0
    im = Image.fromarray(a.astype(np.uint8), 'RGBA')
    nw, nh = round(w * CAT_SCALE), round(h * CAT_SCALE)
    small = im.convert('RGBa').resize((nw, nh), Image.LANCZOS).convert('RGBA')
    small = small.filter(ImageFilter.UnsharpMask(radius=0.8, percent=35, threshold=3))
    s = np.array(small).astype(np.int32)
    # 3) жёсткая альфа; убрать одиночные пиксели и залатать одиночные дыры
    solid = s[..., 3] >= 128
    nb = sum(np.roll(np.roll(solid, dy, 0), dx_, 1) for dy in (-1, 0, 1) for dx_ in (-1, 0, 1)) - solid
    solid = (solid & (nb >= 2)) | (~solid & (nb >= 7))
    # 4) ограниченная палитра без дизеринга + чистка одиночных «соринок»
    rgb = s[..., :3].clip(0, 255)
    pal = kmeans_palette(rgb[solid], CAT_COLORS)
    d = ((rgb[..., None, :] - pal[None, None]) ** 2).sum(-1)
    q = pal[d.argmin(-1)]
    q = despeckle(q, solid)
    # 5) холст с полями: под контур, остриё и блик
    pad_l, pad_t, pad_r, pad_b = 4, 6, 3, 2
    H, W = nh + pad_t + pad_b, nw + pad_l + pad_r
    out = np.zeros((H, W, 4), np.uint8)
    out[pad_t:pad_t + nh, pad_l:pad_l + nw, :3] = q
    out[pad_t:pad_t + nh, pad_l:pad_l + nw, 3] = np.where(solid, 255, 0)
    k = CAT_SCALE
    gy = round(44.0 * k) + pad_t                  # верхний ряд гарды
    cxb = round(blade_center(30) * k) + pad_l     # левая светлая грань клинка
    tip = pad_t - 4
    # 6) новый клинок 4 px: свет слева, тень справа; остриё в два ряда
    cols = [STEEL[5], STEEL[4], STEEL[3], STEEL[2]]
    for yb in range(tip, gy):
        dpt = yb - tip
        for i in range(4):
            if dpt == 0 and i not in (1, 2):
                continue
            if dpt == 1 and i == 3:
                continue
            out[yb, cxb - 1 + i] = cols[i] if dpt > 1 else STEEL[5]
    for yb in range(tip + 5, gy - 1):              # тонкое ребро вдоль клинка
        out[yb, cxb + 1] = STEEL[4]
    # 7) гарда заново: золотая перекладина 2 px с тёмной кромкой поверх меха
    gx0, gx1 = cxb - 5, cxb + 7
    guard = np.zeros((H, W), bool)
    guard[gy:gy + 2, gx0:gx1 + 1] = True
    ring = dilate(guard, 4) & ~guard & (out[..., 3] > 0)
    ring[:gy, cxb - 1:cxb + 3] = False
    out[ring] = OUT
    for xg in range(gx0, gx1 + 1):
        t = (xg - gx0) / (gx1 - gx0)
        out[gy, xg] = GOLD[4] if t < 0.35 else GOLD[3]
        out[gy + 1, xg] = GOLD[2] if t < 0.7 else GOLD[1]
    out[gy, gx0] = out[gy + 1, gx0] = GOLD[3]
    out[gy, gx1] = out[gy + 1, gx1] = GOLD[1]
    # 8) контур #1a1228 вокруг силуэта (8-связный — для крупного пикселя при ×4…×6)
    sol = out[..., 3] > 0
    o = dilate(sol, 8) & ~sol
    out[o] = OUT
    # 9) блик-звёздочка на кромке у острия
    gx, gyy = cxb + 3, tip + 6
    for (px_, py_, c) in ((gx, gyy, WHITE), (gx - 1, gyy, CRYST[4]), (gx + 1, gyy, CRYST[4]),
                          (gx, gyy - 1, CRYST[4]), (gx, gyy + 1, CRYST[4]), (gx + 2, gyy, CRYST[3]),
                          (gx, gyy - 2, CRYST[3]), (gx, gyy + 2, CRYST[3])):
        if 0 <= px_ < W and 0 <= py_ < H:
            out[py_, px_] = c
    img = Image.fromarray(out, 'RGBA')
    os.makedirs(SPLASH, exist_ok=True)
    img.save(os.path.join(SPLASH, 'cat_sword.png'))
    img.resize((W * 4, H * 4), Image.NEAREST).save(os.path.join(SPLASH, 'cat_sword_x4.png'))
    return img


def slash():
    """Пиксельный полумесяц удара 96×96: белое ядро у внешней кромки → голубой → синий,
    хвост тает ступенями прозрачности, внутри — тонкий «отголосок» второй дуги."""
    n = 96
    yy, xx = np.mgrid[0:n, 0:n].astype(float) + 0.5
    cx, cy = 40.0, 55.0
    dx, dy = xx - cx, yy - cy
    rho = np.sqrt(dx * dx + dy * dy)
    th = np.degrees(np.arctan2(-dy, dx))                 # 0° — вправо, 90° — вверх
    th = np.where(th < -120, th + 360, th)
    a0, a1 = 160.0, -62.0                                # хвост (слева) → ведущий конец (справа-внизу)
    u = (a0 - th) / (a0 - a1)
    out = np.zeros((n, n, 4), np.uint8)

    def arc(R, wmax, u0, u1, pal, cuts, tail_alpha, core=True):
        uu = np.clip((u - u0) / (u1 - u0), 0, 1)
        wprof = wmax * np.clip(np.sin(np.pi * uu ** 1.3), 0, 1) ** 0.8
        depth = (R - rho) / np.maximum(wprof, 1e-3)
        m = (u >= u0) & (u <= u1) & (rho <= R) & (depth <= 1) & (wprof > 0.7)
        idx = np.select([depth < c for c in cuts], list(range(len(cuts))), len(cuts))
        if core:
            idx = np.where(uu < 0.2, np.maximum(idx, 2), idx)   # у хвоста нет белого ядра
        arr = np.array(pal, np.uint8)
        col = arr[np.clip(idx, 0, len(pal) - 1)]
        alpha = np.select([uu < 0.07, uu < 0.15, uu < 0.25], tail_alpha, 255)
        alpha = np.where(depth > 0.84, (alpha * 0.75).astype(int), alpha)
        col[..., 3] = alpha
        out[m] = col[m]
        return m

    main_pal = [C('#ffffff'), C('#e4f6ff'), C('#a8dcff'), C('#68aef5'), C('#3a6fd8')]
    arc(42.0, 17.0, 0.0, 1.0, main_pal, [0.18, 0.36, 0.58, 0.8], [90, 150, 210])
    echo_pal = [C('#e4f6ff'), C('#a8dcff'), C('#68aef5')]
    m2 = arc(21.5, 4.5, 0.32, 0.9, echo_pal, [0.35, 0.7], [70, 120, 170], core=False)
    out[m2, 3] = np.minimum(out[m2, 3], 190)
    img = Image.fromarray(out, 'RGBA')
    # искры у ведущего конца, чуть снаружи дуги
    for uu, off, al_ in ((0.86, 4, 255), (0.93, 6, 220), (0.78, 7, 170)):
        ang = math.radians(a0 - uu * (a0 - a1))
        px_ = int(cx + (42 + off) * math.cos(ang))
        py_ = int(cy - (42 + off) * math.sin(ang))
        for ddx, ddy in ((0, 0), (1, 0), (-1, 0), (0, 1), (0, -1)):
            c = (255, 255, 255, al_) if (ddx, ddy) == (0, 0) else (168, 220, 255, int(al_ * 0.75))
            if 0 <= px_ + ddx < n and 0 <= py_ + ddy < n:
                img.putpixel((px_ + ddx, py_ + ddy), c)
    os.makedirs(SPLASH, exist_ok=True)
    img.save(os.path.join(SPLASH, 'slash.png'))
    return img


# ---------------------------------------------------------------- вывод
def save_icon(name, im):
    """Пишем только свои (новые) имена — существующие иконки проекта не перезаписываются."""
    if name not in WEAPONS and name not in ARMOR and name not in ITEMS and name not in HELMETS:
        raise SystemExit('чужое имя иконки: ' + name)
    path = os.path.join(ICONS, name + '.png')
    im.save(path)
    return path


def contact(items, out, bg=(52, 48, 66)):
    """Лист проверки: каждая иконка 128 px и уменьшенная до 40 px."""
    cols = 4
    cw, chh = 128 + 8 + 40 + 12, 128 + 10
    rows = (len(items) + cols - 1) // cols
    sheet = Image.new('RGBA', (cols * cw + 8, rows * chh + 8), bg + (255,))
    for i, (name, im) in enumerate(items):
        x, y = 8 + (i % cols) * cw, 8 + (i // cols) * chh
        sheet.alpha_composite(im, (x, y))
        small = im.resize((40, 40), Image.LANCZOS)
        sheet.alpha_composite(small, (x + 136, y + 44))
    sheet.save(out)


def main():
    args = sys.argv[1:]
    preview = None
    if '--preview' in args:
        i = args.index('--preview')
        preview = args[i + 1]
        del args[i:i + 2]
    what = args[0] if args else 'all'
    made = []
    if what in ('weapons', 'all'):
        for name, fn in WEAPONS.items():
            im = fn().finish()
            save_icon(name, im)
            made.append((name, im))
    if what in ('armor', 'all'):
        for name, fn in ARMOR.items():
            im = fn().finish()
            save_icon(name, im)
            made.append((name, im))
    if what in ('items', 'all'):
        for name, fn in ITEMS.items():
            im = fn().finish()
            save_icon(name, im)
            made.append((name, im))
    if what in ('helmets', 'all'):
        for name, fn in HELMETS.items():
            im = fn().finish()
            save_icon(name, im)
            made.append((name, im))
    if what in ('splash', 'all'):
        cat = cat_sword()
        sl = slash()
        if preview:
            os.makedirs(preview, exist_ok=True)
            bg = Image.new('RGBA', (cat.width * 5 + sl.width * 3 + 24, max(cat.height * 5, sl.height * 3) + 16), (40, 52, 84, 255))
            bg.alpha_composite(cat.resize((cat.width * 5, cat.height * 5), Image.NEAREST), (8, 8))
            bg.alpha_composite(sl.resize((sl.width * 3, sl.height * 3), Image.NEAREST), (cat.width * 5 + 16, 8))
            bg.save(os.path.join(preview, 'splash_preview.png'))
        print('сплэш: cat_sword %dx%d, slash %dx%d' % (cat.width, cat.height, sl.width, sl.height))
    if preview and made:
        os.makedirs(preview, exist_ok=True)
        contact(made, os.path.join(preview, 'sheet_%s.png' % what))
    print('готово:', ', '.join(n for n, _ in made))


if __name__ == '__main__':
    main()
