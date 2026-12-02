// TRAZA · vista Administración: usuarios y permisos (lista central), revisiones de HISTORIAN03 (con «Revisar ahora») y bitácora de consultas.
// La lista de seguimiento pasó a Gráficas en T4.
import { $, esc, fmt, fecha, hace, api, icono, avisar, cargarEcharts } from "../comun.js";

const SECCIONES = [["usuarios", "Usuarios y permisos"], ["revisiones", "Revisiones"], ["carga", "Carga y salud de HISTORIAN03"], ["replica", "Réplica"], ["bitacora", "Bitácora de consultas"]];
let raiz, seccion, sondeo, soloErrores = false;

export default {
  async entrar(cont, params) {
    raiz = cont; seccion = SECCIONES.some(([s]) => s === params.get("s")) ? params.get("s") : "usuarios";
    raiz.innerHTML = `<div class="segmentos grande" id="ad-sec" role="tablist">${SECCIONES.map(([s, n]) => `<button type="button" role="tab" data-s="${s}">${n}</button>`).join("")}</div><div id="ad-cuerpo"></div>`;
    raiz.querySelectorAll("#ad-sec button").forEach(b => b.onclick = () => { seccion = b.dataset.s; mostrar(); });
    await mostrar();
  },
  salir() { clearTimeout(sondeo); soltarGraficas(); removeEventListener("traza-tema", alTema); },
};

