// Аналитика и отчёты о сбоях: порт src/platform/telemetry.js. События копятся и уходят на сервер игры пачками (POST /api/events).
// Личных данных нет: случайный номер установки, версия игры, платформа, язык. Выключено или нет адреса — ничего не копится.
// optIn (игра для детей): включает сам игрок в настройках.
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkyArc.Core {

public sealed class Telemetry {
  const string KEY = "skyarc2d_tm", QKEY = "skyarc2d_tmq";
  const int BATCH = 50, MAX_ERRORS = 20, MAX_QUEUE = 200;
  const double BATCH_SEC = 30, IDLE_GAP = 30 * 60000;

  readonly IStorage storage;
  readonly IHttp http;
  readonly string server, app, plat;
  readonly bool enabled, optIn;
  public Func<bool> Online = () => true;
  public string Env = "";                       // «Android 14» — без модели устройства
  string id; bool off;
  List<JObject> queue = new List<JObject>();
  List<JObject> flying = new List<JObject>();
  string sid = "";
  double timer, activeMs, shownAt, hiddenAt;
  int fails, skip, errCount;
  bool running;
  readonly HashSet<string> errSeen = new HashSet<string>();

  public Telemetry(IStorage storage, IHttp http, string server, bool enabled, bool optIn, string app, string plat) {
    this.storage = storage; this.http = http; this.server = (server ?? "").Trim().TrimEnd('/');
    this.enabled = enabled; this.optIn = optIn; this.app = Cut(app ?? "", 24); this.plat = Cut(plat ?? "", 16);
    try { var m = JObject.Parse(storage.Get(KEY) ?? "null"); id = (string)m["id"]; off = (bool?)m["off"] == true; } catch (Exception) { off = optIn; }
    if (string.IsNullOrEmpty(id)) off = off || optIn;
    if (On) Run(); else if (!string.IsNullOrEmpty(storage.Get(QKEY))) Write(QKEY, null);   // выключено — прежняя очередь не хранится
  }

  public bool Available { get { return enabled && server.Length > 0 && http != null; } }
  public bool On { get { return Available && !off; } }
  public int Queued { get { return queue.Count; } }

  static string Cut(string s, int n) { return s.Length > n ? s.Substring(0, n) : s; }
  static string Hex(int n) {
    var b = new byte[n];
    using (var r = System.Security.Cryptography.RandomNumberGenerator.Create()) r.GetBytes(b);
    return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant();
  }
  void Write(string k, string v) { try { storage.Set(k, v ?? ""); } catch (Exception) { /* хранилище недоступно */ } }
  void WriteMe() { Write(KEY, new JObject { ["id"] = id, ["off"] = off }.ToString(Formatting.None)); }
  void WriteQueue() { var a = new JArray(); foreach (var e in queue) a.Add(e); Write(QKEY, a.ToString(Formatting.None)); }
  // пути к файлам и адреса страниц в отчёт не попадают
  static string Scrub(string s) { return Regex.Replace(Regex.Replace(s ?? "", @"(?:file|https?|jar)://[^\s)]+", "…"), @"(?:[A-Za-z]:)?[\\/][^\s:()]*[\\/]([^\s\\/:()]+)", "$1"); }

  void Run() {
    running = true;
    if (string.IsNullOrEmpty(id)) { id = Hex(16); WriteMe(); }
    queue.Clear();
    try { foreach (var t in JArray.Parse(storage.Get(QKEY) ?? "[]")) if (t is JObject && t["n"] != null) queue.Add((JObject)t); } catch (Exception) { }
    NewSession();
  }
  void NewSession() { sid = Hex(8); activeMs = 0; shownAt = U.NowMs(); errSeen.Clear(); errCount = 0; Event("session_start", null); }

  void Add(string name, JObject props) {
    queue.Add(new JObject { ["t"] = J.Val(U.NowMs()), ["n"] = name, ["p"] = props ?? new JObject(), ["s"] = sid });
    while (queue.Count > MAX_QUEUE) { int i = queue.FindIndex((e) => !flying.Contains(e)); if (i < 0) break; queue.RemoveAt(i); }
    WriteQueue();
  }
  // Событие игры: имя латиницей, поля — числа, да/нет и короткие строки.
  public void Event(string name, JObject props) {
    if (!On) return;
    if (props != null) foreach (var kv in new JObject(props)) if (kv.Value.Type == JTokenType.String) props[kv.Key] = Cut((string)kv.Value, kv.Key == "stack" ? 1500 : 200);
    Add(name, props);
  }
  // Сбой: одинаковые за запуск отправляются один раз, всего не больше 20 разных.
  public void Error(string msg, string stack, string src) {
    if (!On || errCount >= MAX_ERRORS) return;
    msg = Cut(Scrub(msg), 200); stack = Cut(Scrub(stack), 1500);
    string[] lines = stack.Split('\n');
    if (!errSeen.Add(msg + "|" + lines[0])) return;
    errCount++;
    Add("error", new JObject { ["msg"] = msg, ["stack"] = stack, ["src"] = src ?? "manual", ["env"] = Env });
  }

  public void Tick(double dt) {
    if (!running) return;
    timer += dt;
    if (timer >= BATCH_SEC) { timer = 0; Flush(); }
  }
  public void Flush() {
    if (!On || flying.Count > 0 || queue.Count == 0 || !Online()) return;
    if (skip > 0) { skip--; return; }          // после неудач — реже
    Send();
  }
  void Send() {
    flying = queue.GetRange(0, Math.Min(BATCH, queue.Count));
    var ev = new JArray(); foreach (var e in flying) ev.Add(e);
    var body = new JObject { ["v"] = 1, ["id"] = id, ["sid"] = sid, ["app"] = app, ["plat"] = plat, ["lang"] = I18n.Lang ?? "", ["sent"] = J.Val(U.NowMs()), ["ev"] = ev };
    var part = flying;
    http.PostJson(server + "/api/events", body.ToString(Formatting.None), (code, text) => {
      // 4xx (кроме 429) — пачку сервер не примет и при повторе: не держим её
      if (code == 200 || (code >= 400 && code < 500 && code != 429)) { queue.RemoveAll((e) => part.Contains(e)); if (running) WriteQueue(); fails = 0; }
      else { fails++; skip = Math.Min(8, fails); }
      flying = new List<JObject>();
    });
  }
  // свернули игру / вернулись
  public void Hide() {
    if (shownAt <= 0) return;
    activeMs += U.NowMs() - shownAt; shownAt = 0; hiddenAt = U.NowMs();
    Event("session_end", new JObject { ["dur"] = Math.Round(activeMs / 1000) });
    if (On && Online() && flying.Count == 0 && queue.Count > 0) Send();
  }
  public void Show() {
    if (shownAt > 0) return;
    if (hiddenAt > 0 && U.NowMs() - hiddenAt > IDLE_GAP && On) NewSession();
    shownAt = U.NowMs();
  }
  // Выбор игрока; выключение стирает неотправленные события.
  public void SetEnabled(bool v) {
    bool was = On;
    off = !v; if (string.IsNullOrEmpty(id)) id = Hex(16);
    WriteMe();
    if (On && !was) Run();
    else if (!On && was) { running = false; queue.Clear(); flying = new List<JObject>(); Write(QKEY, null); }
  }
}

}
