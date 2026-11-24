# Gestor de Tags · Ficha técnica para TI

**Responsable:** Álvaro Sossa Rojas, Unidad de Automatización (equipo de Generación, jefatura Marco Leitón)
**Solicitud en la mesa de servicio:** #500001123
**Versión de esta ficha:** 23-11-2026. Reemplaza a la anterior, que decía que el Gestor no se conectaba a HISTORIAN03 y que usaba SQLite.

## Qué es

Aplicación web interna para los administradores de los tags de AVEVA Historian de las centrales de generación. Hace cuatro cosas:

- **Ordenar los tags:** fichas, propuestas de nombres y decisiones. Esa información vive solo en la base del Gestor.
- **Llevar un catálogo vivo de HISTORIAN03:**
  - lee una vez al día su configuración;
  - guarda la historia de cada tag;
  - avisa altas, bajas, renombres y cambios;
  - revisa cada noche la salud de los datos: tags sin actualizar o con calidad mala.
- **Graficar cualquier tag:** historia de hasta 24 h al momento, tiempo real cada 5 s, y una lista de hasta 100 tags en seguimiento con copia por minuto durante 1 año.
- **Ser la fuente de tags de otras aplicaciones internas** a través de una API de solo lectura. Hoy la usa el Gestor de Calibraciones de Temperatura.

**El Gestor nunca escribe en HISTORIAN03.** Solo hace consultas SELECT, todas escritas de antemano en el código. Pasan por un "gobernador" que limita la cantidad y el ritmo, y que deja una bitácora de cada consulta.

## Componentes

| Elemento | Detalle |
|---|---|
| Tecnología | ASP.NET Core **.NET 10** (LTS). Una sola aplicación: web, API y tareas programadas |
| Interfaz | Páginas HTML servidas por la misma aplicación. La biblioteca de gráficas (ECharts, Apache 2.0) va incluida: no necesita internet |
| Base de datos propia | **SQL Server 2017 o posterior** (Express alcanza). Hoy ocupa unos 0,3 GB; se estiman de 3 a 6 GB por año con la copia de seguimiento y la caché de gráficas, que tiene tope |
| Conexión a HISTORIAN03 | **Solo lectura**, base `Runtime`, `ApplicationIntent=ReadOnly` y `Application Name=GestorTags`, para identificarla en los monitores. Ver la tabla siguiente |
| Autenticación | Autenticación de Windows (Kerberos/NTLM) con las cuentas del dominio. Sin contraseñas propias |
| Autorización | Roles internos (Owner, Admin). Opcional: limitar el acceso a un grupo de AD |
| Tiempo real | Server-Sent Events y consultas HTTP cada 5 s. No usa WebSockets |
| Tareas programadas | Dentro de la aplicación (no necesita SQL Agent): revisión de configuración, salud de los datos y copia de seguimiento, una vez al día |
| Respaldo propio | Un archivo diario portátil (JSON comprimido, unos 2 MB) en la carpeta configurada; conserva 14 |
| Usuarios | Administradores (pocas personas); máximo 3 mirando gráficas a la vez |
| Recursos | 2 vCPU, 4 GB de RAM, 10 GB de disco para la base |

## Consultas a HISTORIAN03 (todas SELECT, con TOP)

| Qué | Tablas | Cuándo | Volumen |
|---|---|---|---|
| Configuración de los tags | `Tag`, `AnalogTag`, `DiscreteTag`, `StringTag`, `Message`, `Topic`, `IOServer`, `IODriver`, `EngineeringUnit` | 1 vez al día | 8 consultas de 20 a 250 ms |
| Salud de los datos | `Live` (por lotes de topics, unos 500 tags) y `QualityMap`/`OPCQualityMap` | 1 vez al día | 14 consultas de 0,4 a 2,5 s, con 10 s de pausa |
| Gráficas a demanda | `AnalogSummaryHistory` e `History` (1 valor por minuto, hasta 8 tags y 24 h) | Cuando un administrador abre una gráfica; lo ya consultado no se vuelve a pedir | 40 a 300 ms |
| Tiempo real | `Live` (hasta 50 tags, una consulta compartida) | Cada 5 s, solo mientras alguien mira | Menos de 0,5 s |
| Copia de seguimiento | `AnalogSummaryHistory` e `History` (hasta 50 tags × 24 h) | 1 vez al día, el día anterior | 2 a 4 consultas de 0,1 a 0,3 s, con 10 s de pausa |

