// TRAZA · vista Gráficas (T4): graficador propio del portal, para administradores.
// - Hasta 8 tags; un eje por unidad; promedio con banda mínimo–máximo; MinEU y MaxEU; tramos malos o sin datos sombreados.
// - Zoom con la rueda y arrastre; el cursor muestra todos los valores en el mismo instante.
// - Marcas sobre la línea de tiempo: cambios de configuración, alertas y pruebas de verificación (Gestor CT).
// - Resumen del rango por tag, tiempo real (Live cada 5 s, compartido), vistas guardadas, exportar CSV y PNG,
//   lista de seguimiento y pedidos a la cola de rangos largos. Usa la API de gráficas que ya existía (sin cambios).
import { $, esc, fmt, fecha, api, icono, avisar, cargarEcharts, chipSalud, listasClasificacion } from "../comun.js";
import { abrirFicha } from "../ficha.js";

const RANGOS = [[1, "1 h"], [6, "6 h"], [24, "24 h"], [168, "7 d"], [720, "30 d"]];
const PALETA = { claro: ["#00766f", "#004F9F", "#d0661a", "#7a5cc2", "#c4263b", "#4f8a10", "#b8860b", "#0f8fb3"],
  oscuro: ["#3cc3b1", "#7fb2ee", "#ffa45c", "#b3a1f2", "#ff7b8a", "#a6d65a", "#f0c94a", "#5cc8e8"] };
const MARCA = { cambio: ["Cambio", "#7a5cc2"], alerta: ["Alerta", "#d0661a"], calibracion: ["Verificación", "#00766f"] };
const cliente = crypto.randomUUID ? crypto.randomUUID() : String(Math.random()).slice(2) + Date.now();
let raiz, tids = [], rango = { horas: 6 }, vivo = false, datos = null, marcas = [], ec = null, g = null, sondeo = null, ultimoVivo = 0, vistas = [];
let alTema, alVisible, tempo, verMarcas = true, ro = null;
let centrales = null, central = localStorage.getItem("traza-graf-central") || "";   // filtro del desplegable de tags
let sondeoPedidos = null; const esperando = new Set(), yaPedidos = new Set();   // pedidos a la cola hechos desde esta página
let estadoBase = "", avanceCola = "", notaCola = "", ultimaClave = "";   // línea de estado de la gráfica

const oscuro = () => document.documentElement.dataset.tema === "oscuro";
const color = i => PALETA[oscuro() ? "oscuro" : "claro"][i % 8];
const css = n => getComputedStyle(document.documentElement).getPropertyValue(n).trim();
const aLocal = ms => new Date(ms - new Date(ms).getTimezoneOffset() * 60000).toISOString().slice(0, 16);
const num = (v, d = 3) => v == null || Number.isNaN(v) ? "—" : (+v).toLocaleString("es-CR", { maximumFractionDigits: d });

