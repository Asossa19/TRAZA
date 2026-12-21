// TRAZA · Correo y SharePoint sin Outlook ni OneDrive (21-12-2026), para cuando TRAZA viva en el servidor de TI. Usa Microsoft Graph con una
// identidad propia de la aplicación. APAGADO por defecto: en la PC del responsable todo sigue con Outlook y OneDrive.
//   Correo:Modo      = Outlook (hoy) | Graph        Correo:Buzon = traza@…  (buzón desde el que se envía)
//   SharePoint:Modo  = OneDrive (hoy) | Graph       (la dirección es la misma de siempre: GestorCT:SharePointUrl)
//   Graph:Inquilino, Graph:Aplicacion y Graph:Certificado (huella del certificado instalado en Windows; recomendado) o Graph:Secreto
//   (solo por variable de entorno Graph__Secreto: nunca en un archivo del repositorio).
// Permisos mínimos que da TI: Mail.Send limitado a ese buzón y Sites.Selected con escritura solo en el sitio DIPE.
// Comprobar la configuración: Traza.exe probar-m365 [correo de prueba]
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Nodes;

public sealed class GraphCfg
{
    public string Inquilino { get; set; } = "";     // Id. del directorio (tenant)
    public string Aplicacion { get; set; } = "";    // Id. de la aplicación registrada
    public string Certificado { get; set; } = "";   // huella SHA-1, como la muestra Windows
    public string Secreto { get; set; } = "";
    public string Url { get; set; } = "https://graph.microsoft.com/v1.0";
    public string Acceso { get; set; } = "https://login.microsoftonline.com";
    /* Qué falta para poder usarlo; null = completo. */
    public string? Falta()
    {
        var l = new List<string>();
        if (Inquilino.Length == 0) l.Add("Graph:Inquilino"); if (Aplicacion.Length == 0) l.Add("Graph:Aplicacion");
        if (Certificado.Length == 0 && Secreto.Length == 0) l.Add("Graph:Certificado");
        if (new[] { Url, Acceso }.Any(u => !Uri.TryCreate(u, UriKind.Absolute, out var x) || x.Scheme != "https" && !x.IsLoopback)) l.Add("direcciones https");
        return l.Count == 0 ? null : "falta " + string.Join(", ", l);
    }
}

/* Mensaje ya redactado para la persona; el detalle técnico va en Message también, corto. */
public sealed class ErrorM365(string mensaje, HttpStatusCode? codigo = null) : InvalidOperationException(mensaje) { public HttpStatusCode? Codigo { get; } = codigo; }

