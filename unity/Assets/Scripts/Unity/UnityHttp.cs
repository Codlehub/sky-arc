// HTTP для ядра (SkyArc.Core.IHttp) на UnityWebRequest: POST JSON, ответ — на главном потоке через корутину компонента.
using System;
using System.Collections;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using SkyArc.Core;

namespace SkyArc.UnityRt {

public sealed class UnityHttp : IHttp {
  readonly MonoBehaviour host;
  public UnityHttp(MonoBehaviour host) { this.host = host; }

  public void PostJson(string url, string json, Action<int, string> done) {
    host.StartCoroutine(Run(url, json, done));
  }
  static IEnumerator Run(string url, string json, Action<int, string> done) {
    using (var rq = new UnityWebRequest(url, "POST")) {
      rq.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
      rq.downloadHandler = new DownloadHandlerBuffer();
      rq.SetRequestHeader("Content-Type", "application/json");
      rq.timeout = 12;
      yield return rq.SendWebRequest();
      // нет связи (сеть, DNS, тайм-аут) — код 0, как обрыв fetch в веб-версии
      int code = rq.result == UnityWebRequest.Result.ConnectionError ? 0 : (int)rq.responseCode;
      string text = rq.downloadHandler != null ? rq.downloadHandler.text : null;
      try { done(code, text); } catch (Exception e) { Debug.LogException(e); }
    }
  }
}

}
