// TRAZA · Calendario de rondas (fase 1b, 06-12-2026). Una ronda es un paro de unidad: ese día se sacan todos los sensores y se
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

export default {
  async entrar(cont, params) {
    raiz = cont; anio = +params.get("anio") || new Date().getFullYear(); central = params.get("central") || "";
    raiz.innerHTML = `
      <div class="tarjeta" style="margin-bottom:16px">
        <div class="filtros">
          <button class="boton-icono borde" id="r-ant" type="button" aria-label="Año anterior">‹</button>
          <b id="r-anio" style="font-size:16px;min-width:48px;text-align:center"></b>
          <button class="boton-icono borde" id="r-sig" type="button" aria-label="Año siguiente">›</button>
          <select class="campo" id="r-central" style="flex:0 1 200px" aria-label="Central"><option value="">Todas las centrales</option></select>
          <span class="suave" id="r-cuenta"></span>
          <span style="margin-left:auto"></span>
          <button class="boton primario oculto" id="r-nueva" type="button">${icono("mas")} Nueva ronda</button>
        </div>
        <div class="kpis compactos" id="r-kpis"></div>
        <div id="r-linea"><div class="cargando">Cargando el calendario…</div></div>
      </div>
      <div class="tarjeta"><h2>Rondas del año <span class="tenue" style="font-weight:400">· avance por magnitud (sensores probados / sensores de la ronda)</span></h2><div id="r-lista"></div></div>`;
    $("#r-ant", raiz).onclick = () => { anio--; cargar(); };
    $("#r-sig", raiz).onclick = () => { anio++; cargar(); };
    $("#r-central", raiz).onchange = e => { central = e.target.value; guardar(); pintar(); };
    $("#r-nueva", raiz).onclick = () => formulario(null);
    await cargar();
  },
  cambiarParams(params) { const a = +params.get("anio") || anio, c = params.get("central") ?? central; if (a !== anio || c !== central) { anio = a; central = c; cargar(); } },
};

function guardar() {
  const p = new URLSearchParams(); if (anio !== new Date().getFullYear()) p.set("anio", anio); if (central) p.set("central", central);
  history.replaceState(null, "", "#/rondas" + (p.toString() ? "?" + p : ""));
}

async function cargar() {
  guardar(); $("#r-anio", raiz).textContent = anio;
  try { datos = await api(`/api/rondas?anio=${anio}`); pintar(); }
  catch (e) { $("#r-linea", raiz).innerHTML = `<div class="aviso">${esc(e.message)}</div>`; $("#r-lista", raiz).innerHTML = ""; }
}

