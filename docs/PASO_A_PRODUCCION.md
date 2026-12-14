# TRAZA · Paso a producción en esta PC

**Preparado:** 24-11-2026 · **Rama:** `portal` · **Cuándo:** el día y la hora que apruebe el responsable.

TRAZA reemplaza a dos programas que hoy corren desde `main`:

| Hoy | Puerto | Después |
|---|---|---|
| Gestor de Tags (`Proyectos\Tags_Historian\gestor\…\GestorTags.exe`) | 5080 | **TRAZA** en el mismo puerto 5080: portal en `/`, Taller en `/taller`, API v1 igual |
| Gestor CT, servidor (`Proyectos\GestorCT\Servidor\…\GestorCT.Servidor.exe`) | 5082 | Módulo Calibraciones de TRAZA en **`http://localhost:5080/ct`** |
| Estación del pozo (`Proyectos\GestorCT\Estacion`) | 5081 | Sigue igual; solo cambia la dirección del servidor a `…:5080/ct` |

**Bases:** las mismas, `GestorTags` y `GestorCT`.
- Al arrancar, TRAZA agrega a `GestorTags` las tablas nuevas: esquema v7 (hallazgos) y v8 (arquitectura).
- Solo agrega tablas. El Gestor de Tags anterior sigue funcionando con la base así, por si hay que volver atrás.

**Carpetas:** las de siempre.
- Los respaldos del Gestor de Tags.
- Los respaldos y el archivo de informes del Gestor CT.

Están en `Traza\appsettings.Produccion.json`.

**Cómo corre:**
- TRAZA corre **publicado** (`Traza\publicar\Traza.exe`) desde la carpeta de la rama, `C:\Users\asossa\Documents\TRAZA`, con el entorno `Produccion`.
- **`main` no se toca el día del cambio.** Se une a `portal` cuando TRAZA lleve unos días estable (paso 9). Hasta entonces, volver atrás es detener TRAZA y levantar los programas de antes.

## Ensayo general (hecho el 24-11-2026)

- **Copia de las bases:** se copiaron las bases reales a `GestorTags_ensayo` y `GestorCT_ensayo`, usando los programas actuales, que no cambian el esquema. Las dos copias se verificaron idénticas.
- **TRAZA publicado:** corrió con la configuración de producción en el puerto 5079, sobre las copias y sin consultar HISTORIAN03 (`produccion\arrancar.ps1 -Ensayo`).
- **Comparación con la producción actual, sin escribir nada en ella:**
  - Gestor de Tags (`produccion\capturar.ps1`, 5080 contra 5079): **18 de 18 respuestas iguales**, incluidas la API v1 completa, el catálogo, las alertas y el Acceso.
  - Gestor CT (`Calibraciones\pruebas\capturar_api.ps1`, 5082 contra 5079/ct): **843 de 843 respuestas iguales**.
- **Situación con los datos reales:** 4.956 tags. 1.848 tienen algo que corregir: 389 críticos, 1.713 altos y 500 medios, más 372 de nombre.

Para repetirlo: los pasos 1 y 2, cargando las copias con `importar-respaldo --reemplazar` y `ct-importar-respaldo --reemplazar` sobre las bases `_ensayo`, y después `arrancar.ps1 -Ensayo`.

## El día del cambio

Todo en PowerShell, en la misma ventana. Toma unos 15 minutos. Primero:
```powershell
$T = 'C:\Users\asossa\Documents\TRAZA\Traza'; $P = 'C:\Users\asossa\Documents\Proyectos'
```

**0. Antes de empezar**
- Que nadie esté usando el Gestor de Tags ni el Gestor CT.
- **Que la Estación no esté calibrando.** Abrir http://localhost:5081/api/estado y comprobar que no hay una calibración ni un barrido en curso. Si los hay, esperar.

**1. Respaldo final de las dos bases** (con los programas actuales, que solo leen):
```powershell
$d = "$env:USERPROFILE\Documents\respaldo_cambio_traza_$(Get-Date -Format yyyyMMdd_HHmm)"; New-Item -ItemType Directory $d
Set-Location "$P\Tags_Historian\gestor"; .\bin\Debug\net10.0\GestorTags.exe exportar "$d\gestortags.json.gz"
Set-Location "$P\GestorCT\Servidor"; .\bin\Debug\net10.0\GestorCT.Servidor.exe exportar "$d\gestorct.json.gz"
```

**2. Captura «antes»:**
```powershell
powershell -File $T\produccion\capturar.ps1 -Url http://localhost:5080 -Carpeta "$d\antes_tags"
powershell -File $T\Calibraciones\pruebas\capturar_api.ps1 -Url http://localhost:5082 -Carpeta "$d\antes_ct"
```

**3. Publicar TRAZA** (si no se publicó con lo último de `portal`):
```powershell
powershell -File $T\produccion\detener.ps1 -Que ensayo
powershell -File $T\publicar.ps1
```

**4. Detener los programas anteriores:** `powershell -File $T\produccion\detener.ps1 -Que anteriores`

**5. Arrancar TRAZA en producción:** `powershell -File $T\produccion\arrancar.ps1`
- El registro queda en `$T\publicar\datos\consola.log`.
- En el primer minuto corre la evaluación de Situación. La revisión diaria corre cuando toque: tiene la VPN y HISTORIAN03.

**6. Captura «después» y comparación:**
```powershell
powershell -File $T\produccion\capturar.ps1 -Url http://localhost:5080 -Carpeta "$d\despues_tags"
powershell -File $T\produccion\capturar.ps1 -Comparar "$d\antes_tags,$d\despues_tags"
powershell -File $T\Calibraciones\pruebas\capturar_api.ps1 -Url http://localhost:5080/ct -Carpeta "$d\despues_ct"
powershell -File $T\Calibraciones\pruebas\capturar_api.ps1 -Comparar "$d\antes_ct,$d\despues_ct"
```
Debe dar todo igual. Puede variar algo que haya cambiado solo entre los dos momentos, como una revisión diaria que corrió en medio.

**7. La Estación apunta a TRAZA.**
- Detenerla, solo sin calibración en curso, y volver a iniciarla con la dirección nueva.
- `main` no se toca: la dirección se pasa al arrancar.

```powershell
$env:Servidor__Url = 'http://localhost:5080/ct'; powershell -File $P\GestorCT\Estacion\iniciar.ps1
```
Comprobar en la Estación que se conecta al servidor; muestra la versión 1.1.0. Opcional: enviar una prueba con el simulador.

**8. Revisión a mano** en http://localhost:5080:
- Situación, Tags, Arquitectura, Gráficas y Calibraciones;
- el Taller en `/taller`;
- una ficha con su calibración;
- en el Gestor CT, que el Owner aprueba o revisa como siempre.

**9. Unos días después, si todo va bien: unir `portal` en `main`.**
- `git -C P merge --ff-only portal` (`main` no tiene cambios propios desde que se congeló el Gestor CT).
- Al unir, `main` ya no tiene `Tags_Historian\gestor` ni `GestorCT\Servidor`. Los ejecutables viejos y sus carpetas `datos` quedan en disco, porque git no los versiona.
- A partir de ahí la Estación se inicia con `Servidor:Url = http://localhost:5080/ct`, que ya trae su `appsettings.json` en la rama.

## Vuelta atrás (mientras `main` no se haya unido)

1. `powershell -File $T\produccion\detener.ps1 -Que traza`
2. Levantar el Gestor de Tags como antes:
   ```powershell
   Start-Process $P\Tags_Historian\gestor\bin\Debug\net10.0\GestorTags.exe -WorkingDirectory $P\Tags_Historian\gestor -WindowStyle Hidden
   ```
3. Levantar el Gestor CT como antes: `powershell -File $P\GestorCT\Servidor\iniciar.ps1`, en su pestaña de terminal.
4. Reiniciar la Estación sin la variable `Servidor__Url`, para que vuelva a 5082.

Las bases no se restauran: son las mismas, y lo que se haya escrito con TRAZA queda. Solo si algo saliera mal en los datos, se cargan los respaldos del paso 1 con `importar-respaldo --reemplazar`. **Eso borra lo escrito después**, y se decide con el responsable.

## En el servidor de TI (solicitud #500001123)

Es el mismo paquete publicado. En `appsettings.Produccion.json` se cambian:
- las conexiones a las bases;
- las carpetas de red para respaldos e informes;
- `Urls`;
- `Gestor:Calibraciones` y `GestorCT:GestorTags:Url`, a la dirección DNS;
- `PermitirAprobarSimuladas = false`.

Las bases se mudan con `exportar`/`importar-respaldo` y `ct-exportar`/`ct-importar-respaldo`. Cada Estación apunta a `https://<nombre DNS>/ct`. Ver `Traza\FICHA_TECNICA_TI.md`.

## Registro del cambio · 25-11-2026, 07:44–07:55 (hecho, con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación sin conexión al pozo, sin calibración ni barrido en curso |
| 1 | Respaldo final en `C:\Users\asossa\Documents\respaldo_cambio_traza_20261125_0744\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (632 kB), con los programas anteriores |
| 2 | Captura «antes»: 18 respuestas del Gestor de Tags (5080) y 844 del Gestor CT (5082), en la misma carpeta |
| 3 | Ensayo detenido; TRAZA publicado desde la rama `portal`, commit `92b1576` |
| 4 | Detenidos el Gestor de Tags (PID 22860) y el servidor del Gestor CT (PID 14860) |
| 5 | **TRAZA en producción**, PID 55116, http://localhost:5080. Esquema de `GestorTags` en v8. Siguió con las carpetas de respaldo de siempre (último respaldo de hacía 22 h). Primera evaluación de Situación: 2.974 hallazgos abiertos |
| 6 | Captura «después» y comparación: **18 de 18** iguales (Gestor de Tags) y **843 de 843** iguales (Gestor CT en `/ct`) |
| 7 | Estación reiniciada con `Servidor__Url = http://localhost:5080/ct`, en la pestaña de terminal «Estacion 5081». Su puente a `/ct` responde: usuario Owner, servidor 1.1.0 |
| 8 | Portal revisado en el navegador. HISTORIAN03 no respondía (VPN apagada): la revisión diaria corre en cuanto se conecte la VPN (se prueba cada 15 min) |

Pendiente:
- Una prueba real o simulada desde la Estación.
- El paso 9, unir `portal` en `main`, cuando TRAZA lleve unos días estable.
- La instancia de desarrollo (5070) quedó detenida. Se levanta con `Traza\iniciar.ps1` cuando haga falta.

