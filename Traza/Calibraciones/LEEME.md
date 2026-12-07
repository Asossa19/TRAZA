# Gestor CT · servidor central (módulo Calibraciones de TRAZA)

> **Desde el 24-11-2026 (TRAZA T6), este código es el módulo Calibraciones de TRAZA.** Ya no es una aplicación aparte; la versión de `main` en `GestorCT\Servidor\` quedó congelada.
> - Corre dentro de TRAZA (`..\Traza.csproj`, `ModuloCalibraciones.cs`):
>   - la página está en **`/ct/`** y la API en **`/ct/api/…`**, con las mismas rutas y respuestas de antes, solo que con el prefijo `/ct`;
>   - en el portal se abre desde el área **Calibraciones**.
> - Configuración en la sección **`GestorCT`** del `appsettings.json` de TRAZA. Conserva su propia base (`GestorCT`), sus usuarios y roles (owner, admin, tecnico), sus respaldos y su archivo de informes.
>   - Los tags se sincronizan desde la API v1 del mismo TRAZA (`GestorCT:GestorTags:Url`).
> - Comandos con `Traza.exe` (o `dotnet run --` en `Traza\`): `ct-exportar`, `ct-importar-respaldo`, `ct-migrar-sqlserver` y `ct-verificar`.
> - **Estación:** su `GestorCT:Url` apunta a TRAZA más `/ct`, por ejemplo `http://localhost:5070/ct` en desarrollo.
> - **Verificado el 24-11-2026:** se capturaron las 854 respuestas GET con `pruebas\capturar_api.ps1`, del Gestor CT original (5092) y del módulo (5070/ct), las dos sobre `GestorCT_prueba`. Las 853 comparables salieron iguales.
> - El resto de este documento describe el Gestor CT tal como era. Donde dice 5082 o `iniciar.ps1`, hoy es TRAZA.

Aplicación web con **base de datos propia**, según `GestorCT:Motor`:
- SQL Server Express, base `GestorCT`: **la del servidor real desde el 24-11-2026** (ver *Base en SQL Server*);
- el archivo SQLite original `datos\gestorct.db`.

Guarda los sensores, sus instalaciones en los tags, las pruebas (puntos y muestras), las rondas, los usuarios y una bitácora. La visión general está en `..\LEEME.md`.

- **Nunca abre la base del Gestor de Tags.** Lee su API `GET /api/v1/tags?unidad=°C` con la cuenta de servicio y guarda una copia de referencia en la tabla `tags`.
  - El Gestor CT agrega a esa copia datos propios: `aplica` y `motivo_no_aplica`, por ejemplo para un RTD de estator no extraíble.
  - La sincronización corre al iniciar, cada `SincronizarCadaMin` y con el botón “Sincronizar” (admins).
- **Usuarios:** cuenta de Windows (Negotiate). El owner sale de la configuración. Los admins y técnicos se asignan en la página (Usuarios).

## Páginas

| Página | Para quién | Qué muestra |
|---|---|---|
| Inicio | Todos | Admins: tablero por central (al día, por vencer, vencidos, sin prueba, por aprobar, ronda y avance) y bandeja de pruebas por aprobar. Técnicos: sus rondas con avance y sus últimas pruebas |
| Tags | Todos | Lista por central con sensor, última aprobada, vencimiento y estado. Ficha del tag con historial cronológico de pruebas y de sensores |
| Sensores | Todos | Lista y ficha (datos físicos, dónde estuvo instalado, pruebas) |
| Pruebas | Todos | **Por año y por ronda** (filtros central y estado de la ronda). Primero una carpeta desplegable por año (📁 2026, 📁 2027…; el año es el del inicio de la ronda, así una ronda creada en el Calendario para otro año crea sola su carpeta). Por defecto se abre el año actual. Dentro, cada ronda muestra sus pruebas, cuántas esperan aprobación y el avance aprobado. Al hacer clic se despliega la lista de sus pruebas, y sigue abierta al volver de una prueba. En cada año, «Sin ronda» (fuera de ronda y pruebas libres de ese año). Lo abierto queda en la dirección: al volver de una prueba se ve igual. Los admins tienen además el **Informe general** de cada ronda, con los archivos que el servidor guardó de esa ronda. Detalle de una prueba: gráfica del error con la banda de tolerancia, puntos, patrón, huella SHA-256. Los admins aprueban o rechazan desde aquí. Desde el 24-11-2026 incluye la antigua pestaña «Rondas» |
| Calendario | Admins | **Plan del año**: por central, la 1.ª ronda (enero–junio) y la 2.ª (julio–diciembre), que son completas, más **"Otras rondas"** con el botón **"+ Agregar ronda"** (completa o **puntual**). Calendario mensual de rondas y vencimientos |
| Usuarios | Admins | Roles. Solo el owner asigna administradores |
| Informe | Admins (y cada prueba) | Página imprimible: botón **Imprimir / Guardar PDF**. Hay informe por central (estado actual) y por prueba. El de una ronda es el informe general (desde Pruebas) |

