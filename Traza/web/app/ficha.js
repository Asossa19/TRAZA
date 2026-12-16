// TRAZA · ficha del tag (panel lateral). La misma desde cualquier área: hallazgos, salud y excepción, configuración,
// clasificación (con corrección manual), origen del dato, historia, alertas, renombre y seguimiento.
// Al guardar algo avisa con el evento «traza-tag» para que la vista de atrás se actualice.
import { $, esc, fmt, fecha, hace, api, icono, GRAVEDAD, chipSalud, chipEstado, chipCal, TIPO_ALERTA, CLASIF, avisar, listasClasificacion, cambiosHtml, cargarEcharts } from "./comun.js";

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
      api("/api/situacion/tag/" + encodeURIComponent(tid)).catch(() => []), api("/api/arquitectura/camino/" + encodeURIComponent(tid)).catch(() => null)]);
    if (actual !== tid) return;
    pintar(f, t, hallazgos || [], origen);
    calibracion(f, t);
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

      <section><h3>Origen del dato ${origen?.topic ? `<a class="enlace-h3" href="#/arquitectura?n=${(origen.equipos || []).length ? "equipo:" + origen.equipos.at(-1).id : "topic:" + origen.topic.clave}" data-salir>Ver en Arquitectura</a>` : ""}</h3>
        <div class="camino"><div>HISTORIAN03</div>
          ${origen?.idas ? `<div>Nodo IDAS <b>${esc(origen.idas.equipo || origen.idas.nombre)}</b></div>` : ""}
          ${origen?.ioserver ? `<div>IOServer <b>${esc(origen.ioserver.aplicacion || origen.ioserver.nombre)}</b>${origen.ioserver.equipo ? ` <span class="tenue">en ${esc(origen.ioserver.equipo)}</span>` : ""}</div>` : ""}
          <div>Topic <b>${esc(origen?.topic?.nombre || at.TopicKey || "?")}</b></div>
          ${(origen?.equipos || []).map(e => `<div class="${e.clase === "sensor" ? "es-sensor" : "es-equipo"}">${e.clase === "sensor" ? "Sensor" : "Equipo"} <b>${esc(e.nombre)}</b> <span class="tenue">${esc(e.tipo)}${e.serie ? " · " + esc(e.serie) : ""}</span></div>`).join("")}
          <div class="mono">${esc(at.ItemName || "—")}</div></div>
        ${vigente && !t.es_sistema && !(origen?.equipos || []).length ? `<div class="proximo" style="margin-top:10px">Sin camino todavía: indique en Arquitectura de qué equipo o sensor sale este tag.</div>` : ""}</section>
      <section id="sec-cal"><h3>Verificación</h3><div class="cargando">Consultando Temperatura y Presión…</div></section>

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

