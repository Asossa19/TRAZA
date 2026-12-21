# TRAZA · Ficha técnica para TI

**Responsable:** Álvaro Sossa Rojas, Unidad de Automatización (equipo de Generación, jefatura Marco Leitón)
**Solicitud en la mesa de servicio:** #500001123
**Versión de esta ficha:** 21-12-2026.
- Agrega la verificación de presión, el correo, SharePoint y las Estaciones en las PC de los técnicos; la base de datos pasa a SQL Server Standard.
- Reemplaza a la del 23-11-2026, que pedía dos aplicaciones: el Gestor de Tags y el Gestor CT.
- Ahora es **una sola aplicación**, TRAZA, que reúne a las dos.

## Qué es

TRAZA es el portal interno de las señales de automatización de las centrales de generación. Lo usan los administradores de Automatización. Hace siete cosas:

- **Situación de los tags de AVEVA Historian (HISTORIAN03):**
  - lee una vez al día su configuración y la salud de los datos;
  - guarda la historia de cada tag;
  - avisa altas, bajas, renombres y cambios;
  - lista lo que hay que corregir.
- **Arquitectura:** el camino de cada señal, del Historian hasta el equipo y el sensor. Los equipos y sensores los cargan los administradores.
- **Gráficas:**
  - historia de hasta 24 h al momento;
  - tiempo real cada 5 s;
  - una lista de hasta 100 tags con copia por minuto durante 1 año.
- **Calibraciones de temperatura** (antes «Gestor CT»):
  - sensores, pruebas, rondas, patrones e informes PDF;
  - las Estaciones, que son las PC conectadas al pozo de calibración, envían sus pruebas a TRAZA.
- **Verificación de presión** (`/cp`): igual que la de temperatura, con el calibrador Fluke 754.
- **Etiquetadora:** diseño de etiquetas para los tags. Se imprimen desde la Estación, no desde el servidor.
- **Taller de nombres:** la propuesta de nombres para un renombre futuro.

**TRAZA nunca escribe en HISTORIAN03.** Solo hace consultas SELECT, todas escritas de antemano en el código. Pasan por un «gobernador» que limita la cantidad y el ritmo, y que deja una bitácora de cada consulta.

## Componentes

| Elemento | Detalle |
|---|---|
| Tecnología | ASP.NET Core **.NET 10** (LTS). Una sola aplicación (`Traza.exe`): web, API y tareas programadas |
| Interfaz | Páginas HTML servidas por la misma aplicación. La biblioteca de gráficas (ECharts, Apache 2.0) va incluida: no necesita internet |
| Bases de datos propias | **SQL Server Standard o superior, 2022** (la versión con la que se desarrolla y prueba; el registro de actividad usa tablas Ledger, que existen desde 2022). Express no sirve a largo plazo: limita cada base a 10 GB. Son tres bases: **`GestorTags`** (tags, historia, gráficas; hoy unos 0,3 GB, de 3 a 6 GB por año con la copia de seguimiento y la caché, que tiene tope) **`GestorCT`** (temperatura; unos MB) y **`GestorCP`** (presión; unos MB) |
| Conexión a HISTORIAN03 | **Solo lectura**, base `Runtime`, `ApplicationIntent=ReadOnly` y `Application Name=TRAZA`, para identificarla en los monitores |
| Autenticación | Autenticación de Windows (Kerberos/NTLM) con las cuentas del dominio. Sin contraseñas propias |
| Autorización | Lista central de TRAZA (Administración › Usuarios y permisos) para todo el portal, Calibraciones (`/ct`) y el Taller: Owner (en la configuración), Administrador y Técnico; cualquier otra cuenta del dominio entra solo al Taller. Opcional: perfiles por grupo de AD |
| Tiempo real | Server-Sent Events y consultas HTTP cada 5 s. No usa WebSockets |
| Tareas programadas | Dentro de la aplicación (no necesita SQL Agent): revisión de configuración, salud de los datos, copia de seguimiento, respaldos e informes de calibración |
| Informes PDF | Con Microsoft Edge (o Chrome) instalado en el servidor, sin ventana |
| Respaldos propios | Un archivo diario portátil por base (JSON comprimido) en la carpeta configurada |
| Usuarios | Administradores (pocas personas) y los técnicos que envían pruebas desde las Estaciones |
| Recursos | 2 vCPU, 4 GB de RAM, 10 GB de disco para las bases |

