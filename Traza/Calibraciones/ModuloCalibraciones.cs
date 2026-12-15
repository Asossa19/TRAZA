// Gestor CT · Gestor de Verificaciones de Temperatura · servidor central.
// - Base de datos propia en SQL Server (GestorCT:ConexionSql, base GestorCT; ver BaseSqlServer.cs): sensores, instalaciones,
//   pruebas, rondas, usuarios y bitácora. El archivo SQLite original se pasó a SQL Server el 24-11-2026 y desde el 14-12-2026
//   ya no se soporta.
// - Los tags (con su ID estable TG-000123) se copian de la API del Gestor de Tags (/api/v1/tags). Nunca se abre su base.
// - Usuarios: cuenta de Windows (Negotiate). Roles: owner (configuración), admin y tecnico (asignados en la página).
// - Las Estaciones (PC conectada al pozo) envían cada prueba completa; el servidor responde un acuse con la huella SHA-256
//   de los bytes recibidos, y la Estación solo marca la prueba como "recibida" si la huella coincide con la suya.
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Dapper;
using GestorCT;
using Microsoft.AspNetCore.Authentication.Negotiate;
using Microsoft.Data.SqlClient;

using Microsoft.Extensions.FileProviders;

/* TRAZA T6 · módulo Verificaciones (antes: servidor del Gestor CT, puerto 5082).
   El mismo código, montado dentro del host de TRAZA bajo /ct:
   - la página del Gestor CT en /ct/ y su API en /ct/api/… (la Estación se configura con la dirección …/ct);
   - su propia base (GestorCT, sección "GestorCT" de appsettings.json), sus usuarios y roles (owner, admin, tecnico) y sus respaldos;
   - su identidad de cada pedido se guarda en ctx.Items["uct"], para no mezclarse con la de TRAZA ("u");
   - sus comandos llevan el prefijo ct- (ct-exportar, ct-importar-respaldo).
   El JSON de la aplicación usa snake_case (como el Gestor CT siempre lo hizo); las respuestas de TRAZA con nombres compuestos
   indican sus propias opciones. */
namespace GestorCT
{
public static class ModuloCalibraciones
{
    public const string Prefijo = "/ct";
    static readonly string[] Comandos = { "ct-exportar", "ct-importar-respaldo" };
    public static bool EsComando(string[] args) => args.Length > 0 && Comandos.Contains(args[0]);
    static Config LeerConfig(IConfiguration c) => c.GetSection("GestorCT").Get<Config>() ?? new Config();
    /* Página del Gestor CT: se copia al compilar a ct\wwwroot (Traza.csproj). */
    static string Wwwroot => Path.Combine(AppContext.BaseDirectory, "ct", "wwwroot");

    /* Lista central de usuarios de TRAZA (25-11-2026): devuelve el rol del módulo (owner, admin, tecnico o sin_acceso) de quien hace
       el pedido. Con esto el módulo ya no administra sus propios usuarios: su tabla «usuarios» se mantiene al día (nombres, historial
       y listas de técnicos), pero el rol lo decide TRAZA. null = modo antiguo, con su propia tabla. */
    public static Func<HttpContext, string?>? RolCentral { get; set; }
    static Db? dbModulo;
    public static string RolDeNivel(string nivel, bool owner) => owner ? "owner" : nivel switch { "administrador" => "admin", "tecnico" => "tecnico", _ => "sin_acceso" };
    /* La lista central avisa un cambio de perfil: se refleja en la tabla usuarios del módulo. */
    public static void Sincronizar(string cuenta, string? nombre, string? correo, string rol) => dbModulo?.Sincronizar(cuenta, nombre, correo, rol);
    /* Usuarios del módulo con su rol, para la carga inicial de la lista central. */
    public static List<(string cuenta, string? nombre, string? correo, string rol)> Usuarios() => dbModulo?.UsuariosTodos() ?? new();

    /* ---- Rondas compartidas (06-12-2026, fase 1b del plan de presión) ----
       Con el calendario central conectado, las rondas se crean, cambian y eliminan en TRAZA (RondasCentrales) y la tabla «rondas» de
       este módulo es su copia con los mismos ids: las consultas, los informes y la Estación siguen igual. Sin calendario central (null),
       el módulo trabaja como antes, con sus propias rondas. */
    public static RondasCentrales? Centrales { get; private set; }
    static Config? cfgModulo; static Archivero? archiveroModulo; static ILogger? logModulo;
    public const string NombreEnCalendario = "Verificaciones (temperatura)";
    /* Rondas propias del módulo, para la importación única al calendario central. */
    public static (List<Dictionary<string, object?>> rondas, List<(long, string)> tags) RondasParaImportar() => dbModulo!.RondasParaImportar();
    public static void ConectarRondas(RondasCentrales r)
    {
        var db = dbModulo ?? throw new InvalidOperationException("El módulo Verificaciones no está mapeado.");
        Centrales = r;
        r.PruebasDe[NombreEnCalendario] = id => db.Q1<long>("SELECT COUNT(*) FROM pruebas WHERE ronda_id=@id", new { id });
        r.AvanceDe["ct"] = id => db.Rondas(cfgModulo!, null, id).Select(x => new { tags = x["tags_total"], probados = x["tags_probados"], aprobados = x["tags_aprobados"], por_aprobar = x["n_por_aprobar"] }).FirstOrDefault();
        r.AlCambiar += RefrescarRondas;
        RefrescarRondas();
    }
    static readonly object refrescando = new();
    static void RefrescarRondas()
    {
        if (Centrales == null || dbModulo == null) return;
        lock (refrescando)
        {
            var (centrales, algo) = dbModulo.EspejoRondas(Centrales.Lista());
            foreach (var c in centrales) dbModulo.ReasignarRonda(c);
            if (algo) archiveroModulo?.Avisar();
            if (algo) logModulo?.LogInformation("Verificaciones: copia de rondas actualizada ({n} centrales con cambios).", centrales.Count);
        }
    }
    /* Pedido al calendario central desde el formulario de este módulo. La unidad que no viene se conserva; los tags de otras magnitudes
       de una ronda puntual (que esta página no muestra) también. */
    static RondaPedido PedidoCentral(RondaDto d, Dictionary<string, object?>? actual, Db db)
    {
        var tags = d.Tags ?? [];
        if (actual != null && d.Tipo == "puntual")
        {
            var propios = db.Q("SELECT tid FROM tags").Select(x => (string)x["tid"]!).ToHashSet();
            tags = tags.Concat(((string[])actual["tags"]!).Where(t => !propios.Contains(t))).Distinct().ToList();
        }
        return new RondaPedido { Central = d.Central, UnidadGen = d.UnidadGen ?? (string?)actual?.GetValueOrDefault("unidad_gen"), Nombre = d.Nombre, Inicio = d.Inicio, Fin = d.Fin,
            Tipo = d.Tipo, Tecnicos = d.Tecnicos, Notas = d.Notas, Cerrada = d.Cerrada, Tags = tags };
    }

/* ---- Comandos (no levantan la web) ----
   ct-exportar <archivo.json.gz>                             respaldo portátil de la base de ConexionSql
   ct-importar-respaldo <archivo> [--reemplazar]             carga un respaldo portátil en la base de ConexionSql y lo verifica
   Sin --reemplazar, ninguna carga escribe en una base que ya tenga datos. */
public static void Comando(string[] argsTraza, IConfiguration conf)
{
    var cfg = LeerConfig(conf);
    DefaultTypeMap.MatchNamesWithUnderscores = true;
    var args = argsTraza.ToArray(); args[0] = args[0][3..];   // "ct-exportar" → "exportar"
    {
    var reemplazar = args.Contains("--reemplazar");
    try
    {
        switch (args[0])
        {
            case "exportar":
                {
                    if (args.Length < 2 || args[1].StartsWith("--")) { Console.WriteLine("Uso: exportar <archivo.json.gz>"); Environment.ExitCode = 1; return; }
                    var v = Traspaso.LeerSqlServer(BaseSqlServer.Preparar(cfg.ConexionSql));
                    Traspaso.Escribir(v, Path.GetFullPath(args[1]));
                    Console.WriteLine($"Respaldo de {v.Origen}: {v.Resumen()} → {Path.GetFullPath(args[1])} ({new FileInfo(Path.GetFullPath(args[1])).Length:N0} bytes)");
                    break;
                }
            case "importar-respaldo":
                {
                    if (args.Length < 2 || args[1].StartsWith("--")) { Console.WriteLine("Uso: importar-respaldo <archivo> [--reemplazar]"); Environment.ExitCode = 1; return; }
                    var cs = BaseSqlServer.Preparar(cfg.ConexionSql);
                    var v = Traspaso.LeerArchivo(Path.GetFullPath(args[1]));
                    Console.WriteLine($"Respaldo {args[1]} ({v.Motor}, {v.Generado}): {v.Resumen()}");
                    foreach (var a in Traspaso.Cargar(cs, v, reemplazar)) Console.WriteLine("  Aviso: " + a);
                    Console.WriteLine($"Cargado en {BaseSqlServer.Describir(cs)}. Verificación:");
                    if (!Traspaso.Verificar(v, cs, Console.Out)) Environment.ExitCode = 1;
                    break;
                }
        }
    }
    catch (Exception e) { Console.WriteLine("Error: " + e.Message); Environment.ExitCode = 1; }
    return;
    }
}

/* ---- Servicios del módulo. «desarrollo» = TRAZA corre con usuario fijo (sin autenticación de Windows): el módulo también. ---- */
public static void Registrar(WebApplicationBuilder builder, Func<string, string> Abs, bool desarrollo)
{
DefaultTypeMap.MatchNamesWithUnderscores = true;
var cfg = LeerConfig(builder.Configuration);
cfg.Autenticacion = desarrollo ? "Desarrollo" : "Windows";   // la autenticación la decide TRAZA
var root = AppContext.BaseDirectory;
var db = Db.Abrir(cfg);
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
    o.SerializerOptions.NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals;
});
builder.WebHost.ConfigureKestrel(o => o.Limits.MaxRequestBodySize = 64_000_000);
builder.Services.AddSingleton(db);
builder.Services.AddSingleton(cfg);
builder.Services.AddHttpClient("gestor", c => c.Timeout = TimeSpan.FromSeconds(30))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseDefaultCredentials = true });
builder.Services.AddSingleton<SincroTags>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<SincroTags>());
builder.Services.AddHostedService(sp => new Respaldos(db, Abs(cfg.Respaldos), cfg.RespaldosConservar, sp.GetRequiredService<ILogger<Respaldos>>()));
// PDF de los informes con el navegador del equipo (Edge o Chrome sin ventana). Trabaja en la carpeta que contiene a Reportes (datos).
builder.Services.AddSingleton(sp => new Pdf(cfg.NavegadorPdf, Path.GetDirectoryName(Abs(cfg.Reportes))!, sp.GetRequiredService<ILogger<Pdf>>()));
builder.Services.AddSingleton(sp => new Archivero(db, cfg, Abs(cfg.Reportes), Wwwroot, root, sp.GetRequiredService<Pdf>(), sp.GetRequiredService<ILogger<Archivero>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Archivero>());
}

/* ---- Middleware y rutas del módulo, todo bajo /ct ---- */
public static void Mapear(WebApplication app)
{
var cfg = app.Services.GetRequiredService<Config>();
var db = app.Services.GetRequiredService<Db>();
dbModulo = db;
var dev = string.Equals(cfg.Autenticacion, "Desarrollo", StringComparison.OrdinalIgnoreCase);
var root = AppContext.BaseDirectory;
var sincro = app.Services.GetRequiredService<SincroTags>();
var archivero = app.Services.GetRequiredService<Archivero>();
cfgModulo = cfg; archiveroModulo = archivero; logModulo = app.Logger;
var JS = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

/* ---- Identidad de cada pedido (solo en /ct) ---- */
app.UseWhen(c => c.Request.Path.StartsWithSegments(Prefijo), rama => rama.Use(async (ctx, next) =>
{
    string? cuenta;
    if (dev)
    {
        // Modo desarrollo: solo desde esta PC. La Estación manda X-Usuario-Dev; en el navegador, ?usuario=xxx fija la cookie.
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip == null || !IPAddress.IsLoopback(ip)) { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsync("Modo desarrollo: solo desde esta PC."); return; }
        var q = ctx.Request.Query["usuario"].ToString();
        if (!string.IsNullOrWhiteSpace(q)) ctx.Response.Cookies.Append("gct_dev_user", q, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict });
        var h = ctx.Request.Headers["X-Usuario-Dev"].ToString();
        // Dentro de TRAZA la persona simulada es la misma del portal (cookie gestor_dev_user), para que el perfil central coincida.
        cuenta = !string.IsNullOrWhiteSpace(h) ? h : !string.IsNullOrWhiteSpace(q) ? q : ctx.Request.Cookies["gestor_dev_user"] ?? ctx.Request.Cookies["gct_dev_user"] ?? cfg.UsuarioDesarrollo;
    }
    else
    {
        if (ctx.User.Identity?.IsAuthenticated != true) { await next(); return; }
        if (!string.IsNullOrWhiteSpace(cfg.GrupoPermitido) && !ctx.User.IsInRole(cfg.GrupoPermitido))
        { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsync("Su cuenta no pertenece al grupo autorizado para el Gestor CT."); return; }
        cuenta = ctx.User.Identity!.Name;
    }
    var u = db.Usuario(cuenta ?? "", cfg, RolCentral?.Invoke(ctx));
    ctx.Items["uct"] = u;
    var p = (ctx.Request.Path.Value ?? "")[Prefijo.Length..];
    if (p.StartsWith("/api/") && p != "/api/yo" && u.Rol == "sin_acceso")
    { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsJsonAsync(new { error = "Su cuenta todavía no tiene acceso al Gestor CT. Pídale a un administrador que lo habilite." }); return; }
    await next();
}));

Usuario U(HttpContext c) => (Usuario)c.Items["uct"]!;
IResult Err(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);
IResult SoloAdmin() => Err("Solo los administradores pueden hacer esto.", 403);
// Firma del informe general de ronda: el ingeniero (administrador) que lo abre o lo descarga; un técnico, sin nombre. La fecha es la de emisión.
Dictionary<string, object?> FirmaDe(Usuario u) => new() { ["nombre"] = u.Admin ? (string.IsNullOrWhiteSpace(u.Nombre) ? u.Cuenta : u.Nombre) : null, ["cuenta"] = u.Admin ? u.Cuenta : null, ["fecha"] = null };
IResult SoloTec() => Err("Su rol no permite hacer esto.", 403);

// La página del Gestor CT en /ct/ (archivos de ct\wwwroot) y su API en /ct/api/…
app.UseStaticFiles(new StaticFileOptions { RequestPath = Prefijo, FileProvider = new PhysicalFileProvider(Wwwroot), OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });
var g = app.MapGroup(Prefijo);
// "/ct" y "/ct/" llegan aquí; sin la barra final se redirige, porque la página usa rutas relativas (api/…, comun/…).
g.MapGet("/", (HttpContext ctx) =>
{
    if (!(ctx.Request.Path.Value ?? "").EndsWith('/')) return Results.Redirect(Prefijo + "/" + ctx.Request.QueryString);
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.File(Path.Combine(Wwwroot, "index.html"), "text/html; charset=utf-8");
});
// Informe de prueba común con la Estación: un solo archivo (GestorCT\Comun\informe.js). Al publicar se copia a "comun\".
g.MapGet("/comun/{archivo}", (HttpContext ctx, string archivo) =>
{
    string? tipo = archivo switch { "informe.js" => "text/javascript; charset=utf-8", "logo-coopelesca-electricidad.png" or "traza-correo.png" => "image/png", _ => null };
    if (tipo == null) return Results.NotFound();
    var ruta = new[] { Path.Combine(root, "..", "Comun", archivo), Path.Combine(AppContext.BaseDirectory, "comun", archivo) }.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    ctx.Response.Headers.CacheControl = "no-cache";
    return ruta == null ? Results.NotFound() : Results.File(ruta, tipo);
});

