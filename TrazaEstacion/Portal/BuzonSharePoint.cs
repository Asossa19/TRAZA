// TRAZA Estación · buzón de SharePoint (11-12-2026).
// Cuando la laptop no llega a TRAZA por la red, cada envío (prueba o aviso de descarte) se deja en la carpeta del técnico en SharePoint,
// que OneDrive sincroniza:  ...\DIPE - Documentos\TRAZA\Envios\<cuenta>\pendientes\
//     <banco>_<clase>_<id>.json        el JSON exacto (su SHA-256 es la huella que TRAZA devuelve en el acuse)
//     <banco>_<clase>_<id>.meta.json   quién y qué; se escribe al final (si está, el envío está completo)
// En la PC de TRAZA, el ImportadorSharePoint lo recoge, lo registra por la misma ruta que un envío directo y deja la respuesta en
// ...\Envios\<cuenta>\acuses\<clase>_<id>.acuse.json. La Estación lee ese acuse y marca la prueba «recibida» (o rechazada), igual que hoy.
using System.Text.Json;
using System.Text.Json.Nodes;

namespace TrazaEstacion.Portal;

public sealed class BuzonSharePoint(ConfigTraza cfg, ILogger<BuzonSharePoint> log)
{
    public static string Cuenta => $"{Environment.UserDomainName}\\{Environment.UserName}";
    static string CarpetaCuenta => Environment.UserName.ToLowerInvariant();

    /* Carpeta TRAZA\Envios: la configurada (Traza:CarpetaSharePoint) o la que encuentre en el perfil del usuario: OneDrive puede sincronizar
       la biblioteca DIPE como «<perfil>\Coopelesca R. L\DIPE - Documentos» o como acceso directo «<perfil>\OneDrive - Coopelesca R. L\DIPE - Documentos». */
    public string? Envios
    {
        get
        {
            if (cfg.EnvioSharePoint == "nunca") return null;
            if (!string.IsNullOrWhiteSpace(cfg.CarpetaSharePoint)) return Directory.Exists(cfg.CarpetaSharePoint) ? cfg.CarpetaSharePoint : null;
            var perfil = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            try
            {
                foreach (var d in Directory.GetDirectories(perfil))
                {
                    var t = Path.Combine(d, "DIPE - Documentos", "TRAZA");
                    if (Directory.Exists(t)) return Path.Combine(t, "Envios");
                }
            }
            catch (Exception e) { log.LogDebug("Buscando la carpeta de SharePoint: {m}", e.Message); }
            return null;
        }
    }
    public bool Disponible => !cfg.SoloLectura && Envios != null;
    public string? MiCarpeta => Envios is string e ? Path.Combine(e, CarpetaCuenta) : null;

    public object Estado() => new { modo = cfg.EnvioSharePoint, carpeta = MiCarpeta, disponible = Disponible, cuenta = Cuenta };

    /* Deja el envío en «pendientes». Devuelve la carpeta o null si no hay SharePoint. */
    public string? Dejar(string banco, string clase, string id, byte[] cuerpo, string hash)
    {
        if (!Disponible) return null;
        var pend = Path.Combine(MiCarpeta!, "pendientes"); Directory.CreateDirectory(pend);
        var nombre = $"{banco}_{clase}_{id}";
        // Si había un acuse viejo de este mismo envío (reintento manual de una rechazada), se quita para no leerlo de nuevo.
        var acuse = RutaAcuse(clase, id); if (acuse != null && File.Exists(acuse)) File.Delete(acuse);
        Escribir(Path.Combine(pend, nombre + ".json"), cuerpo);
        var meta = new JsonObject
        {
            ["version"] = 1, ["id"] = id, ["banco"] = banco, ["clase"] = clase, ["cuenta"] = Cuenta, ["estacion"] = Environment.MachineName,
            ["version_estacion"] = ClienteTraza.Version, ["hash"] = hash, ["bytes"] = cuerpo.Length, ["archivo"] = nombre + ".json", ["creado"] = DateTimeOffset.Now.ToString("o"),
        };
        Escribir(Path.Combine(pend, nombre + ".meta.json"), JsonSerializer.SerializeToUtf8Bytes(meta, new JsonSerializerOptions { WriteIndented = true }));
        log.LogInformation("Envío {banco}/{clase} {id} dejado en SharePoint ({dir})", banco, clase, id, pend);
        return pend;
    }
    static void Escribir(string ruta, byte[] b) { File.WriteAllBytes(ruta + ".tmp", b); File.Move(ruta + ".tmp", ruta, true); }

    string? RutaAcuse(string clase, string id) => MiCarpeta is string m ? Path.Combine(m, "acuses", $"{clase}_{new string(id.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray())}.acuse.json") : null;

    /* Respuesta de TRAZA para un envío por SharePoint: (status HTTP, cuerpo tal cual) o null si todavía no llegó. */
    public (int status, string respuesta)? LeerAcuse(string clase, string id)
    {
        var r = RutaAcuse(clase, id);
        if (r == null || !File.Exists(r)) return null;
        try
        {
            var j = JsonNode.Parse(File.ReadAllText(r));
            var st = (int?)j?["status"] ?? 0; var resp = j?["respuesta"];
            return (st, resp is JsonValue v && v.TryGetValue<string>(out var s) ? s : resp?.ToJsonString() ?? "");
        }
        catch (Exception e) { log.LogWarning("Acuse ilegible {r}: {m}", r, e.Message); return null; }   // OneDrive lo está bajando
    }
}
