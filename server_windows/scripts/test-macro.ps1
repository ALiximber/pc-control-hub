Add-Type -AssemblyName System.Windows.Forms
$timestamp = Get-Date -Format "yyyy-MM-dd HH:mm:ss"
$hostName = $env:COMPUTERNAME
$logDir = Join-Path $env:USERPROFILE "Downloads\PCControlHub"
if (-not (Test-Path $logDir)) {
    New-Item -ItemType Directory -Path $logDir -Force | Out-Null
}
$logFile = Join-Path $logDir "macro_powershell_test.txt"
"[$timestamp] Macro PowerShell ejecutada desde Galaxy S21 en $hostName" | Out-File -FilePath $logFile -Append -Encoding UTF8

[System.Windows.Forms.MessageBox]::Show(
    "Macro PowerShell ejecutada con exito en $hostName.`nHora: $timestamp`nRegistro guardado en: $logFile",
    "PC Control Hub - Macro PowerShell",
    [System.Windows.Forms.MessageBoxButtons]::OK,
    [System.Windows.Forms.MessageBoxIcon]::Information
) | Out-Null