public sealed class Graph(GraphCfg cfg)
{
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromMinutes(5) };
    readonly SemaphoreSlim uno = new(1, 1); string? pase; DateTime vence;

    static string B64(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    X509Certificate2 Certificado()
    {
        var huella = new string(cfg.Certificado.Where(Uri.IsHexDigit).ToArray());
        foreach (var lugar in new[] { StoreLocation.LocalMachine, StoreLocation.CurrentUser })
        {
            using var s = new X509Store(StoreName.My, lugar); s.Open(OpenFlags.ReadOnly);
            if (s.Certificates.Find(X509FindType.FindByThumbprint, huella, false).FirstOrDefault(c => c.HasPrivateKey) is { } c) return c;
        }
        throw new ErrorM365("No está instalado en Windows el certificado de Microsoft 365 de TRAZA (Graph:Certificado), o la cuenta de TRAZA no puede leer su llave.");
    }
    /* Prueba de identidad firmada con el certificado: la llave nunca sale de la máquina. */
    string Asercion(string destino)
    {
        using var c = Certificado(); using var rsa = c.GetRSAPrivateKey() ?? throw new ErrorM365("El certificado de Microsoft 365 debe ser RSA.");
        var ya = DateTimeOffset.UtcNow;
        var cab = new JsonObject { ["alg"] = "PS256", ["typ"] = "JWT", ["x5t#S256"] = B64(SHA256.HashData(c.RawData)) };
        var cue = new JsonObject { ["aud"] = destino, ["iss"] = cfg.Aplicacion, ["sub"] = cfg.Aplicacion, ["jti"] = Guid.NewGuid().ToString(), ["nbf"] = ya.AddMinutes(-1).ToUnixTimeSeconds(), ["exp"] = ya.AddMinutes(8).ToUnixTimeSeconds() };
        var t = B64(Encoding.UTF8.GetBytes(cab.ToJsonString())) + "." + B64(Encoding.UTF8.GetBytes(cue.ToJsonString()));
        return t + "." + B64(rsa.SignData(Encoding.ASCII.GetBytes(t), HashAlgorithmName.SHA256, RSASignaturePadding.Pss));
    }
    async Task<string> Pase(bool nuevo)
    {
        await uno.WaitAsync();
        try
        {
            if (!nuevo && pase != null && DateTime.UtcNow < vence) return pase;
            if (cfg.Falta() is { } f) throw new ErrorM365("La conexión con Microsoft 365 no está completa: " + f + ".");
            var destino = $"{cfg.Acceso.TrimEnd('/')}/{cfg.Inquilino}/oauth2/v2.0/token";
            var d = new Dictionary<string, string> { ["client_id"] = cfg.Aplicacion, ["scope"] = "https://graph.microsoft.com/.default", ["grant_type"] = "client_credentials" };
            if (cfg.Certificado.Length > 0) { d["client_assertion_type"] = "urn:ietf:params:oauth:client-assertion-type:jwt-bearer"; d["client_assertion"] = Asercion(destino); }
            else d["client_secret"] = cfg.Secreto;
            HttpResponseMessage r;
            try { r = await http.PostAsync(destino, new FormUrlEncodedContent(d)); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { throw new ErrorM365("No se pudo llegar a Microsoft 365 para identificarse: " + e.Message); }
            using (r)
            {
                var j = Leer(await r.Content.ReadAsStringAsync());
                if (!r.IsSuccessStatusCode) throw new ErrorM365("Microsoft 365 no aceptó la identidad de TRAZA: " + Primera((string?)j?["error_description"] ?? r.StatusCode.ToString()), r.StatusCode);
                pase = (string?)j?["access_token"] ?? throw new ErrorM365("Microsoft 365 respondió sin pase de acceso.");
                vence = DateTime.UtcNow.AddSeconds(Math.Max(60, (int?)j["expires_in"] ?? 3600) - 60);
                return pase;
            }
        }
        finally { uno.Release(); }
    }
    static JsonNode? Leer(string t) { try { return JsonNode.Parse(t); } catch (System.Text.Json.JsonException) { return null; } }
    static string Primera(string s) => s.Split('\r', '\n')[0] is { Length: > 300 } l ? l[..300] : s.Split('\r', '\n')[0];

    /* Un pedido a Graph. Si pide esperar (429, 503) se respeta su espera. «unaVez» (enviar un correo): si se corta la conexión no se repite,
       porque pudo haber salido. nada404: no existir es una respuesta normal. */
    public async Task<JsonNode?> Pedir(HttpMethod m, string ruta, Func<HttpContent>? cuerpo = null, bool unaVez = false, bool nada404 = false)
    {
        var url = ruta.StartsWith("http") ? ruta : cfg.Url.TrimEnd('/') + ruta; var renovado = false;
        if (!url.StartsWith(cfg.Url.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)) throw new ErrorM365("Microsoft 365 devolvió una dirección inesperada.");   // el pase no se manda a otro sitio
        for (var i = 0; ; i++)
        {
            using var q = new HttpRequestMessage(m, url); q.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await Pase(false)); q.Content = cuerpo?.Invoke();
            HttpResponseMessage r;
            try { r = await http.SendAsync(q); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                if (unaVez) throw new ErrorM365("Se cortó la comunicación con Microsoft 365 al enviar. Revise los Elementos enviados del buzón de TRAZA antes de repetirlo: pudo haber salido.");
                if (i >= 3) throw new ErrorM365("No se pudo llegar a Microsoft 365: " + e.Message);
                await Task.Delay(TimeSpan.FromSeconds(1 << i)); continue;
            }
            using (r)
            {
                if (r.IsSuccessStatusCode) return Leer(await r.Content.ReadAsStringAsync());
                if (r.StatusCode == HttpStatusCode.NotFound && nada404) return null;
                if (r.StatusCode == HttpStatusCode.Unauthorized && !renovado) { renovado = true; await Pase(true); continue; }
                if (i < 3 && (r.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable || !unaVez && r.StatusCode is (HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout)))
                {
                    var espera = r.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(1 << i);
                    await Task.Delay(espera > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : espera); continue;
                }
                var e = Leer(await r.Content.ReadAsStringAsync())?["error"];
                throw new ErrorM365(r.StatusCode == HttpStatusCode.Forbidden ? "Microsoft 365 no le da permiso a TRAZA para esto. " + Primera((string?)e?["message"] ?? "")
                    : $"Microsoft 365 respondió {(int)r.StatusCode}: {Primera((string?)e?["message"] ?? r.ReasonPhrase ?? "")}", r.StatusCode);
            }
        }
    }
    public static HttpContent Json(JsonNode n) => new StringContent(n.ToJsonString(), Encoding.UTF8, "application/json");
}

