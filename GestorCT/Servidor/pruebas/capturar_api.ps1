# Gestor CT · captura las respuestas de la API (solo GET) en una carpeta, para comparar dos servidores o el antes y el después
# de cambiar de motor (SQLite → SQL Server). Solo lee: no crea, no aprueba ni modifica nada.
# Uso:
#   powershell -File capturar_api.ps1 -Url http://localhost:5082 -Carpeta antes                       (cuenta de Windows)
#   powershell -File capturar_api.ps1 -Url http://localhost:5092 -Carpeta despues -Usuario asossa     (servidor en modo Desarrollo)
#   powershell -File capturar_api.ps1 -Comparar antes,despues                                         (compara dos capturas)
# Al comparar se ignoran los campos que cambian solos: "ultima" de cada usuario (se actualiza en cada pedido),
# la versión del servidor, "sincronizado" de cada tag y el estado de la sincronización con el Gestor de Tags.
param([string]$Url, [string]$Carpeta, [string]$Usuario, [string[]]$Comparar)
$ErrorActionPreference = 'Stop'

function Normalizar([string]$nombre, [string]$texto) {
    $texto = [regex]::Replace($texto, '"ultima":(null|"[^"]*")', '"ultima":"*"')
    $texto = [regex]::Replace($texto, '"version":"[0-9.]+"', '"version":"*"')
    $texto = [regex]::Replace($texto, '"sincronizado":(null|"[^"]*")', '"sincronizado":"*"')   # cambia en cada sincronización (cada 60 min)
    return $texto
}

if ($Comparar) {
    if ($Comparar.Count -eq 1) { $Comparar = $Comparar[0].Split(',') }   # con "powershell -File" la lista llega como un solo texto
    if ($Comparar.Count -ne 2) { throw 'Uso: -Comparar carpetaA,carpetaB' }
    $a = (Resolve-Path $Comparar[0]).Path; $b = (Resolve-Path $Comparar[1]).Path
    $iguales = 0; $distintos = 0
    foreach ($f in Get-ChildItem $a -File | Sort-Object Name) {
        if ($f.Name -like 'sincronizacion*') { continue }
        $g = Join-Path $b $f.Name
        if (-not (Test-Path $g)) { Write-Host "FALTA en B: $($f.Name)"; $distintos++; continue }
        if ($f.Extension -eq '.json') {
            $x = Normalizar $f.Name ([IO.File]::ReadAllText($f.FullName, [Text.Encoding]::UTF8))
            $y = Normalizar $f.Name ([IO.File]::ReadAllText($g, [Text.Encoding]::UTF8))
        } else {
            $x = (Get-FileHash $f.FullName).Hash; $y = (Get-FileHash $g).Hash
        }
        if ($x -ceq $y) { $iguales++ } else {
            $distintos++; $i = 0
            while ($i -lt [Math]::Min($x.Length, $y.Length) -and $x[$i] -ceq $y[$i]) { $i++ }
            $d = [Math]::Max(0, $i - 60)
            Write-Host "DISTINTO: $($f.Name) (desde el carácter $i)"
            Write-Host "   A: $($x.Substring($d, [Math]::Min(160, $x.Length - $d)))"
            Write-Host "   B: $($y.Substring($d, [Math]::Min(160, $y.Length - $d)))"
        }
    }
    foreach ($g in Get-ChildItem $b -File) { if (-not (Test-Path (Join-Path $a $g.Name))) { Write-Host "FALTA en A: $($g.Name)"; $distintos++ } }
    Write-Host "Comparación: $iguales iguales, $distintos distintos."
    if ($distintos -gt 0) { exit 1 } else { exit 0 }
}

