// TRAZA · Documentos de la ronda (15-12-2026): UN SOLO informe general por ronda con temperatura y presión, y los documentos de
// cada prueba aprobada de las dos magnitudes. /ct y /cp usan exactamente lo mismo (mismas rutas, misma ventana de correo):
//   - «Descargar informe (PDF)»: el informe general de la ronda (portada con el resumen + temperatura + presión).
//   - «Descargar todo (.zip)»: la carpeta de la ronda: el informe general y Temperatura\ y Presión\ con el PDF y el Excel de cada
//     prueba aprobada.
//   - «Guardar en SharePoint» y guardado AUTOMÁTICO al aprobar (o al cambiar algo de una prueba aprobada o de la ronda): la misma
//     carpeta en DIPE › TRAZA › Verificaciones › <central> › <ronda>, y una copia igual en el servidor (TRAZA_datos\documentos_rondas).
//     Solo se reescribe lo que cambió (SharePoint guarda las versiones anteriores); lo que deja de estar aprobado pasa a «Retirados».
//     La copia de SharePoint la firma quien cerró la ronda (abierta: firma en blanco), no quien pulsa el botón.
//   - «Enviar por correo»: un solo correo por ronda con las dos magnitudes (enlaces a SharePoint o el PDF y el .zip adjuntos).
// Cada módulo aporta una FuenteRonda (sus pruebas aprobadas, su sección del informe, sus documentos y su bitácora).
using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

public sealed record PruebaDoc(string Id, string Tag, string Inicio, string Huella);
/* Fila de «Resultados por tag» del correo. Alcanzada/AlcanzadaBien: solo temperatura (clase alcanzada frente a la del sensor). */
public sealed record FilaCorreo(string Tag, string? Descripcion, string Fecha, string Detalle, string? Alcanzada, bool AlcanzadaBien, string? Resultado, string Error);
public sealed record ResumenMagnitud(int Tags, int Aprobados, int Cumplen, int NoCumplen, List<FilaCorreo> Filas);
/* Sección del informe general: los scripts que la dibujan, la llamada JS (con D = datos y LOGO) y una huella de sus datos. */
public sealed record SeccionInforme(string[] Scripts, string Llamada, string Datos, string Huella, ResumenMagnitud Resumen);
public sealed record FirmaRonda(string? Nombre, string? Cuenta);
public sealed record CorreoRondaDto(string? Para, string? Cc, string? Asunto, string? Mensaje, string? MensajeHtml, bool? Pdf, bool? Zip, bool? Enlaces = null);

public sealed class FuenteRonda
{
    public required string Clave { get; init; }      // temperatura | presion
    public required string Titulo { get; init; }     // Temperatura | Presión (también es el nombre de su carpeta)
    public required string Magnitud { get; init; }   // «sensores de temperatura»
    public required Func<long, List<PruebaDoc>> Aprobadas { get; init; }
    public required Func<string, Task<(byte[] Pdf, byte[] Xlsx)>> Documentos { get; init; }
    public required Func<long, FirmaRonda?, SeccionInforme?> Seccion { get; init; }
    public required Action<string, string, string, string> Bitacora { get; init; }
    public required Func<HttpContext, (string Cuenta, string Nombre, bool Admin)?> Usuario { get; init; }
    public required Func<string, string?> NombreDe { get; init; }
}