## Publicación · usuarios centrales y barra superior · 25-11-2026, 08:32–08:40 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido. No se reinició: sigue en `…:5080/ct` |
| 1 | Respaldo con el TRAZA anterior en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261125_0832\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (632 kB) |
| 2 | Captura «antes»: 18 respuestas de TRAZA y 844 de `/ct`, en la misma carpeta |
| 3 | `detener.ps1 -Que traza` (PID 55116), `publicar.ps1` con la rama `portal` en el commit `30e3bd2` y `arrancar.ps1`. **TRAZA en producción, PID 30860.** Estuvo fuera de servicio 21 s. Esquema de `GestorTags` en v9. Carga inicial de la lista central: 3 personas |
| 4 | Comparación: 16 de 18 iguales en TRAZA y 842 de 843 en `/ct`. Las 3 diferencias son las esperadas: `p3_config/admins` ahora sale de la lista central (y queda al final de `p3_config`), y en Calibraciones Marcelo Morales pasó de técnico a administrador |
| 5 | La Estación responde a través de su puente con el usuario Owner y el servidor 1.1.0. Administración › Usuarios y permisos revisada en el navegador |

**Efecto de unir las listas (para que lo revise el responsable):**
- Marcelo Morales era administrador del Taller y técnico en Calibraciones. Ahora es Administrador en todo: puede aprobar pruebas.
- Marco Aurelio Leiton era administrador en Calibraciones. Ahora también lo es en el Taller y en el resto del portal.
- Si alguno debe ser Técnico, el Owner lo cambia en Administración › Usuarios y permisos.

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `5168337` y arrancar. El esquema v9 solo agrega tablas (`acceso.*`): la versión anterior funciona con la base así. En Calibraciones, el rol de Marcelo Morales quedaría en administrador hasta cambiarlo a mano.

## Publicación · Gráficas: lista desplegable de tags con filtro por central · 25-11-2026, 14:26–14:29 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido. No se reinició |
| 1 | Respaldo con el TRAZA anterior en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261125_1426\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (617 kB) |
| 2 | Captura «antes»: 18 respuestas de TRAZA y 844 de `/ct`, en la misma carpeta |
| 3 | `detener.ps1 -Que traza` (PID 30860), `publicar.ps1` con la rama `portal` en el commit `94e1613` y `arrancar.ps1`. **TRAZA en producción, PID 39768.** Fuera de servicio menos de 1,5 min, la mayor parte compilando el paquete |
| 4 | Comparación: **18 de 18** iguales en TRAZA y **843 de 843** en `/ct` |
| 5 | Buscador de Gráficas probado en el navegador: lista por nombre, 12 opciones de central, CHPL = 624 tags, «nivel» en CHPL = 23. La búsqueda Ctrl+K sigue igual |

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `1009b94` y arrancar. No hay cambios de esquema.

## Publicación · gobernador: pausa de 5 min tras 5 fallas seguidas · 26-11-2026, 07:57–08:00 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido. No se reinició |
| 1 | Respaldo con el TRAZA anterior en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261126_0757\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (617 kB) |
| 2 | Captura «antes»: 18 respuestas de TRAZA y 844 de `/ct` |
| 3 | `detener.ps1 -Que traza` (PID 39768), `publicar.ps1` con la rama `portal` en el commit `e23c760` y `arrancar.ps1`. **TRAZA en producción, PID 51452.** Fuera de servicio 21 s. La pausa que estaba activa (hasta las 08:07) se levantó con el reinicio |
| 4 | Comparación: **18 de 18** iguales en TRAZA y **843 de 843** en `/ct` |

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `aea70d8` y arrancar. No hay cambios de esquema.

## Publicación · cola de rangos largos al momento y sin pedidos repetidos · 26-11-2026, 08:15–08:17 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido. Sin revisiones en curso. En la cola, 3 pedidos iguales pendientes (N.º 1 a 3, un tag, 29 días) |
| 1 | Respaldo con el TRAZA anterior en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261126_0815\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (617 kB) |
| 2 | Captura «antes»: 18 respuestas de TRAZA y 844 de `/ct` |
| 3 | `detener.ps1 -Que traza` (PID 51452), `publicar.ps1` con la rama `portal` en el commit `e22f96b` y `arrancar.ps1`. **TRAZA en producción, PID 40660.** Fuera de servicio 22 s |
| 4 | Comparación: **18 de 18** iguales en TRAZA y **843 de 843** en `/ct` |

Los pedidos N.º 1 a 3 quedaron pendientes. Los toma la copia diaria, o el próximo pedido que se haga, que arranca la cola. El N.º 2 y el N.º 3 salen de la caché.

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `443fede` y arrancar. No hay cambios de esquema.

## Publicación · Gráficas pide sola lo que falta (sin aviso ni botón) · 26-11-2026, 08:29–08:31 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido. Sin revisiones en curso. Los pedidos N.º 1 a 3 ya estaban listos |
| 1 | Respaldo con el TRAZA anterior en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261126_0829\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (617 kB) |
| 2 | Captura «antes»: 18 respuestas de TRAZA y 844 de `/ct` |
| 3 | `detener.ps1 -Que traza` (PID 40660), `publicar.ps1` con la rama `portal` en el commit `17a745e` y `arrancar.ps1`. **TRAZA en producción, PID 19440.** Fuera de servicio 20 s |
| 4 | Comparación: **18 de 18** iguales en TRAZA y **843 de 843** en `/ct` |

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `46219d9` y arrancar. No hay cambios de esquema.

## Publicación · medición de carga y salud de HISTORIAN03 (esquema v10) · 26-11-2026, 09:33–09:37 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido. Sin revisiones en curso ni pedidos en la cola |
| 1 | Respaldo con el TRAZA anterior en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261126_0933\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (617 kB) |
| 2 | Captura «antes»: 18 respuestas de TRAZA y 844 de `/ct` |
| 3 | `detener.ps1 -Que traza` (PID 19440), `publicar.ps1` con la rama `portal` en el commit `1f9faed` y `arrancar.ps1`. **TRAZA en producción, PID 24216.** Fuera de servicio 24 s. **Esquema de `GestorTags` en v10** |
| 4 | Comparación: **18 de 18** iguales en TRAZA y **843 de 843** en `/ct` |
| 5 | Sondeo de salud funcionando, una lectura por minuto. Primeras lecturas (09:34–09:36): 465 a 581 horas-tag por minuto, 86 a 106 clientes, CPU del 6 % al 9 %, memoria libre de unos 770 MB. Cada lectura tardó de 34 a 223 ms |

Empieza la línea base de dos semanas (M5 de `docs\PLAN_MEDICION_HISTORIAN.md`): hasta el 10-12-2026.

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `f3335bb` y arrancar. El esquema v10 solo agrega columnas y una tabla: la versión anterior funciona con la base así.

## Publicación · código del piloto de réplica, apagado (esquema v11) · 26-11-2026, 10:50–10:53 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido. Sin revisiones en curso ni pedidos en la cola. `Replica:Activo = false` en `appsettings.Produccion.json` |
| 1 | Respaldo con el TRAZA anterior en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261126_1050\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (617 kB) |
| 2 | Captura «antes»: 18 respuestas de TRAZA y 844 de `/ct` |
| 3 | `detener.ps1 -Que traza` (PID 24216), `publicar.ps1` con la rama `portal` en el commit `ba10708` y `arrancar.ps1`. **TRAZA en producción, PID 56424.** Fuera de servicio 34 s. **Esquema de `GestorTags` en v11** (esquema `replica`, vacío) |
| 4 | Comparación: **18 de 18** iguales en TRAZA y **843 de 843** en `/ct` |
| 5 | Réplica apagada («Réplica desactivada en la configuración»): ninguna consulta de tipo `replica`. El sondeo de salud sigue (una lectura por minuto). Gráficas sin cambios: 1 h de `CUBU_COMUN_TR1_KW` = 60 puntos, sin avisos |

**Próximo paso (etapa 3, con aprobación, desde el 03-12-2026):** poner `Replica:Activo = true` con `Historia = false` (solo el estado actual) y reiniciar TRAZA.

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `6749638` y arrancar. El esquema v11 solo agrega el esquema `replica`: la versión anterior funciona con la base así.

## Publicación · logo en el informe impreso de Calibraciones · 26-11-2026, 15:36–15:38 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido. Sin revisiones en curso. Dos pedidos pendientes en la cola (N.º 7 y 8), detenidos desde la pausa del gobernador. HISTORIAN03 sin conexión desde las 11:07 (la VPN no resuelve el nombre) |
| 1 | Respaldo con el TRAZA anterior en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261126_1536\`: `gestortags.json.gz` (1,5 MB) y `gestorct.json.gz` (617 kB) |
| 2 | Captura «antes»: 18 respuestas de TRAZA y 844 de `/ct` |
| 3 | `detener.ps1 -Que traza` (PID 56424), `publicar.ps1` con la rama `portal` en el commit `78999e9` y `arrancar.ps1`. **TRAZA en producción, PID 28940.** Fuera de servicio 19 s |
| 4 | Comparación: **18 de 18** iguales en TRAZA y **843 de 843** en `/ct`. Se sirve `informe.js` nuevo (v=11), y `/ct/comun/logo-coopelesca-electricidad.png` responde 200 |

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `4adf074` y arrancar.

## Publicación · Estación: tags separados por unidad (U1, U2, comunes) · 28-11-2026, 07:51–07:58 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Datos oficiales de Calibraciones desde hoy (práctica borrada, commit `4aeeb2c`). Estación desconectada del pozo, sin calibración ni barrido. Ronda en curso: CHOCO2 2026-S2 |
| 1 | Respaldos nativos verificados: `MSSQL\Backup\GestorCT_antes_publicacion_20261128_0751.bak` (7,6 MB) y `GestorTags_antes_publicacion_20261128_0751.bak` (82,7 MB) |
| 2 | Captura «antes» en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261128_0751`: 18 respuestas de TRAZA y 821 de `/ct` |
| 3 | `detener.ps1 -Que traza` (PID 33520), `publicar.ps1` con la rama `portal` en el commit `7afb5d0` y `arrancar.ps1`. **TRAZA en producción, PID 45892.** Fuera de servicio 19 s. Calibraciones migró la base `GestorCT` a la versión 2 (`tags.unidad_gen`) |
| 4 | **Estación:** ahora corre desde `C:\Users\asossa\Documents\TRAZA\GestorCT\Estacion` (rama `portal`), con `Servidor__Url=http://localhost:5080/ct` y `Pozo__Datos=C:\Users\asossa\Documents\Proyectos\GestorCT\Estacion\datos` (sus datos de siempre). Pestaña de terminal «Estacion 5081» |
| 5 | Comparación sin contar el campo nuevo (`unidadGeneradora` en la API v1, `unidad_gen` en los tags de `/ct`): **18 de 18** en TRAZA y **820 de 820** en `/ct`. Unidades: U1 146, U2 101, COM 14. La Estación muestra CHOCO2 2026-S2 separada en U1 (23) y U2 (20) |

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `4aeeb2c` y arrancar (la columna `unidad_gen` queda y no estorba); la Estación se puede volver a correr desde `Proyectos\GestorCT\Estacion` con `Servidor__Url`.

