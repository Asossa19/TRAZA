# TRAZA · Taller de nombres · reglas acordadas en la revisión de CHDJ › U1 › CEG (07-12-2026), aplicadas a toda CHDJ.
#
# Reglas (decisiones del usuario, 07-12-2026; por ahora solo CHDJ):
#   Nombre (parte libre):
#     - Temperatura: los umbrales bajos _L y _LL se ELIMINAN (cualquier sistema). _H → _ALARM, _HH → _TRIP.
#     - Variables con alto y bajo (presión, caudal…): _H → _ALARM_H, _HH → _TRIP_H, _L → _ALARM_L, _LL → _TRIP_L.
#     - ALARMA/ALARMAS → ALARM; DISPARO/DISP → TRIP.
#     - FALLA_SENAL o FALLA al final → FAIL. En cojinetes, FILTRO_OBSTRUIDO → FILTRO_FAIL.
#     - Cojinetes: AX1 → AXT (axial lado turbina), AX2 → AXG (axial lado generador);
#       eje de la vibración pegado: VIB_AX → VIB_AXX, RAD_X → RADX, RAD_Y → RADY.
#   Carpeta (cojinetes, igual que en U1 CEG): CAUDAL_…_OK → LPU; JACKING_OIL_BOMBA_… → PLG; JACKING_OIL_PRUEBA → eliminar.
#   Topic CHDJ_U1_old / CHDJ_U2_old → eliminar todos (cualquier sistema).
#     La parte libre de los movidos conserva el código del cojinete (CHDJ_U2_LPU_CEG_CAUDAL_AX_GEN_OK).
#   Mensajes (discretas): ALARM y TRIP → NORMAL/ACTIVADO; FAIL → NORMAL/FALLA; todo _OK → FALLA/NORMAL (0 falla, 1 correcto).
#     NORMAL/ACTIVADA es lo mismo que NORMAL/ACTIVADO: se escribe NORMAL/ACTIVADO (y ACTIVADA/NORMAL → ACTIVADO/NORMAL).
#     Si hoy el 0 es el estado activo (p. ej. FALLA/NORMAL) se respeta la polaridad (ACTIVADO/NORMAL) y sale como dudoso;
#     si son estados de otro tipo (ABIERTA/CERRADA…) no se tocan y salen como dudosos.
#   Vibración (analógicas de cojinetes): VRMS (velocidad) mm/s 0–5; ARMS (aceleración) mm/s2 0–3; PEAK (aceleración) mm/s2 0–10;
#     banda muerta de tiempo 0.1 ms (quita el aviso «almacenamiento delta sin banda muerta»).
#   Marca de tiempo del servidor (cfg.sts) = Yes en todos los tags.
#   Descripción (cojinetes): en mayúsculas y sin abreviar (AX1, AX2, RH, TEMP, RAD); el código del cojinete al inicio
#     es el de la carpeta y va completo (CGG → COJINETE GUIA GENERADOR, CEG → COJINETE EMPUJE GENERADOR);
#     en las vibraciones radiales, AXIAL → RADIAL; FILTRO OBSTRUIDO → FILTRO OBSTRUIDO/COLMATADO.
#   Descripción (temperaturas, todo sistema): ALARMA ALTA → ALARMA, DISPARO ALTO → DISPARO (ya no hay bajos).
#   Revisión de U1 HPU (07-12-2026 tarde):
#     - HPU y LPU: fuera del nombre SOHR / SOHL y TANQUE; FALLA en medio → FAIL al final (BOMBA1_FALLA_PRESION → BOMBA1_PRESION_FAIL);
#       FALLA_GENERAL → FAIL. Descripción: sin SOHR/SOHL, empieza con HPU/LPU, TEMP → TEMPERATURA.
#       Bombas de HPU: «HPU BOMBA HIDRAULICA n ON» y «HPU BOMBA HIDRAULICA n FALLA PRESION».
#       Falla de presión de bomba: NORMAL/FALLA (Live 07-12: en 0 con presión normal).
#     - U2 HPU copia lo revisado en U1 HPU (mismo item): parte libre, descripción, mensajes, rango y bandas muertas.
#     - Todo CHDJ: _ON con OFF/ON → DESACTIVADO/ACTIVADO; descripciones sin tildes ni Ñ; unidad «�C» → «°C»;
#       analógicas delta sin banda muerta: presión (bar) tiempo 1000 ms y valor 0.5; temperatura (°C) tiempo 1000 ms y valor 0.1.
#     - Los tags que cambia el script conservan su estado (los pendientes quedan en «pend»).
# El estado no cambia (salvo un aprobado cuyo nombre cambie, que pasa a «rev», como en la página). Cada tag tocado recibe
# una línea en su bitácora con el antes y el después de cada campo.
#
# Uso:
#   powershell -File migraciones\2026-12-07_reglas_chdj.ps1                          -> simulación contra http://localhost:5071
#   powershell -File migraciones\2026-12-07_reglas_chdj.ps1 -Aplicar                 -> aplica en desarrollo
#   powershell -File migraciones\2026-12-07_reglas_chdj.ps1 -Url http://localhost:5080 -Produccion [-Aplicar]
param(
    [string]$Url = 'http://localhost:5071',
    [string]$Central = 'CHDJ',
    [switch]$Aplicar,
    [switch]$Produccion,
    [string]$Salida = ''
)
$ErrorActionPreference = 'Stop'
$Url = $Url.TrimEnd('/')
$esProd = $Url -match ':5080(/|$)'
if ($esProd -and -not $Produccion) { throw 'La URL es la de producción (5080): agregue -Produccion para confirmarlo.' }
if ($Central -ne 'CHDJ') { throw 'Por ahora las reglas solo se aplican a CHDJ (decisión del usuario 07-12-2026).' }
if (-not $Salida) { $Salida = Join-Path $PSScriptRoot '..\datos\migraciones' }
New-Item -ItemType Directory -Force $Salida | Out-Null
$sello = Get-Date -Format 'yyyyMMdd_HHmmss'
$modo = if ($Aplicar) { 'APLICAR' } else { 'SIMULACIÓN' }
Write-Host "Reglas de nombres · $Central · $modo · $Url"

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
$col = "p3_$Central"
$crudo = [ordered]@{}; $docs = @{}
foreach ($c in @('p3_valores', 'p3_estructuras', 'p3_estados', $col)) {
    $t = Llamar 'GET' "/api/col?path=$c"; $crudo[$c] = $t
    $docs[$c] = (Lista ($js.DeserializeObject($t))['docs'])
}
$NN = @{}
foreach ($d in $docs['p3_valores']) { $x = $d['data']; if ($x['nn'] -and @('UNIDAD', 'SISTEMA') -contains [string]$x['field']) { $NN[[string]$d['id']] = $true } }
$campos = @{}; foreach ($d in $docs['p3_estructuras']) { $campos[[string]$d['id']] = @(Lista $d['data']['fields']) }