/* ---------------- Verificación (Gestor CT, solo lectura) ---------------- */
const RES = { cumple: ["Cumple", "bien"], no_cumple: ["No cumple", "g-critica"] };
const chipRes = r => r ? `<span class="chip ${(RES[r] || ["", ""])[1]}">${esc((RES[r] || [r])[0])}</span>` : "";
async function calibracion(f, t) {
  const sec = $("#sec-cal", f); if (!sec) return;
  let c;
  try { c = await api("/api/calibraciones/tag/" + encodeURIComponent(t.tid)); }
  catch (e) {
    if (actual !== t.tid) return;
    if (e.status === 404) return presion(sec, t);   // no es de temperatura: quizá de presión
    sec.innerHTML = `<h3>Verificación</h3><div class="aviso">${esc(e.message)}</div>`;
    return;
  }
  if (actual !== t.tid) return;
  const g = c.tag || {}, inst = (c.instalaciones || []).find(i => !i.hasta) || null, pr = c.pruebas || [];
  // Solo la prueba VIGENTE (02-12-2026): la más reciente aprobada, que es la que define la salud del tag, con su resultado,
  // clase del sensor frente a la alcanzada, mayor |error|, sus dos gráficas (temperaturas y error con la tolerancia) y su PDF.
  // Las demás pruebas (anteriores, rechazadas o por aprobar) quedan en Verificaciones; solo se avisa si hay alguna más nueva por aprobar.
  const ultAprob = g.ultima_aprobada ? Date.parse(g.ultima_aprobada) : 0;
  const nuevas = pr.filter(p => p.estado !== "aprobada" && p.estado !== "rechazada" && Date.parse(p.inicio) > ultAprob).length;
  const avisoNuevas = nuevas ? `<p class="tenue">Hay ${nuevas} prueba${nuevas === 1 ? "" : "s"} más reciente${nuevas === 1 ? "" : "s"} esperando aprobación en Calibraciones.</p>` : "";
  const salud = g.ultima_aprobada_id ? `<div class="salud-cal">
      <div class="salud-cal-fila">${chipRes(g.ultimo_resultado)}<span>Clase del sensor <b>${esc(g.ultima_clase_objetivo || "—")}</b> · alcanzada ${chipClase(g.ultima_clase_alcanzada, g.ultima_clase_objetivo)}</span>
        ${g.ultimo_error_max != null ? `<span class="tenue">|error| máx. ${num(g.ultimo_error_max, 3)} °C</span>` : ""}</div>
      <button type="button" class="graf-mini" data-prueba="${esc(g.ultima_aprobada_id)}" title="Ver las gráficas y los puntos en grande">
        <span class="graf-mini-tit">Temperaturas</span><div class="graf-mini-lienzo" data-g="tiempo"><div class="cargando">Cargando gráfica…</div></div>
        <span class="graf-mini-ley"><i class="l-ref"></i>Referencia <i class="l-sen"></i>Sensor</span>
        <span class="graf-mini-tit">Error del sensor (sensor − referencia)</span><div class="graf-mini-lienzo" data-g="error"></div>
        <span class="graf-mini-ley"><i class="l-err"></i>Error <i class="l-tol"></i>Tolerancia de la clase ${esc(g.ultima_clase_objetivo || "")} <span class="tenue">· clic para ampliar con sus puntos</span></span></button>
      <div class="salud-cal-fila"><span class="tenue">Prueba del ${fecha(g.ultima_aprobada, false)}</span>
        <a class="boton" href="${urlInforme(g.ultima_aprobada_id)}" target="_blank" rel="noopener" title="Abre el informe en PDF en otra pestaña">📄 Ver informe (PDF)</a></div></div>`
    : `<p class="tenue">Todavía no tiene una prueba aprobada.</p>`;
  sec.innerHTML = `<h3>Verificación de temperatura ${chipCal(g.estado_cal)}<a class="enlace-h3" href="#" data-visor="ct" title="Abre la ficha de verificación del tag (Esc la cierra)">Temperatura ›</a></h3>
    ${salud}${avisoNuevas}
    <dl>
      <dt>Sensor</dt><dd>${inst ? `${esc(inst.tipo || "")} ${esc(inst.elemento || "")} · serie <span class="mono">${esc(inst.serie)}</span><br><span class="tenue">${esc([inst.fabricante, inst.modelo].filter(Boolean).join(" · "))}${inst.clase ? " · clase " + esc(inst.clase) : ""}</span>` : '<span class="tenue">Sin sensor instalado</span>'}</dd>
      ${inst ? `<dt>Instalado</dt><dd>${fecha(inst.desde, false)} <span class="tenue">${esc(inst.motivo || "")}</span></dd>` : ""}
      ${g.vence ? `<dt>Vence</dt><dd>${esc(g.vence)} <span class="tenue">${g.dias_para_vencer != null ? (g.dias_para_vencer < 0 ? `hace ${fmt(-g.dias_para_vencer)} días` : `en ${fmt(g.dias_para_vencer)} días`) : ""}</span></dd>` : ""}
    </dl>`;
  sec.querySelectorAll("[data-prueba]").forEach(b => b.onclick = () => abrirPrueba(b.dataset.prueba));
  visorTag(sec, t.tid);
  // Gráficas pequeñas de la prueba vigente, dentro de la ficha; el clic abre la ventana grande con sus puntos.
  const lt = $('.graf-mini-lienzo[data-g="tiempo"]', sec), le = $('.graf-mini-lienzo[data-g="error"]', sec);
  if (lt) api("/api/calibraciones/prueba/" + encodeURIComponent(g.ultima_aprobada_id))
    .then(async d => {
      if (actual !== t.tid) return;
      lt.innerHTML = "";
      await graficaPrueba(lt, d.muestras || [], true);
      await graficaError(le, d.muestras || [], (d.prueba || {}).clase_objetivo || g.ultima_clase_objetivo, true);
    })
    .catch(e => { lt.innerHTML = `<div class="tenue">${esc(e.message)}</div>`; });
}
// Informe de una prueba: el PDF (el mismo de Verificaciones, archivado al aprobarla), en otra pestaña: no se sale de TRAZA.
const urlInforme = id => "/ct/api/pruebas/" + encodeURIComponent(id) + "/informe.pdf";
// Clase alcanzada: verde si es igual o mejor que la del sensor, rojo si es peor o fuera de clase (mismo criterio que el informe).
const ORDEN_CLASE = ["AA", "A", "B", "C", "Estándar"];
const chipClase = (alc, obj) => {
  if (!alc) return '<span class="tenue">—</span>';
  const ia = ORDEN_CLASE.indexOf(alc), io = ORDEN_CLASE.indexOf(obj === "NA" ? "C" : obj);
  return `<span class="chip ${ia < 0 || (io >= 0 && ia > io) ? "g-critica" : "bien"}">${esc(alc)}</span>`;
};

