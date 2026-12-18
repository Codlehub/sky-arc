// Облако, вход, UID, удаление, аналитика и покупки Unity-версии: Cloud, Auth, Telemetry против настоящего сервера,
// PlayPaymentProvider — с подменой Google Play. Запускает tools/unity_online_test.js:
//   dotnet run -c Release -- online <адрес> <код восстановления веб-версии> <монеты в её облаке> <id-токен Google>
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using Newtonsoft.Json.Linq;
using SkyArc.Core;

namespace SkyArc.Tests {

static class OnlineLive {
  sealed class Mem : IStorage {
    readonly Dictionary<string, string> d = new Dictionary<string, string>();
    public string Get(string k) { string v; return d.TryGetValue(k, out v) ? v : null; }
    public void Set(string k, string v) { d[k] = v; }
  }
  sealed class SyncHttp : IHttp {
    static readonly HttpClient C = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    public bool Down; public int Calls;
    public void PostJson(string url, string json, Action<int, string> done) {
      Calls++;
      if (Down) { done(0, null); return; }
      int code; string text;
      try { var r = C.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json")).Result; code = (int)r.StatusCode; text = r.Content.ReadAsStringAsync().Result; }
      catch (Exception) { code = 0; text = null; }
      done(code, text);
    }
  }
  sealed class FakeGoogle : IGoogleSignIn {
    public string Token, Err; public int Outs;
    public void SignIn(string id, Action<string, string> done) { done(Token, Err); }
    public void SignOut() { Outs++; }
  }
  // устройство: своё хранилище и сохранение
  sealed class Dev {
    public readonly Mem Store = new Mem(); public readonly SyncHttp Http = new SyncHttp(); public readonly FakeGoogle G = new FakeGoogle();
    public ProfileData P; public Cloud C; public SharedWallet W; public Auth A; public int Applied;
    public Dev(string url, double coins) {
      P = ProfileService.Fresh(); P.LastSaveAt = U.NowMs(); P.Coins = coins;
      C = new Cloud(Store, Http, url, () => P) { Gap = 0 };
      W = new SharedWallet(Store, Http, url, () => P, () => C.Creds());
      C.ApplySave = (json) => { Applied++; W.Adopt(); P = ProfileService.Migrate(DataLoader.ParseObj(json)); };
      A = new Auth(Store, C, W, G, "client") { OnSignOut = () => { P.Zcoin = 0; W.Adopt(); Touch(); } };
    }
    public void Touch() { P.LastSaveAt = Math.Max(U.NowMs(), P.LastSaveAt + 1); }
    public bool Push() { bool r = false; Touch(); C.Push(true, (ok) => r = ok); return r; }
  }
  sealed class FakeShop : IPlayBilling {
    public List<PlayPurchase> Owned = new List<PlayPurchase>(); public string Next = "ok"; public bool Down; public List<string> Consumed = new List<string>(); int n;
    public int State = 1; public bool ConsumeOk = true;
    public void Products(List<string> skus, Action<Dictionary<string, string>> done) { var m = new Dictionary<string, string>(); foreach (var s in skus) m[s] = "499 ₸"; done(m); }
    public void Purchases(Action<List<PlayPurchase>> done) { done(Down ? null : new List<PlayPurchase>(Owned)); }
    public void Buy(string sku, Action<string, PlayPurchase> done) {
      if (Next != "ok") { done(Next, null); return; }
      var p = new PlayPurchase { OrderId = "GPA." + (++n), Sku = sku, Token = "tok" + n, State = State }; Owned.Add(p); done("ok", p);
    }
    public void Consume(string token, Action<bool> done) { if (ConsumeOk) { Consumed.Add(token); Owned.RemoveAll((p) => p.Token == token); } done(ConsumeOk); }
  }

  static int fails;
  static void Check(string name, bool ok, string extra = null) { Console.WriteLine((ok ? "OK   " : "FAIL ") + name + (string.IsNullOrEmpty(extra) ? "" : " — " + extra)); if (!ok) fails++; }

