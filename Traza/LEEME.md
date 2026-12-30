# TRAZA · servidor (antes: Gestor de Tags)

> **Rama `portal` (desde el 24-11-2026).** El Gestor de Tags se convierte en **TRAZA**, el portal de las señales de automatización de generación. El diseño está en [`..\docs\DISENO_TRAZA.md`](../docs/DISENO_TRAZA.md).
>
> **Etapa T0 (24-11-2026):**
> - El código se mudó de `Tags_Historian\gestor\` a `Traza\`, con su historia.
> - El proyecto se llama `Traza.csproj` y el ejecutable `Traza.exe`. El servicio de Windows y el nombre de las conexiones SQL (`Application Name`) son `TRAZA`.
> - La página del Taller de nombres es una copia propia: `web\taller\Reporte_Situacion_Actual_Tags.html`. Se entrega en `/` y en `/taller`. El reporte de `Tags_Historian\reportes\` queda como documento del 29-10.
> - **`appsettings.json` trae valores seguros de desarrollo:** puerto 5070, base `GestorTags_prueba`, `Historian:Activo = false` y respaldos en `datos\respaldos_prueba`. Así no se toca el Gestor real (5080), que sigue corriendo desde la rama `main`. Los valores de producción se ponen al publicar (`publicar.ps1` los recuerda).
>
> **Etapa T1 (24-11-2026): cascarón y Situación.**
> - `/` es el **portal** (`web\app\`), solo para administradores. Quien no lo es ve un aviso con el enlace al Taller.
>   - Menú lateral, búsqueda de tags con **Ctrl+K** (cada palabra en cualquier campo y orden, sin distinguir tildes) y **ficha del tag** en un panel lateral: hallazgos, salud, configuración, origen (nodo IDAS → IOServer → topic → ítem) y «Graficar».
>   - Tema claro y oscuro, identidad propia con el logo y tintes de Coopelesca. Sin internet: íconos propios en `web\app\iconos.js`.
>   - Tags, Cambios y alertas, Gráficas, Taller y Administración muestran por ahora sus páginas actuales en un marco. Calibraciones muestra el Gestor CT (`Gestor:Calibraciones`, por defecto el real en 5082). Arquitectura llega en T3.
> - **Situación** (`Senales\Situacion.cs`, esquema v7: `catalogo.hallazgo`): 13 reglas sobre el catálogo vivo, con las gravedades aprobadas el 24-11-2026. No consulta HISTORIAN03.
>   - Un hallazgo se abre con la revisión que lo ve y se cierra solo cuando una revisión posterior ve que ya se corrigió. Los hallazgos no entran al respaldo portátil: se recalculan.
>   - Se evalúa al iniciar, al abrir Situación si hay una revisión más nueva y con «Evaluar ahora».
>   - API (solo administradores): `GET /api/situacion`, `/api/situacion/hallazgos?regla=&gravedad=a,b&central=&q=&pagina=`, `/api/situacion/tag/{tid}`, `/api/situacion/origen/{tid}`, `/api/situacion/buscar?q=`, `POST /api/situacion/evaluar`, y `GET /api/portal`.
>   - Primera evaluación (base de prueba, revisiones del 23-11): 4.957 tags, 1.852 con algo que corregir; 390 críticos, 1.722 altos, 500 medios y 0 bajos, más 372 de nombre (Taller).
>   - Cotejo con el análisis del 29-10: rango 0 a 1 = 853 (igual); unidades = 484 (217 «t/h» + 94 «units/s» + 173 «None», igual); descripción vacía 249 (247); dirección repetida 93 y topics «old» 149 (iguales al LEEME). Las descripciones dañadas dan 0: el daño era de la exportación, no del Historian. «Tag de prueba» solo busca «test», porque «PRUEBA» aparece en señales reales de Doña Julia.
>
> **Etapa T2 (24-11-2026): Tags, Cambios y alertas y Administración son vistas propias del portal.**
> - **Tags** (`web\app\vistas\tags.js`): todo el catálogo con filtros (texto, central, estado, clasificación, salud), páginas de 100 y accesos rápidos (vigentes, Sys*, de baja, fichas sin tag, clasificación incompleta, corrección manual, excepciones).
> - **Ficha** (`web\app\ficha.js`), la misma en todo el portal:
>   - corregir o quitar la clasificación manual;
>   - agregar, cambiar o quitar la excepción de salud;
>   - confirmar un renombre;
>   - agregar o quitar de seguimiento;
>   - ver la historia completa (versiones con sus cambios y atributos) y las alertas del tag.
>   - Cada formulario valida antes de enviar.
> - **Cambios y alertas** (`vistas\alertas.js`): pendientes, revisadas o todas; filtro por tipo y texto; detalle desplegable con enlaces a la ficha de cada tag; selección de varias y «Marcar como revisadas» con comentario obligatorio.
> - **Administración** (`vistas\admin.js`): estado de la conexión a HISTORIAN03, las tres tareas diarias con «Revisar ahora», las últimas revisiones, la lista de seguimiento (pasa a Gráficas en T4) y la bitácora de consultas.
> - **Se retiró `/catalogo`:** redirige a `/#/tags`. Se borraron `web\catalogo.html`, `web\pestanas.html` y `web\integracion.js`, y el Taller ya no lleva dentro las pestañas «Catálogo vivo» y «Gráficas». La API `/api/catalogo/*` no cambió.
> - Frontend en módulos: `comun.js` (utilidades y avisos), `ficha.js`, `traza.js` (cascarón) y `vistas\*.js`.
>
> **Etapa T3 (24-11-2026): Arquitectura.**
> - **Vista Arquitectura** (`web\app\vistas\arquitectura.js`): árbol por central HISTORIAN03 → nodo IDAS → IOServer → topic → equipos y sensores, con filtro de texto; a la derecha, el detalle del nodo con su cadena de pasos.
>   - Hasta el topic, el árbol sale solo del catálogo vivo. Cada topic muestra sus tags, los que tienen problemas de datos y cuántos tienen camino.
>   - **Equipos y sensores, cargados a mano** (registro común, `Senales\Arquitectura.cs`, esquema v8: `arquitectura.equipo` y `arquitectura.tag_equipo`):
>     - se cuelgan de un topic o de otro equipo; un sensor no tiene nada debajo;
>     - llevan tipo, nombre, marca, modelo, serie, dirección, ubicación y notas, con quién y cuándo;
>     - se mueven y editan sin formar ciclos, y no se borran si tienen algo debajo.
>   - Desde el topic se indica de qué equipo o sensor sale cada tag (varios a la vez). Un tag sin equipo asignado no tiene «camino»: Situación los cuenta en «Ordenar en TRAZA».
>   - Estas tablas **entran al respaldo portátil**. Probado de ida y vuelta (exportar → importar en una base temporal): copia idéntica.
> - **Calibraciones desde el Gestor CT** (`Senales\Calibraciones.cs`), **solo lectura por su API**, con la cuenta de Windows del proceso:
>   - estado de los 261 tags de temperatura (caché de 5 min): `GET /api/calibraciones/tags`;
>   - detalle de un tag: `GET /api/calibraciones/tag/{tid}`;
>   - una prueba con sus puntos y muestras: `GET /api/calibraciones/prueba/{id}`.
>   - **Para producción:** la cuenta de servicio de TRAZA necesita acceso de administrador en el Gestor CT hasta T6.
> - **Ficha:** el origen muestra el camino completo hasta el equipo y el sensor, con el enlace «Ver en Arquitectura». La sección Calibración muestra el sensor instalado, el estado, la última aprobada y el vencimiento, y las pruebas. Cada prueba abre su gráfica (referencia del pozo, sensor y consigna en el tiempo) y su tabla de puntos.
> - API (solo administradores): `GET /api/arquitectura`, `/api/arquitectura/topic/{clave}/tags`, `/api/arquitectura/equipos/{id}/tags`, `/api/arquitectura/camino/{tid}`; `POST /api/arquitectura/equipos`, `PUT` y `DELETE /api/arquitectura/equipos/{id}`, `PUT /api/arquitectura/equipos/{id}/tags`, `DELETE /api/arquitectura/tags/{tid}`. Se retiró `/api/situacion/origen` (lo reemplaza `camino`).
>
> **Etapa T4 (24-11-2026): Gráficas propias** (`web\app\vistas\graficas.js`).
> - Buscador de tags dentro de la gráfica (cada palabra en cualquier campo), hasta 8 tags con color propio. Cada tag abre su ficha.
> - Rangos 1 h, 6 h, 24 h, 7 d, 30 d o personalizado (hasta 1 año), y tiempo real (Live cada 5 s, compartido; se detiene al salir del área o al ocultar la pestaña).
> - Un eje por unidad, promedio con banda mínimo–máximo, MinEU y MaxEU, y tramos con datos malos o sin datos sombreados (el umbral de hueco se ajusta al paso de los puntos).
> - Zoom con la rueda y la barra inferior. El cursor muestra todos los valores en el mismo instante y los eventos cercanos.
> - **Marcas sobre la línea de tiempo**: cambios de configuración, alertas y pruebas de calibración del Gestor CT (`GET /api/graficas/marcas?tids=&desde=&hasta=`, `Senales\Marcas.cs`). Debajo, «Eventos en el rango»: al tocar uno, la gráfica se acerca a ese momento.
> - **Resumen del rango** por tag: último valor, mínimo, máximo, promedio y % de datos buenos.
> - Vistas guardadas (formulario propio, sin ventanas del navegador), exportar CSV (Excel en español) y PNG, pedidos a la cola y **lista de seguimiento**, que pasa aquí desde Administración.
> - **Se retiró `/graficas`:** redirige a `/#/graficas` y conserva los parámetros, así que los enlaces viejos siguen sirviendo. Se borró `web\graficas.html`. ECharts se sigue sirviendo en `/graficas/echarts.min.js`.
>
> **Etapa T5 (24-11-2026): Taller de nombres aislado y acceso.**
> - **`/taller`** muestra solo el **Taller de nombres**: estructura y diccionarios, clasificación de los tags y revisión de cambios. Conserva los borradores por persona.
>   - Lo hace `web\taller.js`, que el servidor agrega a la página después de `</main>` sin modificar el archivo de la página.
>   - Arriba del Taller hay una franja de **documentación**:
>     - la base del renombre: nomenclatura actual, Propuestas 1 y 2, anexos;
>     - la situación al 29-10-2026 en la que se basaron: resumen, arquitectura, centrales, diccionario, diagnóstico.
>   - Cada documento tiene «Volver al Taller de nombres». Ya no son pestañas principales.
>   - El reporte original sigue sin cambios en `Tags_Historian\reportes\` como documento del 29-10.
> - **Administración › Acceso:** quién entra a TRAZA.
>   - Muestra el Owner, que está en la configuración, y los administradores, que están en `p3_config/admins`, la misma lista que usa el Taller.
>   - El Owner agrega con la cuenta de Windows o el correo (acepta `DOMINIO\cuenta`) y quita. Los demás administradores la ven sin poder cambiarla.
> - `/api/portal` agrega `correo`, `uid`, `owners` y `dominio`.
>
> **Etapa T6 (24-11-2026): el Gestor CT dentro de TRAZA.** El Gestor CT quedó congelado en `main` (decisión del responsable).
> - Su servidor se mudó a `Traza\Calibraciones\` con su historia y es el **módulo Calibraciones** (`ModuloCalibraciones.cs`): página en `/ct/` y API en `/ct/api/…`. En el portal, el área Calibraciones lo muestra en el mismo servidor.
> - **Una sola aplicación, dos bases:**
>   - `GestorTags`, sección `Gestor`;
>   - `GestorCT`, sección `GestorCT` del mismo `appsettings.json`.
>
>   Cada módulo conserva su esquema, sus respaldos y sus roles. La identidad del módulo va en `ctx.Items["uct"]`. Unirlas en una sola base queda para el paso a producción, si se decide.
> - El JSON de la aplicación es `snake_case`, como siempre lo usó el Gestor CT. Las dos respuestas de TRAZA con nombres compuestos (`/api/yo`, `/api/portal`) indican su propio formato.
>   - **Verificado** contra TRAZA antes de T6 (commit `7c1559f`, en el puerto 5071, misma base): las 37 rutas comparadas responden igual byte a byte. Solo cambió `app/traza.js`, a propósito.
> - **Gestor CT verificado:** 854 respuestas GET capturadas del original (5092) y del módulo (5070/ct) sobre `GestorCT_prueba`; las 853 comparables, iguales.
> - El `GrupoPermitido` de TRAZA no se aplica en `/ct`: los técnicos entran ahí desde la Estación con los roles del módulo.
> - Comandos del módulo: `ct-exportar` y `ct-importar-respaldo` (`ct-migrar-sqlserver` y `ct-verificar` se quitaron el 14-12-2026, junto con SQLite).
> - `Gestor:Calibraciones` (lectura de calibraciones para la ficha y las gráficas) apunta a `…/ct`. La Estación de la rama apunta a `http://localhost:5070/ct`.
>
> **Usuarios centrales y barra superior (25-11-2026, publicado en producción a las 08:40; registro en `..\docs\PASO_A_PRODUCCION.md`).**
> - **Un solo lugar para los usuarios:** Administración › **Usuarios y permisos** (`/api/acceso`). Reemplaza la lista de Calibraciones y el botón «Acceso» del Taller.
>   - **Dos perfiles:** *Administrador* (todo TRAZA; en Calibraciones aprueba pruebas) y *Técnico* (Calibraciones y el Taller, sin aprobar). Cualquier otra cuenta del dominio entra solo al Taller de nombres.
>   - Solo el Owner da o quita *Administrador*; nadie cambia su propio perfil ni el del Owner. Cada cambio queda en la bitácora (`acceso.cambio`).
>   - Base: esquema v9, `acceso.persona` y `acceso.cambio` (`Nucleo\Acceso.cs`). Entran en el respaldo portátil.
>   - **Carga inicial** (una vez, al arrancar): administradores de `p3_config/admins`, usuarios del Gestor CT con su rol y las personas del Taller (sin perfil).
>   - **Calibraciones** toma el rol de la lista central (`RolCentral`) y su tabla `usuarios` se sincroniza sola. `PUT`/`DELETE /ct/api/usuarios` responden 409.
>   - **Taller:** `p3_config/admins` se arma con los administradores centrales; escribirlo responde 409.
>   - **Grupos de AD (opcional):** sección `Acceso` (`GrupoAdministradores`, `GrupoTecnicos`). Con autenticación de Windows, `IsInRole` resuelve grupos anidados. Gana el perfil mayor entre el grupo y la lista.
>   - Para que «cualquier cuenta del dominio» entre al Taller, `Gestor:GrupoPermitido` debe quedar vacío.
> - **Barra superior global:** marca, dónde se está, búsqueda (Ctrl+K), campana de alertas, tema y menú de usuario (perfil, origen, «Usuarios y permisos», versión).
>   - El menú lateral se pliega y lo recuerda. Cada perfil ve solo sus áreas; una dirección no permitida lleva a la primera permitida.
>   - Calibraciones y el Taller, dentro del portal, siguen el tema de TRAZA (`?tema=` y mensajes) y ya no muestran su marca, su usuario ni su botón de tema.
> - **Probado** en 5070 con `GestorTags_prueba`/`GestorCT_prueba` y usuarios simulados: Owner, administrador no Owner, técnico y cuenta sin perfil, en la API y en la página.
>
> **Paso a producción: HECHO el 25-11-2026 a las 07:46.** TRAZA corre en http://localhost:5080 desde `Traza\publicar` (PID 30860 desde la publicación del 25-11-2026, 08:40), en lugar del Gestor de Tags y del servidor del Gestor CT. La guía y el registro están en [`..\docs\PASO_A_PRODUCCION.md`](../docs/PASO_A_PRODUCCION.md).
> - `appsettings.Produccion.json` tiene la configuración de esta PC: entorno `Produccion`, puerto 5080, bases reales, HISTORIAN03 activo y las carpetas de siempre.
> - Scripts en `produccion\`:
>   - `arrancar.ps1`, con `-Ensayo` para el puerto 5079 y las copias `_ensayo`;
>   - `detener.ps1`;
>   - `capturar.ps1`, que captura y compara respuestas.
> - **Ensayo general:** 18 de 18 respuestas del Gestor de Tags y 843 de 843 del Gestor CT, iguales a la producción actual.
> - En el resto de este documento, «Gestor» y el puerto 5080 se refieren al Gestor de Tags real, que corre desde `main`. Los comandos de la rama `portal` se ejecutan con `Traza.exe` o `dotnet run --` en `Traza\`.

Gestor de Tags con base de datos propia. **Desde el 17-11-2026 esta es la única versión:** la de claude.ai quedó retirada y ya no se importa nada de allá.

- **Base propia en SQL Server**, base `GestorTags` (desde el 23-11-2026; etapa 1 de la arquitectura nueva, ver *Base en SQL Server* más abajo). La conexión rechaza cualquier servidor cuyo nombre contenga "HISTORIAN".
  - **Solo SQL Server desde el 14-12-2026.** Se quitó el motor SQLite (`Gestor:Motor`, `Gestor:BaseDatos` y el comando `migrar-sqlserver`).
- **Desde la etapa 2 lee HISTORIAN03, solo con SELECT de configuración**, una vez al día y a través del gobernador de consultas (ver *Catálogo vivo* más abajo). Nunca escribe en el Historian.
- La página es `reportes\Reporte_Situacion_Actual_Tags.html` sin cambios. El servidor le agrega `web\claude-local.js`, que ofrece la misma interfaz que claude.ai: base de datos, usuario y avisos en tiempo real.
- Cada persona entra con su **cuenta de Windows**. No hay contraseñas nuevas.

## Una sola página

Todo se usa desde **http://localhost:5080**, la página del Gestor de Tags. Para los administradores, el servidor le agrega dos pestañas al final:

- **Catálogo vivo:** resumen de las revisiones, alertas, catálogo con historia y salud, lista de seguimiento y bitácora de consultas.
- **Gráficas:** historia, tiempo real, rangos largos, exportar y vistas guardadas.

Cómo funciona:
- Se agregan al entregar la página: el archivo del reporte no se modifica. Llevan `data-adm`, así que solo las ven el Owner y los administradores.
- Muestran `/catalogo` y `/graficas` sin su encabezado y con el tema claro u oscuro del reporte (`web/pestanas.html` y `web/integracion.js`).
- «Graficar», desde una ficha del catálogo, salta a la pestaña Gráficas.
- El tiempo real se pausa al cambiar a otra pestaña.
- Las direcciones `/catalogo` y `/graficas` siguen funcionando solas, por ejemplo para abrirlas en otra ventana.

## Requisitos

- .NET 10 (SDK para compilar; en el servidor alcanza el *ASP.NET Core Runtime 10*).
- Paquetes NuGet:
  - `Microsoft.AspNetCore.Authentication.Negotiate`, versión 10.0.15, sin vulnerabilidades conocidas al 12-11-2026 (`Microsoft.Data.Sqlite` se quitó el 14-12-2026);
  - `Microsoft.Data.SqlClient` 7.1.2, agregado el 20-11-2026 para SQL Server.
- SQL Server 2017 o posterior. En esta PC hay un **SQL Server 2022 Express** (instancia predeterminada `localhost`).

## Uso en esta PC

| Comando | Qué hace |
|---|---|
| `powershell -File Traza\iniciar.ps1` | Rama `portal`: inicia TRAZA en http://localhost:5070 con la base de **prueba** (`GestorTags_prueba`), sin consultas a HISTORIAN03 y con entrada por la cuenta de Windows |
| `powershell -File Traza\iniciar.ps1 -Desarrollo` | Igual, con un usuario fijo (solo desde esta PC). Con `?usuario=otro` se prueba como otra persona |
| `powershell -File Tags_Historian\gestor\iniciar.ps1` | Rama `main`: el Gestor de Tags real (5080, base `GestorTags`) |

Por defecto el servidor escucha **solo en esta PC** (`localhost`). Para que entren otras personas por la VPN hay que:

1. cambiar `Urls` en `appsettings.json` a `http://0.0.0.0:5080`;
2. abrir el puerto en el firewall de Windows.

