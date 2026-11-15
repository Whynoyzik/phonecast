# PhoneCast

Экран телефона на компьютере с Windows и в OBS по Wi‑Fi, с минимальной задержкой.
На телефон ничего устанавливать не нужно.

| Телефон | Как работает | Что нужно на телефоне |
|---|---|---|
| iPhone, iPad | AirPlay‑приёмник [UxPlay](https://github.com/FDH2/UxPlay) (GPL‑3) | ничего: «Повтор экрана» в Пункте управления |
| Android 11+ | [scrcpy](https://github.com/Genymobile/scrcpy) (Apache 2.0) по Wi‑Fi | один раз включить «Отладку по Wi‑Fi» и отсканировать QR‑код |
| Android, запасной путь | Miracast, штатный приёмник Windows «Беспроводной дисплей» | ничего, но задержка около секунды |

Программа — оболочка на WinForms (`windows/PhoneCast`), которая запускает UxPlay и scrcpy без консоли,
показывает состояние, хранит настройки и добавляет источники в OBS.

## Использование

Готовый архив собирается скриптом (см. ниже); инструкция для пользователя лежит в нём как `Инструкция.txt`
(исходник — `windows/README-package.txt`). Коротко:

- **iPhone:** «Включить приём iPhone» → на телефоне «Повтор экрана» → PhoneCast.
- **Android:** первый раз «Подключить телефон» (три шага и QR‑код), дальше — «Вывод экрана».
- **OBS:** один раз включить в OBS «Сервис → Настройки сервера WebSocket», затем «Добавить iPhone в OBS»
  или «Добавить Android в OBS». Окно с экраном телефона нельзя сворачивать.
- **Настройки** — кнопка в каждом блоке: качество, частота кадров, звук, для Android ещё разрешение, битрейт, кодек.
- **«Записать лог»** — один текстовый файл для разбора проблем.

## Сборка

Нужны Windows 10/11 x64 и MSYS2 в `C:\msys64` (окружение UCRT64) с пакетами
`cmake gcc ninja libplist gstreamer gst-plugins-base gst-plugins-good gst-plugins-bad gst-libav`.

1. **UxPlay.** Исходники 1.74 положить в `third_party/uxplay`, применить `windows/uxplay-phonecast.patch`,
   собрать в терминале UCRT64 (`cmake .. -G Ninja && ninja`) и установить в `C:\msys64\ucrt64`.
   Патч: объявление в сети только через Ethernet/Wi‑Fi (иначе мешает VPN), восстановление после
   блокировки экрана, показ видео без отбрасывания опоздавших кадров.
2. **scrcpy.** Официальный выпуск для Windows распаковать в `third_party/scrcpy/scrcpy-win64-vX.Y.Z`.
3. **Программа.** `windows\build.cmd` — штатный компилятор C# из .NET Framework 4, поэтому код в рамках C# 5.
   Версия задаётся в `AppInfo.Version` (`windows/PhoneCast/Log.cs`).
4. **Архив для передачи другим.**
   `MSYSTEM=UCRT64 C:/msys64/usr/bin/bash.exe -lc "cd ./PhoneCast/windows && bash make-package.sh <версия> [full|ios]"`
   собирает `dist/PhoneCast` и `dist/PhoneCast-<версия>.zip`. Вариант `ios` — без раздела Android и без scrcpy.
   На чужом компьютере MSYS2 не нужен: программа берёт всё из папки `runtime` рядом с собой.

`third_party/` и `dist/` в git не входят.

## Устройство

| Файл | Назначение |
|---|---|
| `windows/PhoneCast/PhoneCast.cs` | главное окно, приём iPhone (UxPlay), OBS |
| `windows/PhoneCast/Android.cs` | adb, поиск и выбор телефона, запуск scrcpy, переподключение, учёт частоты кадров |
| `windows/PhoneCast/Guide.cs`, `Qr.cs` | окно «Подключить телефон»: шаги со схемами, QR‑код, ввод кода вручную |
| `windows/PhoneCast/Settings.cs`, `SettingsForms.cs` | `PhoneCast.ini`, окна настроек, командные строки UxPlay и scrcpy |
| `windows/PhoneCast/Firewall.cs` | одно разрешение в брандмауэре Windows вместо отдельных запросов |
| `windows/PhoneCast/Updater.cs` | обновление scrcpy с GitHub с проверкой SHA‑256 |
| `windows/PhoneCast/Log.cs` | журнал работы, отчёт «Записать лог», номер версии |
| `windows/uxplayrc` | базовые настройки UxPlay: имя, постоянные порты, синхронизация звука |
| `windows/make-package.sh`, `build.cmd` | сборка архива и программы |
| `windows/PhoneCast-AirPlay.cmd` | запуск UxPlay в консоли, для диагностики |

Служебные режимы `PhoneCast.exe` (без главного окна): `--selftest файл`, `--report файл`, `--args файл`,
`--settings iphone|android`, `--guide`, `--qr "текст" файл.png`, `--fwcheck файл`.

## Известные ограничения

- Программа не подписана: при первом запуске Windows показывает предупреждение SmartScreen.
- Приложения с защитой содержимого (Netflix, банки) дают чёрный экран — это ограничение телефонов.
- На 90–120 кадров и кодеки H.265/AV1 способны не все Android‑телефоны.
- Декодер Direct3D 11 для iPhone («Экономный») экономит память, но на части компьютеров даёт рывки.

## Архив прежних подходов

- `ios/`, `android/`, `.github/workflows/ios.yml` — первая версия проекта: собственные приложения
  (ReplayKit, MediaProjection → MPEG‑TS по UDP). Не используются с тех пор, как выбран путь «без приложения на телефоне».
- `windows/Miracast/`, `windows/build-android.cmd` — опытный собственный приёмник Miracast на `Windows.Media.Miracast`.
  Картинку показывает, но задержка не лучше штатного приёмника Windows; в программу не встроен.
