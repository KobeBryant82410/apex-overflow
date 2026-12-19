@echo off
setlocal
set "ROOT=%~dp0"
set "EXE=%ROOT%release\native\ApexOverflow.exe"
if not exist "%EXE%" (
  echo ApexOverflow.exe not found: %EXE%
  echo Run: pwsh -NoProfile -ExecutionPolicy Bypass -File "%ROOT%scripts\build-native.ps1"
  pause
  exit /b 1
)
start "" "%EXE%"
exit /b 0
