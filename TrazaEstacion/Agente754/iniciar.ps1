# Inicia el agente del Fluke 754 (TRAZA Estación · banco de presión) en http://127.0.0.1:5091 (solo esta PC).
# Requiere el .NET 10 de 32 bits (C:\Program Files (x86)\dotnet) y DPCTrack2 instalado (dpclnk3.dll).
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if (-not (Test-Path 'C:\Program Files (x86)\dotnet\shared\Microsoft.AspNetCore.App')) {
    Write-Host 'Falta ASP.NET Core 10 de 32 bits (x86). Instálelo antes de iniciar el agente.' -ForegroundColor Red; exit 1
}
Write-Host 'Agente del 754 en http://127.0.0.1:5091  (Ctrl+C para detener)'
dotnet run --no-launch-profile
