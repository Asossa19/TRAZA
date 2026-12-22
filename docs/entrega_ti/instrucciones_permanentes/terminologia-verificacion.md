---
name: terminologia-verificacion
description: Los sensores se VERIFICAN, no se calibran: usar «verificación/verificar» en todo texto de TRAZA, Estación, informes y correos; «calibración» solo para el pozo y el patrón
metadata:
  type: feedback
---

El 2026-12-02 el usuario pidió cambiar en todo el proyecto «calibración/calibrar» por «verificación/verificar» para los sensores (commit 261a819): menú y módulo «Verificaciones», «Informe de verificación por comparación», «Requiere nueva verificación», «Sin verificar», asunto del correo, carpeta SharePoint TRAZA/Verificaciones.

**Why:** a los sensores no se les ajusta nada; solo se comparan con la referencia y se verifica si están dentro de la tolerancia de su clase. Decir «calibrar» genera malos entendidos.
**How to apply:** en todo texto nuevo para el usuario (UI, informes, Excel, correos, mensajes) usar «verificación». Se mantiene «calibración» solo para el pozo (9143, su asistente y su informe) y para el certificado del patrón/sonda de referencia. Los nombres de código (rutas /api/calibraciones, /ct, clases, tablas, configuración) NO se renombraron. Ver [[traza-portal]].
