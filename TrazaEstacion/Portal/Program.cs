// TRAZA Estación · portal (fase 3 del plan de verificación de presión, 2026-12-07)
// - Página local (solo esta PC) para el técnico. Habla con TRAZA con la cuenta de Windows y con los agentes de los instrumentos.
// - Común: rondas, tags, ficha con fotos, bandeja de envío con huella SHA-256 («Mis pruebas»), etiquetas y equipos.
// - Banco Presión: Fluke 754 a través de su agente (proceso x86 aparte).
// - Banco Temperatura (fase 5, desde R2): pozo Fluke 9143 a través de su agente (TrazaEstacion\AgentePozo, 127.0.0.1:5092).
//   Las dos pruebas pueden correr a la vez: cada instrumento tiene su puerto y su proceso.
using System.Globalization;
using System.Text.Json;
using TrazaEstacion.Portal;

var builder = WebApplication.CreateBuilder(args);
var cfgTraza = builder.Configuration.GetSection("Traza").Get<ConfigTraza>() ?? new ConfigTraza();
var cfgAgente = builder.Configuration.GetSection("Agente754").Get<ConfigAgente>() ?? new ConfigAgente();
var cfgPozo = builder.Configuration.GetSection("AgentePozo").Get<ConfigAgentePozo>() ?? new ConfigAgentePozo();
var cfgEtiqueta = builder.Configuration.GetSection("Etiqueta").Get<ConfigEtiqueta>() ?? new ConfigEtiqueta();
var datos = builder.Configuration["Datos"] ?? "datos";
datos = Path.GetFullPath(Path.IsPathRooted(datos) ? datos : Path.Combine(builder.Environment.ContentRootPath, datos));
Directory.CreateDirectory(datos);
// R4: migrar los datos de la Estación de temperatura anterior y terminar (ver MigracionTemperatura.cs). El origen solo se lee.
if (args.Length > 0 && args[0] == "migrar-temperatura")
    Environment.Exit(MigracionTemperatura.Ejecutar(args, datos, builder.Configuration["Urls"], cfgPozo.Url));

builder.Services.AddSingleton(cfgTraza);
builder.Services.AddSingleton(cfgAgente);
builder.Services.AddHttpClient("traza", c => { c.BaseAddress = new Uri(cfgTraza.Url.TrimEnd('/') + "/"); c.Timeout = TimeSpan.FromSeconds(cfgTraza.TimeoutS); })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseDefaultCredentials = true });
builder.Services.AddHttpClient("agente754", c => { c.BaseAddress = new Uri(cfgAgente.Url.TrimEnd('/') + "/"); c.Timeout = TimeSpan.FromSeconds(cfgAgente.TimeoutS); });
builder.Services.AddHttpClient("agentepozo", c => { c.BaseAddress = new Uri(cfgPozo.Url.TrimEnd('/') + "/"); c.Timeout = TimeSpan.FromSeconds(cfgPozo.TimeoutS); });
builder.Services.AddHttpClient("agentepozo-stream", c => { c.BaseAddress = new Uri(cfgPozo.Url.TrimEnd('/') + "/"); c.Timeout = Timeout.InfiniteTimeSpan; });
builder.Services.AddSingleton(cfgPozo);
builder.Services.AddSingleton<ClienteTraza>();
builder.Services.AddSingleton<ClienteAgente>();
builder.Services.AddSingleton<ClienteAgentePozo>();
builder.Services.AddSingleton(sp => new Registro(datos, sp.GetRequiredService<ClienteTraza>(), cfgTraza, sp.GetRequiredService<ILogger<Registro>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Registro>());
builder.Services.AddSingleton<BancoPresion>();
builder.Services.AddSingleton<BancoTemperatura>();
builder.Services.AddSingleton<PruebasLibres>();   // fase 3 (28-12-2026): pruebas libres solo en esta PC hasta asociarlas
builder.Services.AddHostedService(sp => sp.GetRequiredService<BancoTemperatura>());
// Etiquetadora en la Estación (28-12-2026): lista de tags de esta PC, copia de la de TRAZA (CatalogoTags.cs).
builder.Services.AddSingleton(sp => new CatalogoTags(datos, sp.GetRequiredService<ClienteTraza>(), sp.GetRequiredService<ILogger<CatalogoTags>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<CatalogoTags>());
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals | System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString;
});

