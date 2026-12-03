# TRAZA · Documento de diseño

**Versión:** borrador 1, 24-11-2026 · **Rama:** `portal` · **Responsable:** Unidad de Automatización (Generación)

TRAZA es el portal de las señales de automatización de las centrales de generación de Coopelesca. Sabe cómo está hoy cada tag de AVEVA Historian (HISTORIAN03), por dónde le llegan los datos hasta el sensor, cómo se comporta la señal y cuándo se calibró el sensor.

Nace de unir el **Gestor de Tags** y el **Gestor CT**.

## 1. Para quién y qué hace

- **Usuarios (desde el 25-11-2026, lista central en Administración › Usuarios y permisos):** los administradores del equipo de Automatización ven todo; los técnicos, Calibraciones y el Taller (sin aprobar pruebas); cualquier otra cuenta del dominio, solo el Taller. Opcional: perfiles por grupo de AD.
  - Los técnicos de calibración no entran al portal: usan la **Estación** (programa local conectado al pozo Fluke 9143), que envía las pruebas a TRAZA.
- **Regla de oro:** HISTORIAN03 se lee **solo con SELECT**, a través del gobernador de consultas. TRAZA nunca escribe en el Historian.

| Prioridad | Módulo | Qué responde |
|---|---|---|
| 1 | **Situación** | ¿Qué hay que corregir hoy en el Historian? |
| 2 | **Arquitectura** | ¿Por dónde llega el dato, desde el Historian hasta el sensor? ¿Cuándo se calibró ese sensor? |
| 2 | **Gráficas** | ¿Cómo se comporta la señal? (graficador propio, rápido) |
| 3 | **Taller de nombres** | ¿Cómo deberían llamarse los tags? (herramienta aislada para el renombre futuro) |

Además, con apoyo a lo anterior: **Tags** (catálogo y ficha única), **Cambios y alertas**, **Calibraciones** (ex Gestor CT) y **Administración**.

## 2. Navegación

Una barra superior global (dónde se está, búsqueda Ctrl+K, alertas, tema y menú de usuario) y una barra lateral plegable con las áreas del perfil. La búsqueda salta a cualquier tag por nombre, `TG-`, topic o descripción.

| Área | Contenido | Viene de |
|---|---|---|
| **Situación** | Lista de lo que hay que corregir, por gravedad y central. Cifras de salud | Pestañas Resumen y Diagnóstico (ahora vivas) |
| **Tags** | Catálogo de todos los tags, con filtros. Abre la **ficha** | Diccionario de tags + Catálogo vivo |
| **Cambios y alertas** | Altas, bajas, renombres, cambios de configuración y de salud; revisarlas con comentario | Catálogo vivo |
| **Arquitectura** | Árbol vivo Historian → central → nodo IDAS → IOServer → topic → equipo → sensor | Pestañas Arquitectura y Centrales |
| **Gráficas** | Graficador, seguimiento y vistas guardadas | Gráficas |
| **Calibraciones** | Sensores, pruebas, rondas, patrones, informes | Gestor CT |
| **Taller de nombres** | Estructura y diccionarios, propuesta, revisión de cambios; documentación (Propuestas 1 y 2, nomenclatura actual, foto del 29-10) | Pestaña «Gestor de Tags» y Propuestas |
| **Administración** | Usuarios y permisos (lista central), revisiones, bitácora de consultas | Catálogo vivo y configuración |

**La ficha del tag** es un panel lateral que se abre desde cualquier área, y es la misma en todas. Muestra:
- identidad (`TG-`, nombre, descripción, central, unidad, sistema);
- la configuración viva y su historia;
- la salud y los hallazgos abiertos;
- el origen (camino en la arquitectura);
- el sensor instalado y su última calibración;
- los botones *Graficar* y *Seguimiento*;
- el nombre propuesto, si el Taller ya lo definió.

## 3. Situación (prioridad 1)

Cada noche, después de la revisión de configuración y de salud, TRAZA evalúa unas **reglas** sobre el catálogo vivo. Cada regla que se cumple en un tag es un **hallazgo**.

- El hallazgo se abre al detectarse y se cierra solo cuando la revisión siguiente ve que ya se corrigió.
- No lleva responsable ni estado: por ahora es solo una lista (decisión del 24-11).

### Reglas iniciales

Las primeras 9 son las del Diagnóstico del reporte del 29-10; ahora se calculan con datos vivos.

