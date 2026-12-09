# TRAZA · Taller de nombres · CHDJ: nombres propuestos con una palabra repetida (07-12-2026, decisión del usuario).
# Solo cambia la parte libre (suf) y el nombre guardado; el estado y la carpeta no cambian. Cada tag recibe una línea en su bitácora.
#   CHDJ_U1_SSP_U1_EMERGENCIA                      → CHDJ_U1_SSP_EMERGENCIA                 (igual que U2)
#   CHDJ_U1_PLG_U1_PANEL_PLG_PLC_FALLA_*           → CHDJ_U1_PLG_PANEL_PLC_FALLA_*          (igual que U2)
#   CHDJ_U1_REF_TEMP_REF / CHDJ_U1_REF_REF_TEMP_*  → CHDJ_U1_REF_TEMP_LPU[_ALARM|_TRIP|_FAIL] (TE500/2, refrigeración del LPU)
# Uso: sin -Aplicar = simulación.  -Url http://localhost:5080 -Produccion -Aplicar para producción.
param([string]$Url = 'http://localhost:5071', [switch]$Aplicar, [switch]$Produccion, [string]$Salida = '')
$ErrorActionPreference = 'Stop'
$Url = $Url.TrimEnd('/')
if ($Url -match ':5080(/|$)' -and -not $Produccion) { throw 'La URL es la de producción (5080): agregue -Produccion para confirmarlo.' }
if (-not $Salida) { $Salida = Join-Path $PSScriptRoot '..\datos\migraciones' }
New-Item -ItemType Directory -Force $Salida | Out-Null
$sello = Get-Date -Format 'yyyyMMdd_HHmmss'
Add-Type -AssemblyName System.Web.Extensions
$js = New-Object System.Web.Script.Serialization.JavaScriptSerializer; $js.MaxJsonLength = [int]::MaxValue; $js.RecursionLimit = 256
function Llamar([string]$metodo, [string]$ruta, [string]$cuerpo = $null) {
    $req = [System.Net.HttpWebRequest]::Create($Url + $ruta); $req.Method = $metodo; $req.UseDefaultCredentials = $true; $req.Timeout = 120000
    if ($cuerpo) { $b = [Text.Encoding]::UTF8.GetBytes($cuerpo); $req.ContentType = 'application/json; charset=utf-8'; $req.ContentLength = $b.Length; $s = $req.GetRequestStream(); $s.Write($b, 0, $b.Length); $s.Close() }
    try { $resp = $req.GetResponse() } catch [System.Net.WebException] { $r = $_.Exception.Response; if ($r) { throw "$metodo $ruta -> $([int]$r.StatusCode): $((New-Object IO.StreamReader($r.GetResponseStream(), [Text.Encoding]::UTF8)).ReadToEnd())" }; throw }
    $t = (New-Object IO.StreamReader($resp.GetResponseStream(), [Text.Encoding]::UTF8)).ReadToEnd(); $resp.Close(); return $t
}
$cambio = [ordered]@{
    'CHDJ_U1_SSP_U1_EMERGENCIA'                       = 'EMERGENCIA'
    'CHDJ_U1_PLG_U1_PANEL_PLG_PLC_FALLA_PERIF'        = 'PANEL_PLC_FALLA_PERIF'
    'CHDJ_U1_PLG_U1_PANEL_PLG_PLC_FALLA_PROGRAMA'     = 'PANEL_PLC_FALLA_PROGRAMA'
    'CHDJ_U1_PLG_U1_PANEL_PLG_PLC_FALLA_PROGRAMACION' = 'PANEL_PLC_FALLA_PROGRAMACION'
    'CHDJ_U1_REF_TEMP_REF'                            = 'TEMP_LPU'
    'CHDJ_U1_REF_REF_TEMP_ALARM'                      = 'TEMP_LPU_ALARM'
    'CHDJ_U1_REF_REF_TEMP_TRIP'                       = 'TEMP_LPU_TRIP'
    'CHDJ_U1_REF_REF_TEMP_FAIL'                       = 'TEMP_LPU_FAIL'
}
$yo = $js.DeserializeObject((Llamar 'GET' '/api/yo')); $uid = [string]$yo['id']; if (-not $uid) { throw 'No se pudo leer el usuario.' }
$crudo = Llamar 'GET' '/api/col?path=p3_CHDJ'; $docs = @($js.DeserializeObject($crudo)['docs'])
$ahora = (Get-Date).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'")
$vivos = @{}; foreach ($d in $docs) { $x = $d['data']; if ($x['state'] -ne 'del' -and $x['name']) { $vivos[[string]$x['name']] = [string]$x['tag'] } }
$plan = @()
foreach ($d in $docs) {
    $x = $d['data']; $nm = [string]$x['name']; if (-not $cambio.Contains($nm) -or $x['state'] -eq 'del') { continue }
    $suf = [string]$x['suf']; if (-not $nm.EndsWith($suf)) { throw "$nm no termina en su parte libre ($suf)" }
    $nSuf = $cambio[$nm]; $nNm = $nm.Substring(0, $nm.Length - $suf.Length) + $nSuf
    if ($vivos.ContainsKey($nNm) -and $vivos[$nNm] -ne [string]$x['tag']) { throw "$nNm ya lo usa $($vivos[$nNm])" }
    $plan += [pscustomobject]@{ id = [string]$d['id']; x = $x; antes = $nm; nuevo = $nNm; suf = $suf; nSuf = $nSuf }
}
Write-Host "Nombres repetidos · CHDJ · $(if ($Aplicar) { 'APLICAR' } else { 'SIMULACIÓN' }) · $Url"
$plan | ForEach-Object { Write-Host ("  {0}  →  {1}" -f $_.antes, $_.nuevo) }
Write-Host "Encontrados: $($plan.Count) de $($cambio.Count)."
if (-not $Aplicar) { Write-Host 'Simulación: no se escribió nada.'; return }
$resp = Join-Path $Salida "respaldo_repetidos_CHDJ_${sello}.json"
[IO.File]::WriteAllText($resp, '{"url":"' + $Url + '","generado":"' + $ahora + '","p3_CHDJ":' + $crudo + '}', (New-Object Text.UTF8Encoding $false))
Write-Host "Respaldo previo: $resp"
foreach ($p in $plan) {
    $nb = $js.DeserializeObject($js.Serialize($p.x))
    $nb['suf'] = $p.nSuf; $nb['name'] = $p.nuevo; $nb['at'] = $ahora; $nb['by'] = $uid
    $h = @($p.x['hist']); if ($h.Count -gt 79) { $h = $h[($h.Count - 79)..($h.Count - 1)] }
    $st = if ($p.x['state']) { [string]$p.x['state'] } else { 'pend' }
    $h += , @{ at = $ahora; by = $uid; dept = [string]$p.x['dept']; st = $st; ch = [ordered]@{ name = @($p.antes, $p.nuevo) }; note = 'Nombre con una palabra repetida, corregido (07-12-2026)' }
    $nb['hist'] = [object[]]$h
    [void](Llamar 'PUT' "/api/doc?path=p3_CHDJ&id=$([uri]::EscapeDataString($p.id))" ($js.Serialize($nb)))
}
Write-Host "Listo: $($plan.Count) tags actualizados."
