# Fase de medición: carga y salud de HISTORIAN03

Plan del 26-11-2026. **M1 a M4 implementados el 26-11-2026** (frecuencia aprobada: una vez por minuto). M5 (línea base de dos semanas) empieza al publicar.

## Para qué

Antes de decidir una copia continua de los datos o un motor de consultas con presupuesto, hay que saber tres cosas con números:

1. **Cuánto le pide TRAZA a HISTORIAN03**, por origen (gráficas, cola, revisiones, salud, tiempo real).
2. **Cuánto le piden los demás clientes.** Hoy hay 108 conectados (`SysHistoryClients`).
3. **Cómo responde el Historian** mientras tanto: CPU, recuperación, disco, memoria, caché y advertencias.

La unidad común es la **hora-tag**: cantidad de tags × horas pedidas. Es la misma que usa el Historian en `SysTagHoursQueried`.

Esta fase **solo mide**. No cambia cómo ni cuándo consulta TRAZA. La única consulta nueva es la lectura periódica de los tags de sistema (M2).

## Lo que ya existe

- **Gobernador** (`Traza\Historian.cs`):
  - 2 consultas a la vez, 30 s por consulta, pausa de 5 min tras 5 fallas seguidas;
  - autofreno `Lento`: si el promedio de las últimas 10 consultas pasa de 5 s, las tareas alargan sus pausas.
- **Bitácora** `operacion.consulta`: hora, duración, plantilla, origen, detalle, filas, resultado y error de cada consulta.
- **Administración › Bitácora de consultas:** muestra la bitácora como lista.
- **Lectura de prueba de los tags de sistema:** `Tags_Historian\sql\21_live_salud_historian.sql`, 38 tags en menos de 1 s.

**Lectura del 26-11-2026 a las 08:40, sin TRAZA consultando:**
- `SysTagHoursQueried` 629 h-tag/min, de otros clientes;
- CPU total 9 %, CPU de recuperación 0 %, disco 6 %;
- memoria libre 578 MB;
- 60.084 advertencias en 6,5 días;
- réplica activa hacia un tier-2 con 23 tags.

## Componentes

### M1 · Bitácora con la carga de cada consulta

Columnas nuevas en `operacion.consulta` (esquema v10, solo en la base de TRAZA):

| Columna | Qué guarda | Cómo se calcula |
|---|---|---|
| `tags` | Cantidad de tags pedidos | `tags.Count` o lote de topics |
| `horas_tag` | Carga pedida | tags × (hasta − desde) en horas. Para `Live` es 0, porque es una foto |
| `espera_ms` | Tiempo esperando un cupo del gobernador | `WaitAsync` de `cupos` |
| `tipo` | Grupo del origen | `grafica`, `cola`, `revision`, `salud`, `vivo` y `sondeo` |

- Se calcula dentro de `Gobernador.Consultar`, sin consultas adicionales.
- Las filas anteriores quedan con nulos.

### M2 · Lectura de los tags de sistema (sondeo de salud)

- **Plantilla nueva `salud_historian`:**
  - `SELECT TOP 50 … FROM Live WHERE TagName IN (…38 tags…) AND wwTimeZone = 'UTC'`;
  - es la misma consulta que `sql\21`;
  - pasa por la guardia como todas las demás.
- **Frecuencia:** una vez por minuto, en una tarea de fondo, porque `SysTagHoursQueried` se actualiza por minuto.
- **Si HISTORIAN03 no responde:**
  - no reintenta en ciclo;
  - vuelve a probar cada 15 min, igual que las revisiones diarias;
  - con el gobernador en pausa, no consulta.
- **Bitácora:** se resume como el tiempo real. Queda una fila por hora con cantidad, duración media y fallas; los errores se anotan uno por uno.
- **Dónde se guarda:** tabla nueva `operacion.salud_historian`, una fila por minuto.
  - Columnas para los indicadores principales: horas-tag, clientes, CPU total y máxima, CPU de recuperación, SQL Server y almacenamiento, disco, páginas/s, memoria libre, fallos de caché, advertencias, errores, espacio y valores/s recibidos.
  - Una columna JSON con el resto.
- **Retención:** 90 días, unas 130.000 filas.

### M3 · Indicadores

Se calculan por minuto, hora y día a partir de M1 y M2. No hacen falta consultas al Historian.

