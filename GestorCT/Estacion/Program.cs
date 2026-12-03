// Gestor CT · Estación de prueba (evolución del Monitor del Pozo) · Fluke 9143 Field Metrology Well
// - Comunicación RS-232 con comandos SCPI documentados (Technical Guide 914X, cap. 6).
// - Muestreo periódico, gráfica en tiempo real (Server-Sent Events), estadística metrológica y pruebas por escalones.
// - Modo "Simulado": un modelo térmico responde los mismos comandos SCPI, para probar sin el equipo.
// - Cada prueba se hace sobre un tag y su sensor (o un sensor libre), elegidos del servidor central del Gestor CT.
// - Al terminar, la prueba se guarda primero aquí (JSON + Excel en datos\pruebas) y luego se envía al servidor;
//   solo queda "recibida" cuando el acuse del servidor trae la misma huella SHA-256 (ver Registro en GestorCT.cs).
using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Ports;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;

var builder = WebApplication.CreateBuilder(args);
var ajustesIniciales = builder.Configuration.GetSection("Pozo").Get<Ajustes>() ?? new Ajustes();
var cfgServidor = builder.Configuration.GetSection("Servidor").Get<ConfigServidor>() ?? new ConfigServidor();
var cfgEtiqueta = builder.Configuration.GetSection("Etiqueta").Get<ConfigEtiqueta>() ?? new ConfigEtiqueta();
var raiz = builder.Environment.ContentRootPath;
ajustesIniciales.Datos = Path.GetFullPath(Path.IsPathRooted(ajustesIniciales.Datos) ? ajustesIniciales.Datos : Path.Combine(raiz, ajustesIniciales.Datos));
builder.Services.AddSingleton(new Pozo(ajustesIniciales));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Pozo>());
builder.Services.AddSingleton(cfgServidor);
builder.Services.AddHttpClient("ct", c => { c.BaseAddress = new Uri(cfgServidor.Url.TrimEnd('/') + "/"); c.Timeout = TimeSpan.FromSeconds(cfgServidor.TimeoutS); })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { UseDefaultCredentials = true });
builder.Services.AddSingleton<ServidorCT>();
builder.Services.AddSingleton(sp => new Registro(ajustesIniciales.Datos, sp.GetRequiredService<ServidorCT>(), sp.GetRequiredService<Pozo>(), cfgServidor, sp.GetRequiredService<ILogger<Registro>>()));
builder.Services.AddHostedService(sp => sp.GetRequiredService<Registro>());
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals | System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString;
});

var app = builder.Build();
var pozo = app.Services.GetRequiredService<Pozo>();
var registro = app.Services.GetRequiredService<Registro>();
var srv = app.Services.GetRequiredService<ServidorCT>();
pozo.PruebaTerminada += registro.PruebaTerminada;
var regCal = new RegistroCalibraciones(ajustesIniciales.Datos, srv, () => pozo.AjustesActuales);
pozo.CalibracionTerminada += regCal.Terminada;
app.UseDefaultFiles();
// no-cache: el navegador revalida siempre (ETag) y nunca mezcla HTML viejo con JS nuevo después de una actualización.
app.UseStaticFiles(new StaticFileOptions { OnPrepareResponse = c => c.Context.Response.Headers.CacheControl = "no-cache" });
// Informe de prueba común con el servidor: un solo archivo (GestorCT\Comun\informe.js). Al publicar se copia a "comun\".
app.MapGet("/comun/{archivo}", (HttpContext ctx, string archivo) =>
{
    string? tipo = archivo switch { "informe.js" => "text/javascript; charset=utf-8", "logo-coopelesca-electricidad.png" => "image/png", _ => null };
    if (tipo == null) return Results.NotFound();
    var ruta = new[] { Path.Combine(raiz, "..", "Comun", archivo), Path.Combine(AppContext.BaseDirectory, "comun", archivo) }.Select(Path.GetFullPath).FirstOrDefault(File.Exists);
    ctx.Response.Headers.CacheControl = "no-cache";
    return ruta == null ? Results.NotFound() : Results.File(ruta, tipo);
});

IResult Error(string msg, int status = 400) => Results.Json(new { error = msg }, statusCode: status);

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
// Sensores bajo prueba: catálogo de perfiles y sensor activo (no se puede cambiar durante una prueba).
app.MapGet("/api/sensores", () => Results.Ok(pozo.Sensores()));
app.MapPost("/api/sensores", (CatalogoSensores c) =>
{
    try { return Results.Ok(pozo.GuardarSensores(c)); }
    catch (Exception ex) { return Error(ex.Message); }
});
// Historial: sesiones guardadas en datos\sesiones (solo lectura). El nombre se valida con un patrón estricto (sin rutas).
app.MapGet("/api/sesiones", () => Results.Ok(pozo.ListarSesiones((ini, fin) => registro.Lista()
    .Where(e => e.Inicio >= ini && e.Inicio <= fin).OrderBy(e => e.Inicio)
    .Select(e => (object)new { e.Id, e.Inicio, e.Fin, e.Tag, e.Central, e.Sensor, e.TecnicoNombre, e.Tipo, e.Resultado, e.Estado, e.Simulada }).ToArray())));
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
// Timeout de un punto: el técnico decide seguir esperando o detener (la prueba no se corta sola).

