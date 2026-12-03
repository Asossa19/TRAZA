// TRAZA · Planta (03-12-2026): una unidad Francis de eje horizontal dibujada como la casa de máquinas, con TODOS sus tags
// en su lugar. Arriba HISTORIAN03, la PC del SCADA y la red de planta con los PLC; abajo la unidad: tubería, válvula,
// turbina, cojinetes DE y NDE, generador, transformador y medidor, y los auxiliares (HPU, lubricación, jacking oil,
// enfriamiento, AVR). Cada tag es un punto en la bandeja de su sistema, del color de su salud; clic en un punto abre su
// ficha y clic en un sistema abre una ventana con sus tags. Modelo: Doña Julia (pantallas del SCADA, 03-12-2026).
// Desde el 03-12-2026: toda la central en un solo dibujo (U1, U2 y comunes), con zoom y arrastre.
import { esc, fmt, api, chipSalud } from "../comun.js";
import { abrirFicha } from "../ficha.js";
import EQUIPOS from "../datos/planta_equipos.js";

const NS = "http://www.w3.org/2000/svg";
const SALUD = { ok: "#22c55e", calidad_mala: "#ef4444", sin_actualizar: "#f59e0b", sin_dato: "#9ca3af", excluido: "#cbd5e1" };
const ORDEN_SALUD = ["calidad_mala", "sin_actualizar", "sin_dato", "ok", "excluido"];

/* Dónde va cada tag: por palabras de su nombre o descripción y, si no, por su sistema (clasificación de TRAZA). */
const REGLAS = [
  ["jacking", t => /JACKING/.test(t.txt)],
  ["cojnde", t => t.sistema === "COJ" && /\bNDE\b|TE311/.test(t.txt)],
  ["cojde", t => t.sistema === "COJ"],
  ["valvula", t => /VALVULA|BY ?PASS|ZTP101\b|PRESION_TURBINA\b|PRESION TURBINA/.test(t.txt) && t.sistema !== "OHR"],
  ["tuberia", t => t.sistema === "OBH" || /TUBERIA|ZTP100\b/.test(t.txt)],
  ["hpu", t => t.sistema === "OHR" || /\bHPU\b/.test(t.txt)],
  ["lubricacion", t => t.sistema === "OHL"],
  ["enfriamiento", t => t.sistema === "REF"],
  ["avr", t => t.sistema === "EXC" || /\bAVR\b|EXCITA/.test(t.txt)],
  ["turbina", t => t.sistema === "TUR"],
  ["generador", t => t.sistema === "GEN"],
  ["medidor", t => t.sistema === "MED"],
  ["rele", t => t.sistema === "PRO" || /\b489\b|RELE\b|SOBRECORRIENTE/.test(t.txt)],
  ["transformador", t => t.sistema === "SUB" || /52G\d|TRANSFORM/.test(t.txt)],
  ["plc", t => t.sistema === "SAX" || /\bPLC\b|PLG FALLA/.test(t.txt)],
  ["otros", () => true],
];

/* Lugares: [x, y, ancho, alto] del equipo y su bandeja de tags (arriba de la fila de proceso; abajo de los auxiliares). */
const LUGAR = {
  transformador: { t: "Transformador", s: "interruptor y trafo", n: [30, 470, 100, 90], b: "arriba" },
  medidor: { t: "Medidor", s: "MED", n: [146, 486, 84, 70], b: "arriba" },
  cojnde: { t: "Cojinete NDE", s: "COJ · TE311", n: [246, 486, 96, 70], b: "arriba" },
  generador: { t: "Generador", s: "GEN · estator · aire", n: [356, 452, 180, 108], b: "arriba" },
  cojde: { t: "Cojinete DE", s: "COJ · TE301", n: [550, 486, 116, 70], b: "arriba" },
  turbina: { t: "Turbina Francis", s: "TUR · distribuidor", n: [680, 450, 170, 110], b: "arriba" },
  valvula: { t: "Válvula", s: "máquina y bypass", n: [864, 476, 86, 84], b: "arriba" },
  tuberia: { t: "Tubería", s: "presión · caudal", n: [964, 452, 106, 108], b: "arriba" },
  avr: { t: "AVR", s: "EXC · DECS-250", n: [30, 650, 140, 70], b: "abajo" },
  enfriamiento: { t: "Enfriamiento", s: "REF · TE500", n: [186, 650, 176, 70], b: "abajo" },
  jacking: { t: "Jacking oil", s: "DE y NDE", n: [378, 650, 116, 70], b: "abajo" },
  lubricacion: { t: "Lubricación", s: "OHL · TE2-TE4", n: [510, 650, 166, 70], b: "abajo" },
  hpu: { t: "HPU", s: "OHR · 110 bar", n: [692, 650, 180, 70], b: "abajo" },
  otros: { t: "Sin ubicar", s: "revisar en el Taller", n: [888, 650, 182, 70], b: "abajo" },
  plc: { t: "PLC y control", s: "SAX", n: [40, 262, 150, 56], b: "derecha" },
  rele: { t: "Relé de protección", s: "PRO", n: [470, 262, 150, 56], b: "derecha" },
};
// Conexiones del proceso (agua, aceite, eje, energía) y del control (cada sistema a su PLC; supuesto hasta leer los topics).
const PROCESO = [
  ["eje", "#9ca3af", 8, "M246 521 H850"], ["energia", "#dc2626", 3, "M356 478 H300 V440 H130 V478"],
  ["agua", "#16a34a", 18, "M1017 452 V420 H1017"], ["agua", "#16a34a", 18, "M964 521 H950"], ["agua", "#16a34a", 18, "M864 521 H850"],
  ["hpu", "#ca8a04", 3, "M760 650 V560"], ["hpu", "#ca8a04", 3, "M840 650 V600 H906 V560"],
  ["lubricacion", "#f97316", 3, "M600 650 V556"], ["lubricacion", "#f97316", 3, "M540 650 V610 H294 V556"],
  ["jacking", "#f59e0b", 3, "M470 650 V596 H620 V556", "4 3"], ["jacking", "#f59e0b", 3, "M400 650 V600 H280 V556", "4 3"],
  ["enfriamiento", "#3b82f6", 3, "M320 650 V560"], ["enfriamiento", "#ef4444", 3, "M362 690 H510"],
  ["avr", "#7c3aed", 3, "M120 650 V610 H370 V560"],
];