## Publicación · dimensiones del sensor en pulgadas (o NA), clase NA y sonido de cámara · 28-11-2026, 09:24–09:27 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación desconectada del pozo, sin calibración ni barrido |
| 1 | Respaldo nativo verificado: `MSSQL\Backup\GestorCT_antes_pulgadas_20261128_0924.bak` |
| 2 | `detener.ps1 -Que traza` (PID 45892), `publicar.ps1` con la rama `portal` en el commit `2e10bcf` y `arrancar.ps1`. **TRAZA en producción, PID 37940.** Fuera de servicio 15 s. Calibraciones migró `GestorCT` a la versión 3: `sensores.diametro_pulg`, `longitud_pulg` e `insercion_pulg` (texto), con las medidas en mm convertidas (200 de 265 sensores tenían diámetro) |
| 3 | Estación reiniciada (pestaña «Estacion 5081», misma configuración: `Servidor__Url` y `Pozo__Datos`) para el Excel en pulgadas |

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `beb090e` y arrancar (las columnas en pulgadas quedan y no estorban; las _mm conservan los valores de antes).

## Publicación · corrección de pruebas (revisiones e intercambio), diámetro de vaina en mm y «¿se cambió el sensor?» · 28-11-2026, 13:00–13:08 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación conectada al pozo, sin barrido ni calibración. Pruebas oficiales: CHOCO2_U1_CEG_RH_TEMP_METAL (aprobada) y CHOCO2_U1_CEG_TEMP_ACEITE (por aprobar) |
| 1 | Respaldo nativo verificado (`RESTORE VERIFYONLY`): `MSSQL\Backup\GestorCT_antes_correcciones_20261128_1300.bak` |
| 2 | `detener.ps1 -Que traza` (PID 37940), `publicar.ps1` con la rama `portal` en el commit `2ad03a5` y `arrancar.ps1`. **TRAZA en producción, PID 49812.** Calibraciones migró `GestorCT` a la versión 4 (`sensores.diametro_vaina_mm`) y 5 (`pruebas.rev` y tabla `correcciones`) |
| 3 | Verificación: `/ct` carga sin errores, sirve `app.js?v=32` e `informe.js?v=13`; las dos pruebas oficiales siguen iguales (rev 0); 0 correcciones. Probado antes en la instancia de desarrollo (5070, `GestorCT_prueba`): intercambio de dos pruebas aprobadas con su aprobación, corrección inmediata, archivo en `Sustituidos` |
| 4 | Pendiente: sensores 131 y 132 tienen diámetro solo en pulgadas (0.24″), sin `diametro_vaina_mm` |

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `c8f9f0e` y arrancar (la columna `rev` y la tabla `correcciones` quedan y no estorban mientras no haya correcciones aplicadas).

## Publicación · corregir prueba en la pantalla de «Preparar prueba» (ficha y fotos nuevas) · 28-11-2026, 13:33–13:36 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Estación sin barrido ni calibración. Pruebas oficiales: METAL y ACEITE aprobadas, Rev. 1 (intercambio aprobado) |
| 1 | Respaldo nativo verificado: `MSSQL\Backup\GestorCT_antes_correccion_ficha_20261128_1333.bak` |
| 2 | `detener.ps1 -Que traza` (PID 49812), `publicar.ps1` con la rama `portal` en el commit `c03caa3` y `arrancar.ps1`. **TRAZA en producción, PID 42904.** Sin cambios de esquema |
| 3 | Verificación: `/ct` sirve `app.js?v=33`, `estilos.css?v=15`; la página `#/corregir/ID` carga con sus 4 secciones y la foto de la prueba; sin errores en la consola; las pruebas oficiales siguen en Rev. 1. Probado antes en desarrollo (5070 + Estación 5091): corrección con ficha y foto nueva aprobada (Rev. 2, `Sustituidos`), rechazo sin cambios |

**Vuelta atrás de esta publicación:** detener TRAZA, volver a publicar el commit `0db957b` y arrancar (la Estación seguiría mostrando la pantalla nueva: volver también sus archivos `wwwroot` a ese commit).

## Publicación · sensores: marca, modelo y serie opcionales (seguimiento por tag) · 30-11-2026, 17:31–17:36 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Decisión del usuario: en planta los sensores casi nunca traen marca ni serie; exigirlas obligaba a inventar («NA», «NA.», «NA1»). Estación sin barrido ni calibración, pozo desconectado |
| 1 | Respaldo nativo verificado (`RESTORE VERIFYONLY`): `MSSQL\Backup\GestorCT_antes_sinserie_publicacion_20261130_1731.bak` (y otro de las 17:25, usado para la copia de prueba `GestorCT_sinserie`) |
| 2 | Probado antes en el portal 5072 sobre `GestorCT_sinserie` y la Estación 5091 simulada: alta y edición de sensores sin marca/serie, rellenos a vacío, serie repetida rechazada (con y sin marca), «Preparar prueba» aceptada con un sensor sin serie. La prueba simulada de punta a punta no se terminó (el responsable pidió publicar) |
| 3 | `detener.ps1 -Que traza` (PID 42904), `publicar.ps1` con la rama `portal` en el commit `0ac84e5` y `arrancar.ps1`. **TRAZA en producción, PID 48516.** Fuera de servicio 15 s. Calibraciones migró `GestorCT` a la versión 6: `sensores.serie`, `fabricante` y `modelo` admiten NULL, índice `UX_sensores_serie` filtrado (`serie IS NOT NULL`); 265 de 265 sensores quedaron sin serie y sin marca (261 «GEN-…» y 4 «NA»/«NA.»/«NA1»); el modelo se conservó |
| 4 | Verificación: `/ct` sirve `app.js?v=34` e `informe.js?v=14`; API de sensores con `serie: null`; las 4 pruebas oficiales iguales (METAL y ACEITE aprobadas Rev. 1; A1 y CGT recibidas). Estación reiniciada (pestaña «Estacion 5081», misma configuración) |

**Vuelta atrás de esta publicación:** detener TRAZA, restaurar `GestorCT` desde `GestorCT_antes_sinserie_publicacion_20261130_1731.bak` (la versión 6 no se deshace sola: las series quedaron en NULL), volver a publicar el commit `33559ab` y arrancar; la Estación, a sus archivos de ese commit.

## Publicación · visor de fotos en Calibraciones (solo archivos web, sin reiniciar) · 30-11-2026, 17:59

| Paso | Resultado |
|---|---|
| 0 | Cambio solo de la página (`app.js`, `estilos.css`, `index.html`): el módulo sirve `/ct` desde `publicar\ct\wwwroot` con un `PhysicalFileProvider` (`no-cache`), así que no hace falta detener TRAZA |
| 1 | Probado antes en el portal 5072 sobre `GestorCT_prueba` (informe y «Corregir prueba»: abre el visor, no abre otra pestaña) |
| 2 | Comparación fuente ↔ publicado: solo esos 3 archivos distintos (`informe_ronda.js` igual). Copia de los publicados anteriores en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261130_1759_web_ct\`; copiados los nuevos (rama `portal`, commit `cbf4e65`) |
| 3 | Verificación: `/ct` sirve `app.js?v=35` y `estilos.css?v=16`; en el informe real de CHOCO2_U1_CEG_RH_TEMP_METAL la foto abre en el visor (1600 × 720). TRAZA sigue con el PID 48516 (sin interrupción) |

**Vuelta atrás:** copiar de vuelta los 3 archivos de `respaldo_publicacion_traza_20261130_1759_web_ct` a `publicar\ct\wwwroot` (sin reiniciar).

## Arranque automático al iniciar sesión · 01-12-2026, 08:05 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | La PC se reinició (Windows, 07:41) y ni TRAZA ni la Estación volvieron a arrancar. Se levantaron a mano: TRAZA PID 41404 (`arrancar.ps1`) |
| 1 | `produccion\instalar_arranque.ps1` creó dos tareas en `\TRAZA\` del Programador de tareas, al iniciar sesión `COOPELESCA\asossa`, sin límite de tiempo: **«TRAZA · Portal 5080»** (`arrancar.ps1` oculto, 1 min de espera) y **«TRAZA · Estación 5081»** (`arrancar_estacion.ps1` en ventana minimizada titulada «Estacion 5081 (TRAZA)», 2 min de espera, con `Pozo__Datos` de siempre). Sin contraseña ni administrador |
| 2 | Prueba con todo corriendo: las dos tareas no cambiaron nada (mismos PID; la del portal termina con 0x1 porque `arrancar.ps1` avisa «puerto ocupado», es lo esperado). Prueba en frío de la Estación: detenida (sin prueba en curso) y levantada por su tarea, con sus 5 pruebas locales |

**Cómo se maneja ahora:** la Estación corre en la ventana minimizada «Estacion 5081 (TRAZA)»; cerrarla la detiene (nunca durante una prueba). Para reiniciarla: cerrar esa ventana (o detener `GestorCT.Estacion.exe`) y `Start-ScheduledTask -TaskPath '\TRAZA\' -TaskName 'TRAZA · Estación 5081'`. Quitar el arranque automático: `instalar_arranque.ps1 -Quitar`.

## Publicación · informe con la gráfica del error en el tiempo (solo archivos web, sin reiniciar) · 01-12-2026, 08:19