Las dos cosas requieren autorización de TI.

## Configuración (`appsettings.json`, sección `Gestor`)

| Clave | Para qué |
|---|---|
| `Autenticacion` | `Windows` (normal) o `Desarrollo` (usuario fijo, solo localhost) |
| `Pagina` | Ruta del HTML del reporte |
| `ConexionSql` | Cadena de conexión de SQL Server. Ejemplo: `Server=localhost;Database=GestorTags;Integrated Security=true;TrustServerCertificate=true;Encrypt=false` |
| `Respaldos` | Carpeta de respaldos |
| `RespaldosConservar` | Cuántos respaldos diarios se guardan (14) |
| `Owners` | Cuentas de Windows con rol Owner. Los perfiles (Administrador, Técnico) se asignan en Administración › Usuarios y permisos |
| `Usuarios` | Nombre visible y, si corresponde, el `uid` que la persona tenía en claude.ai (así conserva su bitácora y borradores) |
| `Nombres` | Nombres de personas que trabajaron en claude.ai, para mostrarlos en la bitácora |
| `GrupoPermitido` | Opcional: grupo de Active Directory autorizado (p. ej. `COOPELESCA\GG_GestorTags`). Vacío = cualquier cuenta del dominio (necesario para que todos entren al Taller) |
| `Acceso:GrupoAdministradores`, `Acceso:GrupoTecnicos` | Opcional (sección `Acceso`, fuera de `Gestor`): grupos de AD cuyos miembros reciben ese perfil sin anotarlos en la lista |
| `Historian:Activo` | `true`: la revisión diaria lee HISTORIAN03. `false`: no se consulta nada |
| `Historian:Servidor`, `Historian:Base` | `HISTORIAN03` y `Runtime` |
| `Historian:Simulacion` | Carpeta con una foto JSON que reemplaza al Historian (solo para pruebas). Vacío = el Historian real |
| `Historian:RevisarCadaMin` | Cada cuántos minutos se revisa si toca la revisión diaria (15) |
| `Historian:ZonaHoraria` | Zona de las fechas `DateCreated` del Historian, que vienen en hora local (`Central America Standard Time`, UTC−6) |
| `Historian:SaludPlazoHoras` | Horas sin cambios para que un analógico cuente como "sin actualizar" (24) |
| `Historian:CacheMaxFilas` | Tope de la caché de gráficas, en filas (100 millones ≈ 3 GB). Al pasarlo se borran los tramos usados hace más tiempo |

