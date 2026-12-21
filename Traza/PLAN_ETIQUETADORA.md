# Etiquetadora · plan (16-12-2026)

Herramienta de TRAZA, con entrada propia en el menú superior de la Estación, para diseñar etiquetas, guardar plantillas
oficiales y personales, e imprimir la etiqueta de un tag, de una selección de tags o de los tags de una ronda en impresoras Brady.

## Decisiones del usuario
- Vive en TRAZA **y** en la Estación (se usará más en la Estación).
- «Imprimir etiqueta» al terminar una prueba sigue igual para el técnico, pero es un **atajo** de la Etiquetadora:
  imprime directo con la plantilla «Verificación del sensor».
- Impresoras: hoy la Brady M511 (USB). Otros modelos Brady todavía no se saben: diseñar para varios y agregarlos después.
- Plantillas predefinidas: verificación del sensor, identificación del tag, cables y borneras, con código QR.
- Diseñador **libre** (lienzo con elementos que se arrastran y dimensionan).
- Plantillas: oficiales (todos) y **personales** de cada usuario; un administrador puede volver oficial una personal.
- QR: lo que guarda se elige **en cada plantilla** (texto del tag, TG-, enlace a TRAZA o combinación de campos).
- Listas de tags: selección con filtros (central, unidad, tipo, texto) y tags de una ronda (todos o solo aprobados).
- Logo de Coopelesca: opcional y solo en etiquetas grandes; en las pequeñas el diseñador avisa que no cabe.
- Historial con **reimpresión** de etiquetas ya impresas.
- Cartuchos: además del M4-131-499 (12,7 × 25,4 mm), pendiente que el usuario confirme cuáles.

## Uso
**Imprimir:** elegir tags (uno, filtros o ronda) → plantilla → vista previa de cada etiqueta (editable) → impresora y
cantidad → imprime etiqueta por etiqueta, con aviso si falta cartucho o el tamaño no coincide.

**Diseñar:** lienzo en mm del tamaño real; elementos: texto fijo, campos del tag (nombre, TG-, descripción, central,
unidad, sensor, serie, fecha de verificación, vence, resultado), QR, código de barras, logo, líneas y marcos.
Fuente, tamaño, negrita, alineación, rotación (cable) y «achicar para que quepa».

## Por dentro
- **Un solo motor de etiquetas** (biblioteca compartida por TRAZA y la Estación) que dibuja cada etiqueta a la resolución
  de la impresora: vista previa e impresión salen del mismo dibujo.
- **Plantillas en TRAZA** (base propia de la herramienta en GestorTags); la Estación guarda copia para imprimir aunque
  TRAZA no responda.
- **Impresoras:** las Brady con controlador de Windows (M511, BMP21, M611) por el mismo método que ya usa la M511
  (`System.Drawing.Printing`); el tamaño del cartucho lo informa la impresora. Cada modelo se registra (nombre, DPI,
  tamaños). La i7500 tendría su kit .NET oficial como otro tipo de controlador.
- **Historial:** quién, qué, cuándo, plantilla, impresora; permite reimprimir.
- Las impresoras están conectadas por USB a esta PC, donde corren TRAZA y la Estación.

## Fases
| Fase | Contenido |
|---|---|
| 1 | Motor, base de plantillas, 4 plantillas predefinidas, imprimir un tag desde TRAZA y la Estación (M511) |
| 2 | Varios tags (filtros y rondas), vista previa por etiqueta, historial con reimpresión |
| 3 | Diseñador libre, plantillas personales, logo con aviso en etiquetas pequeñas · código de barras · el historial guarda el diseño usado (en producción 21-12-2026) |
| 4 | El botón de la prueba pasa a ser atajo de la Etiquetadora (plantilla de verificación, directo) |
| 5 | Registro de modelos de impresora cuando llegue otra Brady; cartuchos confirmados |

## Pendiente (en pausa desde el 21-12-2026)
1. Prueba física con la M511: tamaño, nitidez, lectura del QR y del código de barras, reimpresión.
2. Fase 4, después de la prueba física.
3. Fase 5: falta saber qué otros modelos Brady y cartuchos se usarán.
4. Confirmar el tamaño mínimo de etiqueta para el logo (hoy 38 × 19 mm).

**Cambio del 21-12-2026:** se imprime y reimprime solo desde la Estación. TRAZA irá en un servidor de TI, sin impresora; ahí quedan el diseñador y el historial.
