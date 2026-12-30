// Gestor de Tags · servidor interno (reemplaza los servicios de claude.ai: base de datos, usuario y avisos en tiempo real).
// - Base de datos propia en SQL Server (Gestor:ConexionSql). La base propia nunca está en HISTORIAN03. El archivo SQLite original
//   se pasó a SQL Server el 23-11-2026 y desde el 14-12-2026 TRAZA ya no lo soporta.
// - Etapa 2: catálogo vivo. Lee la configuración de HISTORIAN03 una vez al día, SOLO con SELECT
//   y siempre a través del gobernador (Historian.cs). Página /catalogo para administradores.
// - Etapa 3: salud de los datos (Salud.cs). Lee Live por lotes una vez por noche (aprobado el 23-11-2026), con excepciones por tag.
// - Etapa 4: gráficas (Graficas.cs, /graficas). Historia a demanda ≤ 8 tags y ≤ 24 h con caché; tiempo real: una consulta a Live cada 5 s compartida.
// - Etapa 5: seguimiento de hasta 100 tags (Seguimiento.cs): copia diaria por minuto, 1 año; cola de rangos largos.
// - Etapa 6: exportar CSV/PNG, vistas guardadas, rutas nuevas de la API v1 y soporte de servicio de Windows (publicar.ps1).
// - Usuario: cuenta de Windows (Negotiate/NTLM/Kerberos). En modo "Desarrollo" un usuario fijo, solo desde esta PC.
// - La página es el mismo HTML del reporte; al entregarla se le agrega /claude-local.js, que imita window.claude.use().
using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Channels;
using Microsoft.AspNetCore.Authentication.Negotiate;

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration.GetSection("Gestor").Get<Config>() ?? new Config();
var root = builder.Environment.ContentRootPath;
string Abs(string p) => Path.GetFullPath(Path.IsPathRooted(p) ? p : Path.Combine(root, p));

AlmacenSqlServer AbrirAlmacen() => new AlmacenSqlServer(cfg.ConexionSql);
// Etapa 2: lectura de HISTORIAN03. Todo pasa por el gobernador.
var hcfg = builder.Configuration.GetSection("Gestor:Historian").Get<HistorianCfg>() ?? new HistorianCfg();

/* ---- Comandos (no levantan la web) ----
   importar <carpeta> [--reemplazar]                      carpeta exportada de claude.ai → base configurada
   exportar <archivo.json[.gz]>                           respaldo portátil de la base configurada
   importar-respaldo <archivo> [--reemplazar]             carga un respaldo portátil en SQL Server (mudanza a otra instancia)
   revisar-catalogo [--simulacion <carpeta>]              una revisión de configuración de HISTORIAN03, ahora (o contra una foto simulada)
   exportar-foto <carpeta>                                guarda la foto de configuración de HISTORIAN03 como JSON (para simulaciones)
   revisar-salud [--simulacion <carpeta>]                 una revisión de salud de los datos (Live), ahora
   exportar-vivo <carpeta>                                guarda Live de todos los tags del catálogo (por lotes) como JSON (calibración y simulaciones) */
/* copiar-seguimiento                                    copia de la lista de seguimiento, ahora (días que falten)
   procesar-cola                                         procesa los pedidos de rangos largos, ahora */
/* probar-m365 [correo]                                  comprueba la conexión con SharePoint y el buzón de TRAZA (Microsoft Graph) */
if (args.Length > 0 && args[0] == "probar-m365") { Environment.ExitCode = await Microsoft365.Probar(builder.Configuration, args.ElementAtOrDefault(1)); return; }
/* revisar-servidor [--en-marcha]                        dice si este equipo tiene todo lo que TRAZA necesita (no cambia nada) */
if (args.Length > 0 && args[0] == "revisar-servidor") { Environment.ExitCode = await RevisionServidor.Ejecutar(builder.Configuration, builder.Environment.EnvironmentName, Abs, hcfg, args.Contains("--en-marcha")); return; }
/* TRAZA T6: comandos del módulo Verificaciones (ct-exportar, ct-importar-respaldo). */
if (GestorCT.ModuloCalibraciones.EsComando(args)) { GestorCT.ModuloCalibraciones.Comando(args, builder.Configuration); return; }
if (GestorCP.ModuloPresion.EsComando(args)) { GestorCP.ModuloPresion.Comando(args, builder.Configuration); return; }   // cp-exportar, cp-importar-respaldo
if (args.Length > 0 && args[0] is "importar" or "exportar" or "importar-respaldo" or "revisar-catalogo" or "exportar-foto" or "revisar-salud" or "exportar-vivo"
    or "copiar-seguimiento" or "procesar-cola")
{
    string? Arg(string nombre) { var i = Array.IndexOf(args, nombre); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
    var reemplazar = args.Contains("--reemplazar");
    try
    {
        switch (args[0])
        {
            case "revisar-catalogo":
                {
                    if (Arg("--simulacion") is { } sim) hcfg.Simulacion = sim;
                    var st = new AlmacenSqlServer(cfg.ConexionSql); var datos = new CatalogoDatos(st.Conexion);
                    var gob = new Gobernador(hcfg, root) { Bitacora = datos.RegistrarConsulta };
                    Console.WriteLine($"Base {st.Descripcion} · Historian: {gob.Origen}");
                    var r = await new RevisionCatalogo(st.Conexion, gob, null).Ejecutar("comando revisar-catalogo", CancellationToken.None);
                    Console.WriteLine($"Corrida {r.Corrida}{(r.LineaBase ? " (línea base)" : "")}: {RevisionCatalogo.Texto(r.Resumen, r.LineaBase)}");
                    foreach (var a in r.Alertas) Console.WriteLine("  alerta: " + a);
                    break;
                }
            case "revisar-salud":
                {
                    if (Arg("--simulacion") is { } sim) hcfg.Simulacion = sim;
                    var st = new AlmacenSqlServer(cfg.ConexionSql); var datos = new CatalogoDatos(st.Conexion);
                    var gob = new Gobernador(hcfg, root) { Bitacora = datos.RegistrarConsulta };
                    Console.WriteLine($"Base {st.Descripcion} · Historian: {gob.Origen}");
                    var r = await new RevisionSalud(st.Conexion, gob, hcfg).Ejecutar("comando revisar-salud", CancellationToken.None);
                    Console.WriteLine($"Corrida {r.Corrida}: {RevisionSalud.Texto(r.Resumen)}");
                    foreach (var a in r.Alertas) Console.WriteLine("  alerta: " + a);
                    break;
                }
            case "copiar-seguimiento" or "procesar-cola":
                {
                    var st = new AlmacenSqlServer(cfg.ConexionSql); var datos = new CatalogoDatos(st.Conexion);
                    var gob = new Gobernador(hcfg, root) { Bitacora = r => { datos.RegistrarConsulta(r); Console.WriteLine($"  {r.Plantilla} · {r.Detalle}: {r.Resultado}, {r.Filas} filas, {r.DuracionMs} ms {r.Error}"); } };
                    var seg = new Seguimiento(st.Conexion, gob, new ServicioSeries(st.Conexion, gob));
                    Console.WriteLine(args[0] == "copiar-seguimiento" ? await seg.Copiar("comando copiar-seguimiento", CancellationToken.None) : await seg.ProcesarCola(CancellationToken.None));
                    break;
                }
            case "exportar-vivo":
                {
                    if (args.Length < 2) { Console.WriteLine("Uso: exportar-vivo <carpeta>"); return; }
                    var dir = Path.GetFullPath(args[1]); Directory.CreateDirectory(dir);
                    var st = new AlmacenSqlServer(cfg.ConexionSql); var datos = new CatalogoDatos(st.Conexion);
                    var gob = new Gobernador(hcfg, root) { Bitacora = r => { datos.RegistrarConsulta(r); Console.WriteLine($"  {r.Plantilla} {r.Detalle}: {r.Resultado}, {r.Filas} filas, {r.DuracionMs} ms {r.Error}"); } };
                    var rs = new RevisionSalud(st.Conexion, gob, hcfg);
                    var lotes = RevisionSalud.Agrupar(rs.LeerTags());
                    Console.WriteLine($"Live de {gob.Origen}: {lotes.Sum(l => l.Tags.Count)} tags en {lotes.Count} lotes → {dir}");
                    var (vivo, cal, opc, truncados) = await rs.Leer(lotes, "comando exportar-vivo", "calibración", CancellationToken.None);
                    var opciones = new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
                    File.WriteAllText(Path.Combine(dir, "vivo.json"), JsonSerializer.Serialize(vivo.Values, opciones));
                    File.WriteAllText(Path.Combine(dir, "calidades.json"), JsonSerializer.Serialize(cal.Select(x => new { codigo = x.Key.ToString(), texto = x.Value }), opciones));
                    File.WriteAllText(Path.Combine(dir, "calidades_opc.json"), JsonSerializer.Serialize(opc.Select(x => new { codigo = x.Key.ToString(), texto = x.Value }), opciones));
                    Console.WriteLine($"{vivo.Count} tags en Live; lotes al tope de 600 filas: {truncados}");
                    break;
                }
            case "exportar-foto":
                {
                    if (args.Length < 2) { Console.WriteLine("Uso: exportar-foto <carpeta>"); return; }
                    var dir = Path.GetFullPath(args[1]); Directory.CreateDirectory(dir);
                    var datos = new CatalogoDatos(new AlmacenSqlServer(cfg.ConexionSql).Conexion);
                    var gob = new Gobernador(hcfg, root) { Bitacora = r => { datos.RegistrarConsulta(r); Console.WriteLine($"  {r.Plantilla}: {r.Resultado}, {r.Filas} filas, {r.DuracionMs} ms {r.Error}"); } };
                    Console.WriteLine($"Foto de {gob.Origen} → {dir}");
                    foreach (var p in Plantillas.Foto.Append("historia_tags"))
                    {
                        Gobernador.GuardarSimulacion(await gob.Consultar(p, "comando exportar-foto"), Path.Combine(dir, p + ".json"));
                        await Task.Delay(1000);
                    }
                    break;
                }
            case "importar":
                {
                    if (args.Length < 2) { Console.WriteLine("Uso: importar <carpeta> [--reemplazar]"); return; }
                    var st = AbrirAlmacen();
                    var n = st.Import(Path.GetFullPath(args[1]), reemplazar);
                    Console.WriteLine($"Importados {n} documentos en {st.Descripcion}");
                    break;
                }
            case "exportar":
                {
                    if (args.Length < 2) { Console.WriteLine("Uso: exportar <archivo.json[.gz]>"); return; }
                    var st = AbrirAlmacen(); var c = st.Leer(); var f = Path.GetFullPath(args[1]);
                    Respaldo.Escribir(c, f, "SqlServer");
                    Console.WriteLine($"Exportado de {st.Descripcion}: {c.Resumen()} → {f}");
                    break;
                }
            case "importar-respaldo":
                {
                    if (args.Length < 2) { Console.WriteLine("Uso: importar-respaldo <archivo> [--reemplazar]"); return; }
                    var c = Respaldo.Leer(Path.GetFullPath(args[1]));
                    var st = new AlmacenSqlServer(cfg.ConexionSql);
                    st.Cargar(c, reemplazar);
                    Console.WriteLine($"Cargado en {st.Descripcion}: {c.Resumen()}");
                    var ok = Verificacion.Comparar(c, st.Leer(), Respaldo.Volcado(c.Docs.Select(d => (d.Col, d.Id, d.Data))), st.DumpJson(), null, null);
                    if (!ok) Environment.ExitCode = 1;
                    break;
                }
        }
    }
    catch (Exception e) { Console.WriteLine("Error: " + e.Message); Environment.ExitCode = 1; }
    return;
}

// Etapa 6: si se registra como servicio de Windows (sc.exe create), corre como tal; en consola o IIS no cambia nada.
builder.Host.UseWindowsService(o => o.ServiceName = "TRAZA");
// Instalado como servicio sin indicar el entorno leería los valores de desarrollo: mejor no arrancar que trabajar sobre las bases de prueba.
if (Microsoft.Extensions.Hosting.WindowsServices.WindowsServiceHelpers.IsWindowsService() && RevisionServidor.BasesDePrueba(builder.Configuration))
    throw new InvalidOperationException("TRAZA como servicio apunta a las bases de prueba. Defina ASPNETCORE_ENVIRONMENT=Produccion para el servicio.");
var store = AbrirAlmacen();

var dev = string.Equals(cfg.Autenticacion, "Desarrollo", StringComparison.OrdinalIgnoreCase);
if (!dev)
{
    builder.Services.AddAuthentication(NegotiateDefaults.AuthenticationScheme).AddNegotiate();
    builder.Services.AddAuthorization(o => o.FallbackPolicy = o.DefaultPolicy);
}
builder.Services.AddSingleton<IAlmacen>(store);
builder.Services.AddSingleton<Hub>();
// Lista central de usuarios y perfiles (Nucleo/Acceso.cs).
var acceso = new Acceso(store.Conexion, cfg.Owners, builder.Configuration.GetSection("Acceso").Get<AccesoCfg>() ?? new AccesoCfg());
GestorCT.ModuloCalibraciones.Registrar(builder, Abs, dev);   // TRAZA T6: servicios del módulo Verificaciones (Gestor CT)
GestorCP.ModuloPresion.Registrar(builder, dev);                // Gestor CP (/cp): verificaciones de presión, base propia GestorCP
// Documentos de la ronda (15-12-2026, Nucleo\DocumentosRonda.cs): un solo informe general con temperatura y presión, la carpeta de la
// ronda en SharePoint (también automática al aprobar) y en el servidor (TRAZA_datos\documentos_rondas), el .zip y el correo.
{
    var ctSec = builder.Configuration.GetSection("GestorCT");
    var m365 = Microsoft365.Crear(builder.Configuration);   // correo y SharePoint por Microsoft Graph: apagado salvo configuración (servidor)
    var dirReportes = Abs(ctSec["Reportes"] is { Length: > 0 } repCt ? repCt : "datos/reportes");
    var dirDocs = builder.Configuration["Documentos:Carpeta"] is { Length: > 0 } dirDocsCfg ? Abs(dirDocsCfg) : Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(dirReportes)!)!, "documentos_rondas");
    builder.Services.AddSingleton(sp => new DocumentosRonda(sp.GetRequiredService<GestorCT.Pdf>(), dirDocs, ctSec["SharePointCarpeta"], ctSec["SharePointUrl"], m365, sp.GetRequiredService<ILogger<DocumentosRonda>>()));
    builder.Services.AddHostedService(sp => sp.GetRequiredService<DocumentosRonda>());
}
builder.Services.AddHostedService(sp => new Respaldos(store, Abs(cfg.Respaldos), cfg.RespaldosConservar, sp.GetRequiredService<ILogger<Respaldos>>()));

