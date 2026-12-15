// TRAZA · Excel de una prueba de presión (15-12-2026), con el mismo escritor y el mismo formato que el de temperatura
// (GestorCT\Comun\InformeExcel.cs). Se arma desde el detalle de la prueba en el Gestor CP (GET /cp/api/pruebas/{id}).
// Hojas: «Informe» (logo, tag, resultado, sensor, prueba, patrones, ficha con fotos, observaciones, revisión y firma),
// «Puntos» (transmisor) o «Presostato», y «Gráficas» (transmisor: error en cada punto y corriente contra presión, nativas de Excel).
using System.Globalization;
using System.Text.Json;

public static partial class InformeExcel
{
    public const string VersionPresion = "1";

    public static byte[] GenerarPresion(byte[] json, IReadOnlyList<(int N, string Mime, byte[] Datos)> fotos, byte[]? logo)
    {
        using var doc = JsonDocument.Parse(json); var r = doc.RootElement;
        static JsonElement O(JsonElement o, string p) => o.ValueKind == JsonValueKind.Object && o.TryGetProperty(p, out var v) ? v : default;
        static string? T(JsonElement o, string p) { var v = O(o, p); return v.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null ? null : v.ToString(); }
        static double? D(JsonElement o, string p) { var v = O(o, p); return v.ValueKind == JsonValueKind.Number ? v.GetDouble() : double.TryParse(v.ValueKind == JsonValueKind.String ? v.GetString() : null, NumberStyles.Float, CI, out var d) ? d : null; }
        static bool? B(JsonElement o, string p) { var v = O(o, p); return v.ValueKind switch { JsonValueKind.True => true, JsonValueKind.False => false, JsonValueKind.Number => v.GetDouble() != 0, _ => null }; }
        static string Fecha(string? iso) => DateTimeOffset.TryParse(iso, CI, DateTimeStyles.None, out var d) ? d.ToLocalTime().ToString("dd/MM/yyyy HH:mm") : iso ?? "—";
        static string? F(double? v, string fmt, string sufijo = "") => v is { } x ? x.ToString(fmt, CI) + sufijo : null;

        var p = O(r, "prueba"); var s = O(r, "sensor"); var cfg = O(r, "config"); var eq = O(r, "equipo"); var fi = O(r, "ficha"); var ps = O(r, "presostato");
        var transmisor = T(p, "tipo") == "transmisor";
        var puntos = O(r, "puntos").ValueKind == JsonValueKind.Array ? O(r, "puntos").EnumerateArray().ToList() : new();
        var resultado = T(p, "resultado");
        string ResTxt(string? v) => v switch { "cumple" => "CUMPLE", "no_cumple" => "NO CUMPLE", null => "—", _ => v.ToUpperInvariant().Replace('_', ' ') };
        var tag = T(p, "tag_nombre") ?? "Sin tag";
        var id = T(p, "id") ?? "";
        var rev = (int)(D(p, "rev") ?? 0);
        var cp = O(cfg, "configuracion_cp");
        var unidad = T(s, "unidad") ?? "bar";
        var rango = D(s, "rango_min") is { } mn && D(s, "rango_max") is { } mx ? $"{mn.ToString("0.###", CI)} a {mx.ToString("0.###", CI)} {unidad}" : null;
        var tipo = transmisor ? "Transmisor 4-20 mA" : "Presostato";
        var fase = T(p, "fase") switch { "verificacion" => "Verificación", "as_found" => "As-found (como se encontró)", "as_left" => "As-left (como se dejó)", var o => o ?? "—" };
        var tecnico = T(p, "tecnico_nombre") ?? T(p, "tecnico");
        var pats = O(r, "patrones").ValueKind == JsonValueKind.Array ? O(r, "patrones").EnumerateArray().ToList() : new();
        var patrones = pats.Count == 0 ? "No se registraron" : string.Join("\n", pats.Select(x =>
            $"{$"{T(x, "marca")} {T(x, "modelo")}".Trim()} · serie {T(x, "serie") ?? "—"}{(T(x, "certificado") is { } c ? " · cert. " + c : "")}{(T(x, "vence") is { } v ? " · vence " + v : "")}"));

        // ================= Hoja «Informe» =================
        var inf = new Hoja { Nombre = "Informe" };
        inf.Anchos.AddRange([24, 40, 3, 24, 34, 3, 44]);
        int f = 1;
        if (logo != null) inf.Imagenes.Add((logo, "png", 0, 0, 170, 38));
        inf.FilaAlta(f, 22, null, null, null, C("Informe de verificación de presión", sTitulo)); inf.Uniones.Add("D1:G1"); f++;
        inf.Fila(f, null, null, null, C("Generación · Unidad de Automatización · Gestor de Verificaciones de Presión", sSub)); inf.Uniones.Add("D2:G2"); f++;
        inf.Fila(f, null, null, null, C($"Prueba {id[..Math.Min(8, id.Length)].ToUpperInvariant()}{(rev > 0 ? $" · Revisión {rev}" : "")} · {Fecha(T(p, "inicio"))}", sSub)); inf.Uniones.Add("D3:G3"); f++;
        if (B(p, "simulada") == true) { f++; inf.Fila(f, C("PRUEBA SIMULADA (modo práctica de la Estación): sin validez metrológica.", sResErr)); inf.Uniones.Add($"A{f}:E{f}"); }
        f += 2;
        var filaFotos = f; Seccion(inf, ref f, "1. Instrumento verificado");
        var resEstilo = resultado == "cumple" ? sResOk : resultado == "no_cumple" ? sResErr : sResNeutro;
        inf.FilaAlta(f, 20, C("Tag", sEtiqueta), C(tag, sValorB), null, C("Resultado", sEtiqueta), C(ResTxt(resultado), resEstilo)); f++;
        Par(inf, ref f, ("Descripción", T(cp, "descripcion")), ("Tipo", tipo));
        Par(inf, ref f, ("Central", T(p, "central")), ("Fase", fase));
        Par(inf, ref f, ("Ronda", B(p, "fuera_ronda") == true ? "Fuera de ronda" + (T(p, "motivo_fuera_ronda") is { } mfr ? " · " + mfr : "") : T(p, "ronda_nombre") ?? "—"), ("ID del tag", T(p, "tid")));
        f++;
        Seccion(inf, ref f, "2. Sensor y prueba");
        var tol = transmisor ? F(D(cfg, "tolerancia_pct"), "0.00", " % del alcance") is { } tp ? "±" + tp : null
            : D(ps, "tolerancia") is { } tb ? $"±{tb.ToString("0.000", CI)} bar en el disparo" : null;
        var izq = new List<(string, object?)> { ("Sensor", $"{T(s, "marca")} {T(s, "modelo")}".Trim() is { Length: > 0 } ns ? ns : "Sin marca ni modelo"), ("Serie", SinRelleno(T(s, "serie")) ?? "sin serie"),
            ("Rango", rango), ("Salida", T(s, "salida")), ("Tolerancia", tol), ("Ajustable", B(s, "ajustable") == true ? "Sí (as-found / as-left)" : "No: solo se verifica") };
        var der = new List<(string, object?)> { ("Tipo de prueba", tipo + (D(p, "n_puntos") is { } np && np > 0 ? $" · {np} puntos" : "")), ("Inicio", Fecha(T(p, "inicio"))), ("Fin", Fecha(T(p, "fin"))),
            ("Técnico", tecnico), ("Captura", T(cfg, "captura") is "automatica" or "754" ? "Leída del 754" : "Manual (lectura del 754)"),
            ("Estación", $"{T(p, "estacion")}{(T(p, "version_estacion") is { } ve ? " · v" + ve : "")}"), ("Id de la prueba", id.Length > 8 ? id[..8].ToUpperInvariant() : id) };
        Pares(inf, ref f, izq, der);
        f++;
        Seccion(inf, ref f, "3. Patrones y resultados");
        var izq2 = new List<(string, object?)> { ("Calibrador", (T(eq, "modelo") is { } mo && T(eq, "fabricante") is { } fa && mo.StartsWith(fa, StringComparison.OrdinalIgnoreCase) ? mo : $"{T(eq, "fabricante")} {T(eq, "modelo")}".Trim()) +(T(eq, "serie") is { } es ? " · serie " + es : "")),
            ("Patrones", patrones), ("Tarea en el 754", T(cfg, "tarea_754")) };
        var fuera = puntos.Count(x => B(x, "cumple") == false);
        var errsBar = puntos.Select(x => D(x, "error_unid")).OfType<double>().ToList();
        object? errBar = errsBar.Count > 0 ? Math.Round(errsBar.MaxBy(Math.Abs), 4) : null;
        var der2 = transmisor
            ? new List<(string, object?)> { ("Error máximo (% alc.)", D(p, "error_max_pct") is { } em ? Math.Round(em, 3) : null),
                ("Error máximo (bar)", errBar),
                ("Histéresis máx. (%)", D(p, "histeresis_max_pct") is { } hh ? Math.Round(hh, 3) : "—"), ("Puntos fuera de tolerancia", $"{fuera} de {puntos.Count}") }
            : new List<(string, object?)> { ("Punto de disparo (bar)", D(ps, "punto_disparo")), ("Disparo medido (bar)", D(ps, "disparo")), ("Error del disparo (bar)", D(ps, "error_disparo")),
                ("Reposición (bar)", D(ps, "reposicion")), ("Banda muerta (bar)", D(ps, "banda_muerta")) };
        Pares(inf, ref f, izq2, der2, numerico: true);
        if (pats.Count > 1) { var k = inf.Filas.FindIndex(z => z.Celdas.Length > 1 && z.Celdas[1]?.V as string == patrones); if (k >= 0) inf.Filas[k] = (inf.Filas[k].Fila, inf.Filas[k].Celdas, 15.0 * pats.Count + 2); }
        f++;
        Seccion(inf, ref f, "4. Ficha del sensor (antes de la prueba)");
        inf.FilaAlta(f, Alto(T(fi, "observaciones")), C("Observaciones del sensor", sEtiqueta), C(T(fi, "observaciones") ?? "Sin observaciones.", sValor)); inf.Uniones.Add($"B{f}:E{f}"); f++;
        f++;
        Seccion(inf, ref f, "5. Observaciones y revisión");
        inf.FilaAlta(f, Alto(T(r, "notas")), C("Observaciones del técnico", sEtiqueta), C(T(r, "notas") ?? "Sin observaciones.", sValor)); inf.Uniones.Add($"B{f}:E{f}"); f++;
        var estado = T(p, "estado");
        var revTxt = estado switch
        {
            "aprobada" or "rechazada" => $"{(estado == "aprobada" ? "Aprobada" : "Rechazada")} por {T(p, "revisor_nombre") ?? T(p, "revisor") ?? "—"} el {Fecha(T(p, "revisada"))}." + (T(p, "observaciones") is { Length: > 0 } ob ? " " + ob : ""),
            "simulada" => "Prueba simulada: sin revisión del ingeniero.", _ => "Pendiente de revisión por el ingeniero."
        };
        inf.FilaAlta(f, Alto(revTxt), C("Revisión del ingeniero", sEtiqueta), C(revTxt, sValor)); inf.Uniones.Add($"B{f}:E{f}"); f++;
        f += 3;
        inf.Fila(f, C("Firma del técnico que realizó la prueba", sNegrita)); f++;
        inf.Fila(f, C(tecnico ?? "Nombre: ____________________________", sValor), null, null, C("Fecha: " + Fecha(T(p, "fin") ?? T(p, "inicio")), sSub)); f += 2;
        inf.Fila(f, C((transmisor
            ? "Salida esperada = 4 + 16·(P − mín)/(máx − mín) mA. Error en % del alcance (16 mA) y en bar; histéresis = mayor diferencia de error entre subida y bajada en el mismo punto nominal. Rango y tolerancia de la placa y la hoja técnica del sensor."
            : "Error del disparo = disparo medido − punto de disparo; banda muerta = |disparo − reposición|. Punto de disparo y tolerancias de la hoja técnica del presostato.")
            + $" Id de la prueba: {id}." + (T(p, "hash") is { } huella ? $" Huella SHA-256 de los datos: {huella}." : ""), sNota)); inf.Uniones.Add($"A{f}:E{f}"); inf.Filas[^1] = (f, inf.Filas[^1].Celdas, 30);
        // Fotos del sensor, a la derecha (columna G), una debajo de otra.
        int filaFoto = filaFotos + 1;
        foreach (var fo in fotos)
        {
            var ext = fo.Mime.Contains("png") ? "png" : "jpeg";
            var (w, h) = Tamano(fo.Datos); if (w <= 0 || h <= 0) { w = 4; h = 3; }
            var esc = Math.Min(300.0 / w, 230.0 / h);
            inf.Imagenes.Add((fo.Datos, ext, 6, filaFoto - 1, (int)(w * esc), (int)(h * esc)));
            filaFoto += (int)Math.Ceiling(h * esc / 20.0) + 1;
        }
        if (fotos.Count > 0) { var k = inf.Filas.FindIndex(z => z.Fila == filaFotos); var cs = inf.Filas[k].Celdas.ToList(); while (cs.Count < 6) cs.Add(null); cs.Add(C("Fotos del sensor", sSeccion)); inf.Filas[k] = (filaFotos, cs.ToArray(), inf.Filas[k].Alto); }

        var hojas = new List<Hoja> { inf };
        if (transmisor)
        {
            // ================= Hoja «Puntos» =================
            var hp = new Hoja { Nombre = "Puntos", CongelarFila = 3, Horizontal = true };
            hp.Anchos.AddRange([6, 10, 12, 14, 14, 14, 13, 13, 11, 12, 14, 14]);
            hp.Fila(1, C($"Resultados por punto · {tag}", sTitulo)); hp.Uniones.Add("A1:H1");
            hp.FilaAlta(3, 30, C("#", sCab), C("Sentido", sCab), C("Nominal (%)", sCab), C($"Presión ({unidad})", sCab), C("Esperada (mA)", sCab), C("Medida (mA)", sCab),
                C("Error (% alc.)", sCab), C($"Error ({unidad})", sCab), C("Tol. (%)", sCab), C("Resultado", sCab), C("Tolerancia + (%)", sCab), C("Tolerancia − (%)", sCab));
            int fp = 4;
            foreach (var x in puntos)
            {
                var cumple = B(x, "cumple"); var t = D(x, "tolerancia_pct");
                hp.Fila(fp++, C(D(x, "n"), sEntero), C(T(x, "sentido") == "baja" ? "↓ baja" : "↑ sube", sTxtC), C(D(x, "nominal_pct"), sN1), C(D(x, "presion"), sN4), C(D(x, "salida_esperada"), sN4),
                    C(D(x, "salida"), sN4), C(D(x, "error_pct"), sN3s), C(D(x, "error_unid"), sN4), C(t, sN3),
                    C(cumple switch { true => "Cumple", false => "No cumple", _ => "—" }, cumple switch { true => sCumple, false => sNoCumple, _ => sTxtC }), C(t, sN3), C(t is { } tn ? -tn : null, sN3));
            }
            hp.Fila(fp + 1, C($"Resultado: {ResTxt(resultado)} · Error máximo {F(D(p, "error_max_pct"), "+0.000;-0.000;0.000", " % del alcance") ?? "—"} · Tolerancia {tol ?? "—"}", sNegrita)); hp.Uniones.Add($"A{fp + 1}:J{fp + 1}");
            hojas.Add(hp);
            // ================= Hoja «Gráficas» =================
            if (puntos.Count > 1)
            {
                var ultima = fp - 1;
                string Ref(string col) => $"'Puntos'!${col}$4:${col}${ultima}";
                var hg = new Hoja { Nombre = "Gráficas" };
                hg.Fila(1, C($"Gráficas · {tag}", sTitulo));
                hg.Fila(2, C("Datos de la hoja «Puntos».", sSub));
                hg.Graficas.Add((Dispersion("Error en cada punto (% del alcance)", "Punto nominal (%)", "Error (% alc.)", Ref("C"),
                    [("Error", Ref("G"), "DB2777", false), ("Tolerancia +", Ref("K"), "16834A", true), ("Tolerancia −", Ref("L"), "16834A", true)]), 0, 3, 12, 24));
                hg.Graficas.Add((Dispersion($"Respuesta del transmisor: corriente contra presión ({unidad})", $"Presión ({unidad})", "Corriente (mA)", Ref("D"),
                    [("Esperada", Ref("E"), "888888", true), ("Medida", Ref("F"), "2563EB", false)]), 0, 26, 12, 46));
                hojas.Add(hg);
            }
        }
        else if (ps.ValueKind == JsonValueKind.Object)
        {
            // ================= Hoja «Presostato» =================
            var hs = new Hoja { Nombre = "Presostato" };
            hs.Anchos.AddRange([44, 16, 22, 14]);
            hs.Fila(1, C($"Resultados del presostato · {tag}", sTitulo)); hs.Uniones.Add("A1:D1");
            hs.FilaAlta(3, 24, C("Medición", sCab), C("Valor (bar)", sCab), C("Admitido", sCab), C("Resultado", sCab));
            string Res(bool? b) => b switch { true => "Cumple", false => "No cumple", _ => "—" };
            int Est(bool? b) => b switch { true => sCumple, false => sNoCumple, _ => sTxtC };
            hs.Fila(4, C($"Disparo ({(D(ps, "sube") == 0 ? "bajando" : "subiendo")}, contacto {(D(ps, "normal_cerrado") == 0 ? "normalmente abierto" : "normalmente cerrado")})", sTxt), C(D(ps, "disparo"), sN3),
                C($"{F(D(ps, "punto_disparo"), "0.000")} ± {F(D(ps, "tolerancia"), "0.000")}", sTxtC), C(Res(B(ps, "cumple_disparo")), Est(B(ps, "cumple_disparo"))));
            hs.Fila(5, C("Error del disparo", sTxt), C(D(ps, "error_disparo"), sN3s), C("—", sTxtC), C("—", sTxtC));
            hs.Fila(6, C("Reposición", sTxt), C(D(ps, "reposicion"), sN3), C("—", sTxtC), C("—", sTxtC));
            hs.Fila(7, C("Banda muerta (|disparo − reposición|)", sTxt), C(D(ps, "banda_muerta"), sN3),
                C(D(ps, "banda_min") != null || D(ps, "banda_max") != null ? $"{F(D(ps, "banda_min"), "0.000") ?? "—"} a {F(D(ps, "banda_max"), "0.000") ?? "—"}" : "—", sTxtC), C(Res(B(ps, "cumple_banda")), Est(B(ps, "cumple_banda"))));
            hs.Fila(9, C($"Resultado: {ResTxt(resultado)}", sNegrita));
            hojas.Add(hs);
        }
        return Paquete(hojas);
    }
}