function pintar() {
  const sel = $("#r-central", raiz);
  sel.innerHTML = `<option value="">Todas las centrales</option>` + datos.centrales.map(c => `<option ${c === central ? "selected" : ""}>${esc(c)}</option>`).join("");
  $("#r-nueva", raiz).classList.toggle("oculto", !datos.puede_editar);
  const ini = `${anio}-01-01`, fin = `${anio}-12-31`;
  const lista = datos.rondas.filter(r => (!central || r.central === central) && r.fin >= ini && r.inicio <= fin).sort((a, b) => a.inicio.localeCompare(b.inicio) || a.central.localeCompare(b.central));
  const n = e => lista.filter(r => r.estado === e).length;
  $("#r-cuenta", raiz).textContent = `${fmt(lista.length)} ronda${lista.length === 1 ? "" : "s"} en ${anio}`;
  $("#r-kpis", raiz).innerHTML = [["en_curso", "En curso", "var(--acento)"], ["atrasada", "Atrasadas (sin cerrar)", "var(--alta)"], ["programada", "Programadas", "var(--baja)"], ["cerrada", "Cerradas", "var(--bien)"]]
    .map(([e, t, k]) => `<div class="kpi" style="--k:${k}"><div class="et">${t}</div><div class="n">${fmt(n(e))}</div></div>`).join("");

  // Línea de tiempo del año: una fila por central, cada ronda es una barra en sus fechas.
  const dias = (Date.UTC(anio + 1, 0, 1) - Date.UTC(anio, 0, 1)) / 864e5;
  const doy = iso => { const [y, m, d] = iso.split("-").map(Number); return Math.min(Math.max((Date.UTC(y, m - 1, d) - Date.UTC(anio, 0, 1)) / 864e5, 0), dias); };
  const centrales = [...new Set([...(central ? [central] : datos.centrales), ...lista.map(r => r.central)])].sort();
  const hoy = new Date(), hoyIso = `${hoy.getFullYear()}-${String(hoy.getMonth() + 1).padStart(2, "0")}-${String(hoy.getDate()).padStart(2, "0")}`;
  const marcaHoy = hoy.getFullYear() === anio ? `<span class="hoy-r" style="left:${(doy(hoyIso) + .5) / dias * 100}%" title="Hoy"></span>` : "";
  $("#r-linea", raiz).innerHTML = !centrales.length ? '<div class="vacio">No hay centrales en el catálogo.</div>' : `
    <div class="linea-r">
      <div class="fila-r cab"><div class="nom-r"></div><div class="pista-r">${MESES.map((m, i) => `<span class="mes-r" style="left:${doy(`${anio}-${String(i + 1).padStart(2, "0")}-01`) / dias * 100}%">${m}</span>`).join("")}</div></div>
      ${centrales.map(c => `<div class="fila-r"><div class="nom-r">${esc(c)}</div><div class="pista-r">${MESES.map((_, i) => `<span class="div-r" style="left:${doy(`${anio}-${String(i + 1).padStart(2, "0")}-01`) / dias * 100}%"></span>`).join("")}${marcaHoy}
        ${lista.filter(r => r.central === c).map(r => { const a = doy(r.inicio < ini ? ini : r.inicio), b = doy(r.fin > fin ? fin : r.fin) + 1;
          return `<button type="button" class="barra-ronda e-${r.estado}" data-id="${r.id}" style="left:${a / dias * 100}%;width:calc(${(b - a) / dias * 100}% + 2px)" title="${esc(nombreRonda(r))} · ${dia(r.inicio)} – ${dia(r.fin)} · ${esc((ESTADO[r.estado] || [r.estado])[0])}"></button>`; }).join("")}
      </div></div>`).join("")}
    </div>
    <div class="leyenda-r tenue">${Object.entries(ESTADO).map(([e, [t]]) => `<span><i class="barra-ronda e-${e}"></i>${t}</span>`).join("")}<span>Haga clic en una barra para ver la ronda.</span></div>`;
  raiz.querySelectorAll(".linea-r [data-id]").forEach(b => b.onclick = () => detalle(+b.dataset.id));

  $("#r-lista", raiz).innerHTML = !lista.length ? `<div class="vacio">No hay rondas en ${anio}${central ? " para " + esc(central) : ""}.${datos.puede_editar ? " Use «Nueva ronda» para programar un paro." : ""}</div>` : `
    <table class="tabla"><thead><tr><th>Ronda</th><th style="width:210px">Fechas</th><th style="width:110px">Estado</th><th style="width:210px">Temperatura</th><th style="width:210px">Presión</th><th>Técnicos</th></tr></thead><tbody>
    ${lista.map(r => `<tr class="fila" data-id="${r.id}"><td><b>${esc(nombreRonda(r))}</b>${r.tipo === "puntual" ? ` <span class="chip g-taller">puntual · ${r.tags.length} tags</span>` : ""}</td>
      <td>${dia(r.inicio)} – ${dia(r.fin)}</td><td>${chipEstado(r)}</td><td>${avanceHtml(r.avance?.ct)}</td><td>${avanceHtml(r.avance?.cp)}</td>
      <td class="suave">${esc(r.tecnicos.join(", ") || "Todos")}</td></tr>`).join("")}</tbody></table>`;
  raiz.querySelectorAll("#r-lista [data-id]").forEach(f => f.onclick = () => detalle(+f.dataset.id));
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

async function detalle(id) {
  const r = datos.rondas.find(x => x.id === id); if (!r) return;
  const { cuerpo, cerrar } = ventana("Ronda " + nombreRonda(r));
  // Abre la ronda dentro del área del módulo (marco del portal): no se sale de TRAZA.
  const enlace = (area, txt) => `<a class="enlace-h3" style="margin-left:8px" href="#/${area}?ruta=ronda/${r.id}" data-ir>${txt} ${icono("derecha")}</a>`;
  cuerpo.innerHTML = `
    <div class="cab-prueba"><div><div style="font-size:15px;font-weight:600">${esc(nombreRonda(r))}</div>
      <div class="tenue">${dia(r.inicio)} – ${dia(r.fin)} · ${r.tipo === "puntual" ? `puntual (${r.tags.length} tags)` : "completa"} · ${r.unidad_gen ? "unidades " + esc(unidadesTxt(r.unidad_gen)) : "toda la central"}</div></div>
      <div class="chips">${chipEstado(r)}</div></div>
    <table class="tabla" style="margin:14px 0"><tbody>
      <tr><td style="width:150px" class="suave">Temperatura</td><td>${avanceHtml(r.avance?.ct, enlace("calibraciones", "Ver en Verificaciones de temperatura"))}</td></tr>
      <tr><td class="suave">Presión</td><td>${avanceHtml(r.avance?.cp, enlace("presion", "Ver en Verificaciones de presión"))}</td></tr>
      <tr><td class="suave">Técnicos</td><td>${esc(r.tecnicos.join(", ") || "Todos los técnicos")}</td></tr>
      ${r.notas ? `<tr><td class="suave">Notas</td><td>${esc(r.notas)}</td></tr>` : ""}
      ${r.tipo === "puntual" ? `<tr><td class="suave">Tags</td><td class="mono" style="font-size:12px">${esc(r.tags.join(", "))}</td></tr>` : ""}
      <tr><td class="suave">Registro</td><td class="tenue">Creada ${fecha(r.creado)} por ${esc(r.creado_por || "—")}${r.modificado && r.modificado !== r.creado ? ` · cambiada ${fecha(r.modificado)} por ${esc(r.modificado_por || "—")}` : ""}${r.cerrada_en ? ` · cerrada ${fecha(r.cerrada_en)} por ${esc(r.cerrada_por || "—")}` : ""}</td></tr>
    </tbody></table>
    <div id="r-cambios" class="tenue"></div>
    ${datos.puede_editar ? `<div class="form-eq" style="border-color:var(--linea)"><div class="botones ancho">
      <button class="boton primario" type="button" id="r-editar">Editar</button>
      ${r.cerrada ? '<button class="boton" type="button" id="r-reabrir">Reabrir</button>' : '<button class="boton" type="button" id="r-cerrar">Cerrar la ronda</button>'}
      <button class="boton" type="button" id="r-borrar" style="margin-left:auto">${icono("borrar")} Eliminar</button></div><span class="error oculto" id="r-err"></span></div>` : ""}`;
  cuerpo.querySelectorAll("[data-ir]").forEach(a => a.addEventListener("click", cerrar));
  api(`/api/rondas/${id}/cambios`).then(cs => {
    const el = $("#r-cambios", cuerpo); if (!el || !cs?.length) return;
    el.innerHTML = `<details><summary>Historial (${cs.length})</summary>${cs.map(c => `<div>${fecha(c.cuando)} · ${esc(c.cuenta)} · <b>${esc(c.accion)}</b> · ${esc(c.detalle || "")}</div>`).join("")}</details>`;
  }).catch(() => { });
  if (!datos.puede_editar) return;
  const err = t => { const e = $("#r-err", cuerpo); e.textContent = t; e.classList.remove("oculto"); };
  $("#r-editar", cuerpo).onclick = () => { cerrar(); formulario(r); };
  const cambiarCierre = async cerrada => {
    try { await api(`/api/rondas/${id}`, { metodo: "PUT", cuerpo: { ...pedido(r), cerrada } }); avisar(cerrada ? "Ronda cerrada." : "Ronda reabierta."); cerrar(); cargar(); }
    catch (e) { err(e.message); }
  };
  $("#r-cerrar", cuerpo)?.addEventListener("click", () => cambiarCierre(true));
  $("#r-reabrir", cuerpo)?.addEventListener("click", () => cambiarCierre(false));
  $("#r-borrar", cuerpo).onclick = async () => {
    if (!confirm(`¿Eliminar la ronda ${nombreRonda(r)}? Solo se puede si no tiene pruebas de temperatura ni de presión.`)) return;
    try { await api(`/api/rondas/${id}`, { metodo: "DELETE" }); avisar("Ronda eliminada."); cerrar(); cargar(); }
    catch (e) { err(e.message); }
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
    <label class="ancho" style="display:flex;gap:8px;align-items:center"><input type="checkbox" name="cerrada" ${r.cerrada ? "checked" : ""}> Ronda cerrada (terminada)</label>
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
      inicio: fd.get("inicio"), fin: fd.get("fin"), tipo, tecnicos: fd.getAll("tec"), notas: String(fd.get("notas") || ""), cerrada: fd.get("cerrada") === "on",
      tags: tipo === "puntual" ? String(fd.get("tags") || "").split(/[\s,;]+/).map(x => x.trim().toUpperCase()).filter(Boolean) : [],
    };
    boton.disabled = true;
    try {
      const g = await api(nueva ? "/api/rondas" : `/api/rondas/${r.id}`, { metodo: nueva ? "POST" : "PUT", cuerpo: cuerpoPedido });
      avisar(nueva ? `Ronda ${g.nombre} creada.` : "Ronda guardada."); cerrar();
      if (g.inicio.slice(0, 4) !== String(anio)) anio = +g.inicio.slice(0, 4);
      cargar();
    } catch (x) { e.textContent = x.message; e.classList.remove("oculto"); }
    finally { boton.disabled = false; }
  };
}
