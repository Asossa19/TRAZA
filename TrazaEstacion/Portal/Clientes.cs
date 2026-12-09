// TRAZA Estación · clientes HTTP del portal.
// - ClienteTraza: habla con TRAZA (módulos /cp y, más adelante, /ct) con la cuenta de Windows de quien usa la PC. Sin contraseñas.
//   En modo desarrollo (TRAZA en 5070 con Gestor:Autenticacion=Desarrollo) se presenta con X-Usuario-Dev.
// - ClienteAgente: habla con el agente de un instrumento (por ahora el del Fluke 754, http://127.0.0.1:5091).
using System.Net.Http.Headers;
using System.Text.Json;

namespace TrazaEstacion.Portal;

public sealed class ConfigTraza
{
    public string Url { get; set; } = "http://localhost:5080";
    public string UsuarioDesarrollo { get; set; } = "";   // solo con TRAZA en modo Desarrollo en esta misma PC
    public int TimeoutS { get; set; } = 60;
    public int ReintentoMin { get; set; } = 2;
    public int ConservarDias { get; set; } = 365;
}
public sealed class ConfigAgente
{
    public string Url { get; set; } = "http://127.0.0.1:5091";
    public int TimeoutS { get; set; } = 600;   // bajar tareas al 754 tarda minutos
}

/* Error de TRAZA o del agente con su código HTTP (se devuelve tal cual a la página). */
public sealed class ErrorRemoto(int status, string mensaje, JsonElement? cuerpo = null) : Exception(mensaje)
{
    public int Status { get; } = status;
    public JsonElement? Cuerpo { get; } = cuerpo;
}

public sealed class ClienteTraza(IHttpClientFactory http, ConfigTraza cfg)
{
    public static readonly string Version = typeof(ClienteTraza).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    public string Url => cfg.Url;
    public bool Desarrollo => !string.IsNullOrWhiteSpace(cfg.UsuarioDesarrollo);

    HttpClient C()
    {
        var c = http.CreateClient("traza");
        if (Desarrollo) c.DefaultRequestHeaders.Add("X-Usuario-Dev", cfg.UsuarioDesarrollo);
        c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("TRAZA-Estacion", Version));
        return c;
    }
    string SinConexion(Exception e) => $"No se pudo conectar con TRAZA ({cfg.Url}): {e.Message}";

    /* ruta relativa a TRAZA, por ejemplo "cp/api/yo". */
    public async Task<(int status, string tipo, byte[] cuerpo)> Reenviar(string metodo, string ruta, byte[]? cuerpo)
    {
        try
        {
            using var req = new HttpRequestMessage(new HttpMethod(metodo), ruta.TrimStart('/'));
            if (cuerpo != null) { req.Content = new ByteArrayContent(cuerpo); req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json"); }
            using var r = await C().SendAsync(req);
            return ((int)r.StatusCode, r.Content.Headers.ContentType?.ToString() ?? "application/json", await r.Content.ReadAsByteArrayAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return (502, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(new { error = SinConexion(e), sin_conexion = true }));
        }
    }

    public async Task<JsonElement> Get(string ruta)
    {
        var (st, _, b) = await Reenviar("GET", ruta, null);
        JsonElement j = default;
        try { if (b.Length > 0) j = JsonDocument.Parse(b).RootElement.Clone(); } catch (JsonException) { }
        if (st != 200) throw new ErrorRemoto(st, MensajeDe(j, $"TRAZA respondió HTTP {st}."), j.ValueKind == JsonValueKind.Undefined ? null : j);
        return j;
    }

    /* Aviso de una prueba descartada (no enviada) al módulo de su banco. status 0 = sin conexión. */
    public async Task<(int status, string texto)> PublicarDescarte(string banco, byte[] json)
    {
        var ruta = banco switch { "presion" => "cp/api/descartes", _ => throw new ArgumentException($"Banco desconocido: {banco}") };
        try
        {
            using var contenido = new ByteArrayContent(json); contenido.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var r = await C().PostAsync(ruta, contenido);
            return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return (0, SinConexion(e)); }
    }

    /* Envío de una prueba al módulo de su banco. status 0 = sin conexión. */
    public async Task<(int status, string texto)> PublicarPrueba(string banco, byte[] json)
    {
        var ruta = banco switch { "presion" => "cp/api/pruebas", _ => throw new ArgumentException($"Banco desconocido: {banco}") };
        try
        {
            using var contenido = new ByteArrayContent(json); contenido.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var r = await C().PostAsync(ruta, contenido);
            return ((int)r.StatusCode, await r.Content.ReadAsStringAsync());
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return (0, SinConexion(e)); }
    }

    public static string MensajeDe(JsonElement j, string siNo) =>
        j.ValueKind == JsonValueKind.Object && j.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString()! : siNo;
}

public sealed class ClienteAgente(IHttpClientFactory http, ConfigAgente cfg)
{
    public string Url => cfg.Url;

    public async Task<(int status, JsonElement cuerpo)> Llamar(string metodo, string ruta, object? cuerpo = null)
    {
        try
        {
            using var req = new HttpRequestMessage(new HttpMethod(metodo), ruta.TrimStart('/'));
            if (cuerpo != null) req.Content = JsonContent.Create(cuerpo, options: new JsonSerializerOptions(JsonSerializerDefaults.Web));
            using var r = await http.CreateClient("agente754").SendAsync(req);
            var b = await r.Content.ReadAsByteArrayAsync();
            JsonElement j = default;
            try { if (b.Length > 0) j = JsonDocument.Parse(b).RootElement.Clone(); } catch (JsonException) { }
            return ((int)r.StatusCode, j);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return (0, JsonSerializer.SerializeToElement(new { error = $"El agente del 754 no responde en {cfg.Url}. ¿Está iniciado (TrazaEstacion\\Agente754\\iniciar.ps1)? ({e.Message})", sin_conexion = true }));
        }
    }

    /* Igual que Llamar, pero un error se convierte en ErrorRemoto (409 si estaba ocupado o hay un conflicto). */
    public async Task<JsonElement> Pedir(string metodo, string ruta, object? cuerpo = null)
    {
        var (st, j) = await Llamar(metodo, ruta, cuerpo);
        if (st != 200) throw new ErrorRemoto(st == 0 ? 503 : st, ClienteTraza.MensajeDe(j, $"El agente respondió HTTP {st}."), j);
        return j;
    }
}