export default {
  async entrar(cont, params) {
    raiz = cont; leer(params);
    raiz.innerHTML = `
      <div class="tarjeta graf-barra">
        <div class="graf-tags" id="g-tags"></div>
        <div class="graf-controles">
          <div class="segmentos" id="g-rangos">${RANGOS.map(([h, n]) => `<button type="button" data-h="${h}">${n}</button>`).join("")}<button type="button" data-h="p">Personalizado</button></div>
          <span class="perso oculto" id="g-perso"><input class="campo" type="datetime-local" id="g-desde" aria-label="Desde"> – <input class="campo" type="datetime-local" id="g-hasta" aria-label="Hasta">
            <button class="boton" type="button" id="g-aplicar">Aplicar</button></span>
          <button class="boton vivo" type="button" id="g-vivo" title="Una consulta a Live cada 5 s, compartida por todos los que miran"><span class="pulso"></span> Tiempo real</button>
          <span class="espacio"></span>
          <select class="campo" id="g-vistas" aria-label="Vistas guardadas"><option value="">Vistas guardadas…</option></select>
          <button class="boton" type="button" id="g-guardar">Guardar vista</button>
          <button class="boton-icono borde" type="button" id="g-borrar" title="Borrar la vista elegida" aria-label="Borrar la vista elegida">${icono("borrar")}</button>
          <button class="boton" type="button" id="g-csv" title="Para Excel: separador ; y coma decimal, hora local">${icono("externo")} CSV</button>
          <button class="boton" type="button" id="g-png">PNG</button>
        </div>
        <div id="g-form-vista"></div>
      </div>
      <div id="g-avisos"></div>
      <div class="tarjeta graf-tarjeta">
        <div class="graf-estado"><span id="g-estado" class="tenue"></span><label class="suave"><input type="checkbox" id="g-marcas" ${verMarcas ? "checked" : ""}> Marcas
          ${Object.values(MARCA).map(([n, c]) => `<span class="leyenda-m"><span class="punto" style="background:${c}"></span>${n}</span>`).join("")}</label></div>
        <div id="g-chart" class="graf-chart"></div>
        <div id="g-vacio" class="graf-vacio oculto"></div>
      </div>
      <div class="tarjeta" id="g-resumen-t"><h2>Resumen del rango</h2><div id="g-resumen"></div><div id="g-eventos"></div></div>
      <div class="rejilla-dos">
        <div class="tarjeta"><h2>Lista de seguimiento <span class="chip" id="g-nseg"></span><span class="acciones"><button class="boton" type="button" id="g-seguir">${icono("mas")} Agregar los de la gráfica</button></span></h2>
          <p class="tenue" style="margin-top:-6px">Copia diaria de un valor por minuto durante un año. Los rangos largos de estos tags salen de lo guardado.</p><div id="g-seg"></div></div>
        <div class="tarjeta"><h2>Pedidos a la cola</h2><p class="tenue" style="margin-top:-6px">Lo que falta en rangos de más de 24 h se pide solo a HISTORIAN03, un día por consulta. Aquí se ve cada pedido.</p><div id="g-pedidos"></div></div>
      </div>`;
    raiz.querySelectorAll("#g-rangos button").forEach(b => b.onclick = () => {
      if (b.dataset.h === "p") { $("#g-perso", raiz).classList.toggle("oculto"); return; }
      vivo = false; rango = { horas: +b.dataset.h }; cargar();
    });
    $("#g-aplicar", raiz).onclick = () => {
      const d = new Date($("#g-desde", raiz).value).getTime(), h = new Date($("#g-hasta", raiz).value).getTime();
      if (!(d < h)) return avisar("El inicio debe ser anterior al fin.", "error");
      if (h - d > 366 * 864e5) return avisar("El rango máximo es de 1 año.", "error");
      vivo = false; rango = { desde: d, hasta: h }; cargar();
    };
    $("#g-vivo", raiz).onclick = () => { vivo = !vivo; if (vivo) rango = { horas: 1 }; cargar(); };
    $("#g-marcas", raiz).onchange = e => { verMarcas = e.target.checked; dibujar(); };
    $("#g-csv", raiz).onclick = exportarCsv; $("#g-png", raiz).onclick = exportarPng;
    $("#g-vistas", raiz).onchange = elegirVista; $("#g-guardar", raiz).onclick = formVista; $("#g-borrar", raiz).onclick = borrarVista;
    $("#g-seguir", raiz).onclick = agregarSeguimiento;
    alTema = () => { if (g) { g.dispose(); g = null; } dibujar(); pintarTags(); };
    alVisible = () => { if (document.hidden) detenerVivo(); else { if (vivo) cargar(); if (esperando.size) cargarPedidos(); } };
    addEventListener("traza-tema", alTema); document.addEventListener("visibilitychange", alVisible);
    // Centrales del filtro: las que de verdad tienen tags (con cuántos), con el nombre de la lista de clasificación.
    Promise.all([api("/api/situacion"), listasClasificacion().catch(() => ({}))]).then(([s, l]) => {
      const nombres = Object.fromEntries((l.CENTRAL || []).map(c => [c.codigo, c.descripcion]));
      centrales = (s.centrales || []).filter(c => c.central).map(c => ({ codigo: c.central, descripcion: nombres[c.central] || "", tags: c.tags }));
      const sel = $("#g-central", raiz); if (sel) { sel.innerHTML = opcionesCentral(); sel.value = central; }
    }).catch(() => { });
    ec = await cargarEcharts();
    cargarVistas(); cargarSeguimiento(); cargarPedidos();
    await cargar();
  },
  cambiarParams(params) { leer(params); cargar(); },
  salir() {
    detenerVivo(); clearTimeout(tempo); clearTimeout(sondeoPedidos); removeEventListener("traza-tema", alTema); document.removeEventListener("visibilitychange", alVisible);
    ro?.disconnect(); g?.dispose(); g = null;
  },
};

/* ---------------- Estado en la dirección ---------------- */
function leer(p) {
  tids = (p.get("tids") || "").split(",").map(x => x.trim().toUpperCase()).filter(x => /^TG-\d{6}$/.test(x)).slice(0, 8);
  if (p.get("desde") && p.get("hasta")) rango = { desde: +p.get("desde"), hasta: +p.get("hasta") };
  else rango = { horas: Math.min(8784, Math.max(1, +p.get("rango") || 6)) };
  vivo = p.get("vivo") === "1";
}
function guardarUrl() {
  const p = new URLSearchParams(); if (tids.length) p.set("tids", tids.join(","));
  if (vivo) p.set("vivo", "1"); else if (rango.horas) { if (rango.horas !== 6) p.set("rango", rango.horas); } else { p.set("desde", Math.round(rango.desde)); p.set("hasta", Math.round(rango.hasta)); }
  history.replaceState(null, "", "#/graficas" + (p.toString() ? "?" + p : ""));
}
const limites = () => { const h = rango.horas ? Date.now() : rango.hasta; return { d: rango.horas ? h - rango.horas * 3600e3 : rango.desde, h }; };

