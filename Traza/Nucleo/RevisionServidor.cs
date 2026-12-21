// TRAZA · Traza.exe revisar-servidor [--en-marcha]  (21-12-2026)
// Dice si el equipo donde está instalado TRAZA tiene todo lo que necesita, con lo que hay que corregir. Sirve en la PC del responsable y en
// el servidor de TI. No cambia nada: solo lee, y en las carpetas escribe y borra un archivo propio para comprobar el permiso.
// Conviene correrlo con la cuenta de servicio, porque los permisos son por cuenta.
// --en-marcha: TRAZA ya está corriendo; entra a su página con la cuenta actual (certificado, identidad de Windows y consulta a sí misma).
using System.Net;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Data.SqlClient;

public static class RevisionServidor
{
    static readonly string[] Bases = ["Gestor", "GestorCT", "GestorCP"];
    static int fallas, avisos;
    static void Bien(string q, string m) => Console.WriteLine($"  OK     {q}: {m}");
    static void Aviso(string q, string m) { avisos++; Console.WriteLine($"  AVISO  {q}: {m}"); }
    static void Falla(string q, string m) { fallas++; Console.WriteLine($"  FALLA  {q}: {m}"); }
    static async Task Paso(string q, Func<Task> f) { try { await f(); } catch (Exception e) { Falla(q, e.Message.Split('\r', '\n')[0]); } }

    public static bool BasesDePrueba(IConfiguration c) => Bases.Any(b => (c[b + ":ConexionSql"] ?? "").Contains("_prueba", StringComparison.OrdinalIgnoreCase));

    public static async Task<int> Ejecutar(IConfiguration c, string entorno, Func<string, string> abs, HistorianCfg hcfg, bool enMarcha)
    {
        fallas = avisos = 0;
        Console.WriteLine($"TRAZA · revisión de {Environment.MachineName} con la cuenta {Environment.UserDomainName}\\{Environment.UserName} · entorno {entorno}\n");

        Console.WriteLine("Configuración");
        // La configuración se lee de la carpeta desde donde se ejecuta: desde otra se revisaría (o se cargaría) otra instalación.
        var raiz = Path.TrimEndingDirectorySeparator(abs("."));
        if (string.Equals(raiz, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), StringComparison.OrdinalIgnoreCase)) Bien("Carpeta", raiz); else Falla("Carpeta", $"se está leyendo la configuración de {raiz}. Ejecute el comando dentro de {AppContext.BaseDirectory}");
        if (entorno == "Produccion") Bien("Entorno", "Produccion"); else Falla("Entorno", $"es «{entorno}»: defina ASPNETCORE_ENVIRONMENT = Produccion, o TRAZA usará los valores de desarrollo.");
        var faltan = c.AsEnumerable().Where(x => x.Value is { } v && v.Contains('<') && v.Contains('>')).Select(x => x.Key).ToList();
        if (faltan.Count > 0) Falla("Valores sin llenar", string.Join(", ", faltan));
        if (string.Equals(c["Gestor:Autenticacion"], "Windows", StringComparison.OrdinalIgnoreCase)) Bien("Identidad", "cuentas de Windows"); else Falla("Identidad", "Gestor:Autenticacion debe ser «Windows».");
        if (BasesDePrueba(c)) Falla("Bases", "apuntan a las bases de prueba.");
        foreach (var m in new[] { "GestorCT", "GestorCP" }) if (c.GetValue<bool>(m + ":PermitirAprobarSimuladas")) Falla(m, "PermitirAprobarSimuladas debe ser false en producción.");
        if (TimeZoneInfo.Local.BaseUtcOffset == TimeSpan.FromHours(-6)) Bien("Hora", $"{TimeZoneInfo.Local.Id}, {DateTime.Now:yyyy-MM-dd HH:mm}"); else Falla("Hora", $"la zona horaria es {TimeZoneInfo.Local.Id}; debe ser la de Costa Rica (UTC-6): las fechas de los informes salen de este reloj.");

        Console.WriteLine("\nBases de datos");
        foreach (var b in Bases) await Paso(b, () => Base(b, c[b + ":ConexionSql"] ?? ""));

        Console.WriteLine("\nHISTORIAN03 (solo lectura)");
        if (!hcfg.Activo) Aviso("Conexión", "desactivada (Gestor:Historian:Activo = false).");
        else await Paso("Conexión", async () =>
        {
            var gob = new Gobernador(hcfg, AppContext.BaseDirectory);
            if (await RevisionCatalogo.Responde(hcfg, gob, CancellationToken.None)) Bien("Conexión", gob.Origen + " responde"); else Falla("Conexión", gob.Origen + " no responde (puerto TCP 1433 o red).");
        });

