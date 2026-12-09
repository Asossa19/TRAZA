# TRAZA · Taller de nombres · reorganización de los sistemas (reunión del 07-12-2026).
#
# Qué hace (todo por la API de TRAZA, como si lo hiciera un administrador en la página: queda en la bitácora
# gestion.cambios y las páginas abiertas se actualizan en tiempo real):
#   - COJ se divide en CEG, CGG, CET y CGT según el código que trae el nombre del tag. COJ deja de existir.
#   - Renombres: OHR→HPU, OHL→LPU, PRO→PROT, SUB→ST, MED→MET, SAX→SSP, OPE→CONT.
#   - Nuevo TRAFO: tags con TRAFO, TRAF, TRANSFORMADOR, TR1/TR2/TR-1/TR-2 o TSA-n en el nombre que hoy están en SUB, PRO,
#     OBH, GEN o SAX. No entran las celdas CTR1/CTR2 (van a ST), el trafo de excitación (queda en EXC) ni los relés de
#     protección del trafo (PROT, RELE_BLOQ, 86-TR, 7UT85, SR745: quedan en PROT).
#   - Los tags con CCG en el nombre (6 de Cubujuquí dados de baja: CCG fue un error de digitación de CGG, corregido el 03-11-2021) son de CGG: se les pone una clasificación
#     manual en el catálogo (central y unidad las de hoy, sistema CGG) para que la revisión diaria la respete.
#   - Nuevo PLG (panel local generador): los tags de SAX con PLG en el nombre. El resto de SAX va a SSP.
#   - Cada tag movido recibe una línea en su bitácora (hist) con la carpeta anterior y la nueva.
#   - Las solicitudes de cambio (p3_cr) que guardan una carpeta con un código viejo pasan al código nuevo.
#   - Al final, catalogo.clasificacion (tabla derivada, la recalcula la revisión diaria) se pone al día por SQL.
#
# Uso:
#   powershell -File migraciones\2026-12-07_sistemas_taller.ps1                       -> simulación contra http://localhost:5071
#   powershell -File migraciones\2026-12-07_sistemas_taller.ps1 -Aplicar              -> aplica en desarrollo
#   powershell -File migraciones\2026-12-07_sistemas_taller.ps1 -Url http://localhost:5080 -Produccion [-Aplicar]
# La simulación no escribe nada: deja el informe (CSV) y el resumen. Con -Aplicar, antes de escribir, guarda un respaldo
# JSON de todas las colecciones que lee. Se puede repetir: lo ya migrado no se vuelve a tocar.
param(
    [string]$Url = 'http://localhost:5071',
    [switch]$Aplicar,
    [switch]$Produccion,
    [string]$Base = '',
    [string]$Salida = ''
)
$ErrorActionPreference = 'Stop'
$Url = $Url.TrimEnd('/')
$esProd = $Url -match ':5080(/|$)'
if ($esProd -and -not $Produccion) { throw 'La URL es la de producción (5080): agregue -Produccion para confirmarlo.' }
if (-not $Base) { $Base = if ($esProd) { 'GestorTags' } else { 'GestorTags_prueba' } }
if (-not $esProd -and $Base -eq 'GestorTags') { throw 'Contra desarrollo no se toca la base GestorTags.' }
if (-not $Salida) { $Salida = Join-Path $PSScriptRoot '..\datos\migraciones' }
New-Item -ItemType Directory -Force $Salida | Out-Null
$sello = Get-Date -Format 'yyyyMMdd_HHmmss'
$modo = if ($Aplicar) { 'APLICAR' } else { 'SIMULACIÓN' }
Write-Host "Reorganización de sistemas · $modo · $Url · base $Base"

Add-Type -AssemblyName System.Web.Extensions
$js = New-Object System.Web.Script.Serialization.JavaScriptSerializer
$js.MaxJsonLength = [int]::MaxValue; $js.RecursionLimit = 256

