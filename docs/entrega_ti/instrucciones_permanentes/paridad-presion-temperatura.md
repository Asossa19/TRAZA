---
name: paridad-presion-temperatura
description: "REGLA: toda función de revisión/edición de pruebas y rondas va SIEMPRE en presión (GestorCP) y temperatura (GestorCT) a la vez"
metadata:
  node_type: memory
  type: feedback
  originSessionId: d8810885-3aaa-472f-a003-418beab9caed
  modified: 2026-12-15T14:56:26.349Z
---

Todo lo de modificar, eliminar/anular, agregar observaciones, corregir, aprobar o rechazar pruebas (y la gestión de rondas) se hace SIEMPRE en los dos módulos: Verificación de presión (/cp, GestorCP) y de temperatura (/ct, GestorCT). Lo dijo el usuario el 2026-12-15: «SIEMPRE SERÁN A AMBOS».

**Why:** el usuario trabaja los dos bancos igual y no quiere diferencias entre módulos.
**How to apply:** al pedir un cambio en uno, implementarlo, probarlo y publicarlo en ambos sin preguntar; si algo no aplica a uno (p. ej. clase IEC solo en temperatura), decirlo explícitamente. Ver [[datos-pruebas-reales]] y [[publicar-directo-produccion]].
