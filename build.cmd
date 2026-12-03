@echo off
rem Builds build\PhoneCast.exe. Default: test. Also accepts release, ios, ios-test.
setlocal
pwsh.exe -NoProfile -File "%~dp0packaging\build-app.ps1" %*
exit /b %errorlevel%
