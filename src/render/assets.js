// Загрузка картинок и кэш перекрашенных копий (CSS-фильтр применяется один раз при загрузке уровня).
SA.Assets = (function () {
  const imgs = {};
  const tinted = {};
  let D = null;

  function loadImage(src) {
    if (imgs[src]) return imgs[src].promise;
    const img = new Image();
    const promise = new Promise((res) => {
      // распаковать заранее (в фоне), а не в первом кадре, где картинка понадобится — без рывка при входе в лобби
      img.onload = () => { if (img.decode) img.decode().then(() => res(img), () => res(img)); else res(img); };
      img.onerror = () => { console.warn('Нет картинки', src); res(null); };
    });
    img.src = src;
    imgs[src] = { img, promise };
    return promise;
  }
  const get = (src) => (imgs[src] && imgs[src].img.complete && imgs[src].img.naturalWidth ? imgs[src].img : null);

  // Предзагрузка: все спрайты и иконки (карты — по требованию).
  function preload(data, onProgress) {
    D = data;
    const list = [];
    for (const k in D.sprites) for (const d in D.sprites[k].frames) list.push(D.sprites[k].frames[d].src);
    for (const k in D.icons) list.push(D.icons[k]);
    for (const s of (SA.Tiles && SA.Tiles.TILESET_SRC) || []) list.push(s);   // нарисованная плитка этажей
    for (const s of (SA.Tiles && SA.Tiles.DECOR_SRC) || []) list.push(s);     // нарисованный декор
    for (const s of (SA.Tiles && SA.Tiles.OBJ_SRC) || []) list.push(s);       // сундуки, печи, лавки, порталы
    if (SA.Game && SA.Game.CLASSIC_MAPS) list.push(mapSrc('hub'));
    let done = 0;
    return Promise.all(list.map((s) => loadImage(s).then(() => { done++; onProgress && onProgress(done / list.length); })));
  }
  const mapSrc = (name) => 'assets/maps/' + name + (name === 'hub' ? '.webp' : '.png');
  const loadMap = (name) => loadImage(mapSrc(name));

  // Кадр спрайта по направлению: {img, w, h, pivot, flip}
  function frame(key, dir, tint) {
    const s = D.sprites[key];
    if (!s) return null;
    let f = s.frames[dir], flip = false;
    if (!f) { f = s.frames.down; flip = dir === 'left'; }
    let img = get(f.src);
    if (!img) return null;
    if (tint) img = tintedCopy(f.src, img, tint);
    return { img, w: f.w, h: f.h, pivot: s.pivot, flip, single: s.kind === 'single', gear: f.gear || null, gearClip: f.gearClip || null };
  }

  function tintedCopy(src, img, filter) {
    const key = src + '|' + filter;
    if (tinted[key]) return tinted[key];
    const c = document.createElement('canvas');
    c.width = img.naturalWidth; c.height = img.naturalHeight;
    const g = c.getContext('2d');
    g.filter = filter;
    g.drawImage(img, 0, 0);
    tinted[key] = c;
    return c;
  }

  // Тёмный силуэт картинки: из него рисуется контур персонажа (без чтения пикселей — работает и с file://).
  const silhouettes = new WeakMap();
  function silhouette(img) {
    let c = silhouettes.get(img);
    if (c) return c;
    c = document.createElement('canvas');
    c.width = img.naturalWidth || img.width; c.height = img.naturalHeight || img.height;
    const g = c.getContext('2d');
    g.drawImage(img, 0, 0);
    g.globalCompositeOperation = 'source-in';
    g.fillStyle = '#1a1228';
    g.fillRect(0, 0, c.width, c.height);
    silhouettes.set(img, c);
    return c;
  }

  // Перекрашенная копия карты (для этажей 3–5, использующих существующие карты).
  function mapImage(name, filter) {
    const img = get(mapSrc(name));
    if (!img || !filter) return img;
    return tintedCopy(mapSrc(name), img, filter);
  }

  function icon(key) { return D.icons[key] ? get(D.icons[key]) : null; }

  // Покадровые анимации из видео: атлас грузится лениво при первом запросе (пати и текущий босс),
  // до готовности возвращается null и рисуется старая процедурная анимация.
  const animState = {};
  function anim(key, tint) {
    const a = D && D.anims && D.anims[key];
    if (!a) return null;
    let st = animState[key];
    if (!st) {
      st = animState[key] = { ready: false, tinted: {} };
      Promise.all(a.src.map(loadImage)).then((list) => {
        if (!list.every(Boolean)) return;   // нет атласа — остаётся процедурная анимация
        const decoded = list.map((im) => (im.decode ? im.decode().catch(() => 0) : 0));
        Promise.all(decoded).then(() => { st.imgs = list; st.ready = true; });
      });
    }
    if (!st.ready) return null;
    let img = st.imgs[0];
    if (tint) {
      if (!st.tinted[tint]) st.tinted[tint] = tintedCopy(a.src[0], img, tint);
      img = st.tinted[tint];
    }
    return { def: a, img };
  }
  const hasAnim = (key) => !!(D && D.anims && D.anims[key]);

  // Выгрузить атласы, которые не нужны в новой сцене (оставить героев пати и босса уровня).
  // Распакованный атлас босса — до 22 МБ памяти; без выгрузки после нескольких уровней телефон может закрыть вкладку.
  function releaseAnims(keep) {
    for (const key in animState) {
      if (keep.has(key)) continue;
      const a = D && D.anims && D.anims[key];
      if (a) for (const src of a.src) {
        delete imgs[src];
        for (const k in tinted) if (k.indexOf(src + '|') === 0) delete tinted[k];
      }
      delete animState[key];
    }
  }

  return { preload, loadImage, loadMap, get, frame, mapImage, icon, mapSrc, anim, hasAnim, silhouette, releaseAnims };
})();
