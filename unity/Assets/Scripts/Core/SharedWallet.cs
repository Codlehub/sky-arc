// Общий zCoin в Unity-версии: порт src/platform/wallet.js и входа в учётную запись облака по коду восстановления.
// Баланс лежит на сервере игры (server/wallet.js → /api/wallet/sync), один на учётную запись облака: купили zCoin
// в одном приложении игры — пополнились и в других, где введён тот же код.
// Учётную запись заводит веб-версия или Android-приложение (первое облачное сохранение); здесь её только подключают кодом.
// При подключении zCoin этого устройства прибавляются к общему счёту (base = 0), дальше — обмен разностью, как в JS:
// устройство шлёт свой баланс и base — баланс сервера после прошлого обмена, сервер прибавляет разность.
// Ключи хранилища те же, что в веб-версии: skyarc2d_cloud (учётная запись), skyarc2d_wallet (base и неподтверждённый обмен).
using System;
using Newtonsoft.Json.Linq;

namespace SkyArc.Core {

// POST JSON. done(code, тело): code 0 — нет связи. Вызывается на главном потоке.
public interface IHttp { void PostJson(string url, string json, Action<int, string> done); }

public sealed class SharedWallet {
  const string KEY_ACC = "skyarc2d_cloud", KEY = "skyarc2d_wallet", CHARS = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
  const int ID_LEN = 10, SECRET_LEN = 14;
  const double GAP = 15, POLL = 60;

  readonly IStorage storage;
  readonly IHttp http;
  readonly string server;
  readonly Func<ProfileData> profile;
  readonly Func<string[]> creds;           // учётная запись облака (Cloud.Creds); null — только запись, подключённая кодом
  public Action<int, string> OnBalance;   // общий баланс изменил zCoin этого устройства: разность и статус сервера
  public string State = "off";             // off | ok | short | clamped | offline | auth | error | sync
  string accId, accSecret;
  JObject st;                              // { acct, base, pend: { op, base, local } }
  bool busy;
  double sinceSync = 1e9, sincePoll;
  double lastSeen = double.NaN;

  public SharedWallet(IStorage storage, IHttp http, string server, Func<ProfileData> profile, Func<string[]> creds = null) {
    this.storage = storage; this.http = http; this.profile = profile; this.creds = creds;
    this.server = (server ?? "").Trim().TrimEnd('/');
    ReadAccount();
    try { st = JObject.Parse(storage.Get(KEY) ?? "null"); } catch (Exception) { st = null; }
  }

  public bool Available { get { return server.Length > 0 && http != null; } }
  public bool Linked { get { Follow(); return accId != null; } }
  // облако завело или сменило запись — счёт у неё
  void Follow() {
    if (creds == null) return;
    var c = creds();
    accId = c != null ? c[0] : null; accSecret = c != null ? c[1] : null;
    if (accId == null) State = "off";
  }
  // Сохранение заменено присланным из облака: его zCoin уже учтены в общем балансе — при следующем обмене берём баланс сервера.
  public void Adopt() { st = null; try { storage.Set(KEY, "null"); } catch (Exception) { } }
  // код подключённой записи без середины — чтобы на экране не светился ключ целиком
  public string CodeHint { get { return accId == null ? "" : accId.Substring(0, 5) + "-…"; } }

  void ReadAccount() {
    accId = accSecret = null;
    try {
      var a = JObject.Parse(storage.Get(KEY_ACC) ?? "null");
      string id = (string)a["id"], secret = (string)a["secret"];
      if (WellFormed(id, ID_LEN) && WellFormed(secret, SECRET_LEN) && (bool?)a["known"] == true) { accId = id; accSecret = secret; }
    } catch (Exception) { /* записи нет */ }
  }
  static bool WellFormed(string s, int n) {
    if (s == null || s.Length != n) return false;
    foreach (char ch in s) if (CHARS.IndexOf(ch) < 0) return false;
    return true;
  }
  // контрольный знак кода — как checkChar в src/platform/cloud.js
  static char CheckChar(string s) {
    int x = 7;
    foreach (char ch in s) x = (x * 31 + CHARS.IndexOf(ch) + 1) % 1021;
    return CHARS[x % 32];
  }
  // Код восстановления (5 групп по 5 знаков) → id и секрет; null — опечатка
  public static string[] ParseCode(string code) {
    var sb = new System.Text.StringBuilder();
    foreach (char c in (code ?? "").ToUpperInvariant()) if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) sb.Append(c);
    string s = sb.ToString();
    if (!WellFormed(s, ID_LEN + SECRET_LEN + 1) || CheckChar(s.Substring(0, s.Length - 1)) != s[s.Length - 1]) return null;
    return new[] { s.Substring(0, ID_LEN), s.Substring(ID_LEN, SECRET_LEN) };
  }

  static string Rid() {
    var r = new Random(Guid.NewGuid().GetHashCode());
    var c = new char[16];
    for (int i = 0; i < c.Length; i++) c[i] = CHARS[r.Next(32)];
    return new string(c);
  }
  void Store() { try { storage.Set(KEY, st == null ? "null" : st.ToString(Newtonsoft.Json.Formatting.None)); } catch (Exception) { /* хранилище недоступно */ } }