var app = builder.Build();
var traza = app.Services.GetRequiredService<ClienteTraza>();
var agente = app.Services.GetRequiredService<ClienteAgente>();
var registro = app.Services.GetRequiredService<Registro>();
var banco = app.Services.GetRequiredService<BancoPresion>();
var temp = app.Services.GetRequiredService<BancoTemperatura>();
var libres = app.Services.GetRequiredService<PruebasLibres>();
var pozo = app.Services.GetRequiredService<ClienteAgentePozo>();
var httpF = app.Services.GetRequiredService<IHttpClientFactory>();
var catalogo = app.Services.GetRequiredService<CatalogoTags>();
registro.UsarExcel("presion", ExcelPresion.Escribir);
// Excel de la prueba de temperatura: el mismo generador que la Estación anterior y el portal TRAZA (GestorCT\Comun\InformeExcel.cs).
var logoCt = new[] { Path.Combine(AppContext.BaseDirectory, "comun", "logo-coopelesca-electricidad.png") }.FirstOrDefault(File.Exists);
registro.UsarExcel("temperatura", (ruta, e, json) =>
{
    var extra = new InformeExcel.Extra
    {
        Tag = e.Tag, Tid = e.Tid, Central = e.Central, Descripcion = e.Descripcion, Tecnico = e.TecnicoNombre, Ronda = e.Ronda, Hash = e.Hash,
        Estado = e.Simulada ? "simulada" : e.EstadoServidor ?? (e.Estado == "recibida" ? "recibida" : e.Estado), Logo = logoCt != null ? File.ReadAllBytes(logoCt) : null,
    };
    File.WriteAllBytes(ruta + ".tmp", InformeExcel.Generar(json, extra));
    File.Move(ruta + ".tmp", ruta, true);
});
var etiquetadora = new Etiquetadora(cfgEtiqueta, app.Services.GetRequiredService<ILogger<Etiquetadora>>());

// Solo esta PC: el portal maneja instrumentos y firma envíos con la cuenta de quien está sentado frente a ella.
app.Use(async (ctx, next) =>
{
    if (ctx.Connection.RemoteIpAddress is { } ip && !System.Net.IPAddress.IsLoopback(ip)) { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsync("TRAZA Estación atiende solo a esta PC."); return; }
    await next();
});
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });

IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);
async Task<IResult> Atender(Func<Task<object?>> f)
{
    try { return Results.Ok(await f()); }
    catch (ErrorRemoto e) { return e.Cuerpo is JsonElement j && j.ValueKind == JsonValueKind.Object ? Results.Json(j, statusCode: e.Status) : Error(e.Message, e.Status); }
    catch (KeyNotFoundException e) { return Error(e.Message, 404); }
    catch (ArgumentException e) { return Error(e.Message); }
    catch (InvalidOperationException e) { return Error(e.Message, 409); }
}

