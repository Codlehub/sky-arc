// Общий zCoin (SharedWallet) против настоящего сервера: подключение по коду, перенос zCoin устройства, трата, повтор.
// Запускает tools/wallet_test.js (ему нужны адрес сервера и код восстановления учётной записи):
//   dotnet run -c Release -- wallet <адрес> <код> <zCoin на сервере до подключения>
using System;
using System.Net.Http;
using System.Text;
using SkyArc.Core;

namespace SkyArc.Tests {

static class WalletLive {
  sealed class Mem : IStorage {
    readonly System.Collections.Generic.Dictionary<string, string> d = new System.Collections.Generic.Dictionary<string, string>();
    public string Get(string k) { string v; return d.TryGetValue(k, out v) ? v : null; }
    public void Set(string k, string v) { d[k] = v; }
  }
  // синхронный HTTP: ответ приходит сразу, как на главном потоке Unity после корутины
  sealed class SyncHttp : IHttp {
    static readonly HttpClient C = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
    public bool Drop;   // запрос дошёл до сервера, ответ «потерян»
    public void PostJson(string url, string json, Action<int, string> done) {
      int code; string text;
      try {
        var r = C.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json")).Result;
        code = (int)r.StatusCode; text = r.Content.ReadAsStringAsync().Result;
      } catch (Exception) { code = 0; text = null; }
      if (Drop) { Drop = false; done(0, null); return; }
      done(code, text);
    }
  }

  public static int Run(string[] a) {
    int fails = 0;
    void Check(string name, bool ok, string extra = null) { Console.WriteLine((ok ? "OK   " : "FAIL ") + name + (extra != null ? " — " + extra : "")); if (!ok) fails++; }
    string url = a[0], code = a[1]; long had = long.Parse(a[2]);
    var p = new ProfileData { Zcoin = 40 };
    var http = new SyncHttp();
    var w = new SharedWallet(new Mem(), http, url, () => p);
    Check("C#: код восстановления разбирается, опечатка — нет", SharedWallet.ParseCode(code) != null && SharedWallet.ParseCode(code.Substring(0, code.Length - 1) + (code.EndsWith("A") ? "B" : "A")) == null);
    bool linked = false; string msg = null;
    w.Link("AAAAA-BBBBB-CCCCC-DDDDD-EEEEE", (ok, m) => { });
    w.Link(code, (ok, m) => { linked = ok; msg = m; });
    Check("C#: подключение по коду прибавляет zCoin устройства к общему счёту", linked && p.Zcoin == had + 40, msg + ", zC " + p.Zcoin);
    p.Zcoin -= 100;
    w.Sync(true);
    Check("C#: трата уходит на общий счёт", p.Zcoin == had - 60 && w.State == "ok", "zC " + p.Zcoin);
    p.Zcoin += 25; http.Drop = true;
    w.Sync(true);
    w.Sync(true);
    Check("C#: потерянный ответ — повтор того же обмена без двойного начисления", p.Zcoin == had - 35, "zC " + p.Zcoin);
    Console.WriteLine("RESULT " + (long)p.Zcoin);
    Console.WriteLine(fails == 0 ? "Все проверки общего zCoin в C# пройдены" : "Ошибок: " + fails);
    return fails == 0 ? 0 : 1;
  }
}

}
