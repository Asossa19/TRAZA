# Plan: los datos del sensor viven en el tag, y pruebas libres en la Estación

Acordado con el usuario el 28-12-2026. Abarca los dos bancos (temperatura · Gestor CT, presión · Gestor CP),
TRAZA (/ct, /cp y la ficha del tag) y la Estación. Regla de paridad: todo lo que cambia en un banco cambia en el otro.

## 1. La idea

Todo se trabaja **desde el tag**. El técnico busca el tag, ve los datos del sensor que tiene instalado y su historial,
completa lo que falte y hace la prueba. Los sensores dejan de ser objetos que se administran aparte:
no hay catálogo de sensores ni pestaña «Sensores».

Una **prueba libre** es una prueba hecha sin saber todavía a qué tag pertenece (como un examen médico de una persona
sin identificar). Queda guardada solo en la Estación del técnico; cuando sabe de qué tag es, la asocia y desde ahí
es una prueba normal de ese tag.

## 2. Antes y después

| Tema | Antes (hoy) | Después |
|---|---|---|
| Dónde están los datos del sensor | Tabla `sensores` (un registro por sensor) + tabla `instalaciones` (qué sensor está en qué tag) | En el **tag** (columnas propias) |
| Historial | Instalaciones abiertas y cerradas (hoy ninguna cerrada) | **Historial del tag**: cada cambio de datos con fecha, quién, motivo, datos antes y después |
| Registrar un sensor (temperatura) | Antes de probar, en «Sensores» o en la ficha del tag («Registrar sensor…») | En **Preparar**, desde el tag, como ya se hace en presión |
| Registrar un sensor (presión) | En Preparar, desde el tag | Igual |
| Corregir un dato o reemplazar el sensor | «Editar sensor» o «Es otro sensor (cambio)…» (dos caminos) | Una sola acción: **«Actualizar datos del sensor»** con motivo obligatorio (lista corta + comentario) |
| Tag sin sensor | Posible (retirar sin reemplazar) | No: el sensor se reemplaza en el momento |
| Misma marca y serie en dos tags | Prohibido por la base | **Sigue prohibido** (28-12: el usuario prefirió prohibirlo) |
| Pestaña «Sensores» | En la Estación, en /ct y en /cp | **Desaparece** en los tres |
| Patrones (754, 750P, sondas de referencia, pozo) | Catálogo propio | **Igual** (son equipos que se calibran) |
| Cada prueba | Apunta a un sensor (`sensor_id`) y guarda copia de sus datos (`sensor_json`) | Apunta solo al **tag**; sigue guardando la copia de los datos del día |
| Prueba libre de temperatura | Necesita un sensor ya registrado sin tag (hoy hay 0: no se puede) y se envía a TRAZA sin tag | Se escriben los datos en la prueba; **queda en la Estación** hasta asociarla |
| Prueba libre de presión | No existe | Igual que temperatura |
| Lista de pruebas libres | No existe | En la Estación: **«Pruebas libres sin asociar»** (no en TRAZA) |
| Corregir una prueba enviada (cambiar tag o datos) | Solo temperatura | **Los dos bancos** |
| Informes ya emitidos | Usan la copia de datos de cada prueba | **Sin cambio** |

## 3. Reglas acordadas

### Datos del sensor en el tag
1. Datos obligatorios: los mismos de hoy.
   - Temperatura (RTD): tipo, R0, número de hilos y clase IEC 60751.
   - Presión: transmisor → rango de placa y tolerancia; presostato → punto de disparo y tolerancia.
   - Marca, modelo y serie, opcionales (como desde el 30-11-2026).
2. Toda modificación de los datos queda en el historial del tag, sea corrección o reemplazo. Motivo obligatorio:
   «Corrección de un dato», «Se reemplazó el sensor» u «Otro», más comentario.
3. El tag nunca queda sin sensor: si se retira, se reemplaza en el momento.
4. Si la marca y la serie escritas ya figuran en otro tag: **no se permite** («Ese sensor figura en el tag X: actualice primero ese tag»).
   Los sensores sin serie no se comparan.

### Pruebas libres (solo en la Estación)
5. Se hacen sin tag, en los dos bancos, reales o de **práctica**. Se escriben los datos obligatorios del sensor y:
   - una **descripción obligatoria** para identificarla (p. ej. «Repuesto bodega CHDJ, caja 3»);
   - la **serie**, si el sensor la tiene;
   - la Estación le da un número propio: **PL-0001**, PL-0002…
