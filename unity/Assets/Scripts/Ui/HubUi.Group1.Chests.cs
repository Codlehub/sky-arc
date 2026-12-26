// Группа 1: алтарь сундуков (panelChests + rollAnim) и магазин zCoin (panelZShop, buyZPack, confirmTestPurchase → «zpay»).
using System;
using System.Collections.Generic;
using System.Globalization;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  // ---------- алтарь сундуков (panelChests) ----------
  // Прокрутка ленты: результат уже определён и записан (как в JS), анимация его только показывает.
  sealed class G1RollState {
    public ChestResult Res; public List<ChestDrop> Cells = new List<ChestDrop>(); public double T0; public bool Revealed; public int Cell = -1, Ticks;
  }
  G1RollState g1Roll;
  string g1ChestTab;                       // this.chestTab
  readonly Random g1Rnd = new Random();    // клетки ленты для вида (в JS Math.random); ГСЧ ядра не трогает
  const int G1N = 34, G1WIN = 30;
  const double G1CW = 76, G1MOVE = 1.0, G1SHOW = 1.1, G1HIDE = 2.0;   // в JS 3.2 с ленты, итог на 3.4 с, перерисовка ещё через 0.9 с
  static readonly string[] G1RAR = { "epic", "rare", "uncommon", "common" };

  // rewardIcon: вещь — иконкой, скин — героем в нём, питомец и маунт — портретом.
  void G1RewardIcon(string kind, string id, Box r) {
    if (kind == "skin") { var k = D.Sys.Skins[id]; G2Img(G2Sprite(!string.IsNullOrEmpty(k.Sprite) ? k.Sprite : D.Heroes[Pr.ActiveHero].Sprite), r, k.Filter); }
    else if (kind == "pet") G2Img(RenderExtras.PetImage(D.Sys.Pets[id].File), r);
    else if (kind == "mount") G2Img(RenderExtras.MountIconURL(id), r);
    else G2Img(UiIcons.Image(id), r);
  }
  static string G1KindName(string kind) { return kind == "skin" ? T("скин") : kind == "pet" ? T("питомец") : kind == "mount" ? T("маунт") : ""; }
  static string G1Pct(double v) { double x = v * 100; return x.ToString(x >= 10 ? "F1" : x >= 0.1 ? "F2" : "F3", CultureInfo.InvariantCulture) + "%"; }

  void DrawChests() {
    G1Tick();
    var ids = new List<string>(D.Sys.Chests.Keys);
    if (g1ChestTab == null) g1ChestTab = ids[0];
    // анимация ленты: время, щелчки, итог, конец
    if (g1Roll != null) {
      double t = G1Now() - g1Roll.T0;
      if (!g1Roll.Revealed && t >= G1SHOW) G1Reveal(g1Roll);
      if (t >= G1HIDE) g1Roll = null;
    }
    P.Begin("chests", true);
    P.Head(T("Алтарь сундуков"), Wallet());
    var tabs = new List<TabDef>();
    foreach (var id in ids) tabs.Add(new TabDef(id, D.Sys.Chests[id].Name));
    tabs.Add(new TabDef("z", T("Сундуки за zCoin")));
    P.Tabs("ct", tabs, g1ChestTab, (k) => { if (g1Roll == null) g1ChestTab = k; }, true);
    if (g1ChestTab == "z") { G1Zsets(); P.End(); return; }

    string type = g1ChestTab; var c = D.Sys.Chests[type];
    double price = PF.ChestPrice(Pr, type); var dr = PF.ChestDrops(Pr, type); var pity = Pr.ChestPity[type] ?? new ChestPityData();
    var total = new List<string>();
    foreach (var r in G1RAR) {
      double sum = 0; foreach (var d in dr.List) if (d.Rarity == r) sum += d.Chance;
      if (sum > 0) total.Add("[c=" + D.Rarity[r].Color + "]" + D.Rarity[r].Name + "[/c]: [b]" + G1Pct(sum) + "[/b]");
    }
    var g = new List<string>();
    if (c.PityRare > 0) g.Add(T("редкое или выше — не позже чем через ") + Js.Str(Math.Max(1, c.PityRare - pity.Rare)) + T(" откр."));
    if (c.PityEpic > 0) g.Add(T("высшее — не позже чем через ") + Js.Str(Math.Max(1, c.PityEpic - pity.Epic)) + T(" откр."));
    var lines = new List<string> { string.Join(" · ", total.ToArray()) };
    if (g.Count > 0) lines.Add(T("Гарант: ") + string.Join(" · ", g.ToArray()));
    if (dr.Forced != null) lines.Add("[c=#ffcf4a]" + T("Сработал гарант: шансы ниже — на это открытие") + "[/c]");
    double w = P.Inner - 24, lh = 0;
    foreach (var l in lines) lh += RichText.Draw(K, l, 0, 0, w, 15, Kit.Muted, "center", false) + 4;
    bool rolling = g1Roll != null;
    P.Block("card", 12 + 26 + 112 + lh + 8 + 48 + 12, (b) => {
      K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "#2a1d14"); K.Border(b, 2, "#5e432b");
      double y = b.Y + 12;
      K.Label(c.Name, b.Cx, y + 12, K.Hand(18, 700), Kit.Text, "center", "middle"); y += 26;
      G1ChestPic(type, b.Cx, y + 56, 112, c.Color, 1); y += 112;
      foreach (var l in lines) y += RichText.Draw(K, l, b.X + 12, y, w, 15, Kit.Muted, "center") + 4;
      y += 8;
      string lbl = T("Открыть · ") + Js.Str(price) + " ◉";
      double bw = Math.Min(w, Math.Max(260, G1BtnW(lbl, 19)));
      if (G1Btn("open", new Box(b.Cx - bw / 2, y, bw, 48), lbl, "go", Pr.Coins < price || rolling, 19)) G1OpenChest(type);
    });
    if (g1Roll != null) { P.Gap(4); P.Block("roll", 92, G1DrawRoll); P.Gap(4); }
    P.Section(T("Что может выпасть и с каким шансом"));
    var rows = new List<ChestDrop>();
    foreach (var r in G1RAR) foreach (var d in dr.List) if (d.Rarity == r) rows.Add(d);
    int cols = Math.Max(1, (int)Math.Floor((P.Inner + 14) / 244)), n = (rows.Count + cols - 1) / cols;
    for (int i = 0; i < n; i++) {
      int row = i;
      P.Block("odd_" + i, 30, (b) => {
        double cw = (b.W - (cols - 1) * 14) / cols;
        for (int k = 0; k < cols && row * cols + k < rows.Count; k++) {
          var d = rows[row * cols + k]; var r = new Box(b.X + k * (cw + 14), b.Y, cw, 30);
          G1Reward(r, d.Kind, d.Id, d.N, D.Rarity[d.Rarity].Color, G1Pct(d.Chance));
        }
      });
    }
    P.Text(T("Скины, питомцы и маунты, которые у вас уже есть, не выпадают — шансы пересчитаны без них."), 14, Kit.Muted);
    P.Section(T("История"));
    var hist = new List<G1Tok>();
    for (int i = 0; i < Math.Min(8, Pr.ChestHistory.Count); i++) {
      var h = Pr.ChestHistory[i];
      if (hist.Count > 0) hist.Add(G1T(" · ", Kit.Muted));
      hist.Add(G1T(PF.HistoryName(h), D.Rarity[h.Rarity] != null ? D.Rarity[h.Rarity].Color : Kit.Text, false, 16));
    }
    if (hist.Count == 0) P.Text(T("Пока пусто"), 15, Kit.Muted);
    else G1FlowBlock("hist", hist);
    P.End();
  }
  // Строка награды (.oddrow): картинка, имя ×n и вид, справа — шанс или «✓».
  void G1Reward(Box r, string kind, string id, double n, string color, string right) {
    G1RewardIcon(kind, id, new Box(r.X, r.Y + 2, 26, 26));
    double rw = string.IsNullOrEmpty(right) ? 0 : K.Measure(right, K.Pix(10)) + 8;
    string kn = G1KindName(kind), name = PF.RewardName(kind, id) + (n > 1 ? " ×" + Js.Str(n) : "") + (kn != "" ? " · " + kn : "");
    string font = K.Hand(15, 600); double max = r.W - 34 - rw;
    if (K.Measure(name, font) > max) { while (name.Length > 2 && K.Measure(name + "…", font) > max) name = name.Substring(0, name.Length - 1); name += "…"; }
    K.Label(name, r.X + 34, r.Cy, font, color, "left", "middle");
    if (rw > 0) K.Label(right, r.R, r.Cy, K.Pix(10), Kit.Text, "right", "middle");   // цифры шансов — чётким шрифтом
  }
  void G1Zsets() {
    P.Text(T("Здесь нет случайности: вы получите всё, что показано. За то, что у вас уже есть, платить не нужно."), 15, Kit.Muted);
    foreach (var kv in D.Sys.Zsets) {
      string id = kv.Key; var s = kv.Value; double price = PF.ZsetPrice(Pr, id);
      double rowsH = s.Parts.Count * 30;
      P.Block("z_" + id, 12 + 26 + Math.Max(84, rowsH) + 8 + 22 + 42 + 10, (b) => {
        K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "#2a1d14"); K.Border(b, 2, "#5e432b");
        double y = b.Y + 12;
        K.Label(s.Name, b.X + 14, y + 12, K.Hand(18, 700), Kit.Text, "left", "middle"); y += 26;
        G1ChestPic(id, b.X + 56, y + 40, 84, s.Color, 0.8);
        for (int i = 0; i < s.Parts.Count; i++) {
          var x = s.Parts[i]; bool own = PF.OwnsReward(Pr, x.Kind, x.Id);
          K.G.GlobalAlpha = own ? 0.5 : 1;
          G1Reward(new Box(b.X + 112, y + i * 30, b.W - 126, 30), x.Kind, x.Id, x.N, Kit.Text, own ? "✓" : "");
          K.G.GlobalAlpha = 1;
        }
        y = b.B - 10 - 42;
        if (price == 0) { K.Label(T("Уже есть"), b.Cx, y + 21, K.Hand(17, 700), Kit.Gold, "center", "middle"); return; }
        K.Label(T("Выгода: ") + Js.Str(Math.Round(s.Discount * 100)) + "%", b.Cx, y - 12, K.Hand(15, 600), Kit.Muted, "center", "middle");
        string lbl = Js.Str(price) + " zC"; double bw = Math.Max(160, G1BtnW(lbl, 18));
        if (G1Btn("zset_" + id, new Box(b.Cx - bw / 2, y, bw, 42), lbl, "zc", Pr.Zcoin < price, 18)) Act(PF.BuyZset(Pr, id), T("Получено: ") + s.Name);
      });
      P.Gap(6);
    }
  }
  void G1OpenChest(string type) {
    var res = PF.OpenChest(Pr, type);
    if (res.Err != null) { Say(res.Err); Snd("hurt"); return; }
    Game.Save();
    var st = new G1RollState { Res = res, T0 = G1Now() };
    var won = new ChestDrop { Kind = res.Kind, Id = res.Id, N = res.N, Rarity = res.Rarity };
    for (int i = 0; i < G1N; i++) st.Cells.Add(i == G1WIN ? won : res.List[g1Rnd.Next(res.List.Count)]);
    g1Roll = st;
  }
  void G1Reveal(G1RollState st) {
    st.Revealed = true;
    var res = st.Res;
    Snd(res.Rarity == "epic" || res.Rarity == "rare" ? "rare" : "pick");
    Say(T("Выпало: ") + PF.RewardName(res.Kind, res.Id) + (res.N > 1 ? " ×" + Js.Str(res.N) : "") + " (" + D.Rarity[res.Rarity].Name + ")");
    if (W != null) W.RefreshPlayerStats();
  }
  // Лента (.roll): клетки с рамкой цвета редкости, золотая метка посередине; движение — cubic-bezier(.12,.75,.2,1).
  void G1DrawRoll(Box b) {
    var st = g1Roll; if (st == null) return;
    K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, Kit.Wd0); K.Border(b, 2, Kit.Tan);
    double t = Math.Min(1, (G1Now() - st.T0) / G1MOVE);
    double target = b.W / 2 - (G1WIN * G1CW + G1CW / 2), tx = target * G1Bezier(t, 0.12, 0.75, 0.2, 1);
    int cell = (int)Math.Floor((b.W / 2 - tx) / G1CW);
    if (cell != st.Cell) { if (st.Cell >= 0 && st.Ticks < 17) { Snd("click"); st.Ticks++; } st.Cell = cell; }
    K.G.Save();
    K.G.BeginPath(); K.G.Rect(b.X + 2, b.Y + 2, b.W - 4, b.H - 4); K.G.Clip();
    for (int i = 0; i < st.Cells.Count; i++) {
      double x = b.X + tx + i * G1CW;
      if (x + 70 < b.X || x > b.R) continue;
      var d = st.Cells[i];
      var r = new Box(x, b.Y + 8, 70, 74);
      K.Rect(r, D.Rarity[d.Rarity].Color);
      K.Rect(r.Inset(2), Kit.Wd2);
      G1RewardIcon(d.Kind, d.Id, new Box(r.Cx - 27, r.Cy - 27, 54, 54));
    }
    K.Rect(new Box(b.Cx - 4, b.Y, 8, b.H), "rgba(255,215,106,0.3)");
    K.Rect(new Box(b.Cx - 1.5, b.Y, 3, b.H), Kit.Gold);
    K.G.Restore();
  }
  // CSS cubic-bezier: x(s) = t, ответ — y(s).
  static double G1Bezier(double t, double x1, double y1, double x2, double y2) {
    if (t <= 0) return 0; if (t >= 1) return 1;
    double lo = 0, hi = 1, s = t;
    for (int i = 0; i < 40; i++) {
      s = (lo + hi) / 2;
      double x = 3 * (1 - s) * (1 - s) * s * x1 + 3 * (1 - s) * s * s * x2 + s * s * s;
      if (x < t) lo = s; else hi = s;
    }
    return 3 * (1 - s) * (1 - s) * s * y1 + 3 * (1 - s) * s * s * y2 + s * s * s;
  }
  // Рисунок сундука или набора алтаря (assets/icons/art/altar_<id>.webp) со свечением и пульсацией; нет картинки — простой сундук.
  void G1ChestPic(string id, double cx, double cy, double px, string color, double size) {
    IImage img = Assets.Icon("art_altar_" + id);
    if (img == null) { G1DrawChest(cx, cy, color, size); return; }
    double s = px * (1 + 0.04 * Math.Sin(G1Now() * Math.PI * 2 / 1.6));
    Gradient gr = K.G.CreateRadialGradient(cx, cy, 4, cx, cy, px * 0.62);
    gr.AddColorStop(0, "rgba(255,207,74,0.38)"); gr.AddColorStop(1, "rgba(255,207,74,0)");
    K.G.FillStyle = gr; K.G.FillRect(cx - px * 0.62, cy - px * 0.62, px * 1.24, px * 1.24);
    G2Img(img, new Box(cx - s / 2, cy - s / 2, s, s));
  }
  // Большой сундук (в JS — 🎁 с золотым свечением и пульсацией): пиксельный сундук из прямоугольников.
  void G1DrawChest(double cx, double cy, string color, double size) {
    double t = G1Now(), k = size * (1 + 0.05 * Math.Sin(t * Math.PI * 2 / 1.6));
    double w = 64 * k, h = 50 * k, x = cx - w / 2, y = cy - h / 2;
    K.G.GlobalAlpha = 0.25; K.Rect(new Box(x - 10, y - 10, w + 20, h + 20), Kit.Gold); K.G.GlobalAlpha = 0.18; K.Rect(new Box(x - 18, y - 18, w + 36, h + 36), Kit.Gold); K.G.GlobalAlpha = 1;
    K.Rect(new Box(x - 2, y - 2, w + 4, h + 4), Kit.Wd0);
    K.Rect(new Box(x, y, w, h), color); K.Rect(new Box(x, y + h * 0.42, w, h * 0.58), "rgba(0,0,0,0.2)");
    K.Rect(new Box(x, y + h * 0.38, w, h * 0.08), Kit.Wd0);
    K.Rect(new Box(cx - w * 0.09, y, w * 0.18, h), "rgba(0,0,0,0.3)");
    K.Rect(new Box(x + w * 0.12, y, w * 0.08, h), "rgba(255,255,255,0.3)"); K.Rect(new Box(x + w * 0.8, y, w * 0.08, h), "rgba(255,255,255,0.3)");
    K.Rect(new Box(cx - w * 0.1, y + h * 0.36, w * 0.2, h * 0.2), "#fff3c0"); K.Rect(new Box(cx - w * 0.04, y + h * 0.42, w * 0.08, h * 0.08), Kit.Wd0);
  }

  // ---------- магазин zCoin (panelZShop) ----------
  // Покупки: в браузере без выпуска — тестовый провайдер с подтверждением в игре (main.js: pay.testProvider(…, ui.confirmTestPurchase));
  // в выпуске провайдера нет (Google Play — этап Android) — окно говорит, что покупки недоступны.
  static HubUi g1PayUi;
  static TestPaymentProvider g1PayProv;
  string g1PaySku;
  Action<bool> g1PayCb;
  void G1EnsurePayments() {
    if (g1PayProv != null) { g1PayUi = this; return; }
    if (Payments.Available() || D.Sys.BuildRelease) return;
    g1PayUi = this;
    g1PayProv = new TestPaymentProvider(Game.Storage, (sku, cb) => g1PayUi.G1ConfirmTestPurchase(sku, cb), D.Sys.ZcoinPacks);
    Payments.Use(g1PayProv);
    // как game.restorePurchases() при запуске: оплаченное, но не выданное
    double zc = Game.RestorePurchases();
    if (zc > 0) Say(T("Зачислено: +") + Js.Str(zc) + " zC");
  }

  void DrawZShop() {
    // магазин не ответил (нет связи или товары не заведены) — цен нет, покупать нечего
    if (!Payments.Available() || (!Payments.IsTest() && !Payments.Products().Exists((p) => p.Price != "…"))) {
      P.Begin("zshop");
      P.Head(T("Магазин zCoin"));
      P.Text(T("Покупки сейчас недоступны. Попробуйте позже."), 16, Kit.Muted);
      P.End();
      return;
    }
    var prices = new Dictionary<string, string>();
    foreach (var p in Payments.Products()) prices[p.Sku] = p.Price;
    P.Begin("zshop", true);
    P.Head(T("Магазин zCoin"), T("На счету: ") + "[b][c=#d9b8ff]" + Js.Str(Pr.Zcoin) + " zC[/c][/b]");
    if (Payments.IsTest()) G1Note(T("Тестовый режим: настоящие деньги не списываются. Оплата через Google Play появится в версии для Android."));
    var packs = D.Sys.ZcoinPacks;
    if (packs.Count > 0) {
      double W0 = P.Inner, cw0 = 170, ch = 132;
      int cols = Math.Max(1, Math.Min(packs.Count, (int)Math.Floor((W0 + 10) / (cw0 + 10))));
      int rows = (packs.Count + cols - 1) / cols;
      P.Block("packs", rows * (ch + 10) - 10, (b) => {
        double cw = (b.W - (cols - 1) * 10) / cols;
        for (int i = 0; i < packs.Count; i++) {
          var p = packs[i];
          var r = new Box(b.X + (i % cols) * (cw + 10), b.Y + (i / cols) * (ch + 10), cw, ch);
          K.Rect(new Box(r.X - 2, r.Y - 2, r.W + 4, r.H + 4), Kit.Wd0); K.Rect(r, "#2a1d14"); K.Border(r, 2, "#5e432b");
          K.Label(Js.Str(p.Zc + p.Bonus) + " zC", r.Cx, r.Y + 30, K.Hand(24, 700), "#d9b4ff", "center", "middle");
          if (p.Bonus > 0) K.Label("+" + Js.Str(p.Bonus) + T(" в подарок"), r.Cx, r.Y + 60, K.Hand(15, 800), "#ffcf4a", "center", "middle");
          string price; if (!prices.TryGetValue(p.Sku, out price)) price = "undefined";
          string sku = p.Sku;
          if (G1Btn("pack_" + i, new Box(r.X + 12, r.B - 52, r.W - 24, 40), price, "go", false, 18)) G1BuyZPack(sku);
        }
      });
    }
    P.Section(T("История покупок"));
    if (Pr.Purchases.Count == 0) P.Text(T("Пока покупок не было"), 15, Kit.Muted);
    for (int i = 0; i < Math.Min(5, Pr.Purchases.Count); i++) {
      var x = Pr.Purchases[i];
      string date = DateTimeOffset.FromUnixTimeMilliseconds((long)x.T).ToLocalTime().ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
      P.Text(date + " · +" + Js.Str(x.Zc) + " zC", 15, Kit.Muted);
    }
    // сначала спросить магазин (Google Play отвечает не сразу), потом выдать найденное
    if (P.Button("restore", T("Восстановить покупки"))) Payments.Refresh(() => {
      double zc = Game.RestorePurchases();
      if (zc <= 0 && Game.SaveBad) { SaveAsk = true; return; }
      Say(zc > 0 ? T("Восстановлено: +") + Js.Str(zc) + " zC" : T("Нет покупок для восстановления"));
    });
    P.End();
  }
  // Плашка .testnote.
  void G1Note(string text) {
    double h = RichText.Draw(K, text, 0, 0, P.Inner - 20, 16, "#ffe2b0", "left", false) + 14;
    P.Block("note", h, (b) => { K.Rect(b, "#5a3b12"); RichText.Draw(K, text, b.X + 10, b.Y + 7, b.W - 20, 16, "#ffe2b0"); });
  }
  // ---------- проверка для взрослых перед тратой настоящих денег (adultGate) ----------
  int g1GateA, g1GateB; string g1GateIn = "";
  Action g1GateYes, g1GateNo;
  void G1AdultGate(Action then, Action back) {
    g1GateA = 12 + g1Rnd.Next(8); g1GateB = 3 + g1Rnd.Next(7); g1GateIn = ""; g1GateYes = then; g1GateNo = back;
    if (Open == null) { if (W != null) W.Paused = true; P.ResetScroll("gate"); Open = "gate"; } else Switch("gate");
  }
  void DrawGate() {
    P.Begin("gate");
    P.Head(T("Только для взрослых"), null, false);
    P.Text(T("Покупка за настоящие деньги. Если вы ребёнок — позовите родителей."), 17, Kit.Text, "center");
    P.Block("sum", 40, (q) => K.Label(g1GateA + " × " + g1GateB + " = " + (g1GateIn == "" ? "?" : g1GateIn), q.Cx, q.Cy, K.Pix(20), Kit.Text, "center", "middle"));
    int a = P.Buttons("g1", new[] { "1", "2", "3", "4", "5" }, null, null, 40, 20), b = P.Buttons("g2", new[] { "6", "7", "8", "9", "0" }, null, null, 40, 20);
    string d = a >= 0 ? (a + 1).ToString() : b >= 0 ? ((b + 6) % 10).ToString() : "";
    if (g1GateIn.Length < 4) g1GateIn += d;
    int k = P.Buttons("gk", new[] { T("Продолжить"), T("Отмена") }, new[] { "go", "tan" }, null, 46, 18);
    P.End();
    if (Open != "gate") return;
    if (k == 1) { var f = g1GateNo; g1GateYes = g1GateNo = null; if (f != null) f(); else Close(); }
    else if (k == 0) {
      if (g1GateIn == (g1GateA * g1GateB).ToString()) { var f = g1GateYes; g1GateYes = g1GateNo = null; if (f != null) f(); }
      else { Snd("hurt"); Say(T("Неверно")); G1AdultGate(g1GateYes, g1GateNo); }
    }
  }
  // buyZPack: сначала проверка для взрослых, затем результат покупки — сообщение и звук; окно магазина показывает новый счёт.
  void G1BuyZPack(string sku) {
    G1AdultGate(() => { Switch("zshop"); G1PayZPack(sku); }, () => Switch("zshop"));
  }
  void G1PayZPack(string sku) {
    Game.BuyPack(sku, (r) => {
      if (Tm != null) Tm.Event("purchase", new Newtonsoft.Json.Linq.JObject { ["sku"] = sku, ["status"] = r.Status, ["reason"] = r.Reason ?? "" });
      if (r.Reason == "save") { Snd("hurt"); Say(T("Покупка не засчитана: игра не смогла её сохранить. zCoin придут, как только сохранение заработает.")); SaveAsk = true; }
      else if (r.Status == "ok") { Snd("rare"); Say(T("Зачислено: +") + Js.Str(r.Zc) + " zC"); }
      else if (r.Status == "error" && r.Reason == "rejected") { Snd("hurt"); Say(T("Покупку не удалось подтвердить. Если деньги списались, Google Play вернёт их в течение 3 дней.")); }
      else if (r.Status == "error") { Snd("hurt"); Say(T("Покупка не прошла. Деньги не списаны.")); }
      else if (r.Status == "pending" && r.Reason == "verify") Say(T("Оплата прошла, проверяем покупку. zCoin придут, как только сервер ответит."));
      else if (r.Status == "pending") Say(T("Оплата ещё не подтверждена. zCoin придут, как только она пройдёт."));
    });
  }
  // confirmTestPurchase: окно тестовой оплаты вместо окна Google Play; ответ — в cb.
  void G1ConfirmTestPurchase(string sku, Action<bool> cb) {
    if (g1PayCb != null) { var old = g1PayCb; g1PayCb = null; old(false); }
    g1PaySku = sku; g1PayCb = cb;
    if (Open == null) { if (W != null) W.Paused = true; P.ResetScroll("zpay"); Open = "zpay"; }
    else Switch("zpay");
  }
  void G1PayAnswer(bool ok) {
    var cb = g1PayCb; g1PayCb = null; g1PaySku = null;
    Switch("zshop");
    if (cb != null) cb(ok);
  }
  void DrawZPay() {
    var pack = g1PaySku != null ? D.Sys.ZcoinPacks.Find((p) => p.Sku == g1PaySku) : null;
    if (g1PayCb == null || pack == null) { G1PayAnswer(false); return; }
    P.Begin("zpay", false, 400);
    P.Head(T("оплата"), null, false);
    G1Note(T("Тестовая оплата. Деньги не списываются."));
    P.Text("[s=24][b][c=#d9b4ff]" + Js.Str(pack.Zc + pack.Bonus) + " zC[/c][/b][/s]", 16, Kit.Text, "center");
    P.Text(T("Цена: ") + pack.Price, 15, Kit.Muted, "center");
    P.Gap(6);
    int hit = P.Buttons("pay", new[] { T("Оплатить"), T("Отмена") }, new[] { "go", "tan" }, null, 48, 19);
    P.End();
    if (hit >= 0) G1PayAnswer(hit == 0);
  }
}

}
