# Captura respuestas GET de TRAZA (o del Gestor de Tags anterior) en una carpeta, y compara dos capturas. Solo lee.
# Uso:
#   powershell -File capturar.ps1 -Url http://localhost:5080 -Carpeta antes
#   powershell -File capturar.ps1 -Url http://localhost:5079 -Carpeta ensayo
#   powershell -File capturar.ps1 -Comparar antes,ensayo
# Para el módulo Calibraciones (Gestor CT) se usa Traza\Calibraciones\pruebas\capturar_api.ps1 con la dirección …/ct (o la del
# Gestor CT anterior, 5082). Al comparar se ignora "generado" (la hora del pedido).
param([string]$Url, [string]$Carpeta, [string[]]$Comparar)
$ErrorActionPreference = 'Stop'
$rutas = [ordered]@{
  'v1_tags'           = '/api/v1/tags'
  'v1_tags_bajas'     = '/api/v1/tags?incluirBajas=true'
  'v1_tags_temp'      = '/api/v1/tags?unidad=%C2%B0C'
  'v1_tag'            = '/api/v1/tags/TG-000123'
  'v1_versiones'      = '/api/v1/tags/TG-000123/versiones'
  'v1_cambios'        = '/api/v1/cambios?desde=2026-11-01T00:00:00Z'
  'v1_alertas'        = '/api/v1/alertas?estado=todas'
  'yo'                = '/api/yo'
  'col_config'        = '/api/col?path=p3_config'
  'doc_admins'        = '/api/doc?path=p3_config&id=admins'
  'cat_tags'          = '/api/catalogo/tags?pagina=0&porPagina=200'
  'cat_tag'           = '/api/catalogo/tags/TG-000123'
  'cat_alertas'       = '/api/catalogo/alertas?estado=todas&limite=500'
  'cat_listas'        = '/api/catalogo/listas'
  'cat_corridas'      = '/api/catalogo/corridas?limite=30'
  'seguimiento'       = '/api/seguimiento'
  'vistas'            = '/api/graficas/vistas'
  'pedidos'           = '/api/graficas/pedidos'
}
if ($Comparar) {
  if ($Comparar.Count -eq 1) { $Comparar = $Comparar[0].Split(',') }
  $a = (Resolve-Path $Comparar[0]).Path; $b = (Resolve-Path $Comparar[1]).Path; $iguales = 0; $distintos = 0
  foreach ($f in Get-ChildItem $a -File | Sort-Object Name) {
    $g = Join-Path $b $f.Name
    if (-not (Test-Path $g)) { Write-Host "FALTA en B: $($f.Name)"; $distintos++; continue }
    $x = [IO.File]::ReadAllText($f.FullName) -replace '"generado":"[^"]*"', ''; $y = [IO.File]::ReadAllText($g) -replace '"generado":"[^"]*"', ''
    if ($x -ceq $y) { $iguales++ } else {
      $distintos++; $i = 0; while ($i -lt [Math]::Min($x.Length, $y.Length) -and $x[$i] -ceq $y[$i]) { $i++ }; $d = [Math]::Max(0, $i - 60)
      Write-Host "DISTINTO: $($f.Name) (desde el carácter $i)"
      Write-Host "   A: $($x.Substring($d, [Math]::Min(170, $x.Length - $d)))"; Write-Host "   B: $($y.Substring($d, [Math]::Min(170, $y.Length - $d)))"
    }
  }
  Write-Host "Comparación: $iguales iguales, $distintos distintos."; exit
}
if (-not $Url -or -not $Carpeta) { throw 'Uso: -Url <dirección> -Carpeta <carpeta>   o   -Comparar <a>,<b>' }
New-Item -ItemType Directory -Force $Carpeta | Out-Null
foreach ($k in $rutas.Keys) {
  try { $w = Invoke-WebRequest -UseBasicParsing -UseDefaultCredentials ($Url.TrimEnd('/') + $rutas[$k]); $t = "$([int]$w.StatusCode)`n" + [Text.Encoding]::UTF8.GetString($w.RawContentStream.ToArray()) }
  catch { $t = "$(if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { 0 })`n" }
  [IO.File]::WriteAllText((Join-Path $Carpeta "$k.txt"), $t)
}
Write-Host "Capturadas $($rutas.Count) respuestas de $Url en $Carpeta"