/* ================= Dónde se guardan los documentos de una ronda =================
   Las rutas son relativas a la raíz de cada depósito. */
public interface IDeposito
{
    Task<HashSet<string>> Listar(string carpeta);          // archivos (con «/») dentro de la carpeta; vacío si no existe
    Task<bool> HayCarpeta(string carpeta);
    Task Escribir(string ruta, byte[] datos);
    Task Mover(string de, string a);                       // archivo o carpeta; crea la carpeta de destino
}

/* Una carpeta de disco: la del servidor y la de SharePoint que sincroniza OneDrive. */
public sealed class DepositoDisco(string raiz) : IDeposito
{
    string R(string r) => Path.Combine(raiz, r.Replace('/', Path.DirectorySeparatorChar));
    public Task<HashSet<string>> Listar(string carpeta)
    {
        var d = R(carpeta);
        return Task.FromResult(new HashSet<string>(Directory.Exists(d) ? Directory.EnumerateFiles(d, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(d, f).Replace(Path.DirectorySeparatorChar, '/')) : [], StringComparer.OrdinalIgnoreCase));
    }
    public Task<bool> HayCarpeta(string carpeta) => Task.FromResult(Directory.Exists(R(carpeta)));
    public Task Escribir(string ruta, byte[] b)
    {
        var f = R(ruta); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f + ".tmp", b); File.Move(f + ".tmp", f, true); return Task.CompletedTask;
    }
    public Task Mover(string de, string a)
    {
        string x = R(de), y = R(a); Directory.CreateDirectory(Path.GetDirectoryName(y)!);
        if (Directory.Exists(x)) Directory.Move(x, y); else File.Move(x, y, true);
        return Task.CompletedTask;
    }
}