## Reglas de acceso (iguales a claude.ai)

- `p3_config` solo la modifica el Owner.
- `data/users/<id>` (borradores) solo los ve y modifica su dueño.
- El resto lo leen y escriben las personas autenticadas. La página decide qué ve cada rol.

## Respaldos

- **Automáticos:** en `datos\respaldos\`, cada vez que el último respaldo tiene 24 h o más.
  - Se revisa al iniciar y cada 30 min, según la hora real del archivo. Así funciona aunque la PC pase la noche en reposo. Desde el 23-11-2026; antes se esperaban 24 h seguidas, que el reposo no contaba, y no hubo respaldos del 20 al 22 de noviembre.
  - Los archivos con fecha futura (reloj adelantado) no cuentan como último respaldo.
  - Formato: `gestor_AAAAMMDD_HHMM.json.gz`, un respaldo portátil. Se restaura con `importar-respaldo` en cualquier SQL Server 2017 o posterior.
  - Se conservan los `RespaldosConservar` (14) más recientes.
- **Manual:** el Owner puede descargar `http://localhost:5080/api/respaldo` (JSON con todo).
- La tabla `cambios` registra cada escritura: quién, cuándo, qué documento y de qué tipo.

## Migración desde claude.ai (histórico, ya no se usa)

El corte final se hizo el 17-11-2026 con `datos\import_claude_20261117`. **No volver a importar con `--reemplazar`:** borraría todo lo que se haya editado aquí desde entonces. Los ID de los tags no se pierden, porque viven en otra tabla.