| Paso | Resultado |
|---|---|
| 0 | `informe.js` 1.3 (común): nueva gráfica «Error del sensor durante la prueba (CH2 − CH1)» entre «Temperaturas durante la prueba» y la gráfica por punto (renombrada «Error del sensor en cada punto»). Graficador de la Estación con la tolerancia de la clase del sensor (antes, siempre B). Commit `1ff273a` |
| 1 | Probado en la Estación 5091 con la prueba real CHOCO2_U1_CGT_RH_TEMP_METAL: las medias de cada ventana (+1,370 · +1,758 · +2,237 · +2,731) coinciden con la tabla |
| 2 | Portal: copia de los anteriores en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261201_0819_informe\`; copiados `publicar\comun\informe.js` y `publicar\ct\wwwroot\index.html` (`informe.js?v=15`). Estación: sirve los archivos de la rama `portal` directamente (`informe.js?v=12`). Ninguno se reinició |
| 3 | Verificación en producción: el informe de la prueba CGT en `/ct` muestra las 3 gráficas en ese orden. Los informes ya archivados de pruebas aprobadas no cambian (se generan una vez); las nuevas aprobaciones salen con la gráfica nueva |

**Vuelta atrás:** copiar de vuelta los 2 archivos de `respaldo_publicacion_traza_20261201_0819_informe` al portal publicado; en la Estación, volver `GestorCT\Comun\informe.js` y `wwwroot` al commit `09d1721`.

## Publicación · firmas de los informes (técnico en la prueba, ingeniero en la ronda) · 01-12-2026, 12:5x (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Decisión del responsable: los informes individuales ya no los firma el ingeniero; los firma el técnico que hizo la prueba (nombre y fecha llenos). El informe general de la ronda sí lo firma el ingeniero: nombre de quien cerró la ronda (último `ronda.cerrar` de la bitácora) y fecha; en blanco con la ronda abierta. Commits `fb85b34` y `b287353` |
| 1 | Probado con datos de ejemplo (las tres firmas) y la consulta de la bitácora sobre `GestorCT` (solo lectura). Estación sin prueba, pozo desconectado |
| 2 | `detener.ps1 -Que traza` (PID 41404), `publicar.ps1` con la rama `portal` en el commit `b287353` y `arrancar.ps1`. **TRAZA en producción, PID 25976.** Sin cambios de esquema |
| 3 | Verificación: `/ct` sirve `informe.js?v=16` e `informe_ronda.js?v=5`; `/api/rondas/1/informe` trae `firma` (vacía: CHOCO2 2026-S2 está abierta). Estación: sirve `informe.js?v=13` desde la rama sin reiniciar. Los informes individuales ya archivados no cambian |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `953ace2` y arrancar; en la Estación, volver `GestorCT\Comun\informe.js` y `wwwroot\index.html` a ese commit.
## Publicación · encabezado de tablas legible y firma del ingeniero según quien inicia sesión · 01-12-2026, 12:54 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | `informe.js`: encabezado de las tablas con fondo claro y texto oscuro propios (no hereda el tema oscuro de la página). Informe general de ronda: firma el administrador que lo abre o descarga (un técnico, sin nombre); la copia archivada lleva a quien cerró la ronda; la fecha siempre llena (emisión o cierre). Commits `9c5171d` y `bc7cb06` |
| 1 | Probado con datos de ejemplo (encabezado sobre fondo oscuro; firma: administrador, técnico, sin datos, copia archivada). Estación sin barrido, pozo desconectado |
| 2 | `detener.ps1 -Que traza` (PID 25976), `publicar.ps1` con la rama `portal` en el commit `bc7cb06` y `arrancar.ps1`. **TRAZA en producción, PID 38196.** Sin cambios de esquema |
| 3 | Verificación: `/ct` sirve `informe.js?v=17` e `informe_ronda.js?v=6`; `/api/rondas/1/informe` trae la firma del usuario que consulta. Estación: `informe.js?v=14` desde la rama, sin reiniciar |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `2f10481` y arrancar; en la Estación, volver `GestorCT\Comun\informe.js` y `wwwroot\index.html` a ese commit.
## Publicación · correcciones por aprobar contadas aparte en Pruebas · 01-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | En la pestaña Pruebas, la fila del año y la de cada ronda decían «2 por aprobar» aunque además había 1 corrección por aprobar. Ahora van en chips separados: «N pruebas por aprobar» y «N correcciones por aprobar» (nuevo `n_corr_por_aprobar` en `/api/rondas`). Commit `9a13401` |
| 1 | Compilado; sintaxis de `app.js` revisada; conteo en `GestorCT` (solo lectura): CHOCO2 2026-S2, 2 pruebas y 1 corrección. Estación sin barrido, pozo desconectado |
| 2 | `detener.ps1 -Que traza` (PID 38196), `publicar.ps1` con la rama `portal` en el commit `9a13401` y `arrancar.ps1`. **TRAZA en producción, PID 42796.** Sin cambios de esquema |
| 3 | Verificación: `/ct` sirve `app.js?v=36`; `/api/rondas` trae `n_por_aprobar=2` y `n_corr_por_aprobar=1` para CHOCO2 2026-S2 |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `710f954` y arrancar.
## Publicación · ← → entre pruebas en el informe (solo archivos web, sin reiniciar) · 01-12-2026, 13:09 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | En el informe de una prueba, las teclas ← → (y los botones ‹ n de N ›) pasan a la prueba anterior o siguiente de la lista desde la que se abrió; por enlace directo, las de su ronda. Sin pasos extra en el historial (Esc y «← Pruebas» vuelven a la lista). Commit `175a763` |
| 1 | Probado en el portal 5072 sobre `GestorCT_prueba`: ronda de 14 pruebas, 2 → 3 → 4 → 3 de 14; Esc vuelve a la lista con la ronda abierta |
| 2 | Comparación fuente ↔ publicado: solo `app.js`, `estilos.css` e `index.html` distintos. Copia de los anteriores en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261201_1309_flechas\`; copiados los nuevos (rama `portal`, commit `175a763`) |
| 3 | Verificación: `/ct` sirve `app.js?v=37` y `estilos.css?v=17`. TRAZA sigue con el PID 42796 (sin interrupción) |

**Vuelta atrás:** copiar de vuelta los 3 archivos de `respaldo_publicacion_traza_20261201_1309_flechas` a `publicar\ct\wwwroot` (sin reiniciar).
## Publicación · informe 1.4 sin la gráfica «Error del sensor en cada punto» (solo archivos web, sin reiniciar) · 01-12-2026, 13:18 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Decisión del responsable: la gráfica por punto (eje de temperatura) confundía con la del error en el tiempo (orden distinto, sin rótulos P1…P4). Se quita del informe y de la vista compacta; los valores siguen en «Resultados por punto». Commit `ac90140` |
| 1 | Revisado con datos de ejemplo: el informe queda con «Temperaturas», «Error del sensor durante la prueba», «Resultados por punto», observaciones y revisión |
| 2 | Copia de los anteriores en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261201_1318_sin_grafica_punto\`; copiados `publicar\comun\informe.js` y `publicar\ct\wwwroot\index.html` (`informe.js?v=18`). Estación: sirve la rama `portal` directamente (`informe.js?v=15`). Ninguno se reinició (TRAZA sigue con el PID 42796) |
| 3 | Verificación: portal y Estación sirven `informe.js` 1.4 sin la gráfica. Los informes ya archivados de pruebas aprobadas no cambian |

**Vuelta atrás:** copiar de vuelta los 2 archivos de `respaldo_publicacion_traza_20261201_1318_sin_grafica_punto` al portal publicado; en la Estación, volver `GestorCT\Comun\informe.js` y `wwwroot\index.html` al commit `57b68da`.
## Publicación · Estación: revisión de la sonda de referencia (CH1) · 01-12-2026 (pedido del responsable)

| Paso | Resultado |
|---|---|
| 0 | Causa de los «no cumple» de CHOCO2 del 28-11: el 9143 tenía la referencia en ITS-90 (I90) con una Pt100 común (la referencia leyó ~2 % de menos: −0,53 °C a 30 °C, −1,9 °C a 100 °C). La Estación ahora avisa al conectar y al iniciar si CH1 está en I90 o en CVD con coeficientes genéricos (R0 = 100,0000, α = 0,00385055), y en cada punto si referencia − bloque supera 0,4 °C. Los avisos, los coeficientes de CH1 y, por punto, `bloque` y `ref_menos_bloque` quedan en la prueba; el informe 1.5 muestra la advertencia. Commit `e5b05fe` |
| 1 | Probado en una Estación 5091 simulada (sin servidor): con CVD y coeficientes propios no avisa; con la opción nueva del simulador «Referencia en ITS-90» avisa y se ve la franja roja; el informe muestra la advertencia y R0/α. El aviso por punto no se probó con una prueba completa |
| 2 | Estación 5081 sin prueba ni calibración (pozo desconectado): detenida (PID 26080) y levantada con su tarea programada. **Estación PID 39916**, datos de siempre; sirve `app.js?v=ct29`, `estilos.css?v=ct26`, `informe.js?v=16` |
| 3 | Portal 5080: pendiente copiar `comun\informe.js` 1.5 e `index.html` (`informe.js?v=19`) |

**Vuelta atrás:** volver los archivos de la Estación al commit `8b05546` y reiniciarla con su tarea.
## Publicación · clase «Estándar», informe 1.10 y correcciones de CHOCO2 · 01-12-2026, 15:30–15:50 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Decisión del responsable: nueva clase de sensor «Estándar», menos exigente que C, ±(1,0 + 0,015·|t|) °C (commits `e7419e7` y `973ff1f`: el portal recortaba la clase a 4 letras). Informes 1.7–1.10: encabezado centrado en el tag, secciones numeradas, más compacto, y en el resultado «Clase del sensor» + «Clasificación alcanzada» (commit `9da536b`) |
| 1 | Respaldo nativo verificado (`RESTORE VERIFYONLY`): `MSSQL\Backup\GestorCT_antes_correccion_estandar_20261201_1534.bak` |
| 2 | Estación reiniciada con su tarea (PID 49996). Portal: `detener.ps1`, `publicar.ps1` (commit `973ff1f`) y `arrancar.ps1` → **TRAZA PID 48892**. Después, solo archivos web (informe 1.10): copia de los anteriores en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261201_1549_clase_alcanzada\`; `/ct` sirve `informe.js?v=24`, `app.js?v=39`, `informe_ronda.js?v=8` |
| 3 | Correcciones enviadas desde el portal para las 4 pruebas de CHOCO2 2026-S2 (clase Estándar, observación del posible desajuste de la referencia por I90, motivo «pruebas iniciales de puesta en marcha»). **Pendientes de aprobación** por el ingeniero |

**Vuelta atrás:** web: copiar de vuelta los archivos de `respaldo_publicacion_traza_20261201_1549_clase_alcanzada`; portal: volver a publicar el commit `1ab44df`; datos: restaurar `GestorCT_antes_correccion_estandar_20261201_1534.bak`.
## Publicación · informe general de ronda 2.0 · 01-12-2026, 16:0x (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Informe general de ronda 2.0: página 1 con parámetros de la ronda, indicadores (KPIs, mayor |error|, mayor U, distribución de la clase alcanzada) y resultados por tag, con la firma; después, una ficha por sensor (tres por hoja) con gráficas pequeñas de temperaturas y error y su tabla de puntos. El servidor envía puntos completos y muestras reducidas (~240 por prueba); la copia archivada incluye `comun/informe.js` (plantilla 4). Commit `e012db8` |
| 1 | Probado en el portal 5072 con `GestorCT_prueba` (ronda CHAZ 2026-S2, 4 pruebas): PDF de 4 hojas, 3 fichas por hoja |
| 2 | `detener.ps1 -Que traza` (PID 48892), `publicar.ps1` con la rama `portal` en el commit `e012db8` y `arrancar.ps1`. **TRAZA en producción, PID 41868.** Sin cambios de esquema. Estación: `informe.js?v=22` desde la rama, sin reiniciar |
| 3 | Verificación: `/ct` sirve `informe.js?v=25` e `informe_ronda.js?v=9`; `/api/rondas/1/informe` (CHOCO2 2026-S2) trae 4 pruebas con 4 puntos y ~220–240 muestras cada una, y el patrón (9143) |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `6a3e423` y arrancar.
## Publicación · informe de ronda 2.1 (solo archivos web, sin reiniciar) · 01-12-2026, 18:11

| Paso | Resultado |
|---|---|
| 0 | La barra de indicadores mide la clase alcanzada frente a la clase del sensor («Mejor que su clase», «En su clase», «Por debajo de su clase») y lista en neutro las clases alcanzadas; se quita el aviso «Solo se incluyen las pruebas aprobadas…». Commit `8d73274` |
| 1 | Probado con CHOCO2 2026-S2 (ya con las 4 correcciones a Estándar aprobadas): 1 mejor que su clase (ACEITE: Estándar → C), 3 por debajo |
| 2 | Copia de los anteriores en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261201_1811_ronda21\`; copiados `informe_ronda.js` e `index.html` (`informe_ronda.js?v=10`). TRAZA sin reiniciar (PID 41868) |

**Vuelta atrás:** copiar de vuelta los 2 archivos del respaldo a `publicar\ct\wwwroot`.
## Publicación · descarga del informe general en PDF con el nombre de la ronda · 01-12-2026, 18:2x (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | El PDF impreso desde el navegador salía con el nombre de la pestaña, el encabezado y pie del navegador, los bordes del portal y sin colores de fondo. Botón nuevo «Descargar informe (PDF)» (`GET /api/rondas/{id}/informe.pdf`, generado con Edge sin ventana, nombre «Informe general de ronda <ronda>.pdf»); el .zip pasa a «Descargar todo (.zip)»; Ctrl+P imprime colores y sin bordes. Commit `3dbd8ab` |
| 1 | Probado en el portal 5072 (ronda CHAZ 2026-S2): PDF de 4 hojas, limpio y con colores, 3 fichas por hoja |
| 2 | `detener.ps1 -Que traza` (PID 41868), `publicar.ps1` con la rama `portal` en el commit `3dbd8ab` y `arrancar.ps1`. **TRAZA en producción, PID 50340.** Sin cambios de esquema. Estación: `informe.js?v=23` desde la rama |
| 3 | Verificación: `/ct` sirve `app.js?v=40`, `informe_ronda.js?v=11`, `informe.js?v=26`, `estilos.css?v=18`; `/api/rondas/1/informe.pdf` entrega «Informe general de ronda CHOCO2 2026-S2.pdf» |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `49ef5dc` y arrancar.
## Publicación · informe de ronda 2.2 (solo archivos web, sin reiniciar) · 01-12-2026, 18:50 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Dos fichas por página con gráficas más altas (ya no queda una sola por hoja), nota y firma lado a lado al final del resumen (más espacio para firmar), la nota del pie unida a la de clases, tags sin prueba en un bloque compacto. Commit `b2c9815` |
| 1 | Probado en el portal 5072 (ronda CHAZ 2026-S2, 29 tags): de 5 a 3 páginas, resumen y firma en la primera |
| 2 | Copia de los anteriores en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261201_1850_ronda22\`; copiados `informe_ronda.js` e `index.html` (`informe_ronda.js?v=12`). TRAZA sin reiniciar (PID 50340) |
| 3 | Verificación: «Informe general de ronda CHOCO2 2026-S2.pdf» sale en 3 páginas |

**Vuelta atrás:** copiar de vuelta los 2 archivos del respaldo a `publicar\ct\wwwroot`.
## Publicación · informe de ronda 2.3 (solo archivos web, sin reiniciar) · 01-12-2026, 18:55 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Firma a la izquierda con espacio arriba para firmar; la nota de clases pasa al pie de la primera página. Commit `70968fe` |
| 1 | Probado con los datos de CHOCO2 (HTML armado con `/api/rondas/1/informe` y PDF con Edge sin ventana): 3 páginas |
| 2 | Copia de los anteriores en `C:\Users\asossa\Documents\respaldo_publicacion_traza_20261201_1855_ronda23\`; copiados `informe_ronda.js` e `index.html` (`informe_ronda.js?v=13`). TRAZA sin reiniciar (PID 50340) |
| 3 | Verificación: «Informe general de ronda CHOCO2 2026-S2.pdf» sale en 3 páginas |

**Vuelta atrás:** copiar de vuelta los 2 archivos del respaldo a `publicar\ct\wwwroot`.
## Publicación · Excel profesional de cada prueba (Estación y .zip de la ronda) · 01-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Generador común `GestorCT\Comun\InformeExcel.cs`: hojas Informe (logo, tag, resultado, clase del sensor y alcanzada, sensor, prueba, patrón, ficha con fotos, observaciones, revisión, firma), Puntos, Muestras (error y tolerancia) y Gráficas (nativas). La Estación lo usa para su .xlsx y el .zip de la ronda incluye un Excel por prueba. Commit `9e9fc0d` |
| 1 | Probado en el portal 5072 (ronda CHAZ 2026-S2): Excel abre sin errores, 4 hojas, 2 gráficas, logo y foto |
| 2 | Estación: no estaba corriendo; levantada con su tarea (PID 29392). Portal: `detener.ps1 -Que traza` (PID 50340), `publicar.ps1` (commit `9e9fc0d`) y `arrancar.ps1` → **TRAZA PID 42784**. Sin cambios de esquema |
| 3 | Verificación: «CHOCO2 2026-S2.zip» trae el informe general, 4 PDF y 4 Excel |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `d58a44c` y arrancar; la Estación, a ese commit con su tarea.
## Publicación · «Enviar por correo» del informe general (borrador en Outlook) · 02-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Botón «Enviar por correo» en el informe general: el servidor genera el PDF del informe general y el .zip de la ronda y abre un borrador en el Outlook de escritorio (COM) con asunto, resumen y los dos adjuntos; el usuario pone destinatarios y lo envía. Solo desde la PC de TRAZA; queda en la bitácora (`ronda.correo`). Commit `80a15d0` |
| 1 | Requisito: Outlook 2016 con la cuenta de Microsoft 365 configurada (hecho el 02-12-2026; el Outlook nuevo no se puede automatizar). Probado en el portal 5072: borrador con «Informe general de ronda CHAZ 2026-S2.pdf» y «CHAZ 2026-S2.zip» |
| 2 | `detener.ps1 -Que traza` (PID 42784), `publicar.ps1` (commit `80a15d0`) y `arrancar.ps1` → **TRAZA PID 50064**. Sin cambios de esquema. `/ct` sirve `app.js?v=41` |
| 3 | La Estación 5081 no estaba corriendo (su tarea terminó con 0xC000013A: se cerró su ventana); levantada con su tarea → PID 47588 |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `7910499` y arrancar.
## Publicación · correo del informe general: ventana tipo Outlook y plantilla «enviado por TRAZA» · 02-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | «Enviar por correo» abre en TRAZA una ventana tipo Outlook (Para, CC, Asunto, adjuntos, barra de formato y vista previa del correo con el mensaje editable) y envía con Outlook 2016 en segundo plano, sin abrir ventanas, desde la cuenta del usuario; «Abrir en Outlook» lo deja como borrador. Plantilla profesional del servidor (franja TRAZA, ronda, indicadores, adjuntos, pie «enviado por TRAZA en nombre de …»), asunto con [TRAZA]. Commits `e7ed771` y `010ff2e` |
| 1 | Probado en el portal 5072: correo de prueba enviado a la cuenta del responsable y recibido; vista previa revisada |
| 2 | `detener.ps1 -Que traza` (PID 50064), `publicar.ps1` (commit `010ff2e`) y `arrancar.ps1` → **TRAZA PID 49972**. `/ct` sirve `app.js?v=44`, `estilos.css?v=22`; `/api/rondas/1/correo/vista` responde |
| 3 | La Estación 5081 volvió a terminar con 0xC000013A (ventana cerrada) después de levantarla a las 07:19; levantada otra vez con su tarea |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `d87b14f` y arrancar.
## Cambio · la Estación corre oculta, sin ventana, con registro · 02-12-2026, 08:11 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Diagnóstico: la tarea «TRAZA · Estación 5081» terminó cuatro veces con 0xC000013A (01-12 19:06; 02-12 07:12, 07:22 y 08:07): se cerraba su ventana de consola (o le llegaba un Ctrl+C). No hubo errores de .NET de la Estación; `detener.ps1` no la toca |
| 1 | `arrancar_estacion.ps1` compila y arranca `GestorCT.Estacion.exe` oculto (raíz de contenido = carpeta del proyecto, como `dotnet run`); salida en `datos\registro\consola.log` y cada arranque/final con código de salida en `datos\registro\arranques.log`. La tarea usa `-WindowStyle Hidden` (`Set-ScheduledTask`; `instalar_arranque.ps1` actualizado). Commit `1cf6a6e` |
| 2 | Arrancada con su tarea: **Estación PID 47332**, sin ventana, datos de siempre (`Proyectos\GestorCT\Estacion\datos`) |

**Cómo se maneja ahora:** reiniciar = `Stop-Process` sobre el PID que escucha en 5081 (nunca durante una prueba) y `Start-ScheduledTask -TaskPath '\TRAZA\' -TaskName 'TRAZA · Estación 5081'`. Si se detiene sola, `arranques.log` dice cuándo y con qué código.
**Vuelta atrás:** volver `arrancar_estacion.ps1` e `instalar_arranque.ps1` al commit `ecc0839` y volver la acción de la tarea a `-WindowStyle Minimized`.## Publicación · correo del informe general: resultados por tag y logos · 02-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Plantilla del correo: tabla «Resultados por tag» (tag, fecha, clase del sensor, clase alcanzada, resultado, \|error\| máx.), adjuntos en una sola línea, encabezado con el logo de TRAZA (versión clara con marco, `GestorCT\Comun\traza-correo.png`) a la izquierda y el de Coopelesca Electricidad a la derecha. Los logos van incrustados (adjuntos ocultos con Content-ID); la vista previa los sirve por `/ct/comun/`. Commit `437fd57` |
| 1 | Vista previa revisada por el responsable con los datos de CHOCO2 2026-S2 |
| 2 | `detener.ps1 -Que traza` (PID 49972), `publicar.ps1` (commit `437fd57`) y `arrancar.ps1` → **TRAZA PID 18308**. `/api/rondas/1/correo/vista` trae la tabla y el logo; `/ct/comun/traza-correo.png` responde 200 |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `c94b98d` y arrancar.
## Publicación · correo: mensaje por defecto con voz de sistema · 02-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | El mensaje por defecto de «Enviar por correo» ya no es personal («Buenas… Saludos cordiales» + nombre): es genérico, en voz de sistema, y cierra con «Mensaje generado por TRAZA · Gestor de Calibraciones de Temperatura». Commits `9ad0ce7` y `e49ff17` |
| 1 | `detener.ps1 -Que traza` (PID 18308), `publicar.ps1` (commit `e49ff17`) y `arrancar.ps1` → **TRAZA PID 42312**. `/api/rondas/1/correo/vista` trae el mensaje nuevo |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `21ab2da` y arrancar.
## Publicación · correo: logo de TRAZA para Outlook claro y oscuro · 02-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | En Outlook con modo oscuro el logo de TRAZA (fondo blanco dentro de la imagen) se veía como un recuadro blanco. Nuevo `traza-correo.png`: fondo transparente, texto turquesa `#13857a` y marco `#8cc7bd`, legible en fondo claro y oscuro como el de Coopelesca. Commit `e19e6a8` |
| 1 | `detener.ps1 -Que traza` (PID 42312), `publicar.ps1` (commit `e19e6a8`) y `arrancar.ps1` → **TRAZA PID 45648**. `/ct/comun/traza-correo.png` responde 200 con el logo nuevo |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `81e8f44` y arrancar.
## Publicación · documentos de la ronda en SharePoint (DIPE › TRAZA) y correo con enlaces · 02-12-2026, 09:33 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Botón «☁ Guardar en SharePoint» en el informe general: guarda el informe general y el PDF y el Excel de cada prueba aprobada en `TRAZA\Calibraciones\<central>\<ronda>\` (y `Pruebas\`) dentro de la carpeta que OneDrive sincroniza (`OneDrive - Coopelesca R. L\DIPE - Documentos\TRAZA`); OneDrive la sube al sitio DIPE. «Enviar por correo» ofrece «Enlaces a SharePoint» (por defecto) o «Adjuntar archivos». Configuración `GestorCT:SharePointCarpeta` / `SharePointUrl` en `appsettings.Produccion.json`. Bitácora `ronda.sharepoint`. Commit `90b929e` |
| 1 | Probado en el portal 5072 con una carpeta local: estructura de carpetas, enlaces (formato `…/Shared Documents/Forms/AllItems.aspx?id=…`), cambio entre enlaces y adjuntos en la ventana de correo |
| 2 | `detener.ps1 -Que traza` (PID 45648), `publicar.ps1` (commit `90b929e`) y `arrancar.ps1` → **TRAZA PID 51576**. `/ct` sirve `app.js?v=45`, `estilos.css?v=23`; el informe de CHOCO2 trae el enlace de SharePoint y la vista del correo viene en modo enlaces |

