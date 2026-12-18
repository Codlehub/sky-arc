// Сборка пакета и сцены, настройка проекта.
//   Sky Arc → Создать сцену игры          — Assets/SkyArc/SkyArc.unity с объектом игры, сцена добавляется в список сборки
//   Sky Arc → Настроить проект для телефона — альбомная ориентация, 60 кадров, имя приложения
//   Sky Arc → Экспорт пакета               — SkyArc2D.unitypackage (вся папка Assets/SkyArc)
// Из командной строки: -executeMethod SkyArc.EditorTools.SkyArcBuild.ExportBatch -skyarcOut <файл.unitypackage>
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SkyArc.EditorTools {

public static class SkyArcBuild {
  public const string ScenePath = "Assets/SkyArc/SkyArc.unity";

  static string Arg(string name) {
    var a = Environment.GetCommandLineArgs();
    for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
    return null;
  }

  [MenuItem("Sky Arc/Создать сцену игры")]
  public static void CreateScene() {
    var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
    var go = new GameObject("SkyArc");
    var type = Type.GetType("SkyArc.UnityRt.SkyArcGame, SkyArc");
    if (type != null) go.AddComponent(type);
    else Debug.LogWarning("Sky Arc: компонент SkyArcGame не найден — сцена создана без него");
    var cam = new GameObject("Camera").AddComponent<Camera>();
    cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.black; cam.cullingMask = 0; cam.orthographic = true;
    cam.transform.SetParent(go.transform, false);
    Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
    EditorSceneManager.SaveScene(scene, ScenePath);
    AddToBuild();
    Debug.Log("Sky Arc: сцена " + ScenePath + " создана");
  }

  // Открыть сцену игры (запуск редактора с -executeMethod SkyArc.EditorTools.SkyArcBuild.OpenGameScene).
  [MenuItem("Sky Arc/Открыть сцену игры")]
  public static void OpenGameScene() {
    if (!File.Exists(ScenePath)) CreateScene();
    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
    var sc = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
    if (sc != null) { Selection.activeObject = sc; EditorGUIUtility.PingObject(sc); }
    Debug.Log("Sky Arc: открыта сцена " + ScenePath + " — нажмите Play");
  }

  static void AddToBuild() {
    var list = EditorBuildSettings.scenes.ToList();
    list.RemoveAll((s) => s.path == ScenePath);
    list.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
    EditorBuildSettings.scenes = list.ToArray();
  }

  [MenuItem("Sky Arc/Настроить проект для телефона")]
  public static void SetupProject() {
    PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
    PlayerSettings.allowedAutorotateToLandscapeLeft = true;
    PlayerSettings.allowedAutorotateToLandscapeRight = true;
    PlayerSettings.allowedAutorotateToPortrait = false;
    PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
    PlayerSettings.productName = "Sky Arc";
    PlayerSettings.runInBackground = false;
    PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;   // кооператив по Wi-Fi: сервер на своём компьютере — без https; адрес net.api — только https
    if (File.Exists(ScenePath)) AddToBuild();
    AssetDatabase.SaveAssets();
    Debug.Log("Sky Arc: проект настроен (альбомная ориентация, сцена игры первой в сборке)");
  }

  [MenuItem("Sky Arc/Экспорт пакета")]
  public static void ExportMenu() {
    string path = EditorUtility.SaveFilePanel("Экспорт Sky Arc 2D", "", "SkyArc2D.unitypackage", "unitypackage");
    if (!string.IsNullOrEmpty(path)) Export(path);
  }

  public static void Export(string path) {
    AssetDatabase.SaveAssets();
    AssetDatabase.ExportPackage("Assets/SkyArc", path, ExportPackageOptions.Recurse);
    Debug.Log("Sky Arc: пакет сохранён — " + path + " (" + (new FileInfo(path).Length / 1048576.0).ToString("0.0") + " МБ)");
  }

  // Сборка игры для Windows (проверка в настоящем плеере): -executeMethod SkyArc.EditorTools.SkyArcBuild.BuildWindows -skyarcOut <папка>\SkyArc.exe
  public static void BuildWindows() {
    try {
      if (!File.Exists(ScenePath)) CreateScene();
      string outPath = Arg("-skyarcOut") ?? Path.GetFullPath("Build/SkyArc.exe");
      var opts = new BuildPlayerOptions { scenes = new[] { ScenePath }, locationPathName = outPath, target = BuildTarget.StandaloneWindows64, options = BuildOptions.None };
      PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
      PlayerSettings.defaultScreenWidth = 1280; PlayerSettings.defaultScreenHeight = 720;
      PlayerSettings.resizableWindow = true;
      var rep = BuildPipeline.BuildPlayer(opts);
      Debug.Log("Sky Arc: сборка Windows — " + rep.summary.result + ", " + (rep.summary.totalSize / 1048576.0).ToString("0") + " МБ, ошибок " + rep.summary.totalErrors);
      if (rep.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded && Application.isBatchMode) EditorApplication.Exit(1);
    } catch (Exception e) {
      Debug.LogError("Sky Arc: сборка не удалась: " + e);
      if (Application.isBatchMode) EditorApplication.Exit(1);
    }
  }

  // Сборка APK для Android: -executeMethod SkyArc.EditorTools.SkyArcBuild.BuildAndroid -skyarcOut <папка>\SkyArc.apk
  // Отдельный идентификатор com.skyarc.unity: ставится рядом с веб-версией (com.skyarc.game), не заменяя её.
  [MenuItem("Sky Arc/Собрать APK (Android)")]
  public static void BuildAndroid() {
    try {
      if (!File.Exists(ScenePath)) CreateScene();
      SetupProject();
      if (!EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android)) throw new Exception("не удалось переключиться на Android — установлен ли модуль Android Build Support?");
      PlayerSettings.companyName = "SkyArc";
      PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, Arg("-skyarcId") ?? "com.skyarc.unity");
      PlayerSettings.bundleVersion = "1.0.0";
      PlayerSettings.Android.bundleVersionCode = 1;
      PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel24;
      PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
      // -skyarcArch x86_64 — тестовая сборка для эмулятора на ПК (телефоны — ARM64)
      PlayerSettings.Android.targetArchitectures = Arg("-skyarcArch") == "x86_64" ? AndroidArchitecture.X86_64 : AndroidArchitecture.ARM64;
      PlayerSettings.SetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.Android, ManagedStrippingLevel.Low);
      PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
      PlayerSettings.Android.renderOutsideSafeArea = false;   // кнопки не уходят под вырез камеры
      // -skyarcAab — файл для Google Play (AAB), подпись — ключ загрузки из переменных SKYARC_KEYSTORE, SKYARC_KEYSTORE_PASS, SKYARC_KEY, SKYARC_KEY_PASS
      bool aab = Environment.GetCommandLineArgs().Contains("-skyarcAab");
      EditorUserBuildSettings.buildAppBundle = aab;
      string ks = Environment.GetEnvironmentVariable("SKYARC_KEYSTORE");
      PlayerSettings.Android.useCustomKeystore = !string.IsNullOrEmpty(ks);
      if (!string.IsNullOrEmpty(ks)) {
        PlayerSettings.Android.keystoreName = ks; PlayerSettings.Android.keystorePass = Environment.GetEnvironmentVariable("SKYARC_KEYSTORE_PASS");
        PlayerSettings.Android.keyaliasName = Environment.GetEnvironmentVariable("SKYARC_KEY"); PlayerSettings.Android.keyaliasPass = Environment.GetEnvironmentVariable("SKYARC_KEY_PASS");
      }
      PlayerSettings.Android.startInFullscreen = true;
      PlayerSettings.Android.blitType = AndroidBlitType.Never;          // без промежуточного буфера: кадр и так выводится одним проходом (SkyArcView)
      PlayerSettings.Android.disableDepthAndStencilBuffers = true;      // экрану глубина и трафарет не нужны — у холстов свои
      PlayerSettings.enableFrameTimingStats = true;   // время видеочипа и потоков для замера скорости (-skyarcBench); в обычной игре не читается
      PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
      // значок приложения — тот же, что у веб-версии
      var icon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/SkyArc/Resources/SkyArc/icons/app-512.png");
      if (icon != null) PlayerSettings.SetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
#if UNITY_ANDROID
      // адаптивный значок (Android 8+): фон и кот отдельными слоями; для старых — квадратный
      var bgT = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/SkyArc/Icons/adaptive_bg.png"); var fgT = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/SkyArc/Icons/adaptive_fg.png");
      var sq = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/SkyArc/Icons/icon-512.png");
      if (sq != null) PlayerSettings.SetIcons(UnityEditor.Build.NamedBuildTarget.Unknown, new[] { sq }, IconKind.Any);
      if (bgT != null && fgT != null) {
        var kind = UnityEditor.Android.AndroidPlatformIconKind.Adaptive;
        var icons = PlayerSettings.GetPlatformIcons(UnityEditor.Build.NamedBuildTarget.Android, kind);
        foreach (var ic in icons) ic.SetTextures(bgT, fgT);
        PlayerSettings.SetPlatformIcons(UnityEditor.Build.NamedBuildTarget.Android, kind, icons);
      }
