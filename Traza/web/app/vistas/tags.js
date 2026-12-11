// TRAZA · vista Tags (T2): el catálogo vivo de HISTORIAN03. Todos los tags con filtros y páginas; cada fila abre la ficha.
import { $, esc, fmt, fecha, api, icono, chipSalud, chipEstado, chipCal, CLASIF, listasClasificacion, actualizarCuentas } from "../comun.js";
import { abrirFicha } from "../ficha.js";

const POR_PAGINA = 100;
const FILTROS = ["q", "central", "estado", "clasif", "salud"];
let raiz, f, pagina, tempo, alCambiarTag;
// Verificación (02-12-2026): estado y salud de la última prueba aprobada de los tags que lleva Verificaciones (caché del servidor, 5 min).
let cal = null;
const RES_CAL = { cumple: ["Cumple", "bien"], no_cumple: ["No cumple", "g-critica"] };
const celdaCal = c => !c ? "" : `<div>${chipCal(c.estado_cal)}${c.ultimo_resultado ? ` <span class="chip ${(RES_CAL[c.ultimo_resultado] || ["", ""])[1]}">${esc((RES_CAL[c.ultimo_resultado] || [c.ultimo_resultado])[0])}</span>` : ""}</div>
  <div class="desc">${c.ultima_aprobada ? `Última: ${fecha(c.ultima_aprobada, false)}${c.ultima_clase_alcanzada ? " · clase " + esc(c.ultima_clase_alcanzada) : ""}` : (c.pendientes ? `${c.pendientes} por aprobar` : "Sin prueba aprobada")}</div>`;

const leer = p => ({ ...Object.fromEntries(FILTROS.map(k => [k, p.get(k) || ""])), estado: p.has("estado") ? p.get("estado") : "vigente" });
function guardar() {
  const p = new URLSearchParams();
  for (const k of FILTROS) if (f[k] && !(k === "estado" && f[k] === "vigente")) p.set(k, f[k]);
  if (f.estado === "") p.set("estado", "");
  if (pagina) p.set("pagina", pagina + 1);
  history.replaceState(null, "", "#/tags" + (p.toString() ? "?" + p : ""));
}

export default {
  async entrar(cont, params) {
    raiz = cont; f = leer(params); pagina = Math.max(0, (+params.get("pagina") || 1) - 1);
    raiz.innerHTML = `
      <div class="pildoras" id="totales"></div>
      <div class="tarjeta">
        <div class="filtros">
          <input class="campo" id="t-q" type="search" placeholder="Buscar por nombre, TG- o descripción…" value="${esc(f.q)}">
          <select class="campo" id="t-central" aria-label="Central"><option value="">Todas las centrales</option></select>
          <select class="campo" id="t-estado" aria-label="Estado">${[["vigente", "Vigentes"], ["", "Todos los estados"], ["baja", "De baja"], ["no_encontrado", "Fichas sin tag"], ["duplicado", "Fichas duplicadas"], ["fusionado", "Fusionados"]]
            .map(([v, n]) => `<option value="${v}">${n}</option>`).join("")}</select>
          <select class="campo" id="t-clasif" aria-label="Clasificación">${[["", "Toda clasificación"], ["ficha", "De la ficha"], ["auto", "Automática"], ["manual", "Manual"], ["sistema", "Sistema"], ["incompleta", "Incompleta"]]
            .map(([v, n]) => `<option value="${v}">${n}</option>`).join("")}</select>
          <select class="campo" id="t-salud" aria-label="Salud">${[["", "Toda salud"], ["problema", "Con problema"], ["calidad_mala", "Calidad mala"], ["sin_actualizar", "Sin actualizar"], ["sin_dato", "Sin dato"], ["ok", "Bien"], ["excepcion", "Con excepción"], ["excluido", "No se revisan"]]
            .map(([v, n]) => `<option value="${v}">${n}</option>`).join("")}</select>
          <button class="boton" id="t-limpiar" type="button">Limpiar</button>
          <button class="boton" id="t-hist" type="button" style="display:none" title="Lee la configuración de HISTORIAN03 y lleva los tags nuevos a TRAZA, temperatura, presión y la Estación (como máximo una lectura cada 10 min)">Buscar tags nuevos en el Historian</button>
          <span class="paginador"><span class="suave" id="t-cuenta"></span>
            <button class="boton-icono borde" id="t-ant" type="button" aria-label="Página anterior">‹</button><span class="tenue" id="t-pag"></span>
            <button class="boton-icono borde" id="t-sig" type="button" aria-label="Página siguiente">›</button></span>
        </div>
        <div id="t-hist-msg" hidden></div>
        <div id="t-lista"><div class="cargando">Cargando tags…</div></div>
      </div>`;
    for (const k of ["estado", "clasif", "salud"]) $("#t-" + k, raiz).value = f[k];
    $("#t-q", raiz).oninput = e => { clearTimeout(tempo); tempo = setTimeout(() => { f.q = e.target.value.trim(); pagina = 0; cargar(); }, 280); };
    for (const k of ["central", "estado", "clasif", "salud"]) $("#t-" + k, raiz).onchange = e => { f[k] = e.target.value; pagina = 0; cargar(); };
    $("#t-limpiar", raiz).onclick = () => { f = leer(new URLSearchParams()); pagina = 0; sincronizar(); cargar(); };
    $("#t-ant", raiz).onclick = () => { if (pagina > 0) { pagina--; cargar(); } };
    $("#t-sig", raiz).onclick = () => { pagina++; cargar(); };
    alCambiarTag = () => cargar(false);
    addEventListener("traza-tag", alCambiarTag);
    listasClasificacion().then(l => {
      $("#t-central", raiz).insertAdjacentHTML("beforeend", (l.CENTRAL || []).map(c => `<option value="${esc(c.codigo)}">${esc(c.codigo)}${c.descripcion ? " · " + esc(c.descripcion) : ""}</option>`).join(""));
      $("#t-central", raiz).value = f.central;
    }).catch(() => { });
    cargarTotales();
    // 11-12-2026: «Buscar tags nuevos en el Historian» (técnicos y administradores: si el estado responde, se muestra el botón).
    api("/api/catalogo/buscar-nuevos").then(e => { const b = $("#t-hist", raiz); if (!b) return; b.style.display = ""; b.onclick = () => buscarHistorian(b); if (e?.enCurso) seguirHistorian(b); }).catch(() => { });
    // Estados de verificación: llegan aparte (si Verificaciones no responde, la lista sale igual, sin esa columna llena).
    api("/api/calibraciones/tags").then(r => { cal = r || {}; cargar(false); }).catch(() => { cal = cal || {}; });
    await cargar();
  },
  cambiarParams(params) { f = leer(params); pagina = Math.max(0, (+params.get("pagina") || 1) - 1); sincronizar(); cargar(); },
  salir() { clearTimeout(tempo); removeEventListener("traza-tag", alCambiarTag); },
};

