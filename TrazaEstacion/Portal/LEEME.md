# TRAZA Estación · portal (fase 3)

Página local del técnico en **http://localhost:5082** (solo esta PC). Es la fase 3 del plan de verificación de presión (2026-12-04): «TRAZA Estación» = portal + agentes.

- **Común:** rondas, tags, ficha con fotos, bandeja de envío con huella SHA-256 (*Mis pruebas*), etiquetas Brady M511 y *Equipos*.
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
| **Inicio** | Mis rondas en curso (con el avance de presión), las próximas y las de otros técnicos. Avisos de pruebas sin enviar, pendientes o rechazadas. |
| **Ronda** | Tags de presión de la ronda, por unidad y con buscador, con su estado en ella (pendiente, enviada, aprobada, rechazada). «Preparar» abre la ficha. |
| **Tags** | Cualquier tag de presión. Si no está en una de sus rondas en curso, la prueba queda **fuera de ronda** y pide el motivo. |
| **Preparar** | Configuración que da Gestor CP (rango de placa, tolerancia, puntos, fases), ronda o fuera de ronda, **ficha** (observaciones y de 1 a 3 fotos, reducidas a 1600 px), patrones y modo práctica. Crea el **trabajo**. |
| **Banco Presión** | Trabajos preparados (se marcan y se **cargan al 754**), los que están en el 754, la **lectura de resultados** del 754 y los terminados. |
| **Trabajo** | Registrar el resultado: fase (as-found / as-left si el sensor es ajustable), resultado del 754 o captura manual, tabla de puntos con el cálculo en vivo, o disparo y reposición del presostato. |
| **Mis pruebas** | Lo guardado en esta PC, con filtros por estado. |
| **Prueba** | Revisión, observaciones, **Enviar a TRAZA**, reintentar, **Descartar** (con motivo) y **etiqueta**. |
| **Equipos** | Agente del 754 (estado, identificar, respaldos), patrones de Gestor CP, impresora de etiquetas y conexión con TRAZA. |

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

## Fuera de ronda
- En el portal: una prueba real necesita una ronda en curso asignada al técnico o, si no, **fuera de ronda con motivo**.
- En Gestor CP (esquema v3, 07-12-2026) la regla también se valida al recibir:
  - `fuera_ronda` exige motivo y no admite `ronda_id`;
  - una ronda explícita debe ser de la central e incluir el tag;
  - sin ronda, si el tag no cae en ninguna ronda ese día, la prueba real se rechaza.

## Carpetas (`datos\`)
| Ruta | Contenido |
|---|---|
| `registro.json` | Índice de *Mis pruebas* (todos los bancos). |
| `presion\<central>\<ronda>\` · `presion\<central>\Fuera de ronda\` · `presion\Pruebas simuladas\` | JSON exacto enviado + Excel de cada prueba. |
| `presion\trabajos.json` · `presion\trabajos\<id>\foto_N.jpg` | Trabajos y fotos de la ficha. |
| `presion\ultima_lectura_754.json` | Última lectura de la memoria del 754. |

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
| `Datos` | Carpeta de datos. |
| `Etiqueta:Impresora`, `Etiqueta:MaxCopias` | Brady M511 (mismo código que la Estación: `GestorCT\Estacion\Etiquetas.cs`). |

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
- Tareas programadas: los scripts están listos (ver «En producción»); falta registrarlas con `instalar_arranque_presion.ps1`.
- Fase 5: banco Temperatura (agente del pozo) y el portal toma 5081.
