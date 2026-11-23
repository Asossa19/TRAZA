# Gestor de Tags · servidor interno

Gestor de Tags con base de datos propia. **Desde el 17-11-2026 esta es la única versión:** la de claude.ai quedó retirada y ya no se importa nada de allá.

- **Nunca se conecta a HISTORIAN03.** Su base propia puede ser:
  - SQL Server Express, base `GestorTags`: **la que usa el Gestor real desde el 23-11-2026** (etapa 1 de la arquitectura nueva, ver *Base en SQL Server* más abajo);
  - un archivo SQLite, `datos\gestor.db`: la original, que quedó congelada en el estado del 23-11-2026.

  Se elige con `Gestor:Motor`. La conexión rechaza cualquier servidor cuyo nombre contenga "HISTORIAN".
- La página es `reportes\Reporte_Situacion_Actual_Tags.html` sin cambios. El servidor le agrega `web\claude-local.js`, que ofrece la misma interfaz que claude.ai: base de datos, usuario y avisos en tiempo real.
- Cada persona entra con su **cuenta de Windows**. No hay contraseñas nuevas.

## Requisitos

- .NET 10 (SDK para compilar; en el servidor alcanza el *ASP.NET Core Runtime 10*).
- Paquetes NuGet:
  - `Microsoft.Data.Sqlite` y `Microsoft.AspNetCore.Authentication.Negotiate`, versión 10.0.15, sin vulnerabilidades conocidas al 12-11-2026;
  - `Microsoft.Data.SqlClient` 7.1.2, agregado el 20-11-2026 para SQL Server.
- Para el motor SQL Server: SQL Server 2017 o posterior. En esta PC hay un **SQL Server 2022 Express** (instancia predeterminada `localhost`).

## Uso en esta PC

| Comando | Qué hace |
|---|---|
| `powershell -File gestor\iniciar.ps1` | Inicia con la base real (`GestorTags` en SQL Server) y entrada con la cuenta de Windows. Abrir http://localhost:5080 |
| `powershell -File gestor\iniciar.ps1 -Desarrollo` | Inicia con la base de **prueba** (`GestorTags_prueba`; con `Motor = SQLite`, `datos\prueba.db`) y un usuario fijo (solo desde esta PC). Con `?usuario=otro` se prueba como otra persona |

Por defecto el servidor escucha **solo en esta PC** (`localhost`). Para que entren otras personas por la VPN hay que:

1. cambiar `Urls` en `appsettings.json` a `http://0.0.0.0:5080`;
2. abrir el puerto en el firewall de Windows.

Las dos cosas requieren autorización de TI.

## Configuración (`appsettings.json`, sección `Gestor`)

| Clave | Para qué |
|---|---|
| `Autenticacion` | `Windows` (normal) o `Desarrollo` (usuario fijo, solo localhost) |
| `Pagina` | Ruta del HTML del reporte |
| `Motor` | `SQLite` (archivo, la original) o `SqlServer` |
| `BaseDatos` | Archivo SQLite (con `Motor = SQLite`, o como origen de `migrar-sqlserver`) |
| `ConexionSql` | Cadena de conexión de SQL Server (con `Motor = SqlServer`). Ejemplo: `Server=localhost;Database=GestorTags;Integrated Security=true;TrustServerCertificate=true;Encrypt=false` |
| `Respaldos` | Carpeta de respaldos |
| `RespaldosConservar` | Cuántos respaldos diarios se guardan (14) |
| `Owners` | Cuentas de Windows con rol Owner. Los Admin se asignan en la página (botón Acceso) |
| `Usuarios` | Nombre visible y, si corresponde, el `uid` que la persona tenía en claude.ai (así conserva su bitácora y borradores) |
| `Nombres` | Nombres de personas que trabajaron en claude.ai, para mostrarlos en la bitácora |
| `GrupoPermitido` | Opcional: grupo de Active Directory autorizado (p. ej. `COOPELESCA\GG_GestorTags`). Vacío = cualquier cuenta del dominio |

## Reglas de acceso (iguales a claude.ai)

- `p3_config` solo la modifica el Owner.
- `data/users/<id>` (borradores) solo los ve y modifica su dueño.
- El resto lo leen y escriben las personas autenticadas. La página decide qué ve cada rol.

## Respaldos

