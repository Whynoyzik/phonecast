@echo off
rem Builds build\PhoneCast.exe with the C# compiler that ships with Windows (.NET Framework 4.x)
rem and puts next to it everything the program needs to run in development mode.
rem Keep this file ASCII with CRLF line endings.
setlocal
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo csc.exe not found: %CSC%
  exit /b 1
)
if not exist "%~dp0build" mkdir "%~dp0build"
rem The working copy is always a test build: it has the latency meter (TEST_BUILD).
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 /define:TEST_BUILD ^
  /out:"%~dp0build\PhoneCast.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  "%~dp0app\*.cs"
if errorlevel 1 exit /b %errorlevel%
rem UxPlay settings are read from the program folder.
copy /y "%~dp0uxplay\uxplayrc" "%~dp0build\uxplayrc" >nul
exit /b %errorlevel%
