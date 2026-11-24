// TRAZA · vista Situación (T1): qué hay que corregir hoy en HISTORIAN03.
// Resumen por gravedad, por regla y por central; salud de los datos; lo que hay que ordenar en TRAZA, y la lista de hallazgos.
import { $, esc, fmt, fecha, hace, api, icono, GRAVEDAD, actualizarCuentas, avisar } from "../comun.js";
import { abrirFicha } from "../ficha.js";

const GRUPOS = { datos: "Datos", configuracion: "Configuración", nombre: "Nombre · se resuelve en el Taller" };
const SALUD = [["ok", "Bien", "var(--bien)"], ["calidad_mala", "Calidad mala", "var(--alta)"], ["sin_actualizar", "Sin actualizar", "var(--media)"],
  ["sin_dato", "Sin dato", "var(--critica)"], ["excluido", "No se revisa", "var(--tinta-3)"]];
const PORPAGINA = 100;

let raiz, resumen, filtro, pagina, lista, total, buscarTempo;

function leerFiltro(params) {
  return { gravedad: params.get("gravedad") || "", regla: params.get("regla") || "", central: params.get("central") || "", q: params.get("q") || "", taller: params.get("taller") === "1" };
}
function guardarFiltro() {
  const p = new URLSearchParams();
  for (const k of ["gravedad", "regla", "central", "q"]) if (filtro[k]) p.set(k, filtro[k]);
  if (filtro.taller) p.set("taller", "1");
  history.replaceState(null, "", "#/situacion" + (p.toString() ? "?" + p : ""));
}

export default {
  async entrar(cont, params) {
    raiz = cont; filtro = leerFiltro(params);
    raiz.innerHTML = '<div class="cargando">Revisando la situación…</div>';
    await cargarResumen();
  },
  salir() { clearTimeout(buscarTempo); },
};

async function cargarResumen() {
  try { resumen = await api("/api/situacion"); }
  catch (e) { raiz.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; return; }
  actualizarCuentas(resumen);
  pintar();
  await cargarLista(true);
}

function pintar() {
  const r = resumen, g = r.gravedad || {}, rev = r.revisiones || {};
  const atrasada = iso => !iso || Date.now() - new Date(iso) > 26 * 3600e3;
  const pct = r.tags ? Math.round(100 * r.tagsConHallazgos / r.tags) : 0;
  raiz.innerHTML = `
    <div class="estado-rev">
      <span>Configuración revisada <b>${hace(rev.revision_configuracion)}</b>${atrasada(rev.revision_configuracion) ? ' <span class="chip g-alta">atrasada</span>' : ""}</span>
      <span>Salud revisada <b>${hace(rev.salud_datos)}</b>${atrasada(rev.salud_datos) ? ' <span class="chip g-alta">atrasada</span>' : ""}</span>
      <span class="tenue">Evaluado ${hace(r.evaluado)}</span>
      <button class="boton" id="evaluar" type="button" title="Vuelve a aplicar las reglas sobre el catálogo (no consulta HISTORIAN03)">${icono("refrescar")} Evaluar ahora</button>
    </div>
    <div class="kpis">
      <div class="kpi" style="--k:var(--acento)"><div class="et">Tags vigentes</div><div class="n">${fmt(r.tags)}</div><div class="pie-k">sin contar los Sys*</div></div>
      <div class="kpi" style="--k:var(--linea-f)"><div class="et">Tags con algo que corregir</div><div class="n">${fmt(r.tagsConHallazgos)}</div><div class="pie-k">${pct} % · sin contar los de nombre</div></div>
      ${["critica", "alta", "media", "baja"].map(k => `<div class="kpi ${filtro.gravedad === k ? "sel" : ""}" data-gravedad="${k}" style="--k:${GRAVEDAD[k].color}" title="Filtrar la lista">
        <div class="et">${GRAVEDAD[k].nombre}</div><div class="n">${fmt(g[k])}</div><div class="pie-k">hallazgos</div></div>`).join("")}
    </div>
    <div class="rejilla-sit">
      <div class="tarjeta"><h2>Qué hay que corregir</h2><div class="reglas" id="reglas">${pintarReglas()}</div></div>
      <div style="display:grid;gap:16px;align-content:start">
        <div class="tarjeta"><h2>Por central<span class="acciones tenue" style="font-size:12px">clic para filtrar</span></h2>${pintarCentrales()}</div>
        <div class="tarjeta"><h2>Salud de los datos</h2>${pintarSalud()}</div>
        <div class="tarjeta"><h2>Ordenar en TRAZA</h2>${pintarOrdenar()}</div>
      </div>
    </div>
    <div class="tarjeta" id="lista-tarjeta">
      <h2>Hallazgos <span class="chip" id="n-lista">…</span></h2>
      <div class="filtros" id="filtros"></div>
      <div id="lista"></div>
    </div>`;
  $("#evaluar", raiz).onclick = evaluar;
  raiz.querySelectorAll(".kpi[data-gravedad]").forEach(k => k.onclick = () => alternar("gravedad", k.dataset.gravedad));
  raiz.querySelectorAll(".regla").forEach(k => k.onclick = () => alternar("regla", k.dataset.regla));
  raiz.querySelectorAll(".centrales tr.fila").forEach(k => k.onclick = () => alternar("central", k.dataset.central));
  pintarFiltros();
}

