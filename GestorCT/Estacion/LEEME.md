# Gestor CT · Estación de prueba (Fluke 9143)

La Estación es la evolución del **Monitor del Pozo**, que sigue disponible sin cambios en `Proyectos\MonitorPozo`. Corre en cada PC que se conecta al pozo y trabaja junto con el **servidor del Gestor CT**; ver `..\LEEME.md`.

## Páginas (menú superior)

Todo lo que el técnico consulta está dentro de la Estación. No hace falta abrir el Gestor CT: aprobar, el calendario y los usuarios son tareas del ingeniero y viven solo en el servidor.

Regla de diseño: las pestañas con el **mismo nombre** en la Estación y en el Gestor CT hacen lo mismo (o casi), con los ajustes técnicos de cada una.

| Página | Para qué |
|---|---|
| **Inicio** | La ronda en curso de su central: avance, tags pendientes y probados, "Preparar el siguiente tag", y avisos de pruebas sin enviar o rechazadas |
| **Preparar prueba** (no está en el menú; se llega desde Inicio, Tags o Sensores) | **Ficha obligatoria del sensor** antes de probar (ver abajo) |
| **Prueba** | Franja con el tag, el sensor y la ficha (**← Inicio** para cambiar de tag). Pasos **1 Pozo → 2 Configurar e iniciar**, la gráfica en vivo y el informe final |
| **Tags** | Igual que en el Gestor CT: filtros **Central · Estado · Buscar** y la tabla de tags (sensor, última aprobada, vence, estado y próxima prueba). Por defecto filtra la **central de su ronda en curso** y agrega la columna **Ronda**; con "Todas" se consulta cualquier tag. Los tags se ven **por unidad, en pestañas** (U1, U2, Comunes; una a la vez, la elegida se recuerda por central); con "Todas" se listan todos, separados por central y unidad. En CHAZ, que tiene dos casas de máquinas, se separan CHAZ1 · U1, CHAZ2 · U1, CHAZ2 · U2 y CHAZ2 · Comunes. Igual en Inicio: cada pestaña muestra «U1 · realizadas/total», y pendientes, realizados y "Preparar el siguiente tag" son de la unidad elegida (la barra de avance es de toda la ronda). Un **buscador** en la ronda busca dentro de la unidad elegida (pestaña): tag, descripción, TG- o serie del sensor; varias palabras deben aparecer todas, en cualquier orden y por partes («CEG Metal» encuentra CHOCO2_U1_CEG_RH_TEMP_METAL); Esc lo borra. La unidad es la de la clasificación de TRAZA (desde el 28-11-2026) La ficha del tag tiene la última prueba (gráficas), el historial y "Preparar prueba" (fuera de ronda pide motivo) |
| **Mis pruebas** | Lo guardado en esta PC: envío, revisión del ingeniero, informe y descargas. Filtros: **Mostrar** (sin enviar, pendientes, rechazadas, enviadas y descartadas) y **Ronda** (cada ronda, «Fuera de ronda» por central y «Pruebas libres», con su cantidad) |
| **Sensores** | Tipos de sensor (agrupados), ficha de cada sensor, alta y edición |
| **Equipo** | Comunicación y metrología del pozo, **modo avanzado** (muestra el simulador), historial de sesiones, sesión y eventos, y **Calibración del pozo** (verificación del bloque, ver abajo) |

La prueba la ejecuta el motor, así que **cambiar de página no la interrumpe**. Mientras corre, una franja arriba avisa que hay una prueba en curso.

### Preparar prueba: la ficha del sensor (obligatoria)

Flujo: **Inicio / Tags → Preparar prueba → Prueba**. Sin ficha no hay trabajo y no se puede iniciar. Para cambiar de tag se vuelve a Inicio.

1. **Datos técnicos del sensor.** Vienen precargados y se revisan y corrigen; se guardan en el servidor (con bitácora).
   - La **serie** solo se edita si es **genérica (GEN-…)**: un sensor genérico no se puede probar hasta escribir sus datos reales.
   - Si el sensor físico es **otro**, se usa **"Es otro sensor (cambio)…"**: queda como cambio de sensor en el historial del tag.
