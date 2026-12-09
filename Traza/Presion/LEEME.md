# Gestor CP · Verificaciones de presión (módulo /cp de TRAZA)

Fase 2 del plan de verificación de presión (2026-12-04). Mismo patrón que Verificaciones (/ct), con base propia.

- **Base:** `GestorCP` (desarrollo: `GestorCP_prueba`) en el SQL Server local. Se crea sola al arrancar; migraciones en `dbo.version_esquema` (`BaseCP.cs`). Sin `GestorCP:ConexionSql`, TRAZA arranca sin el módulo.
- **Tags:** se copian de TRAZA (`/api/v1/tags`) al arrancar y cada 60 min. Nunca se abre la base de TRAZA.
  - `transmisor`: unidad `bar`.
  - `candidato`: sin unidad y con «PRES» en el nombre o la descripción. Un administrador confirma cada uno en «Presostatos».
- **Sensores:** datos de PLACA y hoja técnica. El rango y la tolerancia de la prueba salen de aquí, no del Historian.
  - Transmisor: rango en bar (obligatorio), 4-20 mA, exactitud y tolerancia en % del alcance (tolerancia vacía = exactitud).
  - Presostato: punto de disparo (obligatorio), sube/baja, NC/NA, tolerancia del disparo en bar, banda muerta mínima y máxima.
  - `ajustable` = la prueba es as-found y as-left; si no, solo `verificacion`. HART fuera de la v1.
- **Plantillas de puntos:** fracciones del rango en el orden de la prueba. Por defecto: 0-25-50-75-100-75-50-25-0 %. Se puede asignar otra por tag.
- **Patrones:** calibradores, módulos 750P, bombas y manómetros con su certificado. Una prueba real con un patrón vencido se rechaza.
- **Roles:** los de la lista central de TRAZA, igual que /ct. Técnico: sensores, instalaciones y envío de pruebas. Administrador: mapeo, alcance, plantillas, patrones y revisión.

## API para la Estación (JSON en snake_case)

| Método | Ruta | Uso |
|---|---|---|
| GET | `/cp/api/tags/{tid}/configuracion` | Tipo, sensor instalado, rango de placa, tolerancia, fases, plantilla (`puntos` en fracción) o datos del presostato. `listo` y `faltan` dicen si se puede probar. |
| POST | `/cp/api/pruebas` | Envía la prueba. Responde el acuse `{id, hash, bytes, n_puntos, recibida, estado, resultado, repetido}`. |
| GET | `/cp/api/pruebas/{id}/acuse` | Vuelve a pedir el acuse. |

Acuse igual que en CT: `hash` = SHA-256 de los bytes recibidos. El mismo `id` con el mismo contenido responde `repetido: true`; con otro contenido, 409.

Cuerpo de una prueba:
```json
{
  "id": "GUID", "tipo": "transmisor", "fase": "verificacion", "sensor_id": 1, "tid": "TG-000635", "ronda_id": null,
  "inicio": "2026-12-06T17:49:00-06:00", "fin": "…", "simulada": false, "estacion": "PC-TALLER", "version_estacion": "…",
  "patrones": [1, 2], "equipo": { }, "config": { }, "resultado_754": { },
  "ficha": { "observaciones": "…", "fotos": [{ "n": 1, "mime": "image/jpeg", "sha256": "…", "bytes": 123, "datos": "base64" }] },
  "puntos": [{ "n": 1, "sentido": "sube", "nominal_pct": 0, "presion": 0.0012, "salida": 4.003 }],
  "presostato": { "disparo": 10.2, "reposicion": 9.4 },
  "notas": "…"
}
```
- Transmisor: `presion` en bar (módulo del 754) y `salida` en mA. Si falta `sentido`, se deduce del orden.
- El servidor calcula:
  - salida esperada = 4 + 16·(P − mín)/(máx − mín);
  - error en % del alcance y en bar;
  - cumple o no cumple con la tolerancia del sensor;
  - histéresis = mayor diferencia de error entre subida y bajada en el mismo punto nominal.
