@echo off
rem Builds PhoneCast.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
rem Keep this file ASCII with CRLF line endings.
setlocal
set "CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo csc.exe not found: %CSC%
  exit /b 1
)
"%CSC%" /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 ^
  /out:"%~dp0PhoneCast.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
  /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll ^
  "%~dp0PhoneCast\*.cs"
exit /b %errorlevel%
