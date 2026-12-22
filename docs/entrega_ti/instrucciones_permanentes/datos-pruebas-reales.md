---
name: datos-pruebas-reales
description: "Las pruebas reales de verificación (temperatura GestorCT, presión GestorCP) son intocables; dónde viven al 14-12-2026"
metadata:
  node_type: memory
  type: feedback
  originSessionId: d8810885-3aaa-472f-a003-418beab9caed
  modified: 2026-12-14T20:35:09.373Z
---

Las pruebas reales de Verificación de temperatura y de presión son MUY IMPORTANTES: no eliminarlas, borrarlas ni modificarlas por error (lo dijo el usuario el 2026-12-14).

Dónde viven (14-12-2026):
- SQL Server local: bases **GestorCT** (17 pruebas reales: 4 aprobadas del 28-11, 13 recibidas del 11 y 12-12; 26.881 muestras) y **GestorCP** (9 pruebas reales recibidas del 10 al 12-12). Las variantes `_prueba` y `_ensayo` son copias de desarrollo.
- Respaldos .json.gz automáticos cada 24 h: `Documents\TRAZA_datos\calibraciones\respaldos` y `...\presion\respaldos` (misma PC y mismo disco).
- Copias locales de lo enviado por la Estación: `TRAZA_datos\estacion\datos\{temperatura,presion}`; lecturas crudas de los agentes en `estacion\agente754` y `estacion\agentepozo`.
- **Copia fuera de la PC (desde 14-12-2026):** tarea «\TRAZA\TRAZA · Copia a SharePoint» (al iniciar sesión y cada 4 h desde las 07:00) corre `Traza\produccion\copia_sharepoint.ps1`. El script copia con robocopy, sin borrar, a `DIPE - Documentos\TRAZA\Respaldos\{temperatura,presion,estacion}` y deja un registro en `TRAZA_datos\copia_sharepoint.log`.
- Informes generados: `TRAZA_datos\calibraciones\reportes` y SharePoint `DIPE - Documentos\TRAZA\Calibraciones`.
- 15-12-2026 09:05 (GestorTags v13, GestorCT v9, GestorCP v10): ronda_tag(s).modo = incluido/excluido para agregar o quitar tags de una ronda a mano; respaldo previo `MSSQL\Backup\Gestor{Tags,CT,CP}_antes_tags_ronda_20261215_0905.bak`.
- Desde 15-12-2026 (GestorCT v8, GestorCP v9): «borrar» = ANULAR (estado anulada, se restaura); las fotos que se giran, cambian o quitan quedan en `fotos_prueba_original` con su huella original. Antes del cambio: `MSSQL\Backup\Gestor{CT,CP}_antes_anular_fotos_20261215_0833.bak`.

**Why:** son datos oficiales de verificación de sensores reales; no se pueden repetir.
**How to apply:** antes de cualquier DELETE, UPDATE, DROP, RESTORE, `ct-importar-respaldo` o cambio de esquema en GestorCT o GestorCP: hacer un respaldo y pedir confirmación explícita. Probar siempre en las bases `_prueba` o `_ensayo`. No borrar nunca respaldos ni carpetas de TRAZA_datos. Ver [[gestor-ct]], [[plan-verificacion-presion]] y [[git-solo-con-orden]].
