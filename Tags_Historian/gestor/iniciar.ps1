# Inicia el Gestor de Tags (servidor interno).
# Uso:
#   powershell -File gestor\iniciar.ps1                 -> solo esta PC, con su cuenta de Windows (http://localhost:5080)
#   powershell -File gestor\iniciar.ps1 -Desarrollo     -> modo desarrollo: usuario fijo, bases de PRUEBA
#                                                          (SQL Server: GestorTags_prueba; SQLite: datos\prueba.db)
param([switch]$Desarrollo)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
if ($Desarrollo) {
    $env:Gestor__Autenticacion = 'Desarrollo'
    $env:Gestor__BaseDatos = 'datos/prueba.db'
    $env:Gestor__ConexionSql = 'Server=localhost;Database=GestorTags_prueba;Integrated Security=true;TrustServerCertificate=true;Encrypt=false'
    $env:Gestor__Respaldos = 'datos/respaldos_prueba'
    Write-Host 'Modo DESARROLLO · bases de prueba (GestorTags_prueba o datos\prueba.db) · solo desde esta PC'
}
Write-Host 'Abrir http://localhost:5080  (Ctrl+C para detener)'
dotnet run --no-launch-profile