## Consultas a HISTORIAN03 (todas SELECT, con TOP)

| Qué | Tablas | Cuándo | Volumen |
|---|---|---|---|
| Configuración de los tags | `Tag`, `AnalogTag`, `DiscreteTag`, `StringTag`, `Message`, `Topic`, `IOServer`, `IODriver`, `EngineeringUnit` | 1 vez al día | 8 consultas de 20 a 250 ms |
| Salud de los datos | `Live` (por lotes de topics, unos 500 tags) y `QualityMap`/`OPCQualityMap` | 1 vez al día | 14 consultas de 0,4 a 2,5 s, con 10 s de pausa |
| Gráficas a demanda | `AnalogSummaryHistory` e `History` (1 valor por minuto, hasta 8 tags y 24 h) | Cuando un administrador abre una gráfica; lo ya consultado no se vuelve a pedir | 40 a 300 ms |
| Tiempo real | `Live` (hasta 50 tags, una consulta compartida) | Cada 5 s, solo mientras alguien mira | Menos de 0,5 s |
| Copia de seguimiento | `AnalogSummaryHistory` e `History` (hasta 50 tags × 24 h) | 1 vez al día, el día anterior | 2 a 4 consultas de 0,1 a 0,3 s, con 10 s de pausa |
| Sondeo de salud (desde el 26-11-2026) | `Live` de 38 tags de sistema del Historian (`SysTagHoursQueried`, CPU por servicio, disco, memoria, errores) | 1 vez por minuto; si falla, vuelve a probar a los 15 min | Menos de 1 s |
| Réplica de una central (piloto, apagada hasta su aprobación) | `Live` por topics; `History` en modo Delta, lotes de 50 tags | Estado cada 15 s; historia cada 5 min, con un tope de 30 horas-tag/min; repaso cada hora; conteo de madrugada | Por debajo de 1 s cada una (medido: 727 tags × 1 h en 26 s) |

Reglas del gobernador:
- 2 consultas a la vez como máximo y 30 s de tiempo límite;
- sin reintentos en ciclo: tras 5 fallas seguidas se pausa 5 min;
- cada consulta corre dentro de una transacción que se deshace;
- una guardia rechaza cualquier texto con instrucciones de escritura o ejecución;
- la bitácora queda en la base `GestorTags` (`operacion.consulta`). Desde el 26-11-2026 anota también los tags, las horas-tag (tags × horas) y la espera por cupo de cada consulta, y Administración › Carga y salud de HISTORIAN03 la compara con la carga total del Historian.

## Lo que se pide a TI

1. **Cuenta de servicio de dominio** (por ejemplo `COOPELESCA\svc_traza`) para correr la aplicación.
2. **Acceso de solo lectura a HISTORIAN03** (base `Runtime`) para esa cuenta: `db_datareader`, **sin** EXECUTE ni roles del Historian que permitan escribir.
   - Hoy, en desarrollo, se usa la cuenta del responsable (rol `aaUsers`), que puede ejecutar 197 procedimientos y escribir en 13 tablas de cliente. Por eso es importante que la cuenta de servicio sea de solo lectura.
3. **SQL Server para las bases propias:**
   - las bases `GestorTags`, `GestorCT` y `GestorCP` en una instancia **SQL Server 2022 Standard o superior**;
   - la cuenta de servicio necesita `db_owner` sobre las tres, porque la aplicación crea y actualiza su propio esquema;
   - informar la versión de SQL Server.
