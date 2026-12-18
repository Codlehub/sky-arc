#!/usr/bin/env python3
"""Нарезает видео персонажей (assets/sprites/<name>/hf_*.mp4) в покадровую анимацию.

Вход: таблица клипов ниже (видео → начало/конец в секундах → имя клипа).
Выход: assets/sprites/<name>/anim_<N>.webp (атлас кадров с альфой) и data/anims.json
(метаданные; попадают в игру через tools/pack_data.py → data/bundle.js → SA.DATA.anims).

Запуск:
  python tools/cut_anims.py                все персонажи
  python tools/cut_anims.py hero_angel ... только перечисленные (остальные записи anims.json сохраняются)
  python tools/cut_anims.py --probe hero_angel   числовой профиль видео (рост/ширина/края по времени)
  python tools/cut_anims.py --preview DIR ...    дополнительно контрольные листы кадров на контрастном фоне

Ключевые шаги:
  • цвет фона — медиана рамки кадра, отдельно на каждое видео; пороги считаются по шуму фона;
  • альфа: расстояние до фона (хрома + яркость) со сглаживанием, тень на земле убирается (тёмная копия цвета фона);
  • мелкие «дырки» внутри фигуры цвета фона заливаются обратно (если персонаж похож на фон);
  • остаётся только тело (самая большая компонента и то, что рядом); отдельные снаряды/призывы/круги отрезаются;
  • кадры с большими эффектами или обрезанной фигурой отбрасываются автоматически (порог площади и касание края);
  • despill: восстановление цвета краёв (F = (C − (1−α)·B) / α);
  • масштаб и якорь ног: общий на персонажа, чтобы при смене клипов он не прыгал и не менял рост.
"""
import argparse, glob, json, math, os, shutil, subprocess, sys
import numpy as np
from PIL import Image, ImageDraw

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SPRITES = os.path.join(ROOT, 'assets', 'sprites')
ANIMS_JSON = os.path.join(ROOT, 'data', 'anims.json')
FFMPEG = os.environ.get('FFMPEG') or shutil.which('ffmpeg') or (
    r'C:\Users\torej\AppData\Local\Microsoft\WinGet\Packages\Gyan.FFmpeg_Microsoft.Winget.Source_8wekyb3d8bbwe'
    r'\ffmpeg-9.0.2-full_build\bin\ffmpeg.exe')

PPU = 2.0              # пикселей атласа на мировой пиксель (кадры в 2× от размера на экране)
ATLAS_MAX = 4096       # максимальная сторона листа
PAD = 2                # отступ между кадрами в атласе