/* ---------------- Tags elegidos y buscador ---------------- */
function pintarTags() {
  const cont = $("#g-tags", raiz); if (!cont) return;
  cont.innerHTML = tids.map((tid, i) => {
    const s = datos?.series.find(x => x.tid === tid);
    return `<span class="tag-chip" style="--c:${color(i)}"><span class="punto"></span><button type="button" class="enlace" data-ficha="${tid}" title="Abrir la ficha">${esc(s?.nombre || tid)}</button>
      ${s?.unidad ? `<span class="tenue">${esc(s.unidad)}</span>` : ""}<button type="button" class="x" data-quitar="${tid}" aria-label="Quitar ${esc(s?.nombre || tid)}">${icono("cerrar")}</button></span>`;
  }).join("") + (tids.length < 8 ? `<div class="agregar">
      <select class="campo" id="g-central" aria-label="Central" title="Filtrar la lista por central">${opcionesCentral()}</select>
      <div class="buscar-en"><span class="ic-buscar">${icono("buscar")}</span><input class="campo" id="g-buscar" role="combobox" aria-expanded="false" aria-controls="g-sug"
        placeholder="${tids.length ? "Agregar otro tag…" : "Agregar un tag: elija de la lista o escriba nombre, TG-, descripción o topic"}" autocomplete="off" spellcheck="false">
      <ul class="sugerencias oculto" id="g-sug" role="listbox"></ul></div></div>` : '<span class="tenue">Máximo 8 tags por gráfica.</span>');
  cont.querySelectorAll("[data-quitar]").forEach(b => b.onclick = () => { tids = tids.filter(x => x !== b.dataset.quitar); cargar(); });
  cont.querySelectorAll("[data-ficha]").forEach(b => b.onclick = () => abrirFicha(b.dataset.ficha));
  const inp = $("#g-buscar", cont), sug = $("#g-sug", cont), selC = $("#g-central", cont); if (!inp) return;
  selC.value = central;
  // Desplegable: al entrar al campo se abre la lista (por nombre) de la central elegida; lo que se escribe la filtra. 50 por vez.
  let res = [], total = 0, sel = 0, pedido = 0, abierta = false;
  const libre = i => res[i] && !tids.includes(res[i].tid);
  const cerrar = () => { abierta = false; sug.classList.add("oculto"); inp.setAttribute("aria-expanded", "false"); };
  const pintarSug = () => {
    const nomC = central ? (centrales?.find(c => c.codigo === central)?.descripcion || central) : "todas las centrales";
    sug.innerHTML = `<li class="cab"><span>${fmt(total)} tag${total === 1 ? "" : "s"} · ${esc(nomC)}</span><span>${inp.value.trim() ? "filtrados por «" + esc(inp.value.trim()) + "»" : "por nombre"}</span></li>`
      + (res.map((t, i) => { const ya = tids.includes(t.tid);
        return `<li class="${i === sel ? "sel" : ""}${ya ? " ya" : ""}" data-i="${i}" role="option" aria-selected="${i === sel}" ${ya ? 'aria-disabled="true"' : ""}>
          <span class="linea1"><span class="mono">${esc(t.nombre)}</span>${t.unidad && t.unidad !== "None" ? `<span class="tenue">${esc(t.unidad)}</span>` : ""}
            ${t.salud && t.salud !== "ok" ? chipSalud(t.salud) : ""}${ya ? '<span class="chip">en la gráfica</span>' : ""}${!central && t.central ? `<span class="central">${esc(t.central)}</span>` : ""}</span>
          <span class="tenue">${esc(t.descripcion || "Sin descripción")}</span></li>`; }).join("")
      || `<li class="nada tenue">Ningún tag coincide${central ? " en esta central" : ""}.</li>`)
      + (res.length < total ? `<li class="mas" data-mas>Mostrar ${Math.min(50, total - res.length)} más (van ${fmt(res.length)} de ${fmt(total)})</li>` : "");
    abierta = true; sug.classList.remove("oculto"); inp.setAttribute("aria-expanded", "true");
    sug.querySelectorAll("li[data-i]").forEach(li => li.onmousedown = e => { e.preventDefault(); if (libre(+li.dataset.i)) agregar(res[+li.dataset.i].tid); });
    const m = sug.querySelector("[data-mas]"); if (m) m.onmousedown = e => { e.preventDefault(); pedir(true); };
    sug.querySelector("li.sel")?.scrollIntoView({ block: "nearest" });
  };
  const pedir = async (mas = false) => {
    const n = ++pedido;
    try {
      const r = await api("/api/situacion/buscar?" + new URLSearchParams({ q: inp.value.trim(), central, lista: true, max: 50, desde: mas ? res.length : 0 }));
      if (n !== pedido || document.activeElement !== inp) return;
      total = r.total; if (mas) res = res.concat(r.tags); else { res = r.tags; sel = Math.max(0, res.findIndex((_, i) => libre(i))); }
      pintarSug();
    } catch { }
  };
  const mover = d => { for (let i = sel + d; i >= 0 && i < res.length; i += d) if (libre(i)) { sel = i; break; } pintarSug(); };
  inp.onfocus = () => pedir();
  inp.onclick = () => { if (!abierta) pedir(); };
  inp.oninput = () => { clearTimeout(tempo); tempo = setTimeout(() => pedir(), 180); };
  selC.onchange = () => { central = selC.value; localStorage.setItem("traza-graf-central", central); inp.focus(); pedir(); };
  inp.onkeydown = e => {
    if (e.key === "ArrowDown") { if (!abierta) pedir(); else mover(1); e.preventDefault(); }
    else if (e.key === "ArrowUp") { mover(-1); e.preventDefault(); }
    else if (e.key === "Enter" && libre(sel)) { e.preventDefault(); agregar(res[sel].tid); }
    else if (e.key === "Escape" && abierta) { cerrar(); e.stopPropagation(); }
  };
  inp.onblur = () => setTimeout(() => { if (document.activeElement !== inp) cerrar(); }, 150);
}
function opcionesCentral() {
  const actual = central && !(centrales || []).some(c => c.codigo === central) ? `<option value="${esc(central)}">${esc(central)}</option>` : "";
  return `<option value="">Todas las centrales</option>` + actual + (centrales || []).map(c => `<option value="${esc(c.codigo)}">${esc(c.codigo)}${c.descripcion ? " · " + esc(c.descripcion) : ""} (${fmt(c.tags)})</option>`).join("");
}
function agregar(tid) { if (tids.includes(tid) || tids.length >= 8) return; tids.push(tid); cargar().then(() => $("#g-buscar", raiz)?.focus()); }

