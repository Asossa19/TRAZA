# Publica el Gestor de Tags para llevarlo a un servidor (etapa 6).
# Uso:  powershell -File gestor\publicar.ps1 [-Destino <carpeta>]
# Deja en la carpeta: la aplicación compilada (GestorTags.exe/.dll, web.config para IIS, web\), appsettings.json
# y la página del reporte en pagina\. NO copia la base de datos: se muda con "exportar" / "importar-respaldo".
param([string]$Destino = "$PSScriptRoot\publicar")
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
dotnet publish -c Release -o $Destino --nologo
New-Item -ItemType Directory -Force "$Destino\pagina" | Out-Null
Copy-Item "$PSScriptRoot\..\reportes\Reporte_Situacion_Actual_Tags.html" "$Destino\pagina\" -Force
Write-Host ""
Write-Host "Publicado en $Destino"
Write-Host "Antes de copiarlo al servidor, ajustar en $Destino\appsettings.json:"
Write-Host "  - Gestor:Pagina      = pagina/Reporte_Situacion_Actual_Tags.html"
Write-Host "  - Gestor:ConexionSql = la instancia de SQL Server del servidor"
Write-Host "  - Gestor:Respaldos   = una carpeta de red incluida en el respaldo del servidor"
Write-Host "  - Urls               = la dirección que defina TI"
Write-Host "La base se muda con:  GestorTags.exe exportar respaldo.json.gz  (aquí)  y  GestorTags.exe importar-respaldo respaldo.json.gz  (en el servidor)."