/* La biblioteca de SharePoint, directo por Graph. direccion: https://<empresa>.sharepoint.com/sites/<sitio>/<biblioteca>/<carpeta…> */
public sealed class DepositoSharePoint(Graph graph, string direccion) : IDeposito
{
    readonly SemaphoreSlim uno = new(1, 1); string? unidad; string raiz = "";
    readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> carpetas = new(StringComparer.OrdinalIgnoreCase);   // ruta → id
    static string Limpia(string r) => string.Join('/', r.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries));
    static string Esc(string r) => string.Join('/', r.Split('/').Select(Uri.EscapeDataString));

    /* Ubica el sitio y la biblioteca una sola vez. */
    async Task<string> Unidad()
    {
        if (unidad != null) return unidad;
        await uno.WaitAsync();
        try
        {
            if (unidad != null) return unidad;
            var u = new Uri(direccion.TrimEnd('/')); var s = Uri.UnescapeDataString(u.AbsolutePath).Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (s.Length < 3 || s[0] is not ("sites" or "teams")) throw new ErrorM365("La dirección de SharePoint no es válida (se espera https://…/sites/<sitio>/<biblioteca>/<carpeta>).");
            var sitio = (string?)(await graph.Pedir(HttpMethod.Get, $"/sites/{u.Host}:/{s[0]}/{Uri.EscapeDataString(s[1])}"))?["id"] ?? throw new ErrorM365("No se encontró el sitio de SharePoint.");
            var url = $"/sites/{sitio}/drives?$select=id,name,webUrl"; string? hallada = null; var bibl = $"/{s[0]}/{s[1]}/{s[2]}";
            while (url != null && hallada == null)
            {
                var j = await graph.Pedir(HttpMethod.Get, url);
                hallada = (string?)(j?["value"] as JsonArray)?.FirstOrDefault(d => string.Equals(Uri.UnescapeDataString(new Uri((string)d!["webUrl"]!).AbsolutePath).TrimEnd('/'), bibl, StringComparison.OrdinalIgnoreCase))?["id"];
                url = (string?)j?["@odata.nextLink"];
            }
            raiz = string.Join('/', s.Skip(3));
            return unidad = hallada ?? throw new ErrorM365($"No se encontró la biblioteca «{s[2]}» en el sitio {s[1]}.");
        }
        finally { uno.Release(); }
    }
    async Task<string> Ruta(string r) { var u = await Unidad(); var c = Limpia(raiz + "/" + r); return c.Length == 0 ? $"/drives/{u}/root" : $"/drives/{u}/root:/{Esc(c)}"; }
    public async Task<bool> HayCarpeta(string carpeta) => (await graph.Pedir(HttpMethod.Get, await Ruta(carpeta) + "?$select=id,folder", nada404: true))?["folder"] != null;

    public async Task<HashSet<string>> Listar(string carpeta)
    {
        var res = new HashSet<string>(StringComparer.OrdinalIgnoreCase); var cola = new Queue<string>([""]);
        while (cola.TryDequeue(out var sub))
        {
            string? url = await Ruta(carpeta + "/" + sub); url += (url.EndsWith("/root") ? "/children" : ":/children") + "?$select=name,folder&$top=200";
            while (url != null)
            {
                var j = await graph.Pedir(HttpMethod.Get, url, nada404: true); if (j == null) break;
                foreach (var x in j["value"] as JsonArray ?? [])
                {
                    var n = (string)x!["name"]!; var rel = sub.Length == 0 ? n : sub + "/" + n;
                    if (x["folder"] == null) res.Add(rel); else if (n != "Retirados") cola.Enqueue(rel);
                }
                url = (string?)j["@odata.nextLink"];
            }
        }
        return res;
    }
    /* Crea la carpeta y las que falten arriba; devuelve su id. */
    async Task<string> Carpeta(string ruta)
    {
        ruta = Limpia(ruta); if (carpetas.TryGetValue(ruta, out var ya)) return ya;
        var x = await graph.Pedir(HttpMethod.Get, await Ruta(ruta) + "?$select=id", nada404: true); var id = (string?)x?["id"];
        if (id == null)
        {
            if (ruta.Length == 0) throw new ErrorM365("No existe la carpeta de TRAZA en SharePoint. Créela o corrija su dirección.");
            var i = ruta.LastIndexOf('/'); var arriba = await Carpeta(i < 0 ? "" : ruta[..i]);
            try { id = (string?)(await graph.Pedir(HttpMethod.Post, $"/drives/{await Unidad()}/items/{arriba}/children", () => Graph.Json(new JsonObject { ["name"] = ruta[(i + 1)..], ["folder"] = new JsonObject(), ["@microsoft.graph.conflictBehavior"] = "fail" })))?["id"]; }
            catch (ErrorM365 e) when (e.Codigo == HttpStatusCode.Conflict) { id = (string?)(await graph.Pedir(HttpMethod.Get, await Ruta(ruta) + "?$select=id"))?["id"]; }   // otro la creó mientras tanto
        }
        return carpetas[ruta] = id ?? throw new ErrorM365($"No se pudo crear la carpeta «{ruta}» en SharePoint.");
    }
    static string Padre(string r) { r = Limpia(r); var i = r.LastIndexOf('/'); return i < 0 ? "" : r[..i]; }
    public async Task Escribir(string ruta, byte[] b)
    {
        for (var i = 0; ; i++)
        {
            await Carpeta(Padre(ruta));
            try
            {
                await graph.Pedir(HttpMethod.Put, await Ruta(ruta) + ":/content", () => { var c = new ByteArrayContent(b); c.Headers.ContentType = new("application/octet-stream"); return c; });
                return;
            }
            catch (ErrorM365 e) when (i == 0 && e.Codigo is (HttpStatusCode.NotFound or HttpStatusCode.Conflict)) { carpetas.Clear(); }   // alguien movió la carpeta: se vuelve a ubicar
        }
    }
    public async Task Mover(string de, string a)
    {
        a = Limpia(a); carpetas.Clear(); var destino = await Carpeta(Padre(a));
        await graph.Pedir(HttpMethod.Patch, await Ruta(de), () => Graph.Json(new JsonObject { ["parentReference"] = new JsonObject { ["id"] = destino }, ["name"] = a[(a.LastIndexOf('/') + 1)..] }));
        carpetas.Clear();
    }
}