**Limitación:** depende de OneDrive en la sesión del usuario en esta PC; en el servidor se cambiará por Microsoft Graph (`Sites.Selected`, ver `docs\CONSULTAS_TI.md`) con las mismas carpetas y enlaces.
**Vuelta atrás:** detener TRAZA, volver a publicar el commit `7a055dc` y arrancar (los archivos ya subidos a DIPE › TRAZA quedan allí).
## Publicación · SharePoint: esperar a que OneDrive suba antes de abrir o enviar · 02-12-2026, 09:48 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Primera subida real (CHOCO2 2026-S2): la carpeta se abrió antes de que OneDrive terminara y SharePoint mostró «Error de representación desconocido»; al refrescar ya estaba. Ahora TRAZA consulta el estado de OneDrive de cada archivo (`System.StorageProviderState`: 1/2/3 = ya en la nube) y espera hasta 90 s antes de abrir la carpeta o de enviar el correo con enlaces; si no termina, avisa. Commit `a49c164` |
| 1 | `detener.ps1 -Que traza` (PID 51576), `publicar.ps1` (commit `a49c164`) y `arrancar.ps1` → **TRAZA PID 28764**. `/ct` sirve `app.js?v=46` |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `90b929e` y arrancar.
## Corrección · el correo ignoraba el mensaje editado · 02-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | La ventana de correo enviaba el texto como `mensajeHtml`; el servidor (JSON snake_case) espera `mensaje_html`, así que lo recibía vacío y usaba el mensaje por defecto. Ahora envía `mensaje_html` (Enviar y Abrir en Outlook). Commit `74dcd3c` |
| 1 | Solo cambia el navegador: se copiaron `app.js` e `index.html` a `publicar\ct\wwwroot` sin reiniciar TRAZA (PID 28764). `/ct` sirve `app.js?v=47` con el cambio |