2. **Inspección:** de **1 a 3 fotos** (archivo o cámara; con varias cámaras, por ejemplo la de la PC y una USB, se elige en la lista «Cámara» de la ventana y queda recordada; se reducen a 1600 px JPEG), **revisión visual** (vaina / funda, cabezal y borneras, cable y conexión: bien, con daño o no aplica), **observaciones** (botón "Sin observaciones"; si hay un daño hay que describirlo) y, si aplica, as-found / as-left.
3. **Confirmaciones:** la serie del sensor físico coincide y las dimensiones corresponden.

La lista "Falta para poder probar" se actualiza en vivo. Lo escrito queda como **borrador** en el navegador hasta guardar.
La ficha queda en el trabajo (se puede reusar si la prueba se repite) y viaja **dentro del JSON de la prueba**, con las fotos, cubierta por la huella SHA-256. El servidor la vuelve a validar (pruebas `formato: 2`), guarda las fotos en `fotos_prueba` y el informe muestra la sección **"Ficha del sensor"**.

### Calibración del pozo (Equipo → Calibración del pozo)

Verificación y caracterización del bloque del 9143 con la sonda de referencia (CH1), según Fluke 914X §7.5 y EURAMET cg-13. **No modifica las constantes del equipo:** solo las lee. El procedimiento escrito está en `..\PROCEDIMIENTO_Calibracion_Pozo.md`.

1. **Patrón:** la página busca en el servidor el certificado de la sonda que el 9143 tiene en CH1 (por su serie) y compara los coeficientes CVD cargados en el equipo con los del certificado. Sin certificado se puede medir, pero el informe es un **borrador** y no se envía.
2. **Constantes del 9143** (solo lectura): `TEMP 1–3`, `GRAD 1–3`, `REF1C0/REF1C100` y fechas.
3. **Asistente:** puntos subiendo y bajando, remojo, lecturas y gradiente (pide al operador subir y bajar la sonda, con aviso sonoro). Mientras corre, la consigna, el calentamiento, la conexión y las pruebas quedan bloqueados.
4. **Informe y envío:** desviación por punto, estabilidad, gradiente, histéresis, presupuesto de incertidumbre (k = 2) y conformidad. Se envía con huella SHA-256; el ingeniero lo aprueba en el Gestor CT (*Equipo*), que avisa el vencimiento (365 días).

El simulador tiene el escenario **"Pozo con errores"** y el procedimiento **"Práctica rápida"** para practicar.

### Carpetas por ronda (en esta PC)

Cada prueba se guarda (JSON + Excel) en una carpeta según su ronda. Desde el 24-11-2026:

| Carpeta | Qué pruebas |
|---|---|
| `datos\pruebas\<central>\<ronda>\` | Hechas en una ronda en curso asignada al técnico (por ejemplo `CHAZ\CHAZ 2026-S2\`) |
| `datos\pruebas\<central>\Fuera de ronda\` | Hechas fuera de ronda, con motivo |
| `datos\pruebas\Pruebas libres\` | Sensores sin tag |

- `registro.json` (el índice) se queda en `datos\pruebas`.
- Al iniciar, la Estación mueve a su carpeta las pruebas que estaban sueltas. Solo se mueven los archivos: el contenido y la huella SHA-256 no cambian.
- Estas carpetas son de la PC del técnico. El servidor guarda **sus propias** carpetas por ronda, solo con las pruebas que el ingeniero **aprueba** (ver `..\Servidor\LEEME.md`, *Archivo de informes*). No se mezclan.

### Descartar una prueba (nunca se borra)

Una prueba que no se va a enviar se **descarta** con **"Descartar…"**, desde la fila de "Mis pruebas" o desde el informe. Pide un **motivo obligatorio**: se elige un motivo rápido (práctica, sensor mal colocado, falla del pozo o de la conexión, se repetirá) y/o se escribe el detalle.

- La prueba **no se borra**: queda en la PC como *Descartada* (JSON y Excel) y se elimina sola a los 12 meses.
- "Mis pruebas" muestra por defecto **"Sin descartadas"**; las descartadas están en su filtro.
- El servidor recibe un **aviso del descarte** (tag, sensor, fechas, resultado, error máximo, motivo y origen: técnico, detenida o interrumpida). Si no hay conexión se reintenta solo.
- El ingeniero lo ve en el Gestor CT, en la ficha del tag (**"Pruebas no enviadas"**) y al revisar una prueba (**"Antes de esta prueba se descartaron N…"**, en los 30 días previos).

### Rondas y pruebas fuera de ronda

Para cada técnico, una ronda está "en curso" si no está cerrada, el día de hoy cae entre su inicio y su fin, y el técnico está asignado. Si la ronda no tiene técnicos asignados, vale para todos.

- Inicio y Tags muestran por defecto solo las centrales y los tags de sus rondas en curso.
- Para probar otro tag se usa **"Otro tag (fuera de ronda)…"**: "Preparar prueba" pide un **motivo obligatorio** y la prueba queda marcada como **fuera de ronda**, con ese motivo, en el informe y en el servidor.
- El **servidor valida** esta regla. Si una prueba guardada sin motivo resulta fuera de ronda al enviarla, la Estación pide el motivo antes de enviar.
- La **prueba libre** (sensor sin tag) siempre está permitida.

## Qué cambia respecto del Monitor del Pozo

- **"Preparar prueba"** reemplaza a "Sensor bajo prueba":
  - El técnico elige el **tag** en Inicio o Tags (vienen del servidor) y completa la ficha del sensor instalado.
  - Si el tag no tiene sensor, o le faltan datos, **no se puede iniciar**. Se registran en la misma página y quedan en el servidor.
  - **Prueba libre:** es un sensor sin tag. Al terminar, la prueba se puede asociar a un tag.
  - **Momento:** *as-found* o *as-left* (opcional).
  - El sensor del servidor define la conversión del CH2: R0, hilos, R de cable y clase objetivo. Los perfiles locales (`sensores.json`) ya no se usan para las pruebas.
- **Tipos de prueba** que se registran:
  - multipunto (escalones o lista);
  - punto único (una lista con un solo punto);
  - histéresis (ida y vuelta).

  La rampa continua quedó fuera, porque no es un tipo de prueba registrable.
- **Al terminar**, la prueba se guarda en `datos\pruebas\` (`AAAAMMDD_HHMMSS_<tag>_<id>.json` más el `.xlsx`) como **"Sin enviar"**, y se abre el **informe**, que es el mismo formato del servidor (`..\Comun\informe.js`). Debajo del informe, el técnico:
  1. escribe sus **observaciones** (opcional);
  2. elige **Enviar al servidor**, **Descartar** o **Descargar PDF / Excel**;
  3. puede pulsar **🏷 Imprimir etiqueta** apenas termina la prueba (sin esperar el envío ni la aprobación) o después, desde el Registro, para reimprimirla. Ver *Impresora de etiquetas*.

  Estados del envío:
  - **Sin enviar:** el técnico todavía no decidió. No sale nada de la PC. El encabezado avisa "N sin enviar" y el botón **Revisar y enviar** de la tabla reabre el informe.
  - **✔ Enviada:** el acuse del servidor trae la misma huella SHA-256 y los mismos conteos. Las observaciones viajan dentro de la prueba (campo `notas`) y quedan selladas por la huella.
  - **⏳ Pendiente:** se decidió enviar pero no llegó. Se reintenta sola cada 2 min; también se puede reintentar a mano y descargar el informe.
  - **✖ Rechazada por el servidor:** el servidor dio el motivo.
  - **Descartada:** no se envía. Queda en la PC por trazabilidad.
- Las pruebas locales ya recibidas o descartadas se borran a los **12 meses** (`Servidor:ConservarDias`). Las sin enviar y las pendientes nunca se borran.
- La página habla solo con esta PC. La Estación llama al servidor (`/api/ct/*`) con la **cuenta de Windows** de quien la usa, así que no hay contraseñas.

## Configuración (`appsettings.json`, sección `Servidor`)

| Clave | Para qué |
|---|---|
| `Url` | Dirección del servidor del Gestor CT (por ahora `http://localhost:5082`) |
| `UsuarioDesarrollo` | Solo si el servidor está en modo Desarrollo en esta misma PC: cuenta con la que se presenta |
| `ReintentoMin` | Cada cuántos minutos se reintentan las pruebas pendientes (2) |
| `ConservarDias` | Días que se guardan las pruebas ya recibidas en esta PC (365) |

## Impresora de etiquetas (opcional): Brady M511

- **Qué imprime por defecto** (etiqueta de 25,4 × 12,7 mm, con el texto a lo largo):
  - el **nombre del tag**, en negrita (si es largo, va en dos líneas, cortado en «_», «-» o espacio);
  - «Verificado el:»;
  - la **fecha de la prueba** (dd/mm/aaaa). Si se imprime apenas termina la prueba, es la de hoy; si se reimprime después, conserva la fecha real de la verificación.
- **Se puede editar antes de imprimir**: el diálogo tiene las tres líneas editables, con vista previa en vivo (la dibuja la Estación, así que lo que se ve es lo que sale). Los cambios valen solo para esa impresión.
  - Atajos de la línea 1: nombre del tag, ID (TG-…), nombre + ID y serie del sensor.
  - Atajos de la línea 2: «Verificado el:», «Calibrado el:», «Probado el:», «Instalado el:» o sin texto.
  - Atajos de la línea 3: fecha de la prueba, hoy (si es otro día) o sin fecha.
  - Opción de marco, copias (1 a 5) y **↺ Restablecer**. Si una línea queda vacía, las otras usan su espacio.
  - Si el texto es tan largo que sale con letra de menos de 5 pt, el diálogo lo avisa.
- Las pruebas libres (sin tag) llevan «Prueba libre» y la serie del sensor. Las simuladas dicen «SIMULADA» junto a la fecha. Las descartadas o incompletas no llevan etiqueta.
- **Cartucho:** la impresora lee el chip del cartucho y el controlador informa su **código** y su **tamaño**. La Estación los usa en cada etiqueta, así que con otro cartucho no hay que configurar nada.
  - El diálogo muestra el cartucho puesto. Si está en el catálogo, muestra su número de parte y descripción; si no, «Cartucho … no registrado».
  - **Catálogo**:
    - `cartuchos.json`, en el repositorio, para toda la Estación;
    - `datos\cartuchos_locales.json`, para los cartuchos registrados en esa PC desde el diálogo con «Registrar este cartucho».
    - Cada entrada tiene `codigo` (el que informa la impresora), `parte`, `descripcion`, `diseno`, `marco` y `altoImprimibleMm` (solo para las autolaminables: la parte blanca que se imprime).
  - **Diseños:**
    - **Compacto** (el probado en 12,7 × 25,4 mm);
    - **Ajustar al área** (llena cualquier tamaño; en etiquetas cuadradas el tag puede ir en tres líneas);
    - **Una línea** (mangas termocontraíbles y cintas angostas);
    - **Automático**: el del catálogo o, si no, según la forma (alto < 8 mm → una línea; ≈ 2 : 1 y ≤ 14 mm → compacto; si no → ajustar). En el diálogo se puede cambiar para una impresión.
  - `/api/etiqueta/vista.png` acepta `simAncho`, `simAlto` (mm) y `simCodigo` para ver cómo quedaría en otro cartucho sin tenerlo puesto.
  - Sin un cartucho distinto no se ha comprobado que el controlador cambie el código. Hay que verificarlo la primera vez que se cambie.
- La imprime la Estación en la cola de Windows, **sin diálogo** (`Etiquetas.cs`). No toca el pozo ni el COM. El diálogo muestra una vista previa al tamaño real.
- **Instalación, una vez por PC:**
  1. Desconectar la impresora.
  2. Ejecutar `powershell -ExecutionPolicy Bypass -File instalar_impresora.ps1` y aceptar el aviso de administrador (UAC).
     - El script descarga el controlador oficial de Brady y verifica que esté firmado por Brady Corporation. Después lo instala con `pnputil`, sin el asistente de Brady.
     - Con `-Origen <zip o carpeta>` usa un archivo ya descargado. Con `-SoloVerificar`, solo revisa el controlador.
  3. Conectar la impresora por USB-C y encenderla. Windows crea la impresora **«M511»** y reconoce el tamaño del cartucho.
- `iniciar.ps1` avisa si falta el controlador. La Estación funciona igual sin la impresora.
- Configuración en `appsettings.json` → `Etiqueta`:

| Clave | Para qué |
|---|---|
| `Impresora` | Nombre de la impresora en Windows (`M511`) |
| `MaxCopias` | Máximo de copias por impresión (5) |

- Cartucho probado: **M4-131-499** (B-499, tela de nailon, 12,7 × 25,4 mm, 180 etiquetas; de −40 a 90 °C).

---

*Lo que sigue es la documentación del Monitor del Pozo, que sigue siendo válida para el control del 9143.*

Aplicación local para **monitorear, controlar y caracterizar** el pozo seco Fluke 9143 desde la PC. Hace lo siguiente:

- muestra una gráfica en tiempo real;
- calcula estadística e incertidumbre;
- hace barridos por escalones;
- registra cada sesión en CSV.

Usa la misma arquitectura que el Gestor de Tags: **ASP.NET Core (.NET 10, minimal API)**, una página web servida en `localhost` y un `iniciar.ps1`.

## Requisitos

- .NET 10 (SDK para compilar).
- Paquete NuGet `System.IO.Ports` 10.0.0.
- Conexión física: PC (USB) → adaptador USB-RS232 (FTDI) → cable serie → puerto RS-232 del 9143.
  - Configuración probada: **COM6, 9600 bps, 8N1, sin control de flujo, terminador CR+LF**.
  - Respuesta del equipo: `FLUKE,9143,C41481,1.36/1.35`.

## Uso

```powershell
powershell -File iniciar.ps1
```

Después, abrir http://localhost:5081. El servidor escucha **solo en esta PC**.

### Distribución de la pantalla

- **Banda superior** con tres secciones:
  - **Prueba:** los puntos, el modo y el registro. *Más opciones* agrupa la estabilidad, la espera al sensor, el timeout y la acción final.
  - **Pozo:** la fuente (equipo o simulador), conectar, ⚙ configuración, la consigna y el calentamiento.
  - **Sensor:** el perfil del sensor bajo prueba y ⚙ perfiles.
- **Al iniciar una prueba**, la banda se contrae sola a una **barra de estado**:
  - la grada y la fase, el tiempo transcurrido y el tiempo restante estimado;
  - el estado del pozo y el sensor;
  - el botón **Detener**.
- Con **▾ Ver configuración** se abre la banda en **solo lectura**: durante la prueba no se puede cambiar nada.
- Al terminar la prueba, la banda se vuelve a abrir. Sin prueba también se puede contraer a mano, y la preferencia se recuerda.
- **Debajo**:
  - la **gráfica** a la izquierda, que ocupa el alto visible;
  - el **panel en vivo** a la derecha: los KPIs, las gradas de la prueba (error ± U y clase de cada una) y, plegables, el detalle del sensor y del pozo.
- **Más abajo**: la tabla completa de resultados, y la sesión y los eventos.
- En pantallas de menos de 1100 px, el panel en vivo pasa debajo de la gráfica.

### Pasos

1. **Pozo:** elegir la fuente y conectar, fijar la consigna y encender o apagar el calentamiento.
   - Cada orden se **confirma leyendo el equipo**: `SOUR:SPO?` y `OUTP:STAT?`.
   - El indicador **Pozo** del encabezado abre la banda y lleva a la consigna.
2. **⚙ del Pozo:**
   - la parte técnica de la fuente: el puerto serie, o el modelo y las fallas del simulador;
   - **Medición y metrología:** exactitud, resolución, factor k, U de la referencia CH1, periodo de muestreo, ventana estadística y límites de consigna. Estos datos valen para todas las pruebas.
3. **Sensor** y **Prueba**: ver las secciones siguientes.

## Sensores bajo prueba (perfiles)

En la sección **Sensor** de la banda superior se elige el sensor conectado en CH2. Con **⚙** se administran los perfiles: crear, duplicar, eliminar y *Guardar y usar en la prueba*. Los perfiles se guardan en `datos\sensores.json`.

| Campo | Efecto |
|---|---|
| Nombre, n.º de serie o tag, notas | Aparecen en el informe, en la franja de prueba en curso y en el CSV de resultados (línea `# Sensor`). |
| Tipo: Pt100 o Pt1000 | Curva IEC 60751 (α = 0,00385) con R0 = 100 Ω o 1000 Ω. Con Pt1000 la temperatura se calcula siempre desde la resistencia `SENS2`, porque el 9143 convierte como PT_A385 de 100 Ω. |
| Conexión: 2, 3 o 4 hilos | Define cómo medir la R de cable. A 4 hilos no se corrige. |
| R de cable a restar (Ω) | Se resta de `SENS2` antes de convertir. Junto al campo se muestran los °C equivalentes. |
| Clase objetivo: AA, A, B o C | El informe final dice si la prueba **CUMPLE** o **NO CUMPLE** esa clase, según la peor grada. |

El sensor y las reglas no se pueden cambiar durante una prueba: la interfaz los bloquea y el servidor rechaza el cambio. Cada prueba guarda el perfil con el que se hizo.

## Pruebas por escalones

- **Escalones lineales** (inicio, fin, paso) o **lista de puntos** (`50; 75; 100`). Se puede activar *ida y vuelta* para ver histéresis.
- Los criterios de estabilidad están en la sección *Estabilidad* de la pestaña y se guardan al cambiar el campo:
  - el p‑p del bloque y su duración;
  - la banda ± del error del sensor.
- En cada punto, la aplicación:
  1. fija la consigna;
  2. espera la estabilidad, según el criterio elegido:
     - *equipo*: el indicador `SOUR:STAB:TEST?`;
     - *propio*: pico a pico ≤ criterio durante el *tiempo estable*;
     - *ambos* (recomendado);
  3. registra durante el **tiempo de registro**;
  4. calcula la estadística del punto.
- **Timeout por punto:** si el pozo no se estabiliza a tiempo, el barrido se detiene con error.
- **Al terminar:** mantener la consigna, apagar el calentamiento o ir a una consigna final.
- Resultados en la tabla, exportables a CSV. Se guardan solos en `datos\barridos\`.

## Rampa continua (sin escalones)

Modo **Rampa continua** en la sección *Prueba*:

1. El pozo va al inicio y espera estabilidad.
2. La aplicación programa la velocidad en el equipo (`SOUR:RATE`, en °C/min) y fija la consigna final. **El propio 9143 mueve la consigna de forma lineal.**
3. Cada vez que el bloque cruza un múltiplo de *Registrar cada (°C)*, guarda un corte con la estadística de los últimos *Ventana por corte (s)*.
4. Al terminar, o si se detiene o falla, **restaura `SOUR:RATE` al valor que tenía** (200 °C/min en este equipo, que equivale a sin límite).

La gráfica dibuja la **rampa ideal** para compararla con la temperatura real. Si la velocidad medida supera mucho la programada, la aplicación muestra un aviso.

## Sensor bajo prueba (canales CH1 y CH2)

Este 9143 tiene electrónica de proceso. La aplicación la detecta al conectar con `CALC2:DATA?`.

| Canal | Lectura | Uso |
|---|---|---|
| CH1 | `CALC1:DATA?` (°C), conversión `CVD`, serie de la sonda en `CALC1:CONV:SNUM?` | Termómetro de referencia |
| CH2 | `CALC2:DATA?` (°C) y `SENS2:DATA?` (Ω), conversión `PT_A385` | PT100 bajo prueba |

- **Error del PT100:** media de las diferencias simultáneas CH2 − CH1.
- **Incertidumbre:** u_c = √(u_A² + (U_ref/2)² + u_res²). U_ref se toma del certificado de la referencia (ajuste *U referencia CH1*, 0,05 °C por defecto).
- **Clases IEC 60751:**
  - AA: ±(0,10 + 0,0017·|t|)
  - A: ±(0,15 + 0,002·|t|)
  - B: ±(0,30 + 0,005·|t|)
  - C: ±(0,60 + 0,010·|t|)
- **Comparación de resistencia:** la aplicación compara la R medida con la R esperada de un Pt100 a la temperatura de la referencia. Una diferencia de unos +0,4 a 1 Ω, casi constante, suele indicar **resistencia de los cables**: conexión a 2 hilos, o a 3 hilos mal compensada.
- En el CSV de sesión se agregan las columnas `ref_C`, `uut_C` y `uut_ohm`. En los resultados del barrido, la media de la referencia, el error, s, U y la clase.

## Panel del pozo (fuente, conexión y control)

El indicador **Pozo**, arriba a la derecha, muestra:
- una luz verde cuando el calentamiento está encendido;
- la marca **SIM** cuando la fuente es el simulador;
- la consigna y la estabilidad.

El control está en la sección **Pozo** de la banda superior:
- **Fuente:**
  - elegir *Equipo 9143* o *Simulador* (no se puede cambiar con una fuente conectada);
  - **Conectar** o **Iniciar simulación**, y **Desconectar** o **Detener**; detener la simulación pide dos confirmaciones;
  - **⚙**, que abre el modal de configuración técnica: puerto serie del equipo, o el modelo y las fallas del simulador.
- **Control:**
  - consigna y **Aplicar**;
  - interruptor de calentamiento: encender pide doble clic, apagar es inmediato.

## Simulador (trabajar sin el equipo)

Para usarlo, en el menú del pozo elegir *Simulador* y presionar **Iniciar simulación**. Los parámetros se cambian en **⚙**. Aparecen el panel **Simulador** (con borde morado) y una franja **MODO SIMULADO** fija en la parte superior. Los archivos de esas sesiones llevan el sufijo `_sim`.

El simulador responde **los mismos comandos SCPI** que el 9143. Falla igual que el equipo: un comando desconocido no responde (timeout) y el error queda en la cola de `SYST:ERR?`.

| Grupo | Parámetros |
|---|---|
| Tiempo | **Aceleración térmica**: ×1 a ×60. Por ejemplo, a ×10 una grada de unos 7 min tarda unos 40 s. La rampa `SOUR:RATE` y el muestreo siguen en tiempo real. |
| Pozo | Ambiente, calentamiento máximo (°C/min), enfriamiento natural (°C/min por cada °C sobre el ambiente), ruido |
| Referencia CH1 | Offset, pérdida por inmersión (% de T − ambiente), τ, ruido |
| PT100 CH2 | R0, desviación de α (%), **R de cable sin compensar** (3 hilos), τ, histéresis, inmersión, ruido |
| Fallas | PT100 abierto (lectura fuera de rango) y sin comunicación (timeouts) |

**Escenarios disponibles:**
- **Como el equipo real (16/11):** cable de 0,88 Ω y referencia con 2,5 % de pérdida por inmersión. Reproduce lo medido a 100 °C: CH1 98,08, CH2 102,38 °C y 139,41 Ω.
- **Ideal.**
- **PT100 clase A**, **clase B** y **fuera de clase.**
- **Personalizado.**

**Error esperado:** el panel muestra el error CH2 − CH1 que el modelo predice en estado estable a 50, 100 y 150 °C. Sirve para comprobar que la aplicación mide lo que corresponde.

La configuración se guarda en `datos\simulador.json`. **Reiniciar a ambiente** vuelve el pozo simulado a la temperatura ambiente, con el calentamiento apagado, y abre una sesión nueva.

## PT100 a 3 hilos: corrección por resistencia del cable

La entrada CH2 es de 4 hilos. Un sensor de 3 hilos se conecta con un puente, y la resistencia de **un** cable queda sin compensar. Cada 0,385 Ω suma ≈ 1 °C.

- Se mide con multímetro la resistencia entre los dos cables del mismo color, que equivale a 2 × R_cable.
- La **mitad** de ese valor va en el perfil del sensor: *Prueba → ⚙ → R de cable a restar (Ω)*.
- A 2 hilos se usa la resistencia **total** de ambos conductores.
- La aplicación calcula R_corr = R_medida − R_cable y obtiene t con la inversa de IEC 60751:
  t = (−A + √(A² − 4B(1 − R/R0))) / 2B.
- El CSV guarda también la temperatura sin corregir que da el equipo, en la columna `uut_equipo_C`.

## Gradas: estabilización del sensor y Δt de asentamiento

- Con *Esperar también al sensor* activado, cada grada espera dos cosas antes de registrar:
  1. que el bloque esté estable;
  2. que el **error CH2 − CH1** se mantenga dentro de ±*Criterio sensor* durante el *tiempo estable*. Mientras tanto, la fase se muestra como "Esperando sensor".
- Al cerrar cada grada se calcula el **Δt de asentamiento**: el tiempo desde el cambio de consigna hasta que la señal entra y ya no sale de ±banda alrededor de su valor final.
  - Para el **bloque**, la banda es ±criterio p-p.
  - Para el **error del sensor**, la banda es ±criterio del sensor.
  - En la gráfica de error se marca con un triángulo verde.
- **Resumen general** (en el informe final):
  - error medio, error máximo y error RMS;
  - ajuste lineal e = a + b·t;
  - histéresis (misma consigna medida subiendo y bajando);
  - U máxima;
  - Δt medio y máximo;
  - la peor clase IEC 60751.

## Fin de prueba, imagen e informe

- **Aviso de prueba en curso:**
  - una franja naranja fija bajo la barra, con la grada actual, la fase, el tiempo transcurrido y un botón *Detener*;
  - el título de la pestaña empieza con ●.
- **Al terminar** (o al detenerse o fallar):
  - suena un aviso y se abre un **informe** con el resumen, la imagen de las gráficas y la tabla por grada;
  - el informe se exporta con **Exportar PDF** (imprimir → "Guardar como PDF"), y también se puede copiar la imagen o bajar el CSV;
  - *Probar aviso* habilita el audio del navegador: los navegadores solo dejan sonar una página con la que el usuario ya interactuó.
- **Copiar imagen / PNG:** copia o descarga una sola imagen con todas las gráficas visibles. Incluye encabezado con el equipo y la fecha.
- **Ventana de la gráfica:** 2, 5, 10, 15, 20, 25, 30 o 45 min, 1 h, 2 h, todo, o *Personalizada* en minutos.
- **Panel izquierdo anclado:** queda fijo y tiene su propio scroll.

## Cálculos (por ventana o por punto de barrido)

| Magnitud | Cálculo |
|---|---|
| Media x̄, desviación estándar s | Sobre las n lecturas, con s de n − 1 |
| Error | x̄ − consigna, en °C y en % |
| Incertidumbre tipo A | u_A = s / √n |
| Pico a pico | máx − mín (estabilidad) |
| Deriva | Pendiente por mínimos cuadrados (°C/min) |
| Velocidad | Pendiente de los últimos 30 s (°C/min) |
| u exactitud del equipo | a / √3, rectangular (a = ±0,2 °C por defecto, especificación de pantalla del 9143) |
| u resolución | r / (2√3) |
| u estabilidad | (p-p / 2) / √3 |
| u combinada | √(u_A² + u_eq² + u_res² + u_est²) |
| U expandida | k · u_c (k = 2 por defecto) |
| Cumple | \|error\| ≤ exactitud |

> La incertidumbre es una **estimación sobre la indicación del propio 9143**. Para una calibración formal hace falta un termómetro de referencia trazable y el presupuesto de incertidumbre completo (uniformidad axial y radial, carga, histéresis, etc.).

## Seguridad

- Límites de consigna de la aplicación (30–200 °C por defecto, configurables hasta 350 °C). Además, la aplicación rechaza cualquier consigna por encima del **corte por software del equipo**, que lee al conectar (365 °C en este equipo).
- La consola no permite comandos de escritura.
- Encender el calentamiento, cambiar la consigna e iniciar un barrido piden **confirmación**.
- El puerto serie lo usa una sola aplicación a la vez. Hay que cerrar el Monitor antes de usar otro programa en COM6.

## Archivos

| Ruta | Contenido |
|---|---|
| `datos\sesiones\sesion_AAAAMMDD_HHMMSS.csv` | Todas las muestras de cada sesión (registro automático) |
| `datos\barridos\barrido_AAAAMMDD_HHMMSS.csv` | Resultados por punto de cada barrido |
| `datos\sensores.json` | Perfiles de sensor bajo prueba y cuál está activo |
| `appsettings.json`, sección `Pozo` | Valores por defecto: puerto, velocidad, muestreo, metrología, límites |

## API local

| Método | Ruta | Uso |
|---|---|---|
| GET | `/api/estado`, `/api/puertos`, `/api/muestras`, `/api/estadistica` | Estado, puertos, historial y estadística |
| GET | `/api/stream` | Tiempo real (Server-Sent Events: `muestra`, `estado`, `aviso`) |
| POST | `/api/conectar`, `/api/desconectar`, `/api/ajustes` | Conexión y ajustes |
| POST | `/api/consigna`, `/api/calentamiento` | Control, con verificación |
| POST | `/api/barrido/iniciar`, `/api/barrido/detener` | Iniciar y detener pruebas |
| GET/POST | `/api/sensores` | Perfiles de sensor y sensor activo (rechazado durante una prueba) |
| POST | `/api/comando` | Consola SCPI, solo consultas |
| GET | `/api/sesion.csv`, `/api/barrido/resultados.csv` | Exportación |

## Comandos SCPI usados (Technical Guide 914X, capítulo 6)

`*IDN?`, `*CLS`, `SOUR:SENS:DATA?` (temperatura del bloque), `SOUR:SPO` y `SOUR:SPO?` (consigna), `OUTP:STAT` y `OUTP:STAT?` (calentamiento), `OUTP1:DATA?` (% de calentamiento), `SOUR:STAB:TEST?` (estable), `SOUR:PROT:SCUT:LEV?` y `SOUR:PROT:HCUT?` (cortes), `SYST:ERR?`.