- **TRAZA:**
  - consultas;
  - horas-tag;
  - duración típica (p50) y del 5 % más lento (p95);
  - fallas y espera por cupo;
  - todo, por tipo.
- **HISTORIAN03:**
  - horas-tag totales;
  - **parte de TRAZA = horas-tag de TRAZA ÷ `SysTagHoursQueried`**;
  - CPU y CPU de recuperación;
  - disco, memoria libre y fallos de caché;
  - advertencias nuevas por minuto (diferencia de `SysWarnErrCnt`).
- **Relación carga–respuesta:** cómo cambia la duración p95 de TRAZA según la carga total.

### M4 · Panel «Carga y salud de HISTORIAN03»

Nueva sección en Administración, para administradores:

- **Arriba:** indicadores del momento con semáforo. Los umbrales son provisionales y se ajustan con la línea base (M5).

| Indicador | Amarillo | Rojo |
|---|---|---|
| CPU total | > 50 % | > 70 % |
| CPU de recuperación | > 20 % | > 40 % |
| Memoria libre | < 500 MB | < 300 MB |
| Duración p95 de TRAZA | > 3 s | > 10 s |
| Advertencias por minuto | > 2× la línea base | > 5× |

- **Gráficas de 24 h y 7 días:**
  - horas-tag por minuto, apiladas: TRAZA por tipo frente al total del Historian;
  - CPU y CPU de recuperación;
  - duración p95;
  - memoria y fallos de caché.
- **Tabla por tipo de origen:** consultas, horas-tag, p95 y fallas del día.
- **Descargas:** CSV y un informe de una página para TI.

### M5 · Línea base y conclusiones

- Correr M1 a M4 **dos semanas** sin cambiar nada más.
- Informe al final:
  - horas pico del Historian;
  - consumo y porcentaje de TRAZA;
  - margen libre;
  - umbrales definitivos;
  - **presupuesto propuesto en horas-tag por minuto** para la fase 2 (motor de consultas) y para el piloto de copia de la fase 3 (una central, modo Delta).

## Fuera de esta fase

- No se limita ni se reordena ninguna consulta: el presupuesto y las prioridades son la fase 2.
- No hay copia continua: es la fase 3, con aprobación aparte y conversación con TI.
- No hay permisos nuevos en HISTORIAN03 ni herramientas instaladas en el servidor. `VIEW SERVER STATE`, Extended Events y similares quedan como pedido a TI.

## Aprobaciones que se necesitan

1. **Consulta periódica nueva:** `salud_historian`, 1 por minuto, sobre `Live`, 38 tags, `TOP 50`, menos de 1 s cada una. Son unas 1.440 consultas pequeñas al día.
   - Es la primera consulta con frecuencia de minutos: la regla actual del proyecto pide evitar consultas en ciclo.
   - Alternativa más prudente: cada 5 minutos. Se pierde el detalle por minuto de `SysTagHoursQueried`, pero se puede leer su valor de cada minuto con `History` una vez al día.
2. **Cambio de esquema v10** en `GestorTags`: columnas en `operacion.consulta` y tabla `operacion.salud_historian`. Solo agrega; no borra ni cambia lo que hay.
3. **Publicación en producción**, con el procedimiento de siempre: respaldo, captura antes y después, registro.

## Cómo se prueba

- **Desarrollo (5070):**
  - Historian simulado, con un `salud_historian.json` que trae valores de ejemplo;
  - comprobar el sondeo, la tabla, los indicadores y el panel;
  - comprobar que, con el Historian apagado o en pausa, no consulta.
- **Producción:**
  - las capturas antes y después deben dar 18/18 y 843/843 iguales;
  - la primera hora del panel se compara con una lectura manual de `sql\21`.

## Riesgos

- **Nombres de tags de sistema que cambian según la versión del Historian:** si falta uno, se guarda nulo y el panel lo indica.
- **El reloj de los tags de estado (`SysRetrieval`, `SysStorage`…)** solo cambia cuando cambia el estado. Una fecha vieja es normal.
- **`SysTagHoursQueried` incluye a TRAZA:** la parte de los demás es el total menos lo de TRAZA en el mismo minuto.
- **Con la VPN apagada no hay datos de salud.** El panel lo muestra como «sin conexión», no como cero.
