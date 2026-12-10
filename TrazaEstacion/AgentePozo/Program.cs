// TRAZA Estación · Agente del pozo (Fluke 9143 Field Metrology Well)
// - Proceso aparte (x64) con el MOTOR de la Estación de temperatura: RS-232/SCPI, muestreo, estabilidad, estadística,
//   pruebas por escalones, simulador y calibración del propio pozo (Motor.cs y PozoCalibracion.cs, trasladados sin cambios).
// - Atiende solo a la propia PC (127.0.0.1) y solo al portal TRAZA Estación: no tiene páginas ni habla con el servidor.
// - Si el portal se reinicia, la prueba en curso sigue; al terminar, la prueba queda en la bandeja (datos\cerradas) hasta que
//   el portal la recoge y confirma con la misma huella SHA-256.
using System.IO.Ports;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

var builder = WebApplication.CreateBuilder(args);
var ajustesIniciales = builder.Configuration.GetSection("Pozo").Get<Ajustes>() ?? new Ajustes();
var raiz = builder.Environment.ContentRootPath;
ajustesIniciales.Datos = Path.GetFullPath(Path.IsPathRooted(ajustesIniciales.Datos) ? ajustesIniciales.Datos : Path.Combine(raiz, ajustesIniciales.Datos));
Directory.CreateDirectory(ajustesIniciales.Datos);
builder.Services.AddSingleton(new Pozo(ajustesIniciales));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Pozo>());
builder.Services.AddSingleton(sp => new Bandeja(ajustesIniciales.Datos, sp.GetRequiredService<Pozo>(), sp.GetRequiredService<ILogger<Bandeja>>()));
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals | System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString;
});

var app = builder.Build();
var pozo = app.Services.GetRequiredService<Pozo>();
var bandeja = app.Services.GetRequiredService<Bandeja>();
pozo.PruebaTerminada += bandeja.PruebaTerminada;
var regCal = new RegistroCalibraciones(ajustesIniciales.Datos, () => pozo.AjustesActuales);
pozo.CalibracionTerminada += regCal.Terminada;

// Solo la propia PC y solo el portal. Host: evita que una página web use el agente por «DNS rebinding».
// Los POST piden la cabecera X-Traza-Estacion: un formulario de otra página no puede ponerla (el navegador exige permiso CORS, que no se da).
app.Use(async (ctx, next) =>
{
    var host = ctx.Request.Host.Host;
    if (host is not ("127.0.0.1" or "localhost" or "[::1]" or "::1")) { ctx.Response.StatusCode = 421; await ctx.Response.WriteAsync("Host no permitido."); return; }
    if (!HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method) && !ctx.Request.Headers.ContainsKey("X-Traza-Estacion"))
    { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsJsonAsync(new { error = "Solo el portal TRAZA Estación puede operar el agente del pozo." }); return; }
    await next();
});

IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

app.MapGet("/", () => Results.Text("TRAZA Estación · Agente del pozo (Fluke 9143). Lo usa el portal TRAZA Estación; ver LEEME.md."));
app.MapGet("/api/info", () => Results.Ok(new { agente = "pozo", version = Documento.Version, equipo = Environment.MachineName, datos = ajustesIniciales.Datos, proceso64 = Environment.Is64BitProcess }));
app.MapGet("/api/estado", () => Results.Ok(pozo.Estado()));
app.MapGet("/api/puertos", () => Results.Ok(SerialPort.GetPortNames().OrderBy(p => p).ToArray()));