/* ================= Correo desde el buzón de TRAZA ================= */
public sealed class CorreoGraph(Graph graph, string buzon)
{
    public string Buzon => buzon;
    public const int MaxAdjuntos = 3_000_000;   // límite de Microsoft para enviar en un solo paso
    /* Sale del buzón de TRAZA; las respuestas van a quien lo envió. */
    public async Task Enviar(IEnumerable<string> para, IEnumerable<string> cc, string asunto, string html, IReadOnlyList<string> archivos, (string Correo, string Nombre)? responderA)
    {
        if (buzon.Length == 0) throw new ErrorM365("Falta indicar el buzón de TRAZA (Correo:Buzon).");
        var peso = archivos.Sum(f => new FileInfo(f).Length);
        if (peso > MaxAdjuntos) throw new ErrorM365($"Los adjuntos pesan {peso / 1_000_000.0:0.0} MB y el buzón de TRAZA admite hasta 3 MB. Envíe el correo con los enlaces a SharePoint.");
        static JsonArray Dir(IEnumerable<string> l) => new(l.Select(x => (JsonNode)new JsonObject { ["emailAddress"] = new JsonObject { ["address"] = x } }).ToArray());
        var adj = new JsonArray();
        void Poner(string f, string nombre, string? cid)
        {
            var o = new JsonObject { ["@odata.type"] = "#microsoft.graph.fileAttachment", ["name"] = nombre, ["contentBytes"] = Convert.ToBase64String(File.ReadAllBytes(f)),
                ["contentType"] = Path.GetExtension(f).ToLowerInvariant() switch { ".pdf" => "application/pdf", ".zip" => "application/zip", ".png" => "image/png", _ => "application/octet-stream" } };
            if (cid != null) { o["isInline"] = true; o["contentId"] = cid; }
            adj.Add(o);
        }
        foreach (var n in GestorCT.CorreoOutlook.Logos) if (GestorCT.CorreoOutlook.RutaLogo(n) is { Length: > 0 } f) Poner(f, n, n);
        foreach (var f in archivos) Poner(f, Path.GetFileName(f), null);
        var m = new JsonObject { ["subject"] = asunto, ["body"] = new JsonObject { ["contentType"] = "HTML", ["content"] = html }, ["toRecipients"] = Dir(para), ["ccRecipients"] = Dir(cc), ["attachments"] = adj };
        if (responderA is { } r) m["replyTo"] = new JsonArray(new JsonObject { ["emailAddress"] = new JsonObject { ["address"] = r.Correo, ["name"] = r.Nombre } });
        var pedido = new JsonObject { ["message"] = m, ["saveToSentItems"] = true };   // una sola vez: si hay que reintentar se vuelve a escribir el mismo
        await graph.Pedir(HttpMethod.Post, $"/users/{Uri.EscapeDataString(buzon)}/sendMail", () => Graph.Json(pedido), unaVez: true);
    }
}

