// TRAZA · vista Arquitectura (T3): del Historian hasta el sensor.
// Árbol por central: HISTORIAN03 → nodo IDAS → IOServer → topic → equipos y sensores (cargados a mano, anidados).
// A la derecha, el detalle del nodo elegido: su camino, sus datos, sus equipos y los tags que salen de él, con la verificación
// de los sensores de temperatura (Gestor CT). Desde el topic se indica de qué equipo o sensor sale cada tag.
import { $, esc, fmt, fecha, api, icono, chipSalud, chipCal, avisar } from "../comun.js";
import { abrirFicha } from "../ficha.js";
import { dibujarPlano } from "./plano.js";
import { dibujarPlanta } from "./planta.js";
let unidadPlanta = sessionStorage.getItem("traza-arq-unidad") || "U1";
// Modo de la vista (03-12-2026): «plano» (dibujo descendente, por defecto) o «lista» (el árbol de siempre).
let modo = sessionStorage.getItem("traza-arq-modo") || "plano";

const DRIVER = { SIDIR: "Siemens S7 (SIDIRECT)", MBTCP: "Modbus TCP", DASMBTCP: "Modbus TCP (DAS)", Gateway: "OI Gateway (OPC UA)", InSQL_Manual_Data: "Datos manuales",
  DASSIDirect: "Siemens S7 (DAS SIDirect)", OPCClient: "Cliente OPC", MDAS: "MDAS (interno del Historian)" };
const TIPOS = {
  equipo: ["PLC", "Módulo de E/S", "Relé de protección", "Medidor de energía", "Regulador de tensión (AVR)", "Gateway o convertidor", "Switch", "Enlace de fibra", "Servidor o PC", "UPS", "Otro"],
  sensor: ["RTD", "Termocupla", "Transmisor de presión", "Transmisor de nivel", "Transmisor de caudal", "Sensor de vibración", "Sensor de posición", "Transformador de medida (TC/TP)", "Sensor de velocidad", "Otro"],
};
let raiz, mapa, cal = {}, central, filtro, sel, abiertos, tempo, tagsTopic = null;
const idx = { idas: {}, io: {}, topic: {}, equipo: {} };

export default {
  async entrar(cont, params) {
    raiz = cont; central = params.get("central") ?? ""; filtro = params.get("q") || ""; sel = params.get("n") || "";
    abiertos = new Set(JSON.parse(sessionStorage.getItem("traza-arq-abiertos") || "[]"));
    raiz.innerHTML = '<div class="cargando">Armando el árbol…</div>';
    await cargar();
    if (sel && sel !== "historian" && mapa) elegir(sel);   // abre el árbol hasta el nodo pedido
    api("/api/calibraciones/tags").then(r => { cal = r || {}; if (sel.startsWith("topic:") || sel.startsWith("equipo:")) pintarDetalle(); }).catch(() => { cal = null; });
  },
  salir() { clearTimeout(tempo); },
};

async function cargar() {
  try { mapa = await api("/api/arquitectura"); }
  catch (e) { raiz.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; return; }
  for (const k of Object.keys(idx)) idx[k] = {};
  mapa.idas.forEach(x => idx.idas[x.clave] = x); mapa.ioservers.forEach(x => idx.io[x.clave] = x);
  mapa.topics.forEach(x => idx.topic[x.clave] = x); mapa.equipos.forEach(x => idx.equipo[x.id] = x);
  pintar();
}
function guardarUrl() {
  const p = new URLSearchParams(); if (central) p.set("central", central); if (filtro) p.set("q", filtro); if (sel) p.set("n", sel);
  history.replaceState(null, "", "#/arquitectura" + (p.toString() ? "?" + p : ""));
  sessionStorage.setItem("traza-arq-abiertos", JSON.stringify([...abiertos]));
}

/* ---------------- Estructura ---------------- */
const hijosEquipo = (topic, padre) => mapa.equipos.filter(e => padre == null ? e.topic === topic && e.padre == null : e.padre === padre).sort((a, b) => a.nombre.localeCompare(b.nombre));
function topicDe(e) { let x = e, n = 0; while (x && x.padre != null && n++ < 50) x = idx.equipo[x.padre]; return x?.topic ?? null; }
function caminoEquipo(e) { const l = []; let x = e, n = 0; while (x && n++ < 50) { l.unshift(x); x = x.padre != null ? idx.equipo[x.padre] : null; } return l; }
function topicsVisibles() {
  const q = filtro.toLowerCase();
  return mapa.topics.filter(t => (central === "" || (central === "-" ? !t.central : t.central === central)) && (t.tags > 0 || central === "" || central === "-"))
    .filter(t => !q || t.nombre.toLowerCase().includes(q) || mapa.equipos.some(e => topicDe(e) === t.clave && `${e.nombre} ${e.tipo} ${e.serie || ""}`.toLowerCase().includes(q)));
}

