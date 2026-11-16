@echo off
rem Experimental own Miracast receiver (not part of PhoneCast): builds ..\..\build\PhoneCastAndroid.exe.
rem Keep this file ASCII with CRLF line endings.
setlocal
set "FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
set "MD=C:\Windows\System32\WinMetadata"
set "OUT=%~dp0..\..\build"
if not exist "%FW%\csc.exe" (
  echo csc.exe not found in %FW%
  exit /b 1
)
if not exist "%OUT%" mkdir "%OUT%"
"%FW%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 ^
  /out:"%OUT%\PhoneCastAndroid.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.Numerics.dll /r:"%FW%\System.Numerics.Vectors.dll" ^
  /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" ^
  /r:"%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" ^
  /r:"%MD%\Windows.Foundation.winmd" /r:"%MD%\Windows.Media.winmd" /r:"%MD%\Windows.UI.winmd" ^
  /r:"%MD%\Windows.System.winmd" /r:"%MD%\Windows.Graphics.winmd" /r:"%MD%\Windows.Storage.winmd" ^
  /r:"%MD%\Windows.Devices.winmd" /r:"%MD%\Windows.ApplicationModel.winmd" /r:"%MD%\Windows.Networking.winmd" ^
  /r:"%MD%\Windows.Security.winmd" /r:"%MD%\Windows.Data.winmd" /r:"%MD%\Windows.Web.winmd" ^
  "%~dp0PhoneCastAndroid.cs"
exit /b %errorlevel%
