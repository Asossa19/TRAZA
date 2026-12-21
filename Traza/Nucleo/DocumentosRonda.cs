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

/* Huella: todo lo que muestra su PDF y su Excel (incluye la versión de las plantillas). Datos: solo los datos de la prueba (para avisar de
   cambios posteriores a una emisión sin que un cambio de plantilla parezca una corrección). */
public sealed record PruebaDoc(string Id, string Tag, string Inicio, string Huella, string? Datos = null);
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
    readonly GestorCT.Pdf pdf; readonly string local; readonly string? spCarpeta, spUrl; readonly Microsoft365 m365; readonly ILogger<DocumentosRonda> log;
    public DocumentosRonda(GestorCT.Pdf pdf, string carpetaLocal, string? spCarpeta, string? spUrl, Microsoft365 m365, ILogger<DocumentosRonda> log)
    {
        this.pdf = pdf; local = Path.GetFullPath(carpetaLocal); this.spCarpeta = string.IsNullOrWhiteSpace(spCarpeta) ? null : spCarpeta;
        this.spUrl = string.IsNullOrWhiteSpace(spUrl) ? null : spUrl; this.log = log; this.m365 = m365; Instancia = this;
        if (m365.Problema != null) log.LogError("Correo o SharePoint por Microsoft 365: configuración incompleta ({p}).", m365.Problema);
        else if (m365.SharePoint != null || m365.Correo != null) log.LogInformation("Microsoft 365: SharePoint {s}, correo {c}.", m365.SharePoint != null ? "directo" : "por OneDrive", m365.Correo is { } k ? "desde " + k.Buzon : "por Outlook");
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
    public bool SharePointListo => m365.SharePoint != null ? m365.Problema == null : spCarpeta != null && spUrl != null && Directory.Exists(spCarpeta);
    string SinSharePoint => m365.SharePoint != null ? "La conexión con SharePoint no está completa. Avise al administrador de TRAZA." : "La carpeta de SharePoint no está disponible en esta PC. Sincronice la carpeta TRAZA de DIPE con OneDrive.";
    public string CarpetaLocal => local;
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
    public (string Carpeta, string Informe)? Enlaces(IDictionary<string, object?> r, string? archivo = null)
    {
        if (spUrl == null) return null;
        var u = new Uri(spUrl.TrimEnd('/'));
        var ruta = Uri.UnescapeDataString(u.AbsolutePath).TrimEnd('/');          // /sites/DIPE/Shared Documents/TRAZA
        var biblioteca = ruta[..ruta.LastIndexOf('/')];                           // /sites/DIPE/Shared Documents
        var carpeta = ruta + "/" + string.Join("/", Segmentos(r));
        static string Esc(string x) => string.Join("/", x.Split('/').Select(Uri.EscapeDataString));
        var raiz = u.GetLeftPart(UriPartial.Authority);
        return ($"{raiz}{Esc(biblioteca)}/Forms/AllItems.aspx?id={Uri.EscapeDataString(carpeta)}", $"{raiz}{Esc(carpeta)}/{Uri.EscapeDataString(archivo ?? NombreInforme(r))}");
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
    static string Huella(string s) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..20];
    /* Revisión que se emite (o el borrador, sin firma). */
    sealed record EmisionInfo(int Revision, DateTime Fecha, string? Motivo, List<string>? Cambios, bool Borrador);
    /* Borrador para revisar antes de emitir: sin firma, con la marca «BORRADOR». */
    public string? HtmlBorrador(long id)
    {
        var r = Rondas?.Una(id); if (r == null) return null;
        var ems = Rondas!.Emisiones(id);
        var rev = ems.Count == 0 ? 0 : ems.Max(e => Convert.ToInt32(e["revision"], CI)) + 1;
        return HtmlInforme(r, Secciones(id, null), null, new EmisionInfo(rev, DateTime.Now, null, rev > 0 ? Diferencias(ems[^1], Instantanea(id, r)) : null, true));
    }
    string HtmlInforme(IDictionary<string, object?> r, List<(FuenteRonda F, SeccionInforme S)> secs, FirmaRonda? firma, EmisionInfo em)
    {
        var logo = Logo();
        var emitido = em.Fecha;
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
    <div class=""meta"">Ronda <b>{H(S(r, "nombre"))}</b> · {(em.Borrador ? $"<b class=\"mal\">BORRADOR de la Rev. {em.Revision}</b> · sin emitir · {emitido:dd/MM/yyyy HH:mm}" : $"<b>Rev. {em.Revision}</b> · emitido el {emitido:dd/MM/yyyy HH:mm}")}</div></div></header>
  <div class=""franja""><i></i><i></i></div>
  <div class=""eti"">Ronda de verificación</div><h1>{H(S(r, "nombre"))}</h1>
  <div class=""sub"">Central <b>{H(S(r, "central"))}</b> · {H(unidades)} · {Dia(S(r, "inicio"))} al {Dia(S(r, "fin"))} · {H(EstadoRonda(r))}</div>
  {(em.Borrador ? @"<div class=""borr"">Borrador para revisión: este documento no está emitido ni firmado. El informe oficial es el que se emite desde TRAZA › Metrología.</div>" : "")}
  {(em.Revision > 0 ? $@"<div class=""rev""><b>Revisión {em.Revision}</b> · reemplaza a la Rev. {em.Revision - 1}.{(em.Motivo is { Length: > 0 } mo ? $" <b>Motivo:</b> {H(mo)}" : "")}
    {(em.Cambios is { Count: > 0 } cs ? $"<ul>{string.Join("", cs.Select(c => $"<li>{H(c)}</li>"))}</ul>" : "")}</div>" : "")}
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
    <div>{(firma?.Nombre is { Length: > 0 } fn ? H(fn) : "Nombre: ______________________________")}</div><div class=""tenue"">Fecha: {(firma?.Nombre is { Length: > 0 } ? emitido.ToString("dd/MM/yyyy", CI) : "____________")}</div>{(em.Borrador ? @"<div class=""tenue"">Se firma a nombre de quien lo emita.</div>" : "")}</div></section>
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
.port .borr{margin:10px 0 0;padding:8px 12px;border:2px dashed #c0322f;color:#c0322f;font-weight:600;border-radius:6px}
.port .rev{margin:10px 0 0;padding:8px 12px;background:#eef4fb;border-left:4px solid var(--azul);border-radius:4px}.port .rev ul{margin:4px 0 0;padding-left:18px}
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
    /* PDF CONGELADO de una revisión emitida (la última si rev es null): se lee tal cual se emitió, nunca se regenera. */
    public (byte[] Datos, string Archivo, int Revision)? PdfEmitido(long id, int? rev = null)
    {
        var ems = Rondas?.Emisiones(id); if (ems == null || ems.Count == 0) return null;
        var e = rev == null ? ems[^1] : ems.FirstOrDefault(x => Convert.ToInt32(x["revision"], CI) == rev); if (e == null) return null;
        var n = Convert.ToInt32(e["revision"], CI); var f = Maestro(id, n);
        return File.Exists(f) ? (File.ReadAllBytes(f), S(e, "archivo"), n) : throw new InvalidOperationException($"No se encuentra el PDF congelado de la Rev. {n} ({f}).");
    }
    string Maestro(long id, int rev) => Path.Combine(local, "_emisiones", id.ToString(CI), $"Rev{rev}.pdf");

    /* ================= .zip de la ronda ================= */
    /* .zip de la ronda: la última revisión emitida del informe general (si la hay) y el PDF y el Excel de cada prueba aprobada. */
    public async Task<(byte[] Datos, string Nombre)?> Zip(long id)
    {
        var r = Rondas?.Una(id); if (r == null) return null;
        var inf = PdfEmitido(id);
        var carpeta = Seg(NombreRonda(r), "Ronda");
        var docs = new Dictionary<string, (byte[] Pdf, byte[] Xlsx)>();
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void Poner(string ruta, byte[] b) { var e = zip.CreateEntry(carpeta + "/" + ruta, CompressionLevel.Optimal); using var s = e.Open(); s.Write(b, 0, b.Length); }
            if (inf is { } i) Poner(i.Archivo, i.Datos);
            foreach (var (rel, x) in Esperados(id))
            {
                if (!docs.TryGetValue(x.Id, out var d)) docs[x.Id] = d = await x.F.Documentos(x.Id);
                Poner(rel, x.Xlsx ? d.Xlsx : d.Pdf);
            }
        }
        return (ms.ToArray(), NombreZip(r));
    }

    /* ================= Carpeta de la ronda en el servidor y en SharePoint ================= */
    sealed record Destino(string Clave, IDeposito Dep);
    IEnumerable<Destino> Destinos() { yield return new("servidor", new DepositoDisco(local)); if (SharePointListo) yield return new("sharepoint", m365.SharePoint ?? (IDeposito)new DepositoDisco(spCarpeta!)); }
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
    static async Task<bool> Retirar(IDeposito dep, string carpeta, string rel, HashSet<string> hay)
    {
        if (!hay.Contains(rel)) return false;
        var i = rel.LastIndexOf('/');
        await dep.Mover($"{carpeta}/{rel}", $"{carpeta}/Retirados/{rel[..(i + 1)]}{Path.GetFileNameWithoutExtension(rel)} (retirado {DateTime.Now:yyyy-MM-dd HHmm}){Path.GetExtension(rel)}");
        return true;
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
        var emitidas = Rondas!.Emisiones(id);
        var docs = new Dictionary<string, (byte[] Pdf, byte[] Xlsx)>();
        // Cuenta por destino (servidor y SharePoint llevan lo mismo): se informa el mayor, no la suma.
        int escritos = 0, retirados = 0;
        foreach (var d in destinos)
        {
            int esc = 0, ret = 0;
            var est = estados[d.Clave];
            if (!est.TryGetValue(clave, out var e)) e = new EstadoRondaDoc { Carpeta = carpeta };
            // Ronda renombrada: su carpeta se mueve con todo lo que tenía.
            if (!string.Equals(e.Carpeta, carpeta, StringComparison.OrdinalIgnoreCase))
            {
                if (await d.Dep.HayCarpeta(e.Carpeta) && !await d.Dep.HayCarpeta(carpeta)) await d.Dep.Mover(e.Carpeta, carpeta);
                e.Carpeta = carpeta;
            }
            var hay = await d.Dep.Listar(carpeta);
            foreach (var rel in e.Archivos.Keys.ToList())
                if (!esperados.ContainsKey(rel)) { if (await Retirar(d.Dep, carpeta, rel, hay)) ret++; e.Archivos.Remove(rel); }
            foreach (var (rel, x) in esperados)
            {
                if (e.Archivos.TryGetValue(rel, out var h) && h == x.Huella && hay.Contains(rel)) continue;
                if (!docs.TryGetValue(x.Id, out var dd)) docs[x.Id] = dd = await x.F.Documentos(x.Id);
                await d.Dep.Escribir($"{carpeta}/{rel}", x.Xlsx ? dd.Xlsx : dd.Pdf); e.Archivos[rel] = x.Huella; esc++;
            }
            // Metrología (fase 2): el informe general ya no se regenera solo. Cada revisión EMITIDA está congelada: aquí solo se repone su
            // PDF si falta en la carpeta (nunca se reescribe ni se retira). El informe que dejó la versión anterior queda donde está.
            foreach (var em in emitidas)
            {
                var fi = S(em, "archivo"); var m = Maestro(id, Convert.ToInt32(em["revision"], CI));
                if (!hay.Contains(fi) && File.Exists(m)) { await d.Dep.Escribir($"{carpeta}/{fi}", File.ReadAllBytes(m)); esc++; }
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
        if (!SharePointListo) throw new InvalidOperationException(SinSharePoint);
        await uno.WaitAsync();
        Resultado res;
        try { res = await SincronizarRonda(r); }
        finally { uno.Release(); }
        if (m365.SharePoint != null) return (res, true);   // directo: al terminar ya está en SharePoint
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

    /* ================= Emisión del informe general (Metrología, fase 2) =================
       Cerrar y emitir son dos pasos. Al emitir, el PDF se firma a nombre de quien emite, se guarda CONGELADO en _emisiones\<ronda>\RevN.pdf
       y se copia a la carpeta de la ronda (servidor y SharePoint). Una corrección posterior exige emitir la Rev. N+1 con motivo; las
       anteriores se conservan. La instantánea de las pruebas aprobadas que entraron permite avisar de cambios posteriores. */
    sealed record FotoPrueba(string M, string Id, string Tag, string D);
    sealed record Instantanea_(string Ronda, List<FotoPrueba> Pruebas);
    Instantanea_ Instantanea(long id, IDictionary<string, object?> r) =>
        new(string.Join("|", S(r, "nombre"), S(r, "central"), S(r, "unidad_gen"), S(r, "inicio"), S(r, "fin")),
            Fuentes.SelectMany(f => f.Aprobadas(id).Select(p => new FotoPrueba(f.Titulo, p.Id, p.Tag, Huella(p.Datos ?? p.Huella)))).ToList());
    /* Qué cambió desde una emisión (lista legible; vacía = sin cambios). */
    List<string> Diferencias(IDictionary<string, object?> emision, Instantanea_ ahora)
    {
        Instantanea_? antes = null;
        try { antes = JsonSerializer.Deserialize<Instantanea_>(S(emision, "pruebas")); } catch { }
        if (antes == null) return ["No se puede comparar con la revisión emitida (sin registro de sus pruebas)."];
        var res = new List<string>();
        if (antes.Ronda != ahora.Ronda) res.Add("Datos de la ronda modificados (nombre, unidades o fechas).");
        var a = antes.Pruebas.ToDictionary(p => p.M + "|" + p.Id); var b = ahora.Pruebas.ToDictionary(p => p.M + "|" + p.Id);
        var tagsA = antes.Pruebas.Select(p => p.M + "|" + p.Tag).ToHashSet(); var tagsB = ahora.Pruebas.Select(p => p.M + "|" + p.Tag).ToHashSet();
        foreach (var p in ahora.Pruebas.OrderBy(p => p.M).ThenBy(p => p.Tag))
        {
            if (a.TryGetValue(p.M + "|" + p.Id, out var x)) { if (x.D != p.D) res.Add($"{p.M} · {p.Tag}: prueba corregida."); }
            else res.Add(tagsA.Contains(p.M + "|" + p.Tag) ? $"{p.M} · {p.Tag}: prueba reemplazada por otra aprobada." : $"{p.M} · {p.Tag}: prueba aprobada nueva.");
        }
        foreach (var p in antes.Pruebas.OrderBy(p => p.M).ThenBy(p => p.Tag))
            if (!b.ContainsKey(p.M + "|" + p.Id) && !tagsB.Contains(p.M + "|" + p.Tag)) res.Add($"{p.M} · {p.Tag}: ya no tiene prueba aprobada.");
        return res;
    }
    static string ArchivoRevision(IDictionary<string, object?> r, int rev) => rev == 0 ? NombreInforme(r) : NombreInforme(r)[..^4] + $" Rev. {rev}.pdf";

    /* Estado del informe de una ronda para Metrología. */
    public object? EstadoInforme(long id)
    {
        var r = Rondas?.Una(id); if (r == null) return null;
        var ems = Rondas!.Emisiones(id);
        var cerrada = EstadoRonda(r) == "Ronda cerrada";
        var cambios = ems.Count > 0 ? Diferencias(ems[^1], Instantanea(id, r)) : new List<string>();
        var siguiente = ems.Count == 0 ? 0 : ems.Max(e => Convert.ToInt32(e["revision"], CI)) + 1;
        var estado = !cerrada ? "abierta" : ems.Count == 0 ? "por_emitir" : cambios.Count > 0 ? "con_cambios" : "emitida";
        return new
        {
            estado, cerrada, siguiente, cambios,
            emisiones = ems.Select(e => new { revision = Convert.ToInt32(e["revision"], CI), emitido = S(e, "emitido"), emitido_por = S(e, "emitido_por"), firma = S(e, "firma"),
                motivo = S(e, "motivo"), cambios = S(e, "cambios"), archivo = S(e, "archivo"), registrada = S(e, "registrada") is "1" or "True" }).ToList(),
        };
    }

    public async Task<(object? Ok, string? Error, int Status)> Emitir(long id, string cuenta, string nombre, string? motivo)
    {
        if (!pdf.Disponible) return (null, "Este servidor no tiene navegador para generar PDF (instale Microsoft Edge).", 500);
        await uno.WaitAsync();
        try
        {
            var r = Rondas?.Una(id); if (r == null) return (null, "No existe esa ronda.", 404);
            if (EstadoRonda(r) != "Ronda cerrada") return (null, "Cierre la ronda antes de emitir su informe general.", 409);
            var ems = Rondas!.Emisiones(id);
            var rev = ems.Count == 0 ? 0 : ems.Max(e => Convert.ToInt32(e["revision"], CI)) + 1;
            motivo = string.IsNullOrWhiteSpace(motivo) ? null : motivo.Trim();
            if (rev > 0 && (motivo == null || motivo.Length < 5)) return (null, $"Indique el motivo de la Rev. {rev} (qué se corrige y por qué).", 400);
            var foto = Instantanea(id, r);
            var cambios = rev > 0 ? Diferencias(ems[^1], foto) : null;
            var fecha = DateTime.Now; var firma = new FirmaRonda(nombre, cuenta);
            var bytes = await pdf.Convertir(HtmlInforme(r, Secciones(id, firma), firma, new EmisionInfo(rev, fecha, motivo, cambios, false)));
            var archivo = ArchivoRevision(r, rev);
            // El maestro primero (no se sobrescribe nunca), después la carpeta de la ronda en el servidor y en SharePoint.
            var m = Maestro(id, rev);
            if (File.Exists(m)) return (null, $"Ya existe un PDF congelado de la Rev. {rev}; no se sobrescribe.", 409);
            Escribir(m, bytes);
            // Si SharePoint falla ahora, la emisión sigue: el PDF congelado se repone en su carpeta en la siguiente pasada.
            var enSharePoint = false;
            foreach (var d in Destinos())
                try { await d.Dep.Escribir(string.Join('/', [.. Segmentos(r), archivo]), bytes); enSharePoint |= d.Clave == "sharepoint"; }
                catch (Exception e) when (d.Clave == "sharepoint") { log.LogWarning("Ronda {id}: el informe se emitió, pero todavía no llegó a SharePoint: {m}", id, e.Message); }
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var detalle = $"Rev. {rev} del informe general emitida y firmada por {nombre}{(motivo != null ? " · motivo: " + motivo : "")}{(cambios is { Count: > 0 } ? " · cambios: " + string.Join(" ", cambios) : "")}";
            Rondas.RegistrarEmision(id, rev, fecha.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CI), cuenta, nombre, motivo,
                cambios is { Count: > 0 } ? string.Join("\n", cambios) : null, archivo, sha, JsonSerializer.Serialize(foto), false, detalle);
            foreach (var f in Fuentes) try { f.Bitacora(cuenta, "ronda.emitir", id.ToString(CI), detalle); } catch { }
            return (new { ok = true, revision = rev, archivo, sharepoint = enSharePoint }, null, 200);
        }
        finally { uno.Release(); }
    }

    /* Registro ÚNICO de un informe que ya se envió antes de existir las emisiones: su PDF actual de la carpeta del servidor pasa a ser la
       Rev. 0 congelada, sin regenerarlo ni reenviarlo. */
    public async Task<(object? Ok, string? Error, int Status)> RegistrarExistente(long id, string emitido, string cuenta, string firma)
    {
        await uno.WaitAsync();
        try
        {
            var r = Rondas?.Una(id); if (r == null) return (null, "No existe esa ronda.", 404);
            if (Rondas!.Emisiones(id).Count > 0) return (null, "Esa ronda ya tiene emisiones registradas.", 409);
            var archivo = NombreInforme(r);
            var origen = Path.Combine([local, .. Segmentos(r), archivo]);
            if (!File.Exists(origen)) return (null, $"No está el informe actual en el servidor ({origen}).", 404);
            var m = Maestro(id, 0); if (File.Exists(m)) return (null, "Ya existe un PDF congelado de la Rev. 0.", 409);
            var bytes = await File.ReadAllBytesAsync(origen);
            Escribir(m, bytes);
            var sha = Convert.ToHexStringLower(SHA256.HashData(bytes));
            var detalle = $"Rev. 0 registrada: el informe general ya enviado ({archivo}, {DateTime.Parse(emitido, CI).ToLocalTime():dd/MM/yyyy}) queda como Rev. 0, sin regenerarlo ni reenviarlo";
            Rondas.RegistrarEmision(id, 0, emitido, cuenta, firma, null, null, archivo, sha, JsonSerializer.Serialize(Instantanea(id, r)), true, detalle);
            foreach (var f in Fuentes) try { f.Bitacora(cuenta, "ronda.emitir", id.ToString(CI), detalle); } catch { }
            return (new { ok = true, revision = 0, archivo, sha }, null, 200);
        }
        finally { uno.Release(); }
    }

    /* ================= Rutas, iguales en /ct y en /cp (las usa TRAZA › Metrología) ================= */
    static string Mensaje(bool enlaces, IEnumerable<string> magnitudes, int rev = 0, string? motivo = null, string? cambios = null)
    {
        var mag = string.Join(" y ", magnitudes.Select(m => m.ToLowerInvariant()));
        static string E(string s) => WebUtility.HtmlEncode(s);
        var revision = rev == 0 ? "" :
            $"<p style=\"margin:0 0 8px\"><b>Esta es la Rev. {rev} del informe general, que reemplaza a la Rev. {rev - 1}.</b>{(motivo is { Length: > 0 } ? " Motivo: " + E(motivo) : "")}</p>" +
            (cambios is { Length: > 0 } ? "<ul style=\"margin:0 0 8px\">" + string.Join("", cambios.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(c => $"<li>{E(c)}</li>")) + "</ul>" : "");
        return "<p style=\"margin:0 0 8px\">Estimados:</p>" + revision +
            $"<p style=\"margin:0 0 8px\">{(enlaces ? "Se comparte" : "Se adjunta")} el informe general de la ronda ({mag}), generado a partir de las pruebas de verificación aprobadas. Incluye el resumen de la ronda, los indicadores, los resultados por tag y el detalle de cada sensor.</p>" +
            (enlaces ? "<p style=\"margin:0 0 8px\">Los documentos están en el SharePoint de la unidad (DIPE › TRAZA › Verificaciones): el informe general y, por cada prueba aprobada, su informe en PDF y su libro de Excel. Use los enlaces de este correo para abrirlos.</p>"
                     : "<p style=\"margin:0 0 8px\">El archivo comprimido contiene, además, el informe en PDF y el libro de Excel de cada prueba aprobada, separados por magnitud.</p>") +
            "<p style=\"margin:0 0 8px\">Para consultas sobre este informe, responda a este correo.</p><p style=\"margin:0 0 8px\"><i>Mensaje generado por TRAZA · Metrología.</i></p>";
    }
    (string Asunto, string Html, List<string> Adjuntos, int Rev, string? Motivo, string? Cambios)? ArmarCorreo(long id, bool conPdf, bool conZip, string remitente, bool conEnlaces)
    {
        var r = Rondas?.Una(id); if (r == null) return null;
        var ult = Rondas!.Emisiones(id).LastOrDefault(); if (ult == null) return null;
        var rev = Convert.ToInt32(ult["revision"], CI); var archivo = S(ult, "archivo");
        var secs = Secciones(id, null);
        var adj = new List<string>(); if (conPdf) adj.Add(archivo); if (conZip) adj.Add(NombreZip(r));
        var html = GestorCT.CorreoOutlook.Plantilla(S(r, "nombre"), S(r, "central"), $"{Dia(S(r, "inicio"))} – {Dia(S(r, "fin"))}", EstadoRonda(r),
            secs.Select(x => (x.F.Titulo, x.S.Resumen)).ToList(), adj, remitente, DateTime.Now, conEnlaces ? Enlaces(r, archivo) : null);
        var mags = secs.Count == 0 ? "verificación" : string.Join(" y ", secs.Select(x => x.F.Titulo.ToLowerInvariant()));
        return ($"[TRAZA] Informe general de ronda {S(r, "nombre")}{(rev > 0 ? $" · Rev. {rev}" : "")} · Verificación de {mags}", html, adj, rev, S(ult, "motivo"), S(ult, "cambios"));
    }
    /* Destinatarios propuestos: los del último envío de la ronda con destinatarios anotados (reenvío a los mismos); si no hay, la lista general. */
    object Propuesta(long id)
    {
        var ult = Rondas!.Envios(id).FirstOrDefault(e => S(e, "para").Length > 0);
        if (ult != null) return new { para = S(ult, "para"), cc = S(ult, "cc"), origen = $"los mismos destinatarios del envío de la Rev. {S(ult, "revision")}" };
        var l = Rondas.Destinatarios();
        return new { para = string.Join("; ", l.Where(d => !d.Copia).Select(d => d.Correo)), cc = string.Join("; ", l.Where(d => d.Copia).Select(d => d.Correo)), origen = "la lista general de destinatarios" };
    }
    string? NombreDe(string cuenta) => cuenta.Length == 0 ? null : Fuentes.Select(x => { try { return x.NombreDe(cuenta); } catch { return null; } }).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
    public void Mapear(RouteGroupBuilder g, FuenteRonda f)
    {
        static IResult Err(string m, int s = 400) => Results.Json(new { error = m }, statusCode: s);
        (string Cuenta, string Nombre, bool Admin)? Adm(HttpContext ctx) => f.Usuario(ctx) is { Admin: true } u ? u : null;
        static string NombreU((string Cuenta, string Nombre, bool Admin) u) => string.IsNullOrWhiteSpace(u.Nombre) ? u.Cuenta : u.Nombre;
        void Bit(string cuenta, string accion, long id, string detalle) { foreach (var x in Fuentes) try { x.Bitacora(cuenta, accion, id.ToString(CI), detalle); } catch { } }
        const string SoloAdm = "Solo los administradores pueden hacer esto.";
        const string SinEmitir = "El informe general de esta ronda todavía no se ha emitido. Cierre la ronda, revise el borrador y emítalo desde Metrología.";

        // Ver el informe (documentos, PDF emitido y borrador): técnicos y administradores. Emitir, enviar y SharePoint: solo administradores.
        g.MapGet("/api/rondas/{id:long}/documentos", (HttpContext ctx, long id) =>
        {
            if (f.Usuario(ctx) is not { } usr) return Err(SoloAdm, 403);
            var r = Rondas?.Una(id); if (r == null) return Err("No existe esa ronda.", 404);
            var en = SharePointListo ? Enlaces(r) : null;
            var envios = Rondas!.Envios(id);
            var vigente = Rondas.Emisiones(id).LastOrDefault() is { } ult ? Convert.ToInt32(ult["revision"], CI) : (int?)null;
            return Results.Json(new { sharepoint = SharePointListo, carpeta = en?.Carpeta, informe = NombreInforme(r), zip = NombreZip(r), magnitudes = Fuentes.Select(x => x.Titulo),
                informe_general = EstadoInforme(id),
                envios = envios.Select(e => new { revision = Convert.ToInt32(e["revision"], CI), enviado = S(e, "enviado"), cuenta = S(e, "cuenta"), nombre = NombreDe(S(e, "cuenta")),
                    para = S(e, "para"), cc = S(e, "cc"), modo = S(e, "modo"), adjuntos = S(e, "adjuntos"), salio = S(e, "salio") is "1" or "True", registrado = S(e, "registrado") is "1" or "True", nota = S(e, "nota") }),
                // La revisión vigente todavía no se envió (y hay una anterior que sí): se propone el reenvío a los mismos destinatarios.
                sin_enviar = vigente != null && !envios.Any(e => Convert.ToInt32(e["revision"], CI) == vigente), puede_editar = usr.Admin,
                propuesta = Propuesta(id) });
        });
        // Borrador del informe general (ronda cerrada, antes de emitir): sin firma y con la marca «BORRADOR».
        g.MapGet("/api/rondas/{id:long}/borrador.html", (HttpContext ctx, long id) =>
        {
            if (f.Usuario(ctx) == null) return Err(SoloAdm, 403);
            var r = Rondas?.Una(id); if (r == null) return Err("No existe esa ronda.", 404);
            if (EstadoRonda(r) != "Ronda cerrada") return Err("El informe general se emite al cerrar la ronda.", 409);
            return Results.Content(HtmlBorrador(id)!, "text/html; charset=utf-8");
        });
        g.MapPost("/api/rondas/{id:long}/emitir", async (HttpContext ctx, long id, EmitirDto d) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            try { var (ok, err, st) = await Emitir(id, u.Cuenta, NombreU(u), d.Motivo); return err != null ? Err(err, st) : Results.Json(ok); }
            catch (Exception e) { return Err("No se pudo emitir el informe: " + e.Message, 500); }
        });
        // Solo para registrar una vez los informes que ya se habían enviado antes de las emisiones (no está en la interfaz).
        g.MapPost("/api/rondas/{id:long}/emision/registrar", async (HttpContext ctx, long id, RegistrarDto d) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            if (string.IsNullOrWhiteSpace(d.Emitido) || !DateTime.TryParse(d.Emitido, CI, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _)) return Err("Indique la fecha (emitido).");
            var (ok, err, st) = await RegistrarExistente(id, d.Emitido, string.IsNullOrWhiteSpace(d.Cuenta) ? u.Cuenta : d.Cuenta.Trim(), string.IsNullOrWhiteSpace(d.Firma) ? NombreU(u) : d.Firma.Trim());
            return err != null ? Err(err, st) : Results.Json(ok);
        });
        // Solo para anotar una vez un envío hecho antes del historial de envíos (no está en la interfaz).
        g.MapPost("/api/rondas/{id:long}/envio/registrar", (HttpContext ctx, long id, RegistrarEnvioDto d) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            if (Rondas?.Una(id) == null) return Err("No existe esa ronda.", 404);
            if (string.IsNullOrWhiteSpace(d.Enviado) || !DateTime.TryParse(d.Enviado, CI, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out _)) return Err("Indique la fecha (enviado).");
            var ems = Rondas.Emisiones(id); var rev = d.Revision ?? (ems.Count > 0 ? Convert.ToInt32(ems[^1]["revision"], CI) : -1);
            if (!ems.Any(e => Convert.ToInt32(e["revision"], CI) == rev)) return Err("Esa revisión no está emitida.", 409);
            if (Rondas.Envios(id).Any(e => Convert.ToInt32(e["revision"], CI) == rev)) return Err($"La Rev. {rev} ya tiene envíos anotados.", 409);
            Rondas.RegistrarEnvio(id, rev, d.Enviado, string.IsNullOrWhiteSpace(d.Cuenta) ? u.Cuenta : d.Cuenta.Trim(), string.IsNullOrWhiteSpace(d.Para) ? null : d.Para.Trim(), null,
                null, null, null, true, true, string.IsNullOrWhiteSpace(d.Nota) ? null : d.Nota.Trim());
            return Results.Json(new { ok = true, revision = rev });
        });
        // El informe general EMITIDO (congelado): la última revisión, o ?rev=N.
        // ?ver=true: para mostrarlo dentro de la página (inline), sin descargarlo.
        g.MapGet("/api/rondas/{id:long}/informe.pdf", (HttpContext ctx, long id, int? rev, bool? ver) =>
        {
            if (f.Usuario(ctx) == null) return Err(SoloAdm, 403);
            if (Rondas?.Una(id) == null) return Err("No existe esa ronda.", 404);
            try
            {
                if (PdfEmitido(id, rev) is not { } p) return Err(rev == null ? SinEmitir : $"No existe la Rev. {rev}.", 409);
                if (ver != true) return Results.File(p.Datos, "application/pdf", p.Archivo);
                ctx.Response.Headers.ContentDisposition = $"inline; filename*=UTF-8''{Uri.EscapeDataString(p.Archivo)}";
                return Results.File(p.Datos, "application/pdf");
            }
            catch (Exception e) { return Err(e.Message, 500); }
        });
        g.MapGet("/api/rondas/{id:long}/descargar", async (HttpContext ctx, long id) =>
        {
            if (Adm(ctx) == null) return Err(SoloAdm, 403);
            try { return await Zip(id) is { } z ? Results.File(z.Datos, "application/zip", z.Nombre) : Err("No existe esa ronda.", 404); }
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
                return Results.Json(new { ok = true, carpeta = en?.Carpeta, archivos = x.R.Escritos, retirados = x.R.Retirados, subido = x.Subido });
            }
            catch (InvalidOperationException e) { return Err(e.Message, 409); }
            catch (Exception e) { return Err("No se pudo guardar en SharePoint: " + e.Message, 500); }
        });
        g.MapGet("/api/rondas/{id:long}/correo/vista", (HttpContext ctx, long id, bool? pdf, bool? zip, bool? enlaces) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            var r = Rondas?.Una(id); if (r == null) return Err("No existe esa ronda.", 404);
            var sp = SharePointListo; var conEnlaces = sp && enlaces != false;
            var c = ArmarCorreo(id, !conEnlaces && pdf != false, !conEnlaces && zip != false, NombreU(u), conEnlaces);
            if (c == null) return Err(SinEmitir, 409);
            // Logos: en el correo van incrustados (cid:); en la vista previa, como imagen dentro del HTML.
            var html = c.Value.Html;
            foreach (var n in GestorCT.CorreoOutlook.Logos)
            {
                var fl = Path.Combine(AppContext.BaseDirectory, "comun", n);
                if (File.Exists(fl)) html = html.Replace($"src=\"cid:{n}\"", $"src=\"data:image/png;base64,{Convert.ToBase64String(File.ReadAllBytes(fl))}\"");
            }
            var k = html.IndexOf(GestorCT.CorreoOutlook.Marca, StringComparison.Ordinal);
            var mags = Secciones(id, null).Select(x => x.F.Titulo).ToList();
            var (rv, mo, ca) = (c.Value.Rev, c.Value.Motivo, c.Value.Cambios);
            return Results.Json(new { asunto = c.Value.Asunto, antes = html[..k], despues = html[(k + GestorCT.CorreoOutlook.Marca.Length)..],
                mensaje = Mensaje(conEnlaces, mags, rv, mo, ca), mensajes = new { adjuntos = Mensaje(false, mags, rv, mo, ca), enlaces = Mensaje(true, mags, rv, mo, ca) },
                adjuntos = new[] { PdfEmitido(id)!.Value.Archivo, NombreZip(r) }, sharepoint = sp, enlaces = conEnlaces, revision = rv, propuesta = Propuesta(id),
                buzon = m365.Correo?.Buzon, local = m365.Correo != null || ctx.Connection.RemoteIpAddress is not { } ip || IPAddress.IsLoopback(ip) });
        });
        g.MapPost("/api/rondas/{id:long}/correo", async (HttpContext ctx, long id, CorreoRondaDto c) =>
        {
            if (Adm(ctx) is not { } u) return Err(SoloAdm, 403);
            if (m365.Correo == null && ctx.Connection.RemoteIpAddress is { } ip && !IPAddress.IsLoopback(ip))
                return Err("«Enviar por correo» usa el Outlook de la PC donde corre TRAZA, así que solo funciona desde esa PC. Desde aquí, descargue el informe y el .zip y adjúntelos.", 409);
            var r = Rondas?.Una(id); if (r == null) return Err("No existe esa ronda.", 404);
            if (PdfEmitido(id) is not { } emitido) return Err(SinEmitir, 409);
            static List<string> Lista(string? s) => (s ?? "").Split([';', ',', '\n', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var correoOk = new System.Text.RegularExpressions.Regex(@"^[^@\s<>]+@[^@\s<>]+\.[^@\s<>]+$");
            var para = Lista(c.Para); var copia = Lista(c.Cc); var enviar = para.Count > 0;
            var malos = para.Concat(copia).Where(x => !correoOk.IsMatch(x)).ToList();
            if (malos.Count > 0) return Err("Revise estas direcciones: " + string.Join(", ", malos));
            if (para.Count + copia.Count > 30) return Err("Demasiados destinatarios (máximo 30).");
            var conEnlaces = c.Enlaces == true;
            if (conEnlaces && !SharePointListo) return Err(SinSharePoint + " También puede enviarlo con adjuntos.", 409);
            bool conPdf = !conEnlaces && c.Pdf != false, conZip = !conEnlaces && c.Zip != false;
            if (enviar && !conEnlaces && !conPdf && !conZip) return Err("Elija al menos un adjunto.");
            if (m365.Correo != null && !enviar) return Err("Indique al menos un destinatario.");
            try
            {
                bool? subido = null;
                if (conEnlaces) { var x = await GuardarAhora(id); subido = x?.Subido; }
                var armado = ArmarCorreo(id, conPdf, conZip, NombreU(u), conEnlaces)!.Value;
                var mags = Secciones(id, null).Select(x => x.F.Titulo).ToList();
                var mensaje = GestorCT.CorreoOutlook.Limpiar(c.MensajeHtml);
                if (mensaje.Length == 0 && !string.IsNullOrWhiteSpace(c.Mensaje)) mensaje = "<p style=\"margin:0 0 8px\">" + WebUtility.HtmlEncode(c.Mensaje.Trim()).Replace("\r\n", "\n").Replace("\n\n", "</p><p style=\"margin:0 0 8px\">").Replace("\n", "<br>") + "</p>";
                if (mensaje.Length == 0) mensaje = Mensaje(conEnlaces, mags, armado.Rev, armado.Motivo, armado.Cambios);
                var cuerpo = armado.Html.Replace(GestorCT.CorreoOutlook.Marca, mensaje);
                var asunto = string.IsNullOrWhiteSpace(c.Asunto) ? armado.Asunto : c.Asunto.Trim();
                var adjuntos = new List<string>(); var nombres = new List<string>();
                if (conEnlaces) nombres.Add("enlaces a SharePoint");
                var dir = Path.Combine(Path.GetTempPath(), "TRAZA correo", DateTime.Now.ToString("yyyyMMdd_HHmmss", CI) + "_" + id);
                Directory.CreateDirectory(dir);
                if (conPdf) { var fp = Path.Combine(dir, emitido.Archivo); await File.WriteAllBytesAsync(fp, emitido.Datos); adjuntos.Add(fp); nombres.Add(emitido.Archivo); }
                if (conZip) { var z = (await Zip(id))!.Value; var fz = Path.Combine(dir, z.Nombre); await File.WriteAllBytesAsync(fz, z.Datos); adjuntos.Add(fz); nombres.Add(z.Nombre); }
                if (!enviar)
                {
                    GestorCT.CorreoOutlook.AbrirBorrador(asunto, cuerpo, adjuntos);
                    Bit(u.Cuenta, "ronda.correo", id, $"borrador en Outlook (Rev. {emitido.Revision}): {string.Join(" + ", nombres)}");
                    return Results.Json(new { ok = true, enviado = false, adjuntos = nombres });
                }
                var salio = true;
                if (m365.Correo is { } buzon)
                    await buzon.Enviar(para, copia, asunto, cuerpo, adjuntos, ctx.Items["u"] is Usuario { Correo.Length: > 0 } yo ? (yo.Correo, NombreU(u)) : null);
                else salio = GestorCT.CorreoOutlook.Enviar(string.Join("; ", para), copia.Count > 0 ? string.Join("; ", copia) : null, asunto, cuerpo, adjuntos);
                try
                {
                    Rondas!.RegistrarEnvio(id, emitido.Revision, DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CI), u.Cuenta, string.Join("; ", para),
                        copia.Count > 0 ? string.Join("; ", copia) : null, conEnlaces ? "enlaces" : "adjuntos", string.Join(" + ", nombres), asunto, salio, false, null);
                }
                catch (Exception ex) { log.LogError(ex, "Ronda {id}: el correo salió pero no se pudo anotar en el historial de envíos", id); }
                Bit(u.Cuenta, "ronda.correo", id, $"Rev. {emitido.Revision} enviada a {string.Join(", ", para)}{(copia.Count > 0 ? " · CC " + string.Join(", ", copia) : "")}: {string.Join(" + ", nombres)}{(salio ? "" : " (quedó en la Bandeja de salida)")}");
                return Results.Json(new { ok = true, enviado = true, salio, para, cc = copia, adjuntos = nombres, subido });
            }
            catch (InvalidOperationException e) { return Err(e.Message, 500); }
            catch (Exception e) { return Err("No se pudo preparar el correo: " + e.Message, 500); }
        });
    }
}
public sealed record EmitirDto(string? Motivo);
public sealed record RegistrarDto(string? Emitido, string? Cuenta, string? Firma);
public sealed record RegistrarEnvioDto(string? Enviado, string? Cuenta, int? Revision, string? Para, string? Nota);