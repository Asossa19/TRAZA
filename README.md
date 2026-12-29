# TRAZA

**Portal de las señales de automatización y de la verificación de instrumentos de las centrales de generación de Coopelesca.**

Unidad de Automatización · Generación · versión 1.1 · diciembre de 2026

TRAZA sabe cómo está hoy cada tag de AVEVA Historian (HISTORIAN03), por dónde le llegan los datos hasta el sensor, cómo se comporta la señal y cuándo se verificó por última vez. Reúne en una sola aplicación web lo que antes eran dos programas, el Gestor de Tags y el Gestor CT. Lo acompaña la **Estación**, el programa que usan los técnicos en el campo para verificar sensores con los instrumentos patrón.

---

## Qué va en el servidor y qué no

> **En el servidor de TI se instala solo TRAZA (carpeta [`Traza/`](Traza/)).**
> La Estación **no** va en el servidor: se instala en las PC de los técnicos, que es donde se conectan el pozo de calibración, el calibrador de presión y la impresora de etiquetas.

| Carpeta | Qué es | Dónde se instala |
|---|---|---|
| [`Traza/`](Traza/) | **TRAZA**: portal web, API, tareas programadas y bases de datos propias | **Servidor de TI**, como servicio de Windows |
| [`GestorCT/Comun/`](GestorCT/Comun/) | Informe de prueba, informe en Excel y logos, comunes a TRAZA y a la Estación | Se incluye al compilar TRAZA; no se instala aparte |
| [`TrazaEstacion/`](TrazaEstacion/) | **Estación**: portal local del técnico y agentes de los instrumentos | PC de los técnicos, con su propio instalador. **No va en el servidor** |
| [`GestorCT/Estacion/`](GestorCT/Estacion/) | Estación anterior, solo de temperatura; la reemplazó `TrazaEstacion` el 09-12-2026 | No se instala; queda como referencia |
| [`MonitorPozo/`](MonitorPozo/) | Primera herramienta para el pozo Fluke 9143, antecesora de la Estación | No se instala |
| [`Tags_Historian/`](Tags_Historian/) | Análisis de los tags de HISTORIAN03 y consultas SQL de solo lectura que dieron origen a TRAZA | No se instala |
| [`docs/`](docs/) | Documentos de diseño, de paso a producción y la presentación para TI | No se instala |

Para TI, los documentos de entrada son la [ficha técnica](Traza/FICHA_TECNICA_TI.md) y la [guía de instalación en el servidor](Traza/produccion/servidor/LEEME_SERVIDOR.md).

---

## Diagrama del proyecto

