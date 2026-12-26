param([string]$Root = (Split-Path -Parent $PSScriptRoot))
$ErrorActionPreference = 'Stop'
$exe = Join-Path $Root 'release\godot\ApexOverflow.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Error "ApexOverflow.exe not found: $exe"
    exit 1
}
$workDir = Join-Path $Root 'release\godot'
$desktop = [Environment]::GetFolderPath('Desktop')
$lnkPath = Join-Path $desktop 'APEX OVERFLOW.lnk'
$ws = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut($lnkPath)
$lnk.TargetPath = $exe
$lnk.WorkingDirectory = $workDir
$lnk.IconLocation = "$exe,0"
$lnk.Description = 'APEX OVERFLOW'
$lnk.Save()
Write-Host "Shortcut ready: $lnkPath -> $exe"
