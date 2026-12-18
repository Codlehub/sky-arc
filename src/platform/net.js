// Сеть: комнаты кооператива (WebSocket к server/coop_server.js) и таблицы рекордов (HTTP).
// Сервер только пересылает сообщения: мир считает хозяин комнаты (SA.Coop), гости присылают ввод и рисуют снимки.
SA.Net = (function () {
  let ws = null, me = null, code = null, host = false, players = [];
  const handlers = {};
  const fire = (ev, d) => { if (handlers[ev]) handlers[ev](d); };
  // адрес сервера: настройка игрока (окно «Кооп»), иначе systems.json → net.url
  function base() {
    const pr = SA.game && SA.game.profile, s = pr && pr.settings.netUrl;
    return String(s || (SA.DATA.sys.net && SA.DATA.sys.net.url) || 'http://localhost:8790').trim().replace(/\/+$/, '');
  }
  // адрес сервера для облачного сохранения, проверки покупок и аналитики: только systems.json → net.api (https://…),
  // игрок его не меняет; пусто — всё это выключено
  const api = () => String((SA.DATA && SA.DATA.sys.net && SA.DATA.sys.net.api) || '').trim().replace(/\/+$/, '');
  const wsUrl = () => base().replace(/^http/i, 'ws') + '/ws';
  function connect() {
    return new Promise((resolve, reject) => {
      if (ws && ws.readyState === 1) return resolve();
      let sock;
      try { sock = new WebSocket(wsUrl()); } catch (e) { reject(e); return; }
      const to = setTimeout(() => { try { sock.close(); } catch (e) { /* уже закрыт */ } reject(new Error('timeout')); }, 6000);
      sock.onopen = () => { clearTimeout(to); ws = sock; resolve(); };
      sock.onerror = () => { clearTimeout(to); reject(new Error('net')); };
      sock.onclose = () => {
        if (ws !== sock) return;
        const was = code;
        ws = null; code = null; me = null; players = [];
        if (was) fire('closed', { reason: 'disconnect' });
      };
      sock.onmessage = (m) => { let d; try { d = JSON.parse(m.data); } catch (e) { return; } recv(d); };
    });
  }
  function recv(d) {
    switch (d.t) {
      case 'joined': me = d.pid; code = d.code; host = !!d.host; players = d.players || []; fire('joined', d); break;
      case 'players': players = d.players || []; fire('players', d); break;
      case 'msg': fire('msg', d); break;
      case 'closed': code = null; fire('closed', d); break;
      case 'error': fire('error', d); break;
    }
  }
  const raw = (o) => { if (ws && ws.readyState === 1) ws.send(JSON.stringify(o)); };
  async function create(name) { await connect(); raw({ t: 'create', name }); }
  async function join(roomCode, name) { await connect(); raw({ t: 'join', code: String(roomCode || '').toUpperCase().trim(), name }); }
  function leave() { raw({ t: 'leave' }); code = null; me = null; players = []; }
  // транспорт для SA.Coop: to — 'host' | 'all' | номер игрока
  const send = (to, d) => raw({ t: 'to', to, d });
  const lock = (on) => raw({ t: 'lock', on: !!on });

  // ---------- таблицы рекордов ----------
  function top(board, key, n) {
    return fetch(base() + '/api/top?board=' + encodeURIComponent(board) + '&key=' + encodeURIComponent(key) + '&n=' + (n || 10)).then((r) => r.json()).then((j) => j.top || []);
  }
  function submit(board, key, row) {
    return fetch(base() + '/api/score', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(Object.assign({ board, key }, row)) }).then((r) => r.json());
  }
  function health() { return fetch(base() + '/api/health').then((r) => r.json()); }

  return {
    on: (ev, fn) => { handlers[ev] = fn; }, connect, create, join, leave, send, lock, top, submit, health, base, api,
    me: () => me, room: () => code, isHost: () => host, players: () => players, online: () => !!(ws && ws.readyState === 1),
  };
})();