# ─── таблица клипов ──────────────────────────────────────────────────────────
# (имя, индекс видео, начало, конец, fps, {опции})
# Опции клипа:
#   loop      зацикленный (idle/walk); fit — подобрать самый «замыкающийся» отрезок внутри диапазона
#   faces     'l'/'r' — куда смотрит персонаж (для зеркалирования); нет — фронтальный
#   hw        1: в кадрах видно собственное оружие героя → процедурное оружие скрыть
#   crop      (x0, x1, y0, y1) окно видео, где искать тело (отрезать клонов/призывов)
#   keep      запас (px видео) вокруг тела, где оставлять отдельные куски (по умолчанию 60)
#   open      радиус (px) отсечения тонких эффектов, приросших к телу (линии на земле, молнии)
#   floor     (доля высоты снизу, радиус): то же, но только у земли (лучи и круги под ногами)
#   crop_idle запас (px): окно по ширине тела из клипа idle
#   killred   доля высоты снизу, где вырезать чистый красный (разметка на земле)
#   solo      1: оставить только тело (снаряды, призывы, кольца вокруг — отрезать)
#   big       макс. площадь отдельного куска относительно тела (по умолчанию 0.08; клоны крупнее)
#   area      макс. площадь кадра относительно медианы клипа (иначе кадр отброшен)
#   edge      1: разрешить касание края кадра
#   zoom      множитель масштаба клипа (камера приблизилась внутри видео); по умолчанию — поправка между видео
#   anchor    'self' — свой якорь ног у клипа (иначе общий на персонажа)
#   hold      удержать последний кадр (не зацикливать, для падения — по умолчанию у 'down')
#   solid     1: сплошная альфа и исходные цвета (если фон ролика неровный)
#   frames    вместо диапазона: явные секунды кадров (список)
H = {'pivot': 0.96, 'budget': 1.5e6, 'keep': 24, 'band': 0.05, 'sh': 3.0}
B = {'pivot': 0.92, 'budget': 3.0e6, 'anchor_self': 1, 'band': 0.30, 'sh': 12.0}
HEROES = {
    'hero_witch': dict(H, h=52, clips=[
        ('idle_down', 0, 0.0, 0.04, 2, {'loop': 1}),
        ('walk_down', 0, 0.2, 3.8, 12, {'loop': 1, 'fit': 1}),
        ('idle_side', 1, 0.0, 0.04, 2, {'loop': 1, 'faces': 'r'}),
        ('walk_side', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1, 'faces': 'r'}),
        ('idle_up', 2, 0.0, 0.04, 2, {'loop': 1}),
        ('walk_up', 2, 0.2, 3.8, 12, {'loop': 1, 'fit': 1}),
    ]),
    'hero_angel': dict(H, h=52, clips=[
        ('idle_down', 0, 0.0, 1.6, 8, {'loop': 1, 'fit': 1}),
        ('walk_down', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1}),
        ('walk_side', 2, 0.2, 3.8, 12, {'loop': 1, 'fit': 1, 'faces': 'r', 'zoom': 1.0}),
        ('idle_side', 2, 0.0, 0.04, 2, {'loop': 1, 'faces': 'r', 'zoom': 1.0}),
        ('walk_up', 0, 3.5, 5.8, 12, {'loop': 1, 'fit': 1}),
        ('idle_up', 0, 3.7, 3.72, 2, {'loop': 1}),
        ('attack', 0, 8.0, 9.4, 8, {'hw': 1, 'area': 1.25}),
        ('attack2', 0, 11.33, 12.6, 8, {'hw': 1, 'area': 1.25}),
        ('skill', 0, 6.0, 7.25, 8, {'hw': 1}),
        ('ult', 0, 15.0, 16.3, 8, {'hw': 1, 'area': 1.25}),
        ('down', 0, 18.5, 19.4, 10, {}),
    ]),
    'hero_cat': dict(H, h=52, clips=[
        ('idle_down', 0, 7.7, 8.55, 8, {'loop': 1, 'fit': 1, 'hw': 1}),
        ('walk_down', 0, 0.0, 2.35, 12, {'loop': 1, 'fit': 1, 'hw': 1}),
        # сбоку и атака — новые ролики Higgsfield (19.11): пустая рука в хвате, оружие рисует игра
        ('walk_side', 1, 0.25, 3.85, 12, {'loop': 1, 'fit': 1, 'faces': 'r', 'anchor': 'self'}),
        ('idle_side', 1, 0.0, 0.04, 2, {'loop': 1, 'faces': 'r', 'anchor': 'self'}),
        ('walk_up', 0, 6.0, 7.35, 12, {'loop': 1, 'fit': 1, 'hw': 1}),
        ('idle_up', 0, 6.5, 6.52, 2, {'loop': 1, 'hw': 1}),
        ('attack', 2, 1.3, 2.3, 8, {'area': 1.6, 'anchor': 'self'}),
        ('attack2', 0, 12.1, 13.2, 8, {'hw': 1, 'area': 1.6}),
        ('skill', 0, 13.0, 13.8, 8, {'hw': 1, 'area': 1.5}),
        ('ult', 0, 15.6, 16.4, 8, {'hw': 1}),
        ('down', 0, 18.3, 19.2, 10, {'hw': 1}),
    ]),
    'hero_fox': dict(H, h=52, clips=[
        ('idle_down', 0, 0.0, 2.8, 8, {'loop': 1, 'fit': 1}),
        ('walk_down', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1}),
        ('walk_side', 0, 3.5, 6.7, 12, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('idle_side', 0, 5.0, 5.02, 2, {'loop': 1, 'faces': 'l'}),
        ('walk_up', 0, 7.2, 7.9, 12, {'loop': 1, 'fit': 1}),
        ('idle_up', 0, 7.5, 7.52, 2, {'loop': 1}),
        ('attack', 0, 9.2, 10.4, 8, {'hw': 1}),
        ('attack2', 0, 13.95, 14.4, 8, {'hw': 1, 'edge': 1, 'area': 2.0}),
        ('skill', 0, 11.1, 12.15, 8, {'hw': 1}),
        ('ult', 0, 15.8, 16.6, 8, {'hw': 1}),
        ('down', 0, 18.65, 19.45, 10, {}),
    ]),
    'hero_golem': dict(H, h=52, clips=[
        ('idle_down', 0, 6.7, 7.6, 8, {'loop': 1, 'fit': 1}),
        ('walk_down', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1}),
        ('walk_side', 0, 2.85, 4.05, 12, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('idle_side', 0, 3.5, 3.52, 2, {'loop': 1, 'faces': 'l'}),
        ('walk_up', 0, 5.0, 6.05, 12, {'loop': 1, 'fit': 1}),
        ('idle_up', 0, 5.4, 5.42, 2, {'loop': 1}),
        ('attack', 0, 7.65, 8.6, 8, {'hw': 1, 'area': 1.5}),
        ('attack2', 0, 9.0, 9.75, 8, {'hw': 1, 'area': 1.5}),
        ('attack3', 0, 11.7, 12.55, 8, {'hw': 1, 'area': 1.5}),
        ('skill', 0, 14.0, 15.1, 8, {'hw': 1, 'area': 2.5}),
        ('ult', 0, 16.0, 16.6, 10, {'hw': 1, 'area': 1.6}),
        ('down', 0, 18.15, 19.25, 10, {'hw': 1}),
    ]),
    'hero_griffin': dict(H, h=52, clips=[
        ('idle_down', 0, 16.7, 17.85, 8, {'loop': 1, 'fit': 1, 'hw': 1}),
        ('walk_down', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1, 'hw': 1}),
        ('walk_side', 0, 0.85, 2.5, 12, {'loop': 1, 'fit': 1, 'hw': 1, 'faces': 'l'}),
        ('idle_side', 0, 2.0, 2.02, 2, {'loop': 1, 'hw': 1, 'faces': 'l'}),
        ('walk_up', 0, 3.35, 4.35, 12, {'loop': 1, 'fit': 1, 'hw': 1}),
        ('idle_up', 0, 3.8, 3.82, 2, {'loop': 1, 'hw': 1}),
        ('attack', 0, 7.2, 8.1, 8, {'hw': 1, 'area': 1.6}),
        ('attack2', 0, 8.2, 9.2, 8, {'hw': 1, 'area': 1.6}),
        ('attack3', 0, 10.7, 11.5, 8, {'hw': 1, 'area': 1.6}),
        ('skill', 0, 11.65, 12.65, 8, {'hw': 1, 'area': 1.7}),
        ('ult', 0, 18.0, 19.2, 8, {'hw': 1, 'area': 1.7}),
    ]),
    'hero_lizard': dict(H, h=52, clips=[
        ('idle_down', 0, 0.0, 1.4, 8, {'loop': 1, 'fit': 1}),
        ('walk_down', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1}),
        ('walk_side', 0, 1.5, 2.85, 12, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('idle_side', 0, 2.2, 2.22, 2, {'loop': 1, 'faces': 'l'}),
        ('walk_up', 0, 3.35, 4.35, 12, {'loop': 1, 'fit': 1}),
        ('idle_up', 0, 3.9, 3.92, 2, {'loop': 1}),
        ('attack', 0, 5.85, 6.5, 8, {'hw': 1, 'area': 1.6}),
        ('attack2', 0, 6.5, 7.5, 8, {'hw': 1, 'area': 1.6}),
        ('attack3', 0, 7.5, 8.05, 8, {'hw': 1, 'area': 1.6}),
        ('skill', 0, 8.8, 9.45, 8, {'hw': 1, 'area': 1.4}),
        ('ult', 0, 15.7, 16.3, 8, {'hw': 1}),
        ('down', 0, 18.2, 19.2, 10, {'hw': 1}),
    ]),
    'hero_medusa': dict(H, h=52, clips=[
        ('idle_down', 0, 0.0, 2.2, 8, {'loop': 1, 'fit': 1}),
        ('walk_down', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1}),
        ('walk_side', 0, 3.15, 3.55, 12, {'loop': 1, 'faces': 'l'}),
        ('idle_side', 0, 3.3, 3.32, 2, {'loop': 1, 'faces': 'l'}),
        ('walk_up', 0, 4.2, 5.85, 12, {'loop': 1, 'fit': 1}),
        ('idle_up', 0, 4.6, 4.62, 2, {'loop': 1}),
        ('attack', 0, 7.65, 8.75, 8, {'hw': 1, 'area': 1.4}),
        ('attack2', 0, 10.2, 11.3, 8, {'hw': 1, 'area': 1.4}),
        ('skill', 0, 12.1, 12.95, 8, {'hw': 1, 'area': 1.3}),
        ('ult', 0, 16.2, 17.0, 8, {'hw': 1}),
        ('down', 0, 17.85, 18.65, 10, {'hw': 1}),
    ]),
    'hero_siren': dict(H, h=52, clips=[
        ('idle_down', 0, 0.0, 2.3, 8, {'loop': 1, 'fit': 1, 'hw': 1}),
        ('walk_down', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1, 'hw': 1}),
        ('walk_side', 0, 2.5, 3.35, 12, {'loop': 1, 'fit': 1, 'hw': 1, 'faces': 'l'}),
        ('idle_side', 0, 3.0, 3.02, 2, {'loop': 1, 'hw': 1, 'faces': 'l'}),
        ('walk_up', 0, 3.7, 5.0, 12, {'loop': 1, 'fit': 1, 'hw': 1}),
        ('idle_up', 0, 4.2, 4.22, 2, {'loop': 1, 'hw': 1}),
        ('attack', 0, 7.0, 8.2, 8, {'hw': 1, 'area': 1.9}),
        ('attack2', 0, 8.1, 8.9, 8, {'hw': 1, 'area': 2.2, 'edge': 1}),
        ('skill', 0, 10.8, 12.2, 8, {'hw': 1, 'area': 3.0, 'edge': 1}),
        ('ult', 0, 15.65, 16.3, 8, {'hw': 1}),
        ('down', 0, 18.35, 19.15, 10, {'hw': 1}),
    ]),
    'hero_werewolf': dict(H, h=52, clips=[
        ('idle_down', 0, 6.7, 8.65, 8, {'loop': 1, 'fit': 1}),
        ('walk_down', 1, 0.2, 3.8, 12, {'loop': 1, 'fit': 1}),
        ('walk_side', 0, 2.65, 3.85, 12, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('idle_side', 0, 3.3, 3.32, 2, {'loop': 1, 'faces': 'l'}),
        ('walk_up', 0, 4.0, 5.85, 12, {'loop': 1, 'fit': 1}),
        ('idle_up', 0, 4.6, 4.62, 2, {'loop': 1}),
        ('attack', 0, 10.0, 11.0, 8, {'hw': 1, 'area': 1.6}),
        ('attack2', 0, 11.0, 12.3, 8, {'hw': 1, 'area': 1.6}),
        ('skill', 0, 15.85, 17.05, 8, {'hw': 1, 'area': 1.4, 'crop': (480, 1280, 0, 720)}),
        ('ult', 0, 9.0, 9.6, 8, {'hw': 1, 'area': 1.4}),
        ('down', 0, 17.4, 18.3, 10, {'hw': 1, 'crop': (480, 1280, 0, 720)}),
    ]),
}