// Etapa 2: catálogo vivo. El gobernador es el único que habla con HISTORIAN03.
var catDatos = new CatalogoDatos(store.Conexion);
var gobernador = new Gobernador(hcfg, root) { Bitacora = catDatos.RegistrarConsulta };
var revision = new RevisionCatalogo(store.Conexion, gobernador, null);
var revSalud = new RevisionSalud(store.Conexion, gobernador, hcfg);   // etapa 3
var series = new ServicioSeries(store.Conexion, gobernador);          // etapa 4
var seguimiento = new Seguimiento(store.Conexion, gobernador, series);  // etapa 5
builder.Services.AddHostedService(sp => new TareasCatalogo(revision, revSalud, series, seguimiento, gobernador, hcfg, sp.GetRequiredService<ILogger<TareasCatalogo>>()));
builder.Services.AddSingleton(sp => new LectorVivo(gobernador, hcfg, catDatos.RegistrarConsulta, sp.GetRequiredService<ILogger<LectorVivo>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<LectorVivo>());
// Medición de carga y salud de HISTORIAN03 (26-11-2026): sondeo de los tags de sistema una vez por minuto.
builder.Services.AddSingleton(sp => new SaludHistorian(store.Conexion, gobernador, hcfg, catDatos.RegistrarConsulta, sp.GetRequiredService<ILogger<SaludHistorian>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<SaludHistorian>());
// Piloto de réplica casi en tiempo real (26-11-2026, docs\DISENO_PILOTO_REPLICA_CUBU.md). Apagada salvo «Replica:Activo = true».
var rcfg = builder.Configuration.GetSection("Replica").Get<ReplicaCfg>() ?? new ReplicaCfg();
builder.Services.AddSingleton(sp => new Replica(store.Conexion, gobernador, hcfg, rcfg, catDatos.RegistrarConsulta, sp.GetRequiredService<ILogger<Replica>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Replica>());

// Trazabilidad (21-12-2026, Nucleo\Trazabilidad.cs): registro de quién hizo qué. Un solo punto para todo TRAZA.
builder.Services.AddSingleton(sp => new Trazabilidad(store.Conexion, builder.Configuration["GestorCT:ConexionSql"], builder.Configuration["GestorCP:ConexionSql"],
    Abs(builder.Configuration["Trazabilidad:Carpeta"] is { Length: > 0 } dirTraz ? dirTraz : "datos/trazabilidad"),
    builder.Configuration["Trazabilidad:Copia"] is { Length: > 0 } copTraz ? Abs(copTraz) : Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(Abs(cfg.Respaldos).TrimEnd('/', '\\'))!)!, "trazabilidad"),   // en producción: TRAZA_datos\trazabilidad
    typeof(Users).Assembly.GetName().Version?.ToString(3) ?? "1.0.0", sp.GetRequiredService<ILogger<Trazabilidad>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Trazabilidad>());

var app = builder.Build();
var trazabilidad = app.Services.GetRequiredService<Trazabilidad>();
var hub = app.Services.GetRequiredService<Hub>();
var users = new Users(cfg, store);
var J = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
// T6: el JSON de la aplicación pasó a snake_case (módulo Verificaciones). Las respuestas propias de TRAZA con nombres compuestos usan
// JW, que es el formato web que tenían antes (camelCase, sin escapar tildes), para que respondan exactamente igual.
var JW = new JsonSerializerOptions(JsonSerializerDefaults.Web) { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
var Version = typeof(Users).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";

if (!dev) { app.UseAuthentication(); app.UseAuthorization(); }

/* ---- Identidad de cada pedido ---- */
app.Use(async (ctx, next) =>
{
    string? cuenta;
    if (dev)
    {
        // Modo desarrollo: solo desde esta misma PC. ?usuario=xxx permite probar como otra persona.
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip == null || !IPAddress.IsLoopback(ip)) { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsync("Modo desarrollo: solo desde esta PC."); return; }
        var q = ctx.Request.Query["usuario"].ToString();
        if (!string.IsNullOrWhiteSpace(q)) ctx.Response.Cookies.Append("gestor_dev_user", q, new CookieOptions { HttpOnly = true, SameSite = SameSiteMode.Strict });
        cuenta = !string.IsNullOrWhiteSpace(q) ? q : ctx.Request.Cookies["gestor_dev_user"] ?? cfg.UsuarioDesarrollo;
    }
    else
    {
        if (ctx.User.Identity?.IsAuthenticated != true) { await next(); return; }   // la política de autorización responde 401/Negotiate
        // /ct (Verificaciones) tiene su propio grupo y sus roles: los técnicos entran ahí desde la Estación aunque no sean de TRAZA.
        if (!string.IsNullOrWhiteSpace(cfg.GrupoPermitido) && !ctx.User.IsInRole(cfg.GrupoPermitido) && !ctx.Request.Path.StartsWithSegments(GestorCT.ModuloCalibraciones.Prefijo)
            && !ctx.Request.Path.StartsWithSegments(GestorCP.ModuloPresion.Prefijo))
        { await trazabilidad.SinGrupo(ctx, users.Get(ctx.User.Identity!.Name ?? "")); ctx.Response.StatusCode = 403; await ctx.Response.WriteAsync("Su cuenta no pertenece al grupo autorizado para TRAZA."); return; }
        cuenta = ctx.User.Identity!.Name;
    }
    var usuario = users.Get(cuenta ?? "");
    ctx.Items["u"] = usuario;
    // Perfil de la persona según la lista central (y el grupo de AD, si está configurado). Lo usan el portal, el Taller y Calibraciones.
    ctx.Items["perfil"] = acceso.De(dev ? null : ctx.User, usuario.Cuenta, usuario.Nombre, usuario.Correo);
    await next();
});
app.Use((ctx, next) => trazabilidad.Pedido(ctx, next));
app.Lifetime.ApplicationStarted.Register(() => trazabilidad.RevisarRutas(app.Services.GetRequiredService<EndpointDataSource>().Endpoints));

// TRAZA T6: módulo Verificaciones (el servidor del Gestor CT) bajo /ct, con su propia base. Desde el 25-11-2026 su rol sale de la
// lista central: owner, admin (administrador), tecnico o sin_acceso (cualquier otra cuenta).
GestorCT.ModuloCalibraciones.RolCentral = ctx => ctx.Items["perfil"] is Perfil p ? GestorCT.ModuloCalibraciones.RolDeNivel(p.Nivel, p.Owner) : null;
acceso.AlCambiar = (c, n, e, nivel) => GestorCT.ModuloCalibraciones.Sincronizar(c, n, e, GestorCT.ModuloCalibraciones.RolDeNivel(nivel, false));
GestorCT.ModuloCalibraciones.Mapear(app);
// Gestor CP (/cp, verificaciones de presión): mismos roles que Verificaciones, desde la lista central.
GestorCP.ModuloPresion.RolCentral = ctx => ctx.Items["perfil"] is Perfil p ? GestorCT.ModuloCalibraciones.RolDeNivel(p.Nivel, p.Owner) : null;
GestorCP.ModuloPresion.Mapear(app);
// Etiquetadora: desde el 28-12-2026 vive solo en la Estación (TrazaEstacion\Portal\Etiquetadora). TRAZA ya no la tiene.
// «Buscar tags nuevos en el Historian» (11-12-2026): lee HISTORIAN03 y copia enseguida a CP y CT. Toda revisión que termina bien también copia.
var actualizacion = new ActualizacionTags(revision, gobernador, hcfg, store.Conexion) { Log = app.Logger };
if (app.Services.GetService<GestorCP.ModuloPresion.SincroTags>() is { } scp)
    actualizacion.Copias.Add(("Gestor CP (presión)", async () => { await scp.Sincronizar(); var (n, f) = scp.TomarCambios(); return (scp.Estado.Ok, scp.Estado.Mensaje, n, f); }));
if (app.Services.GetService<GestorCT.SincroTags>() is { } sct)
    actualizacion.Copias.Add(("Verificaciones (temperatura)", async () => { await sct.Sincronizar(); var (n, f) = sct.TomarCambios(); return (sct.Estado.Ok, sct.Estado.Mensaje, n, f); }));
revision.AlTerminarOk = actualizacion.AlTerminarRevision;
GestorCP.ModuloPresion.BuscarNuevos = (por, ct) => actualizacion.Pedir(por, ct);
GestorCP.ModuloPresion.EstadoBuscarNuevos = () => actualizacion.Actual;
// Indicador de HISTORIAN03 en la cabecera (16-12-2026): conexión (se comprueba cada minuto), última lectura, tags nuevos y «Sincronizar ahora»
// (lee HISTORIAN03 —máx. una vez por minuto—, detecta tags nuevos y copia a temperatura y presión; la Estación lo pide por /cp).
_ = Task.Run(() => actualizacion.Vigilar(app.Lifetime.ApplicationStopping));
// Novedades de la sincronización (30-12-2026): modal con lo que cambió en cada lectura (ver Novedades.cs). «novedades» en el estado:
// la última lectura con cambios (la Estación recuerda en el navegador cuál mostró) y, en TRAZA, hasta cuál vio esta persona y cuántas faltan.
var novedades = new NovedadesSincro(store.Conexion);
object EstadoHistorian(string? cuenta = null)
{
    var (con, comp, pausa) = actualizacion.Conexion();
    var desc = store.TagsApi(null).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Descripcion);
    var nuevos = actualizacion.Recientes(14).Select(x => new { tid = x.Tid, nombre = x.Nombre, central = x.Central, unidad = x.Unidad,
        descripcion = desc.GetValueOrDefault(x.Tid), asignado = x.Asignado.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'") }).ToList();
    object? nov = null;
    try
    {
        var vista = cuenta == null ? (int?)null : novedades.Vista(cuenta);
        nov = new { ultima_lectura = novedades.UltimaLectura(), ultima_con_cambios = novedades.UltimaConCambios(), vista, pendientes = vista is int v ? novedades.Pendientes(v) : (int?)null };
    }
    catch (Exception e) { app.Logger.LogWarning("Novedades de la sincronización: {m}", e.Message); }
    return new { conexion = con, comprobado = comp, pausa_hasta = pausa, ultima_lectura = actualizacion.Actual.UltimaLectura, sincronizacion = actualizacion.Actual, nuevos, novedades = nov };
}
GestorCP.ModuloPresion.EstadoHistorian = () => EstadoHistorian();
GestorCP.ModuloPresion.NovedadesHistorian = (desde, hasta) => novedades.Leer(desde, hasta);
app.MapGet("/api/historian/estado", (HttpContext ctx) => Results.Json(EstadoHistorian(P(ctx).Tecnico ? P(ctx).Cuenta : null)));
app.MapPost("/api/historian/sincronizar", async (HttpContext ctx) =>
{
    if (NoTecnico(ctx) is { } no) return no;
    var error = await actualizacion.Pedir($"{P(ctx).Cuenta} desde la cabecera de TRAZA", ctx.RequestAborted);
    return error != null ? Results.Json(new { code = "historian", message = error }, statusCode: 409) : Results.Json(EstadoHistorian(P(ctx).Cuenta));
});
// Lo que cambió en las lecturas con id > desde (o solo en la lectura «corrida»). Técnicos y administradores.
app.MapGet("/api/historian/novedades", (HttpContext ctx, int? desde, int? corrida) =>
    NoTecnico(ctx) ?? Results.Json(corrida is int c ? novedades.Leer(c - 1, c) : novedades.Leer(desde ?? novedades.Vista(P(ctx).Cuenta), null)));
// «Entendido» en el modal: esta persona ya vio hasta la lectura «hasta».
app.MapPost("/api/historian/novedades/vista", async (HttpContext ctx) =>
{
    if (NoTecnico(ctx) is { } no) return no;
    var b = await Cuerpo(ctx);
    var hasta = (b?["hasta"] as JsonValue)?.TryGetValue<int>(out var h) == true ? h : 0;
    if (hasta <= 0) return Err(400, "invalid_argument", "Falta «hasta» (la última lectura vista).");
    novedades.Marcar(P(ctx).Cuenta, Math.Min(hasta, novedades.UltimaLectura()));
    return Results.NoContent();
});
// Rondas compartidas (fase 1b, 06-12-2026): el calendario de paros vive en la base de TRAZA (gestion.ronda). La primera vez se importan las
// rondas que ya tenía Verificaciones (mismos ids); después CT y CP guardan solo una copia y la ronda_id de cada prueba.
var rondas = new RondasCentrales(store.Conexion,
    () => store.TagsApi(null).GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Central), app.Logger);
try
{
    var imp = GestorCT.ModuloCalibraciones.RondasParaImportar();
    app.Logger.LogInformation("Rondas: {m}", rondas.Importar("GestorCT", imp.rondas, imp.tags));
    GestorCT.ModuloCalibraciones.ConectarRondas(rondas);
}
catch (Exception e) { app.Logger.LogError(e, "Rondas: Verificaciones no quedó conectado al calendario central."); }
try { GestorCP.ModuloPresion.ConectarRondas(rondas); }
catch (Exception e) { app.Logger.LogError(e, "Rondas: Gestor CP no quedó conectado al calendario central."); }
if (app.Services.GetService<DocumentosRonda>() is { } documentosRonda) { documentosRonda.Rondas = rondas; rondas.AlCambiar += documentosRonda.Avisar; }

Usuario U(HttpContext c) => (Usuario)c.Items["u"]!;
Perfil P(HttpContext c) => (Perfil)c.Items["perfil"]!;
IResult Err(int status, string code, string msg) => Results.Json(new { code, message = msg }, statusCode: status);

/* ---- Página y adaptador ---- */
string? pageCache = null; DateTime pageTime = default;
// TRAZA T0: la página actual se entrega en "/" (igual que antes) y en "/taller", la dirección propia del Taller de nombres.
// En T1 "/" pasa a ser el cascarón de TRAZA, y en T5 el Taller queda solo con lo suyo.
// TRAZA T1: "/" es el cascarón del portal (web/app). Desde el 25-11-2026 entra cualquier cuenta del dominio y ve las áreas de su perfil:
// administrador, todo; técnico, Verificaciones y el Taller; cualquier otra cuenta, el Taller.
app.MapGet("/", (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.File(Path.Combine(AppContext.BaseDirectory, "web", "app", "index.html"), "text/html; charset=utf-8");
});
// Archivos del cascarón (CSS, JS, imágenes). Solo nombres simples dentro de web/app.
var tiposApp = new Dictionary<string, string> { [".js"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8", [".svg"] = "image/svg+xml", [".png"] = "image/png", [".woff2"] = "font/woff2" };
app.MapGet("/app/{**ruta}", (HttpContext ctx, string ruta) =>
{
    if (!Regex.IsMatch(ruta, @"^[a-z0-9_\-]+(/[a-z0-9_\-]+)*\.(js|css|svg|png|woff2)$")) return Results.NotFound();
    var f = Path.Combine(AppContext.BaseDirectory, "web", "app", ruta.Replace('/', Path.DirectorySeparatorChar));
    if (!File.Exists(f)) return Results.NotFound();
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.File(f, tiposApp[Path.GetExtension(f)]);
});
app.MapGet("/taller", (HttpContext ctx) => PaginaTaller(ctx));
IResult PaginaTaller(HttpContext ctx)
{
    var file = Abs(cfg.Pagina);
    if (!File.Exists(file)) return Results.Text("No se encuentra la página: " + file, statusCode: 500);
    var t = File.GetLastWriteTimeUtc(file);
    if (pageCache == null || t != pageTime)
    {
        var html = File.ReadAllText(file, Encoding.UTF8);
        var i = html.IndexOf("<head>", StringComparison.OrdinalIgnoreCase);
        var tag = "<script src=\"/claude-local.js\"></script>";
        html = i >= 0 ? html.Insert(i + 6, tag) : tag + html;
        // TRAZA T2: el Taller ya no lleva dentro las pestañas «Catálogo vivo» y «Gráficas» (web/pestanas.html e integracion.js
        // se retiraron): todo eso vive en el portal.
        // TRAZA T5: web/taller.js, justo después de </main> y antes del código de la página, deja el Taller de nombres como
        // única pestaña principal y el resto como su documentación. El archivo de la página no se modifica.
        var finMain = html.LastIndexOf("</main>", StringComparison.OrdinalIgnoreCase);
        if (finMain > 0) html = html.Insert(finMain + 7, "<script src=\"/taller.js\"></script>");
        pageCache = html; pageTime = t;
    }
    ctx.Response.Headers.CacheControl = "no-cache";
    /* Solo en modo desarrollo: ?prueba=nombre agrega datos/pruebas/nombre.js para pruebas automáticas */
    var pr = ctx.Request.Query["prueba"].ToString();
    if (dev && Regex.IsMatch(pr, "^[a-z0-9_]{1,40}$") && File.Exists(Abs("datos/pruebas/" + pr + ".js")))
        return Results.Content(pageCache.Replace("<script src=\"/claude-local.js\"></script>", "<script src=\"/claude-local.js\"></script><script src=\"/prueba/" + pr + ".js\"></script>"), "text/html; charset=utf-8");
    return Results.Content(pageCache, "text/html; charset=utf-8");
}
if (dev) app.MapGet("/prueba/{n}.js", (string n) => Regex.IsMatch(n, "^[a-z0-9_]{1,40}$") && File.Exists(Abs("datos/pruebas/" + n + ".js")) ? Results.File(Abs("datos/pruebas/" + n + ".js"), "text/javascript; charset=utf-8") : Results.NotFound());
app.MapGet("/taller.js", (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.File(Path.Combine(AppContext.BaseDirectory, "web", "taller.js"), "text/javascript; charset=utf-8");
});
app.MapGet("/claude-local.js", (HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.File(Path.Combine(AppContext.BaseDirectory, "web", "claude-local.js"), "text/javascript; charset=utf-8");
});

/* ---- Usuario ---- */
app.MapGet("/api/yo", (HttpContext ctx) => { var u = U(ctx); return Results.Json(new { id = u.Uid, email = u.Correo, name = u.Nombre, isOwner = u.Owner, canEdit = true }, JW); });
app.MapPost("/api/perfiles", async (HttpContext ctx) =>
{
    var body = await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject;
    var ids = (body?["ids"] as JsonArray)?.Select(x => x?.GetValue<string>() ?? "").Where(x => x != "").Take(200).ToList() ?? new();
    var r = new Dictionary<string, object>();
    foreach (var id in ids) { var n = users.NameOf(id); if (n != null) r[id] = new { name = n }; }
    return Results.Json(r);
});

/* ---- Base de datos ---- */
/* Lista central (25-11-2026): el Taller reconoce a sus administradores por el documento p3_config/admins. Ese documento ya no se
   guarda: se arma con los administradores de la lista central (más quien hace el pedido, si es administrador por un grupo de AD). */
string? AdminsTaller(HttpContext ctx)
{
    var correos = acceso.CorreosAdministradores(cfg.DominioCorreo);
    if (P(ctx).Admin && !correos.Contains(U(ctx).Correo)) correos.Add(U(ctx).Correo);
    return JsonSerializer.Serialize(new { emails = correos.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToArray(), uids = Array.Empty<string>(), origen = "TRAZA: Administración › Usuarios y permisos" });
}
app.MapGet("/api/col", (HttpContext ctx, string path) =>
{
    var u = U(ctx); path = Paths.Me(path, u);
    if (!Paths.ValidCol(path)) return Err(400, "invalid_argument", "Ruta de colección no válida.");
    if (!Rules.CanRead(u, path)) return Err(403, "invalid_argument", "Sin permiso de lectura.");
    var (seq, docs) = store.List(path);
    var admins = path == "p3_config" ? AdminsTaller(ctx) : null;
    if (admins != null) docs = docs.Where(d => d.Id != "admins").Append(new DocRow("admins", seq, admins)).ToList();
    return Results.Content("{\"seq\":" + seq + ",\"docs\":[" + string.Join(",", docs.Select(d => "{\"id\":" + JsonSerializer.Serialize(d.Id) + ",\"seq\":" + d.Seq + ",\"data\":" + d.Data + "}")) + "]}", "application/json; charset=utf-8");
});
app.MapGet("/api/doc", (HttpContext ctx, string path, string id) =>
{
    var u = U(ctx); path = Paths.Me(path, u);
    if (!Paths.ValidCol(path) || !Paths.ValidId(id)) return Err(400, "invalid_argument", "Ruta no válida.");
    if (!Rules.CanRead(u, path)) return Err(403, "invalid_argument", "Sin permiso de lectura.");
    var (seq, d) = store.Get(path, id);
    if (path == "p3_config" && id == "admins" && AdminsTaller(ctx) is { } admins) d = new DocRow("admins", d?.Seq ?? seq, admins);
    return Results.Content(d == null ? "{\"exists\":false,\"seq\":" + seq + "}" : "{\"exists\":true,\"seq\":" + seq + ",\"docSeq\":" + d.Seq + ",\"data\":" + d.Data + "}", "application/json; charset=utf-8");
});
async Task<IResult> Write(HttpContext ctx, string path, string id, string op)
{
    var u = U(ctx); path = Paths.Me(path, u);
    if (!Paths.ValidCol(path) || !Paths.ValidId(id)) return Err(400, "invalid_argument", "Ruta no válida.");
    if (path == "p3_config" && id == "admins")
        return Err(409, "failed_precondition", "Los administradores se definen en TRAZA: Administración › Usuarios y permisos.");
    if (!Rules.CanWrite(u, path)) return Err(403, "invalid_argument", path.StartsWith("p3_config") ? "Solo el Owner puede modificar esta configuración." : "Sin permiso de escritura.");
    JsonObject? body = null;
    if (op != "delete")
    {
        if (ctx.Request.ContentLength > 1_000_000) return Err(413, "invalid_argument", "Documento demasiado grande (máx. 1 MB).");
        try { body = await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject; } catch { }
        if (body == null) return Err(400, "invalid_argument", "El documento debe ser un objeto JSON.");
    }
    var ev = await store.Write(path, id, op, body, u.Uid);
    if (ev == null) return op == "update" ? Err(404, "not_found", "El documento no existe.") : Results.NoContent();
    hub.Publish(path, ev.Value.json);
    return Results.Json(new { seq = ev.Value.seq });
}
app.MapPut("/api/doc", (HttpContext ctx, string path, string id) => Write(ctx, path, id, "set"));
app.MapPatch("/api/doc", (HttpContext ctx, string path, string id) => Write(ctx, path, id, "update"));
app.MapDelete("/api/doc", (HttpContext ctx, string path, string id) => Write(ctx, path, id, "delete"));

/* ---- Avisos en tiempo real (Server-Sent Events) ---- */
app.MapGet("/api/eventos", async (HttpContext ctx) =>
{
    var u = U(ctx);
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-cache";
    ctx.Response.Headers["X-Accel-Buffering"] = "no";
    var ch = Channel.CreateUnbounded<string>();
    var key = hub.Add(u, ch.Writer);
    try
    {
        await ctx.Response.WriteAsync(": conectado\n\n"); await ctx.Response.Body.FlushAsync();
        while (!ctx.RequestAborted.IsCancellationRequested)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            cts.CancelAfter(TimeSpan.FromSeconds(25));
            try { var msg = await ch.Reader.ReadAsync(cts.Token); await ctx.Response.WriteAsync("data: " + msg + "\n\n"); }
            catch (OperationCanceledException) when (!ctx.RequestAborted.IsCancellationRequested) { await ctx.Response.WriteAsync(": ping\n\n"); }
            await ctx.Response.Body.FlushAsync();
        }
    }
    catch (OperationCanceledException) { }
    catch (IOException) { }
    finally { hub.Remove(key); }
});

/* ---- Respaldo completo en JSON (solo Owner) ---- */
app.MapGet("/api/respaldo", (HttpContext ctx) =>
{
    var u = U(ctx); if (!u.Owner) return Err(403, "invalid_argument", "Solo el Owner.");
    var json = store.DumpJson();
    return Results.File(Encoding.UTF8.GetBytes(json), "application/json", $"gestor_respaldo_{DateTime.Now:yyyyMMdd_HHmm}.json");
});
app.MapGet("/salud", () => Results.Text("ok"));

/* ---- API de solo lectura para otras aplicaciones (p. ej. Gestor CT) ----
   Cada tag tiene un ID estable (TG-000123) que no cambia aunque cambie el nombre. Ver ids_tag en Store. */
// 11-12-2026: además de las fichas, los tags que solo están en el Historian (altas nuevas), para que lleguen a CP, CT y la Estación.
List<TagApi> TagsV1(string? tid) => store.TagsApi(tid).Concat(store.TagsSoloHistorian(tid)).ToList();
app.MapGet("/api/v1/tags", (string? central, string? unidad, string? q, bool? incluirBajas) =>
{
    var r = TagsV1(null).Where(t => (incluirBajas ?? false) || !t.Baja);
    if (!string.IsNullOrWhiteSpace(central)) r = r.Where(t => string.Equals(t.Central, central, StringComparison.OrdinalIgnoreCase));
    if (!string.IsNullOrWhiteSpace(unidad)) r = r.Where(t => string.Equals(t.Unidad, unidad.Trim(), StringComparison.OrdinalIgnoreCase));
    if (!string.IsNullOrWhiteSpace(q)) r = r.Where(t => (t.Tag + " " + t.NombrePropuesto + " " + t.Descripcion).Contains(q, StringComparison.OrdinalIgnoreCase));
    var lista = r.ToList();
    return Results.Json(new { version = 1, generado = DateTime.UtcNow.ToString("o"), total = lista.Count, tags = lista }, J);
});
app.MapGet("/api/v1/tags/{tid}", (string tid) =>
{
    var t = TagsV1(tid).FirstOrDefault();
    return t == null ? Err(404, "not_found", "No existe un tag con ese ID.") : Results.Json(t, J);
});
/* Calendario de rondas (paros de unidad): una ronda junta temperatura y presión. Solo lectura; se edita desde los módulos. */
app.MapGet("/api/v1/rondas", (string? central, bool? cerradas) =>
{
    var r = rondas.Lista(string.IsNullOrWhiteSpace(central) ? null : central.Trim()).Where(x => cerradas == true || (string?)x["estado"] != "cerrada").ToList();
    return Results.Json(new { version = 1, generado = DateTime.UtcNow.ToString("o"), total = r.Count, rondas = r }, J);
});
app.MapGet("/api/v1/rondas/{id:long}", (long id) =>
{
    var r = rondas.Una(id);
    if (r == null) return Err(404, "not_found", "No existe esa ronda.");
    r["avance"] = rondas.Avance(id);
    return Results.Json(r, J);
});
app.MapGet("/api/v1/rondas/{id:long}/cambios", (long id) => Results.Json(rondas.Cambios(id, 200), J));

/* ---- Calendario de rondas en el portal (área «Calendario de rondas»): técnicos y administradores lo ven; solo administradores lo cambian ---- */
var JR = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, PropertyNameCaseInsensitive = true };
IResult? NoTecnico(HttpContext ctx) => P(ctx).Tecnico ? null : Err(403, "permission_denied", "Solo técnicos y administradores.");
app.MapGet("/api/rondas", (HttpContext ctx, int? anio, string? central) =>
{
    if (NoTecnico(ctx) is { } no) return no;
    var a = anio ?? DateTime.Today.Year;
    var lista = rondas.Lista(string.IsNullOrWhiteSpace(central) ? null : central.Trim())
        .Where(r => string.CompareOrdinal((string)r["fin"]!, $"{a - 1}-12-01") >= 0 && string.CompareOrdinal((string)r["inicio"]!, $"{a + 1}-01-31") <= 0).ToList();
    var emitidas = rondas.UltimasEmisiones();   // Metrología: revisión vigente del informe general de cada ronda
    foreach (var r in lista) { r["avance"] = rondas.Avance((long)r["id"]!); r["informe_rev"] = emitidas.TryGetValue((long)r["id"]!, out var em) ? em.Revision : null; }
    var vivos = store.TagsApi(null).Where(t => !t.Baja && !string.IsNullOrWhiteSpace(t.Central)).ToList();
    var centrales = vivos.Select(t => t.Central!).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(x => x).ToList();
    // Unidades de cada central (U1, U2… y COM), para marcar las que abarca una ronda.
    var unidades = vivos.Where(t => !string.IsNullOrWhiteSpace(t.UnidadGeneradora)).GroupBy(t => t.Central!, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => RondaPedido.Unidades(string.Join(",", g.Select(t => t.UnidadGeneradora))));
    object? tecnicos = null;
    if (P(ctx).Admin && acceso.Lista()["personas"] is JsonArray personas)
        tecnicos = personas.OfType<JsonObject>().Where(p => (string?)p["perfil"] is "tecnico" or "administrador" || (string?)p["perfil_grupo"] is "tecnico" or "administrador")
            .Select(p => new { cuenta = (string?)p["cuenta"], nombre = (string?)p["nombre"] ?? (string?)p["cuenta"] }).ToList();
    return Results.Json(new { anio = a, rondas = lista, centrales, unidades, tecnicos, puede_editar = P(ctx).Admin }, JR);
});
async Task<IResult> GuardarRonda(HttpContext ctx, long? id)
{
    if (NoAdmin(ctx) is { } no) return no;
    RondaPedido? d;
    try { d = await JsonSerializer.DeserializeAsync<RondaPedido>(ctx.Request.Body, JR); } catch (JsonException) { d = null; }
    if (d == null) return Err(400, "invalid_argument", "Cuerpo no válido.");
    var (nid, err, st) = rondas.Guardar(id, d, U(ctx).Cuenta);
    if (err != null) return Err(st, st == 404 ? "not_found" : st == 409 ? "conflict" : "invalid_argument", err);
    var r = rondas.Una(nid!.Value)!; r["avance"] = rondas.Avance(nid.Value);
    return Results.Json(r, JR);
}
// Tipo de retorno explícito: sin él, «(HttpContext) => Task» se toma como RequestDelegate y el IResult no se escribe.
app.MapPost("/api/rondas", Task<IResult> (HttpContext ctx) => GuardarRonda(ctx, null));
app.MapPut("/api/rondas/{id:long}", (HttpContext ctx, long id) => GuardarRonda(ctx, id));
app.MapDelete("/api/rondas/{id:long}", (HttpContext ctx, long id) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var (err, st) = rondas.Eliminar(id, U(ctx).Cuenta);
    return err != null ? Err(st, st == 404 ? "not_found" : "conflict", err) : Results.NoContent();
});
app.MapGet("/api/rondas/{id:long}/cambios", (HttpContext ctx, long id) => NoTecnico(ctx) ?? Results.Json(rondas.Cambios(id, 200), JR));
/* Metrología, fase 3 (15-12-2026): UNA lista general de destinatarios del informe general (Para o CC). La ven los técnicos; la cambian los admins. */
app.MapGet("/api/metrologia/destinatarios", (HttpContext ctx) => NoTecnico(ctx) ?? Results.Json(new { lista = rondas.Destinatarios(), puede_editar = P(ctx).Admin }, JR));
app.MapPut("/api/metrologia/destinatarios", (HttpContext ctx, List<RondasCentrales.Destinatario> lista) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var ok = new System.Text.RegularExpressions.Regex(@"^[^@\s<>;,]+@[^@\s<>;,]+\.[^@\s<>;,]+$");
    var limpia = (lista ?? []).Where(d => !string.IsNullOrWhiteSpace(d.Correo))
        .Select(d => new RondasCentrales.Destinatario(d.Correo.Trim(), d.Copia, string.IsNullOrWhiteSpace(d.Nombre) ? null : d.Nombre.Trim()))
        .GroupBy(d => d.Correo, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
    if (limpia.FirstOrDefault(d => !ok.IsMatch(d.Correo)) is { } malo) return Err(400, "invalid_argument", $"Dirección no válida: {malo.Correo}");
    if (!limpia.Any(d => !d.Copia)) return Err(400, "invalid_argument", "La lista necesita al menos un destinatario en «Para».");
    if (limpia.Count > 30) return Err(400, "invalid_argument", "Máximo 30 destinatarios.");
    rondas.GuardarDestinatarios(limpia, P(ctx).Cuenta);
    return Results.Json(new { lista = rondas.Destinatarios() }, JR);
});
/* Metrología (15-12-2026): expediente de una ronda. Los tags y pruebas de cada magnitud los da su módulo (/ct y /cp api/rondas/{id}). */
app.MapGet("/api/rondas/{id:long}", (HttpContext ctx, long id) =>
{
    if (NoTecnico(ctx) is { } no) return no;
    var r = rondas.Una(id); if (r == null) return Err(404, "not_found", "No existe esa ronda.");
    r["avance"] = rondas.Avance(id);
    return Results.Json(new { ronda = r, puede_editar = P(ctx).Admin }, JR);
});

/* ---- Etapa 2: catálogo vivo (solo administradores: el Owner y los de p3_config/admins) ---- */
string Quien(HttpContext ctx) { var u = U(ctx); return $"{u.Nombre} ({u.Cuenta})"; }
IResult? NoAdmin(HttpContext ctx) => P(ctx).Admin ? null : Err(403, "permission_denied", "Solo administradores.");
async Task<JsonObject?> Cuerpo(HttpContext ctx) { try { return await JsonNode.ParseAsync(ctx.Request.Body) as JsonObject; } catch { return null; } }

// TRAZA T2: la página /catalogo se retiró; su contenido está en el portal (Tags, Cambios y alertas, Administración).
app.MapGet("/catalogo", () => Results.Redirect("/#/tags"));
var cat = app.MapGroup("/api/catalogo");
cat.MapGet("/estado", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(catDatos.Estado(revision, revSalud, gobernador, hcfg)));
cat.MapPost("/salud", async (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    if (!hcfg.Activo) return Err(409, "failed_precondition", "La lectura de HISTORIAN03 está desactivada (Gestor:Historian:Activo).");
    if (revSalud.EnCurso || revision.EnCurso) return Err(409, "failed_precondition", "Ya hay una revisión en curso.");
    if (gobernador.PausaHasta is { } h) return Err(409, "failed_precondition", $"Las consultas a HISTORIAN03 están en pausa hasta las {h.ToLocalTime():HH:mm} ({Gobernador.FallasParaPausa} fallas seguidas).");
    if (!await RevisionCatalogo.Responde(hcfg, gobernador, ctx.RequestAborted)) return Err(503, "unavailable", "HISTORIAN03 no responde. ¿Está conectada la VPN?");
    var por = Quien(ctx);
    _ = Task.Run(async () => { try { await revSalud.Ejecutar(por, CancellationToken.None); } catch (Exception e) { app.Logger.LogWarning("Salud pedida por {p}: {m}", por, e.Message); } });
    return Results.Accepted();
});
cat.MapPut("/tags/{tid}/excepcion", async (HttpContext ctx, string tid) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var b = await Cuerpo(ctx); if (b == null) return Err(400, "invalid_argument", "Se esperaba un objeto JSON.");
    string V(string k) => (b[k] as JsonValue)?.TryGetValue<string>(out var s) == true ? s : "";
    int? plazo = (b["plazoHoras"] as JsonValue)?.TryGetValue<int>(out var n) == true ? n : int.TryParse(V("plazoHoras"), out var m) ? m : null;
    var error = catDatos.Excepcion(tid, V("modo"), plazo, V("motivo"), Quien(ctx));
    return error == null ? Results.NoContent() : Err(400, "invalid_argument", error);
});
cat.MapDelete("/tags/{tid}/excepcion", (HttpContext ctx, string tid) =>
    NoAdmin(ctx) ?? (catDatos.QuitarExcepcion(tid) ? Results.NoContent() : Err(404, "not_found", "Ese tag no tiene excepción.")));
