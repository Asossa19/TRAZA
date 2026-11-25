// TRAZA · lista central de usuarios y perfiles (decisión del responsable, 25-11-2026).
// - Dos perfiles: «administrador» (todo TRAZA) y «tecnico» (Calibraciones y Taller, sin aprobar ni administrar).
//   Cualquier otra cuenta del dominio («ninguno») entra solo al Taller de nombres, con su borrador.
// - El Owner está en la configuración (Gestor:Owners) y siempre es administrador; nadie le cambia el perfil.
// - Opcional: grupos de AD (Acceso:GrupoAdministradores, Acceso:GrupoTecnicos). La cuenta llega con sus grupos en la autenticación
//   de Windows; el perfil que vale es el mayor entre la lista y el grupo.
// - Solo el Owner asigna o quita administradores; los administradores asignan o quitan técnicos.
// - El portal, el Taller y Calibraciones le preguntan aquí; ninguno guarda su propia lista de roles.
using System.Collections.Concurrent;
using System.Data;
using System.Security.Claims;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

public sealed record Perfil(string Cuenta, string Nivel, bool Owner, string Origen)
{
    public bool Admin => Nivel == "administrador";
    public bool Tecnico => Admin || Nivel == "tecnico";
}

public sealed class AccesoCfg
{
    public string GrupoAdministradores { get; set; } = "";   // p. ej. COOPELESCA\GG_TRAZA_Administradores (vacío = sin grupo)
    public string GrupoTecnicos { get; set; } = "";
}

public sealed class Acceso(string cs, IReadOnlyList<string> owners, AccesoCfg cfg)
{
    public static readonly string[] Niveles = { "administrador", "tecnico", "ninguno" };
    public static int Rango(string? p) => p switch { "administrador" => 2, "tecnico" => 1, _ => 0 };
    static readonly Regex RxCuenta = new(@"^[a-z0-9._-]{1,64}$");
    readonly ConcurrentDictionary<string, (string nivel, DateTime leido)> cache = new();
    readonly ConcurrentDictionary<string, DateTime> ingresos = new();
    /* Avisa a los módulos (Calibraciones) cuando cambia el perfil de alguien: cuenta, nombre, correo, nivel. */
    public Action<string, string?, string?, string>? AlCambiar { get; set; }
    public AccesoCfg Config => cfg;

    SqlConnection Abrir() { var c = new SqlConnection(cs); c.Open(); return c; }
    public static string Corta(string cuenta)
    {
        var c = cuenta.Trim(); var i = c.LastIndexOf('\\'); if (i >= 0) c = c[(i + 1)..]; i = c.IndexOf('@'); if (i >= 0) c = c[..i];
        return c.ToLowerInvariant();
    }
    public bool EsOwner(string cuenta) => owners.Any(o => Corta(o) == Corta(cuenta));

    string NivelLista(string cuenta)
    {
        if (cache.TryGetValue(cuenta, out var x) && DateTime.UtcNow - x.leido < TimeSpan.FromSeconds(60)) return x.nivel;
        using var c = Abrir();
        using var k = new SqlCommand("SELECT perfil FROM acceso.persona WHERE cuenta = @c", c);
        k.Parameters.Add("@c", SqlDbType.NVarChar, 128).Value = cuenta;
        var n = k.ExecuteScalar() as string ?? "ninguno";
        cache[cuenta] = (n, DateTime.UtcNow);
        return n;
    }

    /* Perfil de quien hace el pedido. «usuario» = la identidad de Windows (con sus grupos); null en modo desarrollo. */
    public Perfil De(ClaimsPrincipal? usuario, string cuenta, string? nombre, string? correo)
    {
        cuenta = Corta(cuenta);
        string? grupo = null;
        if (usuario?.Identity?.IsAuthenticated == true)
        {
            if (cfg.GrupoAdministradores != "" && usuario.IsInRole(cfg.GrupoAdministradores)) grupo = "administrador";
            else if (cfg.GrupoTecnicos != "" && usuario.IsInRole(cfg.GrupoTecnicos)) grupo = "tecnico";
        }
        Ingreso(cuenta, nombre, correo, grupo);
        if (EsOwner(cuenta)) return new Perfil(cuenta, "administrador", true, "owner");
        var lista = NivelLista(cuenta);
        if (Rango(grupo) > Rango(lista)) return new Perfil(cuenta, grupo!, false, "grupo");
        return new Perfil(cuenta, lista, false, lista == "ninguno" ? "dominio" : "lista");
    }

