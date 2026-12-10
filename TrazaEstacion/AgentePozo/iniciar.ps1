# Inicia el agente del pozo (TRAZA Estación · banco de temperatura) en http://127.0.0.1:5092 (solo esta PC).
# En desarrollo arranca SIMULADO (appsettings.json: Pozo:Simulado = true): nunca abre el COM6 del pozo real.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (Get-NetTCPConnection -State Listen -LocalPort 5092 -ErrorAction SilentlyContinue) {
    Write-Host 'El puerto 5092 ya está ocupado: el agente del pozo ya corre.' -ForegroundColor Yellow; exit 1
}
Write-Host 'Agente del pozo en http://127.0.0.1:5092  (Ctrl+C para detener)'
dotnet run --no-launch-profile
