// TRAZA · Etiquetadora (fase 1, 16-12-2026). Motor de etiquetas COMPARTIDO por TRAZA y la Estación (el .csproj de la Estación
// enlaza este archivo). Dibuja una plantilla con los datos de un tag a la resolución de la impresora: la vista previa (PNG) y la
// impresión salen del mismo dibujo, así que lo que se ve es lo que sale. Imprime por el controlador de Windows (Brady M511 hoy;
// cualquier Brady con controlador de Windows, como BMP21 o M611, entra igual), sin diálogo.
//
// Plantilla = tamaño en mm + lista de elementos (texto con {campos}, QR, línea, rectángulo). Las coordenadas van en mm desde la
// esquina superior izquierda de la etiqueta, con el lado largo horizontal.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Etiquetado;

public sealed class ElementoEtiqueta
{
    public string Tipo { get; set; } = "texto";          // texto | qr | barras | logo | linea | rect
    public float X { get; set; }
    public float Y { get; set; }
    public float W { get; set; } = 10;
    public float H { get; set; } = 3;
    public string? Texto { get; set; }                   // texto: admite {campos}; qr: contenido del código, también con {campos}
    public float Pt { get; set; } = 6;                   // tamaño máximo de letra (puntos)
    public float PtMin { get; set; } = 3.5f;             // se achica hasta aquí para que quepa
    public bool Negrita { get; set; }
    public string Alinear { get; set; } = "izq";         // izq | centro | der
    public int Lineas { get; set; } = 1;                 // máximo de renglones (corta en "_", "-" o espacio)
    public int Rotacion { get; set; }                    // 0 | 90 | 270
    public float Grosor { get; set; } = 0.25f;           // línea y rectángulo (mm)
}

public sealed class PlantillaEtiqueta
{
    public long Id { get; set; }
    public string Nombre { get; set; } = "";
    public string? Descripcion { get; set; }
    public bool Oficial { get; set; } = true;
    public string? Dueno { get; set; }
    public bool Editable { get; set; }                   // para el usuario que la pide: la puede cambiar o borrar
    public float AnchoMm { get; set; } = 25.4f;
    public float AltoMm { get; set; } = 12.7f;
    public bool Marco { get; set; }
    public List<ElementoEtiqueta> Elementos { get; set; } = [];
}

/* Campos que se pueden usar en los textos: {tag}, {tid}, {descripcion}, {central}, {unidad}, {magnitud}, {sensor}, {serie},
   {fecha_verificacion}, {vence}, {resultado}, {hoy}. Un campo vacío se borra junto con su etiqueta fija si la línea queda sin datos. */
public static class CamposEtiqueta
{
    public static readonly (string Clave, string Nombre)[] Lista =
    [
        ("tag", "Nombre del tag"), ("tid", "TG-"), ("descripcion", "Descripción"), ("central", "Central"), ("unidad", "Unidad"),
        ("magnitud", "Magnitud"), ("sensor", "Sensor"), ("serie", "Serie del sensor"), ("fecha_verificacion", "Fecha de verificación"),
        ("vence", "Vence"), ("resultado", "Resultado"), ("hoy", "Fecha de hoy"),
    ];
    static readonly Regex Rx = new(@"\{([a-z_]+)\}", RegexOptions.Compiled);
    public static string Llenar(string? texto, IReadOnlyDictionary<string, string?> d) =>
        Rx.Replace(texto ?? "", m => m.Groups[1].Value == "hoy" ? DateTime.Now.ToString("dd/MM/yyyy") : d.TryGetValue(m.Groups[1].Value, out var v) ? v ?? "" : m.Value);
    // Una línea cuyos campos quedaron todos vacíos no se dibuja (p. ej. «Vence: {vence}» sin verificación).
    public static bool SinDatos(string? texto, IReadOnlyDictionary<string, string?> d)
    {
        var ms = Rx.Matches(texto ?? "");
        return ms.Count > 0 && ms.All(m => m.Groups[1].Value != "hoy" && string.IsNullOrWhiteSpace(d.GetValueOrDefault(m.Groups[1].Value)));
    }
}