cat.MapPost("/revision", async (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    if (!hcfg.Activo) return Err(409, "failed_precondition", "La lectura de HISTORIAN03 está desactivada (Gestor:Historian:Activo).");
    if (revision.EnCurso) return Err(409, "failed_precondition", "Ya hay una revisión en curso.");
    if (gobernador.PausaHasta is { } h) return Err(409, "failed_precondition", $"Las consultas a HISTORIAN03 están en pausa hasta las {h.ToLocalTime():HH:mm} ({Gobernador.FallasParaPausa} fallas seguidas).");
    if (!await RevisionCatalogo.Responde(hcfg, gobernador, ctx.RequestAborted)) return Err(503, "unavailable", "HISTORIAN03 no responde. ¿Está conectada la VPN?");
    var por = Quien(ctx);
    _ = Task.Run(async () => { try { await revision.Ejecutar(por, CancellationToken.None); } catch (Exception e) { app.Logger.LogWarning("Revisión pedida por {p}: {m}", por, e.Message); } });
    return Results.Accepted();
});
// «Buscar tags nuevos en el Historian»: técnicos y administradores (también desde /cp y la Estación, por GestorCP.ModuloPresion).
cat.MapGet("/buscar-nuevos", (HttpContext ctx) => NoTecnico(ctx) ?? Results.Json(actualizacion.Actual, J));
cat.MapPost("/buscar-nuevos", async (HttpContext ctx) =>
{
    if (NoTecnico(ctx) is { } no) return no;
    var error = await actualizacion.Pedir(Quien(ctx), ctx.RequestAborted);
    return error != null ? Err(409, "failed_precondition", error) : Results.Json(actualizacion.Actual, J, statusCode: 202);
});
// 30-12-2026: técnicos también (ven y revisan como los administradores); «corrida» filtra por lecturas (enlace del modal de novedades).
cat.MapGet("/alertas", (HttpContext ctx, string? estado, int? limite, string? corrida) =>
    NoTecnico(ctx) ?? Results.Json(catDatos.Alertas(estado is "revisada" or "todas" ? estado : "pendiente", limite ?? 300,
        corrida?.Split(',').Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).Take(50).ToArray())));