public sealed class DocumentosRonda : BackgroundService
{
    readonly GestorCT.Pdf pdf; readonly string local; readonly string? spCarpeta, spUrl; readonly ILogger<DocumentosRonda> log;
    public DocumentosRonda(GestorCT.Pdf pdf, string carpetaLocal, string? spCarpeta, string? spUrl, ILogger<DocumentosRonda> log)
    {
        this.pdf = pdf; local = Path.GetFullPath(carpetaLocal); this.spCarpeta = string.IsNullOrWhiteSpace(spCarpeta) ? null : spCarpeta;
        this.spUrl = string.IsNullOrWhiteSpace(spUrl) ? null : spUrl; this.log = log; Instancia = this;
    }
    public static DocumentosRonda? Instancia { get; private set; }
    /* Lo llaman los módulos al registrar en su bitácora algo de una prueba, una foto o una ronda (y el calendario central). */
    public static void AvisarCambio(string? accion = null)
    {
        if (accion != null && !(accion.StartsWith("prueba.") || accion.StartsWith("foto.") || accion.StartsWith("ronda.")) || accion is "ronda.sharepoint" or "ronda.correo") return;
        Instancia?.Avisar();
    }
    public RondasCentrales? Rondas { get; set; }
    readonly List<FuenteRonda> fuentes = new();
    public void Registrar(FuenteRonda f) { lock (fuentes) { fuentes.RemoveAll(x => x.Clave == f.Clave); fuentes.Add(f); fuentes.Sort((a, b) => Orden(a.Clave).CompareTo(Orden(b.Clave))); } }
    static int Orden(string k) => k == "temperatura" ? 0 : 1;
    List<FuenteRonda> Fuentes { get { lock (fuentes) return fuentes.ToList(); } }
    readonly SemaphoreSlim senal = new(0, 1), uno = new(1, 1);
    public void Avisar() { try { senal.Release(); } catch (SemaphoreFullException) { } }
    public bool SharePointListo => spCarpeta != null && spUrl != null && Directory.Exists(spCarpeta);
    public string CarpetaLocal => local;
    const string VersionPlantilla = "1";
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromSeconds(45), ct); } catch (OperationCanceledException) { return; }
        while (!ct.IsCancellationRequested)
        {
            try { var r = await SincronizarTodo(); if (r.Length > 0) log.LogInformation("Documentos de rondas: {r}", r); }
            catch (Exception e) { log.LogError(e, "Documentos de rondas: no se pudieron actualizar"); }
            try
            {
                await senal.WaitAsync(TimeSpan.FromMinutes(30), ct);
                await Task.Delay(TimeSpan.FromSeconds(8), ct);   // junta varias aprobaciones seguidas en una sola pasada
                senal.Wait(0);
            }
            catch (OperationCanceledException) { return; }
        }
    }

    /* ================= Nombres y carpetas ================= */
    static string S(IDictionary<string, object?> r, string k) => r.TryGetValue(k, out var v) && v is not null and not DBNull ? Convert.ToString(v, CI) ?? "" : "";
    public static string Seg(string? s, string siVacio)
    {
        var inval = Path.GetInvalidFileNameChars();
        var r = new string((s ?? "").Select(c => inval.Contains(c) || c < 32 ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (r.Length > 90) r = r[..90].TrimEnd();
        return r.Length == 0 ? siVacio : r;
    }
    static string NombreRonda(IDictionary<string, object?> r) { string nom = S(r, "nombre"), cen = S(r, "central"); return nom.StartsWith(cen, StringComparison.OrdinalIgnoreCase) ? nom : $"{cen} - {nom}"; }
    /* Verificaciones\<central>\<ronda> (la misma ruta en SharePoint, en la copia del servidor y dentro del .zip). */
    public static string[] Segmentos(IDictionary<string, object?> r) => ["Verificaciones", Seg(S(r, "central"), "Sin central"), Seg(NombreRonda(r), "Ronda")];
    public static string NombreInforme(IDictionary<string, object?> r)
    {
        string nom = S(r, "nombre"), cen = S(r, "central");
        return Seg("Informe general de ronda " + (nom.StartsWith(cen, StringComparison.OrdinalIgnoreCase) ? nom : $"{cen} {nom}"), "Informe general de ronda") + ".pdf";
    }
    public static string NombreZip(IDictionary<string, object?> r) => Seg(NombreRonda(r), "Ronda") + ".zip";
    static string NombrePrueba(PruebaDoc p)
    {
        var f = DateTimeOffset.TryParse(p.Inicio, CI, DateTimeStyles.AssumeUniversal, out var d) ? d.ToLocalTime().ToString("yyyy-MM-dd HHmm", CI) : "";
        return Seg($"{p.Tag} {f}".Trim(), "Prueba");
    }
    /* Documentos esperados de la ronda: «Temperatura/<tag fecha>.pdf|.xlsx» y «Presión/…», con la huella de cada prueba. */
    Dictionary<string, (string Huella, FuenteRonda F, string Id, bool Xlsx)> Esperados(long id)
    {
        var e = new Dictionary<string, (string, FuenteRonda, string, bool)>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in Fuentes)
        {
            var usados = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in f.Aprobadas(id))
            {
                var b = NombrePrueba(p); if (!usados.Add(b)) { b += " " + p.Id[..Math.Min(8, p.Id.Length)]; usados.Add(b); }
                e[$"{f.Titulo}/{b}.pdf"] = (p.Huella, f, p.Id, false);
                e[$"{f.Titulo}/{b}.xlsx"] = (p.Huella, f, p.Id, true);
            }
        }
        return e;
    }
    /* Enlaces web de SharePoint: la carpeta (vista de la biblioteca, como el enlace que da SharePoint) y el informe general. */
    public (string Carpeta, string Informe)? Enlaces(IDictionary<string, object?> r)
    {
        if (spUrl == null) return null;
        var u = new Uri(spUrl.TrimEnd('/'));
        var ruta = Uri.UnescapeDataString(u.AbsolutePath).TrimEnd('/');          // /sites/DIPE/Shared Documents/TRAZA
        var biblioteca = ruta[..ruta.LastIndexOf('/')];                           // /sites/DIPE/Shared Documents
        var carpeta = ruta + "/" + string.Join("/", Segmentos(r));
        static string Esc(string x) => string.Join("/", x.Split('/').Select(Uri.EscapeDataString));
        var raiz = u.GetLeftPart(UriPartial.Authority);
        return ($"{raiz}{Esc(biblioteca)}/Forms/AllItems.aspx?id={Uri.EscapeDataString(carpeta)}", $"{raiz}{Esc(carpeta)}/{Uri.EscapeDataString(NombreInforme(r))}");
    }

    /* ================= Informe general (una sola hoja de estilo por sección, aisladas con shadow DOM) ================= */
    List<(FuenteRonda F, SeccionInforme S)> Secciones(long id, FirmaRonda? firma) =>
        Fuentes.Select(f => (f, s: f.Seccion(id, firma))).Where(x => x.s != null).Select(x => (x.f, x.s!)).ToList();
    static string H(object? s) => WebUtility.HtmlEncode(Convert.ToString(s, CI) ?? "");
    static string EnHtml(string json) => json.Replace("</", "<\\/").Replace("<!--", "<\\!--");
    static string Dia(string? iso) => DateTime.TryParse(iso, CI, DateTimeStyles.None, out var d) ? d.ToString("dd/MM/yyyy", CI) : iso ?? "—";
    static string Logo()
    {
        var f = Path.Combine(AppContext.BaseDirectory, "comun", "logo-coopelesca-electricidad.png");
        return File.Exists(f) ? "data:image/png;base64," + Convert.ToBase64String(File.ReadAllBytes(f)) : "";
    }
    public static string EstadoRonda(IDictionary<string, object?> r)
    {
        if (S(r, "cerrada") is "1" or "True" or "true") return "Ronda cerrada";
        var hoy = DateTime.Now.ToString("yyyy-MM-dd", CI);
        return string.CompareOrdinal(hoy, S(r, "inicio")) < 0 ? "Ronda programada" : string.CompareOrdinal(hoy, S(r, "fin")) > 0 ? "Ronda atrasada" : "Ronda en curso";
    }
    FirmaRonda? FirmaOficial(IDictionary<string, object?> r)
    {
        if (EstadoRonda(r) != "Ronda cerrada" || S(r, "cerrada_por") is not { Length: > 0 } c) return null;
        return new FirmaRonda(Fuentes.Select(f => { try { return f.NombreDe(c); } catch { return null; } }).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)) ?? c, c);
    }
    static string Huella(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..20];
    string HuellaInforme(IDictionary<string, object?> r, List<(FuenteRonda F, SeccionInforme S)> secs, FirmaRonda? firma) =>
        Huella(string.Join("|", new[] { VersionPlantilla, S(r, "nombre"), S(r, "central"), S(r, "unidad_gen"), S(r, "inicio"), S(r, "fin"), S(r, "cerrada"), S(r, "cerrada_por"), firma?.Nombre ?? "" }
            .Concat(secs.Select(x => x.F.Clave + ":" + x.S.Huella))));

    public string? HtmlInforme(long id, FirmaRonda? firma, bool oficial = false)
    {
        var r = Rondas?.Una(id); if (r == null) return null;
        firma ??= oficial ? FirmaOficial(r) : null;
        return HtmlInforme(r, Secciones(id, firma), firma);
    }
    string HtmlInforme(IDictionary<string, object?> r, List<(FuenteRonda F, SeccionInforme S)> secs, FirmaRonda? firma)
    {
        var logo = Logo();
        var emitido = DateTime.Now;
        var unidades = S(r, "unidad_gen").Length > 0 ? string.Join(" + ", S(r, "unidad_gen").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) : "Toda la central";
        string Fila(FuenteRonda f, ResumenMagnitud m) => $@"<tr><td><b>{H(f.Titulo)}</b></td><td class=""n"">{m.Tags}</td><td class=""n"">{m.Aprobados}</td><td class=""n ok"">{m.Cumplen}</td>
            <td class=""n {(m.NoCumplen > 0 ? "mal" : "")}"">{m.NoCumplen}</td><td class=""n"">{Math.Max(0, m.Tags - m.Aprobados)}</td></tr>";
        var tot = (t: secs.Sum(x => x.S.Resumen.Tags), a: secs.Sum(x => x.S.Resumen.Aprobados), c: secs.Sum(x => x.S.Resumen.Cumplen), n: secs.Sum(x => x.S.Resumen.NoCumplen));
        var noCumplen = secs.SelectMany(x => x.S.Resumen.Filas.Where(f => f.Resultado == "no_cumple").Select(f => (x.F.Titulo, f))).ToList();
        var contenido = string.Join("", secs.Select((x, i) => $"<li><b>{H(x.F.Titulo)}</b> · informe general de verificación de {H(x.F.Magnitud)}: parámetros, indicadores, resultados por tag y detalle de cada sensor.</li>"));
        var faltan = Fuentes.Where(f => !secs.Any(x => x.F.Clave == f.Clave)).Select(f => f.Titulo).ToList();
        var portada = $@"<article class=""port"">
  <header class=""cab""><img src=""{logo}"" alt=""Coopelesca Electricidad"" class=""logo"">
    <div class=""doc""><div class=""tipo"">Informe general de verificación</div><div class=""emisor"">Generación · Unidad de Automatización</div>
    <div class=""meta"">Ronda <b>{H(S(r, "nombre"))}</b> · emitido el {emitido:dd/MM/yyyy HH:mm}</div></div></header>
  <div class=""franja""><i></i><i></i></div>
  <div class=""eti"">Ronda de verificación</div><h1>{H(S(r, "nombre"))}</h1>
  <div class=""sub"">Central <b>{H(S(r, "central"))}</b> · {H(unidades)} · {Dia(S(r, "inicio"))} al {Dia(S(r, "fin"))} · {H(EstadoRonda(r))}</div>
  <h2>Resumen de la ronda</h2>
  <table class=""tabla""><thead><tr><th>Magnitud</th><th class=""n"">Tags de la ronda</th><th class=""n"">Con prueba aprobada</th><th class=""n"">Cumplen</th><th class=""n"">No cumplen</th><th class=""n"">Sin prueba aprobada</th></tr></thead>
    <tbody>{string.Join("", secs.Select(x => Fila(x.F, x.S.Resumen)))}</tbody>
    {(secs.Count > 1 ? $@"<tfoot><tr><td>Total</td><td class=""n"">{tot.t}</td><td class=""n"">{tot.a}</td><td class=""n ok"">{tot.c}</td><td class=""n {(tot.n > 0 ? "mal" : "")}"">{tot.n}</td><td class=""n"">{Math.Max(0, tot.t - tot.a)}</td></tr></tfoot>" : "")}</table>
  {(faltan.Count > 0 ? $@"<p class=""nota"">La ronda no abarca tags de {H(string.Join(" ni de ", faltan.Select(x => x.ToLowerInvariant())))}.</p>" : "")}
  <h2>Tags que no cumplen</h2>
  {(noCumplen.Count == 0 ? @"<p class=""bien"">Todas las pruebas aprobadas de la ronda cumplen.</p>" :
    $@"<table class=""tabla""><thead><tr><th>Magnitud</th><th>Tag</th><th>Prueba</th><th>Detalle</th><th class=""n"">Error máx.</th></tr></thead><tbody>{string.Join("", noCumplen.Select(x =>
        $@"<tr><td>{H(x.Titulo)}</td><td class=""mono"">{H(x.f.Tag)}</td><td>{H(x.f.Fecha)}</td><td>{H(x.f.Detalle)}{(x.f.Alcanzada != null ? " " + H(x.f.Alcanzada) : "")}</td><td class=""n"">{H(x.f.Error)}</td></tr>"))}</tbody></table>")}
  <h2>Contenido</h2><ol class=""cont"">{contenido}</ol>
  <p class=""nota"">Cada sección es el informe general de su magnitud. Solo se incluyen las pruebas aprobadas por un ingeniero. El PDF y el Excel de cada prueba
    están en la carpeta de la ronda (Temperatura y Presión).</p>
  <section class=""firmas""><div class=""firma""><div class=""espacio""></div><div class=""linea""></div><b>Firma del ingeniero a cargo</b>
    <div>{(firma?.Nombre is { Length: > 0 } fn ? H(fn) : "Nombre: ______________________________")}</div><div class=""tenue"">Fecha: {(firma?.Nombre is { Length: > 0 } ? emitido.ToString("dd/MM/yyyy", CI) : "____________")}</div></div></section>
  <footer class=""pie""><div class=""marca"">COOPELESCA R.L. · Generación</div>Informe general de la ronda generado por TRAZA a partir de las pruebas aprobadas. Temperatura: tolerancias IEC 60751 e
    incertidumbre expandida con k = 2 (GUM). Presión: error en % del alcance contra la tolerancia de placa; presostatos, error del disparo y banda muerta.</footer>
