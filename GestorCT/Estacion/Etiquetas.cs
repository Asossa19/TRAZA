// Etiqueta del sensor probado: se imprime en la impresora de etiquetas instalada en Windows (Brady M511 por USB, con su
// controlador; ver instalar_impresora.ps1). La imprime este proceso, sin diálogo, con la cola de Windows: no toca el pozo ni el COM.
// - Tamaño: el que informa el controlador para el cartucho puesto (M4-131-499 = 12,7 x 25,4 mm). El texto va a lo largo.
// - Contenido por defecto: nombre del tag, «Verificado el:» y la fecha de la prueba. El técnico puede editar las tres
//   líneas en el diálogo antes de imprimir (con vista previa en vivo, dibujada aquí mismo: lo que ve es lo que sale).
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;

// La Estación es solo para Windows (puerto COM del pozo, cuenta de Windows ante el servidor y ahora la cola de impresión).
[assembly: SupportedOSPlatform("windows")]

public sealed class ConfigEtiqueta
{
    public string Impresora { get; set; } = "M511";   // nombre de la impresora en Windows
    public int MaxCopias { get; set; } = 5;
}

// Lo que manda la página: las tres líneas (editadas o no), el marco y las copias. Si una línea viene null, se usa la de por defecto.
public sealed record ImprimirEtiquetaDto(int? Copias, string? Linea1 = null, string? Linea2 = null, string? Linea3 = null, bool? Marco = null);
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

public sealed class Etiquetadora(ConfigEtiqueta cfg, ILogger<Etiquetadora> log)
{
    const float MmPorCentesima = 0.254f;                 // PaperSize y PageBounds vienen en centésimas de pulgada
    const float LetraLegible = 5f;                        // por debajo de esto (pt) la página avisa que el texto sale muy pequeño
    static readonly SizeF TamanoRespaldo = new(25.4f, 12.7f);
    readonly SemaphoreSlim una = new(1, 1);              // un trabajo a la vez
    (float w, float h, DateTime hasta) tamano;            // tamaño de la etiqueta (consultarlo a Windows tarda): se guarda 1 min

    public string Impresora => cfg.Impresora;

    /* Estado de la impresora para la página: si está instalada, si Windows la ve conectada y qué etiqueta tiene puesta.
       09-12-2026: «instalada» no es «conectada». Con la M511 desenchufada la cola sigue «Normal», pero Windows la marca sin
       conexión (atributo WORK_OFFLINE del puerto USB). Eso se informa como «conectada = false»; no bloquea la impresión,
       porque el trabajo queda en la cola y sale al conectarla. */
    public object Estado()
    {
        try
        {
            var ps = new PrinterSettings { PrinterName = cfg.Impresora };
            if (!ps.IsValid)
                return new { lista = false, conectada = (bool?)false, impresora = cfg.Impresora,
                    mensaje = $"La impresora «{cfg.Impresora}» no está instalada en esta PC. Ejecute instalar_impresora.ps1 (carpeta de la Estación) y conecte la impresora." };
            var (w, h) = Medida(ps.DefaultPageSettings.PaperSize);
            tamano = (w, h, DateTime.Now.AddMinutes(1));
            var con = Conectada(cfg.Impresora);
            return new { lista = true, conectada = con, impresora = cfg.Impresora, papel = ps.DefaultPageSettings.PaperSize.PaperName, anchoMm = Math.Round(w, 1), altoMm = Math.Round(h, 1),
                max1 = DatosEtiqueta.Max1, max2 = DatosEtiqueta.Max2, max3 = DatosEtiqueta.Max3,
                mensaje = con == false ? $"{cfg.Impresora} instalada, pero Windows la ve sin conexión: conecte el cable USB y enciéndala." : null };
        }
        catch (Exception ex) { return new { lista = false, conectada = (bool?)null, impresora = cfg.Impresora, mensaje = ex.Message }; }
    }

