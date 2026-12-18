// Библиотеки Android для Google Play Billing и входа через Google — тех же версий, что в веб-версии (плагины Capacitor).
// Дописываются в build.gradle сборки; сторонних пакетов Unity для этого не нужно.
#if UNITY_ANDROID
using System.IO;
using UnityEditor.Android;

namespace SkyArc.EditorTools {

public sealed class SkyArcGradle : IPostGenerateGradleAndroidProject {
  public int callbackOrder { get { return 10; } }
  static readonly string[] Libs = {
    "com.android.billingclient:billing:9.1.0",
    "androidx.credentials:credentials:1.5.0",
    "androidx.credentials:credentials-play-services-auth:1.5.0",
    "com.google.android.libraries.identity.googleid:googleid:1.1.1",
  };
  public void OnPostGenerateGradleAndroidProject(string path) {      // path — модуль unityLibrary
    string f = Path.Combine(path, "build.gradle"), s = File.ReadAllText(f);
    if (s.Contains("billingclient")) return;
    string deps = "\ndependencies {\n";
    foreach (var l in Libs) deps += "    implementation '" + l + "'\n";
    File.WriteAllText(f, s + deps + "}\n");
  }
}

}
#endif