function pintar() {
  const centrales = {}; for (const t of mapa.topics) if (t.tags) centrales[t.central || "-"] = (centrales[t.central || "-"] || 0) + t.tags;
  // Una central a la vez (03-12-2026): no se mezclan centrales. Sin central elegida, la última vista o la de más tags.
  if (central === "" || !centrales[central]) {
    const ult = sessionStorage.getItem("traza-arq-central");
    central = ult && centrales[ult] ? ult : (Object.entries(centrales).filter(([c]) => c !== "-").sort((a, b) => b[1] - a[1])[0] || ["-"])[0];
    guardarUrl();
  }
  sessionStorage.setItem("traza-arq-central", central);
  const tags = mapa.topics.filter(t => central === "-" ? !t.central : t.central === central).reduce((a, t) => a + t.tags, 0);
  const camino = mapa.topics.filter(t => central === "-" ? !t.central : t.central === central).reduce((a, t) => a + t.conCamino, 0);
  raiz.innerHTML = `
    <div class="pildoras">
      ${Object.entries(centrales).sort((a, b) => a[0].localeCompare(b[0])).map(([c, n]) => `<button type="button" class="pildora ${central === c ? "activa" : ""}" data-c="${esc(c)}">${c === "-" ? "Sin central" : esc(c)} <b>${fmt(n)}</b></button>`).join("")}
    </div>
    <div class="arq ${modo !== "lista" ? "arq-plano" : ""}">
      <div class="tarjeta arbol-tarjeta">
        <div class="filtros"><input class="campo" id="arq-q" type="search" placeholder="Filtrar topics, equipos o sensores…" value="${esc(filtro)}">
          <span class="tenue" title="Tags vigentes con equipo o sensor asignado">${tags ? Math.round(100 * camino / tags) : 0} % con camino</span>
          <span class="segmentos" role="radiogroup" aria-label="Vista"><button type="button" data-modo="plano" class="${modo === "plano" ? "activo" : ""}">Plano</button><button type="button" data-modo="planta" class="${modo === "planta" ? "activo" : ""}" title="La unidad como casa de máquinas, con todos sus tags">Planta</button><button type="button" data-modo="lista" class="${modo === "lista" ? "activo" : ""}">Lista</button></span></div>
        <div class="arbol" id="arbol" role="tree"></div>
      </div>
      <div class="tarjeta detalle-arq" id="detalle"></div>
    </div>`;
  raiz.querySelectorAll("[data-modo]").forEach(b => b.onclick = () => { modo = b.dataset.modo; sessionStorage.setItem("traza-arq-modo", modo); pintar(); });
  raiz.querySelectorAll(".pildoras .pildora").forEach(b => b.onclick = () => { central = b.dataset.c; guardarUrl(); pintar(); });
  $("#arq-q", raiz).oninput = e => { clearTimeout(tempo); tempo = setTimeout(() => { filtro = e.target.value.trim(); guardarUrl(); pintarArbol(); }, 200); };
  pintarArbol(); if (modo !== "planta") pintarDetalle();
}