function Llamar([string]$metodo, [string]$ruta, [string]$cuerpo = $null) {
    $req = [System.Net.HttpWebRequest]::Create($Url + $ruta)
    $req.Method = $metodo; $req.UseDefaultCredentials = $true; $req.Timeout = 120000
    if ($null -ne $cuerpo -and $cuerpo -ne '') {
        $b = [Text.Encoding]::UTF8.GetBytes($cuerpo)
        $req.ContentType = 'application/json; charset=utf-8'; $req.ContentLength = $b.Length
        $s = $req.GetRequestStream(); $s.Write($b, 0, $b.Length); $s.Close()
    }
    try { $resp = $req.GetResponse() }
    catch [System.Net.WebException] {
        $r = $_.Exception.Response
        if ($r) { $t = (New-Object IO.StreamReader($r.GetResponseStream(), [Text.Encoding]::UTF8)).ReadToEnd(); throw "$metodo $ruta -> $([int]$r.StatusCode): $t" }
        throw
    }
    $t = (New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)).ReadToEnd(); $resp.Close(); return $t
}
function Ruta([string]$col, [string]$id) { "/api/doc?path=$([uri]::EscapeDataString($col))&id=$([uri]::EscapeDataString($id))" }
function Guardar([string]$col, [string]$id, $data) { [void](Llamar 'PUT' (Ruta $col $id) ($js.Serialize($data))) }
function Borrar([string]$col, [string]$id) { [void](Llamar 'DELETE' (Ruta $col $id)) }
function Copia($o) { $js.DeserializeObject($js.Serialize($o)) }   # copia profunda
function Lista($a) { if ($null -eq $a) { return @() }; return @($a) }

# ---- Reglas (las mismas de p3SisAuto en el Taller) ----
$viejos = @('COJ', 'OHR', 'OHL', 'PRO', 'SUB', 'MED', 'SAX', 'OPE')
$renombre = @{ OHR = 'HPU'; OHL = 'LPU'; PRO = 'PROT'; SUB = 'ST'; MED = 'MET'; SAX = 'SSP'; OPE = 'CONT' }
$rxTrafo = '(^|[_\- ])(TRAFO\d*|TRAF|TRANSFORMADOR|TR-?\d|TSA-?\d)(?=$|[_\- ])'
$rxRele = 'PROT|RELE_BLOQ|86-TR|7UT85|SR745'
$rxCoj = '(?:^|[^A-Z])(CEG|CGG|CCG|CET|CGT)(?![A-Z])'   # CCG (tags nuevos de CUBU) = CGG, decisión del usuario 07-12-2026
function NuevoSistema([string]$s, [string]$tag) {
    $n = $tag.ToUpperInvariant()
    if ($s -eq 'COJ') { $m = [regex]::Match($n, $rxCoj); if ($m.Success) { return ($m.Groups[1].Value -replace '^CCG$', 'CGG') }; return $null }
    if (@('SUB', 'PRO', 'OBH', 'GEN', 'SAX') -contains $s -and [regex]::IsMatch($n, $rxTrafo) -and -not [regex]::IsMatch($n, '(^|_)CTR\d') -and
        -not ($s -eq 'PRO' -and [regex]::IsMatch($n, $rxRele))) { return 'TRAFO' }
    if ($s -eq 'SAX') { if ($n.Contains('PLG')) { return 'PLG' } else { return 'SSP' } }
    if ($renombre.ContainsKey($s)) { return $renombre[$s] }
    return $s
}
# Para las referencias en el diccionario (lim/inc/exc): a qué códigos nuevos equivale un código viejo.
$equivale = @{ COJ = @('CEG', 'CGG', 'CET', 'CGT'); OHR = @('HPU'); OHL = @('LPU'); PRO = @('PROT', 'TRAFO'); SUB = @('ST', 'TRAFO'); MED = @('MET'); SAX = @('SSP', 'PLG', 'TRAFO'); OPE = @('CONT') }