</article>";
        const string Css = @"body{margin:0;background:#eef1f4;font-family:'Segoe UI',system-ui,sans-serif}
.port{--verde:#007F3D;--azul:#005CAA;background:#fff;color:#111;font:12.5px/1.45 'Segoe UI',system-ui,sans-serif;padding:16px 20px;max-width:1000px;margin:16px auto;border-radius:8px;-webkit-print-color-adjust:exact;print-color-adjust:exact}
.port .cab{display:flex;justify-content:space-between;align-items:flex-end;gap:20px;padding-bottom:8px}.port .logo{height:44px}
.port .doc{text-align:right}.port .tipo{font-size:17px;font-weight:700;color:#14213d}.port .emisor,.port .meta{font-size:11.5px;color:#5b6470;margin-top:2px}
.port .franja{display:flex;height:5px;margin-bottom:22px}.port .franja i:first-child{flex:3;background:var(--verde)}.port .franja i:last-child{flex:1;background:var(--azul)}
.port .eti{font-size:10px;text-transform:uppercase;letter-spacing:.1em;color:#6b7480;font-weight:600}
.port h1{font-size:26px;margin:2px 0 4px;color:#0b2540}.port .sub{color:#3d4652;font-size:13px}
.port h2{font-size:10.5px;text-transform:uppercase;letter-spacing:.09em;color:#1f3b2f;margin:22px 0 6px;padding-bottom:3px;border-bottom:1px solid #d9e2dd}
.port .tabla{width:100%;border-collapse:collapse;font-size:12px}.port .tabla th{background:#eef3f0;text-align:left;padding:6px 8px;font-size:11px;color:#333;border-bottom:1px solid #d5dde2}
.port .tabla td{padding:6px 8px;border-bottom:1px solid #eef1f3}.port .tabla tfoot td{font-weight:700;border-top:1px solid #cfd8dd}.port .n{text-align:right}
.port .ok{color:#16834a;font-weight:700}.port .mal{color:#c0322f;font-weight:700}.port .mono{font-family:ui-monospace,Consolas,monospace}
.port .nota{font-size:11.5px;color:#5b6470;margin:8px 0 0}.port .bien{color:#16834a;margin:4px 0}.port .cont{margin:4px 0 0 0;padding-left:18px}.port .cont li{margin:3px 0}
.port .firmas{margin-top:34px}.port .firma{width:min(380px,100%)}.port .espacio{height:44px}.port .linea{border-top:1px solid #333;margin-bottom:4px}.port .tenue{color:#6b7480}
.port .pie{margin-top:26px;padding-top:8px;border-top:1px solid #dfe4e8;font-size:10.5px;color:#6b7480}.port .marca{color:var(--verde);font-weight:700;margin-bottom:2px}
.sec{margin:16px auto;max-width:1000px}
@media print{body{background:#fff}.port{margin:0;padding:0;max-width:none;border-radius:0;min-height:268mm;display:flex;flex-direction:column}.port .pie{margin-top:auto}.sec{margin:0;max-width:none;break-before:page}}
@page{size:A4;margin:12mm}";
        var scripts = secs.SelectMany(x => x.S.Scripts).Distinct(StringComparer.OrdinalIgnoreCase).Select(f => $"<script>{File.ReadAllText(f, Encoding.UTF8)}</script>");
        var datos = secs.Select((x, i) => $@"<script type=""application/json"" id=""d{i}"">{EnHtml(x.S.Datos)}</script>");
        var montar = secs.Select((x, i) => $"montar('s{i}', () => {{ const D = JSON.parse(document.getElementById('d{i}').textContent); return {x.S.Llamada}; }});");
        return $@"<!doctype html><html lang=""es""><head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width, initial-scale=1"">
<title>{H(NombreInforme(r).Replace(".pdf", ""))}</title><style>{Css}</style></head><body>
{portada}
{string.Join("\n", secs.Select((x, i) => $@"<div class=""sec"" id=""s{i}""></div>"))}
{string.Join("\n", scripts)}
{string.Join("\n", datos)}
<script>
  const LOGO = '{logo}';
  // Cada sección se dibuja con su propio script y sus propios estilos, aislados en un shadow DOM (las dos usan clases «ict-»).
  function montar(id, dibujar) {{
    const antes = new Set(document.head.querySelectorAll('style'));
    const html = dibujar();
    const nuevos = [...document.head.querySelectorAll('style')].filter(s => !antes.has(s));
    const raiz = document.getElementById(id).attachShadow({{ mode: 'open' }});
    raiz.innerHTML = nuevos.map(s => '<style>' + s.textContent + '</style>').join('') + html;
    nuevos.forEach(s => s.remove());
  }}
  {string.Join("\n  ", montar)}
</script></body></html>";
    }
    public async Task<byte[]?> InformePdf(long id, FirmaRonda? firma, bool oficial = false)
    {
        if (!pdf.Disponible) throw new InvalidOperationException("Este servidor no tiene navegador para generar PDF (instale Microsoft Edge).");
        var h = HtmlInforme(id, firma, oficial);
        return h == null ? null : await pdf.Convertir(h);
    }

    /* ================= .zip de la ronda ================= */
    public async Task<(byte[] Datos, string Nombre)?> Zip(long id, FirmaRonda? firma)
    {
        var r = Rondas?.Una(id); if (r == null) return null;
        var inf = await InformePdf(id, firma) ?? [];
        var carpeta = Seg(NombreRonda(r), "Ronda");
        var docs = new Dictionary<string, (byte[] Pdf, byte[] Xlsx)>();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Poner(string ruta, byte[] b) { var e = zip.CreateEntry(carpeta + "/" + ruta, CompressionLevel.Optimal); using var s = e.Open(); s.Write(b, 0, b.Length); }
            Poner(NombreInforme(r), inf);
            foreach (var (rel, x) in Esperados(id))
            {
                if (!docs.TryGetValue(x.Id, out var d)) docs[x.Id] = d = await x.F.Documentos(x.Id);
                Poner(rel, x.Xlsx ? d.Xlsx : d.Pdf);
            }
        }
        return (ms.ToArray(), NombreZip(r));
    }

    /* ================= Carpeta de la ronda en el servidor y en SharePoint ================= */
    sealed record Destino(string Clave, string Raiz);
    IEnumerable<Destino> Destinos() { yield return new("servidor", local); if (SharePointListo) yield return new("sharepoint", spCarpeta!); }
    sealed class EstadoRondaDoc { public string Carpeta { get; set; } = ""; public string? Informe { get; set; } public string? HuellaInforme { get; set; } public Dictionary<string, string> Archivos { get; set; } = new(StringComparer.OrdinalIgnoreCase); }
    string ArchivoEstado(Destino d) => Path.Combine(local, "_estado", d.Clave + ".json");
    Dictionary<string, EstadoRondaDoc> LeerEstado(Destino d)
    {
        try { var f = ArchivoEstado(d); if (File.Exists(f)) return JsonSerializer.Deserialize<Dictionary<string, EstadoRondaDoc>>(File.ReadAllText(f)) ?? new(); }
        catch (Exception e) { log.LogWarning("Documentos de rondas: no se pudo leer el estado de {d}: {m}", d.Clave, e.Message); }
        return new();
    }
    void GuardarEstado(Destino d, Dictionary<string, EstadoRondaDoc> e)
    {
        var f = ArchivoEstado(d); Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f + ".tmp", JsonSerializer.Serialize(e, new JsonSerializerOptions { WriteIndented = true })); File.Move(f + ".tmp", f, true);
    }
    static void Escribir(string f, byte[] b) { Directory.CreateDirectory(Path.GetDirectoryName(f)!); var tmp = f + ".tmp"; File.WriteAllBytes(tmp, b); File.Move(tmp, f, true); }
    /* Lo que deja de estar aprobado (o un informe con otro nombre) no se borra: pasa a <ronda>\Retirados\… con la fecha. */
    static bool Retirar(string dir, string rel)
    {
        var f = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar)); if (!File.Exists(f)) return false;
        var destino = Path.Combine(dir, "Retirados", Path.GetDirectoryName(rel.Replace('/', Path.DirectorySeparatorChar)) ?? "",
            $"{Path.GetFileNameWithoutExtension(f)} (retirado {DateTime.Now:yyyy-MM-dd HHmm}){Path.GetExtension(f)}");
        Directory.CreateDirectory(Path.GetDirectoryName(destino)!); File.Move(f, destino, true); return true;
    }

    public sealed record Resultado(int Escritos, int Retirados);
    async Task<Resultado> SincronizarRonda(IDictionary<string, object?> r)
    {
        var id = Convert.ToInt64(r["id"], CI); var clave = id.ToString(CI);
        var destinos = Destinos().ToList();
        var estados = destinos.ToDictionary(d => d.Clave, LeerEstado);
        var esperados = Esperados(id);
        if (esperados.Count == 0 && !estados.Values.Any(e => e.ContainsKey(clave))) return new(0, 0);
        var carpeta = Path.Combine(Segmentos(r));
        var firma = FirmaOficial(r);
        List<(FuenteRonda F, SeccionInforme S)>? secs = null; string? huellaInf = null; byte[]? informe = null;
        if (esperados.Count > 0) { secs = Secciones(id, firma); huellaInf = HuellaInforme(r, secs, firma); }
        var docs = new Dictionary<string, (byte[] Pdf, byte[] Xlsx)>();
        // Cuenta por destino (servidor y SharePoint llevan lo mismo): se informa el mayor, no la suma.
        int escritos = 0, retirados = 0;
        foreach (var d in destinos)
        {
            int esc = 0, ret = 0;
            var est = estados[d.Clave];
            if (!est.TryGetValue(clave, out var e)) e = new EstadoRondaDoc { Carpeta = carpeta };
            var dir = Path.Combine(d.Raiz, carpeta);
            // Ronda renombrada: su carpeta se mueve con todo lo que tenía.
            if (!string.Equals(e.Carpeta, carpeta, StringComparison.OrdinalIgnoreCase))
            {
                var viejo = Path.Combine(d.Raiz, e.Carpeta);
                if (Directory.Exists(viejo) && !Directory.Exists(dir)) { Directory.CreateDirectory(Path.GetDirectoryName(dir)!); Directory.Move(viejo, dir); }
                e.Carpeta = carpeta;
            }
            foreach (var rel in e.Archivos.Keys.ToList())
                if (!esperados.ContainsKey(rel)) { if (Retirar(dir, rel)) ret++; e.Archivos.Remove(rel); }
            foreach (var (rel, x) in esperados)
            {
                var f = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
                if (e.Archivos.TryGetValue(rel, out var h) && h == x.Huella && File.Exists(f)) continue;
                if (!docs.TryGetValue(x.Id, out var dd)) docs[x.Id] = dd = await x.F.Documentos(x.Id);
                Escribir(f, x.Xlsx ? dd.Xlsx : dd.Pdf); e.Archivos[rel] = x.Huella; esc++;
            }
            var nombreInf = NombreInforme(r);
            if (esperados.Count == 0)
            {
                if (e.Informe != null && Retirar(dir, e.Informe)) ret++;
                e.Informe = null; e.HuellaInforme = null;
            }
            else
            {
                if (e.Informe != null && !string.Equals(e.Informe, nombreInf, StringComparison.OrdinalIgnoreCase) && Retirar(dir, e.Informe)) ret++;
                var fi = Path.Combine(dir, nombreInf);
                if (e.HuellaInforme != huellaInf || !File.Exists(fi))
                {
                    informe ??= await pdf.Convertir(HtmlInforme(r, secs!, firma));
                    Escribir(fi, informe); e.Informe = nombreInf; e.HuellaInforme = huellaInf; esc++;
                }
            }
            est[clave] = e; GuardarEstado(d, est);
            escritos = Math.Max(escritos, esc); retirados = Math.Max(retirados, ret);
        }
        if (escritos + retirados > 0)
            foreach (var f in Fuentes)
                try { f.Bitacora("TRAZA", "ronda.sharepoint", clave, $"documentos de la ronda {S(r, "nombre")} al día ({escritos} escritos, {retirados} retirados){(SharePointListo ? " en SharePoint y en el servidor" : " en el servidor (SharePoint no disponible)")}"); } catch { }
        return new(escritos, retirados);
    }
    public async Task<string> SincronizarTodo()
    {
        if (Rondas == null || Fuentes.Count == 0 || !pdf.Disponible) return "";
        await uno.WaitAsync();
        try
        {
            int e = 0, r = 0, n = 0;
            foreach (var ronda in Rondas.Lista())
                try { var x = await SincronizarRonda(ronda); if (x.Escritos + x.Retirados > 0) { n++; e += x.Escritos; r += x.Retirados; } }
                catch (Exception ex) { log.LogError(ex, "Documentos de la ronda {r}: no se pudieron actualizar", S(ronda, "nombre")); }
            return n == 0 ? "" : $"{n} ronda(s) al día: {e} archivo(s) escritos, {r} retirados";
        }
        finally { uno.Release(); }
    }
    /* Botón «Guardar en SharePoint» (y antes de un correo con enlaces): pone al día la ronda y espera a que OneDrive la suba. */
    public async Task<(Resultado R, bool Subido)?> GuardarAhora(long id)
    {
        var r = Rondas?.Una(id); if (r == null) return null;
        if (!SharePointListo) throw new InvalidOperationException("La carpeta de SharePoint no está disponible en esta PC. Sincronice la carpeta TRAZA de DIPE con OneDrive.");
        await uno.WaitAsync();
        Resultado res;
        try { res = await SincronizarRonda(r); }
        finally { uno.Release(); }
        var dir = Path.Combine([spCarpeta!, .. Segmentos(r)]);
        var rutas = Directory.Exists(dir) ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "Retirados" + Path.DirectorySeparatorChar)).ToList() : new();
        var subido = await Task.Run(() => EsperarSubida(rutas, TimeSpan.FromSeconds(90)));
        return (res, subido);
    }
    /* Estado que OneDrive informa al Explorador (System.StorageProviderState): 1, 2 o 3 = ya está en SharePoint. Se consulta cada segundo. */
    static bool EsperarSubida(IReadOnlyList<string> rutas, TimeSpan max)
    {
        if (rutas.Count == 0) return true;
        var listo = false;
        var hilo = new Thread(() =>
        {
            object? shell = null;
            try
            {
                shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
                static object? Llamar(object o, string m, params object[] a) => o.GetType().InvokeMember(m, System.Reflection.BindingFlags.InvokeMethod, null, o, a);
                int Estado(string ruta)
                {
                    var ns = Llamar(shell!, "NameSpace", Path.GetDirectoryName(ruta)!); if (ns == null) return -1;
                    var it = Llamar(ns, "ParseName", Path.GetFileName(ruta)); if (it == null) return -1;
                    return Convert.ToInt32(Llamar(it, "ExtendedProperty", "System.StorageProviderState") ?? -1);
                }
                var fin = DateTime.UtcNow + max;
                while (DateTime.UtcNow < fin) { if (rutas.All(x => Estado(x) is 1 or 2 or 3)) { listo = true; break; } Thread.Sleep(1000); }
            }
            catch { listo = false; }
            finally { if (shell != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(shell); }
        });
        hilo.SetApartmentState(ApartmentState.STA); hilo.Start(); hilo.Join();
        return listo;
    }

    /* ================= Rutas, iguales en /ct y en /cp ================= */
    static string Mensaje(bool enlaces, IEnumerable<string> magnitudes)
    {
        var mag = string.Join(" y ", magnitudes.Select(m => m.ToLowerInvariant()));
        return "<p style=\"margin:0 0 8px\">Estimados:</p>" +
            $"<p style=\"margin:0 0 8px\">{(enlaces ? "Se comparte" : "Se adjunta")} el informe general de la ronda ({mag}), generado a partir de las pruebas de verificación aprobadas. Incluye el resumen de la ronda, los indicadores, los resultados por tag y el detalle de cada sensor.</p>" +
            (enlaces ? "<p style=\"margin:0 0 8px\">Los documentos están en el SharePoint de la unidad (DIPE › TRAZA › Verificaciones): el informe general y, por cada prueba aprobada, su informe en PDF y su libro de Excel. Use los enlaces de este correo para abrirlos.</p>"
                     : "<p style=\"margin:0 0 8px\">El archivo comprimido contiene, además, el informe en PDF y el libro de Excel de cada prueba aprobada, separados por magnitud.</p>") +
            "<p style=\"margin:0 0 8px\">Para consultas sobre este informe, responda a este correo.</p><p style=\"margin:0 0 8px\"><i>Mensaje generado por TRAZA · Verificaciones.</i></p>";
    }
    (string Asunto, string Html, List<string> Adjuntos)? ArmarCorreo(long id, bool conPdf, bool conZip, string remitente, (string Carpeta, string Informe)? enlaces)
    {
        var r = Rondas?.Una(id); if (r == null) return null;
        var secs = Secciones(id, null);
        var adj = new List<string>(); if (conPdf) adj.Add(NombreInforme(r)); if (conZip) adj.Add(NombreZip(r));
        var html = GestorCT.CorreoOutlook.Plantilla(S(r, "nombre"), S(r, "central"), $"{Dia(S(r, "inicio"))} – {Dia(S(r, "fin"))}", EstadoRonda(r),
            secs.Select(x => (x.F.Titulo, x.S.Resumen)).ToList(), adj, remitente, DateTime.Now, enlaces);
        var mags = secs.Count == 0 ? "verificación" : string.Join(" y ", secs.Select(x => x.F.Titulo.ToLowerInvariant()));
        return ($"[TRAZA] Informe general de ronda {S(r, "nombre")} · Verificación de {mags}", html, adj);
    }
    public void Mapear(RouteGroupBuilder g, FuenteRonda f)
    {
        static IResult Err(string m, int s = 400) => Results.Json(new { error = m }, statusCode: s);
        (string Cuenta, string Nombre, bool Admin)? Adm(HttpContext ctx) => f.Usuario(ctx) is { Admin: true } u ? u : null;
        static FirmaRonda Firma((string Cuenta, string Nombre, bool Admin) u) => new(string.IsNullOrWhiteSpace(u.Nombre) ? u.Cuenta : u.Nombre, u.Cuenta);
        void Bit(string cuenta, string accion, long id, string detalle) { foreach (var x in Fuentes) try { x.Bitacora(cuenta, accion, id.ToString(CI), detalle); } catch { } }
        IResult Archivo(byte[] b, string tipo, string nombre) => Results.File(b, tipo, nombre);
        const string SoloAdm = "Solo los administradores pueden hacer esto.";

        g.MapGet("/api/rondas/{id:long}/documentos", (HttpContext ctx, long id) =>
        {
            if (Adm(ctx) == null) return Err(SoloAdm, 403);
            var r = Rondas?.Una(id); if (r == null) return Err("No existe esa ronda.", 404);
            var en = SharePointListo ? Enlaces(r) : null;
            return Results.Json(new { sharepoint = SharePointListo, carpeta = en?.Carpeta, informe = NombreInforme(r), zip = NombreZip(r), magnitudes = Fuentes.Select(x => x.Titulo) });
        });
        // El informe general de la ronda (temperatura y presión), firmado por el administrador que lo descarga.
        g.MapGet("/api/rondas/{id:long}/informe.pdf", async (HttpContext ctx, long id) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            var r = Rondas?.Una(id); if (r == null) return Err("No existe esa ronda.", 404);
            try { return Archivo((await InformePdf(id, Firma(u)))!, "application/pdf", NombreInforme(r)); }
            catch (Exception e) { return Err("No se pudo generar el PDF: " + e.Message, 500); }
        });
        g.MapGet("/api/rondas/{id:long}/informe.html", (HttpContext ctx, long id) =>
            Adm(ctx) is { } u && HtmlInforme(id, Firma(u)) is { } h ? Results.Content(h, "text/html; charset=utf-8") : Err("No existe esa ronda.", 404));
        g.MapGet("/api/rondas/{id:long}/descargar", async (HttpContext ctx, long id) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            try { return await Zip(id, Firma(u)) is { } z ? Archivo(z.Datos, "application/zip", z.Nombre) : Err("No existe esa ronda.", 404); }
            catch (Exception e) { return Err("No se pudo armar la descarga: " + e.Message, 500); }
        });
        g.MapPost("/api/rondas/{id:long}/sharepoint", async (HttpContext ctx, long id) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            try
            {
                if (await GuardarAhora(id) is not { } x) return Err("No existe esa ronda.", 404);
                var en = Enlaces(Rondas!.Una(id)!);
                Bit(u.Cuenta, "ronda.sharepoint", id, $"guardar en SharePoint: {x.R.Escritos} archivo(s) nuevos o actualizados, {x.R.Retirados} retirados{(x.Subido ? "" : " (OneDrive todavía subiendo)")}");
                return Results.Json(new { ok = true, carpeta = en?.Carpeta, informe = en?.Informe, archivos = x.R.Escritos, retirados = x.R.Retirados, subido = x.Subido });
            }
            catch (InvalidOperationException e) { return Err(e.Message, 409); }
            catch (Exception e) { return Err("No se pudo guardar en SharePoint: " + e.Message, 500); }
        });
        g.MapGet("/api/rondas/{id:long}/correo/vista", (HttpContext ctx, long id, bool? pdf, bool? zip, bool? enlaces) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            var r = Rondas?.Una(id); if (r == null) return Err("No existe esa ronda.", 404);
            var sp = SharePointListo; var conEnlaces = sp && enlaces != false;
            var c = ArmarCorreo(id, !conEnlaces && pdf != false, !conEnlaces && zip != false, string.IsNullOrWhiteSpace(u.Nombre) ? u.Cuenta : u.Nombre, conEnlaces ? Enlaces(r) : null);
            if (c == null) return Err("No existe esa ronda.", 404);
            // Logos: en el correo van incrustados (cid:); en la vista previa, como imagen dentro del HTML (igual en /ct y /cp).
            var html = c.Value.Html;
            foreach (var n in GestorCT.CorreoOutlook.Logos)
            {
                var f = Path.Combine(AppContext.BaseDirectory, "comun", n);
                if (File.Exists(f)) html = html.Replace($"src=\"cid:{n}\"", $"src=\"data:image/png;base64,{Convert.ToBase64String(File.ReadAllBytes(f))}\"");
            }
            var k = html.IndexOf(GestorCT.CorreoOutlook.Marca, StringComparison.Ordinal);
            var mags = Secciones(id, null).Select(x => x.F.Titulo).ToList();
            return Results.Json(new { asunto = c.Value.Asunto, antes = html[..k], despues = html[(k + GestorCT.CorreoOutlook.Marca.Length)..],
                mensaje = Mensaje(conEnlaces, mags), mensajes = new { adjuntos = Mensaje(false, mags), enlaces = Mensaje(true, mags) },
                adjuntos = new[] { NombreInforme(r), NombreZip(r) }, sharepoint = sp, enlaces = conEnlaces,
                local = ctx.Connection.RemoteIpAddress is not { } ip || IPAddress.IsLoopback(ip) });
        });
        g.MapPost("/api/rondas/{id:long}/correo", async (HttpContext ctx, long id, CorreoRondaDto c) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            if (ctx.Connection.RemoteIpAddress is { } ip && !IPAddress.IsLoopback(ip))
                return Err("«Enviar por correo» usa el Outlook de la PC donde corre TRAZA, así que solo funciona desde esa PC. Desde aquí, use «Descargar informe (PDF)» y «Descargar todo (.zip)» y adjúntelos.", 409);
            var r = Rondas?.Una(id); if (r == null) return Err("No existe esa ronda.", 404);
            static List<string> Lista(string? s) => (s ?? "").Split([';', ',', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var correoOk = new System.Text.RegularExpressions.Regex(@"^[^@\s<>]+@[^@\s<>]+\.[^@\s<>]+$");
            var para = Lista(c.Para); var copia = Lista(c.Cc); var enviar = para.Count > 0;
            var malos = para.Concat(copia).Where(x => !correoOk.IsMatch(x)).ToList();
            if (malos.Count > 0) return Err("Revise estas direcciones: " + string.Join(", ", malos));
            if (para.Count + copia.Count > 30) return Err("Demasiados destinatarios (máximo 30).");
            var conEnlaces = c.Enlaces == true;
            if (conEnlaces && !SharePointListo) return Err("La carpeta de SharePoint no está disponible en esta PC. Envíe con adjuntos o sincronice la carpeta TRAZA de DIPE con OneDrive.", 409);
            bool conPdf = !conEnlaces && c.Pdf != false, conZip = !conEnlaces && c.Zip != false;
            if (enviar && !conEnlaces && !conPdf && !conZip) return Err("Elija al menos un adjunto.");
            try
            {
                var remitente = string.IsNullOrWhiteSpace(u.Nombre) ? u.Cuenta : u.Nombre;
                bool? subido = null;
                if (conEnlaces) { var x = await GuardarAhora(id); subido = x?.Subido; }
                var armado = ArmarCorreo(id, conPdf, conZip, remitente, conEnlaces ? Enlaces(r) : null)!.Value;
                var mags = Secciones(id, null).Select(x => x.F.Titulo).ToList();
                var mensaje = GestorCT.CorreoOutlook.Limpiar(c.MensajeHtml);
                if (mensaje.Length == 0 && !string.IsNullOrWhiteSpace(c.Mensaje)) mensaje = "<p style=\"margin:0 0 8px\">" + WebUtility.HtmlEncode(c.Mensaje.Trim()).Replace("\r\n", "\n").Replace("\n\n", "</p><p style=\"margin:0 0 8px\">").Replace("\n", "<br>") + "</p>";
                if (mensaje.Length == 0) mensaje = Mensaje(conEnlaces, mags);
                var cuerpo = armado.Html.Replace(GestorCT.CorreoOutlook.Marca, mensaje);
                var asunto = string.IsNullOrWhiteSpace(c.Asunto) ? armado.Asunto : c.Asunto.Trim();
                var adjuntos = new List<string>(); var nombres = new List<string>();
                if (conEnlaces) nombres.Add("enlaces a SharePoint");
                var dir = Path.Combine(Path.GetTempPath(), "TRAZA correo", DateTime.Now.ToString("yyyyMMdd_HHmmss", CI) + "_" + id);
                Directory.CreateDirectory(dir);
                if (conPdf) { var fp = Path.Combine(dir, NombreInforme(r)); await File.WriteAllBytesAsync(fp, (await InformePdf(id, Firma(u)))!); adjuntos.Add(fp); nombres.Add(NombreInforme(r)); }
                if (conZip) { var z = (await Zip(id, Firma(u)))!.Value; var fz = Path.Combine(dir, z.Nombre); await File.WriteAllBytesAsync(fz, z.Datos); adjuntos.Add(fz); nombres.Add(z.Nombre); }
                if (!enviar)
                {
                    GestorCT.CorreoOutlook.AbrirBorrador(asunto, cuerpo, adjuntos);
                    Bit(u.Cuenta, "ronda.correo", id, $"borrador en Outlook: {string.Join(" + ", nombres)}");
                    return Results.Json(new { ok = true, enviado = false, adjuntos = nombres });
                }
                var salio = GestorCT.CorreoOutlook.Enviar(string.Join("; ", para), copia.Count > 0 ? string.Join("; ", copia) : null, asunto, cuerpo, adjuntos);
                Bit(u.Cuenta, "ronda.correo", id, $"enviado a {string.Join(", ", para)}{(copia.Count > 0 ? " · CC " + string.Join(", ", copia) : "")}: {string.Join(" + ", nombres)}{(salio ? "" : " (quedó en la Bandeja de salida)")}");
                return Results.Json(new { ok = true, enviado = true, salio, para, cc = copia, adjuntos = nombres, subido });
            }
            catch (InvalidOperationException e) { return Err(e.Message, 500); }
            catch (Exception e) { return Err("No se pudo preparar el correo: " + e.Message, 500); }
        });
    }
}
