// Экран игры в Unity: один холст (SkyArc.Gfx.Canvas на RenderTexture) во весь экран. Игра рисует в него сама,
// а этот компонент только создаёт холст нужного размера и выводит его поверх всего через OnGUI — так кадр попадает
// на экран при любом конвейере рендера и без настройки камер.
using System;
using System.Linq;
using UnityEngine;
using SkyArc.Gfx;
using Canvas = SkyArc.Gfx.Canvas;

namespace SkyArc.UnityRt {

public class SkyArcView : MonoBehaviour {
  public Canvas Screen;          // холст экрана
  public float Vw, Vh, Dpr = 1;  // размер окна в точках интерфейса и число пикселей холста на точку (как devicePixelRatio)
  public static float ForceScale;   // масштаб интерфейса для снимков магазина; 0 — обычный
  public float PointScale = 1;   // пикселей экрана в одной точке интерфейса
  public int Pix = 0, PixDrop = 0;   // пикселей холста на пиксель мира при пределе; на сколько ступеней качество снижено
  // Предел размера холста в мегапикселях: на планшете с плотным экраном полный размер (4 Мп и больше) слишком тяжёл,
  // холст рисуется меньше и растягивается на экран. 0 — без предела (ПК). -skyarcBudget <Мп> — свой предел для замеров.
  public static float Budget;
  static float Arg(string name, float def) {
    var a = Environment.GetCommandLineArgs();
    for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) { float v; if (float.TryParse(a[i + 1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)) return v; }
    return def;
  }
  public event Action Resized;
  Material present;
  int lastW, lastH;
  float sweepT;

  protected virtual void Awake() {
    UnityHost.InstallGfx();
    Budget = Arg("-skyarcBudget", Application.isMobilePlatform ? 2.0f : 0f);
    UnitySurface.Msaa = (int)Arg("-skyarcMsaa", Application.isMobilePlatform ? 2 : UnitySurface.Msaa);
    // -skyarcOld — как до оптимизации (для сравнения замером): сглаживание везде, кадры запекаются
    bool old = Environment.GetCommandLineArgs().Contains("-skyarcOld");
    if (old) UnitySurface.OffMsaa = UnitySurface.Msaa;
    SkyArc.Render.Anim.Direct = !old;
    AutoQuality = Application.isMobilePlatform && !old;
    fixedQuality = old || Arg("-skyarcMsaa", 0) > 0 || Arg("-skyarcBudget", -1) >= 0;
    Application.targetFrameRate = 60;
    SkyArc.Ui.HubUi.WeakDevice = Application.isMobilePlatform && (SystemInfo.systemMemorySize <= 2048 || SystemInfo.processorCount <= 4);
    QualitySettings.vSyncCount = 0;
    UnityEngine.Screen.sleepTimeout = SleepTimeout.NeverSleep;
    useGUILayout = false;   // OnGUI только выводит холст: без прохода разметки IMGUI (лишняя работа и мусор каждый кадр)
    if (Application.isMobilePlatform) UnityEngine.Screen.fullScreen = true;   // без строки состояния
    // камера нужна только чтобы очищать экран: рисует игра сама
    if (Camera.main == null && FindAnyObjectByType<Camera>() == null) {
      var cam = new GameObject("SkyArcCamera").AddComponent<Camera>();
      cam.transform.SetParent(transform, false);
      cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.cullingMask = 0; cam.orthographic = true;
    }
    var sh = Shader.Find("SkyArc/Present");
    if (sh == null) sh = Resources.Load<Shader>("SkyArc/Shaders/Present");
    present = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
    Fit();
  }

  // Размер холста под окно. На телефоне точка интерфейса — это dpi / 160 пикселей (как в браузере), холст — не плотнее двух пикселей на точку.
  protected bool Fit() {
    int sw = Mathf.Max(1, UnityEngine.Screen.width), sh = Mathf.Max(1, UnityEngine.Screen.height);
    if (sw == lastW && sh == lastH && Screen != null) return false;
    lastW = sw; lastH = sh;
    float dpi = UnityEngine.Screen.dpi;
    // точка интерфейса на телефоне — как CSS-пиксель (dpi / 160), но так, чтобы по высоте помещалось не меньше 540 точек:
    // раскладка HUD и окон рассчитана на такую высоту (на узком экране веб-версия тоже ужимает интерфейс)
    PointScale = ForceScale > 0 ? ForceScale : Application.isMobilePlatform && dpi > 0 ? Mathf.Max(1f, Mathf.Min(dpi / 160f, sh / 540f)) : 1f;
    Vw = sw / PointScale; Vh = sh / PointScale;
    Dpr = Mathf.Min(PointScale, 2f);
    if (Budget > 0) {
      // как Renderer.Resize: целое число пикселей холста на пиксель мира. Предел и ступень качества (PixDrop) уменьшают
      // это число, а Dpr подбирается так, чтобы масштаб мира (pix / Dpr) не менялся — видно столько же карты.
      double fit = Math.Min(3, Math.Max(0.8, Math.Min(Vh / 520.0, Vw / 680.0)));
      int pix = Math.Max(1, (int)Math.Floor(fit * Dpr + 0.5)); double zoom = pix / (double)Dpr;
      while (pix > 1 && Vw * Vh * (pix / zoom) * (pix / zoom) > Budget * 1e6) pix--;
      Pix = Math.Max(1, pix - PixDrop);
      Dpr = (float)(Pix / zoom);
    }
    int cw = Mathf.Max(1, Mathf.RoundToInt(Vw * Dpr)), ch = Mathf.Max(1, Mathf.RoundToInt(Vh * Dpr));
    if (Screen == null) { Screen = GfxHost.CreateCanvas(cw, ch); var us = Screen.Surface as UnitySurface; if (us != null) us.Main = true; }
    else { Screen.Width = cw; Screen.Height = ch; }
    if (Resized != null) Resized();
    return true;
  }