# Diccionario nuevo de SISTEMA, en orden. Base = código viejo del que se copian los límites (lim/exc/inc/nn).
$nuevos = @(
    @{ code = 'CEG'; base = 'COJ'; desc = 'Cojinete de empuje del generador' },
    @{ code = 'CGG'; base = 'COJ'; desc = 'Cojinete guía del generador' },
    @{ code = 'CET'; base = 'COJ'; desc = 'Cojinete de empuje de la turbina' },
    @{ code = 'CGT'; base = 'COJ'; desc = 'Cojinete guía de la turbina' },
    @{ code = 'HPU'; base = 'OHR'; desc = 'Unidad hidráulica de alta presión (oleohidráulico de regulación)' },
    @{ code = 'LPU'; base = 'OHL'; desc = 'Unidad hidráulica de baja presión (oleohidráulico de lubricación)' },
    @{ code = 'REF' },
    @{ code = 'EXC' },
    @{ code = 'PROT'; base = 'PRO'; desc = 'Protecciones' },
    @{ code = 'TUR' },
    @{ code = 'GEN' },
    @{ code = 'OBH' },
    @{ code = 'ST'; base = 'SUB'; desc = 'Subestación' },
    @{ code = 'TRAFO'; base = 'SUB'; desc = 'Transformador'; sinLimites = $true },
    @{ code = 'MET'; base = 'MED'; desc = 'Medición eléctrica' },
    @{ code = 'SSP'; base = 'SAX'; desc = 'Sistema de servicio propio' },
    @{ code = 'PLG'; base = 'SAX'; desc = 'Panel local generador'; sinLimites = $true },
    @{ code = 'CONT'; base = 'OPE'; desc = 'Operación (contadores)' },
    @{ code = 'OTR' }
)

# ---- Lectura ----
$yo = $js.DeserializeObject((Llamar 'GET' '/api/yo'))
$uid = [string]$yo['id']; if (-not $uid) { throw 'No se pudo leer el usuario (/api/yo).' }
Write-Host "Usuario: $($yo['name']) ($uid)"
$colecciones = @('p3_valores', 'p3_estructuras', 'p3_cr', 'p3_CHAZ', 'p3_CHDJ', 'p3_CHLE', 'p3_CHOCO1', 'p3_CHOCO2', 'p3_CHOCO3', 'p3_CHPL', 'p3_CUBU', 'p3_SOLAR', 'p3_TEST')
$crudo = [ordered]@{}; $docs = @{}
foreach ($c in $colecciones) {
    $t = Llamar 'GET' "/api/col?path=$c"; $crudo[$c] = $t
    $docs[$c] = (Lista ($js.DeserializeObject($t))['docs'])
}
$Dic = @{}; foreach ($d in $docs['p3_valores']) { $Dic[[string]$d['id']] = $d['data'] }
$posSistema = @{}   # plantilla -> posición de SISTEMA en la ruta
foreach ($d in $docs['p3_estructuras']) { $f = Lista $d['data']['fields']; $i = [array]::IndexOf([object[]]$f, 'SISTEMA'); if ($i -ge 0) { $posSistema[[string]$d['id']] = $i } }

