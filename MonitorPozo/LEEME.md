# Monitor del Pozo · Fluke 9143 Field Metrology Well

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
