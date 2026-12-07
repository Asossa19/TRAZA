# TRAZA · Taller de nombres · corrección de la parte libre después de la reorganización de sistemas (07-12-2026).
#
# Por qué: 2026-12-07_sistemas_taller.ps1 cambió la carpeta (path) de 2972 tags, pero dejó la parte libre (suf) que se
# había sugerido con la carpeta vieja. Con COJ, la sugerencia conservaba el código del cojinete (CEG, CGG…) porque no era
# código de la carpeta; ahora que CEG ES la carpeta, el nombre lo repite: CHDJ_U1_CEG_CEG_AX1_TEMP_METAL_LL.
# Lo mismo con PLG, TRAFO, HPU, etc. cuando el nombre viejo ya traía el código nuevo.
#
# Qué hace (lo mismo que hace la página al mover un tag, p3Assign):
#   - Si la parte libre es la que se sugirió con la carpeta vieja (no se escribió a mano), se recalcula con la carpeta nueva.
#   - La parte libre escrita a mano se respeta; si repite un código de la carpeta nueva, sale en el informe como dudosa.
#   - El nombre guardado se recalcula (prefijo de la carpeta nueva + parte libre).
#   - Un tag APROBADO cuyo nombre cambia pasa a «rev» (por revisar), igual que en la página.
#   - Cada tag tocado recibe una línea en su bitácora (hist) con el nombre anterior y el nuevo.
#
# Uso (igual que el script de la reorganización):
#   powershell -File migraciones\2026-12-07_parte_libre_sistemas.ps1                    -> simulación contra http://localhost:5071
#   powershell -File migraciones\2026-12-07_parte_libre_sistemas.ps1 -Aplicar           -> aplica en desarrollo
#   powershell -File migraciones\2026-12-07_parte_libre_sistemas.ps1 -Url http://localhost:5080 -Produccion [-Aplicar]
param(
    [string]$Url = 'http://localhost:5071',
    [switch]$Aplicar,
    [switch]$Produccion,
    [string]$Salida = ''
)
$ErrorActionPreference = 'Stop'
$Url = $Url.TrimEnd('/')
$esProd = $Url -match ':5080(/|$)'
if ($esProd -and -not $Produccion) { throw 'La URL es la de producción (5080): agregue -Produccion para confirmarlo.' }
if (-not $Salida) { $Salida = Join-Path $PSScriptRoot '..\datos\migraciones' }
New-Item -ItemType Directory -Force $Salida | Out-Null
$sello = Get-Date -Format 'yyyyMMdd_HHmmss'
$modo = if ($Aplicar) { 'APLICAR' } else { 'SIMULACIÓN' }
Write-Host "Parte libre tras la reorganización de sistemas · $modo · $Url"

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
function Copia($o) { $js.DeserializeObject($js.Serialize($o)) }
function Lista($a) { if ($null -eq $a) { return @() }; return @($a) }

# ---- Lectura ----
$yo = $js.DeserializeObject((Llamar 'GET' '/api/yo'))
$uid = [string]$yo['id']; if (-not $uid) { throw 'No se pudo leer el usuario (/api/yo).' }
Write-Host "Usuario: $($yo['name']) ($uid)"
$centrales = @('p3_CHAZ', 'p3_CHDJ', 'p3_CHLE', 'p3_CHOCO1', 'p3_CHOCO2', 'p3_CHOCO3', 'p3_CHPL', 'p3_CUBU', 'p3_SOLAR', 'p3_TEST')
$crudo = [ordered]@{}; $docs = @{}
foreach ($c in @('p3_valores', 'p3_estructuras') + $centrales) {
    $t = Llamar 'GET' "/api/col?path=$c"; $crudo[$c] = $t
    $docs[$c] = (Lista ($js.DeserializeObject($t))['docs'])
}
$NN = @{}   # 'SISTEMA.TUR' -> $true: códigos que no se escriben en el nombre (dzNN, solo UNIDAD y SISTEMA)
foreach ($d in $docs['p3_valores']) { $x = $d['data']; if ($x['nn'] -and @('UNIDAD', 'SISTEMA') -contains [string]$x['field']) { $NN[[string]$d['id']] = $true } }
$campos = @{}; foreach ($d in $docs['p3_estructuras']) { $campos[[string]$d['id']] = @(Lista $d['data']['fields']) }

