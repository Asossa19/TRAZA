# Gestor CT · servidor central

Aplicación web con **base de datos propia** (SQLite, `datos\gestorct.db`). Guarda los sensores, sus instalaciones en los tags, las pruebas (puntos y muestras), las rondas, los usuarios y una bitácora. La visión general está en `..\LEEME.md`.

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
| Pruebas | Todos | Lista y detalle: gráfica del error con la banda de tolerancia, puntos, patrón, huella SHA-256. Los admins aprueban o rechazan desde aquí |
| Calendario | Admins | **Plan del año**: por central, la 1.ª ronda (enero–junio) y la 2.ª (julio–diciembre), que son completas, más **"Otras rondas"** con el botón **"+ Agregar ronda"** (completa o **puntual**). Calendario mensual de rondas y vencimientos |
| Usuarios | Admins | Roles. Solo el owner asigna administradores |
| Informe | Admins (y cada prueba) | Página imprimible: botón **Imprimir / Guardar PDF**. Hay informe por central (estado actual o por ronda) y por prueba |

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
| `GET/POST /api/rondas` · `PUT/DELETE /api/rondas/{id}` | Rondas por central |
| `GET /api/tablero` · `GET /api/calendario?mes=AAAA-MM` | Tablero y calendario |

## Reglas que el servidor hace cumplir

- **Sensor RTD:** son obligatorios tipo, fabricante, modelo, serie, R0, hilos y clase. La combinación fabricante + serie es única.
- **Instalaciones:** cada tag tiene a lo sumo **un** sensor instalado y cada sensor está en a lo sumo **un** tag (índices únicos parciales). Las anteriores quedan en el historial.
- **Pruebas:** el cuerpo recibido se guarda tal cual, comprimido en `pruebas_crudo`, junto con su huella. Cada intento de envío queda en `envios`.
  - Las simuladas se guardan con estado `simulada`: no se aprueban y no cuentan para el vencimiento.
- **Vencimiento:** última prueba aprobada + `IntervaloDias` (182). El aviso empieza `AvisoDias` (30) antes.
- **Ronda de una prueba:** la ronda de su central cuyas fechas contienen el día de la prueba. Una ronda **puntual** solo toma las pruebas de sus tags. Se recalcula si la ronda se mueve.
- **Tipos de ronda:** **completa** (todos los tags de la central; las semestrales) o **puntual** (solo los tags elegidos, con atajos: rechazadas, vencidos y por vencer, sin prueba). Su avance cuenta solo sus tags, y en sus fechas solo esos tags están "en ronda" para el técnico; los demás se prueban fuera de ronda, con motivo.
- **Sin duplicados:** en una central no puede haber dos rondas con el mismo nombre ni dos rondas abiertas con fechas que se traslapen (tampoco entre una completa y una puntual).

## Configuración (`appsettings.json`, sección `GestorCT`)

| Clave | Para qué |
|---|---|
| `Autenticacion` | `Windows` (normal) o `Desarrollo` (usuario fijo, solo localhost; la Estación puede mandar `X-Usuario-Dev`) |
| `BaseDatos`, `Respaldos`, `RespaldosConservar` | Archivo SQLite y respaldos diarios con `VACUUM INTO` (se conservan 30) |
| `Owners`, `Nombres` | Cuentas owner y nombres visibles |
| `GrupoPermitido` | Opcional: grupo de AD autorizado |
| `GestorTags:Url`, `Unidad`, `SincronizarCadaMin` | De dónde se leen los tags y cada cuánto |
| `IntervaloDias`, `AvisoDias` | Intervalo de calibración y aviso |

## Pasar al servidor de la empresa

Se hace igual que con el Gestor de Tags: IIS con el *ASP.NET Core Hosting Bundle 10*, **Autenticación de Windows habilitada y anónima deshabilitada**, grupo de aplicaciones *AlwaysRunning*, permiso de modificación sobre `datos\` y HTTPS.

```powershell
dotnet publish -c Release -o publicar
```

La identidad del grupo de aplicaciones es la cuenta con la que el Gestor CT lee la API del Gestor de Tags. Si el Gestor de Tags usa `GrupoPermitido`, esa cuenta debe pertenecer al grupo.
