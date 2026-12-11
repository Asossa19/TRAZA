// TRAZA · Importador de pruebas por SharePoint (11-12-2026).
// Las laptops de los técnicos no siempre llegan a TRAZA por la red. Cuando no llegan, la Estación deja cada envío (prueba o aviso de descarte)
// en la carpeta de SharePoint del técnico, sincronizada por OneDrive:
//     <Carpeta>\<cuenta>\pendientes\<banco>_<clase>_<id>.json        el JSON exacto que se habría enviado (su SHA-256 es la huella)
//     <Carpeta>\<cuenta>\pendientes\<banco>_<clase>_<id>.meta.json   quién, qué, huella (se escribe al final: si está, el envío está completo)
// Este servicio (en la PC de TRAZA, con la misma carpeta sincronizada) los recoge cada minuto y los manda a TRAZA por la MISMA ruta HTTP
// que usaría la Estación (/cp/api/pruebas, /ct/api/pruebas, …descartes), en nombre del técnico. Así se aplican las mismas validaciones
// e idempotencia (mismo id y misma huella = repetido). Deja el acuse en <cuenta>\acuses\ y mueve el envío a <cuenta>\procesados\.
// Identidad: el pedido va a localhost con una clave aleatoria que solo existe en la memoria de este proceso (ClaveInterna) y la cuenta del
// técnico (X-Traza-Cuenta). Los middlewares de identidad aceptan esa cuenta solo si el pedido viene de esta misma PC con esa clave.
// La cuenta tiene que coincidir con el nombre de la carpeta del técnico.
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

public sealed class ImportadorCfg
{
    public bool Activo { get; set; }
    public string Carpeta { get; set; } = "";          // ...\DIPE - Documentos\TRAZA\Envios
    public string UrlLocal { get; set; } = "";         // por defecto, el puerto de Urls en localhost
    public int IntervaloS { get; set; } = 60;
}

public sealed class ImportadorSharePoint(ImportadorCfg cfg, string urlLocal, ILogger<ImportadorSharePoint> log) : BackgroundService
{
    public static readonly string ClaveInterna = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    public const string CabeceraClave = "X-Traza-Importador", CabeceraCuenta = "X-Traza-Cuenta";