# куда смотрят удары героев в кадре (клип зеркалится по направлению взгляда)
HERO_FACES = {'hero_angel': {'attack': 'l', 'attack2': 'l', 'skill': 'l', 'ult': 'l'}, 'hero_cat': {'attack': 'r', 'attack2': 'l', 'skill': 'l', 'ult': 'l'}, 'hero_fox': {'attack': 'l', 'skill': 'l'}, 'hero_golem': {'attack': 'l', 'attack2': 'r', 'attack3': 'l', 'ult': 'l'}, 'hero_griffin': {'attack': 'l', 'attack2': 'l', 'attack3': 'r'}, 'hero_lizard': {'attack': 'r', 'attack2': 'r', 'attack3': 'r', 'skill': 'r'}, 'hero_medusa': {'attack': 'l', 'attack2': 'r', 'skill': 'r', 'ult': 'r'}, 'hero_siren': {'attack': 'r', 'attack2': 'r'}, 'hero_werewolf': {'attack': 'r', 'attack2': 'r', 'skill': 'r'}}
for _n, _f in HERO_FACES.items():
    for _c in HEROES[_n]['clips']:
        if _c[0] in _f:
            _c[5]['faces'] = _f[_c[0]]

# Новые ролики героев (Higgsfield, 19.11.2026): пустая рука в хвате — оружие рисует игра. Таблица клипов и тайминг
# действий — tools/anims_hf19.json (tools/hf_timing.py); видео указывается частью имени файла, а не номером.
_HF19 = os.path.join(ROOT, 'tools', 'anims_hf19.json')
if os.path.exists(_HF19):
    with open(_HF19, encoding='utf-8') as _fh:
        for _n, _clips in json.load(_fh).items():
            _base = HEROES.get(_n) or HEROES['_'.join(_n.split('_')[:2])]   # скин героя (hero_cat_pilot) — рост как у героя
            HEROES[_n] = dict(H, h=_base['h'], clips=[tuple(_c[:5]) + (dict(_c[5], solid=1),) for _c in _clips])

# жители хаба (20.11.2026): один ролик покоя на каждого — tools/anims_npc20.json
_NPC20 = os.path.join(ROOT, 'tools', 'anims_npc20.json')
if os.path.exists(_NPC20):
    with open(_NPC20, encoding='utf-8') as _fh:
        for _n, _clips in json.load(_fh).items():
            HEROES[_n] = dict(H, h=52, clips=[tuple(_c[:5]) + (dict(_c[5], solid=1),) for _c in _clips])

