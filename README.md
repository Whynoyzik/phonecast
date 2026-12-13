# PhoneCast 0.7.1

Показывайте экран Android, iPhone или iPad на компьютере с Windows 10 или 11 x64. Устанавливать приложение на телефон не требуется.

**[Скачать PhoneCast-0.7.1-test.zip](https://github.com/Whynoyzik/phonecast/releases/download/v0.7.1/PhoneCast-0.7.1-test.zip)** — рекомендуемая сборка с отдельным окном FPS и замером задержки. [PhoneCast-0.7.1.zip](https://github.com/Whynoyzik/phonecast/releases/download/v0.7.1/PhoneCast-0.7.1.zip) — вариант без этих двух инструментов. Оба архива включают .NET.

## Быстрый старт

Полностью распакуйте ZIP в новую папку с правом записи. Запустите `PhoneCast.exe`. Сохраните рядом папки `bin`, `lib`, `libexec` и `scrcpy`. При обновлении сначала закройте старую версию через трей.

| Устройство | Подключение |
|---|---|
| Android по USB | Выберите **Android → USB-кабель → Новое подключение**. Включите отладку по USB, используйте кабель передачи данных и подтвердите запрос на телефоне. |
| Android по Wi-Fi | В общей сети на Android 11 и новее включите беспроводную отладку. Выберите **Android → Wi-Fi → Новое подключение** и выполните сопряжение по QR-коду или коду. |
| iPhone и iPad по Wi-Fi | Выберите **iPhone → Wi-Fi → Включить AirPlay**. В Пункте управления откройте «Повтор экрана» и выберите PhoneCast. |
| iPhone по USB | В разработке. Публичный архив содержит тест декодирования без телефона. Экспериментальный приёмник в поставку не входит. |

После первого подключения Android показ запускается автоматически. Для знакомого устройства нажмите **«Запустить трансляцию»**. Главное окно остаётся доступным во время показа.

## Настройки и помощь

Выберите профиль или настройте изображение и звук в панели справа. Нажмите «Сохранить» для применения изменений. При первом закрытии выберите выход или сворачивание в трей.

Если телефон не найден, проверьте общую сеть или USB-кабель и откройте «Диагностика». Перед отправкой журнала проверьте его содержимое. [Связаться в Telegram](https://t.me/noyzikvidecode) · [История изменений](CHANGELOG.md) · [Все выпуски](https://github.com/Whynoyzik/phonecast/releases)

## Сборка из исходников

PhoneCast написан на C# 12 и WinForms. Для сборки интерфейса нужен [SDK .NET 8](https://dotnet.microsoft.com/download/dotnet/8.0) версии 8.0.404 или более новой версии линейки 8.0, совместимой с [`global.json`](global.json).

Из корня клона в PowerShell 7:

```powershell
.\build.cmd test
```

Исполняемый файл и необходимые библиотеки появятся в `build/`. Команда `test` включает инструменты измерения FPS и задержки. Команда `release` собирает вариант без окна FPS и замера задержки. Режимы `ios` и `ios-test` собирают варианты для iPhone и iPad. Скрипт сохраняет `PhoneCast.ini`, журналы и другие файлы в `build/`.

Для запуска трансляции в сборке из исходников подготовьте компоненты:

- **iPhone и iPad.** Клонируйте [UxPlay](https://github.com/FDH2/UxPlay) в `third_party/uxplay`, переключитесь на коммит `05b0275` и примените [патч PhoneCast](uxplay/phonecast.patch) из корня проекта командой `git -C third_party/uxplay apply ../../uxplay/phonecast.patch`. Установите CMake, Ninja, компиляторы GCC и G++, libplist, OpenSSL и GStreamer в [MSYS2 UCRT64](https://www.msys2.org/) и запустите `.\packaging\build-uxplay.ps1`. PhoneCast подхватит `third_party/uxplay/build-phonecast/uxplay.exe` при запуске из папки `build`. Скрипт упаковки вызывает эту сборку автоматически.
- **Android.** Распакуйте сборку [scrcpy для Windows x64](https://github.com/Genymobile/scrcpy/releases/tag/v5.0.1) в `third_party/scrcpy/scrcpy-win64-v5.0.1`.

### ZIP-архив

Для упаковки из корня проекта используйте PowerShell 7. В MSYS2 UCRT64 должен быть доступен `bin/objdump.exe` из пакета binutils. Упаковщик помещает ZIP в `dist/`.

```powershell
.\packaging\make-package.ps1 -Test
.\packaging\make-package.ps1 -FrameworkDependent
```

Первая команда создаёт рекомендуемый архив 0.7.1 с диагностикой и включает среду .NET. Вторая создаёт архив с суффиксом `-light`, для которого на компьютере нужен [Microsoft .NET Desktop Runtime 8 x64](https://dotnet.microsoft.com/download/dotnet/8.0). Оба варианта включают одинаковые компоненты трансляции. Параметр `-Variant ios` упаковывает вариант для iPhone и iPad.

## Структура репозитория

| Путь | Содержимое |
| --- | --- |
| [`app/`](app/) | Интерфейс и интеграция с UxPlay и scrcpy |
| [`uxplay/`](uxplay/) | Патч, настройки и консольный запуск UxPlay |
| [`packaging/`](packaging/) | Сборка приложения, упаковка ZIP, инструкция и лицензии |
| [`design/`](design/) | Архив материалов для Figma и ссылки на актуальный интерфейс |
| [`docs/`](docs/) | Память проекта и порядок сборки, проверки и отката |

## Лицензии

Лицензии UxPlay, scrcpy, ADB, GStreamer и других компонентов описаны отдельно. В корне репозитория пока нет отдельного файла лицензии для исходного кода PhoneCast. [Лицензии сторонних компонентов](packaging/licenses.txt)
