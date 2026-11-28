// Etiqueta del sensor probado: se imprime en la impresora de etiquetas instalada en Windows (Brady M511 por USB, con su
// controlador; ver instalar_impresora.ps1). La imprime este proceso, sin diálogo, con la cola de Windows: no toca el pozo ni el COM.
// - Cartucho: la impresora lee el chip del cartucho y el controlador informa su código y su tamaño (PaperSize de la fuente
//   «Installed Part»). El catálogo (cartuchos.json + datos\cartuchos_locales.json) le pone nombre y diseño a cada código.
// - Contenido por defecto: nombre del tag, «Verificado el:» y la fecha de la prueba. El técnico puede editar las tres
//   líneas en el diálogo antes de imprimir (con vista previa en vivo, dibujada aquí mismo: lo que ve es lo que sale).
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.Runtime.Versioning;
using System.Text.Json;
using System.Text.RegularExpressions;

// La Estación es solo para Windows (puerto COM del pozo, cuenta de Windows ante el servidor y ahora la cola de impresión).
[assembly: SupportedOSPlatform("windows")]

public sealed class ConfigEtiqueta
{
    public string Impresora { get; set; } = "M511";   // nombre de la impresora en Windows
    public int MaxCopias { get; set; } = 5;
}

// Lo que manda la página: las tres líneas (editadas o no), el marco, el diseño y las copias. Si una línea viene null, se usa la de por defecto.
public sealed record ImprimirEtiquetaDto(int? Copias, string? Linea1 = null, string? Linea2 = null, string? Linea3 = null, bool? Marco = null, string? Diseno = null);
// Linea1: en negrita y hasta en dos líneas (el nombre del tag). Linea2: texto normal. Linea3: en negrita (la fecha).
public sealed record DatosEtiqueta(string Linea1, string Linea2, string Linea3, bool Marco = true)
{
    public const int Max1 = 60, Max2 = 40, Max3 = 40;
    static string L(string? s, int max)
    {
        var t = Regex.Replace(s ?? "", @"[\p{C}]", " ").Trim();               // sin saltos ni caracteres de control
        return t.Length > max ? t[..max] : t;
    }
    // Aplica lo que editó el técnico sobre los valores por defecto (null = no lo tocó; "" = línea vacía).
    public DatosEtiqueta Con(string? l1, string? l2, string? l3, bool? marco) =>
        new(l1 == null ? Linea1 : L(l1, Max1), l2 == null ? Linea2 : L(l2, Max2), l3 == null ? Linea3 : L(l3, Max3), marco ?? Marco);
    public static DatosEtiqueta Libre(string? l1, string? l2, string? l3, bool marco) => new(L(l1, Max1), L(l2, Max2), L(l3, Max3), marco);
}

/* Cartucho del catálogo. Codigo = el que informa el controlador (nombre del tamaño de papel, p. ej. "5072964" para el M4-131-499).
   Diseno: "compacto" (el probado en 12,7 x 25,4), "ajustar" (llena el área), "una_linea" (mangas y cintas angostas) o "auto".
   AltoImprimibleMm: para las envolventes autolaminables, solo la parte blanca de arriba se imprime (el resto es la cola transparente). */
public sealed class Cartucho
{
    public string Codigo { get; set; } = "";
    public string Parte { get; set; } = "";
    public string Descripcion { get; set; } = "";
    public string Diseno { get; set; } = "auto";
    public bool Marco { get; set; } = true;
    public double? AltoImprimibleMm { get; set; }
    public string? Notas { get; set; }
}

/* Catálogo de cartuchos: el de la Estación (cartuchos.json, en el repositorio) más los que se registran en esta PC desde el
   diálogo (datos\cartuchos_locales.json). Si un código está en los dos, gana el local. Se relee cuando cambia un archivo. */