# ---- Cálculo ----
$ahora = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
$nota = 'Reorganización de sistemas (reunión 07-12-2026)'
$filas = New-Object System.Collections.Generic.List[object]
$cambiosTags = New-Object System.Collections.Generic.List[object]
$sinCodigo = 0
foreach ($c in $colecciones) {
    if (@('p3_valores', 'p3_estructuras', 'p3_cr') -contains $c) { continue }   # el resto son las colecciones de cada central
    foreach ($d in $docs[$c]) {
        $x = $d['data']; $tpl = [string]$x['tpl']; $tag = [string]$x['tag']; if (-not $tag) { $tag = [string]$d['id'] }
        $desc = [string]$x['desc']; $txt = ($tag + ' ' + $desc).ToUpperInvariant()
        if (-not $tpl -or $tpl -eq '__del' -or -not $posSistema.ContainsKey($tpl)) { continue }
        $path = Lista $x['path']; $si = $posSistema[$tpl]; if ($path.Count -le $si) { continue }
        $s = [string]$path[$si]; $n = NuevoSistema $s $tag
        $dudoso = @()
        if ($s -eq 'COJ') {
            $md = [regex]::Match($desc.ToUpperInvariant(), $rxCoj)
            if ($null -eq $n) { $dudoso += 'COJ sin código de cojinete en el nombre: queda en COJ'; $sinCodigo++ }
            elseif ($md.Success -and $md.Groups[1].Value -ne $n) { $dudoso += "el nombre dice $n y la descripción $($md.Groups[1].Value): se sigue el nombre" }
        }
        if ($n -eq 'SSP' -and $txt -match 'PANEL LOCAL') { $dudoso += 'la descripción dice PANEL LOCAL GRUPO, pero el nombre no trae PLG: va a SSP' }
        if ($n -ne 'PLG' -and $s -ne 'SAX' -and $txt -match 'PLG|PANEL LOCAL') { $dudoso += "parece del panel local (PLG), pero no estaba en SAX: queda en $n" }
        $esTrafo = [regex]::IsMatch($tag.ToUpperInvariant(), $rxTrafo) -or $txt -match 'TRANSFORMADOR'
        if ($esTrafo -and $n -ne 'TRAFO') { $dudoso += "menciona el transformador, pero queda en $n" }
        if ($null -eq $n) { $n = $s }
        $filas.Add([pscustomobject]@{ central = [string]$x['central']; tag = $tag; antes = $s; nuevo = $n; carpeta_antes = ($path -join '/'); carpeta_nueva = ''; descripcion = $desc; dudoso = ($dudoso -join ' · '); col = $c; id = [string]$d['id'] })
        if ($n -ne $s) {
            $np = @($path); $np[$si] = $n; $filas[$filas.Count - 1].carpeta_nueva = ($np -join '/')
            $nb = Copia $x; $nb['path'] = [object[]]$np
            $h = @(Lista $x['hist']); if ($h.Count -gt 79) { $h = $h[($h.Count - 79)..($h.Count - 1)] }
            $st = if ($x['state']) { [string]$x['state'] } else { 'pend' }
            $h += , @{ at = $ahora; by = $uid; dept = [string]$x['dept']; st = $st; ch = @{ carpeta = @(($path -join '/'), ($np -join '/')) }; note = "${nota}: $s → $n" }
            $nb['hist'] = [object[]]$h
            $cambiosTags.Add(@{ col = $c; id = [string]$d['id']; data = $nb })
        }
    }
}

# Solicitudes de cambio: base.path y final.path
$cambiosCr = New-Object System.Collections.Generic.List[object]
foreach ($d in $docs['p3_cr']) {
    $x = Copia $d['data']; $tocado = $false
    $tag = ([string]$d['id']) -replace '^[^_]*__', ''
    foreach ($k in @('base', 'final')) {
        $o = $x[$k]; if ($null -eq $o -or -not ($o -is [System.Collections.IDictionary])) { continue }
        $tpl = [string]$o['tpl']; if (-not $posSistema.ContainsKey($tpl)) { continue }
        $p = @(Lista $o['path']); $si = $posSistema[$tpl]
        if ($p.Count -gt $si -and $viejos -contains [string]$p[$si]) { $nn = NuevoSistema ([string]$p[$si]) $tag; if ($nn) { $p[$si] = $nn; $o['path'] = [object[]]$p; $tocado = $true } }
    }
    if ($tocado) { $cambiosCr.Add(@{ id = [string]$d['id']; data = $x }) }
}

