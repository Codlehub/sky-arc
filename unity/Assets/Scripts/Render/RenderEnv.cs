// Окружение рендера: часы, размер окна и мышь. В браузере это performance.now() / Date.now(),
// window.innerWidth / innerHeight / devicePixelRatio и SA.Input.mousePos(); здесь значения задаёт платформа (Unity) или тест.
using System;
using SkyArc.Core;

namespace SkyArc.Render {

// Положение мыши в координатах окна (то, что возвращает SA.Input.mousePos()).
public sealed partial class MousePoint { public double X, Y; }

public static partial class RenderEnv {
  // performance.now() и Date.now(): миллисекунды. В тестах подменяется фиксированными часами.
  public static Func<double> NowMs = () => U.NowMs();
  // window.innerWidth / innerHeight и devicePixelRatio
  public static double Vw = 1280, Vh = 720, Dpr = 1;
  // SA.Input.mousePos(): null, пока мышью не двигали (сенсорный экран)
  public static MousePoint MousePos;
}

}