/* ================= Información y puente a TRAZA ================= */
app.MapGet("/api/info", () => Results.Ok(new
{
    equipo = Environment.MachineName, version = ClienteTraza.Version, traza = cfgTraza.Url, desarrollo = traza.Desarrollo, soloLectura = traza.SoloLectura, agente754 = cfgAgente.Url, datos,
    agentePozo = cfgPozo.Url,
    bancos = new[] { new { id = "presion", nombre = "Presión", instrumento = "Fluke 754" }, new { id = "temperatura", nombre = "Temperatura", instrumento = "Fluke 9143" } },
}));
// La página habla solo con esta PC; desde aquí se llama a Gestor CP con la cuenta de Windows. Solo estas rutas; las pruebas se envían desde «Mis pruebas».
string[] lecturaCp = ["yo", "tablero", "rondas", "tags", "plantillas", "patrones", "centrales", "pruebas", "correcciones", "sincronizacion", "historian/buscar", "historian/estado", "historian/novedades"];   // 30-12-2026: novedades (modal)
string[] escrituraCp = ["historian/buscar"];   // 11-12-2026: «Buscar tags nuevos en el Historian» (28-12-2026: sin sensores ni instalaciones)
async Task PuenteCp(HttpContext ctx, string ruta)
{
    var lista = ctx.Request.Method == "GET" ? lecturaCp : escrituraCp;
    // 10-12-2026: desde «Preparar» también se eligen los puntos de prueba del tag (plantilla o manuales).
    // 28-12-2026: y los datos del sensor del tag (PUT tags/{tid}/sensor) y la corrección de una prueba enviada (POST pruebas/{id}/corregir).
    var puntosTag = (ctx.Request.Method == "PUT" && System.Text.RegularExpressions.Regex.IsMatch(ruta, @"^tags/[A-Za-z0-9_.-]{1,64}/(plantilla|presostato|sensor)$"))
        || (ctx.Request.Method == "POST" && System.Text.RegularExpressions.Regex.IsMatch(ruta, @"^pruebas/[0-9a-f-]{36}/corregir$"));   // 11-12-2026: y el tipo de un tag sin unidad (presostato o transmisor)
    if (!puntosTag && !lista.Any(r => ruta == r || ruta.StartsWith(r + "/"))) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsJsonAsync(new { error = "Ruta no permitida." }); return; }
    byte[]? cuerpo = null;
    if (ctx.Request.Method != "GET") { using var ms = new MemoryStream(); await ctx.Request.Body.CopyToAsync(ms); cuerpo = ms.ToArray(); }
    var (status, tipo, bytes) = await traza.Reenviar(ctx.Request.Method, "cp/api/" + ruta + ctx.Request.QueryString, cuerpo);
    // 28-12-2026: «Sincronizar ahora» también actualiza la lista de tags de esta PC (al terminar TRAZA, o enseguida si no pudo empezar).
    if (ctx.Request.Method == "POST" && ruta == "historian/buscar") catalogo.DespuesDeSincronizar(status is >= 200 and < 300);
    ctx.Response.StatusCode = status; ctx.Response.ContentType = tipo;
    await ctx.Response.Body.WriteAsync(bytes);
}
app.MapGet("/api/cp/{**ruta}", (HttpContext ctx, string ruta) => PuenteCp(ctx, ruta));
app.MapPost("/api/cp/{**ruta}", (HttpContext ctx, string ruta) => PuenteCp(ctx, ruta));
app.MapPut("/api/cp/{**ruta}", (HttpContext ctx, string ruta) => PuenteCp(ctx, ruta));

/* ================= Gestor CT (banco Temperatura): puente con lista de rutas permitidas ================= */
// Lectura: lo que la Estación de temperatura consultaba. Escritura: solo datos del sensor y su instalación (ficha) y asociar una prueba libre a un tag.
// Las pruebas nunca pasan por aquí: salen del registro («Mis pruebas») con su huella.
string[] lecturaCt = ["yo", "mis-rondas", "rondas", "tags", "pruebas", "centrales", "patrones"];   // 28-12-2026: sin sensores ni instalaciones
// R3: también el certificado del patrón (sonda de referencia del pozo), como en la Estación anterior. R3b: corregir una prueba enviada (TRAZA guarda una revisión nueva).
// 28-12-2026: los datos del sensor se guardan en el tag (tags/{tid}/sensor); ya no hay sensores, instalaciones ni «asociar».
bool EscrituraCtPermitida(string ruta) => ruta is "patrones" || System.Text.RegularExpressions.Regex.IsMatch(ruta, @"^(tags/[A-Za-z0-9_.-]{1,64}/sensor|patrones/\d+|pruebas/[0-9a-f-]{36}/corregir)$");
async Task PuenteCt(HttpContext ctx, string ruta)
{
    var ok = ctx.Request.Method == "GET" ? lecturaCt.Any(r => ruta == r || ruta.StartsWith(r + "/")) : EscrituraCtPermitida(ruta);
    if (!ok) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsJsonAsync(new { error = "Ruta no permitida." }); return; }
    byte[]? cuerpo = null;
    if (ctx.Request.Method != "GET") { using var ms = new MemoryStream(); await ctx.Request.Body.CopyToAsync(ms); cuerpo = ms.ToArray(); }
    var (status, tipo, bytes) = await traza.Reenviar(ctx.Request.Method, "ct/api/" + ruta + ctx.Request.QueryString, cuerpo);
    ctx.Response.StatusCode = status; ctx.Response.ContentType = tipo;
    await ctx.Response.Body.WriteAsync(bytes);
}
app.MapGet("/api/ct/{**ruta}", (HttpContext ctx, string ruta) => PuenteCt(ctx, ruta));
app.MapPost("/api/ct/{**ruta}", (HttpContext ctx, string ruta) => PuenteCt(ctx, ruta));
app.MapPut("/api/ct/{**ruta}", (HttpContext ctx, string ruta) => PuenteCt(ctx, ruta));

