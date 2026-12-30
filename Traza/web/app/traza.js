// TRAZA · cascarón del portal: barra superior (dónde estoy, búsqueda, alertas, tema y menú de usuario), menú lateral por perfil,
// rutas (#/area?param=valor) y ficha del tag.
// Perfiles (lista central, 25-11-2026): administrador, todo; técnico, Verificaciones y el Taller; cualquier otra cuenta del dominio, el Taller.
// Verificaciones y el Taller se muestran en un marco del mismo servidor, sin sus propios controles de usuario ni de tema.
import { marca } from "./iconos.js";
import { $, esc, fmt, api, icono, chipSalud, actualizarCuentas, fecha, hace, avisar } from "./comun.js";
import { abrirFicha, cerrarFicha } from "./ficha.js";

/* ---------------- Áreas del portal ---------------- */
const AREAS = [
  { id: "situacion", titulo: "Situación", sub: "Qué hay que corregir hoy en HISTORIAN03", icono: "situacion", vista: () => import("./vistas/situacion.js"), perfil: "admin" },
  { id: "tags", titulo: "Tags", sub: "Catálogo vivo de HISTORIAN03: todos los tags, con su historia y su clasificación", icono: "tags", vista: () => import("./vistas/tags.js"), perfil: "admin" },
  { id: "alertas", titulo: "Cambios y alertas", sub: "Altas, bajas, renombres, configuración y salud de los datos", icono: "alertas", vista: () => import("./vistas/alertas.js"), perfil: "tecnico" },   // 30-12-2026: también técnicos (novedades de la sincronización)
  { id: "arquitectura", titulo: "Arquitectura", sub: "Del Historian hasta el sensor: nodos IDAS, IOServers, topics, equipos y sensores", icono: "arquitectura", vista: () => import("./vistas/arquitectura.js"), perfil: "admin" },
  { id: "graficas", titulo: "Gráficas", sub: "Historia, tiempo real, rangos largos, vistas guardadas y lista de seguimiento", icono: "graficas", vista: () => import("./vistas/graficas.js"), perfil: "admin" },
  { rotulo: "Herramientas" },
  // Metrología (15-12-2026): administra las rondas (calendario, avance, cierre, informe general, correo y SharePoint);
  // Temperatura y Presión son sus subherramientas técnicas (sensores, pruebas, revisión, patrones). «menu» = texto corto en el menú.
  { id: "rondas", titulo: "Metrología", sub: "Rondas de verificación: calendario, avance, cierre, informe general, correo y SharePoint", icono: "rondas", vista: () => import("./vistas/rondas.js"), perfil: "tecnico" },
  { id: "calibraciones", titulo: "Verificaciones de temperatura", menu: "Temperatura", hijo: true, sub: "Metrología · sensores de temperatura, pruebas, revisión técnica y patrones", icono: "calibraciones", marco: "/ct/", perfil: "tecnico" },
  { id: "presion", titulo: "Verificaciones de presión", menu: "Presión", hijo: true, sub: "Metrología · transmisores y presostatos, pruebas con el Fluke 754, revisión técnica, plantillas y patrones", icono: "presion", marco: "/cp/", perfil: "tecnico" },
  { id: "taller", titulo: "Taller de nombres", sub: "Propuesta de nombres para el renombre futuro", icono: "taller", marco: "/taller", perfil: "dominio" },
  { id: "admin", titulo: "Administración", sub: "Usuarios y permisos, revisiones de HISTORIAN03 y bitácora de consultas", icono: "admin", vista: () => import("./vistas/admin.js"), perfil: "admin" },
];
const NOMBRE_PERFIL = { administrador: "Administrador", tecnico: "Técnico", ninguno: "Cuenta del dominio" };
const ORIGEN = { owner: "Owner, en la configuración del servidor", lista: "por la lista de TRAZA", grupo: "por su grupo de Active Directory", dominio: "cualquier cuenta del dominio" };
const portal = { yo: null };
let areas = [], porId = {};
const puede = a => a.perfil === "dominio" || (a.perfil === "tecnico" && portal.yo?.tecnico) || portal.yo?.admin;