/* ---------- Calibración del pozo (fase 1: verificación y caracterización; no escribe constantes del 9143) ---------- */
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
// Calibración guardada en esta PC, con el patrón del servidor, la verificación de coeficientes y la evaluación (para el informe).
app.MapGet("/api/calibracion/{id}", async (string id) =>
{
    try { return Results.Content((await regCal.Evaluado(id)).ToJsonString(), "application/json"); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/calibracion/{id}/enviar", async (string id) =>
{
    try { return Results.Ok(await regCal.Enviar(id)); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapGet("/api/barrido/resultados.csv", () => Results.File(Encoding.UTF8.GetBytes(pozo.ResultadosCsv()), "text/csv", $"barrido_9143_{DateTime.Now:yyyyMMdd_HHmmss}.csv"));

/* ---------- Gestor CT: trabajo actual (tag + sensor), registro local y puente al servidor central ---------- */
// Trabajo: se fija desde el servidor (tag y sensor instalado, o un sensor libre). Sin trabajo no se inicia ninguna prueba.
app.MapGet("/api/trabajo", () => Results.Ok(pozo.TrabajoActual));
app.MapPost("/api/trabajo", async (TrabajoDto d) =>
{
    try { var t = await srv.ArmarTrabajo(d); pozo.FijarTrabajo(t); return Results.Ok(pozo.Estado()); }
    catch (Exception ex) { return Error(ex.Message); }
});
// Fotos de la ficha del trabajo actual (para verlas en "Preparar prueba" y en la página Prueba).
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
// Registro local de pruebas (datos\pruebas): estado del envío, reintento manual y descarga de Excel / JSON.
app.MapGet("/api/registro", () => Results.Ok(registro.Lista()));
// Enviar: la primera vez lleva las observaciones del técnico (quedan dentro de la prueba); después, reintento manual.
app.MapPost("/api/registro/{id}/enviar", async (string id, ObservacionesDto? d) =>
{
    try { return Results.Ok(await registro.EnviarConObservaciones(id, d?.Observaciones, d?.MotivoFueraRonda)); }
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapPost("/api/registro/{id}/descartar", (string id, ObservacionesDto? d) =>
{
    try { return Results.Ok(registro.Descartar(id, d?.Motivo ?? d?.Observaciones)); }   // el motivo es obligatorio
    catch (Exception ex) { return Error(ex.Message); }
});
app.MapGet("/api/registro/{id}/excel", (string id) =>
{
    var (ruta, nombre) = registro.Archivo(id, ".xlsx");
    return ruta == null ? Results.NotFound(new { error = "No se encuentra el Excel de esa prueba." })
        : Results.File(File.ReadAllBytes(ruta), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", nombre);
});
app.MapGet("/api/registro/{id}/json", (string id) =>
{
    var (ruta, nombre) = registro.Archivo(id, ".json");
    return ruta == null ? Results.NotFound(new { error = "No se encuentra esa prueba." }) : Results.File(File.ReadAllBytes(ruta), "application/json", nombre);
});
/* ---------- Etiqueta del sensor (impresora de etiquetas de Windows, p. ej. Brady M511; ver Etiquetas.cs) ---------- */
// La imprime este proceso en la cola de Windows, sin diálogo. No toca el pozo: se puede imprimir aunque haya una prueba en curso.
var etiquetadora = new Etiquetadora(cfgEtiqueta, app.Services.GetRequiredService<ILogger<Etiquetadora>>());
(EntradaRegistro? e, IResult? error) PruebaParaEtiqueta(string id)
{
    var e = registro.Lista().FirstOrDefault(x => x.Id == id);
    if (e == null) return (null, Error("No existe esa prueba en el registro local.", 404));
    if (e.Estado == "descartada" || e.Terminacion != "completa") return (null, Error("La prueba no está completa o fue descartada: no lleva etiqueta."));
    return (e, null);
}
app.MapGet("/api/etiqueta/estado", () => Results.Ok(etiquetadora.Estado()));
// Valores por defecto de la etiqueta de una prueba, más datos para los atajos del editor (fecha de la prueba, hoy, serie, ID del tag).
app.MapGet("/api/registro/{id}/etiqueta", (string id) =>
{
    var (e, err) = PruebaParaEtiqueta(id); if (err != null) return err;
    var d = Etiquetadora.Armar(e!);
    return Results.Ok(new { d.Linea1, d.Linea2, d.Linea3, d.Marco, fechaPrueba = (e!.Fin ?? e.Inicio).ToString("dd/MM/yyyy"), hoy = DateTime.Now.ToString("dd/MM/yyyy"),
        tag = e.Tag, tid = e.Tid, serie = Etiquetadora.SerieDe(e), simulada = e.Simulada });
});
// Vista previa en vivo del editor: dibuja exactamente lo que se imprimiría. X-Letra-Legible=0 si algún texto quedó muy pequeño.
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
app.MapPost("/api/registro/{id}/etiqueta", async (string id, ImprimirEtiquetaDto? d) =>
{
    var (e, err) = PruebaParaEtiqueta(id); if (err != null) return err;
    try
    {
        // Lo que editó el técnico en el diálogo; lo que no tocó queda con el valor por defecto.
        var datos = Etiquetadora.Armar(e!).Con(d?.Linea1, d?.Linea2, d?.Linea3, d?.Marco);
        await etiquetadora.Imprimir(datos, d?.Copias ?? 1);
        return Results.Ok(new { impresa = true, impresora = etiquetadora.Impresora, etiqueta = datos });
    }
    catch (Exception ex) { return Error("No se pudo imprimir la etiqueta: " + ex.Message); }
});
// Etiqueta sin prueba de por medio: desde la ficha de un tag o de un sensor, o libre. El texto lo arma la página.
app.MapPost("/api/etiqueta/imprimir", async (ImprimirEtiquetaDto? d) =>
{
    try
    {
        var datos = DatosEtiqueta.Libre(d?.Linea1, d?.Linea2, d?.Linea3, d?.Marco ?? true);
        await etiquetadora.Imprimir(datos, d?.Copias ?? 1);
        return Results.Ok(new { impresa = true, impresora = etiquetadora.Impresora, etiqueta = datos });
    }
    catch (Exception ex) { return Error("No se pudo imprimir la etiqueta: " + ex.Message); }
});

// Puente al servidor central: la página de la Estación solo habla con esta PC; desde aquí se llama al servidor
// con la cuenta de Windows de quien usa la Estación. Solo se permiten estas rutas.
string[] rutasCt = ["yo", "centrales", "tags", "sensores", "instalaciones", "pruebas", "tablero", "rondas", "mis-rondas", "sincronizacion", "estacion/version",
    "patrones", "calibraciones-pozo"];
async Task Puente(HttpContext ctx, string ruta)
{
    if (!rutasCt.Any(r => ruta == r || ruta.StartsWith(r + "/"))) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsJsonAsync(new { error = "Ruta no permitida." }); return; }
    if (ctx.Request.Method != "GET" && ruta == "pruebas") { ctx.Response.StatusCode = 403; await ctx.Response.WriteAsJsonAsync(new { error = "Las pruebas se envían solo desde el registro de la Estación." }); return; }
    byte[]? cuerpo = null;
    if (ctx.Request.Method != "GET") { using var ms = new MemoryStream(); await ctx.Request.Body.CopyToAsync(ms); cuerpo = ms.ToArray(); }
    var (status, tipo, bytes) = await srv.Reenviar(ctx.Request.Method, ruta + ctx.Request.QueryString, cuerpo);
    ctx.Response.StatusCode = status; ctx.Response.ContentType = tipo;
    await ctx.Response.Body.WriteAsync(bytes);
}
app.MapGet("/api/ct/{**ruta}", (HttpContext ctx, string ruta) => Puente(ctx, ruta));
app.MapPost("/api/ct/{**ruta}", (HttpContext ctx, string ruta) => Puente(ctx, ruta));
app.MapPut("/api/ct/{**ruta}", (HttpContext ctx, string ruta) => Puente(ctx, ruta));
app.MapGet("/api/ct-info", () => Results.Ok(new { url = cfgServidor.Url, version = ServidorCT.Version, equipo = Environment.MachineName }));

// Tiempo real: Server-Sent Events. Eventos "muestra", "estado" y "aviso".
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

/* =====================================================================================
   Modelos
   ===================================================================================== */
public static class Json
{
    // NaN se envía como "NaN" (estadísticas sin datos suficientes); la página lo trata como "sin valor".
    public static readonly JsonSerializerOptions Op = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
}

public class Ajustes
{
    // Comunicación
    public string Puerto { get; set; } = "COM6";
    public int Baudios { get; set; } = 9600;
    public string Paridad { get; set; } = "None";
    public int BitsDatos { get; set; } = 8;
    public string BitsParada { get; set; } = "One";
    public string Terminador { get; set; } = "CRLF";
    public int TimeoutMs { get; set; } = 1500;
    public bool Simulado { get; set; }
    // Adquisición y estadística
    public int PeriodoMuestreoMs { get; set; } = 2000;
    public double VentanaEstadisticaS { get; set; } = 120;
    public double CriterioEstabilidadC { get; set; } = 0.02;
    public double TiempoEstableS { get; set; } = 60;
    // Metrología (fuentes tipo B)
    public double ExactitudEquipoC { get; set; } = 0.2;
    public double ResolucionC { get; set; } = 0.001;
    public double FactorK { get; set; } = 2.0;
    public double IncertReferenciaC { get; set; } = 0.05;   // U (k=2) del termómetro de referencia, según su certificado
    public double RCableOhm { get; set; } = 0;              // resistencia de cable sin compensar en CH2 (PT100 a 3 hilos), se resta de SENS2
    public double CriterioSensorC { get; set; } = 0.02;     // banda ± del error CH2−CH1 para considerar estabilizado el sensor
    // Seguridad
    public double ConsignaMinC { get; set; } = 30;
    public double ConsignaMaxC { get; set; } = 200;
    public string Datos { get; set; } = "datos";

    public Ajustes Copia() => (Ajustes)MemberwiseClone();

    public void Validar()
    {
        if (PeriodoMuestreoMs < 500 || PeriodoMuestreoMs > 60000) throw new ArgumentException("El periodo de muestreo debe estar entre 500 ms y 60 s.");
        if (VentanaEstadisticaS < 10 || VentanaEstadisticaS > 3600) throw new ArgumentException("La ventana estadística debe estar entre 10 s y 3600 s.");
        if (CriterioEstabilidadC <= 0 || CriterioEstabilidadC > 5) throw new ArgumentException("El criterio de estabilidad debe estar entre 0 y 5 °C.");
        if (TiempoEstableS < 5 || TiempoEstableS > 3600) throw new ArgumentException("El tiempo estable debe estar entre 5 s y 3600 s.");
        if (ConsignaMinC < 0 || ConsignaMaxC > 350 || ConsignaMinC >= ConsignaMaxC) throw new ArgumentException("Límites de consigna inválidos (rango del 9143: hasta 350 °C).");
        if (FactorK <= 0 || FactorK > 5) throw new ArgumentException("Factor de cobertura k inválido.");
        if (IncertReferenciaC < 0 || IncertReferenciaC > 5) throw new ArgumentException("Incertidumbre de la referencia inválida (0–5 °C).");
        if (RCableOhm < 0 || RCableOhm > 20) throw new ArgumentException("Resistencia de cable inválida (0–20 Ω).");
        if (CriterioSensorC < 0.001 || CriterioSensorC > 5) throw new ArgumentException("Criterio de estabilidad del sensor inválido (0,001–5 °C).");
        if (TimeoutMs < 200 || TimeoutMs > 10000) throw new ArgumentException("Timeout fuera de rango (200–10000 ms).");
    }
}

public record ValorDto(double Valor);
public record EncendidoDto(bool Encendido);
public record ComandoDto(string? Comando);

// Ref = canal 1 (termómetro de referencia, °C); Uut = canal 2 (sensor bajo prueba, °C, corregido por cable si aplica);
// RUut = resistencia del canal 2 tal como la mide el equipo (Ω); UutEq = temperatura del canal 2 que calcula el equipo, sin corrección.
public record Muestra(double T, DateTime Hora, double Temp, double Consigna, double Calor, bool EstableEquipo, bool Calentando,
    double Ref = double.NaN, double Uut = double.NaN, double RUut = double.NaN, double UutEq = double.NaN);

public static class Pt100
{
    // IEC 60751, α = 0,00385, t ≥ 0 °C: R = R0 (1 + A t + B t²). R0 = 100 Ω (Pt100) o 1000 Ω (Pt1000).
    const double A = 3.9083e-3, B = -5.775e-7;
    public static double R(double t, double r0 = 100) => r0 * (1 + A * t + B * t * t);
    public static double T(double r, double r0 = 100) => (-A + Math.Sqrt(A * A - 4 * B * (1 - r / r0))) / (2 * B);
}

// Perfil del sensor bajo prueba (CH2). Se guardan varios en datos\sensores.json y uno está activo.
public class PerfilSensor
{
    public string Id { get; set; } = "";
    public string Nombre { get; set; } = "PT100";
    public string Serie { get; set; } = "";
    public double R0 { get; set; } = 100;              // 100 = Pt100, 1000 = Pt1000 (IEC 60751, α = 0,00385)
    public int Hilos { get; set; } = 3;                // 2, 3 o 4
    public double RCableOhm { get; set; }              // resistencia de cable no compensada que se resta de SENS2
    public string ClaseObjetivo { get; set; } = "B";   // AA, A, B o C (IEC 60751), Estándar (interna) o NA
    public string Notas { get; set; } = "";

    public void Validar()
    {
        Nombre = (Nombre ?? "").Trim(); Serie = (Serie ?? "").Trim(); Notas = (Notas ?? "").Trim();
        if (Nombre.Length is < 1 or > 60) throw new ArgumentException("El nombre del sensor debe tener entre 1 y 60 caracteres.");
        if (Serie.Length > 40 || Notas.Length > 300) throw new ArgumentException("Serie (máx. 40) o notas (máx. 300) demasiado largas.");
        if (R0 is not (100.0 or 1000.0)) throw new ArgumentException("Tipo de sensor no soportado (Pt100 o Pt1000).");
        if (Hilos is not (2 or 3 or 4)) throw new ArgumentException("Conexión inválida (2, 3 o 4 hilos).");
        if (Hilos == 4) RCableOhm = 0;   // a 4 hilos la resistencia de los cables no influye
        if (RCableOhm < 0 || RCableOhm > 20) throw new ArgumentException("Resistencia de cable inválida (0–20 Ω).");
        if (ClaseObjetivo is not ("AA" or "A" or "B" or "C" or "Estándar" or "NA")) throw new ArgumentException("Clase objetivo inválida (AA, A, B, C, Estándar o NA).");
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 40) Id = Guid.NewGuid().ToString("N")[..12];
    }
}
public class CatalogoSensores
{
    public string Activo { get; set; } = "";
    public List<PerfilSensor> Perfiles { get; set; } = [];
}

// Comparación del sensor bajo prueba (UUT) contra la referencia, por diferencias muestra a muestra.
public record EstadisticaSensor(
    int N, double MediaRef, double MediaUut, double MediaR, double Error, double DesvEst, double IncertA, double PicoPico,
    double URef, double UResolucion, double UCombinada, double UExpandida, double K,
    double TolAA, double TolA, double TolB, double TolC, string Clase,
    double RCable = 0, bool ErrorEstable = false, double PpErrorReciente = double.NaN);

public record Estadistica(
    int N, double VentanaS, double Media, double DesvEst, double IncertA, double Min, double Max, double PicoPico,
    double Consigna, double Error, double ErrorRelPct, double DerivaCPorMin, double VelocidadCPorMin,
    double UEquipo, double UResolucion, double UEstabilidad, double UCombinada, double UExpandida, double K,
    bool CumpleExactitud, bool EstablePropio, double SegundosEstable, EstadisticaSensor? Sensor = null);

public class ConfigBarrido
{
    public string Modo { get; set; } = "lineal";          // "lineal", "lista" o "rampa" (continua, sin escalones)
    public double VelocidadCPorMin { get; set; } = 1.0;  // solo rampa: velocidad de la consigna (SOUR:RATE del equipo)
    public double Inicio { get; set; } = 50;
    public double Fin { get; set; } = 100;
    public double Paso { get; set; } = 25;
    public string Lista { get; set; } = "";              // "50; 75; 100"
    public bool IdaYVuelta { get; set; }
    public bool EsperarSensor { get; set; } = true;      // además del bloque, esperar a que el error CH2−CH1 se estabilice
    public string Criterio { get; set; } = "ambos";      // "equipo", "propio" o "ambos"
    public double RegistroS { get; set; } = 120;         // tiempo de registro una vez estable
    public double TimeoutMin { get; set; } = 30;         // máximo de espera por punto
    public string AlTerminar { get; set; } = "mantener"; // "mantener", "apagar" o "consigna"
    public double ConsignaFinal { get; set; } = 30;
}

// TInicioS: instante (s de sesión) en que empezó la grada. AsentBloqueS / AsentSensorS: tiempo de asentamiento calculado
// al final de la grada = desde TInicioS hasta que la señal entra y ya no sale de ±banda alrededor de su valor final.
public record ResultadoPunto(
    int Indice, double Consigna, DateTime Inicio, DateTime Estable, DateTime Fin, double SegundosHastaEstable,
    Estadistica Est, double TInicioS = double.NaN, double AsentBloqueS = double.NaN, double AsentSensorS = double.NaN);

public class EstadoBarrido
{
    public bool Activo { get; set; }
    public string Fase { get; set; } = "inactivo";       // inactivo, calentando, estabilizando, registrando, terminado, detenido, error
    public string Mensaje { get; set; } = "";
    public double[] Puntos { get; set; } = [];
    public int Actual { get; set; } = -1;
    public DateTime? InicioPunto { get; set; }
    public DateTime? InicioRegistro { get; set; }
    public double RegistroS { get; set; }
    public List<ResultadoPunto> Resultados { get; set; } = [];
    // Revisión de la referencia (CH1): avisos al iniciar (configuración del 9143) y de los puntos donde se separó del bloque.
    public List<string> AvisosReferencia { get; set; } = [];
    public double?[]? CoefReferencia { get; set; }      // R0, α, δ, β que tenía cargados el 9143 (solo con CVD)
    public ConfigBarrido? Config { get; set; }
    public PerfilSensor? Sensor { get; set; }            // sensor con el que se hizo la prueba
    public Trabajo? Trabajo { get; set; }                // tag y sensor del servidor (Gestor CT)
    public string? Id { get; set; }                      // id (GUID) con el que la prueba se registra y se envía al servidor
    // 28-11-2026: si un punto no se estabiliza en el timeout, la prueba NO se corta: solo se avisa (texto del aviso) y se sigue esperando.
    public string? Pregunta { get; set; }
    // Rampa en curso, para dibujar la consigna ideal: T(t) = Desde ± Velocidad·(t − T0)/60, acotada en Hacia.
    public DateTime? Inicio { get; set; }
    public DateTime? Fin { get; set; }
    public double? RampaT0 { get; set; }
    public double RampaDesde { get; set; }
    public double RampaHacia { get; set; }
}

/* =====================================================================================
   Transporte: serie real o simulador, ambos hablan SCPI
   ===================================================================================== */
public interface ITransporte : IDisposable
{
    string Consultar(string cmd);
    void Enviar(string cmd);
}

public sealed class TransporteSerie : ITransporte
{
    readonly SerialPort sp;
    readonly string term;
    public TransporteSerie(Ajustes a)
    {
        term = a.Terminador switch { "CR" => "\r", "LF" => "\n", _ => "\r\n" };
        sp = new SerialPort(a.Puerto, a.Baudios, Enum.Parse<Parity>(a.Paridad, true), a.BitsDatos, Enum.Parse<StopBits>(a.BitsParada, true))
        {
            Handshake = Handshake.None, ReadTimeout = a.TimeoutMs, WriteTimeout = a.TimeoutMs, NewLine = "\r", Encoding = Encoding.ASCII
        };
        sp.Open();
        sp.DiscardInBuffer();
    }
    public string Consultar(string cmd)
    {
        sp.DiscardInBuffer();
        sp.Write(cmd + term);
        try { return sp.ReadLine().Trim(); }
        catch (TimeoutException) { throw new TimeoutException($"Sin respuesta a '{cmd}' (timeout {sp.ReadTimeout} ms). Revise cable, puerto y velocidad."); }
    }
    public void Enviar(string cmd) { sp.Write(cmd + term); Thread.Sleep(150); }
    public void Dispose() { try { if (sp.IsOpen) sp.Close(); } catch { } sp.Dispose(); }
}

/* =====================================================================================
   Simulador del 9143 con electrónica de proceso: bloque, referencia (CH1) y PT100 bajo prueba (CH2).
   Responde los mismos comandos SCPI que el equipo real, incluso su forma de fallar: un comando
   desconocido NO responde (timeout) y deja el error en la cola de SYST:ERR?.
   Todos los parámetros se cambian en vivo desde la interfaz (/api/simulador).
   ===================================================================================== */
public class ConfigSim
{
    public string Preset { get; set; } = "real";
    // Tiempo
    public double Aceleracion { get; set; } = 1;            // multiplica la dinámica térmica (no la rampa SOUR:RATE ni el muestreo)
    // Pozo
    public double AmbienteC { get; set; } = 24;
    public double CalentamientoMaxCMin { get; set; } = 20;  // velocidad máxima de calentamiento
    public double EnfriamientoCMin { get; set; } = 0.03;    // enfriamiento por cada °C sobre el ambiente (°C/min por °C)
    public double TauControlS { get; set; } = 55;           // constante de acercamiento final a la consigna
    public double RuidoBloqueC { get; set; } = 0.0025;      // σ de la lectura del bloque
    // Referencia CH1
    public double RefOffsetC { get; set; } = 0;             // error fijo de la referencia
    public double RefInmersionPct { get; set; } = 0;        // pérdida por inmersión: −pct % de (T − ambiente)
    public double RefTauS { get; set; } = 8;
    public double RuidoRefC { get; set; } = 0.002;
    // PT100 bajo prueba CH2
    public double UutR0 { get; set; } = 100;                // R a 0 °C (ideal 100 Ω)
    public double UutAlfaPct { get; set; } = 0;             // desviación de la pendiente α respecto de 0,00385 (%)
    public double UutRCable { get; set; } = 0;              // resistencia de un cable no compensado (3 hilos), Ω
    public double UutTauS { get; set; } = 45;
    public double UutHisteresisC { get; set; } = 0;         // diferencia subiendo vs bajando
    public double UutInmersionPct { get; set; } = 0;
    public double RuidoUutC { get; set; } = 0.003;
    // Bloque (para practicar la calibración del pozo): error de la indicación de la pantalla respecto de la temperatura real
    // del bloque (lineal entre 33 y 350 °C), histéresis (subiendo vs bajando) y gradiente axial (t a 40 mm − t al fondo, a 350 °C).
    public double DispErr33C { get; set; } = 0;
    public double DispErr350C { get; set; } = 0;
    public double BloqueHisteresisC { get; set; } = 0;
    public double GradAxial350C { get; set; } = 0;
    // Fallas
    // Referencia mal configurada como el 28-11-2026: el 9143 en ITS-90 (I90) con una Pt100 común lee ~1,95 % de menos (se ve al reconectar).
    public bool ReferenciaI90 { get; set; }
    public bool FallaSensorAbierto { get; set; }
    public bool FallaComunicacion { get; set; }

    public ConfigSim Copia() => (ConfigSim)MemberwiseClone();
    public void Validar()
    {
        if (Aceleracion < 1 || Aceleracion > 60) throw new ArgumentException("Aceleración entre ×1 y ×60.");
        if (AmbienteC < 0 || AmbienteC > 40) throw new ArgumentException("Ambiente entre 0 y 40 °C.");
        if (CalentamientoMaxCMin <= 0 || CalentamientoMaxCMin > 100) throw new ArgumentException("Calentamiento máximo inválido.");
        if (UutR0 < 90 || UutR0 > 110) throw new ArgumentException("R0 del PT100 entre 90 y 110 Ω.");
        if (Math.Abs(UutAlfaPct) > 20) throw new ArgumentException("Desviación de α entre −20 % y +20 %.");
        if (UutRCable < 0 || UutRCable > 20) throw new ArgumentException("Resistencia de cable entre 0 y 20 Ω.");
        if (RefTauS < 0.1 || UutTauS < 0.1 || TauControlS < 1) throw new ArgumentException("Constantes de tiempo demasiado pequeñas.");
        if (Math.Abs(DispErr33C) > 3 || Math.Abs(DispErr350C) > 3 || Math.Abs(BloqueHisteresisC) > 1 || Math.Abs(GradAxial350C) > 3)
            throw new ArgumentException("Errores del bloque simulado fuera de rango (indicación ±3 °C, histéresis ±1 °C, gradiente ±3 °C).");
    }

    // Escenarios listos. "real" reproduce lo medido el 16/11/2026 (PT100 de 3 hilos):
    // contra la temperatura del BLOQUE, la R del PT100 sobra ≈0,86 Ω a 35 °C y ≈0,90 Ω a 100 °C → casi constante = cable sin
    // compensar (~0,88 Ω), α normal. La referencia CH1 lee ≈1,9 °C bajo a 100 °C → pérdida por inmersión ≈2,5 % de (T − amb).
    public static ConfigSim DePreset(string p, ConfigSim actual)
    {
        var c = new ConfigSim { Preset = p, Aceleracion = actual.Aceleracion, AmbienteC = actual.AmbienteC };
        switch (p)
        {
            case "ideal": c.UutTauS = 20; c.RuidoUutC = 0.002; break;
            case "claseA": c.UutR0 = 100.03; c.UutAlfaPct = 0.15; c.UutHisteresisC = 0.02; break;
            case "claseB": c.UutR0 = 100.08; c.UutAlfaPct = 0.5; c.UutHisteresisC = 0.05; c.UutTauS = 60; break;
            case "fuera": c.UutR0 = 100.4; c.UutAlfaPct = 1.5; c.UutHisteresisC = 0.15; c.UutTauS = 90; break;
            case "real": c.UutRCable = 0.88; c.RefInmersionPct = 2.5; c.UutTauS = 60; break;
            // Para practicar la calibración del pozo: pantalla con error creciente, algo de histéresis y gradiente axial.
            case "pozo": c.DispErr33C = 0.04; c.DispErr350C = -0.14; c.BloqueHisteresisC = 0.02; c.GradAxial350C = -0.12; c.UutTauS = 20; break;
            default: throw new ArgumentException("Escenario desconocido.");
        }
        return c;
    }
}

public sealed class Simulador(Func<ConfigSim> cfg) : ITransporte
{
    double temp = double.NaN, consigna = 25, calor, rate = 200, spEf = 25, tasaC;   // tasaC: °C/s del bloque
    double refT, uutT;
    bool salida, estable;
    double segEstable;
    double posRefMm;          // posición de la sonda de referencia sobre el fondo del pozo (0 = al fondo); la mueve el operador
    int dirUltima = 1;        // sentido del último cambio de consigna (+1 subiendo, −1 bajando): histéresis del bloque
    // Constantes de calibración del 9143 simulado (solo lectura desde la Estación en esta versión).
    readonly Dictionary<string, string> constantes = new()
    {
        ["SOUR:SENS:CAL:PAR1?"] = "0.110", ["SOUR:SENS:CAL:PAR2?"] = "-0.050", ["SOUR:SENS:CAL:PAR3?"] = "0.320",
        ["SOUR:SENS:CAL:GRAD1?"] = "1.20", ["SOUR:SENS:CAL:GRAD2?"] = "0.85", ["SOUR:SENS:CAL:GRAD3?"] = "0.40",
        ["SENS1:CAL:PAR1?"] = "0.0012", ["SENS1:CAL:PAR2?"] = "-0.0030",
        ["CAL:DATE:UNIT?"] = "2025,11,04", ["CAL:DATE:MOD?"] = "2025,11,04",
        ["CALC1:CONV:PAR:VAL? R0"] = "100.0213", ["CALC1:CONV:PAR:VAL? AL"] = "0.00392614",
        ["CALC1:CONV:PAR:VAL? DE"] = "1.49271", ["CALC1:CONV:PAR:VAL? BE"] = "0",
    };
    public void PosicionReferencia(double mm) => posRefMm = Math.Clamp(mm, 0, 100);
    // Error de la pantalla respecto del bloque real: lineal entre 33 y 350 °C, más la histéresis según el sentido del último cambio.
    double DErr(ConfigSim c, double t) => c.DispErr33C + (c.DispErr350C - c.DispErr33C) * (t - 33) / 317 + dirUltima * c.BloqueHisteresisC / 2;
    DateTime ultimo = DateTime.UtcNow;
    readonly Random rnd = new();
    readonly Queue<string> errores = new();
    static readonly CultureInfo ci = CultureInfo.InvariantCulture;

    public void Reiniciar() { temp = double.NaN; salida = false; consigna = 25; spEf = 25; rate = 200; errores.Clear(); }

    void Avanzar()
    {
        var c = cfg();
        if (double.IsNaN(temp)) { temp = refT = uutT = c.AmbienteC; spEf = consigna; }
        var ahora = DateTime.UtcNow;
        var dtReal = Math.Min((ahora - ultimo).TotalSeconds, 5); ultimo = ahora;
        if (dtReal <= 0) return;
        // La rampa de consigna (SOUR:RATE) corre en tiempo real, igual que en el equipo.
        var paso = rate * dtReal / 60;
        spEf = Math.Abs(consigna - spEf) <= paso ? consigna : spEf + Math.Sign(consigna - spEf) * paso;
        // La dinámica térmica se integra en subpasos de ≤0,5 s de tiempo simulado.
        var dtSim = dtReal * c.Aceleracion;
        var n = (int)Math.Ceiling(dtSim / 0.5);
        var h = dtSim / n;
        for (var i = 0; i < n; i++)
        {
            var enfr = c.EnfriamientoCMin / 60 * (temp - c.AmbienteC);        // °C/s perdidos hacia el ambiente
            double tasa;
            if (salida)
            {
                var dif = spEf - (temp + DErr(c, temp));                          // el control lleva la PANTALLA a la consigna
                tasa = dif / c.TauControlS;                                      // acercamiento exponencial, sin sobrepaso
                tasa = Math.Clamp(tasa, -enfr, c.CalentamientoMaxCMin / 60);   // no puede enfriar más rápido que la pérdida natural
                calor = Math.Clamp((tasa + enfr) / (c.CalentamientoMaxCMin / 60) * 100, 0, 100);
            }
            else { tasa = -enfr; calor = 0; }
            temp += tasa * h; tasaC = tasa;
            refT += (temp - refT) * (1 - Math.Exp(-h / c.RefTauS));
            uutT += (temp - uutT) * (1 - Math.Exp(-h / c.UutTauS));
            var cerca = salida && Math.Abs(temp + DErr(c, temp) - consigna) < 0.05 && Math.Abs(tasa) < 0.0005 && Math.Abs(spEf - consigna) < 1e-9;
            segEstable = cerca ? segEstable + h : 0;
        }
        estable = segEstable > 30 * Math.Max(1, c.Aceleracion / 4);
    }
    double Ruido(double s) { var u1 = 1 - rnd.NextDouble(); var u2 = rnd.NextDouble(); return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2) * s; }

    // Lecturas de los canales según el modelo de error configurado.
    // La referencia mide el bloque REAL; si el operador la sube, mide el gradiente axial (proporcional a T − ambiente y a la altura).
    double RefC(ConfigSim c) => (refT + c.RefOffsetC - c.RefInmersionPct / 100 * (refT - c.AmbienteC)
                                + c.GradAxial350C * (refT - c.AmbienteC) / (350 - c.AmbienteC) * posRefMm / 40) * (c.ReferenciaI90 ? 0.9805 : 1) + Ruido(c.RuidoRefC);
    double UutVerdC(ConfigSim c) => uutT - c.UutInmersionPct / 100 * (uutT - c.AmbienteC)
                                     + (tasaC > 1e-4 ? -1 : tasaC < -1e-4 ? 1 : 0) * c.UutHisteresisC / 2;   // retrasa en el sentido del cambio
    double UutR(ConfigSim c)
    {
        var t = UutVerdC(c) + Ruido(c.RuidoUutC);
        const double A = 3.9083e-3, B = -5.775e-7;
        return c.UutR0 * (1 + A * (1 + c.UutAlfaPct / 100) * t + B * t * t) + c.UutRCable;
    }

    public string Consultar(string cmd)
    {
        var c = cfg();
        Thread.Sleep(40);
        if (c.FallaComunicacion) { Thread.Sleep(300); throw new TimeoutException($"Sin respuesta a '{cmd}' (falla de comunicación simulada)."); }
        Avanzar();
        var k = cmd.Trim().ToUpperInvariant();
        const string Abierto = "9.9E+37";   // circuito abierto: lectura fuera de rango (respuesta real del equipo sin verificar)
        string? r = k switch
        {
            "*IDN?" => "FLUKE,9143,SIMULADO,1.36/1.35",
            "*OPT?" => "1",
            "SOUR:SENS:DATA?" => (temp + DErr(c, temp) + Ruido(c.RuidoBloqueC)).ToString("F3", ci),
            "SOUR:SPO?" => consigna.ToString("F2", ci),
            "SOUR:RATE?" => rate.ToString("F1", ci),
            "OUTP:STAT?" => salida ? "1" : "0",
            "OUTP1:DATA?" => calor.ToString("F1", ci),
            "SOUR:STAB:TEST?" => estable ? "1" : "0",
            "UNIT:TEMP?" => "C",
            "SOUR:PROT:SCUT:LEV?" => "365",
            "SOUR:PROT:HCUT?" => "372",
            "SYST:ERR?" => errores.Count > 0 ? errores.Dequeue() : "0,\"No error\"",
            "CALC1:DATA?" or "READ?" or "FETC?" => RefC(c).ToString("F3", ci),
            "SENS1:DATA?" => Pt100.R(RefC(c)).ToString("F4", ci),
            "CALC2:DATA?" => c.FallaSensorAbierto ? Abierto : Pt100.T(UutR(c)).ToString("F2", ci),   // el equipo convierte con PT_A385 estándar
            "SENS2:DATA?" => c.FallaSensorAbierto ? Abierto : UutR(c).ToString("F4", ci),
            "CALC1:CONV:NAME?" => c.ReferenciaI90 ? "I90" : "CVD",
            "CALC1:CONV:SNUM?" => "SIM-REF",
            "CALC2:CONV:NAME?" => "PT_A385",
            _ => constantes.TryGetValue(k, out var cv) ? cv : null
        };
        if (r != null) return r;
        // Como el equipo real: comando desconocido = sin respuesta y error en la cola.
        errores.Enqueue(k.Contains(':') ? "-114,\"Header suffix out of range\"" : "-100,\"Command error\"");
        Thread.Sleep(300);
        throw new TimeoutException($"Sin respuesta a '{cmd}' (comando no reconocido por el equipo).");
    }
    public void Enviar(string cmd)
    {
        if (cfg().FallaComunicacion) return;   // el equipo no escucha: la verificación por lectura fallará
        Avanzar();
        var p = cmd.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var k = p[0].ToUpperInvariant();
        double v = double.NaN;
        var hayValor = p.Length > 1 && double.TryParse(p[1], NumberStyles.Float, ci, out v);
        if (k == "SOUR:SPO" && hayValor) { if (Math.Abs(v - consigna) > 1e-9) dirUltima = v > consigna ? 1 : -1; consigna = v; segEstable = 0; estable = false; }
        else if (k == "SOUR:RATE" && hayValor) { rate = v; }
        else if (k == "OUTP:STAT" && p.Length > 1) { salida = p[1].Trim() == "1"; segEstable = 0; estable = false; if (salida) spEf = temp; }
        else if (k == "*CLS") errores.Clear();
        else errores.Enqueue("-100,\"Command error\"");
    }
    public void Dispose() { }
}

/* =====================================================================================
   Servicio principal
   ===================================================================================== */
public sealed partial class Pozo(Ajustes ajustesIniciales) : BackgroundService
{
    Ajustes aj = ajustesIniciales;
    ITransporte? tr;
    readonly SemaphoreSlim bus = new(1, 1);
    readonly object lk = new();
    readonly List<Muestra> buf = [];
    const int MaxMuestras = 200_000;
    DateTime inicioSesion = DateTime.Now;
    string? archivoSesion;
    string idn = "", ultimoError = "";
    double corteSoft = double.NaN, corteHard = double.NaN;
    DateTime? estableDesde;
    readonly ConcurrentDictionary<Guid, Channel<string>> subs = new();
    EstadoBarrido barrido = new();
    CancellationTokenSource? ctsBarrido;
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;

    public bool Conectado => tr != null;

    /* ---------- Configuración del simulador (persistida en datos\simulador.json) ---------- */
    ConfigSim? _simCfg;
    ConfigSim simCfg
    {
        get
        {
            if (_simCfg != null) return _simCfg;
            try { var f = Path.Combine(aj.Datos, "simulador.json"); if (File.Exists(f)) _simCfg = JsonSerializer.Deserialize<ConfigSim>(File.ReadAllText(f), Json.Op); } catch { }
            return _simCfg ??= ConfigSim.DePreset("real", new ConfigSim());
        }
    }
    public ConfigSim Simulador() => simCfg;

    /* ---------- Sensores bajo prueba (persistidos en datos\sensores.json) ---------- */
    CatalogoSensores? _sensores;
    CatalogoSensores sensores
    {
        get
        {
            if (_sensores != null) return _sensores;
            try { var f = Path.Combine(aj.Datos, "sensores.json"); if (File.Exists(f)) _sensores = JsonSerializer.Deserialize<CatalogoSensores>(File.ReadAllText(f), Json.Op); } catch { }
            if (_sensores == null || _sensores.Perfiles.Count == 0)
                _sensores = new CatalogoSensores { Perfiles = [new PerfilSensor { Id = "pt100-3h", Nombre = "PT100 genérico · 3 hilos", RCableOhm = aj.RCableOhm }] };
            foreach (var p in _sensores.Perfiles) p.Validar();
            if (!_sensores.Perfiles.Any(p => p.Id == _sensores.Activo)) _sensores.Activo = _sensores.Perfiles[0].Id;
            return _sensores;
        }
    }
    // El sensor bajo prueba es el del trabajo elegido en el servidor (tag + sensor instalado, o sensor libre).
    // Sin trabajo se usa el perfil genérico local solo para monitorear; no se puede iniciar una prueba.
    public PerfilSensor SensorActivo => trabajo?.Perfil ?? sensores.Perfiles.First(p => p.Id == sensores.Activo);
    Trabajo? trabajo;
    public Trabajo? TrabajoActual => trabajo;
    public void FijarTrabajo(Trabajo? t)
    {
        if (barrido.Activo) throw new InvalidOperationException("Hay una prueba en curso: el tag y el sensor no se pueden cambiar hasta que termine.");
        trabajo = t;
        var a = aj.Copia(); a.RCableOhm = SensorActivo.RCableOhm; aj = a;
        Aviso("info", t == null ? "Sin tag ni sensor seleccionados." : t.Libre ? $"Prueba libre: sensor {t.Perfil.Nombre} · serie {t.Perfil.Serie}" : $"Trabajando en {t.Tag}: sensor {t.Perfil.Nombre} · serie {t.Perfil.Serie}");
        Publicar("estado", Estado());
    }
    // Al terminar una prueba (con al menos una grada) se entrega todo al Registro, que la guarda y la envía al servidor.
    public event Action<PruebaCerrada>? PruebaTerminada;
    public void Emitir(string evento, object datos) => Publicar(evento, datos);
    public CatalogoSensores Sensores() => sensores;
    public CatalogoSensores GuardarSensores(CatalogoSensores c)
    {
        if (barrido.Activo) throw new InvalidOperationException("Hay una prueba en curso: el sensor no se puede cambiar hasta que termine.");
        if (c.Perfiles == null || c.Perfiles.Count == 0) throw new ArgumentException("Debe existir al menos un sensor.");
        if (c.Perfiles.Count > 100) throw new ArgumentException("Máximo 100 sensores.");
        foreach (var p in c.Perfiles) p.Validar();
        if (c.Perfiles.Select(p => p.Id).Distinct().Count() != c.Perfiles.Count) throw new ArgumentException("Identificadores de sensor repetidos.");
        if (!c.Perfiles.Any(p => p.Id == c.Activo)) c.Activo = c.Perfiles[0].Id;
        _sensores = c;
        try { Directory.CreateDirectory(aj.Datos); File.WriteAllText(Path.Combine(aj.Datos, "sensores.json"), JsonSerializer.Serialize(c, Json.Op)); } catch { }
        var a = aj.Copia(); a.RCableOhm = SensorActivo.RCableOhm; aj = a;
        Publicar("estado", Estado());
        return c;
    }
    public ConfigSim AplicarSimulador(ConfigSim c, string? preset)
    {
        var n = string.IsNullOrEmpty(preset) ? c.Copia() : ConfigSim.DePreset(preset, c);
        n.Validar();
        _simCfg = n;
        try { Directory.CreateDirectory(aj.Datos); File.WriteAllText(Path.Combine(aj.Datos, "simulador.json"), JsonSerializer.Serialize(n, Json.Op)); } catch { }
        if (aj.Simulado && tr != null) Aviso("info", $"Simulador actualizado (escenario: {n.Preset}, aceleración ×{n.Aceleracion:0})");
        return n;
    }
    public async Task ReiniciarSimulador()
    {
        if (tr is not global::Simulador s) throw new InvalidOperationException("Solo disponible conectado en modo simulado.");
        DetenerBarrido();
        await bus.WaitAsync(); try { s.Reiniciar(); } finally { bus.Release(); }
        NuevaSesion();
        Aviso("ok", "Simulador reiniciado: pozo a temperatura ambiente, calentamiento apagado.");
    }

    /* ---------- Suscripciones SSE ---------- */
    public (Guid, Channel<string>) Suscribir()
    {
        var ch = Channel.CreateBounded<string>(new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropOldest });
        var id = Guid.NewGuid(); subs[id] = ch; return (id, ch);
    }
    public void Desuscribir(Guid id) { if (subs.TryRemove(id, out var ch)) ch.Writer.TryComplete(); }
    void Publicar(string evento, object datos)
    {
        var msg = $"event: {evento}\ndata: {JsonSerializer.Serialize(datos, Json.Op)}\n\n";
        foreach (var ch in subs.Values) ch.Writer.TryWrite(msg);
    }
    void Aviso(string nivel, string texto) => Publicar("aviso", new { nivel, texto, hora = DateTime.Now });

    /* ---------- Acceso al bus (un comando a la vez) ---------- */
    public async Task<string> Consultar(string cmd)
    {
        await bus.WaitAsync();
        try { if (tr == null) throw new InvalidOperationException("No hay conexión con el pozo."); return tr.Consultar(cmd); }
        finally { bus.Release(); }
    }
    async Task Enviar(string cmd)
    {
        await bus.WaitAsync();
        try { if (tr == null) throw new InvalidOperationException("No hay conexión con el pozo."); tr.Enviar(cmd); }
        finally { bus.Release(); }
    }
    static double Num(string s) => double.TryParse(s.Split(',')[0].Trim(), NumberStyles.Float, CI, out var v) ? v : double.NaN;

    /* ---------- Conexión ---------- */
    public async Task Conectar(Ajustes nuevos)
    {
        // Conectar primero desconecta: con una prueba en curso eso la cortaría. Se rechaza; hay que detenerla antes.
        if (barrido.Activo) throw new InvalidOperationException("Hay una prueba en curso: deténgala antes de volver a conectar el pozo.");
        if (cal.Activo) throw new InvalidOperationException("Hay una calibración del pozo en curso: deténgala antes de volver a conectar el pozo.");
        nuevos.Datos = aj.Datos;
        nuevos.RCableOhm = SensorActivo.RCableOhm;   // la corrección de cable la define el sensor activo
        nuevos.Validar();
        await Desconectar();
        await bus.WaitAsync();
        try
        {
            tr = nuevos.Simulado ? new Simulador(() => simCfg) : new TransporteSerie(nuevos);
            try
            {
                idn = tr.Consultar("*IDN?");
                if (!idn.Contains("FLUKE", StringComparison.OrdinalIgnoreCase)) throw new IOException($"Respuesta inesperada a *IDN?: '{idn}'");
                tr.Enviar("*CLS");
                corteSoft = Num(tr.Consultar("SOUR:PROT:SCUT:LEV?"));
                corteHard = Num(tr.Consultar("SOUR:PROT:HCUT?"));
                DetectarCanales(tr);
            }
            catch { tr.Dispose(); tr = null; throw; }
            aj = nuevos;
        }
        finally { bus.Release(); }
        NuevaSesion();
        Aviso("ok", $"Conectado: {idn} ({(aj.Simulado ? "simulado" : $"{aj.Puerto} {aj.Baudios} bps")})");
        foreach (var a in refAvisos) Aviso("warn", a);
        Publicar("estado", Estado());
    }

    // Electrónica de proceso (-P): canal 1 = referencia (CALC1), canal 2 = sensor bajo prueba (CALC2 / SENS2).
    // Un comando no soportado no tiene respuesta (timeout), así que se prueba una vez al conectar y se limpia la cola de errores.
    bool proceso;
    string ch1Conv = "", ch1Serie = "", ch2Conv = "";
    double ch1R0 = double.NaN, ch1Alfa = double.NaN, ch1Delta = double.NaN, ch1Beta = double.NaN;
    List<string> refAvisos = [];
    void DetectarCanales(ITransporte t)
    {
        proceso = false; ch1Conv = ch1Serie = ch2Conv = ""; ch1R0 = ch1Alfa = ch1Delta = ch1Beta = double.NaN;
        try
        {
            proceso = !double.IsNaN(Num(t.Consultar("CALC2:DATA?")));
            if (proceso)
            {
                ch1Conv = t.Consultar("CALC1:CONV:NAME?");
                ch1Serie = t.Consultar("CALC1:CONV:SNUM?");
                ch2Conv = t.Consultar("CALC2:CONV:NAME?");
                if (ch1Conv.Trim().Equals("CVD", StringComparison.OrdinalIgnoreCase))
                {
                    ch1R0 = Num(t.Consultar("CALC1:CONV:PAR:VAL? R0")); ch1Alfa = Num(t.Consultar("CALC1:CONV:PAR:VAL? AL"));
                    ch1Delta = Num(t.Consultar("CALC1:CONV:PAR:VAL? DE")); ch1Beta = Num(t.Consultar("CALC1:CONV:PAR:VAL? BE"));
                }
            }
        }
        catch (TimeoutException) { }
        try { for (var i = 0; i < 5 && !t.Consultar("SYST:ERR?").StartsWith("0"); i++) { } } catch (TimeoutException) { }
        refAvisos = proceso ? RevisarReferencia(ch1Conv, ch1R0, ch1Alfa) : [];
    }

    /* Revisión de la sonda de referencia (CH1) al conectar. El 28-11-2026 el 9143 estaba en ITS-90 (I90) con una sonda
       Pt100 común: la referencia leyó ~2 % de menos (−1,9 °C a 100 °C) y tres sensores salieron «no cumple» sin serlo. */
    public static List<string> RevisarReferencia(string conv, double r0, double alfa)
    {
        var l = new List<string>();
        var c = (conv ?? "").Trim().ToUpperInvariant();
        if (c.Contains("I90") || c.Contains("ITS"))
            l.Add("La referencia (CH1) está en ITS-90 (I90). Esa conversión es para sondas de platino puro; con una sonda Pt100 común lee " +
                  "alrededor de 2 % de menos (≈ −1,9 °C a 100 °C) y los errores de los sensores salen mal. Si la sonda es Pt100, en el 9143 " +
                  "(CONFIG. SONDA REFERENCIA) ponga el tipo CVD con los coeficientes de su certificado.");
        else if (c == "CVD" && double.IsFinite(r0) && double.IsFinite(alfa) && Math.Abs(r0 - 100) < 0.00005 && Math.Abs(alfa - 0.00385055) < 0.00000001)
            l.Add("La referencia (CH1) usa los coeficientes genéricos de la norma (R0 = 100,0000 Ω, α = 0,00385055), no los del certificado " +
                  "de la sonda. Puede errar varias décimas de grado y la prueba pierde trazabilidad: cargue en el 9143 los coeficientes del certificado vigente.");
        return l;
    }
    static double? Nn(double v) => double.IsFinite(v) ? v : null;
    // Referencia − bloque admisible en un punto estable: el doble de la exactitud del bloque (Fluke: ±0,2 °C → 0,4 °C).
    double UmbralRefBloque => Math.Max(0.3, 2 * aj.ExactitudEquipoC);

    public async Task Desconectar()
    {
        DetenerBarrido(); DetenerCalibracion();
        await bus.WaitAsync();
        try { tr?.Dispose(); tr = null; idn = ""; }
        finally { bus.Release(); }
        Publicar("estado", Estado());
    }

    public void ActualizarAjustes(Ajustes n)
    {
        var c = aj.Copia();
        c.PeriodoMuestreoMs = n.PeriodoMuestreoMs; c.VentanaEstadisticaS = n.VentanaEstadisticaS;
        c.CriterioEstabilidadC = n.CriterioEstabilidadC; c.TiempoEstableS = n.TiempoEstableS;
        c.ExactitudEquipoC = n.ExactitudEquipoC; c.ResolucionC = n.ResolucionC; c.FactorK = n.FactorK; c.IncertReferenciaC = n.IncertReferenciaC;
        c.CriterioSensorC = n.CriterioSensorC;   // RCableOhm no: viene del sensor activo
        c.ConsignaMinC = n.ConsignaMinC; c.ConsignaMaxC = n.ConsignaMaxC;
        c.Validar();
        aj = c;
        Publicar("estado", Estado());
    }

    /* ---------- Control ---------- */
    public async Task FijarConsigna(double v)
    {
        if (double.IsNaN(v) || v < aj.ConsignaMinC || v > aj.ConsignaMaxC)
            throw new ArgumentException($"Consigna fuera de los límites configurados ({aj.ConsignaMinC}–{aj.ConsignaMaxC} °C).");
        if (!double.IsNaN(corteSoft) && v >= corteSoft) throw new ArgumentException($"La consigna supera el corte por software del equipo ({corteSoft} °C).");
        await Enviar("SOUR:SPO " + v.ToString("F2", CI));
        var leida = Num(await Consultar("SOUR:SPO?"));
        if (Math.Abs(leida - v) > 0.01) throw new IOException($"El equipo no confirmó la consigna (leída {leida}).");
        estableDesde = null;
        Aviso("info", $"Consigna fijada en {v:F2} °C");
    }

    public async Task FijarCalentamiento(bool on)
    {
        await Enviar("OUTP:STAT " + (on ? "1" : "0"));
        var leido = (await Consultar("OUTP:STAT?")).Trim();
        if (leido != (on ? "1" : "0")) throw new IOException($"El equipo no confirmó el calentamiento (leído '{leido}').");
        Aviso(on ? "info" : "ok", on ? "Calentamiento ENCENDIDO" : "Calentamiento apagado");
    }

    /* ---------- Muestreo ---------- */
    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            var t0 = DateTime.UtcNow;
            if (tr != null)
            {
                try
                {
                    double temp, sp, calor, rf = double.NaN, uut = double.NaN, rUut = double.NaN; bool est, sal;
                    await bus.WaitAsync(stop);
                    try
                    {
                        if (tr == null) continue;
                        temp = Num(tr.Consultar("SOUR:SENS:DATA?"));
                        sp = Num(tr.Consultar("SOUR:SPO?"));
                        calor = Num(tr.Consultar("OUTP1:DATA?"));
                        est = tr.Consultar("SOUR:STAB:TEST?").Trim() == "1";
                        sal = tr.Consultar("OUTP:STAT?").Trim() == "1";
                        if (proceso)
                        {
                            rf = Num(tr.Consultar("CALC1:DATA?"));
                            uut = Num(tr.Consultar("CALC2:DATA?"));
                            rUut = Num(tr.Consultar("SENS2:DATA?"));
                        }
                    }
                    finally { bus.Release(); }
                    var ahora = DateTime.Now;
                    // Durante una rampa, SOUR:SPO? devuelve la consigna FINAL; se registra la consigna efectiva de la rampa
                    // (desde ± velocidad·Δt, acotada en el destino) para que gráfica, error y CSV reflejen la rampa continua.
                    var b = barrido;
                    if (b.Activo && b.RampaT0 is double r0 && b.Config is { } bc && buf.Count > 0)
                    {
                        var tAhora = (DateTime.Now - inicioSesion).TotalSeconds;
                        var dir = Math.Sign(b.RampaHacia - b.RampaDesde);
                        var spR = b.RampaDesde + dir * bc.VelocidadCPorMin * Math.Max(0, tAhora - r0) / 60;
                        sp = dir > 0 ? Math.Min(spR, b.RampaHacia) : Math.Max(spR, b.RampaHacia);
                    }
                    // PT100 a 3 hilos: se resta la resistencia del cable no compensado y se recalcula la temperatura (IEC 60751).
                    // Pt1000: el 9143 convierte como PT_A385 de 100 Ω, así que siempre se recalcula desde la resistencia.
                    var sen = SensorActivo;
                    var uutCorr = (sen.RCableOhm > 0 || sen.R0 != 100) && !double.IsNaN(rUut) ? Math.Round(Pt100.T(rUut - sen.RCableOhm, sen.R0), 3) : uut;
                    var m = new Muestra(Math.Round((ahora - inicioSesion).TotalSeconds, 2), ahora, temp, sp, calor, est, sal, rf, uutCorr, rUut, uut);
                    lock (lk) { buf.Add(m); if (buf.Count > MaxMuestras) buf.RemoveRange(0, buf.Count - MaxMuestras); }
                    GuardarMuestra(m);
                    ultimoError = "";
                    Publicar("muestra", new { m, est = EstadisticaActual(null) });
                }
                catch (OperationCanceledException) { break; }
                catch (Exception ex)
                {
                    if (ex.Message != ultimoError) { ultimoError = ex.Message; Aviso("error", "Error de lectura: " + ex.Message); Publicar("estado", Estado()); }
                }
            }
            var espera = aj.PeriodoMuestreoMs - (int)(DateTime.UtcNow - t0).TotalMilliseconds;
            try { await Task.Delay(Math.Max(espera, 50), stop); } catch (OperationCanceledException) { break; }
        }
        await Desconectar();
    }

    public void NuevaSesion()
    {
        lock (lk) { buf.Clear(); inicioSesion = DateTime.Now; estableDesde = null; }
        var dir = Path.Combine(aj.Datos, "sesiones"); Directory.CreateDirectory(dir);
        var baseNom = $"sesion_{inicioSesion:yyyyMMdd_HHmmss}";
        archivoSesion = Path.Combine(dir, $"{baseNom}{(aj.Simulado ? "_sim" : "")}.csv");
        for (var k = 2; File.Exists(archivoSesion); k++)   // nunca sobrescribir una sesión anterior del mismo segundo
            archivoSesion = Path.Combine(dir, $"{baseNom}_{k}{(aj.Simulado ? "_sim" : "")}.csv");
        File.WriteAllText(archivoSesion, EncabezadoSesion + "\n", Encoding.UTF8);
        Publicar("estado", Estado());
    }

    void GuardarMuestra(Muestra m)
    {
        if (archivoSesion == null) return;
        try
        {
            File.AppendAllText(archivoSesion, LineaSesion(m) + "\n");
        }
        catch { }
    }
    const string EncabezadoSesion = "hora;t_s;temp_C;consigna_C;calor_pct;estable_equipo;calentando;ref_C;uut_C;uut_ohm;uut_equipo_C";
    static string LineaSesion(Muestra m) => string.Join(";", m.Hora.ToString("yyyy-MM-dd HH:mm:ss.fff"), m.T.ToString(CI), F(m.Temp),
        F(m.Consigna, 2), F(m.Calor, 1), m.EstableEquipo ? 1 : 0, m.Calentando ? 1 : 0, F(m.Ref), F(m.Uut), F(m.RUut, 4), F(m.UutEq));

    static readonly System.Text.RegularExpressions.Regex NombreSesion = new(@"^sesion_\d{8}_\d{6}(_\d{1,3})?(_sim)?\.csv$");
    // Cada sesión con su rango de horas (inicio por el nombre del archivo, fin por la última escritura) y las pruebas que se
    // hicieron durante ella (las da el Registro): así se sabe qué tag, qué sensor y qué técnico corresponden a esos datos.
    public object ListarSesiones(Func<DateTime, DateTime, object[]>? pruebasEntre = null)
    {
        var dir = Path.Combine(aj.Datos, "sesiones");
        if (!Directory.Exists(dir)) return Array.Empty<object>();
        var fs = new DirectoryInfo(dir).GetFiles("sesion_*.csv").Where(f => NombreSesion.IsMatch(f.Name)).OrderByDescending(f => f.Name)
            .Select(f => (f, ini: DateTime.TryParseExact(f.Name[7..22], "yyyyMMdd_HHmmss", CI, DateTimeStyles.None, out var d) ? d : f.CreationTime)).ToList();
        return fs.Select((x, i) =>
        {
            // Fin de la sesión: su última escritura (con 1 min de margen), pero nunca después del inicio de la sesión siguiente.
            var fin = x.f.LastWriteTime.AddMinutes(1);
            if (i > 0 && fs[i - 1].ini <= fin) fin = fs[i - 1].ini.AddMilliseconds(-1);
            return new { nombre = x.f.Name, bytes = x.f.Length, inicio = x.ini, modificado = x.f.LastWriteTime, actual = archivoSesion != null && Path.GetFileName(archivoSesion) == x.f.Name,
                simulado = x.f.Name.EndsWith("_sim.csv"), pruebas = pruebasEntre?.Invoke(x.ini, fin) ?? [] };
        }).ToArray();
    }
    public string? RutaSesion(string nombre)
    {
        if (!NombreSesion.IsMatch(nombre)) return null;
        var ruta = Path.Combine(aj.Datos, "sesiones", nombre);
        return File.Exists(ruta) ? ruta : null;
    }

    public List<Muestra> Muestras(double? ultimosS)
    {
        lock (lk)
        {
            if (ultimosS is not > 0 || buf.Count == 0) return [.. buf];
            var lim = buf[^1].T - ultimosS.Value;
            return buf.Where(x => x.T >= lim).ToList();
        }
    }

    public string SesionCsv()
    {
        var sb = new StringBuilder(EncabezadoSesion + "\n");
        foreach (var m in Muestras(null)) sb.AppendLine(LineaSesion(m));
        return sb.ToString();
    }

    /* ---------- Estadística y metrología ---------- */
    public Estadistica? EstadisticaActual(double? ventanaS)
    {
        List<Muestra> todo;
        lock (lk) { if (buf.Count == 0) return null; todo = [.. buf]; }
        var v = ventanaS is > 0 ? ventanaS.Value : aj.VentanaEstadisticaS;
        var fin = todo[^1].T;
        var w = todo.Where(x => x.T >= fin - v && !double.IsNaN(x.Temp)).ToList();
        var ult = todo[^1];
        // Estabilidad propia: pico a pico de las últimas TiempoEstableS ≤ criterio, con la consigna sin cambios.
        var wEst = todo.Where(x => x.T >= fin - aj.TiempoEstableS).ToList();
        var cubre = todo[0].T <= fin - aj.TiempoEstableS + aj.PeriodoMuestreoMs / 1000.0;
        var ppEst = wEst.Count > 1 ? wEst.Max(x => x.Temp) - wEst.Min(x => x.Temp) : double.NaN;
        var spCte = wEst.All(x => Math.Abs(x.Consigna - ult.Consigna) < 1e-6);
        var establePropio = cubre && spCte && ppEst <= aj.CriterioEstabilidadC && Math.Abs(ult.Temp - ult.Consigna) <= Math.Max(aj.ExactitudEquipoC, aj.CriterioEstabilidadC * 5);
        if (establePropio) estableDesde ??= ult.Hora; else estableDesde = null;
        // Velocidad instantánea: pendiente de los últimos 30 s.
        var wVel = todo.Where(x => x.T >= fin - 30).ToList();
        var r = Calcular(w, ult.Consigna, v, Pendiente(wVel) * 60, establePropio, estableDesde is DateTime d ? (ult.Hora - d).TotalSeconds : 0);
        if (r.Sensor != null)
        {
            // Sensor estabilizado: el error CH2−CH1 se mantiene dentro de ±criterio de su media durante TiempoEstableS.
            var es = wEst.Where(x => !double.IsNaN(x.Ref) && !double.IsNaN(x.Uut)).Select(x => x.Uut - x.Ref).ToList();
            var ok = cubre && es.Count > 2 && es.Max() - es.Min() <= 2 * aj.CriterioSensorC;
            r = r with { Sensor = r.Sensor with { ErrorEstable = ok, PpErrorReciente = es.Count > 1 ? es.Max() - es.Min() : double.NaN } };
        }
        return r;
    }

    // Tiempo de asentamiento: desde t0 hasta la primera muestra a partir de la cual f queda siempre dentro de final ± banda.
    static double Asentamiento(List<Muestra> w, Func<Muestra, double> f, double final, double banda, double t0)
    {
        var v = w.Where(x => x.T >= t0 && !double.IsNaN(f(x))).ToList();
        if (v.Count == 0 || double.IsNaN(final)) return double.NaN;
        var k = v.FindLastIndex(x => Math.Abs(f(x) - final) > banda);
        if (k < 0) return 0;
        return k + 1 < v.Count ? v[k + 1].T - t0 : double.NaN;
    }

    static double Pendiente(List<Muestra> w)
    {
        if (w.Count < 3) return double.NaN;
        double mx = w.Average(x => x.T), my = w.Average(x => x.Temp), sxy = 0, sxx = 0;
        foreach (var x in w) { sxy += (x.T - mx) * (x.Temp - my); sxx += (x.T - mx) * (x.T - mx); }
        return sxx > 0 ? sxy / sxx : double.NaN; // °C/s
    }

    Estadistica Calcular(List<Muestra> w, double consigna, double ventanaS, double velocidad, bool establePropio, double segEstable)
    {
        var n = w.Count;
        var media = n > 0 ? w.Average(x => x.Temp) : double.NaN;
        var s = n > 1 ? Math.Sqrt(w.Sum(x => (x.Temp - media) * (x.Temp - media)) / (n - 1)) : double.NaN;   // desviación estándar experimental
        var uA = n > 1 ? s / Math.Sqrt(n) : double.NaN;                                                       // incertidumbre tipo A de la media
        var min = n > 0 ? w.Min(x => x.Temp) : double.NaN;
        var max = n > 0 ? w.Max(x => x.Temp) : double.NaN;
        var pp = max - min;
        var error = media - consigna;
        var uEq = aj.ExactitudEquipoC / Math.Sqrt(3);          // exactitud del equipo, distribución rectangular
        var uRes = aj.ResolucionC / (2 * Math.Sqrt(3));        // resolución, rectangular de semiancho res/2
        var uEstab = double.IsNaN(pp) ? 0 : pp / (2 * Math.Sqrt(3)); // estabilidad en la ventana, rectangular de semiancho p-p/2
        var uc = Math.Sqrt(Sq(double.IsNaN(uA) ? 0 : uA) + uEq * uEq + uRes * uRes + uEstab * uEstab);
        return new Estadistica(n, ventanaS, media, s, uA, min, max, pp, consigna, error,
            consigna != 0 ? error / consigna * 100 : double.NaN, Pendiente(w) * 60, velocidad,
            uEq, uRes, uEstab, uc, aj.FactorK * uc, aj.FactorK, Math.Abs(error) <= aj.ExactitudEquipoC, establePropio, segEstable, CalcularSensor(w));
    }

    // Error del sensor bajo prueba: e_i = UUT_i − Ref_i (lecturas simultáneas), con tolerancias IEC 60751 evaluadas en la temperatura de referencia.
    EstadisticaSensor? CalcularSensor(List<Muestra> w)
    {
        var p = w.Where(x => !double.IsNaN(x.Ref) && !double.IsNaN(x.Uut)).ToList();
        var n = p.Count;
        if (n == 0) return null;
        var dif = p.Select(x => x.Uut - x.Ref).ToList();
        var e = dif.Average();
        var s = n > 1 ? Math.Sqrt(dif.Sum(d => (d - e) * (d - e)) / (n - 1)) : double.NaN;
        var uA = n > 1 ? s / Math.Sqrt(n) : double.NaN;
        var tRef = p.Average(x => x.Ref);
        var rs = p.Where(x => !double.IsNaN(x.RUut)).ToList();
        var uRef = aj.IncertReferenciaC / 2;                        // certificado de la referencia, k = 2
        var uRes = 2 * (0.001 / (2 * Math.Sqrt(3)));                // resolución de 0,001 °C en ambos canales
        var uc = Math.Sqrt(Sq(double.IsNaN(uA) ? 0 : uA) + uRef * uRef + uRes * uRes);
        var at = Math.Abs(tRef);
        double aa = 0.1 + 0.0017 * at, a = 0.15 + 0.002 * at, b = 0.3 + 0.005 * at, c = 0.6 + 0.01 * at;
        var ae = Math.Abs(e);
        var est = 1.0 + 0.015 * at;   // clase «Estándar» de Coopelesca (interna, menos exigente que C)
        var clase = ae <= aa ? "AA" : ae <= a ? "A" : ae <= b ? "B" : ae <= c ? "C" : ae <= est ? "Estándar" : "Fuera de clase";
        return new EstadisticaSensor(n, tRef, p.Average(x => x.Uut), rs.Count > 0 ? rs.Average(x => x.RUut) : double.NaN, e, s, uA,
            dif.Max() - dif.Min(), uRef, uRes, uc, aj.FactorK * uc, aj.FactorK, aa, a, b, c, clase, SensorActivo.RCableOhm);
    }
    static double Sq(double x) => x * x;

    /* ---------- Barridos por escalones ---------- */
    public static double[] Puntos(ConfigBarrido c)
    {
        List<double> p;
        if (c.Modo == "lista")
            p = c.Lista.Split([';', ',', ' ', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)
                       .Select(x => double.Parse(x.Replace(',', '.'), NumberStyles.Float, CI)).ToList();
        else
        {
            if (c.Paso <= 0) throw new ArgumentException("El paso debe ser mayor que cero.");
            var dir = c.Fin >= c.Inicio ? 1 : -1;
            p = [];
            for (var v = c.Inicio; dir > 0 ? v <= c.Fin + 1e-9 : v >= c.Fin - 1e-9; v += dir * c.Paso) p.Add(Math.Round(v, 3));
            if (Math.Abs(p[^1] - c.Fin) > 1e-6) p.Add(c.Fin);
        }
        if (c.IdaYVuelta && p.Count > 1) p.AddRange(Enumerable.Reverse(p.Take(p.Count - 1)));
        if (p.Count == 0) throw new ArgumentException("El barrido no tiene puntos.");
        if (c.Modo != "rampa" && p.Count > 50) throw new ArgumentException("Máximo 50 puntos por barrido.");
        if (c.Modo == "rampa" && p.Count > 400) throw new ArgumentException("Demasiados cortes de registro en la rampa; aumente el paso.");
        return [.. p];
    }

    public void IniciarBarrido(ConfigBarrido c)
    {
        if (tr == null) throw new InvalidOperationException("Conecte el pozo antes de iniciar una prueba.");
        if (barrido.Activo) throw new InvalidOperationException("Ya hay una prueba en curso.");
        if (cal.Activo) throw new InvalidOperationException("Hay una calibración del pozo en curso: termínela antes de iniciar una prueba.");
        if (trabajo == null) throw new InvalidOperationException("Primero prepare el tag desde Inicio: la ficha del sensor es obligatoria antes de la prueba.");
        if (trabajo.Ficha == null) throw new InvalidOperationException("Falta la ficha del sensor: complete “Preparar prueba” antes de iniciar.");
        if (c.Modo == "rampa") throw new ArgumentException("La rampa continua no es un tipo de prueba registrable: use escalones o una lista de puntos.");
        if (c.RegistroS < 10 || c.RegistroS > 3600) throw new ArgumentException("El tiempo de registro debe estar entre 10 s y 3600 s.");
        if (c.TimeoutMin < 1 || c.TimeoutMin > 240) throw new ArgumentException("El timeout por punto debe estar entre 1 y 240 min.");
        if (c.Modo == "rampa")
        {
            if (c.VelocidadCPorMin < 0.1 || c.VelocidadCPorMin > 20) throw new ArgumentException("La velocidad de rampa debe estar entre 0,1 y 20 °C/min.");
            if (Math.Abs(c.Fin - c.Inicio) < 1) throw new ArgumentException("La rampa debe recorrer al menos 1 °C.");
        }
        var pts = Puntos(c);
        foreach (var p in pts.Append(c.AlTerminar == "consigna" ? c.ConsignaFinal : pts[0]))
            if (p < aj.ConsignaMinC || p > aj.ConsignaMaxC) throw new ArgumentException($"El punto {p} °C está fuera de los límites configurados ({aj.ConsignaMinC}–{aj.ConsignaMaxC} °C).");
        barrido = new EstadoBarrido { Activo = true, Fase = "calentando", Puntos = pts, Config = c, RegistroS = c.RegistroS, Inicio = DateTime.Now, Sensor = SensorActivo,
            Trabajo = trabajo, Id = Guid.NewGuid().ToString("D"), AvisosReferencia = [.. refAvisos],
            CoefReferencia = double.IsFinite(ch1R0) ? [Nn(ch1R0), Nn(ch1Alfa), Nn(ch1Delta), Nn(ch1Beta)] : null };
        archivoBarrido = null;
        NuevaSesion();   // cada prueba arranca con la gráfica limpia y su propio archivo de sesión (el anterior queda en el historial)
        ctsBarrido = new CancellationTokenSource();
        var ct = ctsBarrido.Token;
        _ = Task.Run(() => EjecutarBarrido(c, pts, ct));
        Aviso("info", $"Barrido iniciado: {pts.Length} puntos ({string.Join(" → ", pts.Select(x => x.ToString("0.##", CI)))} °C)");
        foreach (var a in refAvisos) Aviso("warn", a);
        Publicar("estado", Estado());
    }

    public void DetenerBarrido()
    {
        if (!barrido.Activo) return;
        ctsBarrido?.Cancel();
    }

    const double VelocidadMaxCPorMin = 100;   // SOUR:RATE por gradas (decisión del usuario 28-11-2026: 100 °C/min)
    async Task EjecutarBarrido(ConfigBarrido c, double[] pts, CancellationToken ct)
    {
        double rateOriginal = double.NaN;
        try
        {
            await FijarCalentamiento(true);
            if (c.Modo == "rampa")
            {
                rateOriginal = Num(await Consultar("SOUR:RATE?"));
                await EjecutarRampa(c, pts, double.IsNaN(rateOriginal) ? 200 : rateOriginal, ct);
                pts = [];   // la rampa ya hizo todo
            }
            else
            {
                // Por gradas, el pozo va a 100 °C/min: un SOUR:RATE bajo (p. ej. 1 °C/min, dejado por una rampa cortada)
                // frena cada cambio de consigna. Si el equipo no lo acepta, solo se avisa: la prueba sigue igual.
                try
                {
                    var r = Num(await Consultar("SOUR:RATE?"));
                    if (double.IsNaN(r) || Math.Abs(r - VelocidadMaxCPorMin) > 0.01)
                    {
                        await FijarVelocidad(VelocidadMaxCPorMin);
                        Aviso("info", $"Velocidad de cambio del pozo: {(double.IsNaN(r) ? "?" : r.ToString("0.##", CI))} → {VelocidadMaxCPorMin:0} °C/min.");
                    }
                }
                catch (Exception ex) { Aviso("warn", $"No se pudo poner la velocidad del pozo en {VelocidadMaxCPorMin:0} °C/min ({ex.Message}); la prueba sigue."); }
            }
            for (var i = 0; i < pts.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                barrido.Actual = i; barrido.Fase = "estabilizando"; barrido.InicioPunto = DateTime.Now; barrido.InicioRegistro = null;
                barrido.Mensaje = $"Punto {i + 1}/{pts.Length}: llevando a {pts[i]:0.##} °C";
                double t0; lock (lk) t0 = buf.Count > 0 ? buf[^1].T : 0;
                await FijarConsigna(pts[i]);
                Publicar("estado", Estado());
                var inicio = DateTime.Now;
                var estable = await EsperarEstable(pts[i], c, ct);
                barrido.Fase = "registrando"; barrido.InicioRegistro = estable;
                barrido.Mensaje = $"Punto {i + 1}/{pts.Length}: estable, registrando {c.RegistroS:0} s";
                Publicar("estado", Estado());
                Aviso("info", $"{pts[i]:0.##} °C estable en {(estable - inicio).TotalSeconds:0} s; registrando {c.RegistroS:0} s");
                double tIni; lock (lk) tIni = buf.Count > 0 ? buf[^1].T : 0;
                await Task.Delay(TimeSpan.FromSeconds(c.RegistroS), ct);
                List<Muestra> w; lock (lk) w = buf.Where(x => x.T > tIni).ToList();
                var est = Calcular(w, pts[i], c.RegistroS, double.NaN, true, (DateTime.Now - estable).TotalSeconds);
                // Asentamiento de la grada, sobre todo el tramo desde el cambio de consigna hasta el fin del registro.
                List<Muestra> grada; lock (lk) grada = buf.Where(x => x.T >= t0).ToList();
                var asB = Asentamiento(grada, x => x.Temp, est.Media, aj.CriterioEstabilidadC, t0);
                var asS = est.Sensor is { } se ? Asentamiento(grada, x => x.Uut - x.Ref, se.Error, aj.CriterioSensorC, t0) : double.NaN;
                barrido.Resultados.Add(new ResultadoPunto(i + 1, pts[i], inicio, estable, DateTime.Now, (estable - inicio).TotalSeconds, est, t0, asB, asS));
                if (!double.IsNaN(asS)) Aviso("info", $"{pts[i]:0.##} °C: Δt de asentamiento — bloque {asB:0} s, error del sensor {asS:0} s; error {est.Sensor!.Error:+0.000;-0.000} °C");
                // Referencia contra bloque: con el pozo estable no deberían separarse más que la exactitud del bloque.
                if (est.Sensor is { } sr && double.IsFinite(sr.MediaRef) && double.IsFinite(est.Media) && Math.Abs(sr.MediaRef - est.Media) > UmbralRefBloque)
                {
                    var txt = $"{pts[i]:0.##} °C: la referencia (CH1) difiere del bloque {sr.MediaRef - est.Media:+0.00;-0.00} °C (lo esperable es ±{aj.ExactitudEquipoC:0.0#} °C). " +
                              "Revise la configuración de la sonda de referencia: el error del sensor de este punto puede estar mal.";
                    if (!barrido.AvisosReferencia.Contains(txt)) barrido.AvisosReferencia.Add(txt);
                    Aviso("warn", txt);
                }
                GuardarResultados();
                Publicar("estado", Estado());
            }
            barrido.Fase = "terminado";
            barrido.Mensaje = c.Modo == "rampa" ? $"Rampa terminada: {barrido.Resultados.Count} cortes registrados." : $"Barrido terminado: {pts.Length} puntos.";
            Aviso("ok", barrido.Mensaje);
            await AccionFinal(c);
        }
        catch (OperationCanceledException)
        {
            barrido.Fase = "detenido"; barrido.Mensaje = "Barrido detenido por el usuario. La consigna quedó en el último valor.";
            Aviso("warn", barrido.Mensaje);
        }
        catch (Exception ex)
        {
            barrido.Fase = "error"; barrido.Mensaje = "Barrido interrumpido: " + ex.Message;
            Aviso("error", barrido.Mensaje);
        }
        finally
        {
            // La velocidad de rampa es un ajuste del equipo: siempre se devuelve al valor que tenía.
            if (!double.IsNaN(rateOriginal))
                try { await FijarVelocidad(rateOriginal); } catch (Exception ex) { Aviso("error", $"No se pudo restaurar SOUR:RATE a {rateOriginal}: {ex.Message}"); }
            barrido.Activo = false; barrido.InicioRegistro = null; barrido.RampaT0 = null; barrido.Fin = DateTime.Now;
            if (barrido.Resultados.Count > 0) GuardarResultados();
            if (barrido.Resultados.Count > 0 && barrido.Trabajo != null)
            {
                List<Muestra> todas; lock (lk) todas = [.. buf];
                var cerrada = new PruebaCerrada(barrido, todas, idn, ch1Serie, ch1Conv, ch2Conv, aj.Simulado, aj.Copia());
                try { PruebaTerminada?.Invoke(cerrada); }
                catch (Exception ex) { Aviso("error", "No se pudo guardar la prueba en el registro local: " + ex.Message); }
            }
            Publicar("estado", Estado());
        }
    }

    async Task<DateTime> EsperarEstable(double sp, ConfigBarrido c, CancellationToken ct)
    {
        var limite = DateTime.Now.AddMinutes(c.TimeoutMin);
        var inicioEspera = DateTime.Now;
        barrido.Pregunta = null;   // el aviso de un punto o prueba anterior no vale aquí
        while (true)
        {
            await Task.Delay(1000, ct);
            var e = EstadisticaActual(null);
            Muestra? u; lock (lk) u = buf.Count > 0 ? buf[^1] : null;
            var okEquipo = u?.EstableEquipo == true && Math.Abs(u.Consigna - sp) < 1e-6;
            var okPropio = e?.EstablePropio == true && Math.Abs(e.Consigna - sp) < 1e-6;
            var ok = c.Criterio switch { "equipo" => okEquipo, "propio" => okPropio, _ => okEquipo && okPropio };
            // Además del bloque, el sensor bajo prueba: su error contra la referencia debe dejar de cambiar.
            if (ok && c.EsperarSensor && proceso && e?.Sensor is { ErrorEstable: false })
            {
                if (barrido.Fase != "sensor") { barrido.Fase = "sensor"; barrido.Mensaje = $"{sp:0.##} °C: bloque estable, esperando al sensor (error ±{aj.CriterioSensorC} °C)"; Publicar("estado", Estado()); }
                ok = false;
            }
            if (ok) { if (barrido.Pregunta != null) { barrido.Pregunta = null; Publicar("estado", Estado()); } return DateTime.Now; }
            if (DateTime.Now > limite)
            {
                // Una prueba nunca se corta por tiempo: solo se avisa (y se vuelve a avisar en cada nuevo plazo) y se sigue esperando.
                var min = (DateTime.Now - inicioEspera).TotalMinutes;
                barrido.Pregunta = $"{sp:0.##} °C lleva {min:0} min sin estabilizarse{(barrido.Fase == "sensor" ? " (esperando al sensor)" : "")}. La prueba sigue esperando; puede detenerla usted si lo decide.";
                Aviso("warn", barrido.Pregunta); Publicar("estado", Estado());
                limite = DateTime.Now.AddMinutes(c.TimeoutMin);
            }
        }
    }

    async Task FijarVelocidad(double r)
    {
        await Enviar("SOUR:RATE " + r.ToString("F2", CI));
        var leida = Num(await Consultar("SOUR:RATE?"));
        if (Math.Abs(leida - r) > 0.01) throw new IOException($"El equipo no confirmó la velocidad de rampa (leída {leida}).");
    }

    // Rampa continua: el propio 9143 mueve la consigna a velocidad constante (SOUR:RATE). Antes se estabiliza en el inicio.
    // Cada vez que el bloque cruza un múltiplo del paso se registra un "corte" con la estadística de los últimos RegistroS segundos.
    async Task EjecutarRampa(ConfigBarrido c, double[] marcas, double rateOriginal, CancellationToken ct)
    {
        barrido.Actual = 0; barrido.Fase = "estabilizando"; barrido.InicioPunto = DateTime.Now;
        barrido.Mensaje = $"Llevando al inicio de la rampa ({c.Inicio:0.##} °C) y esperando estabilidad";
        await FijarVelocidad(rateOriginal);
        await FijarConsigna(c.Inicio);
        Publicar("estado", Estado());
        await EsperarEstable(c.Inicio, c, ct);

        var tramos = new List<(double desde, double hacia)> { (c.Inicio, c.Fin) };
        if (c.IdaYVuelta) tramos.Add((c.Fin, c.Inicio));
        var idx = 0;
        foreach (var (desde, hacia) in tramos)
        {
            ct.ThrowIfCancellationRequested();
            var dir = Math.Sign(hacia - desde);
            await FijarVelocidad(c.VelocidadCPorMin);
            double t0; lock (lk) t0 = buf.Count > 0 ? buf[^1].T : 0;
            barrido.RampaT0 = t0; barrido.RampaDesde = desde; barrido.RampaHacia = hacia;
            await FijarConsigna(hacia);
            var inicio = DateTime.Now;
            var minutos = Math.Abs(hacia - desde) / c.VelocidadCPorMin;
            var limite = inicio.AddMinutes(minutos * 1.5 + c.TimeoutMin);
            barrido.Fase = "rampa"; barrido.InicioPunto = inicio;
            barrido.Mensaje = $"Rampa {desde:0.##} → {hacia:0.##} °C a {c.VelocidadCPorMin:0.###} °C/min (≈{minutos:0} min)";
            Publicar("estado", Estado());
            Aviso("info", barrido.Mensaje);
            // Marcas pendientes de este tramo, en el sentido de avance.
            var pend = new Queue<double>(marcas.Where(m => dir > 0 ? m > desde + 1e-9 && m <= hacia + 1e-9 : m < desde - 1e-9 && m >= hacia - 1e-9)
                                               .Distinct().OrderBy(m => dir * m));
            var avisoVel = false;
            while (true)
            {
                await Task.Delay(1000, ct);
                Muestra? u; lock (lk) u = buf.Count > 0 ? buf[^1] : null;
                if (u == null || double.IsNaN(u.Temp)) continue;
                while (pend.Count > 0 && dir * (u.Temp - pend.Peek()) >= 0)
                {
                    var m = pend.Dequeue();
                    List<Muestra> w; lock (lk) w = buf.Where(x => x.T >= u.T - c.RegistroS).ToList();
                    var est = Calcular(w, m, c.RegistroS, double.NaN, false, 0);
                    barrido.Actual = Array.IndexOf(marcas, m);
                    barrido.Resultados.Add(new ResultadoPunto(++idx, m, inicio, DateTime.Now, DateTime.Now, (DateTime.Now - inicio).TotalSeconds, est));
                    GuardarResultados();
                    Publicar("estado", Estado());
                }
                var e = EstadisticaActual(null);
                if (!avisoVel && (DateTime.Now - inicio).TotalMinutes > 3 && e != null && Math.Abs(e.VelocidadCPorMin) > c.VelocidadCPorMin * 2 + 0.5)
                {
                    avisoVel = true;
                    Aviso("warn", $"La velocidad medida ({e.VelocidadCPorMin:0.00} °C/min) supera mucho la programada; el equipo podría no estar aplicando SOUR:RATE.");
                }
                if (pend.Count == 0 && Math.Abs(u.Temp - hacia) <= Math.Max(aj.CriterioEstabilidadC * 5, 0.1)) break;
                if (DateTime.Now > limite) { Aviso("warn", $"La rampa hacia {hacia:0.##} °C está tardando más de lo esperado; la prueba sigue."); limite = DateTime.Now.AddMinutes(c.TimeoutMin); }
            }
            barrido.RampaT0 = null;
            await FijarVelocidad(rateOriginal);
            Aviso("ok", $"Tramo {desde:0.##} → {hacia:0.##} °C completado");
        }
    }

    async Task AccionFinal(ConfigBarrido c)
    {
        try
        {
            if (c.AlTerminar == "apagar") await FijarCalentamiento(false);
            else if (c.AlTerminar == "consigna") await FijarConsigna(c.ConsignaFinal);
        }
        catch (Exception ex) { Aviso("error", "Acción final del barrido: " + ex.Message); }
    }

    string? archivoBarrido;
    void GuardarResultados()
    {
        try
        {
            var dir = Path.Combine(aj.Datos, "barridos"); Directory.CreateDirectory(dir);
            archivoBarrido ??= Path.Combine(dir, $"barrido_{DateTime.Now:yyyyMMdd_HHmmss}{(aj.Simulado ? "_sim" : "")}.csv");
            File.WriteAllText(archivoBarrido, ResultadosCsv(), Encoding.UTF8);
        }
        catch { }
    }

    public string ResultadosCsv()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"# Equipo;{idn}");
        if (barrido.Sensor is { } s)
            sb.AppendLine($"# Sensor;{s.Nombre.Replace(';', ',')};Serie;{s.Serie.Replace(';', ',')};Tipo;Pt{s.R0:0};Hilos;{s.Hilos};R cable (ohm);{s.RCableOhm.ToString(CI)};Clase objetivo;{s.ClaseObjetivo}");
        sb.AppendLine($"# Exactitud equipo (°C);{aj.ExactitudEquipoC.ToString(CI)};Resolución (°C);{aj.ResolucionC.ToString(CI)};k;{aj.FactorK.ToString(CI)};Criterio estabilidad (°C p-p);{aj.CriterioEstabilidadC.ToString(CI)};Tiempo estable (s);{aj.TiempoEstableS.ToString(CI)}");
        sb.AppendLine("punto;consigna_C;inicio;estable;fin;t_hasta_estable_s;n;media_C;s_C;uA_C;min_C;max_C;pico_pico_C;error_C;deriva_C_min;u_equipo_C;u_resol_C;u_estab_C;uc_C;U_C;k;cumple_exactitud;ref_media_C;uut_media_C;uut_R_ohm;uut_error_C;uut_s_C;uut_U_C;uut_clase;asent_bloque_s;asent_sensor_s;R_cable_ohm");
        foreach (var r in barrido.Resultados)
        {
            var e = r.Est;
            sb.AppendLine(string.Join(";", r.Indice, r.Consigna.ToString(CI), r.Inicio.ToString("yyyy-MM-dd HH:mm:ss"), r.Estable.ToString("HH:mm:ss"), r.Fin.ToString("HH:mm:ss"),
                r.SegundosHastaEstable.ToString("F0", CI), e.N, F(e.Media), F(e.DesvEst, 4), F(e.IncertA, 4), F(e.Min), F(e.Max), F(e.PicoPico), F(e.Error, 4),
                F(e.DerivaCPorMin, 4), F(e.UEquipo, 4), F(e.UResolucion, 5), F(e.UEstabilidad, 4), F(e.UCombinada, 4), F(e.UExpandida, 4), e.K.ToString(CI), e.CumpleExactitud ? "SI" : "NO",
                F(e.Sensor?.MediaRef ?? double.NaN), F(e.Sensor?.MediaUut ?? double.NaN), F(e.Sensor?.MediaR ?? double.NaN, 4), F(e.Sensor?.Error ?? double.NaN, 4),
                F(e.Sensor?.DesvEst ?? double.NaN, 4), F(e.Sensor?.UExpandida ?? double.NaN, 4), e.Sensor?.Clase ?? "",
                F(r.AsentBloqueS, 0), F(r.AsentSensorS, 0), F(e.Sensor?.RCable ?? double.NaN, 3)));
        }
        return sb.ToString();
    }
    static string F(double v, int d = 3) => double.IsNaN(v) ? "" : v.ToString("F" + d, CI);

    /* ---------- Estado para la interfaz ---------- */
    public object Estado()
    {
        Muestra? ult; int n;
        lock (lk) { ult = buf.Count > 0 ? buf[^1] : null; n = buf.Count; }
        return new
        {
            conectado = tr != null, idn, simulado = aj.Simulado, ajustes = aj, ultima = ult, muestras = n,
            inicioSesion, archivoSesion, corteSoft = double.IsNaN(corteSoft) ? (double?)null : corteSoft,
            corteHard = double.IsNaN(corteHard) ? (double?)null : corteHard, ultimoError, barrido,
            canales = new { proceso, ch1Conv, ch1Serie, ch2Conv, ch1R0 = Nn(ch1R0), ch1Alfa = Nn(ch1Alfa), ch1Delta = Nn(ch1Delta), ch1Beta = Nn(ch1Beta), refAvisos },
            sensor = SensorActivo, trabajo, calibracion = cal
        };
    }
}