**Vuelta atrás:** volver a copiar `app.js` e `index.html` del commit `a49c164`.
## Publicación · correo: mensaje editado (dos nombres) y CC independiente · 02-12-2026, 10:02 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | El mensaje editado seguía llegando por defecto (el correo de las 09:58 salió de una pestaña cargada antes de copiar `app.js` v47). El servidor ahora acepta `mensaje_html` y `mensajeHtml`. CC ya no usa el autorrelleno del navegador (se llenaba junto con Para): sugiere las direcciones usadas antes en TRAZA (localStorage). Commit `f8aad5d` |
| 1 | `detener.ps1 -Que traza` (PID 28764), `publicar.ps1` (commit `f8aad5d`) y `arrancar.ps1` → **TRAZA PID 50476**. `/ct` sirve `app.js?v=48` |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `74dcd3c` y arrancar.
## Publicación · Inicio con acceso directo a las rondas · 02-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Inicio (administradores): sección «Rondas» con tarjetas de las rondas abiertas y la última cerrada de cada central, cada una con «📄 Informe general», Pruebas y Tags; «Ver todas las rondas →». En «Por central», la ronda (abierta o la última) enlaza a su informe general y se quita el enlace «Informe» al informe por central (segundo formato que confundía). Los técnicos siguen con «Rondas abiertas». Commit `52cacc5` |
| 1 | Solo navegador: se copiaron `app.js`, `estilos.css` e `index.html` a `publicar\ct\wwwroot` sin reiniciar TRAZA (PID 50476). `/ct` sirve `app.js?v=49`, `estilos.css?v=24`; Inicio muestra CHOCO2 2026-S2 con su botón |

**Vuelta atrás:** volver a copiar esos tres archivos del commit `f8aad5d`.
## Publicación · Tags de TRAZA con la calibración de cada tag · 02-12-2026, 10:30 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Calibraciones `/api/tags` agrega la salud de la última prueba aprobada (id, resultado, clase del sensor, clase alcanzada, \|error\| máx.). Tags de TRAZA: columna «Calibración» (vigencia, resultado, fecha y clase de la última aprobada). Ficha: recuadro de salud con «📄 Ver informe» y enlace «Informe» por prueba (`/ct/#/informe?prueba=…`, el mismo informe de Calibraciones). Commit `2f1032d` |
| 1 | Probado en el portal 5072 (lista, ficha y enlace al informe) |
| 2 | `detener.ps1 -Que traza` (PID 50476), `publicar.ps1` (commit `2f1032d`) y `arrancar.ps1` → **TRAZA PID 53208**. `/api/calibraciones/tags` trae la salud de los 4 tags de CHOCO2 (1 cumple con clase C; 3 no cumplen, fuera de clase) |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `52cacc5` y arrancar.
## Publicación · estado «Requiere recalibración» · 02-12-2026, 10:35 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Un tag cuya última prueba aprobada NO cumple ya no sale «Al día»: queda «Requiere recalibración» (`requiere_recal`) hasta que una prueba nueva cumpla; «vence» se sigue informando. Tablero: KPI y columna «Recalibrar» por central (con enlace a esos tags); el Calendario adelanta la propuesta; «Vencen» en rondas puntuales los incluye; TRAZA lo muestra en rojo. Commit `949df63` |
| 1 | `detener.ps1 -Que traza` (PID 53208), `publicar.ps1` (commit `949df63`) y `arrancar.ps1` → **TRAZA PID 51928**. Tablero: CHOCO2 al día 1, requieren recalibración 3 (CEG_RH, CET_A1 y CGT_RH TEMP_METAL) |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `2f1032d` y arrancar.
## Publicación · Tags de TRAZA: paginador al pie, informe en PDF y gráfica en la ficha · 02-12-2026, 12:22 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Lista de Tags: paginador al pie («Página X de Y», primera/anterior/siguiente/última). «Ver informe» abre el PDF de la prueba en otra pestaña (nuevo `GET /ct/api/pruebas/{id}/informe.pdf`, inline: el PDF archivado o generado) en vez de llevar a Calibraciones. Ficha: gráfica pequeña de la última prueba aprobada; el clic abre la ventana grande con gráfica y puntos. Commit `00b495f` |
| 1 | Probado en el portal 5072 (PDF inline, gráfica y ventana, paginador a la página 2) |
| 2 | `detener.ps1 -Que traza` (PID 51928), `publicar.ps1` (commit `00b495f`) y `arrancar.ps1` → **TRAZA PID 24916**. El PDF de la prueba de CHOCO2_U1_CEG_TEMP_ACEITE responde (437 KB); `/app/vistas/tags.js` trae el paginador |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `949df63` y arrancar.
## Publicación · ficha de TRAZA: solo la prueba vigente y gráfica de error · 02-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | La sección Calibración de la ficha muestra solo la prueba vigente (la más reciente aprobada) con un único «Ver informe (PDF)»; se quita la lista de todas las pruebas (avisa si hay una más nueva por aprobar). Gráfica nueva del error (sensor − referencia) con la banda de tolerancia de la clase del sensor, en la ficha y en la ventana grande. Commit `d9e2682` |
| 1 | Solo navegador: se copiaron `web\app\ficha.js` y `traza.css` a `publicar\web\app` sin reiniciar TRAZA (PID 24916); `/app/ficha.js` y `/app/traza.css` ya sirven la versión nueva |

**Vuelta atrás:** volver a copiar esos dos archivos del commit `00b495f`.
## Publicación · terminología: los sensores se VERIFICAN · 02-12-2026, 12:46 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | «calibración/calibrar/calibrado» → «verificación/verificar/verificado» en todo lo de los sensores: portal TRAZA (menú «Verificaciones», Tags, ficha, gráficas), módulo /ct («Gestor de Verificaciones de Temperatura», tablero, estados), informe de la prueba («Informe de verificación por comparación»), informe general, Excel, correo (asunto y mensaje), carpeta de SharePoint `TRAZA/Verificaciones`, Estación. Se mantiene «calibración» del pozo 9143 y del certificado del patrón. Sin cambios de rutas, tablas ni configuración. Commit `261a819` |
| 1 | Estación reiniciada con su tarea (sin prueba en curso) → **Estación PID 51996** |
| 2 | `detener.ps1 -Que traza` (PID 24916), `publicar.ps1` (commit `261a819`) y `arrancar.ps1` → **TRAZA PID 42052**. `/ct` sirve `app.js?v=51`; el menú dice «Verificaciones». Los 4 informes de pruebas aprobadas archivados se regeneraron con el título nuevo (datos y huellas intactos) |

