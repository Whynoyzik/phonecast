@echo off
chcp 65001 >nul
rem Диагностика: приёмник «Повтора экрана» iPhone (UxPlay) в консоли, без программы PhoneCast.
rem   run-console.cmd       - максимум качества (HEVC, 60 к/с)
rem   run-console.cmd h264  - совместимый режим (H.264, высота 1080, 60 к/с)
rem Остальные аргументы передаются в uxplay как есть (например -d для подробного лога).
rem Лог пишется в ..\build\uxplay-console.log, прошлый запуск - в uxplay-console.prev.log.
rem ВАЖНО: файл должен быть с переводами строк CRLF, иначе cmd молча ничего не делает.
setlocal

set "UXPLAY=C:\msys64\ucrt64\bin\uxplay.exe"
if not exist "%UXPLAY%" (
  echo Не найден %UXPLAY% - UxPlay не установлен.
  pause
  exit /b 1
)

rem Не читать посторонние ~/.uxplayrc: все настройки заданы здесь.
set "UXPLAYRC=%~dp0uxplayrc"
rem Видео показывать сразу, не отбрасывая опоздавшие кадры; звук остаётся по меткам времени.
set "PHONECAST_VIDEO_NOSYNC=1"

set "MODE=-h265 -s 2532x2532@60"
if /i "%~1"=="h264" (
  set MODE=-s 1920x1080@60 -vd "d3d11h264dec compliance=flexible"
  shift
)

set "LOGDIR=%~dp0..\build"
if not exist "%LOGDIR%" mkdir "%LOGDIR%"

echo На iPhone: Пункт управления - "Повтор экрана" - PhoneCast
echo Телефон и ноутбук должны быть в одной сети Wi-Fi. Закрыть: Ctrl+C или закрыть это окно.
echo.

if exist "%LOGDIR%\uxplay-console.log" move /y "%LOGDIR%\uxplay-console.log" "%LOGDIR%\uxplay-console.prev.log" >nul
"%UXPLAY%" %MODE% %1 %2 %3 %4 %5 %6 %7 %8 %9 2>&1 | C:\msys64\usr\bin\tee.exe "%LOGDIR%\uxplay-console.log"
pause
