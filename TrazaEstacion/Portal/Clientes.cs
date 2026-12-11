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
    // R5 (validación en paralelo): el portal solo LEE de TRAZA. Nada de POST/PUT (correcciones, sensores, patrones), ni envíos de
    // pruebas o descartes, ni limpieza de archivos viejos. Las pruebas que se hagan quedan en el portal como «pendientes».
    public bool SoloLectura { get; set; }
    // 11-12-2026: envío por SharePoint cuando TRAZA no responde (BuzonSharePoint). auto = solo sin conexión; nunca = desactivado.
    public string EnvioSharePoint { get; set; } = "auto";
    public string CarpetaSharePoint { get; set; } = "";     // vacío = se busca ...\DIPE - Documentos\TRAZA\Envios en el perfil
    // 11-12-2026: modo aislado. La Estación no se conecta nunca a TRAZA: lee la copia de SharePoint (CopiaTraza) y envía por SharePoint.
    public bool Aislado { get; set; }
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

public sealed class ClienteTraza(IHttpClientFactory http, ConfigTraza cfg, CopiaTraza copia)
{
    public static readonly string Version = typeof(ClienteTraza).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    public string Url => cfg.Url;
    public bool Desarrollo => !string.IsNullOrWhiteSpace(cfg.UsuarioDesarrollo);
    public bool SoloLectura => cfg.SoloLectura;
    public bool Aislado => cfg.Aislado;
    const string AvisoAislado = "Estación aislada: no se conecta a TRAZA. Este cambio se hace en TRAZA (o en una Estación conectada).";
    const string AvisoAisladoEnvio = "Estación aislada: va por SharePoint.";
    const string AvisoSoloLectura = "Portal en modo validación (solo lectura): no se escribe nada en TRAZA.";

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
        if (cfg.Aislado)
        {
            if (!string.Equals(metodo, "GET", StringComparison.OrdinalIgnoreCase))
                return (409, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(new { error = AvisoAislado, aislado = true }));
            var (st, b) = copia.Responder(ruta);
            return (st, "application/json; charset=utf-8", b);
        }
        if (cfg.SoloLectura && !string.Equals(metodo, "GET", StringComparison.OrdinalIgnoreCase))
            return (403, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(new { error = AvisoSoloLectura, solo_lectura = true }));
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
        if (cfg.SoloLectura) return (0, AvisoSoloLectura);
        if (cfg.Aislado) return (0, AvisoAisladoEnvio);   // status 0: el registro lo deja en SharePoint
        var ruta = banco switch { "presion" => "cp/api/descartes", "temperatura" => "ct/api/descartes", _ => throw new ArgumentException($"Banco desconocido: {banco}") };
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
        if (cfg.SoloLectura) return (0, AvisoSoloLectura);
        if (cfg.Aislado) return (0, AvisoAisladoEnvio);   // status 0: el registro lo deja en SharePoint
        var ruta = banco switch { "presion" => "cp/api/pruebas", "temperatura" => "ct/api/pruebas", _ => throw new ArgumentException($"Banco desconocido: {banco}") };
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

public sealed class ConfigAgentePozo
{
    public string Url { get; set; } = "http://127.0.0.1:5092";
    public int TimeoutS { get; set; } = 30;
}

/* Agente del pozo (Fluke 9143). Cada pedido lleva la cabecera X-Traza-Estacion: el agente rechaza los POST sin ella. */
public sealed class ClienteAgentePozo(IHttpClientFactory http, ConfigAgentePozo cfg)
{
    public string Url => cfg.Url;
    public HttpClient C() { var c = http.CreateClient("agentepozo"); c.DefaultRequestHeaders.Add("X-Traza-Estacion", "portal"); return c; }
    string SinConexion(Exception e) => $"El agente del pozo no responde en {cfg.Url}. ¿Está iniciado (TrazaEstacion\\AgentePozo\\iniciar.ps1)? ({e.Message})";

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
            return (503, "application/json; charset=utf-8", JsonSerializer.SerializeToUtf8Bytes(new { error = SinConexion(e), sin_conexion = true }));
        }
    }
    public async Task<JsonElement> Pedir(string metodo, string ruta, object? cuerpo = null)
    {
        var (st, _, b) = await Reenviar(metodo, ruta, cuerpo == null ? null : JsonSerializer.SerializeToUtf8Bytes(cuerpo, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        JsonElement j = default;
        try { if (b.Length > 0) j = JsonDocument.Parse(b).RootElement.Clone(); } catch (JsonException) { }
        if (st != 200) throw new ErrorRemoto(st, ClienteTraza.MensajeDe(j, $"El agente del pozo respondió HTTP {st}."), j.ValueKind == JsonValueKind.Undefined ? null : j);
        return j;
    }
    public async Task<byte[]> Bytes(string ruta)
    {
        var (st, _, b) = await Reenviar("GET", ruta, null);
        if (st != 200) throw new ErrorRemoto(st, $"El agente del pozo respondió HTTP {st}.");
        return b;
    }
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
