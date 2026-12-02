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