# ---- Port de p3Suggest / p3Pre / p3Name del Taller ----
$fdNFD = [Text.NormalizationForm]::FormD
function Sugerir([string]$old, [string]$cen, $path) {
    $drop = @{}; foreach ($x in $path) { $drop[[string]$x] = $true }
    $s = $old.ToUpperInvariant().Replace("I$([char]0xFFFD)N", 'ION').Replace([string][char]0xFFFD, 'N').Normalize($fdNFD)
    $s = [regex]::Replace($s, '[̀-ͯ]', '')
    $s = [regex]::Replace($s, '<=?', '_MENOR_'); $s = [regex]::Replace($s, '>=?', '_MAYOR_'); $s = $s.Replace('%', '_PCT_').Replace('&', '_Y_')
    $s = [regex]::Replace($s, '\+(?=[^A-Z0-9]|$)', '_MAS_'); $s = [regex]::Replace($s, '-$', '_MENOS_')
    $toks = @([regex]::Replace($s, '[^A-Z0-9]+', '_').Split('_') | Where-Object { $_ })
    $p0 = if ($path.Count) { [string]$path[0] } else { '' }
    $r = for ($i = 0; $i -lt $toks.Count; $i++) {
        $x = $toks[$i]
        if ($drop.ContainsKey($x)) { continue }
        if ($i -eq 0 -and ($x.StartsWith($cen) -or ($p0 -and $x.StartsWith($p0)))) { continue }
        $x
    }
    return (@($r) -join '_')
}
function Nombre($tpl, $path, [string]$suf) {
    $F = $campos[$tpl]
    $c = for ($i = 0; $i -lt $path.Count; $i++) { $fid = if ($i -lt $F.Count) { [string]$F[$i] } else { '' }; if (-not $NN.ContainsKey("$fid.$($path[$i])")) { [string]$path[$i] } }
    $pre = if (@($c).Count) { (@($c) -join '_') + '_' } else { '' }
    if ($suf) { return $pre + $suf } else { return $pre.TrimEnd('_') }
}

# ---- Cálculo ----
$nota = 'Reorganización de sistemas (reunión 07-12-2026)'
$notaNueva = 'Parte libre recalculada con la carpeta nueva (reorganización de sistemas 07-12-2026)'
$ahora = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
$filas = New-Object System.Collections.Generic.List[object]
$cambios = New-Object System.Collections.Generic.List[object]
$val = @{ igual = 0; distinta = 0 }   # control del port: en los tags no movidos, ¿la parte libre coincide con la sugerencia?
foreach ($c in $centrales) {
    foreach ($d in $docs[$c]) {
        $x = $d['data']; $tpl = [string]$x['tpl']
        if (-not $tpl -or $tpl -eq '__del' -or -not $campos.ContainsKey($tpl) -or $null -eq $x['suf']) { continue }
        $tag = [string]$x['tag']; if (-not $tag) { continue }
        $cen = [string]$x['central']; $path = @(Lista $x['path']); $suf = [string]$x['suf']
        $h = @(Lista $x['hist'])
        if ($h | Where-Object { $_['note'] -eq $notaNueva }) { continue }   # ya corregido
        $mov = @($h | Where-Object { ([string]$_['note']).StartsWith($nota) -and $_['ch'] -and $_['ch']['carpeta'] })
        if (-not $mov.Count) {
            if ($suf -eq (Sugerir $tag $cen $path)) { $val.igual++ } else { $val.distinta++ }
            continue
        }
        $oldPath = @(([string](Lista $mov[0]['ch']['carpeta'])[0]).Split('/'))
        $sugVieja = Sugerir $tag $cen $oldPath
        $auto = $suf -eq $sugVieja
        $nsuf = if ($auto) { Sugerir $tag $cen $path } else { $suf }
        $nombre = Nombre $tpl $path $nsuf
        $st = if ($x['state']) { [string]$x['state'] } else { 'pend' }
        $nst = if ($st -eq 'apr' -and [string]$x['name'] -ne $nombre) { 'rev' } else { $st }
        $dudoso = ''
        if (-not $auto) {
            $rep = @($nsuf.Split('_') | Where-Object { $path -contains $_ })
            if ($rep.Count) { $dudoso = "parte libre escrita a mano que repite $($rep -join ', ') de la carpeta: se deja como está" }
        }
        $cambia = ($nsuf -ne $suf) -or ([string]$x['name'] -ne $nombre) -or ($nst -ne $st)
        $filas.Add([pscustomobject]@{ central = $cen; tag = $tag; carpeta_antes = ($oldPath -join '/'); carpeta = ($path -join '/'); parte_libre = $suf; parte_libre_nueva = $nsuf; nombre_guardado = [string]$x['name']; nombre_nuevo = $nombre; sugerida = $(if ($auto) { 'sí' } else { 'no (a mano)' }); estado = $st; estado_nuevo = $nst; cambia = $(if ($cambia) { 'sí' } else { 'no' }); dudoso = $dudoso })
        if ($cambia) {
            $nb = Copia $x; $nb['suf'] = $nsuf; $nb['name'] = $nombre; $nb['state'] = $nst
            $ch = @{}
            if ([string]$x['name'] -ne $nombre) { $ch['name'] = @([string]$x['name'], $nombre) }
            if ($nst -ne $st) { $ch['state'] = @($st, $nst) }
            if ($nsuf -ne $suf) { $ch['suf'] = @($suf, $nsuf) }
            $hh = $h; if ($hh.Count -gt 79) { $hh = $hh[($hh.Count - 79)..($hh.Count - 1)] }
            $hh += , @{ at = $ahora; by = $uid; dept = [string]$x['dept']; st = $nst; ch = $ch; note = $notaNueva }
            $nb['hist'] = [object[]]$hh
            $cambios.Add(@{ col = $c; id = [string]$d['id']; data = $nb })
        }
    }
}

