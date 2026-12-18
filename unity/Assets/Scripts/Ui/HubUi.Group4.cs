// Группа 4 — станции данжа: оружейный автомат и странствующий торговец (panelVending, src/ui/screens.js), переплавильня (panelForge),
// статуя богини (panelStatue, src/ui/ui.js), события — путник, гадалка, алхимик, игровой автомат (panelEvent), лагерь наёмников (panelCamp),
// печать испытания (askTrial). Настройки и лицензии — в HubUi.Group4.Settings.cs.
// Действия — те же функции ядра (Stations, Dungeon, World), те же тексты сообщений и звуки, что в веб-версии.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  // Покупка в автомате: «подпрыгнуть» станцией (в JS st.pop = 1; рендер гасит его сам). Подключает связка с Renderer.SetPop.
  public Action<Npc, double> SetPop;

  const string G4Skip = "_g4skip";     // окно не открылось (сообщение уже показано): следующий кадр просто закроет его
  Npc g4Forge;                         // переплавильня, в печи которой лежит оружие
  bool g4ForgePending;                 // onPanelClose: закрыли без выбора — оружие вернётся в руки
  EventResult g4EvLast;                // игровой автомат: последний результат (барабаны и надпись)

  static partial void RegisterGroup4(List<string> l) {
    l.Add("vending"); l.Add("forge"); l.Add("statue"); l.Add("event"); l.Add("camp"); l.Add("trial");
    l.Add("settings"); l.Add("licenses");   // последними: их переключатели (деньги, уровни) меняют профиль для следующих окон автотеста
  }

  partial void OpenGroup4(string action, Body obj, ref bool ok) {
    // ui.setPanel: открытие любого другого окна поверх печи сначала откатывает печь
    if (g4ForgePending && action != "forge") G4ForgeRollback();
    var st = obj as Npc;
    switch (action) {
      case "vending": ok = true; Open = st != null && st.Stock != null ? "vending" : G4Skip; break;
      case "forge": ok = true; Open = G4OpenForge(st) ? "forge" : G4Skip; break;
      case "statue": ok = true; Open = G4OpenStatue(st) ? "statue" : G4Skip; break;
      case "event": ok = true; g4EvLast = null; Open = st != null && W != null ? "event" : G4Skip; break;
      case "camp": ok = true; Open = st != null && W != null && st.Offers != null ? "camp" : G4Skip; break;
      case "trial": ok = true; Open = G4OpenTrial(st) ? "trial" : G4Skip; break;
      case "settings": ok = true; Open = "settings"; break;
      case "licenses": ok = true; g4LicOpen = null; Open = "licenses"; break;
      case "info": ok = st != null && st.Sign != null; if (ok) Open = "info"; break;
    }
  }

  partial void DrawGroup4(ref bool drawn) {
    switch (Open) {
      case G4Skip: drawn = true; Close(); break;
      case "vending": drawn = true; G4DrawVending(); break;
      case "forge": drawn = true; G4DrawForge(); break;
      case "statue": drawn = true; G4DrawStatue(); break;
      case "event": drawn = true; G4DrawEvent(); break;
      case "camp": drawn = true; G4DrawCamp(); break;
      case "trial": drawn = true; G4DrawTrial(); break;
      case "settings": drawn = true; G4DrawSettings(); break;
      case "licenses": drawn = true; G4DrawLicenses(); break;
      case "info": drawn = true; G4DrawInfo(); break;
    }
  }
  // Окно-пояснение таблички: заголовок, текст, «Понятно».
  void G4DrawInfo() {
    var n = Obj as Npc;
    P.Begin("info", false, 330);
    P.Head(n != null ? n.Name : "");
    P.Text(n != null ? Game.SignText(n.Sign) : "", 17);
    P.Gap(6);
    bool ok = P.Button("ok", T("Понятно"), "go");
    P.End();
    if (ok) Close();
  }

  partial void CloseGroup4() {
    if (g4ForgePending) G4ForgeRollback();
    g4EvLast = null;
  }

  string G4Coins() { return T("Монеты: ") + "[b][c=#ffcf4a]" + Js.Str(Pr.Coins) + " ◉[/c][/b]"; }
  string G4RarColor(string rar) { return rar != null && D.Rarity[rar] != null ? D.Rarity[rar].Color : "#ffffff"; }
  string G4ElChip(string el) { var e = D.Elements[el]; return e != null ? "[b][c=" + e.Color + "]" + e.Name + "[/c][/b]" : el; }
  void G4Fx(double x, double y, string color) { if (W != null) W.Emit("fx", new GameEvent { Kind = "sparkle", X = x, Y = y, Color = color }); }

  // ---------------------------------------------------------------- оружейный автомат (и лавка странствующего торговца)
  void G4DrawVending() {
    var st = Obj as Npc;
    if (st == null || st.Stock == null) { Close(); return; }
    P.Begin("vending", true);
    P.Head(st.Title ?? T("Оружейный автомат"), G4Coins() + " · " + (st.Sub ?? T("оружие выпадет на пол — подберите его кнопкой атаки")));
    int n = st.Stock.Count, cols = P.Inner < 640 ? 2 : Math.Min(4, Math.Max(1, n));
    // экран автомата: тёмная рамка за сеткой слотов (.vmach .vscreen)
    int hit = P.Cards("slot", n, cols, 196, (i, r) => G4VendSlot(st.Stock[i], r), (i) => !st.Stock[i].Sold && Pr.Coins >= st.Stock[i].Price);
    if (hit >= 0) G4VendBuy(st, hit);
    P.End();
  }
  void G4VendSlot(StockItem it, Box r) {
    var def = PF.ItemDefOf(it.Id);
    bool w = it.Kind == "weapon";
    string rc = (w || it.Kind == "armor") && def != null ? G4RarColor(def.Rarity) : "#ffffff";
    string sub;
    if (w) {
      var wd = D.Weapons[it.Id];
      var A = PF.ArchOf(new ItemInst { Id = it.Id, Arch = it.Roll != null ? it.Roll.Arch : null });
      sub = D.Classes[wd.Cls].Name + " · " + D.Elements[wd.El].Name + " · ATK " + Js.Str(wd.Atk) + "\n[c=#ffd9a8]" + A.Name + "[/c]" +
        ExtrasText(it.Roll != null ? new ItemInst { Id = it.Id, Extras = it.Roll.Extras } : null);
    } else if (it.Kind == "armor") {
      var ad = D.Armor[it.Id];
      sub = T("Защита ") + Js.Str(ad.Def) + (ad.Slot == "head" ? T(" · шлем") : T(" · доспех"));
    } else sub = (def != null ? def.Desc ?? "" : "") + (it.N > 1 ? " ×" + Js.Str(it.N) : "");
    var icon = UiIcons.Image(it.Id);
    var ib = new Box(r.Cx - 22, r.Y + 10, 44, 44);
    K.Rect(ib, "rgba(31,20,12,0.53)");
    if (icon != null && icon.Width > 0) { double k = 40.0 / Math.Max(icon.Width, icon.Height); K.G.DrawImage(icon, ib.Cx - icon.Width * k / 2, ib.Cy - icon.Height * k / 2, icon.Width * k, icon.Height * k); }
    K.Label(def != null ? def.Name : it.Id, r.Cx, r.Y + 66, K.Hand(16, 700), rc, "center", "middle");
    RichText.Draw(K, sub, r.X + 8, r.Y + 78, r.W - 16, 13, "#c9c0dc", "center", true, 1.2);
    // цена — как кнопка .btn.go внизу слота
    var pb = new Box(r.X + 12, r.B - 40, r.W - 24, 30);
    bool off = it.Sold || Pr.Coins < it.Price;
    K.Rect(new Box(pb.X - 2, pb.Y - 2, pb.W + 4, pb.H + 4), Kit.Wd0);
    K.Rect(pb, off ? "#8a6440" : "#f0b02a"); K.Rect(new Box(pb.X, pb.Y, pb.W, 4), off ? Kit.Tan : "#ffe08a"); K.Rect(new Box(pb.X, pb.B - 5, pb.W, 5), off ? "#5e432b" : "#c4820e");
    K.Label(Js.Str(it.Price) + " ◉", pb.Cx, pb.Cy, K.Hand(16, 600), "#3a2206", "center", "middle");
    if (it.Sold) {
      K.Rect(new Box(r.X + 4, r.Cy - 16, r.W - 8, 32), "rgba(20,8,8,0.78)");
      K.Label(T("ПРОДАНО"), r.Cx, r.Cy, K.Pix(13), "#ff6b6b", "center", "middle", Kit.Wd0, 2);
    }
  }
  void G4VendBuy(Npc st, int idx) {
    var it = st.Stock[idx];
    string e = Stations.Buy(Pr, st, idx, W);
    if (e != null) { Say(e); Snd("hurt"); return; }
    Snd("vend");
    if (SetPop != null) SetPop(st, 1);
    G4Fx(st.X, st.Y - 20, "#ffd23f");
    Say(T("Куплено: ") + PF.ItemDefOf(it.Id).Name);
    Game.Save();
    if (it.Kind == "weapon" || it.Kind == "armor" || it.Kind == "pickup") Close();
  }

  // ---------------------------------------------------------------- переплавильня
  // Подошёл и нажал атаку — оружие из рук уже в печи; выбор: фрагменты или оружие получше. Закрыть — забрать обратно.
  bool G4OpenForge(Npc st) {
    if (st == null) return false;
    string err = Stations.Load(Pr, st);
    if (err != null) { Say(err); Snd("hurt"); return false; }
    if (W != null) W.RefreshPlayerStats();
    g4Forge = st; g4ForgePending = true;
    return true;
  }
  void G4ForgeRollback() {
    var st = g4Forge;
    g4ForgePending = false; g4Forge = null;
    if (st == null) return;
    Stations.Unload(Pr, st);
    if (W != null) W.RefreshPlayerStats();
  }
  void G4ForgeDone(Npc st) {
    g4ForgePending = false; g4Forge = null;
    st.Heat = 1;
    if (W != null) { W.Emit("shake", new GameEvent { Power = 2 }); W.RefreshPlayerStats(); }
    Game.Save();
  }
  void G4DrawForge() {
    var st = g4Forge;
    var inst = st != null && g4ForgePending ? PF.ItemByUid(Pr, st.Held) : null;
    if (inst == null) { Close(); return; }
    var def = D.Weapons[inst.Id]; string rc = G4RarColor(def.Rarity);
    var g = Stations.MeltGain(inst); var up = Stations.UpgradeInfo(Pr, st);
    string matName = g.Mat != null && D.Materials[g.Mat] != null ? D.Materials[g.Mat].Name : "—";
    string upTxt = up.Same ? def.Name + " [b][c=#8dff9e]+" + Js.Str(up.Plus) + "[/c][/b]"
      : "[b][c=" + G4RarColor(up.Rarity) + "]" + (D.Rarity[up.Rarity] != null ? D.Rarity[up.Rarity].Name : up.Rarity) + "[/c][/b] " + T("оружие этажа ") + Js.Str(up.Floor);
    P.Begin("forge");
    P.Head(T("Переплавильня"), T("Оружие в печи. Что из него сделать? Закройте окно, чтобы забрать его обратно."));
    // печь: огонь и оружие в ней
    P.Block("furnace", 128, (b) => {
      K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "#2a140c"); K.Border(b, 2, "#7a3a1c");
      var mouth = new Box(b.X + 16, b.Y + 14, 90, b.H - 28);
      K.Rect(mouth, "#120806");
      string[] fl = { "#ff3a1c", "#ff7a1c", "#ffb42a", "#ffe07a" };
      for (int i = 0; i < 4; i++) { double fh = (mouth.H - 10) * (1 - i * 0.22); K.Rect(new Box(mouth.X + 8 + i * 6, mouth.B - 6 - fh, mouth.W - 16 - i * 12, fh), fl[i]); }
      var icon = UiIcons.Image(inst.Id);
      var ib = new Box(b.X + 126, b.Cy - 26, 52, 52);
      K.Rect(ib, "rgba(31,20,12,0.6)");
      if (icon != null && icon.Width > 0) { double k = 46.0 / Math.Max(icon.Width, icon.Height); K.G.DrawImage(icon, ib.Cx - icon.Width * k / 2, ib.Cy - icon.Height * k / 2, icon.Width * k, icon.Height * k); }
      K.Label(def.Name + (inst.Plus > 0 ? " +" + Js.Str(inst.Plus) : ""), ib.R + 12, b.Cy - 10, K.Hand(18, 700), rc, "left", "middle");
      K.Label(D.Rarity[def.Rarity].Name + " · " + D.Classes[def.Cls].Name, ib.R + 12, b.Cy + 14, K.Hand(14, 500), Kit.Muted, "left", "middle");
    });
    // два больших выбора с подписью
    string[] title = { T("На фрагменты"), T("Оружие получше") };
    string[] sub = { matName + " ×" + Js.Str(g.N) + " + " + Js.Str(g.Coins) + " ◉", upTxt + (up.Temp ? T(" (находка до выхода)") : "") };
    int hit = P.Cards("fch", 2, P.Inner < 380 ? 1 : 2, 84, (i, r) => {
      bool go = i == 1;
      K.Rect(r, go ? "#f0b02a" : Kit.Tan); K.Rect(new Box(r.X, r.Y, r.W, 6), go ? "#ffe08a" : Kit.Tan2); K.Rect(new Box(r.X, r.B - 7, r.W, 7), go ? "#c4820e" : "#8a6440");
      K.Label(title[i], r.Cx, r.Y + 24, K.Hand(19, 700), go ? "#3a2206" : "#2a1a0c", "center", "middle");
      RichText.Draw(K, "[c=#3a2206]" + sub[i] + "[/c]", r.X + 8, r.Y + 42, r.W - 16, 14, "#3a2206", "center", true, 1.2);
    });
    if (hit == 0) G4ForgeMelt(st);
    else if (hit == 1) G4ForgeUp(st);
    P.End();
  }
  void G4ForgeMelt(Npc st) {
    var r = Stations.Melt(Pr, st);
    if (r.Err != null) { Say(r.Err); return; }
    G4ForgeDone(st); Snd("melt");
    Say(T("Фрагменты: ") + (r.Gain.Mat != null && D.Materials[r.Gain.Mat] != null ? D.Materials[r.Gain.Mat].Name : "—") + " ×" + Js.Str(r.Gain.N) + " +" + Js.Str(r.Gain.Coins) + " ◉");
    Close();
  }
  void G4ForgeUp(Npc st) {
    var r = Stations.Upgrade(Pr, st, W != null ? W.Rng : null);
    if (r.Err != null) { Say(r.Err); Snd("hurt"); return; }
    G4ForgeDone(st); Snd("forge");
    var nd = D.Weapons[r.Id];
    Say(T("Выковано: ") + nd.Name + (r.Inst.Plus > 0 ? " +" + Js.Str(r.Inst.Plus) : "") + " (" + D.Rarity[nd.Rarity].Name + ")");
    Snd("rare");   // в JS — через 380 мс после звука печи
    Close();
  }

  // ---------------------------------------------------------------- статуя богини
  // Пожертвовать монеты → одно из трёх благословений до конца забега (одна молитва на статую). Выбор показывает окно
  // благословения этапа 1: dungeon.OfferBlessing шлёт событие «blessing», Game.Handle → IGameUI.ShowBlessing.
  bool G4OpenStatue(Npc st) {
    if (st == null || W == null || W.Dungeon == null) return false;
    if (st.Used) { Say(T("Статуя уже даровала благословение")); return false; }
    return true;
  }
  void G4DrawStatue() {
    var st = Obj as Npc;
    if (st == null || W == null || W.Dungeon == null) { Close(); return; }
    P.Begin("statue", false, 340);
    P.Head(T("Статуя богини"), G4Coins());
    P.Text(T("Пожертвуйте монеты — богиня даст одно из трёх благословений до конца забега."), 17, null, "center");
    P.Gap(4);
    if (P.Button("pray", T("Пожертвовать ") + Js.Str(st.Price) + " ◉", "go", Pr.Coins < st.Price)) { G4Pray(st); }
    else if (P.Button("leave", T("Уйти"))) Close();
    P.End();
  }
  void G4Pray(Npc st) {
    var w = W;
    if (Pr.Coins < st.Price || st.Used) return;
    Close();
    if (!w.Dungeon.OfferBlessing(T("Дар статуи"))) { Say(T("Все благословения уже взяты")); return; }
    Pr.Coins -= st.Price; st.Used = true;
    Pr.Stats["statues"] = U.Or(Pr.Stats["statues"], 0) + 1;
    Snd("unseal");
    w.Emit("fx", new GameEvent { Kind = "sparkle", X = st.X, Y = st.Y - 40, Color = "#ffe07a" });
  }

  // ---------------------------------------------------------------- события: путник, гадалка, алхимик, игровой автомат
  sealed class G4Btn { public string Id, Act, Text; public bool Off; }
  void G4DrawEvent() {
    var st = Obj as Npc; var w = W;
    if (st == null || w == null) { Close(); return; }
    var last = g4EvLast;
    string text = "", reels = null;
    var btns = new List<G4Btn>();
    Func<string, string, string, bool, G4Btn> btn = (id, act, t, off) => new G4Btn { Id = id, Act = act, Text = t, Off = off };
    if (st.Event == "traveler") {
      text = st.Used ? T("Путник поблагодарил вас и ушёл отдыхать.") : T("Раненый путник просит зелье. Помогите — и он отблагодарит.");
      if (!st.Used) {
        double s = Pr.Stacks["potion_s"], l = Pr.Stacks["potion_l"];
        btns.Add(btn("evSmall", "small", T("Отдать малое зелье") + " (" + Js.Str(s) + ")", !(s > 0)));
        btns.Add(btn("evBig", "big", T("Отдать большое зелье") + " (" + Js.Str(l) + ")", !(l > 0)));
      }
    } else if (st.Event == "fortune") {
      text = st.Used ? T("Гадалка смотрит в шар и молчит.") : T("«Позолоти ручку — узнаешь судьбу». Может быть благословение, золото, удача… или дурной знак.");
      if (!st.Used) btns.Add(btn("evGo", "go", T("Погадать за ") + Js.Str(st.Price) + " ◉", Pr.Coins < st.Price));
    } else if (st.Event == "alchemist") {
      text = T("«Глоток эликсира силы — цена: пятая часть здоровья». Ещё алхимик продаёт большие зелья.");
      double pl = D.Consumables["potion_l"].Price * 2;
      if (!st.Used) btns.Add(btn("evGo", "go", T("Выпить эликсир (−20% здоровья)"), w.Player.Hp <= w.Player.MaxHp * 0.25));
      btns.Add(btn("evBuy", "buy", T("Большое зелье за ") + Js.Str(pl) + " ◉", Pr.Coins < pl));
    } else if (st.Event == "slots") {
      double price = U.Round(st.Price * Math.Pow(1.3, st.Spins) / 5) * 5;
      if (last != null && last.Reels != null) reels = string.Join(" ", last.Reels);
      text = T("Три барабана: монеты, сферы, предметы забега, а если повезёт — джекпот. Каждая попытка дороже.");
      btns.Add(btn("evGo", "go", T("Крутить за ") + Js.Str(price) + " ◉", Pr.Coins < price));
    }
    P.Begin("event", false, 420);
    P.Head(st.Name, G4Coins() + (last != null && !string.IsNullOrEmpty(last.Text) ? " · [b]" + last.Text + "[/b]" : ""));
    if (reels != null) P.Text(reels, 32, "#ffffff", "center");
    P.Text(text, 17, null, "center");
    P.Gap(4);
    G4Btn pressed = null;
    foreach (var b in btns) if (P.Button(b.Id, b.Text, b.Off ? "tan" : "go", b.Off)) pressed = b;
    bool leave = P.Button("leave", T("Уйти"));
    P.End();
    if (pressed != null) G4EvAct(st, pressed.Act);
    else if (leave) Close();
  }
  void G4EvAct(Npc st, string a) {
    var w = W;
    var r = Stations.EventAct(w, st, a);
    Snd(r.Reels != null && r.Text != T("Пусто") ? "rare" : !string.IsNullOrEmpty(r.Bless) ? "unseal" : "coin");
    if (!string.IsNullOrEmpty(r.Bless)) {
      Close(); Say(r.Text);
      if (!w.Dungeon.OfferBlessing(r.Bless)) Say(T("Все благословения уже взяты"));
      return;
    }
    if (st.Event == "slots") { g4EvLast = r; return; }
    Say(r.Text); Close();
  }

  // ---------------------------------------------------------------- лагерь наёмников
  // Нанять героя на весь забег (не больше пяти героев в отряде).
  void G4DrawCamp() {
    var st = Obj as Npc; var w = W;
    if (st == null || w == null || st.Offers == null) { Close(); return; }
    bool full = w.Heroes.Count >= 5;
    P.Begin("camp");
    P.Head(T("Лагерь наёмников"), Wallet() + T(" · союзник идёт с вами до конца забега"));
    if (full) P.Text(T("Отряд полон: не больше пяти героев"), 16, Kit.Muted, "center");
    foreach (var hid in st.Offers) {
      string id = hid;
      var h = D.Heroes[id]; var wd = D.Weapons[h.StartWeapon];
      bool hired = w.Heroes.Exists((x) => x.Id == id);
      IImage icon = null;
      var fr = Assets.Frame(h.Sprite, "down"); if (fr != null) icon = fr.Img;
      var right = hired ? new[] { RowWidget.Label(T("в отряде")) }
        : new[] { RowWidget.Btn("hire", Js.Str(st.Price) + " ◉", () => G4Hire(st, id), "go", full || Pr.Coins < st.Price) };
      P.Row("h_" + id, icon, h.Name + " · " + T("ур. ") + Js.Str(st.Lvl), Kit.Text, D.Classes[wd.Cls].Name + " · " + G4ElChip(wd.El), right);
    }
    P.End();
  }
  void G4Hire(Npc st, string id) {
    if (Pr.Coins < st.Price) return;
    if (!W.AddMerc(id, st.Lvl)) { Say(T("Отряд полон")); return; }
    Pr.Coins -= st.Price; Pr.Stats["mercs"] = U.Or(Pr.Stats["mercs"], 0) + 1;
    Snd("buy"); Say(T("В отряде: ") + D.Heroes[id].Name);
  }

  // ---------------------------------------------------------------- печать испытания
  // В JS — окно вопроса ui.ask («– Точно? –», «Сломать печать» / «Отмена»); здесь то же окно своим блоком, чтобы пауза мира
  // снималась обычным закрытием HubUi.
  bool G4OpenTrial(Npc st) {
    var w = W;
    if (st == null || w == null || w.Dungeon == null) return false;
    if (st.Used) { Say(T("Печать уже сломана")); return false; }
    if (w.Dungeon.Active != null) { Say(T("Сначала закончите бой")); return false; }
    return true;
  }
  void G4DrawTrial() {
    var st = Obj as Npc; var w = W;
    if (st == null || w == null || w.Dungeon == null) { Close(); return; }
    P.Begin("trial", false, 300);
    P.Head(T("Точно?"));
    P.Text(T("Сломать печать испытания? Двери закроются, придут три волны врагов, в последней — двое стражей. Награда — редкий сундук."), 17, null, "center");
    P.Gap(4);
    int b = P.Buttons("ask", new[] { T("Сломать печать"), T("Отмена") }, new[] { "danger", "go" });
    P.End();
    if (b == 0) { Close(); if (!w.Dungeon.StartTrial(st)) Say(T("Испытание недоступно")); }
    else if (b == 1) Close();
  }

  // ---------------------------------------------------------------- для автотеста окон: войти в данж к нужной станции
  // Станции есть только в процедурном данже: ищем seed уровня, где procNav ставит нужную станцию, входим (Game.EnterDungeon),
  // встаём рядом и «нажимаем атаку» у станции — Game.Handle(interact) → IGameUI.OpenPanel, как в игре.
  static readonly Dictionary<string, KeyValuePair<string, long>> g4Seeds = new Dictionary<string, KeyValuePair<string, long>>();
  int g4TestCycle;
  static readonly string[] G4Events = { "traveler", "fortune", "alchemist", "slots" };

  partial void PrepareTestGroup4(string name, ref bool done, ref bool ok) {
    switch (name) {
      case "settings": case "licenses":
        if (LicenseText == null) LicenseText = G4TestLicenses();
        done = true; ok = OpenPanel(name, null);
        return;
      case "vending": case "forge": case "statue": case "event": case "camp": case "trial": break;
      default: return;
    }
    done = true;
    string deco = name == "vending" ? (g4TestCycle % 2 == 0 ? "vending" : "stall") : name == "forge" ? "forge" : name == "statue" ? "godstatue" : name == "camp" ? "ev_camp" : name == "trial" ? "seal" : null;
    string ev = name == "event" ? G4Events[g4TestCycle % G4Events.Length] : null;
    var st = G4FindFresh(name, deco, ev);
    if (st == null) {
      g4TestCycle++;
      if (!G4EnterWith(deco, ev)) { ok = false; return; }
      st = G4FindFresh(name, deco, ev);
      if (st == null) { ok = false; return; }
    }
    if (name == "forge") G4TestTwoWeapons();
    if (name == "event" && Pr.Stacks["potion_l"] <= 0) Pr.Stacks["potion_l"] = 1;
    var p = W.Player; p.X = st.X; p.Y = st.Y + 30;
    Game.Handle(new GameEvent { Type = "interact", Obj = st });
    if (Open == null) OpenPanel(name, st);
    ok = Open != null;
  }
  Npc G4FindFresh(string action, string deco, string ev) {
    if (W == null || W.Kind != "dungeon") return null;
    return W.Npcs.Find((n) => n.Action == action && (deco == null || n.Station == deco) && (ev == null || n.Event == ev) &&
      !n.Used && (action != "vending" || (n.Stock != null && n.Stock.Exists((s) => !s.Sold))) && (action != "camp" || W.Heroes.Count < 5));
  }
  bool G4EnterWith(string deco, string ev) {
    string key = (deco ?? "") + "|" + (ev ?? "");
    KeyValuePair<string, long> found;
    if (!g4Seeds.TryGetValue(key, out found)) {
      found = new KeyValuePair<string, long>(null, 0);
      for (int li = 0; li < D.LevelOrder.Count && li < 12 && found.Key == null; li++) {
        var L = D.Levels[D.LevelOrder[li]];
        for (long s = 1; s <= 300; s++) {
          var nav = Game.ProcNav(L, new EnterOpts { Mode = "story" }, s);
          if (nav.Proc != null && nav.Proc.Deco.Exists((d) => d.Station && (deco == null || d.Type == deco) && (ev == null || d.Event == ev))) { found = new KeyValuePair<string, long>(L.Id, s); break; }
        }
      }
      g4Seeds[key] = found;
    }
    if (found.Key == null) return false;
    Game.EnterDungeon(D.Levels[found.Key], new EnterOpts { Mode = "story", Seed = found.Value });
    return true;
  }
  // Переплавке нужны два оружия в руках (последнее в печь не кладётся).
  void G4TestTwoWeapons() {
    int a = Pr.ActiveSet, o = 1 - a;
    string wid = D.Heroes[Pr.ActiveHero].StartWeapon;
    if (string.IsNullOrEmpty(Pr.Sets[a].Weapon) || PF.ItemByUid(Pr, Pr.Sets[a].Weapon) == null) Pr.Sets[a].Weapon = PF.AddInstance(Pr, wid).Uid;
    if (string.IsNullOrEmpty(Pr.Sets[o].Weapon) || PF.ItemByUid(Pr, Pr.Sets[o].Weapon) == null) Pr.Sets[o].Weapon = PF.AddInstance(Pr, wid).Uid;
    if (W != null) W.RefreshPlayerStats();
  }
}

}
