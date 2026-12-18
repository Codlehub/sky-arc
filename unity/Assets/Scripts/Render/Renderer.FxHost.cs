// Renderer как хозяин эффектов для Anim и WeaponFX (рендер 2): в JS они читают поля рендерера r.time, r.entScale,
// r.cam.zoom, r.dpr, r.cam.shake, r.frameDt, r.fx. Здесь — явная реализация IFxHost поверх полей Renderer (рендер 3).
// Не объявляйте IFxHost у Renderer второй раз.
using System.Collections.Generic;

namespace SkyArc.Render {

public sealed partial class Renderer : IFxHost {
  double IFxHost.Time { get { return Time; } }
  double IFxHost.EntScale { get { return EntScale; } }
  double IFxHost.CamZoom { get { return Cam.Zoom; } }
  double IFxHost.Dpr { get { return Dpr; } }
  double IFxHost.CamShake { get { return Cam.Shake; } set { Cam.Shake = value; } }
  double IFxHost.FrameDt { get { return FrameDt; } }
  List<FxPart> IFxHost.Fx { get { return Fx; } }
}

}
