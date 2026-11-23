# Gestor de Tags · Ficha técnica para TI

**Responsable:** Álvaro Sossa Rojas, Unidad de Automatización (equipo de Generación, jefatura Marco Leitón)
**Solicitud en la mesa de servicio:** #500001123

## Qué es

Aplicación web interna para que las unidades técnicas revisen y actualicen colaborativamente los datos de los tags de AVEVA Historian (nombres, descripciones y configuración). Los usuarios proponen cambios y los administradores los aprueban. **La aplicación no modifica el Historian:** solo guarda propuestas en su propia base de datos.

## Componentes

| Elemento | Detalle |
|---|---|
| Tecnología | ASP.NET Core **.NET 10** (LTS) |
| Interfaz | Una página HTML con JavaScript, servida por la misma aplicación |
| Base de datos | **SQLite**: un archivo local de unos 5 MB, en la carpeta `datos\`. No usa SQL Server |
| Conexiones a otros sistemas | **Ninguna.** No se conecta a HISTORIAN03 ni a otras bases |
| Autenticación | **Autenticación de Windows** (Kerberos/NTLM) con las cuentas del dominio. Sin contraseñas propias |
| Autorización | Roles internos (Owner, Admin, Usuario). Opcional: limitar el acceso a un grupo de AD |
| Tiempo real | Server-Sent Events: una conexión HTTP abierta por pestaña. No usa WebSockets |
| Respaldos propios | Copia diaria automática de la base en `datos\respaldos\` (conserva 14) |
| Tráfico saliente | Solo Google Fonts (tipografías). Si se bloquea, funciona igual con fuentes del sistema |
| Usuarios estimados | 10 a 30 |
| Recursos | Mínimos: 1–2 vCPU, 2–4 GB de RAM, menos de 1 GB de disco |

## Requisitos del servidor

1. Windows Server 2019 o posterior, con **IIS**.
2. **ASP.NET Core Hosting Bundle 10.0** (incluye el ASP.NET Core Module para IIS).
3. En IIS, rol **Seguridad > Autenticación de Windows** instalado.
4. Un sitio o aplicación nueva en IIS:
   - grupo de aplicaciones con **"Sin código administrado"** (No Managed Code);
   - **Autenticación de Windows: habilitada · Autenticación anónima: deshabilitada**;
   - grupo de aplicaciones con **Modo de inicio = AlwaysRunning** y **Tiempo de espera de inactividad = 0**, para que funcionen los respaldos diarios y los avisos en tiempo real.
5. La identidad del grupo de aplicaciones con permiso de **modificación** sobre la carpeta `datos\` del sitio.
6. Un **nombre DNS interno** (por ejemplo `gestortags.coopelesca.local`) y un **certificado** para HTTPS.
7. Firewall: entrada **TCP 443** (HTTPS) desde la red interna y la VPN.
8. Incluir la carpeta `datos\` en el **respaldo** del servidor.
9. Opcional: grupo de AD para los usuarios (por ejemplo `GG_GestorTags`).

## Lo que entrega el responsable

- El paquete publicado de la aplicación: `GestorTags.dll`, `web.config` y sus dependencias.
- `appsettings.json` ajustado al servidor (ruta de la base, Owner y, si existe, grupo de AD).
- La página `Reporte_Situacion_Actual_Tags.html`.
- El archivo de datos inicial `gestor.db`.

## Datos que necesitamos de TI

- Nombre del servidor y ruta física del sitio.
- URL definitiva (nombre DNS) y si usará HTTPS.
- Nombre del grupo de AD (si se crea).
- Acceso para copiar los archivos, o quién los copia.
