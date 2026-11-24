// TRAZA · cascarón del portal (T1): menú, rutas, tema, búsqueda (Ctrl+K) y ficha del tag.
// Las áreas nuevas son vistas propias (vistas/*.js). Las que todavía no se rehicieron se muestran con su página actual
// dentro de un marco (catálogo, alertas, gráficas, Taller, administración) o con la del Gestor CT (calibraciones).
import { icono, marca } from "./iconos.js";

/* ---------------- Utilidades compartidas con las vistas ---------------- */
export const $ = (sel, raiz = document) => raiz.querySelector(sel);
export const esc = s => String(s ?? "").replace(/[&<>"']/g, c => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" }[c]));
export const fmt = n => (n ?? 0).toLocaleString("es-CR");
export function fecha(iso, conHora = true) {
  if (!iso) return "—";
  const d = new Date(iso);
  return d.toLocaleDateString("es-CR", { day: "2-digit", month: "short", year: "numeric" }) + (conHora ? " " + d.toLocaleTimeString("es-CR", { hour: "2-digit", minute: "2-digit" }) : "");
}
export function hace(iso) {
  if (!iso) return "nunca";
  const m = Math.round((Date.now() - new Date(iso)) / 60000);
  if (m < 1) return "hace un momento"; if (m < 60) return `hace ${m} min`;
  const h = Math.round(m / 60); if (h < 48) return `hace ${h} h`;
  return `hace ${Math.round(h / 24)} días`;
}
export async function api(url, opciones = {}) {
  let r;
  try { r = await fetch(url, { credentials: "same-origin", cache: "no-store", ...opciones }); }
  catch { throw new Error("Sin conexión con el servidor de TRAZA."); }
  let j = null; try { j = await r.json(); } catch { }
  if (!r.ok) throw new Error((j && j.message) || `Error ${r.status}`);
  return j;
}
export const GRAVEDAD = {
  critica: { nombre: "Crítica", color: "var(--critica)" }, alta: { nombre: "Alta", color: "var(--alta)" },
  media: { nombre: "Media", color: "var(--media)" }, baja: { nombre: "Baja", color: "var(--baja)" },
  taller: { nombre: "Taller", color: "var(--taller)" },
};
export { icono };

/* ---------------- Áreas del portal ---------------- */
const AREAS = [
  { id: "situacion", titulo: "Situación", sub: "Qué hay que corregir hoy en HISTORIAN03", icono: "situacion", vista: () => import("./vistas/situacion.js") },
  { id: "tags", titulo: "Tags", sub: "Catálogo vivo de HISTORIAN03 · todavía la página del catálogo", icono: "tags", marco: "/catalogo", hash: "catalogo" },
  { id: "alertas", titulo: "Cambios y alertas", sub: "Altas, bajas, renombres, configuración y salud", icono: "alertas", marco: "/catalogo", hash: "alertas" },
  { id: "arquitectura", titulo: "Arquitectura", sub: "Del Historian hasta el sensor", icono: "arquitectura", proximo: "T3" },
  { id: "graficas", titulo: "Gráficas", sub: "Historia, tiempo real, seguimiento y vistas guardadas", icono: "graficas", marco: "/graficas" },
  { rotulo: "Herramientas" },
  { id: "calibraciones", titulo: "Calibraciones", sub: "Gestor CT · sensores, pruebas y rondas (se une a TRAZA en T6)", icono: "calibraciones", externo: true },
  { id: "taller", titulo: "Taller de nombres", sub: "Propuesta de nombres para el renombre futuro", icono: "taller", marco: "/taller", sinTema: true },
  { id: "admin", titulo: "Administración", sub: "Bitácora de consultas a HISTORIAN03 y revisiones", icono: "admin", marco: "/catalogo", hash: "bitacora" },
];
const porId = Object.fromEntries(AREAS.filter(a => a.id).map(a => [a.id, a]));
export const portal = { yo: null, resumen: null };