function pintarArbol() {
  if (modo === "planta") {
    // Planta (03-12-2026): la unidad como casa de máquinas, con todos sus tags en su lugar (vistas/planta.js).
    // Toda la central en un solo dibujo (U1, U2, comunes…); el detalle de un sistema se abre en una ventana.
    $("#detalle", raiz).hidden = true;
    dibujarPlanta($("#arbol", raiz), { central }).catch(e => { $("#arbol", raiz).innerHTML = `<div class="aviso">${esc(e.message)}</div>`; });
    return;
  }
  if (modo === "plano") {
    const arbol = $("#arbol", raiz); arbol.setAttribute("role", "region");
    dibujarPlano(arbol, { mapa, idx, central, sel, abiertos, topicsVisibles,
      alElegir: n => elegir(n),
      alAlternar: (n, abrir) => { abrir ? abiertos.add(n) : abiertos.delete(n); guardarUrl(); pintarArbol(); } });
    return;
  }
  const topics = topicsVisibles();
  // Agrupa topics por IOServer y estos por nodo IDAS.
  const porIo = {}; for (const t of topics) (porIo[t.ioserver ?? "?"] ??= []).push(t);
  const porIdas = {}; for (const k of Object.keys(porIo)) { const io = idx.io[k]; (porIdas[io?.idas ?? "?"] ??= []).push(k); }
  const forzar = !!filtro;   // con filtro se abre todo
  const nodo = (clave, tipo, ic, etiqueta, meta, hijos, nivel) => {
    const abierto = forzar || abiertos.has(clave), tiene = !!hijos;
    return `<div class="nodo" role="treeitem" aria-expanded="${tiene ? abierto : ""}" style="--nivel:${nivel}">
      <div class="fila-nodo ${sel === clave ? "sel" : ""}" data-n="${esc(clave)}">
        ${tiene ? `<button type="button" class="caret" data-t="${esc(clave)}" aria-label="${abierto ? "Cerrar" : "Abrir"}">${icono(abierto ? "abajo" : "derecha")}</button>` : '<span class="caret"></span>'}
        <span class="ic-${tipo}">${icono(ic)}</span><span class="et">${etiqueta}</span><span class="meta">${meta}</span></div>
      ${tiene && abierto ? `<div class="hijos" role="group">${hijos()}</div>` : ""}</div>`;
  };
  const metaTopic = t => `${t.malos ? `<span class="chip g-alta" title="Tags con problemas de datos">${fmt(t.malos)}</span>` : ""}<span class="cuenta-tags" title="Tags vigentes">${fmt(t.tags)}</span>
    <span class="mini-barra" title="${fmt(t.conCamino)} de ${fmt(t.tags)} con camino"><span style="width:${t.tags ? (100 * t.conCamino / t.tags).toFixed(0) : 0}%"></span></span>`;
  const equipos = (topic, padre, nivel) => hijosEquipo(topic, padre).map(e => nodo("equipo:" + e.id, e.clase, e.clase === "sensor" ? "sensor" : "equipo",
    `${esc(e.nombre)} <span class="tenue">${esc(e.tipo)}</span>`, e.tags ? `<span class="cuenta-tags">${fmt(e.tags)}</span>` : "",
    hijosEquipo(topic, e.id).length ? () => equipos(topic, e.id, nivel + 1) : null, nivel)).join("");
  const html = Object.keys(porIdas).sort().map(kIdas => {
    const d = idx.idas[kIdas];
    const ios = porIdas[kIdas], n = ios.reduce((a, k) => a + porIo[k].reduce((b, t) => b + t.tags, 0), 0);
    return nodo("idas:" + kIdas, "idas", "servidor", d ? `Nodo IDAS <b>${esc(d.equipo || d.nombre)}</b>` : "Sin nodo IDAS", `<span class="cuenta-tags">${fmt(n)}</span>`, () =>
      ios.sort((a, b) => (idx.io[a]?.nombre || "").localeCompare(idx.io[b]?.nombre || "")).map(kIo => {
        const io = idx.io[kIo], ts = porIo[kIo];
        return nodo("io:" + kIo, "io", "enchufe", io ? `<b>${esc(io.aplicacion || io.nombre)}</b> <span class="tenue">${esc(DRIVER[io.aplicacion] || "")}</span>` : "Sin IOServer",
          `<span class="cuenta-tags">${fmt(ts.reduce((b, t) => b + t.tags, 0))}</span>`, () =>
          ts.map(t => nodo("topic:" + t.clave, "topic", "topic", esc(t.nombre), metaTopic(t), hijosEquipo(t.clave, null).length ? () => equipos(t.clave, null, 3) : null, 2)).join(""), 1);
      }).join(""), 0);
  }).join("");
  const arbol = $("#arbol", raiz);
  arbol.innerHTML = `<div class="nodo raiz"><div class="fila-nodo ${sel === "" || sel === "historian" ? "sel" : ""}" data-n="historian"><span class="caret"></span><span class="ic-hist">${icono("historian")}</span><span class="et"><b>HISTORIAN03</b></span><span class="meta tenue">${fmt(topics.length)} topics</span></div></div>`
    + (html || '<div class="vacio">Ningún topic con estos filtros.</div>');
  arbol.querySelectorAll(".caret[data-t]").forEach(b => b.onclick = ev => { ev.stopPropagation(); const k = b.dataset.t; abiertos.has(k) ? abiertos.delete(k) : abiertos.add(k); guardarUrl(); pintarArbol(); });
  arbol.querySelectorAll(".fila-nodo").forEach(f => f.onclick = () => { elegir(f.dataset.n); });
}
function elegir(n) {
  sel = n; tagsTopic = null;
  // Abre los antecesores para que el nodo elegido quede a la vista.
  const [tipo, id] = n.split(":");
  if (tipo === "equipo") { const e = idx.equipo[id]; if (e) { caminoEquipo(e).slice(0, -1).forEach(x => abiertos.add("equipo:" + x.id)); abrirTopic(topicDe(e)); } }
  if (tipo === "topic") abrirTopic(+id);
  if (tipo === "io") abiertos.add("idas:" + (idx.io[id]?.idas ?? "?"));
  guardarUrl(); pintarArbol(); pintarDetalle();
}
function abrirTopic(clave) { const t = idx.topic[clave]; if (!t) return; abiertos.add("topic:" + clave); abiertos.add("io:" + (t.ioserver ?? "?")); abiertos.add("idas:" + (idx.io[t.ioserver]?.idas ?? "?")); }