/* ---------------- Carga ---------------- */
function marcarControles() {
  raiz.querySelectorAll("#g-rangos button").forEach(b => b.classList.toggle("activo", !vivo && (b.dataset.h === "p" ? !rango.horas : rango.horas === +b.dataset.h)));
  $("#g-vivo", raiz).classList.toggle("activo", vivo);
  const { d, h } = limites(); $("#g-desde", raiz).value = aLocal(d); $("#g-hasta", raiz).value = aLocal(h);
}
async function cargar() {
  guardarUrl(); marcarControles(); detenerVivo();
  const avisos = $("#g-avisos", raiz); avisos.innerHTML = "";
  if (!tids.length) { datos = null; marcas = []; pintarTags(); vacio(); return; }
  $("#g-vacio", raiz).classList.add("oculto"); $("#g-chart", raiz).classList.remove("oculto"); $("#g-resumen-t", raiz).classList.remove("oculto");
  const { d, h } = limites();
  const clave = tids.join(",") + "|" + (rango.horas || rango.desde + "-" + rango.hasta);
  if (clave !== ultimaClave) { ultimaClave = clave; avanceCola = ""; notaCola = ""; }   // otra gráfica: sin el avance de la anterior
  $("#g-estado", raiz).textContent = "Cargando…";
  try {
    const p = new URLSearchParams({ tids: tids.join(","), desde: Math.round(d), hasta: Math.round(h) });
    const [r, m] = await Promise.all([api("/api/graficas/serie?" + p), api("/api/graficas/marcas?" + p).catch(() => [])]);
    datos = r; marcas = m || [];
    const notas = [...(datos.avisos || []), ...datos.series.filter(s => s.nota).map(s => `${s.nombre || s.tid}: ${s.nota}`)];
    avisos.innerHTML = notas.map(n => `<div class="aviso">${esc(n)}</div>`).join("");
    const n = datos.consultasHistorian?.length || 0;
    estadoBase = (n ? `Se pidió a HISTORIAN03 lo que faltaba (${n} consulta${n === 1 ? "" : "s"})` : "Todo salió de lo ya guardado") + (datos.minutosPorPunto > 1 ? ` · 1 punto cada ${datos.minutosPorPunto} min` : " · 1 punto por minuto");
    pintarEstado();
    // 26-11-2026 (decisión del usuario): lo que falta en rangos largos se pide solo, sin avisos ni botón; el avance va en la línea de estado.
    if (datos.faltan?.length) completar(Math.min(...datos.faltan.map(f => f.desde)), Math.max(...datos.faltan.map(f => f.hasta)));
    ultimoVivo = Math.max(0, ...datos.series.flatMap(s => s.puntos.map(p => p[0])));
    pintarTags(); dibujar(); resumen();
    if (vivo) iniciarVivo();
  } catch (e) { avisos.innerHTML = `<div class="aviso">${esc(e.message)}</div>`; $("#g-estado", raiz).textContent = ""; pintarTags(); }
}
function vacio() {
  g?.clear(); $("#g-chart", raiz).classList.add("oculto"); $("#g-resumen-t", raiz).classList.add("oculto");
  const v = $("#g-vacio", raiz); v.classList.remove("oculto");
  $("#g-estado", raiz).textContent = "";
  v.innerHTML = `${icono("graficas")}<h3>Agregue tags para graficar</h3><p class="suave">Use el buscador de arriba, o «Graficar» desde la ficha de cualquier tag.</p>
    ${vistas.length ? `<div class="lista-nodos">${vistas.slice(0, 8).map(x => `<button type="button" class="enlace-nodo" data-vista="${x.id}">${icono("graficas")} ${esc(x.nombre)}</button>`).join("")}</div>` : ""}`;
  v.querySelectorAll("[data-vista]").forEach(b => b.onclick = () => { $("#g-vistas", raiz).value = b.dataset.vista; elegirVista(); });
}

