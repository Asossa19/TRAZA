// TRAZA · Metrología (antes «Calendario de rondas», fase 1b, 06-12-2026; expediente de la ronda desde el 15-12-2026). Una ronda es un paro de unidad: ese día se sacan todos los sensores y se
// verifican los de temperatura (Verificaciones, /ct) y los de presión (Gestor CP, /cp). El calendario vive en la base de TRAZA;
// los dos módulos guardan una copia con los mismos ids. Técnicos y administradores lo ven; solo los administradores lo cambian.
import { $, esc, fmt, fecha, api, icono, avisar } from "../comun.js";

const ESTADO = { programada: ["Programada", "g-baja"], en_curso: ["En curso", "nuevo"], atrasada: ["Atrasada", "g-alta"], cerrada: ["Cerrada", "bien"] };
const MESES = ["Ene", "Feb", "Mar", "Abr", "May", "Jun", "Jul", "Ago", "Sep", "Oct", "Nov", "Dic"];
// 14-12-2026: una ronda abarca una o varias unidades («U1,COM»); ninguna marcada = toda la central.
const ordenU = u => u === "COM" ? 900 : /^U\d+$/.test(u) ? +u.slice(1) : 800;
const unidadesDe = ug => String(ug || "").split(/[,;+ ]+/).map(x => x.trim().toUpperCase()).filter(Boolean).sort((a, b) => ordenU(a) - ordenU(b));
const unidadesTxt = ug => unidadesDe(ug).map(u => u === "COM" ? "Comunes" : u).join(" + ") || "toda la central";
const unidadesCorto = ug => unidadesDe(ug).join("-");
let raiz, anio, central, datos = null;

const chipEstado = r => `<span class="chip ${(ESTADO[r.estado] || ["", ""])[1]}">${esc((ESTADO[r.estado] || [r.estado])[0])}</span>`;
const dia = iso => iso ? new Date(iso + "T12:00:00").toLocaleDateString("es-CR", { day: "2-digit", month: "short", year: "numeric" }) : "—";
// El nombre suele empezar con la central («CHAZ 2026-S2»): no se repite.
const nombreRonda = r => {
  const u = unidadesCorto(r.unidad_gen), pre = `${r.central}${u ? " " + u : ""}`;
  return r.nombre.toUpperCase().startsWith(r.central.toUpperCase()) ? (u && !r.nombre.toUpperCase().includes(u) ? `${r.nombre} · ${unidadesTxt(r.unidad_gen)}` : r.nombre) : `${pre} · ${r.nombre}`;
};
function avanceHtml(a, enlace) {
  if (!a) return '<span class="tenue">—</span>';
  if (a.error) return `<span class="tenue" title="${esc(a.error)}">sin datos</span>`;
  const pct = a.tags ? Math.round(100 * a.probados / a.tags) : 0;
  return `<div class="avance-r" title="${a.probados} de ${a.tags} probados · ${a.aprobados} aprobados · ${a.por_aprobar} por aprobar">
    <span class="barra-r"><i style="width:${pct}%"></i></span><span class="mono">${a.probados}/${a.tags}</span>${a.por_aprobar ? `<span class="chip g-media">${a.por_aprobar} por aprobar</span>` : ""}${enlace || ""}</div>`;
}

// Metrología (15-12-2026): #/rondas = calendario; #/rondas?ronda=17 = expediente de esa ronda.
let rondaAbierta = null;
export default {
  async entrar(cont, params) {
    raiz = cont; anio = +params.get("anio") || new Date().getFullYear(); central = params.get("central") || "";
    rondaAbierta = +params.get("ronda") || null;
    if (rondaAbierta) return expediente(rondaAbierta, params.get("pestana"));
    return calendario();
  },
  cambiarParams(params) {
    const id = +params.get("ronda") || null;
    if (id) { if (id !== rondaAbierta) { rondaAbierta = id; expediente(id, params.get("pestana")); } return; }
    const a = +params.get("anio") || anio, c = params.get("central") ?? central;
    if (rondaAbierta) { rondaAbierta = null; anio = a; central = c; calendario(); return; }
    if (a !== anio || c !== central) { anio = a; central = c; cargar(); }
  },
};
/* Vuelve a pintar lo que esté a la vista (calendario o expediente) tras un cambio. */
const recargar = () => rondaAbierta ? expediente(rondaAbierta, pestanaActual) : cargar();

/* ---------- Inicio de Metrología (16-12-2026): las rondas del año arriba (la más reciente primero), después el calendario y los
   destinatarios del informe general. Las rondas son la puerta de entrada: cada fila abre el expediente de la ronda. ---------- */
async function calendario() {
    raiz.innerHTML = `
      <div class="tarjeta met-rondas">
        <div class="filtros met-cab">
          <h2>Rondas</h2>
          <button class="boton-icono borde" id="r-ant" type="button" aria-label="Año anterior">‹</button>
          <b id="r-anio" style="font-size:16px;min-width:48px;text-align:center"></b>
          <button class="boton-icono borde" id="r-sig" type="button" aria-label="Año siguiente">›</button>
          <select class="campo" id="r-central" style="flex:0 1 200px" aria-label="Central"><option value="">Todas las centrales</option></select>
          <span class="suave" id="r-cuenta"></span>
          <span style="margin-left:auto"></span>
          <button class="boton primario oculto" id="r-nueva" type="button">${icono("mas")} Nueva ronda</button>
        </div>
        <div class="kpis compactos" id="r-kpis"></div>
        <div id="r-lista"><div class="cargando">Cargando las rondas…</div></div>
      </div>
      <div class="tarjeta" style="margin-top:16px"><h2>Calendario <span class="tenue" style="font-weight:400">· una fila por central; cada barra es una ronda</span></h2><div id="r-linea"></div></div>
      <div class="tarjeta" style="margin-top:16px"><h2>Destinatarios del informe general <span class="tenue" style="font-weight:400">· una sola lista para todas las rondas</span></h2><div id="r-dest"><div class="cargando">Cargando…</div></div></div>`;
    pintarDestinatarios();
    $("#r-ant", raiz).onclick = () => { anio--; cargar(); };
    $("#r-sig", raiz).onclick = () => { anio++; cargar(); };
    $("#r-central", raiz).onchange = e => { central = e.target.value; guardar(); pintar(); };
    $("#r-nueva", raiz).onclick = () => formulario(null);
    await cargar();
}

function guardar() {
  const p = new URLSearchParams(); if (anio !== new Date().getFullYear()) p.set("anio", anio); if (central) p.set("central", central);
  history.replaceState(null, "", "#/rondas" + (p.toString() ? "?" + p : ""));
}

async function cargar() {
  guardar(); $("#r-anio", raiz).textContent = anio;
  try { datos = await api(`/api/rondas?anio=${anio}`); pintar(); }
  catch (e) { $("#r-lista", raiz).innerHTML = `<div class="aviso">${esc(e.message)}</div>`; $("#r-linea", raiz).innerHTML = ""; }
}

const INFORME = r => r.cerrada
  ? (r.informe_rev != null ? `<span class="chip bien">Rev. ${r.informe_rev}</span>` : '<span class="chip g-media">Por emitir</span>')
  : '<span class="tenue">Al cerrar</span>';