```mermaid
flowchart TB
    admin(("Administrador<br/>de Automatización"))
    tecnico(("Técnico<br/>de campo"))

    subgraph SERVIDOR["SERVIDOR DE TI · TRAZA (carpeta Traza/)"]
        direction TB
        host["TRAZA host<br/><i>Program.cs</i>"]

        subgraph SENALES["Señales de HISTORIAN03"]
            gobernador["Gobernador de consultas<br/><i>Historian.cs</i>"]
            catalogo["Revisión de configuración<br/><i>Catalogo.cs</i>"]
            salud["Salud de los datos<br/><i>Salud.cs · SaludHistorian.cs</i>"]
            graficas["Gráficas y tiempo real<br/><i>Graficas.cs</i>"]
            seguimiento["Copia de seguimiento<br/><i>Seguimiento.cs</i>"]
            replica["Réplica (piloto, apagada)<br/><i>Replica.cs</i>"]
            situacion["Situación y arquitectura<br/><i>Senales/</i>"]
        end

        subgraph VERIF["Verificaciones"]
            ct["Temperatura /ct<br/><i>Calibraciones/</i>"]
            cp["Presión /cp<br/><i>Presion/</i>"]
            rondas["Rondas y documentos<br/><i>Nucleo/Rondas.cs · DocumentosRonda.cs</i>"]
            pdf["Informes PDF<br/><i>Calibraciones/Pdf.cs</i>"]
        end

        subgraph NUCLEO["Núcleo"]
            acceso["Usuarios y permisos<br/><i>Nucleo/Acceso.cs</i>"]
            traz["Trazabilidad<br/><i>Nucleo/Trazabilidad.cs</i>"]
            m365["Correo y SharePoint<br/><i>Nucleo/Microsoft365.cs</i>"]
            almacen["Almacén y respaldos<br/><i>AlmacenSqlServer.cs</i>"]
        end

        subgraph WEB["Portal web (web/app)"]
            shell["Portal<br/><i>traza.js</i>"]
            vistas["Situación · Tags · Gráficas · Rondas<br/>Arquitectura · Alertas · Administración<br/><i>vistas/*.js</i>"]
            ficha["Ficha del tag<br/><i>ficha.js</i>"]
        end
    end

    subgraph PC["PC DEL TÉCNICO · ESTACIÓN (carpeta TrazaEstacion/) · no va en el servidor"]
        direction TB
        portal["Portal de la Estación<br/><i>Portal/Program.cs</i>"]
        bancoP["Banco de presión<br/><i>BancoPresion.cs</i>"]
        bancoT["Banco de temperatura<br/><i>BancoTemperatura.cs</i>"]
        bandeja["Mis pruebas (envío con huella)<br/><i>Registro.cs · Clientes.cs</i>"]
        etiqE["Etiquetadora (diseño e impresión)<br/><i>EtiquetadoraEstacion.cs · Etiquetadora/</i>"]
        a754["Agente Fluke 754<br/><i>Agente754/</i>"]
        apozo["Agente del pozo 9143<br/><i>AgentePozo/</i>"]
    end

    historian[("HISTORIAN03<br/>AVEVA Historian<br/>solo lectura")]
    sql[("SQL Server 2022<br/>GestorTags · GestorCT · GestorCP")]
    ms365["Microsoft 365<br/>correo y SharePoint"]
    fluke754["Calibrador<br/>Fluke 754"]
    pozo9143["Pozo de calibración<br/>Fluke 9143"]
    m511["Impresora<br/>Brady M511"]

    admin -->|"abre el portal (HTTPS, cuenta de Windows)"| shell
    shell --> vistas
    shell --> ficha
    shell -.->|"API"| host

    host --> gobernador
    gobernador -->|"solo SELECT, con límites"| historian
    catalogo --> gobernador
    salud --> gobernador
    graficas --> gobernador
    seguimiento --> gobernador
    replica -.-> gobernador
    host --> situacion
    host --> ct
    host --> cp
    ct --> rondas
    cp --> rondas
    rondas --> pdf
    rondas -->|"informes y avisos"| m365
    m365 --> ms365
    host --> acceso
    host --> traz
    host --> almacen
    almacen -->|"guarda datos"| sql
    traz -->|"registro que no se puede alterar"| sql
    ct --> sql
    cp --> sql

    tecnico -->|"usa en su PC"| portal
    portal --> bancoP
    portal --> bancoT
    portal --> bandeja
    portal --> etiqE
    bancoP --> a754
    bancoT --> apozo
    a754 -->|"USB"| fluke754
    apozo -->|"RS-232"| pozo9143
    etiqE -->|"USB"| m511
    bandeja -->|"envía las pruebas (HTTPS, cuenta de Windows)"| cp
    bandeja -->|"envía las pruebas"| ct
    portal -.->|"rondas, tags y datos de verificación"| host

    classDef servidor fill:#dde6fb,stroke:#7d8fd6,color:#1c2a5a
    classDef web fill:#f8dfe6,stroke:#d68aa0,color:#5a1c2c
    classDef estacion fill:#d9efe3,stroke:#7fbf9b,color:#1c4a30
    classDef externo fill:#fdf0d9,stroke:#d6aa6a,color:#5a3a10
    classDef persona fill:#ece4fb,stroke:#9b84d6,color:#2e1c5a
    class host,gobernador,catalogo,salud,graficas,seguimiento,replica,situacion,ct,cp,rondas,pdf,acceso,traz,m365,almacen servidor
    class shell,vistas,ficha web
    class portal,bancoP,bancoT,bandeja,etiqE,a754,apozo estacion
    class historian,sql,ms365,fluke754,pozo9143,m511 externo
    class admin,tecnico persona
```

---

## Qué hace TRAZA