# ---- Port de p3Suggest / p3Name del Taller ----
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
function Donde($tpl, $path) { if ($tpl -eq '__del') { 'Eliminar' } else { ($path -join ' / ') } }

# ---- Reglas ----
$cojinetes = @('CEG', 'CGG', 'CET', 'CGT')
$cojNombre = @{ CEG = 'COJINETE EMPUJE GENERADOR'; CGG = 'COJINETE GUIA GENERADOR'; CET = 'COJINETE EMPUJE TURBINA'; CGT = 'COJINETE GUIA TURBINA' }
$umbral = @('H', 'HH', 'L', 'LL')
function Tokens([string]$s) { return , @($s.Split('_') | Where-Object { $_ }) }   # la coma evita que un solo token se vuelva texto
function EsTemp($toks) { $toks -contains 'TEMP' -or $toks -contains 'TEMPERATURA' }
function ReglasNombre($toks, [bool]$coj) {
    $o = New-Object System.Collections.Generic.List[string]
    for ($i = 0; $i -lt $toks.Count; $i++) {
        $t = $toks[$i]; $sig = if ($i + 1 -lt $toks.Count) { $toks[$i + 1] } else { '' }; $ant = if ($i -gt 0) { $toks[$i - 1] } else { '' }
        if ($coj -and $t -eq 'AX1') { $o.Add('AXT'); continue }
        if ($coj -and $t -eq 'AX2') { $o.Add('AXG'); continue }
        if ($coj -and $ant -eq 'VIB' -and $t -eq 'AX') { if ($sig -in 'X', 'Y') { $o.Add("AX$sig"); $i++ } else { $o.Add('AXX') }; continue }
        if ($coj -and $ant -eq 'VIB' -and $t -eq 'RAD' -and $sig -in 'X', 'Y') { $o.Add("RAD$sig"); $i++; continue }
        if ($t -in 'ALARMA', 'ALARMAS') { $o.Add('ALARM'); continue }
        if ($t -in 'DISPARO', 'DISP') { $o.Add('TRIP'); continue }
        $o.Add($t)
    }
    $n = $o.Count
    if ($n -ge 2 -and $o[$n - 2] -eq 'FALLA' -and $o[$n - 1] -eq 'SENAL') { $o.RemoveAt($n - 1); $o[$n - 2] = 'FAIL' }
    elseif ($n -ge 1 -and $o[$n - 1] -eq 'FALLA') { $o[$n - 1] = 'FAIL' }
    elseif ($coj -and $n -ge 2 -and $o[$n - 2] -eq 'FILTRO' -and $o[$n - 1] -eq 'OBSTRUIDO') { $o[$n - 1] = 'FAIL' }
    return , $o.ToArray()
}
# HPU / LPU (revisión de U1 HPU): fuera SOHR, SOHL y TANQUE; FALLA en medio → FAIL al final; FALLA_GENERAL → FAIL
function ReglasUnidadAceite($toks) {
    $o = New-Object System.Collections.Generic.List[string]
    foreach ($t in $toks) { if ($t -notin 'SOHR', 'SOHL', 'TANQUE') { $o.Add($t) } }
    $i = $o.IndexOf('FALLA')
    if ($i -ge 0 -and $i -lt $o.Count - 1) {
        $o.RemoveAt($i); if ($i -lt $o.Count -and $o[$i] -eq 'GENERAL') { $o.RemoveAt($i) }
        if ($o.Count -eq 0 -or $o[$o.Count - 1] -ne 'FAIL') { $o.Add('FAIL') }
    }
    return , $o.ToArray()
}
function SinTildes([string]$s) { return [regex]::Replace($s.Normalize($fdNFD), '[̀-ͯ]', '').Normalize([Text.NormalizationForm]::FormC) }
function Cero($v) { $s = [string]$v; return (-not $s) -or ($s -match '^0+(\.0*)?$') }
$normal0 = @('OFF/ON', 'DESACTIVADO/ACTIVADO', 'DESACTIVADA/ACTIVADA', 'NORMAL/ACTIVADA', 'NORMAL/ACTIVADO', 'NORMAL/ALARMA', 'NORMAL/FALLA', '/')
$activo0 = @('ON/OFF', 'ACTIVADO/DESACTIVADO', 'ACTIVADA/DESACTIVADA', 'ACTIVADA/NORMAL', 'ACTIVADO/NORMAL', 'FALLA/NORMAL', 'ALARMA/NORMAL')