public sealed class CatalogoCartuchos(string archivoBase, string archivoLocal, ILogger log)
{
    public static readonly string[] Disenos = ["auto", "compacto", "ajustar", "una_linea"];
    static readonly JsonSerializerOptions Op = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, PropertyNameCaseInsensitive = true };
    readonly object lk = new();
    (DateTime b, DateTime l) leidos = (DateTime.MaxValue, DateTime.MaxValue);
    List<(Cartucho c, bool local)> todos = [];

    sealed class Archivo { public List<Cartucho> Cartuchos { get; set; } = []; }

    static List<Cartucho> Leer(string ruta) =>
        File.Exists(ruta) ? JsonSerializer.Deserialize<Archivo>(File.ReadAllText(ruta), Op)?.Cartuchos.Where(c => c.Codigo.Length > 0).ToList() ?? [] : [];
    static DateTime Fecha(string ruta) => File.Exists(ruta) ? File.GetLastWriteTimeUtc(ruta) : DateTime.MinValue;

    public List<(Cartucho c, bool local)> Lista()
    {
        lock (lk)
        {
            var actual = (Fecha(archivoBase), Fecha(archivoLocal));
            if (actual != leidos)
            {
                try
                {
                    var locales = Leer(archivoLocal);
                    todos = [.. Leer(archivoBase).Where(c => !locales.Any(x => x.Codigo == c.Codigo)).Select(c => (c, false)), .. locales.Select(c => (c, true))];
                    leidos = actual;
                }
                catch (Exception ex) { log.LogWarning(ex, "No se pudo leer el catálogo de cartuchos"); }
            }
            return todos;
        }
    }
    public Cartucho? Buscar(string codigo) => Lista().Select(x => x.c).FirstOrDefault(c => c.Codigo == codigo);

    // Registra (o corrige) un cartucho en esta PC.
    public Cartucho Registrar(Cartucho n)
    {
        n.Codigo = (n.Codigo ?? "").Trim(); n.Parte = (n.Parte ?? "").Trim(); n.Descripcion = (n.Descripcion ?? "").Trim();
        if (!Regex.IsMatch(n.Codigo, @"^[\w\-.]{1,40}$")) throw new ArgumentException("El código del cartucho no es válido (es el que informa la impresora).");
        if (n.Parte.Length is < 2 or > 40) throw new ArgumentException("Escriba el número de parte del cartucho (está en su etiqueta, p. ej. M4-131-499).");
        if (n.Descripcion.Length > 120) n.Descripcion = n.Descripcion[..120];
        if (!Disenos.Contains(n.Diseno)) n.Diseno = "auto";
        if (n.AltoImprimibleMm is double a && (a < 3 || a > 100)) throw new ArgumentException("El alto imprimible debe estar entre 3 y 100 mm.");
        lock (lk)
        {
            var locales = Leer(archivoLocal);
            locales.RemoveAll(c => c.Codigo == n.Codigo);
            locales.Add(n);
            Directory.CreateDirectory(Path.GetDirectoryName(archivoLocal)!);
            File.WriteAllText(archivoLocal, JsonSerializer.Serialize(new Archivo { Cartuchos = locales }, Op));
            leidos = (DateTime.MaxValue, DateTime.MaxValue);
        }
        log.LogInformation("Cartucho {codigo} registrado en esta PC como {parte} (diseño {d})", n.Codigo, n.Parte, n.Diseno);
        return n;
    }
}

public sealed class Etiquetadora(ConfigEtiqueta cfg, CatalogoCartuchos catalogo, ILogger<Etiquetadora> log)
{
    const float MmPorCentesima = 0.254f;                 // PaperSize y PageBounds vienen en centésimas de pulgada
    const float LetraLegible = 5f;                        // por debajo de esto (pt) la página avisa que el texto sale muy pequeño
    const string SinCartucho = "User Page Size";          // lo que informa el controlador cuando no reconoce el cartucho
    static readonly SizeF TamanoRespaldo = new(25.4f, 12.7f);
    readonly SemaphoreSlim una = new(1, 1);              // un trabajo a la vez
    (string codigo, float w, float h, DateTime hasta) instalado;   // cartucho puesto (consultarlo a Windows tarda): se guarda 1 min

    public string Impresora => cfg.Impresora;
    public CatalogoCartuchos Catalogo => catalogo;