| Módulo | Para qué |
|---|---|
| **Situación de los tags** | Lee una vez al día la configuración y la salud de los datos de HISTORIAN03. Guarda la historia de cada tag, avisa altas, bajas, renombres y cambios, y lista lo que hay que corregir |
| **Arquitectura** | El camino de cada señal: del Historian al IDAS, al equipo y al sensor. Los equipos y sensores los cargan los administradores |
| **Gráficas** | Historia de hasta 24 h al momento y tiempo real cada 5 s. Hasta 100 tags en seguimiento, con copia por minuto durante 1 año |
| **Verificación de temperatura** (`/ct`) | Pruebas con el pozo Fluke 9143, rondas, patrones e informes PDF. Los datos del sensor viven en el tag, con historial de cambios (desde el 28-12-2026 no hay catálogo de sensores) |
| **Verificación de presión** (`/cp`) | Lo mismo con el calibrador Fluke 754: transmisores y presostatos, y la corrección de pruebas enviadas como en temperatura. Las **pruebas libres** (sensor sin tag) se hacen solo en la Estación y llegan a TRAZA cuando el técnico las asocia a un tag |
| **Metrología (rondas)** | Calendario de paros por central, informe general de la ronda (temperatura y presión), carpeta en SharePoint y correo |
| **Taller de nombres** | La propuesta de nombres para un renombre futuro de los tags |
| **Administración** | Usuarios y permisos, carga y salud de HISTORIAN03, respaldos |

**Perfiles:** Owner (en la configuración), Administrador y Técnico, desde una lista central. Opcionalmente, por grupos del Directorio Activo.

## Qué hace la Estación

