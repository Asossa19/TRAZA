# Gestor CP · Verificaciones de presión (módulo /cp de TRAZA)

Fase 2 del plan de verificación de presión (2026-12-04). Mismo patrón que Verificaciones (/ct), con base propia.

- **Base:** `GestorCP` (desarrollo: `GestorCP_prueba`) en el SQL Server local. Se crea sola al arrancar; migraciones en `dbo.version_esquema` (`BaseCP.cs`). Sin `GestorCP:ConexionSql`, TRAZA arranca sin el módulo.
- **Tags:** se copian de TRAZA (`/api/v1/tags`) al arrancar y cada 60 min. Nunca se abre la base de TRAZA.
  - `transmisor`: unidad `bar`.
  - `candidato`: sin unidad y con «PRES» en el nombre o la descripción. Un administrador confirma cada uno en «Presostatos».
- **Sensores:** datos de PLACA y hoja técnica. El rango y la tolerancia de la prueba salen de aquí, no del Historian.
  - Transmisor: rango en bar (obligatorio), 4-20 mA, exactitud y tolerancia en % del alcance (tolerancia vacía = exactitud).
  - Presostato: punto de disparo (obligatorio), sube/baja, NC/NA, tolerancia del disparo en bar, banda muerta mínima y máxima.
  - `ajustable` = la prueba es as-found y as-left; si no, solo `verificacion`. HART fuera de la v1.
- **Plantillas de puntos:** fracciones del rango en el orden de la prueba. Por defecto: 0-25-50-75-100-75-50-25-0 %. Se puede asignar otra por tag.
- **Patrones:** calibradores, módulos 750P, bombas y manómetros con su certificado. Una prueba real con un patrón vencido se rechaza.
- **Roles:** los de la lista central de TRAZA, igual que /ct. Técnico: sensores, instalaciones y envío de pruebas. Administrador: mapeo, alcance, plantillas, patrones y revisión.

## API para la Estación (JSON en snake_case)

| Método | Ruta | Uso |
|---|---|---|
| GET | `/cp/api/tags/{tid}/configuracion` | Tipo, sensor instalado, rango de placa, tolerancia, fases, plantilla (`puntos` en fracción) o datos del presostato. `listo` y `faltan` dicen si se puede probar. |
| POST | `/cp/api/pruebas` | Envía la prueba. Responde el acuse `{id, hash, bytes, n_puntos, recibida, estado, resultado, repetido}`. |
| GET | `/cp/api/pruebas/{id}/acuse` | Vuelve a pedir el acuse. |

Acuse igual que en CT: `hash` = SHA-256 de los bytes recibidos. El mismo `id` con el mismo contenido responde `repetido: true`; con otro contenido, 409.

Cuerpo de una prueba:
```json
{
  "id": "GUID", "tipo": "transmisor", "fase": "verificacion", "sensor_id": 1, "tid": "TG-000635", "ronda_id": null,
  "inicio": "2026-12-06T17:49:00-06:00", "fin": "…", "simulada": false, "estacion": "PC-TALLER", "version_estacion": "…",
  "patrones": [1, 2], "equipo": { }, "config": { }, "resultado_754": { },
  "ficha": { "observaciones": "…", "fotos": [{ "n": 1, "mime": "image/jpeg", "sha256": "…", "bytes": 123, "datos": "base64" }] },
  "puntos": [{ "n": 1, "sentido": "sube", "nominal_pct": 0, "presion": 0.0012, "salida": 4.003 }],
  "presostato": { "disparo": 10.2, "reposicion": 9.4 },
  "notas": "…"
}
```
- Transmisor: `presion` en bar (módulo del 754) y `salida` en mA. Si falta `sentido`, se deduce del orden.
- El servidor calcula:
  - salida esperada = 4 + 16·(P − mín)/(máx − mín);
  - error en % del alcance y en bar;
  - cumple o no cumple con la tolerancia del sensor;
  - histéresis = mayor diferencia de error entre subida y bajada en el mismo punto nominal.
- Presostato:
  - error del disparo contra el punto de disparo ± tolerancia;
  - banda muerta = |disparo − reposición| contra el mínimo y el máximo.
- `ronda_id` queda guardado sin validar hasta la fase 1b (calendario central de rondas en TRAZA).

## Pendiente
- Respaldo automático de la base GestorCP (CT usa `Traspaso`; aquí falta).
- Rondas centrales (fase 1b) y regla «fuera de ronda».
- Informe PDF de la prueba.
- Entrada en el menú del portal (`web/app/traza.js`, `marco: "/cp/"`) al publicar.
