// Gestor de Tags · base en SQL Server (Express en la PC, o la instancia de TI más adelante).
// Etapa 1 de la arquitectura: guarda lo mismo que AlmacenSqlite y responde igual. Esquemas:
//   gestion   documentos de la página (docs), bitácora (cambios) y usuarios
//   catalogo  ID estable de cada tag (tag: TG-000123)
//   operacion versión del esquema
//   ingesta, series: se crean vacíos; se llenan en las etapas 2 a 5.
// Solo T-SQL compatible con SQL Server 2017 (nivel de compatibilidad 140), para poder mudarla a cualquier instancia.
// NUNCA apunta a HISTORIAN03: el constructor lo rechaza.
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

public sealed class AlmacenSqlServer : IAlmacen
{
    const string Bin = "COLLATE Latin1_General_100_BIN2";   // rutas e IDs se comparan exacto, como en SQLite
    readonly string cs; readonly SemaphoreSlim wlock = new(1, 1);
    public string Descripcion { get; }

    public AlmacenSqlServer(string conexion)
    {
        if (string.IsNullOrWhiteSpace(conexion)) throw new InvalidOperationException("Falta Gestor:ConexionSql.");
        var b = new SqlConnectionStringBuilder(conexion);
        var db = b.InitialCatalog;
        if (b.DataSource.Contains("HISTORIAN", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("La base del Gestor no puede estar en un servidor del Historian: " + b.DataSource);
        if (!Regex.IsMatch(db ?? "", "^[A-Za-z][A-Za-z0-9_]{0,63}$") || new[] { "master", "model", "msdb", "tempdb", "Runtime", "Holding" }.Contains(db, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("Nombre de base no válido para el Gestor: '" + db + "'.");
        if (string.IsNullOrEmpty(b.ApplicationName) || b.ApplicationName.StartsWith("Core Microsoft SqlClient", StringComparison.Ordinal)) b.ApplicationName = "GestorTags";
        cs = b.ConnectionString;
        Descripcion = $"SQL Server {b.DataSource} / {db}";
        CrearBase(b, db!);
        Esquema();
        AsignarIds();
    }

    static void CrearBase(SqlConnectionStringBuilder b, string db)
    {
        var mb = new SqlConnectionStringBuilder(b.ConnectionString) { InitialCatalog = "master" };
        using var c = new SqlConnection(mb.ConnectionString); c.Open();
        Exec(c, null, $@"IF DB_ID(N'{db}') IS NULL
            BEGIN
              CREATE DATABASE [{db}] COLLATE Modern_Spanish_CI_AS;
              ALTER DATABASE [{db}] SET RECOVERY SIMPLE;
              ALTER DATABASE [{db}] SET COMPATIBILITY_LEVEL = 140;
            END;
            IF (SELECT snapshot_isolation_state FROM sys.databases WHERE name = N'{db}') = 0
              ALTER DATABASE [{db}] SET ALLOW_SNAPSHOT_ISOLATION ON;
            -- Express crea las bases con AUTO_CLOSE: cerraría y reabriría la base en cada pedido.
            IF (SELECT is_auto_close_on FROM sys.databases WHERE name = N'{db}') = 1
              ALTER DATABASE [{db}] SET AUTO_CLOSE OFF;");
    }

    /* Migraciones del esquema: cada versión se aplica una sola vez y queda anotada en operacion.version_esquema. */
    void Esquema()
    {
        using var c = Open();
        Exec(c, null, @"IF SCHEMA_ID('operacion') IS NULL EXEC('CREATE SCHEMA operacion');
            IF OBJECT_ID('operacion.version_esquema') IS NULL
              CREATE TABLE operacion.version_esquema (version int NOT NULL CONSTRAINT PK_version_esquema PRIMARY KEY,
                aplicado datetime2(3) NOT NULL CONSTRAINT DF_version_esquema_aplicado DEFAULT SYSUTCDATETIME(), descripcion nvarchar(200) NOT NULL);");
        int actual; using (var k = new SqlCommand("SELECT ISNULL(MAX(version),0) FROM operacion.version_esquema", c)) actual = (int)k.ExecuteScalar()!;
        if (actual < 1)
        {
            using var t = c.BeginTransaction();
            Exec(c, t, $@"
                IF SCHEMA_ID('gestion') IS NULL EXEC('CREATE SCHEMA gestion');
                IF SCHEMA_ID('catalogo') IS NULL EXEC('CREATE SCHEMA catalogo');
                IF SCHEMA_ID('ingesta') IS NULL EXEC('CREATE SCHEMA ingesta');
                IF SCHEMA_ID('series') IS NULL EXEC('CREATE SCHEMA series');
                CREATE TABLE gestion.cambios (
                  seq bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_cambios PRIMARY KEY,
                  col varchar(1000) {Bin} NOT NULL, id varchar(200) {Bin} NOT NULL,
                  tipo varchar(20) NOT NULL, at datetime2(3) NOT NULL, [by] nvarchar(200) NULL);
                CREATE TABLE gestion.docs (
                  n bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_docs PRIMARY KEY,
                  col varchar(1000) {Bin} NOT NULL, id varchar(200) {Bin} NOT NULL,
                  data nvarchar(max) NOT NULL CONSTRAINT CK_docs_json CHECK (ISJSON(data) = 1),
                  seq bigint NOT NULL, at datetime2(3) NOT NULL, [by] nvarchar(200) NULL,
                  CONSTRAINT UQ_docs UNIQUE (col, id));
                CREATE TABLE gestion.usuarios (
                  uid varchar(100) {Bin} NOT NULL CONSTRAINT PK_usuarios PRIMARY KEY,
                  cuenta nvarchar(200) NOT NULL, correo nvarchar(320) NULL, nombre nvarchar(200) NULL,
                  primera datetime2(3) NULL, ultima datetime2(3) NULL);
                CREATE TABLE catalogo.tag (
                  num int NOT NULL CONSTRAINT PK_tag PRIMARY KEY,
                  tid varchar(12) {Bin} NOT NULL CONSTRAINT UQ_tag_tid UNIQUE,
                  col varchar(1000) {Bin} NOT NULL, doc varchar(200) {Bin} NOT NULL,
                  asignado datetime2(3) NOT NULL,
                  CONSTRAINT UQ_tag_doc UNIQUE (col, doc));
                INSERT INTO operacion.version_esquema (version, descripcion) VALUES (1, N'Etapa 1: documentos, bitácora, usuarios e IDs de tag');");
            t.Commit();
        }
    }

    SqlConnection Open() { var c = new SqlConnection(cs); c.Open(); return c; }
    static void Exec(SqlConnection c, SqlTransaction? t, string sql) { using var k = new SqlCommand(sql, c, t) { CommandTimeout = 120 }; k.ExecuteNonQuery(); }
    static SqlCommand Cmd(SqlConnection c, SqlTransaction? t, string sql) => new(sql, c, t) { CommandTimeout = 60 };
    /* Tipos explícitos: un nvarchar contra una columna varchar obliga a recorrer el índice. */
    static void PCol(SqlCommand k, string n, string v) => k.Parameters.Add(n, SqlDbType.VarChar, 1000).Value = v;
    static void PId(SqlCommand k, string n, string v) => k.Parameters.Add(n, SqlDbType.VarChar, 200).Value = v;
    static void PTexto(SqlCommand k, string n, string? v, int size = 200) => k.Parameters.Add(n, SqlDbType.NVarChar, size).Value = (object?)v ?? DBNull.Value;
    static void PFecha(SqlCommand k, string n, DateTime? v) => k.Parameters.Add(n, SqlDbType.DateTime2).Value = (object?)v ?? DBNull.Value;
    static long MaxSeq(SqlConnection c, SqlTransaction? t) { using var k = Cmd(c, t, "SELECT ISNULL(MAX(seq),0) FROM gestion.cambios"); return (long)k.ExecuteScalar()!; }

    /* ID estable de cada tag: mismo criterio y mismo orden que la versión SQLite (colección e ID en orden binario). */
    public int AsignarIds()
    {
        wlock.Wait();
        try { using var c = Open(); using var t = c.BeginTransaction(); var n = AsignarIds(c, t, null, null); t.Commit(); return n; }
        finally { wlock.Release(); }
    }
    static int AsignarIds(SqlConnection c, SqlTransaction t, string? col, string? id)
    {
        var nuevos = new List<(string col, string id)>();
        using (var k = Cmd(c, t, @"SELECT d.col, d.id, d.data FROM gestion.docs d
                WHERE d.col LIKE 'p3[_]%' AND NOT EXISTS (SELECT 1 FROM catalogo.tag x WHERE x.col = d.col AND x.doc = d.id)" +
                (col != null ? " AND d.col = @c AND d.id = @i" : "")))
        {
            if (col != null) { PCol(k, "@c", col); PId(k, "@i", id!); }
            using var rd = k.ExecuteReader();
            while (rd.Read()) if (ReglasTag.EsTag(rd.GetString(0), rd.GetString(2))) nuevos.Add((rd.GetString(0), rd.GetString(1)));
        }
        if (nuevos.Count == 0) return 0;
        nuevos.Sort((a, b) => { var x = string.CompareOrdinal(a.col, b.col); return x != 0 ? x : string.CompareOrdinal(a.id, b.id); });
        int n; using (var k = Cmd(c, t, "SELECT ISNULL(MAX(num),0) FROM catalogo.tag WITH (UPDLOCK, HOLDLOCK)")) n = (int)k.ExecuteScalar()!;
        var ahora = DateTime.UtcNow;
        using var ins = Cmd(c, t, "INSERT INTO catalogo.tag (num, tid, col, doc, asignado) VALUES (@n, @t, @c, @d, @a)");
        var pn = ins.Parameters.Add("@n", SqlDbType.Int); var pt = ins.Parameters.Add("@t", SqlDbType.VarChar, 12);
        var pc = ins.Parameters.Add("@c", SqlDbType.VarChar, 1000); var pd = ins.Parameters.Add("@d", SqlDbType.VarChar, 200);
        ins.Parameters.Add("@a", SqlDbType.DateTime2).Value = ahora;
        foreach (var (cc, dd) in nuevos) { n++; pn.Value = n; pt.Value = string.Format(ReglasTag.FormatoId, n); pc.Value = cc; pd.Value = dd; ins.ExecuteNonQuery(); }
        return nuevos.Count;
    }

    public List<TagApi> TagsApi(string? tid)
    {
        using var c = Open();
        using var k = Cmd(c, null, "SELECT t.tid, t.col, t.doc, d.data FROM catalogo.tag t LEFT JOIN gestion.docs d ON d.col = t.col AND d.id = t.doc" +
            (tid != null ? " WHERE t.tid = @t" : "") + " ORDER BY t.num");
        if (tid != null) k.Parameters.Add("@t", SqlDbType.VarChar, 12).Value = tid;
        var r = new List<TagApi>(); using var rd = k.ExecuteReader();
        while (rd.Read()) r.Add(ReglasTag.Construir(rd.GetString(0), rd.GetString(1), rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3)));
        return r;
    }

    /* Lecturas en instantánea: el número de secuencia y los documentos salen del mismo momento. */
    public (long seq, List<DocRow> docs) List(string col)
    {
        using var c = Open(); using var t = c.BeginTransaction(IsolationLevel.Snapshot);
        var seq = MaxSeq(c, t); var r = new List<DocRow>();
        using (var k = Cmd(c, t, "SELECT id, seq, data FROM gestion.docs WHERE col = @c ORDER BY id"))   // mismo orden que SQLite
        {
            PCol(k, "@c", col);
            using var rd = k.ExecuteReader(); while (rd.Read()) r.Add(new DocRow(rd.GetString(0), rd.GetInt64(1), rd.GetString(2)));
        }
        t.Commit(); return (seq, r);
    }
    public (long seq, DocRow? doc) Get(string col, string id)
    {
        using var c = Open(); using var t = c.BeginTransaction(IsolationLevel.Snapshot);
        var seq = MaxSeq(c, t); DocRow? d = null;
        using (var k = Cmd(c, t, "SELECT id, seq, data FROM gestion.docs WHERE col = @c AND id = @i"))
        {
            PCol(k, "@c", col); PId(k, "@i", id);
            using var rd = k.ExecuteReader(); if (rd.Read()) d = new DocRow(rd.GetString(0), rd.GetInt64(1), rd.GetString(2));
        }
        t.Commit(); return (seq, d);
    }

    /* Devuelve el aviso a publicar (null si no había nada que borrar o si update no encontró el documento). */
    public async Task<(long seq, string json)?> Write(string col, string id, string op, JsonObject? body, string by)
    {
        await wlock.WaitAsync();
        try
        {
            using var c = Open(); using var t = c.BeginTransaction();
            string? prev;
            using (var k = Cmd(c, t, "SELECT data FROM gestion.docs WITH (UPDLOCK, HOLDLOCK) WHERE col = @c AND id = @i")) { PCol(k, "@c", col); PId(k, "@i", id); prev = k.ExecuteScalar() as string; }
            if (op == "delete" && prev == null) return null;
            if (op == "update" && prev == null) return null;
            string? data = null;
            if (op == "set") data = body!.ToJsonString();
            else if (op == "update") { var o = (JsonNode.Parse(prev!) as JsonObject) ?? new JsonObject(); foreach (var kv in body!.ToList()) { body.Remove(kv.Key); o[kv.Key] = kv.Value; } data = o.ToJsonString(); }
            var at = DateTime.UtcNow; var tipo = op == "delete" ? "removed" : prev == null ? "added" : "modified";
            long seq;
            using (var k = Cmd(c, t, "INSERT INTO gestion.cambios (col, id, tipo, at, [by]) OUTPUT INSERTED.seq VALUES (@c, @i, @t, @a, @b)"))
            { PCol(k, "@c", col); PId(k, "@i", id); k.Parameters.Add("@t", SqlDbType.VarChar, 20).Value = tipo; PFecha(k, "@a", at); PTexto(k, "@b", by); seq = (long)k.ExecuteScalar()!; }
            using (var k = Cmd(c, t, op == "delete"
                ? "DELETE FROM gestion.docs WHERE col = @c AND id = @i"
                : @"UPDATE gestion.docs SET data = @d, seq = @s, at = @a, [by] = @b WHERE col = @c AND id = @i;
                    IF @@ROWCOUNT = 0 INSERT INTO gestion.docs (col, id, data, seq, at, [by]) VALUES (@c, @i, @d, @s, @a, @b);"))
            {
                PCol(k, "@c", col); PId(k, "@i", id);
                if (op != "delete") { k.Parameters.Add("@d", SqlDbType.NVarChar, -1).Value = data; k.Parameters.Add("@s", SqlDbType.BigInt).Value = seq; PFecha(k, "@a", at); PTexto(k, "@b", by); }
                k.ExecuteNonQuery();
            }
            if (op != "delete") AsignarIds(c, t, col, id);   // un tag nuevo recibe su ID en la misma transacción
            t.Commit();
            var json = "{\"seq\":" + seq + ",\"col\":" + JsonSerializer.Serialize(col) + ",\"id\":" + JsonSerializer.Serialize(id) + ",\"type\":\"" + tipo + "\"" + (data != null ? ",\"data\":" + data : "") + "}";
            return (seq, json);
        }
        finally { wlock.Release(); }
    }

    public void TouchUser(Usuario u)
    {
        using var c = Open();
        using var k = Cmd(c, null, @"UPDATE gestion.usuarios SET cuenta = @c, correo = @e, nombre = @n, ultima = @t WHERE uid = @u;
            IF @@ROWCOUNT = 0 INSERT INTO gestion.usuarios (uid, cuenta, correo, nombre, primera, ultima) VALUES (@u, @c, @e, @n, @t, @t);");
        k.Parameters.Add("@u", SqlDbType.VarChar, 100).Value = u.Uid; PTexto(k, "@c", u.Cuenta); PTexto(k, "@e", u.Correo, 320); PTexto(k, "@n", u.Nombre); PFecha(k, "@t", DateTime.UtcNow);
        k.ExecuteNonQuery();
    }
    public string? UserName(string uid)
    {
        using var c = Open(); using var k = Cmd(c, null, "SELECT nombre FROM gestion.usuarios WHERE uid = @u");
        k.Parameters.Add("@u", SqlDbType.VarChar, 100).Value = uid; return k.ExecuteScalar() as string;
    }

    /* Importa una carpeta exportada de claude.ai (mismo criterio que la versión SQLite). */
    public int Import(string dir, bool replace)
    {
        if (!Directory.Exists(dir)) throw new DirectoryNotFoundException(dir);
        wlock.Wait();
        try
        {
            using var c = Open(); using var t = c.BeginTransaction();
            long count; using (var k = Cmd(c, t, "SELECT COUNT_BIG(*) FROM gestion.docs")) count = (long)k.ExecuteScalar()!;
            if (count > 0 && !replace) throw new InvalidOperationException($"La base ya tiene {count} documentos. Use --reemplazar para borrarlos e importar.");
            if (replace) Exec(c, t, "DELETE FROM gestion.docs; INSERT INTO gestion.cambios (col, id, tipo, at, [by]) VALUES ('*', '*', 'reemplazo', SYSUTCDATETIME(), N'importar');");
            int n = 0;
            foreach (var f in Directory.EnumerateFiles(dir, "*.json", SearchOption.AllDirectories))
            {
                var name = Path.GetFileName(f); if (name.StartsWith('.')) continue;
                var rel = Path.GetRelativePath(dir, Path.GetDirectoryName(f)!).Replace('\\', '/');
                var id = Path.GetFileNameWithoutExtension(f).Replace('@', '~');   // la exportación de claude.ai escribe "~" como "@" en el nombre del archivo
                if (!Paths.ValidCol(rel) || !Paths.ValidId(id)) { Console.WriteLine("  omitido (ruta no válida): " + f); continue; }
                var node = JsonNode.Parse(File.ReadAllText(f, System.Text.Encoding.UTF8)) as JsonObject;
                if (node == null) { Console.WriteLine("  omitido (no es objeto JSON): " + f); continue; }
                var data = node["data"] is JsonObject d && (node.ContainsKey("version") || node.ContainsKey("id")) ? d : node;
                var at = DateTime.UtcNow; long seq;
                using (var k = Cmd(c, t, "INSERT INTO gestion.cambios (col, id, tipo, at, [by]) OUTPUT INSERTED.seq VALUES (@c, @i, 'importado', @a, N'importar')"))
                { PCol(k, "@c", rel); PId(k, "@i", id); PFecha(k, "@a", at); seq = (long)k.ExecuteScalar()!; }
                using (var k = Cmd(c, t, @"UPDATE gestion.docs SET data = @d, seq = @s, at = @a, [by] = N'importar' WHERE col = @c AND id = @i;
                    IF @@ROWCOUNT = 0 INSERT INTO gestion.docs (col, id, data, seq, at, [by]) VALUES (@c, @i, @d, @s, @a, N'importar');"))
                { PCol(k, "@c", rel); PId(k, "@i", id); k.Parameters.Add("@d", SqlDbType.NVarChar, -1).Value = data.ToJsonString(); k.Parameters.Add("@s", SqlDbType.BigInt).Value = seq; PFecha(k, "@a", at); k.ExecuteNonQuery(); }
                n++;
            }
            t.Commit(); return n;
        }
        finally { wlock.Release(); }
    }

    public string DumpJson()
    {
        using var c = Open(); using var k = Cmd(c, null, "SELECT col, id, data FROM gestion.docs ORDER BY col, id");
        using var rd = k.ExecuteReader();
        IEnumerable<(string, string, string)> Filas() { while (rd.Read()) yield return (rd.GetString(0), rd.GetString(1), rd.GetString(2)); }
        return Respaldo.Volcado(Filas());
    }

    public Contenido Leer()
    {
        var r = new Contenido();
        using var c = Open(); using var t = c.BeginTransaction(IsolationLevel.Snapshot);
        using (var k = Cmd(c, t, "SELECT col, id, seq, at, [by], data FROM gestion.docs ORDER BY col, id")) using (var rd = k.ExecuteReader())
            while (rd.Read()) r.Docs.Add(new FilaDoc(rd.GetString(0), rd.GetString(1), rd.GetInt64(2), rd.GetDateTime(3), rd.IsDBNull(4) ? null : rd.GetString(4), rd.GetString(5)));
        using (var k = Cmd(c, t, "SELECT seq, col, id, tipo, at, [by] FROM gestion.cambios ORDER BY seq")) using (var rd = k.ExecuteReader())
            while (rd.Read()) r.Cambios.Add(new FilaCambio(rd.GetInt64(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.GetDateTime(4), rd.IsDBNull(5) ? null : rd.GetString(5)));
        using (var k = Cmd(c, t, "SELECT uid, cuenta, correo, nombre, primera, ultima FROM gestion.usuarios ORDER BY uid")) using (var rd = k.ExecuteReader())
            while (rd.Read()) r.Usuarios.Add(new FilaUsuario(rd.GetString(0), rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3),
                rd.IsDBNull(4) ? null : rd.GetDateTime(4), rd.IsDBNull(5) ? null : rd.GetDateTime(5)));
        using (var k = Cmd(c, t, "SELECT num, tid, col, doc, asignado FROM catalogo.tag ORDER BY num")) using (var rd = k.ExecuteReader())
            while (rd.Read()) r.Tags.Add(new FilaTag(rd.GetInt32(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.GetDateTime(4)));
        t.Commit(); return r;
    }

    /* Carga todo el contenido conservando los números de secuencia y los IDs de tag (carga masiva). */
    public void Cargar(Contenido x, bool reemplazar)
    {
        wlock.Wait();
        try
        {
            using var c = Open(); using var t = c.BeginTransaction();
            long hay; using (var k = Cmd(c, t, "SELECT (SELECT COUNT_BIG(*) FROM gestion.docs) + (SELECT COUNT_BIG(*) FROM gestion.cambios) + (SELECT COUNT_BIG(*) FROM catalogo.tag)")) hay = (long)k.ExecuteScalar()!;
            if (hay > 0 && !reemplazar) throw new InvalidOperationException("La base de SQL Server ya tiene datos. Use --reemplazar para borrarlos y cargar de nuevo.");
            if (reemplazar) Exec(c, t, "DELETE FROM catalogo.tag; DELETE FROM gestion.docs; DELETE FROM gestion.cambios; DELETE FROM gestion.usuarios;");

            var cambios = new DataTable(); cambios.Columns.Add("seq", typeof(long)); cambios.Columns.Add("col"); cambios.Columns.Add("id"); cambios.Columns.Add("tipo"); cambios.Columns.Add("at", typeof(DateTime)); cambios.Columns.Add("by");
            foreach (var r in x.Cambios) cambios.Rows.Add(r.Seq, r.Col, r.Id, r.Tipo, r.At, (object?)r.By ?? DBNull.Value);
            Masivo(c, t, "gestion.cambios", cambios, SqlBulkCopyOptions.KeepIdentity);

            var docs = new DataTable(); docs.Columns.Add("col"); docs.Columns.Add("id"); docs.Columns.Add("data"); docs.Columns.Add("seq", typeof(long)); docs.Columns.Add("at", typeof(DateTime)); docs.Columns.Add("by");
            foreach (var r in x.Docs) docs.Rows.Add(r.Col, r.Id, r.Data, r.Seq, r.At, (object?)r.By ?? DBNull.Value);
            Masivo(c, t, "gestion.docs", docs, SqlBulkCopyOptions.Default);

            var usuarios = new DataTable(); usuarios.Columns.Add("uid"); usuarios.Columns.Add("cuenta"); usuarios.Columns.Add("correo"); usuarios.Columns.Add("nombre"); usuarios.Columns.Add("primera", typeof(DateTime)); usuarios.Columns.Add("ultima", typeof(DateTime));
            foreach (var r in x.Usuarios) usuarios.Rows.Add(r.Uid, r.Cuenta, (object?)r.Correo ?? DBNull.Value, (object?)r.Nombre ?? DBNull.Value, (object?)r.Primera ?? DBNull.Value, (object?)r.Ultima ?? DBNull.Value);
            Masivo(c, t, "gestion.usuarios", usuarios, SqlBulkCopyOptions.Default);

            var tags = new DataTable(); tags.Columns.Add("num", typeof(int)); tags.Columns.Add("tid"); tags.Columns.Add("col"); tags.Columns.Add("doc"); tags.Columns.Add("asignado", typeof(DateTime));
            foreach (var r in x.Tags) tags.Rows.Add(r.Num, r.Tid, r.Col, r.Doc, r.Asignado);
            Masivo(c, t, "catalogo.tag", tags, SqlBulkCopyOptions.Default);
            t.Commit();
        }
        finally { wlock.Release(); }
    }
    static void Masivo(SqlConnection c, SqlTransaction t, string tabla, DataTable dt, SqlBulkCopyOptions o)
    {
        if (dt.Rows.Count == 0) return;
        using var bc = new SqlBulkCopy(c, o | SqlBulkCopyOptions.CheckConstraints, t) { DestinationTableName = tabla, BulkCopyTimeout = 600, BatchSize = 5000 };
        foreach (DataColumn col in dt.Columns) bc.ColumnMappings.Add(col.ColumnName, col.ColumnName);
        bc.WriteToServer(dt);
    }

    /* Respaldo portátil en JSON comprimido: se restaura con "importar-respaldo" en cualquier versión de SQL Server. */
    public string? Respaldar(string dir)
    {
        var f = Path.Combine(dir, $"gestor_{DateTime.Now:yyyyMMdd_HHmm}.json.gz");
        if (File.Exists(f)) return null;
        Respaldo.Escribir(Leer(), f, "SqlServer"); return f;
    }
}