# ---- Informe ----
$csv = Join-Path $Salida "parte_libre_${sello}_$($modo.Substring(0,3).ToLower()).csv"
$filas | Select-Object central, tag, carpeta_antes, carpeta, parte_libre, parte_libre_nueva, nombre_guardado, nombre_nuevo, sugerida, estado, estado_nuevo, cambia, dudoso | Export-Csv -Path $csv -NoTypeInformation -Encoding UTF8
$tot = $val.igual + $val.distinta
Write-Host ("Control del cálculo (tags no movidos): {0} de {1} tienen la parte libre sugerida ({2:P1}); el resto la escribió alguien a mano." -f $val.igual, $tot, $(if ($tot) { $val.igual / $tot } else { 0 }))
Write-Host ("Tags movidos en la reorganización: {0}." -f $filas.Count)
Write-Host ("  Parte libre sugerida (se recalcula): {0}; de esos, cambia la parte libre: {1}." -f @($filas | Where-Object { $_.sugerida -eq 'sí' }).Count, @($filas | Where-Object { $_.parte_libre -ne $_.parte_libre_nueva }).Count)
Write-Host ("  Parte libre escrita a mano (se respeta): {0}." -f @($filas | Where-Object { $_.sugerida -ne 'sí' }).Count)
Write-Host ("  Docs por escribir (parte libre, nombre guardado o estado): {0}." -f $cambios.Count)
Write-Host ("  Aprobados que pasan a «rev» porque cambia el nombre: {0}." -f @($filas | Where-Object { $_.estado -eq 'apr' -and $_.estado_nuevo -eq 'rev' }).Count)
Write-Host ("  Dudosos: {0}." -f @($filas | Where-Object { $_.dudoso }).Count)
Write-Host 'Parte libre que cambia, por sistema:'
$filas | Where-Object { $_.parte_libre -ne $_.parte_libre_nueva } | Group-Object { ($_.carpeta -split '/')[2] } | Sort-Object Name | ForEach-Object { Write-Host ('  {0,-6} {1,5}' -f $_.Name, $_.Count) }
Write-Host "Informe: $csv"
if (-not $Aplicar) { Write-Host 'Simulación: no se escribió nada.'; return }

# ---- Escritura ----
$resp = Join-Path $Salida "respaldo_parte_libre_${sello}.json"
$partes = foreach ($k in $crudo.Keys) { '"' + $k + '":' + $crudo[$k] }
[IO.File]::WriteAllText($resp, '{"url":"' + $Url + '","generado":"' + $ahora + '","colecciones":{' + ($partes -join ',') + '}}', (New-Object Text.UTF8Encoding $false))
Write-Host "Respaldo previo: $resp"
$i = 0
foreach ($t in $cambios) {
    Guardar $t.col $t.id $t.data; $i++
    if ($i % 200 -eq 0) { Write-Host "  $i de $($cambios.Count)…" }
}
Write-Host "Listo: $i tags corregidos."
