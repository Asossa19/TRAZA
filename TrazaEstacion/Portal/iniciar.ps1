# Inicia el portal «TRAZA Estación» (bancos Presión y Temperatura) desde el código en http://localhost:5081 (solo esta PC).
# En producción la Estación ya corre en la 5081 (tarea «TRAZA · Estación portal 5081»): este script no arranca si la encuentra encendida.
# Uso:
#   powershell -File TrazaEstacion\Portal\iniciar.ps1                 -> contra TRAZA de producción (appsettings: Traza:Url)
#   powershell -File TrazaEstacion\Portal\iniciar.ps1 -Desarrollo     -> contra TRAZA de desarrollo (5070, modo Desarrollo)
# El agente del 754 (TrazaEstacion\Agente754\iniciar.ps1) se inicia aparte: el portal funciona sin él (avisa en «Equipos»).
param([switch]$Desarrollo)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($Desarrollo) {
    $env:Traza__Url = 'http://localhost:5070'
    if (-not $env:Traza__UsuarioDesarrollo) { $env:Traza__UsuarioDesarrollo = $env:USERNAME.ToLowerInvariant() }
    Write-Host "Modo desarrollo: TRAZA en $env:Traza__Url como $env:Traza__UsuarioDesarrollo" -ForegroundColor Yellow
}
if (-not (Get-PrinterDriver -Name 'M511' -ErrorAction SilentlyContinue)) {
    Write-Host 'Aviso: esta PC no tiene el controlador de la impresora de etiquetas Brady M511 (ver GestorCT\Estacion\instalar_impresora.ps1).' -ForegroundColor Yellow
}
if (Get-NetTCPConnection -State Listen -LocalPort 5081 -ErrorAction SilentlyContinue) {
    Write-Host 'La 5081 ya está en uso (la Estación de producción). Deténgala antes con produccion\detener.ps1 -Que estacion, sin prueba en curso.' -ForegroundColor Red
    exit 1
}
Write-Host 'Abrir http://localhost:5081  (Ctrl+C para detener)'
dotnet run --no-launch-profile
