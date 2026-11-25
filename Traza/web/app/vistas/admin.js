// TRAZA · vista Administración: revisiones de HISTORIAN03 (con «Revisar ahora»), bitácora de consultas y acceso (T5).
// La lista de seguimiento pasó a Gráficas en T4.
import { $, esc, fmt, fecha, hace, api, icono, avisar } from "../comun.js";

const SECCIONES = [["revisiones", "Revisiones"], ["bitacora", "Bitácora de consultas"], ["acceso", "Acceso"]];
let raiz, seccion, sondeo, soloErrores = false;

export default {
  async entrar(cont, params) {
    raiz = cont; seccion = SECCIONES.some(([s]) => s === params.get("s")) ? params.get("s") : "revisiones";
    raiz.innerHTML = `<div class="segmentos grande" id="ad-sec" role="tablist">${SECCIONES.map(([s, n]) => `<button type="button" role="tab" data-s="${s}">${n}</button>`).join("")}</div><div id="ad-cuerpo"></div>`;
    raiz.querySelectorAll("#ad-sec button").forEach(b => b.onclick = () => { seccion = b.dataset.s; mostrar(); });
    await mostrar();
  },
  salir() { clearTimeout(sondeo); },
};

async function mostrar() {
  clearTimeout(sondeo);
  history.replaceState(null, "", "#/admin" + (seccion !== "revisiones" ? "?s=" + seccion : ""));
  raiz.querySelectorAll("#ad-sec button").forEach(b => b.setAttribute("aria-selected", b.dataset.s === seccion));
  const c = $("#ad-cuerpo", raiz);
  c.innerHTML = '<div class="cargando">Cargando…</div>';
  try { await ({ revisiones, bitacora, acceso })[seccion](c); }
  catch (e) { c.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}

/* ---------------- Revisiones ---------------- */
const chipRes = r => r === "ok" ? '<span class="chip bien">correcta</span>' : r === "error" ? '<span class="chip g-critica">error</span>' : r === "en_curso" ? '<span class="chip g-media">en curso…</span>' : r ? `<span class="chip">${esc(r)}</span>` : '<span class="chip">nunca</span>';

async function revisiones(c) {
  const [e, corridas] = await Promise.all([api("/api/catalogo/estado"), api("/api/catalogo/corridas?limite=20")]);
  const hi = e.historian, t = e.totales || {};
  const tarjeta = (titulo, tarea, enCurso, boton, texto) => {
    const proxima = tarea?.ultimo_ok ? new Date(new Date(tarea.ultimo_ok).getTime() + 24 * 3600e3) : null;
    return `<div class="tarjeta tarea"><h2>${titulo}<span class="acciones">${boton}</span></h2>
      <dl class="dl"><dt>Estado</dt><dd>${enCurso ? chipRes("en_curso") : chipRes(tarea?.resultado)}</dd>
        <dt>Última correcta</dt><dd>${fecha(tarea?.ultimo_ok)} <span class="tenue">${tarea?.ultimo_ok ? hace(tarea.ultimo_ok) : ""}</span></dd>
        <dt>Resultado</dt><dd class="suave">${esc(tarea?.mensaje || "—")}</dd>
        <dt>Próxima</dt><dd class="suave">${!hi.activo ? "Lectura de HISTORIAN03 desactivada" : proxima && proxima > new Date() ? fecha(proxima.toISOString()) : `en cuanto HISTORIAN03 responda (se prueba cada ${hi.revisarCadaMin} min)`}</dd></dl>
      ${texto ? `<p class="tenue" style="margin:8px 0 0">${texto}</p>` : ""}</div>`;
  };
  const btn = (id, txt, deshabilitar) => `<button class="boton" id="${id}" type="button" ${deshabilitar ? "disabled" : ""}>${icono("refrescar")} ${txt}</button>`;
  const ocupado = hi.revisionEnCurso || hi.saludEnCurso;
  c.innerHTML = `
    <div class="estado-hist ${hi.activo ? "" : "apagado"}">
      <span class="punto" style="background:${hi.activo ? (hi.pausaHasta ? "var(--alta)" : "var(--bien)") : "var(--tinta-3)"}"></span>
      <div><b>${esc(hi.origen)}</b> · solo lectura, a través del gobernador ${hi.activo ? "" : '· <b>lectura desactivada</b> (instancia de desarrollo o «Historian:Activo = false»)'}
        ${hi.pausaHasta ? `<div class="suave">Consultas en pausa hasta ${fecha(hi.pausaHasta)} (3 fallas seguidas).</div>` : ""}
        ${hi.lento ? '<div class="suave">HISTORIAN03 responde lento: las tareas alargan sus pausas.</div>' : ""}</div>
    </div>
    <div class="rejilla-tareas">
      ${tarjeta("Revisión de configuración", e.tarea, hi.revisionEnCurso, btn("ad-rev", "Revisar ahora", ocupado || !hi.activo), "Lee la configuración de todos los tags, topics e IOServers una vez al día, y alerta altas, bajas, renombres y cambios.")}
      ${tarjeta("Salud de los datos", e.tareaSalud, hi.saludEnCurso, btn("ad-sal", "Revisar salud ahora", ocupado || !hi.activo), `Analógicos: calidad y ${hi.plazoHoras} h sin cambios; discretos y textos: solo calidad. ${fmt(t.excepciones)} tags con excepción.`)}
      ${tarjeta("Copia de seguimiento", e.tareaSeguimiento, false, btn("ad-seg", "Copiar ahora", !hi.activo), `${fmt(t.seguimiento)} tags en la lista${t.pedidos_pendientes ? ` · ${fmt(t.pedidos_pendientes)} pedidos de rangos largos en cola` : ""}.`)}
    </div>
    <div class="tarjeta"><h2>Últimas revisiones</h2>
      ${corridas.length ? `<table class="tabla"><thead><tr><th>N.º</th><th>Tarea</th><th>Inicio</th><th>Duración</th><th>Resultado</th><th>Pedida por</th><th>Detalle</th></tr></thead><tbody>
        ${corridas.map(x => `<tr><td class="tenue">${x.id}</td><td>${({ salud_datos: "Salud", revision_configuracion: "Configuración", copia_seguimiento: "Seguimiento" })[x.tarea] || esc(x.tarea)}</td>
          <td>${fecha(x.inicio)}</td><td>${x.fin ? Math.round((new Date(x.fin) - new Date(x.inicio)) / 1000) + " s" : "—"}</td>
          <td>${chipRes(x.resultado)}${x.linea_base ? ' <span class="chip">línea base</span>' : ""}</td><td class="suave">${esc(x.por || "")}</td><td class="suave">${esc(x.mensaje || "")}</td></tr>`).join("")}
        </tbody></table>` : '<div class="vacio">Todavía no hay revisiones.</div>'}</div>`;
  const lanzar = (id, url, msg) => { const b = $("#" + id, c); if (b) b.onclick = async () => {
    b.disabled = true;
    try { await api(url, { metodo: "POST" }); avisar(msg); setTimeout(mostrar, 1500); } catch (er) { b.disabled = false; avisar(er.message, "error"); }
  }; };
  lanzar("ad-rev", "/api/catalogo/revision", "Revisión de configuración iniciada: toma alrededor de un minuto.");
  lanzar("ad-sal", "/api/catalogo/salud", "Revisión de salud iniciada: toma unos 2 minutos (lotes con pausa).");
  lanzar("ad-seg", "/api/seguimiento/copiar", "Copia de seguimiento iniciada: un día por consulta, con 10 s de pausa.");
  if (ocupado) sondeo = setTimeout(mostrar, 5000);
}

/* ---------------- Bitácora de consultas ---------------- */
async function bitacora(c) {
  const lista = await api("/api/catalogo/consultas?limite=300");
  const pintar = () => {
    const filas = soloErrores ? lista.filter(x => x.resultado !== "ok") : lista;
    $("#bt-tabla", c).innerHTML = filas.length ? `<table class="tabla"><thead><tr><th>Inicio</th><th>Plantilla</th><th>Origen</th><th>Detalle</th><th>Filas</th><th>ms</th><th>Resultado</th></tr></thead><tbody>
      ${filas.map(x => `<tr><td class="tenue" style="white-space:nowrap">${fecha(x.inicio)}</td><td class="mono">${esc(x.plantilla)}</td><td>${esc(x.origen)}</td>
        <td class="suave">${esc(x.detalle || "")}</td><td>${esc(x.filas ?? "")}</td><td>${fmt(x.duracion_ms)}</td>
        <td>${chipRes(x.resultado)}${x.error ? `<div class="desc">${esc(x.error)}</div>` : ""}</td></tr>`).join("")}</tbody></table>`
      : '<div class="vacio">Sin consultas en esta vista.</div>';
  };
  c.innerHTML = `<div class="tarjeta"><h2>Bitácora de consultas a HISTORIAN03
      <span class="acciones"><label class="suave"><input type="checkbox" id="bt-err" ${soloErrores ? "checked" : ""}> Solo las que fallaron</label></span></h2>
    <p class="suave" style="margin-top:-4px">Cada consulta que TRAZA hizo a HISTORIAN03 a través del gobernador: solo SELECT, 2 a la vez como máximo, 30 s de límite. Se muestran las últimas ${fmt(lista.length)}.</p>
    <div id="bt-tabla"></div></div>`;
  $("#bt-err", c).onchange = e => { soloErrores = e.target.checked; pintar(); };
  pintar();
}

/* ---------------- Acceso (T5) ----------------
   Quién entra a TRAZA: el Owner (en la configuración del servidor) y los administradores de p3_config/admins, la misma lista
   que usa el Taller de nombres. Solo el Owner la cambia. Los demás usuarios del dominio entran solo al Taller. */
async function acceso(c) {
  const [yo, doc] = await Promise.all([api("/api/portal"), api("/api/doc?path=p3_config&id=admins")]);
  const d = doc?.exists ? doc.data : {};
  const correos = [...new Set((d.emails || []).map(x => String(x).toLowerCase()))].sort(), uids = [...new Set(d.uids || [])];
  const nombres = uids.length ? await api("/api/perfiles", { metodo: "POST", cuerpo: { ids: uids } }).catch(() => ({})) : {};
  const puede = yo.owner;
  c.innerHTML = `<div class="tarjeta"><h2>Quién entra a TRAZA</h2>
    <p class="suave" style="margin-top:-4px">TRAZA es solo para los administradores de Automatización. Las demás cuentas del dominio entran solo al Taller de nombres, con su borrador propio.
      ${puede ? "" : "Solo el Owner puede cambiar esta lista."}</p>
    <h3 class="sub-h">Owner</h3>
    <div class="lista-nodos">${(yo.owners || []).map(o => `<span class="enlace-nodo">${icono("admin")} ${esc(o)} <span class="tenue">· en la configuración del servidor</span></span>`).join("") || '<span class="tenue">Ninguno configurado.</span>'}</div>
    <h3 class="sub-h">Administradores <span class="chip">${fmt(correos.length + uids.length)}</span></h3>
    <div class="seg-lista">${correos.map(x => `<div class="seg"><div><b>${esc(x)}</b>${x === yo.correo ? ' <span class="chip nuevo">usted</span>' : ""}</div>
        ${puede ? `<button class="boton-icono borde" type="button" data-quitar-correo="${esc(x)}" title="Quitar" aria-label="Quitar a ${esc(x)}">${icono("borrar")}</button>` : ""}</div>`).join("")}
      ${uids.map(x => `<div class="seg"><div><b>${esc(nombres[x]?.name || x)}</b> <span class="tenue mono">${esc(x)}</span><div class="desc">Identificador heredado de claude.ai</div></div>
        ${puede ? `<button class="boton-icono borde" type="button" data-quitar-uid="${esc(x)}" title="Quitar" aria-label="Quitar">${icono("borrar")}</button>` : ""}</div>`).join("")}
      ${correos.length + uids.length ? "" : '<div class="vacio">Todavía no hay administradores aparte del Owner.</div>'}</div>
    ${puede ? `<form class="form-vista" id="ac-form" style="margin-top:12px" novalidate><input class="campo" name="cuenta" placeholder="Cuenta de Windows o correo (p. ej. jperez o jperez@${esc(yo.dominio)})" autocomplete="off" spellcheck="false">
      <span class="error oculto"></span><button class="boton primario" type="submit">${icono("mas")} Agregar administrador</button></form>` : ""}</div>`;
  const guardar = async (emails, ids, msg) => {
    await api("/api/doc?path=p3_config&id=admins", { metodo: "PUT", cuerpo: { ...d, emails, uids: ids, at: new Date().toISOString(), by: yo.uid } });
    avisar(msg); mostrar();
  };
  c.querySelectorAll("[data-quitar-correo]").forEach(b => b.onclick = async () => {
    const x = b.dataset.quitarCorreo;
    if (x === yo.correo) return avisar("No puede quitarse a usted mismo desde aquí.", "error");
    try { await guardar(correos.filter(y => y !== x), uids, `${x} ya no es administrador.`); } catch (e) { avisar(e.message, "error"); }
  });
  c.querySelectorAll("[data-quitar-uid]").forEach(b => b.onclick = async () => {
    try { await guardar(correos, uids.filter(y => y !== b.dataset.quitarUid), "Administrador quitado."); } catch (e) { avisar(e.message, "error"); }
  });
  const f = $("#ac-form", c);
  if (f) f.onsubmit = async e => {
    e.preventDefault();
    const err = $(".error", f), mal = m => { err.textContent = m; err.classList.remove("oculto"); };
    let v = f.cuenta.value.trim().toLowerCase(); v = v.slice(v.lastIndexOf("\\") + 1);   // acepta DOMINIO\cuenta
    if (!v) return mal("Escriba la cuenta o el correo.");
    if (!v.includes("@")) v += "@" + yo.dominio;
    if (!/^[a-z0-9._-]+@[a-z0-9.-]+\.[a-z]{2,}$/.test(v)) return mal("Esa cuenta o correo no es válido.");
    if (correos.includes(v)) return mal("Esa persona ya es administradora.");
    try { await guardar([...correos, v].sort(), uids, `${v} ahora es administrador.`); } catch (er) { mal(er.message); }
  };
}