    /* Estado de la impresora para la página: si está instalada, qué cartucho tiene puesto y el catálogo. */
    public object Estado()
    {
        try
        {
            var ps = new PrinterSettings { PrinterName = cfg.Impresora };
            if (!ps.IsValid)
                return new { lista = false, impresora = cfg.Impresora,
                    mensaje = $"La impresora «{cfg.Impresora}» no está instalada en esta PC. Ejecute instalar_impresora.ps1 (carpeta de la Estación) y conecte la impresora." };
            var (codigo, w, h) = Instalado(ps, forzar: true);
            var c = catalogo.Buscar(codigo);
            return new
            {
                lista = true, impresora = cfg.Impresora, anchoMm = Math.Round(w, 1), altoMm = Math.Round(h, 1),
                max1 = DatosEtiqueta.Max1, max2 = DatosEtiqueta.Max2, max3 = DatosEtiqueta.Max3,
                cartucho = new
                {
                    codigo, reconocido = codigo.Length > 0 && codigo != SinCartucho, registrado = c != null,
                    parte = c?.Parte, descripcion = c?.Descripcion, marco = c?.Marco ?? true, diseno = c?.Diseno ?? "auto",
                    disenoAuto = DisenoAuto(w, h, c), altoImprimibleMm = c?.AltoImprimibleMm
                },
                disenos = CatalogoCartuchos.Disenos,
                catalogo = catalogo.Lista().Select(x => new { x.c.Codigo, x.c.Parte, x.c.Descripcion, x.c.Diseno, x.c.Marco, x.c.AltoImprimibleMm, x.local })
            };
        }
        catch (Exception ex) { return new { lista = false, impresora = cfg.Impresora, mensaje = ex.Message }; }
    }

    /* Valores por defecto a partir de la prueba del registro local: nombre del tag, «Verificado el:» y la fecha de la
       prueba (al imprimir apenas termina es la de hoy; si se reimprime después, conserva la fecha real de la verificación). */
    public static DatosEtiqueta Armar(EntradaRegistro e, bool marco = true)
    {
        var fecha = (e.Fin ?? e.Inicio).ToString("dd/MM/yyyy");
        if (e.Simulada) fecha += "  SIMULADA";
        var tag = e.Tag;
        if (string.IsNullOrWhiteSpace(tag))
        {
            // Prueba libre (sin tag): se identifica con la serie del sensor, si la tiene.
            var serie = SerieDe(e);
            tag = serie.Length > 0 ? "Prueba libre S/N " + serie : "Prueba libre";
        }
        return new DatosEtiqueta(tag.Trim(), "Verificado el:", fecha, marco);
    }
    public static string SerieDe(EntradaRegistro e)
    {
        var s = e.Sensor ?? "";
        var i = s.LastIndexOf(" · ", StringComparison.Ordinal);
        s = (i >= 0 ? s[(i + 3)..] : "").Trim();
        return Regex.IsMatch(s, @"^(N\.?\s*/?\s*A\.?|S/?N|-+|—)$", RegexOptions.IgnoreCase) ? "" : s;   // "NA", "N/A": sin serie
    }
    // Marco por defecto según el cartucho puesto (el del catálogo; si no está, con marco).
    public bool MarcoPorDefecto() => catalogo.Buscar(Instalado(null).codigo)?.Marco ?? true;

    /* Vista previa en PNG, al tamaño real de la etiqueta a 300 ppp. Devuelve también la letra más pequeña usada y el diseño. */
    // sim: para ver cómo quedaría en otro cartucho sin tenerlo puesto (ancho y alto en mm y, opcional, su código del catálogo).
    public (byte[] png, float letraMin, bool legible, string diseno) Png(DatosEtiqueta d, string? diseno, (float w, float h, string? codigo)? sim = null)
    {
        var (codigo, w, h) = Instalado(null);
        if (sim is { } s && s.w is >= 5 and <= 200 && s.h is >= 3 and <= 100) (codigo, w, h) = (s.codigo ?? "", Math.Max(s.w, s.h), Math.Min(s.w, s.h));
        var dz = Resolver(diseno, codigo, w, h);
        const float ppp = 300f;
        int px(float mm) => (int)Math.Round(mm / 25.4f * ppp);
        using var bmp = new Bitmap(px(w), px(h));
        bmp.SetResolution(ppp, ppp);
        float min;
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.PageUnit = GraphicsUnit.Millimeter;
            min = Dibujar(g, w, h, d, dz);
            // Zona que no se imprime (cola transparente de las autolaminables): se muestra rayada en la vista previa.
            if (dz.altoImprimible is float ai)
            {
                using var br = new HatchBrush(HatchStyle.WideUpwardDiagonal, Color.FromArgb(180, 180, 180), Color.White);
                g.FillRectangle(br, 0, ai, w, h - ai);
            }
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return (ms.ToArray(), min, min >= LetraLegible, dz.tipo);
    }

