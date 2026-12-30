# TRAZA Estación · portal (fase 3)

Página local del técnico en **http://localhost:5081** (solo esta PC; hasta el corte R6 del 09-12 estuvo en la 5082). Es la fase 3 del plan de verificación de presión (2026-12-04): «TRAZA Estación» = portal + agentes.

- **Común:** rondas, tags, ficha con fotos, bandeja de envío con huella SHA-256 (*Mis pruebas*), **Etiquetadora** (Brady M511) y *Equipos*.
- **Banco Presión:** el Fluke 754, a través de su agente (`..\Agente754`, http://127.0.0.1:5091, proceso x86 aparte).
- **Temperatura:** sigue en la Estación de 5081 (`GestorCT\Estacion`). Pasa a este portal en la fase 5, sin prueba del pozo en curso.
- Habla con TRAZA (módulo `/cp`) con la **cuenta de Windows** de quien usa la PC. No usa contraseñas ni base de datos propia: guarda archivos en `datos\`.

## Iniciar
```powershell
powershell -File TrazaEstacion\Portal\iniciar.ps1               # contra TRAZA de producción (Traza:Url = http://localhost:5080)
powershell -File TrazaEstacion\Portal\iniciar.ps1 -Desarrollo   # contra TRAZA de desarrollo (5070, X-Usuario-Dev)
powershell -File TrazaEstacion\Agente754\iniciar.ps1            # agente del 754 (aparte; el portal funciona sin él)
```

## Diseño
- Usa el mismo sistema de diseño que el portal TRAZA (`Traza/web/app/traza.css`): los mismos colores y la misma barra superior, con el menú de la Estación, el estado del 754, el botón de tema y el menú de usuario.
- Tema claro y oscuro: se guarda en `traza-tema`, la misma clave que el portal. Si no hay nada guardado, sigue el tema del sistema.
- Logo: `wwwroot/img/estacion.svg`. Es la marca de TRAZA con el último nodo convertido en un manómetro (el banco de prueba). También sirve de ícono de la pestaña.

## Páginas
| Página | Para qué |
|---|---|
| **Inicio** | Mis rondas en curso con sus **KPIs** (tags, probados, aprobados, por aprobar, faltan, días restantes) y el avance por banco; las próximas y las de otros técnicos. Avisos de pruebas sin enviar, pendientes o rechazadas. Clic en una ronda: se abre en «Mis pruebas». |
| **Mis pruebas** | (Desde el 09-12-2026, segunda opción del menú.) **Por ronda**, como el Inicio: rondas en curso, rondas pasadas (cerradas) y un grupo aparte con lo fuera de ronda, libre o de práctica. «Todas en una lista…» (`#/pruebas/lista`) tiene los filtros por banco y estado, la **revisión en TRAZA** («Rechazadas por el ingeniero», «Repetir la prueba») y **Corregir…** para las enviadas (temperatura y, desde el 28-12-2026, presión). Arriba, **Pruebas libres sin asociar** (ver «Sensores en el tag y pruebas libres»). |
| **Ronda** (dentro de Mis pruebas, `#/pruebas/ronda/<id>/presion\|temperatura`) | Una pestaña por banco: los tags de la ronda, por unidad y con buscador, con su estado en ella y «Preparar» (si la ronda no está cerrada), y debajo **las pruebas de esta PC en esa ronda**. «Preparar otro tag…» de cada banco abre aquí su ronda en curso (con varias, «Mis pruebas» para elegir). |
| **Tags** | Cualquier tag (al entrar aparece la lista completa; la central y el buscador filtran). Si no está en una de sus rondas en curso, la prueba queda **fuera de ronda** y pide el motivo. Desde el 09-12-2026 ningún botón lleva aquí: queda para otro uso. |
| **Preparar** | Configuración que da Gestor CP (rango de placa, tolerancia, puntos, fases), ronda o fuera de ronda, **ficha** (observaciones y de 1 a 3 fotos, reducidas a 1600 px), patrones y modo práctica. Crea el **trabajo**. |
| **Banco Presión** | Trabajos preparados (se marcan y se **cargan al 754**), los que están en el 754, la **lectura de resultados** del 754 y los terminados. El botón de cada fila dice lo que falta (registrar, «Revisar y enviar», «Registrar As-left»). **El trabajo se termina solo** cuando TRAZA recibe su última prueba: la de verificación, o en un sensor ajustable la As-left (o la As-found si cumple). Si la revisión técnica la rechaza, se prepara un trabajo nuevo (desde el 28-12-2026). |
| **Trabajo** | Registrar el resultado: fase (as-found / as-left si el sensor es ajustable), resultado del 754 o captura manual, tabla de puntos con el cálculo en vivo, o disparo y reposición del presostato. |
| **Prueba** | Revisión, observaciones, **Enviar a TRAZA**, reintentar, **Descartar** (con motivo) y **etiqueta**. |
| **Equipos** | Agente del 754 (estado, identificar, respaldos), patrones de Gestor CP, **pozo 9143** (desde R3), impresora de etiquetas (con etiqueta libre) y conexión con TRAZA. |

## Flujo del banco Presión
1. **Preparar** el tag: ficha y ronda. Se valida en TRAZA:
   - el tag está listo (sensor con rango o punto de disparo);
   - la ronda está en curso, incluye el tag y el técnico está asignado (o no tiene técnicos);
   - los patrones elegidos están vigentes.
   - No puede haber dos trabajos abiertos para el mismo tag.
2. **Cargar al 754** (hasta 20 tareas por vez). El agente respalda la memoria y baja las tareas `G1-<tag>`.
   - Si el tag no cabe en 32 caracteres, la tarea se llama `G1-<TG-…>`.
   - Si el 754 tiene resultados, el agente se niega. El portal muestra cuáles ya quedaron en una prueba de esta PC y cuáles no.
   - Para seguir, el técnico confirma que se borren (quedan respaldados en `Agente754\datos\respaldos`).
3. **Probar en el 754.** El 754 alimenta el lazo de 24 V.
4. **Leer resultados del 754.** El portal guarda la lectura (`datos\presion\ultima_lectura_754.json`) y asocia cada resultado a su trabajo por el nombre de la tarea o el tag.
   - **Presostato:** disparo y reposición se leen solos (`swtTrip1`, `swtReset1`).
   - **Transmisor:** por ahora los puntos se escriben a mano, mirando el resultado en el 754. El lector automático llega con la fase 0 (prueba física de PT-AD).
   - El resultado crudo del 754 viaja completo en `resultado_754`.
5. **Registrar** la prueba. Se guarda en esta PC (JSON + Excel) como «sin enviar». Un resultado del 754 se registra una sola vez.
6. **Revisar y enviar** a `/cp/api/pruebas`.
   - Las observaciones van en `notas` y la huella se recalcula.
   - Queda «Enviada» solo si el acuse trae la misma huella y el mismo número de puntos.
   - Si no hay conexión, queda pendiente y se reintenta cada 2 min.
7. **Terminar** el trabajo, o **anularlo** con motivo.

**Práctica (simulada):** no se escribe en el 754. Si el agente responde, arma las tareas solo en la PC para validar los datos. «Llenar con valores simulados» genera lecturas. TRAZA la recibe como *simulada*, y las simuladas no se aprueban salvo `PermitirAprobarSimuladas`.

## Banco Temperatura (fase 5, desde R2 · 09-12-2026)
El pozo Fluke 9143 lo maneja su agente (`..\AgentePozo`, 127.0.0.1:5092, proceso aparte). **La prueba la ejecuta el agente**: cambiar de página, cerrar el navegador o reiniciar el portal no la corta. Por eso puede correr a la vez que una prueba del banco Presión (cada instrumento tiene su puerto COM y su proceso).
- **Páginas** (`wwwroot\temperatura.js`): `#/temperatura` (pozo, tag y sensor, configurar e iniciar, gráfica en vivo, gradas, mis rondas de temperatura), `#/temperatura/ronda/<id>`, `#/temperatura/tags`, `#/temperatura/preparar/<tid>` y `#/temperatura/preparar/libre` (**prueba libre**: sensor sin tag). En la barra superior, el punto «Pozo» y, durante una prueba, una franja visible en todas las páginas.
- **Preparar** (`BancoTemperatura.Preparar`): las mismas reglas que la Estación anterior (`ServidorCT.ArmarTrabajo` y `ValidarFicha`): solo RTD con R0, hilos y clase; el sensor debe ser el instalado en el tag; fuera de ronda exige motivo; ficha obligatoria (revisión de vaina, cabezal y cable; observaciones; de 1 a 3 fotos; dimensiones y serie confirmadas; si el sensor se cambió). El portal entrega el trabajo al agente con las fotos en base64 y su huella.
- **Gráfica en vivo**: canvas propio (sin librerías), alimentado por el stream del agente que el portal reenvía (`/api/pozo/stream`). Bloque, consigna, referencia CH1, sensor CH2 y el error CH2 − CH1 con la banda de tolerancia de la clase.
- **Recolector**: cada 5 s (y al aviso «cerradas» del stream) mira la bandeja del agente. Cada prueba terminada se copia a «Mis pruebas» con **los mismos bytes y la misma huella**, y recién entonces se le confirma al agente (`/entregada`). Si el portal está apagado, la prueba espera en el agente.
- Una prueba **detenida** o interrumpida con al menos un punto llega ya **descartada** (origen `detenida`, `error`…) y TRAZA recibe el aviso en `/ct/api/descartes`, con el mismo formato que la Estación anterior. Sin puntos registrados no se guarda nada (igual que antes).
- **Envío** a `/ct/api/pruebas` («formato 2»). Queda «Enviada» solo si el acuse trae la misma huella, el mismo número de puntos y el mismo número de muestras.
- **Informe**: el mismo `GestorCT\Comun\informe.js` de la Estación anterior y del portal TRAZA (se copia a `comun\` al compilar). El **Excel** es `GestorCT\Comun\InformeExcel.cs`.
- **Puentes con lista blanca**: `/api/ct/…` (lecturas de Gestor CT y solo la escritura de datos del sensor e instalaciones) y `/api/pozo/…` (manejo del pozo). La página no puede entregar trabajos ni tocar la bandeja del agente directamente.
- Probado el 09-12-2026 en desarrollo (portal 5083, agente simulado 5092, TRAZA 5070): ficha con foto → prueba de 3 puntos ida y vuelta → en «Mis pruebas» con la misma huella que en el agente → Excel e informe → enviada y acusada por TRAZA; prueba detenida → descartada con aviso recibido por TRAZA.

## Volver y tecla Esc (28-12-2026)
Toda página interna (no las del menú) tiene arriba a la izquierda, encima del título, el botón «← destino», y la tecla **Esc** lo pulsa (dentro de un campo, el primer Esc solo sale del campo; con un diálogo abierto, Esc lo cierra). En el código: `volver(href, texto)` y `volverAnterior(href, texto)` (vuelve a la página de donde vino) en `wwwroot\app.js`. La lista de Mis pruebas tiene 4 filtros: **Por atender** (sin asociar, sin enviar, pendientes, rechazadas al recibir o por el ingeniero), **Enviadas**, **Descartadas** y **Todas** (sin las descartadas), y el banco en una lista.

## Sensores en el tag y pruebas libres (28-12-2026)
Plan completo en `docs\PLAN_SENSORES_EN_TAG.md`. Todo se trabaja desde el **tag**: los datos del sensor viven en el tag (Gestor CT y Gestor CP), con historial y motivo en cada cambio. Misma marca + serie en dos tags: prohibido.

**Prueba libre** (sensor que no está en un tag: repuesto, sensor nuevo). Botón «Prueba libre (sensor sin tag)…» en Inicio y Mis pruebas; se elige el banco.
- Temperatura: `#/temperatura/preparar/libre` (descripción obligatoria, datos del sensor y ficha). El pozo la prueba como cualquier otra.
- Presión: `#/presion/libre` (`wwwroot\libres.js`): descripción, sensor, puntos (plantilla o % manuales), ficha, patrones y práctica. La tarea del 754 se llama `LIBRE-<n>`.
- Cada una recibe un número local **PL-0001, PL-0002…** (`datos\pruebas_libres.json`). Se guarda **solo en esta PC** (carpeta `Pruebas libres`), estado «sin asociar». No se envía ni se descarta: se **elimina** (escribiendo su número y confirmando). La etiqueta se puede imprimir (`PL-xxxx S/N serie`).
- **Asociar a un tag** (lo hace el técnico, necesita conexión con TRAZA; `PruebasLibres.cs`, `/api/libres/…`). Se bloquea si:
  - el tag no aplica, o en presión espera otro tipo (transmisor/presostato);
  - el tag ya tiene una prueba real más reciente (en TRAZA o sin enviar en esta PC; las rechazadas cuentan, las anuladas y las de práctica no);
  - esa marca + serie ya figura en otro tag.
- La ronda se decide por la fecha de la prueba; fuera de ronda pide motivo. Mientras no se envíe se puede **quitar la asociación** y asociar a otro tag; después, con «Corregir…».
- Al enviarla es una prueba oficial normal. TRAZA vuelve a revisar la fecha (409 si hay una más reciente) y pasa los datos del sensor al tag con historial «prueba_libre» («Se instaló el sensor de la prueba libre PL-…»). Una libre de práctica queda práctica: no cambia el sensor del tag ni cuenta para la ronda.
- Ensayado el 28-12-2026 en copias (TRAZA 5086, Estación 5087, pozo simulado 5999): libres de los dos bancos, asociar, quitar y volver a asociar, enviar, bloqueos por fecha, serie repetida y tipo, eliminar, y el aviso sin conexión.

## Lo común a los dos bancos (fase 5, R3 · 09-12-2026)
El calendario es uno solo: las rondas de TRAZA son las mismas para presión y temperatura (mismo id). Cada banco cuenta sus tags (Gestor CP los de presión, Gestor CT los de temperatura). Las pruebas siguen separadas: cada una tiene su instrumento, su agente, su carpeta y su API en TRAZA.
- **Inicio**: cada tarjeta de ronda tiene una barra por banco («Presión» → `#/ronda/<id>`, «Temperatura» → `#/temperatura/ronda/<id>`). Avisa si hay una prueba de temperatura en curso o un trabajo de temperatura preparado.
- **Ronda y Tags**: pestañas «Presión / Temperatura» entre las dos vistas. En temperatura, el tag abre su ficha.
- **Ficha del tag de temperatura** (`#/temperatura/tag/<tid>`, `wwwroot\catalogo.js`): datos del sensor del tag, etiqueta, preparar, la última prueba (informe compacto), el historial de pruebas y el historial del sensor en el tag.
- **Preparar temperatura**: los datos técnicos del sensor del tag se revisan y, si faltan o cambiaron, **Actualizar datos del sensor** (con motivo; queda en el historial del tag). El borrador (con las fotos) queda en el navegador 7 días. Desde el 28-12-2026 ya no existe el menú «Sensores».
- **Equipos**: sección del **pozo** (`wwwroot\pozo.js`): agente, equipo, canales, sesión; **Comunicación y metrología…** (puerto, adquisición, incertidumbre tipo B, límites de consigna; no se guarda con una prueba en curso); **Historial de sesiones…** con gráfica y las pruebas de cada sesión; exportar sesión CSV; nueva sesión. La impresora tiene **Etiqueta libre…**.
- **Calibración del pozo** (`#/temperatura/calibracion`): patrón de la sonda CH1 (certificado en Gestor CT, comparación de coeficientes CVD contra el 9143), constantes del 9143 (solo lectura), asistente (Fluke completo, abreviado, práctica solo con simulador), avance en vivo con las acciones del operador, calibraciones guardadas, informe (`htmlCalibracion`) y **Enviar a TRAZA** (`BancoTemperatura.EnviarCalibracion`: el patrón lo evalúa el agente; queda enviada solo si el acuse trae la misma huella).
- Puente `/api/ct/…`: R3 agrega la escritura de `patrones` (certificado de la sonda de referencia) y R3b `pruebas/<id>/corregir`.
- **Revisión del ingeniero (R3b)**: «Mis pruebas», la página de cada prueba de temperatura y el Inicio consultan a TRAZA el estado de las pruebas enviadas (`pruebas?ids=…` de Gestor CP o Gestor CT según el banco): por aprobar, aprobada, rechazada (con el motivo y quién la revisó), Rev. N y «corrección por aprobar». Una rechazada sin otra prueba posterior del mismo tag queda como **Repetir la prueba** y el Inicio la avisa. Si TRAZA no responde, la columna dice «sin dato de TRAZA».
- **Corregir una prueba de temperatura enviada (R3b)** (`#/temperatura/corregir/<id>`, `wwwroot\correccion.js`; igual que la Estación anterior): tag (toma el sensor instalado en ese tag), datos del sensor (también en el catálogo), ficha, fotos nuevas (las de la prueba no se quitan) y observaciones del informe, con motivo obligatorio. **No se mide de nuevo**: TRAZA guarda una revisión nueva; si ya estaba aprobada, la corrección espera al ingeniero. Si el tag correcto ya tiene una prueba en la ronda, se elige entre intercambiarlas o dejar las dos. El registro de esta PC no cambia. Va por el puente (`pruebas/<id>/corregir`). Desde el 28-12-2026 presión tiene la misma corrección (`wwwroot\correccion_cp.js`), con revisión del ingeniero en /cp.
- Probado el 09-12-2026 en desarrollo: corrección de observaciones (Rev. 1) y de tag (Rev. 2) aplicadas en TRAZA; prueba rechazada en TRAZA → aviso en Inicio, filtro y «Repetir la prueba», sin «Corregir…»; el diálogo de conflicto (intercambiar / cerrar) se probó con una respuesta 409 simulada en la página.
- Probado el 09-12-2026 en desarrollo: con una prueba de temperatura corriendo en el agente simulado, se preparó, registró (captura manual) y envió una práctica de presión en el mismo portal; la franja de temperatura se vio en todas las páginas. Preparar con corrección de un dato del sensor (llegó a TRAZA), registro del patrón, informe y envío de una calibración del pozo (TRAZA la recibió conforme, con la misma huella).

## Migración de la Estación de temperatura anterior (fase 5, R4 · 09-12-2026)
Las pruebas, sesiones y barridos de la Estación anterior (`GestorCT\Estacion`, 5081; sus datos en `Proyectos\GestorCT\Estacion\datos`) pasan al portal y al agente del pozo con un modo del propio portal (`MigracionTemperatura.cs`):

```powershell
TrazaEstacion.Portal.exe migrar-temperatura --origen <datos de la Estación anterior> --agente-datos <datos del agente del pozo> [--simulacro]
```
- **El origen solo se lee** (lectura compartida: la Estación anterior puede seguir corriendo). Se comprobó con un manifiesto SHA-256 de sus 36 archivos antes y después: idéntico, con las mismas fechas y tamaños.
- **Primero verifica todo y no escribe nada si algo falla**: cada JSON de prueba tiene que tener la huella y los bytes de su índice. Las pruebas se copian con el mismo nombre a `datos\temperatura\<central>\<ronda>\`; cada copia (JSON y Excel) se escribe desde los mismos bytes leídos y se vuelve a verificar antes de darla por buena.
- Cada prueba entra a `registro.json` del portal **con su estado** (recibida, descartada…), su acuse, su huella y su aviso de descarte: no se reenvía nada. `enviando` pasaría a `pendiente`.
- Agente: `sesiones\`, `barridos\`, `calibraciones\` (archivos e índice, sumando lo que falte), `simulador.json` y `sensores.json` (solo si el agente no los tiene).
- Para consulta: el índice anterior, sus respaldos y sus bitácoras quedan en `datos\temperatura\Estación anterior\`.
- Se puede repetir: lo ya migrado con la misma huella se salta. Un archivo distinto con el mismo nombre detiene todo (las bitácoras solo avisan).
- **El portal y el agente de destino tienen que estar detenidos** (guardan sus índices en memoria): si responden en su puerto, la migración se niega. Antes de escribir respalda `registro.json` (`registro.json.antes_migracion_<fecha>`).
- Deja un informe con cada archivo (origen, destino, huella, acción) en `datos\temperatura\migracion\migracion_<fecha>.json`.
- Probado el 09-12-2026 contra los datos reales, con destino de desarrollo: 5 pruebas (4 recibidas, cuyas huellas coinciden con las de TRAZA en producción, donde están aprobadas; y 1 descartada), 10 sesiones, 5 barridos. Repetida: todo «ya migrada». El portal muestra las 5 en «Mis pruebas» con informe, JSON y Excel con las mismas huellas, y un agente sobre los datos migrados lista las 10 sesiones con su CSV idéntico. No había calibraciones del pozo en la Estación anterior.
- La migración real a producción es parte de R6 (corte), con la Estación anterior detenida para que no queden pruebas a medio camino.

## Validación en paralelo (fase 5, R5 · 09-12-2026)
Con `Traza:SoloLectura = true` el portal **solo lee** de TRAZA:
- todo POST/PUT por los puentes (`/api/ct`, `/api/cp`, el envío de calibraciones del pozo) se responde con 403 «modo validación»;
- no se envían pruebas ni avisos de descarte (quedan «pendientes» en el portal) y no se limpian archivos;
- la franja de arriba dice «Modo validación: lee TRAZA, no envía ni cambia nada (TRAZA de producción)».

Se corrió junto a la Estación actual, sin detener nada de producción:
- **Portal 5084**: `Traza:Url = http://localhost:5080` (producción, con la cuenta de Windows), `Traza:SoloLectura = true`, `Agente754:Url = http://127.0.0.1:5999` (nunca el 5091), `Etiqueta:Impresora = NoExiste-validacion`. Datos en `Proyectos\TrazaEstacion\validacion-r5\portal`, migrados con R4 desde los datos reales.
- **Agente del pozo 5094**: `Pozo:Simulado = true`, `Pozo:Puerto = COM99` (el COM6 es de la 5081). Datos en `validacion-r5\agente`.

Resultado del 09-12-2026:
- La guardia se probó primero contra el TRAZA de desarrollo (5070): PUT de sensor y POST de corregir dieron 403, y los GET pasaron. Después se apuntó a producción.
- `/api/registro` de la 5081 y de la 5084 coinciden en las 5 pruebas (id, huella y estado). La lista de sesiones es idéntica.
- «Mis pruebas» muestra la revisión real de TRAZA: 4 aprobadas (rev. 1, 1, 2 y 3) y 1 descartada. e08f385d y c70ad76b tienen hoy los tags intercambiados en TRAZA; el portal muestra el tag de la captura y, al lado, «corregida: ahora …». El índice anterior tampoco tenía ese cambio.
- Inicio no muestra rondas en curso, que es lo correcto: la única ronda de CT, CHOCO2 2026-S2, está cerrada.
- La ficha del tag (TG-002735) muestra la última prueba, el sensor instalado y el vencimiento leídos de producción. La calibración del pozo, Equipos y Sensores cargan sin errores. El único error en consola es el 503 del 754, que está apagado a propósito.
- **Queda para R6:** probar con el pozo real (COM6) y con la impresora, porque mientras corra la 5081 no se toca su puerto.

## Corte (fase 5, R6 · HECHO el 09-12-2026 18:13)
El portal único (presión y temperatura) toma el puerto **5081**. El pozo pasa a su agente en **5092** (COM6, sin simulador). El agente del 754 sigue en 5091 con su tarea de siempre. La 5082 queda libre.

Guiones en `Traza\produccion\`:

| Guion | Qué hace |
|---|---|
| `corte_estacion.ps1` | Sin parámetros es un **simulacro**: revisa, compila aparte y verifica las huellas; no detiene nada ni toca los datos (su bitácora va a `%TEMP%`). Con `-Ejecutar` hace el corte (pide escribir CORTE). Con `-VueltaAtras` vuelve a lo anterior (pide escribir VOLVER). |
| `arrancar_estacion_portal.ps1 -Que portal\|pozo` | Arranque oculto del portal (5081, datos en `Proyectos\TrazaEstacion\datos`) y del agente del pozo (5092, datos en `Proyectos\TrazaEstacion\agentepozo`, `Pozo__Simulado=false`). Mismo esquema de bitácora que los demás. |
| `instalar_arranque_estacion.ps1 [-Quitar]` | Tareas `\TRAZA\` «TRAZA · Agente pozo 5092» y «TRAZA · Estación portal 5081». |
| `detener.ps1 -Que estacion` | Detiene el portal 5081 y el agente del pozo; no toca el 754. |

Qué hace `-Ejecutar`:
1. **Se niega** si en la 5081 el pozo está conectado o hay barrido, calibración o trabajo, si en la 5082 hay trabajos de presión abiertos, o si el 5092 está ocupado.
2. Compila el portal y el agente en una carpeta temporal, sin tocar lo que corre.
3. Hace el simulacro de la migración. Si algo falla en estos tres pasos, no detiene nada.
4. Deshabilita (no borra) las tareas «TRAZA · Estación 5081» y «TRAZA · Estación presión 5082» y detiene esos dos procesos. **No toca la 5080 ni la 5091.**
5. Respalda el índice en `datos\corte\` y migra de verdad (R4).
6. Instala y arranca las tareas nuevas.
7. Verifica que el portal responde en 5081 con los dos bancos, que «Mis pruebas» tiene cada prueba anterior con su misma huella, y que el agente del pozo corre sin simulador.

Si algo falla del paso 4 en adelante, **vuelve atrás solo**: detiene lo nuevo, rehabilita y arranca las tareas anteriores. Los datos de la Estación anterior solo se leen, y repetir el corte es seguro porque lo migrado se salta. Todo queda en `Proyectos\TrazaEstacion\datos\corte\corte_<fecha>.log`. El corte no abre el COM6: el pozo se conecta después desde Equipos.

Probado el 09-12-2026:
- Simulacro contra producción: los mismos 46 archivos en `Proyectos\TrazaEstacion` y los mismos PID en 5080, 5081, 5082 y 5091. Las 5 pruebas verificadas.
- Detectó que el 5092 estaba ocupado por el agente de desarrollo.
- La verificación del paso 7 se probó contra el portal de validación (5084), con un control negativo de huella alterada. Así apareció y se corrigió un error de PowerShell 5.1: `Invoke-RestMethod` entrega una lista JSON como un solo objeto.

**Orden para hacerlo** (con aprobación, en un momento sin pruebas):
1. Commit de R1–R6 en `presion`.
2. Apagar el agente de desarrollo (5092) y el portal y agente de validación (5084 y 5094).
3. **Justo antes del corte**, unir `presion` en `portal`, en `C:\Users\asossa\Documents\TRAZA`. La 5082 sirve `wwwroot` desde esa carpeta: si se une y no se corta, quedaría JavaScript nuevo sobre un servidor viejo.
4. Desde `C:\Users\asossa\Documents\TRAZA`: `corte_estacion.ps1` (simulacro) y después `corte_estacion.ps1 -Ejecutar`.
5. Primera prueba real: http://localhost:5081 → Equipos → conectar el pozo (*IDN?), revisar «Mis pruebas» y la revisión de TRAZA, e imprimir una etiqueta en la M511.
6. Si se quiere, ya estable: push y quitar las tareas viejas.

## Fuera de ronda
- En el portal: una prueba real necesita una ronda en curso asignada al técnico o, si no, **fuera de ronda con motivo**.
- En Gestor CP (esquema v3, 07-12-2026) la regla también se valida al recibir:
  - `fuera_ronda` exige motivo y no admite `ronda_id`;
  - una ronda explícita debe ser de la central e incluir el tag;
  - sin ronda, si el tag no cae en ninguna ronda ese día, la prueba real se rechaza.

## Etiquetadora (desde el 28-12-2026 vive solo aquí)
Menú **Etiquetadora** (`#/etiquetadora`): imprimir, diseñar y últimas impresiones. TRAZA ya no la tiene. Plan y decisiones en [PLAN_ETIQUETADORA.md](PLAN_ETIQUETADORA.md).
- **Código:** `EtiquetadoraEstacion.cs` (rutas `/api/etiquetadora/…`), `CatalogoTags.cs` (lista de tags y datos de verificación), `Etiquetadora\MotorEtiquetas.cs` y `MotorElementos.cs` (dibujo e impresión), `wwwroot\etiquetadora.js`, `etiquetadora_ui.js` y `etiquetadora_disenador.js`.
- **Plantillas:** las 4 fijas vienen en el código (ids 1–4): no se editan ni se borran, pero se pueden duplicar. Las de cada PC se guardan en `datos\etiquetas\plantillas.json` (ids desde 1001); cualquiera que use la PC las ve y las edita.
- **Lista de tags:** copia local de `/api/v1/tags` de TRAZA (hoy 4631 tags activos, los mismos que muestra el Taller) en `datos\catalogo_tags.json`. Se actualiza al arrancar, una vez al día y después de **Sincronizar ahora**. Sin conexión se sigue buscando en la copia. También se puede escribir un nombre a mano.
- **Novedades de la sincronización (30-12-2026):** el mismo modal que TRAZA, con lo que cambió en HISTORIAN03.
  - Tras **Sincronizar ahora** aparece siempre. Espera a que TRAZA termine y a que esta PC actualice su lista, y dice también qué tags se agregaron o quitaron de esa lista.
  - Tras una lectura automática aparece solo si hubo cambios.
  - Es solo un aviso visual: no lleva a ninguna página y no guarda nada en TRAZA. Los tags no son enlaces; se cierra con «Cerrar», la ✕ o Esc.
  - La última lectura mostrada se recuerda en el navegador (`localStorage`, `estacion-nov-vista`). La primera vez no muestra lo anterior.
  - El contenido es una copia de `cuerpoNovedades()` de `Traza\web\app\novedades.js`: si se cambia uno, cambiar el otro.
  - Ruta del puente: `historian/novedades`.
- **Datos de verificación** (sensor, serie, fecha, vence, resultado): se piden a TRAZA (`/ct/api/tags` y `/cp/api/tags`) al momento de la vista previa o la impresión. Si TRAZA no responde, se usa la copia `datos\etiquetas\verificacion.json` y sale un aviso amarillo con la fecha de la copia. Solo se muestran los de una prueba **aprobada**.
- **Siempre el nombre actual del tag**; el QR lleva solo texto.
- **Últimas impresiones:** las últimas 50 en `datos\etiquetas\ultimas.json`, para reimprimir. No es un historial de trazabilidad.
- **Etiqueta rápida** (botón en «1 · Tags»): hasta 3 renglones de texto libre, sin tag y sin plantilla. Letra «Auto» o fija y negrita por renglón; tamaño de etiqueta, margen, alineación, marco, línea bajo el renglón 1, mayúsculas, QR (renglón 1 o todo el texto) y `{hoy}` para la fecha. Recuerda lo último usado en esa PC. No se guarda como plantilla; queda en las últimas impresiones.

## Carpetas (`datos\`)
| Ruta | Contenido |
|---|---|
| `registro.json` | Índice de *Mis pruebas* (todos los bancos). |
| `presion\<central>\<ronda>\` · `presion\<central>\Fuera de ronda\` · `presion\Pruebas simuladas\` | JSON exacto enviado + Excel de cada prueba. |
| `presion\trabajos.json` · `presion\trabajos\<id>\foto_N.jpg` | Trabajos y fotos de la ficha. |
| `presion\ultima_lectura_754.json` | Última lectura de la memoria del 754. |
| `temperatura\<central>\<ronda>\` · `temperatura\<central>\Fuera de ronda\` · `temperatura\Pruebas libres\` · `temperatura\Pruebas simuladas\` | JSON exacto recibido del agente del pozo (el mismo que se envía) + Excel. |

Las pruebas recibidas o descartadas se borran a los 12 meses (`Traza:ConservarDias`). Las sin enviar y las pendientes nunca se borran.

**Aviso de descarte.** Al descartar una prueba, la Estación avisa a TRAZA (`POST /cp/api/descartes`): manda el tag, el sensor, la fase, el resultado local, el motivo y la huella. No espera la respuesta para seguir.
- Si no hay conexión, el aviso se reintenta en el ciclo de envíos.
- Si TRAZA rechaza el aviso (4xx), no se reintenta, y el motivo queda en la prueba.
- La página de la prueba dice si TRAZA ya tiene el aviso.

## Configuración (`appsettings.json`)
| Clave | Para qué |
|---|---|
| `Traza:Url` | TRAZA (producción `http://localhost:5080`). |
| `Traza:UsuarioDesarrollo` | Solo contra TRAZA en modo Desarrollo (5070). |
| `Traza:ReintentoMin`, `Traza:ConservarDias` | Reintentos (2 min) y conservación (365 días). |
| `Agente754:Url`, `Agente754:TimeoutS` | Agente del 754 y su tiempo máximo (600 s: bajar tareas tarda). |
| `AgentePozo:Url`, `AgentePozo:TimeoutS` | Agente del pozo (`http://127.0.0.1:5092`, 30 s). |
| `Datos` | Carpeta de datos. |
| `Etiqueta:Impresora`, `Etiqueta:MaxCopias` | Brady M511: la impresora de la Etiquetadora y del botón «etiqueta» de cada prueba. |

## En producción (arranque automático)
Los scripts están en `Traza\produccion\`: igual que TRAZA y la Estación de temperatura, cada pieza arranca oculta al iniciar sesión.
- `arrancar_estacion_presion.ps1 -Que portal|agente [-Datos <carpeta>]`:
  - compila la rama de esa carpeta y arranca el `.exe` sin ventana;
  - si el puerto ya está ocupado, no hace nada;
  - deja `registro\arranques.log` con la hora, el PID y el código de salida, más `consola.log` y `compilacion.log`.
- Datos fuera del repositorio:
  - portal: `C:\Users\asossa\Documents\Proyectos\TrazaEstacion\datos`;
  - agente: `...\TrazaEstacion\agente754` (respaldos de la memoria del 754).
- `instalar_arranque_presion.ps1 [-Quitar]` registra o quita estas tareas, sin tocar las de 5080 y 5081:
  - `\TRAZA\TRAZA · Estación presión 5082`, con 2 min de espera;
  - `\TRAZA\TRAZA · Agente 754 5091`, con 3 min de espera.
- `detener.ps1 -Que presion` detiene el portal y el agente. Los identifica por el puerto y el nombre del ejecutable. Nunca usarlo durante una prueba.
- Probado el 09-12-2026 con datos de prueba y sin registrar las tareas:
  - arrancan las dos piezas;
  - el portal habla con TRAZA 5080 con la cuenta de Windows;
  - `detener.ps1 -Que presion` las detiene sin tocar 5080 ni 5081.
- Antes de instalarlo, se debe publicar Gestor CP v4 en 5080 (avisos de descarte). Mientras tanto, si TRAZA responde 404, el aviso se reintenta.

## Pendiente
- Fase 0: lector de resultados de transmisor del 754 (`MEM3instrCalResult*`) para llenar los puntos solos.
- Aviso de descarte a Gestor CP: hecho el 09-12-2026 (ver abajo).
- Informe PDF de la prueba (fase 4): hecho y en producción el 09-12-2026.
- Tareas programadas: registradas y en producción desde el 09-12-2026 (ver «En producción»).
- Fase 5 (reescribir la Estación de temperatura en este portal): **R1 hecha el 09-12-2026**. El agente del pozo (`..\AgentePozo`, 127.0.0.1:5092) tiene el motor trasladado sin cambios y pasó la regresión contra la Estación anterior. **R2 hecha el 09-12-2026** (banco Temperatura, ver arriba). **R3 hecha el 09-12-2026** (lo común, ver arriba). Siguen R4 (migrar los datos locales), R5 (validación) y R6 (corte a 5081).
- **R3b hecha el 09-12-2026**: revisión del ingeniero en «Mis pruebas» y corregir una prueba de temperatura enviada (ver «Lo común a los dos bancos»).
- **R4 hecha el 09-12-2026**: migración de los datos de la Estación anterior (ver «Migración…»), probada con destino de desarrollo.
- **R5 hecha el 09-12-2026**: validación en paralelo, solo lectura contra TRAZA de producción (ver «Validación en paralelo»).
- **R6 hecha el 09-12-2026 18:13**: merge c3aa876 en `portal`; `corte_estacion.ps1 -Ejecutar` sin errores (bitácora `ProyectosTrazaEstaciondatosrterte_20261209_181313.log`). La 5081 es el portal único y el agente del pozo corre en 5092. Las 5 pruebas están migradas con su huella. TRAZA (5080) y el 754 (5091) no se tocaron. Pendiente: el COM6 no existía al cortar (el 9143 estaba desenchufado); falta conectar el pozo desde Equipos y hacer la primera prueba real.
- Observación de R2: el simulador del pozo no suma la resistencia de cable del sensor, y el motor sí la resta. Con un sensor con `r_cable_ohm` > 0 la práctica sale «no cumple». Es igual en la Estación anterior (motor sin cambios).
