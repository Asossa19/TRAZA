# Piloto de réplica casi en tiempo real: CUBU

Diseño del 26-11-2026. **Frecuencias aprobadas por el responsable el 26-11-2026 («Sí, así»). Implementado y probado en desarrollo con el Historian simulado** (`TrazaReplica.cs`, esquema v11, Administración › Réplica). En producción sigue apagado (`Replica:Activo = false`): cada etapa (3 y 4) se publica con su aprobación.

## Objetivo

Tener en la base de TRAZA una **copia fiel y casi en tiempo real** de los datos de CUBU en HISTORIAN03, para:

- graficar y analizar CUBU **sin consultar al Historian** cada vez (gráficas fluidas);
- medir con datos reales qué costaría en carga y en almacenamiento extenderlo a todas las centrales;
- decidir con números entre crecer en la base actual, pedir un servidor de bases a TI o una réplica nativa de AVEVA (tier-2).

## Datos de partida (medidos el 26-11-2026)

| Dato | Valor | Fuente |
|---|---|---|
| Tags de CUBU analógicos y discretos vigentes | 727 (187 analógicos por cambio, 538 discretos, 2 analógicos cíclicos) | Catálogo de TRAZA |
| Valores guardados en 1 h (09:00 a 10:00) | 272.010, o sea **75,6 por segundo** y ≈ 6,5 millones al día | `Tags_Historian\sql\22` |
| De dónde sale el volumen | **99,7 % de 187 analógicos**; varios guardan 1 valor por segundo. 557 tags sin ningún cambio en la hora | ídem |
| Costo de leer 727 tags × 1 h (Delta, solo conteos) | 26 s en 15 lotes de 50, sin aumento visible de la CPU de recuperación | Panel de carga |
| Carga de los demás clientes | 260 a 630 horas-tag por minuto | Panel de carga (`SysTagHoursQueried`) |
| Base de TRAZA | SQL Server **Express** 2022: 10 GB por base, ≈ 1,4 GB de memoria para datos. Hoy 208 MB | `localhost` |

## Qué se copia y cómo

La réplica tiene dos partes, ambas a través del **gobernador** (solo SELECT, plantillas fijas, 2 cupos, 30 s, bitácora). Cada consulta se anota con el tipo nuevo `replica`, así que el panel de carga la separa de lo demás.

### R1 · Estado actual (cada 15 s)

- **Consulta:** `Live` de los topics de CUBU, con la plantilla existente `vivo`, que lee por topics con TOP 600. Son 2 consultas por ciclo.
  - `Live` es la foto en memoria del Historian: no usa el servicio de recuperación y suma 0 horas-tag.
- **Guarda:** `replica.estado`, una fila por tag con valor, calidad, hora del dato y hora de lectura. Se actualiza en su lugar.
- **Sirve para:** «en vivo» de toda la central, el tiempo real de Gráficas sin consulta propia, y detectar tags congelados al momento.

### R2 · Historia incremental (cada 5 min)

- **Consulta:** plantilla nueva `replica_delta`.
  - Tablas: `History` en modo `Delta` (todos los valores guardados, sin duplicados).
  - Lotes de 50 tags, el límite actual del gobernador: 15 consultas por ciclo.
  - Rango: desde la última marca de cada lote menos 2 minutos, hasta ahora menos 1 minuto. Un ciclo normal pide unos 7 minutos.
  - Discretos y analógicos van en lotes separados.
- **Repaso por datos atrasados:**
  - Una vez por hora se vuelve a leer la hora anterior completa, porque los IDAS pueden entregar tarde por almacenamiento temporal.
  - De noche se verifica el día anterior **solo con conteos** por tag y hora, como la consulta 22. Únicamente se vuelven a traer las horas que no coinciden.
