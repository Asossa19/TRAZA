# Crea (o actualiza) las tareas programadas de la Estación única (fase 5 · R6), al iniciar sesión en esta PC:
#   «TRAZA · Agente pozo 5092»      -> arrancar_estacion_portal.ps1 -Que pozo   (Fluke 9143 en COM6)
#   «TRAZA · Estación portal 5081»  -> arrancar_estacion_portal.ps1 -Que portal (presión y temperatura)
# El agente del 754 conserva su tarea «TRAZA · Agente 754 5091». Las tareas anteriores («TRAZA · Estación 5081» y
# «TRAZA · Estación presión 5082») no se borran aquí: corte_estacion.ps1 las deshabilita y -VueltaAtras las vuelve a habilitar.
# Uso:  powershell -ExecutionPolicy Bypass -File instalar_arranque_estacion.ps1 [-Quitar]
param([switch]$Quitar)
$ErrorActionPreference = 'Stop'
$carpeta = '\TRAZA\'
$nombres = 'TRAZA · Agente pozo 5092', 'TRAZA · Estación portal 5081'
if ($Quitar) {
    foreach ($n in $nombres) { Unregister-ScheduledTask -TaskPath $carpeta -TaskName $n -Confirm:$false -ErrorAction SilentlyContinue; Write-Output "Quitada: $n" }
    exit
}
$ps = "$env:SystemRoot\System32\WindowsPowerShell\v1.0\powershell.exe"
$usuario = "$env:USERDOMAIN\$env:USERNAME"
$principal = New-ScheduledTaskPrincipal -UserId $usuario -LogonType Interactive -RunLevel Limited
$ajustes = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable
$script = Join-Path $PSScriptRoot 'arrancar_estacion_portal.ps1'
$tareas = @(
    @{ n = $nombres[0]; espera = 'PT1M'; arg = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`" -Que pozo";
       d = 'Arranca el agente del pozo Fluke 9143 (127.0.0.1:5092, COM6) oculto al iniciar sesión. Si ya está corriendo, no hace nada. Se detiene con detener.ps1 -Que estacion (nunca durante una prueba).' },
    @{ n = $nombres[1]; espera = 'PT2M'; arg = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$script`" -Que portal";
       d = 'Arranca la Estación (portal TRAZA Estación con los bancos Presión y Temperatura, puerto 5081) oculta al iniciar sesión, con registro en datos\registro. Si ya está corriendo, no hace nada. Se detiene con detener.ps1 -Que estacion (nunca durante una prueba).' }
)
foreach ($t in $tareas) {
    $disparo = New-ScheduledTaskTrigger -AtLogOn -User $usuario; $disparo.Delay = $t.espera
    $accion = New-ScheduledTaskAction -Execute $ps -Argument $t.arg -WorkingDirectory $PSScriptRoot
    Register-ScheduledTask -TaskPath $carpeta -TaskName $t.n -Description $t.d -Action $accion -Trigger $disparo -Principal $principal -Settings $ajustes -Force | Out-Null
    Write-Output "Lista: $carpeta$($t.n) (al iniciar sesión $usuario, espera $($t.espera))"
}
