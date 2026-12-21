// TRAZA · Etiquetadora (fase 3, 21-12-2026): guardar, borrar y volver oficiales las plantillas del diseñador.
// Reglas: cada usuario crea y cambia las SUYAS (personales); las oficiales las ven todos y solo las cambian los administradores;
// un administrador puede volver oficial una personal (y devolverla). Borrar solo la oculta (activo = 0).
using System.Text.Json;
using Dapper;
using Etiquetado;
using Microsoft.Data.SqlClient;

public static partial class ModuloEtiquetadora
{
    static readonly JsonSerializerOptions Snake = new(JsonSerializerDefaults.Web) { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    public sealed record PedidoOficial(bool Oficial);

    static void Disenador(WebApplication app, Func<HttpContext, Usuario> usuario)
    {
        static IResult Mal(string error, int st = 400) => Results.Json(new { error }, statusCode: st);

        // Las que administra el diseñador: oficiales y propias; un administrador ve también las personales de los demás.
        app.MapGet("/api/etiquetas/disenador", (HttpContext ctx) =>
        {
            var u = usuario(ctx);
            return Results.Json(new { admin = u.Admin, cuenta = u.Cuenta, plantillas = Plantillas(u.Cuenta, admin: u.Admin, todas: u.Admin),
                logo = new { ancho = MotorEtiquetas.LogoAnchoEtiqueta, alto = MotorEtiquetas.LogoAltoEtiqueta } });
        });

        // id = 0: nueva (siempre personal). Con id: cambia la existente.
        app.MapPost("/api/etiquetas/plantillas", (HttpContext ctx, PlantillaEtiqueta p) =>
        {
            var u = usuario(ctx);
            if (MotorEtiquetas.Revisar(p, true) is { } malo) return Mal(malo);
            using var c = new SqlConnection(cs);
            var v = new { p.Id, p.Nombre, p.Descripcion, p.AnchoMm, p.AltoMm, p.Marco, el = JsonSerializer.Serialize(p.Elementos, JsonEtiquetas.Opc), u.Cuenta };
            if (p.Id == 0)
                return Results.Json(new { id = c.ExecuteScalar<long>(@"INSERT INTO etiquetas.plantilla (nombre, descripcion, oficial, dueno, ancho_mm, alto_mm, marco, elementos, orden, creado_por)
                    OUTPUT inserted.id VALUES (@Nombre, @Descripcion, 0, @Cuenta, @AnchoMm, @AltoMm, @Marco, @el, 100, @Cuenta)", v) });
            if (Plantillas(u.Cuenta, p.Id, u.Admin, u.Admin).FirstOrDefault() is not { } ya) return Mal("No existe esa plantilla.", 404);
            if (!ya.Editable) return Mal(ya.Oficial ? "Las plantillas oficiales solo las cambia un administrador. Duplíquela para hacer la suya." : "Esa plantilla es personal de otro usuario.", 403);
            c.Execute(@"UPDATE etiquetas.plantilla SET nombre = @Nombre, descripcion = @Descripcion, ancho_mm = @AnchoMm, alto_mm = @AltoMm, marco = @Marco,
                elementos = @el, actualizado = SYSUTCDATETIME(), actualizado_por = @Cuenta WHERE id = @Id AND activo = 1", v);
            return Results.Json(new { id = p.Id });
        });

        app.MapPost("/api/etiquetas/plantillas/{id:long}/eliminar", (HttpContext ctx, long id) =>
        {
            var u = usuario(ctx);
            if (Plantillas(u.Cuenta, id, u.Admin, u.Admin).FirstOrDefault() is not { } ya) return Mal("No existe esa plantilla.", 404);
            if (!ya.Editable) return Mal("No puede eliminar esa plantilla.", 403);
            using var c = new SqlConnection(cs);
            c.Execute("UPDATE etiquetas.plantilla SET activo = 0, actualizado = SYSUTCDATETIME(), actualizado_por = @Cuenta WHERE id = @id", new { id, u.Cuenta });
            return Results.Json(new { ok = true });
        });

        app.MapPost("/api/etiquetas/plantillas/{id:long}/oficial", (HttpContext ctx, long id, PedidoOficial r) =>
        {
            var u = usuario(ctx);
            if (!u.Admin) return Mal("Solo un administrador cambia las plantillas oficiales.", 403);
            if (Plantillas(u.Cuenta, id, true, true).FirstOrDefault() is not { } ya) return Mal("No existe esa plantilla.", 404);
            if (!r.Oficial && string.IsNullOrWhiteSpace(ya.Dueno)) return Mal("Es una plantilla del sistema: no tiene dueño a quien devolverla.");
            using var c = new SqlConnection(cs);
            c.Execute("UPDATE etiquetas.plantilla SET oficial = @o, actualizado = SYSUTCDATETIME(), actualizado_por = @Cuenta WHERE id = @id", new { id, o = r.Oficial, u.Cuenta });
            return Results.Json(new { ok = true });
        });
    }
}