    /* Cuenta del técnico si el pedido lo hace este importador (localhost + clave de este proceso); si no, null. */
    public static string? CuentaImportada(HttpContext ctx)
    {
        if (!ctx.Request.Headers.TryGetValue(CabeceraClave, out var k) || k.ToString().Length == 0) return null;
        var ip = ctx.Connection.RemoteIpAddress;
        if (ip == null || !IPAddress.IsLoopback(ip)) return null;
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(k.ToString()), Encoding.ASCII.GetBytes(ClaveInterna))) return null;
        var c = ctx.Request.Headers[CabeceraCuenta].ToString().Trim();
        return c.Length is > 0 and <= 100 && c.All(ch => char.IsLetterOrDigit(ch) || ch is '.' or '_' or '-' or '\\') ? c : null;
    }

    static readonly Dictionary<(string banco, string clase), string> Rutas = new()
    {
        [("presion", "prueba")] = "cp/api/pruebas", [("presion", "descarte")] = "cp/api/descartes",
        [("temperatura", "prueba")] = "ct/api/pruebas", [("temperatura", "descarte")] = "ct/api/descartes",
    };
    public string Estado { get; private set; } = "sin iniciar";
    public DateTime? UltimaRevision { get; private set; }
    public int Importados { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        if (!Directory.Exists(cfg.Carpeta)) { Estado = $"No existe la carpeta {cfg.Carpeta}"; log.LogWarning("Importador SharePoint: {e}", Estado); }
        log.LogInformation("Importador SharePoint: {c} cada {s} s → {u}", cfg.Carpeta, cfg.IntervaloS, urlLocal);
        using var h = new HttpClientHandler { UseDefaultCredentials = true };
        using var http = new HttpClient(h) { BaseAddress = new Uri(urlLocal.TrimEnd('/') + "/"), Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.Add(CabeceraClave, ClaveInterna);
        try { await Task.Delay(TimeSpan.FromSeconds(20), ct); } catch (OperationCanceledException) { return; }   // que TRAZA termine de arrancar
        while (!ct.IsCancellationRequested)
        {
            try { await Revisar(http, ct); UltimaRevision = DateTime.Now; }
            catch (Exception e) { Estado = "Error: " + e.Message; log.LogWarning(e, "Importador SharePoint"); }
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Max(15, cfg.IntervaloS)), ct); } catch (OperationCanceledException) { }
        }
    }

    async Task Revisar(HttpClient http, CancellationToken ct)
    {
        if (!Directory.Exists(cfg.Carpeta)) { Estado = $"No existe la carpeta {cfg.Carpeta}"; return; }
        int n = 0;
        foreach (var dirTec in Directory.GetDirectories(cfg.Carpeta))
        {
            var pend = Path.Combine(dirTec, "pendientes");
            if (!Directory.Exists(pend)) continue;
            foreach (var meta in Directory.GetFiles(pend, "*.meta.json").OrderBy(f => File.GetLastWriteTimeUtc(f)))
            {
                if (ct.IsCancellationRequested) return;
                if (await Importar(http, dirTec, meta)) n++;
            }
        }
        Estado = $"Revisado {DateTime.Now:dd/MM HH:mm}: {n} envío(s) procesado(s)";
    }

    /* true = procesado (con acuse); false = se deja para la próxima vuelta (todavía sincronizando o TRAZA no respondió). */
    async Task<bool> Importar(HttpClient http, string dirTec, string rutaMeta)
    {
        var carpetaCuenta = Path.GetFileName(dirTec);
        JsonObject? m;
        try { m = JsonNode.Parse(await File.ReadAllTextAsync(rutaMeta)) as JsonObject; }
        catch (IOException) { return false; }                       // OneDrive lo está escribiendo
        catch (JsonException) { m = null; }
        string? id = (string?)m?["id"], banco = (string?)m?["banco"], clase = (string?)m?["clase"], cuenta = (string?)m?["cuenta"], hash = (string?)m?["hash"], archivo = (string?)m?["archivo"];
        if (m == null || id == null || banco == null || clase == null || cuenta == null || hash == null || archivo == null || archivo.Contains('/') || archivo.Contains('\\'))
            return await Cerrar(dirTec, rutaMeta, null, id ?? Path.GetFileName(rutaMeta), clase ?? "?", 400, Error("El aviso del envío (.meta.json) está incompleto."));
        var rutaCuerpo = Path.Combine(Path.GetDirectoryName(rutaMeta)!, archivo);   // también se mueve si se rechaza aquí
        var corta = cuenta.Contains('\\') ? cuenta[(cuenta.LastIndexOf('\\') + 1)..] : cuenta;
        if (!corta.Equals(carpetaCuenta, StringComparison.OrdinalIgnoreCase))
            return await Cerrar(dirTec, rutaMeta, rutaCuerpo, id, clase, 403, Error($"El envío dice ser de «{cuenta}», pero está en la carpeta de «{carpetaCuenta}»."));
        if (!Rutas.TryGetValue((banco, clase), out var ruta))
            return await Cerrar(dirTec, rutaMeta, rutaCuerpo, id, clase, 400, Error($"Tipo de envío desconocido: {banco}/{clase}."));
        byte[] cuerpo;
        try { cuerpo = await File.ReadAllBytesAsync(rutaCuerpo); }
        catch (FileNotFoundException) { return false; }              // el .json todavía no bajó de SharePoint
        catch (IOException) { return false; }
        if (Convert.ToHexStringLower(SHA256.HashData(cuerpo)) != hash)
        {
            // Si después de un día la huella sigue sin coincidir, no es sincronización: el archivo se cambió.
            if (DateTime.UtcNow - File.GetLastWriteTimeUtc(rutaMeta) < TimeSpan.FromDays(1)) return false;
            return await Cerrar(dirTec, rutaMeta, rutaCuerpo, id, clase, 409, Error("La huella del archivo no coincide con la del envío: se modificó después de enviarse."));
        }
        using var req = new HttpRequestMessage(HttpMethod.Post, ruta) { Content = new ByteArrayContent(cuerpo) };
        req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        req.Headers.Add(CabeceraCuenta, cuenta);
        int st; string txt;
        try { using var r = await http.SendAsync(req); st = (int)r.StatusCode; txt = await r.Content.ReadAsStringAsync(); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { log.LogWarning("Importador: TRAZA no respondió ({m}); se reintenta", e.Message); return false; }
        if (st >= 500 || st == 401) { log.LogWarning("Importador: {id} → HTTP {st}; se reintenta", id, st); return false; }
        log.LogInformation("Importador: {cuenta} {banco}/{clase} {id} → HTTP {st}", cuenta, banco, clase, id, st);
        Importados++;
        return await Cerrar(dirTec, rutaMeta, rutaCuerpo, id, clase, st, txt);
    }
    static string Error(string msg) => JsonSerializer.Serialize(new { error = msg });

    /* Deja el acuse (respuesta de TRAZA tal cual) en <cuenta>\acuses\ y mueve el envío a <cuenta>\procesados\. */
    async Task<bool> Cerrar(string dirTec, string rutaMeta, string? rutaCuerpo, string id, string clase, int status, string respuesta)
    {
        var acuses = Path.Combine(dirTec, "acuses"); Directory.CreateDirectory(acuses);
        JsonNode? resp; try { resp = JsonNode.Parse(respuesta); } catch { resp = JsonValue.Create(respuesta); }
        var acuse = new JsonObject { ["version"] = 1, ["id"] = id, ["clase"] = clase, ["status"] = status, ["respuesta"] = resp, ["procesado"] = DateTimeOffset.Now.ToString("o") };
        var destino = Path.Combine(acuses, $"{clase}_{Seguro(id)}.acuse.json");
        await File.WriteAllTextAsync(destino + ".tmp", acuse.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        File.Move(destino + ".tmp", destino, true);
        var proc = Path.Combine(dirTec, "procesados"); Directory.CreateDirectory(proc);
        foreach (var f in new[] { rutaCuerpo, rutaMeta })
            if (f != null && File.Exists(f)) try { File.Move(f, Path.Combine(proc, Path.GetFileName(f)), true); } catch (IOException e) { log.LogWarning("Importador: no se pudo mover {f}: {m}", f, e.Message); }
        if (status != 200) log.LogWarning("Importador: {id} ({clase}) quedó con HTTP {st}: {r}", id, clase, status, respuesta.Length > 300 ? respuesta[..300] : respuesta);
        return true;
    }
    static string Seguro(string s) => new(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
}