  public static int Run(string[] a) {
    ProfileService.Init(TestUtil.LoadData());
    string url = a[0], code = a[1], token = a[3]; double coins = double.Parse(a[2]);
    // ---------- облако ----------
    var d = new Dev(url, 11);
    Check("C# облако: запись создаётся на устройстве, код — после первой отправки", d.C.Enabled && d.C.RecoveryCode == "" && d.Push() && d.C.RecoveryCode.Length == 29 && SharedWallet.ParseCode(d.C.RecoveryCode) != null, d.C.Text);
    Check("C# облако: без новых сохранений ничего не шлёт", Quiet(d));
    var e = new Dev(url, 5); string msg = null; bool ok = false;
    e.C.Restore("AAAAA-BBBBB-CCCCC-DDDDD-EEEEE", (o, t) => { ok = o; msg = t; });
    Check("C# облако: опечатка в коде — отказ без запроса", !ok && e.Http.Calls == 0, msg);
    e.C.Restore(d.C.RecoveryCode, (o, t) => { ok = o; msg = t; });
    Check("C# облако: восстановление по коду на другом устройстве", ok && e.P.Coins == 11 && e.Applied == 1, msg);
    e.P.Coins = 77; bool pushed = e.Push();
    CloudRemote r = null; d.C.Pull((x) => r = x);
    Check("C# облако: устройство видит более новое сохранение и применяет его", pushed && r != null && d.C.State == "conflict" && d.C.Apply(r) && d.P.Coins == 77);
    d.P.LastSaveAt -= 100000; bool old = true; d.C.Push(true, (x) => old = x);
    Check("C# облако: старое сохранение не затирает новое", !old && d.C.State == "conflict");
    d.Http.Down = true; d.Touch(); d.P.LastSaveAt += 200000; bool off = true; d.C.Push(true, (x) => off = x);
    Check("C# облако: нет связи — не падает, состояние «нет связи»", !off && d.C.State == "offline");
    d.Http.Down = false;
    var none = new Dev("", 1);
    Check("C# облако: без адреса сервера выключено", !none.C.Enabled && none.C.State == "off" && !none.Push() && none.Http.Calls == 0);
    // ---------- веб-версия ↔ Unity ----------
    var w = new Dev(url, 3);
    w.C.Restore(code, (o, t) => { ok = o; msg = t; });
    Check("сохранение веб-версии открывается в Unity", ok && w.P.Coins == coins, "монет " + w.P.Coins + ", " + msg);
    w.P.Coins = coins + 1000; w.P.Zcoin += 0;
    Check("сохранение Unity уходит в то же облако", w.Push());
    // ---------- UID ----------
    int st = 0; string uid = null, one = null;
    w.C.LinkCode((s, u, c) => { st = s; uid = u; one = c; });
    Check("C# UID и одноразовый код", st == 200 && !string.IsNullOrEmpty(uid) && !string.IsNullOrEmpty(one), uid);
    // ---------- вход через Google ----------
    var g1 = new Dev(url, 500); g1.Push();
    g1.G.Err = "cancel"; g1.A.SignIn((o, t, ap) => { ok = o; msg = t; });
    Check("C# вход: отмена окна Google — остаёмся гостем", !ok && !g1.A.Google && !g1.A.Busy, msg);
    g1.G.Err = null; g1.G.Token = "плохой токен"; g1.A.SignIn((o, t, ap) => { ok = o; msg = t; });
    Check("C# вход: поддельный токен сервер не принимает", !ok && !g1.A.Google, msg);
    g1.G.Token = token; g1.A.SignIn((o, t, ap) => { ok = o; msg = t; });
    Check("C# вход: прогресс гостя привязан к аккаунту", ok && g1.A.Google && g1.P.Coins == 500, msg + " " + g1.A.Who);
    var g2 = new Dev(url, 9); bool applied = false; g2.G.Token = token; g2.A.SignIn((o, t, ap) => { ok = o; applied = ap; });
    Check("C# вход: на втором устройстве подтянулся прогресс", ok && applied && g2.P.Coins == 500);
    var again = new Auth(g2.Store, g2.C, g2.W, g2.G, "client");
    Check("C# вход запоминается", again.Google && again.Chosen);
    g2.P.Zcoin = 30; g2.W.Sync(true);
    string was = g2.C.AccountId; bool outOk = false;
    g2.Http.Down = true; g2.A.SignOut((o, t) => outOk = o);
    Check("C# выход без связи невозможен: zCoin не теряются", !outOk && g2.A.Google && g2.P.Zcoin == 30);
    g2.Http.Down = false; g2.A.SignOut((o, t) => outOk = o);
    Check("C# выход: новая гостевая запись, zCoin остались на аккаунте", outOk && !g2.A.Google && g2.P.Zcoin == 0 && g2.C.AccountId != was && g2.G.Outs == 1);
    // ---------- удаление ----------
    var creds = g1.C.Creds(); bool del = false;
    g1.Http.Down = true; g1.A.Remove((o, t) => del = o);
    Check("C# удаление без связи: отказ, запись цела", !del && g1.C.Creds() != null && g1.C.AccountId == creds[0]);
    g1.Http.Down = false; g1.A.Remove((o, t) => del = o);
    int gone = 0; g1.C.Request("/api/cloud/load", new JObject { ["id"] = creds[0], ["secret"] = creds[1], ["since"] = 0 }, (s, j) => gone = s);
    Check("C# удаление: запись стёрта на сервере, устройство — новый гость", del && gone == 403 && g1.C.Creds() == null && !g1.A.Google);
    // ---------- аналитика ----------
    var ts = new Mem(); var th = new SyncHttp();
    var tm = new Telemetry(ts, th, url, true, true, "1.0", "unity");
    tm.Event("x", null); tm.Error("сбой", "", null); tm.Flush();
    Check("C# аналитика: без согласия ничего не копится и не шлётся", tm.Available && !tm.On && tm.Queued == 0 && th.Calls == 0);
    tm.SetEnabled(true); tm.Event("run_start", new JObject { ["level"] = "1.1" });
    tm.Error("NullReference в C:\\Users\\имя\\игра\\Файл.cs", "at A (/home/имя/x/B.cs:12)\nat C", "unity"); tm.Error("NullReference в C:\\Users\\имя\\игра\\Файл.cs", "at A (/home/имя/x/B.cs:12)\nat C", "unity");
    string q = ts.Get("skyarc2d_tmq");
    Check("C# аналитика: согласие включает; одинаковый сбой один раз, путей с именем нет", tm.On && tm.Queued == 3 && !q.Contains("имя"), "в очереди " + tm.Queued);
    tm.Flush();
    Check("C# аналитика: сервер принял пачку", tm.Queued == 0 && th.Calls == 1);
    var tm2 = new Telemetry(ts, th, url, true, true, "1.0", "unity");
    Check("C# аналитика: выбор игрока запомнен", tm2.On);
    tm2.SetEnabled(false);
    Check("C# аналитика: выключение стирает очередь", tm2.Queued == 0 && string.IsNullOrEmpty(ts.Get("skyarc2d_tmq")));
    Purchases(url);
    Console.WriteLine(fails == 0 ? "Все проверки сети Unity-версии пройдены" : "Ошибок: " + fails);
    return fails == 0 ? 0 : 1;
  }
  static bool Quiet(Dev d) { int n = d.Http.Calls; bool r = true; d.C.Push(true, (x) => r = x); return !r && d.Http.Calls == n; }