        Console.WriteLine("\nCarpetas y disco");
        var rep = abs(c["GestorCT:Reportes"] is { Length: > 0 } r ? r : "datos/reportes"); var resp = abs(c["Gestor:Respaldos"] ?? "datos/respaldos");
        foreach (var (q, d) in new[] { ("Respaldos de tags", resp), ("Respaldos de temperatura", abs(c["GestorCT:Respaldos"] ?? "datos/respaldos")), ("Respaldos de presión", abs(c["GestorCP:Respaldos"] ?? "datos/cp/respaldos")),
            ("Informes", rep), ("Documentos de las rondas", c["Documentos:Carpeta"] is { Length: > 0 } dc ? abs(dc) : Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(rep)!)!, "documentos_rondas")),
            ("Trazabilidad, pendientes", abs(c["Trazabilidad:Carpeta"] is { Length: > 0 } tc ? tc : "datos/trazabilidad")),
            ("Trazabilidad, copia", c["Trazabilidad:Copia"] is { Length: > 0 } tp ? abs(tp) : Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(resp.TrimEnd('/', '\\'))!)!, "trazabilidad")) })
            await Paso(q, async () =>
            {
                // Si la carpeta no existe se prueba la que la contendría: TRAZA la crea al arrancar.
                var x = d; while (!Directory.Exists(x)) x = Path.GetDirectoryName(x) ?? throw new DirectoryNotFoundException($"no existe la unidad o la carpeta de red de {d}");
                var f = Path.Combine(x, $".traza_revision_{Guid.NewGuid():N}.tmp"); await File.WriteAllTextAsync(f, "x"); File.Delete(f);
                Bien(q, d + (x == d ? "" : " (se creará)"));
            });
        await Paso("Espacio", () =>
        {
            var u = new DriveInfo(Path.GetPathRoot(AppContext.BaseDirectory)!); var gb = u.AvailableFreeSpace / 1e9;
            if (gb < 10) Aviso("Espacio", $"quedan {gb:0.0} GB en {u.Name}"); else Bien("Espacio", $"{gb:0} GB libres en {u.Name}"); return Task.CompletedTask;
        });

        Console.WriteLine("\nInformes PDF");
        await Paso("PDF", async () =>
        {
            var tmp = Path.Combine(Path.GetTempPath(), "traza_revision_pdf"); using var lf = LoggerFactory.Create(_ => { });
            try
            {
                var pdf = new GestorCT.Pdf(c["GestorCT:NavegadorPdf"], tmp, lf.CreateLogger("pdf"));
                if (!pdf.Disponible) { Falla("PDF", "no hay Microsoft Edge ni Chrome en este equipo."); return; }
                var b = await pdf.Convertir("<!doctype html><meta charset=utf-8><p>Prueba de TRAZA</p>"); Bien("PDF", $"generado con {pdf.Navegador} ({b.Length / 1024} KB)");
            }
            finally { try { Directory.Delete(tmp, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
        });

        Console.WriteLine("\nDirección y certificado");
        var puntos = c.GetSection("Kestrel:Endpoints").GetChildren().ToList();
        var dirs = puntos.Count > 0 ? puntos.Select(p => p["Url"] ?? "").ToList() : (c["Urls"] ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
        foreach (var p in puntos.Where(p => (p["Url"] ?? "").StartsWith("https", StringComparison.OrdinalIgnoreCase))) await Paso("Certificado", () => { Certificado(p); return Task.CompletedTask; });
        foreach (var d in dirs)
        {
            var local = d.Contains("//localhost", StringComparison.OrdinalIgnoreCase) || d.Contains("//127.0.0.1");
            if (local || d.StartsWith("https", StringComparison.OrdinalIgnoreCase)) Bien("Escucha", d + (local ? " (solo desde este equipo)" : "")); else Falla("Escucha", d + " está abierta a la red sin HTTPS.");
        }
        foreach (var m in new[] { "GestorCT", "GestorCP" })
        {
            var u = (c[m + ":GestorTags:Url"] ?? "").TrimEnd('/');
            if (!u.Contains("//localhost", StringComparison.OrdinalIgnoreCase)) Aviso(m, $"lee los tags de {u}. Si es el nombre DNS de este mismo servidor, Windows suele rechazarlo; use la dirección http://localhost.");
            else if (dirs.Count > 0 && !dirs.Any(d => string.Equals(d.TrimEnd('/'), u, StringComparison.OrdinalIgnoreCase))) Falla(m, $"lee los tags de {u}, pero TRAZA no escucha ahí.");
        }

        Console.WriteLine("\nCorreo y SharePoint");
        var nube = await Microsoft365.Probar(c, null); if (nube != 0) fallas++;

        if (enMarcha)
        {
            Console.WriteLine("\nTRAZA en marcha");
            using var h = new HttpClient(new HttpClientHandler { UseDefaultCredentials = true }) { Timeout = TimeSpan.FromSeconds(20) };
            var publica = c["Gestor:Calibraciones"] is { Length: > 3 } pub && Uri.TryCreate(pub, UriKind.Absolute, out var up) ? up.GetLeftPart(UriPartial.Authority) : null;
            foreach (var u in new[] { c["GestorCT:GestorTags:Url"]?.TrimEnd('/'), publica }.OfType<string>().Distinct())
                await Paso(u, async () =>
                {
                    using var x = await h.GetAsync(u + "/api/v1/tags?unidad=bar");
                    if (x.IsSuccessStatusCode) Bien(u, "responde y reconoce la cuenta de Windows");
                    else Falla(u, x.StatusCode == HttpStatusCode.Unauthorized ? "no reconoce la cuenta de Windows (falta el SPN de la cuenta de servicio, o se pide por el nombre DNS desde el mismo servidor)." : $"responde {(int)x.StatusCode}");
                });
        }
        Console.WriteLine($"\n{(fallas == 0 ? "Listo" : "Falta corregir")}: {fallas} fallas, {avisos} avisos.");
        return fallas == 0 ? 0 : 1;
    }

    static async Task Base(string clave, string cs)
    {
        if (cs.Length == 0) { Falla(clave, "falta la conexión."); return; }
        var b = new SqlConnectionStringBuilder(cs) { ConnectTimeout = 10 }; var q = b.InitialCatalog;
        await using var x = new SqlConnection(b.ConnectionString); await x.OpenAsync();
        await using var k = new SqlCommand("SELECT CAST(SERVERPROPERTY('ProductMajorVersion') AS int), CAST(SERVERPROPERTY('Edition') AS nvarchar(100)), IS_ROLEMEMBER('db_owner'), (SELECT COUNT(*) FROM sys.tables), (SELECT encrypt_option FROM sys.dm_exec_connections WHERE session_id = @@SPID)", x);
        SqlDataReader r;
        try { r = await k.ExecuteReaderAsync(); }
        catch (SqlException) { k.CommandText = k.CommandText.Replace("(SELECT encrypt_option FROM sys.dm_exec_connections WHERE session_id = @@SPID)", "'?'"); r = await k.ExecuteReaderAsync(); }   // sin permiso para ver la conexión
        await using (r)
        {
            await r.ReadAsync(); int ver = r.GetInt32(0), tablas = r.GetInt32(3); var ed = r.GetString(1); var dueno = !r.IsDBNull(2) && r.GetInt32(2) == 1; var cif = r.GetString(4);
            if (ver < 16) Falla(q, $"SQL Server versión {ver}: se necesita 2022 (16) o posterior, por el registro de actividad.");
            else if (!dueno) Falla(q, "la cuenta no es db_owner: TRAZA no podrá actualizar sus tablas.");
            else Bien(q, $"{b.DataSource}, {ed}, {(tablas == 0 ? "vacía" : tablas + " tablas")}");
            if (ed.Contains("Express", StringComparison.OrdinalIgnoreCase)) Aviso(q, "SQL Server Express limita cada base a 10 GB.");
            if (cif == "FALSE" && b.DataSource.Split('\\', ',')[0].ToLowerInvariant() is var s && s is not ("localhost" or "." or "(local)") && !s.Equals(Environment.MachineName, StringComparison.OrdinalIgnoreCase))
                Aviso(q, "la conexión a SQL Server va por la red sin cifrar (Encrypt=true).");
        }
    }

    static void Certificado(IConfigurationSection p)
    {
        var s = p["Certificate:Subject"] ?? ""; if (s.Length == 0) { Aviso("Certificado", p["Certificate:Path"] is { Length: > 0 } f ? "se usa el archivo " + f : "no se indicó cuál usar."); return; }
        var lugar = Enum.TryParse<StoreLocation>(p["Certificate:Location"], true, out var l) ? l : StoreLocation.CurrentUser;
        using var st = new X509Store(p["Certificate:Store"] ?? "My", lugar); st.Open(OpenFlags.ReadOnly);
        var cert = st.Certificates.Find(X509FindType.FindBySubjectName, s, false).OrderByDescending(x => x.NotAfter).FirstOrDefault();
        if (cert == null) { Falla("Certificado", $"no hay uno a nombre de {s} en {lugar}\\My."); return; }
        try { using var k = cert.GetRSAPrivateKey() ?? (IDisposable?)cert.GetECDsaPrivateKey(); if (k == null) { Falla("Certificado", "no tiene llave privada, o la cuenta no puede leerla."); return; } }
        catch (System.Security.Cryptography.CryptographicException) { Falla("Certificado", "la cuenta no puede leer su llave privada: dele permiso de lectura."); return; }
        if (cert.NotAfter < DateTime.Now) Falla("Certificado", $"venció el {cert.NotAfter:yyyy-MM-dd}.");
        else if (cert.NotAfter < DateTime.Now.AddDays(45)) Aviso("Certificado", $"vence el {cert.NotAfter:yyyy-MM-dd}.");
        else Bien("Certificado", $"{s}, vigente hasta {cert.NotAfter:yyyy-MM-dd}");
        if (cert.NotAfter >= DateTime.Now && st.Certificates.Find(X509FindType.FindBySubjectName, s, true).Count == 0)
        {
            const string m = "Windows no confía en él en este equipo";
            if (p.GetValue<bool>("Certificate:AllowInvalid")) Aviso("Certificado", m + "; las Estaciones tampoco lo aceptarán."); else Falla("Certificado", m + " y TRAZA no arrancará: instale la autoridad que lo emitió.");
        }
        else if (!cert.MatchesHostname(s)) Aviso("Certificado", $"no cubre el nombre {s}.");
    }
}