// Nombres de los sistemas (clasificación de TRAZA) y el dibujo que usa cada uno en el bloque de equipos comunes.
const SISTEMA = { GEN: ["Generador", "generador"], TUR: ["Turbina", "turbina"], COJ: ["Cojinetes", "cojde"], REF: ["Refrigeración", "enfriamiento"],
  EXC: ["Excitación / AVR", "avr"], OHR: ["Oleohidráulico de regulación", "hpu"], OHL: ["Oleohidráulico de lubricación", "lubricacion"],
  MED: ["Medición eléctrica", "medidor"], PRO: ["Protecciones", "rele"], SAX: ["Servicios auxiliares", "plc"], OBH: ["Obra hidráulica", "tuberia"],
  SUB: ["Subestación / transformador", "transformador"], OTR: ["Otros", "otros"], "": ["Sin sistema", "otros"] };
const ANCHO_U = 1100, SEP = 50, Y0_BLOQUE = 350;

let cache = {}, vistas = {};
/* Toda la central en un solo dibujo: un bloque por unidad (U1, U2…, con la casa de máquinas) y otro por cada grupo de
   equipos comunes (COM, embalse…), todos debajo del Historian, la PC del SCADA y la red de planta. */
export async function dibujarPlanta(cont, { central }) {
  const cen = central && central !== "-" ? central : null;
  if (!cen) { cont.innerHTML = '<div class="aviso">Elija una central para ver su planta.</div>'; return; }
  cont.innerHTML = '<div class="cargando">Cargando los tags de la central…</div>';
  let tags = cache[cen];
  if (!tags) {
    tags = []; let p = 0, total = 1;
    while (tags.length < total && p < 30) { const r = await api(`/api/catalogo/tags?pagina=${p}&porPagina=500&estado=vigente&central=${encodeURIComponent(cen)}`); tags.push(...r.tags); total = r.total; p++; }
    cache[cen] = tags;
  }
  const todos = tags.map(t => ({ ...t, txt: `${t.nombre} ${t.descripcion || ""}`.toUpperCase() }));
  const inf = EQUIPOS[cen] || {}, infB = u => (inf.bloques || {})[u] || {};
  // Líneas de IP y modelo bajo un equipo (datos/planta_equipos.js).
  const lineas = (u, k, x, y) => (infB(u)[k] || []).slice(0, 2).map((l, i) => `<text class="pt-ip" x="${x}" y="${y + i * 12}" text-anchor="middle">${esc(l)}</text>`).join("");
  const nLineas = (u, k) => Math.min(2, (infB(u)[k] || []).length);
  const nombresU = [...new Set(todos.map(t => t.unidad || "—"))].sort((a, b) => (/^U\d/.test(b) - /^U\d/.test(a)) || a.localeCompare(b, "es", { numeric: true }));
  // Bloques: las unidades (U1, U2…) con el dibujo de la casa de máquinas; lo demás, por sistema.
  let ox = 0; const bloques = [];
  for (const u of nombresU) {
    const de = todos.filter(t => (t.unidad || "—") === u);
    if (/^U\d/.test(u)) {
      const g = {}; for (const k of Object.keys(LUGAR)) g[k] = [];
      for (const t of de) g[REGLAS.find(([, f]) => f(t))[0]].push(t);
      bloques.push({ u, tipo: "unidad", ox, ancho: ANCHO_U, grupos: g, n: de.length }); ox += ANCHO_U + SEP;
    } else {
      const g = {}; for (const t of de) (g[t.sistema || ""] ??= []).push(t);
      const claves = Object.keys(g).sort((a, b) => g[b].length - g[a].length);
      const porFila = Math.min(4, claves.length) || 1, anchoCaja = 240, ancho = porFila * (anchoCaja + 20) + 40;
      bloques.push({ u, tipo: "comun", ox, ancho, grupos: g, claves, porFila, anchoCaja, n: de.length }); ox += ancho + SEP;
    }
  }
  for (const b of bloques) for (const k of Object.keys(b.grupos)) b.grupos[k].sort((x, y) => ORDEN_SALUD.indexOf(x.salud) - ORDEN_SALUD.indexOf(y.salud) || x.nombre.localeCompare(y.nombre));
  const anchoTotal = Math.max(ox - SEP, 900);
  const malos = todos.filter(t => t.salud !== "ok").length;

  let altoTotal = 820;
  const partes = bloques.map(b => {
    const r = b.tipo === "unidad" ? bloqueUnidad(b) : bloqueComun(b);
    altoTotal = Math.max(altoTotal, r.alto); b.alto = r.alto;
    return `<g transform="translate(${b.ox} 0)">${r.svg}</g>`;
  }).join("");
  const xm = anchoTotal / 2;
  cont.innerHTML = `<div class="plano-barra">
      <span class="segmentos" role="radiogroup" aria-label="Área"><button type="button" data-area="" class="activo">Toda la central</button>${bloques.map((b, i) => `<button type="button" data-area="${i}">${esc(b.u)}</button>`).join("")}</span>
      <span class="tenue">${esc(cen)} · ${fmt(todos.length)} tags · ${fmt(malos)} con problemas · rueda: acercar · arrastrar: mover · clic en un sistema: sus tags · en un punto: la ficha</span>
      <span class="crece"></span><label class="pt-chk"><input type="checkbox" data-cables> Cableado</label><span class="pt-ley"><i style="background:${SALUD.ok}"></i>bien <i style="background:${SALUD.calidad_mala}"></i>calidad mala <i style="background:${SALUD.sin_actualizar}"></i>sin actualizar</span>
      <button class="boton-icono borde" type="button" data-z="-1" aria-label="Alejar">−</button><button class="boton-icono borde" type="button" data-z="1" aria-label="Acercar">+</button><button class="boton" type="button" data-z="0">Ajustar</button></div>
    <svg class="plano planta" role="img" aria-label="Planta de ${esc(cen)} con todos sus tags">
      <g class="pt-franjas"><rect x="-10" y="-6" width="${anchoTotal + 20}" height="96" rx="10"/><rect x="-10" y="96" width="${anchoTotal + 20}" height="104" rx="10"/><rect x="-10" y="206" width="${anchoTotal + 20}" height="128" rx="10"/></g>
      <g class="pt-rot"><text x="4" y="14">Centro de datos</text><text x="4" y="116">Sala de control</text><text x="4" y="226">Red de planta</text></g>
      <g class="pt-ctl"><path d="M${xm} 84 V128"/><path d="M0 236 H${anchoTotal}"/><path d="M${xm} 188 V236"/></g>
      <g transform="translate(${xm - 40} 8)"><rect width="80" height="76" rx="6" fill="#1f2937"/><g fill="#374151"><rect x="8" y="8" width="64" height="13" rx="2"/><rect x="8" y="25" width="64" height="13" rx="2"/><rect x="8" y="42" width="64" height="13" rx="2"/></g><rect x="8" y="42" width="64" height="13" rx="2" fill="#4338ca"/></g>
      <text class="pt-t" x="${xm + 54}" y="44">HISTORIAN03 · 172.23.102.194</text>
      <g transform="translate(${xm - 50} 128)"><rect width="40" height="56" rx="4" fill="#374151"/><circle cx="9" cy="48" r="2.5" fill="#22c55e"/><rect x="52" y="4" width="62" height="42" rx="3" fill="#1f2937"/><rect x="56" y="8" width="54" height="32" fill="#0e7490"/><path d="M60 34l9-9 7 5 12-12 10 6" fill="none" stroke="#a7f3d0" stroke-width="1.4"/></g>
      <text class="pt-t" x="${xm + 78}" y="152">PC del SCADA de ${esc(cen)} · driver + IDAS + InTouch</text>
      ${inf.scada ? `<text class="pt-ip" x="${xm + 78}" y="168" text-anchor="start">${esc(inf.scada)}</text>` : ""}
      ${partes}
    </svg>`;

  // Zoom y desplazamiento (viewBox), recordados por central mientras dure la sesión.
  const svg = cont.querySelector("svg.planta");
  const total = { x: -20, y: -16, w: anchoTotal + 40, h: altoTotal + 30 };
  // El área de dibujo ocupa todo el alto que queda en la pantalla, hasta abajo (mínimo 420 px); se reajusta al cambiar la ventana.
  const altoArea = () => { svg.style.height = Math.max(420, Math.round(innerHeight - svg.getBoundingClientRect().top - 16)) + "px"; };
  altoArea();
  if (!dibujarPlanta.alCambiar) { dibujarPlanta.alCambiar = true; addEventListener("resize", () => { const s = document.querySelector("svg.planta"); if (s) s.style.height = Math.max(420, Math.round(innerHeight - s.getBoundingClientRect().top - 16)) + "px"; }); }
  const ajustar = () => { const r = svg.getBoundingClientRect(), asp = (r.width || 1000) / (r.height || 700);
    let w = total.w, h = total.h; if (w / h < asp) w = h * asp; else h = w / asp; return { x: total.x - (w - total.w) / 2, y: total.y - (h - total.h) / 2, w, h }; };
  let vb = vistas[cen] || ajustar();
  const aplicar = () => { svg.setAttribute("viewBox", `${vb.x} ${vb.y} ${vb.w} ${vb.h}`); vistas[cen] = vb; };
  const zoom = (f, cx, cy) => { const r = svg.getBoundingClientRect(); const px = vb.x + (cx ?? r.width / 2) / r.width * vb.w, py = vb.y + (cy ?? r.height / 2) / r.height * vb.h;
    const w = Math.min(Math.max(vb.w * f, 160), total.w * 3), k = w / vb.w; vb = { x: px - (px - vb.x) * k, y: py - (py - vb.y) * k, w, h: vb.h * k }; aplicar(); };
  aplicar();
  svg.addEventListener("wheel", e => { e.preventDefault(); const r = svg.getBoundingClientRect(); zoom(e.deltaY > 0 ? 1.15 : 1 / 1.15, e.clientX - r.left, e.clientY - r.top); }, { passive: false });
  let arr = null;
  svg.addEventListener("pointerdown", e => { arr = { x: e.clientX, y: e.clientY, vb: { ...vb }, movio: false }; });
  svg.addEventListener("pointermove", e => { if (!arr) return; const dx = e.clientX - arr.x, dy = e.clientY - arr.y;
    if (!arr.movio && Math.hypot(dx, dy) < 4) return; arr.movio = true; svg.classList.add("moviendo");
    const r = svg.getBoundingClientRect(); vb = { ...arr.vb, x: arr.vb.x - dx / r.width * vb.w, y: arr.vb.y - dy / r.height * vb.h }; aplicar(); });
  const soltar = () => setTimeout(() => { arr = null; svg.classList.remove("moviendo"); }, 0);
  svg.addEventListener("pointerup", soltar); svg.addEventListener("pointerleave", () => { if (arr && !arr.movio) arr = null; if (arr) soltar(); });
  cont.querySelectorAll("[data-z]").forEach(b => b.onclick = () => { const z = +b.dataset.z; if (!z) irArea(""); else zoom(z > 0 ? 1 / 1.3 : 1.3); });
  // Área: toda la central o un bloque (U1, U2, COM…): la vista se ajusta a ese bloque, desde la red de planta hacia abajo.
  const encuadrar = z => { const r = svg.getBoundingClientRect(), asp = (r.width || 1000) / (r.height || 700);
    let w = z.w, h = z.h; if (w / h < asp) w = h * asp; else h = w / asp; return { x: z.x - (w - z.w) / 2, y: z.y - (h - z.h) / 2, w, h }; };
  function irArea(a) {
    vb = a === "" ? ajustar() : encuadrar({ x: bloques[a].ox - 20, y: 200, w: bloques[a].ancho + 40, h: bloques[a].alto - 180 });
    aplicar(); cont.querySelectorAll("[data-area]").forEach(x => x.classList.toggle("activo", x.dataset.area === String(a)));
  }
  cont.querySelectorAll("[data-area]").forEach(b => b.onclick = () => irArea(b.dataset.area === "" ? "" : +b.dataset.area));
  svg.addEventListener("click", e => {
    if (arr?.movio) return;
    const p = e.target.closest(".pt-tag"); if (p) return abrirFicha(p.dataset.tid);
    const ru = e.target.closest(".pt-rot-u"); if (ru) return irArea(+ru.dataset.b);
    const s = e.target.closest(".pt-sis"); if (!s) return;
    const b = bloques[+s.dataset.b], k = s.dataset.k;
    modal(b.tipo === "unidad" ? `${LUGAR[k].t} · ${cen} ${b.u}` : `${(SISTEMA[k] || [k || "Sin sistema"])[0]} · ${cen} ${b.u}`, b.grupos[k] || []);
  });
  svg.addEventListener("mouseover", e => { const s = e.target.closest(".pt-sis, .pt-cable");
    svg.querySelectorAll(".pt-proc, .pt-cable").forEach(l => l.classList.toggle("on", !!s && l.dataset.k === s.dataset.k && l.closest("g[transform]") === s.closest("g[transform]"))); });
  // Interruptor «Cableado»: muestra u oculta las canaletas y los cables de señales (recordado en la sesión).
  const chk = cont.querySelector("[data-cables]");
  const verCables = () => { svg.classList.toggle("sin-cables", !chk.checked); sessionStorage.setItem("traza-planta-cables", chk.checked ? "1" : "0"); };
  chk.checked = sessionStorage.getItem("traza-planta-cables") !== "0"; chk.onchange = verCables; verCables();

  /* Una unidad: el dibujo de la casa de máquinas (coordenadas propias de 0 a ANCHO_U) con sus tags. */
  function bloqueUnidad(b) {
    const bi = bloques.indexOf(b), g = b.grupos;
    const peor = k => !g[k].length ? null : g[k].some(t => t.salud === "calidad_mala") ? "calidad_mala" : g[k].some(t => t.salud === "sin_actualizar") ? "sin_actualizar" : "ok";
    const bandeja = k => {
      const [x, y, w, h] = LUGAR[k].n, paso = 11, porFila = Math.max(1, Math.floor((LUGAR[k].b === "derecha" ? 300 : w) / paso));
      const alto = Math.ceil(g[k].length / porFila) * paso;
      const bx = LUGAR[k].b === "derecha" ? x + w + 12 : x, by = LUGAR[k].b === "arriba" ? y - 14 - alto : LUGAR[k].b === "abajo" ? y + h + 26 + nLineas(b.u, k) * 12 : y + 4;
      return g[k].map((t, i) => punto(t, bx + (i % porFila) * paso + 5, by + Math.floor(i / porFila) * paso + 5)).join("");
    };
    const caja = k => { const [x, y, w, h] = LUGAR[k].n, p = peor(k);
      return `<g class="pt-sis" data-b="${bi}" data-k="${k}"><rect class="pt-caja${p ? " " + p : ""}" x="${x}" y="${y}" width="${w}" height="${h}" rx="8"/>${dibujo(k, x, y, w, h)}
        <text class="pt-t" x="${x + w / 2}" y="${y + h + 14}" text-anchor="middle">${esc(LUGAR[k].t)} · ${fmt(g[k].length)}</text>${k === "plc" ? "" : lineas(b.u, k, x + w / 2, y + h + 27)}</g>`; };
    // Cableado de señales: el PLC de la unidad baja a una canaleta que recorre la casa de máquinas (arriba de los equipos de
    // proceso y arriba de los auxiliares); cada sistema llega a ella con su cable, por el pasillo entre cajas.
    const cables = () => {
      const yA = 378, yB = 630, xF = 1088;
      let c = `<path class="pt-canal" d="M930 290 H${xF} V${yB}"/><path class="pt-canal" d="M20 ${yA} H${xF}"/><path class="pt-canal" d="M20 ${yB} H${xF}"/>
        <text class="pt-nsen" x="${xF - 8}" y="${yA - 6}" text-anchor="end">canaleta de señales → PLC de ${esc(b.u)}</text>`;
      for (const [k, L] of Object.entries(LUGAR)) {
        if (["plc", "rele", "otros"].includes(k) || !g[k].length) continue;
        const [x, y, w] = L.n, n = g[k].length, tit = `<title>${esc(L.t)} → PLC de ${esc(b.u)} · ${fmt(n)} señales</title>`;
        if (L.b === "arriba") { const xc = x + w + 7;
          c += `<g class="pt-cable" data-k="${k}"><path d="M${xc} ${yA} V${y + 14} H${x + w}"/>${tit}</g><text class="pt-nsen" transform="translate(${xc + 3} ${yA + 8}) rotate(90)">${fmt(n)} señ.</text>`; }
        else { const xc = x + w - 10;
          c += `<g class="pt-cable" data-k="${k}"><path d="M${xc} ${y} V${yB}"/>${tit}</g><text class="pt-nsen" x="${xc - 3}" y="${yB + 13}" text-anchor="end">${fmt(n)} señ.</text>`; }
      }
      return `<g class="pt-cab">${c}</g>`;
    };
    const alto = 840;
    return { alto, svg: `<rect class="pt-bloque" x="0" y="${Y0_BLOQUE - 10}" width="${ANCHO_U}" height="${alto - Y0_BLOQUE + 4}" rx="10"/>
      <text class="pt-rot-u" data-b="${bi}" x="14" y="${Y0_BLOQUE + 10}">Casa de máquinas · ${esc(b.u)} · ${fmt(b.n)} tags</text>
      <g class="pt-ctl"><path d="M${ANCHO_U / 2} 236 V262"/><path d="M115 236 V262"/><path d="M545 236 V262"/></g>
      ${PROCESO.map(([k, c, w, d, dash]) => `<path class="pt-proc" data-k="${k}" d="${d}" stroke="${c}" stroke-width="${w}"${dash ? ` stroke-dasharray="${dash}"` : ""}/>`).join("")}
      ${cables()}${plcDibujo(ANCHO_U / 2 + 260, 262, "PLC de " + esc(b.u))}${lineas(b.u, "plc", ANCHO_U / 2 + 320, 347)}
      ${Object.keys(LUGAR).map(caja).join("")}${Object.keys(LUGAR).map(bandeja).join("")}` };
  }
  /* Equipos comunes (COM, embalse…): una caja por sistema, en filas, con sus tags debajo. */
  function bloqueComun(b) {
    const bi = bloques.indexOf(b), paso = 11, porFilaP = Math.floor(b.anchoCaja / paso);
    let y = Y0_BLOQUE + 40, filaAlto = 0, svg = "", fila = 0;
    const yC = Y0_BLOQUE + 22;
    let cab = `<path class="pt-canal" d="M${b.ancho / 2} 318 V${yC}"/><path class="pt-canal" d="M10 ${yC} H${b.ancho - 10}"/>`;
    b.claves.forEach((k, i) => {
      const col = i % b.porFila; if (col === 0 && i) { y += filaAlto + 30; filaAlto = 0; fila++; }
      const x = 20 + col * (b.anchoCaja + 20), lista = b.grupos[k], [nom, dib] = SISTEMA[k] || [k, "otros"];
      // Cable de señales del sistema a la canaleta del PLC, por el pasillo a la izquierda de su caja.
      const xc = x - 14 + Math.min(fila, 3) * 3;
      cab += `<g class="pt-cable" data-k="${esc(k)}"><path d="M${xc} ${yC} V${y + 14} H${x}"/><title>${esc(nom)} → PLC ${esc(b.u)} · ${fmt(lista.length)} señales</title></g>`;
      const p = lista.some(t => t.salud === "calidad_mala") ? "calidad_mala" : lista.some(t => t.salud === "sin_actualizar") ? "sin_actualizar" : "ok";
      svg += `<g class="pt-sis" data-b="${bi}" data-k="${esc(k)}"><rect class="pt-caja ${p}" x="${x}" y="${y}" width="${b.anchoCaja}" height="70" rx="8"/>${dibujo(dib, x, y, b.anchoCaja, 70)}
        <text class="pt-t" x="${x + b.anchoCaja / 2}" y="${y + 84}" text-anchor="middle">${esc(nom)} · ${fmt(lista.length)}</text>${lineas(b.u, k, x + b.anchoCaja / 2, y + 97)}</g>`;
      const dy = nLineas(b.u, k) * 12;
      svg += lista.map((t, j) => punto(t, x + (j % porFilaP) * paso + 5, y + 96 + dy + Math.floor(j / porFilaP) * paso)).join("");
      filaAlto = Math.max(filaAlto, 100 + dy + Math.ceil(lista.length / porFilaP) * paso);
    });
    const alto = Math.max(820, y + filaAlto + 20);
    return { alto, svg: `<rect class="pt-bloque" x="0" y="${Y0_BLOQUE - 10}" width="${b.ancho}" height="${alto - Y0_BLOQUE + 4}" rx="10"/>
      <text class="pt-rot-u" data-b="${bi}" x="14" y="${Y0_BLOQUE + 10}">${b.u === "COM" ? "Equipos comunes" : "Grupo " + esc(b.u)} · ${esc(b.u)} · ${fmt(b.n)} tags</text>
      <g class="pt-ctl"><path d="M${b.ancho / 2} 236 V262"/></g>${plcDibujo(b.ancho / 2 - 60, 262, "PLC " + esc(b.u))}${lineas(b.u, "plc", b.ancho / 2, 347)}<g class="pt-cab">${cab}</g>${svg}` };
  }
}
const punto = (t, cx, cy) => `<circle class="pt-tag" data-tid="${esc(t.tid)}" cx="${cx}" cy="${cy}" r="4.2" fill="${SALUD[t.salud] || "#9ca3af"}"${t.excepcion ? ' stroke="#64748b" stroke-width="1.5"' : ""}><title>${esc(t.nombre)} · ${esc(t.descripcion || "")}</title></circle>`;

