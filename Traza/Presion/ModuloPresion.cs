// Gestor CP · Gestor de Verificaciones de Presión · módulo de TRAZA bajo /cp (plan del 2026-12-04, fase 2).
// - Base propia "GestorCP" en SQL Server (BaseCP.cs). Nunca abre la base de TRAZA ni la del Gestor CT: los tags llegan por /api/v1/tags.
// - Tags: los de unidad «bar» (transmisores 4–20 mA) y los candidatos a presostato (sin unidad y con «PRES» en el nombre o la
//   descripción), que un administrador confirma uno por uno.
// - Sensores con los datos de PLACA y hoja técnica: el rango y la tolerancia de la prueba salen de aquí, no del Historian.
// - La Estación (banco de presión con el agente del Fluke 754) pide la configuración de cada tag y envía cada prueba completa; el
//   servidor responde un acuse con la huella SHA-256 de los bytes recibidos (mismo contrato que el Gestor CT).
// - Roles: los de la lista central de TRAZA (owner, admin, tecnico, sin_acceso), igual que Verificaciones (/ct).
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.FileProviders;

namespace GestorCP;

public static class ModuloPresion
{
    public const string Prefijo = "/cp";
    public const string Version = "0.1.0";
    static string Wwwroot => Path.Combine(AppContext.BaseDirectory, "cp", "wwwroot");
    static Config LeerConfig(IConfiguration c) => c.GetSection("GestorCP").Get<Config>() ?? new Config();

    /* Rol de quien hace el pedido según la lista central de TRAZA (owner, admin, tecnico o sin_acceso). null = solo owners. */
    public static Func<HttpContext, string?>? RolCentral { get; set; }
    /* «Buscar tags nuevos en el Historian» (11-12-2026): lo pone TRAZA (ActualizacionTags). Pedir devuelve null si arrancó, o el motivo. */
    public static Func<string, CancellationToken, Task<string?>>? BuscarNuevos { get; set; }
    public static Func<object>? EstadoBuscarNuevos { get; set; }
    public static Func<object>? EstadoHistorian { get; set; }   // 16-12-2026: el indicador de la Estación (conexión, última lectura, tags nuevos)
    public static Func<int, int?, object>? NovedadesHistorian { get; set; }   // 30-12-2026: lo que cambió en las lecturas (modal de novedades de la Estación)
    /* false si falta GestorCP:ConexionSql: TRAZA arranca igual, sin el módulo. */
    public static bool Activo { get; private set; }

    /* ---- Rondas compartidas (fase 1b): el calendario vive en TRAZA; aquí hay una copia con los mismos ids ---- */
    public static RondasCentrales? Centrales { get; private set; }
    static Db? dbCP; static Config? cfgCP; static ILogger? logCP;
    public const string NombreEnCalendario = "Gestor CP (presión)";
    public static void ConectarRondas(RondasCentrales r)
    {
        if (!Activo || dbCP == null) return;
        Centrales = r;
        r.PruebasDe[NombreEnCalendario] = id => dbCP.Q1<long>("SELECT COUNT(*) FROM pruebas WHERE ronda_id=@id", new { id });
        r.AvanceDe["cp"] = id => dbCP.Rondas(cfgCP!, null, id).Select(x => new { tags = x["tags_total"], probados = x["tags_probados"], aprobados = x["tags_aprobados"], por_aprobar = x["n_por_aprobar"] }).FirstOrDefault();
        r.AlCambiar += RefrescarRondas;
        RefrescarRondas();
    }
    static readonly object refrescando = new();
    static void RefrescarRondas()
    {
        if (Centrales == null || dbCP == null) return;
        lock (refrescando)
            if (dbCP.EspejoRondas(Centrales.Lista()) is int n and > 0) { dbCP.ReasignarRondas(); logCP?.LogInformation("Gestor CP: copia de rondas actualizada ({n} cambios).", n); }
    }