/* ---------------- Tema ---------------- */
const tema = () => document.documentElement.dataset.tema;
function pintarBotonTema() { $("#tema").innerHTML = icono(tema() === "oscuro" ? "sol" : "luna"); }
function cambiarTema() {
  document.documentElement.dataset.tema = tema() === "oscuro" ? "claro" : "oscuro";
  localStorage.setItem("traza-tema", tema()); pintarBotonTema(); pintarMenuUsuario();
  for (const f of document.querySelectorAll("iframe[data-mismo-origen]")) decir(f, { tipo: "tema", tema: tema() });
  dispatchEvent(new CustomEvent("traza-tema"));
}
$("#tema").addEventListener("click", cambiarTema);

/* ---------------- Menú lateral ---------------- */
function pintarMenu() {
  const visibles = AREAS.filter(a => a.rotulo || puede(a));
  // Sin rótulos huérfanos (p. ej. un técnico no ve las áreas del portal, solo «Herramientas»).
  const limpias = visibles.filter((a, i) => !a.rotulo || (i > 0 && visibles.slice(i + 1).some(x => !x.rotulo)));
  $("#menu").innerHTML = limpias.map(a => a.rotulo
    ? `<div class="sep"></div><div class="rotulo">${esc(a.rotulo)}</div>`
    : `<a href="#/${a.id}" data-area="${a.id}" title="${esc(a.titulo)}"${a.hijo ? ' class="hijo"' : ""}>${icono(a.icono)}<span>${esc(a.menu || a.titulo)}</span></a>`).join("");
}
$("#plegar").addEventListener("click", () => {
  const p = document.documentElement.classList.toggle("plegada");
  localStorage.setItem("traza-plegada", p ? "1" : "0");
});

/* ---------------- Menú de usuario ---------------- */
function iniciales(n) { const p = String(n || "?").trim().split(/\s+/); return ((p[0]?.[0] || "") + (p.length > 1 ? p[p.length - 1][0] : "")).toUpperCase(); }
function pintarMenuUsuario() {
  const y = portal.yo; if (!y) return;
  $("#menu-usuario").innerHTML = `
    <div class="mu-cab"><span class="avatar grande">${esc(iniciales(y.nombre))}</span><div><b>${esc(y.nombre)}</b><small>${esc(y.correo || y.cuenta)}</small></div></div>
    <div class="mu-perfil"><span class="chip ${y.admin ? "nuevo" : ""}">${y.owner ? "Owner" : esc(NOMBRE_PERFIL[y.perfil] || y.perfil)}</span><small>${esc(ORIGEN[y.origen] || "")}</small></div>
    <div class="mu-perfil tenue"><small>Entra con su cuenta de Windows (${esc(y.cuenta)}): no hay contraseñas propias.</small></div>
    ${y.admin ? `<a href="#/admin?s=usuarios" role="menuitem">${icono("admin")} Usuarios y permisos</a>` : ""}
    <button type="button" role="menuitem" id="mu-tema">${icono(tema() === "oscuro" ? "sol" : "luna")} Tema ${tema() === "oscuro" ? "claro" : "oscuro"}</button>
    <div class="mu-pie tenue">TRAZA ${esc(y.version || "")} · Automatización · Generación</div>`;
  $("#mu-tema").onclick = cambiarTema;
  $("#menu-usuario").querySelectorAll("a").forEach(a => a.addEventListener("click", cerrarMenuUsuario));
}
function cerrarMenuUsuario() { $("#menu-usuario").classList.add("oculto"); $("#usuario-btn").setAttribute("aria-expanded", "false"); }
$("#usuario-btn").addEventListener("click", e => {
  e.stopPropagation();
  const abierto = $("#menu-usuario").classList.toggle("oculto") === false;
  $("#usuario-btn").setAttribute("aria-expanded", String(abierto));
});
document.addEventListener("click", e => { if (!e.target.closest(".usuario-menu")) cerrarMenuUsuario(); });

