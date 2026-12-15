// Gestor CT · Excel de una prueba de sensor (común a la Estación y al portal TRAZA: un solo formato).
// Se arma desde el JSON de la prueba (el mismo que la Estación envía al servidor; en el portal, el de la revisión vigente).
// Hojas: «Informe» (logo, tag, resultado, clase del sensor y alcanzada, sensor, prueba, patrón, ficha con fotos, observaciones,
// revisión y firma), «Puntos» (con formato y colores), «Muestras» (con error y tolerancia) y «Gráficas» (gráficas nativas de Excel).
// Escritor propio de Office Open XML, sin librerías externas.
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json;

// partial (15-12-2026): TRAZA agrega el Excel de las pruebas de presión (Traza\Presion\InformeExcelPresion.cs) con el mismo escritor.
public static partial class InformeExcel
{
    /* Datos que no vienen en el JSON de la prueba (los pone quien lo genera). */
    public sealed class Extra
    {
        public string? Tag, Tid, Central, Descripcion, Tecnico, Ronda, Estado, Revisor, Revisada, ObservacionesIngeniero, Hash;
        public int Rev;
        public byte[]? Logo;   // PNG del logo de Coopelesca
    }

    static readonly CultureInfo CI = CultureInfo.InvariantCulture;
    static readonly Dictionary<string, (double a, double b)> Tol = new()
    { ["AA"] = (0.10, 0.0017), ["A"] = (0.15, 0.002), ["B"] = (0.30, 0.005), ["C"] = (0.60, 0.01), ["Estándar"] = (1.0, 0.015) };
    static readonly string[] Orden = ["AA", "A", "B", "C", "Estándar"];
    static double? TolDe(string? clase, double t) => clase != null && Tol.TryGetValue(clase == "NA" ? "C" : clase, out var k) ? k.a + k.b * Math.Abs(t) : null;

    // Estilos (índices de cellXfs en Estilos())
    const int sNormal = 0, sNegrita = 1, sTitulo = 2, sSub = 3, sEtiqueta = 4, sValor = 5, sCab = 6, sTxt = 7, sN3 = 8, sN1 = 9,
        sCumple = 10, sNoCumple = 11, sSeccion = 12, sResOk = 13, sResErr = 14, sEntero = 15, sN4 = 16, sNota = 17, sTxtC = 18, sValorB = 19, sN3s = 20, sResNeutro = 21;

    record Celda(object? V, int S);
    sealed class Hoja
    {
        public string Nombre = "";
        public List<(int Fila, Celda?[] Celdas, double? Alto)> Filas = new();
        public List<double> Anchos = new();
        public List<string> Uniones = new();
        public int? CongelarFila;
        public bool Horizontal;
        public List<(byte[] Datos, string Ext, int Col, int Fila, int AnchoPx, int AltoPx)> Imagenes = new();
        public List<(string Xml, int Col, int Fila, int Col2, int Fila2)> Graficas = new();
        public void Fila(int f, params Celda?[] c) => Filas.Add((f, c, null));
        public void FilaAlta(int f, double? alto, params Celda?[] c) => Filas.Add((f, c, alto));
    }
    static Celda C(object? v, int s = sNormal) => new(v, s);

    public static byte[] Generar(byte[] json, Extra x)
    {
        using var doc = JsonDocument.Parse(json); var r = doc.RootElement;
        static JsonElement O(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) ? v : default;
        static string? T(JsonElement o, string p) { var v = O(o, p); return v.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : v.ToString(); }
        static double? D(JsonElement o, string p) { var v = O(o, p); return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.TryParse(v.ValueKind == JsonValueKind.String ? v.GetString() : null, NumberStyles.Float, CI, out var d) ? d : null; }
        static bool? B(JsonElement o, string p) { var v = O(o, p); return v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Number => v.GetDouble() != 0, _ => null }; }
        static string Fecha(string? iso) => DateTimeOffset.TryParse(iso, CI, DateTimeStyles.None, out var d) ? d.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : iso ?? "—";