function pintarReglas() {
  let html = "", grupo = "";
  for (const r of resumen.reglas) {
    if (r.grupo !== grupo) { grupo = r.grupo; html += `<div class="grupo-reglas">${esc(GRUPOS[grupo] || grupo)}</div>`; }
    html += `<div class="regla ${filtro.regla === r.codigo ? "sel" : ""} ${r.cantidad ? "" : "cero"}" data-regla="${r.codigo}" title="${esc(r.explicacion)}">
      <span class="punto p-${r.gravedad}"></span>
      <span class="t">${esc(r.titulo)}<small>${esc(r.explicacion)}</small></span>
      <span>${r.nuevos ? `<span class="chip nuevo">+${fmt(r.nuevos)} nuevos</span>` : ""}</span>
      <span class="n">${fmt(r.cantidad)}</span></div>`;
  }
  return html;
}

function pintarCentrales() {
  const filas = resumen.centrales || [];
  if (!filas.length) return '<div class="vacio">Sin datos.</div>';
  const max = Math.max(1, ...filas.map(c => c.critica + c.alta + c.media + c.baja));
  return `<table class="centrales"><thead><tr><th>Central</th><th>Tags</th><th>Afectados</th><th></th>
      <th title="Crítica">${punto("critica")}</th><th title="Alta">${punto("alta")}</th><th title="Media">${punto("media")}</th><th title="Baja">${punto("baja")}</th></tr></thead><tbody>
    ${filas.map(c => {
      const clave = c.central ?? "-", n = c.critica + c.alta + c.media + c.baja;
      const seg = k => c[k] ? `<span style="width:${(100 * c[k] / max).toFixed(1)}%;background:${GRAVEDAD[k].color}"></span>` : "";
      return `<tr class="fila ${filtro.central === clave ? "sel" : ""}" data-central="${esc(clave)}">
        <td>${c.central ? `<b>${esc(c.central)}</b>` : '<span class="tenue">Sin central</span>'}</td>
        <td>${fmt(c.tags)}</td><td>${c.tags ? Math.round(100 * c.afectados / c.tags) : 0} %</td>
        <td><div class="barra-c" title="${fmt(n)} hallazgos">${seg("critica")}${seg("alta")}${seg("media")}${seg("baja")}</div></td>
        ${["critica", "alta", "media", "baja"].map(k => `<td class="${c[k] ? "" : "cero"}">${fmt(c[k])}</td>`).join("")}</tr>`;
    }).join("")}</tbody></table>`;
}
const punto = k => `<span class="punto p-${k}"></span>`;

function pintarSalud() {
  const s = resumen.salud || {}, tot = SALUD.reduce((a, [k]) => a + (s[k] || 0), 0) || 1;
  return `<div class="salud-barra">${SALUD.map(([k, , c]) => s[k] ? `<span style="width:${(100 * s[k] / tot).toFixed(2)}%;background:${c}" title="${fmt(s[k])}"></span>` : "").join("")}</div>
    <div class="leyenda">${SALUD.map(([k, n, c]) => `<span><span class="punto" style="background:${c}"></span>${n} <b>${fmt(s[k] || 0)}</b></span>`).join("")}</div>`;
}

function pintarOrdenar() {
  const o = resumen.ordenar || {};
  return `<div class="ordenar">
    <a href="#/alertas"><b>${fmt(o.alertasPendientes)}</b><small>alertas sin revisar</small></a>
    <a href="#/alertas"><b>${fmt(o.posiblesRenombres)}</b><small>posibles renombres por confirmar</small></a>
    <a href="#/tags"><b>${fmt(o.sinClasificar)}</b><small>tags sin central o sistema</small></a>
    <div title="Llega con Arquitectura (T3)"><b class="tenue">—</b><small>tags sin camino hasta el sensor · etapa T3</small></div></div>`;
}

/* ---------------- Filtros y lista ---------------- */
function alternar(k, v) {
  filtro[k] = filtro[k] === v ? "" : v;
  if (k === "regla" && filtro.regla) filtro.gravedad = "";
  if (k === "gravedad" && filtro.gravedad) filtro.regla = "";
  guardarFiltro(); pintar(); cargarLista(true);
}

