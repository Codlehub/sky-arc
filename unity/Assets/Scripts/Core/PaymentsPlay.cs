// Google Play: порт playProvider и serverVerifier из src/platform/payments.js. Сам магазин — за интерфейсом IPlayBilling
// (в Unity — SkyArcBilling.java), поэтому правила выдачи проверяются тестами без телефона.
// Заказ закрывается у Google (consume) только в Finish, то есть после выдачи и сохранения; повтор отсекает номер заказа.
using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace SkyArc.Core {

public sealed class PlayPurchase { public string OrderId, Sku, Token; public int State; }   // State: 1 — оплачено, 2 — оплата ещё идёт

public interface IPlayBilling {
  void Products(List<string> skus, Action<Dictionary<string, string>> done);       // sku → цена в валюте игрока; null — ошибка
  void Purchases(Action<List<PlayPurchase>> done);                                  // незакрытые покупки; null — ошибка
  void Buy(string sku, Action<string, PlayPurchase> done);                          // "ok" | "cancel" | "pending" | "owned" | "error"
  void Consume(string token, Action<bool> done);
}

public sealed class PlayPaymentProvider : IPaymentProvider {
  readonly IPlayBilling shop;
  readonly List<ZcoinPack> packs;
  readonly Action<PlayPurchase, Action<string>> verify;   // проверка на сервере: "verified" | "unconfigured" | "invalid" | "replay" | …; null — без неё
  readonly Dictionary<string, string> prices = new Dictionary<string, string>(), tokens = new Dictionary<string, string>();
  readonly HashSet<string> closing = new HashSet<string>(), good = new HashSet<string>();
  List<PurchaseResult> cache = new List<PurchaseResult>();
  public Action OnUpdate;          // список Pending или цены обновились
  double retryIn = -1, retryGap = 30;
  bool refreshing;

  public PlayPaymentProvider(IPlayBilling shop, List<ZcoinPack> packs, Action<PlayPurchase, Action<string>> verify) { this.shop = shop; this.packs = packs; this.verify = verify; }

  public bool Test { get { return false; } }
  public void Init() { LoadPrices(); Sync(); }
  void Notify() { if (OnUpdate != null) OnUpdate(); }
  List<string> Skus() { var l = new List<string>(); foreach (var p in packs) l.Add(p.Sku); return l; }
  void LoadPrices() {
    shop.Products(Skus(), (m) => { if (m == null) return; foreach (var kv in m) if (!prices.ContainsKey(kv.Key)) prices[kv.Key] = kv.Value; Notify(); });
  }
  // номер заказа Google (GPA.…); у некоторых покупок его нет — тогда ключ — токен покупки
  string Order(PlayPurchase t) { string id = string.IsNullOrEmpty(t.OrderId) ? t.Token : t.OrderId; tokens[id] = t.Token; return id; }

  // "ok" — можно выдавать, "bad" — сервер отклонил, "wait" — не ответил (спросим позже). Запоминается только "ok".
  void Check(string id, PlayPurchase t, Action<string> done) {
    if (verify == null || good.Contains(id)) { done("ok"); return; }
    verify(new PlayPurchase { OrderId = id, Sku = t.Sku, Token = t.Token, State = t.State }, (s) => {
      if (s == "verified" || s == "unconfigured") { good.Add(id); done("ok"); }
      else if (s == "invalid" || s == "replay") { U.Warn("Google Play: покупка отклонена сервером " + id + " " + s); done("bad"); }
      else done("wait");
    });
  }
  void RetryLater() { if (retryIn < 0) { retryIn = retryGap; retryGap = Math.Min(retryGap * 2, 300); } }
  public void Tick(double dt) { if (retryIn >= 0) { retryIn -= dt; if (retryIn < 0) Sync(); } }

  // Спросить магазин о незакрытых покупках; done — когда список готов.
  public void Refresh(Action done) {
    if (refreshing) { if (done != null) done(); return; }
    refreshing = true;
    shop.Purchases((list) => {
      if (list == null) { refreshing = false; if (done != null) done(); return; }
      var found = new List<KeyValuePair<string, PlayPurchase>>();
      foreach (var t in list) { if (t.State != 1 || !packs.Exists((p) => p.Sku == t.Sku)) continue; string id = Order(t); if (!closing.Contains(id)) found.Add(new KeyValuePair<string, PlayPurchase>(id, t)); }
      int left = found.Count; bool wait = false; var ok = new List<PurchaseResult>();
      Action end = () => {
        refreshing = false;
        cache = ok.FindAll((o) => !closing.Contains(o.OrderId));
        if (wait) RetryLater(); else retryGap = 30;
        if (done != null) done();
      };
      if (left == 0) { end(); return; }
      foreach (var f in found) {
        var kv = f;
        Check(kv.Key, kv.Value, (s) => {
          if (s == "ok") ok.Add(new PurchaseResult { OrderId = kv.Key, Sku = kv.Value.Sku }); else if (s == "wait") wait = true;
          if (--left == 0) end();
        });
      }
    });
  }
  public void Sync() { Refresh(() => Notify()); }

  // цена — из Google Play в валюте игрока; пока не пришла — многоточие
  public List<ProductInfo> Products() {
    var o = new List<ProductInfo>(); string v;
    foreach (var p in packs) o.Add(new ProductInfo { Sku = p.Sku, Price = prices.TryGetValue(p.Sku, out v) ? v : "…" });
    return o;
  }
  public void Purchase(string sku, Action<PurchaseResult> done) {
    shop.Buy(sku, (st, t) => {
      if (st == "owned") { Sync(); done(new PurchaseResult { Status = "cancel", Sku = sku }); return; }   // уже оплачен, но не закрыт: выдаст Sync
      if (st != "ok" || t == null) { done(new PurchaseResult { Status = st == "cancel" || st == "pending" ? st : "error", Sku = sku }); return; }
      if (t.State != 1) { done(new PurchaseResult { Status = "pending", Sku = sku }); return; }
      string id = Order(t);
      Check(id, t, (s) => {
        if (s == "ok") done(new PurchaseResult { Status = "ok", OrderId = id, Sku = sku });
        else if (s == "bad") done(new PurchaseResult { Status = "error", Sku = sku, Reason = "rejected" });
        else { RetryLater(); done(new PurchaseResult { Status = "pending", Sku = sku, Reason = "verify" }); }
      });
    });
  }
  public List<PurchaseResult> Pending() { return new List<PurchaseResult>(cache); }
  public void Finish(string orderId) {
    cache = cache.FindAll((o) => o.OrderId != orderId);
    string token;
    if (!tokens.TryGetValue(orderId, out token) || !closing.Add(orderId)) return;
    // не закрылся (нет сети) — останется в Google Play и закроется при следующем Sync, без второй выдачи
    shop.Consume(token, (ok) => { if (!ok) closing.Remove(orderId); });
  }

  // Проверяющий: сервер игры (POST /api/purchase) спрашивает Google Play. Нет ответа — "error": заказ подождёт.
  public static Action<PlayPurchase, Action<string>> ServerVerifier(Cloud cloud, string server) {
    if (string.IsNullOrEmpty((server ?? "").Trim())) return null;
    return (o, done) => cloud.Request("/api/purchase", new JObject { ["account"] = cloud.AccountId, ["sku"] = o.Sku, ["purchaseToken"] = o.Token, ["orderId"] = o.OrderId, ["packageName"] = "" },
      (code, j) => done(code == 0 ? "error" : (string)j["status"] ?? "error"));
  }
}

}