**Nota:** lo ya subido a SharePoint quedó en `TRAZA/Calibraciones/…`; lo nuevo va a `TRAZA/Verificaciones/…`.
**Vuelta atrás:** detener TRAZA, volver a publicar el commit `d9e2682` y arrancar; reiniciar la Estación desde ese commit.
## Publicación · Arquitectura con plano de red descendente · 03-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Vista Arquitectura: plano descendente (SVG propio, sin librerías) con zonas por nodo IDAS acomodadas en filas, íconos, conexiones animadas, zoom y arrastre; «Lista» queda como segunda vista. Commit `9e8558e` |
| 1 | Al publicar, TRAZA **estaba detenido** desde el 02-12 ~14:05: lo había arrancado `arrancar.ps1` desde la sesión de Claude (proceso hijo) y se cayó al reiniciarse esa sesión. Se arrancó con su tarea programada `\TRAZA\TRAZA · Portal 5080` → **TRAZA PID 27312**, independiente de la sesión |
| 2 | Se copiaron `web\app\vistas\plano.js` (nuevo), `vistas\arquitectura.js`, `iconos.js` y `traza.css` a `publicar\web\app`; el portal sirve la versión nueva |

**Lección:** después de `publicar.ps1`, arrancar TRAZA SIEMPRE con `Start-ScheduledTask -TaskPath '\TRAZA\' -TaskName 'TRAZA · Portal 5080'`, no con `arrancar.ps1` desde una consola que se puede cerrar.
**Nota:** en ese momento HISTORIAN03 (172.23.102.194) no respondía (sondeo de salud en error desde el 02-12 13:49; ¿VPN?).
## Publicación · Arquitectura › Planta (la unidad con todos sus tags) · 03-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Nueva vista «Planta» en Arquitectura: la unidad Francis horizontal como casa de máquinas (modelo Doña Julia, pantallas del SCADA), con HISTORIAN03, PC del SCADA y red de planta arriba; cada tag de la unidad es un punto del color de su salud en la bandeja de su sistema; clic en punto = ficha, en sistema = su lista; selector de unidad. Commit `483fd64` |
| 1 | Probado en el portal 5072 con CHDJ U1 (426 tags ubicados; 68 en «Sin ubicar») |
| 2 | Solo navegador: se copiaron `vistas\planta.js` (nuevo), `vistas\arquitectura.js` y `traza.css` a `publicar\web\app` sin reiniciar TRAZA (PID 27312) |

**Vuelta atrás:** volver a copiar `arquitectura.js` y `traza.css` del commit `9e8558e` (planta.js queda sin uso).
## Publicación · Arquitectura: una central a la vez y Planta de toda la central · 03-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Arquitectura ya no tiene «Todas»: siempre una central (la última vista o la de más tags). Planta dibuja toda la central en un solo gráfico (un bloque por unidad U1, U2… y otro por los comunes COM, ENB…), con zoom, arrastre y «Ajustar»; clic en un sistema abre una ventana con sus tags. Commit `2695da2` |
| 1 | Probado en el portal 5072 con CHDJ (1 110 tags: U1 426, U2 421, COM 261, ENB 2) |
| 2 | Solo navegador: se copiaron `vistas\planta.js`, `vistas\arquitectura.js` y `traza.css` a `publicar\web\app` sin reiniciar TRAZA (PID 27312) |

**Vuelta atrás:** volver a copiar esos tres archivos del commit `483fd64`.
## Publicación · Planta: selector de área e IP y modelo de los equipos · 03-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Planta: botones «Toda la central · U1 · U2 · COM · ENB» que ajustan la vista al bloque (y clic en el título del bloque); IP y modelo bajo cada equipo desde `web\app\datos\planta_equipos.js` (CHDJ cargado desde las pantallas del SCADA; «?» = por confirmar). Commit `a8f986c` |
| 1 | Solo navegador: se copiaron `vistas\planta.js`, `datos\planta_equipos.js` (nuevo) y `traza.css` a `publicar\web\app` sin reiniciar TRAZA (PID 27312) |

**Vuelta atrás:** volver a copiar `planta.js` y `traza.css` del commit `92fe419`.

## Publicación · Planta: cableado de señales de cada sistema al PLC · 03-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Planta: canaleta desde el PLC de cada unidad por la casa de máquinas y un cable por sistema con su número de señales; en los comunes, una canaleta y un cable por caja; interruptor «Cableado» y resaltado al pasar el mouse. Commit `d94fce2` |
| 1 | Solo navegador: se copiaron `vistas\planta.js` y `traza.css` a `publicar\web\app` sin reiniciar TRAZA (PID 27312); verificado que el 5080 sirve la versión nueva |

**Vuelta atrás:** volver a copiar `planta.js` y `traza.css` del commit `a8f986c`.

## Publicación · Planta: sin cableado y un solo PLC por unidad · 03-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Se quita la capa de cableado (revert `8f123a7`, a pedido del responsable: «no sirve de mucho»); se quita el segundo dibujo «PLC de U1», que no tenía tags ni conexión, y la caja «PLC de la unidad» muestra sus IP y modelo. Commit `798da02` |
| 1 | Solo navegador: se copiaron `vistas\planta.js` y `traza.css` a `publicar\web\app` sin reiniciar TRAZA (PID 27312); verificado que el 5080 sirve la versión nueva |

**Vuelta atrás:** volver a copiar `planta.js` y `traza.css` del commit `a8f986c` (estado sin cableado y con los dos PLC).

## Publicación · Planta: Operación (OPE) y equipos de todas las centrales · 03-12-2026 (con la aprobación del responsable)

| Paso | Resultado |
|---|---|
| 0 | Caja «Operación» (OPE) en la franja de red de cada unidad; `datos\planta_equipos.js` con CUBU, CHPL, CHLE, CHAZ1, CHAZ2 y CHOCO1-3 desde la configuración de HISTORIAN03 (topics, nodo IDAS o lectura directa, AVR, medidores). Commit `131f3a7` |
| 1 | Solo navegador: se copiaron `vistas\planta.js` y `datos\planta_equipos.js` a `publicar\web\app` sin reiniciar TRAZA (PID 27312); verificado que el 5080 sirve la versión nueva |

**Vuelta atrás:** volver a copiar esos dos archivos del commit `798da02`.

## Publicación · rondas compartidas, Calendario de rondas y Verificaciones de presión (Gestor CP) · 06-12-2026, 18:42–18:46 (pedido del responsable)

| Paso | Resultado |
|---|---|
| 0 | Rama `presion` (commits `197aca7` agente del 754, `a0ee2c9` Gestor CP, `7a6b8e6` rondas compartidas y Calendario) unida a `portal` por avance rápido. Probado antes en el 5070 sobre las bases `_prueba`: importación única, alta/edición/cierre/eliminación, traslapes por unidad, copia en CP, reasignación de pruebas, bloqueo de eliminación con pruebas, portal. Estación sin barrido, pozo desconectado |
| 1 | Respaldo nativo con `CHECKSUM` y `RESTORE VERIFYONLY`: `MSSQL\Backup\GestorTags_antes_rondas_publicacion_20261206_1842.bak` (140,2 MB) y `GestorCT_antes_rondas_publicacion_20261206_1842.bak` (12,3 MB) |
| 2 | `detener.ps1 -Que traza` (PID 27312), `publicar.ps1` (commit `7a6b8e6`) y `Start-ScheduledTask '\TRAZA\TRAZA · Portal 5080'` → **TRAZA PID 51416**. Fuera de servicio 12 s. Esquemas: `GestorTags` **v12** (`gestion.ronda`, `ronda_tag`, `ronda_cambio`, `ronda_importacion`), `GestorCT` **v7** (`rondas.unidad_gen`, `cerrada_por`, `cerrada_en`), base nueva **`GestorCP` v2** |
| 3 | Registro: «Se importaron 1 rondas de GestorCT (4 tags de rondas puntuales)» (CHOCO2 2026-S2, puntual, cerrada; mismo id 1); Gestor CP sincronizó 72 transmisores en bar y 193 candidatos a presostato. Verificación: `/api/v1/rondas` (1 ronda, avance ct 4/4 aprobados, cp 0), `/ct/api/rondas` igual que antes, `/cp/` responde, portal sirve las áreas «Calendario de rondas» y «Verificaciones de presión» |

**Desde ahora** las rondas se crean, cambian y cierran en el calendario central (área «Calendario de rondas» o la página de rondas de Verificaciones); las dos bases guardan una copia con los mismos ids.
**Vuelta atrás:** detener TRAZA, volver a publicar el commit `6299b3f` y arrancar con la tarea. Las columnas y tablas nuevas no estorban al código anterior; si hiciera falta, restaurar los dos `.bak` de arriba (y la base `GestorCP` se puede borrar).

## Publicación · Taller de nombres: reorganización de los sistemas · 07-12-2026, 09:02–09:04 (pedido del responsable)