async function mostrar() {
  clearTimeout(sondeo); soltarGraficas();
  history.replaceState(null, "", "#/admin" + (seccion !== "usuarios" ? "?s=" + seccion : ""));
  raiz.querySelectorAll("#ad-sec button").forEach(b => b.setAttribute("aria-selected", b.dataset.s === seccion));
  const c = $("#ad-cuerpo", raiz);
  c.innerHTML = '<div class="cargando">Cargando…</div>';
  try { await ({ usuarios, revisiones, carga, replica, bitacora })[seccion](c); }
  catch (e) { c.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}

/* ---------------- Revisiones ---------------- */
const chipRes = r => r === "ok" ? '<span class="chip bien">correcta</span>' : r === "error" ? '<span class="chip g-critica">error</span>' : r === "en_curso" ? '<span class="chip g-media">en curso…</span>' : r ? `<span class="chip">${esc(r)}</span>` : '<span class="chip">nunca</span>';

async function revisiones(c) {
  const [e, corridas] = await Promise.all([api("/api/catalogo/estado"), api("/api/catalogo/corridas?limite=20")]);
  const hi = e.historian, t = e.totales || {};
  const tarjeta = (titulo, tarea, enCurso, boton, texto) => {
    const proxima = tarea?.ultimo_ok ? new Date(new Date(tarea.ultimo_ok).getTime() + 24 * 3600e3) : null;
    return `<div class="tarjeta tarea"><h2>${titulo}<span class="acciones">${boton}</span></h2>
      <dl class="dl"><dt>Estado</dt><dd>${enCurso ? chipRes("en_curso") : chipRes(tarea?.resultado)}</dd>
        <dt>Última correcta</dt><dd>${fecha(tarea?.ultimo_ok)} <span class="tenue">${tarea?.ultimo_ok ? hace(tarea.ultimo_ok) : ""}</span></dd>
        <dt>Resultado</dt><dd class="suave">${esc(tarea?.mensaje || "—")}</dd>
        <dt>Próxima</dt><dd class="suave">${!hi.activo ? "Lectura de HISTORIAN03 desactivada" : proxima && proxima > new Date() ? fecha(proxima.toISOString()) : `en cuanto HISTORIAN03 responda (se prueba cada ${hi.revisarCadaMin} min)`}</dd></dl>
      ${texto ? `<p class="tenue" style="margin:8px 0 0">${texto}</p>` : ""}</div>`;
  };
  const btn = (id, txt, deshabilitar) => `<button class="boton" id="${id}" type="button" ${deshabilitar ? "disabled" : ""}>${icono("refrescar")} ${txt}</button>`;
  const ocupado = hi.revisionEnCurso || hi.saludEnCurso;
  c.innerHTML = `
    <div class="estado-hist ${hi.activo ? "" : "apagado"}">
      <span class="punto" style="background:${hi.activo ? (hi.pausaHasta ? "var(--alta)" : "var(--bien)") : "var(--tinta-3)"}"></span>
      <div><b>${esc(hi.origen)}</b> · solo lectura, a través del gobernador ${hi.activo ? "" : '· <b>lectura desactivada</b> (instancia de desarrollo o «Historian:Activo = false»)'}
        ${hi.pausaHasta ? `<div class="suave">Consultas en pausa hasta ${fecha(hi.pausaHasta)} (5 fallas seguidas).</div>` : ""}
        ${hi.lento ? '<div class="suave">HISTORIAN03 responde lento: las tareas alargan sus pausas.</div>' : ""}</div>
    </div>
    <div class="rejilla-tareas">
      ${tarjeta("Revisión de configuración", e.tarea, hi.revisionEnCurso, btn("ad-rev", "Revisar ahora", ocupado || !hi.activo), "Lee la configuración de todos los tags, topics e IOServers una vez al día, y alerta altas, bajas, renombres y cambios.")}
      ${tarjeta("Salud de los datos", e.tareaSalud, hi.saludEnCurso, btn("ad-sal", "Revisar salud ahora", ocupado || !hi.activo), `Analógicos: calidad y ${hi.plazoHoras} h sin cambios; discretos y textos: solo calidad. ${fmt(t.excepciones)} tags con excepción.`)}
      ${tarjeta("Copia de seguimiento", e.tareaSeguimiento, false, btn("ad-seg", "Copiar ahora", !hi.activo), `${fmt(t.seguimiento)} tags en la lista${t.pedidos_pendientes ? ` · ${fmt(t.pedidos_pendientes)} pedidos de rangos largos en cola` : ""}.`)}
    </div>
    <div class="tarjeta"><h2>Últimas revisiones</h2>
      ${corridas.length ? `<table class="tabla"><thead><tr><th>N.º</th><th>Tarea</th><th>Inicio</th><th>Duración</th><th>Resultado</th><th>Pedida por</th><th>Detalle</th></tr></thead><tbody>
        ${corridas.map(x => `<tr><td class="tenue">${x.id}</td><td>${({ salud_datos: "Salud", revision_configuracion: "Configuración", copia_seguimiento: "Seguimiento" })[x.tarea] || esc(x.tarea)}</td>
          <td>${fecha(x.inicio)}</td><td>${x.fin ? Math.round((new Date(x.fin) - new Date(x.inicio)) / 1000) + " s" : "—"}</td>
          <td>${chipRes(x.resultado)}${x.linea_base ? ' <span class="chip">línea base</span>' : ""}</td><td class="suave">${esc(x.por || "")}</td><td class="suave">${esc(x.mensaje || "")}</td></tr>`).join("")}
        </tbody></table>` : '<div class="vacio">Todavía no hay revisiones.</div>'}</div>`;
  const lanzar = (id, url, msg) => { const b = $("#" + id, c); if (b) b.onclick = async () => {
    b.disabled = true;
    try { await api(url, { metodo: "POST" }); avisar(msg); setTimeout(mostrar, 1500); } catch (er) { b.disabled = false; avisar(er.message, "error"); }
  }; };
  lanzar("ad-rev", "/api/catalogo/revision", "Revisión de configuración iniciada: toma alrededor de un minuto.");
  lanzar("ad-sal", "/api/catalogo/salud", "Revisión de salud iniciada: toma unos 2 minutos (lotes con pausa).");
  lanzar("ad-seg", "/api/seguimiento/copiar", "Copia de seguimiento iniciada: un día por consulta, con 10 s de pausa.");
  if (ocupado) sondeo = setTimeout(mostrar, 5000);
}

/* ---------------- Carga y salud de HISTORIAN03 (26-11-2026, docs\PLAN_MEDICION_HISTORIAN.md) ----------------
   Lo que TRAZA le pide al Historian (horas-tag = tags × horas pedidas) frente a lo que le piden todos sus clientes (SysTagHoursQueried),
   y cómo responde: CPU, recuperación, memoria, disco, advertencias. Todo sale de la base de TRAZA; el sondeo lee los tags de sistema
   una vez por minuto. Umbrales provisionales: se ajustan con la línea base de dos semanas. */
const RANGOS_CARGA = [[6, "6 h"], [24, "24 h"], [168, "7 d"], [720, "30 d"]];
const TIPOS = { grafica: "Gráficas", cola: "Cola de rangos largos", copia: "Copia de seguimiento", revision: "Revisión diaria", salud: "Salud de los datos",
  vivo: "Tiempo real (resumido)", sondeo: "Sondeo de salud (resumido)", replica: "Réplica (piloto)" };
const ORDEN_TIPOS = ["grafica", "cola", "copia", "revision", "salud", "replica", "vivo", "sondeo"];
// [amarillo, rojo]; «menor» = peor cuanto más bajo.
const UMBRALES = { cpu: [50, 70], cpu_rec: [20, 40], memoria_mb: [500, 300, "menor"], p95: [3000, 10000], disco: [50, 80] };
let horasCarga = 24, graficas = [], alTema = null, datosCarga = null;

function soltarGraficas() { graficas.forEach(g => g.dispose()); graficas = []; }
const cssVar = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
function nivel(clave, v) {
  const u = UMBRALES[clave]; if (!u || v == null) return "";
  const menor = u[2] === "menor";
  return (menor ? v < u[1] : v > u[1]) ? "critica" : (menor ? v < u[0] : v > u[0]) ? "alta" : "bien";
}
const colorNivel = n => n ? `var(--${n})` : "transparent";

async function carga(c) {
  const d = datosCarga = await api("/api/catalogo/carga?horas=" + horasCarga);
  const a = d.actual, s = d.sondeo;
  const edad = a ? (Date.now() - a.minuto) / 60000 : null;
  const estado = !s.activo ? { c: "var(--tinta-3)", t: "Lectura de HISTORIAN03 desactivada (instancia de desarrollo o «Historian:Activo = false»): no hay sondeo." }
    : s.pausa ? { c: "var(--alta)", t: `Consultas en pausa hasta ${fecha(new Date(s.pausa).toISOString())}: el sondeo espera.` }
    : s.proximo_intento ? { c: "var(--critica)", t: `La última lectura falló (${esc(s.ultimo_error || "")}). Se vuelve a probar a las ${new Date(s.proximo_intento).toLocaleTimeString("es-CR", { hour: "2-digit", minute: "2-digit" })}.` }
    : edad == null ? { c: "var(--tinta-3)", t: "Todavía no hay lecturas: la primera llega en menos de un minuto." }
    : edad > 3 ? { c: "var(--alta)", t: `Sin lecturas nuevas desde hace ${Math.round(edad)} min.` }
    : { c: "var(--bien)", t: `Sondeo al día: última lectura ${hace(new Date(a.minuto).toISOString())}. Una consulta a Live por minuto (38 tags de sistema).` };
  const total = a?.horas_tag, traza = d.traza_horas_tag_min ?? 0;
  const parte = total ? Math.min(100, traza / total * 100) : null;
  const kpi = (et, valor, pie, nv, titulo) => `<div class="kpi" style="--k:${colorNivel(nv)}" ${titulo ? `title="${esc(titulo)}"` : ""}><div class="et">${et}</div><div class="n">${valor}</div><div class="pie-k">${pie}</div></div>`;
  const n = (v, dec = 0, suf = "") => v == null ? "—" : (+v).toLocaleString("es-CR", { maximumFractionDigits: dec }) + suf;
  c.innerHTML = `
    <div class="estado-hist"><span class="punto" style="background:${estado.c}"></span><div>${estado.t}
      <div class="suave">Horas-tag = cantidad de tags × horas pedidas: la unidad con que el Historian cuenta su carga de consultas (SysTagHoursQueried).</div></div></div>
    <div class="kpis">
      ${kpi("Carga total de consultas", n(total, 0), `horas-tag por minuto · TRAZA ${parte == null ? "—" : n(parte, 1, " %")}`, "", "SysTagHoursQueried: horas-tag pedidas por todos los clientes en el último minuto. TRAZA: promedio de los últimos 15 min.")}
      ${kpi("Clientes conectados", n(a?.clientes), "SysHistoryClients", "")}
      ${kpi("CPU total", n(a?.cpu_total, 0, " %"), `máx. de un núcleo ${n(a?.cpu_max, 0, " %")}`, nivel("cpu", a?.cpu_total))}
      ${kpi("CPU de recuperación", n(a?.cpu_recuperacion, 0, " %"), `SQL Server ${n(a?.cpu_sql, 0, " %")}`, nivel("cpu_rec", a?.cpu_recuperacion), "Servicio que atiende las consultas de historial")}
      ${kpi("Memoria libre", n(a?.memoria_mb, 0, " MB"), `${n(a?.paginas)} páginas/s a disco`, nivel("memoria_mb", a?.memoria_mb))}
      ${kpi("Uso del disco", n(a?.disco, 0, " %"), `tiempo ocupado · ${n(a?.espacio_mb / 1024, 0, " GB")} libres`, nivel("disco", a?.disco))}
      ${kpi("Duración de TRAZA (p95)", d.traza_p95_ms == null ? "—" : n(d.traza_p95_ms / 1000, 1, " s"), "el 5 % más lento, última hora", nivel("p95", d.traza_p95_ms))}
      ${kpi("Advertencias", n(a?.advertencias_min, 1), `por minuto · ${n(a?.criticos)} críticos`, a?.criticos > 0 ? "critica" : "", "SysWarnErrCnt: diferencia entre las dos últimas lecturas")}
    </div>
    <div class="tarjeta"><h2>Evolución <span class="acciones">
        <div class="segmentos" id="cg-rango">${RANGOS_CARGA.map(([h, t]) => `<button type="button" data-h="${h}" class="${h === horasCarga ? "activo" : ""}">${t}</button>`).join("")}</div>
        <button class="boton" type="button" id="cg-csv">${icono("externo")} CSV</button></span></h2>
      <p class="suave" style="margin-top:-4px">Un punto cada ${d.paso_min === 1 ? "minuto" : d.paso_min + " min"}. ${d.historian.length ? "" : "Sin lecturas de salud en este rango."}</p>
      <div class="rejilla-dos">
        <div><h3 class="sub">Horas-tag por minuto: todos los clientes y TRAZA</h3><div class="cg-graf" id="cg-g1"></div></div>
        <div><h3 class="sub">CPU (%)</h3><div class="cg-graf" id="cg-g2"></div></div>
        <div><h3 class="sub">Duración de las consultas de TRAZA (s)</h3><div class="cg-graf" id="cg-g3"></div></div>
        <div><h3 class="sub">Memoria libre (MB) y advertencias por minuto</h3><div class="cg-graf" id="cg-g4"></div></div>
      </div></div>
    <div class="tarjeta"><h2>Consultas de TRAZA por tipo · ${RANGOS_CARGA.find(([h]) => h === horasCarga)?.[1] || horasCarga + " h"}</h2>
      ${d.por_tipo.length ? `<table class="tabla"><thead><tr><th>Tipo</th><th>Consultas</th><th>Horas-tag</th><th>Filas</th><th>Mediana</th><th>p95</th><th>Espera por cupo</th><th>Fallas</th></tr></thead><tbody>
        ${[...d.por_tipo].sort((x, y) => ORDEN_TIPOS.indexOf(x.tipo) - ORDEN_TIPOS.indexOf(y.tipo)).map(t => `<tr><td>${esc(TIPOS[t.tipo] || t.tipo)}</td><td>${fmt(t.consultas)}</td>
          <td>${n(t.horas_tag, 1)}${t.sin_medir ? `<div class="desc">${fmt(t.sin_medir)} sin medir (antes del 26-11)</div>` : ""}</td><td>${fmt(t.filas)}</td>
          <td>${n(t.p50_ms / 1000, 2, " s")}</td><td>${n(t.p95_ms / 1000, 2, " s")}</td><td>${t.espera_ms == null ? "—" : n(t.espera_ms / 1000, 2, " s")}</td>
          <td>${t.fallas ? `<span class="chip g-critica">${fmt(t.fallas)}</span>` : "0"}</td></tr>`).join("")}</tbody></table>
        <p class="tenue" style="margin:8px 0 0">El tiempo real y el sondeo se anotan resumidos (una fila cada 10 min o cada hora), por eso sus cantidades son de resúmenes.</p>`
        : '<div class="vacio">Sin consultas en este rango.</div>'}</div>`;
  c.querySelectorAll("#cg-rango button").forEach(b => b.onclick = () => { horasCarga = +b.dataset.h; mostrar(); });
  $("#cg-csv", c).onclick = csvCarga;
  if (!alTema) { alTema = () => { if (seccion === "carga" && datosCarga) dibujarCarga(datosCarga); }; addEventListener("traza-tema", alTema); }
  await dibujarCarga(d);
  sondeo = setTimeout(() => { if (seccion === "carga" && !document.hidden) mostrar(); }, 60000);
}

async function dibujarCarga(d) {
  const ec = await cargarEcharts(); soltarGraficas();
  const tinta = cssVar("--tinta-2"), linea = cssVar("--linea"), oscuro = document.documentElement.dataset.tema === "oscuro";
  const pal = oscuro ? ["#7fb2ee", "#3cc3b1", "#ffa45c", "#b3a1f2", "#f0c94a", "#a6d65a", "#ff7b8a"] : ["#004F9F", "#00766f", "#d0661a", "#7a5cc2", "#b8860b", "#4f8a10", "#c4263b"];
  const base = { animation: false, textStyle: { color: tinta, fontSize: 11 }, grid: { left: 48, right: 48, top: 28, bottom: 28 },
    tooltip: { trigger: "axis", valueFormatter: v => v == null ? "—" : (+v).toLocaleString("es-CR", { maximumFractionDigits: 2 }) },
    legend: { top: 0, textStyle: { color: tinta }, itemHeight: 8 },
    xAxis: { type: "time", min: d.desde, max: d.hasta, axisLabel: { color: tinta, hideOverlap: true }, axisLine: { lineStyle: { color: linea } } } };
  const ejeY = (nombre, extra = {}) => ({ type: "value", name: nombre, nameTextStyle: { color: tinta }, axisLabel: { color: tinta }, splitLine: { lineStyle: { color: linea, type: "dashed" } }, ...extra });
  const crear = (id, opciones) => { const el = $("#" + id, raiz); if (!el) return; const g = ec.init(el, null, { renderer: "canvas" }); g.setOption({ ...base, ...opciones }); graficas.push(g); };
  const pocos = d.historian.length < 3;   // con uno o dos puntos, la línea no se ve: se dibujan los puntos
  const h = d.historian, puntos = campo => h.map(p => [p.t + d.paso_min * 30000, p[campo]]);   // al centro de cada intervalo
  // 1 · Horas-tag: total del Historian (línea) y TRAZA por tipo (barras apiladas).
  const tipos = ORDEN_TIPOS.filter(t => d.traza.some(x => x.tipo === t && x.horas_tag_min > 0));
  crear("cg-g1", { color: ["#888", ...pal], yAxis: ejeY("h-tag/min"),
    series: [{ name: "Todos los clientes", type: "line", showSymbol: pocos, data: puntos("horas_tag_min"), lineStyle: { width: 1.5 } },
      ...tipos.map(t => ({ name: "TRAZA · " + (TIPOS[t] || t).replace(/ \(.*\)/, ""), type: "bar", stack: "traza", barMaxWidth: 10,
        data: d.traza.filter(x => x.tipo === t).map(x => [x.t + d.paso_min * 30000, x.horas_tag_min]) }))] });
  // 2 · CPU
  crear("cg-g2", { color: pal, yAxis: ejeY("%", { max: v => Math.max(20, Math.ceil(v.max / 10) * 10) }),
    series: [["CPU total", "cpu"], ["CPU de recuperación", "cpu_rec"], ["SQL Server", "cpu_sql"], ["Uso del disco", "disco"]]
      .map(([nombre, campo]) => ({ name: nombre, type: "line", showSymbol: pocos, data: puntos(campo) })) });
  // 3 · Duración de TRAZA: máxima y promedio por punto (sin los resúmenes).
  const porT = new Map();
  for (const x of d.traza.filter(x => x.tipo !== "vivo" && x.tipo !== "sondeo")) {
    const p = porT.get(x.t) || { max: 0, suma: 0, n: 0 }; p.max = Math.max(p.max, x.ms_max); p.suma += x.ms_prom * x.consultas; p.n += x.consultas; porT.set(x.t, p);
  }
  const ts = [...porT.keys()].sort((a, b) => a - b);
  crear("cg-g3", { color: [cssVar("--critica") || "#c4263b", pal[0]], yAxis: ejeY("s"),
    series: [{ name: "La más lenta", type: "scatter", symbolSize: 5, data: ts.map(t => [t + d.paso_min * 30000, porT.get(t).max / 1000]) },
      { name: "Promedio", type: "scatter", symbolSize: 4, data: ts.map(t => [t + d.paso_min * 30000, porT.get(t).suma / porT.get(t).n / 1000]) }] });
  // 4 · Memoria y advertencias
  crear("cg-g4", { color: [pal[1], pal[2]], yAxis: [ejeY("MB"), ejeY("adv/min", { splitLine: { show: false } })],
    series: [{ name: "Memoria libre", type: "line", showSymbol: pocos, data: puntos("memoria_mb") },
      { name: "Advertencias por minuto", type: "bar", yAxisIndex: 1, barMaxWidth: 6, data: puntos("advertencias_min") }] });
}

function csvCarga() {
  const d = datosCarga; if (!d) return;
  const n = v => v == null ? "" : String(v).replace(".", ",");
  const trazaPor = new Map(); for (const x of d.traza) trazaPor.set(x.t, (trazaPor.get(x.t) || 0) + x.horas_tag_min);
  const filas = [["Hora local", "Horas-tag/min (todos)", "Horas-tag/min (TRAZA)", "Clientes", "CPU %", "CPU máx %", "CPU recuperación %", "CPU SQL %", "Disco %", "Memoria libre MB", "Advertencias/min", "Lecturas"].join(";"),
    ...d.historian.map(p => [new Date(p.t).toLocaleString("es-CR"), n(p.horas_tag_min), n(trazaPor.get(p.t)?.toFixed(3)), n(p.clientes), n(p.cpu), n(p.cpu_max), n(p.cpu_rec), n(p.cpu_sql), n(p.disco), n(p.memoria_mb), n(p.advertencias_min), n(p.lecturas)].join(";"))];
  const a = document.createElement("a");
  a.href = URL.createObjectURL(new Blob(["﻿" + filas.join("\r\n")], { type: "text/csv;charset=utf-8" }));
  a.download = `carga_historian03_${new Date().toISOString().slice(0, 10)}.csv`; a.click(); setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}

/* ---------------- Réplica (piloto, 26-11-2026, docs\DISENO_PILOTO_REPLICA_CUBU.md) ----------------
   Copia casi en tiempo real de una central: estado actual (Live, cada 15 s) e historia exacta (History Delta, cada 5 min),
   con repaso cada hora y verificación nocturna. Aquí se ve el atraso, la carga, el espacio y los tags aislados. */
const TIPO_CICLO = { estado: "Estado actual", historia: "Historia", repaso: "Repaso de la hora", "verificación": "Verificación nocturna" };
async function replica(c) {
  const [r, yo] = await Promise.all([api("/api/replica"), api("/api/portal")]);
  const cf = r.config, t = r.tags || {}, v = r.volumen || {}, ctl = r.control || {};
  const min = ms => ms == null ? null : (Date.now() - ms) / 60000;
  const atrasoHist = min(t.marca_min), atrasoEst = min(t.estado_leido);
  const durTxt = m => m == null ? "—" : m < 1 ? "< 1 min" : m < 90 ? `${Math.round(m)} min` : m < 2880 ? `${(m / 60).toFixed(1).replace(".", ",")} h` : `${Math.round(m / 1440)} días`;
  const n = (x, d = 0) => x == null ? "—" : (+x).toLocaleString("es-CR", { maximumFractionDigits: d });
  const kpi = (et, valor, pie, nv) => `<div class="kpi" style="--k:${nv ? `var(--${nv})` : "transparent"}"><div class="et">${et}</div><div class="n">${valor}</div><div class="pie-k">${pie}</div></div>`;
  const estado = !cf.activo ? { c: "var(--tinta-3)", t: `Réplica <b>desactivada</b> en la configuración (Replica:Activo) o lectura de HISTORIAN03 apagada. Central configurada: ${esc(cf.central)}.` }
    : ctl.pausada ? { c: "var(--alta)", t: `Réplica <b>pausada</b>${ctl.por ? " por " + esc(ctl.por) : ""}${ctl.cuando ? " · " + fecha(new Date(ctl.cuando).toISOString()) : ""}.` }
    : r.freno ? { c: "var(--alta)", t: `Frenada: ${esc(r.freno)} La historia se vuelve a intentar cada ${r.intervalo_historia} min.` }
    : { c: "var(--bien)", t: `Réplica de <b>${esc(cf.central)}</b> en marcha: estado cada ${cf.estado_seg} s${cf.historia ? `, historia cada ${cf.historia_min} min${cf.max_tags_historia ? ` (primeros ${cf.max_tags_historia} tags)` : ""}` : " (historia apagada)"}.` };
  const usado = v.base_mb != null ? v.base_mb / v.limite_mb * 100 : null;
  const mbReplica = (r.tablas || []).reduce((s, x) => s + x.mb, 0);
  c.innerHTML = `
    <div class="estado-hist"><span class="punto" style="background:${estado.c}"></span><div>${estado.t}
      <div class="suave">Las gráficas de los tags replicados salen de aquí, sin consultar a HISTORIAN03. Frenos: las personas van primero; se salta si la CPU de recuperación pasa de 20 %, la CPU de 70 % o las consultas se ponen lentas.</div></div>
      ${yo.owner ? `<span class="acciones" style="margin-left:auto"><button class="boton" type="button" id="rp-verif" title="Verifica ya el día anterior (normalmente corre de madrugada)">Verificar ahora</button><button class="boton" type="button" id="rp-pausa">${ctl.pausada ? "Reanudar réplica" : "Pausar réplica"}</button></span>` : ""}</div>
    <div class="kpis">
      ${kpi("Tags replicados", n(t.total), `${n(t.analogicos)} analógicos · ${n(t.saltados)} aislados`, t.saltados ? "alta" : "")}
      ${kpi("Atraso de la historia", durTxt(atrasoHist), t.sin_historia ? `${n(t.sin_historia)} tags todavía sin historia` : "el tag más atrasado", atrasoHist == null ? "" : atrasoHist > 30 ? "critica" : atrasoHist > 7 ? "alta" : "bien")}
      ${kpi("Atraso del estado", durTxt(atrasoEst), `${n(t.con_estado)} tags con estado`, atrasoEst == null ? "" : atrasoEst > 2 ? "alta" : "bien")}
      ${kpi("Valores en 24 h", n((v.analogicos_24h || 0) + (v.discretos_24h || 0)), `${n(v.analogicos_24h)} analógicos · ${n(v.discretos_24h)} discretos`, "")}
      ${kpi("Carga de la réplica", n(v.horas_tag_min, 1), `horas-tag/min · ${n(v.consultas_hora)} consultas en 1 h`, v.horas_tag_min > 30 ? "alta" : "")}
      ${kpi("Espacio", `${n(mbReplica / 1024, 2)} GB`, `réplica · base ${n(v.base_mb / 1024, 1)} de 10 GB (${n(usado, 0)} %)`, usado == null ? "" : usado > 85 ? "critica" : usado > 70 ? "alta" : "")}
    </div>
    <div class="rejilla-dos">
      <div class="tarjeta"><h2>Últimos ciclos</h2>
        ${r.ciclos.length ? `<table class="tabla"><thead><tr><th>Hora</th><th>Ciclo</th><th>Consultas</th><th>Horas-tag</th><th>Filas</th><th>Nuevas</th><th>Duración</th><th>Resultado</th></tr></thead><tbody>
          ${r.ciclos.slice(0, 15).map(x => `<tr><td class="tenue">${new Date(x.inicio).toLocaleTimeString("es-CR")}</td><td>${esc(TIPO_CICLO[x.tipo] || x.tipo)}</td><td>${n(x.consultas)}</td><td>${n(x.horas_tag, 0)}</td><td>${n(x.filas)}</td><td>${n(x.nuevas)}</td>
            <td>${n(x.ms / 1000, 1)} s</td><td>${chipRes(x.resultado === "saltado" ? "saltado" : x.resultado)}${x.nota ? `<div class="desc">${esc(x.nota)}</div>` : ""}</td></tr>`).join("")}</tbody></table>
          <p class="tenue" style="margin:8px 0 0">El estado actual solo aparece aquí si un ciclo se saltó o falló; en la bitácora queda un resumen por hora.</p>`
          : '<div class="vacio">Todavía no hay ciclos de historia.</div>'}</div>
      <div class="tarjeta"><h2>Verificación nocturna</h2>
        ${r.verificacion.length ? `<table class="tabla"><thead><tr><th>Día</th><th>Tags</th><th>Coinciden</th><th>Valores traídos</th></tr></thead><tbody>
          ${r.verificacion.map(x => `<tr><td>${esc(x.dia)}</td><td>${n(x.tags)}</td><td>${x.ok === x.tags ? `<span class="chip bien">${n(x.ok)}</span>` : `<span class="chip g-alta">${n(x.ok)}</span>`}</td><td>${n(x.traidos)}</td></tr>`).join("")}</tbody></table>`
          : '<div class="vacio">Todavía no hay verificaciones (corren de madrugada, sobre el día anterior completo).</div>'}
        <h2 style="margin-top:14px">Espacio por tabla</h2>
        <table class="tabla"><thead><tr><th>Tabla</th><th>Filas</th><th>MB</th></tr></thead><tbody>
          ${(r.tablas || []).map(x => `<tr><td class="mono">${esc(x.tabla)}</td><td>${n(x.filas)}</td><td>${n(x.mb, 1)}</td></tr>`).join("")}</tbody></table></div>
    </div>
    ${r.aislados.length ? `<div class="tarjeta"><h2>Tags aislados <span class="chip g-alta">${r.aislados.length}</span></h2>
      <p class="suave" style="margin-top:-4px">El Historian rechazó su consulta; se saltan hasta la verificación de la noche, que los vuelve a intentar.</p>
      <table class="tabla"><thead><tr><th>Tag</th><th>Error</th><th>Desde</th><th></th></tr></thead><tbody>
        ${r.aislados.map(x => `<tr><td class="mono">${esc(x.nombre)}</td><td class="suave">${esc(x.error || "")}</td><td class="tenue">${x.en ? fecha(new Date(x.en).toISOString()) : ""}</td>
          <td><button class="boton" type="button" data-reintentar="${x.num}">Reintentar</button></td></tr>`).join("")}</tbody></table></div>` : ""}`;
  const bv = $("#rp-verif", c);
  if (bv) bv.onclick = async () => { bv.disabled = true; try { await api("/api/replica/verificar", { metodo: "POST" }); avisar("Verificación del día anterior pedida: corre en unos segundos."); setTimeout(mostrar, 5000); } catch (e) { bv.disabled = false; avisar(e.message, "error"); } };
  const bp = $("#rp-pausa", c);
  if (bp) bp.onclick = async () => {
    bp.disabled = true;
    try { await api("/api/replica/" + (ctl.pausada ? "reanudar" : "pausar"), { metodo: "POST" }); avisar(ctl.pausada ? "Réplica reanudada." : "Réplica pausada."); mostrar(); }
    catch (e) { bp.disabled = false; avisar(e.message, "error"); }
  };
  c.querySelectorAll("[data-reintentar]").forEach(b => b.onclick = async () => {
    b.disabled = true;
    try { await api(`/api/replica/tag/${b.dataset.reintentar}/reintentar`, { metodo: "POST" }); avisar("Se vuelve a intentar en el próximo ciclo."); mostrar(); }
    catch (e) { b.disabled = false; avisar(e.message, "error"); }
  });
  sondeo = setTimeout(() => { if (seccion === "replica" && !document.hidden) mostrar(); }, 30000);
}

/* ---------------- Bitácora de consultas ---------------- */
async function bitacora(c) {
  const lista = await api("/api/catalogo/consultas?limite=300");
  const pintar = () => {
    const filas = soloErrores ? lista.filter(x => x.resultado !== "ok") : lista;
    $("#bt-tabla", c).innerHTML = filas.length ? `<table class="tabla"><thead><tr><th>Inicio</th><th>Plantilla</th><th>Origen</th><th>Detalle</th><th>Filas</th><th title="Tags × horas pedidas">Horas-tag</th><th>ms</th><th>Resultado</th></tr></thead><tbody>
      ${filas.map(x => `<tr><td class="tenue" style="white-space:nowrap">${fecha(x.inicio)}</td><td class="mono">${esc(x.plantilla)}</td><td>${esc(x.origen)}</td>
        <td class="suave">${esc(x.detalle || "")}</td><td>${esc(x.filas ?? "")}</td><td>${x.horas_tag == null ? "" : (+x.horas_tag).toLocaleString("es-CR", { maximumFractionDigits: 1 })}</td><td>${fmt(x.duracion_ms)}</td>
        <td>${chipRes(x.resultado)}${x.error ? `<div class="desc">${esc(x.error)}</div>` : ""}</td></tr>`).join("")}</tbody></table>`
      : '<div class="vacio">Sin consultas en esta vista.</div>';
  };
  c.innerHTML = `<div class="tarjeta"><h2>Bitácora de consultas a HISTORIAN03
      <span class="acciones"><label class="suave"><input type="checkbox" id="bt-err" ${soloErrores ? "checked" : ""}> Solo las que fallaron</label></span></h2>
    <p class="suave" style="margin-top:-4px">Cada consulta que TRAZA hizo a HISTORIAN03 a través del gobernador: solo SELECT, 2 a la vez como máximo, 30 s de límite. Se muestran las últimas ${fmt(lista.length)}.</p>
    <div id="bt-tabla"></div></div>`;
  $("#bt-err", c).onchange = e => { soloErrores = e.target.checked; pintar(); };
  pintar();
}

/* ---------------- Usuarios y permisos (lista central, 25-11-2026) ----------------
   Un solo lugar para los perfiles de TRAZA, Verificaciones y el Taller. Dos perfiles: Administrador (todo, aprueba pruebas
   en Verificaciones) y Técnico (Verificaciones y Taller, sin aprobar). Cualquier otra cuenta del dominio entra solo al Taller.
   El perfil efectivo es el mayor entre esta lista y el grupo de Active Directory, si se configuró. */
const PERFILES = [["administrador", "Administrador"], ["tecnico", "Técnico"], ["ninguno", "Sin perfil (solo Taller)"]];
const NOMBRE = Object.fromEntries(PERFILES);
const RANGO = { administrador: 2, tecnico: 1, ninguno: 0 };
const chipPerfil = p => p === "administrador" ? '<span class="chip nuevo">Administrador</span>' : p === "tecnico" ? '<span class="chip g-baja">Técnico</span>' : '<span class="chip">Sin perfil</span>';
let filtroUsuarios = "";

async function usuarios(c) {
  const [yo, d] = await Promise.all([api("/api/portal"), api("/api/acceso")]);
  const personas = d.personas || [], cambios = d.cambios || [], g = d.grupos || {};
  const conGrupo = p => p.perfil_grupo && p.perfil_grupo !== "ninguno";
  const efectivo = p => p.owner ? "administrador" : (RANGO[p.perfil_grupo] || 0) > (RANGO[p.perfil] || 0) ? p.perfil_grupo : p.perfil;
  const cuantos = n => personas.filter(p => efectivo(p) === n).length;
  // Qué puede cambiar quien mira: solo el Owner da o quita Administrador; nadie se cambia a sí mismo ni al Owner.
  const editable = p => !p.owner && p.cuenta !== yo.cuenta && (yo.owner || p.perfil !== "administrador");
  c.innerHTML = `
    <div class="kpis">
      <div class="kpi" style="--k:var(--acento)"><div class="et">Administradores</div><div class="n">${fmt(cuantos("administrador"))}</div><div class="pie-k">Todo TRAZA; aprueban en Verificaciones</div></div>
      <div class="kpi" style="--k:var(--baja)"><div class="et">Técnicos</div><div class="n">${fmt(cuantos("tecnico"))}</div><div class="pie-k">Verificaciones y Taller, sin aprobar</div></div>
      <div class="kpi" style="--k:var(--tinta-3)"><div class="et">Cuentas registradas</div><div class="n">${fmt(personas.length)}</div><div class="pie-k">Sin perfil: solo el Taller de nombres</div></div>
    </div>
    <div class="tarjeta"><h2>Usuarios y permisos<span class="acciones"><input class="campo" id="us-q" placeholder="Filtrar por nombre o cuenta" value="${esc(filtroUsuarios)}" autocomplete="off" spellcheck="false"></span></h2>
      <p class="suave" style="margin-top:-4px">Se entra con la cuenta de Windows, sin contraseñas propias. Este perfil vale para todo TRAZA, Verificaciones (y su Estación) y el Taller de nombres.
        ${yo.owner ? "" : "Solo el Owner da o quita el perfil de Administrador."}</p>
      <div id="us-tabla"></div>
      <form class="form-vista" id="us-form" style="margin-top:12px" novalidate>
        <input class="campo" name="cuenta" placeholder="Cuenta de Windows (p. ej. jperez)" autocomplete="off" spellcheck="false">
        <select class="campo" name="perfil">${PERFILES.filter(([v]) => v !== "ninguno" && (yo.owner || v !== "administrador")).map(([v, n]) => `<option value="${v}" ${v === "tecnico" ? "selected" : ""}>${n}</option>`).join("")}</select>
        <span class="error oculto"></span><button class="boton primario" type="submit">${icono("mas")} Dar perfil</button></form>
      <p class="tenue" style="margin:8px 0 0;font-size:12px">Puede dar el perfil antes de que la persona entre por primera vez; su nombre aparece cuando entre.</p></div>
    <div class="rejilla-sit" style="margin-top:16px">
      <div class="tarjeta"><h2>Grupos de Active Directory</h2>
        <dl class="dl"><dt>Administradores</dt><dd>${g.administradores ? `<span class="mono">${esc(g.administradores)}</span>` : '<span class="tenue">Sin configurar</span>'}</dd>
          <dt>Técnicos</dt><dd>${g.tecnicos ? `<span class="mono">${esc(g.tecnicos)}</span>` : '<span class="tenue">Sin configurar</span>'}</dd></dl>
        <p class="tenue" style="margin:10px 0 0;font-size:12.5px">Opcional. Si TI crea un grupo del dominio para TRAZA, se anota en <span class="mono">appsettings.Produccion.json</span>,
          sección <span class="mono">Acceso</span> (<span class="mono">GrupoAdministradores</span>, <span class="mono">GrupoTecnicos</span>), y sus miembros reciben el perfil sin anotarlos aquí.
          Gana el perfil mayor entre el grupo y esta lista.</p>
        <h3 class="sub-h">Owner</h3>
        <div class="lista-nodos">${(d.owners || []).map(o => `<span class="enlace-nodo">${icono("admin")} ${esc(o)} <span class="tenue">· en la configuración del servidor</span></span>`).join("") || '<span class="tenue">Ninguno configurado.</span>'}</div></div>
      <div class="tarjeta"><h2>Bitácora de cambios</h2>
        ${cambios.length ? `<table class="tabla"><thead><tr><th>Cuándo</th><th>Cuenta</th><th>Cambio</th><th>Por</th></tr></thead><tbody>
          ${cambios.map(x => `<tr><td class="tenue" style="white-space:nowrap">${fecha(x.cuando)}</td><td class="mono">${esc(x.cuenta)}</td>
            <td>${x.antes ? esc(NOMBRE[x.antes] || x.antes) + " → " : ""}<b>${esc(NOMBRE[x.despues] || x.despues || "")}</b>${x.nota ? `<div class="desc">${esc(x.nota)}</div>` : ""}</td>
            <td class="suave">${esc(x.por || "")}</td></tr>`).join("")}</tbody></table>` : '<div class="vacio">Sin cambios todavía.</div>'}</div>
    </div>`;

  const cambiar = async (cta, perfil, msg) => {
    await api("/api/acceso/" + encodeURIComponent(cta), { metodo: "PUT", cuerpo: { perfil } });
    avisar(msg); mostrar();
  };
  const origen = p => [
    p.owner ? '<span class="chip nuevo">Owner</span>' : "",
    !p.owner && p.perfil !== "ninguno" ? '<span class="chip">lista de TRAZA</span>' : "",
    conGrupo(p) ? `<span class="chip g-taller">grupo AD: ${esc(NOMBRE[p.perfil_grupo] || p.perfil_grupo)}</span>` : "",
    !p.owner && p.perfil === "ninguno" && !conGrupo(p) ? '<span class="tenue">cuenta del dominio</span>' : ""].join(" ");
  const pintar = () => {
    const q = filtroUsuarios.toLowerCase();
    const lista = personas.filter(p => !q || `${p.nombre || ""} ${p.cuenta} ${p.correo || ""}`.toLowerCase().includes(q));
    $("#us-tabla", c).innerHTML = lista.length ? `<table class="tabla"><thead><tr><th>Persona</th><th>Perfil</th><th>Origen</th><th>Último ingreso</th></tr></thead><tbody>
      ${lista.map(p => `<tr><td><b>${esc(p.nombre || p.cuenta)}</b>${p.cuenta === yo.cuenta ? ' <span class="chip nuevo">usted</span>' : ""}<div class="desc mono">${esc(p.cuenta)}${p.correo ? " · " + esc(p.correo) : ""}</div></td>
        <td>${editable(p) ? `<select class="campo" data-cuenta="${esc(p.cuenta)}" aria-label="Perfil de ${esc(p.nombre || p.cuenta)}">${PERFILES.map(([v, n]) =>
            `<option value="${v}" ${v === p.perfil ? "selected" : ""} ${v === "administrador" && !yo.owner ? "disabled" : ""}>${n}</option>`).join("")}</select>` : chipPerfil(efectivo(p))}</td>
        <td>${origen(p)}</td>
        <td class="suave" style="white-space:nowrap">${p.ultimo_ingreso ? `${fecha(p.ultimo_ingreso)} <span class="tenue">${hace(p.ultimo_ingreso)}</span>` : '<span class="tenue">todavía no entra</span>'}</td></tr>`).join("")}
      </tbody></table>` : '<div class="vacio">Nadie coincide con el filtro.</div>';
    c.querySelectorAll("select[data-cuenta]").forEach(s => s.onchange = async () => {
      const p = personas.find(x => x.cuenta === s.dataset.cuenta);
      try { await cambiar(p.cuenta, s.value, `${p.nombre || p.cuenta}: ${NOMBRE[s.value]}.`); }
      catch (e) { avisar(e.message, "error"); s.value = p.perfil; }
    });
  };
  $("#us-q", c).oninput = e => { filtroUsuarios = e.target.value; pintar(); };
  pintar();
  const f = $("#us-form", c);
  f.onsubmit = async e => {
    e.preventDefault();
    const err = $(".error", f), mal = m => { err.textContent = m; err.classList.remove("oculto"); };
    let v = f.cuenta.value.trim().toLowerCase(); v = v.slice(v.lastIndexOf("\\") + 1); if (v.includes("@")) v = v.slice(0, v.indexOf("@"));   // acepta DOMINIO\cuenta o el correo
    if (!/^[a-z0-9._-]{2,64}$/.test(v)) return mal("Escriba una cuenta de Windows válida.");
    const ya = personas.find(p => p.cuenta.toLowerCase() === v);
    if (ya && ya.perfil === f.perfil.value) return mal(`${ya.nombre || v} ya tiene ese perfil.`);
    try { await cambiar(v, f.perfil.value, `${v}: ${NOMBRE[f.perfil.value]}.`); } catch (er) { mal(er.message); }
  };
}
