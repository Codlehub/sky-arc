# Sky Arc — Android-приложение для Google Play

Обёртка игры `../SkyArcOnline2D` в Android-приложение на **Capacitor 8.6**. Все файлы игры лежат внутри приложения —
интернет нужен только для покупок zCoin.

| | |
|---|---|
| Название | Sky Arc |
| applicationId | `com.skyarc.game` — **временный**, см. шаг 0 |
| Android | minSdk 24 (Android 7.0), targetSdk / compileSdk 36 (Android 16) |
| Экран | только горизонталь (`sensorLandscape`), во весь экран (панели скрыты, свайп от края показывает их на пару секунд), игра рисуется и под вырезом камеры с учётом `env(safe-area-inset-*)` |
| Покупки | Google Play Billing Library 9.1 через плагин `@capgo/native-purchases` 8.9.10 |
| Вход через Google | плагин `@capgo/capacitor-social-login` 8.7.13 (Credential Manager Android; в сборке только Google — Facebook, Apple, Twitter выключены в `capacitor.config.json`). Работает, когда заданы `net.api` и `net.googleClientId` в `SkyArcOnline2D/data/systems.json`; настройка OAuth-клиентов — `SkyArcOnline2D/server/README.md` → «Вход через Google». Без них все играют гостями |
| «Назад» и сворачивание | плагин `@capacitor/app` 8.1.2: «Назад» работает как Esc (закрыть окно, шаг назад в окне, пауза), на заставке сворачивает игру; при сворачивании игра сохраняется, звук на паузе, бой в данже — на паузе |
| Сборка | Gradle 8.14.3, Android Gradle Plugin 8.13, **JDK 21** |

Как устроено:

```
SkyArcOnline2D/  ──  python tools/build_mobile.py --release  ──►  ../dist/mobile  (~57 МБ, build.release = true)
                                                                        │  npx cap sync android
                                                                        ▼
SkyArcOnline2D-android/android/app/src/main/assets/public  ──  Gradle  ──►  APK / AAB
```

`npm run sync` делает оба шага сразу.

---

## 0. До первой загрузки: идентификатор приложения

`applicationId` — имя пакета в Google Play (`com.skyarc.game` сейчас — заглушка). **После первой загрузки в Play Console
его изменить нельзя**: другое имя — это уже другое приложение. Обычно берут перевёрнутый домен, которым вы владеете
(`com.вашдомен.skyarc`), только латиница, цифры, `_` и точки.

Чтобы поменять — две правки и синхронизация:

1. `android/app/build.gradle` → `applicationId "…"`
2. `capacitor.config.json` → `"appId": "…"`
3. `npm run sync`

`namespace` и папку `java/com/skyarc/game/` с `MainActivity.java` трогать не нужно — они на Google Play не влияют.

---

## 1. Что установить (один раз)

**На этом компьютере уже установлено (12.11.2026)** — ничего ставить не нужно:

| Что | Где |
|---|---|
| Node.js 26, npm, Python 3.14 + Pillow | в системе |
| JDK 21 (Microsoft OpenJDK 21.0.13) | `%LOCALAPPDATA%\Android\jdk-21` |
| Android SDK: Platform 36, Build-Tools 36.0.0, Platform-Tools, cmdline-tools; лицензии приняты | `%LOCALAPPDATA%\Android\Sdk` |
| путь к SDK для Gradle | `android/local.properties` (`sdk.dir=C:/Users/torej/AppData/Local/Android/Sdk`) |

Системные переменные не менялись. В системе по-прежнему стоит JDK 11 (он первый в `PATH`), поэтому **в каждом новом
терминале перед сборкой** укажите JDK 21:

```powershell
$env:JAVA_HOME = "$env:LOCALAPPDATA\Android\jdk-21"
```

(в `cmd`: `set JAVA_HOME=%LOCALAPPDATA%\Android\jdk-21`). Чтобы не повторять — один раз
`setx JAVA_HOME "%LOCALAPPDATA%\Android\jdk-21"` и новый терминал; на программы, которым нужен JDK 11, это может повлиять.
`adb` лежит в `%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe` (добавьте эту папку в `PATH` или пишите полный путь).

Если ставить на другом компьютере:

**Вариант А — Android Studio (проще).** Поставит JDK 21 (папка `jbr`) и SDK:

```bash
winget install Google.AndroidStudio
```

Запустить Android Studio → мастер первого запуска (Standard) → **More Actions → SDK Manager**:
- SDK Platforms: **Android 16 (API 36)**;
- SDK Tools: **Android SDK Build-Tools 36**, **Android SDK Platform-Tools**, **Android SDK Command-line Tools (latest)**.