#endif
      string outPath = Arg("-skyarcOut") ?? Path.GetFullPath("Build/SkyArc.apk");
      Directory.CreateDirectory(Path.GetDirectoryName(outPath));
      var opts = new BuildPlayerOptions { scenes = new[] { ScenePath }, locationPathName = outPath, target = BuildTarget.Android, options = BuildOptions.None };
      var rep = BuildPipeline.BuildPlayer(opts);
      Debug.Log("Sky Arc: сборка Android — " + rep.summary.result + ", " + (rep.summary.totalSize / 1048576.0).ToString("0") + " МБ, ошибок " + rep.summary.totalErrors);
      if (rep.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded && Application.isBatchMode) EditorApplication.Exit(1);
    } catch (Exception e) {
      Debug.LogError("Sky Arc: сборка Android не удалась: " + e);
      if (Application.isBatchMode) EditorApplication.Exit(1);
    }
  }

  // Пакетный режим: сцена (если её нет) и пакет.
  public static void ExportBatch() {
    try {
      if (!File.Exists(ScenePath)) CreateScene();
      Export(Arg("-skyarcOut") ?? Path.GetFullPath("SkyArc2D.unitypackage"));
    } catch (Exception e) {
      Debug.LogError("Sky Arc: экспорт не удался: " + e);
      EditorApplication.Exit(1);
    }
  }
}

}