function pintar() {
  const sel = $("#r-central", raiz);
  sel.innerHTML = `<option value="">Todas las centrales</option>` + datos.centrales.map(c => `<option ${c === central ? "selected" : ""}>${esc(c)}</option>`).join("");
  $("#r-nueva", raiz).classList.toggle("oculto", !datos.puede_editar);
  const ini = `${anio}-01-01`, fin = `${anio}-12-31`;
  const delAnio = datos.rondas.filter(r => (!central || r.central === central) && r.fin >= ini && r.inicio <= fin);
  const n = e => delAnio.filter(r => r.estado === e).length;
  $("#r-cuenta", raiz).textContent = `${fmt(delAnio.length)} ronda${delAnio.length === 1 ? "" : "s"} en ${anio}`;
  $("#r-kpis", raiz).innerHTML = [["en_curso", "En curso", "var(--acento)"], ["atrasada", "Atrasadas (sin cerrar)", "var(--alta)"], ["programada", "Programadas", "var(--baja)"], ["cerrada", "Cerradas", "var(--bien)"]]
    .map(([e, t, k]) => `<div class="kpi" style="--k:${k}"><div class="et">${t}</div><div class="n">${fmt(n(e))}</div></div>`).join("");

  // Lista: la más reciente arriba.
  const lista = [...delAnio].sort((a, b) => b.inicio.localeCompare(a.inicio) || b.fin.localeCompare(a.fin) || a.central.localeCompare(b.central));
  $("#r-lista", raiz).innerHTML = !lista.length ? `<div class="vacio">No hay rondas en ${anio}${central ? " para " + esc(central) : ""}.${datos.puede_editar ? " Use «Nueva ronda» para programar un paro." : ""}</div>` : `
    <table class="tabla tabla-rondas"><thead><tr><th>Ronda</th><th style="width:200px">Fechas</th><th style="width:110px">Estado</th><th style="width:190px">Temperatura</th><th style="width:190px">Presión</th><th style="width:110px">Informe</th><th style="width:24px"></th></tr></thead><tbody>
    ${lista.map(r => `<tr class="fila" data-id="${r.id}" tabindex="0"><td><b class="nom">${esc(nombreRonda(r))}</b>${r.tipo === "puntual" ? ` <span class="chip g-taller">puntual · ${r.tags.length} tags</span>` : ""}
        <div class="tenue">${esc(r.tecnicos.join(", ") || "Todos los técnicos")}</div></td>
      <td>${dia(r.inicio)} – ${dia(r.fin)}</td><td>${chipEstado(r)}</td><td>${avanceHtml(r.avance?.ct)}</td><td>${avanceHtml(r.avance?.cp)}</td>
      <td>${INFORME(r)}</td><td class="ir">›</td></tr>`).join("")}</tbody></table>`;
  raiz.querySelectorAll("#r-lista [data-id]").forEach(f => {
    f.onclick = () => detalle(+f.dataset.id);
    f.onkeydown = e => { if (e.key === "Enter") detalle(+f.dataset.id); };
  });

  // Calendario del año: una fila por central, cada ronda es una barra en sus fechas.
  const dias = (Date.UTC(anio + 1, 0, 1) - Date.UTC(anio, 0, 1)) / 864e5;
  const doy = iso => { const [y, m, d] = iso.split("-").map(Number); return Math.min(Math.max((Date.UTC(y, m - 1, d) - Date.UTC(anio, 0, 1)) / 864e5, 0), dias); };
  const centrales = [...new Set([...(central ? [central] : datos.centrales), ...delAnio.map(r => r.central)])].sort();
  const hoy = new Date(), hoyIso = `${hoy.getFullYear()}-${String(hoy.getMonth() + 1).padStart(2, "0")}-${String(hoy.getDate()).padStart(2, "0")}`;
  const marcaHoy = hoy.getFullYear() === anio ? `<span class="hoy-r" style="left:${(doy(hoyIso) + .5) / dias * 100}%" title="Hoy"></span>` : "";
  $("#r-linea", raiz).innerHTML = !centrales.length ? '<div class="vacio">No hay centrales en el catálogo.</div>' : `
    <div class="linea-r">
      <div class="fila-r cab"><div class="nom-r"></div><div class="pista-r">${MESES.map((m, i) => `<span class="mes-r" style="left:${doy(`${anio}-${String(i + 1).padStart(2, "0")}-01`) / dias * 100}%">${m}</span>`).join("")}</div></div>
      ${centrales.map(c => `<div class="fila-r"><div class="nom-r">${esc(c)}</div><div class="pista-r">${MESES.map((_, i) => `<span class="div-r" style="left:${doy(`${anio}-${String(i + 1).padStart(2, "0")}-01`) / dias * 100}%"></span>`).join("")}${marcaHoy}
        ${delAnio.filter(r => r.central === c).map(r => { const a = doy(r.inicio < ini ? ini : r.inicio), b = doy(r.fin > fin ? fin : r.fin) + 1;
          return `<button type="button" class="barra-ronda e-${r.estado}" data-id="${r.id}" style="left:${a / dias * 100}%;width:calc(${(b - a) / dias * 100}% + 2px)" title="${esc(nombreRonda(r))} · ${dia(r.inicio)} – ${dia(r.fin)} · ${esc((ESTADO[r.estado] || [r.estado])[0])}"></button>`; }).join("")}
      </div></div>`).join("")}
    </div>
    <div class="leyenda-r tenue">${Object.entries(ESTADO).map(([e, [t]]) => `<span><i class="barra-ronda e-${e}"></i>${t}</span>`).join("")}<span>Haga clic en una barra para abrir la ronda.</span></div>`;
  raiz.querySelectorAll(".linea-r [data-id]").forEach(b => b.onclick = () => detalle(+b.dataset.id));
}

/* ---------- Ventana: ver la ronda (y, si es administrador, editarla) ---------- */
function ventana(titulo) {
  const m = document.createElement("div"); m.className = "modal";
  m.innerHTML = `<div class="caja-modal" role="dialog" aria-label="${esc(titulo)}" style="width:min(720px,100%)"><header><b>${esc(titulo)}</b><button class="boton-icono" data-x aria-label="Cerrar">${icono("cerrar")}</button></header><div class="cuerpo-modal"></div></div>`;
  document.body.append(m);
  const cerrar = () => { m.remove(); removeEventListener("keydown", tecla, true); };
  const tecla = e => { if (e.key === "Escape") { e.stopImmediatePropagation(); cerrar(); } };
  addEventListener("keydown", tecla, true);
  m.querySelector("[data-x]").onclick = cerrar; m.addEventListener("mousedown", e => { if (e.target === m) cerrar(); });
  return { cuerpo: m.querySelector(".cuerpo-modal"), cerrar };
}

/* ================= Metrología · expediente de la ronda (15-12-2026) =================
   Una página por ronda con todo lo que la junta: avance de temperatura y presión, tags y pruebas, informe general,
   SharePoint, correo e historial. Cerrar, reabrir (con motivo), editar y eliminar: solo administradores.
   Los tags y pruebas de cada magnitud los da su módulo (/ct y /cp, api/rondas/{id}); el informe, el .zip, SharePoint y el
   correo, el servicio común de documentos de la ronda (las mismas rutas en /ct y /cp; aquí se usa /ct). */
const MAG = [
  { clave: "ct", titulo: "Temperatura", area: "calibraciones", api: "/ct/api" },
  { clave: "cp", titulo: "Presión", area: "presion", api: "/cp/api" },
];
const EST_TAG = { pendiente: ["Sin prueba", ""], por_aprobar: ["Por aprobar", "g-media"], aprobada: ["Aprobada", "bien"], rechazada: ["Rechazada", "g-alta"] };
const RES = { cumple: ["Cumple", "bien"], no_cumple: ["No cumple", "g-alta"] };
// 16-12-2026: dos pestañas. «Informe general» (la principal: el PDF, sus acciones, envíos, versiones e historial) y «Tags y pruebas»
// (temperatura y presión lado a lado, cada una con su avance). Las direcciones viejas (?pestana=documentos|resumen|historial) caen en «informe».
const PESTANAS = [["informe", "Informe general"], ["tags", "Tags y pruebas"]];
const PARA_DEFECTO = "IPE_Automatizacion@Coopelesca.co.cr";
let pestanaActual = "informe", exp = null;

/* Las API de los módulos responden {error} (el portal, {message}). */
async function apiMod(url, { metodo = "GET", cuerpo } = {}) {
  let r;
  try {
    r = await fetch(url, { method: metodo, credentials: "same-origin", cache: "no-store",
      headers: cuerpo !== undefined ? { "Content-Type": "application/json" } : {}, body: cuerpo !== undefined ? JSON.stringify(cuerpo) : undefined });
  } catch { throw new Error("Sin conexión con el servidor de TRAZA."); }
  let j = null; try { j = await r.json(); } catch { }
  if (!r.ok) throw new Error(j?.error || j?.message || `Error ${r.status}`);
  return j;
}
const enArea = (area, ruta) => `#/${area}?ruta=${ruta}`;
const chipDe = (mapa, v) => v && mapa[v] ? `<span class="chip ${mapa[v][1]}">${esc(mapa[v][0])}</span>` : '<span class="tenue">—</span>';

function cuentas(tags) {
  const n = e => tags.filter(t => t.estado_ronda === e).length;
  return { tags: tags.length, aprobadas: n("aprobada"), por_aprobar: n("por_aprobar"), pendientes: n("pendiente"), rechazadas: n("rechazada"),
    cumplen: tags.filter(t => t.estado_ronda === "aprobada" && t.resultado_ronda === "cumple").length,
    no_cumplen: tags.filter(t => t.estado_ronda === "aprobada" && t.resultado_ronda === "no_cumple").length };
}

function detalle(id) {   // desde el Inicio: abre la ronda (Esc o «‹ Inicio» regresan al mismo año y central)
  const p = new URLSearchParams(); if (anio !== new Date().getFullYear()) p.set("anio", anio); if (central) p.set("central", central); p.set("ronda", id);
  location.hash = "#/rondas?" + p;
}
const urlInicio = () => { const p = new URLSearchParams(); if (anio !== new Date().getFullYear()) p.set("anio", anio); if (central) p.set("central", central); return "#/rondas" + (p.toString() ? "?" + p : ""); };
// Al cerrar el visor tras aprobar o corregir algo, la ronda se vuelve a consultar (avance, KPIs, informe).
addEventListener("traza-visor-cerrado", e => { if (e.detail.cambio && rondaAbierta && exp?.id === rondaAbierta && location.hash.startsWith("#/rondas")) expediente(exp.id, pestanaActual); });
// Esc dentro de una ronda vuelve al Inicio (las ventanas abiertas se cierran primero: atrapan su propio Esc).
addEventListener("keydown", e => {
  if (e.key !== "Escape" || !rondaAbierta || !location.hash.startsWith("#/rondas") || document.querySelector(".modal")) return;
  if (e.target.closest?.("input, textarea, select, [contenteditable=true]")) { e.target.blur(); return; }
  location.hash = urlInicio();
});