// Durante una calibración del pozo nadie más mueve el equipo: consigna, calentamiento, conexión, pruebas y simulador quedan bloqueados.
const string MsgCalibrando = "Hay una calibración del pozo en curso (Equipo → Calibración del pozo): espere a que termine o deténgala.";
app.MapPost("/api/conectar", async (Ajustes a) =>
{
    if (pozo.Calibrando) return Error(MsgCalibrando);
    try { await pozo.Conectar(a); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/desconectar", async () => { if (pozo.Calibrando) return Error(MsgCalibrando); await pozo.Desconectar(); return Results.Ok(pozo.Estado()); });

app.MapPost("/api/ajustes", (Ajustes a) =>
{
    try { pozo.ActualizarAjustes(a); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});

app.MapPost("/api/consigna", async (ValorDto v) =>
{
    if (pozo.Calibrando) return Error(MsgCalibrando);
    try { await pozo.FijarConsigna(v.Valor); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/calentamiento", async (EncendidoDto e) =>
{
    if (pozo.Calibrando) return Error(MsgCalibrando);
    try { await pozo.FijarCalentamiento(e.Encendido); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});

// Consola SCPI: solo consultas (terminan en "?"). Los comandos que modifican el equipo pasan por los endpoints con validación.
app.MapPost("/api/comando", async (ComandoDto c) =>
{
    var cmd = (c.Comando ?? "").Trim();
    if (cmd.Length == 0 || cmd.Length > 60 || !cmd.EndsWith('?')) return Error("La consola solo acepta consultas SCPI (terminan en '?').");
    try { return Results.Ok(new { comando = cmd, respuesta = await pozo.Consultar(cmd) }); }
    catch (Exception ex) { return Error(ex.Message); }
});

app.MapGet("/api/muestras", (double? ultimosS) => Results.Ok(pozo.Muestras(ultimosS)));
app.MapGet("/api/estadistica", (double? ventanaS) => Results.Ok(pozo.EstadisticaActual(ventanaS)));
app.MapPost("/api/sesion/nueva", () => { pozo.NuevaSesion(); return Results.Ok(pozo.Estado()); });
// Simulador: parámetros del modelo (pozo, referencia, PT100, fallas) y reinicio del estado térmico.
app.MapGet("/api/simulador", () => Results.Ok(pozo.Simulador()));
app.MapPost("/api/simulador", (ConfigSim c, string? preset) =>
{
    try { return Results.Ok(pozo.AplicarSimulador(c, preset)); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/simulador/reiniciar", async () =>
{
    if (pozo.Calibrando) return Error(MsgCalibrando);
    try { await pozo.ReiniciarSimulador(); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});
// Sensores bajo prueba: catálogo local de perfiles (solo para monitorear sin trabajo; las pruebas usan el sensor del trabajo).
app.MapGet("/api/sensores", () => Results.Ok(pozo.Sensores()));
app.MapPost("/api/sensores", (CatalogoSensores c) =>
{
    try { return Results.Ok(pozo.GuardarSensores(c)); }
    catch (Exception ex) { return Error(ex.Message); }
});
// Historial: sesiones guardadas en datos\sesiones (solo lectura), con las pruebas hechas durante cada una (de la bandeja).
app.MapGet("/api/sesiones", () => Results.Ok(pozo.ListarSesiones((ini, fin) => bandeja.Lista()
    .Where(e => e.Inicio >= ini && e.Inicio <= fin).OrderBy(e => e.Inicio)
    .Select(e => (object)new { e.Id, e.Inicio, e.Fin, e.Tag, e.Central, e.Sensor, e.TecnicoNombre, e.Tipo, e.Resultado, e.Simulada }).ToArray())));
app.MapGet("/api/sesiones/{nombre}", (string nombre) =>
{
    var ruta = pozo.RutaSesion(nombre);
    return ruta == null ? Results.NotFound(new { error = "Sesión no encontrada." })
        : Results.File(File.ReadAllBytes(ruta), "text/csv; charset=utf-8", nombre);
});
app.MapGet("/api/sesion.csv", () => Results.File(Encoding.UTF8.GetBytes(pozo.SesionCsv()), "text/csv", $"sesion_9143_{DateTime.Now:yyyyMMdd_HHmmss}.csv"));

app.MapPost("/api/barrido/iniciar", (ConfigBarrido cfg) =>
{
    try { pozo.IniciarBarrido(cfg); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/barrido/detener", () => { pozo.DetenerBarrido(); return Results.Ok(pozo.Estado()); });
app.MapGet("/api/barrido/resultados.csv", () => Results.File(Encoding.UTF8.GetBytes(pozo.ResultadosCsv()), "text/csv", $"barrido_9143_{DateTime.Now:yyyyMMdd_HHmmss}.csv"));

/* ---------- Calibración del pozo (verificación y caracterización; no escribe constantes del 9143) ---------- */
app.MapGet("/api/calibracion", () => Results.Ok(new { estado = pozo.Calibracion(), lista = regCal.Lista() }));
app.MapPost("/api/calibracion/plan", (ConfigCalibracion c) =>
{
    try { c.Validar(0, 1000); return Results.Ok(Pozo.PlanCalibracion(c)); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/calibracion/iniciar", (ConfigCalibracion c) =>
{
    try { pozo.IniciarCalibracion(c); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/calibracion/detener", () => { pozo.DetenerCalibracion(); return Results.Ok(pozo.Estado()); });
app.MapPost("/api/calibracion/confirmar", () =>
{
    try { pozo.ConfirmarOperador(); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});
// Lectura (solo lectura) de las constantes de calibración del 9143 y de los coeficientes de la sonda de referencia cargados.
app.MapGet("/api/calibracion/constantes", async () =>
{
    try { return Results.Content((await pozo.LeerConstantes()).ToJsonString(), "application/json"); }
    catch (Exception ex) { return Error(ex.Message); }
});
// Paquete guardado tal cual (lo que se envía al servidor, sin evaluar).
app.MapGet("/api/calibracion/{id}", (string id) =>
{
    try { return Results.Content(regCal.Leer(id).ToJsonString(), "application/json"); }
    catch (Exception ex) { return Error(ex.Message, 404); }
});
// Evaluación con el patrón que trae el portal del servidor (cuerpo: { "patron": {…} } o { "patron": null }).
app.MapPost("/api/calibracion/{id}/evaluado", (string id, JsonObject? cuerpo) =>
{
    try { return Results.Content(regCal.Evaluado(id, cuerpo?["patron"] as JsonObject).ToJsonString(), "application/json"); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/calibracion/{id}/acuse", (string id, AcuseDto d) =>
{
    try { return Results.Ok(regCal.Acuse(id, d.Hash ?? "", d.Conformidad)); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/calibracion/{id}/error", (string id, ErrorEnvioDto d) =>
{
    try { return Results.Ok(regCal.ErrorEnvio(id, d.Error ?? "")); }
    catch (Exception ex) { return Error(ex.Message); }
});

/* ---------- Trabajo actual (tag + sensor + ficha): lo arma el portal con el servidor y lo entrega aquí ---------- */
app.MapGet("/api/trabajo", () => Results.Ok(pozo.TrabajoActual));
app.MapPost("/api/trabajo", (TrabajoAgente d) =>
{
    try { pozo.FijarTrabajo(d.Validar()); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapGet("/api/trabajo/fotos/{n:int}", (int n) =>
{
    var f = pozo.TrabajoActual?.Ficha;
    if (f == null || n < 1 || n > f.Datos.Count) return Results.NotFound(new { error = "No hay esa foto en la ficha actual." });
    return Results.File(f.Datos[n - 1], f.Fotos[n - 1].Mime);
});
app.MapPost("/api/trabajo/quitar", () =>
{
    try { pozo.FijarTrabajo(null); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});

/* ---------- Bandeja de pruebas cerradas: el portal las recoge y confirma con la huella ---------- */
app.MapGet("/api/cerradas", (bool? todas) => Results.Ok(bandeja.Lista(todas != true)));
app.MapGet("/api/cerradas/{id}", (string id) =>
{
    try
    {
        var r = bandeja.Leer(id);
        return r == null ? Error("No existe esa prueba en la bandeja.", 404) : Results.File(r.Value.bytes, "application/json", r.Value.e.Nombre + ".json");
    }
    catch (Exception ex) { return Error(ex.Message, 500); }
});
app.MapPost("/api/cerradas/{id}/entregada", (string id, HuellaDto d) =>
{
    try { return Results.Ok(bandeja.Entregada(id, d.Hash)); }
    catch (KeyNotFoundException ex) { return Error(ex.Message, 404); }
    catch (Exception ex) { return Error(ex.Message, 409); }
});

// Tiempo real: Server-Sent Events. Eventos "muestra", "estado", "aviso" y "cerradas".
app.MapGet("/api/stream", async (HttpContext ctx, CancellationToken ct) =>
{
    ctx.Response.Headers.ContentType = "text/event-stream";
    ctx.Response.Headers.CacheControl = "no-cache";
    var (id, canal) = pozo.Suscribir();
    try
    {
        await ctx.Response.WriteAsync($"event: estado\ndata: {JsonSerializer.Serialize(pozo.Estado(), Json.Op)}\n\n", ct);
        await ctx.Response.Body.FlushAsync(ct);
        await foreach (var msg in canal.Reader.ReadAllAsync(ct))
        {
            await ctx.Response.WriteAsync(msg, ct);
            await ctx.Response.Body.FlushAsync(ct);
        }
    }
    catch (OperationCanceledException) { }
    finally { pozo.Desuscribir(id); }
});

app.Run();

public sealed record HuellaDto(string? Hash);
public sealed record AcuseDto(string? Hash, string? Conformidad);
public sealed record ErrorEnvioDto(string? Error);