/* ---------------- Detalle ---------------- */
function cadena(pasos) {
  return `<div class="cadena">${pasos.map((p, i) => `${i ? `<span class="flecha">${icono("derecha")}</span>` : ""}<button type="button" class="paso ${p.n === sel ? "actual" : ""}" data-n="${esc(p.n || "")}" ${p.n ? "" : "disabled"}>${icono(p.ic)}<span>${p.t}</span></button>`).join("")}</div>`;
}
function pasosTopic(t) {
  const io = idx.io[t.ioserver], d = io ? idx.idas[io.idas] : null;
  return [{ n: "historian", ic: "historian", t: "HISTORIAN03" }, d && { n: "idas:" + d.clave, ic: "servidor", t: esc(d.equipo || d.nombre) },
    io && { n: "io:" + io.clave, ic: "enchufe", t: esc(io.aplicacion || io.nombre) }, { n: "topic:" + t.clave, ic: "topic", t: esc(t.nombre) }].filter(Boolean);
}

async function pintarDetalle() {
  const det = $("#detalle", raiz); if (!det) return;
  const [tipo, id] = (sel || "historian").split(":");
  if (tipo === "historian") {
    const sinCamino = mapa.topics.reduce((a, t) => a + t.tags - t.conCamino, 0);
    det.innerHTML = `<h2>${icono("historian")} HISTORIAN03</h2>
      <p class="suave">Elija un nodo del árbol. Hasta el topic, el árbol sale solo del catálogo vivo. Debajo de cada topic se cargan a mano los equipos y sensores, y se indica de cuál sale cada tag.</p>
      <div class="kpis compactos"><div class="kpi"><div class="et">Nodos IDAS</div><div class="n">${fmt(mapa.idas.length)}</div></div>
        <div class="kpi"><div class="et">IOServers</div><div class="n">${fmt(mapa.ioservers.length)}</div></div>
        <div class="kpi"><div class="et">Topics</div><div class="n">${fmt(mapa.topics.length)}</div></div>
        <div class="kpi"><div class="et">Equipos y sensores</div><div class="n">${fmt(mapa.equipos.length)}</div></div>
        <div class="kpi"><div class="et">Tags sin camino</div><div class="n">${fmt(sinCamino)}</div></div></div>`;
    return;
  }
  if (tipo === "idas" || tipo === "io") {
    const io = tipo === "io" ? idx.io[id] : null, d = tipo === "idas" ? idx.idas[id] : idx.idas[io?.idas];
    const ios = tipo === "io" ? [io].filter(Boolean) : mapa.ioservers.filter(x => String(x.idas) === id);
    const topics = mapa.topics.filter(t => ios.some(x => x.clave === t.ioserver));
    det.innerHTML = `${cadena([{ n: "historian", ic: "historian", t: "HISTORIAN03" }, d && { n: "idas:" + d.clave, ic: "servidor", t: esc(d.equipo || d.nombre) }, io && { n: "io:" + io.clave, ic: "enchufe", t: esc(io.aplicacion || io.nombre) }].filter(Boolean))}
      <h2>${tipo === "io" ? `${icono("enchufe")} IOServer ${esc(io?.aplicacion || io?.nombre || "")}` : `${icono("servidor")} Nodo IDAS ${esc(d?.equipo || d?.nombre || "sin datos")}`}</h2>
      <dl class="dl">${tipo === "io" && io ? `<dt>Aplicación</dt><dd>${esc(io.aplicacion || "—")} <span class="tenue">${esc(DRIVER[io.aplicacion] || "")}</span></dd><dt>Equipo</dt><dd>${esc(io.equipo || "—")}</dd><dt>Nombre en el Historian</dt><dd class="mono">${esc(io.nombre)}</dd>` : ""}
        ${d ? `<dt>Nodo IDAS</dt><dd>${esc(d.equipo || "—")} <span class="tenue mono">${esc(d.nombre)}</span></dd>` : ""}
        <dt>Topics</dt><dd>${fmt(topics.length)}</dd><dt>Tags</dt><dd>${fmt(topics.reduce((a, t) => a + t.tags, 0))}</dd></dl>
      <h3 class="sub">Topics</h3><div class="lista-nodos">${topics.map(t => `<button type="button" class="enlace-nodo" data-n="topic:${t.clave}">${icono("topic")} ${esc(t.nombre)} <span class="tenue">${fmt(t.tags)} tags</span></button>`).join("") || '<span class="tenue">Ninguno.</span>'}</div>`;
    enlazar(det); return;
  }
  if (tipo === "topic") return detalleTopic(det, +id);
  if (tipo === "equipo") return detalleEquipo(det, +id);
}
function enlazar(det) { det.querySelectorAll("[data-n]").forEach(b => b.onclick = () => b.dataset.n && elegir(b.dataset.n)); }

