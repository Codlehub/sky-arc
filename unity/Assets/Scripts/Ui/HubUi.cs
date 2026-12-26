// Окна хаба и данжа (порт panel*-функций src/ui/ui.js и src/ui/screens.js) на основе Panel.
// Каждое окно — метод Draw<Имя>, его состояние (вкладка, фильтр) — поля этого класса; окно рисуется каждый кадр заново.
// Действия идут в те же функции ядра, что и в веб-версии (ProfileService, Stations, Game), с тем же текстом сообщений.
// Окна разнесены по файлам HubUi.<группа>.cs; здесь — открытие, общие помощники и окна торговца и лавочницы.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  readonly Kit K;
  readonly Panel P;
  public Game Game;
  public GameData D;
  public Action<string> Toast;
  public Cloud Cloud; public Auth Auth; public Telemetry Tm;   // облако, вход и статистика (вкладка «Данные»); без сервера — выключены
  public SharedWallet SharedZc;                   // общий zCoin (вкладка «Данные» в настройках)
  public Action<string> Sound;
  public Action<double> SetVolume, SetMusic;    // громкость звуков и музыки (платформа)
  public Windows Win;                            // вопрос «да/нет» и окна этапа 1
  public string Open;                            // имя открытого окна или null
  public Body Obj;                               // NPC или станция, у которой открыто окно
  public Action OnClosed;
  public bool SaveAsk;                           // покупка не сохранилась: игра закроет магазин и покажет окно «Не удалось сохранить»

  public HubUi(Kit kit) {
    K = kit;
    P = new Panel(kit) { Sound = (n) => Snd(n) };
    P.OnClose = () => Close();
  }

  ProfileData Pr { get { return Game.Profile; } }
  World W { get { return Game.World; } }
  void Snd(string n) { if (Sound != null) Sound(n); }
  void Say(string s) { if (Toast != null && !string.IsNullOrEmpty(s)) Toast(s); }

  // Открыть окно по действию NPC или станции (как ui.openPanel). false — такого окна нет.
  public bool OpenPanel(string action, Body obj) {
    Obj = obj;
    switch (action) {
      case "shop": case "grocer":
        Open = action; break;
      default:
        if (!OpenMore(action, obj)) return false;
        break;
    }
    P.ResetScroll(Open ?? action);
    if (W != null) W.Paused = true;
    return true;
  }
  // Окна из других файлов HubUi.*.cs регистрируются здесь (каждый файл дописывает свой case через partial-метод).
  bool OpenMore(string action, Body obj) {
    bool ok = false;
    OpenGroup1(action, obj, ref ok);
    OpenGroup2(action, obj, ref ok);
    OpenGroup3(action, obj, ref ok);
    OpenGroup4(action, obj, ref ok);
    OpenGroup5(action, obj, ref ok);
    return ok;
  }
  partial void OpenGroup1(string action, Body obj, ref bool ok);
  partial void OpenGroup2(string action, Body obj, ref bool ok);
  partial void OpenGroup3(string action, Body obj, ref bool ok);
  partial void OpenGroup4(string action, Body obj, ref bool ok);
  partial void OpenGroup5(string action, Body obj, ref bool ok);
  partial void DrawGroup1(ref bool drawn);
  partial void DrawGroup2(ref bool drawn);
  partial void DrawGroup3(ref bool drawn);
  partial void DrawGroup4(ref bool drawn);
  partial void DrawGroup5(ref bool drawn);
  partial void CloseGroup1(); partial void CloseGroup2(); partial void CloseGroup3(); partial void CloseGroup4(); partial void CloseGroup5();
  partial void BackGroup5(ref bool handled);

  public void Close() {
    CloseGroup1(); CloseGroup2(); CloseGroup3(); CloseGroup4(); CloseGroup5();
    Open = null; Obj = null;
    if (W != null) W.Paused = false;
    if (OnClosed != null) OnClosed();
  }
  // Сменить окно, не снимая паузы (переход из окна в окно).
  public void Switch(string name, Body obj = null) { Open = name; if (obj != null) Obj = obj; P.ResetScroll(name); }

  // Кадр: рисует открытое окно поверх всего.
  public void Frame() {
    if (Open == null) return;
    PF.ApplyDev(Pr);
    K.Shade(0.7);
    switch (Open) {
      case "shop": DrawShop(); break;
      case "grocer": DrawGrocer(); break;
      default: {
        bool drawn = false;
        DrawGroup1(ref drawn); DrawGroup2(ref drawn); DrawGroup3(ref drawn); DrawGroup4(ref drawn); DrawGroup5(ref drawn);
        if (!drawn) Close();
        break;
      }
    }
  }
  // ---------- для автотестов окон (unity/Tests~/SkyArc.UiTests) ----------
  // Все окна: базовые + из файлов групп (каждая группа дописывает свои имена).
  public static string[] AllPanels {
    get {
      var l = new List<string> { "shop", "grocer" };
      RegisterGroup1(l); RegisterGroup2(l); RegisterGroup3(l); RegisterGroup5(l); RegisterGroup4(l);
      return l.ToArray();
    }
  }
  static partial void RegisterGroup1(List<string> l);
  static partial void RegisterGroup2(List<string> l);
  static partial void RegisterGroup3(List<string> l);
  static partial void RegisterGroup4(List<string> l);
  static partial void RegisterGroup5(List<string> l);
  // Открыть окно для теста: группа может подготовить мир (например, войти в данж к нужной станции).
  public bool OpenForTest(string name) {
    bool done = false, ok = false;
    PrepareTestGroup1(name, ref done, ref ok); PrepareTestGroup2(name, ref done, ref ok); PrepareTestGroup3(name, ref done, ref ok); PrepareTestGroup4(name, ref done, ref ok);
    if (done) return ok;
    if (Game.World == null || Game.World.Kind != "hub") Game.StartHub();
    Npc npc = null;
    foreach (var n in Game.World.Npcs) if (n.Action == name) { npc = n; break; }
    return OpenPanel(name, npc);
  }
  partial void PrepareTestGroup1(string name, ref bool done, ref bool ok);
  partial void PrepareTestGroup2(string name, ref bool done, ref bool ok);
  partial void PrepareTestGroup3(string name, ref bool done, ref bool ok);
  partial void PrepareTestGroup4(string name, ref bool done, ref bool ok);

  // «Назад» (Esc, Android): закрыть окно. true — нажатие обработано.
  public bool Back() { if (Open == null) return false; bool done = false; BackGroup5(ref done); if (done) return true; Snd("click"); Close(); return true; }

  // ---------- общие помощники (как в ui.js) ----------
  // Кошелёк для подзаголовка: «1240 ◉ · 35 zC».
  string Wallet() { return "[b][c=#ffcf4a]" + Js.Str(Pr.Coins) + " ◉[/c][/b] · [b][c=#d9b8ff]" + Js.Str(Pr.Zcoin) + " zC[/c][/b]"; }

  // ui.act: ошибка — сообщение и звук удара; успех — сообщение, монетка, сохранение, пересчёт героя.
  void Act(string err, string ok) {
    PF.ApplyDev(Pr);
    if (!string.IsNullOrEmpty(err)) { Say(err); Snd("hurt"); }
    else { Say(ok); Snd("coin"); Game.Save(); if (W != null) W.RefreshPlayerStats(); }
  }
  // ui.actEquip: новый предмет (покупка, крафт) сразу надевается или берётся в руки.
  void ActEquip(Func<string> fn, string ok) {
    int n = Pr.Items.Count;
    string err = fn();
    Act(err, ok);
    if (err == null && Pr.Items.Count > n) EquipNew(Pr.Items[Pr.Items.Count - 1]);
  }
  void EquipNew(ItemInst inst) {
    if (inst == null) return;
    if (D.Weapons[inst.Id] != null) {
      int other = 1 - (int)Pr.ActiveSet;
      if (string.IsNullOrEmpty(Pr.Sets[other].Weapon)) { Pr.Sets[other].Weapon = inst.Uid; PF.SetActiveSet(Pr, other); }
      else PF.SetWeapon(Pr, (int)Pr.ActiveSet, inst.Uid);
      Say(T("В руках: ") + D.Weapons[inst.Id].Name);
    } else if (D.Armor[inst.Id] != null) {
      var cur = PF.IsHelmet(inst.Id) ? PF.HelmetDefOf(Pr) : PF.ArmorDefOf(Pr);
      if (cur == null || D.Armor[inst.Id].Def > cur.Def) { PF.Wear(Pr, inst.Uid); Say(T("Надето: ") + D.Armor[inst.Id].Name); }
    }
    Game.Save();
    if (W != null) W.RefreshPlayerStats();
  }
  // Подтверждение своим окном; после ответа окно возвращается.
  void Ask(string text, string yes, Action onYes) {
    string back = Open; var obj = Obj;
    Open = null;
    Win.Ask(text, yes, () => { onYes(); if (Open == null) { Open = back; Obj = obj; } }, () => { Open = back; Obj = obj; });
  }

  string RarityColor(string id) { var def = PF.ItemDefOf(id); return def != null && def.Rarity != null && D.Rarity[def.Rarity] != null ? D.Rarity[def.Rarity].Color : "#dddddd"; }
  string ExtrasText(ItemInst inst) {
    if (inst == null || inst.Extras == null || inst.Extras.Count == 0) return "";
    var parts = new List<string>();
    foreach (var e in inst.Extras) { var d = D.Sys.Extras.Find((x) => x.K == e.K); parts.Add("+" + Js.Str(e.V) + (d != null ? d.Unit : "")); }
    return "\n[b][c=#8dff9e]" + string.Join(" · ", parts) + "[/c][/b]";
  }
  // Описание предмета для строки (как ui.itemRow): класс, стихия, атака, тип, умения, сильно/слабо.
  string ItemDesc(string id, ItemInst inst) {
    var def = PF.ItemDefOf(id); string kind = PF.ItemKind(id);
    if (def == null) return "";
    if (kind == "weapon") {
      var wd = D.Weapons[id]; var cls = D.Classes[wd.Cls]; var el = D.Elements[wd.El];
      double plus = inst != null ? inst.Plus : 0;
      var A = PF.ArchOf(inst ?? new ItemInst { Id = id, Plus = 0 });
      double atk = Math.Floor(wd.Atk * (1 + D.Upgrade.AtkPerLevel * plus) + 0.5);
      string s = cls.Name + " · [c=" + el.Color + "]" + el.Name + "[/c] · ATK [b]" + Js.Str(atk) + "[/b]" + (plus > 0 ? " [b][c=#8dff9e]+" + Js.Str(plus) + "[/c][/b]" : "") + T(" · дальн. ") + Js.Str(cls.Range) +
        "\n[c=#ffd9a8]" + A.Name + ": " + A.Desc + "[/c]" + ExtrasText(inst);
      var strong = new List<string>(); foreach (var k in el.Strong) strong.Add(D.Elements[k].Name);
      var res = new List<string>(); foreach (var k in el.Resisted) res.Add(D.Elements[k].Name);
      if (strong.Count > 0) s += "\n[b][c=#8dff9e]" + T("сильно: ") + string.Join(", ", strong) + "[/c][/b]";
      if (res.Count > 0) s += " [b][c=#ff8a8a]" + T("слабо: ") + string.Join(", ", res) + "[/c][/b]";
      return s;
    }
    if (kind == "armor") { var a = D.Armor[id]; return (a.Slot == "head" ? T("Шлем · DEF ") : T("Броня · DEF ")) + "[b]" + Js.Str(a.Def) + "[/b]"; }
    if (kind == "consumable") return def.Desc;
    if (id == "pet_food") return T("Развивает питомцев в питомнике");
    if (kind == "material") return T("Материал этажа ") + (def.Floor > 0 ? Js.Str(def.Floor) : "—");
    return def.Desc ?? "";
  }
  // Строка предмета.
  void ItemRow(string key, string id, ItemInst inst, IList<RowWidget> right) {
    var def = PF.ItemDefOf(id);
    P.Row(key, UiIcons.Image(id), def != null ? def.Name : id, RarityColor(id), ItemDesc(id, inst), right, inst != null && inst.Temp ? T("находка") : null);
  }

}

}
