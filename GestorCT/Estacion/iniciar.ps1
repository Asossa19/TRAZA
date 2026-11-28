# Inicia la Estación de prueba del Gestor CT (PC conectada al pozo Fluke 9143).
# Uso:
#   powershell -File GestorCT\Estacion\iniciar.ps1   -> abre http://localhost:5081 (solo esta PC)
# El servidor central se configura en appsettings.json (Servidor:Url). El puerto del pozo y el modo simulado se eligen en la página.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
# Impresora de etiquetas (Brady M511): solo avisa si falta su controlador; la Estación funciona igual sin ella.
if (-not (Get-PrinterDriver -Name 'M511' -ErrorAction SilentlyContinue)) {
    Write-Host 'Aviso: esta PC no tiene el controlador de la impresora de etiquetas Brady M511. Para imprimir etiquetas, ejecute una vez instalar_impresora.ps1 (con la impresora desconectada).' -ForegroundColor Yellow
}
Write-Host 'Abrir http://localhost:5081  (Ctrl+C para detener)'
dotnet run --no-launch-profile
