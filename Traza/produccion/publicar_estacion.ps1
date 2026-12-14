# Publica la Estación de esta PC para que producción corra lo PUBLICADO y no el código (fase 2 del orden, 2026-12-14).
#   portal -> TRAZA Estación, http://localhost:5081
#   pozo   -> agente del pozo Fluke 9143, http://127.0.0.1:5092
#   agente -> agente del Fluke 754, http://127.0.0.1:5091 (32 bits)
# Cada pieza queda en TrazaEstacion\publicar\<pieza>_nuevo. NO detiene nada (nunca corta una prueba): la versión nueva entra en uso
# la próxima vez que arranca esa pieza (arrancar_estacion_portal.ps1 / arrancar_estacion_presion.ps1, que dejan la anterior en
# <pieza>_anterior para volver atrás). Para ponerla en uso ya: detener la pieza (sin pruebas corriendo) y Start-ScheduledTask.
# Uso:  powershell -ExecutionPolicy Bypass -File Traza\produccion\publicar_estacion.ps1 [-Que portal|pozo|agente|todo]
param([ValidateSet('portal', 'pozo', 'agente', 'todo')][string]$Que = 'todo')
$ErrorActionPreference = 'Stop'
$raiz = (Resolve-Path (Join-Path $PSScriptRoot '..\..\TrazaEstacion')).Path
$destino = Join-Path $raiz 'publicar'
$piezas = [ordered]@{
    portal = 'Portal\TrazaEstacion.Portal.csproj'
    pozo   = 'AgentePozo\TrazaEstacion.AgentePozo.csproj'
    agente = 'Agente754\TrazaEstacion.Agente754.csproj'   # win-x86, sin autocontener (lo fija su .csproj)
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$commit = git -C $raiz log -1 --format='%h (%ad)' --date=format:'%Y-%m-%d %H:%M' 2>$null
$pendientes = @(git -C $raiz status --short -- . 2>$null).Count
foreach ($k in $piezas.Keys) {
    if ($Que -ne 'todo' -and $Que -ne $k) { continue }
    $nuevo = Join-Path $destino "${k}_nuevo"
    if (Test-Path $nuevo) { Remove-Item $nuevo -Recurse -Force }
    Write-Host "Publicando $k…"
    & dotnet publish (Join-Path $raiz $piezas[$k]) -c Release -o $nuevo --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "La publicación de $k falló: producción sigue con la versión que tenía." }
    $version = "commit $commit · publicado $(Get-Date -Format 'yyyy-MM-dd HH:mm')" + $(if ($pendientes) { " · OJO: con $pendientes cambios sin commit" } else { '' })
    Set-Content (Join-Path $nuevo 'VERSION.txt') $version -Encoding UTF8
    Write-Host "  listo: $nuevo"
    Write-Host "  entra en uso cuando $k vuelva a arrancar ($version)"
}