async function detalleTopic(det, clave, preEquipo) {
  const t = idx.topic[clave]; if (!t) { det.innerHTML = '<div class="aviso">Ese topic ya no está en el catálogo.</div>'; return; }
  const equiposTopic = mapa.equipos.filter(e => topicDe(e) === clave);
  det.innerHTML = `${cadena(pasosTopic(t))}
    <h2>${icono("topic")} ${esc(t.nombre)} <span class="acciones"><button class="boton" type="button" id="nuevo-eq">${icono("mas")} Equipo o sensor</button></span></h2>
    <div class="kpis compactos"><div class="kpi"><div class="et">Tags</div><div class="n">${fmt(t.tags)}</div></div>
      <div class="kpi"><div class="et">Con problemas de datos</div><div class="n">${fmt(t.malos)}</div></div>
      <div class="kpi"><div class="et">Con camino</div><div class="n">${fmt(t.conCamino)}</div></div>
      <div class="kpi"><div class="et">Equipos y sensores</div><div class="n">${fmt(equiposTopic.length)}</div></div></div>
    <div id="form-eq"></div>
    <h3 class="sub">Tags del topic</h3><div id="tags-topic"><div class="cargando">Cargando tags…</div></div>`;
  enlazar(det);
  $("#nuevo-eq", det).onclick = () => formEquipo($("#form-eq", det), { topic: clave });
  try { tagsTopic = await api(`/api/arquitectura/topic/${clave}/tags`); } catch (e) { $("#tags-topic", det).innerHTML = `<div class="aviso">${esc(e.message)}</div>`; return; }
  tablaTags($("#tags-topic", det), tagsTopic, { equipos: equiposTopic, preEquipo, alCambiar: () => detalleTopic(det, clave) });
}

