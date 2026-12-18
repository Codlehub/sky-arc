// Покупка zCoin (порт src/platform/payments.js). Игра работает с провайдером через один интерфейс;
// провайдер Google Play подключается на этапе Android. Вместо Promise из JS — обратный вызов.
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkyArc.Core {

public sealed partial class ProductInfo { public string Sku, Price; }

// status: "ok" | "cancel" | "error". Zc — начисленные zCoin (заполняет Game.BuyPack).
// Reason: "verify" — оплачено, сервер ещё проверяет; "rejected" — сервер отклонил.
public sealed partial class PurchaseResult { public string Status, OrderId, Sku, Reason; public double Zc; }

public interface IPaymentProvider {
  bool Test { get; }
  List<ProductInfo> Products();
  void Purchase(string sku, Action<PurchaseResult> done);
  List<PurchaseResult> Pending();           // оплаченные, но ещё не выданные покупки
  void Finish(string orderId);              // покупка выдана и закрыта
}

// Тестовый провайдер: деньги не списываются, вместо окна оплаты — подтверждение в игре.
// Оплаченная, но ещё не выданная покупка хранится отдельно, как у настоящего магазина.
public sealed partial class TestPaymentProvider : IPaymentProvider {
  readonly IStorage storage;
  readonly Action<string, Action<bool>> prompt;
  readonly List<ZcoinPack> packs;
  int n;

  public TestPaymentProvider(IStorage storage, Action<string, Action<bool>> prompt, List<ZcoinPack> packs) {
    this.storage = storage; this.prompt = prompt; this.packs = packs;
  }
  // Подтверждение без ожидания.
  public TestPaymentProvider(IStorage storage, Func<string, bool> prompt, List<ZcoinPack> packs)
    : this(storage, (sku, cb) => cb(prompt(sku)), packs) { }

  public bool Test { get { return true; } }

  List<PurchaseResult> Read() {
    var r = new List<PurchaseResult>();
    try {
      string s = storage.Get(Payments.KEY);
      if (string.IsNullOrEmpty(s)) return r;
      foreach (JObject o in JArray.Parse(s)) r.Add(new PurchaseResult { OrderId = J.Str(o, "orderId"), Sku = J.Str(o, "sku") });
    } catch (Exception) { return new List<PurchaseResult>(); }
    return r;
  }
  void Write(List<PurchaseResult> list) {
    var a = new JArray();
    foreach (var x in list) a.Add(new JObject { ["orderId"] = x.OrderId, ["sku"] = x.Sku });
    storage.Set(Payments.KEY, a.ToString(Formatting.None));
  }

  public List<ProductInfo> Products() {
    var o = new List<ProductInfo>();
    foreach (var p in packs) o.Add(new ProductInfo { Sku = p.Sku, Price = p.Price });
    return o;
  }
  public void Purchase(string sku, Action<PurchaseResult> done) {
    prompt(sku, (ok) => {
      if (!ok) { done(new PurchaseResult { Status = "cancel", Sku = sku }); return; }
      string orderId = "TEST-" + U.NowMs() + "-" + (++n);
      var list = Read();
      list.Add(new PurchaseResult { OrderId = orderId, Sku = sku });
      Write(list);
      done(new PurchaseResult { Status = "ok", OrderId = orderId, Sku = sku });
    });
  }
  public List<PurchaseResult> Pending() { return Read(); }
  public void Finish(string orderId) { Write(Read().FindAll((x) => x.OrderId != orderId)); }
}

public static partial class Payments {
  public const string KEY = "skyarc2d_pay_pending";
  static IPaymentProvider provider;

  public static void Use(IPaymentProvider p) { provider = p; }
  public static bool Available() { return provider != null; }
  public static bool IsTest() { return provider != null && provider.Test; }
  public static List<ProductInfo> Products() { return provider != null ? provider.Products() : new List<ProductInfo>(); }
  public static void Purchase(string sku, Action<PurchaseResult> done) {
    if (provider != null) provider.Purchase(sku, done);
    else done(new PurchaseResult { Status = "error", Sku = sku });
  }
  public static List<PurchaseResult> Pending() { return provider != null ? provider.Pending() : new List<PurchaseResult>(); }
  public static void Finish(string orderId) { if (provider != null) provider.Finish(orderId); }
  public static void Refresh(Action done) { var p = provider as PlayPaymentProvider; if (p != null) p.Refresh(done); else done(); }
}

}
