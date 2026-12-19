<#
.SYNOPSIS
    Compila y empaqueta PC Control Hub v2.0 en un ejecutable único autónomo (.exe) para Windows 10 Pro x64.
#>
param(
    [string]$OutputDir = "publish"
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Definition
Set-Location $scriptDir

$targetPath = Join-Path $scriptDir $OutputDir

$wasRunning = $false
$runningProcs = Get-Process -Name "PcControlServer" -ErrorAction SilentlyContinue
if ($runningProcs) {
    $wasRunning = $true
    Write-Host "[INFO] Cerrando instancia activa de PcControlServer para actualizar el ejecutable..." -ForegroundColor Yellow
    $runningProcs | Stop-Process -Force
    $runningProcs | Wait-Process -Timeout 8 -ErrorAction SilentlyContinue
    Start-Sleep -Milliseconds 900
}

$savedConfig = $null
$existingConfigPath = Join-Path $targetPath "config.json"
if (Test-Path $existingConfigPath) {
    $savedConfig = Get-Content $existingConfigPath -Raw
}

if (-not (Test-Path $targetPath)) {
    New-Item -ItemType Directory -Path $targetPath -Force | Out-Null
} else {
    $oldExe = Join-Path $targetPath "PcControlServer.exe"
    if (Test-Path $oldExe) {
        Remove-Item -Path $oldExe -Force
    }
    $legacyMacros = Join-Path $targetPath "macros.json"
    if (Test-Path $legacyMacros) {
        Remove-Item -Path $legacyMacros -Force
    }
}

Write-Host "[1/2] Publicando PcControlServer v2.0 (win-x64, self-contained, single-file)..." -ForegroundColor Cyan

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

if ($savedConfig) {
    try {
        $parsedOld = $savedConfig | ConvertFrom-Json
        if ($null -eq $parsedOld.PSObject.Properties["useTls"]) {
            $parsedOld | Add-Member -NotePropertyName "useTls" -NotePropertyValue $true
        }
        if ($null -eq $parsedOld.PSObject.Properties["requireDeviceApproval"]) {
            $parsedOld | Add-Member -NotePropertyName "requireDeviceApproval" -NotePropertyValue $true
        }
        if ($null -eq $parsedOld.PSObject.Properties["allowAllDrives"]) {
            $parsedOld | Add-Member -NotePropertyName "allowAllDrives" -NotePropertyValue $true
        }
        if ($null -eq $parsedOld.PSObject.Properties["allowedBrowseRoots"]) {
            $parsedOld | Add-Member -NotePropertyName "allowedBrowseRoots" -NotePropertyValue @()
        }
        if ($parsedOld.authToken -eq "pccontrol-s21-secret-2026") {
            $parsedOld.authToken = ""
        }
        $parsedOld | ConvertTo-Json -Depth 5 | Set-Content -Path $existingConfigPath -Encoding UTF8
    }
    catch {
        # Mantener config.json recién publicado si el anterior era inválido
    }
}

$batLauncherPath = Join-Path $targetPath "configurar-red-y-firewall.bat"
"@echo off`r`npowershell -NoProfile -ExecutionPolicy Bypass -File `"%~dp0..\setup-firewall.ps1`"`r`n" | Set-Content -Path $batLauncherPath -Encoding ASCII

$exePath = Join-Path $targetPath "PcControlServer.exe"
if (-not (Test-Path $exePath)) {
    Write-Host "[ERROR] No se encontró el ejecutable esperado en $exePath" -ForegroundColor Red
    exit 1
}

if ($wasRunning) {
    Write-Host "[INFO] Reiniciando PcControlServer actualizado en segundo plano..." -ForegroundColor Cyan
    Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{
        CommandLine = "`"$exePath`""
        CurrentDirectory = $targetPath
    } | Out-Null
}

$sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
Write-Host ""
Write-Host "[2/2] Publicación completada con éxito." -ForegroundColor Green
Write-Host "      Ejecutable : $exePath ($sizeMb MB)"
Write-Host "      Config     : $existingConfigPath"
