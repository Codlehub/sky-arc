// Общие типы эффектов рендера: хозяин эффектов (рендерер, поля r.* в JS) и стихийный вид частиц.
// Частица списка r.fx — FxPart (Render/RendererFx.cs, объявлена рендером 3; одна на все виды частиц).
using System.Collections.Generic;
using SkyArc.Core;

namespace SkyArc.Render {

// Поля рендерера, которые читают SA.Anim.draw(r, …) и SA.WeaponFX.*(r, …).
public interface IFxHost {
  double Time { get; }            // r.time
  double EntScale { get; }        // r.entScale; 0 — не задан (тогда r.cam.zoom * r.dpr)
  double CamZoom { get; }         // r.cam.zoom
  double Dpr { get; }             // r.dpr
  double CamShake { get; set; }   // r.cam.shake
  double FrameDt { get; }         // r.frameDt; 0 — не задан (тогда 1/60)
  List<FxPart> Fx { get; }        // r.fx — частицы и вспышки (FxPart — Render/RendererFx.cs, рендер 3)
}

// Вид частиц стихии (EL в weaponfx.js).
public sealed partial class ElFx {
  public string[] Cols;
  public string Shape;
  public double Grav, Speed, Spin;
  public double[] Size, Life;
  public bool Add;                     // E.add — в данных нет ни у одной стихии (всегда 'source-over')
}

// Опции emitEl (o): 0 — не задано (в JS «o.x || d»).
public sealed partial class EmitOpts { public double Speed, Life, Size, Jit, Vx, Vy; }

}
