// Часть E (ход игры): поля чужих классов, которые создают и ведут dungeon.js, stations.js, game.js.
// Отсутствующее в JS поле = false / null / 0 (у Npc.Plot — −1).
using System.Collections.Generic;

namespace SkyArc.Core {

// Объекты хаба и станции данжа: в JS у каждого свой набор полей, здесь — одна запись на все виды.
public sealed partial class Npc {
  public double Reach;            // дальность взаимодействия (0 — обычная: 54, у кристалла и алтаря 70)
  // станции данжа и лобби (stations.js, game.js)
  public string Station;          // вид станции для отрисовки: vending, forge, godstatue, stall, stablepen, ev_camp, ev_*, seal, ev_slots, fest_<праздник>, stablepost
  public string Event;            // событие: traveler | fortune | alchemist | slots | camp | luck
  public List<StockItem> Stock;   // товары автомата и торговца
  public string Title, Sub;       // заголовок и подпись окна торговца
  public double Heat;             // переплавильня
  public string Held;             // uid оружия, лежащего в печи
  public int Slot;                // из какого комплекта оно взято
  public double Price;            // статуя, лагерь, события
  public bool Used;               // статуя, событие, печать, печь — уже использовано
  public double Spins;            // игровой автомат: число попыток
  public List<string> Offers;     // лагерь: герои внаём
  public double Lvl;              // лагерь: уровень наёмников
  public string Room;             // печать испытания: id комнаты
  // хаб (game.js)
  public bool Door;               // ворота лобби ↔ город
  public string Sign;             // табличка лобби: ключ пояснения (Game.SignText), сам рисунок — декор
  public bool Soon;               // закрытое здание города (собор): «Скоро открытие»
  public string To;               // куда ведут: "town" | "lobby"
  public bool HasBody;            // кристалл лобби с «телом» (в JS поле body; имя Body занято базовым классом)
  public int Plot = -1;           // грядка сада: номер; −1 — не грядка (в JS undefined)
  public string HeroId;           // герой на постаменте
  public bool Pedestal, Locked;
}

public sealed partial class Chest {
  public bool Rare;     // редкий сундук (испытание, тайная комната)
  public bool Secret;   // сундук тайной комнаты
}

// Порталы после уровня (dungeon.runPortals, rushReward): home — в хаб с добычей, run — дальше по забегу (Next — id уровня
// либо Abyss — в Бездну), rush — к следующему боссу «Только боссы» (в JS у него ещё next: true).
public sealed partial class Portal {
  public bool Home, Run, Abyss, Rush;
  public bool NextTrue;   // next: true у портала «Следующий босс» (в JS next — id уровня или true; рендер рисует портал золотым по !!p.next)
}

public sealed partial class Enemy {
  public bool Mini;     // мини-босс уровня (dungeon.spawnMini)
}

public sealed partial class World {
  // game.js
  public string HubScene;      // "lobby" | "town" — сцена хаба
  public SeasonInfo Season;    // идущий праздник (жетоны в данжах, украшения лобби); null — нет
  public WeeklyRun Weekly;     // испытание недели; null — нет
  public double Daily;         // испытание дня: ключ дня ггггммдд; 0 — нет
  public RushState Rush;       // «Только боссы»; null — нет
  public bool AllDark;         // испытание недели «Вечная ночь»: все боевые комнаты тёмные
  public bool NoPotions;       // испытание недели «Без зелий» (world.js usePotion)
  public double HpCap;         // испытание недели «Хрупкость»: доля здоровья героя; 0 — нет (world.js refreshHeroStats)
  public double EnemySpeed;    // испытание недели «Спешка»: множитель скорости врагов; 0 — нет
  public double AffixCap;      // доля врагов волны с особыми свойствами; 0 — по умолчанию 0.5
  public bool CoopGuest;       // мир гостя кооператива (не считается, собирается из снимков хозяина)
  public ICoop CoopHost;       // кооператив у хозяина; null — одиночная игра
  // dungeon.js
  public bool InDark;          // герой в тёмной комнате
}

}