BOSSES = {
    'boss_ancient_wyvern': dict(B, h=116, clips=[
        ('idle', 0, 4.5, 7.5, 8, {'loop': 1, 'fit': 1}),
        ('walk', 1, 5.0, 8.5, 9, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('attack', 0, 0.8, 1.6, 9, {'area': 1.5}),
        ('attack2', 0, 13.7, 14.3, 9, {'area': 1.6}),
        ('cast', 1, 17.4, 19.95, 8, {'area': 2.0}),
    ]),
    'boss_ash_beast': dict(B, h=108, clips=[
        ('idle', 0, 0.0, 3.0, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 7.0, 10.0, 9, {'loop': 1, 'fit': 1, 'faces': 'l', 'edge': 1}),
        ('attack', 1, 1.2, 2.05, 9, {'area': 1.8}),
        ('attack2', 1, 11.7, 12.45, 9, {'area': 1.8}),
        ('cast', 1, 7.0, 7.6, 8, {'area': 1.6, 'solo': 1}),
    ]),
    'boss_ash_regent': dict(B, h=136, clips=[
        ('idle', 0, 0.0, 3.5, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 6.5, 10.0, 9, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('attack', 1, 2.0, 2.85, 9, {'area': 1.5, 'edge': 1, 'solo': 1}),
        ('attack2', 1, 12.3, 13.35, 9, {'area': 1.6}),
        ('cast', 1, 5.0, 6.0, 8, {'area': 1.5}),
    ]),
    'boss_astral_lord': dict(B, h=140, clips=[
        ('idle', 0, 0.0, 3.0, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 9.0, 11.0, 9, {'loop': 1, 'fit': 1, 'faces': 'l', 'edge': 1, 'open': 3}),
        ('attack', 0, 3.3, 3.85, 9, {'area': 1.8, 'edge': 1}),
        ('attack2', 0, 16.9, 17.6, 9, {'area': 1.6}),
        ('cast', 1, 5.0, 5.5, 10, {'area': 1.6, 'solo': 1}),
    ]),
    'boss_chain_smith': dict(B, h=112, clips=[
        ('idle', 0, 0.0, 3.5, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 4.0, 6.5, 9, {'loop': 1, 'fit': 1}),
        ('attack', 1, 2.1, 3.0, 9, {'solo': 1, 'area': 1.6}),
        ('attack2', 0, 17.4, 18.4, 9, {'area': 1.7}),
        ('cast', 1, 10.4, 11.4, 8, {'area': 1.7, 'edge': 1, 'floor': (0.2, 5), 'solo': 1}),
    ]),
    'boss_eclipse_queen': dict(B, h=132, pivot=0.94, clips=[
        ('idle', 0, 0.0, 6.5, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 8.0, 10.0, 9, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('attack', 1, 0.8, 2.2, 9, {'faces': 'l', 'area': 1.6}),
        ('attack2', 1, 14.8, 16.3, 8, {'area': 1.5}),
        ('cast', 1, 7.8, 9.0, 8, {'area': 1.5}),
    ]),
    'boss_fog_warden': dict(B, h=110, clips=[
        ('idle', 0, 0.0, 3.0, 8, {'loop': 1, 'fit': 1, 'keep': 130, 'hole': 400}),
        ('attack', 0, 16.6, 18.0, 8, {'keep': 130, 'area': 1.7, 'zoom': 1.0}),
        ('attack2', 1, 15.8, 16.9, 9, {'faces': 'r', 'keep': 20, 'area': 1.8}),
        ('cast', 1, 4.35, 5.2, 8, {'solo': 1, 'area': 2.2}),
    ]),
    'boss_garden_elder': dict(B, h=104, clips=[
        ('idle', 0, 0.0, 6.0, 8, {'loop': 1, 'fit': 1, 'keep': 200}),
        ('walk', 0, 7.5, 10.5, 9, {'loop': 1, 'fit': 1, 'faces': 'l', 'keep': 200, 'edge': 1}),
        ('attack', 1, 16.0, 16.6, 9, {'keep': 200, 'area': 1.7, 'edge': 1, 'open': 4}),
        ('attack2', 1, 11.3, 12.7, 8, {'keep': 200, 'area': 2.0, 'edge': 1}),
        ('cast', 1, 5.4, 6.4, 8, {'keep': 200, 'area': 1.7}),
    ]),
    'boss_gate_guardian': dict(B, h=130, pivot=0.94, clips=[
        ('idle', 0, 0.5, 2.8, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 9.5, 11.0, 9, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('attack', 1, 0.2, 0.9, 9, {'area': 1.5, 'edge': 1}),
        ('attack2', 0, 18.9, 19.6, 9, {'area': 1.5, 'edge': 1}),
        ('cast', 1, 13.2, 13.9, 8, {'area': 1.7}),
    ]),
    'boss_glass_thunder': dict(B, h=112, clips=[
        ('idle', 0, 2.0, 8.0, 8, {'loop': 1, 'fit': 1}),
        ('attack', 0, 16.4, 17.6, 8, {'area': 1.7}),
        ('attack2', 1, 0.9, 1.4, 9, {'area': 1.6}),
        ('cast', 0, 18.5, 19.5, 8, {'area': 1.7}),
    ]),
    'boss_illusion_lady': dict(B, h=110, clips=[
        ('idle', 1, 18.5, 19.95, 8, {'loop': 1, 'fit': 1}),
        ('attack', 0, 18.0, 19.8, 8, {'area': 1.8, 'edge': 1, 'zoom': 0.68}),
        ('attack2', 1, 9.9, 11.5, 8, {'solo': 1, 'area': 1.6, 'zoom': 1.0}),
        ('cast', 1, 8.0, 9.4, 8, {'solo': 1, 'area': 1.8, 'zoom': 1.0}),
    ]),
    'boss_mirror_duelist': dict(B, h=112, clips=[
        ('idle', 0, 0.0, 4.0, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 8.0, 11.0, 9, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('attack', 1, 4.0, 5.6, 9, {'area': 1.5}),
        ('attack2', 1, 5.5, 7.0, 9, {'area': 1.5}),
        ('attack3', 1, 15.5, 16.5, 9, {'area': 1.5}),
        ('cast', 1, 12.3, 13.4, 8, {'area': 1.5}),
    ]),
    'boss_moonstone_knight': dict(B, h=112, clips=[
        ('idle', 0, 0.0, 4.0, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 7.0, 10.5, 9, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('attack', 1, 13.3, 15.0, 9, {'faces': 'r', 'area': 1.6}),
        ('attack2', 1, 15.8, 17.2, 9, {'faces': 'r', 'area': 1.6}),
        ('cast', 1, 0.5, 2.5, 8, {'area': 1.6}),
    ]),
    'boss_moth_mother': dict(B, h=108, clips=[
        ('idle', 0, 0.0, 4.5, 8, {'loop': 1, 'fit': 1}),
        ('attack', 0, 4.6, 5.4, 9, {'area': 1.8}),
        ('attack2', 1, 13.7, 15.5, 8, {'solo': 1, 'area': 1.7}),
        ('cast', 1, 7.25, 9.0, 8, {'area': 1.6}),
    ]),
    'boss_pump_giant': dict(B, h=116, clips=[
        ('idle', 0, 0.5, 6.0, 8, {'loop': 1, 'fit': 1, 'edge': 1}),
        ('walk', 0, 8.0, 11.0, 9, {'loop': 1, 'fit': 1, 'faces': 'l', 'edge': 1}),
        ('attack', 1, 0.6, 1.75, 9, {'area': 1.7, 'edge': 1}),
        ('attack2', 1, 11.2, 11.62, 12, {'area': 1.7, 'edge': 1}),
        ('cast', 1, 17.5, 19.5, 8, {'solo': 1, 'area': 1.8}),
    ]),
    'boss_rift_judge': dict(B, h=118, clips=[
        ('idle', 0, 1.5, 5.5, 8, {'loop': 1, 'fit': 1}),
        ('attack', 1, 0.3, 1.4, 9, {'area': 1.5}),
        ('attack2', 1, 11.5, 12.5, 9, {'area': 1.5}),
        ('cast', 0, 17.6, 19.4, 8, {'area': 1.6, 'edge': 1}),
    ]),
    'boss_root_lord': dict(B, h=108, clips=[
        ('idle', 0, 0.0, 2.5, 8, {'loop': 1, 'fit': 1}),
        ('attack', 0, 3.0, 4.5, 8, {'area': 1.8}),
        ('attack2', 0, 5.0, 7.5, 8, {'faces': 'l', 'area': 1.8, 'edge': 1}),
        ('cast', 0, 18.0, 19.5, 8, {'area': 1.7}),
    ]),
    'boss_seal_master': dict(B, h=112, clips=[
        ('idle', 0, 0.0, 2.5, 8, {'loop': 1, 'fit': 1, 'keep': 160}),
        ('attack', 0, 15.0, 16.5, 8, {'faces': 'l', 'keep': 160, 'area': 1.8}),
        ('attack2', 0, 17.0, 18.2, 8, {'faces': 'l', 'keep': 160, 'area': 1.8}),
        ('cast', 1, 14.0, 15.1, 8, {'keep': 160, 'area': 1.7}),
    ]),
    'boss_shell_crab': dict(B, h=104, clips=[
        ('idle', 0, 0.0, 3.5, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 4.5, 9.0, 9, {'loop': 1, 'fit': 1, 'faces': 'l', 'edge': 1}),
        ('attack', 0, 16.0, 17.6, 8, {'area': 1.7, 'edge': 1}),
        ('attack2', 1, 14.8, 16.0, 8, {'area': 1.7, 'edge': 1, 'floor': (0.25, 7), 'solo': 1}),
        ('cast', 1, 10.4, 12.2, 8, {'area': 1.6, 'edge': 1}),
    ]),
    'boss_spring_keeper': dict(B, h=104, clips=[
        ('idle', 0, 0.0, 2.5, 8, {'loop': 1, 'fit': 1, 'solo': 1}),
        ('attack', 1, 5.5, 7.0, 8, {'solo': 1, 'area': 1.6, 'crop_idle': 30}),
        ('attack2', 1, 7.0, 9.5, 8, {'solo': 1, 'area': 1.6, 'crop_idle': 30}),
        ('cast', 1, 17.0, 18.4, 8, {'solo': 1, 'area': 1.5, 'crop_idle': 30}),
    ]),
    'boss_storm_admiral': dict(B, h=134, clips=[
        ('idle', 0, 0.0, 4.0, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 7.0, 10.5, 9, {'loop': 1, 'fit': 1, 'faces': 'l'}),
        ('attack', 1, 13.0, 14.3, 8, {'area': 1.5}),
        ('attack2', 0, 17.6, 18.7, 8, {'area': 1.5}),
        ('cast', 1, 8.75, 9.4, 8, {'solo': 1, 'area': 1.7, 'crop_idle': 8}),
    ]),
    'boss_thorn_queen': dict(B, h=104, clips=[
        ('idle', 0, 0.0, 6.0, 8, {'loop': 1, 'fit': 1}),
        ('walk', 0, 9.0, 13.0, 9, {'loop': 1, 'fit': 1, 'faces': 'r'}),
        ('attack', 1, 3.0, 4.6, 9, {'faces': 'r', 'area': 1.8, 'floor': (0.25, 8), 'solo': 1}),
        ('attack2', 1, 12.5, 14.6, 9, {'faces': 'r', 'area': 1.8, 'floor': (0.25, 8), 'solo': 1}),
        ('cast', 1, 6.4, 7.95, 8, {'area': 1.5, 'floor': (0.25, 8), 'solo': 1, 'crop_idle': 16}),
    ]),
    'boss_thunder_harpy': dict(B, h=108, clips=[
        ('idle', 0, 12.5, 17.5, 8, {'loop': 1, 'fit': 1}),
        ('attack', 1, 12.0, 13.2, 8, {'solo': 1, 'area': 1.7}),
        ('attack2', 1, 0.2, 0.95, 9, {'area': 1.8, 'faces': 'r', 'edge': 1, 'solo': 1}),
        ('cast', 1, 5.2, 5.95, 8, {'area': 1.5, 'solo': 1}),
    ]),
    'boss_wood_captain': dict(B, h=108, clips=[
        ('idle', 0, 0.0, 3.0, 8, {'loop': 1, 'fit': 1}),
        ('attack', 1, 0.2, 0.95, 9, {'area': 1.7, 'edge': 1, 'crop': (0, 1280, 0, 600)}),
        ('attack2', 0, 17.6, 18.6, 9, {'area': 1.7, 'edge': 1}),
        ('cast', 1, 15.4, 16.3, 8, {'area': 1.7, 'edge': 1, 'killred': 0.35, 'solo': 1, 'crop_idle': 40}),
    ]),
}
CHARS = dict(HEROES)
CHARS.update(BOSSES)

# ролики 24.11.2026 (tools/hf24_timing.py): враги, питомцы, скины — целиком новые; боссам добавляются падение и ходьба
_HF24 = os.path.join(ROOT, 'tools', 'anims_hf24.json')
if os.path.exists(_HF24):
    with open(_HF24, encoding='utf-8') as _fh:
        _J = json.load(_fh)
    _clips = lambda cs: [tuple(_c[:5]) + (dict(_c[5], solid=1, gaps=60),) for _c in cs]
    M = {'pivot': 0.94, 'budget': 0.6e6, 'anchor_self': 1, 'band': 0.12, 'sh': 4.0, 'keep': 40}
    for _n, _d in _J['mobs'].items(): CHARS[_n] = dict(M, h=_d['h'], clips=_clips(_d['clips']))
    for _n, _d in _J['pets'].items(): CHARS[_n] = dict(M, h=_d['h'], clips=_clips(_d['clips']), **({'hue': 104} if _n == 'pet_spark' else {}))   # искорка — электрически-голубая
    for _n, _c in _J['skins'].items(): CHARS[_n] = dict(H, h=52, clips=_clips(_c))
    for _n, _d in _J['bosses'].items():
        if _d['full']: CHARS[_n] = dict(B, h=_d['h'], clips=_clips(_d['clips']))
        else: CHARS[_n] = dict(CHARS[_n], clips=CHARS[_n]['clips'] + _clips(_d['clips']))


# ─── видео и кадры ──────────────────────────────────────────────────────────
def videos(name):
    return sorted(glob.glob(os.path.join(SPRITES, name, '*.mp4')))


_SIZES = {}
def video_size(path):
    """(ширина, высота) видео: старые ролики — 1280×720, новые (Seedance) — 480p в 3:4 и другие."""
    if path not in _SIZES:
        probe = os.path.join(os.path.dirname(FFMPEG), 'ffprobe' + ('.exe' if FFMPEG.lower().endswith('.exe') else ''))
        if not os.path.exists(probe): probe = shutil.which('ffprobe') or 'ffprobe'
        out = subprocess.run([probe, '-v', 'error', '-select_streams', 'v:0', '-show_entries', 'stream=width,height', '-of', 'csv=p=0', path],
                             capture_output=True, text=True, check=True).stdout.strip().split(',')
        _SIZES[path] = (int(out[0]), int(out[1]))
    return _SIZES[path]


def grab(path, t0, t1, fps):
    """Кадры отрезка [t0, t1) с частотой fps: uint8 NxHxWx3."""
    if t1 - t0 < 1.0 / fps:      # одиночный кадр
        cmd = [FFMPEG, '-v', 'error', '-ss', '%.3f' % t0, '-i', path, '-frames:v', '1', '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-']
    else:
        cmd = [FFMPEG, '-v', 'error', '-ss', '%.3f' % t0, '-t', '%.3f' % (t1 - t0), '-i', path,
               '-vf', 'fps=%g' % fps, '-f', 'rawvideo', '-pix_fmt', 'rgb24', '-']
    raw = subprocess.run(cmd, capture_output=True, check=True).stdout
    a = np.frombuffer(raw, np.uint8)
    W, H_ = video_size(path)
    n = len(a) // (W * H_ * 3)
    return a[:n * W * H_ * 3].reshape(n, H_, W, 3)


def to_ycc(rgb):
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    y = 0.299 * r + 0.587 * g + 0.114 * b
    cb = 128 - 0.168736 * r - 0.331264 * g + 0.5 * b
    cr = 128 + 0.5 * r - 0.418688 * g - 0.081312 * b
    return np.stack([y, cb, cr], -1)


def border_pixels(a):
    t, l = 14, 22
    return np.concatenate([a[:t].reshape(-1, 3), a[-t:].reshape(-1, 3),
                           a[t:-t, :l].reshape(-1, 3), a[t:-t, -l:].reshape(-1, 3)])


def video_background(path):
    """Цвет фона видео и уровень его шума (для порогов ключа)."""
    frames = grab(path, 0.2, 19.0, 1 / 3.0)
    ycc = to_ycc(np.concatenate([border_pixels(f) for f in frames]).astype(np.float32))
    bg = np.median(ycc, 0)
    d = np.hypot(ycc[:, 1] - bg[1], ycc[:, 2] - bg[2])
    noise = float(np.percentile(d[d < 18], 99))     # выбросы (эффекты) не считаем шумом
    t0 = max(7.0, noise * 1.6)
    return {'bg': bg.tolist(), 't0': t0, 't1': t0 + 20.0}


# ─── связные компоненты (RLE, чистый numpy + python) ─────────────────────────
class Runs:
    """Серии (строка, начало, конец) и их компоненты."""
    def __init__(self, mask, conn8=False):
        h, w = mask.shape
        p = np.zeros((h, w + 2), np.int8)
        p[:, 1:-1] = mask
        d = np.diff(p, axis=1)
        rs, s = np.nonzero(d == 1)
        re, e = np.nonzero(d == -1)
        self.row, self.s, self.e = rs, s, e
        n = len(s)
        parent = list(range(n))
        def find(x):
            while parent[x] != x:
                parent[x] = parent[parent[x]]
                x = parent[x]
            return x
        rows = rs.tolist(); ss = s.tolist(); ee = e.tolist()
        grow = 1 if conn8 else 0
        i = j = 0
        rowstart = {}
        for k, r in enumerate(rows):
            rowstart.setdefault(r, k)
        for k in range(n):
            r = rows[k]
            prev = r - 1
            if prev not in rowstart:
                continue
            q = rowstart[prev]
            while q < n and rows[q] == prev:
                if ss[q] <= ee[k] - 1 + grow and ss[k] <= ee[q] - 1 + grow:
                    a, b = find(q), find(k)
                    if a != b:
                        parent[a] = b
                if ee[q] > ee[k] + grow:
                    break
                q += 1
        roots = [find(k) for k in range(n)]
        uniq, comp = np.unique(np.array(roots, np.int64), return_inverse=True) if n else (np.array([]), np.array([], np.int64))
        self.comp = comp.reshape(-1)
        self.count = len(uniq)
        lens = e - s
        self.area = np.bincount(self.comp, weights=lens, minlength=self.count).astype(np.int64) if n else np.array([], np.int64)

    def bbox(self, c):
        idx = self.comp == c
        return (int(self.s[idx].min()), int(self.e[idx].max()), int(self.row[idx].min()), int(self.row[idx].max()) + 1)

    def paint(self, comps, shape):
        out = np.zeros(shape, bool)
        if len(comps) == 0:
            return out
        wanted = np.zeros(self.count, bool)
        wanted[list(comps)] = True
        for r, a, b in zip(self.row[wanted[self.comp]].tolist(), self.s[wanted[self.comp]].tolist(), self.e[wanted[self.comp]].tolist()):
            out[r, a:b] = True
        return out


def dilate(m, r):
    out = m.copy()
    for _ in range(r):
        n = out.copy()
        n[1:] |= out[:-1]; n[:-1] |= out[1:]
        n[:, 1:] |= out[:, :-1]; n[:, :-1] |= out[:, 1:]
        out = n
    return out


def erode(m, r):
    return ~dilate(~m, r)


# ─── хромакей ────────────────────────────────────────────────────────────────
def key_frame(rgb, vb, opt):
    """Возвращает (rgb float, alpha 0..1) или None-подобную пару, плюс статистику."""
    C = rgb.astype(np.float32)
    ycc = to_ycc(C)
    y0, cb0, cr0 = np.array(vb['bg'], np.float32)
    # локальная поправка цвета фона по рамке кадра (дрейф яркости, виньетка)
    bp = np.median(border_pixels(ycc), 0)
    if abs(bp[1] - cb0) < 12 and abs(bp[2] - cr0) < 12 and abs(bp[0] - y0) < 18:
        y0, cb0, cr0 = bp
    t0 = opt.get('t0', vb['t0']); t1 = opt.get('t1', vb['t1'])
    dC = np.hypot(ycc[..., 1] - cb0, ycc[..., 2] - cr0)
    dY = ycc[..., 0] - y0
    d = np.maximum(dC, np.abs(dY) * 0.72)
    # тень на земле: цвет фона, умноженный на k; похожий на тень пиксель считаем фоном
    k = np.clip(ycc[..., 0] / max(y0, 1.0), 0, 2)
    pred_cb = 128 + k * (cb0 - 128); pred_cr = 128 + k * (cr0 - 128)
    pred_c = np.hypot(pred_cb - 128, pred_cr - 128)
    shadow = (k > 0.15) & (k < 0.985) & (np.hypot(ycc[..., 1] - pred_cb, ycc[..., 2] - pred_cr) < 0.35 * pred_c + opt.get('sh', 3.0))
    alpha = np.clip((d - t0) / (t1 - t0), 0, 1)
    alpha = alpha * alpha * (3 - 2 * alpha)
    h, w = alpha.shape
    if 'crop' in opt:
        x0, x1, y1_, y2 = opt['crop']
        m = np.zeros((h, w), bool); m[y1_:y2, x0:x1] = True
        alpha[~m] = 0
        if 'crop_idle' in opt:          # мягкий край окна: срез наземных эффектов не оставляет прямоугольника
            fw = 26
            ramp = np.minimum(np.clip((np.arange(w) - x0) / fw, 0, 1), np.clip((x1 - np.arange(w)) / fw, 0, 1))
            alpha *= ramp[None, :]
    fg = alpha > 0.5
    # убрать тень ниже линии ног: фигура без теневых пикселей определяет низ
    solid = fg & ~shadow
    if solid.any():
        rows = np.nonzero(solid.sum(1) > 6)[0]      # низ — по ступням, а не по самой большой компоненте
        sy0, sy1 = int(rows.min()), int(rows.max()) + 1
        band = sy1 - int((sy1 - sy0) * opt.get('band', 0.05))
        s_cut = shadow.copy(); s_cut[:band] = False
        # только тень, связанная с внешним фоном (тёмная обувь и складки внутри фигуры не трогаем)
        ext = Runs(~fg | s_cut, conn8=True)
        on_border = (ext.row == 0) | (ext.row == h - 1) | (ext.s == 0) | (ext.e == w)
        outer = ext.paint(np.unique(ext.comp[on_border]).tolist(), fg.shape)
        alpha[s_cut & outer] = 0
        fg = alpha > 0.5
    if not fg.any():
        return None
    if opt.get('killred'):            # чистые красные линии на земле (разметка атаки в кадре видео)
        rows = np.nonzero(fg.sum(1) > 6)[0]
        if len(rows):
            yc = int(rows.max()) + 1 - int((int(rows.max()) + 1 - int(rows.min())) * opt['killred'])
            red = (C[..., 0] > 120) & (C[..., 1] < 60) & (C[..., 2] < 60)
            red = dilate(red, 2)
            red[:yc] = False
            alpha[red] = 0
            fg = alpha > 0.5
    if opt.get('floor'):
        frac, r_f = opt['floor']
        rows = np.nonzero(fg.sum(1) > 6)[0]
        if len(rows):
            yc = int(rows.max()) + 1 - int((int(rows.max()) + 1 - int(rows.min())) * frac)
            cut = fg & ~dilate(erode(fg, r_f), r_f + 2)
            cut[:yc] = False
            alpha[cut] = 0
            fg = alpha > 0.5
    if opt.get('open'):
        r_open = int(opt['open'])
        core = erode(fg, r_open)
        cr = Runs(core, conn8=True)
        if cr.count:
            big = int(np.argmax(cr.area))
            near_core = dilate(cr.paint([big], fg.shape), r_open + 2)
            fg = fg & near_core
            alpha = alpha * near_core
    runs = Runs(fg, conn8=True)
    if runs.count == 0:
        return None
    body = int(np.argmax(runs.area))
    bx0, bx1, by0, by1 = runs.bbox(body)
    keep_m = opt.get('keep', 60)
    big = opt.get('big', 0.45 if keep_m >= 100 else 0.08)     # крупные отдельные куски — клоны и призывы
    keep_c = [body]
    for c in range(runs.count if not opt.get('solo') else 0):
        if c == body or runs.area[c] < 24:
            continue
        x0, x1, y1_, y2 = runs.bbox(c)
        if x1 >= bx0 - keep_m and x0 <= bx1 + keep_m and y2 >= by0 - keep_m and y1_ <= by1 + keep_m and runs.area[c] < runs.area[body] * big:
            keep_c.append(c)
    keep = runs.paint(keep_c, fg.shape)
    # дырки фона внутри фигуры: мелкие заливаем (цвет персонажа, похожий на фон)
    bg_runs = Runs(~keep)
    fill = []
    hole = opt.get('hole', 180)
    border_rows = (bg_runs.row == 0) | (bg_runs.row == h - 1) | (bg_runs.s == 0) | (bg_runs.e == w)
    border_c = set(np.unique(bg_runs.comp[border_rows]).tolist())
    for c in range(bg_runs.count):
        if c not in border_c and bg_runs.area[c] <= hole:
            fill.append(c)
    filled = bg_runs.paint(fill, fg.shape) if fill else np.zeros(fg.shape, bool)
    keep2 = keep | filled
    near = dilate(keep2, 2)
    alpha = alpha * near
    alpha[keep2 & erode(keep2, 1)] = np.maximum(alpha[keep2 & erode(keep2, 1)], 1.0)
    alpha[filled] = 1.0
    if opt.get('solid'):
        # фигура в тёмном контуре (новые ролики на сером фоне): всё, что не связано с фоном у края кадра, — сама фигура.
        # Серые и белые части тела (камень голема, мех оборотня, перья ангела) похожи на фон, но отделены от него контуром.
        ext = Runs(alpha < 0.5)
        on_b = (ext.row == 0) | (ext.row == h - 1) | (ext.s == 0) | (ext.e == w)
        out_c = np.unique(ext.comp[on_b]).tolist()
        if opt.get('gaps'):   # просветы между ногами, крыльями, клешнями: куски ровно цвета фона — тоже фон
            same = (d < 5).astype(np.int32); pref = np.cumsum(np.concatenate([np.zeros((h, 1), np.int32), same], 1), 1)
            hit = np.bincount(ext.comp, weights=(pref[ext.row, ext.e] - pref[ext.row, ext.s]).astype(float), minlength=ext.count)
            out_c = sorted(set(out_c) | set(np.nonzero((ext.area >= opt['gaps']) & (hit > 0.8 * ext.area))[0].tolist()))
        outer = ext.paint(out_c, fg.shape)
        alpha[~dilate(outer, 1)] = 1.0
    # свечения на зелёном фоне: пиксель = фон + свет, поэтому альфа берётся из оставшегося избытка зелёного.
    # Только светлые области, примыкающие к фону или большие: тёмно-зелёная ткань и камни на теле остаются.
    r_b = y0 + 1.402 * (cr0 - 128); g_b = y0 - 0.344136 * (cb0 - 128) - 0.714136 * (cr0 - 128); b_b = y0 + 1.772 * (cb0 - 128)
    bg_ex = g_b - max(r_b, b_b)
    if bg_ex > 25:
        ex = np.clip((C[..., 1] - np.maximum(C[..., 0], C[..., 2])) / bg_ex, 0, 1)
        halo = (ex > 0.10) & (ycc[..., 0] > y0 * 0.85) & (alpha > 0)
        if halo.any():
            hr = Runs(halo, conn8=True)
            out_bg = dilate(alpha <= 0.02, 2)
            pref = np.cumsum(np.concatenate([np.zeros((h, 1), np.int32), out_bg.astype(np.int32)], 1), 1)
            touch = pref[hr.row, hr.e] - pref[hr.row, hr.s] > 0
            tc = np.bincount(hr.comp[touch], minlength=hr.count) > 0
            use = np.nonzero(tc | (hr.area >= 1500))[0]
            hm = hr.paint(use.tolist(), fg.shape)
            alpha[hm] = np.minimum(alpha[hm], np.clip(1 - ex[hm] * 1.9, 0, 1))
            C[hm, 1] = np.minimum(C[hm, 1], np.maximum(C[hm, 0], C[hm, 2]) * 1.02 + 0.5 * (C[hm, 1] - np.maximum(C[hm, 0], C[hm, 2])) * (1 - ex[hm]))
    # despill: восстановить цвет полупрозрачных пикселей края
    r0 = y0 + 1.402 * (cr0 - 128)
    g0 = y0 - 0.344136 * (cb0 - 128) - 0.714136 * (cr0 - 128)
    b0 = y0 + 1.772 * (cb0 - 128)
    B_ = np.array([r0, g0, b0], np.float32)
    soft = (alpha > 0.03) & (alpha < 0.985)
    if soft.any():
        A = alpha[soft][:, None]
        F = (C[soft] - (1 - A) * B_) / np.maximum(A, 0.12)
        C[soft] = np.clip(F, 0, 255)
    # кольцо вокруг мягкого края: цвет края тоже может содержать фон
    ring = (alpha >= 0.985) & ~erode(alpha >= 0.985, 5 if bg_ex > 25 else 2)
    if ring.any():
        # подавление разлива: убрать «лишний» канал цвета фона
        bdom = int(np.argmax(B_))
        c = C[ring]
        others = [i for i in range(3) if i != bdom]
        lim = np.max(c[:, others], 1) * 1.08
        over = c[:, bdom] > lim
        c[over, bdom] = lim[over]
        C[ring] = c
    return C, alpha, {'bbox': bbox_of(alpha > 0.5), 'area': float((alpha > 0.5).sum())}


def bbox_of(m):
    ys = np.nonzero(m.any(1))[0]; xs = np.nonzero(m.any(0))[0]
    return (int(xs.min()), int(xs.max()) + 1, int(ys.min()), int(ys.max()) + 1) if len(xs) else (0, 0, 0, 0)


def feet_y(m):
    """Нижняя строка с заметной массой: тонкие эффекты под ногами не сдвигают якорь."""
    row = m.sum(1)
    if not row.any():
        return 0
    lim = 0.2 * float(np.median(row[row > 0]))
    ys = np.nonzero(row > lim)[0]
    return int(ys.max()) + 1


def mass_x(m):
    """Медиана массы по X — устойчивая к оружию и плащу."""
    col = m.sum(0).astype(np.float64)
    c = np.cumsum(col)
    return float(np.searchsorted(c, c[-1] / 2.0)) if c[-1] else 640.0


# ─── обработка персонажа ─────────────────────────────────────────────────────
def clip_times(c):
    name, vid, t0, t1, fps, opt = c
    return name, vid, t0, t1, fps, opt


def process_clip(path, vb, c, who=''):
    """Ключует кадры клипа; возвращает список кадров {rgb, alpha, stats, t}."""
    name, vid, t0, t1, fps, opt = c
    raw = grab(path, t0, t1, fps)
    out = []
    for i, f in enumerate(raw):
        r = key_frame(f, vb, opt)
        if r is None:
            continue
        C, a, st = r
        if opt.get('solid'):
            # фон неровный (свечение): полупрозрачное тело окрасилось бы цветом фона — берём исходные цвета
            inner = a > 0.35
            C = C.copy(); C[inner] = (f[inner].astype(float) if C.max() > 1.5 else f[inner] / 255.0)
            a = np.where(inner, 1.0, 0.0)
        out.append({'C': C, 'a': a, 'st': st, 't': t0 + i / fps})
    if not out:
        return []
    areas = [f['st']['area'] for f in out]
    med = float(np.median(areas))
    maxr = opt.get('area', 1.8)
    good = []
    dropped = 0
    d_e = d_a = 0
    for f in out:
        a_ = f['a'] > 0.5
        edge = max(a_[:2].sum(), a_[-2:].sum(), a_[:, :2].sum(), a_[:, -2:].sum()) > 90   # кончик плаща/искра не считается
        if f['st']['area'] > med * maxr:
            d_a += 1; continue
        if edge and not opt.get('edge'):
            d_e += 1; continue
        good.append(f)
    if d_a or d_e:
        print('    %s/%s: отброшено %d/%d (площадь %d, край %d)' % (who, name, d_a + d_e, len(out), d_a, d_e))
    return good


def camera_zoom(vids, vbs, ref_vid, vid, cache):
    """Поправка масштаба между видео одного персонажа: рост в первой секунде (исходная камера)."""
    if vid == ref_vid:
        return 1.0
    def height(v):
        if v not in cache:
            hs = []
            for f in grab(vids[v], 0.0, 1.2, 3):
                r = key_frame(f, vbs[v], {'keep': 20})
                if r:
                    hs.append(r[2]['bbox'][3] - r[2]['bbox'][2])
            cache[v] = float(np.median(hs)) if hs else 0.0
        return cache[v]
    if ref_vid not in vbs:
        vbs[ref_vid] = video_background(vids[ref_vid])
    a, b = height(ref_vid), height(vid)
    if not a or not b:
        return 1.0
    z = a / b
    return 1.0 if abs(z - 1) < 0.06 else float(np.clip(z, 0.7, 1.5))


def fit_loop(frames, minlen, target):
    """Подбирает отрезок [i, j) с минимальным скачком между концом и началом; длину тянет к target кадров."""
    n = len(frames)
    if n <= minlen + 1:
        return frames
    thumbs = [f['a'][::8, ::8].astype(np.float32) for f in frames]
    best, bi, bj = 1e18, 0, n
    for i in range(0, max(1, n - minlen)):
        for j in range(i + minlen, n):
            L = j - i
            v = (float(np.mean(np.abs(thumbs[i] - thumbs[j]))) + 0.002) * (1 + 0.8 * max(0, target - L) / target + 0.08 * max(0, L - target) / target)
            if v < best:
                best, bi, bj = v, i, j
    return frames[bi:bj]


def pack(rects, maxw):
    """Стеллажная укладка; rects: [(w,h,idx)] → [(idx, x, y)], (W,H)."""
    order = sorted(rects, key=lambda r: -r[1])
    x = y = PAD; shelf = 0; W = 0; pos = {}
    for w, h, i in order:
        if x + w + PAD > maxw:
            x = PAD; y += shelf + PAD; shelf = 0
        pos[i] = (x, y)
        x += w + PAD; shelf = max(shelf, h); W = max(W, x)
    return pos, W, y + shelf + PAD


def build_char(name, spec, preview=None):
    vids = videos(name)
    if not vids:
        print('нет видео', name); return None
    # видео по части имени файла (новые ролики) → номер в списке
    def vid_of(v):
        if not isinstance(v, str): return v
        for i, p in enumerate(vids):
            if v in os.path.basename(p): return i
        raise SystemExit('нет ролика %s у %s' % (v, name))
    spec = dict(spec, clips=[(c[0], vid_of(c[1])) + tuple(c[2:]) for c in spec['clips']])
    print(name, '...', flush=True)
    vbs = {}
    results = {}
    for c in spec['clips']:
        cname, vid, t0, t1, fps, opt = c
        for key in ('keep', 'band', 'sh'):
            if key in spec:
                opt.setdefault(key, spec[key])
        if 'crop_idle' in opt and 'idle' in results:     # окно по телу в покое (отрезать наземные эффекты и призывы по бокам)
            bbs = [f['st']['bbox'] for f in results['idle'][1]]
            m_c = opt['crop_idle']
            opt['crop'] = (max(0, int(np.median([b[0] for b in bbs])) - m_c), min(1280, int(np.median([b[1] for b in bbs])) + m_c), 0, 720)
        if vid not in vbs:
            vbs[vid] = video_background(vids[vid])
        fr = process_clip(vids[vid], vbs[vid], c, name)
        if not fr:
            print('   ПУСТО %s/%s' % (name, cname)); continue
        if opt.get('loop') and opt.get('fit'):
            walk = cname.startswith('walk')
            target = int(fps * (0.9 if walk else 2.2))
            fr = fit_loop(fr, max(5, int(fps * (0.55 if walk else 1.2))), target)
        results[cname] = (c, fr)
    ref = results.get('idle_down') or results.get('idle') or next(iter(results.values()))
    heights = [f['st']['bbox'][3] - f['st']['bbox'][2] for f in ref[1]]
    H_ref = float(np.median(heights))
    # якорь: низ и центр масс эталонного клипа
    ax0 = float(np.median([mass_x(f['a'] > 0.5) for f in ref[1]]))
    ay0 = float(np.median([feet_y(f['a'] > 0.5) for f in ref[1]]))
    k0 = PPU * spec['h'] * spec['pivot'] / H_ref
    print('   рост эталона: %.0f px видео, k=%.3f, якорь (%.0f, %.0f)' % (H_ref, k0, ax0, ay0))
    # кадры → обрезанные RGBA в масштабе атласа
    items = []
    log = []
    cache = {}
    for cname, (c, fr) in results.items():
        _, vid, t0, t1, fps, opt = c
        zoom = opt.get('zoom')
        if zoom is None:
            zoom = camera_zoom(vids, vbs, ref[0][1], vid, cache)
        k = k0 * zoom
        log.append('%s:%d×%.2f' % (cname, len(fr), zoom))
        ax, ay = ax0, ay0
        if opt.get('anchor') == 'self' or spec.get('anchor_self'):
            ax = float(np.median([mass_x(f['a'] > 0.5) for f in fr]))
            ay = float(np.median([feet_y(f['a'] > 0.5) for f in fr]))
        if cname == 'down':
            ay = float(np.median([f['st']['bbox'][3] for f in fr[-4:]]))
        for fi, f in enumerate(fr):
            items.append(make_item(cname, fi, f, k, ax, ay))
    print('   %s: %s' % (name, ' '.join(log)))
    # атлас
    area = sum((it['w'] + PAD) * (it['h'] + PAD) for it in items)
    maxw = min(ATLAS_MAX, int(math.sqrt(area) * 1.25) + 8)
    rects = [(it['w'], it['h'], i) for i, it in enumerate(items)]
    pos, W, Hh = pack(rects, maxw)
    atlas = Image.new('RGBA', (W, Hh), (0, 0, 0, 0))
    for i, it in enumerate(items):
        x, y = pos[i]
        atlas.paste(it['im'], (x, y))
        it['x'], it['y'] = x, y
    if spec.get('hue'):   # сдвиг оттенка всего листа (0–255)
        hsv = np.asarray(atlas.convert('RGB').convert('HSV')).copy(); hsv[..., 0] = (hsv[..., 0].astype(int) + spec['hue']) % 256
        al_ = atlas.getchannel('A'); atlas = Image.fromarray(hsv, 'HSV').convert('RGBA'); atlas.putalpha(al_)
    dest = os.path.join(SPRITES, name, 'anim_0.webp')
    for f in glob.glob(os.path.join(SPRITES, name, 'anim_*.webp')):
        os.remove(f)
    for q in (82, 75, 68, 60, 52, 44):
        atlas.save(dest, 'WEBP', quality=q, alpha_quality=88, method=4)
        sz = os.path.getsize(dest)
        if sz <= spec['budget']:
            break
    print('   атлас %dx%d, %d кадров, %.2f МБ (q=%d)' % (W, Hh, len(items), sz / 1e6, q), flush=True)
    meta = {'src': ['assets/sprites/%s/anim_0.webp' % name], 'ppu': PPU, 'h': spec['h'], 'clips': {}}
    for cname, (c, fr) in results.items():
        _, vid, t0, t1, fps, opt = c
        cl = {'fps': fps, 'frames': []}
        if opt.get('loop'): cl['loop'] = 1
        if opt.get('hw'): cl['hw'] = 1
        if opt.get('faces'): cl['faces'] = opt['faces']
        if opt.get('hit'): cl['hit'] = opt['hit']      # доля клипа, на которой приходится удар
        for it in items:
            if it['clip'] == cname:
                cl['frames'].append([it['x'], it['y'], it['w'], it['h'], it['dx'], it['dy']])
        meta['clips'][cname] = cl
    if preview:
        write_preview(name, meta, atlas, preview)
    return meta


def make_item(cname, fi, f, k, ax, ay):
    C, a = f['C'], f['a']
    x0, x1, y0, y1 = bbox_of(a > 0.01)
    # прямоугольник в координатах атласа, выровненный по сетке k от якоря
    ix0 = math.floor((x0 - ax) * k) - 1
    iy0 = math.floor((y0 - ay) * k) - 1
    ix1 = math.ceil((x1 - ax) * k) + 1
    iy1 = math.ceil((y1 - ay) * k) + 1
    w, h = ix1 - ix0, iy1 - iy0
    vx0 = ax + ix0 / k; vy0 = ay + iy0 / k
    vx1 = ax + ix1 / k; vy1 = ay + iy1 / k
    box = (max(0.0, vx0), max(0.0, vy0), min(float(a.shape[1]), vx1), min(float(a.shape[0]), vy1))   # размер кадра своего видео
    rgba = np.dstack([np.clip(C, 0, 255), a * 255]).astype(np.uint8)
    im = Image.fromarray(rgba, 'RGBA').convert('RGBa').resize((w, h), Image.LANCZOS, box=box).convert('RGBA')
    return {'clip': cname, 'i': fi, 'im': im, 'w': w, 'h': h, 'dx': ix0, 'dy': iy0}


def write_preview(name, meta, atlas, outdir):
    """Контрольный лист: каждый клип в строку, кадры на пурпурном фоне, линия ног."""
    os.makedirs(outdir, exist_ok=True)
    cellw = 110 if meta['h'] < 80 else 170
    cellh = 118 if meta['h'] < 80 else 170
    rows = []
    for cname, cl in meta['clips'].items():
        n = len(cl['frames'])
        idx = [0] if n == 1 else sorted(set(int(round(i * (n - 1) / 7.0)) for i in range(8)))
        rows.append((cname, [cl['frames'][i] for i in idx], n))
    im = Image.new('RGB', (cellw * 8 + 90, cellh * len(rows)), (255, 0, 255))
    d = ImageDraw.Draw(im)
    half = 1.0 / PPU if meta['h'] < 80 else 0.5 / PPU
    for r, (cname, frs, n) in enumerate(rows):
        y = r * cellh
        d.text((2, y + 2), '%s\n%d' % (cname, n), fill=(0, 0, 0))
        for i, (x, yy, w, h, dx, dy) in enumerate(frs):
            ox = 90 + i * cellw + cellw // 2
            base = y + cellh - 8
            sub = atlas.crop((x, yy, x + w, yy + h))
            s = half * 2 if meta['h'] < 80 else half * 2
            nw, nh = max(1, int(w * s)), max(1, int(h * s))
            sub = sub.resize((nw, nh), Image.LANCZOS)
            im.paste(sub, (ox + int(dx * s), base + int(dy * s)), sub)
            d.line((ox - 40, base, ox + 40, base), fill=(0, 255, 255))
    im.save(os.path.join(outdir, name + '.png'))


# ─── числовой профиль видео (для подбора клипов и масштаба) ──────────────────
def probe(name):
    for iv, path in enumerate(videos(name)):
        vb = video_background(path)
        print(name, 'видео', iv, os.path.basename(path)[:28], 'bg', [round(x) for x in vb['bg']], 't0 %.1f' % vb['t0'])
        fr = grab(path, 0.0, 20.0, 2)
        for i, f in enumerate(fr):
            r = key_frame(f, vb, {})
            if r is None:
                print('  %.1f пусто' % (i / 2)); continue
            _, a, st = r
            x0, x1, y0, y1 = st['bbox']
            print('  %5.1f  h %3d w %4d area %6d cx %3d bottom %3d%s' % (i / 2, y1 - y0, x1 - x0, st['area'], mass_x(a > .5), y1, ' E' if (x0 <= 1 or x1 >= 1279 or y0 <= 1 or y1 >= 719) else ''))


def _build(a):
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8')
    return build_char(a[0], CHARS[a[0]], a[1])


def main():
    if hasattr(sys.stdout, 'reconfigure'):
        sys.stdout.reconfigure(encoding='utf-8')
    ap = argparse.ArgumentParser()
    ap.add_argument('names', nargs='*')
    ap.add_argument('--probe', action='store_true')
    ap.add_argument('--preview')
    ap.add_argument('-j', '--jobs', type=int, default=1)
    args = ap.parse_args()
    names = args.names or list(CHARS)
    if args.probe:
        for n in names:
            probe(n)
        return
    anims = {}
    if os.path.exists(ANIMS_JSON):
        with open(ANIMS_JSON, encoding='utf-8') as f:
            anims = json.load(f)
    if not args.names:
        anims = {}
    if args.jobs > 1:
        from concurrent.futures import ProcessPoolExecutor
        with ProcessPoolExecutor(args.jobs) as ex:
            for n, meta in zip(names, ex.map(_build, [(n, args.preview) for n in names])):
                if meta:
                    anims[n] = meta
    else:
        for n in names:
            meta = build_char(n, CHARS[n], args.preview)
            if meta:
                anims[n] = meta
    with open(ANIMS_JSON, 'w', encoding='utf-8') as f:
        json.dump(anims, f, ensure_ascii=False, separators=(',', ':'))
    print('anims.json: %d персонажей, %.1f КБ' % (len(anims), os.path.getsize(ANIMS_JSON) / 1024))


if __name__ == '__main__':
    main()
