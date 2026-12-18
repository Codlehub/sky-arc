// Общий zCoin: баланс лежит на сервере (server/wallet.js → /api/wallet/sync), один на учётную запись облака (SA.Cloud).
// Все приложения игры, вошедшие под одной записью (веб-версия, Android-обёртка, Unity-версия), видят одни и те же zCoin:
// купили в одном — пополнилось и в другом.
// Игра по-прежнему сама тратит и начисляет profile.zcoin. Модуль после изменений (не чаще GAP) и раз в POLL отправляет
// свой баланс и base — баланс сервера после прошлого обмена; сервер прибавляет разность и возвращает общий баланс.
// Состояние (base и неподтверждённый обмен) — в хранилище отдельно от сохранения, ключ skyarc2d_wallet, по учётной записи.
// Без сервера, без учётной записи в облаке или без сети модуль ничего не делает и исключений не бросает.
SA.Wallet = (function () {
  const KEY = 'skyarc2d_wallet', GAP = 15000, POLL = 60000, CHARS = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
  let cfg = null, st = null, busy = null, timer = 0, poll = 0, lastAt = 0, state = 'off';

  function rid() {
    const a = new Uint8Array(16), c = typeof crypto !== 'undefined' ? crypto : null;
    if (c && c.getRandomValues) c.getRandomValues(a); else for (let i = 0; i < 16; i++) a[i] = Math.floor(Math.random() * 256);
    let s = '';
    for (let i = 0; i < 16; i++) s += CHARS[a[i] & 31];
    return s;
  }
  function load() { try { return JSON.parse(cfg.storage.get(KEY) || 'null'); } catch (e) { return null; } }
  function store() { try { cfg.storage.set(KEY, JSON.stringify(st)); } catch (e) { /* хранилище недоступно */ } }
  const ready = () => !!(cfg && SA.Cloud && SA.Cloud.creds && SA.Cloud.creds());

  // o: { storage, profile() → объект сохранения с zcoin, onBalance(diff, status) — общий баланс изменил zCoin этого устройства }
  function init(o) {
    cfg = o || {};
    cfg.storage = cfg.storage || SA.Storage;
    st = load();
    if (poll) clearInterval(poll);
    poll = setInterval(() => sync(true), POLL);
    return status();
  }
  // Сохранение заменено присланным из облака: его zCoin уже учтены в общем балансе — при следующем обмене берём баланс сервера.
  function adopt() { st = null; try { cfg.storage.set(KEY, 'null'); } catch (e) { /* ничего */ } }

  // Обменяться с сервером. Без force — не чаще раза в GAP: лишние вызовы сливаются в один в конце паузы.
  function sync(force) {
    try {
      if (!ready()) { state = 'off'; return Promise.resolve(false); }
      if (busy) return busy;
      const wait = lastAt + GAP - Date.now();
      if (!force && wait > 0) { if (!timer) timer = setTimeout(() => { timer = 0; sync(true); }, wait); return Promise.resolve(false); }
      const c = SA.Cloud.creds(), p = cfg.profile();
      if (!p) return Promise.resolve(false);
      // нет состояния для этой записи: на этом устройстве её zCoin уже совпадают с общим счётом (base = local, разность 0);
      // на сервере кошелька ещё нет — он заведётся с балансом этого устройства
      if (!st || st.acct !== c.id) st = { acct: c.id, base: null, pend: null };
      const local = Math.max(0, Math.round(+p.zcoin || 0));
      if (!st.pend) st.pend = { op: rid(), base: st.base !== null ? st.base : local, local };
      store();
      lastAt = Date.now();
      if (timer) { clearTimeout(timer); timer = 0; }
      const pend = st.pend;
      busy = SA.Cloud.request('/api/wallet/sync', { id: c.id, secret: c.secret, op: pend.op, base: pend.base, local: pend.local }).then((r) => {
        if (!st || st.pend !== pend) return false;   // пока шёл запрос, сохранение заменили (adopt)
        if (r.code !== 200 || typeof r.j.balance !== 'number') { state = r.code === 403 ? 'auth' : 'error'; return false; }
        const pr = cfg.profile(), was = Math.round(+pr.zcoin || 0), moved = was - pend.local;   // изменилось, пока ждали ответ
        const now = Math.max(0, r.j.balance + moved);
        st.base = r.j.balance; st.pend = null; store();
        state = r.j.status === 'short' || r.j.status === 'clamped' ? r.j.status : 'ok';
        if (now !== was) { pr.zcoin = now; if (cfg.onBalance) cfg.onBalance(now - was, r.j.status); }
        return true;
      }, () => { state = 'offline'; return false; }).then((ok) => { busy = null; return ok; });
      return busy;
    } catch (e) { busy = null; state = 'error'; return Promise.resolve(false); }
  }
  function status() { return { enabled: ready(), state, base: st && st.base !== null ? st.base : null }; }

  return { init, sync, adopt, status };
})();
