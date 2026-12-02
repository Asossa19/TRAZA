# Consultas para TI · TRAZA

Preparadas el 02-12-2026 para la reunión con TI del 03-12-2026.

## 1. Envío de correos (informe general de ronda)

**Hoy:** TRAZA envía con el Outlook de escritorio de la PC donde corre (COM), desde la cuenta del usuario. Funciona solo en esa PC, con la sesión de Windows abierta. **No sirve cuando TRAZA pase a un servidor.**

**Qué necesitamos:** que TRAZA envíe correos con adjuntos o enlaces desde un servidor, sin Outlook.

**Preguntas:**
1. ¿Pueden registrar TRAZA como aplicación en Entra ID con el permiso **delegado `Mail.Send`** (Microsoft Graph)? Así cada ingeniero inicia sesión una vez con su cuenta y MFA, y el correo sale de su propio buzón, sin guardar contraseñas. **Es la opción preferida.**
2. Si no: ¿tenemos un **relay SMTP interno** que acepte correos desde la IP del servidor de TRAZA?
3. Si no: ¿pueden crear un **buzón de servicio** (por ejemplo, `traza@coopelesca.co.cr`) con SMTP AUTH o con `Mail.Send` de aplicación, limitado a ese buzón? De ser así, ¿se le puede dar permiso *Enviar en nombre de* sobre los buzones de los ingenieros?
4. ¿Qué tamaño máximo de adjunto acepta el correo? Hoy el .zip de una ronda puede pasar de 10 MB.

## 2. Informes en SharePoint/OneDrive (en lugar de adjuntos)

**Idea:** TRAZA sube los informes (PDF del informe general, PDF y Excel de cada prueba) a una biblioteca de documentos central, y el correo lleva **enlaces** en vez de adjuntos. Así no se multiplican copias y todo queda en un solo lugar, con permisos y versiones de Microsoft 365.

**Destino elegido (02-12-2026):** el SharePoint compartido de la unidad, sitio **DIPE**, biblioteca «Documentos compartidos», en una carpeta **`/TRAZA`**: <https://coopelescaea.sharepoint.com/sites/DIPE/Shared%20Documents/Forms/AllItems.aspx>

Estructura propuesta:

```
Documentos compartidos/TRAZA/
  Calibraciones/
    CHOCO2/
      CHOCO2 2026-S2/
        Informe general de ronda CHOCO2 2026-S2.pdf
        Pruebas/
          CHOCO2_U1_CEG_TEMP_ACEITE · 2026-11-28 · prueba 12.pdf
          CHOCO2_U1_CEG_TEMP_ACEITE · 2026-11-28 · prueba 12.xlsx
          …
```

En el futuro, `TRAZA/` puede tener otras carpetas para otros módulos, por ejemplo Situación de tags o Arquitectura.

**Preguntas:**
1. ¿Está bien usar el sitio **DIPE** y la carpeta `/TRAZA`? ¿Quién la crea: TI o la unidad?
2. ¿Pueden darle a la aplicación TRAZA (la misma del punto 1) el permiso **`Sites.Selected`** (Microsoft Graph) y concederle escritura **solo en el sitio DIPE**? Si es posible, mejor limitarla a la biblioteca o a la carpeta `/TRAZA`.
3. ¿Quién debe poder leer los informes? Por ejemplo: Generación, jefaturas, auditoría. ¿Los enlaces deben ser solo para personas de Coopelesca?
4. ¿Hay política de retención o etiquetas de confidencialidad para documentos técnicos o de calidad?

## Resumen para TI

Una sola aplicación registrada en Entra ID, «TRAZA», con:
- `Mail.Send` **delegado**, para enviar correos desde la cuenta de quien los envía;
- `Sites.Selected` **de aplicación**, para escribir solo en el sitio DIPE (carpeta `/TRAZA`).

No se guardan contraseñas de usuarios. Funciona igual en la PC actual y en el servidor futuro.
