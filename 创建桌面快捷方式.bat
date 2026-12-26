@echo off
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\create_desktop_shortcut.ps1" -Root "%~dp0"
if errorlevel 1 pause
exit /b %errorlevel%