/* ---------------- Rutas ---------------- */
function leerRuta() {
  const [ruta, q] = location.hash.replace(/^#\/?/, "").split("?");
  return { id: porId[ruta] ? ruta : areas[0]?.id, pedida: ruta, params: new URLSearchParams(q || "") };
}
const marcos = {};   // un marco por área, que se conserva al cambiar de área
let vistaActual = null, idActual = null;
function decir(f, msg) { try { f.contentWindow?.postMessage({ gestor: true, ...msg }, location.origin); } catch { } }

async function mostrar() {
  const { id, pedida, params } = leerRuta(), a = porId[id];
  if (!a) return;
  if (pedida && pedida !== id) history.replaceState(null, "", "#/" + id);   // área que su perfil no ve: a la primera que sí
  document.querySelectorAll("#menu a").forEach(x => x.classList.toggle("activo", x.dataset.area === id));
  $("#titulo").textContent = a.titulo; $("#subtitulo").textContent = a.sub; document.title = `${a.titulo} · TRAZA`;
  const vista = $("#vista");
  if (vistaActual && idActual === id && vistaActual.cambiarParams) { vistaActual.cambiarParams(params); return; }
  vistaActual?.salir?.(); vistaActual = null; idActual = id;
  for (const [k, f] of Object.entries(marcos)) { const visible = k === id; f.classList.toggle("oculto", !visible); decir(f, { tipo: "visible", visible }); }
  [...vista.children].forEach(c => { if (!c.matches("iframe")) c.remove(); });

  if (a.marco) {
    vista.className = "contenido lleno";
    let f = marcos[id];
    if (!f) {
      f = marcos[id] = document.createElement("iframe");
      f.className = "marco"; f.title = a.titulo; f.dataset.mismoOrigen = "1";
      f.src = urlMarco(a, params); vista.append(f);
    } else if (params.toString()) f.src = urlMarco(a, params);
    return;
  }
  vista.className = "contenido";
  const cont = document.createElement("div"); vista.append(cont);
  cont.innerHTML = '<div class="cargando">Cargando…</div>';
  try {
    const mod = await a.vista();
    if (leerRuta().id !== id) return;
    vistaActual = mod.default; await vistaActual.entrar(cont, params);
  } catch (e) { cont.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}
function urlMarco(a, params) {
  const p = new URLSearchParams(params);
  // ?ruta=ronda/17 abre esa página dentro del marco (p. ej. desde el Calendario de rondas), sin salir de TRAZA.
  const ruta = p.get("ruta"); p.delete("ruta");
  p.set("embebido", "1"); p.set("tema", tema());
  return a.marco + "?" + p.toString() + (ruta ? "#/" + ruta : a.hash ? "#" + a.hash : "");
}

/* Mensajes de las páginas en marco: un enlace a /graficas salta al área Gráficas. */
addEventListener("message", e => {
  if (e.origin !== location.origin || !e.data?.gestor || e.data.tipo !== "ir") return;
  const url = String(e.data.url || ""); if (!url.startsWith("/graficas")) return;
  const p = new URLSearchParams(url.split("?")[1] || ""); p.delete("embebido"); p.delete("tema");
  location.hash = "#/graficas" + (p.toString() ? "?" + p : "");
});

/* ---------------- Indicador de HISTORIAN03 (16-12-2026) ----------------
   Verde: responde · gris: no responde (¿VPN?) · ámbar: en pausa tras fallas · pulso: leyendo. Clic: última lectura, tags nuevos
   y «Sincronizar ahora» (lee HISTORIAN03 —máx. una vez por minuto—, detecta tags nuevos y copia a temperatura y presión).
   Los tags nuevos que este usuario no ha visto se cuentan sobre el indicador y se avisan al aparecer. */
const HIST_TXT = { conectado: "Conectado", desconectado: "Sin conexión", pausa: "En pausa", leyendo: "Sincronizando…", comprobando: "Comprobando…", desactivado: "Desactivado" };
let hist = null, histTimer = null, histVisto = localStorage.getItem("traza-hist-visto") || "", histAvisado = "";
let sincPedida = null, novMostrada = 0;   // novedades de la sincronización (ver verNovedades)
async function consultarHistorian() {
  clearTimeout(histTimer);
  try { hist = await api("/api/historian/estado"); } catch { hist = hist ? { ...hist, conexion: "desconectado" } : null; }
  pintarHistorian();
  revisarNovedades();
  histTimer = setTimeout(consultarHistorian, sincPedida ? 2000 : hist?.conexion === "leyendo" ? 3000 : 60000);
}
function pintarHistorian() {
  if (!hist) return;
  const b = $("#hist-btn"), n = $("#hist-n"), s = hist.sincronizacion || {};
  b.dataset.estado = hist.conexion; $(".hist-txt", b).textContent = hist.conexion === "conectado" ? "Historian" : HIST_TXT[hist.conexion] || "Historian";
  const sinVer = (hist.nuevos || []).filter(x => x.asignado > histVisto);
  const error = s.ok === false && s.fin;
  n.textContent = error && !sinVer.length ? "!" : String(sinVer.length); n.classList.toggle("oculto", !sinVer.length && !error);
  b.title = `HISTORIAN03: ${HIST_TXT[hist.conexion] || hist.conexion}${hist.ultima_lectura ? ` · última lectura ${fecha(hist.ultima_lectura)}` : ""}${sinVer.length ? ` · ${sinVer.length} tag(s) nuevo(s)` : ""}`;
  // Aviso evidente: una vez por tanda de tags nuevos.
  const clave = sinVer.map(x => x.tid).join(",");
  if (sinVer.length && clave !== histAvisado) { histAvisado = clave; avisar(`${sinVer.length} tag${sinVer.length === 1 ? "" : "s"} nuevo${sinVer.length === 1 ? "" : "s"} en el Historian. Clic en «Historian» para verlos.`); }
  if (!$("#hist-panel").classList.contains("oculto")) pintarPanelHistorian();
}
function pintarPanelHistorian() {
  const h = hist, s = h.sincronizacion || {}, p = $("#hist-panel");
  const sinVer = new Set((h.nuevos || []).filter(x => x.asignado > histVisto).map(x => x.tid));
  const puede = portal.yo?.tecnico || portal.yo?.admin;
  p.innerHTML = `<div class="hist-cab"><i class="hist-luz" data-estado="${h.conexion}"></i><b>HISTORIAN03</b><span class="chip">${esc(HIST_TXT[h.conexion] || h.conexion)}</span></div>
    <dl class="hist-datos">
      <dt>Última lectura</dt><dd>${h.ultima_lectura ? `${fecha(h.ultima_lectura)} <span class="tenue">${hace(h.ultima_lectura)}</span>` : "—"}</dd>
      <dt>Conexión</dt><dd>${h.comprobado ? `comprobada ${hace(h.comprobado)}` : "—"}${h.conexion === "desconectado" ? ' <span class="tenue">· ¿está conectada la VPN?</span>' : ""}${h.pausa_hasta ? ` <span class="tenue">· en pausa hasta las ${new Date(h.pausa_hasta).toLocaleTimeString("es-CR", { hour: "2-digit", minute: "2-digit" })}</span>` : ""}</dd>
      ${s.fin ? `<dt>Última sincronización</dt><dd>${fecha(s.fin)}${s.por ? ` <span class="tenue">· ${esc(s.por)}</span>` : ""}</dd>` : ""}
    </dl>
    ${s.en_curso || h.conexion === "leyendo" ? `<div class="hist-msj">${esc(s.paso || "Sincronizando…")}</div>`
      : s.fin && s.ok === false ? `<div class="hist-msj error">${esc(s.mensaje)}</div>` : s.fin ? `<div class="hist-msj ok">${esc((s.mensaje || "").split(" Gestor")[0].split(" Verificaciones")[0])}</div>` : ""}
    ${puede ? `<button class="boton primario" id="hist-sinc" type="button" ${h.conexion === "leyendo" ? "disabled" : ""}>${icono("refrescar")} Sincronizar ahora</button>
      <p class="tenue hist-nota">Lee HISTORIAN03, detecta tags nuevos y actualiza TRAZA, Temperatura y Presión. Al terminar muestra qué cambió.</p>`
      + (h.novedades?.ultima_con_cambios ? `<button class="boton" id="hist-nov" type="button">Ver los últimos cambios</button>` : "") : ""}
    <div class="hist-nuevos"><h4>Tags nuevos <span class="tenue">(últimos 14 días)</span>${sinVer.size ? ` <span class="chip nuevo">${sinVer.size} sin ver</span>` : ""}</h4>
      ${(h.nuevos || []).length ? `<ul>${h.nuevos.slice(0, 40).map(x => `<li class="${sinVer.has(x.tid) ? "sin-ver" : ""}"><a href="#" data-tid="${esc(x.tid)}"><b class="mono">${esc(x.nombre || x.tid)}</b></a>
          <span class="tenue">${esc([x.central, x.unidad].filter(Boolean).join(" · "))}${x.descripcion ? " · " + esc(x.descripcion) : ""} · ${fecha(x.asignado, false)}</span></li>`).join("")}</ul>`
        : '<div class="tenue">No hay tags nuevos en los últimos 14 días.</div>'}</div>`;
  p.querySelectorAll("[data-tid]").forEach(a => a.onclick = async ev => { ev.preventDefault(); cerrarHistorian(); (await import("./ficha.js")).abrirFicha(a.dataset.tid); });
  $("#hist-nov", p)?.addEventListener("click", () => { cerrarHistorian(); verNovedades({ ultima: true }); });
  $("#hist-sinc", p)?.addEventListener("click", async ev => {
    ev.currentTarget.disabled = true;
    sincPedida = { t: Date.now(), inicio: null };
    try { hist = await api("/api/historian/sincronizar", { metodo: "POST", cuerpo: {} }); sincPedida.inicio = hist?.sincronizacion?.inicio || null; sincPedida.listo = true; avisar("Sincronizando con HISTORIAN03… Al terminar se muestra qué cambió."); }
    catch (e) { sincPedida = { error: e.message, listo: true }; }
    consultarHistorian();
  });
}
/* ---- Novedades de la sincronización (30-12-2026) ----
   Tras «Sincronizar ahora» el modal aparece siempre (con o sin cambios). Las lecturas automáticas con cambios que esta persona
   no vio lo abren solas; al cerrarlo («Cerrar», ✕ o Esc) quedan vistas en TRAZA para esta cuenta. Solo informativo: sin enlaces a los tags. */
async function verNovedades({ manual = false, ultima = false } = {}) {
  cerrarHistorian();
  const { abrirNovedades } = await import("./novedades.js");
  const s = hist?.sincronizacion || {}, nov = hist?.novedades || {};
  const marcar = hasta => hasta > 0 && api("/api/historian/novedades/vista", { metodo: "POST", cuerpo: { hasta } })
    .then(() => { if (hist?.novedades) hist.novedades = { ...hist.novedades, vista: Math.max(hasta, hist.novedades.vista || 0), pendientes: 0 }; pintarHistorian(); }).catch(() => { });
  if (manual) {
    novMostrada = Math.max(novMostrada, nov.ultima_con_cambios || 0);   // cerrado con ✕ no vuelve a abrirse solo
    if (s.ok === false && s.corrida == null && !(s.copias || []).length) return abrirNovedades(null, { error: s.mensaje || "No se pudo sincronizar." });   // ni leyó ni copió
    // Lo de esta lectura y lo anterior que esta persona no había visto. Si no se volvió a leer (se leyó hace menos de un minuto),
    // lo que no había visto y lo que llegó ahora a Temperatura y Presión.
    const desde = s.corrida ? Math.min(nov.vista ?? s.corrida - 1, s.corrida - 1) : nov.vista ?? nov.ultima_lectura ?? 0;
    const d = await api(`/api/historian/novedades?desde=${desde}`).catch(() => null);
    const sinLeer = s.corrida == null ? (s.mensaje || "").split(" Gestor")[0].split(" Verificaciones")[0] : "";
    abrirNovedades(d, { mensaje: sinLeer, copias: s.corrida == null ? s.copias : null, error: s.ok === false && !(s.copias || []).some(c => c.ok === false) ? s.mensaje : null }, () => marcar(d?.hasta || 0));   // si solo falló la copia, lo dice su sección
    return;
  }
  if (ultima) {   // «Ver los últimos cambios» del panel: la última lectura con cambios, aunque ya se haya visto
    const d = await api(`/api/historian/novedades?corrida=${nov.ultima_con_cambios}`).catch(e => ({ error: e.message }));
    return abrirNovedades(d?.error ? null : d, { titulo: "Últimos cambios en HISTORIAN03", error: d?.error }, () => marcar(d?.hasta || 0));
  }
  const d = await api(`/api/historian/novedades?desde=${nov.vista || 0}`).catch(() => null);
  if (!d?.hay_cambios) { if (d?.hasta) marcar(d.hasta); return; }
  abrirNovedades(d, { titulo: "Cambios en HISTORIAN03" }, () => marcar(d.hasta));
}
function revisarNovedades() {
  if (!hist) return;
  const s = hist.sincronizacion || {};
  if (sincPedida?.listo) {
    if (s.en_curso && !sincPedida.inicio) sincPedida.inicio = s.inicio;   // «listo»: ya respondió el pedido (antes se ve la sincronización anterior)
    const termino = !s.en_curso && s.fin && (!sincPedida.inicio || s.inicio === sincPedida.inicio || Date.now() - sincPedida.t > 12 * 60000);
    if (termino || sincPedida.error) { const err = sincPedida.error; sincPedida = null; err ? (cerrarHistorian(), import("./novedades.js").then(m => m.abrirNovedades(null, { error: err }))) : verNovedades({ manual: true }); }
    return;
  }
  if (sincPedida) return;
  const nov = hist.novedades;
  if (nov?.pendientes > 0 && nov.ultima_con_cambios > novMostrada && !document.querySelector("#nov-modal")) { novMostrada = nov.ultima_con_cambios; verNovedades(); }
}
function abrirHistorian() {
  const p = $("#hist-panel"); if (!hist) return;
  pintarPanelHistorian(); p.classList.remove("oculto"); $("#hist-btn").setAttribute("aria-expanded", "true");
  // Al abrir el panel, los tags nuevos quedan vistos (el contador se apaga; en la lista siguen resaltados hasta cerrarlo).
  const ult = (hist.nuevos || []).map(x => x.asignado).sort().pop();
  if (ult && ult > histVisto) { histVisto = ult; localStorage.setItem("traza-hist-visto", ult); $("#hist-n").classList.add("oculto"); }
}
function cerrarHistorian() { $("#hist-panel").classList.add("oculto"); $("#hist-btn").setAttribute("aria-expanded", "false"); }
$("#hist-btn").addEventListener("click", e => { e.stopPropagation(); $("#hist-panel").classList.contains("oculto") ? abrirHistorian() : cerrarHistorian(); });
document.addEventListener("click", e => { if (!e.target.closest(".hist-menu")) cerrarHistorian(); });
addEventListener("keydown", e => { if (e.key === "Escape" && !$("#hist-panel").classList.contains("oculto")) { cerrarHistorian(); e.stopImmediatePropagation(); } }, true);
/* ---------------- Visor de pruebas y tags (16-12-2026) ----------------
   Una sola pantalla de prueba o de tag (la de su herramienta, sin menús), abierta encima de lo que se esté viendo: Metrología,
   Temperatura o Presión la piden igual. Esc, ✕, clic fuera o «Volver» en el primer paso la cierran y lo de abajo sigue como estaba;
   si dentro se aprobó o corrigió algo, al cerrar se refresca lo de abajo. */
window.TRAZA_VISOR = (() => {
  let caja = null;
  const v = {
    cambio: false,
    abierto: () => !!caja,
    abrir(mag, ruta) {
      if (!/^(ct|cp)$/.test(mag)) return;
      v.cerrar(true); v.cambio = false;
      caja = document.createElement("div"); caja.className = "visor";
      caja.innerHTML = `<div class="visor-caja" role="dialog" aria-modal="true" aria-label="Prueba o tag">
        <button class="visor-x boton-icono" type="button" title="Cerrar (Esc)" aria-label="Cerrar">${icono("cerrar")}</button>
        <iframe title="Prueba o tag" data-mismo-origen="1" src="/${mag}/?visor=1&embebido=1&tema=${tema()}#/${ruta}"></iframe></div>`;
      caja.addEventListener("mousedown", e => { if (e.target === caja) v.cerrar(); });
      caja.querySelector(".visor-x").onclick = () => v.cerrar();
      document.body.append(caja); document.body.classList.add("con-visor");
      const f = caja.querySelector("iframe"); f.onload = () => { try { f.contentWindow.focus(); } catch { } };
    },
    cerrar(silencio) {
      if (!caja) return;
      caja.remove(); caja = null; document.body.classList.remove("con-visor");
      if (!silencio) dispatchEvent(new CustomEvent("traza-visor-cerrado", { detail: { cambio: v.cambio } }));
    },
  };
  addEventListener("keydown", e => { if (e.key === "Escape" && caja) { e.preventDefault(); e.stopImmediatePropagation(); v.cerrar(); } }, true);
  // Lo de abajo, si era una herramienta (Temperatura o Presión), se vuelve a pintar en la misma posición.
  addEventListener("traza-visor-cerrado", e => {
    if (!e.detail.cambio) return;
    for (const f of Object.values(marcos)) { try { const w = f.contentWindow, y = w.scrollY; Promise.resolve(w.navegar?.()).then(() => w.scrollTo(0, y)); } catch { } }
  });
  return v;
})();
/* ---------------- Búsqueda global (Ctrl+K, solo administradores) ---------------- */
let paleta = null;
function abrirBuscar() {
  if (paleta || !portal.yo?.admin) return;
  paleta = document.createElement("div"); paleta.className = "paleta";
  paleta.innerHTML = `<div class="caja" role="dialog" aria-label="Buscar tag"><div class="entrada">${icono("buscar")}<input id="q-buscar" placeholder="CUBU_U1_CEG_TEMP, TG-000123, temp aceite cubu…" autocomplete="off" spellcheck="false"></div>
    <ul id="r-buscar"><li class="tenue" style="display:block">Escriba al menos 2 caracteres. Cada palabra puede estar en el nombre, la descripción, el TG-, el topic o la central.</li></ul>
    <div class="pista"><span><kbd>↑</kbd> <kbd>↓</kbd> elegir</span><span><kbd>Enter</kbd> abrir ficha</span><span><kbd>Esc</kbd> cerrar</span></div></div>`;
  document.body.append(paleta);
  const inp = $("#q-buscar"), ul = $("#r-buscar");
  let sel = 0, res = [], tempo = null, pedido = 0;
  const pintar = () => { ul.querySelectorAll("li[data-tid]").forEach((li, i) => li.classList.toggle("sel", i === sel)); ul.querySelector("li.sel")?.scrollIntoView({ block: "nearest" }); };
  inp.addEventListener("input", () => {
    clearTimeout(tempo);
    tempo = setTimeout(async () => {
      const q = inp.value.trim(); if (q.length < 2) return;
      const n = ++pedido;
      try {
        const r = await api("/api/situacion/buscar?" + new URLSearchParams({ q, max: 12 }));
        if (n !== pedido) return;
        res = r.tags || []; sel = 0;
        ul.innerHTML = res.length ? res.map(t => `<li data-tid="${esc(t.tid)}"><span class="nombre">${esc(t.nombre)}</span>
            <span class="lado">${t.central ? `<span class="chip">${esc(t.central)}</span>` : ""}${chipSalud(t.salud)}<span class="chip mono">${esc(t.tid)}</span></span>
            <span class="desc">${esc(t.descripcion || "Sin descripción")}${t.topic ? ` · <span class="tenue">${esc(t.topic)}</span>` : ""}</span></li>`).join("")
          : `<li class="tenue" style="display:block">Ningún tag coincide con «${esc(q)}».</li>`;
        if (r.total > res.length) ul.insertAdjacentHTML("beforeend", `<li class="tenue" style="display:block;font-size:12px">${fmt(r.total)} resultados; se muestran los primeros ${res.length}.
          <a href="#/tags?q=${encodeURIComponent(q)}" id="ver-todos">Ver todos en Tags</a></li>`);
        $("#ver-todos")?.addEventListener("click", cerrarBuscar);
        pintar();
      } catch (e) { ul.innerHTML = `<li class="aviso" style="display:block">${esc(e.message)}</li>`; }
    }, 180);
  });
  inp.addEventListener("keydown", e => {
    if (e.key === "ArrowDown") { sel = Math.min(sel + 1, res.length - 1); pintar(); e.preventDefault(); }
    if (e.key === "ArrowUp") { sel = Math.max(sel - 1, 0); pintar(); e.preventDefault(); }
    if (e.key === "Enter" && res[sel]) { cerrarBuscar(); abrirFicha(res[sel].tid); }
  });
  ul.addEventListener("click", e => { const li = e.target.closest("li[data-tid]"); if (li) { cerrarBuscar(); abrirFicha(li.dataset.tid); } });
  paleta.addEventListener("mousedown", e => { if (e.target === paleta) cerrarBuscar(); });
  inp.focus();
}
function cerrarBuscar() { paleta?.remove(); paleta = null; }
addEventListener("keydown", e => {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") { if (!portal.yo?.admin) return; e.preventDefault(); paleta ? cerrarBuscar() : abrirBuscar(); }
  else if (e.key === "Escape") { if (paleta) cerrarBuscar(); else if (!$("#menu-usuario").classList.contains("oculto")) cerrarMenuUsuario(); else if ($("#ficha").classList.contains("abierta")) cerrarFicha(); }
});
$("#abrir-buscar").addEventListener("click", abrirBuscar);

/* ---------------- Arranque ---------------- */
$("#marca-svg").innerHTML = marca;
$("#ic-buscar").innerHTML = icono("buscar");
$("#ic-campana").innerHTML = icono("alertas");
$("#ic-abajo").innerHTML = icono("abajo");
$("#plegar").innerHTML = icono("menu");
pintarBotonTema();
addEventListener("hashchange", mostrar);
(async () => {
  try { portal.yo = await api("/api/portal"); }
  catch (e) { $("#vista").innerHTML = `<div class="aviso">${esc(e.message)}</div>`; return; }
  const y = portal.yo;
  document.documentElement.dataset.perfil = y.admin ? "admin" : y.tecnico ? "tecnico" : "dominio";   // 30-12-2026: la ficha del tag, de solo lectura para técnicos
  areas = AREAS.filter(a => a.id && puede(a)); porId = Object.fromEntries(areas.map(a => [a.id, a]));
  $("#avatar").textContent = iniciales(y.nombre);
  $("#nombre-sup").textContent = y.nombre;
  $("#usuario-btn").title = `${y.nombre} · ${y.owner ? "Owner" : NOMBRE_PERFIL[y.perfil] || y.perfil}`;
  $("#abrir-buscar").classList.toggle("oculto", !y.admin);
  $("#campana").classList.toggle("oculto", !y.admin);
  consultarHistorian();
  pintarMenu(); pintarMenuUsuario();
  mostrar();
  if (y.admin && leerRuta().id !== "situacion") api("/api/situacion").then(actualizarCuentas).catch(() => { });
})();