    /* Imprime sin diálogo en la cola de Windows. Devuelve el diseño usado cuando el trabajo quedó en la cola. */
    public async Task<string> Imprimir(DatosEtiqueta d, int copias, string? diseno)
    {
        if (d.Linea1.Length + d.Linea2.Length + d.Linea3.Length == 0) throw new ArgumentException("La etiqueta está vacía.");
        copias = Math.Clamp(copias, 1, Math.Max(1, cfg.MaxCopias));
        if (!await una.WaitAsync(TimeSpan.FromSeconds(30))) throw new InvalidOperationException("La impresora está ocupada con otra etiqueta. Intente de nuevo.");
        try
        {
            var usado = "";
            await Task.Run(() =>
            {
                using var doc = new PrintDocument();
                doc.PrinterSettings.PrinterName = cfg.Impresora;
                if (!doc.PrinterSettings.IsValid)
                    throw new InvalidOperationException($"La impresora «{cfg.Impresora}» no está instalada en esta PC. Ejecute instalar_impresora.ps1 (carpeta de la Estación).");
                var (codigo, w0, h0) = Instalado(doc.PrinterSettings, forzar: true);   // el cartucho de este momento
                var dz = Resolver(diseno, codigo, w0, h0); usado = dz.tipo;
                doc.DocumentName = $"TRAZA · etiqueta {d.Linea1}";
                doc.PrintController = new StandardPrintController();            // sin diálogo ni ventana de progreso
                doc.PrinterSettings.Copies = (short)copias;
                doc.DefaultPageSettings.Landscape = true;                        // el texto va a lo largo de la etiqueta
                doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
                doc.PrintPage += (_, ev) =>
                {
                    var g = ev.Graphics!;
                    g.PageUnit = GraphicsUnit.Millimeter;
                    // El origen es el área imprimible: se compensa el margen físico para dibujar en coordenadas de la etiqueta.
                    g.TranslateTransform(-ev.PageSettings.HardMarginX * MmPorCentesima, -ev.PageSettings.HardMarginY * MmPorCentesima);
                    Dibujar(g, ev.PageBounds.Width * MmPorCentesima, ev.PageBounds.Height * MmPorCentesima, d, dz);
                    ev.HasMorePages = false;
                };
                doc.Print();
            });
            log.LogInformation("Etiqueta «{l1} | {l2} | {l3}» enviada a {imp} ({n} copia(s), diseño {d})", d.Linea1, d.Linea2, d.Linea3, cfg.Impresora, copias, usado);
            return usado;
        }
        finally { una.Release(); }
    }

    /* ---------- Diseños ---------- */
    // Automático según la forma: el probado para las pequeñas 2:1, una sola línea para las angostas y, si no, llenar el área.
    static string DisenoAuto(float w, float h, Cartucho? c)
    {
        var alto = (float?)c?.AltoImprimibleMm is float a && a < h ? a : h;
        if (alto < 8f) return "una_linea";
        if (alto <= 14f && w / alto is >= 1.6f and <= 2.4f) return "compacto";
        return "ajustar";
    }
    (string tipo, float? altoImprimible) Resolver(string? pedido, string codigo, float w, float h)
    {
        var c = catalogo.Buscar(codigo);
        var tipo = pedido is { Length: > 0 } && pedido != "auto" && CatalogoCartuchos.Disenos.Contains(pedido) ? pedido
            : c is { Diseno: not "auto" } ? c.Diseno : DisenoAuto(w, h, c);
        return (tipo, (float?)c?.AltoImprimibleMm is float a && a < h ? a : null);
    }

    /* Dibuja la etiqueta (en mm) con el diseño elegido. Devuelve la letra más pequeña usada (pt, sin escalar). */
    static float Dibujar(Graphics g, float w, float hTotal, DatosEtiqueta d, (string tipo, float? altoImprimible) dz)
    {
        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;     // impresora térmica: texto nítido, sin grises
        g.SmoothingMode = SmoothingMode.None;
        var h = dz.altoImprimible ?? hTotal;
        if (d.Marco)
        {
            var m = Math.Min(0.6f, h / 12f);
            using var pen = new Pen(Color.Black, 0.25f);
            g.DrawRectangle(pen, m, m, w - 2 * m, h - 2 * m);
        }
        return dz.tipo switch
        {
            "compacto" => Compacto(g, w, h, d),
            "una_linea" => UnaLinea(g, w, h, d),
            _ => Ajustar(g, w, h, d)
        };
    }