/* Ventana con los tags de un sistema (clic en un tag: se cierra la ventana y se abre su ficha). */
function modal(titulo, tags) {
  const m = document.createElement("div"); m.className = "modal";
  const ok = tags.filter(t => t.salud === "ok").length;
  m.innerHTML = `<div class="caja-modal" role="dialog" aria-label="${esc(titulo)}"><header><b>${esc(titulo)}</b><span class="tenue">&nbsp;· ${fmt(tags.length)} tags · ${fmt(tags.length - ok)} con problemas</span><button class="boton-icono" data-x aria-label="Cerrar">✕</button></header>
    <div class="cuerpo-modal">${tags.length ? `<table class="tabla"><thead><tr><th>Tag</th><th style="width:130px">Salud</th></tr></thead><tbody>
      ${tags.map(t => `<tr class="fila" data-tid="${esc(t.tid)}"><td><div class="nombre">${esc(t.nombre)}</div><div class="desc">${esc(t.descripcion || "Sin descripción")}</div></td><td>${chipSalud(t.salud)}</td></tr>`).join("")}</tbody></table>`
      : '<div class="vacio">No hay tags de este sistema.</div>'}</div></div>`;
  document.body.append(m);
  const cerrar = () => { m.remove(); removeEventListener("keydown", tecla, true); };
  const tecla = e => { if (e.key === "Escape") { e.stopImmediatePropagation(); cerrar(); } };
  addEventListener("keydown", tecla, true);
  m.querySelector("[data-x]").onclick = cerrar; m.addEventListener("mousedown", e => { if (e.target === m) cerrar(); });
  m.querySelectorAll("tr.fila").forEach(tr => tr.onclick = () => { cerrar(); abrirFicha(tr.dataset.tid); });
}