async function expediente(id, pestana) {
  pestanaActual = PESTANAS.some(p => p[0] === pestana) ? pestana : "informe";
  raiz.innerHTML = '<div class="cargando">Cargando la ronda…</div>';
  let d;
  try { d = await api(`/api/rondas/${id}`); }
  catch (e) { raiz.innerHTML = `<div class="aviso">${esc(e.message)}</div><p><a href="#/rondas">‹ Volver al Inicio</a></p>`; return; }
  if (rondaAbierta !== id) return;
  const r = d.ronda, admin = !!d.puede_editar;
  const [mags] = await Promise.all([
    Promise.all(MAG.map(async m => { try { return { ...m, tags: (await apiMod(`${m.api}/rondas/${id}`)).tags || [] }; } catch (e) { return { ...m, tags: [], error: e.message }; } })),
    admin ? api(`/api/rondas?anio=${r.inicio.slice(0, 4)}`).then(x => { datos = x; }).catch(() => { }) : null,
  ]);
  if (rondaAbierta !== id) return;
  exp = { id, r, admin, mags };
  raiz.innerHTML = `
    <div class="tarjeta exp-cab">
      <a class="exp-volver" href="${urlInicio()}" title="Volver al Inicio de Metrología (Esc)">‹ Inicio <span class="tecla">Esc</span></a>
      <div class="cab-prueba">
        <div><h2 class="exp-titulo">${esc(nombreRonda(r))} ${chipEstado(r)}</h2>
          <div class="tenue">${dia(r.inicio)} – ${dia(r.fin)} · ${r.tipo === "puntual" ? `ronda puntual (${r.tags.length} tags)` : "ronda completa"} · ${r.unidad_gen ? "unidades " + esc(unidadesTxt(r.unidad_gen)) : "toda la central"} · técnicos: ${esc(r.tecnicos.join(", ") || "todos")}</div></div>
        ${admin ? `<div class="botones">
          <button class="boton" type="button" id="x-editar">Editar</button>
          ${r.cerrada ? '<button class="boton" type="button" id="x-reabrir">Reabrir</button>' : '<button class="boton primario" type="button" id="x-cerrar">Cerrar la ronda</button>'}
          <button class="boton-icono borde" type="button" id="x-borrar" title="Eliminar la ronda (solo si no tiene pruebas)" aria-label="Eliminar la ronda">${icono("borrar")}</button></div>` : ""}
      </div>
      <div class="exp-res">${mags.map(m => { const k = cuentas(m.tags), pct = k.tags ? Math.round(100 * k.aprobadas / k.tags) : 0;
        return `<div class="exp-res-m"><div class="exp-res-t"><b>${esc(m.titulo)}</b><span class="barra-r"><i style="width:${pct}%"></i></span><b>${pct} %</b><span class="tenue">${k.aprobadas}/${k.tags}</span></div>
          <div class="exp-res-k"><span style="--k:var(--bien)"><b>${k.cumplen}</b> cumplen</span><span style="--k:var(--alta)"><b>${k.no_cumplen}</b> no cumplen</span><span style="--k:var(--media)"><b>${k.por_aprobar}</b> por aprobar</span><span><b>${k.pendientes + k.rechazadas}</b> sin prueba aprobada</span></div></div>`; }).join("")}</div>
      <div class="segmentos grande exp-pestanas" role="tablist">${PESTANAS.map(([k, t]) => `<button type="button" role="tab" data-p="${k}" aria-selected="${k === pestanaActual}">${t}</button>`).join("")}</div>
    </div>
    <div id="x-cuerpo"></div>`;
  raiz.querySelectorAll("[data-p]").forEach(b => b.onclick = () => { pestanaActual = b.dataset.p; raiz.querySelectorAll("[data-p]").forEach(x => x.setAttribute("aria-selected", String(x === b))); urlPestana(); pintarPestana(); });
  if (admin) {
    $("#x-editar", raiz).onclick = () => formulario(r);
    $("#x-cerrar", raiz)?.addEventListener("click", cerrarRonda);
    $("#x-reabrir", raiz)?.addEventListener("click", reabrirRonda);
    $("#x-borrar", raiz).onclick = async () => {
      if (!confirm(`¿Eliminar la ronda ${nombreRonda(r)}? Solo se puede si no tiene pruebas de temperatura ni de presión.`)) return;
      try { await api(`/api/rondas/${id}`, { metodo: "DELETE" }); avisar("Ronda eliminada."); location.hash = "#/rondas"; }
      catch (e) { avisar(e.message, "error"); }
    };
  }
  pintarPestana();
}
function urlPestana() {
  const p = new URLSearchParams(location.hash.split("?")[1] || "");
  pestanaActual === "informe" ? p.delete("pestana") : p.set("pestana", pestanaActual);
  history.replaceState(null, "", "#/rondas?" + p);
}
function pintarPestana() {
  const c = $("#x-cuerpo", raiz);
  ({ informe: pInforme, tags: pTags })[pestanaActual](c);
}

/* ---------- Tags y pruebas: temperatura y presión lado a lado, con un filtro común (central, unidad, estado) ---------- */
const FILTRO_EST = [["", "Todos los estados"], ["pendiente", "Sin prueba"], ["por_aprobar", "Por aprobar"], ["aprobada", "Aprobadas"], ["rechazada", "Rechazadas"], ["cumple", "Cumplen"], ["no_cumple", "No cumplen"]];
let fCentral = "", fUnidad = "", fEstado = "";
function pTags(c) {
  const { r, mags, id } = exp;
  const cen = t => t.central || r.central, uni = t => t.unidad_gen || "—";
  const todas = mags.flatMap(m => m.tags);
  const centrales = [...new Set(todas.map(cen))].sort(), unidades = [...new Set(todas.map(uni))].sort((a, b) => ordenU(a) - ordenU(b));
  if (!centrales.includes(fCentral)) fCentral = ""; if (!unidades.includes(fUnidad)) fUnidad = "";
  const opc = (l, v, todos) => `<option value="">${todos}</option>` + l.map(x => `<option ${x === v ? "selected" : ""}>${esc(x)}</option>`).join("");
  c.innerHTML = `<div class="tarjeta" style="margin-bottom:16px"><div class="filtros">
      <select class="campo" id="f-cen" style="flex:0 1 200px" aria-label="Central">${opc(centrales, fCentral, "Todas las centrales")}</select>
      <select class="campo" id="f-uni" style="flex:0 1 180px" aria-label="Unidad">${opc(unidades, fUnidad, "Todas las unidades")}</select>
      <select class="campo" id="f-est" style="flex:0 1 200px" aria-label="Estado">${FILTRO_EST.map(([k, t]) => `<option value="${k}" ${k === fEstado ? "selected" : ""}>${t}</option>`).join("")}</select>
      <span class="suave" id="f-n"></span>
      <span class="tenue" style="margin-left:auto">Clic en un tag: abre su prueba (o su ficha) encima; Esc la cierra.</span>
    </div></div>
    <div class="exp-mags" id="x-cols"></div>`;
  const pintar = () => {
    const base = t => (!fCentral || cen(t) === fCentral) && (!fUnidad || uni(t) === fUnidad);
    const est = t => !fEstado || (fEstado === "cumple" || fEstado === "no_cumple" ? t.estado_ronda === "aprobada" && t.resultado_ronda === fEstado : t.estado_ronda === fEstado);
    let vistos = 0, total = 0;
    $("#x-cols", c).innerHTML = mags.map(m => {
      const sub = m.tags.filter(base), vis = sub.filter(est); vistos += vis.length; total += m.tags.length;
      const k = cuentas(sub), pct = k.tags ? Math.round(100 * k.aprobadas / k.tags) : 0;
      return `<div class="tarjeta exp-mag">
        <h3>${esc(m.titulo)}<a class="enlace-h3" href="${enArea(m.area, "ronda/" + id)}">Abrir en ${esc(m.titulo)} ${icono("derecha")}</a></h3>
        ${m.error ? `<div class="aviso">${esc(m.error)}</div>` : !m.tags.length ? '<div class="vacio">Esta ronda no tiene tags de esta magnitud.</div>' : `
        <div class="exp-avance"><span class="barra-r"><i style="width:${pct}%"></i></span><b>${pct} %</b><span class="tenue">${k.aprobadas} de ${k.tags} tags con prueba aprobada</span></div>
        <div class="kpis compactos">
          <div class="kpi"><div class="et">Tags</div><div class="n">${k.tags}</div></div>
          <div class="kpi" style="--k:var(--bien)"><div class="et">Cumplen</div><div class="n">${k.cumplen}</div></div>
          <div class="kpi" style="--k:var(--alta)"><div class="et">No cumplen</div><div class="n">${k.no_cumplen}</div></div>
          <div class="kpi" style="--k:var(--media)"><div class="et">Por aprobar</div><div class="n">${k.por_aprobar}</div></div>
          <div class="kpi"><div class="et">Sin prueba aprobada</div><div class="n">${k.pendientes + k.rechazadas}</div></div>
        </div>
        ${k.por_aprobar ? `<div class="exp-nota">${k.por_aprobar} prueba${k.por_aprobar === 1 ? "" : "s"} esperan la revisión técnica del ingeniero. <a href="${enArea(m.area, "ronda/" + id)}">Revisarlas en ${esc(m.titulo)} ›</a></div>` : ""}
        ${!vis.length ? '<div class="vacio">Ningún tag con ese filtro.</div>' : `<table class="tabla exp-tags"><thead><tr><th>Tag</th><th style="width:105px">Estado</th><th style="width:95px">Resultado</th><th style="width:95px">Prueba</th></tr></thead><tbody>
          ${vis.map(t => `<tr class="fila" data-mag="${m.clave}" data-ir="${t.prueba_ronda ? "prueba/" + t.prueba_ronda : "tag/" + encodeURIComponent(t.tid)}" title="Abrir ${t.prueba_ronda ? "la prueba" : "el tag"}">
            <td><b class="mono">${esc(t.tag || t.tid)}</b>${t.agregado ? ' <span class="chip g-taller">agregado</span>' : ""}<div class="tenue">${esc(uni(t))} · ${esc(t.descripcion || "")}</div></td>
            <td>${chipDe(EST_TAG, t.estado_ronda)}</td><td>${t.estado_ronda === "aprobada" ? chipDe(RES, t.resultado_ronda) : '<span class="tenue">—</span>'}</td>
            <td>${t.fecha_ronda ? dia(t.fecha_ronda.slice(0, 10)) : '<span class="tenue">—</span>'}</td></tr>`).join("")}</tbody></table>`}`}
      </div>`;
    }).join("");
    $("#f-n", c).textContent = `${vistos} de ${total} tags`;
    c.querySelectorAll("[data-ir]").forEach(f => f.onclick = () => window.TRAZA_VISOR.abrir(f.dataset.mag, f.dataset.ir));
  };
  $("#f-cen", c).onchange = e => { fCentral = e.target.value; pintar(); };
  $("#f-uni", c).onchange = e => { fUnidad = e.target.value; pintar(); };
  $("#f-est", c).onchange = e => { fEstado = e.target.value; pintar(); };
  pintar();
}