    /* Compacto: el diseño probado en 25,4 x 12,7 mm (con otra etiqueta se escala).
         LÍNEA 1            <- negrita; si es larga, en dos líneas (corta en "_", "-" o espacio) con la letra que quepa
         Línea 2            <- normal
         LÍNEA 3            <- negrita
       Si la línea 2 o la 3 quedan vacías, la línea 1 usa ese espacio. */
    static float Compacto(Graphics g, float w, float h, DatosEtiqueta d)
    {
        var k = Math.Min(w / 25.4f, h / 12.7f);
        float x = 1.3f * k, maxW = w - 2.6f * k, min = float.MaxValue;
        bool con2 = d.Linea2.Length > 0, con3 = d.Linea3.Length > 0;
        float arriba = 0.9f * k, zona1 = (con2 && con3 ? 5.4f : con2 || con3 ? 7.6f : 10.9f) * k;
        if (d.Linea1.Length > 0)
        {
            List<string> lineas = [d.Linea1];
            Font? f1 = null; var pt = 8.5f;
            for (; pt >= 3.5f; pt -= 0.25f)
            {
                f1?.Dispose(); f1 = new Font("Arial", pt * k, FontStyle.Bold);
                lineas = Partir(g, d.Linea1, f1, maxW);
                if (lineas.Count <= 2 && lineas.Count * f1.GetHeight(g) <= zona1 && lineas.All(l => g.MeasureString(l, f1).Width <= maxW)) break;
            }
            using (f1)
            {
                var alto = f1!.GetHeight(g);
                var y = arriba + Math.Max(0, zona1 - Math.Min(2, lineas.Count) * alto) / 2;   // centrado en su zona
                foreach (var l in lineas.Take(2)) { g.DrawString(l, f1, Brushes.Black, x, y); y += alto; }
            }
            min = Math.Min(min, Math.Max(pt, 3.5f));
        }
        float yAbajo = arriba + zona1;
        if (con2) { min = Math.Min(min, Linea(g, d.Linea2, 5.5f, k, FontStyle.Regular, x, yAbajo, maxW)); yAbajo += 2.2f * k; }
        if (con3) min = Math.Min(min, Linea(g, d.Linea3, 6.5f, k, FontStyle.Bold, x, yAbajo, maxW));
        return min == float.MaxValue ? 99 : min;
    }

    /* Ajustar: la letra más grande con la que las líneas llenan el área (la 1 puede ir en dos líneas), con el bloque centrado.
       Proporciones: línea 1 = 1,15 · base (negrita), línea 2 = 0,85 · base, línea 3 = base (negrita). Sirve para cualquier tamaño. */
    static float Ajustar(Graphics g, float w, float h, DatosEtiqueta d)
    {
        var margen = Math.Min(1.3f, Math.Min(w, h) / 8f);
        float maxW = w - 2 * margen, maxH = h - 2 * margen;
        var lineas1 = maxH > maxW * 0.6f ? 3 : 2;                              // en etiquetas altas (cuadradas) el tag puede ir en tres líneas
        var piezas = new[] { (d.Linea1, 1.15f, FontStyle.Bold, lineas1), (d.Linea2, 0.85f, FontStyle.Regular, 1), (d.Linea3, 1f, FontStyle.Bold, 1) }
            .Where(p => p.Item1.Length > 0).ToArray();
        if (piezas.Length == 0) return 99;
        List<(Font f, List<string> l)> Armar(float b) => piezas.Select(p =>
        {
            var f = new Font("Arial", b * p.Item2, p.Item3);
            return (f, p.Item4 > 1 ? Partir(g, p.Item1, f, maxW) : [p.Item1]);
        }).ToList();
        bool Cabe(List<(Font f, List<string> l)> a) =>
            a.Sum(x => x.l.Count * x.f.GetHeight(g)) <= maxH
            && a.Select((x, i) => x.l.Count <= piezas[i].Item4 && x.l.All(s => g.MeasureString(s, x.f).Width <= maxW)).All(ok => ok);
        var b = Math.Min(40f, h * 2.2f);
        var arm = Armar(b);
        while (b > 3.5f && !Cabe(arm)) { arm.ForEach(x => x.f.Dispose()); b -= 0.25f; arm = Armar(b); }
        var total = arm.Sum(x => x.l.Count * x.f.GetHeight(g));
        var y = margen + Math.Max(0, maxH - total) / 2;
        foreach (var (f, l) in arm)
        {
            foreach (var s in l) { g.DrawString(s, f, Brushes.Black, margen, y); y += f.GetHeight(g); }
            f.Dispose();
        }
        return b * piezas.Min(p => p.Item2);
    }

