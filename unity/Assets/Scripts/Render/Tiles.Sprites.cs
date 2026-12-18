// Спрайты декора процедурных карт (порт функции sprite из src/render/tiles.js): каждый вид рисуется один раз
// на маленький холст и кэшируется по ключу «вид|палитра|вариант». Рендер сортирует их по Y вместе с существами.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

public static partial class Tiles {
  // ---------- спрайты декора (сортируются по Y) ----------
  static readonly Dictionary<string, Canvas> cache = new Dictionary<string, Canvas>();

  // Неизвестный вид — null (холст при этом создаётся и бросается, как в JS).
  public static Canvas Sprite(string type, TileTheme th, string extra = null) {
    string key = type + "|" + th.Name + "|" + (extra ?? "");
    Canvas cached;
    if (cache.TryGetValue(key, out cached)) return cached;
    Canvas c = GfxHost.CreateCanvas(); Ctx g = c.GetContext();
    g.ImageSmoothingEnabled = false;
    void px(double x, double y, double w, double h, string col) { g.FillStyle = col; g.FillRect(x, y, w, h); }
    switch (type) {
      case "pillar":
        c.Width = 16; c.Height = 30;
        px(2, 26, 12, 3, "rgba(0,0,0,0.3)");
        px(3, 4, 10, 23, th.Face[0]); px(3, 4, 2, 23, th.Rim); px(11, 4, 2, 23, th.Face[2]);
        for (int y = 8; y < 26; y += 5) px(3, y, 10, 1, th.Face[2]);
        px(1, 1, 14, 4, th.Rim); px(1, 4, 14, 1, th.Face[2]); px(2, 25, 12, 3, th.Face[1]);
        break;
      case "crate":
        c.Width = 16; c.Height = 20;
        px(1, 17, 14, 3, "rgba(0,0,0,0.3)");
        px(1, 4, 14, 14, "#8a5a2b"); px(1, 4, 14, 2, "#b07a3c"); px(1, 16, 14, 2, "#5e3a1a");
        px(1, 4, 2, 14, "#6e451f"); px(13, 4, 2, 14, "#6e451f");
        for (int i = 0; i < 10; i++) px(3 + i, 6 + i, 1, 1, "#6e451f");
        px(3, 10, 10, 1, "#6e451f");
        break;
      case "barrel":
        c.Width = 16; c.Height = 20;
        px(2, 17, 12, 3, "rgba(0,0,0,0.3)");
        px(3, 4, 10, 14, "#7a4a24"); px(2, 6, 12, 10, "#7a4a24"); px(4, 4, 3, 14, "#9a6232");
        px(2, 8, 12, 1, "#3e3e48"); px(2, 14, 12, 1, "#3e3e48"); px(3, 3, 10, 2, "#5e3a1a");
        break;
      case "crackwall": {   // стена с трещиной: цвет стены этажа, швы кладки, трещины и крошка у основания
        c.Width = 16; c.Height = extra == "n" ? 32 : 18;
        var top = c.Height - 16;
        if (extra == "n") { px(0, 0, 16, 16, th.Top); px(0, 0, 16, 1, th.Rim); }
        px(0, top, 16, 16, th.Face[1]); px(0, top, 16, 2, th.Rim);
        for (int y = top + 5; y < top + 16; y += 5) px(0, y, 16, 1, th.Face[2]);
        px(5, top + 2, 1, 3, th.Face[2]); px(11, top + 7, 1, 3, th.Face[2]);
        px(4, top + 3, 2, 1, "#14101a"); px(6, top + 4, 1, 3, "#14101a"); px(7, top + 7, 2, 1, "#14101a"); px(9, top + 8, 1, 4, "#14101a"); px(10, top + 12, 2, 1, "#14101a");
        px(5, top + 3, 1, 1, th.Rim); px(8, top + 6, 1, 1, th.Rim);
        px(2, c.Height - 2, 2, 2, th.Face[2]); px(12, c.Height - 2, 3, 2, th.Face[2]);
        break;
      }
      case "ev_camp":   // лагерь наёмников: шатёр, флажок, костёр
        c.Width = 32; c.Height = 26;
        px(2, 23, 28, 3, "rgba(0,0,0,0.3)");
        for (int i = 0; i < 12; i++) px(16 - i, 7 + i, i * 2 + 1, 1, i % 3 == 0 ? "#a8783a" : "#c8984a");
        px(4, 19, 25, 4, "#b88840"); px(14, 13, 5, 10, "#3a2414"); px(15, 14, 3, 1, "#5e3a1a");
        px(16, 1, 1, 7, "#5e3a1a"); px(17, 1, 5, 3, "#d84040");
        px(25, 20, 6, 3, "#5e3a1a"); px(26, 17, 4, 3, "#ff8a2a"); px(27, 15, 2, 2, "#ffd23f");
        break;
      case "fest_autumn": case "fest_winter": case "fest_spring": case "fest_summer": {   // праздничная лавка: навес в цветах праздника
        c.Width = 30; c.Height = 30;
        string[] C = type == "fest_autumn" ? new[] { "#e8822a", "#7a3a0a", "#ffd07a" } : type == "fest_winter" ? new[] { "#5fa8e8", "#f4f8ff", "#ffffff" } : type == "fest_spring" ? new[] { "#ff8ac0", "#fff0f6", "#ffd6ea" } : new[] { "#ffd23f", "#e84a2a", "#fff3b0" };
        px(1, 27, 28, 3, "rgba(0,0,0,0.3)");
        px(3, 8, 2, 20, "#6a4424"); px(25, 8, 2, 20, "#6a4424");
        px(2, 18, 26, 8, "#8a5a32"); px(2, 18, 26, 2, "#a8784a"); px(3, 25, 24, 1, "#5e3a1a");
        for (int i = 0; i < 7; i++) px(1 + i * 4, 3, 4, 6, i % 2 != 0 ? C[1] : C[0]);
        for (int i = 0; i < 7; i++) px(2 + i * 4, 9, 2, 2, i % 2 != 0 ? C[1] : C[0]);
        px(1, 2, 28, 1, C[2]);
        if (type == "fest_autumn") { foreach (var x in new[] { 5, 13, 20 }) { px(x, 14, 5, 4, "#e8822a"); px(x + 2, 13, 1, 1, "#3a7a2a"); px(x + 1, 15, 1, 1, "#ffe07a"); px(x + 3, 15, 1, 1, "#ffe07a"); } px(9, 11, 3, 4, "#e04a2a"); px(10, 12, 1, 2, "#ffd07a"); px(19, 11, 3, 4, "#e04a2a"); px(20, 12, 1, 2, "#ffd07a"); }
        if (type == "fest_winter") { px(1, 1, 28, 2, "#ffffff"); px(6, 12, 5, 6, "#d84040"); px(8, 12, 1, 6, "#ffd23f"); px(6, 14, 5, 1, "#ffd23f"); px(17, 11, 6, 7, "#2a7a3a"); px(19, 9, 2, 2, "#2a7a3a"); px(19, 8, 2, 1, "#ffd23f"); px(18, 13, 1, 1, "#d84040"); px(21, 15, 1, 1, "#5fd3ff"); }
        if (type == "fest_spring") { foreach (var (x, y) in new[] { (6, 14), (12, 13), (19, 14) }) { px(x, y, 4, 4, "#ff8ac0"); px(x + 1, y + 1, 2, 2, "#ffe07a"); } px(4, 12, 2, 2, "#ffd6ea"); px(24, 12, 2, 2, "#ffd6ea"); }
        if (type == "fest_summer") { px(12, 11, 6, 6, "#ffd23f"); px(14, 9, 2, 10, "#ffd23f"); px(10, 13, 10, 2, "#ffd23f"); px(13, 12, 4, 4, "#fff3b0"); px(5, 15, 3, 3, "#e84a2a"); px(22, 15, 3, 3, "#9be22d"); }
        break;
      }
      case "fest_pumpkin":   // тыква-фонарь
        c.Width = 14; c.Height = 12;
        px(1, 10, 12, 2, "rgba(0,0,0,0.3)");
        px(2, 3, 10, 8, "#e8822a"); px(1, 4, 12, 6, "#e8822a"); px(4, 3, 1, 8, "#c8681a"); px(9, 3, 1, 8, "#c8681a"); px(3, 9, 8, 2, "#c8681a");
        px(6, 1, 2, 2, "#3a7a2a"); px(3, 5, 2, 2, "#ffe07a"); px(9, 5, 2, 2, "#ffe07a"); px(4, 8, 6, 1, "#ffe07a");
        break;
      case "fest_lanternpost":   // столб с бумажным фонарём
        c.Width = 14; c.Height = 30;
        px(3, 27, 8, 3, "rgba(0,0,0,0.3)");
        px(5, 4, 2, 24, "#4a2a14"); px(5, 4, 7, 2, "#4a2a14"); px(10, 6, 1, 3, "#3a2414");
        px(7, 9, 7, 10, "#e04a2a"); px(8, 8, 5, 1, "#3a2414"); px(8, 19, 5, 1, "#3a2414"); px(8, 10, 1, 8, "#ff8a5a"); px(10, 11, 2, 6, "#ffd07a");
        break;
      case "fest_snowman":   // снеговик
        c.Width = 14; c.Height = 20;
        px(1, 18, 12, 2, "rgba(0,0,0,0.3)");
        px(2, 11, 10, 8, "#f4f8ff"); px(1, 12, 12, 6, "#f4f8ff"); px(2, 17, 10, 1, "#c8d6e8");
        px(4, 4, 6, 7, "#f4f8ff"); px(3, 5, 8, 5, "#f4f8ff"); px(4, 1, 6, 3, "#2a2a3a"); px(3, 3, 8, 1, "#2a2a3a");
        px(5, 6, 1, 1, "#1a1a2a"); px(8, 6, 1, 1, "#1a1a2a"); px(7, 7, 3, 1, "#ff8a2a");
        px(3, 10, 8, 2, "#d84040"); px(9, 11, 2, 4, "#d84040"); px(7, 13, 1, 1, "#1a1a2a"); px(7, 15, 1, 1, "#1a1a2a");
        break;
      case "fest_tree":   // ёлка с игрушками и звездой
        c.Width = 20; c.Height = 32;
        px(3, 30, 14, 2, "rgba(0,0,0,0.3)"); px(9, 27, 3, 4, "#5e3a1a");
        for (int i = 0; i < 4; i++) { var hw = 3 + i * 2; px(10 - hw, 6 + i * 5, hw * 2 + 1, 6, "#2a7a3a"); px(10 - hw, 6 + i * 5, hw, 1, "#3a9a4a"); }
        foreach (var (x, y, col) in new[] { (7, 10, "#d84040"), (12, 13, "#ffd23f"), (5, 18, "#5fd3ff"), (14, 20, "#d84040"), (9, 24, "#ffd23f"), (4, 25, "#ff8ac0"), (15, 26, "#5fd3ff") }) px(x, y, 2, 2, col);
        px(9, 1, 3, 3, "#ffd23f"); px(10, 0, 1, 5, "#ffd23f"); px(8, 2, 5, 1, "#ffd23f");
        break;
      case "fest_flowers":   // клумба
        c.Width = 16; c.Height = 12;
        px(1, 10, 14, 2, "rgba(0,0,0,0.25)"); px(1, 7, 14, 4, "#5a3a1a"); px(2, 6, 12, 2, "#3a7a2a");
        foreach (var (x, col) in new[] { (2, "#ff8ac0"), (6, "#ffd23f"), (10, "#ff8ac0"), (13, "#c8a0ff") }) { px(x, 3, 3, 3, col); px(x + 1, 4, 1, 1, "#fff3b0"); px(x + 1, 6, 1, 1, "#3a7a2a"); }
        break;
      case "fest_sakura":   // цветущая сакура
        c.Width = 20; c.Height = 28;
        px(4, 26, 12, 2, "rgba(0,0,0,0.3)"); px(9, 14, 3, 13, "#6a3a2a"); px(7, 18, 2, 2, "#6a3a2a"); px(12, 16, 2, 2, "#6a3a2a");
        foreach (var (x, y, w2, h2) in new[] { (3, 4, 14, 9), (1, 7, 18, 6), (5, 1, 10, 4), (4, 12, 12, 3) }) px(x, y, w2, h2, "#ffb7da");
        foreach (var (x, y) in new[] { (5, 5), (12, 3), (15, 9), (3, 10), (9, 8), (13, 12) }) px(x, y, 2, 2, "#ff8ac0");
        px(7, 3, 2, 1, "#ffe6f2"); px(11, 6, 2, 1, "#ffe6f2");
        break;
      case "fest_sunflower":   // подсолнух
        c.Width = 12; c.Height = 26;
        px(2, 24, 8, 2, "rgba(0,0,0,0.3)"); px(5, 10, 2, 15, "#3a7a2a"); px(2, 15, 3, 2, "#5a9a3a"); px(7, 18, 3, 2, "#5a9a3a");
        px(2, 2, 8, 8, "#ffd23f"); px(1, 4, 10, 4, "#ffd23f"); px(4, 1, 4, 10, "#ffd23f"); px(4, 4, 4, 4, "#7a4a1a"); px(5, 5, 1, 1, "#a8784a");
        break;
      case "fest_flag":   // столб с флажками
        c.Width = 18; c.Height = 30;
        px(4, 28, 10, 2, "rgba(0,0,0,0.3)"); px(8, 2, 2, 27, "#8a8e9a"); px(8, 1, 2, 2, "#ffd23f");
        for (int i = 0; i < 4; i++) { var col = new[] { "#e84a2a", "#ffd23f", "#5fd3ff", "#9be22d" }[i]; px(10, 4 + i * 5, 6 - i, 3, col); px(10, 5 + i * 5, 7 - i, 1, col); }
        break;
      case "stablepost":   // конюх у коновязи: столб с подковой, седло на перекладине, ведро
        c.Width = 30; c.Height = 30;
        px(2, 27, 26, 3, "rgba(0,0,0,0.3)");
        px(4, 6, 3, 22, "#6a4424"); px(23, 6, 3, 22, "#6a4424"); px(3, 8, 24, 3, "#8a5a32"); px(3, 8, 24, 1, "#a8784a");
        px(11, 0, 8, 7, "#d8c8a0"); px(12, 1, 6, 5, "#b8a070"); px(13, 2, 4, 1, "#5a4430"); px(14, 6, 2, 2, "#6a4424");   // вывеска
        px(13, 3, 1, 2, "#8a8e9a"); px(16, 3, 1, 2, "#8a8e9a"); px(13, 2, 4, 1, "#8a8e9a");   // подкова
        px(9, 11, 12, 5, "#7a3a1a"); px(10, 11, 10, 2, "#a85a2a"); px(14, 16, 2, 4, "#5a2a10"); px(13, 19, 4, 1, "#c8c8d0");   // седло и стремя
        px(19, 21, 6, 6, "#7a7e8a"); px(20, 22, 4, 1, "#5fd3ff"); px(19, 21, 6, 1, "#9aa0ac");   // ведро с водой
        px(6, 22, 8, 5, "#d8b84a"); px(7, 21, 6, 1, "#e8d070"); px(8, 23, 1, 3, "#b8983a"); px(11, 23, 1, 3, "#b8983a");   // сноп сена
        break;
      case "stablepen":   // загон в данже: две загородки и сено
        c.Width = 34; c.Height = 22;
        px(1, 19, 32, 3, "rgba(0,0,0,0.3)");
        foreach (var x in new[] { 2, 12, 21, 31 }) px(x, 6, 2, 14, "#6a4424");
        px(1, 9, 33, 2, "#8a5a32"); px(1, 14, 33, 2, "#8a5a32"); px(1, 9, 33, 1, "#a8784a");
        px(13, 14, 8, 6, "#d8b84a"); px(14, 13, 6, 1, "#e8d070"); px(15, 15, 1, 4, "#b8983a"); px(18, 15, 1, 4, "#b8983a");
        px(5, 1, 6, 5, "#d8c8a0"); px(6, 2, 4, 1, "#8a8e9a"); px(6, 3, 1, 2, "#8a8e9a"); px(9, 3, 1, 2, "#8a8e9a");
        break;
      case "hay":   // тюк сена
        c.Width = 16; c.Height = 13;
        px(1, 10, 14, 3, "rgba(0,0,0,0.3)");
        px(1, 3, 14, 8, "#d8b84a"); px(1, 3, 14, 2, "#e8d070"); px(1, 9, 14, 2, "#b8983a");
        px(4, 3, 1, 8, "#8a5a32"); px(11, 3, 1, 8, "#8a5a32"); px(3, 6, 2, 1, "#f0e0a0"); px(9, 5, 2, 1, "#f0e0a0");
        break;
      case "trough":   // поилка
        c.Width = 22; c.Height = 12;
        px(1, 9, 20, 3, "rgba(0,0,0,0.3)");
        px(1, 4, 20, 6, "#6a4424"); px(2, 4, 18, 2, "#5fb0e8"); px(3, 4, 6, 1, "#bfe8ff"); px(1, 9, 3, 2, "#4a2a14"); px(18, 9, 3, 2, "#4a2a14");
        break;
      case "fence":   // секция загородки
        c.Width = 16; c.Height = 14;
        px(0, 11, 16, 3, "rgba(0,0,0,0.25)");
        px(2, 2, 2, 11, "#6a4424"); px(12, 2, 2, 11, "#6a4424"); px(0, 4, 16, 2, "#8a5a32"); px(0, 8, 16, 2, "#8a5a32"); px(0, 4, 16, 1, "#a8784a");
        break;
      case "ev_traveler":   // раненый путник: сидит у стены, плащ, повязка, посох
        c.Width = 20; c.Height = 22;
        px(2, 19, 16, 3, "rgba(0,0,0,0.3)");
        px(5, 10, 10, 10, "#6a4a2a"); px(4, 14, 12, 6, "#5a3a1a"); px(7, 5, 6, 6, "#e8c8a0"); px(6, 4, 8, 3, "#4a3a2a");
        px(7, 7, 6, 1, "#d84040"); px(8, 9, 1, 1, "#2a1a10"); px(11, 9, 1, 1, "#2a1a10");
        px(15, 3, 1, 17, "#8a6a3a"); px(14, 2, 3, 2, "#a88a5a"); px(3, 17, 3, 2, "#d84040");
        break;
      case "ev_fortune":   // гадалка: столик с фиолетовой скатертью и хрустальным шаром, фигура в капюшоне
        c.Width = 24; c.Height = 26;
        px(2, 23, 20, 3, "rgba(0,0,0,0.3)");
        px(8, 2, 8, 9, "#3a2a5a"); px(9, 5, 6, 4, "#e8c8a0"); px(10, 6, 1, 1, "#2a1a3a"); px(13, 6, 1, 1, "#2a1a3a"); px(7, 1, 10, 2, "#5a3a8a");
        px(2, 14, 20, 9, "#5a2a7a"); px(2, 14, 20, 2, "#8a5ab0"); px(4, 20, 2, 3, "#3a1a5a"); px(18, 20, 2, 3, "#3a1a5a");
        px(9, 9, 6, 6, "#b8e0ff"); px(10, 10, 2, 2, "#ffffff"); px(9, 14, 6, 1, "#8a6ac0");
        break;
      case "ev_alchemist":   // алхимик: стол с колбами, котелок
        c.Width = 26; c.Height = 22;
        px(2, 19, 22, 3, "rgba(0,0,0,0.3)");
        px(2, 11, 22, 3, "#8a5a32"); px(3, 14, 2, 6, "#5e3a1a"); px(21, 14, 2, 6, "#5e3a1a");
        px(4, 6, 3, 5, "#9be22d"); px(5, 4, 1, 2, "#c8c8d0"); px(9, 7, 3, 4, "#ff5a8a"); px(10, 5, 1, 2, "#c8c8d0"); px(14, 5, 3, 6, "#5ac8ff"); px(15, 3, 1, 2, "#c8c8d0");
        px(18, 7, 6, 4, "#3a3a44"); px(19, 6, 4, 1, "#9be22d"); px(20, 4, 1, 2, "#c8ffa0");
        break;
      case "ev_slots":   // игровой автомат: красный корпус, окно с барабанами, рычаг
        c.Width = 20; c.Height = 28;
        px(2, 25, 16, 3, "rgba(0,0,0,0.3)");
        px(3, 4, 13, 22, "#a8281e"); px(3, 4, 13, 2, "#d0402c"); px(4, 2, 11, 3, "#ffd23f");
        px(5, 9, 9, 6, "#f2e6c8"); px(5, 9, 9, 1, "#3a3a44"); px(6, 11, 2, 2, "#d84040"); px(9, 11, 2, 2, "#ffd23f"); px(12, 11, 1, 2, "#5ac8ff");
        px(5, 18, 9, 3, "#5a1a12"); px(7, 19, 5, 1, "#ffd23f");
        px(16, 8, 1, 8, "#c8c8d0"); px(16, 6, 3, 3, "#d84040");
        break;
      case "godstatue":   // статуя богини: постамент, мантия, нимб, камень на груди
        c.Width = 18; c.Height = 32;
        px(2, 29, 14, 3, "rgba(0,0,0,0.3)");
        px(2, 24, 14, 6, th.Face[1]); px(2, 24, 14, 1, th.Rim); px(3, 26, 12, 1, th.Face[2]);
        px(6, 9, 6, 15, "#d8d2c0"); px(5, 13, 8, 11, "#d8d2c0"); px(4, 18, 10, 6, "#c8c0aa"); px(6, 9, 2, 15, "#f0ead8"); px(11, 12, 1, 12, "#a8a090");
        px(7, 4, 4, 5, "#e8e2d0"); px(7, 4, 1, 5, "#fffaf0");
        px(5, 2, 8, 1, "#ffd76a"); px(4, 3, 1, 1, "#ffd76a"); px(13, 3, 1, 1, "#ffd76a");
        px(3, 12, 2, 6, "#e8e2d0"); px(13, 12, 2, 6, "#e8e2d0"); px(8, 15, 2, 2, "#ffd76a");
        break;
      case "stall":   // лавка торговца: полосатый навес, прилавок с товаром, торговец в капюшоне
        c.Width = 34; c.Height = 26;
        px(2, 23, 30, 3, "rgba(0,0,0,0.3)");
        px(14, 8, 6, 5, "#4a3a6a"); px(16, 9, 2, 2, "#f0c8a0"); px(15, 7, 4, 1, "#5a4a7a");
        px(3, 12, 28, 11, "#7a4a24"); px(3, 12, 28, 2, "#9a6232"); px(3, 21, 28, 2, "#5e3a1a");
        for (int i = 0; i < 8; i++) px(1 + i * 4, 3, 4, 5, i % 2 != 0 ? "#f2e6c8" : "#c0403a");
        px(1, 8, 32, 1, "#5e1a12"); px(3, 8, 2, 5, "#5e3a1a"); px(29, 8, 2, 5, "#5e3a1a");
        px(7, 10, 3, 3, "#5ac8ff"); px(22, 9, 4, 4, "#ffd23f"); px(10, 9, 2, 4, "#ff5a6e"); px(26, 10, 3, 3, "#9aa4b4");
        break;
      case "seal":   // печать испытания: кристалл с руной на каменной тумбе
        c.Width = 20; c.Height = 24;
        px(2, 21, 16, 3, "rgba(0,0,0,0.3)");
        px(4, 12, 12, 10, th.Face[1]); px(4, 12, 12, 1, th.Rim); px(5, 20, 10, 2, th.Face[2]);
        px(6, 2, 8, 10, "#3a2a4a"); px(5, 4, 10, 6, "#3a2a4a"); px(7, 3, 6, 8, "#5a3a7a");
        px(9, 4, 2, 6, "#ff5a8a"); px(8, 6, 4, 2, "#ff5a8a");
        break;
      case "xbarrel":   // взрывная бочка: красная, жёлтый знак огня, пробка-фитиль
        c.Width = 16; c.Height = 20;
        px(2, 17, 12, 3, "rgba(0,0,0,0.3)");
        px(3, 4, 10, 14, "#a8281e"); px(2, 6, 12, 10, "#a8281e"); px(4, 4, 3, 14, "#d0402c"); px(11, 5, 2, 12, "#7a1a12");
        px(2, 8, 12, 1, "#3e3e48"); px(2, 14, 12, 1, "#3e3e48"); px(3, 3, 10, 2, "#5e1a12");
        px(5, 9, 6, 4, "#ffd23f"); px(7, 9, 2, 3, "#2a1a10"); px(7, 12, 2, 1, "#2a1a10");
        px(7, 1, 2, 2, "#cfcfd8");
        break;
      case "vase":   // ваза в цветах этажа
        c.Width = 16; c.Height = 20;
        px(3, 17, 10, 3, "rgba(0,0,0,0.3)");
        px(5, 2, 6, 2, th.Face[2]); px(6, 4, 4, 3, th.Face[1]); px(4, 7, 8, 9, th.Face[1]); px(3, 9, 10, 5, th.Face[1]); px(5, 16, 6, 2, th.Face[2]);
        px(5, 8, 2, 7, th.Rim); px(4, 11, 8, 1, th.Accent); px(6, 13, 4, 1, th.Accent);
        break;
      case "pot":
        c.Width = 16; c.Height = 18;
        px(3, 15, 10, 3, "rgba(0,0,0,0.3)");
        px(4, 6, 8, 10, th.Face[1]); px(3, 8, 10, 6, th.Face[1]); px(5, 4, 6, 3, th.Face[2]); px(5, 7, 2, 7, th.Rim);
        px(4, 10, 8, 1, th.Accent);
        break;
      case "plant":
        c.Width = 16; c.Height = 24;
        px(3, 21, 10, 3, "rgba(0,0,0,0.3)");
        px(4, 15, 8, 7, "#8a4a2a"); px(4, 15, 8, 2, "#a8603a");
        foreach (var (x, y, w, h) in new[] { (7, 3, 2, 12), (3, 6, 4, 3), (9, 4, 4, 3), (2, 10, 5, 3), (9, 9, 5, 3), (6, 1, 4, 3) }) px(x, y, w, h, th.Grass);
        px(4, 7, 2, 1, th.Detail); px(11, 5, 1, 1, th.Detail);
        break;
      case "shelf":
        c.Width = 16; c.Height = 30;
        px(0, 2, 16, 28, "#4a2e1a"); px(1, 3, 14, 26, "#5e3a20");
        for (int y = 9; y < 30; y += 7) px(1, y, 14, 1, "#3a2212");
        for (int y = 4; y < 28; y += 7) for (int x = 2; x < 14; x += 3) px(x, y, 2, 5, new[] { "#a8333f", "#3c66ad", "#4f8a3e", "#c99a3a" }[(x + y) % 4]);
        break;
      case "counter":
        c.Width = 16; c.Height = 22;
        px(0, 6, 16, 14, "#6e451f"); px(0, 4, 16, 4, "#b07a3c"); px(0, 8, 16, 1, "#4a2e14");
        px(0, 19, 16, 3, "rgba(0,0,0,0.3)");
        for (int x = 3; x < 16; x += 6) px(x, 10, 1, 9, "#5e3a1a");
        break;
      case "fireplace":
        c.Width = 48; c.Height = 34;
        px(0, 2, 48, 32, "#5d4e40"); px(0, 2, 48, 4, "#9a8672"); px(2, 6, 44, 2, "#7c6a58");
        px(10, 12, 28, 22, "#1a1210"); px(8, 10, 32, 3, "#9a8672");
        for (int x = 0; x < 48; x += 8) px(x, 16, 1, 18, "#4b4040");
        break;
      case "vending":
        c.Width = 24; c.Height = 44;
        px(1, 40, 22, 4, "rgba(0,0,0,0.35)");
        px(1, 2, 22, 40, "#2c3e6b"); px(1, 2, 22, 3, "#4a63a0"); px(1, 2, 2, 40, "#3a5288"); px(21, 2, 2, 40, "#1f2c4e");
        px(4, 7, 13, 22, "#0d1a2e"); px(4, 7, 13, 1, "#5fd3ff");
        for (int r = 0; r < 3; r++) { px(5, 12 + r * 6, 11, 1, "#41557d"); for (int k = 0; k < 3; k++) px(6 + k * 4, 9 + r * 6, 2, 3, new[] { "#ff6b6b", "#ffd23f", "#5fd36a" }[(r + k) % 3]); }
        px(18, 8, 3, 6, "#141c30"); px(18.5, 9, 2, 1, "#ffd23f"); px(18, 16, 3, 3, "#ff5c8a");
        px(4, 32, 16, 6, "#0a1222"); px(5, 33, 14, 1, "#41557d");
        px(3, 0, 18, 3, "#ffcf4a"); px(6, 0, 12, 2, "#fff1a8");
        break;
      case "forge":
        c.Width = 48; c.Height = 40;
        px(2, 36, 44, 4, "rgba(0,0,0,0.35)");
        px(4, 14, 40, 24, "#3d3a44"); px(4, 14, 40, 3, "#6a6672"); px(4, 35, 40, 3, "#26242c");
        for (int x = 4; x < 44; x += 8) px(x, 17, 1, 18, "#2a2830");
        px(16, 20, 16, 12, "#1a0c06"); px(14, 18, 20, 3, "#6a6672");
        px(10, 2, 8, 13, "#4b4752"); px(10, 2, 8, 2, "#77727f"); px(30, 2, 8, 13, "#4b4752"); px(30, 2, 8, 2, "#77727f");
        px(36, 24, 10, 6, "#55505e"); px(38, 22, 6, 2, "#77727f");
        break;
      case "torch":
        c.Width = 10; c.Height = 16;
        px(3, 7, 4, 2, "#6e6672"); px(4, 9, 2, 6, "#5e3a1a"); px(3, 6, 4, 1, "#8a8296");
        break;
      case "banner":
        c.Width = 20; c.Height = 26;
        px(0, 0, 20, 2, "#c9a441"); px(2, 2, 16, 20, "#7a2fb0"); px(2, 22, 6, 3, "#7a2fb0"); px(12, 22, 6, 3, "#7a2fb0");
        px(8, 7, 4, 8, "#ffcf4a"); px(6, 9, 8, 4, "#ffcf4a"); px(9, 5, 2, 2, "#fff1a8");
        break;
      case "pedestal":
        c.Width = 26; c.Height = 12;
        px(1, 4, 24, 8, "#4a4458"); px(1, 2, 24, 4, "#7a7290"); px(3, 3, 20, 1, "#9e96b8"); px(1, 10, 24, 2, "#2c2838");
        break;
      // ---- лобби: табличка комнаты, стойка с оружием, горн кузницы ----
      case "sign":
        c.Width = 28; c.Height = 22;
        px(13, 12, 2, 10, "#5e3a1a"); px(1, 1, 26, 12, "#3a2414"); px(2, 2, 24, 10, "#b07a3c"); px(2, 2, 24, 2, "#d9a456"); px(2, 10, 24, 2, "#8a5a2b");
        px(4, 5, 20, 1, "#6e451f"); px(4, 8, 14, 1, "#6e451f");
        break;
      case "rack":
        c.Width = 16; c.Height = 30;
        px(1, 4, 14, 24, "#4a2e1a"); px(2, 5, 12, 22, "#5e3a20");
        foreach (var (x, col) in new[] { (4, "#dfe6ee"), (8, "#c9a441"), (12, "#9fd8ff") }) { px(x - 1, 7, 2, 14, col); px(x - 2, 20, 4, 2, "#8a5a2b"); px(x - 1, 22, 2, 4, "#6e451f"); }
        break;
      case "forgedeco":
        return Sprite("forge", th);
      // ---- стихийные предметы арен ----
      case "sakura": case "moontree": {
        c.Width = 40; c.Height = 54;
        string[] leaf = type == "sakura" ? new[] { "#e8649a", "#ff9cc4", "#ffd0e4" } : new[] { "#3e6aa8", "#6fa0d8", "#c4e4ff" };
        px(12, 50, 16, 4, "rgba(0,0,0,0.3)");
        px(17, 30, 6, 21, "#6a3e22"); px(17, 30, 2, 21, "#8a5a32"); px(13, 46, 14, 4, "#5a3420");
        px(22, 34, 8, 3, "#6a3e22"); px(10, 36, 8, 3, "#6a3e22");
        foreach (var (x, y, w, h, k) in new[] { (4, 12, 32, 20, 0), (8, 4, 24, 14, 0), (2, 18, 14, 12, 1), (24, 16, 14, 12, 1), (10, 8, 12, 8, 1), (16, 14, 10, 6, 2), (6, 22, 6, 4, 2), (28, 22, 6, 4, 2), (12, 30, 16, 6, 0) }) px(x, y, w, h, leaf[k]);
        px(4, 30, 32, 2, "rgba(0,0,0,0.18)");
        break;
      }
      case "lantern":
        c.Width = 12; c.Height = 24;
        px(1, 21, 10, 3, "rgba(0,0,0,0.3)");
        px(4, 14, 4, 8, "#8a8296"); px(2, 20, 8, 2, "#6e6672"); px(1, 6, 10, 2, "#6e6672"); px(3, 8, 6, 6, "#3a3444"); px(4, 9, 4, 4, "#ffcf6a"); px(0, 4, 12, 2, "#8a8296"); px(4, 2, 4, 2, "#8a8296");
        break;
      case "ruin":
        c.Width = 16; c.Height = 28;
        px(1, 25, 14, 3, "rgba(0,0,0,0.3)");
        px(3, 6, 10, 20, "#7a7e96"); px(3, 6, 2, 20, "#9a9eb8"); px(11, 6, 2, 20, "#5a5e74");
        px(3, 4, 4, 2, "#7a7e96"); px(8, 2, 5, 4, "#7a7e96"); px(5, 12, 6, 1, "#5a5e74"); px(4, 18, 7, 1, "#5a5e74");
        px(2, 23, 12, 3, "#6a6e84"); px(12, 10, 2, 4, "#4f7a5a"); px(4, 20, 2, 3, "#4f7a5a");
        break;
      case "rod":
        c.Width = 10; c.Height = 42;
        px(1, 39, 8, 3, "rgba(0,0,0,0.3)");
        px(4, 6, 2, 34, "#8a8f9c"); px(4, 6, 1, 34, "#c4c9d6"); px(2, 36, 6, 4, "#4a4e5c");
        for (int y = 14; y < 34; y += 4) px(3, y, 4, 2, "#c87a3a");
        px(3, 1, 4, 5, "#ffe14a"); px(4, 0, 2, 2, "#fff7c4");
        break;
      case "brazier":
        c.Width = 18; c.Height = 22;
        px(2, 19, 14, 3, "rgba(0,0,0,0.3)");
        px(4, 12, 2, 8, "#3a3440"); px(12, 12, 2, 8, "#3a3440"); px(8, 13, 2, 7, "#3a3440");
        px(1, 8, 16, 5, "#4a4452"); px(1, 8, 16, 1, "#7a7484"); px(3, 6, 12, 2, "#2a1a14"); px(5, 6, 8, 1, "#ff6a1a");
        break;
      case "anvil":
        c.Width = 18; c.Height = 14;
        px(1, 11, 16, 3, "rgba(0,0,0,0.3)");
        px(5, 7, 8, 5, "#3e3a46"); px(3, 10, 12, 2, "#2e2a36"); px(1, 3, 16, 4, "#5a5664"); px(0, 3, 3, 2, "#5a5664"); px(1, 3, 16, 1, "#8a8696");
        break;
      case "crystal":
        c.Width = 18; c.Height = 28;
        px(2, 25, 14, 3, "rgba(0,0,0,0.3)");
        g.FillStyle = "#7a4ad8"; g.BeginPath(); g.MoveTo(9, 0); g.LineTo(14, 10); g.LineTo(12, 26); g.LineTo(6, 26); g.LineTo(4, 10); g.ClosePath(); g.Fill();
        g.FillStyle = "#b48cff"; g.BeginPath(); g.MoveTo(9, 0); g.LineTo(4, 10); g.LineTo(9, 14); g.ClosePath(); g.Fill();
        g.FillStyle = "#5fd3ff"; g.BeginPath(); g.MoveTo(3, 12); g.LineTo(6, 18); g.LineTo(5, 26); g.LineTo(1, 26); g.LineTo(0, 18); g.ClosePath(); g.Fill();
        g.FillStyle = "#e6d6ff"; g.FillRect(8, 3, 1, 6);
        break;
      case "starstone":
        c.Width = 16; c.Height = 24;
        px(1, 21, 14, 3, "rgba(0,0,0,0.3)");
        px(4, 10, 8, 12, "#4a4078"); px(4, 10, 2, 12, "#6a5aa8"); px(2, 20, 12, 2, "#3a3060");
        break;
      case "mirror":
        c.Width = 16; c.Height = 30;
        px(2, 27, 12, 3, "rgba(0,0,0,0.3)");
        px(7, 20, 2, 8, "#c9a441"); px(4, 26, 8, 2, "#c9a441");
        g.FillStyle = "#c9a441"; g.BeginPath(); g.Ellipse(8, 11, 7, 10, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "#bfe3ff"; g.BeginPath(); g.Ellipse(8, 11, 5, 8, 0, 0, U.TAU); g.Fill();
        px(5, 6, 2, 6, "#ffffff");
        break;
      case "skull":
        c.Width = 30; c.Height = 18;
        px(2, 15, 26, 3, "rgba(0,0,0,0.3)");
        px(4, 5, 16, 10, "#e8e0cc"); px(18, 8, 10, 6, "#e8e0cc"); px(4, 5, 16, 2, "#fffaf0"); px(8, 8, 3, 3, "#2a2420"); px(20, 12, 8, 1, "#c9c0aa");
        px(2, 2, 4, 4, "#d8d0bc"); px(1, 0, 3, 3, "#d8d0bc"); px(22, 14, 1, 2, "#fffaf0"); px(25, 14, 1, 2, "#fffaf0");
        break;
      case "window":
        c.Width = 14; c.Height = 22;
        px(0, 0, 14, 22, "#2a2440"); px(2, 2, 10, 18, "#3a6ad8"); px(2, 2, 5, 9, "#d84a6a"); px(7, 11, 5, 9, "#ffcf4a"); px(7, 2, 5, 9, "#4ad8a0");
        px(6, 2, 1, 18, "#2a2440"); px(2, 10, 10, 1, "#2a2440"); px(4, 0, 6, 2, "#5a5480");
        break;
      // ---- город и земли «Пути героя»: дом (крыша по extra: red / blue / green), собор, фонтан, колодец ----
      case "house": {
        c.Width = 80; c.Height = 76;
        string[] roof = extra == "blue" ? new[] { "#3e62a8", "#2f4d86", "#5a82c8" } : extra == "green" ? new[] { "#4f8a4a", "#3c6c38", "#6aa860" } : new[] { "#b8443a", "#93332c", "#d8655a" };
        px(4, 72, 72, 4, "rgba(0,0,0,0.3)");
        px(8, 36, 64, 38, "#e9dcc2"); px(8, 36, 64, 2, "#f6ecd8"); px(8, 70, 64, 4, "#c9b896");
        foreach (int bx in new[] { 8, 38, 70 }) px(bx, 36, 2, 38, "#7a4a2a");
        px(8, 52, 64, 2, "#7a4a2a");
        foreach (int wx in new[] { 14, 52 }) { px(wx - 1, 41, 16, 11, "#7a4a2a"); px(wx, 42, 14, 9, "#bfe3ff"); px(wx + 6, 42, 2, 9, "#7a4a2a"); px(wx, 46, 14, 1, "#7a4a2a"); px(wx + 1, 43, 3, 2, "#ffffff"); }
        px(33, 55, 14, 19, "#5a3420"); px(34, 56, 12, 18, "#7a4a2a"); px(39, 56, 2, 18, "#5a3420"); px(43, 64, 2, 2, "#ffd23f"); px(31, 54, 18, 2, "#5a3420");
        for (int y = 0; y < 34; y++) {
          double half = Math.Min(40, 6 + y * 1.06), x0 = U.Round(40 - half), w = U.Round(half * 2);
          px(x0, 4 + y, w, 1, (y % 4 == 3) ? roof[1] : roof[0]);
          if (y % 4 == 1) px(x0 + 1, 4 + y, w - 2, 1, roof[2]);
        }
        px(36, 2, 8, 4, roof[1]);
        px(56, 4, 8, 14, "#8a8296"); px(56, 4, 8, 2, "#a8a0b8"); px(57, 2, 6, 2, "#5d5866");
        break;
      }
      case "church": {
        c.Width = 144; c.Height = 150;
        px(6, 146, 132, 4, "rgba(0,0,0,0.3)");
        // зал
        px(14, 70, 116, 78, "#d9d2c4"); px(14, 70, 116, 3, "#ece6da"); px(14, 142, 116, 6, "#b8b0a2");
        for (int y = 76; y < 142; y += 8) px(14, y, 116, 1, "#c6bdae");
        foreach (int bx in new[] { 14, 36, 104, 126 }) { px(bx, 70, 4, 78, "#b8b0a2"); px(bx, 70, 1, 78, "#ece6da"); }
        foreach (int wx in new[] { 24, 112 }) { px(wx - 1, 88, 10, 34, "#6a6476"); px(wx, 90, 8, 31, "#7a6ad0"); px(wx + 3, 90, 2, 31, "#4a3a8a"); px(wx, 104, 8, 2, "#4a3a8a"); px(wx + 1, 92, 2, 6, "#c8b8ff"); }
        // крыша зала
        for (int y = 0; y < 30; y++) { double half = Math.Min(62, 14 + y * 1.7), x0 = U.Round(72 - half), w = U.Round(half * 2); px(x0, 42 + y, w, 1, y % 4 == 3 ? "#2e3d6e" : "#3c4f8a"); if (y % 4 == 1) px(x0 + 2, 42 + y, w - 4, 1, "#5468a8"); }
        // башня
        px(54, 18, 36, 56, "#cfc8ba"); px(54, 18, 36, 2, "#ece6da"); px(54, 18, 3, 56, "#ece6da"); px(87, 18, 3, 56, "#a8a092");
        g.FillStyle = "#6a6476"; g.BeginPath(); g.Arc(72, 44, 10, 0, U.TAU); g.Fill();
        g.FillStyle = "#7a6ad0"; g.BeginPath(); g.Arc(72, 44, 8, 0, U.TAU); g.Fill();
        px(71, 36, 2, 16, "#ffd23f"); px(64, 43, 16, 2, "#ffd23f"); px(69, 41, 6, 6, "#c8b8ff");
        px(62, 58, 20, 10, "#3a3448"); px(64, 60, 16, 8, "#ffd76a");
        // шпиль со звездой
        for (int y = 0; y < 18; y++) { int half = 2 + y, x0 = 72 - half; px(x0, 2 + y, half * 2, 1, y % 3 == 2 ? "#2e3d6e" : "#3c4f8a"); }
        px(70, 0, 4, 4, "#ffd23f"); px(68, 1, 8, 2, "#ffd23f");
        // двери
        px(58, 108, 28, 40, "#3a2414"); px(60, 110, 24, 38, "#6b3f22"); px(71, 110, 2, 38, "#3a2414");
        g.FillStyle = "#3a2414"; g.BeginPath(); g.Arc(72, 110, 14, Math.PI, 0); g.Fill();
        g.FillStyle = "#6b3f22"; g.BeginPath(); g.Arc(72, 110, 12, Math.PI, 0); g.Fill();
        px(56, 106, 32, 2, "#ffd23f"); px(66, 126, 2, 3, "#ffd23f"); px(76, 126, 2, 3, "#ffd23f");
        px(52, 144, 40, 4, "#e6dfd2");
        break;
      }
      case "fountain":
        c.Width = 64; c.Height = 52;
        px(4, 46, 56, 6, "rgba(0,0,0,0.25)");
        g.FillStyle = "#9a9488"; g.BeginPath(); g.Ellipse(32, 34, 30, 15, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "#c9c2b2"; g.BeginPath(); g.Ellipse(32, 32, 30, 14, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "#3f86c4"; g.BeginPath(); g.Ellipse(32, 32, 25, 10, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "#6ab4ec"; g.BeginPath(); g.Ellipse(30, 30, 17, 6, 0, 0, U.TAU); g.Fill();
        px(28, 10, 8, 22, "#c9c2b2"); px(28, 10, 2, 22, "#e6dfd2"); px(24, 8, 16, 4, "#b8b0a2");
        px(30, 2, 4, 8, "#bfe6ff"); px(26, 6, 2, 6, "#bfe6ff"); px(36, 6, 2, 6, "#bfe6ff"); px(31, 0, 2, 3, "#ffffff");
        break;
      case "well":
        c.Width = 28; c.Height = 38;
        px(2, 34, 24, 4, "rgba(0,0,0,0.25)");
        px(4, 22, 20, 14, "#8a8296"); px(4, 22, 20, 3, "#a8a0b8"); px(6, 24, 16, 3, "#2a4a6a");
        px(5, 6, 2, 17, "#6b3f22"); px(21, 6, 2, 17, "#6b3f22"); px(2, 2, 24, 5, "#93332c"); px(2, 2, 24, 1, "#d8655a"); px(12, 10, 4, 6, "#7a4a2a");
        break;
      case "torii":
        c.Width = 56; c.Height = 44;
        px(8, 8, 4, 36, "#c8283a"); px(44, 8, 4, 36, "#c8283a"); px(8, 8, 1, 36, "#e85a6a"); px(44, 8, 1, 36, "#e85a6a");
        px(0, 2, 56, 4, "#2a2a34"); px(2, 6, 52, 3, "#c8283a"); px(6, 14, 44, 3, "#c8283a"); px(26, 9, 4, 5, "#c8283a");
        px(25, 9, 6, 4, "#ffcf4a");
        break;
      case "eclipse":
        c.Width = 22; c.Height = 22;
        px(2, 19, 18, 3, "rgba(0,0,0,0.3)");
        px(3, 14, 16, 6, "#3a3456"); px(3, 14, 16, 1, "#6a6496");
        g.FillStyle = "#ffcf4a"; g.BeginPath(); g.Arc(11, 7, 7, 0, U.TAU); g.Fill();
        g.FillStyle = "#120c20"; g.BeginPath(); g.Arc(12, 7, 6, 0, U.TAU); g.Fill();
        break;
      case "crown":
        c.Width = 20; c.Height = 24;
        px(2, 21, 16, 3, "rgba(0,0,0,0.3)");
        px(5, 12, 10, 10, "#4a4078"); px(3, 20, 14, 2, "#3a3060"); px(4, 10, 12, 2, "#6a5aa8");
        px(4, 4, 12, 5, "#ffcf4a"); px(4, 1, 2, 3, "#ffcf4a"); px(9, 0, 2, 4, "#ffcf4a"); px(14, 1, 2, 3, "#ffcf4a"); px(9, 5, 2, 2, "#d84a6a"); px(5, 6, 1, 1, "#5fd3ff"); px(14, 6, 1, 1, "#5fd3ff");
        break;
      case "portalpad":
        c.Width = 40; c.Height = 22;
        g.FillStyle = "#3a3550"; g.BeginPath(); g.Ellipse(20, 11, 19, 10, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "#58507a"; g.BeginPath(); g.Ellipse(20, 10, 16, 8, 0, 0, U.TAU); g.Fill();
        g.FillStyle = "#2b2740"; g.BeginPath(); g.Ellipse(20, 10, 11, 5, 0, 0, U.TAU); g.Fill();
        break;
      // ---- ещё детали биомов ----
      case "shrine":   // маленькое святилище с красной крышей (сакура)
        c.Width = 18; c.Height = 24;
        px(1, 21, 16, 3, "rgba(0,0,0,0.3)");
        px(3, 10, 12, 11, "#8a5a36"); px(3, 10, 12, 2, "#a8744a"); px(6, 13, 6, 8, "#3a2418"); px(8, 15, 2, 3, "#ffcf6a");
        px(0, 6, 18, 4, "#c8303a"); px(1, 4, 16, 2, "#e04a50"); px(4, 2, 10, 2, "#c8303a"); px(0, 9, 18, 1, "#7a1a20");
        px(2, 20, 14, 2, "#6e6a7a"); px(8, 0, 2, 2, "#ffd23f");
        break;
      case "sapling":   // молодая сакура (проходима)
        c.Width = 14; c.Height = 22;
        px(2, 19, 10, 3, "rgba(0,0,0,0.22)");
        px(6, 10, 2, 11, "#6e4a2a"); px(5, 15, 1, 2, "#6e4a2a");
        px(2, 3, 10, 8, "#ffb3d0"); px(4, 1, 6, 3, "#ffc4dc"); px(1, 6, 2, 3, "#ff9cc4"); px(11, 5, 2, 3, "#ff9cc4"); px(4, 4, 2, 2, "#ffffff88");
        break;
      case "lamppost":   // лунный фонарный столб
        c.Width = 10; c.Height = 40;
        px(1, 37, 8, 3, "rgba(0,0,0,0.3)");
        px(4, 10, 2, 28, "#3a4458"); px(4, 10, 1, 28, "#5a6680"); px(2, 34, 6, 4, "#2a3244");
        px(1, 4, 8, 7, "#2a3244"); px(2, 5, 6, 5, "#9fd8ff"); px(3, 6, 4, 3, "#e8f8ff"); px(3, 2, 4, 2, "#2a3244");
        break;
      case "rootsbig":   // корни из-под пола (проходимы)
        c.Width = 22; c.Height = 12;
        px(0, 9, 22, 3, "rgba(0,0,0,0.2)");
        px(1, 6, 8, 3, "#5a3a20"); px(8, 4, 6, 3, "#6e4a2a"); px(13, 6, 8, 3, "#5a3a20"); px(4, 3, 3, 4, "#6e4a2a"); px(16, 3, 2, 4, "#6e4a2a");
        px(9, 4, 4, 1, "#8a6a3a"); px(2, 6, 4, 1, "#7a5a30");
        break;
      case "owlstatue":
        c.Width = 14; c.Height = 26;
        px(1, 23, 12, 3, "rgba(0,0,0,0.3)");
        px(2, 18, 10, 6, "#6a6e84"); px(2, 18, 10, 1, "#8a8ea6");
        px(3, 6, 8, 12, "#7a7e96"); px(3, 4, 2, 3, "#7a7e96"); px(9, 4, 2, 3, "#7a7e96"); px(3, 6, 2, 12, "#9a9eb8");
        px(4, 8, 2, 2, "#9fd8ff"); px(8, 8, 2, 2, "#9fd8ff"); px(6, 11, 2, 1, "#c9a441"); px(4, 13, 6, 4, "#6a6e84");
        break;
      case "cannon":
        c.Width = 20; c.Height = 16;
        px(1, 13, 18, 3, "rgba(0,0,0,0.3)");
        px(2, 9, 12, 5, "#6e451f"); px(3, 13, 3, 3, "#3a2418"); px(10, 13, 3, 3, "#3a2418");
        px(5, 4, 14, 6, "#3a3e4a"); px(5, 4, 14, 2, "#5a5e6a"); px(17, 3, 3, 8, "#2a2e38"); px(4, 5, 2, 4, "#2a2e38");
        break;
      case "net":   // рыболовная сеть на полу (проходима)
        c.Width = 18; c.Height = 10;
        px(0, 8, 18, 2, "rgba(0,0,0,0.18)");
        for (int x = 1; x < 17; x += 3) px(x, 1, 1, 8, "#b08a50");
        for (int y = 2; y < 9; y += 3) px(0, y, 18, 1, "#b08a50");
        px(2, 3, 2, 2, "#ffffff66"); px(13, 6, 3, 2, "#e8c070");
        break;
      case "cauldron":
        c.Width = 18; c.Height = 18;
        px(1, 15, 16, 3, "rgba(0,0,0,0.3)");
        px(3, 7, 12, 8, "#2a2a32"); px(2, 8, 14, 5, "#2a2a32"); px(3, 7, 12, 1, "#4a4a56"); px(4, 14, 2, 3, "#1a1a20"); px(12, 14, 2, 3, "#1a1a20");
        px(4, 5, 10, 3, "#ff7a2f"); px(5, 4, 8, 2, "#ffb13b"); px(7, 2, 2, 2, "#ffd23f"); px(10, 3, 1, 1, "#fff3c4");
        break;
      case "bonepile":   // кости на полу (проходимы)
        c.Width = 16; c.Height = 9;
        px(1, 7, 14, 2, "rgba(0,0,0,0.2)");
        px(1, 4, 9, 2, "#e8e0cc"); px(0, 3, 2, 4, "#e8e0cc"); px(9, 3, 2, 4, "#e8e0cc"); px(8, 1, 6, 5, "#f2ecdc"); px(9, 2, 1, 1, "#2a1d14"); px(12, 2, 1, 1, "#2a1d14");
        break;
      case "orrery":   // астролябия (астрал)
        c.Width = 18; c.Height = 30;
        px(2, 27, 14, 3, "rgba(0,0,0,0.3)");
        px(7, 16, 4, 11, "#4a4078"); px(4, 25, 10, 3, "#3a3060");
        g.StrokeStyle = "#ffcf4a"; g.LineWidth = 1; g.BeginPath(); g.Ellipse(9, 9, 8, 3, 0.4, 0, U.TAU); g.Stroke(); g.BeginPath(); g.Ellipse(9, 9, 3, 8, 0.4, 0, U.TAU); g.Stroke();
        px(7, 7, 4, 4, "#fff3b0"); px(15, 6, 2, 2, "#9fd8ff"); px(2, 12, 2, 2, "#ff8ad8");
        break;
      case "floatrock":   // парящий камешек со свечением (проходим)
        c.Width = 12; c.Height = 18;
        px(3, 16, 6, 2, "rgba(0,0,0,0.18)");
        px(2, 3, 8, 5, th.Face[0]); px(3, 2, 6, 1, th.Rim); px(3, 8, 6, 2, th.Face[2]); px(5, 10, 2, 1, th.Face[2]);
        px(4, 4, 2, 1, th.Accent);
        break;
      case "scroll":   // свиток на стене (сакура)
        c.Width = 12; c.Height = 22;
        px(1, 0, 10, 2, "#6e451f"); px(2, 2, 8, 17, "#f2e6c4"); px(1, 19, 10, 2, "#6e451f");
        px(5, 5, 2, 9, "#2a1d14"); px(4, 7, 4, 1, "#2a1d14"); px(4, 11, 4, 1, "#2a1d14"); px(7, 15, 2, 2, "#c8303a");
        break;
      case "moonsign":   // эмблема полумесяца (луна)
        c.Width = 14; c.Height = 16;
        px(1, 1, 12, 13, "#2a3244"); px(1, 1, 12, 1, "#5a6680");
        g.FillStyle = "#e8f8ff"; g.BeginPath(); g.Arc(7, 8, 5, 0, U.TAU); g.Fill(); g.FillStyle = "#2a3244"; g.BeginPath(); g.Arc(9, 7, 4, 0, U.TAU); g.Fill();
        break;
      case "lifebuoy":   // спасательный круг (гроза)
        c.Width = 14; c.Height = 14;
        g.FillStyle = "#e8e0d0"; g.BeginPath(); g.Arc(7, 7, 6, 0, U.TAU); g.Fill(); g.FillStyle = "#c8303a";
        g.BeginPath(); g.MoveTo(7, 7); g.Arc(7, 7, 6, -0.4, 0.4); g.Fill(); g.BeginPath(); g.MoveTo(7, 7); g.Arc(7, 7, 6, Math.PI - 0.4, Math.PI + 0.4); g.Fill();
        g.FillStyle = "#2a2e38"; g.BeginPath(); g.Arc(7, 7, 2.6, 0, U.TAU); g.Fill();
        break;
      case "warbanner":   // боевое знамя (пепел)
        c.Width = 12; c.Height = 26;
        px(0, 0, 12, 2, "#3a2418"); px(1, 2, 10, 18, "#7a1a1a"); px(1, 20, 4, 3, "#7a1a1a"); px(7, 20, 4, 3, "#7a1a1a");
        px(4, 6, 4, 6, "#ff8a3b"); px(5, 5, 2, 1, "#ffd23f"); px(3, 9, 6, 1, "#ffd23f"); px(1, 2, 10, 1, "#a82a2a");
        break;
      case "wallrune":   // светящаяся руна (астрал)
        c.Width = 14; c.Height = 14;
        g.StrokeStyle = "#d9b8ff"; g.LineWidth = 1; g.BeginPath(); g.Arc(7, 7, 6, 0, U.TAU); g.Stroke();
        px(6, 2, 2, 10, "#fff3b0"); px(3, 6, 8, 2, "#fff3b0"); px(4, 3, 1, 1, "#d9b8ff"); px(9, 10, 1, 1, "#d9b8ff");
        break;
      // ---- детали биомов (детализация уровней) ----
      case "stonelantern":   // каменный фонарь торо
        c.Width = 14; c.Height = 26;
        px(1, 23, 12, 3, "rgba(0,0,0,0.3)");
        px(4, 14, 6, 9, "#8a8696"); px(4, 14, 2, 9, "#a8a4b4"); px(2, 21, 10, 3, "#6e6a7a");
        px(1, 6, 12, 2, "#6e6a7a"); px(3, 8, 8, 6, "#4a4656"); px(4, 9, 6, 4, "#ffcf6a"); px(5, 10, 4, 2, "#fff3c4");
        px(0, 3, 14, 3, "#8a8696"); px(0, 3, 14, 1, "#b4b0c0"); px(5, 0, 4, 3, "#8a8696");
        break;
      case "rock":
        c.Width = 16; c.Height = 14;
        px(1, 11, 14, 3, "rgba(0,0,0,0.3)");
        px(2, 5, 12, 7, th.Face[1]); px(4, 3, 8, 3, th.Face[0]); px(3, 4, 4, 2, th.Rim); px(5, 3, 3, 1, th.Rim);
        px(10, 6, 3, 5, th.Face[2]); px(2, 10, 12, 2, th.Face[2]); px(7, 7, 2, 1, th.Face[2]);
        break;
      case "bamboo":
        c.Width = 12; c.Height = 44;
        px(1, 41, 10, 3, "rgba(0,0,0,0.25)");
        foreach (var (x, h) in new[] { (2, 40), (6, 34), (9, 38) }) {
          px(x, 42 - h, 2, h, "#5f9a3a"); px(x, 42 - h, 1, h, "#8ac45a");
          for (int y = 42 - h + 6; y < 41; y += 7) px(x, y, 2, 1, "#3e6a26");
          px(x + 1, 42 - h + 3, 3, 1, "#7ab84a"); px(x - 2, 42 - h + 10, 3, 1, "#7ab84a");
        }
        break;
      case "bush":
        c.Width = 16; c.Height = 13;
        px(1, 10, 14, 3, "rgba(0,0,0,0.25)");
        px(2, 4, 12, 8, th.Grass); px(4, 2, 8, 3, th.Grass); px(3, 3, 4, 3, "#ffffff22");
        px(2, 10, 12, 2, "rgba(0,0,0,0.2)"); px(5, 5, 1, 1, th.Detail); px(10, 4, 1, 1, th.Detail); px(8, 8, 1, 1, th.Detail);
        break;
      case "reeds":
        c.Width = 12; c.Height = 20;
        px(1, 17, 10, 3, "rgba(0,0,0,0.25)");
        foreach (var (x, h) in new[] { (2, 14), (5, 18), (8, 12), (10, 15) }) { px(x, 19 - h, 1, h, "#6a8a4a"); px(x, 19 - h, 1, 3, "#8a6a3a"); }
        break;
      case "grave":
        c.Width = 12; c.Height = 18;
        px(1, 15, 10, 3, "rgba(0,0,0,0.3)");
        px(2, 4, 8, 12, "#7a7e8e"); px(3, 2, 6, 2, "#7a7e8e"); px(2, 4, 2, 12, "#9a9eb0"); px(8, 4, 2, 12, "#5a5e6e");
        px(5, 6, 2, 6, "#4a4e5c"); px(4, 8, 4, 1, "#4a4e5c"); px(2, 14, 4, 2, "#4f7a5a"); px(8, 3, 2, 2, "#4f7a5a");
        break;
      case "brokenpillar":
        c.Width = 16; c.Height = 18;
        px(1, 15, 14, 3, "rgba(0,0,0,0.3)");
        px(3, 5, 10, 11, th.Face[0]); px(3, 5, 2, 11, th.Rim); px(11, 5, 2, 11, th.Face[2]);
        px(3, 4, 3, 1, th.Face[0]); px(6, 3, 4, 2, th.Face[0]); px(10, 5, 3, 1, th.Face[1]);
        px(1, 14, 14, 3, th.Face[1]); px(13, 13, 3, 2, th.Face[2]); px(0, 15, 2, 1, th.Face[0]);
        break;
      case "statue":
        c.Width = 16; c.Height = 36;
        px(1, 33, 14, 3, "rgba(0,0,0,0.3)");
        px(2, 26, 12, 8, th.Face[1]); px(2, 26, 12, 2, th.Rim);
        px(5, 8, 6, 18, th.Face[0]); px(5, 8, 2, 18, th.Rim); px(3, 12, 2, 10, th.Face[0]); px(11, 12, 2, 10, th.Face[2]);
        px(6, 3, 4, 5, th.Face[0]); px(6, 3, 2, 2, th.Rim); px(12, 4, 1, 20, "#c9c4d6"); px(11, 3, 3, 2, "#c9c4d6");
        break;
      case "anchor":
        c.Width = 16; c.Height = 24;
        px(1, 21, 14, 3, "rgba(0,0,0,0.3)");
        px(7, 3, 2, 17, "#5a6070"); px(7, 3, 1, 17, "#8a90a0"); px(4, 5, 8, 2, "#5a6070"); px(6, 0, 4, 3, "#5a6070");
        px(2, 16, 2, 4, "#5a6070"); px(12, 16, 2, 4, "#5a6070"); px(3, 19, 10, 2, "#5a6070"); px(1, 14, 3, 2, "#8a90a0"); px(12, 14, 3, 2, "#8a90a0");
        px(9, 8, 4, 1, "#c8a060"); px(12, 8, 1, 6, "#c8a060");
        break;
      case "ropecoil":
        c.Width = 14; c.Height = 9;
        px(1, 6, 12, 3, "rgba(0,0,0,0.25)");
        px(2, 2, 10, 5, "#b08a50"); px(4, 3, 6, 3, "#8a6a3a"); px(5, 4, 4, 1, "#c8a060"); px(2, 2, 10, 1, "#c8a060");
        break;
      case "weaponrack":
        c.Width = 18; c.Height = 24;
        px(1, 21, 16, 3, "rgba(0,0,0,0.3)");
        px(1, 8, 16, 2, "#6e451f"); px(1, 18, 16, 2, "#6e451f"); px(2, 8, 2, 13, "#5e3a1a"); px(14, 8, 2, 13, "#5e3a1a");
        foreach (var x in new[] { 5, 9, 12 }) { px(x, 1, 1, 18, "#c4c9d6"); px(x - 1, 14, 3, 1, "#c9a441"); px(x, 15, 1, 3, "#6e451f"); }
        break;
      case "skullpile":
        c.Width = 16; c.Height = 12;
        px(1, 9, 14, 3, "rgba(0,0,0,0.3)");
        px(2, 7, 12, 3, "#cfc6b0"); px(3, 4, 4, 4, "#e8e0cc"); px(9, 4, 4, 4, "#e8e0cc"); px(6, 2, 4, 4, "#f2ecdc");
        px(4, 5, 1, 1, "#2a1d14"); px(6, 5, 1, 1, "#2a1d14"); px(10, 5, 1, 1, "#2a1d14"); px(12, 5, 1, 1, "#2a1d14"); px(7, 3, 1, 1, "#2a1d14"); px(9, 3, 1, 1, "#2a1d14");
        break;
      case "candles":
        c.Width = 12; c.Height = 12;
        px(1, 10, 10, 2, "rgba(0,0,0,0.25)");
        foreach (var (x, h) in new[] { (2, 5), (5, 8), (8, 6) }) { px(x, 11 - h, 2, h, "#f2e6c4"); px(x, 11 - h, 1, h, "#fff8e0"); px(x, 9 - h, 2, 2, "#ffb13b"); px(x, 8 - h, 1, 1, "#fff3c4"); }
        break;
      case "shardlet":
        c.Width = 10; c.Height = 16;
        px(1, 13, 8, 3, "rgba(0,0,0,0.25)");
        px(3, 4, 4, 10, th.Accent); px(4, 1, 2, 3, th.Accent); px(3, 4, 1, 10, "#ffffff99"); px(6, 6, 1, 7, "rgba(0,0,0,0.25)");
        px(1, 9, 2, 5, th.Accent); px(7, 10, 2, 4, th.Accent);
        break;
      case "mushtall":
        c.Width = 12; c.Height = 16;
        px(1, 13, 10, 3, "rgba(0,0,0,0.25)");
        px(5, 7, 2, 7, "#d9f0ff"); px(1, 3, 10, 4, "#5fd3ff"); px(3, 2, 6, 1, "#5fd3ff"); px(2, 3, 3, 1, "#bff3ff"); px(4, 4, 1, 1, "#ffffff"); px(8, 5, 1, 1, "#ffffff");
        break;
      case "vines":   // лианы на стене
        c.Width = 16; c.Height = 26;
        foreach (var (x, h) in new[] { (2, 18), (6, 24), (10, 14), (13, 20) }) { px(x, 0, 1, h, "#4a7a3a"); for (int y = 3; y < h; y += 4) px(x + (y % 8 != 0 ? 1 : -1), y, 2, 1, "#6aa04a"); }
        px(5, 10, 2, 2, th.Detail); px(12, 6, 2, 2, th.Detail);
        break;
      case "chainwall":   // цепи на стене
        c.Width = 12; c.Height = 26;
        foreach (var x in new[] { 3, 8 }) for (int y = 0; y < 22; y += 4) { px(x, y, 2, 3, "#5a5e6a"); px(x, y, 1, 1, "#8a8e9a"); }
        px(2, 22, 9, 3, "#3a3e4a"); px(3, 23, 7, 1, "#6a6e7a");
        break;
      default: return null;
    }
    return cache[key] = c;
  }
}

}
