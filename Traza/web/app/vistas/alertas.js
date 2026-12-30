// TRAZA · vista Cambios y alertas (T2): altas, bajas, renombres, cambios de configuración y de adquisición, y salud de los datos.
// Las pendientes se marcan como revisadas, varias a la vez, con un comentario obligatorio. Cada tag del detalle abre su ficha.
import { $, esc, fmt, fecha, api, icono, chipSalud, TIPO_ALERTA, avisar, cambiosHtml, actualizarCuentas } from "../comun.js";
import { abrirFicha } from "../ficha.js";

const COLOR = { alta: "bien", baja: "g-critica", renombre: "g-taller", posible_renombre: "g-taller", configuracion: "g-media", adquisicion: "g-media", salud: "g-alta" };
let raiz, estado, tipo, q, corrida, alertas = [], abiertas = new Set(), sel = new Set(), tempo;   // corrida: lecturas de HISTORIAN03 (enlace del modal de novedades)

export default {
  async entrar(cont, params) {
    raiz = cont; corrida = (params.get("corrida") || "").replace(/[^0-9,]/g, ""); estado = params.get("estado") || (corrida ? "todas" : "pendiente"); tipo = params.get("tipo") || ""; q = params.get("q") || "";
    abiertas = new Set(); sel = new Set();
    raiz.innerHTML = `
      <div class="tarjeta">
        ${corrida ? `<div class="aviso-filtro">Solo las alertas de ${corrida.includes(",") ? "las lecturas" : "la lectura"} de HISTORIAN03 del aviso de novedades. <button type="button" class="enlace" id="a-sin-corrida">Ver todas las alertas</button></div>` : ""}
        <div class="filtros">
          <div class="segmentos" id="a-estado" role="group" aria-label="Estado">${[["pendiente", "Pendientes"], ["revisada", "Revisadas"], ["todas", "Todas"]]
            .map(([v, n]) => `<button type="button" data-v="${v}">${n}</button>`).join("")}</div>
          <input class="campo" id="a-q" type="search" placeholder="Filtrar por título, topic o tag…" value="${esc(q)}">
          <span class="suave" id="a-cuenta"></span>
        </div>
        <div class="filtros" id="a-tipos"></div>
        <div class="barra-sel oculto" id="a-sel">
          <b id="a-nsel"></b>
          <input class="campo" id="a-com" placeholder="Comentario de la revisión (obligatorio)" style="flex:1 1 280px">
          <button class="boton primario" id="a-marcar" type="button">${icono("ok")} Marcar como revisadas</button>
          <button class="boton" id="a-nada" type="button">Quitar la selección</button>
          <span class="error oculto" id="a-error"></span>
        </div>
        <div id="a-lista"><div class="cargando">Cargando alertas…</div></div>
      </div>`;
    raiz.querySelectorAll("#a-estado button").forEach(b => b.onclick = () => { estado = b.dataset.v; sel.clear(); cargar(); });
    $("#a-q", raiz).oninput = e => { clearTimeout(tempo); tempo = setTimeout(() => { q = e.target.value.trim(); guardar(); pintar(); }, 200); };
    $("#a-nada", raiz).onclick = () => { sel.clear(); pintar(); };
    $("#a-com", raiz).oninput = () => $("#a-error", raiz).classList.add("oculto");
    $("#a-marcar", raiz).onclick = marcar;
    $("#a-sin-corrida", raiz)?.addEventListener("click", () => { corrida = ""; estado = "pendiente"; raiz.querySelector(".aviso-filtro")?.remove(); cargar(); });
    await cargar();
  },
  salir() { clearTimeout(tempo); },
};

function guardar() {
  const p = new URLSearchParams();
  if (corrida) p.set("corrida", corrida); if (estado !== (corrida ? "todas" : "pendiente")) p.set("estado", estado); if (tipo) p.set("tipo", tipo); if (q) p.set("q", q);
  history.replaceState(null, "", "#/alertas" + (p.toString() ? "?" + p : ""));
}