/* ================= Agente del pozo (banco Temperatura) ================= */
// La página maneja el pozo a través del portal. El trabajo (tag + sensor + ficha) lo arma el portal (POST /api/temperatura/trabajo),
// y la bandeja de pruebas cerradas solo la toca el recolector: esas rutas del agente no se exponen.
string[] lecturaPozo = ["info", "estado", "puertos", "muestras", "estadistica", "simulador", "sensores", "sesiones", "sesion.csv", "barrido/resultados.csv", "calibracion", "trabajo", "cerradas"];
string[] escrituraPozo = ["conectar", "desconectar", "ajustes", "consigna", "calentamiento", "comando", "sesion/nueva", "simulador", "simulador/reiniciar",
    "barrido/iniciar", "barrido/detener", "trabajo/quitar", "calibracion/plan", "calibracion/iniciar", "calibracion/detener", "calibracion/confirmar"];
async Task PuentePozo(HttpContext ctx, string ruta)
{
    var ok = ctx.Request.Method == "GET"
        ? lecturaPozo.Any(r => ruta == r || ruta.StartsWith(r + "/")) && !ruta.StartsWith("cerradas/")
        : escrituraPozo.Contains(ruta);
    if (!ok) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsJsonAsync(new { error = "Ruta no permitida." }); return; }
    byte[]? cuerpo = null;
    if (ctx.Request.Method != "GET") { using var ms = new MemoryStream(); await ctx.Request.Body.CopyToAsync(ms); cuerpo = ms.ToArray(); }
    var (status, tipo, bytes) = await pozo.Reenviar(ctx.Request.Method, "api/" + ruta + ctx.Request.QueryString, cuerpo);
    ctx.Response.StatusCode = status; ctx.Response.ContentType = tipo;
    await ctx.Response.Body.WriteAsync(bytes);
}
// Tiempo real: el stream SSE del agente pasa tal cual a la página (muestra, estado, aviso, cerradas).
app.MapGet("/api/pozo/stream", async (HttpContext ctx) =>
{
    try
    {
        var c = httpF.CreateClient("agentepozo-stream");
        using var req = new HttpRequestMessage(HttpMethod.Get, "api/stream");
        req.Headers.Add("X-Traza-Estacion", "portal");
        using var r = await c.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
        ctx.Response.Headers.ContentType = "text/event-stream"; ctx.Response.Headers.CacheControl = "no-cache";
        await using var s = await r.Content.ReadAsStreamAsync(ctx.RequestAborted);
        var buf = new byte[8192]; int n;
        while ((n = await s.ReadAsync(buf, ctx.RequestAborted)) > 0) { await ctx.Response.Body.WriteAsync(buf.AsMemory(0, n), ctx.RequestAborted); await ctx.Response.Body.FlushAsync(ctx.RequestAborted); }
    }
    catch (OperationCanceledException) { }
    catch (HttpRequestException e) { if (!ctx.Response.HasStarted) { ctx.Response.StatusCode = 503; await ctx.Response.WriteAsJsonAsync(new { error = "El agente del pozo no responde: " + e.Message }); } }
});
app.MapGet("/api/pozo/{**ruta}", (HttpContext ctx, string ruta) => PuentePozo(ctx, ruta));
app.MapPost("/api/pozo/{**ruta}", (HttpContext ctx, string ruta) => PuentePozo(ctx, ruta));

