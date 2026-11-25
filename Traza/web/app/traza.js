// TRAZA · cascarón del portal: menú, rutas (#/area?param=valor), tema, búsqueda (Ctrl+K) y ficha del tag.
// T1: Situación. T2: Tags, Cambios y alertas y Administración son vistas propias.
// Gráficas y el Taller siguen con su página actual dentro de un marco (T4 y T5); Calibraciones muestra el Gestor CT (T6).
import { marca } from "./iconos.js";
import { $, esc, fmt, api, icono, chipSalud, actualizarCuentas } from "./comun.js";
import { abrirFicha, cerrarFicha } from "./ficha.js";

/* ---------------- Áreas del portal ---------------- */
const AREAS = [
  { id: "situacion", titulo: "Situación", sub: "Qué hay que corregir hoy en HISTORIAN03", icono: "situacion", vista: () => import("./vistas/situacion.js") },
  { id: "tags", titulo: "Tags", sub: "Catálogo vivo de HISTORIAN03: todos los tags, con su historia y su clasificación", icono: "tags", vista: () => import("./vistas/tags.js") },
  { id: "alertas", titulo: "Cambios y alertas", sub: "Altas, bajas, renombres, configuración y salud de los datos", icono: "alertas", vista: () => import("./vistas/alertas.js") },
  { id: "arquitectura", titulo: "Arquitectura", sub: "Del Historian hasta el sensor: nodos IDAS, IOServers, topics, equipos y sensores", icono: "arquitectura", vista: () => import("./vistas/arquitectura.js") },
  { id: "graficas", titulo: "Gráficas", sub: "Historia, tiempo real, rangos largos, vistas guardadas y lista de seguimiento", icono: "graficas", vista: () => import("./vistas/graficas.js") },
  { rotulo: "Herramientas" },
  { id: "calibraciones", titulo: "Calibraciones", sub: "Sensores de temperatura, pruebas, rondas, patrones e informes (módulo de TRAZA desde T6)", icono: "calibraciones", marco: "/ct/", sinTema: true },
  { id: "taller", titulo: "Taller de nombres", sub: "Propuesta de nombres para el renombre futuro", icono: "taller", marco: "/taller", sinTema: true },
  { id: "admin", titulo: "Administración", sub: "Revisiones de HISTORIAN03, bitácora de consultas y acceso", icono: "admin", vista: () => import("./vistas/admin.js") },
];
const porId = Object.fromEntries(AREAS.filter(a => a.id).map(a => [a.id, a]));
const portal = { yo: null };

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

/* ---------------- Rutas ---------------- */
function leerRuta() {
  const [ruta, q] = location.hash.replace(/^#\/?/, "").split("?");
  return { id: porId[ruta] ? ruta : "situacion", params: new URLSearchParams(q || "") };
}
const marcos = {};   // un marco por área, que se conserva al cambiar de área
let vistaActual = null, idActual = null;
function decir(f, msg) { try { f.contentWindow?.postMessage({ gestor: true, ...msg }, location.origin); } catch { } }

async function mostrar() {
  const { id, params } = leerRuta(), a = porId[id];
  // Una vista propia que solo cambió sus filtros (history.replaceState) no se vuelve a cargar.
  document.querySelectorAll("#menu a").forEach(x => x.classList.toggle("activo", x.dataset.area === id));
  $("#titulo").textContent = a.titulo; $("#subtitulo").textContent = a.sub; document.title = `${a.titulo} · TRAZA`;
  const vista = $("#vista");
  if (vistaActual && idActual === id && vistaActual.cambiarParams) { vistaActual.cambiarParams(params); return; }
  vistaActual?.salir?.(); vistaActual = null; idActual = id;
  for (const [k, f] of Object.entries(marcos)) { const visible = k === id; f.classList.toggle("oculto", !visible); if (f.dataset.mismoOrigen) decir(f, { tipo: "visible", visible }); }
  $("#barra-externa")?.classList.toggle("oculto", id !== "calibraciones");
  [...vista.children].forEach(c => { if (!c.matches("iframe")) c.remove(); });

  if (a.marco || a.externo) {
    vista.className = "contenido lleno";
    let f = marcos[id];
    const destino = a.externo ? portal.yo?.calibraciones : urlMarco(a, params);
    if (!f) {
      f = marcos[id] = document.createElement("iframe");
      f.className = "marco"; f.title = a.titulo;
      if (!a.externo) f.dataset.mismoOrigen = "1";
      f.src = destino; vista.append(f);
    } else if (params.toString() && !a.externo) f.src = destino;   // p. ej. «Graficar» con otros tags
    if (a.externo) pintarBarraExterna(destino);
    return;
  }
  vista.className = "contenido";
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
function pintarBarraExterna(url) {
  let barra = $("#barra-externa");
  if (!barra) {
    barra = document.createElement("div"); barra.id = "barra-externa"; barra.className = "barra-externa";
    $(".principal").append(barra);
  }
  barra.innerHTML = `<a class="boton" href="${esc(url)}" target="_blank" rel="noopener">${icono("externo")} Abrir el Gestor CT en otra pestaña</a>`;
  barra.classList.remove("oculto");
}
function proximo(a) {
  return `<div class="prox"><div class="tarjeta"><h2>${icono(a.icono)} ${esc(a.titulo)} · llega en la etapa ${esc(a.proximo)}</h2>
    <p class="suave">Un árbol vivo de cada central: HISTORIAN03 → nodo IDAS → IOServer → topic → equipo → sensor. Hasta el topic se arma solo
    con el catálogo; los equipos y sensores se cargan a mano, y cada sensor de temperatura llega hasta su última calibración en el Gestor CT.</p>
    <ol class="suave"><li>Niveles automáticos desde el catálogo vivo.</li><li>Registro común de equipos y sensores (carga manual).</li>
    <li>Enlace con las calibraciones y «tags sin camino» en Situación.</li></ol></div></div>`;
}

/* Mensajes de las páginas en marco: un enlace a /graficas salta al área Gráficas. */
addEventListener("message", e => {
  if (e.origin !== location.origin || !e.data?.gestor || e.data.tipo !== "ir") return;
  const url = String(e.data.url || ""); if (!url.startsWith("/graficas")) return;
  const p = new URLSearchParams(url.split("?")[1] || ""); p.delete("embebido"); p.delete("tema");
  location.hash = "#/graficas" + (p.toString() ? "?" + p : "");
});

/* ---------------- Búsqueda global (Ctrl+K) ---------------- */
let paleta = null;
function abrirBuscar() {
  if (paleta) return;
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
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") { e.preventDefault(); paleta ? cerrarBuscar() : abrirBuscar(); }
  else if (e.key === "Escape") { if (paleta) cerrarBuscar(); else if ($("#ficha").classList.contains("abierta")) cerrarFicha(); }
});
$("#abrir-buscar").addEventListener("click", abrirBuscar);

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