Así se hizo:

1. Exportar las colecciones a una carpeta `<carpeta>\<colección>\<id>.json`. Así se hizo el 12-11-2026 en `datos\import_claude_20261112`: 4,952 documentos.
2. Importar:

   ```powershell
   dotnet run -- importar <carpeta> --reemplazar
   ```

   Sin `--reemplazar` no importa si la base ya tiene datos.

**El día del cambio** se repite la exportación y la importación, para no perder lo que se haya trabajado en claude.ai mientras tanto. Los borradores privados de otros usuarios no se pueden exportar, porque cada uno solo ve los suyos: conviene que cada persona envíe sus cambios antes del corte.

## Base en SQL Server (etapa 1 de la arquitectura nueva)

La aplicación crea sola la base la primera vez. La base nueva:
- usa la intercalación `Modern_Spanish_CI_AS`;
- tiene nivel de compatibilidad 140 (SQL Server 2017), para poder mudarla a cualquier instancia;
- usa recuperación simple, lecturas en instantánea y `AUTO_CLOSE` desactivado.

| Esquema | Tablas | Contenido |
|---|---|---|
| `gestion` | `docs`, `cambios`, `usuarios`; `alerta` (etapa 2) | Lo mismo que el archivo SQLite: documentos de la página, bitácora y usuarios. Además, las alertas de cambios |
| `catalogo` | `tag`; `tag_historian`, `tag_version`, `infra_version`, `clasificacion` (etapa 2) | El ID estable de cada tag (`TG-000123`), su estado frente al Historian, su historia y su clasificación |
| `operacion` | `version_esquema`; `consulta`, `tarea` (etapa 2) | Versión del esquema (hoy 2), bitácora de consultas a HISTORIAN03 y última corrida de cada tarea |
| `ingesta` | `corrida`, `foto` (etapa 2) | Cada revisión y la foto cruda de la configuración (90 días) |
| `series` | (vacío) | Se llena en las etapas 4 y 5 |

Las rutas e IDs se comparan exacto (intercalación binaria), igual que en el archivo SQLite original: al pasar a SQL Server la API v1 respondió byte por byte igual.

**Comandos** (se ejecutan con `dotnet run --` o con el ejecutable publicado; no levantan la web):

| Comando | Qué hace |
|---|---|
| `exportar <archivo.json.gz>` | Respaldo portátil de la base configurada |
| `importar-respaldo <archivo> [--reemplazar]` | Carga un respaldo portátil en SQL Server y lo verifica. Sirve para mudar la base de la PC a la instancia de TI |

Sin `--reemplazar`, ninguna carga escribe en una base que ya tenga datos.

