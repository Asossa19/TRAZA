---
name: monitor-pozo-no-reiniciar-en-prueba
description: "Antes de reiniciar el servidor de MonitorPozo, revisar /api/estado: el usuario puede tener una prueba corriendo sin avisar"
metadata:
  node_type: memory
  type: feedback
  originSessionId: c80fdaf6-ebda-4486-9fa0-dc69021f74f7
  modified: 2026-11-16T20:55:12.585Z
---

El 2026-11-16 reinicié el servidor de MonitorPozo para cargar cambios. Ese reinicio cortó una rampa 70→100 °C que el usuario había lanzado por su cuenta desde la página. El 9143 quedó con SOUR:RATE = 1 °C/min, porque el bloque finally que lo restaura no llegó a ejecutarse.

**Why:** el usuario usa la aplicación en paralelo mientras yo la modifico. Matar el proceso corta la prueba y deja el equipo con la configuración de la rampa.
**How to apply:** antes de cualquier TaskStop o Stop-Process de MonitorPozo, consultar `GET /api/estado`. Si `barrido.activo` es true, o si el pozo está en una rampa (`SOUR:RATE?` distinto de 200), preguntar antes de reiniciar. Relacionado con [[monitor-pozo-app]].