  static void Purchases(string url) {
    var packs = new List<ZcoinPack> { new ZcoinPack { Sku = "zcoin_100", Price = "$0.99", Zc = 100 } };
    double zc = 0; var done = new HashSet<string>();
    var shop = new FakeShop(); string answer = "verified"; int asked = 0;
    PlayPaymentProvider p = null;
    Action<PurchaseResult> give = (o) => { if (done.Add(o.OrderId)) zc += 100; p.Finish(o.OrderId); };   // как Game.DeliverOrder
    Action make = () => {
      p = new PlayPaymentProvider(shop, packs, (o, f) => { asked++; f(answer); });
      p.OnUpdate = () => { foreach (var o in p.Pending()) give(o); };
      p.Init();
    };
    make();
    Check("C# покупки: цена — из Google Play", p.Products()[0].Price == "499 ₸");
    PurchaseResult r = null;
    Action buy = () => { r = null; p.Purchase("zcoin_100", (x) => { r = x; if (x.Status == "ok") give(x); }); };
    buy();
    Check("C# покупки: оплачено — выдано один раз и закрыто у Google", r.Status == "ok" && zc == 100 && shop.Consumed.Count == 1 && shop.Owned.Count == 0);
    shop.Next = "cancel"; buy();
    Check("C# покупки: отмена — ничего не выдано", r.Status == "cancel" && zc == 100);
    shop.Next = "ok"; shop.State = 2; buy();
    Check("C# покупки: оплата ещё идёт — не выдаём", r.Status == "pending" && zc == 100);
    shop.Owned[0].State = 1; shop.State = 1; p.Sync();
    Check("C# покупки: отложенная оплата прошла — выдано при возврате в игру", zc == 200 && shop.Owned.Count == 0);
    answer = "invalid"; buy();
    Check("C# покупки: сервер отклонил — не выдано и не закрыто", r.Status == "error" && r.Reason == "rejected" && zc == 200 && shop.Owned.Count == 1);
    shop.Owned.Clear(); answer = "error"; buy();
    Check("C# покупки: сервер не ответил — ждём проверки", r.Status == "pending" && r.Reason == "verify" && zc == 200);
    answer = "verified"; p.Tick(31);
    Check("C# покупки: сервер ответил позже — выдано само", zc == 300 && shop.Owned.Count == 0);
    shop.ConsumeOk = false; buy();
    double z1 = zc; p.Sync(); p.Sync();
    Check("C# покупки: не закрылось у Google — второй раз не выдаётся", zc == z1 && zc == 400 && shop.Owned.Count == 1);
    shop.ConsumeOk = true; make();
    Check("C# покупки: после перезапуска заказ закрыт без второй выдачи", zc == 400 && shop.Owned.Count == 0);
    shop.Owned.Add(new PlayPurchase { OrderId = "", Sku = "zcoin_100", Token = "t-без-номера", State = 1 }); shop.Owned.Add(new PlayPurchase { OrderId = "GPA.x", Sku = "чужой", Token = "t", State = 1 });
    p.Sync();
    Check("C# покупки: заказ без номера выдан по токену, чужой товар не трогаем", zc == 500 && shop.Owned.Count == 1);
    shop.Next = "owned"; buy();
    Check("C# покупки: «уже куплено» не считается новой покупкой", r.Status == "cancel" && zc == 500);
    shop.Down = true; bool end = false; p.Refresh(() => end = true);
    Check("C# покупки: магазин недоступен — без падения", end && zc == 500);
    var c = new Cloud(new Mem(), new SyncHttp(), url, () => null); string s = null;
    PlayPaymentProvider.ServerVerifier(c, url)(new PlayPurchase { OrderId = "GPA.1", Sku = "zcoin_100", Token = "tok-12345678901234567890" }, (x) => s = x);
    Check("C# покупки: проверка на сервере отвечает", s == "unconfigured" || s == "invalid" || s == "verified", s);
    Check("C# покупки: нет адреса — без проверки", PlayPaymentProvider.ServerVerifier(c, "") == null);
  }
}

}