/* ---------------- Dibujo ---------------- */
function tramosMalos(puntos, paso = 60000) {   // paso: ms entre puntos (1 min, o más en rangos largos)
  const r = []; let ini = null, prev = null;
  for (const p of puntos) {
    const malo = p[4] != null && p[4] < 100;
    if (prev && p[0] - prev[0] > 2 * paso) r.push([{ xAxis: prev[0] }, { xAxis: p[0] }]);
    if (malo && ini == null) ini = p[0];
    if (!malo && ini != null) { r.push([{ xAxis: ini }, { xAxis: p[0] }]); ini = null; }
    prev = p;
  }
  if (ini != null && prev) r.push([{ xAxis: ini }, { xAxis: prev[0] + paso }]);
  return r;
}
function dibujar() {
  if (!datos || !ec) return;
  const el = $("#g-chart", raiz);
  if (!g) { g = ec.init(el, null, { renderer: "canvas" }); ro?.disconnect(); ro = new ResizeObserver(() => g?.resize()); ro.observe(el); }
  const ejes = [], ejeDe = {}, series = [], tinta = css("--tinta-2"), linea = css("--linea"), tenue = css("--tinta-3");
  datos.series.forEach((s, i) => {
    if (s.tipo === "otro") return;
    const clave = s.tipo === "discreto" ? "estado (0/1)" : (s.unidad || "sin unidad");
    if (!(clave in ejeDe)) { ejeDe[clave] = ejes.length; ejes.push(clave); }
    const eje = ejeDe[clave], c = color(tids.indexOf(s.tid));
    const lineas = [];
    if (s.minEU != null) lineas.push({ yAxis: s.minEU, label: { formatter: "MinEU " + s.minEU } });
    if (s.maxEU != null) lineas.push({ yAxis: s.maxEU, label: { formatter: "MaxEU " + s.maxEU } });
    const malos = tramosMalos(s.puntos, (datos.minutosPorPunto || 1) * 60000);
    series.push({ name: s.nombre, id: s.tid, type: "line", yAxisIndex: eje, showSymbol: false, color: c, step: s.tipo === "discreto" ? "end" : false,
      data: s.puntos.map(p => [p[0], p[1]]), connectNulls: false, lineStyle: { width: 2 }, emphasis: { disabled: true },
      markLine: lineas.length ? { symbol: "none", silent: true, lineStyle: { type: "dashed", color: c, opacity: .6 }, data: lineas, label: { position: "insideEndTop", color: c, fontSize: 11 } } : undefined,
      markArea: malos.length ? { silent: true, itemStyle: { color: oscuro() ? "rgba(255,107,125,.12)" : "rgba(196,38,59,.08)" }, data: malos } : undefined });
    if (s.tipo === "analogico") {
      series.push({ name: s.nombre, id: s.tid + "~min", type: "line", yAxisIndex: eje, stack: "b" + i, showSymbol: false, silent: true, lineStyle: { opacity: 0 }, data: s.puntos.map(p => [p[0], p[2]]) });
      series.push({ name: s.nombre, id: s.tid + "~max", type: "line", yAxisIndex: eje, stack: "b" + i, showSymbol: false, silent: true, lineStyle: { opacity: 0 }, areaStyle: { color: c, opacity: .14 },
        data: s.puntos.map(p => [p[0], p[3] != null && p[2] != null ? p[3] - p[2] : null]) });
    }
  });
  // Marcas: líneas verticales finas en una serie aparte, con su etiqueta corta arriba.
  if (verMarcas && marcas.length && series.length)
    series.push({ id: "~marcas", type: "line", data: [], yAxisIndex: 0, silent: false,
      markLine: { symbol: ["none", "circle"], symbolSize: 7, animation: false,
        data: marcas.map(m => ({ xAxis: new Date(m.t).getTime(), lineStyle: { color: MARCA[m.tipo][1], type: "dotted", width: 1.4 }, itemStyle: { color: MARCA[m.tipo][1] },
          label: { show: false }, name: m.texto })), tooltip: { trigger: "item", formatter: p => esc(p.name) } } });
  const { d, h } = limites(), unidades = Object.fromEntries(datos.series.map(s => [s.tid, s.tipo === "discreto" ? "" : s.unidad || ""]));
  g.setOption({
    backgroundColor: "transparent", animation: false, textStyle: { fontFamily: css("--fuente") || "Segoe UI" },
    tooltip: { trigger: "axis", axisPointer: { type: "line", lineStyle: { color: tenue }, label: { show: true, backgroundColor: css("--tinta") } },
      backgroundColor: css("--panel"), borderColor: css("--linea-f"), textStyle: { color: css("--tinta"), fontSize: 12 },
      formatter: ps => {
        const lista = ps.filter(p => !String(p.seriesId).includes("~"));
        if (!lista.length) return "";
        const t = new Date(lista[0].axisValue).toLocaleString("es-CR", { dateStyle: "medium", timeStyle: "short" });
        const cerca = marcas.filter(m => Math.abs(new Date(m.t).getTime() - lista[0].axisValue) < Math.max(60000, (h - d) / 400));
        return `<b>${t}</b><br>` + lista.map(p => `<span style="display:inline-block;width:8px;height:8px;border-radius:50%;background:${p.color};margin-right:6px"></span>${esc(p.seriesName)}: <b>${num(p.value?.[1])}</b> ${esc(unidades[p.seriesId] || "")}`).join("<br>")
          + cerca.map(m => `<br><span style="color:${MARCA[m.tipo][1]}">● ${esc(m.texto)}</span>`).join("");
      } },
    legend: { show: false },
    grid: { left: 16 + 58 * Math.ceil(ejes.length / 2), right: 16 + 58 * Math.floor(ejes.length / 2), top: 26, bottom: 64 },
    xAxis: { type: "time", min: d, max: vivo ? undefined : h, axisLabel: { color: tinta, hideOverlap: true }, axisLine: { lineStyle: { color: css("--linea-f") } }, splitLine: { show: false } },
    yAxis: ejes.map((nombre, k) => ({ type: "value", name: nombre, nameTextStyle: { color: tenue, fontSize: 11 }, scale: true, position: k % 2 ? "right" : "left", offset: Math.floor(k / 2) * 58,
      axisLine: { show: true, lineStyle: { color: css("--linea-f") } }, axisLabel: { color: tinta }, splitLine: { show: k === 0, lineStyle: { color: linea, type: "dashed" } } })),
    dataZoom: [{ type: "inside", filterMode: "none" }, { type: "slider", height: 22, bottom: 14, borderColor: linea, fillerColor: oscuro() ? "rgba(60,195,177,.15)" : "rgba(0,118,111,.10)",
      handleStyle: { color: css("--acento") }, textStyle: { color: tenue }, dataBackground: { lineStyle: { color: tenue }, areaStyle: { color: linea } } }],
    series,
  }, true);
}

