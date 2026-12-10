# TRAZA Estación · Agente del Fluke 754

Proceso aparte que maneja el calibrador documentador **Fluke 754** con su librería `dpclnk3.dll`. Es la fase 1 del plan de verificación de presión (2026-12-04).

- **32 bits:** `dpclnk3.dll` es x86. El agente se compila `win-x86` y usa el .NET 10 de 32 bits de `C:\Program Files (x86)\dotnet`.
- **Solo local:** escucha en `http://127.0.0.1:5091`. Lo usará el portal «TRAZA Estación» (banco Presión).
- **Una operación a la vez:** si está ocupado responde 409. Nunca reintenta ni repite operaciones por su cuenta.
- **Librería:** se carga desde la instalación de DPCTrack2 (`Agente754:CarpetaDll`). El usuario confirmó el 2026-12-06 que se puede usar.

## API

| Método | Ruta | Qué hace | ¿Escribe en el 754? |
|---|---|---|---|
| GET | `/api/estado` | Proceso de 32 bits, DLL presente, puerto, si está ocupado, último instrumento y último error. | No |
| POST | `/api/identificar` | Comando `id`: modelo, serie y firmware. | No |
| POST | `/api/subir` | Sube toda la memoria: tareas y resultados con todas sus cubetas válidas. Si hay resultados, los respalda. | No |
| POST | `/api/bajar` | Arma tareas de transmisor o presostato. Con `simular: true` solo las arma en la PC; con `simular: false` las baja. | **Sí**, con `simular: false` |
| GET | `/api/respaldos` | Lista los respaldos guardados en `datos\respaldos`. | No |
| GET | `/api/mapa/{nombre}` | Diagnóstico: valores válidos de un mapa de la librería (por ejemplo `loop`). Solo lee la memoria de la PC; requiere una subida previa. | No |

### Bajar tareas
- **Respaldo primero:** antes de armar o bajar, sube y **respalda** la memoria del 754 en `datos\respaldos\<serie>_<fecha>_<motivo>\`. Ahí quedan `memoria.json` y el volcado crudo `MEM3dump`.
- **Se borran los resultados:** la bajada reescribe toda la memoria de tareas y la librería termina con `mc r`, que **borra los resultados**. Si el 754 tiene resultados, se rechaza salvo que venga `aceptarBorrarResultados: true`. Eso se manda solo después de enviar esos resultados a TRAZA.
- **Tareas existentes:** se conservan, porque se suben y se vuelven a bajar. Si una tarea nueva tiene el mismo nombre (`G1-<TAG>`), se rechaza. La librería no tiene función para borrar una tarea; se borra desde el menú de memoria del 754.
- **Verificación:** después de bajar, vuelve a subir y comprueba que las tareas quedaron en el 754.

Ejemplo (`simular: true` no escribe en el 754):
```json
{
  "simular": true,
  "tareas": [
    { "tipo": "transmisor", "tag": "PRUEBA-PT-25", "serie": "PT01", "rangoMin": 0, "rangoMax": 25, "toleranciaPct": 0.25, "alimentarLazo": true },
    { "tipo": "presostato", "tag": "PRUEBA-PS-10", "serie": "PS01", "puntoDisparo": 10, "tolerancia": 0.5, "bandaMuertaMin": 0.5, "bandaMuertaMax": 2, "sube": true, "normalCerrado": true }
  ]
}
```
- **Transmisor:**
  - 4–20 mA, presión en bar.
  - `puntos` va en fracción del rango y en el orden de la prueba. Por defecto: 0, 0.25, 0.5, 0.75, 1, 0.75, 0.5, 0.25, 0.
  - Receta de DPCTrack2, verificada byte a byte el 2026-12-04, salvo `loop`. Con `alimentarLazo: true` va en «Enabled 24V» (o 28 con `voltajeLazo: "28"`) y la medición sin amortiguar, como una tarea de DPCTrack2 con «Fuente de alimentación de bucle 24 V», que sí mantiene el LOOP (10-12-2026). La clave es la plantilla de calibración: con lazo, MEM3instrCalTemplate va con 1,0,0,1,8,1 (la de DPCTrack2); con 1,2,2,1,2,1 el 754 apaga el LOOP al abrir la tarea aunque `loop` diga «Enabled 24V» (probado el 10-12-2026). `plantillaCal` permite cambiarla. Las simulaciones vuelcan lo armado en `respaldo\armado`. El mapa `loop` acepta Disabled, Enabled 24V y Enabled 28V; se leyó con `/api/mapa/loop` el 2026-12-06.
- **Presostato:** receta de PRUEBA-PS-01: un límite, disparo y reposición, banda muerta mínima y máxima.

## Detalles de la librería (probados con el 7096011 el 2026-12-06)
- **Textos en UTF-8:** la DLL entrega UTF-8 («Calibración», flechas en los nombres de las estrategias). Los buffers se pasan como `byte[]` y se decodifican en UTF-8.
- **No leer un grupo nuevo después de `MEM3dump`:** hacerlo provoca una violación de acceso, que tumba el proceso. Por eso, en `/api/bajar`, después del respaldo se vuelve a subir la memoria limpia y recién entonces se arman las tareas.
- **Nombre de los grupos recién armados:** `MEM3groupDir` no lo devuelve (repite uno viejo). El agente informa el nombre armado.
- **Estrategias de fábrica:** el 754 trae 9: 3, 5 y 11 puntos, subiendo, bajando o subiendo y bajando. La de 5 puntos que sube y baja es igual a nuestra plantilla por defecto.
- **Tipo de cada átomo:** está en `a9`. 1407 = datos de la tarea, 1401 = estado de ajuste, 1409 = estrategia, 1405 = calibración (transmisor), 1415 = prueba de interruptor (presostato).

## Lectura de resultados
El agente lee los resultados igual que DPCTrack2: para cada átomo del resultado, `STA3restore` y luego todas las listas de cubetas (`root`, `swt`, …) con su valor y su unidad. Además entrega `MEM3instrTagInfo` y, en presostatos, `MEM3switchTestResultInfo`.

Los resultados de transmisor (`MEM3instrCalResult*`) se interpretan después de la prueba física de PRUEBA-PT-AD (fase 0). Por ahora van completos en crudo.

## Iniciar
```powershell
powershell -File TrazaEstacion\Agente754\iniciar.ps1
```
Pendiente: crear la tarea programada `\TRAZA\TRAZA · Agente 754`, como la Estación.

## Quitar tareas (10-12-2026)
`POST /api/quitar` con `{ "nombres": [...], "serie": "7096011", "simular": false, "aceptarBorrarResultados": false }`. La serie es obligatoria: si hay otro 754 conectado no se toca. Hace lo mismo que «Reemplazar» (respaldo `antes-de-quitar`, volcado, `FiltrarVolcado`, `MEM3restore`) y baja la memoria completa; con `simular` (por defecto) solo prueba el filtro en la PC.

## Nombre de la tarea y limpiar el 754 (10-12-2026, tarde)
- El nombre de la tarea es el que manda el Portal, **sin «G1-»**: el tag desde la unidad, sin la central (`CHOCO2_U2_PRESION_ENTRADA_TURBINA` → `U2_PRESION_ENTRADA_TURBINA`). Una tarea vieja `G1-<mismo nombre>` cuenta como repetida al «Reemplazar».
- `POST /api/quitar` sin `nombres`: borra solo los resultados (vuelve a bajar las mismas tareas). Con `"todas": true`: quita además todas las tareas (queda el grupo 0). La Estación lo usa en Equipos → «Borrar pruebas del 754…», con doble confirmación (diálogo + escribir BORRAR) y la serie del 754.