    /* Registra que la persona entró (como mucho una escritura cada 10 min por persona). */
    void Ingreso(string cuenta, string? nombre, string? correo, string? grupo)
    {
        if (cuenta == "" || (ingresos.TryGetValue(cuenta, out var t) && DateTime.UtcNow - t < TimeSpan.FromMinutes(10))) return;
        ingresos[cuenta] = DateTime.UtcNow;
        try
        {
            using var c = Abrir();
            using var k = new SqlCommand(@"
                UPDATE acceso.persona SET ultimo_ingreso = @a, primer_ingreso = ISNULL(primer_ingreso, @a), perfil_grupo = @g,
                       nombre = CASE WHEN @n IS NOT NULL AND (nombre IS NULL OR nombre = cuenta) THEN @n ELSE nombre END, correo = ISNULL(correo, @e)
                WHERE cuenta = @c;
                IF @@ROWCOUNT = 0 INSERT INTO acceso.persona (cuenta, nombre, correo, perfil, perfil_grupo, primer_ingreso, ultimo_ingreso) VALUES (@c, @n, @e, 'ninguno', @g, @a, @a);", c);
            k.Parameters.Add("@c", SqlDbType.NVarChar, 128).Value = cuenta;
            k.Parameters.Add("@n", SqlDbType.NVarChar, 200).Value = (object?)nombre ?? DBNull.Value;
            k.Parameters.Add("@e", SqlDbType.NVarChar, 320).Value = (object?)correo ?? DBNull.Value;
            k.Parameters.Add("@g", SqlDbType.VarChar, 20).Value = (object?)grupo ?? DBNull.Value;
            k.Parameters.Add("@a", SqlDbType.DateTime2).Value = DateTime.UtcNow;
            k.ExecuteNonQuery();
        }
        catch { ingresos.TryRemove(cuenta, out _); }   // si falla, se intenta en el próximo pedido; no bloquea la entrada
    }

    /* Lista para la página «Usuarios y permisos». */
    public JsonObject Lista()
    {
        using var c = Abrir();
        var personas = new JsonArray();
        using (var k = new SqlCommand(@"SELECT cuenta, nombre, correo, perfil, perfil_grupo, primer_ingreso, ultimo_ingreso, modificado, modificado_por
                                         FROM acceso.persona ORDER BY CASE perfil WHEN 'administrador' THEN 0 WHEN 'tecnico' THEN 1 ELSE 2 END, ISNULL(nombre, cuenta)", c))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
            {
                var cuenta = rd.GetString(0);
                string? S(int i) => rd.IsDBNull(i) ? null : rd.GetValue(i) is DateTime d ? Fecha.Texto(d) : rd.GetString(i);
                personas.Add(new JsonObject
                {
                    ["cuenta"] = cuenta, ["nombre"] = S(1), ["correo"] = S(2), ["perfil"] = rd.GetString(3), ["perfil_grupo"] = S(4),
                    ["owner"] = EsOwner(cuenta), ["primer_ingreso"] = S(5), ["ultimo_ingreso"] = S(6), ["modificado"] = S(7), ["modificado_por"] = S(8),
                });
            }
        var cambios = new JsonArray();
        using (var k = new SqlCommand("SELECT TOP 50 cuando, por, cuenta, antes, despues, nota FROM acceso.cambio ORDER BY id DESC", c))
        using (var rd = k.ExecuteReader())
            while (rd.Read())
                cambios.Add(new JsonObject
                {
                    ["cuando"] = Fecha.Texto(rd.GetDateTime(0)), ["por"] = rd.IsDBNull(1) ? null : rd.GetString(1), ["cuenta"] = rd.GetString(2),
                    ["antes"] = rd.IsDBNull(3) ? null : rd.GetString(3), ["despues"] = rd.IsDBNull(4) ? null : rd.GetString(4), ["nota"] = rd.IsDBNull(5) ? null : rd.GetString(5),
                });
        return new JsonObject
        {
            ["personas"] = personas, ["cambios"] = cambios,
            ["owners"] = new JsonArray(owners.Select(o => (JsonNode)JsonValue.Create(Corta(o))).ToArray()),
            ["grupos"] = new JsonObject { ["administradores"] = cfg.GrupoAdministradores, ["tecnicos"] = cfg.GrupoTecnicos },
        };
    }

    /* Cambia el perfil de una persona (la agrega si todavía no entró). Devuelve el error, o null si está bien. */
    public string? Cambiar(string cuenta, string nivel, Perfil quien, string porTexto, string? nombre)
    {
        cuenta = Corta(cuenta);
        if (!RxCuenta.IsMatch(cuenta)) return "Escriba una cuenta de Windows válida (letras, números, punto, guion).";
        if (!Niveles.Contains(nivel)) return "El perfil debe ser administrador, técnico o ninguno.";
        if (!quien.Admin) return "Solo los administradores cambian perfiles.";
        if (EsOwner(cuenta)) return "El Owner está en la configuración del servidor: su perfil no se cambia aquí.";
        string? actual, nombreActual, correo;
        using (var c = Abrir())
        {
            using (var k = new SqlCommand("SELECT perfil, nombre, correo FROM acceso.persona WHERE cuenta = @c", c))
            {
                k.Parameters.Add("@c", SqlDbType.NVarChar, 128).Value = cuenta;
                using var rd = k.ExecuteReader();
                if (rd.Read()) { actual = rd.GetString(0); nombreActual = rd.IsDBNull(1) ? null : rd.GetString(1); correo = rd.IsDBNull(2) ? null : rd.GetString(2); }
                else { actual = null; nombreActual = null; correo = null; }
            }
            if ((nivel == "administrador" || actual == "administrador") && !quien.Owner) return "Solo el Owner asigna o quita administradores.";
            if (actual == nivel && string.IsNullOrWhiteSpace(nombre)) return null;
            if (cuenta == quien.Cuenta && Rango(nivel) < Rango(actual)) return "No puede bajarse su propio perfil.";
            using var t = c.BeginTransaction();
            using (var k = new SqlCommand(@"
                UPDATE acceso.persona SET perfil = @p, nombre = ISNULL(@n, nombre), modificado = @a, modificado_por = @por WHERE cuenta = @c;
                IF @@ROWCOUNT = 0 INSERT INTO acceso.persona (cuenta, nombre, correo, perfil, modificado, modificado_por) VALUES (@c, ISNULL(@n, @c), @e, @p, @a, @por);
                INSERT INTO acceso.cambio (cuando, por, cuenta, antes, despues) VALUES (@a, @por, @c, @ant, @p);", c, t))
            {
                k.Parameters.Add("@c", SqlDbType.NVarChar, 128).Value = cuenta;
                k.Parameters.Add("@p", SqlDbType.VarChar, 20).Value = nivel;
                k.Parameters.Add("@n", SqlDbType.NVarChar, 200).Value = string.IsNullOrWhiteSpace(nombre) ? DBNull.Value : nombre.Trim();
                k.Parameters.Add("@e", SqlDbType.NVarChar, 320).Value = (object?)correo ?? DBNull.Value;
                k.Parameters.Add("@a", SqlDbType.DateTime2).Value = DateTime.UtcNow;
                k.Parameters.Add("@por", SqlDbType.NVarChar, 200).Value = porTexto;
                k.Parameters.Add("@ant", SqlDbType.VarChar, 20).Value = (object?)actual ?? DBNull.Value;
                k.ExecuteNonQuery();
            }
            t.Commit();
            nombreActual = string.IsNullOrWhiteSpace(nombre) ? nombreActual : nombre.Trim();
        }
        cache.TryRemove(cuenta, out _);
        AlCambiar?.Invoke(cuenta, nombreActual, correo, nivel);
        return null;
    }

    /* Correos de los administradores de la lista (para la página del Taller, que reconoce a sus administradores por correo). */
    public List<string> CorreosAdministradores(string dominio)
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT cuenta, correo FROM acceso.persona WHERE perfil = 'administrador'", c);
        var l = new List<string>(); using var rd = k.ExecuteReader();
        while (rd.Read()) l.Add((rd.IsDBNull(1) ? rd.GetString(0) + "@" + dominio : rd.GetString(1)).ToLowerInvariant());
        return l;
    }

    public List<(string cuenta, string? nombre, string? correo, string perfil)> Todos()
    {
        using var c = Abrir();
        using var k = new SqlCommand("SELECT cuenta, nombre, correo, perfil FROM acceso.persona", c);
        var l = new List<(string, string?, string?, string)>(); using var rd = k.ExecuteReader();
        while (rd.Read()) l.Add((rd.GetString(0), rd.IsDBNull(1) ? null : rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2), rd.GetString(3)));
        return l;
    }

    /* Carga inicial, una sola vez (lista vacía): los administradores de la lista anterior (p3_config/admins), las personas que ya usaron
       el Taller y los usuarios del Gestor CT con su rol. Devuelve cuántas personas cargó. */
    public int Sembrar(IEnumerable<(string cuenta, string? nombre, string? correo, string perfil, string origen)> deModulos, string dominio)
    {
        using var c = Abrir();
        using (var k = new SqlCommand("SELECT COUNT(*) FROM acceso.persona WHERE perfil <> 'ninguno' OR modificado IS NOT NULL", c))
            if ((int)k.ExecuteScalar()! > 0) return 0;
        var personas = new Dictionary<string, (string? nombre, string? correo, string perfil, string origen)>();
        void Poner(string cuenta, string? nombre, string? correo, string perfil, string origen)
        {
            cuenta = Corta(cuenta); if (!RxCuenta.IsMatch(cuenta)) return;
            var x = personas.TryGetValue(cuenta, out var p) ? p : (null, null, "ninguno", origen);
            personas[cuenta] = (x.nombre ?? nombre, x.correo ?? correo, Rango(perfil) > Rango(x.perfil) ? perfil : x.perfil, Rango(perfil) > Rango(x.perfil) ? origen : x.origen);
        }
        // Personas que ya entraron al Taller o al Gestor de Tags.
        var porUid = new Dictionary<string, string>();
        using (var k = new SqlCommand("SELECT uid, cuenta, nombre, correo FROM gestion.usuarios", c))
        using (var rd = k.ExecuteReader())
            while (rd.Read()) { porUid[rd.GetString(0)] = rd.GetString(1); Poner(rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3), "ninguno", "Taller"); }
        // Administradores de la lista anterior (correos y uids).
        using (var k = new SqlCommand("SELECT data FROM gestion.docs WHERE col = 'p3_config' AND id = 'admins'", c))
            if (k.ExecuteScalar() is string json && JsonNode.Parse(json) is JsonObject o)
            {
                foreach (var e in (o["emails"] as JsonArray ?? new()).Select(x => (string?)x).Where(x => x != null)) Poner(e!, null, e, "administrador", "lista anterior de administradores");
                foreach (var u in (o["uids"] as JsonArray ?? new()).Select(x => (string?)x).Where(x => x != null && porUid.ContainsKey(x!))) Poner(porUid[u!], null, null, "administrador", "lista anterior de administradores");
            }
        foreach (var m in deModulos) Poner(m.cuenta, m.nombre, m.correo, m.perfil, m.origen);
        using var t = c.BeginTransaction();
        foreach (var (cuenta, p) in personas)
        {
            if (EsOwner(cuenta)) continue;
            using var k = new SqlCommand(@"
                UPDATE acceso.persona SET perfil = @p, nombre = ISNULL(nombre, @n), correo = ISNULL(correo, @e), modificado = @a, modificado_por = 'carga inicial' WHERE cuenta = @c;
                IF @@ROWCOUNT = 0 INSERT INTO acceso.persona (cuenta, nombre, correo, perfil, modificado, modificado_por) VALUES (@c, ISNULL(@n, @c), @e, @p, @a, 'carga inicial');
                INSERT INTO acceso.cambio (cuando, por, cuenta, antes, despues, nota) VALUES (@a, 'carga inicial', @c, NULL, @p, @o);", c, t);
            k.Parameters.Add("@c", SqlDbType.NVarChar, 128).Value = cuenta;
            k.Parameters.Add("@n", SqlDbType.NVarChar, 200).Value = (object?)p.nombre ?? DBNull.Value;
            k.Parameters.Add("@e", SqlDbType.NVarChar, 320).Value = (object?)(p.correo ?? cuenta + "@" + dominio) ?? DBNull.Value;
            k.Parameters.Add("@p", SqlDbType.VarChar, 20).Value = p.perfil;
            k.Parameters.Add("@a", SqlDbType.DateTime2).Value = DateTime.UtcNow;
            k.Parameters.Add("@o", SqlDbType.NVarChar, 400).Value = "Desde: " + p.origen;
            k.ExecuteNonQuery();
        }
        t.Commit();
        cache.Clear();
        return personas.Count;
    }
}
