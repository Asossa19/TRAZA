# Inicia la Estación de prueba del Gestor CT (PC conectada al pozo Fluke 9143).
# Uso:
#   powershell -File GestorCT\Estacion\iniciar.ps1   -> abre http://localhost:5081 (solo esta PC)
# El servidor central se configura en appsettings.json (Servidor:Url). El puerto del pozo y el modo simulado se eligen en la página.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Write-Host 'Abrir http://localhost:5081  (Ctrl+C para detener)'
dotnet run --no-launch-profile