cat.MapPost("/alertas/revisar", async (HttpContext ctx) =>
{
    if (NoTecnico(ctx) is { } no) return no;
    var b = await Cuerpo(ctx);
    var comentario = (b?["comentario"] as JsonValue)?.TryGetValue<string>(out var s) == true ? s.Trim() : "";
    if (comentario.Length < 3) return Err(400, "invalid_argument", "El comentario es obligatorio.");
    var ids = (b?["ids"] as JsonArray)?.Select(x => x is JsonValue v && v.TryGetValue<long>(out var n) ? n : 0).Where(n => n > 0).ToList() ?? new();
    if (ids.Count == 0) return Err(400, "invalid_argument", "Falta la lista de alertas.");
    return Results.Json(new { revisadas = catDatos.Revisar(ids, comentario.Length > 2000 ? comentario[..2000] : comentario, Quien(ctx)) });
});
cat.MapGet("/tags", (HttpContext ctx, string? q, string? central, string? estado, string? clasif, string? salud, string? topic, int? pagina, int? porPagina) =>
    NoAdmin(ctx) ?? Results.Json(catDatos.Tags(q, central, estado, clasif, salud, topic, pagina ?? 0, porPagina ?? 100)));
// 30-12-2026: la ficha (solo lectura) también para técnicos: se abre desde Cambios y alertas y desde el panel del Historian.
cat.MapGet("/tags/{tid}", (HttpContext ctx, string tid) =>
    NoTecnico(ctx) ?? (catDatos.Tag(tid) is { } t ? Results.Json(t) : Err(404, "not_found", "No existe un tag con ese ID.")));
