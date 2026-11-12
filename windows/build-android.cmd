@echo off
rem Builds PhoneCastAndroid.exe (own Miracast receiver) with the C# compiler that ships with Windows.
rem Keep this file ASCII with CRLF line endings.
setlocal
set "FW=C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
set "MD=C:\Windows\System32\WinMetadata"
set "FACADES=%FW%"
if not exist "%FW%\csc.exe" (
  echo csc.exe not found in %FW%
  exit /b 1
)
"%FW%\csc.exe" /nologo /codepage:65001 /target:winexe /optimize+ /platform:x64 ^
  /out:"%~dp0PhoneCastAndroid.exe" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.Numerics.dll /r:"%FW%\System.Numerics.Vectors.dll" ^
  /r:"%FW%\System.Runtime.dll" /r:"%FW%\System.Runtime.WindowsRuntime.dll" ^
  /r:"%FW%\System.Runtime.InteropServices.WindowsRuntime.dll" ^
  /r:"%MD%\Windows.Foundation.winmd" /r:"%MD%\Windows.Media.winmd" /r:"%MD%\Windows.UI.winmd" ^
  /r:"%MD%\Windows.System.winmd" /r:"%MD%\Windows.Graphics.winmd" /r:"%MD%\Windows.Storage.winmd" ^
  /r:"%MD%\Windows.Devices.winmd" /r:"%MD%\Windows.ApplicationModel.winmd" /r:"%MD%\Windows.Networking.winmd" ^
  /r:"%MD%\Windows.Security.winmd" /r:"%MD%\Windows.Data.winmd" /r:"%MD%\Windows.Web.winmd" ^
  "%~dp0Miracast\PhoneCastAndroid.cs"
exit /b %errorlevel%
