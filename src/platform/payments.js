// Покупка zCoin. Игра работает с провайдером через один интерфейс:
// провайдер: products() → [{sku, price}], purchase(sku) → {status: 'ok'|'cancel'|'pending'|'error', orderId, sku},
//            pending() → незавершённые покупки, finish(orderId) → покупка выдана и закрыта;
//            необязательно: init(onUpdate) — провайдер сам сообщит, что список pending() или цены обновились,
//            refresh() → Promise — заново спросить магазин о незавершённых покупках (без onUpdate).
// 'pending' — оплата начата, но ещё не прошла (например, наличными); zCoin придут, когда магазин её подтвердит.
SA.Payments = (function () {
  const KEY = 'skyarc2d_pay_pending';
  let provider = null;

  // Тестовый провайдер: деньги не списываются, вместо окна оплаты — подтверждение в игре.
  // Оплаченная, но ещё не выданная покупка хранится отдельно, как у настоящего магазина.
  function testProvider(storage, prompt, packs) {
    const read = () => { try { return JSON.parse(storage.get(KEY) || '[]'); } catch (e) { return []; } };
    const write = (list) => storage.set(KEY, JSON.stringify(list));
    let n = 0;
    return {
      test: true,
      products: () => packs.map((p) => ({ sku: p.sku, price: p.price })),
      purchase(sku) {
        return Promise.resolve(prompt(sku)).then((ok) => {
          if (!ok) return { status: 'cancel', sku };
          const orderId = 'TEST-' + Date.now() + '-' + (++n);
          write(read().concat([{ orderId, sku }]));
          return { status: 'ok', orderId, sku };
        });
      },
      pending: () => read(),
      finish(orderId) { write(read().filter((x) => x.orderId !== orderId)); },
    };
  }

  // Google Play: Android-приложение (Capacitor) с плагином @capgo/native-purchases (Play Billing Library).
  // Заказ закрывается у Google (consume) только в finish(), то есть после выдачи и сохранения. До этого Google Play
  // возвращает его в getPurchases — и он выдаётся при следующем запуске или возврате в игру; повтор отсекает
  // Profile.applyPurchase по номеру заказа. Без consume за 3 дня Google сам возвращает деньги.
  // Плагин на каждый вызов открывает и закрывает одно общее соединение с Google Play, поэтому вызовы идут по очереди.
  // Игра собирается без сборщика и без @capacitor/core, поэтому методы плагина вызываются через мост приложения напрямую.
  function playPlugin() {
    const C = window.Capacitor, NAME = 'NativePurchases';
    if (!C || !C.isNativePlatform || !C.isNativePlatform() || !C.nativePromise || !(C.PluginHeaders || []).some((h) => h.name === NAME)) return null;
    const call = (method) => (opts) => C.nativePromise(NAME, method, opts || {});
    return { getProducts: call('getProducts'), getPurchases: call('getPurchases'), purchaseProduct: call('purchaseProduct'), consumePurchase: call('consumePurchase') };
  }
  // Проверка на сервере (необязательно): verify(заказ) → Promise<'verified' | 'unconfigured' | 'invalid' | 'replay' | …>, см. serverVerifier.
  // С ней заказ попадает в pending() и к игре только после 'verified' ('unconfigured' — у сервера нет ключа Google: как без проверки).
  // 'invalid' и 'replay' — заказ не выдаётся и не закрывается. Сервер недоступен — заказ остаётся незавершённым (не выдан,
  // у Google не закрыт) и проверяется снова при следующей синхронизации: возврат в игру, «Восстановить покупки», повтор по таймеру.
  // Срок тот же: покупку, не закрытую за 3 дня, Google возвращает покупателю сам.
  function playProvider(packs, plugin, verify) {
    const skus = packs.map((p) => p.sku);
    const prices = {}, tokens = {}, closing = {}, checked = {}, checking = {};
    let cache = [], notify = () => {}, queue = Promise.resolve(), retryT = 0, retryMs = 30000;
    const run = (fn) => { const p = queue.then(fn); queue = p.catch(() => {}); return p; };
    // номер заказа Google (GPA.…); у некоторых покупок его нет — тогда ключ — токен покупки
    const order = (t) => { const orderId = t.orderId || t.purchaseToken; tokens[orderId] = t.purchaseToken; return { orderId, sku: t.productIdentifier }; };
    const paid = (t) => String(t.purchaseState) === '1';   // 1 — оплачено, 2 — оплата ещё идёт (наличные и т.п.)

    // check(заказ) → 'ok' — можно выдавать, 'bad' — сервер отклонил, 'wait' — сервер не ответил (спросим позже).
    // Запоминается только 'ok': отклонённый заказ при следующей синхронизации проверяется заново.
    function check(o) {
      const id = o.orderId;
      if (!verify || checked[id]) return Promise.resolve('ok');
      if (!checking[id]) {
        checking[id] = Promise.resolve().then(() => verify({ sku: o.sku, orderId: id, purchaseToken: tokens[id] })).then((s) => {
          if (s === 'verified' || s === 'unconfigured') { checked[id] = true; return 'ok'; }
          if (s === 'invalid' || s === 'replay') { console.warn('Google Play: покупка отклонена сервером', id, s); return 'bad'; }
          return 'wait';
        }, () => 'wait').then((res) => { delete checking[id]; return res; });
      }
      return checking[id];
    }
    // повтор проверки, пока сервер недоступен: через 30 с, 1, 2, 4, 5 минут и дальше раз в 5 минут
    function retryLater() {
      if (retryT) return;
      retryT = setTimeout(() => { retryT = 0; retryMs = Math.min(retryMs * 2, 300000); sync(); }, retryMs);
    }

    // refresh() только обновляет pending(); sync() ещё и сообщает игре (она сама выдаст найденное)
    function refresh() {
      return run(() => plugin.getPurchases({ productType: 'inapp' })).then((r) => {
        const found = (r && r.purchases || []).filter((t) => paid(t) && skus.includes(t.productIdentifier)).map(order)
          .filter((o) => !closing[o.orderId]);
        if (!verify) { cache = found; return; }
        return Promise.all(found.map(check)).then((res) => {
          cache = found.filter((o, i) => res[i] === 'ok' && !closing[o.orderId]);
          if (res.includes('wait')) retryLater(); else retryMs = 30000;
        });
      }, (e) => console.warn('Google Play: getPurchases', e));
    }
    const sync = () => refresh().then(() => notify());
    function loadProducts() {
      return run(() => plugin.getProducts({ productIdentifiers: skus, productType: 'inapp' })).then((r) => {
        for (const p of (r && r.products) || []) if (!prices[p.identifier]) prices[p.identifier] = p.priceString;
        notify();
      }, (e) => console.warn('Google Play: getProducts', e));
    }
    return {
      init(onUpdate) {
        notify = onUpdate || (() => {});
        loadProducts();
        sync();
        // покупка, оплаченная позже (отложенная оплата) или не закрытая из-за обрыва связи, — при возврате в игру
        if (typeof document !== 'undefined') document.addEventListener('visibilitychange', () => { if (!document.hidden) sync(); });
      },
      refresh,
      // цена — из Google Play в валюте игрока; пока не пришла — многоточие
      products: () => packs.map((p) => ({ sku: p.sku, price: prices[p.sku] || '…' })),
      purchase(sku) {
        return run(() => plugin.purchaseProduct({ productIdentifier: sku, productType: 'inapp', quantity: 1, isConsumable: true, autoAcknowledgePurchases: false })).then(
          (t) => {
            if (!paid(t)) return { status: 'pending', sku };
            const o = order(t);
            if (!verify) return Object.assign({ status: 'ok' }, o);
            // оплачено, но сервер не ответил: zCoin придут после проверки (reason: 'verify'); отклонено сервером — reason: 'rejected'
            return check(o).then((s) => {
              if (s === 'ok') return Object.assign({ status: 'ok' }, o);
              if (s === 'bad') return { status: 'error', sku, reason: 'rejected' };
              retryLater();
              return { status: 'pending', sku, reason: 'verify' };
            });
          },
          (e) => {
            const code = e && e.code, msg = String((e && e.message) || '');
            if (code === 'USER_CANCELED') return { status: 'cancel', sku };
            if (/pending/i.test(msg)) return { status: 'pending', sku };
            // уже оплачен, но не закрыт: refresh() найдёт заказ, и onUpdate выдаст его как восстановление
            if (code === 'ITEM_ALREADY_OWNED') return sync().then(() => ({ status: 'cancel', sku }));
            console.warn('Google Play: purchase', e);
            return { status: 'error', sku };
          });
      },
      pending: () => cache.slice(),
      finish(orderId) {
        cache = cache.filter((o) => o.orderId !== orderId);
        const token = tokens[orderId];
        if (!token || closing[orderId]) return;
        closing[orderId] = true;
        // не закрылся (нет сети) — останется в Google Play и закроется при следующем sync(), без второй выдачи
        run(() => plugin.consumePurchase({ purchaseToken: token })).catch((e) => { delete closing[orderId]; console.warn('Google Play: consume', e); });
      },
    };
  }

  // Проверяющий для playProvider: спрашивает сервер игры (POST /api/purchase, server/purchases.js), а тот — Google Play.
  // o: { server — адрес, account — id учётной записи или функция (SA.Cloud.accountId), packageName — необязательно }.
  // Нет адреса — null: провайдер работает без проверки. Нет ответа за 10 с — 'error': заказ подождёт следующей синхронизации.
  function serverVerifier(o) {
    const url = String((o && o.server) || '').trim().replace(/\/+$/, '');
    if (!url) return null;
    return (order) => {
      const ctl = typeof AbortController === 'function' ? new AbortController() : null, to = setTimeout(() => { if (ctl) ctl.abort(); }, 10000);
      const done = (s) => { clearTimeout(to); return s; };
      let account = '';
      try { account = String((typeof o.account === 'function' ? o.account() : o.account) || ''); } catch (e) { /* без учётной записи */ }
      return fetch(url + '/api/purchase', {
        method: 'POST', headers: { 'Content-Type': 'application/json' }, signal: ctl ? ctl.signal : undefined,
        body: JSON.stringify({ account, sku: order.sku, purchaseToken: order.purchaseToken, orderId: order.orderId, packageName: o.packageName || '' }),
      }).then((r) => r.json()).then((j) => done((j && j.status) || 'error'), () => done('error'));
    };
  }

  function use(p, onUpdate) { provider = p; if (p && p.init) p.init(onUpdate); }
  const available = () => !!provider;
  const isTest = () => !!(provider && provider.test);
  const products = () => (provider ? provider.products() : []);
  const purchase = (sku) => (provider ? provider.purchase(sku) : Promise.resolve({ status: 'error', sku }));
  const pending = () => (provider ? provider.pending() : []);
  const finish = (orderId) => { if (provider) provider.finish(orderId); };
  const refresh = () => (provider && provider.refresh ? provider.refresh() : Promise.resolve());

  return { testProvider, playPlugin, playProvider, serverVerifier, use, available, isTest, products, purchase, pending, finish, refresh };
})();