6. Presión: se elige transmisor o presostato, datos de placa, puntos (plantilla de Gestor CP o a mano);
   la tarea en el 754 se llama `LIBRE-<número>`.
7. Quedan guardadas **solo en la PC del técnico** (cada técnico usa su propia PC). **No se envían a TRAZA** mientras no
   estén asociadas. Si la PC se daña antes de asociarlas, se pierden: aceptado.
8. Lista «Pruebas libres sin asociar» en la Estación (Mis pruebas).
9. Se pueden **eliminar** cuando el técnico quiera, con **doble confirmación**, solo mientras no estén asociadas y enviadas.
10. Se puede imprimir su **etiqueta** antes de asociarlas (número PL y fecha).

### Asociar una prueba libre a un tag (lo hace el técnico, en la Estación)
11. Al asociarla:
    - los datos del sensor de la prueba **pasan a ser los datos del sensor del tag**; el historial dice
      «Se instaló el sensor de la prueba libre PL-0001»;
    - la prueba pasa a ser una **prueba normal** de ese tag: se revisa, se envía a TRAZA y sigue el flujo de siempre.
      Para TRAZA y para el ingeniero no hay ninguna diferencia con una prueba normal.
12. Es una **prueba oficial**: cuenta para la ronda y, si se aprueba, es la «última aprobada» del tag.
    Una prueba libre de práctica, al asociarse, queda como prueba de práctica del tag (no cuenta para la ronda).
13. La ronda se decide por la **fecha en que se hizo la prueba**. Si ese día el tag no estaba en una ronda del técnico,
    queda «fuera de ronda» y pide el motivo (como hoy).
14. **La Estación no deja asociar** si la prueba libre es **más vieja** que la prueba más reciente que ya tiene el tag.
    Cuentan las pruebas reales no anuladas del tag: aprobadas, por aprobar, rechazadas y las que están en la Estación
    sin enviar. No cuentan las anuladas ni las de práctica.
    *(Confirmado por el usuario el 28-12-2026: las rechazadas cuentan.)*
    Mensaje: «No se puede asociar: la prueba libre es del 05-01 y el tag ya tiene una prueba del 10-01».
15. Asociar necesita **conexión con TRAZA** (para consultar las pruebas del tag). Sin conexión, avisa y no deja asociar.
16. Mientras no se haya enviado, la asociación se puede cambiar. Ya enviada, se usa la **corrección** (regla 17).

### Corrección de pruebas enviadas (paridad)
17. Presión recibe la misma corrección que ya tiene temperatura: cambiar el tag o los datos del sensor de una prueba
    enviada, sin medirla otra vez, con motivo. Lo medido y el original recibido (con su huella) nunca cambian:
    TRAZA guarda una revisión nueva; si la prueba ya estaba aprobada, la corrección espera al ingeniero.

### Lo que no cambia
- Patrones y sus certificados, rondas, aprobación, anulación, informes ya emitidos, etiquetas de pruebas aprobadas.
- El Taller de nombres y la API v1 (los datos que entregan se siguen leyendo de TRAZA).

## 4. Fases

### Fase 1 · Bases y TRAZA (los dos bancos a la vez)
- Esquema nuevo en GestorCT y GestorCP (versión siguiente de cada uno):
  - columnas del sensor en `tags`;
  - tabla `tag_sensor_historial` (tid, fecha, por, motivo, comentario, datos_antes_json, datos_despues_json);
  - `pruebas.sensor_id` deja de existir (los datos del día siguen en `sensor_json`);
  - se quitan `sensores` e `instalaciones` (y sus índices y claves).
- Migración: cada tag recibe los datos de su sensor instalado (CT 261 · CP 10; hoy no hay instalaciones cerradas ni
  sensores en más de un tag, así que es uno a uno). Las 26 pruebas reales (CT 17 · CP 9) conservan su copia de datos.
- TRAZA (/ct, /cp, ficha del tag, informes, API): leer y escribir los datos del sensor en el tag; historial del tag;
  quitar las páginas «Sensores»; API para «Actualizar datos del sensor» con motivo y bloqueo de serie repetida.
- Corrección de pruebas enviadas en presión (regla 17), igual que temperatura.
- **Seguridad de los datos reales:** respaldo de las dos bases antes de nada; ensayo completo en `GestorCT_prueba` y
  `GestorCP_prueba` con copia de las reales; comparación campo por campo (cada tag con los datos de su sensor; cada
  prueba con su copia, su huella y su resultado iguales); solo con la confirmación del usuario se aplica a las reales.