    // Lee PRINTER_INFO_2 de la cola: sin conexión si tiene WORK_OFFLINE (0x400) o el estado OFFLINE (0x80). null = no se pudo saber.
    static bool? Conectada(string impresora)
    {
        if (!OperatingSystem.IsWindows() || !OpenPrinter(impresora, out var h, IntPtr.Zero)) return null;
        try
        {
            GetPrinter(h, 2, IntPtr.Zero, 0, out var n);
            if (n <= 0) return null;
            var buf = Marshal.AllocHGlobal(n);
            try
            {
                if (!GetPrinter(h, 2, buf, n, out _)) return null;
                var pi = Marshal.PtrToStructure<PrinterInfo2>(buf);
                return (pi.Attributes & 0x400) == 0 && (pi.Status & 0x80) == 0;
            }
            finally { Marshal.FreeHGlobal(buf); }
        }
        finally { ClosePrinter(h); }
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PrinterInfo2
    {
        public IntPtr pServerName, pPrinterName, pShareName, pPortName, pDriverName, pComment, pLocation, pDevMode,
            pSepFile, pPrintProcessor, pDatatype, pParameters, pSecurityDescriptor;
        public uint Attributes, Priority, DefaultPriority, StartTime, UntilTime, Status, cJobs, AveragePPM;
    }
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool OpenPrinter(string nombre, out IntPtr h, IntPtr def);
    [DllImport("winspool.drv", SetLastError = true)] static extern bool ClosePrinter(IntPtr h);
    [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool GetPrinter(IntPtr h, int nivel, IntPtr buf, int tam, out int necesita);

    /* Valores por defecto a partir de la prueba del registro local: nombre del tag, «Verificado el:» y la fecha de la
       prueba (al imprimir apenas termina es la de hoy; si se reimprime después, conserva la fecha real de la verificación). */
    public static DatosEtiqueta Armar(EntradaRegistro e)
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
        return new DatosEtiqueta(tag.Trim(), "Verificado el:", fecha);
    }
    public static string SerieDe(EntradaRegistro e)
    {
        var s = e.Sensor ?? "";
        var i = s.LastIndexOf(" · ", StringComparison.Ordinal);
        s = (i >= 0 ? s[(i + 3)..] : "").Trim();
        return Regex.IsMatch(s, @"^(N\.?\s*/?\s*A\.?|S/?N|-+|—)$", RegexOptions.IgnoreCase) ? "" : s;   // "NA", "N/A": sin serie
    }

    /* Vista previa en PNG, al tamaño real de la etiqueta a 300 ppp. Devuelve también la letra más pequeña que tuvo que usar. */
    public (byte[] png, float letraMin, bool legible) Png(DatosEtiqueta d)
    {
        var (w, h) = TamanoActual();
        const float ppp = 300f;
        int px(float mm) => (int)Math.Round(mm / 25.4f * ppp);
        using var bmp = new Bitmap(px(w), px(h));
        bmp.SetResolution(ppp, ppp);
        float min;
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.PageUnit = GraphicsUnit.Millimeter;
            min = Dibujar(g, w, h, d);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return (ms.ToArray(), min, min >= LetraLegible);
    }

    /* Imprime sin diálogo en la cola de Windows. Devuelve cuando el trabajo quedó en la cola. */
    public async Task Imprimir(DatosEtiqueta d, int copias)
    {
        if (d.Linea1.Length + d.Linea2.Length + d.Linea3.Length == 0) throw new ArgumentException("La etiqueta está vacía.");
        copias = Math.Clamp(copias, 1, Math.Max(1, cfg.MaxCopias));
        if (!await una.WaitAsync(TimeSpan.FromSeconds(30))) throw new InvalidOperationException("La impresora está ocupada con otra etiqueta. Intente de nuevo.");
        try
        {
            await Task.Run(() =>
            {
                using var doc = new PrintDocument();
                doc.PrinterSettings.PrinterName = cfg.Impresora;
                if (!doc.PrinterSettings.IsValid)
                    throw new InvalidOperationException($"La impresora «{cfg.Impresora}» no está instalada en esta PC. Ejecute instalar_impresora.ps1 (carpeta de la Estación).");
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
                    Dibujar(g, ev.PageBounds.Width * MmPorCentesima, ev.PageBounds.Height * MmPorCentesima, d);
                    ev.HasMorePages = false;
                };
                doc.Print();
            });
            log.LogInformation("Etiqueta «{l1} | {l2} | {l3}» enviada a {imp} ({n} copia(s))", d.Linea1, d.Linea2, d.Linea3, cfg.Impresora, copias);
        }
        finally { una.Release(); }
    }

    /* Diseño (en mm), para 25,4 x 12,7 mm (con otra etiqueta se escala):
         LÍNEA 1            <- negrita; si es larga, en dos líneas (corta en "_", "-" o espacio) con la letra que quepa
         Línea 2            <- normal
         LÍNEA 3            <- negrita
       Si la línea 2 o la 3 quedan vacías, la línea 1 usa ese espacio. Devuelve la letra más pequeña usada (pt, sin escalar). */
    static float Dibujar(Graphics g, float w, float h, DatosEtiqueta d)
    {
        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;     // impresora térmica: texto nítido, sin grises
        g.SmoothingMode = SmoothingMode.None;
        var k = Math.Min(w / 25.4f, h / 12.7f);
        if (d.Marco)
        {
            using var pen = new Pen(Color.Black, 0.25f);
            g.DrawRectangle(pen, 0.6f * k, 0.6f * k, w - 1.2f * k, h - 1.2f * k);
        }
        float x = 1.3f * k, maxW = w - 2.6f * k, min = float.MaxValue;
        bool con2 = d.Linea2.Length > 0, con3 = d.Linea3.Length > 0;

        // Línea 1: la letra más grande (8,5 a 3,5 pt) con la que entra en dos líneas dentro de su zona.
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

    (float w, float h) TamanoActual()
    {
        if (DateTime.Now < tamano.hasta) return (tamano.w, tamano.h);
        try
        {
            var ps = new PrinterSettings { PrinterName = cfg.Impresora };
            if (ps.IsValid) { var (w, h) = Medida(ps.DefaultPageSettings.PaperSize); tamano = (w, h, DateTime.Now.AddMinutes(1)); return (w, h); }
        }
        catch (Exception ex) { log.LogDebug(ex, "No se pudo leer el tamaño de etiqueta de {imp}", cfg.Impresora); }
        return (TamanoRespaldo.Width, TamanoRespaldo.Height);
    }

    // Horizontal: el lado largo es el ancho.
    static (float w, float h) Medida(PaperSize p)
    {
        float a = p.Width * MmPorCentesima, b = p.Height * MmPorCentesima;
        return a <= 0 || b <= 0 ? (TamanoRespaldo.Width, TamanoRespaldo.Height) : (Math.Max(a, b), Math.Min(a, b));
    }
}