        var s = O(r, "sensor"); var eq = O(r, "equipo"); var fi = O(r, "ficha");
        var clase = T(r, "clase_objetivo"); var claseEval = clase == "NA" ? "C" : clase;
        var puntos = O(r, "puntos").ValueKind == JsonValueKind.Array ? O(r, "puntos").EnumerateArray().ToList() : new();
        var muestras = O(r, "muestras").ValueKind == JsonValueKind.Array ? O(r, "muestras").EnumerateArray().ToList() : new();
        var resultado = T(r, "resultado");
        string ResTxt(string? v) => v switch { "cumple" => "CUMPLE", "no_cumple" => "NO CUMPLE", "sin_veredicto" => "SIN VEREDICTO", null => "—", _ => v.ToUpperInvariant() };
        // Clase alcanzada: la peor de los puntos (como en el informe).
        string? alcanzada = null;
        foreach (var p in puntos)
        {
            var e = D(p, "error"); var t = D(p, "t_ref") ?? D(p, "consigna"); if (e == null || t == null) continue;
            var i = Array.FindIndex(Orden, c => Math.Abs(e.Value) <= TolDe(c, t.Value));
            var cls = i < 0 ? "Fuera de clase" : Orden[i];
            if (alcanzada == null || Rango(cls) > Rango(alcanzada)) alcanzada = cls;
        }
        static int Rango(string c) => c == "Fuera de clase" ? 99 : Array.IndexOf(Orden, c);
        var errs = puntos.Select(p => D(p, "error")).OfType<double>().ToList();
        var us = puntos.Select(p => D(p, "u_exp")).OfType<double>().ToList();
        var sentidos = puntos.Select(p => (n: D(p, "n"), e: D(p, "error"), sen: T(p, "sentido"), c: D(p, "consigna"))).ToList();
        double? hist = null;
        foreach (var g in sentidos.Where(z => z.c != null && z.e != null).GroupBy(z => z.c))
            if (g.Any(z => z.sen == "sube") && g.Any(z => z.sen == "baja")) { var h = Math.Abs(g.First(z => z.sen == "sube").e!.Value - g.First(z => z.sen == "baja").e!.Value); hist = Math.Max(hist ?? 0, h); }
        var tag = x.Tag ?? "Prueba libre (sin tag)";
        var nombreSensor = $"{T(s, "fabricante")} {T(s, "modelo")}".Trim(); if (nombreSensor.Length == 0) nombreSensor = "Sin marca ni modelo";
        var serie = SinRelleno(T(s, "serie")) ?? "sin serie";
        var tipo = T(r, "tipo") switch { "multipunto" => "Multipunto", "punto_unico" => "Punto único", "histeresis" => "Histéresis", var o => o ?? "—" }
            + (T(r, "momento") switch { "as_found" => " · As-found", "as_left" => " · As-left", _ => "" });
        var id = T(r, "id") ?? "";