**Paso del Gestor real a SQL Server (hecho el 23-11-2026):**
1. Se detuvo el Gestor.
2. Se guardó una copia de `datos\gestor.db` en `datos\respaldos\antes_sqlserver_20261123\`.
3. `migrar-sqlserver` copió todo a `GestorTags`: 4.955 documentos, 9.908 cambios y 4.869 IDs. La verificación salió idéntica en todo.
4. Se puso `Motor = SqlServer` y se inició el Gestor.
5. Se comparó la API: `/api/v1/tags` con sus filtros, un tag, `/api/respaldo` y `/api/yo` responden igual que antes. Solo cambia `generado`, que es la hora del pedido. El Gestor CT sincronizó sus 261 tags sin problemas.

`datos\gestor.db` quedó intacto y no se volvió a usar. El 14-12-2026 TRAZA dejó de soportar SQLite: ya no hay vuelta atrás a ese motor.

**Base de prueba:** `GestorTags_prueba` es una copia del 20-11-2026 que ya tiene escrituras de prueba. `iniciar.ps1 -Desarrollo` la usa sola. A mano:

```powershell
$env:Gestor__ConexionSql='Server=localhost;Database=GestorTags_prueba;Integrated Security=true;TrustServerCertificate=true;Encrypt=false'
```

## Catálogo vivo (etapa 2 de la arquitectura nueva)

La página es **http://localhost:5080/catalogo**, y solo entran los administradores: el Owner y las cuentas de `p3_config/admins`.

**En el Gestor real desde el 23-11-2026, 10:13.**
- La línea base corrió sola al minuto de iniciar, con la VPN conectada. Hizo 9 consultas, la más lenta de 711 ms, y dio las mismas cifras que la prueba.
- La API v1 y `/api/respaldo` siguen idénticas a las de antes del despliegue.
- El Gestor CT sincronizó sus 261 tags.

### Qué hace

Una vez al día lee la **configuración** de HISTORIAN03, la compara con el catálogo y:

- guarda una foto cruda de cada tag, topic, IOServer, nodo IDAS y unidad (`ingesta.foto`, 90 días);
- guarda la historia de atributos de cada tag con vigencia desde–hasta (`catalogo.tag_version`) y la de topics, IOServers, nodos IDAS y unidades (`catalogo.infra_version`);
- detecta altas, bajas, renombres y cambios de configuración y de adquisición, y genera **alertas agrupadas por topic** (`gestion.alerta`):
  - los tags `Sys*` entran al catálogo y a su historia, pero no generan alertas;
  - las alertas quedan **pendientes** hasta que un administrador las marca como revisadas, con un comentario obligatorio;
- clasifica cada tag por central, unidad y sistema (`catalogo.clasificacion`):
  - si tiene ficha con ruta, usa lo decidido en la ficha (origen `ficha`);
  - si no, la deduce de lo que dicen las fichas sobre el mismo topic, el mismo inicio de nombre o las mismas palabras (origen `auto`), y guarda la regla que aplicó;
  - la corrección manual desde la página manda siempre (origen `manual`);
  - el nivel *equipo* queda vacío hasta que exista una lista de equipos.

**Todos los tags tienen `TG-`**, también los que no tienen ficha. Esos tags no aparecen en la API v1, que sigue siendo la de las fichas y responde igual que antes.

### Cuándo corre

- Cada 15 min, la aplicación revisa si la última revisión correcta tiene 24 h o más (hora real) y si HISTORIAN03 responde: abre el puerto 1433, sin hacer ninguna consulta.
  - Si las dos cosas se cumplen, lanza la revisión. Mientras el Gestor viva en esta PC, eso ocurre al encenderla con la VPN conectada.
- Botón **Revisar ahora** en la página.
- Comando: `revisar-catalogo`.

### Protección de HISTORIAN03 (gobernador, `Historian.cs`)

- Solo las plantillas SELECT escritas en `Plantillas`, sin SQL de usuarios: `Tag`, `AnalogTag` + `EngineeringUnit`, `DiscreteTag` + `Message`, `StringTag`, `Topic`, `IOServer`, `IODriver` y `EngineeringUnit`. `TagHistory` solo se lee para la línea base. Todas llevan TOP.
- Cada plantilla pasa por la **misma guardia** de `sql\ejecutar_consulta.ps1`, al iniciar y antes de cada envío.
- 2 consultas a la vez como máximo; 30 s de tiempo límite.
- Cada consulta corre dentro de una transacción que se deshace al terminar.
- Sin reintentos: tras 5 fallas seguidas, pausa de 5 min.
- Si responde lento, alarga las pausas.
- Conexión con `ApplicationIntent=ReadOnly` y `Application Name=GestorTags`.
- **Bitácora** de cada consulta (`operacion.consulta`, 1 año), visible en la página. Desde el 26-11-2026 (esquema v10) anota también tags, horas-tag (tags × horas pedidas), espera por cupo y tipo de origen.
- **Réplica (piloto, 26-11-2026)**: copia casi en tiempo real de una central (CUBU) en el esquema `replica`. Estado actual de `Live` cada 15 s; historia `Delta` cada 5 min en lotes de 50 tags, con un tope de 30 horas-tag/min; repaso cada hora; verificación nocturna por conteo. Frenos: las personas primero, salud del Historian, pausa del gobernador, pausa manual. Apagada salvo `Replica:Activo = true`. Diseño: `docsDISENO_PILOTO_REPLICA_CUBU.md`.
- **Sondeo de salud** (26-11-2026, aprobado: una vez por minuto): `Live` de 38 tags de sistema del Historian (`SysTagHoursQueried`, CPU por servicio, disco, memoria, caché, errores, espacio). Una fila por minuto en `operacion.salud_historian` (90 días); si falla, vuelve a probar a los 15 min. Administración › **Carga y salud de HISTORIAN03** compara la carga de TRAZA con la de todos los clientes. Plan: `docsPLAN_MEDICION_HISTORIAN.md`.
- Una revisión son 8 consultas de configuración, de 20 ms a 250 ms cada una (medido el 23-11-2026).

### Línea base (primera revisión)

- Enlaza cada `TG-` de las fichas con su tag por nombre. Los nombres con la Ñ o el ° dañados en la exportación del 29-10 se enlazan por coincidencia tolerante.
- Los tags sin ficha reciben un `TG-` nuevo.
- Las fichas cuyo tag ya está enlazado con otra ficha (por ejemplo, documentos de `p3_cr` o `p3_asg`) quedan como **duplicado**.
- Carga como **historia previa** las versiones que guarda el propio Historian en `TagHistory` (desde abril de 2021), con los tags que ya no existen como **baja** y fecha desconocida.
- No genera alertas.

### Renombres

El Historian no renombra: crea el tag nuevo y borra el viejo. Por eso, cuando un tag desaparece y otro aparece, se emparejan:

1. por la misma clave (`TagId` o `wwTagKey`);
2. por la misma **dirección** (IOServer + topic + ItemName).

Si la dirección no identifica a uno solo (hoy 93 tags comparten 46 direcciones), sale una alerta de **posible renombre**. Un administrador lo confirma en la página, en la ficha del tag nuevo con «Confirmar renombre»: el tag nuevo toma el `TG-` del viejo, y el `TG-` del nuevo queda como `fusionado` y nunca se reutiliza.

### Fechas

Las fechas del Gestor están en UTC. `DateCreated` del Historian viene en hora local del servidor (UTC−6) y se convierte. Esto se comprobó el 23-11-2026: el servidor está en UTC−6 y las altas se concentran entre las 7 y las 17 h.

### Comandos y pruebas

| Comando | Qué hace |
|---|---|
| `revisar-catalogo [--simulacion <carpeta>]` | Una revisión ahora, contra HISTORIAN03 o contra una foto simulada |
| `exportar-foto <carpeta>` | Guarda la foto de configuración de HISTORIAN03 (más `TagHistory`) como JSON, a través del gobernador. Sirve para armar simulaciones |

Prueba del 23-11-2026, sobre `GestorTags_prueba` con la foto real y una copia modificada:

- línea base: 5.258 tags, 4.866 enlazados con su ficha (76 por coincidencia tolerante), 392 sin ficha, 3 fichas duplicadas, y 4.937 versiones previas con 1.920 tags eliminados;
- la copia modificada generó exactamente las 11 alertas esperadas: alta, baja, renombre por dirección, posible renombre, configuración, adquisición, topic modificado y tag que reaparece con su `TG-`. El cambio en un tag `Sys*` no alertó;
- una segunda corrida con la misma foto no generó cambios;
- funcionaron la confirmación de renombre, la corrección manual, el reconocimiento de alertas y el bloqueo para quien no es administrador (403);
- el respaldo portátil incluye el catálogo vivo, y la mudanza de ida y vuelta salió idéntica.

### Novedades de la sincronización (30-12-2026, rama `feature/novedades-sincronizacion`)

Al terminar una lectura de HISTORIAN03 aparece un **modal con lo que cambió**. Lo ven los técnicos y los administradores, en TRAZA y en la Estación.

**Cuándo aparece**
- **«Sincronizar ahora»:** siempre, haya cambios o no. Si no se volvió a leer porque la última lectura fue hace menos de 1 min, el modal lo dice.
- **Lecturas automáticas** (la diaria o «Revisar ahora»): solo si hubo cambios que la persona no ha visto.

**Qué muestra**
- Cuántos tags hay por tipo: nuevos, eliminados, renombrados, posibles renombres, cambios de configuración y cambios de adquisición.
- Los primeros 10 tags de cada tipo, con su valor antes → después.
- Primero van los cambios en los campos que importan: Descripción, Unidad, Mín./Máx. EU, Topic y nombre. Los cambios en otros campos (por ejemplo `ChannelStatus`) se cuentan aparte y se ven con «Ver todos los campos».
- Cuántos tags nuevos llegaron a Temperatura y a Presión, y cuántos salieron de su lista.
- En la Estación, además, los tags que se agregaron o quitaron de la lista de esa PC.
- No incluye las alertas de salud de los datos.

**En TRAZA**
- «Ver en «Cambios y alertas»» abre esa vista filtrada por esas lecturas: `#/alertas?corrida=…`.
- El aviso es **solo informativo**: los tags no son enlaces. Tiene «Ver en «Cambios y alertas»», «Cerrar» y la ✕, y Esc también lo cierra; clic fuera no lo cierra. Al cerrarlo, esas lecturas quedan vistas para esa persona y el aviso no vuelve a salir solo. **No** marca las alertas como revisadas; eso se sigue haciendo en «Cambios y alertas», con comentario.
- «Ver los últimos cambios», en el panel del Historian, vuelve a abrir el modal de la última lectura con cambios.