### Fase 2 · Estación: todo desde el tag
- Preparar (temperatura y presión): datos del sensor del tag, completar si faltan y «Actualizar datos del sensor»
  con motivo.
- Ficha del tag con datos actuales e historial.
- Quitar la pestaña «Sensores».

### Fase 3 · Estación: pruebas libres
- «Prueba libre (sensor sin tag)…» en Inicio y Mis pruebas: elegir banco, descripción, serie y datos obligatorios.
- Temperatura: el pozo prueba con esos datos. Presión: tarea `LIBRE-<número>` en el 754.
- Lista «Pruebas libres sin asociar», eliminar con doble confirmación, etiqueta con número PL.
- Asociar a un tag con las reglas 11 a 16; después, envío normal.

### Fase 4 · Pantallas de TRAZA
- /ct y /cp: ficha del tag con datos del sensor e historial; sin páginas de sensores.
- Corrección de presión visible para el ingeniero como la de temperatura.
- Documentación (README, LEEME de la Estación, este plan).

## 5. Pruebas de cada fase
- Fase 1: migración ensayada en `_prueba` y comparada; los informes de las 26 pruebas reales salen idénticos
  (mismos datos de sensor, resultado y huella); TRAZA arranca sin errores; API v1 igual.
- Fase 2: preparar en los dos bancos con un tag con datos y uno sin datos; actualizar datos con cada motivo;
  serie repetida en otro tag (debe bloquear).
- Fase 3: prueba libre de práctica en los dos bancos; eliminar; asociar a un tag permitido, a uno con prueba más
  reciente (debe bloquear) y sin conexión (debe avisar); envío a TRAZA de la asociada.
- Fase 4: recorrido en /ct y /cp; corrección de presión de punta a punta en `_prueba`.

## 6. Estado
- 28-12-2026: plan escrito; reglas 4 (serie repetida: prohibido) y 14 (rechazadas cuentan) confirmadas. Falta empezar la fase 1.
- 28-12-2026 (noche): fases 1 a 4 hechas y ensayadas en copias (GestorCT_ensayo_sensores, GestorCP_ensayo_sensores;
  TRAZA 5086, Estación 5087, pozo simulado 5999). Las pantallas de /ct y /cp (fase 4) se hicieron con la fase 1.
  Sin publicar y sin commit: se publican juntas después de que el usuario confirme la migración de las bases reales.
- 28-12-2026 19:13–19:17: EN PRODUCCIÓN. Respaldos GestorCT/GestorCP_antes_publicar_sensores_20261228_1913.bak;
  bases reales migradas (CT v10, CP v11); las 26 pruebas reales comparadas antes/después: iguales (en temperatura solo
  cambia sensor.modificado, la fecha del registro del sensor); TRAZA 5080, Estación 5081 y agente del pozo 5092 publicados.

## 7. Decisiones del 28-12-2026 (al empezar la fase 1)
- Sin acción «Retirar»: el sensor de un tag solo se actualiza (corrección o reemplazo), nunca se borra.
- **Las fases 1 y 2 se publican juntas** (TRAZA y Estación el mismo día): la Estación actual depende de la lista de
  sensores, del registro e instalación de sensores y manda el número de sensor con cada prueba.
- Corregir el **tag** de una prueba enviada funciona como asociar una prueba libre: los datos del sensor de la prueba
  pasan al tag nuevo (con historial) y no se permite si el tag nuevo ya tiene una prueba más reciente.
- Corregir los **datos del sensor** de una prueba enviada: se corrige la prueba y, solo si es la prueba más reciente
  del tag, también los datos del tag (con historial).
- Corrección aclarada: presión ya tiene, desde el 15-12, la corrección del **administrador** en /cp (tag de la misma
  ronda, marca/modelo/serie, observaciones, fotos). Se agrega la del **técnico desde la Estación** con revisión del
  ingeniero, como en temperatura.
- Se eliminan, sin uso (0 pruebas libres): «asociar prueba libre» de /ct y la marca «prueba previa a la instalación».
- Avisos de descarte: guardan la descripción del sensor, ya no su número.
- Respaldos previos: GestorCT_antes_sensores_en_tag_20261228_1731.bak y GestorCP_antes_sensores_en_tag_20261228_1731.bak.
