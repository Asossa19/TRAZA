# Publica TRAZA para llevarlo a un servidor.
# Uso:  powershell -File Traza\publicar.ps1 [-Destino <carpeta>]
# Deja en la carpeta la aplicación compilada (Traza.exe/.dll, web.config para IIS, web\ con la página del Taller en web\taller\)
# y appsettings.json. NO copia la base de datos: se muda con "exportar" / "importar-respaldo".
param([string]$Destino = "$PSScriptRoot\publicar")
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet publish -c Release -o $Destino --nologo
Write-Host ""
Write-Host "Publicado en $Destino"
Write-Host "appsettings.json viene con valores de DESARROLLO. Antes de copiarlo al servidor, ajustar:"
Write-Host "  - Gestor:ConexionSql        = la base real en la instancia de SQL Server del servidor"
Write-Host "  - Gestor:Historian:Activo   = true (lectura diaria de HISTORIAN03)"
Write-Host "  - Gestor:Respaldos          = una carpeta de red incluida en el respaldo del servidor"
Write-Host "  - Gestor:Calibraciones      = la dirección de TRAZA más /ct (la usan la ficha y las gráficas)"
Write-Host "  - GestorCT:ConexionSql      = la base GestorCT real; GestorCT:Respaldos y GestorCT:Reportes en carpetas de red"
Write-Host "  - GestorCT:GestorTags:Url   = la dirección de TRAZA (los tags del módulo Calibraciones salen de su API v1)"
Write-Host "  - GestorCT:PermitirAprobarSimuladas = false"
Write-Host "  - Urls                      = la dirección que defina TI"
Write-Host "Las bases se mudan con:  Traza.exe exportar / importar-respaldo (GestorTags)  y  Traza.exe ct-exportar / ct-importar-respaldo (GestorCT)."
Write-Host "Cada Estación de calibración: GestorCT:Url = la dirección de TRAZA más /ct."