**En la Estación**
- Es solo un aviso visual: no lleva a ninguna página y no guarda nada en TRAZA.
- La última lectura mostrada se recuerda en el navegador (`localStorage`, clave `estacion-nov-vista`).

**Técnicos**
- Desde esta versión entran a «Cambios y alertas» con el mismo acceso que los administradores, incluido marcar alertas como revisadas.
- Ven la ficha del tag en solo lectura: sin corregir la clasificación, sin excepciones, sin confirmar renombres y sin seguimiento.
- Tags, Situación, Arquitectura y Gráficas siguen siendo solo para administradores.

**Datos**
- No hay datos nuevos del Historian: se leen las alertas que ya guarda cada lectura (`gestion.alerta.corrida`).
- Lo que se copió a Temperatura y Presión queda en el resumen de la lectura: `ingesta.corrida.resumen` → `"copias"`.
- Para eso `SincroTags` de CT y CP acumula los nuevos y los que salieron (`TomarCambios()`). Así no se pierden aunque la copia de cada minuto se adelante.
- Lo único nuevo que se guarda es hasta qué lectura vio cada persona: tabla `gestion.novedad_vista`, **esquema v16**. La primera vez se toma la última lectura, para no mostrarle todo lo anterior.

**API**
- `GET /api/historian/estado`: agrega `novedades`, con `ultima_lectura`, `ultima_con_cambios`, `vista` y `pendientes`. Los dos últimos solo para técnicos y administradores.
- `GET /api/historian/novedades?desde=N` o `?corrida=N`.
- `POST /api/historian/novedades/vista {hasta}`.
- Para la Estación: `GET /cp/api/historian/novedades`, por el puente `/api/cp/…`.
- `GET /api/catalogo/alertas` acepta `corrida=1,2,…`.
- Pasaron de administrador a técnico: `alertas`, `alertas/revisar`, `tags/{tid}`, `situacion/tag/{tid}`, `arquitectura/camino/{tid}` y las consultas de verificación de la ficha.

**Probado el 30-12-2026** en copias de ensayo: TRAZA en el puerto 5086 con `GestorTags_prueba` (sin HISTORIAN03) y la Estación en el 5087.
- Se probaron una lectura automática simulada con cambios, «Sincronizar ahora» con y sin lectura, el error cuando la lectura está desactivada, el enlace filtrado y la vista de técnico (`jmarin`).
- Falta verlo con una lectura real de HISTORIAN03 en producción.

## Salud de los datos (etapa 3)

**En el Gestor real desde el 23-11-2026, 10:42.**
- La primera revisión corrió sola: 4.956 tags en 12 lotes; 4.165 bien, 522 con calidad mala y 269 sin actualizar; 50 alertas.
- Hizo 14 consultas, la más lenta de 2,5 s.
- La API v1 sigue idéntica y el Gestor CT sincronizó sus 261 tags.

Revisa una vez por noche el último valor y la calidad de cada tag en `Live`. Corre después de la revisión de configuración, con la misma regla de 24 h de hora real y VPN. También se lanza con el botón **Revisar salud ahora** de `/catalogo` o con el comando `revisar-salud`.

### Regla (decidida por el usuario el 23-11-2026)

| Tag | Se marca con problema si… |
|---|---|
| Analógico (`TagType` 1, y 7 = resúmenes) | la calidad es mala (`Quality` ≠ 0), **o** el último valor tiene más de 24 h |
| Discreto o texto | la calidad es mala. No cambian si no hay eventos: la mayoría tiene la fecha de la última reconexión (10-09-2026) con calidad buena |
| Cualquiera que no aparezca en `Live` | "sin dato" |

**Excepciones por tag**, en la ficha del tag en `/catalogo`, con motivo obligatorio:
- **otro plazo en horas**, que también sirve para poner plazo a un discreto, por ejemplo una señal de vida;
- **puede quedarse quieto**: solo se revisa la calidad;
- **no revisar**.

Se aplican en la siguiente revisión de salud.

### Alertas

- Una alerta por topic con los tags que **pasaron** a tener problema en esa revisión. Si siguen igual al día siguiente, no se repite.
- Si todos los tags de un topic están mal, el título lo dice: "todo el topic sin datos válidos".
- Cuando un tag se recupera solo, queda marcado como **normalizado** dentro de su alerta. Si se recuperan todos, la alerta queda **normalizada**, pero sigue pendiente hasta que alguien la revise.
- La primera revisión alerta todo lo que ya estaba mal: es la lista inicial para revisar y crear excepciones.

### Consulta a HISTORIAN03 (aprobada por el usuario el 23-11-2026)

`Live` por lotes de topics completos, con unos 500 tags y `TOP 600` por consulta, y 10 s de pausa entre lotes. Pide la hora en UTC (`wwTimeZone = 'UTC'`).

- El único dato variable en el texto de la consulta son los `TopicKey` enteros del catálogo, porque el Historian no acepta variables en `Live`.
- Antes de los lotes se leen los textos de calidad (`QualityMap` y `OPCQualityMap`).
- **Medido el 23-11-2026** (comando `exportar-vivo`, lectura de calibración): 12 lotes de 72 a 564 tags, de 0,4 a 1 s cada uno, 4.952 tags en `Live`, ningún lote al tope.

### Primera foto (23-11-2026, 4.957 tags sin `Sys*`)

| Estado | Analógicos | Discretos y textos |
|---|---|---|
| Bien | 1.323 | 2.859 |
| Calidad mala | 226 | 275 |
| Sin actualizar (más de 24 h) | 269 | — |

Topics completos sin datos válidos:
- `CHDJ_U1_old` y `CHDJ_U2_old` (149 tags, parecen reemplazados por los topics PLG);
- los DECS200, SR489 e ION7550 de Doña Julia;
- `SOLAR_SR_ION8650`;
- los DECS200 de Platanar y Cubujuquí;
- `CHPL_ION7650`, con sus 23 tags sin actualizar.

Kepware tiene 106 de sus 564 tags con problemas.

### Tablas (esquema v3)

| Tabla | Contenido |
|---|---|
| `catalogo.salud` | Estado actual de cada tag: `ok`, `calidad_mala`, `sin_actualizar`, `sin_dato` o `excluido`. Además: desde cuándo, último valor, códigos de calidad, texto, regla y alerta |
| `catalogo.excepcion_salud` | Excepciones por tag: modo, plazo, motivo, quién y cuándo |
| `gestion.alerta.normalizada` | Fecha en que todos los tags de una alerta de salud se recuperaron solos |
| `ingesta.foto` | Además de la configuración, la foto cruda de `Live` de cada revisión (tipo `vivo`, 90 días) |