# ---- Cálculo ----
$nota = 'Reglas de nombres de CHDJ del 07-12-2026 (revisiones de U1 CEG, CGG y HPU)'
$ahora = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
$plan = @{}   # id -> objeto con la propuesta
# 0) U1 HPU revisado a mano (rev/apr), por item: U2 HPU copia lo mismo
$gemelo = @{}
foreach ($d in $docs[$col]) {
    $x = $d['data']; if ((@(Lista $x['path']) -join '/') -ne "$Central/U1/HPU" -or [string]$x['state'] -notin 'rev', 'apr' -or -not $x['cfg']) { continue }
    $it = [string]$x['cfg']['item']; if ($it) { $gemelo[$it] = $x }
}
# 1) carpeta (movidos y eliminados) y parte libre base
foreach ($d in $docs[$col]) {
    $x = $d['data']; $tpl = [string]$x['tpl']
    if (-not $tpl -or $tpl -eq '__del' -or -not $campos.ContainsKey($tpl)) { continue }
    $tag = [string]$x['tag']; $cen = [string]$x['central']; $path = @(Lista $x['path']); $suf = [string]$x['suf']
    $sis = if ($path.Count -ge 3) { [string]$path[2] } else { '' }
    $coj = $cojinetes -contains $sis
    $tk = Tokens $suf
    $nTpl = $tpl; $nPath = $path; $motivo = ''; $dud = @()
    if ($coj) {
        $j = $tk -join '_'
        if ($tk -contains 'CAUDAL' -and $tk[-1] -eq 'OK') { $nPath = @($path[0], $path[1], 'LPU') }
        elseif ($j -match '(^|_)JACKING_OIL_BOMBA_(BREAKER|ON|OK)$') { $nPath = @($path[0], $path[1], 'PLG'); if ($j -match '_OK$') { $dud += 'JACKING_OIL_BOMBA_OK no existe en U1: se manda a PLG como las otras bombas' } }
        elseif ($j -match '(^|_)JACKING_OIL_PRUEBA$') { $nTpl = '__del'; $nPath = @(); $motivo = 'NO APORTA (igual que en U1 CEG)' }
    }
    # Topic viejo de la unidad (CHDJ_U1_old / CHDJ_U2_old): se eliminan todos (pedido 07-12-2026)
    $topic = if ($x['cfg']) { [string]$x['cfg']['topic'] } else { '' }
    if ($nTpl -ne '__del' -and $topic -match '^CHDJ_U\d+_old$') { $nTpl = '__del'; $nPath = @(); $motivo = "topic viejo ($topic)" }
    if ($nTpl -ne '__del' -and $tk.Count -and $umbral -contains $tk[-1] -and (EsTemp $tk) -and $tk[-1] -in 'L', 'LL') {
        $nTpl = '__del'; $nPath = @(); $motivo = 'umbral bajo de temperatura (L/LL), no se usa'
    }
    $base = $suf
    if ($nTpl -ne '__del' -and ($nPath -join '/') -ne ($path -join '/') -and $suf -eq (Sugerir $tag $cen $path)) { $base = Sugerir $tag $cen $nPath }
    $gem = $null
    if ($nTpl -ne '__del' -and ($nPath -join '/') -eq "$Central/U2/HPU" -and $x['cfg']) {
        $gem = $gemelo[[string]$x['cfg']['item']]
        if ($gem) { $base = [string]$gem['suf'] } else { $dud += 'U2 HPU sin gemelo revisado en U1 (mismo item)' }
    }
    $plan[[string]$d['id']] = [pscustomobject]@{ d = $d; x = $x; tag = $tag; cen = $cen; tpl = $tpl; path = $path; suf = $suf; sis = $sis; coj = $coj; nTpl = $nTpl; nPath = $nPath; base = $base; motivo = $motivo; dud = $dud; nSuf = $base; gem = $gem }
}
# 2) grupos de umbrales que conservan bajos (para decidir ALARM vs ALARM_H)
$conBajo = @{}
foreach ($p in $plan.Values) {
    if ($p.nTpl -eq '__del') { continue }
    $tk = Tokens $p.base; if ($tk.Count -and $tk[-1] -in 'L', 'LL') { $conBajo["$($p.nPath -join '/')|$(($tk[0..($tk.Count - 2)]) -join '_')"] = $true }
}
# 3) nombre, mensajes, rango, sts, descripción
$filas = New-Object System.Collections.Generic.List[object]
$cambios = New-Object System.Collections.Generic.List[object]
foreach ($p in ($plan.Values | Sort-Object tag)) {
    $x = $p.x; $cfg = $x['cfg']; if ($null -eq $cfg) { $cfg = @{} }
    $reglas = @(); $dud = @($p.dud); $ch = [ordered]@{}
    $del = $p.nTpl -eq '__del'
    $tk = Tokens $p.base
    if (-not $del) {
        $nk = ReglasNombre $tk $p.coj
        $aceite = [string]$p.nPath[2] -in 'HPU', 'LPU'
        if ($aceite) { $nk = ReglasUnidadAceite $nk }
        $n = $nk.Count
        if ($n -ge 2 -and $umbral -contains $nk[-1] -and $nk[-2] -notin 'ALARM', 'TRIP') {   # ALARM_H/TRIP_L ya convertidos
            $key = "$($p.nPath -join '/')|$(($nk[0..($n - 2)]) -join '_')"
            $u = $nk[-1]; $bajo = $conBajo.ContainsKey("$($p.nPath -join '/')|$(($tk[0..($tk.Count - 2)]) -join '_')")
            $map = if ($bajo) { @{ H = @('ALARM', 'H'); HH = @('TRIP', 'H'); L = @('ALARM', 'L'); LL = @('TRIP', 'L') } } else { @{ H = @('ALARM'); HH = @('TRIP'); L = @('ALARM', 'L'); LL = @('TRIP', 'L') } }
            $nk = @($nk[0..($n - 2)]) + $map[$u]
            $reglas += "umbral $u → $($map[$u] -join '_')"
        }
        $nSuf = $nk -join '_'
    } else { $nSuf = $p.suf }
    $p.nSuf = $nSuf
    $nNombre = if ($del) { '' } else { Nombre $p.tpl $p.nPath $nSuf }
    $nombre = [string]$x['name']
    if ($del) { $reglas += "eliminar: $($p.motivo)" }
    if (-not $del -and ($p.nPath -join '/') -ne ($p.path -join '/')) { $reglas += "carpeta → $($p.nPath[2])" }
    if (-not $del -and $nSuf -ne $p.suf -and -not ($reglas | Where-Object { $_ -like 'umbral*' })) { $reglas += 'parte libre' }
    elseif (-not $del -and $nSuf -ne $p.suf) { $reglas += 'parte libre' }
    $nk2 = Tokens $nSuf
    # mensajes
    $nCfg = Copia $cfg
    $tipoD = $cfg.ContainsKey('msg0') -or $cfg.ContainsKey('msg1')
    if (-not $del -and $p.gem) {   # U2 HPU: lo mismo que el gemelo revisado en U1
        $gc = $p.gem['cfg']
        foreach ($k in @('msg0', 'msg1', 'unit', 'minEU', 'maxEU', 'minRaw', 'maxRaw', 'tdb', 'vdb')) { if ($gc.ContainsKey($k)) { $nCfg[$k] = $gc[$k] } }
        $reglas += 'copia de U1 HPU'
    }
    if (-not $del -and $tipoD) {
        $m = "$([string]$nCfg['msg0'])/$([string]$nCfg['msg1'])".ToUpperInvariant()
        $obj = $null; $inv = $null
        if ($nk2[-1] -eq 'OK') { $obj = @('FALLA', 'NORMAL'); $inv = $obj; if (@('OFF/ON', 'DESACTIVADO/ACTIVADO', 'DESACTIVADA/ACTIVADA', 'FALLA/NORMAL', 'NORMAL/FALLA', '/') -notcontains $m) { $dud += "_OK con mensajes ${m}: se ponen FALLA/NORMAL" } }
        elseif ($nk2 -contains 'FAIL') { $obj = @('NORMAL', 'FALLA'); $inv = @('FALLA', 'NORMAL') }
        elseif ($nk2 -contains 'ALARM' -or $nk2 -contains 'TRIP') { $obj = @('NORMAL', 'ACTIVADO'); $inv = @('ACTIVADO', 'NORMAL') }
        if ($obj) {
            $nuevo = $null
            if ($nk2[-1] -eq 'OK') { $nuevo = $obj }
            elseif ($normal0 -contains $m) { $nuevo = $obj }
            elseif ($activo0 -contains $m) { $nuevo = $inv; $dud += "mensajes ${m}: el 0 es el estado activo; se deja $($inv -join '/')" }
            else { $dud += "mensajes ${m} no son de alarma/falla: no se tocan" }
            if ($nuevo -and ("$($nuevo[0])/$($nuevo[1])" -ne "$([string]$cfg['msg0'])/$([string]$cfg['msg1'])")) {
                $nCfg['msg0'] = $nuevo[0]; $nCfg['msg1'] = $nuevo[1]; $reglas += "mensajes $($nuevo -join '/')"
            }
        }
        # NORMAL/ACTIVADA = NORMAL/ACTIVADO (decisión 07-12-2026): se escribe en masculino
        $m2 = "$([string]$nCfg['msg0'])/$([string]$nCfg['msg1'])".ToUpperInvariant()
        if ($m2 -eq 'NORMAL/ACTIVADA') { $nCfg['msg0'] = 'NORMAL'; $nCfg['msg1'] = 'ACTIVADO'; $reglas += 'mensajes NORMAL/ACTIVADO' }
        elseif ($m2 -eq 'ACTIVADA/NORMAL') { $nCfg['msg0'] = 'ACTIVADO'; $nCfg['msg1'] = 'NORMAL'; $reglas += 'mensajes ACTIVADO/NORMAL' }
        # _ON: OFF/ON → DESACTIVADO/ACTIVADO (revisión de U1 HPU)
        if ($nk2[-1] -eq 'ON') {
            if ($m2 -eq 'OFF/ON') { $nCfg['msg0'] = 'DESACTIVADO'; $nCfg['msg1'] = 'ACTIVADO'; $reglas += 'mensajes DESACTIVADO/ACTIVADO' }
            elseif ($m2 -eq 'ON/OFF') { $dud += '_ON con ON/OFF: no se toca' }
        }
        # falla de presión de bomba (HPU/LPU): NORMAL/FALLA aunque hoy esté invertido (Live 07-12: 0 con presión normal)
        if ($aceite -and ($nk2 -join '_') -match '(^|_)BOMBA\d+_PRESION_FAIL$' -and $m2 -ne 'NORMAL/FALLA' -and "$([string]$nCfg['msg0'])/$([string]$nCfg['msg1'])" -ne 'NORMAL/FALLA') {
            $nCfg['msg0'] = 'NORMAL'; $nCfg['msg1'] = 'FALLA'
            $reglas = @($reglas | Where-Object { $_ -notlike 'mensajes*' }) + 'mensajes NORMAL/FALLA'
            $dud = @($dud | Where-Object { $_ -notlike 'mensajes FALLA/NORMAL*' })
        }
    }
    if (-not $del -and $p.gem) {   # lo del gemelo ya trae mensajes corregidos: se respeta lo que se calculó arriba
        foreach ($k in @('msg0', 'msg1')) { if ([string]$nCfg[$k] -ne [string]$cfg[$k] -and -not ($reglas -like 'mensajes*')) { $reglas += 'mensajes (copia)'; break } }
    }
    # unidad dañada «�C» → «°C» (todo CHDJ)
    if (-not $del -and ([string]$nCfg['unit']).Contains([string][char]0xFFFD)) { $nCfg['unit'] = ([string]$nCfg['unit']).Replace([string][char]0xFFFD, [string][char]0xB0); $reglas += 'unidad °C' }
    # banda muerta (todo CHDJ): analógicas delta sin ninguna banda → presión 1000 ms / 0.5 bar; temperatura 1000 ms / 0.1 °C
    if (-not $del -and -not $tipoD -and [string]$nCfg['stype'] -eq 'Delta' -and (Cero $nCfg['tdb']) -and (Cero $nCfg['vdb']) -and (Cero $nCfg['rdb'])) {
        $vb = @{ 'bar' = '0.5'; "$([char]0xB0)C" = '0.1' }[[string]$nCfg['unit']]
        if ($vb) { $nCfg['tdb'] = '1000'; $nCfg['vdb'] = $vb; $reglas += "banda muerta 1000 ms / $vb $([string]$nCfg['unit'])" }
    }
    # rango de la temperatura de aceite del tanque de LPU, igual que en HPU (0–100 °C)
    if (-not $del -and -not $tipoD -and [string]$p.nPath[2] -eq 'LPU' -and ($nk2 -join '_') -eq 'TEMP_ACEITE' -and [string]$nCfg['maxEU'] -ne '100') {
        $nCfg['minEU'] = '0'; $nCfg['maxEU'] = '100'; $nCfg['minRaw'] = '0'; $nCfg['maxRaw'] = '100'; $reglas += 'rango °C 0–100'
    }
    # vibración
    if (-not $del -and $p.coj -and -not $tipoD -and $nk2 -contains 'VIB' -and $nk2[-1] -in 'VRMS', 'ARMS', 'PEAK') {
        $r = @{ VRMS = @('mm/s', '5'); ARMS = @('mm/s2', '3'); PEAK = @('mm/s2', '10') }[$nk2[-1]]
        $antes = "$([string]$cfg['unit']) $([string]$cfg['minEU'])–$([string]$cfg['maxEU'])"
        $nCfg['unit'] = $r[0]; $nCfg['minEU'] = '0'; $nCfg['maxEU'] = $r[1]; $nCfg['minRaw'] = '0'; $nCfg['maxRaw'] = $r[1]
        if ($antes -ne "$($r[0]) 0–$($r[1])") { $reglas += "rango $($r[0]) 0–$($r[1])" }
        if ([string]$cfg['tdb'] -ne '0.1') { $nCfg['tdb'] = '0.1'; $reglas += 'banda muerta de tiempo 0.1 ms' }
    }
    # marca de tiempo del servidor
    if (-not $del -and $cfg.Count -and [string]$cfg['sts'] -ne 'Yes') { $nCfg['sts'] = 'Yes' }
    foreach ($k in @('msg0', 'msg1', 'unit', 'minEU', 'maxEU', 'minRaw', 'maxRaw', 'tdb', 'vdb', 'sts')) {
        $a = [string]$cfg[$k]; $b = [string]$nCfg[$k]
        if ($a -ne $b -and -not ($null -eq $cfg[$k] -and $null -eq $nCfg[$k])) { $ch["cfg.$k"] = @($a, $b) }
    }
    # descripción (cojinetes que siguen en un cojinete)
    $desc = [string]$x['desc']; $nDesc = $desc
    if (-not $del -and $p.coj -and $cojinetes -contains [string]$p.nPath[2]) {
        $s = $desc.ToUpperInvariant()
        $s = [regex]::Replace($s, '^(CEG|CGG|CET|CGT)\b', [string]$p.nPath[2])
        $s = [regex]::Replace($s, '\bAX1\b', 'AXIAL LADO TURBINA'); $s = [regex]::Replace($s, '\bAX2\b', 'AXIAL LADO GENERADOR')
        $s = [regex]::Replace($s, '\bRH\b', 'RADIAL HORIZONTAL'); $s = [regex]::Replace($s, '\bTEMP\b', 'TEMPERATURA'); $s = [regex]::Replace($s, '\bTEMPERAURA\b', 'TEMPERATURA')
        $s = [regex]::Replace($s, '\bRAD\b', 'RADIAL')
        if ($nk2 -contains 'RADX' -or $nk2 -contains 'RADY') { $s = [regex]::Replace($s, '\bAXIAL\b', 'RADIAL') }
        $s = [regex]::Replace($s, 'FILTRO OBSTRUIDO(?!/)', 'FILTRO OBSTRUIDO/COLMATADO')
        $cod = [string]$p.nPath[2]; if ($s.StartsWith("$cod ")) { $s = $cojNombre[$cod] + $s.Substring($cod.Length) }
        $nDesc = $s
    }
    # descripción de temperaturas (todo sistema): ya no hay bajos, el umbral no lleva ALTA/ALTO
    if (-not $del -and (EsTemp $nk2) -and ($nk2 -contains 'ALARM' -or $nk2 -contains 'TRIP')) {
        $nDesc = [regex]::Replace([regex]::Replace($nDesc, '\bALARMA ALTA\b', 'ALARMA'), '\bDISPARO ALTO\b', 'DISPARO')
    }
    # HPU / LPU (revisión de U1 HPU)
    if (-not $del -and $p.gem) { $nDesc = [string]$p.gem['desc'] }
    if (-not $del -and $aceite) {
        $cod = [string]$p.nPath[2]
        if ($nDesc -match '\bSOH[RL]\b') {
            $s = ([regex]::Replace($nDesc, '\s*\bSOH[RL]\b\s*', ' ')).Trim()
            if (-not $s.StartsWith("$cod ")) { $s = "$cod $s" }
            $nDesc = $s
        }
        $nDesc = [regex]::Replace($nDesc, '\bTEMP\b', 'TEMPERATURA')
        $j = $nk2 -join '_'
        if ($cod -eq 'HPU' -and $j -match '^BOMBA(\d+)_ON$') { $nDesc = "HPU BOMBA HIDRAULICA $($Matches[1]) ON" }
        elseif ($cod -eq 'HPU' -and $j -match '^BOMBA(\d+)_PRESION_FAIL$') { $nDesc = "HPU BOMBA HIDRAULICA $($Matches[1]) FALLA PRESION" }
    }
    # sin tildes ni Ñ (todo CHDJ)
    if (-not $del -and $nDesc) { $nDesc = SinTildes $nDesc }
    if ($nDesc -ne $desc) { $reglas += 'descripción' }
    # bitácora y documento
    $st = if ($x['state']) { [string]$x['state'] } else { 'pend' }
    $nst = if ($del) { 'del' } elseif ($st -eq 'apr' -and $nNombre -ne $nombre) { 'rev' } else { $st }
    $ch2 = [ordered]@{}
    if ($p.nTpl -ne $p.tpl -or ($p.nPath -join '/') -ne ($p.path -join '/')) { $ch2['carpeta'] = @((Donde $p.tpl $p.path), (Donde $p.nTpl $p.nPath)) }
    if ($nNombre -ne $nombre) { $ch2['name'] = @($nombre, $nNombre) }
    if ($nst -ne $st) { $ch2['state'] = @($st, $nst) }
    if ($nDesc -ne $desc) { $ch2['desc'] = @($desc, $nDesc) }
    foreach ($k in $ch.Keys) { $ch2[$k] = $ch[$k] }
    $soloSts = ($ch2.Count -eq 1 -and $ch2.Contains('cfg.sts'))
    $filas.Add([pscustomobject]@{ sistema = $p.sis; tag = $p.tag; reglas = ($reglas -join ' · '); nombre_antes = $nombre; nombre_nuevo = $nNombre
        carpeta = $(if ($ch2.Contains('carpeta')) { $ch2['carpeta'] -join ' → ' } else { '' })
        desc_antes = $desc; desc_nueva = $(if ($nDesc -ne $desc) { $nDesc } else { '' })
        mensajes = $(if ($ch.Contains('cfg.msg0') -or $ch.Contains('cfg.msg1')) { "$([string]$cfg['msg0'])/$([string]$cfg['msg1']) → $([string]$nCfg['msg0'])/$([string]$nCfg['msg1'])" } else { '' })
        rango = $(if ($ch.Contains('cfg.maxEU') -or $ch.Contains('cfg.unit')) { "$([string]$cfg['unit']) $([string]$cfg['minEU'])–$([string]$cfg['maxEU']) → $([string]$nCfg['unit']) 0–$([string]$nCfg['maxEU'])" } else { '' })
        sts = $(if ($ch.Contains('cfg.sts')) { 'No → Yes' } else { '' }); estado = $(if ($nst -ne $st) { "$st → $nst" } else { $st }); solo_sts = $(if ($soloSts) { 'sí' } else { '' }); dudoso = ($dud -join ' · ') })
    if ($ch2.Count) {
        $nb = Copia $x
        $nb['tpl'] = $p.nTpl; $nb['path'] = [object[]]$p.nPath; $nb['suf'] = $p.nSuf; $nb['name'] = $nNombre; $nb['state'] = $nst; $nb['desc'] = $nDesc; if ($null -ne $x['cfg'] -or $nCfg.Count) { $nb['cfg'] = $nCfg }
        $nb['at'] = $ahora; $nb['by'] = $uid
        $h = @(Lista $x['hist']); if ($h.Count -gt 79) { $h = $h[($h.Count - 79)..($h.Count - 1)] }
        $nt = if ($del) { "${nota}. Motivo: $($p.motivo)" } else { $nota }
        $h += , @{ at = $ahora; by = $uid; dept = [string]$x['dept']; st = $nst; ch = $ch2; note = $nt }
        $nb['hist'] = [object[]]$h
        $cambios.Add(@{ id = [string]$p.d['id']; data = $nb })
    }
}

