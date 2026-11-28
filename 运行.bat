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
start "" QQVoiceBridge.exe