function pintarFiltros() {
  const regla = resumen.reglas.find(r => r.codigo === filtro.regla);
  const chip = (k, texto) => `<span class="chip nuevo">${esc(texto)}<button type="button" data-quitar="${k}" aria-label="Quitar el filtro">${icono("cerrar")}</button></span>`;
  $("#filtros", raiz).innerHTML = `
    <input class="campo" id="q-lista" type="search" placeholder="Filtrar por tag, descripción, topic o detalle…" value="${esc(filtro.q)}">
    ${filtro.gravedad ? chip("gravedad", "Gravedad: " + GRAVEDAD[filtro.gravedad].nombre) : ""}
    ${regla ? chip("regla", regla.titulo) : ""}
    ${filtro.central ? chip("central", filtro.central === "-" ? "Sin central" : "Central: " + filtro.central) : ""}
    ${!regla ? `<label class="suave" style="font-size:12.5px;display:inline-flex;gap:6px;align-items:center"><input type="checkbox" id="ver-taller" ${filtro.taller ? "checked" : ""}> Incluir los de nombre (Taller)</label>` : ""}`;
  raiz.querySelectorAll("[data-quitar]").forEach(b => b.onclick = () => alternar(b.dataset.quitar, filtro[b.dataset.quitar]));
  $("#q-lista", raiz).oninput = e => { clearTimeout(buscarTempo); buscarTempo = setTimeout(() => { filtro.q = e.target.value.trim(); guardarFiltro(); cargarLista(true); }, 250); };
  const vt = $("#ver-taller", raiz); if (vt) vt.onchange = () => { filtro.taller = vt.checked; guardarFiltro(); cargarLista(true); };
}

async function cargarLista(desdeCero) {
  if (desdeCero) { pagina = 0; lista = []; }
  const p = new URLSearchParams({ pagina, porPagina: PORPAGINA });
  if (filtro.regla) p.set("regla", filtro.regla);
  else p.set("gravedad", filtro.gravedad || (filtro.taller ? "critica,alta,media,baja,taller" : "critica,alta,media,baja"));
  if (filtro.central) p.set("central", filtro.central);
  if (filtro.q) p.set("q", filtro.q);
  const cont = $("#lista", raiz); if (!cont) return;
  if (desdeCero) cont.innerHTML = '<div class="cargando">Cargando hallazgos…</div>';
  try {
    const r = await api("/api/situacion/hallazgos?" + p);
    total = r.total; lista = lista.concat(r.hallazgos);
    pintarLista();
  } catch (e) { cont.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}

function pintarLista() {
  $("#n-lista", raiz).textContent = fmt(total);
  const cont = $("#lista", raiz);
  if (!lista.length) { cont.innerHTML = `<div class="vacio">${icono("ok")}<br>Nada que corregir con estos filtros.</div>`; return; }
  cont.innerHTML = `<table class="tabla"><thead><tr><th style="width:110px">Gravedad</th><th>Tag</th><th>Hallazgo</th><th style="width:90px">Central</th><th style="width:110px">Desde</th></tr></thead><tbody>
    ${lista.map((h, i) => `<tr class="fila" data-i="${i}">
      <td><span class="chip g-${h.gravedad}">${GRAVEDAD[h.gravedad].nombre}</span></td>
      <td><div class="nombre">${esc(h.nombre)}</div><div class="desc">${esc(h.descripcion || "Sin descripción")}</div></td>
      <td><b style="font-weight:500">${esc(h.titulo)}</b><div class="desc">${esc(h.detalle || (h.topic ? "Topic " + h.topic : ""))}</div></td>
      <td>${esc(h.central || "—")}</td><td class="tenue">${fecha(h.abierto, false)}</td></tr>`).join("")}</tbody></table>
    ${lista.length < total ? `<div class="mas"><button class="boton" id="mas" type="button">Ver ${fmt(Math.min(PORPAGINA, total - lista.length))} más de ${fmt(total - lista.length)}</button></div>` : ""}`;
  cont.querySelectorAll("tr.fila").forEach(tr => tr.onclick = () => abrirFicha(lista[+tr.dataset.i].tid));
  const mas = $("#mas", cont); if (mas) mas.onclick = () => { mas.disabled = true; pagina++; cargarLista(false); };
}

async function evaluar() {
  const b = $("#evaluar", raiz); b.disabled = true; b.innerHTML = `${icono("refrescar")} Evaluando…`;
  try { await api("/api/situacion/evaluar", { metodo: "POST" }); avisar("Situación evaluada de nuevo."); await cargarResumen(); }
  catch (e) { b.disabled = false; b.textContent = "Evaluar ahora"; avisar(e.message, "error"); }
}
