# Arranca TRAZA publicado (carpeta de publicar.ps1), oculto, con su registro en <carpeta>\datos\consola.log.
# Uso:
#   powershell -File Traza\produccion\arrancar.ps1             -> PRODUCCIÓN en esta PC: appsettings.Produccion.json (puerto 5080,
#                                                                bases GestorTags y GestorCT reales, HISTORIAN03 activo)
#   powershell -File Traza\produccion\arrancar.ps1 -Ensayo     -> ENSAYO GENERAL: la misma configuración, pero en el puerto 5079,
#                                                                con las copias GestorTags_ensayo y GestorCT_ensayo, sin consultar
#                                                                HISTORIAN03 y con respaldos e informes en <carpeta>\datos\ensayo
# Antes: powershell -File Traza\publicar.ps1   (deja la aplicación en Traza\publicar)
param([switch]$Ensayo, [string]$Carpeta = (Join-Path $PSScriptRoot '..\publicar'))
$ErrorActionPreference = 'Stop'
$Carpeta = (Resolve-Path $Carpeta).Path
$exe = Join-Path $Carpeta 'Traza.exe'
if (-not (Test-Path $exe)) { throw "No está publicado: falta $exe. Ejecute primero Traza\publicar.ps1." }
$puerto = if ($Ensayo) { 5079 } else { 5080 }
if (Get-NetTCPConnection -State Listen -LocalPort $puerto -ErrorAction SilentlyContinue) { throw "El puerto $puerto está ocupado. ¿Sigue corriendo el Gestor de Tags u otro TRAZA?" }

$env:ASPNETCORE_ENVIRONMENT = 'Produccion'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$datos = Join-Path $Carpeta 'datos'
if ($Ensayo) {
    $e = Join-Path $datos 'ensayo'
    $env:Urls = 'http://localhost:5079'
    $env:Gestor__ConexionSql = 'Server=localhost;Database=GestorTags_ensayo;Integrated Security=true;TrustServerCertificate=true;Encrypt=false'
    $env:GestorCT__ConexionSql = 'Server=localhost;Database=GestorCT_ensayo;Integrated Security=true;TrustServerCertificate=true;Encrypt=false'
    $env:Gestor__Historian__Activo = 'false'
    $env:Importador__Activo = 'false'   # 11-12-2026: el ensayo no recoge los envíos de SharePoint (son de producción)
    $env:Copia__Activo = 'false'       # 11-12-2026: la copia del catálogo para Estaciones aisladas tampoco corre en Ensayo
    $env:Gestor__Respaldos = "$e\respaldos"; $env:GestorCT__Respaldos = "$e\ct_respaldos"; $env:GestorCT__Reportes = "$e\ct_reportes"
    $env:GestorCT__GestorTags__Url = 'http://localhost:5079'; $env:Gestor__Calibraciones = 'http://localhost:5079/ct'
}
New-Item -ItemType Directory -Force $datos | Out-Null
$log = Join-Path $datos ($(if ($Ensayo) { 'consola_ensayo.log' } else { 'consola.log' }))
$p = Start-Process -FilePath $exe -WorkingDirectory $Carpeta -WindowStyle Hidden -PassThru -RedirectStandardOutput $log -RedirectStandardError ($log -replace '\.log$', '_errores.log')
Write-Host ("TRAZA {0} · PID {1} · http://localhost:{2} · registro {3}" -f $(if ($Ensayo) { 'ENSAYO' } else { 'PRODUCCIÓN' }), $p.Id, $puerto, $log)
