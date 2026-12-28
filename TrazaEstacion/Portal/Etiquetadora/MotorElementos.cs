// TRAZA · Etiquetadora (fase 3, 21-12-2026). Elementos nuevos del motor compartido (logo y código de barras) y revisión de las
// plantillas que llegan del diseñador. Lo enlaza también el .csproj de la Estación.
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace Etiquetado;

public static partial class MotorEtiquetas
{
    /* ===== Logo: solo en etiquetas grandes (decisión del usuario, 16-12-2026) ===== */
    public const float LogoAnchoEtiqueta = 38f, LogoAltoEtiqueta = 19f, LogoAnchoMin = 20f;
    static readonly Lazy<Bitmap?> logo = new(() =>
    {
        try { using var ms = new MemoryStream(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "comun", "logo-coopelesca-electricidad.png"))); using var b = new Bitmap(ms); return new Bitmap(b); }
        catch { return null; }
    });

    // En blanco y negro puro (la térmica no tiene grises ni color), a los puntos reales de la impresora y sin deformar.
    static void Logo(Graphics g, PlantillaEtiqueta p, float w, float h, List<string>? avisos)
    {
        if (p.AnchoMm < LogoAnchoEtiqueta || p.AltoMm < LogoAltoEtiqueta)
        { avisos?.Add($"El logo no se imprime: esta etiqueta es muy pequeña (necesita al menos {LogoAnchoEtiqueta:0} × {LogoAltoEtiqueta:0} mm)."); return; }
        if (logo.Value is not { } img) { avisos?.Add("No se encontró el archivo del logo."); return; }
        lock (img)
        {
            var k = Math.Min(w / img.Width, h / img.Height);
            float lw = img.Width * k, lh = img.Height * k;
            if (lw < LogoAnchoMin) avisos?.Add($"El logo queda de {lw:0.#} mm de ancho: con menos de {LogoAnchoMin:0} mm puede no leerse.");
            int pw = Math.Max(1, (int)Math.Round(lw / 25.4f * g.DpiX)), ph = Math.Max(1, (int)Math.Round(lh / 25.4f * g.DpiY));
            using var bn = new Bitmap(pw, ph, PixelFormat.Format32bppArgb);
            using (var gb = Graphics.FromImage(bn))
            {
                gb.Clear(Color.White); gb.InterpolationMode = InterpolationMode.HighQualityBicubic; gb.PixelOffsetMode = PixelOffsetMode.HighQuality;
                gb.DrawImage(img, new Rectangle(0, 0, pw, ph));
            }
            for (var y = 0; y < ph; y++)
                for (var x = 0; x < pw; x++) bn.SetPixel(x, y, bn.GetPixel(x, y).GetBrightness() < 0.62f ? Color.Black : Color.Transparent);
            g.InterpolationMode = InterpolationMode.NearestNeighbor; g.PixelOffsetMode = PixelOffsetMode.Half;
            g.DrawImage(bn, new RectangleF((w - lw) / 2, (h - lh) / 2, lw, lh));
        }
    }

    /* ===== Código de barras Code 128 (juego B: letras, números y signos comunes) ===== */
    static readonly string[] C128 = ("212222 222122 222221 121223 121322 131222 122213 122312 132212 221213 221312 231212 112232 122132 122231 113222 123122 123221 223211 221132 " +
        "221231 213212 223112 312131 311222 321122 321221 312212 322112 322211 212123 212321 232121 111323 131123 131321 112313 132113 132311 211313 " +
        "231113 231311 112133 112331 132131 113123 113321 133121 313121 211331 231131 213113 213311 213131 311123 311321 331121 312113 312311 332111 " +
        "314111 221411 431111 111224 111422 121124 121421 141122 141221 112214 112412 122114 122411 142112 142211 241211 221114 413111 241112 134111 " +
        "111242 121142 121241 114212 124112 124211 411212 421112 421211 212141 214121 412121 111143 111341 131141 114113 114311 411113 411311 113141 " +
        "114131 311141 411131 211412 211214 211232 2331112").Split(' ');

    static void Barras(Graphics g, string t, float w, float h, List<string>? avisos)
    {
        if (t.Any(c => c < 32 || c > 126)) { avisos?.Add($"El código de barras no admite tildes ni ñ («{t}»): use un código QR."); return; }
        var cod = new List<int> { 104 }; cod.AddRange(t.Select(c => c - 32));
        cod.Add(cod.Select((v, i) => v * Math.Max(1, i)).Sum() % 103); cod.Add(106);
        var anchos = string.Concat(cod.Select(c => C128[c])).Select(c => c - '0').ToList();
        var total = anchos.Sum() + 20;                                             // con los 10 módulos en blanco de cada lado
        // Cada barra ocupa un número entero de puntos de la impresora: así todas salen parejas.
        var puntos = (int)Math.Floor(w / 25.4f * g.DpiX / total + 0.001f);
        if (puntos < 1) { avisos?.Add($"«{t}» no cabe en el código de barras: agrándelo, acorte su contenido o use un QR."); return; }
        var m = puntos * 25.4f / g.DpiX;
        if (m < 0.16f) avisos?.Add($"El código de barras queda muy fino ({m:0.00} mm por barra): puede no leerse. Agrándelo o use un QR.");
        var x = (w - total * m) / 2 + 10 * m;
        for (var i = 0; i < anchos.Count; i++) { if (i % 2 == 0) g.FillRectangle(Brushes.Black, x, 0, anchos[i] * m, h); x += anchos[i] * m; }
    }

    /* ===== Revisión de lo que manda el diseñador: corrige valores fuera de rango; devuelve el error si no se puede usar ===== */
    public static readonly string[] Tipos = ["texto", "qr", "barras", "logo", "linea", "rect"];
    public static string? Revisar(PlantillaEtiqueta p, bool conNombre)
    {
        p.Nombre = (p.Nombre ?? "").Trim(); p.Descripcion = string.IsNullOrWhiteSpace(p.Descripcion) ? null : p.Descripcion.Trim();
        if (conNombre && p.Nombre.Length == 0) return "Póngale nombre a la plantilla.";
        if (p.Nombre.Length > 120) return "El nombre admite hasta 120 letras.";
        if (p.Descripcion?.Length > 300) return "La descripción admite hasta 300 letras.";
        if (!float.IsFinite(p.AnchoMm) || !float.IsFinite(p.AltoMm) || p.AnchoMm is < 8 or > 200 || p.AltoMm is < 5 or > 110) return "El tamaño de la etiqueta debe estar entre 8 × 5 y 200 × 110 mm.";
        if (p.AltoMm > p.AnchoMm) return "El lado largo de la etiqueta va horizontal: el ancho no puede ser menor que el alto. Para texto vertical, gire el elemento.";
        p.Elementos ??= [];
        if (p.Elementos.Count > 60) return "Como máximo 60 elementos por plantilla.";
        if (conNombre && p.Elementos.Count == 0 && !p.Marco) return "La plantilla está vacía: agregue al menos un elemento.";
        static float R(float v, float a, float b) => float.IsFinite(v) ? Math.Clamp(v, a, b) : a;
        foreach (var e in p.Elementos)
        {
            if (e == null || !Tipos.Contains(e.Tipo)) return "La plantilla tiene un elemento desconocido.";
            if (e.Texto?.Length > 500) return "Un texto admite hasta 500 letras.";
            var min = e.Tipo == "linea" ? 0f : 0.5f;
            e.W = R(e.W, min, 200); e.H = R(e.H, min, 200); e.X = R(e.X, -200, 200); e.Y = R(e.Y, -200, 200);
            e.Pt = R(e.Pt, 2, 150); e.PtMin = Math.Min(R(e.PtMin, 2, 150), e.Pt); e.Lineas = Math.Clamp(e.Lineas, 1, 12);
            e.Grosor = R(e.Grosor, 0.1f, 5); if (e.Rotacion is not (90 or 270)) e.Rotacion = 0;
            if (e.Alinear is not ("centro" or "der")) e.Alinear = "izq";
        }
        return null;
    }
}
