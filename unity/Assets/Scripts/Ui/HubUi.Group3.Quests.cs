// Группа 3: журнал заданий и его мини-игры (порт panelQuests, cookGame, lessonGame из src/ui/ui.js).
using System;
using System.Collections.Generic;
using SkyArc.Core;
using SkyArc.Gfx;
using static SkyArc.Core.I18n;
using PF = SkyArc.Core.ProfileService;

namespace SkyArc.Ui {

public sealed partial class HubUi {
  // ---------- журнал заданий (panelQuests) ----------
  string QuestRewardText(QuestReward r) {
    var l = new List<string>();
    if (U.Truthy(r.Coins)) l.Add(Js.Str(r.Coins) + " ◉");
    if (U.Truthy(r.Feed)) l.Add(T("корм ×") + Js.Str(r.Feed));
    if (U.Truthy(r.Potion)) l.Add(T("зелье ×") + Js.Str(r.Potion));
    if (U.Truthy(r.Token)) l.Add(T("жетон ×") + Js.Str(r.Token));
    if (U.Truthy(r.Mat)) l.Add(T("материал ×") + Js.Str(r.Mat));
    if (!string.IsNullOrEmpty(r.Pet)) l.Add(T("питомец: ") + D.Sys.Pets[r.Pet].Name);
    return string.Join(", ", l);
  }
  // ---------- готовка (cookGame): три нажатия, пока метка в зелёной зоне ----------
  internal bool cookOn;
  internal int cookRound, cookOk;
  internal double cookT, cookZone = 35;
  internal double CookPos { get { return 50 + 50 * Math.Sin(cookT * 3.4); } }
  void CookPlace() { cookZone = 15 + U.Random() * 55; }
  void CookStart() {
    cookOn = true; cookRound = 0; cookOk = 0; cookT = 0; cookZone = 35;
    Switch("cook");
    CookPlace();
  }
  void DrawCook() {
    if (!cookOn) CookStart();
    cookT += 0.016;   // requestAnimationFrame: шаг на кадр, как в JS
    P.Begin("cook");
    P.Head(T("Обед для кузнеца"), T("Нажимайте, когда метка в зелёной зоне"));
    P.Gap(6);
    double zone = cookZone, pos = CookPos;
    P.Block("track", 34, (b) => {
      K.Rect(b, "#1a1228");
      K.Rect(new Box(b.X + b.W * zone / 100, b.Y, b.W * 0.2, b.H), "#2e9d5f");
      K.Rect(new Box(b.X + b.W * pos / 100 - 3, b.Y, 6, b.H), "#ffcf4a");
    });
    P.Gap(6);
    if (P.Button("ckBtn", T("Помешать!"), "go", false, 52, 20)) {
      double p = CookPos;
      if (p >= cookZone && p <= cookZone + 20) { cookOk++; Snd("coin"); } else Snd("hurt");
      cookRound++;
      if (cookOk >= 3) { P.End(); Close(); Quests.Complete(Game, "cook"); return; }
      if (cookRound >= 5) { cookRound = 0; cookOk = 0; Say(T("Подгорело! Ещё раз")); }
      CookPlace();
    }
    P.Text(T("Удачно: ") + cookOk + T(" · попытка ") + (cookRound + 1) + T(" из 5"), 14, Kit.Muted, "center");
    P.End();
  }

  // ---------- урок стихий (lessonGame): пять вопросов, можно ошибаться ----------
  internal List<LessonQuestion> lessonQs;
  internal int lessonI;
  internal readonly HashSet<string> lessonWrong = new HashSet<string>();
  void LessonStart() {
    lessonQs = Quests.LessonQuestions(D, 5); lessonI = 0; lessonWrong.Clear();
    Switch("lesson");
  }
  void DrawLesson() {
    if (lessonQs == null) LessonStart();
    if (lessonQs.Count == 0) { Close(); return; }
    var q = lessonQs[lessonI];
    P.Begin("lesson");
    P.Head(T("Урок стихий"), T("Вопрос ") + (lessonI + 1) + T(" из ") + lessonQs.Count);
    // «Что эффективнее против стихии [плашка стихии]?»
    var el = D.Elements[q.Target];
    string pre = T("Что эффективнее против стихии "), f = K.Hand(17, 500), fc = K.Hand(14, 800);
    double w1 = K.Measure(pre, f), wc = K.Measure(el.Name, fc) + 12, w2 = K.Measure("?", f);
    if (w1 + wc + w2 <= P.Inner) P.Block("q", 28, (b) => {
      double x = b.Cx - (w1 + wc + w2) / 2;
      K.Label(pre, x, b.Cy, f, Kit.Text, "left", "middle"); x += w1;
      K.Rect(new Box(x, b.Cy - 10, wc, 20), el.Color); K.Label(el.Name, x + 6, b.Cy, fc, "#111111", "left", "middle"); x += wc;
      K.Label("?", x, b.Cy, f, Kit.Text, "left", "middle");
    });
    else P.Text(pre + "[b][c=" + el.Color + "]" + el.Name + "[/c][/b]?", 17, null, "center");
    // .quiz: кнопки стихий в ряд с переносом, по центру
    double W0 = P.Inner, gap = 8, bh = 40;
    var ws = new List<double>(); var rowOf = new List<int>(); var rowW = new List<double> { 0 };
    foreach (var k in q.Options) {
      double w = K.Measure(D.Elements[k].Name, K.Hand(17, 600)) + 32;
      double cur = rowW[rowW.Count - 1];
      if (cur > 0 && cur + gap + w > W0) rowW.Add(0);
      rowW[rowW.Count - 1] += (rowW[rowW.Count - 1] > 0 ? gap : 0) + w;
      ws.Add(w); rowOf.Add(rowW.Count - 1);
    }
    P.Gap(4);
    string picked = null;
    P.Block("quiz", rowW.Count * (bh + gap) - gap, (b) => {
      var xs = new double[rowW.Count];
      for (int r = 0; r < rowW.Count; r++) xs[r] = b.Cx - rowW[r] / 2;
      for (int i = 0; i < q.Options.Count; i++) {
        string k = q.Options[i]; int r = rowOf[i];
        var box = new Box(xs[r], b.Y + r * (bh + gap), ws[i], bh); xs[r] += ws[i] + gap;
        if (G3Btn("a_" + k, box, D.Elements[k].Name, "tan", lessonWrong.Contains(k), 17, D.Elements[k].Color)) picked = k;
      }
    });
    P.End();
    if (picked == null) return;
    if (picked != q.Right) { Snd("hurt"); Say(T("Подсказка: окно стихий — кнопка K")); lessonWrong.Add(picked); return; }
    Snd("coin");
    if (++lessonI >= lessonQs.Count) { Close(); Quests.Complete(Game, "lesson"); }
    else lessonWrong.Clear();
  }
}

}
