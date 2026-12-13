@echo off
rem Builds build\PhoneCast.exe. Default: release. Legacy test aliases include the same tools.
setlocal
pwsh.exe -NoProfile -File "%~dp0packaging\build-app.ps1" %*
exit /b %errorlevel%
