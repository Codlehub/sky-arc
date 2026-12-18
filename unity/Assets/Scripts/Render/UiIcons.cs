// Иконки предметов: настоящие из атласов, где есть, иначе процедурные (по классу оружия / цвету материала).
// Порт src/ui/icons.js. В JS есть ещё html(id, cls) — строка <img …> для DOM (путь картинки или dataURL процедурной иконки);
// в Unity нет DOM, поэтому вместо неё — Image(id) (та же иконка как IImage) и GlowColor(id) (цвет свечения оружия).
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

public static partial class UiIcons {
  static readonly Dictionary<string, Canvas> cache = new Dictionary<string, Canvas>();
  static GameData D;
  public static void Init(GameData data) { D = data; }
  // Сброс кэша процедурных иконок (тесты; смена набора данных).
  public static void ResetCaches() { cache.Clear(); }

  static Canvas NewCanvas(int size = 48) {
    Canvas c = GfxHost.CreateCanvas(); c.Height = size; c.Width = size;   // в JS «c.width = c.height = size»: сначала высота, потом ширина
    return c;
  }

  static readonly int[] DaggerOffs = { -5, 5 };
  static void DrawWeapon(Ctx g, string cls, string color) {
    g.LineCap = "round"; g.LineJoin = "round";
    const string steel = "#dfe6ee", wood = "#8a5a2b";
    switch (cls) {
      case "bow":
        g.StrokeStyle = wood; g.LineWidth = 4; g.BeginPath(); g.Arc(30, 24, 18, System.Math.PI * 0.62, System.Math.PI * 1.38); g.Stroke();
        g.StrokeStyle = "#eee"; g.LineWidth = 1; g.BeginPath(); g.MoveTo(16, 10); g.LineTo(16, 38); g.Stroke();
        g.StrokeStyle = color; g.LineWidth = 2; g.BeginPath(); g.MoveTo(14, 24); g.LineTo(40, 24); g.Stroke();
        g.FillStyle = color; g.BeginPath(); g.MoveTo(44, 24); g.LineTo(38, 20); g.LineTo(38, 28); g.Fill();
        break;
      case "spear":
        g.StrokeStyle = wood; g.LineWidth = 3; g.BeginPath(); g.MoveTo(8, 42); g.LineTo(36, 14); g.Stroke();
        g.FillStyle = color; g.BeginPath(); g.MoveTo(44, 5); g.LineTo(33, 12); g.LineTo(38, 17); g.ClosePath(); g.Fill();
        break;
      case "hammer": case "mace":
        g.StrokeStyle = wood; g.LineWidth = 4; g.BeginPath(); g.MoveTo(10, 40); g.LineTo(30, 18); g.Stroke();
        g.FillStyle = steel; g.Save(); g.Translate(32, 15); g.Rotate(-0.8);
        if (cls == "hammer") g.FillRect(-11, -6, 22, 12); else { g.BeginPath(); g.Arc(0, 0, 8, 0, System.Math.PI * 2); g.Fill(); }
        g.FillStyle = color; g.FillRect(-3, -3, 6, 6); g.Restore();
        break;
      case "dagger":
        foreach (int off in DaggerOffs) {
          g.Save(); g.Translate(24 + off, 24); g.Rotate(-0.8 + off * 0.04);
          g.FillStyle = steel; g.BeginPath(); g.MoveTo(0, -18); g.LineTo(4, -2); g.LineTo(-4, -2); g.ClosePath(); g.Fill();
          g.FillStyle = color; g.FillRect(-6, -2, 12, 3); g.FillStyle = wood; g.FillRect(-2, 1, 4, 9); g.Restore();
        }
        break;
      case "staff": case "wand":
        g.StrokeStyle = wood; g.LineWidth = cls == "staff" ? 4 : 3; g.BeginPath(); g.MoveTo(10, 42); g.LineTo(34, 14); g.Stroke();
        g.FillStyle = color; g.ShadowColor = color; g.ShadowBlur = 8; g.BeginPath(); g.Arc(36, 12, cls == "staff" ? 7 : 5, 0, System.Math.PI * 2); g.Fill();
        break;
      default:
        g.Save(); g.Translate(24, 24); g.Rotate(-0.8);
        g.FillStyle = steel; g.FillRect(-3, -20, 6, 26); g.FillStyle = color; g.FillRect(-9, 5, 18, 4); g.FillStyle = wood; g.FillRect(-2, 9, 4, 10);
        g.Restore();
        break;
    }
  }

