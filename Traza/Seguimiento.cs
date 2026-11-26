// Gestor de Tags · etapa 5 · lista de seguimiento y cola de rangos largos (aprobado por el usuario el 23-11-2026).
// - Lista: hasta 100 tags, la arman los administradores. Al agregar un tag se copian sus últimos 7 días.
// - Copia diaria (con las tareas diarias): cada día local completo que falte, de uno en uno, 1 valor por minuto
//   (analógicos: promedio/mínimo/máximo; discretos: valor de cada minuto), en lotes de hasta 50 tags × 24 h, 10 s de pausa.
//   Como máximo 40 días por corrida; lo que falte sigue en la próxima. Se conserva 1 año.
// - Cola: rangos de más de 24 h (hasta 8 tags y 31 días por pedido) para tags que no están en seguimiento. Desde el 26-11-2026
//   cada pedido se procesa al momento, en segundo plano y de uno en uno (3 s entre consultas); las tareas diarias recogen lo que
//   haya quedado pendiente. Un día por consulta, usando la caché de gráficas. Los pedidos repetidos no se duplican.
using System.Data;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

public sealed class Seguimiento(string cs, Gobernador gob, ServicioSeries series)
{
    public const string Tarea = "copia_seguimiento";
    public const int MaxTags = 100, DiasAlAgregar = 7, DiasPorCorrida = 40, DiasRetencion = 366, MaxDiasPedido = 31;
    readonly SemaphoreSlim una = new(1, 1), cola = new(1, 1);
    public ILogger? Log { get; set; }
    public bool EnCurso => una.CurrentCount == 0 || cola.CurrentCount == 0;
    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }
    DateTime HoyLocal => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, gob.Zona).Date;

    public DateTime? UltimoOk()
    {
        using var c = Abrir(); using var k = new SqlCommand("SELECT ultimo_ok FROM operacion.tarea WHERE nombre = @n", c);
        k.Parameters.Add("@n", SqlDbType.VarChar, 40).Value = Tarea; return k.ExecuteScalar() as DateTime?;
    }

    /* ---- Lista ---- */
    public string? Agregar(string tid, string? motivo, string por)
    {
        var t = series.Info(new[] { tid }).FirstOrDefault();
        if (t == null) return "No existe un tag con ese ID.";
        if (t.Estado != "vigente") return "Solo se pueden seguir tags vigentes en el Historian.";
        if (!t.Graficable) return "Solo se pueden seguir tags analógicos o discretos.";
        using var c = Abrir();
        using var k = new SqlCommand(@"IF EXISTS (SELECT 1 FROM series.seguimiento WHERE num = @n) BEGIN SELECT 1; RETURN; END
            IF (SELECT COUNT(*) FROM series.seguimiento) >= @max BEGIN SELECT 2; RETURN; END
            INSERT INTO series.seguimiento (num, desde_dia, agregado, por, motivo) VALUES (@n, @d, SYSUTCDATETIME(), @p, @m); SELECT 0;", c);
        k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@max", SqlDbType.Int).Value = MaxTags;
        k.Parameters.Add("@d", SqlDbType.Date).Value = HoyLocal.AddDays(-DiasAlAgregar);
        k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por; k.Parameters.Add("@m", SqlDbType.NVarChar, 400).Value = (object?)motivo?.Trim() ?? DBNull.Value;
        return (int)k.ExecuteScalar()! switch { 1 => "Ese tag ya está en la lista.", 2 => $"La lista ya tiene {MaxTags} tags (el máximo).", _ => null };
    }
    /* Sale de la lista: deja de copiarse; lo ya copiado se conserva hasta cumplir el año. */
    public bool Quitar(string tid)
    {
        using var c = Abrir();
        using var k = new SqlCommand("DELETE s FROM series.seguimiento s JOIN catalogo.tag g ON g.num = s.num WHERE g.tid = @t", c);
        k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid; return k.ExecuteNonQuery() > 0;
    }
    public JsonObject Lista()
    {
        using var c = Abrir();
        using var k = new SqlCommand(@"SELECT g.tid, h.nombre, h.estado, JSON_VALUE(v.atributos, '$.Description') AS descripcion, JSON_VALUE(v.atributos, '$.Unit') AS unidad,
                s.desde_dia, s.agregado, s.por, s.motivo,
                (SELECT COUNT(*) FROM series.dia_seguimiento d WHERE d.num = s.num AND d.dia >= s.desde_dia) AS dias_copiados,
                (SELECT MAX(dia) FROM series.dia_seguimiento d WHERE d.num = s.num) AS ultimo_dia,
                DATEDIFF(day, s.desde_dia, @hoy) AS dias_esperados
            FROM series.seguimiento s JOIN catalogo.tag g ON g.num = s.num JOIN catalogo.tag_historian h ON h.num = s.num
            OUTER APPLY (SELECT TOP 1 x.atributos FROM catalogo.tag_version x WHERE x.num = s.num ORDER BY CASE WHEN x.hasta IS NULL THEN 0 ELSE 1 END, x.desde DESC) v
            ORDER BY g.num", c);
        k.Parameters.Add("@hoy", SqlDbType.Date).Value = HoyLocal;
        var a = new JsonArray(); using var rd = k.ExecuteReader();
        while (rd.Read())
        {
            int copiados = rd.GetInt32(9), esperados = Math.Min(rd.GetInt32(11), DiasRetencion);
            a.Add(new JsonObject
            {
                ["tid"] = rd.GetString(0), ["nombre"] = rd.GetString(1), ["estado"] = rd.GetString(2), ["descripcion"] = rd.IsDBNull(3) ? null : rd.GetString(3),
                ["unidad"] = rd.IsDBNull(4) ? null : rd.GetString(4), ["desdeDia"] = rd.GetDateTime(5).ToString("yyyy-MM-dd"), ["agregado"] = Fecha.Texto(rd.GetDateTime(6)),
                ["por"] = rd.IsDBNull(7) ? null : rd.GetString(7), ["motivo"] = rd.IsDBNull(8) ? null : rd.GetString(8),
                ["diasCopiados"] = copiados, ["ultimoDia"] = rd.IsDBNull(10) ? null : rd.GetDateTime(10).ToString("yyyy-MM-dd"),
                ["diasFaltantes"] = Math.Max(0, esperados - copiados),
            });
        }
        return new JsonObject { ["maximo"] = MaxTags, ["tags"] = a };
    }

    /* ---- Copia diaria ---- */
    public async Task<string> Copiar(string por, CancellationToken ct)
    {
        if (!await una.WaitAsync(0, ct)) throw new InvalidOperationException("Ya hay una copia de seguimiento en curso.");
        var inicio = DateTime.UtcNow; int corrida;
        try
        {
            using (var c = Abrir())
            using (var k = new SqlCommand(@"INSERT INTO ingesta.corrida (tarea, inicio, resultado, origen, por) OUTPUT INSERTED.id VALUES (@t, @i, 'en_curso', @o, @p);
                    UPDATE operacion.tarea SET ultimo_inicio = @i, resultado = 'en_curso', mensaje = NULL WHERE nombre = @t;
                    IF @@ROWCOUNT = 0 INSERT INTO operacion.tarea (nombre, ultimo_inicio, resultado) VALUES (@t, @i, 'en_curso');", c))
            {
                k.Parameters.Add("@t", SqlDbType.VarChar, 40).Value = Tarea; k.Parameters.Add("@i", SqlDbType.DateTime2).Value = inicio;
                k.Parameters.Add("@o", SqlDbType.NVarChar, 400).Value = gob.Origen; k.Parameters.Add("@p", SqlDbType.NVarChar, 200).Value = por;
                corrida = (int)k.ExecuteScalar()!;
            }
            string mensaje; var estado = "ok";
            try { mensaje = await CopiarDias(corrida, ct); }
            catch (Exception e) when (e is not OperationCanceledException) { mensaje = e.Message; estado = "error"; }
            using (var c = Abrir())
            using (var k = new SqlCommand(@"UPDATE ingesta.corrida SET fin = SYSUTCDATETIME(), resultado = @r, mensaje = @m WHERE id = @id;
                    UPDATE operacion.tarea SET ultimo_fin = SYSUTCDATETIME(), resultado = @r, mensaje = @m,
                      ultimo_ok = CASE WHEN @r = 'ok' THEN SYSUTCDATETIME() ELSE ultimo_ok END WHERE nombre = @t;", c))
            {
                k.Parameters.Add("@r", SqlDbType.VarChar, 20).Value = estado; k.Parameters.Add("@m", SqlDbType.NVarChar, 2000).Value = mensaje.Length > 2000 ? mensaje[..2000] : mensaje;
                k.Parameters.Add("@id", SqlDbType.Int).Value = corrida; k.Parameters.Add("@t", SqlDbType.VarChar, 40).Value = Tarea; k.ExecuteNonQuery();
            }
            Log?.LogInformation("Copia de seguimiento {c}: {m}", corrida, mensaje);
            if (estado == "error") throw new InvalidOperationException(mensaje);
            return mensaje;
        }
        finally { una.Release(); }
    }

    async Task<string> CopiarDias(int corrida, CancellationToken ct)
    {
        var hoy = HoyLocal; var ayer = hoy.AddDays(-1); var minimo = hoy.AddDays(-DiasRetencion);
        // Tags de la lista y días que les faltan.
        var tids = new List<(string tid, DateTime desde)>();
        using (var c = Abrir())
        using (var k = new SqlCommand("SELECT g.tid, s.desde_dia FROM series.seguimiento s JOIN catalogo.tag g ON g.num = s.num ORDER BY g.num", c))
        using (var rd = k.ExecuteReader()) while (rd.Read()) tids.Add((rd.GetString(0), rd.GetDateTime(1)));
        var info = series.Info(tids.Select(x => x.tid)).Where(t => t.Graficable && t.Estado == "vigente").ToDictionary(t => t.Tid);
        var copiados = new HashSet<(int, DateTime)>();
        using (var c = Abrir())
        using (var k = new SqlCommand("SELECT num, dia FROM series.dia_seguimiento WHERE dia >= @m", c))
        {
            k.Parameters.Add("@m", SqlDbType.Date).Value = minimo;
            using var rd = k.ExecuteReader(); while (rd.Read()) copiados.Add((rd.GetInt32(0), rd.GetDateTime(1)));
        }
        var porDia = new SortedDictionary<DateTime, List<InfoTag>>();
        foreach (var (tid, desde) in tids)
        {
            if (!info.TryGetValue(tid, out var t)) continue;
            for (var d = desde < minimo ? minimo : desde; d <= ayer; d = d.AddDays(1))
                if (!copiados.Contains((t.Num, d))) { if (!porDia.TryGetValue(d, out var l)) porDia[d] = l = new(); l.Add(t); }
        }
        int dias = 0, consultas = 0, filas = 0;
        foreach (var (dia, tags) in porDia)
        {
            if (dias >= DiasPorCorrida) break;
            var ini = ServicioSeries.InicioDia(dia, gob.Zona); var fin = ServicioSeries.InicioDia(dia.AddDays(1), gob.Zona);
            foreach (var grupo in tags.GroupBy(t => t.Analogico))
                foreach (var lote in grupo.Chunk(50))
                {
                    await Task.Delay(gob.Simulado ? 0 : gob.Lento ? 20_000 : 10_000, ct);
                    var plantilla = grupo.Key ? "historia_analogica" : "historia_discreta";
                    var dt = await gob.Consultar(plantilla, "copia de seguimiento", $"corrida {corrida}, día {dia:yyyy-MM-dd}, {lote.Length} tags", ct,
                        tags: lote.Select(t => t.Nombre).ToList(), desde: ini, hasta: fin);
                    consultas++;
                    var tabla = ServicioSeries.Filas(lote.ToList(), dt, grupo.Key, fin);
                    filas += tabla.Rows.Count;
                    GuardarDia(lote, tabla, dia, ini, fin);
                }
            dias++;
        }
        // Retención: 1 año.
        using (var c = Abrir())
        using (var k = new SqlCommand("DELETE FROM series.valor_seguimiento WHERE minuto < @m; DELETE FROM series.dia_seguimiento WHERE dia < @d;", c) { CommandTimeout = 600 })
        { k.Parameters.Add("@m", SqlDbType.DateTime2).Value = ServicioSeries.InicioDia(minimo, gob.Zona); k.Parameters.Add("@d", SqlDbType.Date).Value = minimo; k.ExecuteNonQuery(); }
        var pendientes = porDia.Count - dias;
        return $"{info.Count} tags en la lista; {dias} días copiados con {consultas} consultas y {filas:N0} filas" + (pendientes > 0 ? $"; quedan {pendientes} días para la próxima corrida" : "; al día");
    }

    void GuardarDia(IEnumerable<InfoTag> tags, DataTable tabla, DateTime dia, DateTime ini, DateTime fin)
    {
        using var c = Abrir(); using var tx = c.BeginTransaction();
        var nums = string.Join(",", tags.Select(t => t.Num));
        using (var k = new SqlCommand($"DELETE FROM series.valor_seguimiento WHERE num IN ({nums}) AND minuto >= @i AND minuto < @f; DELETE FROM series.dia_seguimiento WHERE num IN ({nums}) AND dia = @d;", c, tx))
        { k.Parameters.Add("@i", SqlDbType.DateTime2).Value = ini; k.Parameters.Add("@f", SqlDbType.DateTime2).Value = fin; k.Parameters.Add("@d", SqlDbType.Date).Value = dia; k.ExecuteNonQuery(); }
        if (tabla.Rows.Count > 0)
            using (var bc = new SqlBulkCopy(c, SqlBulkCopyOptions.Default, tx) { DestinationTableName = "series.valor_seguimiento", BulkCopyTimeout = 300 })
            {
                foreach (DataColumn col in tabla.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
                bc.WriteToServer(tabla);
            }
        var cuenta = tabla.Rows.Cast<DataRow>().GroupBy(r => (int)r["num"]).ToDictionary(g => g.Key, g => g.Count());
        foreach (var t in tags)
            using (var k = new SqlCommand("INSERT INTO series.dia_seguimiento (num, dia, filas, cargado) VALUES (@n, @d, @f, SYSUTCDATETIME())", c, tx))
            { k.Parameters.Add("@n", SqlDbType.Int).Value = t.Num; k.Parameters.Add("@d", SqlDbType.Date).Value = dia; k.Parameters.Add("@f", SqlDbType.Int).Value = cuenta.GetValueOrDefault(t.Num); k.ExecuteNonQuery(); }
        tx.Commit();
    }

    /* ---- Cola de rangos largos ---- */
    static readonly Regex Tids = new(@"^TG-\d{6}(,TG-\d{6}){0,7}$");
    static string Normalizar(string tids) => string.Join(",", tids.Split(',', StringSplitOptions.RemoveEmptyEntries).Distinct().Order(StringComparer.Ordinal));
    /* 26-11-2026: un pedido igual a otro que sigue pendiente (mismos tags, mismo rango con 1 h de holgura) no se repite: se devuelve el que ya está. */
    public (long? id, string? error, bool repetido) Pedir(string tids, DateTime desde, DateTime hasta, string quien)
    {
        tids = tids.ToUpperInvariant().Replace(" ", "");
        if (!Tids.IsMatch(tids)) return (null, "Indique entre 1 y 8 tags (TG-).", false);
        tids = Normalizar(tids);
        if (hasta <= desde) return (null, "El inicio debe ser anterior al fin.", false);
        if (hasta > DateTime.UtcNow) hasta = DateTime.UtcNow;
        var dias = (int)Math.Ceiling((hasta - desde).TotalDays);
        if (dias > MaxDiasPedido) return (null, $"Cada pedido puede cubrir {MaxDiasPedido} días como máximo.", false);
        using var c = Abrir();
        using (var k = new SqlCommand("SELECT id, tids, desde, hasta FROM series.pedido WHERE estado IN ('pendiente', 'en_proceso') ORDER BY id", c))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
                if (Normalizar(rd.GetString(1)) == tids && rd.GetDateTime(2) <= desde.AddHours(1) && rd.GetDateTime(3) >= hasta.AddHours(-1))
                    return (rd.GetInt64(0), null, true);
        using var i = new SqlCommand(@"INSERT INTO series.pedido (tids, desde, hasta, quien, creado, estado, dias) OUTPUT INSERTED.id
            VALUES (@t, @d, @h, @q, SYSUTCDATETIME(), 'pendiente', @n)", c);
        i.Parameters.Add("@t", SqlDbType.VarChar, 200).Value = tids; i.Parameters.Add("@d", SqlDbType.DateTime2).Value = desde; i.Parameters.Add("@h", SqlDbType.DateTime2).Value = hasta;
        i.Parameters.Add("@q", SqlDbType.NVarChar, 200).Value = quien; i.Parameters.Add("@n", SqlDbType.Int).Value = dias;
        return ((long)i.ExecuteScalar()!, null, false);
    }

    /* 26-11-2026 (decisión del usuario): los pedidos se procesan al momento, en segundo plano y de uno en uno, con 3 s entre
       consultas. Si las consultas a HISTORIAN03 están apagadas o en pausa, quedan pendientes para las tareas diarias. */
    public const int PausaColaMs = 3_000;
    public bool ProcesarAhora(CancellationToken ct)
    {
        if (!gob.Activo || gob.PausaHasta != null) return false;
        _ = Task.Run(async () =>
        {
            // Si ya hay una corrida, se espera a que termine y se vuelve a mirar la cola (por si el pedido llegó justo al final).
            try { await cola.WaitAsync(ct); cola.Release(); var m = await ProcesarCola(ct); Log?.LogInformation("Cola de rangos largos (al momento): {m}", m); }
            catch (Exception e) when (e is not OperationCanceledException) { Log?.LogWarning("Cola de rangos largos: {m}", e.Message); }
        }, CancellationToken.None);
        return true;
    }
    public JsonArray Pedidos(int limite)
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT TOP (@n) id, tids, desde, hasta, quien, creado, estado, dias, avance, mensaje, terminado FROM series.pedido ORDER BY id DESC", c);
        k.Parameters.Add("@n", SqlDbType.Int).Value = limite;
        var a = new JsonArray(); using var rd = k.ExecuteReader();
        while (rd.Read())
            a.Add(new JsonObject
            {
                ["id"] = rd.GetInt64(0), ["tids"] = rd.GetString(1), ["desde"] = ServicioSeries.Ms(DateTime.SpecifyKind(rd.GetDateTime(2), DateTimeKind.Utc)),
                ["hasta"] = ServicioSeries.Ms(DateTime.SpecifyKind(rd.GetDateTime(3), DateTimeKind.Utc)), ["quien"] = rd.IsDBNull(4) ? null : rd.GetString(4),
                ["creado"] = Fecha.Texto(rd.GetDateTime(5)), ["estado"] = rd.GetString(6), ["dias"] = rd.GetInt32(7), ["avance"] = rd.GetInt32(8),
                ["mensaje"] = rd.IsDBNull(9) ? null : rd.GetString(9), ["terminado"] = rd.IsDBNull(10) ? null : Fecha.Texto(rd.GetDateTime(10)),
            });
        return a;
    }
    public int PedidosPendientes()
    {
        using var c = Abrir(); using var k = new SqlCommand("SELECT COUNT(*) FROM series.pedido WHERE estado IN ('pendiente', 'en_proceso')", c);
        return (int)k.ExecuteScalar()!;
    }

    /* Procesa los pedidos pendientes: un día por vez a través de la caché de gráficas (solo se consulta lo que falta). */
    public async Task<string> ProcesarCola(CancellationToken ct)
    {
        if (!await cola.WaitAsync(0, ct)) return "La cola ya se está procesando.";
        try
        {
            var hechos = 0; var vistos = new HashSet<long>(); var enPausa = false;
            // Se vuelve a leer la cola al terminar cada pedido: así entran los que se pidieron mientras se procesaba.
            while (!enPausa && SiguientePendiente(vistos) is { } p)
            {
                vistos.Add(p.id);
                void Marcar(string estado, int avance, string? mensaje)
                {
                    using var c = Abrir();
                    using var k = new SqlCommand("UPDATE series.pedido SET estado = @e, avance = @a, mensaje = @m, terminado = CASE WHEN @e IN ('listo', 'error') THEN SYSUTCDATETIME() ELSE NULL END WHERE id = @id", c);
                    k.Parameters.Add("@e", SqlDbType.VarChar, 20).Value = estado; k.Parameters.Add("@a", SqlDbType.Int).Value = avance;
                    k.Parameters.Add("@m", SqlDbType.NVarChar, 1000).Value = (object?)mensaje ?? DBNull.Value; k.Parameters.Add("@id", SqlDbType.BigInt).Value = p.id; k.ExecuteNonQuery();
                }
                try
                {
                    var tags = series.Info(p.tids.Split(','));
                    var avance = 0; var avisos = new List<string>();
                    for (var d = p.d; d < p.h; d = d.AddDays(1))
                    {
                        // En pausa (fallas seguidas): el pedido queda pendiente; lo ya traído está en la caché y no se vuelve a pedir.
                        if (gob.PausaHasta is { } ph) { Marcar("pendiente", avance, $"En pausa hasta las {ph.ToLocalTime():HH:mm}; sigue después."); enPausa = true; break; }
                        var h = d.AddDays(1) < p.h ? d.AddDays(1) : p.h;
                        var r = await series.Serie(tags, d, h, "cola: " + p.quien, ct);
                        if (r["avisos"] is JsonArray av) avisos.AddRange(av.Select(x => x!.GetValue<string>()));
                        if (r["consultasHistorian"] is JsonArray cq && cq.Count > 0) await Task.Delay(gob.Simulado ? 0 : PausaColaMs, ct);
                        Marcar("en_proceso", ++avance, null);
                    }
                    if (enPausa) break;
                    Marcar(avisos.Count == 0 ? "listo" : "error", avance, avisos.Count == 0 ? null : string.Join(" ", avisos.Distinct()));
                    hechos++;
                }
                catch (Exception e) when (e is not OperationCanceledException) { Marcar("error", 0, e.Message); }
            }
            return $"{hechos} pedidos procesados" + (enPausa ? "; el resto sigue pendiente (consultas en pausa)." : ".");
        }
        finally { cola.Release(); }
    }
    (long id, string tids, DateTime d, DateTime h, string quien)? SiguientePendiente(HashSet<long> vistos)
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT id, tids, desde, hasta, ISNULL(quien, '') FROM series.pedido WHERE estado IN ('pendiente', 'en_proceso') ORDER BY id", c);
        using var rd = k.ExecuteReader();
        while (rd.Read())
            if (!vistos.Contains(rd.GetInt64(0)))
                return (rd.GetInt64(0), rd.GetString(1), DateTime.SpecifyKind(rd.GetDateTime(2), DateTimeKind.Utc), DateTime.SpecifyKind(rd.GetDateTime(3), DateTimeKind.Utc), rd.GetString(4));
        return null;
    }
}