        // ================= Hoja «Informe» =================
        var inf = new Hoja { Nombre = "Informe" };
        inf.Anchos.AddRange([24, 40, 3, 24, 34, 3, 44]);
        int f = 1;
        if (x.Logo != null) inf.Imagenes.Add((x.Logo, "png", 0, 0, 170, 38));
        inf.FilaAlta(f, 22, null, null, null, C("Informe de verificación por comparación", sTitulo)); inf.Uniones.Add("D1:G1"); f++;
        inf.Fila(f, null, null, null, C("Generación · Unidad de Automatización · Gestor de Verificaciones de Temperatura", sSub)); inf.Uniones.Add("D2:G2"); f++;
        inf.Fila(f, null, null, null, C($"Prueba {id[..Math.Min(8, id.Length)].ToUpperInvariant()}{(x.Rev > 0 ? $" · Revisión {x.Rev}" : "")} · {Fecha(T(r, "inicio"))}", sSub)); inf.Uniones.Add("D3:G3"); f++;
        if (B(r, "simulada") == true) { f++; inf.Fila(f, C("PRUEBA SIMULADA (simulador del pozo): sin validez metrológica.", sResErr)); inf.Uniones.Add($"A{f}:E{f}"); }
        f += 2;
        var filaFotos = f; Seccion(inf, ref f, "1. Instrumento verificado");
        var resEstilo = resultado == "cumple" ? sResOk : resultado == "no_cumple" ? sResErr : sResNeutro;
        inf.FilaAlta(f, 20, C("Tag", sEtiqueta), C(tag, sValorB), null, C("Resultado", sEtiqueta), C(ResTxt(resultado), resEstilo)); f++;
        Par(inf, ref f, ("Descripción", x.Descripcion), ("Clase del sensor", clase));
        Par(inf, ref f, ("Central", x.Central), ("Clasificación alcanzada", alcanzada));
        Par(inf, ref f, ("Ronda", B(r, "fuera_ronda") == true ? "Fuera de ronda" + (T(r, "motivo_fuera_ronda") is { } mfr ? " · " + mfr : "") : x.Ronda), ("ID del tag", x.Tid));
        f++;
        Seccion(inf, ref f, "2. Sensor y prueba");
        var izq = new List<(string, object?)> { ("Sensor", nombreSensor), ("Serie", serie), ("Elemento", $"{T(s, "elemento") ?? T(s, "tipo")}{(T(s, "hilos") is { } hi ? $" · {hi} hilos" : "")}"),
            ("R0 (Ω)", D(s, "r0")), ("R de cable (Ω)", D(s, "r_cable_ohm")), ("Diámetro de vaina (mm)", T(s, "diametro_vaina_mm") ?? T(s, "diametro_mm")),
            ("Longitud (pulg)", T(s, "longitud_pulg")), ("Inserción (pulg)", T(s, "insercion_pulg")) };
        var der = new List<(string, object?)> { ("Tipo de prueba", tipo), ("Puntos", puntos.Count), ("Inicio", Fecha(T(r, "inicio"))), ("Fin", Fecha(T(r, "fin"))),
            ("Terminación", T(r, "terminacion")), ("Técnico", x.Tecnico), ("Estación", $"{T(r, "estacion")}{(T(r, "version_estacion") is { } ve ? " · v" + ve : "")}"), ("Id de la prueba", id.Length > 8 ? id[..8].ToUpperInvariant() : id) };
        Pares(inf, ref f, izq, der);
        f++;
        Seccion(inf, ref f, "3. Patrón y resultados");
        var izq2 = new List<(string, object?)> { ("Pozo (patrón)", $"{T(eq, "fabricante")} {T(eq, "modelo")}".Trim() + (T(eq, "serie") is { } es ? " · serie " + es : "")),
            ("Referencia CH1", T(eq, "sonda_ref")), ("U referencia (k = 2)", D(eq, "incert_ref_k2_c") is { } ur ? $"±{ur.ToString("0.000", CI)} °C" : null), ("Conversión CH2", T(eq, "conversion_ch2")) };
        var der2 = new List<(string, object?)> { ("Error máximo |e| (°C)", errs.Count > 0 ? Math.Round(errs.Max(Math.Abs), 3) : null), ("Error medio (°C)", errs.Count > 0 ? Math.Round(errs.Average(), 3) : null),
            ("U expandida máx. (°C)", us.Count > 0 ? Math.Round(us.Max(), 3) : null), ("Histéresis (°C)", hist is { } hh ? Math.Round(hh, 3) : "—") };
        Pares(inf, ref f, izq2, der2, numerico: true);
        f++;
        Seccion(inf, ref f, "4. Ficha del sensor (antes de la prueba)");
        if (O(fi, "revision").ValueKind == JsonValueKind.Object)
            foreach (var it in O(fi, "revision").EnumerateObject())
            {
                var (txt, st) = it.Value.GetString() switch { "bien" => ("Bien", sCumple), "danado" => ("Con daño", sNoCumple), "na" => ("No aplica", sTxtC), var o => (o ?? "—", sTxtC) };
                inf.Fila(f, C(it.Name switch { "vaina" => "Vaina / funda", "cabezal" => "Cabezal y borneras", "cable" => "Cable y conexión", var o => o }, sEtiqueta), C(txt, st)); f++;
            }
        var conf = string.Join(" · ", new[] { B(fi, "serie_confirmada") == true ? "Serie verificada en el sensor físico" : null, B(fi, "dimensiones_confirmadas") == true ? "Dimensiones confirmadas" : null,
            B(fi, "sensor_cambiado") switch { true => "Sensor cambiado en esta visita", false => "Mismo sensor que tenía el tag", _ => null }, T(fi, "preparada") is { } pr ? "Ficha del " + Fecha(pr) : null }.Where(z => z != null));
        if (conf.Length > 0) { inf.Fila(f, C("Confirmaciones", sEtiqueta), C(conf, sValor)); inf.Uniones.Add($"B{f}:E{f}"); f++; }
        inf.FilaAlta(f, Alto(T(fi, "observaciones")), C("Observaciones del sensor", sEtiqueta), C(T(fi, "observaciones") ?? "Sin observaciones.", sValor)); inf.Uniones.Add($"B{f}:E{f}"); f++;
        f++;
        Seccion(inf, ref f, "5. Observaciones y revisión");
        inf.FilaAlta(f, Alto(T(r, "notas")), C("Observaciones del técnico", sEtiqueta), C(T(r, "notas") ?? "Sin observaciones.", sValor)); inf.Uniones.Add($"B{f}:E{f}"); f++;
        var rev = x.Estado switch
        {
            "aprobada" or "rechazada" => $"{(x.Estado == "aprobada" ? "Aprobada" : "Rechazada")} por {x.Revisor ?? "—"} el {Fecha(x.Revisada)}." + (string.IsNullOrWhiteSpace(x.ObservacionesIngeniero) ? "" : " " + x.ObservacionesIngeniero),
            "simulada" => "Prueba simulada: sin revisión del ingeniero.", null => null, _ => "Pendiente de revisión por el ingeniero."
        };
        if (rev != null) { inf.FilaAlta(f, Alto(rev), C("Revisión del ingeniero", sEtiqueta), C(rev, sValor)); inf.Uniones.Add($"B{f}:E{f}"); f++; }
        if (O(eq, "avisos_ref").ValueKind == JsonValueKind.Array && O(eq, "avisos_ref").GetArrayLength() > 0)
        {
            var av = string.Join(" ", O(eq, "avisos_ref").EnumerateArray().Select(z => z.GetString()));
            inf.FilaAlta(f, Alto(av), C("Nota sobre la referencia", sEtiqueta), C(av, sNota)); inf.Uniones.Add($"B{f}:E{f}"); f++;
        }
        f += 3;
        inf.Fila(f, C("Firma del técnico que realizó la prueba", sNegrita)); f++;
        inf.Fila(f, C(x.Tecnico ?? "Nombre: ____________________________", sValor), null, null, C("Fecha: " + Fecha(T(r, "fin") ?? T(r, "inicio")), sSub)); f += 2;
        inf.Fila(f, C("Error = media de (sensor − referencia) en la ventana de registro de cada punto. Tolerancias IEC 60751 (clase Estándar: ±(1,0 + 0,015·|t|) °C); incertidumbre expandida con k = 2 (GUM, JCGM 100)."
            + $" Id de la prueba: {id}." + (x.Hash != null ? $" Huella SHA-256 de los datos: {x.Hash}." : ""), sNota)); inf.Uniones.Add($"A{f}:E{f}"); inf.Filas[^1] = (f, inf.Filas[^1].Celdas, 30);
        // Fotos del sensor, a la derecha (columna G), una debajo de otra.
        int filaFoto = filaFotos + 1;
        if (O(fi, "fotos").ValueKind == JsonValueKind.Array)
            foreach (var fo in O(fi, "fotos").EnumerateArray())
            {
                if (T(fo, "datos") is not { } b64) continue;
                byte[] img; try { img = Convert.FromBase64String(b64); } catch { continue; }
                var ext = (T(fo, "mime") ?? "").Contains("png") ? "png" : "jpeg";
                var (w, h) = Tamano(img); if (w <= 0 || h <= 0) { w = 4; h = 3; }
                var esc = Math.Min(300.0 / w, 230.0 / h);
                inf.Imagenes.Add((img, ext, 6, filaFoto - 1, (int)(w * esc), (int)(h * esc)));
                filaFoto += (int)Math.Ceiling(h * esc / 20.0) + 1;
            }
        if (filaFoto > filaFotos + 1) { var k = inf.Filas.FindIndex(z => z.Fila == filaFotos); var cs = inf.Filas[k].Celdas.ToList(); while (cs.Count < 6) cs.Add(null); cs.Add(C("Fotos del sensor", sSeccion)); inf.Filas[k] = (filaFotos, cs.ToArray(), inf.Filas[k].Alto); }

