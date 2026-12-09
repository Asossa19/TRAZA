# Inicia el portal «TRAZA Estación» (fase 3: banco Presión) en http://localhost:5082 (solo esta PC).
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
Write-Host 'Abrir http://localhost:5082  (Ctrl+C para detener)'
dotnet run --no-launch-profile