Programa local en **cada PC de técnico** (http://localhost:5081, solo esa PC). No tiene base de datos ni contraseñas propias: habla con TRAZA con la cuenta de Windows de quien la usa.

- **Banco de presión:** controla el Fluke 754 a través de su agente (proceso de 32 bits, por la librería del fabricante).
- **Banco de temperatura:** controla el pozo Fluke 9143 a través de su agente.
- **Mis pruebas:** cada prueba se guarda primero en la PC y se envía a TRAZA con una huella SHA-256; si no hay conexión, se reintenta sola.
- **Etiquetadora:** diseña e imprime etiquetas de cualquier tag en la Brady M511. Trae 4 plantillas fijas y cada PC puede crear las suyas; guarda las últimas 50 impresiones para reimprimir. La lista de tags se copia de TRAZA (al sincronizar y una vez al día) y sirve sin conexión.
- Se instala con un paquete propio que trae .NET y los controladores firmados: [`TrazaEstacion/Paquete`](TrazaEstacion/Paquete/).

---

## Seguridad

- **HISTORIAN03 solo se lee.** Todas las consultas son SELECT escritas de antemano en el código. Pasan por un «gobernador» que limita la cantidad y el ritmo, corre cada consulta dentro de una transacción que se deshace, rechaza cualquier texto con instrucciones de escritura y deja una bitácora.
- **Sin contraseñas propias:** se entra con la cuenta de Windows del dominio (Kerberos/NTLM). En el servidor, solo por HTTPS.
- **Trazabilidad:** cada cambio queda registrado con quién, cuándo y el valor anterior y el nuevo, en una tabla Ledger de SQL Server que no admite modificaciones ni borrados. Cada día se copia y se revisa que no haya sido alterado ([plan](Traza/PLAN_TRAZABILIDAD.md)).
- **Respaldos diarios** portátiles de las tres bases, verificados al cargarlos.
- **Microsoft 365** con una aplicación registrada y certificado, con permisos limitados a un buzón y al sitio DIPE.

## Tecnología

| | |
|---|---|
| Aplicación | ASP.NET Core **.NET 10** (LTS), un solo ejecutable `Traza.exe`: web, API y tareas programadas |
| Interfaz | HTML y JavaScript servidos por la misma aplicación; gráficas con ECharts incluido (no necesita internet) |
| Datos | **SQL Server 2022**, tres bases: `GestorTags` (tags, historia, gráficas, rondas, trazabilidad), `GestorCT` (temperatura) y `GestorCP` (presión) |
| Acceso a datos | Dapper y Microsoft.Data.SqlClient |
| Informes | PDF con Microsoft Edge sin ventana; Excel generado por la aplicación |
| Estación | .NET 10 autocontenido; agentes para el Fluke 754 (x86) y el Fluke 9143 (x64) |

---

## Estructura de `Traza/`

```text
Traza/
├── Program.cs                 arranque, identidad, rutas del portal y comandos
├── Historian.cs               gobernador: única puerta a HISTORIAN03
├── Catalogo.cs, Salud.cs, SaludHistorian.cs, Graficas.cs, Seguimiento.cs, Replica.cs, ActualizarTags.cs
├── AlmacenSqlServer.cs        base GestorTags y respaldos
├── Senales/                   situación, arquitectura, marcas
├── Calibraciones/             verificación de temperatura (/ct), PDF, archivo de informes
├── Presion/                   verificación de presión (/cp)
├── Nucleo/                    acceso, rondas, documentos, trazabilidad, Microsoft 365, revisión del servidor
├── web/app/                   portal (traza.js, vistas/, ficha.js)
├── web/taller/                Taller de nombres
├── produccion/servidor/       paquete, instalador y guía para el servidor de TI
├── produccion/                scripts de esta PC (arranque, publicación, Estación)
├── FICHA_TECNICA_TI.md        lo que se pide a TI
└── LEEME.md                   historia técnica y detalle de cada etapa
```

## Comandos útiles

```powershell
# Desarrollo (puerto 5070, bases _prueba, sin HISTORIAN03)
dotnet run --project Traza

# Paquete para el servidor de TI
powershell -ExecutionPolicy Bypass -File Traza\produccion\servidor\armar_paquete_servidor.ps1

# Paquete de la Estación para las PC de los técnicos
powershell -ExecutionPolicy Bypass -File TrazaEstacion\Paquete\armar_paquete.ps1 -TrazaUrl https://<servidor>

# En el servidor, dentro de la carpeta de TRAZA
.\Traza.exe revisar-servidor [--en-marcha]   # qué falta en el servidor
.\Traza.exe probar-m365 <correo>             # correo y SharePoint
```

Las bases se mudan con respaldos de SQL Server (`.bak`) y se comprueban con `huella_bases.ps1`, como explica la [guía del servidor](Traza/produccion/servidor/LEEME_SERVIDOR.md).

---

## Estado (28-12-2026)

| | Estado |
|---|---|
| TRAZA | **En producción** desde el 25-11-2026, por ahora en la PC del responsable (solo localhost) |
| Verificación de temperatura y de presión | **En producción**, con pruebas reales |
| Estación | **En producción** en la PC del responsable; paquete listo para las PC de los técnicos |
| Etiquetadora | Desde el 28-12-2026 vive solo en la Estación; falta la prueba con la impresora física |
| Trazabilidad | Fases 1 a 3 en producción |
| Correo y SharePoint por Microsoft 365 | Programado y apagado; se activa cuando TI entregue la identidad de la aplicación |
| Mudanza al servidor de TI | Paquete, instalador y revisión listos y ensayados; espera el servidor, la cuenta de servicio, el certificado y los permisos ([ficha](Traza/FICHA_TECNICA_TI.md)) |

## Documentación

| Documento | Contenido |
|---|---|
| [Ficha técnica para TI](Traza/FICHA_TECNICA_TI.md) | Componentes, consultas a HISTORIAN03 y lo que se pide a TI |
| [Guía del servidor](Traza/produccion/servidor/LEEME_SERVIDOR.md) | Instalación, mudanza de datos, revisión y cómo volver atrás |
| [Diseño de TRAZA](docs/DISENO_TRAZA.md) | Para quién es, qué hace y cómo está armado |
| [LEEME de TRAZA](Traza/LEEME.md) | Detalle técnico por etapa |
| [Temperatura](Traza/Calibraciones/LEEME.md) · [Presión](Traza/Presion/LEEME.md) | Módulos de verificación |
| [Plan de trazabilidad](Traza/PLAN_TRAZABILIDAD.md) · [Plan de la Etiquetadora](TrazaEstacion/Portal/PLAN_ETIQUETADORA.md) | Planes por fases |
| [Estación](TrazaEstacion/Portal/LEEME.md) · [Agente 754](TrazaEstacion/Agente754/LEEME.md) · [Agente del pozo](TrazaEstacion/AgentePozo/LEEME.md) | Programa de los técnicos |
| [Medición de carga en HISTORIAN03](docs/PLAN_MEDICION_HISTORIAN.md) · [Piloto de réplica](docs/DISENO_PILOTO_REPLICA_CUBU.md) | Cuidado del servidor del Historian |
| [Insumos para la revisión de TI](docs/entrega_ti/LEEME.md) | Código, prompts del desarrollo y reglas permanentes, para TI y Ciberseguridad |
| [Presentación para TI](docs/presentacion_ti/TRAZA_presentacion_TI.html) | Resumen visual del proyecto |

---

Proyecto interno de Coopelesca R. L. · Unidad de Automatización, Generación.
