# Pruebas predictivas a interruptores · contexto del feature

Rama: `feature/interruptores` (creada el 29-12-2026 desde `main` en `deee553`).
Estado: **análisis**. No hay código todavía. Falta la reunión con quienes hacen las pruebas
(preguntas en `docs/interruptores/preguntas_reunion.html`).

## 1. Objetivo
Tener una **base de datos propia** de las pruebas predictivas a interruptores (después, transformadores) y una
herramienta para ingresarlas rápido en la próxima ronda, evaluarlas contra límites y consultarlas.

- **No se envía nada al Historian.** El correo original dice «ingresar al historiador», pero el usuario decidió
  (29-12-2026) que es una base de datos aparte. No proponer escritura en HISTORIAN03.
- Primero interruptores; transformadores después, con la misma estructura.

## 2. Información disponible (es toda la que hay)
| Fuente | Dónde | Qué tiene |
|---|---|---|
| Correo de presentación | (en la conversación) | Se inicia con interruptores; el Excel lo armó Andrés; el PDF lo genera el equipo Egil de Megger |
| `Datos predictivos interruptores.xlsx` | `Downloads\` y `OneDrive - Coopelesca R. L\Attachments\` | 4 hojas (ver §4) |
| `Informe generado por equipo de pruebas a interruptores-Egil.pdf` | mismas carpetas | Informe de una prueba (Choco 1, Q0, serie 3AH5-00035514, 26-06-2026) |
| Manual de usuario y hoja técnica del EGIL200 (Megger) | `docs/interruptores/referencias/` (solo local: ignorada en git por los derechos de Megger) | Manual CM036625AE V01a (2022) y hoja técnica EGIL200_DS_en_V05 (2024), descargados el 29-12-2026; enlaces en §5.1 |

## 3. Decisiones tomadas (29-12-2026, respuestas del usuario)
1. **Un técnico sube los datos y un ingeniero (administrador) los aprueba.** Igual que en /ct y /cp.
2. Consultan **técnicos e ingenieros**.
3. **El técnico carga el PDF** del Egil al sistema; el sistema **guarda el PDF** como respaldo (original, sin cambios).
4. **Siempre hay red**: los datos se cargan después, en la oficina. → No hace falta trabajar sin conexión.
5. **El PDF es la fuente principal.** No se sabe si el Egil exporta datos o tiene red.
6. Se guardan los **datos de placa como campos y también las fotos**.
7. Va con el **mismo calendario de rondas** de TRAZA.
8. **El sistema da el criterio** (Aceptable / Cuestionable / Inaceptable) y **el ingeniero aprueba o no**.
9. El histórico del Excel (52 pruebas) **se carga después**, cuando el sistema esté hecho.
10. Hay **muchos PDF** de rondas pasadas: deben quedar archivados con cada prueba.
11. Salidas: **las tres** (ficha del interruptor con tendencias, tablero por central/ronda e informe por ronda).
12. Formato oficial del informe: **no se sabe** (preguntar).

Propuesta (no confirmada todavía): el módulo va en **TRAZA** (no en la Estación), porque no hay un instrumento
conectado a la PC como el 754 o el pozo; basta subir un PDF desde cualquier PC con red. La Estación solo entraría
si un día el Egil exporta datos por cable o se necesita trabajar sin conexión (hoy no: decisión 4).

## 4. El Excel actual
**Hoja «Pruebas»** (filas 4 a 55 = 52 pruebas, 2025 y 2026; ~30 interruptores en 9 centrales: Choco 1, 2 y 3,
Cubujuquí, La Esperanza, Platanar, Aguas Zarcas sitio 1 y sitio 2, Doña Julia). Columnas:
- A–E datos del equipo: marca, tipo, N.º serie, ubicación actual, cantidad de operaciones.
- F–H cronología: central, año, fecha de prueba (número de serie de Excel: 46072 = 19-02-2026).
- I nombre del informe (p. ej. `UE.I.CU.02`, `EEA-ON-DI-SD-F-004(1)`).
- J–Y modos de operación, por fase A/B/C en ms + una tensión: cierre (J–M), apertura (N–Q), disparo (R–U),
  cierre-apertura (V–Y).
- Z–AB resistencia de contactos estática A/B/C (µΩ).
- AC–AD corriente del motor: pico y carga (A). AE tiempo de carga del resorte (s).
- AF–AK aislamiento a 1 min (GΩ): A-masa, A-B, B-masa, B-C, C-masa, C-A.
- AL temperatura ambiente (°C), AM humedad relativa (%), AN notas.

**Hoja «Límites de evaluación»**: por central + marca + tipo, para tiempo de cierre, apertura, cierre-apertura,
resistencia de contactos, corriente pico y de carga del motor y tiempo de carga del resorte. Cada uno con
«límite aceptable» (fabricante; a veces rango «65 - 95», a veces un valor o «< 100») y tres bandas:
aceptable para seguimiento (< 5 %), cuestionable (≥ 5 %), inaceptable (≥ 10 %).

**Hoja «Criterios de evaluación»**:
| Estado | Desviación | Acción |
|---|---|---|
| Aceptable | Dentro del fabricante o < 5 % | Operación normal; próxima prueba según el ciclo |
| Cuestionable | 5 % a 10 %, o cerca del límite de discrepancia de polos | Alerta; más monitoreo o mantenimiento preventivo pronto |
| Inaceptable | > 10 % o fuera de la discrepancia de polos (1/6 o 1/4 de ciclo) | Rechazado; sale de servicio para revisión |

**Hoja «Datos de placa»**: 28 fotos de placas agrupadas por central (p. ej. Schneider SF1-T2,
S2-2018-W22-2-0001, 36 kV, 25 kA, 1250 A, bobinas 24 Vdc, motor 120 Vac, secuencia O-3mn-CO-3mn-CO).

### Observaciones de calidad (para revisar con Andrés; no corregir sin confirmar)
- Choco 1 (fila 46): los valores coinciden con el PDF, pero la fecha del Excel es 19-02-2026 y la del PDF 26-06-2026.
- La «tensión mínima» del Excel (12 V; 24,1 V) coincide con la «tensión de control» del Egil (`C contr. V`, `O contr. V`).
- Aislamiento con unidades mezcladas: Platanar QFP1 1360 (2025) y 1,36 (2026).
- Platanar 52G1 (filas 20 y 28): 2025 y 2026 con valores idénticos (¿copiados?).
- Límites: signo invertido en Platanar VD4/R («≥28.5 - ≥63»); sin límites para NW20 H1, Areva y aislamiento;
  nombres distintos entre hojas (VD4 / VD4/R; Merlin Gerin SF1 / Schneider SF1).
- El 1VC1AF00042564 pasó de 52G1 a 52G2 y quedó de repuesto: los interruptores **se mueven** de posición.
- Tendencia real: C4 SAUX (La Esperanza) resistencia 137/636/396 → 517/795/749 µΩ en un año.

## 5. El PDF del Egil (Megger EGIL200, serie 2500503, «EGIL200 CM-21371»)
Es texto (no escaneado): se puede leer con un lector de PDF. Páginas:
1. **Test report**: fecha, hora, Test ID (`PREDICTIVO`), tipo (`RUTINA`), operador, referencia (`06-2026`),
   contador de operaciones (`1089`); umbrales de evaluación; **Breaker info**: ID 1–4 (libres: fecha, hora,
   `Q0`, `CH CHOCO 1`), serie del interruptor, interruptores por fase, mecanismo común, fases, unidades.
2. **Tmpo Cie** (cierre): parámetros por número y fase A/B/C, p. ej. `1 Close time` A/B/C, `10 Diff A-B-C`,
   `60 Bounce t`, `268/272` auxiliar a, `270/274` auxiliar b, `404 C contr. V`, `53 Pk current`, `453 V ini`,
   `455 V drop`, `520–525` bobina (I/t buffer, pico, t Bcon, t End). + gráfica.
3. **Tmpo Ape** (apertura): `4 Open time` A/B/C, `11 Diff A-B-C`, auxiliares, `405 O contr. V`, `54 Pk current`,
   `454/456`, `530–535`. + gráfica.
4. **Tmpo CA** (cierre-apertura): `74 Close time`, `47 Cls df ABC`, `62 Cls bounce`, `7 CO time`, `48 Opn df ABC`,
   `79 Open time`. + gráfica.
5. **Motor Cie**: `503 t Motor` (s), `502 I Motor Pk` (A), `504 P Motor Pk` (W). + gráfica.
6. **R-estático**: `400 Resistance` A/B/C (µΩ), `401 Delta V` (mV), `402 Current` (A), `625/626` (%).

El PDF **no trae**: aislamiento, temperatura, humedad, disparo (no aparece en el ejemplo), corriente de carga
del motor, notas. Esos datos se completarían a mano en la pantalla de revisión.
Los nombres de los ensayos (`Tmpo Cie`, `Tmpo Ape`…) y los ID 1–4 parecen configurables en el equipo:
si se estandarizan (central y posición siempre en el mismo ID), el lector identifica el interruptor solo.

### 5.1 Lo que dicen el manual y la hoja técnica (`docs/interruptores/referencias/`)
- **Enlaces de descarga** (la carpeta `referencias/` no se versiona; si falta, bajar de aquí):
  - Manual de usuario: https://static.helpjuice.com/helpjuice_production/uploads/upload/image/18888/4105094/1716940133994-Egil200_UG_en.pdf
    → guardar como `EGIL200_manual_usuario_CM036625AE_V01a_2022.pdf`
  - Hoja técnica: https://static.helpjuice.com/helpjuice_production/uploads/upload/image/18888/4103316/1716905952736-EGIL200_DS_en.pdf
    → guardar como `EGIL200_hoja_tecnica_DS_en_V05_2024.pdf`
  - Página del producto: https://megger.com/en/products/egil200-circuit-breaker-analyser
- **Modelo:** «CM-21371» es el número de pedido: `CM-2[cámaras/fase][canales analógicos][kit][impresora]`
  → **EGIL213** (1 cámara por fase, 3 canales analógicos) **con impresora**; el kit «7» no figura en la hoja V05
  (solo 0, 8 y 9). Confirmar con la etiqueta o la pantalla «About». Calibración recomendada: anual (manual §4.2).
- **Salidas del equipo:** PDF a USB FAT32 (§12.2); **archivo .zip por interruptor con todo su historial**,
  exportable/importable por USB (§12.3–12.5; flujo recomendado: un .zip por interruptor en almacenamiento
  central); **XML solo con la licencia Plus** (CM-8020X; el Standard CM-8010X trae PDF, respaldo del archivo
  del interruptor y plantillas); programa de PC **EGIL200 Viewer** (CM-8200X) incluido en la memoria USB.
  RJ45 y USB B «para conectar a una PC», pero el manual no documenta control remoto ni descarga por red.
- **Identificación:** Breaker ID 1–4 + número de serie (editables, pestaña Metadata); Test info = operador y
  fecha. El equipo guarda la lista de interruptores (1,4 GB ≈ 6000 mediciones) y permite clonar y plantillas.
- **Mediciones:** tiempos, bobinas, tensión de estación, movimiento, motor, tensión mínima de operación.
  **Resistencia estática en modo manual** (se mide con otro equipo y se teclea; automática solo con SDRM).
  **No mide aislamiento.** Interfaz disponible en español.
- **Implicación:** si el .zip o el XML traen los datos estructurados, leer eso es más confiable que el PDF;
  el PDF queda como respaldo y para el histórico. Preguntas nuevas para la reunión: modo de trabajo (archivo
  por interruptor o prueba rápida), traer un .zip de muestra, licencias (¿Plus?), ¿Viewer instalado?,
  ¿resistencia tecleada?, ¿histórico aún en la memoria del equipo?, última calibración del Egil
  (preguntas 7–11 de la presentación; las demás se corrieron: antes 7–32, ahora 12–37).

## 6. Estructura propuesta (diagrama acordado en la conversación)
Campo (Egil → PDF; aislamiento, temp./humedad, notas a mano) → **ingreso web**: cargar PDF(s) → lector extrae
valores → pantalla de revisión + datos faltantes → guardar (PDF original archivado con huella) → **base propia**
(interruptores por serie, posiciones con historial, pruebas y valores, límites por marca/tipo) → **evaluación
automática** (contra fabricante y contra la prueba anterior) → **aprobación del ingeniero** → salidas: ficha del
interruptor con tendencias, tablero por central/ronda, informe de la ronda, aviso por correo si es inaceptable.

## 7. Pendiente
- Reunión con quienes hacen las pruebas: preguntas en `docs/interruptores/preguntas_reunion.html`.
- Después: escribir el plan por fases (como `docs/PLAN_SENSORES_EN_TAG.md`) y acordarlo antes de programar.
- Reglas de siempre: español, no commit/push sin orden, datos reales intocables, paridad cuando aplique.