/* ---------------- Resumen del rango y eventos ---------------- */
function resumen() {
  const filas = datos.series.filter(s => s.tipo !== "otro").map(s => {
    const vals = s.puntos.filter(p => p[1] != null);
    const ult = vals.at(-1), mins = s.puntos.map(p => p[2] ?? p[1]).filter(v => v != null), maxs = s.puntos.map(p => p[3] ?? p[1]).filter(v => v != null);
    const prom = vals.length ? vals.reduce((a, p) => a + p[1], 0) / vals.length : null;
    const buenos = s.puntos.filter(p => p[4] != null), pctBueno = buenos.length ? buenos.reduce((a, p) => a + p[4], 0) / buenos.length : null;
    return `<tr><td><span class="punto" style="background:${color(tids.indexOf(s.tid))}"></span></td>
      <td><button type="button" class="enlace nombre" data-ficha="${s.tid}">${esc(s.nombre)}</button><div class="desc">${esc(s.descripcion || "")}</div></td>
      <td>${ult ? `<b>${num(ult[1])}</b> ${esc(s.unidad || "")}<div class="desc">${fecha(new Date(ult[0]).toISOString())}</div>` : "—"}</td>
      <td>${s.tipo === "discreto" ? "—" : num(mins.length ? Math.min(...mins) : null)}</td><td>${s.tipo === "discreto" ? "—" : num(maxs.length ? Math.max(...maxs) : null)}</td>
      <td>${s.tipo === "discreto" ? "—" : num(prom)}</td>
      <td>${pctBueno == null ? "—" : `<span class="${pctBueno < 99 ? "chip g-alta" : "chip bien"}">${num(pctBueno, 1)} %</span>`}</td></tr>`;
  });
  $("#g-resumen", raiz).innerHTML = `<table class="tabla"><thead><tr><th style="width:18px"></th><th>Tag</th><th>Último</th><th>Mínimo</th><th>Máximo</th><th>Promedio</th><th>Datos buenos</th></tr></thead><tbody>${filas.join("")}</tbody></table>`;
  $("#g-resumen", raiz).querySelectorAll("[data-ficha]").forEach(b => b.onclick = () => abrirFicha(b.dataset.ficha));
  const ev = [...marcas].sort((a, b) => new Date(b.t) - new Date(a.t));
  $("#g-eventos", raiz).innerHTML = ev.length ? `<h3 class="sub-h">Eventos en el rango <span class="chip">${fmt(ev.length)}</span></h3><div class="eventos">${ev.slice(0, 30).map((m, i) => `
    <button type="button" class="evento" data-i="${i}"><span class="punto" style="background:${MARCA[m.tipo][1]}"></span><span class="tenue">${fecha(m.t)}</span>
      <span class="mono">${esc(datos.series.find(s => s.tid === m.tid)?.nombre || m.tid)}</span><span>${esc(m.texto)}</span></button>`).join("")}</div>` : "";
  $("#g-eventos", raiz).querySelectorAll(".evento").forEach(b => b.onclick = () => {
    const t = new Date(ev[+b.dataset.i].t).getTime(), { d, h } = limites(), ancho = Math.max(30 * 60000, (h - d) / 20);
    g?.dispatchAction({ type: "dataZoom", startValue: t - ancho, endValue: t + ancho });
    $("#g-chart", raiz).scrollIntoView({ block: "center", behavior: "smooth" });
  });
}

/* ---------------- Tiempo real ---------------- */
function iniciarVivo() { detenerVivo(); if (!document.hidden) sondeo = setInterval(pedirVivo, 5000); $("#g-vivo", raiz)?.classList.add("encendido"); }
function detenerVivo() { clearInterval(sondeo); sondeo = null; $("#g-vivo", raiz)?.classList.remove("encendido"); }
async function pedirVivo() {
  if (!vivo || !datos) return;
  try {
    const r = await api("/api/graficas/vivo?" + new URLSearchParams({ tids: tids.join(","), cliente, desde: ultimoVivo }));
    for (const s of r.series) {
      const d = datos.series.find(x => x.tid === s.tid); if (!d) continue;
      for (const p of s.puntos) { d.puntos.push([p[0], p[1], p[1], p[1], p[2]]); ultimoVivo = Math.max(ultimoVivo, p[0]); }
      const corte = Date.now() - 3600e3; d.puntos = d.puntos.filter(p => p[0] >= corte);
    }
    dibujar(); resumen();
    $("#g-estado", raiz).textContent = `Tiempo real · ${r.personas} ${r.personas === 1 ? "persona mirando" : "personas mirando"} · ${r.tagsLeidos} tags por consulta`
      + (r.ultimaLectura ? ` · última lectura ${new Date(r.ultimaLectura).toLocaleTimeString("es-CR")}` : "") + (r.error ? ` · error: ${r.error}` : "");
  } catch (e) { $("#g-estado", raiz).textContent = "Tiempo real: " + e.message; }
}