if (-not $Url -or -not $Carpeta) { throw 'Uso: -Url <http://...> -Carpeta <carpeta> [-Usuario <cuenta>]  ·  o  -Comparar A,B' }
New-Item -ItemType Directory -Force $Carpeta | Out-Null
$Url = $Url.TrimEnd('/')
$h = @{}; if ($Usuario) { $h['X-Usuario-Dev'] = $Usuario }
$n = 0
function Bajar([string]$ruta, [string]$nombre) {
    $f = Join-Path $Carpeta $nombre
    Invoke-WebRequest -Uri ($Url + $ruta) -Headers $h -UseDefaultCredentials -UseBasicParsing -OutFile $f
    $script:n++
    if ($nombre.EndsWith('.json')) { return ([IO.File]::ReadAllText((Resolve-Path $f).Path, [Text.Encoding]::UTF8) | ConvertFrom-Json) }
}
function Limpio([string]$s) { return ($s -replace '[^A-Za-z0-9_-]', '_') }

Bajar '/api/yo' 'yo.json' | Out-Null
Bajar '/api/sincronizacion' 'sincronizacion.json' | Out-Null
Bajar '/api/estacion/version' 'estacion_version.json' | Out-Null
Bajar '/api/usuarios' 'usuarios.json' | Out-Null
$centrales = Bajar '/api/centrales' 'centrales.json'
$tags = Bajar '/api/tags' 'tags.json'
foreach ($c in $centrales) { Bajar ('/api/tags?central=' + [uri]::EscapeDataString($c.central)) ('tags_central_' + (Limpio $c.central) + '.json') | Out-Null }
Bajar '/api/tags?estado=sin_prueba' 'tags_sin_prueba.json' | Out-Null
foreach ($t in $tags) {
    Bajar ('/api/tags/' + $t.tid) ('tag_' + (Limpio $t.tid) + '.json') | Out-Null
    Bajar ('/api/tags/' + $t.tid + '/asignacion') ('tag_' + (Limpio $t.tid) + '_asignacion.json') | Out-Null
}
$sensores = Bajar '/api/sensores' 'sensores.json'
Bajar '/api/sensores?libres=true' 'sensores_libres.json' | Out-Null
foreach ($s in $sensores) { Bajar ('/api/sensores/' + $s.id) ('sensor_' + $s.id + '.json') | Out-Null }
$pruebas = Bajar '/api/pruebas?simuladas=true&limite=2000' 'pruebas_todas.json'
Bajar '/api/pruebas' 'pruebas.json' | Out-Null
foreach ($p in $pruebas) {
    Bajar ('/api/pruebas/' + $p.id + '?muestras=true') ('prueba_' + $p.id + '.json') | Out-Null
    Bajar ('/api/pruebas/' + $p.id + '/acuse') ('prueba_' + $p.id + '_acuse.json') | Out-Null
    $det = Get-Content (Join-Path $Carpeta ('prueba_' + $p.id + '.json')) -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($det.prueba.ficha_json) {
        foreach ($foto in ($det.prueba.ficha_json | ConvertFrom-Json).fotos) { Bajar ('/api/pruebas/' + $p.id + '/fotos/' + $foto.n) ('prueba_' + $p.id + '_foto' + $foto.n + '.bin') | Out-Null }
    }
}
if ($pruebas.Count -gt 0) { Bajar ('/api/pruebas?ids=' + (($pruebas | Select-Object -First 20 | ForEach-Object { $_.id }) -join ',')) 'pruebas_ids.json' | Out-Null }
Bajar '/api/descartes?limite=2000' 'descartes.json' | Out-Null
Bajar '/api/patrones' 'patrones.json' | Out-Null
$cal = Bajar '/api/calibraciones-pozo' 'calibraciones_pozo.json'
foreach ($c in $cal) { Bajar ('/api/calibraciones-pozo/' + $c.id) ('calpozo_' + $c.id + '.json') | Out-Null }
Bajar '/api/rondas?cerradas=true' 'rondas.json' | Out-Null
Bajar '/api/mis-rondas' 'mis_rondas.json' | Out-Null
Bajar '/api/tablero' 'tablero.json' | Out-Null
$hoy = Get-Date
foreach ($m in -1..6) { $mes = $hoy.AddMonths($m).ToString('yyyy-MM'); Bajar ('/api/calendario?mes=' + $mes) ('calendario_' + $mes + '.json') | Out-Null }
Bajar '/api/bitacora?limite=2000' 'bitacora.json' | Out-Null
Write-Host "Capturadas $n respuestas de $Url en $((Resolve-Path $Carpeta).Path)"
