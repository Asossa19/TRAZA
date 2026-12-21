// Gestor CT · «Enviar por correo» del informe general de una ronda: arma un BORRADOR en el Outlook de esta PC con los
// adjuntos (PDF del informe general y .zip de la ronda) y lo muestra; la persona revisa, pone destinatarios y lo envía.
// Sale de su propio buzón. Funciona porque TRAZA corre en la sesión de Windows del usuario (tarea «TRAZA · Portal 5080»).
// En un servidor sin Outlook se envía con Microsoft Graph (Correo:Modo = Graph, Nucleo\Microsoft365.cs); la plantilla del correo es la misma.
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

        /* Logos del encabezado: van como imágenes INCRUSTADAS en el correo (adjuntos ocultos con Content-ID), así se ven
           sin «descargar imágenes». La vista previa de TRAZA cambia «cid:» por «comun/» para mostrarlos desde el servidor. */
        public static readonly string[] Logos = ["traza-correo.png", "logo-coopelesca-electricidad.png"];
        internal static string RutaLogo(string n) => new[] { Path.Combine(AppContext.BaseDirectory, "comun", n) }.Select(Path.GetFullPath).FirstOrDefault(File.Exists) ?? "";

        /* Plantilla del correo del informe general de una ronda (HTML con estilos en línea y tablas, para que Outlook lo muestre igual).
           15-12-2026: un solo correo por ronda con las DOS magnitudes (temperatura y presión): indicadores y resultados por tag de cada una.
           Deja la marca <!--MENSAJE--> donde va el mensaje de la persona: la vista previa de TRAZA la parte ahí y pone el editor.
           Encabezado: logo de TRAZA a la izquierda y el de Coopelesca Electricidad a la derecha. */
        public static string Plantilla(string ronda, string central, string periodo, string estado, IReadOnlyList<(string Titulo, ResumenMagnitud R)> secciones,
            IReadOnlyList<string> adjuntos, string remitente, DateTime emitido, (string Carpeta, string Informe)? enlaces = null)
        {
            static string H(object? v) => System.Net.WebUtility.HtmlEncode(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? "");
            const string F = "Calibri,Arial,sans-serif";
            string Kpi(string valor, string rotulo, string color, string fondo) =>
                $@"<td width=""20%"" style=""padding:4px""><table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid #e1e5e9;background:{fondo}""><tr><td align=""center"" style=""padding:8px 4px 2px;font:bold 20px {F};color:{color}"">{valor}</td></tr><tr><td align=""center"" style=""padding:0 4px 8px;font:10px {F};color:#5b6470;text-transform:uppercase;letter-spacing:.5px"">{rotulo}</td></tr></table></td>";
            string Chip(string? t, string color, string fondo) => string.IsNullOrEmpty(t) ? "—" : $@"<span style=""display:inline-block;padding:1px 7px;border:1px solid {color};background:{fondo};color:{color};font:bold 11px {F};white-space:nowrap"">{H(t)}</span>";
            string ChipRes(string? r) => r switch { "cumple" => Chip("Cumple", "#16834a", "#f1faf4"), "no_cumple" => Chip("No cumple", "#c0322f", "#fdf3f2"), "sin_veredicto" => Chip("Sin veredicto", "#9a6700", "#fff8e6"), _ => H(r ?? "—") };
            const string th = "padding:6px 8px;background:#eef3f0;border-bottom:1px solid #d5dde2;font:bold 11px " + F + ";color:#333";
            const string td = "padding:6px 8px;border-bottom:1px solid #eef1f3;font:12.5px " + F + ";color:#1f1f1f;vertical-align:top";
            string Seccion(string titulo, ResumenMagnitud m)
            {
                var pct = m.Tags > 0 ? (int)Math.Round(100.0 * m.Aprobados / m.Tags) : 0;
                var cuerpo = string.Concat(m.Filas.Select(f =>
                    $@"<tr><td style=""{td}""><b style=""font-family:Consolas,monospace;font-size:12px"">{H(f.Tag)}</b>{(string.IsNullOrWhiteSpace(f.Descripcion) ? "" : $@"<br><span style=""font-size:11px;color:#6b7480"">{H(f.Descripcion)}</span>")}</td>" +
                    $@"<td style=""{td};white-space:nowrap"">{H(f.Fecha)}</td><td style=""{td}"">{H(f.Detalle)}{(f.Alcanzada == null ? "" : " " + (f.AlcanzadaBien ? Chip(f.Alcanzada, "#16834a", "#f1faf4") : Chip(f.Alcanzada, "#c0322f", "#fdf3f2")))}</td>" +
                    $@"<td align=""center"" style=""{td}"">{ChipRes(f.Resultado)}</td><td align=""right"" style=""{td};white-space:nowrap"">{H(f.Error)}</td></tr>"));
                var tabla = m.Filas.Count == 0 ? $@"<div style=""font:12.5px {F};color:#6b7480"">Todavía no hay pruebas aprobadas de {H(titulo.ToLowerInvariant())} en esta ronda.</div>" :
                    $@"<table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0"" style=""border:1px solid #e1e5e9;border-collapse:collapse""><tr><td style=""{th}"">Tag</td><td style=""{th}"">Prueba</td><td style=""{th}"">Detalle</td><td align=""center"" style=""{th}"">Resultado</td><td align=""right"" style=""{th}"">Error máx.</td></tr>{cuerpo}</table>";
                var sinPrueba = Math.Max(0, m.Tags - m.Aprobados);
                var faltan = sinPrueba > 0 ? $@"<div style=""font:11.5px {F};color:#6b7480;margin-top:6px"">{sinPrueba} {(sinPrueba == 1 ? "tag sigue" : "tags siguen")} sin prueba aprobada; el detalle está en el informe general.</div>" : "";
                return $@"<tr><td style=""padding:16px 26px 0""><div style=""font:bold 13px {F};color:#0b2540;border-bottom:2px solid #007F3D;padding-bottom:4px"">{H(titulo)}</div></td></tr>
<tr><td style=""padding:6px 22px 0""><table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr>
  {Kpi(m.Tags.ToString(), "Tags de la ronda", "#0b2540", "#ffffff")}{Kpi(m.Aprobados.ToString(), "Tags aprobados", "#16834a", "#f1faf4")}{Kpi(m.Cumplen.ToString(), "Cumplen", "#16834a", "#f1faf4")}{Kpi(m.NoCumplen.ToString(), "No cumplen", m.NoCumplen > 0 ? "#c0322f" : "#0b2540", m.NoCumplen > 0 ? "#fdf3f2" : "#ffffff")}{Kpi(pct + "%", "Avance aprobado", "#005CAA", "#f1f6fc")}
</tr></table></td></tr>
<tr><td style=""padding:8px 26px 0""><div style=""font:bold 11px {F};color:#007F3D;text-transform:uppercase;letter-spacing:1.2px;margin-bottom:6px"">Resultados por tag</div>{tabla}{faltan}</td></tr>";
            }
            var adj = adjuntos.Count == 0 ? "" : $@"<tr><td style=""padding:14px 26px 0;font:12px {F};color:#5b6470""><b style=""color:#007F3D"">Adjuntos:</b>&nbsp; {string.Join(" &nbsp;·&nbsp; ", adjuntos.Select(a => (a.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? "📄 " : "🗂 ") + H(a)))}</td></tr>";
            // Con SharePoint: dos botones (tablas con fondo, para que Outlook los dibuje) hacia el informe general y la carpeta de la ronda.
            string Boton(string url, string texto, bool principal) => $@"<td style=""padding:0 8px 0 0""><table role=""presentation"" cellpadding=""0"" cellspacing=""0"" style=""width:auto""><tr><td style=""background:{(principal ? "#007F3D" : "#ffffff")};border:1px solid #007F3D;padding:8px 14px""><a href=""{H(url)}"" style=""font:bold 13px {F};color:{(principal ? "#ffffff" : "#007F3D")};text-decoration:none"">{texto}</a></td></tr></table></td>";
            if (enlaces is { } en)
                adj = $@"<tr><td style=""padding:16px 26px 0""><div style=""font:bold 11px {F};color:#007F3D;text-transform:uppercase;letter-spacing:1.2px;margin-bottom:8px"">Documentos en SharePoint</div>
  <table role=""presentation"" cellpadding=""0"" cellspacing=""0"" style=""width:auto""><tr>{Boton(en.Informe, "📄 Abrir el informe general", true)}{Boton(en.Carpeta, "📁 Ver la carpeta de la ronda", false)}</tr></table>
  <div style=""font:11.5px {F};color:#6b7480;margin-top:6px"">En la carpeta están, además, el PDF y el Excel de cada prueba aprobada, separados en Temperatura y Presión (DIPE › Documentos compartidos › TRAZA › Verificaciones). Requiere acceso al sitio DIPE.</div></td></tr>";
            var magnitudes = secciones.Count == 0 ? "sensores" : string.Join(" y ", secciones.Select(s => s.Titulo.ToLowerInvariant()));
            return $@"<div style=""background:#f3f5f7;padding:18px 0"">
<table role=""presentation"" width=""680"" align=""center"" cellpadding=""0"" cellspacing=""0"" style=""width:680px;max-width:100%;margin:0 auto;background:#ffffff;border:1px solid #dfe4e8;border-collapse:separate"">
<tr><td style=""padding:16px 24px 14px"">
  <table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr>
    <td valign=""middle""><img src=""cid:traza-correo.png"" width=""190"" height=""50"" alt=""TRAZA"" style=""display:block;border:0""></td>
    <td valign=""middle"" align=""right""><img src=""cid:logo-coopelesca-electricidad.png"" width=""171"" height=""38"" alt=""Coopelesca Electricidad"" style=""display:block;border:0;margin-left:auto""></td></tr></table></td></tr>
<tr><td style=""height:4px;background:#007F3D;font-size:0;line-height:0"">&nbsp;</td></tr>
<tr><td style=""height:2px;background:#005CAA;font-size:0;line-height:0"">&nbsp;</td></tr>
<tr><td style=""padding:18px 26px 6px"">
  <div style=""font:11px {F};color:#007F3D;text-transform:uppercase;letter-spacing:1.5px;font-weight:bold"">Informe general de ronda · Verificación de {H(magnitudes)}</div>
  <div style=""font:bold 22px {F};color:#0b2540;margin-top:2px"">{H(ronda)}</div>
  <div style=""font:13px {F};color:#5b6470;margin-top:2px"">Central <b>{H(central)}</b> · {H(periodo)} · {H(estado)}</div></td></tr>
<tr><td style=""padding:14px 26px 4px;font:14px/1.5 {F};color:#1f1f1f"">{Marca}</td></tr>
{string.Concat(secciones.Select(s => Seccion(s.Titulo, s.R)))}
{adj}
<tr><td style=""padding:16px 26px 20px""><table role=""presentation"" width=""100%"" cellpadding=""0"" cellspacing=""0""><tr><td style=""border-top:1px solid #dfe4e8;padding-top:10px;font:11px/1.5 {F};color:#6b7480"">
  Este correo fue enviado por <b style=""color:#0f2a30"">TRAZA</b> · Verificaciones, en nombre de <b>{H(remitente)}</b>.<br>
  Los documentos se generaron automáticamente el {emitido:dd/MM/yyyy} a las {emitido:HH:mm} a partir de las pruebas aprobadas por el ingeniero.
  Para consultas, responda a este correo.</td></tr></table></td></tr>
</table></div>";
        }
        /* Incrusta los logos del encabezado como adjuntos ocultos con Content-ID (los «cid:» de la plantilla). */
        static void IncrustarLogos(object mail)
        {
            var adj = Prop(mail, "Attachments")!;
            foreach (var n in Logos)
            {
                var ruta = RutaLogo(n); if (ruta.Length == 0) continue;
                var a = Call(adj, "Add", ruta, 1, 0, n)!;   // 1 = olByValue
                var pa = Prop(a, "PropertyAccessor")!;
                Call(pa, "SetProperty", "http://schemas.microsoft.com/mapi/proptag/0x3712001F", n);      // PR_ATTACH_CONTENT_ID
                Call(pa, "SetProperty", "http://schemas.microsoft.com/mapi/proptag/0x7FFE000B", true);   // PR_ATTACHMENT_HIDDEN
                Marshal.ReleaseComObject(pa); Marshal.ReleaseComObject(a);
            }
            Marshal.ReleaseComObject(adj);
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
                    IncrustarLogos(mail);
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
                    IncrustarLogos(mail);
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