/* ---------------- Exportar ---------------- */
const sello = () => new Date().toISOString().slice(0, 16).replace(/[-:T]/g, "");
function descargar(nombre, contenido, tipo) {
  const a = document.createElement("a"); a.download = nombre;
  a.href = typeof contenido === "string" && contenido.startsWith("data:") ? contenido : URL.createObjectURL(new Blob([contenido], { type: tipo }));
  document.body.append(a); a.click(); a.remove();
}
function exportarCsv() {
  if (!datos || !datos.series.some(s => s.puntos.length)) return avisar("No hay datos para exportar.", "error");
  const n = v => v == null ? "" : String(+(+v).toFixed(6)).replace(".", ",");
  const ss = datos.series.filter(s => s.tipo !== "otro"), cols = [], porT = new Map();
  for (const s of ss) {
    const base = s.nombre + (s.unidad ? ` (${s.unidad})` : "");
    cols.push(...(s.tipo === "analogico" ? [base + " promedio", base + " mínimo", base + " máximo", base + " % bueno"] : [base + " valor", base + " % bueno"]));
    for (const p of s.puntos) { if (!porT.has(p[0])) porT.set(p[0], {}); porT.get(p[0])[s.tid] = p; }
  }
  const filas = [["Fecha y hora (hora local)", ...cols].join(";")];
  for (const t of [...porT.keys()].sort((a, b) => a - b)) {
    const f = [new Date(t).toLocaleString("es-CR", { dateStyle: "short", timeStyle: "medium" })];
    for (const s of ss) { const p = porT.get(t)[s.tid]; f.push(...(s.tipo === "analogico" ? [p?.[1], p?.[2], p?.[3], p?.[4]] : [p?.[1], p?.[4]]).map(n)); }
    filas.push(f.map(x => /[;"\n]/.test(x) ? '"' + x.replace(/"/g, '""') + '"' : x).join(";"));
  }
  descargar(`traza_grafica_${sello()}.csv`, "﻿" + filas.join("\r\n"), "text/csv;charset=utf-8");
}
function exportarPng() {
  if (!g || !datos) return avisar("No hay gráfica para exportar.", "error");
  descargar(`traza_grafica_${sello()}.png`, g.getDataURL({ type: "png", pixelRatio: 2, backgroundColor: css("--panel") }));
}

/* ---------------- Vistas guardadas ---------------- */
async function cargarVistas(seleccion) {
  try {
    vistas = await api("/api/graficas/vistas");
    const s = $("#g-vistas", raiz); if (!s) return;
    s.innerHTML = `<option value="">Vistas guardadas…</option>` + vistas.map(v => `<option value="${v.id}">${esc(v.nombre)} · ${v.tids.split(",").length} tags · ${v.vivo ? "tiempo real" : v.horas ? (v.horas % 24 === 0 && v.horas >= 48 ? v.horas / 24 + " días" : v.horas + " h") : "rango fijo"}</option>`).join("");
    if (seleccion) s.value = seleccion;
    if (!tids.length) vacio();
  } catch { }
}
function elegirVista() {
  const v = vistas.find(x => String(x.id) === $("#g-vistas", raiz).value); if (!v) return;
  tids = v.tids.split(","); vivo = !!v.vivo;
  rango = v.horas ? { horas: v.horas } : { desde: new Date(v.desde).getTime(), hasta: new Date(v.hasta).getTime() };
  cargar();
}
function formVista() {
  if (!tids.length) return avisar("Agregue tags antes de guardar la vista.", "error");
  const actual = vistas.find(x => String(x.id) === $("#g-vistas", raiz).value), cont = $("#g-form-vista", raiz);
  cont.innerHTML = `<form class="form-vista"><input class="campo" name="nombre" maxlength="120" placeholder="Nombre de la vista" value="${esc(actual?.nombre || "")}">
    <span class="tenue">Si el nombre ya existe, se reemplaza. Se guardan los tags y el rango ${rango.horas ? "(últimas " + rango.horas + " h)" : "(fijo)"}.</span>
    <span class="error oculto"></span><button class="boton primario" type="submit">Guardar</button><button class="boton" type="button" data-cancelar>Cancelar</button></form>`;
  const f = $("form", cont); f.nombre.focus();
  $("[data-cancelar]", cont).onclick = () => cont.innerHTML = "";
  f.onsubmit = async e => {
    e.preventDefault();
    const nombre = f.nombre.value.trim(), err = $(".error", f);
    if (!nombre) { err.textContent = "Escriba un nombre."; err.classList.remove("oculto"); return; }
    const cuerpo = { nombre, tids: tids.join(","), vivo, ...(rango.horas ? { horas: rango.horas } : { desde: Math.round(rango.desde), hasta: Math.round(rango.hasta) }) };
    try { const r = await api("/api/graficas/vistas", { metodo: "POST", cuerpo }); avisar(`Vista «${nombre}» guardada.`); cont.innerHTML = ""; cargarVistas(String(r.id)); }
    catch (er) { err.textContent = er.message; err.classList.remove("oculto"); }
  };
}
async function borrarVista() {
  const v = vistas.find(x => String(x.id) === $("#g-vistas", raiz).value); if (!v) return avisar("Elija una vista para borrarla.", "error");
  const cont = $("#g-form-vista", raiz);
  cont.innerHTML = `<div class="confirmar">¿Borrar la vista «${esc(v.nombre)}»? <button class="boton peligro" type="button" id="g-si">Borrar</button><button class="boton" type="button" id="g-no">Cancelar</button></div>`;
  $("#g-no", cont).onclick = () => cont.innerHTML = "";
  $("#g-si", cont).onclick = async () => { try { await api("/api/graficas/vistas/" + v.id, { metodo: "DELETE" }); avisar("Vista borrada."); cont.innerHTML = ""; cargarVistas(); } catch (e) { avisar(e.message, "error"); } };
}

/* ---------------- Seguimiento y cola ---------------- */
async function cargarSeguimiento() {
  try {
    const l = await api("/api/seguimiento"), cont = $("#g-seg", raiz); if (!cont) return;
    $("#g-nseg", raiz).textContent = `${fmt(l.tags.length)} de ${fmt(l.maximo)}`;
    cont.innerHTML = l.tags.length ? `<div class="seg-lista">${l.tags.map(t => `<div class="seg"><div><button type="button" class="enlace nombre" data-ficha="${t.tid}">${esc(t.nombre)}</button>
        <div class="desc">${t.diasFaltantes ? `faltan ${fmt(t.diasFaltantes)} días` : "al día"} · desde ${esc(t.desdeDia)}${t.ultimoDia ? " · último " + esc(t.ultimoDia) : ""}</div></div>
      <button class="boton" type="button" data-ver="${t.tid}" title="Graficar sus últimos 7 días">${icono("graficas")} 7 d</button>
      <button class="boton-icono borde" type="button" data-sumar="${t.tid}" title="Agregar a la gráfica" aria-label="Agregar a la gráfica">${icono("mas")}</button>
      <button class="boton-icono borde" type="button" data-quitar="${t.tid}" title="Quitar de seguimiento" aria-label="Quitar de seguimiento">${icono("borrar")}</button></div>`).join("")}</div>`
      : '<div class="vacio">La lista está vacía. Use «Agregar los de la gráfica» o el botón de la ficha.</div>';
    cont.querySelectorAll("[data-ficha]").forEach(b => b.onclick = () => abrirFicha(b.dataset.ficha));
    cont.querySelectorAll("[data-ver]").forEach(b => b.onclick = () => { tids = [b.dataset.ver]; vivo = false; rango = { horas: 168 }; cargar(); });
    cont.querySelectorAll("[data-sumar]").forEach(b => b.onclick = () => agregar(b.dataset.sumar));
    cont.querySelectorAll("[data-quitar]").forEach(b => b.onclick = async () => {
      try { await api("/api/seguimiento/" + b.dataset.quitar, { metodo: "DELETE" }); avisar("Quitado de seguimiento. Lo ya copiado se conserva hasta cumplir el año."); cargarSeguimiento(); }
      catch (e) { avisar(e.message, "error"); }
    });
  } catch (e) { $("#g-seg", raiz).innerHTML = `<div class="aviso">${esc(e.message)}</div>`; }
}
async function agregarSeguimiento() {
  if (!tids.length) return avisar("No hay tags en la gráfica.", "error");
  let n = 0; const errores = [];
  for (const tid of tids) { try { await api("/api/seguimiento/" + tid, { metodo: "PUT", cuerpo: {} }); n++; } catch (e) { errores.push(e.message); } }
  avisar(n ? `${fmt(n)} tag${n === 1 ? "" : "s"} agregado${n === 1 ? "" : "s"} a seguimiento.` : errores[0] || "No se agregó ninguno.", n ? "ok" : "error");
  cargarSeguimiento();
}
/* Pide a la cola lo que falta, en tramos de 30 días (el servidor acepta hasta 31), del más reciente al más viejo.
   Cada tramo se pide una sola vez por página (si falla, no se reintenta en ciclo); el servidor tampoco repite pedidos iguales. */
async function completar(d, h) {
  const clave = tids.join(","), tramos = [];
  for (let fin = h; fin > d; fin -= 30 * 864e5) tramos.push([Math.max(d, fin - 30 * 864e5), fin]);
  let nuevos = 0;
  for (const [a, b] of tramos) {
    const k = `${clave}|${Math.round(a / 36e5)}|${Math.round(b / 36e5)}`; if (yaPedidos.has(k)) continue; yaPedidos.add(k);
    try {
      const r = await api("/api/graficas/pedido", { metodo: "POST", cuerpo: { tids: clave, desde: Math.round(a), hasta: Math.round(b) } });
      esperando.add(r.id); nuevos++;
      if (!r.al_momento) notaCola = r.pausa_hasta ? `las consultas a HISTORIAN03 están en pausa hasta las ${r.pausa_hasta}; lo que falta se trae después`
        : "lo que falta se trae cuando HISTORIAN03 esté disponible";
    } catch { }
  }
  if (nuevos) cargarPedidos();
}
function pintarEstado() {
  const e = $("#g-estado", raiz); if (!e) return;
  e.textContent = estadoBase + (avanceCola ? " · " + avanceCola : "");
}
/* Mientras haya pedidos pendientes o en proceso, se mira su avance cada 4 s (solo la base de TRAZA, no HISTORIAN03).
   El avance de los que pidió esta página va en la línea de estado; al terminar, la gráfica se recarga sola. */
function seguirPedidos(l) {
  clearTimeout(sondeoPedidos); sondeoPedidos = null;
  let recargar = false;
  for (const p of l) if (esperando.has(p.id) && (p.estado === "listo" || p.estado === "error")) {
    esperando.delete(p.id); recargar = true;
    if (p.estado === "error") notaCola = "parte del rango no se pudo traer de HISTORIAN03";
  }
  const mios = l.filter(p => esperando.has(p.id));
  const hechos = mios.reduce((s, p) => s + (p.avance || 0), 0), total = mios.reduce((s, p) => s + (p.dias || 0), 0);
  avanceCola = !mios.length ? notaCola
    : mios.some(p => p.estado === "en_proceso") ? `Trayendo de HISTORIAN03 lo que falta: ${fmt(hechos)} de ${fmt(total)} días`
    : notaCola || "lo que falta está en espera";
  if (recargar && !mios.length && tids.length) cargar(); else pintarEstado();
  if (l.some(p => p.estado === "pendiente" || p.estado === "en_proceso") && !document.hidden) sondeoPedidos = setTimeout(cargarPedidos, 4000);
}
async function cargarPedidos() {
  try {
    const l = await api("/api/graficas/pedidos"), cont = $("#g-pedidos", raiz); if (!cont) return;
    seguirPedidos(l);
    cont.innerHTML = l.length ? `<div class="seg-lista">${l.slice(0, 10).map(p => `<div class="seg"><div><b>N.º ${p.id}</b> <span class="chip ${p.estado === "listo" ? "bien" : p.estado === "error" ? "g-critica" : "g-media"}">${esc(p.estado.replace("_", " "))}</span>
        <div class="desc">${esc(p.tids)} · ${new Date(p.desde).toLocaleDateString("es-CR")} a ${new Date(p.hasta).toLocaleDateString("es-CR")}${p.estado === "en_proceso" ? ` · ${p.avance} de ${p.dias} días` : ""}${p.mensaje ? " · " + esc(p.mensaje) : ""}</div></div>
        ${p.estado === "listo" ? `<button class="boton" type="button" data-p="${p.id}">Ver</button>` : ""}</div>`).join("")}</div>` : '<div class="vacio">No hay pedidos.</div>';
    cont.querySelectorAll("[data-p]").forEach(b => b.onclick = () => { const p = l.find(x => String(x.id) === b.dataset.p); tids = p.tids.split(","); vivo = false; rango = { desde: new Date(p.desde).getTime(), hasta: new Date(p.hasta).getTime() }; cargar(); });
  } catch { }
}