/* ================= Usuario y usuarios ================= */
g.MapGet("/api/yo", (HttpContext ctx) =>
{
    var u = U(ctx);
    return Results.Json(new { cuenta = u.Cuenta, nombre = u.Nombre, correo = u.Correo, rol = u.Rol, admin = u.Admin, tecnico = u.Tecnico, owner = u.Rol == "owner",
        intervalo_dias = cfg.IntervaloDias, aviso_dias = cfg.AvisoDias, desarrollo = dev, version = Ver.Servidor, aprobar_simuladas = cfg.PermitirAprobarSimuladas });
});
g.MapGet("/api/usuarios", (HttpContext ctx) => U(ctx).Admin ? Results.Json(db.Q("SELECT cuenta, nombre, correo, rol, creado, ultima FROM usuarios ORDER BY CASE rol WHEN 'owner' THEN 0 WHEN 'admin' THEN 1 WHEN 'tecnico' THEN 2 ELSE 3 END, nombre")) : SoloAdmin());
const string UsuariosEnTraza = "Los usuarios y sus perfiles se administran en TRAZA: Administración › Usuarios y permisos.";
g.MapPut("/api/usuarios/{cuenta}", (HttpContext ctx, string cuenta, UsuarioDto d) =>
{
    if (RolCentral != null) return Err(UsuariosEnTraza, 409);
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    cuenta = Db.CuentaCorta(cuenta);
    if (cuenta.Length is < 2 or > 64) return Err("Cuenta no válida.");
    var rol = (d.Rol ?? "").Trim();
    if (rol is not ("admin" or "tecnico" or "sin_acceso")) return Err("Rol no válido (admin, tecnico o sin_acceso).");
    if (cfg.Owners.Any(o => Db.CuentaCorta(o) == cuenta)) return Err("El rol owner se define en la configuración del servidor.");
    var actual = db.Q1<string>("SELECT rol FROM usuarios WHERE cuenta=@c", new { c = cuenta });
    if ((rol == "admin" || actual == "admin") && u.Rol != "owner") return Err("Solo el owner asigna o quita administradores.", 403);
    var nombre = string.IsNullOrWhiteSpace(d.Nombre) ? null : d.Nombre.Trim();
    if (nombre?.Length > 80) return Err("El nombre puede tener hasta 80 caracteres.");
    var antes = db.Q("SELECT nombre, rol FROM usuarios WHERE cuenta=@c", new { c = cuenta }).FirstOrDefault();
    db.X(@"UPDATE usuarios SET rol=@r, nombre=COALESCE(@n, nombre) WHERE cuenta=@c;
           INSERT INTO usuarios (cuenta, nombre, correo, rol, creado) SELECT @c, COALESCE(@n,@c), @e, @r, @t WHERE NOT EXISTS (SELECT 1 FROM usuarios WHERE cuenta=@c)", new { c = cuenta, n = nombre, e = cuenta + "@" + cfg.DominioCorreo, r = rol, t = Db.Ahora() });
    db.Bitacora(u.Cuenta, antes == null ? "usuario.crear" : "usuario.editar", cuenta,
        $"rol {antes?["rol"] ?? "—"} → {rol}" + (nombre != null && nombre != (string?)antes?["nombre"] ? $"; nombre «{antes?["nombre"]}» → «{nombre}»" : ""));
    return Results.Json(db.Q("SELECT cuenta, nombre, correo, rol, creado, ultima FROM usuarios WHERE cuenta=@c", new { c = cuenta }).FirstOrDefault());
});
// Eliminar: solo cuentas sin historial (nunca hicieron, registraron ni revisaron nada). Con historial se les quita el acceso.
g.MapDelete("/api/usuarios/{cuenta}", (HttpContext ctx, string cuenta) =>
{
    if (RolCentral != null) return Err(UsuariosEnTraza, 409);
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    cuenta = Db.CuentaCorta(cuenta);
    if (cuenta == u.Cuenta) return Err("No puede eliminar su propia cuenta.");
    if (cfg.Owners.Any(o => Db.CuentaCorta(o) == cuenta)) return Err("El owner se define en la configuración del servidor.");
    var rol = db.Q1<string>("SELECT rol FROM usuarios WHERE cuenta=@c", new { c = cuenta });
    if (rol == null) return Err("No existe ese usuario.", 404);
    if (rol == "admin" && u.Rol != "owner") return Err("Solo el owner elimina administradores.", 403);
    var usos = db.Q1<long>(@"SELECT (SELECT COUNT(*) FROM pruebas WHERE tecnico=@c OR revisor=@c) + (SELECT COUNT(*) FROM instalaciones WHERE por=@c)
        + (SELECT COUNT(*) FROM sensores WHERE creado_por=@c OR modificado_por=@c) + (SELECT COUNT(*) FROM rondas WHERE creado_por=@c)", new { c = cuenta });
    if (usos > 0) return Err($"Esta cuenta ya tiene historial ({usos} registros): no se elimina para no perder quién hizo cada cosa. Cámbiele el rol a “Sin acceso”.", 409);
    db.X("DELETE FROM usuarios WHERE cuenta=@c", new { c = cuenta });
    db.Bitacora(u.Cuenta, "usuario.eliminar", cuenta, rol);
    return Results.Ok();
});

/* ================= Tags ================= */
g.MapGet("/api/sincronizacion", () => Results.Json(sincro.Estado));
g.MapPost("/api/tags/sincronizar", async (HttpContext ctx) =>
{
    if (!U(ctx).Admin) return SoloAdmin();
    await sincro.Sincronizar();
    db.Bitacora(U(ctx).Cuenta, "tags.sincronizar", "", sincro.Estado.Mensaje);
    return Results.Json(sincro.Estado);
});
g.MapGet("/api/centrales", () => Results.Json(db.Q(@"SELECT central, COUNT(*) AS tags, SUM(aplica) AS aplican, STRING_AGG(CASE WHEN unidad_gen IS NOT NULL THEN CAST(unidad_gen AS nvarchar(max)) END, ',') AS unidades FROM tags
    WHERE en_alcance=1 AND baja=0 AND central IS NOT NULL GROUP BY central ORDER BY central")));
g.MapGet("/api/tags", (string? central, string? q, string? estado) =>
{
    // "Todas" llega como central vacía (?central=): sin filtro de central.
    var r = db.TagsEstado(cfg, string.IsNullOrWhiteSpace(central) ? null : central).AsEnumerable();
    if (!string.IsNullOrWhiteSpace(q)) r = r.Where(t => $"{t["tid"]} {t["tag"]} {t["nombre_propuesto"]} {t["descripcion"]} {t["sensor_serie"]}".Contains(q, StringComparison.OrdinalIgnoreCase));
    if (!string.IsNullOrWhiteSpace(estado)) r = r.Where(t => (string?)t["estado_cal"] == estado);
    return Results.Json(r.ToList());
});
g.MapGet("/api/tags/{tid}", (string tid) =>
{
    var t = db.TagsEstado(cfg, null, tid).FirstOrDefault();
    if (t == null) return Err("No existe ese tag en el Gestor CT.", 404);
    var inst = db.Q(@"SELECT i.*, s.serie, s.tipo, s.elemento, s.fabricante, s.modelo, s.clase, u.nombre AS por_nombre FROM instalaciones i
        JOIN sensores s ON s.id=i.sensor_id LEFT JOIN usuarios u ON u.cuenta=i.por WHERE i.tid=@t ORDER BY i.desde DESC, i.id DESC", new { t = tid });
    var pruebas = db.Q(db.SqlPruebas + " WHERE p.tid=@t AND p.estado<>'anulada' ORDER BY p.inicio DESC", new { t = tid });
    return Results.Json(new { tag = t, instalaciones = inst, pruebas });
});
// Asignación del técnico (opción C): si el tag está en una ronda en curso suya; si no, la prueba es "fuera de ronda" y pide motivo.
g.MapGet("/api/tags/{tid}/asignacion", (HttpContext ctx, string tid) =>
{
    var (en, ronda, central) = db.Asignacion(tid, U(ctx).Cuenta, DateOnly.FromDateTime(DateTime.Today));
    return central == null ? Err("No existe ese tag.", 404) : Results.Json(new { tid, central, en_ronda = en, ronda });
});
// Rondas del técnico: las en curso hoy que le tocan (asignado o ronda sin técnicos) y las próximas programadas.
g.MapGet("/api/mis-rondas", (HttpContext ctx) =>
{
    var cuenta = U(ctx).Cuenta;
    var mias = db.Rondas(cfg, null).Where(r => (string?)r["estado"] != "cerrada" && (((string[])r["tecnicos"]!).Length == 0 || ((string[])r["tecnicos"]!).Contains(cuenta))).ToList();
    return Results.Json(new { en_curso = mias.Where(r => (string?)r["estado"] == "en_curso").OrderBy(r => (string?)r["central"]).ToList(),
        proximas = mias.Where(r => (string?)r["estado"] == "programada").OrderBy(r => (string?)r["inicio"]).Take(5).ToList() });
});
g.MapPut("/api/tags/{tid}/alcance", (HttpContext ctx, string tid, AlcanceDto d) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    var motivo = (d.Motivo ?? "").Trim();
    if (!d.Aplica && motivo.Length < 3) return Err("Indique por qué este tag no se verifica (p. ej. RTD de estator, no extraíble).");
    var n = db.X("UPDATE tags SET aplica=@a, motivo_no_aplica=@m WHERE tid=@t", new { a = d.Aplica ? 1 : 0, m = d.Aplica ? null : motivo, t = tid });
    if (n == 0) return Err("No existe ese tag.", 404);
    db.Bitacora(u.Cuenta, d.Aplica ? "tag.aplica" : "tag.no_aplica", tid, motivo);
    return Results.Json(db.TagsEstado(cfg, null, tid).FirstOrDefault());
});

/* ================= Sensores ================= */
g.MapGet("/api/sensores", (string? q, bool? libres) =>
{
    var r = db.Q(@"SELECT s.*, i.tid, t.tag, t.central FROM sensores s
        LEFT JOIN instalaciones i ON i.sensor_id=s.id AND i.hasta IS NULL LEFT JOIN tags t ON t.tid=i.tid ORDER BY s.modificado DESC").AsEnumerable();
    if (libres == true) r = r.Where(s => s["tid"] == null);
    if (!string.IsNullOrWhiteSpace(q)) r = r.Where(s => $"{s["serie"]} {s["fabricante"]} {s["modelo"]} {s["elemento"]} {s["tag"]} {s["tid"]}".Contains(q, StringComparison.OrdinalIgnoreCase));
    return Results.Json(r.Take(500).ToList());
});
g.MapGet("/api/sensores/{id:long}", (long id) =>
{
    var s = db.Q(@"SELECT s.*, i.tid, t.tag, t.central FROM sensores s LEFT JOIN instalaciones i ON i.sensor_id=s.id AND i.hasta IS NULL
        LEFT JOIN tags t ON t.tid=i.tid WHERE s.id=@id", new { id }).FirstOrDefault();
    if (s == null) return Err("No existe ese sensor.", 404);
    var inst = db.Q("SELECT i.*, t.tag, t.central FROM instalaciones i LEFT JOIN tags t ON t.tid=i.tid WHERE i.sensor_id=@id ORDER BY i.desde DESC, i.id DESC", new { id });
    var pruebas = db.Q(db.SqlPruebas + " WHERE p.sensor_id=@id AND p.estado<>'anulada' ORDER BY p.inicio DESC", new { id });
    return Results.Json(new { sensor = s, instalaciones = inst, pruebas });
});
g.MapPost("/api/sensores", (HttpContext ctx, SensorDto d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    var e = d.Validar(); if (e != null) return Err(e);
    // La serie es opcional: solo se controla que no se repita cuando existe (misma marca, o los dos sin marca).
    if (d.Serie != null && db.Q1<long?>($"SELECT id FROM sensores WHERE (fabricante=@f OR (fabricante IS NULL AND @f IS NULL)) AND serie=@s", new { f = d.Fabricante, s = d.Serie }) is long ya)
        return Results.Json(new { error = $"Ya existe un sensor {d.Fabricante ?? "sin marca"} con la serie {d.Serie}.", id = ya }, statusCode: 409);
    var id = db.Insertar(@"INSERT INTO sensores (serie, tipo, elemento, fabricante, modelo, r0, hilos, clase, diametro_mm, longitud_mm, insercion_mm,
        material_vaina, cabezal, cable_m, r_cable_ohm, rango_min, rango_max, notas, creado, creado_por, modificado, modificado_por, diametro_vaina_mm, longitud_pulg, insercion_pulg)
        VALUES (@Serie,@Tipo,@Elemento,@Fabricante,@Modelo,@R0,@Hilos,@Clase,@DiametroMm,@LongitudMm,@InsercionMm,@MaterialVaina,@Cabezal,@CableM,@RCableOhm,
        @RangoMin,@RangoMax,@Notas,@t,@u,@t,@u,@DiametroVainaMm,@LongitudPulg,@InsercionPulg)", d.Param(Db.Ahora(), u.Cuenta));
    db.Bitacora(u.Cuenta, "sensor.crear", id.ToString(), $"{d.Fabricante} {d.Modelo} · {d.Serie ?? "sin serie"}".Trim());
    return Results.Json(db.Q("SELECT * FROM sensores WHERE id=@id", new { id }).First());
});
g.MapPut("/api/sensores/{id:long}", (HttpContext ctx, long id, SensorDto d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    var e = d.Validar(); if (e != null) return Err(e);
    if (d.Serie != null && db.Q1<long?>($"SELECT id FROM sensores WHERE (fabricante=@f OR (fabricante IS NULL AND @f IS NULL)) AND serie=@s AND id<>@id", new { f = d.Fabricante, s = d.Serie, id }) != null)
        return Err($"Ya existe otro sensor {d.Fabricante ?? "sin marca"} con la serie {d.Serie}.", 409);
    var antes = db.Q("SELECT * FROM sensores WHERE id=@id", new { id }).FirstOrDefault();
    if (antes == null) return Err("No existe ese sensor.", 404);
    var p = d.Param(Db.Ahora(), u.Cuenta); p.Add("id", id);
    db.X(@"UPDATE sensores SET serie=@Serie, tipo=@Tipo, elemento=@Elemento, fabricante=@Fabricante, modelo=@Modelo, r0=@R0, hilos=@Hilos, clase=@Clase,
        diametro_mm=@DiametroMm, longitud_mm=@LongitudMm, insercion_mm=@InsercionMm, material_vaina=@MaterialVaina, cabezal=@Cabezal, cable_m=@CableM,
        diametro_vaina_mm=@DiametroVainaMm, longitud_pulg=@LongitudPulg, insercion_pulg=@InsercionPulg,
        r_cable_ohm=@RCableOhm, rango_min=@RangoMin, rango_max=@RangoMax, notas=@Notas, modificado=@t, modificado_por=@u WHERE id=@id", p);
    db.Bitacora(u.Cuenta, "sensor.editar", id.ToString(), JsonSerializer.Serialize(antes));
    return Results.Json(db.Q("SELECT * FROM sensores WHERE id=@id", new { id }).First());
});

/* ================= Instalaciones (qué sensor tiene cada tag) ================= */
g.MapPost("/api/instalaciones", (HttpContext ctx, InstalarDto d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    if (db.Q1<string>("SELECT tid FROM tags WHERE tid=@t", new { t = d.Tid }) == null) return Err("No existe ese tag.", 404);
    if (db.Q1<long?>("SELECT id FROM sensores WHERE id=@s", new { s = d.SensorId }) == null) return Err("No existe ese sensor.", 404);
    var r = db.Instalar(d.Tid!, d.SensorId, (d.Motivo ?? "").Trim(), u.Cuenta);
    return r.error != null ? Err(r.error) : Results.Json(db.Q("SELECT * FROM instalaciones WHERE id=@id", new { id = r.id }).First());
});
g.MapPost("/api/instalaciones/{id:long}/retirar", (HttpContext ctx, long id, RetirarDto d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    var n = db.X("UPDATE instalaciones SET hasta=@h, motivo_retiro=@m WHERE id=@id AND hasta IS NULL", new { h = Db.Ahora(), m = (d.Motivo ?? "").Trim(), id });
    if (n == 0) return Err("Esa instalación no existe o ya estaba cerrada.", 404);
    db.Bitacora(u.Cuenta, "instalacion.retirar", id.ToString(), d.Motivo);
    return Results.Ok();
});

/* ================= Pruebas ================= */
// Envío desde la Estación: el cuerpo se guarda tal cual (comprimido) y su huella SHA-256 es el acuse.
g.MapPost("/api/pruebas", async (HttpContext ctx) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    if (ctx.Request.ContentLength > 64_000_000) return Err("Prueba demasiado grande (máx. 64 MB).", 413);
    using var ms = new MemoryStream(); await ctx.Request.Body.CopyToAsync(ms); var bytes = ms.ToArray();
    var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
    PruebaEnvio? p;
    try { p = JsonSerializer.Deserialize<PruebaEnvio>(bytes, JS); } catch (JsonException ex) { return Err("JSON no válido: " + ex.Message); }
    if (p == null) return Err("Cuerpo vacío.");
    var r = db.GuardarPrueba(p, bytes, hash, u, cfg);
    db.X("INSERT INTO envios (prueba_id, recibido, hash, bytes, cuenta, resultado) VALUES (@p,@t,@h,@b,@c,@r)",
        new { p = p.Id ?? "", t = Db.Ahora(), h = hash, b = bytes.Length, c = u.Cuenta, r = r.error ?? (r.repetido ? "repetido" : "ok") });
    if (r.error != null) return Err(r.error, r.status);
    return Results.Json(db.Acuse(p.Id!, r.repetido));
});
g.MapGet("/api/pruebas/{id}/acuse", (string id) => db.Q1<string>("SELECT id FROM pruebas WHERE id=@id", new { id }) == null ? Err("El servidor no tiene esa prueba.", 404) : Results.Json(db.Acuse(id, true)));
g.MapGet("/api/pruebas", (string? estado, string? central, string? tid, long? sensor_id, long? ronda_id, bool? simuladas, int? limite, string? ids) =>
{
    var w = new List<string>(); var prm = new DynamicParameters();
    // ids=a,b,c: estado actual de pruebas puntuales (la Estación consulta así la revisión del ingeniero de sus pruebas enviadas).
    var lista = (ids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(x => Guid.TryParse(x, out _)).Take(300).ToList();
    if (lista.Count > 0) { w.Add("p.id IN @ids"); prm.Add("ids", lista); simuladas = true; }
    if (!string.IsNullOrWhiteSpace(estado)) { w.Add("p.estado=@estado"); prm.Add("estado", estado); }
    else if (lista.Count == 0) w.Add("p.estado<>'anulada'");                          // las anuladas solo con estado=anulada
    if (!string.IsNullOrWhiteSpace(central)) { w.Add("p.central=@central"); prm.Add("central", central); }
    if (!string.IsNullOrWhiteSpace(tid)) { w.Add("p.tid=@tid"); prm.Add("tid", tid); }
    if (sensor_id != null) { w.Add("p.sensor_id=@sid"); prm.Add("sid", sensor_id); }
    if (ronda_id == 0) w.Add("p.ronda_id IS NULL");                                 // ronda_id=0: pruebas sin ronda
    else if (ronda_id != null) { w.Add("p.ronda_id=@rid"); prm.Add("rid", ronda_id); }
    if (simuladas != true) w.Add("p.simulada=0");
    prm.Add("lim", Math.Clamp(limite ?? 300, 1, 2000));
    return Results.Json(db.Q(db.SqlPruebas + (w.Count > 0 ? " WHERE " + string.Join(" AND ", w) : "") + " ORDER BY p.inicio DESC" + db.Lim("@lim"), prm));
});
g.MapGet("/api/pruebas/{id}", (string id, bool? muestras) =>
{
    var p = db.Q(db.SqlPruebas + " WHERE p.id=@id", new { id }).FirstOrDefault();
    if (p == null) return Err("No existe esa prueba.", 404);
    var puntos = db.Q("SELECT * FROM puntos WHERE prueba_id=@id ORDER BY n", new { id });
    var sensor = db.Q("SELECT * FROM sensores WHERE id=@s", new { s = p["sensor_id"] }).FirstOrDefault();
    object? m = muestras == true ? db.Q("SELECT i, t, hora, bloque, consigna, calor, estable_eq, t_ref, t_sen, r_sen FROM muestras WHERE prueba_id=@id ORDER BY i", new { id }) : null;
    var envios = db.Q("SELECT recibido, hash, bytes, cuenta, resultado FROM envios WHERE prueba_id=@id ORDER BY recibido", new { id });
    var correcciones = db.Q(db.SqlCorrecciones + " WHERE k.prueba_id=@id ORDER BY k.solicitada", new { id });
    return Results.Json(new { prueba = p, puntos, sensor, muestras = m, envios, correcciones });
});
/* Descartes: la Estación avisa cada prueba que no se envió (descartada por el técnico, detenida o interrumpida), con su motivo.
   Es idempotente (el mismo id se acepta una sola vez) para que la Estación pueda reintentar sin duplicar. */
g.MapPost("/api/descartes", (HttpContext ctx, DescarteEnvio d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    if (!Guid.TryParse(d.Id, out var g)) return Err("El id de la prueba debe ser un GUID.");
    var id = g.ToString("D"); var motivo = (d.Motivo ?? "").Trim();
    if (motivo.Length < 3) return Err("Falta el motivo del descarte.");
    if (d.Origen is not ("tecnico" or "detenida" or "interrumpida")) return Err("Origen no válido (tecnico, detenida o interrumpida).");
    if (db.Q1<string>("SELECT id FROM pruebas WHERE id=@id", new { id }) != null) return Err("Esa prueba ya fue enviada al servidor: no se puede descartar.", 409);
    var tag = string.IsNullOrWhiteSpace(d.Tid) ? null : db.Q("SELECT tid, tag, central FROM tags WHERE tid=@t", new { t = d.Tid }).FirstOrDefault();
    var serie = d.SensorId == null ? null : db.Q1<string>("SELECT serie FROM sensores WHERE id=@s", new { s = d.SensorId });
    static string? Utc(string? s) => DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var x) ? x.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) : null;
    d.Inicio = Utc(d.Inicio); d.Fin = Utc(d.Fin); d.Descartada = Utc(d.Descartada);
    // El mismo id se acepta una sola vez (las escrituras pasan de a una por Db.X).
    var n = db.X(@"INSERT INTO descartes (prueba_id, tid, tag_nombre, central, sensor_id, sensor_serie, tecnico, estacion, inicio, fin, descartada, tipo, resultado,
          simulada, n_puntos, error_max, motivo, origen, hash, recibido)
        SELECT @id,@tid,@tag,@cen,@sid,@serie,@tec,@est,@ini,@fin,@des,@tipo,@res,@sim,@np,@em,@mot,@ori,@h,@t
        WHERE NOT EXISTS (SELECT 1 FROM descartes WHERE prueba_id=@id)",
        new { id, tid = tag?["tid"], tag = tag?["tag"], cen = tag?["central"], sid = d.SensorId, serie, tec = u.Cuenta, est = d.Estacion, ini = d.Inicio, fin = d.Fin, des = d.Descartada,
            tipo = d.Tipo, res = d.Resultado, sim = d.Simulada ? 1 : 0, np = d.NPuntos, em = Db.Finito(d.ErrorMax), mot = motivo.Length > 500 ? motivo[..500] : motivo, ori = d.Origen, h = d.Hash, t = Db.Ahora() });
    if (n > 0) db.Bitacora(u.Cuenta, "descarte.recibir", id, $"{tag?["tag"] ?? "prueba libre"} · {d.Origen} · {motivo}");
    return Results.Json(new { id, nuevo = n > 0 });
});
g.MapGet("/api/descartes", (string? tid, long? sensor_id, string? central, string? hasta, int? dias, int? limite) =>
{
    var w = new List<string>(); var prm = new DynamicParameters();
    if (!string.IsNullOrWhiteSpace(tid)) { w.Add("d.tid=@tid"); prm.Add("tid", tid); }
    if (sensor_id != null) { w.Add("d.sensor_id=@sid"); prm.Add("sid", sensor_id); }
    if (!string.IsNullOrWhiteSpace(central)) { w.Add("d.central=@central"); prm.Add("central", central); }
    // hasta + dias: descartes en los N días anteriores a una fecha (p. ej. antes de la prueba que se está revisando).
    if (DateTimeOffset.TryParse(hasta, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var h))
    {
        w.Add("d.inicio <= @hasta AND d.inicio >= @desde");
        prm.Add("hasta", h.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
        prm.Add("desde", h.UtcDateTime.AddDays(-Math.Clamp(dias ?? 30, 1, 366)).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture));
    }
    prm.Add("lim", Math.Clamp(limite ?? 200, 1, 2000));
    return Results.Json(db.Q("SELECT d.*, u.nombre AS tecnico_nombre FROM descartes d LEFT JOIN usuarios u ON u.cuenta=d.tecnico"
        + (w.Count > 0 ? " WHERE " + string.Join(" AND ", w) : "") + " ORDER BY d.inicio DESC" + db.Lim("@lim"), prm));
});
// Fotos de la ficha del sensor (inmutables: quedan cubiertas por la huella del envío).
g.MapGet("/api/pruebas/{id}/fotos/{n:int}", (HttpContext ctx, string id, int n) =>
{
    var f = db.Q("SELECT mime, datos FROM fotos_prueba WHERE prueba_id=@id AND n=@n", new { id, n }).FirstOrDefault();
    if (f == null) return Err("No existe esa foto.", 404);
    ctx.Response.Headers.CacheControl = "private, max-age=86400";
    return Results.File((byte[])f["datos"]!, (string)f["mime"]!);
});
// Informe de una prueba en PDF, para verlo en el navegador (inline): lo usa TRAZA › Tags («Ver informe») sin pasar por Calibraciones.
// ?descargar=true lo baja como archivo (botón «Descargar PDF» de la prueba, igual que en presión).
g.MapGet("/api/pruebas/{id}/informe.pdf", async (HttpContext ctx, string id, bool? descargar) =>
{
    if (!U(ctx).Tecnico) return SoloTec();
    (byte[] datos, string nombre)? z;
    try { z = await archivero.PdfPrueba(id); } catch (Exception e) { return Err("No se pudo generar el PDF: " + e.Message, 500); }
    if (z == null) return Err("No existe esa prueba.", 404);
    ctx.Response.Headers.ContentDisposition = $"{(descargar == true ? "attachment" : "inline")}; filename*=UTF-8''{Uri.EscapeDataString(z.Value.nombre)}";
    return Results.File(z.Value.datos, "application/pdf");
});
/* ================= Patrones de referencia y calibraciones del pozo ================= */
// Patrones: los registra un técnico o admin con los datos del certificado (bitácora). ?serie= devuelve primero el certificado
// vigente en ?fecha= (o hoy) y luego los demás de esa sonda, del más reciente al más antiguo.
g.MapGet("/api/patrones", (string? serie, string? fecha) =>
{
    var f = DateOnly.TryParse(fecha, CultureInfo.InvariantCulture, out var d) ? d.ToString("yyyy-MM-dd") : DateTime.Today.ToString("yyyy-MM-dd");
    return Results.Json(db.Q("SELECT p.*, u.nombre AS creado_por_nombre FROM patrones p LEFT JOIN usuarios u ON u.cuenta=p.creado_por WHERE p.activo=1"
        + (string.IsNullOrWhiteSpace(serie) ? "" : " AND p.serie=@s")
        + " ORDER BY CASE WHEN @f BETWEEN COALESCE(p.fecha_cal,'') AND COALESCE(p.vence,'') THEN 0 ELSE 1 END, p.fecha_cal DESC, p.id DESC", new { s = serie?.Trim(), f }));
});
g.MapPost("/api/patrones", (HttpContext ctx, PatronDto d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    var e = d.Validar(); if (e != null) return Err(e);
    var id = db.Insertar(@"INSERT INTO patrones (tipo, fabricante, modelo, serie, descripcion, certificado, laboratorio, fecha_cal, vence, u_k2, conversion, r0, alfa, delta, beta, notas, creado, creado_por, modificado, modificado_por)
        VALUES ('sonda_referencia',@Fabricante,@Modelo,@Serie,@Descripcion,@Certificado,@Laboratorio,@FechaCal,@Vence,@UK2,@Conversion,@R0,@Alfa,@Delta,@Beta,@Notas,@t,@u,@t,@u)",
        new { d.Fabricante, d.Modelo, d.Serie, d.Descripcion, d.Certificado, d.Laboratorio, d.FechaCal, d.Vence, d.UK2, d.Conversion, d.R0, d.Alfa, d.Delta, d.Beta, d.Notas, t = Db.Ahora(), u = u.Cuenta });
    db.Bitacora(u.Cuenta, "patron.crear", id.ToString(), $"{d.Serie} · certificado {d.Certificado} · {d.FechaCal}…{d.Vence}");
    return Results.Json(db.Q("SELECT * FROM patrones WHERE id=@id", new { id }).First());
});
g.MapPut("/api/patrones/{id:long}", (HttpContext ctx, long id, PatronDto d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    var e = d.Validar(); if (e != null) return Err(e);
    var antes = db.Q("SELECT * FROM patrones WHERE id=@id", new { id }).FirstOrDefault();
    if (antes == null) return Err("No existe ese patrón.", 404);
    db.X(@"UPDATE patrones SET fabricante=@Fabricante, modelo=@Modelo, serie=@Serie, descripcion=@Descripcion, certificado=@Certificado, laboratorio=@Laboratorio,
        fecha_cal=@FechaCal, vence=@Vence, u_k2=@UK2, conversion=@Conversion, r0=@R0, alfa=@Alfa, delta=@Delta, beta=@Beta, notas=@Notas, activo=@act, modificado=@t, modificado_por=@u WHERE id=@id",
        new { d.Fabricante, d.Modelo, d.Serie, d.Descripcion, d.Certificado, d.Laboratorio, d.FechaCal, d.Vence, d.UK2, d.Conversion, d.R0, d.Alfa, d.Delta, d.Beta, d.Notas, act = d.Activo ? 1 : 0, t = Db.Ahora(), u = u.Cuenta, id });
    db.Bitacora(u.Cuenta, "patron.editar", id.ToString(), JsonSerializer.Serialize(antes));
    return Results.Json(db.Q("SELECT * FROM patrones WHERE id=@id", new { id }).First());
});

// Calibración del pozo enviada por la Estación. Se revalida el patrón (existe, vigente en la fecha y con los mismos coeficientes
// que el 9143) salvo en calibraciones simuladas. Idempotente por id + huella, como las pruebas.
g.MapPost("/api/calibraciones-pozo", async (HttpContext ctx) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    using var ms = new MemoryStream(); await ctx.Request.Body.CopyToAsync(ms); var bytes = ms.ToArray();
    if (bytes.Length > 40_000_000) return Err("Calibración demasiado grande.", 413);
    var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
    System.Text.Json.Nodes.JsonObject? p;
    try { p = System.Text.Json.Nodes.JsonNode.Parse(bytes) as System.Text.Json.Nodes.JsonObject; } catch (JsonException ex) { return Err("JSON no válido: " + ex.Message); }
    if (p == null || (string?)p["tipo"] != "calibracion_pozo" || !Guid.TryParse((string?)p["id"], out var g)) return Err("No es una calibración del pozo válida.");
    var id = g.ToString("D");
    var previa = db.Q1<string>("SELECT hash FROM calibraciones_pozo WHERE id=@id", new { id });
    if (previa != null) return previa == hash ? Results.Json(db.Q("SELECT id, hash, recibida, estado FROM calibraciones_pozo WHERE id=@id", new { id }).First())
        : Err("Ya existe una calibración con ese id y otro contenido.", 409);
    if ((p["lecturas"] as System.Text.Json.Nodes.JsonArray)?.Count is not > 0) return Err("La calibración no tiene lecturas.");
    var simulada = (bool?)p["simulada"] == true;
    var inicio = DateTimeOffset.TryParse((string?)p["inicio"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var di) ? di : DateTimeOffset.Now;
    long? patronId = (long?)p["patron"]?["id"];
    if (!simulada)
    {
        var pat = patronId == null ? null : db.Q("SELECT * FROM patrones WHERE id=@id", new { id = patronId }).FirstOrDefault();
        if (pat == null) return Err("La calibración no tiene un patrón registrado en el servidor.");
        var dia = inicio.LocalDateTime.ToString("yyyy-MM-dd");
        if (string.CompareOrdinal(dia, (string?)pat["fecha_cal"] ?? "9") < 0 || string.CompareOrdinal(dia, (string?)pat["vence"] ?? "") > 0)
            return Err("El certificado del patrón no estaba vigente en la fecha de la calibración.");
        var k = p["constantes"];
        foreach (var (c, col) in new[] { ("ref_r0", "r0"), ("ref_alfa", "alfa"), ("ref_delta", "delta"), ("ref_beta", "beta") })
        {
            double? a = (double?)k?[c], b = pat[col] is double x ? x : pat[col] is long l ? l : null;
            if (a is not double av || b is not double bv || Math.Abs(av - bv) > 2e-5 * Math.Max(Math.Abs(av), Math.Abs(bv)) + 1e-9)
                return Err($"El coeficiente {col.ToUpperInvariant()} de la sonda en el 9143 no coincide con el certificado del patrón.");
        }
    }
    var res = p["resultados"];
    using var gz = new MemoryStream();
    using (var z = new GZipStream(gz, CompressionLevel.SmallestSize, true)) z.Write(bytes);
    db.X(@"INSERT INTO calibraciones_pozo (id, equipo_serie, equipo_idn, estacion, version_estacion, tecnico, inicio, fin, terminacion, alcance, simulada, patron_id, conformidad, u_max, vence,
          hash, bytes, paquete_gz, recibida, estado)
        VALUES (@id,@es,@ei,@est,@ver,@tec,@ini,@fin,@ter,@alc,@sim,@pat,@conf,@umax,@vence,@h,@b,@gz,@t,@estado)",
        new { id, es = (string?)p["equipo"]?["serie"], ei = (string?)p["equipo"]?["idn"], est = (string?)p["estacion"], ver = (string?)p["version_estacion"], tec = u.Cuenta,
            ini = inicio.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture), fin = (string?)p["fin"], ter = (string?)p["terminacion"], alc = (string?)p["alcance"],
            sim = simulada ? 1 : 0, pat = patronId, conf = (string?)res?["conformidad"], umax = (double?)res?["U_max"],
            vence = inicio.LocalDateTime.AddDays(cfg.IntervaloCalibracionPozoDias).ToString("yyyy-MM-dd"),
            h = hash, b = bytes.Length, gz = gz.ToArray(), t = Db.Ahora(), estado = simulada ? "simulada" : "recibida" });
    db.Bitacora(u.Cuenta, "calpozo.recibir", id, $"{(string?)p["equipo"]?["idn"]} · {(string?)res?["conformidad"]}{(simulada ? " · SIMULADA" : "")}");
    return Results.Json(db.Q("SELECT id, hash, recibida, estado FROM calibraciones_pozo WHERE id=@id", new { id }).First());
});
const string SqlCalPozo = @"SELECT c.id, c.equipo_serie, c.equipo_idn, c.estacion, c.tecnico, ut.nombre AS tecnico_nombre, c.inicio, c.fin, c.terminacion, c.alcance, c.simulada,
    c.patron_id, c.conformidad, c.u_max, c.vence, c.hash, c.bytes, c.recibida, c.estado, c.revisor, ur.nombre AS revisor_nombre, c.revisada, c.observaciones
    FROM calibraciones_pozo c LEFT JOIN usuarios ut ON ut.cuenta=c.tecnico LEFT JOIN usuarios ur ON ur.cuenta=c.revisor";
g.MapGet("/api/calibraciones-pozo", () => Results.Json(db.Q(SqlCalPozo + " ORDER BY c.inicio DESC" + db.Lim("200"))));
g.MapGet("/api/calibraciones-pozo/{id}", (string id) =>
{
    var c = db.Q(SqlCalPozo + " WHERE c.id=@id", new { id }).FirstOrDefault();
    if (c == null) return Err("No existe esa calibración.", 404);
    var gz = db.Q1<byte[]>("SELECT paquete_gz FROM calibraciones_pozo WHERE id=@id", new { id })!;
    using var z = new GZipStream(new MemoryStream(gz), CompressionMode.Decompress); using var sr = new StreamReader(z);
    var paq = System.Text.Json.Nodes.JsonNode.Parse(sr.ReadToEnd())!.AsObject();
    paq["registro"] = System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(c, JS));
    return Results.Content(paq.ToJsonString(), "application/json");
});
g.MapPost("/api/calibraciones-pozo/{id}/revisar", (HttpContext ctx, string id, RevisarDto d) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    var est = d.Decision switch { "aprobar" => "aprobada", "rechazar" => "rechazada", _ => null };
    if (est == null) return Err("Decisión no válida (aprobar o rechazar).");
    var obs = (d.Observaciones ?? "").Trim();
    if (est == "rechazada" && obs.Length < 3) return Err("Indique el motivo del rechazo en las observaciones.");
    var n = db.X("UPDATE calibraciones_pozo SET estado=@e, revisor=@r, revisada=@t, observaciones=@o WHERE id=@id AND (estado='recibida' OR (estado='simulada' AND @sim=1))",
        new { e = est, r = u.Cuenta, t = Db.Ahora(), o = obs, id, sim = cfg.PermitirAprobarSimuladas ? 1 : 0 });
    if (n == 0) return Err("La calibración no existe, ya fue revisada o es simulada.", 409);
    db.Bitacora(u.Cuenta, "calpozo." + est, id, obs);
    return Results.Json(db.Q(SqlCalPozo + " WHERE c.id=@id", new { id }).First());
});
g.MapPost("/api/pruebas/{id}/revisar", (HttpContext ctx, string id, RevisarDto d) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    var est = d.Decision switch { "aprobar" => "aprobada", "rechazar" => "rechazada", _ => null };
    if (est == null) return Err("Decisión no válida (aprobar o rechazar).");
    var obs = (d.Observaciones ?? "").Trim();
    // 14-12-2026: el comentario del ingeniero es obligatorio también para aprobar.
    if (obs.Length < 3) return Err(est == "rechazada" ? "Indique el motivo del rechazo en las observaciones." : "Escriba un comentario para aprobar la prueba.");
    // Las simuladas solo se revisan si la configuración lo permite (PermitirAprobarSimuladas: para practicar sin el pozo real).
    // 15-12-2026: una prueba ya aprobada también se puede rechazar (con motivo). Su informe archivado pasa a «Retirados».
    var antes = db.Q("SELECT estado, observaciones FROM pruebas WHERE id=@id", new { id }).FirstOrDefault();
    var n = db.X("UPDATE pruebas SET estado=@e, revisor=@r, revisada=@t, observaciones=@o WHERE id=@id AND (estado='recibida' OR (estado='simulada' AND @sim=1) OR (estado='aprobada' AND @e='rechazada'))",
        new { e = est, r = u.Cuenta, t = Db.Ahora(), o = obs, id, sim = cfg.PermitirAprobarSimuladas ? 1 : 0 });
    if (n == 0) return Err(cfg.PermitirAprobarSimuladas ? "La prueba no existe o ya fue revisada."
        : "La prueba no existe, es simulada o ya fue revisada.", 409);
    db.Bitacora(u.Cuenta, "prueba." + est, id, (string?)antes?["estado"] == "aprobada" ? $"estaba APROBADA (comentario anterior: «{antes?["observaciones"]}») · motivo: {obs}" : obs);
    archivero.Avisar();   // solo las aprobadas se guardan en la carpeta de su ronda (una que deja de estarlo pasa a «Retirados»)
    return Results.Json(db.Q(db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
});
/* Observaciones del ingeniero (14-12-2026): el administrador las agrega o cambia en cualquier estado, también después de aprobar
   o rechazar. Solo cambia ese texto: lo medido, el estado, la revisión (rev) y las observaciones del técnico no se tocan. Cada
   cambio queda en la bitácora con el texto anterior y el nuevo. Si la prueba ya está aprobada, el informe archivado pasa a
   «Sustituidos» y se vuelve a generar con el texto nuevo. Una prueba rechazada no puede quedar sin motivo. */
g.MapPut("/api/pruebas/{id}/observaciones", async Task<IResult> (HttpContext ctx, string id, ObservacionesDto d) =>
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
        db.X("UPDATE pruebas SET observaciones=@o WHERE id=@id", new { o = obs, id });
        db.Bitacora(u.Cuenta, "prueba.observaciones", id, $"antes: «{antes}» · ahora: «{obs}»");
        if ((string?)p["estado"] == "aprobada") await archivero.ObservacionesCambiadas(id);
    }
    return Results.Json(db.Q(db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
});
/* Anular una prueba (15-12-2026, solo administradores, con motivo): no se borra. Sale de listas, rondas e informes; guarda quién,
   cuándo, por qué y el estado que tenía. Su informe archivado (si estaba aprobada) pasa a «Retirados». Se puede restaurar. */
g.MapPost("/api/pruebas/{id}/anular", (HttpContext ctx, string id, AnularDto d) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    var motivo = (d.Motivo ?? "").Trim();
    if (motivo.Length < 5) return Err("Indique el motivo de la anulación (al menos 5 caracteres).");
    if (motivo.Length > 1000) motivo = motivo[..1000];
    var p = db.Q("SELECT estado, tag_nombre FROM pruebas WHERE id=@id", new { id }).FirstOrDefault();
    if (p == null) return Err("No existe esa prueba.", 404);
    if (db.Q1<long>("SELECT COUNT(*) FROM correcciones WHERE prueba_id=@id AND estado='pendiente'", new { id }) > 0) return Err("La prueba tiene una corrección por aprobar: revísela primero.", 409);
    var n = db.X("UPDATE pruebas SET estado_previo=estado, estado='anulada', anulada_por=@u, anulada_el=@t, motivo_anulacion=@m WHERE id=@id AND estado<>'anulada'",
        new { u = u.Cuenta, t = Db.Ahora(), m = motivo, id });
    if (n == 0) return Err("La prueba ya está anulada.", 409);
    db.Bitacora(u.Cuenta, "prueba.anulada", id, $"{p["tag_nombre"] ?? "prueba libre"} · estaba {p["estado"]} · motivo: {motivo}");
    archivero.Avisar();
    return Results.Json(db.Q(db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
});
g.MapPost("/api/pruebas/{id}/restaurar", (HttpContext ctx, string id) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    var p = db.Q("SELECT estado_previo, motivo_anulacion FROM pruebas WHERE id=@id AND estado='anulada'", new { id }).FirstOrDefault();
    if (p == null) return Err("La prueba no existe o no está anulada.", 409);
    db.X("UPDATE pruebas SET estado=COALESCE(estado_previo,'recibida'), estado_previo=NULL, anulada_por=NULL, anulada_el=NULL, motivo_anulacion=NULL WHERE id=@id AND estado='anulada'", new { id });
    db.Bitacora(u.Cuenta, "prueba.restaurada", id, $"vuelve a {p["estado_previo"] ?? "recibida"} · se había anulado por: {p["motivo_anulacion"]}");
    archivero.Avisar();
    return Results.Json(db.Q(db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
});
// Prueba libre (sensor sin tag): asociarla después a un tag. Queda como "prueba previa a la instalación".
g.MapPost("/api/pruebas/{id}/asociar", (HttpContext ctx, string id, AsociarDto d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    var t = db.Q("SELECT tid, tag, central FROM tags WHERE tid=@t", new { t = d.Tid }).FirstOrDefault();
    if (t == null) return Err("No existe ese tag.", 404);
    var p = db.Q("SELECT tid, sensor_id, inicio FROM pruebas WHERE id=@id", new { id }).FirstOrDefault();
    if (p == null) return Err("No existe esa prueba.", 404);
    if (p["tid"] != null) return Err("La prueba ya está asociada a un tag.", 409);
    db.X("UPDATE pruebas SET tid=@t, tag_nombre=@n, central=@c, ronda_id=@r WHERE id=@id",
        new { t = d.Tid, n = t["tag"], c = t["central"], r = db.RondaPara((string?)t["central"], d.Tid, (string)p["inicio"]!), id });
    if (d.Instalar) { var r = db.Instalar(d.Tid!, Convert.ToInt64(p["sensor_id"]), "Instalado después de una prueba libre", u.Cuenta); if (r.error != null) return Err(r.error); }
    db.Bitacora(u.Cuenta, "prueba.asociar", id, d.Tid);
    archivero.Avisar();
    return Results.Json(db.Q(db.SqlPruebas + " WHERE p.id=@id", new { id }).First());
});
/* Corregir una prueba ya enviada (28-11-2026): tag equivocado, clase u observaciones del técnico. Ver Db.CalcularCorreccion.
   Si el tag nuevo ya tiene una prueba en la misma ronda, responde 409 con "conflicto" para que se elija: intercambiar o dejar las dos. */
g.MapPost("/api/pruebas/{id}/corregir", (HttpContext ctx, string id, CorregirDto d) =>
{
    var u = U(ctx); if (!u.Tecnico) return SoloTec();
    var motivo = (d.Motivo ?? "").Trim();
    if (motivo.Length < 5) return Err("Indique el motivo de la corrección (al menos 5 caracteres).");
    if (motivo.Length > 1000) motivo = motivo[..1000];
    var est = db.Q1<string>("SELECT estado FROM pruebas WHERE id=@id", new { id });
    if (est == null) return Err("No existe esa prueba.", 404);
    if (est == "anulada") return Err("La prueba está anulada: restáurela antes de corregirla.", 409);
    if (est == "rechazada" && !u.Admin) return Err("Una prueba rechazada no se corrige: hay que repetirla.", 409);
    // Girar, reemplazar o quitar fotos que ya están: solo administradores (15-12-2026).
    if (d.CambiosFotos is { Count: > 0 } && !u.Admin) return SoloAdmin();
    try
    {
        var obj = new Db.ObjetivoCorreccion(d.Tid, d.Clase, d.Notas, d.Ficha, d.Fotos, d.ActualizarSensor == true, d.CambiosFotos);
        var k = db.CalcularCorreccion(id, obj, motivo);
        if (k.Cambios.Count == 0) return Err("No hay nada que corregir: los datos son iguales a los actuales.");
        var items = new List<(Db.CalculoCorreccion, Db.ObjetivoCorreccion)> { (k, obj) };
        if (k.CambiaTag && k.RondaId != null)
        {
            var otra = db.Q("SELECT id, tag_nombre, estado, inicio, resultado FROM pruebas WHERE tid=@t AND id<>@id AND ronda_id=@r AND estado IN ('recibida','aprobada') ORDER BY inicio DESC" + db.Lim("1"),
                new { t = k.Tid, id, r = k.RondaId }).FirstOrDefault();
            if (otra != null)
            {
                if (d.Conflicto is not ("intercambiar" or "dejar"))
                    return Results.Json(new { error = $"El tag {k.TagNombre} ya tiene una prueba en esta ronda.", conflicto = otra, tag_anterior = db.Q1<string>("SELECT tag_nombre FROM pruebas WHERE id=@id", new { id }) }, statusCode: 409);
                if (d.Conflicto == "intercambiar")
                {
                    if (k.TidAnterior == null) return Err("Esta prueba no tenía tag: no hay con qué intercambiar.");
                    var obj2 = new Db.ObjetivoCorreccion(k.TidAnterior, null, null);
                    items.Add((db.CalcularCorreccion((string)otra["id"]!, obj2, motivo), obj2));
                }
            }
        }
        var r = db.RegistrarCorreccion(items, motivo, u.Cuenta, directo: u.Admin);
        archivero.Avisar();
        return Results.Json(new { r.grupo, r.estado, pruebas = items.Count });
    }
    catch (ArgumentException e) { return Err(e.Message); }
    catch (InvalidOperationException e) { return Err(e.Message, 409); }
});
// El ingeniero aprueba o rechaza una corrección pendiente (de una prueba que ya estaba aprobada); un intercambio se revisa junto.
g.MapPost("/api/correcciones/{grupo}/revisar", (HttpContext ctx, string grupo, RevisarDto d) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    bool? aprobar = d.Decision switch { "aprobar" => true, "rechazar" => false, _ => null };
    if (aprobar == null) return Err("Decisión no válida (aprobar o rechazar).");
    var obs = (d.Observaciones ?? "").Trim(); if (obs.Length > 2000) obs = obs[..2000];
    if (aprobar == false && obs.Length < 3) return Err("Indique el motivo del rechazo en las observaciones.");
    try { var n = db.RevisarCorreccion(grupo, aprobar.Value, obs, u.Cuenta); archivero.Avisar(); return Results.Json(new { n }); }
    catch (ArgumentException e) { return Err(e.Message); }
    catch (InvalidOperationException e) { return Err(e.Message, 409); }
});
g.MapGet("/api/correcciones", (bool? pendientes) =>
    Results.Json(db.Q(db.SqlCorrecciones + (pendientes == true ? " WHERE k.estado='pendiente'" : "") + " ORDER BY k.solicitada DESC" + db.Lim("300"))));

/* ================= Rondas, calendario y tableros ================= */
g.MapGet("/api/rondas", (string? central, bool? cerradas) =>
    Results.Json(db.Rondas(cfg, string.IsNullOrWhiteSpace(central) ? null : central).Where(r => cerradas == true || (string?)r["estado"] != "cerrada").ToList()));
// Una ronda con sus tags (por unidad, con el sensor instalado y su prueba más reciente en la ronda) y todas sus pruebas: pestaña Rondas.
g.MapGet("/api/rondas/{id:long}", (long id) =>
{
    var r = db.Rondas(cfg, null, id).FirstOrDefault();
    if (r == null) return Err("No existe esa ronda.", 404);
    var tags = db.Q(@"SELECT t.tid, t.tag, t.nombre_propuesto, t.descripcion, t.unidad_gen, t.aplica, t.motivo_no_aplica,
            s.id AS sensor_id, s.fabricante AS sensor_marca, s.modelo AS sensor_modelo, s.serie AS sensor_serie
        FROM tags t OUTER APPLY (SELECT TOP 1 i.sensor_id FROM instalaciones i WHERE i.tid=t.tid AND i.hasta IS NULL ORDER BY i.desde DESC) ins
        LEFT JOIN sensores s ON s.id=ins.sensor_id
        WHERE t.central=@c AND t.en_alcance=1 AND t.baja=0 AND EXISTS (SELECT 1 FROM rondas r WHERE r.id=@id AND " + RondaPedido.SqlTagEnRonda("r", "t.tid", "t.unidad_gen") + @") ORDER BY t.tag",
        new { c = r["central"], id });
    // Tags agregados a mano a una ronda completa (no son de sus unidades): se marcan en la pestaña Rondas.
    var agregados = (string?)r["tipo"] == "completa" ? ((string[])r["tags"]!).ToHashSet() : [];
    foreach (var t in tags) t["agregado"] = agregados.Contains((string)t["tid"]!);
    var pruebas = db.Q(db.SqlPruebas + " WHERE p.ronda_id=@id AND p.estado<>'anulada' ORDER BY p.inicio DESC", new { id });
    // Estado de cada tag en la ronda: manda su prueba más reciente (las simuladas solo con el modo práctica).
    var ult = new Dictionary<string, Dictionary<string, object?>>();
    foreach (var p in pruebas)
        if (p["tid"] is string tid && (Convert.ToInt64(p["simulada"] ?? 0L) == 0 || cfg.PermitirAprobarSimuladas) && !ult.ContainsKey(tid)) ult[tid] = p;
    foreach (var t in tags)
    {
        var u = ult.GetValueOrDefault((string)t["tid"]!);
        t["prueba_ronda"] = u?["id"]; t["resultado_ronda"] = u?["resultado"]; t["fecha_ronda"] = u?["inicio"];
        t["estado_ronda"] = u == null ? "pendiente" : (string?)u["estado"] switch { "aprobada" => "aprobada", "rechazada" => "rechazada", _ => "por_aprobar" };
    }
    return Results.Json(new { ronda = r, tags, pruebas });
});
/* Agregar o quitar un tag de una ronda (15-12-2026, administradores; sin motivo, decisión del usuario): p. ej. un tag que no se
   hará en esta ronda sino en otra después. Se guarda en el calendario central de TRAZA (vale para temperatura y presión). Un tag
   que ya tiene pruebas en la ronda no se quita (anúlelas o muévalas primero). candidatos = tags de la central que no están. */
g.MapGet("/api/rondas/{id:long}/candidatos", (long id) =>
{
    var r = db.Rondas(cfg, null, id).FirstOrDefault(); if (r == null) return Err("No existe esa ronda.", 404);
    return Results.Json(db.Q(@"SELECT t.tid, t.tag, t.descripcion, t.unidad_gen FROM tags t WHERE t.central=@c AND t.en_alcance=1 AND t.baja=0
        AND NOT EXISTS (SELECT 1 FROM rondas r WHERE r.id=@id AND " + RondaPedido.SqlTagEnRonda("r", "t.tid", "t.unidad_gen") + ") ORDER BY t.tag", new { c = r["central"], id }));
});
g.MapPost("/api/rondas/{id:long}/tags", (HttpContext ctx, long id, TagRondaDto d) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    if (Centrales == null) return Err("El calendario central de rondas no está conectado.", 503);
    var r = db.Rondas(cfg, null, id).FirstOrDefault(); if (r == null) return Err("No existe esa ronda.", 404);
    var t = db.Q("SELECT tid, tag, central, unidad_gen FROM tags WHERE tid=@t", new { t = d.Tid }).FirstOrDefault();
    if (t == null || (string?)t["central"] != (string?)r["central"]) return Err($"Ese tag no es de {r["central"]}.", 400);
    var tid = (string)t["tid"]!; var agregar = d.Accion == "agregar";
    if (d.Accion is not ("agregar" or "quitar")) return Err("Acción no válida (agregar o quitar).");
    if (!agregar && db.Q1<long>("SELECT COUNT(*) FROM pruebas WHERE ronda_id=@id AND tid=@tid AND estado<>'anulada'", new { id, tid }) > 0)
        return Err($"{t["tag"]} ya tiene pruebas en esta ronda: no se puede quitar (anule o corrija esas pruebas primero).", 409);
    // De la ronda «por su tipo y unidades» (completa y de sus unidades): agregar = quitar la exclusión; quitar = excluirlo.
    var base_ = (string?)r["tipo"] == "completa" && RondaPedido.Incluye((string?)r.GetValueOrDefault("unidad_gen"), (string?)t["unidad_gen"]);
    var (err, st) = Centrales.PonerTag(id, tid, agregar ? (base_ ? null : "incluido") : (base_ ? "excluido" : null), agregar, u.Cuenta, (string?)t["tag"]);
    if (err != null) return Err(err, st);
    db.Bitacora(u.Cuenta, agregar ? "ronda.tag_agregado" : "ronda.tag_quitado", id.ToString(), $"{t["tag"]} · {r["nombre"]}");
    db.ReasignarRonda((string)r["central"]!);   // las pruebas de ese tag en esas fechas caen (o dejan de caer) en la ronda
    archivero.Avisar();
    return Results.Json(db.Rondas(cfg, null, id).First());
});
g.MapPost("/api/rondas", (HttpContext ctx, RondaDto d) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    if (Centrales != null)
    {
        // Calendario central: TRAZA valida (nombre, traslapes) y guarda; la copia de este módulo se refresca sola.
        if (d.Validar() is string ev) return Err(ev, 409);
        var (nid, err, st) = Centrales.Guardar(null, PedidoCentral(d, null, db), u.Cuenta);
        if (err != null) return Err(err, st == 400 ? 409 : st);
        db.Bitacora(u.Cuenta, "ronda.crear", nid.ToString(), $"{d.Central} {d.Inicio}…{d.Fin} · {d.Tipo} · calendario central");
        return Results.Json(db.Rondas(cfg, null, nid).First());
    }
    var e = d.Validar() ?? db.RondaChoca(d, null); if (e != null) return Err(e, 409);
    var id = db.Insertar(@"INSERT INTO rondas (central, nombre, inicio, fin, tecnicos, notas, cerrada, tipo, creado, creado_por, modificado)
        VALUES (@c,@n,@i,@f,@tec,@no,0,@tipo,@t,@u,@t)",
        new { c = d.Central, n = d.Nombre!.Trim(), i = d.Inicio, f = d.Fin, tec = string.Join(",", d.Tecnicos ?? []), no = d.Notas, tipo = d.Tipo, t = Db.Ahora(), u = u.Cuenta });
    db.GuardarTagsRonda(id, d);
    db.ReasignarRonda(d.Central!);
    archivero.Avisar();
    db.Bitacora(u.Cuenta, "ronda.crear", id.ToString(), $"{d.Central} {d.Inicio}…{d.Fin} · {d.Tipo}{(d.Tipo == "puntual" ? $" ({d.Tags!.Count} tags)" : "")}");
    return Results.Json(db.Rondas(cfg, null, id).First());
});
g.MapPut("/api/rondas/{id:long}", (HttpContext ctx, long id, RondaDto d) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    if (Centrales != null)
    {
        if (d.Validar() is string ev) return Err(ev, 409);
        var actual = Centrales.Una(id);
        if (actual == null) return Err("No existe esa ronda.", 404);
        var (_, err, st) = Centrales.Guardar(id, PedidoCentral(d, actual, db), u.Cuenta);
        if (err != null) return Err(err, st == 400 ? 409 : st);
        db.Bitacora(u.Cuenta, d.Cerrada ? "ronda.cerrar" : "ronda.editar", id.ToString(), $"{d.Central} {d.Inicio}…{d.Fin} · calendario central");
        return Results.Json(db.Rondas(cfg, null, id).First());
    }
    var e = d.Validar() ?? (d.Cerrada ? null : db.RondaChoca(d, id)); if (e != null) return Err(e, 409);
    var n = db.X("UPDATE rondas SET central=@c, nombre=@n, inicio=@i, fin=@f, tecnicos=@tec, notas=@no, cerrada=@ce, tipo=@tipo, modificado=@t WHERE id=@id",
        new { c = d.Central, n = d.Nombre!.Trim(), i = d.Inicio, f = d.Fin, tec = string.Join(",", d.Tecnicos ?? []), no = d.Notas, ce = d.Cerrada ? 1 : 0, tipo = d.Tipo, t = Db.Ahora(), id });
    if (n == 0) return Err("No existe esa ronda.", 404);
    db.GuardarTagsRonda(id, d);
    db.ReasignarRonda(d.Central!);
    archivero.Avisar();
    db.Bitacora(u.Cuenta, d.Cerrada ? "ronda.cerrar" : "ronda.editar", id.ToString(), $"{d.Central} {d.Inicio}…{d.Fin}");
    return Results.Json(db.Rondas(cfg, null, id).First());
});
g.MapDelete("/api/rondas/{id:long}", (HttpContext ctx, long id) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    if (Centrales != null)
    {
        // TRAZA pregunta a cada módulo (temperatura y presión) si la ronda tiene pruebas antes de eliminarla.
        var (err, st) = Centrales.Eliminar(id, u.Cuenta);
        if (err != null) return Err(err, st);
        db.Bitacora(u.Cuenta, "ronda.eliminar", id.ToString(), "calendario central");
        return Results.Ok();
    }
    if (db.Q1<long>("SELECT COUNT(*) FROM pruebas WHERE ronda_id=@id", new { id }) > 0) return Err("La ronda ya tiene pruebas: ciérrela en lugar de eliminarla.", 409);
    db.X("DELETE FROM rondas WHERE id=@id", new { id });
    db.Bitacora(u.Cuenta, "ronda.eliminar", id.ToString(), null);
    archivero.Avisar();
    return Results.Ok();
});
/* ---- Informe general por ronda y archivo de informes en el servidor (solo admins; solo pruebas aprobadas) ---- */
g.MapGet("/api/rondas/{id:long}/informe", (HttpContext ctx, long id) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    var d = db.InformeRonda(cfg, id);
    if (d == null) return Err("No existe esa ronda.", 404);
    d["firma"] = FirmaDe(u);
    archivero.AgregarArchivos(d);
    d["archivos"] = archivero.Lista((string)d["carpeta"]!);
    if (archivero.SharePointListo) d["sharepoint"] = archivero.EnlacesSharePoint((Dictionary<string, object?>)d["ronda"]!).carpeta;   // botón «Guardar en SharePoint»
    return Results.Json(d);
});
// Solo el informe general en PDF (al día, firmado por quien lo descarga), con el nombre de la ronda.
g.MapGet("/api/rondas/{id:long}/informe.pdf", async (HttpContext ctx, long id) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    (byte[] datos, string nombre)? z;
    try { z = await archivero.PdfGeneral(id, FirmaDe(u)); } catch (Exception e) { return Err("No se pudo generar el PDF: " + e.Message, 500); }
    return z == null ? Err("No existe esa ronda.", 404) : Results.File(z.Value.datos, "application/pdf", z.Value.nombre);
});
// Enviar por correo (02-12-2026): ventana tipo Outlook en TRAZA con vista previa del correo tal como llegará. El servidor arma
// la plantilla (franja TRAZA, ronda, indicadores, adjuntos y pie «enviado por TRAZA en nombre de…»), genera el PDF del informe
// general y/o el .zip y los ENVÍA con el Outlook de esta PC en segundo plano, desde la cuenta del usuario.
// Solo desde la PC donde corre TRAZA (el Outlook es el de esa PC). Sin destinatarios, abre el borrador en Outlook.
const string MensajeCorreo = "<p style=\"margin:0 0 8px\">Estimados:</p><p style=\"margin:0 0 8px\">Se adjunta el informe general de la ronda, generado a partir de las pruebas de verificación aprobadas. Incluye los parámetros de la ronda, los indicadores, los resultados por tag y el detalle de cada sensor con sus gráficas.</p><p style=\"margin:0 0 8px\">El archivo comprimido contiene, además, el informe en PDF y el libro de Excel de cada prueba aprobada, con sus datos, puntos y muestras.</p><p style=\"margin:0 0 8px\">Para consultas sobre este informe, responda a este correo.</p><p style=\"margin:0 0 8px\"><i>Mensaje generado por TRAZA · Gestor de Verificaciones de Temperatura.</i></p>";   // mensaje de sistema (02-12-2026): sin saludo personal ni firma; el pie ya dice «enviado por TRAZA en nombre de …»
// Con SharePoint (02-12-2026): el correo lleva ENLACES a la carpeta de la ronda en DIPE › TRAZA en vez de adjuntos (modo por defecto
// si la carpeta está configurada); antes de enviar se guardan ahí el informe general y el PDF y el Excel de cada prueba aprobada.
const string MensajeEnlaces = "<p style=\"margin:0 0 8px\">Estimados:</p><p style=\"margin:0 0 8px\">Se comparte el informe general de la ronda, generado a partir de las pruebas de verificación aprobadas. Incluye los parámetros de la ronda, los indicadores, los resultados por tag y el detalle de cada sensor con sus gráficas.</p><p style=\"margin:0 0 8px\">Los documentos están en el SharePoint de la unidad (DIPE › TRAZA): el informe general y, por cada prueba aprobada, su informe en PDF y su libro de Excel con los datos, puntos y muestras. Use los enlaces de este correo para abrirlos.</p><p style=\"margin:0 0 8px\">Para consultas sobre este informe, responda a este correo.</p><p style=\"margin:0 0 8px\"><i>Mensaje generado por TRAZA · Gestor de Verificaciones de Temperatura.</i></p>";
g.MapGet("/api/rondas/{id:long}/correo/vista", (HttpContext ctx, long id, bool? pdf, bool? zip, bool? enlaces) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    var d = db.InformeRonda(cfg, id); if (d == null) return Err("No existe esa ronda.", 404);
    var sp = archivero.SharePointListo; var conEnlaces = sp && enlaces != false;
    var (asunto, html, adjuntos) = CorreoOutlook.ArmarRonda(d, pdf != false, zip != false, string.IsNullOrWhiteSpace(u.Nombre) ? u.Cuenta : u.Nombre,
        conEnlaces ? archivero.EnlacesSharePoint((Dictionary<string, object?>)d["ronda"]!) : null);
    html = html.Replace("src=\"cid:", "src=\"comun/");   // logos incrustados: en la vista previa se sirven por /comun
    var k = html.IndexOf(CorreoOutlook.Marca);
    var (nPdf, nZip) = Archivero.NombresAdjuntos((Dictionary<string, object?>)d["ronda"]!);
    return Results.Json(new { asunto, antes = html[..k], despues = html[(k + CorreoOutlook.Marca.Length)..], mensaje = conEnlaces ? MensajeEnlaces : MensajeCorreo,
        mensajes = new { adjuntos = MensajeCorreo, enlaces = MensajeEnlaces }, adjuntos = new[] { nPdf, nZip }, sharepoint = sp, enlaces = conEnlaces,
        local = ctx.Connection.RemoteIpAddress is not { } ip || IPAddress.IsLoopback(ip) });
});
g.MapPost("/api/rondas/{id:long}/correo", async (HttpContext ctx, long id, CorreoDto c) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    if (ctx.Connection.RemoteIpAddress is { } ip && !IPAddress.IsLoopback(ip))
        return Err("«Enviar por correo» usa el Outlook de la PC donde corre TRAZA, así que solo funciona desde esa PC. Desde aquí, use «Descargar informe (PDF)» y «Descargar todo (.zip)» y adjúntelos.", 409);
    var d = db.InformeRonda(cfg, id); if (d == null) return Err("No existe esa ronda.", 404);
    static List<string> Lista(string? s) => (s ?? "").Split([';', ',', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    var correoOk = new System.Text.RegularExpressions.Regex(@"^[^@\s<>]+@[^@\s<>]+\.[^@\s<>]+$");
    var para = Lista(c.Para); var copia = Lista(c.Cc); var enviar = para.Count > 0;
    var malos = para.Concat(copia).Where(x => !correoOk.IsMatch(x)).ToList();
    if (malos.Count > 0) return Err("Revise estas direcciones: " + string.Join(", ", malos));
    if (para.Count + copia.Count > 30) return Err("Demasiados destinatarios (máximo 30).");
    var conEnlaces = c.Enlaces == true;
    if (conEnlaces && !archivero.SharePointListo) return Err("La carpeta de SharePoint no está disponible en esta PC (GestorCT:SharePointCarpeta). Envíe con adjuntos o sincronice la carpeta TRAZA de DIPE con OneDrive.", 409);
    bool conPdf = !conEnlaces && c.Pdf != false, conZip = !conEnlaces && c.Zip != false;
    if (enviar && !conEnlaces && !conPdf && !conZip) return Err("Elija al menos un adjunto.");
    try
    {
        var remitente = string.IsNullOrWhiteSpace(u.Nombre) ? u.Cuenta : u.Nombre;
        var firma = FirmaDe(u);
        // Con enlaces: primero se guardan los documentos en la carpeta de SharePoint (OneDrive los sube); el correo apunta a ellos.
        (string carpeta, string informe, int archivos, bool subido)? sp = null;
        if (conEnlaces)
        {
            sp = await archivero.PublicarSharePoint(id, firma); if (sp == null) return Err("No existe esa ronda.", 404);
            db.Bitacora(u.Cuenta, "ronda.sharepoint", id.ToString(), $"documentos en SharePoint ({sp.Value.archivos} archivos nuevos o actualizados): {sp.Value.carpeta}");
        }
        var (asuntoDef, plantilla, _) = CorreoOutlook.ArmarRonda(d, conPdf, conZip, remitente, sp is { } e ? (e.carpeta, e.informe) : null);
        var mensaje = CorreoOutlook.Limpiar(c.MensajeHtml ?? c.MensajeHtmlCamel);
        if (mensaje.Length == 0 && !string.IsNullOrWhiteSpace(c.Mensaje)) mensaje = "<p style=\"margin:0 0 8px\">" + WebUtility.HtmlEncode(c.Mensaje.Trim()).Replace("\r\n", "\n").Replace("\n\n", "</p><p style=\"margin:0 0 8px\">").Replace("\n", "<br>") + "</p>";
        if (mensaje.Length == 0) mensaje = conEnlaces ? MensajeEnlaces : MensajeCorreo;
        var cuerpo = plantilla.Replace(CorreoOutlook.Marca, mensaje);
        var asunto = string.IsNullOrWhiteSpace(c.Asunto) ? asuntoDef : c.Asunto.Trim();
        var adjuntos = new List<string>(); var nombres = new List<string>();
        if (sp != null) nombres.Add("enlaces a SharePoint");
        var dir = Path.Combine(Path.GetTempPath(), "TRAZA correo", DateTime.Now.ToString("yyyyMMdd_HHmmss") + "_" + id);
        Directory.CreateDirectory(dir);
        if (conPdf) { var p = await archivero.PdfGeneral(id, firma); if (p == null) return Err("No existe esa ronda.", 404); var fp = Path.Combine(dir, p.Value.nombre); await File.WriteAllBytesAsync(fp, p.Value.datos); adjuntos.Add(fp); nombres.Add(p.Value.nombre); }
        if (conZip) { var z = await archivero.Zip(id, firma); if (z == null) return Err("No existe esa ronda.", 404); var fz = Path.Combine(dir, z.Value.nombre); await File.WriteAllBytesAsync(fz, z.Value.datos); adjuntos.Add(fz); nombres.Add(z.Value.nombre); }
        if (!enviar)
        {
            CorreoOutlook.AbrirBorrador(asunto, cuerpo, adjuntos);
            db.Bitacora(u.Cuenta, "ronda.correo", id.ToString(), $"borrador en Outlook: {string.Join(" + ", nombres)}");
            return Results.Json(new { ok = true, enviado = false, adjuntos = nombres });
        }
        var salio = CorreoOutlook.Enviar(string.Join("; ", para), copia.Count > 0 ? string.Join("; ", copia) : null, asunto, cuerpo, adjuntos);
        db.Bitacora(u.Cuenta, "ronda.correo", id.ToString(), $"enviado a {string.Join(", ", para)}{(copia.Count > 0 ? " · CC " + string.Join(", ", copia) : "")}: {string.Join(" + ", nombres)}{(salio ? "" : " (quedó en la Bandeja de salida)")}");
        return Results.Json(new { ok = true, enviado = true, salio, para, cc = copia, adjuntos = nombres, subido = sp?.subido });
    }
    catch (InvalidOperationException e) { return Err(e.Message, 500); }
    catch (Exception e) { return Err("No se pudo preparar el correo: " + e.Message, 500); }
});
// Guardar (o actualizar) los documentos de la ronda en SharePoint sin enviar correo: botón «Guardar en SharePoint» del informe general.
g.MapPost("/api/rondas/{id:long}/sharepoint", async (HttpContext ctx, long id) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    if (!archivero.SharePointListo) return Err("La carpeta de SharePoint no está disponible en esta PC (GestorCT:SharePointCarpeta). Sincronice la carpeta TRAZA de DIPE con OneDrive.", 409);
    try
    {
        var sp = await archivero.PublicarSharePoint(id, FirmaDe(u)); if (sp == null) return Err("No existe esa ronda.", 404);
        db.Bitacora(u.Cuenta, "ronda.sharepoint", id.ToString(), $"documentos en SharePoint ({sp.Value.archivos} archivos nuevos o actualizados): {sp.Value.carpeta}");
        return Results.Json(new { ok = true, carpeta = sp.Value.carpeta, informe = sp.Value.informe, archivos = sp.Value.archivos, subido = sp.Value.subido });
    }
    catch (InvalidOperationException e) { return Err(e.Message, 500); }
    catch (Exception e) { return Err("No se pudo guardar en SharePoint: " + e.Message, 500); }
});
// Descargar una ronda: .zip con el informe general y el informe de cada prueba aprobada (se arma en el momento).
g.MapGet("/api/rondas/{id:long}/descargar", async (HttpContext ctx, long id) =>
{
    var u = U(ctx); if (!u.Admin) return SoloAdmin();
    (byte[] datos, string nombre)? z;
    try { z = await archivero.Zip(id, FirmaDe(u)); } catch (Exception e) { return Err("No se pudo armar la descarga: " + e.Message, 500); }
    return z == null ? Err("No existe esa ronda.", 404) : Results.File(z.Value.datos, "application/zip", z.Value.nombre);
});
g.MapGet("/api/reportes", (HttpContext ctx) => U(ctx).Admin ? Results.Json(archivero.Lista()) : SoloAdmin());
g.MapPost("/api/reportes/actualizar", async (HttpContext ctx) =>
{
    if (!U(ctx).Admin) return SoloAdmin();
    var r = await archivero.Sincronizar();
    return Results.Json(new { mensaje = r.Length > 0 ? r : "El archivo ya estaba al día.", archivos = archivero.Lista().Count });
});
g.MapGet("/api/reportes/archivo", (HttpContext ctx, string ruta, bool? descargar) =>
{
    if (!U(ctx).Admin) return SoloAdmin();
    var f = archivero.Ruta(ruta ?? "");
    if (f == null) return Err("No existe ese archivo.", 404);
    ctx.Response.Headers.CacheControl = "no-cache";
    var ext = Path.GetExtension(f).ToLowerInvariant();
    var tipo = ext switch { ".html" => "text/html; charset=utf-8", ".pdf" => "application/pdf", _ => "application/json" };
    return Results.File(f, tipo, descargar == true || ext == ".json" ? Path.GetFileName(f) : null);   // HTML y PDF se abren en el navegador
});
g.MapGet("/api/tablero", (HttpContext ctx) => Results.Json(db.Tablero(cfg, U(ctx))));
g.MapGet("/api/calendario", (string? mes) =>
{
    var m = DateOnly.TryParseExact((mes ?? "") + "-01", "yyyy-MM-dd", out var d0) ? d0 : new DateOnly(DateTime.Today.Year, DateTime.Today.Month, 1);
    return Results.Json(db.Calendario(cfg, m));
});
g.MapGet("/api/bitacora", (HttpContext ctx, int? limite) => U(ctx).Admin
    ? Results.Json(db.Q("SELECT b.*, u.nombre FROM bitacora b LEFT JOIN usuarios u ON u.cuenta=b.cuenta ORDER BY b.id DESC" + db.Lim("@l"), new { l = Math.Clamp(limite ?? 200, 1, 2000) }))
    : SoloAdmin());