async function detalleEquipo(det, id) {
  const e = idx.equipo[id]; if (!e) { det.innerHTML = '<div class="aviso">Ese equipo ya no existe.</div>'; return; }
  const clave = topicDe(e), t = idx.topic[clave], hijos = hijosEquipo(clave, id);
  det.innerHTML = `${cadena([...(t ? pasosTopic(t) : []), ...caminoEquipo(e).map(x => ({ n: "equipo:" + x.id, ic: x.clase === "sensor" ? "sensor" : "equipo", t: esc(x.nombre) }))])}
    <h2>${icono(e.clase === "sensor" ? "sensor" : "equipo")} ${esc(e.nombre)} <span class="chip">${e.clase === "sensor" ? "Sensor" : "Equipo"}</span>
      <span class="acciones"><button class="boton" type="button" id="editar-eq">Editar</button>
      ${e.clase === "equipo" ? `<button class="boton" type="button" id="hijo-eq">${icono("mas")} Debajo</button>` : ""}
      <button class="boton-icono borde" type="button" id="borrar-eq" title="Borrar" aria-label="Borrar">${icono("borrar")}</button></span></h2>
    <dl class="dl"><dt>Tipo</dt><dd>${esc(e.tipo)}</dd>
      ${e.marca || e.modelo ? `<dt>Marca y modelo</dt><dd>${esc([e.marca, e.modelo].filter(Boolean).join(" · "))}</dd>` : ""}
      ${e.serie ? `<dt>Serie</dt><dd class="mono">${esc(e.serie)}</dd>` : ""}${e.ubicacion ? `<dt>Ubicación</dt><dd>${esc(e.ubicacion)}</dd>` : ""}
      ${e.direccion ? `<dt>Dirección</dt><dd class="mono">${esc(e.direccion)}</dd>` : ""}${e.notas ? `<dt>Notas</dt><dd>${esc(e.notas)}</dd>` : ""}
      <dt>Registro</dt><dd class="tenue">${esc(e.creado_por || "")}, ${fecha(e.creado, false)}${e.modificado !== e.creado ? ` · cambiado por ${esc(e.modificado_por || "")}, ${fecha(e.modificado, false)}` : ""}</dd></dl>
    <div id="form-eq"></div><div id="confirmar"></div>
    ${hijos.length ? `<h3 class="sub">Debajo</h3><div class="lista-nodos">${hijos.map(h => `<button type="button" class="enlace-nodo" data-n="equipo:${h.id}">${icono(h.clase === "sensor" ? "sensor" : "equipo")} ${esc(h.nombre)} <span class="tenue">${esc(h.tipo)}</span></button>`).join("")}</div>` : ""}
    <h3 class="sub">Tags que salen de aquí <span class="acciones"><button class="boton" type="button" id="asignar-desde">Asignar tags del topic</button></span></h3>
    <div id="tags-eq"><div class="cargando">Cargando tags…</div></div>`;
  enlazar(det);
  $("#editar-eq", det).onclick = () => formEquipo($("#form-eq", det), e);
  const hb = $("#hijo-eq", det); if (hb) hb.onclick = () => formEquipo($("#form-eq", det), { padre: id });
  $("#asignar-desde", det).onclick = () => { sel = "topic:" + clave; guardarUrl(); pintarArbol(); detalleTopic(det, clave, id); };
  $("#borrar-eq", det).onclick = () => {
    $("#confirmar", det).innerHTML = `<div class="confirmar">¿Borrar «${esc(e.nombre)}»? ${e.tags === 1 ? "Su tag queda sin camino." : e.tags ? `Sus ${fmt(e.tags)} tags quedan sin camino.` : ""}
      <button class="boton peligro" type="button" id="si-borrar">Borrar</button><button class="boton" type="button" id="no-borrar">Cancelar</button></div>`;
    $("#no-borrar", det).onclick = () => $("#confirmar", det).innerHTML = "";
    $("#si-borrar", det).onclick = async () => {
      try { await api("/api/arquitectura/equipos/" + id, { metodo: "DELETE" }); avisar("Borrado."); sel = "topic:" + clave; guardarUrl(); await cargar(); }
      catch (er) { $("#confirmar", det).innerHTML = `<div class="aviso">${esc(er.message)}</div>`; }
    };
  };
  try { tablaTags($("#tags-eq", det), await api(`/api/arquitectura/equipos/${id}/tags`), { soloQuitar: true, alCambiar: () => detalleEquipo(det, id) }); }
  catch (er) { $("#tags-eq", det).innerHTML = `<div class="aviso">${esc(er.message)}</div>`; }
}

