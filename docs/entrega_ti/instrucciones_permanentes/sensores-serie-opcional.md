---
name: sensores-serie-opcional
description: "Desde 2026-11-30 la marca, el modelo y la serie de los sensores son opcionales en Gestor CT; el seguimiento es por tag (GestorCT versión 6)"
metadata:
  node_type: memory
  type: project
  originSessionId: a2030887-278b-4da0-b682-cb83a0a52879
  modified: 2026-11-30T23:42:24.223Z
---

Decisión del usuario del 2026-11-30: en las pruebas reales casi ningún sensor trae marca ni serie. Exigirlas obligaba a inventar valores («NA», «NA.», «NA1»), porque la regla de serie única no dejaba repetir «NA». El seguimiento queda **por tag** (tabla instalaciones). Para identificar un sensor se usa su **n.º interno** (id).

Publicado en producción el 2026-11-30 a las 17:36, commit `0ac84e5` en la rama portal (registro `ad802cf`). TRAZA quedó en el PID 48516.
- Base `GestorCT`, versión 6:
  - serie, fabricante y modelo admiten NULL;
  - índice `UX_sensores_serie` filtrado a `serie IS NOT NULL`;
  - los 265 sensores quedaron sin serie y sin marca (eran GEN-… o NA); se conservó el modelo.
- Respaldos previos:
  - `MSSQL\Backup\GestorCT_antes_sinserie_publicacion_20261130_1731.bak`;
  - `...\GestorCT_antes_sinserie_20261130_1725.bak`.
- El 2026-11-30 a las 17:42, a pedido del usuario, se borraron los 4 sensores sueltos de la carga inicial (n.º 1 a 4: sin tag ni pruebas), con registro en la bitácora (`sensor.borrar`). Antes se hizo el respaldo `GestorCT_antes_borrar_sueltos_20261130_1741.bak`. Quedan 261 sensores, uno por tag. El usuario propuso borrar todos y dejar uno solo; se le explicó que un sensor solo puede estar en un tag y que cada tag necesita su llenado por defecto.
- La copia de prueba `GestorCT_sinserie` quedó en el SQL Server local; se puede borrar con permiso.
- Portal y Estación:
  - los valores de relleno («NA», «N/A», «NA1», «S/N», «Genérico», «GEN-…») se guardan vacíos;
  - la casilla «verifiqué la serie» solo aparece si el sensor tiene serie;
  - un sensor nuevo de reemplazo se propone con los datos técnicos del anterior.
- No se terminó la prueba simulada de punta a punta (envío de una prueba de un sensor sin serie al portal). Si una prueba real se rechaza al enviarla, revisar `ValidarFicha` en ModuloCalibraciones.cs.

**Why:** los datos que el sistema exigía no existen en planta.
**How to apply:** no volver a hacer obligatorias la marca ni la serie. Para seguir un sensor físico, la opción pendiente es imprimir su n.º interno con la Brady M511 ([[brady-m511-etiquetas]]). Relacionado: [[gestor-ct]], [[traza-portal]].
