// Веб-сокет для ядра (SkyArc.Core.IWebSocket) на System.Net.WebSockets.ClientWebSocket: чтение и запись — в фоновых задачах,
// события — только внутри Pump, который SkyArcGame вызывает каждый кадр на главном потоке. UnityEngine не нужен:
// этот же файл проверяют тесты dotnet (unity/Tests~) против настоящего сервера.
using System;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SkyArc.Core;

namespace SkyArc.UnityRt {

public sealed class UnityWebSocket : IWebSocket {
  const int MAX_TEXT = 4 * 1024 * 1024;      // больше сообщений не бывает: сервер режет кадры на 512 КБ

  public Action OnOpen { get; set; }
  public Action OnClose { get; set; }
  public Action<string> OnText { get; set; }

  readonly ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();
  readonly ConcurrentQueue<string> outbox = new ConcurrentQueue<string>();
  readonly SemaphoreSlim outReady = new SemaphoreSlim(0);
  readonly CancellationTokenSource stop = new CancellationTokenSource();
  volatile bool open, closing;
  bool closed;                               // главный поток: событий больше не будет

  public bool IsOpen { get { return open && !closing; } }

  public void Connect(string url) {
    var uri = new Uri(url);
    if (uri.Scheme != "ws" && uri.Scheme != "wss") throw new ArgumentException("адрес не ws:// и не wss://: " + url);
    Task.Run(() => Run(uri));
  }
  public void Send(string text) {
    if (!IsOpen) return;
    outbox.Enqueue(text); outReady.Release();
  }
  // Закрыть: дослать очередь, попрощаться с сервером; события больше не приходят.
  public void Close() {
    if (closing) return;
    closing = true; closed = true;
    if (open) outReady.Release(); else Cancel();
  }
  public void Pump() {
    Action e;
    while (!closed && events.TryDequeue(out e)) e();
  }
  void Cancel() { try { stop.Cancel(); } catch (Exception) { } }

  async Task Run(Uri uri) {
    var ws = new ClientWebSocket();
    try {
      ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
      await ws.ConnectAsync(uri, stop.Token).ConfigureAwait(false);
      open = true;
      events.Enqueue(() => { if (OnOpen != null) OnOpen(); });
      var send = SendLoop(ws);
      await ReceiveLoop(ws).ConfigureAwait(false);
      open = false;
      outReady.Release();
      await send.ConfigureAwait(false);
    } catch (Exception) { /* нет связи: закрытие придёт событием ниже */ }
    open = false;
    Cancel();
    try { ws.Dispose(); } catch (Exception) { }
    events.Enqueue(() => { closed = true; if (OnClose != null) OnClose(); });
  }
  async Task SendLoop(ClientWebSocket ws) {
    try {
      while (true) {
        await outReady.WaitAsync(stop.Token).ConfigureAwait(false);
        string text;
        while (outbox.TryDequeue(out text)) {
          var data = Encoding.UTF8.GetBytes(text);
          await ws.SendAsync(new ArraySegment<byte>(data), WebSocketMessageType.Text, true, stop.Token).ConfigureAwait(false);
        }
        if (closing) {
          stop.CancelAfter(1500);   // сервер не ответил на прощание — обрываем чтение
          await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", stop.Token).ConfigureAwait(false);
          return;
        }
        if (!open) return;
      }
    } catch (Exception) { Cancel(); }   // не отправилось — связи нет, чтение тоже закончится
  }
  async Task ReceiveLoop(ClientWebSocket ws) {
    var buf = new byte[16384];
    var acc = new System.IO.MemoryStream();
    while (true) {
      var r = await ws.ReceiveAsync(new ArraySegment<byte>(buf), stop.Token).ConfigureAwait(false);
      if (r.MessageType == WebSocketMessageType.Close) return;
      acc.Write(buf, 0, r.Count);
      if (acc.Length > MAX_TEXT) return;
      if (!r.EndOfMessage) continue;
      if (r.MessageType == WebSocketMessageType.Text) {
        string text = Encoding.UTF8.GetString(acc.GetBuffer(), 0, (int)acc.Length);
        events.Enqueue(() => { if (OnText != null) OnText(text); });
      }
      acc.SetLength(0);
    }
  }
}

}
