// TRAZA · ficha del tag (panel lateral). La misma desde cualquier área: hallazgos, salud y excepción, configuración,
// clasificación (con corrección manual), origen del dato, historia, alertas, renombre y seguimiento.
// Al guardar algo avisa con el evento «traza-tag» para que la vista de atrás se actualice.
import { $, esc, fmt, fecha, hace, api, icono, GRAVEDAD, chipSalud, chipEstado, TIPO_ALERTA, CLASIF, avisar, listasClasificacion, cambiosHtml } from "./comun.js";

const TIPO = { 1: "Analógico", 2: "Discreto", 3: "Texto", 7: "Resumen analógico" };
const EXC = { plazo: h => `Otro plazo: ${h} h`, quieto: () => "Puede quedarse quieto (solo calidad)", ignorar: () => "No se revisa" };
let actual = null;

export async function abrirFicha(tid) {
  actual = tid;
  const f = $("#ficha");
  if (!f.classList.contains("abierta"))
    f.innerHTML = `<header><div class="tid">${esc(tid)}<button class="boton-icono" data-cerrar aria-label="Cerrar la ficha">${icono("cerrar")}</button></div><div class="cargando">Cargando la ficha…</div></header>`;
  f.classList.add("abierta"); f.setAttribute("aria-hidden", "false"); $("#velo").classList.add("abierto");
  f.querySelector("[data-cerrar]")?.addEventListener("click", cerrarFicha);
  try {
    const [t, hallazgos, origen] = await Promise.all([api("/api/catalogo/tags/" + encodeURIComponent(tid)),
      api("/api/situacion/tag/" + encodeURIComponent(tid)).catch(() => []), api("/api/situacion/origen/" + encodeURIComponent(tid)).catch(() => null)]);
    if (actual !== tid) return;
    pintar(f, t, hallazgos || [], origen);
  } catch (e) {
    f.innerHTML = `<header><div class="tid">${esc(tid)}<button class="boton-icono" data-cerrar aria-label="Cerrar la ficha">${icono("cerrar")}</button></div></header><div class="cuerpo"><div class="aviso">${esc(e.message)}</div></div>`;
    f.querySelector("[data-cerrar]").onclick = cerrarFicha;
  }
}
export function cerrarFicha() {
  actual = null;
  $("#ficha").classList.remove("abierta"); $("#ficha").setAttribute("aria-hidden", "true"); $("#velo").classList.remove("abierto");
}
const recargar = tid => { dispatchEvent(new CustomEvent("traza-tag", { detail: tid })); return abrirFicha(tid); };