cat.MapPut("/tags/{tid}/clasificacion", async (HttpContext ctx, string tid) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var b = await Cuerpo(ctx); if (b == null) return Err(400, "invalid_argument", "Se esperaba un objeto JSON.");
    string? V(string k) => (b[k] as JsonValue)?.TryGetValue<string>(out var s) == true ? s : null;
    var error = catDatos.Clasificar(tid, V("central"), V("unidad"), V("sistema"), V("equipo"), Quien(ctx));
    return error == null ? Results.NoContent() : Err(400, "invalid_argument", error);
});
cat.MapDelete("/tags/{tid}/clasificacion", (HttpContext ctx, string tid) =>
    NoAdmin(ctx) ?? (catDatos.QuitarManual(tid) ? Results.NoContent() : Err(404, "not_found", "Ese tag no tiene corrección manual.")));
cat.MapPost("/fusionar", async (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var b = await Cuerpo(ctx);
    string V(string k) => (b?[k] as JsonValue)?.TryGetValue<string>(out var s) == true ? s.Trim() : "";
    if (V("comentario").Length < 3) return Err(400, "invalid_argument", "El comentario es obligatorio.");
    var error = catDatos.Fusionar(V("baja").ToUpperInvariant(), V("alta").ToUpperInvariant(), V("comentario"), Quien(ctx));
    return error == null ? Results.NoContent() : Err(400, "invalid_argument", error);
});
var saludHist = app.Services.GetRequiredService<SaludHistorian>();
var replica = app.Services.GetRequiredService<Replica>();
series.CoberturaReplica = replica.Cobertura;
var rep = app.MapGroup("/api/replica");
rep.MapGet("", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(replica.Estado()));
rep.MapPost("/pausar", (HttpContext ctx) => !P(ctx).Owner ? Err(403, "permission_denied", "Solo el Owner.") : replica.Pausar(true, Quien(ctx)) is { } e1 ? Err(400, "invalid_argument", e1) : Results.Json(new { ok = true }));
rep.MapPost("/reanudar", (HttpContext ctx) => !P(ctx).Owner ? Err(403, "permission_denied", "Solo el Owner.") : replica.Pausar(false, Quien(ctx)) is { } e2 ? Err(400, "invalid_argument", e2) : Results.Json(new { ok = true }));
rep.MapPost("/verificar", (HttpContext ctx) => { if (!P(ctx).Owner) return Err(403, "permission_denied", "Solo el Owner."); replica.VerificarAhora(); return Results.Json(new { ok = true }); });
rep.MapPost("/tag/{num:int}/reintentar", (HttpContext ctx, int num) => NoAdmin(ctx) ?? (replica.Reintentar(num) is { } e3 ? Err(400, "invalid_argument", e3) : Results.Json(new { ok = true })));
cat.MapGet("/carga", (HttpContext ctx, int? horas) => NoAdmin(ctx) ?? Results.Json(saludHist.Indicadores(horas ?? 24)));
cat.MapGet("/consultas", (HttpContext ctx, int? limite) => NoAdmin(ctx) ?? Results.Json(catDatos.Consultas(limite ?? 100)));
cat.MapGet("/corridas", (HttpContext ctx, int? limite) => NoAdmin(ctx) ?? Results.Json(catDatos.Corridas(limite ?? 30)));
cat.MapGet("/listas", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(catDatos.Listas()));