/* ================= Banco Temperatura ================= */
app.MapPost("/api/temperatura/trabajo", (TrabajoTempDto d) => Atender(async () => await temp.Preparar(d)));
app.MapPost("/api/temperatura/recoger", () => Atender(async () => new { nuevas = await temp.Recoger(), error = temp.ErrorRecoleccion }));
app.MapGet("/api/temperatura/recolector", () => Results.Ok(new { ultima = temp.UltimaRevision, error = temp.ErrorRecoleccion }));
// Calibración del pozo (R3): el paquete evaluado con el patrón de TRAZA (para el informe) y su envío a /ct/api/calibraciones-pozo.
app.MapGet("/api/temperatura/calibraciones/{id}", (string id) => Atender(async () => await temp.CalibracionEvaluada(id)));
app.MapPost("/api/temperatura/calibraciones/{id}/enviar", (string id) => Atender(async () => await temp.EnviarCalibracion(id)));
// Informe común con TRAZA: el mismo informe.js y el logo de GestorCT\Comun (se copian a «comun\» al compilar).
app.MapGet("/comun/{archivo}", (HttpContext ctx, string archivo) =>
{
    string? tipo = archivo switch { "informe.js" or "informe_cp.js" => "text/javascript; charset=utf-8", "logo-coopelesca-electricidad.png" => "image/png", _ => null };
    var ruta = Path.Combine(AppContext.BaseDirectory, "comun", archivo);
    if (tipo == null || !File.Exists(ruta)) return Results.NotFound();
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.File(ruta, tipo);
});

/* ================= Agente del 754 (Equipos) ================= */
// 09-12-2026: puertos COM presentes en esta PC (los agentes corren aquí). El cable USB del 754 y el del pozo crean su COM
// al conectarse y lo quitan al desconectarse: «agente en marcha» no basta para decir que el equipo está conectado.
app.MapGet("/api/puertos", () =>
{
    if (!OperatingSystem.IsWindows()) return Results.Ok(Array.Empty<string>());
    using var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
    return Results.Ok(k == null ? [] : k.GetValueNames().Select(n => k.GetValue(n) as string).OfType<string>().Distinct().ToArray());
});
app.MapGet("/api/754/estado", async () => { var (st, j) = await agente.Llamar("GET", "api/estado"); return Results.Json(new { conectado = st == 200, url = cfgAgente.Url, estado = st == 200 ? j : (JsonElement?)null, error = st == 200 ? null : ClienteTraza.MensajeDe(j, $"HTTP {st}") }); });
app.MapPost("/api/754/identificar", () => Atender(async () => await agente.Pedir("POST", "api/identificar")));
app.MapGet("/api/754/respaldos", () => Atender(async () => await agente.Pedir("GET", "api/respaldos")));
// 10-12-2026: borrar del 754 los resultados (y, si se pide, todas las tareas) al empezar o cerrar una ronda. Doble confirmación en la página;
// aquí se exige además la palabra BORRAR y la serie del 754 que el técnico vio (el agente se niega si hay otro conectado). Antes se respalda la memoria.
app.MapPost("/api/754/limpiar", (LimpiarDto d) => Atender(async () =>
{
    if (d.Confirmacion?.Trim() != "BORRAR") throw new ArgumentException("Escriba BORRAR para confirmar.");
    if (string.IsNullOrWhiteSpace(d.Serie)) throw new ArgumentException("Falta la serie del 754.");
    return await agente.Pedir("POST", "api/quitar", new { serie = d.Serie, todas = d.Tareas, nombres = Array.Empty<string>(), simular = false, aceptarBorrarResultados = true });
}));