| Grupo | Regla | Gravedad propuesta |
|---|---|---|
| Datos | Sin dato: el tag no aparece en `Live` | Crítica |
| Datos | Todo el topic sin datos válidos | Crítica |
| Datos | Calidad mala | Alta |
| Datos | Analógico sin actualizar (más del plazo, 24 h) | Alta |
| Configuración | Analógico con rango 0 a 1 (valor por defecto) | Alta |
| Configuración | Unidad vacía o incorrecta («None», «t/h» en contadores, «units/s» en AVR) | Alta |
| Configuración | Dirección repetida: otro tag lee la misma dirección del mismo topic | Media |
| Configuración | Lee de un topic marcado «old» | Media |
| Configuración | Tag de prueba en producción | Media |
| Configuración | Descripción vacía | Media |
| Configuración | Descripción con caracteres dañados (`�`) | Baja |
| Nombre | Minúsculas o símbolos ( ) % # espacios en el nombre | Se resuelve en el Taller |
| Nombre | Nombre de más de 256 caracteres | Se resuelve en el Taller |

Aparte de las correcciones en el Historian, Situación muestra lo que hay que **ordenar en TRAZA**: posibles renombres por confirmar, alertas sin revisar, tags sin clasificar y tags sin camino en la arquitectura.

Las excepciones de salud que ya existen (otro plazo, puede quedarse quieto, no revisar) se respetan. Más adelante, cada regla puede tener sus propias excepciones por tag.

## 4. Arquitectura (prioridad 2)

Un árbol de **nodos** con tipo y padre.

| Nivel | Origen |
|---|---|
| HISTORIAN03, nodos IDAS, IOServers/drivers, topics | Automático: catálogo vivo (`catalogo.infra_version`) |
| Central | Automático: clasificación |
| Equipo (PLC, relé, medidor, gateway, switch, enlace de fibra…) | **Manual**, con lo que investigue Automatización |
| Sensor (transmisor, RTD, termocupla…) | Registro común de sensores (parte del de Gestor CT), instalado en un tag (`TG-`) |
| Calibración | Pruebas del módulo Calibraciones, por sensor |

- **Registro común de equipos y sensores:** marca, modelo, serie, ubicación, fecha de instalación y tags que alimenta.
  - Se usa en Arquitectura y en Calibraciones.
  - Arranca con los sensores de temperatura del Gestor CT; los demás se van agregando.
- El árbol se ve por central y permite seguir una señal hacia arriba (¿qué tags dependen de este equipo?) o hacia abajo (¿de dónde viene este tag?).
- Si falta un equipo, el tag queda «sin camino» y aparece en Situación.

## 5. Gráficas (prioridad 2)

Graficador propio, pensado para administradores. Sobre lo que ya existe (caché, seguimiento, cola, tiempo real, exportar, vistas), se rediseña la interacción:

- agregar tags desde la búsqueda global o desde la ficha, sin salir de la gráfica;
- rangos rápidos y zoom con el mouse;
- cursor que muestra todos los valores en el mismo instante;
- tramos con calidad mala o sin datos sombreados;
- límites MinEU/MaxEU visibles;
- alertas y cambios de configuración marcados sobre la línea de tiempo;
- en sensores de temperatura, las fechas de calibración marcadas.

## 6. Taller de nombres (prioridad 3)

- Se aísla: tiene su propia entrada y su propia página. Ya no forma parte del reporte.
- Conserva su flujo: borradores por persona, envío y revisión de cambios.
- Lee el catálogo vivo para saber cómo está hoy cada tag, pero guarda su propuesta aparte.
- Su documentación: Propuestas 1 y 2, la nomenclatura actual y la foto del 29-10 en la que se basaron.

## 7. Arquitectura técnica

### Camino acordado (24-11-2026)

- **Etapa A · Portal-cascarón:**
  - el servidor del Gestor de Tags se convierte en el host de TRAZA, con el cascarón nuevo (menú, identidad, diseño);
  - el Gestor CT sigue con su servidor y su base;
  - TRAZA lee de él por API lo que necesita la ficha y la arquitectura;
  - el menú Calibraciones abre sus páginas.