/* ================= Estación ================= */
g.MapGet("/api/estacion/version", () => Results.Json(new { servidor = Ver.Servidor, estacion_minima = cfg.VersionEstacionMinima }));
g.MapGet("/salud", () => Results.Text("ok"));

app.Logger.LogInformation("Verificaciones (Gestor CT) en {p} · base {db} · autenticación {a} · tags desde {g}", Prefijo, db.Descripcion, dev ? "DESARROLLO (solo esta PC)" : "Windows", cfg.GestorTags.Url);
}
}
}

/* ======================================================================== */
namespace GestorCT
{
    // Versión del servidor que ve la Estación. Fija: el ensamblado ahora es el de TRAZA.
    public static class Ver { public const string Servidor = "1.1.0"; }

    public sealed class Config
    {
        public string Autenticacion { get; set; } = "Windows";
        public string UsuarioDesarrollo { get; set; } = "";
        public string ConexionSql { get; set; } = "";             // p. ej. Server=localhost;Database=GestorCT;Integrated Security=true;...
        public string Respaldos { get; set; } = "datos/respaldos";
        public string Reportes { get; set; } = "datos/reportes";   // archivo de informes: pruebas aprobadas por ronda e informes generales (Archivo.cs)
        public string NavegadorPdf { get; set; } = "";            // msedge.exe o chrome.exe para los PDF; vacío = se busca Edge y luego Chrome (Pdf.cs)
        public int RespaldosConservar { get; set; } = 30;
        public string DominioCorreo { get; set; } = "coopelesca.co.cr";
        public string GrupoPermitido { get; set; } = "";
        public List<string> Owners { get; set; } = new();
        public Dictionary<string, string> Nombres { get; set; } = new();
        public GestorTagsCfg GestorTags { get; set; } = new();
        public int IntervaloDias { get; set; } = 182;
        public int AvisoDias { get; set; } = 30;
        public string VersionEstacionMinima { get; set; } = "1.0.0";
        // Solo para practicar sin el pozo real: permite aprobar o rechazar pruebas hechas con el simulador. En producción: false.
        public bool PermitirAprobarSimuladas { get; set; }
        public int IntervaloCalibracionPozoDias { get; set; } = 365;   // vencimiento de la calibración del pozo (verificación anual)
        // SharePoint de la unidad (DIPE › Documentos compartidos › TRAZA): carpeta que OneDrive sincroniza en esta PC y su dirección web
        // (p. ej. https://coopelescaea.sharepoint.com/sites/DIPE/Shared Documents/TRAZA). Vacías = el correo solo lleva adjuntos.
        public string SharePointCarpeta { get; set; } = "";
        public string SharePointUrl { get; set; } = "";
    }
    public sealed class GestorTagsCfg { public string Url { get; set; } = "http://localhost:5080"; public string Unidad { get; set; } = "°C"; public int SincronizarCadaMin { get; set; } = 60; }

