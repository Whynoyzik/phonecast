@echo off
rem Builds build\PhoneCast.exe with .NET 8 SDK.
rem Default is a test build (TEST_BUILD is defined).
rem Pass "release" as the first argument for a production build.
rem Keep this file ASCII with CRLF line endings.
setlocal
cd /d "%~dp0"
set "DOTNET="
for %%X in (dotnet.exe) do set "DOTNET=%%~$PATH:X"
if not defined DOTNET if exist "%~dp0..\.dotnet\dotnet.exe" set "DOTNET=%~dp0..\.dotnet\dotnet.exe"
if not defined DOTNET (
  echo dotnet.exe not found. Install .NET 8 SDK or place it next to the project in ..\.dotnet
  exit /b 1
)
set "CONFIG=Release"
rem Supported arguments:
rem   (none)       - test build with TEST_BUILD
rem   release      - production build
rem   test         - same as no argument
rem   ios          - iOS-only production build (IOS_ONLY)
rem   ios-test     - iOS-only test build (TEST_BUILD;IOS_ONLY)
set "EXTRA=-p:DefineConstants=TEST_BUILD"
if /I "%~1"=="release" set "EXTRA="
if /I "%~1"=="test" set "EXTRA=-p:DefineConstants=TEST_BUILD"
if /I "%~1"=="ios" set "EXTRA=-p:DefineConstants=IOS_ONLY"
if /I "%~1"=="ios-test" set "EXTRA=-p:DefineConstants=TEST_BUILD;IOS_ONLY"
if not exist "%~dp0build" mkdir "%~dp0build"
rem Clean old build artifacts, but keep user logs and settings.
for %%F in ("%~dp0build\*") do (
  if /I not "%%~nxF"=="PhoneCast.ini" if /I not "%%~xF"==".log" del "%%F" >nul 2>nul
)
for /D %%D in ("%~dp0build\*") do rd /S /Q "%%D" >nul 2>nul
"%DOTNET%" publish "%~dp0PhoneCast.csproj" -c %CONFIG% -r win-x64 --self-contained true -p:PublishSingleFile=true %EXTRA% -o "%~dp0build"
if errorlevel 1 exit /b %errorlevel%
rem UxPlay settings are read from the program folder.
copy /y "%~dp0uxplay\uxplayrc" "%~dp0build\uxplayrc" >nul
exit /b %errorlevel%
