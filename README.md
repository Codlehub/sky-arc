# Sky Arc

Пиксельная 2D action RPG с видом сверху для Android, Windows и браузера. Игрок проходит процедурные подземелья, побеждает боссов и прокачивает героев в лобби. В игре 5 этажей, 25 уровней и 25 боссов, 10 героев, 105 видов оружия, 12 стихий и кооператив на 2–4 игрока по сети. Языки: русский, казахский, английский. Возраст 6+.

**Версия для выпуска в Google Play** — код по состоянию на 03.12.2026, сборка от 18.12.2026: `build.release = true`, «Режима тестирования» нет, адрес сервера не задан.

## Скачать

Готовый APK лежит в разделе **[Releases](../../releases)**. Это Unity-версия, сборка выпуска, подписана отладочным ключом: годится для установки и теста на телефоне, но не для загрузки в Google Play (см. ниже).

## Что в репозитории

| Папка | Что это |
|---|---|
| `index.html`, `src/`, `css/`, `data/`, `assets/` | веб-версия игры (HTML5 canvas, JavaScript без библиотек); `assets/` — только то, что игра загружает |
| `unity/` | Unity-версия (Unity 6000.2.2f1, C#): точный перенос логики и отрисовки, тесты кадр в кадр с веб-версией |
| `android-app/` | Android-обёртка веб-версии на Capacitor 8 (Google Play Billing, вход через Google) |
| `server/` | сервер игры на Node.js 18+ без зависимостей: кооператив, рекорды, облачные сохранения, общий zCoin, проверка покупок, аналитика |
| `site_vercel/` | сайт пополнения zCoin (https://sky-arc-topup.vercel.app, сейчас выключен) |
| `tools/` | упаковка данных, сборки, проверки (`*_test.js`), нарезка арта |
| `docs/` | документация: главный документ, документы простыми словами, полные справочники, графика для Google Play |

Видео-исходники анимаций, исходники арта, ключи и сохранения игроков в репозиторий не входят.

## Запуск веб-версии

Откройте `index.html` в Chrome или Edge: данные уже упакованы в `data/bundle.js`. Если браузер блокирует файлы, запустите `start_server.bat` (нужен Python) и откройте http://localhost:8765.

Режим тестирования (бесконечные деньги, все уровни) включается в `data/systems.json`: `"build": {"release": false}`, затем `python tools/pack_data.py`.

## Сборка

- **Данные** после правки `data/*.json`: `python tools/pack_data.py`.
- **Unity APK / AAB**: `python tools/unity_sync.py <папка проекта Unity> --release`, затем в редакторе «Sky Arc → Собрать APK» или `-executeMethod SkyArc.EditorTools.SkyArcBuild.BuildAndroid -skyarcOut <файл.apk>`. Для Google Play добавьте `-skyarcAab -skyarcId <имя пакета>` и ключ загрузки в переменных `SKYARC_KEYSTORE`, `SKYARC_KEYSTORE_PASS`, `SKYARC_KEY`, `SKYARC_KEY_PASS`.
- **Android-обёртка**: в `android-app/` выполните `npm install`, потом `npm run sync` и `cd android && gradlew.bat bundleRelease` (нужны JDK 21 и Android SDK, ключ — в `android/keystore.properties`).
- **Сервер**: `node server/coop_server.js` (порт 8790), размещение на VPS — `server/deploy/setup.sh`. Адрес вписывается в `data/systems.json` → `net.url`, `net.api`.
- **Проверки**: `node tools/sim_test.js`, `walk_test.js`, `modes_test.js` и другие `tools/*_test.js`; Unity — `dotnet run` в `unity/Tests~`.

## Перед загрузкой в Google Play

1. Выбрать окончательное имя пакета (после первой загрузки его не поменять).
2. Создать ключ загрузки и собрать подписанный AAB в режиме выпуска.
3. Подключить постоянный сервер или выпускать без сетевых функций.
4. Опубликовать политику конфиденциальности (`docs/Политика конфиденциальности — черновик.md`) и пройти закрытый тест.

Подробно — `docs/Документы простыми словами/05 Выпуск в Google Play.md`.

## Документация

Начните с `docs/00 Главный документ.md`. Та же документация есть на Google Диске, начать с [главного документа](https://docs.google.com/document/d/1P3UMBdV6mWOgNjGs10rsRAqQf6Yz9FW_raxxXWOrHDQ/edit).

## Права

© 2026 авторы Sky Arc. Все права защищены: код, арт, музыка и тексты открыты для просмотра, но не для копирования, изменения или распространения без разрешения. Шрифты распространяются по лицензии SIL OFL (`assets/fonts`), сторонние библиотеки — по своим лицензиям (`assets/licenses`).
