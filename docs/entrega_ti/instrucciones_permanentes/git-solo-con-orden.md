---
name: git-solo-con-orden
description: "Regla general del usuario: no hacer commit ni push en git sin que lo pida explícitamente"
metadata:
  node_type: memory
  type: feedback
  originSessionId: d8810885-3aaa-472f-a003-418beab9caed
  modified: 2026-12-14T20:27:35.269Z
---

No hacer nada en git que guarde o suba cambios (ni `git commit` ni `git push`) sin que el usuario lo pida explícitamente. Al terminar un cambio, dejarlo sin commit y preguntar.

**Why:** regla general dada el 2026-12-14, después de que se hicieran commits por iniciativa propia (7af3d6c, dd305ce).
**How to apply:** vale para todo el proyecto (Documents\TRAZA, rama main, GitHub Asossa19/TRAZA). Que haya aprobado un commit no autoriza el push, y aprobar uno no autoriza los siguientes. Publicar en producción sigue las reglas de [[traza-portal]].
