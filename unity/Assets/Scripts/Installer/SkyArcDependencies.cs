// Игра читает данные через Newtonsoft JSON — это пакет Unity «com.unity.nuget.newtonsoft-json». Пока его нет в проекте,
// основной код игры не компилируется вовсе (условие в SkyArc.asmdef), а этот маленький редакторский скрипт
// добавляет пакет сам. После добавления Unity пересоберёт проект, и игра появится.
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;

namespace SkyArc.Installer {

[InitializeOnLoad]
public static class SkyArcDependencies {
  const string Json = "com.unity.nuget.newtonsoft-json";
  static ListRequest list;
  static AddRequest add;

  static SkyArcDependencies() {
    if (Application.isBatchMode && SessionState.GetBool("SkyArcDepsChecked", false)) return;
    list = Client.List(true, true);
    EditorApplication.update += Tick;
  }

  // Для пакетного режима (сборка без окна): добавить пакет и дождаться результата.
  //   Unity.exe -batchmode -projectPath <проект> -executeMethod SkyArc.Installer.SkyArcDependencies.InstallBlocking -quit
  public static void InstallBlocking() {
    var l = Client.List(true, true);
    while (!l.IsCompleted) System.Threading.Thread.Sleep(100);
    if (l.Status == StatusCode.Success) foreach (var p in l.Result) if (p.name == Json) { Debug.Log("Sky Arc 2D: пакет " + Json + " уже есть"); return; }
    var a = Client.Add(Json);
    while (!a.IsCompleted) System.Threading.Thread.Sleep(100);
    if (a.Status == StatusCode.Success) Debug.Log("Sky Arc 2D: пакет " + Json + " добавлен");
    else { Debug.LogError("Sky Arc 2D: не удалось добавить " + Json + ": " + (a.Error != null ? a.Error.message : "")); EditorApplication.Exit(1); }
  }

  static void Tick() {
    if (list != null) {
      if (!list.IsCompleted) return;
      bool has = false;
      if (list.Status == StatusCode.Success) foreach (var p in list.Result) if (p.name == Json) { has = true; break; }
      bool failed = list.Status != StatusCode.Success;
      list = null;
      SessionState.SetBool("SkyArcDepsChecked", true);
      if (has || failed) { EditorApplication.update -= Tick; return; }
      Debug.Log("Sky Arc 2D: добавляю пакет " + Json + " (нужен для загрузки данных игры)…");
      add = Client.Add(Json);
      return;
    }
    if (add != null) {
      if (!add.IsCompleted) return;
      if (add.Status == StatusCode.Success) Debug.Log("Sky Arc 2D: пакет " + Json + " добавлен, проект пересобирается.");
      else Debug.LogError("Sky Arc 2D: не удалось добавить пакет " + Json + ". Добавьте его вручную: Window → Package Manager → + → Add package by name. " + (add.Error != null ? add.Error.message : ""));
      add = null;
    }
    EditorApplication.update -= Tick;
  }
}

}
