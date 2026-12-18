// Записи рендера, которые в JS — объекты-литералы: частица / эффект (r.fx — общий список renderer.js, weaponfx.js, anim.js), всплывающее число урона, частица атмосферы, подпись, камера, видимая область, цель задания.
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;

namespace SkyArc.Render {

// Камера: центр в мире, пикселей CSS на мировую единицу, сила тряски.
public sealed partial class RenderCam { public double X, Y, Zoom = 2, Shake; }

// Видимая область мира (с запасом) — inView.
public sealed partial class ViewRect { public double X0, Y0, X1, Y1; }

// Частица или эффект — запись r.fx, общая для renderer.js, weaponfx.js и anim.js. Одна запись на все виды (kind): 'p' (искра, пыль, огонь),
// 'ep' (стихийная частица weaponfx), 'frag' (кусок разбитого врага), 'slash', 'thrust', 'nova', 'portal', 'bolt', 'trail', 'charge', 'lob' (renderer.js),
// 'atk', 'flash', 'ring', 'streak', 'crack' (weaponfx.js). Отсутствующее поле JS = 0 / false / null; Grav — NaN, пока не задано
// (в JS «f.grav !== undefined ? f.grav : 30»).
public sealed partial class FxPart {
  public string Kind;
  public double T, Life, X, Y, Vx, Vy, Size, Rot, Vr, Seed, A, R, W, Len, Dur, Range, Dir, Charge;
  public double Drag;                  // 0 — нет (в JS «f.drag || 0.92»)
  public double Grav = double.NaN;     // NaN — нет
  public string Color, Style, El;
  public bool Glow, Line, Puff, Shard, Rock, Home, Big, Full, Flat;
  public double Tx, Ty;                // частица летит к точке (home)
  public double X1, Y1, X2, Y2;        // bolt, lob
  public Body Src;                     // atk: герой
  public HashSet<string> Done;         // atk: какие разовые части эффекта уже показаны
  public ElFx E;                       // ep: вид стихийной частицы (weaponfx EL)
  // frag: кусок картинки врага
  public IImage Img;
  public double Sx, Sy, Sw, Sh, H, Floor;
}

// Всплывающее число урона (ev.v — число или строка: V или VText).
public sealed partial class DmgNum {
  public double X, Y, V, T;
  public string VText, Color, Tag;
  public bool Crit, Small;
}

// Частица атмосферы этажа (экранные координаты).
public sealed partial class AtmoPart { public double X, Y, Ph, S; }

// Подпись над объектом: рисуется поверх всего в конце кадра.
public sealed partial class LabelItem { public string Text, Color; public double X, Y; }

// Цель задания хаба для значка у края экрана.
public sealed partial class QuestGoal { public double X, Y, D; public string Label; }

}
