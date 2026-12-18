# 06 · Unity-версия

🏠 [Все документы](https://drive.google.com/drive/folders/1FbHVn-3YpCcI0YCanmcGIvB41YynIdPK) — там лежит главный документ · ➡️ Дальше: [07 История изменений](https://docs.google.com/document/d/1J2EkXOBrmF0TtUF4A4zvWMsr0k7qsbqFtzV-PAoa8kU/edit)

*Читать 3 минуты. Обновлено 8 декабря 2026.*

---

## Коротко

- Игру сначала сделали как **веб-версию** (браузер, JavaScript), а потом **полностью перенесли в Unity** (C#).
- Unity-версия играется **точно так же, кадр в кадр**: это проверено тестами.
- Сейчас **Unity — основная версия**: она быстрее на планшетах, и все свежие сборки для Android и Windows сделаны на ней.

---

## Зачем две версии

| | Веб-версия | Unity-версия |
|---|---|---|
| Где работает | браузер, Android через обёртку | Android, Windows |
| Скорость на планшете | ниже | **57 кадров в секунду**, максимум экрана |
| Роль сейчас | исходник: новые правила сначала пишутся здесь | основная для выпуска |
| Имя приложения на Android | `com.skyarc.game` | `com.skyarc.unity` |

Обе версии пользуются одним сервером, поэтому веб-игрок и Unity-игрок могут играть в одной комнате кооператива.

---

## Как вносить изменения

1. Изменить правило в веб-версии.
2. Так же изменить его в Unity-версии.
3. Запустить тесты: они сравнят, одинаково ли играют обе версии.
4. Перенести файлы в Unity-проект и собрать.

---

## Что проверяют тесты

- **Логика**: 49 полных забегов, 217 тысяч кадров совпадают с веб-версией бит в бит.
- **Картинка**: 62 миллиона команд рисования, расхождений 0.
- **Окна**: автомат открывает каждое окно и нажимает все кнопки.
- **Сеть**: облако, вход, покупки и кооператив, в том числе вместе с веб-версией.

---

## Скорость (замер 1 декабря, планшет на Unisoc T616)

Лобби, город и бой — 57 кадров в секунду, это максимум экрана. Вход в лобби — 0,1 секунды, начало уровня — 0,14 секунды. Рывков нет.

---

## Для разработчика

- Код: `SkyArcOnline2D/unity/Assets`. `Scripts/Core` — логика (перенос `src/core`), `Render` — отрисовка, `Gfx` — слой рисования как canvas, `Unity` — экран, звук, ввод, сохранение, `Ui` — HUD и окна, `Editor` — меню «Sky Arc». Android-плагины: `SkyArcBilling.java` (покупки), `SkyArcGoogle.java` (вход).
- Проект для сборок: `D:\Unity\Projects\SkyArc2D_build`. Пакет для импорта: `SkyArc2D.unitypackage` (27.11). Unity 6000.2.2f1, нужен модуль Android (NDK r27c).
- Перенос в проект: `python tools/unity_sync.py D:\Unity\Projects\SkyArc2D_build [--release]`.
- Сборка: меню «Sky Arc → Собрать APK» или `-executeMethod SkyArc.EditorTools.SkyArcBuild.BuildAndroid -skyarcOut <файл.apk>`; Windows — `BuildWindows`; AAB — `-skyarcAab -skyarcId <имя пакета>`.
- Тесты: в `unity/Tests~` — `dotnet run --project SkyArc.Tests -c Release -- all`, `SkyArc.RenderTests -- all`, `SkyArc.UiTests -- --checks1…5`; сеть — `node tools/unity_online_test.js`.
- Замер на планшете: `adb shell "am start -n com.skyarc.unity/com.unity3d.player.UnityPlayerGameActivity -e unity '-skyarcBench /sdcard/Android/data/com.skyarc.unity/files/bench'"`.

---

➡️ **Дальше:** [07 История изменений](https://docs.google.com/document/d/1J2EkXOBrmF0TtUF4A4zvWMsr0k7qsbqFtzV-PAoa8kU/edit) · 🏠 [Все документы](https://drive.google.com/drive/folders/1FbHVn-3YpCcI0YCanmcGIvB41YynIdPK)