  protected virtual void Update() {
    WatchSpeed();
    Fit();
    sweepT += Time.unscaledDeltaTime;
    if (sweepT > 5) { sweepT = 0; UnitySurface.Sweep(); }
  }

  // Медленное устройство: больше половины кадров за 3 секунды идут в полтора раза дольше нормы — качество на ступень ниже:
  // сначала без сглаживания (оно дороже всего), потом на пиксель мира на один пиксель холста меньше — до одного.
  // Масштаб мира не меняется. Первые секунды (загрузка) не считаются.
  public static bool AutoQuality;
  public int QualityStep { get; private set; }
  float qClock, qT; int qN, qSlow;
  void WatchSpeed() {
    float dt = Time.unscaledDeltaTime;
    qClock += dt;
    if (!AutoQuality || qClock < 6 || dt > 0.25f || Screen == null || (UnitySurface.Msaa <= 1 && Pix <= 1)) return;
    float norm = 1f / Mathf.Max(30, Application.targetFrameRate > 0 ? Application.targetFrameRate : 60);
    qN++; if (dt > norm * 1.5f) qSlow++;   // 1,5: на экране 90 Гц кадры при пределе 60 идут через 22 мс
    if ((qT += dt) < 3) return;
    bool slow = qSlow * 2 > qN;
    qT = 0; qN = qSlow = 0;
    if (!slow) return;
    QualityStep++;
    if (UnitySurface.Msaa > 1) { UnitySurface.Msaa = 1; var us = Screen.Surface as UnitySurface; if (us != null) us.Recreate(); }
    else PixDrop++;
    lastW = 0;   // Fit пересчитает холст
  }

  // Качество графики из настроек (Настройки → Основное): auto — подстраивается само, high — полное разрешение,
  // low — сразу без сглаживания и на пиксель мира на один пиксель холста меньше. Замер с ключами качества не трогается.
  static bool fixedQuality;
  string gfxNow;
  protected void ApplyGfx(string gfx) {
    if (fixedQuality || gfx == gfxNow) return;
    gfxNow = gfx;
    bool mob = Application.isMobilePlatform;
    // «Минимум» — для слабых телефонов: без сглаживания, холст не больше 1 Мп и на две ступени мельче
    int msaa = gfx == "low" || gfx == "min" ? 1 : mob ? 2 : 4;
    Budget = gfx == "high" || (!mob && gfx != "min") ? 0f : gfx == "min" ? 1.0f : 2.0f;
    PixDrop = gfx == "low" ? 1 : gfx == "min" ? 2 : 0;
    // слабое устройство (≤ 2 ГБ памяти или ≤ 4 ядер) на «Авто» сразу начинает на ступень мельче
    if (gfx == "auto" && SkyArc.Ui.HubUi.WeakDevice) PixDrop = 1;
    AutoQuality = mob && gfx == "auto"; QualityStep = 0; qT = 0; qN = qSlow = 0;
    if (msaa != UnitySurface.Msaa) { UnitySurface.Msaa = msaa; var us = Screen != null ? Screen.Surface as UnitySurface : null; if (us != null) us.Recreate(); }
    lastW = 0;   // Fit пересчитает холст
  }

  // после того как игра нарисовала кадр
  protected void EndFrame() { GfxBatch.EndFrame(); }

  void OnGUI() {
    if (Event.current.type != EventType.Repaint || Screen == null) return;
    var us = Screen.Surface as UnitySurface;
    if (us == null) return;
    var tex = us.Texture;
    tex.filterMode = FilterMode.Bilinear;
    Graphics.DrawTexture(new Rect(0, 0, UnityEngine.Screen.width, UnityEngine.Screen.height), tex, present);
  }

  protected virtual void OnDestroy() {
    UnitySurface.ReleaseAll();
  }
}

}