  static void DrawGem(Ctx g, string color, int shape) {
    g.FillStyle = color; g.StrokeStyle = "rgba(0,0,0,0.6)"; g.LineWidth = 2;
    g.ShadowColor = color; g.ShadowBlur = 8;
    g.BeginPath();
    if (shape == 1) { g.Arc(24, 26, 12, 0, System.Math.PI * 2); }
    else if (shape == 2) { g.MoveTo(24, 8); g.LineTo(38, 24); g.LineTo(24, 40); g.LineTo(10, 24); g.ClosePath(); }
    else { g.MoveTo(16, 12); g.LineTo(34, 12); g.LineTo(40, 22); g.LineTo(24, 40); g.LineTo(8, 22); g.ClosePath(); }
    g.Fill(); g.ShadowBlur = 0; g.Stroke();
    g.FillStyle = "rgba(255,255,255,0.55)"; g.BeginPath(); g.Ellipse(19, 18, 4, 2.5, -0.5, 0, System.Math.PI * 2); g.Fill();
  }

  // Процедурная иконка (холст 48×48).
  static Canvas Procedural(string id) {
    Canvas c = NewCanvas(48); Ctx g = c.GetContext();
    WeaponDef w = D.Weapons[id]; ArmorDef a = D.Armor[id]; MaterialDef m = D.Materials[id]; SkillDef s = D.Skills[id]; SeedDef sd = D.Seeds != null ? D.Seeds[id] : null;
    if (sd != null) {   // семя: мешочек с ростком, цвет растения
      g.FillStyle = "#8a5a32"; g.BeginPath(); g.Ellipse(24, 32, 13, 11, 0, 0, System.Math.PI * 2); g.Fill();
      g.FillStyle = "#a8784a"; g.BeginPath(); g.Ellipse(21, 29, 6, 4, -0.5, 0, System.Math.PI * 2); g.Fill();
      g.FillStyle = "#5e3a1a"; g.FillRect(16, 21, 16, 4);
      g.StrokeStyle = "#3c8a2a"; g.LineWidth = 3; g.BeginPath(); g.MoveTo(24, 21); g.QuadraticCurveTo(22, 12, 26, 6); g.Stroke();
      g.FillStyle = !string.IsNullOrEmpty(sd.Color) ? sd.Color : "#7ac84a"; g.BeginPath(); g.Ellipse(30, 9, 6, 3.5, -0.5, 0, System.Math.PI * 2); g.Ellipse(19, 13, 5, 3, 0.5, 0, System.Math.PI * 2); g.Fill();
    } else if (w != null) DrawWeapon(g, w.Cls, D.Elements[w.El].Color);
    else if (a != null) { g.FillStyle = "#8fa3b8"; g.BeginPath(); g.MoveTo(24, 6); g.LineTo(40, 12); g.LineTo(36, 34); g.LineTo(24, 42); g.LineTo(12, 34); g.LineTo(8, 12); g.ClosePath(); g.Fill(); }
    else if (m != null) DrawGem(g, m.Color, id.Length % 3);
    else if (s != null) {
      g.FillStyle = s.Type == "ult" ? "#ffd23f" : "#9fe3ff";
      g.BeginPath(); g.Arc(24, 24, 20, 0, System.Math.PI * 2); g.Fill();
      if (!string.IsNullOrEmpty(s.Color) || !string.IsNullOrEmpty(s.El)) { g.StrokeStyle = !string.IsNullOrEmpty(s.Color) ? s.Color : D.Elements[s.El].Color; g.LineWidth = 3; g.BeginPath(); g.Arc(24, 24, 18, 0, System.Math.PI * 2); g.Stroke(); }   // кольцо стихии
      g.FillStyle = "#1a1f2e"; g.Font = "bold 22px sans-serif"; g.TextAlign = "center"; g.TextBaseline = "middle";
      g.FillText(SkillGlyph(s.Kind), 24, 26);
    } else { g.FillStyle = "#888"; g.FillRect(12, 12, 24, 24); }
    return c;
  }
  static readonly Dictionary<string, string> Glyphs = new Dictionary<string, string> {
    { "dashStrike", "➶" }, { "decoy", "✧" }, { "arc", "⟆" }, { "dashThrough", "»" }, { "nova", "✺" }, { "pierceShot", "➹" }, { "dashCloud", "❀" }, { "crescent", "☾" }, { "dashChain", "ϟ" }, { "sealNova", "✪" }, { "nineFire", "❉" },
    { "barrage", "⁂" }, { "blink", "↯" }, { "healNova", "✚" }, { "vortex", "◎" }, { "strikes", "ϟ" }, { "cone", "◭" }, { "guard", "⛨" }, { "whirl", "✲" }, { "turret", "♜" }, { "bolt", "●" }, { "wave", "≈" }, { "rush", "»" }, { "leap", "⤒" }, { "beam", "│" },
  };
  static string SkillGlyph(string kind) { string v; return kind != null && Glyphs.TryGetValue(kind, out v) ? v : "★"; }

