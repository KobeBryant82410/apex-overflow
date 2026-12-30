param([string]$Root = (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$ErrorActionPreference = 'Stop'

# The launcher passes a quoted %~dp0. Windows PowerShell can treat its trailing
# backslash as an escape for the closing quote when the folder contains spaces.
$Root = (Resolve-Path -LiteralPath $Root.TrimEnd('"')).ProviderPath
$workDir = Join-Path $Root 'release\godot'
$exe = Join-Path $workDir 'Horizons.exe'
foreach ($file in @('Horizons.exe', 'Horizons.pck', 'data_ApexOverflowNative_windows_x86_64\ApexOverflowNative.dll')) {
    $path = Join-Path $workDir $file
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Extract the complete HORIZONS package. Missing file: $path"
    }
}

$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$targets = @((Join-Path $desktop 'Horizons.lnk'))
$games = Join-Path $desktop 'Games'
if (Test-Path -LiteralPath $games -PathType Container) {
    $targets += Join-Path $games 'Horizons.lnk'
}
$ws = New-Object -ComObject WScript.Shell
foreach ($lnkPath in $targets) {
    $lnk = $ws.CreateShortcut($lnkPath)
    $lnk.TargetPath = $exe
    $lnk.Arguments = ''
    $lnk.WindowStyle = 1
    $lnk.WorkingDirectory = $workDir
    $lnk.IconLocation = "$exe,0"
    $lnk.Description = 'Horizons'
    $lnk.Save()
    Write-Host "Shortcut ready: $lnkPath -> $exe"
}