/* ================= Configuración ================= */
public sealed record Microsoft365(DepositoSharePoint? SharePoint, CorreoGraph? Correo, string? Problema)
{
    public static Microsoft365 Crear(IConfiguration c)
    {
        bool Usa(string k, string hoy)
        {
            var v = c[k]; if (string.IsNullOrWhiteSpace(v) || v.Equals(hoy, StringComparison.OrdinalIgnoreCase)) return false;
            return v.Equals("Graph", StringComparison.OrdinalIgnoreCase) ? true : throw new InvalidOperationException($"{k} debe ser «{hoy}» o «Graph»; dice «{v}».");
        }
        bool correo = Usa("Correo:Modo", "Outlook"), sp = Usa("SharePoint:Modo", "OneDrive");
        if (!correo && !sp) return new(null, null, null);
        var cfg = c.GetSection("Graph").Get<GraphCfg>() ?? new(); var g = new Graph(cfg); var url = c["GestorCT:SharePointUrl"] ?? ""; var buzon = (c["Correo:Buzon"] ?? "").Trim();
        var falta = new[] { cfg.Falta(), sp && url.Length == 0 ? "falta GestorCT:SharePointUrl" : null, correo && buzon.Length == 0 ? "falta Correo:Buzon" : null }.Where(x => x != null).ToList();
        return new(sp && url.Length > 0 ? new(g, url) : null, correo ? new(g, buzon) : null, falta.Count == 0 ? null : string.Join("; ", falta));
    }

    /* Traza.exe probar-m365 [correo]: para el día en que TI dé los permisos. Solo lee, salvo el correo de prueba si se pide. */
    public static async Task<int> Probar(IConfiguration c, string? destino)
    {
        var mal = 0;
        async Task Paso(string que, Func<Task<string>> f) { try { Console.WriteLine($"  OK     {que}: {await f()}"); } catch (Exception e) { mal++; Console.WriteLine($"  FALLA  {que}: {e.Message}"); } }
        Microsoft365 m; try { m = Crear(c); } catch (InvalidOperationException e) { Console.WriteLine(e.Message); return 1; }
        if (m.SharePoint == null && m.Correo == null && m.Problema == null) { Console.WriteLine("Microsoft 365 está apagado: se usan Outlook y OneDrive (Correo:Modo y SharePoint:Modo)."); return 0; }
        if (m.Problema != null) { Console.WriteLine("Configuración incompleta: " + m.Problema); return 1; }
        if (m.SharePoint is { } s) await Paso("SharePoint, carpeta de TRAZA", async () => await s.HayCarpeta("") ? $"existe; {(await s.HayCarpeta("Verificaciones") ? "tiene" : "todavía no tiene")} la carpeta Verificaciones" : throw new ErrorM365("no existe la carpeta."));
        if (m.Correo is { } k)
            if (string.IsNullOrWhiteSpace(destino)) Console.WriteLine($"  —      Correo desde {k.Buzon}: agregue una dirección para enviar una prueba.");
            else await Paso("Correo de prueba", async () => { await k.Enviar([destino], [], "[TRAZA] Prueba de correo", "<p>Prueba de envío de TRAZA. No hace falta responder.</p>", [], null); return $"enviado de {k.Buzon} a {destino}"; });
        return mal == 0 ? 0 : 1;
    }
}