    public static void Registrar(WebApplicationBuilder builder, bool desarrollo)
    {
        var cfg = LeerConfig(builder.Configuration);
        if (string.IsNullOrWhiteSpace(cfg.ConexionSql)) { Activo = false; return; }
        cfg.Autenticacion = desarrollo ? "Desarrollo" : "Windows";
        DefaultTypeMap.MatchNamesWithUnderscores = true;
        var db = new Db(BaseCP.Preparar(cfg.ConexionSql));
        builder.Services.AddSingleton(db);
        builder.Services.AddSingleton(cfg);
        builder.Services.AddHttpClient("gestor_cp", c => c.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseDefaultCredentials = true });
        builder.Services.AddSingleton<SincroTags>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SincroTags>());
        var dirRespaldos = Path.GetFullPath(Path.IsPathRooted(cfg.Respaldos) ? cfg.Respaldos : Path.Combine(builder.Environment.ContentRootPath, cfg.Respaldos));
        builder.Services.AddHostedService(sp => new Respaldos(db, dirRespaldos, cfg.RespaldosConservar, sp.GetRequiredService<ILogger<Respaldos>>()));
        Activo = true;
    }

    public static void Mapear(WebApplication app)
    {
        if (!Activo) { app.Logger.LogWarning("Gestor CP desactivado: falta GestorCP:ConexionSql."); return; }
        var cfg = app.Services.GetRequiredService<Config>();
        var db = app.Services.GetRequiredService<Db>();
        Db.VenceMeses = cfg.IntervaloMeses; Db.AvisoVence = cfg.AvisoDias;
        var sincro = app.Services.GetRequiredService<SincroTags>();
        var dev = cfg.Autenticacion == "Desarrollo";
        var JS = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };
        app.Logger.LogInformation("Gestor CP: {d}", BaseCP.Describir(db.Conexion));
        dbCP = db; cfgCP = cfg; logCP = app.Logger;

        /* ---- Identidad de cada pedido (solo en /cp) ---- */
        app.UseWhen(c => c.Request.Path.StartsWithSegments(Prefijo), rama => rama.Use(async (ctx, next) =>
        {
            string? cuenta;
            if (dev)
            {
                var ip = ctx.Connection.RemoteIpAddress;
                if (ip == null || !IPAddress.IsLoopback(ip)) { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsync("Modo desarrollo: solo desde esta PC."); return; }
                var h = ctx.Request.Headers["X-Usuario-Dev"].ToString();
                cuenta = !string.IsNullOrWhiteSpace(h) ? h : ctx.Request.Cookies["gestor_dev_user"] ?? cfg.UsuarioDesarrollo;
            }
            else
            {
                if (ctx.User.Identity?.IsAuthenticated != true) { await next(); return; }
                if (!string.IsNullOrWhiteSpace(cfg.GrupoPermitido) && !ctx.User.IsInRole(cfg.GrupoPermitido))
                { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsync("Su cuenta no pertenece al grupo autorizado para el Gestor CP."); return; }
                cuenta = ctx.User.Identity!.Name;
            }
            var u = db.Usuario(cuenta ?? "", cfg, RolCentral?.Invoke(ctx));
            ctx.Items["ucp"] = u;
            var p = (ctx.Request.Path.Value ?? "")[Prefijo.Length..];
            if (p.StartsWith("/api/") && p != "/api/yo" && u.Rol == "sin_acceso")
            { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsJsonAsync(new { error = "Su cuenta todavía no tiene acceso al Gestor CP. Pídale a un administrador que lo habilite." }); return; }
            await next();
        }));

        Usuario U(HttpContext c) => (Usuario)c.Items["ucp"]!;
        IResult Err(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);
        IResult SoloAdmin() => Err("Solo los administradores pueden hacer esto.", 403);
        IResult SoloTec() => Err("Su rol no permite hacer esto.", 403);

        app.UseStaticFiles(new StaticFileOptions { RequestPath = Prefijo, FileProvider = new PhysicalFileProvider(Wwwroot), OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });
        var g = app.MapGroup(Prefijo);
        g.MapGet("/", (HttpContext ctx) =>
        {
            if (!(ctx.Request.Path.Value ?? "").EndsWith('/')) return Results.Redirect(Prefijo + "/" + ctx.Request.QueryString);
            ctx.Response.Headers.CacheControl = "no-cache";
            return Results.File(Path.Combine(Wwwroot, "index.html"), "text/html; charset=utf-8");
        });

        /* ================= Usuario y tablero ================= */
        g.MapGet("/api/yo", (HttpContext ctx) =>
        {
            var u = U(ctx);
            return Results.Json(new { cuenta = u.Cuenta, nombre = u.Nombre, rol = u.Rol, admin = u.Admin, tecnico = u.Tecnico, owner = u.Rol == "owner",
                desarrollo = dev, version = Version, aprobar_simuladas = cfg.PermitirAprobarSimuladas, aviso_dias = cfg.AvisoDias });
        });
        g.MapGet("/api/tablero", () =>
        {
            var tags = db.TagsEstado(null, null).Where(t => (long)t["baja"]! == 0 && (long)t["en_fuente"]! == 1).ToList();
            var porEstado = tags.GroupBy(t => (string)t["estado_cp"]!).ToDictionary(x => x.Key, x => x.Count());
            var porCentral = tags.Where(t => t["central"] != null).GroupBy(t => (string)t["central"]!).OrderBy(x => x.Key)
                .Select(x => new { central = x.Key, transmisores = x.Count(t => (string?)t["clase"] == "transmisor"), presostatos = x.Count(t => t["es_presostato"] is long v && v == 1),
                    por_mapear = x.Count(t => (string?)t["estado_cp"] == "por_mapear"), con_sensor = x.Count(t => Convert.ToInt64(t["con_sensor"] ?? 0) == 1) }).ToList();
            var hoy = DateTime.Today.ToString("yyyy-MM-dd"); var aviso = DateTime.Today.AddDays(cfg.AvisoDias).ToString("yyyy-MM-dd");
            return Results.Json(new
            {
                tags = tags.Count, transmisores = tags.Count(t => (string?)t["clase"] == "transmisor"), candidatos = tags.Count(t => (string?)t["clase"] == "candidato"),
                por_estado = porEstado, centrales = porCentral,
                sensores = db.Q1<long>("SELECT COUNT(*) FROM tags WHERE sensor_tipo IS NOT NULL"),   // tags con los datos del sensor (28-12-2026)
                pruebas_por_aprobar = db.Q1<long>("SELECT COUNT(*) FROM pruebas WHERE estado='recibida'"),
                patrones_vencidos = db.Q1<long>("SELECT COUNT(*) FROM patrones WHERE activo=1 AND vence < @hoy", new { hoy }),
                patrones_por_vencer = db.Q1<long>("SELECT COUNT(*) FROM patrones WHERE activo=1 AND vence >= @hoy AND vence <= @aviso", new { hoy, aviso }),
                sincronizacion = sincro.Estado,
                // 16-12-2026: como en temperatura, las abiertas y, de cada central, la última cerrada (las abiertas primero; luego la más reciente).
                rondas = db.Rondas(cfg, null).GroupBy(r => (string?)r["central"]).SelectMany(g => g.Where(r => (string?)r["estado"] != "cerrada")
                        .Concat(g.Where(r => (string?)r["estado"] == "cerrada").OrderByDescending(r => (string)r["inicio"]!).Take(1)))
                    .OrderBy(r => (string?)r["estado"] == "cerrada" ? 1 : 0).ThenByDescending(r => (string)r["inicio"]!).ToList(),
                rondas_conectadas = Centrales != null,
                // Fase 4: listas del tablero (lo que espera al ingeniero, lo que vence y lo que no cumplió en los últimos 90 días).
                lista_por_aprobar = db.Q("SELECT TOP 10 x.* FROM (" + Db.SqlPruebas + " WHERE p.estado='recibida') x ORDER BY x.recibida"),
                n_por_aprobar_viejas = db.Q1<long>("SELECT COUNT(*) FROM pruebas WHERE estado='recibida' AND recibida < @hace", new { hace = DateTime.UtcNow.AddDays(-7).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'") }),
                patrones_vencimiento = db.Q("SELECT id, tipo, marca, modelo, serie, certificado, vence FROM patrones WHERE activo=1 AND vence IS NOT NULL AND vence <= @aviso ORDER BY vence", new { aviso }),
                no_cumplen_recientes = db.Q("SELECT TOP 10 x.* FROM (" + Db.SqlPruebas + " WHERE p.resultado='no_cumple' AND p.simulada=0 AND p.estado<>'anulada' AND p.inicio >= @desde) x ORDER BY x.inicio DESC",
                    new { desde = DateTime.UtcNow.AddDays(-90).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'") }),
                aviso_dias = cfg.AvisoDias, hoy,
                descartes_30d = db.Q1<long>("SELECT COUNT(*) FROM descartes WHERE simulada=0 AND recibido >= @d", new { d = DateTime.UtcNow.AddDays(-30).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'") }),
                respaldo = new { carpeta = Respaldos.Carpeta, archivo = Respaldos.Ultimo.archivo, fecha = Respaldos.Ultimo.fecha, bytes = Respaldos.Ultimo.bytes, error = Respaldos.Ultimo.error },
            });
        });

        /* ================= Rondas (calendario central de TRAZA; aquí solo se consultan) ================= */
        g.MapGet("/api/rondas", (string? central, bool? cerradas) =>
        {
            var r = db.Rondas(cfg, string.IsNullOrWhiteSpace(central) ? null : central).AsEnumerable();
            if (cerradas != true) r = r.Where(x => (string?)x["estado"] != "cerrada");
            return Results.Json(r.ToList());
        });
        g.MapGet("/api/rondas/{id:long}", (long id) =>
        {
            var r = db.Rondas(cfg, null, id).FirstOrDefault();
            if (r == null) return Err("No existe esa ronda.", 404);
            var pruebas = db.Q(Db.SqlPruebas + " WHERE p.ronda_id=@id AND p.estado<>'anulada' ORDER BY p.inicio DESC", new { id });
            return Results.Json(new { ronda = r, tags = db.TagsDeRonda(cfg, r), pruebas });
        });

        /* Agregar o quitar un tag de una ronda (15-12-2026, administradores; sin motivo). Mismo criterio que /ct: se guarda en el
           calendario central de TRAZA, así que vale para presión y temperatura a la vez. Un tag con pruebas en la ronda no se quita. */
        g.MapGet("/api/rondas/{id:long}/candidatos", (long id) =>
        {
            var r = db.Rondas(cfg, null, id).FirstOrDefault(); if (r == null) return Err("No existe esa ronda.", 404);
            var en = db.TagsDeRonda(cfg, r).Select(t => (string)t["tid"]!).ToHashSet();
            return Results.Json(db.TagsEstado((string)r["central"]!, null).Where(t => (long)t["en_fuente"]! == 1 && (long)t["baja"]! == 0 && (long)t["aplica"]! == 1
                && ((string?)t["clase"] == "transmisor" || t["es_presostato"] is long v && v == 1) && !en.Contains((string)t["tid"]!))
                .Select(t => new { tid = t["tid"], tag = t["tag"], descripcion = t.GetValueOrDefault("descripcion"), unidad_gen = t["unidad_gen"] }).OrderBy(t => (string?)t.tag, StringComparer.Ordinal).ToList());
        });
        g.MapPost("/api/rondas/{id:long}/tags", (HttpContext ctx, long id, TagRondaDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            if (Centrales == null) return Err("El calendario central de rondas no está conectado.", 503);
            if (d.Accion is not ("agregar" or "quitar")) return Err("Acción no válida (agregar o quitar).");
            var r = db.Rondas(cfg, null, id).FirstOrDefault(); if (r == null) return Err("No existe esa ronda.", 404);
            var t = db.Q("SELECT tid, tag, central, unidad_gen FROM tags WHERE tid=@t", new { t = d.Tid }).FirstOrDefault();
            if (t == null || (string?)t["central"] != (string?)r["central"]) return Err($"Ese tag no es de {r["central"]}.", 400);
            var tid = (string)t["tid"]!; var agregar = d.Accion == "agregar";
            if (!agregar && db.Q1<long>("SELECT COUNT(*) FROM pruebas WHERE ronda_id=@id AND tid=@tid AND estado<>'anulada'", new { id, tid }) > 0)
                return Err($"{t["tag"]} ya tiene pruebas en esta ronda: no se puede quitar (anule o corrija esas pruebas primero).", 409);
            var base_ = (string?)r["tipo"] == "completa" && RondaPedido.Incluye((string?)r.GetValueOrDefault("unidad_gen"), (string?)t["unidad_gen"]);
            var (err, st) = Centrales.PonerTag(id, tid, agregar ? (base_ ? null : "incluido") : (base_ ? "excluido" : null), agregar, u.Cuenta, (string?)t["tag"]);
            if (err != null) return Err(err, st);
            db.Bitacora(u.Cuenta, agregar ? "ronda.tag_agregado" : "ronda.tag_quitado", id.ToString(), $"{t["tag"]} · {r["nombre"]}");
            return Results.Json(db.Rondas(cfg, null, id).First());
        });

        /* ================= Tags ================= */
        g.MapGet("/api/sincronizacion", () => Results.Json(sincro.Estado));
        // «Buscar tags nuevos en el Historian»: lee HISTORIAN03 (si no se leyó hace poco) y copia aquí enseguida. Técnicos también (Estación).
        g.MapGet("/api/historian/buscar", (HttpContext ctx) => !U(ctx).Tecnico ? SoloTec()
            : EstadoBuscarNuevos == null ? Err("La lectura de HISTORIAN03 no está disponible en esta instalación.", 503) : Results.Json(EstadoBuscarNuevos()));
        g.MapGet("/api/historian/estado", (HttpContext ctx) => !U(ctx).Tecnico ? SoloTec()
            : EstadoHistorian == null ? Err("El estado de HISTORIAN03 no está disponible en esta instalación.", 503) : Results.Json(EstadoHistorian()));
        // 30-12-2026: novedades de la sincronización para el modal de la Estación (lecturas con id > desde, o solo «corrida»).
        g.MapGet("/api/historian/novedades", (HttpContext ctx, int? desde, int? corrida) => !U(ctx).Tecnico ? SoloTec()
            : NovedadesHistorian == null ? Err("Las novedades de HISTORIAN03 no están disponibles en esta instalación.", 503)
            : Results.Json(corrida is int c ? NovedadesHistorian(c - 1, c) : NovedadesHistorian(desde ?? 0, null)));
        g.MapPost("/api/historian/buscar", async (HttpContext ctx) =>
        {
            var u = U(ctx); if (!u.Tecnico) return SoloTec();
            if (BuscarNuevos == null || EstadoBuscarNuevos == null) return Err("La lectura de HISTORIAN03 no está disponible en esta instalación.", 503);
            var desde = ctx.Request.Headers.ContainsKey("X-Traza-Estacion") ? " desde la Estación" : " desde /cp";
            var error = await BuscarNuevos($"{u.Nombre} ({u.Cuenta}){desde}", ctx.RequestAborted);
            if (error != null) return Err(error, 409);
            db.Bitacora(u.Cuenta, "tags.buscar_historian", "", "Pidió buscar tags nuevos en el Historian" + desde);
            return Results.Json(EstadoBuscarNuevos(), statusCode: 202);
        });
        g.MapPost("/api/tags/sincronizar", async (HttpContext ctx) =>
        {
            if (!U(ctx).Admin) return SoloAdmin();
            await sincro.Sincronizar();
            db.Bitacora(U(ctx).Cuenta, "tags.sincronizar", "", sincro.Estado.Mensaje);
            return Results.Json(sincro.Estado);
        });
        g.MapGet("/api/centrales", () => Results.Json(db.Q(@"SELECT central, COUNT(*) AS tags, SUM(CASE WHEN clase='transmisor' THEN 1 ELSE 0 END) AS transmisores,
            SUM(CASE WHEN es_presostato=1 THEN 1 ELSE 0 END) AS presostatos, SUM(CASE WHEN clase='candidato' AND es_presostato IS NULL THEN 1 ELSE 0 END) AS por_mapear
            FROM tags WHERE en_fuente=1 AND baja=0 AND central IS NOT NULL GROUP BY central ORDER BY central")));
        // clase: transmisor | candidato | presostato (candidatos confirmados) · estado: estado_cp · bajas=true incluye bajas y tags que ya no salen en TRAZA.
        g.MapGet("/api/tags", (string? central, string? clase, string? q, string? estado, bool? bajas) =>
        {
            var r = db.TagsEstado(string.IsNullOrWhiteSpace(central) ? null : central, null).AsEnumerable();
            if (bajas != true) r = r.Where(t => (long)t["baja"]! == 0 && (long)t["en_fuente"]! == 1);
            if (clase == "presostato") r = r.Where(t => t["es_presostato"] is long v && v == 1);
            else if (!string.IsNullOrWhiteSpace(clase)) r = r.Where(t => (string?)t["clase"] == clase);
            if (!string.IsNullOrWhiteSpace(estado)) r = r.Where(t => (string?)t["estado_cp"] == estado);
            if (!string.IsNullOrWhiteSpace(q)) r = r.Where(t => $"{t["tid"]} {t["tag"]} {t["nombre_propuesto"]} {t["descripcion"]} {t["sensor_serie"]} {t["sensor_marca"]}".Contains(q, StringComparison.OrdinalIgnoreCase));
            return Results.Json(r.ToList());
        });
        g.MapGet("/api/tags/{tid}", (string tid) =>
        {
            var t = db.TagsEstado(null, tid).FirstOrDefault();
            if (t == null) return Err("No existe ese tag en el Gestor CP.", 404);
            var pruebas = db.Q(Db.SqlPruebas + " WHERE p.tid=@t AND p.estado<>'anulada' ORDER BY p.inicio DESC", new { t = tid });
            return Results.Json(new { tag = t, sensor = Db.SensorDeTag(t), historial = db.HistorialSensor(tid), pruebas });
        });
        // Datos del sensor del tag (28-12-2026): se registran o actualizan aquí, con motivo (corrección, reemplazo u otro). Queda en el historial.
        g.MapPut("/api/tags/{tid}/sensor", (HttpContext ctx, string tid, SensorTagDto d) =>
        {
            var u = U(ctx); if (!u.Tecnico) return SoloTec();
            if (d.Sensor == null) return Err("Faltan los datos del sensor.");
            if (d.Sensor.Validar() is string e) return Err(e);
            try { db.Transaccion((c, tx) => { Db.GuardarSensorTag(c, tx, tid, d.Sensor, (d.Motivo ?? "").Trim(), d.Comentario, u.Cuenta); }); }
            catch (ArgumentException ex) { return Err(ex.Message, ex.Message.StartsWith("No existe") ? 404 : 409); }
            catch (SqlException x) when (x.Number is 2601 or 2627) { return Err("Ese sensor (marca y serie) ya figura en otro tag: actualice primero ese tag.", 409); }
            var t = db.TagsEstado(null, tid).First();
            return Results.Json(new { tag = t, sensor = Db.SensorDeTag(t), historial = db.HistorialSensor(tid) });
        });
        g.MapPut("/api/tags/{tid}/alcance", (HttpContext ctx, string tid, AlcanceDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            var motivo = (d.Motivo ?? "").Trim();
            if (!d.Aplica && motivo.Length < 3) return Err("Indique por qué este tag no se verifica.");
            if (db.X("UPDATE tags SET aplica=@a, motivo_no_aplica=@m WHERE tid=@t", new { a = d.Aplica ? 1 : 0, m = d.Aplica ? null : Corta(motivo, 500), t = tid }) == 0) return Err("No existe ese tag.", 404);
            db.Bitacora(u.Cuenta, d.Aplica ? "tag.aplica" : "tag.no_aplica", tid, motivo);
            return Results.Json(db.TagsEstado(null, tid).FirstOrDefault());
        });
        // Mapeo de presostatos: un candidato se confirma (true), se descarta (false) o vuelve a «sin revisar» (null).
        g.MapPut("/api/tags/{tid}/presostato", (HttpContext ctx, string tid, PresostatoTagDto d) =>
        {
            var u = U(ctx); if (!u.Tecnico) return SoloTec(); // 10-12-2026: también los técnicos, desde la Estación (ven en campo qué hay instalado)
            var fila = db.Q("SELECT clase, clase_manual FROM tags WHERE tid=@t", new { t = tid }).FirstOrDefault();
            if (fila == null) return Err("No existe ese tag.", 404);
            var clase = (string)fila["clase"]!; var manual = fila["clase_manual"] as string;
            // 11-12-2026: un candidato (sin unidad en el Historian) también puede ser un transmisor 4-20 mA (CHOCO2_U2_PRESION_EQUILIBRADA):
            // clase_manual = 'transmisor' y la sincronización con TRAZA lo respeta. Se deshace volviendo a «sin revisar», presostato o no.
            if (clase != "candidato" && manual == null) return Err("Solo los candidatos (tags sin unidad) se marcan como presostato; este tag es un transmisor en bar.");
            var instalado = db.Q1<string?>("SELECT sensor_tipo FROM tags WHERE tid=@t", new { t = tid }) != null;   // el tag tiene datos de sensor
            if (d.Transmisor == true)
            {
                if (instalado && manual == null) return Err("El tag tiene los datos de un presostato: corríjalos primero.", 409);
                db.X("UPDATE tags SET clase='transmisor', clase_manual='transmisor', es_presostato=NULL WHERE tid=@t", new { t = tid });
                db.Bitacora(u.Cuenta, "tag.presostato", tid, "es transmisor 4-20 mA (sin unidad en TRAZA)");
                return Results.Json(db.TagsEstado(null, tid).FirstOrDefault());
            }
            if (instalado && (manual != null || d.EsPresostato != true))
                return Err(manual != null ? "El tag tiene los datos de un transmisor: corríjalos primero." : "El tag tiene los datos de un presostato: corríjalos primero.", 409);
            db.X("UPDATE tags SET clase='candidato', clase_manual=NULL, es_presostato=@e WHERE tid=@t", new { e = d.EsPresostato == null ? (long?)null : d.EsPresostato.Value ? 1 : 0, t = tid });
            db.Bitacora(u.Cuenta, "tag.presostato", tid, d.EsPresostato == null ? "sin revisar" : d.EsPresostato.Value ? "es presostato" : "no es presostato");
            return Results.Json(db.TagsEstado(null, tid).FirstOrDefault());
        });
        g.MapPut("/api/tags/{tid}/plantilla", (HttpContext ctx, string tid, PlantillaTagDto d) =>
        {
            var u = U(ctx); if (!u.Tecnico) return SoloTec(); // 10-12-2026: también los técnicos (desde la Estación, en «Preparar»)
            // Puntos manuales: se escriben para este tag (fracciones del rango, en el orden de la prueba) y mandan sobre cualquier plantilla.
            if (d.Puntos != null)
            {
                if (d.Puntos.Count is < 2 or > 21) return Err("Escriba de 2 a 21 puntos.");
                if (d.Puntos.Any(x => !double.IsFinite(x) || x < 0 || x > 1)) return Err("Cada punto tiene que estar dentro del rango del sensor (0 % a 100 %).");
                var pj = JsonSerializer.Serialize(d.Puntos.Select(x => Math.Round(x, 4)).ToList());
                if (db.X("UPDATE tags SET plantilla_id=NULL, puntos_json=@pj WHERE tid=@t", new { pj, t = tid }) == 0) return Err("No existe ese tag.", 404);
                db.Bitacora(u.Cuenta, "tag.plantilla", tid, "manual: " + pj);
                return Results.Json(db.TagsEstado(null, tid).FirstOrDefault());
            }
            if (d.PlantillaId != null && db.Q1<long?>("SELECT id FROM plantillas WHERE id=@p AND activo=1", new { p = d.PlantillaId }) == null) return Err("No existe esa plantilla (o está inactiva).");
            if (db.X("UPDATE tags SET plantilla_id=@p, puntos_json=NULL WHERE tid=@t", new { p = d.PlantillaId, t = tid }) == 0) return Err("No existe ese tag.", 404);
            db.Bitacora(u.Cuenta, "tag.plantilla", tid, d.PlantillaId?.ToString() ?? "por defecto");
            return Results.Json(db.TagsEstado(null, tid).FirstOrDefault());
        });
        // Configuración de la prueba para la Estación: sensor instalado, rango de placa, tolerancia y puntos (fracciones del rango, en orden).
        g.MapGet("/api/tags/{tid}/configuracion", (string tid) =>
        {
            var c = db.Configuracion(tid);
            return c == null ? Err("No existe ese tag en el Gestor CP.", 404) : Results.Json(c);
        });
        // Fase 3 (28-12-2026): la Estación revisa los datos del sensor de una prueba libre antes de prepararla (no guarda nada).
        g.MapPost("/api/sensor/validar", (SensorTagDto d) =>
            d.Sensor == null ? Err("Faltan los datos del sensor.") : d.Sensor.Validar() is string e ? Err(e) : Results.Json(new { sensor = (d.Sensor.Lazo754 ??= true) is var _ ? d.Sensor.ComoDiccionario() : null }));
        // Fase 3 (28-12-2026): ¿se puede asociar a este tag una prueba libre hecha en esa fecha, con esa marca y serie?
        g.MapGet("/api/tags/{tid}/asociar", (string tid, string? inicio, string? marca, string? serie) =>
        {
            if (!DateTimeOffset.TryParse(inicio, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var ini)) return Err("Falta la fecha de la prueba libre.");
            var r = db.ConsultaAsociar(tid, ini.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture), marca, serie);
            return r == null ? Err("No existe ese tag en el Gestor CP.", 404) : Results.Json(r);
        });

        /* Sensores e instalaciones: desde el 28-12-2026 los datos del sensor viven en el tag (PUT /api/tags/{tid}/sensor, docs\PLAN_SENSORES_EN_TAG.md). */

        /* ================= Plantillas de puntos ================= */
        g.MapGet("/api/plantillas", () => Results.Json(db.Plantillas()));
        g.MapPost("/api/plantillas", (HttpContext ctx, PlantillaDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            if (d.Validar() is string e) return Err(e);
            try
            {
                var id = db.Insertar("INSERT INTO plantillas (nombre, puntos_json, por_defecto, activo, creado, creado_por) VALUES (@n,@p,0,1,@t,@u)",
                    new { n = d.Nombre, p = JsonSerializer.Serialize(d.Puntos), t = Db.Ahora(), u = u.Cuenta });
                if (d.PorDefecto) db.PorDefecto(id);
                db.Bitacora(u.Cuenta, "plantilla.crear", id.ToString(), $"{d.Nombre}: {JsonSerializer.Serialize(d.Puntos)}");
                return Results.Json(db.Plantillas().First(x => (long)x["id"]! == id));
            }
            catch (SqlException x) when (x.Number is 2601 or 2627) { return Err("Ya existe una plantilla con ese nombre.", 409); }
        });
        g.MapPut("/api/plantillas/{id:long}", (HttpContext ctx, long id, PlantillaDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            if (d.Validar() is string e) return Err(e);
            var antes = db.Q("SELECT * FROM plantillas WHERE id=@id", new { id }).FirstOrDefault();
            if (antes == null) return Err("No existe esa plantilla.", 404);
            if (!d.Activo && ((long)antes["por_defecto"]! == 1 || d.PorDefecto)) return Err("La plantilla por defecto no se puede desactivar: primero elija otra.");
            if (!d.Activo && db.Q1<long>("SELECT COUNT(*) FROM tags WHERE plantilla_id=@id", new { id }) > 0) return Err("Hay tags que usan esta plantilla: cámbieselas antes de desactivarla.", 409);
            try { db.X("UPDATE plantillas SET nombre=@n, puntos_json=@p, activo=@a WHERE id=@id", new { n = d.Nombre, p = JsonSerializer.Serialize(d.Puntos), a = d.Activo ? 1 : 0, id }); }
            catch (SqlException x) when (x.Number is 2601 or 2627) { return Err("Ya existe una plantilla con ese nombre.", 409); }
            if (d.PorDefecto) db.PorDefecto(id);
            db.Bitacora(u.Cuenta, "plantilla.editar", id.ToString(), $"{antes["nombre"]} {antes["puntos_json"]} → {d.Nombre} {JsonSerializer.Serialize(d.Puntos)}{(d.Activo ? "" : " · inactiva")}");
            return Results.Json(db.Plantillas().First(x => (long)x["id"]! == id));
        });

        /* ================= Patrones ================= */
        g.MapGet("/api/patrones", (bool? vigentes) =>
        {
            var hoy = DateTime.Today.ToString("yyyy-MM-dd");
            var r = db.Q("SELECT *, CASE WHEN vence IS NULL THEN 'sin_fecha' WHEN vence < @hoy THEN 'vencido' WHEN vence <= @aviso THEN 'por_vencer' ELSE 'vigente' END AS estado FROM patrones ORDER BY activo DESC, tipo, serie",
                new { hoy, aviso = DateTime.Today.AddDays(cfg.AvisoDias).ToString("yyyy-MM-dd") });
            return Results.Json(vigentes == true ? r.Where(p => (long)p["activo"]! == 1 && (string?)p["estado"] is "vigente" or "por_vencer").ToList() : r);
        });
        g.MapPost("/api/patrones", (HttpContext ctx, PatronDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            if (d.Validar() is string e) return Err(e);
            var id = db.Insertar(@"INSERT INTO patrones (tipo, marca, modelo, serie, descripcion, rango_min, rango_max, unidad, exactitud, certificado, laboratorio, fecha_cal, vence, activo, notas, creado, creado_por, modificado, modificado_por)
                VALUES (@Tipo,@Marca,@Modelo,@Serie,@Descripcion,@RangoMin,@RangoMax,@Unidad,@Exactitud,@Certificado,@Laboratorio,@FechaCal,@Vence,@Ac,@Notas,@t,@u,@t,@u)", d.Param(Db.Ahora(), u.Cuenta));
            db.Bitacora(u.Cuenta, "patron.crear", id.ToString(), $"{d.Tipo} {d.Marca} {d.Modelo} {d.Serie} · cert. {d.Certificado} · vence {d.Vence}");
            return Results.Json(db.Q("SELECT * FROM patrones WHERE id=@id", new { id }).First());
        });
        g.MapPut("/api/patrones/{id:long}", (HttpContext ctx, long id, PatronDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            if (d.Validar() is string e) return Err(e);
            var antes = db.Q("SELECT * FROM patrones WHERE id=@id", new { id }).FirstOrDefault();
            if (antes == null) return Err("No existe ese patrón.", 404);
            var p = d.Param(Db.Ahora(), u.Cuenta); p.Add("id", id);
            db.X(@"UPDATE patrones SET tipo=@Tipo, marca=@Marca, modelo=@Modelo, serie=@Serie, descripcion=@Descripcion, rango_min=@RangoMin, rango_max=@RangoMax, unidad=@Unidad,
                exactitud=@Exactitud, certificado=@Certificado, laboratorio=@Laboratorio, fecha_cal=@FechaCal, vence=@Vence, activo=@Ac, notas=@Notas, modificado=@t, modificado_por=@u WHERE id=@id", p);
            db.Bitacora(u.Cuenta, "patron.editar", id.ToString(), Cambios(antes, db.Q("SELECT * FROM patrones WHERE id=@id", new { id }).First()));
            return Results.Json(db.Q("SELECT * FROM patrones WHERE id=@id", new { id }).First());
        });

        /* ================= Pruebas ================= */
        // La Estación envía la prueba completa. Acuse = huella SHA-256 de los bytes recibidos; el mismo id con el mismo contenido es «repetido»
        // (la Estación puede reintentar sin duplicar) y con otro contenido se rechaza (409).
        g.MapPost("/api/pruebas", async (HttpContext ctx) =>
        {
            var u = U(ctx); if (!u.Tecnico) return SoloTec();
            if (ctx.Request.ContentLength > 40_000_000) return Err("Prueba demasiado grande (máx. 40 MB).", 413);
            using var ms = new MemoryStream(); await ctx.Request.Body.CopyToAsync(ms); var bytes = ms.ToArray();
            var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
            PruebaEnvio? p;
            try { p = JsonSerializer.Deserialize<PruebaEnvio>(bytes, JS); } catch (JsonException ex) { return Err("JSON no válido: " + ex.Message); }
            if (p == null) return Err("Cuerpo vacío.");
            var r = db.GuardarPrueba(p, bytes, hash, u, cfg);
            db.X("INSERT INTO envios (prueba_id, recibido, hash, bytes, cuenta, resultado) VALUES (@p,@t,@h,@b,@c,@r)",
                new { p = Corta(p.Id ?? "", 200), t = Db.Ahora(), h = hash, b = bytes.Length, c = u.Cuenta, r = r.error ?? (r.repetido ? "repetido" : "ok") });
            if (r.error != null) return Err(r.error, r.status);
            return Results.Json(db.Acuse(p.Id!, r.repetido));
        });
        /* Avisos de descarte: la Estación avisa cada prueba hecha y NO enviada (descartada por el técnico), con su motivo.
           Idempotente: el mismo id se acepta una sola vez, para que la Estación reintente sin duplicar. */
        g.MapPost("/api/descartes", async (HttpContext ctx) =>
        {
            var u = U(ctx); if (!u.Tecnico) return SoloTec();
            DescarteEnvio? d;
            try { d = await JsonSerializer.DeserializeAsync<DescarteEnvio>(ctx.Request.Body, JS); } catch (JsonException ex) { return Err("JSON no válido: " + ex.Message); }
            if (d == null) return Err("Cuerpo vacío.");
            if (!Guid.TryParse(d.Id, out var gid)) return Err("El id de la prueba debe ser un GUID.");
            var id = gid.ToString("D"); var motivo = (d.Motivo ?? "").Trim();
            if (motivo.Length < 3) return Err("Falta el motivo del descarte.");
            if (d.Origen is not ("tecnico" or "detenida" or "interrumpida")) return Err("Origen no válido (tecnico, detenida o interrumpida).");
            if (db.Q1<string>("SELECT id FROM pruebas WHERE id=@id", new { id }) != null) return Err("Esa prueba ya fue enviada al servidor: no se puede descartar.", 409);
            var tag = string.IsNullOrWhiteSpace(d.Tid) ? null : db.Q("SELECT tid, tag, central FROM tags WHERE tid=@t", new { t = d.Tid }).FirstOrDefault();
            static string? Utc(string? s) => DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var x) ? x.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) : null;
            static string? C(string? s, int n) => string.IsNullOrWhiteSpace(s) ? null : s.Trim().Length > n ? s.Trim()[..n] : s.Trim();
            var n = db.X(@"INSERT INTO descartes (prueba_id, tid, tag_nombre, central, sensor, tecnico, estacion, inicio, fin, descartada, tipo, fase, resultado,
                  simulada, n_puntos, error_max_pct, ronda_id, motivo, origen, hash, recibido)
                SELECT @id,@tid,@tag,@cen,@sen,@tec,@est,@ini,@fin,@des,@tipo,@fase,@res,@sim,@np,@em,@rid,@mot,@ori,@h,@t
                WHERE NOT EXISTS (SELECT 1 FROM descartes WHERE prueba_id=@id)",
                new { id, tid = tag?["tid"] ?? C(d.Tid, 64), tag = tag?["tag"] ?? C(d.Tag, 400), cen = tag?["central"] ?? C(d.Central, 100),
                    sen = C(d.Sensor, 400),
                    tec = u.Cuenta, est = C(d.Estacion, 200), ini = Utc(d.Inicio), fin = Utc(d.Fin), des = Utc(d.Descartada) ?? Db.Ahora(),
                    tipo = C(d.Tipo, 20), fase = C(d.Fase, 20), res = C(d.Resultado, 20), sim = d.Simulada ? 1 : 0, np = d.NPuntos,
                    em = d.ErrorMaxPct is double e && double.IsFinite(e) ? e : (double?)null, rid = d.RondaId, mot = C(motivo, 1000), ori = d.Origen, h = C(d.Hash, 128), t = Db.Ahora() });
            if (n > 0) db.Bitacora(u.Cuenta, "descarte.recibir", id, $"{tag?["tag"] ?? d.Tag ?? "sin tag"} · {d.Origen} · {motivo}");
            return Results.Json(new { id, nuevo = n > 0 });
        });
        g.MapGet("/api/descartes", (string? tid, string? central, string? hasta, int? dias, int? limite) =>
        {
            var w = new List<string>(); var prm = new DynamicParameters();
            if (!string.IsNullOrWhiteSpace(tid)) { w.Add("d.tid=@tid"); prm.Add("tid", tid); }
            if (!string.IsNullOrWhiteSpace(central)) { w.Add("d.central=@central"); prm.Add("central", central); }
            // hasta + dias: descartes en los N días anteriores a una fecha (por ejemplo, antes de la prueba que se está revisando).
            if (DateTimeOffset.TryParse(hasta, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var h))
            {
                w.Add("d.inicio <= @hasta AND d.inicio >= @desde");
                prm.Add("hasta", h.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
                prm.Add("desde", h.UtcDateTime.AddDays(-Math.Clamp(dias ?? 30, 1, 366)).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
            }
            prm.Add("lim", Math.Clamp(limite ?? 200, 1, 2000));
            return Results.Json(db.Q("SELECT TOP (@lim) d.*, u.nombre AS tecnico_nombre FROM descartes d LEFT JOIN usuarios u ON u.cuenta=d.tecnico"
                + (w.Count > 0 ? " WHERE " + string.Join(" AND ", w) : "") + " ORDER BY d.inicio DESC", prm));
        });
        g.MapGet("/api/pruebas/{id}/acuse", (string id) => db.Q1<string>("SELECT id FROM pruebas WHERE id=@id", new { id }) == null ? Err("El servidor no tiene esa prueba.", 404) : Results.Json(db.Acuse(id, true)));
        g.MapGet("/api/pruebas", (string? estado, string? central, string? tid, long? ronda_id, string? tipo, bool? simuladas, int? limite, string? ids) =>
        {
            var w = new List<string>(); var prm = new DynamicParameters();
            var lista = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => Guid.TryParse(x, out _)).Take(300).ToList();
            if (lista.Count > 0) { w.Add("p.id IN @ids"); prm.Add("ids", lista); simuladas = true; }
            if (!string.IsNullOrWhiteSpace(estado)) { w.Add("p.estado=@estado"); prm.Add("estado", estado); }
            else if (lista.Count == 0) w.Add("p.estado<>'anulada'");                  // las anuladas solo con estado=anulada
            if (!string.IsNullOrWhiteSpace(central)) { w.Add("p.central=@central"); prm.Add("central", central); }
            if (!string.IsNullOrWhiteSpace(tid)) { w.Add("p.tid=@tid"); prm.Add("tid", tid); }
            if (!string.IsNullOrWhiteSpace(tipo)) { w.Add("p.tipo=@tipo"); prm.Add("tipo", tipo); }
            if (ronda_id == 0) w.Add("p.ronda_id IS NULL");
            else if (ronda_id != null) { w.Add("p.ronda_id=@rid"); prm.Add("rid", ronda_id); }
            if (simuladas != true) w.Add("p.simulada=0");
            prm.Add("lim", Math.Clamp(limite ?? 300, 1, 2000));
            return Results.Json(db.Q(Db.SqlPruebas + (w.Count > 0 ? " WHERE " + string.Join(" AND ", w) : "") + " ORDER BY p.inicio DESC OFFSET 0 ROWS FETCH NEXT @lim ROWS ONLY", prm));
        });
        // Detalle completo de una prueba: lo usan la página, el informe (HTML y PDF) y el informe general de la ronda.
        Dictionary<string, object?>? Detalle(string id)
        {
            var p = db.Q(Db.SqlPruebas + " WHERE p.id=@id", new { id }).FirstOrDefault();
            if (p == null) return null;
            var extra = db.Q("SELECT equipo_json, config_json, sensor_json, ficha_json, patrones_json, resultado_754_json, notas FROM pruebas WHERE id=@id", new { id }).First();
            return new Dictionary<string, object?>
            {
                ["prueba"] = p, ["puntos"] = db.Q("SELECT * FROM puntos WHERE prueba_id=@id ORDER BY n", new { id }),
                ["presostato"] = db.Q("SELECT * FROM presostato_resultados WHERE prueba_id=@id", new { id }).FirstOrDefault(),
                ["equipo"] = Json(extra["equipo_json"]), ["config"] = Json(extra["config_json"]), ["sensor"] = Json(extra["sensor_json"]), ["ficha"] = Json(extra["ficha_json"]),
                ["patrones"] = Json(extra["patrones_json"]), ["resultado_754"] = Json(extra["resultado_754_json"]), ["notas"] = extra["notas"],
                ["fotos"] = db.Q("SELECT n, mime, sha256, bytes FROM fotos_prueba WHERE prueba_id=@id ORDER BY n", new { id }),
                ["envios"] = db.Q("SELECT recibido, hash, bytes, cuenta, resultado FROM envios WHERE prueba_id=@id ORDER BY recibido", new { id }),
            };
        }
        g.MapGet("/api/pruebas/{id}", (string id) => Detalle(id) is { } d ? Results.Json(d) : Err("No existe esa prueba.", 404));

        /* ================= Informes (fase 4): HTML autónomo y PDF con el navegador del equipo (mismo motor que Gestor CT) =================
           El HTML lleva dentro el script del informe (wwwroot/informe_cp.js), los datos, el logo y las fotos: se abre solo, se imprime
           y es lo que el navegador sin ventana convierte en PDF. El informe general de la ronda usa SOLO las pruebas aprobadas. */
        var pdf = new GestorCT.Pdf(cfg.NavegadorPdf, Path.Combine(app.Environment.ContentRootPath, "datos", "cp"), app.Logger);
        string Logo()
        {
            var f = Path.Combine(AppContext.BaseDirectory, "comun", "logo-coopelesca-electricidad.png");
            return File.Exists(f) ? "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(f)) : "";
        }
        static string EnHtml(string json) => json.Replace("</", "<\\/").Replace("<!--", "<\\!--");
        string HtmlInforme(string titulo, string llamada, object datos, Dictionary<string, object?> ex, string? pdfUrl)
        {
            ex["logo"] = Logo(); ex["emitido"] = Db.Ahora();
            var barra = pdfUrl == null ? "" : $@"<div class=""icp-barra""><button onclick=""print()"">Imprimir</button><a href=""{WebUtility.HtmlEncode(pdfUrl)}"">Descargar PDF</a><span>TRAZA · Gestor de Verificaciones de Presión</span></div>";
            return $@"<!doctype html><html lang=""es""><head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width, initial-scale=1""><title>{WebUtility.HtmlEncode(titulo)}</title>
<style>body{{margin:0;background:#eef1f4;font-family:'Segoe UI',system-ui,sans-serif}}.icp-barra{{position:sticky;top:0;z-index:5;display:flex;gap:10px;align-items:center;padding:8px 16px;background:#0f2a30;color:#c7d6d8;font-size:13px}}
.icp-barra button,.icp-barra a{{font:inherit;padding:5px 14px;border-radius:6px;border:0;background:#5fd3c2;color:#062320;font-weight:600;cursor:pointer;text-decoration:none}}.icp-barra span{{margin-left:auto;opacity:.8}}
.icp-hoja{{padding:16px}}@media print{{.icp-barra{{display:none}}.icp-hoja{{padding:0}}body{{background:#fff}}}}@page{{size:A4;margin:12mm}}</style></head><body>
{barra}<div class=""icp-hoja"" id=""informe""></div>
<script>{File.ReadAllText(Path.Combine(Wwwroot, "informe_cp.js"), System.Text.Encoding.UTF8)}</script>
<script type=""application/json"" id=""datos"">{EnHtml(JsonSerializer.Serialize(datos))}</script>
<script type=""application/json"" id=""ex"">{EnHtml(JsonSerializer.Serialize(ex))}</script>
<script>const d = JSON.parse(document.getElementById('datos').textContent), ex = JSON.parse(document.getElementById('ex').textContent);
ex.foto = n => (ex.fotos || {{}})[n] || ''; document.getElementById('informe').innerHTML = GestorCPInforme.{llamada}(d, ex);</script></body></html>";
        }
        string NombreArchivo(string s) => Regex.Replace(s, @"[\\/:*?""<>|]+", "_").Trim();
        (string html, string nombre)? InformePrueba(string id, bool barra)
        {
            var d = Detalle(id); if (d == null) return null;
            var p = (Dictionary<string, object?>)d["prueba"]!;
            var fotos = db.Q("SELECT n, mime, datos FROM fotos_prueba WHERE prueba_id=@id ORDER BY n", new { id })
                .ToDictionary(f => Convert.ToString(f["n"], CultureInfo.InvariantCulture)!, f => (object?)$"data:{f["mime"]};base64,{Convert.ToBase64String((byte[])f["datos"]!)}");
            var nombre = NombreArchivo($"Informe presión {p["tag_nombre"] ?? "sin tag"} {((string?)p["inicio"] ?? "")[..Math.Min(10, ((string?)p["inicio"] ?? "").Length)]}") + ".pdf";
            return (HtmlInforme($"Informe · {p["tag_nombre"]}", "prueba", d, new() { ["fotos"] = fotos }, barra ? $"informe.pdf?descargar=true" : null), nombre);
        }
        // Datos del informe general de presión de una ronda (también es la sección «Presión» del informe general de la ronda).
        (Dictionary<string, object?> datos, Dictionary<string, object?> ex, Dictionary<string, object?> r)? DatosRonda(long id, object? firma)
        {
            var r = db.Rondas(cfg, null, id).FirstOrDefault(); if (r == null) return null;
            var tags = db.TagsDeRonda(cfg, r);
            var aprobadas = db.Q(@"SELECT tid, id FROM (SELECT p.tid, p.id, ROW_NUMBER() OVER (PARTITION BY p.tid ORDER BY p.inicio DESC) AS rn
                FROM pruebas p WHERE p.ronda_id=@id AND p.tid IS NOT NULL AND p.estado='aprobada') x WHERE rn=1", new { id });
            var enRonda = tags.Select(t => (string)t["tid"]!).ToHashSet();
            var det = new Dictionary<string, object?>();
            foreach (var a in aprobadas) if (enRonda.Contains((string)a["tid"]!)) det[(string)a["tid"]!] = Detalle((string)a["id"]!);
            string? Res(object? x) => (string?)((Dictionary<string, object?>)((Dictionary<string, object?>)x!)["prueba"]!)["resultado"];
            var datos = new Dictionary<string, object?>
            {
                ["ronda"] = r, ["tags"] = tags, ["pruebas"] = det,
                ["indicadores"] = new { tags = tags.Count, aprobados = det.Count, cumplen = det.Values.Count(x => Res(x) == "cumple"), no_cumplen = det.Values.Count(x => Res(x) == "no_cumple"),
                    por_aprobar = tags.Count(t => (string?)t["estado_ronda"] == "por_aprobar") },
            };
            return (datos, new Dictionary<string, object?> { ["firma"] = firma }, r);
        }
        (string html, string nombre)? InformeRonda(long id, Usuario u, bool barra)
        {
            // Firma: el ingeniero (administrador) que lo abre o lo descarga; para un técnico, la línea queda en blanco (como en Gestor CT).
            var x = DatosRonda(id, u.Admin ? new { nombre = u.Nombre, cuenta = u.Cuenta } : null); if (x == null) return null;
            var r = x.Value.r;
            var nombre = NombreArchivo($"Informe general presión {r["central"]}{(r["unidad_gen"] is string ug ? " " + ug : "")} {r["nombre"]}") + ".pdf";
            return (HtmlInforme($"Informe general · {r["nombre"]}", "ronda", x.Value.datos, x.Value.ex, barra ? "informe.pdf" : null), nombre);   // «Descargar PDF»: el informe general de la ronda (temperatura y presión)
        }
        async Task<IResult> EnPdf((string html, string nombre)? x, bool? descargar)
        {
            if (x == null) return Err("No existe.", 404);
            try { return Results.File(await pdf.Convertir(x.Value.html), "application/pdf", descargar == true ? x.Value.nombre : null); }
            catch (Exception e) { return Err("No se pudo generar el PDF: " + e.Message, 500); }
        }
        g.MapGet("/api/pruebas/{id}/informe", (string id) => InformePrueba(id, true) is { } x ? Results.Content(x.html, "text/html; charset=utf-8") : Err("No existe esa prueba.", 404));
        g.MapGet("/api/pruebas/{id}/informe.pdf", async Task<IResult> (string id, bool? descargar) => await EnPdf(InformePrueba(id, false), descargar));
        g.MapGet("/api/rondas/{id:long}/informe", (HttpContext ctx, long id) => InformeRonda(id, U(ctx), true) is { } x ? Results.Content(x.html, "text/html; charset=utf-8") : Err("No existe esa ronda.", 404));
        // El PDF del informe general de la ronda (temperatura y presión juntos), el .zip, SharePoint y el correo: servicio común (abajo).
        if (app.Services.GetService<DocumentosRonda>() is { } documentos)
        {
            var infCp = Path.Combine(Wwwroot, "informe_cp.js");
            var versionDocs = (File.Exists(infCp) ? Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(infCp)))[..12] : "0") + "|" + InformeExcel.VersionPresion;
            string Sha(string s) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)))[..20];
            string? NombreDe(string c) => db.Q1<string>("SELECT nombre FROM usuarios WHERE cuenta=@c", new { c });
            var fuente = new FuenteRonda
            {
                Clave = "presion", Titulo = "Presión", Magnitud = "transmisores y presostatos de presión",
                // Las mismas pruebas del informe general de presión: de cada tag de la ronda, la aprobada más reciente.
                Aprobadas = ronda =>
                {
                    var r = db.Rondas(cfg, null, ronda).FirstOrDefault(); if (r == null) return new();
                    var enRonda = db.TagsDeRonda(cfg, r).Select(t => (string)t["tid"]!).ToHashSet();
                    return db.Q(@"SELECT id, tid, tag_nombre, inicio, huella FROM (SELECT p.id, p.tid, p.tag_nombre, p.inicio, ROW_NUMBER() OVER (PARTITION BY p.tid ORDER BY p.inicio DESC) AS rn,
                            CONCAT(p.estado COLLATE DATABASE_DEFAULT,'|',p.rev,'|',p.resultado COLLATE DATABASE_DEFAULT,'|',p.observaciones COLLATE DATABASE_DEFAULT,'|',p.revisor COLLATE DATABASE_DEFAULT,'|',p.revisada COLLATE DATABASE_DEFAULT,'|',p.notas COLLATE DATABASE_DEFAULT,'|',p.hash COLLATE DATABASE_DEFAULT,'|',p.fuera_ronda,'|',CHECKSUM(p.ficha_json),'|',
                            CHECKSUM(p.sensor_json),'|',CHECKSUM(p.config_json),'|',CHECKSUM(p.equipo_json),'|',CHECKSUM(p.patrones_json),'|',rd.nombre COLLATE DATABASE_DEFAULT,'|',
                            (SELECT CHECKSUM_AGG(CHECKSUM(x.n, x.presion, x.salida, x.error_pct, x.error_unid, x.tolerancia_pct, x.cumple)) FROM puntos x WHERE x.prueba_id=p.id),'|',
                            (SELECT CHECKSUM_AGG(CHECKSUM(s.disparo, s.reposicion, s.error_disparo, s.banda_muerta, s.cumple_disparo, s.cumple_banda)) FROM presostato_resultados s WHERE s.prueba_id=p.id),'|',
                            (SELECT CHECKSUM_AGG(CHECKSUM(f.n, DATALENGTH(f.datos))) FROM fotos_prueba f WHERE f.prueba_id=p.id)) AS huella
                          FROM pruebas p LEFT JOIN rondas rd ON rd.id=p.ronda_id WHERE p.ronda_id=@ronda AND p.tid IS NOT NULL AND p.estado='aprobada') x WHERE rn=1 ORDER BY tag_nombre", new { ronda })
                        .Where(x => enRonda.Contains((string)x["tid"]!))
                        .Select(x => new PruebaDoc((string)x["id"]!, (string?)x["tag_nombre"] ?? "Sin tag", (string)x["inicio"]!, Sha(versionDocs + "|" + (string?)x["huella"]), (string?)x["huella"])).ToList();
                },
                Documentos = async id =>
                {
                    var inf = InformePrueba(id, false) ?? throw new InvalidOperationException("No existe la prueba " + id);
                    var d = Detalle(id)!;
                    var fotos = db.Q("SELECT n, mime, datos FROM fotos_prueba WHERE prueba_id=@id ORDER BY n", new { id })
                        .Select(f => (Convert.ToInt32(f["n"]), (string)f["mime"]!, (byte[])f["datos"]!)).ToList();
                    var fl = Path.Combine(AppContext.BaseDirectory, "comun", "logo-coopelesca-electricidad.png");
                    return (await pdf.Convertir(inf.html), InformeExcel.GenerarPresion(JsonSerializer.SerializeToUtf8Bytes(d), fotos, File.Exists(fl) ? File.ReadAllBytes(fl) : null));
                },
                Seccion = (ronda, firma) =>
                {
                    // Firma: quien descarga; si no, quien cerró la ronda (abierta: en blanco).
                    object? fi = firma != null ? new { nombre = firma.Nombre, cuenta = firma.Cuenta } : null;
                    if (fi == null && db.Rondas(cfg, null, ronda).FirstOrDefault() is { } rr && Convert.ToInt64(rr["cerrada"]) == 1 && rr.GetValueOrDefault("cerrada_por") is string cpor)
                        fi = new { nombre = NombreDe(cpor) ?? cpor, cuenta = cpor };
                    if (DatosRonda(ronda, fi) is not { } x) return null;
                    var tags = (List<Dictionary<string, object?>>)x.datos["tags"]!; var det = (Dictionary<string, object?>)x.datos["pruebas"]!;
                    if (tags.Count == 0 && det.Count == 0) return null;
                    var huella = Sha(versionDocs + "|" + JsonSerializer.Serialize(x.datos) + "|" + JsonSerializer.Serialize(x.ex));
                    x.ex["emitido"] = Db.Ahora();
                    static string F3(object? v, string unidad) => v == null || v is DBNull ? "—" : Convert.ToDouble(v).ToString("+0.000;-0.000;0.000", CultureInfo.InvariantCulture) + " " + unidad;
                    var filas = new List<FilaCorreo>();
                    foreach (var t in tags)
                    {
                        if (!det.TryGetValue((string)t["tid"]!, out var o) || o is not Dictionary<string, object?> dd) continue;
                        var p = (Dictionary<string, object?>)dd["prueba"]!; var ps = dd["presostato"] as Dictionary<string, object?>;
                        filas.Add(new FilaCorreo((string?)t["tag"] ?? (string?)p["tag_nombre"] ?? "", t.GetValueOrDefault("descripcion") as string,
                            DateTime.TryParse((string?)p["inicio"], out var di) ? di.ToLocalTime().ToString("dd/MM/yyyy") : "", (string?)p["tipo"] == "transmisor" ? "Transmisor" : "Presostato",
                            null, true, (string?)p["resultado"], (string?)p["tipo"] == "transmisor" ? F3(p["error_max_pct"], "% alc.") : F3(ps?.GetValueOrDefault("error_disparo"), "bar")));
                    }
                    string? Res(object? v) => (string?)((Dictionary<string, object?>)((Dictionary<string, object?>)v!)["prueba"]!)["resultado"];
                    var resumen = new ResumenMagnitud(tags.Count, det.Count, det.Values.Count(v => Res(v) == "cumple"), det.Values.Count(v => Res(v) == "no_cumple"), filas);
                    return new SeccionInforme([infCp], "GestorCPInforme.ronda(D.d, Object.assign(D.ex, { logo: LOGO }))", JsonSerializer.Serialize(new { d = x.datos, ex = x.ex }), huella, resumen);
                },
                Bitacora = (c, a, o, d) => db.Bitacora(c, a, o, d),
                Usuario = ctx => ctx.Items["ucp"] is Usuario uu ? (uu.Cuenta, uu.Nombre, uu.Admin) : null,
                NombreDe = NombreDe,
            };
            documentos.Registrar(fuente);
            documentos.Mapear(g, fuente);
        }
        g.MapGet("/api/pruebas/{id}/fotos/{n:int}", (HttpContext ctx, string id, int n) =>
        {
            var f = db.Q("SELECT mime, datos FROM fotos_prueba WHERE prueba_id=@id AND n=@n", new { id, n }).FirstOrDefault();
            if (f == null) return Err("No existe esa foto.", 404);
            ctx.Response.Headers.CacheControl = "private, max-age=86400";
            return Results.Bytes((byte[])f["datos"]!, (string)f["mime"]!);
        });
        // El cuerpo original, tal cual llegó (su SHA-256 es la huella del acuse). Solo administradores.
        g.MapGet("/api/pruebas/{id}/original", (HttpContext ctx, string id) =>
        {
            if (!U(ctx).Admin) return SoloAdmin();
            var gz = db.Q1<byte[]>("SELECT cuerpo_gz FROM pruebas_crudo WHERE prueba_id=@id", new { id });
            if (gz == null) return Err("No existe esa prueba.", 404);
            using var z = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress); using var o = new MemoryStream(); z.CopyTo(o);
            return Results.File(o.ToArray(), "application/json", $"prueba_{id}.json");
        });
        g.MapPost("/api/pruebas/{id}/revisar", (HttpContext ctx, string id, RevisarDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            if (d.Decision is not ("aprobada" or "rechazada")) return Err("Decisión no válida (aprobada o rechazada).");
            var obs = (d.Observaciones ?? "").Trim();
            // 14-12-2026: el comentario del ingeniero es obligatorio también para aprobar.
            if (obs.Length < 3) return Err(d.Decision == "rechazada" ? "Indique por qué se rechaza la prueba." : "Escriba un comentario para aprobar la prueba.");
            var estado = db.Q1<string>("SELECT estado FROM pruebas WHERE id=@id", new { id });
            if (estado == null) return Err("No existe esa prueba.", 404);
            if (estado == "simulada" && !cfg.PermitirAprobarSimuladas) return Err("Las pruebas simuladas no se aprueban.", 409);
            // 15-12-2026: una prueba ya aprobada también se puede rechazar (con motivo); sale del informe general de su ronda.
            if (estado == "anulada") return Err("La prueba está anulada: restáurela antes de revisarla.", 409);
            if (estado == "rechazada" || (estado == "aprobada" && d.Decision == "aprobada")) return Err($"La prueba ya fue revisada ({estado}).", 409);
            var antes = (string?)db.Q("SELECT observaciones FROM pruebas WHERE id=@id", new { id }).First()["observaciones"];
            db.X("UPDATE pruebas SET estado=@e, revisor=@r, revisada=@t, observaciones=@o WHERE id=@id AND (estado IN ('recibida','simulada') OR (estado='aprobada' AND @e='rechazada'))",
                new { e = d.Decision, r = u.Cuenta, t = Db.Ahora(), o = obs.Length == 0 ? null : Corta(obs, 2000), id });
            db.Bitacora(u.Cuenta, "prueba." + (d.Decision == "aprobada" ? "aprobar" : "rechazar"), id, estado == "aprobada" ? $"estaba APROBADA (comentario anterior: «{antes}») · motivo: {obs}" : obs);
            return Results.Json(db.Q(Db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
        });
        /* Observaciones del ingeniero (14-12-2026): el administrador las agrega o cambia en cualquier estado, también después de
           aprobar o rechazar. Solo cambia ese texto: lo medido, el estado y las notas del técnico no se tocan. Cada cambio queda en
           la bitácora con el texto anterior y el nuevo. Una prueba rechazada no puede quedar sin motivo. */
        g.MapPut("/api/pruebas/{id}/observaciones", (HttpContext ctx, string id, ObservacionesDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            var obs = (d.Observaciones ?? "").Trim();
            if (obs.Length > 2000) return Err("Las observaciones admiten hasta 2000 caracteres.");
            var p = db.Q("SELECT estado, observaciones FROM pruebas WHERE id=@id", new { id }).FirstOrDefault();
            if (p == null) return Err("No existe esa prueba.", 404);
            if ((string?)p["estado"] == "rechazada" && obs.Length < 3) return Err("Una prueba rechazada debe conservar el motivo en las observaciones.");
            var antes = (string?)p["observaciones"] ?? "";
            if (antes != obs)
            {
                db.X("UPDATE pruebas SET observaciones=@o WHERE id=@id", new { o = obs.Length == 0 ? null : obs, id });
                db.Bitacora(u.Cuenta, "prueba.observaciones", id, $"antes: «{antes}» · ahora: «{obs}»");
            }
            return Results.Json(db.Q(Db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
        });

        /* ================= Corregir, anular y restaurar (15-12-2026, con motivo y bitácora) =================
           Corregir: tag (de la MISMA ronda: la ronda no se cambia), marca/modelo/serie del sensor, observaciones de la ficha y del
           técnico, y fotos (agregar; girar, reemplazar o quitar solo administradores). Lo medido y el resultado no cambian. Cada
           corrección sube la revisión (rev); una prueba aprobada sigue aprobada. La foto anterior pasa a fotos_prueba_original.
           28-12-2026 (como en temperatura): el técnico también corrige, desde la Estación; si la prueba ya estaba aprobada, la
           corrección espera al ingeniero (tabla correcciones). Los datos del sensor de la prueba pasan al tag cuando se cambia de
           tag o se corrigen, si es la prueba más reciente del tag; un tag con una prueba más reciente no recibe una más vieja.
           Anular: la prueba sale de listas, rondas e informes; guarda quién, cuándo, por qué y su estado, y se puede restaurar. */
        // Calcula la corrección (no escribe) y devuelve cómo aplicarla dentro de una transacción.
        (string? error, int status, List<string> cambios, Action<SqlConnection, SqlTransaction, string, int, string>? aplicar) PlanCorreccion(string id, CorregirCpDto d)
        {
            List<string> Sin() => [];
            var p = db.Q("SELECT id, estado, rev, tid, tag_nombre, central, ronda_id, inicio, sensor_json, ficha_json, notas FROM pruebas WHERE id=@id", new { id }).FirstOrDefault();
            if (p == null) return ("No existe esa prueba.", 404, Sin(), null);
            if ((string?)p["estado"] == "anulada") return ("La prueba está anulada: restáurela antes de corregirla.", 409, Sin(), null);
            var inicio = (string)p["inicio"]!;
            var cambios = new List<string>();
            static string? Txt(System.Text.Json.Nodes.JsonNode? n) => n == null ? null : n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString();
            // Tag: de la misma ronda (o, si la prueba está fuera de ronda, sigue fuera de ronda).
            string? tid = (string?)p["tid"], tagNombre = (string?)p["tag_nombre"], central = (string?)p["central"];
            var cambiaTag = false;
            if (!string.IsNullOrWhiteSpace(d.Tid) && d.Tid.Trim() != tid)
            {
                var t = db.Q("SELECT tid, tag, central FROM tags WHERE tid=@t", new { t = d.Tid.Trim() }).FirstOrDefault();
                if (t == null) return ("No existe ese tag.", 404, Sin(), null);
                var rid = p["ronda_id"] is null ? (long?)null : Convert.ToInt64(p["ronda_id"]);
                if (rid != null && db.Q1<long>($"SELECT COUNT(*) FROM rondas r WHERE r.id=@rid AND r.central=@c AND {Db.RondaIncluyeTag}", new { rid, c = t["central"], t = t["tid"] }) == 0)
                    return ($"El tag {t["tag"]} no está en la ronda de esta prueba ({db.Q1<string>("SELECT nombre FROM rondas WHERE id=@rid", new { rid })}): la ronda no se cambia. Elija un tag de esa ronda.", 400, Sin(), null);
                cambios.Add($"Tag: {tagNombre ?? "(sin tag)"} → {t["tag"]}");
                tid = (string)t["tid"]!; tagNombre = (string?)t["tag"]; central = (string?)t["central"]; cambiaTag = true;
            }
            // Sensor: marca, modelo y serie en la copia de la prueba (la que sale en el informe).
            var sensor = (p["sensor_json"] is string sj ? System.Text.Json.Nodes.JsonNode.Parse(sj) as System.Text.Json.Nodes.JsonObject : null) ?? new System.Text.Json.Nodes.JsonObject();
            var cambiaSensor = false;
            if (d.Sensor != null)
                foreach (var (k, v) in new[] { ("marca", d.Sensor.Marca), ("modelo", d.Sensor.Modelo), ("serie", d.Sensor.Serie) })
                {
                    if (v == null) continue;
                    var nv = SinRelleno(T(v, 100)); var av = Txt(sensor[k]);
                    if ((nv ?? "") == (av ?? "")) continue;
                    cambios.Add($"Sensor · {k}: {av ?? "—"} → {nv ?? "—"}"); sensor[k] = nv; cambiaSensor = true;
                }
            if (cambiaTag || cambiaSensor) { sensor.Remove("id"); sensor["tid"] = tid; sensor["tag"] = tagNombre; sensor["central"] = central; }
            // Ficha (observaciones del sensor) y observaciones del técnico.
            var ficha = (p["ficha_json"] is string fj ? System.Text.Json.Nodes.JsonNode.Parse(fj) as System.Text.Json.Nodes.JsonObject : null) ?? new System.Text.Json.Nodes.JsonObject();
            if (d.ObservacionesFicha != null)
            {
                var ob = d.ObservacionesFicha.Trim(); if (ob.Length < 3) return ("Las observaciones del sensor no pueden quedar vacías (o escriba «Sin observaciones.»).", 400, Sin(), null);
                ob = Corta(ob, 2000);
                if (ob != (Txt(ficha["observaciones"]) ?? "")) { cambios.Add($"Ficha · observaciones: «{Txt(ficha["observaciones"])}» → «{ob}»"); ficha["observaciones"] = ob; }
            }
            var notas = (string?)p["notas"];
            if (d.Notas != null && (T(d.Notas, 2000) ?? "") != (notas ?? "")) { cambios.Add($"Observaciones del técnico: «{notas}» → «{T(d.Notas, 2000)}»"); notas = T(d.Notas, 2000); }
            // Fotos: cambios a las que están y fotos nuevas.
            static (string mime, byte[] bytes)? Imagen(string? datos)
            {
                var s = datos ?? ""; string mime = "image/jpeg";
                var coma = s.IndexOf(','); if (s.StartsWith("data:") && coma > 0) { mime = s[5..s.IndexOf(';')]; s = s[(coma + 1)..]; }
                if (!MimesFotoCorr.Contains(mime)) return null;
                try { var b = Convert.FromBase64String(s); return b.Length is < 100 or > 4_000_000 ? null : (mime, b); } catch (FormatException) { return null; }
            }
            var lista = ficha["fotos"]?.AsArray() ?? new System.Text.Json.Nodes.JsonArray();
            var hayN = db.Q("SELECT n FROM fotos_prueba WHERE prueba_id=@id", new { id }).Select(x => Convert.ToInt64(x["n"])).ToHashSet();
            var ops = new List<(long n, string accion, string? mime, string? sha, byte[]? datos, bool nueva)>();
            foreach (var x in (d.CambiosFotos ?? []).GroupBy(x => x.N).Select(g => g.Last()))
            {
                if (!hayN.Contains(x.N)) return ($"La foto {x.N} no existe en esta prueba.", 400, Sin(), null);
                var entrada = lista.FirstOrDefault(e => e?["n"] is { } en && en.GetValue<long>() == x.N);
                if (x.Accion == "quitar") { ops.Add((x.N, "quitada", null, null, null, false)); if (entrada != null) lista.Remove(entrada); cambios.Add($"Foto {x.N}: quitada"); continue; }
                if (x.Accion is not ("girar" or "reemplazar")) return ("Cambio de foto no válido (girar, reemplazar o quitar).", 400, Sin(), null);
                if (Imagen(x.Datos) is not { } im) return ($"Foto {x.N}: la imagen no es válida (JPEG, PNG o WebP de menos de 4 MB).", 400, Sin(), null);
                var sha = Convert.ToHexStringLower(SHA256.HashData(im.bytes)); var acc = x.Accion == "girar" ? "girada" : "reemplazada";
                ops.Add((x.N, acc, im.mime, sha, im.bytes, false));
                var nueva = new System.Text.Json.Nodes.JsonObject { ["n"] = x.N, ["mime"] = im.mime, ["sha256"] = sha, ["bytes"] = im.bytes.Length, ["cambiada_en_correccion"] = acc };
                if (entrada != null) lista[lista.IndexOf(entrada)] = nueva; else lista.Add(nueva);
                cambios.Add($"Foto {x.N}: {acc}");
            }
            if ((d.FotosNuevas?.Count ?? 0) > 3) return ("Se pueden agregar hasta 3 fotos por corrección.", 400, Sin(), null);
            var n0 = db.Q1<long?>("SELECT MAX(n) FROM (SELECT n FROM fotos_prueba WHERE prueba_id=@id UNION ALL SELECT n FROM fotos_prueba_original WHERE prueba_id=@id) x", new { id }) ?? 0;
            foreach (var x in d.FotosNuevas ?? [])
            {
                if (Imagen(x) is not { } im) return ("Una de las fotos nuevas no es válida (JPEG, PNG o WebP de menos de 4 MB).", 400, Sin(), null);
                var n = ++n0; var sha = Convert.ToHexStringLower(SHA256.HashData(im.bytes));
                ops.Add((n, "agregada", im.mime, sha, im.bytes, true));
                lista.Add(new System.Text.Json.Nodes.JsonObject { ["n"] = n, ["mime"] = im.mime, ["sha256"] = sha, ["bytes"] = im.bytes.Length, ["agregada_en_correccion"] = true });
                cambios.Add($"Foto {n}: agregada");
            }
            if (ops.Count > 0) ficha["fotos"] = lista.DeepClone();
            if (cambios.Count == 0) return ("No hay nada que corregir: los datos son iguales a los actuales.", 400, Sin(), null);
            var estado = (string?)p["estado"];
            void Aplicar(SqlConnection c, SqlTransaction tx, string cuenta, int rev, string motivo)
            {
                if (cambiaTag && Db.PruebaMasReciente(c, tx, tid!, inicio, [id]) is string f)
                    throw new InvalidOperationException($"No se puede pasar esta prueba al tag {tagNombre}: ese tag ya tiene una prueba más reciente (del {f[..10]}).");
                var ahora = Db.Ahora();
                c.Execute(@"UPDATE pruebas SET tid=@tid, tag_nombre=@tag, central=@cen, sensor_json=@sj, ficha_json=@fj, notas=@notas, rev=@rev WHERE id=@id",
                    new { tid, tag = tagNombre, cen = central, sj = sensor.ToJsonString(), fj = ficha.ToJsonString(), notas, rev, id }, tx);
                // Los datos del sensor de la prueba pasan al tag si es su prueba más reciente (historial: «correccion_prueba»).
                if ((cambiaTag || cambiaSensor) && tid != null && Db.PruebaMasReciente(c, tx, tid, inicio, [id]) == null)
                {
                    var sd = SensorDto.Desde(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(sensor.ToJsonString())!.ToDictionary(x => x.Key, x => (object?)x.Value));
                    if (sd.Validar() is string ev) throw new InvalidOperationException("Los datos del sensor de la prueba no son válidos para el tag: " + ev);
                    try { Db.GuardarSensorTag(c, tx, tid, sd, "correccion_prueba", motivo, cuenta, id); }
                    catch (ArgumentException x) { throw new InvalidOperationException(x.Message); }
                }
                foreach (var o in ops)
                {
                    if (!o.nueva)
                        c.Execute(@"INSERT INTO fotos_prueba_original (prueba_id, n, mime, sha256, bytes, datos, cambio, motivo, cuenta, guardada)
                            SELECT prueba_id, n, mime, sha256, bytes, datos, @a, @m, @u, @t FROM fotos_prueba WHERE prueba_id=@id AND n=@n", new { id, o.n, a = o.accion, m = motivo, u = cuenta, t = ahora }, tx);
                    if (o.datos == null) c.Execute("DELETE FROM fotos_prueba WHERE prueba_id=@id AND n=@n", new { id, o.n }, tx);
                    else if (o.nueva) c.Execute("INSERT INTO fotos_prueba (prueba_id, n, mime, sha256, bytes, datos) VALUES (@id,@n,@m,@s,@b,@d)", new { id, o.n, m = o.mime, s = o.sha, b = (long)o.datos.Length, d = o.datos }, tx);
                    else c.Execute("UPDATE fotos_prueba SET mime=@m, sha256=@s, bytes=@b, datos=@d WHERE prueba_id=@id AND n=@n", new { id, o.n, m = o.mime, s = o.sha, b = (long)o.datos.Length, d = o.datos }, tx);
                }
                c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,'prueba.corregida',@o,@d)",
                    new { a = ahora, c = cuenta, o = id, d = $"revisión {rev}{(estado == "aprobada" ? " (estaba aprobada)" : "")}: " + string.Join("; ", cambios) + " · motivo: " + motivo }, tx);
            }
            return (null, 200, cambios, Aplicar);
        }
        g.MapPost("/api/pruebas/{id}/corregir", (HttpContext ctx, string id, CorregirCpDto d) =>
        {
            var u = U(ctx); if (!u.Tecnico) return SoloTec();
            var motivo = (d.Motivo ?? "").Trim();
            if (motivo.Length < 5) return Err("Indique el motivo de la corrección (al menos 5 caracteres).");
            motivo = Corta(motivo, 1000);
            var est = db.Q1<string>("SELECT estado FROM pruebas WHERE id=@id", new { id });
            if (est == null) return Err("No existe esa prueba.", 404);
            if (est == "rechazada" && !u.Admin) return Err("Una prueba rechazada no se corrige: hay que repetirla.", 409);
            // Girar, reemplazar o quitar fotos que ya están: solo administradores (como en temperatura).
            if (d.CambiosFotos is { Count: > 0 } && !u.Admin) return SoloAdmin();
            if (db.Q1<long>("SELECT COUNT(*) FROM correcciones WHERE prueba_id=@id AND estado='pendiente'", new { id }) > 0)
                return Err("Esta prueba ya tiene una corrección esperando al ingeniero: espere a que la revise.", 409);
            var (error, status, cambios, aplicar) = PlanCorreccion(id, d);
            if (error != null) return Err(error, status);
            var pendiente = !u.Admin && est == "aprobada";
            var ahora = Db.Ahora(); var grupo = Guid.NewGuid().ToString("D"); int? rev = null;
            try
            {
                db.Transaccion((c, tx) =>
                {
                    if (!pendiente) { rev = c.ExecuteScalar<int>("SELECT ISNULL(rev,0) FROM pruebas WHERE id=@id", new { id }, tx) + 1; aplicar!(c, tx, u.Cuenta, rev.Value, motivo); }
                    c.Execute(@"INSERT INTO correcciones (grupo, prueba_id, rev, estado, objetivo_json, cambios_json, motivo, solicitante, solicitada)
                        VALUES (@g, @id, @rev, @e, @o, @cj, @m, @s, @t)", new { g = grupo, id, rev, e = pendiente ? "pendiente" : "aplicada",
                        o = JsonSerializer.Serialize(d), cj = JsonSerializer.Serialize(cambios), m = motivo, s = u.Cuenta, t = ahora }, tx);
                    if (pendiente)
                        c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,'prueba.correccion_solicitada',@o,@d)",
                            new { a = ahora, c = u.Cuenta, o = id, d = string.Join("; ", cambios) + " · motivo: " + motivo }, tx);
                });
            }
            catch (InvalidOperationException e) { return Err(e.Message, 409); }
            return Results.Json(new { grupo, estado = pendiente ? "pendiente" : "aplicada", rev, cambios });
        });
        // El ingeniero aprueba o rechaza una corrección pendiente; al aprobar se recalcula con los datos de hoy.
        g.MapPost("/api/correcciones/{grupo}/revisar", (HttpContext ctx, string grupo, RevisarDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            bool? aprobar = d.Decision switch { "aprobar" => true, "rechazar" => false, _ => null };
            if (aprobar == null) return Err("Decisión no válida (aprobar o rechazar).");
            var obs = (d.Observaciones ?? "").Trim(); if (obs.Length > 2000) obs = obs[..2000];
            if (aprobar == false && obs.Length < 3) return Err("Indique el motivo del rechazo en las observaciones.");
            var items = db.Q("SELECT id, prueba_id, objetivo_json, motivo FROM correcciones WHERE grupo=@g AND estado='pendiente'", new { g = grupo });
            if (items.Count == 0) return Err("No hay ninguna corrección pendiente con ese número (¿ya se revisó?).", 409);
            var planes = new List<(List<string> cambios, Action<SqlConnection, SqlTransaction, string, int, string> aplicar)>();
            if (aprobar == true)
                foreach (var i in items)
                {
                    var (error, status, cambios, aplicar) = PlanCorreccion((string)i["prueba_id"]!, JsonSerializer.Deserialize<CorregirCpDto>((string)i["objetivo_json"]!)!);
                    if (error != null) return Err("La corrección ya no se puede aplicar: " + error, 409);
                    planes.Add((cambios, aplicar!));
                }
            var ahora = Db.Ahora();
            try
            {
                db.Transaccion((c, tx) =>
                {
                    for (var k = 0; k < items.Count; k++)
                    {
                        var pid = (string)items[k]["prueba_id"]!;
                        int? rev = null;
                        if (aprobar == true) { rev = c.ExecuteScalar<int>("SELECT ISNULL(rev,0) FROM pruebas WHERE id=@id", new { id = pid }, tx) + 1; planes[k].aplicar(c, tx, u.Cuenta, rev.Value, (string)items[k]["motivo"]!); }
                        var n = c.Execute("UPDATE correcciones SET estado=@e, rev=@rev, cambios_json=COALESCE(@cj, cambios_json), revisor=@r, revisada=@t, observaciones=@o WHERE id=@id AND estado='pendiente'",
                            new { e = aprobar == true ? "aplicada" : "rechazada", rev, cj = aprobar == true ? JsonSerializer.Serialize(planes[k].cambios) : null, r = u.Cuenta, t = ahora, o = obs.Length > 0 ? obs : null, id = items[k]["id"] }, tx);
                        if (n == 0) throw new InvalidOperationException("La corrección cambió mientras se revisaba: vuelva a cargar la página.");
                        c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,@ac,@o,@d)",
                            new { a = ahora, c = u.Cuenta, ac = aprobar == true ? "prueba.correccion_aprobada" : "prueba.correccion_rechazada", o = pid, d = obs }, tx);
                    }
                });
            }
            catch (InvalidOperationException e) { return Err(e.Message, 409); }
            return Results.Json(new { n = items.Count });
        });
        g.MapGet("/api/correcciones", (bool? pendientes) =>
            Results.Json(db.Q(@"SELECT TOP 300 k.id, k.grupo, k.prueba_id, k.rev, k.estado, k.cambios_json, k.motivo, k.solicitante, us.nombre AS solicitante_nombre, k.solicitada,
                k.revisor, ur.nombre AS revisor_nombre, k.revisada, k.observaciones, p.tag_nombre, p.central, p.inicio AS prueba_inicio, p.estado AS prueba_estado
                FROM correcciones k JOIN pruebas p ON p.id=k.prueba_id LEFT JOIN usuarios us ON us.cuenta=k.solicitante LEFT JOIN usuarios ur ON ur.cuenta=k.revisor"
                + (pendientes == true ? " WHERE k.estado='pendiente'" : "") + " ORDER BY k.solicitada DESC")));
        g.MapPost("/api/pruebas/{id}/anular", (HttpContext ctx, string id, AnularDto d) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            var motivo = (d.Motivo ?? "").Trim();
            if (motivo.Length < 5) return Err("Indique el motivo de la anulación (al menos 5 caracteres).");
            var p = db.Q("SELECT estado, tag_nombre FROM pruebas WHERE id=@id", new { id }).FirstOrDefault();
            if (p == null) return Err("No existe esa prueba.", 404);
            var n = db.X("UPDATE pruebas SET estado_previo=estado, estado='anulada', anulada_por=@u, anulada_el=@t, motivo_anulacion=@m WHERE id=@id AND estado<>'anulada'",
                new { u = u.Cuenta, t = Db.Ahora(), m = Corta(motivo, 1000), id });
            if (n == 0) return Err("La prueba ya está anulada.", 409);
            db.Bitacora(u.Cuenta, "prueba.anulada", id, $"{p["tag_nombre"] ?? "sin tag"} · estaba {p["estado"]} · motivo: {motivo}");
            return Results.Json(db.Q(Db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
        });
        g.MapPost("/api/pruebas/{id}/restaurar", (HttpContext ctx, string id) =>
        {
            var u = U(ctx); if (!u.Admin) return SoloAdmin();
            var p = db.Q("SELECT estado_previo, motivo_anulacion FROM pruebas WHERE id=@id AND estado='anulada'", new { id }).FirstOrDefault();
            if (p == null) return Err("La prueba no existe o no está anulada.", 409);
            db.X("UPDATE pruebas SET estado=COALESCE(estado_previo,'recibida'), estado_previo=NULL, anulada_por=NULL, anulada_el=NULL, motivo_anulacion=NULL WHERE id=@id AND estado='anulada'", new { id });
            db.Bitacora(u.Cuenta, "prueba.restaurada", id, $"vuelve a {p["estado_previo"] ?? "recibida"} · se había anulado por: {p["motivo_anulacion"]}");
            return Results.Json(db.Q(Db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
        });

        g.MapGet("/api/bitacora", (HttpContext ctx, int? limite) => !U(ctx).Admin ? SoloAdmin()
            : Results.Json(db.Q("SELECT TOP (@n) b.*, u.nombre FROM bitacora b LEFT JOIN usuarios u ON u.cuenta=b.cuenta ORDER BY b.id DESC", new { n = Math.Clamp(limite ?? 300, 1, 2000) })));
    }

    static string Corta(string s, int max) => s.Length > max ? s[..max] : s;
    static JsonElement? Json(object? s) => s is string t && t.Length > 0 ? JsonSerializer.Deserialize<JsonElement>(t) : null;
    static string Cambios(Dictionary<string, object?> a, Dictionary<string, object?> b) =>
        string.Join("; ", a.Keys.Where(k => k is not ("modificado" or "modificado_por") && !Equals(a[k], b.GetValueOrDefault(k))).Select(k => $"{k}: {a[k] ?? "—"} → {b.GetValueOrDefault(k) ?? "—"}"));

    /* ======================= Configuración y datos que llegan ======================= */
    public sealed class Config
    {
        public string Autenticacion { get; set; } = "Windows";
        public string UsuarioDesarrollo { get; set; } = "";
        public string ConexionSql { get; set; } = "";
        public string DominioCorreo { get; set; } = "coopelesca.co.cr";
        public string GrupoPermitido { get; set; } = "";
        public List<string> Owners { get; set; } = new();
        public Dictionary<string, string> Nombres { get; set; } = new();
        public GestorTagsCfg GestorTags { get; set; } = new();
        public int AvisoDias { get; set; } = 30;
        public int IntervaloMeses { get; set; } = 12;   // 16-12-2026: la verificación de presión vence cada año, como la de temperatura
        public bool PermitirAprobarSimuladas { get; set; }
        public string NavegadorPdf { get; set; } = "";   // msedge.exe o chrome.exe para los informes PDF; vacío = se busca Edge y luego Chrome
        public string Respaldos { get; set; } = "datos/cp/respaldos";   // carpeta de los respaldos diarios (.json.gz); relativa a la carpeta de TRAZA
        public int RespaldosConservar { get; set; } = 30;
    }
    public sealed class GestorTagsCfg { public string Url { get; set; } = "http://localhost:5080"; public string Unidad { get; set; } = "bar"; public string BuscarPresostatos { get; set; } = "PRES"; public int SincronizarCadaMin { get; set; } = 1; }

    public sealed record Usuario(string Cuenta, string Nombre, string Rol)
    {
        public bool Admin => Rol is "owner" or "admin";
        public bool Tecnico => Admin || Rol == "tecnico";
    }
    public sealed record AlcanceDto(bool Aplica, string? Motivo);
    public sealed record PresostatoTagDto(bool? EsPresostato, bool? Transmisor = null);
    public sealed record PlantillaTagDto(long? PlantillaId, List<double>? Puntos = null);
    public sealed record SensorTagDto(SensorDto? Sensor, string? Motivo, string? Comentario);
    public sealed record RevisarDto(string? Decision, string? Observaciones);
    public sealed record ObservacionesDto(string? Observaciones);
    public sealed record AnularDto(string? Motivo);
    public sealed record TagRondaDto(string? Tid, string? Accion);
    public sealed record SensorCorrDto(string? Marca, string? Modelo, string? Serie);
    public sealed record FotoCambioDto(long N, string? Accion, string? Datos = null);
    // Corrección de una prueba de presión: solo lo que cambia (null = igual).
    public sealed record CorregirCpDto(string? Motivo, string? Tid, SensorCorrDto? Sensor, string? ObservacionesFicha, string? Notas, List<FotoCambioDto>? CambiosFotos, List<string>? FotosNuevas);
    static readonly string[] MimesFotoCorr = ["image/jpeg", "image/png", "image/webp"];

    static string? T(string? s, int max) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s; }
    static bool Fin(params double?[] v) => v.All(x => x is null || double.IsFinite(x.Value));
    // «NA», «N/A», «S/N», «-», «Genérico»…: el dato no existe (mismo criterio que el Gestor CT).
    static string? SinRelleno(string? s) => s == null || Regex.IsMatch(s.Trim(), @"^(N\.?\s*/?\s*A\.?\d*|S\s*/?\s*N|-+|—|gen[eé]rico|no\s+aplica|sin\s+(serie|marca|modelo))$", RegexOptions.IgnoreCase) ? null : s;

    /* Sí/no que llega como true/false o como 1/0 (los datos del tag se guardan como 1/0 y la pantalla los devuelve tal cual). 28-12-2026 */
    public sealed class SiNo : JsonConverter<bool>
    {
        public override bool Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType switch
        {
            JsonTokenType.True => true, JsonTokenType.False => false, JsonTokenType.Null => false,
            JsonTokenType.Number => r.GetDouble() != 0, JsonTokenType.String => r.GetString() is "1" or "true" or "si" or "sí", _ => throw new JsonException("Valor sí/no no válido."),
        };
        public override void Write(Utf8JsonWriter w, bool v, JsonSerializerOptions o) => w.WriteBooleanValue(v);
    }
    public sealed class SiNoN : JsonConverter<bool?>
    {
        public override bool HandleNull => true;
        public override bool? Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => r.TokenType == JsonTokenType.Null ? null : new SiNo().Read(ref r, typeof(bool), o);
        public override void Write(Utf8JsonWriter w, bool? v, JsonSerializerOptions o) { if (v == null) w.WriteNullValue(); else w.WriteBooleanValue(v.Value); }
    }
    public sealed class SensorDto
    {
        public string? Tipo { get; set; } public string? Marca { get; set; } public string? Modelo { get; set; } public string? Serie { get; set; }
        public double? RangoMin { get; set; } public double? RangoMax { get; set; } public string? Salida { get; set; }
        public double? ExactitudPct { get; set; } public double? ToleranciaPct { get; set; }
        [JsonConverter(typeof(SiNo))] public bool Ajustable { get; set; } [JsonConverter(typeof(SiNo))] public bool Hart { get; set; }
        public double? PuntoDisparo { get; set; } [JsonConverter(typeof(SiNoN))] public bool? Sube { get; set; } [JsonConverter(typeof(SiNoN))] public bool? NormalCerrado { get; set; }
        public double? ToleranciaDisparo { get; set; } public double? BandaMin { get; set; } public double? BandaMax { get; set; } public string? Notas { get; set; }
        // Rango de operación (10-12-2026): donde trabaja el sensor en el sistema. Solo se registra; la prueba usa el rango técnico (de placa).
        public double? OperacionMin { get; set; } public double? OperacionMax { get; set; }
        // ¿El 754 alimenta el lazo con 24 V? null = no se dijo (clientes viejos): al crear queda «sí», al editar se conserva.
        [JsonPropertyName("lazo_754"), JsonConverter(typeof(SiNoN))] public bool? Lazo754 { get; set; }
        public string? Validar()
        {
            Tipo = T(Tipo, 20)?.ToLowerInvariant(); Marca = SinRelleno(T(Marca, 100)); Modelo = SinRelleno(T(Modelo, 100)); Serie = SinRelleno(T(Serie, 100)); Notas = T(Notas, 1000);
            if (!Fin(RangoMin, RangoMax, ExactitudPct, ToleranciaPct, PuntoDisparo, ToleranciaDisparo, BandaMin, BandaMax, OperacionMin, OperacionMax)) return "Hay un valor numérico no válido (NaN o infinito).";
            if (OperacionMin != null && OperacionMax != null && OperacionMax <= OperacionMin) return "El rango de operación está invertido (el máximo debe ser mayor que el mínimo).";
            if (OperacionMin is < -1.1 || OperacionMax is > 1000) return "Rango de operación fuera de lo admitido (−1 a 1000 bar).";
            if (Tipo is not ("transmisor" or "presostato")) return "Tipo de sensor no válido (transmisor o presostato).";
            if (RangoMin != null && RangoMax != null && RangoMax <= RangoMin) return "El rango está invertido (el máximo debe ser mayor que el mínimo).";
            if (RangoMin is < -1.1 || RangoMax is > 1000) return "Rango fuera de lo admitido (−1 a 1000 bar).";
            foreach (var (v, n) in new[] { (ExactitudPct, "Exactitud"), (ToleranciaPct, "Tolerancia") })
                if (v is <= 0 or > 10) return $"{n}: debe estar entre 0 y 10 % del alcance.";
            if (Tipo == "transmisor")
            {
                if (RangoMin == null || RangoMax == null) return "El rango de placa (mínimo y máximo en bar) es obligatorio para un transmisor.";
                Salida = T(Salida, 40) ?? "4-20 mA";
                if (Salida != "4-20 mA") return "Por ahora solo se verifican transmisores 4-20 mA.";
                PuntoDisparo = ToleranciaDisparo = BandaMin = BandaMax = null; Sube = NormalCerrado = null;
            }
            else
            {
                Salida = "contacto";
                if (PuntoDisparo == null) return "El punto de disparo (bar) es obligatorio para un presostato.";
                Sube ??= true;
                if (ToleranciaDisparo is <= 0 or > 100) return "La tolerancia del disparo (bar) debe ser mayor que 0.";
                if (BandaMin is < 0 || BandaMax is < 0) return "La banda muerta no puede ser negativa.";
                if (BandaMin != null && BandaMax != null && BandaMax < BandaMin) return "La banda muerta está invertida.";
                if (RangoMin != null && RangoMax != null && (PuntoDisparo < RangoMin || PuntoDisparo > RangoMax)) return "El punto de disparo está fuera del rango ajustable del presostato.";
            }
            if (Hart) return "HART queda fuera de la versión 1.";
            return null;
        }
        /* Los datos del sensor con los nombres de las columnas (sin «sensor_»), como quedan en el tag, el historial y sensor_json. */
        public Dictionary<string, object?> ComoDiccionario() => new()
        {
            ["tipo"] = Tipo, ["marca"] = Marca, ["modelo"] = Modelo, ["serie"] = Serie, ["unidad"] = "bar", ["rango_min"] = RangoMin, ["rango_max"] = RangoMax,
            ["operacion_min"] = OperacionMin, ["operacion_max"] = OperacionMax, ["salida"] = Salida, ["exactitud_pct"] = ExactitudPct, ["tolerancia_pct"] = ToleranciaPct,
            ["ajustable"] = Ajustable ? 1L : 0L, ["hart"] = Hart ? 1L : 0L, ["lazo_754"] = Lazo754 == null ? null : Lazo754.Value ? 1L : 0L, ["punto_disparo"] = PuntoDisparo,
            ["sube"] = Sube == null ? null : Sube.Value ? 1L : 0L, ["normal_cerrado"] = NormalCerrado == null ? null : NormalCerrado.Value ? 1L : 0L,
            ["tolerancia_disparo"] = ToleranciaDisparo, ["banda_min"] = BandaMin, ["banda_max"] = BandaMax, ["notas"] = Notas,
        };
        /* Al revés: de una fila guardada (tag, historial o sensor_json) a SensorDto. */
        public static SensorDto Desde(IDictionary<string, object?> s)
        {
            object? V(string k) => s.TryGetValue(k, out var v) && v is not DBNull ? v is JsonElement j ? Je(j) : v : null;
            double? D(string k) => V(k) is { } v ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : null;
            bool? B(string k) => V(k) is { } v ? v is bool b ? b : Convert.ToInt64(v, CultureInfo.InvariantCulture) == 1 : null;
            return new SensorDto
            {
                Tipo = V("tipo") as string, Marca = V("marca") as string, Modelo = V("modelo") as string, Serie = V("serie") as string, RangoMin = D("rango_min"), RangoMax = D("rango_max"),
                OperacionMin = D("operacion_min"), OperacionMax = D("operacion_max"), Salida = V("salida") as string, ExactitudPct = D("exactitud_pct"), ToleranciaPct = D("tolerancia_pct"),
                Ajustable = B("ajustable") ?? false, Hart = B("hart") ?? false, Lazo754 = B("lazo_754"), PuntoDisparo = D("punto_disparo"), Sube = B("sube"), NormalCerrado = B("normal_cerrado"),
                ToleranciaDisparo = D("tolerancia_disparo"), BandaMin = D("banda_min"), BandaMax = D("banda_max"), Notas = V("notas") as string,
            };
        }
        static object? Je(JsonElement j) => j.ValueKind switch
        {
            JsonValueKind.String => j.GetString(), JsonValueKind.Number => j.GetDouble(), JsonValueKind.True => true, JsonValueKind.False => false, _ => null,
        };
    }
    public sealed class PlantillaDto
    {
        public string? Nombre { get; set; } public List<double>? Puntos { get; set; } public bool PorDefecto { get; set; } public bool Activo { get; set; } = true;
        public string? Validar()
        {
            Nombre = T(Nombre, 100);
            if (Nombre == null) return "Falta el nombre de la plantilla.";
            if (Puntos == null || Puntos.Count is < 2 or > 21) return "Una plantilla tiene de 2 a 21 puntos.";
            if (Puntos.Any(x => !double.IsFinite(x) || x < 0 || x > 1)) return "Cada punto es una fracción del rango, entre 0 y 1 (0,25 = 25 %).";
            Puntos = Puntos.Select(x => Math.Round(x, 4)).ToList();
            return null;
        }
    }
    public sealed class PatronDto
    {
        public static readonly string[] Tipos = ["calibrador", "modulo_presion", "bomba", "manometro", "otro"];
        public string? Tipo { get; set; } public string? Marca { get; set; } public string? Modelo { get; set; } public string? Serie { get; set; } public string? Descripcion { get; set; }
        public double? RangoMin { get; set; } public double? RangoMax { get; set; } public string? Unidad { get; set; } public string? Exactitud { get; set; }
        public string? Certificado { get; set; } public string? Laboratorio { get; set; } public string? FechaCal { get; set; } public string? Vence { get; set; }
        public bool Activo { get; set; } = true; public string? Notas { get; set; }
        public string? Validar()
        {
            Tipo = T(Tipo, 40)?.ToLowerInvariant(); Marca = T(Marca, 100); Modelo = T(Modelo, 100); Serie = T(Serie, 100); Descripcion = T(Descripcion, 400);
            Unidad = T(Unidad, 10); Exactitud = T(Exactitud, 200); Certificado = T(Certificado, 200); Laboratorio = T(Laboratorio, 200); Notas = T(Notas, 1000);
            FechaCal = T(FechaCal, 10); Vence = T(Vence, 10);
            if (Tipo == null || !Tipos.Contains(Tipo)) return "Tipo de patrón no válido (calibrador, modulo_presion, bomba, manometro u otro).";
            if (Serie == null) return "El número de serie del patrón es obligatorio.";
            if (!Fin(RangoMin, RangoMax)) return "Hay un valor numérico no válido (NaN o infinito).";
            if (RangoMin != null && RangoMax != null && RangoMax <= RangoMin) return "El rango está invertido.";
            DateOnly fc = default, fv = default;
            if (FechaCal != null && !DateOnly.TryParseExact(FechaCal, "yyyy-MM-dd", out fc)) return "Fecha de calibración no válida (AAAA-MM-DD).";
            if (Vence != null && !DateOnly.TryParseExact(Vence, "yyyy-MM-dd", out fv)) return "Fecha de vencimiento no válida (AAAA-MM-DD).";
            if (FechaCal != null && Vence != null && fv <= fc) return "El vencimiento debe ser posterior a la calibración.";
            if (Tipo is "calibrador" or "modulo_presion" && (Certificado == null || Vence == null)) return "Un calibrador o un módulo de presión necesita su certificado y la fecha de vencimiento.";
            return null;
        }
        public DynamicParameters Param(string t, string u) { var p = new DynamicParameters(this); p.Add("Ac", Activo ? 1 : 0); p.Add("t", t); p.Add("u", u); return p; }
    }

    /* Prueba que envía la Estación. Puntos de transmisor: presión aplicada (bar, del módulo del 754) y salida medida (mA).
       nominal_pct en % del rango (0–100); sentido «sube» o «baja» (si falta, se deduce del orden). El servidor calcula lo demás. */
    /* Aviso de descarte que manda la Estación (snake_case: tid, sensor_id, n_puntos, error_max_pct, ronda_id…). */
    public sealed class DescarteEnvio
    {
        public string? Id { get; set; } public string? Tid { get; set; } public string? Tag { get; set; } public string? Central { get; set; }
        public long? SensorId { get; set; } public string? Sensor { get; set; } public string? Estacion { get; set; }
        public string? Inicio { get; set; } public string? Fin { get; set; } public string? Descartada { get; set; }
        public string? Tipo { get; set; } public string? Fase { get; set; } public string? Resultado { get; set; } public bool Simulada { get; set; }
        public int? NPuntos { get; set; } public double? ErrorMaxPct { get; set; } public long? RondaId { get; set; }
        public string? Motivo { get; set; } public string? Origen { get; set; } public string? Hash { get; set; }
    }
    public sealed class PruebaEnvio
    {
        public string? Id { get; set; } public string? Tipo { get; set; } public string? Fase { get; set; }
        public long? SensorId { get; set; } public string? Tid { get; set; } public long? RondaId { get; set; }   // SensorId: ya no se usa (28-12-2026)
        public JsonElement? Sensor { get; set; }   // datos del sensor con que se hizo la prueba (28-12-2026); sin ellos, los del tag
        public string? Inicio { get; set; } public string? Fin { get; set; } public bool Simulada { get; set; }
        public string? Estacion { get; set; } public string? VersionEstacion { get; set; }
        public JsonElement? Equipo { get; set; } public JsonElement? Config { get; set; } public JsonElement? Resultado754 { get; set; }
        public List<long>? Patrones { get; set; }
        public FichaEnvio? Ficha { get; set; }
        public List<PuntoEnvio> Puntos { get; set; } = new();
        public PresostatoEnvio? Presostato { get; set; }
        public string? Notas { get; set; }
        /* Fuera de ronda (fase 3): el técnico prueba un tag que no está en una ronda de ese día; el motivo es obligatorio. */
        public bool FueraRonda { get; set; } public string? MotivoFueraRonda { get; set; }
        /* Fase 3 (28-12-2026): prueba libre hecha en la Estación y asociada después a este tag. Sus datos del sensor pasan al tag. */
        public PruebaLibreEnvio? PruebaLibre { get; set; }
    }
    public sealed class PruebaLibreEnvio { public string? Numero { get; set; } public string? Descripcion { get; set; } public string? Asociada { get; set; } }
    public sealed class PuntoEnvio { public int N { get; set; } public string? Sentido { get; set; } public double? NominalPct { get; set; } public double? Presion { get; set; } public double? Salida { get; set; } }
    public sealed class PresostatoEnvio { public double? Disparo { get; set; } public double? Reposicion { get; set; } }
    public sealed class FichaEnvio { public string? Observaciones { get; set; } public List<FotoEnvio> Fotos { get; set; } = new(); }
    public sealed class FotoEnvio { public int N { get; set; } public string? Mime { get; set; } public string? Sha256 { get; set; } public long Bytes { get; set; } public string? Datos { get; set; } }

    /* ======================= Base de datos ======================= */
    public sealed class Db(string cs)
    {
        public static int VenceMeses = 12, AvisoVence = 30;
        readonly object wlock = new();
        public string Conexion => cs;
        SqlConnection Open() { var c = new SqlConnection(cs); c.Open(); return c; }

        public List<Dictionary<string, object?>> Q(string sql, object? p = null) { using var c = Open(); return c.Query(sql, p).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToList(); }
        public T? Q1<T>(string sql, object? p = null) { using var c = Open(); return c.ExecuteScalar<T>(sql, p); }
        public int X(string sql, object? p = null) { lock (wlock) { using var c = Open(); return c.Execute(sql, p); } }
        public void Transaccion(Action<SqlConnection, SqlTransaction> f) { lock (wlock) { using var c = Open(); using var t = c.BeginTransaction(); f(c, t); t.Commit(); } }
        public long Insertar(string sql, object? p) { lock (wlock) { using var c = Open(); return c.ExecuteScalar<long>(sql + "; SELECT CAST(SCOPE_IDENTITY() AS bigint);", p); } }
        public void Bitacora(string cuenta, string accion, string? objeto, string? detalle)
        {
            X("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,@ac,@o,@d)", new { a = Ahora(), c = cuenta, ac = accion, o = objeto, d = detalle });
            DocumentosRonda.AvisarCambio(accion);   // pruebas, fotos y rondas: los documentos de la ronda se ponen al día (SharePoint y servidor)
        }
        public static string Ahora() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        public static string CuentaCorta(string cuenta) { var c = (cuenta ?? "").Trim(); var i = c.LastIndexOf('\\'); if (i >= 0) c = c[(i + 1)..]; i = c.IndexOf('@'); if (i >= 0) c = c[..i]; return c.ToLowerInvariant(); }
        static string? Utc(string? s) => s != null && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) : null;
        // Fecha de la prueba (guardada en UTC) en hora local, para los mensajes al técnico.
        static string Local(string utc) => DateTime.TryParse(utc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) : utc;
        static double? Finito(double? d) => d is double x && double.IsFinite(x) ? x : null;

        /* ---- Usuarios: copia local (nombre y última entrada); el rol lo decide la lista central de TRAZA ---- */
        public Usuario Usuario(string cuentaWin, Config cfg, string? rolCentral)
        {
            var cuenta = CuentaCorta(cuentaWin);
            var rol = cfg.Owners.Any(o => CuentaCorta(o) == cuenta) ? "owner" : rolCentral ?? "sin_acceso";
            cfg.Nombres.TryGetValue(cuenta, out var nombreCfg);
            lock (wlock)
            {
                using var c = Open();
                c.Execute(@"UPDATE usuarios SET ultima=@t, rol=@r, nombre=COALESCE(@nc, nombre) WHERE cuenta=@c;
                    INSERT INTO usuarios (cuenta, nombre, correo, rol, creado, ultima) SELECT @c, COALESCE(@nc, @c), @e, @r, @t, @t WHERE NOT EXISTS (SELECT 1 FROM usuarios WHERE cuenta=@c)",
                    new { c = cuenta, nc = nombreCfg, e = cuenta + "@" + cfg.DominioCorreo, r = rol, t = Ahora() });
                var nombre = c.ExecuteScalar<string?>("SELECT nombre FROM usuarios WHERE cuenta=@c", new { c = cuenta });
                return new Usuario(cuenta, nombre ?? cuenta, rol);
            }
        }

        /* ---- Tags con los datos de su sensor, su última prueba y su estado ---- */
        // Datos del sensor del tag (28-12-2026): todas las columnas sensor_* (SensorDeTag las lee de la fila).
        static string ColsSensor => string.Join(", ", CamposSensor.Select(k => "t.sensor_" + k).Concat(["t.sensor_desde", "t.sensor_modificado", "t.sensor_modificado_por"]));
        static string SqlTags => @"SELECT t.tid, t.tag, t.nombre_propuesto, t.central, t.unidad_gen, t.descripcion, t.unidad, t.min_eu, t.max_eu, t.clase, t.clase_manual, t.es_presostato,
              t.baja, t.en_fuente, t.aplica, t.motivo_no_aplica, t.plantilla_id, pl.nombre AS plantilla, t.puntos_json, t.sincronizado,
              CASE WHEN t.sensor_tipo IS NULL THEN 0 ELSE 1 END AS con_sensor, " + ColsSensor + @",
              t.sensor_rango_min AS rango_min, t.sensor_rango_max AS rango_max, t.sensor_exactitud_pct AS exactitud_pct, t.sensor_tolerancia_pct AS tolerancia_pct, t.sensor_ajustable AS ajustable, t.sensor_punto_disparo AS punto_disparo,
              p.id AS ultima_prueba, p.inicio AS ultima_inicio, p.resultado AS ultima_resultado, p.estado AS ultima_estado
            FROM tags t LEFT JOIN plantillas pl ON pl.id=t.plantilla_id
            OUTER APPLY (SELECT TOP 1 x.id, x.inicio, x.resultado, x.estado FROM pruebas x WHERE x.tid=t.tid AND x.simulada=0 AND x.estado NOT IN ('rechazada','anulada') ORDER BY x.inicio DESC) p";
        public List<Dictionary<string, object?>> TagsEstado(string? central, string? tid)
        {
            var w = new List<string>();
            if (central != null) w.Add("t.central=@central");
            if (tid != null) w.Add("t.tid=@tid");
            var r = Q(SqlTags + (w.Count > 0 ? " WHERE " + string.Join(" AND ", w) : "") + " ORDER BY t.central, t.tag", new { central, tid });
            var hoy = DateTime.Today;
            foreach (var t in r)
            {
                var e = Estado(t);
                // Vencimiento (16-12-2026): la última prueba aprobada vale un año (VenceMeses). Si cumple y ya venció o está por vencer, el estado lo dice.
                if ((string?)t["ultima_estado"] == "aprobada" && t["ultima_inicio"] is string ui
                    && DateTime.TryParse(ui, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var du))
                {
                    var v = du.ToLocalTime().Date.AddMonths(VenceMeses); var faltan = (int)(v - hoy).TotalDays;
                    t["vence"] = v.ToString("yyyy-MM-dd"); t["dias_para_vencer"] = faltan;
                    if (e == "cumple") e = faltan < 0 ? "vencido" : faltan <= AvisoVence ? "por_vencer" : "cumple";
                }
                else { t["vence"] = null; t["dias_para_vencer"] = null; }
                t["estado_cp"] = e;
            }
            return r;
        }
        /* no_aplica · por_mapear / no_presostato (candidatos) · sin_sensor · sin_rango / sin_disparo · sin_prueba · por_aprobar · cumple · no_cumple · sin_veredicto */
        static string Estado(Dictionary<string, object?> t)
        {
            if ((long)t["aplica"]! == 0) return "no_aplica";
            if ((string?)t["clase"] == "candidato" && t["es_presostato"] is not long) return "por_mapear";
            if ((string?)t["clase"] == "candidato" && (long)t["es_presostato"]! == 0) return "no_presostato";
            if (Convert.ToInt64(t["con_sensor"] ?? 0) == 0) return "sin_sensor";
            if ((string?)t["sensor_tipo"] == "transmisor" && (t["rango_min"] == null || t["rango_max"] == null)) return "sin_rango";
            if ((string?)t["sensor_tipo"] == "presostato" && t["punto_disparo"] == null) return "sin_disparo";
            if (t["ultima_prueba"] == null) return "sin_prueba";
            if ((string?)t["ultima_estado"] == "recibida") return "por_aprobar";
            return (string?)t["ultima_resultado"] ?? "sin_veredicto";
        }

        /* ---- Configuración de la prueba para la Estación ---- */
        public Dictionary<string, object?>? Configuracion(string tid)
        {
            var t = TagsEstado(null, tid).FirstOrDefault();
            if (t == null) return null;
            var faltan = new List<string>();
            if ((long)t["aplica"]! == 0) faltan.Add("El tag está marcado como «no se verifica»: " + t["motivo_no_aplica"]);
            if ((string?)t["clase"] == "candidato" && !(t["es_presostato"] is long v && v == 1)) faltan.Add("El tag no está confirmado como presostato.");
            var s = SensorDeTag(t);
            if (s == null) faltan.Add("El tag no tiene los datos del sensor: regístrelos en el tag.");
            var pl = t["puntos_json"] is string pm
                ? new Dictionary<string, object?> { ["id"] = null, ["nombre"] = "Puntos manuales", ["puntos"] = JsonSerializer.Deserialize<double[]>(pm) }
                : Plantillas().FirstOrDefault(p => t["plantilla_id"] is long pid ? (long)p["id"]! == pid : (long)p["por_defecto"]! == 1);
            object? presostato = null; double? tol = null;
            if (s != null && (string)s["tipo"]! == "transmisor")
            {
                if (s["rango_min"] == null || s["rango_max"] == null) faltan.Add("El sensor no tiene el rango de placa.");
                tol = (double?)s["tolerancia_pct"] ?? (double?)s["exactitud_pct"];
                if (tol == null) faltan.Add("El sensor no tiene tolerancia ni exactitud: la prueba quedaría sin veredicto.");
            }
            else if (s != null)
            {
                if (s["punto_disparo"] == null) faltan.Add("El presostato no tiene punto de disparo.");
                presostato = new Dictionary<string, object?>
                {
                    ["punto_disparo"] = s["punto_disparo"], ["sube"] = s["sube"] is long su ? su == 1 : null, ["normal_cerrado"] = s["normal_cerrado"] is long nc ? nc == 1 : null,
                    ["tolerancia"] = s["tolerancia_disparo"], ["banda_min"] = s["banda_min"], ["banda_max"] = s["banda_max"],
                };
            }
            return new Dictionary<string, object?>
            {
                ["version"] = 1, ["tid"] = t["tid"], ["tag"] = t["tag"], ["nombre_propuesto"] = t["nombre_propuesto"], ["central"] = t["central"], ["unidad_gen"] = t["unidad_gen"],
                ["descripcion"] = t["descripcion"], ["tipo"] = s?["tipo"] ?? ((string?)t["clase"] == "transmisor" ? "transmisor" : "presostato"),
                ["sensor"] = s == null ? null : new Dictionary<string, object?>
                {
                    ["marca"] = s["marca"], ["modelo"] = s["modelo"], ["serie"] = s["serie"], ["unidad"] = s["unidad"], ["rango_min"] = s["rango_min"], ["rango_max"] = s["rango_max"], ["operacion_min"] = s["operacion_min"], ["operacion_max"] = s["operacion_max"], ["lazo_754"] = s["lazo_754"] is not long lz || lz == 1,
                    ["salida"] = s["salida"], ["exactitud_pct"] = s["exactitud_pct"], ["tolerancia_pct"] = s["tolerancia_pct"], ["ajustable"] = s["ajustable"] is long aj && aj == 1,
                },
                ["tolerancia_pct"] = tol, ["fases"] = s != null && s["ajustable"] is long aj2 && aj2 == 1 ? new[] { "as_found", "as_left" } : new[] { "verificacion" },
                ["plantilla"] = pl == null ? null : new Dictionary<string, object?> { ["id"] = pl["id"], ["nombre"] = pl["nombre"], ["puntos"] = pl["puntos"] },
                ["presostato"] = presostato, ["listo"] = faltan.Count == 0, ["faltan"] = faltan,
            };
        }

        /* ---- Datos del sensor en el tag (28-12-2026, docs\PLAN_SENSORES_EN_TAG.md; igual que Gestor CT) ----
           Ya no hay catálogo de sensores ni instalaciones: el tag guarda los datos de su sensor (sensor_*) y cada cambio queda en
           tag_sensor_historial. La misma marca y serie no puede figurar en dos tags. */
        public static readonly string[] CamposSensor = ["tipo", "marca", "modelo", "serie", "unidad", "rango_min", "rango_max", "operacion_min", "operacion_max",
            "salida", "exactitud_pct", "tolerancia_pct", "ajustable", "hart", "lazo_754", "punto_disparo", "sube", "normal_cerrado", "tolerancia_disparo", "banda_min", "banda_max", "notas"];
        public static readonly string[] MotivosSensor = ["alta", "correccion", "reemplazo", "otro", "prueba_libre", "correccion_prueba"];
        public static Dictionary<string, object?>? SensorDeTag(IDictionary<string, object?> t)
        {
            object? V(string k) => t.TryGetValue(k, out var v) && v is not DBNull ? v : null;
            if (V("sensor_tipo") == null) return null;
            var s = CamposSensor.ToDictionary(k => k, k => V("sensor_" + k));
            s["desde"] = V("sensor_desde"); s["modificado"] = V("sensor_modificado"); s["modificado_por"] = V("sensor_modificado_por");
            return s;
        }
        public Dictionary<string, object?>? SensorDelTag(string tid) =>
            Q("SELECT * FROM tags WHERE tid=@t", new { t = tid }).FirstOrDefault() is { } t ? SensorDeTag(t) : null;
        /* Guarda los datos del sensor de un tag (dentro de una transacción) y deja el cambio en el historial. Sin cambios, no hace nada.
           Lanza ArgumentException con un mensaje para el usuario. */
        public static bool GuardarSensorTag(SqlConnection c, SqlTransaction tx, string tid, SensorDto d, string motivo, string? comentario, string por, string? pruebaId = null)
        {
            var t = c.Query("SELECT * FROM tags WHERE tid=@t", new { t = tid }, tx).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).FirstOrDefault()
                ?? throw new ArgumentException("No existe ese tag.");
            var esperado = (string?)t["clase"] == "transmisor" ? "transmisor" : t["es_presostato"] is long v && v == 1 ? "presostato" : null;
            if (esperado == null) throw new ArgumentException("Este tag todavía no está confirmado como presostato: márquelo primero en «Presostatos».");
            if (d.Tipo != esperado) throw new ArgumentException($"El tag espera un {esperado} y los datos son de un {d.Tipo}.");
            var antes = SensorDeTag(t);
            // lazo_754 sin decir (clientes viejos): se conserva el que había; si no había, «sí».
            d.Lazo754 ??= antes?["lazo_754"] is long lz ? lz == 1 : true;
            var nuevo = d.ComoDiccionario();
            if (antes != null && CamposSensor.All(k => Igual(antes[k], nuevo[k]))) return false;
            if (antes == null) motivo = motivo == "prueba_libre" ? motivo : "alta";
            else if (!MotivosSensor.Contains(motivo) || motivo == "alta") throw new ArgumentException("Indique el motivo del cambio (corrección de un dato, se reemplazó el sensor u otro).");
            comentario = string.IsNullOrWhiteSpace(comentario) ? null : comentario.Trim()[..Math.Min(1000, comentario.Trim().Length)];
            if (motivo == "otro" && comentario == null) throw new ArgumentException("Explique el motivo del cambio.");
            if (d.Serie != null && c.QueryFirstOrDefault<string?>(@"SELECT tag FROM tags WHERE tid<>@t AND sensor_serie=@s
                    AND (sensor_marca=@m OR (sensor_marca IS NULL AND @m IS NULL))", new { t = tid, s = d.Serie, m = d.Marca }, tx) is string otro)
                throw new ArgumentException($"Ese sensor ({d.Marca ?? "sin marca"}, serie {d.Serie}) figura en el tag {otro}: actualice primero ese tag.");
            var ahora = Ahora();
            var p = new DynamicParameters();
            foreach (var k in CamposSensor) p.Add(k, nuevo[k]);
            p.Add("tid", tid); p.Add("ahora", ahora); p.Add("por", por);
            p.Add("nuevo_desde", antes == null || motivo is "reemplazo" or "prueba_libre" ? 1 : 0);
            c.Execute("UPDATE tags SET " + string.Join(", ", CamposSensor.Select(k => $"sensor_{k}=@{k}")) +
                ", sensor_desde=CASE WHEN @nuevo_desde=1 THEN @ahora ELSE sensor_desde END, sensor_modificado=@ahora, sensor_modificado_por=@por WHERE tid=@tid", p, tx);
            c.Execute(@"INSERT INTO tag_sensor_historial (tid, fecha, por, motivo, comentario, antes_json, despues_json, prueba_id)
                VALUES (@tid,@f,@por,@m,@com,@a,@d,@pid)", new { tid, f = ahora, por, m = motivo, com = comentario,
                a = antes == null ? null : JsonSerializer.Serialize(CamposSensor.ToDictionary(k => k, k => antes[k])), d = JsonSerializer.Serialize(nuevo), pid = pruebaId }, tx);
            c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,'tag.sensor',@o,@d)",
                new { a = ahora, c = por, o = tid, d = motivo + (comentario != null ? " · " + comentario : "") }, tx);
            return true;
        }
        static bool Igual(object? a, object? b) => string.Equals(a == null ? null : Convert.ToString(a, CultureInfo.InvariantCulture),
            b == null ? null : Convert.ToString(b, CultureInfo.InvariantCulture), StringComparison.Ordinal);
        public List<Dictionary<string, object?>> HistorialSensor(string tid) =>
            Q("SELECT h.id, h.fecha, h.por, u.nombre AS por_nombre, h.motivo, h.comentario, h.antes_json, h.despues_json, h.prueba_id FROM tag_sensor_historial h LEFT JOIN usuarios u ON u.cuenta=h.por WHERE h.tid=@t ORDER BY h.fecha DESC, h.id DESC", new { t = tid });
        /* ¿Tiene el tag una prueba real (no anulada, no simulada) más reciente que esa fecha? Devuelve su fecha (regla de la corrección de tag). */
        /* Fase 3 (28-12-2026): consulta de la Estación antes de asociar una prueba libre a un tag (prueba más reciente, ronda del día,
           tipo que espera el tag y si la marca y serie ya figuran en otro tag). */
        public Dictionary<string, object?>? ConsultaAsociar(string tid, string inicioUtc, string? marca, string? serie)
        {
            var t = Q("SELECT tid, tag, central, descripcion, clase, es_presostato, aplica FROM tags WHERE tid=@t", new { t = tid }).FirstOrDefault();
            if (t == null) return null;
            using var c = Open();
            var reciente = PruebaMasReciente(c, null, tid, inicioUtc, []);
            var ronda = RondaPara((string?)t["central"], tid, inicioUtc);
            serie = string.IsNullOrWhiteSpace(serie) ? null : serie.Trim(); marca = string.IsNullOrWhiteSpace(marca) ? null : marca.Trim();
            var conflicto = serie == null ? null : c.QueryFirstOrDefault<string?>(@"SELECT tag FROM tags WHERE tid<>@t AND sensor_serie=@s
                AND (sensor_marca=@m OR (sensor_marca IS NULL AND @m IS NULL))", new { t = tid, s = serie, m = marca });
            var espera = (string?)t["clase"] == "transmisor" ? "transmisor" : t["es_presostato"] is long v && v == 1 ? "presostato" : null;
            return new Dictionary<string, object?>
            {
                ["tid"] = t["tid"], ["tag"] = t["tag"], ["central"] = t["central"], ["descripcion"] = t["descripcion"], ["aplica"] = t["aplica"], ["espera"] = espera,
                ["mas_reciente"] = reciente, ["en_ronda"] = ronda != null,
                ["ronda"] = ronda == null ? null : Q("SELECT id, nombre, central, unidad_gen FROM rondas WHERE id=@r", new { r = ronda }).FirstOrDefault(),
                ["pide_motivo"] = ronda == null, ["conflicto"] = conflicto,
            };
        }
        public static string? PruebaMasReciente(SqlConnection c, SqlTransaction? tx, string tid, string inicio, IEnumerable<string> excluir) =>
            c.QueryFirstOrDefault<string?>("SELECT TOP 1 inicio FROM pruebas WHERE tid=@t AND estado<>'anulada' AND simulada=0 AND inicio>@i AND id NOT IN @x ORDER BY inicio DESC",
                new { t = tid, i = inicio, x = excluir.DefaultIfEmpty("").ToList() }, tx);

        /* ---- Plantillas ---- */
        public List<Dictionary<string, object?>> Plantillas()
        {
            var r = Q("SELECT p.*, (SELECT COUNT(*) FROM tags t WHERE t.plantilla_id=p.id) AS tags FROM plantillas p ORDER BY p.por_defecto DESC, p.activo DESC, p.nombre");
            foreach (var p in r) p["puntos"] = JsonSerializer.Deserialize<double[]>((string)p["puntos_json"]!);
            return r;
        }
        public void PorDefecto(long id) => X("UPDATE plantillas SET por_defecto = CASE WHEN id=@id THEN 1 ELSE 0 END, activo = CASE WHEN id=@id THEN 1 ELSE activo END", new { id });

        /* ---- Pruebas ---- */
        public const string SqlPruebas = @"SELECT p.id, p.tipo, p.fase, p.tid, p.tag_nombre, p.central, p.ronda_id, rd.nombre AS ronda_nombre, p.ronda_auto, p.fuera_ronda, p.motivo_fuera_ronda, p.tecnico, ut.nombre AS tecnico_nombre, p.estacion,
              p.version_estacion, p.inicio, p.fin, p.simulada, p.resultado, p.error_max_pct, p.histeresis_max_pct, p.n_puntos, p.hash, p.bytes, p.recibida, p.estado,
              p.revisor, ur.nombre AS revisor_nombre, p.revisada, p.observaciones, p.rev, p.estado_previo, p.anulada_por, p.anulada_el, p.motivo_anulacion, (SELECT COUNT(*) FROM correcciones k WHERE k.prueba_id=p.id AND k.estado='pendiente') AS correccion_pendiente, JSON_VALUE(p.sensor_json, '$.marca') AS sensor_marca, JSON_VALUE(p.sensor_json, '$.modelo') AS sensor_modelo, JSON_VALUE(p.sensor_json, '$.serie') AS sensor_serie, (SELECT tg.unidad_gen FROM tags tg WHERE tg.tid=p.tid) AS tag_unidad
            FROM pruebas p LEFT JOIN usuarios ut ON ut.cuenta=p.tecnico LEFT JOIN usuarios ur ON ur.cuenta=p.revisor
              LEFT JOIN rondas rd ON rd.id=p.ronda_id";
        public Dictionary<string, object?> Acuse(string id, bool repetido)
        {
            var p = Q("SELECT id, hash, bytes, n_puntos, recibida, estado, resultado FROM pruebas WHERE id=@id", new { id }).First();
            p["repetido"] = repetido; return p;
        }
        static readonly string[] MimesFoto = ["image/jpeg", "image/png", "image/webp"];

        public (string? error, int status, bool repetido) GuardarPrueba(PruebaEnvio p, byte[] crudo, string hash, Usuario u, Config cfg)
        {
            if (!Guid.TryParse(p.Id, out var gid)) return ("El id de la prueba debe ser un GUID.", 400, false);
            p.Id = gid.ToString("D");
            var previo = Q1<string>("SELECT hash FROM pruebas WHERE id=@id", new { id = p.Id });
            if (previo != null) return previo == hash ? (null, 200, true) : ("Ya existe una prueba con ese id y otro contenido.", 409, false);
            if (p.Tipo is not ("transmisor" or "presostato")) return ("Tipo de prueba no válido (transmisor o presostato).", 400, false);
            p.Fase = string.IsNullOrWhiteSpace(p.Fase) ? "verificacion" : p.Fase.Trim();
            if (p.Fase is not ("verificacion" or "as_found" or "as_left")) return ("Fase no válida (verificacion, as_found o as_left).", 400, false);
            if (Utc(p.Inicio) is not string inicio) return ("Falta la fecha de inicio.", 400, false);
            // 28-12-2026 (datos del sensor en el tag): toda prueba llega con tag (la prueba libre se asocia en la Estación antes de
            // enviarse). El sensor de la prueba es el que manda la Estación (los datos con que se hizo) o, si no lo manda, el del tag.
            if (string.IsNullOrWhiteSpace(p.Tid)) return ("La prueba no tiene tag: asóciela a un tag en la Estación antes de enviarla.", 400, false);
            var filaTag = Q("SELECT * FROM tags WHERE tid=@t", new { t = p.Tid }).FirstOrDefault();
            if (filaTag == null) return ("El tag de la prueba no existe.", 400, false);
            SensorDto? sd;
            if (p.Sensor is { ValueKind: JsonValueKind.Object } js)
                sd = SensorDto.Desde(js.EnumerateObject().ToDictionary(x => x.Name, x => (object?)x.Value));
            else sd = SensorDeTag(filaTag) is { } st ? SensorDto.Desde(st) : null;
            if (sd == null) return ("El tag no tiene los datos del sensor: regístrelos en el tag antes de enviar la prueba.", 400, false);
            if (sd.Validar() is string es) return ("Datos del sensor de la prueba: " + es, 400, false);
            sd.Lazo754 ??= true;
            var s = sd.ComoDiccionario();
            if ((string)s["tipo"]! != p.Tipo) return ($"El sensor es un {s["tipo"]} y la prueba es de {p.Tipo}.", 400, false);
            if (p.Fase != "verificacion" && (long)s["ajustable"]! == 0) return ("As-found y as-left son solo para sensores ajustables: este sensor solo se verifica.", 400, false);
            Dictionary<string, object?>? tag = new() { ["tid"] = filaTag["tid"], ["tag"] = filaTag["tag"], ["central"] = filaTag["central"] };
            // Ronda: la que eligió el técnico (debe existir, ser de la central del tag e incluirlo) o, si no eligió, la del calendario para ese día.
            // Regla «fuera de ronda» (fase 3): si el tag no cae en ninguna ronda ese día, la prueba real se acepta solo con motivo.
            long? ronda; long rondaAuto;
            var motivoFuera = T(p.MotivoFueraRonda, 1000);
            if (p.FueraRonda)
            {
                if (p.RondaId != null) return ("Una prueba no puede tener ronda y estar fuera de ronda a la vez.", 400, false);
                if ((motivoFuera ?? "").Length < 3) return ("Indique el motivo de la prueba fuera de ronda.", 400, false);
                ronda = null; rondaAuto = 0;
            }
            else if (p.RondaId is long rid)
            {
                var r = Q("SELECT id, central FROM rondas WHERE id=@rid", new { rid }).FirstOrDefault();
                if (r == null) return ("La ronda de la prueba no existe en el calendario.", 400, false);
                if (tag != null && !Equals(r["central"], tag["central"])) return ("La ronda de la prueba es de otra central.", 400, false);
                if (tag != null && Q1<long>($"SELECT COUNT(*) FROM rondas r WHERE r.id=@rid AND {RondaIncluyeTag}", new { rid, t = tag["tid"] }) == 0)
                    return ("El tag no forma parte de esa ronda (otra unidad, o no está en la lista de la ronda puntual).", 400, false);
                ronda = rid; rondaAuto = 0;
            }
            else
            {
                ronda = RondaPara((string?)tag?["central"], (string?)tag?["tid"], inicio); rondaAuto = 1;
                if (ronda == null && tag != null && !p.Simulada)
                    return ("El tag no está en ninguna ronda para el día de la prueba: envíela como «fuera de ronda», con el motivo.", 400, false);
            }
            if (!p.FueraRonda) motivoFuera = null;
            if (p.Puntos.Count > 200) return ("Demasiados puntos (máx. 200).", 400, false);
            if (p.Puntos.Select(x => x.N).Distinct().Count() != p.Puntos.Count) return ("Hay puntos con el mismo número.", 400, false);
            if (p.Puntos.Any(x => !Fin(x.NominalPct, x.Presion, x.Salida))) return ("Hay un valor no válido (NaN o infinito) en los puntos.", 400, false);
            // Patrones usados: deben existir y, salvo en pruebas simuladas, estar vigentes el día de la prueba.
            var patrones = (p.Patrones ?? []).Distinct().ToList();
            var filasPat = patrones.Count == 0 ? [] : Q("SELECT id, tipo, marca, modelo, serie, certificado, vence FROM patrones WHERE id IN @ids", new { ids = patrones });
            if (filasPat.Count != patrones.Count) return ("Uno de los patrones de la prueba no existe en el servidor.", 400, false);
            var dia = inicio[..10];
            if (!p.Simulada && filasPat.FirstOrDefault(x => x["vence"] is string v && string.CompareOrdinal(v, dia) < 0) is { } venc)
                return ($"El patrón {venc["tipo"]} {venc["serie"]} estaba vencido el día de la prueba ({venc["vence"]}).", 400, false);
            // Ficha: observaciones y fotos íntegras (huella por foto).
            var fotos = new List<(int n, string mime, string sha, byte[] datos)>();
            foreach (var x in p.Ficha?.Fotos ?? [])
            {
                if (fotos.Count >= 6) return ("Máximo 6 fotos por prueba.", 400, false);
                if (!MimesFoto.Contains(x.Mime)) return ($"Foto {x.N}: formato no permitido ({x.Mime}).", 400, false);
                byte[] d; try { d = Convert.FromBase64String(x.Datos ?? ""); } catch (FormatException) { return ($"Foto {x.N}: datos no válidos.", 400, false); }
                if (d.Length == 0 || d.Length > 4_000_000) return ($"Foto {x.N}: tamaño no válido ({d.Length} bytes; máx. 4 MB).", 400, false);
                var h = Convert.ToHexStringLower(SHA256.HashData(d));
                if (!string.Equals(h, x.Sha256, StringComparison.OrdinalIgnoreCase)) return ($"Foto {x.N}: la huella no coincide (foto dañada en el envío).", 400, false);
                if (fotos.Any(y => y.n == x.N)) return ($"Foto {x.N} repetida.", 400, false);
                fotos.Add((x.N, x.Mime!, h, d));
            }
            var obs = (p.Ficha?.Observaciones ?? "").Trim();
            var fichaJson = p.Ficha == null ? null : JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["observaciones"] = obs.Length > 2000 ? obs[..2000] : obs,
                ["fotos"] = fotos.Select(y => new Dictionary<string, object> { ["n"] = y.n, ["mime"] = y.mime, ["sha256"] = y.sha, ["bytes"] = y.datos.Length }).ToList(),
            });

            // Cálculo del servidor con los datos de placa del sensor (los de este momento; quedan copiados en sensor_json).
            var calc = p.Tipo == "transmisor" ? Calculo.Transmisor(p.Puntos, (double?)s["rango_min"], (double?)s["rango_max"], (double?)s["tolerancia_pct"] ?? (double?)s["exactitud_pct"])
                                              : Calculo.Presostato(p.Presostato, s);
            if (calc.Error != null) return (calc.Error, 400, false);
            var sensorJson = JsonSerializer.Serialize(new Dictionary<string, object?>(s) { ["tid"] = tag["tid"], ["tag"] = tag["tag"], ["central"] = tag["central"] });
            var patronesJson = filasPat.Count == 0 ? null : JsonSerializer.Serialize(filasPat);
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                c.Execute(@"INSERT INTO pruebas (id, tipo, fase, tid, tag_nombre, central, ronda_id, ronda_auto, fuera_ronda, motivo_fuera_ronda, tecnico, estacion, version_estacion, inicio, fin, simulada,
                    equipo_json, config_json, sensor_json, ficha_json, patrones_json, resultado_754_json, resultado, error_max_pct, histeresis_max_pct, n_puntos, hash, bytes, recibida, estado, notas)
                    VALUES (@id,@tipo,@fase,@tid,@tag,@cen,@ronda,@rauto,@fr,@mfr,@tec,@est,@ver,@ini,@fin,@sim,@eq,@cf,@sj,@fj,@pj,@r7,@res,@em,@hm,@np,@h,@b,@t,@estado,@notas)",
                    new { id = p.Id, tipo = p.Tipo, fase = p.Fase, tid = tag?["tid"], tag = tag?["tag"], cen = tag?["central"], ronda, rauto = rondaAuto,
                        fr = p.FueraRonda ? 1 : 0, mfr = motivoFuera,
                        tec = u.Cuenta, est = T(p.Estacion, 200), ver = T(p.VersionEstacion, 40), ini = inicio, fin = Utc(p.Fin), sim = p.Simulada ? 1 : 0,
                        eq = p.Equipo?.GetRawText(), cf = p.Config?.GetRawText(), sj = sensorJson, fj = fichaJson, pj = patronesJson, r7 = p.Resultado754?.GetRawText(),
                        res = calc.Resultado, em = Finito(calc.ErrorMaxPct), hm = Finito(calc.HisteresisMaxPct), np = calc.Puntos.Count == 0 ? (int?)null : calc.Puntos.Count,
                        h = hash, b = crudo.Length, t = Ahora(), estado = p.Simulada ? "simulada" : "recibida", notas = T(p.Notas, 2000) }, tx);
                c.Execute(@"INSERT INTO puntos (prueba_id, n, sentido, nominal_pct, presion, salida_esperada, salida, error_pct, error_unid, tolerancia_pct, cumple)
                    VALUES (@Pid,@N,@Sentido,@NominalPct,@Presion,@SalidaEsperada,@Salida,@ErrorPct,@ErrorUnid,@ToleranciaPct,@Cumple)",
                    calc.Puntos.Select(x => new { Pid = p.Id, x.N, x.Sentido, NominalPct = Finito(x.NominalPct), Presion = Finito(x.Presion), SalidaEsperada = Finito(x.SalidaEsperada),
                        Salida = Finito(x.Salida), ErrorPct = Finito(x.ErrorPct), ErrorUnid = Finito(x.ErrorUnid), ToleranciaPct = Finito(x.ToleranciaPct), Cumple = x.Cumple == null ? (long?)null : x.Cumple.Value ? 1 : 0 }), tx);
                if (calc.Pres is { } q)
                    c.Execute(@"INSERT INTO presostato_resultados (prueba_id, punto_disparo, sube, normal_cerrado, tolerancia, banda_min, banda_max, disparo, reposicion, banda_muerta, error_disparo, cumple_disparo, cumple_banda)
                        VALUES (@id,@pd,@su,@nc,@tol,@bmin,@bmax,@dis,@rep,@bm,@ed,@cd,@cb)",
                        new { id = p.Id, pd = s["punto_disparo"], su = s["sube"], nc = s["normal_cerrado"], tol = s["tolerancia_disparo"], bmin = s["banda_min"], bmax = s["banda_max"],
                            dis = Finito(q.Disparo), rep = Finito(q.Reposicion), bm = Finito(q.BandaMuerta), ed = Finito(q.ErrorDisparo),
                            cd = q.CumpleDisparo == null ? (long?)null : q.CumpleDisparo.Value ? 1 : 0, cb = q.CumpleBanda == null ? (long?)null : q.CumpleBanda.Value ? 1 : 0 }, tx);
                foreach (var f in fotos)
                    c.Execute("INSERT INTO fotos_prueba (prueba_id, n, mime, sha256, bytes, datos) VALUES (@p,@n,@m,@s,@b,@d)", new { p = p.Id, n = f.n, m = f.mime, s = f.sha, b = f.datos.Length, d = f.datos }, tx);
                using (var gz = new MemoryStream())
                {
                    using (var z = new GZipStream(gz, CompressionLevel.SmallestSize, true)) z.Write(crudo);
                    c.Execute("INSERT INTO pruebas_crudo (prueba_id, cuerpo_gz) VALUES (@p,@z)", new { p = p.Id, z = gz.ToArray() }, tx);
                }
                c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,'prueba.recibir',@o,@d)",
                    new { a = Ahora(), c = u.Cuenta, o = p.Id, d = $"{p.Tipo} · {p.Fase} · {tag?["tag"] ?? "sin tag"} · {calc.Resultado}{(p.Simulada ? " · SIMULADA" : "")}" }, tx);
                // Fase 3: prueba libre asociada en la Estación. Si es real, sus datos del sensor pasan a ser los del tag (historial «prueba_libre»),
                // siempre que el tag no tenga una prueba real más reciente (regla 14; la Estación ya lo revisó, aquí se vuelve a revisar).
                if (p.PruebaLibre is { } pl && !p.Simulada)
                {
                    if (Db.PruebaMasReciente(c, tx, p.Tid!, inicio, [p.Id]) is string f)
                        return ($"No se puede asociar la prueba libre {pl.Numero}: es del {Local(inicio)} y el tag ya tiene una prueba del {Local(f)}.", 409, false);
                    try { Db.GuardarSensorTag(c, tx, p.Tid!, sd, "prueba_libre", $"Se instaló el sensor de la prueba libre {pl.Numero}" + (string.IsNullOrWhiteSpace(pl.Descripcion) ? "" : $" ({pl.Descripcion.Trim()})"), u.Cuenta, p.Id); }
                    catch (ArgumentException ex) { return (ex.Message, 409, false); }
                }
                tx.Commit();
            }
            return (null, 200, false);
        }

        /* ---- Rondas (copia del calendario central) ---- */
        public int EspejoRondas(List<Dictionary<string, object?>> filas)
        {
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                var antes = c.Query("SELECT * FROM rondas", transaction: tx).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToDictionary(r => (long)r["id"]!);
                // Firma de los tags: «tid» si está agregado (o es de la ronda puntual), «-tid» si se quitó a mano (15-12-2026).
                var tagsAntes = c.Query<(long ronda_id, string tid, string modo)>("SELECT ronda_id, tid, modo FROM ronda_tags", transaction: tx).GroupBy(x => x.ronda_id)
                    .ToDictionary(g => g.Key, g => string.Join(",", g.Select(x => x.modo == "excluido" ? "-" + x.tid : x.tid).OrderBy(x => x, StringComparer.Ordinal)));
                var n = 0; var ids = filas.Select(f => Convert.ToInt64(f["id"])).ToHashSet();
                foreach (var id in antes.Keys.Where(k => !ids.Contains(k)))
                {
                    if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM pruebas WHERE ronda_id=@id", new { id }, tx) > 0) continue;
                    c.Execute("DELETE FROM rondas WHERE id=@id", new { id }, tx); n++;
                }
                foreach (var f in filas)
                {
                    var id = Convert.ToInt64(f["id"]); var tags = (string[]?)f["tags"] ?? []; var excl = ((string[]?)f.GetValueOrDefault("excluidos")) ?? [];
                    var p = new { id, central = f["central"], ug = f["unidad_gen"], nombre = f["nombre"], inicio = f["inicio"], fin = f["fin"], tipo = f["tipo"],
                        tec = string.Join(",", (string[]?)f["tecnicos"] ?? []), notas = f["notas"], cerrada = Convert.ToInt64(f["cerrada"]), cp = f["cerrada_por"], cen = f["cerrada_en"], mod = f["modificado"] };
                    var tj = string.Join(",", tags.Concat(excl.Select(x => "-" + x)).OrderBy(x => x, StringComparer.Ordinal));
                    if (antes.TryGetValue(id, out var a) && Equals(a["modificado"], p.mod) && Equals(a["cerrada"], p.cerrada) && tj == (tagsAntes.GetValueOrDefault(id) ?? "")) continue;
                    c.Execute(a == null
                        ? @"INSERT INTO rondas (id, central, unidad_gen, nombre, inicio, fin, tipo, tecnicos, notas, cerrada, cerrada_por, cerrada_en, modificado)
                            VALUES (@id, @central, @ug, @nombre, @inicio, @fin, @tipo, @tec, @notas, @cerrada, @cp, @cen, @mod)"
                        : @"UPDATE rondas SET central=@central, unidad_gen=@ug, nombre=@nombre, inicio=@inicio, fin=@fin, tipo=@tipo, tecnicos=@tec, notas=@notas, cerrada=@cerrada,
                            cerrada_por=@cp, cerrada_en=@cen, modificado=@mod WHERE id=@id", p, tx);
                    c.Execute("DELETE FROM ronda_tags WHERE ronda_id=@id", new { id }, tx);
                    if (tags.Length > 0) c.Execute("INSERT INTO ronda_tags (ronda_id, tid, modo) VALUES (@id, @tid, 'incluido')", tags.Select(tid => new { id, tid }), tx);
                    if (excl.Length > 0) c.Execute("INSERT INTO ronda_tags (ronda_id, tid, modo) VALUES (@id, @tid, 'excluido')", excl.Except(tags).Select(tid => new { id, tid }), tx);
                    n++;
                }
                tx.Commit();
                return n;
            }
        }
        // Mismo criterio que Verificaciones: la ronda de la central (y unidad) que abarca el día de la prueba; una puntual, solo para sus tags.
        // 15-12-2026: también cuentan los tags agregados o quitados a mano de la ronda (ronda_tags.modo).
        public static readonly string RondaIncluyeTag = RondaPedido.SqlTagEnRonda("r", "@t", "(SELECT tu.unidad_gen FROM tags tu WHERE tu.tid=@t)");
        public long? RondaPara(string? central, string? tid, string inicioUtc)
        {
            if (central == null || !DateTime.TryParse(inicioUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)) return null;
            return Q1<long?>($"SELECT TOP 1 r.id FROM rondas r WHERE r.central=@c AND @d BETWEEN r.inicio AND r.fin AND {RondaIncluyeTag} ORDER BY r.cerrada, r.inicio DESC",
                new { c = central, d = d.ToLocalTime().ToString("yyyy-MM-dd"), t = tid });
        }
        // Al cambiar el calendario, las pruebas cuya ronda eligió el servidor se vuelven a asignar.
        public void ReasignarRondas()
        {
            foreach (var p in Q("SELECT id, central, tid, inicio, ronda_id FROM pruebas WHERE ronda_auto=1"))
            {
                var r = RondaPara((string?)p["central"], (string?)p["tid"], (string)p["inicio"]!);
                if (!Equals(r, p["ronda_id"] as long?)) X("UPDATE pruebas SET ronda_id=@r WHERE id=@id", new { r, id = p["id"] });
            }
        }
        /* Rondas con el avance de PRESIÓN: tags del alcance (transmisores en bar y presostatos confirmados que se verifican) y, por tag,
           su prueba más reciente en la ronda. Probado = enviada o aprobada; las simuladas cuentan solo en modo práctica. */
        public List<Dictionary<string, object?>> Rondas(Config cfg, string? central, long? id = null)
        {
            var rows = Q(@"WITH ult AS (SELECT p.ronda_id, p.tid, p.estado, ROW_NUMBER() OVER (PARTITION BY p.ronda_id, p.tid ORDER BY p.inicio DESC) AS rn
                    FROM pruebas p WHERE p.tid IS NOT NULL AND p.ronda_id IS NOT NULL AND (p.simulada=0 OR @sim=1) AND p.estado<>'anulada')
                SELECT r.*,
                  (SELECT COUNT(*) FROM tags t WHERE t.central=r.central AND t.en_fuente=1 AND t.baja=0 AND t.aplica=1 AND (t.clase='transmisor' OR t.es_presostato=1)
                     AND " + RondaPedido.SqlTagEnRonda("r", "t.tid", "t.unidad_gen") + @") AS tags_total,
                  (SELECT COUNT(*) FROM ult WHERE ult.ronda_id=r.id AND ult.rn=1 AND ult.estado IN ('recibida','aprobada','simulada')) AS tags_probados,
                  (SELECT COUNT(*) FROM ult WHERE ult.ronda_id=r.id AND ult.rn=1 AND ult.estado='aprobada') AS tags_aprobados,
                  (SELECT COUNT(*) FROM pruebas p WHERE p.ronda_id=r.id AND (p.estado='recibida' OR (@sim=1 AND p.estado='simulada'))) AS n_por_aprobar
                FROM rondas r WHERE (@central IS NULL OR r.central=@central) AND (@id IS NULL OR r.id=@id) ORDER BY r.inicio DESC",
                new { central, id, sim = cfg.PermitirAprobarSimuladas ? 1 : 0 });
            var hoy = DateTime.Today.ToString("yyyy-MM-dd");
            var filasTag = Q("SELECT ronda_id, tid, modo FROM ronda_tags");
            Dictionary<long, string[]> PorModo(string m) => filasTag.Where(x => (string?)x["modo"] == m).GroupBy(x => Convert.ToInt64(x["ronda_id"])).ToDictionary(g => g.Key, g => g.Select(x => (string)x["tid"]!).OrderBy(x => x, StringComparer.Ordinal).ToArray());
            var tagsDe = PorModo("incluido"); var exclDe = PorModo("excluido");
            foreach (var r in rows)
            {
                string ini = (string)r["inicio"]!, fin = (string)r["fin"]!;
                // tags: los de la ronda puntual o agregados a mano; excluidos: quitados a mano de una ronda completa (mismo criterio que /ct).
                r["tags"] = tagsDe.TryGetValue((long)r["id"]!, out var ts) ? ts : Array.Empty<string>();
                r["excluidos"] = exclDe.TryGetValue((long)r["id"]!, out var ex) ? ex : Array.Empty<string>();
                r["estado"] = (long)r["cerrada"]! == 1 ? "cerrada" : string.CompareOrdinal(hoy, ini) < 0 ? "programada" : string.CompareOrdinal(hoy, fin) <= 0 ? "en_curso" : "atrasada";
                r["tecnicos"] = ((string?)r["tecnicos"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            }
            return rows;
        }
        /* Tags de presión de una ronda con su estado en ella (lo que verá la Estación al elegir la ronda). */
        public List<Dictionary<string, object?>> TagsDeRonda(Config cfg, Dictionary<string, object?> r)
        {
            var inc = ((string[]?)r.GetValueOrDefault("tags") ?? []).ToHashSet(); var exc = ((string[]?)r.GetValueOrDefault("excluidos") ?? []).ToHashSet();
            var tags = TagsEstado((string)r["central"]!, null).Where(t => (long)t["en_fuente"]! == 1 && (long)t["baja"]! == 0 && (long)t["aplica"]! == 1
                && ((string?)t["clase"] == "transmisor" || t["es_presostato"] is long v && v == 1)
                && RondaPedido.TagEnRonda((string?)r["tipo"], (string?)r["unidad_gen"], inc, exc, (string)t["tid"]!, (string?)t["unidad_gen"])).ToList();
            // Agregado a mano a una ronda completa (no es de sus unidades): se marca en la vista de la ronda.
            foreach (var t in tags) t["agregado"] = (string?)r["tipo"] == "completa" && inc.Contains((string)t["tid"]!);
            var ult = Q(@"SELECT tid, id, estado, resultado, inicio FROM (SELECT p.tid, p.id, p.estado, p.resultado, p.inicio, ROW_NUMBER() OVER (PARTITION BY p.tid ORDER BY p.inicio DESC) AS rn
                FROM pruebas p WHERE p.ronda_id=@id AND p.tid IS NOT NULL AND (p.simulada=0 OR @sim=1) AND p.estado<>'anulada') x WHERE rn=1", new { id = r["id"], sim = cfg.PermitirAprobarSimuladas ? 1 : 0 })
                .ToDictionary(x => (string)x["tid"]!);
            foreach (var t in tags)
            {
                var u = ult.GetValueOrDefault((string)t["tid"]!);
                t["prueba_ronda"] = u?["id"]; t["resultado_ronda"] = u?["resultado"]; t["fecha_ronda"] = u?["inicio"];
                t["estado_ronda"] = u == null ? "pendiente" : (string?)u["estado"] switch { "aprobada" => "aprobada", "rechazada" => "rechazada", _ => "por_aprobar" };
            }
            return tags;
        }

        /* ---- Sincronización con TRAZA (/api/v1/tags) ---- */
        public (int nuevos, int actualizados, int fuera) GuardarTags(List<(TagGestor tag, string clase)> lista)
        {
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                var antes = c.Query<string>("SELECT tid FROM tags", transaction: tx).ToHashSet();
                var t = Ahora();
                foreach (var (x, clase) in lista)
                    c.Execute(@"UPDATE tags SET tag=@Tag, nombre_propuesto=@NombrePropuesto, central=@Central, unidad_gen=@Ug, descripcion=@Descripcion, unidad=@Unidad,
                        min_eu=@MinEu, max_eu=@MaxEu, clase=COALESCE(clase_manual, @clase), baja=@Baja, en_fuente=1, sincronizado=@t WHERE tid=@Id;
                        INSERT INTO tags (tid, tag, nombre_propuesto, central, unidad_gen, descripcion, unidad, min_eu, max_eu, clase, baja, en_fuente, sincronizado)
                        SELECT @Id,@Tag,@NombrePropuesto,@Central,@Ug,@Descripcion,@Unidad,@MinEu,@MaxEu,@clase,@Baja,1,@t WHERE NOT EXISTS (SELECT 1 FROM tags WHERE tid=@Id)",
                        new { x.Id, x.Tag, x.NombrePropuesto, x.Central, Ug = string.IsNullOrWhiteSpace(x.UnidadGeneradora) ? null : x.UnidadGeneradora.Trim().ToUpperInvariant(),
                            x.Descripcion, x.Unidad, MinEu = Num(x.MinEU), MaxEu = Num(x.MaxEU), clase, Baja = x.Baja ? 1 : 0, t }, tx);
                var ids = lista.Select(x => x.tag.Id).ToHashSet();
                var fuera = antes.Where(a => !ids.Contains(a)).ToList();
                foreach (var f in fuera) c.Execute("UPDATE tags SET en_fuente=0, sincronizado=@t WHERE tid=@f", new { f, t }, tx);
                tx.Commit();
                return (ids.Count(i => !antes.Contains(i)), ids.Count(i => antes.Contains(i)), fuera.Count);
            }
            static double? Num(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
        }
    }

    /* ======================= Cálculo de la prueba ======================= */
    public static class Calculo
    {
        public sealed record Punto(int N, string Sentido, double? NominalPct, double? Presion, double? SalidaEsperada, double? Salida, double? ErrorPct, double? ErrorUnid, double? ToleranciaPct, bool? Cumple);
        public sealed record Pres(double? Disparo, double? Reposicion, double? BandaMuerta, double? ErrorDisparo, bool? CumpleDisparo, bool? CumpleBanda);
        public sealed record Res(string? Error, string Resultado, List<Punto> Puntos, double? ErrorMaxPct, double? HisteresisMaxPct, Pres? Pres);
        const double Ma0 = 4, MaSpan = 16;

        /* Transmisor 4–20 mA: salida esperada = 4 + 16·(P − mín)/(máx − mín). Error en % del alcance = (I − I esperada)/16·100.
           Cumple si |error| ≤ tolerancia. Histéresis = mayor diferencia entre subida y bajada en el mismo punto nominal, en % del alcance. */
        public static Res Transmisor(List<PuntoEnvio> puntos, double? min, double? max, double? tol)
        {
            if (min == null || max == null || max <= min) return new("El sensor no tiene un rango de placa válido: complételo antes de enviar la prueba.", "sin_veredicto", [], null, null, null);
            if (puntos.Count == 0) return new("La prueba de transmisor no trae puntos.", "sin_veredicto", [], null, null, null);
            var span = max.Value - min.Value; var r = new List<Punto>(); string previo = "sube"; double? pctPrevio = null;
            foreach (var x in puntos.OrderBy(x => x.N))
            {
                var pct = x.NominalPct ?? (x.Presion is double pr ? 100 * (pr - min.Value) / span : null);
                var sentido = x.Sentido is "sube" or "baja" ? x.Sentido : pctPrevio == null || pct == null ? previo : pct > pctPrevio + 1e-9 ? "sube" : pct < pctPrevio - 1e-9 ? "baja" : previo;
                double? esp = x.Presion is double p ? Ma0 + MaSpan * (p - min.Value) / span : null;
                double? err = esp != null && x.Salida is double s ? (s - esp.Value) / MaSpan * 100 : null;
                bool? cumple = err != null && tol != null ? Math.Abs(err.Value) <= tol.Value + 1e-9 : null;
                r.Add(new(x.N, sentido, pct, x.Presion, esp, x.Salida, err, err == null ? null : err / 100 * span, tol, cumple));
                previo = sentido; pctPrevio = pct ?? pctPrevio;
            }
            var conError = r.Where(x => x.ErrorPct != null).ToList();
            double? errMax = conError.Count == 0 ? null : conError.Select(x => x.ErrorPct!.Value).OrderByDescending(Math.Abs).First();
            double? hist = null;
            foreach (var grupo in r.Where(x => x.NominalPct != null && x.Salida != null && x.Presion != null).GroupBy(x => Math.Round(x.NominalPct!.Value, 1)))
            {
                var sube = grupo.LastOrDefault(x => x.Sentido == "sube"); var baja = grupo.LastOrDefault(x => x.Sentido == "baja");
                if (sube == null || baja == null) continue;
                // Se compara el error de cada sentido (no la corriente cruda) por si la presión aplicada no fue idéntica en los dos.
                var h = Math.Abs(sube.ErrorPct!.Value - baja.ErrorPct!.Value);
                if (hist == null || h > hist) hist = h;
            }
            var resultado = tol == null || conError.Count == 0 ? "sin_veredicto" : conError.All(x => x.Cumple == true) ? "cumple" : "no_cumple";
            return new(null, resultado, r, errMax, hist, null);
        }

        /* Presostato: error del disparo = disparo − punto de disparo (bar); banda muerta = |disparo − reposición|. */
        public static Res Presostato(PresostatoEnvio? e, Dictionary<string, object?> s)
        {
            if (e == null || e.Disparo == null) return new("La prueba de presostato no trae la presión de disparo.", "sin_veredicto", [], null, null, null);
            if (!Fin(e.Disparo, e.Reposicion)) return new("Hay un valor no válido (NaN o infinito) en el disparo o la reposición.", "sin_veredicto", [], null, null, null);
            var pd = (double?)s["punto_disparo"]; var tol = (double?)s["tolerancia_disparo"]; var bmin = (double?)s["banda_min"]; var bmax = (double?)s["banda_max"];
            double? err = pd == null ? null : e.Disparo - pd;
            bool? cd = err != null && tol != null ? Math.Abs(err.Value) <= tol.Value + 1e-9 : null;
            double? banda = e.Reposicion == null ? null : Math.Abs(e.Disparo.Value - e.Reposicion.Value);
            bool? cb = banda == null || (bmin == null && bmax == null) ? null : (bmin == null || banda >= bmin - 1e-9) && (bmax == null || banda <= bmax + 1e-9);
            var criterios = new[] { cd, cb }.Where(x => x != null).ToList();
            var resultado = pd == null || criterios.Count == 0 ? "sin_veredicto" : criterios.All(x => x == true) ? "cumple" : "no_cumple";
            return new(null, resultado, [], null, null, new(e.Disparo, e.Reposicion, banda, err, cd, cb));
        }
    }

    /* ======================= Tags desde TRAZA ======================= */
    public sealed class TagGestor
    {
        public string Id { get; set; } = ""; public string Tag { get; set; } = ""; public string? NombrePropuesto { get; set; } public string? Central { get; set; }
        public string? Descripcion { get; set; } public string? Unidad { get; set; } public string? MinEU { get; set; } public string? MaxEU { get; set; }
        public string? Estado { get; set; } public bool Baja { get; set; } public string? UnidadGeneradora { get; set; }
    }
    public sealed class RespuestaGestor { public int Version { get; set; } public int Total { get; set; } public List<TagGestor> Tags { get; set; } = new(); }

    /* Copia de TRAZA los tags en bar (transmisores) y los candidatos a presostato (sin unidad, con «PRES» en el nombre o la descripción),
       al iniciar y cada N minutos. Si TRAZA no responde, se trabaja con la última copia. */
    public sealed class SincroTags(Db db, Config cfg, IHttpClientFactory http, ILogger<SincroTags> log) : BackgroundService
    {
        public sealed record EstadoSincro(bool Ok, string? Ultima, string? UltimaOk, string Mensaje, int Tags);
        public EstadoSincro Estado { get; private set; } = new(false, null, null, "Todavía no se sincronizó.", 0);
        readonly SemaphoreSlim una = new(1, 1);
        string? ultimaHuella;
        /* 30-12-2026: tags nuevos y que salieron desde la última vez que TRAZA preguntó (modal de novedades de la sincronización).
           Se acumulan en cada sincronización que escribe (también la de cada minuto) y TomarCambios() los entrega y los pone en cero. */
        int porInformarNuevos, porInformarFuera;
        public (int Nuevos, int Fuera) TomarCambios() => (Interlocked.Exchange(ref porInformarNuevos, 0), Interlocked.Exchange(ref porInformarFuera, 0));
        public async Task Sincronizar()
        {
            await una.WaitAsync();
            try
            {
                var o = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                var cli = http.CreateClient("gestor_cp"); var b = cfg.GestorTags.Url.TrimEnd('/') + "/api/v1/tags?incluirBajas=true&";
                var tBar = await cli.GetStringAsync(b + "unidad=" + Uri.EscapeDataString(cfg.GestorTags.Unidad));
                var tPres = await cli.GetStringAsync(b + "q=" + Uri.EscapeDataString(cfg.GestorTags.BuscarPresostatos));
                // 16-12-2026: se revisa cada minuto; si TRAZA no cambió nada, no se escribe en la base.
                var huella = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(tBar + "\n" + tPres)));
                if (huella == ultimaHuella && Estado.Ok) { Estado = Estado with { Ultima = Db.Ahora() }; return; }
                var bar = JsonSerializer.Deserialize<RespuestaGestor>(tBar, o); var pres = JsonSerializer.Deserialize<RespuestaGestor>(tPres, o);
                if (bar == null || pres == null || bar.Version != 1 || pres.Version != 1) throw new InvalidOperationException("Respuesta inesperada de TRAZA.");
                var lista = bar.Tags.Select(t => (t, "transmisor")).ToList();
                var ids = bar.Tags.Select(t => t.Id).ToHashSet();
                lista.AddRange(pres.Tags.Where(t => string.IsNullOrWhiteSpace(t.Unidad) && !ids.Contains(t.Id)).Select(t => (t, "candidato")));
                var (n, a, f) = db.GuardarTags(lista); ultimaHuella = huella;
                Interlocked.Add(ref porInformarNuevos, n); Interlocked.Add(ref porInformarFuera, f);
                var nt = lista.Count(x => x.Item2 == "transmisor");
                Estado = new(true, Db.Ahora(), Db.Ahora(), $"{nt} transmisores en bar y {lista.Count - nt} candidatos a presostato ({n} nuevos, {a} actualizados, {f} ya no salen en TRAZA).", lista.Count);
                log.LogInformation("Gestor CP · sincronización con TRAZA: {m}", Estado.Mensaje);
            }
            catch (Exception e)
            {
                Estado = Estado with { Ok = false, Ultima = Db.Ahora(), Mensaje = "No se pudo leer TRAZA: " + e.Message };
                log.LogWarning("Gestor CP · sincronización con TRAZA falló: {m}", e.Message);
            }
            finally { una.Release(); }
        }
        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            try { await Task.Delay(TimeSpan.FromSeconds(5), ct); } catch (OperationCanceledException) { return; }   // TRAZA termina de arrancar
            while (!ct.IsCancellationRequested)
            {
                await Sincronizar();
                try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(1, cfg.GestorTags.SincronizarCadaMin)), ct); } catch (OperationCanceledException) { }
            }
        }
    }

    /* Respaldo automático de la base GestorCP: un .json.gz portátil cada 24 h (se revisa cada 30 min), igual que el Gestor CT.
       Se restaura con «Traza.exe cp-importar-respaldo <archivo>» en una base vacía (o con --reemplazar) y se verifica tabla por tabla. */
    public sealed class Respaldos(Db db, string dir, int conservar, ILogger<Respaldos> log) : BackgroundService
    {
        static readonly TimeSpan Cada = TimeSpan.FromHours(24), Revisar = TimeSpan.FromMinutes(30);
        public static string? Carpeta { get; private set; }
        public static (string? archivo, string? fecha, long bytes, string? error) Ultimo { get; private set; }
        IEnumerable<FileInfo> Archivos() => new DirectoryInfo(dir).GetFiles("gestorcp_*.json.gz");
        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            Carpeta = dir;
            try { await Task.Delay(TimeSpan.FromSeconds(20), ct); } catch (OperationCanceledException) { return; }   // TRAZA termina de arrancar
            var primero = true;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    var ahora = DateTime.UtcNow;
                    // Un archivo con fecha futura (reloj adelantado) no cuenta: si contara, no se respaldaría hasta esa fecha.
                    var ultimo = Archivos().Where(x => x.LastWriteTimeUtc <= ahora.AddHours(1)).OrderByDescending(x => x.LastWriteTimeUtc).FirstOrDefault();
                    if (ultimo == null || ahora - ultimo.LastWriteTimeUtc >= Cada)
                    {
                        var f = GestorCT.Traspaso.Respaldar(db.Conexion, dir, BaseCP.Esquema);
                        if (f != null) { log.LogInformation("Gestor CP · respaldo creado: {f}", f); ultimo = new FileInfo(f); }
                        foreach (var viejo in Archivos().OrderByDescending(x => x.Name).Skip(Math.Max(1, conservar))) viejo.Delete();
                    }
                    else if (primero)
                        log.LogInformation("Gestor CP · último respaldo hace {h:0.0} h; el próximo cuando pasen 24 h.", (ahora - ultimo.LastWriteTimeUtc).TotalHours);
                    if (ultimo != null) Ultimo = (ultimo.Name, ultimo.LastWriteTimeUtc.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"), ultimo.Length, null);
                }
                catch (Exception e) { log.LogError(e, "Gestor CP · no se pudo crear el respaldo"); Ultimo = Ultimo with { error = e.Message }; }
                primero = false;
                try { await Task.Delay(Revisar, ct); } catch (OperationCanceledException) { }
            }
        }
    }

    /* Comandos de línea (Traza.exe cp-…): respaldo manual y restauración, con la verificación de huellas del Gestor CT. */
    public static bool EsComando(string[] args) => args.Length > 0 && args[0] is "cp-exportar" or "cp-importar-respaldo";
    public static void Comando(string[] args, IConfiguration conf)
    {
        var cfg = LeerConfig(conf);
        try
        {
            var cs = BaseCP.Preparar(cfg.ConexionSql);
            if (args.Length < 2 || args[1].StartsWith("--")) { Console.WriteLine($"Uso: {args[0]} <archivo.json.gz>{(args[0] == "cp-importar-respaldo" ? " [--reemplazar]" : "")}"); Environment.ExitCode = 1; return; }
            var archivo = Path.GetFullPath(args[1]);
            if (args[0] == "cp-exportar")
            {
                var v = GestorCT.Traspaso.LeerSqlServer(cs, null, BaseCP.Esquema);
                GestorCT.Traspaso.Escribir(v, archivo, BaseCP.Esquema);
                Console.WriteLine($"Respaldo de {v.Origen}: {v.Resumen()} → {archivo} ({new FileInfo(archivo).Length:N0} bytes)");
            }
            else
            {
                var v = GestorCT.Traspaso.LeerArchivo(archivo, BaseCP.Esquema);
                Console.WriteLine($"Respaldo {archivo} ({v.Generado}): {v.Resumen()}");
                // Una base recién creada solo trae las plantillas de fábrica (las pone la migración): se reemplazan sin pedir --reemplazar.
                var reemplazar = args.Contains("--reemplazar");
                if (!reemplazar)
                {
                    using var c = new SqlConnection(cs); c.Open();
                    reemplazar = BaseCP.Tablas.Where(t => t != "plantillas").All(t => c.ExecuteScalar<long>($"SELECT COUNT_BIG(*) FROM dbo.[{t}]") == 0);
                    if (reemplazar) Console.WriteLine("  La base está vacía (solo las plantillas de fábrica): se cargan las del respaldo.");
                }
                foreach (var a in GestorCT.Traspaso.Cargar(cs, v, reemplazar, BaseCP.Esquema)) Console.WriteLine("  Aviso: " + a);
                Console.WriteLine($"Cargado en {BaseCP.Describir(cs)}. Verificación:");
                if (!GestorCT.Traspaso.Verificar(v, cs, Console.Out, BaseCP.Esquema)) Environment.ExitCode = 1;
            }
        }
        catch (Exception e) { Console.WriteLine("Error: " + e.Message); Environment.ExitCode = 1; }
    }
}
