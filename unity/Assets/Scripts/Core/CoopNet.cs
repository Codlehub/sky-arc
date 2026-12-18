// Сеть кооператива и рекордов (порт src/platform/net.js): комнаты (WebSocket к server/coop_server.js) и таблицы рекордов (HTTP).
// Сервер только пересылает сообщения: мир считает хозяин комнаты (CoopSession), гости присылают ввод и рисуют снимки.
// Сокет и HTTP подменяются: в Unity — UnityWebSocket и UnityNetHttp, в тестах — очереди в памяти или настоящий сервер.
using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkyArc.Core {

// Веб-сокет с текстовыми сообщениями. События приходят только внутри Pump (на потоке, который его вызвал).
public interface IWebSocket {
  Action OnOpen { get; set; }
  Action OnClose { get; set; }          // закрыт или не открылся; больше событий не будет
  Action<string> OnText { get; set; }
  bool IsOpen { get; }
  void Connect(string url);
  void Send(string text);
  void Close();
  void Pump();
}

// GET: done(код, тело); код 0 — нет связи. Вызывается на главном потоке.
public interface IHttpGet { void GetText(string url, Action<int, string> done); }

// Строка таблицы рекордов. Pct — прибавка к награде испытания недели.
public sealed partial class ScoreRow { public string Name, Hero; public double Time, Pct; }

public sealed class CoopNet : ICoopTransport {
  public const string DEFAULT_URL = "http://localhost:8790";
  const double CONNECT_TIMEOUT = 6;

  // Отправка рекордов из ядра (Dungeon): null — сети нет (тесты, проверки паритета).
  public static CoopNet Active;

  readonly GameData D;
  readonly Func<ProfileData> profile;
  readonly Func<IWebSocket> newSocket;
  readonly IHttp post;
  readonly IHttpGet get;
  IWebSocket ws, pending;
  double pendingT;
  Action pendingDone, pendingFail;
  int me;
  string code;
  bool host;

  public Action<string, int, bool, List<CoopPlayer>> OnJoined;   // код, номер игрока, хозяин, игроки
  public Action<List<CoopPlayer>, int?> OnPlayers;               // игроки, кто вышел
  public Action<int, JObject> OnMsg;
  public Action<string> OnClosed;                                // причина: host_left | disconnect
  public Action<string> OnError;                                 // no_room | full | started | busy

  public CoopNet(GameData data, Func<ProfileData> profile, Func<IWebSocket> newSocket, IHttp post, IHttpGet get) {
    D = data; this.profile = profile; this.newSocket = newSocket; this.post = post; this.get = get;
  }

  public int Me { get { return me; } }
  public string Room { get { return code; } }
  public bool IsHost { get { return host; } }
  public bool Online { get { return ws != null && ws.IsOpen; } }
  public bool Connecting { get { return pending != null; } }

  // адрес сервера: настройка игрока (окно «Кооператив», settings.netUrl), иначе systems.json → net.url
  public string Base() {
    string s = null;
    var pr = profile != null ? profile() : null;
    var t = pr != null && pr.Settings.Extra != null ? pr.Settings.Extra["netUrl"] : null;
    if (t != null && t.Type == JTokenType.String) s = (string)t;
    if (string.IsNullOrEmpty(s)) s = D.Sys.Net != null ? D.Sys.Net.Url : null;
    if (string.IsNullOrEmpty(s)) s = DEFAULT_URL;
    return s.Trim().TrimEnd('/');
  }
  public void SetBase(string url) {
    var st = profile().Settings;
    if (st.Extra == null) st.Extra = new JObject();
    st.Extra["netUrl"] = (url ?? "").Trim();
  }
  public string WsUrl() {
    string b = Base();
    return (b.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? "ws" + b.Substring(4) : b) + "/ws";
  }

  // ---------- комната ----------
  void Connect(Action done, Action fail) {
    if (Online) { done(); return; }
    DropPending();
    IWebSocket sock = null;
    try {
      sock = newSocket();
      pending = sock; pendingT = CONNECT_TIMEOUT; pendingDone = done; pendingFail = fail;
      sock.OnOpen = () => { if (pending != sock) return; var d = pendingDone; pending = null; ws = sock; d(); };
      sock.OnClose = () => {
        if (pending == sock) { var f = pendingFail; pending = null; if (f != null) f(); return; }
        if (ws != sock) return;
        bool was = code != null;
        ws = null; code = null; me = 0;
        if (was && OnClosed != null) OnClosed("disconnect");
      };
      sock.OnText = (s) => { if (ws == sock) Recv(s); };
      sock.Connect(WsUrl());
    } catch (Exception e) {   // неверный адрес
      U.Warn("сеть: " + e.Message);
      if (pending == sock) pending = null;
      if (fail != null) fail();
    }
  }
  void DropPending() { var p = pending; pending = null; if (p != null) p.Close(); }

  void Recv(string text) {
    JObject d;
    try { d = DataLoader.ParseObj(text); } catch (Exception) { return; }
    switch (Str(d["t"])) {
      case "joined": me = Int(d["pid"]); code = Str(d["code"]); host = Flag(d["host"]); if (OnJoined != null) OnJoined(code, me, host, PlayersOf(d["players"])); break;
      case "players": { int? left = null; if (d["left"] != null && d["left"].Type == JTokenType.Integer) left = Int(d["left"]); if (OnPlayers != null) OnPlayers(PlayersOf(d["players"]), left); break; }
      case "msg": if (OnMsg != null) OnMsg(Int(d["from"]), d["d"] as JObject); break;
      case "closed": code = null; if (OnClosed != null) OnClosed(Str(d["reason"])); break;
      case "error": if (OnError != null) OnError(Str(d["msg"])); break;
    }
  }
  static string Str(JToken t) { return t != null && t.Type == JTokenType.String ? (string)t : null; }
  static bool Flag(JToken t) { return t != null && t.Type == JTokenType.Boolean && (bool)t; }
  static double Num(JToken t) { return t != null && (t.Type == JTokenType.Integer || t.Type == JTokenType.Float) ? (double)t : 0; }
  static int Int(JToken t) { double v = Num(t); return v >= int.MinValue && v <= int.MaxValue ? (int)v : 0; }
  static List<CoopPlayer> PlayersOf(JToken t) {
    var l = new List<CoopPlayer>(); var a = t as JArray;
    if (a != null) foreach (var x in a) { var o = x as JObject; if (o != null) l.Add(new CoopPlayer { Pid = Int(o["pid"]), Name = Str(o["name"]), Host = Flag(o["host"]) }); }
    return l;
  }

  void Raw(JObject o) { if (Online) ws.Send(o.ToString(Formatting.None)); }
  public void Create(string name, Action fail) { Connect(() => Raw(new JObject { ["t"] = "create", ["name"] = name }), fail); }
  public void Join(string roomCode, string name, Action fail) { Connect(() => Raw(new JObject { ["t"] = "join", ["code"] = (roomCode ?? "").ToUpperInvariant().Trim(), ["name"] = name }), fail); }
  public void Leave() { Raw(new JObject { ["t"] = "leave" }); code = null; me = 0; }
  // транспорт для CoopSession
  public void Send(string to, JObject d) { Raw(new JObject { ["t"] = "to", ["to"] = to, ["d"] = d }); }
  public void Lock(bool on) { Raw(new JObject { ["t"] = "lock", ["on"] = on }); }

  // Каждый кадр: события сокета и тайм-аут подключения.
  public void Tick(double dt) {
    if (pending != null) {
      pending.Pump();
      if (pending != null && (pendingT -= dt) <= 0) { var f = pendingFail; DropPending(); if (f != null) f(); }
    }
    if (ws != null) ws.Pump();
  }
  // Закрыть соединение без сообщений игре (выход из приложения, смена языка).
  public void Dispose() {
    DropPending();
    var s = ws; ws = null; code = null; me = 0;
    if (s != null) s.Close();
    if (Active == this) Active = null;
  }

  // ---------- таблицы рекордов ----------
  // done(null) — нет связи с сервером
  public void Top(string board, string key, int n, Action<List<ScoreRow>> done) {
    if (get == null) { done(null); return; }
    get.GetText(Base() + "/api/top?board=" + Uri.EscapeDataString(board) + "&key=" + Uri.EscapeDataString(key) + "&n=" + U.Str(n), (c, text) => {
      List<ScoreRow> l = null;
      try {
        if (c != 0) {
          l = new List<ScoreRow>();
          var a = DataLoader.ParseObj(text ?? "")["top"] as JArray;
          if (a != null) foreach (var x in a) { var o = x as JObject; if (o != null) l.Add(new ScoreRow { Name = Str(o["name"]) ?? "", Hero = Str(o["hero"]) ?? "", Time = Num(o["time"]), Pct = Num(o["pct"]) }); }
        }
      } catch (Exception) { l = null; }
      done(l);
    });
  }
  public void Submit(string board, string key, ScoreRow row) {
    if (post == null) return;
    var o = new JObject { ["board"] = board, ["key"] = key, ["name"] = row.Name, ["hero"] = row.Hero, ["time"] = J.Val(row.Time) };
    if (board == "weekly") o["pct"] = J.Val(row.Pct);
    post.PostJson(Base() + "/api/score", o.ToString(Formatting.None), (c, text) => { });
  }
}

}