/* Detalle de una prueba: gráfica de la referencia y el sensor en el tiempo, y la tabla de puntos. */
async function abrirPrueba(id) {
  const m = document.createElement("div"); m.className = "modal";
  m.innerHTML = `<div class="caja-modal" role="dialog" aria-label="Prueba de verificación"><header><b>Prueba de verificación</b><button class="boton-icono" data-x aria-label="Cerrar">${icono("cerrar")}</button></header>
    <div class="cuerpo-modal"><div class="cargando">Cargando la prueba…</div></div></div>`;
  document.body.append(m);
  const cerrar = () => { m.remove(); removeEventListener("keydown", esc_, true); };
  const esc_ = e => { if (e.key === "Escape") { e.stopImmediatePropagation(); cerrar(); } };
  addEventListener("keydown", esc_, true);
  m.querySelector("[data-x]").onclick = cerrar; m.addEventListener("mousedown", e => { if (e.target === m) cerrar(); });
  const cuerpo = m.querySelector(".cuerpo-modal");
  try {
    const d = await api("/api/calibraciones/prueba/" + encodeURIComponent(id)), p = d.prueba || {}, s = d.sensor || {};
    cuerpo.innerHTML = `
      <div class="cab-prueba"><div><div class="mono">${esc(p.tag_nombre || "")}</div><div class="tenue">${fecha(p.inicio)} · ${esc(p.tecnico_nombre || "")}${p.revisor_nombre ? " · revisó " + esc(p.revisor_nombre) : ""}${p.ronda_nombre ? " · " + esc(p.ronda_nombre) : ""}</div></div>
        <div class="chips">${chipRes(p.resultado)}<span class="chip">clase ${esc(p.clase_objetivo || "—")}</span><span class="chip">${esc(p.estado || "")}</span>${p.simulada ? '<span class="chip g-media">simulada</span>' : ""}</div></div>
      <div class="tenue" style="margin:4px 0 10px">Sensor ${esc(s.tipo || "")} ${esc(s.elemento || "")} · serie <span class="mono">${esc(s.serie || "")}</span> · ${esc([s.fabricante, s.modelo].filter(Boolean).join(" · "))}</div>
      <div id="graf-prueba" class="graf-prueba"></div>
      <div class="tenue" style="margin:8px 0 2px">Error del sensor (sensor − referencia) y tolerancia de la clase ${esc(p.clase_objetivo || "")}</div>
      <div id="graf-error" class="graf-prueba graf-error"></div>
      <table class="tabla"><thead><tr><th>Punto</th><th>Consigna</th><th>Referencia</th><th>Sensor</th><th>Error</th><th>U (k=2)</th><th>Tolerancia</th><th></th></tr></thead><tbody>
        ${(d.puntos || []).map(x => `<tr><td>${x.n}${x.sentido ? ` <span class="tenue">${esc(x.sentido)}</span>` : ""}</td><td>${num(x.consigna)} °C</td><td>${num(x.t_ref, 3)}</td><td>${num(x.t_sen, 3)}</td>
          <td><b>${num(x.error, 3)}</b></td><td>±${num(x.u_exp, 3)}</td><td>±${num(x.tolerancia, 3)}</td><td>${x.cumple ? '<span class="chip bien">cumple</span>' : '<span class="chip g-critica">no cumple</span>'}</td></tr>`).join("")}</tbody></table>
      ${p.observaciones ? `<p class="suave">Observaciones: ${esc(p.observaciones)}</p>` : ""}
      <p><a class="boton" href="${urlInforme(p.id || id)}" target="_blank" rel="noopener">📄 Ver informe (PDF)</a></p>`;
    await graficaPrueba($("#graf-prueba", cuerpo), d.muestras || []);
    await graficaError($("#graf-error", cuerpo), d.muestras || [], p.clase_objetivo);
  } catch (e) { cuerpo.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}

/* Gráfica del error del sensor (sensor − referencia) en el tiempo, con la banda de tolerancia de la clase del sensor
   (IEC 60751, ±(a + b·|t|) a la temperatura de la referencia; «Estándar» es la clase interna; NA se evalúa como C). */
const TOL_CLASE = { AA: [0.10, 0.0017], A: [0.15, 0.002], B: [0.30, 0.005], C: [0.60, 0.01], "Estándar": [1.0, 0.015] };
async function graficaError(el, muestras, clase, mini = false) {
  if (!el) return;
  const m = muestras.filter(x => x.t_ref != null && x.t_sen != null);
  if (!m.length) { el.innerHTML = '<div class="vacio">Sin muestras.</div>'; return; }
  const [a, b] = TOL_CLASE[clase === "NA" ? "C" : clase] || [null, null];
  const ec = await cargarEcharts(), oscuro = document.documentElement.dataset.tema === "oscuro";
  const css = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
  const g = ec.init(el, null, { renderer: "canvas" });
  const err = m.map(x => [x.t, +(x.t_sen - x.t_ref).toFixed(4)]);
  const tol = a == null ? [] : m.map(x => [x.t, +(a + b * Math.abs(x.t_ref)).toFixed(4)]);
  const cTol = oscuro ? "#ff8a80" : "#c0322f", cErr = oscuro ? "#ffb15c" : "#d0661a";
  const linTol = (sig, nombre) => ({ name: nombre, type: "line", showSymbol: false, data: tol.map(([t, v]) => [t, sig * v]), lineStyle: { width: 1, type: "dashed", color: cTol }, itemStyle: { color: cTol } });
  g.setOption({
    backgroundColor: "transparent", animation: false, textStyle: { fontFamily: "Segoe UI, system-ui" },
    tooltip: mini ? { show: false } : { trigger: "axis", valueFormatter: v => v == null ? "—" : (+v).toFixed(3) + " °C", backgroundColor: css("--panel"), borderColor: css("--linea"), textStyle: { color: css("--tinta") } },
    legend: mini ? { show: false } : { top: 0, textStyle: { color: css("--tinta-2") } },
    grid: mini ? { left: 34, right: 8, top: 8, bottom: 18 } : { left: 50, right: 16, top: 34, bottom: 34 },
    xAxis: { type: "value", name: mini ? "" : "s", nameLocation: "end", axisLabel: { show: !mini, color: css("--tinta-3") }, axisLine: { lineStyle: { color: css("--linea-f") } }, splitLine: { show: false } },
    yAxis: { type: "value", scale: true, name: mini ? "" : "°C", axisLabel: { color: css("--tinta-3"), fontSize: mini ? 10 : 12 }, splitLine: { lineStyle: { color: css("--linea"), type: "dashed" } } },
    series: [{ name: "Error", type: "line", showSymbol: false, data: err, lineStyle: { width: mini ? 1.5 : 2, color: cErr }, itemStyle: { color: cErr },
        markLine: { silent: true, symbol: "none", label: { show: false }, lineStyle: { color: css("--tinta-3"), width: 1 }, data: [{ yAxis: 0 }] } },
      ...(tol.length ? [linTol(1, `Tolerancia +${clase}`), linTol(-1, `Tolerancia −${clase}`)] : [])],
  });
  new ResizeObserver(() => g.resize()).observe(el);
}

/* Gráfica de una prueba (referencia, sensor y consigna en el tiempo). mini = la de la ficha: sin ejes ni leyenda, solo la forma. */
async function graficaPrueba(el, muestras, mini = false) {
  if (!muestras.length) { el.innerHTML = '<div class="vacio">La prueba no trae muestras.</div>'; return; }
  const ec = await cargarEcharts(), oscuro = document.documentElement.dataset.tema === "oscuro";
  const css = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
  const g = ec.init(el, null, { renderer: "canvas" });
  const serie = (k, nombre, color, extra = {}) => ({ name: nombre, type: "line", showSymbol: false, data: muestras.map(x => [x.t, x[k]]), lineStyle: { width: mini ? 1.5 : 2, color }, itemStyle: { color }, ...extra });
  g.setOption({
    backgroundColor: "transparent", animation: false, textStyle: { fontFamily: "Segoe UI, system-ui" },
    tooltip: mini ? { show: false } : { trigger: "axis", valueFormatter: v => v == null ? "—" : (+v).toFixed(3) + " °C", backgroundColor: css("--panel"), borderColor: css("--linea"), textStyle: { color: css("--tinta") } },
    legend: mini ? { show: false } : { top: 0, textStyle: { color: css("--tinta-2") } },
    grid: mini ? { left: 34, right: 8, top: 8, bottom: 18 } : { left: 50, right: 16, top: 34, bottom: 34 },
    xAxis: { type: "value", name: mini ? "" : "s", nameLocation: "end", axisLabel: { show: !mini, color: css("--tinta-3") }, axisLine: { lineStyle: { color: css("--linea-f") } }, splitLine: { show: false } },
    yAxis: { type: "value", scale: true, name: mini ? "" : "°C", axisLabel: { color: css("--tinta-3"), fontSize: mini ? 10 : 12 }, splitLine: { lineStyle: { color: css("--linea"), type: "dashed" } } },
    series: [serie("t_ref", "Referencia (pozo)", oscuro ? "#5fd3c2" : "#00766f"), serie("t_sen", "Sensor", oscuro ? "#ffb15c" : "#d0661a"),
      serie("consigna", "Consigna", css("--tinta-3"), { lineStyle: { width: 1, type: "dashed", color: css("--tinta-3") } })],
  });
  new ResizeObserver(() => g.resize()).observe(el);
}
const num = (v, d = 1) => v == null ? "—" : (+v).toLocaleString("es-CR", { minimumFractionDigits: d, maximumFractionDigits: d });

$("#velo").addEventListener("click", cerrarFicha);

/* Verificación de presión (16-12-2026): la ficha de TRAZA muestra, solo para consultar, lo que Presión sabe del tag
   (sensor, rango técnico, última prueba aprobada). Se edita en Presión: el enlace abre su ficha en el visor. */
const EST_CP = { cumple: ["Al día", "bien"], por_vencer: ["Por vencer", "g-media"], vencido: ["Vencido", "g-alta"], no_cumple: ["No cumple", "g-alta"], por_aprobar: ["Por aprobar", "g-media"], sin_prueba: ["Sin prueba", ""],
  sin_sensor: ["Sin sensor", ""], sin_rango: ["Sin rango", "g-media"], sin_disparo: ["Sin punto de disparo", "g-media"], no_aplica: ["No se verifica", ""],
  por_mapear: ["Por revisar", ""], no_presostato: ["No es presostato", ""], sin_veredicto: ["Sin veredicto", ""] };
async function presion(sec, t) {
  let d = null;
  try { const r = await fetch("/cp/api/tags/" + encodeURIComponent(t.tid), { credentials: "same-origin", cache: "no-store" }); if (r.ok) d = await r.json(); else if (r.status !== 404) throw new Error(`Error ${r.status}`); }
  catch (e) { if (actual === t.tid) sec.innerHTML = `<h3>Verificación</h3><div class="aviso">${esc(e.message)}</div>`; return; }
  if (actual !== t.tid) return;
  if (!d) { sec.innerHTML = '<h3>Verificación</h3><span class="tenue">Este tag no se verifica en Temperatura ni en Presión.</span>'; return; }
  const g = d.tag, ap = (d.pruebas || []).find(p => p.estado === "aprobada"), e = EST_CP[g.estado_cp] || [g.estado_cp, ""];
  const sensor = g.sensor_id ? esc([g.sensor_marca, g.sensor_modelo].filter(Boolean).join(" ")) + (g.sensor_serie ? ` · serie <span class="mono">${esc(g.sensor_serie)}</span>` : "") : "";
  sec.innerHTML = `<h3>Verificación de presión <span class="chip ${e[1]}">${esc(e[0])}</span><a class="enlace-h3" href="#" data-visor="cp" title="Abre la ficha de verificación del tag (Esc la cierra)">Presión ›</a></h3>
    <dl>
      <dt>Sensor</dt><dd>${sensor ? sensor :'<span class="tenue">Sin sensor registrado</span>'}</dd>
      ${g.sensor_tipo === "presostato" ? `<dt>Disparo</dt><dd>${g.punto_disparo != null ? num(g.punto_disparo, 2) + " bar" : "—"}</dd>`
        : `<dt>Rango técnico</dt><dd>${g.rango_min != null && g.rango_max != null ? `${num(g.rango_min, 2)} a ${num(g.rango_max, 2)} bar` : "—"}${(g.tolerancia_pct ?? g.exactitud_pct) != null ? ` · tolerancia ${num(g.tolerancia_pct ?? g.exactitud_pct, 2)} %` : ""}</dd>`}
      <dt>Última aprobada</dt><dd>${ap ? `${fecha(ap.inicio, false)} · ${chipRes(ap.resultado)}${ap.error_max_pct != null ? ` <span class="tenue">error máx. ${num(ap.error_max_pct, 3)} %</span>` : ""} <a href="#" data-prueba-cp="${esc(ap.id)}">Ver prueba</a>` : '<span class="tenue">Todavía no tiene una prueba aprobada.</span>'}</dd>
      ${g.vence ? `<dt>Vence</dt><dd>${esc(g.vence)} <span class="tenue">${g.dias_para_vencer < 0 ? `hace ${fmt(-g.dias_para_vencer)} días` : `en ${fmt(g.dias_para_vencer)} días`}</span></dd>` : ""}
      ${!g.aplica && g.motivo_no_aplica ? `<dt>No se verifica</dt><dd>${esc(g.motivo_no_aplica)}</dd>` : ""}
    </dl>`;
  sec.querySelectorAll("[data-prueba-cp]").forEach(a => a.onclick = ev => { ev.preventDefault(); window.TRAZA_VISOR?.abrir("cp", "prueba/" + a.dataset.pruebaCp); });
  visorTag(sec, t.tid);
}
// «Temperatura ›» / «Presión ›»: la ficha de verificación del tag en el visor, encima de la ficha de TRAZA.
function visorTag(sec, tid) {
  sec.querySelectorAll("[data-visor]").forEach(a => a.onclick = ev => { ev.preventDefault(); window.TRAZA_VISOR?.abrir(a.dataset.visor, "tag/" + encodeURIComponent(tid)); });
}