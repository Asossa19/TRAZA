# TRAZA · Insumos para la revisión de TI y Ciberseguridad

Acuerdos CoE · Sistema Generación, 09-12-2026, punto 1: código fuente, prompts y recursos para analizar el desarrollo.

| Qué | Dónde |
|---|---|
| **Código fuente** | Todo este repositorio. Empezar por el [README principal](../../README.md) |
| **Prompts** | [`prompts_desarrollo.md`](prompts_desarrollo.md): las instrucciones que el responsable le dio al asistente de programación, del 22-10 al 22-12-2026, en orden y con fecha (1231 mensajes) |
| **Reglas permanentes** | [`instrucciones_permanentes/`](instrucciones_permanentes/): las reglas fijas que el asistente debía seguir en todo el desarrollo |
| **Ficha técnica** | [`Traza/FICHA_TECNICA_TI.md`](../../Traza/FICHA_TECNICA_TI.md): componentes, consultas a HISTORIAN03 y lo que se pide a TI |
| **Instalación en el servidor** | [`Traza/produccion/servidor/LEEME_SERVIDOR.md`](../../Traza/produccion/servidor/LEEME_SERVIDOR.md) |

## Orden sugerido de revisión

1. [README principal](../../README.md): portada, diagrama y qué se instala en el servidor.
2. [Ficha técnica](../../Traza/FICHA_TECNICA_TI.md).
3. [`Traza/Historian.cs`](../../Traza/Historian.cs): el «gobernador», la única puerta a HISTORIAN03. Solo permite consultas SELECT escritas de antemano, con límites y bitácora.
4. [`Traza/Nucleo/Trazabilidad.cs`](../../Traza/Nucleo/Trazabilidad.cs) y el [plan de trazabilidad](../../Traza/PLAN_TRAZABILIDAD.md): el registro de quién hizo qué.
5. [Guía del servidor](../../Traza/produccion/servidor/LEEME_SERVIDOR.md): instalación, mudanza de datos y cómo volver atrás.

## Qué se instala en el servidor

**Solo TRAZA** (carpeta `Traza/`, más los archivos comunes de `GestorCT/Comun/` que se incluyen al compilar). La **Estación** (`TrazaEstacion/`) no va en el servidor: se instala en las PC de los técnicos, donde se conectan los instrumentos.

## Sobre el uso de inteligencia artificial

- **TRAZA no usa inteligencia artificial mientras funciona.** No llama a ningún servicio de IA ni envía datos a internet. Las únicas conexiones externas previstas son a Microsoft 365, para el correo y SharePoint, y están apagadas hasta que TI entregue la identidad.
- La IA (Claude Code, de Anthropic) se usó **solo como herramienta de programación**. Cada cambio lo pidió, revisó y aprobó el responsable.
- Las menciones a «claude.ai» en el código vienen del origen de la página del Taller de nombres, que primero se publicó ahí. Hoy esa página trabaja solo contra el propio servidor de TRAZA ([`Traza/web/claude-local.js`](../../Traza/web/claude-local.js)).

## Notas

- El código no contiene contraseñas ni secretos; las bases se conectan con la cuenta de Windows.
- Los prompts no incluyen las respuestas del asistente ni lo que leyó o ejecutó; las imágenes adjuntas se indican como [imagen]. Los correos personales que aparecían se reemplazaron por `persona@coopelesca.co.cr`.