const plcDibujo = (x, y, t) => `<g transform="translate(${x} ${y})"><rect width="120" height="56" rx="4" fill="#cfd5da" stroke="#9aa1a7"/><rect x="6" y="6" width="16" height="44" fill="#3f4750"/><g fill="#5b6b78"><rect x="26" y="6" width="14" height="44"/><rect x="42" y="6" width="14" height="44"/><rect x="58" y="6" width="14" height="44"/><rect x="74" y="6" width="14" height="44"/></g></g><text class="pt-t" x="${x + 60}" y="${y + 72}" text-anchor="middle">${t}</text>`;

/* Dibujo de cada equipo dentro de su caja (estilo de las pantallas del SCADA: blanco, gris, verde y azul). */
function dibujo(k, x, y, w, h) {
  const cx = x + w / 2, cy = y + h / 2;
  switch (k) {
    case "generador": return `<path d="M${x + 22} ${y + 10} h${w - 44} l14 16 v${h - 32} h-${w - 16} v-${h - 32}z" fill="#f3f4f6" stroke="#9aa1a7"/><rect x="${cx - 26}" y="${y + h - 50}" width="52" height="44" fill="#e5e7eb" stroke="#9aa1a7"/>`;
    case "turbina": return `<circle cx="${cx}" cy="${cy}" r="${h / 2 - 14}" fill="none" stroke="#16a34a" stroke-width="16"/><circle cx="${cx}" cy="${cy}" r="${h / 2 - 32}" fill="#8a6a52"/><g stroke="#e7c9a6" stroke-width="2"><path d="M${cx} ${cy - 12} q8 6 3 12"/><path d="M${cx + 12} ${cy} q-6 8 -12 3"/><path d="M${cx} ${cy + 12} q-8-6 -3-12"/><path d="M${cx - 12} ${cy} q6-8 12-3"/></g>`;
    case "valvula": return `<rect x="${cx - 18}" y="${cy - 20}" width="36" height="40" rx="5" fill="#15803d"/><ellipse cx="${cx}" cy="${cy}" rx="4" ry="15" fill="#a9b0b6"/><circle cx="${cx + 26}" cy="${cy - 22}" r="7" fill="#dc2626"/>`;
    case "tuberia": return `<rect x="${cx - 15}" y="${y + 4}" width="30" height="${h - 30}" fill="#16a34a"/><path d="M${cx} ${y + h - 30} V${cy + 15} H${x}" fill="none" stroke="#16a34a" stroke-width="22"/>`;
    case "cojde": case "cojnde": return `<rect x="${x}" y="${cy - 5}" width="${w}" height="10" fill="#9ca3af"/><rect x="${cx - 22}" y="${cy - 22}" width="44" height="44" rx="6" fill="#e5e7eb" stroke="#9aa1a7"/><text class="pt-s" x="${cx}" y="${cy + 4}" text-anchor="middle">${k === "cojde" ? "DE" : "NDE"}</text>`;
    case "transformador": return `<rect x="${x + 16}" y="${y + 26}" width="${w - 32}" height="${h - 32}" rx="4" fill="#f3f4f6" stroke="#9aa1a7"/><g fill="#8a6a52"><rect x="${x + 28}" y="${y + 8}" width="6" height="18"/><rect x="${cx - 3}" y="${y + 4}" width="6" height="22"/><rect x="${x + w - 34}" y="${y + 8}" width="6" height="18"/></g><circle cx="${cx}" cy="${cy + 6}" r="11" fill="none" stroke="#16a34a" stroke-width="2.5"/><circle cx="${cx}" cy="${cy + 20}" r="11" fill="none" stroke="#16a34a" stroke-width="2.5"/>`;
    case "medidor": return `<rect x="${cx - 24}" y="${y + 8}" width="48" height="${h - 16}" rx="4" fill="#f3f4f6" stroke="#9aa1a7"/><rect x="${cx - 18}" y="${y + 14}" width="36" height="22" fill="#0f172a"/><g fill="#38bdf8"><rect x="${cx - 13}" y="${y + 26}" width="4" height="8"/><rect x="${cx - 6}" y="${y + 20}" width="4" height="14"/><rect x="${cx + 1}" y="${y + 23}" width="4" height="11"/><rect x="${cx + 8}" y="${y + 18}" width="4" height="16"/></g>`;
    case "hpu": case "lubricacion": return `<rect x="${x + 10}" y="${cy - 4}" width="${w - 20}" height="${h / 2 - 2}" rx="4" fill="#f3f4f6" stroke="#9aa1a7"/><rect x="${x + 18}" y="${y + 6}" width="30" height="${h / 2 - 12}" rx="4" fill="#1d4ed8"/><rect x="${x + 56}" y="${y + 6}" width="30" height="${h / 2 - 12}" rx="4" fill="#1d4ed8"/>${k === "hpu" ? `<rect x="${x + w - 30}" y="${y + 4}" width="14" height="${h - 10}" rx="7" fill="#a9b0b6"/>` : `<rect x="${x + w - 30}" y="${cy}" width="12" height="${h / 2 - 10}" fill="#bfdbfe" stroke="#9aa1a7"/>`}`;
    case "jacking": return `<circle cx="${x + 30}" cy="${cy}" r="15" fill="#1d4ed8"/><text class="pt-s" x="${x + 30}" y="${cy + 4}" text-anchor="middle" fill="#fff">M</text><path d="M${x + 45} ${cy} H${x + w - 20}" stroke="#f59e0b" stroke-width="4"/><path d="M${x + w - 24} ${cy - 10} l10 10 -10 10" fill="none" stroke="#f59e0b" stroke-width="3"/>`;
    case "enfriamiento": return `<path d="M${x + w - 42} ${cy - 26} l26 26 -26 26 -26 -26z" fill="#a855f7" stroke="#334155"/><circle cx="${x + 30}" cy="${cy}" r="14" fill="#1d4ed8"/><circle cx="${x + 66}" cy="${cy}" r="14" fill="#1d4ed8"/>`;
    case "avr": return `<rect x="${cx - 30}" y="${y + 6}" width="60" height="${h - 12}" rx="3" fill="#f3f4f6" stroke="#9aa1a7"/><rect x="${cx - 24}" y="${y + 12}" width="48" height="16" fill="#1e3a8a"/><g fill="#16a34a"><rect x="${cx - 36}" y="${y + 14}" width="6" height="22"/><rect x="${cx + 30}" y="${y + 14}" width="6" height="22"/></g>`;
    case "rele": return `<rect x="${x + 50}" y="${y + 4}" width="50" height="${h - 8}" rx="3" fill="#d8dcd4" stroke="#9aa1a7"/><rect x="${x + 56}" y="${y + 10}" width="38" height="14" fill="#1f2937"/>`;
    case "plc": return `<rect x="${x + 10}" y="${y + 6}" width="${w - 20}" height="${h - 12}" rx="3" fill="#cfd5da" stroke="#9aa1a7"/><rect x="${x + 16}" y="${y + 12}" width="14" height="${h - 24}" fill="#3f4750"/><g fill="#5b6b78"><rect x="${x + 34}" y="${y + 12}" width="12" height="${h - 24}"/><rect x="${x + 50}" y="${y + 12}" width="12" height="${h - 24}"/><rect x="${x + 66}" y="${y + 12}" width="12" height="${h - 24}"/></g>`;
    default: return `<g fill="#9ca3af"><circle cx="${cx - 16}" cy="${cy}" r="5"/><circle cx="${cx}" cy="${cy}" r="5"/><circle cx="${cx + 16}" cy="${cy}" r="5"/></g>`;
  }
}
