# Inicia el Monitor del Pozo (Fluke 9143).
# Uso:
#   powershell -File iniciar.ps1          -> abre http://localhost:5081 (solo esta PC)
# El puerto, la velocidad y el modo simulado se eligen en la página (sección Comunicación).
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Write-Host 'Abrir http://localhost:5081  (Ctrl+C para detener)'
dotnet run --no-launch-profile