# Diccionario: códigos nuevos, orden y referencias en lim/inc/exc de otros códigos
$valoresPut = New-Object System.Collections.Generic.List[object]; $valoresDel = New-Object System.Collections.Generic.List[string]
$ord = 0
foreach ($nv in $nuevos) {
    $id = "SISTEMA.$($nv.code)"
    if ($Dic.ContainsKey($id)) {
        if ([int]$Dic[$id]['ord'] -ne $ord) { $b = Copia $Dic[$id]; $b['ord'] = $ord; $b['at'] = $ahora; $b['by'] = $uid; $valoresPut.Add(@{ id = $id; data = $b }) }
    }
    else {
        $baseId = "SISTEMA.$($nv.base)"
        $b = if ($Dic.ContainsKey($baseId) -and -not $nv.sinLimites) { Copia $Dic[$baseId] } else { @{ field = 'SISTEMA' } }
        $b['code'] = $nv.code; $b['desc'] = $nv.desc; $b['field'] = 'SISTEMA'; $b['ord'] = $ord; $b['at'] = $ahora; $b['by'] = $uid
        $valoresPut.Add(@{ id = $id; data = $b })
    }
    $ord++
}
$quedanCoj = $sinCodigo -gt 0
foreach ($v in $viejos) { if ($Dic.ContainsKey("SISTEMA.$v") -and -not ($v -eq 'COJ' -and $quedanCoj)) { $valoresDel.Add("SISTEMA.$v") } }
$refs = @()
foreach ($id in @($Dic.Keys)) {
    if ($id -like 'SISTEMA.*') { continue }
    $x = $Dic[$id]; $lim = $x['lim']; $tocado = $false
    if ($lim -is [System.Collections.IDictionary] -and $lim.Contains('SISTEMA')) {
        $l = @(); foreach ($c in (Lista $lim['SISTEMA'])) { if ($equivale.ContainsKey([string]$c)) { $l += $equivale[[string]$c] } else { $l += [string]$c } }
        $x = Copia $x; $x['lim']['SISTEMA'] = [object[]]($l | Select-Object -Unique); $tocado = $true
    }
    foreach ($k in @('inc', 'exc')) { foreach ($pk in (Lista $x[$k])) { if (([string]$pk -split '/') | Where-Object { $viejos -contains $_ }) { $refs += "$id.$k = $pk" } } }
    if ($tocado) { $valoresPut.Add(@{ id = $id; data = $x }) }
}

# ---- Informe ----
$csv = Join-Path $Salida "sistemas_${sello}_$($modo.Substring(0,3).ToLower()).csv"
$filas | Select-Object central, tag, antes, nuevo, carpeta_antes, carpeta_nueva, descripcion, dudoso | Export-Csv -Path $csv -NoTypeInformation -Encoding UTF8
Write-Host ''
Write-Host 'Tags clasificados que cambian de sistema, por sistema nuevo:'
$filas | Where-Object { $_.antes -ne $_.nuevo } | Group-Object nuevo | Sort-Object Name | ForEach-Object {
    $de = ($_.Group | Group-Object antes | Sort-Object Name | ForEach-Object { "$($_.Name) $($_.Count)" }) -join ', '
    Write-Host ('  {0,-6} {1,5}   (desde {2})' -f $_.Name, $_.Count, $de)
}
Write-Host ("  Total: {0} de {1} tags clasificados." -f $cambiosTags.Count, $filas.Count)
Write-Host ("Diccionario: {0} códigos por escribir, {1} por borrar ({2})." -f $valoresPut.Count, $valoresDel.Count, ($valoresDel -join ', '))
Write-Host ("Solicitudes de cambio con carpeta vieja: {0}." -f $cambiosCr.Count)
if ($refs.Count) { Write-Host "OJO: rutas inc/exc con códigos viejos (revisar a mano): $($refs -join '; ')" }
$dud = $filas | Where-Object { $_.dudoso }
Write-Host ("Casos dudosos: {0} (columna «dudoso» del informe)." -f @($dud).Count)
Write-Host "Informe: $csv"
if (-not $Aplicar) { Write-Host 'Simulación: no se escribió nada.'; return }

# ---- Escritura ----
$resp = Join-Path $Salida "respaldo_sistemas_${sello}.json"
$partes = foreach ($k in $crudo.Keys) { '"' + $k + '":' + $crudo[$k] }
[IO.File]::WriteAllText($resp, '{"url":"' + $Url + '","generado":"' + $ahora + '","colecciones":{' + ($partes -join ',') + '}}', (New-Object Text.UTF8Encoding $false))
Write-Host "Respaldo previo: $resp"
$i = 0
foreach ($v in $valoresPut) { Guardar 'p3_valores' $v.id $v.data; $i++ }
Write-Host "Diccionario: $i códigos escritos."
$i = 0
foreach ($t in $cambiosTags) {
    Guardar $t.col $t.id $t.data; $i++
    if ($i % 200 -eq 0) { Write-Host "  $i de $($cambiosTags.Count) tags movidos…" }
}
Write-Host "Tags movidos: $i."
foreach ($cr in $cambiosCr) { Guardar 'p3_cr' $cr.id $cr.data }
foreach ($id in $valoresDel) { Borrar 'p3_valores' $id }
Write-Host "Códigos viejos borrados: $($valoresDel -join ', ')."