- **Automáticos:** en `datos\respaldos\`, cada vez que el último respaldo tiene 24 h o más.
  - Se revisa al iniciar y cada 30 min, según la hora real del archivo. Así funciona aunque la PC pase la noche en reposo. Desde el 23-11-2026; antes se esperaban 24 h seguidas, que el reposo no contaba, y no hubo respaldos del 20 al 22 de noviembre.
  - Los archivos con fecha futura (reloj adelantado) no cuentan como último respaldo.
  - Formato según el motor:
    - con SQLite: `gestor_AAAAMMDD_HHMM.db`, una copia consistente hecha con `VACUUM INTO`;
    - con SQL Server: `gestor_AAAAMMDD_HHMM.json.gz`, un respaldo portátil de unos 400 KB. Se restaura con `importar-respaldo` en cualquier SQL Server 2017 o posterior.
  - Se conservan los `RespaldosConservar` (14) más recientes, contando los dos formatos.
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
| `gestion` | `docs`, `cambios`, `usuarios` | Lo mismo que el archivo SQLite: documentos de la página, bitácora y usuarios |
| `catalogo` | `tag` | El ID estable de cada tag (`TG-000123`) |
| `operacion` | `version_esquema` | Qué versión del esquema está aplicada |
| `ingesta`, `series` | (vacíos) | Se llenan en las etapas 2 a 5 |

Las rutas e IDs se comparan exacto (intercalación binaria), igual que en SQLite. La API v1 responde byte por byte igual con los dos motores.

**Comandos** (se ejecutan con `dotnet run --` o con el ejecutable publicado; no levantan la web):

| Comando | Qué hace |
|---|---|
| `migrar-sqlserver [--desde <archivo.db>] [--reemplazar]` | Copia el archivo SQLite a la base de `ConexionSql` y luego verifica cantidades, contenido, bitácora, IDs y API v1. El archivo SQLite se abre en solo lectura y no se modifica |
| `exportar <archivo.json.gz>` | Respaldo portátil de la base configurada |
| `importar-respaldo <archivo> [--reemplazar]` | Carga un respaldo portátil en SQL Server y lo verifica. Sirve para mudar la base de la PC a la instancia de TI |

Sin `--reemplazar`, ninguna carga escribe en una base que ya tenga datos.

**Paso del Gestor real a SQL Server (hecho el 23-11-2026):**
1. Se detuvo el Gestor.
2. Se guardó una copia de `datos\gestor.db` en `datos\respaldos\antes_sqlserver_20261123\`.
3. `migrar-sqlserver` copió todo a `GestorTags`: 4.955 documentos, 9.908 cambios y 4.869 IDs. La verificación salió idéntica en todo.
4. Se puso `Motor = SqlServer` y se inició el Gestor.
5. Se comparó la API: `/api/v1/tags` con sus filtros, un tag, `/api/respaldo` y `/api/yo` responden igual que antes. Solo cambia `generado`, que es la hora del pedido. El Gestor CT sincronizó sus 261 tags sin problemas.

`datos\gestor.db` quedó intacto, pero ya no se actualiza. Si hubiera que volver atrás, se pone `Motor = SQLite`, pero se pierde lo que se haya escrito en SQL Server desde el cambio.

**Base de prueba:** `GestorTags_prueba` es una copia del 20-11-2026 que ya tiene escrituras de prueba. `iniciar.ps1 -Desarrollo` la usa sola. A mano:

```powershell
$env:Gestor__Motor='SqlServer'; $env:Gestor__ConexionSql='Server=localhost;Database=GestorTags_prueba;Integrated Security=true;TrustServerCertificate=true;Encrypt=false'
```

## Pasar al servidor de la empresa

1. Publicar:

   ```powershell
   dotnet publish -c Release -o publicar
   ```

2. Copiar `publicar\`, `appsettings.json` y el HTML del reporte (ajustar `Pagina`).
3. Mudar la base: `exportar <archivo.json.gz>` en esta PC e `importar-respaldo <archivo>` contra el SQL Server del servidor (ajustar `ConexionSql`).
4. Alojarlo de una de dos formas, a definir con TI:
   - **IIS** con el módulo ASP.NET Core y *Autenticación de Windows* activada en el sitio. Es la opción recomendada en Windows Server.
   - **Servicio de Windows**: agregar el paquete `Microsoft.Extensions.Hosting.WindowsServices` y registrarlo con `sc.exe create`.
5. Usar HTTPS con un certificado interno.

## ID estable de cada tag y API para otras aplicaciones

- Cada tag tiene un **ID estable** de la forma `TG-000123`. Se guarda en una tabla separada de los datos del tag: `catalogo.tag` en SQL Server (`ids_tag` en SQLite).
  - Se asigna automáticamente, al iniciar y cuando se crea un tag nuevo.
  - **No cambia** aunque el tag se renombre.
  - **Nunca se reutiliza.** Si el tag se elimina, su ID queda reservado como baja.
- **API de solo lectura**, con la misma autenticación de Windows. La usa, por ejemplo, el Gestor de Calibraciones de Temperatura (Gestor CT).

| Pedido | Respuesta |
|---|---|
| `GET /api/v1/tags` | Todos los tags vigentes, con estos campos: `id`, `tag` (nombre actual en Historian), `nombrePropuesto`, `central`, `descripcion`, `unidad`, `minEU`, `maxEU`, `estado`, `ruta` y `baja` |
| `GET /api/v1/tags?unidad=°C&central=CHDJ&q=texto` | Los mismos datos con filtros opcionales. Con `incluirBajas=true` también salen los tags eliminados |
| `GET /api/v1/tags/TG-000123` | Un solo tag |

- La unidad se normaliza. En la exportación de Historian se perdió el `°` (aparece como `�C`); la API lo entrega como `°C`.
- Las demás aplicaciones **leen esta API. Nunca abren la base del Gestor directamente.**

## Pruebas

En modo desarrollo, `http://localhost:5080/?prueba=general` ejecuta `datos\pruebas\general.js`, que revisa:

- el rol del usuario;
- la carga de datos;
- los avisos en tiempo real;
- que se guarde una ficha.

El resultado queda en `<pre id="RESULT">`. Este modo no existe con `Autenticacion = Windows`.
