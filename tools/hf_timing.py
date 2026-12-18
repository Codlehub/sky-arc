#!/usr/bin/env python3
"""Тайминг новых роликов героев (Higgsfield, 19.11.2026) → tools/anims_hf19.json для tools/cut_anims.py.

У каждого героя 8 роликов по 4 с на сером фоне (assets/sprites/<герой>/hf_20261119_c<N>_<клип>.mp4):
ходьба сбоку, к зрителю, от зрителя; две атаки, навык, ульта, падение. Действие в ролике начинается в разное время,
поэтому отрезок ищется по движению: кадры, где фигура заметно меняется от кадра к кадру.

Запуск: python tools/hf_timing.py   (потом python tools/cut_anims.py <герои…>)
"""
import glob, json, os, re, shutil, subprocess
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPRITES = os.path.join(ROOT, 'assets', 'sprites')
OUT = os.path.join(ROOT, 'tools', 'anims_hf19.json')
FFMPEG = os.environ.get('FFMPEG') or shutil.which('ffmpeg') or 'ffmpeg'
HEROES = ['hero_cat', 'hero_fox', 'hero_angel', 'hero_siren', 'hero_werewolf', 'hero_golem', 'hero_griffin', 'hero_medusa', 'hero_witch', 'hero_lizard',
          'hero_cat_pilot', 'hero_cat_samurai']   # последние два — скины-переодевания кота (20.11.2026)
SAMPLE = 12   # кадров в секунду для поиска движения


def frames(path):
    cmd = [FFMPEG, '-v', 'error', '-i', path, '-vf', 'fps=%d,scale=96:-2,format=gray' % SAMPLE, '-f', 'rawvideo', '-pix_fmt', 'gray', '-']
    raw = subprocess.run(cmd, capture_output=True, check=True).stdout
    probe = subprocess.run([FFMPEG, '-v', 'error', '-i', path, '-vf', 'scale=96:-2', '-frames:v', '1', '-f', 'rawvideo', '-pix_fmt', 'gray', '-'], capture_output=True, check=True).stdout
    h = len(probe) // 96
    a = np.frombuffer(raw, np.uint8).astype(np.float32)
    n = len(a) // (96 * h)
    return a[:n * 96 * h].reshape(n, h, 96)


def active(path, tail):
    """(t0, t1): от начала заметного движения до его конца (+ tail с — досмотреть позу)."""
    f = frames(path)
    m = np.abs(np.diff(f, axis=0)).mean(axis=(1, 2))
    m = np.convolve(m, np.ones(3) / 3, mode='same')
    # отрезок вокруг пика движения: расширяем, пока движение выше 30% пика (провалы до 3 кадров не рвут отрезок);
    # мелкое покачивание в начале и в конце ролика сюда не попадает
    pk, thr = int(np.argmax(m)), 0.3 * m.max()
    a = b = pk
    gap = 0
    while a > 0 and gap <= 3:
        a -= 1; gap = gap + 1 if m[a] < thr else 0
    a += gap
    gap = 0
    while b < len(m) - 1 and gap <= 3:
        b += 1; gap = gap + 1 if m[b] < thr else 0
    b -= gap
    t0 = max(0.0, a / SAMPLE - 0.35)   # с запасом: замах до пика тоже нужен
    t1 = min(len(f) / SAMPLE - 0.05, (b + 1) / SAMPLE + 0.2 + tail)
    if t1 - t0 < 0.6:
        t1 = min(len(f) / SAMPLE - 0.05, t0 + 0.6)
    return round(t0, 2), round(t1, 2)


def video(h, key):
    """Имя ролика по ключу клипа (ищется по подстроке имени файла)."""
    fs = [os.path.basename(p) for p in glob.glob(os.path.join(SPRITES, h, '*.mp4')) if key in os.path.basename(p)]
    return fs[0] if fs else None


def main():
    out = {}
    for h in HEROES:
        side = 'a_walk_side' if video(h, 'a_walk_side') else 'c0_walk_side'
        atk = 'b_attack_side' if video(h, 'b_attack_side') else 'c3_attack'
        clips = [
            ['idle_side', side, 0.0, 0.04, 2, {'loop': 1, 'faces': 'r', 'anchor': 'self'}],
            ['walk_side', side, 0.25, 3.85, 12, {'loop': 1, 'fit': 1, 'faces': 'r', 'anchor': 'self'}],
            ['idle_down', 'c1_walk_down', 0.0, 0.04, 2, {'loop': 1, 'anchor': 'self'}],
            ['walk_down', 'c1_walk_down', 0.25, 3.85, 12, {'loop': 1, 'fit': 1, 'anchor': 'self'}],
            ['idle_up', 'c2_walk_up', 0.0, 0.04, 2, {'loop': 1, 'anchor': 'self'}],
            ['walk_up', 'c2_walk_up', 0.25, 3.85, 12, {'loop': 1, 'fit': 1, 'anchor': 'self'}],
        ]
        for name, key, tail, n, extra in [('attack', atk, 0.1, 9, {'area': 1.6}), ('attack2', 'c4_attack2', 0.1, 9, {'area': 1.6}),
                                          ('skill', 'c5_skill', 0.1, 9, {'area': 1.5}), ('ult', 'c6_ult', 0.25, 10, {'area': 1.6}),
                                          ('down', 'c7_down', 0.3, 10, {})]:
            f = video(h, key)
            if not f:
                print('нет ролика', h, key); continue
            t0, t1 = active(os.path.join(SPRITES, h, f), tail)
            fps = round(min(12.0, max(6.0, n / (t1 - t0))), 2)
            o = dict(extra, anchor='self')
            if name != 'down':
                o['faces'] = 'r'
            clips.append([name, key, t0, t1, fps, o])
            print('%-13s %-8s %.2f–%.2f с, %.1f к/с' % (h, name, t0, t1, fps))
        out[h] = clips
    with open(OUT, 'w', encoding='utf-8') as fh:
        json.dump(out, fh, ensure_ascii=False, indent=1)
    print('записано', OUT)


if __name__ == '__main__':
    main()