**Tecla Esc:** vuelve a la pantalla anterior, igual que el botón «← …». En Pruebas cierra la última ronda o el último año abierto. Con un diálogo abierto, solo lo cierra; en un campo de texto, solo sale del campo.

## API principal

Todas las respuestas usan **snake_case**.

| Pedido | Qué hace |
|---|---|
| `GET /api/yo` | Usuario y rol |
| `GET /api/tags?central=&q=&estado=` · `GET /api/tags/{tid}` | Tags con su estado de calibración; ficha con instalaciones y pruebas |
| `PUT /api/tags/{tid}/alcance` | Admin: marca si el tag se calibra o no, con motivo |
| `GET/POST /api/sensores` · `GET/PUT /api/sensores/{id}` | Sensores |
| `POST /api/instalaciones` · `POST /api/instalaciones/{id}/retirar` | Instala un sensor en un tag (cierra el anterior) o lo retira |
| `POST /api/pruebas` | **Estación:** envío de una prueba. Responde el acuse `{id, hash, bytes, n_puntos, n_muestras, recibida, estado}`. Reenviar el mismo contenido devuelve el mismo acuse (`repetido: true`); otro contenido con el mismo id da 409 |
| `GET /api/pruebas/{id}/acuse` | Confirmar si el servidor tiene una prueba |
| `POST /api/pruebas/{id}/revisar` | Admin: `{decision: aprobar\|rechazar, observaciones}`. El rechazo exige observaciones. Una prueba revisada no cambia |
| `POST /api/pruebas/{id}/asociar` | Asociar una prueba libre a un tag (y opcionalmente instalar el sensor) |
| `GET/POST /api/rondas` · `PUT/DELETE /api/rondas/{id}` | Rondas por central (`unidad_gen` opcional). Con calendario central, los cambios se guardan en TRAZA (ver «Rondas compartidas») |
| `GET /api/pruebas?estado=&central=&ronda_id=&tid=&sensor_id=&simuladas=&limite=` | Lista de pruebas. `ronda_id=0`: las que no cayeron en ninguna ronda |
| `GET /api/rondas/{id}/informe` | Admin: datos del informe general (solo aprobadas), carpeta de la ronda en el servidor y sus archivos |
| `GET /api/rondas/{id}/descargar` | Admin: .zip con el informe general y el de cada prueba aprobada de la ronda |
| `GET /api/reportes` · `GET /api/reportes/archivo?ruta=[&descargar=true]` · `POST /api/reportes/actualizar` | Admin: lista del archivo del servidor, abrir o descargar un archivo (lo usa el informe general), y reconciliar ahora |
| `GET /api/tablero` · `GET /api/calendario?mes=AAAA-MM` | Tablero y calendario |

## Reglas que el servidor hace cumplir

