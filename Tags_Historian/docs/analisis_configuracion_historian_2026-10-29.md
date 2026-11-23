# Análisis de la exportación de configuración del Historian (29-10-2026)

Fuente: historian_config_29-10-2026.txt (exportación del Configuration Export/Import de AVEVA Historian, servidor HISTORIAN03).

## Inventario
- 4,875 tags de proceso: 1,798 analógicos y 3,077 discretos. Hay 0 tags string, 1 tag de evento (SysStatusEvent) y 2 snapshot.
- 3,074 tags de resumen automático (.1H, AutoStructureTag). Unos 1,021 tienen un tag fuente que ya no existe.
- 23 tags replicados de potencia a 15 min (.15M, Local Replication).
- El historial registra 6,393 tags creados, de los cuales 1,946 ya no existen.
- La mayoría se creó en 2021 desde HISTORIAN02\adming (migración inicial). Desde 2022 se crean desde HISTORIAN03\adming.
- 53 gráficos guardados (usuarios COOPELESCA\fesquivel, ovenegas, bcarrillo, dsalas, mleiton).

## Prefijo de planta → central
| Prefijo(s) | Central | Tags | Unidades |
|---|---|---|---|
| CHDJ | Doña Julia (complejo Cubujuquí) | ~1,105 | U1, U2 |
| CHAZ, CHAZ_S1, CHAZ_S2, CHAZ1, CHAZ2, CHAZS2 | Aguas Zarcas | ~803 | S1-U1, S2-U1, S2-U2 |
| CUBU | Cubujuquí | ~725 | U1, U2 |
| CHPL | Platanar | 622 | U1, U2 |
| CHOCO2, CHOCO2U1, CHOCO2U2 | Chocosuela II | ~601 | U1, U2 |
| CHLE | La Esperanza | 473 | U1, U2 |
| CHOCO3 | Chocosuela III | 281 | 1 unidad |
| CHOCO1 | Chocosuela I | 231 | 1 unidad |
| SOLAR_SR | Parque Solar | 24 | medidor ION8650 + reconectador |

## Adquisición
- SIDIR (Siemens S7) es la fuente principal: PLCs de unidad y comunes.
- MBTCP (Modbus TCP) se usa para medidores ION7550/7650/7600/8650 y PM800, relés SR489 y AVR DECS-200.
- Gateway (OPC UA desde Kepware y VNODE) trae los AVR DECS-250, los relés 7UM85/7SJ85 y CHDJ.
- Hay IDAS remotos con store-and-forward por planta, en la subred 172.21.x:
  - .11 = CUBU
  - .21 = CHDJ
  - .51, .52 y .53 = Chocosuela (sin tags o casi sin tags asignados)
  - .61 = CHPL
  - .71 = CHLE
  - .82.11 = CHAZ S2
- 2,608 tags todavía se adquieren por el IDAS local del servidor.

## Hallazgos de taxonomía y calidad
- El patrón dominante es `PLANTA_[UNIDAD]_[SISTEMA]_[VARIABLE]_[CALIFICADOR]`, separado con "_", pero no se aplica de forma consistente.
- Una misma central aparece con varios prefijos: CHAZ_S2, CHAZ2 y CHAZS2; CHOCO2_U1 y CHOCO2U1.
- CHOCO1 y CHOCO3 omiten el token de unidad.
- Hay sinónimos mezclados: TRIP/DISPARO, ALARM/ALARMA, COM/COMUN, DECS250/DECS-250, KW/Kw/kW, CONT/CANT (estos últimos son duplicados INT/DINT).
- El orden de los tokens varía: TEMP_BOB vs BOB_TEMP.
- Hay 255 nombres con minúsculas y 368 con caracteres fuera de [A-Z0-9_-.], como ( ) % # y espacios.
- Hay unos 15 tags de prueba (test, kw_test, Cubu_u2_kw…).
- 247 tags no tienen descripción. Muchas descripciones son genéricas y repetidas ("POTENCIA ACTIVA").
- 373 descripciones tienen caracteres dañados (�) en lugar de tildes, ñ y °.
- Unidades de ingeniería:
  - 217 tags usan "t/h" para contadores y horómetros.
  - 94 usan "units/s".
  - 173 tienen unidad None.
- Rangos de ingeniería: 853 analógicos tienen el rango por defecto 0–1 y 695 tienen 0–100.
- Almacenamiento: todo es Delta con deadband 0, salvo 128 cíclicos. CurrentEditor = Historian en todos los tags.
- Los mensajes de los discretos usan 18 pares distintos, y algunos están invertidos (NORMAL/FALLA vs FALLA/NORMAL).
- La propiedad extendida Alias/Location existe en 1,796 tags, pero está vacía en todos.