async function cargar() {
  guardar();
  raiz.querySelectorAll("#a-estado button").forEach(b => b.classList.toggle("activo", b.dataset.v === estado));
  try {
    alertas = await api(`/api/catalogo/alertas?estado=${estado}&limite=${estado === "pendiente" || corrida ? 1000 : 500}${corrida ? "&corrida=" + corrida : ""}`);
    if (estado === "pendiente" && !corrida) actualizarCuentas({ ordenar: { alertasPendientes: alertas.length } });
    pintar();
  } catch (e) { $("#a-lista", raiz).innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}

const textoBusqueda = a => (a.titulo + " " + (a.grupo || "") + " " + ((a.detalle?.items) || []).map(i => `${i.nombre || ""} ${i.tid || ""} ${i.antes || ""}`).join(" ")).toLowerCase();

function pintar() {
  const cuenta = {}; for (const a of alertas) cuenta[a.tipo] = (cuenta[a.tipo] || 0) + 1;
  $("#a-tipos", raiz).innerHTML = Object.keys(cuenta).length > 1 || tipo
    ? `<button type="button" class="pildora ${tipo ? "" : "activa"}" data-t="">Todos los tipos <b>${fmt(alertas.length)}</b></button>` +
      Object.entries(cuenta).sort((a, b) => b[1] - a[1]).map(([t, n]) => `<button type="button" class="pildora ${tipo === t ? "activa" : ""}" data-t="${t}">${esc(TIPO_ALERTA[t] || t)} <b>${fmt(n)}</b></button>`).join("")
    : "";
  raiz.querySelectorAll("#a-tipos .pildora").forEach(b => b.onclick = () => { tipo = b.dataset.t; guardar(); pintar(); });

  const ql = q.toLowerCase();
  const lista = alertas.filter(a => (!tipo || a.tipo === tipo) && (!ql || textoBusqueda(a).includes(ql)));
  $("#a-cuenta", raiz).textContent = `${fmt(lista.length)} alerta${lista.length === 1 ? "" : "s"}`;
  const pendientes = lista.filter(a => a.estado === "pendiente");
  for (const id of [...sel]) if (!pendientes.some(a => a.id === id)) sel.delete(id);
  $("#a-sel", raiz).classList.toggle("oculto", !sel.size);
  $("#a-nsel", raiz).textContent = `${sel.size} seleccionada${sel.size === 1 ? "" : "s"}`;

  const cont = $("#a-lista", raiz);
  if (!lista.length) { cont.innerHTML = `<div class="vacio">${icono("ok")}<br>${estado === "pendiente" ? "No hay alertas pendientes con estos filtros." : "No hay alertas con estos filtros."}</div>`; return; }
  cont.innerHTML = `${pendientes.length ? `<label class="todas suave"><input type="checkbox" id="a-todas" ${pendientes.every(a => sel.has(a.id)) ? "checked" : ""}> Seleccionar las ${fmt(pendientes.length)} pendientes de la lista</label>` : ""}
    <div class="alertas">${lista.map(a => `
      <div class="alerta ${abiertas.has(a.id) ? "abierta" : ""}" data-id="${a.id}">
        <div class="cab">
          ${a.estado === "pendiente" ? `<input type="checkbox" data-sel="${a.id}" ${sel.has(a.id) ? "checked" : ""} aria-label="Seleccionar la alerta">` : '<span style="width:16px"></span>'}
          <span class="chip ${COLOR[a.tipo] || ""}">${esc(TIPO_ALERTA[a.tipo] || a.tipo)}</span>
          <button type="button" class="titulo" data-abrir="${a.id}">${esc(a.titulo)}</button>
          <span class="tenue">${fmt(a.cantidad)} tag${a.cantidad === 1 ? "" : "s"}</span>
          ${a.normalizada && a.estado === "pendiente" ? '<span class="chip bien" title="Todos sus tags se recuperaron solos">normalizada</span>' : ""}
          ${a.estado === "revisada" ? '<span class="chip">revisada</span>' : ""}
          <span class="tenue fecha">${fecha(a.creada)}</span>
        </div>
        ${abiertas.has(a.id) ? `<div class="det">${detalle(a)}</div>` : ""}
      </div>`).join("")}</div>`;
  cont.querySelectorAll("[data-abrir]").forEach(b => b.onclick = () => { const id = +b.dataset.abrir; abiertas.has(id) ? abiertas.delete(id) : abiertas.add(id); pintar(); });
  cont.querySelectorAll("[data-sel]").forEach(c => c.onchange = () => { c.checked ? sel.add(+c.dataset.sel) : sel.delete(+c.dataset.sel); pintar(); });
  cont.querySelectorAll("[data-tid]").forEach(b => b.onclick = () => abrirFicha(b.dataset.tid));
  const todas = $("#a-todas", cont);
  if (todas) todas.onchange = () => { pendientes.forEach(a => todas.checked ? sel.add(a.id) : sel.delete(a.id)); pintar(); };
}

const enlace = (tid, texto) => tid ? `<button type="button" class="enlace mono" data-tid="${esc(tid)}">${esc(texto || tid)}</button>` : `<span class="mono">${esc(texto || "")}</span>`;
function detalle(a) {
  const items = a.detalle?.items || [];
  const filas = items.slice(0, 400).map(it => {
    if (a.tipo === "posible_renombre")
      return `<div class="item"><div>Dirección <span class="mono">${esc(it.direccion || "")}</span></div>
        <div>Desaparecen: ${(it.desaparecen || []).map(x => enlace(x.tid, x.nombre)).join(", ") || "—"}</div>
        <div>Aparecen: ${(it.aparecen || []).map(x => enlace(x.tid, x.nombre)).join(", ") || "—"}</div>
        <div class="tenue">Para confirmar un par, abra el tag nuevo y use «Confirmar que este tag es el mismo que uno dado de baja».</div></div>`;
    return `<div class="item">${enlace(it.tid, it.nombre)}
      ${it.antes ? ` <span class="tenue">antes <span class="mono">${esc(it.antes)}</span>${it.como ? ", por " + esc(it.como) : ""}</span>` : ""}
      ${it.descripcion ? ` <span class="suave">· ${esc(it.descripcion)}</span>` : ""}
      ${it.nota ? ` <span class="suave">· ${esc(it.nota)}</span>` : ""}
      ${it.problema ? " " + chipSalud(it.problema) : ""}${it.texto ? ` <span class="tenue">· ${esc(it.texto)}</span>` : ""}
      ${it.ultimo ? ` <span class="tenue">· último valor ${fecha(it.ultimo)}</span>` : ""}
      ${it.normalizado ? ` <span class="chip bien">normalizado ${fecha(it.normalizado, false)}</span>` : ""}
      ${it.cambios ? `<div class="cambios">${cambiosHtml(it.cambios)}</div>` : ""}</div>`;
  }).join("");
  return `${a.grupo ? `<div class="tenue" style="margin-bottom:6px">${esc(a.grupo)}</div>` : ""}${filas || '<span class="tenue">Sin detalle.</span>'}
    ${items.length > 400 ? `<div class="tenue">… y ${fmt(items.length - 400)} más</div>` : ""}
    ${a.estado === "revisada" ? `<div class="revisada">${icono("ok")} Revisada por ${esc(a.revisada_por || "")} el ${fecha(a.revisada_en)}: ${esc(a.comentario || "")}</div>` : ""}`;
}

async function marcar() {
  const com = $("#a-com", raiz).value.trim(), err = $("#a-error", raiz);
  if (com.length < 3) { err.textContent = "Escriba un comentario: es obligatorio."; err.classList.remove("oculto"); return; }
  const b = $("#a-marcar", raiz); b.disabled = true;
  try {
    const r = await api("/api/catalogo/alertas/revisar", { metodo: "POST", cuerpo: { ids: [...sel], comentario: com } });
    avisar(`${fmt(r.revisadas)} alerta${r.revisadas === 1 ? "" : "s"} marcada${r.revisadas === 1 ? "" : "s"} como revisada${r.revisadas === 1 ? "" : "s"}.`);
    sel.clear(); $("#a-com", raiz).value = ""; await cargar();
  } catch (e) { err.textContent = e.message; err.classList.remove("oculto"); }
  finally { b.disabled = false; }
}