/* ---- Etapa 4: gráficas (solo administradores) ---- */
var lector = app.Services.GetRequiredService<LectorVivo>();
List<InfoTag> Tids(string? tids, int maximo) => series.Info((tids ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Take(maximo));
/* ---- TRAZA T1: datos del portal y Situación (solo administradores) ---- */
var situacion = new Situacion(store.Conexion);
// Quién entra y qué puede ver: cualquier cuenta del dominio (el portal muestra las áreas de su perfil).
app.MapGet("/api/portal", (HttpContext ctx) =>
{
    var u = U(ctx); var p = P(ctx);
    return Results.Json(new { nombre = u.Nombre, cuenta = u.Cuenta, correo = u.Correo, uid = u.Uid, owner = u.Owner, owners = cfg.Owners, dominio = cfg.DominioCorreo,
        perfil = p.Nivel, origen = p.Origen, admin = p.Admin, tecnico = p.Tecnico, version = Version,
        calibraciones = cfg.Calibraciones, catalogoVivo = true }, JW);
});
/* ---- Usuarios y permisos (lista central) ---- */
app.MapGet("/api/acceso", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Content(acceso.Lista().ToJsonString(), "application/json; charset=utf-8"));
app.MapPut("/api/acceso/{cuenta}", async (HttpContext ctx, string cuenta) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var b = await Cuerpo(ctx);
    string? V(string k) => (b?[k] as JsonValue)?.TryGetValue<string>(out var s) == true ? s : null;
    var error = acceso.Cambiar(cuenta, V("perfil") ?? "", P(ctx), Quien(ctx), V("nombre"));
    return error == null ? Results.NoContent() : Err(400, "invalid_argument", error);
});
app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() =>
{
    try
    {
        // Carga inicial (una vez): administradores anteriores, personas del Taller y usuarios del Gestor CT con su rol.
        static string Nivel(string rol) => rol switch { "owner" or "admin" => "administrador", "tecnico" => "tecnico", _ => "ninguno" };
        var deCt = GestorCT.ModuloCalibraciones.Usuarios().Select(x => (x.cuenta, x.nombre, x.correo, Nivel(x.rol), "Gestor CT (rol " + x.rol + ")"));
        var n = acceso.Sembrar(deCt, cfg.DominioCorreo);
        if (n > 0) app.Logger.LogInformation("Usuarios: carga inicial de la lista central con {n} personas.", n);
        // Verificaciones queda al día con la lista central (su tabla de usuarios la usan sus listas de técnicos y su historial).
        var central = acceso.Todos().ToDictionary(x => x.cuenta);
        foreach (var ct in GestorCT.ModuloCalibraciones.Usuarios())
        {
            var c = Acceso.Corta(ct.cuenta);
            var quiere = GestorCT.ModuloCalibraciones.RolDeNivel(central.TryGetValue(c, out var x) ? x.perfil : "ninguno", acceso.EsOwner(c));
            if (quiere != ct.rol) GestorCT.ModuloCalibraciones.Sincronizar(c, null, null, quiere);
        }
        foreach (var x in central.Values.Where(x => x.perfil != "ninguno"))
            GestorCT.ModuloCalibraciones.Sincronizar(x.cuenta, x.nombre, x.correo, GestorCT.ModuloCalibraciones.RolDeNivel(x.perfil, acceso.EsOwner(x.cuenta)));
    }
    catch (Exception e) { app.Logger.LogWarning("Usuarios: no se pudo preparar la lista central: {m}", e.Message); }
}));
var sit = app.MapGroup("/api/situacion");
sit.MapGet("", (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    try { situacion.EvaluarSiHaceFalta("al abrir Situación"); } catch (Exception e) { app.Logger.LogWarning("Situación: {m}", e.Message); }
    return Results.Json(situacion.Resumen());
});
sit.MapGet("/reglas", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(Situacion.ListaReglas()));
sit.MapGet("/hallazgos", (HttpContext ctx, string? regla, string? gravedad, string? grupo, string? central, string? q, int? pagina, int? porPagina) =>
    NoAdmin(ctx) ?? Results.Json(situacion.Hallazgos(N(regla), N(gravedad), N(grupo), N(central), N(q), pagina ?? 0, porPagina ?? 100)));
// 30-12-2026: la ficha del tag (solo lectura) también para técnicos: hallazgos, origen del dato y verificación.
sit.MapGet("/tag/{tid}", (HttpContext ctx, string tid) =>
    NoTecnico(ctx) ?? Results.Json(situacion.DeTag(tid)));
sit.MapGet("/buscar", (HttpContext ctx, string? q, int? max, string? central, int? desde, bool? lista) =>
    NoAdmin(ctx) ?? Results.Json(situacion.Buscar(q ?? "", max ?? 12, N(central), desde ?? 0, lista ?? false)));
sit.MapPost("/evaluar", (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    return Results.Json(situacion.Evaluar(Quien(ctx)));
});
static string? N(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

/* ---- TRAZA T3: Arquitectura (equipos y sensores cargados a mano) y verificaciones del Gestor CT (solo lectura) ---- */
var arquitectura = new Arquitectura(store.Conexion);
var calibraciones = new Calibraciones(cfg.Calibraciones);
var arq = app.MapGroup("/api/arquitectura");
arq.MapGet("", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(arquitectura.Mapa()));
arq.MapGet("/topic/{clave:int}/tags", (HttpContext ctx, int clave) => NoAdmin(ctx) ?? Results.Json(arquitectura.TagsDeTopic(clave)));
arq.MapGet("/equipos/{id:int}/tags", (HttpContext ctx, int id) => NoAdmin(ctx) ?? Results.Json(arquitectura.TagsDeEquipo(id)));
arq.MapGet("/camino/{tid}", (HttpContext ctx, string tid) =>
    NoTecnico(ctx) ?? (arquitectura.Camino(tid) is { } o ? Results.Json(o) : Err(404, "not_found", "No existe un tag con ese ID.")));
arq.MapPost("/equipos", async (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    if (await Cuerpo(ctx) is not { } b) return Err(400, "invalid_argument", "Se esperaba un objeto JSON.");
    var (id, error) = arquitectura.Crear(b, Quien(ctx));
    return error == null ? Results.Json(new { id }) : Err(400, "invalid_argument", error);
});
arq.MapPut("/equipos/{id:int}", async (HttpContext ctx, int id) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    if (await Cuerpo(ctx) is not { } b) return Err(400, "invalid_argument", "Se esperaba un objeto JSON.");
    return arquitectura.Modificar(id, b, Quien(ctx)) is { } error ? Err(400, "invalid_argument", error) : Results.NoContent();
});
arq.MapDelete("/equipos/{id:int}", (HttpContext ctx, int id) =>
    NoAdmin(ctx) ?? (arquitectura.Borrar(id) is { } error ? Err(400, "invalid_argument", error) : Results.NoContent()));
arq.MapPut("/equipos/{id:int}/tags", async (HttpContext ctx, int id) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var tids = ((await Cuerpo(ctx))?["tids"] as JsonArray)?.Select(x => x is JsonValue v && v.TryGetValue<string>(out var s) ? s : "").ToList() ?? new();
    var (n, error) = arquitectura.Asignar(id, tids, Quien(ctx));
    return error == null ? Results.Json(new { asignados = n }) : Err(400, "invalid_argument", error);
});
arq.MapDelete("/tags/{tid}", (HttpContext ctx, string tid) =>
    NoAdmin(ctx) ?? (arquitectura.Quitar(tid) ? Results.NoContent() : Err(404, "not_found", "Ese tag no tiene equipo asignado.")));