- **Guarda** (esquema v11, ver más abajo): por cada lote y rango se **reemplaza** la ventana. Se borra lo que había en `[desde, hasta)` para esos tags y se inserta lo nuevo, así los repasos no duplican.
- **Resumen por minuto:** al cerrar cada minuto, de los analógicos: promedio ponderado en el tiempo (paso o lineal según el `InterpolationType` del tag), mínimo, máximo, cantidad de valores y % de calidad buena. Se valida contra `AnalogSummaryHistory` (ver «Validación»).

### Si HISTORIAN03 no responde o la VPN se cae

- **No hay reintentos en ciclo:** se salta el ciclo y se vuelve a probar en el siguiente, igual que las demás tareas.
- **Al volver, se pone al día por tramos de 1 hora** (15 consultas por tramo, 10 s entre tramos), hasta 24 h atrás. Lo más viejo queda para la verificación nocturna.

## Presupuesto de carga y frenos

| Parte | Consultas | Horas-tag por minuto (promedio) |
|---|---|---|
| R1 · estado cada 15 s | 8 por minuto | 0 (`Live`) |
| R2 · ciclo cada 5 min | 3 por minuto | ≈ 17 |
| R2 · repaso de la hora anterior | 15 por hora | ≈ 12 |
| Verificación nocturna (conteos) | 15 a 30 por noche | — (de noche) |
| **Total diurno** | ≈ 11 por minuto | **≈ 30**, es decir 5 a 10 % de lo que piden los otros clientes |

**Frenos automáticos:**
1. **Las gráficas van primero:** la réplica solo toma un cupo del gobernador si el otro está libre. Si una persona está esperando, la réplica espera.
2. **Según la salud del Historian:** si en el último minuto la CPU de recuperación pasa de 20 %, la CPU total de 70 % o el p95 de TRAZA de 3 s, la réplica salta ese ciclo. Si se repite, duplica su intervalo hasta 30 min.
3. **Pausa del gobernador** (5 fallas seguidas): la réplica también se detiene.
4. **Interruptor:**
   - `Replica:Activo` en la configuración;
   - botón «Pausar réplica / Reanudar» en Administración, solo para el Owner.
5. **Un tag que falla no bloquea a los demás:** si un lote da error, se parte en dos para aislar el tag con problema, como los de CHAZ_S1 con «Invalid value for wwTimeZone». Ese tag queda marcado y se salta, con aviso.

## Almacenamiento (esquema v11, esquema nuevo `replica`)

| Tabla | Contenido | Índice | Retención | Tamaño estimado |
|---|---|---|---|---|
| `replica.tag` | Tags replicados (num, activo, última marca, último error) | PK num | — | mínimo |
| `replica.estado` | Último valor de cada tag | PK num | se actualiza en su lugar | mínimo |
| `replica.valor_analogico` | Cada valor guardado de los analógicos (num, t, valor, calidad) | **columnstore agrupado**, particionado por día | **30 días** | 6,5 M filas/día ≈ 50 a 100 MB/día → **1,5 a 3 GB** |
| `replica.valor_discreto` | Cada cambio de los discretos | rowstore comprimido, PK (num, t) | **1 año** | ≈ 6 M filas/año ≈ 0,2 GB |
| `replica.minuto` | Resumen por minuto de los analógicos | rowstore comprimido, PK (num, minuto) | **1 año** | 270.000 filas/día ≈ 2,5 GB/año |

- **Total al cabo de un año: unos 4 a 6 GB.** Cabe en Express, pero con poco margen. Por eso el piloto es de **una sola central**.
- La retención se hace borrando particiones enteras, no fila por fila.
- **Hay que poner tope a la caché de gráficas** (`Historian:CacheMaxFilas`, hoy 100 millones de filas), para que no compita por los 10 GB.
- La réplica **no entra al respaldo portátil**: se reconstruye desde HISTORIAN03.

## Cómo la usa TRAZA