/* ================= Banco Presión ================= */
app.MapGet("/api/presion/trabajos", (bool? todos) => Results.Ok(banco.Lista(todos == true)));
app.MapGet("/api/presion/trabajos/{id}", (string id) => banco.Buscar(id) is { } t ? Results.Ok(t) : Error("No existe ese trabajo.", 404));
app.MapGet("/api/presion/trabajos/{id}/fotos/{n:int}", (string id, int n) => banco.Foto(id, n) is string f
    ? Results.File(f, Path.GetExtension(f) switch { ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" }) : Error("No existe esa foto.", 404));
app.MapPost("/api/presion/trabajos", (TrabajoDto d) => Atender(async () => await banco.Preparar(d)));
app.MapPost("/api/presion/trabajos/{id}/anular", (string id, AnularDto d) => Atender(() => Task.FromResult<object?>(banco.Anular(id, d.Motivo))));
app.MapPost("/api/presion/trabajos/{id}/cerrar", (string id) => Atender(() => Task.FromResult<object?>(banco.Cerrar(id))));
app.MapPost("/api/presion/trabajos/{id}/prueba", (string id, PruebaDto d) => Atender(() => Task.FromResult<object?>(banco.RegistrarPrueba(id, d, ClienteTraza.Version))));
// Cargar al 754. Si el 754 tiene resultados, el agente se niega (409): se devuelve cuáles ya quedaron en una prueba de esta PC
// para que el técnico decida con conocimiento (y entonces se repite con aceptarBorrarResultados).
app.MapPost("/api/presion/cargar", async (CargarDto d) =>
{
    try { return Results.Ok(await banco.Cargar(d)); }
    catch (ErrorRemoto e) when (e.Status == 409 && e.Message.Contains("resultado"))
    {
        object? resultados = banco.UltimaLectura is JsonElement m ? banco.EstadoResultados(m) : null;
        return Results.Json(new { error = e.Message, hay_resultados = true, resultados }, statusCode: 409);
    }
    // 10-12-2026: la tarea ya está en el 754 con el mismo nombre: el técnico puede reemplazarla (se repite con reemplazar).
    catch (ErrorRemoto e) when (e.Status == 409 && e.Message.Contains("Ya existe en el 754")) { return Results.Json(new { error = e.Message, ya_existe = true }, statusCode: 409); }
    catch (ErrorRemoto e) { return e.Cuerpo is JsonElement j && j.ValueKind == JsonValueKind.Object ? Results.Json(j, statusCode: e.Status) : Error(e.Message, e.Status); }
    catch (KeyNotFoundException e) { return Error(e.Message, 404); }
    catch (ArgumentException e) { return Error(e.Message); }
    catch (InvalidOperationException e) { return Error(e.Message, 409); }
});
app.MapPost("/api/presion/leer", () => Atender(async () => await banco.Leer()));
app.MapGet("/api/presion/lectura", () => Results.Ok(banco.UltimaLectura is JsonElement m ? banco.Resumen(m) : null));
app.MapGet("/api/presion/lectura/{i:int}", (int i) =>
    banco.UltimaLectura is JsonElement m && m.TryGetProperty("resultados", out var rs) && i >= 0 && i < rs.GetArrayLength() ? Results.Json(rs[i]) : Error("No existe ese resultado en la última lectura.", 404));

/* ================= Mis pruebas (bandeja de envío común) ================= */
app.MapGet("/api/registro", () => Results.Ok(registro.Lista()));
app.MapGet("/api/registro/{id}", (string id) =>
{
    var e = registro.Buscar(id); if (e == null) return Error("No existe esa prueba en esta PC.", 404);
    var ruta = registro.Ruta(id, ".json");
    // Sin las fotos (pesan): la página las pide al trabajo.
    var j = ruta == null ? null : System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllBytes(ruta));
    if (j?["ficha"]?["fotos"] is System.Text.Json.Nodes.JsonArray fs) foreach (var f in fs) f!.AsObject().Remove("datos");
    if (j is System.Text.Json.Nodes.JsonObject o) o.Remove("resultado_754");
    return Results.Ok(new { entrada = e, prueba = j });
});
app.MapPost("/api/registro/{id}/enviar", (string id, ObservacionesDto? d) => Atender(async () => await registro.EnviarConObservaciones(id, d?.Observaciones)));
app.MapPost("/api/registro/{id}/reintentar", (string id) => Atender(async () => await registro.Enviar(id, manual: true)));
app.MapPost("/api/registro/{id}/descartar", (string id, ObservacionesDto? d) => Atender(() => Task.FromResult<object?>(registro.Descartar(id, d?.Motivo))));
app.MapGet("/api/registro/{id}/json", (string id) => registro.Ruta(id, ".json") is string r ? Results.File(r, "application/json", Path.GetFileName(r)) : Error("No existe el archivo.", 404));
app.MapGet("/api/registro/{id}/excel", (string id) => registro.Ruta(id, ".xlsx") is string r ? Results.File(r, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", Path.GetFileName(r)) : Error("No existe el Excel.", 404));

/* ================= Pruebas libres (fase 3, 28-12-2026; docs\PLAN_SENSORES_EN_TAG.md) ================= */
// Se preparan sin tag en los dos bancos, quedan solo en esta PC («sin asociar») y el técnico las asocia a un tag antes de enviarlas.
app.MapPost("/api/presion/libre", (LibreCpDto d) => Atender(async () => await banco.PrepararLibre(d, registro.SiguienteNumeroLibre())));
app.MapPost("/api/temperatura/libre", (LibreTempDto d) => Atender(async () => await temp.PrepararLibre(d, registro.SiguienteNumeroLibre())));
app.MapGet("/api/libres", () => Results.Ok(libres.Lista()));
app.MapGet("/api/libres/{numero}/consultar", (string numero, string? tid) => Atender(async () => await libres.Consultar(numero, tid)));
app.MapPost("/api/libres/{numero}/asociar", (string numero, AsociarLibreDto d) => Atender(async () => await libres.Asociar(numero, d)));
app.MapPost("/api/libres/{numero}/desasociar", (string numero) => Atender(() => Task.FromResult<object?>(libres.Desasociar(numero))));
app.MapPost("/api/libres/{numero}/eliminar", (string numero, EliminarLibreDto d) => Atender(() => Task.FromResult<object?>(libres.Eliminar(numero, d))));

/* ================= Etiquetas (Brady M511; mismo código que la Estación de temperatura) ================= */
// Etiquetadora (fase 1, 16-12-2026): la herramienta general de etiquetas (plantillas de TRAZA, motor compartido, impresora de esta PC).
EtiquetadoraEstacion.Mapear(app, traza, catalogo, datos, etiquetadora.Impresora);
app.MapGet("/api/etiqueta/estado", () => Results.Ok(etiquetadora.Estado()));
app.MapGet("/api/registro/{id}/etiqueta", (string id) =>
{
    var e = registro.Buscar(id); if (e == null) return Error("No existe esa prueba en esta PC.", 404);
    if (e.Estado == "descartada") return Error("La prueba fue descartada: no lleva etiqueta.");
    var d = Etiquetadora.Armar(e);
    // Prueba libre sin asociar (fase 3): la etiqueta lleva su número PL y la serie, si la tiene.
    if (string.IsNullOrWhiteSpace(e.Tag) && e.NumeroLibre is string pl) d = d.Con(pl + (Etiquetadora.SerieDe(e) is { Length: > 0 } sn ? " S/N " + sn : ""), null, null, null);
    return Results.Ok(new { d.Linea1, d.Linea2, d.Linea3, d.Marco, fechaPrueba = (e.Fin ?? e.Inicio).ToString("dd/MM/yyyy"), hoy = DateTime.Now.ToString("dd/MM/yyyy"), tag = e.Tag, tid = e.Tid, simulada = e.Simulada });
});
app.MapGet("/api/etiqueta/vista.png", (HttpContext ctx, string? l1, string? l2, string? l3, bool? marco) =>
{
    try
    {
        var (png, min, legible) = etiquetadora.Png(DatosEtiqueta.Libre(l1, l2, l3, marco ?? true));
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Letra-Minima"] = min.ToString("0.##", CultureInfo.InvariantCulture);
        ctx.Response.Headers["X-Letra-Legible"] = legible ? "1" : "0";
        return Results.File(png, "image/png");
    }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/etiqueta/imprimir", async (ImprimirEtiquetaDto? d) =>
{
    try
    {
        var datosE = DatosEtiqueta.Libre(d?.Linea1, d?.Linea2, d?.Linea3, d?.Marco ?? true);
        await etiquetadora.Imprimir(datosE, d?.Copias ?? 1);
        return Results.Ok(new { impresa = true, impresora = etiquetadora.Impresora, etiqueta = datosE });
    }
    catch (Exception ex) { return Error("No se pudo imprimir la etiqueta: " + ex.Message); }
});

app.Logger.LogInformation("TRAZA Estación {v}: TRAZA en {t}{d}; agente del 754 en {a}; datos en {datos}", ClienteTraza.Version, cfgTraza.Url, traza.Desarrollo ? " (desarrollo)" : "", cfgAgente.Url, datos);
app.Run();

public sealed record ObservacionesDto(string? Observaciones, string? Motivo = null);