/* ---------- Informe general (pestaña principal) ----------
   Arriba: estado y acciones (PDF, .zip, SharePoint, correo); en medio, el PDF (la revisión vigente, otra elegida o el borrador);
   abajo: envíos, versiones y, contraídos, los datos de la ronda y su historial. Los técnicos lo ven; emitir, enviar y SharePoint: administradores.
   El informe se EMITE (Rev. 0, 1, …) con la ronda cerrada; cada revisión queda congelada y se firma a nombre de quien la emite. */
const EST_INF = {
  abierta: ["Ronda abierta", ""], por_emitir: ["Por emitir", "g-media"], emitida: ["Emitido", "bien"], con_cambios: ["Cambios sin emitir", "g-alta"],
};
async function pInforme(c) {
  const { id, r } = exp;
  c.innerHTML = '<div class="cargando">Consultando el informe de la ronda…</div>';
  let d;
  try { d = await apiMod(`/ct/api/rondas/${id}/documentos`); } catch (e) { c.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; return; }
  if (pestanaActual !== "informe" || exp?.id !== id) return;
  const adm = !!d.puede_editar, ig = d.informe_general, ems = ig.emisiones, ult = ems[ems.length - 1];
  let bloque = "";
  if (ig.estado === "abierta") bloque = `<p class="tenue">El informe general se emite con la ronda <b>cerrada</b>${adm ? ": ciérrela cuando estén aprobadas las pruebas, revise el borrador y emítalo" : ""}.${ult ? ` La Rev. ${ult.revision} ya emitida se conserva; al volver a cerrar se podrá emitir la Rev. ${ig.siguiente}.` : ""}</p>`;
  else if (ig.estado === "por_emitir") bloque = `<p>La ronda está cerrada y su informe general todavía <b>no se ha emitido</b>. Abajo está el <b>borrador</b>${adm ? "; si está correcto, emítalo: se firma a su nombre, queda congelado como <b>Rev. 0</b> y se publica en SharePoint" : ""}.</p>`;
  else if (ig.estado === "con_cambios") bloque = `<div class="exp-alerta"><b>Hay cambios posteriores a la Rev. ${ult.revision}</b> que no están en el informe emitido:
      <ul class="exp-cambios">${ig.cambios.map(x => `<li>${esc(x)}</li>`).join("")}</ul></div>`;
  if (ult && d.sin_enviar && ig.estado !== "con_cambios" && adm)
    bloque += `<div class="exp-nota grande" style="margin:10px 0 0">La <b>Rev. ${ult.revision}</b> todavía no se ha enviado${d.envios.length ? ` (la Rev. ${d.envios[0].revision} sí)` : ""}. Se propone a ${esc(d.propuesta.origen)}: <b>${esc(d.propuesta.para)}</b>${d.propuesta.cc ? ` · CC ${esc(d.propuesta.cc)}` : ""}.</div>`;
  const borrador = ig.estado === "por_emitir" || ig.estado === "con_cambios";
  const acciones = `
    ${adm && borrador ? `<button class="boton primario" type="button" data-a="emitir">Emitir Rev. ${ig.siguiente}</button>` : ""}
    ${ult ? `<button class="boton" type="button" data-rev="${ult.revision}" title="Descargar el PDF de la Rev. ${ult.revision}">Descargar PDF</button>` : ""}
    ${adm ? `<button class="boton" type="button" data-a="zip" title="El informe y el PDF y el Excel de cada prueba aprobada">Descargar .zip</button>` : ""}
    ${adm && d.sharepoint ? `<button class="boton" type="button" data-a="sp" title="Pone al día la carpeta de la ronda en SharePoint y la abre">SharePoint</button><a class="boton" href="${esc(d.carpeta)}" target="_blank" rel="noopener" title="Abrir la carpeta de la ronda en SharePoint">${icono("externo")} Carpeta</a>` : ""}
    ${adm ? `<button class="boton ${ult && d.sin_enviar && ig.estado !== "con_cambios" ? "primario" : ""}" type="button" data-a="correo" ${ult ? "" : 'disabled title="Disponible al emitir el informe"'}>Enviar por correo${ult && d.sin_enviar && d.envios.length ? " (reenvío)" : ""}</button>` : ""}
    ${adm && ig.estado === "emitida" ? `<a href="#" class="tenue" data-a="emitir" style="margin-left:auto">Emitir una nueva revisión…</a>` : ""}`;
  const fuente = ult ? `/ct/api/rondas/${id}/informe.pdf?rev=${ult.revision}&ver=true` : borrador ? `/ct/api/rondas/${id}/borrador.html` : null;
  c.innerHTML = `
    <div class="tarjeta exp-inf">
      <div class="exp-inf-cab"><h3>Informe general <span class="chip ${EST_INF[ig.estado][1]}">${EST_INF[ig.estado][0]}${ult && ig.estado !== "por_emitir" ? ` · Rev. ${ult.revision}` : ""}</span></h3>
        <div class="botones">${acciones}</div></div>
      ${bloque}
      ${ig.estado === "con_cambios" ? `<div class="segmentos" style="margin-top:12px" role="group" aria-label="Documento a la vista">
          <button type="button" class="activo" data-ver="${fuente}">Rev. ${ult.revision} emitida</button><button type="button" data-ver="/ct/api/rondas/${id}/borrador.html">Borrador de la Rev. ${ig.siguiente}</button></div>` : ""}
      ${fuente ? `<div class="exp-visor"><iframe id="x-visor" src="${fuente}" title="Informe general"></iframe></div>`
        : '<div class="vacio exp-visor-vacio">El informe general se verá aquí al cerrar la ronda.</div>'}
    </div>
    <div class="tarjeta" style="margin-top:16px"><h3>Envíos del informe</h3>
      ${!d.envios.length ? '<div class="vacio">El informe de esta ronda todavía no se ha enviado.</div>' : `<table class="tabla"><thead><tr><th style="width:170px">Fecha</th><th style="width:90px">Revisión</th><th style="width:170px">Envió</th><th>Destinatarios</th><th style="width:170px">Forma</th></tr></thead><tbody>
        ${d.envios.map(e => `<tr><td>${e.registrado ? dia(e.enviado.slice(0, 10)) : fecha(e.enviado)}</td><td><b>Rev. ${e.revision}</b></td><td>${esc(e.nombre || e.cuenta)}</td>
          <td>${e.para ? esc(e.para) + (e.cc ? `<div class="tenue">CC ${esc(e.cc)}</div>` : "") : '<span class="tenue">No registrados</span>'}${e.nota ? `<div class="tenue">${esc(e.nota)}</div>` : ""}${!e.salio ? '<div class="tenue">Quedó en la Bandeja de salida de Outlook.</div>' : ""}</td>
          <td>${e.registrado ? '<span class="tenue">Anotado a mano</span>' : e.modo === "enlaces" ? "Enlaces a SharePoint" : esc(e.adjuntos || "Adjuntos")}</td></tr>`).join("")}</tbody></table>`}
    </div>
    <div class="tarjeta" style="margin-top:16px"><h3>Versiones del informe</h3>
      ${!ems.length ? '<div class="vacio">Todavía no hay versiones emitidas.</div>' : `<table class="tabla"><thead><tr><th style="width:150px">Revisión</th><th style="width:170px">Emitido</th><th style="width:170px">Firma</th><th>Motivo</th><th style="width:150px"></th></tr></thead><tbody>
        ${[...ems].reverse().map(e => `<tr><td><b>Rev. ${e.revision}</b>${e === ult ? ' <span class="chip bien">vigente</span>' : ""}</td><td>${fecha(e.emitido)}</td><td>${esc(e.firma || e.emitido_por)}</td>
          <td class="suave">${e.registrada ? "Informe ya enviado antes de las emisiones; registrado como Rev. 0 sin regenerarlo." : e.revision === 0 ? "Emisión original." : esc(e.motivo)}
            ${e.cambios ? `<details><summary class="tenue">Cambios</summary><ul class="exp-cambios">${e.cambios.split("\n").map(x => `<li>${esc(x)}</li>`).join("")}</ul></details>` : ""}</td>
          <td><div class="botones" style="display:flex;gap:6px"><button class="boton" type="button" data-ver="/ct/api/rondas/${id}/informe.pdf?rev=${e.revision}&ver=true" title="Ver arriba">Ver</button><button class="boton" type="button" data-rev="${e.revision}">Descargar</button></div></td></tr>`).join("")}</tbody></table>`}
    </div>
    <details class="tarjeta exp-plegable" style="margin-top:16px"><summary><h3>Datos de la ronda</h3></summary>${datosRonda(r)}</details>
    <details class="tarjeta exp-plegable" style="margin-top:16px" id="x-hist"><summary><h3>Historial de la ronda</h3></summary><div class="cargando">Cargando…</div></details>`;
  const en = (a, fn) => c.querySelectorAll(`[data-a="${a}"]`).forEach(b => b.addEventListener("click", ev => { ev.preventDefault(); fn(ev); }));
  en("emitir", () => emitir(ig));
  c.querySelectorAll("[data-rev]").forEach(b => b.onclick = bajar(`/ct/api/rondas/${id}/informe.pdf?rev=${b.dataset.rev}`, d.informe, "Descargando…"));
  c.querySelectorAll("[data-ver]").forEach(b => b.onclick = () => {
    const v = $("#x-visor", c); if (!v) return; v.src = b.dataset.ver;
    c.querySelectorAll(".segmentos [data-ver]").forEach(x => x.classList.toggle("activo", x.dataset.ver === b.dataset.ver));
    v.scrollIntoView({ behavior: "smooth", block: "start" });
  });
  en("zip", bajar(`/ct/api/rondas/${id}/descargar`, d.zip, "Preparando…"));
  en("correo", () => abrirCorreo(id));
  en("sp", async ev => {
    const sp = ev.currentTarget, txt = sp.textContent; sp.disabled = true; sp.textContent = "Subiendo…";
    try {
      const j = await apiMod(`/ct/api/rondas/${id}/sharepoint`, { metodo: "POST", cuerpo: {} });
      if (!j.subido) { avisar("Los documentos se guardaron, pero OneDrive todavía los está subiendo. Abra la carpeta en un momento.", "error"); return; }
      avisar(j.archivos || j.retirados ? `Listo en SharePoint: ${j.archivos} archivo(s) nuevos o actualizados${j.retirados ? `, ${j.retirados} pasado(s) a «Retirados»` : ""}.` : "SharePoint ya tenía todos los documentos de la ronda al día.");
      if (j.carpeta) window.open(j.carpeta, "_blank", "noopener");
    } catch (e) { avisar(e.message, "error"); }
    finally { sp.disabled = false; sp.textContent = txt; }
  });
  const hist = $("#x-hist", c);
  hist.addEventListener("toggle", () => { if (hist.open && !hist.dataset.listo) { hist.dataset.listo = "1"; historial(hist); } });
}
function datosRonda(r) {
  return `<table class="tabla exp-datos"><tbody>
    <tr><td>Central</td><td><b>${esc(r.central)}</b> · ${r.unidad_gen ? esc(unidadesTxt(r.unidad_gen)) : "toda la central"}</td></tr>
    <tr><td>Periodo</td><td>${dia(r.inicio)} – ${dia(r.fin)}</td></tr>
    <tr><td>Tipo</td><td>${r.tipo === "puntual" ? `Puntual: ${r.tags.length} tags elegidos` : "Completa: todos los sensores de las unidades del paro"}${r.tipo === "completa" && (r.tags.length || r.excluidos?.length) ? ` <span class="tenue">(${r.tags.length} agregado${r.tags.length === 1 ? "" : "s"} y ${r.excluidos?.length || 0} quitado${r.excluidos?.length === 1 ? "" : "s"} a mano)</span>` : ""}</td></tr>
    <tr><td>Técnicos</td><td>${esc(r.tecnicos.join(", ") || "Todos los técnicos")}</td></tr>
    ${r.notas ? `<tr><td>Notas</td><td>${esc(r.notas)}</td></tr>` : ""}
    <tr><td>Estado</td><td>${chipEstado(r)}${r.cerrada_en ? ` <span class="tenue">cerrada el ${fecha(r.cerrada_en)} por ${esc(r.cerrada_por || "—")}</span>` : ""}</td></tr>
    <tr><td>Registro</td><td class="tenue">Creada ${fecha(r.creado)} por ${esc(r.creado_por || "—")}${r.modificado && r.modificado !== r.creado ? ` · último cambio ${fecha(r.modificado)} por ${esc(r.modificado_por || "—")}` : ""}</td></tr>
  </tbody></table>`;
}