# ---- Controles ----
$vivos = @($plan.Values | Where-Object { $_.nTpl -ne '__del' })
$dup = @($vivos | Group-Object { Nombre $_.tpl $_.nPath $_.nSuf } | Where-Object { $_.Count -gt 1 })
foreach ($g in $dup) { foreach ($p in $g.Group) { ($filas | Where-Object { $_.tag -eq $p.tag }).dudoso += " · NOMBRE REPETIDO: $($g.Name)" } }

# ---- Informe ----
$csv = Join-Path $Salida "reglas_${Central}_${sello}_$($modo.Substring(0,3).ToLower()).csv"
$filas | Export-Csv -Path $csv -NoTypeInformation -Encoding UTF8
$t = @($filas | Where-Object { $_.reglas -or $_.sts })
Write-Host ("Tags de {0} clasificados: {1}; con algún cambio: {2} (solo la marca de tiempo: {3})." -f $Central, $filas.Count, $cambios.Count, @($filas | Where-Object solo_sts).Count)
Write-Host 'Por regla:'
$filas | ForEach-Object { foreach ($r in ($_.reglas -split ' · ' | Where-Object { $_ })) { ($r -replace ': .*$', '') -replace '^(umbral \S+ → \S+|mensajes \S+|rango \S+ \S+|carpeta → \S+)$', '$1' } } | Group-Object | Sort-Object Name | ForEach-Object { Write-Host ('  {0,-34} {1,5}' -f $_.Name, $_.Count) }
Write-Host ('  {0,-34} {1,5}' -f 'marca de tiempo del servidor', @($filas | Where-Object sts).Count)
Write-Host ("Nombres repetidos: {0}. Dudosos: {1}." -f $dup.Count, @($filas | Where-Object dudoso).Count)
Write-Host "Informe: $csv"
# Catálogo de estados (7.1, igual para todas las centrales): NORMAL/ACTIVADA pasa a NORMAL/ACTIVADO y ACTIVADA/NORMAL a ACTIVADO/NORMAL.
function CatId([string]$s) { -join ($s.ToCharArray() | ForEach-Object { if ($_ -match '[A-Za-z0-9]') { $_ } else { '~' + ([int]$_).ToString('x') + '.' } }) }
$estados = @{}; foreach ($d in $docs['p3_estados']) { $estados["$($d['data']['m0'])/$($d['data']['m1'])"] = $d }
$catalogo = @()
foreach ($par in @(@('NORMAL', 'ACTIVADA', 'NORMAL', 'ACTIVADO'), @('ACTIVADA', 'NORMAL', 'ACTIVADO', 'NORMAL'))) {
    $viejo = $estados["$($par[0])/$($par[1])"]; if (-not $viejo) { continue }
    $nuevoId = 'E_' + (CatId "$($par[2])__$($par[3])")
    $b = Copia $viejo['data']; $b['m0'] = $par[2]; $b['m1'] = $par[3]; $b['at'] = $ahora; $b['by'] = $uid
    $catalogo += , @{ viejo = [string]$viejo['id']; existe = $estados.ContainsKey("$($par[2])/$($par[3])"); id = $nuevoId; data = $b; txt = "$($par[0])/$($par[1]) → $($par[2])/$($par[3])" }
}
Write-Host ("Catálogo de estados: {0}" -f $(if ($catalogo.Count) { ($catalogo | ForEach-Object { $_.txt }) -join '; ' } else { 'sin cambios' }))
if (-not $Aplicar) { Write-Host 'Simulación: no se escribió nada.'; return }
if ($dup.Count) { throw 'Hay nombres repetidos: no se aplica. Revise el informe.' }

# ---- Escritura ----
$resp = Join-Path $Salida "respaldo_reglas_${Central}_${sello}.json"
$partes = foreach ($k in $crudo.Keys) { '"' + $k + '":' + $crudo[$k] }
[IO.File]::WriteAllText($resp, '{"url":"' + $Url + '","generado":"' + $ahora + '","colecciones":{' + ($partes -join ',') + '}}', (New-Object Text.UTF8Encoding $false))
Write-Host "Respaldo previo: $resp"
$i = 0
foreach ($c in $cambios) {
    Guardar $col $c.id $c.data; $i++
    if ($i % 200 -eq 0) { Write-Host "  $i de $($cambios.Count)…" }
}
Write-Host "Listo: $i tags actualizados."
foreach ($e in $catalogo) {
    if (-not $e.existe) { Guardar 'p3_estados' $e.id $e.data }
    [void](Llamar 'DELETE' (Ruta 'p3_estados' $e.viejo))
    Write-Host "Catálogo: $($e.txt)"
}
