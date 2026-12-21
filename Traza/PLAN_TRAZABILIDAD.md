# Trazabilidad de TRAZA

Pedida por TI. Aprobada el 21-12-2026. Solo TRAZA (la Estación queda registrada cuando le envía algo). Sin pantalla y sin preguntas al usuario.

## Dónde queda
- **Oficial:** tabla `trazabilidad.evento` de `GestorTags`. Es una tabla *Ledger* de solo agregar (requiere **SQL Server 2022**): el motor rechaza editar, borrar o vaciar. No se puede eliminar del todo de la base; es a propósito.
- **Si la base falla:** `datos/trazabilidad/trazabilidad_pendiente.jsonl` (`Trazabilidad:Carpeta` lo cambia). Se reintenta cada 30 s y sale una alerta para los administradores.
- Entra en el respaldo diario portátil, igual que las plantillas y el historial de etiquetas. Al restaurar se agregan los registros que falten.

## Qué guarda
Fecha (UTC), cuenta, nombre, perfil, acción, objeto, resultado (correcto, rechazado, denegado, error), mensaje, cambios (campo, antes, después), origen (TRAZA o Estación), equipo, IP, ruta y versión.
- **Sí:** todo lo que crea, cambia, borra, revisa, anula, emite, envía o imprime; descargas de informes y respaldos; ingresos (tras 30 min sin actividad); accesos denegados.
- **No:** consultas, vistas previas, contraseñas, fotos (solo su huella), archivos, ni el texto de los borradores personales.
- **No alcanza a ver:** lo que se haga directo en SQL Server, los comandos `Traza.exe …`, ni los archivos que el navegador arma por su cuenta.

## Código
`Nucleo/Trazabilidad.cs`: un solo punto (middleware) y una tabla de reglas por ruta. **Al agregar una ruta que escribe, agregar su regla**; sin regla se anota igual, pero sin el valor anterior, y se avisa en el registro al arrancar.

## Fases
1. Registro de acciones: hecha. 2. Valores antes y después: hecha.
3. En el servidor de TI: cuenta de servicio con permisos mínimos, copia fuera del servidor, verificación automática de integridad y consulta preparada para auditoría.
