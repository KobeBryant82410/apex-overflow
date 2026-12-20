@echo off
setlocal
set "DOTNET_ROOT=D:\Tools\dotnet"
set "PATH=D:\Tools\dotnet;%PATH%"
set "GODOT=D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64.exe"
if not exist "%GODOT%" set "GODOT=D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe"
if not exist "%GODOT%" (
  echo Godot 4.8 Mono not found. Check D:\Tools\Godot\4.8-stable-mono.
  pause
  exit /b 1
)
start "" "%GODOT%" --editor --path "%~dp0"
