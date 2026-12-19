<#
.SYNOPSIS
    Compila desde Windows el servidor autónomo para macOS (Apple Silicon osx-arm64 o Intel osx-x64)
    sin requerir instalar .NET SDK en la Mac.
#>
param(
    [ValidateSet("osx-arm64", "osx-x64")]
    [string]$Runtime = "osx-arm64"
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
Set-Location $scriptDir

$outRoot = Join-Path $scriptDir "publish_$Runtime"
if (Test-Path $outRoot) {
    Remove-Item -Path $outRoot -Recurse -Force
}

$dotnetCmd = "dotnet"
$sdks = & dotnet --list-sdks 2>$null
if (-not $sdks -and (Test-Path "$env:USERPROFILE\.dotnet\dotnet.exe")) {
    $dotnetCmd = "$env:USERPROFILE\.dotnet\dotnet.exe"
}

Write-Host "[1/2] Compilando MacControlServer ($Runtime, self-contained, single-file)..." -ForegroundColor Cyan

& $dotnetCmd publish ".\MacControlServer.csproj" `
    -c Release `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $outRoot

if ($LASTEXITCODE -ne 0) {
    Write-Host "[ERROR] Falló dotnet publish para $Runtime." -ForegroundColor Red
    exit $LASTEXITCODE
}

Copy-Item (Join-Path $scriptDir "install-autostart-mac.sh") (Join-Path $outRoot "install-autostart-mac.sh") -Force

$binFile = Join-Path $outRoot "MacControlServer"
$sizeMb = [Math]::Round((Get-Item $binFile).Length / 1MB, 2)

Write-Host ""
Write-Host "[2/2] Paquete macOS ($Runtime) generado con éxito ($sizeMb MB):" -ForegroundColor Green
Write-Host "      Carpeta lista para copiar a tu Mac: $outRoot" -ForegroundColor Cyan
Write-Host "      En tu Mac abre Terminal dentro de esa carpeta y ejecuta:"
Write-Host "      chmod +x MacControlServer scripts/*.sh install-autostart-mac.sh && ./MacControlServer" -ForegroundColor Yellow
