// Поля существ и мира, которые создаёт и ведёт часть «D — существа»: ai.js, bosses.js, guards.js, modes.js, pets.js.
// Сами классы объявлены в Entities.cs и World.cs (часть C) — здесь только дополнение через partial.
using System.Collections.Generic;

namespace SkyArc.Core {

public sealed partial class Enemy {
  // ---- ai.js ----
  // Замах: WindT — сколько секунд осталось до удара, WindD — вся длина замаха (рисует анимация); WindFx — вспышка и звук уже были.
  public double WindT, WindD;
  public bool WindFx;
  public Hazard WindZone;          // зона удара, созданная на замахе: погиб на замахе — зона исчезает
  public double StrikeT;           // выпад в момент удара (анимация)
  public List<string> Moves;       // набор приёмов; у босса и иллюзий — null
  public List<string> LastMoves = new List<string>();
  public string Move;              // e.move — текущий приём
  public double JumpT, JumpDur;    // прыжок (рисует анимация)
  public double OrbT, OrbDir;      // обход цели по кругу: до смены направления, направление (−1 / 1; 0 — ещё не выбрано)
  public double DashSpeed, DashK, DashKnock, DashKFor, Chain, TrailT;
  public bool DashTrail;
  public double LeapVx, LeapVy;
  public double CdMul;             // 0 — нет (в JS «e.cdMul || 1»)
  public bool Enraged;             // ярость врага (ai.js) и босса (bosses.js)
  public string Filter;            // оттенок разъярённого врага (читает анимация)
  // ---- bosses.js ----
  public double Tele, ProjK, Lead; // множитель времени сигналов, скорости снарядов, доля упреждения
  public List<double> Strikes;     // моменты ударов без зон (залп после щита, залп иллюзий) — для замаха; у не-босса — null
}

public sealed partial class Projectile {
  public double HomeT;             // вражеский самонаводящийся снаряд доворачивает первые HomeT секунд (ai.js fireFan)
}

public sealed partial class Hazard {
  public string El;                // стихия зоны врага (ai.js zone): по ней world.damageHero вешает статус
}

public sealed partial class Pet {
  // pets.js, способность cleanse: порядок ключей объекта p.status (см. Pets.TrackStatus)
  public StatusBag StatusRef;
  public List<string> StatusKeys = new List<string>();
}

public sealed partial class World {
  // modes.js startWeather: набор погоды этажа и время до смены
  public List<string> WeatherPool;
  public double WeatherLeft;
}

}
