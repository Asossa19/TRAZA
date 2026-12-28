# Etiquetadora · plan (16-12-2026, actualizado el 28-12-2026)

Herramienta de la **Estación** (menú superior **Etiquetadora**) para diseñar etiquetas, guardar plantillas e imprimir la
etiqueta de un tag, de una selección de tags o de los tags de una ronda en impresoras Brady.

**Desde el 28-12-2026 vive solo en la Estación.** TRAZA ya no la tiene: ni menú, ni rutas `/api/etiquetas`, ni el esquema
`etiquetas` de GestorTags (se borró; respaldo `GestorTags_antes_quitar_etiquetas_20261228_1106.bak`). Motivo: TRAZA irá a
un servidor de TI sin impresora, y las impresoras están en las PC de los técnicos.

## Decisiones del usuario
- «Imprimir etiqueta» al terminar una prueba sigue igual para el técnico; más adelante será un **atajo** de la
  Etiquetadora que imprime directo con la plantilla «Verificación del sensor».
- Impresoras: hoy la Brady M511 (USB). Otros modelos Brady todavía no se saben: diseñar para varios y agregarlos después.
- Diseñador **libre** (lienzo con elementos que se arrastran y dimensionan).
- QR: solo texto, y lo que guarda se elige **en cada plantilla**.
- Listas de tags: selección con filtros (central, unidad, tipo, texto) y tags de una ronda (todos o solo aprobados).
- Logo de Coopelesca: opcional y solo en etiquetas grandes; en las pequeñas el diseñador avisa que no cabe.
- Cartuchos: además del M4-131-499 (12,7 × 25,4 mm), pendiente que el usuario confirme cuáles.

**Decisiones del 28-12-2026 (mudanza a la Estación):**
- **Plantillas:** 4 fijas (verificación del sensor, identificación del tag, cable y bornera, tag con código QR) que no se
  editan ni se borran, pero se pueden duplicar. Cada PC crea las suyas; se guardan en esa PC y cualquiera que la use las
  ve y las edita. No hay «quién la creó» ni «volver oficial».
- **Tags:** los que ya conoce la Estación, la mayor cantidad posible. Hoy son los 4631 activos de `/api/v1/tags` de TRAZA
  (los mismos que se ven en el Taller). Que la lista deje de depender del Taller queda para más adelante.
- Se pueden imprimir nombres escritos a mano.
- Se imprime **siempre el nombre actual** del tag.
- La lista se actualiza con el mismo botón **Sincronizar ahora** (no hay otro botón) y sola una vez al día; solo tags activos.
- **Datos de verificación:** se piden a TRAZA al imprimir; si TRAZA no responde, se usa la copia de la PC con un aviso
  amarillo «datos al …».
- **Sin historial de trazabilidad:** solo las últimas 50 impresiones, para reimprimir.

## Uso
**Imprimir:** elegir tags (uno, filtros, ronda o a mano) → plantilla → vista previa de cada etiqueta (editable) →
impresora y cantidad → imprime etiqueta por etiqueta, con aviso si falta cartucho o el tamaño no coincide.

**Diseñar:** lienzo en mm del tamaño real; elementos: texto fijo, campos del tag (nombre, TG-, descripción, central,
unidad, sensor, serie, fecha de verificación, vence, resultado), QR, código de barras, logo, líneas y marcos.
Fuente, tamaño, negrita, alineación, rotación (cable) y «achicar para que quepa».

**Últimas impresiones:** fecha, plantilla, cantidad de etiquetas e impresora; botón para reimprimir.

## Por dentro
- **Motor** (`Etiquetadora\MotorEtiquetas.cs` y `MotorElementos.cs`): dibuja cada etiqueta a la resolución de la impresora;
  la vista previa y la impresión salen del mismo dibujo. Impresión por la cola de Windows (`System.Drawing.Printing`).
- **Rutas** (`EtiquetadoraEstacion.cs`, `/api/etiquetadora/…`): plantillas, diseñador, tags, filtros, lista, datos,
  rondas (puente a TRAZA), impresoras, vista, imprimir, últimas y reimprimir.
- **Lista de tags** (`CatalogoTags.cs`): copia local en `datos\catalogo_tags.json`; se actualiza al arrancar, una vez al
  día y después de «Sincronizar ahora». Sin conexión se sigue buscando en la copia.
- **Datos de verificación:** de `/ct/api/tags` y `/cp/api/tags` de TRAZA, con las mismas reglas que antes (fecha y
  resultado solo de una prueba aprobada). Copia en `datos\etiquetas\verificacion.json`.
- **Plantillas de la PC:** `datos\etiquetas\plantillas.json` (ids desde 1001). **Últimas 50:** `datos\etiquetas\ultimas.json`.
- **Pantalla:** `wwwroot\etiquetadora.js`, `etiquetadora_ui.js` y `etiquetadora_disenador.js`.

## Fases
| Fase | Contenido |
|---|---|
| 1 | Motor, plantillas, 4 plantillas predefinidas, imprimir un tag (M511) · en producción |
| 2 | Varios tags (filtros y rondas), vista previa por etiqueta, reimpresión · en producción |
| 3 | Diseñador libre, plantillas personales, logo con aviso en etiquetas pequeñas, código de barras · en producción 21-12-2026 |
| — | **Mudanza a la Estación** (28-12-2026): lista de tags local, plantillas de la PC, últimas 50, se quita de TRAZA · en producción |
| 4 | El botón de la prueba pasa a ser atajo de la Etiquetadora (plantilla de verificación, directo) |
| 5 | Registro de modelos de impresora cuando llegue otra Brady; cartuchos confirmados |

## Pendiente
1. Prueba física con la M511: tamaño, nitidez, lectura del QR y del código de barras, reimpresión.
2. Fase 4, después de la prueba física.
3. Fase 5: falta saber qué otros modelos Brady y cartuchos se usarán.
4. Confirmar el tamaño mínimo de etiqueta para el logo (hoy 38 × 19 mm).
5. Que la lista de tags no dependa del Taller de nombres (hoy 4631; el Historian tiene 4960).