/* Emitir la revisión siguiente: Rev. 0 sin motivo; Rev. N con motivo obligatorio y la lista de cambios detectados. */
function emitir(ig) {
  const { r, id } = exp, rev = ig.siguiente;
  const { cuerpo, cerrar } = ventana(`Emitir la Rev. ${rev} del informe general · ${nombreRonda(r)}`);
  cuerpo.innerHTML = `<form class="form-eq" style="border:0;padding:0;background:none" novalidate>
    <div class="ancho">Se genera el informe general con las pruebas aprobadas, <b>firmado a su nombre</b>, y queda <b>congelado</b> como Rev. ${rev} en el servidor y en SharePoint. No se puede modificar: una corrección posterior exige emitir otra revisión.</div>
    ${rev > 0 ? `${ig.cambios.length ? `<div class="ancho"><b>Cambios desde la Rev. ${rev - 1}</b> (van en la portada):<ul class="exp-cambios">${ig.cambios.map(x => `<li>${esc(x)}</li>`).join("")}</ul></div>` : `<div class="aviso ancho">No hay cambios en las pruebas desde la Rev. ${rev - 1}.</div>`}
      <label class="ancho">Motivo de la Rev. ${rev} (obligatorio)<textarea class="campo" name="motivo" rows="3" maxlength="500" placeholder="Por ejemplo: se corrigió la prueba de CHOCO2_U2_… (lectura del patrón mal registrada)"></textarea></label>` : ""}
    <span class="error oculto ancho" id="x-eerr"></span>
    <div class="botones ancho"><button class="boton primario" type="submit">Emitir Rev. ${rev}</button><button class="boton" type="button" data-borr>${icono("externo")} Ver borrador</button><button class="boton" type="button" data-cancelar>Cancelar</button></div></form>`;
  const f = $("form", cuerpo), el = $("#x-eerr", f);
  f.querySelector("[data-cancelar]").onclick = cerrar;
  f.querySelector("[data-borr]").onclick = () => window.open(`/ct/api/rondas/${id}/borrador.html`, "_blank", "noopener");
  f.motivo?.focus();
  f.onsubmit = async e => {
    e.preventDefault();
    const motivo = f.motivo?.value.trim() || null;
    if (rev > 0 && (!motivo || motivo.length < 5)) { el.textContent = "Escriba el motivo de la revisión (al menos 5 caracteres)."; el.classList.remove("oculto"); return; }
    const b = f.querySelector("[type=submit]"); b.disabled = true; b.textContent = "Generando y congelando el PDF…";
    try {
      const j = await apiMod(`/ct/api/rondas/${id}/emitir`, { metodo: "POST", cuerpo: { motivo } });
      cerrar(); avisar(`Rev. ${j.revision} emitida: ${j.archivo}${j.sharepoint ? " (también en SharePoint)" : ""}.`);
      await expediente(id, "informe");
      if (j.revision > 0 && confirm(`Se emitió la Rev. ${j.revision}. ¿Preparar el correo para reenviarla, con el motivo y los cambios?`)) abrirCorreo(id);
    } catch (x) { el.textContent = x.message; el.classList.remove("oculto"); b.disabled = false; b.textContent = `Emitir Rev. ${rev}`; }
  };
}

