@echo off
setlocal
cd /d "%~dp0"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo C# compiler not found. Install .NET Framework 4.8 on Windows.
  exit /b 1
)
set "OUT=ClickTimer.exe"
set /a SUFFIX=1
:next
if not exist "%OUT%" goto compile
set /a SUFFIX+=1
set "OUT=ClickTimer-%SUFFIX%.exe"
goto next
:compile
"%CSC%" /nologo /optimize+ /codepage:65001 /target:winexe /platform:anycpu /win32icon:app.ico /out:"%OUT%" /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll Program.cs MainForm.cs MainForm.Layout.cs MainForm.Motion.cs Theme.cs Native.cs Picker.cs Engine.cs Profiles.cs
if errorlevel 1 exit /b 1
echo Build OK - %OUT%
exit /b 0
