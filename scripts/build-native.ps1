[CmdletBinding()]
param(
    [switch]$SkipWebBuild
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $repoRoot

function Resolve-DotnetWithSdk {
    $candidates = New-Object System.Collections.Generic.List[string]
    if ($env:APEX_DOTNET) {
        $candidates.Add($env:APEX_DOTNET)
    }
    $command = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($command) {
        $candidates.Add($command.Source)
    }
    if ($env:LOCALAPPDATA) {
        $candidates.Add((Join-Path $env:LOCALAPPDATA 'ApexDotnet\sdk\dotnet.exe'))
        $candidates.Add((Join-Path $env:LOCALAPPDATA 'ApexDotnet\dotnet.exe'))
    }
    if ($env:USERPROFILE) {
        $candidates.Add((Join-Path $env:USERPROFILE '.dotnet\dotnet.exe'))
    }

    $seen = @{}
    foreach ($candidate in $candidates) {
        if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
        $normalized = [System.IO.Path]::GetFullPath($candidate)
        if ($seen.ContainsKey($normalized)) { continue }
        $seen[$normalized] = $true
        if (-not (Test-Path -LiteralPath $normalized -PathType Leaf)) { continue }
        try {
            $sdks = & $normalized --list-sdks 2>$null
            if ($LASTEXITCODE -eq 0 -and $sdks) {
                return $normalized
            }
        } catch {
        }
    }
    throw "未找到可用的 .NET SDK（需要 .NET 8 SDK x64）。请先安装 SDK，或设置 APEX_DOTNET 指向 dotnet.exe。"
}

$dotnet = Resolve-DotnetWithSdk
$dotnetRoot = Split-Path -Parent $dotnet
$env:DOTNET_ROOT = $dotnetRoot
$env:DOTNET_MULTILEVEL_LOOKUP = '0'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'

Write-Host "[native] dotnet = $dotnet"
& $dotnet --list-sdks | ForEach-Object { Write-Host "[native] SDK $_" }

if (-not $SkipWebBuild) {
    Write-Host '[native] 1/4 构建最新前端（Vite + Three.js + Rapier）...'
    & npm.cmd run build
    if ($LASTEXITCODE -ne 0) {
        throw "前端构建失败，退出码 $LASTEXITCODE"
    }
} else {
    Write-Host '[native] 1/4 跳过前端构建（-SkipWebBuild）'
}

$distDir = Join-Path $repoRoot 'dist'
if (-not (Test-Path -LiteralPath (Join-Path $distDir 'index.html') -PathType Leaf)) {
    throw "找不到 dist/index.html，请先运行 npm run build。"
}

$project = Join-Path $repoRoot 'native\ApexOverflow.Native.csproj'
$publishDir = Join-Path $repoRoot 'release\native'
New-Item -ItemType Directory -Force -Path $publishDir | Out-Null

Write-Host "[native] 2/4 发布自包含单文件 Windows 宿主 -> $publishDir"
& $dotnet publish $project `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -p:NuGetAudit=false `
    -o $publishDir
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish 失败，退出码 $LASTEXITCODE"
}

Write-Host '[native] 3/4 同步构建后的前端页面与实时状态种子...'
$deployedDist = Join-Path $publishDir 'dist'
if (Test-Path -LiteralPath $deployedDist) { Remove-Item -LiteralPath $deployedDist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $deployedDist | Out-Null
Copy-Item -Path (Join-Path $distDir '*') -Destination $deployedDist -Recurse -Force

$statusSeed = Join-Path $repoRoot 'public\agent-status.json'
if (Test-Path -LiteralPath $statusSeed -PathType Leaf) {
    Copy-Item -LiteralPath $statusSeed -Destination (Join-Path $publishDir 'agent-status.json') -Force
}

$exe = Join-Path $publishDir 'ApexOverflow.exe'
if (-not (Test-Path -LiteralPath $exe -PathType Leaf)) {
    throw "发布完成但未找到 $exe"
}
$exeInfo = Get-Item -LiteralPath $exe
$deployedIndex = Get-Item -LiteralPath (Join-Path $deployedDist 'index.html')

Write-Host '[native] 4/4 原生宿主产物校验通过'
Write-Host ("[native] exe   = {0} ({1:N1} MB)" -f $exeInfo.FullName, ($exeInfo.Length / 1MB))
Write-Host ("[native] index = {0} ({1})" -f $deployedIndex.FullName, $deployedIndex.LastWriteTime.ToString('yyyy-MM-dd HH:mm:ss'))
Write-Host "[native] 启动命令: `"$exe`""