async Task<IResult> DesdeCT(HttpContext ctx, Func<CancellationToken, Task<JsonObject?>> leer, string noExiste)
{
    if (NoTecnico(ctx) is { } no) return no;   // 30-12-2026: lectura; también técnicos (ficha del tag)
    try { return await leer(ctx.RequestAborted) is { } o ? Results.Json(o) : Err(404, "not_found", noExiste); }
    catch (Calibraciones.SinGestorCT e) { return Err(503, "unavailable", e.Message); }
}
var calApi = app.MapGroup("/api/calibraciones");
calApi.MapGet("/tags", async (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    try { return Results.Content((await calibraciones.Estados(ctx.RequestAborted)).ToJsonString(), "application/json; charset=utf-8"); }
    catch (Calibraciones.SinGestorCT e) { return Err(503, "unavailable", e.Message); }
});
calApi.MapGet("/tag/{tid}", (HttpContext ctx, string tid) => DesdeCT(ctx, ct => calibraciones.Tag(tid, ct), "El Gestor CT no lleva ese tag."));
calApi.MapGet("/prueba/{id}", (HttpContext ctx, string id) => DesdeCT(ctx, ct => calibraciones.Prueba(id, ct), "El Gestor CT no tiene esa prueba."));
app.Lifetime.ApplicationStarted.Register(() => _ = Task.Run(() =>
{
    try { if (situacion.EvaluarSiHaceFalta("al iniciar") is { } r) app.Logger.LogInformation("Situación evaluada: {r}", r.ToJsonString()); }
    catch (Exception e) { app.Logger.LogWarning("Situación al iniciar: {m}", e.Message); }
}));

// TRAZA T4: la página /graficas se retiró; las gráficas son un área del portal. Los enlaces viejos (?tids=…&rango=…) siguen sirviendo.
app.MapGet("/graficas", (HttpContext ctx) => Results.Redirect("/#/graficas" + ctx.Request.QueryString.Value));
// T4: marcas sobre la línea de tiempo: cambios de configuración, alertas y pruebas de verificación (Gestor CT) de los tags en el rango.
var marcas = new Marcas(store.Conexion);
app.MapGet("/api/graficas/marcas", async (HttpContext ctx, string? tids, long? desde, long? hasta) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var tags = Tids(tids, ServicioSeries.MaxTags).Select(x => x.Tid).ToList();
    if (tags.Count == 0 || desde == null || hasta == null || hasta <= desde) return Err(400, "invalid_argument", "Indique los tags y el rango.");
    DateTime d = DateTime.UnixEpoch.AddMilliseconds(desde.Value), h = DateTime.UnixEpoch.AddMilliseconds(hasta.Value);
    var r = marcas.Leer(tags, d, h);
    try
    {
        var estados = await calibraciones.Estados(ctx.RequestAborted);
        foreach (var tid in tags.Where(t => estados.ContainsKey(t)))
            if (await calibraciones.Tag(tid, ctx.RequestAborted) is { } c)
                foreach (var p in (c["pruebas"] as JsonArray ?? new()).OfType<JsonObject>())
                    if (Fecha.Leer((string?)p["inicio"]) is DateTime ini && ini >= d && ini <= h)
                        r.Add(new JsonObject { ["t"] = Fecha.Texto(ini), ["tipo"] = "calibracion", ["tid"] = tid, ["prueba"] = (string?)p["id"],
                            ["texto"] = $"Prueba de verificación · {((string?)p["resultado"] == "cumple" ? "cumple" : (string?)p["resultado"] ?? "")} · {(string?)p["estado"]}{((int?)p["simulada"] == 1 ? " · simulada" : "")}" });
    }
    catch (Calibraciones.SinGestorCT) { }   // sin el Gestor CT, la gráfica sale igual, sin esas marcas
    return Results.Json(r);
});
app.MapGet("/graficas/echarts.min.js", (HttpContext ctx) => NoAdmin(ctx) ?? Results.File(Path.Combine(AppContext.BaseDirectory, "web", "echarts.min.js"), "text/javascript; charset=utf-8"));
var gra = app.MapGroup("/api/graficas");
gra.MapGet("/serie", async (HttpContext ctx, string? tids, long? desde, long? hasta) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var tags = Tids(tids, ServicioSeries.MaxTags);
    if (tags.Count == 0) return Err(400, "invalid_argument", "Indique entre 1 y 8 tags (TG-).");
    var h = hasta is { } hm ? DateTime.UnixEpoch.AddMilliseconds(hm) : DateTime.UtcNow;
    var d = desde is { } dm ? DateTime.UnixEpoch.AddMilliseconds(dm) : h.AddHours(-6);
    if (h <= d) return Err(400, "invalid_argument", "El inicio debe ser anterior al fin.");
    if (h - d > TimeSpan.FromDays(366)) return Err(400, "invalid_argument", "El rango máximo es de 1 año.");
    // Etapa 5: más de 24 h sale solo de lo guardado (seguimiento y caché); lo que falte se pide a la cola.
    if (h - d > ServicioSeries.MaxRango + TimeSpan.FromMinutes(1))
    {
        // Las últimas 24 h del rango se completan con la consulta normal de gráficas (≤ 8 tags, ≤ 24 h); lo más viejo, a la cola.
        var ahora = DateTime.UtcNow;
        if (h > ahora - ServicioSeries.MaxRango) await series.Serie(tags, d > ahora - ServicioSeries.MaxRango ? d : ahora - ServicioSeries.MaxRango, h < ahora ? h : ahora, Quien(ctx), ctx.RequestAborted);
        return Results.Json(series.SerieLarga(tags, d, h));
    }
    return Results.Json(await series.Serie(tags, d, h, Quien(ctx), ctx.RequestAborted));
});
gra.MapPost("/pedido", async (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var b = await Cuerpo(ctx);
    long L(string k) => (b?[k] as JsonValue)?.TryGetValue<long>(out var v) == true ? v : 0;
    var tidsP = (b?["tids"] as JsonValue)?.TryGetValue<string>(out var s) == true ? s : "";
    var (id, error, repetido) = seguimiento.Pedir(tidsP, DateTime.UnixEpoch.AddMilliseconds(L("desde")), DateTime.UnixEpoch.AddMilliseconds(L("hasta")), Quien(ctx));
    if (error != null) return Err(400, "invalid_argument", error);
    // Al momento (26-11-2026): si ya se está procesando la cola, el pedido entra en esa misma corrida.
    var alMomento = seguimiento.ProcesarAhora(app.Lifetime.ApplicationStopping);
    return Results.Json(new { id, repetido, alMomento, pausaHasta = gobernador.PausaHasta is { } ph ? ph.ToLocalTime().ToString("HH:mm") : null });
});
gra.MapGet("/pedidos", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(seguimiento.Pedidos(30)));
var segApi = app.MapGroup("/api/seguimiento");
segApi.MapGet("", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(seguimiento.Lista()));
segApi.MapPut("/{tid}", async (HttpContext ctx, string tid) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var b = await Cuerpo(ctx);
    var error = seguimiento.Agregar(tid, (b?["motivo"] as JsonValue)?.TryGetValue<string>(out var m) == true ? m : null, Quien(ctx));
    return error == null ? Results.NoContent() : Err(400, "invalid_argument", error);
});
segApi.MapDelete("/{tid}", (HttpContext ctx, string tid) =>
    NoAdmin(ctx) ?? (seguimiento.Quitar(tid) ? Results.NoContent() : Err(404, "not_found", "Ese tag no está en la lista.")));
segApi.MapPost("/copiar", async (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    if (!hcfg.Activo) return Err(409, "failed_precondition", "La lectura de HISTORIAN03 está desactivada.");
    if (seguimiento.EnCurso) return Err(409, "failed_precondition", "Ya hay una copia en curso.");
    if (!await RevisionCatalogo.Responde(hcfg, gobernador, ctx.RequestAborted)) return Err(503, "unavailable", "HISTORIAN03 no responde. ¿Está conectada la VPN?");
    var por = Quien(ctx);
    _ = Task.Run(async () => { try { await seguimiento.Copiar(por, CancellationToken.None); } catch (Exception e) { app.Logger.LogWarning("Copia pedida por {p}: {m}", por, e.Message); } });
    return Results.Accepted();
});
gra.MapGet("/vivo", (HttpContext ctx, string? tids, string? cliente, long? desde) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    if (cliente == null || !Regex.IsMatch(cliente, "^[A-Za-z0-9-]{8,64}$")) return Err(400, "invalid_argument", "Falta el identificador de la pestaña.");
    return Results.Json(lector.Pedir(cliente, Tids(tids, ServicioSeries.MaxTags), desde ?? 0, Quien(ctx)));
});
gra.MapGet("/estado", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(lector.Estado()));

/* ---- Etapa 6: vistas guardadas (administradores) ---- */
gra.MapGet("/vistas", (HttpContext ctx) => NoAdmin(ctx) ?? Results.Json(catDatos.Vistas()));
gra.MapPost("/vistas", async (HttpContext ctx) =>
{
    if (NoAdmin(ctx) is { } no) return no;
    var b = await Cuerpo(ctx); if (b == null) return Err(400, "invalid_argument", "Se esperaba un objeto JSON.");
    string S(string k) => (b[k] as JsonValue)?.TryGetValue<string>(out var s) == true ? s : "";
    long? L(string k) => (b[k] as JsonValue)?.TryGetValue<long>(out var v) == true ? v : null;
    var horas = L("horas") is { } hh ? (int?)Math.Clamp(hh, 1, 8784) : null;
    var (id, error) = catDatos.GuardarVista(S("nombre"), S("tids"), horas, L("desde") is { } d ? DateTime.UnixEpoch.AddMilliseconds(d) : null,
        L("hasta") is { } h ? DateTime.UnixEpoch.AddMilliseconds(h) : null, (b["vivo"] as JsonValue)?.TryGetValue<bool>(out var vv) == true && vv, Quien(ctx));
    return error == null ? Results.Json(new { id }) : Err(400, "invalid_argument", error);
});
gra.MapDelete("/vistas/{id:int}", (HttpContext ctx, int id) =>
    NoAdmin(ctx) ?? (catDatos.BorrarVista(id) ? Results.NoContent() : Err(404, "not_found", "No existe esa vista.")));

/* ---- Etapa 6: rutas nuevas de la API v1 para otras aplicaciones (misma autenticación de Windows que /api/v1/tags).
   Solo leen la base del Gestor: ninguna consulta HISTORIAN03 por su cuenta. ---- */
DateTime? FechaParam(string? s) => long.TryParse(s, out var ms) ? DateTime.UnixEpoch.AddMilliseconds(ms)
    : DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
string Iso(long ms) => Fecha.Texto(DateTime.UnixEpoch.AddMilliseconds(ms));
app.MapGet("/api/v1/tags/{tid}/versiones", (string tid) =>
    catDatos.Versiones(tid.ToUpperInvariant()) is { } v
        ? Results.Json(new JsonObject { ["version"] = 1, ["tid"] = tid.ToUpperInvariant(), ["versiones"] = v }) : Err(404, "not_found", "No existe un tag con ese ID."));