- **Gráficas:** para los tags replicados, la historia sale de `replica.*` sin consultar al Historian.
  - Hasta 30 días, desde los valores originales o desde el resumen por minuto, según el zoom.
  - Hasta un año, desde el resumen por minuto.
  - Desaparecen las esperas y la cola para CUBU.
- **Situación y salud de los datos:** tags congelados y calidad mala de CUBU al momento, desde `replica.estado`.
- **Administración › Réplica:**
  - por tag: atraso (ahora menos la última marca), filas por minuto, última falla;
  - del total: horas-tag por minuto (tipo `replica`), espacio usado y proyección a 10 GB;
  - botones de pausa y reanudar.

## Validación (criterios de éxito del piloto, 2 semanas)

| Criterio | Meta | Cómo se mide |
|---|---|---|
| **Fidelidad de los valores** | 100 % de coincidencia en conteo por tag y hora; valores idénticos en una muestra | Verificación nocturna (conteos); una vez al día, 10 tags × 1 h al azar comparados valor por valor |
| **Fidelidad de los resúmenes** | Promedio por minuto dentro de ± 0,5 % del de `AnalogSummaryHistory` en el 99 % de los minutos | Muestra diaria de 10 tags × 1 h |
| **Atraso** | Historia: < 7 min en el 95 % del tiempo. Estado: < 30 s | Panel de la réplica |
| **Carga** | ≤ 30 horas-tag/min de promedio; sin cambio visible en la CPU de recuperación ni en el p95 de las gráficas | Panel de carga, contra la línea base |
| **Almacenamiento** | ≤ 100 MB/día; proyección a un año ≤ 6 GB | Tamaño de las tablas por día |
| **Estabilidad** | Sin pausas del gobernador provocadas por la réplica; se pone al día sola tras una caída de la VPN | Bitácora y panel |

