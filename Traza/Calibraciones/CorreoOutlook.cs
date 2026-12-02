// Gestor CT · «Enviar por correo» del informe general de una ronda: arma un BORRADOR en el Outlook de esta PC con los
// adjuntos (PDF del informe general y .zip de la ronda) y lo muestra; la persona revisa, pone destinatarios y lo envía.
// Sale de su propio buzón. Funciona porque TRAZA corre en la sesión de Windows del usuario (tarea «TRAZA · Portal 5080»).
// Si TRAZA pasa a un servidor sin Outlook, esto se cambia por envío SMTP o Microsoft Graph (lo da TI).
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace GestorCT
{
    public static class CorreoOutlook
    {
        static object? Prop(object o, string n) => o.GetType().InvokeMember(n, BindingFlags.GetProperty, null, o, null);
        static void Set(object o, string n, object v) => o.GetType().InvokeMember(n, BindingFlags.SetProperty, null, o, [v]);
        static object? Call(object o, string n, params object[] a) => o.GetType().InvokeMember(n, BindingFlags.InvokeMethod, null, o, a);

        public const string Marca = "<!--MENSAJE-->";

        /* Plantilla del correo del informe general (HTML con estilos en línea y tablas, para que Outlook lo muestre igual).
           Deja la marca <!--MENSAJE--> donde va el mensaje de la persona: la vista previa de TRAZA la parte ahí y pone el editor. */
        public static string Plantilla(string ronda, string central, string periodo, string estado, Dictionary<string, object?> resumen,
            IReadOnlyList<(string Nombre, string Detalle)> adjuntos, string remitente, DateTime emitido)
        {
            static string H(object? v) => System.Net.WebUtility.HtmlEncode(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "");
            static int N(object? v) => v == null ? 0 : Convert.ToInt32(v);
            int tags = N(resumen.GetValueOrDefault("tags")), aprob = N(resumen.GetValueOrDefault("aprobados")), cumplen = N(resumen.GetValueOrDefault("cumplen")), no = N(resumen.GetValueOrDefault("no_cumplen"));
            var pct = tags > 0 ? (int)Math.Round(100.0 * aprob / tags) : 0;
            string Kpi(string valor, string rotulo, string color, string fondo) =>
                $@"<td width=""20%"" style=""padding:4px""><table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid #e1e5e9;border-radius:6px;background:{fondo}""><tr><td align=""center"" style=""padding:10px 4px 2px;font:bold 22px Calibri,Arial,sans-serif;color:{color}"">{valor}</td></tr><tr><td align=""center"" style=""padding:0 4px 10px;font:10px Calibri,Arial,sans-serif;color:#5b6470;text-transform:uppercase;letter-spacing:.5px"">{rotulo}</td></tr></table></td>";
            var filasAdj = string.Concat(adjuntos.Select(a =>
                $@"<tr><td style=""padding:6px 10px;border-bottom:1px solid #eef1f3;font:13px Calibri,Arial,sans-serif;color:#1f1f1f"">{(a.Nombre.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "📄" : "🗂")}&nbsp; <b>{H(a.Nombre)}</b><br><span style=""font-size:11.5px;color:#5b6470"">{H(a.Detalle)}</span></td></tr>"));
            return $@"<div style=""background:#f3f5f7;padding:18px 0"">
<table role=""presentation"" width=""640"" align=""center"" cellpadding=""0"" cellspacing=""0"" style=""width:640px;max-width:100%;margin:0 auto;background:#ffffff;border:1px solid #dfe4e8;border-collapse:separate"">
<tr><td style=""background:#007F3D;padding:14px 22px"">
  <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr>
    <td style=""font:bold 22px Calibri,Arial,sans-serif;color:#ffffff;letter-spacing:2px"">TRAZA</td>
    <td align=""right"" style=""font:12px Calibri,Arial,sans-serif;color:#e3f3ea"">Gestor de Calibraciones de Temperatura<br>Coopelesca · Generación · Unidad de Automatización</td></tr></table></td></tr>
<tr><td style=""height:4px;background:#005CAA;font-size:0;line-height:0"">&nbsp;</td></tr>
<tr><td style=""padding:20px 26px 6px"">
  <div style=""font:11px Calibri,Arial,sans-serif;color:#007F3D;text-transform:uppercase;letter-spacing:1.5px;font-weight:bold"">Informe general de ronda</div>
  <div style=""font:bold 22px Calibri,Arial,sans-serif;color:#0b2540;margin-top:2px"">{H(ronda)}</div>
  <div style=""font:13px Calibri,Arial,sans-serif;color:#5b6470;margin-top:2px"">Central <b>{H(central)}</b> · {H(periodo)} · {H(estado)}</div></td></tr>
<tr><td style=""padding:14px 26px 4px;font:14px/1.5 Calibri,Arial,sans-serif;color:#1f1f1f"">{Marca}</td></tr>
<tr><td style=""padding:10px 22px 4px""><table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr>
  {Kpi(tags.ToString(), "Tags de la ronda", "#0b2540", "#ffffff")}{Kpi(aprob.ToString(), "Con prueba aprobada", "#16834a", "#f1faf4")}{Kpi(cumplen.ToString(), "Cumplen", "#16834a", "#f1faf4")}{Kpi(no.ToString(), "No cumplen", no > 0 ? "#c0322f" : "#0b2540", no > 0 ? "#fdf3f2" : "#ffffff")}{Kpi(pct + "%", "Avance aprobado", "#005CAA", "#f1f6fc")}
</tr></table></td></tr>
{(adjuntos.Count > 0 ? $@"<tr><td style=""padding:14px 26px 4px""><div style=""font:bold 11px Calibri,Arial,sans-serif;color:#007F3D;text-transform:uppercase;letter-spacing:1.2px;margin-bottom:6px"">Documentos adjuntos</div>
  <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid #e1e5e9;border-radius:6px"">{filasAdj}</table></td></tr>" : "")}
<tr><td style=""padding:18px 26px 20px""><table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr><td style=""border-top:1px solid #dfe4e8;padding-top:10px;font:11px/1.5 Calibri,Arial,sans-serif;color:#6b7480"">
  Este correo fue enviado por <b style=""color:#007F3D"">TRAZA</b> · Gestor de Calibraciones de Temperatura, en nombre de <b>{H(remitente)}</b>.<br>
  Los documentos se generaron automáticamente el {emitido:dd/MM/yyyy} a las {emitido:HH:mm} a partir de las pruebas aprobadas por el ingeniero.
  Para consultas, responda a este correo.</td></tr></table></td></tr>
</table></div>";
        }

        /* Correo de una ronda (datos de Db.InformeRonda): asunto por defecto, plantilla con la marca y nombres de adjuntos. */
        public static (string Asunto, string Html, List<string> Adjuntos) ArmarRonda(Dictionary<string, object?> d, bool pdf, bool zip, string remitente)
        {
            var r = (Dictionary<string, object?>)d["ronda"]!; var s = (Dictionary<string, object?>)d["resumen"]!;
            static string Dia(object? v) => DateTime.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var x) ? x.ToString("dd/MM/yyyy") : Convert.ToString(v) ?? "";
            var nombre = (string)r["nombre"]!;
            var (fPdf, fZip) = Archivero.NombresAdjuntos(r);
            var adj = new List<(string, string)>();
            if (pdf) adj.Add((fPdf, "Informe general: parámetros e indicadores de la ronda, resultados por tag y el detalle de cada sensor con sus gráficas."));
            if (zip) adj.Add((fZip, "Carpeta de la ronda: el informe general y, por cada prueba aprobada, su informe en PDF y su Excel con datos, puntos, muestras y gráficas."));
            var estado = Convert.ToString(r.GetValueOrDefault("estado")) switch { "cerrada" => "Ronda cerrada", "en_curso" => "Ronda en curso", "atrasada" => "Ronda atrasada", "programada" => "Ronda programada", var o => o ?? "" };
            var html = Plantilla(nombre, Convert.ToString(r["central"]) ?? "", $"{Dia(r["inicio"])} – {Dia(r["fin"])}", estado, s, adj, remitente, DateTime.Now);
            return ($"[TRAZA] Informe general de ronda {nombre} · Calibración de sensores de temperatura", html, adj.Select(a => a.Item1).ToList());
        }

        /* Mensaje escrito en el editor de TRAZA: solo se deja formato básico y seguro (párrafos, saltos, negrita, cursiva,
           subrayado, listas y enlaces http/https/mailto); se quita cualquier otro elemento o atributo. */
        public static string Limpiar(string? html)
        {
            if (string.IsNullOrWhiteSpace(html)) return "";
            var s = Regex.Replace(html, @"<(script|style|iframe|object|embed|head|title)[^>]*>[\s\S]*?</\1\s*>", "", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"<!--[\s\S]*?-->", "");
            var permitidas = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "p", "div", "br", "b", "strong", "i", "em", "u", "ul", "ol", "li", "a", "span" };
            s = Regex.Replace(s, @"<(/?)([a-zA-Z0-9]+)([^>]*)>", m =>
            {
                var cierre = m.Groups[1].Value; var tag = m.Groups[2].Value.ToLowerInvariant();
                if (!permitidas.Contains(tag)) return "";
                if (cierre.Length > 0) return $"</{tag}>";
                if (tag == "a")
                {
                    var href = Regex.Match(m.Groups[3].Value, @"href\s*=\s*[""']([^""']*)[""']", RegexOptions.IgnoreCase).Groups[1].Value;
                    return Regex.IsMatch(href, @"^(https?:|mailto:)", RegexOptions.IgnoreCase) ? $"<a href=\"{System.Net.WebUtility.HtmlEncode(href)}\" style=\"color:#005CAA\">" : "<a>";
                }
                return tag == "br" ? "<br>" : tag is "p" or "div" ? $"<{tag} style=\"margin:0 0 8px\">" : $"<{tag}>";
            });
            return s.Length > 20000 ? s[..20000] : s;
        }

        /* Envía el correo directamente, con Outlook en segundo plano (sin mostrar ninguna ventana), desde el buzón del usuario.
           Comprueba los destinatarios y espera hasta 60 s a que salga de la Bandeja de salida. Devuelve true si salió;
           false si quedó en la Bandeja de salida (Outlook lo enviará en cuanto pueda). */
        public static bool Enviar(string para, string? cc, string asunto, string cuerpoHtml, IReadOnlyList<string> adjuntos)
        {
            Exception? error = null; var salio = false;
            var hilo = new Thread(() =>
            {
                object? app = null, mail = null, ns = null, salida = null;
                try
                {
                    var tipo = Type.GetTypeFromProgID("Outlook.Application") ?? throw new InvalidOperationException("Esta PC no tiene Microsoft Outlook instalado.");
                    app = Activator.CreateInstance(tipo) ?? throw new InvalidOperationException("No se pudo abrir Outlook.");
                    ns = Call(app, "GetNamespace", "MAPI")!;
                    salida = Call(ns, "GetDefaultFolder", 4)!;   // 4 = olFolderOutbox
                    mail = Call(app, "CreateItem", 0)!;
                    Set(mail, "To", para);
                    if (!string.IsNullOrWhiteSpace(cc)) Set(mail, "CC", cc);
                    Set(mail, "Subject", asunto);
                    Set(mail, "HTMLBody", cuerpoHtml);
                    var adj = Prop(mail, "Attachments")!;
                    foreach (var f in adjuntos) Call(adj, "Add", f);
                    var dest = Prop(mail, "Recipients")!;
                    if (Call(dest, "ResolveAll") is false)
                    {
                        var malos = new List<string>(); var n = Convert.ToInt32(Prop(dest, "Count"));
                        for (var i = 1; i <= n; i++) { var r = Call(dest, "Item", i)!; if (Prop(r, "Resolved") is false) malos.Add(Convert.ToString(Prop(r, "Name")) ?? "?"); Marshal.ReleaseComObject(r); }
                        throw new InvalidOperationException("Outlook no reconoce estos destinatarios: " + string.Join(", ", malos) + ".");
                    }
                    Call(mail, "Send");
                    Marshal.ReleaseComObject(mail); mail = null;
                    try { Call(ns, "SendAndReceive", false); } catch { }
                    // Esperar a que el correo salga de la Bandeja de salida (Outlook en segundo plano puede tardar unos segundos).
                    for (var i = 0; i < 60; i++)
                    {
                        Thread.Sleep(1000);
                        var items = Prop(salida, "Items")!; var c = Convert.ToInt32(Prop(items, "Count")); Marshal.ReleaseComObject(items);
                        if (c == 0) { salio = true; break; }
                    }
                }
                catch (Exception e) { error = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e; }
                finally
                {
                    foreach (var o in new[] { mail, salida, ns, app }) if (o != null) Marshal.ReleaseComObject(o);
                }
            });
            hilo.SetApartmentState(ApartmentState.STA);
            hilo.Start();
            if (!hilo.Join(TimeSpan.FromSeconds(120))) throw new InvalidOperationException("Outlook no respondió a tiempo.");
            if (error is InvalidOperationException io) throw io;
            if (error != null) throw new InvalidOperationException("No se pudo enviar con Outlook: " + error.Message, error);
            return salio;
        }

        /* Crea y muestra el borrador. Corre en un hilo STA propio (Outlook es COM). Lanza InvalidOperationException si no hay Outlook. */
        public static void AbrirBorrador(string asunto, string cuerpoHtml, IReadOnlyList<string> adjuntos)
        {
            Exception? error = null;
            var hilo = new Thread(() =>
            {
                object? app = null, mail = null;
                try
                {
                    var tipo = Type.GetTypeFromProgID("Outlook.Application") ?? throw new InvalidOperationException("Esta PC no tiene Microsoft Outlook instalado.");
                    app = Activator.CreateInstance(tipo) ?? throw new InvalidOperationException("No se pudo abrir Outlook.");
                    mail = Call(app, "CreateItem", 0)!;   // 0 = olMailItem
                    Set(mail, "Subject", asunto);
                    var adj = Prop(mail, "Attachments")!;
                    foreach (var f in adjuntos) Call(adj, "Add", f);
                    Call(mail, "Display", false);         // al mostrarlo, Outlook pone la firma del usuario en el cuerpo
                    var actual = Prop(mail, "HTMLBody") as string ?? "";
                    var m = Regex.Match(actual, "<body[^>]*>", RegexOptions.IgnoreCase);
                    Set(mail, "HTMLBody", m.Success ? actual.Insert(m.Index + m.Length, cuerpoHtml) : cuerpoHtml + actual);
                }
                catch (Exception e) { error = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e; }
                finally
                {
                    if (mail != null) Marshal.ReleaseComObject(mail);
                    if (app != null) Marshal.ReleaseComObject(app);
                }
            });
            hilo.SetApartmentState(ApartmentState.STA);
            hilo.Start();
            if (!hilo.Join(TimeSpan.FromSeconds(60))) throw new InvalidOperationException("Outlook no respondió a tiempo. Ábralo y vuelva a intentar.");
            if (error != null) throw new InvalidOperationException("No se pudo crear el borrador en Outlook: " + error.Message, error);
        }
    }
}