  // Подключить общий счёт по коду из веб-версии или Android-приложения. done(ok, текст для игрока).
  public void Link(string code, Action<bool, string> done) {
    var c = ParseCode(code);
    if (c == null) { done(false, I18n.T("Неверный код: проверьте, все ли знаки введены")); return; }
    if (!Available) { done(false, I18n.T("Общий zCoin появится, когда к игре будет подключён сервер")); return; }
    if (busy) { done(false, I18n.T("Подождите, идёт обмен с сервером")); return; }
    var p = profile();
    long local = (long)Math.Max(0, Math.Round(p.Zcoin));
    // zCoin этого устройства прибавляются к общему счёту: base = 0
    var pend = new JObject { ["op"] = Rid(), ["base"] = 0, ["local"] = local };
    busy = true; State = "sync";
    Post(c[0], c[1], pend, (code2, j) => {
      busy = false;
      if (code2 == 403) { State = "auth"; done(false, I18n.T("Счёт с таким кодом не найден: сначала сохраните игру в облако в другом приложении")); return; }
      if (code2 != 200 || j == null || j["balance"] == null) { State = code2 == 0 ? "offline" : "error"; done(false, code2 == 0 ? I18n.T("Нет связи с сервером") : I18n.T("Ошибка сервера")); return; }
      accId = c[0]; accSecret = c[1];
      try { storage.Set(KEY_ACC, new JObject { ["id"] = accId, ["secret"] = accSecret, ["known"] = true, ["at"] = 0 }.ToString(Newtonsoft.Json.Formatting.None)); } catch (Exception) { }
      st = new JObject { ["acct"] = accId, ["base"] = (long)j["balance"], ["pend"] = null };
      Store();
      Apply(j, local);
      done(true, I18n.T("Общий zCoin подключён"));
    });
  }
  public void Unlink() {
    accId = accSecret = null; st = null; State = "off";
    try { storage.Set(KEY_ACC, "null"); storage.Set(KEY, "null"); } catch (Exception) { }
  }

  // Каждый кадр: после изменения zCoin — обмен через GAP, без изменений — раз в POLL.
  public void Tick(double dt) {
    if (!Linked || !Available) return;
    sinceSync += dt; sincePoll += dt;
    var p = profile();
    if (p == null) return;
    bool changed = !double.IsNaN(lastSeen) && p.Zcoin != lastSeen;
    lastSeen = p.Zcoin;
    if (changed && sinceSync > GAP) Sync(true);
    else if (changed) sincePoll = Math.Max(sincePoll, POLL - GAP);   // изменение за паузой — обмен в конце паузы
    else if (sincePoll > POLL) Sync(true);
  }

  public void Sync(bool force, Action<bool> done = null) {
    Action<bool> end = (ok) => { if (done != null) done(ok); };
    if (!Linked || !Available || busy) { end(false); return; }
    if (!force && sinceSync < GAP) { end(false); return; }
    var p = profile();
    if (p == null) { end(false); return; }
    if (st == null || (string)st["acct"] != accId) st = new JObject { ["acct"] = accId, ["base"] = null, ["pend"] = null };
    long local = (long)Math.Max(0, Math.Round(p.Zcoin));
    var pend = st["pend"] as JObject;
    if (pend == null) {
      long baseV = st["base"] != null && st["base"].Type != JTokenType.Null ? (long)st["base"] : local;
      st["pend"] = pend = new JObject { ["op"] = Rid(), ["base"] = baseV, ["local"] = local };
    }
    Store();
    busy = true; sinceSync = 0; sincePoll = 0;
    var sent = pend;
    Post(accId, accSecret, pend, (code, j) => {
      busy = false;
      if (st == null || st["pend"] != sent) { end(false); return; }   // пока шёл запрос, сохранение заменили (Adopt)
      if (code != 200 || j == null || j["balance"] == null) { State = code == 403 ? "auth" : code == 0 ? "offline" : "error"; end(false); return; }
      st["base"] = (long)j["balance"]; st["pend"] = null; Store();
      Apply(j, (long)sent["local"]);
      end(true);
    });
  }

  // Ответ сервера: свой баланс = общий + то, что изменилось на устройстве за время запроса.
  void Apply(JObject j, long sentLocal) {
    var p = profile();
    long was = (long)Math.Round(p.Zcoin), moved = was - sentLocal, now = Math.Max(0, (long)j["balance"] + moved);
    string status = (string)j["status"] ?? "ok";
    State = status == "short" || status == "clamped" ? status : "ok";
    if (now != was) { p.Zcoin = now; lastSeen = now; if (OnBalance != null) OnBalance((int)(now - was), status); }
  }

  void Post(string id, string secret, JObject pend, Action<int, JObject> done) {
    var body = new JObject { ["id"] = id, ["secret"] = secret, ["op"] = pend["op"], ["base"] = pend["base"], ["local"] = pend["local"] };
    http.PostJson(server + "/api/wallet/sync", body.ToString(Newtonsoft.Json.Formatting.None), (code, text) => {
      JObject j = null;
      try { j = string.IsNullOrEmpty(text) ? null : JObject.Parse(text); } catch (Exception) { }
      done(code, j);
    });
  }
}

}
