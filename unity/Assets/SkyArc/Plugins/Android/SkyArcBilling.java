package com.skyarc.unity;

import android.app.Activity;
import com.android.billingclient.api.*;
import com.unity3d.player.UnityPlayer;
import java.util.ArrayList;
import java.util.HashMap;
import java.util.List;
import java.util.Map;
import org.json.JSONArray;
import org.json.JSONObject;

// Google Play Billing для Unity-версии (SkyArc.UnityRt.UnityAndroid). Ответы — UnitySendMessage(объект, "OnBilling", JSON с номером запроса).
public final class SkyArcBilling implements PurchasesUpdatedListener {
  private final String target;
  private final BillingClient client;
  private final Map<String, ProductDetails> details = new HashMap<>();
  private int buying = -1;
  private String buyingSku = "";
  private boolean connecting;
  private final List<Runnable> waiting = new ArrayList<>();

  public SkyArcBilling(Activity activity, String target) {
    this.target = target;
    client = BillingClient.newBuilder(activity.getApplicationContext()).setListener(this)
      .enablePendingPurchases(PendingPurchasesParams.newBuilder().enableOneTimeProducts().build()).build();
  }

  private void reply(int id, String status, JSONObject extra) {
    try {
      JSONObject o = extra == null ? new JSONObject() : extra;
      o.put("id", id);
      o.put("status", status);
      UnityPlayer.UnitySendMessage(target, "OnBilling", o.toString());
    } catch (Exception e) { /* JSON из строк не ломается */ }
  }

  // Соединение с Google Play: действия ждут его; не соединилось — выполняются тоже (магазин ответит ошибкой).
  private void ready(Runnable r) {
    synchronized (waiting) {
      if (!client.isReady()) {
        waiting.add(r);
        if (connecting) return;
        connecting = true;
        r = null;
      }
    }
    if (r != null) { r.run(); return; }
    client.startConnection(new BillingClientStateListener() {
      @Override public void onBillingSetupFinished(BillingResult res) { release(); }
      @Override public void onBillingServiceDisconnected() { release(); }
    });
  }
  private void release() {
    List<Runnable> list;
    synchronized (waiting) { connecting = false; list = new ArrayList<>(waiting); waiting.clear(); }
    for (Runnable r : list) r.run();
  }

  private interface Done { void on(boolean ok); }
  private void query(String[] skus, final Done done) {
    List<QueryProductDetailsParams.Product> list = new ArrayList<>();
    for (String s : skus) list.add(QueryProductDetailsParams.Product.newBuilder().setProductId(s).setProductType(BillingClient.ProductType.INAPP).build());
    client.queryProductDetailsAsync(QueryProductDetailsParams.newBuilder().setProductList(list).build(), (res, found) -> {
      if (res.getResponseCode() != BillingClient.BillingResponseCode.OK) { done.on(false); return; }
      synchronized (details) { for (ProductDetails d : found.getProductDetailsList()) details.put(d.getProductId(), d); }
      done.on(true);
    });
  }
  public void products(final int id, final String[] skus) {
    ready(() -> query(skus, (ok) -> {
      if (!ok) { reply(id, "error", null); return; }
      try {
        JSONObject prices = new JSONObject();
        synchronized (details) {
          for (Map.Entry<String, ProductDetails> e : details.entrySet()) {
            ProductDetails.OneTimePurchaseOfferDetails d = e.getValue().getOneTimePurchaseOfferDetails();
            if (d != null) prices.put(e.getKey(), d.getFormattedPrice());
          }
        }
        reply(id, "ok", new JSONObject().put("prices", prices));
      } catch (Exception e) { reply(id, "error", null); }
    }));
  }

  private static List<JSONObject> of(Purchase p) throws Exception {
    List<JSONObject> l = new ArrayList<>();
    for (String sku : p.getProducts())
      l.add(new JSONObject().put("orderId", p.getOrderId() == null ? "" : p.getOrderId()).put("sku", sku).put("token", p.getPurchaseToken()).put("state", p.getPurchaseState()));
    return l;
  }
  public void purchases(final int id) {
    ready(() -> client.queryPurchasesAsync(QueryPurchasesParams.newBuilder().setProductType(BillingClient.ProductType.INAPP).build(), (res, list) -> {
      if (res.getResponseCode() != BillingClient.BillingResponseCode.OK) { reply(id, "error", null); return; }
      try {
        JSONArray a = new JSONArray();
        for (Purchase p : list) for (JSONObject o : of(p)) a.put(o);
        reply(id, "ok", new JSONObject().put("list", a));
      } catch (Exception e) { reply(id, "error", null); }
    }));
  }

  public void buy(final Activity activity, final int id, final String sku) {
    ready(() -> query(new String[] { sku }, (ok) -> {
      final ProductDetails d;
      synchronized (details) { d = details.get(sku); }
      if (d == null) { reply(id, "error", null); return; }
      activity.runOnUiThread(() -> {
        if (buying >= 0) { reply(id, "error", null); return; }
        List<BillingFlowParams.ProductDetailsParams> list = new ArrayList<>();
        list.add(BillingFlowParams.ProductDetailsParams.newBuilder().setProductDetails(d).build());
        buying = id; buyingSku = sku;
        BillingResult r = client.launchBillingFlow(activity, BillingFlowParams.newBuilder().setProductDetailsParamsList(list).build());
        if (r.getResponseCode() != BillingClient.BillingResponseCode.OK) finish(r, null);
      });
    }));
  }
  @Override public void onPurchasesUpdated(BillingResult res, List<Purchase> list) { finish(res, list); }
  private void finish(BillingResult res, List<Purchase> list) {
    int id = buying; buying = -1;
    int code = res.getResponseCode();
    // оплата завершилась вне окна покупки (наличные, другое устройство): игра сама спросит список покупок
    if (id < 0) { reply(-1, "update", null); return; }
    try {
      if (code == BillingClient.BillingResponseCode.OK && list != null)
        for (Purchase p : list) for (JSONObject o : of(p)) if (buyingSku.equals(o.getString("sku"))) { reply(id, "ok", o); return; }
    } catch (Exception e) { /* ниже — ошибка */ }
    reply(id, code == BillingClient.BillingResponseCode.USER_CANCELED ? "cancel" : code == BillingClient.BillingResponseCode.ITEM_ALREADY_OWNED ? "owned" : "error", null);
  }

  public void consume(final int id, final String token) {
    ready(() -> client.consumeAsync(ConsumeParams.newBuilder().setPurchaseToken(token).build(),
      (res, t) -> reply(id, res.getResponseCode() == BillingClient.BillingResponseCode.OK ? "ok" : "error", null)));
  }
}
