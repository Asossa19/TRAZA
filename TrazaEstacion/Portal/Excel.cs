// TRAZA Estación · Excel de respaldo de cada prueba (en la carpeta de la ronda, junto al JSON que se envía).
// Xlsx: escritor mínimo de .xlsx sin librerías externas (copia del de GestorCT\Estacion\GestorCT.cs).
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;

namespace TrazaEstacion.Portal;

public static class ExcelPresion
{
    static readonly CultureInfo CI = CultureInfo.InvariantCulture;
    static object? V(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v)
        ? v.ValueKind switch { JsonValueKind.Number => v.GetDouble(), JsonValueKind.String => v.GetString(), JsonValueKind.True => "sí", JsonValueKind.False => "no", _ => null } : null;

    /* Hojas «Prueba» (datos) y «Puntos» (con el cálculo local; el oficial lo hace Gestor CP). */
    public static void Escribir(string ruta, EntradaRegistro e, byte[] json)
    {
        using var doc = JsonDocument.Parse(json); var r = doc.RootElement;
        var cfg = r.GetProperty("config");
        double? mn = V(cfg, "rango_min") as double?, mx = V(cfg, "rango_max") as double?;
        var datos = new List<object?[]>
        {
            new object?[] { "Prueba de presión", e.Simulada ? "SIMULADA" : "" },
            new object?[] { "Id", e.Id }, new object?[] { "Huella SHA-256", e.Hash }, new object?[] { "Estado en esta PC", e.Estado },
            new object?[] { "Tag", e.Tag }, new object?[] { "ID del tag", e.Tid }, new object?[] { "Central", e.Central }, new object?[] { "Descripción", e.Descripcion },
            new object?[] { "Ronda", e.FueraRonda ? "Fuera de ronda: " + e.MotivoFueraRonda : e.Ronda ?? "—" },
            new object?[] { "Sensor", e.Sensor }, new object?[] { "Tipo", e.Tipo }, new object?[] { "Fase", e.Fase },
            new object?[] { "Rango (bar)", mn == null ? "—" : $"{mn} a {mx}" }, new object?[] { "Tolerancia (% del alcance)", V(cfg, "tolerancia_pct") },
            new object?[] { "Captura", e.Captura == "754" ? "Leída del 754" : "A mano" }, new object?[] { "Tarea en el 754", V(cfg, "tarea_754") },
            new object?[] { "Inicio", V(r, "inicio") }, new object?[] { "Técnico", e.TecnicoNombre }, new object?[] { "Estación", V(r, "estacion") },
            new object?[] { "Resultado (cálculo local)", e.Resultado }, new object?[] { "Observaciones de la ficha", V(r.GetProperty("ficha"), "observaciones") },
            new object?[] { "Notas al enviar", V(r, "notas") },
        };
        var hojas = new List<(string, IEnumerable<object?[]>, bool)> { ("Prueba", datos, false) };
        if (e.Tipo == "transmisor" && mn != null && mx != null && mx > mn)
        {
            var filas = new List<object?[]> { new object?[] { "N.º", "Sentido", "% nominal", "Presión aplicada (bar)", "Salida esperada (mA)", "Salida medida (mA)", "Error (% alcance)", "Error (bar)" } };
            foreach (var p in r.GetProperty("puntos").EnumerateArray())
            {
                var pr = V(p, "presion") as double?; var sa = V(p, "salida") as double?;
                double? esp = pr == null ? null : 4 + 16 * (pr.Value - mn.Value) / (mx.Value - mn.Value);
                double? err = esp == null || sa == null ? null : (sa.Value - esp.Value) / 16 * 100;
                filas.Add([V(p, "n"), V(p, "sentido"), V(p, "nominal_pct"), pr, esp is double a ? Math.Round(a, 4) : null, sa, err is double b ? Math.Round(b, 4) : null, err is double c ? Math.Round(c / 100 * (mx.Value - mn.Value), 5) : null]);
            }
            hojas.Add(("Puntos", filas, true));
        }
        else if (r.TryGetProperty("presostato", out var ps) && ps.ValueKind == JsonValueKind.Object)
            hojas.Add(("Presostato", new List<object?[]> { new object?[] { "Disparo (bar)", "Reposición (bar)" }, new object?[] { V(ps, "disparo"), V(ps, "reposicion") } }, true));
        Xlsx.Escribir(ruta, hojas);
    }
}

/* Escritor mínimo de .xlsx (Office Open XML) sin librerías externas: celdas numéricas o de texto en línea. */
public static class Xlsx
{
    static string Col(int i) { var s = ""; for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s; return s; }
    public static void Escribir(string ruta, IEnumerable<(string Hoja, IEnumerable<object?[]> Filas, bool Encabezado)> hojas)
    {
        var lista = hojas.ToList();
        var tmp = ruta + ".tmp";
        using (var fs = File.Create(tmp))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            void E(string n, string xml) { using var w = new StreamWriter(zip.CreateEntry(n, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)); w.Write(xml); }
            const string X = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
            E("[Content_Types].xml", X + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>"
                + string.Concat(lista.Select((_, i) => $"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>")) + "</Types>");
            E("_rels/.rels", X + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            E("xl/workbook.xml", X + "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>"
                + string.Concat(lista.Select((h, i) => $"<sheet name=\"{SecurityElement.Escape(h.Hoja)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            E("xl/_rels/workbook.xml.rels", X + "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + string.Concat(lista.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))
                + $"<Relationship Id=\"rId{lista.Count + 1}\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/></Relationships>");
            E("xl/styles.xml", X + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>"
                + "<fills count=\"2\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill></fills><borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>"
                + "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"2\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/></cellXfs></styleSheet>");
            for (var i = 0; i < lista.Count; i++)
            {
                using var w = new StreamWriter(zip.CreateEntry($"xl/worksheets/sheet{i + 1}.xml", CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                w.Write(X + "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
                var r = 0;
                foreach (var fila in lista[i].Filas)
                {
                    r++; var negrita = (lista[i].Encabezado && r == 1) || (!lista[i].Encabezado && r == 1);
                    w.Write($"<row r=\"{r}\">");
                    for (var c = 0; c < fila.Length; c++)
                    {
                        var v = fila[c]; if (v == null) continue;
                        var refC = Col(c) + r; var st = negrita || (!lista[i].Encabezado && c == 0) ? " s=\"1\"" : "";
                        switch (v)
                        {
                            case double d when double.IsFinite(d): w.Write($"<c r=\"{refC}\"{st}><v>{d.ToString("R", CultureInfo.InvariantCulture)}</v></c>"); break;
                            case int or long or float or decimal: w.Write($"<c r=\"{refC}\"{st}><v>{Convert.ToString(v, CultureInfo.InvariantCulture)}</v></c>"); break;
                            case double: break;
                            default: w.Write($"<c r=\"{refC}\"{st} t=\"inlineStr\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(Convert.ToString(v, CultureInfo.InvariantCulture))}</t></is></c>"); break;
                        }
                    }
                    w.Write("</row>");
                }
                w.Write("</sheetData></worksheet>");
            }
        }
        File.Move(tmp, ruta, true);
    }
}