- **Etapa B · Una sola aplicación:**
  - antes de mudarse al servidor de TI, el servidor del Gestor CT pasa a ser el módulo Calibraciones del mismo host;
  - la Estación envía las pruebas a TRAZA;
  - TI recibe una sola aplicación (ficha #500001123 actualizada).

### Reglas

- **.NET 10**, una sola aplicación: web, API y tareas programadas. SQL Server 2017 o posterior.
- **Módulos con frontera:** un módulo no lee las tablas de otro; usa sus servicios. Cada módulo tiene su esquema en la base.
- **API v1** del Gestor de Tags: no cambia mientras el Gestor CT la use (hasta la etapa B).
- **Interfaz sin compilación:** HTML, CSS y JavaScript con módulos ES, sin node.
  - Todo se sirve desde el propio servidor, sin internet: ECharts y los íconos van incluidos.
  - Sistema de diseño propio (variables CSS, tema claro y oscuro).
- **Identidad:** cuenta de Windows (Negotiate), Owner en configuración y administradores; opcionalmente, un grupo de AD.
- **Desarrollo sin tocar lo que está en uso:**
  - la rama `portal` se trabaja en `C:\Users\asossa\Documents\TRAZA`;
  - la instancia de desarrollo usa otro puerto y las bases de prueba (`GestorTags_prueba`, `GestorCT_prueba`);
  - HISTORIAN03 queda apagado o simulado con fotos, para no duplicar las revisiones diarias.

### Estructura propuesta del repositorio (rama `portal`)

```
Traza/              host de TRAZA (ex Tags_Historian\gestor, movido con historia)
  Nucleo/           identidad, configuración, almacén, respaldos, tareas
  Senales/          catálogo vivo, salud, situación, gráficas, seguimiento, gobernador (HISTORIAN03)
  Arquitectura/     nodos, equipos y sensores
  Taller/           almacén de documentos del Taller de nombres
  web/              cascarón y vistas; web/taller/ = página actual del Taller
GestorCT/           sin cambios hasta la etapa B (luego Traza/Calibraciones y Estacion/)
Tags_Historian/     proyecto de análisis: consultas SQL, datos, docs, reporte del 29-10, plantillas
docs/               este documento
```

## 8. Plan por etapas

Cada etapa termina con:
- la instancia de desarrollo probada;
- la API v1 idéntica;
- un commit en `portal`.

| Etapa | Contenido | Cierre |
|---|---|---|
| Estado | **T0 hecha (24-11-2026, commit 60aa765). T1 hecha (24-11-2026, e509a92):** cascarón y Situación; falta la revisión manual de una central por el responsable. **T2 hecha (24-11-2026):** Tags, ficha con acciones, Cambios y alertas y Administración nativos; `/catalogo` retirado. **T3 hecha (24-11-2026):** Arquitectura con árbol vivo, registro de equipos y sensores, camino de cada tag y calibraciones del Gestor CT en la ficha; falta cargar los equipos reales de una central (responsable). **T4 hecha (24-11-2026):** Gráficas propias con marcas de eventos, resumen del rango y seguimiento; `/graficas` retirado; falta el uso diario por los administradores. **T5 hecha (24-11-2026):** Taller de nombres como única pestaña de `/taller`, con su documentación; Acceso en Administración. **T6 hecha (24-11-2026):** el Gestor CT es el módulo Calibraciones de TRAZA (`/ct`), con su base `GestorCT` aparte por ahora; API idéntica verificada. **Paso a producción preparado (24-11-2026):** guía en `docsPASO_A_PRODUCCION.md`, ensayo general idéntico a la producción actual; falta la fecha aprobada por el responsable | |
| T0 | Mover el Gestor a `Traza/`, instancia de desarrollo (puerto 5070, bases de prueba). El Taller sale del reporte a su propia dirección, sin cambios | Todo funciona igual que en 5080 |
| T1 | **Cascarón** (menú, búsqueda Ctrl+K, ficha lateral, tema) + **Situación** con las reglas de la sección 3 | Las cifras coinciden con una revisión manual de una central |
| T2 | Tags y Cambios y alertas dentro del cascarón (se retira `/catalogo` como página suelta) | Todo lo de `/catalogo` está en el portal |
| T3 | Arquitectura: niveles automáticos, registro de equipos y sensores, enlace a calibraciones | Una central completa hasta el sensor |
| T4 | Gráficas rediseñadas | Uso diario por los administradores |
| T5 | Taller de nombres con su documentación; se retiran las pestañas del reporte viejo | El Taller funciona solo |
| T6 | Etapa B: Calibraciones dentro de TRAZA, Estación apuntando a TRAZA, publicación única y ficha de TI | El Gestor CT y la Estación funcionan sobre TRAZA |
| — | Paso a producción: corte de 5080 y 5082 a TRAZA (con aprobación) | Gestor CT sin cortes; respaldos al día |

## 9. Decisiones del responsable

| Fecha | Tema | Decisión |
|---|---|---|
| 24-11-2026 | Gravedades de la sección 3 | Aprobadas como están |
| 24-11-2026 | Identidad visual | Propia de TRAZA, con el logo de Coopelesca y algunos tintes de sus colores |
| 24-11-2026 | MonitorPozo | Se queda en el repositorio |
| 24-11-2026 | Bases de datos | `GestorTags` y `GestorCT` hasta T6; al unir, una sola base `TRAZA` con un esquema por módulo |
| 24-11-2026 | Equipos bajo el topic | Se cargan a mano desde la página |
| 25-11-2026 | Usuarios | Un administrador de usuarios central. Dos perfiles: Administrador y Técnico; los técnicos no aprueban pruebas. Cualquier cuenta del dominio entra al Taller. Grupos de AD opcionales. Sin botón de cerrar sesión (autenticación de Windows) |

## 10. Preguntas abiertas

Se cierran con el responsable antes de cada etapa.