- **Sensor RTD:** son obligatorios tipo, fabricante, modelo, serie, R0, hilos y clase. La combinación fabricante + serie es única.
- **Instalaciones:** cada tag tiene a lo sumo **un** sensor instalado y cada sensor está en a lo sumo **un** tag (índices únicos parciales). Las anteriores quedan en el historial.
- **Pruebas:** el cuerpo recibido se guarda tal cual, comprimido en `pruebas_crudo`, junto con su huella. Cada intento de envío queda en `envios`.
  - Las simuladas se guardan con estado `simulada`: no se aprueban y no cuentan para el vencimiento.
- **Vencimiento:** última prueba aprobada + `IntervaloDias` (182). El aviso empieza `AvisoDias` (30) antes.
- **Ronda de una prueba:** la ronda de su central cuyas fechas contienen el día de la prueba. Una ronda **puntual** solo toma las pruebas de sus tags. Se recalcula si la ronda se mueve.
- **Tipos de ronda:** **completa** (todos los tags de la central; las semestrales) o **puntual** (solo los tags elegidos, con atajos: rechazadas, vencidos y por vencer, sin prueba). Su avance cuenta solo sus tags, y en sus fechas solo esos tags están "en ronda" para el técnico; los demás se prueban fuera de ronda, con motivo.
- **Sin duplicados:** en una central no puede haber dos rondas con el mismo nombre ni dos rondas abiertas con fechas que se traslapen (tampoco entre una completa y una puntual). Con unidad: no se traslapan dos rondas de la misma unidad, ni una de unidad con una de toda la central.
- **Rondas compartidas (desde el 06-12-2026, fase 1b):**
  - El calendario vive en la base de TRAZA (`gestion.ronda`, `gestion.ronda_tag`, `gestion.ronda_cambio`). Una ronda es un paro: se prueban **todos** los sensores de esa unidad, de temperatura (/ct) y de presión (/cp).
  - Al arrancar, TRAZA importa **una sola vez** las rondas que tenía este módulo, con sus mismos ids (`gestion.ronda_importacion`). Solo si el calendario central está vacío.
  - La tabla `rondas` de este módulo pasa a ser una **copia** con los mismos ids: consultas, informes y la Estación siguen igual. Los `POST/PUT/DELETE /api/rondas` van al calendario central, y al cambiar algo se refrescan las copias de CT y CP.
  - **Unidad** (`unidad_gen`): vacía = toda la central; `U1`, `U2`… o `COM` = solo los tags de esa unidad (en el avance, el informe y la asignación de pruebas).
  - Una ronda con pruebas en cualquiera de los dos módulos no se elimina: se cierra. Al cerrarla queda quién y cuándo (`cerrada_por`, `cerrada_en`); el informe general firma con eso.
  - Al editar una ronda puntual desde aquí se conservan los tags de presión que tenga.
  - Sin SQL Server en TRAZA (motor SQLite), el módulo trabaja como antes, con sus propias rondas.

## Configuración (`appsettings.json`, sección `GestorCT`)

| Clave | Para qué |
|---|---|
| `Autenticacion` | `Windows` (normal) o `Desarrollo` (usuario fijo, solo localhost; la Estación puede mandar `X-Usuario-Dev`) |
| `Motor` | `SqlServer` (el Gestor real, desde el 24-11-2026) o `SQLite` (el archivo original, congelado ese día) |
| `ConexionSql` | Cadena de conexión de SQL Server (con `Motor = SqlServer`): `Server=localhost;Database=GestorCT;Integrated Security=true;TrustServerCertificate=true;Encrypt=false`. Rechaza servidores del Historian y la base del Gestor de Tags |
| `BaseDatos` | Archivo SQLite (con `Motor = SQLite`, o como origen de `migrar-sqlserver`) |
| `Respaldos`, `RespaldosConservar` | Carpeta y cantidad de respaldos diarios que se conservan (30). Ver *Respaldos* |
| `Reportes` | Carpeta del archivo de informes (`datos/reportes`). Ver *Archivo de informes* |
| `NavegadorPdf` | Ruta de `msedge.exe` o `chrome.exe` para generar los PDF. Vacío = se busca Edge y luego Chrome. Ver *PDF de los informes* |
| `Owners`, `Nombres` | Cuentas owner y nombres visibles |
| `GrupoPermitido` | Opcional: grupo de AD autorizado |
| `GestorTags:Url`, `Unidad`, `SincronizarCadaMin` | De dónde se leen los tags y cada cuánto |
| `IntervaloDias`, `AvisoDias` | Intervalo de calibración y aviso |