public sealed record ImpresoraInfo(string Nombre, bool Instalada, bool? Conectada, string? Papel, float AnchoMm, float AltoMm, string? Mensaje);

[SupportedOSPlatform("windows")]
public static partial class MotorEtiquetas
{
    const float MmPorCentesima = 0.254f;
    public const float LetraLegible = 4f;
    static readonly SemaphoreSlim una = new(1, 1);

    /* Vista previa en PNG a 300 ppp. Devuelve también la letra más pequeña usada y avisos (texto que no cabe, etc.). */
    public static (byte[] Png, float LetraMin, List<string> Avisos) Png(PlantillaEtiqueta p, IReadOnlyDictionary<string, string?> datos, float ppp = 300f)
    {
        int px(float mm) => Math.Max(1, (int)Math.Round(mm / 25.4f * ppp));
        using var bmp = new Bitmap(px(p.AnchoMm), px(p.AltoMm));
        bmp.SetResolution(ppp, ppp);
        var avisos = new List<string>(); float min;
        using (var g = Graphics.FromImage(bmp))
        {
            g.Clear(Color.White);
            g.PageUnit = GraphicsUnit.Millimeter;
            min = Dibujar(g, p, datos, avisos);
        }
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return (ms.ToArray(), min, avisos);
    }

    /* Imprime una o varias etiquetas (una página por etiqueta) sin diálogo. Si el cartucho puesto tiene otro tamaño que la
       plantilla, la etiqueta se escala para caber y se avisa. */
    public static async Task<List<string>> Imprimir(string impresora, PlantillaEtiqueta p, IReadOnlyList<IReadOnlyDictionary<string, string?>> etiquetas, int copias, string nombreTrabajo)
    {
        if (etiquetas.Count == 0) throw new ArgumentException("No hay etiquetas que imprimir.");
        copias = Math.Clamp(copias, 1, 20);
        var avisos = new List<string>();
        if (!await una.WaitAsync(TimeSpan.FromSeconds(30))) throw new InvalidOperationException("La impresora está ocupada con otro trabajo. Intente de nuevo.");
        try
        {
            await Task.Run(() =>
            {
                using var doc = new PrintDocument();
                doc.PrinterSettings.PrinterName = impresora;
                if (!doc.PrinterSettings.IsValid) throw new InvalidOperationException($"La impresora «{impresora}» no está instalada en esta PC.");
                doc.DocumentName = "TRAZA · " + nombreTrabajo;
                doc.PrintController = new StandardPrintController();
                doc.PrinterSettings.Copies = (short)copias;
                doc.PrinterSettings.Collate = true;
                doc.DefaultPageSettings.Landscape = true;                 // el lado largo de la etiqueta va horizontal
                doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);
                var i = 0;
                doc.PrintPage += (_, ev) =>
                {
                    var g = ev.Graphics!;
                    g.PageUnit = GraphicsUnit.Millimeter;
                    g.TranslateTransform(-ev.PageSettings.HardMarginX * MmPorCentesima, -ev.PageSettings.HardMarginY * MmPorCentesima);
                    float w = ev.PageBounds.Width * MmPorCentesima, h = ev.PageBounds.Height * MmPorCentesima;
                    if (i == 0 && (Math.Abs(w - p.AnchoMm) > 1 || Math.Abs(h - p.AltoMm) > 1))
                        avisos.Add($"El cartucho puesto es de {w:0.#} × {h:0.#} mm y la plantilla de {p.AnchoMm:0.#} × {p.AltoMm:0.#} mm: la etiqueta se ajustó al tamaño del cartucho.");
                    var k = Math.Min(w / p.AnchoMm, h / p.AltoMm);
                    g.ScaleTransform(k, k);
                    Dibujar(g, p, etiquetas[i], null);
                    i++;
                    ev.HasMorePages = i < etiquetas.Count;
                };
                doc.Print();
            });
        }
        finally { una.Release(); }
        return avisos;
    }

    /* Impresoras instaladas en Windows, con su estado y el tamaño de la etiqueta puesta. «cuales» elige por el nombre ANTES de
       consultar cada una (28-12-2026): consultar una impresora de red tarda segundos, y solo interesan las de etiquetas. */
    public static List<ImpresoraInfo> Impresoras(Func<string, bool>? cuales = null)
    {
        var l = new List<ImpresoraInfo>();
        var nombres = PrinterSettings.InstalledPrinters.Cast<string>().Where(n => cuales == null || cuales(n)).ToList();
        foreach (var n in nombres)
        {
            try
            {
                var ps = new PrinterSettings { PrinterName = n };
                if (!ps.IsValid) { l.Add(new(n, false, false, null, 0, 0, $"La impresora «{n}» no está instalada en esta PC.")); continue; }
                var (w, h) = Medida(ps.DefaultPageSettings.PaperSize);
                var con = Conectada(n);
                l.Add(new(n, true, con, ps.DefaultPageSettings.PaperSize.PaperName, (float)Math.Round(w, 1), (float)Math.Round(h, 1),
                    con == false ? $"{n} está instalada, pero Windows la ve sin conexión: conecte el cable USB y enciéndala." : null));
            }
            catch (Exception ex) { l.Add(new(n, false, null, null, 0, 0, ex.Message)); }
        }
        return l;
    }
    // Las impresoras de etiquetas Brady (por nombre del controlador o de la cola).
    public static bool EsEtiquetadora(string nombre) => Regex.IsMatch(nombre, @"\b(M511|M611|BMP\d*|i\d{4}|Brady)\b", RegexOptions.IgnoreCase);

    /* ===== Dibujo ===== */
    public static float Dibujar(Graphics g, PlantillaEtiqueta p, IReadOnlyDictionary<string, string?> datos, List<string>? avisos)
    {
        g.TextRenderingHint = TextRenderingHint.SingleBitPerPixelGridFit;     // impresora térmica: sin grises
        g.SmoothingMode = SmoothingMode.None;
        float min = 99;
        if (p.Marco) { using var pen = new Pen(Color.Black, 0.25f); g.DrawRectangle(pen, 0.6f, 0.6f, p.AnchoMm - 1.2f, p.AltoMm - 1.2f); }
        foreach (var e in p.Elementos)
        {
            if (e.X < -0.05f || e.Y < -0.05f || e.X + e.W > p.AnchoMm + 0.05f || e.Y + e.H > p.AltoMm + 0.05f) avisos?.Add("Hay un elemento que se sale de la etiqueta.");
            var estado = g.Save();
            try
            {
                // Rotación alrededor del centro del recuadro del elemento (etiquetas de cable, textos verticales).
                if (e.Rotacion is 90 or 270)
                {
                    g.TranslateTransform(e.X + e.W / 2, e.Y + e.H / 2);
                    g.RotateTransform(e.Rotacion);
                    g.TranslateTransform(-(e.H / 2), -(e.W / 2));
                }
                else g.TranslateTransform(e.X, e.Y);
                float w = e.Rotacion is 90 or 270 ? e.H : e.W, h = e.Rotacion is 90 or 270 ? e.W : e.H;
                switch (e.Tipo)
                {
                    case "texto":
                        if (CamposEtiqueta.SinDatos(e.Texto, datos)) break;
                        var t = Limpiar(CamposEtiqueta.Llenar(e.Texto, datos));
                        if (t.Length == 0) break;
                        var (pt, cabe) = Texto(g, t, e, w, h);
                        min = Math.Min(min, pt);
                        if (!cabe) avisos?.Add($"«{(t.Length > 30 ? t[..30] + "…" : t)}» no cabe completo: se recortó.");
                        break;
                    case "qr":
                        var c = CamposEtiqueta.Llenar(e.Texto, datos).Trim();
                        if (c.Length > 0) Qr(g, c, Math.Min(w, h), avisos);
                        break;
                    case "barras":
                        var cb = CamposEtiqueta.Llenar(e.Texto, datos).Trim();
                        if (cb.Length > 0) Barras(g, cb, w, h, avisos);
                        break;
                    case "logo": Logo(g, p, w, h, avisos); break;
                    case "linea":
                        using (var pen = new Pen(Color.Black, e.Grosor)) g.DrawLine(pen, 0, 0, w, h <= e.Grosor ? 0 : h);
                        break;
                    case "rect":
                        using (var pen = new Pen(Color.Black, e.Grosor)) g.DrawRectangle(pen, 0, 0, w, h);
                        break;
                }
            }
            finally { g.Restore(estado); }
        }
        return min;
    }

    static string Limpiar(string s) => Regex.Replace(s, @"[\p{C}]", " ").Trim();

    // Texto en su recuadro: la letra más grande (Pt → PtMin) con la que entra en sus renglones. Devuelve la letra y si cupo.
    static (float pt, bool cabe) Texto(Graphics g, string t, ElementoEtiqueta e, float w, float h)
    {
        var estilo = e.Negrita ? FontStyle.Bold : FontStyle.Regular;
        List<string> lineas = [t]; Font? f = null; var pt = e.Pt; var cabe = false;
        for (; pt >= e.PtMin - 0.001f; pt -= 0.25f)
        {
            f?.Dispose(); f = new Font("Arial", pt * 0.3528f, estilo, GraphicsUnit.Millimeter);   // 1 pt = 0,3528 mm
            lineas = e.Lineas > 1 ? Partir(g, t, f, w) : [t];
            if (lineas.Count <= Math.Max(1, e.Lineas) && lineas.Count * f.GetHeight(g) <= h + 0.2f && lineas.All(l => g.MeasureString(l, f).Width <= w + 0.1f)) { cabe = true; break; }
        }
        if (!cabe) { pt = e.PtMin; f?.Dispose(); f = new Font("Arial", pt * 0.3528f, estilo, GraphicsUnit.Millimeter); lineas = e.Lineas > 1 ? Partir(g, t, f, w) : [t]; }
        using (f)
        {
            var alto = f!.GetHeight(g);
            var usar = lineas.Take(Math.Max(1, e.Lineas)).ToList();
            var y = Math.Max(0, (h - usar.Count * alto) / 2);                     // centrado vertical en su recuadro
            using var fmt = new StringFormat(StringFormat.GenericTypographic) { FormatFlags = StringFormatFlags.NoWrap, Trimming = StringTrimming.None };
            fmt.Alignment = e.Alinear == "centro" ? StringAlignment.Center : e.Alinear == "der" ? StringAlignment.Far : StringAlignment.Near;
            var clip = g.Clip; g.SetClip(new RectangleF(0, 0, w, h));
            foreach (var l in usar) { g.DrawString(l, f, Brushes.Black, new RectangleF(0, y, w, alto * 1.2f), fmt); y += alto; }
            g.Clip = clip;
        }
        return (pt, cabe);
    }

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

    // QR dibujado módulo por módulo (nítido en la térmica). Avisa si cada módulo queda demasiado pequeño para leerlo.
    static void Qr(Graphics g, string contenido, float lado, List<string>? avisos)
    {
        using var gen = new QRCoder.QRCodeGenerator();
        using var datos = gen.CreateQrCode(contenido, QRCoder.QRCodeGenerator.ECCLevel.M);
        var m = datos.ModuleMatrix; int n = m.Count;
        var modulo = lado / n;
        if (modulo < 0.25f) avisos?.Add($"El QR es muy denso para su tamaño ({modulo:0.00} mm por punto): acorte su contenido o agrándelo.");
        for (var y = 0; y < n; y++)
            for (var x = 0; x < n; x++)
                if (m[y][x]) g.FillRectangle(Brushes.Black, x * modulo, y * modulo, modulo + 0.01f, modulo + 0.01f);
    }

    static (float w, float h) Medida(PaperSize p)
    {
        float a = p.Width * MmPorCentesima, b = p.Height * MmPorCentesima;
        return a <= 0 || b <= 0 ? (25.4f, 12.7f) : (Math.Max(a, b), Math.Min(a, b));
    }

    static bool? Conectada(string impresora)
    {
        if (!OpenPrinter(impresora, out var h, IntPtr.Zero)) return null;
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

    /* Plantillas predefinidas (para el cartucho M4-131-499, 25,4 × 12,7 mm; los otros cartuchos están por confirmar). */
    public static List<PlantillaEtiqueta> Predefinidas() =>
    [
        new() { Nombre = "Verificación del sensor", Descripcion = "Tag, fecha de verificación y vencimiento", Marco = true, Elementos = [
            new() { Texto = "{tag}", X = 1.3f, Y = 0.9f, W = 22.8f, H = 5.4f, Pt = 8.5f, Negrita = true, Lineas = 2 },
            new() { Texto = "Verificado: {fecha_verificacion}", X = 1.3f, Y = 6.6f, W = 22.8f, H = 2.4f, Pt = 6f },
            new() { Texto = "Vence: {vence}", X = 1.3f, Y = 9.0f, W = 22.8f, H = 2.6f, Pt = 6.5f, Negrita = true } ] },
        // 28-12-2026 (pedido del usuario): sin la línea de TG-, central y unidad; la descripción en medio (hasta 2 renglones, se achica
        // para que quepa) y «Vence» al final.
        new() { Nombre = "Identificación del tag", Descripcion = "Nombre, descripción y vencimiento", Elementos = [
            new() { Texto = "{tag}", X = 1f, Y = 0.6f, W = 23.4f, H = 5.4f, Pt = 9f, Negrita = true, Lineas = 2 },
            new() { Texto = "{descripcion}", X = 1f, Y = 6.1f, W = 23.4f, H = 3.6f, Pt = 6f, PtMin = 3.5f, Lineas = 2 },
            new() { Texto = "Vence: {vence}", X = 1f, Y = 9.8f, W = 23.4f, H = 2.4f, Pt = 6f, Negrita = true } ] },
        new() { Nombre = "Cable y bornera", Descripcion = "Nombre del tag repetido, para envolver un cable (tamaño de cartucho por confirmar)", Elementos = [
            new() { Texto = "{tag}", X = 0.8f, Y = 0.6f, W = 23.8f, H = 5.4f, Pt = 9f, Negrita = true, Alinear = "centro", Lineas = 2 },
            new() { Tipo = "linea", X = 0.8f, Y = 6.35f, W = 23.8f, H = 0, Grosor = 0.15f },
            new() { Texto = "{tag}", X = 0.8f, Y = 6.7f, W = 23.8f, H = 5.4f, Pt = 9f, Negrita = true, Alinear = "centro", Lineas = 2 } ] },
        new() { Nombre = "Tag con código QR", Descripcion = "QR con el TG- y el nombre, más el nombre y el TG- en texto", Elementos = [
            new() { Tipo = "qr", Texto = "{tid} {tag}", X = 0.7f, Y = 0.7f, W = 11.3f, H = 11.3f },
            new() { Texto = "{tag}", X = 12.8f, Y = 0.8f, W = 11.9f, H = 7.6f, Pt = 7f, Negrita = true, Lineas = 3 },
            new() { Texto = "{tid}", X = 12.8f, Y = 8.8f, W = 11.9f, H = 3f, Pt = 6f } ] },
    ];
}

/* Lo que se guarda/manda de una plantilla en JSON (camelCase, como el resto de TRAZA). */
public static class JsonEtiquetas
{
    public static readonly System.Text.Json.JsonSerializerOptions Opc = new(System.Text.Json.JsonSerializerDefaults.Web)
    { DefaultIgnoreCondition = JsonIgnoreCondition.Never };
}