### Pruebas (23-11-2026, `GestorTags_prueba`)

- **Con la lectura real de `Live` como simulación:** 50 alertas, una por topic, con los totales esperados.
- **Con una copia modificada:**
  - 5 problemas nuevos dieron 2 alertas;
  - la alerta de un topic que se recuperó completo quedó normalizada;
  - las recuperaciones parciales y las excepciones (quieto e ignorar) quedaron marcadas en su alerta;
  - una tercera corrida igual no generó nada.
- **En la página:** las excepciones y "Revisar salud ahora" funcionan.
- **Mudanza** de ida y vuelta: idéntica, con las tablas nuevas.

## Gráficas (etapa 4)

**En el Gestor real desde el 23-11-2026, 14:25.**
- La API v1 y `/api/respaldo` siguen idénticas, y el Gestor CT sincronizó normal.
- Primera gráfica real: 6 h de CUBU_U1_CEG_TEMP_ACEITE en 191 ms. Al repetirla, solo se pidieron los últimos 10 minutos.

La página es **http://localhost:5080/graficas**, solo para administradores. Desde la ficha de un tag en `/catalogo` se llega con «Graficar». La dirección guarda los tags y el rango, así que el enlace se puede compartir.

- **Hasta 8 tags y 24 h por gráfica**, con un valor por minuto:
  - analógicos: promedio, con una banda de mínimo y máximo;
  - discretos: escalones, con el valor de cada minuto.
- Un eje por unidad. Líneas de MinEU y MaxEU, y sombreado de los minutos con datos malos o sin datos.
- Los rangos de más de 24 h se piden a la cola (etapa 5), que desde el 26-11-2026 se procesa al momento.
- La biblioteca de gráficas (ECharts 5.6.1, licencia Apache 2.0) se sirve desde el propio Gestor (`web\echarts.min.js`), sin internet.

### Historia a demanda y caché

Lo ya consultado queda en `series.valor_cache`: una fila por tag y minuto, con compresión de página. `series.tramo_cache` dice qué tramos están completos.

- Cada gráfica pide a HISTORIAN03 **solo el tramo que falta**: una consulta para los analógicos (`AnalogSummaryHistory`) y otra para los discretos (`History` cíclico).
- Los últimos 10 minutos no se dan por guardados, porque pueden llegar datos atrasados.
- Si HISTORIAN03 no responde, se muestra lo guardado con un aviso.
- La caché no entra al respaldo portátil, porque se puede reconstruir.
- Cada 15 min, si pasa de `CacheMaxFilas`, se borran los tramos usados hace más tiempo.

### Tiempo real

- El servidor hace **una sola consulta a `Live` cada 5 s** con la unión de los tags que todos están mirando, con 50 como máximo.
- Se detiene si nadie pidió datos en los últimos 15 s. La página deja de pedir cuando la pestaña queda oculta.
- En la bitácora queda un resumen cada 10 minutos: cuántas consultas, cuántos tags y cuántas personas. Los errores quedan uno por uno.

### Consultas (aprobadas por el usuario el 23-11-2026)

Plantillas `historia_analogica`, `historia_discreta` y `vivo_tags` en `Historian.cs`:
- `TOP 80000` en la historia y `TOP 60` en el tiempo real;
- `wwRetrievalMode = 'Cyclic'`, `wwResolution = 60000` y `wwTimeZone = 'UTC'`.

Los nombres de los tags (del catálogo, con la comilla escapada) y las fechas (formato fijo, 24 h como máximo) se validan en el gobernador antes de entrar al texto, porque el Historian no acepta variables en estas vistas.

**Primera prueba** (consulta 18, por `ejecutar_consulta.ps1`): 1 h de 2 tags de CUBU_U1, con 60 y 61 filas. Tardó 2,4 s con la conexión.

### Pruebas (23-11-2026, `GestorTags_prueba` con HISTORIAN03 real)

| Prueba | Resultado |
|---|---|
| 6 h de 3 tags (2 analógicos y 1 discreto) | 2 consultas, de 41 y 161 ms |
| La misma gráfica otra vez | Sin consultas: todo salió de la caché |
| Rango guardado en parte | Solo se pidieron las 2 h que faltaban |
| Tres personas en tiempo real con tags que se cruzan | 9 consultas a `Live` en 41 s (una cada 5 s, no tres), con la unión de 4 tags |
| Nadie mirando | 0 consultas |

## Seguimiento y rangos largos (etapa 5)

Decidido y aprobado por el usuario el 23-11-2026.

**En el Gestor real desde el 23-11-2026, 18:45.**
- La API v1 y `/api/respaldo` siguen idénticas, y el Gestor CT sincronizó normal.
- La lista empieza vacía.
- Al desplegar, la VPN estaba apagada, así que no se probó una copia real en el Gestor real. La copia se probó en `GestorTags_prueba`.

### Lista de seguimiento

- **Hasta 100 tags**, analógicos o discretos vigentes. Los administradores los agregan desde la ficha del tag en `/catalogo` («Agregar a seguimiento»).
- La pestaña **Seguimiento** muestra, por tag, los días copiados, los que faltan y el último día.
- **Copia diaria**, con las tareas diarias: cada día local completo que falte, de uno en uno, con un valor por minuto. Usa las mismas plantillas de historial de las gráficas, en lotes de **hasta 50 tags × 24 h** y con 10 s de pausa.
- Al agregar un tag se copian sus **últimos 7 días**. Se copian como máximo 40 días por corrida; lo que falte sigue en la siguiente.
- Se conserva **1 año** (`series.valor_seguimiento`). Quitar un tag de la lista detiene la copia; lo ya copiado se conserva hasta cumplir el año.
- También se lanza con **Copiar ahora** o con el comando `copiar-seguimiento`.
- La copia por minuto **no entra al respaldo portátil**: puede ocupar GB y se reconstruye desde HISTORIAN03. Sí entran la lista y los pedidos.

### Gráficas de más de 24 h

- `/graficas` acepta rangos de **hasta 1 año** (botones de 7 y 30 días, o personalizado).
- Esos rangos salen de lo guardado (copia de seguimiento y caché), agrupados de a 5, 15, 60 o 240 minutos según el largo. No se consulta a HISTORIAN03, salvo las últimas 24 h del rango, que se completan con la consulta normal de gráficas.
- Si falta algo, la página lo pide sola a la cola (desde el 26-11-2026, sin aviso ni botón), en tramos de 30 días; el avance va en la línea de estado.

### Cola

- Desde el 26-11-2026 cada pedido se procesa **al momento**, en segundo plano y de uno en uno. Si las consultas a HISTORIAN03 están apagadas o en pausa, el pedido queda pendiente: lo recogen las tareas diarias, después de la copia, o el comando `procesar-cola`.
- Recorre el pedido día por día a través de la caché de gráficas: solo consulta lo que falta, una consulta por día y tipo de tag, con 3 s de pausa (antes 10 s, con la revisión diaria).
- Un pedido igual a otro que sigue pendiente (mismos tags y mismo rango, con 1 h de holgura) no se repite: se devuelve el número del que ya está.
- La lista «Pedidos a la cola» de `/graficas` muestra cada pedido y su avance, y el enlace «Ver» cuando está listo. Mientras haya pedidos en curso, la página revisa su avance cada 4 s (solo la base de TRAZA) y recarga la gráfica cuando termina el suyo.

