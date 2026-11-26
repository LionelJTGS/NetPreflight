#Requires -Version 5.1
<#
.SYNOPSIS
    发布 Windows x64 单文件绿色版压缩包，并在检测到 Inno Setup 时生成安装程序。
#>
param(
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'

$localDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path -LiteralPath $localDotnet) { $localDotnet } else { 'dotnet' }

[xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Encoding UTF8
$version = [string]$props.Project.PropertyGroup.Version
if ([string]::IsNullOrWhiteSpace($version)) { $version = '1.0.0' }

$assetsIco = Join-Path $root 'assets\app.ico'
if (-not (Test-Path -LiteralPath $assetsIco)) {
    & (Join-Path $PSScriptRoot 'make-icons.ps1')
}

$pubDir = Join-Path $root 'artifacts\win-x64'
if (Test-Path -LiteralPath $pubDir) {
    Remove-Item -LiteralPath $pubDir -Recurse -Force
}

$appProj = Join-Path $root 'src\NetPreflight.App\NetPreflight.App.csproj'
& $dotnet publish $appProj -c $Configuration -r win-x64 --self-contained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=none `
    -o $pubDir
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$zipPath = Join-Path $root "artifacts\NetPreflight-$version-win-x64-portable.zip"
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
Compress-Archive -Path (Join-Path $pubDir '*') -DestinationPath $zipPath -Force
Write-Output "Portable ZIP created: $zipPath"

$iscc = $null
$isccCandidates = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
)
foreach ($c in $isccCandidates) {
    if (Test-Path -LiteralPath $c) { $iscc = $c; break }
}
if ($null -eq $iscc) {
    $cmd = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($null -ne $cmd) { $iscc = $cmd.Source }
}

if ($null -ne $iscc) {
    $issPath = Join-Path $root 'packaging\windows\NetPreflight.iss'
    & $iscc "/DMyAppVersion=$version" $issPath
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    Write-Output "Inno Setup installer created in artifacts\"
} else {
    Write-Output "ISCC.exe not found; skipped installer build (portable zip is ready)."
}