function sincronizar() { for (const k of FILTROS) { const x = $("#t-" + k, raiz); if (x) x.value = f[k]; } }

async function cargarTotales() {
  try {
    const e = await api("/api/catalogo/estado"), t = e.totales || {};
    actualizarCuentas(e);
    const p = (n, texto, filtro) => `<button class="pildora" type="button" data-f='${esc(JSON.stringify(filtro))}'><b>${fmt(n)}</b> ${texto}</button>`;
    $("#totales", raiz).innerHTML = [
      p(t.vigente, "vigentes", { estado: "vigente" }), p(t.sistema, "de sistema (Sys*)", { estado: "vigente", clasif: "sistema" }),
      p(t.baja, "de baja", { estado: "baja" }), t.no_encontrado ? p(t.no_encontrado, "fichas sin tag", { estado: "no_encontrado" }) : "",
      t.duplicado ? p(t.duplicado, "fichas duplicadas", { estado: "duplicado" }) : "", p(t.clasif_incompleta, "con clasificación incompleta", { estado: "vigente", clasif: "incompleta" }),
      p(t.clasif_manual, "con corrección manual", { estado: "", clasif: "manual" }), p(t.excepciones, "con excepción de salud", { estado: "", salud: "excepcion" }),
    ].join("");
    raiz.querySelectorAll(".pildora").forEach(b => b.onclick = () => { f = { ...leer(new URLSearchParams()), ...JSON.parse(b.dataset.f) }; pagina = 0; sincronizar(); cargar(); });
  } catch { }
}