  // Ключ настоящей иконки (D.icons) предмета: своя иконка, иконка вида оружия или класса; null — только процедурная.
  public static string RealIconKey(string id) {
    if (!string.IsNullOrEmpty(D.Icons["art_" + id])) return "art_" + id;   // нарисованная иконка предмета, семени или навыка (tools/cut_icons24.py)
    ItemDef def = (ItemDef)D.Weapons[id] ?? (ItemDef)D.Armor[id] ?? (ItemDef)D.Consumables[id] ?? (ItemDef)D.Materials[id] ?? (ItemDef)(D.Pickups != null ? D.Pickups[id] : null) ?? (D.Seeds != null ? D.Seeds[id] : null);
    if (def == null) return null;
    if (!string.IsNullOrEmpty(def.Icon)) return def.Icon;
    // своя иконка вида оружия (tools/draw_weapons.py), иначе — иконка класса
    if (D.Weapons[id] != null) return !string.IsNullOrEmpty(D.Icons["wpn_" + id]) ? "wpn_" + id : D.Classes[((WeaponDef)def).Cls].Icon;
    return null;
  }

  // Для canvas: картинка или процедурная иконка
  public static IImage IconFor(string id) {
    string key = RealIconKey(id);
    if (!string.IsNullOrEmpty(key)) { IImage img = Assets.Icon(key); if (img != null) return img; }
    Canvas c;
    if (!cache.TryGetValue(id, out c)) cache[id] = c = Procedural(id);
    return c;
  }

  // Замена html(id, cls) из JS: иконка предмета как картинка для окна интерфейса. Выбор — как в html:
  // есть путь в D.icons — картинка по нему (null, если файла нет: в браузере это «битая» <img>), иначе процедурная иконка
  // из того же кэша, что у IconFor (в JS — её dataURL).
  public static IImage Image(string id) {
    string key = RealIconKey(id);
    if (!string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(D.Icons[key])) return Assets.Icon(key);
    Canvas c;
    if (!cache.TryGetValue(id, out c)) cache[id] = c = Procedural(id);
    return c;
  }
  // Цвет свечения иконки оружия в окнах (в JS — style="filter: drop-shadow(0 0 4px цвет стихии)" у <img> с настоящей
  // картинкой); у остальных предметов и у процедурных иконок — null.
  public static string GlowColor(string id) {
    WeaponDef w = D.Weapons[id];
    if (w == null) return null;
    string key = RealIconKey(id);
    return !string.IsNullOrEmpty(key) && !string.IsNullOrEmpty(D.Icons[key]) ? D.Elements[w.El].Color : null;
  }
}

}
