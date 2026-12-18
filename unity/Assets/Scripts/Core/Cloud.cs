// Облачное сохранение: порт src/platform/cloud.js. Те же ключи хранилища, адреса сервера и код восстановления, поэтому
// запись можно открыть и в веб-версии, и здесь. Учётная запись анонимная: id и секрет создаются на устройстве.
// Вместо Promise — обратные вызовы на главном потоке, вместо таймера — Tick. Без адреса сервера ничего не делает.
using System;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SkyArc.Core {

// Сохранение, лежащее на сервере.
public sealed class CloudRemote { public string Save; public double LastSaveAt; public bool Applied; }

public sealed class Cloud {
  const string KEY = "skyarc2d_cloud", CHARS = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
  const int ID_LEN = 10, SECRET_LEN = 14, MAX_SAVE = 500 * 1024;

  sealed class Acc { public string Id, Secret; public bool Known; public double At; public JToken Prev; }

  readonly IStorage storage;
  readonly IHttp http;
  readonly string server;
  readonly Func<ProfileData> getSave;       // текущее сохранение; null — ещё нет
  public Action<string> ApplySave;          // заменить локальное сохранение присланным (JSON) и перезапустить игру
  public Func<bool> Online = () => true;    // есть ли сеть (платформа)
  public Action OnChange;
  public double Gap = 60;                   // не чаще одной отправки за столько секунд

  Acc acc;
  bool usable, busy;
  string state = "idle", error = "";
  double sinceTry = 1e9;
  bool pushLater;
  public double LastSyncAt { get; private set; }
  public double RemoteAt { get; private set; }

  public Cloud(IStorage storage, IHttp http, string server, Func<ProfileData> getSave) {
    this.storage = storage; this.http = http; this.getSave = getSave;
    this.server = (server ?? "").Trim().TrimEnd('/');
    if (this.server.Length > 0) Account();
  }

  // ---------- учётная запись ----------
  static readonly System.Security.Cryptography.RandomNumberGenerator Rng = System.Security.Cryptography.RandomNumberGenerator.Create();
  static string Rnd(int n) {
    var b = new byte[n]; Rng.GetBytes(b);
    var c = new char[n];
    for (int i = 0; i < n; i++) c[i] = CHARS[b[i] & 31];
    return new string(c);
  }
  public static bool WellFormed(string s, int n) {
    if (s == null || s.Length != n) return false;
    foreach (char ch in s) if (CHARS.IndexOf(ch) < 0) return false;
    return true;
  }
  static char CheckChar(string s) {
    int x = 7;
    foreach (char ch in s) x = (x * 31 + CHARS.IndexOf(ch) + 1) % 1021;
    return CHARS[x % 32];
  }
  Acc ReadAcc() {
    try {
      var a = JObject.Parse(storage.Get(KEY) ?? "null");
      string id = (string)a["id"], secret = (string)a["secret"];
      if (!WellFormed(id, ID_LEN) || !WellFormed(secret, SECRET_LEN)) return null;
      return new Acc { Id = id, Secret = secret, Known = (bool?)a["known"] == true, At = (double?)a["at"] ?? 0, Prev = a["prev"] };
    } catch (Exception) { return null; }
  }
  bool Store() {
    try {
      var o = new JObject { ["id"] = acc.Id, ["secret"] = acc.Secret, ["known"] = acc.Known, ["at"] = J.Val(acc.At) };
      if (acc.Prev != null && acc.Prev.Type == JTokenType.Object) o["prev"] = acc.Prev;
      string s = o.ToString(Formatting.None);
      storage.Set(KEY, s);
      return storage.Get(KEY) == s;
    } catch (Exception) { return false; }
  }
  // Запись создаётся при первой надобности. Хранилище не держит данные — облако выключено.
  Acc Account() {
    if (acc != null) return acc;
    acc = ReadAcc();
    if (acc == null) { acc = new Acc { Id = Rnd(ID_LEN), Secret = Rnd(SECRET_LEN) }; if (!Store()) acc = null; }
    usable = acc != null;
    return acc;
  }
  JToken PrevOf() { return acc.Known ? new JObject { ["id"] = acc.Id, ["secret"] = acc.Secret } : acc.Prev; }
  void NewAcc(JToken prev) { acc = new Acc { Id = Rnd(ID_LEN), Secret = Rnd(SECRET_LEN), Prev = prev }; RemoteAt = 0; sinceTry = 1e9; Store(); }

  bool Ready { get { return server.Length > 0 && http != null && Account() != null; } }
  public bool Enabled { get { return server.Length > 0 && http != null && usable; } }
  public string State { get { return Enabled ? state : "off"; } }
  public bool HasAccount { get { return Enabled && acc.Known; } }
  // Код восстановления; "" — в облаке ещё нет ни одного сохранения
  public string RecoveryCode { get {
    if (!Ready || !acc.Known) return "";
    string s = acc.Id + acc.Secret; s += CheckChar(s);
    return s.Substring(0, 5) + "-" + s.Substring(5, 5) + "-" + s.Substring(10, 5) + "-" + s.Substring(15, 5) + "-" + s.Substring(20, 5);
  } }
  // id и секрет записи, о которой сервер знает; null — не знает
  public string[] Creds() { return Ready && acc.Known ? new[] { acc.Id, acc.Secret } : null; }
  public string[] DeviceCreds() { return Account() != null ? new[] { acc.Id, acc.Secret } : null; }
  public string AccountId { get { return Account() != null ? acc.Id : ""; } }

  public string Text { get {
    switch (State) {
      case "off": return I18n.T("Облачное сохранение недоступно");
      case "sync": return I18n.T("Синхронизация…");
      case "offline": return I18n.T("Нет связи с сервером");
      case "conflict": return I18n.T("В облаке более новое сохранение");
      case "error": return error == "too_big" ? I18n.T("Сохранение слишком большое для облака") : error == "auth" ? I18n.T("Сервер не принял ключ устройства") : error == "rate" ? I18n.T("Слишком много запросов. Подождите минуту.") : I18n.T("Ошибка сервера");
    }
    return acc != null && acc.Known ? I18n.T("Сохранено в облаке") : I18n.T("Ещё не сохранено в облаке");
  } }
  void Set(string st, string err = "") {
    state = st; error = err;
    if (st == "ok") LastSyncAt = U.NowMs();
    if (OnChange != null) OnChange();
  }
  static string ErrOf(int code) { return code == 0 ? "offline" : code == 403 ? "auth" : code == 413 ? "too_big" : code == 429 ? "rate" : "server"; }
  void Fail(int code) { if (code == 0) Set("offline"); else Set("error", ErrOf(code)); }

  // ---------- запросы ----------
  // Запрос к серверу игры от имени облака. done(0, null) — нет связи или облако выключено.
  public void Request(string path, JObject body, Action<int, JObject> done) {
    if (server.Length == 0 || http == null) { done(0, null); return; }
    http.PostJson(server + path, body.ToString(Formatting.None), (code, text) => {
      JObject j = null;
      try { j = string.IsNullOrEmpty(text) ? null : JObject.Parse(text); } catch (Exception) { }
      done(code, j ?? new JObject());
    });
  }
  static JObject Body(string id, string secret) { return new JObject { ["id"] = id, ["secret"] = secret }; }

  // Отложенная отправка в конце паузы.
  public void Tick(double dt) {
    sinceTry += dt;
    if (pushLater && sinceTry >= Gap) { pushLater = false; Push(false, null); }
  }

  // Отправить сохранение; force — сразу (сворачивают игру, нажали «Сохранить сейчас»).
  public void Push(bool force, Action<bool> done) {
    Action<bool> end = (ok) => { if (done != null) done(ok); };
    if (!Ready || busy) { end(false); return; }
    if (!force && sinceTry < Gap) { pushLater = true; end(false); return; }
    var p = getSave();
    double at = p != null ? p.LastSaveAt : 0;
    if (at <= 0 || at == acc.At) { end(false); return; }                 // с прошлой отправки игра не сохранялась
    if (at < acc.At) { RemoteAt = acc.At; if (state != "conflict") Set("conflict"); end(false); return; }
    if (!Online()) { Set("offline"); end(false); return; }
    string text = p.ToJson(); var who = acc;
    if (text.Length > MAX_SAVE) { Set("error", "too_big"); end(false); return; }
    sinceTry = 0; pushLater = false; busy = true;
    Set("sync");
    var b = Body(who.Id, who.Secret); b["lastSaveAt"] = J.Val(at); b["save"] = text;
    Request("/api/cloud/save", b, (code, j) => {
      busy = false;
      if (who != acc) { end(false); return; }                             // пока шёл запрос, подключили другую запись
      string s = (string)j["status"];
      if (code == 200 && s == "saved") { acc.Known = true; acc.At = at; Store(); Set("ok"); end(true); return; }
      if (code == 200 && s == "older") { acc.Known = true; RemoteAt = (double?)j["lastSaveAt"] ?? 0; Store(); Set("conflict"); end(false); return; }
      if (code == 403 && !acc.Known) NewAcc(acc.Prev);                     // id случайно совпал с чужой записью
      Fail(code); end(false);
    });
  }

  // Заменить локальное сохранение присланным: r — то, что вернул Pull.
  public bool Apply(CloudRemote r) {
    if (r == null || string.IsNullOrEmpty(r.Save) || ApplySave == null) return false;
    if (acc != null) { acc.At = r.LastSaveAt > 0 ? r.LastSaveAt : acc.At; Store(); }   // до ApplySave: он перезапускает игру
    Set("ok");
    try { ApplySave(r.Save); return true; } catch (Exception e) { U.Warn("cloud: applySave " + e); return false; }
  }
  static bool IsSave(string s) { try { JObject.Parse(s); return true; } catch (Exception) { return false; } }

  // Нет ли на сервере сохранения новее локального; null — нет.
  public void Pull(Action<CloudRemote> done) {
    if (!Ready || !acc.Known) { done(null); return; }
    if (!Online()) { Set("offline"); done(null); return; }
    var who = acc; var p = getSave();
    var b = Body(who.Id, who.Secret); b["since"] = J.Val(p != null ? p.LastSaveAt : 0);
    Request("/api/cloud/load", b, (code, j) => {
      if (who != acc) { done(null); return; }
      if (code != 200) { Fail(code); done(null); return; }
      if ((string)j["status"] != "ok") { RemoteAt = 0; Set("ok"); done(null); return; }
      string save = (string)j["save"];
      if (!IsSave(save)) { Set("error", "bad_save"); done(null); return; }
      RemoteAt = (double?)j["lastSaveAt"] ?? 0;
      Set("conflict");
      done(new CloudRemote { Save = save, LastSaveAt = RemoteAt });
    });
  }

  // Подключить устройство к записи по коду и взять её сохранение. done(ok, текст для игрока).
  public void Restore(string code, Action<bool, string> done) {
    var c = SharedWallet.ParseCode(code);
    if (c == null) { done(false, I18n.T("Неверный код восстановления: проверьте, все ли знаки введены")); return; }
    if (!Ready) { done(false, I18n.T("Облачное сохранение недоступно")); return; }
    if (!Online()) { done(false, I18n.T("Нет связи с сервером")); return; }
    var b = Body(c[0], c[1]); b["since"] = 0;
    Request("/api/cloud/load", b, (st, j) => {
      string save = (string)j["save"];
      if (st != 200 || (string)j["status"] != "ok" || !IsSave(save)) {
        done(false, st == 0 ? I18n.T("Нет связи с сервером") : st == 403 ? I18n.T("Сохранение с таким кодом не найдено") : st == 429 ? I18n.T("Слишком много запросов. Подождите минуту.") : I18n.T("Ошибка сервера"));
        return;
      }
      var prev = acc.Known && acc.Id != c[0] ? PrevOf() : acc.Prev;
      acc = new Acc { Id = c[0], Secret = c[1], Known = true, At = (double?)j["lastSaveAt"] ?? 0, Prev = prev };
      Store(); RemoteAt = 0; Set("ok");
      if (ApplySave != null) ApplySave(save);
      done(true, I18n.T("Сохранение восстановлено"));
    });
  }

  // Перейти на запись, которую сервер выдал при входе через Google. done(ok, switched, applied).
  public void UseAccount(string id, string secret, Action<bool, bool, bool> done) {
    if (!WellFormed(id, ID_LEN) || !WellFormed(secret, SECRET_LEN) || !Ready) { done(false, false, false); return; }
    if (acc.Id == id && acc.Secret == secret) { done(true, false, false); return; }
    var who = acc = new Acc { Id = id, Secret = secret, Prev = PrevOf() };
    Store(); RemoteAt = 0; sinceTry = 1e9;
    var b = Body(id, secret); b["since"] = 0;
    Request("/api/cloud/load", b, (code, j) => {
      if (who != acc) { done(false, true, false); return; }
      string save = (string)j["save"];
      if (code == 0) { Set("offline"); done(true, true, false); return; }
      if (code != 200 || (string)j["status"] != "ok") { Set("idle"); done(true, true, false); return; }   // в облаке пусто
      if (!IsSave(save)) { Set("error", "bad_save"); done(true, true, false); return; }
      acc.Known = true; acc.At = (double?)j["lastSaveAt"] ?? 0; Store(); Set("ok");
      if (ApplySave != null) ApplySave(save);
      done(true, true, true);
    });
  }
  // Новая гостевая запись (выход из аккаунта Google).
  public bool NewGuest() {
    if (Account() == null) return false;
    NewAcc(PrevOf()); Set("idle");
    return true;
  }
  // Удалить запись на сервере: сохранение, общий zCoin, UID, привязку к Google. done(ok, текст ошибки).
  public void RemoveAccount(Action<bool, string> done) {
    if (busy) { done(false, I18n.T("Подождите, идёт обмен с сервером")); return; }   // отправка, идущая сейчас, завела бы запись заново
    var c = Creds();
    if (c == null) { if (Account() != null) { NewAcc(null); Set("idle"); } done(true, ""); return; }
    busy = true;
    Request("/api/cloud/delete", Body(c[0], c[1]), (code, j) => {
      busy = false;
      if (code == 200) { NewAcc(null); Set("idle"); done(true, ""); }
      else done(false, code == 0 ? I18n.T("Нет связи с сервером") : code == 429 ? I18n.T("Слишком много запросов. Подождите минуту.") : I18n.T("Сервер не удалил аккаунт. Попробуйте позже."));
    });
  }
  // UID игрока и одноразовый код для сайта пополнения. done(код ответа, uid, код).
  public void LinkCode(Action<int, string, string> done) {
    Action ask = () => {
      var c = Creds();
      if (c == null) { done(0, null, null); return; }
      Request("/api/link/code", Body(c[0], c[1]), (code, j) => done(code, (string)j["uid"], (string)j["code"]));
    };
    if (Creds() != null) ask(); else Push(true, (ok) => ask());            // у новичка первое сохранение — сразу
  }
}

// ---------- вход: Google или гость (порт src/platform/auth.js) ----------
// Окно выбора аккаунта Google — у платформы; ответ — ID-токен или ошибка ("cancel" | "native").
public interface IGoogleSignIn {
  void SignIn(string webClientId, Action<string, string> done);
  void SignOut();
}

public sealed class Auth {
  const string KEY = "skyarc2d_auth";
  readonly IStorage storage;
  readonly Cloud cloud;
  readonly SharedWallet wallet;
  readonly IGoogleSignIn google;
  readonly string clientId;
  public Action OnSignOut;       // обнулить zCoin устройства: они остались на счёте аккаунта
  string mode, email = "", name = "";
  public bool Busy { get; private set; }

  public Auth(IStorage storage, Cloud cloud, SharedWallet wallet, IGoogleSignIn google, string clientId) {
    this.storage = storage; this.cloud = cloud; this.wallet = wallet; this.google = google; this.clientId = (clientId ?? "").Trim();
    try {
      var s = JObject.Parse(storage.Get(KEY) ?? "null");
      string m = (string)s["mode"];
      if (m == "guest" || m == "google") { mode = m; email = (string)s["email"] ?? ""; name = (string)s["name"] ?? ""; }
    } catch (Exception) { /* ещё не выбирали */ }
  }
  void Write() {
    var o = new JObject { ["mode"] = mode };
    if (mode == "google") { o["email"] = email; o["name"] = name; }
    try { storage.Set(KEY, o.ToString(Formatting.None)); } catch (Exception) { /* спросят снова */ }
  }
  public bool Available { get { return google != null && clientId.Length > 0 && cloud.Enabled; } }
  public bool Chosen { get { return mode != null; } }
  public bool Google { get { return mode == "google"; } }
  public string Who { get { return Google ? (email.Length > 0 ? email : name) : ""; } }
  public void Guest() { mode = "guest"; email = name = ""; Write(); }

  // Окно Google → сервер → запись аккаунта. done(ok, текст, applied): applied — сохранение с сервера применено, игра перезапускается.
  public void SignIn(Action<bool, string, bool> done) {
    if (!Available || Busy) { done(false, I18n.T("Вход через Google пока недоступен"), false); return; }
    Busy = true;
    google.SignIn(clientId, (token, err) => {
      if (string.IsNullOrEmpty(token)) { Busy = false; done(false, err == "cancel" ? I18n.T("Вход отменён") : I18n.T("Не удалось войти через Google"), false); return; }
      Finish(token, (ok, text, applied) => { Busy = false; done(ok, text, applied); });
    });
  }
  public void Finish(string idToken, Action<bool, string, bool> done) {
    bool had = cloud.Creds() != null;      // у устройства уже есть запись на сервере: её zCoin лежат на её счёте
    var body = new JObject { ["idToken"] = idToken };
    var dc = cloud.DeviceCreds();
    if (dc != null) { body["id"] = dc[0]; body["secret"] = dc[1]; }
    cloud.Request("/api/auth/google", body, (code, j) => {
      string id = (string)j["id"], secret = (string)j["secret"];
      if (code != 200 || string.IsNullOrEmpty(id)) {
        done(false, code == 0 ? I18n.T("Нет связи с сервером") : code == 401 ? I18n.T("Google не подтвердил вход. Попробуйте ещё раз.") : code == 503 ? I18n.T("Вход через Google пока недоступен") : I18n.T("Не удалось войти через Google"), false);
        return;
      }
      mode = "google"; email = (string)j["email"] ?? ""; name = (string)j["name"] ?? "";
      Write();
      cloud.UseAccount(id, secret, (ok, switched, applied) => {
        if (had && switched && !applied && OnSignOut != null) OnSignOut();   // другая запись без сохранения: zCoin прежней не копируются
        if (!applied) cloud.Push(true, null);                                // гостевой прогресс — сразу в облако аккаунта
        done(true, I18n.T("Вы вошли через Google"), applied);
      });
    });
  }
  // Выйти: сначала обмен zCoin с сервером — без связи выйти нельзя, чтобы не потерять ещё не отправленные.
  public void SignOut(Action<bool, string> done) {
    Action leave = () => cloud.Push(true, (x) => {
      if (google != null) google.SignOut();
      cloud.NewGuest(); Guest();
      if (OnSignOut != null) OnSignOut();
      done(true, "");
    });
    if (cloud.Creds() == null) { leave(); return; }
    wallet.Sync(true, (ok) => { if (ok) leave(); else done(false, I18n.T("Нет связи с сервером")); });
  }
  // Удалить аккаунт игры. Аккаунт Google остаётся у игрока — удаляется привязка.
  public void Remove(Action<bool, string> done) {
    cloud.RemoveAccount((ok, text) => {
      if (!ok) { done(false, text); return; }
      if (google != null && Google) google.SignOut();
      if (Google) Guest();
      if (OnSignOut != null) OnSignOut();
      done(true, "");
    });
  }
}

}