    /* Una línea: todo seguido («LÍNEA 1  Línea 2  LÍNEA 3»), para mangas termocontraíbles y cintas angostas. */
    static float UnaLinea(Graphics g, float w, float h, DatosEtiqueta d)
    {
        var margen = Math.Min(1.0f, h / 6f);
        float maxW = w - 2 * margen, maxH = h - 2 * margen;
        var partes = new[] { (d.Linea1, FontStyle.Bold), (d.Linea2, FontStyle.Regular), (d.Linea3, FontStyle.Bold) }.Where(p => p.Item1.Length > 0).ToArray();
        if (partes.Length == 0) return 99;
        float Ancho(float pt) => partes.Sum(p => { using var f = new Font("Arial", pt, p.Item2); return g.MeasureString(p.Item1 + "  ", f).Width; });
        var b = Math.Min(40f, h * 2.5f);
        while (b > 3.5f) { using var f0 = new Font("Arial", b, FontStyle.Bold); if (f0.GetHeight(g) <= maxH && Ancho(b) <= maxW) break; b -= 0.25f; }
        float x = margen;
        foreach (var (texto, estilo) in partes)
        {
            using var f = new Font("Arial", b, estilo);
            g.DrawString(texto, f, Brushes.Black, x, (h - f.GetHeight(g)) / 2);
            x += g.MeasureString(texto + "  ", f).Width;
        }
        return b;
    }

    // Corta el texto en líneas que quepan en el ancho, separando después de "_", "-" o espacio.
    static List<string> Partir(Graphics g, string texto, Font f, float maxW)
    {
        var res = new List<string>(); var actual = "";
        foreach (var p in Regex.Split(texto, @"(?<=[_\- ])").Where(p => p.Length > 0))
        {
            if (actual.Length > 0 && g.MeasureString(actual + p, f).Width > maxW) { res.Add(actual.TrimEnd()); actual = p; }
            else actual += p;
        }
        if (actual.Length > 0) res.Add(actual.TrimEnd());
        return res;
    }

    // Una línea: se achica hasta que quepa en el ancho. Devuelve el tamaño usado (pt, sin escalar).
    static float Linea(Graphics g, string texto, float puntos, float k, FontStyle estilo, float x, float y, float maxW)
    {
        var tam = puntos;
        var f = new Font("Arial", tam * k, estilo);
        try
        {
            while (tam > 3.5f && g.MeasureString(texto, f).Width > maxW) { f.Dispose(); tam -= 0.25f; f = new Font("Arial", tam * k, estilo); }
            g.DrawString(texto, f, Brushes.Black, x, y);
            return tam;
        }
        finally { f.Dispose(); }
    }

    /* Cartucho puesto: el controlador informa su código como nombre del tamaño de papel por defecto («Installed Part»). */
    (string codigo, float w, float h) Instalado(PrinterSettings? ps, bool forzar = false)
    {
        if (!forzar && DateTime.Now < instalado.hasta) return (instalado.codigo, instalado.w, instalado.h);
        try
        {
            ps ??= new PrinterSettings { PrinterName = cfg.Impresora };
            if (ps.IsValid)
            {
                var p = ps.DefaultPageSettings.PaperSize;
                var (w, h) = Medida(p);
                instalado = (p.PaperName ?? "", w, h, DateTime.Now.AddMinutes(1));
                return (instalado.codigo, w, h);
            }
        }
        catch (Exception ex) { log.LogDebug(ex, "No se pudo leer el cartucho de {imp}", cfg.Impresora); }
        return ("", TamanoRespaldo.Width, TamanoRespaldo.Height);
    }

    // Horizontal: el lado largo es el ancho.
    static (float w, float h) Medida(PaperSize p)
    {
        float a = p.Width * MmPorCentesima, b = p.Height * MmPorCentesima;
        return a <= 0 || b <= 0 ? (TamanoRespaldo.Width, TamanoRespaldo.Height) : (Math.Max(a, b), Math.Min(a, b));
    }
}