// Descarga con el nombre que da el servidor.
const bajar = (ruta, defecto, espera) => async ev => {
  const b = ev.currentTarget, txt = b.textContent;
  b.disabled = true; b.textContent = espera;
  try {
    const resp = await fetch(ruta, { credentials: "same-origin" });
    if (!resp.ok) { let m = ""; try { m = (await resp.json()).error; } catch { } throw new Error(m || "Error " + resp.status); }
    const cd = resp.headers.get("Content-Disposition") || "";
    const nombre = decodeURIComponent(cd.match(/filename\*=UTF-8''([^;]+)/)?.[1] || cd.match(/filename="?([^";]+)"?/)?.[1] || defecto);
    const url = URL.createObjectURL(await resp.blob());
    const a = document.createElement("a"); a.href = url; a.download = nombre; document.body.append(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 30000);
    avisar(`Descargado: ${nombre}`);
  } catch (e) { avisar(e.message, "error"); }
  finally { b.disabled = false; b.textContent = txt; }
};

/* Ventana «Nuevo correo» (tipo Outlook) con la vista previa del correo tal como llegará; el mensaje se escribe en el recuadro punteado. */
async function abrirCorreo(id) {
  let v;
  try { v = await apiMod(`/ct/api/rondas/${id}/correo/vista`); } catch (e) { avisar(e.message, "error"); return; }
  if (!v.local) { avisar("«Enviar por correo» usa el Outlook de la PC donde corre TRAZA: solo funciona desde esa PC.", "error"); return; }
  const [nPdf, nZip] = v.adjuntos;
  const RECIENTES = "traza.correo.recientes";
  const recientes = (() => { try { return JSON.parse(localStorage.getItem(RECIENTES)) || []; } catch { return []; } })();
  const { cuerpo, cerrar } = ventana(`Nuevo correo · Informe general de ronda · Rev. ${v.revision ?? 0}`);
  cuerpo.closest(".caja-modal").style.width = "min(900px, 100%)";
  cuerpo.innerHTML = `<form class="correo" novalidate>
    <div class="correo-campos">
      <div class="correo-fila"><span>Para</span><input name="para" type="text" autocomplete="email" list="x-para" value="${esc(v.propuesta?.para || PARA_DEFECTO)}" placeholder="correo@coopelesca.co.cr; otro@coopelesca.co.cr">
        <datalist id="x-para">${[...new Set([PARA_DEFECTO, ...recientes])].map(x => `<option value="${esc(x)}">`).join("")}</datalist></div>
      <div class="correo-fila"><span>CC</span><input name="cc" type="text" autocomplete="off" list="x-cc" value="${esc(v.propuesta?.cc || "")}" placeholder="(opcional)"><datalist id="x-cc">${recientes.map(x => `<option value="${esc(x)}">`).join("")}</datalist></div>
      <div class="correo-fila"><span>Asunto</span><input name="asunto" type="text" maxlength="250" value="${esc(v.asunto)}"></div>
      ${v.sharepoint ? `<div class="correo-fila correo-adjs"><span>Documentos</span><div>
        <label class="correo-ficha"><input type="radio" name="modo" value="enlaces" checked><b>Enlaces a SharePoint</b> <span class="tenue">(recomendado: una sola copia en DIPE › TRAZA)</span></label>
        <label class="correo-ficha"><input type="radio" name="modo" value="adjuntos"><b>Adjuntar archivos</b></label></div></div>` : ""}
      <div class="correo-fila correo-adjs" id="x-adj"${v.enlaces ? ' style="display:none"' : ""}><span>Adjuntos</span><div>
        <label class="correo-ficha"><input type="checkbox" name="pdf" checked><b>${esc(nPdf)}</b></label>
        <label class="correo-ficha"><input type="checkbox" name="zip" checked><b>${esc(nZip)}</b></label></div></div>
    </div>
    <div class="correo-barra" role="toolbar" aria-label="Formato del mensaje">
      <button type="button" class="boton" data-c="bold" title="Negrita"><b>N</b></button><button type="button" class="boton" data-c="italic" title="Cursiva"><i>K</i></button><button type="button" class="boton" data-c="underline" title="Subrayado"><u>S</u></button>
      <span class="sep"></span><button type="button" class="boton" data-c="insertUnorderedList">• Lista</button><button type="button" class="boton" data-c="insertOrderedList">1. Lista</button>
      <span class="sep"></span><button type="button" class="boton" data-c="removeFormat">Quitar formato</button>
      <span class="correo-nota">Escriba en el recuadro punteado; el resto del correo lo arma TRAZA.</span>
    </div>
    <div class="correo-hoja"></div>
    <p class="tenue" style="margin:8px 0">Destinatarios propuestos: ${esc(v.propuesta?.origen || "la lista general")}. ${v.buzon ? `Sale del buzón ${esc(v.buzon)}, las respuestas le llegan a usted y queda en el historial de envíos de la ronda.` : "Se envía desde su cuenta con Outlook, sin abrirlo, y queda en sus Elementos enviados y en el historial de envíos de la ronda."} Separe varias direcciones con «;».</p>
    <span class="error oculto" id="x-cerr"></span>
    <div class="botones"><button class="boton primario" type="submit">Enviar</button>${v.buzon ? "" : `<button class="boton" type="button" data-borrador title="Abre este correo como borrador en Outlook, con los adjuntos">Abrir en Outlook</button>`}<button class="boton" type="button" data-cancelar>Cancelar</button></div>
  </form>`;
  const f = $("form", cuerpo), err = t => { const e = $("#x-cerr", f); e.textContent = t; e.classList.remove("oculto"); };
  let editor;
  const pintarCorreo = (x, msg) => { $(".correo-hoja", f).innerHTML = x.antes + '<div class="correo-editor" contenteditable="true" spellcheck="true" lang="es"></div>' + x.despues; editor = $(".correo-editor", f); editor.innerHTML = msg; };
  pintarCorreo(v, v.mensaje);
  const enlaces = () => !!f.querySelector('[name="modo"][value="enlaces"]')?.checked;
  let modoAnt = v.enlaces ? "enlaces" : "adjuntos";
  const repintar = async () => {
    try {
      const modo = enlaces() ? "enlaces" : "adjuntos";
      $("#x-adj", f).style.display = modo === "enlaces" ? "none" : "";
      const x = await apiMod(`/ct/api/rondas/${id}/correo/vista?pdf=${f.pdf.checked}&zip=${f.zip.checked}&enlaces=${modo === "enlaces"}`);
      const limpio = s => s.replace(/\s+/g, " ").trim();
      pintarCorreo(x, limpio(editor.innerHTML) === limpio(v.mensajes ? v.mensajes[modoAnt] : "") ? x.mensaje : editor.innerHTML); modoAnt = modo;
    } catch { }
  };
  f.querySelectorAll('[name="pdf"],[name="zip"],[name="modo"]').forEach(x => x.onchange = repintar);
  f.querySelectorAll(".correo-barra [data-c]").forEach(b => { b.onmousedown = e => e.preventDefault(); b.onclick = () => { editor.focus(); document.execCommand(b.dataset.c, false, null); }; });
  f.querySelector("[data-cancelar]").onclick = cerrar;
  const enviar = async (borrador, boton) => {
    const fd = new FormData(f), txt = boton.textContent;
    if (!borrador && !String(fd.get("para") || "").trim()) return err("Escriba al menos un destinatario en «Para».");
    if (!enlaces() && !fd.get("pdf") && !fd.get("zip")) return err("Elija al menos un adjunto.");
    boton.disabled = true; boton.textContent = borrador ? "Abriendo…" : enlaces() ? "Guardando en SharePoint y enviando…" : "Enviando…";
    try {
      const j = await apiMod(`/ct/api/rondas/${id}/correo`, { metodo: "POST", cuerpo: {
        ...(borrador ? {} : { para: fd.get("para"), cc: fd.get("cc") }), asunto: fd.get("asunto"), mensaje_html: editor.innerHTML, pdf: !!fd.get("pdf"), zip: !!fd.get("zip"), enlaces: enlaces() } });
      cerrar();
      if (borrador) { avisar("Borrador abierto en Outlook."); return; }
      try { localStorage.setItem(RECIENTES, JSON.stringify([...new Set([...(j.para || []), ...(j.cc || []), ...recientes].map(x => x.toLowerCase()))].slice(0, 25))); } catch { }
      avisar((j.salio === false ? "Correo listo: quedó en la Bandeja de salida de Outlook y saldrá en cuanto Outlook se conecte." : `Correo enviado a ${(j.para || []).join(", ")}${j.cc?.length ? " (CC " + j.cc.join(", ") + ")" : ""}.`)
        + (j.subido === false ? " Aviso: OneDrive todavía estaba subiendo los documentos; los enlaces funcionarán en cuanto termine." : ""));
      if (exp?.id === id && pestanaActual === "informe") pintarPestana();   // historial de envíos al día
    } catch (e) { err(e.message); }
    finally { boton.disabled = false; boton.textContent = txt; }
  };
  f.onsubmit = e => { e.preventDefault(); enviar(false, f.querySelector("[type=submit]")); };
  f.querySelector("[data-borrador]")?.addEventListener("click", e => enviar(true, e.currentTarget));
  f.cc.focus();
}

