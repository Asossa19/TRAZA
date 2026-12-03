# Gestor CT · Gestor de Calibraciones de Temperatura

Sistema para registrar las pruebas de los sensores de temperatura de las centrales de generación de Coopelesca. Cada prueba queda clasificada por su **tag**, con el **sensor** que tenía instalado ese día.

> **Rama `portal`, desde el 24-11-2026 (TRAZA T6):**
> - El **servidor** se mudó a `..\Traza\Calibraciones\` y es el módulo Calibraciones de TRAZA: página en `/ct/` y API en `/ct/api/…`.
> - La **Estación** sigue aquí, en `Estacion\`. Ahora apunta a TRAZA (`GestorCT:Url` = `…/ct`).
> - `Comun\` (informe y logo) lo usan la Estación y el módulo.
> - La tabla siguiente describe cómo era antes de la unión.

## Piezas

| Pieza | Carpeta | Dónde corre | Puerto | Base de datos |
|---|---|---|---|---|
| **Servidor** | `Servidor\` | Servidor de la empresa (por ahora, la PC de Álvaro) | 5082 | SQL Server, base `GestorCT`, desde el 24-11-2026 (antes `Servidor\datos\gestorct.db`, SQLite; ver `Servidor\LEEME.md`) |
| **Estación** | `Estacion\` | Cada PC que se conecta al pozo Fluke 9143 | 5081 | Ninguna: archivos en `Estacion\datos\pruebas` |
| Gestor de Tags (otra aplicación) | `..\Tags_Historian\gestor\` | El mismo servidor | 5080 | SQL Server, base `GestorTags`: propia y separada |

```
PC del técnico                                  Servidor
┌──────────────────────────┐   envía prueba   ┌───────────────────────────┐  lee tags (API)  ┌──────────────────┐
│ Estación (localhost:5081)│ ───────────────► │ Gestor CT (5082)          │ ───────────────► │ Gestor de Tags   │
│ - habla con el 9143      │ ◄─── acuse ───── │ - base de datos central   │                  │ (5080) · IDs     │
│ - guarda JSON + Excel    │   (SHA-256)      │ - historial, aprobación   │                  │   TG-000123      │
└────────────┬─────────────┘                  │ - tablero, calendario, PDF│                  └──────────────────┘
             │ RS-232 (COM6)                  └───────────────────────────┘
        ┌────┴────┐
        │ Pozo    │
        └─────────┘
```

- **Las bases están separadas pero son compatibles.** El Gestor CT **no abre** la base del Gestor de Tags: lee su API `/api/v1/tags` y guarda una copia de referencia, que se sincroniza cada 60 min o con un botón. La clave común es el **ID estable** del tag (`TG-000123`), que no cambia aunque se renombre el tag.
- Las fechas siguen **ISO 8601**: el servidor las guarda en UTC y la página las muestra en hora local. Las temperaturas van en °C y las resistencias en Ω.

## Flujo de una prueba

1. El técnico abre la **Estación**, elige la **central** y el **tag**.
2. La Estación muestra el **sensor instalado** en ese tag.
   - Si no hay sensor, o le faltan datos (tipo, fabricante, modelo, serie, R0, hilos, clase), **no se puede iniciar**: primero hay que registrarlo con sus datos físicos.
   - **Prueba libre:** es un sensor sin tag, por ejemplo uno nuevo de bodega. Al terminar, la prueba se puede asociar a un tag.
3. Se ejecuta la prueba en el pozo. El tipo se deduce de la configuración:
   - **punto único:** un solo punto;
   - **multipunto:** varios puntos;
   - **histéresis:** ida y vuelta.

   *As-found* o *as-left* se marca en "Momento".
4. Al terminar, la Estación guarda la prueba en `Estacion\datos\pruebas` (JSON y **Excel**) como **"Sin enviar"** y abre el **informe**. El técnico lo revisa, escribe sus **observaciones** (opcional) y decide:
   - **Enviar al servidor:** las observaciones se agregan a la prueba, se envía y se compara el **acuse** (huella SHA-256 de los bytes recibidos y conteos de puntos y muestras). Solo si coinciden muestra **"✔ Enviada con éxito"**. Si no hay conexión, queda **pendiente**: se reintenta sola cada 2 min, y el informe se puede descargar en PDF o Excel.
   - **Descartar:** la prueba **no** se envía. Queda en la PC marcada como "Descartada", por trazabilidad.
   - **Descargar** el informe en PDF o Excel en cualquier momento.
   
   El **informe es el mismo** en la Estación y en el servidor (`Comun\informe.js`), así que se imprime igual desde cualquiera de los dos.
5. El **ingeniero** (owner o admin) revisa la prueba en el servidor y la **aprueba** o la **rechaza**, con observaciones. Una prueba revisada no se modifica.
6. El vencimiento de cada tag se calcula como **última prueba aprobada + 182 días**. Hay aviso desde 30 días antes.

## Roles

| Rol | Puede |
|---|---|
| **Owner** | Todo. Se define en `Servidor\appsettings.json` (`Owners`) y es el único que asigna administradores |
| **Administrador** | Tablero de todas las centrales, aprobar o rechazar, calendario y rondas, usuarios técnicos, informes, marcar tags que “no se calibran” |
| **Técnico** | Registrar sensores e instalaciones, hacer y enviar pruebas, ver el avance de su ronda |
| Sin acceso | Así queda una cuenta nueva hasta que un administrador le asigna un rol |

Todos entran con su **cuenta de Windows** de Coopelesca. No hay contraseñas propias.

## Arranque en esta PC

```powershell
powershell -File GestorCT\Servidor\iniciar.ps1      # servidor: http://localhost:5082
powershell -File GestorCT\Estacion\iniciar.ps1      # estación: http://localhost:5081
```

El Gestor de Tags (5080) debe estar corriendo para sincronizar los tags. Si no responde, el Gestor CT sigue trabajando con la última copia.

## Pasar al servidor de la empresa

- **Servidor:** se publica igual que el Gestor de Tags, en IIS con Autenticación de Windows; ver `Servidor\LEEME.md`. Después hay que ajustar en `appsettings.json`:
  - `GestorTags:Url`, con la dirección del Gestor de Tags en el servidor;
  - `Owners`.
- **Estación:** en cada PC que se conecta al pozo, cambiar `Servidor:Url` en `Estacion\appsettings.json` por la dirección del servidor.