**Decisión al cerrar el piloto:**
- **Si cumple:**
  - con los mismos datos se proyecta el costo de todas las centrales: ≈ 7 veces más carga y ≈ 48 M filas/día;
  - se presenta a TI el requerimiento de base de datos (SQL Server Standard u opción B de la solicitud #500001123);
  - en paralelo se pregunta por el tier-2, que ya existe con 23 tags.
- **Si no cumple:** se ajusta (intervalos, lotes, retención) o se queda en «a demanda fluido» con la caché y la cola actuales.

## Etapas

1. **Aprobaciones** (abajo).
2. **Desarrollo y pruebas en 5070**, con el Historian simulado. Se agregan simulaciones de `replica_delta` y de los conteos:
   - fidelidad del reemplazo de ventanas;
   - repasos sin duplicar;
   - puesta al día tras una caída;
   - frenos;
   - aislamiento de un tag con error.
3. **Producción, con R1 solo, 2 días:** estado actual, sin costo en horas-tag.
4. **Se agrega R2, con 50 tags (un lote) durante 2 días**, y después los 727.
5. **Dos semanas de piloto completo** e informe con los criterios de arriba.

La línea base de la fase de medición corre hasta el 10-12-2026. La réplica se anota con el tipo `replica`, así que la línea base de los demás tipos no se mezcla. Aun así, conviene empezar la etapa 3 después de la primera semana de línea base, a partir del 03-12-2026.

## Aprobaciones que se necesitan

1. **Consultas periódicas nuevas**, la primera réplica en ciclo del proyecto:
   - R1: `Live` cada **15 s** (2 consultas por ciclo). Alternativa: 30 o 60 s.
   - R2: `History` Delta cada **5 min**, 15 consultas de 50 tags × ~7 min.
   - Repaso de cada hora: 15 consultas de 50 tags × 1 h.
   - Verificación nocturna: conteos del día anterior, 15 consultas de 50 tags × 24 h, de madrugada.
2. **Plantilla nueva** `replica_delta` (`History`, modo Delta, sin `wwResolution` porque no aplica en Delta) y su versión de conteo. Pasan por la misma guardia.
3. **Esquema v11** en `GestorTags`: esquema `replica`, que solo agrega tablas. Tope a la caché de gráficas.
4. **Uso de la base Express** hasta unos 6 GB para el piloto.
5. **Publicación en producción** por etapas (3 y 4), con el procedimiento de siempre.

## Riesgos

| Riesgo | Mitigación |
|---|---|
| Límites de Express: 10 GB por base, poca memoria para datos y para el columnstore | Una sola central, retención corta de valores originales, monitoreo del tamaño con alerta al 70 %, tope a la caché |
| Datos que llegan atrasados más de 1 h (almacenamiento temporal largo de un IDAS) | La verificación nocturna los detecta por conteo y los trae |
| Tags que el Historian rechaza (como los de CHAZ_S1) | Partir el lote, aislar y marcar el tag, aviso en el panel |
| Renombres o bajas de tags en el Historian | La réplica usa el `num` del catálogo de TRAZA; la revisión diaria ya sigue renombres y bajas |
| Cambiar la regla «sin consultas en ciclo» | Aprobación explícita, frenos automáticos, interruptor y panel de carga visible para TI |
| Promedios por minuto distintos a los del Historian | Validación contra `AnalogSummaryHistory`. Si no coinciden, para los minutos cerrados se usa `AnalogSummaryHistory` en el repaso de cada hora |

## Implementación (26-11-2026)

| Pieza | Dónde |
|---|---|
| Plantillas `replica_estado` (`Live` por topics), `replica_delta` (`History` Delta, TOP 200.000) y `replica_conteo` | `Traza\Historian.cs` |
| Esquema v11: `replica.tag`, `estado`, `valor_analogico` (columnstore), `valor_discreto`, `minuto`, `dia`, `control` | `Traza\AlmacenSqlServer.cs` |
| Servicio de fondo: estado, historia, repaso, verificación, resumen por minuto, frenos, retención | `Traza\Replica.cs` |
| Gráficas lee de la réplica (analógicos: `replica.minuto`; discretos: sus cambios) y no pide esos minutos al Historian | `Traza\Graficas.cs` |
| API: `GET /api/replica`; `POST /api/replica/pausar`, `/reanudar` y `/verificar` (Owner); `POST /api/replica/tag/{num}/reintentar` | `Traza\Program.cs` |
| Panel: Administración › Réplica | `web\app\vistas\admin.js` |
| Configuración: sección `Replica` | `appsettings*.json` |

**Presupuesto de la puesta al día (agregado en la prueba).** Sin tope, recuperar 24 h de 727 tags pedía unas 290 horas-tag/min durante una hora. Ahora cada ciclo gasta como máximo `PresupuestoHorasTagMin` × `HistoriaMin`, por defecto 30 × 5 = 150 horas-tag. Los lotes avanzan por turnos, empezando por el más atrasado.
- Un ciclo normal gasta unas 85.
- La primera carga de 24 h tarda:
  - con 50 tags, unos 40 min;
  - con los 727, unas 10 h.
- Para acortarla se puede bajar `InicioHoras`.

**Prueba en desarrollo (Historian simulado, 3 analógicos con un valor cada 10 s y 2 discretos):**
- **Primera carga de 36 h:** 26.016 valores nuevos. Los resúmenes por minuto se calcularon para los 189 analógicos.
- **Presupuesto:** con tope, 12 consultas y unas 576 horas-tag por ciclo, por turnos entre lotes.
- **Verificación con «Verificar ahora»:**
  - detectó la diferencia simulada en un tag (Historian 8.650 frente a 8.640 locales);
  - volvió a traer ese día de a 1 h y no encontró valores nuevos;
  - dejó el día marcado como «no coincide» (725 de 726).
- **Gráficas:**
  - 6 h de `CUBU_COMUN_TR1_KW` salieron de la réplica, con una sola consulta al Historian para el último minuto;
  - 24 h de un discreto salieron completas de la réplica.