        // ================= Hoja «Puntos» =================
        var hp = new Hoja { Nombre = "Puntos", CongelarFila = 3, Horizontal = true };
        hp.Anchos.AddRange([6, 9, 13, 13, 14, 12, 12, 12, 14, 13, 9, 19, 19]);
        hp.Fila(1, C($"Resultados por punto · {tag}", sTitulo)); hp.Uniones.Add("A1:H1");
        hp.FilaAlta(3, 30, C("#", sCab), C("Sentido", sCab), C("Consigna (°C)", sCab), C("T ref (°C)", sCab), C("T sensor (°C)", sCab), C("R (Ω)", sCab), C("Error (°C)", sCab),
            C("U k=2 (°C)", sCab), C("Tolerancia (°C)", sCab), C("Resultado", sCab), C("Muestras", sCab), C("Inicio registro", sCab), C("Fin registro", sCab));
        int fp = 4;
        foreach (var p in puntos)
        {
            var cumple = B(p, "cumple");
            hp.Fila(fp++, C(D(p, "n"), sEntero), C(T(p, "sentido") == "baja" ? "↓ baja" : "↑ sube", sTxtC), C(D(p, "consigna"), sN1), C(D(p, "t_ref"), sN3), C(D(p, "t_sen"), sN3),
                C(D(p, "r_sen"), sN3), C(D(p, "error"), sN3s), C(D(p, "u_exp"), sN3), C(D(p, "tolerancia"), sN3),
                C(cumple switch { true => "Cumple", false => "No cumple", _ => "—" }, cumple switch { true => sCumple, false => sNoCumple, _ => sTxtC }),
                C(D(p, "n_muestras"), sEntero), C(Fecha(T(p, "estable") ?? T(p, "inicio")), sTxtC), C(Fecha(T(p, "fin")), sTxtC));
        }
        hp.Fila(fp + 1, C($"Clase del sensor: {clase ?? "—"} · Clasificación alcanzada: {alcanzada ?? "—"} · Resultado: {ResTxt(resultado)}", sNegrita)); hp.Uniones.Add($"A{fp + 1}:J{fp + 1}");

