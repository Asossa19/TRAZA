// TRAZA Estación · Agente del Fluke 754 (banco de presión)
// - Proceso de 32 bits que carga dpclnk3.dll (Fluke) y atiende solo a la propia PC (127.0.0.1).
// - Una operación a la vez; nunca reintenta ni repite operaciones por su cuenta.
// - Antes de bajar tareas siempre sube y respalda la memoria del 754 (datos\respaldos).
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using TrazaEstacion.Agente754;

if (Environment.Is64BitProcess)
{
    Console.Error.WriteLine("El agente del 754 debe correr en 32 bits (dpclnk3.dll es x86). Compile con RuntimeIdentifier win-x86.");
    return 1;
}

var builder = WebApplication.CreateBuilder(args);
var cfg = builder.Configuration.GetSection("Agente754").Get<ConfigAgente>() ?? new ConfigAgente();
cfg.Datos = Path.GetFullPath(Path.IsPathRooted(cfg.Datos) ? cfg.Datos : Path.Combine(builder.Environment.ContentRootPath, cfg.Datos));
Directory.CreateDirectory(cfg.Datos);

// dpclnk3.dll se carga desde la instalación de DPCTrack2 (sus dependencias quedan en la misma carpeta).
Environment.SetEnvironmentVariable("PATH", cfg.CarpetaDll + ";" + Environment.GetEnvironmentVariable("PATH"));
NativeLibrary.SetDllImportResolver(Assembly.GetExecutingAssembly(), (nombre, _, _) =>
    nombre.Equals("dpclnk3.dll", StringComparison.OrdinalIgnoreCase) ? NativeLibrary.Load(Path.Combine(cfg.CarpetaDll, "dpclnk3.dll")) : IntPtr.Zero);

builder.Services.AddSingleton(cfg);
builder.Services.AddSingleton<Fluke754>();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals | System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString;
});

var app = builder.Build();
var f754 = app.Services.GetRequiredService<Fluke754>();

async Task<IResult> Atender<T>(Func<Task<T>> op)
{
    try { return Results.Ok(await op()); }
    catch (OcupadoException ex) { return Results.Json(new { error = ex.Message }, statusCode: 409); }
    catch (ConflictoException ex) { return Results.Json(new { error = ex.Message }, statusCode: 409); }
    catch (ArgumentException ex) { return Results.Json(new { error = ex.Message }, statusCode: 400); }
    catch (DllNotFoundException ex) { return Results.Json(new { error = $"No se encontró dpclnk3.dll en {cfg.CarpetaDll}: {ex.Message}" }, statusCode: 500); }
    catch (Exception ex) { return Results.Json(new { error = ex.Message }, statusCode: 500); }
}

app.MapGet("/", () => Results.Text("TRAZA Estación · Agente del Fluke 754. API: GET /api/estado, POST /api/identificar, POST /api/subir, POST /api/bajar, GET /api/respaldos"));
app.MapGet("/api/estado", () => Results.Ok(f754.Estado()));
app.MapPost("/api/identificar", () => Atender(f754.Identificar));
app.MapPost("/api/subir", () => Atender(f754.Subir));
app.MapPost("/api/bajar", (SolicitudBajada s) => Atender(() => f754.Bajar(s)));
app.MapPost("/api/quitar", (SolicitudQuitar q) => Atender(() => f754.Quitar(q)));
app.MapGet("/api/respaldos", () => Results.Ok(f754.Respaldos()));
app.MapGet("/api/mapa/{nombre}", (string nombre) => Atender(() => f754.Mapa(nombre)));
// Diagnóstico sin el 754 (10-12-2026): quitar grupos de un volcado y cargarlo de nuevo en la memoria de la PC.
app.MapPost("/api/diag/volcado", (DiagVolcado d) => Atender(() => f754.ProbarVolcado(d.Carpeta, d.Quitar ?? [])));

app.Run();
return 0;
