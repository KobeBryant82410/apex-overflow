@echo off
setlocal
cd /d "%~dp0.." || exit /b 1
set "GAME=%CD%\engine\ApexOverflow"
if not defined GODOT_MONO set "GODOT_MONO=D:\Tools\Godot\4.8-stable-mono\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe"
if exist "D:\Tools\dotnet\dotnet.exe" set "DOTNET_ROOT=D:\Tools\dotnet"
if defined DOTNET_ROOT set "PATH=%DOTNET_ROOT%;%PATH%"
if not exist "%GODOT_MONO%" (
    echo Set GODOT_MONO to the path of Godot 4.8 .NET.
    goto fail
)
for %%A in (routes/victoria-harbour.path routes/kowloon.bin routes/frontage.csv routes/pavement.bin workshop/district.bin) do if not exist "%GAME%\assets\models\hongkong\%%A" (
    echo Hong Kong preview data missing: %%A
    goto fail
)
if not exist "%CD%\logs" mkdir "%CD%\logs"
set "APEX_PROFILE_PATH=%CD%\logs\hk-preview.cfg"
echo Hong Kong - Victoria Harbour 10.00 km
dotnet build "%GAME%\ApexOverflowNative.csproj" --no-restore -v:q || goto fail
"%GODOT_MONO%" --path "%GAME%" --log-file "%CD%\logs\hk-preview.log" --maximized -- --track=hongkong --screen=race --quality=showcase %*
if errorlevel 1 goto fail
exit /b 0
:fail
pause
exit /b 1