# catalogo.clasificacion (derivada): las filas de ficha toman la carpeta nueva; las automáticas, las mismas reglas por nombre.
$sql = @"
SET NOCOUNT ON; SET XACT_ABORT ON; BEGIN TRAN;
UPDATE cl SET sistema = JSON_VALUE(d.data, '`$.path[2]')
FROM catalogo.clasificacion cl JOIN catalogo.tag g ON g.num = cl.num JOIN gestion.docs d ON d.col = g.col AND d.id = g.doc
WHERE cl.origen = 'ficha' AND cl.sistema IN ('COJ','OHR','OHL','PRO','SUB','MED','SAX','OPE') AND JSON_VALUE(d.data, '`$.path[2]') IS NOT NULL;
SELECT cl.num, ISNULL(h.nombre, g.doc) nombre, cl.sistema FROM catalogo.clasificacion cl JOIN catalogo.tag g ON g.num = cl.num
LEFT JOIN catalogo.tag_historian h ON h.num = cl.num WHERE cl.sistema IN ('COJ','OHR','OHL','PRO','SUB','MED','SAX','OPE');
COMMIT;
"@
$out = & sqlcmd -S localhost -d $Base -E -b -W -h -1 -s '|' -Q $sql
if ($LASTEXITCODE -ne 0) { throw "sqlcmd falló: $out" }
$auto = @($out | Where-Object { $_ -match '^\d+\|' })
if ($auto.Count) {
    $vals = foreach ($l in $auto) { $p = $l -split '\|'; $n = NuevoSistema $p[2] $p[1]; if ($n -and $n -ne $p[2]) { "($($p[0]),'$n')" } }
    for ($k = 0; $k -lt $vals.Count; $k += 500) {
        $lote = $vals[$k..([Math]::Min($k + 499, $vals.Count - 1))] -join ','
        $o2 = & sqlcmd -S localhost -d $Base -E -b -Q "SET NOCOUNT ON; UPDATE cl SET sistema = v.s FROM catalogo.clasificacion cl JOIN (VALUES $lote) v(num, s) ON v.num = cl.num;"
        if ($LASTEXITCODE -ne 0) { throw "sqlcmd falló: $o2" }
    }
}
Write-Host "catalogo.clasificacion al día ($($auto.Count) filas automáticas revisadas)."

# Tags con CCG en el nombre: CGG, como corrección manual del catálogo (la API la registra con su autor).
$ccg = & sqlcmd -S localhost -d $Base -E -b -W -h -1 -s '|' -Q "SET NOCOUNT ON; SELECT g.tid, cl.central, cl.unidad, h.nombre FROM catalogo.tag g JOIN catalogo.tag_historian h ON h.num = g.num JOIN catalogo.clasificacion cl ON cl.num = g.num WHERE h.estado <> 'fusionado' AND h.nombre LIKE '%CCG%' AND NOT (cl.origen = 'manual' AND cl.sistema = 'CGG');"
if ($LASTEXITCODE -ne 0) { throw "sqlcmd falló: $ccg" }
foreach ($l in @($ccg | Where-Object { $_ -match '^TG-' })) {
    $p = $l -split '\|'
    if (-not [regex]::IsMatch($p[3].ToUpperInvariant(), '(?:^|[^A-Z])CCG(?![A-Z])')) { continue }
    if ($p[1] -eq 'NULL' -or $p[2] -eq 'NULL') { Write-Host "  $($p[0]) $($p[3]): sin central o unidad, se deja para revisar a mano."; continue }
    [void](Llamar 'PUT' "/api/catalogo/tags/$($p[0])/clasificacion" ($js.Serialize(@{ central = $p[1]; unidad = $p[2]; sistema = 'CGG' })))
    Write-Host "  $($p[0]) $($p[3]) -> CGG (manual)"
}
Write-Host 'Listo.'