4. **Servidor de aplicación:** Windows Server 2019 o posterior, con **Microsoft Edge** (para los informes PDF) y una de estas dos opciones:
   - **IIS** con el *ASP.NET Core Hosting Bundle 10.0* y la *Autenticación de Windows* habilitada (anónima deshabilitada).
     - El grupo de aplicaciones va «Sin código administrado», con **Modo de inicio = AlwaysRunning** y **Tiempo de espera de inactividad = 0**, para que corran las tareas diarias.
     - La identidad del grupo es la cuenta de servicio.
   - **Servicio de Windows (recomendado)**: lo crea el instalador del paquete, con .NET incluido. La cuenta de servicio necesita el derecho «Iniciar sesión como servicio».
5. **Nombre DNS interno** (por ejemplo `traza.coopelesca.local`), **certificado** para HTTPS emitido por una autoridad en la que confíen el servidor y las PC (sin eso TRAZA no arranca), con la llave privada legible para la cuenta de servicio, y el SPN de Kerberos de la cuenta de servicio para ese nombre.
6. **Firewall:**
   - entrada TCP 443 desde la red interna y la VPN; incluye las PC de las Estaciones de calibración;
   - salida desde el servidor hacia HISTORIAN03 (TCP 1433) y hacia la instancia de SQL Server.
7. **Carpeta de red para los respaldos diarios** y el archivo de informes de calibración, con escritura para la cuenta de servicio e incluida en el respaldo de TI.
8. **Aplicación registrada en Microsoft Entra ID** para TRAZA, con **certificado** (sin contraseña), para el correo y SharePoint por Microsoft Graph. TRAZA ya lo tiene programado; solo falta la identidad:
   - **Correo:** un buzón (por ejemplo `traza@coopelesca.co.cr`) y el permiso de aplicación `Mail.Send` **limitado a ese buzón** (*RBAC for Applications* de Exchange Online). Las respuestas llegan a la persona que envía.
   - Hoy se envía con el Outlook del responsable, que no estará en el servidor.
9. **SharePoint:** para esa misma aplicación, `Sites.Selected` con **escritura solo en el sitio DIPE**. Los documentos van a `Documentos compartidos/TRAZA/Verificaciones`. Hoy se usa la carpeta que OneDrive sincroniza en la PC del responsable.
   - Salida del servidor por TCP 443 a `login.microsoftonline.com` y `graph.microsoft.com`.
   - Se comprueba con `Traza.exe probar-m365 <correo>`.
10. **PC de los técnicos (Estación):**
    - un administrador para instalar una vez los controladores firmados del Fluke 754, del cable FTDI y de la Brady M511;
    - permitir que la Estación se ejecute desde la carpeta del usuario (`%LOCALAPPDATA%\TrazaEstacion`), si hay control de aplicaciones;
    - que esas PC confíen en el certificado del servidor.
11. Opcional: grupos de AD para los perfiles (por ejemplo `GG_TRAZA_Administradores` y `GG_TRAZA_Tecnicos`). Se anotan en `appsettings.json`, sección `Acceso`; sus miembros reciben el perfil sin anotarlos uno por uno.

## Lo que entrega el responsable

- El paquete del servidor (`produccion\servidor\armar_paquete_servidor.ps1`): la aplicación, el instalador y la guía `LEEME_SERVIDOR.md`, con la mudanza y cómo volver atrás. `Traza.exe revisar-servidor` dice qué falta en el servidor.
- `appsettings.json` ajustado al servidor: conexión a las tres bases, servidor del Historian, carpetas de respaldos e informes, Owner y grupo de AD.
- Los respaldos de SQL Server de las tres bases (`.bak`), que conservan intacto el registro de actividad, y un programa que comprueba que llegaron idénticas.
- La configuración de cada Estación de calibración, que pasa a apuntar a `https://<nombre DNS>`. Se reparte como un paquete con instalador.

## Datos que necesitamos de TI

- Nombre del servidor, ruta física y opción elegida: IIS o servicio de Windows.
- URL definitiva (nombre DNS) y certificado.
- Cuenta de servicio, y confirmación del acceso de solo lectura a HISTORIAN03.
- Instancia y versión de SQL Server para las tres bases.
- Carpeta de red para los respaldos y los informes.
- Identificador del directorio (tenant) y de la aplicación, certificado instalado en el servidor, y buzón de TRAZA.
- Nombre de los grupos de AD, si se crean.
