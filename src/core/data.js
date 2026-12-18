// Приводит упакованный бандл (data/bundle.js → window.SKY_DATA) к удобному виду SA.DATA.
// Названия и описания в данных заменяются переводом при загрузке.
SA.localizeData = function (o) {
  if (typeof o === 'string') return SA.T(o);
  if (Array.isArray(o)) return o.map(SA.localizeData);
  if (o && typeof o === 'object') { for (const k in o) o[k] = SA.localizeData(o[k]); }
  return o;
};
SA.loadData = function (raw) {
  for (const k of ['heroes', 'skills', 'items', 'elements', 'enemies', 'bosses', 'levels', 'systems']) if (SA.lang !== 'ru') SA.localizeData(raw[k]);
  const D = {};
  D.heroes = {}; for (const h of raw.heroes.list) D.heroes[h.id] = h;
  D.heroOrder = raw.heroes.list.map((h) => h.id);
  D.skills = raw.skills.list;
  D.classes = raw.items.classes;
  D.rarity = raw.items.rarity;
  D.weapons = raw.items.weapons;
  D.armor = raw.items.armor;
  D.consumables = raw.items.consumables;
  D.materials = raw.items.materials;
  D.recipes = raw.items.recipes;
  D.pickups = raw.items.pickups || {};
  D.seeds = raw.items.seeds || {};
  D.upgrade = raw.items.upgrade;
  D.elements = raw.elements.list;
  D.elementMult = raw.elements.mult;
  D.elementEffects = raw.elements.effects || {};
  // обратные связи: кто силён против стихии X (для подсказок «слабость босса»)
  D.elementWeakTo = {}; D.elementResists = {};
  for (const k in D.elements) { D.elementWeakTo[k] = []; D.elementResists[k] = []; }
  for (const k in D.elements) {
    for (const t of D.elements[k].strong) D.elementWeakTo[t].push(k);
    for (const t of D.elements[k].resisted) D.elementResists[t].push(k);
  }
  D.enemies = raw.enemies.list;
  D.enemyScaling = raw.enemies.scaling;
  D.bosses = raw.bosses.list;
  D.bossScaling = raw.bosses.scaling;
  D.floors = raw.levels.floors;
  D.levels = {}; D.levelOrder = [];
  for (const f of raw.levels.floors) {
    for (const l of f.levels) {
      l.floor = f.id; l.floorName = f.name; l.tint = l.tint !== undefined ? l.tint : f.tint; l.fx = l.fx || f.fx;
      D.levels[l.id] = l; D.levelOrder.push(l.id);
    }
  }
  D.nav = raw.nav;
  D.sys = raw.systems;
  D.licenses = raw.licenses || {};   // тексты лицензий сторонних шрифтов и библиотек (окно «Лицензии»)
  Object.assign(D.skills, D.sys.weaponSkills);
  Object.assign(D.materials, D.sys.materials);
  D.sprites = raw.sprites.sprites;
  D.icons = raw.sprites.icons || {};
  D.townFx = raw.sprites.townFx || [];
  D.maps = raw.sprites.maps || {};
  D.anims = raw.anims || {};
  return D;
};