    public sealed record Usuario(string Cuenta, string Nombre, string Correo, string Rol)
    {
        public bool Admin => Rol is "owner" or "admin";
        public bool Tecnico => Admin || Rol == "tecnico";
    }

    /* ---- Datos que llegan del navegador o de la Estación ---- */
    public sealed record UsuarioDto(string? Rol, string? Nombre);
    public sealed record AlcanceDto(bool Aplica, string? Motivo);
    public sealed record CorreoDto(string? Para, string? Cc, string? Asunto, string? Mensaje, string? MensajeHtml, bool? Pdf, bool? Zip, bool? Enlaces = null)
    {
        // El JSON del portal es snake_case («mensaje_html»); una pestaña abierta antes del 02-12-2026 manda «mensajeHtml»: se aceptan los dos.
        [JsonPropertyName("mensajeHtml")] public string? MensajeHtmlCamel { get; init; }
    }
    public sealed record InstalarDto(string? Tid, long SensorId, string? Motivo);
    public sealed record RetirarDto(string? Motivo);
    public sealed record RevisarDto(string? Decision, string? Observaciones);
    public sealed record ObservacionesDto(string? Observaciones);
    public sealed record AsociarDto(string? Tid, bool Instalar);
    // Corrección de una prueba: solo lo que cambia (null = igual). Conflicto: "intercambiar" o "dejar", si el tag nuevo ya tiene prueba en la ronda.
    public sealed record CorregirDto(string? Tid, string? Clase, string? Notas, string? Motivo, string? Conflicto,
        Db.FichaCorreccion? Ficha = null, List<Db.FotoCorreccion>? Fotos = null, bool? ActualizarSensor = null, List<Db.FotoCambio>? CambiosFotos = null);
    public sealed record AnularDto(string? Motivo);
    public sealed record TagRondaDto(string? Tid, string? Accion);
    public sealed class RondaDto
    {
        public string? Central { get; set; } public string? Nombre { get; set; } public string? Inicio { get; set; } public string? Fin { get; set; }
        public List<string>? Tecnicos { get; set; } public string? Notas { get; set; } public bool Cerrada { get; set; }
        public string? Tipo { get; set; }            // "completa" (todos los tags de la central) o "puntual" (solo Tags)
        public List<string>? Tags { get; set; }      // tids de una ronda puntual
        // Rondas compartidas (06-12-2026): unidad generadora de la ronda. "" = toda la central; null (no viene) = se conserva la que tenga.
        public string? UnidadGen { get; set; }
        public string? Validar()
        {
            if (string.IsNullOrWhiteSpace(Central)) return "Falta la central.";
            Tipo = string.IsNullOrWhiteSpace(Tipo) ? "completa" : Tipo.Trim().ToLowerInvariant();
            if (Tipo is not ("completa" or "puntual")) return "Tipo de ronda no válido (completa o puntual).";
            Tags = Tipo == "puntual" ? (Tags ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x.Trim()).Distinct().ToList() : [];
            if (Tipo == "puntual" && Tags.Count == 0) return "Una ronda puntual necesita al menos un tag.";
            if (string.IsNullOrWhiteSpace(Nombre) || Nombre.Trim().Length > 80) return "El nombre de la ronda es obligatorio (máx. 80).";
            if (!DateOnly.TryParseExact(Inicio, "yyyy-MM-dd", out var i) || !DateOnly.TryParseExact(Fin, "yyyy-MM-dd", out var f)) return "Fechas no válidas (AAAA-MM-DD).";
            if (f < i) return "La fecha final es anterior a la inicial.";
            if (f.DayNumber - i.DayNumber > 366) return "Una ronda no puede durar más de un año.";
            Tecnicos = Tecnicos?.Select(Db.CuentaCorta).Where(x => x.Length > 0).Distinct().ToList();
            return null;
        }
    }
    // Patrón de referencia (sonda) con los datos de SU CERTIFICADO de calibración. Coeficientes Callendar-Van Dusen.
    public sealed class PatronDto
    {
        public string? Fabricante { get; set; } public string? Modelo { get; set; } public string? Serie { get; set; } public string? Descripcion { get; set; }
        public string? Certificado { get; set; } public string? Laboratorio { get; set; } public string? FechaCal { get; set; } public string? Vence { get; set; }
        [JsonPropertyName("u_k2")] public double? UK2 { get; set; }
        public string? Conversion { get; set; } public double? R0 { get; set; } public double? Alfa { get; set; } public double? Delta { get; set; } public double? Beta { get; set; }
        public string? Notas { get; set; } public bool Activo { get; set; } = true;
        public string? Validar()
        {
            static string? T(string? s, int m) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : s.Length > m ? s[..m] : s; }
            Fabricante = T(Fabricante, 60); Modelo = T(Modelo, 60); Serie = T(Serie, 60); Descripcion = T(Descripcion, 200); Certificado = T(Certificado, 80);
            Laboratorio = T(Laboratorio, 120); Notas = T(Notas, 1000); Conversion = T(Conversion, 20)?.ToUpperInvariant() ?? "CVD";
            if (new[] { UK2, R0, Alfa, Delta, Beta }.Any(x => x is double v && !double.IsFinite(v))) return "Hay un valor numérico no válido (NaN o infinito).";
            if (Serie == null) return "El número de serie de la sonda es obligatorio.";
            if (Certificado == null || Laboratorio == null) return "Indique el número de certificado y el laboratorio que calibró la sonda.";
            if (!DateOnly.TryParseExact(FechaCal, "yyyy-MM-dd", out var fc) || !DateOnly.TryParseExact(Vence, "yyyy-MM-dd", out var fv) || fv <= fc)
                return "Fechas del certificado no válidas (calibración y vencimiento, AAAA-MM-DD).";
            if (UK2 is not (> 0 and < 2)) return "La incertidumbre expandida U (k = 2) del certificado debe estar entre 0 y 2 °C.";
            if (Conversion != "CVD") return "Por ahora solo se admiten sondas con coeficientes Callendar-Van Dusen (CVD).";
            if (R0 is not (> 10 and < 2000) || Alfa is not (> 0.003 and < 0.005) || Delta is not (> 0 and < 3) || Beta is null || Math.Abs(Beta.Value) > 1)
                return "Coeficientes CVD no válidos (R0 en Ω, α ≈ 0,00385–0,00393, δ ≈ 1,5, β ≈ 0).";
            return null;
        }
    }
    public sealed class SensorDto
    {
        // Clase en su forma guardada: AA, A, B, C y NA en mayúsculas; la clase interna «Estándar» con su nombre (con o sin tilde).
        public static string? NormalizarClase(string? c)
        {
            var s = c?.Trim(); if (string.IsNullOrEmpty(s)) return null;
            var u = s.ToUpperInvariant();
            return u is "ESTÁNDAR" or "ESTANDAR" or "STD" ? "Estándar" : u;
        }
        public string? Serie { get; set; } public string? Tipo { get; set; } public string? Elemento { get; set; }
        public string? Fabricante { get; set; } public string? Modelo { get; set; }
        public double? R0 { get; set; } public int? Hilos { get; set; } public string? Clase { get; set; }
        public double? DiametroMm { get; set; } public double? LongitudMm { get; set; } public double? InsercionMm { get; set; }   // ya no se usan (antes del 28-11-2026)
        // Longitud e inserción en pulgadas: número ("0.25"), fracción ("1/4", "3 1/2") o "NA". Diámetro de vaina en mm: número o "NA".
        public string? DiametroPulg { get; set; }   // sin uso desde el 28-11-2026 (el diámetro va en mm)
        public string? LongitudPulg { get; set; } public string? InsercionPulg { get; set; } public string? DiametroVainaMm { get; set; }
        static string? Mm(string? s, out string? error)
        {
            error = null; s = s?.Trim(); if (string.IsNullOrEmpty(s)) return null;
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*(mm|milímetros|milimetros)\.?\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Replace(",", ".").Trim();
            if (s.ToUpperInvariant() is "NA" or "N/A" or "N.A." or "NO APLICA") return "NA";
            if (!double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) || !double.IsFinite(v) || v <= 0 || v > 300)
            { error = "Diámetro de vaina: escriba los mm (por ejemplo 6 o 6.35) o NA."; return null; }
            return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
        }
        static readonly System.Text.RegularExpressions.Regex Pulgadas = new(@"^(\d+(\.\d+)?|\d+/\d+|\d+ \d+/\d+)$");
        static string? Pulg(string? s, string nombre, out string? error)
        {
            error = null; s = s?.Trim(); if (string.IsNullOrEmpty(s)) return null;
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s*(pulgadas|pulgada|pulg\.?|in\.?|"")\s*$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Replace(",", ".").Trim();
            s = System.Text.RegularExpressions.Regex.Replace(s, @"\s+", " ");
            if (s.ToUpperInvariant() is "NA" or "N/A" or "N.A." or "NO APLICA") return "NA";
            if (!Pulgadas.IsMatch(s)) { error = $"{nombre}: escriba pulgadas como número (0.25), fracción (1/4 o 3 1/2) o NA."; return null; }
            return s;
        }
        public string? MaterialVaina { get; set; } public string? Cabezal { get; set; } public double? CableM { get; set; } public double? RCableOhm { get; set; }
        public double? RangoMin { get; set; } public double? RangoMax { get; set; } public string? Notas { get; set; }
        public static readonly string[] Tipos = ["RTD", "TERMOPAR", "TRANSMISOR", "CARATULA"];
        // «NA», «N/A», «NA1», «S/N», «-», «Genérico»…: el dato no existe.
        public static string? SinRelleno(string? s) =>
            s == null || System.Text.RegularExpressions.Regex.IsMatch(s.Trim(), @"^(N\.?\s*/?\s*A\.?\d*|S\s*/?\s*N|-+|—|gen[eé]rico|no\s+aplica|sin\s+(serie|marca|modelo))$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? null : s;
        public string? Validar()
        {
            static string? T(string? s, int max) { s = s?.Trim(); return string.IsNullOrEmpty(s) ? null : s.Length > max ? s[..max] : s; }
            Serie = T(Serie, 60); Fabricante = T(Fabricante, 60); Modelo = T(Modelo, 80); Elemento = T(Elemento, 40); Tipo = T(Tipo, 20)?.ToUpperInvariant();
            Clase = NormalizarClase(T(Clase, 10)); MaterialVaina = T(MaterialVaina, 60); Cabezal = T(Cabezal, 60); Notas = T(Notas, 1000);
            DiametroVainaMm = Mm(DiametroVainaMm, out var e1); LongitudPulg = Pulg(LongitudPulg, "Longitud total", out var e2); InsercionPulg = Pulg(InsercionPulg, "Inserción", out var e3);
            if ((e1 ?? e2 ?? e3) is string ep) return ep;
            DiametroMm = LongitudMm = InsercionMm = null;
            if (new[] { R0, CableM, RCableOhm, RangoMin, RangoMax }.Any(x => x is double v && !double.IsFinite(v)))
                return "Hay un valor numérico no válido (NaN o infinito).";
            // Marca, modelo y serie son OPCIONALES (versión 6, 30-11-2026): en planta los sensores casi nunca los traen.
            // Los valores de relleno («NA», «N/A», «Genérico»…) se guardan como vacíos: no identifican nada.
            Serie = SinRelleno(Serie); Fabricante = SinRelleno(Fabricante); Modelo = SinRelleno(Modelo);
            if (Serie != null && Serie.StartsWith("GEN-", StringComparison.OrdinalIgnoreCase)) Serie = null;
            if (Tipo == null || !Tipos.Contains(Tipo)) return "Tipo de sensor no válido (RTD, TERMOPAR, TRANSMISOR o CARATULA).";
            if (Tipo == "RTD")
            {
                if (R0 is not (100 or 1000)) return "R0 obligatorio para RTD: 100 Ω (Pt100) o 1000 Ω (Pt1000).";
                if (Hilos is not (2 or 3 or 4)) return "Número de hilos obligatorio para RTD: 2, 3 o 4.";
                if (Clase is not ("AA" or "A" or "B" or "C" or "Estándar" or "NA")) return "Clase obligatoria para RTD: AA, A, B, C (IEC 60751), Estándar (interna, menos exigente que C) o NA (no aplica).";
                Elemento ??= R0 == 1000 ? "Pt1000" : "Pt100";
            }
            foreach (var (v, n, max) in new[] { (CableM, "Largo del cable", 1000.0), (RCableOhm, "Resistencia del cable", 50.0) })
                if (v is < 0 || v > max) return $"{n} fuera de rango (0–{max}).";
            if (RangoMin != null && RangoMax != null && RangoMax <= RangoMin) return "El rango de operación está invertido.";
            return null;
        }
        public DynamicParameters Param(string t, string u)
        {
            var p = new DynamicParameters(this); p.Add("t", t); p.Add("u", u); return p;
        }
    }
    public sealed class PruebaEnvio
    {
        public string? Id { get; set; } public string? Tipo { get; set; } public string? Momento { get; set; }
        public long SensorId { get; set; } public string? Tid { get; set; }
        public string? Inicio { get; set; } public string? Fin { get; set; } public string? Terminacion { get; set; }
        public bool Simulada { get; set; } public string? Estacion { get; set; } public string? VersionEstacion { get; set; }
        public JsonElement? Equipo { get; set; } public JsonElement? Config { get; set; } public JsonElement? Sensor { get; set; }
        public string? ClaseObjetivo { get; set; } public string? Resultado { get; set; } public string? Notas { get; set; }
        public string? MotivoFueraRonda { get; set; }   // obligatorio si el tag no está en una ronda en curso asignada al técnico
        // Formato 2 (Estación con "Preparar prueba"): la ficha del sensor es obligatoria. Las pruebas anteriores (sin formato) se aceptan sin ficha.
        public int Formato { get; set; }
        public FichaEnvio? Ficha { get; set; }
        public List<PuntoEnvio> Puntos { get; set; } = new();
        public List<MuestraEnvio> Muestras { get; set; } = new();
    }
    /* Ficha del sensor llenada antes de la prueba: inspección visual, observaciones, confirmaciones y fotos (base64 dentro del JSON:
       así quedan cubiertas por la huella SHA-256 del envío). */
    public sealed class FichaEnvio
    {
        public string? Preparada { get; set; } public string? Observaciones { get; set; }
        public Dictionary<string, string>? Revision { get; set; }
        public bool SerieConfirmada { get; set; } public bool DimensionesConfirmadas { get; set; }
        public bool? SensorCambiado { get; set; }   // 28-11-2026: el técnico responde si el sensor físico se cambió en esta visita (null en Estaciones anteriores)
        public List<FotoEnvio> Fotos { get; set; } = new();
    }
    public sealed class FotoEnvio
    {
        public int N { get; set; } public string? Mime { get; set; } public string? Sha256 { get; set; } public long Bytes { get; set; } public string? Datos { get; set; }
    }
    public sealed class DescarteEnvio
    {
        public string? Id { get; set; } public string? Tid { get; set; } public long? SensorId { get; set; }
        public string? Inicio { get; set; } public string? Fin { get; set; } public string? Descartada { get; set; }
        public string? Tipo { get; set; } public string? Resultado { get; set; } public bool Simulada { get; set; }
        public int? NPuntos { get; set; } public double? ErrorMax { get; set; }
        public string? Motivo { get; set; } public string? Origen { get; set; } public string? Hash { get; set; } public string? Estacion { get; set; }
    }
    public sealed class PuntoEnvio
    {
        public int N { get; set; } public string? Sentido { get; set; } public double? Consigna { get; set; }
        public string? Inicio { get; set; } public string? Estable { get; set; } public string? Fin { get; set; }
        public double? TRef { get; set; } public double? TSen { get; set; } public double? RSen { get; set; } public double? Error { get; set; }
        public double? DesvEst { get; set; } public double? UExp { get; set; } public double? K { get; set; } public double? Tolerancia { get; set; }
        public bool? Cumple { get; set; } public int? NMuestras { get; set; }
    }
    public sealed class MuestraEnvio
    {
        public double T { get; set; } public string? Hora { get; set; } public double? Bloque { get; set; } public double? Consigna { get; set; }
        public double? Calor { get; set; } public bool? EstableEq { get; set; } public double? TRef { get; set; } public double? TSen { get; set; } public double? RSen { get; set; }
    }

    /* ======================= Base de datos ======================= */
    public sealed class Db
    {
        readonly string cs; readonly object wlock = new();
        public string Descripcion { get; }
        public string Conexion => cs;

        /* SQL Server (GestorCT:ConexionSql): crea la base si falta y aplica las migraciones (BaseSqlServer.Preparar). */
        public static Db Abrir(Config cfg) => new(BaseSqlServer.Preparar(cfg.ConexionSql));
        Db(string conexion) { cs = conexion; Descripcion = BaseSqlServer.Describir(conexion); }
        public DbConnection Open() { var s = new SqlConnection(cs); s.Open(); return s; }

        /* ---- Ayudas de SQL ---- */
        public string Lim(string n) => $" OFFSET 0 ROWS FETCH NEXT {n} ROWS ONLY";   // siempre después de ORDER BY
        const string IdNuevo = "; SELECT CAST(SCOPE_IDENTITY() AS bigint);";
        // «Marca modelo» del sensor; marca y modelo son opcionales (desde la versión 6). NULL si falta el sensor o los dos datos.
        const string SensorModelo = "NULLIF(LTRIM(RTRIM(COALESCE(s.fabricante + ' ', '') + COALESCE(s.modelo, ''))), '')";
        /* INSERT de una fila con id automático; devuelve el id. */
        public long Insertar(string sql, object? p) { lock (wlock) { using var c = Open(); return c.ExecuteScalar<long>(sql + IdNuevo, p); } }
        // SQL Server no guarda NaN ni infinito: se guardan como NULL.
        public static double? Finito(double? d) => d is double x && double.IsFinite(x) ? x : null;
        public static string Ahora() => DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        public static string CuentaCorta(string cuenta) { var c = (cuenta ?? "").Trim(); var i = c.LastIndexOf('\\'); if (i >= 0) c = c[(i + 1)..]; i = c.IndexOf('@'); if (i >= 0) c = c[..i]; return c.ToLowerInvariant(); }
        static string? Utc(string? s) => s != null && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var d) ? d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture) : null;

        /* ---- Ayudas de consulta: filas como diccionarios (snake_case, tal cual las columnas) ---- */
        public List<Dictionary<string, object?>> Q(string sql, object? p = null)
        {
            using var c = Open();
            return c.Query(sql, p).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToList();
        }
        public T? Q1<T>(string sql, object? p = null) { using var c = Open(); return c.ExecuteScalar<T>(sql, p); }
        public int X(string sql, object? p = null) { lock (wlock) { using var c = Open(); return c.Execute(sql, p); } }
        public void Bitacora(string cuenta, string accion, string? objeto, string? detalle) =>
            X("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,@ac,@o,@d)", new { a = Ahora(), c = cuenta, ac = accion, o = objeto, d = detalle });

        /* ---- Usuarios ---- */
        /* rolCentral: el rol que decidió la lista central de TRAZA (owner, admin, tecnico o sin_acceso); null = el de la tabla. */
        public Usuario Usuario(string cuentaWin, Config cfg, string? rolCentral = null)
        {
            var cuenta = CuentaCorta(cuentaWin);
            var owner = cfg.Owners.Any(o => CuentaCorta(o) == cuenta);
            cfg.Nombres.TryGetValue(cuenta, out var nombreCfg);
            lock (wlock)
            {
                using var c = Open();
                c.Execute(@"UPDATE usuarios SET ultima=@t, rol=CASE WHEN @rc IS NOT NULL THEN @rc WHEN @r='owner' THEN 'owner' WHEN rol='owner' THEN 'admin' ELSE rol END,
                    nombre=CASE WHEN @nc IS NOT NULL THEN @nc ELSE nombre END WHERE cuenta=@c;
                    INSERT INTO usuarios (cuenta, nombre, correo, rol, creado, ultima) SELECT @c, @n, @e, COALESCE(@rc, @r), @t, @t WHERE NOT EXISTS (SELECT 1 FROM usuarios WHERE cuenta=@c)",
                    new { c = cuenta, n = nombreCfg ?? cuenta, nc = nombreCfg, e = cuenta + "@" + cfg.DominioCorreo, r = owner ? "owner" : "sin_acceso", rc = rolCentral, t = Ahora() });
                var r = c.QuerySingle(@"SELECT cuenta, nombre, correo, rol FROM usuarios WHERE cuenta=@c", new { c = cuenta });
                return new Usuario(r.cuenta, r.nombre ?? cuenta, r.correo ?? "", r.rol);
            }
        }

        /* La lista central de TRAZA cambió el perfil de alguien: la tabla del módulo lo refleja (aunque la persona nunca haya entrado). */
        public void Sincronizar(string cuenta, string? nombre, string? correo, string rol)
        {
            cuenta = CuentaCorta(cuenta);
            X(@"UPDATE usuarios SET rol=@r, nombre=COALESCE(@n, nombre) WHERE cuenta=@c;
                INSERT INTO usuarios (cuenta, nombre, correo, rol, creado) SELECT @c, COALESCE(@n, @c), @e, @r, @t WHERE NOT EXISTS (SELECT 1 FROM usuarios WHERE cuenta=@c)",
              new { c = cuenta, n = nombre, e = correo ?? cuenta, r = rol, t = Ahora() });
        }
        public List<(string cuenta, string? nombre, string? correo, string rol)> UsuariosTodos()
        {
            lock (wlock)
            {
                using var c = Open();
                return c.Query("SELECT cuenta, nombre, correo, rol FROM usuarios").Select(r => ((string)r.cuenta, (string?)r.nombre, (string?)r.correo, (string)r.rol)).ToList();
            }
        }

        /* ---- Tags con su estado de verificación ---- */
        public List<Dictionary<string, object?>> TagsEstado(Config cfg, string? central, string? tid = null)
        {
            var rows = Q(@"WITH ult AS (SELECT tid, MAX(COALESCE(fin, inicio)) AS ultima FROM pruebas WHERE estado='aprobada' AND tid IS NOT NULL GROUP BY tid),
                ultp AS (SELECT tid, MAX(inicio) AS ultima_prueba FROM pruebas WHERE (simulada=0 OR @sim=1) AND estado NOT IN ('rechazada','anulada') AND tid IS NOT NULL GROUP BY tid),
                pend AS (SELECT tid, COUNT(*) AS n FROM pruebas WHERE (estado='recibida' OR (@sim=1 AND estado='simulada')) AND tid IS NOT NULL GROUP BY tid),
                ins AS (SELECT i.tid, i.id AS instalacion_id, i.desde AS instalado_desde, s.id AS sensor_id, s.serie AS sensor_serie, s.tipo AS sensor_tipo,
                        " + SensorModelo + @" AS sensor_modelo, s.clase AS sensor_clase FROM instalaciones i JOIN sensores s ON s.id=i.sensor_id WHERE i.hasta IS NULL)
                SELECT t.*, ult.ultima AS ultima_aprobada, ultp.ultima_prueba, COALESCE(pend.n,0) AS pendientes,
                       ins.instalacion_id, ins.instalado_desde, ins.sensor_id, ins.sensor_serie, ins.sensor_tipo, ins.sensor_modelo, ins.sensor_clase
                FROM tags t LEFT JOIN ult ON ult.tid=t.tid LEFT JOIN ultp ON ultp.tid=t.tid LEFT JOIN pend ON pend.tid=t.tid LEFT JOIN ins ON ins.tid=t.tid
                WHERE " + (tid != null ? "t.tid=@tid" : "t.en_alcance=1 AND t.baja=0" + (central != null ? " AND t.central=@central" : "")) + " ORDER BY t.central, t.tag",
                new { tid, central, sim = cfg.PermitirAprobarSimuladas ? 1 : 0 });   // con el modo práctica, las simuladas también quedan "por aprobar"
            var hoy = DateTime.Today;
            // Salud de la verificación (02-12-2026, para TRAZA › Tags): la ÚLTIMA prueba aprobada de cada tag, con su resultado,
            // la clase del sensor, la clase alcanzada (peor de sus puntos) y el mayor |error|.
            var tids = rows.Select(t => (string)t["tid"]!).ToList();
            var ultimas = tids.Count == 0 ? new() : Q(@"SELECT id, tid, resultado, clase_objetivo, inicio, fin FROM pruebas WHERE estado='aprobada' AND tid IN @tids", new { tids })
                .GroupBy(p => (string)p["tid"]!).Select(g => g.OrderBy(p => (string?)p["fin"] ?? (string)p["inicio"]!, StringComparer.Ordinal).Last())
                .ToDictionary(p => (string)p["tid"]!);
            var ptsU = ultimas.Count == 0 ? new() : Q("SELECT prueba_id, error, t_ref, consigna FROM puntos WHERE prueba_id IN @ids", new { ids = ultimas.Values.Select(p => (string)p["id"]!).ToList() })
                .GroupBy(x => (string)x["prueba_id"]!).ToDictionary(g => g.Key, g => g.ToList());
            static double? Dn(object? v) => v is null ? null : Convert.ToDouble(v);
            foreach (var t in rows)
                if (ultimas.TryGetValue((string)t["tid"]!, out var up))
                {
                    var ps = ptsU.TryGetValue((string)up["id"]!, out var l) ? l : new();
                    var errs = ps.Select(x => Dn(x["error"])).OfType<double>().ToList();
                    t["ultima_aprobada_id"] = up["id"]; t["ultimo_resultado"] = up["resultado"]; t["ultima_clase_objetivo"] = up["clase_objetivo"];
                    t["ultima_clase_alcanzada"] = ClaseAlcanzada(ps.Select(x => (Dn(x["error"]), Dn(x["t_ref"]) ?? Dn(x["consigna"]))));
                    t["ultimo_error_max"] = errs.Count > 0 ? errs.Max(Math.Abs) : null;
                }
            foreach (var t in rows)
            {
                string estado; int? dias = null; string? vence = null; int? faltan = null;
                if (Convert.ToInt64(t["aplica"]) == 0) estado = "no_aplica";
                else if (t["ultima_aprobada"] is string u && DateTime.TryParse(u, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var du))
                {
                    var local = du.ToLocalTime().Date; dias = (int)(hoy - local).TotalDays;
                    var v = local.AddDays(cfg.IntervaloDias); vence = v.ToString("yyyy-MM-dd"); faltan = (int)(v - hoy).TotalDays;
                    estado = faltan < 0 ? "vencido" : faltan <= cfg.AvisoDias ? "por_vencer" : "al_dia";
                    // 02-12-2026: si la última prueba aprobada NO CUMPLE, el tag no está «al día» aunque la fecha esté vigente:
                    // requiere nueva verificación (o cambio de sensor) hasta que una prueba nueva cumpla. «vence» se sigue informando.
                    if ((string?)t.GetValueOrDefault("ultimo_resultado") == "no_cumple") estado = "requiere_recal";
                }
                else estado = "sin_prueba";
                t["estado_cal"] = estado; t["dias_desde"] = dias; t["vence"] = vence; t["dias_para_vencer"] = faltan;
            }
            return rows;
        }

        /* ---- Instalación: cierra la instalación abierta del tag y la del sensor (si estaba en otro tag) ---- */
        public (long id, string? error) Instalar(string tid, long sensorId, string motivo, string por)
        {
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                var ya = c.QueryFirstOrDefault<long?>("SELECT id FROM instalaciones WHERE tid=@t AND sensor_id=@s AND hasta IS NULL", new { t = tid, s = sensorId }, tx);
                if (ya != null) return (ya.Value, null);
                var ahora = Ahora();
                var serie = c.ExecuteScalar<string?>("SELECT serie FROM sensores WHERE id=@s", new { s = sensorId }, tx) ?? $"n.º {sensorId} (sin serie)";
                c.Execute("UPDATE instalaciones SET hasta=@h, motivo_retiro=@m WHERE tid=@t AND hasta IS NULL", new { h = ahora, m = "Reemplazado por el sensor " + serie, t = tid }, tx);
                c.Execute("UPDATE instalaciones SET hasta=@h, motivo_retiro=@m WHERE sensor_id=@s AND hasta IS NULL", new { h = ahora, m = "Trasladado a " + tid, s = sensorId }, tx);
                var id = c.ExecuteScalar<long>("INSERT INTO instalaciones (tid, sensor_id, desde, motivo, por) VALUES (@t,@s,@d,@m,@p)" + IdNuevo,
                    new { t = tid, s = sensorId, d = ahora, m = motivo.Length > 0 ? motivo : null, p = por }, tx);
                c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,'instalacion.crear',@o,@d)", new { a = ahora, c = por, o = tid, d = "sensor " + sensorId + " · " + serie }, tx);
                tx.Commit(); return (id, null);
            }
        }

        /* ---- Corrección de pruebas (28-11-2026) ----
           El técnico (o el ingeniero) corrige una prueba ya enviada: tag equivocado, clase del sensor u observaciones. Lo medido y el cuerpo
           original (pruebas_crudo, con su huella) NUNCA cambian: la corrección es una revisión nueva (pruebas.rev) registrada en correcciones.
           - Prueba por aprobar: la corrección se aplica de una vez (y el ingeniero la ve al revisar).
           - Prueba aprobada: queda pendiente; la versión aprobada sigue vigente hasta que el ingeniero apruebe la corrección.
           - Al cambiar de tag, la prueba toma el sensor instalado en el tag nuevo y su ronda; tolerancias y veredicto se recalculan. */
        // Ficha corregida (la misma de "Preparar prueba" en la Estación): null = sin cambio en ese dato. Fotos: solo se agregan (las originales son evidencia).
        public sealed record FichaCorreccion(string? Observaciones, Dictionary<string, string>? Revision, bool? SerieConfirmada, bool? DimensionesConfirmadas, bool? SensorCambiado);
        public sealed record FotoCorreccion(string? Mime, string? Datos);   // datos: base64 o data URL
        // Cambio de una foto que ya está (15-12-2026, solo administradores): «girar» o «reemplazar» (con la imagen nueva) o «quitar».
        // La foto anterior pasa a fotos_prueba_original: nunca se pierde.
        public sealed record FotoCambio(long N, string? Accion, string? Mime = null, string? Datos = null);
        public sealed record ObjetivoCorreccion(string? Tid, string? Clase, string? Notas, FichaCorreccion? Ficha = null, List<FotoCorreccion>? Fotos = null, bool ActualizarSensor = false, List<FotoCambio>? CambiosFotos = null);
        public sealed record FotoCambiada(long N, string Accion, string? Mime, string? Sha256, byte[]? Datos);
        public sealed record PuntoCorregido(long N, double? Tolerancia, long? Cumple);
        public sealed record FotoNueva(long N, string Mime, string Sha256, byte[] Datos);
        public sealed record CalculoCorreccion(string Id, string Estado, int Rev, string? Tid, string? TidAnterior, string? TagNombre, string? Central, long? RondaId,
            long FueraRonda, string? MotivoFueraRonda, long SensorId, string? SensorJson, string? Clase, string? Notas, string Resultado,
            List<PuntoCorregido> Puntos, List<string?[]> Cambios, bool CambiaTag, string? FichaJson = null, List<FotoNueva>? Fotos = null, List<FotoCambiada>? FotosCambiadas = null);
        // Datos del sensor que se comparan al tomar del catálogo una versión corregida del sensor (para el registro de cambios).
        static readonly (string k, string t)[] CamposSensorCorr = [("fabricante", "fabricante"), ("modelo", "modelo"), ("serie", "serie"), ("elemento", "elemento"), ("r0", "R0"),
            ("hilos", "hilos"), ("clase", "clase"), ("diametro_vaina_mm", "diámetro de vaina (mm)"), ("longitud_pulg", "longitud (pulg)"), ("insercion_pulg", "inserción (pulg)"),
            ("material_vaina", "material de la vaina"), ("cabezal", "cabezal"), ("cable_m", "largo del cable (m)"), ("r_cable_ohm", "R de cable (Ω)"), ("rango_min", "rango mín."), ("rango_max", "rango máx.")];
        static readonly Dictionary<string, string> RevTxt = new() { ["bien"] = "Bien", ["danado"] = "Con daño", ["na"] = "No aplica" };
        static readonly Dictionary<string, string> RevParte = new() { ["vaina"] = "vaina / funda", ["cabezal"] = "cabezal y borneras", ["cable"] = "cable y conexión" };
        static string? SiNo(bool? b) => b == null ? null : b.Value ? "Sí" : "No";
        static string? Txt(System.Text.Json.Nodes.JsonNode? n) => n == null ? null : n.GetValueKind() == JsonValueKind.String ? n.GetValue<string>() : n.ToJsonString();
        static readonly Dictionary<string, (double a, double b)> TolIec = new() { ["AA"] = (0.10, 0.0017), ["A"] = (0.15, 0.002), ["B"] = (0.30, 0.005), ["C"] = (0.60, 0.01), ["Estándar"] = (1.0, 0.015) };   // «Estándar»: clase interna de Coopelesca, menos exigente que C
        public static string? ClaseEvaluada(string? c) => c == "NA" ? "C" : c;   // clase NA (no aplica): se evalúa como clase C (decisión del usuario, 28-11-2026)
        static double? Dbl(object? v) => v == null || v is DBNull ? null : Convert.ToDouble(v, CultureInfo.InvariantCulture);
        static long? Lng(object? v) => v == null || v is DBNull ? null : Convert.ToInt64(v, CultureInfo.InvariantCulture);
        string? DescSensor(long id) => Q("SELECT fabricante, modelo, serie FROM sensores WHERE id=@id", new { id }).FirstOrDefault() is { } s ? TextoSensor(s, id) : null;
        // «Marca modelo · serie X», con «sin serie» y sin la marca/modelo si faltan (desde la versión 6 son opcionales).
        public static string TextoSensor(IDictionary<string, object?> s, long id)
        {
            string? V(string k) => s.TryGetValue(k, out var v) && v is not null and not DBNull && v.ToString()!.Trim() is { Length: > 0 } x ? x : null;
            var nombre = string.Join(' ', new[] { V("fabricante"), V("modelo") }.Where(x => x != null));
            return $"{(nombre.Length > 0 ? nombre : "sensor n.º " + id)} · {(V("serie") is string se ? "serie " + se : "sin serie")}";
        }

        /* Cómo quedaría la prueba con el objetivo (no escribe nada). Lanza ArgumentException si el objetivo no es válido. */
        public CalculoCorreccion CalcularCorreccion(string id, ObjetivoCorreccion o, string motivo)
        {
            var p = Q("SELECT id, estado, rev, tid, tag_nombre, central, ronda_id, fuera_ronda, motivo_fuera_ronda, sensor_id, sensor_json, clase_objetivo, notas, resultado, inicio, ficha_json FROM pruebas WHERE id=@id",
                new { id }).FirstOrDefault() ?? throw new ArgumentException("No existe esa prueba.");
            string? tidAnt = (string?)p["tid"], tid = string.IsNullOrWhiteSpace(o.Tid) ? tidAnt : o.Tid.Trim();
            var cambiaTag = !string.Equals(tid, tidAnt, StringComparison.Ordinal);
            string? tagAnt = (string?)p["tag_nombre"], tagNombre = tagAnt, central = (string?)p["central"], sensorJson = (string?)p["sensor_json"];
            long sensorAnt = Convert.ToInt64(p["sensor_id"]), sensorId = sensorAnt;
            long? rondaAnt = Lng(p["ronda_id"]), rondaId = rondaAnt;
            long fuera = Lng(p["fuera_ronda"]) ?? 0; string? motivoFuera = (string?)p["motivo_fuera_ronda"];
            string? claseSensor = null;
            if (cambiaTag)
            {
                if (tid == null) throw new ArgumentException("Elija el tag correcto.");
                var t = Q("SELECT tid, tag, central FROM tags WHERE tid=@t", new { t = tid }).FirstOrDefault() ?? throw new ArgumentException("No existe ese tag.");
                tagNombre = (string?)t["tag"]; central = (string?)t["central"];
                sensorId = Q1<long?>("SELECT sensor_id FROM instalaciones WHERE tid=@t AND hasta IS NULL ORDER BY desde DESC" + Lim("1"), new { t = tid })
                    ?? throw new ArgumentException($"El tag {tagNombre} no tiene un sensor instalado: regístrelo primero en el tag (Instalar sensor) y vuelva a corregir.");
                var s = Q("SELECT * FROM sensores WHERE id=@s", new { s = sensorId }).First();
                claseSensor = (string?)s["clase"];
                // Misma forma que el sensor que manda la Estación: la ficha del catálogo más el tag donde está instalado.
                s["tid"] = tid; s["tag"] = tagNombre; s["central"] = central;
                sensorJson = JsonSerializer.Serialize(s);
                // 15-12-2026 (decisión del usuario): se puede cambiar el tag, pero NO la ronda. El tag nuevo tiene que estar en la misma
                // ronda (misma central y, si la ronda es de unidades o puntual, en sus tags). Una prueba fuera de ronda sigue fuera de ronda.
                if (rondaAnt != null && Q1<long?>($"SELECT r.id FROM rondas r WHERE r.id=@r AND r.central=@c AND {RondaIncluyeTag}", new { r = rondaAnt, c = central, t = tid }) == null)
                    throw new ArgumentException($"El tag {tagNombre} no está en la ronda de esta prueba ({Q1<string>("SELECT nombre FROM rondas WHERE id=@r", new { r = rondaAnt })}): la ronda no se cambia. Elija un tag de esa ronda.");
                rondaId = rondaAnt;
            }
            // Datos del sensor corregidos en el catálogo (desde "Preparar prueba" en modo corrección): la prueba toma la versión actual del sensor.
            var cambiosSensor = new List<string?[]>();
            if (o.ActualizarSensor && !cambiaTag)
            {
                var s = Q("SELECT * FROM sensores WHERE id=@s", new { s = sensorId }).First();
                claseSensor = (string?)s["clase"];
                var ant = sensorJson == null ? null : System.Text.Json.Nodes.JsonNode.Parse(sensorJson)?.AsObject();
                foreach (var (k, t) in CamposSensorCorr)
                {
                    string? a = Txt(ant?[k]), b = s.GetValueOrDefault(k) is { } v ? Convert.ToString(v, CultureInfo.InvariantCulture) : null;
                    if (!string.Equals(a ?? "", b ?? "", StringComparison.Ordinal)) cambiosSensor.Add(["Sensor · " + t, a, b]);
                }
                s["tid"] = tid; s["tag"] = tagNombre; s["central"] = central;
                if (cambiosSensor.Count > 0) sensorJson = JsonSerializer.Serialize(s);
                // La clase de la prueba solo sigue a la del sensor si la clase del sensor cambió (no se pisa una clase corregida antes en la prueba).
                if (!cambiosSensor.Any(x => x[0] == "Sensor · clase")) claseSensor = null;
            }
            var claseAnt = (string?)p["clase_objetivo"];
            var pedida = string.IsNullOrWhiteSpace(o.Clase) ? null : SensorDto.NormalizarClase(o.Clase);
            if (pedida != null && pedida is not ("AA" or "A" or "B" or "C" or "Estándar" or "NA")) throw new ArgumentException("Clase no válida (AA, A, B, C, Estándar o NA).");
            var clase = ClaseEvaluada(pedida ?? (cambiaTag || o.ActualizarSensor ? claseSensor ?? claseAnt : claseAnt));
            // Ficha del sensor (revisión visual, confirmaciones, ¿se cambió?, observaciones) y fotos agregadas.
            var fichaAntTxt = (string?)p["ficha_json"];
            var ficha = (fichaAntTxt == null ? null : System.Text.Json.Nodes.JsonNode.Parse(fichaAntTxt)?.AsObject()) ?? new System.Text.Json.Nodes.JsonObject();
            var cambiosFicha = new List<string?[]>();
            if (o.Ficha is { } f)
            {
                void Campo(string clave, string titulo, string? antes, string? despues, System.Text.Json.Nodes.JsonNode? valor)
                {
                    if (string.Equals(antes ?? "", despues ?? "", StringComparison.Ordinal)) return;
                    cambiosFicha.Add(["Ficha · " + titulo, antes, despues]); ficha[clave] = valor;
                }
                if (f.Observaciones != null)
                {
                    var ob = f.Observaciones.Trim(); if (ob.Length < 3) throw new ArgumentException("Las observaciones del sensor no pueden quedar vacías (o escriba “Sin observaciones.”).");
                    if (ob.Length > 2000) ob = ob[..2000];
                    Campo("observaciones", "observaciones", Txt(ficha["observaciones"]), ob, ob);
                }
                if (f.Revision != null)
                {
                    var rev = ficha["revision"]?.AsObject() ?? new System.Text.Json.Nodes.JsonObject();
                    foreach (var (parte, valor) in f.Revision)
                    {
                        if (!RevParte.ContainsKey(parte) || !RevTxt.ContainsKey(valor)) throw new ArgumentException("Revisión visual no válida.");
                        var antes = Txt(rev[parte]);
                        if (antes == valor) continue;
                        cambiosFicha.Add(["Ficha · " + RevParte[parte], antes == null ? null : RevTxt.GetValueOrDefault(antes, antes), RevTxt[valor]]);
                        rev[parte] = valor;
                    }
                    ficha["revision"] = rev.DeepClone();
                }
                bool? B(string k) => ficha[k] is { } n && n.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? n.GetValue<bool>() : null;
                if (f.SerieConfirmada != null) Campo("serie_confirmada", "serie verificada en el sensor", SiNo(B("serie_confirmada")), SiNo(f.SerieConfirmada), f.SerieConfirmada);
                if (f.DimensionesConfirmadas != null) Campo("dimensiones_confirmadas", "dimensiones confirmadas", SiNo(B("dimensiones_confirmadas")), SiNo(f.DimensionesConfirmadas), f.DimensionesConfirmadas);
                if (f.SensorCambiado != null) Campo("sensor_cambiado", "¿se cambió el sensor?", SiNo(B("sensor_cambiado")), SiNo(f.SensorCambiado), f.SensorCambiado);
            }
            // Imagen que llega como base64 o data URL: se valida el formato y el tamaño.
            static (string mime, byte[] bytes) LeerImagen(string? datos, string? mime)
            {
                var d = datos ?? "";
                var coma = d.IndexOf(','); if (d.StartsWith("data:") && coma > 0) { mime ??= d[5..d.IndexOf(';')]; d = d[(coma + 1)..]; }
                mime ??= "image/jpeg";
                if (mime is not ("image/jpeg" or "image/png" or "image/webp")) throw new ArgumentException("Las fotos deben ser JPEG, PNG o WebP.");
                byte[] bytes; try { bytes = Convert.FromBase64String(d); } catch (FormatException) { throw new ArgumentException("Una de las fotos no se pudo leer."); }
                if (bytes.Length is < 100 or > 4_000_000) throw new ArgumentException("Cada foto debe pesar menos de 4 MB.");
                return (mime, bytes);
            }
            // Fotos que ya están: girar, reemplazar o quitar (la anterior se guarda en fotos_prueba_original al aplicar).
            var cambiadas = new List<FotoCambiada>();
            if (o.CambiosFotos is { Count: > 0 })
            {
                var hayN = Q("SELECT n FROM fotos_prueba WHERE prueba_id=@id", new { id }).Select(x => Convert.ToInt64(x["n"])).ToHashSet();
                var lista = ficha["fotos"]?.AsArray() ?? new System.Text.Json.Nodes.JsonArray();
                foreach (var x in o.CambiosFotos.GroupBy(x => x.N).Select(g => g.Last()))
                {
                    if (!hayN.Contains(x.N)) throw new ArgumentException($"La foto {x.N} no existe en esta prueba.");
                    var entrada = lista.FirstOrDefault(e => e?["n"] is { } en && en.GetValue<long>() == x.N);
                    if (x.Accion == "quitar")
                    {
                        cambiadas.Add(new FotoCambiada(x.N, "quitada", null, null, null));
                        if (entrada != null) lista.Remove(entrada);
                        cambiosFicha.Add([$"Foto {x.N}", "en el informe", "quitada (la original queda guardada)"]);
                        continue;
                    }
                    if (x.Accion is not ("girar" or "reemplazar")) throw new ArgumentException("Cambio de foto no válido (girar, reemplazar o quitar).");
                    var (mime, bytes) = LeerImagen(x.Datos, x.Mime);
                    var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
                    cambiadas.Add(new FotoCambiada(x.N, x.Accion == "girar" ? "girada" : "reemplazada", mime, sha, bytes));
                    var nueva = new System.Text.Json.Nodes.JsonObject { ["n"] = x.N, ["mime"] = mime, ["sha256"] = sha, ["bytes"] = bytes.Length, ["cambiada_en_correccion"] = x.Accion == "girar" ? "girada" : "reemplazada" };
                    if (entrada != null) lista[lista.IndexOf(entrada)] = nueva; else lista.Add(nueva);
                    cambiosFicha.Add([$"Foto {x.N}", "anterior", x.Accion == "girar" ? "girada (la original queda guardada)" : "reemplazada (la anterior queda guardada)"]);
                }
                ficha["fotos"] = lista.DeepClone();
            }
            var fotos = new List<FotoNueva>();
            if (o.Fotos is { Count: > 0 })
            {
                if (o.Fotos.Count > 3) throw new ArgumentException("Se pueden agregar hasta 3 fotos por corrección.");
                var n0 = Q1<long?>("SELECT MAX(n) FROM (SELECT n FROM fotos_prueba WHERE prueba_id=@id UNION ALL SELECT n FROM fotos_prueba_original WHERE prueba_id=@id) x", new { id }) ?? 0;
                var lista = ficha["fotos"]?.AsArray() ?? new System.Text.Json.Nodes.JsonArray();
                foreach (var x in o.Fotos)
                {
                    var (mime, bytes) = LeerImagen(x.Datos, x.Mime);
                    var fn = new FotoNueva(n0 + fotos.Count + 1, mime, Convert.ToHexStringLower(SHA256.HashData(bytes)), bytes);
                    fotos.Add(fn);
                    lista.Add(new System.Text.Json.Nodes.JsonObject { ["n"] = fn.N, ["mime"] = fn.Mime, ["sha256"] = fn.Sha256, ["bytes"] = bytes.Length, ["agregada_en_correccion"] = true });
                }
                ficha["fotos"] = lista.DeepClone();
                cambiosFicha.Add(["Fotos del sensor", "", $"{fotos.Count} agregada{(fotos.Count == 1 ? "" : "s")} en la corrección"]);
            }
            var fichaJson = cambiosFicha.Count > 0 ? ficha.ToJsonString() : fichaAntTxt;
            var notasAnt = (string?)p["notas"];
            var notas = o.Notas == null ? notasAnt : o.Notas.Trim().Length == 0 ? null : o.Notas.Trim()[..Math.Min(2000, o.Notas.Trim().Length)];
            // Tolerancia IEC 60751 de la clase en la temperatura de referencia de cada punto (igual que la Estación) y veredicto.
            var puntos = new List<PuntoCorregido>();
            foreach (var r in Q("SELECT n, t_ref, consigna, error FROM puntos WHERE prueba_id=@id ORDER BY n", new { id }))
            {
                var tref = Dbl(r["t_ref"]) ?? Dbl(r["consigna"]); var err = Dbl(r["error"]);
                double? tol = clase != null && tref != null && TolIec.TryGetValue(clase, out var k) ? Math.Round(k.a + k.b * Math.Abs(tref.Value), 6) : null;
                long? cumple = err == null || tol == null ? null : Math.Abs(err.Value) <= tol ? 1 : 0;
                puntos.Add(new PuntoCorregido(Convert.ToInt64(r["n"]), tol, cumple));
            }
            var resultado = puntos.Count == 0 || puntos.Any(x => x.Cumple == null) ? "sin_veredicto" : puntos.All(x => x.Cumple == 1) ? "cumple" : "no_cumple";
            var cambios = new List<string?[]>();
            if (cambiaTag) cambios.Add(["Tag", tagAnt ?? "(sin tag)", tagNombre]);
            if (sensorId != sensorAnt) cambios.Add(["Sensor", DescSensor(sensorAnt), DescSensor(sensorId)]);
            if (rondaId != rondaAnt)
            {
                string? N(long? r) => r == null ? "(fuera de ronda)" : Q1<string>("SELECT nombre FROM rondas WHERE id=@r", new { r });
                cambios.Add(["Ronda", N(rondaAnt), N(rondaId)]);
            }
            cambios.AddRange(cambiosSensor);
            if (!string.Equals(clase, claseAnt, StringComparison.Ordinal)) cambios.Add(["Clase objetivo", claseAnt, clase]);
            if (!string.Equals(notas, notasAnt, StringComparison.Ordinal)) cambios.Add(["Observaciones del técnico", notasAnt, notas]);
            cambios.AddRange(cambiosFicha);
            if (cambios.Count > 0 && resultado != (string?)p["resultado"]) cambios.Add(["Resultado", (string?)p["resultado"], resultado]);
            return new CalculoCorreccion(id, (string)p["estado"]!, Convert.ToInt32(p["rev"] ?? 0), tid, tidAnt, tagNombre, central, rondaId, fuera, motivoFuera,
                sensorId, sensorJson, clase, notas, resultado, puntos, cambios, cambiaTag, fichaJson, fotos, cambiadas);
        }
        static void AplicarCorreccion(DbConnection c, DbTransaction tx, CalculoCorreccion k, int rev, string motivo, string cuenta)
        {
            c.Execute(@"UPDATE pruebas SET tid=@Tid, tag_nombre=@TagNombre, central=@Central, ronda_id=@RondaId, fuera_ronda=@FueraRonda, motivo_fuera_ronda=@MotivoFueraRonda,
                sensor_id=@SensorId, sensor_json=@SensorJson, clase_objetivo=@Clase, notas=@Notas, resultado=@Resultado, ficha_json=@FichaJson, rev=@rev WHERE id=@Id",
                new { k.Tid, k.TagNombre, k.Central, k.RondaId, k.FueraRonda, k.MotivoFueraRonda, k.SensorId, k.SensorJson, k.Clase, k.Notas, k.Resultado, k.FichaJson, rev, k.Id }, tx);
            foreach (var pt in k.Puntos)
                c.Execute("UPDATE puntos SET tolerancia=@t, cumple=@c WHERE prueba_id=@id AND n=@n", new { t = pt.Tolerancia, c = pt.Cumple, id = k.Id, n = pt.N }, tx);
            foreach (var f in k.Fotos ?? [])
                c.Execute("INSERT INTO fotos_prueba (prueba_id, n, mime, sha256, bytes, datos) VALUES (@p,@n,@m,@s,@b,@d)",
                    new { p = k.Id, n = f.N, m = f.Mime, s = f.Sha256, b = (long)f.Datos.Length, d = f.Datos }, tx);
            // Fotos giradas, reemplazadas o quitadas: la que estaba se guarda primero en fotos_prueba_original (no se pierde nada).
            foreach (var f in k.FotosCambiadas ?? [])
            {
                c.Execute(@"INSERT INTO fotos_prueba_original (prueba_id, n, mime, sha256, bytes, datos, cambio, motivo, cuenta, guardada)
                    SELECT prueba_id, n, mime, sha256, bytes, datos, @a, @m, @c, @t FROM fotos_prueba WHERE prueba_id=@p AND n=@n",
                    new { p = k.Id, n = f.N, a = f.Accion, m = motivo, c = cuenta, t = Ahora() }, tx);
                if (f.Datos == null) c.Execute("DELETE FROM fotos_prueba WHERE prueba_id=@p AND n=@n", new { p = k.Id, n = f.N }, tx);
                else c.Execute("UPDATE fotos_prueba SET mime=@m, sha256=@s, bytes=@b, datos=@d WHERE prueba_id=@p AND n=@n",
                    new { p = k.Id, n = f.N, m = f.Mime, s = f.Sha256, b = (long)f.Datos.Length, d = f.Datos }, tx);
            }
        }
        /* Registra una corrección (una o dos pruebas: intercambio) como un grupo. Si alguna está aprobada, todo el grupo espera al ingeniero. */
        public (string grupo, string estado) RegistrarCorreccion(List<(CalculoCorreccion calc, ObjetivoCorreccion obj)> items, string motivo, string cuenta, bool directo = false)
        {
            // 15-12-2026: el administrador corrige directo, también una prueba aprobada (sigue aprobada; el informe sale como revisión nueva).
            var pendiente = !directo && items.Any(x => x.calc.Estado == "aprobada");
            var grupo = Guid.NewGuid().ToString("D"); var ahora = Ahora();
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                foreach (var (k, o) in items)
                {
                    if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM correcciones WHERE prueba_id=@id AND estado='pendiente'", new { id = k.Id }, tx) > 0)
                        throw new InvalidOperationException($"La prueba de {k.TagNombre ?? "este tag"} ya tiene una corrección esperando al ingeniero: espere a que la revise.");
                    c.Execute(@"INSERT INTO correcciones (grupo, prueba_id, rev, estado, objetivo_json, cambios_json, motivo, solicitante, solicitada)
                        VALUES (@g, @id, @rev, @e, @o, @cj, @m, @s, @t)",
                        new { g = grupo, id = k.Id, rev = pendiente ? (int?)null : k.Rev + 1, e = pendiente ? "pendiente" : "aplicada", o = JsonSerializer.Serialize(o),
                              cj = JsonSerializer.Serialize(k.Cambios), m = motivo, s = cuenta, t = ahora }, tx);
                    if (!pendiente) AplicarCorreccion(c, tx, k, k.Rev + 1, motivo, cuenta);
                    c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,@ac,@o,@d)",
                        new { a = ahora, c = cuenta, ac = pendiente ? "prueba.correccion_solicitada" : "prueba.corregida", o = k.Id,
                              d = string.Join("; ", k.Cambios.Select(x => $"{x[0]}: {x[1]} → {x[2]}")) + " · motivo: " + motivo }, tx);
                }
                tx.Commit();
            }
            return (grupo, pendiente ? "pendiente" : "aplicada");
        }
        /* El ingeniero aprueba o rechaza una corrección pendiente (todo el grupo junto). Al aprobar se recalcula con los datos de hoy. */
        public int RevisarCorreccion(string grupo, bool aprobar, string obs, string cuenta)
        {
            var items = Q("SELECT id, prueba_id, objetivo_json, motivo FROM correcciones WHERE grupo=@g AND estado='pendiente'", new { g = grupo });
            if (items.Count == 0) throw new InvalidOperationException("No hay ninguna corrección pendiente con ese número (¿ya se revisó?).");
            var calcs = aprobar ? items.Select(i => CalcularCorreccion((string)i["prueba_id"]!, JsonSerializer.Deserialize<ObjetivoCorreccion>((string)i["objetivo_json"]!)!, (string)i["motivo"]!)).ToList() : [];
            var ahora = Ahora();
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                for (var i = 0; i < items.Count; i++)
                {
                    var rev = aprobar ? calcs[i].Rev + 1 : (int?)null;
                    var n = c.Execute("UPDATE correcciones SET estado=@e, rev=@rev, cambios_json=COALESCE(@cj, cambios_json), revisor=@r, revisada=@t, observaciones=@o WHERE id=@id AND estado='pendiente'",
                        new { e = aprobar ? "aplicada" : "rechazada", rev, cj = aprobar ? JsonSerializer.Serialize(calcs[i].Cambios) : null, r = cuenta, t = ahora, o = obs.Length > 0 ? obs : null, id = items[i]["id"] }, tx);
                    if (n == 0) throw new InvalidOperationException("La corrección cambió mientras se revisaba: vuelva a cargar la página.");
                    if (aprobar) AplicarCorreccion(c, tx, calcs[i], rev!.Value, (string)items[i]["motivo"]!, cuenta);
                    c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,@ac,@o,@d)",
                        new { a = ahora, c = cuenta, ac = aprobar ? "prueba.correccion_aprobada" : "prueba.correccion_rechazada", o = items[i]["prueba_id"], d = obs }, tx);
                }
                tx.Commit();
            }
            return items.Count;
        }
        public string SqlCorrecciones => @"SELECT k.id, k.grupo, k.prueba_id, k.rev, k.estado, k.cambios_json, k.motivo, k.solicitante, us.nombre AS solicitante_nombre, k.solicitada,
            k.revisor, ur.nombre AS revisor_nombre, k.revisada, k.observaciones, p.tag_nombre, p.central, p.inicio AS prueba_inicio, p.estado AS prueba_estado
            FROM correcciones k JOIN pruebas p ON p.id=k.prueba_id LEFT JOIN usuarios us ON us.cuenta=k.solicitante LEFT JOIN usuarios ur ON ur.cuenta=k.revisor";

        /* ---- Rondas ---- */
        // Ronda de una prueba: la de su central que abarca la fecha. Una ronda puntual solo cuenta para sus tags.
        // Ronda de unidades (06-12-2026; varias desde 14-12-2026, «U1,COM»): solo los tags de esas unidades. Sin unidad = toda la central.
        // 15-12-2026: también cuentan los tags agregados o quitados a mano de la ronda (ronda_tags.modo).
        static readonly string RondaIncluyeTag = RondaPedido.SqlTagEnRonda("r", "@t", "(SELECT tu.unidad_gen FROM tags tu WHERE tu.tid=@t)");
        public long? RondaPara(string? central, string? tid, string inicioUtc)
        {
            if (central == null || !DateTime.TryParse(inicioUtc, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d)) return null;
            var dia = d.ToLocalTime().ToString("yyyy-MM-dd");
            return Q1<long?>($"SELECT r.id FROM rondas r WHERE r.central=@c AND @d BETWEEN r.inicio AND r.fin AND {RondaIncluyeTag} ORDER BY r.cerrada, r.inicio DESC{Lim("1")}",
                new { c = central, d = dia, t = tid });
        }
        // Al crear o mover una ronda, las pruebas de esa central se vuelven a asignar según su fecha (y los tags de la ronda).
        public void ReasignarRonda(string central)
        {
            foreach (var p in Q("SELECT id, tid, inicio FROM pruebas WHERE central=@c", new { c = central }))
                X("UPDATE pruebas SET ronda_id=@r WHERE id=@id", new { r = RondaPara(central, (string?)p["tid"], (string)p["inicio"]!), id = p["id"] });
        }
        /* Calendario central (06-12-2026): la tabla rondas es una COPIA del calendario de TRAZA con los mismos ids. Se actualiza aquí,
           sin borrar historia: una ronda que ya no está en el calendario solo desaparece si no tiene pruebas (TRAZA no deja borrar una
           ronda con pruebas). Devuelve las centrales cuyas rondas cambiaron de fechas, tipo, unidad, tags o estado (hay que reasignar sus
           pruebas) y si cambió algo (para el archivo de informes, que usa los nombres). */
        public (HashSet<string> centrales, bool algo) EspejoRondas(List<Dictionary<string, object?>> filas)
        {
            static string Firma(object? central, object? ug, object? ini, object? fin, object? tipo, object? cerrada, IEnumerable<string> tags) =>
                $"{central}|{ug}|{ini}|{fin}|{tipo}|{Convert.ToInt64(cerrada ?? 0L)}|{string.Join(",", tags.OrderBy(x => x, StringComparer.Ordinal))}";
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                // Firma de los tags: «tid» si está agregado (o es de la ronda puntual), «-tid» si se quitó a mano.
                var tagsAntes = c.Query("SELECT ronda_id, tid, modo FROM ronda_tags", transaction: tx).GroupBy(x => Convert.ToInt64(x.ronda_id))
                    .ToDictionary(g => g.Key, g => g.Select(x => (string)x.modo == "excluido" ? "-" + (string)x.tid : (string)x.tid).ToList());
                var antes = c.Query("SELECT * FROM rondas", transaction: tx).Select(r => new Dictionary<string, object?>((IDictionary<string, object?>)r)).ToDictionary(r => Convert.ToInt64(r["id"]));
                var centrales = new HashSet<string>(); var algo = false;
                var ids = filas.Select(f => Convert.ToInt64(f["id"])).ToHashSet();
                foreach (var (id, r) in antes.Where(a => !ids.Contains(a.Key)))
                {
                    if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM pruebas WHERE ronda_id=@id", new { id }, tx) > 0) continue;
                    c.Execute("DELETE FROM ronda_tags WHERE ronda_id=@id; DELETE FROM rondas WHERE id=@id", new { id }, tx);
                    centrales.Add((string)r["central"]!); algo = true;
                }
                foreach (var f in filas)
                {
                    var id = Convert.ToInt64(f["id"]); var tags = ((string[]?)f["tags"]) ?? []; var excl = ((string[]?)f.GetValueOrDefault("excluidos")) ?? [];
                    var p = new { id, central = f["central"], ug = f["unidad_gen"], nombre = f["nombre"], inicio = f["inicio"], fin = f["fin"], tec = string.Join(",", (string[]?)f["tecnicos"] ?? []),
                        notas = f["notas"], cerrada = Convert.ToInt64(f["cerrada"]), tipo = f["tipo"], creado = f["creado"], creado_por = f["creado_por"], modificado = f["modificado"],
                        cp = f["cerrada_por"], cen = f["cerrada_en"] };
                    var nueva = Firma(p.central, p.ug, p.inicio, p.fin, p.tipo, p.cerrada, tags.Concat(excl.Select(x => "-" + x)));
                    if (antes.TryGetValue(id, out var a))
                    {
                        var vieja = Firma(a["central"], a.GetValueOrDefault("unidad_gen"), a["inicio"], a["fin"], a["tipo"], a["cerrada"], tagsAntes.GetValueOrDefault(id) ?? []);
                        var igual = vieja == nueva && Equals(a["nombre"], p.nombre) && Equals(a["notas"], p.notas) && Equals(a["tecnicos"] ?? "", p.tec)
                            && Equals(a.GetValueOrDefault("cerrada_por"), p.cp) && Equals(a.GetValueOrDefault("modificado"), p.modificado);
                        if (igual) continue;
                        if (vieja != nueva) { centrales.Add((string)a["central"]!); centrales.Add((string)p.central!); }
                        c.Execute(@"UPDATE rondas SET central=@central, unidad_gen=@ug, nombre=@nombre, inicio=@inicio, fin=@fin, tecnicos=@tec, notas=@notas, cerrada=@cerrada, tipo=@tipo,
                            creado=@creado, creado_por=@creado_por, modificado=@modificado, cerrada_por=@cp, cerrada_en=@cen WHERE id=@id", p, tx);
                    }
                    else
                    {
                        var ins = @"INSERT INTO rondas (id, central, unidad_gen, nombre, inicio, fin, tecnicos, notas, cerrada, tipo, creado, creado_por, modificado, cerrada_por, cerrada_en)
                            VALUES (@id, @central, @ug, @nombre, @inicio, @fin, @tec, @notas, @cerrada, @tipo, @creado, @creado_por, @modificado, @cp, @cen)";
                        c.Execute("SET IDENTITY_INSERT dbo.rondas ON; " + ins + "; SET IDENTITY_INSERT dbo.rondas OFF;", p, tx);
                        centrales.Add((string)p.central!);
                    }
                    c.Execute("DELETE FROM ronda_tags WHERE ronda_id=@id", new { id }, tx);
                    if (tags.Length > 0) c.Execute("INSERT INTO ronda_tags (ronda_id, tid, modo) VALUES (@id, @tid, 'incluido')", tags.Select(tid => new { id, tid }), tx);
                    if (excl.Length > 0) c.Execute("INSERT INTO ronda_tags (ronda_id, tid, modo) VALUES (@id, @tid, 'excluido')", excl.Except(tags).Select(tid => new { id, tid }), tx);
                    algo = true;
                }
                tx.Commit();
                return (centrales, algo);
            }
        }
        /* Rondas que tenía el módulo antes del calendario central (importación única a TRAZA, con los mismos ids). */
        public (List<Dictionary<string, object?>> rondas, List<(long, string)> tags) RondasParaImportar() =>
            (Q("SELECT * FROM rondas ORDER BY id"), Q("SELECT ronda_id, tid FROM ronda_tags WHERE modo='incluido'").Select(x => (Convert.ToInt64(x["ronda_id"]), (string)x["tid"]!)).ToList());

        // Tags de una ronda puntual: se reemplazan; solo se aceptan tags de la misma central. Una ronda completa no tiene lista.
        public void GuardarTagsRonda(long id, RondaDto d)
        {
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                // Una ronda completa conserva los tags agregados o quitados a mano (15-12-2026); la puntual toma la lista del formulario.
                if (d.Tipo == "puntual") c.Execute("DELETE FROM ronda_tags WHERE ronda_id=@id", new { id }, tx);
                if (d.Tipo == "puntual")
                    c.Execute(@"INSERT INTO ronda_tags (ronda_id, tid, modo) SELECT @id, t.tid, 'incluido' FROM tags t WHERE t.central=@c AND t.tid IN @ts
                        AND NOT EXISTS (SELECT 1 FROM ronda_tags x WHERE x.ronda_id=@id AND x.tid=t.tid)", new { id, c = d.Central, ts = d.Tags }, tx);
                tx.Commit();
            }
        }
        public List<Dictionary<string, object?>> Rondas(Config cfg, string? central, long? id = null)
        {
            // Avance de la ronda (mismo criterio que la Estación): manda la prueba más reciente de cada tag en la ronda.
            // Realizada = enviada (por aprobar) o aprobada; rechazada = hay que repetirla. Simuladas solo con el modo práctica.
            var rows = Q(@"WITH ult AS (SELECT p.ronda_id, p.tid, p.estado, ROW_NUMBER() OVER (PARTITION BY p.ronda_id, p.tid ORDER BY p.inicio DESC) AS rn
                    FROM pruebas p WHERE p.tid IS NOT NULL AND p.ronda_id IS NOT NULL AND (p.simulada=0 OR @sim=1) AND p.estado<>'anulada')
                SELECT r.*, (SELECT COUNT(*) FROM ult WHERE ult.ronda_id=r.id AND ult.rn=1 AND ult.estado IN ('recibida','aprobada','simulada')) AS tags_probados,
                (SELECT COUNT(*) FROM ult WHERE ult.ronda_id=r.id AND ult.rn=1 AND ult.estado='aprobada') AS tags_aprobados,
                -- Pruebas de la ronda (todas, también simuladas: las que muestra la pestaña Pruebas al desplegar la ronda).
                (SELECT COUNT(*) FROM pruebas p WHERE p.ronda_id=r.id AND p.estado<>'anulada') AS n_pruebas,
                (SELECT COUNT(*) FROM pruebas p WHERE p.ronda_id=r.id AND (p.estado='recibida' OR (@sim=1 AND p.estado='simulada'))) AS n_por_aprobar,
                (SELECT COUNT(*) FROM pruebas p WHERE p.ronda_id=r.id AND p.estado='aprobada') AS n_aprobadas,
                -- Correcciones por aprobar (de pruebas ya enviadas o aprobadas): se muestran aparte de las pruebas por aprobar.
                (SELECT COUNT(*) FROM correcciones k JOIN pruebas p ON p.id=k.prueba_id WHERE p.ronda_id=r.id AND k.estado='pendiente') AS n_corr_por_aprobar,
                (SELECT COUNT(*) FROM tags t WHERE t.central=r.central AND t.en_alcance=1 AND t.baja=0 AND t.aplica=1 AND " + RondaPedido.SqlTagEnRonda("r", "t.tid", "t.unidad_gen") + @") AS tags_total
                FROM rondas r WHERE 1=1" + (central != null ? " AND r.central=@central" : "") + (id != null ? " AND r.id=@id" : "") + " ORDER BY r.inicio DESC",
                new { central, id, sim = cfg.PermitirAprobarSimuladas ? 1 : 0 });
            var hoy = DateTime.Today.ToString("yyyy-MM-dd");
            var filasTag = Q("SELECT ronda_id, tid, modo FROM ronda_tags");
            Dictionary<long, string[]> PorModo(string m) => filasTag.Where(x => (string?)x["modo"] == m).GroupBy(x => Convert.ToInt64(x["ronda_id"])).ToDictionary(g => g.Key, g => g.Select(x => (string)x["tid"]!).ToArray());
            var tagsDe = PorModo("incluido"); var exclDe = PorModo("excluido");
            foreach (var r in rows)
            {
                // tags: los de la ronda puntual o agregados a mano; excluidos: quitados a mano de una ronda completa.
                r["tags"] = tagsDe.TryGetValue(Convert.ToInt64(r["id"]), out var ts) ? ts : Array.Empty<string>();
                r["excluidos"] = exclDe.TryGetValue(Convert.ToInt64(r["id"]), out var ex) ? ex : Array.Empty<string>();
                var ini = (string)r["inicio"]!; var fin = (string)r["fin"]!;
                r["estado"] = Convert.ToInt64(r["cerrada"]) == 1 ? "cerrada" : string.CompareOrdinal(hoy, ini) < 0 ? "programada" : string.CompareOrdinal(hoy, fin) <= 0 ? "en_curso" : "atrasada";
                r["tecnicos"] = ((string?)r["tecnicos"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
            }
            return rows;
        }

        /* Clase IEC 60751 alcanzada por una prueba: para cada punto, la clase más exigente cuya tolerancia cubre su error
           (tolerancia = a + b·|t|); la de la prueba es la peor de sus puntos. Mismo criterio que comun/informe.js. */
        static readonly (string clase, double a, double b)[] ClasesIec = { ("AA", 0.10, 0.0017), ("A", 0.15, 0.002), ("B", 0.30, 0.005), ("C", 0.60, 0.01), ("Estándar", 1.0, 0.015) };   // después de C, la clase interna «Estándar»
        public static string? ClaseAlcanzada(IEnumerable<(double? error, double? t)> puntos)
        {
            var peor = -1;
            foreach (var (e, t) in puntos)
            {
                if (e is not double ev || t is not double tv) continue;
                var i = Array.FindIndex(ClasesIec, k => Math.Abs(ev) <= k.a + k.b * Math.Abs(tv));
                if (i < 0) return "Fuera de clase";
                peor = Math.Max(peor, i);
            }
            return peor < 0 ? null : ClasesIec[peor].clase;
        }

        /* ---- Informe general de una ronda: SOLO las pruebas APROBADAS por un administrador. Las realizadas que esperan
           revisión, las rechazadas y las descartadas no aparecen. Las simuladas cuentan solo con el modo práctica, marcadas. ---- */
        public Dictionary<string, object?>? InformeRonda(Config cfg, long id)
        {
            var r = Rondas(cfg, null, id).FirstOrDefault();
            foreach (var k in new[] { "tags_probados", "n_pruebas", "n_por_aprobar", "n_corr_por_aprobar" }) r?.Remove(k);   // cuentan también las realizadas sin aprobar: no van en este informe
            if (r == null) return null;
            var tags = Q(@"SELECT t.tid, t.tag, t.nombre_propuesto, t.descripcion, t.aplica, t.motivo_no_aplica FROM tags t
                WHERE t.central=@c AND t.en_alcance=1 AND t.baja=0 AND EXISTS (SELECT 1 FROM rondas r WHERE r.id=@id AND " + RondaPedido.SqlTagEnRonda("r", "t.tid", "t.unidad_gen") + @")
                ORDER BY t.tag", new { c = r["central"], id });
            var pruebas = Q(SqlPruebas + " WHERE p.ronda_id=@id AND p.estado='aprobada'" + (cfg.PermitirAprobarSimuladas ? "" : " AND p.simulada=0")
                + " ORDER BY p.tag_nombre, p.inicio", new { id });
            var ids = pruebas.Select(p => (string)p["id"]!).ToList();
            var pts = Q("SELECT prueba_id, n, sentido, consigna, estable, fin, t_ref, t_sen, error, u_exp, tolerancia, cumple FROM puntos WHERE prueba_id IN @ids ORDER BY prueba_id, n", new { ids })
                .GroupBy(x => (string)x["prueba_id"]!).ToDictionary(g => g.Key, g => g.ToList());
            // Muestras reducidas (a lo sumo ~240 por prueba) para las gráficas pequeñas de cada sensor en el informe general.
            var mus = Q("SELECT prueba_id, i, hora, bloque, consigna, t_ref, t_sen FROM muestras WHERE prueba_id IN @ids ORDER BY prueba_id, i", new { ids })
                .GroupBy(x => (string)x["prueba_id"]!).ToDictionary(g => g.Key, g => { var l = g.ToList(); var paso = Math.Max(1, (int)Math.Ceiling(l.Count / 240.0));
                    return l.Where((_, i) => i % paso == 0 || i == l.Count - 1).Select(m => { m.Remove("prueba_id"); m.Remove("i"); return m; }).ToList(); });
            // Patrón con que se hicieron las pruebas (el de la más reciente): pozo y sonda de referencia, para los parámetros de la ronda.
            var eqJson = pruebas.OrderByDescending(p => (string?)p["inicio"], StringComparer.Ordinal).Select(p => p.GetValueOrDefault("equipo_json") as string).FirstOrDefault(s => !string.IsNullOrEmpty(s));
            static double? D(object? v) => v is null ? null : Convert.ToDouble(v);
            foreach (var p in pruebas)
            {
                foreach (var k in new[] { "equipo_json", "config_json", "sensor_json", "ficha_json", "bytes", "n_muestras", "estacion", "version_estacion" }) p.Remove(k);
                var ps = pts.TryGetValue((string)p["id"]!, out var l) ? l : new();
                var errs = ps.Select(x => D(x["error"])).OfType<double>().ToList();
                var us = ps.Select(x => D(x["u_exp"])).OfType<double>().ToList();
                p["error_max"] = errs.Count > 0 ? errs.Max(Math.Abs) : null;
                p["u_max"] = us.Count > 0 ? us.Max() : null;
                // Clase alcanzada (IEC 60751): la peor de los puntos, igual que «Peor clase alcanzada» del informe de la prueba.
                p["clase_alcanzada"] = ClaseAlcanzada(ps.Select(x => (D(x["error"]), D(x["t_ref"]) ?? D(x["consigna"]))));
                p["puntos"] = ps.Select(x => { var y = new Dictionary<string, object?>(x); y.Remove("prueba_id"); return y; }).ToList();
                p["muestras"] = mus.TryGetValue((string)p["id"]!, out var ml) ? ml : new();
            }
            // Resumen por tag (de los que se verifican): cuenta la última prueba aprobada de cada uno.
            var aplican = tags.Where(t => Convert.ToInt64(t["aplica"]) == 1).Select(t => (string)t["tid"]!).ToHashSet();
            var ultima = pruebas.Where(p => p["tid"] is string t && aplican.Contains(t)).GroupBy(p => (string)p["tid"]!)
                .Select(g => g.OrderBy(p => (string)p["inicio"]!, StringComparer.Ordinal).Last()).ToList();
            var resumen = new Dictionary<string, object?>
            {
                ["tags"] = aplican.Count, ["aprobados"] = ultima.Count, ["sin_aprobar"] = aplican.Count - ultima.Count,
                ["cumplen"] = ultima.Count(p => (string?)p["resultado"] == "cumple"), ["no_cumplen"] = ultima.Count(p => (string?)p["resultado"] == "no_cumple"),
                ["no_aplican"] = tags.Count - aplican.Count, ["pruebas_aprobadas"] = pruebas.Count,
            };
            // Firma del ingeniero: quien cerró la ronda (último «ronda.cerrar» de la bitácora). Ronda abierta: firma en blanco.
            Dictionary<string, object?>? firma = null;
            if (Convert.ToInt64(r["cerrada"]) == 1 && r.GetValueOrDefault("cerrada_por") is string cpor)
            {
                // Calendario central (06-12-2026): la ronda guarda quién la cerró, aunque la haya cerrado desde otro módulo.
                firma = new() { ["nombre"] = Q1<string>("SELECT nombre FROM usuarios WHERE cuenta=@c", new { c = cpor }) ?? cpor, ["cuenta"] = cpor, ["fecha"] = r.GetValueOrDefault("cerrada_en") };
            }
            else if (Convert.ToInt64(r["cerrada"]) == 1)
            {
                var b = Q("SELECT b.cuenta, b.at, u.nombre FROM bitacora b LEFT JOIN usuarios u ON u.cuenta=b.cuenta WHERE b.accion='ronda.cerrar' AND b.objeto=@o ORDER BY b.id DESC" + Lim("1"),
                    new { o = id.ToString() }).FirstOrDefault();
                if (b != null) firma = new() { ["nombre"] = b["nombre"] ?? b["cuenta"], ["cuenta"] = b["cuenta"], ["fecha"] = b["at"] };
            }
            return new Dictionary<string, object?> { ["ronda"] = r, ["generado"] = Ahora(), ["simuladas_cuentan"] = cfg.PermitirAprobarSimuladas,
                ["resumen"] = resumen, ["tags"] = tags, ["pruebas"] = pruebas, ["firma"] = firma,
                ["equipo"] = eqJson == null ? null : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, object?>>(eqJson) };
        }

        /* ---- Rondas sin duplicados: en una central no puede haber dos rondas con el mismo nombre, ni dos rondas abiertas
           con fechas que se traslapen (así una prueba siempre cae en una sola ronda). ---- */
        public string? RondaChoca(RondaDto d, long? id)
        {
            var mismo = Q("SELECT nombre, inicio, fin FROM rondas WHERE central=@c AND nombre=@n AND id<>@id",
                new { c = d.Central, n = d.Nombre!.Trim(), id = id ?? -1 }).FirstOrDefault();
            if (mismo != null) return $"Ya existe la ronda {mismo["nombre"]} ({mismo["inicio"]} a {mismo["fin"]}). Edite esa ronda en lugar de crear otra.";
            var cruce = Q("SELECT nombre, inicio, fin FROM rondas WHERE central=@c AND cerrada=0 AND id<>@id AND inicio<=@f AND fin>=@i",
                new { c = d.Central, i = d.Inicio, f = d.Fin, id = id ?? -1 }).FirstOrDefault();
            return cruce == null ? null : $"Las fechas se traslapan con la ronda {cruce["nombre"]} ({cruce["inicio"]} a {cruce["fin"]}) de {d.Central}.";
        }

        /* ---- Tablero: resumen por central. Los técnicos ven su avance; los admins, además, lo pendiente de aprobar ---- */
        public object Tablero(Config cfg, Usuario u)
        {
            var tags = TagsEstado(cfg, null);
            var rondas = Rondas(cfg, null).Where(r => (string?)r["estado"] != "cerrada").ToList();
            var centrales = tags.GroupBy(t => (string?)t["central"] ?? "—").OrderBy(g => g.Key).Select(g =>
            {
                var ap = g.Where(t => (string?)t["estado_cal"] != "no_aplica").ToList();
                var ronda = rondas.Where(r => (string?)r["central"] == g.Key).OrderBy(r => (string?)r["estado"] == "en_curso" || (string?)r["estado"] == "atrasada" ? 0 : 1).ThenBy(r => (string?)r["inicio"]).FirstOrDefault();
                var proxVence = ap.Where(t => t["vence"] != null).Select(t => (string)t["vence"]!).OrderBy(x => x).FirstOrDefault();
                return new Dictionary<string, object?>
                {
                    ["central"] = g.Key, ["total"] = ap.Count, ["no_aplica"] = g.Count() - ap.Count,
                    ["con_sensor"] = ap.Count(t => t["sensor_id"] != null),
                    ["al_dia"] = ap.Count(t => (string?)t["estado_cal"] == "al_dia"), ["por_vencer"] = ap.Count(t => (string?)t["estado_cal"] == "por_vencer"),
                    ["vencido"] = ap.Count(t => (string?)t["estado_cal"] == "vencido"), ["sin_prueba"] = ap.Count(t => (string?)t["estado_cal"] == "sin_prueba"),
                    ["requiere_recal"] = ap.Count(t => (string?)t["estado_cal"] == "requiere_recal"),
                    ["pendientes_aprobacion"] = ap.Sum(t => Convert.ToInt64(t["pendientes"])), ["proximo_vencimiento"] = proxVence, ["ronda"] = ronda,
                };
            }).ToList();
            var porAprobar = u.Admin ? Q(SqlPruebas + " WHERE p.estado='recibida'" + (cfg.PermitirAprobarSimuladas ? " OR p.estado='simulada'" : "") + " ORDER BY p.inicio") : null;
            var mias = Q(SqlPruebas + " WHERE p.tecnico=@c AND p.simulada=0 AND p.estado<>'anulada' ORDER BY p.inicio DESC" + Lim("20"), new { c = u.Cuenta });
            var misRondas = rondas.Where(r => u.Admin || ((string[])r["tecnicos"]!).Length == 0 || ((string[])r["tecnicos"]!).Contains(u.Cuenta)).ToList();
            // Pozos: la última calibración aprobada de cada equipo y su vencimiento; las que esperan revisión.
            var pozos = Q(@"SELECT equipo_serie, equipo_idn, MAX(CASE WHEN estado='aprobada' THEN vence END) AS vence,
                    MAX(CASE WHEN estado='aprobada' THEN inicio END) AS ultima_aprobada, SUM(CASE WHEN estado='recibida' OR (estado='simulada' AND @sim=1 AND revisada IS NULL) THEN 1 ELSE 0 END) AS por_revisar
                FROM calibraciones_pozo GROUP BY equipo_serie, equipo_idn", new { sim = cfg.PermitirAprobarSimuladas ? 1 : 0 });
            return new { centrales, por_aprobar = porAprobar, mis_pruebas = mias, mis_rondas = misRondas, pozos, totales = new {
                total = centrales.Sum(c => (int)c["total"]!), al_dia = centrales.Sum(c => (int)c["al_dia"]!), por_vencer = centrales.Sum(c => (int)c["por_vencer"]!),
                vencido = centrales.Sum(c => (int)c["vencido"]!), sin_prueba = centrales.Sum(c => (int)c["sin_prueba"]!), requiere_recal = centrales.Sum(c => (int)c["requiere_recal"]!), pendientes_aprobacion = centrales.Sum(c => Convert.ToInt64(c["pendientes_aprobacion"])) } };
        }

        /* ---- Calendario: rondas del mes, vencimientos por día y propuestas de fechas ---- */
        public object Calendario(Config cfg, DateOnly mes)
        {
            var desde = mes.ToString("yyyy-MM-dd"); var hasta = mes.AddMonths(1).AddDays(-1).ToString("yyyy-MM-dd");
            var rondas = Rondas(cfg, null).Where(r => string.CompareOrdinal((string)r["inicio"]!, hasta) <= 0 && string.CompareOrdinal((string)r["fin"]!, desde) >= 0).ToList();
            var tags = TagsEstado(cfg, null).Where(t => (string?)t["estado_cal"] != "no_aplica").ToList();
            var vencen = tags.Where(t => t["vence"] is string v && string.CompareOrdinal(v, desde) >= 0 && string.CompareOrdinal(v, hasta) <= 0)
                .GroupBy(t => ((string)t["vence"]!, (string?)t["central"])).Select(g => new { dia = g.Key.Item1, central = g.Key.Item2, n = g.Count() }).OrderBy(x => x.dia).ToList();
            var abiertas = Rondas(cfg, null).Where(r => (string?)r["estado"] != "cerrada").ToList();
            var hoy = DateOnly.FromDateTime(DateTime.Today);
            // Propuesta por central: dos semanas antes del primer vencimiento (o lo antes posible si ya hay vencidos o nunca se probó).
            var propuestas = tags.GroupBy(t => (string?)t["central"] ?? "—").OrderBy(g => g.Key).Select(g =>
            {
                var primero = g.Where(t => t["vence"] != null).Select(t => DateOnly.ParseExact((string)t["vence"]!, "yyyy-MM-dd")).OrderBy(x => x).Cast<DateOnly?>().FirstOrDefault();
                var sinPrueba = g.Count(t => (string?)t["estado_cal"] == "sin_prueba"); var vencidos = g.Count(t => (string?)t["estado_cal"] == "vencido");
                var recal = g.Count(t => (string?)t["estado_cal"] == "requiere_recal");   // última prueba no cumple: también urge
                var sug = primero == null || vencidos > 0 || sinPrueba > 0 || recal > 0 ? hoy.AddDays(7) : primero.Value.AddDays(-14);
                if (sug < hoy) sug = hoy.AddDays(7);
                var ronda = abiertas.Where(r => (string?)r["central"] == g.Key).OrderBy(r => (string?)r["inicio"]).FirstOrDefault();
                return new { central = g.Key, tags = g.Count(), sin_prueba = sinPrueba, vencidos, primer_vencimiento = primero?.ToString("yyyy-MM-dd"),
                    sugerida = sug.ToString("yyyy-MM-dd"), ronda_programada = ronda };
            }).ToList();
            return new { mes = mes.ToString("yyyy-MM"), desde, hasta, rondas, vencen, propuestas };
        }

        /* ---- Pruebas ---- */
        public string SqlPruebas => @"SELECT p.id, p.tipo, p.momento, p.sensor_id, p.tid, p.tag_nombre, p.central, p.ronda_id, p.tecnico, ut.nombre AS tecnico_nombre,
            p.estacion, p.version_estacion, p.inicio, p.fin, p.terminacion, p.simulada, p.clase_objetivo, p.resultado, p.n_puntos, p.n_muestras, p.hash, p.bytes,
            p.recibida, p.estado, p.fuera_ronda, p.motivo_fuera_ronda, p.ficha_json, p.revisor, ur.nombre AS revisor_nombre, p.revisada, p.observaciones, p.notas, p.equipo_json, p.config_json, p.sensor_json,
            p.rev, p.estado_previo, p.anulada_por, p.anulada_el, p.motivo_anulacion, (SELECT COUNT(*) FROM correcciones k WHERE k.prueba_id=p.id AND k.estado='pendiente') AS correccion_pendiente,
            s.serie AS sensor_serie, " + SensorModelo + @" AS sensor_modelo, r.nombre AS ronda_nombre, tg.descripcion AS tag_descripcion, tg.unidad_gen AS tag_unidad,
            CASE WHEN p.tid IS NOT NULL AND NOT EXISTS (SELECT 1 FROM instalaciones i WHERE i.tid=p.tid AND i.sensor_id=p.sensor_id AND i.desde <= COALESCE(p.fin,p.inicio))
                 THEN 1 ELSE 0 END AS previa_instalacion
            FROM pruebas p LEFT JOIN usuarios ut ON ut.cuenta=p.tecnico LEFT JOIN usuarios ur ON ur.cuenta=p.revisor
            LEFT JOIN sensores s ON s.id=p.sensor_id LEFT JOIN rondas r ON r.id=p.ronda_id LEFT JOIN tags tg ON tg.tid=p.tid";

        /* ---- Asignación (opción C): ¿el tag está en una ronda en curso de su central asignada a esta cuenta? ----
           Ronda en curso = no cerrada y el día dentro de sus fechas. Sin técnicos asignados, la ronda es de todos. */
        public (bool enRonda, Dictionary<string, object?>? ronda, string? central) Asignacion(string tid, string cuenta, DateOnly dia)
        {
            var central = Q1<string>("SELECT central FROM tags WHERE tid=@t", new { t = tid });
            if (central == null) return (false, null, null);
            // Una ronda puntual solo pone "en ronda" a sus tags; los demás tags de la central quedan fuera de ronda (con motivo).
            var rs = Q($"SELECT r.id, r.nombre, r.inicio, r.fin, r.tecnicos, r.tipo FROM rondas r WHERE r.central=@c AND r.cerrada=0 AND @d BETWEEN r.inicio AND r.fin AND {RondaIncluyeTag} ORDER BY r.inicio",
                new { c = central, d = dia.ToString("yyyy-MM-dd"), t = tid });
            foreach (var r in rs)
            {
                var tec = ((string?)r["tecnicos"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);
                r["tecnicos"] = tec;
                if (tec.Length == 0 || tec.Contains(cuenta)) return (true, r, central);
            }
            return (false, rs.FirstOrDefault(), central);
        }

        public object Acuse(string id, bool repetido)
        {
            var p = Q("SELECT id, hash, bytes, n_puntos, n_muestras, recibida, estado FROM pruebas WHERE id=@id", new { id }).First();
            p["repetido"] = repetido; return p;
        }

        static readonly string[] TiposPrueba = ["multipunto", "punto_unico", "histeresis"];
        static readonly string[] MimesFoto = ["image/jpeg", "image/png", "image/webp"];
        static readonly string[] ItemsRevision = ["vaina", "cabezal", "cable"];
        static readonly string[] ValoresRevision = ["bien", "danado", "na"];
        /* Ficha del sensor (formato 2): obligatoria, con 1 a 3 fotos íntegras (huella por foto), observaciones, revisión visual
           y la confirmación de la serie. Un sensor con serie genérica (GEN-…) no se puede probar: primero se registran sus datos reales. */
        static (string? error, string? json, List<(int n, string mime, string sha, byte[] datos)> fotos) ValidarFicha(PruebaEnvio p)
        {
            var fotos = new List<(int, string, string, byte[])>();
            if (p.Formato < 2 && p.Ficha == null) return (null, null, fotos);
            var f = p.Ficha;
            if (f == null) return ("Falta la ficha del sensor (inspección, observaciones y foto). Prepare la prueba desde la Estación.", null, fotos);
            // La serie es opcional (versión 6): solo si el sensor tiene una se exige confirmarla en el sensor físico.
            var serie = p.Sensor is JsonElement s && s.ValueKind == JsonValueKind.Object && s.TryGetProperty("serie", out var sv) && sv.ValueKind == JsonValueKind.String ? sv.GetString() ?? "" : "";
            var conSerie = SensorDto.SinRelleno(serie.Trim()) is { Length: > 0 } serieReal && !serieReal.StartsWith("GEN-", StringComparison.OrdinalIgnoreCase);
            if (conSerie && !f.SerieConfirmada) return ("La ficha no confirma que la serie del sensor físico coincide con la registrada.", null, fotos);
            var obs = (f.Observaciones ?? "").Trim();
            if (obs.Length < 3) return ("La ficha del sensor no tiene observaciones.", null, fotos);
            var rev = f.Revision ?? new();
            if (ItemsRevision.Any(k => !rev.TryGetValue(k, out var v) || !ValoresRevision.Contains(v))) return ("La revisión visual de la ficha está incompleta (vaina, cabezal y cable).", null, fotos);
            if (f.Fotos.Count is < 1 or > 3) return ("La ficha debe traer entre 1 y 3 fotos del sensor.", null, fotos);
            foreach (var x in f.Fotos)
            {
                if (!MimesFoto.Contains(x.Mime)) return ($"Foto {x.N}: formato no permitido ({x.Mime}).", null, fotos);
                byte[] d; try { d = Convert.FromBase64String(x.Datos ?? ""); } catch (FormatException) { return ($"Foto {x.N}: datos no válidos.", null, fotos); }
                if (d.Length == 0 || d.Length > 4_000_000) return ($"Foto {x.N}: tamaño no válido ({d.Length} bytes; máx. 4 MB).", null, fotos);
                var h = Convert.ToHexStringLower(SHA256.HashData(d));
                if (!string.Equals(h, x.Sha256, StringComparison.OrdinalIgnoreCase)) return ($"Foto {x.N}: la huella no coincide (foto dañada en el envío).", null, fotos);
                if (fotos.Any(y => y.Item1 == x.N)) return ($"Foto {x.N} repetida.", null, fotos);
                fotos.Add((x.N, x.Mime!, h, d));
            }
            var json = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["preparada"] = f.Preparada, ["observaciones"] = obs.Length > 2000 ? obs[..2000] : obs, ["revision"] = rev.Where(k => ItemsRevision.Contains(k.Key)).ToDictionary(),
                ["serie_confirmada"] = f.SerieConfirmada, ["dimensiones_confirmadas"] = f.DimensionesConfirmadas, ["sensor_cambiado"] = f.SensorCambiado,
                ["fotos"] = fotos.Select(y => new Dictionary<string, object> { ["n"] = y.Item1, ["mime"] = y.Item2, ["sha256"] = y.Item3, ["bytes"] = y.Item4.Length }).ToList()
            });
            return (null, json, fotos);
        }
        public (string? error, int status, bool repetido) GuardarPrueba(PruebaEnvio p, byte[] crudo, string hash, Usuario u, Config cfg)
        {
            if (!Guid.TryParse(p.Id, out var g)) return ("El id de la prueba debe ser un GUID.", 400, false);
            p.Id = g.ToString("D");
            if (p.Tipo == null || !TiposPrueba.Contains(p.Tipo)) return ("Tipo de prueba no válido (multipunto, punto_unico o histeresis).", 400, false);
            if (p.Momento is not (null or "" or "as_found" or "as_left")) return ("Momento no válido (as_found o as_left).", 400, false);
            if (Utc(p.Inicio) is not string inicio) return ("Falta la fecha de inicio.", 400, false);
            if (p.Puntos.Count > 500 || p.Muestras.Count > 500_000) return ("Demasiados puntos o muestras.", 400, false);
            var previo = Q("SELECT hash FROM pruebas WHERE id=@id", new { id = p.Id }).FirstOrDefault();
            if (previo != null) return (string?)previo["hash"] == hash ? (null, 200, true) : ("Ya existe una prueba con ese id y otro contenido.", 409, false);
            if (Q1<long?>("SELECT id FROM sensores WHERE id=@s", new { s = p.SensorId }) == null) return ("El sensor de la prueba no existe en el servidor.", 400, false);
            Dictionary<string, object?>? tag = null;
            if (!string.IsNullOrWhiteSpace(p.Tid)) { tag = Q("SELECT tid, tag, central FROM tags WHERE tid=@t", new { t = p.Tid }).FirstOrDefault(); if (tag == null) return ("El tag de la prueba no existe.", 400, false); }
            var central = (string?)tag?["central"];
            // Opción C: un tag fuera de las rondas en curso asignadas al técnico se puede probar, pero con motivo (queda marcado).
            var fuera = false; var motivoFuera = (p.MotivoFueraRonda ?? "").Trim();
            if (tag != null)
            {
                var dia = DateOnly.FromDateTime(DateTime.Parse(inicio, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal).ToLocalTime());
                fuera = !Asignacion((string)tag["tid"]!, u.Cuenta, dia).enRonda;
                if (fuera && motivoFuera.Length < 3) return ("Este tag no está en una ronda en curso asignada a usted: la prueba es fuera de ronda y requiere un motivo.", 400, false);
            }
            if (motivoFuera.Length > 500) motivoFuera = motivoFuera[..500];
            var (errFicha, fichaJson, fotos) = ValidarFicha(p);
            if (errFicha != null) return (errFicha, 400, false);
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                c.Execute(@"INSERT INTO pruebas (id, tipo, momento, sensor_id, tid, tag_nombre, central, ronda_id, tecnico, estacion, version_estacion, inicio, fin, terminacion,
                    simulada, equipo_json, config_json, sensor_json, clase_objetivo, resultado, n_puntos, n_muestras, hash, bytes, recibida, estado, notas, fuera_ronda, motivo_fuera_ronda, ficha_json)
                    VALUES (@id,@tipo,@mom,@sid,@tid,@tag,@cen,NULL,@tec,@est,@ver,@ini,@fin,@ter,@sim,@eq,@cf,@sj,@cl,@res,@np,@nm,@h,@b,@t,@estado,@notas,@fr,@mfr,@fj)",
                    new { id = p.Id, tipo = p.Tipo, mom = string.IsNullOrEmpty(p.Momento) ? null : p.Momento, sid = p.SensorId, tid = tag?["tid"], tag = tag?["tag"], cen = central,
                        tec = u.Cuenta, est = p.Estacion, ver = p.VersionEstacion, ini = inicio, fin = Utc(p.Fin), ter = p.Terminacion, sim = p.Simulada ? 1 : 0,
                        eq = p.Equipo?.GetRawText(), cf = p.Config?.GetRawText(), sj = p.Sensor?.GetRawText(), cl = p.ClaseObjetivo, res = p.Resultado,
                        np = p.Puntos.Count, nm = p.Muestras.Count, h = hash, b = crudo.Length, t = Ahora(), estado = p.Simulada ? "simulada" : "recibida", notas = p.Notas,
                        fr = fuera ? 1 : 0, mfr = fuera ? motivoFuera : null, fj = fichaJson }, tx);
                foreach (var f in fotos)
                    c.Execute("INSERT INTO fotos_prueba (prueba_id, n, mime, sha256, bytes, datos) VALUES (@p,@n,@m,@s,@b,@d)",
                        new { p = p.Id, n = f.n, m = f.mime, s = f.sha, b = f.datos.Length, d = f.datos }, tx);
                c.Execute(@"INSERT INTO puntos (prueba_id, n, sentido, consigna, inicio, estable, fin, t_ref, t_sen, r_sen, error, desv_est, u_exp, k, tolerancia, cumple, n_muestras)
                    VALUES (@Pid,@N,@Sentido,@Consigna,@Inicio,@Estable,@Fin,@TRef,@TSen,@RSen,@Error,@DesvEst,@UExp,@K,@Tolerancia,@Cumple,@NMuestras)",
                    p.Puntos.Select(x => new { Pid = p.Id, x.N, x.Sentido, Consigna = Finito(x.Consigna), Inicio = Utc(x.Inicio), Estable = Utc(x.Estable), Fin = Utc(x.Fin),
                        TRef = Finito(x.TRef), TSen = Finito(x.TSen), RSen = Finito(x.RSen), Error = Finito(x.Error), DesvEst = Finito(x.DesvEst), UExp = Finito(x.UExp),
                        K = Finito(x.K), Tolerancia = Finito(x.Tolerancia), Cumple = x.Cumple == null ? (int?)null : x.Cumple.Value ? 1 : 0, x.NMuestras }), tx);
                InsertarMuestras((SqlConnection)c, (SqlTransaction)tx, p.Id!, p.Muestras);
                using (var gz = new MemoryStream())
                {
                    using (var z = new GZipStream(gz, CompressionLevel.SmallestSize, true)) z.Write(crudo);
                    c.Execute("INSERT INTO pruebas_crudo (prueba_id, cuerpo_gz) VALUES (@p,@z)", new { p = p.Id, z = gz.ToArray() }, tx);
                }
                c.Execute("INSERT INTO bitacora (at, cuenta, accion, objeto, detalle) VALUES (@a,@c,'prueba.recibir',@o,@d)",
                    new { a = Ahora(), c = u.Cuenta, o = p.Id, d = $"{p.Tipo} · {tag?["tag"] ?? "prueba libre"} · {p.Puntos.Count} puntos · {p.Muestras.Count} muestras{(p.Simulada ? " · SIMULADA" : "")}" }, tx);
                tx.Commit();
            }
            X("UPDATE pruebas SET ronda_id=@r WHERE id=@id", new { r = RondaPara(central, (string?)tag?["tid"], inicio), id = p.Id });
            return (null, 200, false);
        }
        /* Las muestras (hasta 500.000 por prueba) entran por carga masiva, en la misma transacción. */
        static void InsertarMuestras(SqlConnection c, SqlTransaction tx, string id, List<MuestraEnvio> muestras)
        {
            if (muestras.Count == 0) return;
            var dt = new DataTable("muestras");
            dt.Columns.Add("prueba_id", typeof(string)); dt.Columns.Add("i", typeof(long)); dt.Columns.Add("t", typeof(double)); dt.Columns.Add("hora", typeof(string));
            foreach (var n in new[] { "bloque", "consigna", "calor" }) dt.Columns.Add(n, typeof(double));
            dt.Columns.Add("estable_eq", typeof(long));
            foreach (var n in new[] { "t_ref", "t_sen", "r_sen" }) dt.Columns.Add(n, typeof(double));
            static object V(double? d) => d is double x && double.IsFinite(x) ? x : DBNull.Value;
            for (int i = 0; i < muestras.Count; i++)
            {
                var m = muestras[i];
                dt.Rows.Add(id, (long)i, V(m.T), (object?)Utc(m.Hora) ?? DBNull.Value, V(m.Bloque), V(m.Consigna), V(m.Calor),
                    m.EstableEq == null ? DBNull.Value : m.EstableEq.Value ? 1L : 0L, V(m.TRef), V(m.TSen), V(m.RSen));
            }
            using var bc = new SqlBulkCopy(c, SqlBulkCopyOptions.CheckConstraints, tx) { DestinationTableName = "dbo.muestras", BatchSize = 10000, BulkCopyTimeout = 600 };
            foreach (DataColumn col in dt.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
            bc.WriteToServer(dt);
        }

        /* ---- Sincronización con el Gestor de Tags ---- */
        public (int nuevos, int actualizados, int fuera) GuardarTags(List<TagGestor> lista)
        {
            lock (wlock)
            {
                using var c = Open(); using var tx = c.BeginTransaction();
                var antes = c.Query<string>("SELECT tid FROM tags", transaction: tx).ToHashSet();
                var t = Ahora();
                foreach (var x in lista)
                    c.Execute(@"UPDATE tags SET tag=@Tag, nombre_propuesto=@NombrePropuesto, central=@Central, descripcion=@Descripcion, unidad=@Unidad,
                        min_eu=@MinEu, max_eu=@MaxEu, estado_gestor=@Estado, baja=@Baja, en_alcance=1, sincronizado=@t, unidad_gen=@Ug WHERE tid=@Id;
                        INSERT INTO tags (tid, tag, nombre_propuesto, central, descripcion, unidad, min_eu, max_eu, estado_gestor, baja, en_alcance, sincronizado, unidad_gen)
                        SELECT @Id,@Tag,@NombrePropuesto,@Central,@Descripcion,@Unidad,@MinEu,@MaxEu,@Estado,@Baja,1,@t,@Ug WHERE NOT EXISTS (SELECT 1 FROM tags WHERE tid=@Id)",
                        new { x.Id, x.Tag, x.NombrePropuesto, x.Central, x.Descripcion, x.Unidad, MinEu = Num(x.MinEU), MaxEu = Num(x.MaxEU), x.Estado, Baja = x.Baja ? 1 : 0, t, Ug = string.IsNullOrWhiteSpace(x.UnidadGeneradora) ? null : x.UnidadGeneradora.Trim().ToUpperInvariant() }, tx);
                var ids = lista.Select(x => x.Id).ToHashSet();
                var fuera = antes.Where(a => !ids.Contains(a)).ToList();
                foreach (var f in fuera) c.Execute("UPDATE tags SET en_alcance=0, sincronizado=@t WHERE tid=@f", new { f, t }, tx);
                tx.Commit();
                return (ids.Count(i => !antes.Contains(i)), ids.Count(i => antes.Contains(i)), fuera.Count);
            }
            static double? Num(string? s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : null;
        }

        /* Respaldo: gestorct_*.json.gz (portátil, todas las tablas). Devuelve null si ya existe uno de este mismo minuto. */
        public string? Respaldar(string dir) => Traspaso.Respaldar(cs, dir);
    }

    public sealed class TagGestor
    {
        public string Id { get; set; } = ""; public string Tag { get; set; } = ""; public string? NombrePropuesto { get; set; } public string? Central { get; set; }
        public string? Descripcion { get; set; } public string? Unidad { get; set; } public string? MinEU { get; set; } public string? MaxEU { get; set; }
        public string? Estado { get; set; } public bool Baja { get; set; }
        public string? UnidadGeneradora { get; set; }   // U1, U2 o COM (clasificación de TRAZA); null si el tag no está clasificado
    }
    public sealed class RespuestaGestor { public int Version { get; set; } public int Total { get; set; } public List<TagGestor> Tags { get; set; } = new(); }

    /* Copia los tags de temperatura del Gestor de Tags al iniciar y cada N minutos. Si el Gestor no responde, se trabaja con la última copia. */
    public sealed class SincroTags(Db db, Config cfg, IHttpClientFactory http, ILogger<SincroTags> log) : BackgroundService
    {
        public sealed record EstadoSincro(bool Ok, string? Ultima, string? UltimaOk, string Mensaje, int Tags);
        public EstadoSincro Estado { get; private set; } = new(false, null, null, "Todavía no se sincronizó.", 0);
        readonly SemaphoreSlim una = new(1, 1);
        public async Task Sincronizar()
        {
            await una.WaitAsync();
            try
            {
                var url = cfg.GestorTags.Url.TrimEnd('/') + "/api/v1/tags?incluirBajas=true&unidad=" + Uri.EscapeDataString(cfg.GestorTags.Unidad);
                var r = await http.CreateClient("gestor").GetFromJsonAsync<RespuestaGestor>(url, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (r == null || r.Version != 1) throw new InvalidOperationException("Respuesta inesperada del Gestor de Tags.");
                var (n, a, f) = db.GuardarTags(r.Tags);
                Estado = new(true, Db.Ahora(), Db.Ahora(), $"{r.Tags.Count} tags ({n} nuevos, {a} actualizados, {f} fuera de alcance).", r.Tags.Count);
                log.LogInformation("Sincronización con el Gestor de Tags: {m}", Estado.Mensaje);
            }
            catch (Exception e)
            {
                Estado = Estado with { Ok = false, Ultima = Db.Ahora(), Mensaje = "No se pudo leer el Gestor de Tags: " + e.Message };
                log.LogWarning("Sincronización con el Gestor de Tags falló: {m}", e.Message);
            }
            finally { una.Release(); }
        }
        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                await Sincronizar();
                try { await Task.Delay(TimeSpan.FromMinutes(Math.Max(5, cfg.GestorTags.SincronizarCadaMin)), ct); } catch (OperationCanceledException) { }
            }
        }
    }

    /* Respaldo automático cuando el último tiene 24 h o más (hora real del archivo); conserva los N más recientes.
       Se revisa al iniciar y cada 30 min. Antes se esperaban 24 h con Task.Delay, que no cuenta el tiempo en reposo de la PC:
       con la PC dormida de noche no hubo respaldos del 20 al 24-11-2026 (mismo arreglo que el Gestor de Tags el 23-11-2026). */
    public sealed class Respaldos(Db db, string dir, int keep, ILogger<Respaldos> log) : BackgroundService
    {
        static readonly TimeSpan Cada = TimeSpan.FromHours(24), Revisar = TimeSpan.FromMinutes(30);
        IEnumerable<FileInfo> Archivos() => new DirectoryInfo(dir).GetFiles("gestorct_*.json.gz");   // respaldo portátil
        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            var primero = true;
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    Directory.CreateDirectory(dir);
                    var ahora = DateTime.UtcNow;
                    // Un archivo con fecha futura (reloj adelantado) no cuenta: si contara, no se respaldaría hasta esa fecha.
                    var ultimo = Archivos().Select(x => x.LastWriteTimeUtc).Where(t => t <= ahora.AddHours(1)).Select(t => (DateTime?)t).Max();
                    var edad = ultimo is null ? (TimeSpan?)null : ahora - ultimo.Value;
                    if (edad is null || edad >= Cada)
                    {
                        var f = db.Respaldar(dir);
                        if (f != null) log.LogInformation("Respaldo creado: {f}", f);
                        foreach (var old in Archivos().OrderByDescending(x => x.Name).Skip(Math.Max(1, keep))) old.Delete();
                    }
                    else if (primero)
                        log.LogInformation("Último respaldo hace {h:0.0} h; el próximo se hace cuando pasen 24 h (se revisa cada 30 min).", Math.Max(0, edad.Value.TotalHours));
                }
                catch (Exception e) { log.LogError(e, "No se pudo crear el respaldo"); }
                primero = false;
                try { await Task.Delay(Revisar, ct); } catch (OperationCanceledException) { }
            }
        }
    }
}
