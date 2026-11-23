# Resultados de consultas SQL (solo lectura)

| Archivo | Consulta | Fecha |
|---|---|---|
| `01_permisos_r1.csv` … `_r3.csv` | `sql\01_verificar_permisos.sql` (identidad, roles fijos, permisos de base) | 2026-11-03 |
| `01b_roles_permisos_r1.csv`, `_r2.csv` | `sql\01b_roles_y_permisos_objeto.sql` (roles de base; permisos sobre Tag y Live) | 2026-11-03 |
| `01_permisos_20261105_r1.csv` … `_r3.csv` | `sql\01_verificar_permisos.sql`, revalidación después del cambio de TI: rol `aaUsers`, solo CONNECT a nivel de base | 2026-11-05 |
| `01b_roles_permisos_20261105_r1.csv`, `_r2.csv` | `sql\01b_roles_y_permisos_objeto.sql`, revalidación: solo SELECT sobre Tag y Live | 2026-11-05 |
| `01d_permisos_escritura_20261105.csv` | `sql\01d_permisos_escritura_objetos.sql`: 413 filas. EXECUTE en 197 procedimientos (124 aa, 67 ww_, 6 sp_) y 33 funciones; INSERT/UPDATE/DELETE en 12 tablas de cliente (reportes, gráficos, comentarios, grupos y espacios de nombres privados, UserDetail). Nada sobre Tag, Live ni configuración de tags | 2026-11-05 |
| `01_permisos_20261120_r1.csv` … `_r3.csv`, `01b_roles_permisos_20261120_r1.csv`, `_r2.csv`, `01d_permisos_escritura_20261120.csv` | `sql\01_verificar_permisos.sql`, `sql\01b_roles_y_permisos_objeto.sql` y `sql\01d_permisos_escritura_objetos.sql`, revalidación pedida por el usuario: **idénticos** al 2026-11-05 (rol `aaUsers`; sin roles fijos; solo SELECT sobre Tag y Live; las mismas 413 filas de EXECUTE/INSERT/UPDATE/DELETE: INSERT en 13 tablas de cliente, UPDATE/DELETE en 12) | 2026-11-20 |
| `05_columnas_tag_io.csv` | `sql\05_columnas_tag_io.sql`: columnas de Tag, Topic, IOServer, IODriver y tablas por tipo | 2026-11-05 |
| `06_direcciones_repetidas_20261105.csv` | `sql\06_direcciones_repetidas.sql`: 93 tags que comparten 46 direcciones exactas (IOServer + Topic + ItemName) | 2026-11-05 |
| `07_live_analogicos_20261105.csv` | `sql\07_live_analogicos.sql`: último valor de 2.072 tags analógicos (Live) | 2026-11-05 |
| `07b_candidatos_mismo_valor_20261105.csv` | Derivado de 07 + configuración del reporte: 50 tags (24 grupos) de la misma central con el mismo valor no entero y dirección distinta | 2026-11-05 |
| `07c_valores_de_error_20261105.csv` | Derivado de 07: tags de CHPL con valores repetidos que parecen de error (6553.5, -0.1, -0.001) | 2026-11-05 |
| `02_inventario_tablas.csv` | `sql\02_inventario_tablas.sql` (127 tablas y 64 vistas, todas del esquema dbo) | 2026-11-03 |
| `08_errores_nombre_actual_20261111.csv` | Sin consulta al servidor: derivado de la configuración exportada en el reporte (29-10-2026, 4.874 tags sin Sys*). 630 tags cuyo nombre actual incumple las reglas (solo A-Z, 0-9 y _; sin __ ni _ al inicio/final; ≤256). Una fila por tag con sus errores; separador `;`. La Ñ viene dañada (U+FFFD) en la exportación | 2026-11-11 |
| `respaldo_gestor_20261111\` | Respaldo de la base del Gestor de Tags antes del reinicio de pruebas: p3_* (copia de la mañana del 11-11), p3_SOLAR y p3_cr (antes de borrarlas), y las 119 correcciones de nombre aplicadas ese día | 2026-11-11 |
| `09_live_nombres_repetidos_20261111.csv` | `sql\09_live_nombres_repetidos.sql`: último valor (Live) de los 30 tags que generan 15 nombres propuestos repetidos en el Gestor de Tags (CHAZ S2 y CHOCO3) | 2026-11-11 |
| `10_adquisicion_y_topics_*` | `sql\10_adquisicion_y_topics.sql` (solo configuración: Tag, Topic, IOServer, IODriver). **No ejecutada todavía**: el 2026-11-12 no hubo conexión con HISTORIAN03 (VPN apagada). Conteos de tipo de adquisición y topics se tomaron de la configuración del reporte | pendiente |
