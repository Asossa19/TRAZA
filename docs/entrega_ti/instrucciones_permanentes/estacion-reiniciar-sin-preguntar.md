---
name: estacion-reiniciar-sin-preguntar
description: "Publicar cambios en la Estación 5081 (desde 09-12 el portal único) reiniciando sin preguntar; revisar antes que no haya prueba en curso"
metadata:
  node_type: memory
  type: feedback
  originSessionId: a2030887-278b-4da0-b682-cb83a0a52879
  modified: 2026-12-02T14:11:40.393Z
---

El 2026-11-30 el usuario dijo: «No preguntes si reinicias, solo hazlo». Se refiere a publicar los cambios de la Estación (rama `portal` → reiniciar la Estación 5081).

**Why:** el usuario ya aprueba los cambios cuando los pide, y la pregunta extra le estorba.
**How to apply:** después de probar un cambio de la Estación en la copia aparte, pasarlo a `portal` y reiniciar la 5081 sin pedir confirmación. Igual, antes de detenerla, revisar `GET /api/estado`: si `barrido.activo` o `calibracion.activo` está en true, NO reiniciar y avisar ([[monitor-pozo-no-reiniciar-en-prueba]]). Esto no cubre el portal TRAZA 5080: para reiniciarlo sigue haciendo falta preguntar ([[traza-portal]]). Desde el 2026-12-01, la Estación ya no corre en una pestaña de terminal. La arranca la tarea programada «\TRAZA\TRAZA · Estación 5081» (`Traza\produccion\arrancar_estacion.ps1`, que fija `Pozo__Datos=Proyectos\GestorCT\Estacion\datos`). Desde el 2026-12-02 corre OCULTA, sin ventana: antes, en la ventana minimizada, se detenía cada vez que la ventana se cerraba (0xC000013A, 4 veces). El script compila y lanza el exe oculto; la salida queda en `datos\registro\consola.log` y cada arranque y final, con su código, en `datos\registro\arranques.log`.
- **Para reiniciarla:** `Stop-Process` del `GestorCT.Estacion.exe` que escucha en 5081, luego `Start-ScheduledTask -TaskPath '\TRAZA\' -TaskName 'TRAZA · Estación 5081'`. Si «no responde», mirar primero `arranques.log`.
- **Si solo cambió wwwroot,** no hace falta reiniciar: se sirve desde el disco ([[brady-m511-etiquetas]]).
- TRAZA también arranca solo al iniciar sesión («TRAZA · Portal 5080»).

**Desde el 2026-12-09 18:13 (corte R6), la Estación 5081 es el PORTAL ÚNICO** (`TrazaEstacion.Portal.exe`, con presión y temperatura), arrancado por la tarea «\TRAZA\TRAZA · Estación portal 5081» (`Traza\produccion\arrancar_estacion_portal.ps1 -Que portal`, datos en `Proyectos\TrazaEstacion\datos`). El pozo lo maneja su agente: «\TRAZA\TRAZA · Agente pozo 5092» (`-Que pozo`, COM6, datos en `Proyectos\TrazaEstacion\agentepozo`). Las tareas viejas «TRAZA · Estación 5081» (GestorCT.Estacion) y «TRAZA · Estación presión 5082» quedaron DESHABILITADAS; la 5082 está libre.
- **Lo anterior sobre GestorCT.Estacion.exe ya no aplica.** Ahora, para reiniciar: `Traza\produccion\detener.ps1 -Que estacion` (o Stop-Process del TrazaEstacion.Portal.exe en 5081), luego Start-ScheduledTask de la tarea portal (y de la del agente, si se detuvo).
- **Antes de detenerla, revisar:**
  - `GET http://localhost:5081/api/pozo/estado`: barrido.activo, calibracion.activo y trabajo;
  - `GET /api/presion/trabajos`: los trabajos abiertos de presión.
- **Vuelta atrás:** `corte_estacion.ps1 -VueltaAtras` (pide escribir VOLVER).

**Desde el 2026-12-14 (fase 2 del orden, 49b5f2c):** la Estación y los agentes ya NO compilan el código al arrancar. Corren `Documents\TRAZA\TrazaEstacion\publicar\<portal|pozo|agente>`. Para poner un cambio: commit en `main` → `Traza\produccion\publicar_estacion.ps1 [-Que portal|pozo|agente]` → sin pruebas, detener la pieza y Start-ScheduledTask. El wwwroot también sale de `publicar\portal`: un cambio de JS o CSS se publica igual que el código (ya no basta con guardar el archivo). Ver [[repositorio-orden]].
