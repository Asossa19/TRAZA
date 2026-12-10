# TRAZA Estación · Agente del pozo (Fluke 9143)

Proceso aparte con el **motor de la Estación de temperatura**. Es la etapa **R1** de la fase 5 del plan (2026-12-09), en la que se reescribe la Estación de temperatura dentro del portal TRAZA Estación.

- **El motor es el mismo:** `Motor.cs` y `PozoCalibracion.cs` se trasladaron de `GestorCT\Estacion` (commit `261a819`) **sin cambiar las fórmulas**. Abarcan la comunicación RS-232/SCPI, el muestreo, la estabilidad, la estadística, las pruebas por escalones, el simulador y la calibración del propio pozo. `Motor.cs` es idéntico línea por línea a la sección «Modelos» del `Program.cs` anterior. Los pocos cambios en los demás archivos llevan la marca `[agente]`.
- **Solo local:** escucha en `http://127.0.0.1:5092`. Rechaza otro `Host` (421) y todo POST sin la cabecera `X-Traza-Estacion` (403). Así ninguna página web puede operar el pozo desde el navegador.
- **No habla con el servidor:** el portal arma el trabajo con TRAZA (tag, sensor y ficha) y se lo entrega. El portal también trae el patrón para la calibración del pozo y envía las pruebas a `/ct`.
- **Independiente:** si el portal o el agente del 754 se reinician, la prueba del pozo en curso sigue.
- **x64**, sin librerías de Fluke. Necesita el paquete `System.IO.Ports`.

## Bandeja de pruebas cerradas (`datos\cerradas`)

Al terminar una prueba, el agente arma el JSON **«formato 2»**, el mismo que recibe Gestor CT. Usa el código de `Registro.PruebaTerminada` de la Estación anterior (`Documento.cs`) y lo guarda en disco con su huella SHA-256 **antes de avisar a nadie**.
- El portal la recoge con `GET /api/cerradas/{id}`. Luego la registra en su carpeta de ronda y confirma con `POST /api/cerradas/{id}/entregada {hash}`. Si la huella no coincide, la respuesta es 409.
- Nunca se borra nada: las entregadas quedan marcadas (`?todas=true` las lista).
- Una prueba detenida o interrumpida viene marcada con `origenDescarte` y `motivoDescarte`, para que el portal la registre como descartada, igual que antes.
- `version_estacion` de las pruebas pasa de `1.0.0` (Estación anterior) a `2.0.0` (este agente).

## API

Lo que ya hacía la Estación anterior conserva las mismas rutas y el mismo formato:
- `estado`, `puertos`, `conectar` y `desconectar`;
- `ajustes`, `consigna`, `calentamiento` y `comando` (solo consultas SCPI);
- `muestras`, `estadistica`, `sesion/nueva`, `sesion.csv` y `sesiones`;
- `simulador`;
- `sensores`;
- `barrido/iniciar`, `barrido/detener` y `barrido/resultados.csv`;
- `calibracion`: `plan`, `iniciar`, `detener`, `confirmar` y `constantes`;
- `trabajo/fotos/{n}`, `trabajo/quitar` y `stream` (SSE).

Lo nuevo:

| Método | Ruta | Qué hace |
|---|---|---|
| GET | `/api/info` | Versión, equipo, carpeta de datos y si el proceso es de 64 bits |
| POST | `/api/trabajo` | `{ trabajo, fotos[] }`: el trabajo armado por el portal, con las fotos de la ficha en base64. Se rechaza si una foto no coincide con su huella y tamaño |
| GET | `/api/cerradas[?todas=true]` | Pruebas de la bandeja, pendientes de entregar (o todas) |
| GET | `/api/cerradas/{id}` | El JSON exacto de la prueba (se verifica la huella antes de entregarlo) |
| POST | `/api/cerradas/{id}/entregada` | `{ hash }`: el portal la registró |
| GET | `/api/calibracion/{id}` | El paquete de la calibración del pozo, tal como se guardó |
| POST | `/api/calibracion/{id}/evaluado` | `{ patron }`: evaluación con el patrón que el portal trajo del servidor. Es la misma evaluación de antes |
| POST | `/api/calibracion/{id}/acuse` · `/error` | Resultado del envío que hizo el portal |

El stream SSE agrega el evento `cerradas`.

## Prueba de regresión (`regresion.ps1`)

Compara el JSON de una prueba hecha con la Estación anterior y el de la misma prueba hecha con el agente: mismo trabajo y misma configuración, corridas a la vez en el simulador.
- **Estructura:** tiene que ser idéntica (campos, orden y tipos).
- **Campos descriptivos:** iguales. Son el sensor, la config, la ficha con sus fotos y el equipo.
- **Números:** dentro del ruido del simulador. Este tiene ruido aleatorio, así que nunca salen idénticos.

**Resultado del 09-12-2026** (escenario `claseA` a ×60, puntos 40 → 60 → 40 °C con registro de 20 s):
- estructura: 220 rutas iguales;
- descriptivos: iguales;
- veredicto: «cumple» en los 3 puntos de las dos;
- diferencias de 0,0013 a 0,0033 °C.

La **calibración del pozo** se comparó con la práctica rápida (escenario `pozo`, 33 y 100 °C con gradiente):
- estructura: 145 rutas iguales;
- conformidad: «conforme» en las dos;
- desviaciones distintas en 0,011 °C o menos.

También se probó:
- se rechaza una foto alterada;
- la prueba sigue en la bandeja después de reiniciar el agente;
- se rechaza una entrega con huella equivocada (409);
- la guardia de Host y de la cabecera funciona.

## Desarrollo

`appsettings.json` arranca **simulado** (`Pozo:Simulado = true`) y con datos en `datos\`, que no se sube a git. En desarrollo nunca abre el COM6 del pozo real, que es el de la Estación de producción (5081).
- Producción, en la etapa R6: `Pozo__Simulado=false` y `Pozo__Datos` en una carpeta fija, desde la tarea programada.
- `iniciar.ps1` lo arranca en primer plano.

## Pendiente (fase 5)
- **R2:** banco Temperatura en el portal: preparar con la ficha y las fotos, la prueba con la gráfica en vivo y el informe; envío a `/ct`, descartes y etiqueta.
- **R3:** lo común (Inicio con los dos bancos, Tags, Mis pruebas, Sensores y Equipos) y dos trabajos activos a la vez.
- **R4:** migrar los datos de `Proyectos\GestorCT\Estacion\datos` (copia con verificación de huellas; el original queda intacto).
- **R5:** validación en paralelo.
- **R6:** corte: el portal pasa a 5081 y el agente del pozo a 5092.
