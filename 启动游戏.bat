@echo off
setlocal
set "ROOT=%~dp0"
set "EXE=%ROOT%release\godot\Horizons.exe"
if not exist "%EXE%" (
  echo Horizons.exe not found: %EXE%
  pause
  exit /b 1
)
start "" "%EXE%" %*
exit /b 0