/* ---------------- Tema ---------------- */
const tema = () => document.documentElement.dataset.tema;
function pintarBotonTema() { $("#tema").innerHTML = icono(tema() === "oscuro" ? "sol" : "luna"); }
$("#tema").addEventListener("click", () => {
  document.documentElement.dataset.tema = tema() === "oscuro" ? "claro" : "oscuro";
  localStorage.setItem("traza-tema", tema()); pintarBotonTema();
  for (const f of document.querySelectorAll("iframe[data-mismo-origen]")) decir(f, { tipo: "tema", tema: tema() });
  dispatchEvent(new CustomEvent("traza-tema"));
});

/* ---------------- Menú ---------------- */
function pintarMenu() {
  $("#menu").innerHTML = AREAS.map(a => a.rotulo
    ? `<div class="sep"></div><div class="rotulo">${esc(a.rotulo)}</div>`
    : `<a href="#/${a.id}" data-area="${a.id}">${icono(a.icono)}<span>${esc(a.titulo)}</span>${a.id === "alertas" ? '<span class="cuenta oculto" id="n-alertas"></span>' : ""}</a>`).join("");
}
export function actualizarCuentas(resumen) {
  portal.resumen = resumen;
  const n = resumen?.ordenar?.alertasPendientes ?? 0, b = $("#n-alertas");
  if (b) { b.textContent = n > 99 ? "99+" : n; b.classList.toggle("oculto", !n); b.title = `${n} alertas pendientes de revisar`; }
}