/* Tabla de tags con selección: asignar a un equipo o sensor, o quitar la asignación. Cada nombre abre la ficha. */
function tablaTags(cont, tags, { equipos = [], preEquipo, soloQuitar = false, alCambiar }) {
  if (!tags.length) { cont.innerHTML = `<div class="vacio">${soloQuitar ? "Todavía no se asignó ningún tag a este equipo." : "Este topic no tiene tags vigentes."}</div>`; return; }
  const elegidos = new Set();
  const opciones = equipos.map(e => ({ e, ruta: caminoEquipo(e).map(x => x.nombre).join(" › ") })).sort((a, b) => a.ruta.localeCompare(b.ruta));
  cont.innerHTML = `<div class="barra-sel oculto" id="tt-barra"><b id="tt-n"></b>
      ${soloQuitar ? "" : `<select class="campo" id="tt-eq"><option value="">Asignar a…</option>${opciones.map(o => `<option value="${o.e.id}" ${o.e.id === preEquipo ? "selected" : ""}>${esc(o.ruta)}</option>`).join("")}</select>
      <button class="boton primario" type="button" id="tt-asignar">Asignar</button>`}
      <button class="boton" type="button" id="tt-quitar">Quitar la asignación</button><span class="error oculto" id="tt-error"></span></div>
    ${!soloQuitar && !equipos.length ? '<p class="tenue">Para indicar de dónde sale cada tag, primero agregue un equipo o sensor a este topic.</p>' : ""}
    <table class="tabla"><thead><tr><th style="width:28px"><input type="checkbox" id="tt-todos" aria-label="Seleccionar todos"></th><th>Tag</th><th style="width:110px">Salud</th><th>Sale de</th><th style="width:150px">Verificación</th></tr></thead><tbody>
    ${tags.map(t => { const c = cal?.[t.tid]; const e = t.equipo != null ? idx.equipo[t.equipo] : null; return `<tr>
      <td><input type="checkbox" data-tid="${esc(t.tid)}" aria-label="Seleccionar ${esc(t.nombre)}"></td>
      <td><button type="button" class="enlace nombre" data-ficha="${esc(t.tid)}">${esc(t.nombre)}</button><div class="desc">${esc(t.descripcion || "Sin descripción")}${t.unidad && t.unidad !== "None" ? " · " + esc(t.unidad) : ""}</div></td>
      <td>${chipSalud(t.salud)}</td>
      <td>${e ? `<button type="button" class="enlace" data-n="equipo:${e.id}">${icono(e.clase === "sensor" ? "sensor" : "equipo")} ${esc(e.nombre)}</button>` : '<span class="tenue">—</span>'}</td>
      <td>${c ? `${chipCal(c.estado_cal)}<div class="desc">${esc(c.sensor_tipo || "")} ${esc(c.sensor_serie || "")}</div>` : cal === null ? '<span class="tenue">Gestor CT sin respuesta</span>' : ""}</td></tr>`; }).join("")}
    </tbody></table>`;
  const barra = $("#tt-barra", cont), err = $("#tt-error", cont);
  const actualizar = () => { barra.classList.toggle("oculto", !elegidos.size); $("#tt-n", cont).textContent = `${elegidos.size} seleccionado${elegidos.size === 1 ? "" : "s"}`; err.classList.add("oculto"); };
  cont.querySelectorAll("input[data-tid]").forEach(c => c.onchange = () => { c.checked ? elegidos.add(c.dataset.tid) : elegidos.delete(c.dataset.tid); actualizar(); });
  $("#tt-todos", cont).onchange = ev => { cont.querySelectorAll("input[data-tid]").forEach(c => { c.checked = ev.target.checked; c.checked ? elegidos.add(c.dataset.tid) : elegidos.delete(c.dataset.tid); }); actualizar(); };
  cont.querySelectorAll("[data-ficha]").forEach(b => b.onclick = () => abrirFicha(b.dataset.ficha));
  cont.querySelectorAll("[data-n]").forEach(b => b.onclick = () => elegir(b.dataset.n));
  const mal = m => { err.textContent = m; err.classList.remove("oculto"); };
  const asignar = $("#tt-asignar", cont);
  if (asignar) asignar.onclick = async () => {
    const eq = $("#tt-eq", cont).value; if (!eq) return mal("Elija el equipo o sensor del que salen.");
    try { const r = await api(`/api/arquitectura/equipos/${eq}/tags`, { metodo: "PUT", cuerpo: { tids: [...elegidos] } }); avisar(`${fmt(r.asignados)} tag${r.asignados === 1 ? "" : "s"} asignado${r.asignados === 1 ? "" : "s"}.`); await recargarMapa(alCambiar); }
    catch (e) { mal(e.message); }
  };
  $("#tt-quitar", cont).onclick = async () => {
    let n = 0;
    for (const tid of elegidos) { try { await api("/api/arquitectura/tags/" + tid, { metodo: "DELETE" }); n++; } catch { } }
    avisar(n ? `Se quitó la asignación de ${fmt(n)} tag${n === 1 ? "" : "s"}.` : "Ninguno de esos tags tenía asignación."); await recargarMapa(alCambiar);
  };
}
async function recargarMapa(despues) {
  mapa = await api("/api/arquitectura");
  for (const k of Object.keys(idx)) idx[k] = {};
  mapa.idas.forEach(x => idx.idas[x.clave] = x); mapa.ioservers.forEach(x => idx.io[x.clave] = x);
  mapa.topics.forEach(x => idx.topic[x.clave] = x); mapa.equipos.forEach(x => idx.equipo[x.id] = x);
  pintarArbol(); despues?.();
}