app.MapGet("/api/v1/tags/{tid}/serie", (string tid, string? desde, string? hasta) =>
{
    var info = series.Info(new[] { tid }); if (info.Count == 0) return Err(404, "not_found", "No existe un tag con ese ID.");
    var h = FechaParam(hasta) ?? DateTime.UtcNow; var d = FechaParam(desde) ?? h.AddHours(-24);
    if (h <= d || h - d > TimeSpan.FromDays(366)) return Err(400, "invalid_argument", "El rango debe ser positivo y de 1 año como máximo.");
    var r = series.SerieLarga(info, d, h); var s0 = (JsonObject)r["series"]![0]!;
    var puntos = new JsonArray(((JsonArray)s0["puntos"]!).Select(p => (JsonNode)new JsonObject
    {
        ["t"] = Iso(p![0]!.GetValue<long>()), ["promedio"] = p[1]?.DeepClone(), ["minimo"] = p[2]?.DeepClone(), ["maximo"] = p[3]?.DeepClone(), ["porcentajeBueno"] = p[4]?.DeepClone(),
    }).ToArray());
    return Results.Json(new JsonObject
    {
        ["version"] = 1, ["tid"] = info[0].Tid, ["nombre"] = info[0].Nombre, ["tipo"] = s0["tipo"]?.DeepClone(), ["unidad"] = info[0].Unidad,
        ["desde"] = Iso(r["desde"]!.GetValue<long>()), ["hasta"] = Iso(r["hasta"]!.GetValue<long>()), ["minutosPorPunto"] = r["minutosPorPunto"]!.DeepClone(),
        ["puntos"] = puntos,
        ["faltan"] = new JsonArray(((JsonArray?)r["faltan"] ?? new JsonArray()).Select(f => (JsonNode)new JsonObject { ["desde"] = Iso(f!["desde"]!.GetValue<long>()), ["hasta"] = Iso(f["hasta"]!.GetValue<long>()) }).ToArray()),
        ["nota"] = "Solo datos guardados en el Gestor (seguimiento y caché de gráficas); los tramos en 'faltan' no están guardados.",
    });
});
app.MapGet("/api/v1/tags/{tid}/vivo", (string tid) =>
{
    var info = series.Info(new[] { tid }); if (info.Count == 0) return Err(404, "not_found", "No existe un tag con ese ID.");
    if (lector.Ultimo(info[0].Num) is { } u)
        return Results.Json(new JsonObject { ["version"] = 1, ["tid"] = info[0].Tid, ["fuente"] = "tiempo_real", ["fecha"] = Iso(u.t), ["valor"] = u.v, ["calidadBuena"] = u.buena });
    var s = catDatos.UltimoSalud(info[0].Num);
    return Results.Json(new JsonObject
    {
        ["version"] = 1, ["tid"] = info[0].Tid, ["fuente"] = "revision_salud",
        ["nota"] = "Nadie lo está mirando en tiempo real: es la hora y la calidad del último valor según la revisión de salud (una vez al día).", ["salud"] = s,
    });
});
app.MapGet("/api/v1/cambios", (string? desde) =>
{
    var d = FechaParam(desde) ?? DateTime.UtcNow.AddDays(-7);
    return Results.Json(new JsonObject { ["version"] = 1, ["desde"] = Fecha.Texto(d), ["cambios"] = catDatos.Cambios(d, 1000) });
});
app.MapGet("/api/v1/alertas", (string? estado) =>
    Results.Json(new JsonObject { ["version"] = 1, ["alertas"] = catDatos.Alertas(estado is "revisada" or "todas" ? estado : "pendiente", 500) }));

revision.Log = app.Logger;
revSalud.Log = app.Logger;
seguimiento.Log = app.Logger;
app.Logger.LogInformation("TRAZA · base {db} · autenticación {a}", store.Descripcion, dev ? "DESARROLLO (solo esta PC)" : "Windows");
app.Logger.LogInformation("Catálogo vivo: Historian {h}{a} · revisión diaria cada 24 h (se revisa cada {m} min)", gobernador.Origen, hcfg.Activo ? "" : " (DESACTIVADO)", hcfg.RevisarCadaMin);
app.Run();

/* ======================================================================== */
public sealed class Config
{
    public string Autenticacion { get; set; } = "Windows";
    public string UsuarioDesarrollo { get; set; } = "";
    public string Pagina { get; set; } = "web/taller/Reporte_Situacion_Actual_Tags.html";
    public string ConexionSql { get; set; } = "";              // cadena de conexión de SQL Server
    public string Respaldos { get; set; } = "datos/respaldos";
    public int RespaldosConservar { get; set; } = 14;
    public string DominioCorreo { get; set; } = "coopelesca.co.cr";
    public string GrupoPermitido { get; set; } = "";
    public List<string> Owners { get; set; } = new();
    public Dictionary<string, UsuarioCfg> Usuarios { get; set; } = new();
    public Dictionary<string, string> Nombres { get; set; } = new();   // uid → nombre (p. ej. personas que trabajaron en claude.ai)
    public string Calibraciones { get; set; } = "http://localhost:5082";   // TRAZA T1: dirección del Gestor CT (módulo Verificaciones hasta T6)
}
public sealed class UsuarioCfg { public string Nombre { get; set; } = ""; public string Correo { get; set; } = ""; public string Uid { get; set; } = ""; }
public sealed record Usuario(string Cuenta, string Uid, string Correo, string Nombre, bool Owner);

/* Cuenta de Windows → usuario de la página. El uid es estable por cuenta; se puede fijar en la configuración
   (Usuarios.<cuenta>.uid) para conservar el id que la persona tenía en claude.ai y así su bitácora y borradores. */
public sealed class Users
{
    readonly Config cfg; readonly IAlmacen store; readonly ConcurrentDictionary<string, Usuario> cache = new();
    public Users(Config c, IAlmacen s) { cfg = c; store = s; }
    public static string Short(string cuenta) { var c = cuenta.Trim(); var i = c.LastIndexOf('\\'); if (i >= 0) c = c[(i + 1)..]; i = c.IndexOf('@'); if (i >= 0) c = c[..i]; return c.ToLowerInvariant(); }
    public Usuario Get(string cuenta)
    {
        var acct = Short(cuenta);
        return cache.GetOrAdd(acct, a =>
        {
            cfg.Usuarios.TryGetValue(a, out var uc);
            var uid = !string.IsNullOrWhiteSpace(uc?.Uid) ? uc!.Uid : "u_" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes("gestor-tags:" + a))).Replace('+', '-').Replace('/', '_')[..22];
            var correo = !string.IsNullOrWhiteSpace(uc?.Correo) ? uc!.Correo.ToLowerInvariant() : a + "@" + cfg.DominioCorreo;
            var nombre = !string.IsNullOrWhiteSpace(uc?.Nombre) ? uc!.Nombre : a;
            var u = new Usuario(a, uid, correo, nombre, cfg.Owners.Any(o => Short(o) == a));
            store.TouchUser(u);
            return u;
        });
    }
    public string? NameOf(string uid) => cfg.Nombres.TryGetValue(uid, out var n) ? n : cache.Values.FirstOrDefault(x => x.Uid == uid)?.Nombre ?? store.UserName(uid);
}

public static class Paths
{
    static readonly Regex Seg = new(@"^[A-Za-z0-9_\-.~:@+]{1,200}$");
    public static bool ValidId(string id) => id != null && Seg.IsMatch(id) && id != "." && id != "..";
    public static bool ValidCol(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 1000) return false;
        var s = path.Split('/');
        return s.Length % 2 == 1 && s.Length <= 15 && s.All(ValidId);
    }
    public static string Me(string path, Usuario u) => path == "data/users/me" || path.StartsWith("data/users/me/") ? "data/users/" + u.Uid + path["data/users/me".Length..] : path;
}

/* Reglas iguales a las de la página publicada: p3_config solo la escribe el Owner; data/users/<uid> es privado de cada persona. */
public static class Rules
{
    static string? PrivOwner(string col) { var s = col.Split('/'); return s.Length >= 3 && s[0] == "data" && s[1] == "users" ? s[2] : null; }
    public static bool CanRead(Usuario u, string col) { var o = PrivOwner(col); return o == null || o == u.Uid; }
    public static bool CanWrite(Usuario u, string col)
    {
        var o = PrivOwner(col); if (o != null) return o == u.Uid;
        if (col == "p3_config") return u.Owner;
        return true;
    }
}

/* Reparte los avisos de cambios a las páginas abiertas; los documentos privados solo a su dueño. */
public sealed class Hub
{
    readonly ConcurrentDictionary<Guid, (Usuario u, ChannelWriter<string> w)> conns = new();
    public Guid Add(Usuario u, ChannelWriter<string> w) { var k = Guid.NewGuid(); conns[k] = (u, w); return k; }
    public void Remove(Guid k) { if (conns.TryRemove(k, out var v)) v.w.TryComplete(); }
    public void Publish(string col, string json) { foreach (var (_, v) in conns) if (Rules.CanRead(v.u, col)) v.w.TryWrite(json); }
}

/* Respaldo automático cuando el último tiene 24 h o más (hora real del archivo); conserva los N más recientes.
   Se revisa al iniciar y cada 30 min. No se usa una espera fija de 24 h porque Task.Delay no cuenta el tiempo en
   reposo de la PC (Modern Standby): con la PC dormida de noche, las 24 h casi nunca se completaban (20–22/11/2026). */
public sealed class Respaldos : BackgroundService
{
    static readonly TimeSpan Cada = TimeSpan.FromHours(24), Revisar = TimeSpan.FromMinutes(30);
    readonly IAlmacen store; readonly string dir; readonly int keep; readonly ILogger log;
    public Respaldos(IAlmacen s, string d, int k, ILogger<Respaldos> l) { store = s; dir = d; keep = Math.Max(1, k); log = l; }
    IEnumerable<FileInfo> Archivos() => new DirectoryInfo(dir).GetFiles("gestor_*.json.gz");   // respaldo portátil
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var primero = true;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                Directory.CreateDirectory(dir);
                var ahora = DateTime.UtcNow;
                // Un archivo con fecha futura (hecho con el reloj adelantado) no cuenta: si contara, se respaldaría en cada revisión.
                var ultimo = Archivos().Select(x => x.LastWriteTimeUtc).Where(t => t <= ahora.AddHours(1)).Select(t => (DateTime?)t).Max();
                var edad = ultimo is null ? (TimeSpan?)null : ahora - ultimo.Value;
                if (edad is null || edad >= Cada || !Directory.Exists(Path.Combine(dir, AlmacenSqlServer.Compartido)))
                {
                    var f = store.Respaldar(dir);
                    if (f != null) log.LogInformation("Respaldo creado: {f}", f);
                    foreach (var old in Archivos().OrderByDescending(x => x.Name).Skip(keep)) old.Delete();
                    var comp = new DirectoryInfo(Path.Combine(dir, AlmacenSqlServer.Compartido));
                    if (comp.Exists) foreach (var old in comp.GetFiles("gestor_*.json.gz").OrderByDescending(x => x.Name).Skip(keep)) old.Delete();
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
