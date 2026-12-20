@echo off
setlocal
set "ROOT=%~dp0"
set "EXE=%ROOT%release\godot\ApexOverflow.exe"
if not exist "%EXE%" (
  echo ApexOverflow.exe not found: %EXE%
  pause
  exit /b 1
)
start "" "%EXE%" %*
exit /b 0
