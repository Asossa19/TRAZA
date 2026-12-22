---
name: publicar-directo-produccion
description: Desde 14-12-2026 los cambios de TRAZA se publican directo en el 5080 sin preguntar cada vez
metadata:
  node_type: memory
  type: feedback
  originSessionId: d8810885-3aaa-472f-a003-418beab9caed
  modified: 2026-12-14T21:13:43.389Z
---

El 2026-12-14 el usuario dijo: «Manejemos los siguientes cambios directo en producción». Los cambios que pida se publican en TRAZA 5080 sin pedir confirmación para el reinicio y sin pasar por la 5070.

**Why:** quiere agilidad; las pruebas en desarrollo y la pregunta previa demoraban cada ajuste.
**How to apply:**
- Antes de publicar, siempre: compilar y revisar que no haya errores, mirar la Estación (5091/5092 sin trabajo en curso), respaldar `publicar\` y comparar la página del Taller.
- Publicar con el procedimiento seguro de [[traza-portal]] (dotnet publish a carpeta temporal → detener → robocopy sin appsettings/web.config/datos → tarea).
- Después, comprobar las rutas principales y la función nueva sin escribir en pruebas reales.
- Siguen vigentes: no tocar datos de pruebas reales sin confirmación ([[datos-pruebas-reales]]) y no hacer commit/push sin orden ([[git-solo-con-orden]]).
