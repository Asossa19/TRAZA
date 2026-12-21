// TRAZA · Trazabilidad (21-12-2026): quién hizo qué, cuándo, desde dónde y qué valor había antes. Plan en PLAN_TRAZABILIDAD.md.
// - Un solo punto: el middleware ve TODO pedido que escribe. La regla de cada ruta dice qué fila mirar; se lee antes y después y se anota
//   la diferencia. Una ruta sin regla también se anota (sin valores) y se avisa en el registro al arrancar.
// - trazabilidad.evento es una tabla Ledger de solo agregar (SQL Server 2022): el motor rechaza UPDATE, DELETE y TRUNCATE.
// - Si la base no acepta el registro, el trabajo de la persona sigue: queda en un archivo local, se reintenta y se avisa a los administradores.
// - No se anotan consultas ni vistas previas; tampoco archivos, fotos ni el contenido de los borradores personales.
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;

public sealed class Trazabilidad : BackgroundService
{
    /* Base: GT, CT o CP. Clave: columna de la fila; Param: de dónde sale su valor («ruta:id», «cuerpo:id», «resp:id», «nueva» = la fila
       que se creó con este pedido, «todo» = la tabla completa). Donde: condición especial con @k. Hijas: tabla:columna:clave de cada fila. */
    sealed record Regla(string Accion, string Tipo, string? Base = null, string? Tabla = null, string Clave = "id", string Param = "ruta:id",
        string? Donde = null, bool Cuerpo = false, string[]? Hijas = null);

