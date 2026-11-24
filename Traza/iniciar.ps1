# Inicia TRAZA (rama portal · instancia de desarrollo).
# Uso:
#   powershell -File Traza\iniciar.ps1               -> http://localhost:5070 con su cuenta de Windows
#   powershell -File Traza\iniciar.ps1 -Desarrollo   -> usuario fijo, solo desde esta PC (?usuario=otro prueba como otra persona)
# appsettings.json trae valores SEGUROS para desarrollo: base GestorTags_prueba, sin consultas a HISTORIAN03 y respaldos aparte.
# Así no se duplican las revisiones diarias del Gestor de Tags real (5080). Los valores de producción se ponen al publicar.
# Para probar una revisión: $env:Gestor__Historian__Simulacion = '<carpeta de exportar-foto>'; $env:Gestor__Historian__Activo = 'true'
param([switch]$Desarrollo)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($Desarrollo) {
    $env:Gestor__Autenticacion = 'Desarrollo'
    $env:Gestor__BaseDatos = 'datos/prueba.db'
    Write-Host 'Modo DESARROLLO · usuario fijo · solo desde esta PC'
}
Write-Host 'TRAZA · http://localhost:5070  (Ctrl+C para detener)'
dotnet run --no-launch-profile
