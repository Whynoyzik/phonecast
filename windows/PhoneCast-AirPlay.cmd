@echo off
chcp 65001 >nul
rem PhoneCast AirPlay: приёмник "Повтора экрана" iPhone (UxPlay), настройки на минимальную задержку.
rem   PhoneCast-AirPlay.cmd       - максимум качества (HEVC, 60 к/с)
rem   PhoneCast-AirPlay.cmd h264  - совместимый режим (H.264, высота 1080, 60 к/с)
rem Остальные аргументы передаются в uxplay как есть.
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

echo На iPhone: Пункт управления - "Повтор экрана" - PhoneCast
echo Телефон и ноутбук должны быть в одной сети Wi-Fi. Закрыть: Ctrl+C или закрыть это окно.
echo.

rem Лог пишется в uxplay.log рядом с этим файлом, прошлый запуск - в uxplay.prev.log. Подробный лог: добавить аргумент -d.
if exist "%~dp0uxplay.log" move /y "%~dp0uxplay.log" "%~dp0uxplay.prev.log" >nul
"%UXPLAY%" %MODE% %1 %2 %3 %4 %5 %6 %7 %8 %9 2>&1 | C:\msys64\usr\bin\tee.exe "%~dp0uxplay.log"
pause