/* ---------------- Rutas: #/area?param=valor ---------------- */
function leerRuta() {
  const [ruta, q] = location.hash.replace(/^#\/?/, "").split("?");
  return { id: porId[ruta] ? ruta : "situacion", params: new URLSearchParams(q || "") };
}
const marcos = {};   // un marco por área, que se conserva al cambiar de área
let vistaActual = null;
function decir(f, msg) { try { f.contentWindow?.postMessage({ gestor: true, ...msg }, location.origin); } catch { } }

async function mostrar() {
  const { id, params } = leerRuta(), a = porId[id];
  document.querySelectorAll("#menu a").forEach(x => x.classList.toggle("activo", x.dataset.area === id));
  $("#titulo").textContent = a.titulo; $("#subtitulo").textContent = a.sub; document.title = `${a.titulo} · TRAZA`;
  const vista = $("#vista");
  vistaActual?.salir?.(); vistaActual = null;
  for (const [k, f] of Object.entries(marcos)) { const visible = k === id; f.classList.toggle("oculto", !visible); if (f.dataset.mismoOrigen) decir(f, { tipo: "visible", visible }); }

  if (a.marco || a.externo) {
    vista.className = "contenido lleno";
    [...vista.children].forEach(c => { if (!c.matches("iframe")) c.remove(); });
    let f = marcos[id];
    const destino = a.externo ? portal.yo?.calibraciones : urlMarco(a, params);
    if (!f) {
      f = marcos[id] = document.createElement("iframe");
      f.className = "marco"; f.title = a.titulo;
      if (!a.externo) f.dataset.mismoOrigen = "1";
      f.src = destino; vista.append(f);
    } else if (params.toString() && !a.externo) f.src = destino;   // p. ej. «Graficar» con otros tags
    if (a.externo) pintarAvisoExterno(f, destino);
    return;
  }
  vista.className = "contenido";
  [...vista.children].forEach(c => { if (!c.matches("iframe")) c.remove(); });
  const cont = document.createElement("div"); vista.append(cont);
  if (a.proximo) { cont.innerHTML = proximo(a); return; }
  cont.innerHTML = '<div class="cargando">Cargando…</div>';
  try {
    const mod = await a.vista();
    if (leerRuta().id !== id) return;
    vistaActual = mod.default; await vistaActual.entrar(cont, params);
  } catch (e) { cont.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}
function urlMarco(a, params) {
  const p = new URLSearchParams(params);
  p.set("embebido", "1"); if (!a.sinTema) p.set("tema", tema());
  return a.marco + "?" + p.toString() + (a.hash ? "#" + a.hash : "");
}
function pintarAvisoExterno(f, url) {
  let barra = $("#barra-externa");
  if (!barra) {
    barra = document.createElement("div"); barra.id = "barra-externa";
    barra.style.cssText = "position:absolute;right:28px;top:76px;z-index:3";
    $(".principal").style.position = "relative"; $(".principal").append(barra);
  }
  barra.innerHTML = `<a class="boton" href="${esc(url)}" target="_blank" rel="noopener">${icono("externo")} Abrir el Gestor CT en otra pestaña</a>`;
  const visible = () => barra.classList.toggle("oculto", leerRuta().id !== "calibraciones");
  visible(); addEventListener("hashchange", visible, { once: true });
}
function proximo(a) {
  return `<div class="prox"><div class="tarjeta"><h2>${icono(a.icono)} ${esc(a.titulo)} · llega en la etapa ${esc(a.proximo)}</h2>
    <p class="suave">Un árbol vivo de cada central: HISTORIAN03 → nodo IDAS → IOServer → topic → equipo → sensor. Hasta el topic se arma solo
    con el catálogo; los equipos y sensores se cargan a mano, y cada sensor de temperatura llega hasta su última calibración en el Gestor CT.</p>
    <ol class="suave"><li>Niveles automáticos desde el catálogo vivo.</li><li>Registro común de equipos y sensores (carga manual).</li>
    <li>Enlace con las calibraciones y «tags sin camino» en Situación.</li></ol></div></div>`;
}
export function ir(id, params) { location.hash = "#/" + id + (params ? "?" + new URLSearchParams(params) : ""); }

/* Mensajes de las páginas en marco: «Graficar» desde el catálogo salta al área Gráficas. */
addEventListener("message", e => {
  if (e.origin !== location.origin || !e.data?.gestor || e.data.tipo !== "ir") return;
  const url = String(e.data.url || ""); if (!url.startsWith("/graficas")) return;
  const q = url.split("?")[1] || ""; const p = new URLSearchParams(q); p.delete("embebido"); p.delete("tema");
  ir("graficas", p);
});

/* ---------------- Búsqueda global (Ctrl+K) ---------------- */
let paleta = null;
function abrirBuscar() {
  if (paleta) return;
  paleta = document.createElement("div"); paleta.className = "paleta";
  paleta.innerHTML = `<div class="caja" role="dialog" aria-label="Buscar tag"><div class="entrada">${icono("buscar")}<input id="q-buscar" placeholder="CUBU_U1_CEG_TEMP, TG-000123, CHDJ_U1…" autocomplete="off" spellcheck="false"></div>
    <ul id="r-buscar"><li class="tenue" style="display:block">Escriba al menos 2 caracteres: nombre, descripción, TG- o topic.</li></ul>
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
        if (r.total > res.length) ul.insertAdjacentHTML("beforeend", `<li class="tenue" style="display:block;font-size:12px">${fmt(r.total)} resultados; se muestran los primeros ${res.length}.</li>`);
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
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") { e.preventDefault(); paleta ? cerrarBuscar() : abrirBuscar(); }
  else if (e.key === "Escape") { if (paleta) cerrarBuscar(); else if ($("#ficha").classList.contains("abierta")) cerrarFicha(); }
});
$("#abrir-buscar").addEventListener("click", abrirBuscar);

/* ---------------- Ficha del tag ---------------- */
const SALUD = { ok: ["Bien", "bien"], calidad_mala: ["Calidad mala", "g-alta"], sin_actualizar: ["Sin actualizar", "g-alta"], sin_dato: ["Sin dato", "g-critica"], excluido: ["No se revisa", ""] };
export const chipSalud = s => s && SALUD[s] ? `<span class="chip ${SALUD[s][1]}">${SALUD[s][0]}</span>` : "";
const TIPO = { 1: "Analógico", 2: "Discreto", 3: "Texto", 7: "Resumen analógico" };

export async function abrirFicha(tid) {
  const f = $("#ficha");
  f.innerHTML = `<header><div class="tid">${esc(tid)}<button class="boton-icono" id="cerrar-ficha" aria-label="Cerrar la ficha">${icono("cerrar")}</button></div><div class="cargando">Cargando la ficha…</div></header>`;
  f.classList.add("abierta"); f.setAttribute("aria-hidden", "false"); $("#velo").classList.add("abierto");
  $("#cerrar-ficha").onclick = cerrarFicha;
  try {
    const [t, hallazgos, origen] = await Promise.all([api("/api/catalogo/tags/" + encodeURIComponent(tid)),
      api("/api/situacion/tag/" + encodeURIComponent(tid)).catch(() => []), api("/api/situacion/origen/" + encodeURIComponent(tid)).catch(() => null)]);
    const v = (t.versiones || []).find(x => !x.hasta) || (t.versiones || []).at(-1) || {};
    const at = v.atributos || {};
    const cambios = (t.versiones || []).filter(x => x.cambios).length;
    const rango = at.MinEU != null || at.MaxEU != null ? `${at.MinEU ?? "?"} a ${at.MaxEU ?? "?"} ${at.Unit && at.Unit !== "None" ? esc(at.Unit) : ""}` : null;
    f.innerHTML = `
      <header>
        <div class="tid">${esc(t.tid)} · ${esc(TIPO[t.tag_type] || "Tag")}<button class="boton-icono" id="cerrar-ficha" aria-label="Cerrar la ficha">${icono("cerrar")}</button></div>
        <h2><span>${esc(t.nombre)}</span><button class="boton-icono" id="copiar-nombre" title="Copiar el nombre" aria-label="Copiar el nombre">${icono("copiar")}</button></h2>
        <p>${esc(at.Description || "Sin descripción")}</p>
        <div class="chips">${t.central ? `<span class="chip">${esc(t.central)}</span>` : '<span class="chip">Sin central</span>'}
          ${t.unidad ? `<span class="chip">${esc(t.unidad)}</span>` : ""}${t.sistema ? `<span class="chip">${esc(t.sistema)}</span>` : ""}
          ${t.estado !== "vigente" ? `<span class="chip g-critica">${esc(t.estado)}</span>` : ""}${chipSalud(t.salud)}${t.en_seguimiento ? '<span class="chip nuevo">En seguimiento</span>' : ""}</div>
      </header>
      <div class="cuerpo">
        <section><h3>Hallazgos abiertos <span class="chip">${hallazgos.length}</span></h3>
          ${hallazgos.length ? hallazgos.map(h => `<div class="hallazgo"><span class="punto p-${h.gravedad}"></span><div><b>${esc(h.titulo)}</b>
            <span class="chip g-${h.gravedad}" style="margin-left:6px">${GRAVEDAD[h.gravedad].nombre}</span>
            <small>${esc(h.detalle || h.explicacion)} · desde ${fecha(h.abierto, false)}</small></div></div>`).join("")
            : `<div class="suave" style="display:flex;gap:8px;align-items:center">${icono("ok")} Nada que corregir en este tag.</div>`}
        </section>
        <section><h3>Salud de los datos</h3><dl>
          <dt>Estado</dt><dd>${chipSalud(t.salud) || "Sin revisar"} ${t.salud_desde ? `<span class="tenue">desde ${fecha(t.salud_desde, false)}</span>` : ""}</dd>
          <dt>Último valor</dt><dd>${fecha(t.ultimo_valor)} <span class="tenue">${t.ultimo_valor ? hace(t.ultimo_valor) : ""}</span></dd>
          ${t.salud_texto ? `<dt>Calidad</dt><dd>${esc(t.salud_texto)}</dd>` : ""}
          ${t.salud_regla ? `<dt>Regla</dt><dd>${esc(t.salud_regla)}</dd>` : ""}
          ${t.excepcion ? `<dt>Excepción</dt><dd>${esc(t.excepcion)}${t.excepcion_plazo ? ` · ${t.excepcion_plazo} h` : ""} · ${esc(t.excepcion_motivo || "")}</dd>` : ""}
        </dl></section>
        <section><h3>Configuración en el Historian</h3><dl>
          ${rango ? `<dt>Rango</dt><dd>${rango}</dd>` : ""}
          ${at.Unit && !rango ? `<dt>Unidad</dt><dd>${esc(at.Unit)}</dd>` : ""}
          ${at.Message0 != null ? `<dt>Estados</dt><dd>0 = ${esc(at.Message0)} · 1 = ${esc(at.Message1)}</dd>` : ""}
          <dt>Ítem</dt><dd class="mono">${esc(at.ItemName || "—")}</dd>
          <dt>Almacenamiento</dt><dd>${at.StorageType === "2" ? "Por cambio (delta)" : at.StorageType === "1" ? `Cíclico cada ${at.StorageRate} ms` : esc(at.StorageType ?? "—")}</dd>
          <dt>Creado</dt><dd>${esc((at.DateCreated || "").replace("T", " ").slice(0, 16) || "—")} <span class="tenue">${esc(at.CreatedBy || "")}</span></dd>
          <dt>Historia</dt><dd>${(t.versiones || []).length} versiones · ${cambios} con cambios${t.alertas?.length ? ` · ${t.alertas.length} alertas` : ""}</dd>
        </dl></section>
        <section><h3>Origen del dato</h3>
          <div class="camino"><div>HISTORIAN03</div>
            ${origen?.idas ? `<div>Nodo IDAS <b>${esc(origen.idas.equipo || origen.idas.nombre)}</b></div>` : ""}
            ${origen?.ioserver ? `<div>IOServer <b>${esc(origen.ioserver.aplicacion || origen.ioserver.nombre)}</b>${origen.ioserver.equipo ? ` <span class="tenue">en ${esc(origen.ioserver.equipo)}</span>` : ""}</div>` : ""}
            <div>Topic <b>${esc(origen?.topic || at.TopicKey || "?")}</b></div><div class="mono">${esc(at.ItemName || "—")}</div></div>
          <div class="proximo" style="margin-top:10px">El camino completo hasta el equipo y el sensor llega con Arquitectura (etapa T3).</div></section>
        <section><h3>Calibración</h3><div class="proximo">El sensor instalado y su última calibración (Gestor CT) llegan en la etapa T3.</div></section>
      </div>
      <div class="acciones">
        <a class="boton primario" href="#/graficas?tids=${encodeURIComponent(t.tid)}">${icono("graficas")} Graficar</a>
        <a class="boton" href="#/tags">${icono("tags")} Abrir el catálogo</a>
      </div>`;
    $("#cerrar-ficha").onclick = cerrarFicha;
    $("#copiar-nombre").onclick = () => navigator.clipboard?.writeText(t.nombre);
    f.querySelectorAll(".acciones a").forEach(a => a.addEventListener("click", cerrarFicha));
  } catch (e) {
    f.querySelector(".cargando").outerHTML = `<div class="aviso">${esc(e.message)}</div>`;
  }
}
export function cerrarFicha() {
  $("#ficha").classList.remove("abierta"); $("#ficha").setAttribute("aria-hidden", "true"); $("#velo").classList.remove("abierto");
}
$("#velo").addEventListener("click", cerrarFicha);

/* ---------------- Arranque ---------------- */
$("#marca-svg").innerHTML = marca;
$("#ic-buscar").innerHTML = icono("buscar");
pintarBotonTema(); pintarMenu();
addEventListener("hashchange", mostrar);
(async () => {
  try {
    portal.yo = await api("/api/portal");
    $("#usuario").innerHTML = `${esc(portal.yo.nombre)}<small>${portal.yo.owner ? "Owner" : "Administrador"}</small>`;
  } catch (e) { $("#vista").innerHTML = `<div class="aviso">${esc(e.message)}</div>`; return; }
  mostrar();
  if (leerRuta().id !== "situacion") api("/api/situacion").then(actualizarCuentas).catch(() => { });
})();