| Paso | Resultado |
|---|---|
| 0 | Rama `sistemas-taller` (commit `e112753`) unida a `portal` por avance rápido. Probado antes en un TRAZA de desarrollo en el 5071 sobre `GestorTags_prueba` (diccionario, árbol de carpetas, sugerencia automática, Planta). Simulación contra el 5080 con los mismos números que en desarrollo |
| 1 | Respaldo nativo con `CHECKSUM` y `RESTORE VERIFYONLY`: `MSSQL\Backup\GestorTags_antes_sistemas_publicacion_20261207_0902.bak` |
| 2 | `detener.ps1 -Que traza` (PID 51416), `publicar.ps1` y `Start-ScheduledTask '\TRAZA\TRAZA · Portal 5080'` → **TRAZA PID 1944**. Fuera de servicio 15 s. Sin cambios de esquema |
| 3 | `migraciones\2026-12-07_sistemas_taller.ps1 -Url http://localhost:5080 -Produccion -Aplicar` (por la API: bitácora `gestion.cambios` y tiempo real). COJ → CEG 237, CGG 208, CET 158, CGT 77; OHR→HPU 298, OHL→LPU 338, PRO→PROT 414, SUB→ST 155, MED→MET 543, OPE→CONT 243, SAX→SSP 93 y PLG 30; TRAFO 178 (SUB 133, OBH 20, GEN 12, SAX 7, PRO 6). 2.972 tags movidos, 19 códigos de sistema, 8 borrados, 1 solicitud de cambio al día. Los 6 `CUBU_U*_CCG_*` (bajas; CCG = CGG) con clasificación manual CGG en el catálogo. Informe y respaldo JSON previo en `publicar\datos\migraciones\` |

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `9e8b261` y arrancar con la tarea; restaurar el `.bak` de arriba (o volver a escribir los documentos del respaldo JSON por la API).
## Publicación · Gestor CP v3 (pruebas fuera de ronda) · 09-12-2026, 11:41–11:43 (pedido del responsable)

| Paso | Resultado |
|---|---|
| 0 | `portal` llevada por avance rápido a `sistemas-taller` (`e5edd19`; la página del Taller ya estaba copiada en producción) y unida con `presion` (`ba540db` portal de la Estación 5082 y Gestor CP v3) → `b397c1e`. Probado antes en el 5070 sobre `GestorCP_prueba`: transmisor con ronda, presostato fuera de ronda con motivo y los 4 rechazos de la regla |
| 1 | Respaldo nativo con `CHECKSUM` y `RESTORE VERIFYONLY`: `MSSQL\Backup\GestorCP_antes_v3_publicacion_20261209_1141.bak` (GestorCP v2, 0 pruebas) |
| 2 | `detener.ps1 -Que traza` (PID 1944), `publicar.ps1` y `Start-ScheduledTask '\TRAZA\TRAZA · Portal 5080'` → **TRAZA PID 26820**. Fuera de servicio 19 s. Esquema `GestorCP` **v3** (`pruebas.fuera_ronda`, `pruebas.motivo_fuera_ronda`) |
| 3 | Verificación: `/`, `/cp/`, `/cp/api/yo`, `/cp/api/rondas`, `/api/v1/rondas`, `/ct/api/rondas` responden 200; la página del Taller publicada es la misma de `e5edd19` |

**Desde ahora** `POST /cp/api/pruebas` exige motivo en las pruebas fuera de ronda y rechaza una prueba real cuyo tag no cae en ninguna ronda ese día. El portal de la Estación (`TrazaEstacion\Portal`, 5082) todavía no corre en producción.
**Vuelta atrás:** detener TRAZA, volver a publicar el commit `e5edd19` y arrancar con la tarea. Las columnas nuevas tienen valor por defecto y no estorban al código anterior; si hiciera falta, restaurar el `.bak` de arriba.

## Publicación · Gestor CP fase 4 (informes PDF y tablero) · 09-12-2026, 12:14 (pedido del responsable)

| Paso | Resultado |
|---|---|
| 0 | Se unió `presion` en `portal` (`38acb78`, fase 4, y `cdd76c2`, diseño de la Estación) → `4319aa1`. La página del Taller sigue siendo la de `e5edd19` (`71b0602…` en la rama y en `publicar`). Antes se probó en el 5070 sobre `GestorCP_prueba` el PDF del transmisor, el del presostato y el de la ronda 17, y en el 5082 el puente de la Estación |
| 1 | Respaldo nativo con `CHECKSUM` y `RESTORE VERIFYONLY`: `MSSQL\Backup\GestorCP_antes_fase4_publicacion_20261209_1214.bak` (GestorCP v3, 0 pruebas) |
| 2 | `detener.ps1 -Que traza` (PID 26820), `publicar.ps1` y `Start-ScheduledTask '\TRAZA\TRAZA · Portal 5080'` → **TRAZA PID 13016**. Estuvo fuera de servicio 17 s. **El esquema no cambia** (sigue en v3) |
| 3 | Verificación: responden 200 `/`, `/cp/` (`app.js?v=5`), `/cp/informe_cp.js`, `/cp/api/yo`, `/cp/api/tablero` (trae las listas nuevas), `/cp/api/rondas`, `/api/v1/rondas` y `/ct/api/rondas`. Una prueba inexistente en `/cp/api/pruebas/{id}/informe.pdf` responde 404. Todavía no hay rondas ni pruebas de presión en producción: el primer PDF real saldrá con la primera prueba. Usa el mismo motor que los informes de Gestor CT |

**Desde ahora:**
- Gestor CP ofrece «Ver informe» y «Descargar PDF» en cada prueba y en cada ronda.
- El informe general de la ronda incluye solo las pruebas aprobadas.
- El tablero muestra las pruebas por aprobar, los vencimientos de patrones y lo que no cumplió.
- El portal de la Estación (5082) todavía no corre en producción.

**Vuelta atrás:** detener TRAZA, volver a publicar el commit `9a03bb5` y arrancar con la tarea. No hay cambios de base.

## Publicación · Gestor CP v4 (respaldo y descartes) y Estación de presión en producción · 09-12-2026, 12:32–12:34 (pedido del responsable)

| Paso | Resultado |
|---|---|
| 0 | `presion` (`80c190e`: respaldo automático y descartes; `ddf19e6`: arranque automático de la Estación de presión) se unió en `portal` → `f421e6e`. La página del Taller sigue siendo la de `e5edd19` (`71b0602…`). Antes se probó en el 5070 y el 5082: restauración completa del respaldo (las 16 tablas iguales), descartes (repetido, 409, 400) y el arranque y la parada con los scripts |
| 1 | Respaldo nativo con `CHECKSUM` y `RESTORE VERIFYONLY`: `MSSQL\Backup\GestorCP_antes_v4_publicacion_20261209_1232.bak` (GestorCP v3, 0 pruebas) |
| 2 | `detener.ps1 -Que traza` (PID 13016), `publicar.ps1` y `Start-ScheduledTask '\TRAZA\TRAZA · Portal 5080'` → **TRAZA PID 59080**. Estuvo fuera de servicio 17 s. Esquema `GestorCP` **v4** (tabla `descartes`) con `ALLOW_SNAPSHOT_ISOLATION` |
| 3 | Verificación: responden 200 `/`, `/cp/`, `/cp/api/yo`, `/cp/api/tablero`, `/cp/api/descartes`, `/cp/api/rondas`, `/api/v1/rondas` y `/ct/api/rondas`. El primer respaldo automático es `Proyectos\GestorCP\datos\respaldos\gestorcp_20261209_1233.json.gz` |
| 4 | Se instalaron las tareas con `instalar_arranque_presion.ps1` y se arrancaron: **`\TRAZA\TRAZA · Estación presión 5082`** (PID 42144) y **`\TRAZA\TRAZA · Agente 754 5091`** (PID 56044, 32 bits, `dpclnk3.dll` encontrada). Corren desde esta carpeta (`portal`). Datos en `Proyectos\TrazaEstacion\datos` y `\agente754`. El portal habla con TRAZA 5080 con la cuenta de Windows. La Estación de temperatura (5081) no se tocó |

**Desde ahora:**
- La Estación de presión (http://localhost:5082) arranca sola al iniciar sesión.
- Las pruebas reales que envía llegan a Gestor CP de producción.
- Los descartes se avisan a TRAZA.
- GestorCP se respalda solo cada 24 h.
- En desarrollo, el portal de la Estación ya no puede usar el puerto 5082: hay que usar otro (por ejemplo `$env:Urls='http://localhost:5083'`) o detener el de producción.

**Vuelta atrás:**
- Estación de presión: `detener.ps1 -Que presion` y `instalar_arranque_presion.ps1 -Quitar`.
- TRAZA: volver a publicar el commit `04ab140` y arrancar con la tarea. La tabla `descartes` no estorba al código anterior; si hiciera falta, restaurar el `.bak` de arriba.

## Publicación · la Estación y sus agentes corren lo publicado, no el código · 14-12-2026, 13:03–13:05 (con la aprobación del responsable)

Antes, `arrancar_estacion_portal.ps1` y `arrancar_estacion_presion.ps1` compilaban `Documents\TRAZA` en cada arranque: cualquier cambio a medias en el código llegaba a producción con el siguiente reinicio. Ahora corren una copia publicada, igual que TRAZA.

| Paso | Qué se hizo |
|---|---|
| 1 | `publicar_estacion.ps1` (nuevo) publica en Release `portal`, `pozo` y `agente` en `TrazaEstacion\publicar\<pieza>_nuevo`, con un `VERSION.txt` (commit y hora). No detiene nada |
| 2 | Los dos scripts de arranque ya no compilan. Si hay `<pieza>_nuevo` lo ponen en uso y dejan la anterior en `<pieza>_anterior`. Arrancan `publicar\<pieza>\*.exe`; `arranques.log` anota la versión |
| 3 | Sin prueba en curso (pozo sin barrido, 754 libre) se reiniciaron las tres piezas con sus tareas: **Estación 5081 PID 55572**, **agente 754 5091 PID 54228**, **agente pozo 5092 PID 39076**, todas desde `TrazaEstacion\publicar\`, commit `e0fa1b8` |
| 4 | Verificación: `/api/info` (TRAZA 5080, no desarrollo), `/api/cp/yo`, `/api/ct/yo` y `/comun/informe.js` responden 200; `app.js?v=28`; el pozo está en COM6, no simulado (se conecta desde la pantalla, como antes); el 754 está en COM3, con la DLL encontrada y libre |

**Desde ahora, para poner en la Estación un cambio ya probado y con commit:**
1. `powershell -ExecutionPolicy Bypass -File Traza\produccion\publicar_estacion.ps1` (o `-Que portal|pozo|agente`). No corta nada.
2. Sin pruebas corriendo: detener la pieza y arrancarla con su tarea (`TRAZA · Estación portal 5081`, `TRAZA · Agente pozo 5092`, `TRAZA · Agente 754 5091`).

Editar `Documents\TRAZA` ya no afecta a la Estación hasta que se publique.

**Vuelta atrás de una pieza:** detenerla, renombrar `publicar\<pieza>` a `<pieza>_mala` y `<pieza>_anterior` a `<pieza>`, y arrancarla con su tarea.

## Publicación · los datos de producción pasan a `Documents\TRAZA_datos` · 14-12-2026, 13:10–13:12 (con la aprobación del responsable)

| Paso | Qué se hizo |
|---|---|
| 1 | Sin prueba en curso se detuvieron TRAZA 5080 (PID 56532), la Estación 5081, el agente pozo 5092 y el agente 754 5091 |
| 2 | Se copiaron con robocopy, comprobando la cantidad de archivos: respaldos de tags, calibraciones y presión, informes de calibraciones, y los datos de la Estación y de los dos agentes → `Documents\TRAZA_datos\{tags,calibraciones,presion,estacion}` (ver su `LEEME.md`) |
| 3 | Rutas nuevas en `appsettings.Produccion.json` (publicado y en git) y en `arrancar_estacion_portal.ps1` y `arrancar_estacion_presion.ps1` |
| 4 | Arranque con las tareas: **TRAZA PID 46648**, **Estación 51276**, **agente 754 52428**, **agente pozo 58172**. Verificación: `/`, `/cp/api/yo`, `/ct/api/rondas` y `/api/v1/tags` responden 200; los tres respaldos ven el último (12:25, «hace 0.8 h»); la Estación muestra el registro y los trabajos anteriores desde la carpeta nueva |
| 5 | Las carpetas viejas de `Proyectos` quedaron renombradas con `.movido-20261214`; no se borró nada |

**Vuelta atrás:** detener las cuatro piezas, quitar el sufijo de las carpetas de `Proyectos`, volver a las rutas anteriores (commit anterior a este) y arrancar con las tareas.
