# PhoneCast

Экран телефона на компьютере с Windows и в OBS по Wi‑Fi, с минимальной задержкой.
На телефон ничего устанавливать не нужно.

| Телефон | Как работает | Что нужно на телефоне |
|---|---|---|
| iPhone, iPad | AirPlay‑приёмник [UxPlay](https://github.com/FDH2/UxPlay) 1.74‑dev (GPL‑3) | ничего: «Повтор экрана» в Пункте управления |
| Android 11+ | [scrcpy](https://github.com/Genymobile/scrcpy) (Apache 2.0) по Wi‑Fi | один раз включить «Отладку по Wi‑Fi» и отсканировать QR‑код |
| Android, запасной путь | Miracast, штатный приёмник Windows «Беспроводной дисплей» | ничего, но задержка около секунды |

Программа — оболочка на WinForms (`app/`), которая запускает UxPlay и scrcpy без консоли,
показывает состояние, хранит настройки и добавляет источники в OBS.

## Использование

Готовый архив собирается скриптом (см. ниже); инструкция для пользователя лежит в нём как `Инструкция.txt`
(исходник — `packaging/user-guide.txt`). Коротко:

- **iPhone:** «Включить приём iPhone» → на телефоне «Повтор экрана» → PhoneCast.
- **Android:** первый раз «Подключить телефон» (три шага и QR‑код), дальше — «Вывод экрана».
- **OBS:** один раз включить в OBS «Сервис → Настройки сервера WebSocket», затем «Добавить iPhone в OBS»
  или «Добавить Android в OBS». Окно с экраном телефона нельзя сворачивать.
- **Настройки** — кнопка в каждом блоке: качество, частота кадров, звук, для Android ещё разрешение, битрейт, кодек.
- **«Записать лог»** — один текстовый файл для разбора проблем.

## Структура

```
proj/
├─ app/              исходники программы PhoneCast.exe (C#)
├─ uxplay/           всё про приёмник iPhone: uxplayrc, наш патч к UxPlay, запуск в консоли
├─ packaging/        сборка архива для раздачи: скрипт, инструкция пользователя, список лицензий
├─ build.cmd         сборка рабочей копии в build/
├─ experiments/      опыты, не вошедшие в программу (свой приёмник Miracast)
├─ legacy/           первая версия проекта: свои приложения для iOS и Android
├─ CLAUDE.md         правила работы над проектом для Claude Code
│
├─ build/            (не в git) рабочая копия: PhoneCast.exe, uxplayrc, PhoneCast.ini, логи
├─ dist/             (не в git) архивы для раздачи; dist/old — прежние версии
└─ third_party/      (не в git) исходники UxPlay, выпуски scrcpy
```

| Файл | Назначение |
|---|---|
| `app/PhoneCast.cs` | главное окно, приём iPhone (UxPlay), OBS |
| `app/Android.cs` | adb, поиск и выбор телефона, запуск scrcpy, переподключение, учёт частоты кадров |
| `app/Guide.cs`, `app/Qr.cs` | окно «Подключить телефон»: шаги со схемами, QR‑код, ввод кода вручную |
| `app/Settings.cs`, `app/SettingsForms.cs` | `PhoneCast.ini`, окна настроек, командные строки UxPlay и scrcpy |
| `app/Profiles.cs` | строка «Профиль»: готовые наборы настроек одной кнопкой |
| `app/Latency.cs` | замер задержки — только в тестовой сборке (символ `TEST_BUILD`) |
| `app/Firewall.cs` | одно разрешение в брандмауэре Windows вместо отдельных запросов |
| `app/Updater.cs` | обновление scrcpy с GitHub с проверкой SHA‑256 |
| `app/Log.cs` | журнал работы, отчёт «Записать лог», номер версии |
| `uxplay/uxplayrc` | базовые настройки UxPlay: имя, постоянные порты, синхронизация звука |
| `uxplay/phonecast.patch` | наши изменения в UxPlay 1.74 |
| `uxplay/run-console.cmd` | запуск UxPlay в консоли без PhoneCast, для диагностики |
| `packaging/make-package.sh` | сборка `dist/PhoneCast` и zip‑архива |
| `packaging/user-guide.txt` | инструкция пользователя (в архиве — `Инструкция.txt`) |
| `packaging/licenses.txt` | список сторонних компонентов (в архиве — `licenses/ЛИЦЕНЗИИ.txt`) |

## Сборка

Нужны Windows 10/11 x64 и MSYS2 в `C:\msys64` (окружение UCRT64) с пакетами
`cmake gcc ninja libplist gstreamer gst-plugins-base gst-plugins-good gst-plugins-bad gst-libav`.

1. **UxPlay.** Исходники ветки master на коммите `05b0275` (06.11.2026; версия 1.74 ещё не выпущена
   и называет себя экспериментальной, последний выпуск — 1.73.7) положить в `third_party/uxplay`,
   применить `uxplay/phonecast.patch`,
   собрать в терминале UCRT64 (`cmake .. -G Ninja && ninja` в папке `build` внутри исходников)
   и установить в `C:\msys64\ucrt64`. Патч: объявление в сети только через Ethernet/Wi‑Fi (иначе мешает VPN),
   восстановление после блокировки экрана, показ видео без отбрасывания опоздавших кадров,
   продолжение трансляции без звука при сбое звукового устройства.
2. **scrcpy.** Официальный выпуск для Windows распаковать в `third_party/scrcpy/scrcpy-win64-vX.Y.Z`.
3. **Программа.** `build.cmd` в корне — штатный компилятор C# из .NET Framework 4, поэтому код в рамках C# 5.
   Результат — `build/PhoneCast.exe`, рядом кладётся копия `uxplayrc`.
   Версия задаётся в `AppInfo.Version` (`app/Log.cs`).
4. **Архив для передачи другим.**
   `MSYSTEM=UCRT64 C:/msys64/usr/bin/bash.exe -lc "cd ./PhoneCast && bash packaging/make-package.sh <версия> [full|ios]"`
   собирает `dist/PhoneCast` и `dist/PhoneCast-<версия>.zip`. Вариант `ios` — без раздела Android и без scrcpy.
   Версия с `-test` (например `0.5.0-test`) — тестовая сборка с замером задержки; без `-test` — рабочая,
   в ней кода замера нет вовсе. `build.cmd` всегда собирает тестовую.
   На чужом компьютере MSYS2 не нужен: программа берёт всё из папки `runtime` рядом с собой.

Служебные режимы `PhoneCast.exe` (без главного окна): `--selftest файл`, `--report файл`, `--args файл`,
`--settings iphone|android`, `--guide`, `--qr "текст" файл.png`, `--fwcheck файл`.

## Известные ограничения

- Программа не подписана: при первом запуске Windows показывает предупреждение SmartScreen,
  а на компьютерах с включённым Smart App Control не запускается вовсе.
  Из комплекта подписан только adb (Google); scrcpy, UxPlay и библиотеки — без подписи.
- Приложения с защитой содержимого (Netflix, банки) дают чёрный экран — это ограничение телефонов.
- На 90–120 кадров и кодеки H.265/AV1 способны не все Android‑телефоны.
- Декодер Direct3D 11 для iPhone («Экономный — GStreamer, Direct3D 11») экономит память, но на части компьютеров даёт рывки.

## Прежние подходы

- `legacy/ios`, `legacy/android`, `legacy/github-workflow-ios.yml` — первая версия проекта: собственные приложения
  (ReplayKit, MediaProjection → MPEG‑TS по UDP). Не используются с тех пор, как выбран путь «без приложения на телефоне».
  Сборка iOS в GitHub Actions отключена: файл перенесён из `.github/workflows`.
- `experiments/miracast` — опытный собственный приёмник Miracast на `Windows.Media.Miracast` (сборка — `build.cmd` там же).
  Картинку показывает, но задержка не лучше штатного приёмника Windows; в программу не встроен.
