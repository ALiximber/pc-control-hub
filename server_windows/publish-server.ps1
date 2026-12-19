<#
.SYNOPSIS
    Compila y empaqueta PC Control Hub en un ejecutable único autónomo (.exe) para Windows 10 Pro x64.
#>
param(
    [string]$OutputDir = "publish"
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
Set-Location $scriptDir

$targetPath = Join-Path $scriptDir $OutputDir

# Detener instancia activa si se está ejecutando desde publish/ para evitar bloqueo de archivo
$wasRunning = $false
$runningProcs = Get-Process -Name "PcControlServer" -ErrorAction SilentlyContinue
if ($runningProcs) {
    $wasRunning = $true
    Write-Host "[INFO] Cerrando instancia activa de PcControlServer para actualizar el ejecutable..." -ForegroundColor Yellow
    $runningProcs | Stop-Process -Force
    Start-Sleep -Milliseconds 600
}

# Preservar config.json y macros.json personalizados si ya existían en publish/
$savedConfig = $null
$savedMacros = $null
$existingConfigPath = Join-Path $targetPath "config.json"
$existingMacrosPath = Join-Path $targetPath "macros.json"

if (Test-Path $existingConfigPath) {
    $savedConfig = Get-Content $existingConfigPath -Raw
}
if (Test-Path $existingMacrosPath) {
    $savedMacros = Get-Content $existingMacrosPath -Raw
}

if (-not (Test-Path $targetPath)) {
    New-Item -ItemType Directory -Path $targetPath -Force | Out-Null
} else {
    $oldExe = Join-Path $targetPath "PcControlServer.exe"
    if (Test-Path $oldExe) {
        Remove-Item -Path $oldExe -Force
    }
}

Write-Host "[1/2] Publicando PcControlServer (win-x64, self-contained, single-file)..." -ForegroundColor Cyan

$dotnetCmd = "dotnet"
$sdks = & dotnet --list-sdks 2>$null
if (-not $sdks -and (Test-Path "$env:USERPROFILE\.dotnet\dotnet.exe")) {
    $dotnetCmd = "$env:USERPROFILE\.dotnet\dotnet.exe"
}

& $dotnetCmd publish ".\PcControlServer.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $targetPath

if ($LASTEXITCODE -ne 0) {
    Write-Host "[ERROR] Falló la compilación con dotnet publish." -ForegroundColor Red
    exit $LASTEXITCODE
}

# Restaurar config/macros previos garantizando retrocompatibilidad con nuevas propiedades
if ($savedConfig) {
    try {
        $parsedOld = $savedConfig | ConvertFrom-Json
        if ($null -eq $parsedOld.PSObject.Properties["allowAllDrives"]) {
            $parsedOld | Add-Member -NotePropertyName "allowAllDrives" -NotePropertyValue $true
        }
        if ($null -eq $parsedOld.PSObject.Properties["allowedBrowseRoots"]) {
            $parsedOld | Add-Member -NotePropertyName "allowedBrowseRoots" -NotePropertyValue @()
        }
        $parsedOld | ConvertTo-Json -Depth 5 | Set-Content -Path $existingConfigPath -Encoding UTF8
    }
    catch {
        # Mantener config.json recién publicado si el anterior era inválido
    }
}

if ($savedMacros) {
    Set-Content -Path $existingMacrosPath -Value $savedMacros -Encoding UTF8
}

# Recrear lanzador rápido de firewall en publish/
$batLauncherPath = Join-Path $targetPath "configurar-red-y-firewall.bat"
"@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0..\setup-firewall.ps1`"`r`n" | Set-Content -Path $batLauncherPath -Encoding ASCII

$exePath = Join-Path $targetPath "PcControlServer.exe"
if (-not (Test-Path $exePath)) {
    Write-Host "[ERROR] No se encontró el ejecutable esperado en $exePath" -ForegroundColor Red
    exit 1
}

if ($wasRunning) {
    Write-Host "[INFO] Reiniciando PcControlServer actualizado en segundo plano..." -ForegroundColor Cyan
    Start-Process -FilePath $exePath -WorkingDirectory $targetPath
}

$sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
Write-Host ""
Write-Host "[2/2] Publicación completada con éxito." -ForegroundColor Green
Write-Host "      Ejecutable : $exePath ($sizeMb MB)"
Write-Host "      Config     : $existingConfigPath"
Write-Host "      Macros     : $existingMacrosPath"
