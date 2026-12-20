param(
    [switch]$Interactive,
    [switch]$Headless
)

$ErrorActionPreference = 'Stop'

$engineRoot = 'D:\Tools\Godot\4.8-stable-mono'
$engineCandidates = @(
    (Join-Path $engineRoot 'Godot_v4.8-stable_mono_win64.exe'),
    (Join-Path $engineRoot 'Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64.exe')
)
$engine = $engineCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $engine) {
    throw "Godot 4.8 Mono not found under $engineRoot"
}

$env:DOTNET_ROOT = 'D:\Tools\dotnet'
$env:PATH = "D:\Tools\dotnet;$env:PATH"

$project = Split-Path -Parent $PSScriptRoot
$argsList = @('--path', $project)
if ($Headless) {
    $argsList += '--headless'
}
if (-not $Interactive) {
    $argsList += @('--', '--probe')
}

& $engine @argsList
exit $LASTEXITCODE