/* Formulario de equipo o sensor: nuevo (con topic o padre) o edición (con su ubicación en el árbol). */
function formEquipo(cont, e) {
  const nuevo = e.id == null, clave = nuevo ? (e.topic ?? topicDe(idx.equipo[e.padre])) : topicDe(e);
  // Dónde puede colgar: el topic o cualquier equipo de su topic que no sea él mismo ni uno de los suyos.
  const descendiente = x => { let y = x, n = 0; while (y && n++ < 50) { if (y.id === e.id) return true; y = y.padre != null ? idx.equipo[y.padre] : null; } return false; };
  const padres = mapa.equipos.filter(x => x.clase === "equipo" && topicDe(x) === clave && (nuevo || !descendiente(x)))
    .map(x => ({ id: x.id, ruta: caminoEquipo(x).map(y => y.nombre).join(" › ") })).sort((a, b) => a.ruta.localeCompare(b.ruta));
  const actual = nuevo ? (e.padre != null ? "e" + e.padre : "t") : (e.padre != null ? "e" + e.padre : "t");
  const clase = e.clase || "equipo";
  cont.innerHTML = `<form class="form-eq" novalidate>
    <div class="segmentos" role="radiogroup" aria-label="Clase">${["equipo", "sensor"].map(c => `<button type="button" data-clase="${c}" class="${clase === c ? "activo" : ""}">${c === "equipo" ? "Equipo" : "Sensor"}</button>`).join("")}</div>
    <label>Tipo<input class="campo" name="tipo" list="tipos-eq" value="${esc(e.tipo || "")}" maxlength="60" placeholder="PLC, relé de protección, RTD…"></label>
    <datalist id="tipos-eq"></datalist>
    <label>Nombre<input class="campo" name="nombre" value="${esc(e.nombre || "")}" maxlength="120" placeholder="PLC unidad 1"></label>
    <label>Cuelga de<select class="campo" name="donde"><option value="t">Topic ${esc(idx.topic[clave]?.nombre || "")}</option>${padres.map(p => `<option value="e${p.id}">${esc(p.ruta)}</option>`).join("")}</select></label>
    <label>Marca<input class="campo" name="marca" value="${esc(e.marca || "")}" maxlength="80"></label>
    <label>Modelo<input class="campo" name="modelo" value="${esc(e.modelo || "")}" maxlength="80"></label>
    <label>Serie<input class="campo" name="serie" value="${esc(e.serie || "")}" maxlength="80"></label>
    <label>Dirección<input class="campo" name="direccion" value="${esc(e.direccion || "")}" maxlength="120" placeholder="IP, nodo o dirección de comunicación"></label>
    <label class="ancho">Ubicación<input class="campo" name="ubicacion" value="${esc(e.ubicacion || "")}" maxlength="200" placeholder="Casa de máquinas, tablero de la unidad 1…"></label>
    <label class="ancho">Notas<textarea class="campo" name="notas" maxlength="1000" rows="2">${esc(e.notas || "")}</textarea></label>
    <span class="error oculto"></span>
    <div class="botones ancho"><button class="boton primario" type="submit">${nuevo ? "Agregar" : "Guardar"}</button><button class="boton" type="button" data-cancelar>Cancelar</button></div></form>`;
  const f = $("form", cont), err = $(".error", cont);
  let claseSel = clase;
  const tipos = () => $("#tipos-eq", cont).innerHTML = TIPOS[claseSel].map(t => `<option value="${esc(t)}">`).join("");
  tipos(); f.donde.value = actual;
  cont.querySelectorAll("[data-clase]").forEach(b => b.onclick = () => { claseSel = b.dataset.clase; cont.querySelectorAll("[data-clase]").forEach(x => x.classList.toggle("activo", x === b)); tipos(); });
  f.querySelectorAll("input, textarea").forEach(x => x.oninput = () => err.classList.add("oculto"));
  $("[data-cancelar]", cont).onclick = () => cont.innerHTML = "";
  f.tipo.focus();
  f.onsubmit = async ev => {
    ev.preventDefault();
    const mal = m => { err.textContent = m; err.classList.remove("oculto"); };
    if (!f.tipo.value.trim()) return mal("Escriba el tipo.");
    if (!f.nombre.value.trim()) return mal("Escriba el nombre.");
    const d = f.donde.value;
    const cuerpo = { clase: claseSel, topic: d === "t" ? clave : null, padre: d === "t" ? null : +d.slice(1) };
    for (const k of ["tipo", "nombre", "marca", "modelo", "serie", "direccion", "ubicacion", "notas"]) cuerpo[k] = f[k].value.trim() || null;
    const b = $("button[type=submit]", f); b.disabled = true;
    try {
      if (nuevo) { const r = await api("/api/arquitectura/equipos", { metodo: "POST", cuerpo }); avisar(`${claseSel === "sensor" ? "Sensor" : "Equipo"} agregado.`); sel = "equipo:" + r.id; abrirTopic(clave); abiertos.add(d === "t" ? "topic:" + clave : "equipo:" + d.slice(1)); }
      else { await api("/api/arquitectura/equipos/" + e.id, { metodo: "PUT", cuerpo }); avisar("Cambios guardados."); }
      await cargar();
    } catch (er) { b.disabled = false; mal(er.message); }
  };
}