        // ================= Hoja «Muestras» =================
        var hm = new Hoja { Nombre = "Muestras", CongelarFila = 3, Horizontal = true };
        hm.Anchos.AddRange([9, 9, 20, 12, 13, 10, 10, 12, 13, 12, 12, 12, 12]);
        hm.Fila(1, C($"Muestras de la prueba · {tag} · cada {(muestras.Count > 1 && D(muestras[1], "t") is { } t1 && D(muestras[0], "t") is { } t0 ? (t1 - t0).ToString("0.#", CI) : "?")} s", sTitulo)); hm.Uniones.Add("A1:I1");
        hm.FilaAlta(3, 30, C("t (s)", sCab), C("t (min)", sCab), C("Hora", sCab), C("Bloque (°C)", sCab), C("Consigna (°C)", sCab), C("Calor (%)", sCab), C("Estable equipo", sCab),
            C("T ref (°C)", sCab), C("T sensor (°C)", sCab), C("R (Ω)", sCab), C("Error (°C)", sCab), C("Tolerancia + (°C)", sCab), C("Tolerancia − (°C)", sCab));
        int fm = 4;
        foreach (var m in muestras)
        {
            var tr = D(m, "t_ref"); var ts = D(m, "t_sen"); var tl = tr is { } trv ? TolDe(claseEval, trv) : null;
            hm.Fila(fm++, C(D(m, "t"), sN1), C(D(m, "t") is { } tt ? tt / 60 : null, sN3), C(HoraLarga(T(m, "hora")), sTxtC), C(D(m, "bloque"), sN3), C(D(m, "consigna"), sN1),
                C(D(m, "calor"), sN1), C(B(m, "estable_eq") == true ? "Sí" : "No", sTxtC), C(tr, sN3), C(ts, sN3), C(D(m, "r_sen"), sN4),
                C(tr != null && ts != null ? Math.Round(ts.Value - tr.Value, 4) : null, sN3s), C(tl, sN3), C(tl is { } tln ? -tln : null, sN3));
        }
        int ultima = Math.Max(4, fm - 1);

        // ================= Hoja «Gráficas» (nativas de Excel, con los datos de «Muestras») =================
        var hg = new Hoja { Nombre = "Gráficas" };
        hg.Fila(1, C($"Gráficas · {tag}", sTitulo));
        hg.Fila(2, C("Eje horizontal: tiempo desde el inicio (min). Datos de la hoja «Muestras».", sSub));
        string Ref(string col) => $"'Muestras'!${col}$4:${col}${ultima}";
        if (muestras.Count > 1)
        {
            hg.Graficas.Add((Dispersion("Temperaturas durante la prueba", "t (min)", "°C", Ref("B"),
                [("Bloque", Ref("D"), "2563EB", false), ("Consigna", Ref("E"), "888888", true), ("Referencia (CH1)", Ref("H"), "7C3AED", false), ("Sensor (CH2)", Ref("I"), "DB2777", false)]), 0, 3, 12, 24));
            hg.Graficas.Add((Dispersion($"Error del sensor (CH2 − CH1) · tolerancia clase {clase ?? "—"}", "t (min)", "Error (°C)", Ref("B"),
                [("Error del sensor", Ref("K"), "DB2777", false), ("Tolerancia +", Ref("L"), "16834A", true), ("Tolerancia −", Ref("M"), "16834A", true)]), 0, 26, 12, 46));
        }
        return Paquete([inf, hp, hm, hg]);
    }

    /* ---------- utilidades de armado ---------- */
    static void Seccion(Hoja h, ref int f, string titulo) { h.FilaAlta(f, 20, C(titulo, sSeccion), C(null, sSeccion), C(null, sSeccion), C(null, sSeccion), C(null, sSeccion)); h.Uniones.Add($"A{f}:E{f}"); f++; }
    static void Par(Hoja h, ref int f, (string, object?) a, (string, object?) b) { h.Fila(f, C(a.Item1, sEtiqueta), C(a.Item2 ?? "—", sValor), null, C(b.Item1, sEtiqueta), C(b.Item2 ?? "—", sValor)); f++; }
    static void Pares(Hoja h, ref int f, List<(string, object?)> izq, List<(string, object?)> der, bool numerico = false)
    {
        for (var i = 0; i < Math.Max(izq.Count, der.Count); i++)
        {
            var a = i < izq.Count ? izq[i] : default; var b = i < der.Count ? der[i] : default;
            h.Fila(f, a.Item1 != null ? C(a.Item1, sEtiqueta) : null, a.Item1 != null ? C(a.Item2 ?? "—", a.Item2 is double ? sN3 : sValor) : null, null,
                b.Item1 != null ? C(b.Item1, sEtiqueta) : null, b.Item1 != null ? C(b.Item2 ?? "—", b.Item2 is double && numerico ? sN3 : sValor) : null);
            f++;
        }
    }
    static double? Alto(string? texto) => texto == null ? null : Math.Max(16, Math.Ceiling(texto.Length / 70.0) * 15);
    static string? HoraLarga(string? iso) => DateTimeOffset.TryParse(iso, CI, DateTimeStyles.None, out var d) ? d.ToLocalTime().ToString("dd/MM/yyyy HH:mm:ss") : iso;
    public static string? SinRelleno(string? s) => s is null || System.Text.RegularExpressions.Regex.IsMatch(s.Trim(), @"^(N\.?\s*/?\s*A\.?\d*|S/?N|-+|—|GEN-.*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? null : s.Trim();
    static (int w, int h) Tamano(byte[] b)
    {
        try
        {
            if (b.Length > 24 && b[0] == 0x89 && b[1] == 0x50) return ((b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19], (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23]);
            if (b.Length > 4 && b[0] == 0xFF && b[1] == 0xD8)
                for (var i = 2; i + 9 < b.Length;)
                {
                    if (b[i] != 0xFF) { i++; continue; }
                    var m = b[i + 1]; var len = (b[i + 2] << 8) | b[i + 3];
                    if (m is >= 0xC0 and <= 0xCF && m is not (0xC4 or 0xC8 or 0xCC)) return ((b[i + 7] << 8) | b[i + 8], (b[i + 5] << 8) | b[i + 6]);
                    i += 2 + len;
                }
        }
        catch { }
        return (0, 0);
    }

    /* ---------- gráfica de dispersión con líneas (c:scatterChart) ---------- */
    static string Dispersion(string titulo, string ejeX, string ejeY, string refX, (string Nombre, string RefY, string Color, bool Discontinua)[] series)
    {
        static string E(string s) => SecurityElement.Escape(s)!;
        static string Tit(string t, int sz = 1200) => $"<c:title><c:tx><c:rich><a:bodyPr/><a:p><a:pPr><a:defRPr sz=\"{sz}\" b=\"1\"/></a:pPr><a:r><a:rPr lang=\"es-CR\" sz=\"{sz}\" b=\"1\"/><a:t>{E(t)}</a:t></a:r></a:p></c:rich></c:tx><c:overlay val=\"0\"/></c:title>";
        var ser = string.Concat(series.Select((z, i) =>
            $"<c:ser><c:idx val=\"{i}\"/><c:order val=\"{i}\"/><c:tx><c:v>{E(z.Nombre)}</c:v></c:tx>" +
            $"<c:spPr><a:ln w=\"{(z.Discontinua ? 15875 : 22225)}\"><a:solidFill><a:srgbClr val=\"{z.Color}\"/></a:solidFill>{(z.Discontinua ? "<a:prstDash val=\"dash\"/>" : "")}</a:ln></c:spPr>" +
            $"<c:marker><c:symbol val=\"none\"/></c:marker><c:xVal><c:numRef><c:f>{E(refX)}</c:f></c:numRef></c:xVal><c:yVal><c:numRef><c:f>{E(z.RefY)}</c:f></c:numRef></c:yVal><c:smooth val=\"0\"/></c:ser>"));
        string Eje(int id, int cruza, string pos, string tit, bool x) =>
            $"<c:valAx><c:axId val=\"{id}\"/><c:scaling><c:orientation val=\"minMax\"/></c:scaling><c:delete val=\"0\"/><c:axPos val=\"{pos}\"/>" +
            (x ? "" : "<c:majorGridlines><c:spPr><a:ln w=\"6350\"><a:solidFill><a:srgbClr val=\"E6E6E6\"/></a:solidFill></a:ln></c:spPr></c:majorGridlines>") +
            Tit(tit, 1000) + $"<c:numFmt formatCode=\"General\" sourceLinked=\"0\"/><c:majorTickMark val=\"out\"/><c:minorTickMark val=\"none\"/><c:tickLblPos val=\"low\"/>" +
            $"<c:crossAx val=\"{cruza}\"/><c:crosses val=\"autoZero\"/><c:crossBetween val=\"midCat\"/></c:valAx>";
        return "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<c:chartSpace xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
            $"<c:roundedCorners val=\"0\"/><c:chart>{Tit(titulo)}<c:autoTitleDeleted val=\"0\"/><c:plotArea><c:layout/><c:scatterChart><c:scatterStyle val=\"lineMarker\"/><c:varyColors val=\"0\"/>{ser}" +
            "<c:axId val=\"5001\"/><c:axId val=\"5002\"/></c:scatterChart>" + Eje(5001, 5002, "b", ejeX, true) + Eje(5002, 5001, "l", ejeY, false) +
            "</c:plotArea><c:legend><c:legendPos val=\"b\"/><c:overlay val=\"0\"/></c:legend><c:plotVisOnly val=\"1\"/></c:chart></c:chartSpace>";
    }

