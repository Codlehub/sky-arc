// Группа 3 «занятия в городе»: питомник, конюшня, праздничная лавка, автомат удачи (порт panelPets, panelStable,
// respawnHubMount, panelFest, panelLuck из src/ui/ui.js). Журнал заданий с мини-играми — HubUi.Group3.Quests.cs,
// сад — HubUi.Group3.Garden.cs, подсказки обучения (src/ui/guide.js) — HubUi.Group3.Guide.cs.
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using SkyArc.Render;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  static partial void RegisterGroup3(List<string> l) {
    l.Add("pets"); l.Add("quests"); l.Add("garden"); l.Add("stable"); l.Add("fest"); l.Add("luck");
    l.Add("cook"); l.Add("lesson");   // мини-игры журнала (setPanel('cook') / setPanel('lesson'))
  }

  partial void OpenGroup3(string action, Body obj, ref bool ok) {
    switch (action) {
      case "pets": case "quests": case "stable": case "fest": Open = action; ok = true; break;
      case "garden": {
        // panelGarden(obj && obj.plot): грядка NPC, иначе прошлая выбранная
        var n = obj as Npc;
        if (n != null && n.Plot >= 0) gardenSel = n.Plot;
        Open = "garden"; ok = true; break;
      }
      case "luck": luckLast = null; Open = "luck"; ok = true; break;
    }
  }

  partial void DrawGroup3(ref bool drawn) {
    switch (Open) {
      case "pets": DrawPets(); drawn = true; break;
      case "quests": DrawQuests(); drawn = true; break;
      case "cook": DrawCook(); drawn = true; break;
      case "lesson": DrawLesson(); drawn = true; break;
      case "garden": DrawGarden(); drawn = true; break;
      case "stable": DrawStable(); drawn = true; break;
      case "fest": DrawFest(); drawn = true; break;
      case "luck": DrawLuck(); drawn = true; break;
    }
  }

  partial void CloseGroup3() {
    // незавершённого действия у этих окон нет (как в JS); сбросить мини-игры и последний выигрыш автомата
    cookOn = false; lessonQs = null; lessonWrong.Clear(); luckLast = null;
  }

  // Окна, которым нужен особый мир: сад — у грядки лобби (с семенами и созревшей грядкой), праздник — тестовый праздник,
  // мини-игры журнала — с взятым заданием.
  readonly HashSet<string> g3Prepared = new HashSet<string>();
  partial void PrepareTestGroup3(string name, ref bool done, ref bool ok) {
    switch (name) {
      case "pets":   // корм для развития
        if (g3Prepared.Add("pets")) PF.AddItem(Pr, "pet_food", 60);
        break;
      case "quests":   // разовое задание «Маленький спутник» взято и готово к сдаче (корм собран)
        if (g3Prepared.Add("quests")) {
          if (Game.World == null || Game.World.Kind != "hub") Game.StartHub();
          Quests.Refresh(Pr);
          if (Pr.Quests.Active != null) Quests.Abandon(Game);
          if (Quests.State(Pr, "q_grove") == "open" && Quests.Start(Game, "q_grove") == null && PF.Count(Pr, "pet_food") < 3) PF.AddItem(Pr, "pet_food", 3);
        }
        break;
      case "garden": {
        if (Game.World == null || Game.World.Kind != "hub" || Game.World.HubScene == "town") Game.StartHub();
        if (g3Prepared.Add("garden")) {
          double now = G3Now();
          var G = PF.GardenOf(Pr);
          G.Plots[1] = new PlotData { Seed = "seed_petfern", At = now - 1e9, Watered = false };   // созрело
          G.Plots[2] = new PlotData { Seed = "seed_sunberry", At = now, Watered = false };       // растёт
        }
        foreach (var id in D.Seeds.Keys) if (PF.Count(Pr, id) <= 0) PF.AddItem(Pr, id, 1);
        Npc plot = null;
        foreach (var n in Game.World.Npcs) if (n.Action == "garden" && n.Plot == 0) { plot = n; break; }
        done = true; ok = OpenPanel("garden", plot);
        break;
      }
      case "fest": {
        if (string.IsNullOrEmpty(Pr.Settings.DevSeason) || Pr.Settings.DevSeason == "off") Pr.Settings.DevSeason = "autumn";
        PF.FestSync(Pr);
        if (g3Prepared.Add("fest")) Pr.Fest.Tokens = Math.Max(Pr.Fest.Tokens, 2000);
        Npc st = null;
        if (Game.World != null && Game.World.Kind == "hub") foreach (var n in Game.World.Npcs) if (n.Action == "fest") { st = n; break; }
        if (st == null) { Game.StartHub(); foreach (var n in Game.World.Npcs) if (n.Action == "fest") { st = n; break; } }
        done = true; ok = OpenPanel("fest", st);
        break;
      }
      case "cook": case "lesson": {
        if (Game.World == null || Game.World.Kind != "hub") Game.StartHub();
        Quests.Refresh(Pr);
        if (Pr.Quests.Active == null || Pr.Quests.Active.Id != name) {
          if (Pr.Quests.Active != null) Quests.Abandon(Game);
          Pr.Quests.Done[name] = false;   // для повторного прогона: задание дня уже могло быть выполнено
          Quests.Start(Game, name);
        }
        done = true; ok = OpenPanel("quests", null);
        if (ok) { if (name == "cook") CookStart(); else LessonStart(); }
        break;
      }
    }
  }

  // ---------- общие помощники группы ----------
  // Кнопка поверх Panel.HitBox (нажатие — только в видимой части окна): вид как у Kit.Button; bg — свой цвет (кнопки стихий).
  bool G3Btn(string key, Box r, string label, string kind = "tan", bool disabled = false, double size = 16, string bg = null) {
    string top, mid, bot, ink;
    if (bg != null) { top = mid = bot = bg; ink = "#111111"; }
    else switch (kind) {
      case "go": top = "#ffe08a"; mid = "#f0b02a"; bot = "#c4820e"; ink = "#3a2206"; break;
      case "alt": top = "#7fb0ff"; mid = "#3d74c8"; bot = "#2a5296"; ink = "#ffffff"; break;
      case "zc": top = "#d0a8ff"; mid = "#8c55d8"; bot = "#6a3cae"; ink = "#ffffff"; break;
      default: top = Kit.Tan2; mid = Kit.Tan; bot = "#8a6440"; ink = "#2a1a0c"; break;
    }
    bool clicked = !disabled && P.HitBox(key, r);
    bool down = !disabled && P.DownBox(key);
    double dy = down ? 1 : 0;
    K.G.GlobalAlpha = disabled ? 0.45 : 1;
    K.Rect(new Box(r.X - 2, r.Y - 2 + dy, r.W + 4, r.H + 4), Kit.Wd0);
    K.Rect(new Box(r.X, r.Y + dy, r.W, r.H), mid);
    K.Rect(new Box(r.X, r.Y + dy, r.W, Math.Round(r.H * 0.15)), top);
    K.Rect(new Box(r.X, r.Y + dy + r.H - Math.Round(r.H * 0.18), r.W, Math.Round(r.H * 0.18)), bot);
    if (bg != null) {   // своя заливка: блик и тень полупрозрачными полосами
      K.Rect(new Box(r.X, r.Y + dy, r.W, Math.Round(r.H * 0.15)), "rgba(255,255,255,0.3)");
      K.Rect(new Box(r.X, r.Y + dy + r.H - Math.Round(r.H * 0.18), r.W, Math.Round(r.H * 0.18)), "rgba(0,0,0,0.25)");
    }
    if (down) { K.G.FillStyle = "rgba(255,255,255,0.18)"; K.G.FillRect(r.X, r.Y + dy, r.W, r.H); }
    K.Label(label, r.Cx, r.Cy + dy, K.Hand(size, 600), ink, "center", "middle");
    K.G.GlobalAlpha = 1;
    if (clicked && K.Sound != null) K.Sound("click");
    return clicked;
  }
  double G3BtnW(string label, double size = 16) { return Math.Max(54, K.Measure(label, K.Hand(size, 600)) + 22); }

  // Строка без иконки (.questrow): название, описание (разметка), справа — подписи и кнопки; on — золотая обводка (.qactive).
  // Подпись RowWidget.Label: Kind вида «#hex» — её цвет (иначе приглушённый).
  void G3Row(string key, string title, string desc, IList<RowWidget> right, bool on) {
    double W = P.Inner, rw = 0;
    var widths = new List<double>();
    foreach (var w in right) {
      double ww = w.Button ? G3BtnW(w.Text) : K.Measure(w.Text, K.Hand(15, 700)) + 4;
      widths.Add(ww); rw += ww + 8;
    }
    double tw = Math.Max(80, W - 24 - rw - 4);
    double dh = string.IsNullOrEmpty(desc) ? 0 : RichText.Draw(K, desc, 0, 0, tw, 15, "#c9c0dc", "left", false, 1.2);
    double h = Math.Max(52, 9 + 22 + dh + 9);
    P.Block(key, h, (b) => {
      K.Rect(new Box(b.X - 2, b.Y - 2, b.W + 4, b.H + 4), Kit.Wd0); K.Rect(b, "#2a1d14"); K.Border(b, 2, "#5e432b");
      if (on) K.Border(b.Inset(2), 2, Kit.Gold);
      K.Label(title, b.X + 12, b.Y + 9 + 11, K.Hand(17, 700), Kit.Text, "left", "middle");
      if (dh > 0) RichText.Draw(K, desc, b.X + 12, b.Y + 9 + 22, tw, 15, "#c9c0dc", "left", true, 1.2);
      double x = b.R - 12;
      for (int i = right.Count - 1; i >= 0; i--) {
        var w = right[i]; double ww = widths[i]; x -= ww;
        if (w.Button) { if (G3Btn(key + ":" + w.Key, new Box(x, b.Cy - 16, ww, 32), w.Text, w.Kind, w.Disabled) && w.OnClick != null) w.OnClick(); }
        else K.Label(w.Text, x + ww, b.Cy, K.Hand(15, 700), w.Kind != null && w.Kind.StartsWith("#") ? w.Kind : Kit.Muted, "right", "middle");
        x -= 8;
      }
    });
  }

  // ---------- питомник (panelPets) ----------
  static string PetSrc(string file) { return "assets/sprites/pets/" + file + ".webp"; }
  void PetRespawn() {
    var w = W; if (w == null) return;
    w.PetCollectR = 0;
    w.Pet = !string.IsNullOrEmpty(Pr.ActivePet) ? Pets.Make(w, Pr.ActivePet) : null;
  }

  // ---------- конюшня (panelStable, respawnHubMount) ----------
  // Во дворе конюшни стоит выбранный маунт.
  void RespawnHubMount() {
    var w = W;
    if (w == null || w.Kind != "hub" || w.Nav.Points["mountYard"] == null) return;
    var p = w.Player;
    if (p.Mount != null) w.Dismount(p, false);
    w.Mounts = new List<Mount>();
    var yard = w.Nav.Points["mountYard"];
    if (!string.IsNullOrEmpty(Pr.Mounts.Active)) w.SpawnMount(Pr.Mounts.Active, yard[0], yard[1]);
  }
  void StableRedo() { Game.Save(); RespawnHubMount(); }
  void DrawStable() {
    var M = D.Sys.Mounts; var own = Pr.Mounts.Owned; string act = Pr.Mounts.Active;
    P.Begin("stable", true);
    P.Head(T("Конюшня"), Wallet());
    P.Text(T("Выбранный маунт ждёт у входа на каждый уровень. Сесть — кнопкой атаки рядом, спешиться — скачком. Удары принимает маунт: когда его прочность кончится, он убежит до конца уровня. В загонах данжа встречаются и чужие маунты."), 16, Kit.Muted, "center");
    foreach (var id in M.KeysCopy()) {
      var m = M[id]; bool have = own.Contains(id), z = m.Currency == "zcoin";
      if (!string.IsNullOrEmpty(m.Season) && !have) continue;   // праздничные — в праздничной лавке
      string mid = id;
      RowWidget btn;
      if (have) btn = act == id ? RowWidget.Label(T("выбран")) : RowWidget.Btn("pick", T("Выбрать"), () => { PF.SetMount(Pr, mid); Snd("pick"); StableRedo(); }, "go");
      else btn = RowWidget.Btn("buy", Js.Str(m.Price) + (z ? " zC" : " ◉"), () => {
        string e = PF.BuyMount(Pr, mid);
        if (e != null) { Say(e); Snd("hurt"); return; }
        Snd("buy"); Say(T("Новый маунт: ") + M[mid].Name); StableRedo();
      }, z ? "zc" : "tan", (z ? Pr.Zcoin : Pr.Coins) < m.Price);
      string speed = Lang == "en" ? Js.Str(m.Speed) : Js.Str(m.Speed).Replace('.', ',');
      string desc = T("Скорость ×") + speed + " · " + T("прочность ") + Js.Str(m.Hp) + (m.Hover ? " · " + T("парит") : "") + "\n" + m.Desc;
      P.Row("m_" + id, RenderExtras.MountIconURL(id), m.Name, null, desc, new[] { btn }, m.Kind == "mech" ? T("механизм") : T("зверь"));
    }
    if (!string.IsNullOrEmpty(act) && P.Button("mNone", T("Ходить пешком"))) { PF.SetMount(Pr, null); Snd("click"); StableRedo(); }
    P.End();
  }

  // ---------- праздничная лавка (panelFest) ----------
  static readonly string[] G3Months = { "января", "февраля", "марта", "апреля", "мая", "июня", "июля", "августа", "сентября", "октября", "ноября", "декабря" };
  void DrawFest() {
    var S = PF.FestSync(Pr);
    if (S == null) { Say(T("Праздник закончился")); Close(); return; }
    var sd = S.Def; double tok = Pr.Fest.Tokens;
    P.Begin("fest", true);
    P.Head(T(sd.Name), sd.Icon + " " + T(sd.TokenName) + ": [b]" + Js.Str(tok) + "[/b]" + T(" · до ") + Js.Str(sd.To[1]) + " " + T(G3Months[(int)sd.To[0] - 1]));
    P.Text(T("Пока идёт праздник, жетоны выпадают из врагов, сундуков комнат и боссов. С началом следующего праздника оставшиеся жетоны сгорают."), 16, Kit.Muted, "center");
    var shop = D.Sys.FestShop;
    for (int i = 0; i < shop.Count; i++) {
      var it = shop[i]; string name, sub = ""; IImage icon; double price; bool have = false;
      if (it.Kind == "mount") { var m = D.Sys.Mounts[sd.Mount]; name = m.Name; icon = RenderExtras.MountIconURL(sd.Mount); price = m.Price; have = Pr.Mounts.Owned.Contains(sd.Mount); sub = m.Desc; }
      else if (it.Kind == "skin") {
        var s = D.Sys.Skins[sd.Skin]; var hero = D.Heroes[Pr.ActiveHero];
        name = T("Скин «") + s.Name + "»"; var fr = Assets.Frame(hero.Sprite, "down", s.Filter); icon = fr != null ? fr.Img : null; price = s.Price;
        have = Pr.Skins.Owned.Contains(sd.Skin); sub = T("для всех героев · надевается у стилиста в городе");
      } else { var def = PF.ItemDefOf(it.Id); name = def.Name + (it.N > 1 ? " ×" + Js.Str(it.N) : ""); icon = UiIcons.Image(it.Id); price = it.Price; }
      int idx = i;
      var btn = have ? RowWidget.Label(T("есть")) : RowWidget.Btn("buy", Js.Str(price) + " " + sd.Icon, () => FestBuyAt(idx, sd), "go", tok < price);
      P.Row("f_" + i, icon, name, null, sub, new[] { btn });
    }
    P.End();
  }
  void FestBuyAt(int i, SeasonDef sd) {
    var it = D.Sys.FestShop[i]; string e = PF.FestBuy(Pr, i);
    if (e != null) { Say(e); Snd("hurt"); return; }
    Snd("buy"); Game.Save();
    Say(it.Kind == "mount" ? T("Новый маунт: ") + D.Sys.Mounts[sd.Mount].Name : it.Kind == "skin" ? T("Скин куплен") : T("Куплено"));
    if (it.Kind == "mount") RespawnHubMount();
  }

  // ---------- автомат удачи (panelLuck) ----------
  internal LuckResult luckLast;
  void DrawLuck() {
    double price = Stations.LUCK_PRICE; var last = luckLast;
    P.Begin("luck");
    P.Head(T("Автомат удачи"), Wallet());
    if (last != null && last.Sym != null) {
      // барабаны: font-size 34px, letter-spacing 10px
      P.Block("reels", 48, (b) => {
        string f = K.Hand(34, 600); double gap = 10, tw = 0;
        var ws = new double[last.Sym.Length];
        for (int i = 0; i < ws.Length; i++) { ws[i] = K.Measure(last.Sym[i], f); tw += ws[i] + (i > 0 ? gap * 2 + K.Measure(" ", f) : 0); }
        double x = b.Cx - tw / 2;
        for (int i = 0; i < ws.Length; i++) {
          if (i > 0) x += gap * 2 + K.Measure(" ", f);
          K.Label(last.Sym[i], x, b.Cy, f, Kit.Text, "left", "middle"); x += ws[i];
        }
      });
      if (last.Err == null && last.Out != null && last.Out.Count > 0) LuckWon(last.Out);
    }
    P.Text(T("Материалы, зелья, семена, корм, жетоны навыка, а если повезёт — оружие вплоть до высшего."), 17, null, "center");
    int hit = P.Buttons("luck", new[] { T("Крутить за ") + Js.Str(price) + " ◉", T("Уйти") }, new[] { "go", "tan" }, new[] { Pr.Coins < price, false }, 48, 18);
    if (hit == 0) {
      var r = Stations.LuckSpin(Pr);
      if (r.Err != null) Say(r.Err);
      else { Snd(r.Tier == "common" ? "coin" : "rare"); Game.Save(); luckLast = r; }
    } else if (hit == 1) { Snd("click"); Close(); }
    P.End();
  }
  // «Выигрыш: [значок] название ×n, …» по центру, с переносом по ширине.
  void LuckWon(List<LuckPrize> prizes) {
    string f = K.Hand(17, 500);
    var segs = new List<KeyValuePair<string, IImage>> { new KeyValuePair<string, IImage>(T("Выигрыш: "), null) };
    for (int i = 0; i < prizes.Count; i++) {
      var o = prizes[i]; var def = PF.ItemDefOf(o.Id);
      segs.Add(new KeyValuePair<string, IImage>((def != null ? def.Name : o.Id) + (o.N > 1 ? " ×" + Js.Str(o.N) : "") + (i < prizes.Count - 1 ? ", " : ""), UiIcons.Image(o.Id)));
    }
    double W0 = P.Inner, ic = 22;
    var lines = new List<List<int>> { new List<int>() }; var lw = new List<double> { 0 };
    for (int i = 0; i < segs.Count; i++) {
      double w = K.Measure(segs[i].Key, f) + (segs[i].Value != null ? ic + 4 : 0);
      if (lw[lw.Count - 1] + w > W0 && lines[lines.Count - 1].Count > 0) { lines.Add(new List<int>()); lw.Add(0); }
      lines[lines.Count - 1].Add(i); lw[lw.Count - 1] += w;
    }
    P.Block("won", lines.Count * 26, (b) => {
      for (int l = 0; l < lines.Count; l++) {
        double x = b.Cx - lw[l] / 2, cy = b.Y + l * 26 + 13;
        foreach (int i in lines[l]) {
          var im = segs[i].Value;
          if (im != null) {
            if (im.Width > 0 && im.Height > 0) { double k = ic / Math.Max(im.Width, im.Height); K.G.DrawImage(im, x + (ic - im.Width * k) / 2, cy - im.Height * k / 2, im.Width * k, im.Height * k); }
            x += ic + 4;
          }
          K.Label(segs[i].Key, x, cy, f, Kit.Text, "left", "middle"); x += K.Measure(segs[i].Key, f);
        }
      }
    });
  }
}

}