- Presostato:
  - error del disparo contra el punto de disparo ± tolerancia;
  - banda muerta = |disparo − reposición| contra el mínimo y el máximo.
- Ronda de la prueba:
  - Si llega `ronda_id`, debe existir en el calendario y ser de la central del tag (si no, 400). Queda fija (`ronda_auto = 0`).
  - Si no llega, el servidor elige la ronda de la central (y unidad) cuyas fechas contienen el día de la prueba; una puntual, solo para sus tags (`ronda_auto = 1`). Si el calendario cambia, se vuelve a calcular.
  - Una ronda explícita además debe incluir el tag (central, unidad o lista puntual); si no, 400.
- **Fuera de ronda** (esquema v3, 07-12-2026; columnas `fuera_ronda` y `motivo_fuera_ronda`):
  - `fuera_ronda: true` exige `motivo_fuera_ronda` (3 caracteres o más) y no admite `ronda_id` (400).
  - La prueba queda sin ronda (`ronda = NULL`, `ronda_auto = 0`) y no se reasigna al cambiar el calendario.
  - Una prueba real sin ronda ni `fuera_ronda` cuyo tag no cae en ninguna ronda ese día se rechaza (400): la Estación debe enviarla como fuera de ronda, con el motivo. Las simuladas no tienen esta exigencia.
  - El detalle de la prueba muestra «Fuera de ronda: motivo».

## Rondas (fase 1b, 06-12-2026)
- El calendario vive en TRAZA (`gestion.ronda`). Se crea, edita y cierra en el área **Calendario de rondas** del portal (`/api/rondas`, solo administradores) o desde Verificaciones de temperatura. Otras aplicaciones lo leen en `GET /api/v1/rondas`.
- En el portal, este módulo es el área **Verificaciones de presión** (marco `/cp/`, perfil técnico). `#/presion?ruta=ronda/17` abre una ronda dentro del marco.
- Este módulo guarda una copia con los mismos ids (`rondas`, `ronda_tags`, esquema v2) que se refresca sola cuando el calendario cambia.
- Una ronda con pruebas de presión no se puede eliminar desde ningún módulo: se cierra.

| Método | Ruta | Uso |
|---|---|---|
| GET | `/cp/api/rondas?central=&cerradas=` | Rondas con el avance de presión: `tags_total`, `tags_probados`, `tags_aprobados`, `n_por_aprobar`, `estado`. |
| GET | `/cp/api/rondas/{id}` | La ronda, sus tags de presión con su estado en ella (`pendiente`, `por_aprobar`, `aprobada`, `rechazada`) y sus pruebas. Es lo que verá la Estación al elegir la ronda. |

Alcance de una ronda en presión: transmisores en bar y presostatos confirmados, que se verifican, de la central; si la ronda tiene unidad, solo esa unidad; si es puntual, solo sus tags. Las pruebas simuladas cuentan solo con `PermitirAprobarSimuladas`.