## Informe general por ronda y archivo de informes

**Regla:** solo cuenta lo que el ingeniero **aprobó**.
- Una prueba realizada que espera revisión no aparece en el informe general ni se guarda en el archivo del servidor. Tampoco una rechazada o una descartada.
- Con `PermitirAprobarSimuladas` (modo práctica), las simuladas aprobadas también cuentan. Se marcan «Simulada» y su archivo va aparte, a `_practica\`.

**Informe general** (Pruebas → «Informe general» de una ronda, o `#/ronda/<id>`), solo para admins. Contiene:
- datos de la ronda (central, tipo, fechas, estado y técnicos);
- totales: tags de la ronda, con prueba aprobada, sin prueba aprobada, cumplen, no cumplen y avance aprobado;
- por tag, cada prueba aprobada: sensor, fecha y tipo, **clase del sensor** y **clase alcanzada** (IEC 60751: AA, A, B, C o «Fuera de clase»; verde si cumple la clase del sensor, rojo si no), resultado, |error| máximo, U máxima (k = 2) y observaciones (las del técnico y las del ingeniero). No lleva técnico ni quién aprobó: va enfocado en la prueba y su resultado;
- los tags que no se calibran, con su motivo, y las firmas.

Botones: **Imprimir / Guardar PDF** y **Descargar PDF**. Este último baja un `.zip` con una carpeta (nombre de la ronda) con el informe general y el de cada prueba aprobada, **en PDF**. Se arma en el momento (también con la ronda abierta): usa los PDF que el servidor ya tiene guardados y genera los que falten. Desde la página, cada fecha abre la prueba. La página y la copia guardada se dibujan con el mismo `wwwroot\informe_ronda.js`.