/* ---------- Historial de la ronda (contraído al pie del Informe general; se carga al abrirlo) ---------- */
const ACCION = { crear: "Creada", editar: "Editada", cerrar: "Cerrada", reabrir: "Reabierta", eliminar: "Eliminada", emitir: "Informe emitido", registrar: "Informe registrado", enviar: "Informe enviado", tag_agregado: "Tag agregado", tag_quitado: "Tag quitado", tag_restituido: "Tag restituido" };
async function historial(el) {
  const caja = el.querySelector(".cargando") || el.appendChild(document.createElement("div"));
  let cs;
  try { cs = await api(`/api/rondas/${exp.id}/cambios`); } catch (e) { caja.outerHTML = `<div class="aviso">${esc(e.message)}</div>`; return; }
  caja.outerHTML = `${!cs.length ? '<div class="vacio">Sin cambios registrados.</div>' : `<table class="tabla"><thead><tr><th style="width:170px">Fecha</th><th style="width:130px">Cuenta</th><th style="width:150px">Acción</th><th>Detalle</th></tr></thead><tbody>
    ${cs.map(x => `<tr><td>${fecha(x.cuando)}</td><td>${esc(x.cuenta)}</td><td><b>${esc(ACCION[x.accion] || x.accion)}</b></td><td class="suave">${esc(x.detalle || "")}</td></tr>`).join("")}</tbody></table>`}
    <p class="tenue" style="margin:10px 0 0">Alta, edición, cierre, reapertura con su motivo, tags agregados o quitados, emisiones y envíos del informe.</p>`;
}

/* ---------- Cerrar y reabrir (administradores) ---------- */
function cerrarRonda() {
  const { r, mags, id } = exp;
  const sin = mags.map(m => [m.titulo, cuentas(m.tags)]).filter(([, k]) => k.tags);
  const pend = sin.reduce((s, [, k]) => s + k.pendientes + k.rechazadas, 0), porAp = sin.reduce((s, [, k]) => s + k.por_aprobar, 0);
  const { cuerpo, cerrar } = ventana("Cerrar la ronda " + nombreRonda(r));
  cuerpo.innerHTML = `<form class="form-eq" style="border:0;padding:0;background:none" novalidate>
    <div class="ancho">Al cerrar la ronda ya no se registran pruebas en ella. Después, en «Informe general», revise el borrador y emítalo.</div>
    <table class="tabla ancho"><thead><tr><th>Magnitud</th><th>Tags</th><th>Aprobados</th><th>Por aprobar</th><th>Sin prueba aprobada</th></tr></thead><tbody>
      ${sin.map(([t, k]) => `<tr><td>${esc(t)}</td><td>${k.tags}</td><td>${k.aprobadas}</td><td>${k.por_aprobar}</td><td>${k.pendientes + k.rechazadas}</td></tr>`).join("")}</tbody></table>
    ${porAp ? `<div class="aviso ancho">Hay ${porAp} prueba${porAp === 1 ? "" : "s"} por aprobar: revíselas antes de cerrar para que entren en el informe.</div>` : ""}
    ${pend + porAp ? `<div class="tenue ancho">${pend + porAp} tag${pend + porAp === 1 ? "" : "s"} saldrán en el informe como «Sin prueba aprobada».</div>` : ""}
    <span class="error oculto ancho" id="x-cerr"></span>
    <div class="botones ancho"><button class="boton primario" type="submit">Cerrar la ronda</button><button class="boton" type="button" data-cancelar>Cancelar</button></div></form>`;
  const f = $("form", cuerpo); f.querySelector("[data-cancelar]").onclick = cerrar;
  f.onsubmit = async e => {
    e.preventDefault(); const b = f.querySelector("[type=submit]"); b.disabled = true;
    try { await api(`/api/rondas/${id}`, { metodo: "PUT", cuerpo: { ...pedido(r), cerrada: true } }); avisar("Ronda cerrada. Revise el borrador del informe general y emítalo."); cerrar(); pestanaActual = "informe"; urlPestana(); recargar(); }
    catch (x) { const el = $("#x-cerr", f); el.textContent = x.message; el.classList.remove("oculto"); b.disabled = false; }
  };
}
function reabrirRonda() {
  const { r, id } = exp;
  const { cuerpo, cerrar } = ventana("Reabrir la ronda " + nombreRonda(r));
  cuerpo.innerHTML = `<form class="form-eq" style="border:0;padding:0;background:none" novalidate>
    <div class="ancho">La ronda vuelve a aceptar pruebas. El motivo queda en el historial de la ronda.</div>
    <label class="ancho">Motivo (obligatorio)<textarea class="campo" name="motivo" rows="3" maxlength="500" required placeholder="Por ejemplo: falta verificar el sensor CHOCO2_U2_… que se cambió"></textarea></label>
    <span class="error oculto ancho" id="x-cerr"></span>
    <div class="botones ancho"><button class="boton primario" type="submit">Reabrir</button><button class="boton" type="button" data-cancelar>Cancelar</button></div></form>`;
  const f = $("form", cuerpo); f.querySelector("[data-cancelar]").onclick = cerrar; f.motivo.focus();
  f.onsubmit = async e => {
    e.preventDefault(); const motivo = f.motivo.value.trim(), el = $("#x-cerr", f);
    if (motivo.length < 5) { el.textContent = "Escriba el motivo (al menos 5 caracteres)."; el.classList.remove("oculto"); return; }
    const b = f.querySelector("[type=submit]"); b.disabled = true;
    try { await api(`/api/rondas/${id}`, { metodo: "PUT", cuerpo: { ...pedido(r), cerrada: false, motivo } }); avisar("Ronda reabierta."); cerrar(); recargar(); }
    catch (x) { el.textContent = x.message; el.classList.remove("oculto"); b.disabled = false; }
  };
}
const pedido = r => ({ central: r.central, unidad_gen: r.unidad_gen || "", nombre: r.nombre, inicio: r.inicio, fin: r.fin, tipo: r.tipo, tecnicos: r.tecnicos, notas: r.notas, cerrada: !!r.cerrada, tags: r.tags });

