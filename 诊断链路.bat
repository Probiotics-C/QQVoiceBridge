@echo off
cd /d "%~dp0"
for /d %%D in (*) do (
  if exist "%%D\QQVoiceBridge.exe" set APPDIR=%%D
)
cd /d "%~dp0%APPDIR%"
if not exist QQVoiceBridge.exe (
  echo QQVoiceBridge.exe not found. Run build.ps1 first.
  pause
  exit /b 1
)
echo Scanning audio devices and playing a test tone (about 8 seconds)...
QQVoiceBridge.exe --probe
echo.
echo ===== result (%TEMP%\qvb_probe.txt) =====
type "%TEMP%\qvb_probe.txt"
echo.
pause