    static readonly Dictionary<string, Regla> Reglas = Armar();
    static readonly HashSet<string> SinRegistro = new(StringComparer.OrdinalIgnoreCase) { "POST /api/perfiles", "POST /api/etiquetas/vista" };   // leen: no cambian nada
    /* Lecturas que se llevan información: descargas y respaldos. */
    static readonly Dictionary<string, (string Accion, string Tipo)> Descargas = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GET /api/respaldo"] = ("respaldo.descargar", "respaldo"),
        ["GET /ct/api/pruebas/{id}/informe.pdf"] = ("informe.descargar", "prueba_temperatura"), ["GET /cp/api/pruebas/{id}/informe.pdf"] = ("informe.descargar", "prueba_presion"),
        ["GET /ct/api/reportes/archivo"] = ("informe.descargar", "archivo"), ["GET /cp/api/pruebas/{id}/original"] = ("original.descargar", "prueba_presion"),
        ["GET /ct/api/rondas/{id}/informe.pdf"] = ("informe.descargar", "ronda"), ["GET /cp/api/rondas/{id}/informe.pdf"] = ("informe.descargar", "ronda"),
        ["GET /ct/api/rondas/{id}/descargar"] = ("documentos.descargar", "ronda"), ["GET /cp/api/rondas/{id}/descargar"] = ("documentos.descargar", "ronda"),
    };
    /* Sellos que cambian solos: no son un cambio de la persona. */
    static readonly HashSet<string> Ignorar = new(StringComparer.OrdinalIgnoreCase) { "modificado", "modificado_por", "actualizado", "actualizado_por", "ultimo_ingreso", "primer_ingreso", "ultima", "seq", "sincronizado", "at", "by", "agregado", "agregado_por" };
    static readonly string[] Nombres = { "tag_nombre", "nombre", "tag", "serie", "titulo", "correo", "tid", "motivo" };

    static Dictionary<string, Regla> Armar()
    {
        var r = new Dictionary<string, Regla>(StringComparer.OrdinalIgnoreCase);
        // Temperatura y presión: mismas acciones, siempre las dos a la vez.
        foreach (var (p, b, suf) in new[] { ("/ct", "CT", "_temperatura"), ("/cp", "CP", "_presion") })
        {
            string[] hijas = b == "CT" ? ["puntos:prueba_id:n", "fotos_prueba:prueba_id:n"] : ["puntos:prueba_id:n", "presostato_resultados:prueba_id:prueba_id", "fotos_prueba:prueba_id:n"];
            r[$"POST {p}/api/sensores"] = new("sensor.crear", "sensor" + suf, b, "sensores", Param: "nueva");
            r[$"PUT {p}/api/sensores/{{id}}"] = new("sensor.editar", "sensor" + suf, b, "sensores");
            r[$"POST {p}/api/instalaciones"] = new("sensor.instalar", "instalacion" + suf, b, "instalaciones", Param: "nueva");
            r[$"POST {p}/api/instalaciones/{{id}}/retirar"] = new("sensor.retirar", "instalacion" + suf, b, "instalaciones");
            r[$"POST {p}/api/patrones"] = new("patron.crear", "patron" + suf, b, "patrones", Param: "nueva");
            r[$"PUT {p}/api/patrones/{{id}}"] = new("patron.editar", "patron" + suf, b, "patrones");
            r[$"POST {p}/api/plantillas"] = new("plantilla.crear", "plantilla_puntos", b, "plantillas", Param: "nueva");
            r[$"PUT {p}/api/plantillas/{{id}}"] = new("plantilla.editar", "plantilla_puntos", b, "plantillas");
            r[$"POST {p}/api/pruebas"] = new("prueba.recibir", "prueba" + suf, b, "pruebas", Param: "resp:id");
            foreach (var (ruta, met, acc) in new[] { ("revisar", "POST", "revisar"), ("observaciones", "PUT", "observaciones"), ("anular", "POST", "anular"), ("restaurar", "POST", "restaurar"), ("asociar", "POST", "asociar"), ("corregir", "POST", "corregir") })
                r[$"{met} {p}/api/pruebas/{{id}}/{ruta}"] = new("prueba." + acc, "prueba" + suf, b, "pruebas", Hijas: acc == "corregir" ? hijas : null);
            r[$"POST {p}/api/descartes"] = new("prueba.descartar", "descarte" + suf, b, "descartes", "prueba_id", "resp:id");
            foreach (var x in new[] { "alcance", "presostato", "plantilla" }) r[$"PUT {p}/api/tags/{{tid}}/{x}"] = new("tag." + x, "tag" + suf, b, "tags", "tid", "ruta:tid");
            r[$"POST {p}/api/tags/sincronizar"] = new("tags.sincronizar", "tags");
            r[$"POST {p}/api/historian/buscar"] = new("historian.buscar", "tags");
            r[$"PUT {p}/api/usuarios/{{cuenta}}"] = new("permiso.editar", "persona", b, "usuarios", "cuenta", "ruta:cuenta");
            r[$"DELETE {p}/api/usuarios/{{cuenta}}"] = new("permiso.eliminar", "persona", b, "usuarios", "cuenta", "ruta:cuenta");
            r[$"POST {p}/api/reportes/actualizar"] = new("informes.actualizar", "archivo");
            // Rondas: calendario central de TRAZA.
            Ronda(r, p + "/api/rondas");
            r[$"POST {p}/api/rondas/{{id}}/emitir"] = new("ronda.emitir", "ronda", "GT", "gestion.ronda_emision", "ronda_id");
            r[$"POST {p}/api/rondas/{{id}}/emision/registrar"] = new("ronda.emision_registrar", "ronda", "GT", "gestion.ronda_emision", "ronda_id");
            r[$"POST {p}/api/rondas/{{id}}/envio/registrar"] = new("ronda.envio_registrar", "ronda", "GT", "gestion.ronda_envio", "ronda_id");
            r[$"POST {p}/api/rondas/{{id}}/correo"] = new("ronda.correo", "ronda", "GT", "gestion.ronda_envio", "ronda_id");
            r[$"POST {p}/api/rondas/{{id}}/sharepoint"] = new("ronda.sharepoint", "ronda");
        }
        r["POST /ct/api/calibraciones-pozo"] = new("calibracion_pozo.recibir", "calibracion_pozo", "CT", "calibraciones_pozo", Param: "resp:id");
        r["POST /ct/api/calibraciones-pozo/{id}/revisar"] = new("calibracion_pozo.revisar", "calibracion_pozo", "CT", "calibraciones_pozo");
        r["POST /ct/api/correcciones/{grupo}/revisar"] = new("correccion.revisar", "correccion_temperatura", "CT", "correcciones", "grupo", "ruta:grupo");
        Ronda(r, "/api/rondas");
        r["PUT /api/metrologia/destinatarios"] = new("destinatarios.editar", "destinatarios", "GT", "gestion.ronda_destinatario", "correo", "todo");
        r["PUT /api/acceso/{cuenta}"] = new("permiso.editar", "persona", "GT", "acceso.persona", "cuenta", "ruta:cuenta");
        r["POST /api/historian/sincronizar"] = new("historian.sincronizar", "tags");
        // Taller: el documento sale de ?path= y ?id= (ver Clave()).
        r["PUT /api/doc"] = new("taller.guardar", "documento", "GT", "gestion.docs", Param: "doc");
        r["PATCH /api/doc"] = r["PUT /api/doc"]; r["DELETE /api/doc"] = r["PUT /api/doc"] with { Accion = "taller.borrar" };
        // Catálogo y tags
        const string num = "num = (SELECT num FROM catalogo.tag WHERE tid = @k)";
        r["POST /api/catalogo/salud"] = new("salud.revisar", "tags"); r["POST /api/catalogo/revision"] = new("historian.revisar", "tags"); r["POST /api/catalogo/buscar-nuevos"] = new("historian.buscar", "tags");
        r["PUT /api/catalogo/tags/{tid}/excepcion"] = new("tag.excepcion", "tag", "GT", "catalogo.excepcion_salud", "num", "ruta:tid", num);
        r["DELETE /api/catalogo/tags/{tid}/excepcion"] = r["PUT /api/catalogo/tags/{tid}/excepcion"] with { Accion = "tag.excepcion_quitar" };
        r["PUT /api/catalogo/tags/{tid}/clasificacion"] = new("tag.clasificar", "tag", "GT", "catalogo.clasificacion", "num", "ruta:tid", num);
        r["DELETE /api/catalogo/tags/{tid}/clasificacion"] = r["PUT /api/catalogo/tags/{tid}/clasificacion"] with { Accion = "tag.clasificacion_quitar" };
        r["POST /api/catalogo/fusionar"] = new("tag.fusionar", "tag", Cuerpo: true);
        r["POST /api/catalogo/alertas/revisar"] = new("alertas.revisar", "alerta", Cuerpo: true);
        r["POST /api/situacion/evaluar"] = new("situacion.evaluar", "tags");
        // Arquitectura
        r["POST /api/arquitectura/equipos"] = new("equipo.crear", "equipo", "GT", "arquitectura.equipo", Param: "nueva");
        r["PUT /api/arquitectura/equipos/{id}"] = new("equipo.editar", "equipo", "GT", "arquitectura.equipo");
        r["DELETE /api/arquitectura/equipos/{id}"] = new("equipo.eliminar", "equipo", "GT", "arquitectura.equipo", Hijas: ["arquitectura.tag_equipo:equipo:num"]);
        r["PUT /api/arquitectura/equipos/{id}/tags"] = new("equipo.tags", "equipo", "GT", "arquitectura.equipo", Hijas: ["arquitectura.tag_equipo:equipo:num"]);
        r["DELETE /api/arquitectura/tags/{tid}"] = new("equipo.quitar_tag", "tag", "GT", "arquitectura.tag_equipo", "num", "ruta:tid", num);
        // Gráficas y seguimiento
        r["POST /api/graficas/pedido"] = new("grafica.pedir_historia", "grafica", Cuerpo: true);
        r["POST /api/graficas/vistas"] = new("vista.guardar", "vista", "GT", "gestion.vista", Param: "nueva");
        r["DELETE /api/graficas/vistas/{id}"] = new("vista.eliminar", "vista", "GT", "gestion.vista");
        r["PUT /api/seguimiento/{tid}"] = new("seguimiento.agregar", "tag", "GT", "series.seguimiento", "num", "ruta:tid", num);
        r["DELETE /api/seguimiento/{tid}"] = r["PUT /api/seguimiento/{tid}"] with { Accion = "seguimiento.quitar" };
        r["POST /api/seguimiento/copiar"] = new("seguimiento.copiar", "tags");
        r["POST /api/replica/pausar"] = new("replica.pausar", "replica"); r["POST /api/replica/reanudar"] = new("replica.reanudar", "replica");
        r["POST /api/replica/verificar"] = new("replica.verificar", "replica"); r["POST /api/replica/tag/{num}/reintentar"] = new("replica.reintentar", "replica");
        // Etiquetadora
        r["POST /api/etiquetas/plantillas"] = new("plantilla_etiqueta.guardar", "plantilla_etiqueta", "GT", "etiquetas.plantilla", Param: "cuerpo:id");
        r["POST /api/etiquetas/plantillas/{id}/eliminar"] = new("plantilla_etiqueta.eliminar", "plantilla_etiqueta", "GT", "etiquetas.plantilla");
        r["POST /api/etiquetas/plantillas/{id}/oficial"] = new("plantilla_etiqueta.oficial", "plantilla_etiqueta", "GT", "etiquetas.plantilla");
        r["POST /api/etiquetas/historial"] = new("etiqueta.imprimir", "impresion", "GT", "etiquetas.impresion", Param: "nueva");
        return r;
    }
    static void Ronda(Dictionary<string, Regla> r, string ruta)
    {
        string[] h = ["gestion.ronda_tag:ronda_id:tid"];
        r[$"POST {ruta}"] = new("ronda.crear", "ronda", "GT", "gestion.ronda", Param: "nueva", Hijas: h);
        r[$"PUT {ruta}/{{id}}"] = new("ronda.editar", "ronda", "GT", "gestion.ronda", Hijas: h);
        r[$"DELETE {ruta}/{{id}}"] = new("ronda.eliminar", "ronda", "GT", "gestion.ronda", Hijas: h);
        r[$"POST {ruta}/{{id}}/tags"] = new("ronda.tags", "ronda", "GT", "gestion.ronda", Hijas: h);
    }

    /* ===== Estado ===== */
    public const string Tabla = "trazabilidad.evento";
    readonly string cs; readonly Dictionary<string, string?> bases; readonly string archivo, copia, version; readonly ILogger log;
    readonly Func<string, Usuario, string> rutaDoc;
    readonly SemaphoreSlim candado = new(1, 1);                                     // archivo de pendientes
    readonly ConcurrentDictionary<string, DateTime> vistos = new(), negados = new();
    readonly ConcurrentDictionary<string, (string? Nombre, DateTime Hasta)> equipos = new();
    volatile bool lista, hayPendientes; bool avisado; DateTime? fallaDesde;
    static readonly TimeSpan Inactividad = TimeSpan.FromMinutes(30), RepetirNegado = TimeSpan.FromMinutes(10);

    public Trazabilidad(string conexion, string? ct, string? cp, string carpeta, string copia, string version, ILogger<Trazabilidad> log)
    {
        // Espera corta: si la base no responde, la persona no debe quedar esperando por el registro.
        string Corta(string c) => new SqlConnectionStringBuilder(c) { ConnectTimeout = 4 }.ConnectionString;
        cs = Corta(conexion); this.version = version; this.copia = copia; this.log = log; rutaDoc = Paths.Me;
        bases = new() { ["GT"] = cs, ["CT"] = string.IsNullOrWhiteSpace(ct) ? null : Corta(ct), ["CP"] = string.IsNullOrWhiteSpace(cp) ? null : Corta(cp) };
        Directory.CreateDirectory(carpeta); archivo = Path.Combine(carpeta, "trazabilidad_pendiente.jsonl");
        hayPendientes = File.Exists(archivo);
        try { Esquema(cs); lista = true; } catch (Exception e) { log.LogError(e, "Trazabilidad: no se pudo preparar la tabla; los registros quedan en {a} hasta que se pueda.", archivo); }
    }

    /* Tabla Ledger de solo agregar. No se puede quitar ni vaciar: es a propósito. */
    public static void Esquema(string conexion)
    {
        using var c = new SqlConnection(conexion); c.Open();
        c.Execute($@"IF SCHEMA_ID('trazabilidad') IS NULL EXEC('CREATE SCHEMA trazabilidad');
            IF OBJECT_ID('{Tabla}') IS NULL EXEC('CREATE TABLE {Tabla} (
                id bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_evento PRIMARY KEY, uid uniqueidentifier NOT NULL, cuando datetime2(3) NOT NULL,
                cuenta nvarchar(100) NULL, nombre nvarchar(200) NULL, perfil varchar(30) NULL, accion varchar(60) NOT NULL, tipo varchar(40) NULL,
                objeto nvarchar(300) NULL, objeto_nombre nvarchar(300) NULL, resultado varchar(20) NOT NULL, codigo int NULL, mensaje nvarchar(1000) NULL,
                cambios nvarchar(max) NULL, origen varchar(20) NULL, equipo nvarchar(150) NULL, ip varchar(45) NULL, metodo varchar(10) NULL,
                ruta nvarchar(400) NULL, version varchar(20) NULL, registrado datetime2(3) NOT NULL CONSTRAINT DF_evento_registrado DEFAULT SYSUTCDATETIME())
                WITH (LEDGER = ON (APPEND_ONLY = ON))');
            IF INDEXPROPERTY(OBJECT_ID('{Tabla}'), 'UX_evento_uid', 'IndexID') IS NULL CREATE UNIQUE INDEX UX_evento_uid ON {Tabla} (uid);
            IF INDEXPROPERTY(OBJECT_ID('{Tabla}'), 'IX_evento_cuando', 'IndexID') IS NULL CREATE INDEX IX_evento_cuando ON {Tabla} (cuando) INCLUDE (cuenta, accion);
            IF INDEXPROPERTY(OBJECT_ID('{Tabla}'), 'IX_evento_cuenta', 'IndexID') IS NULL CREATE INDEX IX_evento_cuenta ON {Tabla} (cuenta, cuando);
            IF INDEXPROPERTY(OBJECT_ID('{Tabla}'), 'IX_evento_objeto', 'IndexID') IS NULL CREATE INDEX IX_evento_objeto ON {Tabla} (tipo, objeto, cuando);", commandTimeout: 120);
    }

    public sealed record Evento(Guid Uid, DateTime Cuando, string? Cuenta, string? Nombre, string? Perfil, string Accion, string? Tipo, string? Objeto, string? ObjetoNombre,
        string Resultado, int? Codigo, string? Mensaje, string? Cambios, string? Origen, string? Equipo, string? Ip, string? Metodo, string? Ruta, string? Version);

    /* ===== Middleware: va justo después de la identidad ===== */
    public async Task Pedido(HttpContext ctx, RequestDelegate sigue)
    {
        if (ctx.Items["u"] is not Usuario u) { await sigue(ctx); return; }
        var patron = (ctx.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText;
        var clave = patron == null ? null : ctx.Request.Method + " " + Normal(patron);
        await Seguro(() => Ingreso(ctx, u));
        var lee = HttpMethods.IsGet(ctx.Request.Method) || HttpMethods.IsHead(ctx.Request.Method) || HttpMethods.IsOptions(ctx.Request.Method);
        if (lee || clave == null || SinRegistro.Contains(clave))
        {
            await sigue(ctx);
            if (ctx.Response.StatusCode == 403) await Seguro(() => Negado(ctx, u, null));
            else if (clave != null && ctx.Response.StatusCode < 400 && Descargas.TryGetValue(clave, out var d) && Descarga(ctx))
                await Seguro(() => Anotar(Base(ctx, u, d.Accion, d.Tipo) with { Objeto = Valor(ctx, "id") ?? NuloSiVacio(ctx.Request.Query["ruta"]) }));
            return;
        }

        var regla = Reglas.GetValueOrDefault(clave) ?? new Regla(clave.ToLowerInvariant(), "sin_regla");
        JsonObject? cuerpo = null; Foto? antes = null; string? k = null; long tope = 0;
        await Seguro(async () =>
        {
            var corrige = regla.Accion == "prueba.corregir";   // su motivo no queda en la fila de la prueba
            if (regla.Cuerpo || corrige || regla.Param.StartsWith("cuerpo:")) cuerpo = await LeerCuerpo(ctx, corrige ? 40_000_000 : 200_000);
            k = ClaveDe(regla, ctx, u, cuerpo, null);
            if (regla.Tabla == null) return;
            if (Crea(regla, k)) tope = await Maximo(regla); else if (k != null || regla.Param == "todo") antes = await Leer(regla, k);
        });

        // La respuesta se guarda un momento en memoria: de ahí salen el número de lo creado y el mensaje de un rechazo.
        var salida = ctx.Response.Body; using var copia = new MemoryStream(); ctx.Response.Body = copia;
        Exception? falla = null;
        try { await sigue(ctx); } catch (Exception e) { falla = e; } finally { ctx.Response.Body = salida; }
        await Seguro(async () =>
        {
            var codigo = falla != null ? (falla is BadHttpRequestException b ? b.StatusCode : 500) : ctx.Response.StatusCode;
            var resp = Json(copia, ctx.Response.ContentType) as JsonObject;
            var e = Base(ctx, u, regla.Accion, regla.Tipo) with
            {
                Codigo = codigo, Objeto = k,
                Resultado = codigo < 400 ? "correcto" : codigo is 401 or 403 ? "denegado" : codigo < 500 ? "rechazado" : "error",
                Mensaje = Corta(falla?.Message ?? (codigo >= 400 ? Texto(resp?["error"]) ?? Texto(resp?["message"]) : null), 1000),
            };
            if (codigo < 400 && regla.Accion == "prueba.corregir" && NuloSiVacio(Texto(cuerpo?["motivo"])) is { } motivo) e = e with { Mensaje = Corta("Motivo: " + motivo, 1000) };
            if (codigo < 400 && regla.Tabla != null)
            {
                k ??= ClaveDe(regla, ctx, u, cuerpo, resp);
                if (Crea(regla, k)) k = await Nueva(regla, tope, Texto(resp?["id"]));
                var despues = k == null && regla.Param != "todo" ? null : await Leer(regla, k);
                e = e with { Objeto = k, ObjetoNombre = Corta(despues?.Nombre ?? antes?.Nombre, 300), Cambios = Diferencia(antes, despues, Privado(regla, k)) };
                if (regla.Param == "resp:id" && resp?["repetido"] is JsonValue rep && rep.TryGetValue<bool>(out var si) && si) e = e with { Mensaje = "Reenvío: ya estaba recibida.", Cambios = null };
            }
            else if (antes != null) e = e with { ObjetoNombre = Corta(antes.Nombre, 300) };
            if (regla.Cuerpo && cuerpo != null) e = e with { Cambios = new JsonObject { ["pedido"] = JsonNode.Parse(cuerpo.ToJsonString()) }.ToJsonString(Json1) };
            await Anotar(e);
        });
        if (falla != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(falla).Throw();
        copia.Position = 0; if (copia.Length > 0) await copia.CopyToAsync(salida, ctx.RequestAborted);
    }

    /* Una cuenta que ni siquiera pertenece al grupo autorizado: la identidad la rechaza antes de llegar aquí. */
    public Task SinGrupo(HttpContext ctx, Usuario u) => Seguro(() => Negado(ctx, u, "La cuenta no pertenece al grupo autorizado."));

    async Task Seguro(Func<Task> f) { try { await f(); } catch (Exception e) { log.LogWarning("Trazabilidad: {m}", e.Message); } }

    /* Ingreso: primer pedido de la persona después de 30 minutos sin actividad (por equipo). Los programas que leen la API v1 no cuentan. */
    async Task Ingreso(HttpContext ctx, Usuario u)
    {
        if (ctx.Request.Path.StartsWithSegments("/api/v1") || ctx.Request.Path == "/salud") return;
        var ya = DateTime.UtcNow; var c = $"{u.Cuenta}|{Origen(ctx)}|{ctx.Connection.RemoteIpAddress}"; var nuevo = false;
        vistos.AddOrUpdate(c, _ => { nuevo = true; return ya; }, (_, v) => { nuevo = ya - v > Inactividad; return ya; });
        if (nuevo) await Anotar(Base(ctx, u, "ingreso", "sesion"));
    }
    async Task Negado(HttpContext ctx, Usuario u, string? mensaje)
    {
        var ya = DateTime.UtcNow; var c = $"{u.Cuenta}|{ctx.Request.Method}|{ctx.Request.Path}";
        if (negados.TryGetValue(c, out var v) && ya - v < RepetirNegado) return;
        if (negados.Count > 5000) negados.Clear();
        negados[c] = ya;
        await Anotar(Base(ctx, u, "acceso.denegado", "sesion") with { Resultado = "denegado", Codigo = 403, Mensaje = mensaje });
    }

    /* ===== Datos del pedido ===== */
    static string Origen(HttpContext ctx) => ctx.Request.Headers.ContainsKey("X-Traza-Estacion") ? "Estación" : "TRAZA";
    static string? Valor(HttpContext ctx, string n) => ctx.Request.RouteValues.TryGetValue(n, out var v) ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
    static string? NuloSiVacio(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
    static string? Corta(string? s, int n) => s == null || s.Length <= n ? s : s[..(n - 1)] + "…";
    static string? Texto(JsonNode? n) => n is JsonValue v ? v.TryGetValue<string>(out var s) ? s : v.ToJsonString() : null;
    /* «{id:long}» → «{id}»; sin barra final. */
    static string Normal(string p) => "/" + Regex.Replace(p, @"\{(\w+)[^}]*\}", "{$1}").Trim('/');
    /* El informe que se abre en pantalla (?ver=true, o sin ?descargar=true donde existe esa opción) es una consulta. */
    static bool Descarga(HttpContext ctx)
    {
        if (string.Equals(ctx.Request.Query["ver"], "true", StringComparison.OrdinalIgnoreCase)) return false;
        var p = ctx.Request.Path.Value ?? "";
        return !(p.Contains("/api/pruebas/") && p.EndsWith("/informe.pdf") || p.EndsWith("/reportes/archivo")) || string.Equals(ctx.Request.Query["descargar"], "true", StringComparison.OrdinalIgnoreCase);
    }
    Evento Base(HttpContext ctx, Usuario u, string accion, string tipo)
    {
        var ip = ctx.Connection.RemoteIpAddress; if (ip?.IsIPv4MappedToIPv6 == true) ip = ip.MapToIPv4();
        var p = ctx.Items["perfil"] as Perfil;
        var cuenta = u.Cuenta; var i = cuenta.LastIndexOf('\\'); if (i >= 0) cuenta = cuenta[(i + 1)..];
        return new(Guid.NewGuid(), DateTime.UtcNow, Corta(cuenta.ToLowerInvariant(), 100), Corta(u.Nombre, 200), p == null ? null : p.Owner ? "owner" : p.Nivel, Corta(accion, 60)!, tipo, null, null,
            "correcto", ctx.Response.HasStarted ? ctx.Response.StatusCode : null, null, null, Origen(ctx), ip == null || IPAddress.IsLoopback(ip) ? Environment.MachineName : null,
            ip?.ToString(), ctx.Request.Method, Corta(ctx.Request.Path.Value, 400), version);
    }
    static async Task<JsonObject?> LeerCuerpo(HttpContext ctx, long maximo)
    {
        if (ctx.Request.ContentLength is not > 0 || ctx.Request.ContentLength > maximo) return null;
        ctx.Request.EnableBuffering();
        try { return await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject; } catch (JsonException) { return null; } finally { ctx.Request.Body.Position = 0; }
    }
    static JsonNode? Json(MemoryStream m, string? tipo)
    {
        if (m.Length is 0 or > 4_000_000 || tipo?.Contains("json") != true) return null;
        try { return JsonNode.Parse(m.ToArray()); } catch (JsonException) { return null; }
    }

    /* ===== La fila antes y después ===== */
    sealed record Foto(string? Nombre, Dictionary<string, string?> Campos);
    static bool Crea(Regla r, string? k) => r.Param == "nueva" || r.Param == "cuerpo:id" && (k is null or "0");
    static bool Privado(Regla r, string? k) => r.Param == "doc" && k?.StartsWith("data/users/") == true;
    string? ClaveDe(Regla r, HttpContext ctx, Usuario u, JsonObject? cuerpo, JsonObject? resp)
    {
        if (r.Param == "doc") return rutaDoc(ctx.Request.Query["path"].ToString(), u) + "|" + ctx.Request.Query["id"];
        var i = r.Param.IndexOf(':'); if (i < 0) return null;
        var n = r.Param[(i + 1)..];
        return r.Param[..i] switch { "ruta" => Valor(ctx, n) ?? Valor(ctx, "id") ?? Valor(ctx, "tid"), "cuerpo" => Texto(cuerpo?[n]) ?? "0", _ => Texto(resp?[n]) };
    }
    async Task<SqlConnection?> Abrir(string b) { if (bases.GetValueOrDefault(b) is not { } x) return null; var c = new SqlConnection(x); try { await c.OpenAsync(); return c; } catch { c.Dispose(); throw; } }
    async Task<long> Maximo(Regla r) { await using var c = await Abrir(r.Base!); return c == null ? 0 : await c.ExecuteScalarAsync<long>($"SELECT ISNULL(MAX(CAST(id AS bigint)), 0) FROM {r.Tabla}", commandTimeout: 5); }
    async Task<string?> Nueva(Regla r, long tope, string? dado)
    {
        if (long.TryParse(dado, out var n) && n > tope) return dado;
        await using var c = await Abrir(r.Base!);
        return c == null ? null : (await c.ExecuteScalarAsync<long?>($"SELECT MIN(CAST(id AS bigint)) FROM {r.Tabla} WHERE id > @tope", new { tope }, commandTimeout: 5))?.ToString(CultureInfo.InvariantCulture);
    }
    async Task<Foto?> Leer(Regla r, string? k)
    {
        await using var c = await Abrir(r.Base!); if (c == null) return null;
        var campos = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase); string? nombre = null;
        if (r.Param == "doc")
        {
            var i = k!.LastIndexOf('|');
            var data = await c.ExecuteScalarAsync<string?>("SELECT data FROM gestion.docs WHERE col = @c AND id = @i", new { c = new DbString { Value = k[..i], IsAnsi = true, Length = 1000 }, i = new DbString { Value = k[(i + 1)..], IsAnsi = true, Length = 200 } }, commandTimeout: 5);
            if (data == null) return null;
            Aplanar(campos, "", data);
            return new(Nombres.Select(n => campos.GetValueOrDefault(n)).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)), campos);
        }
        var donde = r.Donde ?? (r.Param == "todo" ? "1 = 1" : $"{r.Clave} = @k");
        var filas = (await c.QueryAsync($"SELECT * FROM {r.Tabla} WHERE {donde}", new { k }, commandTimeout: 5)).Select(x => (IDictionary<string, object?>)x).ToList();
        if (filas.Count == 0) return null;
        // Varias filas (destinatarios, emisiones, correcciones): cada una se distingue por su número o su clave.
        var varias = r.Param == "todo" || r.Clave is "ronda_id" or "grupo";
        foreach (var f in filas)
        {
            var pre = varias ? $"[{Celda(f.TryGetValue(r.Param == "todo" ? r.Clave : "id", out var x) ? x : null)}]." : "";
            Fila(campos, pre, f, null);
        }
        if (!varias) nombre = Nombres.Select(n => filas[0].TryGetValue(n, out var v) ? Celda(v) : null).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        foreach (var h in r.Hijas ?? [])
        {
            var p = h.Split(':');
            var cols = p[0] == "fotos_prueba" ? "n, mime, sha256, bytes" : "*";   // las fotos se identifican por su huella, no se copian
            foreach (var f in (await c.QueryAsync($"SELECT {cols} FROM {p[0]} WHERE {p[1]} = @k", new { k }, commandTimeout: 5)).Select(x => (IDictionary<string, object?>)x))
                Fila(campos, $"{p[0].Split('.')[^1]}[{Celda(f[p[2]])}].", f, p[1]);
        }
        return new(nombre, campos);
    }
    static void Fila(Dictionary<string, string?> d, string pre, IDictionary<string, object?> f, string? omitir)
    {
        foreach (var (n, v) in f)
        {
            if (v is byte[] || n == omitir || Ignorar.Contains(n)) continue;
            var t = Celda(v);
            if (t is { Length: > 1 } && (t[0] is '{' or '[') && (n.EndsWith("_json") || n is "elementos" or "plantilla_def" or "datos" or "atributos")) Aplanar(d, pre + n, t); else d[pre + n] = t;
        }
    }
    static string? Celda(object? v) => v switch
    {
        null or DBNull => null, string s => s, bool b => b ? "sí" : "no", DateTime f => f.ToString(f.TimeOfDay == TimeSpan.Zero ? "yyyy-MM-dd" : "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
        IFormattable n => n.ToString(null, CultureInfo.InvariantCulture), _ => v.ToString()
    };
    static void Aplanar(Dictionary<string, string?> d, string pre, string json)
    {
        JsonNode? n; try { n = JsonNode.Parse(json); } catch (JsonException) { d[pre] = json; return; }
        void Ir(string p, JsonNode? x)
        {
            if (x is JsonObject o) foreach (var (c, v) in o) Ir(p.Length == 0 ? c : p + "." + c, v);
            else if (x is JsonArray a) for (var i = 0; i < a.Count; i++) Ir($"{p}[{i}]", a[i]);
            else d[p] = x == null ? null : Texto(x);
        }
        Ir(pre, n);
    }
    const int MaxCambios = 200;
    static readonly JsonSerializerOptions Json1 = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    static string? Diferencia(Foto? a, Foto? b, bool privado)
    {
        if (a == null && b == null) return null;
        var l = new JsonArray(); var otros = 0;
        foreach (var n in (a?.Campos.Keys ?? Enumerable.Empty<string>()).Union(b?.Campos.Keys ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase))
        {
            var x = a?.Campos.GetValueOrDefault(n); var y = b?.Campos.GetValueOrDefault(n);
            if (string.Equals(x ?? "", y ?? "", StringComparison.Ordinal)) continue;
            if (l.Count >= MaxCambios) { otros++; continue; }
            l.Add(privado ? new JsonObject { ["campo"] = n } : new JsonObject { ["campo"] = n, ["antes"] = Corta(x, 1000), ["despues"] = Corta(y, 1000) });
        }
        if (l.Count == 0) return null;
        if (otros > 0) l.Add(new JsonObject { ["campo"] = $"(y {otros} campos más)" });
        return l.ToJsonString(Json1);
    }

    /* ===== Escritura ===== */
    async Task Anotar(Evento e)
    {
        if (e.Equipo == null && e.Ip != null) e = e with { Equipo = Corta(await NombreEquipo(e.Ip), 150) };
        // Con registros pendientes se escribe directo al archivo: así no espera a una base caída y se conserva el orden.
        if (lista && !hayPendientes)
        {
            try { await using var c = new SqlConnection(cs); await c.OpenAsync(); await Insertar(c, e); return; }
            catch (Exception x) { await Falla(x); }
        }
        await candado.WaitAsync();
        try { await File.AppendAllTextAsync(archivo, JsonSerializer.Serialize(e, Json1) + "\n"); hayPendientes = true; }
        catch (Exception x) { log.LogCritical(x, "Trazabilidad: se perdió un registro, ni la base ni el archivo lo aceptaron: {e}", JsonSerializer.Serialize(e, Json1)); }
        finally { candado.Release(); }
    }
    static async Task Insertar(SqlConnection c, Evento e)
    {
        try
        {
            await c.ExecuteAsync($@"INSERT INTO {Tabla} (uid, cuando, cuenta, nombre, perfil, accion, tipo, objeto, objeto_nombre, resultado, codigo, mensaje, cambios, origen, equipo, ip, metodo, ruta, version)
                VALUES (@Uid, @Cuando, @Cuenta, @Nombre, @Perfil, @Accion, @Tipo, @Objeto, @ObjetoNombre, @Resultado, @Codigo, @Mensaje, @Cambios, @Origen, @Equipo, @Ip, @Metodo, @Ruta, @Version)",
                e with { Objeto = Corta(e.Objeto, 300) }, commandTimeout: 5);
        }
        catch (SqlException x) when (x.Number is 2601 or 2627) { }   // ya estaba: un reintento
    }
    async Task<string?> NombreEquipo(string ip)
    {
        if (equipos.TryGetValue(ip, out var y) && y.Hasta > DateTime.UtcNow) return y.Nombre;
        string? n = null;
        try { n = (await Dns.GetHostEntryAsync(ip).WaitAsync(TimeSpan.FromMilliseconds(700))).HostName; } catch { }
        if (equipos.Count > 2000) equipos.Clear();
        equipos[ip] = (n, DateTime.UtcNow.AddMinutes(n == null ? 10 : 60)); return n;
    }

    /* ===== Pendientes y aviso a los administradores ===== */
    async Task Falla(Exception x)
    {
        fallaDesde ??= DateTime.UtcNow;
        log.LogError("Trazabilidad: la base no aceptó un registro ({m}); queda en {a}.", x.Message, archivo);
        if (!avisado) avisado = await Aviso("El registro de actividad de TRAZA está fallando", $"Desde {fallaDesde.Value.ToLocalTime():dd/MM/yyyy HH:mm}. No se pierde nada: queda en un archivo y se reintenta solo.");
    }
    async Task<bool> Aviso(string titulo, string texto)
    {
        try
        {
            await using var c = new SqlConnection(cs); await c.OpenAsync();
            await c.ExecuteAsync("INSERT INTO gestion.alerta (creada, tipo, grupo, titulo, cantidad, detalle, estado) VALUES (SYSUTCDATETIME(), 'trazabilidad', N'Registro de actividad', @titulo, 1, @d, 'pendiente')",
                new { titulo, d = new JsonObject { ["items"] = new JsonArray(new JsonObject { ["nombre"] = texto }) }.ToJsonString(Json1) }, commandTimeout: 5);
            return true;
        }
        catch { return false; }
    }
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try { await Pendientes(); } catch (Exception e) { log.LogWarning("Trazabilidad: siguen registros pendientes ({m}).", e.Message); }
            if (lista && DateTime.UtcNow >= proximaCopia)
            {
                try { await CopiaDiaria(); proximaCopia = DateTime.UtcNow.AddMinutes(30); }
                catch (Exception e) { proximaCopia = DateTime.UtcNow.AddHours(1); log.LogWarning("Trazabilidad: no se pudo hacer la copia y revisión diaria ({m}); se reintenta en 1 h.", e.Message); }
            }
            foreach (var (k, v) in vistos) if (DateTime.UtcNow - v > TimeSpan.FromDays(1)) vistos.TryRemove(k, out _);
            try { await Task.Delay(TimeSpan.FromSeconds(30), ct); } catch (OperationCanceledException) { }
        }
    }
    async Task Pendientes()
    {
        if (!lista) { Esquema(cs); lista = true; }
        if (!hayPendientes) return;
        await candado.WaitAsync();
        try
        {
            var lineas = File.Exists(archivo) ? (await File.ReadAllLinesAsync(archivo)).Where(x => x.Trim().Length > 0).ToList() : [];
            var malas = 0;
            await using var c = new SqlConnection(cs); await c.OpenAsync();
            foreach (var l in lineas)
            {
                Evento? e = null; try { e = JsonSerializer.Deserialize<Evento>(l); } catch (JsonException) { }
                if (e == null) { malas++; await File.AppendAllTextAsync(archivo + ".ilegible", l + "\n"); continue; }   // línea cortada: se conserva aparte
                await Insertar(c, e);
            }
            File.Delete(archivo); hayPendientes = false;
            if (lineas.Count > 0) log.LogInformation("Trazabilidad: {n} registros pendientes pasaron a la base{m}.", lineas.Count - malas, malas > 0 ? $"; {malas} ilegibles" : "");
            if (!avisado && lineas.Count > 0) await Aviso("El registro de actividad de TRAZA estuvo sin conexión", $"Ya se recuperó: {lineas.Count - malas} registros pasaron a la base{(malas > 0 ? $" y {malas} quedaron ilegibles" : "")}.");
            fallaDesde = null; avisado = false;
        }
        finally { candado.Release(); }
    }

    /* ===== Copia fuera de la base y revisión de integridad (fase 3, 21-12-2026) =====
       Una vez al día: 1) SQL Server recalcula el registro completo y lo compara con las huellas de los días anteriores, guardadas FUERA de la
       base; 2) se copian a un archivo los registros nuevos; 3) se guarda la huella de hoy. La carpeta se elige con Trazabilidad:Copia.
       Cada base tiene su subcarpeta (por la huella de su primer bloque): una base cargada de cero empieza otra cadena y se avisa. */
    DateTime proximaCopia = DateTime.UtcNow.AddMinutes(1);
    sealed record Huella(string Fecha, string Resultado, JsonNode? Digest, string? Archivo, int Filas, string? Sha256);
    async Task CopiaDiaria()
    {
        var hoy = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        await using var c = new SqlConnection(cs); await c.OpenAsync();
        var raiz = await c.ExecuteScalarAsync<byte[]?>("SELECT transactions_root_hash FROM sys.database_ledger_blocks WHERE block_id = 0");
        if (raiz == null)   // primera vez: pedir la huella cierra el primer bloque
        {
            if (await c.ExecuteScalarAsync<string?>("EXEC sys.sp_generate_database_ledger_digest", commandTimeout: 120) == null) return;
            raiz = await c.ExecuteScalarAsync<byte[]?>("SELECT transactions_root_hash FROM sys.database_ledger_blocks WHERE block_id = 0");
            if (raiz == null) return;
        }
        var clave = Convert.ToHexStringLower(raiz)[..12]; var dir = Path.Combine(copia, clave); var otras = Directory.Exists(copia) && Directory.EnumerateDirectories(copia).Any(d => Path.GetFileName(d) != clave);
        var nueva = !Directory.Exists(dir); Directory.CreateDirectory(dir);
        var libro = Path.Combine(dir, "huellas.jsonl");
        var previas = File.Exists(libro) ? (await File.ReadAllLinesAsync(libro)).Where(l => l.Trim().Length > 0).Select(l => JsonSerializer.Deserialize<Huella>(l)!).ToList() : [];
        if (previas.Any(h => h.Fecha.StartsWith(hoy))) return;

        var resultado = "correcto";
        try
        {
            var digests = new JsonArray(previas.Where(h => h.Resultado == "correcto" && h.Digest != null).Select(h => h.Digest!.DeepClone()).ToArray());
            if (digests.Count > 0) await c.ExecuteAsync("EXEC sys.sp_verify_database_ledger @d", new { d = digests.ToJsonString(Json1) }, commandTimeout: 900);
        }
        catch (SqlException x) when (x.Number != -2 && x.Class < 20 && x.Number is not (229 or 297 or 300))   // tiempo agotado, conexión o permisos: no es una alteración
        {
            resultado = "ALTERADO: " + x.Message;
            log.LogCritical("Trazabilidad: el registro de actividad NO coincide con las huellas guardadas: {m}", x.Message);
            await Aviso("El registro de actividad de TRAZA fue alterado", "La revisión diaria no coincide con las huellas guardadas fuera de la base. No use --reemplazar ni borre nada: avise al responsable. " + Corta(x.Message, 500));
            if (c.State != System.Data.ConnectionState.Open) await c.OpenAsync();
        }
        if (nueva && otras) await Aviso("El registro de actividad de TRAZA empezó de nuevo", "La base es otra o se volvió a crear. Es normal después de una mudanza; si no hubo una, avise al responsable.");

        // Registros nuevos desde la última copia, en orden. Lo recién escrito (menos de 1 minuto) espera a mañana.
        long desde = previas.Select(h => h.Archivo).Where(a => a != null).Select(a => long.Parse(Regex.Match(a!, @"-(\d+)\.jsonl").Groups[1].Value, CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        string? nombre = null, sha = null; var filas = 0; var hasta = desde;
        var tmp = Path.Combine(dir, "copia.tmp");
        await using (var fs = File.Create(tmp)) await using (var gz = new System.IO.Compression.GZipStream(fs, System.IO.Compression.CompressionLevel.Optimal)) await using (var w = new StreamWriter(gz))
            await foreach (var f in c.QueryUnbufferedAsync($"SELECT * FROM {Tabla} WHERE id > @desde AND registrado < DATEADD(minute, -1, SYSUTCDATETIME()) ORDER BY id", new { desde }, commandTimeout: 300))
            {
                var o = new JsonObject(); foreach (var (n, v) in (IDictionary<string, object?>)f) o[n] = v is DateTime d ? d.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) : Celda(v);
                await w.WriteLineAsync(o.ToJsonString(Json1)); hasta = (long)((IDictionary<string, object?>)f)["id"]!; filas++;
            }
        if (filas > 0)
        {
            nombre = $"registro_{hoy}_{desde + 1}-{hasta}.jsonl.gz"; File.Move(tmp, Path.Combine(dir, nombre), true);
            await using var fs = File.OpenRead(Path.Combine(dir, nombre)); sha = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(fs));
        }
        else File.Delete(tmp);
        var digest = await c.ExecuteScalarAsync<string?>("EXEC sys.sp_generate_database_ledger_digest", commandTimeout: 120);
        var linea = new Huella(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), resultado, digest == null ? null : JsonNode.Parse(digest), nombre, filas, sha);
        await File.AppendAllTextAsync(libro, JsonSerializer.Serialize(linea, Json1) + "\n");
        log.LogInformation("Trazabilidad: revisión diaria {r}; {n} registros copiados a {d}.", resultado == "correcto" ? "correcta" : "CON ALTERACIONES", filas, dir);
    }

    /* Al arrancar: rutas que escriben y todavía no tienen regla (se anotan igual, pero sin el valor anterior). */
    public void RevisarRutas(IEnumerable<Endpoint> puntos)
    {
        var faltan = puntos.OfType<RouteEndpoint>().SelectMany(p => (p.Metadata.GetMetadata<Microsoft.AspNetCore.Routing.HttpMethodMetadata>()?.HttpMethods ?? []).Where(m => m is not ("GET" or "HEAD" or "OPTIONS")).Select(m => m + " " + Normal(p.RoutePattern.RawText ?? "")))
            .Where(k => !Reglas.ContainsKey(k) && !SinRegistro.Contains(k)).Distinct().ToList();
        if (faltan.Count > 0) log.LogWarning("Trazabilidad: {n} rutas sin regla: {r}", faltan.Count, string.Join(" · ", faltan));
    }
}
