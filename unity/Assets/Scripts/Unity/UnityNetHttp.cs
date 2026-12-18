// HTTP для кооператива и рекордов (IHttp и IHttpGet) на System.Net.Http: сервер в локальной сети работает по http://,
// а UnityWebRequest в сборке игрока такие адреса по умолчанию не пускает. Ответы — внутри Pump на главном потоке.
using System;
using System.Collections.Concurrent;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using SkyArc.Core;

namespace SkyArc.UnityRt {

public sealed class UnityNetHttp : IHttp, IHttpGet {
  readonly HttpClient client = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
  readonly ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();

  public void PostJson(string url, string json, Action<int, string> done) { Start(() => client.PostAsync(url, new StringContent(json, Encoding.UTF8, "application/json")), done); }
  public void GetText(string url, Action<int, string> done) { Start(() => client.GetAsync(url), done); }
  public void Pump() { Action e; while (events.TryDequeue(out e)) e(); }

  void Start(Func<Task<HttpResponseMessage>> call, Action<int, string> done) { Task.Run(() => Run(call, done)); }
  async Task Run(Func<Task<HttpResponseMessage>> call, Action<int, string> done) {
    int code = 0; string text = null;
    try {
      using (var r = await call().ConfigureAwait(false)) {
        text = await r.Content.ReadAsStringAsync().ConfigureAwait(false);
        code = (int)r.StatusCode;
      }
    } catch (Exception) { code = 0; text = null; }   // нет связи, неверный адрес, тайм-аут
    events.Enqueue(() => done(code, text));
  }
}

}