    /* ---------- paquete .xlsx ---------- */
    static string Col(int i) { var s = ""; for (i++; i > 0; i = (i - 1) / 26) s = (char)('A' + (i - 1) % 26) + s; return s; }
    const string X = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    const string NsR = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    const string NsPR = "http://schemas.openxmlformats.org/package/2006/relationships";

    static string Estilos() =>
        X + "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
        "<numFmts count=\"4\"><numFmt numFmtId=\"164\" formatCode=\"0.000\"/><numFmt numFmtId=\"165\" formatCode=\"0.0\"/><numFmt numFmtId=\"166\" formatCode=\"0.0000\"/><numFmt numFmtId=\"167\" formatCode=\"+0.000;-0.000;0.000\"/></numFmts>" +
        "<fonts count=\"11\">" +
        "<font><sz val=\"10\"/><name val=\"Calibri\"/></font>" +                                             // 0
        "<font><b/><sz val=\"10\"/><name val=\"Calibri\"/></font>" +                                         // 1
        "<font><b/><sz val=\"15\"/><color rgb=\"FF0B3B6F\"/><name val=\"Calibri\"/></font>" +               // 2 título
        "<font><sz val=\"9\"/><color rgb=\"FF5B6470\"/><name val=\"Calibri\"/></font>" +                     // 3 sub
        "<font><b/><sz val=\"10\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font>" +               // 4 cabecera
        "<font><b/><sz val=\"11\"/><color rgb=\"FF007F3D\"/><name val=\"Calibri\"/></font>" +               // 5 sección
        "<font><b/><sz val=\"13\"/><color rgb=\"FF16834A\"/><name val=\"Calibri\"/></font>" +               // 6 ok
        "<font><b/><sz val=\"13\"/><color rgb=\"FFC0322F\"/><name val=\"Calibri\"/></font>" +               // 7 err
        "<font><sz val=\"10\"/><color rgb=\"FF16834A\"/><name val=\"Calibri\"/></font>" +                    // 8
        "<font><sz val=\"10\"/><color rgb=\"FFC0322F\"/><name val=\"Calibri\"/></font>" +                    // 9
        "<font><i/><sz val=\"8.5\"/><color rgb=\"FF777777\"/><name val=\"Calibri\"/></font>" +              // 10 nota
        "</fonts>" +
        "<fills count=\"7\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill>" +
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF007F3D\"/><bgColor indexed=\"64\"/></patternFill></fill>" +  // 2 verde
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFE5F5EC\"/><bgColor indexed=\"64\"/></patternFill></fill>" +  // 3 verde claro
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFFCE9E8\"/><bgColor indexed=\"64\"/></patternFill></fill>" +  // 4 rojo claro
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF3F6F4\"/><bgColor indexed=\"64\"/></patternFill></fill>" +  // 5 gris etiqueta
        "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FFF2F2F2\"/><bgColor indexed=\"64\"/></patternFill></fill>" +  // 6 neutro
        "</fills>" +
        "<borders count=\"3\"><border><left/><right/><top/><bottom/><diagonal/></border>" +
        "<border><left style=\"thin\"><color rgb=\"FFD0D7D3\"/></left><right style=\"thin\"><color rgb=\"FFD0D7D3\"/></right><top style=\"thin\"><color rgb=\"FFD0D7D3\"/></top><bottom style=\"thin\"><color rgb=\"FFD0D7D3\"/></bottom><diagonal/></border>" +
        "<border><left/><right/><top/><bottom style=\"medium\"><color rgb=\"FF005CAA\"/></bottom><diagonal/></border></borders>" +
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs><cellXfs count=\"22\">" +
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +                                                                                         // 0 normal
        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +                                                                         // 1 negrita
        "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment vertical=\"center\"/></xf>" +              // 2 título
        "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" +                                                                         // 3 sub
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"5\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" + // 4 etiqueta
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" +  // 5 valor
        "<xf numFmtId=\"0\" fontId=\"4\" fillId=\"2\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\" wrapText=\"1\"/></xf>" + // 6 cabecera
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\"/>" +                                                                       // 7 texto tabla
        "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\"/>" +                                             // 8 0.000
        "<xf numFmtId=\"165\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\"/>" +                                             // 9 0.0
        "<xf numFmtId=\"0\" fontId=\"8\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\"/></xf>" + // 10 cumple
        "<xf numFmtId=\"0\" fontId=\"9\" fillId=\"4\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\"/></xf>" + // 11 no cumple
        "<xf numFmtId=\"0\" fontId=\"5\" fillId=\"0\" borderId=\"2\" xfId=\"0\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"bottom\"/></xf>" + // 12 sección
        "<xf numFmtId=\"0\" fontId=\"6\" fillId=\"3\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" + // 13 res ok
        "<xf numFmtId=\"0\" fontId=\"7\" fillId=\"4\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" + // 14 res err
        "<xf numFmtId=\"1\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\"/></xf>" + // 15 entero
        "<xf numFmtId=\"166\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyBorder=\"1\"/>" +                                             // 16 0.0000
        "<xf numFmtId=\"0\" fontId=\"10\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" + // 17 nota
        "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\"/></xf>" +          // 18 texto centrado
        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment vertical=\"top\" wrapText=\"1\"/></xf>" + // 19 valor negrita
        "<xf numFmtId=\"167\" fontId=\"1\" fillId=\"0\" borderId=\"1\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyBorder=\"1\"/>" +                            // 20 +0.000 negrita
        "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"6\" borderId=\"1\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\"><alignment horizontal=\"center\" vertical=\"center\"/></xf>" + // 21 res neutro
        "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";

