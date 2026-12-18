// Android: Google Play Billing и вход через Google (Assets/SkyArc/Plugins/Android/*.java). Ответы приходят на главном потоке
// через UnitySendMessage. Не Android или нет библиотек — Billing и Google равны null, игра работает без них.
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;
using SkyArc.Core;

namespace SkyArc.UnityRt {

[UnityEngine.Scripting.Preserve]
public sealed class UnityAndroid : MonoBehaviour {
  const string NAME = "SkyArcAndroid";
  public static UnityAndroid Create() {
    var go = GameObject.Find(NAME);
    if (go == null) { go = new GameObject(NAME); DontDestroyOnLoad(go); }
    var a = go.GetComponent<UnityAndroid>();
    return a != null ? a : go.AddComponent<UnityAndroid>();
  }
  public IPlayBilling Billing { get; private set; }
  public IGoogleSignIn Google { get; private set; }
  public Action OnPurchasesChanged;      // оплата завершилась вне окна покупки

#if UNITY_ANDROID && !UNITY_EDITOR
  static AndroidJavaObject Activity() { using (var p = new AndroidJavaClass("com.unity3d.player.UnityPlayer")) return p.GetStatic<AndroidJavaObject>("currentActivity"); }
  Shop shop; SignInBridge sign;
  void Awake() {
    try { using (var a = Activity()) shop = new Shop(new AndroidJavaObject("com.skyarc.unity.SkyArcBilling", a, NAME)); Billing = shop; }
    catch (Exception e) { Debug.LogWarning("Sky Arc: Google Play недоступен: " + e.Message); }
    Google = sign = new SignInBridge();
  }
  // методы вызывает Java (UnitySendMessage)
  [UnityEngine.Scripting.Preserve] void OnBilling(string json) {
    var o = JObject.Parse(json);
    if ((int)o["id"] < 0) { if (OnPurchasesChanged != null) OnPurchasesChanged(); return; }
    if (shop != null) shop.Reply(o);
  }
  [UnityEngine.Scripting.Preserve] void OnGoogle(string msg) { sign.Reply(msg); }

  sealed class Shop : IPlayBilling {
    readonly AndroidJavaObject java;
    readonly Dictionary<int, Action<JObject>> wait = new Dictionary<int, Action<JObject>>();
    int n;
    public Shop(AndroidJavaObject java) { this.java = java; }
    public void Reply(JObject o) { int id = (int)o["id"]; Action<JObject> f; if (wait.TryGetValue(id, out f)) { wait.Remove(id); f(o); } }
    static bool Ok(JObject o) { return (string)o["status"] == "ok"; }
    static PlayPurchase Of(JToken o) { return new PlayPurchase { OrderId = (string)o["orderId"], Sku = (string)o["sku"], Token = (string)o["token"], State = (int)o["state"] }; }
    void Call(Action<JObject> f, Action<int> call) {
      int id = ++n; wait[id] = f;
      try { call(id); } catch (Exception e) { Debug.LogWarning("Sky Arc: Google Play: " + e.Message); wait.Remove(id); f(new JObject { ["status"] = "error" }); }
    }
    public void Products(List<string> skus, Action<Dictionary<string, string>> done) {
      Call((o) => {
        if (!Ok(o)) { done(null); return; }
        var m = new Dictionary<string, string>();
        foreach (var kv in (JObject)o["prices"]) m[kv.Key] = (string)kv.Value;
        done(m);
      }, (id) => java.Call("products", id, skus.ToArray()));
    }
    public void Purchases(Action<List<PlayPurchase>> done) {
      Call((o) => {
        if (!Ok(o)) { done(null); return; }
        var l = new List<PlayPurchase>();
        foreach (var t in (JArray)o["list"]) l.Add(Of(t));
        done(l);
      }, (id) => java.Call("purchases", id));
    }
    public void Buy(string sku, Action<string, PlayPurchase> done) {
      Call((o) => done((string)o["status"], Ok(o) ? Of(o) : null), (id) => { using (var a = Activity()) java.Call("buy", a, id, sku); });
    }
    public void Consume(string token, Action<bool> done) { Call((o) => done(Ok(o)), (id) => java.Call("consume", id, token)); }
  }

  sealed class SignInBridge : IGoogleSignIn {
    Action<string, string> wait;
    public void SignIn(string clientId, Action<string, string> done) {
      wait = done;
      try { using (var a = Activity()) using (var c = new AndroidJavaClass("com.skyarc.unity.SkyArcGoogle")) c.CallStatic("signIn", a, NAME, clientId); }
      catch (Exception e) { Debug.LogWarning("Sky Arc: вход Google: " + e.Message); Reply("err:native"); }
    }
    public void Reply(string msg) {
      var f = wait; wait = null; if (f == null) return;
      if (msg.StartsWith("ok:", StringComparison.Ordinal)) f(msg.Substring(3), null);
      else f(null, msg.StartsWith("err:", StringComparison.Ordinal) ? msg.Substring(4) : "native");
    }
    public void SignOut() {
      try { using (var a = Activity()) using (var c = new AndroidJavaClass("com.skyarc.unity.SkyArcGoogle")) c.CallStatic("signOut", a); }
      catch (Exception e) { Debug.LogWarning("Sky Arc: выход Google: " + e.Message); }
    }
  }
#else
  void OnBilling(string json) { }
  void OnGoogle(string msg) { }
#endif
}

}