/* ---------- Formulario: nueva ronda o cambio ---------- */
// 09-12-2026: nombre sugerido «CHOCO2 U2 II-2026» = central, unidad (si no es toda la central) y el consecutivo en romanos
// de las rondas de esa central y unidad en el año de inicio (I, II, III…).
const ROMANOS = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII"];
function nombreSugerido(c, ug, inicio) {
  const a = (inicio || "").slice(0, 4) || String(anio);
  const n = (datos?.rondas || []).filter(x => x.central === c && unidadesCorto(x.unidad_gen) === unidadesCorto(ug) && x.inicio.slice(0, 4) === a).length + 1;
  return `${c}${ug ? " " + unidadesCorto(ug) : ""} ${ROMANOS[n - 1] || n}-${a}`;
}
function formulario(r) {
  const nueva = !r, c0 = r?.central || central || datos.centrales[0] || "";
  r ||= { central: c0, unidad_gen: "", nombre: nombreSugerido(c0, "", ""), inicio: "", fin: "", tipo: "completa", tecnicos: [], notas: "", cerrada: 0, tags: [] };
  const { cuerpo, cerrar } = ventana(nueva ? "Nueva ronda" : "Editar ronda");
  const tecs = datos.tecnicos || [];
  cuerpo.innerHTML = `<form class="form-eq" style="border:0;padding:0;background:none" novalidate>
    <label>Central<select class="campo" name="central" ${nueva ? "" : "disabled"}>${datos.centrales.map(c => `<option ${c === r.central ? "selected" : ""}>${esc(c)}</option>`).join("")}</select></label>
    <fieldset class="ancho" id="f-unid" style="border:1px solid var(--linea);border-radius:var(--radio);padding:8px 12px"><legend class="suave" style="font-size:12px">Unidades del paro (ninguna marcada = toda la central)</legend><span id="f-unid-cajas"></span></fieldset>
    <label class="ancho">Nombre<input class="campo" name="nombre" maxlength="80" value="${esc(r.nombre)}" required></label>
    <label>Inicio<input class="campo" type="date" name="inicio" value="${esc(r.inicio)}" required></label>
    <label>Fin<input class="campo" type="date" name="fin" value="${esc(r.fin)}" required></label>
    <div class="segmentos" role="group" aria-label="Tipo de ronda">${[["completa", "Completa: todos los sensores"], ["puntual", "Puntual: solo los tags elegidos"]]
      .map(([v, t]) => `<button type="button" data-tipo="${v}" class="${r.tipo === v ? "activo" : ""}">${t}</button>`).join("")}</div>
    <label class="ancho ${r.tipo === "puntual" ? "" : "oculto"}" id="f-tags">Tags de la ronda puntual (TG-…, separados por coma o renglón)
      <textarea class="campo" name="tags" rows="3" style="font-family:var(--mono);font-size:12px">${esc((r.tags || []).join(", "))}</textarea></label>
    <fieldset class="ancho" style="border:1px solid var(--linea);border-radius:var(--radio);padding:8px 12px"><legend class="suave" style="font-size:12px">Técnicos asignados (ninguno = todos)</legend>
      ${tecs.length ? tecs.map(t => `<label style="display:inline-flex;gap:6px;margin:2px 14px 2px 0;align-items:center"><input type="checkbox" name="tec" value="${esc(t.cuenta)}" ${r.tecnicos.includes(t.cuenta) ? "checked" : ""}>${esc(t.nombre)}</label>`).join("") : '<span class="tenue">No hay técnicos en la lista de usuarios.</span>'}</fieldset>
    <label class="ancho">Notas<textarea class="campo" name="notas" rows="2" maxlength="2000">${esc(r.notas || "")}</textarea></label>
    <p class="tenue ancho" style="margin:0">La misma ronda vale para temperatura y presión. Dos rondas abiertas de una central no pueden cruzarse en fechas si comparten una unidad (ni con una de toda la central).</p>
    <span class="error oculto ancho" id="f-err"></span>
    <div class="botones ancho"><button class="boton primario" type="submit">${nueva ? "Crear la ronda" : "Guardar"}</button><button class="boton" type="button" data-cancelar>Cancelar</button></div>
  </form>`;
  const f = $("form", cuerpo); let tipo = r.tipo;
  f.querySelectorAll("[data-tipo]").forEach(b => b.onclick = () => { tipo = b.dataset.tipo; f.querySelectorAll("[data-tipo]").forEach(x => x.classList.toggle("activo", x === b)); $("#f-tags", f).classList.toggle("oculto", tipo !== "puntual"); });
  f.querySelector("[data-cancelar]").onclick = cerrar;
  // Casillas de las unidades de la central elegida (las del catálogo de TRAZA; si no hay datos, U1, U2 y Comunes).
  const marcadas = new Set(unidadesDe(r.unidad_gen));
  const ugElegidas = () => [...f.querySelectorAll("[name=ug]:checked")].map(x => x.value).join(",");
  const pintarUnidades = () => {
    const us = [...new Set([...(datos.unidades?.[f.central.value] || ["U1", "U2", "COM"]), ...marcadas])].sort((a, b) => ordenU(a) - ordenU(b));
    $("#f-unid-cajas", f).innerHTML = us.map(u => `<label style="display:inline-flex;gap:6px;margin:2px 16px 2px 0;align-items:center"><input type="checkbox" name="ug" value="${esc(u)}" ${marcadas.has(u) ? "checked" : ""}>${u === "COM" ? "Comunes (COM)" : "Unidad " + esc(u.slice(1))}</label>`).join("");
    f.querySelectorAll("[name=ug]").forEach(x => x.addEventListener("change", () => { x.checked ? marcadas.add(x.value) : marcadas.delete(x.value); f.dispatchEvent(new Event("unidades")); }));
  };
  pintarUnidades();
  // Ronda nueva: el nombre sugerido sigue a la central, la unidad y el año de inicio, mientras el usuario no lo cambie a mano.
  if (nueva) {
    let sugerido = r.nombre;
    const resugerir = () => {
      if (f.nombre.value.trim() !== sugerido) return;
      sugerido = f.nombre.value = nombreSugerido(f.central.value, ugElegidas(), f.inicio.value);
    };
    f.central.onchange = () => { marcadas.clear(); pintarUnidades(); resugerir(); };
    f.inicio.onchange = resugerir; f.addEventListener("unidades", resugerir);
  }
  f.onsubmit = async ev => {
    ev.preventDefault();
    const fd = new FormData(f), e = $("#f-err", f), boton = f.querySelector("[type=submit]");
    const cuerpoPedido = {
      central: nueva ? fd.get("central") : r.central, unidad_gen: ugElegidas(), nombre: String(fd.get("nombre") || "").trim(),
      inicio: fd.get("inicio"), fin: fd.get("fin"), tipo, tecnicos: fd.getAll("tec"), notas: String(fd.get("notas") || ""), cerrada: !!r.cerrada,   // cerrar y reabrir: botones del expediente
      tags: tipo === "puntual" ? String(fd.get("tags") || "").split(/[\s,;]+/).map(x => x.trim().toUpperCase()).filter(Boolean) : [],
    };
    boton.disabled = true;
    try {
      const g = await api(nueva ? "/api/rondas" : `/api/rondas/${r.id}`, { metodo: nueva ? "POST" : "PUT", cuerpo: cuerpoPedido });
      avisar(nueva ? `Ronda ${g.nombre} creada.` : "Ronda guardada."); cerrar();
      if (!rondaAbierta && g.inicio.slice(0, 4) !== String(anio)) anio = +g.inicio.slice(0, 4);
      if (nueva) detalle(g.id); else recargar();
    } catch (x) { e.textContent = x.message; e.classList.remove("oculto"); }
    finally { boton.disabled = false; }
  };
}

/* ---------- Destinatarios del informe general (Metrología, fase 3): una sola lista para todas las rondas ---------- */
async function pintarDestinatarios() {
  const el = $("#r-dest", raiz); if (!el) return;
  let d;
  try { d = await api("/api/metrologia/destinatarios"); } catch (e) { el.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; return; }
  el.innerHTML = `<table class="tabla"><thead><tr><th style="width:80px">Envío</th><th>Correo</th><th>Nombre</th></tr></thead><tbody>
      ${d.lista.map(x => `<tr><td><span class="chip ${x.copia ? "" : "bien"}">${x.copia ? "CC" : "Para"}</span></td><td class="mono">${esc(x.correo)}</td><td>${esc(x.nombre || "")}</td></tr>`).join("")}</tbody></table>
    <div class="filtros" style="margin-top:10px"><span class="tenue">Se proponen en el primer envío de cada ronda; los reenvíos de una revisión nueva proponen los mismos destinatarios del envío anterior.</span>
      ${d.puede_editar ? '<span style="margin-left:auto"></span><button class="boton" type="button" id="r-dest-ed">Editar la lista</button>' : ""}</div>`;
  $("#r-dest-ed", el)?.addEventListener("click", () => editarDestinatarios(d.lista));
}
function editarDestinatarios(lista) {
  const { cuerpo, cerrar } = ventana("Destinatarios del informe general");
  const fila = x => `<div class="dest-fila"><select class="campo" name="copia"><option value="0" ${x.copia ? "" : "selected"}>Para</option><option value="1" ${x.copia ? "selected" : ""}>CC</option></select>
    <input class="campo" name="correo" type="email" placeholder="correo@coopelesca.co.cr" value="${esc(x.correo || "")}"><input class="campo" name="nombre" placeholder="Nombre o área (opcional)" value="${esc(x.nombre || "")}">
    <button class="boton-icono borde" type="button" data-quitar title="Quitar" aria-label="Quitar">${icono("borrar")}</button></div>`;
  cuerpo.innerHTML = `<form novalidate><div id="dest-filas">${lista.map(fila).join("")}</div>
    <button class="boton" type="button" id="dest-mas" style="margin-top:8px">${icono("mas")} Agregar destinatario</button>
    <p class="tenue">Al menos uno en «Para». El cambio queda en el historial de Metrología.</p><span class="error oculto" id="dest-err"></span>
    <div class="botones" style="display:flex;gap:8px;margin-top:10px"><button class="boton primario" type="submit">Guardar</button><button class="boton" type="button" data-cancelar>Cancelar</button></div></form>`;
  const f = $("form", cuerpo), filas = $("#dest-filas", f);
  const enlazar = () => filas.querySelectorAll("[data-quitar]").forEach(b => b.onclick = () => b.closest(".dest-fila").remove());
  enlazar();
  $("#dest-mas", f).onclick = () => { filas.insertAdjacentHTML("beforeend", fila({})); enlazar(); filas.lastElementChild.querySelector("[name=correo]").focus(); };
  f.querySelector("[data-cancelar]").onclick = cerrar;
  f.onsubmit = async e => {
    e.preventDefault();
    const nueva = [...filas.querySelectorAll(".dest-fila")].map(r => ({ correo: r.querySelector("[name=correo]").value.trim(), copia: r.querySelector("[name=copia]").value === "1", nombre: r.querySelector("[name=nombre]").value.trim() || null })).filter(x => x.correo);
    try { await api("/api/metrologia/destinatarios", { metodo: "PUT", cuerpo: nueva }); avisar("Lista de destinatarios guardada."); cerrar(); pintarDestinatarios(); }
    catch (x) { const el = $("#dest-err", f); el.textContent = x.message; el.classList.remove("oculto"); }
  };
}