## Informes y tablero (fase 4, 09-12-2026)
Los informes salen de `wwwroot/informe_cp.js` (`GestorCPInforme.prueba` y `.ronda`) y se ven igual que los de temperatura (clases `ict-`). El servidor arma un HTML que se abre solo (lleva el script, los datos, el logo de `comun\` y las fotos dentro) y lo convierte en PDF con `GestorCT.Pdf`, que usa Edge o Chrome sin ventana y su propio perfil en `datos\cp\pdf_perfil`. Hace una conversión a la vez y tarda unos 6 s. El navegador se puede fijar con `GestorCP:NavegadorPdf`.

| Método | Ruta | Para qué |
|---|---|---|
| GET | `/cp/api/pruebas/{id}/informe` | HTML con la barra Imprimir / Descargar PDF. |
| GET | `/cp/api/pruebas/{id}/informe.pdf?descargar=true` | PDF de la prueba. Sin `descargar`, se abre en el navegador. |
| GET | `/cp/api/rondas/{id}/informe` · `/informe.pdf` | Informe general de la ronda. |

- **Prueba.** Muestra:
  - el sensor (placa), la prueba (fase, ronda o fuera de ronda con su motivo, técnico, captura), los patrones y el 754;
  - un resumen, la ficha con fotos y la gráfica: error por punto con la banda ±tol (subida rellena, bajada hueca) o, en un presostato, la escala con el ajuste ± tol, el disparo y la reposición;
  - la tabla de puntos, las observaciones, la revisión del ingeniero, la firma del técnico, la huella SHA-256 y el id.
- **Ronda.** Incluye **solo pruebas aprobadas**: la más reciente de cada tag en la ronda. Muestra:
  - los indicadores, la tabla de todos los tags con su estado en la ronda y el detalle por sensor;
  - la firma del ingeniero con el nombre del administrador que lo abre (para un técnico, la línea queda en blanco).
- **Tablero** (`/api/tablero`). Se agregan:
  - `lista_por_aprobar` (las 10 más viejas) y `n_por_aprobar_viejas` (más de 7 días);
  - `patrones_vencimiento` (vencidos y los que vencen dentro de `AvisoDias`);
  - `no_cumplen_recientes` (las pruebas reales de los últimos 90 días).
- **Estación.** En una prueba ya recibida aparece «📄 Informe (PDF)», que pasa por el puente `/api/cp/pruebas/{id}/informe.pdf`.

## Respaldo y descartes (09-12-2026, esquema v4)
- **Respaldo automático.**
  - Cada 24 h se escribe `gestorcp_AAAAMMDD_HHMM.json.gz` en `GestorCP:Respaldos`. Se revisa cada 30 min y se conservan `RespaldosConservar` archivos (30).
  - Usa el mismo formato y la misma verificación por tabla que el Gestor CT (`GestorCT.Traspaso` con `BaseCP.Esquema`). Lee todas las tablas del mismo momento: la base tiene `ALLOW_SNAPSHOT_ISOLATION`.
  - En el tablero, el administrador ve el último respaldo y su carpeta.
  - En desarrollo se guarda en `datos\cp\respaldos`; en producción, en `C:\Users\asossa\Documents\Proyectos\GestorCP\datos\respaldos`.
- **Comandos.**
  - `Traza.exe cp-exportar <archivo.json.gz>` hace un respaldo en el momento.
  - `Traza.exe cp-importar-respaldo <archivo> [--reemplazar]` lo carga y compara tabla por tabla la cantidad de filas y la huella. Una base recién creada solo trae las plantillas de fábrica; esas se reemplazan sin pedir `--reemplazar`.
  - Se probó con el respaldo de `GestorCP_prueba` restaurado en una base nueva: las 16 tablas coincidieron.
- **Descartes (tabla `descartes`).** La Estación avisa cada prueba hecha y no enviada.

| Método | Ruta | Para qué |
|---|---|---|
| POST | `/cp/api/descartes` | Para técnicos. Recibe `id` (GUID), `tid`, `sensor_id`, `inicio`, `fin`, `descartada`, `tipo`, `fase`, `resultado`, `simulada`, `n_puntos`, `error_max_pct`, `ronda_id`, `motivo` y `origen` (`tecnico`, `detenida` o `interrumpida`). El mismo id se acepta una sola vez: un repetido devuelve `nuevo:false`. Si la prueba ya se envió, responde 409. |
| GET | `/cp/api/descartes?tid=&sensor_id=&central=&hasta=&dias=` | Lista de descartes. `hasta` con `dias` da los N días anteriores a una fecha. |

  - En el tag se ven las «Pruebas descartadas en la Estación».
  - Al revisar una prueba se ven los descartes del mismo tag en los 30 días anteriores.
  - El tablero cuenta los descartes reales de los últimos 30 días.

## Pendiente
- Publicar el respaldo y los descartes en 5080. El esquema pasa a v4 (tabla `descartes`), así que antes hay que hacer un respaldo nativo. El portal de la Estación (5082) todavía no corre en producción.