Reglas del gobernador:
- 2 consultas a la vez como máximo y 30 s de tiempo límite;
- sin reintentos en ciclo: tras 3 fallas seguidas se pausa 15 min;
- cada consulta corre dentro de una transacción que se deshace;
- una guardia rechaza cualquier texto con instrucciones de escritura o ejecución;
- la bitácora queda en la base del Gestor (`operacion.consulta`).

## Lo que se pide a TI

1. **Cuenta de servicio de dominio** (por ejemplo `COOPELESCA\svc_gestortags`) para correr la aplicación.
2. **Acceso de solo lectura a HISTORIAN03** (base `Runtime`) para esa cuenta: `db_datareader`, **sin** EXECUTE ni roles del Historian que permitan escribir.
   - Hoy, en desarrollo, se usa la cuenta del responsable (rol `aaUsers`), que puede ejecutar 197 procedimientos y escribir en 13 tablas de cliente. Por eso la cuenta de servicio de solo lectura es importante.
3. **SQL Server para la base propia:** una base `GestorTags` en una instancia de TI (2017 o posterior), o SQL Server Express en el servidor de la aplicación. La cuenta de servicio necesita `db_owner` sobre esa base: la aplicación crea y actualiza su propio esquema. Informar la versión de SQL Server.
4. **Servidor de aplicación:** Windows Server 2019 o posterior, con una de estas dos opciones:
   - **IIS** con el *ASP.NET Core Hosting Bundle 10.0* y la *Autenticación de Windows* habilitada (anónima deshabilitada). El grupo de aplicaciones va "Sin código administrado", con **Modo de inicio = AlwaysRunning** y **Tiempo de espera de inactividad = 0**, para que corran las tareas diarias. La identidad del grupo es la cuenta de servicio.
   - **Servicio de Windows** (la aplicación lo admite): `sc.exe create GestorTags binPath= "<ruta>\GestorTags.exe" start= delayed-auto obj= COOPELESCA\svc_gestortags password= ...`, con el puerto y el certificado que defina TI.
5. **Nombre DNS interno** (por ejemplo `gestortags.coopelesca.local`), **certificado** para HTTPS y el SPN de Kerberos de la cuenta de servicio para ese nombre.
6. **Firewall:**
   - entrada TCP 443 desde la red interna y la VPN;
   - salida desde el servidor hacia HISTORIAN03 (TCP 1433) y hacia la instancia de SQL Server.
7. **Carpeta de red para los respaldos diarios** del Gestor, con escritura para la cuenta de servicio, incluida en el respaldo de TI.
8. Opcional: grupo de AD para los administradores (por ejemplo `GG_GestorTags`).

## Lo que entrega el responsable

- El paquete publicado (`publicar.ps1`): `GestorTags.exe`/`.dll`, `web.config` para IIS, la carpeta `web\` y la página del reporte.
- `appsettings.json` ajustado al servidor: conexión a la base, servidor del Historian, carpeta de respaldos, Owner y grupo de AD.
- El respaldo portátil de la base actual, que se carga en la base nueva con `GestorTags.exe importar-respaldo <archivo>` y se verifica solo.

## Datos que necesitamos de TI

- Nombre del servidor, ruta física y opción elegida: IIS o servicio de Windows.
- URL definitiva (nombre DNS) y certificado.
- Cuenta de servicio, y confirmación del acceso de solo lectura a HISTORIAN03.
- Instancia y versión de SQL Server para la base `GestorTags`.
- Carpeta de red para los respaldos.
- Nombre del grupo de AD, si se crea.