SDK встанет в `C:\Users\torej\AppData\Local\Android\Sdk`.

**Вариант Б — без Android Studio:**

```bash
winget install Microsoft.OpenJDK.21
```

Затем скачать «Command line tools only» с https://developer.android.com/studio#command-tools, распаковать в
`%LOCALAPPDATA%\Android\Sdk\cmdline-tools\latest\` и выполнить:

```bash
sdkmanager "platforms;android-36" "build-tools;36.0.0" "platform-tools"
```

**Переменные окружения** (один раз, PowerShell; потом открыть новый терминал):

```powershell
setx JAVA_HOME "C:\Program Files\Android\Android Studio\jbr"      # вариант А; для варианта Б — папка JDK 21
setx ANDROID_HOME "$env:LOCALAPPDATA\Android\Sdk"
```

Вместо `ANDROID_HOME` можно создать файл `android/local.properties` (Android Studio создаёт его сама):

```
sdk.dir=C\:\\Users\\torej\\AppData\\Local\\Android\\Sdk
```

Проверка: `java -version` должна показать 21.

---

## 2. Кириллица в пути

Проект лежит в `D:\clode\Персонажи комикс\…`. Android Gradle Plugin на Windows по умолчанию отказывается собирать
проекты с не-ASCII путём; в `android/gradle.properties` уже стоит `android.overridePathCheck=true` — с ним отладочный
APK собрался прямо из этой папки (предупреждение «overridePathCheck is experimental» можно не замечать). Если сборка всё же падает на путях (ошибки `aapt2`, «file not found» с искажёнными буквами), соберите через
виртуальный диск с латинским путём:

```bash
subst S: "D:\clode\Персонажи комикс"
```

и дальше работайте из `S:\SkyArcOnline2D-android` (все команды ниже — те же). Убрать диск: `subst S: /d`.

---

## 3. Веб-часть → Android-проект

```bash
cd "D:\clode\Персонажи комикс\SkyArcOnline2D-android"
npm install
npm run sync
```

- `npm install` — один раз (и после изменения `package.json`).
- `npm run sync` = `python ../SkyArcOnline2D/tools/build_mobile.py --release` + `npx cap sync android`.
  Запускать **после любой правки игры** — иначе в приложении останется старая версия.
- Если меняли JSON-данные или переводы игры — сначала в `SkyArcOnline2D`: `python tools/pack_data.py`
  (`build_mobile.py --release` и так пересобирает бандл из JSON, но `data/bundle.js` для браузера обновит только `pack_data.py`).
- Иконки и заставка уже сгенерированы из `SkyArcOnline2D/assets/icons/app-512.png`. После замены картинки:
  `npm run icons`.

### Выпуск и тестовые режимы

`--release` собирает бандл с `build.release = true`, не трогая `data/systems.json` (там для разработки остаётся `false`).
В выпуске:
- нет «Режима тестирования» (бесконечные деньги, все уровни открыты) — ни в кристалле, ни в настройках; флаги
  `devMoney`/`devUnlock` принудительно выключаются даже в старом сохранении;
- нет тестового провайдера и окна тестовой оплаты: в приложении — только Google Play, в браузере — «Покупки сейчас
  недоступны»;
- отладка WebView выключена (`webContentsDebuggingEnabled: false`).

Проверить, что в приложение ушёл выпуск:

```bash
findstr /C:"\"build\":{\"release\":true}" android\app\src\main\assets\public\data\bundle.js
```

`npm run build:web:dev` + `npx cap sync android` — сборка с тестовыми режимами для отладки на своём телефоне.
**Такую сборку в Google Play не загружать.**

---

## 4. Отладочный APK

```bash
cd android
gradlew.bat assembleDebug
```

Результат: `android\app\build\outputs\apk\debug\app-debug.apk` (~62 МБ). Первая сборка скачивает Gradle и зависимости
и идёт ~15 минут, следующие — 1–2 минуты. Установить на телефон с включённой отладкой по USB:

```bash
%LOCALAPPDATA%\Android\Sdk\platform-tools\adb.exe install -r app\build\outputs\apk\debug\app-debug.apk
```

Или из Android Studio: `npm run open` → кнопка Run.

Что проверить на телефоне: плавность (FPS) и управление; звук; свернуть игру в данже → музыка стихла, при возврате —
пауза; «Назад» (кнопка или свайп от края) закрывает окна и ставит паузу, на заставке сворачивает игру; закрыть игру
из списка приложений и открыть снова — прогресс на месте; вырез камеры не закрывает кнопки.

Покупки в APK, поставленном через adb, работают только после того, как приложение с этим `applicationId` загружено
в Play Console хотя бы на внутреннее тестирование и товары созданы (шаги 7–8). Надёжнее проверять покупки,
установив приложение из трека внутреннего тестирования.

---

## 5. Ключ загрузки (один раз)

Google Play сам подписывает приложение для пользователей (Play App Signing — обязателен для новых приложений), а вы
подписываете AAB **ключом загрузки**. Создать его (`keytool` есть в JDK: `%JAVA_HOME%\bin\keytool.exe`):

```bash
keytool -genkeypair -v -keystore D:\keys\skyarc-upload.jks -keyalg RSA -keysize 2048 -validity 10000 -alias upload
```

- Храните `.jks` **вне** папки проекта, в пути без кириллицы, и сделайте резервную копию (облако/флешка) вместе с паролями.
  Потерянный ключ загрузки можно сбросить через поддержку Play Console, но это займёт дни.
- Скопируйте `android/keystore.properties.example` в `android/keystore.properties` и впишите:

```
storeFile=D:/keys/skyarc-upload.jks
storePassword=…
keyAlias=upload
keyPassword=…
```

`keystore.properties`, `*.jks` и `*.keystore` исключены в `android/.gitignore`. Не отправляйте их никому.

---

## 6. Подписанный AAB для Google Play

1. В `android/app/build.gradle` увеличьте `versionCode` (каждая загрузка — на 1 больше: 1, 2, 3…) и при желании
   `versionName` («1.0.1»).
2. Соберите:

```bash
cd "D:\clode\Персонажи комикс\SkyArcOnline2D-android"
npm run sync
cd android
gradlew.bat bundleRelease
```

Результат: `android\app\build\outputs\bundle\release\app-release.aab` (~55 МБ; лимит Google Play для AAB — 200 МБ
на загрузку). Если `keystore.properties` нет, AAB получится неподписанным и Play Console его не примет.

Нативных `.so`-библиотек в приложении нет, поэтому требование Google о поддержке страниц памяти 16 КБ выполняется само.

---

## 7. Google Play Console

1. **Аккаунт разработчика** (разовый взнос $25): https://play.google.com/console. Для **личных** аккаунтов, созданных
   после 13.11.2023: прежде чем выпустить игру для всех, нужен закрытый тест — **не меньше 12 тестировщиков, подключённых
   без перерыва 14 дней**. Заложите эти две недели в план. На аккаунты организаций (нужен D-U-N-S) это не распространяется.
2. **Создать приложение**: название «Sky Arc», язык по умолчанию, тип — **Игра**, **Бесплатное** (покупки внутри не мешают).
3. **Target API**: с 31.08.2026 новые приложения и обновления обязаны иметь targetSdk 36 (Android 16) — так и стоит.
4. **Политика конфиденциальности** — Play Console требует публичную ссылку (Google Sites, GitHub Pages, свой сайт).
   Что в ней написать, зависит от того, подключён ли сервер игры (`SkyArcOnline2D/data/systems.json` → `net.api`):
   - **сервер не подключён** (`api` пустой — так сейчас): сохранение хранится только на устройстве; аккаунтов, рекламы
     и аналитики нет; покупки zCoin обрабатывает Google Play, разработчик данных карт не получает; контакт (e-mail);
   - **сервер подключён**: дополнительно — анонимный id установки; баланс zCoin на сервере, общий для приложений игры под этой записью; облачная копия сохранения (прогресс игры), привязанная
     к случайному коду восстановления, без имени и почты; анонимная статистика (начало и конец забегов, уровни, смерти,
     покупки zCoin без платёжных данных) и отчёты о сбоях — по умолчанию выключены, игрок включает их сам: Настройки → «Данные»;
     где стоит сервер и сколько хранятся данные (`EVENTS_KEEP_DAYS` в `server/README.md`); как удалить аккаунт
     (в игре: Настройки → «Данные» → «Удалить аккаунт»; Google просит ещё и веб-страницу с тем же — укажите e-mail на странице политики);
   - **включён вход через Google** (`net.googleClientId`): дополнительно — адрес e-mail и имя аккаунта Google игрока, который
     вошёл через Google: сервер обрабатывает их при входе, но не хранит (хранит зашифрованную привязку); показываются на устройстве;
     вход необязателен (можно играть гостем); выйти — Настройки → «Данные» → «Выйти».
5. **Безопасность данных (Data safety)**:
   - **сервер не подключён**: «данные не собираются и не передаются» — сохранение локальное, нет рекламы, аналитики и входа.
     Покупки проходят через Google Play Billing; сверьтесь со справкой Google о данных, которые обрабатывает сам Google Play.
   - **сервер подключён**: «Данные собираются»: *Действия в приложении* (статистика забегов), *Сведения о работе приложения →
     Журналы сбоев*, *Идентификаторы устройства или другие* (анонимный id установки), *Другие данные* (облачное сохранение).
     Цель — аналитика и работа функций приложения; данные не передаются третьим лицам; шифруются при передаче (только HTTPS);
     сбор статистики необязателен (выключается в настройках). Перед этим уберите `cleartext` и `allowMixedContent`
     из `capacitor.config.json` (см. `SkyArcOnline2D/server/README.md`).
   - **включён вход через Google**: ещё *Личная информация → Адрес электронной почты* и *Имя* — цель «Управление аккаунтом»,
     сбор необязателен (игра доступна гостем), третьим лицам не передаётся.
6. **Доступ к приложению**: всё доступно без входа в аккаунт (можно играть гостем; вход через Google необязателен).
7. **Реклама**: «Нет».
8. **Возрастной рейтинг (анкета IARC)**: мультяшное фэнтези-насилие (бои с монстрами и боссами);
   покупки внутри приложения — **да**; **покупка случайных предметов за деньги — нет** (с 24.11 случайного сундука
   за zCoin нет: за zCoin продаются только сундуки с известным содержимым, случайные сундуки алтаря — только за игровые
   монеты, шансы видны до открытия). Магазин покажет пометку «Внутриигровые покупки».
9. **Целевая аудитория**: если отметить детей младше 13 лет, игра попадёт под программу Families с более строгими
   правилами (в т. ч. для случайных платных предметов). Если игра не для детей — выбирайте 13+.
10. **Страница в магазине**: краткое описание (до 80 символов), полное (до 4000), иконка 512×512 —
    `SkyArcOnline2D/assets/icons/app-512.png`, баннер 1024×500, минимум 2 скриншота телефона (горизонтальные, например
    1920×1080), категория «Игры → Ролевые» или «Экшен».
11. **Загрузка**: Тестирование → Внутреннее тестирование → Создать выпуск → загрузить `app-release.aab` → добавить
    тестировщиков (e-mail) → разослать ссылку-приглашение. Потом — закрытый тест (п. 1) и рабочая версия.

---

## 8. Товары zCoin (in-app products)

Создавать после первой загрузки AAB (Play Console разрешает товары только приложению, в котором уже есть Billing).
**Монетизация → Товары → Разовые продукты (In-app products)**. Идентификаторы должны **точно** совпадать с `sku`
в `SkyArcOnline2D/data/systems.json` → `zcoinPacks`:

| Product ID | Выдаётся | Цена (в игре для теста) |
|---|---|---|
| `zcoin_100`  | 100 zC | $0.99 |
| `zcoin_550`  | 500 + 50 = 550 zC | $4.99 |
| `zcoin_1200` | 1000 + 200 = 1200 zC | $9.99 |
| `zcoin_2600` | 2000 + 600 = 2600 zC | $19.99 |
| `zcoin_7000` | 5000 + 2000 = 7000 zC | $49.99 |

- Для каждого: название и описание, вариант покупки «Купить», цена (Play пересчитает в местные валюты) — и **активировать**.
- Отдельной галочки «расходуемый» в Play нет: игра сама закрывает (consume) покупку после выдачи, поэтому пак можно
  покупать снова.
- В игре показывается цена из Google Play в валюте игрока; поле `price` в `systems.json` используется только тестовой
  оплатой в браузере.
- Удалённый ID нельзя создать заново — не удаляйте товары, а деактивируйте.
- Новый пак: добавить в `zcoinPacks` (sku, zc, bonus, price) → `python tools/pack_data.py` → товар с тем же ID
  в Play Console → `npm run sync` → новая сборка.

### Проверка покупок

1. **Настройка → Тестирование лицензий**: добавить Gmail-аккаунты тестировщиков. Им доступны тестовые способы оплаты —
   деньги не списываются.
2. Установить игру из ссылки внутреннего тестирования под этим аккаунтом.
3. Проверить:
   - покупка каждого пака → «Зачислено: +N zC»;
   - отмена в окне Google Play → ничего не начислено, без сообщения об ошибке;
   - «Тестовая карта, медленная» → «Оплата ещё не подтверждена…», zCoin приходят после подтверждения, при возврате в игру;
   - закрыть игру сразу после оплаты → zCoin начисляются при следующем запуске;
   - «Восстановить покупки» в магазине zCoin.

---

## 9. Как устроены покупки (для доработок)

- `SkyArcOnline2D/src/platform/payments.js` — `SA.Payments.playProvider`: тот же интерфейс, что у тестового провайдера.
  `src/main.js` выбирает провайдер: в приложении (есть мост Capacitor и плагин `NativePurchases`) — Google Play,
  в браузере — тестовый, в браузерном выпуске — никакого.
- Порядок: оплата в Google Play → `Game.deliverOrder` (начислить и сохранить) → `finish` → `consumePurchase`.
  Если связь оборвалась до consume, покупка остаётся в Google Play и выдаётся при следующем запуске или возврате в игру;
  второго начисления не будет — `Profile.applyPurchase` помнит номера заказов. Без consume за 3 дня Google сам вернёт деньги.
- `capacitor.config.json` → `NativePurchases.autoFinishTransactions: false` — **не менять**: иначе плагин сам закроет
  покупку до того, как игра начислит zCoin.
- Вызовы плагина идут строго по очереди: плагин на каждый вызов открывает и закрывает общее соединение с Google Play.
- Проверка покупок на сервере — по желанию: `systems.json` → `net.verifyPurchases: true` и задан `net.api`. Тогда заказ
  выдаётся только после ответа сервера (`server/purchases.js` проверяет `purchaseToken` через Google Play Developer API
  сервисным аккаунтом и не даёт выдать один токен дважды). Сервер не ответил — покупка ждёт и выдаётся при следующей
  синхронизации; сервер отклонил — игрок видит, что Google вернёт деньги в течение 3 дней. Без этого флага проверка —
  только на устройстве, как раньше. До включения проверьте на настоящей тестовой покупке: работа против Google
  проверялась только на заглушке (`tools/purchase_test.js`). Возвраты денег (refund) игра не отзывает.
- Тест без телефона: `node tools/modes_test.js` в `SkyArcOnline2D` — разделы «Google Play» (заглушка плагина) и «выпуск».

---

## 10. Что где

| Файл | Что в нём |
|---|---|
| `capacitor.config.json` | appId, название, папка веб-части (`../dist/mobile`), настройки SystemBars и плагина покупок |
| `package.json` | версии Capacitor и плагина; команды `sync`, `build:web`, `build:web:dev`, `icons`, `open` |
| `tools/make_icons.py` | иконки и заставка из `app-512.png` |
| `android/app/build.gradle` | applicationId, versionCode/versionName, подпись из `keystore.properties` |
| `android/app/src/main/AndroidManifest.xml` | горизонталь, `appCategory="game"` (на планшетах с Android 16 игры не принуждают к повороту) |
| `android/app/src/main/java/com/skyarc/game/MainActivity.java` | режим «во весь экран» |
| `SkyArcOnline2D/src/platform/mobile.js` → `onBack`, `onLifecycle` | «Назад» и сворачивание (через плагин App); обработчики — в `src/main.js`, `ui.back()` / `ui.autoPause()` в `src/ui/ui.js` |
| `android/app/src/main/res/values/styles.xml`, `colors.xml` | фон #241F52 вместо белой вспышки, вырез камеры |
| `android/app/src/main/assets/public` | копия `dist/mobile` — создаётся `npm run sync`, руками не править |

Обновить Capacitor или плагин: поменять версии в `package.json` (плагин — той же major-версии, что Capacitor) →
`npm install` → `npm run sync`.

---

## Если что-то не так

| Симптом | Что делать |
|---|---|
| `Unsupported class file major version`, `requires Java 17/21`, `invalid source release: 21` | `JAVA_HOME` → JDK 21 (шаг 1), новый терминал |
| `SDK location not found` | `ANDROID_HOME` или `android/local.properties` (шаг 1) |
| `Your project path contains non-ASCII characters`, ошибки `aapt2` с путями | шаг 2 (`subst`) |
| В игре старая версия | забыли `npm run sync` перед сборкой |
| Цены в магазине «…», покупка «не прошла» | товары не созданы или не активны; игра установлена не из Google Play; аккаунт не добавлен в тестировщики лицензий |
| В приложении виден «Режим тестирования» | собрано через `build:web:dev`; пересобрать через `npm run sync` |