    static byte[] Paquete(List<Hoja> hojas)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            void E(string n, string xml) { using var w = new StreamWriter(zip.CreateEntry(n, CompressionLevel.Optimal).Open(), new UTF8Encoding(false)); w.Write(xml); }
            void Bin(string n, byte[] b) { using var st = zip.CreateEntry(n, CompressionLevel.NoCompression).Open(); st.Write(b, 0, b.Length); }
            var ct = new StringBuilder(X + "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/><Default Extension=\"png\" ContentType=\"image/png\"/><Default Extension=\"jpeg\" ContentType=\"image/jpeg\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            int nImg = 0, nChart = 0, nDraw = 0;
            for (var i = 0; i < hojas.Count; i++)
            {
                var h = hojas[i];
                ct.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
                var dibujo = h.Imagenes.Count + h.Graficas.Count > 0;
                // --- hoja ---
                var sb = new StringBuilder(X + $"<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"{NsR}\">");
                sb.Append("<sheetPr><pageSetUpPr fitToPage=\"1\"/></sheetPr>");
                sb.Append("<sheetViews><sheetView workbookViewId=\"0\"" + (i == 0 ? " tabSelected=\"1\"" : "") + " showGridLines=\"0\">");
                if (h.CongelarFila is int cf) sb.Append($"<pane ySplit=\"{cf}\" topLeftCell=\"A{cf + 1}\" activePane=\"bottomLeft\" state=\"frozen\"/>");
                sb.Append("</sheetView></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/>");
                if (h.Anchos.Count > 0) sb.Append("<cols>" + string.Concat(h.Anchos.Select((w, c) => $"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{w.ToString(CI)}\" customWidth=\"1\"/>")) + "</cols>");
                sb.Append("<sheetData>");
                foreach (var (fila, celdas, alto) in h.Filas.OrderBy(z => z.Fila))
                {
                    sb.Append($"<row r=\"{fila}\"" + (alto is double a ? $" ht=\"{a.ToString(CI)}\" customHeight=\"1\"" : "") + ">");
                    for (var c = 0; c < celdas.Length; c++)
                    {
                        var ce = celdas[c]; if (ce == null) continue;
                        var rc = Col(c) + fila; var st = ce.S != 0 ? $" s=\"{ce.S}\"" : "";
                        switch (ce.V)
                        {
                            case null: sb.Append($"<c r=\"{rc}\"{st}/>"); break;
                            case double d when double.IsFinite(d): sb.Append($"<c r=\"{rc}\"{st}><v>{d.ToString("R", CI)}</v></c>"); break;
                            case double: sb.Append($"<c r=\"{rc}\"{st}/>"); break;
                            case int or long or float or decimal: sb.Append($"<c r=\"{rc}\"{st}><v>{Convert.ToString(ce.V, CI)}</v></c>"); break;
                            default: sb.Append($"<c r=\"{rc}\"{st} t=\"inlineStr\"><is><t xml:space=\"preserve\">{SecurityElement.Escape(Convert.ToString(ce.V, CI))}</t></is></c>"); break;
                        }
                    }
                    sb.Append("</row>");
                }
                sb.Append("</sheetData>");
                if (h.Uniones.Count > 0) sb.Append($"<mergeCells count=\"{h.Uniones.Count}\">" + string.Concat(h.Uniones.Select(u => $"<mergeCell ref=\"{u}\"/>")) + "</mergeCells>");
                sb.Append("<pageMargins left=\"0.5\" right=\"0.5\" top=\"0.6\" bottom=\"0.6\" header=\"0.3\" footer=\"0.3\"/>");
                sb.Append($"<pageSetup paperSize=\"9\" orientation=\"{(h.Horizontal ? "landscape" : "portrait")}\" fitToWidth=\"1\" fitToHeight=\"0\"/>");
                if (dibujo) sb.Append("<drawing r:id=\"rId1\"/>");
                sb.Append("</worksheet>");
                E($"xl/worksheets/sheet{i + 1}.xml", sb.ToString());
                if (!dibujo) continue;
                // --- dibujo: imágenes y gráficas ---
                nDraw++;
                E($"xl/worksheets/_rels/sheet{i + 1}.xml.rels", X + $"<Relationships xmlns=\"{NsPR}\"><Relationship Id=\"rId1\" Type=\"{NsR}/drawing\" Target=\"../drawings/drawing{nDraw}.xml\"/></Relationships>");
                ct.Append($"<Override PartName=\"/xl/drawings/drawing{nDraw}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawing+xml\"/>");
                var dr = new StringBuilder(X + $"<xdr:wsDr xmlns:xdr=\"http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing\" xmlns:a=\"http://schemas.openxmlformats.org/drawingml/2006/main\" xmlns:r=\"{NsR}\" xmlns:c=\"http://schemas.openxmlformats.org/drawingml/2006/chart\">");
                var rels = new StringBuilder(X + $"<Relationships xmlns=\"{NsPR}\">");
                int rid = 0, idObj = 1;
                foreach (var im in h.Imagenes)
                {
                    nImg++; rid++; var nombre = $"image{nImg}.{im.Ext}";
                    Bin("xl/media/" + nombre, im.Datos);
                    rels.Append($"<Relationship Id=\"rId{rid}\" Type=\"{NsR}/image\" Target=\"../media/{nombre}\"/>");
                    dr.Append($"<xdr:oneCellAnchor><xdr:from><xdr:col>{im.Col}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{im.Fila}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>" +
                        $"<xdr:ext cx=\"{im.AnchoPx * 9525L}\" cy=\"{im.AltoPx * 9525L}\"/><xdr:pic><xdr:nvPicPr><xdr:cNvPr id=\"{++idObj}\" name=\"Imagen {idObj}\"/><xdr:cNvPicPr><a:picLocks noChangeAspect=\"1\"/></xdr:cNvPicPr></xdr:nvPicPr>" +
                        $"<xdr:blipFill><a:blip r:embed=\"rId{rid}\"/><a:stretch><a:fillRect/></a:stretch></xdr:blipFill><xdr:spPr><a:prstGeom prst=\"rect\"><a:avLst/></a:prstGeom></xdr:spPr></xdr:pic><xdr:clientData/></xdr:oneCellAnchor>");
                }
                foreach (var g in h.Graficas)
                {
                    nChart++; rid++;
                    E($"xl/charts/chart{nChart}.xml", g.Xml);
                    ct.Append($"<Override PartName=\"/xl/charts/chart{nChart}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.drawingml.chart+xml\"/>");
                    rels.Append($"<Relationship Id=\"rId{rid}\" Type=\"{NsR}/chart\" Target=\"../charts/chart{nChart}.xml\"/>");
                    dr.Append($"<xdr:twoCellAnchor><xdr:from><xdr:col>{g.Col}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{g.Fila}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>" +
                        $"<xdr:to><xdr:col>{g.Col2}</xdr:col><xdr:colOff>0</xdr:colOff><xdr:row>{g.Fila2}</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>" +
                        $"<xdr:graphicFrame macro=\"\"><xdr:nvGraphicFramePr><xdr:cNvPr id=\"{++idObj}\" name=\"Gráfica {idObj}\"/><xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>" +
                        "<xdr:xfrm><a:off x=\"0\" y=\"0\"/><a:ext cx=\"0\" cy=\"0\"/></xdr:xfrm><a:graphic><a:graphicData uri=\"http://schemas.openxmlformats.org/drawingml/2006/chart\">" +
                        $"<c:chart r:id=\"rId{rid}\"/></a:graphicData></a:graphic></xdr:graphicFrame><xdr:clientData/></xdr:twoCellAnchor>");
                }
                E($"xl/drawings/drawing{nDraw}.xml", dr.Append("</xdr:wsDr>").ToString());
                E($"xl/drawings/_rels/drawing{nDraw}.xml.rels", rels.Append("</Relationships>").ToString());
            }
            E("[Content_Types].xml", ct.Append("</Types>").ToString());
            E("_rels/.rels", X + $"<Relationships xmlns=\"{NsPR}\"><Relationship Id=\"rId1\" Type=\"{NsR}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
            E("xl/workbook.xml", X + $"<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"{NsR}\"><sheets>"
                + string.Concat(hojas.Select((h, i) => $"<sheet name=\"{SecurityElement.Escape(h.Nombre)}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>")) + "</sheets></workbook>");
            E("xl/_rels/workbook.xml.rels", X + $"<Relationships xmlns=\"{NsPR}\">"
                + string.Concat(hojas.Select((_, i) => $"<Relationship Id=\"rId{i + 1}\" Type=\"{NsR}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>"))
                + $"<Relationship Id=\"rId{hojas.Count + 1}\" Type=\"{NsR}/styles\" Target=\"styles.xml\"/></Relationships>");
            E("xl/styles.xml", Estilos());
        }
        return ms.ToArray();
    }
}