function pintar(f, t, hallazgos, origen) {
  const versiones = [...(t.versiones || [])].sort((a, b) => new Date(b.desde) - new Date(a.desde));
  const v = versiones.find(x => !x.hasta) || versiones[0] || {};
  const at = v.atributos || {};
  const vigente = t.estado === "vigente";
  const rango = at.MinEU != null || at.MaxEU != null ? `${at.MinEU ?? "?"} a ${at.MaxEU ?? "?"} ${at.Unit && at.Unit !== "None" ? esc(at.Unit) : ""}` : null;
  const puedeSeguir = vigente && [1, 2, 7].includes(t.tag_type);
  f.innerHTML = `
    <header>
      <div class="tid">${esc(t.tid)} · ${esc(TIPO[t.tag_type] || "Tag")}<button class="boton-icono" data-cerrar aria-label="Cerrar la ficha">${icono("cerrar")}</button></div>
      <h2><span>${esc(t.nombre || "(sin nombre)")}</span><button class="boton-icono" id="copiar-nombre" title="Copiar el nombre" aria-label="Copiar el nombre">${icono("copiar")}</button></h2>
      <p>${esc(at.Description || "Sin descripción")}</p>
      <div class="chips">${chipEstado(t.estado)}${t.es_sistema ? '<span class="chip">Sys*</span>' : ""}
        ${t.central ? `<span class="chip">${esc(t.central)}</span>` : '<span class="chip">Sin central</span>'}
        ${t.unidad ? `<span class="chip">${esc(t.unidad)}</span>` : ""}${t.sistema ? `<span class="chip">${esc(t.sistema)}</span>` : ""}
        ${chipSalud(t.salud)}${t.en_seguimiento ? '<span class="chip nuevo">En seguimiento</span>' : ""}</div>
    </header>
    <div class="cuerpo">
      ${vigente && !t.es_sistema ? `<section><h3>Hallazgos abiertos <span class="chip">${hallazgos.length}</span></h3>
        ${hallazgos.length ? hallazgos.map(h => `<div class="hallazgo"><span class="punto p-${h.gravedad}"></span><div><b>${esc(h.titulo)}</b>
          <span class="chip g-${h.gravedad}" style="margin-left:6px">${GRAVEDAD[h.gravedad].nombre}</span>
          <small>${esc(h.detalle || h.explicacion)} · desde ${fecha(h.abierto, false)}</small></div></div>`).join("")
          : `<div class="suave fila-ic">${icono("ok")} Nada que corregir en este tag.</div>`}</section>` : ""}

      ${vigente && !t.es_sistema ? `<section><h3>Salud de los datos</h3><dl>
        <dt>Estado</dt><dd>${chipSalud(t.salud) || "Sin revisar"} ${t.salud_desde ? `<span class="tenue">desde ${fecha(t.salud_desde, false)}</span>` : ""}</dd>
        <dt>Último valor</dt><dd>${fecha(t.ultimo_valor)} <span class="tenue">${t.ultimo_valor ? hace(t.ultimo_valor) : ""}</span></dd>
        ${t.salud_texto ? `<dt>Calidad</dt><dd>${esc(t.salud_texto)}</dd>` : ""}
        ${t.salud_regla ? `<dt>Regla</dt><dd>${esc(t.salud_regla)}</dd>` : ""}
        <dt>Excepción</dt><dd>${t.excepcion ? `${esc(EXC[t.excepcion](t.excepcion_plazo))}<br><span class="tenue">${esc(t.excepcion_motivo || "")} · ${esc(t.excepcion_por || "")}, ${fecha(t.excepcion_fecha, false)}</span>` : '<span class="tenue">Ninguna</span>'}</dd>
        </dl>
        <details class="editar" ${t.excepcion ? "" : ""}><summary>${t.excepcion ? "Cambiar o quitar la excepción" : "Agregar una excepción de salud"}</summary>
          <div class="form">
            <select class="campo" id="e-modo">${[["plazo", "Otro plazo (horas)"], ["quieto", "Puede quedarse quieto (solo calidad)"], ["ignorar", "No revisar este tag"]]
              .map(([x, n]) => `<option value="${x}" ${(t.excepcion || "plazo") === x ? "selected" : ""}>${n}</option>`).join("")}</select>
            <input class="campo" id="e-plazo" type="number" min="1" step="1" placeholder="Horas" value="${esc(t.excepcion_plazo ?? "")}" style="width:90px">
            <input class="campo" id="e-motivo" placeholder="Motivo (obligatorio)" value="${esc(t.excepcion_motivo || "")}" style="flex:1 1 200px">
            <span class="error oculto" id="e-error"></span>
            <div class="botones"><button class="boton primario" id="e-guardar" type="button">Guardar</button>${t.excepcion ? '<button class="boton" id="e-quitar" type="button">Quitar la excepción</button>' : ""}</div>
            <small class="tenue">Se aplica en la próxima revisión de salud.</small></div></details></section>` : ""}

      <section><h3>Configuración en el Historian</h3><dl>
        ${rango ? `<dt>Rango</dt><dd>${rango}</dd>` : ""}
        ${at.Unit && !rango ? `<dt>Unidad</dt><dd>${esc(at.Unit)}</dd>` : ""}
        ${at.Message0 != null ? `<dt>Estados</dt><dd>0 = ${esc(at.Message0)} · 1 = ${esc(at.Message1)}</dd>` : ""}
        <dt>Ítem</dt><dd class="mono">${esc(at.ItemName || "—")}</dd>
        <dt>Almacenamiento</dt><dd>${at.StorageType === "2" ? "Por cambio (delta)" : at.StorageType === "1" ? `Cíclico cada ${esc(at.StorageRate)} ms` : esc(at.StorageType ?? "—")}</dd>
        <dt>Creado</dt><dd>${esc((at.DateCreated || "").replace("T", " ").slice(0, 16) || "—")} <span class="tenue">${esc(at.CreatedBy || "")}</span></dd>
        <dt>Alta en TRAZA</dt><dd>${fecha(t.alta)}${t.baja ? ` · baja ${fecha(t.baja)}` : ""}</dd>
        <dt>Claves</dt><dd class="mono tenue">wwTagKey ${esc(t.ww_tag_key ?? "—")} · ${esc(t.tag_id ?? "—")}</dd>
        <dt>Ficha del Taller</dt><dd>${t.ficha_coleccion ? `<span class="mono">${esc(t.ficha_coleccion)} / ${esc(t.ficha_id)}</span>` : '<span class="tenue">No tiene (tag solo del Historian)</span>'}</dd>
        ${t.nota ? `<dt>Nota</dt><dd>${esc(t.nota)}</dd>` : ""}
      </dl></section>

      <section><h3>Clasificación ${t.clasificacion ? `<span class="chip">${esc(CLASIF[t.clasificacion] || t.clasificacion)}</span>` : ""}</h3>
        <dl><dt>Central</dt><dd>${esc(t.central || "—")}</dd><dt>Unidad</dt><dd>${esc(t.unidad || "—")}</dd><dt>Sistema</dt><dd>${esc(t.sistema || "—")}</dd>
          ${t.equipo ? `<dt>Equipo</dt><dd>${esc(t.equipo)}</dd>` : ""}
          <dt>Origen</dt><dd class="suave">${esc(t.regla || "—")}${t.clasificacion_por ? ` · ${esc(t.clasificacion_por)}, ${fecha(t.clasificacion_fecha, false)}` : ""}</dd></dl>
        <details class="editar" id="c-det"><summary>Corregir la clasificación</summary><div class="form" id="c-form"><span class="tenue">Cargando las listas…</span></div></details>
      </section>

      <section><h3>Origen del dato</h3>
        <div class="camino"><div>HISTORIAN03</div>
          ${origen?.idas ? `<div>Nodo IDAS <b>${esc(origen.idas.equipo || origen.idas.nombre)}</b></div>` : ""}
          ${origen?.ioserver ? `<div>IOServer <b>${esc(origen.ioserver.aplicacion || origen.ioserver.nombre)}</b>${origen.ioserver.equipo ? ` <span class="tenue">en ${esc(origen.ioserver.equipo)}</span>` : ""}</div>` : ""}
          <div>Topic <b>${esc(origen?.topic || at.TopicKey || "?")}</b></div><div class="mono">${esc(at.ItemName || "—")}</div></div>
        <div class="proximo" style="margin-top:10px">El camino hasta el equipo y el sensor, y la calibración del sensor, llegan con Arquitectura (etapa T3).</div></section>

      <section><h3>Historia <span class="chip">${fmt(versiones.length)} versiones</span></h3>
        ${versiones.map(x => `<details class="version"><summary>${fecha(x.desde, false)} → ${x.hasta ? fecha(x.hasta, false) : "<b>vigente</b>"}
            <span class="chip">${x.origen === "taghistory" ? "historia del Historian" : "revisión diaria"}</span>${x.nombre !== t.nombre ? ` <span class="mono">${esc(x.nombre)}</span>` : ""}
            ${x.cambios ? `<span class="chip nuevo">${x.cambios.length} cambio${x.cambios.length === 1 ? "" : "s"}</span>` : ""}</summary>
          ${x.cambios ? `<div class="cambios">${cambiosHtml(x.cambios)}</div>` : ""}
          <table class="atributos">${Object.entries(x.atributos || {}).map(([k, val]) => `<tr><td class="mono tenue">${esc(k)}</td><td class="mono">${esc(val ?? "")}</td></tr>`).join("")}</table></details>`).join("")
          || '<span class="tenue">Sin versiones.</span>'}</section>

      ${(t.alertas || []).length ? `<section><h3>Alertas de este tag</h3>${t.alertas.map(a => `<div class="fila-alerta"><span class="tenue">${fecha(a.creada, false)}</span>
          <span class="chip">${esc(TIPO_ALERTA[a.tipo] || a.tipo)}</span> ${esc(a.titulo)} ${a.estado === "pendiente" ? '<span class="chip g-alta">pendiente</span>' : '<span class="chip bien">revisada</span>'}</div>`).join("")}</section>` : ""}

      ${vigente && !t.ficha_coleccion ? `<section><h3>Renombre</h3>
        <details class="editar"><summary>Confirmar que este tag es el mismo que uno dado de baja</summary>
          <div class="form"><input class="campo" id="f-baja" placeholder="TG- del tag de baja" style="width:160px" spellcheck="false">
            <input class="campo" id="f-com" placeholder="Comentario (obligatorio)" style="flex:1 1 200px"><span class="error oculto" id="f-error"></span>
            <div class="botones"><button class="boton" id="f-confirmar" type="button">Confirmar el renombre</button></div>
            <small class="tenue">Este tag toma el TG- del tag de baja; su TG- actual queda como fusionado y no se reutiliza.</small></div></details></section>` : ""}
    </div>
    <div class="acciones">
      ${t.nombre ? `<a class="boton primario" href="#/graficas?tids=${encodeURIComponent(t.tid)}" data-salir>${icono("graficas")} Graficar</a>` : ""}
      ${puedeSeguir ? `<button class="boton" id="seguir" type="button">${t.en_seguimiento ? "Quitar de seguimiento" : "Agregar a seguimiento"}</button>` : ""}
      <a class="boton" href="#/tags?q=${encodeURIComponent(t.nombre || t.tid)}" data-salir>${icono("tags")} Ver en Tags</a>
    </div>`;

  f.querySelector("[data-cerrar]").onclick = cerrarFicha;
  f.querySelectorAll("[data-salir]").forEach(a => a.addEventListener("click", cerrarFicha));
  $("#copiar-nombre", f).onclick = () => { navigator.clipboard?.writeText(t.nombre); avisar("Nombre copiado."); };

  // Excepción de salud
  const eg = $("#e-guardar", f);
  if (eg) {
    const modo = $("#e-modo", f), plazo = $("#e-plazo", f), err = $("#e-error", f);
    const ver = () => { plazo.classList.toggle("oculto", modo.value !== "plazo"); };
    modo.onchange = ver; ver();
    const mal = m => { err.textContent = m; err.classList.remove("oculto"); };
    [plazo, $("#e-motivo", f)].forEach(x => x.oninput = () => err.classList.add("oculto"));
    eg.onclick = async () => {
      const motivo = $("#e-motivo", f).value.trim(), horas = Number(plazo.value);
      if (modo.value === "plazo" && !(Number.isInteger(horas) && horas >= 1)) return mal("Escriba el plazo en horas (un número entero, 1 o más).");
      if (motivo.length < 3) return mal("Escriba el motivo: es obligatorio.");
      eg.disabled = true;
      try { await api(`/api/catalogo/tags/${t.tid}/excepcion`, { metodo: "PUT", cuerpo: { modo: modo.value, plazoHoras: modo.value === "plazo" ? horas : null, motivo } });
        avisar("Excepción guardada. Se aplica en la próxima revisión de salud."); recargar(t.tid); }
      catch (e) { eg.disabled = false; mal(e.message); }
    };
    const eq = $("#e-quitar", f);
    if (eq) eq.onclick = async () => {
      eq.disabled = true;
      try { await api(`/api/catalogo/tags/${t.tid}/excepcion`, { metodo: "DELETE" }); avisar("Excepción quitada."); recargar(t.tid); }
      catch (e) { eq.disabled = false; mal(e.message); }
    };
  }

  // Corrección de la clasificación: las listas se cargan al abrir el formulario.
  $("#c-det", f).addEventListener("toggle", async ev => {
    if (!ev.target.open || ev.target.dataset.listo) return;
    ev.target.dataset.listo = "1";
    const form = $("#c-form", f);
    try {
      const l = await listasClasificacion();
      const sel = (campo, valor) => `<select class="campo" id="c-${campo.toLowerCase()}" aria-label="${campo}"><option value="">${campo === "CENTRAL" ? "Central" : campo === "UNIDAD" ? "Unidad" : "Sistema"} —</option>
        ${(l[campo] || []).map(x => `<option value="${esc(x.codigo)}" ${x.codigo === valor ? "selected" : ""}>${esc(x.codigo)}${x.descripcion ? " · " + esc(x.descripcion) : ""}</option>`).join("")}</select>`;
      form.innerHTML = `${sel("CENTRAL", t.central)}${sel("UNIDAD", t.unidad)}${sel("SISTEMA", t.sistema)}
        <input class="campo" id="c-equipo" placeholder="Equipo (opcional)" value="${esc(t.equipo || "")}" style="width:150px"><span class="error oculto" id="c-error"></span>
        <div class="botones"><button class="boton primario" id="c-guardar" type="button">Guardar la corrección</button>
        ${t.clasificacion === "manual" ? '<button class="boton" id="c-quitar" type="button">Quitar la corrección</button>' : ""}</div>
        <small class="tenue">La corrección manual manda sobre la ficha y la deducción automática; las revisiones siguientes la respetan.</small>`;
      const err = $("#c-error", f), mal = m => { err.textContent = m; err.classList.remove("oculto"); };
      $("#c-guardar", f).onclick = async () => {
        const val = id => $(id, f).value || null;
        if (!val("#c-central")) return mal("Elija al menos la central.");
        try { await api(`/api/catalogo/tags/${t.tid}/clasificacion`, { metodo: "PUT", cuerpo: { central: val("#c-central"), unidad: val("#c-unidad"), sistema: val("#c-sistema"), equipo: val("#c-equipo") } });
          avisar("Corrección guardada."); recargar(t.tid); }
        catch (e) { mal(e.message); }
      };
      const q = $("#c-quitar", f);
      if (q) q.onclick = async () => {
        try { await api(`/api/catalogo/tags/${t.tid}/clasificacion`, { metodo: "DELETE" }); avisar("Corrección quitada: la próxima revisión lo vuelve a clasificar."); recargar(t.tid); }
        catch (e) { mal(e.message); }
      };
    } catch (e) { form.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
  });

  // Renombre
  const fc = $("#f-confirmar", f);
  if (fc) fc.onclick = async () => {
    const baja = $("#f-baja", f).value.trim().toUpperCase(), com = $("#f-com", f).value.trim(), err = $("#f-error", f);
    const mal = m => { err.textContent = m; err.classList.remove("oculto"); };
    if (!/^TG-\d{6}$/.test(baja)) return mal("Escriba el TG- del tag de baja, por ejemplo TG-000123.");
    if (com.length < 3) return mal("Escriba un comentario: es obligatorio.");
    fc.disabled = true;
    try { await api("/api/catalogo/fusionar", { metodo: "POST", cuerpo: { baja, alta: t.tid, comentario: com } }); avisar("Renombre confirmado."); recargar(baja); }
    catch (e) { fc.disabled = false; mal(e.message); }
  };

  // Seguimiento
  const sg = $("#seguir", f);
  if (sg) sg.onclick = async () => {
    sg.disabled = true;
    try {
      await api("/api/seguimiento/" + t.tid, t.en_seguimiento ? { metodo: "DELETE" } : { metodo: "PUT", cuerpo: {} });
      avisar(t.en_seguimiento ? "Quitado de seguimiento. Lo ya copiado se conserva hasta cumplir el año." : "Agregado a seguimiento: sus últimos 7 días se copian con la próxima copia.");
      recargar(t.tid);
    } catch (e) { sg.disabled = false; avisar(e.message, "error"); }
  };
}

$("#velo").addEventListener("click", cerrarFicha);