### Tablas (esquema v5)

`series.seguimiento`, `series.valor_seguimiento` (con compresión de página), `series.dia_seguimiento` y `series.pedido`.

### Pruebas (23-11-2026, `GestorTags_prueba` con HISTORIAN03 real)

| Prueba | Resultado |
|---|---|
| Copia automática de 3 tags de CUBU_U1 | 7 días copiados con 14 consultas (87 a 235 ms) y 30.240 filas (3 × 7 × 1.440) |
| Gráfica de 7 días | Salió de lo guardado, sin faltantes, con 1 punto cada 5 min |
| Rango de 3 días de un tag que no está en seguimiento | Ofreció la cola; el pedido quedó listo con 3 consultas de 24 h (210 a 272 ms) y luego la gráfica salió completa |
| Lista | Rechaza un tag repetido |

## Exportar y vistas guardadas (etapa 6)

**En el Gestor real desde el 23-11-2026, 19:20.**
- La API v1 y `/api/respaldo` siguen idénticas, y el Gestor CT sincronizó normal.
- Las rutas nuevas responden, con 404 para un tag que no existe.

En `/graficas`:

- **Exportar CSV:** los datos de la gráfica, pensados para Excel en español: separador `;`, coma decimal, hora local y marca UTF-8. Lleva una columna por dato (promedio, mínimo, máximo y % bueno de los analógicos; valor y % bueno de los discretos).
- **Exportar PNG:** la imagen de la gráfica a doble resolución.
- **Vistas guardadas:** un conjunto de tags y un rango con nombre (`gestion.vista`), compartido entre los administradores.
  - El rango puede ser relativo (últimas N horas) o fijo.
  - Al guardar con un nombre que ya existe, se reemplaza.

Desde HISTORIAN03, un minuto sin cambios de valor trae promedio pero no mínimo ni máximo. En ese caso el Gestor usa el promedio como mínimo y máximo, porque el valor se mantuvo.

## Pasar al servidor de la empresa

La lista de lo que hay que pedir a TI está en [FICHA_TECNICA_TI.md](FICHA_TECNICA_TI.md), actualizada el 23-11-2026 para la solicitud #500001123. Allí van la cuenta de servicio con lectura de HISTORIAN03, la base SQL Server, IIS o servicio de Windows, DNS, HTTPS y la carpeta de respaldos.

1. Publicar: `powershell -File gestor\publicar.ps1`. Deja en `gestor\publicar\` la aplicación, `web.config` para IIS, `web\` y la página en `pagina\`.
2. Ajustar `appsettings.json` del paquete:
   - `Pagina` = `pagina/Reporte_Situacion_Actual_Tags.html`;
   - `ConexionSql`, `Respaldos` (carpeta de red) y `Urls`;
   - `Historian:Servidor`, si cambia.
3. Mudar la base: `exportar <archivo.json.gz>` en esta PC e `importar-respaldo <archivo>` en el servidor. La carga se verifica sola.
   - La copia por minuto de seguimiento y la caché de gráficas no viajan en el respaldo; se rellenan solas desde HISTORIAN03.
4. Alojarlo de una de dos formas, a definir con TI:
   - **IIS** con el *ASP.NET Core Hosting Bundle 10.0* y la *Autenticación de Windows* activada. El grupo de aplicaciones va con AlwaysRunning y sin tiempo de espera de inactividad.
   - **Servicio de Windows**: la aplicación ya lo admite (paquete `Microsoft.Extensions.Hosting.WindowsServices`). Se registra con `sc.exe create GestorTags binPath= "<ruta>\GestorTags.exe" start= delayed-auto obj= <cuenta de servicio>`.
5. Usar HTTPS con un certificado interno.
6. Comparar la API v1 antes y después, y confirmar que el Gestor CT sincroniza.

## ID estable de cada tag y API para otras aplicaciones

- Cada tag tiene un **ID estable** de la forma `TG-000123`. Se guarda en una tabla separada de los datos del tag: `catalogo.tag` (era `ids_tag` en el archivo SQLite original).
  - Se asigna automáticamente, al iniciar y cuando se crea un tag nuevo.
  - **No cambia** aunque el tag se renombre.
  - **Nunca se reutiliza.** Si el tag se elimina, su ID queda reservado como baja.
- **API de solo lectura**, con la misma autenticación de Windows. La usa, por ejemplo, el Gestor de Calibraciones de Temperatura (Gestor CT).

| Pedido | Respuesta |
|---|---|
| `GET /api/v1/tags` | Todos los tags vigentes, con estos campos: `id`, `tag` (nombre actual en Historian), `nombrePropuesto`, `central`, `descripcion`, `unidad` (de ingeniería, °C), `minEU`, `maxEU`, `estado`, `ruta`, `baja` y `unidadGeneradora` (U1, U2 o COM, de la clasificación del catálogo; desde el 28-11-2026, la usa Calibraciones para separar los tags por unidad) |
| `GET /api/v1/tags?unidad=°C&central=CHDJ&q=texto` | Los mismos datos con filtros opcionales. Con `incluirBajas=true` también salen los tags eliminados |
| `GET /api/v1/tags/TG-000123` | Un solo tag |
| `GET /api/v1/tags/TG-000123/versiones` | Etapa 6. La historia de sus atributos: cada versión con su vigencia desde–hasta, su origen (revisión diaria o historia del Historian), sus atributos y qué cambió |
| `GET /api/v1/tags/TG-000123/serie?desde=&hasta=` | Etapa 6. Valores guardados en el Gestor (seguimiento y caché de gráficas): `promedio`, `minimo`, `maximo` y `porcentajeBueno`. Hasta 24 h, un punto por minuto; rangos más largos, agrupados (hasta 1 año). Las fechas van en ISO UTC o en milisegundos. **No consulta HISTORIAN03**; los tramos no guardados vienen en `faltan` |
| `GET /api/v1/tags/TG-000123/vivo` | Etapa 6. El último valor leído en tiempo real, si alguien lo está mirando (`fuente: tiempo_real`). Si no, la hora y la calidad del último valor según la revisión de salud diaria (`fuente: revision_salud`) |
| `GET /api/v1/cambios?desde=` | Etapa 6. Cambios detectados en la configuración desde una fecha (por defecto, 7 días): altas, bajas, renombres, configuración y adquisición, con su detalle |
| `GET /api/v1/alertas?estado=pendiente\|revisada\|todas` | Etapa 6. Las alertas (de cambios y de salud), con su estado |

Las rutas nuevas aceptan cualquier `TG-`, también los tags sin ficha. La lista `/api/v1/tags` sigue siendo la de las fichas, igual que antes.

- La unidad se normaliza. En la exportación de Historian se perdió el `°` (aparece como `�C`); la API lo entrega como `°C`.
- Las demás aplicaciones **leen esta API. Nunca abren la base del Gestor directamente.**

## Pruebas

En modo desarrollo, `http://localhost:5080/?prueba=general` ejecuta `datos\pruebas\general.js`, que revisa:

- el rol del usuario;
- la carga de datos;
- los avisos en tiempo real;
- que se guarde una ficha.

El resultado queda en `<pre id="RESULT">`. Este modo no existe con `Autenticacion = Windows`.