**Archivo de informes** (`Reportes`, `datos\reportes\`). Lo mantiene el servidor (`Archivo.cs`). Son carpetas del servidor, distintas de las de cada Estación:

| Ruta | Qué guarda | Cuándo |
|---|---|---|
| `<central>\<ronda>\AAAAMMDD_HHMM_<tag>_<id>.json` | La prueba tal como la envió la Estación. Su SHA-256 es la huella del acuse | Al **aprobarla** |
| `<central>\<ronda>\AAAAMMDD_HHMM_<tag>_<id>.html` | Su informe, autónomo: lleva dentro el script, el logo, los datos y las fotos. Se abre sin el Gestor CT e imprime igual que la página | Al **aprobarla** |
| `<central>\<ronda>\AAAAMMDD_HHMM_<tag>_<id>.pdf` | El mismo informe en PDF (A4) | Al **aprobarla** (las aprobadas antes, al iniciar) |
| `<central>\<ronda>\Informe general de la ronda.html` y `.pdf` | El informe general, autónomo, y su PDF. En el HTML cada fecha enlaza al informe de su prueba | Al **cerrar** la ronda. Se rehacen si después se aprueba otra prueba de esa ronda |
| `<central>\Fuera de ronda\…` · `Pruebas libres\…` · `_practica\…` | Aprobadas sin ronda, libres (sin tag) y simuladas | Al aprobarlas |

Cuándo se pone al día:
- al aprobar, al asociar una prueba libre, al crear, mover, renombrar, cerrar o borrar una ronda, al iniciar y cada 30 min;
- a mano, con `POST /api/reportes/actualizar` (la vista «Archivo del servidor» se quitó el 24-11-2026: los archivos de cada ronda se ven y descargan desde su informe general).

Si una prueba cambia de ronda (la ronda se movió o se renombró), sus archivos se mueven a la carpeta nueva y la vieja se borra si queda vacía. El JSON de una prueba aprobada nunca se borra.

**Pruebas del 24-11-2026** en `GestorCT_prueba` (5092) con una copia de los datos:
- Se aprobaron 2 pruebas de «CHAZ 2026-S2» y 1 del 25-11 (fuera de las fechas de la ronda), y se rechazó otra:
  - las aprobadas quedaron en `CHAZ\CHAZ 2026-S2\` y en `CHAZ\Fuera de ronda\`;
  - la rechazada no entró al archivo ni al informe;
  - el JSON guardado tiene la misma huella del acuse.
- Informe general: 29 tags, 3 con prueba aprobada (incluida una simulada del modo práctica), 2 cumplen y 1 no cumple.
- Al cerrar la ronda se guardó el informe general, y se actualizó al aprobar otra prueba después.
- Al renombrar la ronda, todo pasó a la carpeta nueva; al volver al nombre anterior, regresó y la carpeta vieja se borró.
- Las copias guardadas se ven iguales a la página y los enlaces funcionan.

## Respaldos

- **Automáticos**, en `datos\respaldos\`, cada vez que el último tiene 24 h o más.
  - Se revisa al iniciar y cada 30 min, según la hora real del archivo, así que funciona aunque la PC pase la noche en reposo. Desde el 24-11-2026. Antes se esperaban 24 h seguidas, que el reposo no contaba, y por eso no hubo respaldos del 20 al 24-11-2026. Es el mismo arreglo que el del Gestor de Tags.
  - Formato según el motor:
    - con SQLite: `gestorct_AAAAMMDD_HHMM.db`, una copia consistente hecha con `VACUUM INTO`;
    - con SQL Server: `gestorct_AAAAMMDD_HHMM.json.gz`, un respaldo portátil con las 16 tablas, incluidas las fotos y los cuerpos de las pruebas. Pesa unos 0,6 MB con los datos de hoy y se restaura con `importar-respaldo` en cualquier SQL Server 2017 o posterior.
  - Se conservan los `RespaldosConservar` (30) más recientes, contando los dos formatos.

## Base en SQL Server

La aplicación crea sola la base la primera vez y aplica las migraciones pendientes al iniciar. Cada versión queda anotada en `dbo.version_esquema` (hoy: versión 2; la 2, del 28-11-2026, agrega `tags.unidad_gen`: U1, U2 o COM, copiada de TRAZA al sincronizar). La base nueva:
- usa la intercalación `Modern_Spanish_CI_AS`;
- tiene nivel de compatibilidad 140 (SQL Server 2017), así se puede mudar a la instancia de TI (ficha #500001123);
- usa recuperación simple, `AUTO_CLOSE` desactivado y lecturas sin bloqueo (`READ_COMMITTED_SNAPSHOT`), como el modo WAL de SQLite.

Cada sistema tiene **su propia base**: `GestorCT` y `GestorCT_prueba` para el Gestor CT, `GestorTags` para el Gestor de Tags. El Gestor CT se niega a usar una base cuyo nombre empiece con `GestorTags` y cualquier servidor con "HISTORIAN" en el nombre.

**Esquema (`dbo`).** Las mismas 16 tablas, columnas y orden de columnas que el archivo SQLite. Así la API responde **byte por byte igual** con los dos motores. Las decisiones:

| Tema | En SQLite | En SQL Server | Por qué |
|---|---|---|---|
| Enteros y 0/1 | `INTEGER` | `bigint` | La API sigue devolviendo números (`"simulada":0`), no `true/false` |
| Decimales | `REAL` | `float` | Mismo doble de 64 bits |
| Fechas | Texto ISO-8601 | Texto ISO-8601, `nvarchar(40)` con intercalación binaria | Se guardan, comparan y devuelven igual: `AAAA-MM-DD` (rondas, certificados) o `AAAA-MM-DDTHH:MM:SS.fffZ` (UTC) |
| Claves, códigos (`tid`, `central`, `estado`, cuentas) | Comparación exacta | `Latin1_General_100_BIN2` | Mismo orden y misma comparación exacta que SQLite |
| Textos libres (nombres, notas, motivos) | — | Intercalación de la base | Sin distinguir mayúsculas. Reemplaza al `COLLATE NOCASE` de fabricante + serie (sensores) y serie (patrones) |
| Id automático | `INTEGER PRIMARY KEY` | `bigint IDENTITY` | Se conservan los id al importar |
| Muestras | `WITHOUT ROWID` | Clave agrupada `(prueba_id, i)` con compresión de página | Entran por carga masiva (`SqlBulkCopy`) en la misma transacción de la prueba |
| Blobs | `BLOB` | `varbinary(max)` | — |

**Consultas.** Son las mismas en los dos motores. Las que eran propias de SQLite se cambiaron así:
- `INSERT OR IGNORE` se cambió por `INSERT … SELECT … WHERE NOT EXISTS`;
- `ON CONFLICT … DO UPDATE` se cambió por `UPDATE` seguido de `INSERT … WHERE NOT EXISTS`;
- estas cuatro cambian según el motor (`Db.Lim`, `Db.Insertar`, `Db.Nocase`):
  - `LIMIT n` / `OFFSET 0 ROWS FETCH NEXT n ROWS ONLY`;
  - `last_insert_rowid()` / `SCOPE_IDENTITY()`;
  - `||` / `+`;
  - `COLLATE NOCASE` / la intercalación de la columna.

SQL Server no guarda NaN ni infinito. Por eso:
- en los dos motores, un NaN o un infinito que llegue en puntos, descartes o tags queda como NULL (SQLite ya guardaba NaN como NULL);
- sensores y patrones rechazan esos valores.

**Comandos** (`dotnet run -- <comando>` o el ejecutable publicado; no levantan la web):

| Comando | Qué hace |
|---|---|
| `migrar-sqlserver [--desde <archivo.db>] [--reemplazar]` | Copia el archivo SQLite a la base de `ConexionSql` y verifica, tabla por tabla, la cantidad de filas, una huella SHA-256 del contenido y los contadores de identidad. El archivo SQLite se abre **en solo lectura** |
| `verificar [--desde <archivo.db>]` | Repite la comparación sin escribir nada |
| `exportar <archivo.json.gz>` | Respaldo portátil de la base configurada (`Motor`) |
| `importar-respaldo <archivo> [--reemplazar]` | Carga un respaldo portátil en la base de `ConexionSql` y lo verifica. Sirve para mudar la base a la instancia de TI |

Sin `--reemplazar`, ninguna carga escribe en una base que ya tenga datos.

**`pruebas\capturar_api.ps1`** guarda todas las respuestas GET de la API (unas 850) en una carpeta y compara dos capturas. Ignora `ultima` de cada usuario, que cambia en cada pedido, y la versión del servidor. Ejemplo:

```powershell
powershell -ExecutionPolicy Bypass -File pruebas\capturar_api.ps1 -Url http://localhost:5082 -Carpeta datos\api_antes
powershell -ExecutionPolicy Bypass -File pruebas\capturar_api.ps1 -Comparar datos\api_antes,datos\api_despues
```

**Pruebas del 24-11-2026** en `GestorCT_prueba`, con el servidor en 5092 y la Estación en 5091. No se tocaron las bases reales.
1. Copia del respaldo del 20-11-2026 cargada con `migrar-sqlserver`: 2.762 filas, las 16 tablas iguales.
2. La misma copia servida a la vez:
   - con SQLite en 5093 y con SQL Server en 5092: **843 de 843 respuestas idénticas**;
   - con 49 escrituras iguales en los dos (usuarios, sensores con mayúsculas distintas y NaN, instalaciones y traslados, rondas puntuales con choque de nombre y de fechas, patrones, pruebas con 3.000 muestras, repetidas y en conflicto, revisión, asociación, descartes, alcance, calibración del pozo): mismas respuestas, y después **850 de 850 respuestas iguales** sin contar las horas.
3. `exportar` y luego `importar-respaldo --reemplazar`:
   - sin `--reemplazar` se niega;
   - con `--reemplazar` restaura las 5.864 filas, todas iguales.
4. Estación en 5091 contra el servidor en 5092:
   - reenvió sus 10 pruebas reales (acuse con huella verificada);
   - envió 2 pruebas nuevas;
   - el puente `/api/ct/…` responde;
   - la sincronización con el Gestor de Tags trajo 261 tags.
5. Ensayo del corte con los datos reales: `migrar-sqlserver --desde datos\gestorct.db` (solo lectura, con el servidor real corriendo) cargó **2.768 filas, las 16 tablas iguales**, y la API respondió sin errores (844 respuestas).
   - Ojo: el WAL del archivo real cambia cada minuto, porque cada pedido de la Estación actualiza `usuarios.ultima`. El corte se hace con el servidor detenido.

**Paso del Gestor CT real a SQL Server: hecho el 24-11-2026, a las 9:10.**
1. Se capturó la API del servidor real con `capturar_api.ps1` (844 respuestas, `datos\api_antes_sqlserver_20261124`).
2. Se detuvo el servidor (5082). Se copiaron `gestorct.db`, `-wal` y `-shm` a `datos\respaldos\antes_sqlserver_20261124\`; las copias son idénticas byte por byte.
3. `dotnet run -- migrar-sqlserver` cargó **2.768 filas** en `GestorCT`. Verificación: las 16 tablas iguales.
4. Se puso `"Motor": "SqlServer"` y se inició con `iniciar.ps1`.
   - Al iniciar se hizo el primer respaldo `.json.gz`.
   - La sincronización trajo 261 tags.
5. Se comparó la API (`datos\api_despues_sqlserver_20261124`): **842 de 843 respuestas iguales**. Solo cambia la versión del servidor (1.0.0 → 1.1.0). La Estación (5081) siguió conectada: su consulta de cada minuto ya llega a `GestorCT`.

Para el procedimiento en otra instancia, repetir los mismos pasos. `datos\gestorct.db` quedó intacto, pero ya no se actualiza. Para volver atrás, se pone `Motor = SQLite`, pero se pierde lo que se haya escrito en SQL Server desde el cambio.

**Base de prueba:** `GestorCT_prueba` tiene hoy una copia de los datos reales al 24-11-2026. `iniciar.ps1 -Desarrollo` la usa sola.

## PDF de los informes

Los PDF los genera el servidor con el navegador del equipo en modo sin ventana (`Pdf.cs`: Microsoft Edge o Google Chrome con `--print-to-pdf`). Así salen iguales a «Imprimir / Guardar PDF» de la página: A4, con gráficas y fotos.
- Usa un perfil propio (`datos\pdf_perfil`) y una carpeta temporal (`datos\pdf_tmp`). No toca el Edge del usuario.
- Hace una conversión a la vez, de unos 1 a 4 s cada una.
- Si no hay navegador, el servidor sigue funcionando: guarda solo HTML, y «Descargar PDF» avisa que falta el navegador.

## Pasar al servidor de la empresa

Se hace igual que con el Gestor de Tags: IIS con el *ASP.NET Core Hosting Bundle 10*, **Autenticación de Windows habilitada y anónima deshabilitada**, grupo de aplicaciones *AlwaysRunning*, permiso de modificación sobre `datos\` y HTTPS.
- Con `Motor = SqlServer`, la identidad del grupo de aplicaciones necesita además un login en la instancia de TI con `db_owner` sobre `GestorCT`, porque las migraciones crean tablas.
- La base se muda con `exportar` + `importar-respaldo`.
- **PDF:** Windows Server no trae Microsoft Edge. Hay que instalarlo (o Chrome) en el servidor, o indicar su ruta en `NavegadorPdf`. Sin él, los informes quedan solo en HTML.

```powershell
dotnet publish -c Release -o publicar
```

La identidad del grupo de aplicaciones es la cuenta con la que el Gestor CT lee la API del Gestor de Tags. Si el Gestor de Tags usa `GrupoPermitido`, esa cuenta debe pertenecer al grupo.
