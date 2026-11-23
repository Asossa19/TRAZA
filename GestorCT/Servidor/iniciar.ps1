# Inicia el servidor del Gestor CT (Gestor de Calibraciones de Temperatura).
# Uso:
#   powershell -File GestorCT\Servidor\iniciar.ps1              -> base real datos\gestorct.db, cuenta de Windows (http://localhost:5082)
#   powershell -File GestorCT\Servidor\iniciar.ps1 -Desarrollo  -> base de PRUEBA datos\prueba.db, usuario fijo (solo esta PC);
#                                                                   ?usuario=otro en la dirección prueba como otra persona
param([switch]$Desarrollo)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($Desarrollo) {
    $env:GestorCT__Autenticacion = 'Desarrollo'
    $env:GestorCT__BaseDatos = 'datos/prueba.db'
    $env:GestorCT__Respaldos = 'datos/respaldos_prueba'
    Write-Host 'Modo DESARROLLO · base de prueba datos\prueba.db · solo desde esta PC'
}
Write-Host 'Abrir http://localhost:5082  (Ctrl+C para detener)'
dotnet run --no-launch-profile