async function cargar(desdeArriba = true) {
  guardar();
  const p = new URLSearchParams({ pagina, porPagina: POR_PAGINA });
  for (const k of FILTROS) if (f[k]) p.set(k, f[k]);
  const cont = $("#t-lista", raiz); if (!cont) return;
  try {
    const r = await api("/api/catalogo/tags?" + p);
    const paginas = Math.max(1, Math.ceil(r.total / POR_PAGINA));
    if (pagina >= paginas && r.total) { pagina = paginas - 1; return cargar(); }
    $("#t-cuenta", raiz).textContent = `${fmt(r.total)} tags`; $("#t-pag", raiz).textContent = `${pagina + 1} / ${paginas}`;
    $("#t-ant", raiz).disabled = pagina === 0; $("#t-sig", raiz).disabled = pagina + 1 >= paginas;
    if (!r.tags.length) { cont.innerHTML = `<div class="vacio">Ningún tag con estos filtros.</div>`; return; }
    cont.innerHTML = `<table class="tabla"><thead><tr><th style="width:110px">TG-</th><th>Tag</th><th style="width:120px">Estado</th><th style="width:130px">Salud</th><th style="width:190px" title="Verificaciones: vigencia y resultado de la última prueba aprobada">Verificación</th><th style="width:200px">Central · unidad · sistema</th></tr></thead><tbody>
      ${r.tags.map(t => `<tr class="fila" data-tid="${esc(t.tid)}">
        <td class="mono tenue">${esc(t.tid)}</td>
        <td><div class="nombre">${esc(t.nombre || "(sin nombre)")}</div><div class="desc">${esc(t.descripcion || "Sin descripción")}${t.unidad_ing ? ` · ${esc(t.unidad_ing)}` : ""}</div></td>
        <td>${chipEstado(t.estado)}${t.es_sistema ? ' <span class="chip">Sys*</span>' : ""}</td>
        <td title="${esc(t.salud_texto || "")}">${chipSalud(t.salud)}${t.excepcion ? ' <span class="chip">excepción</span>' : ""}</td>
        <td class="cal-celda">${cal ? celdaCal(cal[t.tid]) : '<span class="tenue">…</span>'}</td>
        <td>${[t.central, t.unidad, t.sistema].map(x => esc(x || "—")).join(" · ")}<div class="desc">${esc(CLASIF[t.clasificacion] || t.clasificacion || "")}</div></td></tr>`).join("")}
      </tbody></table>
      ${paginas > 1 ? `<div class="paginador-pie">
        <button class="boton-icono borde" type="button" data-ir="0" ${pagina === 0 ? "disabled" : ""} aria-label="Primera página">«</button>
        <button class="boton-icono borde" type="button" data-ir="${pagina - 1}" ${pagina === 0 ? "disabled" : ""} aria-label="Página anterior">‹</button>
        <span>Página <b>${pagina + 1}</b> de <b>${paginas}</b> <span class="tenue">· ${fmt(pagina * POR_PAGINA + 1)}–${fmt(Math.min(r.total, (pagina + 1) * POR_PAGINA))} de ${fmt(r.total)} tags</span></span>
        <button class="boton-icono borde" type="button" data-ir="${pagina + 1}" ${pagina + 1 >= paginas ? "disabled" : ""} aria-label="Página siguiente">›</button>
        <button class="boton-icono borde" type="button" data-ir="${paginas - 1}" ${pagina + 1 >= paginas ? "disabled" : ""} aria-label="Última página">»</button></div>` : ""}`;
    cont.querySelectorAll("tr.fila").forEach(tr => tr.onclick = () => abrirFicha(tr.dataset.tid));
    // Paginador de abajo: lleva a esa página y sube al inicio de la lista.
    cont.querySelectorAll(".paginador-pie [data-ir]").forEach(b => b.onclick = () => { pagina = +b.dataset.ir; cargar(); });
    if (desdeArriba) raiz.scrollIntoView({ block: "start" });
  } catch (e) { cont.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}

/* «Buscar tags nuevos en el Historian» (11-12-2026): TRAZA lee HISTORIAN03 (si no se leyó hace menos de 10 min) y copia enseguida
   los tags a Verificaciones de temperatura, de presión y a la Estación. Aquí se muestra el avance y el resultado. */
async function buscarHistorian(b) {
  b.disabled = true;
  try { await api("/api/catalogo/buscar-nuevos", { metodo: "POST" }); await seguirHistorian(b); }
  catch (e) { mensajeHistorian(e.message, true); b.disabled = false; }
}
async function seguirHistorian(b) {
  const txt = "Buscar tags nuevos en el Historian"; b.disabled = true;
  try {
    let e = await api("/api/catalogo/buscar-nuevos");
    for (let i = 0; e?.enCurso && i < 200; i++) { b.textContent = e.paso || "Buscando…"; await new Promise(r => setTimeout(r, 3000)); if (!b.isConnected) return; e = await api("/api/catalogo/buscar-nuevos"); }
    if (e?.enCurso) mensajeHistorian("TRAZA sigue trabajando: vuelva a abrir la lista en un rato.", true);
    else if (e) { mensajeHistorian((e.nuevos?.length ? "Tags nuevos: " + e.nuevos.join(", ") + ". " : "") + e.mensaje, e.ok === false); cargarTotales(); cargar(); }
  } catch (x) { mensajeHistorian(x.message, true); }
  b.disabled = false; b.textContent = txt;
}
function mensajeHistorian(texto, error) {
  const m = $("#t-hist-msg", raiz); if (!m) return;
  m.hidden = false; m.className = "aviso";
  m.style.cssText = error ? "" : "background:var(--bien-suave);color:inherit";
  m.textContent = texto;
}
