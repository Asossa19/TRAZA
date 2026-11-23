# Proyecto Tags_Historian · Coopelesca

## Contexto
- Proyecto: ordenar y renombrar los tags de AVEVA Historian **HISTORIAN03** (servidor productivo, máquina virtual) de las centrales de generación de Coopelesca.
- Reporte principal: `reportes\Reporte_Situacion_Actual_Tags.html`.
  - Contiene la situación actual de los tags.
  - Contiene la Propuesta 1 (basada en normas) y la Propuesta 2 (patrón dominante).
  - Contiene la tabla de decisiones. Esa tabla vive en la versión publicada en claude.ai.
- La PC está conectada a la VPN de Coopelesca: desde la terminal se puede llegar al servidor.
- Objetivo de las consultas SQL: obtener **información** para el análisis. Por ejemplo:
  - tags sin datos o con calidad mala;
  - rangos reales de las señales;
  - cantidad de valores guardados por tag;
  - configuración de IDAS, topics y drivers.

## REGLA PRINCIPAL: SOLO LECTURA (servidor productivo)
1. Solo se ejecutan consultas `SELECT`. **Prohibido**:
   - `INSERT`, `UPDATE`, `DELETE`, `MERGE`, `TRUNCATE`;
   - `CREATE`, `ALTER`, `DROP`, `GRANT`, `REVOKE`, `DENY`;
   - `EXEC` o `EXECUTE` de cualquier procedimiento almacenado, `sp_configure`, `DBCC`, `BACKUP`, `RESTORE`, `KILL`, `SHUTDOWN`;
   - `SELECT ... INTO`, tablas temporales `#tmp` y cualquier cosa que cambie la configuración del Historian (`aaCommitChanges` y similares).
2. Antes de la primera consulta, ejecutar `sql\01_verificar_permisos.sql` y mostrar el resultado.
   - Si el usuario tiene permisos de escritura (`db_datawriter`, `db_owner`, `sysadmin`, o INSERT/UPDATE/DELETE/ALTER/EXECUTE en `fn_my_permissions`), **avisar al usuario** y recomendar un usuario de solo lectura antes de seguir.
3. Aprobación de consultas (regla relajada por el usuario el 2026-11-05, después de pasar a `aaUsers`):
   - **Sin aprobación previa** (ejecutar y luego avisar qué se corrió y dónde quedó el resultado): `SELECT` sobre tablas y vistas de configuración (`Tag`, `AnalogTag`, `DiscreteTag`, `StringTag`, `IODriver`, `IOServer`, `Topic`, `EngineeringUnit`, etc.), catálogo (`sys.*`) y `Live`. Siempre con `TOP` o un filtro.
   - **Con aprobación previa** (mostrar la consulta y esperar): `History`, `AnalogSummaryHistory`, `StateSummaryHistory` y cualquier otra tabla de historial; rangos de más de 1 hora; más de 50 tags; consultas pesadas o fuera de horario normal; y cualquier caso dudoso.
   - Toda consulta pasa por `sql\ejecutar_consulta.ps1`. Su guardia rechaza escritura y procedimientos (`EXEC`, `aa…`, `ww_…`, `sp_…`, `xp_…`). Nunca saltarse ni debilitar la guardia: `aaUsers` todavía tiene EXECUTE en 197 procedimientos y escritura en 12 tablas de cliente (ver `datos_sql\01d_permisos_escritura_20261105.csv`).
4. Cuidar la carga del servidor productivo:
   - Las tablas de configuración y `Live` son livianas.
   - Las tablas de historial (`History`, `AnalogSummaryHistory`, `StateSummaryHistory`) pasan por el motor de recuperación del Historian. Siempre llevan un rango de fechas corto (empezar con 1 hora y nunca más de 24 horas sin aprobación), una lista acotada de tags (50 como máximo por consulta), `wwRetrievalMode` y `wwResolution`, y `TOP`.
   - No hacer consultas en ciclo ni reintentos automáticos.
   - Ejecutar las consultas pesadas fuera del horario pico, previa aprobación.
5. No modificar archivos fuera de `datos_sql\` y `sql\`. No tocar `reportes\` sin que el usuario lo pida.

## Cómo ejecutar (PowerShell)
Primero, confirmar con el usuario:
- el nombre o la IP del servidor SQL de HISTORIAN03;
- si la conexión es con autenticación de Windows (`-E`).

```powershell
sqlcmd -S <SERVIDOR> -d Runtime -E -i sql\01_verificar_permisos.sql -W -s "," -o datos_sql\01_permisos.csv
```

Si `sqlcmd` no está instalado, usar `Invoke-Sqlcmd` (módulo SqlServer) en modo lectura, o pedir al usuario que ejecute el script en SSMS.

## Dónde guardar los resultados
- `datos_sql\NN_nombre.csv`: un archivo por consulta, con la fecha en el nombre si se repite.
- Anotar en `datos_sql\LEEME.md` qué consulta generó cada archivo y cuándo se ejecutó.
